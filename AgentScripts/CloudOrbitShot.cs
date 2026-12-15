using System;
using System.Text;
using Galilego.Core;
using Galilego.Universe;
using UnityEngine;

// Places the noclip camera on the day side of a body at a given altitude above
// the surface, looking straight down at the planet centre. Used to capture a
// whole-disc cloud screenshot for A/B comparison.
//   unity command run_script --file AgentScripts/CloudOrbitShot.cs --entry CloudOrbitShot.Place
//     --args '["Terra", 1500000, 20, 10]'
public static class CloudOrbitShot
{
    public static string Place(string bodyName, double altitudeMetres, double offsetLonDeg, double offsetLatDeg)
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null || runner.SystemState == null || runner.SystemState.Root == null)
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
            return "NO BODY";
        }

        CheatMenu menu = UnityEngine.Object.FindAnyObjectByType<CheatMenu>();
        if (menu != null)
        {
            menu.NoclipExternallyDriven = true;
        }

        double t = runner.TimeSeconds;
        body.EvaluateWorldState(t, out Vector3d bodyPos, out Vector3d bodyVel);
        runner.SystemState.Root.EvaluateWorldState(t, out Vector3d starPos, out _);
        Vector3d toStar = (starPos - bodyPos).Normalized;
        Vector3d east = Vector3d.Cross(new Vector3d(0d, 0d, 1d), toStar);
        if (east.SqrMagnitude < 1e-9d)
        {
            east = Vector3d.Cross(new Vector3d(1d, 0d, 0d), toStar);
        }

        east = east.Normalized;
        Vector3d north = Vector3d.Cross(toStar, east).Normalized;
        Vector3d radial = (toStar
            + (east * Math.Tan(offsetLonDeg * Math.PI / 180d))
            + (north * Math.Tan(offsetLatDeg * Math.PI / 180d))).Normalized;

        Vector3d position = bodyPos + (radial * (body.Radius + altitudeMetres));
        runner.SetPlayerOnSurface(position, bodyVel);
        SetNoclipUp(runner, radial);
        runner.SetNoclip(true, radial);
        SetNoclipUp(runner, radial);
        runner.PlayerIntent.NoclipDirection = Vector3d.Zero;
        runner.PlayerIntent.NoclipSpeed = 0.0;
        runner.TeleportTo(position, bodyVel);
        runner.SetDominantBodyForDebug(body);

        FirstPersonCamera cam = UnityEngine.Object.FindAnyObjectByType<FirstPersonCamera>();
        if (cam != null)
        {
            cam.ClearFocus();
            cam.SnapLookDirection(AstroFrame.ToSimulation(-radial));
        }

        var sb = new StringBuilder();
        sb.Append(bodyName).Append(" alt=").Append(altitudeMetres.ToString("F0"))
            .Append(" radial=(").Append(radial.X.ToString("F3")).Append(",").Append(radial.Y.ToString("F3")).Append(",").Append(radial.Z.ToString("F3")).Append(")")
            .Append(" fov=").Append(cam != null ? cam.DefaultFieldOfView.ToString("F1") : "null");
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
