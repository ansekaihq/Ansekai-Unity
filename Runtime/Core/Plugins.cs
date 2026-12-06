using System;

namespace ansekai
{
    // The Plugins module, code that runs on the server where players can't change it
    public sealed partial class Plugins
    {
        readonly IBackend backend_;

        internal Plugins(IBackend backend)
        {
            backend_ = backend;
        }

        // Run a function of a plugin, what it returns comes back as the value
        public ulong call(string name, JsonValue parameters, Action<Reply<JsonValue>> done)
        {
            var call = JsonValue.make_object().set("name", name).set("params", parameters ?? JsonValue.make_object());

            return Calls.send(backend_, "plugins.call", call, json => json["result"], done);
        }
    }
}
