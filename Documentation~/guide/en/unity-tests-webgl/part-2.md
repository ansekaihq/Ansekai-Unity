# unity-tests-webgl — part 2: host process, world tests, Unity stubs, and the WebGL bridge

## What this part is

Ansekai is a game backend (a server that gives games accounts, rooms, files, data and so on). This folder is its Unity SDK: a package a Unity game uses to talk to Ansekai. Part 2 of this module covers four things:

1. **A test helper in C#** (`Tests~/Core.Tests/WebHost.cs`) that starts the WebGL bridge as a node process, so the C# tests can use the WebGL road of the package without a browser or Unity.
2. **World file tests** (`Tests~/Core.Tests/WorldTests.cs`). A "world" is a file the Unity editor exports with the shapes of a scene (boxes, spheres, meshes, terrain) so the Ansekai server can run physics ("sync") on the same level. The tests check the file format and the upload.
3. **Unity stubs** (`Tests~/Sample.Check/UnityStubs.cs`): fake copies of the Unity API shapes so the sample code can be compiled with plain .NET, no Unity needed.
4. **The WebGL bridge** (`WebGL~/bridge.mjs`, `entry.mjs`, `test/host.mjs`, `test/jslib.test.mjs`). A WebGL build of Unity runs in a browser. There, C# cannot open sockets the normal way, so the package reuses the Web SDK (`@ansekai/web`, the JavaScript SDK). The bridge is the JavaScript glue between C# and the Web SDK.

Also in this chunk are four auto-generated `obj/` files (assembly info made by MSBuild). They are listed at the end; nobody edits them.

Words used here: **main** = the main Ansekai server; **room** = a live game session on a server; **plugin/Kumi** = server-side scripts (Luau or visual); **Tsunagi** = the io_uring network engine under the server; **Kura** = the object store behind files; **poll** = C# asks "what happened?" on every frame instead of being called back. **jslib** = a Unity WebGL file (`ansekai.jslib`) that holds JavaScript Unity pastes into the build.

## How it works from start to finish

The WebGL road, in a real build:

```
C# game code
   |  command(name, json)   put(token, bytes)   take_size / take
   v
ansekai.jslib  (pointers and strings of Emscripten; has bridge + Web SDK bundled by build.mjs from entry.mjs)
   v
createBridge(web, options)   <- bridge.mjs, pure logic
   v
Web SDK (Ansekai client) -> HTTP / WebSocket -> server
   ^
   +-- events queue  -> C# calls command("poll") each frame
```

The same road in the tests (no browser, no Unity):

```
xunit test (WebGLTests.cs)
   |  HostBridge.send(): one JSON line on stdin
   v
node WebGL~/test/host.mjs  -> createBridge(real @ansekai/web)
   |  one JSON line on stdout
   v
HostBridge returns the answer to C#
```

Rules of the protocol:
- Every call never blocks. `call` returns at once; the end of the call comes later as a `result` event with the same `token` (a number C# picked) in the next `poll`.
- `poll` returns `{ events: [...] }` and empties the queue, or `null` if there is nothing.
- Bytes (uploads and downloads) cross apart from JSON: `put(token, bytes)` before an `upload`, and `take_size` then `take` after a `download`.

World tests flow: build a `WorldFile` in memory, call `to_bytes(source)`, read the bytes back in the test (`AWLD` header, JSON, binary data) and check numbers. One extra test uploads the file to a real server with a deploy key.

## Files

### `Tests~/Core.Tests/WebHost.cs` — runs the node bridge as a process for C# tests

A top-level file with one class, `HostBridge`. It implements `IWebBridge` (the C# interface in `Runtime/Core/WebBridge.cs` that the SDK uses to reach the bridge: `command`, `put`, `take_size`, `take`) and `IDisposable`. It is used by `Tests~/Core.Tests/WebGLTests.cs` (grep found no other user). The tests that use it are skipped when node or the npm packages are missing.

#### `class HostBridge : IWebBridge, IDisposable`
Wraps one `System.Diagnostics.Process` (the node process) in field `process_`, and a `lock_` object. One request at a time goes through, because the protocol is "one line in, one line out".

#### `HostBridge(Process process)` (private constructor)
Stores the process. Only `start` makes one.

#### `static string folder`
Finds the `WebGL~` folder. It starts at `AppContext.BaseDirectory` (the test output folder, `Tests~/Core.Tests/bin/Debug/<framework>`) and walks up parent folders until one has a child named `WebGL~`. Returns the path, or `null` if none. No side effects.

#### `static bool available`
True only if all three hold: the folder is found, `WebGL~/node_modules/@ansekai` exists (so `npm install` was run), and `node()` finds a node binary. Tests call this to decide whether to skip.

#### `static string node()` (private)
Finds node. If env `ANSEKAI_NODE` is set and non-empty, it is used when the file exists, otherwise the result is `null` (it does not fall back to PATH in that case). If not set, it looks for a file named `node` in each directory of `PATH`. Returns `null` when nothing is found. (Edge: on Windows the file is named `node.exe`; this code only looks for `node`, so it would not find it there without `ANSEKAI_NODE`.)

#### `static HostBridge start(string storage_file = null)`
Starts `node WebGL~/test/host.mjs` with working directory `WebGL~`, stdin and stdout redirected, no shell. If `storage_file` is given it is passed as env `ANSEKAI_STORAGE_FILE`, which makes the host keep the saved session in that file (like localStorage in a browser) so a test can "restart the game" and still be signed in. Call `available` first: if node is missing, `node()` returns null and `ProcessStartInfo` will fail.

#### `JsonValue send(JsonValue request)` (private)
Under the lock: writes `request.to_json()` and a newline to stdin, flushes, reads one line from stdout. If the line is `null` it throws `InvalidOperationException("the bridge process ended")`. It parses the line; if the answer has an `error` key it throws `InvalidOperationException` with that text. Otherwise returns the parsed answer. It blocks until node answers (no timeout: a hung host hangs the test). Anything the host prints on stdout that is not a JSON line would break it.

#### `string command(string name, string args_json)`
Sends `{"op":"command","name":..., "args":...}` (args default `{}`). Returns the answer's `result` as JSON text, or `null` if the result is JSON null. Part of `IWebBridge`.

#### `void put(int token, byte[] data)`
Sends `{"op":"put","token":..., "b64": <base64>}`. Bytes travel as base64 because the line protocol is text.

#### `int take_size(int token)`
Sends `op: "take_size"`; returns the number from `result` (`-1` means no bytes).

#### `byte[] take(int token)`
Sends `op: "take"`; decodes `b64` from base64, or returns `null` when it is null. The host forgets the bytes after.

#### `void Dispose()`
Closes stdin (this ends the host, because its readline loop stops), waits up to 3000 ms, kills the process if it is still alive, ignores `InvalidOperationException` (already exited), and disposes the process object.

### `Tests~/Core.Tests/WorldTests.cs` — tests of the world file the Unity exporter writes

Class `WorldTests` (xunit). It tests `WorldFile` and `WorldUpload` (in `Editor/World/`, namespace `ansekai.editor`), described in Ansekai's `docs/worlds.md`. The file format, as the helper `read` shows: 4 ASCII bytes `AWLD`, a uint32 version (`1`), a uint32 JSON size, the JSON bytes, then padding to a multiple of 4, then binary data. Shapes in the JSON point into the binary part with `offset` values.

The main idea tested: Unity is left-handed (z forward), the server is right-handed, so z flips sign, quaternion x and y flip sign, and triangles are wound the other way.

#### `static (JsonValue json, byte[] data) read(byte[] file)` (private helper)
Asserts the magic `AWLD` and version `1`, reads the JSON size, computes where the data starts as `(12 + size + 3) / 4 * 4` (JSON padded to 4 bytes), parses the JSON, and returns it with the rest of the bytes. Used by the first three tests.

#### `static float number(byte[] data, int offset)` (private helper)
Reads a little-endian float at `offset`.

#### `static JsonValue source` (private property)
A fresh JSON object `{engine:"unity", version:"6000.0.32f1", scene:"Arena"}` that `to_bytes` takes to describe where the file came from.

#### `places_turn_from_the_axes_of_unity_to_those_of_the_server`
Adds a box with a rotation and a `Surface { friction, restitution }`, and a mesh with 3 vertices and 1 triangle. Checks: `world.bodies == 2`, `world.triangles == 1`, source engine is `unity`, box position z `3 -> -3`, rotation `(0.1, 0.2, 0.3)` becomes x `-0.1`, y `-0.2`, z `0.3`, friction `0.2` is written, the mesh body has no `friction` key (no surface given), the vertex z flips (`1 -> -1`), and indices `0,1,2` become `0,2,1`.

#### `a_terrain_starts_at_its_far_edge_with_its_rows_turned_around`
A 4x4 height grid with two non-zero samples; `heightfield("Hills", position, 4, 2, 3, heights)`. (Meaning of the numeric arguments 4, 2, 3: unclear from this file; the assertions suggest 4 is the resolution, 2 a scale in one axis and 3 the scale shown in `shape.scale[2]`.) Checks: terrain spans z 20..29 in Unity so the body position z is `-29`; samples are stored with rows reversed (`heights[3,2]=7` appears at the start of the data, `heights[0,1]=1` in the last row); `scale[2]` is `3`.

#### `an_object_that_moves_goes_with_its_key_apart_from_the_still_bodies`
Adds a still box, a dynamic sphere with `Moving { key = "ball", mass = 2 }`, and a kinematic box with `Moving { key = "door", kinematic = true }`. Checks: `bodies == 1`, `objects == 2`, `json.bodies` has 1 item, `objects[0]` has key `ball`, motion `dynamic`, mass `2`, z flipped; `objects[1]` motion is `kinematic`. A `Moving` with no key makes `sphere` throw `ArgumentException`.

#### `a_convex_has_at_most_256_points`
`convex` with 257 points throws `ArgumentException`. The limit is 256.

#### `a_world_only_goes_to_an_address_that_counts`, `a_world_whose_server_names_another_kind_of_address_stays_here`
`WorldUpload.server_of` with good and bad addresses, and an upload to a `FakeServer` that names an `ftp` home: `invalid_url`, only the ticket was asked.

#### `a_deploy_key_that_writes_exports_a_world_and_a_new_export_is_its_next_version` (SkippableFact, async)
A live test. It reads env `ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY` and is skipped (`Skip.If`) if one is empty. It builds a world with floor box, capsule, sphere, convex ramp (6 points), heightfield and a moving ball, uploads with `WorldUpload.send(url, game, key, "Unity Arena", bytes)`. Expects: `version 1`, `world.bodies 5`, engine `unity`, `world.locked` true. It adds a crate and uploads again: `version 2` and the same `world.id`. Then a world with a NaN-radius sphere is refused with `WorldUploadException` whose `error` is `invalid_world`. Last, a wrong key `ansekai_dk_wrong` gives status `401`. Side effects: it really writes a world to the server named by the env vars (it is the "next version" of an existing world with that name).

### `Tests~/Core.Tests/obj/Debug/net8.0/.NETCoreApp,Version=v8.0.AssemblyAttributes.cs` — generated

MSBuild output. Sets the assembly attribute `TargetFrameworkAttribute` to `.NETCoreApp,Version=v8.0` (".NET 8.0"). Do not edit; regenerated on every build.

### `Tests~/Core.Tests/obj/Debug/net8.0/Core.Tests.AssemblyInfo.cs` — generated

MSBuild output. Sets company/product/title `Core.Tests`, configuration `Debug`, version `1.0.0.0`, informational version `1.0.0+<commit hash>`. Do not edit.

### `Tests~/Core.WebGL/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` — generated

The same kind of file for the `Core.WebGL` project: target framework `.NETStandard,Version=v2.1` (this file is listed in the plan; its content is the standard attribute). Do not edit.

### `Tests~/Core.WebGL/obj/Debug/netstandard2.1/Core.WebGL.AssemblyInfo.cs` — generated

Assembly info for `Core.WebGL`: name `Core.WebGL`, `Debug`, `1.0.0.0`, informational version `1.0.0+<hash>`. Do not edit.

### `Tests~/Sample.Check/UnityStubs.cs` — fake Unity API so the sample compiles without Unity

CI (`.github/workflows/ci.yml`) runs `dotnet build Tests~/Sample.Check` (also with `-p:Input=new`) to check the sample code still compiles. Everything here is a shape only: "nothing here runs". Most methods return defaults (`null`, `0`, `default`) or do nothing. If the sample starts using a Unity member that is not stubbed, this build fails, and you add the member here. Each type is listed in source order; all are in `namespace UnityEngine` unless noted.

#### Attributes
`SerializeFieldAttribute`, `DisallowMultipleComponentAttribute`, `TooltipAttribute(string text)`, `RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType)` with enum `RuntimeInitializeLoadType { SubsystemRegistration }`. Empty attributes so `[SerializeField]` etc. compile.

#### `class Object`
`name`, static `Destroy`, `DontDestroyOnLoad`, `Instantiate<T>(original, position, rotation)` (returns the original), and `==`, `!=`, `Equals`, `GetHashCode`. Note `==` always returns `true` and `!=` `false` (the stub does not model Unity's "destroyed object equals null").

#### `static class Debug`
`LogError`, `LogWarning`, `LogException`: no-ops.

#### `class Component : Object`
`transform`, `gameObject` (null), `GetComponent<T>`, `GetComponentInParent<T>` (two overloads), `TryGetComponent<T>(out T)` (returns false).

#### `class Behaviour : Component`
Property `enabled`.

#### `class PhysicsMaterial : Object`
`dynamicFriction`, `bounciness`.

#### Colliders
`Collider : Component` (`enabled`, `isTrigger`, `attachedRigidbody`, `sharedMaterial`), `BoxCollider` (`center`, `size`), `SphereCollider` (`center`, `radius`), `CapsuleCollider` (`center`, `radius`, `height`, `direction`), `CharacterController : Collider` (`center`, `radius`, `height`), `WheelCollider` (empty), `Mesh : Object` (`vertices`, `triangles`), `MeshCollider` (`sharedMesh`, `convex`), `TerrainData : Object` (`heightmapResolution`, `size`, `GetHeights(x, y, width, height)`), `TerrainCollider` (`terrainData`). These are the members the world exporter and the sync sample read.

#### `class Rigidbody : Component`
`isKinematic`, `mass`, `velocity`, `position`, `rotation`.

#### `class MonoBehaviour : Behaviour`
Empty base for scripts.

#### `class GameObject : Object`
Constructor `GameObject(string name, params Type[] components)`, `transform`, `tag`, `scene`, `GetComponent<T>`, `GetComponentsInChildren<T>(bool)`, `AddComponent<T>()`, static `CreatePrimitive(PrimitiveType)`. Enum `PrimitiveType { Sphere, Cube, Plane }`.

#### `class Transform : Component`
`position`, `rotation`, `localScale`, `lossyScale`, `LookAt`, `SetPositionAndRotation`, `TransformPoint` and `TransformVector` (both return the input).

#### Rendering
`Renderer` (`material`, `sharedMaterial`), `Shader.Find`, `Material` (two constructors, `color`), `enum LightType { Directional }`, `Light : Behaviour` (`type`), `static RenderSettings.sun`, and in `UnityEngine.Rendering`: `RenderPipelineAsset` (`defaultMaterial` virtual) and static `GraphicsSettings.currentRenderPipeline`.

#### Math structs
`Vector2` (`x`, `y`, constructor, `zero`), `Vector3` (fields, constructor, `one`, `zero`, `normalized`, indexer, `Scale`, operators `+ - * /` `== !=`, `Equals`, `GetHashCode`), `Quaternion` (fields, constructor, `identity`, `Euler`, `*` for two quaternions and for quaternion times vector, `Inverse`), `Color` (constructor, `yellow`, `HSVToRGB`), `Rect` (constructor), static `Mathf` (`Rad2Deg = 57.29578f`, `Clamp`, `Max`, `Abs`). Operators return the left operand: no real math.

#### `class Camera : Behaviour`
Static `main` (null).

#### Input, random, time, GUI
Static `Input.GetAxisRaw`, `Random.Range` (returns min), `Time.deltaTime` and `unscaledTime` (0), `GUI.Label(Rect, string)`; later in the file `GUIContent(string, string)` and `GUILayout.Button(string)` (false).

#### `enum SystemLanguage`
The full list of Unity's language names, from `Afrikaans` to `Unknown`, so language code compiles.

#### `static class Application`
`persistentDataPath` and `dataPath` (empty string), `runInBackground` (get/set), `systemLanguage` (English), `unityVersion` (empty).

#### `namespace UnityEngine.InputSystem`
`KeyControl` (`isPressed`), `Keyboard` (static `current`, eight key fields: W, A, S, D and four arrows).

#### `namespace UnityEditor`
`PlayerSettings.Android.forceInternetPermission`; `SerializedProperty.stringValue`; `SerializedObject` (constructor, `FindProperty`, `ApplyModifiedProperties`); `MenuItem` attribute; `enum MessageType { None, Info }`; `EditorWindow : ScriptableObject` (`GetWindow<T>(bool, string)`, `Show`, `Repaint`); `EditorPrefs.GetString/SetString/DeleteKey`; `SessionState.GetString/SetString`; `EditorGUILayout` (`HelpBox`, `TextField`, `PasswordField`); `EditorGUI.DisabledScope` (an `IDisposable`).

#### `namespace UnityEditor.Build` and `UnityEditor.Build.Reporting`
`BuildReport`, `IOrderedCallback` (`callbackOrder`), `IPreprocessBuildWithReport` (`OnPreprocessBuild(BuildReport)`). Used by the build step that adds the Android internet permission (unclear: exact class that uses it is not shown in this chunk).

#### `namespace UnityEngine.SceneManagement`
`Scene` struct (`name`, `isLoaded`, `GetRootGameObjects`), static `SceneManager` (`sceneCount`, `GetActiveScene`, `GetSceneAt`).

#### `ScriptableObject` and `UnityEditor.SceneManagement.EditorSceneManager`
`ScriptableObject : Object` (empty); `EditorSceneManager.MarkSceneDirty(Scene)` returns true.

### `Tests~/Sample.Check/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` — generated

Target framework attribute `.NETStandard,Version=v2.1`. Do not edit.

### `Tests~/Sample.Check/obj/Debug/netstandard2.1/Sample.Check.AssemblyInfo.cs` — generated

Assembly info for `Sample.Check`, `Debug`, `1.0.0.0`, `1.0.0+<hash>`. Do not edit.

### `WebGL~/bridge.mjs` — the pure logic between C# and the Web SDK

No pointers and no Unity here, so node can test it. It exports one function, `createBridge(web, options)`. `web` is the module `@ansekai/web` (passed in so tests and the bundle can differ); `options` can hold `version`, `storage`, `fetch`. It returns an object with `command`, `put`, `size`, `take`.

Module-level constants:
- `kSession = { signedIn: 1, signedOut: 2, ended: 3, upgraded: 4 }` — the reason numbers in a `session` event.
- `kChunk = 1024 * 1024` — a download moves in 1 MB pieces, because the Web SDK reports no progress by itself; each piece is a progress step.
- `kRoomEvent = { joined: 1, message: 2, state: 3, closed: 4, kicked: 5, lost: 6, failed: 7, syncSpawned: 8, syncDespawned: 9, syncCorrected: 10, syncAuthority: 11 }` — type numbers of a `room` event. The C# side must use the same numbers.

#### `function triple(value)`
Turns a Vector3-like `{x,y,z}` into `[x,y,z]`; `[0,0,0]` for a missing value. The native SDK gives vectors as three numbers, so the C# core reads them the same.

#### `function synced(object)`
Copies a synced-object message and replaces `position` with a triple, and `velocity` with a triple only if present. Used for sync events and `sync_sample`.

#### `createBridge(web, options = {})`
Inside, from `web` it takes `Ansekai`, `AnsekaiError`, `Vector3`. State (all private to the bridge):
- `events` — array of what waits for the next poll.
- `pending` — `Map` token -> `AbortController` of a call that has not ended.
- `bytes` — `Map` token -> bytes (an upload before it starts, a download after it ends).
- `moving` — `Map` token -> `{done, total}` for running transfers.
- `rooms` — `Map` handle -> `{room, stops}`.
- `subscriptions` — `Map` id -> function that stops a realtime subscription.
- `client`, `counter` (shared counter for subscription ids and room handles), `known` (last player told about), `leaving` (sign outs of the game on their way), `keeping` (upgrades and codes by mail on their way), `ended` (the event of a session the server ended, until the call that heard it says why), `unwatch` (stops listening to the session).

Inner functions:

##### `toWire(value)`
Walks arrays and objects. An object `{"$v": [x,y,z]}` (how the server's JSON writes a vector) becomes a `Vector3`, since the binary format of the Web SDK has a class for it. Returns other values as they are.

##### `fromWire(value)`
The reverse: a `Vector3` becomes `{ $v: [x,y,z] }`; arrays and objects are walked. Used on everything that goes back to C#.

##### `failure(error)`
Makes the error part of a result. An `AnsekaiError` gives `{error: code, status, retryAfter}`; anything else gives `{error: "network_error", status: 0, retryAfter: 0}`.

##### `settle(token, controller, outcome)`
Ends a call. Does nothing when `pending` holds another controller for the token, or none: the call ended already, or it belongs to a client that closed. So a call never reports twice and a late answer never reaches another call. Otherwise it takes the token out of `pending` and `moving` and pushes `{t:"result", token, status:200, retryAfter:0, error:null, body:"null", protocol:"", ...outcome}`.

##### `run(token, work)`
Starts an async call. Makes an `AbortController`, stores it in `pending`, calls `work(signal, running)`; `running()` says whether the call still counts, so a download that was stopped keeps no bytes. On success settles with `body` as JSON (`null` for undefined). On error: `not_signed_in` or `token_expired` goes into the event in `ended`, then it settles with `failure(error)`.

##### `stop(token, controller)`
Aborts a call and ends it with `aborted`, for `cancel` and `cancel_match`.

##### `player_of(player)`
`{id, email, verified}` or `null`, `verified` is false when the server doesn't say it.

##### `keep(work)`
Runs `auth.upgrade` or `auth.confirm` and gives `{player}`. `keeping` counts it while it runs: such a call changes the account, the player and the session stay.

##### `watch_session()`
Registers `client.auth.onChange`. The Web SDK says who is signed in, not why it changed, so the bridge works out the reason from the previous player `known`: `before` undefined means this is the first call (saved session), ignore; someone = `upgraded` when it is the same player and an upgrade or a code by mail is on its way (`keeping`), else `signedIn`, over a player who was signed in already too; someone then no one = `signedOut` while a sign out of the game is on its way (`leaving`), else `ended`. It pushes `{t:"session", reason, player, error}`. The error of `ended` is `not_signed_in` until the call that heard of the end says which one it was, that happens before the next poll.

#### The `commands` table
Each command takes one object. Called through `command(name, args)`.

##### `start({url, gameKey, timeoutMs, memoryOnly})`
Creates the `Ansekai` client. Wraps `fetch` so every request carries the header `X-Ansekai-SDK: unity-webgl/<version>` (version `dev` if no `options.version`). This lets the game owner turn off WebGL builds apart from the Web SDK and other Unity platforms. Passes `options.storage` and `options.fetch` if given; with `memoryOnly` the client gets `memoryStorage()` instead and the session an earlier run left in the page is removed. Sets `known = undefined`, starts `watch_session`. Returns `{version}`. Must be called before every other command that uses `client`; calling another command first throws a JS TypeError (the host turns it into an `error` line). Calling `start` twice makes a second client without closing the first (unclear: no cleanup is done in this function).

##### `call({token, method, params})`
Runs any method by name through `run`. Special cases: `auth.register`, `auth.login`, `auth.guest`, `auth.google` (with `idToken`), `auth.upgrade` (Google if `idToken` is given, else email and password), `auth.confirm` (it gives the session its new player; a Web SDK without it ends with `unknown_method`, the other codes by mail do too), `auth.logout`, `auth.me`; room routes `rooms.create` (template, optional region and data), `rooms.list` (optional template and region), `rooms.current`, `rooms.regions`. All others go to `client.auth.call(method, toWire(input), false)`; the `false` means the server decides whether a player is needed (like the native SDK).

##### `cancel({token})`
Aborts the controller of that token and settles it at once with `status 0`, error `aborted`. Waits and transfers stop for real. Unknown or ended token: nothing.

##### `protocol({module})`
Returns `{value: client.protocolOf(module)}`: the protocol version string of a module (the test checks it is a string).

##### `player()`
Returns `{player}` of the current player.

##### `subscribe({token, path})`
Subscribes to a realtime path. Each change pushes `{t:"change", token, subscription, path, value (JSON text), deleted, revision}`. Returns `{id}`.

##### `unsubscribe({id})`
Calls and removes the stop function.

##### `content({token, language})`
Loads the content bundle (texts and remote config, saved on the device). If `client.content.load` returns falsy it fails with `no_content` (404). Result: `{version, language, texts, config}`.

##### `match({token, template, region})`
Matchmaking: runs `client.rooms.match(...)` with the abort signal and marks the controller `matching = true` so `cancel_match` finds it.

##### `cancel_match()`
Aborts and settles every pending call marked `matching` with `aborted`, then asks the server `client.rooms.cancel()` (errors ignored).

##### `assigned({token, on})`
Turns on or off the "a room was assigned to me" listener (`client.rooms.onAssigned`), which pushes `{t:"assigned", token, room}`. It first stops the old listener, kept as `commands.assigned.stop`.

##### `join({token, roomId, binary})`
Joins a room. Returns `{handle}` at once. When the join finishes, it listens to `message`, `state`, `closed`, `kicked`, `lost`, `syncSpawned`, `syncDespawned`, `syncCorrected`, `syncAuthority`, and pushes `room` events `{t:"room", token, handle, type, data, error}` using `kRoomEvent` numbers; then pushes `joined` with `{info, players}`. A failed join pushes `failed` with the error code. Format is `binary` or `json`.
A room the game let go while it was being joined is left as soon as it is there, and nothing of it is told.

##### `room_send({token, handle, message})`
Sends a message with `run`. If the room is not joined yet it fails with `aborted`.

##### `room_input({handle, message})`
Sends an input synchronously (fire and forget); returns `{ok}`; `ok:false` when no such room.

##### `sync_spawn({token, handle, options})`
Spawns a synced (physics) object. Numbers arrays become `Vector3`: shape `size` (default `[1,1,1]`), shape `center`, `position`. Fails with `room_not_found` if the room is missing. Returns `{object}`.

##### `sync_despawn({token, handle, object})`
Removes a synced object; `room_not_found` if no room.

##### `sync_move({handle, object, position, rotation, velocity})`
Sends a movement; returns `{ok}` from `room.syncMove` (false if no room).

##### `sync_sample({handle, object, time})`
Reads where the object is at that server time: `{pose}` or `{pose: null}`.

##### `room_leave({handle})`
Removes the room entry, runs every stop function, calls `room.leave()` ignoring errors.

##### `room_protocol`, `room_time`, `room_ping`, `room_render_time`, `room_state`
Small readers that return `{value}`: protocol of the room (or null), `serverTime()` (0 if none), `ping` (`-1` if none), `renderTime(delay)` (`delay` if > 0 else `0.1`; 0 if none), and `{state}` as an object made from the room's state map.

##### `upload({token, options})`
Takes the bytes saved by `put` for that token (empty if none), deletes them, records `moving {done:0,total}`. If `options.id` is set it replaces that file; otherwise uploads a new one with name, content type, access, folder. One request: progress shows the size and moves only at the end. Result `{file}`.

##### `download({token, id, offset, length})`
Gets file info (`file_not_found` 404 if none), computes the range (clamped to the file size, `length > 0` limits it), then reads in `kChunk` pieces, checking `signal.aborted` each turn. An empty piece fails with `storage_failed`. The bytes are stored in `bytes` for `take`; result body is `null`. Progress is in `moving`.
The bytes of a download that was stopped are dropped.

##### `progress({token})`
Returns `{running, done, total}`. `running` is true only while the call is pending.

##### `unsupported({token})`
Always fails with `unsupported_on_webgl` (for features that need a disk).

##### `close()`
Leaves all rooms, aborts every call that is on its way, stops subscriptions, turns `assigned` off, stops watching the session, closes the client and sets it to `null`. Then it empties `events`, `pending`, `bytes` and `moving`: the bridge serves every client of the page, and what was asked for one says nothing to the next.

##### `poll()`
Takes all events (`splice`) and returns `{events}` or `null` when empty.

#### The returned object
- `command(name, args = {})` — looks up the handler; unknown name throws `Error("unknown command <name>")`; returns the handler result or `null`.
- `put(token, data)` — stores upload bytes.
- `size(token)` — byte count or `-1`.
- `take(token)` — returns the bytes and deletes them, or `null`.

### `WebGL~/entry.mjs` — what the jslib bundles

Imports `@ansekai/web` and `createBridge`. Exports `make(options)` which returns `createBridge(web, { version: __WEB_VERSION__, ...options })`. `__WEB_VERSION__` is a constant esbuild replaces at build time (by `build.mjs`, not part of this chunk), so it names the Web SDK version (the dependency is `@ansekai/web` 1.3.2 in `package.json`). The jslib calls `make()` for one client.

### `WebGL~/test/host.mjs` — the bridge as a stdin/stdout process

Used by `HostBridge` above. It imports the real `@ansekai/web` and `createBridge`.

#### `fileStorage(path)`
Returns a storage object `{get, set, remove}` keeping a JSON map in a file (read on every call). `get` returns `null` if missing. Used when env `ANSEKAI_STORAGE_FILE` is set.

#### The main loop
Creates the bridge with `version: "test"`. Reads lines from stdin. Each line is JSON with `op`: `command` (answer `{result}`), `put` (base64 decoded; answer `{result:null}`), `take_size` (`{result}`), `take` (`{b64}` or `{b64:null}`), anything else gives `{error:"unknown op"}`. Any thrown error becomes `{error: String(error)}`. Each answer is one JSON line on stdout. It ends when stdin closes. Do not print debug text to stdout.

### `WebGL~/test/jslib.test.mjs` — checks the generated jslib in a fake Emscripten

Run with `npm test` in `WebGL~` (`node --test test/*.test.mjs`). It reads `Runtime/Plugins/WebGL/ansekai.jslib` (made by `build.mjs`) and runs it inside `node:vm`.

#### `load()`
Builds the fake: a 1 MB `HEAPU8`, `_malloc` (bump allocator that never frees), `_free` (records pointers in `freed`), `lengthBytesUTF8`, `stringToUTF8`, `UTF8ToString`, `mergeInto` (captures the library), `autoAddDeps`, `LibraryManager`, plus browser globals the Web SDK needs. It runs the jslib and exposes `$AnsekaiBundle` and `$AnsekaiHost` as globals (Emscripten does so for `$` names). `load({full})` makes `_malloc` give 0 while `full()` is true, like a heap without room. Returns `{library, heap, freed, text, read}` where `text` writes a string into the heap and returns its pointer.

#### Test "the file is the one build.mjs makes, with the Web SDK inside"
The jslib mentions `ansekai_web_command` and `ansekai_web_take_size`, the placeholder `//__BUNDLE__` is gone, and the file is longer than 20000 characters.

#### Test "a command goes in as JSON and comes back as JSON in the heap"
`start` returns a version string like `1.2.3`; `poll` with nothing returns pointer `0`; a `call` of `data.get` to `http://127.0.0.1:1` ends by itself with a `result` event whose `token` is 7 and `error` `network_error`.

#### Test "an error of a command shows in the console and never reaches C#, a full heap gives no answer and stays as it is"
An unknown command and broken JSON return 0 and write to `console.error`; with a full heap `protocol` returns 0 and no byte of the heap changes.

#### Test "text with letters outside ASCII crosses the heap whole"
A game key `çğış` goes through and `protocol` still returns a string.

#### Test "bytes cross by token"
300 bytes are put by pointer, the heap is wiped, `take_size` still says 300 (the bridge copied them), an unknown token says `-1`, `take` writes them to another pointer, after it `take_size` is `-1`, and `ansekai_web_free(1234)` calls `_free(1234)`.

The jslib exports tested here are `ansekai_web_command`, `ansekai_web_put`, `ansekai_web_take_size`, `ansekai_web_take`, `ansekai_web_free`.

### `WebGL~/test/bridge.test.mjs` — answers that come late

Also run by `npm test`. `page()` makes a bridge on the real Web SDK with a fetch whose answers the test lets go one by one (`next(path)`), `guest` signs one in.

- An answer for a client that closed doesn't reach the one after it, although both used the same token, and its bytes are gone.
- A download that was stopped leaves no bytes and no progress.
- A session the server ended comes as `ended` with its error, one the game signed out as `signedOut`.
- A sign in over a player who is signed in comes as `signedIn`, for the same player too, and only an upgrade as `upgraded`.
- A code by mail that was right comes as `upgraded` with the new player, for a proven and for a changed email. Skipped with a Web SDK that has none.
- A Web SDK from before the codes by mail starts and ends such a call with `unknown_method`.
- A room the game let go while it was joined is left.

## Settings, constants and limits

| Name | Value | Meaning |
|---|---|---|
| `ANSEKAI_NODE` | env, path | Node binary for `HostBridge` (if set and the file is missing, tests skip) |
| `ANSEKAI_STORAGE_FILE` | env, path | Makes `host.mjs` keep the session in a file |
| `ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY` | env | Live world upload test; skipped if empty |
| Host wait on exit | 3000 ms | `Dispose` waits, then kills node |
| `AWLD` / version `1` | file header | Magic and version of a world file |
| Convex point limit | 256 | `convex` throws above it |
| `kSession` | 1 to 4 | signedIn, signedOut, ended, upgraded |
| `kRoomEvent` | 1 to 11 | joined ... syncAuthority |
| `kChunk` | 1048576 bytes | Download piece size and progress step |
| Header `X-Ansekai-SDK` | `unity-webgl/<version>` | Names the SDK on every HTTP call |
| Room render delay default | 0.1 | Used when `delay` is not above 0 |
| `Mathf.Rad2Deg` | 57.29578f | Stub constant |
| Web SDK version | 1.3.2 (`package.json`) | Bundled into the jslib |
| jslib size check | over 20000 chars | Sanity check |
| Fake heap | 1 MB (`1 << 20`) | Heap in `jslib.test.mjs` |

## Things that bite

- `HostBridge.send` has no timeout and is serialized by a lock. A bridge that never answers hangs the test.
- `host.mjs` uses stdout for the protocol. Never `console.log` there.
- `HostBridge.node()` with `ANSEKAI_NODE` set never falls back to PATH.
- `put` must come before the `upload` command for the same token; `download` bytes must be taken with `take` after the result arrives, and `take` deletes them.
- Tokens are picked by C#. Reusing a token of a running call mixes their `pending`/`bytes` entries.
- `cancel` settles immediately with `aborted`; the late real result is dropped because `settle` compares the controller in `pending`.
- `room_send` on a room that has not finished joining fails with `aborted`; `sync_*` fails with `room_not_found`.
- `kRoomEvent`, `kSession` numbers must match the C# side (the C# files are in another chunk).
- `__WEB_VERSION__` exists only inside the bundle; running `entry.mjs` directly in node fails.
- `jslib.test.mjs` needs a built `ansekai.jslib`; run the build first.
- The stub `==` operators return constant values; do not trust them to test logic.
- The world upload test writes a real new version on a real server.
- The `obj/` files are generated; edits are lost.
- Windows: `node()` looks for `node`, not `node.exe`.

## How to change it

1. **Add a new bridge command** (for example `room_kick`): add a function to the `commands` table in `WebGL~/bridge.mjs`; if it is async use `run(token, ...)`, if it is instant return an object. Add the C# caller in the Runtime core (`Runtime/Core`, other chunk), and a test using `HostBridge.command` in `Tests~/Core.Tests/WebGLTests.cs`. `host.mjs` needs no change. Rebuild the jslib with `npm run build` in `WebGL~`.
2. **Add a new room event type:** add a number to `kRoomEvent`, add a `room.on(...)` line inside `join`, and add the same number in the C# reader.
3. **Add a new method to `call`:** add a `case` in the `switch` of `call`; otherwise it goes to `client.auth.call` by default.
4. **Make the sample compile with a new Unity API:** add the member to `Tests~/Sample.Check/UnityStubs.cs` in the right namespace and run `dotnet build Tests~/Sample.Check`.
5. **Add a world test:** add a `[Fact]` to `WorldTests.cs`, use `read(world.to_bytes(source))`; remember z flips and winding changes.
