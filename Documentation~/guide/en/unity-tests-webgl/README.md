# unity-tests-webgl: module index

Repo: Ansekai-Unity (the Unity SDK, folder `Ansekai/SDKs/unity`). Detailed notes: [part 1](part-1.md), [part 2](part-2.md). Architecture: [ARCHITECTURE.md](../../arch/Tests/ARCHITECTURE.md). Turkish: [README (tr)](../../tr/unity-tests-webgl/README.md).

## What this module is, in plain words

**Ansekai** is a backend for games: accounts, saved data, files, rooms and so on. This folder is its **Unity SDK**, the package a Unity game uses to talk to Ansekai. This module is not the SDK itself. It is everything that **proves the SDK works** and **shows how to use it**:

1. **`Samples~/CubeParty`**: a tiny multiplayer demo (every player is a cube, gems drop, first to touch scores). One C# script plus one server script (`cubes.luau`, written by **Kumi**, the visual scripting tool of Ansekai, which writes **Luau**, a small safe scripting language).
2. **`Tests~/Core.Tests`**: xunit tests (xunit is the common .NET test library) of the SDK "Core", the part with no `UnityEngine` reference, so plain `dotnet test` runs it without the Unity editor. Most tests talk to a real Ansekai test server.
3. **`Tests~/Sample.Check`** (with `UnityStubs.cs`) and **`Tests~/Core.WebGL`**: two projects that only have to **compile**. The first compiles the sample and the editor code against fake Unity types. The second compiles the Core the way a WebGL build does.
4. **`WebGL~`**: the JavaScript **bridge**. A Unity WebGL build runs in a browser and cannot use the native C library, so it reuses the Web SDK (`@ansekai/web`) through `bridge.mjs`. The folder also builds the `ansekai.jslib` file (via `build.mjs`) and has node tests.

Folders ending with `~` are ignored by Unity (it does not import them), so none of this ends up in a game build.

## Where it sits in the system

Words: **main** = the central Ansekai server. **home** = the server where a room runs. **room** = one running match. **plugin** = a script that runs on the server. **Tsunagi** = the io_uring network engine under the servers. **Kura** = the object store behind files. **world** = a level (floor, walls) the server uses to check moves. **sync** = AnsekaiSync, which keeps objects in step between players with the server checking the moves. **Self packet**, **link**, **loop**, **module**: server internals this module never touches directly.

```
CI (.github/workflows/ci.yml, release.yml)      developer (dotnet test, npm test)
        |                                                |
        v                                                v
  this module (Tests~, WebGL~, Samples~)  ----------------------------+
        |  calls                                                       |
        +--> Runtime/Core (the SDK Core, other module: unity-runtime)  |
        +--> Editor/World/WorldFile.cs, WorldUpload.cs (unity-editor)  |
        +--> libansekai (native SDK, C, loaded by ANSEKAI_LIB)         |
        +--> @ansekai/web 1.3.2 (Web SDK, node) via bridge.mjs         |
        +--> a real Ansekai test server (ANSEKAI_URL + ANSEKAI_KEY) <--+
```

Nobody in the product calls this module. Its callers are CI, the release workflow and the developer. It calls the SDK Core, the native library, the Web SDK and a live test server. The Cube Party sample is the only part users see: it is shipped as a Unity package sample.

## Files and where to read about them

| File | What it holds | Where |
|---|---|---|
| `Samples~/CubeParty/CubeParty.cs` | The whole Cube Party game, one MonoBehaviour | [part 1](part-1.md#samplescubepartycubepartycs--the-whole-cube-party-game-as-one-monobehaviour) |
| `Samples~/CubeParty/cubes.luau` | Server code of the room (written by Kumi): gems, scores, picks | [part 1](part-1.md#samplescubepartycubesluau--the-server-code-of-the-room-written-by-kumi) |
| `Tests~/Core.Tests/NativeLibrary.cs` | `TestLibrary`: finds `libansekai` for the tests | [part 1](part-1.md#testscoretestsnativelibrarycs--how-the-tests-find-libansekai) |
| `Tests~/Core.Tests/SdkInfoTests.cs` | One test: the SDK names itself `unity` | [part 1](part-1.md#testscoretestssdkinfotestscs--one-tiny-test) |
| `Tests~/Core.Tests/JsonTests.cs` | Tests of the SDK's own `JsonValue` | [part 1](part-1.md#testscoretestsjsontestscs--the-small-json-library-of-the-sdk) |
| `Tests~/Core.Tests/TimelineTests.cs` | Smooth-motion `Timeline`, managed vs native | [part 1](part-1.md#testscoreteststimelinetestscs--the-smooth-motion-buffer) |
| `Tests~/Core.Tests/ClientTests.cs` | Client, `poll()`, errors, dispose, cancel | [part 1](part-1.md#testscoretestsclienttestscs--the-client-and-its-call-machinery) |
| `Tests~/Core.Tests/AsyncTests.cs` | The `Task` twins of every call | [part 1](part-1.md#testscoretestsasynctestscs--the-task-twins-of-every-call) |
| `Tests~/Core.Tests/AuthTests.cs` | Register, login, guest, upgrade, saved session | [part 1](part-1.md#testscoretestsauthtestscs--sign-in-flows) |
| `Tests~/Core.Tests/CodeTests.cs` | A forgotten password, a proven and a changed email | [part 1](part-1.md#testscoretestscodetestscs-codes-by-mail) |
| `Tests~/Core.Tests/SessionTests.cs` | The file of a session, sessions in memory only | [part 1](part-1.md#testscoretestssessiontestscs--where-a-session-stays) |
| `Tests~/Core.Tests/FakeServer.cs` | A small HTTP server for a test | [part 1](part-1.md#testscoretestsfakeservercs--a-server-of-a-test) |
| `Tests~/Core.Tests/ModuleTests.cs` | Content, Data, Cache, Plugins, Realtime | [part 1](part-1.md#testscoretestsmoduletestscs--content-data-cache-plugins-realtime) |
| `Tests~/Core.Tests/RoomTests.cs` | Rooms over websocket, TCP, UDP, WebTransport, TLS | [part 1](part-1.md#testscoretestsroomtestscs--rooms-over-every-connection) |
| `Tests~/Core.Tests/StorageTests.cs` | File upload, download, resume, progress, cancel | [part 1](part-1.md#testscoretestsstoragetestscs--files) |
| `Tests~/Core.Tests/SyncTests.cs` | Synced objects and the anti-cheat | [part 1](part-1.md#testscoretestssynctestscs--synced-objects-and-the-anti-cheat) |
| `Tests~/Core.Tests/WebGLTests.cs` | The same SDK over the WebGL bridge | [part 1](part-1.md#testscoretestswebgltestscs--the-same-sdk-over-the-webgl-bridge) |
| `Tests~/Core.Tests/WebHost.cs` | `HostBridge`: runs the node bridge as a process | [part 2](part-2.md#testscoretestswebhostcs--runs-the-node-bridge-as-a-process-for-c-tests) |
| `Tests~/Core.Tests/WorldTests.cs` | World file (`AWLD`) format and upload tests | [part 2](part-2.md#testscoretestsworldtestscs--tests-of-the-world-file-the-unity-exporter-writes) |
| `Tests~/Core.Tests/obj/Debug/net8.0/.NETCoreApp,Version=v8.0.AssemblyAttributes.cs` | Generated (target framework) | [part 2](part-2.md#testscoretestsobjdebugnet80netcoreappversionv80assemblyattributescs--generated) |
| `Tests~/Core.Tests/obj/Debug/net8.0/Core.Tests.AssemblyInfo.cs` | Generated (assembly info) | [part 2](part-2.md#testscoretestsobjdebugnet80coretestsassemblyinfocs--generated) |
| `Tests~/Core.WebGL/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` | Generated (target framework) | [part 2](part-2.md#testscorewebglobjdebugnetstandard21netstandardversionv21assemblyattributescs--generated) |
| `Tests~/Core.WebGL/obj/Debug/netstandard2.1/Core.WebGL.AssemblyInfo.cs` | Generated (assembly info) | [part 2](part-2.md#testscorewebglobjdebugnetstandard21corewebglassemblyinfocs--generated) |
| `Tests~/Sample.Check/UnityStubs.cs` | Fake Unity API so the sample compiles without Unity | [part 2](part-2.md#testssamplecheckunitystubscs--fake-unity-api-so-the-sample-compiles-without-unity) |
| `Tests~/Sample.Check/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` | Generated (target framework) | [part 2](part-2.md#testssamplecheckobjdebugnetstandard21netstandardversionv21assemblyattributescs--generated) |
| `Tests~/Sample.Check/obj/Debug/netstandard2.1/Sample.Check.AssemblyInfo.cs` | Generated (assembly info) | [part 2](part-2.md#testssamplecheckobjdebugnetstandard21samplecheckassemblyinfocs--generated) |
| `WebGL~/bridge.mjs` | `createBridge`: pure logic between C# and the Web SDK | [part 2](part-2.md#webglbridgemjs--the-pure-logic-between-c-and-the-web-sdk) |
| `WebGL~/entry.mjs` | Entry the jslib bundles: `make(options)` | [part 2](part-2.md#webglentrymjs--what-the-jslib-bundles) |
| `WebGL~/test/host.mjs` | The bridge as a stdin/stdout process | [part 2](part-2.md#webgltesthostmjs--the-bridge-as-a-stdinstdout-process) |
| `WebGL~/test/jslib.test.mjs` | Checks the built jslib in a fake Emscripten | [part 2](part-2.md#webgltestjslibtestmjs--checks-the-generated-jslib-in-a-fake-emscripten) |
| `WebGL~/test/bridge.test.mjs` | Answers that come late, against the bridge itself | [part 2](part-2.md#webgltestbridgetestmjs--answers-that-come-late) |

## Key concepts

- **`poll()`**: nothing completes until the game calls `client.poll()`. It runs all callbacks and finishes all Tasks on the calling thread. A test loops on it with a time limit.
- **Backend**: the road a call takes. *Native* = `libansekai` through P/Invoke. *WebGL* = `WebGLBackend` through `HostBridge` into node and the Web SDK.
- **Skip, not fail**: a test without its environment variables (`ANSEKAI_LIB`, `ANSEKAI_URL`, `ANSEKAI_KEY`, ...) is skipped. A green run with everything skipped proves nothing, so check the skip count.
- **Results are values**: a failed call gives `ok == false` and an `error` code string (`ErrorCodes`); a call that cannot start gives request id 0 and still answers in the next poll with `cannot_start`.
- **Bridge protocol**: `command(name, json)`, `put/take_size/take` for bytes, and events collected by `poll`. Calls never block; the end of a call arrives as a `result` event with the caller's `token`.
- **World file `AWLD`**: Unity is left-handed, the server right-handed, so z flips sign.
- **Stubs**: fake Unity API shapes. They only have to compile; they do not run logic.

## Reading order for a newcomer

1. This file, then the first two sections of [ARCHITECTURE.md](../../arch/Tests/ARCHITECTURE.md).
2. [part 1](part-1.md), "How it works from start to finish" and the `CubeParty` entries. The game shows how the SDK is used.
3. [part 1](part-1.md): `ClientTests` then `AsyncTests` (the `poll()` rule), then `AuthTests`, `ModuleTests`.
4. [part 1](part-1.md): `RoomTests`, `SyncTests`, `StorageTests`.
5. [part 2](part-2.md): "How it works from start to finish", then `bridge.mjs`, `host.mjs`, `WebHost.cs`, then `WebGLTests` in part 1.
6. [part 2](part-2.md): `WorldTests`, `UnityStubs.cs`, `jslib.test.mjs`.
7. "Things that bite" and "How to change it" at the end of each part before you edit anything.
