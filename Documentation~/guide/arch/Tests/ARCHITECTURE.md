# Architecture: unity-tests-webgl (Tests~, WebGL~, Samples~ of Ansekai-Unity)

Index: [README](../../en/unity-tests-webgl/README.md). Details: [part 1](../../en/unity-tests-webgl/part-1.md), [part 2](../../en/unity-tests-webgl/part-2.md). Turkish: [ARCHITECTURE.tr.md](ARCHITECTURE.tr.md).

Everything here lives in the Unity SDK repo (Ansekai-Unity, folder `Ansekai/SDKs/unity`). Folders ending in `~` are skipped by Unity, so none of it is in a game build. Words: **Ansekai** = the game backend; **main** = central server; **home** = server where a room runs; **room** = one running match; **plugin** = server-side script; **Kumi** = visual scripting that writes **Luau**; **Tsunagi** = io_uring network engine; **Kura** = object store; **world** = level used by the server to check moves; **sync** = AnsekaiSync.

## 1. The parts and how they talk

```
 Samples~/CubeParty          Tests~/Core.Tests (net8.0, xunit)        Tests~/Sample.Check (netstandard2.1)
 CubeParty.cs + cubes.luau    *Tests.cs, WebHost.cs, NativeLibrary.cs   compiles Core + AnsekaiBehaviour +
        |  (compiled by)             |            |                      extensions + AnsekaiSync + sample +
        +--------------------------> |            |                      Editor/** against UnityStubs.cs
                                     |            |
                        Compile Include "Runtime/Core/**" + Editor/World/WorldFile.cs + WorldUpload.cs
                                     |
              +----------------------+------------------------+
              | native road                                   | WebGL road
              v                                               v
   libansekai (C, via [DllImport("ansekai")],        WebGLBackend -> HostBridge (WebHost.cs)
   found by TestLibrary / ANSEKAI_LIB)                    | one JSON line stdin/stdout
              |                                           v
              |                                  node WebGL~/test/host.mjs
              |                                           v
              |                                  createBridge (WebGL~/bridge.mjs)
              |                                           v
              |                                  @ansekai/web 1.3.2 (Web SDK)
              +----------------------+--------------------+
                                     v
                       real Ansekai test server (ANSEKAI_URL, ANSEKAI_KEY)

 Tests~/Core.WebGL (netstandard2.1, define UNITY_WEBGL): only builds Core as WebGL sees it
 WebGL~/build.mjs: esbuild bundles entry.mjs (+ bridge + Web SDK) into Runtime/Plugins/WebGL/ansekai.jslib
 WebGL~/test/jslib.test.mjs: runs that jslib in node:vm with a fake Emscripten heap
```

The three .NET test projects share source: they do not copy it, they `Compile Include` the Core files by relative path. `Core.Tests` targets net8.0 (needs libansekai), `Core.WebGL` and `Sample.Check` target netstandard2.1 and are only built.

## 2. Main data flows

### 2.1 A native test call

```
test thread                         libansekai threads               server
 client.data.get(..., cb) ------->  starts request, returns id
 (id 0 = could not start)            ... network ...             <-> answer
 loop { client.poll(); sleep 5ms }
   poll() runs cb on THIS thread  <- answer queued inside the library
 assert on Reply (ok, error, status)
```

A failed start still answers through the callback in the next `poll()` with `cannot_start`. A dead address answers `network_error` with status 0. `Dispose()` drops what waits and cancels waiting Tasks.

### 2.2 A WebGL test call over the host process

```
WebGLTests -> WebGLBackend -> HostBridge.command(name, args_json)
   lock; write {"op":"command","name":..,"args":..}\n to node stdin; read one stdout line
host.mjs  -> bridge.command(name,args)  -> run(token, work): pending[token]=AbortController
   returns at once ({} or {handle}...). Work runs on in node.
later: client.poll() -> command("poll") -> {events:[{t:"result", token, ...}]} -> C# finishes the call
bytes:  put(token,b64) BEFORE upload;  take_size(token) then take(token) AFTER download
```

### 2.3 The real build (no tests)

C# -> `ansekai.jslib` (Emscripten pointers and strings) -> `createBridge` -> Web SDK -> HTTP/WebSocket -> server. The test path replaces the jslib by stdin/stdout with the same bridge code, so the logic under test is the same.

### 2.4 Cube Party

`Start()` builds the arena, creates `AnsekaiClient`, signs in (`auth.me_async`, else `guest_async`), lists or creates a room of template `cubes`, joins. Each frame: `client_.poll()`, draw other cubes with `sync_sample` at `render_time()`, move own cube locally and `sync_move`. On the server `cubes.luau` reads `ansekai.room.sync.position`, awards gems, writes `gems/<n>` and `players/<id>` state and broadcasts `pick`.

### 2.5 World upload test

`WorldFile` builds bytes in memory (`AWLD`, version 1, JSON size, JSON padded to 4, binary). `WorldUpload.send(url, game, key, name, bytes)` posts it with a deploy key; the server answers a version number; second upload is version 2 of the same world; an invalid world gives `invalid_world`; a wrong key gives 401.

## 3. State and where it lives

| State | Where | Lifetime |
|---|---|---|
| Server data (accounts, rooms, files, worlds, cache) | the test server, its database and Kura | outlives the run; tests use `unique(...)` names and delete what they make |
| Session of a player | memory, or a JSON file when `storage_path` / `ANSEKAI_STORAGE_FILE` is set | temp file, deleted in `finally` |
| Download resume state | `<target>.part` and `<target>.part.etag` next to the target | until the download completes |
| Bridge state (`events`, `pending`, `bytes`, `moving`, `rooms`, `subscriptions`, `client`, `counter`, `known`, `leaving`, `keeping`, `ended`) | memory of the node process (or the browser) | per bridge; gone on `close()` or process end |
| `HostBridge` | one `Process` + `lock_` | per `WebClient`; `Dispose` ends it |
| `ansekai.jslib` | generated file `Runtime/Plugins/WebGL/ansekai.jslib` | rebuilt by `npm run build` |
| `obj/`, `bin/` | MSBuild output | regenerated, never edited |
| Sample state | `Player`, `Other`, `players_`, `others_`, `gems_` in the MonoBehaviour; `players`, `gems` tables in `cubes.luau` | the play session / the room |

No database is touched by this module itself; it only talks to a server that has one. `CubeParty` with `new_player_each_run_` off writes `cube-party.json` under `Application.persistentDataPath`.

## 4. Threads and locks

- The SDK rule: **all callbacks and Task completions run on the thread that calls `poll()`**. `ClientTests` proves it by comparing managed thread ids. In Unity that is the main thread (`Update`), which is why `async void Start()` can touch the scene after an `await`.
- `HostBridge.send` takes `lock_`: one line out, one line in, one request at a time. There is no timeout: a hung node hangs the test.
- Inside node, the bridge is single-threaded (the JS event loop). `poll` returns the queue with `splice`.
- Waiting for a result in tests is always "poll, sleep 5 ms" with a time limit (15 s, 20 s, 30 s or 60 s), so a stuck test fails instead of hanging. The exception is `HostBridge.send` above.
- Storage tests set `AnsekaiOptions.threads` (3, or 1 for the queue test): how many transfers run at once inside the SDK.
- xunit may run test classes in parallel. All tests share one game on one server, so isolation is by `unique(...)` names, not by locks. (unclear: whether the project configures parallelism; no xunit config file was seen.)

## 5. How it fails and recovers

| Failure | What happens |
|---|---|
| Env vars missing, no node, no `node_modules/@ansekai` | tests skip (`Skip.IfNot`, `HostBridge.available`) |
| Server unreachable | `network_error`, status 0 (tests use `http://127.0.0.1:1`) |
| Call cannot start | id 0, `cannot_start` in next `poll` |
| Call cancelled | `aborted`; in the bridge `cancel` settles at once and the late real result is dropped by `settle` |
| Client disposed | waiting callbacks dropped, waiting Tasks cancelled; `close_all()` handles Unity play without domain reload |
| Callback throws | caught, logged through `AnsekaiLog.on_error`, later callbacks still run |
| Node process dies | `HostBridge.send` throws `InvalidOperationException("the bridge process ended")` |
| Bridge command fails | host answers `{error: ...}`; `HostBridge` throws |
| Download interrupted | `.part` + `.part.etag` kept; the next `download_file` continues |
| WebGL needs the disk | `unsupported_on_webgl` |
| Session lost on server | no sign out of the game is on its way, so the session event says `ended`, not `signedOut`, with the error of the call that heard it |

There is nothing to recover in this module itself: a failed run is run again. Server data left over from a crashed test is harmless because names are unique.

## 6. Security boundaries

- **What it trusts**: the test server named by the env vars, the node binary (`ANSEKAI_NODE` or the first `node` in `PATH`), and `WebGL~/node_modules`. The test server uses its own certificate, so the async tests set `insecure_tls = true`; `RoomTests` instead loads the server PEM from `ANSEKAI_TLS_CA` into `ca_pem`. Both are test-only choices.
- **What it checks**: that JSON parameters are escaped correctly (`escapes_what_a_game_puts_in_a_call`), that bad JSON is refused (`refuses_text_that_isnt_json`, `refuses_text_that_nests_too_deep`), that every server and game has its own session file and that memory only writes none (`SessionTests`), that a world only goes to an address that counts (`WorldTests`), that a room refuses faster moves and wall crossings (`SyncTests`, `max_speed`), that a switched-off SDK is refused (`kSdkOff`, header `X-Ansekai-SDK: unity-webgl/<version>`, separate switch for WebGL), that a world with NaN is refused (`invalid_world`), that a wrong deploy key gets 401, that a convex shape has at most 256 points.
- **Secrets**: the game key, deploy key and `ANSEKAI_GAME_ID` come only from environment variables, never from files in this module. The `Samples~/CubeParty` key field is empty by default.
- **Bridge input**: the C# side is trusted, so `command` does not validate beyond "unknown command throws". The host reads stdin only from its parent process.
- **Side effect warning**: the world upload test writes a real new world version on a real server.

## 7. Performance limits

- Download in the bridge moves in 1 MiB pieces (`kChunk`); this also sets the progress step. Upload through the Web SDK is one request, so progress changes only at the end.
- Storage tests move 3 MB (file), 12 MB (bridge) and 40 MB (queue, resume) of data; slow networks may hit the 60 s limit.
- Sample: cube `max_speed` 11 (for servers up to Ansekai 1.18), tick 16 per second, 6 gems, pick distance 1.1 m, `sync_move` sent every frame.
- The Core timeline keeps about 1 second of snapshots by default in the tests that set it (`new Timeline(1, 1.0)`).
- `jslib.test.mjs` uses a 1 MB fake heap and a jslib of more than 20000 characters is expected.
- Each bridge call over stdin/stdout costs one process round trip, acceptable for tests, not meant for speed.

## 8. How it is tested (test files)

| File | Needs |
|---|---|
| `SdkInfoTests.cs`, `JsonTests.cs` | nothing |
| `TimelineTests.cs` | `ANSEKAI_LIB` for the native comparison |
| `ClientTests.cs` (with `CloseAllTests`, which runs alone), `AsyncTests.cs` | `ANSEKAI_LIB`; some also `ANSEKAI_URL`, `ANSEKAI_KEY`, `ANSEKAI_KEY_OFF` |
| `AuthTests.cs`, `ModuleTests.cs`, `StorageTests.cs` | library + server + key |
| `CodeTests.cs` | no server: `ANSEKAI_LIB` for the native road, node and `WebGL~/node_modules` for the other |
| `RoomTests.cs` | plus server templates `unity_duel*`, `unity_pair`, and `ANSEKAI_TLS_URL`, `ANSEKAI_TLS_CA` |
| `SyncTests.cs` | `ANSEKAI_SYNC_TEMPLATE`, `ANSEKAI_SYNC_OBJECTS_TEMPLATE` |
| `WebGLTests.cs` | node, `WebGL~/node_modules`, server, key, `ANSEKAI_KEY_OFF/_NONE/_ONLY_WEBGL` |
| `WorldTests.cs` | four tests need nothing; the live one needs `ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY` |
| `WebGL~/test/jslib.test.mjs` | a built `ansekai.jslib` |

Commands (from the CI workflow files): `dotnet test Tests~/Core.Tests`; `npm ci --ignore-scripts` and `npm test` in `WebGL~`; `dotnet build Tests~/Core.WebGL`; `dotnet build Tests~/Sample.Check` and again with `-p:Input=new`. The release workflow makes the package, checks its native libraries against `tools~/native.json` and runs `dotnet test Tests~/Core.Tests` and leaves `Tests~`, `WebGL~` out of the package tarball; a job of its own publishes that tarball.

## 9. How to add / change

1. **New native call test**: add a `[SkippableFact]` in the class of its module, `using var client = signed_in();`, call through `finish<T>`, assert `ok` or the exact `ErrorCodes` string, use `unique("name")`.
2. **Same test for WebGL**: add it to `WebGLTests` with `signed_in()` of that class; for disk features assert `unsupported_on_webgl`.
3. **Task twin**: add to `AsyncTests` and wrap with `pump(client, task)`.
4. **New env variable**: read it in the test, put it in `Skip.IfNot(...)`, document it in [part 1](../../en/unity-tests-webgl/part-1.md) and in the script that starts the test server (outside this module).
5. **New bridge command**: add a function to the `commands` table in `WebGL~/bridge.mjs` (`run(token, ...)` if it is async, a plain object if instant); add the C# caller in `Runtime/Core`; add a test in `WebGLTests`; `host.mjs` needs no change; run `npm run build` in `WebGL~`.
6. **New room event type**: add a number to `kRoomEvent`, a `room.on(...)` line in `join`, and the same number in the C# reader.
7. **Sample uses a new Unity API**: add the member to `Tests~/Sample.Check/UnityStubs.cs` and run `dotnet build Tests~/Sample.Check` (also `-p:Input=new`).
8. **World test**: add a `[Fact]` to `WorldTests.cs`, use `read(world.to_bytes(source))`; remember z flips and triangle winding reverses.
9. **Change Cube Party**: edit the Kumi graph (`cubes.kumi.json`) and regenerate `cubes.luau` (never edit it by hand); keep `kCube` equal to the Godot prefab name and the arena equal to the world in the panel.
10. **Upgrade the Web SDK**: change `@ansekai/web` in `WebGL~/package.json`, `npm install`, `npm run build`, run both test suites.
