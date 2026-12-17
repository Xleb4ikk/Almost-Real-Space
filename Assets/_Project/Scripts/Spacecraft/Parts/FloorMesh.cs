using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Shape of the M-07 floor plate: a disc that fills a hull ring's bore, with
    /// a keyhole hatch at the wall — a round head joined to the rim by a straight
    /// slot. Radius is the bore radius (the plate's outer edge), HoleRadius is the
    /// round head radius; the slot is tangent to it (width 2 × HoleRadius).
    ///
    /// The hatch is built along local +X; the part's rotation points it at the
    /// chosen wall angle.
    /// </summary>
    public readonly struct FloorShape
    {
        public readonly float Radius;
        public readonly float HoleRadius;
        public readonly float Thickness;
        public readonly int Segments;

        public FloorShape(float radius, float holeRadius, float thickness = FloorMesh.Thickness,
            int segments = 0)
        {
            Radius = Mathf.Max(0.15f, radius);
            HoleRadius = Mathf.Clamp(holeRadius,
                FloorMesh.MinHoleRadius(Radius), FloorMesh.MaxHoleRadius(Radius));
            Thickness = Mathf.Clamp(thickness, 0.03f, 0.16f);
            Segments = segments > 0
                ? Mathf.Clamp(segments, 24, 320)
                : Mathf.Clamp(Mathf.CeilToInt((2f * Mathf.PI * Radius) / 0.05f), 64, 320);
        }

        /// <summary>Deck edge: a hair inside the ring liner so it cannot z-fight.</summary>
        public float OuterRadius
        {
            get { return Mathf.Max(0.10f, Radius - 0.002f); }
        }

        /// <summary>Centre of the round hatch head, measured from the ring axis.</summary>
        public float HoleCenterRadius
        {
            get { return Mathf.Max(0.02f, OuterRadius - (FloorMesh.SlotReach * HoleRadius)); }
        }

        /// <summary>Half-angle of the slot mouth on the outer circle.</summary>
        public float MouthHalfAngle
        {
            get { return Mathf.Asin(Mathf.Clamp(HoleRadius / OuterRadius, 0f, 0.95f)); }
        }

        /// <summary>X of the two mouth corners on the outer circle.</summary>
        public float MouthChordX
        {
            get { return Mathf.Sqrt(Mathf.Max(0.0001f, (OuterRadius * OuterRadius) - (HoleRadius * HoleRadius))); }
        }

        /// <summary>Length of the straight slot from the head centre to the wall.</summary>
        public float SlotLength
        {
            get { return Mathf.Max(0.01f, OuterRadius - HoleCenterRadius); }
        }

        /// <summary>Area removed by the hatch, m².</summary>
        public float CutArea
        {
            get
            {
                float h = HoleRadius;
                return (0.5f * Mathf.PI * h * h) + (2f * h * SlotLength);
            }
        }
    }

    /// <summary>
    /// Procedural M-07 circular floor plate. One welded aluminium tray:
    ///  * a flat satin diamond-tread deck (top and underside share the sheet);
    ///  * ONE continuous rounded trim swept around the whole deck outline
    ///    (rim, slot sides and hatch head) with mitred corners, so nothing in
    ///    the trim starts or ends in mid-air;
    ///  * ochre safety paint on the hatch walls and a painted band beside the
    ///    hatch trim, stopped cleanly at the rim trim;
    ///  * a T-section ring girder, a cast hub drum, I-beam radials that run from
    ///    the hub drum into the girder web, two cross-ties that carry the
    ///    L-section hatch coaming into the nearest radials (T-joints, square
    ///    on both ends), web stiffeners and one cable run hub → girder.
    ///
    /// Every understructure piece ends INSIDE another solid piece (hub wall,
    /// girder web, coaming lip, beam web), never in open air.
    ///
    /// Local axes: Y is the ring axis, the walking surface is y = 0, and the
    /// hatch faces local +X. The part pivot is the ring centre at deck height.
    /// Submeshes: 0 deck, 1 frame/trim, 2 safety paint, 3 bolts.
    /// </summary>
    public static class FloorMesh
    {
        public const int SubDeck = 0;
        public const int SubFrame = 1;
        public const int SubSafety = 2;
        public const int SubBolt = 3;
        public const int SubmeshCount = 4;

        /// <summary>Deck thickness, m (a machined sandwich tray).</summary>
        public const float Thickness = 0.085f;

        public const float DefaultHoleRadius = 0.36f;

        /// <summary>Slot reach: the head centre is this many radii inside the rim.</summary>
        public const float SlotReach = 1.15f;

        public const float TrimWidth = 0.050f;
        public const float TrimHeight = 0.022f;

        /// <summary>Painted band around the hatch: inner/outer offsets from the cut, on the deck side.</summary>
        public const float SafetyInner = TrimWidth;
        public const float SafetyOuter = 0.105f;

        /// <summary>Kept for compatibility: the band now runs the full cut and stops at the rim trim.</summary>
        public const float SafetyEndMargin = 0.0f;

        // ─── Understructure dimensions ──────────────────────────────────────

        /// <summary>Every understructure top sits this far below the deck underside (no coplanar flicker).</summary>
        private const float UnderGap = 0.0015f;

        /// <summary>Radial I-beams under the tray.</summary>
        private const float BeamWebWidth = 0.046f;
        private const float BeamWebDepth = 0.080f;
        private const float BeamFlangeWidth = 0.092f;
        private const float BeamFlangeThickness = 0.016f;

        /// <summary>Lighter cross-ties from the hatch coaming into the radials.</summary>
        private const float TieWebWidth = 0.040f;
        private const float TieWebDepth = 0.066f;
        private const float TieFlangeWidth = 0.080f;
        private const float TieFlangeThickness = 0.014f;

        /// <summary>Ring girder (full-size values; scaled down for small floors).</summary>
        private const float GirderWebIn = 0.105f;
        private const float GirderWebOut = 0.058f;
        private const float GirderWebDepth = 0.108f;
        private const float GirderFlangeIn = 0.185f;
        private const float GirderFlangeOut = 0.012f;

        /// <summary>L-section hatch coaming: lateral width, its vertical lip and plate thickness.</summary>
        private const float CoamingWidth = 0.075f;
        private const float CoamingPlate = 0.012f;
        private const float CoamingLipDepth = 0.085f;

        /// <summary>How deep the girder's chord end sits inside the coaming's width, m.</summary>
        private const float GirderEndBury = 0.030f;

        private const float TextureTile = 0.55f;
        private const float TrimInset = 0.004f;
        private const double DeckKgPerM2 = 21d;
        private const double TrimKgPerMeter = 3.2d;
        private const double HatchTrimKgPerMeter = 3.0d;
        private const double BeamKgPerMeter = 4.2d;
        private const double BeamFlangeKgPerMeter = 3.0d;
        private const double HatchFlangeKgPerMeter = 3.4d;
        private const double RimLipKgPerMeter = 1.7d;
        private const double BracketKg = 5.5d;

        /// <summary>Smallest hatch radius the player may leave, m.</summary>
        public static float MinHoleRadius(float radius)
        {
            return Mathf.Min(0.20f, Mathf.Max(0.05f, radius) * 0.25f);
        }

        /// <summary>Largest hatch radius that still leaves a usable crescent, m.</summary>
        public static float MaxHoleRadius(float radius)
        {
            float min = MinHoleRadius(radius);
            return Mathf.Max(min + 0.01f,
                Mathf.Min(1.15f, Mathf.Max(0.15f, radius) * 0.34f));
        }

        // The mesh builder owns ~1.2 MB of vertex/index lists on the default
        // floor; keeping one buffer set and clearing it avoids a large GC churn
        // on every hatch-size step of the left drag (main thread only).
        private static Builder reuseBuilder;

        /// <summary>Fill an existing mesh (reused — HDRP dislikes destroyed meshes).</summary>
        public static void Fill(Mesh target, FloorShape shape)
        {
            if (target == null)
            {
                return;
            }

            Builder b = reuseBuilder ?? (reuseBuilder = new Builder());
            b.Reset();
            Layout layout = Layout.Compute(shape);
            List<Vector2> boundary = BuildBoundary(shape);
            List<Vector2> cutPath = BuildCutPath(shape, out List<Vector2> cutNormals);
            List<Vector2> outerWall = BuildOuterPath(shape, 0f);
            List<Vector2> trimLoop = BuildTrimLoop(shape);

            BuildDeck(b, shape, boundary);
            BuildDeckDetails(b, shape, layout);
            BuildWalls(b, shape, cutPath, cutNormals, outerWall);
            BuildTrim(b, trimLoop);
            BuildSafetyBand(b, shape, cutPath);
            BuildFrame(b, shape, layout, cutPath);
            BuildBolts(b, shape, layout, cutPath, trimLoop);

            target.Clear();
            target.name = "Floor_M07_" + shape.Radius.ToString("F2") + "_H" + shape.HoleRadius.ToString("F2");
            target.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            target.SetVertices(b.Vertices);
            target.SetNormals(b.Normals);
            target.SetUVs(0, b.Uvs);
            target.subMeshCount = SubmeshCount;
            for (int i = 0; i < SubmeshCount; i++)
            {
                target.SetTriangles(b.Triangles[i], i, false);
            }

            target.RecalculateTangents();
            target.RecalculateBounds();
        }

        // ─── Layout: where the structure goes (shared by mesh and mass) ─────

        /// <summary>
        /// Which radial beams exist, where the girder stops at the hatch mouth and
        /// where the two cross-ties run. Computed once from the shape so the beams,
        /// the top seams, the ties and the mass estimate always agree.
        /// </summary>
        private sealed class Layout
        {
            public float Outer;
            public float Scale;
            public float HubOuter;
            public float HubInner;
            public float WebIn;
            public float WebOut;
            public float FlangeIn;
            public float FlangeOut;
            public float GirderStart;
            /// <summary>|z| of the girder's chord end (part frame), when <see cref="GirderChord"/>.</summary>
            public float GirderCut;
            /// <summary>The girder ends on a straight chord buried in the coaming (not a radial cap).</summary>
            public bool GirderChord;
            public bool Compact;
            public int BeamSlots;
            public readonly List<float> BeamAngles = new List<float>();
            public readonly List<Vector2[]> Ties = new List<Vector2[]>();

            public static Layout Compute(FloorShape s)
            {
                var l = new Layout();
                float outer = s.OuterRadius;
                float h = s.HoleRadius;
                float c = s.HoleCenterRadius;
                l.Outer = outer;
                l.Compact = outer < 0.9f;
                l.Scale = Mathf.Clamp(outer / 0.9f, 0.45f, 1f);
                l.BeamSlots = 4 * Mathf.Clamp(Mathf.CeilToInt(outer / 0.7f), 2, 5);
                float hubForBeams = (BeamFlangeWidth * l.BeamSlots * 1.12f) / (2f * Mathf.PI);
                l.HubOuter = Mathf.Min(Mathf.Max(0.175f, hubForBeams), outer * 0.35f);
                l.HubOuter = Mathf.Min(l.HubOuter, Mathf.Max(0.05f, outer * 0.35f));
                if (outer < 0.9f)
                {
                    l.HubOuter = Mathf.Min(0.175f, outer * 0.20f);
                }

                l.HubInner = l.HubOuter * 0.57f;
                l.WebIn = GirderWebIn * l.Scale;
                l.WebOut = GirderWebOut * l.Scale;
                l.FlangeIn = GirderFlangeIn * l.Scale;
                l.FlangeOut = GirderFlangeOut * l.Scale;

                // The girder dies into the hatch coaming. A RADIAL end cannot be
                // buried in the coaming: a radial face is a line through the ring
                // axis and the coaming's face is a straight line along the slot, so
                // the two can only meet at a point — the end always showed a wedge
                // of open air (1 cm at the flange, 8 cm at the rim). The end is a
                // CHORD instead, parallel to the coaming's face, pushed GirderEndBury
                // into the coaming's 75 mm width: the whole end face is inside the
                // coaming's footprint, so the girder reads as running into the arch.
                float rIn = Mathf.Max(0.05f, outer - l.FlangeIn);
                float cutWanted = h + CoamingWidth - GirderEndBury;
                float cutMin = h + 0.010f;
                float cutMax = rIn - 0.040f;
                l.GirderChord = !l.Compact && cutMax > cutMin + 0.020f;
                l.GirderCut = Mathf.Clamp(cutWanted, cutMin, Mathf.Max(cutMin, cutMax));
                if (l.GirderChord)
                {
                    // Start angle at the flange's inner edge: the largest angle the
                    // chord end reaches, so the stiffeners and the bolt row stay clear.
                    l.GirderStart = Mathf.Asin(Mathf.Clamp(l.GirderCut / rIn, 0f, 0.98f));
                }
                else
                {
                    float need = h + CoamingWidth + 0.012f;
                    l.GirderStart = Mathf.Max(Mathf.Asin(Mathf.Clamp(need / rIn, 0f, 0.98f)),
                        s.MouthHalfAngle + 0.05f);
                }

                float clear = (BeamFlangeWidth * 0.5f) + CoamingWidth + 0.02f;
                float rEnd = outer - l.WebIn + 0.005f;
                for (int i = 0; i < l.BeamSlots; i++)
                {
                    float angle = (2f * Mathf.PI * i) / l.BeamSlots;
                    if (angle > Mathf.PI + 0.001f)
                    {
                        angle -= 2f * Mathf.PI;
                    }

                    bool ok = rEnd > l.HubOuter + 0.12f;
                    for (float r = l.HubOuter; ok && r <= rEnd; r += 0.08f)
                    {
                        Vector2 p = new Vector2(r * Mathf.Cos(angle), r * Mathf.Sin(angle));
                        if (DistanceToCut(s, p) < clear)
                        {
                            ok = false;
                        }
                    }

                    if (ok)
                    {
                        l.BeamAngles.Add(angle);
                    }
                }

                // Cross-ties: from the coaming's outer face, radially away from the
                // head centre, to the centre line of the nearest radial beam on that
                // side. Perpendicular to both the coaming and the beam: square T-joints.
                if (!l.Compact)
                {
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        float best = float.MaxValue;
                        for (int i = 0; i < l.BeamAngles.Count; i++)
                        {
                            float a = l.BeamAngles[i];
                            if ((a * sign) > 0.01f && Mathf.Abs(a) < best)
                            {
                                best = Mathf.Abs(a);
                            }
                        }

                        if (best > 1.7f)
                        {
                            continue;
                        }

                        float theta = best * sign;
                        float foot = c * Mathf.Cos(theta);
                        if (foot < l.HubOuter + 0.25f || foot > rEnd - 0.12f)
                        {
                            continue;
                        }

                        Vector2 head = new Vector2(c, 0f);
                        Vector2 f = new Vector2(foot * Mathf.Cos(theta), foot * Mathf.Sin(theta));
                        Vector2 d = f - head;
                        float dist = d.magnitude;
                        float coaming = h + CoamingWidth;
                        if (dist - coaming < 0.14f)
                        {
                            continue;
                        }

                        Vector2 u = d / dist;
                        l.Ties.Add(new[] { head + (u * (coaming - 0.004f)), f });
                    }
                }

                return l;
            }
        }

        /// <summary>Distance from a point to the removed hatch region (round head plus the slot to the rim).</summary>
        private static float DistanceToCut(FloorShape s, Vector2 p)
        {
            float x = Mathf.Max(p.x, s.HoleCenterRadius);
            float dx = p.x - x;
            return Mathf.Sqrt((dx * dx) + (p.y * p.y)) - s.HoleRadius;
        }

        // ─── Boundary and hatch path ───────────────────────────────────────

        /// <summary>
        /// The plate outline: the outer circle from the upper mouth corner around
        /// the back to the lower corner, then the slot side, across the round head
        /// and back out along the other slot side. One simple CCW loop.
        /// </summary>
        private static List<Vector2> BuildBoundary(FloorShape s)
        {
            float outer = s.OuterRadius;
            float h = s.HoleRadius;
            float c = s.HoleCenterRadius;
            float mouthX = s.MouthChordX;
            float alpha = s.MouthHalfAngle;
            int seg = s.Segments;

            var points = new List<Vector2>(seg + 48);

            int arcSeg = Mathf.Max(24, Mathf.CeilToInt(seg * (1f - (alpha / Mathf.PI))));
            float sweep = (2f * Mathf.PI) - (2f * alpha);
            for (int i = 0; i <= arcSeg; i++)
            {
                float a = alpha + (sweep * (i / (float)arcSeg));
                points.Add(new Vector2(Mathf.Cos(a) * outer, Mathf.Sin(a) * outer));
            }

            int slotSeg = Mathf.Clamp(Mathf.CeilToInt(s.SlotLength / 0.08f), 2, 12);
            for (int i = 1; i <= slotSeg; i++)
            {
                float x = Mathf.Lerp(mouthX, c, i / (float)slotSeg);
                points.Add(new Vector2(x, -h));
            }

            int headSeg = Mathf.Clamp(Mathf.CeilToInt((Mathf.PI * h) / 0.045f), 16, 64);
            for (int i = 1; i <= headSeg; i++)
            {
                float a = -0.5f * Mathf.PI - (Mathf.PI * (i / (float)headSeg));
                points.Add(new Vector2(c + (Mathf.Cos(a) * h), Mathf.Sin(a) * h));
            }

            for (int i = 1; i < slotSeg; i++)
            {
                float x = Mathf.Lerp(c, mouthX, i / (float)slotSeg);
                points.Add(new Vector2(x, h));
            }

            EnsureCounterClockwise(points);
            return points;
        }

        /// <summary>The cut edge only: mouth bottom → head → mouth top, with inward normals.</summary>
        private static List<Vector2> BuildCutPath(FloorShape s, out List<Vector2> inward)
        {
            float h = s.HoleRadius;
            float c = s.HoleCenterRadius;
            float mouthX = s.MouthChordX;
            var points = new List<Vector2>();
            inward = new List<Vector2>();

            int slotSeg = Mathf.Clamp(Mathf.CeilToInt(s.SlotLength / 0.07f), 2, 14);
            for (int i = 0; i <= slotSeg; i++)
            {
                float x = Mathf.Lerp(mouthX, c, i / (float)slotSeg);
                points.Add(new Vector2(x, -h));
                inward.Add(new Vector2(0f, 1f));
            }

            int headSeg = Mathf.Clamp(Mathf.CeilToInt((Mathf.PI * h) / 0.04f), 18, 72);
            for (int i = 1; i <= headSeg; i++)
            {
                float a = -0.5f * Mathf.PI - (Mathf.PI * (i / (float)headSeg));
                float ca = Mathf.Cos(a);
                float sa = Mathf.Sin(a);
                points.Add(new Vector2(c + (ca * h), sa * h));
                inward.Add(new Vector2(-ca, -sa));
            }

            for (int i = 1; i <= slotSeg; i++)
            {
                float x = Mathf.Lerp(c, mouthX, i / (float)slotSeg);
                points.Add(new Vector2(x, h));
                inward.Add(new Vector2(0f, -1f));
            }

            return points;
        }

        /// <summary>
        /// The deck edge, as ONE closed CCW loop pulled TrimInset into the deck:
        /// outer arc, lower slot side, hatch head, upper slot side. The trim is
        /// swept along it, so its left side (the lateral direction) is always the
        /// deck and the rim, slot and head trims are a single continuous bar.
        /// </summary>
        private static List<Vector2> BuildTrimLoop(FloorShape s)
        {
            float ro = s.OuterRadius - TrimInset;
            float hh = s.HoleRadius + TrimInset;
            float c = s.HoleCenterRadius;
            float al = Mathf.Asin(Mathf.Clamp(hh / ro, 0f, 0.95f));
            float mx = Mathf.Sqrt(Mathf.Max(1e-4f, (ro * ro) - (hh * hh)));
            var pts = new List<Vector2>();

            int arcSeg = Mathf.Max(24, Mathf.CeilToInt(s.Segments * (1f - (al / Mathf.PI))));
            float sweep = (2f * Mathf.PI) - (2f * al);
            for (int i = 0; i <= arcSeg; i++)
            {
                float a = al + (sweep * (i / (float)arcSeg));
                pts.Add(new Vector2(Mathf.Cos(a) * ro, Mathf.Sin(a) * ro));
            }

            int slotSeg = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(0.01f, mx - c) / 0.07f), 2, 14);
            for (int i = 1; i <= slotSeg; i++)
            {
                pts.Add(new Vector2(Mathf.Lerp(mx, c, i / (float)slotSeg), -hh));
            }

            int headSeg = Mathf.Clamp(Mathf.CeilToInt((Mathf.PI * hh) / 0.04f), 18, 72);
            for (int i = 1; i <= headSeg; i++)
            {
                float a = -0.5f * Mathf.PI - (Mathf.PI * (i / (float)headSeg));
                pts.Add(new Vector2(c + (Mathf.Cos(a) * hh), Mathf.Sin(a) * hh));
            }

            // The last point would repeat the first (the upper mouth corner): stop short.
            for (int i = 1; i < slotSeg; i++)
            {
                pts.Add(new Vector2(Mathf.Lerp(c, mx, i / (float)slotSeg), hh));
            }

            return ClearMouthCorners(pts, arcSeg);
        }

        /// <summary>
        /// A mitred corner needs room: the inner edge of the trim folds back over its
        /// neighbours when path vertices sit closer to the corner than the mitre is
        /// long. Drop the vertices within 8 cm of the two mouth corners; the chord
        /// that replaces them deviates from the arc by under half a millimetre.
        /// </summary>
        private static List<Vector2> ClearMouthCorners(List<Vector2> pts, int lowerCornerIndex)
        {
            const float clearance = 0.08f;
            int n = pts.Count;
            var along = new float[n];
            for (int i = 1; i < n; i++)
            {
                along[i] = along[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            }

            float total = along[n - 1] + Vector2.Distance(pts[n - 1], pts[0]);
            var result = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
            {
                bool corner = i == 0 || i == lowerCornerIndex;
                float nearUpper = Mathf.Min(along[i], total - along[i]);
                float nearLower = Mathf.Abs(along[i] - along[lowerCornerIndex]);
                if (corner || (nearUpper >= clearance && nearLower >= clearance))
                {
                    result.Add(pts[i]);
                }
            }

            return result;
        }

        /// <summary>The outer circle only, from the upper mouth corner around the back.</summary>
        private static List<Vector2> BuildOuterPath(FloorShape s, float inset)
        {
            float outer = s.OuterRadius - inset;
            float alpha = s.MouthHalfAngle + (inset / Mathf.Max(0.1f, s.OuterRadius));
            int seg = Mathf.Max(24, Mathf.CeilToInt(s.Segments * (1f - (s.MouthHalfAngle / Mathf.PI))));
            var points = new List<Vector2>(seg + 1);
            float sweep = (2f * Mathf.PI) - (2f * alpha);
            for (int i = 0; i <= seg; i++)
            {
                float a = alpha + (sweep * (i / (float)seg));
                points.Add(new Vector2(Mathf.Cos(a) * outer, Mathf.Sin(a) * outer));
            }

            return points;
        }

        private static void EnsureCounterClockwise(List<Vector2> points)
        {
            float area = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 a = points[i];
                Vector2 b = points[(i + 1) % points.Count];
                area += (a.x * b.y) - (b.x * a.y);
            }

            if (area < 0f)
            {
                points.Reverse();
            }
        }

        // ─── Deck, walls ───────────────────────────────────────────────────

        private static void BuildDeck(Builder b, FloorShape s, List<Vector2> boundary)
        {
            b.Polygon(SubDeck, boundary, 0f, true, TextureTile);
            // The underside is the same satin sheet: the dark structure then reads
            // against a lit tray from below.
            b.Polygon(SubDeck, boundary, -s.Thickness, false, TextureTile);
        }

        /// <summary>
        /// Panel joints over the radial beams (the deck is bolted to them) and the
        /// access cover at the hub. Each joint runs from the cover's frame to the
        /// rim trim and carries a row of flush screws, so no line ends in the open.
        /// </summary>
        private static void BuildDeckDetails(Builder b, FloorShape s, Layout L)
        {
            float outer = s.OuterRadius;
            float cover = Mathf.Min(0.14f, outer * 0.18f);
            float trimIn = outer - TrimInset - TrimWidth;

            if (cover >= 0.035f)
            {
                // Dark frame ring + a satin cover plate, 3 mm proud: not a black puck.
                b.SectorSolid(SubFrame, cover * 0.80f, cover, 0f, 2f * Mathf.PI,
                    0.0010f, 0.0065f, 40, false);
                b.SectorSolid(SubDeck, 0.001f, cover * 0.80f + 0.002f, 0f, 2f * Mathf.PI,
                    0.0010f, 0.0042f, 40, false);
                for (int i = 0; i < 6; i++)
                {
                    float a = (2f * Mathf.PI * i) / 6f;
                    Vector3 point = Polar(cover * 0.52f, a);
                    b.RoundHead(SubBolt, point + (Vector3.up * 0.0037f), Vector3.up, 0.0068f, 0.0034f);
                }
            }

            float r0 = cover + 0.012f;
            float r1 = trimIn + 0.003f;
            if (r1 <= r0 + 0.10f)
            {
                return;
            }

            const float halfWidth = 0.0030f;
            for (int i = 0; i < L.BeamAngles.Count; i++)
            {
                float a = L.BeamAngles[i];
                float h0 = halfWidth / Mathf.Max(0.05f, r0);
                float h1 = halfWidth / Mathf.Max(0.05f, r1);
                b.FlatQuad(SubFrame, Polar2(r0, a - h0), Polar2(r1, a - h1),
                    Polar2(r1, a + h1), Polar2(r0, a + h0), 0.0012f, true, TextureTile);

                // Flush screws along the joint, evenly spaced and centred on it.
                float length = r1 - r0;
                int count = Mathf.Max(1, Mathf.FloorToInt((length - 0.12f) / 0.28f) + 1);
                for (int k = 0; k < count; k++)
                {
                    float t = count == 1 ? 0.5f : k / (float)(count - 1);
                    float r = Mathf.Lerp(r0 + 0.09f, r1 - 0.09f, t);
                    b.RoundHead(SubBolt, Polar(r, a) + (Vector3.up * 0.0027f),
                        Vector3.up, 0.0062f, 0.0030f);
                }
            }
        }

        private static void BuildWalls(Builder b, FloorShape s, List<Vector2> cutPath,
            List<Vector2> cutNormals, List<Vector2> outerPath)
        {
            // Outer wall: the full tray edge, dark, hidden against the liner.
            for (int i = 0; i < outerPath.Count - 1; i++)
            {
                Vector2 a = outerPath[i];
                Vector2 c = outerPath[i + 1];
                float mid = Mathf.Atan2(a.y + c.y, a.x + c.x);
                var normal = new Vector3(Mathf.Cos(mid), 0f, Mathf.Sin(mid));
                b.Wall(SubFrame, a, c, 0f, -s.Thickness, normal);
            }

            // Cut walls: ochre safety paint, normals point into the opening.
            for (int i = 0; i < cutPath.Count - 1; i++)
            {
                Vector2 n = (cutNormals[i] + cutNormals[i + 1]).normalized;
                b.Wall(SubSafety, cutPath[i], cutPath[i + 1], 0f, -s.Thickness,
                    new Vector3(n.x, 0f, n.y));
            }
        }

        // ─── Rounded trim ──────────────────────────────────────────────────

        /// <summary>
        /// One rounded low-profile bar swept along the whole deck outline. The
        /// loop is closed, so there are no caps and no free ends; the two sharp
        /// corners at the hatch mouth are mitred.
        /// </summary>
        private static void BuildTrim(Builder b, List<Vector2> loop)
        {
            // The outer face sits 2 mm inside the deck edge. The loop already runs
            // TrimInset (4 mm) inside the rim and outside the cut, so the old
            // -0.004 put the face exactly ON the cut wall and the outer wall: the
            // same plane over 6 mm of height, and the wall's segments cross the
            // trim's chords — the dashed, toothed line that shimmers along the
            // edge. 2 mm is several times the depth resolution at 10 m.
            var profile = new[]
            {
                new Vector2(-0.002f, -0.006f),
                new Vector2(-0.002f, 0.010f),
                new Vector2(0.004f, 0.019f),
                new Vector2(0.018f, TrimHeight),
                new Vector2(TrimWidth - 0.012f, TrimHeight),
                new Vector2(TrimWidth, 0.010f),
                new Vector2(TrimWidth, -0.006f),
            };

            b.Sweep(SubFrame, loop, profile, true, false, 0f);
        }

        /// <summary>
        /// Ochre painted stripe on the deck beside the dark trim, along the whole
        /// hatch edge. Both ends are clamped to the rim trim's inner edge, so the
        /// stripe runs into the trim instead of stopping short or hanging out.
        /// </summary>
        private static void BuildSafetyBand(Builder b, FloorShape s, List<Vector2> path)
        {
            float clip = s.OuterRadius - TrimInset - TrimWidth;
            for (int i = 0; i < path.Count - 1; i++)
            {
                Vector2 t0 = LeftOf(path, i);
                Vector2 t1 = LeftOf(path, i + 1);
                Vector2 a = ClampRadius(path[i] + (t0 * SafetyInner), clip);
                Vector2 c = ClampRadius(path[i + 1] + (t1 * SafetyInner), clip);
                Vector2 d = ClampRadius(path[i + 1] + (t1 * SafetyOuter), clip);
                Vector2 e = ClampRadius(path[i] + (t0 * SafetyOuter), clip);
                if ((a - e).sqrMagnitude < 1e-8f && (c - d).sqrMagnitude < 1e-8f)
                {
                    continue;
                }

                b.FlatQuad(SubSafety, a, c, d, e, 0.0012f, true, TextureTile);
            }
        }

        /// <summary>Unit vector to the deck side of the path (left of travel) at a vertex.</summary>
        private static Vector2 LeftOf(List<Vector2> path, int index)
        {
            Vector2 prev = path[Mathf.Max(0, index - 1)];
            Vector2 next = path[Mathf.Min(path.Count - 1, index + 1)];
            Vector2 t = (next - prev).normalized;
            return new Vector2(-t.y, t.x);
        }

        private static Vector2 ClampRadius(Vector2 p, float maxRadius)
        {
            float r = p.magnitude;
            return r > maxRadius && r > 1e-6f ? p * (maxRadius / r) : p;
        }

        // ─── Understructure ────────────────────────────────────────────────

        /// <summary>
        /// The understructure. Build order follows the load path: ring girder and
        /// its end caps, web stiffeners, hub drum, radial I-beams (hub drum →
        /// girder web), hatch coaming with its two cross-ties, cable run.
        /// </summary>
        private static void BuildFrame(Builder b, FloorShape s, Layout L, List<Vector2> cutPath)
        {
            float outer = L.Outer;
            float top = -s.Thickness;
            float a0 = L.GirderStart;
            float a1 = (2f * Mathf.PI) - a0;
            int seg = Mathf.Max(48, Mathf.CeilToInt(s.Segments * (1f - (a0 / Mathf.PI))));

            // Beam and girder heights: the beam bottom flange lands on the girder's
            // bottom flange, which is what a player under the floor actually sees.
            float beamBottom = top - UnderGap - BeamWebDepth - BeamFlangeThickness + 0.002f;
            float flangeTop = beamBottom + 0.001f;
            float flangeBottom = flangeTop - 0.018f;

            // ── Ring girder: T-section ──
            if (L.GirderChord)
            {
                // Both ends are straight chords buried in the coaming, so the
                // girder runs into the arch instead of stopping beside it.
                b.BandSolid(SubFrame, outer - L.WebIn, outer - L.WebOut, L.GirderCut,
                    top - GirderWebDepth, top - UnderGap, seg);
                b.BandSolid(SubFrame, outer - L.FlangeIn, outer - L.FlangeOut, L.GirderCut,
                    flangeBottom, flangeTop, seg);
            }
            else
            {
                b.SectorSolid(SubFrame, outer - L.WebIn, outer - L.WebOut, a0, a1,
                    top - GirderWebDepth, top - UnderGap, seg, true);
                b.SectorSolid(SubFrame, outer - L.FlangeIn, outer - L.FlangeOut, a0, a1,
                    flangeBottom, flangeTop, seg, true);
                AddGirderEndCap(b, L, top, flangeTop, flangeBottom, a0);
                AddGirderEndCap(b, L, top, flangeTop, flangeBottom, a1);
            }

            // ── Web stiffeners: evenly spaced, clear of beams and the cable run ──
            float ductAngle = DuctAngle(L);
            if (!L.Compact)
            {
                float rs = outer - L.WebIn - 0.035f;
                float arcStep = 0.42f / Mathf.Max(0.3f, outer - L.WebIn);
                float from = a0 + 0.14f;
                float to = a1 - 0.14f;
                int count = Mathf.Max(0, Mathf.FloorToInt((to - from) / arcStep));
                float height = (top - UnderGap) - flangeTop;
                for (int i = 0; i <= count; i++)
                {
                    float a = from + (i * ((to - from) / Mathf.Max(1, count)));
                    if (NearAnyBeam(L, a, 0.045f) || Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg,
                        ductAngle * Mathf.Rad2Deg)) < 3.5f)
                    {
                        continue;
                    }

                    b.Box(SubFrame,
                        Polar(rs, a) + (Vector3.up * (flangeTop + (height * 0.5f))),
                        Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f),
                        new Vector3(0.070f, height, 0.012f));
                }
            }

            // ── Hub: a cast drum the beams run into, with a recessed bolted cover ──
            float hubTop = top - UnderGap;
            float hubBottom = beamBottom - 0.002f;
            b.SectorSolid(SubFrame, L.HubInner, L.HubOuter, 0f, 2f * Mathf.PI,
                hubBottom, hubTop, 40, false);
            float coverY0 = hubBottom + 0.016f;
            b.SectorSolid(SubDeck, 0.001f, L.HubInner - 0.003f, 0f, 2f * Mathf.PI,
                coverY0, coverY0 + 0.014f, 32, false);
            b.SectorSolid(SubFrame, 0.001f, 0.022f * (L.HubOuter / 0.175f), 0f, 2f * Mathf.PI,
                coverY0 - 0.016f, coverY0 + 0.001f, 16, false);

            // ── Radial I-beams: start inside the hub wall, end inside the girder web ──
            float rStart = L.HubOuter - 0.025f;
            float rEnd = outer - L.WebIn + 0.005f;
            for (int i = 0; i < L.BeamAngles.Count; i++)
            {
                float a = L.BeamAngles[i];
                AddIBeam(b, Polar2(rStart, a), Polar2(rEnd, a), top,
                    BeamWebWidth, BeamWebDepth, BeamFlangeWidth, BeamFlangeThickness, 0.005f);
            }

            // ── Hatch coaming: L-section ring around the cut, flush with the rim ──
            float t = s.Thickness;
            var coaming = new[]
            {
                new Vector2(-0.004f, -t + 0.001f),
                new Vector2(CoamingWidth, -t + 0.001f),
                new Vector2(CoamingWidth, -t - CoamingLipDepth),
                new Vector2(CoamingWidth - CoamingPlate, -t - CoamingLipDepth),
                new Vector2(CoamingWidth - CoamingPlate, -t - CoamingPlate),
                new Vector2(-0.004f, -t - CoamingPlate),
            };
            b.Sweep(SubFrame, cutPath, coaming, false, true, s.OuterRadius - 0.002f);

            // ── Cross-ties: coaming lip → radial beam centre line (T-joints) ──
            for (int i = 0; i < L.Ties.Count; i++)
            {
                AddIBeam(b, L.Ties[i][0], L.Ties[i][1], top,
                    TieWebWidth, TieWebDepth, TieFlangeWidth, TieFlangeThickness, 0f);
            }

            if (!L.Compact)
            {
                AddCableRun(b, L, top, ductAngle);
            }
        }

        private static bool NearAnyBeam(Layout L, float angle, float tolerance)
        {
            for (int i = 0; i < L.BeamAngles.Count; i++)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg,
                    L.BeamAngles[i] * Mathf.Rad2Deg)) < tolerance * Mathf.Rad2Deg)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Mid-angle of the bay nearest 157.5°: the cable run lives in a bay, never on a beam.</summary>
        private static float DuctAngle(Layout L)
        {
            float step = (2f * Mathf.PI) / L.BeamSlots;
            float k = Mathf.Round((0.875f * Mathf.PI / step) - 0.5f);
            return (k + 0.5f) * step;
        }

        /// <summary>One I-beam under the deck: a web with a bottom flange, end to end in the plan.</summary>
        private static void AddIBeam(Builder b, Vector2 from, Vector2 to, float top,
            float webWidth, float webDepth, float flangeWidth, float flangeThickness,
            float flangeEndInset)
        {
            Vector2 d = to - from;
            float length = d.magnitude;
            if (length < 0.10f)
            {
                return;
            }

            Vector2 u = d / length;
            float angle = Mathf.Atan2(u.y, u.x);
            Quaternion rotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
            Vector2 mid = (from + to) * 0.5f;

            b.Box(SubFrame,
                new Vector3(mid.x, top - UnderGap - (webDepth * 0.5f), mid.y),
                rotation, new Vector3(length, webDepth, webWidth));

            float flangeLength = Mathf.Max(0.05f, length - flangeEndInset);
            Vector2 flangeMid = from + (u * (flangeLength * 0.5f));
            float webBottom = top - UnderGap - webDepth;
            b.Box(SubFrame,
                new Vector3(flangeMid.x, webBottom - (flangeThickness * 0.5f) + 0.002f, flangeMid.y),
                rotation, new Vector3(flangeLength, flangeThickness, flangeWidth));
        }

        /// <summary>
        /// End plates closing the T-section ring girder at the hatch mouth: a web
        /// plate and a bottom-flange plate, so the T ends capped and bolted.
        /// </summary>
        private static void AddGirderEndCap(Builder b, Layout L, float top, float flangeTop,
            float flangeBottom, float angle)
        {
            float outer = L.Outer;
            Quaternion rotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);

            float webMid = outer - ((L.WebIn + L.WebOut) * 0.5f);
            float webDepth = GirderWebDepth - UnderGap;
            b.Box(SubFrame,
                Polar(webMid, angle) + (Vector3.up * (top - UnderGap - (webDepth * 0.5f))),
                rotation, new Vector3((L.WebIn - L.WebOut) + 0.003f, webDepth, 0.014f));

            float flMid = outer - ((L.FlangeIn + L.FlangeOut) * 0.5f);
            b.Box(SubFrame,
                Polar(flMid, angle) + (Vector3.up * ((flangeTop + flangeBottom) * 0.5f)),
                rotation,
                new Vector3(L.FlangeIn - L.FlangeOut, (flangeTop - flangeBottom) + 0.002f, 0.014f));
        }

        /// <summary>
        /// One round cable conduit from the hub drum to the girder web. Both ends
        /// run into solid walls and carry a gland ring; hanger straps hold it to
        /// the deck at an even pitch. Nothing floats.
        /// </summary>
        private static void AddCableRun(Builder b, Layout L, float top, float angle)
        {
            float outer = L.Outer;
            float r0 = L.HubOuter - 0.012f;
            float r1 = outer - L.WebIn + 0.012f;
            if (r1 - r0 < 0.40f)
            {
                return;
            }

            const float radius = 0.018f;
            float y = top - 0.052f;
            Vector3 axis = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Quaternion rotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
            float mid = (r0 + r1) * 0.5f;

            b.Prism(SubFrame, Polar(mid, angle) + (Vector3.up * y), axis, radius, radius,
                r1 - r0, 12, true);

            // Gland rings where the conduit enters the hub and the girder.
            b.Prism(SubFrame, Polar(L.HubOuter + 0.012f, angle) + (Vector3.up * y), axis,
                radius + 0.006f, radius + 0.006f, 0.024f, 12, true);
            b.Prism(SubFrame, Polar(outer - L.WebIn - 0.012f, angle) + (Vector3.up * y), axis,
                radius + 0.006f, radius + 0.006f, 0.024f, 12, true);

            // Hanger straps: a sleeve round the conduit, a stem up to the deck.
            float span = (outer - L.WebIn - 0.10f) - (L.HubOuter + 0.10f);
            int count = Mathf.Max(2, Mathf.RoundToInt(span / 0.42f) + 1);
            float stemTop = top - UnderGap;
            float stemHeight = stemTop - (y + radius);
            for (int i = 0; i < count; i++)
            {
                float r = Mathf.Lerp(L.HubOuter + 0.10f, outer - L.WebIn - 0.10f, i / (float)(count - 1));
                b.Prism(SubFrame, Polar(r, angle) + (Vector3.up * y), axis,
                    radius + 0.004f, radius + 0.004f, 0.026f, 12, true);
                b.Box(SubFrame,
                    Polar(r, angle) + (Vector3.up * (y + radius + (stemHeight * 0.5f))),
                    rotation, new Vector3(0.026f, stemHeight + 0.004f, 0.012f));
            }
        }

        // ─── Bolts ─────────────────────────────────────────────────────────

        private static void BuildBolts(Builder b, FloorShape s, Layout L, List<Vector2> cutPath,
            List<Vector2> trimLoop)
        {
            float outer = L.Outer;
            float top = -s.Thickness;

            // Trim screws: flush round heads on the flat crown, evenly spaced along the
            // whole loop, kept clear of the two mitred corners at the hatch mouth.
            var closed = new List<Vector2>(trimLoop) { trimLoop[0] };
            float loopLength = PathLength(closed);
            int count = Mathf.Clamp(Mathf.RoundToInt(loopLength / 0.30f), 12, 160);
            float cornerKeep = 0.07f;
            float lowerCorner = ArcLengthTo(closed, MouthCornerIndex(trimLoop, s));
            for (int i = 0; i < count; i++)
            {
                float d = (i + 0.5f) * (loopLength / count);
                if (d < cornerKeep || Mathf.Abs(d - lowerCorner) < cornerKeep
                    || Mathf.Abs(d - loopLength) < cornerKeep)
                {
                    continue;
                }

                if (!SampleByLength(closed, d, out Vector2 p, out Vector2 left))
                {
                    continue;
                }

                Vector2 q = p + (left * 0.028f);
                // Countersunk, not a button head. Seen along the deck, a 3.3 mm
                // proud head hides ~37 mm of the 50 mm crown behind it, so the rim
                // reads as a dashed line that shimmers as the camera moves. A head
                // 0.4 mm proud keeps the row visible from above and leaves the
                // silhouette clean.
                const float headHeight = 0.0016f;
                const float headProud = 0.0004f;
                b.RoundHead(SubBolt,
                    new Vector3(q.x, TrimHeight - (headHeight * 0.5f) + headProud, q.y),
                    Vector3.up, 0.0085f, headHeight);
            }

            // Coaming bolts: hex heads on the coaming's underside, along the cut.
            float cutLength = PathLength(cutPath);
            float coamingBottom = top - CoamingPlate;
            int underCount = Mathf.Clamp(Mathf.RoundToInt(cutLength / 0.30f), 6, 40);
            for (int i = 0; i < underCount; i++)
            {
                float t = (i + 0.5f) / underCount;
                if (!SampleByLength(cutPath, t * cutLength, out Vector2 p, out Vector2 left))
                {
                    continue;
                }

                Vector2 q = p + (left * 0.030f);
                if (q.magnitude > outer - 0.025f)
                {
                    continue;
                }

                b.Bolt(SubBolt, new Vector3(q.x, coamingBottom - 0.0022f, q.y), Vector3.down,
                    0.0085f, 0.0050f);
            }

            // Girder flange bolts: one row on the outer part of the bottom flange.
            float beamBottom = top - UnderGap - BeamWebDepth - BeamFlangeThickness + 0.002f;
            float flangeBottom = beamBottom + 0.001f - 0.018f;
            float rowR = outer - ((L.FlangeIn + L.FlangeOut) * 0.5f) + (L.Scale * 0.040f);
            // The row starts clear of the girder's end face: on the chord, the angle
            // where the chord crosses the bolt circle (not the flange-inner one).
            float rowStart = L.GirderChord
                ? Mathf.Asin(Mathf.Clamp(L.GirderCut / Mathf.Max(0.05f, rowR), 0f, 0.98f))
                : L.GirderStart;
            float a0 = rowStart + (L.GirderChord ? 0.06f : 0.10f);
            float a1 = (2f * Mathf.PI) - a0;
            int girderCount = Mathf.Max(0, Mathf.RoundToInt(((a1 - a0) * rowR) / 0.40f));
            for (int i = 0; i <= girderCount; i++)
            {
                float a = girderCount == 0 ? (a0 + a1) * 0.5f : Mathf.Lerp(a0, a1, i / (float)girderCount);
                b.Bolt(SubBolt, Polar(rowR, a) + (Vector3.up * (flangeBottom - 0.0022f)),
                    Vector3.down, 0.0090f, 0.0050f);
            }

            // Girder end plates: three bolts on each flange plate (radial ends only —
            // a chord end is buried in the coaming and has no plate to bolt).
            for (int side = -1; side <= 1 && !L.Compact && !L.GirderChord; side += 2)
            {
                float angle = side < 0 ? L.GirderStart : (2f * Mathf.PI) - L.GirderStart;
                for (int i = -1; i <= 1; i++)
                {
                    float r = outer - ((L.FlangeIn + L.FlangeOut) * 0.5f) + (i * 0.050f * L.Scale);
                    b.Bolt(SubBolt, Polar(r, angle) + (Vector3.up * (flangeBottom - 0.0022f)),
                        Vector3.down, 0.0085f, 0.0050f);
                }
            }

            // Hub cover bolts and the drain plug (heads down, on the recessed cover).
            float hubBottom = beamBottom - 0.002f;
            float coverY0 = hubBottom + 0.016f;
            for (int i = 0; i < 8; i++)
            {
                float a = (2f * Mathf.PI * (i + 0.5f)) / 8f;
                b.Bolt(SubBolt, Polar(L.HubInner * 0.74f, a) + (Vector3.up * (coverY0 - 0.0022f)),
                    Vector3.down, 0.0075f * (L.HubOuter / 0.175f), 0.0045f);
            }

            b.Bolt(SubBolt, new Vector3(0f, coverY0 - 0.016f - 0.0030f, 0f), Vector3.down,
                0.0120f * (L.HubOuter / 0.175f), 0.0060f);
        }

        /// <summary>Index of the loop vertex where the outer arc ends (the lower mouth corner).</summary>
        private static int MouthCornerIndex(List<Vector2> loop, FloorShape s)
        {
            float ro = s.OuterRadius - TrimInset;
            int best = 0;
            for (int i = 1; i < loop.Count; i++)
            {
                // The arc points sit at radius ro; the first slot point is the first one off it.
                if (Mathf.Abs(loop[i].magnitude - ro) > 1e-4f)
                {
                    return Mathf.Max(0, i - 1);
                }

                best = i;
            }

            return best;
        }

        private static float ArcLengthTo(List<Vector2> path, int index)
        {
            float length = 0f;
            for (int i = 0; i < Mathf.Min(index, path.Count - 1); i++)
            {
                length += Vector2.Distance(path[i], path[i + 1]);
            }

            return length;
        }

        // ─── Mass and centre of mass ───────────────────────────────────────

        /// <summary>Mass of the plate from the same features the mesh builds.</summary>
        public static double EstimateMassKg(float radius, float holeRadius)
        {
            var shape = new FloorShape(radius, holeRadius);
            Layout layout = Layout.Compute(shape);
            float outer = shape.OuterRadius;
            float area = (Mathf.PI * outer * outer) - shape.CutArea;
            double deck = area * DeckKgPerM2;

            double trim = (2d * Mathf.PI * outer) * TrimKgPerMeter;
            double hatch = ((Mathf.PI * shape.HoleRadius) + (2f * shape.SlotLength)) * HatchTrimKgPerMeter;
            double rimLip = (2d * Mathf.PI * outer) * RimLipKgPerMeter;
            double hatchFlange =
                ((Mathf.PI * shape.HoleRadius) + (2f * shape.SlotLength)) * HatchFlangeKgPerMeter;
            double beams = 0d;
            float beamLength = Mathf.Max(0f, outer - 0.28f);
            beams += layout.BeamAngles.Count * beamLength * (BeamKgPerMeter + BeamFlangeKgPerMeter);

            // Hub drum, ties, conduit, brackets, bolts: same lump as before.
            beams += (layout.BeamAngles.Count * BracketKg) + 32d + 6d;
            return deck + trim + hatch + rimLip + hatchFlange + beams;
        }

        /// <summary>
        /// X of the plate's mass centre in the part frame. The hatch is at +X, so
        /// the centre sits at -X; a disc with no hatch would be 0.
        /// </summary>
        public static float CenterRadius(float radius, float holeRadius)
        {
            var shape = new FloorShape(radius, holeRadius);
            float outer = shape.OuterRadius;
            float h = shape.HoleRadius;
            float c = shape.HoleCenterRadius;
            float plateArea = (Mathf.PI * outer * outer) - shape.CutArea;
            if (plateArea < 1e-4f)
            {
                return 0f;
            }

            float halfCircle = 0.5f * Mathf.PI * h * h;
            float rect = 2f * h * shape.SlotLength;
            float cutArea = Mathf.Max(1e-6f, halfCircle + rect);
            float cutX = ((halfCircle * (c - (4f * h / (3f * Mathf.PI)))) + (rect * (c + outer) * 0.5f))
                / cutArea;
            return -(cutArea * cutX) / plateArea;
        }

        // ─── Helpers ───────────────────────────────────────────────────────

        private static Vector3 Polar(float radius, float angle)
        {
            return new Vector3(radius * Mathf.Cos(angle), 0f, radius * Mathf.Sin(angle));
        }

        private static Vector2 Polar2(float radius, float angle)
        {
            return new Vector2(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle));
        }

        private static float PathLength(List<Vector2> path)
        {
            float length = 0f;
            for (int i = 0; i < path.Count - 1; i++)
            {
                length += Vector2.Distance(path[i], path[i + 1]);
            }

            return length;
        }

        /// <summary>Point at a distance along a path and the unit vector to its left (the deck side).</summary>
        private static bool SampleByLength(List<Vector2> path, float distance,
            out Vector2 point, out Vector2 left)
        {
            point = path.Count > 0 ? path[0] : Vector2.zero;
            left = Vector2.zero;
            if (path.Count < 2)
            {
                return false;
            }

            float walked = 0f;
            for (int i = 0; i < path.Count - 1; i++)
            {
                Vector2 a = path[i];
                Vector2 b = path[i + 1];
                float segment = Vector2.Distance(a, b);
                if (walked + segment >= distance)
                {
                    float t = segment > 1e-6f ? (distance - walked) / segment : 0f;
                    point = Vector2.Lerp(a, b, t);
                    Vector2 tangent = (b - a).normalized;
                    left = new Vector2(-tangent.y, tangent.x);
                    return true;
                }

                walked += segment;
            }

            point = path[path.Count - 1];
            Vector2 last = (path[path.Count - 1] - path[path.Count - 2]).normalized;
            left = new Vector2(-last.y, last.x);
            return true;
        }

        // ─── Builder ───────────────────────────────────────────────────────

        private sealed class Builder
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int>[] Triangles =
            {
                new List<int>(), new List<int>(), new List<int>(), new List<int>(),
            };

            public void Reset()
            {
                Vertices.Clear();
                Normals.Clear();
                Uvs.Clear();
                for (int i = 0; i < Triangles.Length; i++)
                {
                    Triangles[i].Clear();
                }
            }

            private int Add(Vector3 position, Vector3 normal, Vector2 uv)
            {
                Vertices.Add(position);
                Normals.Add(normal);
                Uvs.Add(uv);
                return Vertices.Count - 1;
            }

            private void Tri(int sub, int a, int b, int c)
            {
                Triangles[sub].Add(a);
                Triangles[sub].Add(b);
                Triangles[sub].Add(c);
            }

            private Vector2 Planar(Vector3 p, float tile)
            {
                return new Vector2(p.x / tile, p.z / tile);
            }

            /// <summary>Triangle with the winding fixed against an explicit normal.</summary>
            public void FlatTriangle(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 normal, float tile)
            {
                Vector3 cross = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(cross, normal) < 0f)
                {
                    Vector3 swap = b;
                    b = c;
                    c = swap;
                }

                int ia = Add(a, normal, Planar(a, tile));
                int ib = Add(b, normal, Planar(b, tile));
                int ic = Add(c, normal, Planar(c, tile));
                Tri(sub, ia, ib, ic);
            }

            public void FlatQuad(int sub, Vector2 a, Vector2 b, Vector2 c, Vector2 d,
                float y, bool up, float tile)
            {
                Vector3 normal = up ? Vector3.up : Vector3.down;
                Vector3 pa = new Vector3(a.x, y, a.y);
                Vector3 pb = new Vector3(b.x, y, b.y);
                Vector3 pc = new Vector3(c.x, y, c.y);
                Vector3 pd = new Vector3(d.x, y, d.y);
                FlatTriangle(sub, pa, pb, pc, normal, tile);
                FlatTriangle(sub, pa, pc, pd, normal, tile);
            }

            /// <summary>Vertical wall between two boundary points.</summary>
            public void Wall(int sub, Vector2 a, Vector2 b, float y0, float y1, Vector3 normal)
            {
                Vector3 pa0 = new Vector3(a.x, y0, a.y);
                Vector3 pb0 = new Vector3(b.x, y0, b.y);
                Vector3 pb1 = new Vector3(b.x, y1, b.y);
                Vector3 pa1 = new Vector3(a.x, y1, a.y);
                AddQuadAuto(sub, pa0, pb0, pb1, pa1, normal, normal);
            }

            /// <summary>Horizontal polygon filled by ear clipping.</summary>
            public void Polygon(int sub, List<Vector2> boundary, float y, bool up, float tile)
            {
                if (boundary == null || boundary.Count < 3)
                {
                    return;
                }

                var raw = new List<Vector2>(boundary);
                EnsureCounterClockwise(raw);
                // Drop collinear and duplicate boundary points first: the slot
                // sides carry several of them and they would only become invalid
                // ears later. The flat face is unchanged (planar UV, one normal).
                var points = new List<Vector2>(raw.Count);
                for (int i = 0; i < raw.Count; i++)
                {
                    Vector2 before = raw[(i - 1 + raw.Count) % raw.Count];
                    Vector2 here = raw[i];
                    Vector2 after = raw[(i + 1) % raw.Count];
                    if ((here - before).sqrMagnitude <= 1e-12f
                        || Mathf.Abs(Cross(here - before, after - here)) <= 1e-9f)
                    {
                        continue;
                    }

                    points.Add(here);
                }

                int count = points.Count;
                if (count < 3)
                {
                    return;
                }

                Vector3 normal = up ? Vector3.up : Vector3.down;
                if (count == 3)
                {
                    FlatTriangle(sub, new Vector3(points[0].x, y, points[0].y),
                        new Vector3(points[1].x, y, points[1].y),
                        new Vector3(points[2].x, y, points[2].y), normal, tile);
                    return;
                }

                // Linked-list ear clipping. The old restart-from-zero scan walked
                // every remaining vertex for every candidate, which cost tens of
                // milliseconds on the floor outline (every hatch-size step rebuilt
                // the mesh). Now the cursor follows the clipped ear's neighbour and
                // an ear test only looks at reflex vertices.
                var prev = new int[count];
                var next = new int[count];
                var reflex = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    prev[i] = i == 0 ? count - 1 : i - 1;
                    next[i] = i == count - 1 ? 0 : i + 1;
                }

                for (int i = 0; i < count; i++)
                {
                    reflex[i] = Cross(points[i] - points[prev[i]], points[next[i]] - points[i]) < -1e-9f;
                }

                int remaining = count;
                int cursor = 0;
                int guard = 0;
                int limit = Mathf.Max(64, count * count);
                while (remaining > 3 && guard++ < limit)
                {
                    bool clipped = false;
                    int candidate = cursor;
                    for (int scanned = 0; scanned < remaining; scanned++)
                    {
                        int i1 = candidate;
                        int i0 = prev[i1];
                        int i2 = next[i1];
                        candidate = i2;
                        Vector2 a = points[i0];
                        Vector2 b = points[i1];
                        Vector2 c = points[i2];
                        float cross = Cross(b - a, c - b);

                        if (Mathf.Abs(cross) <= 1e-9f)
                        {
                            next[i0] = i2;
                            prev[i2] = i0;
                            remaining--;
                            if (remaining > 2)
                            {
                                reflex[i0] = Cross(points[i0] - points[prev[i0]],
                                    points[next[i0]] - points[i0]) < -1e-9f;
                                reflex[i2] = Cross(points[i2] - points[prev[i2]],
                                    points[next[i2]] - points[i2]) < -1e-9f;
                            }
                            cursor = i0;
                            clipped = true;
                            break;
                        }

                        if (cross < 0f)
                        {
                            continue;
                        }

                        bool ear = true;
                        for (int j = next[i2]; j != i0; j = next[j])
                        {
                            if (reflex[j] && PointInTriangle(points[j], a, b, c))
                            {
                                ear = false;
                                break;
                            }
                        }

                        if (!ear)
                        {
                            continue;
                        }

                        FlatTriangle(sub, new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y),
                            new Vector3(c.x, y, c.y), normal, tile);
                        next[i0] = i2;
                        prev[i2] = i0;
                        remaining--;
                        if (remaining > 2)
                        {
                            reflex[i0] = Cross(points[i0] - points[prev[i0]],
                                points[next[i0]] - points[i0]) < -1e-9f;
                            reflex[i2] = Cross(points[i2] - points[prev[i2]],
                                points[next[i2]] - points[i2]) < -1e-9f;
                        }
                        cursor = i0;
                        clipped = true;
                        break;
                    }

                    if (!clipped)
                    {
                        break;
                    }
                }

                if (remaining == 3)
                {
                    int i0 = cursor;
                    int i1 = next[i0];
                    int i2 = next[i1];
                    Vector2 a = points[i0];
                    Vector2 b = points[i1];
                    Vector2 c = points[i2];
                    FlatTriangle(sub, new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y),
                        new Vector3(c.x, y, c.y), normal, tile);
                }
                else if (remaining > 3)
                {
                    int first = cursor;
                    Vector2 a = points[first];
                    int index = next[first];
                    while (next[index] != first)
                    {
                        int after = next[index];
                        Vector2 b = points[index];
                        Vector2 c = points[after];
                        FlatTriangle(sub, new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y),
                            new Vector3(c.x, y, c.y), normal, tile);
                        index = after;
                    }
                }
            }

            /// <summary>
            /// Sweep a closed profile along a path. The profile is (lateral, up);
            /// lateral is the LEFT of travel in plan (the deck side for a CCW outline).
            /// The profile winding is detected and corrected, so a caller cannot
            /// produce an inside-out solid. A closed path is mitred at its corners;
            /// an open path can be capped. maxRadius &gt; 0 pulls every vertex back
            /// onto that circle (a bar that must end flush with the rim).
            /// </summary>
            public void Sweep(int sub, List<Vector2> path2D, Vector2[] profileIn, bool closed,
                bool caps, float maxRadius)
            {
                int n = path2D.Count;
                if (n < 2 || profileIn == null || profileIn.Length < 3)
                {
                    return;
                }

                Vector2[] profile = OrientClockwise(profileIn);
                int pc = profile.Length;
                var ring = new Vector3[n][];
                var tangents = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    Vector2 prev = closed ? path2D[(i - 1 + n) % n] : path2D[Mathf.Max(0, i - 1)];
                    Vector2 next = closed ? path2D[(i + 1) % n] : path2D[Mathf.Min(n - 1, i + 1)];
                    Vector2 here = path2D[i];
                    Vector2 tp = (here - prev).sqrMagnitude > 1e-12f ? (here - prev).normalized : (next - here).normalized;
                    Vector2 tn = (next - here).sqrMagnitude > 1e-12f ? (next - here).normalized : tp;
                    Vector2 m = tp + tn;
                    m = m.sqrMagnitude > 1e-8f ? m.normalized : tn;
                    float miter = Mathf.Clamp(1f / Mathf.Max(0.5f, (m.x * tn.x) + (m.y * tn.y)), 1f, 1.7f);
                    Vector3 lateral = new Vector3(-m.y, 0f, m.x);
                    tangents[i] = new Vector3(m.x, 0f, m.y);
                    ring[i] = new Vector3[pc];
                    for (int k = 0; k < pc; k++)
                    {
                        Vector3 p = new Vector3(here.x, 0f, here.y)
                            + (lateral * (profile[k].x * miter)) + (Vector3.up * profile[k].y);
                        if (maxRadius > 0f)
                        {
                            float r = Mathf.Sqrt((p.x * p.x) + (p.z * p.z));
                            if (r > maxRadius && r > 1e-6f)
                            {
                                float f = maxRadius / r;
                                p = new Vector3(p.x * f, p.y, p.z * f);
                            }
                        }

                        ring[i][k] = p;
                    }
                }

                int segments = closed ? n : n - 1;
                for (int i = 0; i < segments; i++)
                {
                    int j = (i + 1) % n;
                    Vector3 lateralMid = new Vector3(-(tangents[i].z + tangents[j].z), 0f,
                        tangents[i].x + tangents[j].x).normalized;
                    for (int k = 0; k < pc; k++)
                    {
                        int k2 = (k + 1) % pc;
                        Vector2 e = profile[k2] - profile[k];
                        // Outward normal of an edge of a clockwise (lateral, up) profile.
                        Vector3 normal = (lateralMid * -e.y) + (Vector3.up * e.x);
                        AddQuadAuto(sub, ring[i][k], ring[i][k2], ring[j][k2], ring[j][k], normal, normal);
                    }
                }

                if (caps && !closed)
                {
                    AddProfileCap(sub, ring[0], -tangents[0]);
                    AddProfileCap(sub, ring[n - 1], tangents[n - 1]);
                }
            }

            private static Vector2[] OrientClockwise(Vector2[] profile)
            {
                float area = 0f;
                for (int i = 0; i < profile.Length; i++)
                {
                    Vector2 a = profile[i];
                    Vector2 b = profile[(i + 1) % profile.Length];
                    area += (a.x * b.y) - (b.x * a.y);
                }

                if (area <= 0f)
                {
                    return profile;
                }

                var reversed = new Vector2[profile.Length];
                for (int i = 0; i < profile.Length; i++)
                {
                    reversed[i] = profile[profile.Length - 1 - i];
                }

                return reversed;
            }

            private void AddProfileCap(int sub, Vector3[] ring, Vector3 normal)
            {
                Vector3 centroid = Vector3.zero;
                for (int i = 0; i < ring.Length; i++)
                {
                    centroid += ring[i];
                }

                centroid /= ring.Length;
                Vector3 n = normal.normalized;
                for (int i = 0; i < ring.Length; i++)
                {
                    FlatTriangle(sub, centroid, ring[i], ring[(i + 1) % ring.Length], n, TextureTile);
                }
            }

            private void AddQuadAuto(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                Vector3 hintNormal, Vector3 outward)
            {
                Vector3 normal = hintNormal.sqrMagnitude > 1e-12f
                    ? hintNormal.normalized
                    : outward.normalized;
                if (normal.sqrMagnitude < 1e-8f)
                {
                    normal = Vector3.up;
                }

                // The explicit normal is the lighting/winding contract: the quad is
                // flipped when its winding disagrees, so no face is ever inside out.
                Vector3 cross = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(cross, normal) < 0f)
                {
                    Vector3 swap = b;
                    b = d;
                    d = swap;
                }

                int ia = Add(a, normal, Planar(a, TextureTile));
                int ib = Add(b, normal, Planar(b, TextureTile));
                int ic = Add(c, normal, Planar(c, TextureTile));
                int id = Add(d, normal, Planar(d, TextureTile));
                Tri(sub, ia, ib, ic);
                Tri(sub, ia, ic, id);
            }

            /// <summary>Quad with per-vertex normals (round parts); winding follows their average.</summary>
            private void AddSmoothQuad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
            {
                Vector3 avg = na + nb + nc + nd;
                Vector3 cross = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(cross, avg) < 0f)
                {
                    Vector3 swap = b;
                    b = d;
                    d = swap;
                    swap = nb;
                    nb = nd;
                    nd = swap;
                }

                int ia = Add(a, na, Planar(a, TextureTile));
                int ib = Add(b, nb, Planar(b, TextureTile));
                int ic = Add(c, nc, Planar(c, TextureTile));
                int id = Add(d, nd, Planar(d, TextureTile));
                Tri(sub, ia, ib, ic);
                Tri(sub, ia, ic, id);
            }

            /// <summary>Annular sector solid (deck, beams, girder).</summary>
            public void SectorSolid(int sub, float r0, float r1, float a0, float a1,
                float y0, float y1, int segments, bool caps)
            {
                segments = Mathf.Max(1, segments);
                for (int i = 0; i < segments; i++)
                {
                    float aa = Mathf.Lerp(a0, a1, i / (float)segments);
                    float ab = Mathf.Lerp(a0, a1, (i + 1) / (float)segments);
                    Vector2 pa0 = Polar2(r0, aa);
                    Vector2 pb0 = Polar2(r1, aa);
                    Vector2 pb1 = Polar2(r1, ab);
                    Vector2 pa1 = Polar2(r0, ab);

                    FlatQuad(sub, pa0, pb0, pb1, pa1, y1, true, TextureTile);
                    FlatQuad(sub, pa0, pb0, pb1, pa1, y0, false, TextureTile);

                    Vector3 nOut = new Vector3(Mathf.Cos((aa + ab) * 0.5f), 0f,
                        Mathf.Sin((aa + ab) * 0.5f));
                    Wall(sub, Polar2(r1, aa), Polar2(r1, ab), y0, y1, nOut);
                    if (r0 > 0.0015f)
                    {
                        Wall(sub, Polar2(r0, aa), Polar2(r0, ab), y0, y1, -nOut);
                    }

                    if (caps && i == 0)
                    {
                        Wall(sub, Polar2(r0, aa), Polar2(r1, aa), y0, y1,
                            new Vector3(Mathf.Sin(aa), 0f, -Mathf.Cos(aa)));
                    }

                    if (caps && i == segments - 1)
                    {
                        Wall(sub, Polar2(r0, ab), Polar2(r1, ab), y0, y1,
                            new Vector3(-Mathf.Sin(ab), 0f, Mathf.Cos(ab)));
                    }
                }
            }

            /// <summary>
            /// Annular band (r0…r1) closed on the +X side by two straight chords at
            /// |z| = cut, so both end faces are PLANES parallel to a wall that runs
            /// along X — a beam dying square into that wall. The ends are solid
            /// (closed by the band's own walls), so no cap plate is needed.
            /// A radial <see cref="SectorSolid"/> cannot do this: a radial face is a
            /// line through the ring axis, so against a straight wall it can only
            /// meet at a point and always leaves a tapering wedge of open air.
            /// </summary>
            public void BandSolid(int sub, float r0, float r1, float cut, float y0, float y1,
                int segments)
            {
                if (r1 <= r0 + 0.002f)
                {
                    return;
                }

                cut = Mathf.Clamp(cut, 0.002f, r0 - 0.004f);
                float aIn = Mathf.Asin(cut / r0);
                float aOut = Mathf.Asin(cut / r1);
                float xIn = Mathf.Sqrt(Mathf.Max(0f, (r0 * r0) - (cut * cut)));
                float xOut = Mathf.Sqrt(Mathf.Max(0f, (r1 * r1) - (cut * cut)));
                segments = Mathf.Max(6, segments);

                var pts = new List<Vector2>((3 * segments) + 4);
                // Outer arc, the long way round: +cut → π → -cut.
                float from = aOut;
                float to = (2f * Mathf.PI) - aOut;
                for (int i = 0; i <= segments; i++)
                {
                    pts.Add(Polar2(r1, Mathf.Lerp(from, to, i / (float)segments)));
                }

                // Lower chord: outer circle → inner circle at z = -cut.
                pts.Add(new Vector2(xIn, -cut));

                // Inner arc, the long way back through −π, ending at +cut.
                float iFrom = -aIn;
                float iTo = -((2f * Mathf.PI) - aIn);
                for (int i = 1; i < segments; i++)
                {
                    pts.Add(Polar2(r0, Mathf.Lerp(iFrom, iTo, i / (float)segments)));
                }

                EnsureCounterClockwise(pts);
                BandFace(sub, pts, segments, y1, true);
                BandFace(sub, pts, segments, y0, false);
                for (int i = 0; i < pts.Count; i++)
                {
                    Vector2 a = pts[i];
                    Vector2 b = pts[(i + 1) % pts.Count];
                    Vector2 e = b - a;
                    float len = e.magnitude;
                    if (len < 1e-5f)
                    {
                        continue;
                    }

                    Wall(sub, a, b, y0, y1, new Vector3(e.y / len, 0f, -e.x / len));
                }
            }

            /// <summary>
            /// Fill a <see cref="BandSolid"/> face: a clean quad strip between the
            /// outer arc (points 0..segments) and the inner arc (points
            /// 2·segments..segments+1 in reverse). Both chains are monotonic in
            /// angle around the ring, so zipping them by angle triangulates the
            /// band in O(n) — the old generic ear clip on this ~300–600-point
            /// outline was the bulk of every M-07 mesh rebuild.
            /// </summary>
            private void BandFace(int sub, List<Vector2> pts, int segments, float y, bool up)
            {
                Vector3 normal = up ? Vector3.up : Vector3.down;
                int i = 0;      // outer chain: 0 (upper) → segments (lower)
                int j = 0;      // inner chain: 2·segments (upper) → segments + 1 (lower)
                int innerLast = segments - 1;
                while (i < segments || j < innerLast)
                {
                    bool takeOuter;
                    if (i >= segments)
                    {
                        takeOuter = false;
                    }
                    else if (j >= innerLast)
                    {
                        takeOuter = true;
                    }
                    else
                    {
                        float nextOuter = AngleOf(pts[i + 1]);
                        float nextInner = AngleOf(pts[2 * segments - (j + 1)]);
                        takeOuter = nextOuter <= nextInner;
                    }

                    if (takeOuter)
                    {
                        Vector2 a = pts[i];
                        Vector2 b = pts[i + 1];
                        Vector2 c = pts[2 * segments - j];
                        FlatTriangle(sub, new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y),
                            new Vector3(c.x, y, c.y), normal, TextureTile);
                        i++;
                    }
                    else
                    {
                        Vector2 a = pts[2 * segments - j];
                        Vector2 b = pts[2 * segments - (j + 1)];
                        Vector2 c = pts[i];
                        FlatTriangle(sub, new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y),
                            new Vector3(c.x, y, c.y), normal, TextureTile);
                        j++;
                    }
                }
            }

            private static float AngleOf(Vector2 p)
            {
                float angle = Mathf.Atan2(p.y, p.x);
                return angle < 0f ? angle + (2f * Mathf.PI) : angle;
            }

            public void Box(int sub, Vector3 center, Quaternion rotation, Vector3 size)
            {
                Vector3 ex = rotation * new Vector3(size.x * 0.5f, 0f, 0f);
                Vector3 ey = rotation * new Vector3(0f, size.y * 0.5f, 0f);
                Vector3 ez = rotation * new Vector3(0f, 0f, size.z * 0.5f);

                Vector3 p000 = center - ex - ey - ez;
                Vector3 p001 = center - ex - ey + ez;
                Vector3 p010 = center - ex + ey - ez;
                Vector3 p011 = center - ex + ey + ez;
                Vector3 p100 = center + ex - ey - ez;
                Vector3 p101 = center + ex - ey + ez;
                Vector3 p110 = center + ex + ey - ez;
                Vector3 p111 = center + ex + ey + ez;

                Vector3 nx = rotation * Vector3.right;
                Vector3 ny = rotation * Vector3.up;
                Vector3 nz = rotation * Vector3.forward;
                AddQuadAuto(sub, p100, p101, p111, p110, nx, nx);
                AddQuadAuto(sub, p000, p010, p011, p001, -nx, -nx);
                AddQuadAuto(sub, p010, p110, p111, p011, ny, ny);
                AddQuadAuto(sub, p000, p001, p101, p100, -ny, -ny);
                AddQuadAuto(sub, p001, p011, p111, p101, nz, nz);
                AddQuadAuto(sub, p000, p100, p110, p010, -nz, -nz);
            }

            /// <summary>Hex bolt head along an arbitrary axis (flat-shaded).</summary>
            public void Bolt(int sub, Vector3 center, Vector3 axis, float radius, float height)
            {
                Prism(sub, center, axis, radius, radius, height, 6, false);
            }

            /// <summary>Low round screw head: a 12-sided frustum with smooth sides.</summary>
            public void RoundHead(int sub, Vector3 center, Vector3 axis, float radius, float height)
            {
                Prism(sub, center, axis, radius, radius * 0.72f, height, 12, true);
            }

            /// <summary>
            /// Closed prism/frustum along an axis, centred on 'center'. The base
            /// (radius rBase) is at the -axis end, the top (rTop) at the +axis end.
            /// </summary>
            public void Prism(int sub, Vector3 center, Vector3 axis, float rBase, float rTop,
                float length, int sides, bool smooth)
            {
                axis.Normalize();
                Vector3 reference = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.9f
                    ? Vector3.right
                    : Vector3.up;
                Vector3 right = Vector3.Cross(reference, axis).normalized;
                Vector3 up = Vector3.Cross(axis, right).normalized;
                Vector3 h = axis * (length * 0.5f);

                var bottom = new Vector3[sides];
                var topRing = new Vector3[sides];
                var radial = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float angle = 2f * Mathf.PI * i / sides;
                    radial[i] = (right * Mathf.Cos(angle)) + (up * Mathf.Sin(angle));
                    bottom[i] = center - h + (radial[i] * rBase);
                    topRing[i] = center + h + (radial[i] * rTop);
                }

                float slope = rBase - rTop;
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    Vector3 ni = ((radial[i] * length) + (axis * slope)).normalized;
                    Vector3 nj = ((radial[j] * length) + (axis * slope)).normalized;
                    if (smooth)
                    {
                        AddSmoothQuad(sub, bottom[i], bottom[j], topRing[j], topRing[i], ni, nj, nj, ni);
                    }
                    else
                    {
                        Vector3 face = (((radial[i] + radial[j]) * 0.5f) * length + (axis * slope)).normalized;
                        AddQuadAuto(sub, bottom[i], bottom[j], topRing[j], topRing[i], face, face);
                    }
                }

                Vector3 centroidBottom = center - h;
                Vector3 centroidTop = center + h;
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    FlatTriangle(sub, centroidBottom, bottom[j], bottom[i], -axis, TextureTile);
                    FlatTriangle(sub, centroidTop, topRing[i], topRing[j], axis, TextureTile);
                }
            }

            private static Vector2 Polar2(float radius, float angle)
            {
                return new Vector2(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle));
            }

            private static float Cross(Vector2 a, Vector2 b)
            {
                return (a.x * b.y) - (a.y * b.x);
            }

            private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
            {
                float d1 = Cross(b - a, p - a);
                float d2 = Cross(c - b, p - b);
                float d3 = Cross(a - c, p - c);
                bool negative = (d1 < -1e-7f) || (d2 < -1e-7f) || (d3 < -1e-7f);
                bool positive = (d1 > 1e-7f) || (d2 > 1e-7f) || (d3 > 1e-7f);
                return !(negative && positive);
            }
        }
    }
}
