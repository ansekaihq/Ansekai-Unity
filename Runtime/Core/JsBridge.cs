// The jslib of the package: Runtime/Plugins/WebGL/ansekai.jslib, made by WebGL~/build.mjs
#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;

namespace ansekai
{
    internal sealed class JsBridge : IWebBridge
    {
        [DllImport("__Internal")]
        static extern IntPtr ansekai_web_command(IntPtr name, IntPtr args);

        [DllImport("__Internal")]
        static extern void ansekai_web_free(IntPtr pointer);

        [DllImport("__Internal")]
        static extern void ansekai_web_put(int token, byte[] data, int size);

        [DllImport("__Internal")]
        static extern int ansekai_web_take_size(int token);

        [DllImport("__Internal")]
        static extern void ansekai_web_take(int token, byte[] data);

        public string command(string name, string args_json)
        {
            IntPtr name_text = Utf8.alloc(name);
            IntPtr args_text = Utf8.alloc(args_json);

            try
            {
                IntPtr answer = ansekai_web_command(name_text, args_text);

                if (answer == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    return Utf8.read(answer);
                }
                finally
                {
                    ansekai_web_free(answer);
                }
            }
            finally
            {
                Utf8.free(name_text);
                Utf8.free(args_text);
            }
        }

        public void put(int token, byte[] data)
        {
            ansekai_web_put(token, data, data.Length);
        }

        public int take_size(int token)
        {
            return ansekai_web_take_size(token);
        }

        public byte[] take(int token)
        {
            int size = ansekai_web_take_size(token);

            if (size < 0)
            {
                return null;
            }

            var data = new byte[size];

            ansekai_web_take(token, data);

            return data;
        }
    }
}
#endif
