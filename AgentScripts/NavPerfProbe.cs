using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using Galilego.Core;
using Galilego.Tablet;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.AgentScripts
{
    /// <summary>Times the CPU work behind the nav tablet map: model rebuild, full draw, globe raster, texture upload.</summary>
    public static class NavPerfProbe
    {
        private static double Ms(Stopwatch sw) => sw.Elapsed.TotalMilliseconds;

        public static string Measure()
        {
            var sb = new StringBuilder();
            var runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
            if (runner == null || runner.SystemState == null) { return "no runner/system"; }

            var all = runner.SystemState.AllBodies;
            sb.AppendLine("bodies=" + all.Count + " ship=" + (runner.Ship != null) + " buildMode=" + runner.BuildMode + " regime=" + runner.Regime);
            sb.AppendLine("cpu=" + Environment.ProcessorCount + " cores");

            OrbitingBody dominant = runner.DominantBody;
            int domIdx = -1;
            for (int i = 0; i < all.Count; i++)
            {
                if (ReferenceEquals(all[i], dominant)) { domIdx = i; break; }
            }
            if (domIdx < 0) { domIdx = 0; dominant = all[0]; }
            sb.AppendLine("dominant=" + domIdx + " (" + (dominant != null ? dominant.Name : "?") + ")");

            // Wait for the detailed planet texture.
            Type cacheType = typeof(NavMapRenderer).Assembly.GetType("Galilego.Tablet.NavBodyTextureCache");
            PropertyInfo versionProp = cacheType.GetProperty("Version", BindingFlags.Public | BindingFlags.Static);
            MethodInfo advance = cacheType.GetMethod("Advance", BindingFlags.Public | BindingFlags.Static);
            MethodInfo getTex = cacheType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
            var waitSw = Stopwatch.StartNew();
            int texWidth = 0;
            while (waitSw.Elapsed.TotalSeconds < 25)
            {
                advance.Invoke(null, new object[] { 1024 });
                object tex = getTex.Invoke(null, new object[] { dominant });
                if (tex != null)
                {
                    FieldInfo wf = tex.GetType().GetField("Width");
                    texWidth = (int)wf.GetValue(tex);
                    if (texWidth >= 2048) { break; }
                }
                Thread.Sleep(25);
            }
            sb.AppendLine("texture width=" + texWidth + " version=" + versionProp.GetValue(null) + " after " + waitSw.Elapsed.TotalMilliseconds.ToString("F0") + " ms");

            var state = new NavState();
            var names = new string[all.Count];
            var orbit = new bool[all.Count];
            for (int i = 0; i < all.Count; i++)
            {
                names[i] = all[i].Name ?? "?";
                orbit[i] = all[i].Parent != null;
            }
            state.SetBodies(names, orbit);
            state.SetFrame(domIdx);
            state.SetCenter(domIdx);

            double time = runner.TimeSeconds;
            var history = new List<NavShipSample>();
            bool allowForecast = !Galilego.Simulation.ContactZone.ContactZoneHost.Active && !runner.BuildMode
                && runner.Regime == Galilego.Events.VesselRegime.Flying && runner.Ship != null;
            bool parked = runner.Ship != null
                && (Galilego.Simulation.ContactZone.ContactZoneHost.Active || runner.BuildMode || runner.Regime == Galilego.Events.VesselRegime.Landed);

            var modelA = new NavMapModel();
            var modelB = new NavMapModel();
            var sw = Stopwatch.StartNew();
            for (int k = 0; k < 4; k++)
            {
                sw.Restart();
                modelA.Rebuild(runner.SystemState, runner.Ship, time, domIdx, domIdx, state.OrbitVisible,
                    state.ForecastS, state.HistoryS, history, allowForecast, parked, state.Plan, 330d);
                sb.AppendLine("Rebuild #" + k + ": " + Ms(sw).ToString("F2") + " ms (lines=" + modelA.Lines.Count + ", bodies=" + modelA.Bodies.Count + ", forecast=" + modelA.ForecastValid + ")");
                time += 0.016;
            }

            var info = new NavMapInfo { Connected = true, Status = modelA.Note };
            sb.AppendLine("ViewMode=" + modelA.ViewMode + " HasSurfaceFrame=" + modelA.HasSurfaceFrame);
            int[] sizes = { 1262, 632, 1790, 900, 2048, 1080 };
            for (int s = 0; s < sizes.Length; s += 2)
            {
                int w = sizes[s], h = sizes[s + 1];
                MeasureSize(sb, modelA, state, info, w, h);
            }

            sb.AppendLine("=== forced Orbits view ===");
            modelA.ViewMode = NavViewMode.Orbits;
            for (int s = 0; s < sizes.Length; s += 2)
            {
                int w = sizes[s], h = sizes[s + 1];
                MeasureSize(sb, modelA, state, info, w, h);
            }

            return sb.ToString();
        }

        public static string Micro2()
        {
            var sb = new StringBuilder();
            var runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
            if (runner == null || runner.SystemState == null) { return "no runner/system"; }
            var all = runner.SystemState.AllBodies;
            OrbitingBody dominant = runner.DominantBody;
            int domIdx = -1;
            for (int i = 0; i < all.Count; i++) { if (ReferenceEquals(all[i], dominant)) { domIdx = i; break; } }
            if (domIdx < 0) { domIdx = 0; dominant = all[0]; }

            Type cacheType = typeof(NavMapRenderer).Assembly.GetType("Galilego.Tablet.NavBodyTextureCache");
            MethodInfo advance = cacheType.GetMethod("Advance", BindingFlags.Public | BindingFlags.Static);
            MethodInfo getTex = cacheType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
            var waitSw = Stopwatch.StartNew();
            int texWidth = 0;
            while (waitSw.Elapsed.TotalSeconds < 25)
            {
                advance.Invoke(null, new object[] { 1024 });
                object tex = getTex.Invoke(null, new object[] { dominant });
                if (tex != null)
                {
                    texWidth = (int)tex.GetType().GetField("Width").GetValue(tex);
                    if (texWidth >= 2048) { break; }
                }
                Thread.Sleep(25);
            }
            sb.AppendLine("texWidth=" + texWidth);

            var state = new NavState();
            var names = new string[all.Count];
            var orbit = new bool[all.Count];
            for (int i = 0; i < all.Count; i++) { names[i] = all[i].Name ?? "?"; orbit[i] = all[i].Parent != null; }
            state.SetBodies(names, orbit);
            state.SetFrame(domIdx);
            state.SetCenter(domIdx);
            var model = new NavMapModel();
            model.Rebuild(runner.SystemState, runner.Ship, runner.TimeSeconds, domIdx, domIdx, state.OrbitVisible,
                state.ForecastS, state.HistoryS, new List<NavShipSample>(), false, true, state.Plan, 330d);
            model.ViewMode = NavViewMode.Orbits;
            sb.AppendLine("lines=" + model.Lines.Count + " bodies=" + model.Bodies.Count + " hasShip=" + model.HasShip);
            for (int i = 0; i < model.Lines.Count; i++)
            {
                NavLine ln = model.Lines[i];
                double maxd = 0, mind = double.MaxValue;
                for (int k = 0; k < ln.Points.Count; k++)
                {
                    double m = (ln.Points[k] - model.CenterPosition).Magnitude;
                    if (m > maxd) maxd = m;
                    if (m < mind) mind = m;
                }
                sb.AppendLine("  line " + i + ": " + ln.Kind + " pts=" + ln.Points.Count + " rmin=" + mind.ToString("E2") + " rmax=" + maxd.ToString("E2"));
            }

            var info = new NavMapInfo { Connected = true, Status = model.Note };
            int[] sizes = { 1262, 632, 1790, 900, 2048, 1080 };
            for (int si = 0; si < sizes.Length; si += 2)
            {
                int w = sizes[si], h = sizes[si + 1];
                for (int pass = 0; pass < 2; pass++)
                {
                    var m = new NavMapModel();
                    m.Rebuild(runner.SystemState, runner.Ship, runner.TimeSeconds, domIdx, domIdx, state.OrbitVisible,
                        state.ForecastS, state.HistoryS, new List<NavShipSample>(), false, true, state.Plan, 330d);
                    m.ViewMode = NavViewMode.Orbits;
                    var r = new NavMapRenderer(w, h, false);
                    if (pass == 1) { r.Zoom = 0.012f; }
                    sb.AppendLine("--- " + w + "x" + h + (pass == 1 ? " zoomed out (visible trails)" : " planet view") + " ---");
                    r.Draw(m, state, info);
                    r.Draw(m, state, info);

                    var sw = Stopwatch.StartNew();
                    for (int k = 0; k < 4; k++) { r.Draw(m, state, info); }
                    sb.AppendLine("steady: " + (sw.Elapsed.TotalMilliseconds / 4.0).ToString("F1") + " ms (total " + r.LastDrawMs.ToString("F1") + ", raster " + r.LastRasterMs.ToString("F1") + ")");

                    double rotMs = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        r.AzimuthRad += 0.02f;
                        r.TargetAzimuthRad = r.AzimuthRad;
                        r.Interactive = true;
                        sw.Restart();
                        r.Draw(m, state, info);
                        rotMs += sw.Elapsed.TotalMilliseconds;
                    }
                    sb.AppendLine("rotated: " + (rotMs / 4.0).ToString("F1") + " ms (total " + r.LastDrawMs.ToString("F1") + ", raster " + r.LastRasterMs.ToString("F1") + ")");
                    r.Dispose();
                }
            }

            return sb.ToString();
        }

        public static string Capture()
        {
            var runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
            if (runner == null || runner.SystemState == null) { return "no runner/system"; }
            var all = runner.SystemState.AllBodies;
            OrbitingBody dominant = runner.DominantBody;
            int domIdx = -1;
            for (int i = 0; i < all.Count; i++) { if (ReferenceEquals(all[i], dominant)) { domIdx = i; break; } }
            if (domIdx < 0) { domIdx = 0; dominant = all[0]; }

            Type cacheType = typeof(NavMapRenderer).Assembly.GetType("Galilego.Tablet.NavBodyTextureCache");
            MethodInfo advance = cacheType.GetMethod("Advance", BindingFlags.Public | BindingFlags.Static);
            MethodInfo getTex = cacheType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
            var waitSw = Stopwatch.StartNew();
            while (waitSw.Elapsed.TotalSeconds < 25)
            {
                advance.Invoke(null, new object[] { 1024 });
                object tex = getTex.Invoke(null, new object[] { dominant });
                if (tex != null && (int)tex.GetType().GetField("Width").GetValue(tex) >= 2048) { break; }
                Thread.Sleep(25);
            }

            var state = new NavState();
            var names = new string[all.Count];
            var orbit = new bool[all.Count];
            for (int i = 0; i < all.Count; i++) { names[i] = all[i].Name ?? "?"; orbit[i] = all[i].Parent != null; }
            state.SetBodies(names, orbit);
            state.SetFrame(domIdx);
            state.SetCenter(domIdx);
            var model = new NavMapModel();
            model.Rebuild(runner.SystemState, runner.Ship, runner.TimeSeconds, domIdx, domIdx, state.OrbitVisible,
                state.ForecastS, state.HistoryS, new List<NavShipSample>(), false, true, state.Plan, 330d);
            var info = new NavMapInfo { Connected = true, Status = model.Note };

            System.IO.Directory.CreateDirectory("AgentScripts/out");
            var r1 = new NavMapRenderer(1262, 632, false);
            r1.Draw(model, state, info);
            System.IO.File.WriteAllBytes("AgentScripts/out/nav-perf-planet.png", UnityEngine.ImageConversion.EncodeToPNG(r1.Texture));
            r1.Dispose();

            var r2 = new NavMapRenderer(1262, 632, false);
            r2.Zoom = 0.012f;
            r2.Draw(model, state, info);
            System.IO.File.WriteAllBytes("AgentScripts/out/nav-perf-zoomed.png", UnityEngine.ImageConversion.EncodeToPNG(r2.Texture));
            r2.Dispose();

            return "saved AgentScripts/out/nav-perf-planet.png and nav-perf-zoomed.png";
        }

        public static string Micro()
        {
            var sb = new StringBuilder();
            var runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
            if (runner == null || runner.SystemState == null) { return "no runner/system"; }
            var all = runner.SystemState.AllBodies;
            OrbitingBody dominant = runner.DominantBody;
            int domIdx = -1;
            for (int i = 0; i < all.Count; i++) { if (ReferenceEquals(all[i], dominant)) { domIdx = i; break; } }
            if (domIdx < 0) { domIdx = 0; dominant = all[0]; }

            Type cacheType = typeof(NavMapRenderer).Assembly.GetType("Galilego.Tablet.NavBodyTextureCache");
            MethodInfo advance = cacheType.GetMethod("Advance", BindingFlags.Public | BindingFlags.Static);
            MethodInfo getTex = cacheType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
            var waitSw = Stopwatch.StartNew();
            int texWidth = 0;
            while (waitSw.Elapsed.TotalSeconds < 25)
            {
                advance.Invoke(null, new object[] { 1024 });
                object tex = getTex.Invoke(null, new object[] { dominant });
                if (tex != null)
                {
                    texWidth = (int)tex.GetType().GetField("Width").GetValue(tex);
                    if (texWidth >= 2048) { break; }
                }
                Thread.Sleep(25);
            }
            sb.AppendLine("texWidth=" + texWidth);

            var state = new NavState();
            var names = new string[all.Count];
            var orbit = new bool[all.Count];
            for (int i = 0; i < all.Count; i++) { names[i] = all[i].Name ?? "?"; orbit[i] = all[i].Parent != null; }
            state.SetBodies(names, orbit);
            state.SetFrame(domIdx);
            state.SetCenter(domIdx);
            var model = new NavMapModel();
            model.Rebuild(runner.SystemState, runner.Ship, runner.TimeSeconds, domIdx, domIdx, state.OrbitVisible,
                state.ForecastS, state.HistoryS, new List<NavShipSample>(), false, true, state.Plan, 330d);
            model.ViewMode = NavViewMode.Orbits;

            int w = 1790, h = 900;
            var r = new NavMapRenderer(w, h, false);
            var info = new NavMapInfo { Connected = true, Status = model.Note };
            r.Draw(model, state, info);   // warm: raster cache, texture

            float radius = Mathf.Min(w, h) * 0.44f * (float)r.Zoom;
            Vector2 center = new Vector2(w * 0.5f, h * 0.5f);
            RectInt rect = new RectInt(8, 8, w - 16, h - 16);

            // Reproduce DrawMap camera basis.
            Vector3d normal = model.OrbitNormal.Normalized;
            Vector3d right0 = model.OrbitRight.Normalized;
            right0 = (right0 - (normal * Vector3d.Dot(right0, normal))).Normalized;
            Vector3d up0 = Vector3d.Cross(normal, right0).Normalized;
            float elevation = Mathf.Clamp(r.ElevationRad, -1.45f, 1.45f);
            float yaw = r.AzimuthRad;
            Vector3d horizontal = (right0 * Mathf.Cos(yaw)) + (up0 * Mathf.Sin(yaw));
            Vector3d camDir = (horizontal * Mathf.Cos(elevation)) + (normal * Mathf.Sin(elevation));
            Vector3d screenUp = (normal - (camDir * Vector3d.Dot(normal, camDir))).Normalized;
            Vector3d screenRight = Vector3d.Cross(screenUp, camDir).Normalized;

            FieldInfo canvasField = typeof(NavMapRenderer).GetField("canvas", BindingFlags.NonPublic | BindingFlags.Instance);
            var canvas = (PixelCanvas)canvasField.GetValue(r);
            var sw = Stopwatch.StartNew();
            for (int k = 0; k < 5; k++) { canvas.Clear(NavTheme.Bg); }
            sb.AppendLine("canvas.Clear: " + (sw.Elapsed.TotalMilliseconds / 5.0).ToString("F2") + " ms");

            sw.Restart();
            for (int k = 0; k < 5; k++) { canvas.Fill(0, 0, w, h, NavTheme.Bg); }
            sb.AppendLine("canvas.Fill full: " + (sw.Elapsed.TotalMilliseconds / 5.0).ToString("F2") + " ms");

            MethodInfo starfield = typeof(NavMapRenderer).GetMethod("DrawStarfield", BindingFlags.NonPublic | BindingFlags.Instance);
            sw.Restart();
            for (int k = 0; k < 5; k++)
            {
                canvas.Clear(NavTheme.Bg);
                starfield.Invoke(r, new object[] { rect, right0, up0, normal, screenRight, screenUp, camDir });
            }
            sb.AppendLine("DrawStarfield: " + (sw.Elapsed.TotalMilliseconds / 5.0).ToString("F2") + " ms");

            MethodInfo vignette = typeof(NavMapRenderer).GetMethod("DrawVignette", BindingFlags.NonPublic | BindingFlags.Instance);
            sw.Restart();
            for (int k = 0; k < 5; k++) { vignette.Invoke(r, new object[] { rect }); }
            sb.AppendLine("DrawVignette: " + (sw.Elapsed.TotalMilliseconds / 5.0).ToString("F2") + " ms");

            MethodInfo atmosphere = typeof(NavMapRenderer).GetMethod("DrawAtmosphere", BindingFlags.NonPublic | BindingFlags.Instance);
            sw.Restart();
            for (int k = 0; k < 5; k++)
            {
                atmosphere.Invoke(r, new object[] { center, radius, screenRight, screenUp, model.SunDirection, rect });
            }
            sb.AppendLine("DrawAtmosphere: " + (sw.Elapsed.TotalMilliseconds / 5.0).ToString("F2") + " ms");

            // Blit / raster
            object texObj = getTex.Invoke(null, new object[] { dominant });
            MethodInfo blit = typeof(NavMapRenderer).GetMethod("TryBlitPlanetDisk", BindingFlags.NonPublic | BindingFlags.Instance);
            QuaternionD orientation = dominant.GetVisualOrientation(model.TimeSeconds);
            sw.Restart();
            bool hit = false;
            for (int k = 0; k < 5; k++)
            {
                hit = (bool)blit.Invoke(r, new object[] { dominant, texObj, center, radius, screenRight, screenUp, camDir, model.SunDirection, orientation, rect });
            }
            sb.AppendLine("TryBlitPlanetDisk: " + (sw.Elapsed.TotalMilliseconds / 5.0).ToString("F2") + " ms hit=" + hit);

            MethodInfo raster = typeof(NavMapRenderer).GetMethod("RasterisePlanetDisk", BindingFlags.NonPublic | BindingFlags.Instance);
            sw.Restart();
            raster.Invoke(r, new object[] { dominant, texObj, center, radius, screenRight, screenUp, camDir, model.SunDirection, orientation, rect });
            sb.AppendLine("RasterisePlanetDisk (cold): " + sw.Elapsed.TotalMilliseconds.ToString("F2") + " ms LastRaster=" + r.LastRasterMs.ToString("F2"));

            r.Dispose();
            return sb.ToString();
        }

        public static string Phases()
        {
            var sb = new StringBuilder();
            var runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
            if (runner == null || runner.SystemState == null) { return "no runner/system"; }
            var all = runner.SystemState.AllBodies;
            OrbitingBody dominant = runner.DominantBody;
            int domIdx = -1;
            for (int i = 0; i < all.Count; i++) { if (ReferenceEquals(all[i], dominant)) { domIdx = i; break; } }
            if (domIdx < 0) { domIdx = 0; dominant = all[0]; }

            // Make sure the globe texture is ready (cached across calls in the same play session).
            Type cacheType = typeof(NavMapRenderer).Assembly.GetType("Galilego.Tablet.NavBodyTextureCache");
            MethodInfo advance = cacheType.GetMethod("Advance", BindingFlags.Public | BindingFlags.Static);
            MethodInfo getTex = cacheType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
            var waitSw = Stopwatch.StartNew();
            int texWidth = 0;
            while (waitSw.Elapsed.TotalSeconds < 25)
            {
                advance.Invoke(null, new object[] { 1024 });
                object tex = getTex.Invoke(null, new object[] { dominant });
                if (tex != null)
                {
                    texWidth = (int)tex.GetType().GetField("Width").GetValue(tex);
                    if (texWidth >= 2048) { break; }
                }
                Thread.Sleep(25);
            }
            sb.AppendLine("texWidth=" + texWidth + " after " + waitSw.Elapsed.TotalMilliseconds.ToString("F0") + " ms");

            var state = new NavState();
            var names = new string[all.Count];
            var orbit = new bool[all.Count];
            for (int i = 0; i < all.Count; i++)
            {
                names[i] = all[i].Name ?? "?";
                orbit[i] = all[i].Parent != null;
            }
            state.SetBodies(names, orbit);
            state.SetFrame(domIdx);
            state.SetCenter(domIdx);
            var model = new NavMapModel();
            model.Rebuild(runner.SystemState, runner.Ship, runner.TimeSeconds, domIdx, domIdx, state.OrbitVisible,
                state.ForecastS, state.HistoryS, new List<NavShipSample>(), false, true, state.Plan, 330d);
            model.ViewMode = NavViewMode.Orbits;
            sb.AppendLine("lines=" + model.Lines.Count + " bodies=" + model.Bodies.Count + " hasShip=" + model.HasShip + " fv=" + model.ForecastValid + " aps=" + model.HasApsides);
            for (int i = 0; i < model.Lines.Count; i++)
            {
                sb.AppendLine("  line " + i + ": " + model.Lines[i].Kind + " pts=" + model.Lines[i].Points.Count);
            }

            var info = new NavMapInfo { Connected = true, Status = model.Note };
            int w = 1790, h = 900;
            var r = new NavMapRenderer(w, h, false);

            // Warm up.
            r.Draw(model, state, info);
            r.Draw(model, state, info);

            Func<string, double> time = label =>
            {
                var sw = Stopwatch.StartNew();
                for (int k = 0; k < 3; k++) { r.Draw(model, state, info); }
                double ms = sw.Elapsed.TotalMilliseconds / 3.0;
                sb.AppendLine(label + ": " + ms.ToString("F1") + " ms (raster " + r.LastRasterMs.ToString("F1") + ")");
                return ms;
            };

            time("full steady (hit)");

            // Rotate once (miss).
            {
                r.AzimuthRad += 0.02f;
                r.TargetAzimuthRad = r.AzimuthRad;
                var sw = Stopwatch.StartNew();
                r.Draw(model, state, info);
                sb.AppendLine("full rotated (miss): " + sw.Elapsed.TotalMilliseconds.ToString("F1") + " ms (raster " + r.LastRasterMs.ToString("F1") + ")");
                // restore Cache by drawing again after moving back? just warm cache with current angles
            }

            // Disconnected (clear + upload only).
            {
                var sw = Stopwatch.StartNew();
                for (int k = 0; k < 3; k++) { r.Draw(null, state, info); }
                sb.AppendLine("disconnected (clear+upload): " + (sw.Elapsed.TotalMilliseconds / 3.0).ToString("F1") + " ms");
            }

            // Bodies only: no lines, no ship markers.
            var lines = new List<NavLine>(model.Lines);
            var impacts = new List<NavImpactMarker>(model.Impacts);
            bool hasShip = model.HasShip;
            bool hasAps = model.HasApsides;
            model.Lines.Clear();
            model.Impacts.Clear();
            model.HasShip = false;
            model.HasApsides = false;
            time("bodies only");

            // Lines only: no bodies.
            var bodies = new List<NavBodyMarker>(model.Bodies);
            model.Bodies.Clear();
            model.Lines.AddRange(lines);
            model.HasShip = hasShip;
            model.HasApsides = hasAps;
            time("lines+ship only (no bodies)");

            // Empty model (bodies empty, lines empty).
            model.Lines.Clear();
            model.HasShip = false;
            model.HasApsides = false;
            time("empty map (starfield+vignette+hud)");

            // Restore bodies and lines separately... skip.
            r.Dispose();
            return sb.ToString();
        }

        private static void MeasureSize(StringBuilder sb, NavMapModel model, NavState state, NavMapInfo info, int w, int h)
        {
            sb.AppendLine("--- " + w + "x" + h + " ---");
            var r = new NavMapRenderer(w, h, false);
            // First draw: cache cold.
            var sw = Stopwatch.StartNew();
            r.Draw(model, state, info);
            double cold = sw.Elapsed.TotalMilliseconds;
            float rasterCold = r.LastRasterMs;

            // Steady redraw with the same view (disk cache hit).
            sw.Restart();
            for (int k = 0; k < 3; k++) { r.Draw(model, state, info); }
            double steady = sw.Elapsed.TotalMilliseconds / 3.0;

            // Rotate: invalidate the disk cache each draw.
            double rotTotal = 0; float rotRaster = 0;
            const int N = 4;
            for (int k = 0; k < N; k++)
            {
                r.AzimuthRad += 0.02f;
                r.TargetAzimuthRad = r.AzimuthRad;
                sw.Restart();
                r.Draw(model, state, info);
                rotTotal += sw.Elapsed.TotalMilliseconds;
                rotRaster += r.LastRasterMs;
            }

            sb.AppendLine("cold draw: " + cold.ToString("F1") + " ms (raster " + rasterCold.ToString("F1") + " ms)");
            sb.AppendLine("steady draw (hit): " + steady.ToString("F1") + " ms");
            sb.AppendLine("rotated draw: " + (rotTotal / N).ToString("F1") + " ms (raster " + (rotRaster / N).ToString("F1") + " ms)");

            // Raw texture upload cost.
            var tex = r.Texture;
            var pixels = new Color32[w * h];
            sw.Restart();
            for (int k = 0; k < 3; k++) { tex.SetPixels32(pixels); tex.Apply(false); }
            sb.AppendLine("upload only: " + (sw.Elapsed.TotalMilliseconds / 3.0).ToString("F1") + " ms");
            r.Dispose();
        }
    }
}
