using System;
using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// Surface palette (11 colors) in familiar sRGB, as configured in the
    /// inspector. TerrainPalette.ToLinear does the conversion to Linear: the
    /// single sRGB->Linear path, so asset colors and palette constants never diverge.
    /// </summary>
    [Serializable]
    public sealed class TerrainPaletteData
    {
        public Color Sand = new Color(0.80f, 0.73f, 0.55f, 1f);
        public Color Desert = new Color(0.74f, 0.60f, 0.36f, 1f);
        public Color DryGrass = new Color(0.50f, 0.52f, 0.27f, 1f);
        public Color Grass = new Color(0.102f, 0.290f, 0.145f, 1f);
        public Color Forest = new Color(0.12f, 0.28f, 0.10f, 1f);
        public Color Tundra = new Color(0.46f, 0.44f, 0.37f, 1f);
        public Color Rock = new Color(0.45f, 0.41f, 0.36f, 1f);
        public Color Snow = new Color(0.96f, 0.97f, 0.99f, 1f);
        public Color Sea = new Color(0.05f, 0.20f, 0.42f, 1f);
        public Color Soil = new Color(0.50f, 0.40f, 0.26f, 1f);
        public Color Lush = new Color(0.13f, 0.40f, 0.12f, 1f);

        public Color SandLinear => TerrainPalette.ToLinear(Sand);
        public Color DesertLinear => TerrainPalette.ToLinear(Desert);
        public Color DryGrassLinear => TerrainPalette.ToLinear(DryGrass);
        public Color GrassLinear => TerrainPalette.ToLinear(Grass);
        public Color ForestLinear => TerrainPalette.ToLinear(Forest);
        public Color TundraLinear => TerrainPalette.ToLinear(Tundra);
        public Color RockLinear => TerrainPalette.ToLinear(Rock);
        public Color SnowLinear => TerrainPalette.ToLinear(Snow);
        public Color SeaLinear => TerrainPalette.ToLinear(Sea);
        public Color SoilLinear => TerrainPalette.ToLinear(Soil);
        public Color LushLinear => TerrainPalette.ToLinear(Lush);

        public TerrainPaletteData Clone()
        {
            // Color is a struct; MemberwiseClone copies the values fully.
            return (TerrainPaletteData)MemberwiseClone();
        }

        /// <summary>Whether the palettes match by value (for live render tuning).</summary>
        public bool Matches(TerrainPaletteData other)
        {
            return other != null
                && Sand == other.Sand
                && Desert == other.Desert
                && DryGrass == other.DryGrass
                && Grass == other.Grass
                && Forest == other.Forest
                && Tundra == other.Tundra
                && Rock == other.Rock
                && Snow == other.Snow
                && Sea == other.Sea
                && Soil == other.Soil
                && Lush == other.Lush;
        }
    }

    /// <summary>
    /// Procedural terrain profile: shape (fBm/continents/ridges/plains/
    /// detail/warp), color thresholds and palette. Pure data with no
    /// UnityEngine behaviour — lives in an asset (TerrainProfileAsset), is copied
    /// into HeightfieldTerrain when the system is built, and is serialized in tests.
    /// The noise seed stays on the body (BodyAuthoring.TerrainSeed), so one profile
    /// preset can be used on different bodies with different seeds.
    /// Zero/default parameter values give bit-identical legacy fBm — the
    /// HeightfieldTerrain contract is unchanged.
    /// </summary>
    [Serializable]
    public sealed class TerrainProfile
    {
        [Header("Форма")]
        [Tooltip("Амплитуда рельефа над/под средним радиусом (м).")]
        public double AmplitudeMeters = 1000d;

        [Tooltip("Базовая частота (циклов на единичный вектор).")]
        public double BaseFrequency = 3d;

        [Tooltip("Число октав.")]
        public int Octaves = 5;

        [Tooltip("Уровень моря над средним радиусом (м). Ниже −1e30 = моря нет.")]
        public double SeaLevelMeters = -1e30d;

        [Tooltip("Лакунарность fBm: 2 = legacy.")]
        public double Lacunarity = 2d;

        [Tooltip("Затухание амплитуды на октаву: 0.5 = legacy.")]
        public double Gain = 0.5d;

        [Tooltip("Доля ridged-шума 0..1 (горные хребты, только на континентах). 0 = выключен.")]
        public double RidgedMix = 0d;

        /// <summary>Ridged component assembly: 0 = sum of octaves (legacy), 1 = multifractal (branching ridges).</summary>
        public int RidgedMode = (int)TerrainRidgedMode.Legacy;

        /// <summary>Crest sharpening in the multifractal, quantized to integer 1..4. 2 = classic.</summary>
        public double RidgedSharpness = 2d;

        /// <summary>How strongly the upper octave's weight depends on the lower one (ridged multifractal).</summary>
        public double RidgedWeightGain = 2d;

        /// <summary>
        /// Crest level remap in the multifractal: s^γ. 1 = no remap. Tuned by
        /// land fraction; the remaining height is absorbed by AmplitudeMeters.
        /// </summary>
        public double RidgedGamma = 1d;

        /// <summary>Per-octave domain strength 0..1 for the terrain SHAPE. 0 = off.</summary>
        public double SlopeDamp = 0d;

        /// <summary>Slope source for the domain: Accum (by height) or Gradient (by steepness).</summary>
        public int SlopeDampMode = (int)TerrainSlopeDampMode.Off;

        /// <summary>
        /// Base primitive: 0 = value noise (legacy), 1 = gradient Perlin.
        /// Default is legacy (see HeightfieldTerrain.NoiseStyle): Unity applies the
        /// initializer to assets that lack this field, and bitwise checks rely on
        /// the defaults.
        /// </summary>
        public int NoiseStyle = (int)TerrainNoiseStyle.Value;


        /// <summary>Primitive for MASKS and warp: 0 = follow NoiseStyle.</summary>
        public int MaskNoiseStyle = -1;
        [Header("Континенты (океан/суша)")]
        [Tooltip("Частота континентальной маски. 0 = выключена.")]
        public double ContinentFrequency = 0d;

        [Tooltip("Число октав маски континентов.")]
        public int ContinentOctaves = 3;

        [Tooltip("Порог маски: выше — суша, ниже — океан.")]
        public double ContinentThreshold = 0d;

        [Tooltip("Полуширина smoothstep-перехода маски.")]
        public double ContinentSharpness = 0.25d;

        [Tooltip("Глубина океанических впадин в долях амплитуды.")]
        public double ContinentDepth = 0.75d;

        [Header("Континенты: отдельный gain, warp и форма")]
        [Tooltip("Затухание амплитуды маски континентов. 0 = следовать за общим Gain. Отдельная ручка: при общем 0.5 верхние октавы маски гаснут слишком быстро и берег остаётся из двух-трёх гладких пятен.")]
        public double ContinentGain = 0d;

        [Tooltip("Сила ОТДЕЛЬНОГО warp'а континентальной маски. 0 = маска на общем warp'е рельефа. Нужен, чтобы «круглость» материков не наследовала масштаб горного warp'а.")]
        public double ContinentWarpStrength = 0d;

        [Tooltip("Частота warp'а континентальной маски. Ниже ContinentFrequency даёт крупные изгибы берега, выше — мельче.")]
        public double ContinentWarpFrequency = 0d;

        [Tooltip("Октав warp'а континентальной маски.")]
        public int ContinentWarpOctaves = 3;

        [Tooltip("Вклад вытянутого «хребтового» члена маски: continentRaw += ContinentRidgeMix·(1−2·|fBm|). 0 = выключено. Тянет материки в длинные цепи вместо круглых пятен, но сдвигает порог в сторону суши.")]
        public double ContinentRidgeMix = 0d;

        [Tooltip("Частота ridge-члена маски континентов.")]
        public double ContinentRidgeFrequency = 0d;

        [Tooltip("Октав ridge-члена маски континентов.")]
        public int ContinentRidgeOctaves = 2;

        [Tooltip("Экваториальный сдвиг маски, continentRaw += ContinentLatitudeBias·(1−2·|sin φ|). 0 = выключено. Долю суши сам по себе не меняет (член центрирован), двигает только распределение по широте.")]
        public double ContinentLatitudeBias = 0d;

        [Header("Океан и внутренность суши")]
        [Tooltip("Глубина абиссального ложа в нормированных единицах (>0 включает НОВЫЙ путь океана, при этом ContinentDepth не используется). Океан тогда не «шум ниже нуля», а настоящее дно: глубина растёт по мере удаления от берега, поэтому окраины пологие, а ложе плоское.")]
        public double OceanFloorDepth = 0d;

        [Tooltip("Глубина шельфа у берега в нормированных единицах. На суше всегда ноль, в океане даёт пологое мелководье перед окраиной. 0 = шельфа нет.")]
        public double OceanShelfDepth = 0d;

        [Tooltip("Пол внутренности в нормированных единицах (>0 включает). Суша не может опуститься ниже continent·InteriorFloor, поэтому во внутренности материков нет внутренних озёр и морей, а у берега (continent≈0) пол равен нулю и острова/заливы сохраняются.")]
        public double InteriorFloor = 0d;

        [Header("Горные пояса (рельеф не везде одинаково горный)")]
        [Tooltip("Частота маски горных поясов. 0 = выключена (legacy: размах рельефа везде одинаков). Низкая частота = пояса шириной в тысячи километров, как на Земле.")]
        public double OrogenyFrequency = 0d;

        [Tooltip("Число октав маски горных поясов.")]
        public int OrogenyOctaves = 3;

        [Tooltip("Порог маски поясов: выше — горы.")]
        public double OrogenyThreshold = 0d;

        [Tooltip("Полуширина smoothstep-перехода маски поясов.")]
        public double OrogenySharpness = 0.3d;

        [Tooltip("Доля размаха рельефа вне поясов (0..1). Малое значение даёт спокойные низменности вместо горной каши по всей суше. 1 = без поясов (legacy).")]
        public double OrogenyFloor = 1d;

        [Tooltip("Доля размаха, добавляемая в поясе поверх OrogenyFloor.")]
        public double OrogenyGain = 0d;

        [Header("Равнины")]
        [Tooltip("Сила равнин 0..1: в зонах маски рельеф стягивается к низкому плато. 0 = выключено.")]
        public double PlainMix = 0d;

        [Tooltip("Частота низкочастотной маски равнин. 0 = выключена.")]
        public double PlainFrequency = 0d;

        [Tooltip("Число октав маски равнин.")]
        public int PlainOctaves = 2;

        [Tooltip("Порог маски равнин: выше — равнина.")]
        public double PlainThreshold = 0d;

        [Tooltip("Полуширина smoothstep-перехода маски равнин.")]
        public double PlainSharpness = 0.3d;

        [Tooltip("Нормализованная высота плато равнин (доля амплитуды).")]
        public double PlainElevation = 0.1d;

        [Header("Сжатие хвоста (только для ridged-профилей)")]
        [Tooltip("Мягкое сжатие верхнего хвоста формы, нормированные единицы. Это сколько ещё разрешено вырасти над порогом: потолок = TailThreshold + TailKnee. 0 = выключено (по умолчанию), тогда поведение прежнее. Нужно, чтобы калибровка по p99 не задирала вершины: у ridged-профилей тяжёлый хвост.")]
        public double TailKnee = 0d;

        [Tooltip("Порог сжатия (нормированные единицы). Ниже него форма не тронута. Ставить примерно на p99.9.")]
        public double TailThreshold = 0d;

        [Header("Сжатие глубокого ложа (только для океанских хвостов)")]
        [Tooltip("Мягкое сжатие нижнего хвоста формы, нормированные единицы. Зеркало TailKnee: дно упирается в DepthThreshold − DepthKnee. 0 = выключено (по умолчанию). Нужно, если ложе уходит глубже реального океана: у ridged-профиля хвост достигает −25 км при средней глубине −4.4 км.")]
        public double DepthKnee = 0d;

        [Tooltip("Порог нижнего сжатия (нормированные единицы), со знаком. Выше него форма не тронута, поэтому берег и шельф не меняются. Ставить примерно на p5 глубин.")]
        public double DepthThreshold = 0d;

        [Header("Пляж (полоса у воды)")]
        [Tooltip("Высота пляжа над морем (м): ниже — песок в цвете и запрет спавна всего декора. 0 = пляжа нет (legacy).")]
        public double BeachHeightMeters = 0d;

        [Tooltip("Высота полки пляжа над морем (м): береговой рельеф стягивается к ней у уреза воды. 0 = полка выключена (legacy).")]
        public double BeachShelfAltitudeMeters = 0d;

        [Tooltip("Выше этой высоты над морем (м) пляжная полка НЕ опускает рельеф: иначе береговое плато в 2 км стягивалось к 12 м и на внутреннем краю полки получался вертикальный обрыв. 0 = без ограничения (legacy). 300–500 м оставляют пляж только на низком берегу.")]
        public double BeachShelfMaxHeightMeters = 0d;

        [Tooltip("Полуширина полки в единицах continent-маски (расстояние сырого шума от берегового порога). 0 = полка выключена (legacy).")]
        public double BeachShelfWidth = 0d;

        [Tooltip("Макс. множитель ширины полки пляжа (>1 включает неравномерный берег). Ширина по берегу плавно меняется от 1× до этого значения по низкочастотному шуму: где-то узкая полоса, где-то песчаная равнина в 10–15 раз шире. ≤1 = ширина везде одинаковая (legacy).")]
        public double BeachShelfWidthMaxScale = 1d;

        [Tooltip("Частота шума ширины пляжа (циклов на единичный вектор; длина волны ≈ радиус / частота). 0 = выключено. Ниже — крупные зоны, выше — частая смена ширины.")]
        public double BeachShelfWidthNoiseFrequency = 0d;

        [Tooltip("Октав шума ширины пляжа: первая задаёт крупные зоны, остальные добавляют локальную неровность.")]
        public int BeachShelfWidthNoiseOctaves = 4;

        [Tooltip("Ширина «морского плеча» полки в единицах континентальной маски: полоса ЗА порогом, где вес полки гаснет до нуля (0 = авто, 5 % от ширины полки). Раньше полка включалась по порогу скачком, и на пороге, проходящем по высокому рельефу, получался обрыв в сотни метров шириной меньше вершины сетки — на экране частокол вертикальных рёбер.")]
        public double BeachShelfSeawardWidth = 0d;

        [Header("Полярные льды")]
        [Tooltip("Широта края полярных ледяных шапок в градусах (абсолютная, оба полюса). ≤0 = выключено (legacy, бит-в-бит). Площадь выше широты φ — это (1 − sin φ)/2 сферы: 66.5° даёт классические земные ~8 % поверхности.")]
        public double PolarIceLatitudeDeg = 0d;

        [Tooltip("Ширина перехода края льда в градусах широты (полная, от веса 0 до 1).")]
        public double PolarIceFadeDeg = 1.2d;

        [Tooltip("Высота ледяного щита над уровнем моря, м. Это тонкий морской лёд, а не купол: океан внутри шапки заливается плоским льдом на этой высоте, суша выше остаётся своей формы и просто белеет.")]
        public double PolarIceThicknessMeters = 0d;

        [Tooltip("Разброс широты края льда, градусы (0 = ровная окружность).")]
        public double PolarIceEdgeAmplitudeDeg = 0d;

        [Tooltip("Частота изрезанности края (циклов на единичный вектор; ~6 = лопасти континентального масштаба).")]
        public double PolarIceEdgeFrequency = 0d;

        [Tooltip("Число октав изрезанности края.")]
        public int PolarIceEdgeOctaves = 2;

        [Header("Деталь и domain warp")]
        [Tooltip("Мелкомасштабная деталь как доля амплитуды (0 = выключена).")]
        public double DetailMix = 0d;

        [Tooltip("Базовая частота детали (циклов на единичный вектор). 0 = выключена.")]
        public double DetailFrequency = 0d;

        [Tooltip("Число октав детали.")]
        public int DetailOctaves = 5;

        [Tooltip("Сила domain-warp в единицах направления (типично 0.05..0.3). 0 = выключен.")]
        public double WarpStrength = 0d;

        [Tooltip("Базовая частота warp-шума (независимый поток сида).")]
        public double WarpFrequency = 1d;

        [Tooltip("Число октав warp-шума.")]
        public int WarpOctaves = 2;

        [Tooltip("Сдвиг warp-потока (целый).")]
        public int WarpSeedOffset = 0;

        [Header("Цвет рельефа (скалы, снег, биомы)")]
        [Tooltip("Порог rock-override в tan склона (круче — скала на любой высоте). 0 = выключен.")]
        public double ColorRockSlopeTan = 0d;

        [Tooltip("Полуширина бленда в скалу (единицы tan).")]
        public double ColorRockSlopeWidth = 0.1d;

        [Tooltip("Мин. нормированная высота для скалы: камни только на крупных горах. 0 = без порога.")]
        public double ColorRockHeightMin = 0d;

        [Tooltip("Ширина размытия нижней границы скалы (единицы t). Граница — не линия уровня: " +
                 "скала проявляется плавно. 0 = ступенька (старое поведение).")]
        public double ColorRockHeightFade = 0.12d;

        [Tooltip("Макс. склон для снега в tan (круче — скала). 0 = выключен.")]
        public double ColorSnowSlopeTan = 0d;

        [Tooltip("Частота шума цветовой маски (разбивка полос). 0 = выключена.")]
        public double ColorNoiseFrequency = 0d;

        [Tooltip("Число октав шума маски.")]
        public int ColorNoiseOctaves = 3;

        [Tooltip("Сила маски (сдвиг t перед bands). 0 = выключена.")]
        public double ColorNoiseStrength = 0d;

        [Tooltip("Сдвиг потока маски (целый).")]
        public int ColorNoiseSeedOffset = 0;

        [Tooltip("Частота мелкомасштабной цветовой детали (моттлинг земли). 0 = выключена.")]
        public double ColorDetailFrequency = 0d;

        [Tooltip("Число октав цветовой детали.")]
        public int ColorDetailOctaves = 3;

        [Tooltip("Сила моттлинга 0..1 (0 = выключена).")]
        public double ColorDetailStrength = 0d;

        [Tooltip("Сдвиг потока цветовой детали (целый).")]
        public int ColorDetailSeedOffset = 0;

        [Header("Марсианский рельеф (Enabled = 0 → не используется, legacy бит-в-бит)")]
        [Tooltip("Процедурный рельеф «Марс-подобной» планеты: дихотомия, вулканы, каньоны, кратеры, слои пород, полярные отложения. Когда Enabled = 1, он ЗАМЕНЯЕТ обычную форму (fBm, континенты, океан). Готовые значения: Tools/Galilego/Planets/Create Mars-like Planet.")]
        public MartianReliefParams Martian;

        [Header("Палитра")]
        public TerrainPaletteData Palette = new TerrainPaletteData();

        [Header("Текстуры рельефа (null = только процедурная палитра)")]
        [Tooltip("Альбедо низкогорья (обычно до ~60 м над морем).")]
        public Texture2D TextureLow;

        [Tooltip("Альбедо среднего пояса.")]
        public Texture2D TextureMid;

        [Tooltip("Альбедо высокогорья.")]
        public Texture2D TextureHigh;

        [Tooltip("Альбедо крутых склонов (скалы).")]
        public Texture2D TextureSteep;

        [Tooltip("Карта затенения (мягкий AO рельефа).")]
        public Texture2D TextureOcclusion;

        [Tooltip("Нормаль МИКРОРЕЛЬЕФА реголита (тангаж-пространство, линейная): " +
                 "пыль и мелкая фракция на ровных участках. Даёт чёткий край следа, " +
                 "шершавое искрение при низком Солнце и глубину, которой не даёт " +
                 "альбедо. Генерируется Tools/Textures/GenerateRegolithTextures.py; " +
                 "альфа альбедо-текстуры хранит полость (AO).")]
        public Texture2D TextureDetailNormal;

        [Tooltip("Нормаль микрорьефа на КРУТЫХ склонах (щебень, обломки, валы " +
                 "кратеров). Смешивается по тем же весам, что и альбедо steep.")]
        public Texture2D TextureDetailNormalSteep;

        [Tooltip("Сила микрорьефа: 0 = только геометрия, 1 = нормаль-карта полностью " +
                 "заменяет нормаль поверхности. 0.7-0.8 — реголит; выше начинает " +
                 "читаться как шум, а не как грунт.")]
        [Range(0f, 1f)]
        public float DetailNormalStrength = 0.75f;

        [Tooltip("Повторов текстуры на метр (0.04 = тайл 25 м).")]
        public double TextureScale = 0.04d;

        [Tooltip("Средняя ЛИНЕЙНАЯ яркость набора TextureLow/Mid/High/Steep. 0 = прежний " +
                 "режим: фото-текстуры ЗАМЕНЯЮТ цвет палитры (Терра). Больше 0 = " +
                 "безатмосферное тело: текстура — ОТНОСИТЕЛЬНАЯ модуляция (делится на это " +
                 "среднее), поэтому палитра и macro-альбедо (моря/нагорья) остаются, а " +
                 "абсолютная яркость от карты не зависит — перехода диск→рельеф не видно. " +
                 "Ставить равным измеренному среднему набора (реголит: 0.292).")]
        public float DetailAlbedoMean;

        [Header("Макро-карта тела (equirect, для вида с высоты и орбиты)")]
        [Tooltip("Запечённое альбедо в телесных координатах: R = множитель альбедо / 2 " +
                 "(тот же формат, что у карты дальнего диска). Даёт чёткие моря, лучи и " +
                 "кратерные выбросы там, где вершинная деталь уже сглажена. " +
                 "Пекётся: Tools/Galilego/Airless Bodies/Bake lunar macro maps.")]
        public Texture2D MacroAlbedo;

        [Tooltip("MacroAlbedo — цветная карта (RGB, sRGB) для землеподобных тел, а не " +
                 "скалярный множитель R = альбедо/2, как у лунной карты. Один и тот же " +
                 "бейк кормит рельеф с высоты и дальний диск.")]
        public bool MacroAlbedoIsColor;

        [Tooltip("Запечённая нормаль ПОВЕРХНОСТИ в телесных координатах (xyz = n*0.5+0.5). " +
                 "Освещает рельеф там, где сетка чанка крупнее текселя: валы кратеров и " +
                 "борозды видны с сотен километров, а не только под ногами.")]
        public Texture2D MacroNormal;

        [Tooltip("Сила макро-альбедо. 1 = карта полностью заменяет вершинную маску на " +
                 "высоте (на земле, где тексель крупнее пикселя, карта плавно уходит).")]
        public float MacroAlbedoStrength = 1f;

        [Tooltip("Сила макро-нормали. 1 = полный рельеф карты, 0 = только геометрия.")]
        public float MacroNormalStrength = 1f;

        [Tooltip("Запечённый ГОРИЗОНТ тела, азимуты 0–135° (RGBA = 4 азимута, угол в " +
                 "нелинейной 8-битной кодировке). Это единственный способ погасить солнце " +
                 "за валом кратера дальше дистанции теней HDRP: на терминаторе солнце в " +
                 "паре градусов над горизонтом, и без карты горизонта каждый обращённый к " +
                 "солнцу склон светится из чёрного ландшафта. " +
                 "Пекётся: Tools/Galilego/Airless Bodies/Bake lunar macro maps.")]
        public Texture2D MacroHorizonA;

        [Tooltip("Запечённый горизонт, азимуты 180–315° (продолжение MacroHorizonA).")]
        public Texture2D MacroHorizonB;

        [Tooltip("Сила запечённого горизонта: 0 = выключено (дальние валы не затеняют).")]
        public float MacroHorizonStrength = 1f;

        /// <summary>
        /// Fingerprint of the exact authoring state the macro maps were baked from
        /// (LunarParams + palette + baker version). Written by LunarMacroMapBaker; 0 =
        /// never baked. LunarMacroMapAutoBaker compares it with the live state and
        /// rebakes when it differs, so a slider edit cannot leave a stale terminator.
        /// </summary>
        [HideInInspector]
        public long MacroBakeHash;

        [Header("Лунный рельеф (безатмосферные кратерированные тела)")]
        [Tooltip("Генератор кратеров, бассейнов и морей. При Enabled заменяет fBm/континенты этого профиля.")]
        public LunarReliefSettings Lunar = new LunarReliefSettings();

        [Tooltip("Шаг выборки нормали, м. 0 = прежний 1e-4 рад (~170 м на Луне: мелкие кратеры не видны). " +
            "Для кратерированных тел ставьте 1–5 м.")]
        public double NormalEpsilonMeters;

        public double LowMidBlendStart = 30d;
        public double LowMidBlendEnd = 60d;
        public double MidHighBlendStart = 2500d;
        public double MidHighBlendEnd = 3500d;
        public double SteepBlendStart = 0.7d;
        public double SteepBlendEnd = 1.4d;

        public TerrainProfile Clone()
        {
            TerrainProfile copy = (TerrainProfile)MemberwiseClone();
            copy.Palette = Palette != null ? Palette.Clone() : new TerrainPaletteData();
            copy.Lunar = Lunar != null ? Lunar.Clone() : new LunarReliefSettings();
            return copy;
        }

        /// <summary>
        /// "Planet like Earth" preset: moderate relief (~0.8% of radius), continents +
        /// sparse ridges + plains + light warp, slope color and a noise mask.
        ///
        /// SOURCE OF TRUTH is the .asset, not this method: the game loads
        /// Assets/_Project/Profiles/Terrain/EarthLike.asset from OutdoorsScene, so this
        /// method is only used by tests and must match the asset (checked by
        /// T117_EarthLikeProfileDrift, which reads the .asset as text).
        ///
        /// Amplitude stays a function of radius: the asset stores a fixed 9144 m, while
        /// for another body the scale must be computed from its radius.
        ///
        /// Ocean/interior/orogeny stay ZERO here on purpose: EarthLike.asset is a legacy
        /// value-noise profile with bit-identical shape. The new ocean model lives in
        /// EarthLike_Perlin.asset, referenced by OutdoorsScene.
        /// </summary>
        public static TerrainProfile CreateEarthLike(double radius)
        {
            return new TerrainProfile
            {
                AmplitudeMeters = System.Math.Max(200d, radius * 0.008d),
                BaseFrequency = 20d,
                Octaves = 10,
                SeaLevelMeters = 0d,
                Lacunarity = 2d,
                Gain = 0.5d,
                ContinentFrequency = 4d,
                ContinentOctaves = 3,
                ContinentThreshold = -0.1d,
                ContinentSharpness = 0.3d,
                ContinentDepth = 1.2d,
                RidgedMix = 0.7d,
                PlainMix = 0.85d,
                PlainFrequency = 1.8d,
                PlainOctaves = 2,
                PlainThreshold = 0.05d,
                PlainSharpness = 0.25d,
                PlainElevation = 0.1d,
                BeachHeightMeters = 12d,
                BeachShelfAltitudeMeters = 8d,
                BeachShelfWidth = 0.08d,
                BeachShelfWidthMaxScale = 14d,
                BeachShelfWidthNoiseFrequency = 150d,
                BeachShelfWidthNoiseOctaves = 4,
                // Seaward shoulder — 5% of the shelf width, i.e. 0.004 in mask
                // units (~1.5 km in meters). Set explicitly rather than auto-zero so
                // the value is visible in the inspector and the asset.
                BeachShelfSeawardWidth = 0.004d,
                DetailMix = 0d,
                DetailFrequency = 0d,
                DetailOctaves = 5,
                WarpStrength = 0.1d,
                WarpFrequency = 2d,
                WarpOctaves = 2,
                ColorRockSlopeTan = 0.6d,
                ColorRockSlopeWidth = 0.15d,
                ColorRockHeightMin = 0.4d,
                ColorRockHeightFade = 0.12d,
                ColorSnowSlopeTan = 0.5d,
                ColorNoiseFrequency = 25d,
                ColorNoiseOctaves = 4,
                ColorNoiseStrength = 0.09d,
                ColorDetailFrequency = 400d,
                ColorDetailOctaves = 3,
                ColorDetailStrength = 0.15d
            };
        }

        /// <summary>
        /// Diagnostics for the slope-domain windows. Returns a warning string, or
        /// null if everything is fine.
        ///
        /// A separate method rather than OnValidate because TerrainProfile is a
        /// plain [Serializable] class, not a UnityEngine.Object: Unity does not call
        /// OnValidate on those. The real entry point is TerrainProfileAsset.OnValidate.
        ///
        /// Warns instead of auto-fixing because when Gain * Lacunarity != 1 the per-(o+1)
        /// normalization stops dividing by a constant and the correct windows depend on
        /// the whole profile — guessing them would silently reshape the terrain. The
        /// runtime guard lives in TerrainNoiseParams.FromTerrain.
        /// </summary>
        public string ValidateSlopeDampWindows()
        {
            if (!(SlopeDamp > 0d) || SlopeDampMode == (int)TerrainSlopeDampMode.Off)
            {
                return null;
            }

            if (TerrainNoise.SlopeDampWindowsValid(Gain, Lacunarity))
            {
                return null;
            }

            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return "Gain " + Gain.ToString("F3", ci)
                + " * Lacunarity " + Lacunarity.ToString("F3", ci)
                + " = " + (Gain * Lacunarity).ToString("F4", ci)
                + ", а окна домена по склону откалиброваны под произведение 1."
                + " Домен SlopeDamp будет отключён при загрузке (см. TerrainNoiseParams.FromTerrain):"
                + " при != 1 вклад октавы в наклон растёт как (Gain*Lacunarity)^o, и нормировка"
                + " на (o+1) перестаёт делить на константу. Верните Gain*Lacunarity = 1"
                + " (обычно Gain 0.5 при Lacunarity 2) либо выключите SlopeDamp.";
        }
    }
}
