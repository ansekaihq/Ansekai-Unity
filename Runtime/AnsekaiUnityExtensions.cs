using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

        static readonly Dictionary<SystemLanguage, string> kLanguages = new Dictionary<SystemLanguage, string>
        {
            [SystemLanguage.Arabic] = "ar", [SystemLanguage.Bulgarian] = "bg", [SystemLanguage.ChineseSimplified] = "zh-Hans", [SystemLanguage.ChineseTraditional] = "zh-Hant",
            [SystemLanguage.Chinese] = "zh", [SystemLanguage.Czech] = "cs", [SystemLanguage.Danish] = "da", [SystemLanguage.Dutch] = "nl", [SystemLanguage.English] = "en",
            [SystemLanguage.Finnish] = "fi", [SystemLanguage.French] = "fr", [SystemLanguage.German] = "de", [SystemLanguage.Greek] = "el", [SystemLanguage.Hebrew] = "he",
            [SystemLanguage.Hungarian] = "hu", [SystemLanguage.Indonesian] = "id", [SystemLanguage.Italian] = "it", [SystemLanguage.Japanese] = "ja", [SystemLanguage.Korean] = "ko",
            [SystemLanguage.Norwegian] = "no", [SystemLanguage.Polish] = "pl", [SystemLanguage.Portuguese] = "pt", [SystemLanguage.Romanian] = "ro", [SystemLanguage.Russian] = "ru",
            [SystemLanguage.Spanish] = "es", [SystemLanguage.Swedish] = "sv", [SystemLanguage.Thai] = "th", [SystemLanguage.Turkish] = "tr", [SystemLanguage.Ukrainian] = "uk",
            [SystemLanguage.Vietnamese] = "vi",
        };

        // The language of the device as the panel writes it, empty when Unity doesn't know it and the game gets its default one
        public static string device_language()
        {
            return kLanguages.TryGetValue(Application.systemLanguage, out string code) ? code : "";
        }

        // Load the texts and remote config in the language of the device
        public static ulong load_device_language(this Content content, Action<Reply<bool>> done)
        {
            return content.load(device_language(), done);
        }

        public static Task<Reply<bool>> load_device_language_async(this Content content, CancellationToken cancel = default)
        {
            return content.load_async(device_language(), cancel);
        }
    }
}
