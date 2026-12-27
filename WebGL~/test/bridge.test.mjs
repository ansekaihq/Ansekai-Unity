// What the bridge does with answers that come late, against the Web SDK and a server that is a function
// npm test runs it, the C# core runs the bridge against a real server

import assert from "node:assert/strict";
import test from "node:test";

import * as web from "@ansekai/web";

import { createBridge } from "../bridge.mjs";

const later = (ms = 10) => new Promise((resolve) => setTimeout(resolve, ms));

// Every call but the one for the home waits until the test answers it
function page(library = web) {
  const waiting = [];
  const fetch = (url, init) => {
    const path = new URL(url).pathname;

    if (path === "/api/network/home") {
      return Promise.resolve(new Response('{"home":""}'));
    }

    return new Promise((resolve, reject) => {
      init.signal?.addEventListener("abort", () => reject(init.signal.reason), { once: true });
      waiting.push({ path, answer: (body, status = 200) => resolve(new Response(typeof body === "string" ? body : JSON.stringify(body), { status })) });
    });
  };
  const bridge = createBridge(library, { version: "test", fetch, storage: web.memoryStorage() });
  const next = async (path) => {
    for (let tries = 0; tries < 200; tries++) {
      const index = waiting.findIndex((call) => call.path === path);

      if (index >= 0) {
        return waiting.splice(index, 1)[0];
      }

      await later(5);
    }

    throw new Error(`no call of ${path}`);
  };

  return { bridge, next, start: () => bridge.command("start", { url: "http://game.test", gameKey: "key", timeoutMs: 5000 }), poll: () => bridge.command("poll")?.events ?? [] };
}

async function guest({ bridge, next }, token, id) {
  bridge.command("call", { token, method: "auth.guest" });
  (await next("/api/players/guest")).answer({ token: id, player: { id, email: null, guest: true } });
  await later();
}

test("an answer for a client that closed doesn't reach the one after it", async () => {
  const { bridge, next, start, poll } = page();

  start();
  bridge.command("call", { token: 1, method: "realtime.get", params: { path: "old" } });

  const old = await next("/api/realtime/get");

  bridge.put(7, new Uint8Array(3));
  bridge.command("close");
  start();
  bridge.command("call", { token: 1, method: "realtime.get", params: { path: "new" } });

  const fresh = await next("/api/realtime/get");

  old.answer({ node: { value: "old" } });
  await later();
  assert.deepEqual(poll(), []);
  assert.equal(bridge.size(7), -1);

  fresh.answer({ node: { value: "new" } });
  await later();
  assert.deepEqual(poll().map((event) => [event.token, JSON.parse(event.body).node.value]), [[1, "new"]]);
});

test("a download that was stopped leaves no bytes behind", async () => {
  const { bridge, next, start, poll } = page();

  start();
  bridge.command("download", { token: 1, id: "f", offset: 0, length: 0 });
  (await next("/api/storage/info")).answer({ file: { id: "f", size: 3 } });

  const bytes = await next("/api/storage/file");

  bridge.command("cancel", { token: 1 });
  bytes.answer("abc");
  await later();
  assert.deepEqual(poll().map((event) => event.error), ["aborted"]);
  assert.equal(bridge.size(1), -1);
  assert.deepEqual(bridge.command("progress", { token: 1 }), { running: false, done: 0, total: 0 });
});

test("a session says whether the game or the server ended it", async () => {
  const server = page();
  const { bridge, next, start, poll } = server;
  const reasons = () => poll().filter((event) => event.t === "session").map((event) => [event.reason, event.error]);

  start();
  await later();
  await guest(server, 1, "first");
  bridge.command("call", { token: 2, method: "data.get", params: { key: "x" } });
  (await next("/api/data/get")).answer({ error: "token_expired" }, 401);
  await later();
  assert.deepEqual(reasons(), [[1, null], [3, "token_expired"]]);

  await guest(server, 3, "second");
  bridge.command("call", { token: 4, method: "auth.logout" });
  (await next("/api/players/logout")).answer({});
  await later();
  assert.deepEqual(reasons(), [[1, null], [2, null]]);
});

test("a sign in over a player who is here is a sign in, only an upgrade keeps the player", async () => {
  const server = page();
  const { bridge, next, start, poll } = server;
  const account = { id: "p", email: "hero@example.com", guest: false, verified: false };
  const login = async (token, player) => {
    bridge.command("call", { token: 1, method: "auth.login", params: { email: player.email, password: "a good password" } });
    (await next("/api/players/login")).answer({ token, player });
    await later();
  };

  start();
  await later();
  await guest(server, 1, "p");
  bridge.command("call", { token: 1, method: "auth.upgrade", params: { email: account.email, password: "a good password" } });
  (await next("/api/players/upgrade")).answer({ player: account });
  await later();

  // A new password by mail proves the email too and ends the session, the game signs in without having heard of either
  await login("two", { ...account, verified: true });

  await guest(server, 1, "other");
  await login("three", account);
  assert.deepEqual(poll().filter((event) => event.t === "session").map((event) => [event.reason, event.player.id, event.player.verified]), [
    [1, "p", false],
    [4, "p", false],
    [1, "p", true],
    [1, "other", false],
    [1, "p", false],
  ]);
});

// @ansekai/web has them from the version after 1.3.2 on
const codes = "confirmEmail" in new web.Ansekai({ url: "http://game.test", gameKey: "key", storage: web.memoryStorage() }).auth;

test("a code by mail that was right gives the session its new player", { skip: !codes && "this Web SDK is from before the codes by mail" }, async () => {
  const { bridge, next, start, poll } = page();
  const player = { id: "p", email: "hero@example.com", guest: false, verified: false };

  start();
  await later();
  bridge.command("call", { token: 1, method: "auth.login", params: { email: player.email, password: "a good password" } });
  (await next("/api/players/login")).answer({ token: "t", player });
  await later();

  const proven = { ...player, verified: true };
  const moved = { ...proven, email: "new@example.com" };

  for (const now of [proven, moved]) {
    bridge.command("call", { token: 2, method: "auth.confirm", params: { ticket: "one", code: "ABCD EFGH" } });
    (await next("/api/players/confirm")).answer({ player: now });
    await later();
  }

  const said = ({ id, email, verified }) => ({ id, email, verified });

  assert.deepEqual(poll().filter((event) => event.t === "session").map((event) => [event.reason, event.player]), [[1, said(player)], [4, said(proven)], [4, said(moved)]]);
  assert.deepEqual(bridge.command("player").player, said(moved));
});

test("a Web SDK from before the codes by mail starts and says that it doesn't know them", async () => {
  class Older extends web.Ansekai {
    constructor(options) {
      super(options);
      this.auth.confirmEmail = undefined;
    }
  }

  const { bridge, start, poll } = page({ ...web, Ansekai: Older });

  start();
  bridge.command("call", { token: 1, method: "auth.confirm", params: { ticket: "one", code: "ABCD EFGH" } });
  await later();
  assert.deepEqual(poll().map((event) => [event.token, event.error]), [[1, "unknown_method"]]);
});

test("a room the game let go while it was joined is left", async () => {
  let joined;
  let left = 0;
  const room = { on: () => () => {}, leave: async () => left++ };

  class Joining extends web.Ansekai {
    constructor(options) {
      super(options);
      this.rooms.join = () => new Promise((resolve) => (joined = () => resolve(room)));
    }
  }

  const { bridge, start, poll } = page({ ...web, Ansekai: Joining });

  start();

  const { handle } = bridge.command("join", { token: 1, roomId: "r", binary: true });

  bridge.command("room_leave", { handle });
  joined();
  await later();
  assert.equal(left, 1);
  assert.deepEqual(poll(), []);
});
