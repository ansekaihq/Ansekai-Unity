using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ansekai;
using Xunit;

// A whole session against a server whose game has email and password and guests on
public class AuthTests
{
    static AnsekaiClient connect(string storage_path = null)
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), "ANSEKAI_LIB, ANSEKAI_URL and ANSEKAI_KEY name no server");

        return new AnsekaiClient(new AnsekaiOptions { url = url, game_key = key, insecure_tls = true, storage_path = storage_path });
    }

    // Poll like a game does, once a frame, until the call ended
    static AuthResult finish(AnsekaiClient client, Func<Action<AuthResult>, ulong> start)
    {
        AuthResult answer = null;

        Assert.NotEqual(0UL, start(result => answer = result));

        var watch = Stopwatch.StartNew();

        while (answer == null)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "the call didn't end");
            client.poll();
            Thread.Sleep(5);
        }

        return answer;
    }

    static string email()
    {
        return "unity." + Guid.NewGuid().ToString("N").Substring(0, 12) + "@example.com";
    }

    [SkippableFact]
    public void registers_signs_out_and_logs_in_again()
    {
        using var client = connect();
        var changes = new List<SessionChange>();
        string address = email();

        client.auth.on_session += changes.Add;
        Assert.Null(client.auth.player);

        var registered = finish(client, done => client.auth.register(address, "a good password", done));

        Assert.True(registered.ok, registered.error);
        Assert.Equal(address, registered.player.email);
        Assert.False(registered.player.is_guest);
        Assert.Equal(registered.player.id, client.auth.player.id);

        var me = finish(client, done => client.auth.me(done));

        Assert.Equal(registered.player.id, me.player.id);

        var out_ = finish(client, done => client.auth.logout(done));

        Assert.True(out_.ok, out_.error);
        Assert.Null(client.auth.player);

        var wrong = finish(client, done => client.auth.login(address, "not the password", done));

        Assert.False(wrong.ok);
        Assert.Null(client.auth.player);

        var back = finish(client, done => client.auth.login(address, "a good password", done));

        Assert.True(back.ok, back.error);
        Assert.Equal(registered.player.id, back.player.id);

        Assert.Equal(new[] { SessionReason.SignedIn, SessionReason.SignedOut, SessionReason.SignedIn }, changes.ConvertAll(change => change.reason).ToArray());
        Assert.Equal(registered.player.id, changes[0].player.id);
        Assert.Null(changes[1].player);
    }

    [SkippableFact]
    public void a_taken_email_is_told_by_its_code()
    {
        using var client = connect();
        string address = email();

        Assert.True(finish(client, done => client.auth.register(address, "a good password", done)).ok);
        finish(client, done => client.auth.logout(done));

        var again = finish(client, done => client.auth.register(address, "a good password", done));

        Assert.Equal(ErrorCodes.kEmailTaken, again.error);
        Assert.Null(client.auth.player);
    }

    [SkippableFact]
    public void a_guest_upgrades_and_stays_the_same_player()
    {
        using var client = connect();
        var changes = new List<SessionChange>();

        client.auth.on_session += changes.Add;

        var guest = finish(client, done => client.auth.guest(done));

        Assert.True(guest.ok, guest.error);
        Assert.True(guest.player.is_guest);
        Assert.Null(guest.player.email);

        string address = email();
        var upgraded = finish(client, done => client.auth.upgrade(address, "a good password", done));

        Assert.True(upgraded.ok, upgraded.error);
        Assert.Equal(guest.player.id, upgraded.player.id);
        Assert.Equal(address, upgraded.player.email);
        Assert.Equal(guest.player.id, client.auth.player.id);
        Assert.False(client.auth.player.is_guest);
        Assert.Equal(new[] { SessionReason.SignedIn, SessionReason.Upgraded }, changes.ConvertAll(change => change.reason).ToArray());
    }

    [SkippableFact]
    public void the_session_comes_back_on_the_next_run()
    {
        string file = Path.Combine(Path.GetTempPath(), "ansekai-unity-" + Guid.NewGuid().ToString("N") + ".json");
        string id;

        try
        {
            using (var first = connect(file))
            {
                id = finish(first, done => first.auth.guest(done)).player.id;
            }

            using (var second = connect(file))
            {
                Assert.Equal(id, second.auth.player.id);
                Assert.Equal(id, finish(second, done => second.auth.me(done)).player.id);
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    [SkippableFact]
    public void a_call_with_nobody_signed_in_is_told_so()
    {
        using var client = connect();
        var me = finish(client, done => client.auth.me(done));

        // Without a session the SDK answers by itself, it asks no server
        Assert.True(me.ok);
        Assert.Null(me.player);
    }
}
