using System;

namespace UnityEngine
{
    [Serializable]
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }

    [Serializable]
    public struct Vector3
    {        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 one => new Vector3(1f, 1f, 1f);
        public static Vector3 zero => new Vector3(0f, 0f, 0f);
        public static Vector3 up => new Vector3(0f, 1f, 0f);
        public static Vector3 down => new Vector3(0f, -1f, 0f);
        public static Vector3 right => new Vector3(1f, 0f, 0f);
        public static Vector3 left => new Vector3(-1f, 0f, 0f);
        public static Vector3 forward => new Vector3(0f, 0f, 1f);
        public static Vector3 back => new Vector3(0f, 0f, -1f);
        public float magnitude => (float)System.Math.Sqrt((x * x) + (y * y) + (z * z));
        public float sqrMagnitude => (x * x) + (y * y) + (z * z);
        public Vector3 normalized => magnitude > 0f ? new Vector3(x / magnitude, y / magnitude, z / magnitude) : this;
        public void Normalize() { float m = magnitude; if (m > 0f) { x /= m; y /= m; z /= m; } }
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static float Distance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return (float)System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator *(Vector3 a, float d) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator *(float d, Vector3 a) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator /(Vector3 a, float d) => new Vector3(a.x / d, a.y / d, a.z / d);
        public static Vector3 operator -(Vector3 v) => new Vector3(-v.x, -v.y, -v.z);
        public static bool operator ==(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public override bool Equals(object obj) => obj is Vector3 v && this == v;
        public override int GetHashCode() => x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2);
        public static float Dot(Vector3 a, Vector3 b) => (a.x * b.x) + (a.y * b.y) + (a.z * b.z);
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(
            (a.y * b.z) - (a.z * b.y), (a.z * b.x) - (a.x * b.z), (a.x * b.y) - (a.y * b.x));
        public static Vector3 ProjectOnPlane(Vector3 vector, Vector3 planeNormal)
        {
            Vector3 n = planeNormal.normalized;
            return vector - (n * Dot(vector, n));
        }
        public static float Angle(Vector3 a, Vector3 b)
        {
            float denom = a.magnitude * b.magnitude;
            if (denom <= 0f)
            {
                return 0f;
            }

            float c = Dot(a, b) / denom;
            c = c < -1f ? -1f : (c > 1f ? 1f : c);
            return (float)System.Math.Acos(c) * 57.29578f;
        }

        public override string ToString() => x + "," + y + "," + z;

        public string ToString(string format) => x.ToString(format) + "," + y.ToString(format) + "," + z.ToString(format);
    }

    public sealed class Transform
    {
        public Transform parent;
        public Vector3 position;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 localScale;
        public Matrix4x4 localToWorldMatrix => Matrix4x4.identity;
        public Vector3 lossyScale => localScale;
        public Quaternion rotation;
        public Vector3 right => new Vector3(1f, 0f, 0f);
        public Vector3 up => new Vector3(0f, 1f, 0f);
        public Vector3 forward => new Vector3(0f, 0f, 1f);
        public GameObject gameObject => new GameObject();
        public Vector3 InverseTransformPoint(Vector3 worldPoint) => worldPoint - position;
        public Vector3 InverseTransformDirection(Vector3 worldDirection) => worldDirection;
        public Vector3 TransformPoint(Vector3 localPoint) => localPoint + position;
        public Vector3 TransformDirection(Vector3 localDirection) => localDirection;
        public T GetComponent<T>() => default;
        public void SetParent(Transform p, bool worldPositionStays) { parent = p; }
    }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b) { this.r = r; this.g = g; this.b = b; a = 1f; }
        public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color Lerp(Color a, Color b, float t)
        {
            t = t < 0f ? 0f : (t > 1f ? 1f : t);
            return new Color(a.r + ((b.r - a.r) * t), a.g + ((b.g - a.g) * t), a.b + ((b.b - a.b) * t), a.a + ((b.a - a.a) * t));
        }
        public static Color white => new Color(1f, 1f, 1f, 1f);
        public static Color gray => new Color(0.5f, 0.5f, 0.5f, 1f);
        public static Color magenta => new Color(1f, 0f, 1f, 1f);
        /// <summary>Unity converts sRGB → linear; the stub keeps the same numbers (data presets only).</summary>
        public Color linear => this;
        public static Color operator *(Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);
        public static Color operator *(Color a, float d) => new Color(a.r * d, a.g * d, a.b * d, a.a * d);
        public static bool operator ==(Color a, Color b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        public static bool operator !=(Color a, Color b) => !(a == b);
        public override bool Equals(object obj) => obj is Color c && this == c;
        public override int GetHashCode() => r.GetHashCode() ^ (g.GetHashCode() << 2) ^ (b.GetHashCode() >> 2) ^ (a.GetHashCode() << 1);
    }

    [Serializable]
    public struct Vector4
    {
        public float x, y, z, w;
        public Vector4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion Inverse(Quaternion q) => q;
        public static Quaternion Euler(float x, float y, float z) => new Quaternion();
        public static Quaternion LookRotation(Vector3 forward) => new Quaternion();
        public static Quaternion LookRotation(Vector3 forward, Vector3 up) => new Quaternion();
        public static Quaternion AngleAxis(float angle, Vector3 axis) => new Quaternion();
        public static Quaternion FromToRotation(Vector3 from, Vector3 to) => new Quaternion();
        public static Quaternion identity => new Quaternion();
        public static Vector3 operator *(Quaternion q, Vector3 v) => v;
        public static Quaternion operator *(Quaternion a, Quaternion b) => new Quaternion();
        public static bool operator ==(Quaternion a, Quaternion b) => a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w;
        public static bool operator !=(Quaternion a, Quaternion b) => !(a == b);
        public override bool Equals(object obj) => obj is Quaternion q && this == q;
        public override int GetHashCode() => x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2) ^ (w.GetHashCode() << 1);
    }

    public class GameObject
    {
        public string name;
        public int layer;
        public Transform transform => new Transform();
        public bool activeSelf;
        public GameObject() { }
        public GameObject(string name) { this.name = name; }
        public static GameObject CreatePrimitive(PrimitiveType type) => new GameObject("Primitive");
        public T GetComponent<T>() => default;
        public void SetActive(bool value) { activeSelf = value; }
        public T AddComponent<T>() where T : new() => new T();
    }

    public class Component : Object
    {
        public GameObject gameObject => new GameObject();
        public Transform transform => gameObject.transform;
        public string name => gameObject.name;
        public T GetComponent<T>() => default;
    }

    public class Behaviour : Component
    {
        public bool enabled;
    }

    public class MonoBehaviour : Behaviour
    {
        public T[] GetComponentsInChildren<T>(bool includeInactive) => new T[0];
        public static void Destroy(GameObject target) { }
        public static void Destroy(Material target) { }
        public static void Destroy(Component target) { }
        public static void Destroy(Texture2D target) { }
        public static void Destroy(ScriptableObject target) { }
    }

    public static class Application
    {
        public static string streamingAssetsPath => string.Empty;
        public static bool isPlaying => false;
        public static bool isFocused => true;
        public static System.Threading.CancellationToken exitCancellationToken => System.Threading.CancellationToken.None;
    }

    public static class Screen
    {
        public static int width => 1920;
        public static int height => 1080;
    }

    public enum PrimitiveType { Sphere, Quad }

    public class Object
    {
        public static void Destroy(Object target) { }
        public static void Destroy(Component target) { }

        /// <summary>Scene-search stub: the harness has no scene, always null.</summary>
        public static T FindAnyObjectByType<T>() where T : Object => null;

        public static T FindFirstObjectByType<T>() where T : Object => null;
    }

    public class ScriptableObject : Object
    {
        public string name;

        public static T CreateInstance<T>() where T : ScriptableObject, new() => new T();
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string menuName;
        public string fileName;
        public int order;
    }

    public class Light : Component
    {
        public float intensity;
        public Color color;
    }

    public class Component2 { }

    public class Collider : Component { }

    public class Mesh
    {
        public Vector3[] vertices;
        public Vector3[] normals;
        public Color[] colors;
        public int[] triangles;
        public Vector2[] uv;
        public int subMeshCount = 1;
        public Bounds bounds;
        public void MarkDynamic() { }
        public void Clear() { }
        public void RecalculateNormals() { }
        public void RecalculateBounds() { }
        public void SetUVs(int channel, System.Collections.Generic.List<Vector2> uvs) { }
        public void SetUVs(int channel, System.Collections.Generic.List<Vector3> uvs) { }
        public void SetUVs(int channel, System.Collections.Generic.List<Vector4> uvs) { }
    }

    public struct Bounds
    {
        public Vector3 center;
        public Vector3 size;
        public void Expand(float amount)
        {
            size = new Vector3(size.x + (2f * amount), size.y + (2f * amount), size.z + (2f * amount));
        }
    }

    public struct Matrix4x4
    {
        public static Matrix4x4 identity => new Matrix4x4();
        public static Matrix4x4 TRS(Vector3 position, Quaternion rotation, Vector3 scale) => new Matrix4x4();
        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b) => new Matrix4x4();
        public Vector3 MultiplyPoint3x4(Vector3 point) => point;
        public Vector3 MultiplyVector(Vector3 vector) => vector;
    }

    public sealed class MaterialPropertyBlock
    {
    }

    public static class Graphics
    {
        public const int maxDrawMeshInstancedInstancesCount = 1023;
        public static void DrawMeshInstanced(Mesh mesh, int submeshIndex, Material material, Matrix4x4[] matrices, int count) { }
        public static void DrawMeshInstanced(
            Mesh mesh, int submeshIndex, Material material, Matrix4x4[] matrices, int count,
            MaterialPropertyBlock properties, UnityEngine.Rendering.ShadowCastingMode castShadows, bool receiveShadows, int layer) { }
    }

    public class MeshFilter : Component
    {
        public Mesh sharedMesh;
    }

    public class MeshRenderer : Renderer
    {
        public Material sharedMaterial;
        public UnityEngine.Rendering.ShadowCastingMode shadowCastingMode;
        public bool receiveShadows;
    }

    public class Shader
    {
        public string name;
        public static Shader Find(string name) => new Shader();
        public static void SetGlobalVector(string name, Vector3 value) { }
        public static void SetGlobalFloat(string name, float value) { }
        public static void SetGlobalColor(string name, Color value) { }
        public static void SetGlobalInt(string name, int value) { }
        public static void SetGlobalTexture(string name, Texture2D value) { }
    }

    public class Material
    {
        public Color color;
        public Shader shader;
        public bool enableInstancing;
        public Material(Shader shader) { this.shader = shader; }
        public Material(Material source) { shader = source?.shader; color = source != null ? source.color : default; }
        public void SetColor(string name, Color value) { }
        public void SetFloat(string name, float value) { }
        public void SetVector(string name, Vector4 value) { }
        public void SetTexture(string name, Texture2D value) { }
    }

    public enum FilterMode { Point, Bilinear, Trilinear }

    public enum TextureWrapMode { Repeat, Clamp, Mirror }

    public enum TextureFormat { Alpha8, RGBA32, ARGB32, RGB24, RGBAHalf, RGBAFloat, RFloat }

    public class Texture2D
    {
        public FilterMode filterMode;
        public TextureWrapMode wrapMode;
        public static Texture2D whiteTexture => new Texture2D(1, 1);
        public Texture2D(int width, int height) { }
        public Texture2D(int width, int height, TextureFormat format, bool mipChain) { }
        public Texture2D(int width, int height, TextureFormat format, bool mipChain, bool linear) { }
        public void SetPixels(Color[] pixels) { }
        public void Apply() { }
    }

    public class Camera : Component
    {
        public float nearClipPlane;
        public float farClipPlane;
        public Color backgroundColor;
        public Rendering.CameraClearFlags clearFlags = Rendering.CameraClearFlags.Skybox;
        public static Camera main => new Camera();
        public Vector3 WorldToViewportPoint(Vector3 worldPoint) => worldPoint;
        public Vector3 WorldToScreenPoint(Vector3 worldPoint) => worldPoint;
    }

    public class Renderer : Component
    {
        public bool isVisible;
        public bool enabled;
    }

    public static class Vector3Ops
    {
    }

    public static class Input
    {
        public static bool GetMouseButton(int button) => false;
        public static bool GetMouseButtonDown(int button) => false;
        public static bool GetKeyDown(KeyCode key) => false;
        public static bool GetKeyUp(KeyCode key) => false;
        public static bool GetKey(KeyCode key) => false;
        public static float GetAxis(string axis) => 0f;
        public static float GetAxisRaw(string axis) => 0f;
        public static Vector2 mousePosition => new Vector2(0f, 0f);
        public static Vector2 mouseScrollDelta => new Vector2(0f, 0f);
    }

    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
    }

    public delegate void WindowFunction(int id);

    public enum FontStyle { Normal, Bold, Italic, BoldAndItalic }

    public enum TextAnchor
    {
        UpperLeft, UpperCenter, UpperRight,
        MiddleLeft, MiddleCenter, MiddleRight,
        LowerLeft, LowerCenter, LowerRight
    }

    public sealed class RectOffset
    {
        public int left, right, top, bottom;
        public RectOffset() { }
        public RectOffset(int left, int right, int top, int bottom) { this.left = left; this.right = right; this.top = top; this.bottom = bottom; }
    }

    public class GUIStyleState
    {
        public Color textColor;
        public Texture2D background;
    }

    public class GUIStyle
    {
        public int fontSize;
        public FontStyle fontStyle;
        public bool wordWrap;
        public TextAnchor alignment;
        public RectOffset padding = new RectOffset();
        public RectOffset margin = new RectOffset();
        public RectOffset border = new RectOffset();
        public float fixedWidth;
        public float fixedHeight;
        public bool stretchWidth = true;
        public bool stretchHeight = true;
        public GUIStyleState normal = new GUIStyleState();
        public GUIStyleState hover = new GUIStyleState();
        public GUIStyleState active = new GUIStyleState();
        public GUIStyleState onNormal = new GUIStyleState();
        public GUIStyleState onHover = new GUIStyleState();
        public GUIStyleState onActive = new GUIStyleState();
        public GUIStyle() { }
        public GUIStyle(GUIStyle other) { }
    }

    public class GUISkin : Object
    {
        public GUIStyle label = new GUIStyle();
        public GUIStyle box = new GUIStyle();
        public GUIStyle button = new GUIStyle();
        public GUIStyle window = new GUIStyle();
        public GUIStyle horizontalSlider = new GUIStyle();
        public GUIStyle horizontalSliderThumb = new GUIStyle();
    }

    public static class GUI
    {
        public static GUISkin skin { get; } = new GUISkin();
        public static void Label(Rect position, string text) { }
        public static void Label(Rect position, string text, GUIStyle style) { }
        public static void Box(Rect position, string text) { }
        public static void Box(Rect position, string text, GUIStyle style) { }
        public static void DragWindow(Rect position) { }
        public static Rect Window(int id, Rect clientRect, WindowFunction func, string text) => clientRect;
        public static Rect Window(int id, Rect clientRect, WindowFunction func, string text, GUIStyle style) => clientRect;
    }

    public static class GUILayout
    {
        public static Rect Window(int id, Rect screenRect, WindowFunction func, string text) => screenRect;
        public static Rect Window(int id, Rect screenRect, WindowFunction func, string text, GUIStyle style) => screenRect;
        public static Vector2 BeginScrollView(Vector2 scrollPosition, params GUILayoutOption[] options) => scrollPosition;
        public static void EndScrollView() { }
        public static void BeginHorizontal(params GUILayoutOption[] options) { }
        public static void EndHorizontal() { }
        public static void Label(string text, params GUILayoutOption[] options) { }
        public static void Label(string text, GUIStyle style, params GUILayoutOption[] options) { }
        public static bool Toggle(bool value, string text, params GUILayoutOption[] options) => value;
        public static bool Toggle(bool value, string text, GUIStyle style, params GUILayoutOption[] options) => value;
        public static bool Button(string text, params GUILayoutOption[] options) => false;
        public static bool Button(string text, GUIStyle style, params GUILayoutOption[] options) => false;
        public static float HorizontalSlider(float value, float leftValue, float rightValue, params GUILayoutOption[] options) => value;
        public static float HorizontalSlider(float value, float leftValue, float rightValue, GUIStyle slider, GUIStyle thumb) => value;
        public static void Space(float pixels) { }
        public static GUILayoutOption Width(float width) => new GUILayoutOption();
        public static GUILayoutOption Height(float height) => new GUILayoutOption();
    }

    public sealed class GUILayoutOption
    {
    }

    public struct Ray
    {
        public Vector3 origin;
        public Vector3 direction;
        public Ray(Vector3 origin, Vector3 direction) { this.origin = origin; this.direction = direction; }
    }

    public struct RaycastHit
    {
        public Transform transform;
        public Collider collider;
    }

    public static class Physics
    {
        public static bool Raycast(Ray ray, out RaycastHit hitInfo, float maxDistance)
        {
            hitInfo = default;
            return false;
        }
    }

    public enum CursorLockMode { None, Locked }

    public enum KeyCode { Alpha1 = 49, Alpha2 = 50, Alpha3 = 51, Alpha4 = 52, Alpha5 = 53, Alpha6 = 54, Alpha7 = 55, Alpha8 = 56, Alpha9 = 57, Escape = 27, LeftShift = 304, RightControl = 305, LeftControl = 306, LeftAlt = 308, RightAlt = 309, P = 112, E = 101, I = 105, F10 = 291, W = 119, A = 97, S = 115, D = 100, H = 104, R = 114, Z = 122, C = 99, Space = 32 }

    public static class Cursor
    {
        public static CursorLockMode lockState;
        public static bool visible;
    }

    public static class Mathf
    {
        public const float Deg2Rad = 0.0174532924f;
        public const float Rad2Deg = 57.29578f;
        public const float PI = 3.14159274f;
        public const float Infinity = float.PositiveInfinity;
        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Max(float a, float b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Abs(float v) => v >= 0f ? v : -v;
        public static int Abs(int v) => v >= 0 ? v : -v;
        public static float Sqrt(float v) => (float)System.Math.Sqrt(v);
        public static float Sin(float v) => (float)System.Math.Sin(v);
        public static float Cos(float v) => (float)System.Math.Cos(v);
        public static float Tan(float radians) => (float)System.Math.Tan(radians);
        public static float Asin(float v) => (float)System.Math.Asin(v);
        public static float Acos(float v) => (float)System.Math.Acos(v);
        public static float Atan(float v) => (float)System.Math.Atan(v);
        public static float Atan2(float y, float x) => (float)System.Math.Atan2(y, x);
        public static float Lerp(float a, float b, float t) => a + ((b - a) * t);
        public static float Pow(float v, float p) => (float)System.Math.Pow(v, p);
        public static float Exp(float v) => (float)System.Math.Exp(v);
        public static float Floor(float v) => (float)System.Math.Floor(v);
        public static int FloorToInt(float v) => (int)System.Math.Floor(v);
        public static float Ceil(float v) => (float)System.Math.Ceiling(v);
        public static int CeilToInt(float v) => (int)System.Math.Ceiling(v);
        public static int RoundToInt(float v) => (int)System.Math.Round(v);
        public static float Sign(float v) => v >= 0f ? 1f : -1f;
        public static float InverseLerp(float a, float b, float v) => a == b ? 0f : Clamp01((v - a) / (b - a));
        public static float SmoothStep(float from, float to, float t)
        {
            t = Clamp01((t - from) / (to - from));
            return t * t * (3f - (2f * t));
        }
    }

    public static class ColorUtility
    {
        public static bool TryParseHtmlString(string htmlString, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(htmlString))
            {
                return false;
            }

            string s = htmlString.TrimStart('#');
            if (s.Length < 6)
            {
                return false;
            }

            try
            {
                color = new Color(
                    Convert.ToInt32(s.Substring(0, 2), 16) / 255f,
                    Convert.ToInt32(s.Substring(2, 2), 16) / 255f,
                    Convert.ToInt32(s.Substring(4, 2), 16) / 255f,
                    s.Length >= 8 ? Convert.ToInt32(s.Substring(6, 2), 16) / 255f : 1f);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
            catch (OverflowException)
            {
                return false;
            }
        }
    }

    public sealed class LineRenderer
    {
        public int positionCount;
        public void SetPositions(Vector3[] p) { }
    }

    public static class Debug
    {
        public static void Log(object m) { }
        public static void LogWarning(object m) { }
        public static void LogError(object m) { }

        /// <summary>Context overload used by Unity unit tests; the harness only needs the
        /// signature of Debug.LogWarning(msg, this) below (checked by arguments).</summary>
        public static void LogWarning(object m, Object context) { }
    }

    public sealed class HeaderAttribute : Attribute
    {
        public HeaderAttribute(string h) { }
    }

    public sealed class TooltipAttribute : Attribute
    {
        public TooltipAttribute(string t) { }
    }

    public sealed class RangeAttribute : Attribute
    {
        public RangeAttribute(float min, float max) { }
    }

    public sealed class MinAttribute : Attribute
    {
        public MinAttribute(float min) { }
    }

    public sealed class ContextMenuAttribute : Attribute
    {
        public ContextMenuAttribute(string itemName) { }
    }

    public sealed class DefaultExecutionOrderAttribute : Attribute
    {
        public DefaultExecutionOrderAttribute(int order) { }
    }

    public enum RuntimeInitializeLoadType
    {
        AfterSceneLoad, BeforeSceneLoad, AfterAssembliesLoaded, BeforeSplashScreen, SubsystemRegistration
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute() { }
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) { }
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class ExecuteAlwaysAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class DisallowMultipleComponentAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class RequireComponentAttribute : Attribute
    {
        public RequireComponentAttribute(Type requiredComponent) { }
    }

    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public sealed class TextAreaAttribute : Attribute
    {
        public TextAreaAttribute() { }
        public TextAreaAttribute(int minLines, int maxLines) { }
    }

    public static class Time
    {
        public static float deltaTime => 0.016f;
        public static float time => 1f;
        public static float unscaledTime => 1f;
        public static int frameCount => 100;
    }

    public static class SystemInfo
    {
        public static int processorCount => 4;
    }
}

namespace UnityEngine.Serialization
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class FormerlySerializedAsAttribute : Attribute
    {
        public FormerlySerializedAsAttribute(string oldName) { }
    }
}

namespace Galilego.Universe
{
    /// <summary>
    /// Debug-menu stub. The real CheatMenu is an IMGUI MonoBehaviour pulling
    /// FlightBenchmark → SurfacePerf → ProfilerRecorder/Resources/SystemInfo, most of
    /// which is meaningless here. The harness needs exactly one member: PlayerController
    /// reads CheatMenu.NoclipSpeed, and FindAnyObjectByType returns null, so noclip
    /// branches never execute.
    /// </summary>
    public sealed class CheatMenu : UnityEngine.MonoBehaviour
    {
        public double NoclipSpeed = 50d;
    }

    /// <summary>
    /// Settings-menu stub. The real SettingsMenu is an IMGUI MonoBehaviour with the
    /// whole graphics/audio/key-binding UI; the harness needs exactly one member:
    /// PlayerInput gates every query with "the menu is open".
    /// </summary>
    public sealed class SettingsMenu : UnityEngine.MonoBehaviour
    {
        public static bool IsOpen { get { return false; } }
    }

    /// <summary>Stub of the action enum: input is asked by action, not by physical key.</summary>
    internal enum GameAction
    {
        MoveForward, MoveBack, MoveLeft, MoveRight, Jump, Sprint, Descend, Interact, Lean,
        PitchUp, PitchDown, YawRight, YawLeft, RollRight, RollLeft,
        TransRight, TransLeft, TransUp, TransDown, TransForward, TransBack,
        ThrottleUp, ThrottleDown, ThrottleFull, ThrottleCut, Sas, Rcs, Stage,
        Engine1, Engine2, Engine3, Engine4, Engine5, Engine6, Engine7, Engine8,
        EnginesAllOn, EnginesAllOff,
        Pause, Warp1, Warp2, Warp3, Warp4, Warp5, Warp6, Warp7,
        BuildPlace, BuildDelete, BuildPeek, BuildUndo, BuildPhysics, BuildInventory, BuildHints,
        Hotbar1, Hotbar2, Hotbar3, Hotbar4, Hotbar5, Hotbar6, Hotbar7, Hotbar8, Hotbar9
    }

    /// <summary>Stub of the action table: only the number of actions matters (double-tap buffer).</summary>
    internal static class ActionTable
    {
        public static int Count { get { return 64; } }
    }

    /// <summary>Stub of the key bindings: the harness never presses a key.</summary>
    internal static class KeyBindings
    {
        public static bool Held(GameAction action) { return false; }

        public static bool Down(GameAction action) { return false; }

        public static bool Up(GameAction action) { return false; }
    }
}

namespace Unity.Mathematics
{
    public struct double3
    {
        public double x, y, z;
        public double3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public double3(double v) { x = v; y = v; z = v; }
        public static double3 operator +(double3 a, double3 b) => new double3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static double3 operator -(double3 a, double3 b) => new double3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static double3 operator -(double3 a) => new double3(-a.x, -a.y, -a.z);
        public static double3 operator *(double3 a, double b) => new double3(a.x * b, a.y * b, a.z * b);
        public static double3 operator *(double b, double3 a) => new double3(a.x * b, a.y * b, a.z * b);
        public static double3 operator /(double3 a, double b) => new double3(a.x / b, a.y / b, a.z / b);
    }

    public struct float3
    {
        public float x, y, z;
        public float3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public float3(float v) { x = v; y = v; z = v; }
        public static float3 operator +(float3 a, float3 b) => new float3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static float3 operator -(float3 a, float3 b) => new float3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static float3 operator *(float3 a, float b) => new float3(a.x * b, a.y * b, a.z * b);
        public static float3 operator *(float b, float3 a) => new float3(a.x * b, a.y * b, a.z * b);
        public static float3 operator /(float3 a, float b) => new float3(a.x / b, a.y / b, a.z / b);
    }

    // The lowercase Unity.Mathematics.math name matches the package API and is used
    // by terrain tests; CS8981 (future keyword) is suppressed locally.
#pragma warning disable CS8981
    public static class math
    {
        public static int max(int a, int b) => a > b ? a : b;
        public static int min(int a, int b) => a < b ? a : b;
        public static float max(float a, float b) => a > b ? a : b;
        public static float min(float a, float b) => a < b ? a : b;
        public static float clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static float abs(float v) => v >= 0f ? v : -v;
        public static float sqrt(float v) => (float)System.Math.Sqrt(v);
        public static float floor(float v) => (float)System.Math.Floor(v);
        public static double max(double a, double b) => a > b ? a : b;
        public static double min(double a, double b) => a < b ? a : b;
        public static double abs(double v) => v >= 0d ? v : -v;
        public static double sqrt(double v) => System.Math.Sqrt(v);
        public static double floor(double v) => System.Math.Floor(v);
        public static double round(double v) => System.Math.Round(v, MidpointRounding.ToEven);
        public static double clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);
        public static double length(double3 v) => System.Math.Sqrt((v.x * v.x) + (v.y * v.y) + (v.z * v.z));
        public static double pow(double v, double e) => System.Math.Pow(v, e);
        public static double exp(double v) => System.Math.Exp(v);
        public static double log(double v) => System.Math.Log(v);
        public static double sin(double v) => System.Math.Sin(v);
        public static double cos(double v) => System.Math.Cos(v);
        public static double3 cross(double3 a, double3 b) => new double3(
            (a.y * b.z) - (a.z * b.y), (a.z * b.x) - (a.x * b.z), (a.x * b.y) - (a.y * b.x));
        public static double dot(double3 a, double3 b) => (a.x * b.x) + (a.y * b.y) + (a.z * b.z);
        public static float dot(float3 a, float3 b) => (a.x * b.x) + (a.y * b.y) + (a.z * b.z);
        public static double3 normalize(double3 v)
        {
            double m = System.Math.Sqrt((v.x * v.x) + (v.y * v.y) + (v.z * v.z));
            return m > 0d ? new double3(v.x / m, v.y / m, v.z / m) : v;
        }

        public static float3 normalize(float3 v)
        {
            float m = (float)System.Math.Sqrt((v.x * v.x) + (v.y * v.y) + (v.z * v.z));
            return m > 0f ? new float3(v.x / m, v.y / m, v.z / m) : v;
        }
    }
#pragma warning restore CS8981
}

namespace Unity.Burst
{
    /// <summary>Attribute stub: no Burst compilation here, code runs as plain C#.</summary>
    public sealed class BurstCompileAttribute : Attribute
    {
        public BurstCompileAttribute() { }
    }
}

namespace Unity.Collections
{
    public enum Allocator { Invalid, None, Temp, TempJob, Persistent }

    public sealed class ReadOnlyAttribute : Attribute
    {
    }

    /// <summary>
    /// Functional stub: a backing array so tests exercise the real job code
    /// (Execute by index), not placeholders. Copy semantics are shared storage,
    /// like the real NativeArray.
    /// </summary>
    public struct NativeArray<T> where T : struct
    {
        private T[] data;
        public NativeArray(int length, Allocator allocator) { data = new T[length]; }
        public int Length => data != null ? data.Length : 0;
        public bool IsCreated => data != null;
        public T this[int index] { get => data[index]; set => data[index] = value; }
        public void Dispose() { data = null; }
        public T[] ToArray() => data != null ? (T[])data.Clone() : new T[0];
    }
}

namespace Unity.Jobs
{
    public struct JobHandle
    {
        public void Complete() { }
    }

    public interface IJobParallelFor
    {
        void Execute(int index);
    }

    public static class IJobParallelForExtensions
    {
        public static JobHandle Schedule<T>(this T job, int arrayLength, int innerloopBatchCount, JobHandle dependency = default)
            where T : struct, IJobParallelFor
        {
            return default;
        }
    }
}

namespace UnityEngine.Rendering
{
    public enum ShadowCastingMode { Off, On, DoubleSided, ShadowsOnly }

    /// <summary>Camera.clearFlags stub (UnderwaterEffect) — not executed in the harness.</summary>
    public enum CameraClearFlags { Skybox = 1, SolidColor = 2, Depth = 3, Nothing = 4 }

    /// <summary>
    /// Minimal Volume API stubs so SkyEnvironment compiles in the harness:
    /// eye adaptation (Exposure.compensation) is not executed in tests.
    /// </summary>
    public class VolumeParameter<T>
    {
        public T value;
        public void Override(T v) { value = v; }
    }

    public sealed class FloatParameter : VolumeParameter<float> { }

    public class VolumeComponent : UnityEngine.ScriptableObject { }

    public sealed class VolumeProfile : UnityEngine.ScriptableObject
    {
        public bool TryGet<T>(out T component) where T : VolumeComponent
        {
            component = null;
            return false;
        }

        public T Add<T>(bool overrides = false) where T : VolumeComponent, new()
        {
            return new T();
        }
    }

    public sealed class Volume : UnityEngine.Component
    {
        public VolumeProfile profile;
        public VolumeProfile sharedProfile;
        public bool isGlobal;
        public float priority;
        public float weight;
    }

    public enum FogColorMode { ConstantColor = 0, Gradient = 1 }

    public enum FogDenoisingMode { None = 0, Gaussian = 1, QuarterRes = 2, FullRes = 3 }

    /// <summary>HDRP Fog stub (UnderwaterEffect) — not executed in the harness.</summary>
    public sealed class Fog : VolumeComponent
    {
        public VolumeParameter<bool> enabled = new VolumeParameter<bool>();
        public VolumeParameter<Color> color = new VolumeParameter<Color>();
        public VolumeParameter<Color> albedo = new VolumeParameter<Color>();
        public VolumeParameter<FogColorMode> colorMode = new VolumeParameter<FogColorMode>();
        public VolumeParameter<float> maxFogDistance = new VolumeParameter<float>();
        public VolumeParameter<float> meanFreePath = new VolumeParameter<float>();
        public VolumeParameter<bool> enableVolumetricFog = new VolumeParameter<bool>();
        public VolumeParameter<float> anisotropy = new VolumeParameter<float>();
        public VolumeParameter<FogDenoisingMode> denoisingMode = new VolumeParameter<FogDenoisingMode>();
        public VolumeParameter<bool> directionalLightsOnly = new VolumeParameter<bool>();
        public VolumeParameter<float> depthExtent = new VolumeParameter<float>();
    }

    /// <summary>HDRP ColorAdjustments stub (UnderwaterEffect) — not executed in the harness.</summary>
    public sealed class ColorAdjustments : VolumeComponent
    {
        public VolumeParameter<float> postExposure = new VolumeParameter<float>();
        public VolumeParameter<float> contrast = new VolumeParameter<float>();
        public VolumeParameter<float> saturation = new VolumeParameter<float>();
        public VolumeParameter<Color> colorFilter = new VolumeParameter<Color>();
    }
}

namespace UnityEngine.Rendering.HighDefinition
{
    public sealed class HDAdditionalCameraData : UnityEngine.Component
    {
        public enum AntialiasingMode { None, FastApproximateAntialiasing, TemporalAntialiasing, SubpixelMorphologicalAntiAliasing }
        public enum ClearColorMode { Sky, Color, None }
        public AntialiasingMode antialiasing;
        public ClearColorMode clearColorMode;
        public UnityEngine.Color backgroundColorHDR;
    }

    /// <summary>Stub for SkyEnvironment.Start (shadow resolution) — not needed in the harness.</summary>
    public sealed class HDAdditionalLightData : UnityEngine.Component
    {
        public void SetShadowResolutionOverride(bool value) { }
        public void SetShadowResolution(int value) { }
    }

    /// <summary>Stub for SkyEnvironment eye adaptation — not executed in the harness.</summary>
    public sealed class Exposure : UnityEngine.Rendering.VolumeComponent
    {
        public UnityEngine.Rendering.FloatParameter compensation = new UnityEngine.Rendering.FloatParameter();
    }
}
