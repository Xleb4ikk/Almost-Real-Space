using System;
using System.Text;
using Galilego.Core;
using Galilego.Universe;
using UnityEngine;

// Play-mode camera placement for terrain-look probes: stand at a body point at a
// given altitude and look along a compass azimuth with a pitch.
//   unity command run_script --file AgentScripts/BandShot.cs --entry BandShot.Place
//     --args '["Terra", -76.0, 170.0, 1917, 293, -2]'
public static class BandShot
{
    public static string Place(string bodyName, double lat, double lon, double altitudeMetres, double azimuthDeg, double pitchDeg)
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

        var terrain = body != null ? body.Terrain as HeightfieldTerrain : null;
        if (terrain == null)
        {
            return "NO TERRAIN";
        }

        CheatMenu menu = UnityEngine.Object.FindAnyObjectByType<CheatMenu>();
        if (menu != null)
        {
            menu.NoclipExternallyDriven = true;
        }

        double t = runner.TimeSeconds;
        double h = terrain.GetHeightMeters(body, lat * Math.PI / 180.0, lon * Math.PI / 180.0);
        body.EvaluateWorldState(t, out Vector3d bodyPos, out Vector3d bodyVel);
        body.GetSurfaceState(lat, lon, h + 2.0, t, out Vector3d groundPos, out Vector3d surfaceVel);
        Vector3d radial = (groundPos - bodyPos).Normalized;

        runner.SetPlayerOnSurface(groundPos, surfaceVel);
        SetNoclipUp(runner, radial);
        runner.SetNoclip(true, radial);
        SetNoclipUp(runner, radial);
        runner.PlayerIntent.NoclipDirection = Vector3d.Zero;
        runner.PlayerIntent.NoclipSpeed = 0.0;
        runner.TeleportTo(groundPos + (radial * Math.Max(2.0, altitudeMetres)), bodyVel);
        runner.SetDominantBodyForDebug(body);

        Vector3d east = Vector3d.Cross(new Vector3d(0d, 0d, 1d), radial);
        if (east.SqrMagnitude < 1e-12d)
        {
            east = new Vector3d(1d, 0d, 0d);
        }

        east = east.Normalized;
        Vector3d north = Vector3d.Cross(radial, east).Normalized;
        double az = azimuthDeg * Math.PI / 180.0;
        Vector3d flat = (east * Math.Sin(az)) + (north * Math.Cos(az));
        double pitch = pitchDeg * Math.PI / 180.0;
        Vector3d aim = (flat * Math.Cos(pitch)) + (radial * Math.Sin(pitch));

        FirstPersonCamera cam = UnityEngine.Object.FindAnyObjectByType<FirstPersonCamera>();
        if (cam != null)
        {
            cam.ClearFocus();
            cam.SnapLookDirection(AstroFrame.ToSimulation(aim.Normalized));
        }

        var sb = new StringBuilder();
        sb.Append(bodyName).Append(" lat=").Append(lat.ToString("F2"))
            .Append(" lon=").Append(lon.ToString("F2"))
            .Append(" groundH=").Append(h.ToString("F0"))
            .Append(" alt=").Append(altitudeMetres.ToString("F0"))
            .Append(" az=").Append(azimuthDeg.ToString("F0"))
            .Append(" pitch=").Append(pitchDeg.ToString("F0"));
        return sb.ToString();
    }

    private static void SetNoclipUp(SimulationRunner runner, Vector3d radial)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        System.Reflection.FieldInfo up = typeof(SimulationRunner).GetField("noclipUpAstro", flags);
        System.Reflection.FieldInfo valid = typeof(SimulationRunner).GetField("noclipUpValid", flags);
        up?.SetValue(runner, radial);
        valid?.SetValue(runner, true);
    }
}
