# unity-editor — part 1: Editor scripts (Android permission, scene export, world file, upload) and the packaging tools

## What this part is

This part is everything in the Unity package (repo Ansekai-Unity, folder `SDKs/unity`) that does not run inside a game. It has two groups.

The first group is the `Editor` folder. Code in `Editor` only runs inside the Unity Editor (the program you use to build the game). It never ships with the player's game. It has three jobs: (1) make Android builds ask for the Internet permission, (2) add the menu **Ansekai > Export Scene...** that reads the still colliders of your open scenes and sends them to Ansekai as a "world", and (3) the two helper classes for that: `WorldFile` (writes the binary file) and `WorldUpload` (sends it by HTTP).

Some words first. **Ansekai** is the game backend (the server side: accounts, rooms, plugins, storage, physics). A **world** is the saved still collision shape of a level (boxes, spheres, meshes, terrains) that the server uses for physics and anti-cheat; it is shown in the **Worlds** tab of the panel (the admin web page). A **collider** is Unity's invisible physics shape. A **room** is one running match on the server. **Main** is the central Ansekai server that owns accounts and the API; the **home** of a game is the server (node) where that game lives; an upload goes to the main first for a ticket and then to the home. A **deploy key** is a secret key of a game that is allowed to write (made in the panel, Settings > Deploy keys). **AnsekaiSync** is a component that syncs a GameObject's position over the network; its **authority** says who moves it (player or server). **AnsekaiIgnore** is a marker component: put it on an object to keep it out of the export. **Native libraries** are the compiled C++ SDK core (from the repo Ansekai-Native) that the Unity package loads at run time.

The second group is `tools~`, four Python scripts used by the people who release the package (not by game developers). Unity skips any folder whose name ends with `~`, so these scripts are never imported as assets. They put native libraries into the package (`assemble.py`), name the release of Ansekai-Native they come from (`pin-native.py`), write the `.meta` files Unity needs (`make-meta.py`), and build the folder for the Unity Asset Store (`make-asset-store.py`).

## How it works from start to finish

Export of a scene:

```
You: Ansekai > Export Scene...            (SceneExport.open)
  -> window opens, fields load from EditorPrefs, the deploy key from SessionState (OnEnable)
  -> you press Export                       (OnGUI -> export)
       -> gather()  walks every loaded scene, every Collider
            -> unique_key()  gives each server-moved object a key
            -> add()  picks box/sphere/capsule/mesh/terrain
                 -> WorldFile.box/sphere/capsule/convex/mesh/heightfield
                      -> WorldFile.add  (axis flip z, JSON entry)
       -> world.to_bytes(source)   builds the "AWLD" file
       -> WorldUpload.send(...)
            1) POST {url}/api/worlds/ticket       (Bearer deploy key, body {"gameId"})
            2) POST {home}/api/worlds/upload?name=..&engine=unity
                   header X-Ansekai-Ticket, body = the file bytes
       -> status text in the window: "name vN: X bodies, Y that move, Z triangles"
```

Release of the package (people who publish it):

```
CI builds libraries in Ansekai-Native
  -> assemble.py <folder>   copies them to Runtime/Plugins/..., then runs make-meta.py
  -> make-meta.py           writes missing .meta files (md5 guids)
  -> commit/tag upm/vX.Y.Z
  -> make-asset-store.py <tag> <out>   lays the package under Assets/Ansekai, adds Samples and the PDF manual
```

## Files

### `Editor/AndroidInternet.cs` — forces the Internet permission on Android builds

The whole file is inside `#if UNITY_ANDROID`, so it only exists when the Editor's active platform is Android. Unity adds the Android `INTERNET` permission by itself only when a script uses Unity's own networking. This SDK connects from its native library, so Unity would not know, and every call would end with `network_error`. This class fixes that before each build. Namespace: `ansekai.editor`.

#### `AndroidInternet` (sealed class, implements `IPreprocessBuildWithReport`)
Unity finds every class that implements this interface and calls it before a build starts. Nobody calls it in code (grep: no callers, Unity does it). It has no fields.

#### `callbackOrder` (property, returns `0`)
Unity runs preprocess steps in order of this number, lowest first. `0` is the default and no ordering need is stated in the code.

#### `OnPreprocessBuild(BuildReport report)`
Sets `PlayerSettings.Android.forceInternetPermission = true`. Side effect: it changes a project setting (stored in the project's player settings), not just the one build, and it does so for every Android build of any game that has this package. The `report` argument is not used. Nothing can fail here that the code handles.

### `Editor/World/SceneExport.cs` — the "Export to Ansekai" window

An `EditorWindow` (a window in the Editor). Its comment states the rules: the still collision of the open scenes goes to the Worlds of the game as a locked world; a new export of the same world name is its next version. Every enabled collider that is not a trigger and has no Rigidbody goes in as a still body; one under `AnsekaiIgnore` stays out; an object with `AnsekaiSync` of authority Server goes in as an "object that moves" with its key; one with a player authority stays out. Namespace `ansekai.editor`. It uses `JsonValue`, `AnsekaiSync`, `AnsekaiIgnore`, `to_vec3`, `to_quat` from the runtime part of the package.

#### `kPrefix` (const string, `"ansekai.export."`)
Start of every EditorPrefs and SessionState key. The deploy key is a secret: it stays in the memory of the editor (`SessionState`) until it closes, never in the project nor in the preferences.

#### `kMaxHeightfield` (const int, `2049`)
The biggest terrain grid side (samples per side) the server takes. `add_terrain` halves finer terrains until they fit.

#### Fields `url_`, `game_id_`, `deploy_key_`, `name_`, `status_`, `sending_`
The text boxes, the message shown under the button (starts as an empty string), and a flag that is true while an upload is running (disables the button).

#### `open()` (static, menu item `Ansekai/Export Scene...`)
Opens (or focuses) the window with the title "Export to Ansekai", as a floating utility window (`GetWindow<SceneExport>(true, ...)`). Called by Unity when you click the menu.

#### `key(string name)` (static, returns string)
Builds an EditorPrefs key: `kPrefix` + the hex hash of `Application.dataPath` + `"."` + name. Why: so two different projects on the same machine keep separate settings. Edge case: `GetHashCode` of a string can differ between runs on some .NET runtimes (unclear: not checked whether Unity's Mono gives a stable value; if it does not, the saved values would not be found again).

#### `OnEnable()`
Unity calls it when the window opens. Loads `url_` and `game_id_` from EditorPrefs (empty if missing). `deploy_key_` comes from `SessionState`, or from `ANSEKAI_DEPLOY_KEY` of the environment like in the CLI; one an earlier version left in EditorPrefs is moved out of there the first time. `name_` is loaded from a key that contains the active scene name; if none was saved, the world name defaults to the active scene's name.

#### `OnGUI()`
Draws the window each frame: a help box, text fields Server, Game id, Deploy key (password field, so it is hidden), World; the Export button; and the status box if `status_` is not empty. The button is disabled (`DisabledScope`) while sending or when any of the four values is empty. The label is "Sending..." while `sending_` is true. Clicking calls `export()`.

#### `export()` (async void)
The main action. Steps in order:
1. Saves the url, the game id and the name (trimmed) to EditorPrefs and the deploy key to `SessionState`, which is gone when the editor closes.
2. Calls `gather(skipped)`. `skipped` is a list of text notes for colliders that could not be exported.
3. If `world.bodies == 0 && world.objects == 0`, sets status "The open scenes have no still collider." and returns.
4. Builds a `source` JSON object: engine `"unity"`, Unity version, active scene name. It goes into the file for information.
5. Sets `sending_`, shows "Sending N bodies...", repaints.
6. Awaits `WorldUpload.send(...)` with `world.to_bytes(source)`. On success the status shows name, version (`answer["version"]`), body count and triangle count from the server's answer, the count of moving objects from the local file, and "Left out: ..." with the skipped list if any.
7. Errors: `WorldUploadException` with status 401 shows "The deploy key isn't one of this game that writes."; other server refusals show "The server refused it: " + message; status 0 (`invalid_url`) and any other exception show "It couldn't be sent: " + message. The `finally` block always clears `sending_` and repaints.

Being `async void`, an exception thrown outside the try (for example in `gather`) is not caught by the window and goes to Unity's log. Calling `export` twice quickly is blocked only by the disabled button. Note the `bodies` count in the "Sending" message is only the still bodies. Called only from `OnGUI`.

#### `gather(List<string> skipped)` (static, returns `WorldFile`)
Walks every scene in `SceneManager`, skips scenes not loaded, and for each root object looks at every `Collider` in children (`GetComponentsInChildren<Collider>(false)`, the `false` means inactive objects are not included). A collider is skipped when: it is disabled, it is a trigger, it is a `CharacterController`, it is a `WheelCollider`, or it (or a parent) has `AnsekaiIgnore` (checked with `GetComponentInParent<AnsekaiIgnore>(true)`).

Then:
- If it has an `AnsekaiSync` in the parent chain: it is exported as a moving object only if `authority == Server`, the sync is on the same GameObject as the collider, and the collider is the first (`GetComponent<Collider>()`) collider on it. Moving info: `key` from `unique_key`, `kinematic` true when there is no Rigidbody or it is kinematic, `mass` from the Rigidbody or 1. Any other case with a sync (player authority, or a child collider) is skipped silently.
- Else, if it has an attached Rigidbody, skipped (it moves in the game, so it is not still).
- Else it is exported as a still body.
Both calls to `add` are inside a try that catches `ArgumentException` and records the reason in `skipped` as "name (reason)". Returns the filled `WorldFile`. Called by `export`.

Note: the `HashSet<string> keys` is created inside the per-scene loop, so key uniqueness is checked per scene, not across all open scenes.

#### `unique_key(AnsekaiSync sync, HashSet<string> keys)` (static, returns string)
Gives each server object its own key. If the sync's `key` is empty or already seen in `keys`, a new key is made from a GUID (first 12 hex characters) and written back into the component's private field `key_` with `SerializedObject` / `ApplyModifiedProperties`, and the scene is marked dirty (so Unity asks you to save it). Why: copying an object in the editor copies its key too. The key is added to `keys` and returned. Side effect: this changes your scene during an export. The name `"key_"` must match the field in `AnsekaiSync`; if it is renamed, `FindProperty` returns null and this throws a NullReferenceException (not handled here). Called by `gather`.

#### `add(WorldFile world, Collider collider, List<string> skipped, Moving moving = null)` (static)
Converts one collider to a body. Computes the absolute scale (`lossyScale` with `Mathf.Abs`) and, if the collider has a `sharedMaterial`, a `Surface` with `dynamicFriction` and `bounciness`. Then by type:
- `BoxCollider`: center in world space, rotation, half extents = box size times scale divided by 2.
- `SphereCollider`: radius times the biggest scale axis.
- `CapsuleCollider`: Unity's capsule can lie along x, y or z (`direction` 0, 1, 2); the server's capsule stands along y. So the radius uses the biggest of the two other axes, the half height of the straight part is `height * scale[axis] / 2 - radius` (not below 0), and the rotation is multiplied by a 90 degree turn for x (`Euler(0,0,90)`) or z (`Euler(90,0,0)`). If the straight part is shorter than 0.001 it becomes a sphere.
- `MeshCollider`: `add_mesh`.
- `TerrainCollider`: if `moving` is set, throws `ArgumentException("a terrain can't move")`; otherwise `add_terrain`.
- anything else (for example a 2D or custom type): adds "name (TypeName)" to `skipped`.
Called by `gather`.

#### `add_mesh(world, collider, surface, skipped, moving)` (static)
No mesh: adds "(no mesh)" to `skipped` and returns. Otherwise copies vertices scaled by the object's scale (`Vector3.Scale`). If the collider is `convex` and has at most `WorldFile.kMaxConvexPoints` (256) vertices, it is sent as a convex hull at the object position. Otherwise, if it must move, throws `ArgumentException` ("a mesh that moves must be convex, of 256 points at most"). Otherwise it is a triangle mesh: it reads `mesh.triangles`, and if the scale product `x*y*z` is negative (a mirror) it swaps the 2nd and 3rd index of each triangle to repair winding (the order that tells which side of a triangle is the front). Then calls `world.mesh`. Note `WorldFile.mesh` flips the winding again for the axis change, as its own comment says.

#### `add_terrain(world, collider, surface)` (static)
Reads `terrainData` (returns if null). Reads the full height grid with `GetHeights` (heights are 0 to 1 of the terrain height). While the side would be more than `kMaxHeightfield`, it doubles `every`, so it keeps every 2nd, 4th... sample. Builds a smaller grid, multiplying heights by `data.size.y` to get meters. Calls `world.heightfield` with the terrain position (a Unity terrain is never turned or scaled), step sizes `size.x/(kept-1)` and `size.z/(kept-1)`. Edge: a big terrain makes a big array in memory; a terrain with a heightmap resolution of 1 would give `kept - 1 = 0`, so the float step sizes become infinity (not guarded in the code; Unity's minimum resolution is larger).

### `Editor/World/WorldFile.cs` — writes the binary world file ("AWLD")

Plain C#, no Unity reference, so it can be tested outside the editor (its comment says so). The format is described in `docs/worlds.md` of Ansekai: the 4 letters `AWLD`, the format number, the size of the JSON, the JSON, zero padding up to a multiple of 4 bytes, then a binary data block. It converts from Unity's axes to the server's axes: z changes sign; x and y of a rotation change sign; triangles are wound the other way. Namespace `ansekai.editor`. Uses `JsonValue`, `Vec3`, `Quat` from the runtime.

#### `Surface` (sealed class)
How a still body feels to what touches it. Fields: `friction` (default 0.6) and `restitution` (bounciness, default 0). The comment says the server uses 0.6 and 0 when none is given. Created by `SceneExport.add`.

#### `Moving` (sealed class)
Marks a body as an object of the world that moves (physics on the server, or moved by room code like a door or lift). Fields: `key` (the id its editor gave it; a client finds its object by it), `kinematic` (only code moves it), `mass` (default 1). Created in `SceneExport.gather`.

#### `WorldFile` (sealed class) and `kMaxConvexPoints` (const int `256`)
The builder. Private fields: `bodies_` (JSON array of still bodies), `objects_` (JSON array of moving objects), `data_` (a `MemoryStream` of binary data) and `writer_` (a `BinaryWriter` on it, always little endian). The constructor `WorldFile()` creates the writer. Properties with private setters: `bodies` (count of still bodies), `triangles` (total triangles, `long`), `objects` (count of moving objects). `SceneExport` reads these three.

#### `box(name, position, rotation, half_extents, surface = null, moving = null)`
Adds shape `{"type":"box","halfExtents":[x,y,z]}`. Calls `add`. Positions are in Unity axes; they are flipped inside `add`. Half extents are not flipped (sizes have no sign).

#### `sphere(name, position, rotation, radius, surface = null, moving = null)`
Adds `{"type":"sphere","radius":r}`.

#### `capsule(name, position, rotation, radius, half_height, surface = null, moving = null)`
Adds `{"type":"capsule","radius","halfHeight"}`. It stands along y; `half_height` is half of the straight part.

#### `convex(name, position, rotation, points, surface = null, moving = null)`
Adds `{"type":"convex","points":{offset,count}}` and writes the points to the data block through `vectors`. Throws `ArgumentException` if more than 256 points. Points must be already scaled and relative to the body.

#### `mesh(name, position, rotation, vertices, indices, surface = null)`
A triangle mesh. Throws if the index count is not a multiple of 3, or if any index is below 0. It writes vertices first (via `vectors`), records where the index data starts (`offset` = current data length, `count` = number of indices), and writes each triangle as three `uint` values in the order first, third, second (winding flip). It adds `indices.Count / 3` to `triangles`. No moving parameter: a mesh cannot move. Edge: the index check happens while writing, so a bad index throws after vertices and part of the indices were already written into `data_`, and the object is left in a broken state (do not reuse it after an exception; `SceneExport` only uses it for one export, but note `gather` keeps going with the same `WorldFile` after a skipped collider, so a mesh with a negative index could leave stray bytes. Unity's own meshes do not give negative indices, so this does not come up in practice).

#### `heightfield(name, corner, size, step_x, step_z, heights, surface = null)`
A terrain grid. Throws if `heights` is not `size x size`. Writes the samples as 32-bit floats, rows from the last to the first (turned around, because the server goes along its own +z from the other end), each row left to right. Records `{"offset","count":size*size}`. The body position is the far edge (`corner.z + (size-1)*step_z`), given in Unity axes before the flip that `add` makes. Shape: `{"type":"heightfield","size","scale":[step_x,1,step_z],"samples":{...}}`. Not movable.

#### `to_bytes(JsonValue source)` (returns `byte[]`)
Builds the final file. The JSON document has `bodies`, `source`, and `objects` only when there is at least one moving object. Writes: ASCII `AWLD`, `1u` (format version 1), JSON length as `uint`, the UTF-8 JSON, zero bytes until the length is a multiple of 4, then all of `data_`. Can be called more than once; it does not clear anything. Called by `SceneExport.export`.

#### `add(name, position, rotation, surface, shape, moving = null)` (private)
Makes the body JSON: `name` (empty string if null), `position` as `[x, y, -z]`, `rotation` as `[-x, -y, z, w]`, and `shape`. If a surface is given, adds `friction` and `restitution`. If `moving` is given: throws `ArgumentException` if its key is empty; else adds `key`, `motion` (`"kinematic"` or `"dynamic"`), `mass` to the body, puts it in `objects_` and increments `objects`, then returns. Otherwise it goes in `bodies_` and increments `bodies`. Called by every shape method.

#### `vectors(points)` (private, returns `JsonValue`)
Writes each point as three floats `x, y, -z` into the data block and returns `{"offset": <start>, "count": <number of points>}`. The offset is read before writing.

#### `numbers(params float[] values)` (private static)
Makes a JSON array of numbers from floats.

### `Editor/World/WorldUpload.cs` — sends the file to the server

Uses `System.Net.Http`. Namespace `ansekai.editor`. Public, so a different exporter (for example a command-line tool) could use it.

#### `WorldUploadException` (public sealed class, extends `Exception`)
Thrown when the server refuses. Fields: `status` (HTTP status) and `error` (the server's reason like `invalid_world` or `too_many_worlds`). The message is `error` or `error: message`. Caught in `SceneExport.export`.

#### `WorldUpload` (public static class) and `http_`
A single shared `HttpClient` with a 5 minute timeout (`TimeSpan.FromMinutes(5)`). Shared so connections are reused.

#### `send(url, game_id, deploy_key, name, file, cancel = default)` (public static async, returns `Task<JsonValue>`)
Parameters: server base URL, game id, deploy key, world name, file bytes, optional cancellation token. Returns the server's JSON answer: `{"version", "world": {"id","name","bodies","triangles","size",...}}`. Steps:
1. Remove trailing `/` from the URL; one that isn't `https://` or `http://` throws `invalid_url`.
2. `POST {url}/api/worlds/ticket` with JSON `{"gameId": ...}` and header `Authorization: Bearer <deploy key>`. This asks the main server for a ticket (a short permission to upload).
3. Read `ticket["url"]` (the home of the game). If empty, use the original URL. An address that `server_of` refuses throws `invalid_url` and the world goes nowhere.
4. `POST {home}/api/worlds/upload?name=<escaped>&engine=unity` with the file as `application/octet-stream` and the header `X-Ansekai-Ticket: <ticket>`.
5. Return the answer.
A world with that name gets the file as its next version; a new locked world is made when there is none. Errors: a refusal throws `WorldUploadException`; network errors and timeouts throw the usual .NET exceptions. The name is URL-escaped with `Uri.EscapeDataString`. If the answer has no `"ticket"` field, an empty ticket is sent and the server will refuse it (unclear: the exact server error is not in this file).

#### `server_of(url, named)` (internal static)
The address the server named for the home, without its query: null unless it is `http` or `https` without a user in it, and `https` when the url of the window is.

#### `answer(request, cancel)` (private static async)
Sends a request with `http_`, disposes the request and response, reads the body as text, parses it with `JsonValue.try_parse` (an empty object if it is not JSON). If the status is not a success, throws `WorldUploadException(status, json["error"] or "http_<status>", json["message"])`. Otherwise returns the JSON.

### `tools~/assemble.py` — put native libraries in the package

Usage: `python3 tools~/assemble.py <folder> [--require-all] [--check]`, run from the repo root. The folder holds the files of a release of Ansekai-Native under their asset names. The libraries are not kept in git; a release assembles them. It is referenced by the README and by the release workflow (`.github/workflows/release.yml`, with `--require-all --check`); the CI workflow runs `make-meta.py` directly.

#### `LIBRARIES` (dict)
Release asset name to package path: `ansekai-windows-x86_64.dll` to `Runtime/Plugins/Windows/x86_64/ansekai.dll`; `libansekai-macos.dylib` to `Runtime/Plugins/macOS/libansekai.dylib`; `libansekai-linux-x86_64.so` to `Runtime/Plugins/Linux/x86_64/libansekai.so`; `libansekai-android-arm64.so` to `Runtime/Plugins/Android/arm64-v8a/libansekai.so`; `libansekai-ios-arm64.a` to `Runtime/Plugins/iOS/libansekai.a`.

#### `main()`
Takes the non-`--` arguments; there must be exactly one and it must be a folder, otherwise exits printing the module docstring (usage). For each library it copies the file (creating folders) and prints `placed <target>`; missing ones are collected and printed as `missing: ...`. With `--check`, `check(folder)` first compares the SHA-256 of every library with `tools~/native.json` and stops at one that differs. With `--require-all`, any missing file stops with "a release of the package needs every library". At the end it runs `make-meta.py` (next to it) with the same Python, `check=True`. Note the copy is not undone if it later fails. Targets are relative paths, so the current folder must be the repo root. `main()` is called at the bottom unconditionally (no `if __name__` guard), so importing the file runs it.

### `tools~/pin-native.py` — names the native release of the package

Usage: `python3 tools~/pin-native.py <tag>`, run from the repo root, needs `gh`. Downloads the libraries of that release of Ansekai-Native and writes `tools~/native.json`: `{"tag", "sha256": {asset: digest}}`. The release workflow takes exactly that release, checks the libraries with `assemble.py --check`, and stops on a tag when a newer native release is out, so a new one isn't forgotten.

### `tools~/make-asset-store.py` — builds the Asset Store folder

Usage: `python3 tools~/make-asset-store.py <git ref> <output folder>`. The Asset Store wants a folder of Assets, not a package. The ref must be a release tag of the package (like `upm/v1.0.3`), because only those have the native libraries. It needs `typst` (the Python module) to build the PDF manual from `Documentation~/manual.typ`, `git`, and `tar`. Run from the repo root.

#### `KEPT` (list)
What goes to users: `Runtime`, `Editor`, `README.md`, `LICENSE`, `CHANGELOG.md`. Tests, the bridge source and tools stay in git only.

#### `PLAIN_IMPORTER` (string)
Meta text for a plain Unity `DefaultImporter`, used for folders and the PDF.

#### `meta(path, guid_path, body)`
Writes `<path>.meta` with `fileFormatVersion: 2`, a guid that is the md5 hex of `guid_path`, and the given body. The same guid_path always gives the same guid.

#### `main()`
1. Needs exactly two arguments, otherwise prints usage and exits.
2. Deletes `<output>/Ansekai` if it exists, creates it.
3. In a temp folder: `git archive <ref>` piped to `tar -x`. Reads `version` from `package.json`. If `Runtime/Plugins/iOS` is missing, exits with "has no native libraries, use a release tag like upm/v<version>".
4. Copies each `KEPT` item and its `.meta` (the `.meta` must exist or the copy fails).
5. Copies `Samples~` to `Samples` and writes the `Samples` folder meta. Samples keep the guids `make-meta.py` gave them for the `Samples/` place so scenes find their scripts.
6. Makes `Documentation`, compiles the manual with `typst.compile(..., sys_inputs={"version": version})` to `Ansekai Manual.pdf`, writes metas.
7. Writes the `Ansekai` folder meta (package.json is not copied; the version stays in the manual and the changelog).
8. Checks that every file has a `.meta`, else exits "no .meta for <path>". Prints `made <root> for <version>`.
The `if __name__ == "__main__"` guard is present here.

### `tools~/make-meta.py` — writes missing `.meta` files

Unity ignores a file without a `.meta` in a package that comes from git, so the metas are committed. A guid is md5 of the path, so running again changes nothing and a moved file gets a new guid. Run from the repo root. It runs at import (no function `main`, no guard); `assemble.py` runs it as a subprocess.

#### `ROOTS` (list)
`Runtime`, `Editor`, `Tests`, `Samples`. (`Samples~` is also walked, see the loop at the bottom.)

#### `PLUGINS` (dict)
Per platform folder under `Runtime/Plugins`: Windows (editor Windows x86_64, standalone Win64 x86_64), macOS (OSX AnyCPU, OSXUniversal AnyCPU), Linux (Linux x86_64, Linux64 x86_64), Android (phone: Android, ARM64), iOS (phone: iPhone/iOS, ARM64), WebGL (WebGL, AnyCPU).

#### `LIBRARIES` (tuple of extensions)
`.so .dll .dylib .a .jslib`.

#### `plugin_importer(path)`
Finds the platform folder after `Plugins` in the path; if not in `PLUGINS` (or the file sits directly in `Plugins`), exits "a library of a platform that isn't known". Builds a `PluginImporter` meta: disabled for Any platform, enabled for the listed targets (Editor and Standalone for desktops; the phone or WebGL target otherwise), with the CPU. For iOS it adds `AddToEmbeddedBinaries: false` because a static library is linked into the app and nothing is embedded. Returns the YAML text.

#### `PLAIN_IMPORTER` and `IMPORTERS`
Meta bodies. `IMPORTERS` maps `.cs` (MonoImporter), `.asmdef` (AssemblyDefinitionImporter), `.md`, `.json`, `.txt` (TextScriptImporter). Other extensions use `PLAIN_IMPORTER`.

#### `write(path, folder)`
If `<path>.meta` exists, does nothing (existing metas are never changed). Otherwise computes the guid as md5 of the path with `\` changed to `/` and `Samples~/` changed to `Samples/` (so a sample has the same guid inside the package and in the Asset Store folder), then writes a folder meta, a plugin meta (a library file under a `Plugins` folder), or the importer for the extension. Prints `wrote <meta>`.

#### Bottom loop
Writes metas for `package.json`, `README.md`, `LICENSE`, `CHANGELOG.md` if they exist. Then for each root in `ROOTS + ["Samples~"]` that is a directory: writes the root folder meta (not for `~` roots), and walks it, ignoring folders that start with `.` or end with `~`, writing metas for each folder and for each file that is not a `.meta` and does not start with `.`.

## Settings, constants and limits

| Name | Value | Meaning |
|---|---|---|
| `kPrefix` (SceneExport) | `"ansekai.export."` | start of EditorPrefs and SessionState keys |
| EditorPrefs keys | `url`, `game`, `name.<scene>`; `deploy_key` is in SessionState | saved per project (hash of `Application.dataPath`) |
| `kMaxHeightfield` | 2049 | biggest terrain side sent; finer is halved |
| `WorldFile.kMaxConvexPoints` | 256 | most points of a convex hull; over this a mesh is sent as triangles |
| `Surface.friction` default | 0.6 | friction when none is given |
| `Surface.restitution` default | 0 | bounciness when none is given |
| `Moving.mass` default | 1 | mass when there is no Rigidbody |
| File magic and version | `AWLD`, 1 | start of the world file |
| `http_.Timeout` | 5 minutes | for each request |
| Ticket route | `POST /api/worlds/ticket` | Bearer deploy key, body `{"gameId"}` |
| Upload route | `POST /api/worlds/upload?name=&engine=unity` | header `X-Ansekai-Ticket` |
| `callbackOrder` | 0 | order of the Android preprocess step |
| `--require-all` | flag | assemble.py fails if a library is missing |
| `--check` | flag | assemble.py fails if a library isn't the one of `tools~/native.json` |
| `LIBRARIES` (assemble) | 5 release assets | windows, macos, linux, android arm64, ios arm64 |
| New key length | 12 hex chars | from a GUID, in `unique_key` |
| Capsule straight part limit | 0.001 | below it, a capsule is sent as a sphere |

## Things that bite

- The deploy key is asked again after the editor was closed, unless `ANSEKAI_DEPLOY_KEY` is in its environment.
- A release of the package takes the release of Ansekai-Native in `tools~/native.json`: run `tools~/pin-native.py` after every release of the native SDK.
- `unique_key` changes your scene (writes `key_` and marks it dirty) while exporting. Save the scene afterwards or the keys will change again next time.
- The key set is per scene, not across scenes, so two scenes open together can hold the same key (see `gather`).
- Only `AnsekaiSync` with authority Server, with the sync and the collider on the same GameObject and being its first collider, is exported as a moving object. A sync with player authority, or on a parent of the collider, is skipped without a message.
- A moving mesh must be convex and have at most 256 vertices; a terrain cannot move. These throw and show as "Left out: name (reason)".
- Colliders with Rigidbody (without AnsekaiSync), triggers, CharacterController, WheelCollider, disabled colliders, inactive objects and anything under `AnsekaiIgnore` are silently not exported.
- Axes: Unity is left handed, the server flips z. Always go through `WorldFile` methods; never write coordinates into the data yourself. Winding is swapped in `WorldFile.mesh` and, for mirrored scale, also in `add_mesh`.
- A non-uniform scale on a sphere or capsule is turned into the biggest axis (a sphere cannot be squashed). Box and mesh keep the scale exactly.
- The file format order is fixed: magic, version, JSON length, JSON, padding to 4 bytes, data. Offsets in the JSON are relative to the start of the data block (so `to_bytes` must keep the padding before the data).
- `export` is `async void`; errors outside the try block are only logged by Unity.
- `AndroidInternet` changes the project's player setting permanently and only exists when the active build target is Android (the `#if UNITY_ANDROID`).
- `tools~` scripts use relative paths: run them from the repo root. `assemble.py` and `make-meta.py` run when imported.
- `make-meta.py` never overwrites an existing `.meta`; to change a meta, delete it first. Do not move files after publishing a release if you want guids to stay: a moved file gets a new guid.
- `make-asset-store.py` needs a release tag with native libraries, the `typst` Python module, and a `.meta` for every file, otherwise it stops.

## How to change it

1. Support a new collider type in the export: in `SceneExport.add`, add a `case` for the Unity type; if the server needs a new shape, add a method to `WorldFile` next to `box`/`sphere` that calls `add` with a new `"type"` shape JSON (and write binary data through `vectors` or a new part with `offset` and `count`). The server side must accept the new type (outside this part).
2. Skip or include more objects: change the condition at the top of the inner loop in `SceneExport.gather` (for example another component to ignore). Keep adding a note to `skipped` for things that are dropped on purpose.
3. Add a new field to the saved window settings: add a field, load it in `OnEnable` with `EditorPrefs` and `key("...")`, draw it in `OnGUI`, save it at the start of `export`, and pass it to `WorldUpload.send` if the server needs it.
4. Add a new platform library: add the asset to `LIBRARIES` in `assemble.py`, add the platform to `PLUGINS` in `make-meta.py` (its editor/standalone or phone rule), and add its folder check if `make-asset-store.py` should test for it (today it checks `Runtime/Plugins/iOS`).
5. Change the world file format: bump the version number written in `to_bytes` (`1u`), and update `docs/worlds.md` and the server reader together; the editor and the server must agree.
