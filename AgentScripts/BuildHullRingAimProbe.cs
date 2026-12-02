using System.Collections.Generic;
using Galilego.Building;
using UnityEngine;

// Regression probe for the "RMB seals the ring at the camera's height, not the
// one under the crosshair" report. A hull ring is a hollow tube: from inside a
// ring stack a solid-body pick hits the far outer wall of the ring whose span
// contains the eye. The hollow pick must land on the ring under the reticle.
//
// Entry: BuildHullRingAimProbe.Main
public static class BuildHullRingAimProbe
{
    public static void Main()
    {
        const float R = 2.5f;
        const float H = 1f;
        var metrics = PartCatalog.MeasureHullRing(R, H, false);
        var parts = new List<PlacedPart>();
        for (int i = 0; i < 6; i++)
        {
            parts.Add(new PlacedPart
            {
                Kind = PartKind.HullRing,
                Metrics = metrics,
                Pivot = new Vector3(0f, i * H, 0f),
                ParentIndex = i - 1,
            });
        }

        // Eye inside the bore at 1.3 m, looking up 45°: the reticle is on ring 4
        // (4..5 m), the eye itself is in ring 1 (1..2 m).
        var origin = new Vector3(1f, 1.3f, -1f);
        var direction = new Vector3(0f, Mathf.Sin(45f * Mathf.Deg2Rad),
            Mathf.Cos(45f * Mathf.Deg2Rad)).normalized;

        int oldPick = Nearest(parts, origin, direction, solid: true);
        int newPick = Nearest(parts, origin, direction, solid: false);

        int[] votes = new int[parts.Count];
        BuildMath.TryRaycastParts(parts, origin, new[] { direction }, votes, BuildMath.SnapReach,
            out int sharedPick, out _);

        bool upTheBore = BuildMath.TryRaycastParts(parts, new Vector3(0f, 1.3f, 0f),
            new[] { Vector3.up }, votes, BuildMath.SnapReach, out _, out _);

        int failures = 0;
        failures += Check("hollow pick from inside the bore", newPick, 4);
        failures += Check("delete / eyedropper pick", sharedPick, 4);
        failures += Check("straight up the open bore", upTheBore ? 1 : -1, -1);

        Debug.Log("[BuildHullRingAimProbe] old solid pick=" + oldPick + " new=" + newPick
            + " shared=" + sharedPick + " upBoreHit=" + upTheBore
            + " -> " + (failures == 0 ? "PASS" : failures + " FAIL"));
    }

    private static int Nearest(List<PlacedPart> parts, Vector3 origin, Vector3 direction, bool solid)
    {
        int best = -1;
        float bestT = BuildMath.SnapReach;
        float wall = PartCatalog.HullRingWallThickness(PartKind.HullRing);
        for (int i = 0; i < parts.Count; i++)
        {
            PlacedPart p = parts[i];
            bool hit = solid
                ? BuildMath.RayFrustum(origin, direction, p.Pivot,
                    p.Metrics.Radius, p.Metrics.TopRadius, p.Metrics.Height, out float t)
                : BuildMath.RayHollowCylinder(origin, direction, p.Pivot,
                    p.Metrics.Radius, p.Metrics.Radius - wall, p.Metrics.Height, out t);
            if (hit && t < bestT)
            {
                bestT = t;
                best = i;
            }
        }

        return best;
    }

    private static int Check(string what, int actual, int expected)
    {
        bool ok = actual == expected;
        Debug.Log("[BuildHullRingAimProbe] " + (ok ? "PASS " : "FAIL ") + what
            + ": " + actual + " (expected " + expected + ")");
        return ok ? 0 : 1;
    }
}
