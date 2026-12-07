using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace ansekai.samples
{
    // Cube Party: every player is a cube in one arena, the room drops glowing gems and the first cube on one gets the point
    // Put this script on an empty object of an empty scene, fill in the url and the game key, and press play. Everything else is made here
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
        const float kSendEvery = 0.05f;
        const float kArena = 19f;

        sealed class Cube
        {
            public GameObject body;
            public readonly Timeline line = new Timeline(4);   // x, y, z and a turn
            public string name = "Cube";
            public int score;
        }

        AnsekaiClient client_;
        Room room_;
        string me_;
        Cube mine_;
        float since_send_;
        bool placed_;
        string status_ = "Connecting...";
        readonly Dictionary<string, Cube> cubes_ = new Dictionary<string, Cube>();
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
                    break;
                case RoomEventType.State:
                    apply(change.data);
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

        // What the code of the room wrote: the cubes of the players and the gems, and what it removed
        void apply(JsonValue change)
        {
            double time = change["time"].as_number();

            foreach (var key in change["set"].keys())
            {
                var value = change["set"][key];

                if (key.StartsWith("players/"))
                {
                    var cube = cube_of(key.Substring("players/".Length), value["hue"].as_number());

                    if (value["at"].try_vec3(out Vec3 at))
                    {
                        if (cube == mine_)
                        {
                            // The room places our cube once, after that we move it ourselves and the room only checks the moves
                            if (!placed_)
                            {
                                cube.body.transform.position = new Vector3(at.x, at.y, at.z);
                                placed_ = true;
                            }
                        }
                        else
                        {
                            cube.line.push(time, new[] { at.x, at.y, at.z, value["yaw"].as_number() });
                        }
                    }

                    cube.name = value["name"].as_string("Cube");
                    cube.score = (int)value["score"].as_long();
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

                    gem.transform.position = new Vector3(place.x, place.y, place.z);
                }
            }

            foreach (var item in change["removed"].items())
            {
                string key = item.as_string();

                if (key != null && key.StartsWith("players/") && cubes_.TryGetValue(key.Substring("players/".Length), out Cube gone))
                {
                    Destroy(gone.body);
                    cubes_.Remove(key.Substring("players/".Length));
                }
            }
        }

        Cube cube_of(string id, double hue)
        {
            if (cubes_.TryGetValue(id, out Cube cube))
            {
                return cube;
            }

            cube = new Cube { body = GameObject.CreatePrimitive(PrimitiveType.Cube) };
            tint(cube.body, Color.HSVToRGB((float)(hue / 360.0), 0.7f, 0.9f));
            cubes_[id] = cube;

            if (id == me_)
            {
                mine_ = cube;
            }

            return cube;
        }

        void Update()
        {
            // The callbacks of the SDK run here, on the main thread, so they can touch the scene
            client_?.poll();

            if (room_ == null)
            {
                return;
            }

            // Others are drawn a little behind the room, on their timelines, so they move smoothly
            var now = new double[4];

            foreach (var pair in cubes_)
            {
                if (pair.Value != mine_ && pair.Value.line.sample(room_.render_time(), now, 1u << 3))
                {
                    pair.Value.body.transform.position = new Vector3((float)now[0], (float)now[1], (float)now[2]);
                    pair.Value.body.transform.rotation = Quaternion.Euler(0, (float)now[3] * Mathf.Rad2Deg, 0);
                }
            }

            if (mine_ == null || !placed_)
            {
                return;
            }

            // Our own cube moves at once, the room checks the move and holds a cube that cheats back
            var keys = read_move();
            var step = new Vector3(keys.x, 0, keys.y).normalized * (kSpeed * Time.deltaTime);
            var place = mine_.body.transform.position + step;

            place.x = Mathf.Clamp(place.x, -kArena, kArena);
            place.z = Mathf.Clamp(place.z, -kArena, kArena);
            mine_.body.transform.position = place;

            since_send_ += Time.deltaTime;

            if (since_send_ >= kSendEvery)
            {
                since_send_ = 0;
                room_.input(JsonValue.make_object().set("kind", "move").set("at", JsonValue.of(new Vec3(place.x, place.y, place.z))).set("yaw", 0));
            }

            var camera = Camera.main;

            if (camera != null)
            {
                camera.transform.position = mine_.body.transform.position + new Vector3(0, 12, -9);
                camera.transform.LookAt(mine_.body.transform.position);
            }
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

            foreach (var pair in cubes_)
            {
                GUI.Label(new Rect(10, 36 + row++ * 20, 300, 20), pair.Value.name + ": " + pair.Value.score + (pair.Value == mine_ ? "  (you)" : ""));
            }
        }

        void OnDestroy()
        {
            room_?.leave();
            client_?.Dispose();
        }

        void make_arena()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);

            floor.transform.localScale = new Vector3(4, 1, 4);
            tint(floor, new Color(0.2f, 0.22f, 0.3f));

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
