using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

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

        // Kept in a field so the garbage collector never frees the delegate native code calls
        static readonly Native.ResultCallback callback_ = on_result;
        static readonly Native.SessionCallback session_callback_ = on_session;
        static readonly Native.ChangeCallback change_callback_ = on_change;

        readonly HashSet<long> tokens_ = new HashSet<long>();
        readonly Dictionary<ulong, long> subscriptions_ = new Dictionary<ulong, long>();
        readonly List<Action<AnsekaiResult>> not_started_ = new List<Action<AnsekaiResult>>();
        IntPtr client_;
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
            native.storage_path = Utf8.alloc(options.storage_path);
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

            foreach (var done in failed)
            {
                run(done, new AnsekaiResult(0, 0, "cannot_start", 0, "null", ""));
            }

            return failed.Length + (client_ == IntPtr.Zero ? 0 : Native.ansekai_poll(client_));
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

        public void Dispose()
        {
            if (client_ == IntPtr.Zero)
            {
                return;
            }

            // Waiting calls are dropped without their callbacks, so what they held goes too
            Native.ansekai_destroy(client_);
            client_ = IntPtr.Zero;

            lock (lock_)
            {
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
            }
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
            int size = (int)(ulong)native.body_size;
            byte[] bytes = null;

            // Every string and every byte is valid until this callback returns, so they are copied here
            if (pending.bytes && native.body != IntPtr.Zero)
            {
                bytes = new byte[size];
                Marshal.Copy(native.body, bytes, 0, size);
            }

            run(pending.done, new AnsekaiResult(native.request, native.status, Utf8.read(native.error), native.retry_after,
                                                pending.bytes ? "null" : Utf8.read(native.body, size) ?? "null", Utf8.read(native.protocol) ?? "", bytes));
        }
    }
}
