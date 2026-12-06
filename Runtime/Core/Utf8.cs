using System;
using System.Runtime.InteropServices;

namespace ansekai
{
    // Text for the native side: UTF-8 with a closing zero, whoever makes it frees it
    internal static class Utf8
    {
        public static IntPtr alloc(string text)
        {
            return text == null ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(text);
        }

        public static void free(IntPtr pointer)
        {
            if (pointer != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(pointer);
            }
        }

        // NULL gives null, size is how many bytes to read and -1 reads up to the zero
        public static string read(IntPtr pointer, int size = -1)
        {
            if (pointer == IntPtr.Zero)
            {
                return null;
            }

            return size < 0 ? Marshal.PtrToStringUTF8(pointer) : Marshal.PtrToStringUTF8(pointer, size);
        }
    }
}
