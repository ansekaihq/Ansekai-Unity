using System;

namespace ansekai
{
    // A room this player joined: code of the game runs it on a server for a match, a lobby or a world
    // Events come through poll, Room.state has the state of the room as it is now
    public sealed partial class Room
    {
        readonly IBackend backend_;

        internal Room(IBackend backend, string id, ulong handle)
        {
            backend_ = backend;
            this.id = id;
            this.handle = handle;
        }

        // The id of the room
        public string id { get; }

        // What the SDK calls this room by, events carry it
        public ulong handle { get; }

        // Everything that happens to the room: joined, messages, state changes, the end
        public event Action<RoomEvent> on_event;

        // True from Joined until the room ends or this player leaves it
        public bool joined { get; private set; }

        // True once it ended: closed, kicked, lost, failed or left, the handle works no more
        public bool ended { get; private set; }

        // The connection this room really uses: "websocket", "webtransport", "tcp" or "udp", null for a room that is gone
        public string protocol => backend_.room_protocol(handle);

        // The clock of the room in seconds since 1970, the same as ansekai.room.time() in its code, 0 for a room that is gone
        public double time => backend_.room_time(handle);

        // Seconds a message takes to the room and back, null before the room measured it
        public double? ping
        {
            get
            {
                double value = backend_.room_ping(handle);

                return value < 0 ? (double?)null : value;
            }
        }

        // Send JSON to the code of the room, it hears it in ansekai.on("message"), the answer says when the room took it
        // A vector in it, like JsonValue.of(new Vec3(1, 2, 3)), goes to the room as a vector in the binary format
        public ulong send(JsonValue message, Action<AnsekaiResult> done = null)
        {
            return backend_.room_send(handle, message.to_json(), done ?? (answer => { }));
        }

        // The same without waiting for anything, for inputs of every frame, false when the room is gone
        public bool input(JsonValue message)
        {
            return backend_.room_input(handle, message.to_json());
        }

        // Leave the room, its code hears leave and the handle stops working
        public void leave()
        {
            joined = false;
            ended = true;
            backend_.room_leave(handle);
        }

        // The moment others are drawn at: the clock of the room a little in the past, delay seconds, 0.1 when it is 0 or less
        // Draw others at this time from a Timeline and send it with a shot, the room checks the shot against the same moment
        public double render_time(double delay = 0.1)
        {
            return backend_.room_render_time(handle, delay);
        }

        // Make an object this player moves, in the binary format of rooms only: its value is the number of the object
        // Every other client of the room gets SyncSpawned, in a room with a world the server checks each move of it against the world
        public ulong sync_spawn(SyncOptions options, Action<Reply<uint>> done)
        {
            if (options == null || done == null)
            {
                throw new ArgumentNullException(options == null ? nameof(options) : nameof(done));
            }

            return backend_.sync_spawn(handle, options, answer => done(new Reply<uint>(answer, answer.ok ? (uint)(JsonValue.try_parse(answer.body)?["object"].as_long() ?? 0) : 0)));
        }

        // Take one of its objects away, the others get SyncDespawned
        public ulong sync_despawn(uint sync_object, Action<AnsekaiResult> done = null)
        {
            return backend_.sync_despawn(handle, sync_object, done ?? (answer => { }));
        }

        // Where one of its objects is now, every frame even when it stands still, without waiting for anything; false for an object that isn't its own
        // After SyncCorrected put the object where the event says and go on from there, the moves sent before it are dropped
        public bool sync_move(uint sync_object, Vec3 position, Quat rotation, Vec3 velocity = default)
        {
            return backend_.sync_move(handle, sync_object, new SyncPose(position, rotation, velocity));
        }

        // Where an object of another player was at a time of the room, blended between the snapshots around it: sample it at render_time and it moves smoothly
        // False before its first snapshot
        public bool sync_sample(uint sync_object, double time, out SyncPose pose)
        {
            return backend_.sync_sample(handle, sync_object, time, out pose);
        }

        // Everything the code wrote with ansekai.room.state, as one JSON object, an empty object while there is none
        public JsonValue state => JsonValue.try_parse(backend_.room_state_json(handle) ?? "{}") ?? JsonValue.make_object();

        internal void raise(RoomEvent change)
        {
            switch (change.type)
            {
                case RoomEventType.Joined:
                    joined = true;
                    break;
                case RoomEventType.Closed:
                case RoomEventType.Kicked:
                case RoomEventType.Lost:
                case RoomEventType.Failed:
                    joined = false;
                    ended = true;
                    break;
            }

            on_event?.Invoke(change);
        }
    }
}
