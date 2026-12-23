# Changelog

## Unreleased

- Tests: the test of `close_all` runs alone, after the others. It closed the clients of the tests that ran beside it, and a room test failed about 1 run in 8.

## 1.4.0

- On Ansekai-Native 1.4.0 and, in a WebGL build, @ansekai/web 1.3.0.
- Sample: Cube Party moves its cube as a synced object with `sync_spawn` and `sync_move`, draws others and the ball with `sync_sample`, and kicks the ball it holds after `SyncAuthority`; the room counts a gem by where it accepted the cube. Its cubes are the ones of the Godot demo, so both play in one arena.
- WebGL: synced objects work in a WebGL build through the Web SDK, `sync_spawn`, `sync_move`, `sync_sample`, `sync_despawn` and their events, and so does AnsekaiSync. `rooms.create`, `rooms.list`, `rooms.current` and `rooms.regions` work there too, they ended with `unknown_method`.
- Objects of the server: `AnsekaiSync` has the authority Server for an object placed in the scene, like a ball or a door, with a key the editor gives it. Export Scene sends it with the world as an object that moves, a room moves it with physics and every client draws it; a player that touches it holds it and moves it with the physics of Unity until the room takes it back. `RoomEventType.SyncAuthority` says who holds one, `WorldFile` writes objects that move with `Moving`.

## 1.3.0

- On Ansekai-Native 1.3.0, with its synced objects.
- Worlds: **Ansekai > Export Scene** sends every still collider of the open scenes, boxes, spheres, capsules, meshes and terrains, to Worlds of the game with a deploy key that writes; the axes of Unity are turned to those of the server and the key stays in the preferences of the machine. `AnsekaiIgnore` leaves an object out.
- Sync: `AnsekaiSync` makes an object a player makes the same in every client of the room with no code, sends where it is every frame, makes the prefab of the same name for the objects of others and draws them a little behind the room, and puts its own object where the room says when the server took a move back. `Room` has `sync_spawn`, `sync_move`, `sync_sample` and `sync_despawn`, and the events `SyncSpawned`, `SyncDespawned` and `SyncCorrected`. A WebGL build has none yet.

## 1.2.2

- Security: on Ansekai-Native 1.2.2, `insecure_tls` skips the check of a certificate only for localhost and 127.x, any other host is checked; a game given over HTTPS never takes a home over plain HTTP.

## 1.2.1

- Security: on Ansekai-Native 1.2.1, the session file is written for the user of the machine alone and a UDP link proves a new network of the device to the server.
- CI: the workflows only read by default, a job that publishes asks for more itself, and no checkout leaves its token for the steps after it, so a script of a dependency can't take it. The tag of the package is pushed with the token of the job named in that step alone.

## 1.2.0

- Content: `client.content.load(language)` and `load_device_language()` get the texts and remote config the panel published, `text(key, parameters)` and `get_int`, `get_bool`, `get_string` and the others read them, with `_async` twins. Works in WebGL builds too. On Ansekai-Native 1.2.0 and the Web SDK 1.2.0.

## 1.1.0

- Google sign in: `auth.google(id_token)` signs in with the ID token the game got from Google, `auth.upgrade_google(id_token)` gives a guest the Google account and keeps its id. Both have `_async` twins and work in WebGL builds too. On Ansekai-Native 1.1.0 and the Web SDK 1.1.0.

## 1.0.3

- The Cube Party sample has a scene, and its code is in the `ansekai.samples` namespace.
- Play in the editor closes the clients the last run left open, so Enter Play Mode without a domain reload doesn't carry them over.
- A PDF manual comes with the package of the Asset Store.

## 1.0.2

- A client that closes cancels the Tasks still waiting on it, before they waited forever and what came after their `await` never ran. A Task started on a closed client is cancelled at once.

## 1.0.1

- iOS links: its library has Mbed TLS, ngtcp2, nghttp3 and ML-KEM inside now, before an app missed them (Ansekai-Native 1.0.4).
- The callbacks of the native library carry the attribute of Unity, so IL2CPP finds them on iOS, Android and every other IL2CPP build.
- An Android build asks for the internet by itself.
- The Windows library needs no Visual C++ redistributable.

## 1.0.0

The first release.

- Accounts and guests, with the session kept on the device and `on_session` for every change of it.
- Player Data, the Cache, Plugins and the Realtime Database with subscriptions.
- Files: bytes or files of the disk, ranges, replace, progress, cancel and downloads that go on where they stopped.
- Rooms in binary and JSON, on every connection a room can take, with state, vectors, the clock of the room and a `Timeline`.
- Every call has a `Task` twin, named with `_async`, and takes a `CancellationToken`.
- WebGL builds run the Web SDK behind a bridge, with the same C# API.
- `AnsekaiBehaviour` polls the client every frame, and the sample Cube Party.
- Native libraries for Windows, macOS, Linux, Android and iOS from Ansekai-Native 1.0.3.
