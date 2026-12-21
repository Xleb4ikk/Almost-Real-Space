using System.Collections;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

/// <summary>
/// Play-mode probe of the M-11 top porthole through the real builder:
/// aiming at a ring top, the in-hand ghost with the default glass, the left-drag
/// glass change (diameter step 0.1 m, clamped to the host), placement via
/// PlaceGhostedPart, the convex hull collider set (open reveal/dome cavity,
/// solid plate and glass), blueprint round-trip, and removal with the host ring.
///
///   unity command run_script --file AgentScripts/PortholePlayProbe.cs --entry PortholePlayProbe.Run
/// </summary>
public static class PortholePlayProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly StringBuilder Log = new StringBuilder();
    private static int failures;

    public static async Task<string> Run()
    {
        Log.Clear();
        failures = 0;

        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        SimulationRunner runner = Object.FindAnyObjectByType<SimulationRunner>();
        if (builder == null || builder.Zone == null || camera == null || runner == null)
        {
            return "missing scene refs";
        }

        for (int i = 0; i < 200 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        if (!builder.Zone.Ready)
        {
            return "zone never ready";
        }

        await Task.Delay(400);
        Vector3 prevCamPos = camera.transform.position;
        Quaternion prevCamRot = camera.transform.rotation;
        builder.ClearAll();
        builder.HasSelection = false;
        builder.UiOpen = false;

        try
        {
            Vector3 spawn = builder.Zone.VesselSpawnLocal;
            float padTop = builder.Zone.PadTopYAt(new Vector2(spawn.x, spawn.z));
            Vector3 basePoint = new Vector3(spawn.x, padTop, spawn.z);
            PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, false);
            PlacedPart ring = builder.AddPart(PartKind.HullRing, ringMetrics, basePoint, -1, false);
            Check("ring added", ring != null && builder.Parts.Count == 1);

            Vector3 topCentre = basePoint + new Vector3(0f, ringMetrics.Height, 0f);
            Vector3 eye = topCentre + new Vector3(0f, 2.6f, 1.6f);
            Aim(camera, builder, eye, topCentre - eye);

            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Porthole);
            Invoke(builder, "UpdatePlacement");

            Check("ghost visible at ring top", Field<bool>(builder, "ghostVisible"));
            Check("aim valid", builder.Aim.Valid, builder.Aim.Reason ?? "ok");
            Check("snap parent is ring 0",
                Field<bool>(builder, "lastSnapFound") && Field<BuildMath.SnapHit>(builder, "lastSnap").PartIndex == 0
                && Field<BuildMath.SnapHit>(builder, "lastSnap").OnTop);
            PartMetrics inHand = Field<PartMetrics>(builder, "lastMetrics");
            float defaultGlass = PartCatalog.PortholeDefaultGlass(ringMetrics.Radius);
            float maxGlass = PartCatalog.ClampPortholeGlass(ringMetrics.Radius, 99f);
            PartCatalog.PortholeGlassRange(ringMetrics.Radius, out float minGlass, out _);
            Check("in-hand radius follows host", Mathf.Abs(inHand.Radius - ringMetrics.Radius) < 1e-3f,
                inHand.Radius.ToString("F3"));
            Check("default glass in ghost", Mathf.Abs(Field<float>(builder, "lastPortholeGlass") - defaultGlass) < 1e-3f,
                Field<float>(builder, "lastPortholeGlass").ToString("F3"));
            PartCatalog.PartVisual ghost = Field<PartCatalog.PartVisual>(builder, "ghost");
            ProceduralPorthole ghostPorthole = ghost != null && ghost.Root != null
                ? ghost.Root.GetComponent<ProceduralPorthole>() : null;
            Check("ghost is a ProceduralPorthole", ghostPorthole != null
                && Mathf.Abs(ghostPorthole.GlassRadius - defaultGlass) < 1e-3f
                && ghost.Root.GetComponentsInChildren<MeshCollider>(true).Length == 0,
                ghostPorthole != null ? ghostPorthole.GlassRadius.ToString("F3") : "null");
            Check("default cone angle in ghost", ghostPorthole != null
                && Mathf.Abs(ghostPorthole.BezelDegrees - PartCatalog.PortholeBezelDefaultDegrees) < 1e-3f
                && Mathf.Abs(Field<float>(builder, "lastPortholeBezel")
                    - PartCatalog.PortholeBezelDefaultDegrees) < 1e-3f,
                ghostPorthole != null ? ghostPorthole.BezelDegrees.ToString("F1") : "null");

            // Vertical drag: pending cone angle = 45° → ghost and height follow with the same glass.
            SetField(builder, "stackPendingAngle", 45f);
            Invoke(builder, "UpdatePlacement");
            PartMetrics steeper = Field<PartMetrics>(builder, "lastMetrics");
            ghost = Field<PartCatalog.PartVisual>(builder, "ghost");
            ghostPorthole = ghost != null && ghost.Root != null ? ghost.Root.GetComponent<ProceduralPorthole>() : null;
            Check("drag sets the cone angle", Mathf.Abs(Field<float>(builder, "lastPortholeBezel") - 45f) < 1e-3f
                && ghostPorthole != null && Mathf.Abs(ghostPorthole.BezelDegrees - 45f) < 1e-3f,
                ghostPorthole != null ? ghostPorthole.BezelDegrees.ToString("F1") : "null");
            Check("steeper cone raises the part", steeper.Height > inHand.Height + 0.1f,
                inHand.Height.ToString("F3") + " -> " + steeper.Height.ToString("F3"));

            // Left drag: pending glass radius = 0.5 m (Ø 1.0 m) → ghost and metrics follow.
            SetField(builder, "stackPendingRadius", 0.5f);
            Invoke(builder, "UpdatePlacement");
            PartMetrics mid = Field<PartMetrics>(builder, "lastMetrics");
            ghost = Field<PartCatalog.PartVisual>(builder, "ghost");
            ghostPorthole = ghost != null && ghost.Root != null ? ghost.Root.GetComponent<ProceduralPorthole>() : null;
            Check("drag sets the glass radius", Mathf.Abs(Field<float>(builder, "lastPortholeGlass") - 0.5f) < 1e-3f
                && ghostPorthole != null && Mathf.Abs(ghostPorthole.GlassRadius - 0.5f) < 1e-3f,
                ghostPorthole != null ? ghostPorthole.GlassRadius.ToString("F3") : "null");
            Check("drag changes the height (dome follows glass)", mid.Height > inHand.Height + 0.02f
                || mid.Height < inHand.Height - 0.02f,
                inHand.Height.ToString("F3") + " -> " + mid.Height.ToString("F3"));

            // Drag past the top end: clamped to the host maximum.
            SetField(builder, "stackPendingRadius", 5f);
            Invoke(builder, "UpdatePlacement");
            PartMetrics big = Field<PartMetrics>(builder, "lastMetrics");
            Check("oversized drag clamps to host max",
                Mathf.Abs(Field<float>(builder, "lastPortholeGlass") - maxGlass) < 1e-3f,
                Field<float>(builder, "lastPortholeGlass").ToString("F3") + " max=" + maxGlass.ToString("F3"));
            Check("height follows the glass and angle",
                Mathf.Abs(big.Height - mid.Height) > 0.05f,
                mid.Height.ToString("F3") + " -> " + big.Height.ToString("F3"));

            SetField(builder, "stackPendingAngle", 999f);
            Invoke(builder, "UpdatePlacement");
            Check("oversized angle clamps to 60°",
                Mathf.Abs(Field<float>(builder, "lastPortholeBezel") - PartCatalog.PortholeBezelMaxDegrees) < 1e-3f,
                Field<float>(builder, "lastPortholeBezel").ToString("F1"));
            SetField(builder, "stackPendingAngle", 45f);
            Invoke(builder, "UpdatePlacement");
            big = Field<PartMetrics>(builder, "lastMetrics");

            Invoke(builder, "PlaceGhostedPart");
            Check("installed the porthole (2 parts)", builder.Parts.Count == 2, "count=" + builder.Parts.Count);
            if (builder.Parts.Count < 2)
            {
                return Dump("placement failed");
            }

            builder.HasSelection = false;
            PlacedPart port = builder.Parts[1];
            Check("installed kind", port.Kind == PartKind.Porthole);
            Check("parent link to ring", port.ParentIndex == 0 && port.ParentOnTop && ring.TopOccupied);
            Check("on ring top", Mathf.Abs(port.Pivot.y - topCentre.y) < 1e-3f,
                (port.Pivot.y - topCentre.y).ToString("F4"));
            Check("glass stored in FloorHole", Mathf.Abs(port.FloorHole - maxGlass) < 1e-3f,
                port.FloorHole.ToString("F3"));
            Check("cone angle stored in FloorAngle", Mathf.Abs(port.FloorAngle - 45f) < 1e-3f,
                port.FloorAngle.ToString("F1"));
            Check("metrics follow glass and angle", Mathf.Abs(port.Metrics.Height - big.Height) < 1e-3f
                && port.Metrics.MassKg > inHand.MassKg,
                port.Metrics.Height.ToString("F3") + " m " + port.Metrics.MassKg.ToString("F0") + " kg");

            ProceduralPorthole placed = port.Visual != null && port.Visual.Root != null
                ? port.Visual.Root.GetComponent<ProceduralPorthole>() : null;
            MeshRenderer placedRenderer = placed != null ? placed.GetComponent<MeshRenderer>() : null;
            MeshCollider[] placedColliderSet = placed != null
                ? placed.GetComponentsInChildren<MeshCollider>(true) : null;
            bool placedCollidersOk = placed != null
                && placed.GetComponent<MeshCollider>() == null
                && placedColliderSet != null && placedColliderSet.Length >= 40
                && System.Array.TrueForAll(placedColliderSet,
                    c => c != null && c.convex && c.enabled && c.sharedMesh != null);
            Check("placed visual built", placed != null
                && Mathf.Abs(placed.GlassRadius - maxGlass) < 1e-3f
                && Mathf.Abs(placed.BezelDegrees - 45f) < 1e-3f
                && Mathf.Abs(placed.Height - port.Metrics.Height) < 1e-3f
                && placedRenderer != null && placedRenderer.sharedMaterials.Length == PortholeMesh.SubmeshCount
                && placedCollidersOk,
                placed != null ? "H=" + placed.Height.ToString("F3")
                    + " hulls=" + (placedColliderSet != null ? placedColliderSet.Length : 0) : "null");

            // The collider is the real hollow body, not a solid block: the conical inner
            // wall (funnel) is solid, the cavity inside it and the dome are open from the
            // cabin, the plate ring and the glass are solid.
            if (placed != null)
            {
                Physics.SyncTransforms();
                PortholeDims pd = placed.Dims;
                Transform pt = placed.transform;
                float innerR = pd.SphereRadius - pd.GlassThickness;
                float midTheta = pd.EdgeAngle * 0.5f;
                float sinT = Mathf.Sin(midTheta);
                float cosT = Mathf.Cos(midTheta);
                var ownHits = new Collider[64];
                bool cavityFree = !PortholeOverlaps(
                    pt, pt.TransformPoint(new Vector3(0f, 0.08f, 0f)),
                    pt.TransformPoint(new Vector3(0f, 0.42f, 0f)), 0.22f, ownHits);
                Vector3 cavityPoint = pt.TransformPoint(new Vector3(
                    sinT * (innerR - 0.05f), pd.CenterY + (cosT * (innerR - 0.05f)), 0f));
                bool domeFree = !PortholeOverlaps(pt, cavityPoint, cavityPoint, 0.01f, ownHits);
                Vector3 glassPoint = pt.TransformPoint(new Vector3(
                    sinT * (innerR + 0.015f), pd.CenterY + (cosT * (innerR + 0.015f)), 0f));
                bool glassSolid = PortholeOverlaps(pt, glassPoint, glassPoint, 0.01f, ownHits);
                Vector3 platePoint = pt.TransformPoint(new Vector3(
                    Mathf.Lerp(pd.Glass, pd.Outer, 0.5f), 0.02f, 0f));
                bool plateSolid = PortholeOverlaps(pt, platePoint, platePoint, 0.02f, ownHits);
                float funnelY = pd.EdgeY * 0.5f;
                float funnelR = pd.Cap.SpigotInner
                    + ((pd.Glass - pd.Cap.SpigotInner) * 0.5f);
                Vector3 funnelWall = pt.TransformPoint(new Vector3(funnelR + 0.05f, funnelY, 0f));
                bool funnelSolid = PortholeOverlaps(pt, funnelWall, funnelWall, 0.01f, ownHits);
                Vector3 funnelFree = pt.TransformPoint(new Vector3(funnelR - 0.07f, funnelY, 0f));
                bool funnelOpen = !PortholeOverlaps(pt, funnelFree, funnelFree, 0.01f, ownHits);
                Check("porthole opening and dome cavity are free", cavityFree && domeFree,
                    "rest=" + cavityFree + " dome=" + domeFree);
                Check("porthole plate and glass are solid", glassSolid && plateSolid,
                    "glass=" + glassSolid + " plate=" + plateSolid);
                Check("porthole funnel wall is solid, inside it is open", funnelSolid && funnelOpen,
                    "wall=" + funnelSolid + " inside=" + funnelOpen);
            }

            // Blueprint round-trip restores the chosen glass diameter.
            ShipBlueprint bp = builder.CaptureBlueprint("PortholePlayProbe", null);
            builder.ClearAll();
            bool applied = builder.ApplyBlueprint(bp);
            Check("blueprint applies", applied && builder.Parts.Count == 2, "count=" + builder.Parts.Count);
            if (builder.Parts.Count == 2)
            {
                PlacedPart restored = builder.Parts[1];
                ProceduralPorthole restoredVisual = restored.Visual != null && restored.Visual.Root != null
                    ? restored.Visual.Root.GetComponent<ProceduralPorthole>() : null;
                Check("blueprint keeps the glass diameter and cone angle",
                    restored.Kind == PartKind.Porthole
                    && Mathf.Abs(restored.FloorHole - maxGlass) < 1e-3f
                    && Mathf.Abs(restored.FloorAngle - 45f) < 1e-3f
                    && restoredVisual != null && Mathf.Abs(restoredVisual.GlassRadius - maxGlass) < 1e-3f
                    && Mathf.Abs(restoredVisual.BezelDegrees - 45f) < 1e-3f
                    && Mathf.Abs(restored.Metrics.Height - port.Metrics.Height) < 1e-3f,
                    "FloorHole=" + restored.FloorHole.ToString("F3") + " FloorAngle="
                    + restored.FloorAngle.ToString("F1") + " H=" + restored.Metrics.Height.ToString("F3"));
            }

            // Removing the host ring removes the porthole with it.
            builder.RemoveAt(0);
            Check("ring removal takes the porthole", builder.Parts.Count == 0, "left=" + builder.Parts.Count);

            return Dump(failures == 0 ? "PASS" : "FAIL");
        }
        finally
        {
            builder.ClearAll();
            builder.HasSelection = false;
            camera.transform.position = prevCamPos;
            camera.transform.rotation = prevCamRot;
        }
    }

    /// <summary>Капсула (p1..p2, radius) пересекает коллайдеры иллюминатора?</summary>
    private static bool PortholeOverlaps(Transform porthole, Vector3 p1, Vector3 p2, float radius,
        Collider[] buffer)
    {
        int count = Physics.OverlapCapsuleNonAlloc(p1, p2, radius, buffer, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (buffer[i] != null && buffer[i].transform.IsChildOf(porthole))
            {
                return true;
            }
        }

        return false;
    }

    private static void Aim(Camera camera, SpacecraftBuilder builder, Vector3 eyeSite, Vector3 dirSite)
    {
        camera.transform.position = builder.Zone.SiteToRender(eyeSite);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(dirSite.normalized), builder.Zone.transform.up);
    }

    private static void Invoke(object target, string name)
    {
        MethodInfo m = target.GetType().GetMethod(name, Flags);
        if (m == null)
        {
            failedInvoke = name;
            Check("method " + name, false);
            return;
        }

        m.Invoke(target, null);
    }

    private static string failedInvoke;

    private static void SetField(object target, string name, object value)
    {
        FieldInfo f = target.GetType().GetField(name, Flags);
        if (f == null)
        {
            Check("field " + name, false);
            return;
        }

        f.SetValue(target, value);
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo f = target.GetType().GetField(name, Flags);
        if (f == null)
        {
            Check("field " + name, false);
            return default(T);
        }

        return (T)f.GetValue(target);
    }

    private static void Check(string name, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.AppendLine((ok ? "  ok   " : "  FAIL ") + name + (detail != null ? "  [" + detail + "]" : ""));
    }

    private static string Dump(string header)
    {
        return header + " failures=" + failures + "\n" + Log;
    }
}
