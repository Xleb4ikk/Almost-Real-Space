using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// Planet volumetric cloud data. A density layer between two radii
    /// (planetRadius + BottomAltitude .. planetRadius + TopAltitude) filled with
    /// 3D noise (Perlin-Worley shape + Worley detail), with coverage/type from a
    /// low-frequency 3D weather noise.
    ///
    /// IMPORTANT about parameterization: all noise domains (shape/detail/weather/curl)
    /// are sampled in WORLD Cartesian coordinates relative to the planet centre
    /// (see PlanetClouds.shader), NOT in lat-long/UV. A sphere has no
    /// natural seamless 2D unwrap — any lat-long or cube UV gives
    /// anisotropy at the poles/seams and at large radii (~1000+ km) turns
    /// into stripes stretched along the parallels. A Cartesian 3D tiled texture needs no
    /// such unwrap: smooth and seamless anywhere on the sphere.
    ///
    /// Like AtmosphereProfile — one profile for physics+visuals; the difference is
    /// that clouds have no physics of their own (air density etc.) tied in —
    /// the profile is purely visual.
    /// </summary>
    [System.Serializable]
    public sealed class CloudProfile
    {
        [Header("Геометрия (высота слоя над уровнем моря)")]
        [Tooltip("Нижняя граница облачного слоя, м над уровнем моря.")]
        public double BottomAltitudeMeters = 7000d;

        [Tooltip("Верхняя граница облачного слоя, м над уровнем моря.")]
        public double TopAltitudeMeters = 8500d;

        [Header("Визуал")]
        [Tooltip("Рисовать облака. Выключено — компонент неактивен.")]
        public bool VisualEnabled;

         [Tooltip("Debug-режим вместо финального кадра.")]
         public CloudDebugMode DebugMode = CloudDebugMode.Final;

         public CloudNoiseStyle NoiseStyle = CloudNoiseStyle.EarthClusters;

         [Header("Форма/покрытие")]
        [Tooltip("EarthClusters: целевая доля площади сферы, занятая облачными системами " +
                 "(от неё же считается доля облачных колонок). 0.45 — разорванные системы " +
                 "с крупными скоплениями и ясными окнами, как у Земли из космоса; полное " +
                 "среднегодовое покрытие Земли ≈ 0.67 включает тонкие высотные облака, " +
                 "которых в одном слое нет. LegacyBands: множитель поверх weather-шума.")]
        [Range(0f, 1f)]
        public float Coverage = 0.45f;

        [Tooltip("EarthClusters: сила мезо-скоплений. Края облачных систем дробятся " +
                 "мезо-полем (волна ~1/2.6 синоптической) на отдельные случайные скопления " +
                 "и просветы между ними; ядро системы остаётся сплошным. 0 — ровные края, " +
                 "0.55 — выраженные скопления, 1 — сильно разорванные поля.")]
        [Range(0f, 1f)]
        public float ClusterStrength = 0.55f;

        [Header("EarthClusters — масштаб относительно реальной Земли")]
        [Tooltip("Размер тайла 3D-шума кучевых масс внутри облачной системы в км НА РЕАЛЬНОЙ ЗЕМЛЕ " +
                 "(6371 км). В игре умножается на body.Radius / 6371000: для Терры " +
                 "(R = 1143 км, 0.1794 R⊕) 160 км → ~29 км. Внутри тайла 6 базисных кучевых масс " +
                 "(→ ~4.8 км на Терре).")]
        [Range(8f, 240f)]
        public float EarthClusterCellKm = 160f;

        [Tooltip("Размер ячейки мелкой эрозии/кучевых башенок в км на реальной Земле; " +
                 "масштабируется тем же множителем радиуса тела.")]
        [Range(0.5f, 20f)]
        public float EarthDetailCellKm = 2.8f;

        [Tooltip("Горизонтальный размер синоптической облачной системы (фронты/циклоны) в км " +
                 "на реальной Земле; масштабируется тем же множителем радиуса тела " +
                 "(1100 км → ~197 км на Терре). Задаёт масштаб случайных скоплений облаков.")]
        [Range(200f, 5000f)]
        public float EarthWeatherCellKm = 1100f;

        [Tooltip("Поворот всего погодного поля по долготе (вокруг оси вращения планеты), градусы. " +
                 "Позволяет поставить стартовую площадку в зону разорванной кучевой облачности, " +
                 "не меняя глобальную долю покрытия.")]
        [Range(-180f, 180f)]
        public float WeatherLongitudeOffsetDegrees = 0f;

        [Header("Масштаб и распределение (LegacyBands)")]
        [Min(50f)]
        public float SmallCloudCellMeters = 3500f;

        [Min(100f)]
        public float MediumCloudCellMeters = 18000f;

        [Min(500f)]
        public float LargeCloudCellMeters = 100000f;

        [Range(0f, 1f)]
        public float SizeVariation = 0.8f;

        [Min(50000f)]
        public float ClearZoneCellMeters = 250000f;

        [Range(0f, 0.1f)]
        public float ClearZoneFraction = 0.01f;

        [Range(0.01f, 0.5f)]
        public float ClearZoneSoftness = 0.08f;

        [Min(0f)]
        public float ShapeWarpMeters = 1800f;

        [Tooltip("Размер одного облака (диаметр типичной кучевой 'шапки'), метры. Задаёт частоту shape-текстуры: 1/ShapeCellMeters.")]
        [Min(50f)]
        public float ShapeCellMeters = 1400f;

        [Tooltip("Размер деталей эрозии краёв ('дым'), метры. Обычно в 8–16 раз мельче ShapeCellMeters.")]
        [Min(5f)]
        public float DetailCellMeters = 140f;

        [Tooltip("Размер погодных фронтов (крупные зоны облачности/просветов), метры. Обычно в 10–30 раз крупнее ShapeCellMeters.")]
        [Min(500f)]
        public float WeatherCellMeters = 200000f;

        [Tooltip("Сила эрозии краёв детальным шумом (0 = гладкие блобы, 1 = сильно рваные/дымные края).")]
        [Range(0f, 1f)]
        public float DetailErosion = 0.55f;

        [Tooltip("Смягчение низа слоя (рваный/дымный, как в ТЗ 'дым, сквозь который летит игрок'). 0..~0.3 доли высоты слоя.")]
        [Range(0.01f, 0.4f)]
        public float BottomFeather = 0.15f;

        [Tooltip("Смягчение верха слоя (истончение к вершине). 0..~0.6 доли высоты слоя от вершины вниз.")]
        [Range(0.05f, 0.9f)]
        public float TopFeather = 0.45f;

        [Tooltip("Скорость зонального ветра (м/с): облачный слой целиком — погодное поле, " +
                 "форма и детали — дрейфует вокруг оси вращения тела с этой линейной скоростью. " +
                 "Используется длина вектора; направление вращения задаёт ось +Y тела.")]
        [Header("Ветер (дрейф всего облачного слоя, м/с)")]
        public Vector3 WindVelocityMps = new Vector3(6f, 0f, 2f);

        [Header("Локальная эволюция формы (ветровой сдвиг слоёв)")]
        [Tooltip("Насколько быстрее основного облачного слоя дрейфует второй октав формы " +
                 "(кучевые массы ~2.5 км), м/с. Слои непрерывно скользят друг относительно друга, " +
                 "поэтому облака меняют форму направленно, а не пульсируют на месте. 0 — вместе с основой.")]
        [Range(-10f, 10f)]
        public float ShapeSlipSpeedMps = 2.2f;

        [Tooltip("Дополнительный зональный сдвиг мелкой детали (башни и эрозия ~0.5 км) относительно " +
                 "основного слоя, м/с. Детали медленно перетекают по облаку без мерцания.")]
        [Range(-10f, 10f)]
        public float DetailSlipSpeedMps = 3.5f;

        [Tooltip("Вертикальный сдвиг ветра: скорость, с которой верх облачного слоя обгоняет низ, " +
                 "м/с. Наклон плавно растёт ~10 мин до равновесного (скорость × 600 с) и дальше не " +
                 "растёт. Вершины облаков наклоняются и сносятся по ветру.")]
        [Range(0f, 6f)]
        public float VerticalShearMps = 1.2f;

        [Tooltip("Сила локального роста/распада плотности от дрейфующего поля второго октава " +
                 "(0 — выключено, 1.2 — умеренное изменение формы).")]
        [Range(0f, 2f)]
        public float EvolutionStrength = 1.2f;

        [Header("Оптика")]
        [Tooltip("Сила облачной тени на поверхности и декоре.")]
        [Range(0f, 1f)]
        public float CloudShadowStrength = 0.65f;

        [Tooltip("Базовый коэффициент экстинкции, 1/м (плотный кучевой ~0.05–0.15). Больше — плотнее и темнее в глубине.")]
        [Min(0f)]
        public float Extinction = 0.08f;

        [Tooltip("Альбедо однократного рассеяния (доля экстинкции, уходящая в рассеяние, а не в поглощение). Облака почти не поглощают: держать близко к 1.")]
        [Range(0f, 1f)]
        public float ScatterAlbedo = 0.98f;

        [Tooltip("Анизотропия Henyey-Greenstein (0..0.95): выраженный ореол вокруг солнца при высоких значениях.")]
        [Range(0f, 0.95f)]
        public float PhaseAnisotropy = 0.65f;

        [Tooltip("Сила эффекта пудры (тёмные края, обращённые к солнцу, в глубине облака).")]
        [Range(0f, 2f)]
        public float PowderStrength = 0.8f;

        [Tooltip("Мягкое многократное рассеяние, заполняющее тени внутри облака.")]
        [Range(0f, 1f)]
        public float MultipleScattering = 0.65f;

        [Tooltip("Общий множитель яркости.")]
        [Min(0f)]
        public float Intensity = 1f;

        [Tooltip("Тинт ambient-подсветки снизу/по бокам (небо/земля), множитель поверх SkyAmbient.")]
        public Color AmbientTint = new Color(0.7f, 0.78f, 0.92f, 1f);

        [Header("Raymarch (перф)")]
        [Tooltip("Число основных шагов марша сквозь оболочку.")]
        [Range(8, 128)]
        public int StepCount = 64;

        [Tooltip("Число шагов вторичного марша к солнцу (самозатенение).")]
        [Range(2, 8)]
        public int LightSteps = 5;

        [Tooltip("Порог прозрачности для раннего выхода из марша (0.01 = останов при 99% непрозрачности).")]
        [Range(0.001f, 0.1f)]
        public float EarlyExitTransmittance = 0.01f;

        [Header("Шум (разрешение текстур; больше — качественнее и дольше печётся)")]
        [Tooltip("Разрешение 3D shape-текстуры (Perlin-Worley база + Worley-эрозия в GBA). 64 — хороший баланс.")]
        public int ShapeTextureResolution = 64;

        [Tooltip("Разрешение 3D detail-текстуры (мелкая Worley-эрозия краёв).")]
        public int DetailTextureResolution = 32;

        [Tooltip("Разрешение 3D weather-текстуры (крупные фронты покрытия).")]
        public int WeatherTextureResolution = 24;

        [Tooltip("Зерно генератора шума: одинаковый seed = одинаковые облака (детерминизм между запусками).")]
        public int NoiseSeed = 1337;

        /// <summary>Profile copy: runtime must not mutate the asset data.</summary>
        public CloudProfile Clone()
        {
            return (CloudProfile)MemberwiseClone();
        }
    }

    public enum CloudDebugMode
    {
        Final = 0,
        Density = 1,
        Coverage = 2,
        Transmittance = 3,
        StepCount = 4,
        Lod = 5,
        ClearMask = 6,
        CloudSize = 7,
        WeatherLod = 8,
    }

    public enum CloudNoiseStyle
    {
        LegacyBands = 0,
        EarthClusters = 1,
    }
}
