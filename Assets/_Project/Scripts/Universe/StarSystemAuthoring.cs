using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// System component: attach to the root GameObject (the star). Children in this
    /// hierarchy with a BodyAuthoring form the system. Baking parameters live here:
    /// how many years to bake, quality, where to put the files.
    ///
    /// Workflow:
    /// 1. In the editor: set up the body hierarchy and press "Generate ephemerides"
    ///    in the inspector (StarSystemAuthoringEditor, background thread with progress).
    /// 2. At runtime: BuildBlueprint().Build() → EphemerisRuntime.AttachFromStreamingAssets(sys)
    ///    → bodies get rails; with no files the bodies stay on Keplerian rails.
    /// </summary>
    public sealed class StarSystemAuthoring : MonoBehaviour
    {
        [Header("Выпечка эфемерид")]
        [Tooltip("Горизонт выпечки в годах. 1024 года ≈ 80 с и ≈ 120 МБ BG3 для системы 1+5+6.")]
        public int SpanYears = 1024;

        [Tooltip("Степень чебышёвского интерполянта на сегмент (узлов Degree+1).")]
        public int Degree = 12;

        [Tooltip("Кап подшага интегратора, с.")]
        public double MaxStepSeconds = 900d;

        [Tooltip("Фазовый бюджет подшага: n·h <= PhasePerStep для самой быстрой орбиты.")]
        public double PhasePerStep = 0.02d;

        [Tooltip("Бюджет ошибки квантования BG3, м на позицию за сегмент.")]
        public double QuantBudgetMeters = 2d;

        [Tooltip("Сжатые файлы BG3 (квантование + varint + gzip). Выключить только для отладки.")]
        public bool CompressFiles = true;

        [Tooltip("Интегратор выпечки. Dop853Fixed (0) — навсегда default; Rkn1210Adaptive включается " +
            "владельцем только для консервативной гравитации N тел. Runtime корабля это не меняет.")]
        public BakeIntegrator Integrator = BakeIntegrator.Dop853Fixed;

        [Tooltip("Опционально: равномерный шаг DOP853 + Hermite-выборка узлов (быстрее в ~6 раз на больших системах). " +
            "Default false сохраняет старое поведение существующих сцен.")]
        public bool UseUniformSteps = false;

        [Tooltip("Опционально: солнечный 1PN в выпечке (Gravity Stand / реальная Солнечная система). Default false.")]
        public bool Solar1Pn = false;

        [Tooltip("Опционально: зональные гармоники J2/J4/J6 планет и Луны в силовой модели выпечки, с реакцией на тело. " +
            "Default false: старая игра печётся точно как раньше.")]
        public bool UseBodyOblateness = false;

        [Tooltip("Опционально: скрытый слой малых тел DE441 (perturbers_1976.bin). Default false.")]
        public bool UseDe441Perturbers = false;

        [Tooltip("Файл возмущающих тел DE441 относительно StreamingAssets (или абсолютный путь). " +
            "Пусто = StreamingAssets/GravityStand/perturbers_1976.bin.")]
        public string De441PerturberFile = "";

        [Tooltip("Валидация StarSystem: Game (правила Хилла/1e13 м) или RealSolarSystemStand (реальная Солнечная система). " +
            "Default Game не меняет существующие сцены.")]
        public StarSystemValidationMode ValidationMode = StarSystemValidationMode.Game;

        [Tooltip("Минимальная длина сегмента, с. Default 2 суток — старое правило; для быстрых спутников с периодом < 2 суток " +
            "уменьшите (например 0.05 суток), иначе ValidateBakeable откажется печь.")]
        public double MinSegmentSeconds = 2d * 86400d;

        [Tooltip("Максимальная длина сегмента, с.")]
        public double MaxSegmentSeconds = 64d * 86400d;

        [Tooltip("Сегмент = min(период поддерева / SegmentPeriodDivisor, MaxSegmentSeconds), не короче MinSegmentSeconds. " +
            "Default 4 — историческое правило.")]
        public double SegmentPeriodDivisor = 4d;

        /// <summary>
        /// Optional non-serialized override for the per-body segment length (seconds). When set,
        /// it wins over the inspector fields; used by code-driven real-solar-system builds and tests.
        /// </summary>
        [NonSerialized]
        public Func<OrbitingBody, double> SegmentLengthFor;

        [Tooltip("Папка внутри проекта для испечённых файлов (manifest.txt + тела).")]
        public string OutputFolder = "Assets/StreamingAssets/Ephemerides";

        /// <summary>Builds the system using the inspector-selected validation mode (default Game).</summary>
        public StarSystem BuildSystem()
        {
            return BuildBlueprint().Build(ValidationMode);
        }

        /// <summary>Builds BakeConfig from the inspector settings (defaults preserve old behavior).</summary>
        public BakeConfig CreateBakeConfig()
        {
            return new BakeConfig
            {
                Degree = Degree,
                PhasePerStep = PhasePerStep,
                MaxStepSeconds = MaxStepSeconds,
                QuantBudgetMeters = QuantBudgetMeters,
                Integrator = Integrator,
                Solar1Pn = Solar1Pn,
                UseUniformSteps = UseUniformSteps,
                UseBodyOblateness = UseBodyOblateness,
                UseDe441Perturbers = UseDe441Perturbers,
                MinSegmentSeconds = MinSegmentSeconds,
                MaxSegmentSeconds = MaxSegmentSeconds,
                SegmentPeriodDivisor = SegmentPeriodDivisor
            };
        }

        /// <summary>
        /// Segment rule used by the inspector bake: explicit SegmentLengthFor callback if set,
        /// otherwise EphemerisBaker.DefaultSegmentLengthSeconds(body, config) (config-aware so
        /// fast satellites can use MinSegmentSeconds < 2 days without changing old defaults).
        /// </summary>
        public Func<OrbitingBody, double> ResolveSegmentLengthFor(BakeConfig config)
        {
            if (SegmentLengthFor != null)
            {
                return SegmentLengthFor;
            }

            return body => EphemerisBaker.DefaultSegmentLengthSeconds(body, config);
        }

        /// <summary>Path of the hidden DE441 perturber file for this authoring.</summary>
        public string ResolveDe441PerturberPath()
        {
            string file = string.IsNullOrEmpty(De441PerturberFile)
                ? Path.Combine("GravityStand", "perturbers_1976.bin")
                : De441PerturberFile;
            if (Path.IsPathRooted(file))
            {
                return file;
            }

            return Path.Combine(Application.streamingAssetsPath, file);
        }

        /// <summary>Attaches the DE441 perturber layer to a system before baking (loud if missing).</summary>
        public void AttachDe441Perturbers(StarSystem sys)
        {
            if (!UseDe441Perturbers)
            {
                return;
            }

            sys.AttachDe441Perturbers(Galilego.Core.De441PerturberSet.Load(ResolveDe441PerturberPath()));
        }

        /// <summary>
        /// Builds the system blueprint from the GameObject hierarchy: each
        /// BodyAuthoring in this hierarchy becomes a body; the transform parent
        /// is the orbital parent.
        /// </summary>
        public SystemBlueprint BuildBlueprint()
        {
            BodyAuthoring[] authorings = GetComponentsInChildren<BodyAuthoring>(true);
            if (authorings.Length == 0)
            {
                throw new InvalidOperationException(
                    "В иерархии " + name + " нет ни одного BodyAuthoring: добавьте компоненты тел (корень — звезда).");
            }

            var indices = new Dictionary<Transform, int>(authorings.Length);
            for (int i = 0; i < authorings.Length; i++)
            {
                indices[authorings[i].transform] = i;
            }

            var blueprint = new SystemBlueprint();
            blueprint.Bodies = new List<BodyBlueprint>(authorings.Length);
            for (int i = 0; i < authorings.Length; i++)
            {
                int parentIndex = -1;
                Transform parent = authorings[i].transform.parent;
                while (parent != null)
                {
                    if (indices.TryGetValue(parent, out int idx))
                    {
                        parentIndex = idx;
                        break;
                    }

                    parent = parent.parent;
                }

                blueprint.Bodies.Add(authorings[i].ToBlueprint(parentIndex));
            }

            return blueprint;
        }

        /// <summary>
        /// Full runtime path: builds the system from the hierarchy and tries to attach
        /// baked ephemerides from StreamingAssets. Returns true if rails were attached;
        /// false means no bodies or no files (Keplerian rails, not an error).
        /// </summary>
        public bool BuildAndAttach()
        {
            StarSystem sys = BuildSystem();
            return EphemerisRuntime.AttachFromStreamingAssets(sys);
        }
    }
}
