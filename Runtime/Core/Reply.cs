using System;
using System.Threading;
using System.Threading.Tasks;

namespace ansekai
{
    // How a call of a module ended: the raw result, and value, what the answer holds read into its own type, default when the call failed
    public sealed class Reply<T>
    {
        public readonly AnsekaiResult result;
        public readonly T value;

        public Reply(AnsekaiResult result, T value)
        {
            this.result = result;
            this.value = value;
        }

        public bool ok => result.ok;

        public string error => result.error;

        // A key, a path or a file that isn't there: not a failure of the call, the game asked for something missing
        public bool not_found => result.error == ErrorCodes.kKeyNotFound || result.error == ErrorCodes.kPathNotFound || result.error == ErrorCodes.kFileNotFound;
    }

    // What every module does with a call: send it, read the answer into its type, give the game a Reply
    internal static class Calls
    {
        public static ulong send<T>(IBackend backend, string method, JsonValue parameters, Func<JsonValue, T> read, Action<Reply<T>> done)
        {
            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }

            return backend.call(method, parameters?.to_json(), answer =>
            {
                // An answer that is no JSON, or has not what was asked, is the failure of the server and not an exception of the game
                T value = default;

                if (answer.ok)
                {
                    var json = JsonValue.try_parse(answer.body);

                    value = json == null ? default : read(json);
                }

                done(new Reply<T>(answer, value));
            });
        }

        // A call as a Task: it completes in poll, on the thread that polls, with the same result the callback would get
        // A token cancelled before the call throws OperationCanceledException, one cancelled while it runs stops the call and the result says "aborted"
        // A client closed while the call runs drops its callback, the Task is then cancelled so what awaits it doesn't wait forever
        // Never block on the Task with Wait or Result on the thread that polls: poll has to run for it to complete
        public static Task<T> wait<T>(IBackend backend, Func<Action<T>, ulong> start, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();

            var source = new TaskCompletionSource<T>();

            // A client that closed already is polled by no one, its "cannot_start" would never come
            if (backend.is_closed())
            {
                source.SetCanceled();
                return source.Task;
            }

            Action closed = () => source.TrySetCanceled();

            backend.closed += closed;

            ulong request = start(result => source.TrySetResult(result));
            CancellationTokenRegistration registration = default;

            if (cancel.CanBeCanceled)
            {
                registration = cancel.Register(() => backend.cancel(request));
            }

            source.Task.ContinueWith(_ =>
            {
                backend.closed -= closed;
                registration.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

            return source.Task;
        }
    }
}
