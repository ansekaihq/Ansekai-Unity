using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ansekai;
using Xunit;

// Data, Cache, Plugins and the Realtime Database against a server whose game has them on
public class ModuleTests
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

    static void until(AnsekaiClient client, Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "it didn't happen");
            client.poll();
            Thread.Sleep(5);
        }
    }

    // Poll like a game does until the call ended
    static Reply<T> finish<T>(AnsekaiClient client, Func<Action<Reply<T>>, ulong> start)
    {
        Reply<T> answer = null;

        Assert.NotEqual(0UL, start(reply => answer = reply));
        until(client, () => answer != null);

        return answer;
    }

    static string unique(string name)
    {
        return name + "-" + Guid.NewGuid().ToString("N").Substring(0, 10);
    }

    // The tests of the server published texts and config for this game, tr_TR of a device gets tr
    [SkippableFact]
    public void content_gives_texts_and_config()
    {
        using var client = signed_in();
        var loaded = finish<bool>(client, done => client.content.load("tr_TR", done));

        Assert.True(loaded.ok && loaded.value, loaded.error);
        Assert.Equal("tr", client.content.language);
        Assert.Equal("Oyna", client.content.text("menu.play"));
        Assert.Equal("50 altına al", client.content.text("shop.buy", new Dictionary<string, object> { ["price"] = 50 }));
        Assert.Equal("Quit", client.content.text("menu.quit", null, "Quit"));
        Assert.Equal("menu.quit", client.content.text("menu.quit"));
        Assert.Equal(120, client.content.get_int("shop.gems", 100));
        Assert.Equal(90.5, client.content.get_double("match.seconds"));
        Assert.True(client.content.get_bool("event.winter"));
        Assert.Equal("fallback", client.content.get_string("shop.gems", "fallback"));

        // The second load gets the same version, from the device after the server said nothing changed
        var again = finish<bool>(client, done => client.content.load("tr_TR", done));

        Assert.True(again.ok && again.value && client.content.text("menu.play") == "Oyna", again.error);
    }

    [SkippableFact]
    public void data_keeps_values_and_checks_versions()
    {
        using var client = signed_in();
        string key = unique("level");

        var missing = finish<DataEntry>(client, done => client.data.get(key, done));

        Assert.False(missing.ok);
        Assert.True(missing.not_found);

        var value = JsonValue.parse("{\"a\":[1,2,{\"b\":\"çğ\"}],\"n\":2.5}");
        var saved = finish<DataEntry>(client, done => client.data.set(key, value, done));

        Assert.True(saved.ok, saved.error);
        Assert.Equal(key, saved.value.key);
        Assert.Equal(1, saved.value.version);

        var read = finish<DataEntry>(client, done => client.data.get(key, done));

        Assert.Equal(value.to_json(), read.value.value.to_json());

        // A write that expected another version is refused, a right one goes through and the version goes up
        Assert.False(finish<DataEntry>(client, done => client.data.set(key, JsonValue.of(1), done, version: 7)).ok);
        Assert.Equal(2, finish<DataEntry>(client, done => client.data.set(key, JsonValue.of(1), done, version: 1)).value.version);
        Assert.False(finish<DataEntry>(client, done => client.data.set(key, JsonValue.of(1), done, version: 0)).ok);

        string counter = unique("counter");

        Assert.Equal(1, finish<DataEntry>(client, done => client.data.increment(counter, 1, done)).value.value.as_number());
        Assert.Equal(6, finish<DataEntry>(client, done => client.data.increment(counter, 5, done)).value.value.as_number());

        var listed = finish<IReadOnlyList<DataEntry>>(client, done => client.data.list(done));

        Assert.True(listed.ok, listed.error);
        Assert.Contains(listed.value, entry => entry.key == key);
        Assert.Contains(listed.value, entry => entry.key == counter);

        Assert.True(finish<bool>(client, done => client.data.delete(key, done)).ok);
        Assert.True(finish<bool>(client, done => client.data.delete(key, done)).not_found);
        Assert.True(finish<DataEntry>(client, done => client.data.get(key, done)).not_found);
    }

    [SkippableFact]
    public void cache_keeps_values_for_a_while()
    {
        using var client = signed_in();
        string key = unique("cache");

        var saved = finish<CacheEntry>(client, done => client.cache.set(key, JsonValue.of("hot"), done, new CacheOptions { tier = "memory", ttl = 60 }));

        Assert.True(saved.ok, saved.error);
        Assert.Equal("memory", saved.value.tier);
        Assert.NotNull(saved.value.expires_at);
        Assert.Equal("hot", finish<CacheEntry>(client, done => client.cache.get(key, done)).value.value.as_string());

        var first = finish<CacheEntry>(client, done => client.cache.set_if_absent(unique("once"), JsonValue.of(1), done));

        Assert.True(first.ok, first.error);

        string taken = unique("taken");

        Assert.True(finish<CacheEntry>(client, done => client.cache.set_if_absent(taken, JsonValue.of(1), done)).ok);
        Assert.Equal(ErrorCodes.kKeyExists, finish<CacheEntry>(client, done => client.cache.set_if_absent(taken, JsonValue.of(2), done)).error);

        string counter = unique("count");

        Assert.Equal(3, finish<CacheEntry>(client, done => client.cache.increment(counter, 3, done)).value.value.as_number());
        Assert.Equal(4, finish<CacheEntry>(client, done => client.cache.increment(counter, 1, done)).value.value.as_number());

        Assert.True(finish<bool>(client, done => client.cache.delete(key, done)).ok);
        Assert.True(finish<bool>(client, done => client.cache.delete(key, done)).not_found);
        Assert.True(finish<CacheEntry>(client, done => client.cache.get(key, done)).not_found);
    }

    [SkippableFact]
    public void a_plugin_runs_on_the_server_and_answers()
    {
        using var client = signed_in();
        var parameters = JsonValue.make_object().set("a", 2).set("b", 3);
        var answer = finish<JsonValue>(client, done => client.plugins.call("unity_sum", parameters, done));

        Assert.True(answer.ok, answer.error);
        Assert.Equal(5, answer.value["total"].as_number());

        var none = finish<JsonValue>(client, done => client.plugins.call("unity_nothing", null, done));

        Assert.False(none.ok);
    }

    [SkippableFact]
    public void realtime_values_are_shared_and_heard()
    {
        using var client = signed_in();
        string root = "unity/" + unique("t");
        var heard = new List<RealtimeChange>();

        ulong subscription = client.realtime.subscribe(root, heard.Add);

        Assert.NotEqual(0UL, subscription);

        var saved = finish<RealtimeNode>(client, done => client.realtime.set(root + "/score", JsonValue.of(10), done));

        Assert.True(saved.ok, saved.error);
        Assert.Equal(root + "/score", saved.value.path);
        Assert.Equal(1, saved.value.version);
        Assert.Equal(10, finish<RealtimeNode>(client, done => client.realtime.get(root + "/score", done)).value.value.as_number());

        until(client, () => heard.Exists(change => change.path == root + "/score" && change.value.as_number() == 10));

        Assert.True(finish<RealtimeNode>(client, done => client.realtime.set(root + "/score", JsonValue.of(11), done, version: 1)).ok);
        Assert.False(finish<RealtimeNode>(client, done => client.realtime.set(root + "/score", JsonValue.of(12), done, version: 1)).ok);
        until(client, () => heard.Exists(change => change.value.as_number() == 11));

        var page = finish<RealtimePage>(client, done => client.realtime.list(root, done));

        Assert.True(page.ok, page.error);
        Assert.Single(page.value.entries);

        Assert.True(finish<bool>(client, done => client.realtime.delete(root + "/score", done)).ok);
        until(client, () => heard.Exists(change => change.deleted));

        var last = heard.FindLast(change => change.deleted);

        Assert.Equal(subscription, last.subscription);
        Assert.True(last.value.is_null);
        Assert.True(finish<RealtimeNode>(client, done => client.realtime.get(root + "/score", done)).not_found);

        // After unsubscribe nothing more comes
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
}
