using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Play-mode check of node snapping in ANY rotation: a part tipped on its side
/// snaps face to face onto another tipped part (the hull-ring case), a tilted
/// ghost aimed at an upright node aligns upright on it, an upright ghost aimed
/// at a tilted node aligns with it, the bottom-node snap hangs under a tilted
/// part, the proximity pass works with tilted axes, and the snapped tilted rings
/// also join (no flanges between them).
///
/// unity command run_script --project-path "C:\MyData\UnityProj\Almost Real Space" --file AgentScripts/SnapRotationProbe.cs --entry SnapRotationProbe.Run --mode ephemeral
/// </summary>
public static class SnapRotationProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly StringBuilder Log = new StringBuilder();
    private static int failures;

    public static async Task<string> Run()
    {
        Log.Clear();
        failures = 0;
        if (!Application.isPlaying)
        {
            return "needs Play mode";
        }

        SpacecraftBuilder builder = UnityEngine.Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (builder == null || builder.Zone == null || camera == null)
        {
            return "no builder/zone/camera";
        }

        for (int i = 0; i < 300 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        Vector3 savedPos = camera.transform.position;
        Quaternion savedRot = camera.transform.rotation;
        try
        {
            builder.HasSelection = true;
            Vector2 center = BuilderCentre(builder);
            float padTop = builder.Zone.PadTopYAt(center);
            PartMetrics ring = PartCatalog.MeasureHullRing(1.2f, 1.0f, false);
            Quaternion side = Quaternion.Euler(90f, 0f, 0f);
            Vector3 axisX = side * Vector3.up;

            // ─── 1. Tilted ring onto tilted ring (the screenshot case) ─────
            builder.ClearAll();
            Vector3 anchor = new Vector3(center.x, padTop + ring.Radius, center.y);
            Vector3 hostPivot = anchor - (side * new Vector3(0f, ring.Center, 0f));
            builder.AddPart(PartKind.HullRing, ring, hostPivot, -1, false, null, side);
            PlacedPart host = builder.Parts[0];
            Vector3 hostTop = BuildMath.NodePoint(host, true);
            Vector3 hostAxis = host.Rotation * Vector3.up;

            builder.SelectedPreset = builder.DefaultPreset(PartKind.HullRing);
            SetRotation(builder, 0f, 90f);
            Aim(builder, camera, hostTop + (hostAxis * 3f) + (Vector3.up * 0.15f), hostTop);
            Invoke(builder, "UpdatePlacement");

            BuildMath.SnapHit snap = FieldValue<BuildMath.SnapHit>(builder, "lastSnap");
            bool snapped = Field<bool>(builder, "lastSnapFound");
            Quaternion placedRot = FieldValue<Quaternion>(builder, "lastRotation");
            Vector3 placedPivot = FieldValue<Vector3>(builder, "lastPivot");
            PartMetrics placedMetrics = FieldValue<PartMetrics>(builder, "lastMetrics");
            Vector3 ghostBottom = placedPivot + (placedRot * new Vector3(0f, placedMetrics.Bottom, 0f));
            Transform ghost = GhostRoot(builder);
            Check("tilted ring snaps onto tilted ring top node",
                snapped && snap.PartIndex == 0 && snap.OnTop
                && Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                CheckReason(builder, placedPivot, placedMetrics, 0, PartKind.HullRing, placedRot));
            Check("tilted ring stays coaxial with the tilted host",
                Vector3.Dot(placedRot * Vector3.up, hostAxis) > 0.999f
                && Vector3.Distance(ghostBottom, hostTop) < 0.003f
                && Mathf.Abs(placedMetrics.Radius - ring.Radius) < 1e-3f,
                Vector3.Dot(placedRot * Vector3.up, hostAxis).ToString("F4")
                + " gap=" + Vector3.Distance(ghostBottom, hostTop).ToString("F3")
                + " Ø=" + (placedMetrics.Radius * 2f).ToString("F2"));
            Check("ghost visual lies along the snapped tilted axis",
                ghost != null && Vector3.Dot(ghost.localRotation * Vector3.up, hostAxis) > 0.999f);

            Invoke(builder, "PlaceGhostedPart");
            PlacedPart added = builder.Parts.Count == 2 ? builder.Parts[1] : null;
            Check("tilted ring installs linked to the tilted host",
                added != null && added.ParentIndex == 0 && added.ParentOnTop
                && builder.Parts[0].TopOccupied && added.BottomOccupied
                && Quaternion.Angle(added.Rotation, placedRot) < 0.05f,
                added != null ? added.Pivot.ToString("F2") : "count " + builder.Parts.Count);
            ProceduralHullRing hostRing = added != null
                ? builder.Parts[0].Visual.Root.GetComponent<ProceduralHullRing>()
                : null;
            ProceduralHullRing addedRing = added != null
                ? added.Visual.Root.GetComponent<ProceduralHullRing>()
                : null;
            Check("tilted snapped rings join seamlessly (flanges dropped)",
                hostRing != null && addedRing != null
                && hostRing.JoinTop && addedRing.JoinBottom,
                hostRing != null && addedRing != null
                    ? "hostTop=" + hostRing.JoinTop + " addedBottom=" + addedRing.JoinBottom
                    : "no ring");

            // ─── 2. Tilted ghost onto upright ring aligns upright ──────────
            builder.ClearAll();
            Vector3 uprightPivot = new Vector3(center.x, padTop, center.y);
            builder.AddPart(PartKind.HullRing, ring, uprightPivot, -1, false, null, Quaternion.identity);
            PlacedPart uprightHost = builder.Parts[0];
            Vector3 uprightTop = BuildMath.NodePoint(uprightHost, true);

            builder.SelectedPreset = builder.DefaultPreset(PartKind.HullRing);
            SetRotation(builder, 0f, 90f);
            Aim(builder, camera, uprightTop + (Vector3.up * 3f) + new Vector3(0.4f, 0f, 0f), uprightTop);
            Invoke(builder, "UpdatePlacement");

            Quaternion alignedRot = FieldValue<Quaternion>(builder, "lastRotation");
            Vector3 alignedPivot = FieldValue<Vector3>(builder, "lastPivot");
            PartMetrics alignedMetrics = FieldValue<PartMetrics>(builder, "lastMetrics");
            Vector3 alignedBottom = alignedPivot + (alignedRot * new Vector3(0f, alignedMetrics.Bottom, 0f));
            Transform uprightGhost = GhostRoot(builder);
            Check("tilted ghost snaps to an upright node and aligns upright",
                Field<bool>(builder, "lastSnapFound") && Field<bool>(builder, "ghostValid")
                && Vector3.Dot(alignedRot * Vector3.up, Vector3.up) > 0.999f
                && Vector3.Distance(alignedBottom, uprightTop) < 0.003f
                && uprightGhost != null
                && Vector3.Dot(uprightGhost.localRotation * Vector3.up, Vector3.up) > 0.999f,
                Vector3.Dot(alignedRot * Vector3.up, Vector3.up).ToString("F4")
                + " reason=" + builder.Aim.Reason);

            // ─── 3. Upright ghost onto tilted ring aligns sideways ─────────
            builder.ClearAll();
            builder.AddPart(PartKind.HullRing, ring, hostPivot, -1, false, null, side);
            PlacedPart tiltedHost = builder.Parts[0];
            Vector3 tiltedTop = BuildMath.NodePoint(tiltedHost, true);
            Vector3 tiltedAxis = tiltedHost.Rotation * Vector3.up;

            builder.SelectedPreset = builder.DefaultPreset(PartKind.HullRing);
            SetRotation(builder, 0f, 0f);
            Aim(builder, camera, tiltedTop + (tiltedAxis * 3f) + (Vector3.up * 0.15f), tiltedTop);
            Invoke(builder, "UpdatePlacement");

            Quaternion sidewaysRot = FieldValue<Quaternion>(builder, "lastRotation");
            Vector3 sidewaysPivot = FieldValue<Vector3>(builder, "lastPivot");
            PartMetrics sidewaysMetrics = FieldValue<PartMetrics>(builder, "lastMetrics");
            Vector3 sidewaysBottom = sidewaysPivot + (sidewaysRot * new Vector3(0f, sidewaysMetrics.Bottom, 0f));
            Check("upright ghost snaps to a tilted node and aligns with the host axis",
                Field<bool>(builder, "lastSnapFound") && Field<bool>(builder, "ghostValid")
                && Vector3.Dot(sidewaysRot * Vector3.up, tiltedAxis) > 0.999f
                && Vector3.Distance(sidewaysBottom, tiltedTop) < 0.003f,
                Vector3.Dot(sidewaysRot * Vector3.up, tiltedAxis).ToString("F4")
                + " reason=" + builder.Aim.Reason);

            // ─── 4. Bottom node of a tilted part (hanging underneath) ──────
            Vector3 tiltedBottom = BuildMath.NodePoint(tiltedHost, false);
            bool foundBottom = BuildMath.TryFindSnap(builder.Parts, ring, Quaternion.identity,
                tiltedBottom + (tiltedAxis * 3f) + (Vector3.up * 0.15f),
                (-tiltedAxis + new Vector3(0f, -0.05f, 0f)).normalized, 0.02f,
                out BuildMath.SnapHit bottomHit);
            Vector3 hitTop = foundBottom
                ? bottomHit.Pivot + (bottomHit.Rotation * new Vector3(0f, ring.Top, 0f))
                : Vector3.zero;
            Check("bottom node of a tilted ring is snappable in any rotation",
                foundBottom && !bottomHit.OnTop && bottomHit.PartIndex == 0
                && Vector3.Dot(bottomHit.Rotation * Vector3.up, tiltedAxis) > 0.999f
                && Vector3.Distance(hitTop, tiltedBottom) < 0.003f,
                foundBottom ? "axisDot=" + Vector3.Dot(bottomHit.Rotation * Vector3.up, tiltedAxis).ToString("F4") : "no hit");

            // ─── 5. Proximity snap along a tilted axis ─────────────────────
            Quaternion nearRot = Quaternion.identity;
            Vector3 expectedPivot = tiltedTop - (side * new Vector3(0f, ring.Bottom, 0f));
            Vector3 freePivot = expectedPivot + (tiltedAxis * 0.4f) + (Vector3.up * 0.05f);
            bool near = BuildMath.TryFindProximitySnap(builder.Parts, ring, nearRot, freePivot,
                out BuildMath.SnapHit nearHit);
            Check("proximity snap catches a ghost along a tilted axis and aligns it",
                near && nearHit.PartIndex == 0 && nearHit.OnTop
                && Vector3.Dot(nearHit.Rotation * Vector3.up, tiltedAxis) > 0.999f
                && Vector3.Distance(nearHit.Pivot, expectedPivot) < 0.003f,
                near ? Vector3.Dot(nearHit.Rotation * Vector3.up, tiltedAxis).ToString("F4") : "no hit");

            // ─── 6. Generic stack path: tank ghost onto a tilted ring ──────
            builder.ClearAll();
            builder.AddPart(PartKind.HullRing, ring, hostPivot, -1, false, null, side);
            PlacedPart tankHost = builder.Parts[0];
            Vector3 tankNode = BuildMath.NodePoint(tankHost, true);
            Vector3 tankAxis = tankHost.Rotation * Vector3.up;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.FuelTank);
            FieldSet(builder, "stackPendingRadius", 0.6f);
            FieldSet(builder, "stackPendingHeight", 1.5f);
            SetRotation(builder, 0f, 0f);
            Aim(builder, camera, tankNode + (tankAxis * 3f) + (Vector3.up * 0.15f), tankNode);
            Invoke(builder, "UpdatePlacement");

            PartMetrics tankMetrics = FieldValue<PartMetrics>(builder, "lastMetrics");
            Quaternion tankRot = FieldValue<Quaternion>(builder, "lastRotation");
            Vector3 tankPivot = FieldValue<Vector3>(builder, "lastPivot");
            Vector3 tankBottom = tankPivot + (tankRot * new Vector3(0f, tankMetrics.Bottom, 0f));
            bool tankSnap = Field<bool>(builder, "lastSnapFound");
            bool tankValid = Field<bool>(builder, "ghostValid");
            Check("generic stack part snaps onto a tilted ring node in any rotation",
                tankSnap && tankValid
                && Vector3.Dot(tankRot * Vector3.up, tankAxis) > 0.999f
                && Vector3.Distance(tankBottom, tankNode) < 0.003f,
                "valid=" + tankValid + " " + CheckReason(builder, tankPivot, tankMetrics, 0, PartKind.FuelTank, tankRot));
            Invoke(builder, "PlaceGhostedPart");
            PlacedPart tankAdded = builder.Parts.Count == 2 ? builder.Parts[1] : null;
            Check("generic stack part installs aligned and linked to the tilted host",
                tankAdded != null && tankAdded.ParentIndex == 0 && tankAdded.ParentOnTop
                && Vector3.Dot(tankAdded.Rotation * Vector3.up, tankAxis) > 0.999f,
                tankAdded != null ? tankAdded.Rotation.eulerAngles.ToString("F1") : "count " + builder.Parts.Count);
        }
        finally
        {
            builder.ClearAll();
            builder.HasSelection = false;
            camera.transform.position = savedPos;
            camera.transform.rotation = savedRot;
        }

        Log.Append(failures == 0 ? "RESULT PASS" : "RESULT FAIL " + failures);
        return Log.ToString();
    }

    private static string CheckReason(
        SpacecraftBuilder builder, Vector3 pivot, PartMetrics metrics, int ignore, PartKind kind, Quaternion rotation)
    {
        MethodInfo m = typeof(SpacecraftBuilder).GetMethod("CheckPlacement", Flags, null,
            new[] { typeof(Vector3), typeof(PartMetrics), typeof(int), typeof(PartKind), typeof(Quaternion), typeof(string).MakeByRefType() },
            null);
        if (m == null)
        {
            return "no method";
        }

        object[] args = { pivot, metrics, ignore, kind, rotation, null };
        bool ok = (bool)m.Invoke(builder, args);
        return ok + ":" + (args[5] as string);
    }

    private static void SetRotation(SpacecraftBuilder builder, float yaw, float pitch)
    {
        FieldSet(builder, "rotatePendingDeg", yaw);
        FieldSet(builder, "rotatePendingPitchDeg", pitch);
        Invoke(builder, "SnapRotationVisualToStrict");
    }

    private static void Aim(SpacecraftBuilder builder, Camera camera, Vector3 siteEye, Vector3 siteTarget)
    {
        camera.transform.position = builder.Zone.SiteToRender(siteEye);
        Quaternion siteRot = builder.Zone.transform.rotation;
        Vector3 worldDir = siteRot * (siteTarget - siteEye).normalized;
        Vector3 worldUp = siteRot * Vector3.up;
        if (Vector3.Cross(worldDir, worldUp).sqrMagnitude < 1e-4f)
        {
            worldUp = siteRot * Vector3.forward;
        }

        camera.transform.rotation = Quaternion.LookRotation(worldDir, worldUp);
    }

    private static Transform GhostRoot(SpacecraftBuilder builder)
    {
        object ghost = Field<object>(builder, "ghost");
        if (ghost == null)
        {
            return null;
        }

        FieldInfo rootField = ghost.GetType().GetField("Root");
        GameObject root = rootField != null ? rootField.GetValue(ghost) as GameObject : null;
        return root != null ? root.transform : null;
    }

    private static Vector2 BuilderCentre(SpacecraftBuilder builder)
    {
        var polygon = builder.Zone.Polygon;
        if (polygon != null && polygon.Count >= 3)
        {
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < polygon.Count; i++)
            {
                sum += polygon[i];
            }

            return sum / polygon.Count;
        }

        Vector3 spawn = builder.Zone.VesselSpawnLocal;
        return new Vector2(spawn.x, spawn.z);
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, Flags)?.Invoke(target, null);
    }

    private static void FieldSet(object target, string name, object value)
    {
        target.GetType().GetField(name, Flags)?.SetValue(target, value);
    }

    private static T Field<T>(object target, string name)
    {
        return FieldValue<T>(target, name);
    }

    private static T FieldValue<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Flags);
        object value = field != null ? field.GetValue(target) : null;
        return value is T typed ? typed : default;
    }

    private static void Check(string what, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "PASS " : "FAIL ").Append(what);
        if (!string.IsNullOrEmpty(detail))
        {
            Log.Append("  [").Append(detail).Append(']');
        }

        Log.Append('\n');
    }
}
