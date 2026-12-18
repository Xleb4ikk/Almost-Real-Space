using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-13 flight joystick in the part catalog: the imported joystick_lever
    /// prefab, its measured frame and model constants. The prefab keeps the
    /// authored Lever_Pivot → Lever_Twist → Lever_Stick chain, which the runtime
    /// JoystickLever component animates while the player moves the lever.
    /// </summary>
    public static partial class PartCatalog
    {
        // M-13 flight joystick. Small tabletop/floor control stand (0.30 × 0.30 m
        // base, 0.248 m to the grip top); authored Y-up with its pivot at the
        // base centre on the floor.
        public const float JoystickFallbackWidth = 0.30f;
        public const float JoystickFallbackHeight = 0.248f;
        public const double JoystickMassKg = 3.2d;
        public const double JoystickJointNewtons = 2.0e7d;

        /// <summary>Air gap between the joystick base and the ring wall, m.</summary>
        public const float JoystickWallGap = 0.02f;

        /// <summary>Smallest bore radius that accepts the joystick base, m.</summary>
        public const float JoystickMinBoreRadius = 0.30f;

        /// <summary>Bounding-circle radius of the square base about its pivot, m.</summary>
        public static float JoystickFootprintRadius
        {
            get
            {
                JoystickTemplate joystick = Joystick;
                float width = joystick != null ? Mathf.Max(joystick.Width, joystick.Depth) : JoystickFallbackWidth;
                return width * 0.70710678f;
            }
        }

        /// <summary>Smallest hull ring height that houses the joystick with a small margin, m.</summary>
        public static float JoystickMinRingHeight
        {
            get
            {
                JoystickTemplate joystick = Joystick;
                return (joystick != null ? joystick.Metrics.Height : JoystickFallbackHeight) + 0.02f;
            }
        }

        /// <summary>
        /// M-13 flight joystick template: the imported prefab and its measured
        /// frame. The model is authored with 1 unit = 1 m and its pivot at the
        /// base centre on the floor, so the bounds centre in X/Z is recentred
        /// if a re-export ever shifts it.
        /// </summary>
        public sealed class JoystickTemplate
        {
            public GameObject Prefab;
            public PartMetrics Metrics;
            public Vector3 ModelOffset;

            /// <summary>Full width (X) and depth (Z) of the measured bounds, m.</summary>
            public float Width;
            public float Depth;

            /// <summary>Centre of the measured bounds along the part's Z, m.</summary>
            public float CenterZ;
        }

        /// <summary>Joystick template; null — not registered (no prefab in the scene).</summary>
        public static JoystickTemplate Joystick { get; private set; }

        /// <summary>
        /// Measure the joystick from its prefab (once, at builder startup). The
        /// base footprint is recentred on the pivot; the height comes from the
        /// upright grip top (the lever hierarchy is restored by JoystickSetupTool).
        /// </summary>
        public static void RegisterJoystick(GameObject prefab)
        {
            if (prefab == null)
            {
                Joystick = null;
                return;
            }

            GameObject probe = UnityEngine.Object.Instantiate(prefab);
            probe.hideFlags = HideFlags.HideAndDontSave;
            probe.transform.position = Vector3.zero;
            Bounds bounds = EngineTemplate.MeasureWorldBounds(probe);
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(probe);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }

            float width = Mathf.Max(0.05f, bounds.size.x);
            float depth = Mathf.Max(0.05f, bounds.size.z);
            float height = Mathf.Max(0.05f, bounds.size.y);
            float radius = Mathf.Max(width, depth) * 0.5f;

            Joystick = new JoystickTemplate
            {
                Prefab = prefab,
                Metrics = new PartMetrics(
                    radius, radius, height, height * 0.5f, 0f, height,
                    JoystickMassKg, JoystickJointNewtons, 1e12d),
                ModelOffset = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z),
                Width = width,
                Depth = depth,
                CenterZ = bounds.center.z,
            };
        }

        /// <summary>
        /// M-13 flight joystick metrics, measured from the model at startup. The
        /// pivot is the centre of the base on the floor, so Bottom is 0.
        /// </summary>
        public static PartMetrics MeasureJoystick()
        {
            JoystickTemplate joystick = Joystick;
            if (joystick != null)
            {
                return joystick.Metrics;
            }

            return new PartMetrics(
                JoystickFallbackWidth * 0.5f, JoystickFallbackWidth * 0.5f, JoystickFallbackHeight,
                JoystickFallbackHeight * 0.5f, 0f, JoystickFallbackHeight,
                JoystickMassKg, JoystickJointNewtons, 1e12d);
        }
    }
}
