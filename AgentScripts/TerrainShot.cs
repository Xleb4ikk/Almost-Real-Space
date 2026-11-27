using System;
using System.Text;
using Galilego.Core;
using Galilego.Universe;
using UnityEngine;

// Places the player camera at a body point during Play (noclip, level horizon),
// aimed at the highest nearby ground. Wait a few seconds, then capture.
//   unity command run_script --file AgentScripts/TerrainShot.cs --entry TerrainShot.Place
//     --args '["Terra", -10.2, 50.27, 1500, "peak"]'
public static class TerrainShot
{
    public static string Place(string bodyName, double lat, double lon, double altitudeMetres, string look)
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null || runner.SystemState == null)
        {
            return "NO RUNNER";
        }

        OrbitingBody body = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies)
        {
            if (b.Name == bodyName)
            {
                body = b;
                break;
            }
        }

        if (body == null)
        {
            return "NO BODY " + bodyName;
        }

        CheatMenu menu = UnityEngine.Object.FindAnyObjectByType<CheatMenu>();
        if (menu != null)
        {
            menu.NoclipExternallyDriven = true;
        }

        var terrain = body.Terrain as HeightfieldTerrain;
        if (terrain == null)
        {
            return "NO TERRAIN";
        }

        double h = terrain.GetHeightMeters(body, lat * Math.PI / 180.0, lon * Math.PI / 180.0);
        double t = runner.TimeSeconds;
        body.EvaluateWorldState(t, out Vector3d bodyPos, out Vector3d bodyVel);
        body.GetSurfaceState(lat, lon, h + 2.0, t, out Vector3d groundPos, out Vector3d surfaceVel);
        Vector3d radial = (groundPos - bodyPos).Normalized;

        runner.SetPlayerOnSurface(groundPos, surfaceVel);
        SimulationRunnerSetNoclipUp(runner, radial);
        runner.SetNoclip(true, radial);
        SimulationRunnerSetNoclipUp(runner, radial);
        runner.PlayerIntent.NoclipDirection = Vector3d.Zero;
        runner.PlayerIntent.NoclipSpeed = 0.0;
        runner.TeleportTo(groundPos + (radial * Math.Max(2.0, altitudeMetres)), bodyVel);
        runner.SetDominantBodyForDebug(body);

        double aimLat = lat;
        double aimLon = lon;
        if (string.Equals(look, "peak", StringComparison.OrdinalIgnoreCase))
        {
            FindPeak(terrain, lat, lon, out aimLat, out aimLon);
        }

        double aimH = terrain.GetHeightMeters(body, aimLat * Math.PI / 180.0, aimLon * Math.PI / 180.0);
        body.GetSurfaceState(aimLat, aimLon, aimH, t, out Vector3d aimPos, out _);
        Vector3d east = Vector3d.Cross(new Vector3d(0d, 0d, 1d), radial);
        if (east.SqrMagnitude < 1e-12d)
        {
            east = new Vector3d(1d, 0d, 0d);
        }

        east = east.Normalized;
        Vector3d north = Vector3d.Cross(radial, east).Normalized;
        Vector3d aim;
        if (string.Equals(look, "down", StringComparison.OrdinalIgnoreCase))
        {
            aim = -radial;
        }
        else if (string.Equals(look, "east", StringComparison.OrdinalIgnoreCase))
        {
            aim = east;
        }
        else if (string.Equals(look, "north", StringComparison.OrdinalIgnoreCase))
        {
            aim = north;
        }
        else if (string.Equals(look, "south", StringComparison.OrdinalIgnoreCase))
        {
            aim = -north;
        }
        else if (string.Equals(look, "west", StringComparison.OrdinalIgnoreCase))
        {
            aim = -east;
        }
        else
        {
            aim = (aimPos - (groundPos + (radial * altitudeMetres))).Normalized;
        }
        FirstPersonCamera cam = UnityEngine.Object.FindAnyObjectByType<FirstPersonCamera>();
        if (cam != null)
        {
            // The ship is often at another body after a teleport; a focus pose left on
            // it would blur the ground at the new site (DOF focused 1e11 m away).
            cam.ClearFocus();
            cam.SnapLookDirection(AstroFrame.ToSimulation(aim));
        }

        var sb = new StringBuilder();
        sb.Append(bodyName).Append(" lat=").Append(lat.ToString("F2"))
            .Append(" lon=").Append(lon.ToString("F2"))
            .Append(" h=").Append(h.ToString("F0"))
            .Append(" alt=").Append(altitudeMetres.ToString("F0"))
            .Append(" aim=").Append(aimLat.ToString("F2")).Append(',').Append(aimLon.ToString("F2"))
            .Append(" noclip=").Append(runner.NoclipActive)
            .Append(" upDot=").Append(Vector3d.Dot(runner.PlayerUpAstro.Normalized, radial).ToString("F3"));
        return sb.ToString();
    }

    private static void SimulationRunnerSetNoclipUp(SimulationRunner runner, Vector3d radial)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        System.Reflection.FieldInfo up = typeof(SimulationRunner).GetField("noclipUpAstro", flags);
        System.Reflection.FieldInfo valid = typeof(SimulationRunner).GetField("noclipUpValid", flags);
        up?.SetValue(runner, radial);
        valid?.SetValue(runner, true);
    }

    private static void FindPeak(HeightfieldTerrain terrain, double lat, double lon, out double peakLat, out double peakLon)
    {
        peakLat = lat;
        peakLon = lon;
        double best = double.MinValue;
        for (int dy = -20; dy <= 20; dy++)
        {
            double la = lat + (dy * 0.05);
            if (la < -89.0 || la > 89.0) continue;
            for (int dx = -20; dx <= 20; dx++)
            {
                double lo = lon + (dx * 0.05);
                double h = terrain.GetHeightMeters(null, la * Math.PI / 180.0, lo * Math.PI / 180.0);
                if (h > best)
                {
                    best = h;
                    peakLat = la;
                    peakLon = lo;
                }
            }
        }
    }
}
