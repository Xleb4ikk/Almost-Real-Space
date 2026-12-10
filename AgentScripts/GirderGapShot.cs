// Temp cameras under a placed M-07 floor, framed on the hatch mouth.
using Galilego.Spacecraft;
using UnityEngine;

public static class GirderGapShot
{
    private static GameObject camGo;

    // True plan from below: +X of the part points up the screen.
    public static string Plan()
    {
        Cleanup();
        ProceduralFloor f = Pick();
        if (f == null)
        {
            return "no floor";
        }

        FloorShape s = f.Shape;
        return Place(f, new Vector3(s.HoleCenterRadius + 0.35f, -2.10f, 0f),
            new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f), 62f, "plan");
    }

    // Oblique from below-inside, looking out at the mouth.
    public static string Mouth()
    {
        Cleanup();
        ProceduralFloor f = Pick();
        if (f == null)
        {
            return "no floor";
        }

        FloorShape s = f.Shape;
        Vector3 target = new Vector3(s.HoleCenterRadius + 0.55f, -0.10f, 0f);
        return Place(f, new Vector3(0.55f, -1.30f, -0.55f), (target - new Vector3(0.55f, -1.30f, -0.55f)).normalized,
            Vector3.up, 58f, "mouth", target);
    }

    // Player-eye oblique under the deck, the way the part is seen in flight.
    public static string Hero()
    {
        Cleanup();
        ProceduralFloor f = Pick();
        if (f == null)
        {
            return "no floor";
        }

        Vector3 target = new Vector3(2.28f, -0.11f, 0.62f);
        Vector3 pos = new Vector3(1.05f, -0.62f, -0.05f);
        return Place(f, pos, (target - pos).normalized, Vector3.up, 62f, "hero", target);
    }

    // Tight look at the +Z girder end.
    public static string End()
    {
        Cleanup();
        ProceduralFloor f = Pick();
        if (f == null)
        {
            return "no floor";
        }

        FloorShape s = f.Shape;
        // The joint: the chord end, 30 mm inside the coaming's outer face.
        float cut = s.HoleRadius + 0.075f - 0.030f;
        float rMid = (s.OuterRadius - 0.185f + s.OuterRadius - 0.012f) * 0.5f;
        float xm = Mathf.Sqrt(Mathf.Max(0.01f, (rMid * rMid) - (cut * cut)));
        Vector3 target = new Vector3(xm, -0.145f, cut);
        Vector3 pos = target + new Vector3(-0.70f, -0.42f, -0.42f);
        return Place(f, pos, (target - pos).normalized, Vector3.up, 42f, "end", target);
    }

    private static string Place(ProceduralFloor f, Vector3 pos, Vector3 dir, Vector3 up,
        float fov, string mode)
    {
        return Place(f, pos, dir, up, fov, mode, pos + dir);
    }

    private static string Place(ProceduralFloor f, Vector3 pos, Vector3 dir, Vector3 up,
        float fov, string mode, Vector3 target)
    {
        var go = new GameObject("GirderGapCam");
        go.transform.SetParent(f.transform, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.LookRotation(dir, up);
        camGo = go;
        var cam = go.AddComponent<Camera>();
        cam.fieldOfView = fov;
        cam.nearClipPlane = 0.02f;
        cam.farClipPlane = 500f;
        return mode + " cam=" + pos + " target=" + target + " world=" + go.transform.position;
    }

    private static ProceduralFloor Pick()
    {
        ProceduralFloor[] floors = Object.FindObjectsByType<ProceduralFloor>(
            FindObjectsInactive.Include);
        for (int i = 0; i < floors.Length; i++)
        {
            if (floors[i].name.StartsWith("Пол") && floors[i].Radius > 2f)
            {
                return floors[i];
            }
        }

        return null;
    }

    public static string Cleanup()
    {
        GameObject[] all = Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include);
        int n = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name == "GirderGapCam")
            {
                Object.DestroyImmediate(all[i]);
                n++;
            }
        }

        camGo = null;
        return "cleaned " + n;
    }
}
