using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using Galilego.Universe;

// Aims the player camera at the ground on a moonlit night and saves a PNG, so the
// moonlight level can be checked by eye after a shader change.
//
// Entry: MoonNightShot.Main  (args: "label,minMoonEl,maxSunEl,pitchDeg")
public static class MoonNightShot
{
    public static void Main(string args)
    {
        string label = "night";
        double minMoonEl = 10d;
        double maxSunEl = -25d;
        double pitch = -25d;
        if (!string.IsNullOrEmpty(args))
        {
            string[] p = args.Split(',');
            if (p.Length > 0 && p[0].Length > 0) label = p[0];
            if (p.Length > 1) double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out minMoonEl);
            if (p.Length > 2) double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out maxSunEl);
            if (p.Length > 3) double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out pitch);
        }

        var go = new GameObject("MoonNightShot");
        UnityEngine.Object.DontDestroyOnLoad(go);
        var shot = go.AddComponent<MoonNightShotBehaviour>();
        shot.Label = label;
        shot.MinMoonElevation = minMoonEl;
        shot.MaxSunElevation = maxSunEl;
        shot.PitchDegrees = pitch;
        Debug.Log($"[MoonNightShot] started label={label} minMoonEl={minMoonEl} maxSunEl={maxSunEl} pitch={pitch}");
    }
}

public sealed class MoonNightShotBehaviour : MonoBehaviour
{
    public string Label = "night";
    public double MinMoonElevation = 10d;
    public double MaxSunElevation = -25d;
    public double PitchDegrees = -25d;

    private SimulationRunner runner;
    private MoonlightSystem moon;
    private SkyEnvironment sky;
    private Camera cam;
    private FirstPersonCamera fpc;
    private double started;
    private double armedAt = -1d;
    private bool aimed;
    private bool done;
    private int shots;

    private void Start()
    {
        runner = FindAnyObjectByType<SimulationRunner>();
        moon = FindAnyObjectByType<MoonlightSystem>();
        sky = FindAnyObjectByType<SkyEnvironment>();
        cam = Camera.main;
        fpc = FindAnyObjectByType<FirstPersonCamera>();
        started = Time.realtimeSinceStartupAsDouble;
    }

    private void Update()
    {
        if (done || runner == null || moon == null || cam == null)
        {
            return;
        }

        if (!aimed && runner.CameraBody != null)
        {
            // Stop the player controller from fighting the diagnostic aim.
            if (fpc != null && fpc.enabled)
            {
                fpc.enabled = false;
            }

            runner.CameraBody.EvaluateWorldState(runner.TimeSeconds, out Galilego.Core.Vector3d bodyPos, out _);
            Galilego.Core.Vector3d rel = runner.PlayerPosition - bodyPos;
            rel = rel / rel.Magnitude;
            Vector3 up = AstroFrame.ToSimulation(rel);
            Vector3 moonDir = moon.MoonDirectionSim.sqrMagnitude > 0.5f
                ? moon.MoonDirectionSim.normalized
                : Vector3.forward;
            Vector3 flatMoon = Vector3.ProjectOnPlane(moonDir, up);
            if (flatMoon.sqrMagnitude < 1e-4f)
            {
                flatMoon = Vector3.ProjectOnPlane(cam.transform.forward, up);
            }

            flatMoon.Normalize();
            float pitchRad = (float)(PitchDegrees * Math.PI / 180d);
            Vector3 forward = ((flatMoon * Mathf.Cos(pitchRad)) + (up * Mathf.Sin(pitchRad))).normalized;
            cam.transform.rotation = Quaternion.LookRotation(forward, up);
            aimed = true;
            Debug.Log("[MoonNightShot] aimed at ground, forward=" + forward + " up=" + up);
        }

        bool night = sky != null && sky.SunElevationDeg < MaxSunElevation
            && moon.MoonElevationDeg > MinMoonElevation;
        if (night && armedAt < 0d)
        {
            armedAt = Time.realtimeSinceStartupAsDouble;
            if (runner.Warp != null)
            {
                runner.Warp.SetWarpFactor(1d);
            }
        }
        else if (!night && armedAt < 0d)
        {
            if (runner.Warp != null && runner.Warp.Mode != Galilego.Events.WarpMode.Full)
            {
                runner.Warp.SetWarpFactor(1000d);
            }
        }

        if (armedAt > 0d && Time.realtimeSinceStartupAsDouble - armedAt > 1.2d && shots < 2)
        {
            shots++;
            string name = MoonNightShotOut(label: Label, index: shots);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[MoonNightShot] {0}: t={1:F1}s sunEl={2:F2} moonEl={3:F2} eyeEv={4:F2} sunEv={5:F2} _TerrainSun={6:F2} moonColor={7:E3} moonInt={8:E3} file={9}",
                Label, runner.TimeSeconds, sky != null ? sky.SunElevationDeg : 0d, moon.MoonElevationDeg,
                sky != null ? sky.EyeEv : 0d, sky != null ? sky.SunEv : 0d,
                Shader.GetGlobalFloat("_TerrainSun"), MoonColorMagnitude(),
                moon.MoonLight != null ? moon.MoonLight.intensity : 0f, name));

            if (shots >= 2)
            {
                done = true;
                enabled = false;
            }
            else
            {
                // Second shot 6 sim-minutes later (same night, slightly different phase).
                armedAt = Time.realtimeSinceStartupAsDouble;
                if (runner.Warp != null)
                {
                    runner.Warp.SetWarpFactor(50d);
                }
            }
        }

        if (Time.realtimeSinceStartupAsDouble - started > 240d)
        {
            Debug.LogWarning("[MoonNightShot] timeout");
            done = true;
            enabled = false;
        }
    }

    private static double MoonColorMagnitude()
    {
        Vector4 v = Shader.GetGlobalVector("_MoonLightColor");
        return Math.Sqrt((v.x * v.x) + (v.y * v.y) + (v.z * v.z));
    }

    private string MoonNightShotOut(string label, int index)
    {
        Directory.CreateDirectory("AgentScripts/out");
        string path = "AgentScripts/out/night_" + label + "_" + index + ".png";
        Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
        if (shot == null)
        {
            return "capture-failed";
        }

        File.WriteAllBytes(path, shot.EncodeToPNG());
        Destroy(shot);
        return Path.GetFullPath(path);
    }
}
