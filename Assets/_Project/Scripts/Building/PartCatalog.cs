using System;
using System.Collections.Generic;
using Galilego.Core;
using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Part catalog: names, size limits, metrics (mass/shape/nodes) and visual
    /// assembly. Tank and separator are procedural (radii/height are set by the
    /// player), the engine uses the RS-25 model (dimensions measured from meshes).
    /// The tank can be a cylinder or a truncated cone adapter: bottom and top
    /// radii then differ, and the shape is a body of revolution with a slanted
    /// generatrix. Masses: tank — shell + propellant (ProceduralFuelTank formulas),
    /// separator — steel volume of a solid ribbed disc, engine — placeholder until real
    /// calculations. Joint strengths are parameters (placeholders); the separator
    /// is the weakest: it is meant to break first.
    /// </summary>
    public static partial class PartCatalog
    {
        // Tank
        public const float TankDefaultRadius = 1.5f;
        public const float TankDefaultHeight = 6f;
        public const float TankMinRadius = 0.3f;
        public const float TankMaxRadius = 5f;
        public const float TankMinHeight = 1f;
        public const float TankMaxHeight = 15f;

        // Separator
        public const float SeparatorDefaultRadius = 1.5f;
        public const float SeparatorMinRadius = 0.3f;
        public const float SeparatorMaxRadius = 5f;

        // Hull ring (M-05): a hull segment with its own diameter and height (both
        // from the slot preset); the host node only supplies the axis and the
        // position. Wall 128 mm = 16 outer + 96 cavity + 16 liner.
        public const float HullRingDefaultRadius = 1.5f;
        public const float HullRingDefaultHeight = 1f;
        public const float HullRingMinRadius = 0.3f;
        public const float HullRingMaxRadius = 5f;
        public const float HullRingMinHeight = 0.2f;
        public const float HullRingMaxHeight = 6f;

        // Glazing share of the M-05W: how much of the circumference the two
        // windows take together (frames included), 10–90 % in 10 % steps.
        public const float HullRingWindowShareMin = 0.10f;
        public const float HullRingWindowShareMax = 0.90f;
        public const float HullRingWindowShareStep = 0.10f;
        public const float HullRingWindowShareDefault = 0.30f;

        // M-06 arc shelf. Radius is the host ring's BORE radius (the shelf's outer
        // edge); depth is radial, arc length is measured along that wall.
        public const float ShelfDefaultArc = ShelfMesh.DefaultArc;
        public const float ShelfDefaultDepth = ShelfMesh.DefaultDepth;
        public const float ShelfThickness = ShelfMesh.Thickness;
        public const float ShelfMinArc = ShelfMesh.MinArc;
        public const float ShelfDefaultRadius = 1.37f;      // inside a 3 m M-05
        public const double ShelfJointNewtons = 8.0e7d;

        // M-07 floor plate. Radius is the host ring's BORE radius (the plate's
        // outer edge); the hatch is a keyhole at the wall whose round head is
        // sized live and whose angle around the ring is chosen live.
        public const float FloorDefaultRadius = 1.372f;     // inside a 3 m M-05
        public const float FloorDefaultHole = FloorMesh.DefaultHoleRadius;
        public const float FloorThickness = FloorMesh.Thickness;
        public const double FloorJointNewtons = 9.0e7d;

        // M-08 hull cap. The lid's radius is always the host ring's, so the
        // catalog preset is only a demo size; the height is derived from it
        // (HullCapMesh.Measure). The bolts sit on the ring's own bolt circle.
        public const float HullCapDefaultRadius = HullRingDefaultRadius;
        public const int HullCapSegments = 120;
        public const int HullCapBolts = 32;
        public const float HullCapOverhang = 0.008f;
        public const float HullCapMetersPerTile = 0.5f;
        public const double HullCapJointNewtons = 1.0e8d;

        // M-09 operator chair. The model is authored with its pivot on the floor
        // under the pedestal, so the measured bounds are the part's own frame.
        // The chair is furniture, not a body of revolution: Radius is its widest
        // horizontal reach (the leaning backrest), the placement uses the base
        // footprint and the rear reach separately.
        public const string ChairModelPath = "Assets/_Project/Models/Parts/Chair/Operator_Chair.obj";
        public const float ChairFallbackRadius = 0.475f;
        public const float ChairFallbackHeight = 1.401f;
        public const double ChairMassKg = 34d;
        public const double ChairJointNewtons = 4.0e7d;

        /// <summary>Air gap between the backrest and the ring wall, m.</summary>
        public const float ChairWallGap = 0.02f;

        /// <summary>Smallest bore radius that leaves room for the chair and its swing-in, m.</summary>
        public static float ChairMinBoreRadius
        {
            get
            {
                ChairTemplate chair = Chair;
                float rear = chair != null ? chair.RearReach : ChairFallbackRadius;
                float baseRadius = chair != null ? chair.BaseRadius : 0.36f;
                return rear + ChairWallGap + baseRadius;
            }
        }

        /// <summary>The smallest hull ring height that houses the chair, m.</summary>
        public static float ChairMinRingHeight
        {
            get
            {
                ChairTemplate chair = Chair;
                // The chair top must clear the ring rim / an auto lid; 4 cm is the
                // physical clearance (the old 8 cm made a 1.47 m deck fail by 1 cm).
                return (chair != null ? chair.Metrics.Height : ChairFallbackHeight) + 0.04f;
            }
        }

        /// <summary>Clamp the hatch radius for a given bore, m.</summary>
        public static float ClampFloorHole(float innerRadius, float holeRadius)
        {
            innerRadius = Mathf.Max(0.15f, innerRadius);
            return Mathf.Clamp(holeRadius, FloorMesh.MinHoleRadius(innerRadius),
                FloorMesh.MaxHoleRadius(innerRadius));
        }

        /// <summary>Smallest central-hole radius allowed for a given bore, m.</summary>
        public static float ShelfMinHoleRadius(float innerRadius)
        {
            return Mathf.Min(ShelfMesh.MinHoleRadius, Mathf.Max(0.02f, innerRadius) * 0.80f);
        }

        /// <summary>Deepest shelf that still leaves the service hole, m.</summary>
        public static float ShelfMaxDepth(float innerRadius)
        {
            innerRadius = Mathf.Max(0.05f, innerRadius);
            return Mathf.Max(0.02f, innerRadius - ShelfMinHoleRadius(innerRadius));
        }

        /// <summary>Shallowest useful shelf, m (small rings cannot use 0.2 m).</summary>
        public static float ShelfMinDepth(float innerRadius)
        {
            return Mathf.Min(ShelfMesh.MinDepth, ShelfMaxDepth(innerRadius));
        }

        /// <summary>Longest arc that fits the wall, m (the complete circle).</summary>
        public static float ShelfMaxArc(float innerRadius)
        {
            return 2f * Mathf.PI * Mathf.Max(0.05f, innerRadius);
        }

        // Physics placeholders
        private const double SeparatorSteelDensity = 7850d;

        /// <summary>Orion capsule mass (placeholder, like the engines), kg.</summary>
        private const double CapsuleMassKg = 10400d;

        /// <summary>One RCS block (matches FlightSystemsConfig.RcsDryKgPerBlock), kg.</summary>
        private const double RcsBlockMassKg = 15d;

        /// <summary>
        /// Top radius of the capsule's physics body (fraction of the bottom one):
        /// the capsule is a cone from the heat shield (Ø5 m) to the nose. This is
        /// enough for overlaps/rays; the exact silhouette comes from the visual.
        /// </summary>
        private const float CapsuleTopRadiusFraction = 0.38f;

        // Joint strengths, N: high enough that the rocket survives a drop from a
        // few metres; the separator is the weakest — it must break first.
        private const double EngineJointNewtons = 1.5e8d;
        private const double TankJointNewtons = 1.5e8d;
        private const double SeparatorJointNewtons = 3.0e7d;

        /// <summary>Display name of the part kind (for UI/icons/tooltips).</summary>
        public static string DisplayName(PartKind kind)
        {
            switch (kind)
            {
                case PartKind.Engine: return "Двигатель";
                case PartKind.FuelTank: return "Топливный бак";
                case PartKind.Capsule: return "Капсула Orion";
                case PartKind.RcsBlock: return "Блок РСУ";
                case PartKind.Fairing: return "Обтекатель";
                case PartKind.HullRing: return "Кольцо корпуса M-05";
                case PartKind.HullRingWindow: return "Кольцо корпуса M-05W · остекление";
                case PartKind.Shelf: return "Полка корпуса M-06";
                case PartKind.Floor: return "Пол корпуса M-07";
                case PartKind.HullCap: return "Крышка корпуса M-08";
                case PartKind.Chair: return "Кресло оператора M-09";
                case PartKind.Ladder: return "Лестница M-10";
                case PartKind.Tv: return "Телевизор M-12";
                case PartKind.Joystick: return "Джойстик управления M-13";
                case PartKind.Porthole: return "Иллюминатор верхний M-11";
                default: return "Отделитель";
            }
        }

        /// <summary>
        /// Part name with the engine spec: the engine gets the model appended
        /// ("Engine AJ10-118K"), for other parts the spec is irrelevant.
        /// </summary>
        public static string DisplayName(PartKind kind, EngineSpec engine)
        {
            if (kind != PartKind.Engine || engine == null)
            {
                return DisplayName(kind);
            }

            return "Двигатель " + engine.DisplayName;
        }

        /// <summary>Clamp sizes to the allowed limits (otherwise mesh/physics break).</summary>
        public static void ClampSizes(PartKind kind, ref float radius, ref float height)
        {
            switch (kind)
            {
                case PartKind.FuelTank:
                    radius = Mathf.Clamp(radius, TankMinRadius, TankMaxRadius);
                    height = Mathf.Clamp(height, TankMinHeight, TankMaxHeight);
                    break;
                case PartKind.Separator:
                    radius = Mathf.Clamp(radius, SeparatorMinRadius, SeparatorMaxRadius);
                    height = ProceduralSeparator.Thickness;
                    break;
                case PartKind.Fairing:
                    radius = Mathf.Clamp(radius, SeparatorMinRadius, TankMaxRadius);
                    height = ProceduralSeparator.Thickness;
                    break;
                case PartKind.HullRing:
                    radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
                    height = Mathf.Clamp(height, HullRingMinHeight, HullRingMaxHeight);
                    break;
                case PartKind.HullRingWindow:
                    radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
                    height = Mathf.Clamp(height, HullRingMinHeight, HullRingMaxHeight);
                    break;
                case PartKind.Shelf:
                    radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
                    height = ShelfThickness;
                    break;
                case PartKind.Floor:
                    radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
                    height = FloorThickness;
                    break;
                case PartKind.HullCap:
                    // The lid takes the host ring's radius; the slot value is
                    // only the demo size.
                    radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
                    height = MeasureHullCap(radius).Height;
                    break;
                case PartKind.Porthole:
                    // The plate takes the host's radius; the height here is the default-glass demo.
                    radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
                    height = MeasurePorthole(radius).Height;
                    break;
                case PartKind.Chair:
                    // Fixed by the model: the chair is not resizable.
                    radius = MeasureChair().Radius;
                    height = MeasureChair().Height;
                    break;
                case PartKind.Ladder:
                    // The wall supplies the radius and the drag the length; the slot
                    // value is only the demo size.
                    radius = Mathf.Clamp(radius, LadderMesh.MinWallRadius, HullRingMaxRadius);
                    height = LadderDefaultBelow + LadderMesh.GrabHeight;
                    break;
                case PartKind.Tv:
                    // The host ring supplies the bend radius; the panel size is fixed.
                    radius = Mathf.Clamp(radius, TvMesh.MinBoreRadius, HullRingMaxRadius);
                    height = TvMesh.Height;
                    break;
                case PartKind.Joystick:
                    // Fixed by the model: the joystick is not resizable.
                    radius = MeasureJoystick().Radius;
                    height = MeasureJoystick().Height;
                    break;
                case PartKind.Capsule:
                    // Capsule sizes are fixed by the model — leave them alone.
                    break;
                case PartKind.RcsBlock:
                    // Fixed model: one block is 1.12 m across and 0.72 m deep.
                    radius = 0.56f;
                    height = 1.12f;
                    break;
                default:
                    radius = 1f;
                    height = 1f;
                    break;
            }
        }

        /// <summary>Metrics for the given sizes (engine — from its model template).</summary>
        public static PartMetrics Measure(PartKind kind, float sizeA, float sizeB, EngineTemplate engine)
        {
            return Measure(kind, TankForm.Cylinder, sizeA, sizeA, sizeB, null, engine);
        }

        /// <summary>
        /// Metrics for the given sizes (engine — from its model template).
        /// For the tank: form — cylinder or cone, bottomRadius/topRadius — end
        /// radii (the top one is ignored for a cylinder), height — length.
        /// </summary>
        public static PartMetrics Measure(
            PartKind kind, TankForm form, float bottomRadius, float topRadius, float height,
            EngineTemplate engine)
        {
            return Measure(kind, form, bottomRadius, topRadius, height, null, engine);
        }

        /// <summary>
        /// Same as Measure above, but with a tank load:
        /// tank mass is computed from the load (TankMassModel). null —
        /// the default load from the PropellantLoads registry.
        /// </summary>
        public static PartMetrics Measure(
            PartKind kind, TankForm form, float bottomRadius, float topRadius, float height,
            PropellantLoad load, EngineTemplate engine)
        {
            switch (kind)
            {
                case PartKind.FuelTank:
                {
                    float radius = Mathf.Clamp(bottomRadius, TankMinRadius, TankMaxRadius);
                    bool cone = form == TankForm.Cone;
                    float top = Mathf.Clamp(cone ? topRadius : radius, TankMinRadius, TankMaxRadius);
                    height = Mathf.Clamp(height, TankMinHeight, TankMaxHeight);

                    // Tank mass from form, size and load: volume,
                    // wall metal (with a bulkhead), insulation and propellant —
                    // in TankMassModel (volume/area — from ProceduralFuelTank).
                    TankMassInfo info = TankMassModel.Compute(radius, top, height, load, 1d);
                    return new PartMetrics(radius, top, height, height * 0.5f, 0f, height,
                        info.TotalMassKg, TankJointNewtons, 1e12d,
                        info.DryMassKg, info.PropellantMassKg, info.VolumeM3, info.Load);
                }

                case PartKind.Separator:
                {
                    float radius = Mathf.Clamp(bottomRadius, SeparatorMinRadius, SeparatorMaxRadius);
                    float thickness = ProceduralSeparator.Thickness;
                    // Solid ribbed disc: mass from the same feature set the mesh is built from.
                    double mass = ProceduralSeparator.MetalVolume(radius) * SeparatorSteelDensity;
                    return new PartMetrics(radius, radius, thickness, 0f, -thickness * 0.5f, thickness * 0.5f, mass, SeparatorJointNewtons, 1e12d);
                }

                case PartKind.Fairing:
                    // Base plate only; the shell mass is added by MeasureFairing as sections are built.
                    return MeasureFairing(bottomRadius, 0d);

                case PartKind.HullRing:
                    return MeasureHullRing(bottomRadius, height, false);

                case PartKind.HullRingWindow:
                    return MeasureHullRingWindow(bottomRadius, height, false);

                case PartKind.Shelf:
                    return MeasureShelf(bottomRadius, ShelfDefaultArc, ShelfDefaultDepth);

                case PartKind.Floor:
                    return MeasureFloor(bottomRadius, FloorDefaultHole);

                case PartKind.HullCap:
                    return MeasureHullCap(bottomRadius);

                case PartKind.Porthole:
                    return MeasurePorthole(bottomRadius);

                case PartKind.Chair:
                    // The chair's dimensions are fixed by the model.
                    return MeasureChair();

                case PartKind.Ladder:
                    return MeasureLadderDefault();

                case PartKind.Tv:
                    return MeasureTv(bottomRadius);

                case PartKind.Joystick:
                    // The joystick's dimensions are fixed by the model.
                    return MeasureJoystick();

                case PartKind.Capsule:
                    // Dimensions come from the model (CapsuleTemplate); input numbers are irrelevant.
                    return Capsule != null ? Capsule.Metrics : default;

                case PartKind.RcsBlock:
                    // Fixed model: one block, 15 kg (the flight model's RCS hardware
                    // mass). The pivot is the hull contact point, so the shape is
                    // centred on it and spans ±HalfHeight for the vessel bottom.
                    return new PartMetrics(
                        0.56f, 0.56f, 1.12f, 0f, -0.56f, 0.56f,
                        RcsBlockMassKg, TankJointNewtons, 1e12d);

                default:
                    return engine != null ? engine.Metrics : default;
            }
        }

        // ─── Hull ring (M-05) ────────────────────────────────────────────────

        /// <summary>Both variants share the M-05 placement, sizing and mass code.</summary>
        public static bool IsHullRing(PartKind kind)
        {
            return kind == PartKind.HullRing || kind == PartKind.HullRingWindow;
        }

        /// <summary>
        /// How a part mounted inside a hull ring takes its orientation.
        /// </summary>
        public enum InteriorOrientationMode
        {
            /// <summary>
            /// Global (site-axis) orientation: the aimed wall spot chooses only
            /// the position, never the facing; the player's MMB yaw turns the
            /// part about its own vertical axis. Default for new interior parts.
            /// </summary>
            Global = 0,

            /// <summary>
            /// Wall-relative orientation: the aimed wall angle/circumference sets
            /// the part frame, because the part is built around the bore (the arc
            /// shelf, the floor hatch, the ladder and the curved wall TV).
            /// </summary>
            Wall = 1,
        }

        /// <summary>
        /// Orientation policy for a part inside a hull ring. Only the parts
        /// explicitly listed here follow the wall circle; everything else — the
        /// M-09 chair and future interior furniture — keeps a global orientation
        /// and must not rotate just because it stands elsewhere around the ring.
        /// Add a kind to the Wall arm only when its mesh really bends around the bore.
        /// </summary>
        public static InteriorOrientationMode InteriorOrientation(PartKind kind)
        {
            switch (kind)
            {
                case PartKind.Shelf:
                case PartKind.Floor:
                case PartKind.Ladder:
                case PartKind.Tv:
                    return InteriorOrientationMode.Wall;
                default:
                    return InteriorOrientationMode.Global;
            }
        }

        /// <summary>True for the interior kinds whose frame follows the ring wall.</summary>
        public static bool FollowsRingWall(PartKind kind)
        {
            return InteriorOrientation(kind) == InteriorOrientationMode.Wall;
        }

        /// <summary>
        /// Strict yaw (degrees, site frame) of an interior part: Wall kinds turn
        /// with <paramref name="wallAngle"/> (radians around the host ring axis,
        /// the same convention as ShelfAngle/FloorAngle), Global kinds ignore it
        /// and keep the hand's global yaw. <paramref name="globalYawDeg"/> is the
        /// MMB yaw added on top.
        /// </summary>
        public static float InteriorYawDegrees(PartKind kind, float wallAngle, float globalYawDeg)
        {
            return FollowsRingWall(kind)
                ? (-wallAngle * Mathf.Rad2Deg) + globalYawDeg
                : globalYawDeg;
        }

        /// <summary>
        /// Wall of a hull ring, m: outer skin + cavity + inner liner
        /// (16 + 96/106 + 16). Picking treats the ring as a hollow tube of this
        /// thickness; the bore is open, so a solid-body test would stop at the
        /// ring whose span contains the camera instead of the one under the aim.
        /// </summary>
        public static float HullRingWallThickness(PartKind kind)
        {
            return (2f * 0.016f) + (kind == PartKind.HullRingWindow
                ? HullRingMesh.WindowCavity
                : HullRingMesh.StandardCavity);
        }

        /// <summary>
        /// Hull ring metrics: radius and height are the part's own (slot preset);
        /// the mass follows the state: an open ring has no liner panels.
        /// </summary>
        public static PartMetrics MeasureHullRing(float radius, float height, bool sealedRing)
        {
            radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
            height = Mathf.Clamp(height, HullRingMinHeight, HullRingMaxHeight);
            double mass = ProceduralHullRing.EstimateMassKg(radius, height, sealedRing);
            return new PartMetrics(radius, radius, height, height * 0.5f, 0f, height,
                mass, TankJointNewtons, 1e12d);
        }

        /// <summary>
        /// Glazed hull ring (M-05W): same shell and flanges as the M-05, with the
        /// two window apertures cut out of the outer skin and glazed. Sealing
        /// welds the liner over the METAL sectors only — the glazing never changes.
        /// windowShare — share of the circumference the windows take (0.1–0.9).
        /// </summary>
        public static PartMetrics MeasureHullRingWindow(
            float radius, float height, bool sealedRing,
            float windowShare = HullRingWindowShareDefault)
        {
            radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
            height = Mathf.Clamp(height, HullRingMinHeight, HullRingMaxHeight);
            windowShare = Mathf.Clamp(windowShare, HullRingWindowShareMin, HullRingWindowShareMax);
            double mass = ProceduralHullRing.EstimateWindowMassKg(radius, height, sealedRing, windowShare);
            return new PartMetrics(radius, radius, height, height * 0.5f, 0f, height,
                mass, TankJointNewtons, 1e12d);
        }

        /// <summary>
        /// Metrics of either hull-ring variant (the builder treats them as one kind).
        /// </summary>
        public static PartMetrics MeasureHullRingKind(
            PartKind kind, float radius, float height, bool sealedRing,
            float windowShare = HullRingWindowShareDefault)
        {
            return kind == PartKind.HullRingWindow
                ? MeasureHullRingWindow(radius, height, sealedRing, windowShare)
                : MeasureHullRing(radius, height, sealedRing);
        }

        // ─── M-08 hull cap ───────────────────────────────────────────────────

        /// <summary>
        /// Shape of the lid for a ring of this radius. The cap shares the ring's
        /// flange overhang, bore and bolt count, so its mesh sits flush on any
        /// M-05/M-05W ring; the bore defaults to the plain ring's wall.
        /// </summary>
        public static HullCapShape HullCapShapeFor(float radius)
        {
            radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
            return new HullCapShape
            {
                Radius = radius,
                Overhang = HullCapOverhang,
                BoreRadius = Mathf.Max(0.05f, radius - HullRingWallThickness(PartKind.HullRing)),
                Segments = HullCapSegments,
                BoltCount = HullCapBolts,
                MetersPerTile = HullCapMetersPerTile,
            };
        }

        /// <summary>
        /// Hull-cap metrics. The pivot is the lid's BOTTOM (the gasket face that
        /// lands on the ring's top node); the mass is the mesh's own estimate and
        /// the builder sums it like any other part.
        /// </summary>
        public static PartMetrics MeasureHullCap(float radius)
        {
            HullCapShape shape = HullCapShapeFor(radius);
            HullCapDims dims = HullCapMesh.Measure(shape);
            double mass = HullCapMesh.EstimateMassKg(shape);
            return new PartMetrics(
                dims.Radius, dims.Radius, dims.Thickness, dims.Thickness * 0.5f,
                0f, dims.Thickness, mass, HullCapJointNewtons, 1e12d);
        }

        /// <summary>
        /// M-09 operator chair metrics, measured from the model at startup. The
        /// pivot is the floor under the pedestal, so Bottom is 0 and Center is
        /// the middle of the measured height. Radius is the widest horizontal
        /// reach (the backrest leans out), not a body of revolution; the precise
        /// box comes from the template in CreateVisual / ToPartDefinitions.
        /// </summary>
        public static PartMetrics MeasureChair()
        {
            ChairTemplate chair = Chair;
            if (chair != null)
            {
                return chair.Metrics;
            }

            return new PartMetrics(
                ChairFallbackRadius, ChairFallbackRadius, ChairFallbackHeight,
                ChairFallbackHeight * 0.5f, 0f, ChairFallbackHeight,
                ChairMassKg, ChairJointNewtons, 1e12d);
        }

        /// <summary>
        /// M-06 arc shelf metrics. innerRadius is the host ring's BORE radius
        /// (the shelf's outer edge); nothing here is a stack node. The pivot is
        /// the ring centre at deck height, so the body hangs down by one deck
        /// thickness and the mass centre sits at the sector's centroid. The
        /// radial centroid is carried separately as PhysicsCenterLocal.
        /// </summary>
        public static PartMetrics MeasureShelf(float innerRadius, float arcLength, float depth)
        {
            innerRadius = Mathf.Clamp(innerRadius, HullRingMinRadius, HullRingMaxRadius);
            float maxDepth = ShelfMaxDepth(innerRadius);
            depth = Mathf.Clamp(depth, ShelfMinDepth(innerRadius), maxDepth);
            arcLength = Mathf.Clamp(arcLength, ShelfMinArc, ShelfMaxArc(innerRadius));
            double mass = ShelfMesh.EstimateMassKg(innerRadius, depth, arcLength);
            float t = ShelfThickness;
            return new PartMetrics(innerRadius, innerRadius, t, -t * 0.5f, -t, 0f,
                mass, ShelfJointNewtons, 1e12d);
        }

        /// <summary>
        /// Radial offset of the shelf sector's mass centre from the ring axis, m.
        /// The centroid of an annular sector, not the mid-radius: a full deck ring
        /// balances on the axis (0), a short arc sits close to its radial middle.
        /// </summary>
        public static float ShelfMeshCenterRadius(float innerRadius, float depth, float arcLength)
        {
            float outer = Mathf.Max(0.05f, innerRadius);
            float inner = Mathf.Max(0.02f, outer - Mathf.Clamp(depth, 0.01f, outer - 0.01f));
            float angle = Mathf.Clamp(arcLength / outer, 1e-4f, 2f * Mathf.PI);
            if (angle >= (2f * Mathf.PI) - 1e-3f)
            {
                return 0f;
            }

            float half = angle * 0.5f;
            float denominator = (outer * outer) - (inner * inner);
            if (denominator < 1e-6f)
            {
                return outer;
            }

            float factor = (2f * Mathf.Sin(half)) / (3f * half);
            float centroid = factor * (((outer * outer * outer) - (inner * inner * inner)) / denominator);
            return Mathf.Clamp(centroid, inner, outer);
        }

        /// <summary>
        /// M-07 floor plate metrics. innerRadius is the host ring's BORE radius
        /// (the plate's outer edge); the hatches are cut from that disc. The pivot
        /// is the ring centre at deck height, so the plate hangs down by one deck
        /// thickness. The mass centre is carried separately as PhysicsCenterLocal.
        /// </summary>
        public static PartMetrics MeasureFloor(float innerRadius, float holeRadius)
        {
            innerRadius = Mathf.Clamp(innerRadius, 0.15f, HullRingMaxRadius);
            if (holeRadius <= 0f)
            {
                holeRadius = FloorDefaultHole;
            }

            holeRadius = ClampFloorHole(innerRadius, holeRadius);
            double mass = FloorMesh.EstimateMassKg(innerRadius, holeRadius);
            float t = FloorThickness;
            return new PartMetrics(innerRadius, innerRadius, t, -t * 0.5f, -t, 0f,
                mass, FloorJointNewtons, 1e12d);
        }

        /// <summary>
        /// Radial offset of the floor plate's mass centre from the ring axis, m.
        /// The hatch is at the part's local +X, so the centre sits at -X; a plate
        /// with a negligible hatch balances on the axis.
        /// </summary>
        public static float FloorMeshCenterRadius(float innerRadius, float holeRadius)
        {
            return FloorMesh.CenterRadius(
                Mathf.Clamp(innerRadius, 0.15f, HullRingMaxRadius),
                ClampFloorHole(innerRadius, holeRadius));
        }

        /// <summary>Hull-ring materials (registered by the builder).</summary>
        public static Material HullRingHullMaterial { get; private set; }

        public static Material HullRingPrimerMaterial { get; private set; }

        public static Material HullRingLinerMaterial { get; private set; }

        public static Material HullRingSolderMaterial { get; private set; }

        public static Material HullRingSteelMaterial { get; private set; }

        /// <summary>External status band: green — cavity open, amber — liner sealed.</summary>
        public static Material HullRingIndicatorOpenMaterial { get; private set; }

        public static Material HullRingIndicatorSealedMaterial { get; private set; }

        // M-05W only: glazing, rubber gasket, bracket steel, recess and stencil.
        public static Material HullRingWindowGlassMaterial { get; private set; }

        /// <summary>Green line outline of the glazing under the aim (LineRenderer).</summary>
        public static Material HullRingWindowGlassOutlineMaterial { get; private set; }

        public static Material HullRingWindowGasketMaterial { get; private set; }

        public static Material HullRingWindowBracketMaterial { get; private set; }

        public static Material HullRingWindowRecessMaterial { get; private set; }

        public static Material HullRingWindowStencilMaterial { get; private set; }

        public static void RegisterHullRingMaterials(
            Material hull, Material primer, Material liner, Material solder, Material steel,
            Material indicatorOpen, Material indicatorSealed)
        {
            HullRingHullMaterial = hull;
            HullRingPrimerMaterial = primer;
            HullRingLinerMaterial = liner;
            HullRingSolderMaterial = solder;
            HullRingSteelMaterial = steel;
            HullRingIndicatorOpenMaterial = indicatorOpen;
            HullRingIndicatorSealedMaterial = indicatorSealed;
        }

        public static void RegisterHullRingWindowMaterials(
            Material glass, Material gasket, Material bracket, Material recess, Material stencil)
        {
            HullRingWindowGlassMaterial = glass;
            HullRingWindowGasketMaterial = gasket;
            HullRingWindowBracketMaterial = bracket;
            HullRingWindowRecessMaterial = recess;
            HullRingWindowStencilMaterial = stencil;
        }

        /// <summary>
        /// Create the five M-05 materials on demand (builder, icon renderer, edit-mode
        /// tests). Without this, a visual built before the builder's Awake gets null
        /// materials and renders pink.
        /// </summary>
        public static void EnsureHullRingMaterials()
        {
            if (HullRingHullMaterial != null)
            {
                return;
            }

            // Satin aluminium skin.
            Material hull = CreateHullRingMaterial(
                "HullRingHull", new Color(0.63f, 0.645f, 0.655f), 1f, 0.50f);

            // The cavity is a service channel for wires and pipes: dark zinc-chromate
            // primer, kept readable by a faint self-lit term instead of a black slot.
            Material primer = CreateHullRingMaterial(
                "HullRingPrimer", new Color(0.12f, 0.26f, 0.14f), 0f, 0.22f);
            primer.SetColor("_EmissiveColor", new Color(0.008f, 0.024f, 0.010f));
            primer.SetFloat("_EmissiveColorMode", 1f);
            primer.SetFloat("_EmissiveIntensity", 1f);

            // The sealed liner is the SAME paint as the hull lips (a smooth, monolithic
            // wall): no cream panels, no frames. Double-sided: it is a concave surface.
            Color linerColor = new Color(0.60f, 0.605f, 0.60f);
            Material liner = CreateHullRingMaterial("HullRingLiner", linerColor, 0f, 0.30f, true);
            liner.SetColor("_EmissiveColor", new Color(0.020f, 0.020f, 0.019f));
            liner.SetColor("_EmissiveColorLDR", new Color(0.020f, 0.020f, 0.019f));
            liner.SetFloat("_EmissiveColorMode", 1f);
            liner.SetFloat("_EmissiveIntensity", 1f);

            // Weld bead: liner colour. ProceduralHullRing lights it up for a moment
            // after the weld through a property block (_EmissiveColor), then it cools.
            Material solder = CreateHullRingMaterial("HullRingWeld", linerColor, 0f, 0.30f, true);
            solder.SetColor("_EmissiveColor", new Color(0.020f, 0.020f, 0.019f));
            solder.SetColor("_EmissiveColorLDR", new Color(0.020f, 0.020f, 0.019f));
            solder.SetFloat("_EmissiveColorMode", 1f);
            solder.SetFloat("_EmissiveIntensity", 1f);

            Material steel = CreateHullRingMaterial(
                "HullRingSteel", new Color(0.20f, 0.21f, 0.22f), 1f, 0.48f);

            // Legacy status-band materials. The band is gone; kept so the registry and
            // old probes still have something to point at.
            Material indicatorOpen = CreateHullRingMaterial(
                "HullRingIndicatorOpen", new Color(0.055f, 0.42f, 0.10f), 0f, 0.30f);
            Material indicatorSealed = CreateHullRingMaterial(
                "HullRingIndicatorSealed", new Color(0.72f, 0.36f, 0.055f), 0f, 0.30f);
            RegisterHullRingMaterials(hull, primer, liner, solder, steel, indicatorOpen, indicatorSealed);

            // M-05W window unit.
            Material glass = CreateHullRingGlassMaterial("HullRingWindowGlass");
            Material gasket = CreateHullRingMaterial(
                "HullRingWindowGasket", new Color(0.012f, 0.012f, 0.013f), 0f, 0.28f);
            Material bracket = CreateHullRingMaterial(
                "HullRingWindowFrame", new Color(0.34f, 0.35f, 0.37f), 1f, 0.58f);
            Material recess = CreateHullRingMaterial(
                "HullRingWindowRecess", new Color(0.010f, 0.011f, 0.013f), 0f, 0.20f);
            Material stencil = CreateHullRingMaterial(
                "HullRingWindowStencil", new Color(0.045f, 0.047f, 0.052f), 0f, 0.45f);
            RegisterHullRingWindowMaterials(glass, gasket, bracket, recess, stencil);
            HullRingWindowGlassOutlineMaterial = CreateHullRingGlassOutline();
        }

        // ─── M-06 shelf materials ───────────────────────────────────────────

        public static Material ShelfDeckMaterial { get; private set; }

        public static Material ShelfFrameMaterial { get; private set; }

        public static Material ShelfBoltMaterial { get; private set; }

        private static Texture2D shelfDeckTexture;

        /// <summary>
        /// Satin aluminium deck with a diamond tread pattern. The texture is a
        /// 0.5 m tile, so the mesh UVs stay metric and the tread keeps its
        /// physical size on a 2 m ledge and on a full 10 m deck ring.
        /// </summary>
        private static Texture2D CreateShelfDeckTexture()
        {
            if (shelfDeckTexture != null)
            {
                return shelfDeckTexture;
            }

            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = "ShelfDeckTread",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4,
                hideFlags = RuntimeAssetFlags.Generated,
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;

                    // Brushed aluminium base: fine streaks plus a slow rolling tone.
                    float streak = Mathf.Sin((u * 127f) + (v * 13f)) * 0.008f
                        + Mathf.Sin((u * 311f) - (v * 41f)) * 0.005f;
                    float tone = 0.012f * Mathf.Sin((u + (v * 0.35f)) * Mathf.PI * 6f);
                    float baseCol = 0.585f + streak + tone;

                    // Staggered diamond tread, 8 x 8 per 0.5 m tile (~62 mm).
                    float du = Mathf.Repeat(u * 8f, 1f) - 0.5f;
                    float dv = Mathf.Repeat(v * 8f, 1f) - 0.5f;
                    if ((Mathf.FloorToInt(v * 8f) & 1) == 1)
                    {
                        du = Mathf.Repeat((u * 8f) + 0.5f, 1f) - 0.5f;
                    }

                    // Diamond: |du| + |dv| rotated 45 degrees, softened at the rim.
                    float diamond = 1f - Mathf.Clamp01((Mathf.Abs(du) + Mathf.Abs(dv)) * 2.1f);
                    float ridge = diamond * diamond * (3f - (2f * diamond));
                    float sheen = Mathf.Clamp01((du * 0.5f) - (dv * 0.5f) + 0.5f);
                    baseCol += ridge * (0.050f + (0.060f * sheen));

                    baseCol = Mathf.Clamp01(baseCol);
                    pixels[(y * size) + x] = new Color32(
                        (byte)Mathf.RoundToInt(baseCol * 255f),
                        (byte)Mathf.RoundToInt(baseCol * 255f),
                        (byte)Mathf.RoundToInt((baseCol * 1.015f) * 255f),
                        255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            shelfDeckTexture = tex;
            return tex;
        }

        /// <summary>Create the shelf's three materials on demand (builder, icons, tests).</summary>
        public static void EnsureShelfMaterials()
        {
            if (ShelfDeckMaterial != null)
            {
                return;
            }

            Material deck = CreateHullRingMaterial("ShelfDeck", Color.white, 0.62f, 0.50f);
            if (deck != null)
            {
                deck.SetTexture("_BaseColorMap", CreateShelfDeckTexture());
                deck.SetColor("_BaseColor", Color.white);
            }

            Material frame = CreateHullRingMaterial(
                "ShelfFrame", new Color(0.145f, 0.155f, 0.165f), 0.86f, 0.44f);
            Material bolt = CreateHullRingMaterial(
                "ShelfBolt", new Color(0.66f, 0.67f, 0.69f), 1f, 0.68f);

            ShelfDeckMaterial = deck;
            ShelfFrameMaterial = frame;
            ShelfBoltMaterial = bolt ?? frame;
        }

        /// <summary>Give a shelf every material of the shared M-06 set.</summary>
        public static void ApplyShelfMaterials(ProceduralShelf shelf, Material fallbackDeck, Material fallbackFrame)
        {
            EnsureShelfMaterials();
            shelf.DeckMaterial = ShelfDeckMaterial != null ? ShelfDeckMaterial : fallbackDeck;
            shelf.FrameMaterial = ShelfFrameMaterial != null ? ShelfFrameMaterial : fallbackFrame;
            shelf.BoltMaterial = ShelfBoltMaterial != null ? ShelfBoltMaterial : shelf.FrameMaterial;
        }

        // ─── M-07 floor materials ───────────────────────────────────────────

        public static Material FloorDeckMaterial { get; private set; }

        public static Material FloorFrameMaterial { get; private set; }

        public static Material FloorSafetyMaterial { get; private set; }

        public static Material FloorBoltMaterial { get; private set; }

        private static Texture2D floorDeckTexture;
        private static Texture2D floorDeckNormal;
        private static float[] floorTreadHeights;

        /// <summary>Texture size of the deck tread (pixels per 0.55 m tile).</summary>
        private const int FloorTreadSize = 1024;

        /// <summary>Lugs per tile along one axis: 12 over 0.55 m is a 46 mm pitch, like a real tread plate.</summary>
        private const int FloorTreadCells = 12;

        /// <summary>
        /// Height of one tread-plate lug field at tile coordinates (0…1), 0…1.
        /// A square grid of raised elliptical lugs; neighbouring lugs run at
        /// +45° and −45° (a checkerboard), the classic «ромб» aluminium sheet.
        /// Every term is periodic over the tile, so the sheet repeats without a seam.
        /// </summary>
        private static float TreadLugHeight(float u, float v)
        {
            float x = u * FloorTreadCells;
            float y = v * FloorTreadCells;
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = (x - ix) - 0.5f;
            float fy = (y - iy) - 0.5f;

            // ±45°: the axis of the lug is the cell diagonal.
            const float c = 0.70710678f;
            float sign = (((ix + iy) & 1) == 0) ? 1f : -1f;
            float along = (fx * c) + (fy * c * sign);
            float across = (-fx * c * sign) + (fy * c);

            const float halfLength = 0.40f;
            const float halfWidth = 0.115f;
            float e = ((along * along) / (halfLength * halfLength))
                + ((across * across) / (halfWidth * halfWidth));
            return 1f - Mathf.SmoothStep(0.50f, 1.00f, e);
        }

        /// <summary>Lug heights for the whole tile, computed once and shared by albedo and normal.</summary>
        private static float[] GetFloorTreadHeights()
        {
            if (floorTreadHeights != null)
            {
                return floorTreadHeights;
            }

            int size = FloorTreadSize;
            var heights = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    heights[(y * size) + x] = TreadLugHeight((x + 0.5f) / size, v);
                }
            }

            floorTreadHeights = heights;
            return heights;
        }

        /// <summary>Cheap tileable hash noise in 0…1 (fine grain of rolled aluminium).</summary>
        private static float TileHash(int x, int y)
        {
            float n = Mathf.Sin((x * 12.9898f) + (y * 78.233f)) * 43758.5453f;
            return n - Mathf.Floor(n);
        }

        /// <summary>
        /// Satin rolled aluminium with a diamond tread. The lugs are slightly
        /// brighter on top with a darker root around them, over a very fine
        /// brushed grain and a slow, tileable tone drift (so a big deck is not a
        /// flat copy-paste of one tile). The tile is 0.55 m and the UVs are planar:
        /// the pattern keeps its real size on a 3 m and on a 10 m deck.
        /// </summary>
        private static Texture2D CreateFloorDeckTexture()
        {
            if (floorDeckTexture != null)
            {
                return floorDeckTexture;
            }

            int size = FloorTreadSize;
            float[] heights = GetFloorTreadHeights();
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = "FloorDeckDiamondTread",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = RuntimeAssetFlags.Generated,
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float lug = heights[(y * size) + x];

                    // Neighbour height: a dark root hugs the lug, a lit rim crowns it.
                    float up = heights[(((y + 1) % size) * size) + x];
                    float right = heights[(y * size) + ((x + 1) % size)];
                    float edge = Mathf.Clamp01(Mathf.Abs(lug - up) + Mathf.Abs(lug - right));

                    float value = 0.56f + (0.07f * lug) - (0.05f * edge * (1f - lug));

                    // Slow tone drift, periodic over the tile.
                    value += 0.012f * Mathf.Sin(((u * 2f) + (v * 1f)) * Mathf.PI * 2f);
                    value += 0.008f * Mathf.Sin(((u * 3f) - (v * 4f)) * Mathf.PI * 2f);

                    // Fine rolling streaks along one axis and a little grain.
                    value += 0.006f * Mathf.Sin(v * Mathf.PI * 2f * 64f);
                    value += (TileHash(x, y) - 0.5f) * 0.016f;

                    value = Mathf.Clamp01(value);
                    pixels[(y * size) + x] = new Color32(
                        (byte)Mathf.RoundToInt(value * 252f),
                        (byte)Mathf.RoundToInt(value * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(value * 1.02f) * 255f),
                        255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            floorDeckTexture = tex;
            return tex;
        }

        /// <summary>
        /// Tangent-space normal map of the same lugs, from the shared height field:
        /// each lug is a low rounded ridge that catches the sun on one side.
        /// </summary>
        private static Texture2D CreateFloorDeckNormal()
        {
            if (floorDeckNormal != null)
            {
                return floorDeckNormal;
            }

            int size = FloorTreadSize;
            const float strength = 5.0f;
            float[] heights = GetFloorTreadHeights();
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "FloorDeckDiamondTreadNormal",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = RuntimeAssetFlags.Generated,
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int yd = (y - 1 + size) % size;
                int yu = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xl = (x - 1 + size) % size;
                    int xr = (x + 1) % size;
                    float hL = heights[(y * size) + xl];
                    float hR = heights[(y * size) + xr];
                    float hD = heights[(yd * size) + x];
                    float hU = heights[(yu * size) + x];
                    Vector3 normal = new Vector3((hL - hR) * strength, (hD - hU) * strength, 1f).normalized;
                    pixels[(y * size) + x] = new Color32(
                        (byte)Mathf.RoundToInt(((normal.x * 0.5f) + 0.5f) * 255f),
                        (byte)Mathf.RoundToInt(((normal.y * 0.5f) + 0.5f) * 255f),
                        (byte)Mathf.RoundToInt(((normal.z * 0.5f) + 0.5f) * 255f),
                        255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            floorDeckNormal = tex;
            return tex;
        }

        /// <summary>Create the floor's materials on demand (builder, icons, tests).</summary>
        public static void EnsureFloorMaterials()
        {
            if (FloorDeckMaterial != null)
            {
                return;
            }

            EnsureShelfMaterials();

            Material deck = CreateHullRingMaterial(
                "FloorDeck", new Color(0.86f, 0.87f, 0.89f), 0.30f, 0.38f);
            if (deck != null)
            {
                deck.SetTexture("_BaseColorMap", CreateFloorDeckTexture());
                deck.SetColor("_BaseColor", new Color(0.86f, 0.87f, 0.89f));
                Texture2D normal = CreateFloorDeckNormal();
                if (normal != null)
                {
                    deck.SetTexture("_NormalMap", normal);
                    deck.SetFloat("_NormalScale", 0.85f);
                    deck.EnableKeyword("_NORMALMAP");
                }
            }

            Material frame = CreateHullRingMaterial(
                "FloorFrame", new Color(0.100f, 0.110f, 0.122f), 0.88f, 0.42f);
            Material safety = CreateHullRingMaterial(
                "FloorSafety", new Color(0.66f, 0.35f, 0.030f), 0f, 0.22f);

            FloorDeckMaterial = deck;
            FloorFrameMaterial = frame;
            FloorSafetyMaterial = safety;
            FloorBoltMaterial = ShelfBoltMaterial != null ? ShelfBoltMaterial : frame;
        }

        /// <summary>Give a floor every material of the shared M-07 set.</summary>
        public static void ApplyFloorMaterials(ProceduralFloor floor, Material fallbackDeck,
            Material fallbackFrame)
        {
            EnsureFloorMaterials();
            floor.DeckMaterial = FloorDeckMaterial != null ? FloorDeckMaterial : fallbackDeck;
            floor.FrameMaterial = FloorFrameMaterial != null ? FloorFrameMaterial : fallbackFrame;
            floor.SafetyMaterial = FloorSafetyMaterial != null ? FloorSafetyMaterial : floor.FrameMaterial;
            floor.BoltMaterial = FloorBoltMaterial != null ? FloorBoltMaterial : floor.FrameMaterial;
        }

        /// <summary>
        /// Green stroke for the glazing outline while the empty hand aims into a
        /// pane: an unlit line material, so it reads the same in shadow and in sun
        /// and does not touch the pane itself.
        /// </summary>
        private static Material CreateHullRingGlassOutline()
        {
            Shader shader = Shader.Find("HDRP/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("HDRP/Lit");
            }

            if (shader == null)
            {
                return null;
            }

            var material = new Material(shader)
            {
                name = "HullRingWindowGlassOutline",
                hideFlags = RuntimeAssetFlags.Generated
            };
            var green = new Color(0.25f, 1.6f, 0.55f, 1f);
            if (material.HasProperty("_UnlitColor"))
            {
                material.SetColor("_UnlitColor", green);
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", green);
            }

            if (material.HasProperty("_EmissiveColor"))
            {
                material.SetColor("_EmissiveColor", green);
            }

            // Double-sided: the band lies on the outer pane, and the player may be
            // standing inside the ring looking out through the same glass.
            material.SetFloat("_DoubleSidedEnable", 1f);
            if (material.HasProperty("_CullMode"))
            {
                material.SetFloat("_CullMode", 0f);
            }

            if (material.HasProperty("_CullModeForward"))
            {
                material.SetFloat("_CullModeForward", 0f);
            }

            material.EnableKeyword("_DOUBLESIDED_ON");
            material.enableInstancing = false;
            return material;
        }

        /// <summary>
        /// HDRP transparent glass that behaves like a pane, not like a decal.
        ///
        /// Physics, not paint:
        ///  * 10 mm low-iron float glass is clear: opacity 5 % (95 % of the
        ///    background passes) and a neutral, barely-green base colour. There
        ///    is no baked reflection anywhere in the albedo — a painted band
        ///    stays put while the eye moves, which is exactly what a window does
        ///    not do;
        ///  * the reflection is the HDRP Lit dielectric BRDF: F0 = 4 % at normal
        ///    incidence, rising to a mirror at grazing angles (Fresnel), with a
        ///    smooth GGX lobe. What it reflects is the local environment — the
        ///    realtime cube probe at the ring centre (HullRingCabinReflection).
        ///    The sun is the directional light's specular, so its glint appears
        ///    only at the true mirror direction;
        ///  * no clear coat: each pane is one air/glass interface in the mesh
        ///    (the two panes are the real double reflection), and a coat would
        ///    add a second 4 % Fresnel lobe on the same interface and double the
        ///    grazing brightness;
        ///  * _EnableBlendModePreserveSpecularLighting keeps the reflection at
        ///    full strength where the pane is nearly clear: the HDRP alpha blend
        ///    otherwise multiplies the whole shading by opacity.
        ///
        /// Alpha blend, NOT transmission: HDRP's transmission pass samples the
        /// opaque colour buffer only. This project's sky is a set of transparent,
        /// camera-centred proxy domes, so transmission would show no sky through
        /// the pane. Alpha blending keeps the whole transparent stack.
        ///
        /// Render queue: the sky is a set of CAMERA-CENTRED proxy spheres, not a
        /// skybox. The atmosphere (3000 own / 3005 foreign), star field (3001),
        /// star discs (3003…3012) and clouds (3050) have their bounds centre on
        /// the camera, so in the same queue they sort as "closer" than the pane
        /// and paint over it. Glazing must be drawn after every one of them.
        /// </summary>
        private const int HullRingWindowGlassQueue = 3100;

        private static Material CreateHullRingGlassMaterial(string name)
        {
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                Debug.LogError("[HullRing] шейдер HDRP/Lit не найден.");
                return null;
            }

            var material = new Material(shader) { name = name, hideFlags = RuntimeAssetFlags.Generated };
            // The alpha is the opacity of the pane, not a tint: 0.05 leaves 95 %
            // of the view through it and adds 5 % of the glass's own (clear)
            // shading. The colour is a whisper of green from the iron in real
            // float glass, far below a visible film.
            material.SetColor("_BaseColor", new Color(0.94f, 0.99f, 0.97f, 0.05f));
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 0.98f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.SetFloat("_SurfaceType", 1f);
            material.SetFloat("_BlendMode", 0f);
            material.SetFloat("_SrcBlend", 1f);
            material.SetFloat("_DstBlend", 10f);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_CullMode", 0f);
            material.SetFloat("_CullModeForward", 0f);
            material.SetFloat("_DoubleSidedEnable", 1f);
            material.SetFloat("_DoubleSidedNormalMode", 0f);
            material.EnableKeyword("_DOUBLESIDED_ON");
            material.SetFloat("_AlphaCutoffEnable", 0f);
            material.SetFloat("_TransmissionEnable", 0f);
            material.SetFloat("_TransmissionMask", 0f);
            material.SetFloat("_EnableFogOnTransparent", 1f);
            material.SetFloat("_EnableBlendModePreserveSpecularLighting", 1f);
            material.SetFloat("_ReceivesSSR", 0f);
            material.SetFloat("_ReceivesSSRTransparent", 0f);
            material.SetFloat("_TransparentSortPriority", 0f);
            material.SetFloat("_CoatMask", 0f);
            material.SetFloat("_CoatSmoothness", 0f);
            material.DisableKeyword("_CLEARCOAT");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.EnableKeyword("_ENABLE_FOG_ON_TRANSPARENT");
            material.EnableKeyword("_DISABLE_SSR_TRANSPARENT");
            material.SetShaderPassEnabled("TransparentDepthPrepass", false);
            material.SetShaderPassEnabled("TransparentDepthPostpass", false);
            material.SetShaderPassEnabled("TransparentBackface", false);
            material.SetShaderPassEnabled("RayTracingPrepass", false);
            material.SetShaderPassEnabled("MOTIONVECTORS", false);
            // Clear glass transmits the sun: a solid shadow from the pane would
            // darken the cabin and the pad for no physical reason.
            material.SetShaderPassEnabled("ShadowCaster", false);
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = HullRingWindowGlassQueue;
            material.enableInstancing = true;
            return material;
        }

        private static Material CreateHullRingMaterial(
            string name, Color color, float metallic, float smoothness, bool doubleSided = false)
        {
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                Debug.LogError("[HullRing] шейдер HDRP/Lit не найден.");
                return null;
            }

            var material = new Material(shader) { name = name, hideFlags = RuntimeAssetFlags.Generated };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            if (doubleSided)
            {
                // The liner is a concave surface seen from inside the ring: a
                // single-sided HDRP material culls it and the cavity shows through.
                material.SetFloat("_DoubleSidedEnable", 1f);
                material.SetFloat("_CullMode", 0f);
                material.SetFloat("_CullModeForward", 0f);
                material.SetFloat("_DoubleSidedNormalMode", 0f);
                material.EnableKeyword("_DOUBLESIDED_ON");
            }

            material.enableInstancing = true;
            return material;
        }

        // ─── Fairing ─────────────────────────────────────────────────────────

        /// <summary>Plate / shell materials of the fairing (registered by the builder).</summary>
        public static Material FairingPlateMaterial { get; private set; }

        public static Material FairingShellMaterial { get; private set; }

        public static void RegisterFairingMaterials(Material plate, Material shell)
        {
            FairingPlateMaterial = plate;
            FairingShellMaterial = shell;
        }

        /// <summary>
        /// Fairing base plate metrics (a 40 mm disc like the separator, pivot in the middle). The mass is
        /// the plate plus the whole shell, so draft mass, ΔV and the flight model see the fairing.
        /// </summary>
        public static PartMetrics MeasureFairing(float plateRadius, double shellMassKg)
        {
            float radius = Mathf.Clamp(plateRadius, SeparatorMinRadius, TankMaxRadius);
            float thickness = ProceduralSeparator.Thickness;
            double mass = FairingShell.PlateMassKg(radius) + shellMassKg;
            return new PartMetrics(radius, radius, thickness, 0f, -thickness * 0.5f, thickness * 0.5f,
                mass, TankJointNewtons, 1e12d);
        }

        /// <summary>
        /// Tall metrics for the inventory icon and preview only: CreateVisual sees Height &gt; 1 and draws a
        /// demo shell on the plate so the icon shows a fairing, not a flat disc.
        /// </summary>
        public static PartMetrics MeasureFairingIcon(float plateRadius)
        {
            float radius = Mathf.Clamp(plateRadius, SeparatorMinRadius, TankMaxRadius);
            float height = radius * 3.2f;
            return new PartMetrics(radius, radius, height, height * 0.5f, 0f, height, 0d, TankJointNewtons, 1e12d);
        }

        // ─── Visual ──────────────────────────────────────────────────────────

        /// <summary>
        /// Capsule template (Orion): prefab and dimensions measured from the meshes
        /// (pivot — bottom on the axis center, like the engine). Registered by the
        /// builder at startup (RegisterCapsule): there is a single capsule per
        /// catalog, so there is no need to carry it through every CreateVisual/Measure call.
        /// </summary>
        public sealed class CapsuleTemplate
        {
            public GameObject Prefab;
            public PartMetrics Metrics;
            public Vector3 ModelOffset;
        }

        /// <summary>Capsule template; null — not registered (no prefab in the scene).</summary>
        public static CapsuleTemplate Capsule { get; private set; }

        /// <summary>
        /// Measure the capsule from the prefab (once, at builder startup). Dimensions
        /// are world-space, like for engines; the physics body is a cone from the heat
        /// shield (bottom radius) to the nose (top radius — fraction CapsuleTopRadiusFraction).
        /// </summary>
        public static void RegisterCapsule(GameObject prefab)
        {
            if (prefab == null)
            {
                Capsule = null;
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

            var center = new Vector3(
                (bounds.min.x + bounds.max.x) * 0.5f,
                0f,
                (bounds.min.z + bounds.max.z) * 0.5f);
            float height = Mathf.Max(0.05f, bounds.size.y);
            float radius = Mathf.Max(0.05f, Mathf.Max(bounds.size.x, bounds.size.z) * 0.5f);
            float topRadius = radius * CapsuleTopRadiusFraction;

            Capsule = new CapsuleTemplate
            {
                Prefab = prefab,
                Metrics = new PartMetrics(
                    radius, topRadius, height, height * 0.5f, 0f, height,
                    CapsuleMassKg, TankJointNewtons, 1e12d),
                ModelOffset = new Vector3(-center.x, -bounds.min.y, -center.z),
            };
        }

        /// <summary>
        /// M-09 operator chair template: the imported prefab and its measured
        /// frame. The model is authored with 1 unit = 1 m and its pivot on the
        /// floor under the pedestal, so the pivot is not recentred in X/Z —
        /// only a model born above or below its own floor is lifted.
        /// </summary>
        public sealed class ChairTemplate
        {
            public GameObject Prefab;
            public PartMetrics Metrics;
            public Vector3 ModelOffset;

            /// <summary>Pedestal footprint radius about the pivot, m.</summary>
            public float BaseRadius;

            /// <summary>How far the backrest reaches behind the pivot, m.</summary>
            public float RearReach;

            /// <summary>How far the seat front reaches ahead of the pivot, m.</summary>
            public float FrontReach;

            /// <summary>Full width (X) and depth (Z) of the measured bounds, m.</summary>
            public float Width;
            public float Depth;

            /// <summary>Centre of the measured bounds along the part's Z, m.</summary>
            public float CenterZ;
        }

        /// <summary>Chair template; null — not registered (no prefab in the scene).</summary>
        public static ChairTemplate Chair { get; private set; }

        /// <summary>
        /// Measure the chair from its prefab (once, at builder startup). The
        /// model's origin is the placement pivot: the pedestal centre on the
        /// floor. Nothing is recentred horizontally — a chair rotates about its
        /// own pedestal, not about its bounding box.
        /// </summary>
        public static void RegisterChair(GameObject prefab)
        {
            if (prefab == null)
            {
                Chair = null;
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

            float height = Mathf.Max(0.05f, bounds.size.y);
            float widest = Mathf.Max(
                Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x),
                Mathf.Abs(bounds.min.z), Mathf.Abs(bounds.max.z));
            float widestAtBase = Mathf.Max(
                Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x));

            Chair = new ChairTemplate
            {
                Prefab = prefab,
                Metrics = new PartMetrics(
                    widest, widest, height, height * 0.5f, 0f, height,
                    ChairMassKg, ChairJointNewtons, 1e12d),
                ModelOffset = new Vector3(0f, -bounds.min.y, 0f),
                BaseRadius = Mathf.Max(0.05f, widestAtBase),
                RearReach = Mathf.Max(0.05f, -bounds.min.z),
                FrontReach = Mathf.Max(0.05f, bounds.max.z),
                Width = Mathf.Max(0.05f, bounds.size.x),
                Depth = Mathf.Max(0.05f, bounds.size.z),
                CenterZ = bounds.center.z,
            };
        }

        /// <summary>
        /// RCS block model (Models/Parts/RCS): a saddle-mounted thruster block. Registered
        /// by the builder at startup; CreateVisual puts four of them around every fuel tank.
        /// </summary>
        public static GameObject RcsBlock { get; private set; }

        /// <summary>Register the RCS block model (null — tanks without visual RCS).</summary>
        public static void RegisterRcsBlock(GameObject prefab)
        {
            RcsBlock = prefab;
        }

        /// <summary>
        /// Legacy: the authored Blender model of the M-05W. The glazed ring is procedural
        /// now (see ProceduralHullRing), so the model is only remembered, never
        /// instantiated or measured. The builder still calls this with its scene field.
        /// </summary>
        public static GameObject HullRingWindowModel { get; private set; }

        public static void RegisterHullRingWindowModel(GameObject prefab)
        {
            HullRingWindowModel = prefab;
        }

        /// <summary>Give a ring every material of the shared hull-ring set.</summary>
        public static void ApplyHullRingMaterials(ProceduralHullRing ring, Material fallbackSide, Material fallbackCap)
        {
            ring.HullMaterial = HullRingHullMaterial != null ? HullRingHullMaterial : fallbackSide;
            ring.PrimerMaterial = HullRingPrimerMaterial != null ? HullRingPrimerMaterial : fallbackCap;
            ring.LinerMaterial = HullRingLinerMaterial != null ? HullRingLinerMaterial : fallbackCap;
            ring.SolderMaterial = HullRingSolderMaterial != null ? HullRingSolderMaterial : fallbackSide;
            ring.SteelMaterial = HullRingSteelMaterial != null ? HullRingSteelMaterial : fallbackSide;
            ring.FrameMaterial = HullRingWindowBracketMaterial;
            ring.GlassMaterial = HullRingWindowGlassMaterial;
            ring.GlassOutlineMaterial = HullRingWindowGlassOutlineMaterial;
            ring.GasketMaterial = HullRingWindowGasketMaterial;
            ring.RecessMaterial = HullRingWindowRecessMaterial;
        }

        /// <summary>Assembled part visual: pivot root and its renderers.</summary>
        public sealed class PartVisual
        {
            public GameObject Root;
            public Renderer[] Renderers;

            private Material[][] natural;
            private Material painted;

            /// <summary>Remember the original materials (to restore after the ghost).</summary>
            public void CaptureNatural()
            {
                natural = new Material[Renderers.Length][];
                for (int i = 0; i < Renderers.Length; i++)
                {
                    natural[i] = Renderers[i] != null ? Renderers[i].sharedMaterials : null;
                }

                painted = null;
            }

            /// <summary>Paint all renderers with one material (ghost/invalid).</summary>
            public void SetMaterial(Material material)
            {
                // Called every frame by the placement ghost: skip the repaint when
                // the paint has not changed (a placed ring has ~90 renderers).
                // A procedural visual rebuilds itself in OnEnable and writes its
                // natural sharedMaterials back: re-activating a hidden ghost would
                // leave it grey while "painted" still names the ghost material, so
                // verify the first renderer really carries that paint.
                bool stillPainted = painted == material;
                if (stillPainted && Renderers != null && Renderers.Length > 0 && Renderers[0] != null)
                {
                    Material[] first = Renderers[0].sharedMaterials;
                    stillPainted = first.Length > 0 && first[0] == material;
                }

                if (stillPainted)
                {
                    return;
                }

                painted = material;
                for (int i = 0; i < Renderers.Length; i++)
                {
                    if (Renderers[i] == null)
                    {
                        continue;
                    }

                    var materials = new Material[Renderers[i].sharedMaterials.Length];
                    for (int m = 0; m < materials.Length; m++)
                    {
                        materials[m] = material;
                    }

                    Renderers[i].sharedMaterials = materials;
                }
            }

            /// <summary>Restore the original materials.</summary>
            public void RestoreNatural()
            {
                painted = null;
                if (natural == null)
                {
                    return;
                }

                for (int i = 0; i < Renderers.Length; i++)
                {
                    if (Renderers[i] != null && natural[i] != null)
                    {
                        Renderers[i].sharedMaterials = natural[i];
                    }
                }
            }
        }

        /// <summary>
        /// Player collision of a hull ring: a ring of convex boxes through the
        /// wall (24 sectors). The centre stays open, so the crew can walk inside;
        /// the box tops form the flange floor. A convex MeshCollider of the whole
        /// ring would fill the passage with a solid disc.
        /// </summary>
        private static void BuildHullRingWallColliders(Transform root, float radius, float height, float wall)
        {
            const int sectors = 24;
            float chord = 2f * radius * Mathf.Tan(Mathf.PI / sectors);
            float centerRadius = Mathf.Max(0.05f, radius - (wall * 0.5f));

            for (int i = 0; i < sectors; i++)
            {
                float angle = (Mathf.PI * 2f * i) / sectors;
                float ca = Mathf.Cos(angle);
                float sa = Mathf.Sin(angle);
                var go = new GameObject("HullRingWall " + (i + 1));
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(ca * centerRadius, height * 0.5f, sa * centerRadius);
                go.transform.localRotation = Quaternion.LookRotation(new Vector3(ca, 0f, sa), Vector3.up);

                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(chord, height, wall);
            }
        }

        /// <summary>
        /// How deep a deck collider has to hang below its walking surface (m).
        /// The plate is only the top of the part: the M-07 tray carries a ring
        /// girder, radial I-beams and a hatch coaming, and the M-06 shelf its own
        /// ribs — up to ~0.2 m below the sheet. A plate-only collider stopped the
        /// 1.45 m capsule with its eye (1.30 m) still inside that structure, so
        /// from below the deck could be entered with the camera: the underside
        /// read as a texture you can put your head through. The boxes keep their
        /// top at the deck (y = 0), so walking does not move; between the ribs the
        /// collider is a little deeper than the visible sheet, which no 0.5 m
        /// capsule can reach anyway (the gaps between ribs are 0.1–0.2 m).
        /// </summary>
        private static float DeckColliderDepth(Transform root, float plate)
        {
            MeshFilter filter = root.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            float under = mesh != null ? -mesh.bounds.min.y : 0f;
            return Mathf.Min(0.5f, Mathf.Max(Mathf.Max(0.02f, plate), under));
        }

        /// <summary>
        /// Player collision of the M-06 shelf: chord boxes across the arc. The
        /// boxes are flat on top (y = 0) and leave the central hole empty, so the
        /// crew can stand on the ledge and still drop through the service hole.
        /// They reach the bottom of the ribs (<see cref="DeckColliderDepth"/>), so
        /// the tray is solid from below as well.
        /// </summary>
        private static void BuildShelfColliders(Transform root, ProceduralShelf shelf)
        {
            float outer = Mathf.Max(0.1f, shelf.Radius);
            float inner = Mathf.Max(0.05f, shelf.InnerRadius);
            float depth = Mathf.Max(0.02f, outer - inner);
            float angle = Mathf.Clamp(shelf.ArcLength / outer, 0.01f, Mathf.PI * 2f);
            float rMid = (outer + inner) * 0.5f;
            int count = Mathf.Clamp(Mathf.CeilToInt((angle * rMid) / 0.55f), 1, 128);
            float step = angle / count;
            float chord = (2f * rMid * Mathf.Sin(step * 0.5f)) * 1.03f;
            float thickness = DeckColliderDepth(root, shelf.Thickness);

            for (int i = 0; i < count; i++)
            {
                float a = -angle * 0.5f + ((i + 0.5f) * step);
                var go = new GameObject("ShelfDeck " + (i + 1));
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(
                    rMid * Mathf.Cos(a), -thickness * 0.5f, rMid * Mathf.Sin(a));
                go.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);

                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(depth, thickness, chord);
            }
        }

        /// <summary>
        /// Player collision of the M-07 floor. Two layers:
        ///  * a gap-free polar grid of flat boxes. Each box is sized at its ring's
        ///    OUTER radius, so neighbours overlap instead of opening radial
        ///    cracks (mid-radius chords left 7–10 cm slits at the rim);
        ///  * a tight lip along the keyhole, one box per ~0.10 m of the cut,
        ///    whose inner face sits under the raised 50 mm hatch trim. A grid
        ///    cell that would intrude into the cut is subdivided until it is
        ///    either clear of the trim or fully under the lip, so the hatch edge
        ///    has no invisible step.
        /// The hatch stays walk-through; the deck surface is flat at y = 0 and the
        /// cells reach the bottom of the understructure (girder, I-beams, coaming
        /// lip — see <see cref="DeckColliderDepth"/>).
        /// </summary>
        private static void BuildFloorColliders(Transform root, ProceduralFloor floor)
        {
            float outer = Mathf.Max(0.1f, floor.Radius);
            float h = Mathf.Clamp(floor.HoleRadius,
                FloorMesh.MinHoleRadius(outer), FloorMesh.MaxHoleRadius(outer));
            float c = Mathf.Max(0.02f, outer - (FloorMesh.SlotReach * h));
            float thickness = DeckColliderDepth(root, Mathf.Max(0.02f, floor.Thickness));

            // The trim is TrimWidth wide and 22 mm proud: a collider edge under
            // it is physically blocked, so the cell step is never a visible ledge.
            float trimCover = Mathf.Max(0.01f, FloorMesh.TrimWidth - 0.001f);
            float lipWidth = 0.20f;
            float lipOuter = trimCover + lipWidth;

            var collision = new GameObject("FloorCollision");
            collision.transform.SetParent(root, false);

            int angular = Mathf.Clamp(Mathf.CeilToInt((2f * Mathf.PI * outer) / 0.55f), 16, 96);
            int radial = Mathf.Clamp(Mathf.RoundToInt(outer / 0.45f), 2, 12);
            float step = (2f * Mathf.PI) / angular;
            float dr = outer / radial;

            for (int ring = 0; ring < radial; ring++)
            {
                float rMid = (ring + 0.5f) * dr;
                float r1 = (ring + 1) * dr;
                float halfChord = r1 * Mathf.Sin(step * 0.5f) * 1.03f;
                for (int i = 0; i < angular; i++)
                {
                    float angle = (i + 0.5f) * step;
                    AddFloorCell(collision.transform, "FloorDeck " + (ring + 1) + "-" + (i + 1),
                        rMid, 0f, angle, dr * 0.51f, halfChord, thickness,
                        c, h, trimCover, lipOuter, 0);
                }
            }

            BuildFloorHatchLip(collision.transform, c, h, outer, thickness, trimCover, lipWidth);
        }

        /// <summary>One grid rectangle, subdivided only where it meets the hatch.</summary>
        private static void AddFloorCell(Transform parent, string name, float rCenter, float tangent,
            float angle, float halfRadial, float halfChord, float thickness,
            float cutCenter, float cutHole, float trimCover, float lipOuter, int depth)
        {
            SampleFloorBox(rCenter, tangent, angle, halfRadial, halfChord, cutCenter, cutHole,
                out float min, out float max);
            if (min >= trimCover)
            {
                CreateFloorBox(parent, name, rCenter, tangent, angle, halfRadial, halfChord, thickness);
                return;
            }

            if (max <= lipOuter)
            {
                // Wholly inside the lip band: the cut lip already covers it.
                return;
            }

            if (depth >= 5 || (halfRadial < 0.02f && halfChord < 0.02f))
            {
                return;
            }

            // Split in the cell's own radial/tangential frame: the four children
            // tile the parent rectangle exactly, so no new gap appears.
            float hx = halfRadial * 0.5f;
            float hz = halfChord * 0.5f;
            for (int ix = -1; ix <= 1; ix += 2)
            {
                for (int iz = -1; iz <= 1; iz += 2)
                {
                    AddFloorCell(parent, name + (ix > 0 ? "o" : "i") + (iz > 0 ? "p" : "m"),
                        rCenter + (ix * hx), tangent + (iz * hz), angle, hx, hz, thickness,
                        cutCenter, cutHole, trimCover, lipOuter, depth + 1);
                }
            }
        }

        private static void CreateFloorBox(Transform parent, string name, float rCenter, float tangent,
            float angle, float halfRadial, float halfChord, float thickness)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            float ca = Mathf.Cos(angle);
            float sa = Mathf.Sin(angle);
            go.transform.localPosition = new Vector3(
                (rCenter * ca) - (tangent * sa),
                -thickness * 0.5f,
                (rCenter * sa) + (tangent * ca));
            go.transform.localRotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);

            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(halfRadial * 2f, thickness, halfChord * 2f);
        }

        /// <summary>Min/max signed distance from a grid rectangle to the hatch cut.</summary>
        private static void SampleFloorBox(float rCenter, float tangent, float angle,
            float halfRadial, float halfChord, float c, float h, out float min, out float max)
        {
            float ca = Mathf.Cos(angle);
            float sa = Mathf.Sin(angle);
            min = float.MaxValue;
            max = float.MinValue;
            const int n = 4;
            for (int iu = 0; iu <= n; iu++)
            {
                float u = Mathf.Lerp(-halfRadial, halfRadial, iu / (float)n);
                float r = rCenter + u;
                for (int iv = 0; iv <= n; iv++)
                {
                    float v = tangent + Mathf.Lerp(-halfChord, halfChord, iv / (float)n);
                    float x = (r * ca) - (v * sa);
                    float z = (r * sa) + (v * ca);
                    float d = FloorCutDistance(x, z, c, h);
                    if (d < min)
                    {
                        min = d;
                    }

                    if (d > max)
                    {
                        max = d;
                    }
                }
            }
        }

        /// <summary>
        /// One flat box per hatch-cut segment, its inner face under the trim.
        /// The path is the lower slot side, the head's far half and the upper
        /// slot side — the exact boundary of the keyhole.
        /// </summary>
        private static void BuildFloorHatchLip(Transform parent, float c, float h, float outer,
            float thickness, float trimCover, float lipWidth)
        {
            float mouthX = Mathf.Sqrt(Mathf.Max(0.0001f, (outer * outer) - (h * h)));
            float slotLength = Mathf.Max(0.01f, outer - c);
            int slotSeg = Mathf.Clamp(Mathf.CeilToInt(slotLength / 0.10f), 2, 20);
            int headSeg = Mathf.Clamp(Mathf.CeilToInt((Mathf.PI * h) / 0.10f), 8, 40);

            var points = new List<Vector2>(slotSeg * 2 + headSeg + 2);
            var inward = new List<Vector2>(points.Capacity);

            for (int i = 0; i <= slotSeg; i++)
            {
                points.Add(new Vector2(Mathf.Lerp(mouthX, c, i / (float)slotSeg), -h));
                inward.Add(new Vector2(0f, 1f));
            }

            for (int i = 1; i <= headSeg; i++)
            {
                float a = (-0.5f * Mathf.PI) - (Mathf.PI * (i / (float)headSeg));
                float ca = Mathf.Cos(a);
                float sa = Mathf.Sin(a);
                points.Add(new Vector2(c + (ca * h), sa * h));
                inward.Add(new Vector2(-ca, -sa));
            }

            for (int i = 1; i <= slotSeg; i++)
            {
                points.Add(new Vector2(Mathf.Lerp(c, mouthX, i / (float)slotSeg), h));
                inward.Add(new Vector2(0f, -1f));
            }

            var lip = new GameObject("FloorHatchLip");
            lip.transform.SetParent(parent, false);

            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector2 p0 = points[i];
                Vector2 p1 = points[i + 1];
                Vector2 segment = p1 - p0;
                float length = segment.magnitude;
                if (length < 1e-5f)
                {
                    continue;
                }

                Vector2 tangent = segment / length;
                Vector2 outward = -(inward[i] + inward[i + 1]).normalized;
                Vector2 mid = (p0 + p1) * 0.5f;
                Vector2 offset = mid + (outward * (trimCover + (lipWidth * 0.5f)));

                var go = new GameObject("FloorLip");
                go.transform.SetParent(lip.transform, false);
                go.transform.localPosition = new Vector3(offset.x, -thickness * 0.5f, offset.y);
                go.transform.localRotation = Quaternion.LookRotation(
                    new Vector3(-tangent.x, 0f, -tangent.y), Vector3.up);

                var box = go.AddComponent<BoxCollider>();
                // 17 mm over each end: adjacent lip boxes meet on a chord, and
                // without the overlap their outer corners leave a ~2 cm radial
                // sliver at every seam.
                box.size = new Vector3(lipWidth, thickness, length + 0.034f);
            }
        }

        /// <summary>
        /// Signed distance from a point to the keyhole cut: positive on the deck,
        /// negative inside the opening (local +X is the hatch).
        /// </summary>
        private static float FloorCutDistance(float x, float z, float center, float hole)
        {
            float dx = x - center;
            float head = Mathf.Sqrt((dx * dx) + (z * z)) - hole;
            float slot = Mathf.Max(center - x, Mathf.Abs(z) - hole);
            return Mathf.Min(head, slot);
        }

        /// <summary>
        /// Build the part visual for ready metrics. Original materials are
        /// captured; the ghost overlay is painted separately (SetMaterial).
        /// withCollider: placed parts get a collider marked with VesselPartCollider
        /// (the player cannot pass through the vessel): the capsule by its
        /// dimensions, and a conical tank gets a convex mesh of its side; the
        /// placement ghost and previews get no collider.
        /// </summary>
        public static PartVisual CreateVisual(
            PartKind kind, PartMetrics metrics, EngineTemplate engine,
            Material tankSide, Material tankCap, Material separatorMaterial, Transform parent,
            bool withCollider = true, bool hullRingSealed = false,
            float hullRingWindowShare = HullRingWindowShareDefault,
            float shelfArc = 0f, float shelfDepth = 0f, float floorHole = 0f, int ladderMode = 0,
            float portholeBezelDegrees = 0f)
        {
            var root = new GameObject(DisplayName(kind, engine != null ? engine.Spec : null));
            root.transform.SetParent(parent, false);

            switch (kind)
            {
                case PartKind.FuelTank:
                {
                    var tank = root.AddComponent<ProceduralFuelTank>();
                    tank.Radius = metrics.Radius;
                    tank.TopRadius = metrics.TopRadius > 0.01f ? metrics.TopRadius : metrics.Radius;
                    tank.Height = metrics.Height;
                    tank.Material = tankSide;
                    tank.CapMaterial = tankCap != null ? tankCap : tankSide;
                    tank.Rebuild();
                    break;
                }

                case PartKind.Separator:
                {
                    var separator = root.AddComponent<ProceduralSeparator>();
                    separator.Radius = metrics.Radius;
                    separator.Material = separatorMaterial;
                    separator.Rebuild();
                    break;
                }

                case PartKind.Fairing:
                {
                    var fairing = root.AddComponent<ProceduralFairing>();
                    fairing.PlateRadius = metrics.Radius;
                    fairing.PlateMaterial = FairingPlateMaterial != null ? FairingPlateMaterial : separatorMaterial;
                    fairing.ShellMaterial = FairingShellMaterial != null ? FairingShellMaterial : fairing.PlateMaterial;
                    fairing.BuildColliders = withCollider;
                    fairing.Shell = metrics.Height > 1f
                        ? FairingShell.CreateDemo(metrics.Radius, metrics.Height)
                        : new FairingShell();
                    fairing.Rebuild();
                    break;
                }

                case PartKind.HullRing:
                case PartKind.HullRingWindow:
                {
                    // M-05 and M-05W are one procedural part: the glazed ring is the same
                    // wall with two window units (frame, gaskets, two panes) cut into it.
                    EnsureHullRingMaterials();
                    var ring = root.AddComponent<ProceduralHullRing>();
                    ring.Radius = metrics.Radius;
                    ring.Height = metrics.Height;
                    ring.Windows = kind == PartKind.HullRingWindow ? 2 : 0;
                    ring.WindowShare = hullRingWindowShare;
                    ring.Cavity = kind == PartKind.HullRingWindow
                        ? HullRingMesh.WindowCavity : HullRingMesh.StandardCavity;
                    ring.Sealed = hullRingSealed;
                    ApplyHullRingMaterials(ring, tankSide, tankCap);
                    ring.Rebuild();
                    break;
                }

                case PartKind.Shelf:
                {
                    EnsureShelfMaterials();
                    float wall = Mathf.Clamp(metrics.Radius, HullRingMinRadius, HullRingMaxRadius);
                    float arc = shelfArc > 0f ? shelfArc : ShelfDefaultArc;
                    float depth = shelfDepth > 0f ? shelfDepth : ShelfDefaultDepth;
                    var shelf = root.AddComponent<ProceduralShelf>();
                    shelf.Radius = wall;
                    shelf.ArcLength = Mathf.Clamp(arc, ShelfMinArc, ShelfMaxArc(wall));
                    shelf.Depth = Mathf.Clamp(depth, ShelfMinDepth(wall), ShelfMaxDepth(wall));
                    shelf.Thickness = metrics.Height > 0.005f ? metrics.Height : ShelfThickness;
                    ApplyShelfMaterials(shelf, tankCap != null ? tankCap : tankSide, tankSide);
                    shelf.Rebuild();
                    break;
                }

                case PartKind.Floor:
                {
                    EnsureFloorMaterials();
                    float wall = Mathf.Clamp(metrics.Radius, 0.15f, HullRingMaxRadius);
                    float hole = floorHole > 0f ? floorHole : FloorDefaultHole;
                    // Built inactive and rebuilt once with the final size: adding
                    // the component to an active object ran OnEnable with the
                    // default disc, then the real Rebuild repeated the build.
                    root.SetActive(false);
                    var floor = root.AddComponent<ProceduralFloor>();
                    floor.Radius = wall;
                    floor.HoleRadius = ClampFloorHole(wall, hole);
                    floor.Thickness = metrics.Height > 0.005f ? metrics.Height : FloorThickness;
                    ApplyFloorMaterials(floor, tankCap != null ? tankCap : tankSide, tankSide);
                    floor.Rebuild();
                    root.SetActive(true);
                    break;
                }

                case PartKind.HullCap:
                {
                    // The lid as a CATALOG part: a standalone ProceduralHullCap
                    // with no Host. The pivot is the lid's bottom, which sits on
                    // the ring's top node; the component builds both the mesh and
                    // its convex prism collider. Built inactive so OnEnable runs
                    // once, with the real fields and collider flag already set.
                    EnsureHullRingMaterials();
                    HullCapShape shape = HullCapShapeFor(metrics.Radius);
                    root.SetActive(false);
                    var cap = root.AddComponent<ProceduralHullCap>();
                    cap.Radius = shape.Radius;
                    cap.Overhang = shape.Overhang;
                    cap.BoreRadius = shape.BoreRadius;
                    cap.Segments = shape.Segments;
                    cap.BoltCount = shape.BoltCount;
                    cap.TextureMetersPerTile = shape.MetersPerTile;
                    cap.PlateMaterial = HullRingHullMaterial != null ? HullRingHullMaterial : tankSide;
                    cap.CeilingMaterial = HullRingLinerMaterial != null
                        ? HullRingLinerMaterial : cap.PlateMaterial;
                    cap.SteelMaterial = HullRingSteelMaterial != null
                        ? HullRingSteelMaterial : cap.PlateMaterial;
                    cap.GasketMaterial = HullRingWindowGasketMaterial != null
                        ? HullRingWindowGasketMaterial : cap.SteelMaterial;
                    cap.BuildCollider = withCollider;
                    root.SetActive(true);
                    break;
                }

                case PartKind.Porthole:
                    // floorHole carries the glass radius (0 - the default for this ring);
                    // portholeBezelDegrees carries the cone angle (0 - default 30°).
                    BuildPortholeVisual(root, metrics, floorHole, tankSide, withCollider,
                        portholeBezelDegrees);
                    break;

                case PartKind.Chair:
                {
                    // The imported operator chair. The prefab keeps its authored
                    // axes (OBJ is Y-up, front +Z); only the floor offset moves it
                    // onto the pivot. No procedural rebuild — the model is the part.
                    ChairTemplate chair = Chair;
                    if (chair == null || chair.Prefab == null)
                    {
                        break;                           // model not registered — root only
                    }

                    GameObject model = UnityEngine.Object.Instantiate(chair.Prefab, root.transform);
                    model.transform.localPosition = chair.ModelOffset;
                    break;
                }

                case PartKind.Ladder:
                {
                    EnsureLadderMaterials();
                    var ladder = root.AddComponent<ProceduralLadder>();
                    ladder.Length = metrics.Height;
                    ladder.Above = metrics.Top;
                    ladder.WallRadius = metrics.Radius;
                    ladder.Mount = (LadderMount)Mathf.Clamp(ladderMode, 0, 2);
                    ApplyLadderMaterials(ladder, tankCap != null ? tankCap : tankSide, tankSide);
                    ladder.Rebuild();
                    break;
                }

                case PartKind.Tv:
                {
                    EnsureTvMaterials();
                    var tv = root.AddComponent<ProceduralTv>();
                    tv.Radius = Mathf.Clamp(metrics.Radius, TvMesh.MinBoreRadius, HullRingMaxRadius);
                    ApplyTvMaterials(tv, tankSide, tankCap != null ? tankCap : tankSide);
                    tv.Rebuild();
                    break;
                }

                case PartKind.Joystick:
                {
                    // The imported joystick lever. Its prefab keeps the authored
                    // Lever_Pivot → Lever_Twist → Lever_Stick hierarchy for tilt and
                    // twist; only the base-centre offset is applied here.
                    JoystickTemplate joystick = Joystick;
                    if (joystick == null || joystick.Prefab == null)
                    {
                        break;                           // model not registered — root only
                    }

                    GameObject model = UnityEngine.Object.Instantiate(joystick.Prefab, root.transform);
                    model.transform.localPosition = joystick.ModelOffset;
                    break;
                }

                case PartKind.Capsule:
                {
                    if (Capsule == null || Capsule.Prefab == null)
                    {
                        break;                           // capsule not registered — root only
                    }

                    GameObject model = UnityEngine.Object.Instantiate(Capsule.Prefab, root.transform);
                    OperatorMonitorLayout.Apply(model);
                    // Do NOT touch the model rotation: the prefab root carries a
                    // Blender axis conversion, like the engines — zeroing it lays the capsule on its side.
                    model.transform.localPosition = Capsule.ModelOffset;
                    break;
                }

                case PartKind.RcsBlock:
                {
                    if (RcsBlock == null)
                    {
                        break;                           // model not registered — root only
                    }

                    // The FBX root carries the Blender axis conversion; the extra 180°
                    // yaw puts the model's outward axis (-Z after import) along the
                    // part's +Z, so a part rotation is LookRotation(outward, up) and
                    // the model origin (hull contact point) sits on the part pivot.
                    var pose = new GameObject("RCS Block Model");
                    pose.transform.SetParent(root.transform, false);
                    pose.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    GameObject block = UnityEngine.Object.Instantiate(RcsBlock, pose.transform, false);
                    block.transform.localPosition = Vector3.zero;

                    // Five nozzles feed the flight model: the factory reads markers on
                    // the part visual and gets thrust/torque from their transforms.
                    // Marker forward is the exhaust, the force is backwards.
                    for (int i = 0; i < RcsBlockPlacement.NozzleMouths.Length; i++)
                    {
                        var nozzle = new GameObject("RCS Nozzle " + (i + 1));
                        nozzle.transform.SetParent(root.transform, false);
                        nozzle.transform.localPosition = RcsBlockPlacement.NozzleMouths[i];
                        Vector3 exhaust = RcsBlockPlacement.NozzleExhausts[i];
                        Vector3 up = Mathf.Abs(Vector3.Dot(exhaust, Vector3.up)) > 0.9f
                            ? Vector3.forward
                            : Vector3.up;
                        nozzle.transform.localRotation = Quaternion.LookRotation(exhaust, up);

                        var marker = nozzle.AddComponent<Galilego.Flight.FlightMountMarker>();
                        marker.Kind = Galilego.Flight.ThrusterKind.Rcs;
                        marker.ThrustN = RcsBlockPlacement.NozzleThrustN;
                        marker.IspSeconds = RcsBlockPlacement.NozzleIspSeconds;
                        marker.PropellantKg = RcsBlockPlacement.NozzlePropellantKg;
                    }

                    break;
                }

                default:
                {
                    if (engine == null || engine.Prefab == null)
                    {
                        break;                           // no model — part root only
                    }

                    GameObject model = UnityEngine.Object.Instantiate(engine.Prefab, root.transform);
                    // Do NOT touch the model rotation: the FBX root carries a 270° X
                    // rotation (mesh data is in Blender axes) — zeroing it lays the engine on its side.
                    model.transform.localPosition = engine.ModelOffset;
                    break;
                }
            }

            var visual = new PartVisual
            {
                Root = root,
                Renderers = root.GetComponentsInChildren<Renderer>(true)
            };
            visual.CaptureNatural();

            if (withCollider && metrics.Radius > 0.01f && kind != PartKind.RcsBlock)
            {
                if (kind == PartKind.Shelf)
                {
                    ProceduralShelf shelf = root.GetComponent<ProceduralShelf>();
                    if (shelf != null)
                    {
                        // The deck is an annular sector: one convex box per chord
                        // segment gives the player an exact flat walking surface
                        // and leaves the central hole open.
                        BuildShelfColliders(root.transform, shelf);
                    }
                }
                else if (kind == PartKind.Floor)
                {
                    ProceduralFloor floor = root.GetComponent<ProceduralFloor>();
                    if (floor != null)
                    {
                        // Polar cells, each a flat box; cells touching the keyhole
                        // are omitted so the hatch stays walk-through.
                        BuildFloorColliders(root.transform, floor);
                    }
                }
                else if (kind == PartKind.HullCap || kind == PartKind.Porthole)
                {
                    // The lid built its own convex prism collider in
                    // ProceduralHullCap.RefreshCollider. A capsule or the full
                    // mesh would not fit: the lid is a 4 cm disc of the bore size.
                }
                else if (kind == PartKind.Chair)
                {
                    // Furniture: one box around the pedestal, seat and leaning
                    // backrest. A capsule would bulge into the bore and a mesh
                    // collider of a 10k-vertex model is far too fine for a prop
                    // the player only bumps into.
                    ChairTemplate chair = Chair;
                    var box = root.AddComponent<BoxCollider>();
                    if (chair != null)
                    {
                        box.size = new Vector3(chair.Width, chair.Metrics.Height, chair.Depth);
                        box.center = new Vector3(0f, chair.Metrics.Height * 0.5f, chair.CenterZ);
                    }
                    else
                    {
                        box.size = new Vector3(metrics.Radius * 2f, metrics.Height, metrics.Radius * 2f);
                        box.center = new Vector3(0f, metrics.Height * 0.5f, 0f);
                    }

                    // Furniture is a wall, not a step: the player bumps into the
                    // chair but does not stand on its seat (the capsule is taller
                    // than the seat anyway, and a walkable 1.4 m box would let
                    // them climb into the backrest).
                    root.AddComponent<PlayerObstacleOnly>();
                }
                else if (kind == PartKind.Ladder)
                {
                    ProceduralLadder ladder = root.GetComponent<ProceduralLadder>();
                    if (ladder != null)
                    {
                        // Two thin rail boxes: the player cannot walk through the
                        // ladder, the rungs and the gap to the wall stay open.
                        BuildLadderColliders(root.transform, ladder);
                    }
                }
                else if (kind == PartKind.Tv)
                {
                    ProceduralTv tv = root.GetComponent<ProceduralTv>();
                    if (tv != null)
                    {
                        // Thin chord boxes against the wall: a panel is an obstacle,
                        // not a deck, and it must not wall off the ring bore.
                        BuildTvColliders(root.transform, tv);
                        root.AddComponent<PlayerObstacleOnly>();
                    }
                }
                else if (kind == PartKind.Joystick)
                {
                    // A small solid control stand: one box around the base and the
                    // upright lever. Generous enough to aim at the stick with the
                    // crosshair (the runtime grab ray uses this same collider).
                    JoystickTemplate joystick = Joystick;
                    float width = joystick != null ? joystick.Width : JoystickFallbackWidth;
                    float depth = joystick != null ? joystick.Depth : JoystickFallbackWidth;
                    float height = joystick != null ? joystick.Metrics.Height : JoystickFallbackHeight;
                    var box = root.AddComponent<BoxCollider>();
                    box.size = new Vector3(width, height, depth);
                    box.center = new Vector3(0f, height * 0.5f, 0f);
                    root.AddComponent<PlayerObstacleOnly>();
                }
                else if (kind == PartKind.Capsule)
                {
                    // Capsule: colliders from the model meshes (OrionCollisionBuilder):
                    // convex shell wedges, fine mesh around the hatch (the opening stays
                    // an opening), door box. Non-convex MeshColliders are unusable here:
                    // Physics.ComputePenetration ignores them.
                    if (!OrionCollisionBuilder.Build(root.transform))
                    {
                        // Fallback (the model lacks the required meshes): non-convex
                        // colliders per mesh. Meshes that already have a collider
                        // (monitor housings) are left alone.
                        MeshFilter[] modelMeshes = root.GetComponentsInChildren<MeshFilter>(true);
                        for (int i = 0; i < modelMeshes.Length; i++)
                        {
                            MeshFilter filter = modelMeshes[i];
                            if (filter.sharedMesh == null || filter.GetComponent<Collider>() != null)
                            {
                                continue;
                            }

                            var hull = filter.gameObject.AddComponent<MeshCollider>();
                            hull.sharedMesh = filter.sharedMesh;
                            hull.convex = false;
                        }
                    }
                }
                else
                {
                    MeshFilter filter = root.GetComponent<MeshFilter>();
                    if (PartCatalog.IsHullRing(kind))
                    {
                        // The ring is a hollow tube: a convex hull would seal the
                        // passage. Convex wall sectors keep the hole walkable and
                        // give the top flange a floor for the player. The glazed
                        // variant is 138 mm thick (16 outer + 106 cavity + 16 liner).
                        float wall = kind == PartKind.HullRingWindow ? 0.138f : 0.128f;
                        BuildHullRingWallColliders(root.transform, metrics.Radius, metrics.Height, wall);
                    }
                    else if ((kind == PartKind.FuelTank || kind == PartKind.Separator || kind == PartKind.Fairing)
                        && filter != null && filter.sharedMesh != null)
                    {
                        // Tank/separator: the procedural mesh is already the exact body
                        // (flat-capped cylinder/cone, thin ring). A primitive gets both
                        // wrong for the player: a CapsuleCollider puts a hemisphere on a
                        // flat tank top (the player sinks into the rim), and a short wide
                        // separator collapses into a sphere of its outer radius that fills
                        // the capsule hatch placed above it. The ring's convex hull is the
                        // flat disc the player should stand on.
                        var hull = root.AddComponent<MeshCollider>();
                        hull.convex = true;
                        hull.sharedMesh = filter.sharedMesh;
                    }
                    else
                    {
                        // Part collider for the player: a capsule by dimensions (axis — local Y).
                        var capsule = root.AddComponent<CapsuleCollider>();
                        capsule.direction = 1;
                        capsule.radius = metrics.Radius;
                        capsule.height = Mathf.Max(metrics.Height, metrics.Radius * 2f);
                        capsule.center = new Vector3(0f, metrics.Center, 0f);
                    }
                }

                root.AddComponent<VesselPartCollider>();

                // Real glass needs a real environment: the cabin cube probe exists
                // only for a placed glazed ring (colliders on), never for the
                // placement ghost or the hangar preview rig (colliders off).
                if (Application.isPlaying && kind == PartKind.HullRingWindow)
                {
                    ProceduralHullRing ring = root.GetComponent<ProceduralHullRing>();
                    if (ring != null && ring.HasWindows)
                    {
                        root.AddComponent<HullRingCabinReflection>();
                    }
                }
            }
            else
            {
                // Placement ghost and previews: the model's own colliders (e.g.
                // monitor housings inside the Orion capsule) must stay silent:
                // the ghost lives under the launch pad, whose SurfaceSite treats
                // them as site structures, so the ghost would catch its own volume
                // and block placement. They would also occlude the placement ray.
                Collider[] ownColliders = root.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < ownColliders.Length; i++)
                {
                    ownColliders[i].enabled = false;
                }
            }

            return visual;
        }

        /// <summary>
        /// Engine template: the model prefab and its dimensions measured from the
        /// meshes (pivot — bottom on the axis center), plus the spec (EngineSpec) —
        /// propellant pair, thrust, impulse, mass. Measured once at startup; the
        /// spec is matched by model name (EngineSpecs.MatchPrefab).
        /// </summary>
        public sealed class EngineTemplate
        {
            public EngineSpec Spec;
            public GameObject Prefab;
            public PartMetrics Metrics;
            public Vector3 ModelOffset;

            public static EngineTemplate Measure(GameObject prefab)
            {
                if (prefab == null)
                {
                    return null;
                }

                EngineSpec spec = EngineSpecs.MatchPrefab(prefab.name);
                if (spec == null)
                {
                    Debug.LogError("[Build] нет паспорта двигателя для модели «" + prefab.name
                        + "» — добавь запись в EngineSpecs.");
                    return null;
                }

                GameObject probe = UnityEngine.Object.Instantiate(prefab);
                probe.hideFlags = HideFlags.HideAndDontSave;
                probe.transform.position = Vector3.zero;
                Bounds bounds = MeasureWorldBounds(probe);
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(probe);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(probe);
                }

                var center = new Vector3(
                    (bounds.min.x + bounds.max.x) * 0.5f,
                    0f,
                    (bounds.min.z + bounds.max.z) * 0.5f);
                float height = Mathf.Max(0.05f, bounds.size.y);
                float radius = Mathf.Max(0.05f, Mathf.Max(bounds.size.x, bounds.size.z) * 0.5f);

                // Top radius from the vertices of the model's TOP quarter: nozzle
                // engines are a wide bell at the bottom and a narrow cluster of
                // units on top. Vertices are only available with Read/Write enabled
                // on the model; otherwise the bottom radius is used.
                // Radii are measured about the axis that ModelOffset later aligns
                // with the pivot (world zero would skew non-centered FBX meshes).
                float topRadius = MeasureTopRadius(probe, bounds, radius);

                return new EngineTemplate
                {
                    Spec = spec,
                    Prefab = prefab,
                    Metrics = new PartMetrics(radius, topRadius, height, height * 0.5f, 0f, height, spec.MassKg, EngineJointNewtons, 1e12d),
                    ModelOffset = new Vector3(-center.x, -bounds.min.y, -center.z),
                };
            }

            /// <summary>
            /// Radius of the top quarter of the bounds from the mesh vertices — an
            /// estimate of how the body tapers upward (engine: bell → cluster).
            /// Probe world coordinates (it stands at the origin): the bounds are also
            /// measured in world space, so differently scaled FBX nodes are accounted for.
            /// </summary>
            private static float MeasureTopRadius(GameObject probe, Bounds bounds, float radius)
            {
                float from = bounds.min.y + (bounds.size.y * 0.75f);
                bool any = false;
                float maxRadial = 0f;
                MeshFilter[] meshes = probe.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < meshes.Length; i++)
                {
                    Mesh mesh = meshes[i].sharedMesh;
                    if (mesh == null || !mesh.isReadable)
                    {
                        continue;
                    }

                    Vector3[] vertices = mesh.vertices;
                    Transform node = meshes[i].transform;
                    for (int v = 0; v < vertices.Length; v++)
                    {
                        Vector3 world = node.TransformPoint(vertices[v]);
                        if (world.y < from)
                        {
                            continue;
                        }

                        any = true;
                        // ModelOffset centers the model on its world bounds center,
                        // so the engine's mathematical axis here must be that center,
                        // not (0, 0, 0).
                        float dx = world.x - bounds.center.x;
                        float dz = world.z - bounds.center.z;
                        float radial = Mathf.Sqrt((dx * dx) + (dz * dz));
                        if (radial > maxRadial)
                        {
                            maxRadial = radial;
                        }
                    }
                }

                return any ? Mathf.Clamp(maxRadial, 0.05f, radius) : radius;
            }

            /// <summary>
            /// World bounds of the hierarchy. World, not local: the FBX model carries
            /// its unit scale (×100, centimeters) on the root node, and bounds computed
            /// in "root local axes" would lose that scale.
            /// </summary>
            internal static Bounds MeasureWorldBounds(GameObject root)
            {
                Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
                var bounds = new Bounds(Vector3.zero, Vector3.zero);
                bool has = false;
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null)
                    {
                        continue;
                    }

                    if (!has)
                    {
                        bounds = renderers[i].bounds;
                        has = true;
                    }
                    else
                    {
                        bounds.Encapsulate(renderers[i].bounds);
                    }
                }

                return bounds;
            }
        }
    }
}
