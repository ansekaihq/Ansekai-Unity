# Architecture: unity-runtime (Runtime of Ansekai-Unity)

Index: [README](../../en/unity-runtime/README.md). Details: [part 1](../../en/unity-runtime/part-1.md), [part 2](../../en/unity-runtime/part-2.md). Turkish: [ARCHITECTURE.tr.md](ARCHITECTURE.tr.md).

The folder is `Ansekai/SDKs/unity/Runtime` in the Unity SDK repo (Ansekai-Unity). Words: **Ansekai** = the game backend; **main** = central server; **node** = extra regional server; **home** = the node where a room runs; **room** = one running match; **plugin** = server-side script a client can call; **Kumi** = visual scripting that writes **Luau**; **Tsunagi** = io_uring network engine; **Kura** = object store; **world** = exported physics scene the server checks moves with; **sync** = AnsekaiSync; **poll** = the per-frame function that runs callbacks.

## 1. The parts and how they talk

```
 game code
    |
    v
 AnsekaiBehaviour  (Unity component, Runtime/)          AnsekaiSync  <---->  SyncRoom (Runtime/)
    | makes (lazy)  | Update: poll()                         |  LateUpdate           ^ rooms.on_join += SyncRoom.attach
    v               v                                        v                       |
 AnsekaiClient (Core) ---- modules: auth data realtime cache content plugins storage rooms
    |                         |  build JsonValue params
    |                         v
    |                   Calls.send<T> (Reply.cs) / AsyncCalls (Task twins)
    v
 IBackend.call(method, json, done) -> request id
    |
    +-- NativeBackend (not WebGL) --P/Invoke (Native.cs)--> libansekai (C) --> network, own threads
    |
    +-- WebGLBackend (WebGL player) --IWebBridge/JsBridge--> JavaScript --> Web SDK --> network
```

Layers:
1. **Unity layer** (`Runtime/*.cs`): `AnsekaiBehaviour`, `AnsekaiIgnore`, `AnsekaiSync`, `AnsekaiUnityExtensions`, `SyncRoom`. Only these use `UnityEngine`.
2. **Core** (`Runtime/Core`): plain C#, no Unity reference. Client, modules, JSON, data types.
3. **Roads** (`IBackend` and its two implementations). The module code never knows which road it uses. `AnsekaiClient.make_backend` picks one at compile time: `#if UNITY_WEBGL && !UNITY_EDITOR` gives `WebGLBackend(new JsBridge(), options)`, else `NativeBackend(options, SdkInfo.kName)`.
4. **Native/Web SDK** (outside this folder): does the network, TLS and protocols.

Who calls whom (checked in the code):
- `AnsekaiBehaviour.make_client` -> `new AnsekaiClient(options)`, and subscribes `rooms.on_join += SyncRoom.attach`.
- `AnsekaiClient` constructor -> `make_backend`, builds the 8 modules, calls `backend_.set_session_listener(auth.raise)`.
- Modules -> `Calls.send(backend_, "module.method", params, read, done)`.
- `SyncRoom` -> `AnsekaiBehaviour.player_id`, `AnsekaiBehaviour.find_prefab`, `AnsekaiSync.placed`, `AnsekaiSync.become_copy`.

## 2. Main data flows

### 2.1 A normal call, for example `data.set`

```
game        Data.set          Calls.send         NativeBackend            libansekai        server
 |  set(k,v,done)  |               |                  |                      |               |
 |---------------->| JsonValue     |                  |                      |               |
 |                 |-------------->| backend.call --> begin():               |               |
 |                 |               |                  | lock; token=++next;  |               |
 |                 |               |                  | pending_[token]=done |               |
 |                 |               |                  | ansekai_data_set(.., token)--------> |-- request -->
 |<--- request id (ulong) ---------|<-----------------|                      |               |
 ... frames pass, nothing blocks ...                                          |<-- answer ----|
 |  Update -> client.poll -> ansekai_poll(client_) ---------------------------> runs on_result(token, result)
 |                                   on_result: lock, remove pending_[token], copy strings/bytes
 |                                   run(done, AnsekaiResult)   (exceptions caught, AnsekaiLog.on_error)
 |<-- done(Reply<T>)  (Calls.send parsed the body, read() made the value) -----------------------|
```

If the call cannot start (the native function returns request 0), `begin` removes the token and queues `done` in `not_started_`. The next `poll` runs it with `cannot_start` and status 0.

### 2.2 Session events

`AnsekaiClient` registers `auth.raise` as the session listener. The native library tells about `SignedIn`, `SignedOut`, `SessionEnded` (the server ended it: `not_signed_in` or `token_expired`) and `Upgraded` (a guest got an email or Google, or the player proved or changed the email, and stays the same player); `SessionReason` 1 to 4, numbers must match the native SDK. `on_session` in `NativeBackend` looks up the listener by token and calls it in `poll`; `Auth.on_session` fires; `Auth.player` is updated.

### 2.3 A room

```
Rooms.join(id, binary) --NativeBackend.join--> handle (number) at once
   |  builds Room, fires rooms.on_join --> SyncRoom.attach(room)  (before the first event)
   v
poll -> on_room_event(token, event) -> Room.raise -> updates joined/ended -> on_event
                                                         |-> SyncRoom.heard (spawn, despawn, state, world...)
Room.leave: marks ended at once; NativeBackend.room_leave removes the listener at once
```

`Rooms.match` and `on_assigned` use the matching service: `Rooms.on_assigned` asks again about every 2 seconds while a listener is set.

### 2.4 A synced object (AnsekaiSync)

```
Own player object (Authority.Player)                 Other client
 LateUpdate: spawn(room) once (retry 5 s after fail)       SyncRoom.heard(spawn event)
  -> room.sync_spawn(options()) ------ server ------>      make(): Synced Prefabs -> Instantiate
 every frame: room.sync_move(pose, velocity) ----->        AnsekaiSync.become_copy
                                                           LateUpdate: draw() <- Timeline blend of snapshots,
 server checks move (walls, speed, steps)                  delay_ = 0.1 s behind the room clock
   if bad -> correction event -> AnsekaiSync.correct -> on_corrected

Server-authority object (placed in the scene, key_): world arrives -> SyncRoom finds it by key (placed)
  touched -> held: send_held() sends Unity physics moves; the server still checks them
```

All positions on the wire are in server axes (z flipped). Convert with `to_server_axes` / `from_server_axes`.

## 3. State and where it lives

| State | Where | Lifetime |
|---|---|---|
| The client, `AnsekaiBehaviour.client_` | Memory, one per behaviour | From first use to `OnDestroy` |
| `current_` (newest behaviour), `placed_` (server objects by key) | Static memory | Until domain reload; `close_last_run` clears the SyncRoom side at Play start |
| `NativeBackend` statics: `pending_`, listener dictionaries, `next_token_`, `open_`, `lock_` | Static memory | Shared by all native clients of the process |
| Per backend: `tokens_`, `subscriptions_`, `rooms_`, `not_started_`, `client_` pointer | Memory | Until `Dispose` |
| Session (login) | A file for each server and game: `Application.persistentDataPath/ansekai-<16 hex>.json` (`SessionFile`, `AnsekaiOptions.storage_path`), written by the native library for the user of the machine alone; `localStorage` of the page in a WebGL build; memory with `memory_only` | Across runs |
| Player Data, Realtime, Cache, Storage, rooms | On the server (main/node), never in this module | Server-side |
| Room clock, snapshots | `Room` / native library / `Timeline` (1 s of snapshots) | While the room lives |
| Database | None here | - |

## 4. Threads and locks

- The game thread (the one that calls `poll`) runs all callbacks. The native library does the network on its own threads (`AnsekaiOptions.threads`, default 3) and only fills its queue; the callbacks do not run on those threads (they run inside `ansekai_poll`).
- `NativeBackend.lock_` is one static lock. It guards `pending_`, the listener dictionaries, `tokens_`, `open_`, `not_started_`, `next_token_`. Callbacks of the game are run OUTSIDE the lock (`on_result` removes the entry under the lock, then calls `run`). This keeps a callback that makes a new call from deadlocking.
- Native delegates are kept in static readonly fields (`callback_`, `session_callback_`, ...) so the garbage collector never frees them; each native callback has `[MonoPInvokeCallback]` for IL2CPP.
- `position_`, `rotation_`, `velocity_` arrays in `NativeBackend` are shared by `sync_move`/`sync_sample`: main thread only.
- `AnsekaiBehaviour.client` and everything in Unity code: main thread only. `WebGLBackend` has no lock: a browser build is single-threaded.
- Task twins complete inside `poll`; blocking on them with `Wait`/`Result` on the polling thread deadlocks.

## 5. How it fails and recovers

| Failure | What happens |
|---|---|
| url or game key empty | Constructor of `NativeBackend` / `WebGLBackend` throws `ArgumentException` ("the url and the game key are needed") |
| Call cannot start | Request id 0; callback in next poll with `cannot_start` |
| No network / no answer | `AnsekaiResult` with status 0: `network_error` when no server ran the call, `connection_lost` when it left and the connection broke before the answer, it may have run; also `timeout` after `timeout_ms` (default 10000), `certificate_error`, `tls_error` |
| Cancelled | `cancel(request)` -> callback with `aborted`; for Task: the token cancels the call; `closed` event cancels waiting Tasks |
| Callback throws | Caught in `run`, sent to `AnsekaiLog.on_error` (Debug.LogError in Unity); other callbacks continue |
| Rate limit | `rate_limited`, `retry_after` seconds in `AnsekaiResult` |
| Token ran out | `token_expired` arrives as a `SessionEnded` change (the player becomes null); whether the native library refreshes a token first: (unclear: not in this folder) |
| `Dispose` / `OnDestroy` | `ansekai_destroy`, pending callbacks dropped WITHOUT running; tokens removed; `closed` raised. Inside a callback the native client goes when the poll is over |
| Editor Play without domain reload | `close_last_run` closes every open native client (`NativeBackend.close_all`) and clears `SyncRoom` |
| Synced spawn fails | Warning logged, retry after 5 s; `sync_needs_binary` means the room was joined without binary |
| Move rejected by server | Correction event: `AnsekaiSync.correct` moves the object back, raises `on_corrected` |
| Room left | `Room.leave` marks ended; late events are dropped quietly (token gone) |
| Transfer stopped | A stopped download goes on where it stopped (`StorageTests`) |
| Reconnect of room/connection | (unclear: done inside the native/Web SDK, not in this folder) |

## 6. Security boundaries

- The client trusts the server for results, but the server never trusts the client: sync moves are checked by the server (walls, speed, steps) and corrected; this module only sends poses. The shape and the speed a prefab is checked with are in the template of the room, what this module sends for them only counts on servers up to Ansekai 1.18.
- Other players name the prefab of their objects: only a prefab of Synced Prefabs with `AnsekaiSync` on it is made, and a room warns about 16 other names at most.
- Transport security (TLS, post-quantum key exchange, sealed Self packets) lives in the native/Web SDK. This module passes `insecure_tls`, which only skips checks for localhost / 127.x and cannot reach a remote host. `ca_pem` can be given in `AnsekaiOptions`.
- What it checks: `url`/`game_key` not empty; `method` and `done` not null in `AnsekaiClient.call`; `Rooms.join` returns null for an empty id; params must be a JSON object, else `cannot_start`.
- What it parses from outside: server bodies through `JsonValue.try_parse` (returns null for text that is not JSON instead of throwing; a missing path reads as null; text deeper than 300 levels is refused). Large 64-bit numbers lose precision above 2^53 because JSON numbers are doubles.
- The game key identifies the game; it sits in the scene (`game_key_`) and so in the build (whether it is secret: unclear, treat it as public).
- Native strings and bytes are copied before the callback returns; nothing keeps a pointer after that.
- A browser build cannot use `upload_file`/`download_file` (no disk).

## 7. Performance limits

- Poll once a frame is enough. Each call costs one dictionary entry and one lock.
- `AnsekaiOptions.timeout_ms` 10000, `threads` 3 (calls waiting on the network at once).
- `AnsekaiSync.data` up to 1 KB; a move is sent every frame even when still (so a lost correction comes again).
- `Timeline` keeps 1 s of snapshots (two newest always stay). Draw delay 0.1 s (`delay_`).
- `CacheOptions.ttl` max 30 days. WebGL download counts in 1 MB pieces.
- `Rooms.on_assigned` poll: every 2 s.
- Max sizes of messages and objects: (unclear: set by the server, not in this folder).

## 8. How it is tested

Tests are in `Ansekai/SDKs/unity/Tests~` (see [Tests~ architecture](../Tests/ARCHITECTURE.md)). `Tests~/Core.Tests` compiles `Runtime/Core/**` with xunit, against a real server for most tests:
- `JsonTests.cs` (JsonValue), `TimelineTests.cs` (Timeline), `SdkInfoTests.cs` (`SdkInfo.kName`), `WorldTests.cs` (world file, Editor side).
- `ClientTests.cs` (version, need url/key, network error in poll, callbacks on polling thread), `AsyncTests.cs` (Task twins, cancel), `AuthTests.cs`, `ModuleTests.cs` (content, data, cache, plugin), `StorageTests.cs` (bytes, files, progress, resume), `RoomTests.cs`, `SyncTests.cs`.
- `WebGLTests.cs` + `WebHost.cs`: runs `WebGLBackend` against the Web SDK through Node, to check both roads agree.
- `Tests~/Sample.Check` compiles `AnsekaiBehaviour`, `AnsekaiSync`, extensions and `SyncRoom` against `UnityStubs.cs`, so Unity-side files at least compile.
- Not covered by automatic tests as far as seen: the Unity-only behavior of `AnsekaiSync` inside a real scene (unclear).

## 9. How to add / change

1. **New call in an existing module** (say `Data.rename`): add the method in `Core/Data.cs`: build a `JsonValue` object, `Calls.send(backend_, "data.rename", params, read, done)`. Add `rename_async` in `Core/AsyncCalls.cs` (same partial class). The method name must exist on the server and in the native SDK. Add a test in `ModuleTests.cs`. Add a line to `CHANGELOG.md` under Unreleased.
2. **New module**: a `partial class` file in `Core/` with an internal constructor taking `IBackend`; a property and construction line in `AnsekaiClient`; twins in `AsyncCalls.cs`.
3. **New native function**: `[DllImport]` in `Core/Native.cs` (keep structs equal to `ansekai.h`), method in `IBackend`, implement in `NativeBackend` (use `with_text` + `begin`) and in `WebGLBackend` (a command through `ask`, plus a handler in the JavaScript bridge under `WebGL~`).
4. **New error code**: `const string` in `Core/ErrorCodes.cs`, exact text of the server/SDK.
5. **New room event type**: value in `RoomEventType` (same number as native), handle in `Room.raise` if it changes `joined`/`ended`, add a case in `SyncRoom.heard` if it is about synced objects.
6. **New synced-object setting**: field in `SyncOptions` (`Core/Sync.cs`), copy it in `NativeBackend.sync_spawn` and in `Native.SyncOptions`, and in `WebGLBackend.sync_spawn` JSON; read it in `AnsekaiSync.options`.
7. **New session/realtime event field**: field in `SessionChange` / `RealtimeChange`; read it in `NativeBackend.on_session` / `on_change` and `WebGLBackend.dispatch`.
8. **New setting on the component**: `[SerializeField]` in `AnsekaiBehaviour`, pass it in `make_client`, add to `AnsekaiOptions` and `Native.Options`/`NativeBackend` if native needs it.
9. **New device language**: entry in `kLanguages` in `AnsekaiUnityExtensions.cs`.
10. After any change: run the Core tests and the Sample.Check build; never add Unity types under `Core`.
