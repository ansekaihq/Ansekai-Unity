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
https://github.com/ansekaihq/Ansekai-Unity.git#upm/v1.5.0
```

That tag has the native libraries of every platform inside. The `main` branch has none, install a tag. Then turn on **Unity**, and **Unity WebGL** for a WebGL build, on the **SDK** page of your game in the panel, and copy the game key from the same page.

Put an **AnsekaiBehaviour** on an object, or on one that stays between scenes, and fill in the `url` and the game key. It makes the client and calls `poll` every frame, so every callback and every `await` comes on the main thread and a scene can be touched from it.

A player stays signed in between runs, in a file of its own for each server and game under `Application.persistentDataPath`. Turn **Keep Session** off, or set `memory_only` in `AnsekaiOptions`, to keep the token in memory only: every start signs in again, and a guest is a new one.

## Calls

Calls never block. Every call that takes a callback has a twin that returns a `Task`, named with `_async`, and both end with the same result:

```csharp
client.data.set("hero", hero, saved => { /* ... */ });          // a callback, in poll
var saved = await client.data.set_async("hero", hero);          // or a Task
```

A failed call is a result, not an exception: `ok`, `error` (a code like `version_conflict` or `not_signed_in`) and `value`. A `CancellationToken` stops a call while it runs.

A call that got no answer has `status` 0. After `network_error` no server ran it, after `connection_lost` and `timeout` one may have: read what is there before a write like `data.increment` goes again, the SDK never repeats one by itself. A callback may dispose the client or load another scene.

| Module | Through |
| --- | --- |
| Accounts and guests | `client.auth`: `register`, `login`, `guest`, `upgrade`, `google`, `upgrade_google`, `logout`, `me`, the signed in `player` and `on_session` for every change of it |
| Codes by mail | `client.auth`: `forgot_password` and `reset_password`, `verify_email`, `change_email` and `confirm_email`, see [below](#codes-by-mail). `player.verified` is true once the email is proven |
| Player Data | `client.data`: `get`, `set` (with version checks), `increment`, `list`, `delete` |
| Cache | `client.cache`: `get`, `set` with a time to live, `set_if_absent`, `increment`, `delete` |
| Content | `client.content`: `load` (or `load_device_language`) the texts and remote config of the Content page, then `text(key, parameters)`, `get_int`, `get_bool`, `get_string` and the others. The device keeps the last version |
| Plugins | `client.plugins.call("name", parameters)` runs a Luau function of your game on the server |
| Realtime Database | `client.realtime`: `get`, `set`, `list`, `delete` and `subscribe` for every change under a path |
| Files | `client.storage`: upload and download bytes or files of the disk, progress and cancel, folders, links |
| Rooms | `client.rooms`: `match`, `create`, `list`, `join`; a `Room` has events, `send`, `input`, `state` and the clock of the room |
| Timelines | `Timeline` draws others smoothly a little behind the room, with `Vec3` vectors in messages and state |

The [docs](https://ansekai.dev) have every call with examples.

## Codes by mail

A player who forgot the password, proves the email or changes it gets a code by mail. The game asks for one and keeps the ticket of the answer, the player types the code, and both go back together:

```csharp
// A forgotten password, nobody is signed in
var asked = await client.auth.forgot_password_async("aki@example.com", "tr");      // the language of the mail, or none
var set = await client.auth.reset_password_async(asked.value, code, "a new password");

// The email of the signed in player
var proof = await client.auth.verify_email_async();
var proven = await client.auth.confirm_email_async(proof.value, code);             // proven.player.verified

// Another email. With current_code the old address got a code too, both are needed
var change = await client.auth.change_email_async("new@example.com", password);
var moved = await client.auth.confirm_email_async(change.value.ticket, code, old_code);
```

The game needs a mail account in the panel, `mail_off` says that it has none. `forgot_password` gives a ticket for an email nobody has too, so nobody learns who plays. A wrong code is `wrong_code`; after five of them or when its time is over it is `code_expired` and the game asks for a new one. A new password ends every session of the player, sign in with it after. A changed email ends every other session, the one of this device goes on and `on_session` tells `Upgraded`. The calls need a server of 1.21.

## Worlds and synced objects

A room can check where players go. **Ansekai > Export Scene** sends the still collision of the open scenes to **Worlds** of the game: every enabled collider that isn't a trigger and has no Rigidbody, boxes, spheres, capsules, meshes and terrains. It needs the id of the game and a deploy key of it that writes, from **Settings > Deploy keys** in the panel; the key stays in the memory of the editor until it closes, never in the project nor in the preferences, and `ANSEKAI_DEPLOY_KEY` of the environment fills it in. The world is locked in the panel and the next export of the same name is its next version. Pick it in the **World** card of a room template and publish.

Put **AnsekaiSync** on a prefab a player makes while the game runs, like its character, and that object is the same in every client of the room without a line of code. Once the client of **AnsekaiBehaviour** joined a room, the component tells the room about it and sends where it is every frame; other clients make the prefab of the same name and move it smoothly a little behind the room. Add every such prefab to **Synced Prefabs** of **AnsekaiBehaviour**: only the ones in that list are made, and only with **AnsekaiSync** on their root. In a room with a world the server checks every move: a way through a wall, a place inside one, too much speed or a jump is taken back, the object is put where the server last accepted it and the code of the room hears a `cheat` with how suspicious the player is.

What the server checks a prefab with is set in the panel, for the prefab in the template of the room: its shape, the speed it may go, the step and the skin. A prefab the template doesn't name is a capsule of 0.4 and 1 m that goes 10 meters a second at most, so add the prefab when it is faster or bigger. Servers up to Ansekai 1.18 take those values from the object instead: the shape from its `CharacterController`, `CapsuleCollider`, `SphereCollider` or `BoxCollider`, the others from the fields below.

| AnsekaiSync | |
| --- | --- |
| `Prefab` | The name of what other clients make from **Synced Prefabs**, the name of this object when it is empty |
| `Max Speed` | Only for servers up to Ansekai 1.18: meters a second at most, 0 checks no speed |
| `Step` and `Skin` | Only for servers up to Ansekai 1.18: stairs as high as the step and a wall as close as the skin are no hit |
| `Only Mine` | Turned off on the copies of others, like the script that reads the keys or a camera |
| `Authority` and `Key` | Player for what a player makes, Server for an object of the scene; the key of one of the server comes from the editor |
| `data` and `on_corrected` | JSON the copies get, and the moment the room put the object back |

An object placed in the scene that every client shares, like a ball, a crate or a door, gets **AnsekaiSync** with the authority **Server**. The editor gives it a key, and Export Scene sends it with the world as an object that moves: dynamic with a Rigidbody that isn't kinematic, kinematic otherwise, so the code of the room moves it like a door with `ansekai.room.world:object(key):moveTo`. In a room the server moves it with physics and every client draws it. A player whose object touches a dynamic one holds it for a while: its Rigidbody moves it with the physics of Unity at once on that client, the server checks those moves like any other, and a second after the last touch the server moves it again. `is_held` says when this player holds it.

Synced objects need the binary format of rooms, the default of `rooms.join`; a WebGL build has them through the Web SDK. `Room` has the same as calls, `sync_spawn`, `sync_move`, `sync_sample` and `sync_despawn`, with places on the axes of the server, `to_server_axes` turns those of Unity.

## WebGL

A browser can't load a native library, so a WebGL build runs the [Web SDK](https://github.com/ansekaihq/Ansekai-Web) inside the page, through `Runtime/Plugins/WebGL/ansekai.jslib`. The calls are the same. What differs:

- `upload_file` and `download_file` have no disk to use and end with `unsupported_on_webgl`, upload and download bytes instead.
- `storage.progress` counts a download in pieces of a megabyte. An upload is one request in the browser: its total is known and its count stays 0 until it ends.
- Rooms take the connection a browser has, a WebSocket, or WebTransport where the browser has it, never TCP and UDP.
- The session stays in `localStorage` of the page, `storage_path` is ignored. Every script of the page can read it there; with **Keep Session** off, `memory_only` in code, it stays in memory.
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
| `Runtime` | The component that polls the client every frame, AnsekaiSync, and the Unity side of vectors |
| `Editor` | Export Scene, the file of a world and its upload, and the Internet Access of Android builds |
| `Runtime/Plugins/WebGL` | The jslib of WebGL builds |
| `WebGL~` | The source of the bridge, `npm run build` makes the jslib from it |
| `Samples~/CubeParty` | The sample |
| `Documentation~` | The source of the PDF manual of the Asset Store, `tools~/make-asset-store.py` makes the folder that is uploaded |
| `Tests~` | The tests of the core against a real native library, and the compile checks |
| `tools~` | `make-meta.py` writes the `.meta` files, `assemble.py` puts the native libraries in a release, `pin-native.py` names the release of Ansekai-Native they come from |

## Develop

The core is tested with .NET 8 and a native library built from Ansekai-Native, against a real server:

```sh
cmake -S ../native -B ../native/build -DCMAKE_BUILD_TYPE=Release && cmake --build ../native/build
ANSEKAI_LIB=$PWD/../native/build/libansekai.so dotnet test Tests~/Core.Tests
```

The tests that need a server read `ANSEKAI_URL` and `ANSEKAI_KEY`, the end to end tests of Ansekai run them. Every file of the package needs a `.meta` next to it, run `python3 tools~/make-meta.py` after adding one. The WebGL bridge is rebuilt with `cd WebGL~ && npm ci --ignore-scripts && npm run build`, CI fails when `ansekai.jslib` is not the one the source makes.

## Documentation

- [Guide](Documentation~/guide/README.md), Turkish [Documentation~/guide/README.tr.md](Documentation~/guide/README.tr.md): every module, file and function in plain words, next to the `ARCHITECTURE.md` files
- [CONTRIBUTING.md](CONTRIBUTING.md), Turkish [CONTRIBUTING.tr.md](CONTRIBUTING.tr.md): how to change the code and send it
- [Threat model of Ansekai](https://github.com/ansekaihq/Ansekai/blob/main/THREAT_MODEL.md): what is trusted, what is attacked and what stops it

## License

MIT
