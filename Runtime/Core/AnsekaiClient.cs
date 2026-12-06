using System;

namespace ansekai
{
    // A client of one game: calls never block, their callbacks run inside poll, on the thread that polls
    public sealed class AnsekaiClient : IDisposable
    {
        readonly IBackend backend_;

        public AnsekaiClient(AnsekaiOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            backend_ = new NativeBackend(options, SdkInfo.kName);
            auth = new Auth(backend_);
            data = new Data(backend_);
            realtime = new Realtime(backend_);
            cache = new Cache(backend_);
            plugins = new Plugins(backend_);
            storage = new Storage(backend_);
            rooms = new Rooms(backend_);
            backend_.set_session_listener(auth.raise);
        }

        // Accounts and guests
        public Auth auth { get; }

        // The saves of the signed in player
        public Data data { get; }

        // Values that a whole game shares, and the changes of them
        public Realtime realtime { get; }

        // Values that go away: counters, locks, what a server shares for a while
        public Cache cache { get; }

        // Code of the game that runs on the server
        public Plugins plugins { get; }

        // Files of the signed in player
        public Storage storage { get; }

        // Matches, lobbies and worlds that code of the game runs on a server
        public Rooms rooms { get; }

        // The version of the SDK inside, like "1.0.2"
        public string version => backend_.version();

        // Call any method of a module, like "data.set" with {"key":"level","value":3}
        // It returns the id to cancel the call with, or 0 when it can't start, done then runs with "cannot_start" in the next poll
        public ulong call(string method, string params_json, Action<AnsekaiResult> done)
        {
            if (method == null)
            {
                throw new ArgumentNullException(nameof(method));
            }

            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }

            return backend_.call(method, params_json, done);
        }

        // Stop a call by its id, its callback runs with "aborted"
        public void cancel(ulong request)
        {
            backend_.cancel(request);
        }

        // Run the callbacks of what ended, once a frame is enough, it returns how many ran
        public int poll()
        {
            return backend_.poll();
        }

        // The connection the calls of a module use now: "http", "websocket", "webtransport", "tcp" or "udp"
        public string protocol(string module)
        {
            return backend_.protocol(module);
        }

        public void Dispose()
        {
            backend_.Dispose();
        }
    }
}
