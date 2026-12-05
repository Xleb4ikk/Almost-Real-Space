using Galilego.Spacecraft;
using UnityEngine;

// Glazing width probe: the window share must move BOTH the aim test and the mesh.
// Entry: HullRingGlazingProbe.Main
public static class HullRingGlazingProbe
{
    public static void Main()
    {
        const float radius = 1.5f;
        const float height = 1.2f;
        int failures = 0;
        float previousArc = 0f;
        int previousTris = 0;

        float[] shares = { 0.1f, 0.3f, 0.5f, 0.9f };
        for (int i = 0; i < shares.Length; i++)
        {
            float share = shares[i];
            var shape = new HullRingShape
            {
                Radius = radius,
                Height = height,
                OuterSkin = 0.016f,
                Cavity = HullRingMesh.WindowCavity,
                InnerLiner = 0.016f,
                FlangeHeight = 0.075f,
                FlangeOverhang = 0.008f,
                Segments = 120,
                BoltCount = 32,
                Windows = 2,
                WindowsShare = share,
                Sealed = false,
                MetersPerTile = 0.5f,
            };

            Mesh mesh = ProceduralHullRing.BuildHullRing(shape);
            int glassTris = mesh.GetTriangles(HullRingMesh.SubGlass).Length / 3;

            // Angular width of the glazing at mid height, sampled from the aim test.
            const int steps = 1440;
            float arc = 0f;
            for (int s = 0; s < steps; s++)
            {
                float angle = Mathf.PI * 2f * s / steps;
                if (HullRingMesh.IsGlassAt(radius, height, share, angle, height * 0.5f))
                {
                    arc += Mathf.PI * 2f / steps;
                }
            }

            float expected = share * Mathf.PI * 2f;
            bool arcOk = Mathf.Abs(arc - expected) < 0.02f;
            bool grew = i == 0 || (arc > previousArc + 0.01f && glassTris >= previousTris);
            bool centre = HullRingMesh.IsGlassAt(radius, height, share, Mathf.PI * 0.5f, height * 0.5f);
            bool gap = !HullRingMesh.IsGlassAt(radius, height, share, 0f, height * 0.5f);
            bool topEdge = !HullRingMesh.IsGlassAt(radius, height, share, Mathf.PI * 0.5f, 0.02f);
            double mass = ProceduralHullRing.EstimateWindowMassKg(radius, height, false, share);

            Debug.Log(string.Format(
                "[GlazingProbe] share={0:F2} arc={1:F1}° (expected {2:F1}°) glassTris={3} mass={4:F0} kg",
                share, arc * Mathf.Rad2Deg, expected * Mathf.Rad2Deg, glassTris, mass));

            failures += Check("arc " + share, arcOk);
            failures += Check("grows " + share, grew);
            failures += Check("centre is glass " + share, centre);
            failures += Check("gap is metal " + share, gap);
            failures += Check("flange is metal " + share, topEdge);

            Object.DestroyImmediate(mesh);
            previousArc = arc;
            previousTris = glassTris;
        }

        // A ring too short for windows: no glass anywhere.
        bool shortRing = !HullRingMesh.WindowsFit(radius, 0.25f, 0.3f);
        bool shortAim = !HullRingMesh.IsGlassAt(radius, 0.25f, 0.3f, Mathf.PI * 0.5f, 0.12f);
        failures += Check("short ring has no windows", shortRing && shortAim);

        Debug.Log("[GlazingProbe] " + (failures == 0 ? "PASS" : failures + " FAIL"));
    }

    private static int Check(string what, bool ok)
    {
        Debug.Log("[GlazingProbe] " + (ok ? "PASS " : "FAIL ") + what);
        return ok ? 0 : 1;
    }
}
