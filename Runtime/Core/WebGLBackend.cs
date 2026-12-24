using System;
using System.Collections.Generic;

namespace ansekai
{
    // The road of a WebGL build: no native library runs in a browser, so the Web SDK does the work behind a bridge of JavaScript
    // Commands go out as JSON, what happens comes back through poll in the order it happened, like it does with the native SDK
    internal sealed class WebGLBackend : IBackend
    {
        sealed class Pending
        {
            public Action<AnsekaiResult> done;
            public bool bytes;
        }

        readonly IWebBridge bridge_;
        readonly Dictionary<int, Pending> pending_ = new Dictionary<int, Pending>();
        readonly Dictionary<int, Action<RealtimeChange>> changes_ = new Dictionary<int, Action<RealtimeChange>>();
        readonly Dictionary<ulong, int> subscriptions_ = new Dictionary<ulong, int>();
        readonly Dictionary<int, Action<RoomEvent>> rooms_ = new Dictionary<int, Action<RoomEvent>>();
        readonly List<Action<AnsekaiResult>> not_started_ = new List<Action<AnsekaiResult>>();
        readonly string version_;
        Action<SessionChange> session_listener_;
        Action<string> assigned_listener_;
        bool closed_;

        // One bridge serves the page, so the clients that come after each other never share a number: a late answer of one that closed is nobody's
        static int next_token_;

        public WebGLBackend(IWebBridge bridge, AnsekaiOptions options)
        {
            if (string.IsNullOrEmpty(options.url) || string.IsNullOrEmpty(options.game_key))
            {
                throw new ArgumentException("the url and the game key are needed");
            }

            bridge_ = bridge;

            var started = ask("start", JsonValue.make_object().set("url", options.url).set("gameKey", options.game_key).set("timeoutMs", options.timeout_ms).set("memoryOnly", options.memory_only));

            version_ = started["version"].as_string("web");
        }

        public string version()
        {
            return version_;
        }

        // A command and its answer as JSON, a null JSON when there is none
        JsonValue ask(string name, JsonValue args = null)
        {
            string answer = bridge_.command(name, (args ?? JsonValue.make_object()).to_json());

            return answer == null ? JsonValue.kNull : JsonValue.parse(answer);
        }

        // Register the callback of the game under a token, the command names the token, an answer comes back with it
        int begin(Action<AnsekaiResult> done, bool bytes)
        {
            int token = ++next_token_;

            pending_[token] = new Pending { done = done, bytes = bytes };

            return token;
        }

        public ulong call(string method, string params_json, Action<AnsekaiResult> done)
        {
            // The parameters of a call are a JSON object, a call that can't start tells so in the next poll like it does with the native SDK
            JsonValue parameters = null;

            if (params_json != null)
            {
                parameters = JsonValue.try_parse(params_json);

                if (parameters == null || parameters.kind != JsonKind.Object)
                {
                    not_started_.Add(done);

                    return 0;
                }
            }

            int token = begin(done, false);

            ask("call", JsonValue.make_object().set("token", token).set("method", method).set("params", parameters ?? JsonValue.make_object()));

            return (ulong)token;
        }

        public void cancel(ulong request)
        {
            ask("cancel", JsonValue.make_object().set("token", (double)request));
        }

        public int poll()
        {
            int ran = 0;

            if (not_started_.Count > 0)
            {
                var failed = not_started_.ToArray();

                not_started_.Clear();

                foreach (var done in failed)
                {
                    if (closed_)
                    {
                        return ran;
                    }

                    run(() => done(new AnsekaiResult(0, 0, ErrorCodes.kCannotStart, 0, "null", "")));
                    ran++;
                }
            }

            if (closed_)
            {
                return ran;
            }

            var batch = ask("poll")["events"];

            // Any callback may close the client, what waits behind it is dropped then
            foreach (var item in batch.items())
            {
                if (closed_)
                {
                    return ran;
                }

                dispatch(item);
                ran++;
            }

            return ran;
        }

        void dispatch(JsonValue item)
        {
            switch (item["t"].as_string())
            {
                case "result":
                    finish(item);
                    break;
                case "session":
                    if (session_listener_ != null)
                    {
                        var change = new SessionChange((SessionReason)item["reason"].as_long(), Player.from_json(item["player"]), item["error"].as_string());

                        run(() => session_listener_(change));
                    }

                    break;
                case "change":
                    if (changes_.TryGetValue((int)item["token"].as_long(), out var heard))
                    {
                        var change = new RealtimeChange((ulong)item["subscription"].as_long(), item["path"].as_string() ?? "", JsonValue.try_parse(item["value"].as_string() ?? "null") ?? JsonValue.kNull,
                                                        item["deleted"].as_bool(), item["revision"].as_long());

                        run(() => heard(change));
                    }

                    break;
                case "room":
                    if (rooms_.TryGetValue((int)item["handle"].as_long(), out var room))
                    {
                        var data = JsonValue.try_parse(item["data"].as_string() ?? "null") ?? JsonValue.kNull;
                        var change = new RoomEvent((ulong)item["handle"].as_long(), (RoomEventType)item["type"].as_long(), data, item["error"].as_string());

                        run(() => room(change));
                    }

                    break;
                case "assigned":
                    if (assigned_listener_ != null)
                    {
                        string room_json = item["room"].as_string();
                        var listener = assigned_listener_;

                        run(() => listener(room_json));
                    }

                    break;
            }
        }

        void finish(JsonValue item)
        {
            int token = (int)item["token"].as_long();

            if (!pending_.TryGetValue(token, out var waiting))
            {
                return;
            }

            pending_.Remove(token);

            string error = item["error"].as_string();
            byte[] bytes = null;

            // The bytes of a download wait in the bridge, one that failed has none
            if (waiting.bytes && error == null)
            {
                bytes = bridge_.take(token) ?? new byte[0];
            }

            var result = new AnsekaiResult((ulong)token, (int)item["status"].as_long(), error, (int)item["retryAfter"].as_long(), waiting.bytes ? "null" : item["body"].as_string("null"),
                                           item["protocol"].as_string(""), bytes);

            run(() => waiting.done(result));
        }

        // An exception of the game must not stop the others that wait in the same poll
        static void run(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                AnsekaiLog.on_error("a callback of Ansekai threw: " + error);
            }
        }

        public string protocol(string module)
        {
            return ask("protocol", JsonValue.make_object().set("module", module))["value"].as_string("");
        }

        public void set_session_listener(Action<SessionChange> listener)
        {
            session_listener_ = listener;
        }

        public string player_json()
        {
            var player = ask("player")["player"];

            return player.is_null ? null : player.to_json();
        }

        public ulong subscribe(string path, Action<RealtimeChange> listener)
        {
            int token = ++next_token_;
            ulong id = (ulong)ask("subscribe", JsonValue.make_object().set("token", token).set("path", path))["id"].as_long();

            changes_[token] = listener;
            subscriptions_[id] = token;

            return id;
        }

        public void unsubscribe(ulong subscription)
        {
            if (subscriptions_.TryGetValue(subscription, out int token))
            {
                changes_.Remove(token);
                subscriptions_.Remove(subscription);
            }

            ask("unsubscribe", JsonValue.make_object().set("id", (double)subscription));
        }

        // A file goes up from memory: the bytes cross first, then the command names them by token
        public ulong upload(byte[] data, string options_json, Action<AnsekaiResult> done)
        {
            int token = begin(done, false);

            bridge_.put(token, data);
            ask("upload", JsonValue.make_object().set("token", token).set("options", JsonValue.parse(options_json)));

            return (ulong)token;
        }

        // A browser has no disk to read from or write to
        public ulong upload_file(string path, string options_json, Action<AnsekaiResult> done)
        {
            return unsupported(done);
        }

        public ulong download_file(string file_id, string path, Action<AnsekaiResult> done)
        {
            return unsupported(done);
        }

        ulong unsupported(Action<AnsekaiResult> done)
        {
            int token = begin(done, false);

            ask("unsupported", JsonValue.make_object().set("token", token));

            return (ulong)token;
        }

        public ulong download(string file_id, ulong offset, ulong length, Action<AnsekaiResult> done)
        {
            int token = begin(done, true);

            ask("download", JsonValue.make_object().set("token", token).set("id", file_id).set("offset", (double)offset).set("length", (double)length));

            return (ulong)token;
        }

        // A download counts its pieces of a megabyte, an upload is one request and moves when it ends
        public bool transfer_progress(ulong request, out ulong done, out ulong total)
        {
            var state = ask("progress", JsonValue.make_object().set("token", (double)request));

            done = (ulong)state["done"].as_long();
            total = (ulong)state["total"].as_long();

            return state["running"].as_bool();
        }

        public void cancel_transfer(ulong request)
        {
            cancel(request);
        }

        public ulong content(string language, Action<AnsekaiResult> done)
        {
            int token = begin(done, false);

            ask("content", JsonValue.make_object().set("token", token).set("language", language));

            return (ulong)token;
        }

        public ulong match(string template_name, string region, Action<AnsekaiResult> done)
        {
            int token = begin(done, false);

            ask("match", JsonValue.make_object().set("token", token).set("template", template_name).set("region", region));

            return (ulong)token;
        }

        public void cancel_match()
        {
            ask("cancel_match");
        }

        public void set_assigned_listener(Action<string> listener)
        {
            assigned_listener_ = listener;
            ask("assigned", JsonValue.make_object().set("token", ++next_token_).set("on", listener != null));
        }

        public ulong join(string room_id, bool binary, Action<RoomEvent> listener)
        {
            if (string.IsNullOrEmpty(room_id))
            {
                return 0;
            }

            int token = ++next_token_;
            int handle = (int)ask("join", JsonValue.make_object().set("token", token).set("roomId", room_id).set("binary", binary))["handle"].as_long();

            rooms_[handle] = listener;

            return (ulong)handle;
        }

        public ulong room_send(ulong room, string message_json, Action<AnsekaiResult> done)
        {
            int token = begin(done, false);

            ask("room_send", JsonValue.make_object().set("token", token).set("handle", (double)room).set("message", JsonValue.parse(message_json)));

            return (ulong)token;
        }

        public bool room_input(ulong room, string message_json)
        {
            return ask("room_input", JsonValue.make_object().set("handle", (double)room).set("message", JsonValue.parse(message_json)))["ok"].as_bool();
        }

        public void room_leave(ulong room)
        {
            rooms_.Remove((int)room);
            ask("room_leave", JsonValue.make_object().set("handle", (double)room));
        }

        public string room_protocol(ulong room)
        {
            return ask("room_protocol", JsonValue.make_object().set("handle", (double)room))["value"].as_string();
        }

        public double room_time(ulong room)
        {
            return ask("room_time", JsonValue.make_object().set("handle", (double)room))["value"].as_number();
        }

        public double room_ping(ulong room)
        {
            return ask("room_ping", JsonValue.make_object().set("handle", (double)room))["value"].as_number(-1);
        }

        public double room_render_time(ulong room, double delay)
        {
            return ask("room_render_time", JsonValue.make_object().set("handle", (double)room).set("delay", delay))["value"].as_number();
        }

        public string room_state_json(ulong room)
        {
            var state = ask("room_state", JsonValue.make_object().set("handle", (double)room))["state"];

            return state.is_null ? null : state.to_json();
        }

        // Synced objects through the Web SDK, in the binary format of rooms; places go as arrays of numbers
        static JsonValue numbers(params float[] values)
        {
            var array = JsonValue.make_array();

            foreach (float value in values)
            {
                array.add(JsonValue.of(value));
            }

            return array;
        }

        public ulong sync_spawn(ulong room, SyncOptions options, Action<AnsekaiResult> done)
        {
            int token = begin(done, false);
            var shape = JsonValue.make_object()
                .set("kind", options.shape == SyncShape.Sphere ? "sphere" : options.shape == SyncShape.Box ? "box" : "capsule")
                .set("radius", options.radius)
                .set("height", options.height)
                .set("size", numbers(options.box.x, options.box.y, options.box.z))
                .set("center", numbers(options.center.x, options.center.y, options.center.z));
            var made = JsonValue.make_object()
                .set("prefab", options.prefab ?? "")
                .set("shape", shape)
                .set("maxSpeed", options.max_speed)
                .set("step", options.step)
                .set("skin", options.skin)
                .set("position", numbers(options.position.x, options.position.y, options.position.z))
                .set("rotation", numbers(options.rotation.x, options.rotation.y, options.rotation.z, options.rotation.w));

            if (options.data != null)
            {
                made.set("data", options.data);
            }

            ask("sync_spawn", JsonValue.make_object().set("token", token).set("handle", (double)room).set("options", made));

            return (ulong)token;
        }

        public ulong sync_despawn(ulong room, uint sync_object, Action<AnsekaiResult> done)
        {
            int token = begin(done, false);

            ask("sync_despawn", JsonValue.make_object().set("token", token).set("handle", (double)room).set("object", (double)sync_object));

            return (ulong)token;
        }

        public bool sync_move(ulong room, uint sync_object, in SyncPose pose)
        {
            return ask("sync_move", JsonValue.make_object()
                .set("handle", (double)room)
                .set("object", (double)sync_object)
                .set("position", numbers(pose.position.x, pose.position.y, pose.position.z))
                .set("rotation", numbers(pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w))
                .set("velocity", numbers(pose.velocity.x, pose.velocity.y, pose.velocity.z)))["ok"].as_bool();
        }

        public bool sync_sample(ulong room, uint sync_object, double time, out SyncPose pose)
        {
            var found = ask("sync_sample", JsonValue.make_object().set("handle", (double)room).set("object", (double)sync_object).set("time", time))["pose"];

            pose = found.kind == JsonKind.Object ? SyncPose.from_json(found) : default;
            return found.kind == JsonKind.Object;
        }

        public event Action closed;

        public bool is_closed() => closed_;

        public void Dispose()
        {
            if (closed_)
            {
                return;
            }

            closed_ = true;
            ask("close");
            pending_.Clear();
            changes_.Clear();
            subscriptions_.Clear();
            rooms_.Clear();
            not_started_.Clear();
            closed?.Invoke();
        }
    }
}
