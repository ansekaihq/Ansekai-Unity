using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ansekai;
using Xunit;

// Rooms against a server whose game has templates for them: one player is a match at once and players may open rooms
public class RoomTests
{
    static AnsekaiClient signed_in()
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), "ANSEKAI_LIB, ANSEKAI_URL and ANSEKAI_KEY name no server");

        var client = new AnsekaiClient(new AnsekaiOptions { url = url, game_key = key, insecure_tls = true });
        bool done = false;

        client.auth.guest(result =>
        {
            Assert.True(result.ok, result.error);
            done = true;
        });
        until(client, () => done);

        return client;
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

    // Join a room and keep every event it gives
    static (Room room, List<RoomEvent> events) enter(AnsekaiClient client, RoomInfo info, bool binary)
    {
        var events = new List<RoomEvent>();
        var room = client.rooms.join(info.id, events.Add, binary);

        Assert.NotNull(room);
        until(client, () => events.Any(item => item.type == RoomEventType.Joined || item.type == RoomEventType.Failed));
        Assert.Equal(RoomEventType.Joined, events[0].type);

        return (room, events);
    }

    // The player of the room in its state, a path "players/<id>"
    static JsonValue my_state(Room room)
    {
        foreach (var key in room.state.keys())
        {
            if (key.StartsWith("players/"))
            {
                return room.state[key];
            }
        }

        return JsonValue.kNull;
    }

    [SkippableFact]
    public void a_match_opens_a_room_and_the_player_joins_it_in_binary()
    {
        using var client = signed_in();
        RoomInfo assigned = null;

        client.rooms.on_assigned(room => assigned = room);

        var matched = finish<RoomInfo>(client, done => client.rooms.match("unity_duel", done));

        Assert.True(matched.ok, matched.error);
        Assert.Equal("unity_duel", matched.value.template);
        Assert.True(matched.value.max_players >= 1);
        Assert.Equal(16, matched.value.tick_rate);
        Assert.Equal("websocket", matched.value.connection.mode);

        // The listener of assigned rooms hears the room that matching sent this player to
        until(client, () => assigned != null);
        Assert.Equal(matched.value.id, assigned.id);
        client.rooms.on_assigned(null);

        var (room, events) = enter(client, matched.value, binary: true);

        Assert.Equal(matched.value.id, room.id);
        Assert.Equal("websocket", room.protocol);

        // The state of the room has this player with a vector
        until(client, () => my_state(room)["hp"].as_long() == 100);

        Assert.True(my_state(room)["at"].try_vec3(out Vec3 spawn));
        Assert.Equal(new Vec3(1, 2, 3), spawn);

        // A message with a vector goes through the room, its code answers with it and changes the state
        var hit = JsonValue.make_object().set("hit", 10).set("at", JsonValue.of(new Vec3(4, 5, 6)));
        AnsekaiResult sent = null;

        Assert.NotEqual(0UL, room.send(hit, answer => sent = answer));
        until(client, () => sent != null);
        Assert.True(sent.ok, sent.error);
        until(client, () => my_state(room)["hp"].as_long() == 90);

        // A message of the room goes through JSON on the server, the vector arrives as x, y and z
        until(client, () => events.Any(item => item.type == RoomEventType.Message));

        var echo = events.First(item => item.type == RoomEventType.Message).data["echo"];

        Assert.True(echo.try_vec3(out Vec3 back));
        Assert.Equal(new Vec3(4, 5, 6), back);

        // An input of a frame waits for nothing
        Assert.True(room.input(JsonValue.make_object().set("move", 1)));

        // The clock of the room, and the moment others are drawn at a little before it
        until(client, () => room.ping.HasValue, 30);
        Assert.True(room.ping.Value >= 0);
        Assert.InRange(room.time, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 30, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 30);
        Assert.True(room.render_time(0.1) < room.time);

        // The code closes the room and says what came of it
        room.send(JsonValue.make_object().set("done", true));
        until(client, () => events.Any(item => item.type == RoomEventType.Closed));
        Assert.True(events.First(item => item.type == RoomEventType.Closed).data["result"]["over"].as_bool());
    }

    // The same game over TLS, with the certificate of the test server trusted: TCP and UDP take their keys over it, so does WebTransport
    static AnsekaiClient signed_in_over_tls()
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_TLS_URL");
        string certificate = Environment.GetEnvironmentVariable("ANSEKAI_TLS_CA");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key) && System.IO.File.Exists(certificate ?? ""), "ANSEKAI_TLS_URL and ANSEKAI_TLS_CA name no TLS server");

        var client = new AnsekaiClient(new AnsekaiOptions { url = url, game_key = key, ca_pem = System.IO.File.ReadAllText(certificate) });
        bool done = false;

        client.auth.guest(result =>
        {
            Assert.True(result.ok, result.error);
            done = true;
        });
        until(client, () => done);

        return client;
    }

    // Every connection a room can ask for, each template of the test game asks for one of them
    [SkippableTheory]
    [InlineData("unity_duel_tcp", "tcp")]
    [InlineData("unity_duel_udp", "udp")]
    [InlineData("unity_duel_kem", "udp")]
    [InlineData("unity_duel_wt", "webtransport")]
    [InlineData("unity_duel", "websocket")]
    public void a_room_works_over_every_connection(string template, string protocol)
    {
        using var client = signed_in_over_tls();
        var matched = finish<RoomInfo>(client, done => client.rooms.match(template, done));

        Assert.True(matched.ok, matched.error);
        Assert.Equal(protocol, matched.value.connection.mode);

        var (room, events) = enter(client, matched.value, binary: true);

        Assert.Equal(protocol, room.protocol);

        // The state with its vector, a message with one, and the answer of the room, all over that connection
        until(client, () => my_state(room)["hp"].as_long() == 100, 30);
        Assert.True(my_state(room)["at"].try_vec3(out Vec3 spawn));
        Assert.Equal(new Vec3(1, 2, 3), spawn);

        AnsekaiResult sent = null;

        room.send(JsonValue.make_object().set("hit", 10).set("at", JsonValue.of(new Vec3(4, 5, 6))), answer => sent = answer);
        until(client, () => sent != null, 30);
        Assert.True(sent.ok, sent.error);
        until(client, () => my_state(room)["hp"].as_long() == 90, 30);
        until(client, () => events.Any(item => item.type == RoomEventType.Message), 30);
        Assert.True(events.First(item => item.type == RoomEventType.Message).data["echo"].try_vec3(out Vec3 echo));
        Assert.Equal(new Vec3(4, 5, 6), echo);

        room.leave();
    }

    [SkippableFact]
    public void the_json_format_carries_vectors_too()
    {
        using var client = signed_in();
        var matched = finish<RoomInfo>(client, done => client.rooms.match("unity_duel", done));
        var (room, events) = enter(client, matched.value, binary: false);

        until(client, () => my_state(room)["hp"].as_long() == 100);
        Assert.True(my_state(room)["at"].try_vec3(out Vec3 spawn));
        Assert.Equal(new Vec3(1, 2, 3), spawn);

        room.leave();
        Assert.Null(room.protocol);
    }

    [SkippableFact]
    public void a_player_opens_a_room_and_finds_it()
    {
        using var client = signed_in();

        var regions = finish<RoomRegions>(client, done => client.rooms.regions(done));

        Assert.True(regions.ok, regions.error);

        // A game with one server has one region, its name may be empty
        Assert.NotNull(regions.value.regions);
        Assert.NotNull(regions.value.@default);

        var created = finish<RoomInfo>(client, done => client.rooms.create("unity_duel", done));

        Assert.True(created.ok, created.error);
        Assert.Equal("unity_duel", created.value.template);

        var listed = finish<IReadOnlyList<RoomInfo>>(client, done => client.rooms.list(done, template: "unity_duel"));

        Assert.Contains(listed.value, room => room.id == created.value.id);

        var current = finish<RoomInfo>(client, done => client.rooms.current(done));

        Assert.Equal(created.value.id, current.value.id);
    }

    [SkippableFact]
    public void a_room_that_is_not_there_fails_to_join()
    {
        using var client = signed_in();
        var events = new List<RoomEvent>();

        var room = client.rooms.join("00000000-0000-0000-0000-000000000000", events.Add);

        Assert.NotNull(room);
        until(client, () => events.Any(item => item.type == RoomEventType.Failed));
        Assert.False(string.IsNullOrEmpty(events.First(item => item.type == RoomEventType.Failed).error));
        Assert.Null(client.rooms.join("", null));
    }

    [SkippableFact]
    public void a_wait_in_line_ends_when_the_player_cancels_it()
    {
        using var client = signed_in();
        Reply<RoomInfo> answer = null;

        // This template wants two players, a lone one waits
        Assert.NotEqual(0UL, client.rooms.match("unity_pair", reply => answer = reply));
        Thread.Sleep(300);
        client.rooms.cancel_match();
        until(client, () => answer != null);

        Assert.Equal(ErrorCodes.kAborted, answer.error);
    }
}
