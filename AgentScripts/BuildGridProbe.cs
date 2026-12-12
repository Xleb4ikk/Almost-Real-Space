using System.Collections.Generic;
using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Play-mode check of the 0.1 m build lattice:
///   • a part aimed at a clear pad spot gets X/Z on the lattice and its base
///     exactly on the surface the ray hit;
///   • a part aimed at the sky gets X/Z on the lattice and Y a whole cell above
///     the pad;
///   • the size editors' Nudge is a lattice step.
/// Places nothing: it only asks the builder where the ghost would land, far
/// from the draft (so the node proximity snap does not answer instead), then
/// restores the camera it borrowed.
///
/// unity command run_script --file AgentScripts/BuildGridProbe.cs --entry BuildGridProbe.Run
/// </summary>
public static class BuildGridProbe
{
    public static string Run()
    {
        var builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null || builder.Zone == null || builder.Runner == null)
        {
            return "no builder/zone/runner";
        }

        Camera camera = Camera.main;
        if (camera == null)
        {
            return "no camera";
        }

        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        MethodInfo update = typeof(SpacecraftBuilder).GetMethod("UpdatePlacement", Flags);
        FieldInfo lastPivotField = typeof(SpacecraftBuilder).GetField("lastPivot", Flags);
        FieldInfo lastMetricsField = typeof(SpacecraftBuilder).GetField("lastMetrics", Flags);
        FieldInfo snapFoundField = typeof(SpacecraftBuilder).GetField("lastSnapFound", Flags);
        if (update == null || lastPivotField == null || lastMetricsField == null || snapFoundField == null)
        {
            return "probe cannot see UpdatePlacement/lastPivot/lastMetrics/lastSnapFound";
        }

        PresetAndCamera saved = PresetAndCamera.Capture(builder, camera);

        Vector3 eyeSite = builder.Zone.RenderToSite(camera.transform.position);
        if (!TryClearPadSpot(builder, new Vector2(eyeSite.x, eyeSite.z), 12f, out Vector2 center))
        {
            saved.Restore();
            return "no clear pad spot away from the draft";
        }

        float padTop = builder.Zone.PadTopYAt(center);

        builder.SelectedPreset = new PartPreset
        {
            Kind = PartKind.FuelTank,
            Form = TankForm.Cylinder,
            Radius = 1.5f,
            TopRadius = 1.5f,
            Height = 6f,
        };

        // 1. Straight down onto the pad: X/Z on the lattice, base ON the slab.
        // The site is tilted on the planet, so the aim is built in SITE axes and
        // converted, never by nudging the render-space Y.
        Quaternion siteRotation = builder.Zone.transform.rotation;
        Vector3 padCameraSite = new Vector3(center.x, padTop + 3.2f, center.y);
        camera.transform.position = builder.Zone.SiteToRender(padCameraSite);
        camera.transform.rotation = siteRotation * Quaternion.LookRotation(Vector3.down, Vector3.forward);
        update.Invoke(builder, null);
        Vector3 pivot = (Vector3)lastPivotField.GetValue(builder);
        PartMetrics metrics = (PartMetrics)lastMetricsField.GetValue(builder);
        bool padSnappedToNode = (bool)snapFoundField.GetValue(builder);
        float bottom = pivot.y + metrics.Bottom;
        bool padX = OnGrid(pivot.x);
        bool padZ = OnGrid(pivot.z);
        bool rests = Mathf.Abs(bottom - padTop) < 0.02f;

        // 2. Straight up: no surface, the free air fallback is a whole cell above the pad.
        camera.transform.position = builder.Zone.SiteToRender(
            new Vector3(center.x, padTop + 8f, center.y));
        camera.transform.rotation = siteRotation * Quaternion.LookRotation(Vector3.up, Vector3.forward);
        update.Invoke(builder, null);
        Vector3 airPivot = (Vector3)lastPivotField.GetValue(builder);
        PartMetrics airMetrics = (PartMetrics)lastMetricsField.GetValue(builder);
        bool airSnappedToNode = (bool)snapFoundField.GetValue(builder);
        float airPad = builder.Zone.PadTopYAt(new Vector2(airPivot.x, airPivot.z));
        float airBottom = airPivot.y + airMetrics.Bottom;
        bool airX = OnGrid(airPivot.x);
        bool airZ = OnGrid(airPivot.z);
        bool airCell = OnGrid(airBottom - airPad);

        // 3. The size editor nudge is a lattice step.
        MethodInfo nudge = typeof(BuilderUI).GetMethod("Nudge", BindingFlags.Static | BindingFlags.NonPublic);
        float nudged = nudge != null
            ? (float)nudge.Invoke(null, new object[] { 1.37f, 0.1f, 0.2f, 15f })
            : -1f;

        saved.Restore();

        return string.Format(
            "pad: nodeSnap={0} x={1:F3}({2}) z={3:F3}({4}) base-pad={5:F3}({6}) | air: nodeSnap={7} x={8:F3}({9}) z={10:F3}({11}) cell={12:F3}({13}) | nudge(1.37+0.1)={14} step={15}",
            padSnappedToNode, pivot.x, padX, pivot.z, padZ, bottom - padTop, rests,
            airSnappedToNode, airPivot.x, airX, airPivot.z, airZ, airBottom - airPad, airCell,
            nudged, BuildGrid.Step);
    }

    private static bool OnGrid(float meters)
    {
        float cells = meters / BuildGrid.Step;
        return Mathf.Abs(cells - Mathf.Round(cells)) < 2e-3f;
    }

    /// <summary>A pad point with a free footprint and no draft part within reach.</summary>
    private static bool TryClearPadSpot(
        SpacecraftBuilder builder, Vector2 preferred, float clearance, out Vector2 center)
    {
        IReadOnlyList<PlacedPart> parts = builder.Parts;
        center = default;
        if (Free(preferred))
        {
            center = preferred;
            return true;
        }

        for (float radius = 1f; radius <= 14f; radius += 1f)
        {
            for (int step = 0; step < 24; step++)
            {
                float angle = (Mathf.PI * 2f * step) / 24f;
                var probe = new Vector2(
                    preferred.x + (Mathf.Cos(angle) * radius),
                    preferred.y + (Mathf.Sin(angle) * radius));
                if (Free(probe))
                {
                    center = probe;
                    return true;
                }
            }
        }

        return false;

        bool Free(Vector2 p)
        {
            if (!BuildMath.FootprintInside(builder.Zone.Polygon, p, 2f))
            {
                return false;
            }

            if (parts == null)
            {
                return true;
            }

            for (int i = 0; i < parts.Count; i++)
            {
                float dx = p.x - parts[i].Pivot.x;
                float dz = p.y - parts[i].Pivot.z;
                if ((dx * dx) + (dz * dz) < clearance * clearance)
                {
                    return false;
                }
            }

            return true;
        }
    }

    private struct PresetAndCamera
    {
        private PartPreset preset;
        private Vector3 position;
        private Quaternion rotation;
        private SpacecraftBuilder builder;
        private Camera camera;

        public static PresetAndCamera Capture(SpacecraftBuilder b, Camera c)
        {
            return new PresetAndCamera
            {
                builder = b,
                camera = c,
                preset = b.SelectedPreset,
                position = c.transform.position,
                rotation = c.transform.rotation,
            };
        }

        public void Restore()
        {
            builder.SelectedPreset = preset;
            camera.transform.position = position;
            camera.transform.rotation = rotation;
        }
    }
}
