using UnityEngine;

namespace ansekai
{
    // The vector of the core, which has no reference to Unity, and the Vector3 of Unity
    public static class AnsekaiUnityExtensions
    {
        public static Vector3 to_unity(this Vec3 vector)
        {
            return new Vector3(vector.x, vector.y, vector.z);
        }

        public static Vec3 to_vec3(this Vector3 vector)
        {
            return new Vec3(vector.x, vector.y, vector.z);
        }

        // A Vector3 as JSON the server reads as a vector, to put in a message of a room or a value of the Realtime Database
        public static JsonValue to_json_value(this Vector3 vector)
        {
            return JsonValue.of(vector.to_vec3());
        }
    }
}
