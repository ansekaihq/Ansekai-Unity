using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ansekai;
using Xunit;

// Codes by mail on both roads against a server of the test: a forgotten password, a proven email and a new one
public class CodeTests
{
    const string kSession = "{\"token\":\"t\",\"player\":{\"id\":\"p1\",\"email\":\"hero@example.com\",\"guest\":false,\"verified\":false},\"expiresAt\":null}";
    const string kProven = "{\"player\":{\"id\":\"p1\",\"email\":\"hero@example.com\",\"guest\":false,\"verified\":true}}";
    const string kMoved = "{\"player\":{\"id\":\"p1\",\"email\":\"new@example.com\",\"guest\":false,\"verified\":true}}";

    // The client of one road, with what is behind it
    sealed class Road : IDisposable
    {
        public readonly AnsekaiClient client;
        readonly HostBridge bridge_;

        public Road(bool native, string url)
        {
            var options = new AnsekaiOptions { url = url, game_key = "key", timeout_ms = 5000, memory_only = true };

            Skip.If(native && !TestLibrary.available, "ANSEKAI_LIB names no libansekai");
            Skip.If(!native && !HostBridge.available, "node or WebGL~/node_modules isn't there");
            bridge_ = native ? null : HostBridge.start();
            client = native ? new AnsekaiClient(options) : new AnsekaiClient(new WebGLBackend(bridge_, options));
        }

        public T pump<T>(Task<T> task)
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

        public void Dispose()
        {
            client.Dispose();
            bridge_?.Dispose();
        }
    }

    // Native libraries up to 1.4.2 and Web SDKs up to 1.3.2 have none of these calls: the client works and the call says so
    static void needs_codes(string error)
    {
        Skip.If(error == ErrorCodes.kUnknownMethod, "the SDK behind this road is from before the codes by mail");
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void a_forgotten_password_is_set_anew_without_a_session(bool native)
    {
        using var server = new FakeServer(path => path == "/api/players/forgot" ? "{\"ticket\":\"one\"}" : path == "/api/players/reset" ? "{}" : null);
        using var road = new Road(native, server.url);
        var asked = road.pump(road.client.auth.forgot_password_async("hero@example.com", "tr"));

        needs_codes(asked.error);
        Assert.True(asked.ok, asked.error);
        Assert.Equal("one", asked.value);

        var set = road.pump(road.client.auth.reset_password_async("one", "ABCD EFGH", "a new password"));

        Assert.True(set.ok, set.error);
        Assert.Null(set.player);
        Assert.Null(road.client.auth.player);

        var forgot = JsonValue.parse(server.sent["/api/players/forgot"]);
        var reset = JsonValue.parse(server.sent["/api/players/reset"]);

        Assert.Equal("hero@example.com", forgot["email"].as_string());
        Assert.Equal("tr", forgot["locale"].as_string());
        Assert.Equal("one", reset["ticket"].as_string());
        Assert.Equal("ABCD EFGH", reset["code"].as_string());
        Assert.Equal("a new password", reset["password"].as_string());
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void a_proven_and_a_changed_email_change_the_player_and_keep_the_session(bool native)
    {
        string confirmed = kProven;

        using var server = new FakeServer(path => path == "/api/players/login"     ? kSession
                                                  : path == "/api/players/verify"  ? "{\"ticket\":\"one\"}"
                                                  : path == "/api/players/email"   ? "{\"ticket\":\"two\",\"currentCode\":true}"
                                                  : path == "/api/players/confirm" ? confirmed
                                                                                   : null);
        using var road = new Road(native, server.url);
        var auth = road.client.auth;
        var changes = new List<SessionChange>();

        auth.on_session += changes.Add;
        Assert.False(road.pump(auth.login_async("hero@example.com", "a good password")).player.verified);

        var asked = road.pump(auth.verify_email_async());

        needs_codes(asked.error);
        Assert.Equal("one", asked.value);
        Assert.True(road.pump(auth.confirm_email_async("one", "ABCD EFGH")).player.verified);
        Assert.True(auth.player.verified);

        confirmed = kMoved;

        var change = road.pump(auth.change_email_async("new@example.com", "a good password", "en-US"));

        Assert.True(change.ok, change.error);
        Assert.Equal("two", change.value.ticket);
        Assert.True(change.value.current_code);

        var moved = road.pump(auth.confirm_email_async("two", "ABCD EFGH", "JKLM NPQR"));

        Assert.True(moved.ok, moved.error);
        Assert.Equal("new@example.com", moved.player.email);
        Assert.Equal("new@example.com", auth.player.email);
        Assert.Equal("p1", auth.player.id);

        var email = JsonValue.parse(server.sent["/api/players/email"]);
        var confirm = JsonValue.parse(server.sent["/api/players/confirm"]);

        Assert.Equal("new@example.com", email["email"].as_string());
        Assert.Equal("a good password", email["password"].as_string());
        Assert.Equal("en-US", email["locale"].as_string());
        Assert.Equal("two", confirm["ticket"].as_string());
        Assert.Equal("ABCD EFGH", confirm["code"].as_string());
        Assert.Equal("JKLM NPQR", confirm["currentCode"].as_string());

        Assert.Equal(new[] { SessionReason.SignedIn, SessionReason.Upgraded, SessionReason.Upgraded }, changes.ConvertAll(item => item.reason).ToArray());
        Assert.True(changes[1].player.verified);
        Assert.Equal("new@example.com", changes[2].player.email);
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void what_goes_wrong_with_a_code_comes_by_its_name(bool native)
    {
        string confirmed = "{\"error\":\"wrong_code\"}";

        using var server = new FakeServer(path => path == "/api/players/login"     ? kSession
                                                  : path == "/api/players/forgot"  ? "{\"error\":\"mail_off\"}"
                                                  : path == "/api/players/confirm" ? confirmed
                                                                                   : null);
        using var road = new Road(native, server.url);
        var auth = road.client.auth;
        var asked = road.pump(auth.forgot_password_async("hero@example.com"));

        needs_codes(asked.error);
        Assert.Equal(ErrorCodes.kMailOff, asked.error);
        Assert.Null(asked.value);

        Assert.True(road.pump(auth.login_async("hero@example.com", "a good password")).ok);

        var wrong = road.pump(auth.confirm_email_async("one", "ABCD EFGH"));

        Assert.Equal(ErrorCodes.kWrongCode, wrong.error);
        Assert.Null(wrong.player);

        confirmed = "{\"error\":\"code_expired\"}";
        Assert.Equal(ErrorCodes.kCodeExpired, road.pump(auth.confirm_email_async("one", "ABCD EFGH")).error);

        // The player and the session are the ones from before
        Assert.Equal("hero@example.com", auth.player.email);
        Assert.False(auth.player.verified);
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void a_code_for_nobody_is_refused_and_ends_no_session(bool native)
    {
        using var server = new FakeServer(path => "{\"error\":\"not_signed_in\"}");
        using var road = new Road(native, server.url);
        var auth = road.client.auth;
        var changes = new List<SessionChange>();

        auth.on_session += changes.Add;

        var asked = road.pump(auth.verify_email_async());

        needs_codes(asked.error);
        Assert.Equal(ErrorCodes.kNotSignedIn, asked.error);

        var change = road.pump(auth.change_email_async("new@example.com", "a good password"));

        Assert.Equal(ErrorCodes.kNotSignedIn, change.error);
        Assert.Null(change.value);
        Assert.Equal(ErrorCodes.kNotSignedIn, road.pump(auth.confirm_email_async("one", "ABCD EFGH")).error);
        Assert.Empty(changes);
    }

    // The new password ended the session and this device hasn't heard it, so the player signs in over the old one
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void a_sign_in_over_an_old_session_is_a_sign_in_on_both_roads(bool native)
    {
        string session = kSession;

        using var server = new FakeServer(path => path == "/api/players/login" ? session : null);
        using var road = new Road(native, server.url);
        var auth = road.client.auth;
        var changes = new List<SessionChange>();

        auth.on_session += changes.Add;
        Assert.False(road.pump(auth.login_async("hero@example.com", "a good password")).player.verified);

        session = "{\"token\":\"t2\"," + kProven.Substring(1);
        Assert.True(road.pump(auth.login_async("hero@example.com", "a new password")).player.verified);
        Assert.True(auth.player.verified);
        Assert.Equal(new[] { SessionReason.SignedIn, SessionReason.SignedIn }, changes.ConvertAll(item => item.reason).ToArray());
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void a_client_that_closes_while_a_code_is_confirmed_hears_no_more_of_it(bool native)
    {
        using var arrived = new ManualResetEventSlim();
        using var server = new FakeServer(path =>
        {
            if (path != "/api/players/confirm")
            {
                return path == "/api/players/login" ? kSession : null;
            }

            // The answer comes while the client closes
            arrived.Set();
            Thread.Sleep(200);

            return kProven;
        });
        using var road = new Road(native, server.url);
        var auth = road.client.auth;
        var changes = new List<SessionChange>();

        auth.on_session += changes.Add;
        Assert.True(road.pump(auth.login_async("hero@example.com", "a good password")).ok);

        var confirmed = auth.confirm_email_async("one", "ABCD EFGH");
        var watch = Stopwatch.StartNew();

        while (!arrived.IsSet && !confirmed.IsCompleted)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "the call didn't leave");
            road.client.poll();
            Thread.Sleep(5);
        }

        if (confirmed.IsCompleted)
        {
            needs_codes(confirmed.Result.error);
        }

        road.client.Dispose();
        Thread.Sleep(300);
        Assert.True(confirmed.IsCanceled);
        Assert.Equal(0, road.client.poll());
        Assert.Equal(SessionReason.SignedIn, Assert.Single(changes).reason);
    }
}
