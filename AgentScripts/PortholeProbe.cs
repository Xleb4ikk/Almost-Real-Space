using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Edit-mode checks for the M-11 top porthole (PortholeMesh / ProceduralPorthole /
/// PartCatalog.Porthole / SpacecraftBuilder.Porthole).
///
///   Metrics() - glass range, default, height/mass follow the glass diameter
///   Mesh()    - generated mesh integrity at min/default/max glass, collider prism
///   Part()    - catalog part through AddPart: parent link, FloorHole = glass,
///               6-submesh renderer, convex collider, ring removal, blueprint field,
///               auto-lid stand-down, left-drag glass math
///
/// unity command run_script --file AgentScripts/PortholeProbe.cs --entry PortholeProbe.Metrics
/// (also .Mesh and .Part; the visual renders are in AgentScripts/PortholeShot.cs,
/// the live placement probe in AgentScripts/PortholePlayProbe.cs)
/// </summary>
public static class PortholeProbe
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private static PortholeShape Shape(float radius, float glass = 0f,
        PartKind host = PartKind.HullRing)
    {
        return PartCatalog.PortholeShapeFor(radius, glass, host);
    }

    public static string Metrics()
    {
        var sb = new StringBuilder();
        bool ok = true;
        float[] radii = { 0.3f, 0.6f, 1.5f, 3f, 5f };
        for (int i = 0; i < radii.Length; i++)
        {
            float r = radii[i];
            PartCatalog.PortholeGlassRange(r, out float gmin, out float gmax);
            float def = PartCatalog.PortholeDefaultGlass(r);
            PortholeDims dmin = PortholeMesh.Measure(Shape(r, gmin));
            PortholeDims dmax = PortholeMesh.Measure(Shape(r, gmax));
            PortholeDims dDef = PortholeMesh.Measure(Shape(r, def));
            PartMetrics mMin = PartCatalog.MeasurePorthole(r, gmin);
            PartMetrics mMax = PartCatalog.MeasurePorthole(r, gmax);
            PartMetrics mDef = PartCatalog.MeasurePorthole(r, def);
            bool rangeOk = gmin > 0f && gmax >= gmin && def >= gmin - 1e-5f && def <= gmax + 1e-5f;
            bool variable = gmax - gmin > 1e-3f;
            // Height is derived from the glass (dome rise grows, cone height shrinks), so
            // it changes with the glass but is not monotonic once the whole top is a cone.
            bool follows = !variable || (Mathf.Abs(dmax.Height - dmin.Height) > 1e-4f
                && dmax.Rise > dmin.Rise && System.Math.Abs(mMax.MassKg - mMin.MassKg) > 0.5);
            bool samePlate = !variable || (Mathf.Abs(dmin.Radius - dmax.Radius) < 1e-6f
                && Mathf.Abs(dmin.SphereRadius - dmax.SphereRadius) > 1e-4f);
            bool metricsOk = Mathf.Abs(dDef.Height * 0.5f - mDef.Center) < 1e-5f;
            ok &= rangeOk && follows && samePlate && metricsOk;
            sb.AppendLine(string.Format(
                "O{0:F1} m: glass O{1:F2}..O{2:F2} (default O{3:F2}) height {4:F3}..{5:F3} m mass {6:F0}..{7:F0} kg"
                + " | range={8} follows={9} samePlate={10} ok={11}",
                r * 2f, gmin * 2f, gmax * 2f, def * 2f, dmin.Height, dmax.Height,
                mMin.MassKg, mMax.MassKg, rangeOk, follows, samePlate,
                rangeOk && follows && samePlate && metricsOk));
        }

        // A glazed M-05W has a 10 mm thicker wall: its spigot is narrower, which
        // binds the glass range on a small ring (on a 3 m ring the bolt circle binds first).
        PartCatalog.PortholeGlassRange(0.6f, out float wmin, out float wmax, PartKind.HullRingWindow);
        PartCatalog.PortholeGlassRange(0.6f, out float pmin, out float pmax, PartKind.HullRing);
        bool thickerWall = wmax < pmax && wmin <= wmax;
        ok &= thickerWall;
        sb.AppendLine(string.Format(
            "M-05W host O1.2 m: glass O{0:F2}..O{1:F2} vs plain O{2:F2}..O{3:F2} | thickerWall={4}",
            wmin * 2f, wmax * 2f, pmin * 2f, pmax * 2f, thickerWall));

        // Cone angle: the whole top is sloped; steeper angle = taller cone, heavier part;
        // the dome curvature (glass rise) never depends on the angle.
        PartMetrics aMin = PartCatalog.MeasurePorthole(1.5f, 0.825f, PartKind.HullRing, 10f);
        PartMetrics aDef = PartCatalog.MeasurePorthole(1.5f, 0.825f, PartKind.HullRing, 30f);
        PartMetrics aMax = PartCatalog.MeasurePorthole(1.5f, 0.825f, PartKind.HullRing, 60f);
        bool angleOk = aDef.Height > aMin.Height + 0.05f && aMax.Height > aDef.Height + 0.05f
            && aMax.MassKg > aDef.MassKg
            && Mathf.Abs(PartCatalog.MeasurePorthole(1.5f, 0.825f, PartKind.HullRing, 1f).Height
                - aMin.Height) < 1e-4f
            && Mathf.Abs(PartCatalog.MeasurePorthole(1.5f, 0.825f, PartKind.HullRing, 99f).Height
                - aMax.Height) < 1e-4f;
        ok &= angleOk;
        sb.AppendLine(string.Format(
            "angle 10°: H {0:F3} m {1:F0} kg | 30°: H {2:F3} m {3:F0} kg | 60°: H {4:F3} m {5:F0} kg | angleOk={6}",
            aMin.Height, aMin.MassKg, aDef.Height, aDef.MassKg, aMax.Height, aMax.MassKg, angleOk));

        PartMetrics demo = PartCatalog.MeasurePorthole(PartCatalog.PortholeDefaultRadius);
        sb.AppendLine(string.Format(
            "demo: O{0:F2} m, H {1:F3} m, {2:F0} kg, joint {3:E1} N",
            demo.Radius * 2f, demo.Height, demo.MassKg, demo.JointStrengthNewtons));
        sb.AppendLine("RESULT=" + (ok ? "PASS" : "FAIL"));
        return sb.ToString();
    }

    public static string Mesh()
    {
        var sb = new StringBuilder();
        bool ok = true;
        float[] glasses = { 0.15f, 0.825f, 1.25f };
        var target = new Mesh();
        for (int i = 0; i < glasses.Length; i++)
        {
            PortholeShape shape = Shape(1.5f, glasses[i]);
            PortholeDims d = PortholeMesh.Measure(shape);
            PortholeMesh.Fill(target, shape);
            Vector3[] v = target.vertices;
            Vector3[] n = target.normals;
            Vector2[] uv = target.uv;
            bool finite = v.Length > 1000 && n.Length == v.Length && uv.Length == v.Length;
            int tris = 0;
            bool indicesOk = target.subMeshCount == PortholeMesh.SubmeshCount;
            for (int s = 0; s < target.subMeshCount && indicesOk; s++)
            {
                int[] idx = target.GetTriangles(s);
                indicesOk &= idx.Length > 0 && idx.Length % 3 == 0;
                tris += idx.Length / 3;
                for (int k = 0; k < idx.Length; k++)
                {
                    if (idx[k] < 0 || idx[k] >= v.Length)
                    {
                        indicesOk = false;
                        break;
                    }
                }
            }

            for (int k = 0; k < v.Length && finite; k++)
            {
                Vector3 p = v[k];
                Vector3 nn = n[k];
                if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) || float.IsNaN(nn.x)
                    || float.IsNaN(nn.y) || float.IsNaN(nn.z) || p.y < -0.05f || p.y > d.Height + 0.02f)
                {
                    finite = false;
                }
            }

            Bounds bounds = target.bounds;
            float expectWidth = 2f * d.Outer;
            bool boundsOk = Mathf.Abs(bounds.size.x - expectWidth) < 0.01f
                && Mathf.Abs(bounds.size.z - expectWidth) < 0.01f
                && Mathf.Abs(bounds.max.y - d.Height) < 0.01f
                && Mathf.Abs(bounds.center.x) < 0.005f && Mathf.Abs(bounds.center.z) < 0.005f;
            bool glassOk = Mathf.Abs(d.Glass - glasses[i]) < 1e-4f;

            var col = new Mesh();
            PortholeMesh.FillCollider(col, shape);
            bool colOk = col.vertexCount == 64 && col.bounds.size.x > expectWidth - 0.02f
                && col.bounds.max.y < 0.12f;

            // Second fill reuses the mesh without growing it.
            int before = target.vertexCount;
            PortholeMesh.Fill(target, shape);
            bool reused = target.vertexCount == before;

            ok &= finite && indicesOk && boundsOk && glassOk && colOk && reused
                && target.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16;
            sb.AppendLine(string.Format(
                "glass O{0:F2}: verts={1} tris={2} idxOk={3} finite={4} bounds={5:F3}x{6:F3}x{7:F3} (maxY {8:F3} vs H {9:F3}) "
                + "colVerts={10} colOk={11} reused={12} ok={13}",
                d.Glass * 2f, v.Length, tris, indicesOk, finite,
                bounds.size.x, bounds.size.y, bounds.size.z, bounds.max.y, d.Height,
                col.vertexCount, colOk, reused, finite && indicesOk && boundsOk && glassOk && colOk && reused));
        }

        // Extreme radii: a 0.6 m ring and a 10 m ring must triangulate too.
        float[] radii = { 0.3f, 0.6f, 5f };
        for (int i = 0; i < radii.Length; i++)
        {
            PortholeShape shape = Shape(radii[i], 0f);
            PortholeDims d = PortholeMesh.Measure(shape);
            PortholeMesh.Fill(target, shape);
            bool good = target.vertexCount > 500 && target.subMeshCount == PortholeMesh.SubmeshCount
                && Mathf.Abs(target.bounds.size.x - 2f * d.Outer) < 0.02f
                && Mathf.Abs(target.bounds.max.y - d.Height) < 0.02f;
            ok &= good;
            sb.AppendLine(string.Format(
                "ring O{0:F1}: glass O{1:F2}, H {2:F3}, verts={3}, bounds {4:F3}x{5:F3}, ok={6}",
                radii[i] * 2f, d.Glass * 2f, d.Height, target.vertexCount,
                target.bounds.size.x, target.bounds.max.y, good));
        }

        UnityEngine.Object.DestroyImmediate(target);
        sb.AppendLine("RESULT=" + (ok ? "PASS" : "FAIL"));
        return sb.ToString();
    }

    public static string Part()
    {
        PartCatalog.EnsureHullRingMaterials();
        PartCatalog.EnsurePortholeMaterials();

        var builder = (SpacecraftBuilder)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(SpacecraftBuilder));
        var parts = new List<PlacedPart>();
        FieldInfo partsField = typeof(SpacecraftBuilder).GetField("parts", Flags);
        partsField.SetValue(builder, parts);
        typeof(SpacecraftBuilder).GetField("HullCaps").SetValue(builder, HullCapMode.Off);

        // An uninitialized builder has ShipTransform = null, so AddPart creates
        // the visuals as scene-root objects at the world origin — right on the
        // camera, untextured and magenta — and a single throw before the cleanup
        // left them there. Snapshot the scene roots and always destroy whatever
        // the probe added, even when a check fails mid-way.
        UnityEngine.SceneManagement.Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var rootsBefore = new HashSet<GameObject>(scene.GetRootGameObjects());
        try
        {

        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, true);
        PlacedPart ring = builder.AddPart(
            PartKind.HullRing, ringMetrics, Vector3.zero, -1, false,
            hullRingSealed: true);

        const float glass = 0.9f;
        const float bezel = 45f;
        PartMetrics metrics = PartCatalog.MeasurePorthole(ringMetrics.Radius, glass, PartKind.HullRing, bezel);
        PlacedPart port = builder.AddPart(
            PartKind.Porthole, metrics, new Vector3(0f, ringMetrics.Height, 0f), 0, true,
            floorHole: glass, floorAngle: bezel);
        bool added = port != null && parts.Count == 2;
        bool linked = port.ParentIndex == 0 && port.ParentOnTop && ring.TopOccupied && port.BottomOccupied;
        bool glassStored = Mathf.Abs(port.FloorHole - glass) < 1e-4f;
        bool angleStored = Mathf.Abs(port.FloorAngle - bezel) < 1e-4f;
        bool measured = Mathf.Abs(port.Metrics.Height
                - PartCatalog.MeasurePorthole(ringMetrics.Radius, glass, PartKind.HullRing, bezel).Height) < 1e-4f
            && Mathf.Abs(port.Metrics.Radius - ringMetrics.Radius) < 1e-4f;
        bool onTop = Mathf.Abs(port.Pivot.y - ringMetrics.Height) < 1e-4f;

        ProceduralPorthole visual = port.Visual != null && port.Visual.Root != null
            ? port.Visual.Root.GetComponent<ProceduralPorthole>() : null;
        MeshRenderer renderer = port.Visual != null && port.Visual.Root != null
            ? port.Visual.Root.GetComponent<MeshRenderer>() : null;
        MeshFilter filter = port.Visual != null && port.Visual.Root != null
            ? port.Visual.Root.GetComponent<MeshFilter>() : null;
        MeshCollider collider = port.Visual != null && port.Visual.Root != null
            ? port.Visual.Root.GetComponent<MeshCollider>() : null;
        bool visualOk = visual != null && visual.Host == null
            && Mathf.Abs(visual.GlassRadius - glass) < 1e-4f
            && Mathf.Abs(visual.EffectiveGlassRadius - glass) < 1e-4f
            && Mathf.Abs(visual.BezelDegrees - bezel) < 1e-4f
            && Mathf.Abs(visual.Height - port.Metrics.Height) < 1e-4f
            && filter != null && filter.sharedMesh != null
            && filter.sharedMesh.subMeshCount == PortholeMesh.SubmeshCount
            && renderer != null && renderer.sharedMaterials.Length == PortholeMesh.SubmeshCount
            && Array.TrueForAll(renderer.sharedMaterials, m => m != null)
            && collider != null && collider.convex && collider.enabled
            && visual.GetComponent<MeshCollider>() == collider;
        bool mats = renderer != null && renderer.sharedMaterials[PortholeMesh.SubGlass] != null
            && renderer.sharedMaterials[PortholeMesh.SubGlass].name == "HullRingWindowGlass"
            && renderer.sharedMaterials[PortholeMesh.SubArmor].name == "PortholeArmor"
            && renderer.sharedMaterials[PortholeMesh.SubSteel].name == "HullRingWindowFrame"
            && renderer.sharedMaterials[PortholeMesh.SubPlate].name == "HullRingHull";

        // Both the glass radius and the cone angle clamp to their ranges in AddPart.
        PlacedPart wide = builder.AddPart(
            PartKind.Porthole, PartCatalog.MeasurePorthole(ringMetrics.Radius, 0f),
            new Vector3(0f, ringMetrics.Height, 0f), 0, true, floorHole: 99f, floorAngle: 999f);
        PartCatalog.PortholeGlassRange(ringMetrics.Radius, out _, out float maxGlass);
        bool clamped = wide.FloorHole > 0f && Mathf.Abs(wide.FloorHole - maxGlass) < 1e-4f
            && Mathf.Abs(wide.FloorAngle - PartCatalog.PortholeBezelMaxDegrees) < 1e-4f
            && Mathf.Abs(wide.Metrics.Height
                - PartCatalog.MeasurePorthole(ringMetrics.Radius, maxGlass, PartKind.HullRing, 60f).Height) < 1e-4f
            && wide.Metrics.MassKg > port.Metrics.MassKg;
        GameObject wideRoot = wide.Visual != null ? wide.Visual.Root : null;
        wide.Visual = null;                     // RemoveAt would call Destroy in edit mode
        builder.RemoveAt(parts.Count - 1);
        if (wideRoot != null)
        {
            UnityEngine.Object.DestroyImmediate(wideRoot);
        }

        // Auto lid: Always must not mount a lid through an installed porthole.
        typeof(SpacecraftBuilder).GetField("HullCaps").SetValue(builder, HullCapMode.Always);
        typeof(SpacecraftBuilder).GetMethod("RefreshHullCaps", Flags).Invoke(builder, null);
        ProceduralHullRing ringVisual = ring.Visual.Root.GetComponent<ProceduralHullRing>();
        bool noAutoLid = ringVisual != null && ProceduralHullCap.Find(ringVisual) == null;
        typeof(SpacecraftBuilder).GetField("HullCaps").SetValue(builder, HullCapMode.Off);

        // Blueprint: glass radius is preserved in the DTO and passes plausibility.
        ShipBlueprint bp = builder.CaptureBlueprint("PortholeProbe", null);
        BlueprintPart dto = bp != null && bp.Parts != null && bp.Parts.Length == 2 ? bp.Parts[1] : null;
        bool blueprint = dto != null && dto.Kind == (int)PartKind.Porthole
            && Mathf.Abs(dto.FloorHole - glass) < 1e-4f
            && Mathf.Abs(dto.FloorAngle - bezel) < 1e-4f
            && Mathf.Abs(dto.Height - port.Metrics.Height) < 1e-4f
            && (bool)typeof(SpacecraftBuilder).GetMethod("IsPlausiblePart",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                .Invoke(null, new object[] { dto });

        // Left-drag math: 0.1 m per step on the glass diameter, clamped to the host range.
        typeof(SpacecraftBuilder).GetField("lastMetrics", Flags).SetValue(builder, metrics);
        typeof(SpacecraftBuilder).GetField("lastSnapFound", Flags).SetValue(builder, false);
        typeof(SpacecraftBuilder).GetField("lastSnap", Flags).SetValue(builder, default(BuildMath.SnapHit));
        typeof(SpacecraftBuilder).GetField("lastPortholeGlass", Flags).SetValue(builder, glass);
        MethodInfo compute = typeof(SpacecraftBuilder).GetMethod("ComputePortholeGlass", Flags);
        float g0 = (float)compute.Invoke(builder, new object[] { glass, 0 });
        float gPlus = (float)compute.Invoke(builder, new object[] { glass, 1 });
        float gMinus = (float)compute.Invoke(builder, new object[] { glass, -1 });
        float gHuge = (float)compute.Invoke(builder, new object[] { glass, 9999 });
        float gTiny = (float)compute.Invoke(builder, new object[] { glass, -9999 });
        PartCatalog.PortholeGlassRange(ringMetrics.Radius, out float minGlass, out _);
        bool drag = Mathf.Abs((g0 * 2f) - (glass * 2f)) < 1e-4f
            && Mathf.Abs((gPlus * 2f) - (g0 * 2f) - 0.1f) < 1e-4f
            && Mathf.Abs((g0 * 2f) - (gMinus * 2f) - 0.1f) < 1e-4f
            && Mathf.Abs(gHuge - maxGlass) < 1e-4f
            && Mathf.Abs(gTiny - minGlass) < 1e-4f;
        MethodInfo computeBezel = typeof(SpacecraftBuilder).GetMethod(
            "ComputePortholeBezel", BindingFlags.Static | BindingFlags.NonPublic);
        float b0 = (float)computeBezel.Invoke(null, new object[] { 30f, 0 });
        float bUp = (float)computeBezel.Invoke(null, new object[] { 30f, 1 });
        float bDown = (float)computeBezel.Invoke(null, new object[] { 30f, -1 });
        float bMax = (float)computeBezel.Invoke(null, new object[] { 30f, 99 });
        float bMin = (float)computeBezel.Invoke(null, new object[] { 30f, -99 });
        bool bezelDrag = Mathf.Abs(b0 - 30f) < 1e-4f
            && Mathf.Abs(bUp - 35f) < 1e-4f
            && Mathf.Abs(bDown - 25f) < 1e-4f
            && Mathf.Abs(bMax - PartCatalog.PortholeBezelMaxDegrees) < 1e-4f
            && Mathf.Abs(bMin - PartCatalog.PortholeBezelMinDegrees) < 1e-4f;

        bool hasDrag = SpacecraftBuilder.HasLeftShapeDrag(PartKind.Porthole)
            && !SpacecraftBuilder.HasLeftShapeDrag(PartKind.HullCap);

        // Removing the ring removes the porthole attached to it.
        GameObject portRoot = port.Visual != null ? port.Visual.Root : null;
        GameObject ringRoot = ring.Visual != null ? ring.Visual.Root : null;
        ring.Visual = null;
        port.Visual = null;
        builder.RemoveAt(0);
        bool ringTakesPort = parts.Count == 0;
        if (portRoot != null)
        {
            UnityEngine.Object.DestroyImmediate(portRoot);
        }

        if (ringRoot != null)
        {
            UnityEngine.Object.DestroyImmediate(ringRoot);
        }

        bool ok = added && linked && glassStored && angleStored && measured && onTop && visualOk && mats
            && clamped && noAutoLid && blueprint && drag && bezelDrag && hasDrag && ringTakesPort;
        return string.Format(
            "added={0} linked={1} glassStored={2} angleStored={3} measured={4} onTop={5} visual={6} mats={7} clamped={8}"
            + " noAutoLid={9} blueprint={10} drag={11} bezelDrag={12} hasDrag={13} ringTakesPort={14}"
            + " | H={15:F3} m mass={16:F0} kg glass O{17:F2}..O{18:F2} drag O{19:F2},{20:F2},{21:F2}"
            + " angle {22:F0},{23:F0},{24:F0}°",
            added, linked, glassStored, angleStored, measured, onTop, visualOk, mats, clamped, noAutoLid,
            blueprint, drag, bezelDrag, hasDrag, ringTakesPort, port.Metrics.Height, port.Metrics.MassKg,
            minGlass * 2f, maxGlass * 2f, gMinus * 2f, g0 * 2f, gPlus * 2f, bDown, b0, bUp)
            + "\nRESULT=" + (ok ? "PASS" : "FAIL");
        }
        finally
        {
            if (scene.IsValid() && scene.isLoaded)
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root != null && !rootsBefore.Contains(root))
                    {
                        UnityEngine.Object.DestroyImmediate(root);
                    }
                }
            }
        }
    }
}
