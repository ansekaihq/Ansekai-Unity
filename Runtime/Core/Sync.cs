namespace ansekai
{
    // The shape of an object, an older server checks its moves with it
    public enum SyncShape
    {
        Capsule = 0, // Upright, radius and the height of its straight part
        Sphere = 1,  // radius
        Box = 2      // size
    }

    // A rotation as x, y, z, w
    public readonly struct Quat
    {
        public readonly float x;
        public readonly float y;
        public readonly float z;
        public readonly float w;

        public Quat(float x, float y, float z, float w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        public static Quat identity => new Quat(0, 0, 0, 1);

        public override string ToString() => "(" + x + ", " + y + ", " + z + ", " + w + ")";
    }

    // What a synced object is. Every place is on the axes of the server: y up, right handed, meters; AnsekaiSync turns those of Unity
    // What a prefab is checked with, its shape, speed, step and skin, is set in the panel for the template of the room; the ones here only count on servers
    // up to Ansekai 1.18
    public sealed class SyncOptions
    {
        // What other clients make for it, like the name of a prefab, null for none
        public string prefab;

        // JSON up to 1 KB other clients get with it
        public JsonValue data;

        public SyncShape shape = SyncShape.Capsule;
        public float radius = 0.4f;

        // The straight part of a capsule
        public float height = 1;

        // The size of a box
        public Vec3 box = new Vec3(1, 1, 1);

        // Of the shape, from the place of the object
        public Vec3 center;

        // Meters a second at most on such a server, 0 checks no speed
        public float max_speed;

        // Stairs as high as this are no wall
        public float step = 0.3f;

        // Touching a wall this close is no hit
        public float skin = 0.08f;

        // Where it starts
        public Vec3 position;
        public Quat rotation = Quat.identity;
    }

    // Where an object is, how it is turned and how fast it goes
    public readonly struct SyncPose
    {
        public readonly Vec3 position;
        public readonly Quat rotation;
        public readonly Vec3 velocity;

        public SyncPose(Vec3 position, Quat rotation, Vec3 velocity)
        {
            this.position = position;
            this.rotation = rotation;
            this.velocity = velocity;
        }

        // The pose in an event of a room, {"position", "rotation", "velocity"} as vectors and arrays
        public static SyncPose from_json(JsonValue json)
        {
            return new SyncPose(vector(json["position"]), turn(json["rotation"]), vector(json["velocity"]));
        }

        static Vec3 vector(JsonValue json)
        {
            var values = json.kind == JsonKind.Object ? json["$v"] : json;

            return new Vec3((float)values[0].as_number(), (float)values[1].as_number(), (float)values[2].as_number());
        }

        static Quat turn(JsonValue json)
        {
            return json.kind == JsonKind.Array ? new Quat((float)json[0].as_number(), (float)json[1].as_number(), (float)json[2].as_number(), (float)json[3].as_number(1)) : Quat.identity;
        }
    }
}
