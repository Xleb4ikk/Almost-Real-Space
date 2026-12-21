using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Diagnostics;
using Galilego.Core;
using Galilego.Stand;
using Galilego.Universe;

internal static class StandProbe
{
    private static double F(string s, int digits = 3)
    {
        if (double.IsNaN(s == null ? 0 : 0)) { }
        return 0;
    }

    private static string Num(double v, string fmt = "F3")
    {
        return v.ToString(fmt, CultureInfo.InvariantCulture);
    }

    private static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : Path.Combine("Assets", "StreamingAssets", "GravityStand", "solar100_1970.json");
        if (!File.Exists(path))
        {
            path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Assets", "StreamingAssets", "GravityStand", "solar100_1970.json"));
        }

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("Dataset: " + path);
        var options = new JsonSerializerOptions { IncludeFields = true, PropertyNameCaseInsensitive = true };
        SolarSystemDataset data = JsonSerializer.Deserialize<SolarSystemDataset>(File.ReadAllText(path), options);
        Console.WriteLine("Bodies: " + data.Count + ", epoch " + data.epochUtc + " TDB JD " + Num(data.epochTdbJd, "F10"));
        GravityStandClock clock = data.CreateClock();
        Console.WriteLine("Clock self-check: UTC->TDB JD " + Num(GravityStandTime.UtcJdToTdbJd(GravityStandTime.Jd(1970, 1, 1)), "F10")
            + " | epoch " + Num(data.epochTdbJd, "F10"));
        Console.WriteLine("UtcJd 1990-01-01 TDB offset s = " + Num((GravityStandTime.UtcJdToTdbJd(GravityStandTime.Jd(1990, 1, 1)) - GravityStandTime.Jd(1990, 1, 1)) * 86400d, "F4"));

        int serviceBakeIndex = Array.IndexOf(args, "--service-bake");
        if (serviceBakeIndex >= 0 && serviceBakeIndex + 1 < args.Length)
        {
            string serviceOut = args[serviceBakeIndex + 1];
            string endLabel = "1990-01-01T00:00:00Z";
            int ei = Array.IndexOf(args, "--service-end");
            if (ei >= 0 && ei + 1 < args.Length) endLabel = args[ei + 1];
            if (!GravityStandTime.TryParseUtc(endLabel, out double endUtcJd))
            {
                throw new InvalidOperationException("Bad --service-end UTC: " + endLabel);
            }
            GravityStandClock bakeClock = data.CreateClock();
            double endSeconds = bakeClock.UtcJdToSeconds(endUtcJd);
            var settings = new GravityStandBakeSettings();
            bool legacy = Array.IndexOf(args, "--service-legacy") >= 0;
            if (legacy)
            {
                settings.solar1Pn = true;
                settings.useEih1Pn = false;
                settings.useUniformSteps = true;
                settings.useBodyOblateness = false;
                settings.useDe441Perturbers = false;
            }
            string pertPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", "perturbers_1970.bin");
            int pfi = Array.IndexOf(args, "--perturber-file");
            if (pfi >= 0 && pfi + 1 < args.Length) pertPath = args[pfi + 1];
            GravityStandBakeInfo info = GravityStandEphemerisService.Bake(
                data, endSeconds, serviceOut, settings,
                (p, msg) => { if (p >= 0.0) Console.WriteLine("  progress " + Num(p * 100, "F1") + "% " + msg); },
                null,
                File.Exists(pertPath) ? pertPath : null);
            Console.WriteLine("Service bake done: " + info.settingsDescription);
            Console.WriteLine("  bodies=" + info.bodyCount + " segments=" + info.segmentCount + " bytes=" + info.bytes
                + " bakeSeconds=" + Num(info.bakeSeconds, "F2") + " dir=" + info.directory);
            Console.WriteLine("  peak working set=" + (Process.GetCurrentProcess().PeakWorkingSet64 / 1048576d).ToString("F1", CultureInfo.InvariantCulture) + " MB");
            return 0;
        }

        SolarSystem100Build build = SolarSystem100Builder.Build(data);
        Console.WriteLine("Rail round-trip max: dr=" + Num(build.MaxRailRoundTripErrorMeters, "E3") + " m, dv=" + Num(build.MaxRailRoundTripErrorMps, "E3") + " m/s; warnings=" + build.RailWarnings.Length);
        foreach (string w in build.RailWarnings)
        {
            Console.WriteLine("  WARN " + w);
        }

        StarSystem sys = build.BuildSystem();
        Console.WriteLine("StarSystem built: " + sys.AllBodies.Count + " bodies");
        int oblateCount = 0;
        foreach (OrbitingBody b in sys.AllBodies)
        {
            if (b.HasZonalHarmonics) oblateCount++;
        }
        Console.WriteLine("Oblate bodies in system: " + oblateCount);

        bool useOblateness = Array.IndexOf(args, "--j2") >= 0;
        bool usePerturbers = Array.IndexOf(args, "--perturbers") >= 0;
        if (usePerturbers)
        {
            string pertPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", "perturbers_1970.bin");
            if (!File.Exists(pertPath))
            {
                pertPath = GravityStandEphemerisService.ResolvePerturberPath();
            }
            De441PerturberSet ps = De441PerturberSet.Load(pertPath);
            sys.AttachDe441Perturbers(ps);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "DE441 perturbers: {0} bodies, total GM = {1:E6} m^3/s^2, file = {2}", ps.Count, ps.TotalGmM3S2, pertPath));
        }

        if (Array.IndexOf(args, "--no-bake") >= 0)
        {
            return 0;
        }

        double spanYears = 0.1d;
        int pi = Array.IndexOf(args, "--span-years");
        if (pi >= 0 && pi + 1 < args.Length)
        {
            spanYears = double.Parse(args[pi + 1], CultureInfo.InvariantCulture);
        }

        double phase = 0.02d;
        int ppi = Array.IndexOf(args, "--phase");
        if (ppi >= 0 && ppi + 1 < args.Length)
        {
            phase = double.Parse(args[ppi + 1], CultureInfo.InvariantCulture);
        }

        double maxStep = 900d;
        int msi = Array.IndexOf(args, "--max-step");
        if (msi >= 0 && msi + 1 < args.Length)
        {
            maxStep = double.Parse(args[msi + 1], CultureInfo.InvariantCulture);
        }

        int degree = 12;
        int di = Array.IndexOf(args, "--degree");
        if (di >= 0 && di + 1 < args.Length)
        {
            degree = int.Parse(args[di + 1], CultureInfo.InvariantCulture);
        }

        bool compressed = Array.IndexOf(args, "--plain") < 0;
        string outDir = Path.Combine(Path.GetTempPath(), "gravity-stand-probe");
        int odi = Array.IndexOf(args, "--out");
        if (odi >= 0 && odi + 1 < args.Length)
        {
            outDir = args[odi + 1];
        }

        Directory.CreateDirectory(outDir);

        // Eccentricity-aware segment rule (Chebyshev degree != 12 changes the constants only a little).
        Func<double, double> fracFor = e =>
        {
            if (e < 0.03) return 0.5;
            if (e < 0.06) return 0.3;
            if (e < 0.12) return 0.25;
            if (e < 0.25) return 0.2;
            if (e < 0.40) return 0.1;
            if (e < 0.55) return 0.06;
            if (e < 0.70) return 0.03;
            if (e < 0.80) return 0.02;
            if (e < 0.90) return 0.007;
            return 0.0015;
        };

        // subtree min period
        var minPeriodByBody = new Dictionary<string, double>();
        var hasChildByBody = new Dictionary<string, bool>();
        for (int i = 0; i < data.Count; i++)
        {
            double min = double.PositiveInfinity;
            bool child = false;
            for (int j = 0; j < data.Count; j++)
            {
                int k = j;
                while (k >= 0)
                {
                    if (k == i)
                    {
                        if (j != i) { child = true; }
                        double p = build.OrbitalPeriodSeconds[j];
                        if (p > 0 && p < min) { min = p; }
                        break;
                    }
                    k = data.bodies[k].parentIndex;
                }
            }
            minPeriodByBody[data.bodies[i].name] = min;
            hasChildByBody[data.bodies[i].name] = child;
        }

        Func<OrbitingBody, double> segFor = body =>
        {
            if (!minPeriodByBody.TryGetValue(body.Name, out double min) || double.IsInfinity(min))
            {
                return 32d * 86400d;
            }
            double seg = 64d * 86400d;
            for (int qi = 0; qi < data.Count; qi++)
            {
                if (data.bodies[qi].name == body.Name)
                {
                    double own = fracFor(build.Eccentricity[qi]) * build.OrbitalPeriodSeconds[qi];
                    if (own < seg) { seg = own; }
                    break;
                }
            }
            if (hasChildByBody[body.Name])
            {
                double wobble = min * 0.85d;
                if (wobble < seg) { seg = wobble; }
            }
            if (seg > 64d * 86400d) { seg = 64d * 86400d; }
            if (seg < 0.05d * 86400d) { seg = 0.05d * 86400d; }
            return seg;
        };

        var config = new BakeConfig
        {
            Degree = degree,
            PhasePerStep = phase,
            MaxStepSeconds = maxStep,
            QuantBudgetMeters = 1d,
            Integrator = BakeIntegrator.Dop853Fixed,
            Solar1Pn = Array.IndexOf(args, "--pn") >= 0,
            UseEih1Pn = Array.IndexOf(args, "--eih") >= 0,
            UseUniformSteps = Array.IndexOf(args, "--uniform") >= 0,
            UseBodyOblateness = useOblateness,
            UseDe441Perturbers = usePerturbers
        };
        config.Validate();

        int uei = Array.IndexOf(args, "--use-existing");
        if (uei >= 0 && uei + 1 < args.Length)
        {
            outDir = args[uei + 1];
            Console.WriteLine("Using existing ephemeris: " + outDir);
        }
        else
        {
            var watch = Stopwatch.StartNew();
            double lastProgress = -1;
            var files = EphemerisBaker.BakeToFiles(sys, outDir, spanYears, config, segFor,
                p => { if (p >= lastProgress + 0.1) { lastProgress = p; Console.WriteLine("  progress " + Num(p * 100, "F0") + "% @ " + Num(watch.Elapsed.TotalSeconds, "F1") + " s"); } },
                null, compressed);
            watch.Stop();
            long bytes = 0;
            int segTotal = 0;
            foreach (var kv in files)
            {
                bytes += File.Exists(kv.Value.FilePath) ? new FileInfo(kv.Value.FilePath).Length : 0;
                segTotal += kv.Value.SegmentCount;
            }
            Console.WriteLine("Bake: " + Num(watch.Elapsed.TotalSeconds, "F2") + " s, bodies=" + files.Count + ", segments=" + segTotal
                + ", bytes=" + Num(bytes / 1048576d, "F2") + " MB, spanYears=" + Num(spanYears, "F4") + ", phase=" + Num(phase, "F3")
                + ", maxStep=" + Num(maxStep, "F1") + ", degree=" + degree + ", compressed=" + compressed
                + (config.UseEih1Pn ? ", EIH" : config.Solar1Pn ? ", 1PN" : "") + (config.UseBodyOblateness ? ", J2/J4/J6" : "")
                + (config.UseDe441Perturbers ? ", DE441" : ""));
        }

        // Attach & error vs Horizons at check epochs inside the span.
        EphemerisBaker.AttachFiles(sys, outDir);
        var bodyByName = new Dictionary<string, OrbitingBody>();
        foreach (OrbitingBody b in sys.AllBodies) { bodyByName[b.Name] = b; }

        double spanSeconds = spanYears * 365d * 86400d;
        Console.WriteLine("Check epoch errors (km, heliocentric vs JPL Horizons):");
        Console.WriteLine("label                         delta_y     max_km    Jupiter    Saturn    Uranus   Neptune     Earth    Mercury      Moon     Pluto");
        int sunIdx = data.FindIndex("Sun");
        SolarBodyRecord sunRec = data.bodies[sunIdx];
        int epochCount = sunRec.checks.Length;
        for (int j = 0; j < epochCount; j++)
        {
            SolarCheckState epochMeta = data.checkEpochs[j];
            SolarCheckState sunCheck = sunRec.checks[j];
            double t = (sunCheck.tdbJd - data.epochTdbJd) * 86400d;
            if (t < -1 || t > spanSeconds + 1) { continue; }
            double maxKm = 0;
            string maxName = "";
            sys.EvaluateBodyState(bodyByName["Sun"], t, out Vector3d spos, out _);
            var kmByName = new Dictionary<string, double>();
            foreach (SolarBodyRecord rec in data.bodies)
            {
                if (rec.rank == 1) continue;
                SolarCheckState check = rec.checks[j];
                double rx = check.p[0] - sunCheck.p[0];
                double ry = check.p[1] - sunCheck.p[1];
                double rz = check.p[2] - sunCheck.p[2];
                sys.EvaluateBodyState(bodyByName[rec.name], t, out Vector3d pos, out _);
                double dx = pos.X - spos.X - rx;
                double dy = pos.Y - spos.Y - ry;
                double dz = pos.Z - spos.Z - rz;
                double km = Math.Sqrt(dx * dx + dy * dy + dz * dz) / 1000d;
                kmByName[rec.name] = km;
                if (km > maxKm) { maxKm = km; maxName = rec.name; }
            }
            string line = string.Format(CultureInfo.InvariantCulture, "{0,-24} {1,10:F2}  {2,10:F1}", epochMeta.label ?? epochMeta.utc, t / (365d * 86400d), maxKm);
            foreach (string name in new[] { "Jupiter", "Saturn", "Uranus", "Neptune", "Earth", "Mercury", "Moon", "Pluto" })
            {
                line += string.Format(CultureInfo.InvariantCulture, " {0,10:F2}", kmByName[name]);
            }
            line += "   worst=" + maxName;
            Console.WriteLine(line);
        }

        int cdi = Array.IndexOf(args, "--compare-dir");
        if (cdi >= 0 && cdi + 1 < args.Length)
        {
            string otherDir = args[cdi + 1];
            SolarSystem100Build build2 = SolarSystem100Builder.Build(data);
            StarSystem sys2 = build2.BuildSystem();
            EphemerisBaker.AttachFiles(sys2, otherDir);
            var body2 = new Dictionary<string, OrbitingBody>();
            foreach (OrbitingBody b in sys2.AllBodies) { body2[b.Name] = b; }
            Console.WriteLine("Compare vs " + otherDir + " at check epochs inside span:");
            for (int j = 0; j < epochCount; j++)
            {
                SolarCheckState epochMeta = data.checkEpochs[j];
                double t = (data.bodies[sunIdx].checks[j].tdbJd - data.epochTdbJd) * 86400d;
                if (t < -1 || t > spanSeconds + 1) { continue; }
                double maxKm = 0; string worst = "";
                var diffs = new Dictionary<string, double>();
                foreach (SolarBodyRecord rec in data.bodies)
                {
                    if (rec.rank == 1) continue;
                    sys.EvaluateBodyState(bodyByName[rec.name], t, out Vector3d pa, out _);
                    bodyByName["Sun"].EvaluateWorldState(t, out Vector3d sa, out _);
                    sys2.EvaluateBodyState(body2[rec.name], t, out Vector3d pb, out _);
                    body2["Sun"].EvaluateWorldState(t, out Vector3d sb, out _);
                    double dx = (pa.X - sa.X) - (pb.X - sb.X);
                    double dy = (pa.Y - sa.Y) - (pb.Y - sb.Y);
                    double dz = (pa.Z - sa.Z) - (pb.Z - sb.Z);
                    double km = Math.Sqrt(dx * dx + dy * dy + dz * dz) / 1000d;
                    diffs[rec.name] = km;
                    if (km > maxKm) { maxKm = km; worst = rec.name; }
                }
                string line2 = string.Format(CultureInfo.InvariantCulture, "{0,-24} t={1,8:F2}y max={2,10:F3} km ({3})", epochMeta.label ?? epochMeta.utc, t / (365d * 86400d), maxKm, worst);
                foreach (string nm in new[] { "Mercury", "Earth", "Moon", "Jupiter", "Saturn", "Mimas", "Uranus", "Neptune", "Pluto" })
                {
                    line2 += string.Format(CultureInfo.InvariantCulture, " {0}:{1:F4}", nm, diffs[nm]);
                }
                Console.WriteLine(line2);
            }
            // Also compare at the exact end of the span.
            {
                double t = spanSeconds;
                double maxKm = 0; string worst = "";
                var diffs = new Dictionary<string, double>();
                foreach (SolarBodyRecord rec in data.bodies)
                {
                    if (rec.rank == 1) continue;
                    sys.EvaluateBodyState(bodyByName[rec.name], t, out Vector3d pa, out _);
                    bodyByName["Sun"].EvaluateWorldState(t, out Vector3d sa, out _);
                    sys2.EvaluateBodyState(body2[rec.name], t, out Vector3d pb, out _);
                    body2["Sun"].EvaluateWorldState(t, out Vector3d sb, out _);
                    double dx = (pa.X - sa.X) - (pb.X - sb.X);
                    double dy = (pa.Y - sa.Y) - (pb.Y - sb.Y);
                    double dz = (pa.Z - sa.Z) - (pb.Z - sb.Z);
                    double km = Math.Sqrt(dx * dx + dy * dy + dz * dz) / 1000d;
                    diffs[rec.name] = km;
                    if (km > maxKm) { maxKm = km; worst = rec.name; }
                }
                string line2 = string.Format(CultureInfo.InvariantCulture, "END t={0,8:F3}y max={1,10:F3} km ({2})", t / (365d * 86400d), maxKm, worst);
                foreach (string nm in new[] { "Mercury", "Earth", "Moon", "Jupiter", "Saturn", "Mimas", "Uranus", "Neptune", "Pluto" })
                {
                    line2 += string.Format(CultureInfo.InvariantCulture, " {0}:{1:F4}", nm, diffs[nm]);
                }
                Console.WriteLine(line2);
            }
        }

        // System-barycentre errors: each planet lumped with its direct satellites (mass-weighted).
        Console.WriteLine("System-barycentre errors (km): Jupiter  Saturn  Uranus  Neptune  Earth");
        for (int j = 0; j < epochCount; j++)
        {
            double t = (sunRec.checks[j].tdbJd - data.epochTdbJd) * 86400d;
            if (t > spanSeconds + 1) { continue; }
            string line = string.Format(CultureInfo.InvariantCulture, "{0,-24}", data.checkEpochs[j].label ?? data.checkEpochs[j].utc);
            foreach (string planet in new[] { "Jupiter", "Saturn", "Uranus", "Neptune", "Earth" })
            {
                int pidx = data.FindIndex(planet);
                double wsum = 0;
                double px = 0, py = 0, pz = 0, hx = 0, hy = 0, hz = 0;
                foreach (SolarBodyRecord rec in data.bodies)
                {
                    if (rec.parentIndex != pidx) continue;
                    double w = rec.gmM3S2;
                    SolarCheckState chk = rec.checks[j];
                    sys.EvaluateBodyState(bodyByName[rec.name], t, out Vector3d pp, out _);
                    px += w * pp.X; py += w * pp.Y; pz += w * pp.Z;
                    hx += w * chk.p[0]; hy += w * chk.p[1]; hz += w * chk.p[2];
                    wsum += w;
                }
                SolarBodyRecord prec = data.bodies[pidx];
                double wp = prec.gmM3S2;
                SolarCheckState pchk = prec.checks[j];
                sys.EvaluateBodyState(bodyByName[planet], t, out Vector3d ppos, out _);
                px += wp * ppos.X; py += wp * ppos.Y; pz += wp * ppos.Z;
                hx += wp * pchk.p[0]; hy += wp * pchk.p[1]; hz += wp * pchk.p[2];
                wsum += wp;
                px /= wsum; py /= wsum; pz /= wsum; hx /= wsum; hy /= wsum; hz /= wsum;
                // both heliocentric: subtract the Sun (root 0 for ours; Horizons Sun check for reference)
                SolarCheckState sunC = sunRec.checks[j];
                hx -= sunC.p[0]; hy -= sunC.p[1]; hz -= sunC.p[2];
                double dx = px - hx, dy = py - hy, dz = pz - hz;
                double km = Math.Sqrt(dx * dx + dy * dy + dz * dz) / 1000d;
                line += string.Format(CultureInfo.InvariantCulture, " {0,8:F2}", km);
            }
            Console.WriteLine(line);
        }

        // NASA/JPL DE441 annual grid comparison (1970..2050), when the reference is present.
        string nasaPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", "nasa_reference.bin");
        if (File.Exists(nasaPath))
        {
            GravityStandNasaReference nasaRef = GravityStandNasaReference.Load(nasaPath);
            GravityStandNasaComparison cmp = GravityStandNasaComparison.Compute(data, sys, nasaRef, spanSeconds, clock);
            if (cmp.Epochs.Count > 0)
            {
                Console.WriteLine("NASA grid errors (km): epochs=" + cmp.Epochs.Count + ", last=" + cmp.Epochs[cmp.Epochs.Count - 1].UtcDate);
                GravityStandNasaComparisonEpoch last = cmp.Epochs[cmp.Epochs.Count - 1];
                string[] control =
                {
                    "Mercury", "Venus", "Earth", "Moon", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune", "Pluto",
                    "Mimas", "Enceladus", "Tethys", "Dione", "Rhea", "Titan", "Iapetus",
                    "Io", "Europa", "Ganymede", "Callisto", "Triton", "Miranda", "Ariel", "Umbriel", "Titania", "Oberon", "Charon",
                    "Ceres", "Vesta", "Pallas", "Hygiea", "Interamnia", "52 Europa",
                    "Eris", "Haumea", "Makemake", "Sedna"
                };
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-16} {1,14} {2,14} {3,-14}", "body", "max_km", "last_km", "max_date"));
                foreach (string name in control)
                {
                    int bi = data.FindIndex(name);
                    if (bi < 0) continue;
                    double maxKm = 0d; string maxDate = "";
                    foreach (GravityStandNasaComparisonEpoch e in cmp.Epochs)
                    {
                        double km = e.BodyPosKm[bi];
                        if (km > maxKm) { maxKm = km; maxDate = e.UtcDate; }
                    }
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-16} {1,14:F4} {2,14:F4} {3,-14}",
                        name, maxKm, last.BodyPosKm[bi], maxDate));
                }

                Console.WriteLine("Barycentres (km) max over NASA epochs / at last epoch:");
                string[] baryNames = { "Earth", "Jupiter", "Saturn", "Uranus", "Neptune" };
                for (int k = 0; k < 5; k++)
                {
                    double maxKm = 0d; string maxDate = "";
                    foreach (GravityStandNasaComparisonEpoch e in cmp.Epochs)
                    {
                        double km = e.BaryPosKm[k];
                        if (!double.IsNaN(km) && km > maxKm) { maxKm = km; maxDate = e.UtcDate; }
                    }
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-8} max={1,10:F4} at {2}  last={3,10:F4}",
                        baryNames[k], maxKm, maxDate, last.BaryPosKm[k]));
                }

                double worst = 0d; string worstName = ""; string worstDate = "";
                for (int bi = 0; bi < data.Count; bi++)
                {
                    foreach (GravityStandNasaComparisonEpoch e in cmp.Epochs)
                    {
                        double km = e.BodyPosKm[bi];
                        if (km > worst) { worst = km; worstName = data.bodies[bi].name; worstDate = e.UtcDate; }
                    }
                }
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "NASA grid worst body: {0} = {1:F4} km at {2}", worstName, worst, worstDate));
            }
        }

        // Control-body residuals at the dataset JPL Horizons check epochs (includes 1990-01-01).
        if (sunRec.checks != null && sunRec.checks.Length > 0)
        {
            string[] control =
            {
                "Mercury", "Venus", "Earth", "Moon", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune", "Pluto",
                "Mimas", "Enceladus", "Tethys", "Dione", "Rhea", "Titan", "Iapetus",
                "Io", "Europa", "Ganymede", "Callisto", "Triton", "Miranda", "Ariel", "Umbriel", "Titania", "Oberon", "Charon",
                "Ceres", "Vesta", "Pallas", "Hygiea", "Interamnia", "52 Europa",
                "Eris", "Haumea", "Makemake", "Sedna"
            };
            int lastJ = -1;
            for (int j = 0; j < sunRec.checks.Length; j++)
            {
                double tj = (sunRec.checks[j].tdbJd - data.epochTdbJd) * 86400d;
                if (tj >= -1d && tj <= spanSeconds + 1d) lastJ = j;
            }
            if (lastJ >= 0)
            {
                double tj = (sunRec.checks[lastJ].tdbJd - data.epochTdbJd) * 86400d;
                sys.EvaluateBodyState(bodyByName["Sun"], tj, out Vector3d sposJ, out _);
                SolarCheckState sunChk = sunRec.checks[lastJ];
                string labelJ = data.checkEpochs != null && lastJ < data.checkEpochs.Length
                    ? (data.checkEpochs[lastJ].label ?? data.checkEpochs[lastJ].utc) : ("epoch " + lastJ);
                Console.WriteLine("Check-epoch control residuals at " + labelJ + " (t=" + Num(tj / (365d * 86400d), "F3") + " y), km:");
                foreach (string name in control)
                {
                    int bi = data.FindIndex(name);
                    if (bi < 0) continue;
                    SolarBodyRecord rec = data.bodies[bi];
                    if (rec.checks == null || lastJ >= rec.checks.Length) continue;
                    SolarCheckState chk = rec.checks[lastJ];
                    sys.EvaluateBodyState(bodyByName[name], tj, out Vector3d pos, out _);
                    double dx = pos.X - sposJ.X - (chk.p[0] - sunChk.p[0]);
                    double dy = pos.Y - sposJ.Y - (chk.p[1] - sunChk.p[1]);
                    double dz = pos.Z - sposJ.Z - (chk.p[2] - sunChk.p[2]);
                    double km = Math.Sqrt(dx * dx + dy * dy + dz * dz) / 1000d;
                    Console.WriteLine("  " + name.PadRight(16) + " " + Num(km, "F4"));
                }
            }
        }

        BenchmarkEnergy(sys, spanSeconds);
        return 0;
    }

    private static void BenchmarkEnergy(StarSystem sys, double spanSeconds)
    {
        // Total energy / angular momentum in the root-fixed frame are not conserved exactly
        // (non-inertial), so skip; print t=0 check of baked state vs epoch.
        Console.WriteLine("Baked evaluation at t=0 (first 12 bodies):");
        int count = 0;
        foreach (OrbitingBody b in sys.AllBodies)
        {
            if (count++ >= 12) break;
            b.EvaluateWorldState(0d, out Vector3d p, out Vector3d v);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-14} r={1,16:E8} v={2,14:E8} ({3:F3} km/s)", b.Name, p.Magnitude, v.Magnitude, v.Magnitude / 1000d));
        }
    }
}
