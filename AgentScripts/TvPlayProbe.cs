using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using Galilego.Tablet;
using UnityEngine;

/// <summary>
/// Play-mode probe of the M-12 wall television: placement on a hull ring, bent
/// geometry matching the bore, glass refusal on M-05W, overlap/low/wide ring
/// refusals, data ↔ navigation toggling, blueprint/history persistence and the
/// runtime screen wiring. Run with:
///   unity command run_script --file AgentScripts/TvPlayProbe.cs --entry TvPlayProbe.Run
/// </summary>
public static class TvPlayProbe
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
        if (builder == null || builder.Zone == null || camera == null)
        {
            return "no builder/zone/camera";
        }

        for (int i = 0; i < 200 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        if (!builder.Zone.Ready)
        {
            return "zone never ready";
        }

        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        builder.ClearAll();
        builder.HasSelection = false;
        builder.UiOpen = false;

        try
        {
            Vector3 spawn = builder.Zone.VesselSpawnLocal;
            float padTop = builder.Zone.PadTopYAt(new Vector2(spawn.x, spawn.z));
            Vector3 basePoint = new Vector3(spawn.x, padTop, spawn.z);

            // ── 1. Plain M-05 ring: placement and bent geometry ─────────────
            PlacedPart ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 1.0f, false), basePoint, -1, false);
            Check("plain ring added", ring != null);
            float inner = ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind);
            Check("bore radius expected 1.372", Mathf.Abs(inner - 1.372f) < 1e-4f, inner.ToString("F4"));

            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(1f, 0f, 0f));
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Tv);
            Invoke(builder, "UpdateTvPlacement");

            Check("TV aim valid on plain wall", builder.Aim.Valid, builder.Aim.Reason);
            Check("TV ghost shown", Field<bool>(builder, "ghostVisible"));
            Check("TV candidate host is ring 0", Field<int>(builder, "tvCandidateHost") == 0);
            Check("TV candidate angle ~0", Mathf.Abs(Field<float>(builder, "tvCandidateAngle")) < 0.02f,
                Field<float>(builder, "tvCandidateAngle").ToString("F3"));
            Check("TV candidate height snapped 0.5", Mathf.Abs(Field<Vector3>(builder, "tvCandidatePivot").y
                - (basePoint.y + 0.5f)) < 1e-3f,
                (Field<Vector3>(builder, "tvCandidatePivot").y - basePoint.y).ToString("F3"));
            Check("TV ghost is a ProceduralTv",
                Field<PartCatalog.PartVisual>(builder, "ghost").Root.GetComponent<ProceduralTv>() != null);

            Invoke(builder, "PlaceGhostedPart");
            Check("TV installed (2 parts)", builder.Parts.Count == 2, "count=" + builder.Parts.Count);
            builder.HasSelection = false;
            if (builder.Parts.Count < 2)
            {
                return Dump("place failed");
            }

            PlacedPart tv = builder.Parts[1];
            Check("installed kind is Tv", tv.Kind == PartKind.Tv);
            Check("TV parent is ring 0", tv.ParentIndex == 0);
            Check("TV is radial", tv.Radial);
            Check("TV mode defaults to data", tv.TvMode == 0);
            Check("TV radius equals bore", Mathf.Abs(tv.Metrics.Radius - inner) < 1e-4f);
            Check("TV height 0.70", Mathf.Abs(tv.Metrics.Height - TvMesh.Height) < 1e-4f);
            Check("TV pivot on ring axis", Mathf.Abs(tv.Pivot.x - basePoint.x) < 1e-4f
                && Mathf.Abs(tv.Pivot.z - basePoint.z) < 1e-4f);
            Check("TV mass plausible", tv.Metrics.MassKg > 10d && tv.Metrics.MassKg < 40d,
                tv.Metrics.MassKg.ToString("F2"));
            Check("TV physics centre at wall mid-thickness",
                Mathf.Abs(tv.PhysicsCenterLocal.x - PartCatalog.TvMeshCenterRadius(inner)) < 1e-4f
                && Mathf.Abs(tv.PhysicsCenterLocal.y) < 1e-6f);

            ProceduralTv visual = tv.Visual.Root.GetComponent<ProceduralTv>();
            TvScreenController controller = tv.Visual.Root.GetComponent<TvScreenController>();
            InteractiveScreen interactive = tv.Visual.Root.GetComponent<InteractiveScreen>();
            NavTabletStation nav = tv.Visual.Root.GetComponent<NavTabletStation>();
            Check("visual is ProceduralTv", visual != null);
            Check("controller attached", controller != null);
            Check("GameTabletLink attached", tv.Visual.Root.GetComponent<GameTabletLink>() != null);
            Check("InteractiveScreen attached", interactive != null);
            Check("NavTabletStation attached", nav != null);
            Check("controller starts in data mode", controller != null && controller.Mode == 0);
            Check("navigation station disabled in data mode", nav != null && !nav.enabled);
            Check("screen focus works on foot (RequireSeated false)",
                interactive != null && !interactive.RequireSeated);
            Check("screen hidden in build mode", interactive != null && interactive.HideInBuildMode);

            Mesh bodyMesh = tv.Visual.Root.GetComponent<MeshFilter>().sharedMesh;
            Check("body mesh 4 submeshes", bodyMesh != null && bodyMesh.subMeshCount == 4);
            Mesh screenMesh = visual.ScreenRenderer != null
                ? visual.ScreenRenderer.GetComponent<MeshFilter>().sharedMesh : null;
            Check("screen mesh present", screenMesh != null && screenMesh.vertexCount > 50);
            Check("screen UVs span 0..1", ScreenUvSpans(screenMesh));
            Check("body colliders + marker + obstacle",
                tv.Visual.Root.GetComponentsInChildren<Collider>(true).Length >= 4
                && tv.Visual.Root.GetComponent<VesselPartCollider>() != null
                && tv.Visual.Root.GetComponent<PlayerObstacleOnly>() != null);

            // Bent to the ring: every screen vertex sits on the screen cylinder.
            float rBack, rEdgeFront, rFace, rScreen;
            TvMesh.Radii(inner, out rBack, out rEdgeFront, out rFace, out rScreen);
            float minR = float.MaxValue;
            float maxR = float.MinValue;
            float maxPhi = 0f;
            foreach (Vector3 p in screenMesh.vertices)
            {
                float r = Mathf.Sqrt((p.x * p.x) + (p.z * p.z));
                minR = Mathf.Min(minR, r);
                maxR = Mathf.Max(maxR, r);
                maxPhi = Mathf.Max(maxPhi, Mathf.Abs(Mathf.Atan2(p.z, p.x)));
            }

            float halfScreen = (TvMesh.ScreenWidth * 0.5f) / rScreen;
            Check("screen bent to rScreen", Mathf.Abs(minR - rScreen) < 1e-3f && Mathf.Abs(maxR - rScreen) < 1e-3f,
                minR.ToString("F4") + ".." + maxR.ToString("F4") + " vs " + rScreen.ToString("F4"));
            Check("screen arc follows bore", Mathf.Abs(maxPhi - halfScreen) < 2e-3f,
                maxPhi.ToString("F4") + " vs " + halfScreen.ToString("F4"));
            Check("screen thinner than wide (flat)",
                TvMesh.Depth < 0.08f && visual.ScreenRenderer != null);
            Bounds sb = visual.ScreenRenderer.localBounds;
            Check("screen bounds: thinnest axis is the normal (X)",
                sb.size.x < sb.size.y && sb.size.x < sb.size.z,
                sb.size.ToString("F3"));

            // ── 2. Data screen material, toggle, persistence ────────────────
            await Task.Delay(150);
            Material dataMat = visual.ScreenRenderer.sharedMaterial;
            Texture dataTex = dataMat != null && dataMat.HasProperty("_UnlitColorMap")
                ? dataMat.GetTexture("_UnlitColorMap") : null;
            Check("data screen has live texture", dataTex != null, dataTex != null ? dataTex.name : "null");
            Check("data texture is tablet-sized 512x320",
                dataTex is Texture2D t2 && t2.width == 512 && t2.height == 320,
                dataTex != null ? dataTex.width + "x" + dataTex.height : "-");
            Check("data mode navigation inactive", nav != null && !nav.enabled);

            int hashBefore = (int)InvokeGeneric(builder, "DraftHash");
            bool toggled = builder.ToggleTvMode(1);
            Check("toggle to navigation returned true", toggled);
            Check("part mode is navigation", builder.Parts[1].TvMode == 1);
            Check("controller mode is navigation", controller.Mode == 1);
            Check("navigation station enabled", nav.enabled);
            int hashAfter = (int)InvokeGeneric(builder, "DraftHash");
            Check("draft hash changes on mode toggle", hashAfter != hashBefore,
                hashBefore + " -> " + hashAfter);
            await Task.Delay(150);
            Material navMat = visual.ScreenRenderer.sharedMaterial;
            Texture navTex = navMat != null && navMat.HasProperty("_UnlitColorMap")
                ? navMat.GetTexture("_UnlitColorMap") : null;
            Check("navigation screen has live texture", navTex != null, navTex != null ? navTex.name : "null");
            Check("navigation texture differs from data", navTex != dataTex);

            bool back = builder.ToggleTvMode(1);
            Check("toggle back to data", back && builder.Parts[1].TvMode == 0 && controller.Mode == 0
                && !nav.enabled);
            dataMat = visual.ScreenRenderer.sharedMaterial;
            dataTex = dataMat != null && dataMat.HasProperty("_UnlitColorMap")
                ? dataMat.GetTexture("_UnlitColorMap") : null;
            Check("data texture restored after toggle back", dataTex != null && dataTex.name == "TvScreen",
                dataTex != null ? dataTex.name : "null");

            // Undo snapshot restores the television mode.
            object snapshot = InvokeGeneric(builder, "CaptureSnapshot");
            builder.ToggleTvMode(1);
            Invoke(builder, "RestoreSnapshot", snapshot);
            Check("snapshot restore keeps TV + mode", builder.Parts.Count == 2
                && builder.Parts[1].Kind == PartKind.Tv && builder.Parts[1].TvMode == 0,
                builder.Parts.Count > 1 ? builder.Parts[1].TvMode.ToString() : "no tv");
            tv = builder.Parts[1];
            controller = tv.Visual.Root.GetComponent<TvScreenController>();
            Check("restored controller in data mode", controller != null && controller.Mode == 0);

            // Blueprint keeps the navigation mode.
            builder.ToggleTvMode(1);
            ShipBlueprint bp = builder.CaptureBlueprint("TV Probe", null);
            Check("blueprint stores TvMode", bp.Parts.Length == 2 && bp.Parts[1].TvMode == 1);
            builder.ClearAll();
            bool applied = builder.ApplyBlueprint(bp);
            Check("blueprint applied", applied && builder.Parts.Count == 2);
            if (builder.Parts.Count == 2)
            {
                Check("blueprint restored TvMode=1", builder.Parts[1].Kind == PartKind.Tv
                    && builder.Parts[1].TvMode == 1);
                controller = builder.Parts[1].Visual.Root.GetComponent<TvScreenController>();
                Check("blueprint TV controller in navigation mode",
                    controller != null && controller.Mode == 1);
                builder.ToggleTvMode(1);
            }

            // Aimed TV lookup (RMB toggle target) and analytic raycast.
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(1f, 0f, 0f));
            int aimedTv = (int)InvokeGeneric(builder, "FindAimedTvIndex");
            Check("aimed TV lookup finds index 1", aimedTv == 1, "aimed=" + aimedTv);
            Vector3 origin = builder.Zone.RenderToSite(camera.transform.position);
            Vector3 dir = builder.Zone.transform.InverseTransformDirection(camera.transform.forward);
            var dirs = new List<Vector3> { dir };
            int hitIndex = -1;
            bool hit = BuildMath.TryRaycastParts(builder.Parts, origin, dirs, new int[8],
                BuildMath.SnapReach, out hitIndex, out _);
            Check("analytic ray picks TV before ring", hit && hitIndex == 1, "hit=" + hitIndex);

            // Ring removal removes the TV.
            builder.RemoveAt(0);
            Check("removing ring removes TV", builder.Parts.Count == 0, "left=" + builder.Parts.Count);
            builder.ClearAll();

            // ── 3. Glazed M-05W: never on glass ─────────────────────────────
            PlacedPart glazed = builder.AddPart(PartKind.HullRingWindow,
                PartCatalog.MeasureHullRingWindow(1.5f, 1.0f, false,
                    PartCatalog.HullRingWindowShareDefault), basePoint, -1, false,
                hullRingWindowShare: PartCatalog.HullRingWindowShareDefault);
            Check("glazed ring added", glazed != null);

            // Aim at the window centre (+Z = ring-local 90°).
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(0f, 0f, 1f));
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Tv);
            Invoke(builder, "UpdateTvPlacement");
            Check("TV refused on glazing", !builder.Aim.Valid && !Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            Check("glass reason mentions glass", builder.Aim.Reason != null
                && builder.Aim.Reason.Contains("стекл"), builder.Aim.Reason);
            Invoke(builder, "PlaceGhostedPart");
            Check("no TV placed on glass", builder.Parts.Count == 1, "count=" + builder.Parts.Count);

            // Metal bridge centred at angle 0 (+X): valid.
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(1f, 0f, 0f));
            Invoke(builder, "UpdateTvPlacement");
            Check("TV valid on metal sector", builder.Aim.Valid && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            Invoke(builder, "PlaceGhostedPart");
            Check("TV placed on metal sector", builder.Parts.Count == 2);
            builder.HasSelection = false;

            // Glass overlap helper agrees for 30 % and blocks widening to 90 %.
            MethodInfo glassOverlap = typeof(SpacecraftBuilder).GetMethod("TvGlassOverlap",
                BindingFlags.NonPublic | BindingFlags.Static);
            Check("glass helper rejects window centre", glassOverlap != null
                && (bool)glassOverlap.Invoke(null, new object[] { builder.Parts[0], Mathf.PI * 0.5f, 0.5f, 1.372f, 0.30f }));
            Check("glass helper accepts metal centre", glassOverlap != null
                && !(bool)glassOverlap.Invoke(null, new object[] { builder.Parts[0], 0f, 0.5f, 1.372f, 0.30f }));
            MethodInfo applyShare = typeof(SpacecraftBuilder).GetMethod("ApplyHullRingWindowShare", Flags);
            applyShare.Invoke(builder, new object[] { 0, 0.40f });
            float share40 = builder.Parts[0].WindowShare;
            applyShare.Invoke(builder, new object[] { 0, 0.90f });
            float shareAfter = builder.Parts[0].WindowShare;
            Check("window share can grow to 0.40 with TV", Mathf.Abs(share40 - 0.40f) < 1e-3f,
                share40.ToString("F2"));
            Check("window share blocked at 0.90 by TV", Mathf.Abs(shareAfter - 0.40f) < 1e-3f,
                shareAfter.ToString("F2"));

            // Second TV on the same spot refused; rotated ring yaw-aware glass.
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(1f, 0f, 0f));
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Tv);
            Invoke(builder, "UpdateTvPlacement");
            Check("same spot blocked by existing TV", !builder.Aim.Valid
                && builder.Aim.Reason != null && builder.Aim.Reason.Contains("висит"), builder.Aim.Reason);
            builder.HasSelection = false;
            builder.ClearAll();

            // ── 4. Ring size limits and vertical stacking ───────────────────
            PlacedPart small = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(0.8f, 1.0f, false), basePoint, -1, false);
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(1f, 0f, 0f));
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Tv);
            Invoke(builder, "UpdateTvPlacement");
            Check("narrow ring refused", !builder.Aim.Valid && builder.Aim.Reason != null
                && builder.Aim.Reason.Contains("узкое"), builder.Aim.Reason);
            builder.ClearAll();

            PlacedPart low = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 0.7f, false), basePoint, -1, false);
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.35f, 0f), new Vector3(1f, 0f, 0f));
            builder.HasSelection = true;
            Invoke(builder, "UpdateTvPlacement");
            Check("low ring refused", !builder.Aim.Valid && builder.Aim.Reason != null
                && builder.Aim.Reason.Contains("низкое"), builder.Aim.Reason);
            builder.ClearAll();

            PlacedPart tall = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.0f, false), basePoint, -1, false);
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Tv);
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(1f, 0f, 0f));
            Invoke(builder, "UpdateTvPlacement");
            Invoke(builder, "PlaceGhostedPart");
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 1.5f, 0f), new Vector3(1f, 0f, 0f));
            Invoke(builder, "UpdateTvPlacement");
            bool secondHighValid = builder.Aim.Valid && Field<bool>(builder, "ghostValid");
            int countBeforeHigh = builder.Parts.Count;
            Invoke(builder, "PlaceGhostedPart");
            Check("second TV can hang above the first", secondHighValid
                && builder.Parts.Count == countBeforeHigh + 1,
                "highValid=" + secondHighValid + " count=" + builder.Parts.Count + " reason=" + builder.Aim.Reason);
            builder.HasSelection = false;
            builder.ClearAll();

            // ── 5. Larger ring: the bend radius follows the bore ────────────
            PlacedPart big = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(4.0f, 1.0f, false), basePoint, -1, false);
            float bigInner = big.Metrics.Radius - PartCatalog.HullRingWallThickness(big.Kind);
            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.5f, 0f), new Vector3(1f, 0f, 0f));
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Tv);
            Invoke(builder, "UpdateTvPlacement");
            Invoke(builder, "PlaceGhostedPart");
            Check("TV placed on 8 m ring", builder.Parts.Count == 2);
            if (builder.Parts.Count == 2)
            {
                ProceduralTv bigTv = builder.Parts[1].Visual.Root.GetComponent<ProceduralTv>();
                Mesh bm = bigTv.ScreenRenderer.GetComponent<MeshFilter>().sharedMesh;
                float expect = TvMesh.ScreenRadius(bigInner);
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (Vector3 p in bm.vertices)
                {
                    float r = Mathf.Sqrt((p.x * p.x) + (p.z * p.z));
                    lo = Mathf.Min(lo, r);
                    hi = Mathf.Max(hi, r);
                }

                Check("big ring bend radius matches bore",
                    Mathf.Abs(lo - expect) < 1e-3f && Mathf.Abs(hi - expect) < 1e-3f,
                    lo.ToString("F4") + ".." + hi.ToString("F4") + " vs " + expect.ToString("F4"));
                Check("big ring panel arc is shallower",
                    TvMesh.ScreenHalfAngle(bigInner) < TvMesh.ScreenHalfAngle(1.372f) - 0.1f);
            }

            builder.ClearAll();
        }
        finally
        {
            builder.HasSelection = false;
            builder.ClearAll();
            camera.transform.position = previousPosition;
            camera.transform.rotation = previousRotation;
        }

        Log.Append("RESULT ").Append(failures == 0 ? "PASS" : failures + " FAILURES").Append('\n');
        Debug.Log("[TvProbe]\n" + Log);
        return Log.ToString();
    }

    // ─── helpers ────────────────────────────────────────────────────────────

    private static void AimAtWall(SpacecraftBuilder builder, Camera camera, Vector3 eyeSite, Vector3 dirSite)
    {
        camera.transform.position = builder.Zone.SiteToRender(eyeSite);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(dirSite.normalized), builder.Zone.transform.up);
    }

    private static bool ScreenUvSpans(Mesh mesh)
    {
        if (mesh == null)
        {
            return false;
        }

        Vector2[] uv = mesh.uv;
        if (uv == null || uv.Length == 0)
        {
            return false;
        }

        float minU = float.MaxValue, maxU = float.MinValue;
        float minV = float.MaxValue, maxV = float.MinValue;
        for (int i = 0; i < uv.Length; i++)
        {
            minU = Mathf.Min(minU, uv[i].x);
            maxU = Mathf.Max(maxU, uv[i].x);
            minV = Mathf.Min(minV, uv[i].y);
            maxV = Mathf.Max(maxV, uv[i].y);
        }

        return minU < 1e-3f && maxU > 0.999f && minV < 1e-3f && maxV > 0.999f;
    }

    private static void Check(string name, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "  ok  " : "  FAIL ").Append(name);
        if (!string.IsNullOrEmpty(detail))
        {
            Log.Append("  [").Append(detail).Append(']');
        }

        Log.Append('\n');
    }

    private static string Dump(string prefix)
    {
        Log.Append("RESULT FAIL ").Append(prefix).Append('\n');
        Debug.Log("[TvProbe]\n" + Log);
        return Log.ToString();
    }

    private static void Invoke(object target, string method, params object[] args)
    {
        MethodInfo m = target.GetType().GetMethod(method, Flags);
        if (m == null)
        {
            Check("method " + method + " found", false);
            return;
        }

        try
        {
            m.Invoke(target, args);
        }
        catch (TargetInvocationException e)
        {
            Check("method " + method + " ran", false, e.InnerException != null
                ? e.InnerException.GetType().Name + ": " + e.InnerException.Message
                : e.Message);
        }
    }

    private static object InvokeGeneric(object target, string method, params object[] args)
    {
        MethodInfo m = target.GetType().GetMethod(method, Flags);
        if (m == null)
        {
            Check("method " + method + " found", false);
            return null;
        }

        return m.Invoke(target, args);
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo f = target.GetType().GetField(name, Flags);
        object v = f != null ? f.GetValue(target) : null;
        return v is T t ? t : default;
    }
}
