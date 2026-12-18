# Ansekai for Unity

The [Ansekai](https://ansekai.dev) SDK for Unity 2021.3 and newer. Accounts and guests, saves, the Realtime Database, files, a cache, server plugins and rooms, in C#, on Windows, macOS, Linux, Android, iOS and WebGL.

It wraps the native SDK, so a game talks to the server over the fastest connection its platform has: HTTP, WebSocket, WebTransport, TCP or UDP, sealed with TLS 1.3 and a quantum safe key exchange. A WebGL build runs the Web SDK behind a bridge. The C# you write is the same on both.

```csharp
using ansekai;
using UnityEngine;

public class Game : MonoBehaviour
{
    [SerializeField] AnsekaiBehaviour ansekai_;

    async void Start()
    {
        var client = ansekai_.client;
        var guest = await client.auth.guest_async();

        if (!guest.ok)
        {
            Debug.Log(guest.error);   // like "method_disabled" or "network_error"
            return;
        }

        await client.data.set_async("level", JsonValue.of(3));
        var level = await client.data.get_async("level");

        Debug.Log(level.value.value.as_long());
    }
}
```

## Install

In **Window > Package Manager** press **+**, choose **Add package from git URL** and enter

```
https://github.com/ansekaihq/Ansekai-Unity.git#upm/v1.2.1
```

That tag has the native libraries of every platform inside. The `main` branch has none, install a tag. Then turn on **Unity**, and **Unity WebGL** for a WebGL build, on the **SDK** page of your game in the panel, and copy the game key from the same page.

Put an **AnsekaiBehaviour** on an object, or on one that stays between scenes, and fill in the `url` and the game key. It makes the client and calls `poll` every frame, so every callback and every `await` comes on the main thread and a scene can be touched from it.

## Calls

Calls never block. Every call that takes a callback has a twin that returns a `Task`, named with `_async`, and both end with the same result:

```csharp
client.data.set("hero", hero, saved => { /* ... */ });          // a callback, in poll
var saved = await client.data.set_async("hero", hero);          // or a Task
```

A failed call is a result, not an exception: `ok`, `error` (a code like `version_conflict` or `not_signed_in`) and `value`. A `CancellationToken` stops a call while it runs.

| Module | Through |
| --- | --- |
| Accounts and guests | `client.auth`: `register`, `login`, `guest`, `upgrade`, `google`, `upgrade_google`, `logout`, `me`, the signed in `player` and `on_session` for every change of it |
| Player Data | `client.data`: `get`, `set` (with version checks), `increment`, `list`, `delete` |
| Cache | `client.cache`: `get`, `set` with a time to live, `set_if_absent`, `increment`, `delete` |
| Content | `client.content`: `load` (or `load_device_language`) the texts and remote config of the Content page, then `text(key, parameters)`, `get_int`, `get_bool`, `get_string` and the others. The device keeps the last version |
| Plugins | `client.plugins.call("name", parameters)` runs a Luau function of your game on the server |
| Realtime Database | `client.realtime`: `get`, `set`, `list`, `delete` and `subscribe` for every change under a path |
| Files | `client.storage`: upload and download bytes or files of the disk, progress and cancel, folders, links |
| Rooms | `client.rooms`: `match`, `create`, `list`, `join`; a `Room` has events, `send`, `input`, `state` and the clock of the room |
| Timelines | `Timeline` draws others smoothly a little behind the room, with `Vec3` vectors in messages and state |

The [docs](https://ansekai.dev) have every call with examples.

## WebGL

A browser can't load a native library, so a WebGL build runs the [Web SDK](https://github.com/ansekaihq/Ansekai-Web) inside the page, through `Runtime/Plugins/WebGL/ansekai.jslib`. The calls are the same. What differs:

- `upload_file` and `download_file` have no disk to use and end with `unsupported_on_webgl`, upload and download bytes instead.
- `storage.progress` counts a download in pieces of a megabyte. An upload is one request in the browser: its total is known and its count stays 0 until it ends.
- Rooms take the connection a browser has, a WebSocket, or WebTransport where the browser has it, never TCP and UDP.
- The session stays in `localStorage` of the page, `storage_path` is ignored.
- A WebGL build is its own SDK, `unity-webgl`, with its own switch on the SDK page. The name goes in a header of HTTP calls only, so like every switch it is not a wall: the game key and the rules of your modules are what keep clients out.

## Platforms

| Platform | Library |
| --- | --- |
| Windows | `ansekai.dll`, x86_64 |
| macOS | `libansekai.dylib`, Intel and Apple silicon |
| Linux | `libansekai.so`, x86_64 |
| Android | `libansekai.so`, arm64 |
| iOS | `libansekai.a`, arm64, linked into the app |
| WebGL | `ansekai.jslib`, with the Web SDK inside |

The libraries come from a release of [Ansekai-Native](https://github.com/ansekaihq/Ansekai-Native). Unity picks the one that fits the platform you build. An Android build asks for the internet by itself, the package turns on **Internet Access** when it builds, since Unity only does that for its own networking. The Windows library carries its C++ runtime, a player needs no Visual C++ redistributable. Linux arm64 players aren't covered yet: both Linux libraries have to be named `libansekai.so`, and the older versions of Unity this package supports can't tell two plugins of the same name apart by CPU, so an arm64 library would break the x86_64 builds.

## Sample

**Cube Party** is a small game for many players: every player is a cube in one arena, the room drops glowing gems and the first cube on one gets the point. Import it from **Package Manager > Ansekai > Samples** and open its `CubeParty` scene. It makes everything at runtime, its README has the room template to create in the panel.

## Layout

| Folder | Holds |
| --- | --- |
| `Runtime/Core` | The SDK itself, with no reference to `UnityEngine` so it is tested outside the editor |
| `Runtime` | The component that polls the client every frame, and the Unity side of vectors |
| `Runtime/Plugins/WebGL` | The jslib of WebGL builds |
| `WebGL~` | The source of the bridge, `npm run build` makes the jslib from it |
| `Samples~/CubeParty` | The sample |
| `Documentation~` | The source of the PDF manual of the Asset Store, `tools~/make-asset-store.py` makes the folder that is uploaded |
| `Tests~` | The tests of the core against a real native library, and the compile checks |
| `tools~` | `make-meta.py` writes the `.meta` files, `assemble.py` puts the native libraries in a release |

## Develop

The core is tested with .NET 8 and a native library built from Ansekai-Native, against a real server:

```sh
cmake -S ../native -B ../native/build -DCMAKE_BUILD_TYPE=Release && cmake --build ../native/build
ANSEKAI_LIB=$PWD/../native/build/libansekai.so dotnet test Tests~/Core.Tests
```

The tests that need a server read `ANSEKAI_URL` and `ANSEKAI_KEY`, the end to end tests of Ansekai run them. Every file of the package needs a `.meta` next to it, run `python3 tools~/make-meta.py` after adding one. The WebGL bridge is rebuilt with `cd WebGL~ && npm ci && npm run build`, CI fails when `ansekai.jslib` is not the one the source makes.

## License

MIT
