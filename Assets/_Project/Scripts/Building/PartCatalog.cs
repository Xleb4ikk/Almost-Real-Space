using System;
using System.Collections.Generic;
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
    public static class PartCatalog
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
                hideFlags = HideFlags.DontSave,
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
                hideFlags = HideFlags.DontSave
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
        /// HDRP transparent glass. Alpha blend, NOT transmission: HDRP's transmission
        /// pass makes the pane vanish when it is viewed from inside the ring (the player
        /// walks through the segment). Double-sided: one pane, both sides.
        ///
        /// The look is the same from outside and from inside (the old pane was green
        /// from one side and blue from the other: it tinted whatever was behind it, and
        /// behind it was the green cavity on one side and the sky on the other):
        ///  * a neutral smoky blue-grey tint, low alpha;
        ///  * a baked "sheen" texture: soft diagonal reflection bands and a slightly
        ///    denser, teal edge, so the pane reads as glass even over a flat background;
        ///  * smoothness 1 plus a clear coat for the real specular highlight;
        ///  * _EnableBlendModePreserveSpecularLighting keeps the highlight at full
        ///    strength where the pane is nearly clear.
        ///
        /// Render queue: the sky is a set of CAMERA-CENTRED proxy spheres, not a
        /// skybox. The atmosphere (3000 own / 3005 foreign), star field (3001),
        /// star discs (3003…3012) and clouds (3050) have their bounds centre on
        /// the camera, so in the same queue they sort as "closer" than the pane
        /// and paint over it. Glazing must be drawn after every one of them.
        /// </summary>
        private const int HullRingWindowGlassQueue = 3100;

        private static Texture2D hullRingGlassTexture;

        /// <summary>
        /// 256 x 256 glass sheen: base smoky tint with a diagonal reflection and a
        /// teal edge. u, v are 0..1 over the pane (the mesh writes them that way).
        /// </summary>
        private static Texture2D CreateHullRingGlassTexture()
        {
            if (hullRingGlassTexture != null)
            {
                return hullRingGlassTexture;
            }

            const int Size = 256;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, false)
            {
                name = "HullRingGlassSheen",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4,
                hideFlags = HideFlags.DontSave,
            };

            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                float v = (y + 0.5f) / Size;
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + 0.5f) / Size;

                    // Base: smoky blue-grey, nearly clear.
                    float r = 0.16f;
                    float g = 0.23f;
                    float b = 0.29f;
                    float a = 0.17f;

                    // Reflection bands: a wide soft one, a thin bright one, a faint wide one.
                    float s = (u * 0.82f) + (v * 0.57f);
                    float sheen = (0.85f * Band(s, 0.34f, 0.060f))
                        + (0.55f * Band(s, 0.455f, 0.014f))
                        + (0.30f * Band(s, 0.63f, 0.110f));
                    sheen *= Mathf.Lerp(0.55f, 1f, v);        // sky is brighter at the top
                    r = Mathf.Lerp(r, 0.88f, sheen);
                    g = Mathf.Lerp(g, 0.94f, sheen);
                    b = Mathf.Lerp(b, 1.00f, sheen);
                    a += 0.26f * sheen;

                    // Edge of the sheet: thicker glass looks denser and a little green.
                    float edge = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                    float rim = 1f - Mathf.Clamp01(edge / 0.06f);
                    rim *= rim;
                    r = Mathf.Lerp(r, 0.10f, rim * 0.6f);
                    g = Mathf.Lerp(g, 0.30f, rim * 0.6f);
                    b = Mathf.Lerp(b, 0.30f, rim * 0.6f);
                    a += 0.20f * rim;

                    pixels[(y * Size) + x] = new Color32(
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(r) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(g) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(b) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            hullRingGlassTexture = tex;
            return tex;
        }

        /// <summary>Smooth bell-shaped band of the given centre and half width.</summary>
        private static float Band(float s, float centre, float half)
        {
            float d = Mathf.Abs(s - centre) / half;
            if (d >= 1f)
            {
                return 0f;
            }

            float t = 1f - d;
            return t * t * (3f - (2f * t));
        }

        private static Material CreateHullRingGlassMaterial(string name)
        {
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                Debug.LogError("[HullRing] шейдер HDRP/Lit не найден.");
                return null;
            }

            var material = new Material(shader) { name = name, hideFlags = HideFlags.DontSave };
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BaseColorMap", CreateHullRingGlassTexture());
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 1f);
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
            material.SetFloat("_ReceivesSSR", 1f);
            material.SetFloat("_ReceivesSSRTransparent", 0f);
            material.SetFloat("_TransparentSortPriority", 0f);
            material.SetFloat("_CoatMask", 1f);
            material.SetFloat("_CoatSmoothness", 1f);
            material.EnableKeyword("_CLEARCOAT");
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

            var material = new Material(shader) { name = name, hideFlags = HideFlags.DontSave };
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
                if (painted == material)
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
        /// Player collision of the M-06 shelf: chord boxes across the arc. The
        /// boxes are flat on top (y = 0) and leave the central hole empty, so the
        /// crew can stand on the ledge and still drop through the service hole.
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

            for (int i = 0; i < count; i++)
            {
                float a = -angle * 0.5f + ((i + 0.5f) * step);
                var go = new GameObject("ShelfDeck " + (i + 1));
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(
                    rMid * Mathf.Cos(a), -shelf.Thickness * 0.5f, rMid * Mathf.Sin(a));
                go.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);

                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(depth, shelf.Thickness, chord);
            }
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
            float shelfArc = 0f, float shelfDepth = 0f)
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
