using System.Collections.Generic;

namespace ansekai
{
    // How a room is reached, the template of the room picks it
    public sealed class RoomConnection
    {
        // "websocket", "webtransport", "tcp" or "udp"
        public readonly string mode;
        public readonly string delivery;
        public readonly string encryption;
        public readonly string key_exchange;

        public RoomConnection(JsonValue json)
        {
            mode = json["mode"].as_string();
            delivery = json["delivery"].as_string();
            encryption = json["encryption"].as_string();
            key_exchange = json["keyExchange"].as_string();
        }
    }

    public sealed class RoomInfo
    {
        public readonly string id;
        public readonly string template;
        public readonly string region;
        public readonly int tick_rate;
        public readonly int players;
        public readonly int max_players;

        // Seconds until its lifetime is up
        public readonly int closes_in;

        // The server the room runs on, empty when it is the home of the game
        public readonly string url;
        public readonly RoomConnection connection;

        // The JSON the server gave
        public readonly JsonValue json;

        RoomInfo(JsonValue json)
        {
            this.json = json;
            id = json["id"].as_string();
            template = json["template"].as_string();
            region = json["region"].as_string();
            tick_rate = (int)json["tickRate"].as_long();
            players = (int)json["players"].as_long();
            max_players = (int)json["maxPlayers"].as_long();
            closes_in = (int)json["closesIn"].as_long();
            url = json["url"].as_string("");
            connection = new RoomConnection(json["connection"]);
        }

        // The room in an answer: the answer of a call holds it under "room", the one of matching and of a listener is the room itself. Null when there is none
        public static RoomInfo from_json(JsonValue json)
        {
            if (json == null)
            {
                return null;
            }

            var room = json["room"].kind == JsonKind.Object ? json["room"] : json;

            return room.kind == JsonKind.Object && room["id"].as_string() != null ? new RoomInfo(room) : null;
        }
    }

    public sealed class RoomRegion
    {
        public readonly string name;

        // A server of the region to ping, empty is the home of the game, null can't be pinged
        public readonly string probe;

        public RoomRegion(string name, string probe)
        {
            this.name = name;
            this.probe = probe;
        }
    }

    public sealed class RoomRegions
    {
        public readonly IReadOnlyList<RoomRegion> regions;

        // The region of the game when a player picks none
        public readonly string @default;

        public RoomRegions(JsonValue json)
        {
            var list = new List<RoomRegion>();

            foreach (var item in json["regions"].items())
            {
                list.Add(new RoomRegion(item["name"].as_string(), item["probe"].as_string()));
            }

            regions = list;
            @default = json["default"].as_string();
        }
    }

    // What happened to a room
    public enum RoomEventType
    {
        Joined = 1,  // data is {"info", "players"}: the socket is open and the room heard join
        Message = 2, // What the code of the room sent with send or broadcast
        State = 3,   // data is {"set", "removed", "full", "time"}: Room.state has it already
        Closed = 4,  // data is {"reason", "result"}: the room ended
        Kicked = 5,  // The code sent this player out, it can join again
        Lost = 6,    // The connection dropped without the room ending
        Failed = 7,  // Joining didn't work, error says why
        SyncSpawned = 8,   // data is {"object", "owner", "prefab", "data", "position", "rotation"}: an object of another player, draw it with Room.sync_sample
        SyncDespawned = 9, // data is {"object"}: it is gone, also when its player left
        SyncCorrected = 10, // data is {"object", "position", "rotation", "velocity"}: the room took a move of one of yours back, put it there
        SyncAuthority = 11  // data is {"object", "owner", "epoch", "position", "rotation", "velocity"}: who holds an object of the world now, null for the server
    }

    public sealed class RoomEvent
    {
        // The handle of the room, Room.handle
        public readonly ulong room;
        public readonly RoomEventType type;
        public readonly JsonValue data;

        // Only with Failed
        public readonly string error;

        public RoomEvent(ulong room, RoomEventType type, JsonValue data, string error)
        {
            this.room = room;
            this.type = type;
            this.data = data;
            this.error = error;
        }
    }
}
