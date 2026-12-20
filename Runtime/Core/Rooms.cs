using System;
using System.Collections.Generic;

namespace ansekai
{
    // The Rooms module: wait in line for a room, open one, find the open ones and join them
    public sealed partial class Rooms
    {
        readonly IBackend backend_;

        internal Rooms(IBackend backend)
        {
            backend_ = backend;
        }

        // Wait in line for a room of a template, the answer comes when matching opened one, join it then
        // Without a region the player waits in the region whose server answers this device the fastest. A wait holds one thread of the client
        public ulong match(string template, Action<Reply<RoomInfo>> done, string region = null)
        {
            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }

            return backend_.match(template, region, answer => done(new Reply<RoomInfo>(answer, answer.ok ? RoomInfo.from_json(JsonValue.try_parse(answer.body)) : null)));
        }

        // Leave the line, every wait of this client ends with "aborted"
        public void cancel_match()
        {
            backend_.cancel_match();
        }

        // Hear when code of the game sends this player to a room, like a plugin that calls ansekai.rooms.create with the player in it
        // The client asks every 2 seconds while a listener is set, join the room it gives. null stops it
        public void on_assigned(Action<RoomInfo> listener)
        {
            backend_.set_assigned_listener(listener == null ? null : (Action<string>)(json => listener(RoomInfo.from_json(JsonValue.try_parse(json)))));
        }

        // The newest open room that code, matching or the player itself sent this player to, a null value when there is none
        public ulong current(Action<Reply<RoomInfo>> done)
        {
            return Calls.send(backend_, "rooms.current", JsonValue.make_object(), json => RoomInfo.from_json(json["room"]), done);
        }

        // Open a room of a template that lets players do so, data goes to the code of the room
        public ulong create(string template, Action<Reply<RoomInfo>> done, string region = null, JsonValue data = null)
        {
            var parameters = JsonValue.make_object().set("template", template).set("region", region);

            if (data != null)
            {
                parameters.set("data", data);
            }

            return Calls.send(backend_, "rooms.create", parameters, RoomInfo.from_json, done);
        }

        // Open rooms this player can join, of a template or a region
        public ulong list(Action<Reply<IReadOnlyList<RoomInfo>>> done, string template = null, string region = null)
        {
            var parameters = JsonValue.make_object().set("template", template).set("region", region);

            return Calls.send(backend_, "rooms.list", parameters, json =>
            {
                var rooms = new List<RoomInfo>();

                foreach (var item in json["rooms"].items())
                {
                    rooms.Add(RoomInfo.from_json(item));
                }

                return (IReadOnlyList<RoomInfo>)rooms;
            }, done);
        }

        // The regions rooms of the game open in
        public ulong regions(Action<Reply<RoomRegions>> done)
        {
            return Calls.send(backend_, "rooms.regions", JsonValue.make_object(), json => new RoomRegions(json), done);
        }

        // Runs for every room this client joins, before its first event: AnsekaiSync watches the synced objects of each one with it
        public event Action<Room> on_join;

        // Join an open room by its id: it returns the room at once and the events come through poll, Failed says why when it didn't work
        // binary speaks the binary format of rooms, smaller and with vectors, false speaks JSON
        // Null when the call can't start, like an empty id
        public Room join(string room_id, Action<RoomEvent> listener = null, bool binary = true)
        {
            Room room = null;
            ulong handle = backend_.join(room_id, binary, change => room?.raise(change));

            if (handle == 0)
            {
                return null;
            }

            // Events only come through poll, so the room exists before the first one
            room = new Room(backend_, room_id, handle);

            if (listener != null)
            {
                room.on_event += listener;
            }

            on_join?.Invoke(room);

            return room;
        }
    }
}
