using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using ansekai;
using Xunit;

// Where the session of a player stays between runs, and that it doesn't when the game keeps it in memory only
public class SessionTests : IDisposable
{
    const string kSession = "{\"token\":\"secret-token\",\"player\":{\"id\":\"p1\",\"email\":null,\"guest\":true},\"expiresAt\":null}";

    readonly string folder_ = Directory.CreateTempSubdirectory("ansekai-session-").FullName;

    public void Dispose()
    {
        Directory.Delete(folder_, true);
    }

    string place(string name) => Path.Combine(folder_, name);

    static FakeServer server()
    {
        return new FakeServer(path => path == "/api/players/guest" ? kSession : null);
    }

    static AuthResult guest(AnsekaiClient client)
    {
        AuthResult answer = null;
        var watch = Stopwatch.StartNew();

        client.auth.guest(result => answer = result);

        while (answer == null)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), "the call didn't end");
            client.poll();
            Thread.Sleep(5);
        }

        return answer;
    }

    [Fact]
    public void every_server_and_game_has_a_file_of_its_own()
    {
        string live = SessionFile.path(folder_, "https://ansekai.dev", "key");

        Assert.Equal(live, SessionFile.path(folder_, " https://ansekai.dev/ ", "key"));
        Assert.NotEqual(live, SessionFile.path(folder_, "https://staging.ansekai.dev", "key"));
        Assert.NotEqual(live, SessionFile.path(folder_, "https://ansekai.dev", "another key"));

        // The name is the same in every run and on every platform, another one would sign every player out
        Assert.Equal(place("ansekai-ac5fb4b502e37cdc.json"), live);
    }

    [Fact]
    public void a_player_of_an_earlier_version_stays_signed_in_and_no_other_game_gets_the_session()
    {
        File.WriteAllText(place("ansekai.json"), "first");

        string live = SessionFile.path(folder_, "https://ansekai.dev", "key");
        string staging = SessionFile.path(folder_, "https://staging.ansekai.dev", "key");

        Assert.Equal("first", File.ReadAllText(live));
        Assert.False(File.Exists(staging));
        Assert.False(File.Exists(place("ansekai.json")));

        // A session of its own is never replaced
        File.WriteAllText(place("ansekai.json"), "older");
        Assert.Equal("first", File.ReadAllText(SessionFile.path(folder_, "https://ansekai.dev", "key")));
    }

    [Fact]
    public void a_forgotten_session_leaves_no_file()
    {
        File.WriteAllText(place("ansekai.json"), "first");
        SessionFile.forget(folder_, "https://ansekai.dev", "key");
        Assert.Empty(Directory.GetFiles(folder_));
        SessionFile.forget(folder_, "https://ansekai.dev", "key");
        SessionFile.forget(place("nowhere"), "https://ansekai.dev", "key");
    }

    [SkippableFact]
    public void a_native_client_writes_no_session_in_memory_only()
    {
        Skip.IfNot(TestLibrary.available, "ANSEKAI_LIB names no libansekai");

        using var fake = server();
        string file = place("session.json");

        using (var client = new AnsekaiClient(new AnsekaiOptions { url = fake.url, game_key = "key", storage_path = file, memory_only = true }))
        {
            Assert.True(guest(client).ok);
            Assert.Equal("p1", client.auth.player.id);
        }

        Assert.False(File.Exists(file));

        using (var client = new AnsekaiClient(new AnsekaiOptions { url = fake.url, game_key = "key", storage_path = file }))
        {
            Assert.True(guest(client).ok);
        }

        Assert.Contains("secret-token", File.ReadAllText(file));
    }

    [SkippableFact]
    public void a_webgl_build_keeps_the_session_in_the_page_unless_it_is_memory_only()
    {
        Skip.IfNot(HostBridge.available, "node or WebGL~/node_modules isn't there");

        using var fake = server();
        string file = place("page.json");

        AuthResult start(bool memory_only)
        {
            using var bridge = HostBridge.start(file);
            using var client = new AnsekaiClient(new WebGLBackend(bridge, new AnsekaiOptions { url = fake.url, game_key = "key", timeout_ms = 5000, memory_only = memory_only }));

            return guest(client);
        }

        Assert.True(start(false).ok);
        Assert.Contains("secret-token", File.ReadAllText(file));

        // What the earlier run left goes too
        Assert.True(start(true).ok);
        Assert.DoesNotContain("secret-token", File.ReadAllText(file));
    }
}
