using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Galilego.Core;
using Galilego.Universe;
using UnityEditor;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

// Ephemeris product for the scene system: bake 1024 years of the n-body trajectories to
// StreamingAssets (the same product the StarSystemAuthoring inspector produces), then
// verify the delivered files against independent invariants and attach them.
//
//   unity command run_script --file AgentScripts/Ephemeris1024.cs --entry Ephemeris1024.Bake
//   unity command run_script --file AgentScripts/Ephemeris1024.cs --entry Ephemeris1024.Verify
//   unity command run_script --file AgentScripts/Ephemeris1024.cs --entry Ephemeris1024.BakeAndVerify
//
// Bake is the inspector's path (DOP853 fixed, degree 12, 900 s cap, BG3, 2 m quantum budget);
// Verify builds a fresh system from the scene hierarchy, attaches the files and checks:
// horizon, rail-start consistency, finite samples, segment seams, the Keplerian continuation,
// a 2-year independent RK4 reference, and energy/angular-momentum drift over the full 1024 years.
public static class Ephemeris1024
{
    const string ReportDir = "AgentScripts/out";
    const string StatusPath = ReportDir + "/ephemeris1024-status.txt";
    const string ReportPath = ReportDir + "/ephemeris1024-verify.txt";
    const double YearSeconds = 365d * 86400d;
    const double SeamGateMeters = 10d;
    const double ReferenceGateMeters = 1000d;
    const double InvariantGateRelative = 1e-4d;

    public static string BakeAndVerify()
    {
        string bake = Bake();
        string verify = Verify();
        return bake + "\n" + verify;
    }

    // Short bake into a scratch folder: proves the scene builds, the engine writes BG3,
    // and a fresh system attaches the product before the 1024-year run is committed.
    public static string Smoke()
    {
        StarSystemAuthoring auth = UnityEngine.Object.FindAnyObjectByType<StarSystemAuthoring>();
        if (auth == null)
        {
            throw new InvalidOperationException("В сцене нет StarSystemAuthoring.");
        }

        StarSystem sys = auth.BuildBlueprint().Build();
        var config = new BakeConfig
        {
            Degree = auth.Degree,
            MaxStepSeconds = auth.MaxStepSeconds,
            QuantBudgetMeters = auth.QuantBudgetMeters,
            Integrator = auth.Integrator
        };
        string dir = ResolveProjectPath(ReportDir + "/ephemeris-smoke");
        Directory.CreateDirectory(dir);
        foreach (string path in Directory.GetFiles(dir, "*.bin"))
        {
            File.Delete(path);
        }

        string manifest = Path.Combine(dir, "manifest.txt");
        if (File.Exists(manifest))
        {
            File.Delete(manifest);
        }

        var watch = Stopwatch.StartNew();
        Dictionary<OrbitingBody, BakedEphemeris> files = EphemerisBaker.BakeToFiles(
            sys, dir, 0.1d, config, null, null, null, true);
        watch.Stop();

        long bytes = 0L;
        foreach (KeyValuePair<OrbitingBody, BakedEphemeris> kv in files)
        {
            bytes += File.Exists(kv.Value.FilePath) ? new FileInfo(kv.Value.FilePath).Length : 0L;
        }

        StarSystem check = auth.BuildBlueprint().Build();
        EphemerisBaker.AttachFiles(check, dir);
        string mismatch = check.DescribeEphemerisRailMismatch();
        double end = check.BakedEndSeconds();
        foreach (OrbitingBody b in check.AllBodies)
        {
            if (b.Baked != null && b.Baked.FilePath != null)
            {
                b.Baked.Dispose();
            }
        }

        return "Smoke: " + files.Count + " bodies, " + (bytes / 1048576.0).ToString("F2", CultureInfo.InvariantCulture) +
            " MB in " + watch.Elapsed.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture) + " s; end=" +
            (end / YearSeconds).ToString("F3", CultureInfo.InvariantCulture) + " y; mismatch=" + (mismatch ?? "none");
    }

    // Synchronous: the CLI call blocks until the product is on disk. Use StartBake for a
    // background run the Editor keeps pumping through.
    public static string Bake()
    {
        return BeginBake(false);
    }

    // Background: setup runs on the main thread, EphemerisBaker.BakeToFiles on a worker
    // (the same split the StarSystemAuthoring inspector uses). Progress lands in
    // AgentScripts/out/ephemeris1024-status.txt; the editor stays responsive.
    public static string StartBake()
    {
        return BeginBake(true);
    }

    static string BeginBake(bool background)
    {
        StarSystemAuthoring auth = UnityEngine.Object.FindAnyObjectByType<StarSystemAuthoring>();
        if (auth == null)
        {
            throw new InvalidOperationException("В сцене нет StarSystemAuthoring.");
        }

        // Everything that touches a Unity object is resolved before the worker starts.
        StarSystem sys = auth.BuildBlueprint().Build();
        var config = new BakeConfig
        {
            Degree = auth.Degree,
            MaxStepSeconds = auth.MaxStepSeconds,
            QuantBudgetMeters = auth.QuantBudgetMeters,
            Integrator = auth.Integrator
        };
        config.Validate();

        string folder = auth.OutputFolder ?? "Assets/StreamingAssets/Ephemerides";
        string dir = ResolveProjectPath(folder);
        double spanYears = auth.SpanYears;
        bool compress = auth.CompressFiles;
        Directory.CreateDirectory(dir);

        // A rebake replaces the product; a stale file with the same body name would be
        // silently attached if the manifest still names it. Remove the old set first.
        foreach (string path in Directory.GetFiles(dir, "*.bin"))
        {
            File.Delete(path);
        }

        string manifest = Path.Combine(dir, "manifest.txt");
        if (File.Exists(manifest))
        {
            File.Delete(manifest);
        }

        Dictionary<OrbitingBody, long> estimate = EphemerisBaker.EstimateBakeBytes(sys, spanYears, config);
        long estimatedBytes = 0L;
        foreach (KeyValuePair<OrbitingBody, long> kv in estimate)
        {
            estimatedBytes += kv.Value;
        }

        WriteStatus("baking", 0d, "span=" + spanYears.ToString("F0", CultureInfo.InvariantCulture) +
            "y dir=" + folder + " estimated=" + (estimatedBytes / 1048576.0).ToString("F1", CultureInfo.InvariantCulture) + "MB");

        if (background)
        {
            var worker = new System.Threading.Thread(() => ExecuteBake(sys, dir, spanYears, config, compress, folder, false));
            worker.IsBackground = true;
            worker.Name = "Ephemeris1024";
            worker.Start();
            return "Фоновая выпечка эфемерид запущена → " + folder +
                "; прогресс: " + StatusPath;
        }

        return ExecuteBake(sys, dir, spanYears, config, compress, folder, true);
    }

    static string ExecuteBake(
        StarSystem sys, string dir, double spanYears, BakeConfig config, bool compress, string folder, bool mainThread)
    {
        var watch = Stopwatch.StartNew();
        double lastPercent = -1d;
        try
        {
            Dictionary<OrbitingBody, BakedEphemeris> files = EphemerisBaker.BakeToFiles(
                sys,
                dir,
                spanYears,
                config,
                null,
                progress =>
                {
                    double percent = progress * 100d;
                    if (percent - lastPercent >= 1d)
                    {
                        lastPercent = percent;
                        WriteStatus("baking", progress, "span=" +
                            spanYears.ToString("F0", CultureInfo.InvariantCulture) + "y");
                    }
                },
                null,
                compress);

            watch.Stop();
            long totalBytes = 0L;
            var detail = new StringBuilder();
            foreach (KeyValuePair<OrbitingBody, BakedEphemeris> kv in files)
            {
                BakedEphemeris baked = kv.Value;
                long size = File.Exists(baked.FilePath) ? new FileInfo(baked.FilePath).Length : 0L;
                totalBytes += size;
                detail.Append(kv.Key.Name)
                    .Append(": ").Append(baked.SegmentCount).Append(" сегм., ")
                    .Append((size / 1048576.0).ToString("F1", CultureInfo.InvariantCulture)).Append(" МБ; ");
            }

            string summary = "Эфемериды " + spanYears.ToString("F0", CultureInfo.InvariantCulture) +
                " лет готовы: " + files.Count + " тел, " +
                (totalBytes / 1048576.0).ToString("F1", CultureInfo.InvariantCulture) + " МБ (" +
                (compress ? "BG3" : "BE2") + ") за " +
                watch.Elapsed.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture) + " с → " + folder +
                " | " + detail;
            WriteStatus("done", 1d, summary);
            if (mainThread)
            {
                AssetDatabase.Refresh();
                Debug.Log("[Ephemeris1024] " + summary);
            }

            return summary;
        }
        catch (Exception ex)
        {
            watch.Stop();
            WriteStatus("error", 0d, ex.GetType().Name + ": " + ex.Message);
            throw;
        }
    }

    public static string Verify()
    {
        Directory.CreateDirectory(ReportDir);
        var report = new StringBuilder();
        int failures = 0;
        void Check(bool ok, string name, string detail)
        {
            report.Append(ok ? "PASS " : "FAIL ").Append(name);
            if (!string.IsNullOrEmpty(detail))
            {
                report.Append(" | ").Append(detail);
            }

            report.Append('\n');
            if (!ok)
            {
                failures++;
            }
        }

        StarSystemAuthoring auth = UnityEngine.Object.FindAnyObjectByType<StarSystemAuthoring>();
        if (auth == null)
        {
            throw new InvalidOperationException("В сцене нет StarSystemAuthoring.");
        }

        string folder = auth.OutputFolder ?? "Assets/StreamingAssets/Ephemerides";
        string dir = ResolveProjectPath(folder);
        double spanYears = auth.SpanYears;
        double spanSeconds = spanYears * YearSeconds;
        int bodyCount = 0;
        StarSystem sys = auth.BuildBlueprint().Build();
        try
        {
            EphemerisBaker.AttachFiles(sys, dir);
            foreach (OrbitingBody body in sys.AllBodies)
            {
                if (body.Parent != null)
                {
                    bodyCount++;
                }
            }

            Check(bodyCount == 4, "manifest attaches every non-root body", "bodies=" + bodyCount);
            string mismatch = sys.DescribeEphemerisRailMismatch();
            Check(mismatch == null, "baked start matches the Kepler rails", mismatch ?? "no mismatch");

            foreach (OrbitingBody body in sys.AllBodies)
            {
                BakedEphemeris baked = body.Baked;
                if (body.Parent == null)
                {
                    Check(baked == null, "root has no ephemeris: " + body.Name, "");
                    continue;
                }

                if (baked == null)
                {
                    Check(false, "ephemeris attached: " + body.Name, "Baked == null");
                    continue;
                }

                Check(baked.EndSeconds >= spanSeconds - 1d, "horizon: " + body.Name,
                    (baked.EndSeconds / YearSeconds).ToString("F3", CultureInfo.InvariantCulture) + " y, " +
                    baked.SegmentCount + " segments, degree " + baked.Degree);

                // Deterministic spread over the full span: 257 samples (0, 4y, ..., 1024y).
                bool finite = true;
                string firstBad = "none";
                for (int k = 0; k <= 256 && finite; k++)
                {
                    double t = spanSeconds * (k / 256d);
                    if (!baked.TryEvaluate(t, out Vector3d p, out Vector3d vel) || !p.IsFinite || !vel.IsFinite)
                    {
                        finite = false;
                        firstBad = "t=" + (t / YearSeconds).ToString("F3", CultureInfo.InvariantCulture) + " y";
                    }
                }

                Check(finite, "finite samples over 1024 years: " + body.Name, firstBad);

                // Segment seams: every interior boundary, sampled at ±1 ms.
                double worstSeam = 0d;
                double seamAt = 0d;
                for (int seg = 1; seg < baked.SegmentCount; seg++)
                {
                    double tb = baked.T0Seconds + seg * baked.SegmentLengthSeconds;
                    if (!baked.TryEvaluatePosition(tb - 1e-6d, out Vector3d before) ||
                        !baked.TryEvaluatePosition(tb + 1e-6d, out Vector3d after))
                    {
                        worstSeam = double.PositiveInfinity;
                        seamAt = tb;
                        break;
                    }

                    double jump = (after - before).Magnitude;
                    if (jump > worstSeam)
                    {
                        worstSeam = jump;
                        seamAt = tb;
                    }
                }

                Check(worstSeam < SeamGateMeters, "segment seams: " + body.Name,
                    "worst=" + worstSeam.ToString("E3", CultureInfo.InvariantCulture) + " m at " +
                    (seamAt / YearSeconds).ToString("F2", CultureInfo.InvariantCulture) + " y (gate " +
                    SeamGateMeters.ToString("F1", CultureInfo.InvariantCulture) + " m)");

                // The continuation is a Keplerian orbit captured at EndSeconds; its start
                // must meet the last baked sample (that seam is the 1024-year boundary).
                // TryEvaluateContinuation rejects times within 1e-6 + End*1e-12 of the end
                // (that range belongs to TryEvaluate), so step 0.1 s past it and compare
                // with the baked state's linear extrapolation over the same 0.1 s.
                const double contDt = 0.1d;
                bool contOk = baked.TryEvaluateContinuation(
                    baked.EndSeconds + contDt, ParentMu(body), out Vector3d contP, out _);
                double contJump = double.PositiveInfinity;
                if (contOk && baked.TryEvaluate(baked.EndSeconds, out Vector3d endP, out Vector3d endV))
                {
                    Vector3d predicted = endP + endV * contDt;
                    contJump = (contP - predicted).Magnitude;
                }

                Check(contOk && contJump < SeamGateMeters, "continuation seam: " + body.Name,
                    "jump=" + contJump.ToString("E3", CultureInfo.InvariantCulture) + " m (gate " +
                    SeamGateMeters.ToString("F1", CultureInfo.InvariantCulture) + " m)");
            }

            // Independent short-horizon reference: RK4 at a 450 s step against the same
            // Newtonian force model; the initial conditions repeat the baker's rigid-subtree
            // correction. Baked world positions are compared star-relative at 0.25..2 y.
            // The reference system is built fresh: a system with Baked attached would feed
            // the already-shifted product back into the initial-condition correction.
            StarSystem referenceSys = auth.BuildBlueprint().Build();
            double[][] reference = ReferenceSamples(referenceSys, 2d, 450d, 0.25d);
            var bodies = sys.AllBodies;
            var worstRef = new double[bodies.Count];
            for (int k = 0; k < reference.Length; k++)
            {
                double t = (k + 1) * 0.25d * YearSeconds;
                bodies[0].EvaluateWorldState(t, out Vector3d rootPos, out _);
                for (int i = 1; i < bodies.Count; i++)
                {
                    bodies[i].EvaluateWorldState(t, out Vector3d p, out _);
                    double dx = (p.X - rootPos.X) - reference[k][3 * i];
                    double dy = (p.Y - rootPos.Y) - reference[k][3 * i + 1];
                    double dz = (p.Z - rootPos.Z) - reference[k][3 * i + 2];
                    double dev = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
                    if (dev > worstRef[i])
                    {
                        worstRef[i] = dev;
                    }
                }
            }

            for (int i = 1; i < bodies.Count; i++)
            {
                Check(worstRef[i] < ReferenceGateMeters, "2-year RK4 reference: " + bodies[i].Name,
                    "worst=" + worstRef[i].ToString("E3", CultureInfo.InvariantCulture) + " m (gate " +
                    ReferenceGateMeters.ToString("F0", CultureInfo.InvariantCulture) + " m)");
            }

            // Invariants over the full product: reconstruct the barycentric state from the
            // star-relative ephemeris (zero total momentum), then check energy and angular
            // momentum do not drift. Also require every body to remain bound to its parent.
            double e0 = 0d;
            double l0 = 0d;
            double worstE = 0d;
            double worstL = 0d;
            double minBoundMargin = double.PositiveInfinity;
            string boundWorst = "none";
            int invariantSamples = 64;
            for (int k = 0; k <= invariantSamples; k++)
            {
                double t = spanSeconds * (k / (double)invariantSamples);
                int n = bodies.Count;
                var r = new Vector3d[n];
                var v = new Vector3d[n];
                for (int i = 0; i < n; i++)
                {
                    bodies[i].EvaluateWorldState(t, out r[i], out v[i]);
                }

                double energy;
                double momentum;
                BarycentricInvariants(bodies, r, v, out energy, out momentum);
                if (k == 0)
                {
                    e0 = energy;
                    l0 = momentum;
                }
                else
                {
                    double ed = RelativeDrift(energy, e0);
                    double ld = RelativeDrift(momentum, l0);
                    if (ed > worstE) worstE = ed;
                    if (ld > worstL) worstL = ld;
                }

                for (int i = 1; i < n; i++)
                {
                    OrbitingBody body = bodies[i];
                    double mu = body.Parent.ResolveStandardGravitationalParameter() +
                                body.ResolveSubtreeStandardGravitationalParameter();
                    // The product, not the rail: world states evaluated above.
                    int parent = ParentIndexBefore(bodies, i);
                    Vector3d relR = r[i] - r[parent];
                    Vector3d relV = v[i] - v[parent];
                    double specific = 0.5d * relV.SqrMagnitude - mu / relR.Magnitude;
                    double margin = -specific;
                    if (margin < minBoundMargin)
                    {
                        minBoundMargin = margin;
                        boundWorst = body.Name + " at " + (t / YearSeconds).ToString("F1", CultureInfo.InvariantCulture) + " y";
                    }
                }
            }

            Check(worstE < InvariantGateRelative, "relative energy drift over 1024 y",
                worstE.ToString("E3", CultureInfo.InvariantCulture) + " (gate " + InvariantGateRelative.ToString("E1", CultureInfo.InvariantCulture) + ")");
            Check(worstL < InvariantGateRelative, "relative angular-momentum drift over 1024 y",
                worstL.ToString("E3", CultureInfo.InvariantCulture) + " (gate " + InvariantGateRelative.ToString("E1", CultureInfo.InvariantCulture) + ")");
            Check(minBoundMargin > 0d, "all bodies remain bound to their parents", "closest: " + boundWorst);

            report.Insert(0,
                "Ephemeris 1024 verification\n" +
                "bodies: " + bodyCount + ", horizon: " + (spanSeconds / YearSeconds).ToString("F0", CultureInfo.InvariantCulture) +
                " y, directory: " + folder + "\n" +
                "gates: seams < " + SeamGateMeters.ToString("F1", CultureInfo.InvariantCulture) +
                " m, RK4(450 s) at 2 y < " + ReferenceGateMeters.ToString("F0", CultureInfo.InvariantCulture) +
                " m, energy/L drift < " + InvariantGateRelative.ToString("E1", CultureInfo.InvariantCulture) + "\n" +
                "------------------------------------------------------------------------\n");
            string text = report.ToString();
            File.WriteAllText(ReportPath, text);
            Debug.Log("[Ephemeris1024] verification written to " + ReportPath + ", failures=" + failures);
            if (failures > 0)
            {
                throw new InvalidOperationException("Ephemeris verification failed: " + failures +
                    " check(s). See " + ReportPath);
            }

            return "Эфемериды проверены: " + report.ToString().Split('\n').Length + " строк, all PASS";
        }
        finally
        {
            foreach (OrbitingBody b in sys.AllBodies)
            {
                if (b.Baked != null && b.Baked.FilePath != null)
                {
                    b.Baked.Dispose();
                }
            }
        }
    }

    static int ParentIndexBefore(IReadOnlyList<OrbitingBody> bodies, int index)
    {
        OrbitingBody parent = bodies[index].Parent;
        for (int i = 0; i < bodies.Count; i++)
        {
            if (ReferenceEquals(bodies[i], parent))
            {
                return i;
            }
        }

        throw new InvalidOperationException("Родитель тела " + bodies[index].Name + " не найден.");
    }

    static double ParentMu(OrbitingBody body)
    {
        return body.Parent.ResolveStandardGravitationalParameter() +
               body.ResolveSubtreeStandardGravitationalParameter();
    }

    static double RelativeDrift(double value, double reference)
    {
        return Math.Abs(value - reference) / Math.Max(Math.Abs(reference), 1e-300d);
    }

    static void BarycentricInvariants(
        IReadOnlyList<OrbitingBody> bodies, Vector3d[] r, Vector3d[] v, out double energy, out double momentum)
    {
        double g = PhysicsSolver.GravitationalConstant;
        int n = bodies.Count;
        double totalMass = 0d;
        Vector3d rcm = Vector3d.Zero;
        Vector3d vcm = Vector3d.Zero;
        for (int i = 0; i < n; i++)
        {
            double mass = bodies[i].Mass;
            totalMass += mass;
            rcm += r[i] * mass;
            vcm += v[i] * mass;
        }

        rcm = rcm * (1d / totalMass);
        vcm = vcm * (1d / totalMass);

        var R = new Vector3d[n];
        var V = new Vector3d[n];
        for (int i = 0; i < n; i++)
        {
            R[i] = r[i] - rcm;
            V[i] = v[i] - vcm;
        }

        energy = 0d;
        Vector3d angular = Vector3d.Zero;
        for (int i = 0; i < n; i++)
        {
            double mass = bodies[i].Mass;
            energy += 0.5d * mass * V[i].SqrMagnitude;
            angular += mass * Vector3d.Cross(R[i], V[i]);
            for (int j = i + 1; j < n; j++)
            {
                energy -= g * mass * bodies[j].Mass / (R[i] - R[j]).Magnitude;
            }
        }

        momentum = angular.Magnitude;
    }

    static double[][] ReferenceSamples(StarSystem sys, double spanYears, double stepSeconds, double sampleYears)
    {
        IReadOnlyList<OrbitingBody> bodies = sys.AllBodies;
        int n = bodies.Count;
        double g = PhysicsSolver.GravitationalConstant;
        var m = new double[n];
        var p = new double[3 * n];
        var v = new double[3 * n];
        for (int i = 0; i < n; i++)
        {
            bodies[i].EvaluateWorldState(0d, out Vector3d bp, out Vector3d bv);
            m[i] = bodies[i].Mass;
            p[3 * i] = bp.X;
            p[3 * i + 1] = bp.Y;
            p[3 * i + 2] = bp.Z;
            v[3 * i] = bv.X;
            v[3 * i + 1] = bv.Y;
            v[3 * i + 2] = bv.Z;
        }

        // Same hierarchy correction as EphemerisBaker.RunBake: a child subtree is shifted
        // rigidly so that its barycentre lands on the parent's rail position.
        var railP = (double[])p.Clone();
        var railV = (double[])v.Clone();
        for (int i = n - 1; i >= 0; i--)
        {
            if (bodies[i].Children.Count == 0 || m[i] <= 0d)
            {
                continue;
            }

            double mSub = m[i];
            double sx = 0d, sy = 0d, sz = 0d;
            double svx = 0d, svy = 0d, svz = 0d;
            for (int j = 0; j < bodies[i].Children.Count; j++)
            {
                int child = IndexOf(bodies, bodies[i].Children[j]);
                if (child < 0)
                {
                    continue;
                }

                double mc = SubtreeMass(bodies, m, child);
                mSub += mc;
                sx += mc * (railP[3 * child] - railP[3 * i]);
                sy += mc * (railP[3 * child + 1] - railP[3 * i + 1]);
                sz += mc * (railP[3 * child + 2] - railP[3 * i + 2]);
                svx += mc * (railV[3 * child] - railV[3 * i]);
                svy += mc * (railV[3 * child + 1] - railV[3 * i + 1]);
                svz += mc * (railV[3 * child + 2] - railV[3 * i + 2]);
            }

            ShiftSubtree(bodies, p, v, i, -sx / mSub, -sy / mSub, -sz / mSub, -svx / mSub, -svy / mSub, -svz / mSub);
        }

        int sampleCount = (int)Math.Round(spanYears / sampleYears);
        var samples = new double[sampleCount][];
        double span = spanYears * YearSeconds;
        double sampleDt = sampleYears * YearSeconds;
        var k1p = new double[3 * n];
        var k1v = new double[3 * n];
        var k2p = new double[3 * n];
        var k2v = new double[3 * n];
        var k3p = new double[3 * n];
        var k3v = new double[3 * n];
        var k4p = new double[3 * n];
        var k4v = new double[3 * n];
        var tp = new double[3 * n];
        var tv = new double[3 * n];
        double t = 0d;
        int nextIndex = 0;
        while (nextIndex < sampleCount)
        {
            double target = (nextIndex + 1) * sampleDt;
            double h = Math.Min(stepSeconds, target - t);
            Rk4Step(p, v, m, g, n, h, k1p, k1v, k2p, k2v, k3p, k3v, k4p, k4v, tp, tv);
            t += h;
            if (t + 1e-9d >= target)
            {
                var s = new double[3 * n];
                for (int i = 0; i < n; i++)
                {
                    s[3 * i] = p[3 * i] - p[0];
                    s[3 * i + 1] = p[3 * i + 1] - p[1];
                    s[3 * i + 2] = p[3 * i + 2] - p[2];
                }

                samples[nextIndex++] = s;
            }

            if (t > span + 1e-9d)
            {
                throw new InvalidOperationException("RK4 reference overran the span.");
            }
        }

        return samples;
    }

    static int IndexOf(IReadOnlyList<OrbitingBody> bodies, OrbitingBody body)
    {
        for (int i = 0; i < bodies.Count; i++)
        {
            if (ReferenceEquals(bodies[i], body))
            {
                return i;
            }
        }

        return -1;
    }

    static double SubtreeMass(IReadOnlyList<OrbitingBody> bodies, double[] m, int index)
    {
        double total = m[index];
        for (int i = 0; i < bodies[index].Children.Count; i++)
        {
            int child = IndexOf(bodies, bodies[index].Children[i]);
            if (child >= 0)
            {
                total += SubtreeMass(bodies, m, child);
            }
        }

        return total;
    }

    static void ShiftSubtree(
        IReadOnlyList<OrbitingBody> bodies, double[] p, double[] v, int index,
        double dx, double dy, double dz, double dvx, double dvy, double dvz)
    {
        p[3 * index] += dx;
        p[3 * index + 1] += dy;
        p[3 * index + 2] += dz;
        v[3 * index] += dvx;
        v[3 * index + 1] += dvy;
        v[3 * index + 2] += dvz;
        for (int i = 0; i < bodies[index].Children.Count; i++)
        {
            int child = IndexOf(bodies, bodies[index].Children[i]);
            if (child >= 0)
            {
                ShiftSubtree(bodies, p, v, child, dx, dy, dz, dvx, dvy, dvz);
            }
        }
    }

    static void Rk4Step(
        double[] p, double[] v, double[] m, double g, int n, double h,
        double[] k1p, double[] k1v, double[] k2p, double[] k2v,
        double[] k3p, double[] k3v, double[] k4p, double[] k4v,
        double[] tp, double[] tv)
    {
        for (int i = 0; i < 3 * n; i++)
        {
            k1p[i] = v[i];
        }

        Accel(p, k1v, m, g, n);

        for (int i = 0; i < 3 * n; i++)
        {
            tp[i] = p[i] + (h * 0.5d) * k1p[i];
            tv[i] = v[i] + (h * 0.5d) * k1v[i];
        }

        for (int i = 0; i < 3 * n; i++)
        {
            k2p[i] = tv[i];
        }

        Accel(tp, k2v, m, g, n);

        for (int i = 0; i < 3 * n; i++)
        {
            tp[i] = p[i] + (h * 0.5d) * k2p[i];
            tv[i] = v[i] + (h * 0.5d) * k2v[i];
        }

        for (int i = 0; i < 3 * n; i++)
        {
            k3p[i] = tv[i];
        }

        Accel(tp, k3v, m, g, n);

        for (int i = 0; i < 3 * n; i++)
        {
            tp[i] = p[i] + h * k3p[i];
            tv[i] = v[i] + h * k3v[i];
        }

        for (int i = 0; i < 3 * n; i++)
        {
            k4p[i] = tv[i];
        }

        Accel(tp, k4v, m, g, n);

        for (int i = 0; i < 3 * n; i++)
        {
            p[i] += (h / 6d) * (k1p[i] + 2d * k2p[i] + 2d * k3p[i] + k4p[i]);
            v[i] += (h / 6d) * (k1v[i] + 2d * k2v[i] + 2d * k3v[i] + k4v[i]);
        }
    }

    static void Accel(double[] p, double[] a, double[] m, double g, int n)
    {
        for (int i = 0; i < 3 * n; i++)
        {
            a[i] = 0d;
        }

        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                double dx = p[3 * j] - p[3 * i];
                double dy = p[3 * j + 1] - p[3 * i + 1];
                double dz = p[3 * j + 2] - p[3 * i + 2];
                double r2 = dx * dx + dy * dy + dz * dz;
                double r = Math.Sqrt(r2);
                double s = g / (r2 * r);
                double fi = s * m[j];
                double fj = s * m[i];
                a[3 * i] += fi * dx;
                a[3 * i + 1] += fi * dy;
                a[3 * i + 2] += fi * dz;
                a[3 * j] -= fj * dx;
                a[3 * j + 1] -= fj * dy;
                a[3 * j + 2] -= fj * dz;
            }
        }
    }

    static void WriteStatus(string state, double progress, string message)
    {
        try
        {
            Directory.CreateDirectory(ReportDir);
            string text = "state=" + state + "\nprogress=" +
                progress.ToString("R", CultureInfo.InvariantCulture) + "\nutc=" +
                DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + "\nmessage=" + message + "\n";
            File.WriteAllText(StatusPath, text);
        }
        catch (IOException)
        {
        }
    }

    static string ResolveProjectPath(string folder)
    {
        if (Path.IsPathRooted(folder))
        {
            return folder;
        }

        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        return Path.GetFullPath(Path.Combine(projectRoot, folder));
    }
}
