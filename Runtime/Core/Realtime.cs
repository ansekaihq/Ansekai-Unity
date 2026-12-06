using System;
using System.Collections.Generic;

namespace ansekai
{
    public sealed class RealtimeNode
    {
        public readonly string path;
        public readonly JsonValue value;

        // Goes up with every write
        public readonly long version;
        public readonly string updated_at;

        // "public", "players", "shared" or "server"
        public readonly string access;

        public RealtimeNode(string path, JsonValue value, long version, string updated_at, string access)
        {
            this.path = path;
            this.value = value;
            this.version = version;
            this.updated_at = updated_at;
            this.access = access;
        }

        public static RealtimeNode from_json(JsonValue json)
        {
            return json.kind != JsonKind.Object
                       ? null
                       : new RealtimeNode(json["path"].as_string(), json["value"], json["version"].as_long(), json["updatedAt"].as_string(), json["access"].as_string());
        }
    }

    // A page of the values at and under a path, next says where the following page starts and is null on the last one
    public sealed class RealtimePage
    {
        public readonly IReadOnlyList<RealtimeNode> entries;
        public readonly string next;

        public RealtimePage(IReadOnlyList<RealtimeNode> entries, string next)
        {
            this.entries = entries;
            this.next = next;
        }
    }

    // A value that changed under a path that is heard
    public sealed class RealtimeChange
    {
        // The id subscribe returned
        public readonly ulong subscription;
        public readonly string path;

        // Null JSON when the path was deleted
        public readonly JsonValue value;
        public readonly bool deleted;

        // Goes up with every change of the path
        public readonly long revision;

        public RealtimeChange(ulong subscription, string path, JsonValue value, bool deleted, long revision)
        {
            this.subscription = subscription;
            this.path = path;
            this.value = value;
            this.deleted = deleted;
            this.revision = revision;
        }
    }

    // The Realtime Database module, values that a whole game shares
    public sealed partial class Realtime
    {
        readonly IBackend backend_;

        internal Realtime(IBackend backend)
        {
            backend_ = backend;
        }

        // Read a value, not_found says that the path has none
        public ulong get(string path, Action<Reply<RealtimeNode>> done)
        {
            return Calls.send(backend_, "realtime.get", JsonValue.make_object().set("path", path), json => RealtimeNode.from_json(json["node"]), done);
        }

        // Read the values at and under a path, after is the next of the page before, limit 0 takes the server's choice
        public ulong list(string path, Action<Reply<RealtimePage>> done, string after = null, int limit = 0)
        {
            var parameters = JsonValue.make_object().set("path", path).set("after", after);

            if (limit > 0)
            {
                parameters.set("limit", limit);
            }

            return Calls.send(backend_, "realtime.list", parameters, json =>
            {
                var nodes = new List<RealtimeNode>();

                foreach (var item in json["entries"].items())
                {
                    nodes.Add(RealtimeNode.from_json(item));
                }

                return new RealtimePage(nodes, json["next"].as_string());
            }, done);
        }

        // Save a value, only a shared path takes this from a client, version refuses the write if the path changed, 0 means that it must not exist
        public ulong set(string path, JsonValue value, Action<Reply<RealtimeNode>> done, long? version = null)
        {
            var parameters = Data.with_version(JsonValue.make_object().set("path", path).set("value", value), version);

            return Calls.send(backend_, "realtime.set", parameters, json => RealtimeNode.from_json(json["node"]), done);
        }

        // Delete a value, it ends with not_found if it isn't there
        public ulong delete(string path, Action<Reply<bool>> done, long? version = null)
        {
            return Calls.send(backend_, "realtime.delete", Data.with_version(JsonValue.make_object().set("path", path), version), json => true, done);
        }

        // Hear what is there now and every change at and under a path, the empty path hears the whole game
        // The changes come through poll like answers, the client connects again by itself and catches up. It returns the id to stop with, or 0
        public ulong subscribe(string path, Action<RealtimeChange> listener)
        {
            if (listener == null)
            {
                throw new ArgumentNullException(nameof(listener));
            }

            return backend_.subscribe(path ?? "", listener);
        }

        // Stop hearing, a change that came before and still waits isn't delivered
        public void unsubscribe(ulong subscription)
        {
            backend_.unsubscribe(subscription);
        }
    }
}
