using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace ansekai.samples
{
    // Cube Party: every player is a cube in one arena, the room drops glowing gems and the first cube on one gets the point
    // Put this script on an empty object of an empty scene, fill in the url and the game key, and press play. Everything else is made here
    // The cube of each player is a synced object: the room checks its moves and counts a gem by where it accepted the cube. The cubes of the Godot demo
    // are the same objects, so a Unity player and a Godot player meet in one arena
    public class CubeParty : MonoBehaviour
    {
        [SerializeField] string url_ = "https://ansekai.dev";
        [SerializeField] string game_key_ = "";
        [SerializeField] string template_ = "cubes";

        // Optional: a material to draw everything with, for a render pipeline whose default material the primitives don't get
        [SerializeField] Material material_;

        // On: every run is a new guest, so the editor and a build, or two builds, are two different players. Off: the session of an earlier run comes back
        [SerializeField] bool new_player_each_run_ = true;

        const float kSpeed = 6f;
        const float kArena = 19.4f;      // The walls are at 20 m from the middle, a cube is a meter wide
        const float kBallRadius = 0.6f;
        const string kCube = "res://cube.tscn"; // The scene the Godot demo makes its cubes from, the same name here so both draw each other

        sealed class Player
        {
            public string name = "Cube";
            public int score;
            public double hue = -1;
        }

        // A cube of another player, drawn where the room says it was a moment ago
        sealed class Other
        {
            public GameObject body;
            public string owner;
            public double hue = -1;
        }

        AnsekaiClient client_;
        Room room_;
        string me_;
        GameObject mine_;
        uint mine_object_;
        double mine_hue_ = -1;
        GameObject ball_;
        uint ball_object_;
        bool holding_ball_;
        Vector3 ball_velocity_;
        string status_ = "Connecting...";
        readonly Dictionary<string, Player> players_ = new Dictionary<string, Player>();
        readonly Dictionary<uint, Other> others_ = new Dictionary<uint, Other>();
        readonly Dictionary<string, GameObject> gems_ = new Dictionary<string, GameObject>();

        async void Start()
        {
            // Two copies of a game on one machine: the one that is not in front would stop, and a call waits for a frame to finish
            Application.runInBackground = true;

            // What the SDK tells about code of the game that threw goes to the screen too
            AnsekaiLog.on_error = message => { status_ = message; Debug.LogError(message); };

            if (string.IsNullOrEmpty(game_key_))
            {
                status_ = "Put the game key of your game in the script";
                return;
            }

            make_arena();

            try
            {
                status_ = "Starting the client";
                client_ = new AnsekaiClient(new AnsekaiOptions
                {
                    url = url_,
                    game_key = game_key_,
                    // The session of a run stays in a file that the editor and the builds of a game share, so a session that is kept makes them one player
                    storage_path = new_player_each_run_ ? null : Path.Combine(Application.persistentDataPath, "cube-party.json"),
                });

                status_ = "Signing in at " + url_;

                // The player of an earlier run is still signed in, a new one starts as a guest
                var known = await client_.auth.me_async();

                if (known.player == null)
                {
                    var guest = await client_.auth.guest_async();

                    if (!guest.ok)
                    {
                        status_ = "Sign in failed: " + guest.error + " (" + guest.result.status + ")";
                        return;
                    }
                }

                me_ = client_.auth.player.id;
                status_ = "Looking for an arena";

                // An open arena of the template, or a new one: the template must let players open rooms
                var listed = await client_.rooms.list_async(template_);
                RoomInfo info = listed.ok && listed.value.Count > 0 ? listed.value[0] : null;

                if (info == null)
                {
                    var made = await client_.rooms.create_async(template_);

                    if (!made.ok)
                    {
                        status_ = "No arena: " + made.error;
                        return;
                    }

                    info = made.value;
                }

                room_ = client_.rooms.join(info.id, on_event);
                status_ = "Joining " + info.template;
            }
            catch (System.Exception error)
            {
                // A library that doesn't load, a url that is wrong: the screen says it, the console has the whole of it
                status_ = "Error: " + error.GetType().Name + ": " + error.Message;
                Debug.LogException(error);
            }
        }

        void on_event(RoomEvent change)
        {
            switch (change.type)
            {
                case RoomEventType.Joined:
                    status_ = "In the arena";
                    room_.send(JsonValue.make_object().set("kind", "hello").set("name", "Unity " + me_.Substring(0, 4)));
                    spawn_cube();
                    break;
                case RoomEventType.State:
                    apply(change.data);
                    break;
                case RoomEventType.SyncSpawned:
                    spawned(change.data);
                    break;
                case RoomEventType.SyncDespawned:
                    despawned((uint)change.data["object"].as_long());
                    break;
                case RoomEventType.SyncCorrected:
                    corrected(change.data);
                    break;
                case RoomEventType.SyncAuthority:
                    authority(change.data);
                    break;
                case RoomEventType.Failed:
                    status_ = "Could not join: " + change.error;
                    break;
                case RoomEventType.Closed:
                case RoomEventType.Kicked:
                case RoomEventType.Lost:
                    status_ = "Out of the arena: " + change.type;
                    break;
            }
        }

        // Our cube in the room: a box of a meter standing on the floor, 11 m a second with a jump of the Godot demo
        // The room of a server up to Ansekai 1.18 checks it with that, on newer ones the synced objects of the template say it
        void spawn_cube()
        {
            var start = new Vector3(Random.Range(-8f, 8f), 0, Random.Range(-8f, 8f));

            mine_ = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mine_.transform.position = start + new Vector3(0, 0.5f, 0);

            var options = new SyncOptions
            {
                prefab = kCube,
                shape = SyncShape.Box,
                box = new Vec3(1, 1, 1),
                center = new Vec3(0, 0.5f, 0),
                max_speed = 11,
                position = start.to_server_axes(),
            };

            room_.sync_spawn(options, made =>
            {
                if (made.ok)
                {
                    mine_object_ = made.value;
                }
                else
                {
                    status_ = "The cube didn't reach the room: " + made.error;
                }
            });
        }

        // An object of another player is a cube, the ball of the world is the ball
        void spawned(JsonValue data)
        {
            uint number = (uint)data["object"].as_long();

            if (data["authority"].as_string("") == "server")
            {
                if (data["key"].as_string("") == "ball")
                {
                    ball_object_ = number;
                    ball_ = ball_ != null ? ball_ : GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    ball_.transform.localScale = Vector3.one * (kBallRadius * 2);
                    tint(ball_, new Color(1f, 0.62f, 0.26f));
                }

                return;
            }

            if (others_.ContainsKey(number))
            {
                return;
            }

            others_[number] = new Other { body = GameObject.CreatePrimitive(PrimitiveType.Cube), owner = data["owner"].as_string("") };
        }

        void despawned(uint number)
        {
            if (others_.TryGetValue(number, out Other gone))
            {
                Destroy(gone.body);
                others_.Remove(number);
            }
        }

        // The room took a move back: our cube, or the ball we held, goes where it says
        void corrected(JsonValue data)
        {
            var pose = SyncPose.from_json(data);
            uint number = (uint)data["object"].as_long();

            if (number == mine_object_ && mine_ != null)
            {
                mine_.transform.position = pose.position.from_server_axes() + new Vector3(0, 0.5f, 0);
            }
            else if (number == ball_object_ && ball_ != null)
            {
                ball_.transform.position = pose.position.from_server_axes();
                ball_velocity_ = Vector3.zero;
            }
        }

        // Our cube touched the ball: we move it from now, until the room takes it back a second after the last touch
        void authority(JsonValue data)
        {
            if ((uint)data["object"].as_long() != ball_object_)
            {
                return;
            }

            holding_ball_ = data["owner"].as_string("") == me_;

            if (holding_ball_)
            {
                var pose = SyncPose.from_json(data);

                ball_.transform.position = pose.position.from_server_axes();
                ball_velocity_ = pose.velocity.from_server_axes();
            }
        }

        // What the code of the room wrote: the names, colors and scores of the players and the gems, and what it removed
        void apply(JsonValue change)
        {
            foreach (var key in change["set"].keys())
            {
                var value = change["set"][key];

                if (key.StartsWith("players/"))
                {
                    string id = key.Substring("players/".Length);

                    if (!players_.TryGetValue(id, out Player player))
                    {
                        players_[id] = player = new Player();
                    }

                    player.name = value["name"].as_string("Cube");
                    player.score = (int)value["score"].as_long();
                    player.hue = value["hue"].as_number();
                }
                else if (key.StartsWith("gems/") && value.try_vec3(out Vec3 place))
                {
                    if (!gems_.TryGetValue(key, out GameObject gem))
                    {
                        gem = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        gem.transform.localScale = Vector3.one * 0.7f;
                        tint(gem, Color.yellow);
                        gems_[key] = gem;
                    }

                    // The room places gems on its own axes, z goes the other way in Unity
                    gem.transform.position = place.from_server_axes();
                }
            }

            foreach (var item in change["removed"].items())
            {
                string key = item.as_string();

                if (key != null && key.StartsWith("players/"))
                {
                    players_.Remove(key.Substring("players/".Length));
                }
            }
        }

        void Update()
        {
            // The callbacks of the SDK run here, on the main thread, so they can touch the scene
            client_?.poll();

            if (room_ == null)
            {
                return;
            }

            double moment = room_.render_time();

            // Others are drawn a little behind the room, between its snapshots, so they move smoothly
            foreach (var pair in others_)
            {
                if (room_.sync_sample(pair.Key, moment, out SyncPose pose))
                {
                    pair.Value.body.transform.SetPositionAndRotation(pose.position.from_server_axes() + new Vector3(0, 0.5f, 0), pose.rotation.from_server_axes());
                }

                if (players_.TryGetValue(pair.Value.owner, out Player player) && player.hue != pair.Value.hue)
                {
                    pair.Value.hue = player.hue;
                    tint(pair.Value.body, Color.HSVToRGB((float)(player.hue / 360.0), 0.7f, 0.9f));
                }
            }

            move_ball(moment);

            if (mine_ == null || mine_object_ == 0)
            {
                return;
            }

            if (players_.TryGetValue(me_, out Player me) && me.hue != mine_hue_)
            {
                mine_hue_ = me.hue;
                tint(mine_, Color.HSVToRGB((float)(me.hue / 360.0), 0.7f, 0.9f));
            }

            // Our own cube moves at once, the room checks every move and puts a cube that went through a wall back
            var keys = read_move();
            var place = mine_.transform.position + new Vector3(keys.x, 0, keys.y).normalized * (kSpeed * Time.deltaTime);

            place.x = Mathf.Clamp(place.x, -kArena, kArena);
            place.z = Mathf.Clamp(place.z, -kArena, kArena);
            mine_.transform.position = place;

            // Every frame, even standing still: the place of its feet, the box stands on it
            room_.sync_move(mine_object_, (place - new Vector3(0, 0.5f, 0)).to_server_axes(), mine_.transform.rotation.to_server_axes());

            var camera = Camera.main;

            if (camera != null)
            {
                camera.transform.position = place + new Vector3(0, 12, -9);
                camera.transform.LookAt(place);
            }
        }

        // The ball goes where the room says, unless our cube touched it: then it rolls here, away from the cube, and the room checks it
        void move_ball(double moment)
        {
            if (ball_ == null || ball_object_ == 0)
            {
                return;
            }

            if (!holding_ball_)
            {
                if (room_.sync_sample(ball_object_, moment, out SyncPose pose))
                {
                    ball_.transform.SetPositionAndRotation(pose.position.from_server_axes(), pose.rotation.from_server_axes());
                }

                return;
            }

            var place = ball_.transform.position;

            if (mine_ != null)
            {
                var away = place - mine_.transform.position;

                away.y = 0;

                // Touching it, the cube kicks it on at a little more than its own speed
                if (Mathf.Abs(away.x) < 0.5f + kBallRadius + 0.1f && Mathf.Abs(away.z) < 0.5f + kBallRadius + 0.1f)
                {
                    ball_velocity_ = away.normalized * (kSpeed + 1);
                }
            }

            place += ball_velocity_ * Time.deltaTime;
            ball_velocity_ = ball_velocity_ * Mathf.Max(0, 1 - 1.2f * Time.deltaTime);

            // It bounces off the walls
            if (Mathf.Abs(place.x) > 20 - kBallRadius)
            {
                place.x = Mathf.Clamp(place.x, -(20 - kBallRadius), 20 - kBallRadius);
                ball_velocity_.x = -ball_velocity_.x * 0.6f;
            }

            if (Mathf.Abs(place.z) > 20 - kBallRadius)
            {
                place.z = Mathf.Clamp(place.z, -(20 - kBallRadius), 20 - kBallRadius);
                ball_velocity_.z = -ball_velocity_.z * 0.6f;
            }

            place.y = kBallRadius;
            ball_.transform.position = place;
            room_.sync_move(ball_object_, place.to_server_axes(), Quaternion.identity.to_server_axes(), ball_velocity_.to_server_axes());
        }

        // WASD and the arrows, from the Input System when the project has it on (the default of Unity 6) and from the old Input Manager when it has that
        static Vector2 read_move()
        {
    #if ENABLE_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;

            if (keyboard == null)
            {
                return Vector2.zero;
            }

            float x = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1 : 0);
            float y = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1 : 0);

            return new Vector2(x, y);
    #elif ENABLE_LEGACY_INPUT_MANAGER
            return new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
    #else
            return Vector2.zero;
    #endif
        }

        // The material Unity gave the primitive, tinted: it is the one the render pipeline of the project draws, in the editor and in a build
        // A shader found by name would be stripped from a build that nothing refers to, and the default material of a pipeline is only there in the editor
        // A material of your own can be dropped in the field of the script
        void tint(GameObject body, Color color)
        {
            var renderer = body.GetComponent<Renderer>();

            if (material_ != null)
            {
                renderer.sharedMaterial = material_;
            }

            // .material makes a copy for this renderer, so every cube has its own color
            renderer.material.color = color;
        }

        void OnGUI()
        {
            GUI.Label(new Rect(10, 10, 600, 24), status_);

            int row = 0;

            foreach (var pair in players_)
            {
                GUI.Label(new Rect(10, 36 + row++ * 20, 300, 20), pair.Value.name + ": " + pair.Value.score + (pair.Key == me_ ? "  (you)" : ""));
            }
        }

        void OnDestroy()
        {
            room_?.leave();
            client_?.Dispose();
        }

        // The floor and the walls of the arena, the same as in main.tscn of the Godot demo: export that scene, or build the same in Worlds of the panel,
        // and pick the world in the template so the room checks the walls
        void make_arena()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);

            floor.transform.position = new Vector3(0, -0.5f, 0);
            floor.transform.localScale = new Vector3(40, 1, 40);
            tint(floor, new Color(0.2f, 0.22f, 0.3f));

            foreach (var (place, size) in new[]
            {
                (new Vector3(0, 0.8f, 20.25f), new Vector3(41, 1.6f, 0.5f)),
                (new Vector3(0, 0.8f, -20.25f), new Vector3(41, 1.6f, 0.5f)),
                (new Vector3(20.25f, 0.8f, 0), new Vector3(0.5f, 1.6f, 41)),
                (new Vector3(-20.25f, 0.8f, 0), new Vector3(0.5f, 1.6f, 41)),
            })
            {
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);

                wall.transform.position = place;
                wall.transform.localScale = size;
                tint(wall, new Color(0.49f, 0.55f, 0.71f));
            }

            // A scene of the empty kind has no camera and no light
            if (Camera.main == null)
            {
                new GameObject("Camera", typeof(Camera)).tag = "MainCamera";
            }

            if (RenderSettings.sun == null)
            {
                var light = new GameObject("Light").AddComponent<Light>();

                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50, -30, 0);
            }
        }
    }
}
