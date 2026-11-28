using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Galilego.Events;
using Galilego.Universe;

// Diagnoses the reported "the Moon lights the whole world very brightly for a
// couple of moments at night" flash. Runs in Play, warps time, records every
// light channel the night depends on plus the mean brightness of the actual
// Game view, and writes a CSV + PNG of any frame whose screen brightness spikes.
//
// Entry: MoonFlashProbe.Main
public static class MoonFlashProbe
{
    public const string OutDir = "AgentScripts/out";

    public static void Main(string args)
    {
        double warp = 1000d;
        double seconds = 120d;
        if (!string.IsNullOrEmpty(args))
        {
            string[] parts = args.Split(',');
            if (parts.Length > 0) double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out warp);
            if (parts.Length > 1) double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
        }

        Directory.CreateDirectory(OutDir);
        var go = new GameObject("MoonFlashProbe");
        UnityEngine.Object.DontDestroyOnLoad(go);
        var probe = go.AddComponent<MoonFlashProbeBehaviour>();
        probe.WarpFactor = warp;
        probe.DurationSeconds = seconds;
        Debug.Log($"[MoonFlashProbe] started warp={warp} seconds={seconds}");
    }
}

public sealed class MoonFlashProbeBehaviour : MonoBehaviour
{
    public double WarpFactor = 1000d;
    public double DurationSeconds = 120d;

    private SimulationRunner runner;
    private MoonlightSystem moon;
    private SkyEnvironment sky;
    private StarRenderer star;
    private Light sunLight;
    private Light moonLight;
    private Camera cam;

    private double startRealtime;
    private double startSimTime;
    private double lastCapture;
    private int frame;
    private int warpRetries;
    private bool done;

    private readonly StringBuilder csv = new StringBuilder();
    private readonly List<Row> rows = new List<Row>();
    private RenderTexture smallRt;
    private Texture2D smallTex;
    private double lastLuma = -1d;
    private double lumaMedian = -1d;
    private int savedShots;

    private struct Row
    {
        public double T;
        public double Realtime;
        public double MoonEl;
        public double SunEl;
        public double Ratio;
        public double Vis;
        public double Scene;
        public double EyeEv;
        public double SunEv;
        public double Gain;
        public double Level;
        public double MoonColor;   // |_MoonLightColor|
        public double TerrainSun;
        public double MoonIntensity;
        public double SunIntensity;
        public double ShadowActive;
        public double SkyAmbient;
        public double Luma;
        public int ShadowOwner;    // 0 none, 1 sun, 2 moon
    }

    private void Start()
    {
        smallRt = new RenderTexture(64, 36, 0, RenderTextureFormat.ARGB32);
        smallTex = new Texture2D(64, 36, TextureFormat.RGBA32, false);
        runner = FindAnyObjectByType<SimulationRunner>();
        moon = FindAnyObjectByType<MoonlightSystem>();
        sky = FindAnyObjectByType<SkyEnvironment>();
        star = FindAnyObjectByType<StarRenderer>();
        cam = Camera.main;
        if (moon != null)
        {
            sunLight = moon.SunLight;
            moonLight = moon.MoonLight;
        }

        Debug.Log("[MoonFlashProbe] runner=" + (runner != null) + " moon=" + (moon != null)
            + " sky=" + (sky != null) + " star=" + (star != null)
            + " sunLight=" + (sunLight != null) + " moonLight=" + (moonLight != null));

        if (runner != null && runner.Warp != null)
        {
            Debug.Log("[MoonFlashProbe] body=" + (runner.CameraBody != null ? runner.CameraBody.Name : "null")
                + " terraDay=" + (runner.SystemState != null && runner.CameraBody != null
                    ? runner.CameraBody.RotationPeriodSeconds.ToString("F1") : "?")
                + " startTime=" + runner.TimeSeconds.ToString("F1")
                + " warpMode=" + runner.Warp.Mode + " factor=" + runner.Warp.Factor);
        }

        startRealtime = Time.realtimeSinceStartupAsDouble;
        startSimTime = runner != null ? runner.TimeSeconds : 0d;
        csv.AppendLine("t_real,t_sim,moonEl,sunEl,ratio,vis,scene,eyeEv,sunEv,gain,level,moonColor,terrainSun,moonInt,sunInt,shadowActive,skyAmbient,luma,shadowOwner");
    }

    private void Update()
    {
        if (done || runner == null)
        {
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        if (WarpFactor > 1d && runner.Warp != null && runner.Warp.Mode != WarpMode.Full)
        {
            // Warp may be gated while the vessel is not moving; retry a few times.
            if (warpRetries < 5 && (now - startRealtime) > 1d)
            {
                warpRetries++;
                runner.Warp.SetWarpFactor(WarpFactor);
            }
        }

        frame++;

        // Screen brightness: capture at ~2 Hz (a full readback is expensive).
        double luma = lastLuma;
        if (cam != null && now - lastCapture > 0.5d)
        {
            lastCapture = now;
            luma = CaptureLuma();
            if (luma >= 0d)
            {
                lastLuma = luma;
                if (lumaMedian < 0d)
                {
                    lumaMedian = luma;
                }
                else
                {
                    lumaMedian += (luma - lumaMedian) * 0.1d;
                }

                if (luma > lumaMedian * 1.6d && luma > 0.08d && savedShots < 12)
                {
                    SaveScreenshot("flash_" + savedShots + "_" + (runner.TimeSeconds / 3600d).ToString("F2") + "h");
                    savedShots++;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "[MoonFlashProbe] FLASH luma={0:F4} median={1:F4} t={2:F1}s moonEl={3:F2} eyeEv={4:F2} scene={5:E3} moonColor={6:E3}",
                        luma, lumaMedian, runner.TimeSeconds,
                        moon != null ? moon.MoonElevationDeg : 0d,
                        sky != null ? sky.EyeEv : 0d,
                        moon != null ? moon.SceneIntensity : 0d,
                        MoonColorMagnitude()));
                }
            }
        }

        Row r = new Row
        {
            T = runner.TimeSeconds,
            Realtime = now - startRealtime,
            MoonEl = moon != null ? moon.MoonElevationDeg : 0d,
            SunEl = moon != null ? moon.SunElevationDeg : (sky != null ? sky.SunElevationDeg : 0d),
            Ratio = moon != null ? moon.IrradianceRatioToSun : 0d,
            Vis = moon != null ? moon.MoonVisibility : 0d,
            Scene = moon != null ? moon.SceneIntensity : 0d,
            EyeEv = sky != null ? sky.EyeEv : 0d,
            SunEv = sky != null ? sky.SunEv : 0d,
            Gain = sky != null ? sky.MoonlightGain : 0d,
            Level = sky != null ? sky.MoonlightLevel : 0d,
            MoonColor = MoonColorMagnitude(),
            TerrainSun = Shader.GetGlobalFloat("_TerrainSun"),
            MoonIntensity = moonLight != null ? moonLight.intensity : 0f,
            SunIntensity = sunLight != null ? sunLight.intensity : 0f,
            ShadowActive = Shader.GetGlobalFloat("_MoonShadowActive"),
            SkyAmbient = Shader.GetGlobalFloat("_SkyAmbient"),
            Luma = luma,
            ShadowOwner = (moonLight != null && moonLight.shadows != LightShadows.None) ? 2
                : (sunLight != null && sunLight.shadows != LightShadows.None) ? 1 : 0,
        };
        rows.Add(r);
        csv.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "{0:F2},{1:F1},{2:F2},{3:F2},{4:E4},{5:F4},{6:E4},{7:F2},{8:F2},{9:F1},{10:E4},{11:E4},{12:F4},{13:E4},{14:E4},{15:F0},{16:F4},{17:F4},{18}",
            r.Realtime, r.T, r.MoonEl, r.SunEl, r.Ratio, r.Vis, r.Scene, r.EyeEv, r.SunEv, r.Gain, r.Level,
            r.MoonColor, r.TerrainSun, r.MoonIntensity, r.SunIntensity, r.ShadowActive, r.SkyAmbient, r.Luma, r.ShadowOwner));

        if (now - startRealtime > DurationSeconds)
        {
            Finish();
        }
    }

    private double MoonColorMagnitude()
    {
        Vector4 v = Shader.GetGlobalVector("_MoonLightColor");
        return Math.Sqrt((v.x * v.x) + (v.y * v.y) + (v.z * v.z));
    }

    private double CaptureLuma()
    {
        try
        {
            // CaptureScreenshotAsTexture allocates its own texture; read, then destroy.
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            if (shot == null)
            {
                return -1d;
            }

            Graphics.Blit(shot, smallRt);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = smallRt;
            smallTex.ReadPixels(new Rect(0, 0, smallRectWidth, smallRectHeight), 0, 0);
            smallTex.Apply(false, false);
            RenderTexture.active = previous;

            Color32[] px = smallTex.GetPixels32();
            double sum = 0d;
            for (int i = 0; i < px.Length; i++)
            {
                sum += (0.2126d * px[i].r) + (0.7152d * px[i].g) + (0.0722d * px[i].b);
            }

            double result = sum / (px.Length * 255d);
            Destroy(shot);
            return result;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MoonFlashProbe] capture failed: " + e.Message);
            return -1d;
        }
    }

    private const int smallRectWidth = 64;
    private const int smallRectHeight = 36;

    private void SaveScreenshot(string name)
    {
        try
        {
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            if (shot == null) return;
            File.WriteAllBytes(Path.Combine(MoonFlashProbe.OutDir, name + ".png"), shot.EncodeToPNG());
            Destroy(shot);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MoonFlashProbe] screenshot failed: " + e.Message);
        }
    }

    private void Finish()
    {
        done = true;
        File.WriteAllText(Path.Combine(MoonFlashProbe.OutDir, "moonflash.csv"), csv.ToString());

        // Summary: bucket by moon elevation (5 deg) and report the brightest
        // screen luma and the largest moonColor in each bucket.
        var sb = new StringBuilder();
        sb.AppendLine("[MoonFlashProbe] summary by moon elevation bucket:");
        for (int b = -18; b <= 18; b++)
        {
            double lo = b * 5d;
            double hi = lo + 5d;
            double maxLuma = -1d, maxColor = 0d, maxScene = 0d, maxEye = 0d, minEye = 999d;
            int count = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                if (r.MoonEl < lo || r.MoonEl >= hi) continue;
                count++;
                if (r.Luma > maxLuma) maxLuma = r.Luma;
                if (r.MoonColor > maxColor) maxColor = r.MoonColor;
                if (r.Scene > maxScene) maxScene = r.Scene;
                if (r.EyeEv > maxEye) maxEye = r.EyeEv;
                if (r.EyeEv < minEye) minEye = r.EyeEv;
            }
            if (count == 0) continue;
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  el [{0,4:F0},{1,4:F0}) n={2,4} lumaMax={3:F4} moonColorMax={4:E3} sceneMax={5:E3} eyeEv=[{6:F1}..{7:F1}]",
                lo, hi, count, maxLuma, maxColor, maxScene, minEye, maxEye));
        }

        Debug.Log(sb.ToString());
        Debug.Log("[MoonFlashProbe] DONE rows=" + rows.Count + " file=" + Path.GetFullPath(Path.Combine(MoonFlashProbe.OutDir, "moonflash.csv")));
        enabled = false;
    }
}
