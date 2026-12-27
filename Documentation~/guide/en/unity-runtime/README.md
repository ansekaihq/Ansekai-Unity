# unity-runtime (Runtime of Ansekai-Unity)

Folder: `Ansekai/SDKs/unity/Runtime` (repo Ansekai-Unity). Details: [part 1](part-1.md), [part 2](part-2.md). Architecture: [ARCHITECTURE.md](../../arch/Runtime/ARCHITECTURE.md). Turkish: [README.md](../../tr/unity-runtime/README.md).

## What this module is

**Ansekai** is a game backend: a server you rent for your game. It gives accounts, saves, files, shared data, server code and rooms. **Tsunagi** is the io_uring network engine under the server. **Kura** is its object store. **Kumi** is the visual scripting that writes **Luau** (the small language the server code runs in).

This module is the **Unity SDK runtime**: the C# code a Unity game links to talk to Ansekai. In plain words: you put one component (`AnsekaiBehaviour`) in your scene, and then you write `client.data.set(...)`, `client.rooms.join(...)` and so on. The module turns those calls into JSON, hands them to a road to the server, and later runs your callbacks.

Some project words you will meet:
- **main**: the central Ansekai server. **node**: an extra regional server. **home**: the node where one room runs.
- **room**: one running match or lobby that server code runs for a group of players.
- **plugin**: server code of the game that a client can call by name.
- **loop**: server code that runs on a timer (the client only sees its effects).
- **world**: the physics scene of a room, exported from Unity and used by the server to check moves.
- **sync**: AnsekaiSync, the opt-in feature that makes one Unity object the same object in every client of a room.
- **Self packet**: a sealed packet of the native transport; the Unity code never builds one, the native library does (see "where it sits").
- **poll**: the one function called every frame. Callbacks of finished calls run only inside it.
- **backend** (`IBackend`): a road to the server. There are two: `NativeBackend` and `WebGLBackend`.

## Where it sits in the system

```
 your game code ----> AnsekaiBehaviour / AnsekaiClient   (this module)
                           |
          +----------------+------------------+
          v                                   v
   NativeBackend                        WebGLBackend + JsBridge
   P/Invoke -> libansekai (C/C++)       JS bridge -> Web SDK (@ansekai/web)
          |                                   |
          +----------------+------------------+
                           v
                  Ansekai main / node (network, TLS, protocols)
```

- **Who calls it:** your game code; the Unity Editor world tools (`Editor/World`) share some files; the tests (see [Tests~ docs](../../arch/Tests/ARCHITECTURE.md)) compile `Runtime/Core/**` directly.
- **What it calls:** the native library `libansekai` (through `Native.cs`), or in a browser the JavaScript bridge. It does not talk to the network itself. The folder `Runtime/Core` has no reference to `UnityEngine`; only the files directly under `Runtime/` do.

## File table

| File | What it holds | Where to read |
|---|---|---|
| `Runtime/AnsekaiBehaviour.cs` | The Unity component: makes the client, polls it every frame, disposes it; holds the prefab list | [part 1](part-1.md#runtimeansekaibehaviourcs--the-unity-component-that-owns-the-client) |
| `Runtime/AnsekaiIgnore.cs` | Empty marker; the scene exporter skips the object | [part 1](part-1.md#runtimeansekaiignorecs--marker-component) |
| `Runtime/AnsekaiSync.cs` | Component that makes an object the same in every client of a room (Player or Server authority) | [part 1](part-1.md#runtimeansekaisynccs--make-an-object-the-same-in-every-client-of-a-room) |
| `Runtime/AnsekaiUnityExtensions.cs` | Vector3/Quaternion to core types and back, server axes, device language | [part 1](part-1.md#runtimeansekaiunityextensionscs--unity-types-to-core-types-and-device-language) |
| `Runtime/Core/AnsekaiClient.cs` | Entry point: makes the backend and the eight modules; call, cancel, poll, protocol, Dispose | [part 1](part-1.md#runtimecoreansekaiclientcs--the-entry-point-of-the-core) |
| `Runtime/Core/AnsekaiLog.cs` | One hook where SDK errors go (on_error) | [part 1](part-1.md#runtimecoreansekailogcs--where-sdk-errors-go) |
| `Runtime/Core/AnsekaiOptions.cs` | Start settings of a client (url, game key, timeouts, threads, TLS, storage path) | [part 1](part-1.md#runtimecoreansekaioptionscs--what-a-client-starts-with) |
| `Runtime/Core/AnsekaiResult.cs` | How a raw call ended: status, error, body, protocol, bytes | [part 1](part-1.md#runtimecoreansekairesultcs--how-a-raw-call-ended) |
| `Runtime/Core/SessionFile.cs` | The file a session stays in, one for each server and game | [part 1](part-1.md#runtimecoresessionfilecs--the-file-a-session-stays-in) |
| `Runtime/Core/ErrorCodes.cs` | Error code strings | [part 1](part-1.md#runtimecoreerrorcodescs--error-code-strings) |
| `Runtime/Core/JsonValue.cs` | Small JSON tree, reader and writer | [part 1](part-1.md#runtimecorejsonvaluecs--a-small-json-library) |
| `Runtime/Core/Auth.cs` | Accounts, guests, Google, codes by mail, session events, the signed-in player | [part 1](part-1.md#runtimecoreauthcs--accounts-and-guests) |
| `Runtime/Core/Cache.cs` | Values that go away: counters, locks, shared short-lived values | [part 1](part-1.md#runtimecorecachecs--values-that-go-away) |
| `Runtime/Core/Content.cs` | Texts per language and remote config | [part 1](part-1.md#runtimecorecontentcs--texts-and-remote-config) |
| `Runtime/Core/Data.cs` | Player Data: saves of the signed-in player | [part 1](part-1.md#runtimecoredatacs--player-data) |
| `Runtime/Core/AsyncCalls.cs` | Task twins (`*_async`) of every call | [part 1](part-1.md#runtimecoreasynccallscs--task-versions-of-every-call) |
| `Runtime/Core/IBackend.cs` | The interface every road to the server must implement | [part 1](part-1.md#runtimecoreibackendcs--what-a-road-to-the-server-must-do) |
| `Runtime/Core/JsBridge.cs` | WebGL road into JavaScript (DllImport of the browser side) | [part 1](part-1.md#runtimecorejsbridgecs--webgl-road-into-javascript) |
| `Runtime/Core/MonoPInvokeCallbackAttribute.cs` | IL2CPP helper attribute | [part 1](part-1.md#runtimecoremonopinvokecallbackattributecs--il2cpp-helper) |
| `Runtime/Core/Native.cs` | P/Invoke declarations, structs and delegates for libansekai | [part 1](part-1.md#runtimecorenativecs--pinvoke-to-libansekai) |
| `Runtime/Core/NativeBackend.cs` | The road to the native SDK: tokens, lock, listeners, rooms, sync, transfers | [part 2](part-2.md#runtimecorenativebackendcs--the-road-to-the-native-sdk-everything-except-webgl) |
| `Runtime/Core/Player.cs` | The signed-in player (id, flags) | [part 2](part-2.md#runtimecoreplayercs--the-signed-in-player) |
| `Runtime/Core/Plugins.cs` | Plugins module: call server code by name | [part 2](part-2.md#runtimecorepluginscs--the-plugins-module) |
| `Runtime/Core/Realtime.cs` | Realtime Database module and its types | [part 2](part-2.md#runtimecorerealtimecs--the-realtime-database-module) |
| `Runtime/Core/Reply.cs` | Reply<T> and the shared helpers Calls.send / Calls.wait | [part 2](part-2.md#runtimecorereplycs--the-answer-type-and-the-shared-call-helpers) |
| `Runtime/Core/Room.cs` | One joined room: send, input, leave, time, state | [part 2](part-2.md#runtimecoreroomcs--one-joined-room) |
| `Runtime/Core/RoomTypes.cs` | Data types for rooms (connection, info, regions, events) | [part 2](part-2.md#runtimecoreroomtypescs--data-types-for-rooms) |
| `Runtime/Core/Rooms.cs` | Rooms module: match, create, find, join, assigned listener | [part 2](part-2.md#runtimecoreroomscs--the-rooms-module) |
| `Runtime/Core/SdkInfo.cs` | The SDK name "unity" | [part 2](part-2.md#runtimecoresdkinfocs) |
| `Runtime/Core/SessionChange.cs` | Session change event and its reasons | [part 2](part-2.md#runtimecoresessionchangecs) |
| `Runtime/Core/Storage.cs` | Storage module: files and folders of the player, uploads and downloads | [part 2](part-2.md#runtimecorestoragecs--the-storage-module-files-of-the-signed-in-player) |
| `Runtime/Core/Sync.cs` | Data types of synced objects (shape, Quat, options, pose) | [part 2](part-2.md#runtimecoresynccs--data-types-of-synced-objects) |
| `Runtime/Core/Timeline.cs` | Blends snapshots smoothly for drawing others | [part 2](part-2.md#runtimecoretimelinecs--smooth-blending-of-snapshots) |
| `Runtime/Core/Utf8.cs` | UTF-8 strings to and from native memory | [part 2](part-2.md#runtimecoreutf8cs) |
| `Runtime/Core/Vec3.cs` | Plain 3D vector with no Unity reference | [part 2](part-2.md#runtimecorevec3cs) |
| `Runtime/Core/WebBridge.cs` | IWebBridge: the interface under WebGLBackend | [part 2](part-2.md#runtimecorewebbridgecs) |
| `Runtime/Core/WebGLBackend.cs` | The road for WebGL builds: JSON commands to the Web SDK | [part 2](part-2.md#runtimecorewebglbackendcs--the-road-for-webgl-builds) |
| `Runtime/SyncRoom.cs` | Synced objects of one room on the Unity side | [part 2](part-2.md#runtimesyncroomcs--the-synced-objects-of-one-room-unity-side) |

## Key concepts

1. **Calls never block.** A call returns a request id at once; the callback runs later inside `poll` on the thread that polls. Id 0 means it could not start; the callback then runs in the next poll with `cannot_start`.
2. **One generic call.** Every module method builds a JSON string and calls `IBackend.call("data.set", json, done)`. A new server method usually needs no backend change.
3. **Tokens, not objects.** Native code never holds a C# object. `NativeBackend` keeps callbacks in a dictionary and gives native code a number (a token).
4. **Two roads, one behavior.** `NativeBackend` (all platforms but WebGL) and `WebGLBackend` give the same results and the same error codes.
5. **Server axes.** Synced objects and worlds use the server's axes (z flipped). Room messages keep Unity axes.
6. **Task twins.** `AsyncCalls.cs` adds `*_async` versions. Never `Wait()` or `.Result` on them on the polling thread.
7. **Lazy client.** `AnsekaiBehaviour.client` is made on first use; `Update` polls only an existing client.

## Reading order for a newcomer

1. Part 1, "What this part is" and "How it works from start to finish".
2. `AnsekaiBehaviour.cs`, `AnsekaiClient.cs`, `AnsekaiOptions.cs`, `AnsekaiResult.cs`, `ErrorCodes.cs` (part 1).
3. `JsonValue.cs`, then one simple module: `Data.cs` and `Auth.cs` (part 1).
4. `IBackend.cs`, then `Reply.cs` (`Calls.send`) in part 2.
5. `Native.cs` and `NativeBackend.cs`: tokens, lock, `poll` (part 1 and 2). Skim `WebGLBackend.cs` after.
6. `Rooms.cs`, `Room.cs`, `RoomTypes.cs` (part 2).
7. `AnsekaiSync.cs`, `SyncRoom.cs`, `Sync.cs`, `Timeline.cs` last: they are the hardest.
8. Then the "Things that bite" and "How to change it" sections of both parts, and the [ARCHITECTURE](../../arch/Runtime/ARCHITECTURE.md).
