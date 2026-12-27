// The offline manual of the Asset Store package, tools~/make-asset-store.py makes the PDF from it
#let version = sys.inputs.at("version", default: "dev")
#let brand = rgb("#5b4bff")

#set document(title: "Ansekai for Unity", author: "Ansekai")
#set page(paper: "a4", margin: (x: 2.2cm, y: 2.4cm), numbering: "1", number-align: center)
#set text(font: ("Libertinus Serif", "New Computer Modern"), size: 10.5pt, lang: "en")
#set par(justify: true, leading: 0.65em)
#set heading(numbering: "1.1")
#show heading.where(level: 1): it => {
  pagebreak(weak: true)
  set text(fill: brand, size: 18pt)
  block(below: 1em, it)
}
#show heading.where(level: 2): set text(size: 13pt)
#show raw.where(block: true): it => block(fill: luma(245), inset: 9pt, radius: 4pt, width: 100%, text(size: 8.8pt, it))
#show raw.where(block: false): it => box(fill: luma(240), outset: (x: 1.5pt, y: 3pt), radius: 2pt, it)
#show link: set text(fill: brand)

#let api(rows) = table(
  columns: (auto, 1fr),
  stroke: 0.5pt + luma(200),
  inset: 6pt,
  table.header([*Member*], [*What it does*]),
  ..rows.flatten(),
)

// Title page
#align(center + horizon)[
  #text(size: 30pt, weight: "bold", fill: brand)[Ansekai for Unity]
  #v(0.6em)
  #text(size: 14pt)[Manual and script reference]
  #v(0.4em)
  #text(size: 11pt, fill: luma(90))[Version #version · Unity 2021.3 or newer]
  #v(2em)
  #text(size: 10pt, fill: luma(90))[https://ansekai.dev]
]

#pagebreak()
#outline(title: "Contents", indent: auto, depth: 2)

= Introduction

Ansekai is a backend for online games. This package is its Unity SDK: your game connects to the Ansekai service with a game key, and the features you turn on in the Ansekai dashboard can be used from C\#.

The package provides:

- Player accounts with email and password, guest sign-in, and upgrading a guest to an account.
- Player Data (cloud saves), a Realtime Database with live subscriptions, a cache, and server-side plugins.
- File storage with progress, cancellation and resumable downloads.
- Multiplayer rooms with matchmaking, room state, and a timeline for smooth movement of other players.

The SDK contains a native library for each platform, so a game talks to the server over the fastest connection the platform supports: HTTP, WebSocket, WebTransport, TCP or UDP, encrypted with TLS 1.3. A WebGL build uses the Ansekai Web SDK inside the page instead. The C\# API is the same in both cases.

An Ansekai account is required. Create one at https://ansekai.dev.

= Requirements

- Unity 2021.3 or newer.
- An Ansekai account and a game created in the Ansekai dashboard.
- Supported platforms:

#table(
  columns: (auto, 1fr),
  stroke: 0.5pt + luma(200),
  inset: 6pt,
  table.header([*Platform*], [*Library*]),
  [Windows], [`ansekai.dll`, x86_64],
  [macOS], [`libansekai.dylib`, Intel and Apple silicon],
  [Linux], [`libansekai.so`, x86_64],
  [Android], [`libansekai.so`, arm64],
  [iOS], [`libansekai.a`, arm64, linked into the app],
  [WebGL], [`ansekai.jslib`, with the Web SDK inside],
)

The native libraries are already set up for their platforms. Android builds get the Internet Access permission automatically, and the Windows library does not need the Visual C++ redistributable.

= Setup

Follow these steps once per project.

== Create the game in the dashboard

+ Sign in at https://ansekai.dev and create a game.
+ Open the *SDK* page of the game. Turn on *Unity*, and also *Unity WebGL* if you build for WebGL.
+ Copy the *game key* from the same page.
+ Open *Auth* and turn on the sign-in methods you want, for example *Guest*.

== Add the component

+ In the first scene of your game, create an empty GameObject and name it `Ansekai`.
+ Add the *AnsekaiBehaviour* component to it.
+ Fill in *Url* with `https://ansekai.dev` and *Game Key* with the key you copied.
+ Leave *Keep Between Scenes* on, so the same client is used in every scene.

The component creates the client the first time you use it and runs its callbacks every frame on the main thread. Every callback, and the code after every `await`, can therefore use the scene safely.

== Make the first call

Create a script, add it to any GameObject, and drag the `Ansekai` object into its field:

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
            Debug.Log(guest.error);   // for example "method_disabled" or "network_error"
            return;
        }

        await client.data.set_async("level", JsonValue.of(3));
        var level = await client.data.get_async("level");

        Debug.Log(level.value.value.as_long());   // 3
    }
}
```

Press Play. The console prints `3`, and the guest appears on the *Auth > Users* page of the dashboard.

= Making calls

== Callbacks and tasks

Calls never block. Each call that takes a callback also has a twin that returns a `Task`, named with `_async`. Both end with the same result:

```csharp
client.data.set("hero", hero, saved => { /* runs in poll, on the main thread */ });
var saved = await client.data.set_async("hero", hero);
```

Do not block on a task with `Wait()` or `.Result` on the main thread: the task completes in `poll`, which runs on the main thread.

== Results and errors

A failed call returns a result instead of throwing an exception. Check `ok` first, then read `error` or `value`:

```csharp
var reply = await client.data.get_async("level");

if (reply.ok)
{
    Debug.Log(reply.value.value.as_long());
}
else if (reply.not_found)
{
    Debug.Log("nothing saved yet");
}
else
{
    Debug.Log(reply.error);
}
```

Common error codes are listed in `ErrorCodes`, for example `not_signed_in`, `network_error`, `connection_lost`, `timeout`, `rate_limited` and `aborted`. After `network_error` no server ran the call. After `connection_lost` and `timeout` a server may have run it, so read what is there before you repeat a write like `data.increment`.

== Cancelling

Pass a `CancellationToken` to stop a call while it runs. Its result then has the error `aborted`. A token that is already cancelled throws `OperationCanceledException`. When the client closes, for example because its AnsekaiBehaviour is destroyed with a scene, the tasks still waiting are cancelled as well.

== JSON values

Values are passed as `JsonValue`. Create them with `JsonValue.of(...)`, `JsonValue.make_object()` and `JsonValue.make_array()`, and read them with indexers and `as_string`, `as_number`, `as_long` and `as_bool`:

```csharp
var hero = JsonValue.make_object().set("name", JsonValue.of("Aki")).set("hp", JsonValue.of(100));
int hp = (int)hero["hp"].as_long();
```

= Features

== Accounts and guests

`client.auth` signs players in. The session is stored on the device, so a player stays signed in between runs. Turn off *Keep Session* on the AnsekaiBehaviour, or set `memory_only`, to keep it in memory only.

```csharp
var guest = await client.auth.guest_async();                          // play without an account
var upgraded = await client.auth.upgrade_async("aki@example.com", "a good password");
client.auth.on_session += change => Debug.Log(change.reason);          // every change of the session
```

A guest that is upgraded keeps its id and everything it saved.

A game with a mail account in the panel sends codes by mail: for a forgotten password, to prove an email and to change it. The call that asks gives a ticket, the ticket and the code of the player go back together.

```csharp
var asked = await client.auth.forgot_password_async("aki@example.com");
await client.auth.reset_password_async(asked.value, code, "a new password");

var proof = await client.auth.verify_email_async();                    // the signed-in player
await client.auth.confirm_email_async(proof.value, code);              // player.verified is true now
```

A wrong code is `wrong_code`, after five of them or when its time is over it is `code_expired`. `mail_off` says that the game has no mail account.

== Player Data

`client.data` keeps the saves of the signed-in player. A `version` makes a write fail with `version_conflict` if another device changed the value first.

```csharp
await client.data.set_async("level", JsonValue.of(4));
await client.data.increment_async("coins", 10);
```

== Realtime Database

`client.realtime` stores values under paths and tells you about every change under a path:

```csharp
ulong subscription = client.realtime.subscribe("lobby/chat", change => Debug.Log(change.value));
await client.realtime.set_async("lobby/chat/1", JsonValue.of("hello"));
client.realtime.unsubscribe(subscription);
```

== Cache

`client.cache` keeps short-lived values with a time to live, for example a daily reward flag. `set_if_absent` writes only when the key is free.

== Content

`client.content` reads the texts in every language and the remote config published on the Content page of the panel, so a game changes them without a new build. Load once at start, then read without waiting:

```csharp
await client.content.load_device_language_async();

title.text = client.content.text("menu.play");
price.text = client.content.text("shop.buy", new Dictionary<string, object> { ["price"] = 120 });
int gems = client.content.get_int("shop.gems", 100);
```

The device keeps the last version: a start with nothing new is one small request, a start offline gets the kept one. A player gets its own language, then its base like `pt` for `pt-PT`, then the default one of the game. No player has to be signed in.

== Plugins

`client.plugins.call("name", parameters)` runs a Luau function of your game on the server and returns its answer.

== Files

`client.storage` uploads and downloads files. `progress(request)` reports a running transfer and `cancel(request)` stops it. A download that stopped continues where it ended.

```csharp
var uploaded = await client.storage.upload_async(bytes, new UploadOptions { name = "avatar.png", access = "public" });
var link = await client.storage.url_async(uploaded.value.id);
```

== Rooms

Rooms run your own server code. Find or create a room with `client.rooms`, then join it:

```csharp
var match = await client.rooms.match_async("duel");
Room room = client.rooms.join(match.value.id, change =>
{
    if (change.type == RoomEventType.Message)
    {
        Debug.Log(change.data);
    }
});

room.input(JsonValue.make_object().set("x", JsonValue.of(1)));   // every frame, nothing to wait for
await room.send_async(JsonValue.of("ready"));                    // answered when the room takes it
```

`room.state` holds the state the room shares, and `room.time` and `room.ping` give the clock of the room and the round trip time.

== Timelines

A `Timeline` keeps snapshots of other players and samples them a little in the past, so they move smoothly:

```csharp
var line = new Timeline(3);
line.push(room.time, new double[] { x, y, z });          // when a state arrives

var at = new double[3];
if (line.sample(room.render_time(), at))
{
    transform.position = new Vector3((float)at[0], (float)at[1], (float)at[2]);
}
```

= WebGL

A browser cannot load a native library, so a WebGL build uses the Ansekai Web SDK inside the page. The calls are the same, with these differences:

- `upload_file` and `download_file` have no disk and end with `unsupported_on_webgl`. Upload and download bytes instead.
- Rooms use a WebSocket, or WebTransport where the browser supports it, never TCP or UDP.
- The session is stored in the `localStorage` of the page, or in memory with *Keep Session* off.
- Turn on *Unity WebGL* on the SDK page of the game, a WebGL build is refused while it is off.

= Sample: Cube Party

Cube Party is a small multiplayer game in `Samples/CubeParty`: every player is a cube in one arena, the room drops gems, and the first cube to reach one scores a point.

+ In the dashboard, turn on *Guest* in *Auth*.
+ In *Rooms*, create a template named `cubes`, paste the contents of `cubes.luau`, set the tick rate to 16, turn on *Players can open rooms* and *Close when it stays empty*, and publish it.
+ Open the `CubeParty` scene, select the `Cube Party` object and fill in *Url* and *Game Key*.
+ Press Play. Start a build next to the editor, or use Multiplayer Play Mode, to see a second player.

Move with WASD or the arrow keys. The script creates the camera, the light and the arena at runtime, and works with the built-in render pipeline, URP and HDRP.

= Script reference

All types are in the `ansekai` namespace.

== AnsekaiBehaviour

#api((
  ([`client`], [The client of this component, created on first use.]),
  ([Url, Game Key], [Inspector fields: the server and the key of the game.]),
  ([Keep Between Scenes], [Keeps the object alive when scenes change.]),
))

== AnsekaiClient

#api((
  ([`AnsekaiClient(options)`], [Creates a client from `AnsekaiOptions` (`url`, `game_key`, `storage_path`, `memory_only`, `timeout_ms`, `threads`).]),
  ([`auth`, `data`, `realtime`, `cache`, `plugins`, `storage`, `rooms`], [The modules.]),
  ([`poll()`], [Runs the callbacks of finished calls. AnsekaiBehaviour calls it every frame.]),
  ([`call(method, json, done)`], [Calls any module method by name, for example `"data.set"`.]),
  ([`cancel(request)`], [Stops a running call.]),
  ([`version`], [The version of the native SDK.]),
  ([`Dispose()`], [Closes the client.]),
))

== Auth

#api((
  ([`register(email, password, done)`], [Creates an account and signs it in.]),
  ([`login(email, password, done)`], [Signs in.]),
  ([`guest(done)`], [Creates a guest and signs it in.]),
  ([`upgrade(email, password, done)`], [Gives the signed-in guest an email and a password.]),
  ([`forgot_password(email, done, language)`], [Mails a code for a new password and gives a ticket.]),
  ([`reset_password(ticket, code, password, done)`], [Sets the new password. Every session of the player ends.]),
  ([`verify_email(done, language)`], [Mails a code to the signed-in player and gives a ticket.]),
  ([`change_email(email, password, done, language)`], [Asks to move the account to another email and gives an `EmailChange` (`ticket`, `current_code`).]),
  ([`confirm_email(ticket, code, done, current_code)`], [Finishes either of the two. With `current_code` of the change the code of the old address is needed too.]),
  ([`logout(done)`], [Signs out.]),
  ([`me(done)`], [Asks the server who is signed in.]),
  ([`player`], [The signed-in `Player` (`id`, `email`, `is_guest`, `verified`), or null.]),
  ([`on_session`], [Event raised on every change of the session, with a `SessionReason`.]),
))

== Data

#api((
  ([`get(key, done)`], [Reads a value.]),
  ([`set(key, value, done, version)`], [Writes a value, optionally only at a given version.]),
  ([`increment(key, by, done)`], [Adds to a number.]),
  ([`list(done)`], [Lists every key of the player.]),
  ([`delete(key, done, version)`], [Deletes a key.]),
))

== Realtime

#api((
  ([`get(path, done)`], [Reads a node.]),
  ([`set(path, value, done, version)`], [Writes a node.]),
  ([`list(path, done, after, limit)`], [Lists the children of a path page by page.]),
  ([`delete(path, done, version)`], [Deletes a node.]),
  ([`subscribe(path, listener)`], [Calls the listener for every change under the path and returns its id.]),
  ([`unsubscribe(id)`], [Stops a subscription.]),
))

== Cache

#api((
  ([`get(key, done, shared)`], [Reads a value.]),
  ([`set(key, value, done, options)`], [Writes a value with an optional time to live (`CacheOptions.ttl`).]),
  ([`set_if_absent(key, value, done, options)`], [Writes only if the key is not set.]),
  ([`increment(key, by, done, options)`], [Adds to a number.]),
  ([`delete(key, done)`], [Deletes a key.]),
))

== Content

#api((
  ([`load(language, done)`], [Gets the live version in a language, `null` for the default one. `false` with `no_content` while the game published nothing.]),
  ([`load_device_language(done)`], [The same in the language of the device.]),
  ([`text(key, parameters, fallback)`], [A text, `{name}` takes a parameter. A missing key gives the fallback or the key.]),
  ([`has(key)`], [Whether the version has the text.]),
  ([`get_bool`, `get_int`, `get_long`, `get_float`, `get_double`, `get_string`, `get_json`], [A value of remote config, the fallback when it is missing or of another type.]),
  ([`language`, `version`], [What was loaded.]),
))

== Plugins

#api((
  ([`call(name, parameters, done)`], [Runs a server-side plugin and returns its answer.]),
))

== Storage

#api((
  ([`upload(bytes, options, done)`], [Uploads bytes. `UploadOptions` sets `name`, `content_type`, `access` and `folder`.]),
  ([`upload_file(path, options, done)`], [Uploads a file from the disk.]),
  ([`replace(id, bytes, options, done)`], [Replaces the bytes of a file and keeps its id.]),
  ([`download(id, done, offset, length)`], [Downloads bytes, or a range of them.]),
  ([`download_file(id, path, done)`], [Downloads to the disk and resumes an interrupted download.]),
  ([`progress(request)`], [The `TransferProgress` of a running transfer.]),
  ([`cancel(request)`], [Stops a transfer.]),
  ([`info`, `list`, `update`, `move`, `delete`, `url`], [Read, list, rename, move and delete files, and get a link to one.]),
))

== Rooms and Room

#api((
  ([`rooms.match(template, done, region)`], [Waits for a room of a template. `cancel_match()` leaves the queue.]),
  ([`rooms.create`, `rooms.list`, `rooms.current`, `rooms.regions`], [Opens, lists and finds rooms and regions.]),
  ([`rooms.join(room_id, listener, binary)`], [Joins a room and returns a `Room`.]),
  ([`room.on_event`], [`RoomEvent`s: `Joined`, `Message`, `State`, `Closed`, `Kicked`, `Lost`, `Failed`.]),
  ([`room.send(message, done)`], [Sends a message that the room answers.]),
  ([`room.input(message)`], [Sends an input without an answer, for every frame.]),
  ([`room.state`], [The state the room shares.]),
  ([`room.time`, `room.ping`, `room.render_time(delay)`], [The clock of the room, the round trip time, and the time to draw others at.]),
  ([`room.leave()`], [Leaves the room.]),
))

== Timeline

#api((
  ([`Timeline(count, kept_seconds)`], [A timeline of `count` numbers per snapshot.]),
  ([`push(time, values)`], [Adds a snapshot.]),
  ([`sample(time, output, angles)`], [Interpolates the values at a time. `angles` marks values that wrap around.]),
  ([`clear()`], [Forgets every snapshot.]),
))

= Troubleshooting

- *`sdk_off`*: Unity, or Unity WebGL for a WebGL build, is off on the SDK page of the game.
- *`method_disabled`*: the sign-in method is off in *Auth*.
- *`not_signed_in`*: the call needs a player. Sign in, or create a guest, first.
- *`network_error` or `timeout`*: the device cannot reach the server. Check the url and the connection.
- *`connection_lost`*: the connection broke after a call left. The server may have run it, read the value before you send the write again.
- *Callbacks never run*: the client is not polled. Use an AnsekaiBehaviour, or call `client.poll()` every frame.
- *The game freezes*: a task is blocked with `Wait()` or `.Result` on the main thread. Use `await`.

= Support

- Documentation: https://ansekai.dev
- Source code and issues: https://github.com/ansekaihq/Ansekai-Unity
