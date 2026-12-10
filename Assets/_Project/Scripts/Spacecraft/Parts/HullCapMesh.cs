using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Исходные данные для генератора крышки. Это только радиус кольца-хозяина и
    /// пара его размеров: всё остальное (толщина плиты, болты, рёбра, люк) крышка
    /// выводит из радиуса сама, поэтому один и тот же код закрывает и кольцо
    /// Ø 0,6 м, и кольцо Ø 10 м.
    /// </summary>
    public struct HullCapShape
    {
        /// <summary>Радиус наружной обшивки кольца, м (ProceduralHullRing.Radius).</summary>
        public float Radius;

        /// <summary>Выступ фланца кольца за обшивку, м (ProceduralHullRing.FlangeOverhang).</summary>
        public float Overhang;

        /// <summary>Радиус канала кольца по губе фланца, м (ProceduralHullRing.InnerRadius).</summary>
        public float BoreRadius;

        /// <summary>Сегментов по окружности (24–256).</summary>
        public int Segments;

        /// <summary>Болтов по окружности крепления; у кольца столько же (0–64).</summary>
        public int BoltCount;

        public float MetersPerTile;
    }

    /// <summary>
    /// Размеры крышки, выведенные из радиуса кольца. Считаются в одном месте
    /// (<see cref="HullCapMesh.Measure"/>), чтобы меш, коллайдер и оценка массы
    /// никогда не разошлись.
    /// </summary>
    public sealed class HullCapDims
    {
        /// <summary>Радиус обшивки кольца, м.</summary>
        public float Radius;

        /// <summary>Наружный радиус плиты: вровень с фланцем кольца, м.</summary>
        public float Outer;

        /// <summary>Полная высота крышки от торца кольца (прокладка + плита), м.</summary>
        public float Thickness;

        /// <summary>Резиновая прокладка между фланцем и плитой, м. Выше головок болтов кольца.</summary>
        public float GasketHeight;

        /// <summary>Внешний радиус прокладки (чуть меньше плиты — тёмная полоска шва), м.</summary>
        public float GasketRadius;

        public float TopChamfer;
        public float BottomChamfer;

        /// <summary>Центрирующий поясок, входящий в канал кольца: внешний / внутренний радиус, глубина.</summary>
        public float SpigotOuter;
        public float SpigotInner;
        public float SpigotDepth;

        /// <summary>Болт: радиус описанной окружности головки, высота, радиус круга крепления.</summary>
        public float BoltRadius;
        public float BoltHeight;
        public float BoltCircle;

        /// <summary>Утопленное поле плиты: радиус, глубина ступени.</summary>
        public float FieldRadius;
        public float Step;

        /// <summary>Круглая смотровая крышка в центре: радиус, высота, фаска.</summary>
        public float HatchRadius;
        public float HatchHeight;
        public float HatchChamfer;

        /// <summary>Центральная ручка-бобышка люка.</summary>
        public float BossRadius;
        public float BossHeight;

        /// <summary>Чёрный резиновый кант вокруг люка: ширина и глубина канавки.</summary>
        public float SealWidth;
        public float SealDepth;

        /// <summary>Рельефный пояс жёсткости на поле (BeadWidth = 0 — пояса нет): радиус, полуширина, высота.</summary>
        public float BeadRadius;
        public float BeadWidth;
        public float BeadHeight;
    }

    /// <summary>
    /// Процедурная геометрия плоской крышки-заглушки кольца корпуса. Ось — локальный Y,
    /// низ крышки (низ прокладки) в y = 0 и ложится на верхний торец кольца.
    ///
    /// Профиль тела вращения обходится по часовой стрелке в плоскости (r, y):
    /// от оси вниз, по подошве наружу, вверх по бортику, внутрь по лицу — поэтому
    /// наружная нормаль сегмента всегда (dy, −dr) и ни одна грань не зависит от
    /// ручного порядка индексов.
    ///
    /// Сверху: фаска по краю, поясок под болты, утопленное поле с рельефным поясом, круглый люк в чёрном резиновом канте с
    /// ручкой. Снизу (потолок кабины): лайнер, поясок-центратор, ступица, кольцевая
    /// балка и радиальные рёбра жёсткости.
    ///
    /// 4 подмеша (HullCapMesh.Sub*): 0 плита, 1 потолок, 2 сталь, 3 прокладка.
    /// </summary>
    public static class HullCapMesh
    {
        public const int SubPlate = 0;
        public const int SubCeiling = 1;
        public const int SubSteel = 2;
        public const int SubGasket = 3;
        public const int SubmeshCount = 4;

        private const float Tau = Mathf.PI * 2f;

        /// <summary>Размеры крышки для данного кольца. Всё следует за радиусом.</summary>
        public static HullCapDims Measure(HullCapShape shape)
        {
            float radius = Mathf.Max(0.20f, shape.Radius);
            float overhang = Mathf.Clamp(shape.Overhang, 0f, radius * 0.03f);
            var d = new HullCapDims();

            d.Radius = radius;
            d.Outer = radius + overhang;

            // Болты те же, что у кольца: тот же круг, тот же радиус головки.
            d.BoltRadius = Mathf.Clamp(radius * 0.0033f, 0.003f, 0.02f);
            d.BoltHeight = d.BoltRadius * 0.95f;
            d.BoltCircle = radius - Mathf.Clamp(radius * 0.0088f, 0.008f, 0.05f);

            // Прокладка толще головок болтов кольца: они утоплены в неё и не торчат.
            d.GasketHeight = d.BoltHeight + 0.0015f;
            d.Thickness = Mathf.Clamp(0.022f + (radius * 0.012f), 0.030f, 0.080f);
            float plate = d.Thickness - d.GasketHeight;
            d.TopChamfer = Mathf.Min(0.010f, plate * 0.35f);
            d.BottomChamfer = Mathf.Min(0.003f, plate * 0.20f);
            d.GasketRadius = d.Outer - Mathf.Clamp(radius * 0.003f, 0.003f, 0.010f);

            // Поясок-центратор входит в канал с зазором 4 мм.
            float bore = Mathf.Clamp(shape.BoreRadius, 0.05f, radius - 0.02f);
            d.SpigotOuter = Mathf.Max(0.04f, bore - 0.004f);
            d.SpigotInner = Mathf.Max(0.02f, d.SpigotOuter - Mathf.Clamp(radius * 0.008f, 0.010f, 0.020f));
            d.SpigotDepth = 0.016f;

            // Лицо: поясок под болты, ступенька, утопленное поле, люк.
            d.Step = Mathf.Clamp(d.Thickness * 0.10f, 0.003f, 0.006f);
            d.FieldRadius = Mathf.Min(
                d.BoltCircle - (d.BoltRadius * 3.2f) - 0.010f,
                d.Outer - d.TopChamfer - 0.020f);
            d.FieldRadius = Mathf.Max(d.FieldRadius, 0.06f);

            float hatch = Mathf.Clamp(radius * 0.24f, 0.09f, 0.55f);
            d.HatchRadius = Mathf.Max(0.04f, Mathf.Min(hatch, (d.FieldRadius - d.Step) * 0.62f));
            d.HatchHeight = Mathf.Clamp(radius * 0.008f, 0.006f, 0.014f);
            d.HatchChamfer = d.HatchHeight * 0.5f;
            d.BossRadius = Mathf.Clamp(d.HatchRadius * 0.20f, 0.012f, 0.06f);
            d.BossHeight = Mathf.Clamp(d.HatchRadius * 0.08f, 0.005f, 0.014f);

            d.SealWidth = Mathf.Clamp(radius * 0.008f, 0.008f, 0.020f);
            d.SealDepth = Mathf.Clamp(d.HatchHeight * 0.5f, 0.003f, 0.006f);

            // Пояс жёсткости между люком и краем поля — только там, где ему есть место.
            float fieldFloorRadius = d.FieldRadius - d.Step;
            float room = fieldFloorRadius - (d.HatchRadius + d.SealWidth);
            float beadWidth = Mathf.Clamp(radius * 0.010f, 0.008f, 0.035f);
            if (radius >= 0.60f && room > beadWidth * 8f)
            {
                d.BeadWidth = beadWidth;
                d.BeadHeight = Mathf.Min(0.004f, beadWidth * 0.5f);
                d.BeadRadius = Mathf.Lerp(d.HatchRadius + d.SealWidth, fieldFloorRadius, 0.58f);
            }

            return d;
        }

        /// <summary>Заполнить существующий меш (меш переиспользуется, не пересоздаётся).</summary>
        public static void Fill(Mesh target, HullCapShape shape)
        {
            HullCapDims d = Measure(shape);
            int segments = Mathf.Clamp(shape.Segments, 24, 256);
            int boltCount = Mathf.Clamp(shape.BoltCount, 0, 64);
            float tile = Mathf.Max(0.05f, shape.MetersPerTile);

            var b = new Builder(tile);
            float[] nodes = Nodes(segments);

            float g = d.GasketHeight;
            float top = d.Thickness;
            float field = top - d.Step;
            float hatchTop = field + d.HatchHeight;
            float bossTop = hatchTop + d.BossHeight;

            // ── Профиль: подошва → бортик → лицо → люк (по часовой в плоскости r–y) ──
            // Потолок кабины (лайнер): от оси до пояска.
            b.Lathe(nodes, 0f, 0f, d.SpigotInner, 0f, SubCeiling);
            // Поясок-центратор, входит в канал кольца.
            b.Lathe(nodes, d.SpigotInner, 0f, d.SpigotInner, -d.SpigotDepth, SubCeiling);
            b.Lathe(nodes, d.SpigotInner, -d.SpigotDepth, d.SpigotOuter, -d.SpigotDepth, SubCeiling);
            b.Lathe(nodes, d.SpigotOuter, -d.SpigotDepth, d.SpigotOuter, 0f, SubCeiling);
            // Прокладка: низ ложится на торец кольца, борт виден тёмной полоской шва.
            b.Lathe(nodes, d.SpigotOuter, 0f, d.GasketRadius, 0f, SubGasket);
            b.Lathe(nodes, d.GasketRadius, 0f, d.GasketRadius, g, SubGasket);
            // Плита: полка, нижняя фаска, борт, верхняя фаска.
            b.Lathe(nodes, d.GasketRadius, g, d.Outer - d.BottomChamfer, g, SubPlate);
            b.Lathe(nodes, d.Outer - d.BottomChamfer, g, d.Outer, g + d.BottomChamfer, SubPlate);
            b.Lathe(nodes, d.Outer, g + d.BottomChamfer, d.Outer, top - d.TopChamfer, SubPlate);
            b.Lathe(nodes, d.Outer, top - d.TopChamfer, d.Outer - d.TopChamfer, top, SubPlate);
            // Поясок под болты, фаска-ступень, утопленное поле.
            b.Lathe(nodes, d.Outer - d.TopChamfer, top, d.FieldRadius, top, SubPlate);
            b.Lathe(nodes, d.FieldRadius, top, d.FieldRadius - d.Step, field, SubPlate);
            float cursor = d.FieldRadius - d.Step;
            if (d.BeadWidth > 0f)
            {
                // Рельефный пояс жёсткости: трапеция по кругу.
                float bo = d.BeadRadius + d.BeadWidth;
                float bi = d.BeadRadius - d.BeadWidth;
                b.Lathe(nodes, cursor, field, bo, field, SubPlate);
                b.Lathe(nodes, bo, field, bo - d.BeadHeight, field + d.BeadHeight, SubPlate);
                b.Lathe(nodes, bo - d.BeadHeight, field + d.BeadHeight, bi + d.BeadHeight, field + d.BeadHeight, SubPlate);
                b.Lathe(nodes, bi + d.BeadHeight, field + d.BeadHeight, bi, field, SubPlate);
                cursor = bi;
            }

            // Поле до канавки с чёрным резиновым кантом вокруг люка.
            float sealOuter = d.HatchRadius + d.SealWidth;
            float sealFloor = field - d.SealDepth;
            b.Lathe(nodes, cursor, field, sealOuter, field, SubPlate);
            b.Lathe(nodes, sealOuter, field, sealOuter, sealFloor, SubGasket);
            b.Lathe(nodes, sealOuter, sealFloor, d.HatchRadius, sealFloor, SubGasket);
            // Смотровой люк с фаской и ручкой-бобышкой: тёмная сталь.
            b.Lathe(nodes, d.HatchRadius, sealFloor, d.HatchRadius, hatchTop - d.HatchChamfer, SubSteel);
            b.Lathe(nodes, d.HatchRadius, hatchTop - d.HatchChamfer,
                d.HatchRadius - d.HatchChamfer, hatchTop, SubSteel);
            b.Lathe(nodes, d.HatchRadius - d.HatchChamfer, hatchTop, d.BossRadius, hatchTop, SubSteel);
            b.Lathe(nodes, d.BossRadius, hatchTop, d.BossRadius, bossTop, SubSteel);
            b.Lathe(nodes, d.BossRadius, bossTop, 0f, bossTop, SubSteel);

            // ── Болты крепления по кругу кольца: шайба + шестигранная головка ──
            if (boltCount > 0)
            {
                float head = d.BoltRadius * 1.15f;
                float washer = Mathf.Max(0.0012f, d.BoltRadius * 0.28f);
                for (int i = 0; i < boltCount; i++)
                {
                    float a = Tau * i / boltCount;
                    float cx = Mathf.Cos(a) * d.BoltCircle;
                    float cz = Mathf.Sin(a) * d.BoltCircle;
                    b.Prism(12, cx, cz, top, top + washer, head * 1.75f, 0f, true, SubSteel);
                    b.Prism(6, cx, cz, top + washer, top + washer + d.BoltHeight, head, a, true, SubSteel);
                }
            }

            // ── Болты люка: восемь по кругу ──
            float hatchBolt = Mathf.Clamp(d.BoltRadius * 0.95f, 0.0035f, 0.012f);
            float hatchCircle = Mathf.Lerp(d.BossRadius, d.HatchRadius - d.HatchChamfer, 0.62f);
            if (hatchCircle - (hatchBolt * 1.3f) > d.BossRadius && hatchBolt * 3f < d.HatchRadius)
            {
                for (int i = 0; i < 8; i++)
                {
                    float a = (Tau * i / 8f) + (Tau / 16f);
                    b.Prism(6, Mathf.Cos(a) * hatchCircle, Mathf.Sin(a) * hatchCircle,
                        hatchTop, hatchTop + (hatchBolt * 0.9f), hatchBolt, a, true, SubSteel);
                }
            }

            // ── Потолок: ступица, кольцевая балка, радиальные рёбра ──
            BuildUnderside(b, nodes, d);

            target.Clear();
            if (b.Positions.Count > 65000)
            {
                target.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            target.name = "HullCap_" + d.Radius.ToString("F2");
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

        /// <summary>
        /// Что видит экипаж, глядя вверх: плоский лайнер с ребристой «изнанкой» крышки.
        /// Мелкие кольца обходятся без деталей, которые не поместятся.
        /// </summary>
        private static void BuildUnderside(Builder b, float[] nodes, HullCapDims d)
        {
            float span = d.SpigotInner;
            if (span < 0.10f)
            {
                return;
            }

            float ribWidth = Mathf.Clamp(d.Radius * 0.010f, 0.010f, 0.030f);
            float ribDepth = Mathf.Clamp(d.Radius * 0.014f, 0.014f, 0.045f);
            float hubRadius = Mathf.Max(0.04f, span * 0.14f);
            float hubDepth = ribDepth * 1.35f;

            // Ступица: диск, от которого расходятся рёбра.
            b.Lathe(nodes, 0f, -hubDepth, hubRadius, -hubDepth, SubSteel);
            b.Lathe(nodes, hubRadius, -hubDepth, hubRadius, 0f, SubSteel);

            // Кольцевая балка на 55 % радиуса — только на крышках, где она не мелочь.
            if (d.Radius >= 0.60f)
            {
                float mid = span * 0.55f;
                float half = ribWidth * 0.5f;
                float depth = ribDepth * 0.85f;
                b.Lathe(nodes, mid - half, 0f, mid - half, -depth, SubSteel);
                b.Lathe(nodes, mid - half, -depth, mid + half, -depth, SubSteel);
                b.Lathe(nodes, mid + half, -depth, mid + half, 0f, SubSteel);
            }

            int ribs = d.Radius < 0.45f ? 4 : 8;
            float rEnd = span - 0.008f;
            for (int i = 0; i < ribs; i++)
            {
                b.RadialBox(Tau * i / ribs, hubRadius * 0.9f, rEnd, ribWidth * 0.5f, -ribDepth, SubSteel);
            }
        }

        /// <summary>
        /// Меш коллайдера для игрока: выпуклая плоская призма по размеру плиты.
        /// Игрок ходит по крышке и упирается в неё головой изнутри; выпуклость
        /// нужна для Physics.ComputePenetration (невыпуклые MeshCollider он игнорирует).
        /// </summary>
        public static void FillCollider(Mesh target, HullCapShape shape)
        {
            HullCapDims d = Measure(shape);
            const int sides = 32;
            float r = d.Outer;
            float yTop = d.Thickness;

            var positions = new List<Vector3>(sides * 2);
            for (int i = 0; i < sides; i++)
            {
                float a = Tau * i / sides;
                positions.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            }

            for (int i = 0; i < sides; i++)
            {
                float a = Tau * i / sides;
                positions.Add(new Vector3(Mathf.Cos(a) * r, yTop, Mathf.Sin(a) * r));
            }

            var tris = new List<int>();
            for (int i = 1; i < sides - 1; i++)
            {
                tris.Add(0); tris.Add(i + 1); tris.Add(i);                                 // низ
                tris.Add(sides); tris.Add(sides + i); tris.Add(sides + i + 1);             // верх
            }

            for (int i = 0; i < sides; i++)
            {
                int n = (i + 1) % sides;
                tris.Add(i); tris.Add(n); tris.Add(sides + n);
                tris.Add(i); tris.Add(sides + n); tris.Add(sides + i);
            }

            target.Clear();
            target.name = "HullCapCollider";
            target.SetVertices(positions);
            target.SetTriangles(tris, 0, false);
            target.RecalculateBounds();
        }

        /// <summary>
        /// Оценка массы крышки, кг: алюминиевый настил с рёбрами (сотовый эквивалент
        /// ≈ 15 % сплошной плиты), резиновая прокладка и стальной люк.
        /// Отдельно от массы кольца: билдер её не складывает, только отдаёт число.
        /// </summary>
        public static double EstimateMassKg(HullCapShape shape)
        {
            const double AluminumDensity = 2700d;
            const double SteelDensity = 7850d;
            const double RubberDensity = 1100d;
            HullCapDims d = Measure(shape);

            double plateVolume = Mathf.PI * d.Outer * d.Outer * (d.Thickness - d.GasketHeight);
            double plate = plateVolume * 0.15d * AluminumDensity;
            double gasketArea = Mathf.PI * ((d.GasketRadius * d.GasketRadius)
                - (d.SpigotOuter * d.SpigotOuter));
            double gasket = gasketArea * d.GasketHeight * RubberDensity;
            double hatch = Mathf.PI * d.HatchRadius * d.HatchRadius * 0.012d * SteelDensity * 0.5d;
            return plate + gasket + hatch;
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
