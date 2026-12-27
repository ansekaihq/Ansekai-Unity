# Changelog

## 1.5.0

- Accounts: codes by mail. `auth.forgot_password` and `auth.reset_password` set a forgotten password anew, `auth.verify_email` and `auth.confirm_email` prove the email of a player, `auth.change_email` moves the account to another one. All five have `_async` twins and work in WebGL builds too. The codes come from the mail account a game connects in the panel. Needs a server of 1.21.
- Accounts: `Player` has `verified`, true once the player proved the email. `on_session` tells `Upgraded` when an email was proven or changed.
- Accounts: `ErrorCodes` has `kMailOff`, `kWrongCode`, `kCodeExpired`, `kAlreadyVerified` and `kVerifyFirst`.
- Accounts: in a WebGL build a sign in over a player who is signed in already tells `SignedIn`, like on every other platform. It told nothing, or `Upgraded` when that player was a guest.
- On Ansekai-Native 1.5.0 and, in a WebGL build, @ansekai/web 1.4.0. The calls with codes need a server of Ansekai 1.21.

## 1.4.2

- Fixed: a new connection carries no call before the server answered on it once. On a network that lets a connection open and swallows what goes on it no write is lost there anymore, the calls go over HTTP meanwhile and a room takes its WebSocket after 4 seconds.
- Fixed: a connection that didn't open or fell silent rests for a minute and is tried again then. WebTransport too, it was off for the life of the client.
- Fixed: calls to a module that takes only its own connection end within `timeout_ms` when the network blocks it, and calls of other modules go on meanwhile.
- Fixed: a download over a connection the network swallows goes over HTTP after 2 seconds, each waited its whole time.
- Fixed: realtime waits longer after every connection that ends soon after it opened, it asked again without a pause.
- WebGL: a call to a room ends with `timeout` when no answer comes, and so does a file on which nothing moves for two minutes. Both could wait without an end.
- WebGL: after the page slept or the network changed, a write only goes on a connection the server still answers on.
- On Ansekai-Native 1.4.2 and, in a WebGL build, @ansekai/web 1.3.2.

## 1.4.1

- Changed: **a synced object of another player is only made from Synced Prefabs of AnsekaiBehaviour**, a prefab in a `Resources` folder is no longer found by its name. Add every prefab your players sync to that list, the ones in `Resources` too. The prefab needs AnsekaiSync on its root, it is no longer added to one that has none. A name that isn't in the list is not drawn and the console says how to add it, once for each name and for 16 names in a room.
- Changed: the shape, the speed, the step and the skin a prefab is checked with are set in the panel, for the prefab in the template of the room; one the template doesn't name is a capsule of 0.4 and 1 m that goes 10 meters a second at most. The fields of AnsekaiSync and of `SyncOptions` only count on servers up to Ansekai 1.18.
- Security: every server and game has a session file of its own, so a build for tests and the released one of a product never send a player to each other's server. A player stays signed in after the update: the first client that starts takes the old `ansekai.json`. A game that changes its url or its game key starts with a new file, set `storage_path` to keep one.
- Security: **Keep Session** of AnsekaiBehaviour and `memory_only` of `AnsekaiOptions` keep the token in memory only, in a WebGL build too, where the session is in the `localStorage` of the page otherwise. Turning it on removes the session that was kept.
- Security: Export Scene keeps the deploy key in the memory of the editor until it closes and takes it from `ANSEKAI_DEPLOY_KEY` of the environment, the preferences hold it no more. A world only goes to an `http` or `https` address, and only to `https` when the server is given as one.
- Changed: a call that left before its connection broke ends with `connection_lost`, `ErrorCodes.kConnectionLost`: the server may have run it. Calls that change something, uploads too, are never sent twice by the SDK. After `connection_lost` and `timeout` a game reads what is there before it repeats a write like `data.increment`; after `network_error` no server ran the call. In a WebGL build a browser doesn't say why a call over HTTP failed, a write may have run there after `network_error` too.
- Changed: `Dispose`, also the one of AnsekaiBehaviour when its scene goes, stops uploads, downloads and waits in line at once and holds the game up for 3 seconds at most. It works inside every callback, the callbacks behind it are dropped.
- Changed: the answer of a sign in that a newer sign in or sign out overtook signs nobody in and ends with `aborted`.
- Fixed: `Room.input` and `Room.sync_move` never wait for the network.
- WebGL: a client that starts after another one closed, like in the next scene, never gets an answer of the one before. A session the server ended comes as `Ended` with its error and not as `SignedOut`, a room left while it was joined is really left, and a download that was stopped frees its memory.
- Fixed: JSON that nests deeper than 300 levels is refused, an answer too big for the memory of the device ends with `out_of_memory`, and an error in the page of a WebGL build shows in the console and doesn't end the player.
- Fixed: `Timeline` drops a snapshot whose time is no number and a number JSON has no text for is written as `null`.
- Release: the package takes the release of Ansekai-Native that `tools~/native.json` names and checks every library against its SHA-256, `tools~/pin-native.py` writes that file. The job that publishes runs nothing of the package, packages of npm run no install scripts and the actions are named by their commit.
- Tests: the test of `close_all` runs alone, after the others. It closed the clients of the tests that ran beside it, and a room test failed about 1 run in 8.
- On Ansekai-Native 1.4.1 and, in a WebGL build, @ansekai/web 1.3.1.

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
