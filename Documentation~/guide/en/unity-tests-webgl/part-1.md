# unity-tests-webgl — part 1: the Cube Party sample and the Core.Tests test suite

## What this part is

This part covers two things that live in the Unity SDK repo (Ansekai-Unity).

First, the **Cube Party sample** (`Samples~/CubeParty`). Ansekai is a backend for games: you make a game in Unity, and Ansekai gives you accounts, saved data, files, rooms and so on. A **room** is one running match on the server, where players meet. A **plugin** is a script that runs on the server. **Kumi** is the visual scripting tool of Ansekai: you draw a graph in the panel (the admin website) and Kumi writes **Luau** code (Luau is a small, safe scripting language) from it. Cube Party is a tiny multiplayer game: every player is a cube in one arena, the room drops glowing gems, and the first cube that touches a gem scores a point. It is one C# script (`CubeParty.cs`) plus the server script that Kumi wrote (`cubes.luau`). The C# script builds the whole scene at runtime, so the user only puts it on an empty object.

Second, the **Core.Tests** project (`Tests~/Core.Tests`), the first half of it (the rest is in part 2). These are xunit tests (xunit is the common .NET test library) for the "Core" of the Unity SDK, the part with no `UnityEngine` reference, so it builds and runs outside the Unity editor with plain `dotnet test`. The Core has two **backends** (a backend is the road a call takes to the server): the **native** road, a C library called `libansekai` (the native SDK, built outside Unity, loaded with P/Invoke, which is how C# calls C), and the **WebGL** road, the Web SDK (JavaScript) behind a "bridge" that is run in `node`. Most tests talk to a real Ansekai server and a real test game. They need environment variables; without them, they are skipped (not failed).

Words you will meet: **main** = the central Ansekai server; **home** = the server where a room runs; **Tsunagi** = the io_uring network engine that Ansekai is built on; **Kura** = the object store used for files; **world** = a level made of floor and walls that the server uses to check moves; **sync** = AnsekaiSync, the feature that keeps objects (like a hero) synchronized between players, with the server checking the moves.

## How it works from start to finish

### The sample

```
press Play
  Start()                      -> make_arena(), build AnsekaiClient
    auth.me_async / guest_async  -> sign in (guest if nobody is signed in)
    rooms.list_async("cubes")    -> find an open arena, or rooms.create_async
    rooms.join(id, on_event)     -> Room
  on_event(Joined)             -> send "hello", spawn_cube() -> room_.sync_spawn
  every frame: Update()
    client_.poll()               -> SDK callbacks run HERE, on the main thread
    draw other cubes (sync_sample), move_ball, move my cube, sync_move
  room events: State / SyncSpawned / SyncDespawned / SyncCorrected / SyncAuthority
```

On the server, `cubes.luau` keeps the gems and the scores. Every tick it reads the position of each player's cube (`ansekai.room.sync.position`), and if the cube is close to a gem it adds a point, moves the gem somewhere new, writes the state and broadcasts a "pick" message.

### The tests

Every test class has the same small helpers:

```
connect()/signed_in()   read ANSEKAI_URL + ANSEKAI_KEY, Skip if missing
start a call            client.something(..., callback)  -> returns a request id (0 = could not start)
until()/finish()/pump() loop: client.poll(); Thread.Sleep(5);  until the callback or Task is done
assert                  on the Reply / AnsekaiResult
```

The key idea: **nothing completes until the game calls `client.poll()`**. `poll()` is what runs the callbacks on the thread that calls it. In a game you call it once per frame. In a test, a small loop does it, with a time limit so a stuck test fails instead of hanging forever.

The native tests need `ANSEKAI_LIB` (path to `libansekai`). `NativeLibrary.cs` registers a resolver so that `[DllImport("ansekai")]` finds that file. The WebGL tests need `node` and the `WebGL~/node_modules` folder instead.

Environment variables used in this part (all read with `Environment.GetEnvironmentVariable`):

| Variable | Used by | Meaning |
|---|---|---|
| `ANSEKAI_LIB` | `TestLibrary` | path of the native `libansekai` file |
| `ANSEKAI_URL` | most tests | URL of the test server |
| `ANSEKAI_KEY` | most tests | game key of the test game |
| `ANSEKAI_KEY_OFF` | `ClientTests`, `WebGLTests` | key of a game with Unity (and its WebGL builds) switched off |
| `ANSEKAI_KEY_NONE` | `WebGLTests` | key of a game with every SDK switched off |
| `ANSEKAI_KEY_ONLY_WEBGL` | `WebGLTests` | key of a game with only Unity WebGL switched on |
| `ANSEKAI_TLS_URL` | `RoomTests` | URL of the test server over TLS |
| `ANSEKAI_TLS_CA` | `RoomTests` | path of the PEM certificate of the test server to trust |
| `ANSEKAI_SYNC_TEMPLATE` | `SyncTests`, `WebGLTests` | room template whose world has a floor at y 0 and a wall whose near face is at x 4.5 |
| `ANSEKAI_SYNC_OBJECTS_TEMPLATE` | `SyncTests` | room template whose world has a floor at y 0 and a ball with key "ball" at x 0 |

## Files

### `Samples~/CubeParty/CubeParty.cs` — the whole Cube Party game as one MonoBehaviour

A `MonoBehaviour` is a script that Unity attaches to an object and calls (`Start`, `Update`, `OnGUI`, `OnDestroy`). This one lives in the namespace `ansekai.samples`. It is also compiled by the `Sample.Check` project (see part 2) against Unity stubs, so the sample keeps compiling without the editor. The file was written for the Godot demo to meet it: the cubes use the same prefab name, so a Unity player and a Godot player are in one arena.

#### `class CubeParty : MonoBehaviour`
The game. Put it on an empty object in an empty scene, fill in the URL and game key, press play.

Serialized fields (shown in the Unity inspector):
- `url_` (default `https://ansekai.dev`): the server.
- `game_key_` (default empty): the game key. If empty, `Start` writes a message on screen and stops.
- `template_` (default `"cubes"`): the room template name. It must exist in the panel (see the sample README: create a template `cubes`, paste `cubes.luau`, tick rate 16, "Players can open rooms", "Close when it stays empty").
- `material_`: optional material for all objects, for render pipelines whose default material the primitives do not get.
- `new_player_each_run_` (default true): when on, every run is a new guest (no storage file). When off, the session is kept in `cube-party.json` under `Application.persistentDataPath`, so the editor and builds share one player.

#### Constants
- `kSpeed = 6f`: walking speed of a cube in meters per second (also the base for ball kick speed: `kSpeed + 1`).
- `kArena = 19.4f`: the cube is clamped to +-19.4 m. The walls are at 20 m from the middle and a cube is 1 m wide.
- `kBallRadius = 0.6f`: radius of the ball.
- `kCube = "res://cube.tscn"`: the prefab name sent to the server. It is the name of the Godot scene, on purpose, so both engines draw each other.

#### `class Player` (private, sealed)
What the room state says about one player: `name` (default "Cube"), `score`, `hue` (-1 means not known yet). Filled by `apply`.

#### `class Other` (private, sealed)
A cube of another player: `body` (the GameObject), `owner` (player id), `hue` (last color applied, -1 at first).

#### Fields
`client_`, `room_`, `me_` (my player id), `mine_` (my cube), `mine_object_` (the sync object number of my cube, 0 until the server answers), `mine_hue_`, `ball_`, `ball_object_`, `holding_ball_` (true when this player has authority over the ball), `ball_velocity_`, `status_` (text on screen, starts "Connecting..."), and three dictionaries: `players_` (id to `Player`), `others_` (sync object number to `Other`), `gems_` (state key to GameObject).

#### `async void Start()`
Unity calls it once. Steps, in order:
1. `Application.runInBackground = true`, so two copies on one machine both keep running (a call waits for a frame to finish).
2. `AnsekaiLog.on_error` is set so that errors from game code that threw also go to the screen and `Debug.LogError`.
3. If `game_key_` is empty: set status and return.
4. `make_arena()`.
5. In a try block: create `AnsekaiClient` with `AnsekaiOptions` (`url`, `game_key`, `storage_path`: null when `new_player_each_run_`, else the file path).
6. `client_.auth.me_async()`; if `player` is null, `auth.guest_async()`. If that is not `ok`, show the error and status code and stop.
7. `me_ = client_.auth.player.id`.
8. `rooms.list_async(template_)`: take the first open room; if none, `rooms.create_async(template_)` (fails if the template does not let players open rooms).
9. `room_ = client_.rooms.join(info.id, on_event)`.
Any exception is caught and shown (exception type and message), and logged in full. Side effects: network calls, creates GameObjects. It is `async void` because Unity calls it; the awaits resume on the main thread because the SDK completes Tasks inside `poll()`.

#### `void on_event(RoomEvent change)`
The room callback, called from `client_.poll()`. A switch on `change.type`:
- `Joined`: status "In the arena", send `{kind:"hello", name:"Unity <first 4 chars of id>"}` with `room_.send`, then `spawn_cube()`.
- `State`: `apply(change.data)`.
- `SyncSpawned`: `spawned(data)`. `SyncDespawned`: `despawned(object)`. `SyncCorrected`: `corrected(data)`. `SyncAuthority`: `authority(data)`.
- `Failed`: status "Could not join: ...".
- `Closed`, `Kicked`, `Lost`: status "Out of the arena: <type>".

#### `void spawn_cube()`
Makes my cube. Picks a random start in -8..8 on x and z, creates a Unity cube primitive 0.5 m above the floor, and calls `room_.sync_spawn` with `SyncOptions`: `prefab = kCube`, `shape = SyncShape.Box`, `box = (1,1,1)`, `center = (0,0.5,0)`, `max_speed = 11` (a room on a server up to Ansekai 1.18 rejects faster moves, on newer ones the template says it), `position = start.to_server_axes()`. The callback stores `mine_object_` when `ok`, else shows the error. Edge: until the callback fires, `mine_object_` is 0 and `Update` does not move the cube.

#### `void spawned(JsonValue data)`
Called when the room says an object exists. If its `authority` is `"server"`: if its `key` is `"ball"`, store `ball_object_`, create the ball sphere once, scale it to the diameter and tint it orange. Other server objects are ignored. Otherwise it is a cube of a player: if already known, return; else create a cube primitive and remember its `owner`. Note it also receives my own cube? (unclear: the SyncTests show the spawner does not hear its own `SyncSpawned`, so only other players' cubes arrive here.)

#### `void despawned(uint number)`
Destroys the body of that other cube and removes it from `others_`.

#### `void corrected(JsonValue data)`
The room took a move back (anti-cheat or wall hit). Reads `SyncPose.from_json(data)`. If the object is my cube, put it at the pose position (converted with `from_server_axes()`, plus 0.5 m up because the server position is the feet). If it is the ball, put it there and zero the velocity.

#### `void authority(JsonValue data)`
The room gave the ball to a player or took it back. Ignores other objects. Sets `holding_ball_` to `owner == me_`. If I hold it, copy the pose position and velocity to the ball. Why: the player who touches the ball moves it from now on, and the server checks the moves; a second after the last touch the server takes it back.

#### `void apply(JsonValue change)`
Reads a room state change (`set` map and `removed` list). Keys starting `players/` create or update a `Player` (name, score, hue). Keys starting `gems/` whose value is a vector (`try_vec3`) create a yellow sphere of 0.7 scale the first time, and place it at `place.from_server_axes()` (z goes the other way in Unity). Keys in `removed` that start with `players/` remove the player.

#### `void Update()`
Every frame. Calls `client_?.poll()` first (all callbacks run here). If there is no room, return. Gets `room_.render_time()` (a moment a little in the past, so others are smooth). For every other cube: `room_.sync_sample(number, moment, out pose)` puts it between two snapshots; if the owner's hue changed, tint it with `Color.HSVToRGB(hue/360, 0.7, 0.9)`. Then `move_ball(moment)`. If my cube is not ready (`mine_` null or `mine_object_ == 0`) return. Tint mine by hue. Read keys with `read_move()`, move the cube locally at once (`kSpeed * Time.deltaTime`, clamped to `kArena`), and call `room_.sync_move(mine_object_, feet position, rotation)` every frame, even standing still. Finally move the main camera to 12 up and 9 behind, looking at the cube.

#### `void move_ball(double moment)`
If no ball yet, return. If I do not hold it: sample its pose from the room. If I hold it: if my cube is within `0.5 + kBallRadius + 0.1` on both x and z, kick it away at `kSpeed + 1`; integrate position by velocity; apply friction (`1 - 1.2*dt`); bounce off walls at `20 - kBallRadius` with 0.6 of the speed; keep `y = kBallRadius`; send `room_.sync_move(ball_object_, position, identity rotation, velocity)`.

#### `static Vector2 read_move()`
Reads WASD and arrows. Uses `#if ENABLE_INPUT_SYSTEM` (the new Input System, default in Unity 6) with `Keyboard.current`; else `#elif ENABLE_LEGACY_INPUT_MANAGER` (`Input.GetAxisRaw`); else zero. Returns x (right minus left) and y (up minus down).

#### `void tint(GameObject body, Color color)`
Sets the color. If `material_` is set, uses it as the shared material. Then `renderer.material.color = color`, which makes a copy for this renderer so every cube has its own color. Why not find a shader by name: it would be stripped from a build that nothing refers to.

#### `void OnGUI()`
Draws `status_` at the top left, then one line per player: `name: score` with "(you)" for me.

#### `void OnDestroy()`
`room_?.leave()` then `client_?.Dispose()`.

#### `void make_arena()`
Builds a 40 x 40 floor (cube scaled 40,1,40 at y -0.5) and four walls 1.6 m high around it (at +-20.25), with colors. If there is no `Camera.main`, makes a camera tagged "MainCamera"; if `RenderSettings.sun` is null, makes a directional light. The comment says it matches `main.tscn` of the Godot demo, and that the user should export the scene or build the same in Worlds of the panel so the room checks walls.

### `Samples~/CubeParty/cubes.luau` — the server code of the room (written by Kumi)

The first line says it is generated: change the graph, not this file, because it is written again on every save. It runs inside the room on the server. Two globals: `players` and `gems` (tables).

#### `ansekai.start(function(ctx) ... end)`
Runs once when the room starts. Makes empty `players`, `gems`, then for 1..6 puts a gem at `vector.create(random(-17,17), 0.6, random(-17,17))` and writes it to the room state at key `"gems/<n>"` with `ansekai.room.state.set`.

#### `ansekai.on("join", function(ctx, player) ...)`
New player: random hue 0..359, `players[player] = {hue, score = 0, name = "Cube"}`.

#### `ansekai.on("leave", ...)`
Removes the player from the table and deletes state key `"players/<id>"` (this is what the client sees in `removed`).

#### `ansekai.on("message", function(ctx, player, message) ...)`
If the player exists, the message has `kind == "hello"` and `name` is 16 characters or less, store the name. (Longer names are ignored. The C# sample sends `"Unity " + 4 chars` = 10 characters.)

#### `ansekai.tick(function(ctx, seconds) ...)`
Runs every tick (the template should be set to 16 per second). For every player: read `ansekai.room.sync.position(id)` (the server-checked position of the cube; may be nil, then skipped). For every gem: if `abs(dx) < 1.1` and `abs(dz) < 1.1` and `y < 1.6`, then: score +1, move the gem to a new random place and write state, `ansekai.room.broadcast({kind="pick", by, gem, at})`, and `ansekai.data.increment(player, "gems", 1)` (a per-player saved counter). Then write `players/<id>` state `{hue, score, name}` every tick. Edge: with two cubes touching one gem in the same tick, the first player in the `pairs` order wins, because the gem moves at once.

### `Tests~/Core.Tests/NativeLibrary.cs` — how the tests find libansekai

#### `static class TestLibrary`
- `path`: the value of `ANSEKAI_LIB`.
- `available`: true when `path` is set and the file exists. Every native test starts with `Skip.IfNot(TestLibrary.available, ...)`.
- `resolve()` with `[ModuleInitializer]` (runs once when the test assembly loads): calls `NativeLibrary.SetDllImportResolver` for the assembly of `SdkInfo`; when asked for the library named `"ansekai"` and it is available, loads that exact path, else returns `IntPtr.Zero` (the default lookup, which will then fail only when a test really uses it).
Used by: all native tests, and `TimelineTests` (its own `DllImport`s).

### `Tests~/Core.Tests/SdkInfoTests.cs` — one tiny test

#### `class SdkInfoTests` / `names_itself_unity()`
`[Fact]` (a test that always runs). Asserts `SdkInfo.kName == "unity"`. The name is sent to the server so it knows which SDK called (WebGL builds name themselves `unity-webgl`, see `WebGLTests`).

### `Tests~/Core.Tests/JsonTests.cs` — the small JSON library of the SDK

The SDK has its own `JsonValue` (no outside JSON library, because Unity packages should have none). These tests need no server and no native library.

#### `reads_every_kind_of_value`
Parses an object with number, negative decimal, string, bool, null, array, nested object and `1e3`. Checks `as_long`, `as_number`, `as_string`, `as_bool`, `is_null`, `count`, indexing by name and by number, and `1e3 == 1000`.

#### `a_missing_path_is_null_and_never_throws`
`json["x"]["y"][3]` on a missing path is a null value, no exception. `as_string("none")` on a number gives the fallback. `has("x")` false, `has("a")` true.

#### `reads_escapes_and_unicode`
`\n`, `\"`, `\\`, `çğ`, a surrogate pair (`😀` becomes one emoji) and `\/` all decode right.

#### `writes_what_it_reads`
`parse(text).to_json()` returns the same text for a mixed document (so the writer keeps key order and escapes).

#### `escapes_what_a_game_puts_in_a_call`
Builds an object with `make_object().set(...)` chain: a quote in an email, a backslash and a control character `\u0001` in a password, an int and a bool. The output escapes them, and parsing it back gives the original email. Why: this is how the SDK builds call parameters, and a wrong escape would be a bug or an injection.

#### `a_field_set_twice_is_replaced`
`set("a",1).set("a",2)` writes `{"a":2}`, one field.

#### `refuses_text_that_isnt_json` (Theory, 10 cases)
Empty, `{`, `{"a":}`, `{"a" 1}`, `[1,2`, `"open`, `tru`, `1 2` (two values), `"\x"` (bad escape), `"\u12"` (short unicode). `parse` throws `FormatException`; `try_parse` returns null.

#### `refuses_text_that_nests_too_deep`
260 levels of arrays or objects are read, 1000 and two million are refused; a thousand arrays next to each other are no depth.

#### `a_number_json_has_no_text_for_is_written_as_null`
`NaN` and infinity are written as `null`.

#### `wrong_kinds_give_the_fallback`
`as_long(7)` on a string gives 7; a path through a string gives null; `JsonValue.of(1).set("a",1)` throws `InvalidOperationException` (you cannot set a field on a number).

#### `reads_the_player_of_an_answer`
`Player.from_json` reads `id`, `email` (null for a guest) and `guest`. `null` and `{}` give a null `Player`.

### `Tests~/Core.Tests/TimelineTests.cs` — the smooth-motion buffer

`Timeline` stores snapshots (a time and N numbers each) and gives a blended value between the two around a time. Rooms use it so other players' objects move smoothly between server snapshots. The C# `Timeline` must give the same answers as the one in the native SDK.

#### `near(expected, actual)` (helper)
Asserts the difference is below 1e-9.

#### `blends_between_the_two_snapshots_around_a_time`
`new Timeline(3)`; sampling an empty line returns false. Pushes time 101 then 100 (out of order, it must sort). Sampling 100.25 returns true with 2.5 and 1.0 (a quarter of the way). Before the first snapshot the first one is returned; after the last the last one.

#### `an_angle_turns_the_short_way_around`
The third number goes 3 to -3. With the angle mask `1u << 2` (bit for index 2), the middle at 100.5 is about +-pi (the short way across pi). Without the mask it is a plain blend: 0.

#### `old_snapshots_go_and_the_two_newest_stay`
`new Timeline(1, 1.0)` keeps 1 second. After pushing 100, 101, 103, sampling at 100 gives 2 (the 100 snapshot was dropped, the two newest stay). `clear()` empties it; sample returns false.

#### `a_time_that_is_no_number_has_no_place_in_the_line`
A snapshot at `NaN` or infinity is dropped, sampling at `NaN` gives the last one.

#### `refuses_the_wrong_number_of_numbers`
`push` with the wrong count and `sample` with a wrong-size output throw `ArgumentException`; `new Timeline(0)` throws `ArgumentOutOfRangeException`.

#### Native imports
`ansekai_timeline_create(count, kept_seconds)`, `ansekai_timeline_destroy`, `ansekai_timeline_push(timeline, time, values)`, `ansekai_timeline_sample(timeline, time, angles, output)` declared with `[DllImport("ansekai")]`. They call the C functions in `libansekai`.

#### `gives_what_the_native_timeline_gives`
`[SkippableFact]`, needs the library. A random run (seed 7) of 200 steps: pushes the same random snapshot to the managed and the native timeline, samples both at a random time (sometimes outside the history) with random angle masks 0..15, and compares the success flag and every number within 1e-9. The native one is destroyed in a `finally`. Why: proves the two implementations agree.

### `Tests~/Core.Tests/ClientTests.cs` — the client and its call machinery

Needs only the native library (most tests aim at a dead address).

Helpers: `dead_server()` returns options for `http://127.0.0.1:1` (nothing listens on port 1) with `timeout_ms = 3000`. `wait(client, done)` polls every 5 ms up to 15 seconds.

#### `reports_the_version_of_the_native_sdk`
`client.version` matches `^\d+\.\d+\.\d+`.

#### `a_client_needs_a_url_and_a_key`
Missing key or missing URL throws `ArgumentException` from the constructor.

#### `a_call_to_nobody_ends_with_a_network_error_in_poll`
`client.call("data.get", "{\"key\":\"x\"}", callback)` returns a nonzero request id and the result is still null (nothing runs until poll). After polling: `ok` false, `error == "network_error"`, `request` equals the id, `status == 0` (no HTTP answer).

#### `callbacks_run_on_the_thread_that_polls`
The managed thread id inside the callback equals the id of the test thread. This is the rule that lets game code touch the scene in callbacks.

#### `a_call_that_cannot_start_ends_in_the_next_poll`
Parameters `"[1]"` are not an object. `call` returns 0 (no request), result still null, then `poll()` returns 1 and the result error is `"cannot_start"`. So even a failed start answers through the callback, never an exception.

#### `a_cancelled_call_ends_with_aborted`
Aims at `10.255.255.1` (does not answer). `client.cancel(request)`; the result error is `"aborted"` (at the latest when the attempt ends, at its timeout of 2000 ms).

#### `a_callback_that_throws_never_reaches_native_code`
Sets `AnsekaiLog.on_error`, makes a callback throw `InvalidOperationException("boom")` and a second call that sets a flag. The second callback still runs and the log contains "boom". Why: an exception through a native frame would crash the game. The old handler is put back in `finally`.

#### `a_real_server_answers_through_the_same_road`
Needs `ANSEKAI_URL`/`ANSEKAI_KEY`. A `data.get` without sign-in returns error `"not_signed_in"` with status 401, and `client.protocol("data")` is not null (the protocol description of a module).

#### `a_game_that_turned_unity_off_refuses_the_client`
Uses `ANSEKAI_KEY_OFF`. The error is `"sdk_off"`, status 403.

#### `a_disposed_client_drops_what_waits`
Starts a call to a silent address, `Dispose()`, then `poll()` returns 0 and the callback never ran.

#### `a_callback_may_close_its_client`
Five answers wait, the callback of the first one disposes the client: no other runs. The same for three calls that never started.

#### `a_disposed_client_cancels_the_tasks_that_wait`
A `call_async` Task is canceled (`IsCanceled`) by `Dispose`, and a `call_async` started after the close is canceled at once.

#### `a_new_run_closes_the_clients_the_last_one_left_open` (class `CloseAllTests`)
It lives in its own class in the collection `"Every client"` (`EveryClientCollection`, `DisableParallelization = true`), so xUnit runs it alone after the other classes. `close_all()` closes every client of the process, not only the one of this test: while it ran beside the other classes it closed their clients too, their waiting calls were dropped without a callback and they timed out (a room test about 1 run in 8). `NativeBackend.close_all()` cancels the waiting Task and stops its polling; a later `Dispose()` of the same client is fine. This imitates the Unity component when Play starts without a domain reload (static state survives there).

### `Tests~/Core.Tests/AsyncTests.cs` — the `Task` twins of every call

Each callback call has an `_async` twin returning `Task<...>`. The tests prove they work and complete only inside `poll()`.

#### Helpers
`connect()` builds an `AnsekaiClient` with `insecure_tls = true` (the test server has its own certificate) or skips. `pump<T>(client, task, seconds = 20)` polls until the Task is complete (with a time limit) and returns its result.

#### `a_call_completes_in_poll_and_not_before`
`auth.guest_async()` is not complete right after the call; after `pump` it is `ok`, `is_guest`, and the id equals `client.auth.player.id`.

#### `modules_have_their_twins`
Signed in as guest, runs `data.set_async`, `get_async`, `increment_async` (3 then +5 is 8), a not-found read, `delete_async`; `cache.set_async` with `CacheOptions{ttl=30}` and `set_if_absent_async` giving `ErrorCodes.kKeyExists`; `plugins.call_async("unity_sum", {a:2,b:3})` giving total 5; `storage.upload_async` of 4 bytes with a zero in them, `download_async`, `delete_async`; and the raw `call_async("data.get", ...)` giving `kKeyNotFound`.

#### `a_failed_call_is_a_result_and_not_an_exception`
Without sign-in `data.get_async` gives a result with `kNotSignedIn` (the Task does not fail). A call with bad params gives `kCannotStart` in the next poll.

#### `a_token_stops_a_call_that_runs_and_refuses_one_that_is_over`
`rooms.match_async("unity_pair", cancel: token)` waits in line for a two-player room; after 300 ms the token is canceled and the result error is `kAborted`. A token already canceled makes `data.get_async` throw `OperationCanceledException` at once.

#### `a_room_is_joined_after_an_await`
Match into `unity_duel`, join with a callback that completes a `TaskCompletionSource` on `Joined`, then `room.send_async({hit:10})` is ok, then `room.leave()`.

### `Tests~/Core.Tests/AuthTests.cs` — sign-in flows

Needs a game with email and password and guests turned on. Helpers: `connect(storage_path)`, `finish(client, start)` (start a call given a callback, poll until it answers, assert the request id is nonzero, 20 s limit), `email()` (a random `unity.<12 hex>@example.com`).

#### `registers_signs_out_and_logs_in_again`
Register, `me`, `logout`, a wrong-password `login` fails and leaves `auth.player` null, then a right `login` returns the same player id. The `on_session` event gave `SignedIn, SignedOut, SignedIn` in that order, with the first carrying the player and the second a null player. Registering does not leave a guest.

#### `a_taken_email_is_told_by_its_code`
Registering the same email twice gives `ErrorCodes.kEmailTaken` and no player.

#### `a_guest_upgrades_and_stays_the_same_player`
`guest` makes a guest with a null email; `upgrade(email, password)` keeps the same id, sets the email, clears `is_guest`. The events were `SignedIn, Upgraded`.

#### `the_session_comes_back_on_the_next_run`
Uses a temp JSON file as `storage_path`. A second client on the same file has `auth.player.id` right after creation (before any call), and `me` confirms it. The file is deleted in `finally`.

#### `a_call_with_nobody_signed_in_is_told_so`
`auth.me` with no session is answered by the SDK itself (no server call): `ok` true and `player` null.

### `Tests~/Core.Tests/CodeTests.cs`: codes by mail

Every test runs twice, on the native road and on the WebGL road, against a `FakeServer`; `Road` holds the client and what is behind it. A road whose SDK is from before the codes by mail says `unknown_method` and `needs_codes` skips the test there, so a skip with that reason means an old library in `ANSEKAI_LIB` or an old `@ansekai/web` in `WebGL~/node_modules`.

#### `a_forgotten_password_is_set_anew_without_a_session`
`forgot_password_async` gives the ticket, `reset_password_async` ends ok, nobody is signed in after it, and the server got every field by its name.

#### `a_proven_and_a_changed_email_change_the_player_and_keep_the_session`
Login, `verify_email_async` and `confirm_email_async` make `player.verified` true, `change_email_async` with `current_code` and `confirm_email_async` with both codes move the email. The events are `SignedIn, Upgraded, Upgraded` with the player as it is then.

#### `what_goes_wrong_with_a_code_comes_by_its_name`
`mail_off`, `wrong_code` and `code_expired`, and the player stays as it was.

#### `a_code_for_nobody_is_refused_and_ends_no_session`
`verify_email_async`, `change_email_async` and `confirm_email_async` with nobody signed in end with `not_signed_in`, and `on_session` says nothing.

#### `a_sign_in_over_an_old_session_is_a_sign_in_on_both_roads`
The same player signs in twice without a sign out, like after a new password by mail: the events are `SignedIn, SignedIn` and `verified` is the one of the second answer. Runs with older SDKs too.

#### `a_client_that_closes_while_a_code_is_confirmed_hears_no_more_of_it`
The answer of `confirm_email_async` comes while the client is disposed: the `Task` is cancelled and no event follows.

### `Tests~/Core.Tests/SessionTests.cs` — where a session stays

`SessionFile` in a temp folder: another server or game has another file and the name never changes, the `ansekai.json` of an earlier version is taken by the first client only, `forget` leaves nothing. Two tests sign a guest in against a `FakeServer`: `a_native_client_writes_no_session_in_memory_only` (needs the library) and `a_webgl_build_keeps_the_session_in_the_page_unless_it_is_memory_only` (needs node).

### `Tests~/Core.Tests/FakeServer.cs` — a server of a test

`FakeServer(answer)` listens on a free port of 127.0.0.1 with `HttpListener`. `answer(path)` gives the JSON of a path, one that starts with `{"error"` is a 400 and null a 404; `asked` has the paths in order and `sent` the last body of each.

### `Tests~/Core.Tests/ModuleTests.cs` — Content, Data, Cache, Plugins, Realtime

Helpers: `signed_in()` (guest client), `until`, `finish<T>`, `unique(name)` (name plus 10 random hex, so runs never collide).

#### `content_gives_texts_and_config`
`content.load("tr_TR", done)` returns a language `"tr"` (a device language is mapped to the closest published one). Texts: `text("menu.play") == "Oyna"`; a template with a parameter (`shop.buy` with `price=50` gives "50 altına al"); fallback text; a missing key returns the key itself. Config: `get_int`, `get_double`, `get_bool`, and a wrong-kind read gives the fallback. A second load gets the same version (from the device cache after the server said nothing changed).

#### `data_keeps_values_and_checks_versions`
Missing key is `not_found`; `set` returns version 1; read back equals (UTF-8 kept); `set` with `version: 7` is refused, with `version: 1` it goes through as version 2, with `version: 0` it is refused (key exists now). `increment` gives 1 then 6; `list` contains the keys; `delete` twice, the second is `not_found`; `get` after delete is `not_found`.

#### `cache_keeps_values_for_a_while`
`set` with `tier = "memory"`, `ttl = 60` returns tier `"memory"` and a non-null `expires_at`; `get` works; `set_if_absent` works once and then gives `kKeyExists`; `increment` 3 then 4; `delete` twice and `not_found`.

#### `a_plugin_runs_on_the_server_and_answers`
`plugins.call("unity_sum", {a:2,b:3})` gives `total` 5. Calling `unity_nothing` is not ok.

#### `realtime_values_are_shared_and_heard`
`realtime.subscribe(root, callback)` returns a nonzero id. `set` returns the path and version 1; `get` reads 10; the subscriber hears it. `set` with `version: 1` works, again with `version: 1` is refused (it is version 2 now). `list` shows one entry. `delete` is heard as a change with `deleted` true, a null value and the same subscription id. After `unsubscribe`, a new `set` is ok but 40 polls of 10 ms bring nothing (the heard count stays the same).

### `Tests~/Core.Tests/RoomTests.cs` — rooms over every connection

Needs templates in the test game: `unity_duel` (a two-or-more room whose code sets `hp` 100 and `at` (1,2,3) in the player state, lowers `hp` by `hit`, echoes `at`, and closes with result `over` when told `done`), `unity_pair` (needs two players), and variants `unity_duel_tcp`, `_udp`, `_kem`, `_wt`.

#### Helpers
`signed_in()`, `until(client, cond, seconds = 20)`, `finish<T>`. `enter(client, info, binary)` joins and waits for `Joined` (asserts it is the first event). `my_state(room)` returns the player entry under `players/<id>` in `room.state`, or `JsonValue.kNull`. `signed_in_over_tls()` uses `ANSEKAI_TLS_URL` and loads the PEM from `ANSEKAI_TLS_CA` into `AnsekaiOptions.ca_pem` (TCP and UDP take their keys over TLS, so does WebTransport).

#### `a_match_opens_a_room_and_the_player_joins_it_in_binary`
`rooms.on_assigned` listener hears the room that matching sent the player to. `rooms.match("unity_duel")` returns info with template, `max_players >= 1`, `tick_rate` 16, `connection.mode == "websocket"`. Joins in binary, `room.id` and `room.protocol == "websocket"`. The state gets `hp == 100` and an `at` vector (1,2,3). `room.send({hit:10, at:vec})` is ok and then `hp == 90`; a `Message` event has `echo` with the vector (it goes through JSON on the server and comes back as x, y, z). `room.input(...)` returns true. `room.ping` gets a value, `room.time` is near the UTC clock (within 30 s), `render_time(0.1) < time`. Then `send({done:true})` makes the code close the room: a `Closed` event with `result.over` true.

#### `signed_in_over_tls` / `a_room_works_over_every_connection` (Theory)
Five cases: template/protocol `unity_duel_tcp`/tcp, `unity_duel_udp`/udp, `unity_duel_kem`/udp, `unity_duel_wt`/webtransport, `unity_duel`/websocket. For each: match, check `connection.mode`, join binary, `room.protocol` equal, then the same state/send/echo checks with a 30 s limit, then leave. (unclear: what "kem" adds on top of udp; the name suggests the post-quantum key exchange, but the test only checks the mode is `"udp"`.)

#### `the_json_format_carries_vectors_too`
`join(..., binary: false)` still gets the `hp` and the `at` vector. After `leave()`, `room.protocol` is null.

#### `a_player_opens_a_room_and_finds_it`
`rooms.regions` returns a non-null list and a non-null default (a one-server game has one region; the name may be empty). `rooms.create("unity_duel")` ok; `rooms.list(template: ...)` contains it; `rooms.current` returns that same room.

#### `a_room_that_is_not_there_fails_to_join`
Joining the all-zero id returns a Room object but a `Failed` event with a non-empty error comes. `rooms.join("", null)` returns null (no call made).

#### `a_wait_in_line_ends_when_the_player_cancels_it`
`rooms.match("unity_pair")` waits; after 300 ms `rooms.cancel_match()` ends it with `kAborted`.

### `Tests~/Core.Tests/StorageTests.cs` — files

`signed_in(threads = 3)` sets `AnsekaiOptions.threads` (how many transfers run at once). `until` has a 60 s limit. `bytes(count)` makes data `index * 7 % 256` (zeros and every value, which text could not carry).

#### `bytes_go_up_and_come_back_whole`
`storage.upload(data, UploadOptions{name, content_type, folder}, done)`: name, size 5000, folder and `access == "private"`. `download(id)` equals the data; `download(id, offset: 100, length: 50)` is the part. `replace(id, bytes, null, done)` keeps the id, new size. `info`, `list(folder: "saves")`, `update(id, name:, folder:)` renames and moves. `url(id, expires_in: 120)` returns a link containing `/api/storage/file`. `delete`; then `info` is `not_found` and `download` fails.

#### `files_of_the_disk_go_up_and_down_a_piece_at_a_time`
A 3,000,000 byte file in a temp folder. `upload_file(path, null, done)` keeps the file's own name. `download_file(id, target, done)` returns `DownloadedFile` with the path and size, the bytes equal, and no `.part` file stays. The folder is deleted in `finally`.

#### `a_transfer_shows_its_progress_and_a_waiting_one_can_be_cancelled`
One thread, two 40 MB uploads. The second waits in line; `storage.cancel(second_request)` ends it with `kAborted`. The first goes on: `storage.progress(request)` has `running`, `done`, `total`; while running, `done` never goes backward; it is seen running at least once; after the end `running` is false (the numbers are zero once ended).

#### `a_download_that_was_stopped_goes_on_where_it_stopped`
Uploads 40 MB, starts `download_file`, waits until more than 1,000,000 bytes arrived, cancels. Result `kAborted`; the target does not exist (it appears only when every byte is there), `target.part` exists and `target.part.etag` (the version tag of the file it belongs to). The `.part` length is strictly between 0 and the full size. A second `download_file` to the same path continues: the first counted progress is at least the kept bytes, the final file equals the data and both temp files are gone.

#### `a_file_that_is_not_there_is_not_found`
`info` of a zero id is `not_found`; `delete` of it is not ok.

### `Tests~/Core.Tests/SyncTests.cs` — synced objects and the anti-cheat

Uses a room template whose world has a floor and a wall (`ANSEKAI_SYNC_TEMPLATE`). Two players, alice and bob. `guest()` builds a client and signs in as guest. `until(clients[], cond, seconds)` polls all clients.

#### `a_hero_walks_to_a_wall_is_drawn_by_the_other_player_and_comes_back_from_the_wall`
Alice creates a room, both join. Alice `sync_spawn`s a Hero (`SyncOptions{prefab, data, center = (0,0.9,0), max_speed = 6}`); the reply carries the object number (nonzero). Bob hears `SyncSpawned` with the same number, `prefab "Hero"` and `data.name "Alice"`; Alice does not hear her own spawn. A local `walk(to, speed, ms)` sends a `sync_move` every 33 ms (like frames), even standing still, and stops early on a correction. Walk to x = 4 (under the wall at 4.5): no correction; bob `sync_sample`s x within 3.95..4.05 (from `render_time(0)`). Then walk to 7 at 6 m/s (slow enough but the path crosses the wall): a `SyncCorrected` comes and its pose `x < 4.5`. `sync_despawn` is ok and bob hears `SyncDespawned`; after that `sync_move` returns false and `sync_sample` returns false.

#### `a_touch_gives_the_player_the_ball_of_the_world_and_the_server_takes_it_back`
Template from `ANSEKAI_SYNC_OBJECTS_TEMPLATE`. The ball comes as `SyncSpawned` with `key "ball"` and `authority "server"`; `sync_move` of it returns false (nobody moves a server object). Alice spawns a hero at x -3 and walks toward the ball; the first `SyncAuthority` event has the ball's number and `owner` equal to her player id, and now `sync_move(ball, ...)` is true. She walks away; the second `SyncAuthority` event has a null owner (the server took it back about a second after the last touch) and `sync_move` of the ball is false again.

#### `a_room_in_json_has_no_synced_objects`
Joined with `binary: false`, `sync_spawn(new SyncOptions())` is not ok. (Synced objects need the binary format.)

### `Tests~/Core.Tests/WebGLTests.cs` — the same SDK over the WebGL bridge

A WebGL build cannot use a native library. The Core therefore has a second backend, `WebGLBackend`, which talks through a `HostBridge` (in `WebHost.cs`, part 2) to the Web SDK running in `node`. These tests repeat the native ones for that road.

#### `class WebClient : IDisposable` (nested)
Starts `HostBridge.start(storage_file)` and builds `new AnsekaiClient(new WebGLBackend(bridge, options))` with `timeout_ms = 5000`. `Dispose` disposes the client first, then the bridge (the node process).

#### Helpers
`connect(storage_file)` skips unless `HostBridge.available` (node and `WebGL~/node_modules`) and URL and key exist. `signed_in()` also signs in as guest (converting the `AuthResult` into a `Reply<Player>`). `until`, `finish<T>`, `sign` (like `finish` for `AuthResult`), `unique`.

#### `synced_objects_work_over_the_bridge`
Same as the native sync test, shorter: walk to the wall, bob samples x near 4, then pushing through gives a correction with `x < 4.5`.

#### `accounts_and_guests_sign_in_and_tell_every_change`
`client.version == "test"` (the host reports it). Guest, upgrade, logout, wrong login fails, right login keeps the id, register of the same email is `kEmailTaken`. Session reasons: `SignedIn, Upgraded, SignedOut, SignedIn`.

#### `the_session_stays_for_the_next_run`
Same as the native test with a file; difference: the player of a saved session is read when the first call needs it, so the test calls `me` first.

#### `failures_come_with_the_same_codes_as_the_native_road`
No sign-in gives `kNotSignedIn`; params `"[1]"` give 0 and `kCannotStart` after `poll()` returns 1. `storage.upload_file` and `download_file` return `"unsupported_on_webgl"` (a browser has no disk); `storage.progress(1).running` is false. A dead address gives `kNetworkError`.

#### `data_cache_plugins_and_realtime_work_over_the_bridge`
Data set/get/version conflict/not found; cache set/get/`kKeyExists`; plugin `unity_sum`; realtime subscribe, set (heard), delete (heard as deleted, last heard has the subscription id), unsubscribe (nothing more after 40 polls).

#### `files_go_up_and_down_as_bytes_and_a_wait_can_be_cancelled`
Upload 5000 bytes, download whole and part, replace, list, delete, info not found, then a `match("unity_pair")` canceled with `cancel_match` gives `kAborted`.

#### `the_task_twins_work_over_the_bridge_too`
`guest_async`, `data.set_async`/`get_async`, and `WaitingInLine` ends with `kAborted`. A local `pump<T>` polls the Task.

#### `WaitingInLine(client)` (static helper)
Starts `match_async("unity_pair", cancel: token)`, sleeps 300 ms, cancels the token, returns the Task.

#### `a_download_counts_its_pieces_and_can_be_stopped_between_them`
Uploads about 12 MB. During `download`, progress never goes back, `total` equals the size, and a partial value is seen (so the bar moves in pieces of a megabyte); after the end it is not running. A range download (`offset: 5_000_000, length: 2_500_000`) is exact. A `cancel` right after start ends with `kAborted`.

#### `a_room_works_in_binary_and_in_json` (Theory true/false)
Match `unity_duel`, join, `room.protocol == "websocket"`, state `hp` 100 and the vector, send and echo, `input`, `ping`, `render_time`, close with `done`; joining a missing room fails.

#### `the_switch_of_unity_webgl_decides_whether_a_webgl_build_gets_in` (Theory, 3 cases)
A WebGL build names itself `unity-webgl` in every HTTP call, and a game owner has a separate switch for that. `ANSEKAI_KEY_OFF` (Unity and WebGL off) gives `kSdkOff`; `ANSEKAI_KEY_NONE` (every SDK off) gives `kSdkOff`; `ANSEKAI_KEY_ONLY_WEBGL` (rest of Unity off, WebGL on) lets the call through, so `kNotSignedIn`.

#### `PageBridge`, `a_callback_may_close_its_client_in_a_browser_too`
An `IWebBridge` of the test that writes down what it was asked and gives the events of one poll. The first of three events disposes the client: the other answer and the session change behind it are dropped, and the next client uses no number of the last one. Needs neither node nor a server.

#### `the_codes_by_mail_go_out_by_their_names_and_come_back_in_their_types`
The five calls against `PageBridge`: the method and the parameters the bridge gets, without the ones the game left out, and the ticket, the `EmailChange` or the player the game gets back.

## Settings, constants and limits

| Name | Value | Meaning |
|---|---|---|
| `CubeParty.kSpeed` | 6 | cube speed, m/s |
| `CubeParty.kArena` | 19.4 | clamp of cube position on x and z |
| `CubeParty.kBallRadius` | 0.6 | ball radius, m |
| `CubeParty.kCube` | `res://cube.tscn` | prefab name shared with the Godot demo |
| cube `max_speed` | 11 | speed a room on a server up to Ansekai 1.18 allows the cube |
| cube template | `cubes`, tick 16 | room template and rate of the sample |
| gems | 6, spawn in -17..17 | made in `ansekai.start` |
| pick distance | 1.1 on x and z, y < 1.6 | when a cube takes a gem |
| name limit | 16 chars | longest name the room code accepts |
| ball hold | about 1 s after the last touch | then the server takes it back (from `SyncTests`) |
| `TestLibrary.path` | env `ANSEKAI_LIB` | native library |
| time limits | 15 s (`ClientTests`), 20 s (most), 30 s (TLS), 60 s (`StorageTests`) | tests fail, not hang |
| `dead_server` | `http://127.0.0.1:1`, 3000 ms | a target that refuses |
| silent target | `http://10.255.255.1` | an address that never answers |
| error codes seen | `kAborted`, `kCannotStart`, `kKeyExists`, `kKeyNotFound`, `kNotSignedIn`, `kEmailTaken`, `kNetworkError`, `kSdkOff`, `"unsupported_on_webgl"` | strings from `ErrorCodes` |

## Things that bite

- Nothing completes without `poll()`. Forget it and a callback or Task never finishes. All callbacks run on the polling thread.
- A call that cannot start returns request id 0 and still answers in the next poll with `cannot_start`; do not treat 0 as "no answer coming".
- Results are values, not exceptions: a failed call gives `ok == false` and an `error` string. Only a canceled token on a Task start throws `OperationCanceledException`, and `Dispose` cancels waiting Tasks.
- In `CubeParty`, `mine_object_` stays 0 until the room answers `sync_spawn`; the cube does not move before that.
- Server positions are feet and the Z axis is flipped: always convert with `to_server_axes()` and `from_server_axes()`, and add 0.5 m for the cube center.
- Synced objects need the binary format. In JSON rooms `sync_spawn` fails.
- The server ball is moved only by whoever holds authority; others only sample it.
- `cubes.luau` is generated: edit the Kumi graph (`cubes.kumi.json`) or the next save overwrites it.
- Two cubes on one gem in one tick: the first one in table order wins.
- Tests share one server and game; always use `unique(...)` names and clean up created files and folders in `finally`.
- Tests are skipped when the environment is missing; a green run with everything skipped proves nothing. Check the skip count.
- WebGL cannot read or write disk: `upload_file` and `download_file` return `unsupported_on_webgl`.
- `StorageTests` uses 40 MB uploads and time limits; on a slow network they may time out.
- `ClientTests` aims at `10.255.255.1` for a call that never answers; a network that rejects it at once (instead of timing out) changes the error.

## How to change it

1. **Add a test for a new native call.** Pick the class of its module (for example `ModuleTests` for data-like things), copy a `[SkippableFact]` there, start with `using var client = signed_in();`, call it through `finish<T>(client, done => client.<module>.<call>(..., done))`, assert `ok` or the exact `ErrorCodes` string. Use `unique("name")` for keys.
2. **Add the same test for the WebGL road.** Add a `[SkippableFact]` in `WebGLTests`, start with `using var web = signed_in(); var client = web.client;` and reuse the same asserts. If the call needs a disk, assert `"unsupported_on_webgl"` instead.
3. **Add a test for a Task twin.** In `AsyncTests`, call `client.<module>.<call>_async(...)` and wrap it with `pump(client, task)`.
4. **Add a new test environment variable.** Read it with `Environment.GetEnvironmentVariable` in the test, put it in `Skip.IfNot(...)` with a clear message, and add it to the table above and to the script that starts the test server (outside this part).
5. **Change the Cube Party sample.** Edit the Kumi graph (`cubes.kumi.json`) for server behavior and regenerate `cubes.luau`; edit `CubeParty.cs` for the client. Keep `kCube` equal to the Godot prefab name, keep the arena size equal to the world in the panel, and keep the file compiling in `Tests~/Sample.Check` (it uses the Unity stubs; a new Unity API needs a stub there, see part 2).
