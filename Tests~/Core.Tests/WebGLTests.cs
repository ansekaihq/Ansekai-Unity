using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ansekai;
using Xunit;

// The road of a WebGL build: the Web SDK behind the bridge of JavaScript, run in node against the same server and the same game as the native road
public class WebGLTests
{
    sealed class WebClient : IDisposable
    {
        public readonly AnsekaiClient client;
        readonly HostBridge bridge_;

        public WebClient(string url, string key, string storage_file = null)
        {
            bridge_ = HostBridge.start(storage_file);
            client = new AnsekaiClient(new WebGLBackend(bridge_, new AnsekaiOptions { url = url, game_key = key, timeout_ms = 5000 }));
        }

        public void Dispose()
        {
            client.Dispose();
            bridge_.Dispose();
        }
    }

    static WebClient connect(string storage_file = null)
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY");

        Skip.IfNot(HostBridge.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), "node, WebGL~/node_modules, ANSEKAI_URL and ANSEKAI_KEY name no server");

        return new WebClient(url, key, storage_file);
    }

    static WebClient signed_in()
    {
        var web = connect();

        finish<Player>(web.client, done => web.client.auth.guest(result => done(new Reply<Player>(result.result, result.player))));

        return web;
    }

    static void until(AnsekaiClient client, Func<bool> condition, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), "it didn't happen");
            client.poll();
            Thread.Sleep(5);
        }
    }

    static Reply<T> finish<T>(AnsekaiClient client, Func<Action<Reply<T>>, ulong> start)
    {
        Reply<T> answer = null;

        Assert.NotEqual(0UL, start(reply => answer = reply));
        until(client, () => answer != null);

        return answer;
    }

    static AuthResult sign(AnsekaiClient client, Func<Action<AuthResult>, ulong> start)
    {
        AuthResult answer = null;

        Assert.NotEqual(0UL, start(result => answer = result));
        until(client, () => answer != null);

        return answer;
    }

    static string unique(string name)
    {
        return name + "-" + Guid.NewGuid().ToString("N").Substring(0, 10);
    }

    // Synced objects over the bridge: the hero of one browser reaches the other, through the wall the room puts it back
    [SkippableFact]
    public void synced_objects_work_over_the_bridge()
    {
        string template = Environment.GetEnvironmentVariable("ANSEKAI_SYNC_TEMPLATE");

        Skip.If(string.IsNullOrEmpty(template), "ANSEKAI_SYNC_TEMPLATE names no template with a world");

        using var alice = signed_in();
        using var bob = signed_in();
        var made = finish<RoomInfo>(alice.client, done => alice.client.rooms.create(template, done));

        Assert.True(made.ok, made.error);
        Assert.NotNull(made.value);

        var mine = new List<RoomEvent>();
        var theirs = new List<RoomEvent>();
        var room = alice.client.rooms.join(made.value.id, mine.Add);
        var watched = bob.client.rooms.join(made.value.id, theirs.Add);

        until(alice.client, () => mine.Any(item => item.type == RoomEventType.Joined));
        until(bob.client, () => theirs.Any(item => item.type == RoomEventType.Joined));

        var hero = finish<uint>(alice.client, done => room.sync_spawn(new SyncOptions { prefab = "Hero", center = new Vec3(0, 0.9f, 0), max_speed = 6 }, done));

        Assert.True(hero.ok, hero.error);
        until(bob.client, () => theirs.Any(item => item.type == RoomEventType.SyncSpawned && (uint)item.data["object"].as_long() == hero.value));

        // A walk to the wall that bob draws, then through it
        float at = 0;
        var watch = Stopwatch.StartNew();

        while (watch.ElapsedMilliseconds < 1600)
        {
            at = Math.Min(at + 0.15f, 4);
            Assert.True(room.sync_move(hero.value, new Vec3(at, 0, 0), Quat.identity));
            Thread.Sleep(33);
            alice.client.poll();
            bob.client.poll();
        }

        Assert.True(watched.sync_sample(hero.value, watched.render_time(0), out SyncPose drawn));
        Assert.InRange(drawn.position.x, 3.9f, 4.1f);

        watch.Restart();

        while (!mine.Any(item => item.type == RoomEventType.SyncCorrected) && watch.ElapsedMilliseconds < 6000)
        {
            at = Math.Min(at + 0.2f, 7);
            room.sync_move(hero.value, new Vec3(at, 0, 0), Quat.identity);
            Thread.Sleep(33);
            alice.client.poll();
            bob.client.poll();
        }

        var corrected = mine.FirstOrDefault(item => item.type == RoomEventType.SyncCorrected);

        Assert.NotNull(corrected);
        Assert.True(SyncPose.from_json(corrected.data).position.x < 4.5f);
        room.leave();
        watched.leave();
    }

    [SkippableFact]
    public void accounts_and_guests_sign_in_and_tell_every_change()
    {
        using var web = connect();
        var client = web.client;
        var changes = new List<SessionChange>();
        string address = unique("web") + "@example.com";

        client.auth.on_session += changes.Add;
        Assert.Null(client.auth.player);
        Assert.Equal("test", client.version);

        var guest = sign(client, done => client.auth.guest(done));

        Assert.True(guest.ok, guest.error);
        Assert.True(guest.player.is_guest);
        Assert.Equal(guest.player.id, client.auth.player.id);

        var upgraded = sign(client, done => client.auth.upgrade(address, "a good password", done));

        Assert.True(upgraded.ok, upgraded.error);
        Assert.Equal(guest.player.id, upgraded.player.id);
        Assert.Equal(address, upgraded.player.email);

        Assert.True(sign(client, done => client.auth.logout(done)).ok);
        Assert.Null(client.auth.player);
        Assert.False(sign(client, done => client.auth.login(address, "not the password", done)).ok);

        var back = sign(client, done => client.auth.login(address, "a good password", done));

        Assert.Equal(guest.player.id, back.player.id);
        Assert.Equal(ErrorCodes.kEmailTaken, sign(client, done => client.auth.register(address, "a good password", done)).error);

        Assert.Equal(new[] { SessionReason.SignedIn, SessionReason.Upgraded, SessionReason.SignedOut, SessionReason.SignedIn },
                     changes.ConvertAll(change => change.reason).ToArray());
    }

    [SkippableFact]
    public void the_session_stays_for_the_next_run()
    {
        string file = Path.Combine(Path.GetTempPath(), "ansekai-web-" + Guid.NewGuid().ToString("N") + ".json");
        string id;

        try
        {
            using (var first = connect(file))
            {
                id = sign(first.client, done => first.client.auth.guest(done)).player.id;
            }

            using (var second = connect(file))
            {
                // The player of a saved session is read when the first call needs it
                Assert.Equal(id, sign(second.client, done => second.client.auth.me(done)).player.id);
                Assert.Equal(id, second.client.auth.player.id);
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    [SkippableFact]
    public void failures_come_with_the_same_codes_as_the_native_road()
    {
        using var web = connect();
        var client = web.client;

        // Nobody is signed in
        var missing = finish<DataEntry>(client, done => client.data.get("x", done));

        Assert.Equal(ErrorCodes.kNotSignedIn, missing.error);

        // Parameters that aren't a JSON object, and what a browser can't do
        AnsekaiResult result = null;

        Assert.Equal(0UL, client.call("data.get", "[1]", answer => result = answer));
        Assert.Equal(1, client.poll());
        Assert.Equal(ErrorCodes.kCannotStart, result.error);

        sign(client, done => client.auth.guest(done));

        var file = finish<StoredFile>(client, done => client.storage.upload_file("/tmp/none", null, done));

        Assert.Equal("unsupported_on_webgl", file.error);
        Assert.Equal("unsupported_on_webgl", finish<DownloadedFile>(client, done => client.storage.download_file("any", "/tmp/none", done)).error);
        Assert.False(client.storage.progress(1).running);

        // Nothing listens on port 1
        using var dead = new WebClient("http://127.0.0.1:1", "key");

        Assert.Equal(ErrorCodes.kNetworkError, finish<DataEntry>(dead.client, done => dead.client.data.get("x", done)).error);
    }

    [SkippableFact]
    public void data_cache_plugins_and_realtime_work_over_the_bridge()
    {
        using var web = signed_in();
        var client = web.client;

        // Data
        string key = unique("level");
        var value = JsonValue.parse("{\"a\":[1,2,{\"b\":\"çğ\"}],\"n\":2.5}");
        var saved = finish<DataEntry>(client, done => client.data.set(key, value, done));

        Assert.True(saved.ok, saved.error);
        Assert.Equal(1, saved.value.version);
        Assert.Equal(value.to_json(), finish<DataEntry>(client, done => client.data.get(key, done)).value.value.to_json());
        Assert.False(finish<DataEntry>(client, done => client.data.set(key, JsonValue.of(1), done, version: 7)).ok);
        Assert.True(finish<DataEntry>(client, done => client.data.get(unique("none"), done)).not_found);

        // Cache and plugins
        string cached = unique("cache");

        Assert.True(finish<CacheEntry>(client, done => client.cache.set(cached, JsonValue.of("hot"), done, new CacheOptions { tier = "memory", ttl = 60 })).ok);
        Assert.Equal("hot", finish<CacheEntry>(client, done => client.cache.get(cached, done)).value.value.as_string());
        Assert.Equal(ErrorCodes.kKeyExists, finish<CacheEntry>(client, done => client.cache.set_if_absent(cached, JsonValue.of(2), done)).error);

        var sum = finish<JsonValue>(client, done => client.plugins.call("unity_sum", JsonValue.make_object().set("a", 2).set("b", 3), done));

        Assert.Equal(5, sum.value["total"].as_number());

        // Realtime: what is there and the changes after, and nothing after unsubscribe
        string root = "unity/" + unique("w");
        var heard = new List<RealtimeChange>();
        ulong subscription = client.realtime.subscribe(root, heard.Add);

        Assert.NotEqual(0UL, subscription);
        Assert.True(finish<RealtimeNode>(client, done => client.realtime.set(root + "/score", JsonValue.of(10), done)).ok);
        until(client, () => heard.Exists(change => change.path == root + "/score" && change.value.as_number() == 10));
        Assert.True(finish<bool>(client, done => client.realtime.delete(root + "/score", done)).ok);
        until(client, () => heard.Exists(change => change.deleted));
        Assert.Equal(subscription, heard.Last().subscription);

        client.realtime.unsubscribe(subscription);

        int count = heard.Count;

        Assert.True(finish<RealtimeNode>(client, done => client.realtime.set(root + "/later", JsonValue.of(1), done)).ok);

        for (int round = 0; round < 40; round++)
        {
            client.poll();
            Thread.Sleep(10);
        }

        Assert.Equal(count, heard.Count);
    }

    [SkippableFact]
    public void files_go_up_and_down_as_bytes_and_a_wait_can_be_cancelled()
    {
        using var web = signed_in();
        var client = web.client;
        var data = new byte[5000];

        for (int index = 0; index < data.Length; index++)
        {
            data[index] = (byte)(index * 7 % 256);
        }

        var saved = finish<StoredFile>(client, done => client.storage.upload(data, new UploadOptions { name = "web.bin", folder = "saves" }, done));

        Assert.True(saved.ok, saved.error);
        Assert.Equal(5000, saved.value.size);
        Assert.Equal("saves", saved.value.folder);

        string id = saved.value.id;

        Assert.Equal(data, finish<byte[]>(client, done => client.storage.download(id, done)).value);
        Assert.Equal(data.Skip(100).Take(50).ToArray(), finish<byte[]>(client, done => client.storage.download(id, done, offset: 100, length: 50)).value);

        var other = data.Reverse().Take(300).ToArray();
        var replaced = finish<StoredFile>(client, done => client.storage.replace(id, other, null, done));

        Assert.Equal(id, replaced.value.id);
        Assert.Equal(other, finish<byte[]>(client, done => client.storage.download(id, done)).value);
        Assert.Contains(finish<FilePage>(client, done => client.storage.list(done, folder: "saves")).value.files, file => file.id == id);
        Assert.True(finish<bool>(client, done => client.storage.delete(id, done)).ok);
        Assert.True(finish<StoredFile>(client, done => client.storage.info(id, done)).not_found);

        // A call that is cancelled ends with aborted, at once
        Reply<RoomInfo> waiting = null;

        client.rooms.match("unity_pair", reply => waiting = reply);
        Thread.Sleep(300);
        client.rooms.cancel_match();
        until(client, () => waiting != null);
        Assert.Equal(ErrorCodes.kAborted, waiting.error);
    }

    [SkippableFact]
    public void the_task_twins_work_over_the_bridge_too()
    {
        using var web = connect();
        var client = web.client;

        T pump<T>(Task<T> task)
        {
            var watch = Stopwatch.StartNew();

            while (!task.IsCompleted)
            {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "the task didn't complete");
                client.poll();
                Thread.Sleep(5);
            }

            return task.GetAwaiter().GetResult();
        }

        var guest = pump(client.auth.guest_async());

        Assert.True(guest.ok, guest.error);

        string key = unique("async");

        Assert.True(pump(client.data.set_async(key, JsonValue.of(3))).ok);
        Assert.Equal(3, pump(client.data.get_async(key)).value.value.as_number());
        Assert.Equal(ErrorCodes.kAborted, pump(WaitingInLine(client)).error);
    }

    // A wait for a room that needs two players, left by a token
    static Task<Reply<RoomInfo>> WaitingInLine(AnsekaiClient client)
    {
        var source = new CancellationTokenSource();
        var waiting = client.rooms.match_async("unity_pair", cancel: source.Token);

        Thread.Sleep(300);
        source.Cancel();

        return waiting;
    }

    [SkippableFact]
    public void a_download_counts_its_pieces_and_can_be_stopped_between_them()
    {
        using var web = signed_in();
        var client = web.client;
        var data = new byte[12_000_000 + 345];

        for (int index = 0; index < data.Length; index++)
        {
            data[index] = (byte)(index * 13 % 251);
        }

        var saved = finish<StoredFile>(client, done => client.storage.upload(data, new UploadOptions { name = "pieces.bin" }, done));

        Assert.True(saved.ok, saved.error);

        // The whole file, with the count of the bar moving forward in pieces of a megabyte
        Reply<byte[]> read = null;
        ulong request = client.storage.download(saved.value.id, reply => read = reply);
        ulong last = 0;
        bool partial = false;

        until(client, () =>
        {
            var progress = client.storage.progress(request);

            if (progress.running)
            {
                Assert.True(progress.done >= last, "the bar went back");
                Assert.Equal((ulong)data.Length, progress.total);
                partial |= progress.done > 0 && progress.done < progress.total;
                last = progress.done;
            }

            return read != null;
        });

        Assert.True(read.ok, read.error);
        Assert.Equal(data, read.value);
        Assert.True(partial, "the bar was never seen between its ends");
        Assert.False(client.storage.progress(request).running);

        // A part of it, still counted from its own start
        var part = finish<byte[]>(client, done => client.storage.download(saved.value.id, done, offset: 5_000_000, length: 2_500_000));

        Assert.Equal(data.Skip(5_000_000).Take(2_500_000).ToArray(), part.value);

        // Stopped while it runs: aborted, and no bytes
        Reply<byte[]> stopped = null;
        ulong second = client.storage.download(saved.value.id, reply => stopped = reply);

        client.storage.cancel(second);
        until(client, () => stopped != null);
        Assert.Equal(ErrorCodes.kAborted, stopped.error);
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void a_room_works_in_binary_and_in_json(bool binary)
    {
        using var web = signed_in();
        var client = web.client;
        var matched = finish<RoomInfo>(client, done => client.rooms.match("unity_duel", done));

        Assert.True(matched.ok, matched.error);

        var events = new List<RoomEvent>();
        var room = client.rooms.join(matched.value.id, events.Add, binary);

        Assert.NotNull(room);
        until(client, () => events.Any(item => item.type == RoomEventType.Joined || item.type == RoomEventType.Failed));
        Assert.Equal(RoomEventType.Joined, events[0].type);
        Assert.Equal("websocket", room.protocol);

        JsonValue mine() => room.state.keys().Where(key => key.StartsWith("players/")).Select(key => room.state[key]).FirstOrDefault() ?? JsonValue.kNull;

        until(client, () => mine()["hp"].as_long() == 100);
        Assert.True(mine()["at"].try_vec3(out Vec3 spawn));
        Assert.Equal(new Vec3(1, 2, 3), spawn);

        AnsekaiResult sent = null;

        room.send(JsonValue.make_object().set("hit", 10).set("at", JsonValue.of(new Vec3(4, 5, 6))), answer => sent = answer);
        until(client, () => sent != null);
        Assert.True(sent.ok, sent.error);
        until(client, () => mine()["hp"].as_long() == 90);
        until(client, () => events.Any(item => item.type == RoomEventType.Message));
        Assert.True(events.First(item => item.type == RoomEventType.Message).data["echo"].try_vec3(out Vec3 echo));
        Assert.Equal(new Vec3(4, 5, 6), echo);

        Assert.True(room.input(JsonValue.make_object().set("move", 1)));
        until(client, () => room.ping.HasValue, 30);
        Assert.True(room.render_time(0.1) < room.time);

        room.send(JsonValue.make_object().set("done", true));
        until(client, () => events.Any(item => item.type == RoomEventType.Closed));
        Assert.True(events.First(item => item.type == RoomEventType.Closed).data["result"]["over"].as_bool());

        // A room that isn't there fails to join
        var failed = new List<RoomEvent>();

        client.rooms.join("00000000-0000-0000-0000-000000000000", failed.Add);
        until(client, () => failed.Any(item => item.type == RoomEventType.Failed));
    }

    // A WebGL build names itself unity-webgl in every HTTP call, the owner of the game has a switch for it apart from the Web SDK and the rest of Unity
    [SkippableTheory]
    [InlineData("ANSEKAI_KEY_OFF", ErrorCodes.kSdkOff)]  // Unity and its WebGL builds off, only the Web SDK on
    [InlineData("ANSEKAI_KEY_NONE", ErrorCodes.kSdkOff)] // every SDK off
    [InlineData("ANSEKAI_KEY_ONLY_WEBGL", ErrorCodes.kNotSignedIn)] // the rest of Unity off, WebGL on: the call goes through
    public void the_switch_of_unity_webgl_decides_whether_a_webgl_build_gets_in(string variable, string expected)
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable(variable);

        Skip.IfNot(HostBridge.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), variable + " names no game");

        using var web = new WebClient(url, key);
        var answer = finish<DataEntry>(web.client, done => web.client.data.get("x", done));

        Assert.Equal(expected, answer.error);
    }

    // A bridge of the test: what it was asked, and what the next poll brings
    sealed class PageBridge : IWebBridge
    {
        public readonly List<string> asked = new List<string>();
        public string events;

        public string command(string name, string args_json)
        {
            asked.Add(name + args_json);

            string answer = name == "start" ? "{\"version\":\"1\"}" : name == "poll" ? events : null;

            events = name == "poll" ? null : events;

            return answer;
        }

        public void put(int token, byte[] data)
        {
        }

        public int take_size(int token) => -1;

        public byte[] take(int token) => null;
    }

    static long token_of(PageBridge page) => JsonValue.parse(page.asked.Last(line => line.StartsWith("call")).Substring(4))["token"].as_long();

    static string result(long token, string body = "null") =>
        "{\"t\":\"result\",\"token\":" + token + ",\"status\":200,\"body\":" + JsonValue.of(body).to_json() + ",\"protocol\":\"\",\"retryAfter\":0,\"error\":null}";

    // The five calls as the bridge gets them, and their answers as the game does
    [Fact]
    public void the_codes_by_mail_go_out_by_their_names_and_come_back_in_their_types()
    {
        var page = new PageBridge();
        using var client = new AnsekaiClient(new WebGLBackend(page, new AnsekaiOptions { url = "http://127.0.0.1:1", game_key = "key" }));

        // What was asked last, and its answer in the next poll
        void answers(string method, string parameters, string body)
        {
            var asked = JsonValue.parse(page.asked.Last(line => line.StartsWith("call")).Substring(4));

            Assert.Equal(method, asked["method"].as_string());
            Assert.Equal(parameters, asked["params"].to_json());
            page.events = "{\"events\":[" + result(asked["token"].as_long(), body) + "]}";
            Assert.Equal(1, client.poll());
        }

        Reply<string> ticket = null;
        Reply<EmailChange> change = null;
        AuthResult ended = null;

        client.auth.forgot_password("hero@example.com", reply => ticket = reply, "tr");
        answers("auth.forgot", "{\"email\":\"hero@example.com\",\"locale\":\"tr\"}", "{\"ticket\":\"one\"}");
        Assert.Equal("one", ticket.value);

        client.auth.reset_password("one", "ABCD EFGH", "a new password", result => ended = result);
        answers("auth.reset", "{\"ticket\":\"one\",\"code\":\"ABCD EFGH\",\"password\":\"a new password\"}", "{}");
        Assert.True(ended.ok);
        Assert.Null(ended.player);

        client.auth.verify_email(reply => ticket = reply);
        answers("auth.verify", "{}", "{\"ticket\":\"two\"}");
        Assert.Equal("two", ticket.value);

        client.auth.change_email("new@example.com", "a password", reply => change = reply);
        answers("auth.email", "{\"email\":\"new@example.com\",\"password\":\"a password\"}", "{\"ticket\":\"three\",\"currentCode\":true}");
        Assert.Equal("three", change.value.ticket);
        Assert.True(change.value.current_code);

        client.auth.confirm_email("two", "ABCD EFGH", result => ended = result);
        answers("auth.confirm", "{\"ticket\":\"two\",\"code\":\"ABCD EFGH\"}", "{\"player\":{\"id\":\"p1\",\"email\":\"hero@example.com\",\"guest\":false,\"verified\":true}}");
        Assert.True(ended.player.verified);

        client.auth.confirm_email("three", "ABCD EFGH", result => ended = result, "JKLM NPQR");
        answers("auth.confirm", "{\"ticket\":\"three\",\"code\":\"ABCD EFGH\",\"currentCode\":\"JKLM NPQR\"}", "{\"player\":{\"id\":\"p1\",\"email\":\"new@example.com\"}}");
        Assert.Equal("new@example.com", ended.player.email);

        // A server before 1.21 says nothing about it
        Assert.False(ended.player.verified);
    }

    [Fact]
    public void a_callback_may_close_its_client_in_a_browser_too()
    {
        var page = new PageBridge();
        var client = new AnsekaiClient(new WebGLBackend(page, new AnsekaiOptions { url = "http://127.0.0.1:1", game_key = "key" }));
        int answers = 0;
        int sessions = 0;

        client.auth.on_session += change => sessions++;
        client.call("data.get", null, answer =>
        {
            answers++;
            client.Dispose();
        });

        long first = token_of(page);

        client.call("data.get", null, answer => answers++);
        page.events = "{\"events\":[" + result(first) + "," + result(token_of(page)) + ",{\"t\":\"session\",\"reason\":2,\"player\":null,\"error\":null}]}";

        Assert.Equal(1, client.poll());
        Assert.Equal(1, answers);
        Assert.Equal(0, sessions);

        // The next client of the page takes no number the last one used, the bridge may still hold an answer for it
        var next = new AnsekaiClient(new WebGLBackend(page, new AnsekaiOptions { url = "http://127.0.0.1:1", game_key = "key" }));

        next.call("data.get", null, answer => answers++);
        Assert.True(token_of(page) > first + 1);
        next.Dispose();
    }
}
