# unity-runtime — part 1: components, client, JSON, Auth/Data/Cache/Content, native bridge

## What this part is

This part is the first half of the Unity SDK runtime (`Ansekai/SDKs/unity/Runtime`, repo Ansekai-Unity). **Ansekai** is a game backend: a server you rent for your game (accounts, saves, files, rooms, server code). **Tsunagi** is the io_uring network engine under it, and **Kura** is its object store. The **Unity SDK** is the C# package that lets a Unity game talk to Ansekai. A **main** server is the central Ansekai server; a **node** is another server that hosts rooms in a region; a **room** is one running match or lobby on a node; a **plugin** is server code of the game that the client can call; a **world** is the exported physics scene of a room; **sync** (AnsekaiSync) is the opt-in feature that makes a Unity object the same object on every client of a room.

The files here fall in three groups. (1) Unity components and helpers: `AnsekaiBehaviour` (you put it on an object, it makes the client and polls it), `AnsekaiSync` (sync an object), `AnsekaiIgnore` (marker for the scene exporter), `AnsekaiUnityExtensions` (Vector3/Quaternion/language conversions). (2) The core, which has no reference to Unity: `AnsekaiClient` (the entry point), `AnsekaiOptions`, `AnsekaiResult`, `AnsekaiLog`, `ErrorCodes`, `JsonValue` (a tiny JSON library), and the modules `Auth`, `Data`, `Cache`, `Content`, plus `AsyncCalls.cs` which adds `Task` versions of every call. (3) The road to the server: `IBackend` (the interface), `Native.cs` (P/Invoke into the native C library `libansekai`), `JsBridge` (the WebGL road) and a tiny attribute file for IL2CPP.

The other half of the module (chunk 1: other modules like Realtime, Plugins, Storage, Rooms, Room, `NativeBackend`, `SyncRoom`, `Reply`, `Calls`, `Vec3`, `Quat`, `SyncOptions`, `Player`, `SessionChange`) is documented in part 2. This part names those types only where it uses them.

## How it works from start to finish

```
Unity scene
  AnsekaiBehaviour (Awake: log hook, DontDestroyOnLoad)
        |  client  (first use) -> make_client()
        v
  AnsekaiClient(options) -> make_backend()
        |                      NativeBackend  (all platforms except WebGL)
        |                      WebGLBackend + JsBridge (WebGL build)
        v
  modules: auth data realtime cache content plugins storage rooms
        |  each call = JSON params string  -> backend_.call("data.set", json, done)
        v
  libansekai (C) does the network on its own threads, finishes a call
        v
  Update() -> client.poll() -> backend_.poll() -> your callbacks run (main thread)
```

1. You add `AnsekaiBehaviour` to a GameObject and fill url and game key. Awake points `AnsekaiLog.on_error` at `Debug.LogError`, remembers itself as the newest instance and (by default) calls `DontDestroyOnLoad`.
2. When your code reads `behaviour.client` the client is made once (`make_client`): the session goes to a file of this server and game under `Application.persistentDataPath` (`SessionFile.path`), or stays in memory when `keep_session_` is off; the `rooms.on_join` event is hooked to `SyncRoom.attach` so every joined room is watched for synced objects.
3. A call such as `client.data.set(...)` builds a JSON text, calls `IBackend.call` and returns a request id. Nothing blocks. The native library works on its own threads.
4. Every frame `Update` calls `client.poll()`. Only inside `poll` do callbacks run, on the main thread. So you may touch scenes inside callbacks.
5. The Task twins (`*_async`) wrap the same callback call in a `Task` that completes inside `poll`.
6. `AnsekaiSync` objects use `SyncRoom` (part 2) in `LateUpdate`: send the object's pose to the room, or draw copies from snapshots.

## Files

### `Runtime/AnsekaiBehaviour.cs` — the Unity component that owns the client

A `MonoBehaviour` (`[DisallowMultipleComponent]`, sealed) in namespace `ansekai`. Put it on one object. It makes the client, polls it every frame and disposes it on destroy. It also holds the prefab list that `AnsekaiSync` uses to make objects for other players.

#### `AnsekaiBehaviour` (class) and serialized fields
Fields shown in the inspector: `url_` (server address), `game_key_` (from the SDK page of the panel), `keep_between_scenes_` (default true), `insecure_tls_` (skip certificate check, only works for localhost / 127.x, see `AnsekaiOptions.insecure_tls`), `keep_session_` (default true; off keeps the token in memory only and removes the session that was kept), `synced_prefabs_` (array of prefabs by name: the only ones AnsekaiSync makes for synced objects of other players, each needs `AnsekaiSync` on its root).
Private statics/instance: `current_` (newest instance, static), `client_`.

#### `client` (property)
Returns `client_`, creating it on first use with `make_client()` (`??=`). Not thread safe; use it from the main thread. Callers: your game code, `Update`, `OnDestroy`, `player_id`.

#### `close_last_run()` (static, `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]`)
Runs once when Play Mode starts. Reason: with "Enter Play Mode without domain reload" statics survive, so what the previous run left open must be closed. It sets `AnsekaiLog.on_error` to `Debug.LogError`, calls `SyncRoom.forget_all()` and, on every platform except WebGL-player, `NativeBackend.close_all()`. Side effect: closes native clients.

#### `Awake()`
Sets `AnsekaiLog.on_error`, sets `current_ = this`, and calls `DontDestroyOnLoad(gameObject)` if `keep_between_scenes_`. Edge case: with two instances in different scenes, the newest wins `current_` (`DisallowMultipleComponent` only prevents two on one object).

#### `Update()`
`client_?.poll()`. If nobody asked for `client` yet nothing happens (the client is lazy, so polling starts after first use).

#### `OnDestroy()`
Disposes the client and nulls it. This closes the backend; pending callbacks are dropped (see `IBackend.closed`). Note: it does not clear `current_`, but `player_id` null-checks Unity's destroyed-object `==`.

#### `player_id()` (internal static)
Returns the id of the signed-in player of the newest behaviour (`current_.client_.auth.player?.id`), or null if there is no behaviour, no client, or nobody signed in. Called by `SyncRoom` to decide if an object's holder is "me".

#### `find_prefab(string name)` (internal static)
Finds a prefab for a synced object of another player: the one in `synced_prefabs_` of the newest behaviour with that `prefab.name`, null when there is none. The name comes from another player, so nothing outside the list of the game is made. Called by `SyncRoom` when a spawn event arrives.

#### `make_client()` (private)
Builds `AnsekaiOptions` (url, game key, the storage path of `session_file()`, `memory_only`, insecure_tls) and a new `AnsekaiClient`, subscribes `made.rooms.on_join += SyncRoom.attach`, returns it. Timeouts and threads keep the option defaults.

### `Runtime/AnsekaiIgnore.cs` — marker component

#### `AnsekaiIgnore` (class)
Empty sealed `MonoBehaviour`. The editor menu "Ansekai > Export Scene" (`Editor/World/SceneExport.cs`) leaves this object and all its children out of the exported world. Use it for colliders only the camera or client triggers need. No runtime behavior.

### `Runtime/AnsekaiSync.cs` — make an object the same in every client of a room

Put `AnsekaiSync` on an object. Two authorities: **Player** (a player makes it while the game runs, like a character; it sends its pose every frame, other clients make a copy from a prefab of the same name and draw it smoothly with a small delay) and **Server** (it is placed in the scene, like a ball or door; Export Scene sends it with the world and the server moves it with physics; a player who touches it can hold it and move it with Unity physics, and the server still checks those moves). In a room whose template has a world, the server checks every move (walls, speed, jumps) and may put the object back ("correct"). Needs a binary-mode room (error `sync_needs_binary`).

#### `Authority` (enum)
`Player` and `Server`, explained above.

#### Fields
Inspector: `authority_`, `key_` (id the editor gives a server object, same in every build, how a client finds it), `prefab_` (name of the prefab other clients make; empty means the object's own name), `max_speed_` (m/s, 0 = no speed check), `step_` (default 0.3) and `skin_` (default 0.08), which only count on servers up to Ansekai 1.18: on newer ones the template of the room says in the panel how each prefab is checked, `delay_` (default 0.1 s, how far behind the room copies are drawn), `only_mine_` (Behaviours turned off on copies: input scripts, camera, audio listener).
Private state: `room_` (the `SyncRoom`), `object_` (number the room gave, 0 before), `copy_` (true on a copy of someone else's object), `spawning_` (a spawn call is in flight), `held_` (this player holds a server object now), `was_kinematic_` (Rigidbody state before the room took over), `retry_at_` (earliest time to retry spawn), `last_position_` (for velocity).
Static: `placed_` dictionary key -> AnsekaiSync for server objects in open scenes.

#### Properties and event
`authority`, `key`, `is_held`, `sync_object` (room's number, 0 before), `is_mine` (`!copy_`), `owner` (player id on a copy, null on own client), `data` (JsonValue up to 1 KB that copies receive, set it before the object reaches the room), event `on_corrected` (the room took a move back and put the object there).

#### `OnValidate()` (editor only)
If authority is Server and `key_` is empty, makes a 12-char key from a new GUID. The key stays with the scene. Export Scene gives copies of an object their own key.

#### `OnEnable()` / `OnDisable()`
Server objects with a key register in / leave `placed_` (leave only if the stored one is this).

#### `placed(string key)` (internal static)
Looks up a server object by key; null for null key, missing or destroyed. Called by `SyncRoom` when the world arrives.

#### `LateUpdate()`
The main loop, after everything moved this frame.
- Server authority: if no room yet, do nothing (scene plays on its own). If held, `send_held()`; otherwise `draw()`.
- Copy: `draw()`.
- Own player object: if its room is not the current one, `room_ended()`. If no current room, return. If `object_ == 0` and not spawning and time reached `retry_at_`, `spawn(current)`. Else compute velocity from position change and call `room.sync_move` with server-axes values (even when standing still, because a lost correction comes again only while moves come).
Uses `SyncRoom.current`.

#### `spawn(SyncRoom room)`
Calls `room.room.sync_spawn(options(), callback)`. In the callback: clear `spawning_`; if the component was destroyed or the room ended meanwhile, and the reply was ok and room not ended, despawn the new object and return. If the reply failed, log a warning (adds "join the room with binary on" for `sync_needs_binary`) and set `retry_at_` 5 seconds ahead. On success, store room, object number, last position and call `room.add(object_, this)`.

#### `options()`
Builds `SyncOptions`: prefab (own name without "(Clone)" if `prefab_` empty), data, max_speed, step, skin, position and rotation in server axes. Shape comes from the first found of CharacterController, CapsuleCollider, SphereCollider, BoxCollider, scaled by `lossyScale` (width = max of |x|,|z|, tall = |y|). Center is transformed by the object's transform and converted to server axes. No collider: no shape set. Servers up to Ansekai 1.18 check with this shape, on newer ones the template of the room decides.

#### `capsule(made, radius, height)` (static)
Sets Capsule shape; the server wants only the straight part so `height = max(height - 2*radius, 0)`.

#### `correct(SyncPose pose)` (internal)
Puts the object where the room says. For server objects the room checks the collider's body center, so the offset and turn from `body_of` are removed first. A CharacterController is disabled, moved and re-enabled (or it would move it back); a non-kinematic Rigidbody gets `position`/`rotation` set too; otherwise a plain `SetPositionAndRotation`. Updates `last_position_` and raises `on_corrected`.

#### `become_copy(room, sync_object, owner, data)` (internal)
Marks this as a copy: stores room, number, owner, data; disables every `only_mine_` item; makes Rigidbody kinematic and disables CharacterController (physics of this client would pull it away). Called by `SyncRoom` after instantiating a prefab.

#### `draw()`
If the room ended, `room_ended()`. Else `sync_sample(object_, render_time(delay_))` and place the body from the pose (converted from server axes). Samples are blended between snapshots, so copies are smooth.

#### `body_of(Collider, out offset, out turn)` (public static)
Gives the collider's center offset (scaled by lossyScale) and, for a CapsuleCollider whose direction is x or z, the rotation that turns it upright (the server capsule stands along y). Box and sphere: offset only. Used by `correct`, `pose_of_body` and `place_body` (grep: no other file calls it; it is `public static` but only `AnsekaiSync.cs` uses it).

#### `pose_of_body(out position, out rotation)` (private)
The pose of the collider center rather than the object's pivot: position plus rotated offset, rotation times turn. Used by `send_held`.

#### `place_body(position, rotation)` (private)
Inverse of the above for server objects: remove the offset so the object sits around its body, then `SetPositionAndRotation`. Player objects are placed directly.

#### `bind_world(SyncRoom room, uint sync_object)` (internal)
A room has this server object: store room and number, not held, remember `was_kinematic_` and make the Rigidbody kinematic so its own physics wait.

#### `authority_changed(bool mine, SyncPose pose)` (internal)
Who holds the server object changed. Sets `held_`, places the body at the pose, resets `last_position_`. For a Rigidbody: kinematic unless (mine and it was not kinematic before); when mine and dynamic, takes the room's velocity.

#### `send_held()`
Each frame while held: pose of body, velocity from last position, `sync_move`.

#### `room_ended()` (internal)
Server object: restore kinematic flag, forget room and number, not held. Copy: `Destroy(gameObject)`. Own object: forget room and number, clear `spawning_`; it will spawn again in the next room.

#### `OnDestroy()`
Server objects do nothing. Else if it has a room and number: `room_.remove(object_)`, and if it is not a copy and the room has not ended, `sync_despawn`.

### `Runtime/AnsekaiUnityExtensions.cs` — Unity types to core types, and device language

The core has its own `Vec3` and `Quat` with no Unity reference. This static class converts. Namespace `ansekai`.

#### `to_unity(Vec3)` / `to_vec3(Vector3)` / `to_unity(Quat)` / `to_quat(Quaternion)`
Plain field-by-field copies, no axis change. Use these for game data in room messages (stays in Unity axes).

#### `to_server_axes(Vector3)` / `from_server_axes(Vec3)`
Synced objects and worlds use the server's right-handed axes (like Jolt and Godot): z changes sign.

#### `to_server_axes(Quaternion)` / `from_server_axes(Quat)`
Rotation: x and y change sign (`-x, -y, z, w`). Same formula both ways.

#### `to_json_value(Vector3)`
Makes `{"$v":[x,y,z]}` via `JsonValue.of(Vec3)`, to put in a room message or Realtime value. Unity axes, no flip.

#### `kLanguages` (private static dictionary)
`SystemLanguage` -> code ("English" -> "en", "ChineseSimplified" -> "zh-Hans", "ChineseTraditional" -> "zh-Hant", "Chinese" -> "zh", ... 30 entries, "Turkish" -> "tr", etc.). Any language not in the table is unknown.

#### `device_language()`
Code for `Application.systemLanguage`, or empty string when unknown (the game then gets its default language).

#### `load_device_language(Content, done)` / `load_device_language_async(Content, cancel)`
Call `content.load(device_language(), ...)` / `load_async`. Returns the request id / a Task.

### `Runtime/Core/AnsekaiClient.cs` — the entry point of the core

`public sealed partial class AnsekaiClient : IDisposable`. One client = one game connection. Calls never block; callbacks run inside `poll` on the polling thread. The class is partial: `AsyncCalls.cs` adds `call_async`.

#### Constructors
`AnsekaiClient(AnsekaiOptions)` makes a backend with `make_backend`. Internal `AnsekaiClient(IBackend)` lets tests pass a road of their own. Both create `auth`, `data`, `realtime`, `cache`, `content`, `plugins`, `storage`, `rooms` and register `backend_.set_session_listener(auth.raise)` so session changes reach `Auth.on_session`.

#### `make_backend(options)` (static)
Throws `ArgumentNullException` for null options. In a WebGL player returns `WebGLBackend(new JsBridge(), options)`; otherwise `NativeBackend(options, SdkInfo.kName)`. A browser has no native library, so the Web SDK behind a JS bridge works there.

#### Module properties
`auth` (accounts and guests), `data` (saves of the signed-in player), `realtime` (values a whole game shares, with change events), `cache` (values that go away: counters, locks), `content` (texts and remote config), `plugins` (game code on the server), `storage` (player files), `rooms` (matches, lobbies, worlds).

#### `version`
SDK version string from the backend, like "1.0.2".

#### `call(method, params_json, done)`
Raw call of any module method ("data.set" with `{"key":"level","value":3}`). Null method or done throws. Returns the request id, or 0 when it cannot start (then `done` runs next poll with `cannot_start`).

#### `cancel(ulong request)`
Stops a call; its callback runs with `aborted`.

#### `poll()`
Runs the callbacks of finished work, returns how many. Once per frame is enough. `AnsekaiBehaviour.Update` calls it; if you make a client yourself, you must call it.
Any callback may `Dispose` the client: the callbacks behind it are dropped then.

#### `protocol(module)`
The connection a module uses now: "http", "websocket", "webtransport", "tcp" or "udp".

#### `Dispose()`
Disposes the backend. Fine inside a callback, like one that loads another scene.

### `Runtime/Core/AnsekaiLog.cs` — where SDK errors go

#### `AnsekaiLog.on_error` (static Action<string>)
Default writes to `Console.Error`. `AnsekaiBehaviour` swaps it for `Debug.LogError`. Used for errors in code of the game that the SDK ran (callbacks that threw), so one bad callback does not kill polling (callers are in part 2 backends).

### `Runtime/Core/AnsekaiOptions.cs` — what a client starts with

#### `AnsekaiOptions` (class) fields
Fields mirror the native SDK options. `url` (server address, e.g. https://ansekai.dev), `game_key`, `storage_path` (a file for session and game home; null = in memory; a WebGL build uses the storage of the page instead), `memory_only` (default false; the token stays in memory on every platform and a session kept in the page is removed), `timeout_ms` (default 10000, per call), `threads` (default 3, calls waiting on the network at once), `ca_pem` (extra trusted roots in PEM), `insecure_tls` (skip certificate check only for localhost and 127.x; other hosts are always checked).

### `Runtime/Core/AnsekaiResult.cs` — how a raw call ended

#### `AnsekaiResult` (class)
Read-only fields: `request` (id, 0 if never started), `status` (HTTP status, 0 = no answer), `error` (code like `not_signed_in`, `network_error`, `timeout`; null on success), `retry_after` (seconds, with `rate_limited`), `body` (JSON answer, "null" if none), `protocol` (connection the module asks for, empty when this one is right), `body_bytes` (only for a download into memory). Property `ok` = `error == null`. Constructor takes all (body_bytes optional).

### `Runtime/Core/SessionFile.cs` — the file a session stays in

#### `path(folder, url, game_key)` (internal static)
`<folder>/ansekai-<16 hex>.json`, the 16 hex digits are FNV-1a of the address and the key, so two builds of one product with another server or game never read each other's session. A trailing slash of the url changes nothing; another url or key is another file, so a game that changes them signs its players out unless it sets `storage_path` itself. Earlier versions kept every session in `ansekai.json`: when the own file isn't there yet that one is moved to it, so a player stays signed in after the update and only the first client that starts takes it.

#### `forget(folder, url, game_key)` (internal static)
Deletes that file, for a game that turned `keep_session_` off.

### `Runtime/Core/ErrorCodes.cs` — error code strings

#### `ErrorCodes` (static class) constants
Listed in the constants table below. They are the codes in `AnsekaiResult.error`: some come from the server, some the SDK makes with status 0 (`network_error`, `connection_lost`, `timeout`, `certificate_error`, `tls_error`, `aborted`, `cannot_start`). After `network_error` no server ran the call, after `connection_lost` and `timeout` one may have: read what is there before a write goes again. Only `kNoContent` is used inside this chunk (in `Content.load`).

### `Runtime/Core/JsonValue.cs` — a small JSON library

A hand-made JSON value so the package needs no other package. Immutable kinds, mutable object/array builders.

#### `JsonKind` (enum)
`Null, Bool, Number, String, Array, Object`.

#### `JsonValue` (class), state and constructors
Private fields `text_`, `number_`, `flag_`, `items_`, `fields_` (ordered list of key/value pairs, so field order is kept). Private constructors per kind. Property `kind`, `is_null`. Static `kNull` shared null value.

#### `of(string)`, `of(double)`, `of(bool)`
Make a value. `of(null string)` gives `kNull`.

#### `of(Vec3)`
Makes `{"$v":[x,y,z]}`, the way the server reads a vector.

#### `make_array()` / `make_object()`
Empty array / object.

#### `set(key, value)` and overloads `set(key, string)`, `set(key, double)`, `set(key, bool)`
Add or replace a field of an object (throws `InvalidOperationException` if not an object); null value becomes `kNull`. Returns this, so you can chain. The string overload with a **null string leaves the field out** (that is how unset optional parameters are dropped); to write a real null use `set(key, JsonValue.kNull)`.

#### `add(value)`
Append to an array (throws if not an array); null becomes `kNull`; chainable.

#### `get(string)`, `get(int)`, indexers `this[string]`, `this[int]`
Read a field/item. A missing one, or wrong kind, gives `kNull`, so `a["b"]["c"]` never throws.

#### `has(key)`, `count`, `keys()`, `items()`
Does the object have the key; item count of array/object (0 for others); enumerate keys; enumerate array items.

#### `as_string`, `as_number`, `as_long`, `as_bool`
Read with a fallback when the kind differs (no exception). `as_long` truncates a double.

#### `try_vec3(out Vec3)`
True if the value is `{"$v":[x,y,z]}` (3 items) or `{"x","y","z"}` with numbers, as room messages bring them.

#### `parse(string)`
Strict-ish parser. Null throws `ArgumentNullException`; bad JSON throws `FormatException("bad JSON at <index>: why")`; text after the value is an error.

#### `try_parse(string)`
Null for null input or `FormatException`. Used everywhere to read answers.

#### `to_json()` / `ToString()`
Compact JSON text.

#### `write(StringBuilder)` (private)
Writes by kind. Whole numbers below 1e15 print as integers; others use round-trip "R" format with invariant culture.

#### `write_text` (private static)
Escapes `"`, `\`, newline, CR, tab; other chars below 0x20 as `\uXXXX`.

#### `Reader` (private class)
Methods: `at_end`, `fail(why)` (builds the FormatException), `skip_space`, `read_value` (dispatch on first char), `expect(word)` (true/false/null), `nested(read)` (counts the levels: text deeper than `kMaxDepth` 300 is refused, the server reads 256), `read_object`, `read_array`, `read_text` (handles escapes including `\uXXXX`; a surrogate pair becomes two chars, which is fine for .NET strings), `read_number` (takes chars in `+-0123456789.eE`, then `double.TryParse` with invariant culture). Edge cases: duplicate keys in an object are kept in the list (get returns the first); numbers all become doubles, so a 64-bit integer above 2^53 loses precision.

### `Runtime/Core/Auth.cs` — accounts and guests

#### `AuthResult` (class)
Wraps `AnsekaiResult result` and `Player player` (from the answer's "player" field when ok, else null). Properties `ok`, `error`.

#### `Auth` (class, partial)
Players of a game: accounts with email, or guests with none. The session stays on the device between runs. Created internally by `AnsekaiClient`.

#### `on_session` (event)
Every change of the signed-in player (e.g. the server ended the session), so you can show login. Runs inside poll. Raised through internal `raise`.

#### `player`
Signed-in player of this device without asking the server (`backend_.player_json()`), null if nobody.

#### `register(email, password, done)`, `login(...)`, `upgrade(...)`
Via private `account` -> methods `auth.register`, `auth.login`, `auth.upgrade` with `{"email","password"}`. `upgrade` gives the guest of this device an email and password.

#### `guest(done)`
`auth.guest`: start without an account; the game must have guests on.

#### `google(id_token, done)` / `upgrade_google(id_token, done)`
`auth.google` / `auth.upgrade` with `{"idToken"}`. The game must have Google on and the client ID set in the panel. A new Google account becomes a player; a player who registered its email gets it. `upgrade_google` keeps the guest's id and saves.

#### `EmailChange` (class)
What `change_email` answers: `ticket`, and `current_code`, true when the address the account has now got a code of its own. `from_json` returns null if the JSON is not an object.

#### `forgot_password(email, done, language = null)` / `reset_password(ticket, code, password, done)`
`auth.forgot` with `{"email","locale"}` mails a code, the value of the `Reply<string>` is the ticket. It comes for an email nobody has too, so nobody learns who plays. `auth.reset` with `{"ticket","code","password"}` sets the new password; it signs nobody in and ends every session of the player. Neither needs a signed-in player.

#### `verify_email(done, language = null)` / `change_email(email, password, done, language = null)` / `confirm_email(ticket, code, done, current_code = null)`
`auth.verify` mails a code to the signed-in player and gives a ticket. `auth.email` with `{"email","password","locale"}` asks for another email, a code goes to the new address, and one to the old when the player proved that. `auth.confirm` with `{"ticket","code","currentCode"}` finishes either of them: the answer names the player with `verified` true, the session goes on and `on_session` tells `Upgraded`. After a change every other session of the player ends. A player who only signs in with Google has no password: a proven email is enough, `verify_first` asks for the proof. A guest has no email and gets `no_email`, a wrong password is `invalid_credentials` and an address of another player `email_taken`.

#### `logout(done)`
`auth.logout`. The player is gone from this device even when the server can not be reached.

#### `me(done)`
`auth.me`: asks the server who is signed in.

#### `raise(SessionChange)` (internal), `account(...)`, `mail_code(...)`, `send(...)` (private)
`send` throws on null `done`, serializes parameters (null allowed) and calls `backend_.call`, wrapping the result into `AuthResult`. `mail_code` adds the language and reads the ticket of the answer. Each public method returns the request id (0 = could not start).

### `Runtime/Core/Cache.cs` — values that go away

#### `CacheEntry`
Read-only: `key`, `value`, `tier` ("memory" or "disk"), `expires_at` (null when it stays until the cache needs room). `from_json` returns null if the JSON is not an object (reads keys `key`, `value`, `tier`, `expiresAt`).

#### `CacheOptions`
`tier` ("memory" is fastest; "disk" keeps more and counts against cloud saves), `ttl` (seconds, up to 30 days, 0 leaves it out; the "30 days" limit is enforced by the server, unclear here). Internal `into(parameters)` adds tier (skipped if null) and ttl (only if > 0).

#### `Cache` (class)
Nothing survives a server restart; keep what matters in Player Data.
- `get(key, done, shared=false)` -> `cache.get`; `shared` reads a key of the whole game (server code writes those). Missing or expired: `not_found` (unclear: the exact string; the constants list has `key_not_found`).
- `set(key, value, done, options)` -> `cache.set`.
- `set_if_absent(...)` -> `cache.set` with `onlyIfAbsent:true`; ends with `key_exists` if someone was first.
- `delete(key, done)` -> `cache.delete`; `Reply<bool>`, true on success.
- `increment(key, by, done, options)` -> `cache.increment`; missing key starts at zero; options count only for a new key.
- `entry` (private) reads `json["entry"]`; `with` (private static) merges options.

### `Runtime/Core/Content.cs` — texts and remote config

Texts in many languages plus remote config that the panel publishes. The device keeps the last version: a start with nothing new is one small request; an offline start gets the kept one. State: `texts_`, `config_` (JSON objects).

#### `language`, `version`
Language of the loaded texts (empty before first load) and live version (0 before).

#### `load(language, done)`
Gets texts and config; null language = the game's default. Calls `backend_.content`. If the body is a JSON object it is kept (`keep`); if the error is `no_content` (game published nothing) it keeps empty objects. `done` gets `Reply<bool>`; the value is true only when an object arrived. Throws on null `done`. Note: after `no_content` the value is false, so show your own texts.

#### `text(key, parameters=null, fallback=null)`
Returns the text, or `fallback`, or the key itself if missing. `{name}` placeholders are replaced from `parameters` using invariant culture. Example: text "Hello {name}" with `{ "name": "Ann" }` gives "Hello Ann".

#### `has(key)`
Does the loaded version have the text.

#### `get_bool`, `get_long`, `get_int`, `get_double`, `get_float`, `get_string`, `get_json`
Remote config values with a fallback when missing or of another type. `get_json` returns the value as is or JSON null. Note `get_int` casts a long to int (can overflow).

#### `keep(json)` (private)
Stores `texts`, `config`, `language`, `version` from an answer.

### `Runtime/Core/Data.cs` — Player Data

#### `DataEntry`
`key`, `value`, `version` (goes up with every write), `updated_at`, `access` ("private", "public" or "server"). `from_json` null for non-objects.

#### `Data` (class)
Every call belongs to the signed-in player.
- `get(key, done, player_id=null)` -> `data.get`; another player's only public keys answer; missing: not found.
- `list(done, player_id=null)` -> `data.list`; reads every visible key, `Reply<IReadOnlyList<DataEntry>>`.
- `set(key, value, done, version=null)` -> `data.set`; with `version` the write is refused if the key changed since; 0 means it must not exist.
- `delete(key, done, version=null)` -> `data.delete`; `Reply<bool>`.
- `increment(key, by, done)` -> `data.increment` atomically; missing key starts from zero.
- `entry` (private), `with_version` (internal static; also used by Realtime in part 2).

### `Runtime/Core/AsyncCalls.cs` — Task versions of every call

A header comment gives the rules: each callback call has a `*_async` twin returning a `Task`. The Task completes in `poll` on the polling thread (Unity main thread), so code after `await` may touch the scene. The Task twins live in `partial` classes `Auth`, `Data`, `Cache`, `Content`, `Plugins`, `Realtime`, `Storage`, `Rooms`, `Room` and `AnsekaiClient`; `Calls` (internal, in `Runtime/Core/Reply.cs`, part 2) holds `send<T>` and `wait<T>`. A `CancellationToken` cancels the call and the result says `aborted`. **Never block with `Wait` or `Result`**: poll must run for the Task to complete, so you would deadlock. All are one-liners over `Calls.wait<T>(backend_, done => original(...), cancel)`.

Entries (names; parameters are those of the callback method with an added optional `cancel`):
- `AnsekaiClient.call_async(method, params_json=null)`.
- `Auth`: `register_async`, `login_async`, `guest_async`, `upgrade_async`, `google_async`, `upgrade_google_async`, `forgot_password_async`, `reset_password_async`, `verify_email_async`, `change_email_async`, `confirm_email_async`, `logout_async`, `me_async`.
- `Data`: `get_async`, `list_async`, `set_async`, `delete_async`, `increment_async`.
- `Cache`: `get_async`, `set_async`, `set_if_absent_async`, `delete_async`, `increment_async`.
- `Content`: `load_async`.
- `Plugins`: `call_async(name, parameters)`.
- `Realtime`: `get_async`, `list_async(path, after, limit)`, `set_async`, `delete_async`.
- `Storage`: `upload_async`, `upload_file_async`, `replace_async`, `download_async`, `download_file_async`, `info_async`, `list_async`, `update_async`, `move_async`, `delete_async`, `url_async`.
- `Rooms`: `match_async` (cancel the token to leave the line), `current_async`, `create_async`, `list_async`, `regions_async`.
- `Room`: `send_async`.
Note the parameter order differs from the callback methods: in the Task twins the optional `version`/`player_id` etc. come before `cancel`, and `done` is dropped.

### `Runtime/Core/IBackend.cs` — what a road to the server must do

`internal interface IBackend : IDisposable`. Two implementations: `NativeBackend` (libansekai) and `WebGLBackend` (Web SDK via `IWebBridge`), plus a test one. Members: `version()`; `call`, `cancel`; event `closed` (once when the backend closes, after waiting callbacks were dropped); `is_closed()`; `poll()`; `protocol(module)`; `set_session_listener`; `player_json()`; storage `upload`, `upload_file`, `download`, `download_file`, `transfer_progress`, `cancel_transfer` (bytes of an upload are copied before return; in-memory download gives `body_bytes`); `content(language, done)`; rooms `match`, `cancel_match`, `set_assigned_listener`, `join(room_id, binary, listener)`, `room_send`, `room_input`, `room_leave`, `room_protocol`, `room_time`, `room_ping`, `room_render_time(room, delay)`, `room_state_json`; sync `sync_spawn`, `sync_despawn`, `sync_move(room, object, in SyncPose)`, `sync_sample(..., out SyncPose)` (false when they can not, like an object that is not there); `subscribe(path, listener)` / `unsubscribe` for the Realtime Database (returns id or 0).

### `Runtime/Core/JsBridge.cs` — WebGL road into JavaScript

Compiled only in a WebGL player (`UNITY_WEBGL && !UNITY_EDITOR`). The jslib is `Runtime/Plugins/WebGL/ansekai.jslib`, made by `WebGL~/build.mjs`.

#### `JsBridge : IWebBridge`
Imports (`__Internal`): `ansekai_web_command`, `ansekai_web_free`, `ansekai_web_put`, `ansekai_web_take_size`, `ansekai_web_take`.
- `command(name, args_json)`: allocates UTF-8 text for both, calls JS, reads the answer string (null if pointer zero), frees the answer and the two temp strings (always, via `finally`).
- `put(token, data)`: pushes bytes to JS under a token (used for uploads).
- `take_size(token)`: size of bytes waiting for the token.
- `take(token)`: copies them out; null if size is negative.
`Utf8` helper is in part 2 (unclear: not read here).

### `Runtime/Core/MonoPInvokeCallbackAttribute.cs` — IL2CPP helper

Compiled only when `!UNITY_5_3_OR_NEWER` (outside Unity, like unit tests). It defines `AOT.MonoPInvokeCallbackAttribute(Type)` so the same attribute name used on native callbacks compiles there. Inside Unity the real one is used. IL2CPP needs the attribute to find methods that native code calls back.

### `Runtime/Core/Native.cs` — P/Invoke to libansekai

Compiled except in a WebGL player. `internal static class Native`.

#### `kLibrary`
`"__Internal"` on iOS player (native SDK linked into the app), else `"ansekai"`.

#### Structs (`StructLayout.Sequential`, must match the C header `ansekai.h`)
`Options` (size, url, game_key, storage_path, timeout_ms, threads, ca_pem, insecure_tls, sdk), `Result` (request, status, error, retry_after, body, protocol, body_size), `SessionChange` (reason, player, error), `Change` (subscription, path, value, deleted, revision), `RoomEventData` (room, type, data, error), `SyncOptions` (size, prefab, data, shape, radius, height, box_x/y/z, center_x/y/z, max_speed, step, skin, position_x/y/z, rotation_x/y/z/w; arrays are split into fields so it stays blittable). Strings are `IntPtr` (UTF-8 allocated by the caller). Changing a field order or type silently breaks the library: keep in step with `ansekai.h`.

#### Delegates (cdecl)
`RoomCallback`, `AssignedCallback`, `ChangeCallback`, `ResultCallback`, `SessionCallback`: all `(IntPtr user, IntPtr data)`. The managed methods behind them must be static with `[MonoPInvokeCallback]` for IL2CPP (they live in `NativeBackend`, part 2).

#### Functions (one DllImport per C function)
`ansekai_version`, `ansekai_options_init`, `ansekai_create`, `ansekai_destroy`, `ansekai_poll`, `ansekai_call`, `ansekai_cancel`, `ansekai_protocol`, `ansekai_on_session`, `ansekai_player`, `ansekai_subscribe`, `ansekai_unsubscribe`, `ansekai_upload`, `ansekai_upload_file`, `ansekai_download`, `ansekai_download_file`, `ansekai_transfer_progress`, `ansekai_cancel_transfer`, `ansekai_content`, `ansekai_match`, `ansekai_cancel_match`, `ansekai_on_assigned`, `ansekai_join`, `ansekai_room_send`, `ansekai_room_input`, `ansekai_room_leave`, `ansekai_room_protocol`, `ansekai_room_time`, `ansekai_room_ping`, `ansekai_room_render_time`, `ansekai_room_state`, `ansekai_sync_options_init`, `ansekai_sync_spawn`, `ansekai_sync_despawn`, `ansekai_sync_move`, `ansekai_sync_sample`. Pointer returns (`IntPtr`) are strings owned by the library; the managed side copies them. `ansekai_player` and `ansekai_room_state` fill a caller buffer and return the size needed. All called from `NativeBackend` (part 2).

## Settings, constants and limits

| Name | Value | Meaning |
|---|---|---|
| `AnsekaiOptions.timeout_ms` | 10000 | Timeout of one call |
| `AnsekaiOptions.threads` | 3 | Calls waiting on the network at once |
| `AnsekaiOptions.insecure_tls` | false | Only skips checks for localhost / 127.x |
| session file | `persistentDataPath/ansekai-<16 hex>.json` | Where the Unity component keeps the session |
| `AnsekaiBehaviour.keep_between_scenes_` | true | DontDestroyOnLoad |
| `AnsekaiSync.step_` | 0.3 | Stair height that is no wall |
| `AnsekaiSync.skin_` | 0.08 | Wall touch distance that is no hit |
| `AnsekaiSync.delay_` | 0.1 s | Render delay of copies |
| `AnsekaiSync.max_speed_` | 0 | No speed check, only counts on servers up to Ansekai 1.18 |
| `AnsekaiSync` spawn retry | 5 s | Wait after a failed spawn |
| `AnsekaiSync.data` | up to 1 KB | JSON copies receive |
| `CacheOptions.ttl` | 0 = unset; max 30 days | Seconds to live |
| `Native.kLibrary` | "ansekai" / "__Internal" (iOS) | Library name |
| `ErrorCodes.kNotSignedIn` | not_signed_in | No player signed in |
| `kTokenExpired` | token_expired | Session token ran out |
| `kKeyNotFound` | key_not_found | Key missing |
| `kEmailTaken` | email_taken | Email already registered |
| `kMailOff` | mail_off | The game has no mail account in the panel, no code can go out |
| `kWrongCode` | wrong_code | The code is not the one of the mail |
| `kCodeExpired` | code_expired | Five wrong codes, a ticket whose time is over or one used already: ask for a new code |
| `kAlreadyVerified` | already_verified | The email is proven already |
| `kVerifyFirst` | verify_first | A player without a password proves the email before changing it |
| `kPathNotFound` | path_not_found | Realtime path missing |
| `kNoContent` | no_content | Game published no texts/config |
| `kKeyExists` | key_exists | `set_if_absent` lost |
| `kFileNotFound` | file_not_found | Storage file missing |
| `kSdkOff` | sdk_off | (unclear: SDK access off for the game, from the server) |
| `kRateLimited` | rate_limited | Wait `retry_after` seconds |
| `kServerError` | server_error | Server failed |
| `kNetworkError` | network_error | No server ran the call, status 0 |
| `kConnectionLost` | connection_lost | It left, the connection broke before the answer: it may have run |
| `kTimeout` | timeout | Call took too long |
| `kCertificateError` | certificate_error | Certificate check failed |
| `kTlsError` | tls_error | TLS failed |
| `kUnknownMethod` | unknown_method | Method name not known |
| `kAborted` | aborted | Cancelled |
| `kOutOfMemory` | out_of_memory | The answer doesn't fit in the memory of the device; `download_file` writes a big file to the disk |
| `kCannotStart` | cannot_start | Call never started (e.g. params not a JSON object) |

## Things that bite

- Callbacks only run inside `poll`. If nothing polls (no `AnsekaiBehaviour.Update`, or the client was never touched so `client_` is null), nothing completes.
- Never `.Wait()` / `.Result` on the `*_async` Tasks: deadlock, since the Task completes in `poll`.
- The codes by mail are methods of `ansekai_call` like every call of `Auth`, `Native.cs` has no function of their own for them. A native library or a Web SDK from before them ends such a call with `unknown_method`, the client starts and does the rest as always.
- `Auth.player` is the player of the last sign in or `Upgraded` on this device. An email proven on another device shows in `me`, and `verify_email` says `already_verified`.
- `AnsekaiBehaviour.client` is lazy; `Update` only polls an existing client.
- `OnDestroy` disposes the client; waiting callbacks are dropped, they do not run with `aborted`.
- A null string in `JsonValue.set(key, string)` omits the field; this is deliberate for optional parameters. Use `kNull` for a real null.
- Numbers in JSON are doubles; big 64-bit ids lose precision above 2^53.
- Two axis systems: synced objects and worlds use server axes (z flipped); room-message vectors stay in Unity axes. Do not mix `to_vec3` and `to_server_axes`.
- `AnsekaiSync`: the `data` must be set before the object reaches the room. Rooms must be joined with binary on or spawn fails with `sync_needs_binary` and retries every 5 s. CharacterController and non-kinematic Rigidbody must be moved the special way in `correct`, or they move the object back.
- Only the newest `AnsekaiBehaviour` is `current_`; prefabs and `player_id` come from it.
- `Native` struct layouts must match `ansekai.h` exactly; callbacks into C# need `[MonoPInvokeCallback]` on IL2CPP.
- `insecure_tls` cannot be used to reach a remote host; it only affects local ones.

## How to change it

1. **Add a new call to an existing module** (say `Data.rename`): add the method in `Runtime/Core/Data.cs` building a `JsonValue` object and using `Calls.send(backend_, "data.rename", params, read_fn, done)`; add the `rename_async` twin in `Runtime/Core/AsyncCalls.cs` inside `partial class Data`. The method name string must exist on the server and in the native SDK.
2. **Add a new module**: make a `partial class` file in `Runtime/Core/` with an internal constructor taking `IBackend`; add a property and construction line in `AnsekaiClient` (constructor); add its `*_async` twins in `AsyncCalls.cs`.
3. **Add a native function**: add a `[DllImport]` line in `Runtime/Core/Native.cs` (and keep structs in step with `ansekai.h`), add the method to `IBackend`, implement it in `NativeBackend` and `WebGLBackend` (part 2) and the test backend.
4. **Add a new error code**: add a `const string` in `Runtime/Core/ErrorCodes.cs`; the value must be the exact text the server or SDK puts in `AnsekaiResult.error`.
5. **Support a new device language**: add a `[SystemLanguage.X] = "code"` entry to `kLanguages` in `Runtime/AnsekaiUnityExtensions.cs`.
6. **Add a setting to the component**: add a `[SerializeField]` in `AnsekaiBehaviour`, pass it in `make_client`, and add the field to `AnsekaiOptions` and to `Native.Options` / `NativeBackend` if the native side needs it.
