using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-10 ladder in the part catalog: metrics, materials and the player's
    /// collision. (PartCatalog is partial so that the ladder does not grow the
    /// main file any further.)
    /// </summary>
    public static partial class PartCatalog
    {
        /// <summary>Default rail length under the landing for the card, ghost and preview, m.</summary>
        public const float LadderDefaultBelow = 2.4f;

        public const double LadderJointNewtons = 2.5e7d;

        /// <summary>
        /// M-10 metrics. The pivot is the wall contact line at LANDING level, so
        /// the body hangs Below under it and the grab rails reach Above over it.
        /// Radius is the radius of the wall the ladder stands on. The ladder is no
        /// stack node and never lowers the assembly bottom (BuildMath skips it).
        /// </summary>
        public static PartMetrics MeasureLadder(float below, float above, float wallRadius, LadderMount mount)
        {
            var shape = new LadderShape(below + above, above, wallRadius, mount);
            double mass = LadderMesh.EstimateMassKg(shape);
            return new PartMetrics(shape.WallRadius, shape.WallRadius, shape.Length,
                (shape.Above - shape.Below) * 0.5f, -shape.Below, shape.Above,
                mass, LadderJointNewtons, 1e12d);
        }

        /// <summary>Metrics of the default demo ladder (inventory card, preview, hotbar).</summary>
        public static PartMetrics MeasureLadderDefault()
        {
            return MeasureLadder(LadderDefaultBelow, LadderMesh.GrabHeight, 1.5f, LadderMount.Exterior);
        }

        // ─── M-10 materials ─────────────────────────────────────────────────

        public static Material LadderRailMaterial { get; private set; }

        public static Material LadderRungMaterial { get; private set; }

        /// <summary>Create the ladder's materials on demand (builder, icons, tests).</summary>
        public static void EnsureLadderMaterials()
        {
            if (LadderRailMaterial != null)
            {
                return;
            }

            EnsureShelfMaterials();
            EnsureFloorMaterials();

            // Anodised satin aluminium: lighter and smoother than the dark frames.
            LadderRailMaterial = CreateHullRingMaterial(
                "LadderRail", new Color(0.80f, 0.82f, 0.86f), 1f, 0.62f);
            LadderRungMaterial = CreateHullRingMaterial(
                "LadderRung", new Color(0.64f, 0.66f, 0.70f), 1f, 0.46f);
        }

        /// <summary>Give a ladder every material of the shared M-10 set.</summary>
        public static void ApplyLadderMaterials(ProceduralLadder ladder, Material fallbackRail,
            Material fallbackFrame)
        {
            EnsureLadderMaterials();
            ladder.RailMaterial = LadderRailMaterial != null ? LadderRailMaterial : fallbackRail;
            ladder.RungMaterial = LadderRungMaterial != null ? LadderRungMaterial : ladder.RailMaterial;
            ladder.BracketMaterial = FloorFrameMaterial != null ? FloorFrameMaterial : fallbackFrame;
            ladder.BoltMaterial = ShelfBoltMaterial != null ? ShelfBoltMaterial : ladder.BracketMaterial;
            ladder.SafetyMaterial = FloorSafetyMaterial != null ? FloorSafetyMaterial : ladder.BracketMaterial;
        }

        // ─── M-10 collision ─────────────────────────────────────────────────

        /// <summary>
        /// Player collision of the ladder: the two rails as thin boxes. The rungs
        /// stay open (a box between the rails would wall off the climber's own
        /// space) and the 0.2 m gap to the wall is too narrow for the capsule.
        /// </summary>
        private static void BuildLadderColliders(Transform root, ProceduralLadder ladder)
        {
            LadderShape shape = ladder.Shape;
            float bottom = -shape.Below;
            float height = shape.Length;
            for (int side = -1; side <= 1; side += 2)
            {
                var go = new GameObject(side < 0 ? "LadderRailLeft" : "LadderRailRight");
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(
                    side * LadderMesh.RailHalfSpan, bottom + (height * 0.5f), LadderMesh.Standoff);
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(LadderMesh.RailRadius * 2.2f, height, LadderMesh.RailRadius * 2.2f);
            }
        }
    }
}
