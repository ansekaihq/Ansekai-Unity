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
            backend_.room_leave(handle);
        }

        // The moment others are drawn at: the clock of the room a little in the past, delay seconds, 0.1 when it is 0 or less
        // Draw others at this time from a Timeline and send it with a shot, the room checks the shot against the same moment
        public double render_time(double delay = 0.1)
        {
            return backend_.room_render_time(handle, delay);
        }

        // Everything the code wrote with ansekai.room.state, as one JSON object, an empty object while there is none
        public JsonValue state => JsonValue.try_parse(backend_.room_state_json(handle) ?? "{}") ?? JsonValue.make_object();

        internal void raise(RoomEvent change)
        {
            on_event?.Invoke(change);
        }
    }
}
