using System;
using System.Diagnostics;
using System.Threading;
using ansekai;
using Xunit;

public class ClientTests
{
    static AnsekaiOptions dead_server()
    {
        // Nothing listens on port 1, a call to it ends with a network error
        return new AnsekaiOptions { url = "http://127.0.0.1:1", game_key = "key", timeout_ms = 3000 };
    }

    // Poll like a game does, once a frame, until the condition holds
    static void wait(AnsekaiClient client, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();

        while (!done())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), "the call didn't end");
            client.poll();
            Thread.Sleep(5);
        }
    }

    [SkippableFact]
    public void reports_the_version_of_the_native_sdk()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        using var client = new AnsekaiClient(dead_server());

        Assert.Matches(@"^\d+\.\d+\.\d+", client.version);
    }

    [SkippableFact]
    public void a_client_needs_a_url_and_a_key()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        Assert.Throws<ArgumentException>(() => new AnsekaiClient(new AnsekaiOptions { game_key = "key" }));
        Assert.Throws<ArgumentException>(() => new AnsekaiClient(new AnsekaiOptions { url = "http://127.0.0.1:1" }));
    }

    [SkippableFact]
    public void a_call_to_nobody_ends_with_a_network_error_in_poll()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        using var client = new AnsekaiClient(dead_server());
        AnsekaiResult result = null;
        ulong request = client.call("data.get", "{\"key\":\"x\"}", answer => result = answer);

        Assert.NotEqual(0UL, request);
        Assert.Null(result);   // Nothing runs until the game polls
        wait(client, () => result != null);
        Assert.False(result.ok);
        Assert.Equal("network_error", result.error);
        Assert.Equal(request, result.request);
        Assert.Equal(0, result.status);
    }

    [SkippableFact]
    public void callbacks_run_on_the_thread_that_polls()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        using var client = new AnsekaiClient(dead_server());
        int thread = -1;

        client.call("data.get", "{\"key\":\"x\"}", answer => thread = Environment.CurrentManagedThreadId);
        wait(client, () => thread != -1);

        Assert.Equal(Environment.CurrentManagedThreadId, thread);
    }

    [SkippableFact]
    public void a_call_that_cannot_start_ends_in_the_next_poll()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        using var client = new AnsekaiClient(dead_server());
        AnsekaiResult result = null;

        // The params of a call are a JSON object
        ulong request = client.call("data.get", "[1]", answer => result = answer);

        Assert.Equal(0UL, request);
        Assert.Null(result);
        Assert.Equal(1, client.poll());
        Assert.Equal("cannot_start", result.error);
    }

    [SkippableFact]
    public void a_cancelled_call_ends_with_aborted()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        // A call already on the network ends with "aborted" when its attempt ends, at the latest at its timeout
        using var client = new AnsekaiClient(new AnsekaiOptions { url = "http://10.255.255.1", game_key = "key", timeout_ms = 2000 });
        AnsekaiResult result = null;
        ulong request = client.call("data.get", "{\"key\":\"x\"}", answer => result = answer);

        client.cancel(request);
        wait(client, () => result != null);

        Assert.Equal("aborted", result.error);
    }

    [SkippableFact]
    public void a_callback_that_throws_never_reaches_native_code()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        var logged = "";
        var before = AnsekaiLog.on_error;

        AnsekaiLog.on_error = message => logged = message;

        try
        {
            using var client = new AnsekaiClient(dead_server());
            bool second = false;

            client.call("data.get", "{\"key\":\"x\"}", answer => throw new InvalidOperationException("boom"));
            client.call("data.get", "{\"key\":\"y\"}", answer => second = true);
            wait(client, () => second);

            Assert.Contains("boom", logged);
        }
        finally
        {
            AnsekaiLog.on_error = before;
        }
    }

    [SkippableFact]
    public void a_real_server_answers_through_the_same_road()
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), "ANSEKAI_LIB, ANSEKAI_URL and ANSEKAI_KEY name no server");

        using var client = new AnsekaiClient(new AnsekaiOptions { url = url, game_key = key, insecure_tls = true });
        AnsekaiResult result = null;

        // Nobody is signed in, the server says so
        client.call("data.get", "{\"key\":\"x\"}", answer => result = answer);
        wait(client, () => result != null);

        Assert.Equal("not_signed_in", result.error);
        Assert.Equal(401, result.status);
        Assert.NotNull(client.protocol("data"));
    }

    [SkippableFact]
    public void a_game_that_turned_unity_off_refuses_the_client()
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY_OFF");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), "ANSEKAI_KEY_OFF names no game with Unity off");

        using var client = new AnsekaiClient(new AnsekaiOptions { url = url, game_key = key, insecure_tls = true });
        AnsekaiResult result = null;

        client.call("data.get", "{\"key\":\"x\"}", answer => result = answer);
        wait(client, () => result != null);

        Assert.Equal("sdk_off", result.error);
        Assert.Equal(403, result.status);
    }

    [SkippableFact]
    public void a_disposed_client_drops_what_waits()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        var client = new AnsekaiClient(new AnsekaiOptions { url = "http://10.255.255.1", game_key = "key", timeout_ms = 20000 });
        bool ran = false;

        client.call("data.get", "{\"key\":\"x\"}", answer => ran = true);
        client.Dispose();

        Assert.Equal(0, client.poll());
        Assert.False(ran);
    }

    [SkippableFact]
    public void a_disposed_client_cancels_the_tasks_that_wait()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        var client = new AnsekaiClient(new AnsekaiOptions { url = "http://10.255.255.1", game_key = "key", timeout_ms = 20000 });
        var waiting = client.call_async("data.get", "{\"key\":\"x\"}");

        client.Dispose();

        Assert.True(waiting.IsCanceled);

        // One started after the close has no poll to end it, it is cancelled at once
        Assert.True(client.call_async("data.get", "{\"key\":\"x\"}").IsCanceled);
    }

    [SkippableFact]
    public void a_callback_may_close_its_client()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        var client = new AnsekaiClient(dead_server());
        int answers = 0;

        for (int index = 0; index < 5; index++)
        {
            client.call("data.get", "{\"key\":\"x\"}", answer =>
            {
                answers++;
                client.Dispose();
            });
        }

        // Every answer waits before the first one is heard, the ones behind it are dropped
        Thread.Sleep(500);
        client.poll();
        Assert.Equal(1, answers);
        Assert.Equal(0, client.poll());

        // The same for calls that never started
        client = new AnsekaiClient(dead_server());
        answers = 0;

        for (int index = 0; index < 3; index++)
        {
            client.call("data.get", "[1]", answer =>
            {
                answers++;
                client.Dispose();
            });
        }

        Assert.Equal(1, client.poll());
        Assert.Equal(1, answers);
    }
}

// close_all closes every client of the process, the clients of the tests that run beside it too: this one runs alone, after the others
[CollectionDefinition("Every client", DisableParallelization = true)]
public class EveryClientCollection
{
}

[Collection("Every client")]
public class CloseAllTests
{
    [SkippableFact]
    public void a_new_run_closes_the_clients_the_last_one_left_open()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        // What the component does when Play starts without a domain reload
        var left = new AnsekaiClient(new AnsekaiOptions { url = "http://10.255.255.1", game_key = "key", timeout_ms = 20000 });
        var waiting = left.call_async("data.get", "{\"key\":\"x\"}");

        NativeBackend.close_all();

        Assert.True(waiting.IsCanceled);
        Assert.Equal(0, left.poll());

        // A client closed twice, by the run and by its own Dispose, is fine
        left.Dispose();
    }
}
