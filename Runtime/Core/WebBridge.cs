using System;

namespace ansekai
{
    // What the JavaScript of a WebGL build gives C#: commands as JSON, and the bytes of files, which JSON can't carry
    // The jslib of the package is behind it in a build, a host process of node is behind it in the tests
    internal interface IWebBridge
    {
        // One command by its name with its arguments as JSON, the answer as JSON or null
        string command(string name, string args_json);

        // The bytes of an upload, before the command that names them by token
        void put(int token, byte[] data);

        // How many bytes of a download wait, -1 when there are none
        int take_size(int token);

        // The bytes of a download, they are gone from the bridge after
        byte[] take(int token);
    }
}
