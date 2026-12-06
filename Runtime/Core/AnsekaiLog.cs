using System;

namespace ansekai
{
    // Where the SDK tells what went wrong in code of the game that it ran, the component of Unity points it at the console
    public static class AnsekaiLog
    {
        public static Action<string> on_error = message => Console.Error.WriteLine(message);
    }
}
