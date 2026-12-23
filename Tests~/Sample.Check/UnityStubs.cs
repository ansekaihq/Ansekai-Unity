// The shapes of the Unity API that the sample uses, nothing here runs
using System;

namespace UnityEngine
{
    public class SerializeFieldAttribute : Attribute { }

    public class DisallowMultipleComponentAttribute : Attribute { }

    public class TooltipAttribute : Attribute { public TooltipAttribute(string text) { } }

    public enum RuntimeInitializeLoadType { SubsystemRegistration }

    public class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { }
    }

    public class Object
    {
        public string name { get; set; }
        public static void Destroy(Object target) { }
        public static void DontDestroyOnLoad(Object target) { }
        public static T Instantiate<T>(T original, Vector3 position, Quaternion rotation) where T : Object => original;
        public static bool operator ==(Object a, Object b) => true;
        public static bool operator !=(Object a, Object b) => false;
        public override bool Equals(object other) => false;
        public override int GetHashCode() => 0;
    }

    public static class Debug
    {
        public static void LogError(object message) { }
        public static void LogWarning(object message) { }
        public static void LogException(System.Exception error) { }
    }

    public class Component : Object
    {
        public Transform transform => null;
        public GameObject gameObject => null;
        public T GetComponent<T>() => default;
        public T GetComponentInParent<T>() => default;
        public bool TryGetComponent<T>(out T component) { component = default; return false; }
        public T GetComponentInParent<T>(bool inactive) => default;
    }

    public class Behaviour : Component { public bool enabled { get; set; } }

    public class PhysicsMaterial : Object { public float dynamicFriction { get; set; } public float bounciness { get; set; } }

    public class Collider : Component
    {
        public bool enabled { get; set; }
        public bool isTrigger { get; set; }
        public Rigidbody attachedRigidbody => null;
        public PhysicsMaterial sharedMaterial { get; set; }
    }

    public class BoxCollider : Collider { public Vector3 center { get; set; } public Vector3 size { get; set; } }

    public class SphereCollider : Collider { public Vector3 center { get; set; } public float radius { get; set; } }

    public class CapsuleCollider : Collider { public Vector3 center { get; set; } public float radius { get; set; } public float height { get; set; } public int direction { get; set; } }

    public class CharacterController : Collider { public Vector3 center { get; set; } public float radius { get; set; } public float height { get; set; } }

    public class WheelCollider : Collider { }

    public class Mesh : Object { public Vector3[] vertices => null; public int[] triangles => null; }

    public class MeshCollider : Collider { public Mesh sharedMesh { get; set; } public bool convex { get; set; } }

    public class TerrainData : Object
    {
        public int heightmapResolution => 0;
        public Vector3 size => default;
        public float[,] GetHeights(int x, int y, int width, int height) => null;
    }

    public class TerrainCollider : Collider { public TerrainData terrainData { get; set; } }

    public class Rigidbody : Component
    {
        public bool isKinematic { get; set; }
        public float mass { get; set; }
        public Vector3 velocity { get; set; }
        public Vector3 position { get; set; }
        public Quaternion rotation { get; set; }
    }

    public class MonoBehaviour : Behaviour { }

    public class GameObject : Object
    {
        public GameObject(string name, params Type[] components) { }
        public Transform transform => null;
        public string tag { get; set; }
        public UnityEngine.SceneManagement.Scene scene => default;
        public T GetComponent<T>() => default;
        public T[] GetComponentsInChildren<T>(bool inactive) => null;
        public T AddComponent<T>() where T : Component => default;
        public static GameObject CreatePrimitive(PrimitiveType type) => null;
    }

    public enum PrimitiveType { Sphere, Cube, Plane }

    public class Transform : Component
    {
        public Vector3 position { get; set; }
        public Quaternion rotation { get; set; }
        public Vector3 localScale { get; set; }
        public Vector3 lossyScale => default;
        public void LookAt(Vector3 target) { }
        public void SetPositionAndRotation(Vector3 position, Quaternion rotation) { }
        public Vector3 TransformPoint(Vector3 point) => point;
        public Vector3 TransformVector(Vector3 vector) => vector;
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
        public float this[int index] => x;
        public static Vector3 Scale(Vector3 a, Vector3 b) => a;
        public static Vector3 operator +(Vector3 a, Vector3 b) => a;
        public static Vector3 operator -(Vector3 a, Vector3 b) => a;
        public static Vector3 operator *(Vector3 a, float b) => a;
        public static Vector3 operator /(Vector3 a, float b) => a;
        public static bool operator ==(Vector3 a, Vector3 b) => true;
        public static bool operator !=(Vector3 a, Vector3 b) => false;
        public override bool Equals(object other) => false;
        public override int GetHashCode() => 0;
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity => default;
        public static Quaternion Euler(float x, float y, float z) => default;
        public static Quaternion operator *(Quaternion a, Quaternion b) => a;
        public static Vector3 operator *(Quaternion a, Vector3 b) => b;
        public static Quaternion Inverse(Quaternion rotation) => rotation;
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
        public static float Max(float a, float b) => a;
        public static float Abs(float value) => value;
    }

    public static class Input
    {
        public static float GetAxisRaw(string name) => 0;
    }

    public static class Random
    {
        public static float Range(float min, float max) => min;
    }

    public static class Time
    {
        public static float deltaTime => 0;
        public static float unscaledTime => 0;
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
        public static string dataPath => "";
        public static string unityVersion => "";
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

namespace UnityEngine.SceneManagement
{
    public struct Scene
    {
        public string name => "";
        public bool isLoaded => true;
        public UnityEngine.GameObject[] GetRootGameObjects() => null;
    }

    public static class SceneManager
    {
        public static int sceneCount => 0;
        public static Scene GetActiveScene() => default;
        public static Scene GetSceneAt(int index) => default;
    }
}

namespace UnityEngine
{
    public struct GUIContent { public GUIContent(string text, string tooltip) { } }

    public static class GUILayout
    {
        public static bool Button(string text) => false;
    }

    public class ScriptableObject : Object { }
}

namespace UnityEditor.SceneManagement
{
    public static class EditorSceneManager
    {
        public static bool MarkSceneDirty(UnityEngine.SceneManagement.Scene scene) => true;
    }
}

namespace UnityEditor
{
    public class SerializedProperty { public string stringValue { get; set; } }

    public class SerializedObject
    {
        public SerializedObject(UnityEngine.Object target) { }
        public SerializedProperty FindProperty(string path) => null;
        public bool ApplyModifiedProperties() => true;
    }

    public class MenuItem : System.Attribute { public MenuItem(string path) { } }

    public enum MessageType { None, Info }

    public class EditorWindow : UnityEngine.ScriptableObject
    {
        public static T GetWindow<T>(bool utility, string title) where T : EditorWindow => null;
        public void Show() { }
        public void Repaint() { }
    }

    public static class EditorPrefs
    {
        public static string GetString(string key, string fallback) => fallback;
        public static void SetString(string key, string value) { }
        public static void DeleteKey(string key) { }
    }

    public static class SessionState
    {
        public static string GetString(string key, string fallback) => fallback;
        public static void SetString(string key, string value) { }
    }

    public static class EditorGUILayout
    {
        public static void HelpBox(string text, MessageType type) { }
        public static string TextField(string label, string text) => text;
        public static string PasswordField(UnityEngine.GUIContent label, string text) => text;
    }

    public static class EditorGUI
    {
        public sealed class DisabledScope : System.IDisposable
        {
            public DisabledScope(bool disabled) { }
            public void Dispose() { }
        }
    }
}
