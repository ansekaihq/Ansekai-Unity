using System.Collections.Generic;
using UnityEngine;

namespace ansekai
{
    // The synced objects of one room on this client: its own ones and the copies of those of other players, made from their prefab
    // AnsekaiBehaviour hands it every room its client joins, before the first event, so no object of a player already there is missed
    internal sealed class SyncRoom
    {
        const int kMaxMissing = 16; // Names a room warns about, other players choose them and can make up any number

        static readonly List<SyncRoom> rooms_ = new List<SyncRoom>();

        // A null value is an object this client has nothing to draw for
        readonly Dictionary<uint, AnsekaiSync> objects_ = new Dictionary<uint, AnsekaiSync>();
        readonly HashSet<string> missing_ = new HashSet<string>();

        public readonly Room room;

        SyncRoom(Room room)
        {
            this.room = room;
        }

        public static void attach(Room room)
        {
            var sync = new SyncRoom(room);

            rooms_.Add(sync);
            room.on_event += sync.heard;
        }

        // The newest room this player is in, a new object of its own goes there; a room left without an event ends here
        public static SyncRoom current
        {
            get
            {
                for (int index = rooms_.Count - 1; index >= 0; index--)
                {
                    if (rooms_[index].room.ended)
                    {
                        rooms_[index].end();
                    }
                }

                for (int index = rooms_.Count - 1; index >= 0; index--)
                {
                    if (rooms_[index].room.joined)
                    {
                        return rooms_[index];
                    }
                }

                return null;
            }
        }

        // The rooms of the last run of Play Mode, when the domain isn't reloaded
        public static void forget_all()
        {
            rooms_.Clear();
        }

        public void add(uint sync_object, AnsekaiSync owner)
        {
            objects_[sync_object] = owner;
        }

        public void remove(uint sync_object)
        {
            objects_.Remove(sync_object);
        }

        void heard(RoomEvent change)
        {
            uint sync_object = (uint)change.data["object"].as_long();

            switch (change.type)
            {
                case RoomEventType.SyncSpawned:
                    make(sync_object, change.data);
                    break;
                case RoomEventType.SyncDespawned:
                    if (objects_.TryGetValue(sync_object, out var gone))
                    {
                        objects_.Remove(sync_object);

                        if (gone != null && !gone.is_mine)
                        {
                            Object.Destroy(gone.gameObject);
                        }
                    }

                    break;
                case RoomEventType.SyncAuthority:
                    if (objects_.TryGetValue(sync_object, out var held) && held != null && held.authority == AnsekaiSync.Authority.Server)
                    {
                        string owner = change.data["owner"].as_string();

                        held.authority_changed(owner != null && owner == AnsekaiBehaviour.player_id(), SyncPose.from_json(change.data));
                    }

                    break;
                case RoomEventType.SyncCorrected:
                    if (objects_.TryGetValue(sync_object, out var mine) && mine != null && mine.is_mine)
                    {
                        mine.correct(SyncPose.from_json(change.data));
                    }

                    break;
                case RoomEventType.Closed:
                case RoomEventType.Kicked:
                case RoomEventType.Lost:
                case RoomEventType.Failed:
                    end();
                    break;
            }
        }

        // Once for each name, and for the first ones of a room
        void warn(string name, string message)
        {
            if (missing_.Count < kMaxMissing && missing_.Add(name))
            {
                Debug.LogWarning("Ansekai: " + message);
            }
        }

        // An object of another player: the prefab of the same name in Synced Prefabs of AnsekaiBehaviour, one without AnsekaiSync is not made
        void make(uint sync_object, JsonValue data)
        {
            if (objects_.ContainsKey(sync_object))
            {
                return;
            }

            // An object of the server is in the scene already, its key finds it
            if (data["authority"].as_string() == "server")
            {
                var placed = AnsekaiSync.placed(data["key"].as_string());

                if (placed == null)
                {
                    warn("key " + data["key"].as_string(), "the world of the room has an object of key \"" + data["key"].as_string() + "\" this scene has no AnsekaiSync of, export the scene again");
                }

                placed?.bind_world(this, sync_object);
                objects_[sync_object] = placed;
                return;
            }

            string name = data["prefab"].as_string("");
            var prefab = AnsekaiBehaviour.find_prefab(name);

            if (prefab == null || prefab.GetComponent<AnsekaiSync>() == null)
            {
                warn(name, prefab == null
                    ? "another player made a synced \"" + name + "\" and Synced Prefabs has none of that name. To see it, select the object with AnsekaiBehaviour and add the prefab to Synced Prefabs, one in a Resources folder too"
                    : "another player made a synced \"" + name + "\" and the prefab of that name in Synced Prefabs has no AnsekaiSync. To see it, add the component to the root of the prefab");
                objects_[sync_object] = null;
                return;
            }

            var pose = SyncPose.from_json(data);
            var copy = Object.Instantiate(prefab, pose.position.from_server_axes(), pose.rotation.from_server_axes()).GetComponent<AnsekaiSync>();

            copy.become_copy(this, sync_object, data["owner"].as_string(), data["data"]);
            objects_[sync_object] = copy;
        }

        void end()
        {
            room.on_event -= heard;
            rooms_.Remove(this);

            foreach (var item in new List<AnsekaiSync>(objects_.Values))
            {
                if (item != null)
                {
                    item.room_ended();
                }
            }

            objects_.Clear();
        }
    }
}
