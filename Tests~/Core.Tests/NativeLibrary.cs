using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ansekai;

// The native SDK is built outside Unity, ANSEKAI_LIB is the path of its libansekai, the tests that need it are skipped without it
public static class TestLibrary
{
    public static readonly string path = Environment.GetEnvironmentVariable("ANSEKAI_LIB");

    public static bool available => !string.IsNullOrEmpty(path) && System.IO.File.Exists(path);

    [ModuleInitializer]
    public static void resolve()
    {
        NativeLibrary.SetDllImportResolver(typeof(SdkInfo).Assembly, (name, assembly, search) =>
        {
            return name == "ansekai" && available ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
    }
}
