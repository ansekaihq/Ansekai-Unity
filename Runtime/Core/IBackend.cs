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

        // Runs once when the backend closes, after the callbacks of the calls still waiting were dropped
        event Action closed;

        // True once the backend closed, nothing polls it then
        bool is_closed();

        // Run the callbacks of what ended, on the thread that calls this, it returns how many ran
        int poll();

        // The connection the calls of a module use now
        string protocol(string module);

        // Hear every change of the signed in player through poll, one listener at a time, null stops it
        void set_session_listener(Action<SessionChange> listener);

        // The signed in player as JSON without asking the server, null when nobody is
        string player_json();

        // Files of Storage. The bytes of an upload are copied before it returns; a download into memory gives them as body_bytes of the result
        ulong upload(byte[] data, string options_json, Action<AnsekaiResult> done);

        ulong upload_file(string path, string options_json, Action<AnsekaiResult> done);

        ulong download(string file_id, ulong offset, ulong length, Action<AnsekaiResult> done);

        ulong download_file(string file_id, string path, Action<AnsekaiResult> done);

        // True while the transfer runs, done and total are bytes, total is 0 while it isn't known
        bool transfer_progress(ulong request, out ulong done, out ulong total);

        void cancel_transfer(ulong request);

        // The texts and remote config the panel published in a language, kept on the device until a new version comes
        ulong content(string language, Action<AnsekaiResult> done);

        // Rooms. match waits in line, the answer holds the room; every event of a joined room goes to its listener through poll
        ulong match(string template_name, string region, Action<AnsekaiResult> done);

        void cancel_match();

        void set_assigned_listener(Action<string> listener);

        ulong join(string room_id, bool binary, Action<RoomEvent> listener);

        ulong room_send(ulong room, string message_json, Action<AnsekaiResult> done);

        bool room_input(ulong room, string message_json);

        void room_leave(ulong room);

        string room_protocol(ulong room);

        double room_time(ulong room);

        double room_ping(ulong room);

        double room_render_time(ulong room, double delay);

        string room_state_json(ulong room);

        // Synced objects of a room, places on the axes of the server; move and sample are false when they can't, like for an object that isn't there
        ulong sync_spawn(ulong room, SyncOptions options, Action<AnsekaiResult> done);

        ulong sync_despawn(ulong room, uint sync_object, Action<AnsekaiResult> done);

        bool sync_move(ulong room, uint sync_object, in SyncPose pose);

        bool sync_sample(ulong room, uint sync_object, double time, out SyncPose pose);

        // Hear a path of the Realtime Database through poll, it returns the subscription id or 0
        ulong subscribe(string path, Action<RealtimeChange> listener);

        void unsubscribe(ulong subscription);
    }
}
