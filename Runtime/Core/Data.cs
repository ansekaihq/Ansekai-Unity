using System;
using System.Collections.Generic;

namespace ansekai
{
    public sealed class DataEntry
    {
        public readonly string key;

        // Anything that JSON can hold
        public readonly JsonValue value;

        // Goes up with every write
        public readonly long version;
        public readonly string updated_at;

        // "private", "public" or "server"
        public readonly string access;

        public DataEntry(string key, JsonValue value, long version, string updated_at, string access)
        {
            this.key = key;
            this.value = value;
            this.version = version;
            this.updated_at = updated_at;
            this.access = access;
        }

        public static DataEntry from_json(JsonValue json)
        {
            return json.kind != JsonKind.Object
                       ? null
                       : new DataEntry(json["key"].as_string(), json["value"], json["version"].as_long(), json["updatedAt"].as_string(), json["access"].as_string());
        }
    }

    // The Player Data module, every call belongs to the signed in player
    public sealed partial class Data
    {
        readonly IBackend backend_;

        internal Data(IBackend backend)
        {
            backend_ = backend;
        }

        // Read a key, not_found says that it isn't there. player_id reads another player, only their public keys answer
        public ulong get(string key, Action<Reply<DataEntry>> done, string player_id = null)
        {
            return entry("data.get", JsonValue.make_object().set("key", key).set("playerId", player_id), done);
        }

        // Read every key that this player can see
        public ulong list(Action<Reply<IReadOnlyList<DataEntry>>> done, string player_id = null)
        {
            return Calls.send(backend_, "data.list", JsonValue.make_object().set("playerId", player_id), json =>
            {
                var entries = new List<DataEntry>();

                foreach (var item in json["entries"].items())
                {
                    entries.Add(DataEntry.from_json(item));
                }

                return (IReadOnlyList<DataEntry>)entries;
            }, done);
        }

        // Save a value, version refuses the write if the key changed since, 0 means that it must not exist
        public ulong set(string key, JsonValue value, Action<Reply<DataEntry>> done, long? version = null)
        {
            return entry("data.set", with_version(JsonValue.make_object().set("key", key).set("value", value), version), done);
        }

        // Delete a key, it ends with not_found if it isn't there
        public ulong delete(string key, Action<Reply<bool>> done, long? version = null)
        {
            return Calls.send(backend_, "data.delete", with_version(JsonValue.make_object().set("key", key), version), json => true, done);
        }

        // Add to a number in one step, a missing key starts from zero
        public ulong increment(string key, double by, Action<Reply<DataEntry>> done)
        {
            return entry("data.increment", JsonValue.make_object().set("key", key).set("by", by), done);
        }

        ulong entry(string method, JsonValue parameters, Action<Reply<DataEntry>> done)
        {
            return Calls.send(backend_, method, parameters, json => DataEntry.from_json(json["entry"]), done);
        }

        internal static JsonValue with_version(JsonValue parameters, long? version)
        {
            return version.HasValue ? parameters.set("version", version.Value) : parameters;
        }
    }
}
