// The bridge between a WebGL build of Unity and the Web SDK: pure logic, no pointers and no Unity
// C# sends commands as JSON and polls for what happened, the same shape the native SDK has: calls never block and every callback comes in poll
// The jslib puts pointers and strings around it, the tests of this folder run it in node against a real server

const kSession = { signedIn: 1, signedOut: 2, ended: 3, upgraded: 4 };
// The Web SDK reports no bytes while a file moves, so a download goes in pieces of this size and the pieces are the progress
const kChunk = 1024 * 1024;

const kRoomEvent = { joined: 1, message: 2, state: 3, closed: 4, kicked: 5, lost: 6, failed: 7, syncSpawned: 8, syncDespawned: 9, syncCorrected: 10, syncAuthority: 11 };

// A vector of a synced object as the three numbers the core reads, the native SDK gives them so too
function triple(value) {
  return value ? [value.x, value.y, value.z] : [0, 0, 0];
}

function synced(object) {
  return { ...object, position: triple(object.position), ...(object.velocity ? { velocity: triple(object.velocity) } : {}) };
}

export function createBridge(web, options = {}) {
  const { Ansekai, AnsekaiError, Vector3 } = web;
  const events = []; // What waits for the next poll
  const pending = new Map(); // Token of a call that hasn't ended, with the controller that stops its wait
  const bytes = new Map(); // Bytes of an upload before it starts, and of a download after it ended, by token
  const moving = new Map(); // How far a transfer went by token: { done, total }, only while it runs
  const rooms = new Map(); // Handle of a room and what listens to it
  const subscriptions = new Map(); // Id of a subscription and the function that stops it
  let client = null;
  let counter = 0;
  let known = null; // The player the game was told about last
  let leaving = 0; // Sign outs of the game on their way, a player who goes without one was signed out by the server
  let keeping = 0; // Upgrades and codes by mail on their way, they change the account and the player stays
  let ended = null; // The event of a session the server ended, its error comes with the call that heard it
  let unwatch = null;

  // Vectors: the server's JSON writes one as {"$v": [x, y, z]}, the Web SDK has a class for it in the binary format
  function toWire(value) {
    if (Array.isArray(value)) {
      return value.map(toWire);
    }

    if (value && typeof value === "object") {
      if (Array.isArray(value.$v) && value.$v.length === 3) {
        return new Vector3(value.$v[0], value.$v[1], value.$v[2]);
      }

      return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, toWire(item)]));
    }

    return value;
  }

  function fromWire(value) {
    if (value instanceof Vector3) {
      return { $v: [value.x, value.y, value.z] };
    }

    if (Array.isArray(value)) {
      return value.map(fromWire);
    }

    if (value && typeof value === "object") {
      return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, fromWire(item)]));
    }

    return value;
  }

  function failure(error) {
    if (error instanceof AnsekaiError) {
      return { error: error.code, status: error.status, retryAfter: error.retryAfter };
    }

    return { error: "network_error", status: 0, retryAfter: 0 };
  }

  // The end of a call: the answer, or the code of what went wrong. A call that was cancelled or belongs to a client that closed has ended already
  function settle(token, controller, outcome) {
    if (pending.get(token) !== controller) {
      return;
    }

    pending.delete(token);
    moving.delete(token);
    events.push({ t: "result", token, status: 200, retryAfter: 0, error: null, body: "null", protocol: "", ...outcome });
  }

  // running says whether the call still counts, what a file brings after that is dropped
  function run(token, work) {
    const controller = new AbortController();
    const running = () => pending.get(token) === controller;

    pending.set(token, controller);
    work(controller.signal, running).then(
      (body) => settle(token, controller, { body: JSON.stringify(body === undefined ? null : body) }),
      (error) => {
        if (ended && error instanceof AnsekaiError && (error.code === "not_signed_in" || error.code === "token_expired")) {
          ended.error = error.code;
          ended = null;
        }

        settle(token, controller, failure(error));
      },
    );
  }

  // Ends with "aborted" in the next poll, a wait or a transfer stops for real
  function stop(token, controller) {
    controller.abort();
    settle(token, controller, { status: 0, error: "aborted", body: "null" });
  }

  function player_of(player) {
    return player ? { id: player.id, email: player.email, verified: !!player.verified } : null;
  }

  // An upgrade or a code by mail: the same player gets another account and the session goes on
  async function keep(work) {
    keeping++;

    try {
      return { player: await work() };
    } finally {
      keeping--;
    }
  }

  // The Web SDK tells who is signed in, not why it changed: the game gets the reason from what came before
  function watch_session() {
    unwatch = client.auth.onChange((player) => {
      const before = known;

      known = player;

      // The first call is the player of a saved session, nothing changed yet
      if (before === undefined) {
        return;
      }

      let reason = null;

      if (player) {
        reason = keeping > 0 && before?.id === player.id ? kSession.upgraded : kSession.signedIn;
      } else if (before) {
        reason = leaving > 0 ? kSession.signedOut : kSession.ended;
      }

      if (reason) {
        const event = { t: "session", reason, player: player_of(player), error: reason === kSession.ended ? "not_signed_in" : null };

        events.push(event);
        ended = reason === kSession.ended ? event : null;
      }
    });
  }

  const commands = {
    start({ url, gameKey, timeoutMs, memoryOnly }) {
      // Every HTTP call names this SDK, so the owner of the game can turn WebGL builds off apart from the Web SDK and the other platforms of Unity
      const name = `unity-webgl/${options.version ?? "dev"}`;
      const send = options.fetch ?? globalThis.fetch.bind(globalThis);
      const named = (input, init) => {
        const headers = new Headers(init?.headers ?? (input instanceof Request ? input.headers : undefined));

        headers.set("X-Ansekai-SDK", name);

        return send(input, { ...init, headers });
      };

      // A game that keeps the session in memory only: the one an earlier run left in the page goes, under the name the Web SDK gives it
      if (memoryOnly) {
        void (options.storage ?? web.browserStorage()).remove(`ansekai.${gameKey}.session`);
      }

      client = new Ansekai({ url, gameKey, timeoutMs: timeoutMs || undefined, storage: memoryOnly ? web.memoryStorage() : options.storage, fetch: named });
      known = undefined;
      watch_session();

      return { version: options.version ?? "web" };
    },

    // Any method of a module, the calls of auth that change the session have their own functions in the Web SDK
    call({ token, method, params }) {
      run(token, async () => {
        const input = params ?? {};

        switch (method) {
          case "auth.register":
            return { player: await client.auth.register(input.email, input.password) };
          case "auth.login":
            return { player: await client.auth.login(input.email, input.password) };
          case "auth.guest":
            return { player: await client.auth.guest() };
          case "auth.google":
            return { player: await client.auth.google(input.idToken) };
          case "auth.upgrade":
            return await keep(() => (input.idToken !== undefined ? client.auth.upgradeGoogle(input.idToken) : client.auth.upgrade(input.email, input.password)));
          // The other codes by mail change nothing here and go the way of every method, this one gives the session its new player
          case "auth.confirm":
            // Up to 1.3.2 the Web SDK knows none of them
            if (!client.auth.confirmEmail) {
              throw new AnsekaiError("unknown_method");
            }

            return await keep(() => client.auth.confirmEmail(input.ticket, input.code, input.currentCode));
          case "auth.logout":
            leaving++;

            try {
              await client.auth.logout();
            } finally {
              leaving--;
            }

            return {};
          case "auth.me":
            return { player: await client.auth.me() };
          // Rooms of the Web SDK have routes of their own, the server knows no call of these names
          case "rooms.create":
            return { room: fromWire(await client.rooms.create(input.template, { ...(input.region ? { region: input.region } : {}), ...(input.data !== undefined ? { data: toWire(input.data) } : {}) })) };
          case "rooms.list":
            return { rooms: await client.rooms.list({ ...(input.template ? { template: input.template } : {}), ...(input.region ? { region: input.region } : {}) }) };
          case "rooms.current":
            return { room: await client.rooms.current() };
          case "rooms.regions":
            return await client.rooms.regions();
          default:
            // The server says whether a player is needed, like the native SDK does
            return await client.auth.call(method, toWire(input), false);
        }
      });
    },

    cancel({ token }) {
      const controller = pending.get(token);

      if (controller) {
        stop(token, controller);
      }
    },

    protocol({ module }) {
      return { value: client.protocolOf(module) };
    },

    player() {
      return { player: player_of(client.auth.currentPlayer) };
    },

    subscribe({ token, path }) {
      const id = ++counter;
      const stop = client.realtime.subscribe(path, (change) => {
        events.push({ t: "change", token, subscription: id, path: change.path, value: JSON.stringify(change.value ?? null), deleted: !!change.deleted, revision: change.revision });
      });

      subscriptions.set(id, stop);

      return { id };
    },

    unsubscribe({ id }) {
      subscriptions.get(id)?.();
      subscriptions.delete(id);
    },

    // The bundle the native SDK gives, the Web SDK keeps it on the device the same way
    content({ token, language }) {
      run(token, async () => {
        if (!(await client.content.load(language || undefined))) {
          throw new AnsekaiError("no_content", 404);
        }

        return { version: client.content.version, language: client.content.language, texts: client.content.texts, config: client.content.configs };
      });
    },

    match({ token, template, region }) {
      run(token, (signal) => client.rooms.match(template, { region: region || undefined, signal }));
      pending.get(token).matching = true;
    },

    cancel_match() {
      for (const [token, controller] of pending) {
        if (controller.matching) {
          stop(token, controller);
        }
      }

      void client.rooms.cancel().catch(() => {});
    },

    assigned({ token, on }) {
      commands.assigned.stop?.();
      commands.assigned.stop = null;

      if (on) {
        commands.assigned.stop = client.rooms.onAssigned((room) => events.push({ t: "assigned", token, room: JSON.stringify(room) }));
      }
    },

    // Join a room: the handle comes at once and the events come through poll, a failure is an event of its own
    join({ token, roomId, binary }) {
      const handle = ++counter;
      const entry = { room: null, stops: [] };

      rooms.set(handle, entry);

      const push = (type, data, error = null) => events.push({ t: "room", token, handle, type, data: JSON.stringify(data ?? null), error });

      client.rooms.join(roomId, { format: binary ? "binary" : "json" }).then(
        (room) => {
          // The game let the room go while it was joined, nobody would ever leave it
          if (rooms.get(handle) !== entry) {
            void room.leave().catch(() => {});
            return;
          }

          entry.room = room;
          entry.stops.push(room.on("message", (message) => push(kRoomEvent.message, fromWire(message))));
          entry.stops.push(room.on("state", (change) => push(kRoomEvent.state, fromWire(change))));
          entry.stops.push(room.on("closed", (closed) => push(kRoomEvent.closed, fromWire(closed))));
          entry.stops.push(room.on("kicked", () => push(kRoomEvent.kicked, null)));
          entry.stops.push(room.on("lost", () => push(kRoomEvent.lost, null)));
          entry.stops.push(room.on("syncSpawned", (object) => push(kRoomEvent.syncSpawned, synced(object))));
          entry.stops.push(room.on("syncDespawned", (object) => push(kRoomEvent.syncDespawned, { object })));
          entry.stops.push(room.on("syncCorrected", (correction) => push(kRoomEvent.syncCorrected, synced(correction))));
          entry.stops.push(room.on("syncAuthority", (authority) => push(kRoomEvent.syncAuthority, synced(authority))));
          push(kRoomEvent.joined, { info: room.info, players: room.players });
        },
        (error) => {
          if (rooms.get(handle) === entry) {
            push(kRoomEvent.failed, null, failure(error).error);
          }
        },
      );

      return { handle };
    },

    room_send({ token, handle, message }) {
      const entry = rooms.get(handle);

      run(token, async () => {
        if (!entry?.room) {
          throw new AnsekaiError("aborted");
        }

        await entry.room.send(toWire(message));

        return {};
      });
    },

    room_input({ handle, message }) {
      const room = rooms.get(handle)?.room;

      if (!room) {
        return { ok: false };
      }

      room.input(toWire(message));

      return { ok: true };
    },

    // Synced objects: the options and the places come as arrays of numbers, the Web SDK takes vectors
    sync_spawn({ token, handle, options }) {
      const entry = rooms.get(handle);
      const vector = (value) => new Vector3(value?.[0] ?? 0, value?.[1] ?? 0, value?.[2] ?? 0);

      run(token, async () => {
        if (!entry?.room) {
          throw new AnsekaiError("room_not_found");
        }

        const shape = options.shape ?? {};
        const object = await entry.room.syncSpawn({
          ...options,
          shape: { ...shape, size: vector(shape.size ?? [1, 1, 1]), center: vector(shape.center) },
          position: vector(options.position),
        });

        return { object };
      });
    },

    sync_despawn({ token, handle, object }) {
      const entry = rooms.get(handle);

      run(token, async () => {
        if (!entry?.room) {
          throw new AnsekaiError("room_not_found");
        }

        await entry.room.syncDespawn(object);

        return {};
      });
    },

    sync_move({ handle, object, position, rotation, velocity }) {
      const room = rooms.get(handle)?.room;

      return { ok: room ? room.syncMove(object, new Vector3(...position), rotation, new Vector3(...velocity)) : false };
    },

    sync_sample({ handle, object, time }) {
      const pose = rooms.get(handle)?.room?.syncSample(object, time) ?? null;

      return { pose: pose ? synced(pose) : null };
    },

    room_leave({ handle }) {
      const entry = rooms.get(handle);

      if (entry) {
        rooms.delete(handle);
        entry.stops.forEach((stop) => stop());
        void entry.room?.leave().catch(() => {});
      }
    },

    room_protocol({ handle }) {
      return { value: rooms.get(handle)?.room?.protocol ?? null };
    },

    room_time({ handle }) {
      return { value: rooms.get(handle)?.room?.serverTime() ?? 0 };
    },

    room_ping({ handle }) {
      const ping = rooms.get(handle)?.room?.ping;

      return { value: ping ?? -1 };
    },

    room_render_time({ handle, delay }) {
      return { value: rooms.get(handle)?.room?.renderTime(delay > 0 ? delay : 0.1) ?? 0 };
    },

    room_state({ handle }) {
      const room = rooms.get(handle)?.room;

      return { state: room ? fromWire(Object.fromEntries(room.state)) : null };
    },

    // The bytes of an upload come first through put(), then the command names them by token
    // An upload is one request, its progress shows the size and moves when it ends
    upload({ token, options: file }) {
      const body = bytes.get(token) ?? new Uint8Array(0);

      bytes.delete(token);
      run(token, async (signal) => {
        moving.set(token, { done: 0, total: body.length });

        const stored = file.id
          ? await client.storage.replace(file.id, body, { name: file.name || undefined, contentType: file.contentType || undefined, signal })
          : await client.storage.upload(body, { name: file.name, contentType: file.contentType || undefined, access: file.access || undefined, folder: file.folder || undefined, signal });

        return { file: stored };
      });
    },

    // The bytes of a download wait for take() once it ended, they come in pieces of a megabyte: the pieces are the progress
    download({ token, id, offset, length }) {
      run(token, async (signal, running) => {
        const file = await client.storage.info(id);

        if (!file) {
          throw new AnsekaiError("file_not_found", 404);
        }

        const start = Math.min(offset || 0, file.size);
        const end = length > 0 ? Math.min(file.size, start + length) : file.size;
        const whole = new Uint8Array(end - start);
        const state = { done: 0, total: whole.length };

        if (running()) {
          moving.set(token, state);
        }

        while (state.done < whole.length) {
          if (signal.aborted) {
            throw new AnsekaiError("aborted");
          }

          const wanted = Math.min(kChunk, whole.length - state.done);
          const piece = await client.storage.download(id, { signal, range: { offset: start + state.done, length: wanted } });

          if (piece.length === 0) {
            throw new AnsekaiError("storage_failed");
          }

          whole.set(piece.subarray(0, wanted), state.done);
          state.done += Math.min(piece.length, wanted);
        }

        // Nobody takes the bytes of a download that was stopped
        if (running()) {
          bytes.set(token, whole);
        }

        return null;
      });
    },

    // How far a transfer went in bytes, running is false once it ended and for what never was one
    progress({ token }) {
      const state = moving.get(token);

      return { running: !!state && pending.has(token), done: state?.done ?? 0, total: state?.total ?? 0 };
    },

    // A WebGL build has no disk to write to
    unsupported({ token }) {
      run(token, async () => {
        throw new AnsekaiError("unsupported_on_webgl");
      });
    },

    // Stop everything this page started: the rooms, the subscriptions and the connections of the client
    close() {
      for (const handle of [...rooms.keys()]) {
        commands.room_leave({ handle });
      }

      for (const stop of subscriptions.values()) {
        stop();
      }

      // What is still on its way ends without a word, the next client of the page hears nothing of it
      for (const controller of pending.values()) {
        controller.abort();
      }

      pending.clear();
      subscriptions.clear();
      commands.assigned({ on: false });
      unwatch?.();
      client?.close();
      client = null;
      events.length = 0;
      bytes.clear();
      moving.clear();
      ended = null;
    },

    poll() {
      const batch = events.splice(0, events.length);

      return batch.length ? { events: batch } : null;
    },
  };

  return {
    // One command by its name with its arguments as an object, the result is an object, or null when there is nothing to say
    command(name, args = {}) {
      const handler = commands[name];

      if (!handler) {
        throw new Error("unknown command " + name);
      }

      return handler(args) ?? null;
    },

    put(token, data) {
      bytes.set(token, data);
    },

    // How many bytes wait for take(), -1 when there are none
    size(token) {
      return bytes.get(token)?.length ?? -1;
    },

    take(token) {
      const data = bytes.get(token) ?? null;

      bytes.delete(token);

      return data;
    },
  };
}
