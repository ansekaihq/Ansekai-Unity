using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ansekai;
using Xunit;

// The Task twins of the calls, on the native road and on the WebGL road, against the same server and game
public class AsyncTests
{
    static AnsekaiClient connect()
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), "ANSEKAI_LIB, ANSEKAI_URL and ANSEKAI_KEY name no server");

        return new AnsekaiClient(new AnsekaiOptions { url = url, game_key = key, insecure_tls = true });
    }

    // What a game does once a frame: poll until the Task is done, then read it
    static T pump<T>(AnsekaiClient client, Task<T> task, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();

        while (!task.IsCompleted)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), "the task didn't complete");
            client.poll();
            Thread.Sleep(5);
        }

        return task.GetAwaiter().GetResult();
    }

    [SkippableFact]
    public void a_call_completes_in_poll_and_not_before()
    {
        using var client = connect();
        var task = client.auth.guest_async();

        // Nothing completes until the game polls
        Assert.False(task.IsCompleted);

        var guest = pump(client, task);

        Assert.True(guest.ok, guest.error);
        Assert.True(guest.player.is_guest);
        Assert.Equal(guest.player.id, client.auth.player.id);
    }

    [SkippableFact]
    public void modules_have_their_twins()
    {
        using var client = connect();

        pump(client, client.auth.guest_async());

        string key = "async-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        var saved = pump(client, client.data.set_async(key, JsonValue.of(3)));

        Assert.True(saved.ok, saved.error);
        Assert.Equal(3, pump(client, client.data.get_async(key)).value.value.as_number());
        Assert.Equal(8, pump(client, client.data.increment_async(key, 5)).value.value.as_number());
        Assert.True(pump(client, client.data.get_async("async-none-" + key)).not_found);
        Assert.True(pump(client, client.data.delete_async(key)).ok);

        Assert.True(pump(client, client.cache.set_async(key, JsonValue.of("hot"), new CacheOptions { ttl = 30 })).ok);
        Assert.Equal(ErrorCodes.kKeyExists, pump(client, client.cache.set_if_absent_async(key, JsonValue.of(1))).error);

        var sum = pump(client, client.plugins.call_async("unity_sum", JsonValue.make_object().set("a", 2).set("b", 3)));

        Assert.Equal(5, sum.value["total"].as_number());

        var file = pump(client, client.storage.upload_async(new byte[] { 1, 2, 0, 3 }, new UploadOptions { name = "async.bin" }));

        Assert.Equal(new byte[] { 1, 2, 0, 3 }, pump(client, client.storage.download_async(file.value.id)).value);
        Assert.True(pump(client, client.storage.delete_async(file.value.id)).ok);

        var raw = pump(client, client.call_async("data.get", "{\"key\":\"" + key + "\"}"));

        Assert.Equal(ErrorCodes.kKeyNotFound, raw.error);
    }

    [SkippableFact]
    public void a_failed_call_is_a_result_and_not_an_exception()
    {
        using var client = connect();

        // Nobody is signed in
        var missing = pump(client, client.data.get_async("x"));

        Assert.False(missing.ok);
        Assert.Equal(ErrorCodes.kNotSignedIn, missing.error);

        // A call that can't start ends in the next poll
        var raw = pump(client, client.call_async("data.get", "[1]"));

        Assert.Equal(ErrorCodes.kCannotStart, raw.error);
    }

    [SkippableFact]
    public void a_token_stops_a_call_that_runs_and_refuses_one_that_is_over()
    {
        using var client = connect();

        pump(client, client.auth.guest_async());

        // A wait in line for a room that needs two players, left by the token
        using var source = new CancellationTokenSource();
        var waiting = client.rooms.match_async("unity_pair", cancel: source.Token);

        Thread.Sleep(300);
        source.Cancel();

        Assert.Equal(ErrorCodes.kAborted, pump(client, waiting).error);

        // A token that is cancelled already never starts the call
        bool refused = false;

        try
        {
            client.data.get_async("x", cancel: source.Token);
        }
        catch (OperationCanceledException)
        {
            refused = true;
        }

        Assert.True(refused);
    }

    [SkippableFact]
    public void a_room_is_joined_after_an_await()
    {
        using var client = connect();

        pump(client, client.auth.guest_async());

        var matched = pump(client, client.rooms.match_async("unity_duel"));

        Assert.True(matched.ok, matched.error);

        var joined = new TaskCompletionSource<RoomEvent>();
        var room = client.rooms.join(matched.value.id, change =>
        {
            if (change.type == RoomEventType.Joined)
            {
                joined.TrySetResult(change);
            }
        });

        Assert.Equal(RoomEventType.Joined, pump(client, joined.Task).type);

        var sent = pump(client, room.send_async(JsonValue.make_object().set("hit", 10)));

        Assert.True(sent.ok, sent.error);
        room.leave();
    }
}
