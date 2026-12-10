using System.Collections.Generic;
using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Live check of the M-08 lid placement decision, Play mode only:
/// builds a ring right under the player (the "standing inside / above the ring"
/// view), casts the aim ray at the far inner wall instead of the axis point,
/// and verifies: generous top snap, pad validity, AddPart with the ring as the
/// parent, the lid taking the ring's diameter, and the launch lid standing down.
/// Removes everything it added afterwards.
///
/// unity run_script --file AgentScripts/HullCapPlaceProbe.cs --entry HullCapPlaceProbe.Run
/// </summary>
public static class HullCapPlaceProbe
{
    public static string Run()
    {
        var builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null || builder.Zone == null || builder.Runner == null)
        {
            return "no builder/zone/runner";
        }

        if (!builder.Runner.BuildMode || builder.PhysicsOn)
        {
            return "not in build mode";
        }

        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var parts = (List<PlacedPart>)typeof(SpacecraftBuilder)
            .GetField("parts", Flags).GetValue(builder);
        if (parts == null)
        {
            return "no parts list";
        }

        Camera camera = Camera.main;
        if (camera == null)
        {
            return "no camera";
        }

        int baseCount = parts.Count;
        Vector3 eye = builder.Zone.RenderToSite(camera.transform.position);
        Vector3 forward = builder.Zone.transform.InverseTransformDirection(camera.transform.forward);

        // A clear pad spot for the 3 m test ring: the reporter's ring fits the pad,
        // but the player may stand near its edge — the lid must not fail for that
        // reason while we are testing the aim.
        Vector2 center = new Vector2(eye.x, eye.z);
        bool spot = BuildMath.FootprintInside(builder.Zone.Polygon, center, 1.6f);
        for (float radius = 0.5f; !spot && radius <= 10f; radius += 0.5f)
        {
            for (int step = 0; step < 16 && !spot; step++)
            {
                float angle = (Mathf.PI * 2f * step) / 16f;
                Vector2 probe = new Vector2(
                    eye.x + (Mathf.Cos(angle) * radius), eye.z + (Mathf.Sin(angle) * radius));
                if (BuildMath.FootprintInside(builder.Zone.Polygon, probe, 1.6f))
                {
                    center = probe;
                    spot = true;
                }
            }
        }

        if (!spot)
        {
            return "no clear spot on the pad";
        }

        // A 1 m tall ring on the pad: the camera is above it, the reticle is on
        // the far inner wall — the view the reporter had.
        float padTop = builder.Zone.PadTopYAt(center);
        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, true);
        PlacedPart ring = builder.AddPart(
            PartKind.HullRing, ringMetrics, new Vector3(center.x, padTop, center.y), -1, false,
            hullRingSealed: true);
        if (ring == null)
        {
            return "ring AddPart failed";
        }

        int ringIndex = parts.Count - 1;

        // Reticle on the far inner wall near the floor: a 3 m ring's top centre
        // is NOT under the crosshair here, which is exactly what used to fail.
        Vector3 eyePoint = new Vector3(center.x - (forward.x * 1.2f), padTop + 2.0f,
            center.y - (forward.z * 1.2f));
        Vector3 target = new Vector3(center.x + (forward.x * 1.15f), padTop + 0.2f,
            center.y + (forward.z * 1.15f));
        Vector3 rayOrigin = eyePoint;
        Vector3 rayDirection = (target - eyePoint).normalized;

        bool snapped = BuildMath.TryFindTopNodeAim(
            parts, rayOrigin, rayDirection, 1.05f, out BuildMath.SnapHit snap);
        bool snappedRing = snapped && snap.PartIndex == ringIndex && snap.OnTop;
        bool onTop = snappedRing && Mathf.Abs(snap.Pivot.y - (padTop + ringMetrics.Height)) < 1e-3f;

        PartMetrics lid = PartCatalog.MeasureHullCap(ringMetrics.TopRadius);
        MethodInfo check = typeof(SpacecraftBuilder).GetMethod(
            "CheckPlacement", Flags, null,
            new[] { typeof(Vector3), typeof(PartMetrics), typeof(int), typeof(PartKind), typeof(string).MakeByRefType() },
            null);
        object[] checkArgs = { snap.Pivot, lid, ringIndex, PartKind.HullCap, null };
        bool placeable = check != null && (bool)check.Invoke(builder, checkArgs);

        PlacedPart cap = builder.AddPart(
            PartKind.HullCap, lid, snap.Pivot, ringIndex, true);
        bool parented = cap != null && cap.ParentIndex == ringIndex && ring.TopOccupied
            && cap.BottomOccupied;
        bool diameter = cap != null && Mathf.Abs(cap.Metrics.Radius - ringMetrics.TopRadius) < 1e-3f;
        bool mass = cap != null && cap.Metrics.MassKg > 20d;

        // Put the draft back exactly as it was (the parts go away with their visuals).
        while (parts.Count > baseCount)
        {
            builder.RemoveAt(parts.Count - 1);
        }

        return string.Format(
            "ring={0} snapped={1} snappedRing={2} onTop={3} placeable={4} reason='{5}' parented={6} diameter={7} mass={8} restored={9}",
            ringIndex, snapped, snappedRing, onTop, placeable, checkArgs[4], parented, diameter, mass,
            parts.Count == baseCount);
    }
}
