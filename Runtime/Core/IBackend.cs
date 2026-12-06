using System;

namespace ansekai
{
    // What a road to the server has to do: the native SDK on most platforms, the Web SDK in a WebGL build
    internal interface IBackend : IDisposable
    {
        // The version of the SDK behind it
        string version();

        // Start a call, it returns the id to cancel it with, or 0 when the call can't start: done then runs with "cannot_start" in the next poll
        ulong call(string method, string params_json, System.Action<AnsekaiResult> done);

        // Stop a call, its callback runs with "aborted"
        void cancel(ulong request);

        // Run the callbacks of what ended, on the thread that calls this, it returns how many ran
        int poll();

        // The connection the calls of a module use now
        string protocol(string module);
    }
}
