# unity-runtime — part 2: backends, module classes, rooms and synced objects

## What this part is

This part covers the second half of the Unity SDK runtime (the `ansekai` C# namespace of the package Ansekai-Unity). Some words first. **Ansekai** is the game backend platform: it gives a game accounts, a shared database, files, plugins and rooms. A **game** talks to a server called **main** (the central server) or a **node** (an extra regional server). A **room** is a small running match, lobby or world that code on the server runs for a group of players. A **plugin** is server code (Luau script) that players cannot change. **Realtime Database** is a tree of shared JSON values. **Poll** is the one function the game calls every frame so the SDK can run the callbacks of things that finished. **Sync** (AnsekaiSync) is the feature that copies moving objects between players. **Tsunagi** is the io_uring network engine of the server, and **Kura** is the object store; the client does not talk to them directly, it only talks to the server.

The files here are of three kinds. (1) The two "backends": `NativeBackend.cs` (uses the native C++ SDK through P/Invoke, for every platform except WebGL) and `WebGLBackend.cs` (uses the Web SDK in the browser through a JavaScript bridge). Both implement the internal interface `IBackend` (listed in part 1) and both give the game the same behavior: a call starts at once, and its callback runs later, inside `poll`, on the thread that polls. (2) The "module" classes the game uses: `Player`, `Plugins`, `Realtime`, `Reply`/`Calls`, `Room`, `Rooms`, `Storage`, and small data types (`RoomTypes`, `SessionChange`, `Sync`, `Vec3`, `Timeline`, `Utf8`, `SdkInfo`, `WebBridge`). (3) `SyncRoom.cs`, the only Unity-dependent file here: it keeps the synced objects of one room and makes the copies of other players' objects.

The `Core` folder has no reference to `UnityEngine` (the comment in `Vec3.cs` says so). Only `SyncRoom.cs` in `Runtime/` uses Unity types.

## How it works from start to finish

```
game code
  |  client.realtime.get(...)            client.rooms.join(...)
  v                                           v
Realtime / Storage / Plugins / Rooms      Rooms.join -> Room
  |  Calls.send(backend, "method", json)      |
  v                                           v
IBackend  ---- NativeBackend (native lib, P/Invoke, tokens)
          \--- WebGLBackend (JS bridge, JSON commands)
  |
  v   (later, every frame)
poll() -> callback runs -> Reply<T> / RoomEvent / RealtimeChange / SessionChange
```

Step by step for a normal call such as `realtime.get`:

1. The module (for example `Realtime.get`) builds a JSON object of parameters and calls `Calls.send(backend, "realtime.get", params, read, done)`.
2. `Calls.send` checks `done` is not null, calls `backend.call(method, json, ...)`. The backend gives the call a number (a token), starts it, and returns a request id (0 means it could not start).
3. Later the game calls `poll`. The backend runs the finished callbacks. `Calls.send`'s inner callback parses the body, runs the `read` function that turns JSON into the typed value (only if the call succeeded), and calls `done(new Reply<T>(answer, value))`.

For a room: `Rooms.join` asks the backend to join, gets a handle (a number) at once, builds a `Room`, then calls the `on_join` event so `AnsekaiBehaviour` can attach a `SyncRoom` before the first event. Events later arrive through `poll` into `Room.raise`, which updates `joined` and `ended` and fires `on_event`. `SyncRoom.heard` is one of the listeners of `on_event`.

Why tokens (NativeBackend): native code must never hold a managed C# object, because the garbage collector can move or free it. So C# keeps the callback in a dictionary and hands native code only a number. The native side gives the number back in the callback, and C# looks the callback up.

## Files

### `Runtime/Core/NativeBackend.cs` — the road to the native SDK (everything except WebGL)

The whole file is inside `#if !(UNITY_WEBGL && !UNITY_EDITOR)`: a WebGL build does not compile it. The class `NativeBackend` is `internal sealed` and implements `IBackend`. Every callback of the native library comes through `poll`, on the thread that polls. Static fields are shared by all clients: `pending_` (token -> `Pending`), `lock_` (one lock for all the dictionaries), `next_token_` (a counter, `++` under the lock), `session_listeners_`, `change_listeners_`, `room_listeners_`, `assigned_listeners_` (token -> game callback), and `open_` (every client that is open). The static delegate fields `callback_`, `session_callback_`, `change_callback_`, `room_callback_`, `assigned_callback_` hold the delegates the native library calls. They are kept in fields so the garbage collector never frees them while native code still has the pointer. Instance fields: `tokens_` (tokens of this client's waiting calls), `subscriptions_` and `rooms_` (native id -> token), `assigned_token_`, `session_token_`, `not_started_` (callbacks of calls that could not start), `client_` (the native client pointer; `IntPtr.Zero` after close).

#### `NativeBackend(AnsekaiOptions options, string sdk)` (constructor)
Makes the native client. It fills a `Native.Options` struct (after `ansekai_options_init` sets the defaults) with `timeout_ms`, `threads`, `insecure_tls` (as 1 or 0), and the strings `url`, `game_key`, `storage_path`, `ca_pem`, `sdk` converted to UTF-8 by `Utf8.alloc` (no `storage_path` with `memory_only`). It calls `ansekai_create`, and frees all the strings in a `finally` (the native SDK copies what it keeps). If the result is zero it throws `ArgumentException("the url and the game key are needed")`. On success it adds itself to `open_` under the lock. Called by `AnsekaiClient.make_backend` with `SdkInfo.kName` ("unity").

#### `close_all()` (internal static)
Copies `open_` under the lock, then disposes each client. Why: Enter Play Mode without a domain reload keeps static data, so a client the previous play run left open would still hold threads and callbacks. Called from `AnsekaiBehaviour` (see part 1) at startup.

#### `native_version()` (public static) and `version()`
Reads the version string of the native library with `ansekai_version` through `Utf8.read`. `version()` is the `IBackend` method that returns the same.

#### `Pending` (private sealed class)
What a call waits for: `done` (the game's callback) and `bytes` (true when the answer is a file body that must be copied out as a whole byte array).

#### `begin(done, bytes, start)` (private)
The heart of every call. Under the lock it makes a new token, stores a `Pending` in `pending_`, and adds the token to `tokens_`. Then it runs `start((IntPtr)token)`, which is the native call. If that returns 0 (could not start), it removes the token and puts `done` in `not_started_`; `poll` will run it with `cannot_start`. Returns the native request id (0 on failure).

#### `call(method, params_json, done)`
Starts a generic call: `ansekai_call` with the method name and the parameter JSON. Used by `Calls.send` and so by every module.

#### `upload(data, options_json, done)`, `upload_file(path, options_json, done)`
Start `ansekai_upload` (bytes in memory) and `ansekai_upload_file` (a file path the native side reads piece by piece). Called by `Storage.upload`, `Storage.replace`, `Storage.upload_file`.

#### `download(file_id, offset, length, done)`, `download_file(file_id, path, done)`
Start `ansekai_download` (the `bytes` flag is true here, so the result carries bytes) and `ansekai_download_file` (written to disk). Called by `Storage.download` and `Storage.download_file`.

#### `transfer_progress(request, out done, out total)`
Asks `ansekai_transfer_progress`; returns true while the transfer runs.

#### `cancel_transfer(request)`
Calls `ansekai_cancel_transfer`. Its callback then runs with "aborted" (as the `Storage.cancel` comment says).

#### `with_text(first, second, start)` (private static)
Turns up to two C# strings into native UTF-8 pointers, runs `start`, and frees both in a `finally`. A null string becomes a null pointer. Almost every method above uses it.

#### `cancel(request)`
Calls `ansekai_cancel`.

#### `poll()`
First it takes the callbacks in `not_started_` out under the lock and runs each with `AnsekaiResult(0, 0, "cannot_start", 0, "null", "")`. Then it calls `ansekai_poll(client_)` (which runs all native callbacks). Any callback may close the client: it stops there. `polling_` is up while the native poll runs; a client closed in it waits in `ending_` and is destroyed when the poll is over. Returns the count of callbacks that ran.

#### `protocol(module)`
Returns the connection ("https", "websocket" and so on) the native side uses for a module now; an empty string when the pointer is null (unclear: the exact values are native).

#### `content(language, done)`
Starts `ansekai_content`: the texts and remote config of a language.

#### `match(template_name, region, done)` and `cancel_match()`
`ansekai_match` waits in line for a room; `ansekai_cancel_match` ends every wait of this client.

#### `set_assigned_listener(listener)`
Replaces the "assigned" listener (the room the server sends this player to). Under the lock it removes the old token and makes a new one when `listener` is not null; then it calls `ansekai_on_assigned` with the static callback (or null to stop). Called by `Rooms.on_assigned`.

#### `join(room_id, binary, listener)`
Makes a token for the room listener, calls `ansekai_join` with the id, 1 or 0 for binary, and `room_callback_`. If the handle is 0 the listener is removed; otherwise `rooms_[handle] = token`. Returns the handle (0 means it could not start).

#### `room_send(room, message_json, done)` and `room_input(room, message_json)`
`room_send` is a normal call with a result. `room_input` is a fire-and-forget input that returns true if accepted (the native return value is turned to bool).

#### `room_leave(room)`
Removes the listener under the lock, then calls `ansekai_room_leave`.

#### `room_protocol(room)`, `room_time(room)`, `room_ping(room)`, `room_render_time(room, delay)`
Thin wrappers around the native functions of the same name. `Room.ping` turns a negative value into null.

#### `room_state_json(room)`
A two-step read: ask the native side for the needed size with a null buffer; if 0 it returns null; otherwise allocate that many bytes with `Marshal.AllocCoTaskMem`, ask again to fill it, read the UTF-8 text, and free it in a `finally`.

#### `sync_spawn(room, options, done)`
Copies every field of `SyncOptions` into a `Native.SyncOptions` struct (shape as int, radius, height, box, center, max speed, step, skin, position, rotation). The prefab name and the `data` JSON (`options.data?.to_json()`) are passed as text through `with_text`. Calls `ansekai_sync_spawn`. Called by `Room.sync_spawn`.

#### `sync_despawn(room, sync_object, done)`
Calls `ansekai_sync_despawn`.

#### `position_`, `rotation_`, `velocity_` (private arrays)
Kept in the instance so a move every frame makes no garbage. They are shared by `sync_move` and `sync_sample`, which is safe only because `poll` and these run on one thread.

#### `sync_move(room, sync_object, in pose)`
Copies the pose into the arrays and calls `ansekai_sync_move`. Returns false for an object that is not the caller's.

#### `sync_sample(room, sync_object, time, out pose)`
Calls `ansekai_sync_sample` which fills the arrays; builds a `SyncPose` from them. Returns false (and a default pose) before the first snapshot.

#### `subscribe(path, listener)` and `unsubscribe(subscription)`
`subscribe` registers a change listener under a token, calls `ansekai_subscribe`, and keeps `subscriptions_[id] = token` (removes the listener if the id is 0). `unsubscribe` drops the token under the lock and calls `ansekai_unsubscribe`.

#### `set_session_listener(listener)`
Like the assigned listener: one listener at a time, a null stops it. Called by the `AnsekaiClient` constructor with `auth.raise`.

#### `player_json()`
Same two-step size read with `ansekai_player`; returns null when nobody is signed in.

#### `closed` event, `is_closed()`
`closed` fires once at the end of `Dispose`. `is_closed()` is true when `client_` is zero.

#### `Dispose()`
Does nothing if already closed. Otherwise it calls `ansekai_destroy` (waiting calls are dropped WITHOUT their callbacks), sets `client_` to zero, and under the lock removes this client from `open_` and removes all its tokens from the dictionaries (calls, session, subscriptions, rooms, assigned). Then it fires `closed`. `Calls.wait` uses that event to cancel Tasks.
Inside a callback of its own poll the native client is destroyed only when that poll is over, nothing of this client is called in between.

#### `run(done, result)` (private static)
Runs a callback inside try/catch and logs the exception with `AnsekaiLog.on_error`. Rule in the code comment: an exception must never go through the frames of native code.

#### `on_room_event`, `on_assigned`, `on_change`, `on_session`, `on_result` (private static, `[MonoPInvokeCallback]`)
The functions native code calls. `[MonoPInvokeCallback]` (from `MonoPInvokeCallbackAttribute.cs`) is needed for IL2CPP. Each finds the listener by the token under the lock (returns quietly if the token is gone, for example after unsubscribe), then reads the native struct with `Marshal.PtrToStructure`, builds the C# event object (`RoomEvent`, `RealtimeChange`, `SessionChange`), and calls the listener in try/catch. JSON values that fail to parse become `JsonValue.kNull`. `on_result` removes the pending entry first (so a result runs once), copies the body bytes when `pending.bytes` is true (strings and bytes are valid only until the callback returns; an answer above 2 GB, or one the device has no memory for, ends with `out_of_memory` instead of an exception in native code), and builds an `AnsekaiResult` with request id, status, error, retry-after, body (or "null"), protocol and bytes.

### `Runtime/Core/Player.cs` — the signed-in player

#### `Player` (class)
The constructor `Player(id, email, verified = false)` just stores them. Fields `id`, `email` (null for a guest) and `verified`, true once the player proved the email with a code; a server before 1.21 doesn't say it, so it stays false. `is_guest` is true when `email` is null; a guest can later be upgraded to keep its id. `Player.from_json(json)` returns null when json is null, not an object, or has no string `id`; otherwise a new `Player`. Callers: `NativeBackend.on_session`, `WebGLBackend.dispatch`, the Auth module (part 1).

### `Runtime/Core/Plugins.cs` — the Plugins module

#### `Plugins` (partial class), constructor, `call(name, parameters, done)`
`call` sends method `plugins.call` with `{"name", "params"}` (params default to an empty object) and the reply value is `json["result"]`, so `Reply<JsonValue>.value` is what the plugin function returned. Returns the request id.

### `Runtime/Core/Realtime.cs` — the Realtime Database module

#### `RealtimeNode`
Value type for one node: `path`, `value`, `version` (rises with each write), `updated_at`, `access` ("public", "players", "shared" or "server"). `from_json` returns null if the JSON is not an object.

#### `RealtimePage`
`entries` and `next` (where the next page starts; null on the last page).

#### `RealtimeChange`
A change event: `subscription` (the id `subscribe` returned), `path`, `value` (null JSON on delete), `deleted`, `revision`.

#### `Realtime` (partial class) and its methods
- `get(path, done)` calls `realtime.get`, reads `json["node"]`. A missing path gives `not_found`.
- `list(path, done, after, limit)` calls `realtime.list`; `limit` is sent only if above 0 (0 = server's choice). Builds a `RealtimePage`.
- `set(path, value, done, version)` calls `realtime.set`; only a "shared" path accepts it from a client. `Data.with_version` (part 1) adds the version; version 0 means "must not exist".
- `delete(path, done, version)` calls `realtime.delete`; reply value is `true`; not_found when missing.
- `subscribe(path, listener)` throws `ArgumentNullException` for a null listener; a null path becomes "" (the whole game). Goes to `backend_.subscribe`; returns the id or 0. Changes come through `poll`; the client reconnects and catches up by itself.
- `unsubscribe(subscription)` stops it; a change still waiting is not delivered.

### `Runtime/Core/Reply.cs` — the answer type and the shared call helpers

#### `Reply<T>`
The constructor `Reply(result, value)` stores both. Holds `result` (raw `AnsekaiResult`) and `value` (typed, `default` if failed). `ok` and `error` read from the result. `not_found` is true for the error codes `ErrorCodes.kKeyNotFound`, `kPathNotFound`, `kFileNotFound`: asking for something missing is not a failure of the call.

#### `Calls.send<T>(backend, method, parameters, read, done)`
Throws `ArgumentNullException` for a null `done`. Calls `backend.call` with `parameters?.to_json()`. In the callback: if the answer is ok, it parses the body (`JsonValue.try_parse`) and runs `read`; an unparsable body gives `default` and does NOT throw (it is treated as a server failure). Then `done(new Reply<T>(...))`. Every module uses it.

#### `Calls.wait<T>(backend, start, cancel)`
Turns a callback call into a `Task<T>` (used by `AsyncCalls.cs`, part 1). Steps: throws if the token is already cancelled; if the backend is closed the Task is cancelled at once (a closed client is not polled, so "cannot_start" would never come); subscribes to `backend.closed` to cancel the Task if the client closes; starts the call; on cancel it calls `backend.cancel(request)` so the result says "aborted"; a `ContinueWith` removes the handlers when the Task ends. Trap: never block with `Wait` or `Result` on the thread that polls.

### `Runtime/Core/Room.cs` — one joined room

#### `Room` (partial class)
Made only by `Rooms.join` (internal constructor). Properties: `id`, `handle` (the number the SDK uses; events carry it), `joined` (true from Joined until the end or leave), `ended` (true once closed, kicked, lost, failed or left), `protocol` ("websocket", "webtransport", "tcp" or "udp"; null for a gone room), `time` (room clock in seconds since 1970; 0 for a gone room), `ping` (seconds; null while not measured, because the backend returns a negative value), `state` (the JSON object the room code wrote with `ansekai.room.state`; empty object if none), and the event `on_event`.

Methods:
- `send(message, done)`: sends JSON to the room code (`ansekai.on("message")`). `done` default is an empty function. A `JsonValue.of(new Vec3(...))` inside goes as a vector in the binary format.
- `input(message)`: send without waiting, for every-frame inputs; false when the room is gone.
- `leave()`: sets `joined=false`, `ended=true` and calls the backend. The room code hears "leave".
- `render_time(delay = 0.1)`: the room clock a little in the past, so others are drawn smoothly. The backend uses 0.1 when delay is 0 or less. Use it with a `Timeline`.
- `sync_spawn(options, done)`: makes an object this player moves (binary-format rooms only). Throws `ArgumentNullException` for null options or done. The reply value is the object number read from `body["object"]` (0 when failed).
- `sync_despawn(sync_object, done)`: removes one of its objects; others get SyncDespawned.
- `sync_move(sync_object, position, rotation, velocity)`: sends where the object is now (every frame, even when it stands still); false for an object that is not its own. After a SyncCorrected event, put the object where the event says; earlier moves are dropped.
- `sync_sample(sync_object, time, out pose)`: pose of another player's object at a room time, blended. False before its first snapshot.
- `raise(change)` (internal): called by `Rooms.join`'s listener. Joined sets `joined`; Closed, Kicked, Lost and Failed set `joined=false, ended=true`. Then it fires `on_event`.

### `Runtime/Core/RoomTypes.cs` — data types for rooms

#### `RoomConnection`
Reads `mode`, `delivery`, `encryption`, `key_exchange` (JSON key `keyExchange`) from the JSON. Mode is "websocket", "webtransport", "tcp" or "udp".

#### `RoomInfo`
Fields: `id`, `template`, `region`, `tick_rate`, `players`, `max_players`, `closes_in` (seconds of lifetime left), `url` (server the room runs on; empty when it is the game's home), `connection`, `json` (original). The constructor is private. `RoomInfo.from_json(json)`: null for null; if the JSON has an object at `"room"` it uses it, otherwise the JSON itself (matching and listeners give the room directly). Returns null unless the room has a string `id`.

#### `RoomRegion`, `RoomRegions`
`RoomRegion` has `name` and `probe` (a server of that region to ping; empty means the game's home; null means cannot be pinged). `RoomRegions` reads the list `regions` and `default` (the region used when a player picks none).

#### `RoomEventType` (enum)
Joined=1 (data `{info, players}`), Message=2, State=3 (data `{set, removed, full, time}`; `Room.state` is already updated), Closed=4 (`{reason, result}`), Kicked=5 (can join again), Lost=6 (connection dropped, room not ended), Failed=7 (join failed, `error` says why), SyncSpawned=8, SyncDespawned=9, SyncCorrected=10, SyncAuthority=11 (data has `owner`, null for the server). The numeric values must match the native SDK because the backends cast the number to this enum.

#### `RoomEvent`
`room` (handle), `type`, `data`, `error` (only with Failed).

### `Runtime/Core/Rooms.cs` — the Rooms module

#### `Rooms` (partial class)
- `match(template, done, region)`: waits in line; the answer comes when matching opened a room, then join it. Without a region the fastest-answering region is used. A wait holds one thread of the client. Throws for a null `done`. Value is `RoomInfo.from_json(body)` or null.
- `cancel_match()`: leaves the line; every wait of the client ends with "aborted".
- `on_assigned(listener)`: hears when game code (for example a plugin calling `ansekai.rooms.create` with this player) sends the player to a room. The client asks every 2 seconds while a listener is set (as the code comment says). Null stops it.
- `current(done)`: the newest open room the player was sent to; null value when none (call `rooms.current`).
- `create(template, done, region, data)`: opens a room of a template that lets players do so (`rooms.create`); `data` goes to the room code.
- `list(done, template, region)`: open rooms (`rooms.list`).
- `regions(done)`: regions of the game (`rooms.regions`).
- `on_join` event: runs for every room this client joins, before its first event. `AnsekaiBehaviour` hooks `SyncRoom.attach` to it.
- `join(room_id, listener, binary = true)`: asks the backend to join, gets a handle, builds a `Room`, adds the listener, fires `on_join`, returns the room. Returns null when the handle is 0 (for example an empty id). Binary true speaks the smaller binary format with vectors; false speaks JSON. Note: the backend callback uses `room?.raise`, so an event before the room exists is ignored, but events only come through poll, so the room exists first.

### `Runtime/Core/SdkInfo.cs`
#### `SdkInfo.kName` = "unity"
Sent to the server as the name of this SDK; the game owner can turn an SDK off by this name.

### `Runtime/Core/SessionChange.cs`
#### `SessionReason` (enum)
SignedIn=1, SignedOut=2, SessionEnded=3 (error is "not_signed_in" or "token_expired"), Upgraded=4 (guest got an email or Google, or the player proved or changed the email, same player).
#### `SessionChange`
`reason`, `player` (null when nobody is signed in), `error` (only for SessionEnded). Fired through `Auth.raise`.

### `Runtime/Core/Storage.cs` — the Storage module (files of the signed-in player)

#### `StoredFile`
`id` (never changes, even when bytes are replaced), `name`, `content_type`, `size`, `etag` (SHA-256 of the bytes), `access` ("private", "players" or "public"), `folder`, `owner_id` (null for a file of the panel or a plugin), `created_at`, `updated_at`. `from_json` returns null if not an object.
#### `StoredFolder`
`name`, `path`, `files` and `bytes` (counted at any depth).
#### `FilePage`
`files`, `folders` (only on the first page), `next` (pass as `after`; null on the last).
#### `UploadOptions`
`name`, `content_type`, `access`, `folder`; a field left out takes the server's choice. `to_json(replace_id)` (internal) makes `{name, contentType, access, folder, id}`.
#### `DownloadedFile`
`path`, `size`.
#### `TransferProgress` (struct)
`running`, `done`, `total` (0 while unknown). `fraction` is `done/total` capped at 1, and 0 when total is 0.
#### `Storage` (partial class)
- `upload(data, options, done)`: bytes are copied before it returns. Checks arguments with `check` (throws `ArgumentNullException`).
- `upload_file(path, options, done)`: read a piece at a time. Options may be null (a default is used). Without a name the file name of the disk is used.
- `replace(id, data, options, done)`: new bytes under the same id; links keep working. It uses the same backend `upload` with the id in the options. `options` may be null here (a default is used); `data` and `done` may not.
- `download(id, done, offset, length)`: bytes into memory; length 0 reads to the end. Value is `body_bytes` (an empty array if the native side gave none) when the call succeeded, and null when it failed.
- `download_file(id, path, done)`: written a piece at a time; a broken download keeps `path.part` and the next one to the same path goes on.
- `progress(request)`: ask every frame for a bar.
- `cancel(request)`: callback runs with "aborted".
- `info(id, done)`: `storage.info`; not_found if missing or not visible.
- `list(done, folder, player_id, after, limit)`: `storage.list`, newest first; `folder` "" is the root, null counts every folder; `player_id` reads another player (only public files answer).
- `update(id, done, name, access, folder)`: `storage.update`; null fields stay.
- `move(id, folder, done)`: update with a folder (null becomes "").
- `delete(id, done)`: `storage.delete`; id never comes back.
- `url(id, done, expires_in)`: a link that works without a key until it expires; 0 takes the server's choice.
- `check(data, options, done)` and `finish(answer, done)`: private helpers (null checks; turn the answer into a `Reply<StoredFile>`).

### `Runtime/Core/Sync.cs` — data types of synced objects
#### `SyncShape` (enum): Capsule=0, Sphere=1, Box=2 (the shape the server checks moves with).
#### `Quat` (struct): x, y, z, w; `identity`; `ToString`.
#### `SyncOptions`
Defaults: shape Capsule, radius 0.4, height 1, box (1,1,1), center zero, max_speed 0 (no speed check), step 0.3 (stairs this high are no wall), skin 0.08, position zero, rotation identity. `prefab` is what other clients make for it; `data` is JSON up to 1 KB. All places are on the server axes (y up, right handed, meters); AnsekaiSync converts Unity's axes. Shape, max_speed, step and skin only count on servers up to Ansekai 1.18, on newer ones the template of the room says in the panel how a prefab is checked.
#### `SyncPose` (struct)
`position`, `rotation`, `velocity`. `from_json` reads `{position, rotation, velocity}`; a position may be `{"$v":[x,y,z]}` or a plain array; a rotation that is not an array becomes identity; w defaults to 1.

### `Runtime/Core/Timeline.cs` — smooth blending of snapshots
#### `Timeline`
Plain C#. Constructor `Timeline(count, kept_seconds = 1)`: throws for count <= 0; kept_seconds <= 0 becomes 1. `push(time, values)`: throws if values is null or too short; drops a snapshot whose time is no finite number; copies values; inserts in time order (an older one goes to its place); drops snapshots older than `newest - kept_seconds` but always keeps the two newest. `sample(time, output, angles = 0)`: false when empty; before the first or after the last snapshot returns that snapshot, a time that is no number gives the last; otherwise blends the two around the time. Bit i of `angles` marks number i as an angle in radians and it turns the short way (`Math.IEEERemainder`); only the first 32 numbers can be marked. `clear()` empties it. The read-only property `count` is the number of values in every snapshot. `sample` also throws `ArgumentException` when `output` is null or shorter than `count`. Private struct `Snapshot` holds time and values.

### `Runtime/Core/Utf8.cs`
`Utf8.alloc(text)` (null gives a zero pointer; else `StringToCoTaskMemUTF8`), `Utf8.free(pointer)` (ignores zero), `Utf8.read(pointer, size = -1)` (zero gives null; size -1 reads up to the closing zero). Whoever allocates must free.

### `Runtime/Core/Vec3.cs`
`Vec3` is a float x, y, z struct. JSON writes it as `{"$v":[x,y,z]}`, and the room code sees a vector. `AnsekaiUnityExtensions` (another file) converts it to `Vector3`; the core knows no Unity.

### `Runtime/Core/WebBridge.cs`
#### `IWebBridge` (internal interface)
What the browser's JavaScript gives C#: `command(name, args_json)` (returns JSON or null), `put(token, data)` (bytes of an upload, sent before the command), `take_size(token)` (bytes waiting, -1 for none), `take(token)` (bytes of a download; gone from the bridge after). Implemented by `JsBridge` in a build and by a node host process in tests.

### `Runtime/Core/WebGLBackend.cs` — the road for WebGL builds

No native library runs in a browser, so the Web SDK does the work. Commands go out as JSON, events come back through `poll`. No locking: a browser build has one thread. Tokens are `int`.

#### `WebGLBackend(bridge, options)`
Throws `ArgumentException` if url or game key is empty. Sends the command "start" with `url`, `gameKey`, `timeoutMs`, `memoryOnly`, and reads `version` (default "web"). Note: `storage_path`, `ca_pem`, `threads`, `insecure_tls` are not sent (a browser needs none of them).

#### `version()`, `ask(name, args)`
`ask` sends one command and parses the answer (null answer gives `JsonValue.kNull`). Everything below uses it.

#### `begin(done, bytes)`
Makes a token and stores a `Pending`.
The counter is static: one bridge serves the page, so a client that comes after another never uses a number the bridge may still hold an answer for.

#### `call`
If `params_json` is not a JSON object, the call cannot start: `done` goes to `not_started_` and 0 is returned (it runs in the next poll with `ErrorCodes.kCannotStart`). Otherwise the command "call" with token, method, params.

#### `cancel`, `poll`
`cancel` sends "cancel". `poll` runs the not-started callbacks, then asks "poll" and dispatches every event in `events`. A callback may close the client, what waits behind it is dropped, also a session change. Returns how many ran.

#### `dispatch(item)`
By `item["t"]`: "result" goes to `finish`; "session" builds a `SessionChange`; "change" finds the listener by token and builds `RealtimeChange` (value comes as a string and is parsed); "room" builds `RoomEvent`; "assigned" calls the listener with the room JSON string. Events with no listener are ignored.

#### `finish(item)`
Looks up the token (ignores unknown), removes it, and for a bytes call without error takes the bytes from the bridge (`take`; empty array if none). Builds the `AnsekaiResult` and runs the callback.

#### `run(action)`
try/catch with `AnsekaiLog.on_error`, so one failing callback does not stop the others in the same poll.

#### Simple methods
`protocol`, `set_session_listener` (only stores the listener, sends no command), `player_json` (null when `player` is JSON null), `subscribe` / `unsubscribe` (token and id maps), `upload` (bytes cross first with `bridge_.put`, then the command names them by token), `download`, `transfer_progress` (a download counts pieces of a megabyte, an upload is one request and moves only when it ends), `cancel_transfer` (same as cancel), `content`, `match`, `cancel_match`, `set_assigned_listener` (stores the listener and sends the command "assigned" with `on` true or false), `join` (returns 0 for an empty id), `room_send`, `room_input`, `room_leave`, `room_protocol`, `room_time`, `room_ping` (default -1), `room_render_time`, `room_state_json`.

#### `upload_file`, `download_file`, `unsupported`
A browser has no disk, so these send the command "unsupported" with a token; the result carries an error (unclear: the exact code comes from the JavaScript side).

#### `numbers(params float[])`, `sync_spawn`, `sync_despawn`, `sync_move`, `sync_sample`
`numbers` makes a JSON array of floats. `sync_spawn` sends options with the shape as `{kind: "sphere"|"box"|"capsule", radius, height, size, center}`, plus prefab, max speed, step, skin, position, rotation, and data if present. `sync_move` returns the `ok` of the answer. `sync_sample` returns true only if a pose object came back.

#### `closed`, `is_closed()`, `Dispose()`
`is_closed()` returns the `closed_` flag. `Dispose` does nothing if already closed; otherwise it sets `closed_`, sends "close", clears all dictionaries and fires `closed`. Waiting callbacks are dropped.

### `Runtime/SyncRoom.cs` — the synced objects of one room (Unity side)

#### `SyncRoom` (internal sealed class)
Holds `room`, a map `objects_` (object number -> `AnsekaiSync`; a null value means the prefab was not found and nothing draws it) and `missing_` (names already warned about, so each warning shows once). A static list `rooms_` holds all attached rooms.

#### `attach(room)` (static)
Makes a `SyncRoom`, adds it to `rooms_`, subscribes `heard` to `room.on_event`. Called through `Rooms.on_join` set up in `AnsekaiBehaviour`.

#### `current` (static property)
Returns the newest room that is `joined`. Before that, it ends every room whose `Room.ended` is true (this closes rooms left without an event). Used by `AnsekaiSync` to know where a new own object goes. Null when none.

#### `forget_all()` (static)
Clears `rooms_`; for Play Mode without a domain reload. Called by `AnsekaiBehaviour`.

#### `add(sync_object, owner)`, `remove(sync_object)`
Register or remove an object in the map.

#### `heard(change)` (private)
Reads `data["object"]` then switches on the event type:
- SyncSpawned: `make`.
- SyncDespawned: removes it, and destroys the GameObject unless it is the player's own (`is_mine`).
- SyncAuthority: only for objects with `Authority.Server`; calls `authority_changed(owner == this player id, pose)`.
- SyncCorrected: only for own objects; calls `correct(pose)`.
- Closed, Kicked, Lost, Failed: `end()`.

#### `make(sync_object, data)` (private)
Ignores objects already known. If `data["authority"]` is "server", the object is in the scene already: it finds it with `AnsekaiSync.placed(key)`, warns once if none ("export the scene again"), calls `bind_world`, and stores it (null if missing). Otherwise it finds the prefab by name with `AnsekaiBehaviour.find_prefab` (only from Synced Prefabs). A name without a prefab, or a prefab without `AnsekaiSync` on its root, is not made: it warns how to add it and stores null. Else it instantiates the prefab at the pose (converted with `from_server_axes`), and calls `become_copy` on its `AnsekaiSync`. The warnings go through `warn(name, message)`: once for each name and for 16 names in a room (`kMaxMissing`), since other players choose the names.

#### `end()` (private)
Unsubscribes from the room, removes itself from `rooms_`, calls `room_ended()` on every live object (on a copy of the list), clears the map.

## Settings, constants and limits

| Name | Value | Meaning |
|---|---|---|
| `SdkInfo.kName` | "unity" | SDK name sent to the server |
| `ErrorCodes.kCannotStart` | "cannot_start" | result error when a call could not start |
| `ErrorCodes.kKeyNotFound` / `kPathNotFound` / `kFileNotFound` | "key_not_found", "path_not_found", "file_not_found" | what `Reply.not_found` checks |
| `SyncOptions.radius` | 0.4 | default capsule/sphere radius |
| `SyncOptions.height` | 1 | straight part of a capsule |
| `SyncOptions.box` | (1,1,1) | default box size |
| `SyncOptions.step` | 0.3 | stairs this high are no wall |
| `SyncOptions.skin` | 0.08 | touching a wall this close is no hit |
| `SyncOptions.max_speed` | 0 | 0 means no speed check, only counts on servers up to Ansekai 1.18 |
| `SyncOptions.data` | up to 1 KB JSON | sent to other clients with the spawn |
| `Room.render_time` delay | 0.1 s | default; used when delay <= 0 |
| `Timeline` kept_seconds | 1 | default; <= 0 becomes 1; two newest always stay |
| `Rooms.on_assigned` poll | every 2 s | how often the client asks while a listener is set |
| `RoomEventType` | 1 to 11 | must match the native/Web SDK numbers |
| `SessionReason` | 1 to 4 | must match the native/Web SDK numbers |
| WebGL download piece | 1 MB | what `transfer_progress` counts |

## Things that bite

- Everything runs on the thread that calls `poll`. If nobody polls, no callback ever runs (the Task helper `Calls.wait` also waits for it). Never block on a Task with `Wait` or `Result` on that thread.
- `NativeBackend.Dispose` drops waiting calls WITHOUT running their callbacks. The Task helper cancels the Task through the `closed` event for that reason.
- A call that cannot start returns request id 0 and its callback runs in the NEXT poll with `cannot_start`, not at once.
- Callbacks that throw are caught and logged (`AnsekaiLog.on_error`); they do not stop other callbacks. Exceptions must never cross native frames.
- Native delegates must stay in static fields; if you make them local, the garbage collector frees them and the app crashes. Every native callback needs `[MonoPInvokeCallback]` for IL2CPP.
- The native strings and bytes in a callback are valid only until it returns. Copy them inside it (as `on_result` does).
- `position_`, `rotation_`, `velocity_` arrays in `NativeBackend` are shared by `sync_move` and `sync_sample`; do not call from another thread.
- `Room.leave` marks the room ended at once, but the backend may still deliver an event already waiting. `NativeBackend.room_leave` removes the listener at once, so `on_room_event` drops such an event quietly (the token is gone).
- Enum numbers (`RoomEventType`, `SessionReason`, `SyncShape`) are cast from native numbers. Changing them breaks the native SDK and Web SDK match.
- A browser (WebGL) cannot use `upload_file` or `download_file`.
- `Rooms.join` returns null for an empty id; check it.
- In `SyncRoom`, a null value in `objects_` is deliberate (missing prefab or missing placed object); check for null before use.
- Positions in `SyncOptions` and `SyncPose` are in server axes, not Unity axes; convert with `from_server_axes` (part of the Unity extensions, another file).

## How to change it

1. **Add a new server call to a module** (for example a new Storage method): add a method in `Storage.cs` that builds a `JsonValue` object, calls `Calls.send(backend_, "storage.newname", parameters, read, done)`, and gives a typed result. No backend change is needed, because `call` is generic. Add a line under Unreleased in `CHANGELOG.md`.
2. **Add a new native function to the backends**: add it to `IBackend` (`Core/IBackend.cs`), implement it in `NativeBackend` (a P/Invoke declaration in `Core/Native.cs` plus a method using `with_text` and `begin` or a plain call) AND in `WebGLBackend` (a new command through `ask`, and a handler in the JavaScript bridge under `WebGL~`). Also in the test backend if the tests use one (unclear: where it lives).
3. **Add a new room event type**: add the value to `RoomEventType` in `RoomTypes.cs` with the same number as the native SDK, handle it in `Room.raise` if it changes `joined`/`ended`, and, if it is about synced objects, add a case in `SyncRoom.heard`.
4. **Add a new synced-object setting**: add a field to `SyncOptions` in `Sync.cs`, copy it in `NativeBackend.sync_spawn` (and add it to `Native.SyncOptions` in `Native.cs`) and in `WebGLBackend.sync_spawn`'s JSON. Read it in `AnsekaiSync` (see part 1).
5. **Add a new session or realtime event field**: add the field to the data class (`SessionChange` or `RealtimeChange`), read it in the matching `on_session`/`on_change` function of `NativeBackend` and in `WebGLBackend.dispatch`.
