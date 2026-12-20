using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ansekai;
using Xunit;

// Synced objects in a room whose template has a world with a floor at y 0 and a wall whose near face is at x 4.5, ANSEKAI_SYNC_TEMPLATE names it
// One player walks a hero to the wall and through it, the other draws it from the snapshots
public class SyncTests
{
    static AnsekaiClient guest()
    {
        var client = new AnsekaiClient(new AnsekaiOptions { url = Environment.GetEnvironmentVariable("ANSEKAI_URL"), game_key = Environment.GetEnvironmentVariable("ANSEKAI_KEY") });
        bool done = false;

        client.auth.guest(result =>
        {
            Assert.True(result.ok, result.error);
            done = true;
        });
        until(new[] { client }, () => done);

        return client;
    }

    // Poll both players like two games would, every frame
    static void until(AnsekaiClient[] clients, Func<bool> condition, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), "it didn't happen");

            foreach (var client in clients)
            {
                client.poll();
            }

            Thread.Sleep(5);
        }
    }

    [SkippableFact]
    public void a_hero_walks_to_a_wall_is_drawn_by_the_other_player_and_comes_back_from_the_wall()
    {
        string template = Environment.GetEnvironmentVariable("ANSEKAI_SYNC_TEMPLATE");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(template) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANSEKAI_URL")), "ANSEKAI_SYNC_TEMPLATE names no template with a world");

        using var alice = guest();
        using var bob = guest();
        var both = new[] { alice, bob };
        Reply<RoomInfo> made = null;

        alice.rooms.create(template, reply => made = reply);
        until(both, () => made != null);
        Assert.True(made.ok, made.error);

        var mine = new List<RoomEvent>();
        var theirs = new List<RoomEvent>();
        var room = alice.rooms.join(made.value.id, mine.Add);
        var watched = bob.rooms.join(made.value.id, theirs.Add);

        until(both, () => mine.Any(item => item.type == RoomEventType.Joined) && theirs.Any(item => item.type == RoomEventType.Joined));

        // A capsule of 1.8 m that walks 6 m/s at most
        Reply<uint> spawned = null;

        room.sync_spawn(new SyncOptions { prefab = "Hero", data = JsonValue.make_object().set("name", "Alice"), center = new Vec3(0, 0.9f, 0), max_speed = 6 }, reply => spawned = reply);
        until(both, () => spawned != null);
        Assert.True(spawned.ok, spawned.error);

        uint hero = spawned.value;

        Assert.NotEqual(0u, hero);
        until(both, () => theirs.Any(item => item.type == RoomEventType.SyncSpawned));

        var heard = theirs.First(item => item.type == RoomEventType.SyncSpawned).data;

        Assert.Equal(hero, (uint)heard["object"].as_long());
        Assert.Equal("Hero", heard["prefab"].as_string());
        Assert.Equal("Alice", heard["data"]["name"].as_string());
        Assert.DoesNotContain(mine, item => item.type == RoomEventType.SyncSpawned);

        // A walk paced like frames of a game, its place goes every frame even when it stands still
        float at = 0;

        void walk(float to, float speed, int ms)
        {
            var watch = Stopwatch.StartNew();
            int corrections = mine.Count(item => item.type == RoomEventType.SyncCorrected);

            while (watch.ElapsedMilliseconds < ms && mine.Count(item => item.type == RoomEventType.SyncCorrected) == corrections)
            {
                float step = speed * 0.033f;

                at = Math.Abs(to - at) <= step ? to : at + Math.Sign(to - at) * step;
                Assert.True(room.sync_move(hero, new Vec3(at, 0, 0), Quat.identity));
                Thread.Sleep(33);

                foreach (var client in both)
                {
                    client.poll();
                }
            }
        }

        walk(4, 4.5f, 1500);
        walk(4, 0, 600);

        Assert.True(watched.sync_sample(hero, watched.render_time(0), out SyncPose drawn));
        Assert.InRange(drawn.position.x, 3.95f, 4.05f);
        Assert.DoesNotContain(mine, item => item.type == RoomEventType.SyncCorrected);

        // Through the wall: slow enough, but its way crosses the wall, the room puts it back where it was before it
        walk(7, 6, 2000);
        walk(at, 0, 5000);

        var corrected = mine.FirstOrDefault(item => item.type == RoomEventType.SyncCorrected);

        Assert.NotNull(corrected);
        Assert.Equal(hero, (uint)corrected.data["object"].as_long());

        var back = SyncPose.from_json(corrected.data);

        Assert.True(back.position.x < 4.5f, "put back before the wall, at " + back.position.x);

        // The hero goes, the other player hears it
        AnsekaiResult gone = null;

        room.sync_despawn(hero, answer => gone = answer);
        until(both, () => gone != null && theirs.Any(item => item.type == RoomEventType.SyncDespawned));
        Assert.True(gone.ok, gone.error);
        Assert.False(room.sync_move(hero, new Vec3(0, 0, 0), Quat.identity));
        Assert.False(watched.sync_sample(hero, watched.render_time(0), out _));
    }

    [SkippableFact]
    public void a_room_in_json_has_no_synced_objects()
    {
        string template = Environment.GetEnvironmentVariable("ANSEKAI_SYNC_TEMPLATE");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(template) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANSEKAI_URL")), "ANSEKAI_SYNC_TEMPLATE names no template with a world");

        using var alice = guest();
        Reply<RoomInfo> made = null;

        alice.rooms.create(template, reply => made = reply);
        until(new[] { alice }, () => made != null);
        Assert.True(made.ok, made.error);

        var events = new List<RoomEvent>();
        var room = alice.rooms.join(made.value.id, events.Add, binary: false);
        Reply<uint> spawned = null;

        until(new[] { alice }, () => events.Any(item => item.type == RoomEventType.Joined));
        room.sync_spawn(new SyncOptions(), reply => spawned = reply);
        until(new[] { alice }, () => spawned != null);
        Assert.False(spawned.ok);
    }
}
