using System.Collections.Generic;
using Galilego.Building;
using Galilego.Simulation.ContactZone;
using UnityEngine;
using UnityEngine.Rendering;

namespace Galilego.Universe
{
    /// <summary>
    /// Центр масс аппарата: прицел в точке (точка + тонкое кольцо + четыре
    /// штриха) и 3D-кольцо по сечению корпуса в плоскости центра масс с тремя
    /// осями. Всё видно СКВОЗЬ корпус (аддитивный шейдер с ZTest Always).
    /// Включается кнопкой «ЦМ» на планшете, чипом в HUD стройки или клавишей C.
    ///
    /// Центр масс берётся там, где он настоящий, а не по форме модели:
    ///   • стройка — взвешенные центры деталей чертежа (масса детали из метрик);
    ///   • зона контакта — worldCenterOfMass тел ПРОКСИ, входящих в корневой
    ///     остров (отделённые ступени и отломки не тянут точку на себя);
    ///   • свободный полёт — Ship.Position: там она и ЕСТЬ центр масс.
    /// Радиус кольца — по сечению ступени, в которой лежит точка (+12 см), а не
    /// по самой широкой детали аппарата: кольцо обнимает корпус, а не висит
    /// вокруг обтекателя. Сетка строится один раз в единичном радиусе и только
    /// масштабируется, поэтому добавление деталей не пересобирает меш.
    /// </summary>
    [DefaultExecutionOrder(-47)] // после VesselMirror (−48) и ShipView (−49), до камеры (−40)
    public sealed class CenterOfMassMarker : MonoBehaviour
    {
        /// <summary>Кольцо идёт по сечению корпуса в плоскости центра масс: R = r_корпуса + зазор.</summary>
        private const float HullGap = 0.12f;
        private const float MinRadius = 0.35f;
        private const float MaxRadius = 6f;

        /// <summary>Полуразмер квада прицела в радиусах кольца (точка + кольцо + штрихи).</summary>
        private const float GlowHalfSize = 0.50f;

        /// <summary>Время сглаживания масштаба, с.</summary>
        private const float ScaleSharpness = 0.15f;

        private static readonly Color MarkerColor = new Color(0.30f, 1.70f, 2.00f, 1f);

        private static readonly int ColorId = Shader.PropertyToID("_MarkerColor");
        private static readonly int IntensityId = Shader.PropertyToID("_MarkerIntensity");
        private static readonly int GlowId = Shader.PropertyToID("_MarkerGlow");
        private static readonly int PulseId = Shader.PropertyToID("_MarkerPulse");

        private static CenterOfMassMarker instance;
        private static bool visible;

        /// <summary>Маркер включён (единое состояние для HUD, планшета и клавиши).</summary>
        public static bool Visible { get { return visible; } }

        /// <summary>
        /// Экземпляр маркера; создаётся сам, если его ещё нет. Компонент не висит
        /// на корабле: он живёт в рендер-пространстве (положение считается в
        /// LateUpdate), поэтому его можно создавать из любого интерфейса.
        /// </summary>
        public static CenterOfMassMarker Ensure()
        {
            if (instance != null)
            {
                return instance;
            }

            var go = new GameObject("CenterOfMassMarker");
            instance = go.AddComponent<CenterOfMassMarker>();
            return instance;
        }

        /// <summary>Показать/скрыть маркер (кнопки интерфейса и клавиша C).</summary>
        public static void SetVisible(bool on)
        {
            visible = on;
            Ensure();
            if (instance != null)
            {
                instance.ApplyVisibility();
            }
        }

        /// <summary>Переключить маркер; возвращает новое состояние.</summary>
        public static bool Toggle()
        {
            SetVisible(!visible);
            return visible;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            visible = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            Ensure();
        }

        // ─── Ссылки сцены (ищутся лениво: сцена может достраиваться) ──────────

        private SimulationRunner runner;
        private SpacecraftBuilder builder;
        private ContactZoneHost zone;
        private Camera camera;
        private float nextRefSearch;

        // ─── Визуал ──────────────────────────────────────────────────────────

        private GameObject reticleObject;
        private GameObject glowObject;
        private Transform reticle;
        private Transform glow;
        private Material reticleMaterial;
        private Material glowMaterial;
        private Mesh reticleMesh;
        private Mesh glowMesh;

        private float radius = 1f;
        private float radiusTarget = 1f;

        private void Awake()
        {
            instance = this;
            BuildVisuals();
            ApplyVisibility();
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }

            if (reticleMesh != null) Destroy(reticleMesh);
            if (glowMesh != null) Destroy(glowMesh);
            if (reticleMaterial != null) Destroy(reticleMaterial);
            if (glowMaterial != null) Destroy(glowMaterial);
        }

        private void BuildVisuals()
        {
            Shader shader = Shader.Find("Galilego/ComMarker");
            if (shader == null)
            {
                Debug.LogError("[ЦМ] не найден шейдер Galilego/ComMarker — маркер центра масс отключён.");
                enabled = false;
                return;
            }

            reticleMaterial = new Material(shader)
            {
                name = "ComReticle (runtime)",
                hideFlags = HideFlags.DontSave,
            };
            reticleMaterial.SetColor(ColorId, MarkerColor);
            reticleMaterial.SetFloat(IntensityId, 1.20f);
            reticleMaterial.SetFloat(GlowId, 0f);
            reticleMaterial.SetFloat(PulseId, 1f);

            glowMaterial = new Material(shader)
            {
                name = "ComGlow (runtime)",
                hideFlags = HideFlags.DontSave,
            };
            glowMaterial.SetColor(ColorId, MarkerColor);
            glowMaterial.SetFloat(IntensityId, 1.05f);
            glowMaterial.SetFloat(GlowId, 1f);
            glowMaterial.SetFloat(PulseId, 1f);

            reticleMesh = BuildReticleMesh();
            glowMesh = BuildGlowMesh();

            reticleObject = CreateRenderer("ComReticle", reticleMesh, reticleMaterial);
            glowObject = CreateRenderer("ComGlow", glowMesh, glowMaterial);
            reticle = reticleObject.transform;
            glow = glowObject.transform;
            reticleObject.SetActive(false);
            glowObject.SetActive(false);
        }

        private GameObject CreateRenderer(string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = false;
            return go;
        }

        // ─── Кадр ────────────────────────────────────────────────────────────

        private void Update()
        {
            ResolveRefs();

            // C: клавиша общая для стройки и полёта. Пока открыт интерфейс с
            // текстовым вводом (инвентарь, навигационный планшет, развёрнутый
            // планшет), горячая клавиша молчит — кнопки на экране работают.
            bool uiOpen = (builder != null && builder.UiOpen)
                || Galilego.Tablet.ShipTablet.AnyExpanded
                || Galilego.Tablet.NavOverlayState.Open;
            if (!uiOpen && PlayerInput.Down(GameAction.CenterOfMass))
            {
                Toggle();
            }
        }

        private void LateUpdate()
        {
            UpdateVisuals();
        }

        private void ApplyVisibility()
        {
            bool on = visible;
            if (reticleObject != null)
            {
                reticleObject.SetActive(on);
            }

            if (glowObject != null)
            {
                glowObject.SetActive(on);
            }
        }

        private void UpdateVisuals()
        {
            if (!visible || reticle == null || glow == null)
            {
                return;
            }

            ResolveRefs();
            if (!TryGetPose(out Vector3 position, out Quaternion rotation))
            {
                if (reticleObject.activeSelf)
                {
                    reticleObject.SetActive(false);
                    glowObject.SetActive(false);
                }

                return;
            }

            if (!reticleObject.activeSelf)
            {
                reticleObject.SetActive(true);
                glowObject.SetActive(true);
            }

            radiusTarget = ComputeRadius(LocalComHeight());
            float k = 1f - Mathf.Exp(-Mathf.Max(Time.unscaledDeltaTime, 1e-4f) / ScaleSharpness);
            radius = Mathf.Lerp(radius, radiusTarget, k);

            reticle.SetPositionAndRotation(position, rotation);
            reticle.localScale = Vector3.one * radius;

            // Свечение — квад, всегда развёрнутый к камере: мягкое ядро видно
            // с любого ракурса, даже когда смотрим точно вдоль оси ракеты.
            Quaternion facing = camera != null ? camera.transform.rotation : rotation;
            glow.SetPositionAndRotation(position, facing);
            glow.localScale = Vector3.one * (radius * GlowHalfSize * 2f);

            float pulse = 1f + (0.07f * Mathf.Sin(Time.unscaledTime * 2.4f));
            reticleMaterial.SetFloat(PulseId, pulse);
            glowMaterial.SetFloat(PulseId, pulse);
        }

        private void ResolveRefs()
        {
            bool need = runner == null || builder == null || camera == null
                || (ContactZoneHost.Active && zone == null);
            if (!need || Time.unscaledTime < nextRefSearch)
            {
                return;
            }

            nextRefSearch = Time.unscaledTime + 0.5f;
            if (runner == null) runner = FindAnyObjectByType<SimulationRunner>();
            if (builder == null) builder = FindAnyObjectByType<SpacecraftBuilder>();
            if (zone == null) zone = FindAnyObjectByType<ContactZoneHost>();
            if (camera == null) camera = Camera.main;
        }

        // ─── Положение и ориентация ──────────────────────────────────────────

        /// <summary>
        /// Положение центра масс в рендер-пространстве и ориентация корабля
        /// (ось Y ракеты — ось кольца прицела).
        /// </summary>
        private bool TryGetPose(out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            SimulationRunner currentRunner = runner;
            if (currentRunner == null || currentRunner.Ship == null)
            {
                return false;
            }

            // 1) Зона контакта: точный центр масс корневого острова тел PhysX.
            // Отделённые ступени/отломки в остров не входят — точка не уезжает.
            if (ContactZoneHost.Active && zone != null && zone.Proxy != null
                && zone.Proxy.TryGetShipCenterOfMassWorld(out position, out _))
            {
                rotation = ShipRotationFromZone(zone.Proxy);
                return true;
            }

            // 2) Свободный полёт: Ship.Position — это и есть центр масс.
            if (!currentRunner.BuildMode && currentRunner.Ship.PositionIsCom)
            {
                position = FloatingOrigin.ToRender(currentRunner.Ship.Position);
                rotation = currentRunner.VesselRoot != null
                    ? currentRunner.VesselRoot.rotation
                    : Quaternion.identity;
                return true;
            }

            // 3) Стройка (и любое состояние без физики): взвешенные центры деталей.
            return TryGetDraftPose(out position, out rotation);
        }

        /// <summary>
        /// Центр масс чертежа по визуалам деталей. Масса — из метрик детали
        /// (полный бак, как на старте), центр — Pivot + Rotation·(Center + PhysicsCenter).
        /// </summary>
        private bool TryGetDraftPose(out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (builder == null)
            {
                return false;
            }

            IReadOnlyList<PlacedPart> parts = builder.Parts;
            double totalMass = 0d;
            Vector3 weighted = Vector3.zero;
            bool haveRotation = false;

            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                if (part.Visual == null || part.Visual.Root == null || !(part.Metrics.MassKg > 0d))
                {
                    continue;
                }

                Transform root = part.Visual.Root.transform;
                Vector3 center = root.position
                    + (root.rotation * ((Vector3.up * part.Metrics.Center) + part.PhysicsCenterLocal));
                double mass = part.Metrics.MassKg;
                weighted += center * (float)mass;
                totalMass += mass;

                if (!haveRotation)
                {
                    // Ориентация корабля = ориентация детали без её собственного
                    // разворота (радиальные блоки РСУ тоже подходят).
                    rotation = root.rotation * Quaternion.Inverse(part.Rotation);
                    haveRotation = true;
                }
            }

            if (!(totalMass > 0d) || !haveRotation)
            {
                return false;
            }

            position = weighted / (float)totalMass;
            return true;
        }

        /// <summary>
        /// Ориентация корабля в зоне контакта: тело корневого острова даёт рамку
        /// ДЕТАЛИ, а нам нужна рамка корабля (снимаем собственный разворот детали).
        /// </summary>
        private Quaternion ShipRotationFromZone(ContactZoneProxy proxy)
        {
            int rootBody = proxy.RootBodyIndex();
            Rigidbody body = rootBody >= 0 ? proxy.BodyAt(rootBody) : null;
            if (body == null)
            {
                return Quaternion.identity;
            }

            Quaternion ship = body.rotation;
            Galilego.Flight.VesselFlightModel flight = runner != null ? runner.Flight : null;
            if (flight != null && flight.PartOfBody != null && rootBody < flight.PartOfBody.Length)
            {
                int part = flight.PartOfBody[rootBody];
                if (part >= 0 && part < flight.Defs.Length)
                {
                    Vector4 o = flight.Defs[part].Orientation;
                    ship *= Quaternion.Inverse(new Quaternion(o.x, o.y, o.z, o.w));
                }
            }

            return ship;
        }

        // ─── Масштаб ─────────────────────────────────────────────────────────

        /// <summary>
        /// Высота центра масс над низом аппарата вдоль оси ракеты (в осях деталей:
        /// y — вверх от низа сборки). В полёте — точная модель с выгоревшим топливом,
        /// в стройке — взвешенные центры деталей чертежа.
        /// </summary>
        private float LocalComHeight()
        {
            if (runner != null && !runner.BuildMode && runner.Flight != null)
            {
                return (float)runner.Flight.Com.Y;
            }

            if (builder == null)
            {
                return 0f;
            }

            IReadOnlyList<PlacedPart> parts = builder.Parts;
            double total = 0d;
            double weighted = 0d;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                if (!(part.Metrics.MassKg > 0d))
                {
                    continue;
                }

                weighted += (part.Pivot.y + part.Metrics.Center) * part.Metrics.MassKg;
                total += part.Metrics.MassKg;
            }

            if (!(total > 0d))
            {
                return 0f;
            }

            return (float)(weighted / total) - BuildMath.VesselBottom(parts).y;
        }

        /// <summary>
        /// Радиус кольца — по СЕЧЕНИЮ корпуса в плоскости центра масс, а не по
        /// самому широкому габариту всего аппарата: кольцо обнимает ту ступень,
        /// в которой лежит точка. Ось ракеты — низ аппарата (Pivot в осях
        /// площадки: x/z площадки не ноль).
        /// </summary>
        private float ComputeRadius(float comHeight)
        {
            float hull = 0f;
            float nearest = 0f;
            float nearestGap = float.MaxValue;

            if (builder != null)
            {
                IReadOnlyList<PlacedPart> parts = builder.Parts;
                if (parts.Count > 0)
                {
                    Vector3 axis = BuildMath.VesselBottom(parts);
                    for (int i = 0; i < parts.Count; i++)
                    {
                        PlacedPart part = parts[i];
                        float dx = part.Pivot.x - axis.x;
                        float dz = part.Pivot.z - axis.z;
                        float radial = Mathf.Sqrt((dx * dx) + (dz * dz));
                        float radius = radial + Mathf.Max(part.Metrics.Radius, part.Metrics.TopRadius);
                        float low = part.Pivot.y + part.Metrics.Bottom;
                        float high = part.Pivot.y + part.Metrics.Top;

                        if (comHeight >= low - 0.01f && comHeight <= high + 0.01f)
                        {
                            hull = Mathf.Max(hull, radius);
                        }

                        // The COM can sit in a joint gap: fall back to the nearest part.
                        float gap = comHeight < low ? low - comHeight : Mathf.Max(0f, comHeight - high);
                        if (gap < nearestGap)
                        {
                            nearestGap = gap;
                            nearest = radius;
                        }
                    }
                }
            }

            if (hull <= 0f)
            {
                hull = nearest;
            }

            return Mathf.Clamp(hull + HullGap, MinRadius, MaxRadius);
        }

        // ─── Меши ────────────────────────────────────────────────────────────

        /// <summary>
        /// Прицел в единичном радиусе: одно кольцо по сечению корпуса и три оси
        /// сквозь точку (X, Z — в плоскости кольца, Y — вдоль ракеты); оси
        /// выглядывают за кольцо только на пару сантиметров.
        /// </summary>
        private static Mesh BuildReticleMesh()
        {
            var vertices = new List<Vector3>(2048);
            var normals = new List<Vector3>(2048);
            var colors = new List<Color32>(2048);
            var triangles = new List<int>(4096);

            var ring = new Color32(80, 230, 255, 255);
            var axis = new Color32(45, 150, 190, 210);
            var axisUp = new Color32(60, 195, 235, 235);
            const int Sides = 10;

            AddRing(vertices, normals, colors, triangles, 1.00f, 0.045f, 128, Sides, ring);
            AddTube(vertices, normals, colors, triangles,
                new Vector3(-1.14f, 0f, 0f), new Vector3(1.14f, 0f, 0f), 0.016f, Sides, axis);
            AddTube(vertices, normals, colors, triangles,
                new Vector3(0f, 0f, -1.14f), new Vector3(0f, 0f, 1.14f), 0.016f, Sides, axis);
            AddTube(vertices, normals, colors, triangles,
                new Vector3(0f, -1.10f, 0f), new Vector3(0f, 1.10f, 0f), 0.018f, Sides, axisUp);

            var mesh = new Mesh { name = "ComReticle" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Квад прицела (в единичном размере, масштабируется снаружи).</summary>
        private static Mesh BuildGlowMesh()
        {
            const float h = 0.5f;
            var mesh = new Mesh { name = "ComGlow" };
            mesh.vertices = new[]
            {
                new Vector3(-h, -h, 0f), new Vector3(h, -h, 0f),
                new Vector3(h, h, 0f), new Vector3(-h, h, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
            };
            var white = new Color32(255, 255, 255, 255);
            mesh.colors32 = new[] { white, white, white, white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Тонкая труба между двумя точками (ось прицела).</summary>
        private static void AddTube(
            List<Vector3> vertices, List<Vector3> normals, List<Color32> colors, List<int> triangles,
            Vector3 a, Vector3 b, float tubeRadius, int sides, Color32 color)
        {
            Vector3 axis = b - a;
            if (axis.sqrMagnitude < 1e-8f)
            {
                return;
            }

            Vector3 direction = axis.normalized;
            Vector3 reference = Mathf.Abs(direction.y) > 0.9f ? Vector3.right : Vector3.up;
            Vector3 u = Vector3.Cross(direction, reference).normalized;
            Vector3 v = Vector3.Cross(direction, u);

            int start = vertices.Count;
            for (int i = 0; i < sides; i++)
            {
                float angle = (i / (float)sides) * Mathf.PI * 2f;
                Vector3 normal = (u * Mathf.Cos(angle)) + (v * Mathf.Sin(angle));
                vertices.Add(a + (normal * tubeRadius));
                normals.Add(normal);
                colors.Add(color);
                vertices.Add(b + (normal * tubeRadius));
                normals.Add(normal);
                colors.Add(color);
            }

            for (int i = 0; i < sides; i++)
            {
                int i0 = start + (i * 2);
                int i1 = start + (((i + 1) % sides) * 2);
                triangles.Add(i0);
                triangles.Add(i0 + 1);
                triangles.Add(i1 + 1);
                triangles.Add(i0);
                triangles.Add(i1 + 1);
                triangles.Add(i1);
            }
        }

        /// <summary>Кольцо (тор) в плоскости XZ с центром в начале координат.</summary>
        private static void AddRing(
            List<Vector3> vertices, List<Vector3> normals, List<Color32> colors, List<int> triangles,
            float orbitRadius, float tubeRadius, int segments, int sides, Color32 color)
        {
            int start = vertices.Count;
            for (int i = 0; i < segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 center = radial * orbitRadius;
                for (int k = 0; k < sides; k++)
                {
                    float cross = (k / (float)sides) * Mathf.PI * 2f;
                    Vector3 normal = (radial * Mathf.Cos(cross)) + (Vector3.up * Mathf.Sin(cross));
                    vertices.Add(center + (normal * tubeRadius));
                    normals.Add(normal);
                    colors.Add(color);
                }
            }

            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                for (int k = 0; k < sides; k++)
                {
                    int k2 = (k + 1) % sides;
                    int a = start + (i * sides) + k;
                    int b = start + (i * sides) + k2;
                    int c = start + (next * sides) + k2;
                    int d = start + (next * sides) + k;
                    triangles.Add(a);
                    triangles.Add(b);
                    triangles.Add(c);
                    triangles.Add(a);
                    triangles.Add(c);
                    triangles.Add(d);
                }
            }
        }
    }
}
