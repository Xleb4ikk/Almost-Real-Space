using System.Collections.Generic;
using Galilego.Core;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Исходные данные генератора иллюминатора M-11. Радиус, выступ фланца, радиус канала,
    /// болты и сегментация — те же, что у крышки M-08 (иллюминатор встаёт на верх кольца
    /// вместо неё). Игрок меняет радиус стекла и угол наклона стального конуса вокруг окна.
    /// </summary>
    public struct PortholeShape
    {
        /// <summary>Радиус наружной обшивки кольца-хозяина, м.</summary>
        public float Radius;

        /// <summary>Выступ фланца кольца за обшивку, м.</summary>
        public float Overhang;

        /// <summary>Радиус канала кольца по губе фланца, м.</summary>
        public float BoreRadius;

        /// <summary>Радиус светового проёма (стекло), м. 0 — по умолчанию; зажимается в допустимый диапазон.</summary>
        public float GlassRadius;

        /// <summary>
        /// Угол наклона стального конуса (вся площадь верха от края плиты к стеклу) к плите,
        /// градусы. 0 — по умолчанию (30°); зажимается в [BezelMinDegrees, BezelMaxDegrees].
        /// </summary>
        public float BezelDegrees;

        /// <summary>Сегментов по окружности (24–256).</summary>
        public int Segments;

        /// <summary>Болтов по кругу крепления плиты (0–64).</summary>
        public int BoltCount;

        public float MetersPerTile;
    }

    /// <summary>
    /// Размеры иллюминатора. Считаются в одном месте (<see cref="PortholeMesh.Measure"/>),
    /// чтобы меш, коллайдер, масса и интерфейс не разошлись. Игрок меняет диаметр стекла
    /// (ЛКМ ←/→) и угол конуса вокруг окна (ЛКМ ↑/↓); выпуклость купола — производная от
    /// радиуса стекла (DomeRatio), отдельной настройки у неё нет.
    /// </summary>
    public sealed class PortholeDims
    {
        /// <summary>Размеры плиты-основания (общие с крышкой M-08).</summary>
        public HullCapDims Cap;

        public float Radius;
        public float Outer;

        /// <summary>Верх плиты над торцом кольца, м.</summary>
        public float Top;

        /// <summary>Радиус стекла и допустимый диапазон для этого кольца, м.</summary>
        public float Glass;
        public float GlassMin;
        public float GlassMax;

        /// <summary>Угол конуса вокруг окна (градусы), зажатый в допустимый диапазон.</summary>
        public float BezelDegrees;

        /// <summary>
        /// Стальной конусный обод вокруг стекла: ширина основания, внешний радиус, высота конуса
        /// над плитой и высота узкой вертикальной юбки у основания конуса.
        /// </summary>
        public float FlangeWidth;
        public float FlangeOuter;
        public float FlangeRise;
        public float FlangeSkirt;

        /// <summary>Высота кромки стекла над торцом кольца, м.</summary>
        public float EdgeY;

        /// <summary>Стрела купола, м: DomeRatio × радиус стекла.</summary>
        public float Rise;

        /// <summary>Радиус сферы наружной поверхности стекла и высота её центра, м.</summary>
        public float SphereRadius;
        public float CenterY;

        /// <summary>Полярный угол кромки стекла от оси, рад.</summary>
        public float EdgeAngle;

        public float GlassThickness;

        /// <summary>Радиус прутка армирования, м (растёт с окном, прутков мало и они крупные).</summary>
        public float RibRadius;

        /// <summary>
        /// Кромочный ободок: радиус прутка (толще меридиана в 1,4 раза), радиус кольца и высота
        /// его центра. Ободок лежит на стальном фланце вокруг проёма (низ утоплен во фланец).
        /// </summary>
        public float CollarRib;
        public float CollarRadius;
        public float CollarY;

        /// <summary>Центральная ступица: радиус, высота над стеклом и высота верха.</summary>
        public float HubRadius;
        public float HubHeight;
        public float HubTop;

        /// <summary>Полная высота детали от торца кольца, м. Игрок её не задаёт: она следует за диаметром окна.</summary>
        public float Height;
    }

    /// <summary>
    /// Процедурная геометрия верхнего иллюминатора M-11: плита-основание (как у крышки M-08:
    /// прокладка, поясок-центратор, болты по кругу кольца), а вся площадь верха — наклонный
    /// стальной конус от края плиты к кромке стекла (как наконечник ракеты с окном в вершине),
    /// в вершине — умеренно выпуклое стекло и поверх стекла редкий армирующий каркас: ступица,
    /// несколько меридианов, кольца и кромочный ободок, венчающий конус.
    ///
    /// Ось — локальный Y, низ детали (низ прокладки) в y = 0 ложится на верхний торец кольца.
    /// Меняется только диаметр стекла; высота купола — доля DomeRatio от его радиуса.
    /// Профили тел вращения обходятся так, что наружная нормаль сегмента — (dy, −dr):
    /// справа от направления обхода.
    ///
    /// 6 подмешей (PortholeMesh.Sub*): 0 плита, 1 потолок, 2 сталь, 3 прокладка, 4 стекло,
    /// 5 армирование.
    /// </summary>
    public static class PortholeMesh
    {
        public const int SubPlate = 0;
        public const int SubCeiling = 1;
        public const int SubSteel = 2;
        public const int SubGasket = 3;
        public const int SubGlass = 4;
        public const int SubArmor = 5;
        public const int SubmeshCount = 6;

        /// <summary>
        /// Стрела купола как доля радиуса стекла. 0,4 — умеренно выпуклый купол
        /// (0,8 — почти полусфера, 1,0 — полусфера). Высота детали задаётся только диаметром окна.
        /// </summary>
        public const float DomeRatio = 0.4f;

        /// <summary>Толщина стекла (триплекс), м.</summary>
        public const float GlassThicknessM = 0.024f;

        /// <summary>Кромка стекла утоплена под верх конусного обода на эту величину, м.</summary>
        private const float EdgeDrop = 0.010f;

        /// <summary>Узкая стальная губа-фаска по верху конуса (и ширина верхнего торца), м.</summary>
        private const float BezelLip = 0.006f;

        /// <summary>Угол конуса по умолчанию (30°), пределы и шаг ЛКМ ↑/↓ — в градусах.</summary>
        public const float BezelDefaultDegrees = 30f;
        public const float BezelMinDegrees = 10f;
        public const float BezelMaxDegrees = 60f;
        public const float BezelStepDegrees = 5f;

        /// <summary>Склон конуса (tan угла): высота на единицу радиуса.</summary>
        private static float BezelSlopeFor(float degrees)
        {
            return Mathf.Tan(degrees * Mathf.Deg2Rad);
        }

        private const float Tau = Mathf.PI * 2f;

        // ─── Размеры ─────────────────────────────────────────────────────────

        /// <summary>
        /// Условная ширина пояса болтов у стекла (от неё размер головок и шаг кольца); сама
        /// площадь верха — сплошной конус от края плиты, отдельного плоского фланца нет.
        /// </summary>
        private static float FlangeWidthFor(float glass)
        {
            return Mathf.Clamp(0.07f + (0.06f * glass), 0.08f, 0.30f);
        }

        private static HullCapShape CapShape(PortholeShape s)
        {
            return new HullCapShape
            {
                Radius = s.Radius,
                Overhang = s.Overhang,
                BoreRadius = s.BoreRadius,
                Segments = s.Segments,
                BoltCount = s.BoltCount,
                MetersPerTile = s.MetersPerTile,
            };
        }

        /// <summary>Стекло по умолчанию для кольца этого радиуса: чуть больше половины, м.</summary>
        public static float DefaultGlass(PortholeShape shape)
        {
            PortholeDims d = Measure(WithGlass(shape, 0f), true);
            return Mathf.Clamp(d.Radius * 0.55f, d.GlassMin, d.GlassMax);
        }

        private static PortholeShape WithGlass(PortholeShape s, float glass)
        {
            s.GlassRadius = glass;
            return s;
        }

        /// <summary>Размеры иллюминатора для кольца и стекла из shape. Всё следует за радиусом.</summary>
        public static PortholeDims Measure(PortholeShape shape)
        {
            return Measure(shape, false);
        }

        private static PortholeDims Measure(PortholeShape shape, bool rangeOnly)
        {
            HullCapDims c = HullCapMesh.Measure(CapShape(shape));
            var d = new PortholeDims
            {
                Cap = c,
                Radius = c.Radius,
                Outer = c.Outer,
                Top = c.Thickness,
                GlassThickness = GlassThicknessM,
            };

            // Кромочный ободок у стекла не должен наезжать на болты крепления плиты, а проём —
            // выходить за канал кольца. Вся площадь верха — конус, его основание всегда на краю
            // плиты, поэтому диапазон стекла ограничивают только ободок у кромки и канал кольца.
            float washerRadius = c.BoltRadius * 1.15f * 1.75f;
            float limit = c.BoltCircle - washerRadius - 0.012f;
            float lo = 0.02f;
            float hi = Mathf.Max(lo + 0.01f, limit);
            for (int i = 0; i < 30; i++)
            {
                float mid = (lo + hi) * 0.5f;
                float collarOuter = mid + (1.7f * 1.4f
                    * Mathf.Clamp(0.010f + (0.012f * mid), 0.014f, 0.040f));
                if (collarOuter <= limit)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            d.GlassMax = Mathf.Min(lo, Mathf.Max(0.05f, c.SpigotInner - 0.012f));
            d.GlassMin = Mathf.Min(d.GlassMax, 0.15f);
            if (rangeOnly)
            {
                return d;
            }

            float wanted = shape.GlassRadius > 0f ? shape.GlassRadius : d.Radius * 0.55f;
            d.Glass = Mathf.Clamp(wanted, d.GlassMin, d.GlassMax);

            // Вся площадь верха плиты — наклонный стальной конус от края плиты к кромке
            // стекла (как наконечник ракеты с окном в вершине); плоской полки вокруг нет.
            d.FlangeOuter = d.Outer - c.TopChamfer;
            d.FlangeWidth = Mathf.Max(0f, d.FlangeOuter - d.Glass);
            float bezelSpan = Mathf.Max(0.02f, d.FlangeOuter - (d.Glass + BezelLip));
            d.BezelDegrees = Mathf.Clamp(shape.BezelDegrees > 0f ? shape.BezelDegrees : BezelDefaultDegrees,
                BezelMinDegrees, BezelMaxDegrees);
            d.FlangeRise = bezelSpan * BezelSlopeFor(d.BezelDegrees);
            d.FlangeSkirt = Mathf.Min(0.004f, d.FlangeRise * 0.08f);
            d.EdgeY = d.Top + d.FlangeRise - EdgeDrop;
            float g = d.Glass;
            float h = g * DomeRatio;
            d.Rise = h;
            d.RibRadius = Mathf.Clamp(0.010f + (0.012f * g), 0.014f, 0.040f);
            d.SphereRadius = ((g * g) + (h * h)) / (2f * h);
            d.CenterY = d.EdgeY + h - d.SphereRadius;
            d.EdgeAngle = Mathf.Asin(Mathf.Clamp01(g / d.SphereRadius));

            // Кромочный ободок венчает конусный обод у самой кромки стекла: центр трубки на
            // 0.35 её радиуса над поверхностью склона на радиусе кольца, низ утоплен в склон
            // и стекло — ободок не парит над плитой ни при каком угле конуса.
            d.CollarRib = d.RibRadius * 1.4f;
            d.CollarRadius = d.Glass + (d.CollarRib * 0.70f);
            float collarT = Mathf.Clamp01((d.FlangeOuter - d.CollarRadius) / bezelSpan);
            float coneAtCollar = d.Top + d.FlangeSkirt + ((d.FlangeRise - d.FlangeSkirt) * collarT);
            d.CollarY = coneAtCollar + (d.CollarRib * 0.35f);

            d.HubRadius = Mathf.Clamp(0.035f + (0.035f * g), 0.05f, 0.13f);
            float crown = d.EdgeY + h;
            d.HubHeight = Mathf.Max(0.034f, d.RibRadius * 1.9f);
            d.HubTop = crown + d.HubHeight;
            d.Height = d.EdgeY + h + d.HubHeight;
            return d;
        }

        /// <summary>Ширина наклонного конуса от края плиты до верхнего торца у стекла, м.</summary>
        private static float BezelSpan(PortholeDims d)
        {
            return Mathf.Max(0.02f, d.FlangeOuter - (d.Glass + BezelLip));
        }

        /// <summary>Высота поверхности конусного обода на радиусе r, м (от низа детали).</summary>
        private static float BezelY(PortholeDims d, float r)
        {
            float span = d.FlangeOuter - (d.Glass + BezelLip);
            if (span <= 1e-5f)
            {
                return d.Top + d.FlangeRise;
            }

            float t = Mathf.Clamp01((d.FlangeOuter - r) / span);
            return d.Top + d.FlangeSkirt + ((d.FlangeRise - d.FlangeSkirt) * t);
        }

        /// <summary>Диапазон радиусов стекла для кольца: [min, max], м.</summary>
        public static void GlassRange(PortholeShape shape, out float min, out float max)
        {
            PortholeDims d = Measure(shape, true);
            min = d.GlassMin;
            max = d.GlassMax;
        }

        /// <summary>Зажать радиус стекла в допустимый для этого кольца диапазон, м.</summary>
        public static float ClampGlass(PortholeShape shape, float glass)
        {
            PortholeDims d = Measure(shape, true);
            return Mathf.Clamp(glass > 0f ? glass : d.Radius * 0.55f, d.GlassMin, d.GlassMax);
        }

        /// <summary>Число меридианов: мало (6–16), шаг по кромке порядка 0,75 м, всегда чётное.</summary>
        private static int MeridianCount(float glass)
        {
            return Mathf.Clamp(Mathf.RoundToInt(Tau * glass / 0.75f / 2f) * 2, 6, 16);
        }

        /// <summary>Число внутренних колец-параллелей (кромочное — отдельно): 1–3.</summary>
        private static int RingCount(float glass)
        {
            return Mathf.Clamp(Mathf.RoundToInt(glass / 0.70f), 1, 3);
        }

        // ─── Меш ─────────────────────────────────────────────────────────────

        /// <summary>Заполнить существующий меш (меш переиспользуется, не пересоздаётся).</summary>
        public static void Fill(Mesh target, PortholeShape shape)
        {
            PortholeDims d = Measure(shape);
            HullCapDims c = d.Cap;
            int segments = Mathf.Clamp(shape.Segments, 24, 256);
            int boltCount = Mathf.Clamp(shape.BoltCount, 0, 64);
            float tile = Mathf.Max(0.05f, shape.MetersPerTile);

            var b = new Builder(tile);
            float[] nodes = Nodes(segments);

            float g = d.Glass;
            float gasket = c.GasketHeight;
            float top = d.Top;
            float flangeTop = top + d.FlangeRise;

            // ── Потолок кабины вокруг проёма, поясок-центратор ──
            b.Lathe(nodes, g, 0f, c.SpigotInner, 0f, SubCeiling);
            b.Lathe(nodes, c.SpigotInner, 0f, c.SpigotInner, -c.SpigotDepth, SubCeiling);
            b.Lathe(nodes, c.SpigotInner, -c.SpigotDepth, c.SpigotOuter, -c.SpigotDepth, SubCeiling);
            b.Lathe(nodes, c.SpigotOuter, -c.SpigotDepth, c.SpigotOuter, 0f, SubCeiling);

            // ── Откос проёма (виден изнутри): стальная гильза от потолка до кромки стекла ──
            b.Lathe(nodes, g, d.EdgeY, g, 0f, SubSteel);

            // ── Прокладка и плита: как у крышки, но без центрального люка ──
            b.Lathe(nodes, c.SpigotOuter, 0f, c.GasketRadius, 0f, SubGasket);
            b.Lathe(nodes, c.GasketRadius, 0f, c.GasketRadius, gasket, SubGasket);
            b.Lathe(nodes, c.GasketRadius, gasket, d.Outer - c.BottomChamfer, gasket, SubPlate);
            b.Lathe(nodes, d.Outer - c.BottomChamfer, gasket, d.Outer, gasket + c.BottomChamfer, SubPlate);
            b.Lathe(nodes, d.Outer, gasket + c.BottomChamfer, d.Outer, top - c.TopChamfer, SubPlate);
            b.Lathe(nodes, d.Outer, top - c.TopChamfer, d.Outer - c.TopChamfer, top, SubPlate);

            // ── Стальной конусный обод: вся площадь верха — один наклонный склон от края
            // плиты к кромке стекла, плоской полки вокруг окна нет ──
            float skirt = d.FlangeSkirt;
            float lip = BezelLip;
            float bezelTopR = g + lip;
            b.Lathe(nodes, d.FlangeOuter, top, d.FlangeOuter, top + skirt, SubSteel);
            b.Lathe(nodes, d.FlangeOuter, top + skirt, bezelTopR, flangeTop, SubSteel);
            b.Lathe(nodes, bezelTopR, flangeTop, g, flangeTop - lip, SubSteel);
            b.Lathe(nodes, g, flangeTop - lip, g, d.EdgeY, SubSteel);

            // ── Болты крепления по кругу кольца: шайба + шестигранная головка, ось — по
            // нормали к склону конуса (болт стоит перпендикулярно металлу при любом угле) ──
            float angleRad = d.BezelDegrees * Mathf.Deg2Rad;
            float sinA = Mathf.Sin(angleRad);
            float cosA = Mathf.Cos(angleRad);
            Vector3 upAxis = Vector3.up;
            float mountWasherRadius = c.BoltRadius * 1.15f * 1.75f;
            if (boltCount > 0)
            {
                float head = c.BoltRadius * 1.15f;
                float washer = Mathf.Max(0.0012f, c.BoltRadius * 0.28f);
                float embed = Mathf.Min(0.002f, (washer * 0.5f) + 0.001f);
                float mountY = BezelY(d, c.BoltCircle);
                for (int i = 0; i < boltCount; i++)
                {
                    float a = Tau * i / boltCount;
                    float ca = Mathf.Cos(a);
                    float sa = Mathf.Sin(a);
                    var radial = new Vector3(ca, 0f, sa);
                    var tangent = new Vector3(-sa, 0f, ca);
                    Vector3 axis = (radial * sinA) + (upAxis * cosA);
                    Vector3 seat = (radial * c.BoltCircle) + (upAxis * mountY);
                    b.PrismAlong(12, seat, axis, tangent, -embed, washer - embed,
                        head * 1.75f, 0f, true, SubSteel);
                    b.PrismAlong(6, seat, axis, tangent, washer - embed, washer - embed + c.BoltHeight,
                        head, a, true, SubSteel);
                }
            }

            // ── Мелкие болты конусного обода на верхнем поясе склона, вокруг кромочного
            // ободка (только если между ободком и болтами крепления есть место); ось — тоже
            // по нормали к склону ──
            float fb = Mathf.Clamp(FlangeWidthFor(g) * 0.12f, 0.006f, 0.014f);
            float boltRing = g + Mathf.Max((d.CollarRib * 1.7f) + (fb * 1.3f),
                Mathf.Min(FlangeWidthFor(g) * 0.68f, BezelSpan(d) * 0.5f));
            if (boltRing + (fb * 1.3f) <= c.BoltCircle - mountWasherRadius)
            {
                float ringY = BezelY(d, boltRing);
                int flangeBolts = Mathf.Clamp(Mathf.RoundToInt(Tau * boltRing / (fb * 7.5f)), 8, 96);
                flangeBolts &= ~1;
                for (int i = 0; i < flangeBolts; i++)
                {
                    float a = (Tau * i / flangeBolts) + (Tau / (flangeBolts * 2f));
                    float ca = Mathf.Cos(a);
                    float sa = Mathf.Sin(a);
                    var radial = new Vector3(ca, 0f, sa);
                    var tangent = new Vector3(-sa, 0f, ca);
                    Vector3 axis = (radial * sinA) + (upAxis * cosA);
                    Vector3 seat = (radial * boltRing) + (upAxis * ringY);
                    b.PrismAlong(6, seat, axis, tangent, -fb * 0.25f, fb * 0.95f, fb, a, true, SubSteel);
                }
            }

            // ── Рёбра жёсткости под плитой (вид из кабины), если вокруг проёма есть место ──
            BuildUnderside(b, d);

            // ── Стекло, прокладка по кромке и армирование ──
            BuildGlass(b, nodes, d);
            BuildArmor(b, nodes, d, segments);

            target.Clear();
            if (b.Positions.Count > 65000)
            {
                target.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            target.name = "Porthole_" + d.Radius.ToString("F2") + "_" + d.Glass.ToString("F2");
            target.subMeshCount = SubmeshCount;
            target.SetVertices(b.Positions);
            target.SetNormals(b.Normals);
            target.SetUVs(0, b.Uvs);
            for (int i = 0; i < SubmeshCount; i++)
            {
                target.SetTriangles(b.Triangles[i], i, false);
            }

            target.RecalculateBounds();
        }

        /// <summary>Радиальные рёбра на изнанке плиты в кольце между проёмом и центратором.</summary>
        private static void BuildUnderside(Builder b, PortholeDims d)
        {
            HullCapDims c = d.Cap;
            float r0 = d.Glass + 0.018f;
            float r1 = c.SpigotInner - 0.008f;
            if (r1 - r0 < 0.09f)
            {
                return;
            }

            float ribWidth = Mathf.Clamp(d.Radius * 0.010f, 0.010f, 0.028f);
            float ribDepth = Mathf.Clamp(d.Radius * 0.012f, 0.012f, 0.036f);
            int ribs = d.Radius < 0.45f ? 4 : 12;
            for (int i = 0; i < ribs; i++)
            {
                b.RadialBox(Tau * i / ribs, r0, r1, ribWidth * 0.5f, -ribDepth, SubSteel);
            }
        }

        /// <summary>
        /// Стекло: две сферические оболочки (наружная и внутренняя) с общей осью, торец
        /// между ними и тонкая резиновая прокладка по кромке под кромочным ободком.
        /// </summary>
        private static void BuildGlass(Builder b, float[] nodes, PortholeDims d)
        {
            float rs = d.SphereRadius;
            float ri = rs - d.GlassThickness;
            float cy = d.CenterY;
            float theta = d.EdgeAngle;
            int steps = Mathf.Clamp(Mathf.RoundToInt(theta * 16f / (Mathf.PI * 0.5f)) + 6, 8, 28);

            var po = new List<Vector2>(steps + 1);
            var no = new List<Vector2>(steps + 1);
            var pi = new List<Vector2>(steps + 1);
            var ni = new List<Vector2>(steps + 1);
            for (int i = 0; i <= steps; i++)
            {
                float t = theta * i / steps;
                float s = Mathf.Sin(t);
                float cs = Mathf.Cos(t);
                po.Add(new Vector2(rs * s, cy + (rs * cs)));
                no.Add(new Vector2(s, cs));
                pi.Add(new Vector2(ri * s, cy + (ri * cs)));
                ni.Add(new Vector2(-s, -cs));
            }

            b.Surface(nodes, po, no, SubGlass);
            b.Surface(nodes, pi, ni, SubGlass);

            // Торец стекла: от внутренней кромки к наружной (нормаль — наружу и вниз).
            Vector2 outerEdge = po[steps];
            Vector2 innerEdge = pi[steps];
            b.Lathe(nodes, innerEdge.x, innerEdge.y, outerEdge.x, outerEdge.y, SubGlass);

            // Прокладка по кромке: узкая резиновая лента на стекле у самого обода.
            float strip = Mathf.Min(0.022f, d.Glass * 0.2f);
            float rIn = d.Glass - strip;
            float yIn = cy + Mathf.Sqrt(Mathf.Max(0f, (rs * rs) - (rIn * rIn))) + 0.003f;
            b.Lathe(nodes, d.Glass, d.EdgeY + 0.003f, rIn, yIn, SubGasket);
        }

        /// <summary>
        /// Армирование наружной поверхности стекла: ступица на оси, немного крупных меридианов
        /// от ступицы до кромки, одно-три кольца-параллели и толстый кромочный ободок,
        /// венчающий конусный обод. Меридианы доходят до ободка и уходят в него.
        /// </summary>
        private static void BuildArmor(Builder b, float[] nodes, PortholeDims d, int segments)
        {
            float rs = d.SphereRadius;
            float cy = d.CenterY;
            float rib = d.RibRadius;
            float rt = rs + (rib * 0.55f);        // трубка утоплена в стекло наполовину
            float theta = d.EdgeAngle;
            const int sides = 8;

            // Ступица: закрытая шайба с фасками сверху и снизу. Донце обязательно: без него
            // цилиндр ступицы односторонний, и из кабины сквозь прозрачное стекло на месте
            // схождения прутьев видна дыра в небо. Донце смотрит вниз (нормаль — в кабину)
            // и закрывает её круглым кругляшом, в который уходят все меридианы.
            float hub = d.HubRadius;
            float hubBottom = cy + Mathf.Sqrt(Mathf.Max(0f, (rs * rs) - (hub * hub))) - 0.004f;
            float hubChamfer = 0.008f;
            b.Lathe(nodes, 0f, hubBottom, hub - hubChamfer, hubBottom, SubArmor);
            b.Lathe(nodes, hub - hubChamfer, hubBottom, hub, hubBottom + hubChamfer, SubArmor);
            b.Lathe(nodes, hub, hubBottom + hubChamfer, hub, d.HubTop - hubChamfer, SubArmor);
            b.Lathe(nodes, hub, d.HubTop - hubChamfer, hub - hubChamfer, d.HubTop, SubArmor);
            b.Lathe(nodes, hub - hubChamfer, d.HubTop, 0f, d.HubTop, SubArmor);

            // Меридианы: чётное число, шаг по кромке ≈ 0,30 м, кратно четырём. Каждый пруток идёт
            // по куполу до кромки стекла и продолжается ещё на один свой радиус дальше — внутрь
            // кромочного ободка и конуса, поэтому его открытый торец спрятан в металле, а не
            // висит в воздухе над плитой.
            int meridians = MeridianCount(d.Glass);
            float thetaStart = Mathf.Asin(Mathf.Clamp01((hub * 0.85f) / rt));
            float thetaEnd = Mathf.Min(theta + (rib / rt), Mathf.PI * 0.5f);
            int pathSteps = Mathf.Clamp(Mathf.RoundToInt((thetaEnd - thetaStart) * 26f / (Mathf.PI * 0.5f)) + 4, 6, 40);
            var path = new List<Vector3>(pathSteps + 1);
            var up = new List<Vector3>(pathSteps + 1);
            for (int m = 0; m < meridians; m++)
            {
                float phi = Tau * m / meridians;
                float cp = Mathf.Cos(phi);
                float sp = Mathf.Sin(phi);
                path.Clear();
                up.Clear();
                for (int i = 0; i <= pathSteps; i++)
                {
                    float t = Mathf.Lerp(thetaStart, thetaEnd, (float)i / pathSteps);
                    float s = Mathf.Sin(t);
                    float cs = Mathf.Cos(t);
                    path.Add(new Vector3(rt * s * cp, cy + (rt * cs), rt * s * sp));
                    up.Add(new Vector3(s * cp, cs, s * sp));
                }

                b.Tube(path, up, false, rib, sides, SubArmor);
            }

            // Кольца-параллели: внутренние (тонкие), на равных долях угла купола.
            int rings = RingCount(d.Glass);
            int ringSamples = Mathf.Clamp(segments, 48, 120);
            for (int k = 1; k <= rings; k++)
            {
                float t = theta * k / (rings + 1f);
                if (rt * Mathf.Sin(t) < hub * 1.5f)
                {
                    continue;
                }

                BuildRing(b, rt, cy, t, rib, ringSamples, sides);
            }

            // Кромочный ободок толще прутка и венчает наклонный конусный обод вплотную к проёму:
            // его низ утоплен в склон конуса и стекло, поэтому кольцо не парит над плитой,
            // а меридианы входят прямо в него.
            BuildTorus(b, d.CollarRadius, d.CollarY, d.CollarRib, ringSamples, sides);
        }

        private static void BuildRing(Builder b, float sphereRadius, float centerY, float theta,
            float tubeRadius, int samples, int sides)
        {
            float s = Mathf.Sin(theta);
            float cs = Mathf.Cos(theta);
            var path = new List<Vector3>(samples);
            var up = new List<Vector3>(samples);
            for (int i = 0; i < samples; i++)
            {
                float phi = Tau * i / samples;
                float cp = Mathf.Cos(phi);
                float sp = Mathf.Sin(phi);
                path.Add(new Vector3(sphereRadius * s * cp, centerY + (sphereRadius * cs), sphereRadius * s * sp));
                up.Add(new Vector3(s * cp, cs, s * sp));
            }

            b.Tube(path, up, true, tubeRadius, sides, SubArmor);
        }

        /// <summary>Горизонтальное кольцо-тор (кромочный ободок) на высоте centerY.</summary>
        private static void BuildTorus(Builder b, float radius, float centerY, float tubeRadius,
            int samples, int sides)
        {
            var path = new List<Vector3>(samples);
            var up = new List<Vector3>(samples);
            for (int i = 0; i < samples; i++)
            {
                float phi = Tau * i / samples;
                float cp = Mathf.Cos(phi);
                float sp = Mathf.Sin(phi);
                path.Add(new Vector3(radius * cp, centerY, radius * sp));
                up.Add(Vector3.up);
            }

            b.Tube(path, up, true, tubeRadius, sides, SubArmor);
        }

        // ─── Коллайдер, масса ────────────────────────────────────────────────

        /// <summary>Предел числа выпуклых тел купола (секторы × пояса).</summary>
        private const int MaxDomePieces = 96;

        /// <summary>
        /// Число секторов по окружности: хорда плиты не грубее ~1 см у типового кольца,
        /// кратно четырём — вершины попадают на оси и X/Z-границы детали точные.
        /// </summary>
        private static int ColliderSectors(PortholeDims d)
        {
            float tol = Mathf.Clamp(0.014f * Mathf.Sqrt(Mathf.Max(0.04f, d.Outer)), 0.010f, 0.030f);
            float cosine = Mathf.Clamp(1f - (tol / Mathf.Max(0.05f, d.Outer)), 0.9f, 0.999999f);
            int sectors = Mathf.CeilToInt(Mathf.PI / Mathf.Acos(cosine));
            sectors = (sectors + 3) & ~3;
            return Mathf.Clamp(sectors, 12, 40);
        }

        /// <summary>
        /// Число поясов купола от вершины к кромке: стрела хорды меридиана ~1 см
        /// (у больших окон ограничено общим пределом числа тел).
        /// </summary>
        private static int ColliderBands(PortholeDims d, int sectors)
        {
            float ri = Mathf.Max(0.02f, d.SphereRadius - d.GlassThickness);
            int bands = Mathf.CeilToInt(d.EdgeAngle * Mathf.Sqrt(ri / 0.08f));
            bands = Mathf.Max(2, bands);
            return Mathf.Min(bands, Mathf.Max(2, MaxDomePieces / Mathf.Max(1, sectors)));
        }

        /// <summary>
        /// Разбить коллайдер иллюминатора на выпуклые тела по реальной геометрии:
        /// кольцо плиты с наклонным конусным ободом (секторы по окружности; внутренний
        /// радиус — радиус стекла, поэтому откос проёма открыт из кабины), оболочка
        /// купола стекла с каркасом (секторы × пояса; внутренняя поверхность — вписанная
        /// сфера радиуса стекла, так что полость купола свободна со стороны кабины и
        /// замкнута снаружи) и ступица на вершине. Число тел и их размеры берутся из
        /// <see cref="Measure"/>: радиус стекла, угол конуса и высота следуют за
        /// настройками игрока.
        ///
        /// Только выпуклые тела: Physics.ComputePenetration (ходьба и столкновения EVA)
        /// игнорирует невыпуклые MeshCollider. Щелей между соседними телами нет — они
        /// делят общие грани: соседние секторы радиальную плоскость, пояса — квад
        /// меридиана. Меши в targets переиспользуются (лишние не удаляются — это делает
        /// владелец). Возвращает число заполненных тел.
        /// </summary>
        public static int FillColliders(PortholeShape shape, List<Mesh> targets)
        {
            PortholeDims d = Measure(shape);
            int sectors = ColliderSectors(d);
            int bands = ColliderBands(d, sectors);
            int total = (sectors * (bands + 1)) + 1;       // кольцо + купол + ступица
            while (targets.Count < total)
            {
                targets.Add(new Mesh { name = "PortholeHull", hideFlags = RuntimeAssetFlags.Generated });
            }

            int piece = 0;
            var points = new List<Vector3>(16);

            // ── Кольцо плиты с конусным ободом: выпуклая призма-сектор по профилю (r, y) ──
            // Профиль выпуклый: низ от проёма до края плиты, борт, верх плиты и единый
            // наклон к кромке стекла (внешняя фаска плиты 10 мм и юбка 4 мм спрямлены —
            // расхождение с визуалом ≤ 4 мм), затем стальная губа и откос проёма вниз.
            float g = d.Glass;
            float rimR = g + BezelLip;
            float flangeTop = d.Top + d.FlangeRise;
            Vector2[] profile =
            {
                new Vector2(g, 0f),
                new Vector2(d.Outer, 0f),
                new Vector2(d.Outer, d.Top),
                new Vector2(rimR, flangeTop),
                new Vector2(g, d.EdgeY),
            };
            for (int i = 0; i < sectors; i++)
            {
                float phi0 = Tau * i / sectors;
                float phi1 = Tau * (i + 1) / sectors;
                float c0 = Mathf.Cos(phi0);
                float s0 = Mathf.Sin(phi0);
                float c1 = Mathf.Cos(phi1);
                float s1 = Mathf.Sin(phi1);
                points.Clear();
                for (int k = 0; k < profile.Length; k++)
                {
                    Vector2 p = profile[k];
                    points.Add(new Vector3(p.x * c0, p.y, p.x * s0));
                }

                for (int k = 0; k < profile.Length; k++)
                {
                    Vector2 p = profile[k];
                    points.Add(new Vector3(p.x * c1, p.y, p.x * s1));
                }

                FillHull(targets[piece++], points);
            }

            // ── Купол: выпуклые секторы-пояса между внутренней сферой стекла (ri) и
            // наружной оболочкой чуть выше каркаса (ro) ──
            float rs = d.SphereRadius;
            float ri = Mathf.Max(0.02f, rs - d.GlassThickness);
            float ro = rs + Mathf.Max(0.01f, d.RibRadius * 1.55f);
            float cy = d.CenterY;
            float theta = d.EdgeAngle;
            for (int k = 0; k < bands; k++)
            {
                float thetaA = theta * k / bands;
                float thetaB = theta * (k + 1) / bands;
                float sa = Mathf.Sin(thetaA);
                float ca = Mathf.Cos(thetaA);
                float sb = Mathf.Sin(thetaB);
                float cb = Mathf.Cos(thetaB);
                for (int i = 0; i < sectors; i++)
                {
                    float phi0 = Tau * i / sectors;
                    float phi1 = Tau * (i + 1) / sectors;
                    float c0 = Mathf.Cos(phi0);
                    float s0 = Mathf.Sin(phi0);
                    float c1 = Mathf.Cos(phi1);
                    float s1 = Mathf.Sin(phi1);
                    points.Clear();
                    for (int r = 0; r < 2; r++)
                    {
                        float radius = r == 0 ? ri : ro;
                        if (k == 0)
                        {
                            points.Add(new Vector3(0f, cy + radius, 0f));
                        }
                        else
                        {
                            float ra = radius * sa;
                            float ya = cy + (radius * ca);
                            points.Add(new Vector3(ra * c0, ya, ra * s0));
                            points.Add(new Vector3(ra * c1, ya, ra * s1));
                        }

                        float rb = radius * sb;
                        float yb = cy + (radius * cb);
                        points.Add(new Vector3(rb * c0, yb, rb * s0));
                        points.Add(new Vector3(rb * c1, yb, rb * s1));
                    }

                    FillHull(targets[piece++], points);
                }
            }

            // ── Ступица на вершине купола: двенадцатигранная призма до полной высоты детали ──
            float hub = d.HubRadius;
            float hubBase = cy + Mathf.Sqrt(Mathf.Max(0f, (rs * rs) - (hub * hub)));
            const int hubSides = 12;
            points.Clear();
            for (int pass = 0; pass < 2; pass++)
            {
                float y = pass == 0 ? hubBase : d.Height;
                for (int i = 0; i < hubSides; i++)
                {
                    float a = Tau * i / hubSides;
                    points.Add(new Vector3(hub * Mathf.Cos(a), y, hub * Mathf.Sin(a)));
                }
            }

            FillHull(targets[piece++], points);
            return piece;
        }

        /// <summary>
        /// Заполнить целевой меш набором вершин выпуклого тела. PhysX строит выпуклую
        /// оболочку по облаку вершин; треугольники — веер от нулевой вершины (как в
        /// OrionCollisionBuilder), связность для оболочки не важна.
        /// </summary>
        private static void FillHull(Mesh target, List<Vector3> points)
        {
            target.Clear();
            target.name = "PortholeHull";
            target.SetVertices(points);
            int n = points.Count;
            var triangles = new int[Mathf.Max(0, n - 2) * 3];
            for (int i = 1; i + 1 < n; i++)
            {
                int t = (i - 1) * 3;
                triangles[t] = 0;
                triangles[t + 1] = i;
                triangles[t + 2] = i + 1;
            }

            target.SetTriangles(triangles, 0, false);
            target.RecalculateBounds();
        }

        /// <summary>
        /// Оценка массы, кг: алюминиевый настил с проёмом (сотовый эквивалент ≈ 15 % плиты),
        /// конусный стальной обод, резиновая прокладка, ламинированное стекло и стальной каркас.
        /// </summary>
        public static double EstimateMassKg(PortholeShape shape)
        {
            const double AluminumDensity = 2700d;
            const double SteelDensity = 7850d;
            const double RubberDensity = 1100d;
            const double GlassDensity = 2500d;
            PortholeDims d = Measure(shape);
            HullCapDims c = d.Cap;

            double plateArea = Mathf.PI * ((d.Outer * d.Outer) - (d.Glass * d.Glass));
            double plate = plateArea * (d.Top - c.GasketHeight) * 0.15d * AluminumDensity;
            double gasketArea = Mathf.PI * ((c.GasketRadius * c.GasketRadius) - (c.SpigotOuter * c.SpigotOuter));
            double gasket = gasketArea * c.GasketHeight * RubberDensity;

            // Стальной конусный обод — оболочка 12 мм по наклонному склону плюс юбка у основания.
            double bezelSpan = Mathf.Max(0.01f, d.FlangeOuter - (d.Glass + BezelLip));
            double bezelRise = Mathf.Max(0.01f, d.FlangeRise - d.FlangeSkirt);
            double bezelSlant = System.Math.Sqrt((bezelSpan * bezelSpan) + (bezelRise * bezelRise));
            double bezel = System.Math.PI * (d.FlangeOuter + d.Glass) * bezelSlant * 0.012d * SteelDensity;
            double skirtArea = System.Math.PI * ((d.FlangeOuter * d.FlangeOuter) - (d.Glass * d.Glass));
            double skirt = skirtArea * d.FlangeSkirt * SteelDensity * 0.7d;
            double flange = bezel + skirt;

            // Сферический сегмент: площадь = 2π·R·h; h — стрела.
            double capArea = 2d * Mathf.PI * d.SphereRadius * d.Rise;
            double glass = capArea * d.GlassThickness * GlassDensity;

            // Каркас: меридианы, кольца и кромочный ободок, сечение — круг радиуса RibRadius
            // (у ободка — CollarRib).
            double section = Mathf.PI * d.RibRadius * d.RibRadius;
            double meridianLength = d.SphereRadius * (d.EdgeAngle - 0.2f);
            int meridians = MeridianCount(d.Glass);
            int rings = RingCount(d.Glass);
            double ringLength = rings * Tau * d.Glass * 0.6d;
            double armor = ((meridians * meridianLength) + ringLength) * section * SteelDensity;
            double collar = Tau * d.CollarRadius * Mathf.PI * d.CollarRib * d.CollarRib * SteelDensity;
            return plate + gasket + flange + glass + armor + collar;
        }

        private static float[] Nodes(int segments)
        {
            var nodes = new float[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                nodes[i] = Tau * i / segments;
            }

            return nodes;
        }

        // ═════════════════════════════════════════════════════════════════
        // Построитель
        // ═════════════════════════════════════════════════════════════════

        private sealed class Builder
        {
            public readonly List<Vector3> Positions = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int>[] Triangles;

            private readonly float tile;

            public Builder(float metersPerTile)
            {
                tile = metersPerTile;
                Triangles = new List<int>[SubmeshCount];
                for (int i = 0; i < Triangles.Length; i++)
                {
                    Triangles[i] = new List<int>();
                }
            }

            private int Add(Vector3 position, Vector3 normal, Vector2 uv)
            {
                Positions.Add(position);
                Normals.Add(normal);
                Uvs.Add(uv);
                return Positions.Count - 1;
            }

            /// <summary>Треугольник, развёрнутый лицом туда, куда смотрят нормали.</summary>
            private void Tri(int a, int b, int c, int sub)
            {
                Vector3 pa = Positions[a];
                Vector3 face = Vector3.Cross(Positions[b] - pa, Positions[c] - pa);
                if (face.sqrMagnitude < 1e-14f)
                {
                    return;
                }

                Vector3 n = Normals[a] + Normals[b] + Normals[c];
                if (Vector3.Dot(face, n) < 0f)
                {
                    int t = b;
                    b = c;
                    c = t;
                }

                List<int> list = Triangles[sub];
                list.Add(a);
                list.Add(b);
                list.Add(c);
            }

            private void Quad(int a, int b, int c, int d, int sub)
            {
                Tri(a, b, c, sub);
                Tri(a, c, d, sub);
            }

            /// <summary>
            /// Один сегмент профиля, повёрнутый вокруг оси. Грани жёсткие: у каждого
            /// сегмента свои вершины, поэтому фаски читаются как фаски.
            /// Наружная сторона — справа от направления обхода: (dy, −dr).
            /// </summary>
            public void Lathe(float[] nodes, float r0, float y0, float r1, float y1, int sub)
            {
                float dr = r1 - r0;
                float dy = y1 - y0;
                float len = Mathf.Sqrt((dr * dr) + (dy * dy));
                if (len < 1e-6f)
                {
                    return;
                }

                float nr = dy / len;
                float ny = -dr / len;
                bool flat = Mathf.Abs(dy) < 1e-6f;
                int n = nodes.Length;
                var i0 = new int[n];
                var i1 = new int[n];
                for (int i = 0; i < n; i++)
                {
                    float ca = Mathf.Cos(nodes[i]);
                    float sa = Mathf.Sin(nodes[i]);
                    var normal = new Vector3(ca * nr, ny, sa * nr);
                    Vector2 uv0;
                    Vector2 uv1;
                    if (flat)
                    {
                        uv0 = new Vector2(ca * r0 / tile, sa * r0 / tile);
                        uv1 = new Vector2(ca * r1 / tile, sa * r1 / tile);
                    }
                    else
                    {
                        uv0 = new Vector2(nodes[i] * r0 / tile, y0 / tile);
                        uv1 = new Vector2(nodes[i] * r1 / tile, y1 / tile);
                    }

                    i0[i] = Add(new Vector3(ca * r0, y0, sa * r0), normal, uv0);
                    i1[i] = Add(new Vector3(ca * r1, y1, sa * r1), normal, uv1);
                }

                for (int i = 0; i < n - 1; i++)
                {
                    Quad(i0[i], i0[i + 1], i1[i + 1], i1[i], sub);
                }
            }

            /// <summary>
            /// Гладкая поверхность вращения по ломаной (r, y) с заданными нормалями (r, y):
            /// общие вершины и плавное затенение — для купола стекла.
            /// </summary>
            public void Surface(float[] nodes, IList<Vector2> points, IList<Vector2> normals, int sub)
            {
                int n = nodes.Length;
                int m = points.Count;
                var grid = new int[m][];
                for (int j = 0; j < m; j++)
                {
                    grid[j] = new int[n];
                    for (int i = 0; i < n; i++)
                    {
                        float ca = Mathf.Cos(nodes[i]);
                        float sa = Mathf.Sin(nodes[i]);
                        Vector2 p = points[j];
                        Vector2 nn = normals[j];
                        grid[j][i] = Add(
                            new Vector3(ca * p.x, p.y, sa * p.x),
                            new Vector3(ca * nn.x, nn.y, sa * nn.x),
                            new Vector2(ca * p.x / tile, sa * p.x / tile));
                    }
                }

                for (int j = 0; j < m - 1; j++)
                {
                    for (int i = 0; i < n - 1; i++)
                    {
                        Quad(grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i], sub);
                    }
                }
            }

            /// <summary>
            /// Пруток круглого сечения вдоль ломаной. up — «верх» в каждой точке (нормаль
            /// сферы), по нему строится кадр сечения. closed — замкнутое кольцо.
            /// </summary>
            public void Tube(IList<Vector3> path, IList<Vector3> up, bool closed, float radius, int sides, int sub)
            {
                int n = path.Count;
                if (n < 2)
                {
                    return;
                }

                var ring = new int[n][];
                for (int i = 0; i < n; i++)
                {
                    Vector3 tangent;
                    if (closed)
                    {
                        tangent = path[(i + 1) % n] - path[(i - 1 + n) % n];
                    }
                    else if (i == 0)
                    {
                        tangent = path[1] - path[0];
                    }
                    else if (i == n - 1)
                    {
                        tangent = path[n - 1] - path[n - 2];
                    }
                    else
                    {
                        tangent = path[i + 1] - path[i - 1];
                    }

                    tangent.Normalize();
                    Vector3 side = Vector3.Cross(tangent, up[i]).normalized;
                    Vector3 normalDir = Vector3.Cross(side, tangent).normalized;

                    ring[i] = new int[sides];
                    for (int k = 0; k < sides; k++)
                    {
                        float a = Tau * k / sides;
                        Vector3 dir = (normalDir * Mathf.Cos(a)) + (side * Mathf.Sin(a));
                        ring[i][k] = Add(path[i] + (dir * radius), dir,
                            new Vector2(i * radius / tile, k * radius / tile));
                    }
                }

                int last = closed ? n : n - 1;
                for (int i = 0; i < last; i++)
                {
                    int next = (i + 1) % n;
                    for (int k = 0; k < sides; k++)
                    {
                        int k2 = (k + 1) % sides;
                        Quad(ring[i][k], ring[i][k2], ring[next][k2], ring[next][k], sub);
                    }
                }
            }

            /// <summary>Правильная призма (болт, шайба): плоские грани, опционально крышка сверху.</summary>
            public void Prism(int sides, float cx, float cz, float y0, float y1, float radius,
                float rotation, bool capTop, int sub)
            {
                int center = capTop
                    ? Add(new Vector3(cx, y1, cz), Vector3.up, new Vector2(cx / tile, cz / tile))
                    : -1;
                for (int k = 0; k < sides; k++)
                {
                    float a0 = rotation + (Tau * k / sides);
                    float a1 = rotation + (Tau * (k + 1) / sides);
                    float mid = (a0 + a1) * 0.5f;
                    var normal = new Vector3(Mathf.Cos(mid), 0f, Mathf.Sin(mid));
                    var p0 = new Vector3(cx + (Mathf.Cos(a0) * radius), 0f, cz + (Mathf.Sin(a0) * radius));
                    var p1 = new Vector3(cx + (Mathf.Cos(a1) * radius), 0f, cz + (Mathf.Sin(a1) * radius));

                    int v00 = Add(new Vector3(p0.x, y0, p0.z), normal, new Vector2(k * radius / tile, y0 / tile));
                    int v10 = Add(new Vector3(p1.x, y0, p1.z), normal, new Vector2((k + 1) * radius / tile, y0 / tile));
                    int v11 = Add(new Vector3(p1.x, y1, p1.z), normal, new Vector2((k + 1) * radius / tile, y1 / tile));
                    int v01 = Add(new Vector3(p0.x, y1, p0.z), normal, new Vector2(k * radius / tile, y1 / tile));
                    Quad(v00, v10, v11, v01, sub);

                    if (capTop)
                    {
                        int t0 = Add(new Vector3(p0.x, y1, p0.z), Vector3.up, new Vector2(p0.x / tile, p0.z / tile));
                        int t1 = Add(new Vector3(p1.x, y1, p1.z), Vector3.up, new Vector2(p1.x / tile, p1.z / tile));
                        Tri(center, t0, t1, sub);
                    }
                }
            }

            /// <summary>
            /// Правильная призма вдоль наклонной оси (болт/шайба на склоне конуса): origin — точка
            /// на поверхности, axis — единичная ось призмы (нормаль склона), u — боковое
            /// направление, перпендикулярное оси; y0..y1 — длина вдоль оси от origin.
            /// </summary>
            public void PrismAlong(int sides, Vector3 origin, Vector3 axis, Vector3 u,
                float y0, float y1, float radius, float rotation, bool capTop, int sub)
            {
                axis.Normalize();
                u = (u - (axis * Vector3.Dot(u, axis))).normalized;
                Vector3 v = Vector3.Cross(axis, u).normalized;
                int center = capTop
                    ? Add(origin + (axis * y1), axis, new Vector2(0f, y1 / tile))
                    : -1;
                for (int k = 0; k < sides; k++)
                {
                    float a0 = rotation + (Tau * k / sides);
                    float a1 = rotation + (Tau * (k + 1) / sides);
                    float mid = (a0 + a1) * 0.5f;
                    Vector3 normal = ((v * Mathf.Cos(mid)) + (u * Mathf.Sin(mid))).normalized;
                    Vector3 d0 = (v * Mathf.Cos(a0)) + (u * Mathf.Sin(a0));
                    Vector3 d1 = (v * Mathf.Cos(a1)) + (u * Mathf.Sin(a1));
                    Vector3 p0 = origin + (d0 * radius);
                    Vector3 p1 = origin + (d1 * radius);

                    int i00 = Add(p0 + (axis * y0), normal, new Vector2(k * radius / tile, y0 / tile));
                    int i10 = Add(p1 + (axis * y0), normal, new Vector2((k + 1) * radius / tile, y0 / tile));
                    int i11 = Add(p1 + (axis * y1), normal, new Vector2((k + 1) * radius / tile, y1 / tile));
                    int i01 = Add(p0 + (axis * y1), normal, new Vector2(k * radius / tile, y1 / tile));
                    Quad(i00, i10, i11, i01, sub);

                    if (capTop)
                    {
                        int t0 = Add(p0 + (axis * y1), axis, new Vector2(k * radius / tile, 0f));
                        int t1 = Add(p1 + (axis * y1), axis, new Vector2((k + 1) * radius / tile, 0f));
                        Tri(center, t0, t1, sub);
                    }
                }
            }

            /// <summary>
            /// Радиальное ребро жёсткости, висящее под потолком (верх в y = 0).
            /// Верхняя грань прижата к потолку и не строится.
            /// </summary>
            public void RadialBox(float angle, float r0, float r1, float halfWidth, float yBottom, int sub)
            {
                var u = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var w = new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                Vector3 a = (u * r0) - (w * halfWidth);
                Vector3 b = (u * r1) - (w * halfWidth);
                Vector3 c = (u * r1) + (w * halfWidth);
                Vector3 d = (u * r0) + (w * halfWidth);

                Vector3 down = Vector3.down;
                Face(Lift(a, yBottom), Lift(b, yBottom), Lift(c, yBottom), Lift(d, yBottom), down, sub);
                Face(Lift(a, yBottom), Lift(b, yBottom), Lift(b, 0f), Lift(a, 0f), -w, sub);
                Face(Lift(d, yBottom), Lift(c, yBottom), Lift(c, 0f), Lift(d, 0f), w, sub);
                Face(Lift(b, yBottom), Lift(c, yBottom), Lift(c, 0f), Lift(b, 0f), u, sub);
                Face(Lift(a, yBottom), Lift(d, yBottom), Lift(d, 0f), Lift(a, 0f), -u, sub);
            }

            private static Vector3 Lift(Vector3 p, float y)
            {
                return new Vector3(p.x, y, p.z);
            }

            private void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, int sub)
            {
                int ia = Add(a, normal, Planar(a, normal));
                int ib = Add(b, normal, Planar(b, normal));
                int ic = Add(c, normal, Planar(c, normal));
                int id = Add(d, normal, Planar(d, normal));
                Quad(ia, ib, ic, id, sub);
            }

            /// <summary>Коробочная развёртка по доминирующей оси нормали.</summary>
            private Vector2 Planar(Vector3 p, Vector3 n)
            {
                float ax = Mathf.Abs(n.x);
                float ay = Mathf.Abs(n.y);
                float az = Mathf.Abs(n.z);
                if (ay >= ax && ay >= az)
                {
                    return new Vector2(p.x / tile, p.z / tile);
                }

                return ax >= az
                    ? new Vector2(p.z / tile, p.y / tile)
                    : new Vector2(p.x / tile, p.y / tile);
            }
        }
    }
}
