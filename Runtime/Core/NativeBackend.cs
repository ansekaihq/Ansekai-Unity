// A WebGL build has no native library, the Web SDK behind WebGLBackend takes its place
#if !(UNITY_WEBGL && !UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AOT;

namespace ansekai
{
    // The native SDK behind the client: every callback of it comes through poll, on the thread that polls
    internal sealed class NativeBackend : IBackend
    {
        // Native code gets a number and gives it back, the callback of the game stays here: native code never holds a managed object
        static readonly Dictionary<long, Pending> pending_ = new Dictionary<long, Pending>();
        static readonly object lock_ = new object();
        static long next_token_;
        static readonly Dictionary<long, Action<SessionChange>> session_listeners_ = new Dictionary<long, Action<SessionChange>>();
        static readonly Dictionary<long, Action<RealtimeChange>> change_listeners_ = new Dictionary<long, Action<RealtimeChange>>();
        static readonly Dictionary<long, Action<RoomEvent>> room_listeners_ = new Dictionary<long, Action<RoomEvent>>();
        static readonly Dictionary<long, Action<string>> assigned_listeners_ = new Dictionary<long, Action<string>>();

        // Every client that is open, so a run of the editor that ends without closing one doesn't leave it to the next
        static readonly HashSet<NativeBackend> open_ = new HashSet<NativeBackend>();

        // Kept in a field so the garbage collector never frees the delegate native code calls
        static readonly Native.ResultCallback callback_ = on_result;
        static readonly Native.SessionCallback session_callback_ = on_session;
        static readonly Native.ChangeCallback change_callback_ = on_change;
        static readonly Native.RoomCallback room_callback_ = on_room_event;
        static readonly Native.AssignedCallback assigned_callback_ = on_assigned;

        readonly HashSet<long> tokens_ = new HashSet<long>();
        readonly Dictionary<ulong, long> subscriptions_ = new Dictionary<ulong, long>();
        readonly Dictionary<ulong, long> rooms_ = new Dictionary<ulong, long>();
        long assigned_token_;
        readonly List<Action<AnsekaiResult>> not_started_ = new List<Action<AnsekaiResult>>();
        IntPtr client_;
        int polling_;
        IntPtr ending_; // Closed by a callback of its own poll, it goes when the poll is over
        long session_token_;

        public NativeBackend(AnsekaiOptions options, string sdk)
        {
            var native = new Native.Options();

            Native.ansekai_options_init(ref native);
            native.timeout_ms = options.timeout_ms;
            native.threads = options.threads;
            native.insecure_tls = options.insecure_tls ? 1 : 0;
            native.url = Utf8.alloc(options.url);
            native.game_key = Utf8.alloc(options.game_key);
            native.storage_path = Utf8.alloc(options.memory_only ? null : options.storage_path);
            native.ca_pem = Utf8.alloc(options.ca_pem);
            native.sdk = Utf8.alloc(sdk);

            // The SDK copies them while it makes the client
            try
            {
                client_ = Native.ansekai_create(ref native);
            }
            finally
            {
                Utf8.free(native.url);
                Utf8.free(native.game_key);
                Utf8.free(native.storage_path);
                Utf8.free(native.ca_pem);
                Utf8.free(native.sdk);
            }

            if (client_ == IntPtr.Zero)
            {
                throw new ArgumentException("the url and the game key are needed");
            }

            lock (lock_)
            {
                open_.Add(this);
            }
        }

        // Close every client still open: Enter Play Mode without a domain reload keeps the statics, and a client the last run left open would still hold its threads and its callbacks
        internal static void close_all()
        {
            List<NativeBackend> left;

            lock (lock_)
            {
                left = new List<NativeBackend>(open_);
            }

            foreach (var backend in left)
            {
                backend.Dispose();
            }
        }

        public static string native_version()
        {
            return Utf8.read(Native.ansekai_version());
        }

        public string version()
        {
            return native_version();
        }

        // What a call waits for: the callback of the game, and whether the answer is bytes that must be copied out whole
        sealed class Pending
        {
            public Action<AnsekaiResult> done;
            public bool bytes;
        }

        // Register the callback of the game under a token, start the call with the token, and when it can't start give the game its failure in the next poll
        ulong begin(Action<AnsekaiResult> done, bool bytes, Func<IntPtr, ulong> start)
        {
            long token;

            lock (lock_)
            {
                token = ++next_token_;
                pending_[token] = new Pending { done = done, bytes = bytes };
                tokens_.Add(token);
            }

            ulong request = start((IntPtr)token);

            if (request == 0)
            {
                lock (lock_)
                {
                    pending_.Remove(token);
                    tokens_.Remove(token);
                    not_started_.Add(done);
                }
            }

            return request;
        }

        public ulong call(string method, string params_json, Action<AnsekaiResult> done)
        {
            return with_text(method, params_json, (name, parameters) => begin(done, false, user => Native.ansekai_call(client_, name, parameters, callback_, user)));
        }

        public ulong upload(byte[] data, string options_json, Action<AnsekaiResult> done)
        {
            return with_text(options_json, null, (options, unused) => begin(done, false, user => Native.ansekai_upload(client_, data, (UIntPtr)(ulong)data.Length, options, callback_, user)));
        }

        public ulong upload_file(string path, string options_json, Action<AnsekaiResult> done)
        {
            return with_text(path, options_json, (file, options) => begin(done, false, user => Native.ansekai_upload_file(client_, file, options, callback_, user)));
        }

        public ulong download(string file_id, ulong offset, ulong length, Action<AnsekaiResult> done)
        {
            return with_text(file_id, null, (id, unused) => begin(done, true, user => Native.ansekai_download(client_, id, offset, length, callback_, user)));
        }

        public ulong download_file(string file_id, string path, Action<AnsekaiResult> done)
        {
            return with_text(file_id, path, (id, file) => begin(done, false, user => Native.ansekai_download_file(client_, id, file, callback_, user)));
        }

        public bool transfer_progress(ulong request, out ulong done, out ulong total)
        {
            return Native.ansekai_transfer_progress(client_, request, out done, out total) != 0;
        }

        public void cancel_transfer(ulong request)
        {
            Native.ansekai_cancel_transfer(client_, request);
        }

        // Two texts for the native side, freed when the call returned: the SDK copies what it keeps
        static ulong with_text(string first, string second, Func<IntPtr, IntPtr, ulong> start)
        {
            IntPtr a = Utf8.alloc(first);
            IntPtr b = Utf8.alloc(second);

            try
            {
                return start(a, b);
            }
            finally
            {
                Utf8.free(a);
                Utf8.free(b);
            }
        }

        public void cancel(ulong request)
        {
            Native.ansekai_cancel(client_, request);
        }

        public int poll()
        {
            Action<AnsekaiResult>[] failed;

            lock (lock_)
            {
                failed = not_started_.ToArray();
                not_started_.Clear();
            }

            int ran = 0;

            // Any of them may close the client, what waits behind it is dropped then
            foreach (var done in failed)
            {
                if (client_ == IntPtr.Zero)
                {
                    return ran;
                }

                run(done, new AnsekaiResult(0, 0, "cannot_start", 0, "null", ""));
                ran++;
            }

            if (client_ == IntPtr.Zero)
            {
                return ran;
            }

            polling_++;

            try
            {
                return ran + Native.ansekai_poll(client_);
            }
            finally
            {
                polling_--;

                if (polling_ == 0 && ending_ != IntPtr.Zero)
                {
                    Native.ansekai_destroy(ending_);
                    ending_ = IntPtr.Zero;
                }
            }
        }

        public string protocol(string module)
        {
            IntPtr name = Utf8.alloc(module);

            try
            {
                return Utf8.read(Native.ansekai_protocol(client_, name)) ?? "";
            }
            finally
            {
                Utf8.free(name);
            }
        }

        public ulong content(string language, Action<AnsekaiResult> done)
        {
            return with_text(language, null, (asked, unused) => begin(done, false, user => Native.ansekai_content(client_, asked, callback_, user)));
        }

        public ulong match(string template_name, string region, Action<AnsekaiResult> done)
        {
            return with_text(template_name, region, (name, where) => begin(done, false, user => Native.ansekai_match(client_, name, where, callback_, user)));
        }

        public void cancel_match()
        {
            Native.ansekai_cancel_match(client_);
        }

        public void set_assigned_listener(Action<string> listener)
        {
            lock (lock_)
            {
                if (assigned_token_ != 0)
                {
                    assigned_listeners_.Remove(assigned_token_);
                    assigned_token_ = 0;
                }

                if (listener != null)
                {
                    assigned_token_ = ++next_token_;
                    assigned_listeners_[assigned_token_] = listener;
                }
            }

            Native.ansekai_on_assigned(client_, listener == null ? null : assigned_callback_, (IntPtr)assigned_token_);
        }

        public ulong join(string room_id, bool binary, Action<RoomEvent> listener)
        {
            long token;

            lock (lock_)
            {
                token = ++next_token_;
                room_listeners_[token] = listener;
            }

            IntPtr id = Utf8.alloc(room_id);
            ulong handle;

            try
            {
                handle = Native.ansekai_join(client_, id, binary ? 1 : 0, room_callback_, (IntPtr)token);
            }
            finally
            {
                Utf8.free(id);
            }

            lock (lock_)
            {
                if (handle == 0)
                {
                    room_listeners_.Remove(token);
                }
                else
                {
                    rooms_[handle] = token;
                }
            }

            return handle;
        }

        public ulong room_send(ulong room, string message_json, Action<AnsekaiResult> done)
        {
            return with_text(message_json, null, (message, unused) => begin(done, false, user => Native.ansekai_room_send(client_, room, message, callback_, user)));
        }

        public bool room_input(ulong room, string message_json)
        {
            return with_text(message_json, null, (message, unused) => (ulong)Native.ansekai_room_input(client_, room, message)) != 0;
        }

        public void room_leave(ulong room)
        {
            lock (lock_)
            {
                if (rooms_.TryGetValue(room, out long token))
                {
                    room_listeners_.Remove(token);
                    rooms_.Remove(room);
                }
            }

            Native.ansekai_room_leave(client_, room);
        }

        public string room_protocol(ulong room)
        {
            return Utf8.read(Native.ansekai_room_protocol(client_, room));
        }

        public double room_time(ulong room)
        {
            return Native.ansekai_room_time(client_, room);
        }

        public double room_ping(ulong room)
        {
            return Native.ansekai_room_ping(client_, room);
        }

        public double room_render_time(ulong room, double delay)
        {
            return Native.ansekai_room_render_time(client_, room, delay);
        }

        public string room_state_json(ulong room)
        {
            long size = (long)(ulong)Native.ansekai_room_state(client_, room, IntPtr.Zero, UIntPtr.Zero);

            if (size == 0)
            {
                return null;
            }

            IntPtr buffer = Marshal.AllocCoTaskMem((int)size);

            try
            {
                Native.ansekai_room_state(client_, room, buffer, (UIntPtr)(ulong)size);

                return Utf8.read(buffer);
            }
            finally
            {
                Marshal.FreeCoTaskMem(buffer);
            }
        }

        public ulong sync_spawn(ulong room, SyncOptions options, Action<AnsekaiResult> done)
        {
            var native = new Native.SyncOptions();

            Native.ansekai_sync_options_init(ref native);
            native.shape = (int)options.shape;
            native.radius = options.radius;
            native.height = options.height;
            native.box_x = options.box.x;
            native.box_y = options.box.y;
            native.box_z = options.box.z;
            native.center_x = options.center.x;
            native.center_y = options.center.y;
            native.center_z = options.center.z;
            native.max_speed = options.max_speed;
            native.step = options.step;
            native.skin = options.skin;
            native.position_x = options.position.x;
            native.position_y = options.position.y;
            native.position_z = options.position.z;
            native.rotation_x = options.rotation.x;
            native.rotation_y = options.rotation.y;
            native.rotation_z = options.rotation.z;
            native.rotation_w = options.rotation.w;

            return with_text(options.prefab, options.data?.to_json(), (prefab, data) =>
            {
                native.prefab = prefab;
                native.data = data;

                return begin(done, false, user => Native.ansekai_sync_spawn(client_, room, ref native, callback_, user));
            });
        }

        public ulong sync_despawn(ulong room, uint sync_object, Action<AnsekaiResult> done)
        {
            return begin(done, false, user => Native.ansekai_sync_despawn(client_, room, sync_object, callback_, user));
        }

        // Every frame for every object, the arrays are kept so a move makes no garbage; poll and these run on one thread
        readonly float[] position_ = new float[3];
        readonly float[] rotation_ = new float[4];
        readonly float[] velocity_ = new float[3];

        public bool sync_move(ulong room, uint sync_object, in SyncPose pose)
        {
            position_[0] = pose.position.x;
            position_[1] = pose.position.y;
            position_[2] = pose.position.z;
            rotation_[0] = pose.rotation.x;
            rotation_[1] = pose.rotation.y;
            rotation_[2] = pose.rotation.z;
            rotation_[3] = pose.rotation.w;
            velocity_[0] = pose.velocity.x;
            velocity_[1] = pose.velocity.y;
            velocity_[2] = pose.velocity.z;

            return Native.ansekai_sync_move(client_, room, sync_object, position_, rotation_, velocity_) != 0;
        }

        public bool sync_sample(ulong room, uint sync_object, double time, out SyncPose pose)
        {
            if (Native.ansekai_sync_sample(client_, room, sync_object, time, position_, rotation_, velocity_) == 0)
            {
                pose = default;
                return false;
            }

            pose = new SyncPose(new Vec3(position_[0], position_[1], position_[2]), new Quat(rotation_[0], rotation_[1], rotation_[2], rotation_[3]), new Vec3(velocity_[0], velocity_[1], velocity_[2]));
            return true;
        }

        public ulong subscribe(string path, Action<RealtimeChange> listener)
        {
            long token;

            lock (lock_)
            {
                token = ++next_token_;
                change_listeners_[token] = listener;
            }

            IntPtr name = Utf8.alloc(path);
            ulong subscription;

            try
            {
                subscription = Native.ansekai_subscribe(client_, name, change_callback_, (IntPtr)token);
            }
            finally
            {
                Utf8.free(name);
            }

            lock (lock_)
            {
                if (subscription == 0)
                {
                    change_listeners_.Remove(token);
                }
                else
                {
                    subscriptions_[subscription] = token;
                }
            }

            return subscription;
        }

        public void unsubscribe(ulong subscription)
        {
            lock (lock_)
            {
                if (subscriptions_.TryGetValue(subscription, out long token))
                {
                    change_listeners_.Remove(token);
                    subscriptions_.Remove(subscription);
                }
            }

            Native.ansekai_unsubscribe(client_, subscription);
        }

        public void set_session_listener(Action<SessionChange> listener)
        {
            lock (lock_)
            {
                if (session_token_ != 0)
                {
                    session_listeners_.Remove(session_token_);
                    session_token_ = 0;
                }

                if (listener != null)
                {
                    session_token_ = ++next_token_;
                    session_listeners_[session_token_] = listener;
                }
            }

            Native.ansekai_on_session(client_, listener == null ? null : session_callback_, (IntPtr)session_token_);
        }

        public string player_json()
        {
            // The size the whole text needs, with its zero, 0 when nobody is signed in
            long size = (long)(ulong)Native.ansekai_player(client_, IntPtr.Zero, UIntPtr.Zero);

            if (size == 0)
            {
                return null;
            }

            IntPtr buffer = Marshal.AllocCoTaskMem((int)size);

            try
            {
                Native.ansekai_player(client_, buffer, (UIntPtr)(ulong)size);

                return Utf8.read(buffer);
            }
            finally
            {
                Marshal.FreeCoTaskMem(buffer);
            }
        }

        public event Action closed;

        public bool is_closed() => client_ == IntPtr.Zero;

        public void Dispose()
        {
            if (client_ == IntPtr.Zero)
            {
                return;
            }

            // Waiting calls are dropped without their callbacks, so what they held goes too
            if (polling_ > 0)
            {
                ending_ = client_;
            }
            else
            {
                Native.ansekai_destroy(client_);
            }

            client_ = IntPtr.Zero;

            lock (lock_)
            {
                open_.Remove(this);

                foreach (long token in tokens_)
                {
                    pending_.Remove(token);
                }

                tokens_.Clear();
                not_started_.Clear();
                session_listeners_.Remove(session_token_);
                session_token_ = 0;

                foreach (long token in subscriptions_.Values)
                {
                    change_listeners_.Remove(token);
                }

                subscriptions_.Clear();

                foreach (long token in rooms_.Values)
                {
                    room_listeners_.Remove(token);
                }

                rooms_.Clear();
                assigned_listeners_.Remove(assigned_token_);
                assigned_token_ = 0;
            }

            closed?.Invoke();
        }

        // An exception must never go through the frames of native code
        static void run(Action<AnsekaiResult> done, AnsekaiResult result)
        {
            try
            {
                done(result);
            }
            catch (Exception error)
            {
                AnsekaiLog.on_error("a callback of Ansekai threw: " + error);
            }
        }

        [MonoPInvokeCallback(typeof(Native.RoomCallback))]
        static void on_room_event(IntPtr user, IntPtr room_event)
        {
            Action<RoomEvent> listener;

            lock (lock_)
            {
                if (!room_listeners_.TryGetValue((long)user, out listener))
                {
                    return;
                }
            }

            var native = Marshal.PtrToStructure<Native.RoomEventData>(room_event);

            try
            {
                listener(new RoomEvent(native.room, (RoomEventType)native.type, JsonValue.try_parse(Utf8.read(native.data) ?? "null") ?? JsonValue.kNull, Utf8.read(native.error)));
            }
            catch (Exception error)
            {
                AnsekaiLog.on_error("a callback of Ansekai threw: " + error);
            }
        }

        [MonoPInvokeCallback(typeof(Native.AssignedCallback))]
        static void on_assigned(IntPtr user, IntPtr room)
        {
            Action<string> listener;

            lock (lock_)
            {
                if (!assigned_listeners_.TryGetValue((long)user, out listener))
                {
                    return;
                }
            }

            try
            {
                listener(Utf8.read(room));
            }
            catch (Exception error)
            {
                AnsekaiLog.on_error("a callback of Ansekai threw: " + error);
            }
        }

        [MonoPInvokeCallback(typeof(Native.ChangeCallback))]
        static void on_change(IntPtr user, IntPtr change)
        {
            Action<RealtimeChange> listener;

            lock (lock_)
            {
                if (!change_listeners_.TryGetValue((long)user, out listener))
                {
                    return;
                }
            }

            var native = Marshal.PtrToStructure<Native.Change>(change);

            try
            {
                listener(new RealtimeChange(native.subscription, Utf8.read(native.path) ?? "", JsonValue.try_parse(Utf8.read(native.value) ?? "null") ?? JsonValue.kNull,
                                            native.deleted != 0, native.revision));
            }
            catch (Exception error)
            {
                AnsekaiLog.on_error("a callback of Ansekai threw: " + error);
            }
        }

        [MonoPInvokeCallback(typeof(Native.SessionCallback))]
        static void on_session(IntPtr user, IntPtr change)
        {
            Action<SessionChange> listener;

            lock (lock_)
            {
                if (!session_listeners_.TryGetValue((long)user, out listener))
                {
                    return;
                }
            }

            var native = Marshal.PtrToStructure<Native.SessionChange>(change);
            var player = Utf8.read(native.player);

            try
            {
                listener(new SessionChange((SessionReason)native.reason, player == null ? null : Player.from_json(JsonValue.try_parse(player)), Utf8.read(native.error)));
            }
            catch (Exception error)
            {
                AnsekaiLog.on_error("a callback of Ansekai threw: " + error);
            }
        }

        [MonoPInvokeCallback(typeof(Native.ResultCallback))]
        static void on_result(IntPtr user, IntPtr result)
        {
            long token = (long)user;
            Pending pending;

            lock (lock_)
            {
                if (!pending_.TryGetValue(token, out pending))
                {
                    return;
                }

                pending_.Remove(token);
            }

            var native = Marshal.PtrToStructure<Native.Result>(result);
            AnsekaiResult answer;

            // Every string and every byte is valid until this callback returns, so they are copied here
            try
            {
                int size = checked((int)(ulong)native.body_size);
                byte[] bytes = null;

                if (pending.bytes && native.body != IntPtr.Zero)
                {
                    bytes = new byte[size];
                    Marshal.Copy(native.body, bytes, 0, size);
                }

                answer = new AnsekaiResult(native.request, native.status, Utf8.read(native.error), native.retry_after,
                                           pending.bytes ? "null" : Utf8.read(native.body, size) ?? "null", Utf8.read(native.protocol) ?? "", bytes);
            }
            catch (Exception error) when (error is OverflowException || error is OutOfMemoryException)
            {
                // An array of C# holds 2 GB and a device may have no room for less, a file this big goes to the disk
                answer = new AnsekaiResult(native.request, 0, ErrorCodes.kOutOfMemory, 0, "null", "");
            }

            run(pending.done, answer);
        }
    }
}
#endif
