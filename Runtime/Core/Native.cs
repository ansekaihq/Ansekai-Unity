// A WebGL build has no native library, the Web SDK behind WebGLBackend takes its place
#if !(UNITY_WEBGL && !UNITY_EDITOR)
using System;
using System.Runtime.InteropServices;

namespace ansekai
{
    // The C API of the native SDK, one entry for each function of ansekai.h that this package uses
    internal static class Native
    {
        // iOS links the native SDK into the app, every other platform loads libansekai
#if UNITY_IOS && !UNITY_EDITOR
        public const string kLibrary = "__Internal";
#else
        public const string kLibrary = "ansekai";
#endif

        [StructLayout(LayoutKind.Sequential)]
        public struct Options
        {
            public uint size;
            public IntPtr url;
            public IntPtr game_key;
            public IntPtr storage_path;
            public int timeout_ms;
            public int threads;
            public IntPtr ca_pem;
            public int insecure_tls;
            public IntPtr sdk;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Result
        {
            public ulong request;
            public int status;
            public IntPtr error;
            public int retry_after;
            public IntPtr body;
            public IntPtr protocol;
            public UIntPtr body_size;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SessionChange
        {
            public int reason;
            public IntPtr player;
            public IntPtr error;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Change
        {
            public ulong subscription;
            public IntPtr path;
            public IntPtr value;
            public int deleted;
            public long revision;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RoomEventData
        {
            public ulong room;
            public int type;
            public IntPtr data;
            public IntPtr error;
        }

        // ansekai_sync_options, its arrays are fields of their own so the struct stays blittable
        [StructLayout(LayoutKind.Sequential)]
        public struct SyncOptions
        {
            public uint size;
            public IntPtr prefab;
            public IntPtr data;
            public int shape;
            public float radius;
            public float height;
            public float box_x, box_y, box_z;
            public float center_x, center_y, center_z;
            public float max_speed;
            public float step;
            public float skin;
            public float position_x, position_y, position_z;
            public float rotation_x, rotation_y, rotation_z, rotation_w;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void RoomCallback(IntPtr user, IntPtr room_event);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void AssignedCallback(IntPtr user, IntPtr room);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void ChangeCallback(IntPtr user, IntPtr change);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void ResultCallback(IntPtr user, IntPtr result);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void SessionCallback(IntPtr user, IntPtr change);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr ansekai_version();

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_options_init(ref Options options);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr ansekai_create(ref Options options);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_destroy(IntPtr client);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern int ansekai_poll(IntPtr client);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_call(IntPtr client, IntPtr method, IntPtr parameters, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_cancel(IntPtr client, ulong request);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr ansekai_protocol(IntPtr client, IntPtr module);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_on_session(IntPtr client, SessionCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr ansekai_player(IntPtr client, IntPtr buffer, UIntPtr size);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_subscribe(IntPtr client, IntPtr path, ChangeCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_unsubscribe(IntPtr client, ulong subscription);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_upload(IntPtr client, byte[] data, UIntPtr size, IntPtr options, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_upload_file(IntPtr client, IntPtr path, IntPtr options, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_download(IntPtr client, IntPtr file_id, ulong offset, ulong length, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_download_file(IntPtr client, IntPtr file_id, IntPtr path, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern int ansekai_transfer_progress(IntPtr client, ulong request, out ulong done, out ulong total);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_cancel_transfer(IntPtr client, ulong request);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_content(IntPtr client, IntPtr language, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_match(IntPtr client, IntPtr template_name, IntPtr region, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_cancel_match(IntPtr client);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_on_assigned(IntPtr client, AssignedCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_join(IntPtr client, IntPtr room_id, int binary, RoomCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_room_send(IntPtr client, ulong room, IntPtr message, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern int ansekai_room_input(IntPtr client, ulong room, IntPtr message);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_room_leave(IntPtr client, ulong room);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr ansekai_room_protocol(IntPtr client, ulong room);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern double ansekai_room_time(IntPtr client, ulong room);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern double ansekai_room_ping(IntPtr client, ulong room);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern double ansekai_room_render_time(IntPtr client, ulong room, double delay);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr ansekai_room_state(IntPtr client, ulong room, IntPtr buffer, UIntPtr size);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ansekai_sync_options_init(ref SyncOptions options);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_sync_spawn(IntPtr client, ulong room, ref SyncOptions options, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong ansekai_sync_despawn(IntPtr client, ulong room, uint sync_object, ResultCallback callback, IntPtr user);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern int ansekai_sync_move(IntPtr client, ulong room, uint sync_object, float[] position, float[] rotation, float[] velocity);

        [DllImport(kLibrary, CallingConvention = CallingConvention.Cdecl)]
        public static extern int ansekai_sync_sample(IntPtr client, ulong room, uint sync_object, double time, float[] position, float[] rotation, float[] velocity);
    }
}
#endif
