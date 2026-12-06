using System;

namespace ansekai
{
    public sealed class CacheEntry
    {
        public readonly string key;
        public readonly JsonValue value;

        // "memory" or "disk"
        public readonly string tier;

        // Null when it stays until the cache needs the room
        public readonly string expires_at;

        public CacheEntry(string key, JsonValue value, string tier, string expires_at)
        {
            this.key = key;
            this.value = value;
            this.tier = tier;
            this.expires_at = expires_at;
        }

        public static CacheEntry from_json(JsonValue json)
        {
            return json.kind != JsonKind.Object ? null : new CacheEntry(json["key"].as_string(), json["value"], json["tier"].as_string(), json["expiresAt"].as_string());
        }
    }

    // What a new key of the cache is kept as, the fields that are left out take the server's choice
    public sealed class CacheOptions
    {
        // "memory" is the fastest, "disk" keeps more and counts against the cloud saves
        public string tier;

        // Seconds until the key is gone, up to 30 days, 0 leaves it out
        public int ttl;

        internal JsonValue into(JsonValue parameters)
        {
            parameters.set("tier", tier);

            return ttl > 0 ? parameters.set("ttl", ttl) : parameters;
        }
    }

    // The Cache module, nothing here survives a restart of the server, keep what matters in Player Data
    public sealed partial class Cache
    {
        readonly IBackend backend_;

        internal Cache(IBackend backend)
        {
            backend_ = backend;
        }

        // Read a key, not_found says that it isn't there or ran out. shared reads a key of the whole game, server code writes those
        public ulong get(string key, Action<Reply<CacheEntry>> done, bool shared = false)
        {
            return entry("cache.get", JsonValue.make_object().set("key", key).set("shared", shared), done);
        }

        // Keep a value, anything that JSON can hold
        public ulong set(string key, JsonValue value, Action<Reply<CacheEntry>> done, CacheOptions options = null)
        {
            return entry("cache.set", with(JsonValue.make_object().set("key", key).set("value", value), options), done);
        }

        // Keep a value only when the key isn't there, the call ends with key_exists when someone was first
        public ulong set_if_absent(string key, JsonValue value, Action<Reply<CacheEntry>> done, CacheOptions options = null)
        {
            return entry("cache.set", with(JsonValue.make_object().set("key", key).set("value", value).set("onlyIfAbsent", true), options), done);
        }

        // Delete a key, it ends with not_found if it isn't there
        public ulong delete(string key, Action<Reply<bool>> done)
        {
            return Calls.send(backend_, "cache.delete", JsonValue.make_object().set("key", key), json => true, done);
        }

        // Add to a number in one step, a missing key starts from zero, the options only count for a new key
        public ulong increment(string key, double by, Action<Reply<CacheEntry>> done, CacheOptions options = null)
        {
            return entry("cache.increment", with(JsonValue.make_object().set("key", key).set("by", by), options), done);
        }

        ulong entry(string method, JsonValue parameters, Action<Reply<CacheEntry>> done)
        {
            return Calls.send(backend_, method, parameters, json => CacheEntry.from_json(json["entry"]), done);
        }

        static JsonValue with(JsonValue parameters, CacheOptions options)
        {
            return options == null ? parameters : options.into(parameters);
        }
    }
}
