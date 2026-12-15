// The shapes of the Unity API that the sample uses, nothing here runs
using System;

namespace UnityEngine
{
    public class SerializeFieldAttribute : Attribute { }

    public class DisallowMultipleComponentAttribute : Attribute { }

    public enum RuntimeInitializeLoadType { SubsystemRegistration }

    public class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { }
    }

    public class Object
    {
        public static void Destroy(Object target) { }
        public static void DontDestroyOnLoad(Object target) { }
    }

    public static class Debug
    {
        public static void LogError(object message) { }
        public static void LogException(System.Exception error) { }
    }

    public class Component : Object
    {
        public Transform transform => null;
        public GameObject gameObject => null;
        public T GetComponent<T>() => default;
    }

    public class Behaviour : Component { }

    public class MonoBehaviour : Behaviour { }

    public class GameObject : Object
    {
        public GameObject(string name, params Type[] components) { }
        public Transform transform => null;
        public string tag { get; set; }
        public T GetComponent<T>() => default;
        public T AddComponent<T>() where T : Component => default;
        public static GameObject CreatePrimitive(PrimitiveType type) => null;
    }

    public enum PrimitiveType { Sphere, Cube, Plane }

    public class Transform : Component
    {
        public Vector3 position { get; set; }
        public Quaternion rotation { get; set; }
        public Vector3 localScale { get; set; }
        public void LookAt(Vector3 target) { }
    }

    public class Renderer : Component
    {
        public Material material { get; set; }
        public Material sharedMaterial { get; set; }
    }

    public class Shader { public static Shader Find(string name) => null; }

    public class Material
    {
        public Material(Material source) { }
        public Material(Shader shader) { }
        public Color color { get; set; }
    }

    public enum LightType { Directional }

    public class Light : Behaviour { public LightType type { get; set; } }

    public static class RenderSettings { public static Light sun => null; }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => new Vector2(0, 0);
    }

    public class Camera : Behaviour
    {
        public static Camera main => null;
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 one => new Vector3(1, 1, 1);
        public static Vector3 zero => new Vector3(0, 0, 0);
        public Vector3 normalized => this;
        public static Vector3 operator +(Vector3 a, Vector3 b) => a;
        public static Vector3 operator *(Vector3 a, float b) => a;
        public static bool operator ==(Vector3 a, Vector3 b) => true;
        public static bool operator !=(Vector3 a, Vector3 b) => false;
        public override bool Equals(object other) => false;
        public override int GetHashCode() => 0;
    }

    public struct Quaternion
    {
        public static Quaternion Euler(float x, float y, float z) => default;
    }

    public struct Color
    {
        public Color(float r, float g, float b) { }
        public static Color yellow => default;
        public static Color HSVToRGB(float h, float s, float v) => default;
    }

    public struct Rect { public Rect(float x, float y, float w, float h) { } }

    public static class Mathf
    {
        public const float Rad2Deg = 57.29578f;
        public static float Clamp(float value, float min, float max) => value;
    }

    public static class Input
    {
        public static float GetAxisRaw(string name) => 0;
    }

    public static class Time
    {
        public static float deltaTime => 0;
    }

    public static class GUI
    {
        public static void Label(Rect position, string text) { }
    }

    public enum SystemLanguage
    {
        Afrikaans, Arabic, Basque, Belarusian, Bulgarian, Catalan, Chinese, Czech, Danish, Dutch, English, Estonian, Faroese, Finnish, French, German, Greek,
        Hebrew, Hungarian, Icelandic, Indonesian, Italian, Japanese, Korean, Latvian, Lithuanian, Norwegian, Polish, Portuguese, Romanian, Russian, SerboCroatian,
        Slovak, Slovenian, Spanish, Swedish, Thai, Turkish, Ukrainian, Vietnamese, ChineseSimplified, ChineseTraditional, Unknown
    }

    public static class Application
    {
        public static string persistentDataPath => "";
        public static bool runInBackground { get; set; }
        public static SystemLanguage systemLanguage => SystemLanguage.English;
    }
}

namespace UnityEngine.Rendering
{
    public class RenderPipelineAsset : UnityEngine.Object
    {
        public virtual UnityEngine.Material defaultMaterial => null;
    }

    public static class GraphicsSettings
    {
        public static RenderPipelineAsset currentRenderPipeline => null;
    }
}

namespace UnityEngine.InputSystem
{
    public class KeyControl { public bool isPressed => false; }

    public class Keyboard
    {
        public static Keyboard current => null;
        public KeyControl wKey, aKey, sKey, dKey, upArrowKey, downArrowKey, leftArrowKey, rightArrowKey;
    }
}

namespace UnityEditor
{
    public static class PlayerSettings
    {
        public static class Android { public static bool forceInternetPermission { get; set; } }
    }
}

namespace UnityEditor.Build.Reporting
{
    public class BuildReport { }
}

namespace UnityEditor.Build
{
    public interface IOrderedCallback { int callbackOrder { get; } }

    public interface IPreprocessBuildWithReport : IOrderedCallback { void OnPreprocessBuild(UnityEditor.Build.Reporting.BuildReport report); }
}
