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
                : Mathf.Clamp(Mathf.CeilToInt((2f * Mathf.PI * Radius) / 0.075f), 48, 256);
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
    /// Procedural M-07 circular floor plate. One welded aluminium tray with:
    ///  * a continuous satin deck and underside with a coin-grip texture;
    ///  * a rounded trim swept along the outer rim and around the keyhole hatch;
    ///  * ochre safety paint on the hatch walls and a painted band on the deck;
    ///  * a rolled under-rim, a T-section ring girder, I-beam radials, a bolted
    ///    hub cover, a hatch under-flange, gussets, a conduit and bolts.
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

        /// <summary>Keep the painted stripe off the wall/glass at the hatch mouth.</summary>
        public const float SafetyEndMargin = 0.10f;

        /// <summary>Bottom rim bevel and the rolled under-lip it hands over to.</summary>
        private const float RimChamferRun = 0.028f;
        private const float RimChamferRise = 0.020f;
        private const float RimLipWidth = 0.038f;
        private const float RimLipThickness = 0.007f;

        /// <summary>Under-deck coaming return around the hatch (the from-below lip).</summary>
        private const float HatchFlangeWidth = 0.062f;
        private const float HatchFlangeThickness = 0.012f;

        /// <summary>Secondary I-beams under the tray.</summary>
        private const float BeamWebWidth = 0.046f;
        private const float BeamWebDepth = 0.080f;
        private const float BeamFlangeWidth = 0.092f;
        private const float BeamFlangeThickness = 0.016f;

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

        /// <summary>Fill an existing mesh (reused — HDRP dislikes destroyed meshes).</summary>
        public static void Fill(Mesh target, FloorShape shape)
        {
            if (target == null)
            {
                return;
            }

            var b = new Builder();
            List<Vector2> boundary = BuildBoundary(shape);
            List<Vector2> cutPath = BuildCutPath(shape, out List<Vector2> cutNormals);
            List<Vector2> outerPath = BuildOuterPath(shape, TrimInset);
            List<Vector2> outerWall = BuildOuterPath(shape, 0f);

            BuildDeck(b, shape, boundary);
            BuildDeckDetails(b, shape);
            BuildWalls(b, shape, cutPath, cutNormals, outerWall);
            BuildOuterRim(b, shape);
            BuildTrim(b, shape, cutPath, outerPath);
            BuildHatchFlange(b, shape, cutPath);
            BuildSafetyBand(b, cutPath, cutNormals);
            BuildFrame(b, shape);
            BuildBolts(b, shape, cutPath, cutNormals, outerPath);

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

            // Outer circle, going the long way around from +alpha to 2pi-alpha.
            int arcSeg = Mathf.Max(24, Mathf.CeilToInt(seg * (1f - (alpha / Mathf.PI))));
            float sweep = (2f * Mathf.PI) - (2f * alpha);
            for (int i = 0; i <= arcSeg; i++)
            {
                float a = alpha + (sweep * (i / (float)arcSeg));
                points.Add(new Vector2(Mathf.Cos(a) * outer, Mathf.Sin(a) * outer));
            }

            // Lower slot side: from the rim inward to the head tangent point.
            int slotSeg = Mathf.Clamp(Mathf.CeilToInt(s.SlotLength / 0.08f), 2, 12);
            for (int i = 1; i <= slotSeg; i++)
            {
                float x = Mathf.Lerp(mouthX, c, i / (float)slotSeg);
                points.Add(new Vector2(x, -h));
            }

            // Round head: from the lower tangent point around the far side to the upper one.
            int headSeg = Mathf.Clamp(Mathf.CeilToInt((Mathf.PI * h) / 0.045f), 16, 64);
            for (int i = 1; i <= headSeg; i++)
            {
                float a = -0.5f * Mathf.PI - (Mathf.PI * (i / (float)headSeg));
                points.Add(new Vector2(c + (Mathf.Cos(a) * h), Mathf.Sin(a) * h));
            }

            // Upper slot side back to the mouth; the last point would duplicate the
            // first boundary point, so stop one short.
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
        /// The outer circle only, from the upper mouth corner around the back.
        /// inset 0 is the deck edge (the outer wall); a small inset is the trim path.
        /// </summary>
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

        /// <summary>Inward normal of the outer arc at a point (toward the ring axis).</summary>
        private static Vector2 ArcInward(Vector2 point)
        {
            float r = point.magnitude;
            return r > 1e-6f ? -point / r : new Vector2(0f, -1f);
        }

        // ─── Deck, walls ───────────────────────────────────────────────────

        private static void BuildDeck(Builder b, FloorShape s, List<Vector2> boundary)
        {
            b.Polygon(SubDeck, boundary, 0f, true, TextureTile);
            // The underside is the same satin sheet, not a black painted back:
            // the dark I-beams then read against a lit tray from below.
            b.Polygon(SubDeck, boundary, -s.Thickness, false, TextureTile);
        }

        /// <summary>
        /// Panel joints and the central access cover. The joints are real
        /// geometry (thin dark strips), not painted lines: they catch the light
        /// and break the big flat disc without turning the deck into a texture.
        /// </summary>
        private static void BuildDeckDetails(Builder b, FloorShape s)
        {
            float outer = s.OuterRadius;
            float r0 = Mathf.Max(0.10f, outer * 0.10f);
            float r1 = outer - 0.09f;
            if (r1 > r0 + 0.06f)
            {
                const float halfWidth = 0.0035f;
                for (int i = 1; i <= 5; i++)
                {
                    float a = (2f * Mathf.PI * i) / 6f;
                    float h0 = halfWidth / Mathf.Max(0.05f, r0);
                    float h1 = halfWidth / Mathf.Max(0.05f, r1);
                    Vector2 p0 = Polar2(r0, a - h0);
                    Vector2 p1 = Polar2(r1, a - h1);
                    Vector2 p2 = Polar2(r1, a + h1);
                    Vector2 p3 = Polar2(r0, a + h0);
                    b.FlatQuad(SubFrame, p0, p1, p2, p3, 0.0015f, true, TextureTile);
                }
            }

            float cover = Mathf.Min(0.14f, outer * 0.18f);
            if (cover < 0.035f)
            {
                return;
            }

            b.SectorSolid(SubFrame, 0.001f, cover, 0f, 2f * Mathf.PI,
                0.0015f, 0.006f, 32, false);
            int coverBolts = 6;
            for (int i = 0; i < coverBolts; i++)
            {
                float a = (2f * Mathf.PI * i) / coverBolts;
                Vector3 point = Polar(cover * 0.74f, a) + (Vector3.up * 0.006f);
                b.Bolt(SubBolt, point, Vector3.up, 0.0075f, 0.0045f);
            }
        }

        private static void BuildWalls(Builder b, FloorShape s, List<Vector2> cutPath,
            List<Vector2> cutNormals, List<Vector2> outerPath)
        {
            // Outer wall: stops at the bottom bevel, hidden against the liner but
            // visible from below.
            float wallBottom = -(s.Thickness - RimChamferRise);
            for (int i = 0; i < outerPath.Count - 1; i++)
            {
                Vector2 a = outerPath[i];
                Vector2 c = outerPath[i + 1];
                float mid = Mathf.Atan2(a.y + c.y, a.x + c.x);
                var normal = new Vector3(Mathf.Cos(mid), 0f, Mathf.Sin(mid));
                b.Wall(SubFrame, a, c, 0f, wallBottom, normal);
            }

            // Cut walls: ochre safety paint, normals point into the opening.
            for (int i = 0; i < cutPath.Count - 1; i++)
            {
                Vector2 n = (cutNormals[i] + cutNormals[i + 1]).normalized;
                b.Wall(SubSafety, cutPath[i], cutPath[i + 1], 0f, -s.Thickness,
                    new Vector3(n.x, 0f, n.y));
            }
        }

        /// <summary>
        /// The tray's rolled edge: a bevel from the side wall to the bottom face
        /// and a thin under-lip. From below this is the first thing that catches
        /// a grazing light, instead of a razor-thin black sheet edge.
        /// </summary>
        private static void BuildOuterRim(Builder b, FloorShape s)
        {
            float outer = s.OuterRadius;
            float yTop = -(s.Thickness - RimChamferRise);
            float yBottom = -s.Thickness;

            // The mouth is a cut through the rim: the bevel and the under-lip
            // stop at its edges like the outer wall and the ring girder do.
            float mouth = s.MouthHalfAngle + 0.10f;
            float a0 = mouth;
            float a1 = (2f * Mathf.PI) - mouth;
            int seg = Mathf.Max(32, Mathf.CeilToInt(s.Segments * (1f - (mouth / Mathf.PI))));

            b.RingBand(SubFrame, outer, yTop, outer - RimChamferRun, yBottom, a0, a1, seg);

            // A thin flat flange under the rim: the rolled return of the tray.
            b.SectorSolid(SubFrame, outer - RimLipWidth, outer - 0.002f, a0, a1,
                yBottom - RimLipThickness, yBottom + 0.001f, seg, true);
        }

        // ─── Rounded trim ──────────────────────────────────────────────────

        private static void BuildTrim(Builder b, FloorShape s, List<Vector2> cutPath,
            List<Vector2> outerPath)
        {
            // Rounded low-profile bar: flat foot sunk 6 mm into the deck.
            var profile = new[]
            {
                new Vector2(-0.004f, -0.006f),
                new Vector2(-0.004f, 0.010f),
                new Vector2(0.004f, 0.019f),
                new Vector2(0.018f, TrimHeight),
                new Vector2(TrimWidth - 0.012f, TrimHeight),
                new Vector2(TrimWidth, 0.010f),
                new Vector2(TrimWidth, -0.006f),
            };

            b.SweepOpen(SubFrame, outerPath, profile, true);
            b.SweepOpen(SubFrame, cutPath, profile, true);
        }

        /// <summary>
        /// The coaming's return flange under the deck. The ochre hatch wall is
        /// 85 mm of bare edge; this 62 mm dark flange (with its own bolt row)
        /// closes that edge into a real welded frame, so from below the hatch
        /// reads as a framed opening rather than a cut hole.
        /// </summary>
        private static void BuildHatchFlange(Builder b, FloorShape s, List<Vector2> cutPath)
        {
            var profile = new[]
            {
                new Vector2(-0.006f, -s.Thickness - HatchFlangeThickness),
                new Vector2(HatchFlangeWidth, -s.Thickness - HatchFlangeThickness),
                new Vector2(HatchFlangeWidth, -s.Thickness + 0.001f),
                new Vector2(-0.006f, -s.Thickness + 0.001f),
            };

            b.SweepOpen(SubFrame, cutPath, profile, true);
        }

        /// <summary>
        /// Ochre painted stripe on the deck immediately outside the dark trim.
        /// The cut path's normals point INTO the opening, so the stripe is laid
        /// on the opposite side: it starts exactly at the trim edge (no deck
        /// sliver between them), sits almost flush (0.8 mm) and stops
        /// 0.10 m short of the wall at the mouth. Laid on the opening side it
        /// hung over the void — the yellow ribbon in mid-air.
        /// </summary>
        private static void BuildSafetyBand(Builder b, List<Vector2> path, List<Vector2> inward)
        {
            float total = 0f;
            for (int i = 0; i < path.Count - 1; i++)
            {
                total += Vector2.Distance(path[i], path[i + 1]);
            }

            float margin = Mathf.Min(SafetyEndMargin, total * 0.15f);
            float walked = 0f;
            for (int i = 0; i < path.Count - 1; i++)
            {
                float segment = Vector2.Distance(path[i], path[i + 1]);
                float mid = walked + (segment * 0.5f);
                if (mid > margin && mid < total - margin)
                {
                    Vector2 n0 = -inward[i];
                    Vector2 n1 = -inward[i + 1];
                    Vector2 a = path[i] + (n0 * SafetyInner);
                    Vector2 c = path[i + 1] + (n1 * SafetyInner);
                    Vector2 d = path[i + 1] + (n1 * SafetyOuter);
                    Vector2 e = path[i] + (n0 * SafetyOuter);
                    b.FlatQuad(SubSafety, a, c, d, e, 0.0008f, true, TextureTile);
                }

                walked += segment;
            }
        }

        // ─── Understructure ────────────────────────────────────────────────

        /// <summary>
        /// The understructure. A tray this size is a real welded assembly from
        /// below: a T-section ring girder at the wall, I-beam radials, a bolted
        /// hub cover, short ribs flanking the hatch, wall gussets, one cable
        /// conduit and its data plate. All of it is dark anodised steel against
        /// the satin underside, so the structure reads in a single light.
        /// </summary>
        private static void BuildFrame(Builder b, FloorShape s)
        {
            float outer = s.OuterRadius;
            float top = -s.Thickness;

            // Every understructure top sits 1.5 mm BELOW the deck underside: a
            // coplanar (or poking-through) beam top flickers against the deck.
            const float underGap = 0.0015f;

            // Ring girder: a T-section, not a solid block. The wide bottom flange
            // is what a player under the floor actually sees. The mouth gap is
            // wider than the slot (+0.10 rad): a girder end plate hugging the
            // hatch looked like a cut-off wing from below.
            float mouth = s.MouthHalfAngle + 0.10f;
            float a0 = mouth;
            float a1 = (2f * Mathf.PI) - mouth;
            int seg = Mathf.Max(48, Mathf.CeilToInt(s.Segments * (1f - (mouth / Mathf.PI))));
            b.SectorSolid(SubFrame, outer - 0.105f, outer - 0.058f, a0, a1,
                top - 0.108f, top - underGap, seg, true);
            b.SectorSolid(SubFrame, outer - 0.185f, outer - 0.012f, a0, a1,
                top - 0.122f, top - 0.104f, seg, true);

            // Close the two open girder ends at the hatch mouth with bolted end
            // plates: a raw T-section cut in mid-air was the worst-looking edge
            // from below.
            AddGirderEndCap(b, outer, top, a0, -1f);
            AddGirderEndCap(b, outer, top, a1, 1f);

            // Hub: an open collar with a light, recessed, bolted inspection cover
            // and a small drain boss, so the centre is not a solid dark puck.
            b.SectorSolid(SubFrame, 0.092f, 0.155f, 0f, 2f * Mathf.PI,
                top - 0.078f, top - underGap, 32, false);
            b.SectorSolid(SubDeck, 0.001f, 0.100f, 0f, 2f * Mathf.PI,
                top - 0.072f, top - 0.060f, 32, false);
            b.SectorSolid(SubFrame, 0.001f, 0.020f, 0f, 2f * Mathf.PI,
                top - 0.087f, top - 0.071f, 16, false);

            // Radial I-beams; the one under the hatch is omitted.
            const int beamCount = 8;
            float mouthDeg = s.MouthHalfAngle * Mathf.Rad2Deg + 6f;
            for (int i = 0; i < beamCount; i++)
            {
                float angle = (2f * Mathf.PI * i) / beamCount;
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, 0f)) < mouthDeg)
                {
                    continue;
                }

                AddFloorBeam(b, angle, 0.15f, outer - 0.12f, top,
                    BeamWebWidth, BeamWebDepth, BeamFlangeWidth, BeamFlangeThickness);
            }

            // Two lighter ribs flank the hatch, between the head and the ring
            // girder: the opening gets a load path instead of a bare crescent.
            float braceAngle = s.MouthHalfAngle + 0.14f;
            if (braceAngle < (Mathf.PI * 0.5f) - 0.10f)
            {
                float h = s.HoleRadius;
                float c = s.HoleCenterRadius;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    float ca = Mathf.Cos(braceAngle);
                    float sa = Mathf.Sin(braceAngle);
                    float disc = (h * h) - (c * c * sa * sa);
                    float near = disc > 0f ? (c * ca) + Mathf.Sqrt(disc) : 0f;
                    float start = Mathf.Max(near + 0.045f, 0.15f);
                    float end = outer - 0.17f;
                    if (end - start < 0.16f)
                    {
                        continue;
                    }

                    AddFloorBeam(b, sign * braceAngle, start, end, top,
                        0.040f, 0.070f, 0.080f, 0.014f);

                    // The rib used to end in a sawn-off flat face 10 cm from the
                    // hatch. A shoe now welds it to the hatch under-flange and
                    // carries the connection bolts.
                    if (near > 0.01f)
                    {
                        AddHatchRibShoe(b, sign * braceAngle, near, top);
                    }
                }
            }

            // Wall gussets under the ring flange; they touch the liner instead
            // of hanging 55 mm inside it, and the hatch mouth stays clear.
            for (int i = 0; i < beamCount; i++)
            {
                float angle = (2f * Mathf.PI * (i + 0.5f)) / beamCount;
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, 0f)) < mouthDeg + 8f)
                {
                    continue;
                }

                float radial = outer - 0.065f;
                if (radial < 0.10f)
                {
                    continue;
                }

                b.TaperedBox(SubFrame,
                    Polar(radial, angle) + (Vector3.up * (top - 0.168f)),
                    Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f),
                    new Vector3(0.130f, 0.090f, 0.080f), 0.45f, 0.65f);
            }

            if (outer < 0.80f)
            {
                return;
            }

            // Cable conduit in one bay, with three clamps and a light cover
            // strip: the systems run under the deck, not on top of it.
            float ductAngle = (0.75f * Mathf.PI) + (0.125f * Mathf.PI);
            float ductIn = 0.22f;
            float ductOut = outer - 0.22f;
            if (ductOut - ductIn > 0.30f)
            {
                float ductMid = (ductIn + ductOut) * 0.5f;
                float ductY = top - 0.019f;
                Quaternion ductRotation = Quaternion.Euler(0f, -ductAngle * Mathf.Rad2Deg, 0f);
                b.Box(SubFrame,
                    Polar(ductMid, ductAngle) + (Vector3.up * ductY), ductRotation,
                    new Vector3(ductOut - ductIn, 0.034f, 0.050f));
                b.Box(SubDeck,
                    Polar(ductMid, ductAngle) + (Vector3.up * (ductY - 0.0185f)), ductRotation,
                    new Vector3(ductOut - ductIn, 0.003f, 0.038f));

                for (int k = 0; k < 3; k++)
                {
                    float r = Mathf.Lerp(ductIn + 0.18f, ductOut - 0.18f, k / 2f);
                    b.Box(SubFrame,
                        Polar(r, ductAngle) + (Vector3.up * (ductY - 0.022f)), ductRotation,
                        new Vector3(0.032f, 0.014f, 0.080f));
                    b.Bolt(SubBolt,
                        Polar(r, ductAngle) + (Vector3.up * (ductY - 0.031f)),
                        Vector3.down, 0.006f, 0.004f);
                }

                // End brackets: the raceway meets the deck at both ends instead
                // of stopping in mid-air with a square cut.
                for (int end = -1; end <= 1; end += 2)
                {
                    float r = end < 0 ? ductIn : ductOut;
                    float bracketHeight = 0.0385f;
                    float bracketY = top - 0.0015f - (bracketHeight * 0.5f);
                    b.Box(SubFrame,
                        Polar(r, ductAngle) + (Vector3.up * bracketY), ductRotation,
                        new Vector3(0.012f, bracketHeight, 0.070f));
                    Vector3 radial = new Vector3(Mathf.Cos(ductAngle), 0f, Mathf.Sin(ductAngle));
                    b.Bolt(SubBolt,
                        Polar(r + (end * 0.007f), ductAngle) + (Vector3.up * (top - 0.030f)),
                        radial * end, 0.006f, 0.004f);
                }
            }

            // A small data plate in the opposite bay, with two screws.
            float plateAngle = Mathf.PI + (0.125f * Mathf.PI);
            float plateRadius = Mathf.Min(0.33f, outer * 0.30f);
            Quaternion plateRotation = Quaternion.Euler(0f, -plateAngle * Mathf.Rad2Deg, 0f);
            Vector3 plateCenter = Polar(plateRadius, plateAngle) + (Vector3.up * (top - 0.0025f));
            b.Box(SubFrame, plateCenter, plateRotation, new Vector3(0.160f, 0.006f, 0.100f));
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector3 point = plateCenter + (plateRotation * new Vector3(sign * 0.060f, -0.004f, 0f));
                b.Bolt(SubBolt, point, Vector3.down, 0.007f, 0.004f);
            }
        }

        /// <summary>One I-beam under the deck: a web with a bottom flange.</summary>
        private static void AddFloorBeam(Builder b, float angle, float r0, float r1, float top,
            float webWidth, float webDepth, float flangeWidth, float flangeThickness)
        {
            if (r1 <= r0 + 0.10f)
            {
                return;
            }

            float mid = (r0 + r1) * 0.5f;
            float length = r1 - r0;
            Quaternion rotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);

            b.Box(SubFrame,
                Polar(mid, angle) + (Vector3.up * (top - 0.0015f - (webDepth * 0.5f))),
                rotation,
                new Vector3(length, webDepth, webWidth));

            float webBottom = top - 0.0015f - webDepth;
            b.Box(SubFrame,
                Polar(mid, angle)
                + (Vector3.up * (webBottom - (flangeThickness * 0.5f) + 0.002f)),
                rotation,
                new Vector3(length, flangeThickness, flangeWidth));
        }

        /// <summary>
        /// End plates closing the T-section ring girder at the hatch mouth. Two
        /// plates follow the section (web + bottom flange), so the termination
        /// reads as a capped T-end, not a blank rectangular wing.
        /// </summary>
        private static void AddGirderEndCap(Builder b, float outer, float top, float angle,
            float side)
        {
            Quaternion rotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);

            // Web end plate: 50 x 110 mm, 1.5 mm proud of the 47 x 108 web.
            b.Box(SubFrame,
                Polar(outer - 0.0815f, angle) + (Vector3.up * (top - 0.0565f)),
                rotation, new Vector3(0.050f, 0.110f, 0.014f));

            // Bottom-flange end plate: 175 x 20 mm.
            b.Box(SubFrame,
                Polar(outer - 0.0985f, angle) + (Vector3.up * (top - 0.113f)),
                rotation, new Vector3(0.175f, 0.020f, 0.014f));

            Vector3 tangent = new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * side;
            for (int i = 0; i < 3; i++)
            {
                float r = outer - 0.155f + (i * 0.060f);
                Vector3 point = Polar(r, angle) + (Vector3.up * (top - 0.122f));
                b.Bolt(SubBolt, point, Vector3.down, 0.009f, 0.006f);
            }

            // Two screws through the web end plate, facing the mouth.
            for (int i = -1; i <= 1; i += 2)
            {
                Vector3 point = Polar(outer - 0.0815f, angle)
                    + (Vector3.up * (top - 0.045f - (i * 0.030f))) + (tangent * 0.008f);
                b.Bolt(SubBolt, point, tangent, 0.007f, 0.005f);
            }
        }

        /// <summary>
        /// Doubler end at the hatch end of a flank rib. It follows the rib's
        /// I-section (a web cap and a bottom-flange cap), so the beam ends in a
        /// thickened, bolted I-end against the hatch under-flange instead of a
        /// sawn-off cross-section or a blank plate.
        /// </summary>
        private static void AddHatchRibShoe(Builder b, float angle, float cutRadius, float top)
        {
            Quaternion rotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
            const float capThickness = 0.020f;
            float inner = cutRadius + 0.025f;
            float capCenter = inner + (capThickness * 0.5f);

            // Web cap: covers the 40 mm web, 4 mm proud on each side.
            b.Box(SubFrame,
                Polar(capCenter, angle) + (Vector3.up * (top - 0.0015f - 0.036f)),
                rotation, new Vector3(capThickness, 0.072f, 0.044f));

            // Bottom-flange cap: covers the 80 x 14 mm flange, 4 mm bigger.
            b.Box(SubFrame,
                Polar(capCenter, angle) + (Vector3.up * (top - 0.0695f - 0.009f)),
                rotation, new Vector3(capThickness, 0.018f, 0.086f));

            Vector3 tangent = new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            for (int k = -1; k <= 1; k += 2)
            {
                Vector3 point = Polar(capCenter, angle)
                    + (Vector3.up * (top - 0.0865f)) + (tangent * (0.026f * k));
                b.Bolt(SubBolt, point, Vector3.down, 0.007f, 0.005f);
            }
        }

        // ─── Bolts ─────────────────────────────────────────────────────────

        private static void BuildBolts(Builder b, FloorShape s, List<Vector2> cutPath,
            List<Vector2> cutNormals, List<Vector2> outerPath)
        {
            // Perimeter trim screws (on the flat crown of the trim).
            float outerLength = PathLength(outerPath);
            int outerCount = Mathf.Clamp(Mathf.RoundToInt(outerLength / 0.42f), 8, 96);
            for (int i = 0; i < outerCount; i++)
            {
                float t = (i + 0.5f) / outerCount;
                if (!SampleByLength(outerPath, t * outerLength, out Vector2 p, out Vector2 inward))
                {
                    continue;
                }

                Vector3 point = new Vector3(p.x, 0f, p.y) + new Vector3(inward.x, 0f, inward.y) * 0.028f;
                point.y = TrimHeight - 0.001f;
                b.Bolt(SubBolt, point, Vector3.up, 0.0095f, 0.0050f);
            }

            // Hatch coaming screws on the top trim.
            float cutLength = PathLength(cutPath);
            int cutCount = Mathf.Clamp(Mathf.RoundToInt(cutLength / 0.30f), 6, 64);
            for (int i = 0; i < cutCount; i++)
            {
                float t = (i + 0.5f) / cutCount;
                if (!SampleByLength(cutPath, t * cutLength, out Vector2 p, out _))
                {
                    continue;
                }

                int nearest = NearestIndex(cutPath, p);
                Vector2 inward = cutNormals[Mathf.Clamp(nearest, 0, cutNormals.Count - 1)];
                if (t < 0.04f || t > 0.96f)
                {
                    continue;
                }

                Vector3 point = new Vector3(p.x, TrimHeight - 0.001f, p.y)
                    + new Vector3(inward.x, 0f, inward.y) * 0.028f;
                b.Bolt(SubBolt, point, Vector3.up, 0.0095f, 0.0050f);
            }

            // Under-deck coaming return bolts (heads down, visible from below).
            float flangeY = -s.Thickness - HatchFlangeThickness + 0.001f;
            int underCount = Mathf.Clamp(Mathf.RoundToInt(cutLength / 0.38f), 8, 24);
            for (int i = 0; i < underCount; i++)
            {
                float t = (i + 0.5f) / underCount;
                if (t < 0.03f || t > 0.97f)
                {
                    continue;
                }

                if (!SampleByLength(cutPath, t * cutLength, out Vector2 p, out _))
                {
                    continue;
                }

                int nearest = NearestIndex(cutPath, p);
                Vector2 inward = cutNormals[Mathf.Clamp(nearest, 0, cutNormals.Count - 1)];
                Vector3 point = new Vector3(p.x, flangeY, p.y)
                    - (new Vector3(inward.x, 0f, inward.y) * 0.038f);
                b.Bolt(SubBolt, point, Vector3.down, 0.010f, 0.005f);
            }

            // Rolled rim lip: one bolt row around the whole tray edge, interrupted
            // at the hatch mouth where the lip itself is interrupted.
            float mouthDeg = (s.MouthHalfAngle * Mathf.Rad2Deg) + 6.0f;
            int rimCount = Mathf.Clamp(Mathf.RoundToInt((2f * Mathf.PI * s.OuterRadius) / 0.42f),
                16, 64);
            float rimY = -s.Thickness - RimLipThickness + 0.001f;
            for (int i = 0; i < rimCount; i++)
            {
                float angle = (2f * Mathf.PI * (i + 0.5f)) / rimCount;
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, 0f)) < mouthDeg)
                {
                    continue;
                }

                Vector3 point = Polar(s.OuterRadius - 0.020f, angle) + (Vector3.up * rimY);
                b.Bolt(SubBolt, point, Vector3.down, 0.010f, 0.005f);
            }

            // Ring girder flange bolts, on the wide bottom flange.
            int girderCount = Mathf.Clamp(Mathf.RoundToInt((2f * Mathf.PI * s.OuterRadius) / 0.55f),
                12, 48);
            float girderY = -s.Thickness - 0.122f + 0.001f;
            for (int i = 0; i < girderCount; i++)
            {
                float angle = (2f * Mathf.PI * (i + 0.5f)) / girderCount;
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, 0f)) < mouthDeg)
                {
                    continue;
                }

                Vector3 point = Polar(s.OuterRadius - 0.090f, angle) + (Vector3.up * girderY);
                b.Bolt(SubBolt, point, Vector3.down, 0.010f, 0.005f);
            }

            // Hub inspection cover and its drain plug.
            const int hubBolts = 8;
            for (int i = 0; i < hubBolts; i++)
            {
                float angle = (2f * Mathf.PI * i) / hubBolts;
                Vector3 point = Polar(0.078f, angle) + (Vector3.up * (-s.Thickness - 0.071f));
                b.Bolt(SubBolt, point, Vector3.down, 0.009f, 0.0045f);
            }

            b.Bolt(SubBolt,
                new Vector3(0f, -s.Thickness - 0.085f, 0f), Vector3.down, 0.012f, 0.006f);

            // Bracket bolts, heads facing the bore (visible from below).
            const int beamCount = 8;
            for (int i = 0; i < beamCount; i++)
            {
                float angle = (2f * Mathf.PI * (i + 0.5f)) / beamCount;
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, 0f)) < mouthDeg + 8f)
                {
                    continue;
                }

                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 point = Polar(s.OuterRadius - 0.116f, angle)
                    + (Vector3.up * (-s.Thickness - 0.155f));
                b.Bolt(SubBolt, point, -radial, 0.012f, 0.012f);
            }
        }

        // ─── Mass and centre of mass ───────────────────────────────────────

        /// <summary>Mass of the plate from the same features the mesh builds.</summary>
        public static double EstimateMassKg(float radius, float holeRadius)
        {
            var shape = new FloorShape(radius, holeRadius);
            float outer = shape.OuterRadius;
            float area = (Mathf.PI * outer * outer) - shape.CutArea;
            double deck = area * DeckKgPerM2;

            double trim = (2d * Mathf.PI * outer) * TrimKgPerMeter;
            double hatch = ((Mathf.PI * shape.HoleRadius) + (2f * shape.SlotLength)) * HatchTrimKgPerMeter;
            double rimLip = (2d * Mathf.PI * outer) * RimLipKgPerMeter;
            double hatchFlange =
                ((Mathf.PI * shape.HoleRadius) + (2f * shape.SlotLength)) * HatchFlangeKgPerMeter;
            double beams = 0d;
            const int beamCount = 8;
            float mouthDeg = shape.MouthHalfAngle * Mathf.Rad2Deg + 6f;
            float beamLength = Mathf.Max(0f, outer - 0.28f);
            for (int i = 0; i < beamCount; i++)
            {
                float angle = (2f * Mathf.PI * i) / beamCount;
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, 0f)) >= mouthDeg)
                {
                    beams += beamLength * (BeamKgPerMeter + BeamFlangeKgPerMeter);
                }
            }

            // Hub collar/cover, drain, conduit, data plate, hatches, bolts.
            beams += (beamCount * BracketKg) + 32d + 6d;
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

            // Cut = left half of the head circle + the straight slot rectangle.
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

        private static int NearestIndex(List<Vector2> path, Vector2 point)
        {
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < path.Count; i++)
            {
                float d = (path[i] - point).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }

            return best;
        }

        private static bool SampleByLength(List<Vector2> path, float distance,
            out Vector2 point, out Vector2 inward)
        {
            point = path.Count > 0 ? path[0] : Vector2.zero;
            inward = Vector2.zero;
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
                    inward = new Vector2(-tangent.y, tangent.x);
                    return true;
                }

                walked += segment;
            }

            point = path[path.Count - 1];
            Vector2 last = (path[path.Count - 1] - path[path.Count - 2]).normalized;
            inward = new Vector2(-last.y, last.x);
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
                Vector3 cross = Vector3.Cross(pb0 - pa0, pb1 - pa0);
                if (Vector3.Dot(cross, normal) < 0f)
                {
                    // Swap the pair so the quad faces the requested normal.
                    AddQuad(sub, pa0, pa1, pb1, pb0, normal);
                }
                else
                {
                    AddQuad(sub, pa0, pb0, pb1, pa1, normal);
                }
            }

            private void AddQuad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                int ia = Add(a, normal, Planar(a, TextureTile));
                int ib = Add(b, normal, Planar(b, TextureTile));
                int ic = Add(c, normal, Planar(c, TextureTile));
                int id = Add(d, normal, Planar(d, TextureTile));
                Tri(sub, ia, ib, ic);
                Tri(sub, ia, ic, id);
            }

            /// <summary>Horizontal polygon filled by ear clipping.</summary>
            public void Polygon(int sub, List<Vector2> boundary, float y, bool up, float tile)
            {
                if (boundary == null || boundary.Count < 3)
                {
                    return;
                }

                var points = new List<Vector2>(boundary);
                EnsureCounterClockwise(points);
                var indices = new List<int>(points.Count);
                for (int i = 0; i < points.Count; i++)
                {
                    indices.Add(i);
                }

                Vector3 normal = up ? Vector3.up : Vector3.down;
                int guard = 0;
                int limit = Mathf.Max(64, points.Count * points.Count);
                while (indices.Count > 3 && guard++ < limit)
                {
                    bool clipped = false;
                    for (int i = 0; i < indices.Count; i++)
                    {
                        int i0 = indices[(i - 1 + indices.Count) % indices.Count];
                        int i1 = indices[i];
                        int i2 = indices[(i + 1) % indices.Count];
                        Vector2 a = points[i0];
                        Vector2 b = points[i1];
                        Vector2 c = points[i2];
                        float cross = Cross(b - a, c - b);

                        // Collinear vertices (slot sides) are removed, not turned
                        // into zero-area triangles.
                        if (Mathf.Abs(cross) <= 1e-9f)
                        {
                            indices.RemoveAt(i);
                            clipped = true;
                            break;
                        }

                        if (cross < 0f)
                        {
                            continue;                     // reflex vertex
                        }

                        bool ear = true;
                        for (int j = 0; j < indices.Count; j++)
                        {
                            int index = indices[j];
                            if (index == i0 || index == i1 || index == i2)
                            {
                                continue;
                            }

                            if (PointInTriangle(points[index], a, b, c))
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
                        indices.RemoveAt(i);
                        clipped = true;
                        break;
                    }

                    if (!clipped)
                    {
                        break;
                    }
                }

                if (indices.Count == 3)
                {
                    Vector2 a = points[indices[0]];
                    Vector2 b = points[indices[1]];
                    Vector2 c = points[indices[2]];
                    FlatTriangle(sub, new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y),
                        new Vector3(c.x, y, c.y), normal, tile);
                }
                else if (indices.Count > 3)
                {
                    // Fallback fan: keeps a malformed edge case from losing the deck.
                    Vector2 a = points[indices[0]];
                    for (int i = 1; i < indices.Count - 1; i++)
                    {
                        Vector2 b = points[indices[i]];
                        Vector2 c = points[indices[i + 1]];
                        FlatTriangle(sub, new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y),
                            new Vector3(c.x, y, c.y), normal, tile);
                    }
                }
            }

            /// <summary>Sweep a closed profile along an OPEN path; profile x is the left side.</summary>
            public void SweepOpen(int sub, List<Vector2> path2D, Vector2[] profile, bool caps)
            {
                int n = path2D.Count;
                if (n < 2 || profile == null || profile.Length < 3)
                {
                    return;
                }

                var path = new List<Vector3>(n);
                for (int i = 0; i < n; i++)
                {
                    path.Add(new Vector3(path2D[i].x, 0f, path2D[i].y));
                }

                var lateral = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    Vector3 prev = path[Mathf.Max(0, i - 1)];
                    Vector3 next = path[Mathf.Min(n - 1, i + 1)];
                    Vector3 tangent = next - prev;
                    tangent.y = 0f;
                    if (tangent.sqrMagnitude < 1e-10f)
                    {
                        tangent = Vector3.forward;
                    }

                    tangent.Normalize();
                    lateral[i] = new Vector3(-tangent.z, 0f, tangent.x);
                }

                for (int i = 0; i < n - 1; i++)
                {
                    int j = i + 1;
                    for (int k = 0; k < profile.Length; k++)
                    {
                        int k2 = (k + 1) % profile.Length;
                        Vector3 p0 = path[i] + (lateral[i] * profile[k].x) + (Vector3.up * profile[k].y);
                        Vector3 p1 = path[i] + (lateral[i] * profile[k2].x) + (Vector3.up * profile[k2].y);
                        Vector3 p2 = path[j] + (lateral[j] * profile[k2].x) + (Vector3.up * profile[k2].y);
                        Vector3 p3 = path[j] + (lateral[j] * profile[k].x) + (Vector3.up * profile[k].y);

                        // Profile points run clockwise in (lateral, up); this order
                        // gives an outward-facing strip for a CCW path.
                        Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
                        Vector3 mid = (p0 + p2) * 0.5f;
                        var center = (p0 + p1 + p2 + p3) * 0.25f;
                        AddQuadAuto(sub, p0, p1, p2, p3, cross, center - mid);
                    }
                }

                if (caps)
                {
                    AddCap(sub, path[0], lateral[0], profile, -1f);
                    AddCap(sub, path[n - 1], lateral[n - 1], profile, 1f);
                }
            }

            private void AddCap(int sub, Vector3 center, Vector3 lateral, Vector2[] profile, float sign)
            {
                Vector3 centroid = center;
                for (int i = 0; i < profile.Length; i++)
                {
                    centroid += (lateral * (profile[i].x / profile.Length))
                        + (Vector3.up * (profile[i].y / profile.Length));
                }

                Vector3 normal = sign >= 0f ? Vector3.Cross(Vector3.up, lateral).normalized
                    : -Vector3.Cross(Vector3.up, lateral).normalized;
                for (int i = 0; i < profile.Length; i++)
                {
                    int j = (i + 1) % profile.Length;
                    Vector3 a = center + (lateral * profile[i].x) + (Vector3.up * profile[i].y);
                    Vector3 b = center + (lateral * profile[j].x) + (Vector3.up * profile[j].y);
                    FlatTriangle(sub, centroid, a, b, normal, TextureTile);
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

                // The explicit normal is the lighting/winding contract. Box and
                // bolt faces arrive in the wrong order for some normals; without
                // this flip their top faces are front-facing from below and
                // z-fight with the deck underside (the "everything flickers"
                // under the floor). A sweep passes its own cross product here, so
                // the dot is positive and nothing changes.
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

            /// <summary>Annular sector solid (deck, beams).</summary>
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

                    // Outer and inner walls.
                    Vector3 nOut = new Vector3(Mathf.Cos((aa + ab) * 0.5f), 0f,
                        Mathf.Sin((aa + ab) * 0.5f));
                    Wall(sub, Polar2(r1, aa), Polar2(r1, ab), y0, y1, nOut);
                    Wall(sub, Polar2(r0, aa), Polar2(r0, ab), y0, y1, -nOut);

                    if (caps)
                    {
                        // a0 cap faces -tangent, a1 cap faces +tangent.
                        Wall(sub, Polar2(r0, aa), Polar2(r1, aa), y0, y1,
                            new Vector3(Mathf.Sin(aa), 0f, -Mathf.Cos(aa)));
                        Wall(sub, Polar2(r0, ab), Polar2(r1, ab), y0, y1,
                            new Vector3(-Mathf.Sin(ab), 0f, Mathf.Cos(ab)));
                    }
                }
            }

            /// <summary>Annulus band between two (radius, height) edges, from a0 to a1.</summary>
            public void RingBand(int sub, float rTop, float yTop, float rBottom, float yBottom,
                float a0, float a1, int segments)
            {
                segments = Mathf.Max(3, segments);
                for (int i = 0; i < segments; i++)
                {
                    float aa = Mathf.Lerp(a0, a1, i / (float)segments);
                    float ab = Mathf.Lerp(a0, a1, (i + 1) / (float)segments);
                    float mid = (aa + ab) * 0.5f;
                    var radial = new Vector3(Mathf.Cos(mid), 0f, Mathf.Sin(mid));
                    float dr = rBottom - rTop;
                    float dy = yBottom - yTop;
                    Vector3 normal = (radial * -dy) + (Vector3.up * dr);
                    normal = normal.sqrMagnitude > 1e-12f ? normal.normalized : radial;

                    Vector3 p0 = new Vector3(Mathf.Cos(aa) * rTop, yTop, Mathf.Sin(aa) * rTop);
                    Vector3 p1 = new Vector3(Mathf.Cos(aa) * rBottom, yBottom,
                        Mathf.Sin(aa) * rBottom);
                    Vector3 p2 = new Vector3(Mathf.Cos(ab) * rBottom, yBottom,
                        Mathf.Sin(ab) * rBottom);
                    Vector3 p3 = new Vector3(Mathf.Cos(ab) * rTop, yTop, Mathf.Sin(ab) * rTop);
                    AddQuadAuto(sub, p0, p1, p2, p3, normal, normal);
                }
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

            /// <summary>
            /// Rectangular box whose bottom face is smaller. A tapered gusset ends
            /// like a formed steel web instead of a saw-cut block.
            /// </summary>
            public void TaperedBox(int sub, Vector3 center, Quaternion rotation, Vector3 size,
                float bottomScaleX, float bottomScaleZ)
            {
                float sx = size.x * 0.5f;
                float sy = size.y * 0.5f;
                float sz = size.z * 0.5f;
                float bx = Mathf.Max(0.05f, bottomScaleX) * sx;
                float bz = Mathf.Max(0.05f, bottomScaleZ) * sz;

                Vector3 t00 = center + (rotation * new Vector3(-sx, sy, -sz));
                Vector3 t01 = center + (rotation * new Vector3(-sx, sy, sz));
                Vector3 t10 = center + (rotation * new Vector3(sx, sy, -sz));
                Vector3 t11 = center + (rotation * new Vector3(sx, sy, sz));
                Vector3 b00 = center + (rotation * new Vector3(-bx, -sy, -bz));
                Vector3 b01 = center + (rotation * new Vector3(-bx, -sy, bz));
                Vector3 b10 = center + (rotation * new Vector3(bx, -sy, -bz));
                Vector3 b11 = center + (rotation * new Vector3(bx, -sy, bz));

                Vector3 up = rotation * Vector3.up;
                AddQuadAuto(sub, t00, t01, t11, t10, up, up);
                AddQuadAuto(sub, b00, b10, b11, b01, -up, -up);

                Side(sub, t00, b00, b10, t10, rotation * Vector3.back);
                Side(sub, t01, t11, b11, b01, rotation * Vector3.forward);
                Side(sub, t00, t01, b01, b00, rotation * Vector3.left);
                Side(sub, t10, b10, b11, t11, rotation * Vector3.right);
            }

            private void Side(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                Vector3 reference)
            {
                Vector3 normal = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(normal, reference) < 0f)
                {
                    normal = -normal;
                }

                AddQuadAuto(sub, a, b, c, d, normal, reference);
            }

            /// <summary>Hex bolt head along an arbitrary axis.</summary>
            public void Bolt(int sub, Vector3 center, Vector3 axis, float radius, float height)
            {
                axis.Normalize();
                Vector3 reference = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.9f
                    ? Vector3.right
                    : Vector3.up;
                Vector3 right = Vector3.Cross(reference, axis).normalized;
                Vector3 up = Vector3.Cross(axis, right).normalized;
                Vector3 h = axis * (height * 0.5f);

                const int sides = 6;
                var bottom = new Vector3[sides];
                var top = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float angle = 2f * Mathf.PI * i / sides;
                    Vector3 radial = (right * Mathf.Cos(angle)) + (up * Mathf.Sin(angle));
                    bottom[i] = center - h + (radial * radius);
                    top[i] = center + h + (radial * radius);
                }

                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    Vector3 normal = ((bottom[i] + bottom[j]) * 0.5f - center).normalized;
                    AddQuadAuto(sub, bottom[i], bottom[j], top[j], top[i], normal, normal);
                }

                Vector3 centroidBottom = center - h;
                Vector3 centroidTop = center + h;
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    FlatTriangle(sub, centroidBottom, bottom[j], bottom[i], -axis, TextureTile);
                    FlatTriangle(sub, centroidTop, top[i], top[j], axis, TextureTile);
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
