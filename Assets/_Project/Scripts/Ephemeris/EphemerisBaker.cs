using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Galilego.Core;

namespace Galilego.Universe
{
    /// <summary>
    /// Ephemeris bake integrator. Value 0 and the field initialisers are permanent:
    /// Unity reads the initialiser when an old scene has no such field in YAML, so
    /// changing them would silently switch existing scenes. RKN12 is opt-in per
    /// system only (owner decision, TASK_RKN12 RQ9).
    /// </summary>
    public enum BakeIntegrator
    {
        Dop853Fixed = 0,
        Rkn1210Adaptive = 1
    }

    /// <summary>
    /// Ephemeris bake configuration. Defaults: segment = smallest subtree period / 4
    /// (clamped to [2; 64] days), degree 12, DOP853 substep from the phase-error budget
    /// of the fastest orbit.
    /// </summary>
    public sealed class BakeConfig
    {
        /// <summary>Chebyshev interpolant degree per segment (degree+1 nodes).</summary>
        public int Degree = 12;

        /// <summary>
        /// Phase-error budget per DOP853 substep: n·h &lt;= PhasePerStep, where n is the mean
        /// motion of the system's fastest orbit. Local DOP853 error ~ (n·h)⁵/120; smaller
        /// value — more accurate and slower.
        /// </summary>
        public double PhasePerStep = 0.02d;

        /// <summary>Absolute DOP853 substep cap (s); the former stepSeconds parameter.</summary>
        public double MaxStepSeconds = 900d;

        /// <summary>
        /// BG2 quantization position-error budget (m) per segment: the quantum step
        /// is chosen so the worst case Σ|T_j|·(step/2) &lt;= budget/2. Smaller — more
        /// accurate and a heavier file.
        /// </summary>
        public double QuantBudgetMeters = 2d;

        /// <summary>Segment = smallest subtree period / SegmentPeriodDivisor.</summary>
        public double SegmentPeriodDivisor = 4d;

        public double MinSegmentSeconds = 2d * 86400d;

        public double MaxSegmentSeconds = 64d * 86400d;

        /// <summary>
        /// Bake integrator. Default Dop853Fixed = 0, forever: old scenes without this
        /// field must keep the fixed-step DOP853 path. RKN12 is selected explicitly by
        /// the owner for a concrete system (TASK_RKN12 RQ9); there is no global default
        /// switch and no silent fallback.
        /// </summary>
        public BakeIntegrator Integrator = BakeIntegrator.Dop853Fixed;

        /// <summary>
        /// Gravity Stand opt-in: add the Sun-only 1PN (EIH test-particle) acceleration
        /// of the JPL validation dossier (JplAcc1Pn): a1PN = μ☉/(c²r³)·[(4μ☉/r − v²)r + 4(r·v)v]
        /// on every non-root body, relative to the root. Default false keeps the game's
        /// Newtonian bake byte-for-byte; without it the real Solar System drifts from
        /// DE441 by ~50-150 km after one year (measured against REBOUND/Horizons).
        /// </summary>
        public bool Solar1Pn;

        /// <summary>
        /// Opt-in full EIH/Ppn N-body 1PN (all main bodies) instead of the Sun-only
        /// test-particle 1PN above. When true the Solar1Pn switch is ignored (the full
        /// EIH expression already contains the solar 1PN term). Requires Dop853Fixed.
        /// </summary>
        public bool UseEih1Pn;

        /// <summary>
        /// Gravity Stand opt-in fast bake (DOP853 fixed only): integrate on a uniform
        /// fixed step h = min(MaxStepSeconds, phase budget) without stopping at every
        /// Chebyshev node, and sample each body's Lobatto nodes by quintic Hermite
        /// interpolation of (r, v, a) across the step. Same force model, same DOP853
        /// tableau, same sinks/format; the old path is unchanged (default false).
        /// </summary>
        public bool UseUniformSteps;

        /// <summary>
        /// Opt-in zonal harmonics of the main bodies in the n-body force: every body P
        /// with J2/J4/J6 != 0 acts on every other body j within PhysicsSolver.J2CutoffRadii
        /// (not just its direct children), with the reciprocal reaction on P
        /// a_P -= (μ_j/μ_P)·a_j so total momentum and the barycentre are preserved.
        /// Default false keeps the game's old Newtonian + optional Sun-only 1PN bake
        /// byte-for-byte; the Gravity Stand turns it on.
        /// </summary>
        public bool UseBodyOblateness;

        /// <summary>
        /// Opt-in hidden DE441 small-body layer attached to StarSystem.De441Perturbers:
        /// main bodies feel the perturbers' masses and the perturbers feel all main
        /// bodies, but perturbers do not interact with each other (the JPL dossier
        /// headline one-way small-body model). Default false. Requires the system to
        /// carry a De441PerturberSet when enabled (fails loudly otherwise).
        /// </summary>
        public bool UseDe441Perturbers;

        /// <summary>Validates the ranges; throws loudly on garbage.</summary>
        public void Validate()
        {
            if ((Solar1Pn || UseUniformSteps || UseEih1Pn) && Integrator != BakeIntegrator.Dop853Fixed)
            {
                throw new InvalidOperationException(
                    "Solar1Pn / UseEih1Pn / UseUniformSteps require BakeIntegrator.Dop853Fixed (RKN12 handles y''=f(y) only).");
            }

            if (Integrator != BakeIntegrator.Dop853Fixed && Integrator != BakeIntegrator.Rkn1210Adaptive)
            {
                throw new ArgumentOutOfRangeException(nameof(Integrator), Integrator,
                    "Неизвестный интегратор выпечки: допустимы Dop853Fixed (0) и Rkn1210Adaptive (1).");
            }

            if (Degree < 1 || Degree > 32)
            {
                throw new ArgumentOutOfRangeException(nameof(Degree), Degree, "Степень обязана быть в [1, 32].");
            }

            if (PhasePerStep <= 0d || PhasePerStep > 0.2d)
            {
                throw new ArgumentOutOfRangeException(nameof(PhasePerStep), PhasePerStep, "n·h обязан быть в (0, 0.2].");
            }

            if (MaxStepSeconds <= 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxStepSeconds), MaxStepSeconds, "Кап подшага обязан быть положительным.");
            }

            if (QuantBudgetMeters <= 0d || QuantBudgetMeters > 1000d)
            {
                throw new ArgumentOutOfRangeException(nameof(QuantBudgetMeters), QuantBudgetMeters, "Бюджет квантования обязан быть в (0, 1000] м.");
            }

            if (SegmentPeriodDivisor <= 0d || MinSegmentSeconds <= 0d || MaxSegmentSeconds < MinSegmentSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(SegmentPeriodDivisor), "Неконсистентное правило длины сегмента.");
            }
        }
    }

    public static class EphemerisBaker
    {
        public static void ExportFiles(StarSystem sys, string directory)
        {
            if (sys == null)
            {
                throw new ArgumentNullException("sys");
            }

            Directory.CreateDirectory(directory);
            StringBuilder manifest = new StringBuilder();
            var used = new HashSet<string>();
            foreach (OrbitingBody body in sys.AllBodies)
            {
                if (body.Baked == null || body.Baked.Coeffs == null)
                {
                    continue;
                }

                string file = Sanitize(body.Name, used) + ".bin";
                body.Baked.WriteToFile(Path.Combine(directory, file));
                manifest.Append(body.Name);
                manifest.Append('\t');
                manifest.Append(file);
                manifest.Append('\n');
            }

            File.WriteAllText(Path.Combine(directory, "manifest.txt"), manifest.ToString());
        }

        /// <summary>
        /// Attaches baked ephemerides from a directory (via manifest.txt). Loud contract:
        /// EVERY non-root body must receive an ephemeris — a body missing from the
        /// manifest or with an unreadable file would silently stay on its Keplerian rail.
        /// </summary>
        public static void AttachFiles(StarSystem sys, string directory)
        {
            if (sys == null)
            {
                throw new ArgumentNullException("sys");
            }

            string[] lines = File.ReadAllLines(Path.Combine(directory, "manifest.txt"));
            var table = new Dictionary<string, string>();
            for (int i = 0; i < lines.Length; i++)
            {
                int tab = lines[i].IndexOf('\t');
                if (tab <= 0)
                {
                    continue;
                }

                string name = lines[i].Substring(0, tab);
                string file = lines[i].Substring(tab + 1).Trim();
                if (!table.ContainsKey(name))
                {
                    table[name] = file;
                }
            }

            var attached = new List<OrbitingBody>();
            var failures = new List<string>();
            foreach (OrbitingBody body in sys.AllBodies)
            {
                if (body.Parent == null)
                {
                    continue; // the star is neither baked nor attached
                }

                if (!table.TryGetValue(body.Name, out string file))
                {
                    failures.Add(body.Name + ": нет записи в манифесте");
                    continue;
                }

                BakedEphemeris e = BakedEphemeris.OpenFile(Path.Combine(directory, file));
                if (e == null)
                {
                    failures.Add(body.Name + ": файл \"" + file + "\" не читается");
                    continue;
                }

                BakedEphemeris previous = body.Baked;
                body.Baked = e;
                if (previous != null && !ReferenceEquals(previous, e) && previous.FilePath != null)
                {
                    previous.Dispose();
                }

                attached.Add(body);
            }

            if (failures.Count > 0)
            {
                // Roll back a partial attach: detach what was already attached
                // (disposing file-backed ones) so the system stays consistently unattached.
                foreach (OrbitingBody body in attached)
                {
                    BakedEphemeris e = body.Baked;
                    body.Baked = null;
                    if (e != null && e.FilePath != null)
                    {
                        e.Dispose();
                    }
                }

                throw new InvalidOperationException(
                    "AttachFiles: " + failures.Count + " тел(а) без эфемериды — " + string.Join("; ", failures) +
                    ". Испечённый набор обязан покрывать все тела системы.");
            }

            sys.InvalidatePositionCache();
        }

        private static string Sanitize(string name, HashSet<string> used)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool bad = char.IsControl(c);
                for (int k = 0; k < invalid.Length && !bad; k++)
                {
                    bad = c == invalid[k];
                }

                sb.Append(bad ? '_' : c);
            }

            string file = sb.ToString().Trim();
            if (file.Length == 0)
            {
                file = "body";
            }

            string candidate = file;
            int suffix = 2;
            while (used.Contains(candidate))
            {
                candidate = file + "_" + suffix;
                suffix++;
            }

            used.Add(candidate);
            return candidate;
        }

        /// <summary>
        /// Body segment length. Rule: the minimum orbital period of the SUBTREE
        /// (own and all descendants) divided by 4, clamped to [2; 64] days.
        /// The subtree matters because a moon wiggles the planet's heliocentric
        /// orbit with the moon's period (planet offset from the barycentre), so the
        /// segment must be shorter than that ripple period.
        /// </summary>
        public static double DefaultSegmentLengthSeconds(OrbitingBody body)
        {
            return DefaultSegmentLengthSeconds(body, 4d, 2d * 86400d, 64d * 86400d);
        }

        /// <summary>
        /// Configurable form of the default segment rule, using BakeConfig's
        /// SegmentPeriodDivisor / MinSegmentSeconds / MaxSegmentSeconds. Existing scenes keep
        /// the historical defaults (4, 2 days, 64 days) through the one-argument overload;
        /// real-solar-system systems with sub-2-day satellites lower MinSegmentSeconds
        /// (e.g. 0.05 day) so a fast moon's period/4 segment is not clamped above its period.
        /// </summary>
        public static double DefaultSegmentLengthSeconds(OrbitingBody body, BakeConfig config)
        {
            if (config == null)
            {
                return DefaultSegmentLengthSeconds(body);
            }

            return DefaultSegmentLengthSeconds(body, config.SegmentPeriodDivisor, config.MinSegmentSeconds, config.MaxSegmentSeconds);
        }

        private static double DefaultSegmentLengthSeconds(OrbitingBody body, double divisor, double minSeconds, double maxSeconds)
        {
            double best = double.PositiveInfinity;
            AccumulatePeriod(body, ref best);
            for (int i = 0; i < body.Children.Count; i++)
            {
                AccumulateSubtreePeriods(body.Children[i], ref best);
            }

            if (double.IsPositiveInfinity(best))
            {
                return 32d * 86400d;
            }

            double seg = best / divisor;
            if (seg < minSeconds)
            {
                seg = minSeconds;
            }

            if (seg > maxSeconds)
            {
                seg = maxSeconds;
            }

            return seg;
        }

        private static void AccumulateSubtreePeriods(OrbitingBody body, ref double best)
        {
            AccumulatePeriod(body, ref best);
            for (int i = 0; i < body.Children.Count; i++)
            {
                AccumulateSubtreePeriods(body.Children[i], ref best);
            }
        }

        private static void AccumulatePeriod(OrbitingBody body, ref double best)
        {
            if (body.Parent == null)
            {
                return;
            }

            double a = body.SemiMajorAxis;
            if (a <= 0d)
            {
                return;
            }

            double mu = body.Parent.ResolveStandardGravitationalParameter() + body.ResolveSubtreeStandardGravitationalParameter();
            if (mu <= 0d)
            {
                return;
            }

            double period = 2d * Math.PI * Math.Sqrt(a * a * a / mu);
            if (period > 0d && period < best)
            {
                best = period;
            }
        }

        public static void BakeAndAttach(
            StarSystem sys,
            double spanYears,
            double stepSeconds,
            int degree,
            Func<OrbitingBody, double> segmentLengthFor)
        {
            if (segmentLengthFor == null)
            {
                segmentLengthFor = DefaultSegmentLengthSeconds;
            }

            var baked = Bake(sys, spanYears, stepSeconds, degree, segmentLengthFor);
            foreach (var kv in baked)
            {
                kv.Key.Baked = kv.Value;
            }

            sys.InvalidatePositionCache();
        }

        /// <summary>Legacy signature: step and degree via BakeConfig.</summary>
        public static Dictionary<OrbitingBody, BakedEphemeris> Bake(
            StarSystem sys,
            double spanYears,
            double stepSeconds,
            int degree,
            Func<OrbitingBody, double> segmentLengthFor)
        {
            var config = new BakeConfig { Degree = degree, MaxStepSeconds = stepSeconds };
            return Bake(sys, spanYears, config, segmentLengthFor, null, null);
        }

        /// <summary>
        /// Bake into memory (all coefficients in RAM — for tests and small spans).
        /// For 1024-year spans use BakeToFiles: same engine, but segments are
        /// streamed to file and peak RAM is O(1) per body.
        /// </summary>
        public static Dictionary<OrbitingBody, BakedEphemeris> Bake(
            StarSystem sys,
            double spanYears,
            BakeConfig config,
            Func<OrbitingBody, double> segmentLengthFor = null,
            Action<double> progress = null,
            Func<bool> cancelled = null)
        {
            if (segmentLengthFor == null)
            {
                segmentLengthFor = DefaultSegmentLengthSeconds;
            }

            var memory = new MemorySink();
            RunBake(sys, spanYears, config, segmentLengthFor, memory, progress, cancelled);
            return memory.Result;
        }

        /// <summary>
        /// B1: streaming bake to files (one file per body + manifest).
        /// A segment is written to the FileStream as soon as it is ready — only the
        /// current segment's node buffer is in RAM. Returned BakedEphemeris instances
        /// reference files (FilePath) without Coeffs; RAM is bounded by
        /// WindowSegments regardless of span length.
        /// compress=true — files in BG2 containers: coefficient quantization with the
        /// config.QuantBudgetMeters error budget (position guarantee &lt;= budget/2),
        /// then zigzag-varint + gzip. Typical compression 2-4× vs BE1.
        /// </summary>
        public static Dictionary<OrbitingBody, BakedEphemeris> BakeToFiles(
            StarSystem sys,
            string directory,
            double spanYears,
            BakeConfig config,
            Func<OrbitingBody, double> segmentLengthFor = null,
            Action<double> progress = null,
            Func<bool> cancelled = null,
            bool compress = false)
        {
            if (segmentLengthFor == null)
            {
                segmentLengthFor = DefaultSegmentLengthSeconds;
            }

            Directory.CreateDirectory(directory);
            using (var sink = new FileSink(sys, directory, compress, config.QuantBudgetMeters))
            {
                RunBake(sys, spanYears, config, segmentLengthFor, sink, progress, cancelled);
                return sink.Result;
            }
        }

        /// <summary>
        /// B4: estimates bake file sizes without integration (instant).
        /// Key = body, value = its file bytes (header + segments).
        /// Exact for plain BE1 files. For BG2 this is an upper bound:
        /// the actual size is ~2.5-4× smaller (quantization+varint+gzip),
        /// since varint segment length is data-dependent.
        /// </summary>
        public static Dictionary<OrbitingBody, long> EstimateBakeBytes(
            StarSystem sys,
            double spanYears,
            BakeConfig config,
            Func<OrbitingBody, double> segmentLengthFor = null)
        {
            if (segmentLengthFor == null)
            {
                segmentLengthFor = DefaultSegmentLengthSeconds;
            }

            config.Validate();
            double spanSeconds = spanYears * YearSeconds;
            ValidateBakeable(sys, spanSeconds, config, segmentLengthFor);
            var result = new Dictionary<OrbitingBody, long>();
            int stride = BakedEphemeris.AxisStride(config.Degree);
            foreach (OrbitingBody body in sys.AllBodies)
            {
                if (body.Parent == null)
                {
                    continue;
                }

                double spanSecondsLocal = spanSeconds;
                double segLen = AdjustedSegmentLength(spanSecondsLocal, segmentLengthFor(body));
                int segCount = (int)Math.Ceiling(spanSecondsLocal / segLen);
                result[body] = 27L + ContinuationBytesTotal + ((long)segCount * stride * 8L);
            }

            return result;
        }

        private const double YearSeconds = 365d * 86400d;

        /// <summary>BE2/BG3 tail: 6 doubles of the Keplerian continuation.</summary>
        private const long ContinuationBytesTotal = 48L;

        // ════════════════════════════════════════════════════════════════════
        // Core: global n-body DOP853, samples at the Chebyshev-Lobatto nodes of
        // each segment, coefficients by direct transform (DCT-III), JPL DE-style.
        // ════════════════════════════════════════════════════════════════════

        private interface ISegmentSink
        {
            void RegisterLayout(int bodyIndex, OrbitingBody body, double segLen, int segCount, int degree);

            void WriteSegment(int bodyIndex, int segIndex, double[] coeffs);

            /// <summary>Body Keplerian continuation: [a, e, i°, Ω°, ω°, M0°] — angles in DEGREES (as in OrbitalElements), not radians.</summary>
            void WriteContinuation(int bodyIndex, double[] elements);
        }

        private sealed class MemorySink : ISegmentSink
        {
            internal double[][] Coeffs;
            private readonly List<OrbitingBody> bakedBodies = new List<OrbitingBody>();
            private readonly List<int> segCounts = new List<int>();
            private readonly List<double> segLens = new List<double>();
            private readonly List<int> degrees = new List<int>();
            private int stride;

            public void RegisterLayout(int bodyIndex, OrbitingBody body, double segLen, int segCount, int degree)
            {
                stride = BakedEphemeris.AxisStride(degree);
                bakedBodies.Add(body);
                segCounts.Add(segCount);
                segLens.Add(segLen);
                degrees.Add(degree);
                continuations = new double[bakedBodies.Count][];
                Coeffs = new double[bakedBodies.Count][];
                for (int i = 0; i < bakedBodies.Count; i++)
                {
                    Coeffs[i] = new double[segCounts[i] * stride];
                }
            }

            public void WriteSegment(int bodyIndex, int segIndex, double[] coeffs)
            {
                Array.Copy(coeffs, 0, Coeffs[bodyIndex], segIndex * stride, stride);
            }

            public void WriteContinuation(int bodyIndex, double[] elements)
            {
                continuations[bodyIndex] = (double[])elements.Clone();
            }

            private double[][] continuations;

            public Dictionary<OrbitingBody, BakedEphemeris> Result
            {
                get
                {
                    var result = new Dictionary<OrbitingBody, BakedEphemeris>();
                    for (int i = 0; i < bakedBodies.Count; i++)
                    {
                        result[bakedBodies[i]] = new BakedEphemeris
                        {
                            T0Seconds = 0d,
                            SegmentLengthSeconds = segLens[i],
                            Degree = degrees[i],
                            SegmentCount = segCounts[i],
                            Coeffs = Coeffs[i],
                            Continuation = continuations != null ? continuations[i] : null
                        };
                    }

                    return result;
                }
            }
        }

        private sealed class FileSink : ISegmentSink, IDisposable
        {
            private readonly List<OrbitingBody> bakedBodies = new List<OrbitingBody>();
            private readonly List<Stream> streams = new List<Stream>();
            private readonly List<FileStream> files = new List<FileStream>();
            private readonly List<string> paths = new List<string>();
            private readonly Dictionary<OrbitingBody, BakedEphemeris> result = new Dictionary<OrbitingBody, BakedEphemeris>();
            private byte[] writeBuf;
            private readonly bool compress;
            private double quantBudget;
            private int v2Stride;
            private double[][] continuations;

            internal FileSink(StarSystem sys, string directory, bool compress, double quantBudgetMeters)
            {
                this.compress = compress;
                quantBudget = quantBudgetMeters;
                var used = new HashSet<string>();
                var manifest = new StringBuilder();
                foreach (OrbitingBody body in sys.AllBodies)
                {
                    if (body.Parent == null)
                    {
                        continue;
                    }

                    // File name matches ExportFiles (same Sanitize) so AttachFiles
                    // can read the baked files without reconfiguration. Format:
                    // BE2 (plain) / BG3 (gzip+quantized); the 48 B continuation
                    // goes to the tail in Dispose, after gzip is closed.
                    string file = Sanitize(body.Name, used) + ".bin";
                    string path = Path.Combine(directory, file);
                    FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                    Stream stream = fs;
                    if (compress)
                    {
                        // BG3: magic outside gzip, payload = [27-byte header][varint segments].
                        // leaveOpen: gzip Dispose would close the underlying FileStream,
                        // but the continuation tail is appended after that.
                        fs.WriteByte(66);
                        fs.WriteByte(71);
                        fs.WriteByte(51);
                        stream = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.Optimal, true);
                    }
                    // Plain (BE2): no outer magic — the magic sits inside the 27-byte
                    // header (RegisterLayout writes "BE2"), as in WritePayload.

                    files.Add(fs);
                    streams.Add(stream);
                    paths.Add(path);
                    bakedBodies.Add(body);
                    manifest.Append(body.Name);
                    manifest.Append('\t');
                    manifest.Append(file);
                    manifest.Append('\n');
                }

                File.WriteAllText(Path.Combine(directory, "manifest.txt"), manifest.ToString());
            }

            public void RegisterLayout(int bodyIndex, OrbitingBody body, double segLen, int segCount, int degree)
            {
                int stride = BakedEphemeris.AxisStride(degree);
                v2Stride = stride;
                writeBuf = compress ? new byte[6 + (stride * 10)] : new byte[stride * 8];
                continuations = new double[bakedBodies.Count][];
                byte[] head = new byte[27];
                head[0] = (byte)66;
                // Inner header magic: BG3/BG2 carry a "BE1" payload header
                // (legacy BG1 convention), plain BE2 carries "BE2" (no outer magic).
                head[1] = (byte)69;
                head[2] = compress ? (byte)49 : (byte)50;
                BakedEphemeris.WriteInt32(head, 3, degree);
                BakedEphemeris.WriteInt32(head, 7, segCount);
                BakedEphemeris.WriteFloat64(head, 11, 0d);
                BakedEphemeris.WriteFloat64(head, 19, segLen);
                streams[bodyIndex].Write(head, 0, head.Length);

                result[bakedBodies[bodyIndex]] = new BakedEphemeris
                {
                    T0Seconds = 0d,
                    SegmentLengthSeconds = segLen,
                    Degree = degree,
                    SegmentCount = segCount,
                    FilePath = paths[bodyIndex],
                    Compressed = compress,
                    Quantized = compress,
                    HasContinuationBlock = true
                };
            }

            public void WriteContinuation(int bodyIndex, double[] elements)
            {
                continuations[bodyIndex] = (double[])elements.Clone();
                // Returned BakedEphemeris instances reference the file: the continuation
                // is already written to the tail, and is needed in memory too (until the file is opened).
                result[bakedBodies[bodyIndex]].Continuation = continuations[bodyIndex];
            }

            public void WriteSegment(int bodyIndex, int segIndex, double[] coeffs)
            {
                if (compress)
                {
                    // BG2: error-budget quantization + zigzag-varint.
                    int n = BakedEphemeris.EncodeSegmentV2(coeffs, v2Stride, quantBudget, writeBuf);
                    streams[bodyIndex].Write(writeBuf, 0, n);
                    return;
                }

                for (int i = 0; i < coeffs.Length; i++)
                {
                    BakedEphemeris.WriteFloat64(writeBuf, i * 8, coeffs[i]);
                }

                streams[bodyIndex].Write(writeBuf, 0, writeBuf.Length);
            }

            public Dictionary<OrbitingBody, BakedEphemeris> Result => result;

            public void Dispose()
            {
                for (int i = 0; i < streams.Count; i++)
                {
                    Stream s = streams[i];
                    if (s is System.IO.Compression.GZipStream)
                    {
                        s.Dispose(); // gzip must close before the tail can be appended
                    }
                }

                // The continuation block goes to the tail of each file (outside compression):
                // OpenFile seeks to it from the end without unpacking the segments.
                for (int i = 0; i < files.Count; i++)
                {
                    byte[] tail = new byte[BakedEphemeris.ContinuationBytes];
                    for (int j = 0; j < 6; j++)
                    {
                        BakedEphemeris.WriteFloat64(tail, j * 8,
                            continuations != null && continuations[i] != null ? continuations[i][j] : double.NaN);
                    }

                    files[i].Write(tail, 0, tail.Length);
                    files[i].Dispose();
                }

                streams.Clear();
                files.Clear();
            }
        }

        private static double AdjustedSegmentLength(double spanSeconds, double requested)
        {
            int segCount = (int)Math.Ceiling(spanSeconds / requested);
            return spanSeconds / segCount;
        }

        /// <summary>
        /// Bakeability validation: the delivered segment must be shorter than the
        /// fastest orbit period in the body's subtree. Otherwise the curve wraps the
        /// orbit many times and the 13-node Chebyshev interpolant aliases into SILENT
        /// garbage. The restriction cascades upward: a moon's ripple sits in the
        /// planet's rail, so ancestors of an unbakeable body are unbakeable too.
        /// Throws loudly with the list of offenders.
        /// </summary>
        private static void ValidateBakeable(
            StarSystem sys,
            double spanSeconds,
            BakeConfig config,
            Func<OrbitingBody, double> segmentLengthFor)
        {
            var bodies = sys.AllBodies;
            int n = bodies.Count;
            var index = new Dictionary<OrbitingBody, int>(n);
            for (int i = 0; i < n; i++)
            {
                index[bodies[i]] = i;
            }

            bool[] unbakeable = new bool[n];
            var names = new List<string>();
            for (int i = n - 1; i >= 0; i--) // children first: cascade upward
            {
                OrbitingBody body = bodies[i];
                if (body.Parent == null)
                {
                    continue;
                }

                double subtreeMin = SubtreeMinPeriodSeconds(body);
                double delivered = AdjustedSegmentLength(spanSeconds, segmentLengthFor(body));
                bool own = !double.IsPositiveInfinity(subtreeMin) && delivered > subtreeMin * (1d + 1e-9d);
                bool childBad = false;
                foreach (OrbitingBody child in body.Children)
                {
                    if (index.TryGetValue(child, out int c) && unbakeable[c])
                    {
                        childBad = true;
                        break;
                    }
                }

                if (own || childBad)
                {
                    unbakeable[i] = true;
                    names.Add(body.Name + (own
                        ? " (период поддерева " + (subtreeMin / 3600.0).ToString("F1") + "ч, сегмент " + (delivered / 3600.0).ToString("F1") + "ч — " + (delivered / subtreeMin).ToString("F1") + " витков орбиты на сегмент)"
                        : " (несёт рябь быстрого потомка)"));
                }
            }

            if (names.Count > 0)
            {
                throw new InvalidOperationException(
                    "Выпечка невозможна: " + names.Count + " тел(а) с более чем одним витком орбиты на сегмент — " +
                    string.Join("; ", names) +
                    ". Решения: раздвинуть быструю луну, уменьшить минимум сегмента в правиле, или оставить тело на кеплеровых рельсах без выпечки.");
            }
        }

        /// <summary>Minimum orbital period of the body and all descendants (s).</summary>
        private static double SubtreeMinPeriodSeconds(OrbitingBody body)
        {
            double best = double.PositiveInfinity;
            AccumulatePeriod(body, ref best);
            for (int i = 0; i < body.Children.Count; i++)
            {
                AccumulateSubtreePeriods(body.Children[i], ref best);
            }

            return best;
        }

        /// <summary>
        /// Bake engine. Bodies are integrated with a global n-body DOP853; the substep is
        /// capped by the phase-error budget of the fastest orbit; samples land exactly
        /// on the Chebyshev-Lobatto nodes of each segment; when the nodes are full, the
        /// DCT produces coefficients and the sink writes them. No allocations in the hot loop.
        /// </summary>
        private static void RunBake(
            StarSystem sys,
            double spanYears,
            BakeConfig config,
            Func<OrbitingBody, double> segmentLengthFor,
            ISegmentSink sink,
            Action<double> progress,
            Func<bool> cancelled)
        {
            if (sys == null)
            {
                throw new ArgumentNullException("sys");
            }

            if (segmentLengthFor == null)
            {
                throw new ArgumentNullException("segmentLengthFor");
            }

            config.Validate();

            double span = spanYears * YearSeconds;
            ValidateBakeable(sys, span, config, segmentLengthFor);

            De441PerturberSet perturberSet = ResolvePerturberSet(sys, config.UseDe441Perturbers);

            if (config.UseUniformSteps)
            {
                RunBakeUniform(sys, span, config, segmentLengthFor, sink, progress, cancelled);
                return;
            }

            var bodies = sys.AllBodies;
            int n = bodies.Count; // main (visible) bodies
            int nPert = perturberSet != null ? perturberSet.Count : 0;
            int nTot = n + nPert;
            bool useExtendedMaterial = config.UseBodyOblateness || config.UseDe441Perturbers || config.UseEih1Pn;
            double g = PhysicsSolver.GravitationalConstant;
            double[] m = new double[nTot];
            double[] p = new double[3 * nTot];
            double[] v = new double[3 * nTot];
            for (int i = 0; i < n; i++)
            {
                bodies[i].EvaluateWorldState(0d, out Vector3d bp, out Vector3d bv);
                m[i] = bodies[i].ResolveStandardGravitationalParameter() / g;
                p[3 * i] = bp.X;
                p[3 * i + 1] = bp.Y;
                p[3 * i + 2] = bp.Z;
                v[3 * i] = bv.X;
                v[3 * i + 1] = bv.Y;
                v[3 * i + 2] = bv.Z;
            }

            // Hierarchy barycentric correction (leaf-first). The rails give each child's
            // offset relative to its parent (Jacobi: the child's subtree barycentre about
            // the parent). To make the n-body reproduce those SAME relative orbits, the
            // whole subtree (parent + all descendants) is shifted RIGIDLY so that its
            // barycentre lands on the rail position of the parent. Shifting only the
            // parent (as before) stretched every child's relative position and velocity
            // by (1 + m_child/m_parent): wrong periods, wrong start distance.
            // Child offsets are taken from the untouched rail copies, so a child's own
            // earlier (leaf-first) shift does not leak into its parent's balance.
            double[] railP = (double[])p.Clone();
            double[] railV = (double[])v.Clone();
            for (int i = n - 1; i >= 0; i--)
            {
                var b = bodies[i];
                if (b.Children.Count == 0 || m[i] <= 0d)
                {
                    continue;
                }

                double mSub = m[i];
                double sx = 0d;
                double sy = 0d;
                double sz = 0d;
                double svx = 0d;
                double svy = 0d;
                double svz = 0d;
                for (int j = 0; j < b.Children.Count; j++)
                {
                    int c = IndexOf(bodies, n, b.Children[j]);
                    if (c < 0)
                    {
                        continue;
                    }

                    double mc = SubtreeMass(bodies, m, n, c);
                    mSub += mc;
                    sx += mc * (railP[3 * c] - railP[3 * i]);
                    sy += mc * (railP[3 * c + 1] - railP[3 * i + 1]);
                    sz += mc * (railP[3 * c + 2] - railP[3 * i + 2]);
                    svx += mc * (railV[3 * c] - railV[3 * i]);
                    svy += mc * (railV[3 * c + 1] - railV[3 * i + 1]);
                    svz += mc * (railV[3 * c + 2] - railV[3 * i + 2]);
                }

                ShiftSubtree(bodies, n, i, p, v, -sx / mSub, -sy / mSub, -sz / mSub, -svx / mSub, -svy / mSub, -svz / mSub);
            }

            // Hidden DE441 perturbers are already in the same barycentric ecliptic J2000
            // frame as the corrected main bodies (Horizons 500@0). They exist only in the
            // force state, never in AllBodies / the display / the baked files.
            if (nPert > 0)
            {
                for (int k = 0; k < nPert; k++)
                {
                    int idx = n + k;
                    m[idx] = perturberSet.GmM3S2[k] / g;
                    p[3 * idx] = perturberSet.Positions[3 * k];
                    p[3 * idx + 1] = perturberSet.Positions[3 * k + 1];
                    p[3 * idx + 2] = perturberSet.Positions[3 * k + 2];
                    v[3 * idx] = perturberSet.Velocities[3 * k];
                    v[3 * idx + 1] = perturberSet.Velocities[3 * k + 1];
                    v[3 * idx + 2] = perturberSet.Velocities[3 * k + 2];
                }
            }

            int[] parentIdx = new int[nTot];
            for (int i = 0; i < n; i++)
            {
                parentIdx[i] = -1;
                if (bodies[i].Parent != null)
                {
                    parentIdx[i] = IndexOf(bodies, n, bodies[i].Parent);
                }
            }

            // Perturbers use the root as their RKN error-control reference only; they are
            // not integrated into the Chebyshev output.
            for (int k = n; k < nTot; k++)
            {
                parentIdx[k] = 0;
            }

            // Substep cap from the fastest period (n·h &lt;= PhasePerStep), not a hard
            // constant: systems without fast moons bake proportionally faster.
            double dtMax = config.MaxStepSeconds;
            double phaseStepMax = double.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (parentIdx[i] < 0)
                {
                    continue;
                }

                double a = bodies[i].SemiMajorAxis;
                if (a <= 0d)
                {
                    continue;
                }

                double muLocal = bodies[parentIdx[i]].ResolveStandardGravitationalParameter()
                    + bodies[i].ResolveSubtreeStandardGravitationalParameter();
                if (muLocal <= 0d)
                {
                    continue;
                }

                double period = 2d * Math.PI * Math.Sqrt(a * a * a / muLocal);
                if (period > 0d)
                {
                    double phaseStep = period * config.PhasePerStep / (2d * Math.PI);
                    if (phaseStep < dtMax)
                    {
                        dtMax = phaseStep;
                    }

                    if (phaseStep < phaseStepMax)
                    {
                        phaseStepMax = phaseStep;
                    }
                }
            }

            // MaxStepSeconds is documented as the absolute DOP853 substep cap
            // (BakeConfig comment). RKN12 is adaptive: its step is controlled by
            // rtol (§6.5) and bounded by the METHOD-AGNOSTIC phase budget
            // PhasePerStep, not by the DOP853 900-s cap. Keeping the 900-s cap
            // here would make the §8.4 speed gate unreachable by construction
            // (16 stages vs 12 at the same h).
            double rknMaxStep = double.IsPositiveInfinity(phaseStepMax)
                ? config.MaxStepSeconds
                : phaseStepMax;

            // Segments/nodes per body.
            int bakedCount = 0;
            int[] bodySlot = new int[n]; // index into the baker's arrays (root excluded)
            var bakedBodies = new List<OrbitingBody>();
            var segLen = new List<double>();
            var segCount = new List<int>();
            var nodeOffsets = new List<double[]>(); // L·(1−cos(kπ/N))/2, k=0..N
            var sampleBuf = new List<double[]>();   // 3·(N+1)
            var fill = new List<int>();
            var curSeg = new List<int>();
            var nextNode = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (parentIdx[i] < 0)
                {
                    continue;
                }

                double requested = segmentLengthFor(bodies[i]);
                double len = AdjustedSegmentLength(span, requested);
                int count = (int)Math.Ceiling(span / len);
                int degree = config.Degree;
                var offs = new double[degree + 1];
                for (int k = 0; k <= degree; k++)
                {
                    offs[k] = len * (1d - Math.Cos(k * Math.PI / degree)) * 0.5d;
                }

                bodySlot[i] = bakedCount;
                bakedBodies.Add(bodies[i]);
                segLen.Add(len);
                segCount.Add(count);
                nodeOffsets.Add(offs);
                sampleBuf.Add(new double[3 * (degree + 1)]);
                fill.Add(0);
                curSeg.Add(0);
                nextNode.Add(0);
                bakedCount++;
            }

            for (int s = 0; s < bakedCount; s++)
            {
                sink.RegisterLayout(s, bakedBodies[s], segLen[s], segCount[s], config.Degree);
            }

            double maxEnd = 0d;
            for (int s = 0; s < bakedCount; s++)
            {
                double end = segCount[s] * segLen[s];
                if (end > maxEnd)
                {
                    maxEnd = end;
                }
            }

            // DCT cosine table (built once per degree).
            int degreeN = config.Degree;
            var cosTable = new double[degreeN + 1, degreeN + 1];
            for (int j = 0; j <= degreeN; j++)
            {
                for (int k = 0; k <= degreeN; k++)
                {
                    cosTable[j, k] = Math.Cos(j * k * Math.PI / degreeN);
                }
            }

        int dim = 3 * nTot;
        var stageP = new double[12][];
        var stageV = new double[12][];
        for (int s = 0; s < 12; s++)
        {
            stageP[s] = new double[dim];
            stageV[s] = new double[dim];
        }
        var tp = new double[dim];
        var tv = new double[dim];
        var coeffs = new double[BakedEphemeris.AxisStride(degreeN)];

        // Parallel Accel pays off only for large n: scheduler overhead exceeds the
        // work for small systems, hence the threshold of 64 (small systems stay
        // strictly sequential, with the same summation order). For large n a
        // persistent spin-worker pool replaces a per-stage Parallel.For: the
        // arithmetic per row is identical (same j order, same expression), only
        // the dispatch overhead disappears (Gravity Stand: 100 bodies).
        AccelPool accelPool = null;
        ExtendedAccelPool extPool = null;
        ForceModel forceModel = null;
        if (useExtendedMaterial)
        {
            forceModel = BuildForceModel(bodies, m, g, n, nTot, config.Solar1Pn, config.UseEih1Pn, config.UseBodyOblateness, perturberSet);
            extPool = nTot >= ParallelAccelBodies ? new ExtendedAccelPool(nTot, forceModel) : null;
        }
        else
        {
            accelPool = n >= ParallelAccelBodies ? new AccelPool(n) : null;
        }

        bool solar1Pn = config.Solar1Pn;
        // RKN12(10) branch: the stepper is created once per bake; its callback calls
        // the SAME Accel (same physics, same summation order), and its buffers are
        // allocated once. The DOP853 branch never touches any of this.
        Rkn1210Stepper rknStepper = null;
        double[] rknPNew = null;
        double[] rknVNew = null;
        double rknHAdaptive = rknMaxStep;
        int rknRejects = 0;
        if (config.Integrator == BakeIntegrator.Rkn1210Adaptive)
        {
            rknStepper = new Rkn1210Stepper(
                nTot,
                parentIdx,
                Rkn12RelativeTolerance,
                Rkn12AbsolutePositionTolerance,
                Rkn12AbsoluteVelocityTolerance,
                delegate (double attemptTime, double[] attemptPositions, double[] attemptAccelerations)
                {
                    if (useExtendedMaterial)
                    {
                        AccelExtended(attemptPositions, null, attemptAccelerations, forceModel, extPool);
                    }
                    else
                    {
                        Accel(attemptPositions, null, attemptAccelerations, m, g, n, accelPool, false);
                    }
                });
            rknPNew = new double[dim];
            rknVNew = new double[dim];
            rknStepper.Begin(0d, p, v);
        }

            double t = 0d;
            double nextProgress = 0d;
            try
            {
            while (t < maxEnd - 1e-9d)
            {
                if (cancelled != null && cancelled())
                {
                    throw new OperationCanceledException("Выпечка эфемерид отменена.");
                }

                // Nearest node across all bodies.
                double nextT = double.PositiveInfinity;
                for (int i = 0; i < n; i++)
                {
                    if (parentIdx[i] < 0)
                    {
                        continue;
                    }

                    int slot = bodySlot[i];
                    if (curSeg[slot] < segCount[slot])
                    {
                        double nodeT = curSeg[slot] * segLen[slot] + nodeOffsets[slot][nextNode[slot]];
                        if (nodeT < nextT)
                        {
                            nextT = nodeT;
                        }
                    }
                }

                // Termination is ALL BODIES DONE, not "t reached maxEnd": the last
                // node can sit a couple of ulps below maxEnd−1e-9 due to rounding,
                // and the inner loop would then march forever with nextT=+Inf.
                if (nextT == double.PositiveInfinity)
                {
                    break;
                }

                if (config.Integrator == BakeIntegrator.Dop853Fixed)
                {
                    // Substeps up to the node: the last one lands exactly on nextT (no drift).
                    // Integrator — DOP853: its secular energy drift at h=900 is negligible
                    // relative to the required accuracy over the baked span.
                    while (t < nextT - 1e-9d)
                    {
                        double h = Math.Min(dtMax, nextT - t);
                        Array.Copy(v, stageP[0], dim);
                        if (useExtendedMaterial)
                        {
                            AccelExtended(p, v, stageV[0], forceModel, extPool);
                        }
                        else
                        {
                            Accel(p, v, stageV[0], m, g, n, accelPool, solar1Pn);
                        }

                        for (int s = 1; s < 12; s++)
                        {
                            Array.Copy(p, tp, dim);
                            Array.Copy(v, tv, dim);
                            double[] row = DOP853Coefficients.A[s];
                            for (int j = 0; j < s; j++)
                            {
                                double a = row[j];
                                if (a == 0d)
                                {
                                    continue;
                                }
                                double ha = h * a;
                                double[] kp = stageP[j];
                                double[] kv = stageV[j];
                                for (int i = 0; i < dim; i++)
                                {
                                    tp[i] += ha * kp[i];
                                    tv[i] += ha * kv[i];
                                }
                            }
                            if (useExtendedMaterial)
                            {
                                AccelExtended(tp, tv, stageV[s], forceModel, extPool);
                            }
                            else
                            {
                                Accel(tp, tv, stageV[s], m, g, n, accelPool, solar1Pn);
                            }
                            Array.Copy(tv, stageP[s], dim);
                        }
                        for (int i = 0; i < dim; i++)
                        {
                            double dp = 0d;
                            double dv = 0d;
                            for (int s = 0; s < 12; s++)
                            {
                                dp += DOP853Coefficients.B[s] * stageP[s][i];
                                dv += DOP853Coefficients.B[s] * stageV[s][i];
                            }
                            p[i] += h * dp;
                            v[i] += h * dv;
                        }
                        t += h;
                    }
                }
                else
                {
                    // RKN12(10): adaptive step, node forcing (§6.4). hAdaptive survives
                    // between nodes; a clipped step must not shrink it. Rejections never
                    // cross nextT; an accept at the node assigns nextT exactly.
                    //
                    // The physical time of the state is the exact sum of the accepted h
                    // values. Plain t += h accumulates a 0.5 s bias over 10^5-10^6 steps
                    // (measured: 0.5006 s over 642k steps at 1024 y), which at 30 km/s
                    // looks like kilometres even though the state itself is accurate.
                    // Kahan-compensate the time base; the node label is still assigned
                    // bitwise-equal nextT.
                    double rknTime = t;
                    double rknTimeComp = 0d;
                    while (t < nextT)
                    {
                        double currentTime = rknTime - rknTimeComp;
                        double remaining = nextT - currentTime;
                        if (!(remaining > 0d))
                        {
                            break;
                        }

                        double hTry = Math.Min(rknHAdaptive, rknMaxStep);
                        bool clipped = hTry * 1.01d >= remaining;
                        if (clipped)
                        {
                            hTry = remaining;
                        }

                        double errorNorm = rknStepper.TryStep(currentTime, hTry, p, v, rknPNew, rknVNew);
                        if (errorNorm <= 1d)
                        {
                            double tNew = clipped ? nextT : currentTime + hTry;
                            rknStepper.Accept(tNew, rknPNew, rknVNew);
                            Array.Copy(rknPNew, p, dim);
                            Array.Copy(rknVNew, v, dim);

                            double y = hTry - rknTimeComp;
                            double tComp = rknTime + y;
                            rknTimeComp = (tComp - rknTime) - y;
                            rknTime = tComp;
                            t = clipped ? nextT : rknTime;
                            if (clipped)
                            {
                                rknTime = nextT;
                                rknTimeComp = 0d;
                            }

                            rknRejects = 0;

                            double factor = Math.Min(5d, Math.Max(0.2d,
                                0.9d * Math.Pow(Math.Max(errorNorm, 1e-10d), -1d / 11d)));
                            double hNew = Math.Min(hTry * factor, rknMaxStep);
                            if (clipped)
                            {
                                hNew = Math.Max(hNew, Math.Min(rknHAdaptive, rknMaxStep));
                            }

                            rknHAdaptive = hNew;
                        }
                        else
                        {
                            rknRejects++;
                            double factor = Math.Min(0.9d, Math.Max(0.1d,
                                0.9d * Math.Pow(errorNorm, -1d / 11d)));
                            rknHAdaptive = hTry * factor;
                            if (rknHAdaptive < Rkn12MinStepSeconds || rknRejects > Rkn12MaxConsecutiveRejects)
                            {
                                throw new InvalidOperationException(
                                    "RKN12(10): шаг не проходит допуск на пределе: t=" +
                                    currentTime.ToString("R", CultureInfo.InvariantCulture) +
                                    " s, h=" + hTry.ToString("R", CultureInfo.InvariantCulture) +
                                    " s, errorNorm=" + errorNorm.ToString("E6", CultureInfo.InvariantCulture) +
                                    ", body=" + rknStepper.LastErrorBody +
                                    ", rejects=" + rknRejects +
                                    ", floor=" + Rkn12MinStepSeconds.ToString("R", CultureInfo.InvariantCulture) + " s.");
                            }
                        }
                    }
                }

                t = nextT; // exact landing: samples are taken at the nodes, not "almost at" them

                // Sample all bodies whose node is due.
                for (int i = 0; i < n; i++)
                {
                    if (parentIdx[i] < 0)
                    {
                        continue;
                    }

                    int slot = bodySlot[i];
                    if (curSeg[slot] >= segCount[slot])
                    {
                        continue;
                    }

                    double nodeT = curSeg[slot] * segLen[slot] + nodeOffsets[slot][nextNode[slot]];
                    if (Math.Abs(nodeT - t) > 1e-6d + 1e-12d * t)
                    {
                        continue;
                    }

                    double[] buf = sampleBuf[slot];
                    int o = 3 * nextNode[slot];
                    buf[o] = p[3 * i] - p[3 * parentIdx[i]];
                    buf[o + 1] = p[3 * i + 1] - p[3 * parentIdx[i] + 1];
                    buf[o + 2] = p[3 * i + 2] - p[3 * parentIdx[i] + 2];
                    nextNode[slot]++;

                    if (nextNode[slot] > degreeN)
                    {
                        FitSegmentChebyshev(buf, degreeN, cosTable, coeffs);
                        sink.WriteSegment(slot, curSeg[slot], coeffs);
                        curSeg[slot]++;
                        nextNode[slot] = 0;
                    }
                }

                if (progress != null && t >= nextProgress)
                {
                    progress(Math.Min(1d, t / maxEnd));
                    // 0.1% steps: a 60-year bake takes ~15 min, so 1% steps froze the
                    // percentage for ~9 s at a time and looked like a stalled job.
                    nextProgress = t + maxEnd * 0.001d;
                }
            }
            }
            finally
            {
                if (accelPool != null)
                {
                    accelPool.Dispose();
                }

                if (extPool != null)
                {
                    extPool.Dispose();
                }
            }

            // Keplerian continuation: final integration states (each body reached its
            // EndSeconds within fp) are captured as elements relative to the parent —
            // the same frame as the rails. Past the rail's end the body flies this
            // Keplerian orbit; the seam is seamless by construction.
            var finalRel = new double[6];
            for (int i = 0; i < n; i++)
            {
                int parent = parentIdx[i];
                if (parent < 0)
                {
                    continue;
                }

                double muLocal = g * (m[parent] + SubtreeMass(bodies, m, n, i));
                finalRel[0] = p[3 * i] - p[3 * parent];
                finalRel[1] = p[(3 * i) + 1] - p[(3 * parent) + 1];
                finalRel[2] = p[(3 * i) + 2] - p[(3 * parent) + 2];
                finalRel[3] = v[3 * i] - v[3 * parent];
                finalRel[4] = v[(3 * i) + 1] - v[(3 * parent) + 1];
                finalRel[5] = v[(3 * i) + 2] - v[(3 * parent) + 2];
                OrbitalElements el = OrbitalElements.FromState(
                    new Vector3d(finalRel[0], finalRel[1], finalRel[2]),
                    new Vector3d(finalRel[3], finalRel[4], finalRel[5]),
                    muLocal);
                var cont = new double[6];
                cont[0] = el.SemiMajorAxis;
                cont[1] = el.Eccentricity;
                cont[2] = el.InclinationDegrees;
                cont[3] = el.LongitudeOfAscendingNodeDegrees;
                cont[4] = el.ArgumentOfPeriapsisDegrees;
                cont[5] = el.MeanAnomalyDegrees;
                sink.WriteContinuation(bodySlot[i], cont);
            }
        }

        /// <summary>
        /// Gravity Stand fast bake: uniform DOP853 steps (no node clipping) and
        /// quintic Hermite sampling of every Lobatto node from (r, v, a) across the
        /// step. Same force model, DOP853 tableau and ISegmentSink output as RunBake.
        /// </summary>
        private static void RunBakeUniform(
            StarSystem sys,
            double span,
            BakeConfig config,
            Func<OrbitingBody, double> segmentLengthFor,
            ISegmentSink sink,
            Action<double> progress,
            Func<bool> cancelled)
        {
            var bodies = sys.AllBodies;
            int n = bodies.Count; // main (visible) bodies
            De441PerturberSet perturberSet = ResolvePerturberSet(sys, config.UseDe441Perturbers);
            int nPert = perturberSet != null ? perturberSet.Count : 0;
            int nTot = n + nPert;
            bool useExtendedMaterial = config.UseBodyOblateness || config.UseDe441Perturbers || config.UseEih1Pn;
            double g = PhysicsSolver.GravitationalConstant;
            double[] m = new double[nTot];
            double[] p = new double[3 * nTot];
            double[] v = new double[3 * nTot];
            for (int i = 0; i < n; i++)
            {
                bodies[i].EvaluateWorldState(0d, out Vector3d bp, out Vector3d bv);
                m[i] = bodies[i].ResolveStandardGravitationalParameter() / g;
                p[3 * i] = bp.X;
                p[3 * i + 1] = bp.Y;
                p[3 * i + 2] = bp.Z;
                v[3 * i] = bv.X;
                v[3 * i + 1] = bv.Y;
                v[3 * i + 2] = bv.Z;
            }

            // Same leaf-first rigid subtree barycentric correction as RunBake.
            double[] railP = (double[])p.Clone();
            double[] railV = (double[])v.Clone();
            for (int i = n - 1; i >= 0; i--)
            {
                var b = bodies[i];
                if (b.Children.Count == 0 || m[i] <= 0d)
                {
                    continue;
                }

                double mSub = m[i];
                double sx = 0d, sy = 0d, sz = 0d, svx = 0d, svy = 0d, svz = 0d;
                for (int j = 0; j < b.Children.Count; j++)
                {
                    int c = IndexOf(bodies, n, b.Children[j]);
                    if (c < 0)
                    {
                        continue;
                    }

                    double mc = SubtreeMass(bodies, m, n, c);
                    mSub += mc;
                    sx += mc * (railP[3 * c] - railP[3 * i]);
                    sy += mc * (railP[3 * c + 1] - railP[3 * i + 1]);
                    sz += mc * (railP[3 * c + 2] - railP[3 * i + 2]);
                    svx += mc * (railV[3 * c] - railV[3 * i]);
                    svy += mc * (railV[3 * c + 1] - railV[3 * i + 1]);
                    svz += mc * (railV[3 * c + 2] - railV[3 * i + 2]);
                }

                ShiftSubtree(bodies, n, i, p, v, -sx / mSub, -sy / mSub, -sz / mSub, -svx / mSub, -svy / mSub, -svz / mSub);
            }

            if (nPert > 0)
            {
                for (int k = 0; k < nPert; k++)
                {
                    int idx = n + k;
                    m[idx] = perturberSet.GmM3S2[k] / g;
                    p[3 * idx] = perturberSet.Positions[3 * k];
                    p[3 * idx + 1] = perturberSet.Positions[3 * k + 1];
                    p[3 * idx + 2] = perturberSet.Positions[3 * k + 2];
                    v[3 * idx] = perturberSet.Velocities[3 * k];
                    v[3 * idx + 1] = perturberSet.Velocities[3 * k + 1];
                    v[3 * idx + 2] = perturberSet.Velocities[3 * k + 2];
                }
            }

            int[] parentIdx = new int[nTot];
            for (int i = 0; i < n; i++)
            {
                parentIdx[i] = bodies[i].Parent == null ? -1 : IndexOf(bodies, n, bodies[i].Parent);
            }

            for (int k = n; k < nTot; k++)
            {
                parentIdx[k] = 0;
            }

            double dtMax = config.MaxStepSeconds;
            for (int i = 0; i < n; i++)
            {
                if (parentIdx[i] < 0)
                {
                    continue;
                }

                double a = bodies[i].SemiMajorAxis;
                if (a <= 0d)
                {
                    continue;
                }

                double muLocal = bodies[parentIdx[i]].ResolveStandardGravitationalParameter()
                    + bodies[i].ResolveSubtreeStandardGravitationalParameter();
                if (muLocal <= 0d)
                {
                    continue;
                }

                double period = 2d * Math.PI * Math.Sqrt(a * a * a / muLocal);
                if (period > 0d)
                {
                    double phaseStep = period * config.PhasePerStep / (2d * Math.PI);
                    if (phaseStep < dtMax)
                    {
                        dtMax = phaseStep;
                    }
                }
            }

            int bakedCount = 0;
            int[] bodySlot = new int[n];
            var bakedBodies = new List<OrbitingBody>();
            var segLen = new List<double>();
            var segCount = new List<int>();
            var nodeOffsets = new List<double[]>();
            var sampleBuf = new List<double[]>();
            var curSeg = new List<int>();
            var nextNode = new List<int>();
            int degree = config.Degree;
            for (int i = 0; i < n; i++)
            {
                if (parentIdx[i] < 0)
                {
                    continue;
                }

                double requested = segmentLengthFor(bodies[i]);
                double len = AdjustedSegmentLength(span, requested);
                int count = (int)Math.Ceiling(span / len);
                var offs = new double[degree + 1];
                for (int k = 0; k <= degree; k++)
                {
                    offs[k] = len * (1d - Math.Cos(k * Math.PI / degree)) * 0.5d;
                }

                bodySlot[i] = bakedCount;
                bakedBodies.Add(bodies[i]);
                segLen.Add(len);
                segCount.Add(count);
                nodeOffsets.Add(offs);
                sampleBuf.Add(new double[3 * (degree + 1)]);
                curSeg.Add(0);
                nextNode.Add(0);
                bakedCount++;
            }

            for (int s = 0; s < bakedCount; s++)
            {
                sink.RegisterLayout(s, bakedBodies[s], segLen[s], segCount[s], degree);
            }

            double maxEnd = 0d;
            for (int s = 0; s < bakedCount; s++)
            {
                double end = segCount[s] * segLen[s];
                if (end > maxEnd)
                {
                    maxEnd = end;
                }
            }

            var cosTable = new double[degree + 1, degree + 1];
            for (int j = 0; j <= degree; j++)
            {
                for (int k = 0; k <= degree; k++)
                {
                    cosTable[j, k] = Math.Cos(j * k * Math.PI / degree);
                }
            }

            int dim = 3 * nTot;
            var stageP = new double[12][];
            var stageV = new double[12][];
            for (int s = 0; s < 12; s++)
            {
                stageP[s] = new double[dim];
                stageV[s] = new double[dim];
            }

            var tp = new double[dim];
            var tv = new double[dim];
            var pNew = new double[dim];
            var vNew = new double[dim];
            var accStart = new double[dim];
            var accEnd = new double[dim];
            var prevP = new double[dim];
            var prevV = new double[dim];
            var coeffs = new double[BakedEphemeris.AxisStride(degree)];

            AccelPool accelPool = null;
            ExtendedAccelPool extPool = null;
            ForceModel forceModel = null;
            if (useExtendedMaterial)
            {
                forceModel = BuildForceModel(bodies, m, g, n, nTot, config.Solar1Pn, config.UseEih1Pn, config.UseBodyOblateness, perturberSet);
                extPool = nTot >= ParallelAccelBodies ? new ExtendedAccelPool(nTot, forceModel) : null;
            }
            else
            {
                accelPool = n >= ParallelAccelBodies ? new AccelPool(n) : null;
            }

            bool solar1Pn = config.Solar1Pn;
            try
            {
                if (useExtendedMaterial)
                {
                    AccelExtended(p, v, accStart, forceModel, extPool);
                }
                else
                {
                    Accel(p, v, accStart, m, g, n, accelPool, solar1Pn);
                }

                double t = 0d;
                double nextProgress = 0d;
                const double nodeTolerance = 1e-6d;
                while (t < maxEnd - 1e-9d)
                {
                    if (cancelled != null && cancelled())
                    {
                        throw new OperationCanceledException("Выпечка эфемерид отменена.");
                    }

                    double h = Math.Min(dtMax, maxEnd - t);
                    Array.Copy(p, prevP, dim);
                    Array.Copy(v, prevV, dim);
                    Array.Copy(v, stageP[0], dim);
                    Array.Copy(accStart, stageV[0], dim);
                    for (int s = 1; s < 12; s++)
                    {
                        Array.Copy(prevP, tp, dim);
                        Array.Copy(prevV, tv, dim);
                        double[] row = DOP853Coefficients.A[s];
                        for (int j = 0; j < s; j++)
                        {
                            double a = row[j];
                            if (a == 0d)
                            {
                                continue;
                            }

                            double ha = h * a;
                            double[] kp = stageP[j];
                            double[] kv = stageV[j];
                            for (int i = 0; i < dim; i++)
                            {
                                tp[i] += ha * kp[i];
                                tv[i] += ha * kv[i];
                            }
                        }

                        if (useExtendedMaterial)
                        {
                            AccelExtended(tp, tv, stageV[s], forceModel, extPool);
                        }
                        else
                        {
                            Accel(tp, tv, stageV[s], m, g, n, accelPool, solar1Pn);
                        }

                        Array.Copy(tv, stageP[s], dim);
                    }

                    for (int i = 0; i < dim; i++)
                    {
                        double dp = 0d;
                        double dv = 0d;
                        for (int s = 0; s < 12; s++)
                        {
                            dp += DOP853Coefficients.B[s] * stageP[s][i];
                            dv += DOP853Coefficients.B[s] * stageV[s][i];
                        }

                        pNew[i] = prevP[i] + h * dp;
                        vNew[i] = prevV[i] + h * dv;
                    }

                    double t1 = t + h;
                    if (useExtendedMaterial)
                    {
                        AccelExtended(pNew, vNew, accEnd, forceModel, extPool);
                    }
                    else
                    {
                        Accel(pNew, vNew, accEnd, m, g, n, accelPool, solar1Pn);
                    }

                    // Sample every Lobatto node that falls in [t, t1] via quintic Hermite.
                    for (int bi = 0; bi < n; bi++)
                    {
                        if (parentIdx[bi] < 0)
                        {
                            continue;
                        }

                        int slot = bodySlot[bi];
                        while (curSeg[slot] < segCount[slot])
                        {
                            double nodeT = (curSeg[slot] * segLen[slot]) + nodeOffsets[slot][nextNode[slot]];
                            if (nodeT > t1 + nodeTolerance)
                            {
                                break;
                            }

                            double s = (nodeT - t) / h;
                            if (s < 0d) s = 0d;
                            else if (s > 1d) s = 1d;

                            HermitePos(prevP, prevV, accStart, pNew, vNew, accEnd, bi, h, s, out double px, out double py, out double pz);
                            int parent = parentIdx[bi];
                            if (parent >= 0)
                            {
                                HermitePos(prevP, prevV, accStart, pNew, vNew, accEnd, parent, h, s, out double qx, out double qy, out double qz);
                                px -= qx;
                                py -= qy;
                                pz -= qz;
                            }

                            double[] buf = sampleBuf[slot];
                            int o = 3 * nextNode[slot];
                            buf[o] = px;
                            buf[o + 1] = py;
                            buf[o + 2] = pz;
                            nextNode[slot]++;
                            if (nextNode[slot] > degree)
                            {
                                FitSegmentChebyshev(buf, degree, cosTable, coeffs);
                                sink.WriteSegment(slot, curSeg[slot], coeffs);
                                curSeg[slot]++;
                                nextNode[slot] = 0;
                            }
                        }
                    }

                    Array.Copy(pNew, p, dim);
                    Array.Copy(vNew, v, dim);
                    Array.Copy(accEnd, accStart, dim);
                    t = t1;

                    if (progress != null && t >= nextProgress)
                    {
                        progress(Math.Min(1d, t / maxEnd));
                        nextProgress = t + maxEnd * 0.001d;
                    }
                }

                // Flush any node sitting within rounding of the final time.
                for (int bi = 0; bi < n; bi++)
                {
                    if (parentIdx[bi] < 0)
                    {
                        continue;
                    }

                    int slot = bodySlot[bi];
                    while (curSeg[slot] < segCount[slot])
                    {
                        int parent = parentIdx[bi];
                        double[] buf = sampleBuf[slot];
                        int o = 3 * nextNode[slot];
                        buf[o] = p[3 * bi] - (parent >= 0 ? p[3 * parent] : 0d);
                        buf[o + 1] = p[3 * bi + 1] - (parent >= 0 ? p[3 * parent + 1] : 0d);
                        buf[o + 2] = p[3 * bi + 2] - (parent >= 0 ? p[3 * parent + 2] : 0d);
                        nextNode[slot]++;
                        if (nextNode[slot] > degree)
                        {
                            FitSegmentChebyshev(buf, degree, cosTable, coeffs);
                            sink.WriteSegment(slot, curSeg[slot], coeffs);
                            curSeg[slot]++;
                            nextNode[slot] = 0;
                        }
                    }
                }

                var finalRel = new double[6];
                for (int i = 0; i < n; i++)
                {
                    int parent = parentIdx[i];
                    if (parent < 0)
                    {
                        continue;
                    }

                    double muLocal = g * (m[parent] + SubtreeMass(bodies, m, n, i));
                    finalRel[0] = p[3 * i] - p[3 * parent];
                    finalRel[1] = p[(3 * i) + 1] - p[(3 * parent) + 1];
                    finalRel[2] = p[(3 * i) + 2] - p[(3 * parent) + 2];
                    finalRel[3] = v[3 * i] - v[3 * parent];
                    finalRel[4] = v[(3 * i) + 1] - v[(3 * parent) + 1];
                    finalRel[5] = v[(3 * i) + 2] - v[(3 * parent) + 2];
                    OrbitalElements el = OrbitalElements.FromState(
                        new Vector3d(finalRel[0], finalRel[1], finalRel[2]),
                        new Vector3d(finalRel[3], finalRel[4], finalRel[5]),
                        muLocal);
                    var cont = new double[6];
                    cont[0] = el.SemiMajorAxis;
                    cont[1] = el.Eccentricity;
                    cont[2] = el.InclinationDegrees;
                    cont[3] = el.LongitudeOfAscendingNodeDegrees;
                    cont[4] = el.ArgumentOfPeriapsisDegrees;
                    cont[5] = el.MeanAnomalyDegrees;
                    sink.WriteContinuation(bodySlot[i], cont);
                }
            }
            finally
            {
                if (accelPool != null)
                {
                    accelPool.Dispose();
                }

                if (extPool != null)
                {
                    extPool.Dispose();
                }
            }
        }

        private static De441PerturberSet ResolvePerturberSet(StarSystem sys, bool enabled)
        {
            if (!enabled)
            {
                return null;
            }

            De441PerturberSet set = sys.De441Perturbers;
            if (set == null || set.Count <= 0)
            {
                throw new InvalidOperationException(
                    "BakeConfig.UseDe441Perturbers включён, но к StarSystem не подключён слой возмущающих тел DE441 " +
                    "(De441PerturberSet: perturbers_1970.bin). Подключите sys.AttachDe441Perturbers(De441PerturberSet.Load(...)).");
            }

            if (set.GmM3S2 == null || set.Positions == null || set.Velocities == null
                || set.GmM3S2.Length != set.Count
                || set.Positions.Length != 3 * set.Count
                || set.Velocities.Length != 3 * set.Count)
            {
                throw new InvalidOperationException("De441PerturberSet: неконсистентные массивы (Count=" + set.Count + ").");
            }

            return set;
        }

        private static void HermitePos(
            double[] p0, double[] v0, double[] a0,
            double[] p1, double[] v1, double[] a1,
            int body, double h, double s,
            out double x, out double y, out double z)
        {
            double s2 = s * s;
            double s3 = s2 * s;
            double s4 = s3 * s;
            double s5 = s4 * s;
            double h00 = 1d - (10d * s3) + (15d * s4) - (6d * s5);
            double h10 = s - (6d * s3) + (8d * s4) - (3d * s5);
            double h20 = (0.5 * s2) - (1.5 * s3) + (1.5 * s4) - (0.5 * s5);
            double h01 = (10d * s3) - (15d * s4) + (6d * s5);
            double h11 = (-4d * s3) + (7d * s4) - (3d * s5);
            double h21 = (0.5 * s3) - s4 + (0.5 * s5);
            double h2 = h * h;
            double c0 = h00;
            double c1 = h10 * h;
            double c2 = h20 * h2;
            double c3 = h01;
            double c4 = h11 * h;
            double c5 = h21 * h2;
            int i = 3 * body;
            x = (c0 * p0[i]) + (c1 * v0[i]) + (c2 * a0[i]) + (c3 * p1[i]) + (c4 * v1[i]) + (c5 * a1[i]);
            y = (c0 * p0[i + 1]) + (c1 * v0[i + 1]) + (c2 * a0[i + 1]) + (c3 * p1[i + 1]) + (c4 * v1[i + 1]) + (c5 * a1[i + 1]);
            z = (c0 * p0[i + 2]) + (c1 * v0[i + 2]) + (c2 * a0[i + 2]) + (c3 * p1[i + 2]) + (c4 * v1[i + 2]) + (c5 * a1[i + 2]);
        }

        /// <summary>
        /// Direct Chebyshev transform of Lobatto nodes into coefficients.
        /// Nodes were sampled as t_k = T0 + L·(1−cos(kπ/N))/2, i.e. x_k =
        /// −cos(kπ/N) — the REVERSE of the standard order, which yields the factor
        /// (−1)^j: a_j = (−1)^j·(2/(N·c_j))·Σ_k (1/c_k)·y_k·cos(jkπ/N), c_0 = c_N = 2.
        /// The reader derives velocity as dP/dx·(2/L).
        /// </summary>
        private static void FitSegmentChebyshev(double[] samples, int degree, double[,] cosTable, double[] dest)
        {
            int stride = 3 * (degree + 1);
            for (int axis = 0; axis < 3; axis++)
            {
                for (int j = 0; j <= degree; j++)
                {
                    double cj = (j == 0 || j == degree) ? 2d : 1d;
                    double sum = 0d;
                    for (int k = 0; k <= degree; k++)
                    {
                        double ck = (k == 0 || k == degree) ? 2d : 1d;
                        sum += samples[3 * k + axis] * cosTable[j, k] / ck;
                    }

                    double a = 2d * sum / (degree * cj);
                    if ((j & 1) != 0)
                    {
                        a = -a;
                    }

                    dest[axis * (degree + 1) + j] = a;
                }
            }
        }

        private static int IndexOf(System.Collections.Generic.IReadOnlyList<OrbitingBody> bodies, int n, OrbitingBody b)
        {
            for (int k = 0; k < n; k++)
            {
                if (ReferenceEquals(bodies[k], b))
                {
                    return k;
                }
            }

            return -1;
        }

        /// <summary>Rigid shift of body idx and ALL its descendants (positions and velocities): relative vectors inside the subtree stay untouched.</summary>
        private static void ShiftSubtree(
            System.Collections.Generic.IReadOnlyList<OrbitingBody> bodies, int n, int idx, double[] p, double[] v,
            double dx, double dy, double dz, double dvx, double dvy, double dvz)
        {
            p[3 * idx] += dx;
            p[(3 * idx) + 1] += dy;
            p[(3 * idx) + 2] += dz;
            v[3 * idx] += dvx;
            v[(3 * idx) + 1] += dvy;
            v[(3 * idx) + 2] += dvz;
            var b = bodies[idx];
            for (int j = 0; j < b.Children.Count; j++)
            {
                int c = IndexOf(bodies, n, b.Children[j]);
                if (c >= 0)
                {
                    ShiftSubtree(bodies, n, c, p, v, dx, dy, dz, dvx, dvy, dvz);
                }
            }
        }

        private static double SubtreeMass(System.Collections.Generic.IReadOnlyList<OrbitingBody> bodies, double[] m, int n, int idx)
        {
            double total = m[idx];
            var b = bodies[idx];
            for (int j = 0; j < b.Children.Count; j++)
            {
                int c = IndexOf(bodies, n, b.Children[j]);
                if (c >= 0)
                {
                    total += SubtreeMass(bodies, m, n, c);
                }
            }

            return total;
        }

        /// <summary>
        /// Body-count threshold for parallel Accel: below it the sequential path runs
        /// (scheduler overhead exceeds the work for small systems; summation order is kept).
        /// </summary>
        private const int ParallelAccelBodies = 64;

        /// <summary>RKN12(10) defaults for R2 (TASK_RKN12 §6.5). Not owner-tunable here.</summary>
        private const double Rkn12RelativeTolerance = 1e-12d;

        private const double Rkn12AbsolutePositionTolerance = 1e-3d;

        private const double Rkn12AbsoluteVelocityTolerance = 1e-6d;

        /// <summary>Hard floor for a rejected/adapted step; below this we fail loudly, not clamp.</summary>
        private const double Rkn12MinStepSeconds = 1e-3d;

        private const int Rkn12MaxConsecutiveRejects = 50;

        private const double SpeedOfLightSquared = 8.9875517873681764e16d;

        private static void Accel(
            double[] p, double[] v, double[] a, double[] m, double g, int n, AccelPool pool = null, bool solar1Pn = false)
        {
            if (pool != null)
            {
                pool.Compute(p, v, a, m, g, solar1Pn);
                return;
            }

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
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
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

            if (solar1Pn && v != null)
            {
                double muSun = g * m[0];
                for (int i = 1; i < n; i++)
                {
                    AddSolar1Pn(p, v, a, muSun, i);
                }
            }
        }

        /// <summary>
        /// Sun-only 1PN acceleration on body i relative to the root (index 0):
        /// μ☉/(c²r³)·[(4μ☉/r − v²)r + 4(r·v)v]. Same formula as JplAcc1Pn in the JPL dossier.
        /// </summary>
        private static void AddSolar1Pn(double[] p, double[] v, double[] a, double muSun, int i)
        {
            double dx = p[3 * i] - p[0];
            double dy = p[3 * i + 1] - p[1];
            double dz = p[3 * i + 2] - p[2];
            double r2 = (dx * dx) + (dy * dy) + (dz * dz);
            double r = Math.Sqrt(r2);
            if (!(r2 > 0d))
            {
                return;
            }

            double dvx = v[3 * i] - v[0];
            double dvy = v[3 * i + 1] - v[1];
            double dvz = v[3 * i + 2] - v[2];
            double rv = (dx * dvx) + (dy * dvy) + (dz * dvz);
            double v2 = (dvx * dvx) + (dvy * dvy) + (dvz * dvz);
            double f = muSun / (SpeedOfLightSquared * r2 * r);
            double k = (4d * muSun / r) - v2;
            a[3 * i] += f * ((k * dx) + (4d * rv * dvx));
            a[3 * i + 1] += f * ((k * dy) + (4d * rv * dvy));
            a[3 * i + 2] += f * ((k * dz) + (4d * rv * dvz));
        }

        // ════════════════════════════════════════════════════════════════════
        // Extended force model (opt-in): zonal harmonics with reaction on the
        // oblate body + hidden DE441 small-body layer. Used ONLY when
        // UseBodyOblateness or UseDe441Perturbers is true; the legacy Accel /
        // AccelPool above stay untouched for default (old) bakes.
        // ════════════════════════════════════════════════════════════════════

        private struct ZonalSource
        {
            public int Body;
            public double Mu;
            public double J2;
            public double J4;
            public double J6;
            public double ReferenceRadius;
            public double CutoffRadiusSquared;
            public double Sx;
            public double Sy;
            public double Sz;
        }

        /// <summary>
        /// Tidally locked satellite quadrupole acting only on the satellite–parent pair:
        /// eps = 1.5·(J2 + 6·C22)·(Req/r)^2, extra radial attraction of the satellite
        /// toward the parent with the equal-and-opposite momentum reaction on the parent.
        /// </summary>
        private struct SatelliteQuadrupolePair
        {
            public int Satellite;
            public int Parent;
            public double J2;
            public double C22;
            public double ReferenceRadius;
            public double MuSatellite;
            public double MuParent;
        }

        private sealed class ForceModel
        {
            public int MainCount;
            public int TotalCount;
            public double G;
            public double[] M;
            public bool Solar1Pn;
            public bool UseEih1Pn;
            public double[] EihMu;   // main-body GM, m^3/s^2 (length MainCount)
            public double[] EihPot;  // scratch: gravitational potential sum, m^2/s^2
            public double[] EihAn;   // scratch: Newtonian acceleration of main bodies (3 * MainCount)
            public ZonalSource[] Zonal; // only bodies with J2/J4/J6 != 0 (main bodies)
            public SatelliteQuadrupolePair[] SatelliteQuadrupolePairs; // tidally locked satellites with J2/C22 != 0
            public int[] BodyZonalIndex; // length TotalCount: index into Zonal or -1
            public bool[] MainIsSmallBody; // Horizons SB441-N16 small-body solutions (asteroids/TNOs)
            public bool[] PerturberIsN16; // length TotalCount; hidden entries that are part of SB441-N16
            public int[] PlanetaryMainIndices; // main bodies that feel the full DE441 layer (ascending index)
            public int[] HiddenN16Indices; // total-state indices of hidden SB441-N16 perturbers (ascending)
            public int GroupMacroCount; // leading Macros entries are collapsed satellite systems (size >= 2)
            public int MainMacroCount; // leading Macros entries are main bodies (groups + ungrouped main singletons); hidden macros follow
            public int[][] Macros; // collapsed systems first, then singleton main bodies and hidden perturbers
            public double[] MacroMass; // kg (sum of M entries), same order as Macros
            public double[] MacroInvMass; // 1 / MacroMass, precomputed with the old expression
            public double[] MacroCenterScratch; // 3 * Macros.Length, computed once per force call
            // Collapsed-system barycentre coupling jobs: one job per (group macro ga, other
            // main macro gb) pair. The persistent pool evaluates the pair sums in parallel;
            // ApplyBarycentreCouplings adds the stored corrections in the original ga/gb
            // order so the result is bit-identical to the old single-threaded pass.
            public int BaryJobCount;
            public int[] BaryJobGa;
            public int[] BaryJobGb;
            public double[] BaryJobAllowedMuB;
            public double[] BaryJobCx;
            public double[] BaryJobCy;
            public double[] BaryJobCz;
        }

        private static bool IsMainBodyDescendant(
            System.Collections.Generic.IReadOnlyList<OrbitingBody> bodies, int index, int ancestorIndex)
        {
            OrbitingBody ancestor = bodies[ancestorIndex];
            OrbitingBody b = bodies[index].Parent;
            while (b != null)
            {
                if (ReferenceEquals(b, ancestor))
                {
                    return true;
                }

                b = b.Parent;
            }

            return false;
        }

        private static ForceModel BuildForceModel(
            System.Collections.Generic.IReadOnlyList<OrbitingBody> bodies, double[] m, double g,
            int mainCount, int totalCount, bool solar1Pn, bool useEih1Pn, bool useOblateness,
            De441PerturberSet perturberSet)
        {
            var model = new ForceModel
            {
                MainCount = mainCount,
                TotalCount = totalCount,
                G = g,
                M = m,
                Solar1Pn = solar1Pn && !useEih1Pn,
                UseEih1Pn = useEih1Pn,
                BodyZonalIndex = new int[totalCount],
                MainIsSmallBody = new bool[mainCount],
                PerturberIsN16 = new bool[totalCount]
            };
            if (useEih1Pn)
            {
                model.EihMu = new double[mainCount];
                model.EihPot = new double[mainCount];
                model.EihAn = new double[3 * mainCount];
                for (int i = 0; i < mainCount; i++)
                {
                    model.EihMu[i] = g * m[i];
                }
            }
            for (int i = 0; i < totalCount; i++)
            {
                model.BodyZonalIndex[i] = -1;
            }

            for (int i = 0; i < mainCount; i++)
            {
                model.MainIsSmallBody[i] = bodies[i].De441SmallBodySolution;
            }

            if (perturberSet != null)
            {
                int count = Math.Min(perturberSet.Count, totalCount - mainCount);
                for (int k = 0; k < count; k++)
                {
                    model.PerturberIsN16[mainCount + k] = perturberSet.IsSb441N16 != null
                        && k < perturberSet.IsSb441N16.Length
                        && perturberSet.IsSb441N16[k];
                }
            }

            // Collapsed satellite systems: DE440/DE441 integrate planetary system barycentres
            // as point masses (Earth's Moon is a DE body itself and stays explicit).
            var groups = new List<int[]>();
            var inGroup = new bool[mainCount];
            for (int i = 0; i < mainCount; i++)
            {
                if (!bodies[i].De441CollapseSatelliteSystem)
                {
                    continue;
                }

                var members = new List<int>();
                for (int j = 0; j < mainCount; j++)
                {
                    if (j == i || IsMainBodyDescendant(bodies, j, i))
                    {
                        members.Add(j);
                    }
                }

                if (members.Count < 2)
                {
                    continue;
                }

                for (int k = 0; k < members.Count; k++)
                {
                    inGroup[members[k]] = true;
                }

                groups.Add(members.ToArray());
            }

            var macros = new List<int[]>(totalCount);
            for (int i = 0; i < groups.Count; i++)
            {
                macros.Add(groups[i]);
            }

            for (int i = 0; i < mainCount; i++)
            {
                if (!inGroup[i])
                {
                    macros.Add(new[] { i });
                }
            }

            for (int i = mainCount; i < totalCount; i++)
            {
                macros.Add(new[] { i });
            }

            model.GroupMacroCount = groups.Count;
            int groupedMain = 0;
            for (int i = 0; i < mainCount; i++)
            {
                if (inGroup[i])
                {
                    groupedMain++;
                }
            }

            model.MainMacroCount = groups.Count + (mainCount - groupedMain);
            model.Macros = macros.ToArray();
            model.MacroMass = new double[model.Macros.Length];
            model.MacroInvMass = new double[model.Macros.Length];
            model.MacroCenterScratch = new double[3 * model.Macros.Length];
            for (int i = 0; i < model.Macros.Length; i++)
            {
                double sum = 0d;
                int[] members = model.Macros[i];
                for (int k = 0; k < members.Length; k++)
                {
                    sum += m[members[k]];
                }

                model.MacroMass[i] = sum;
                model.MacroInvMass[i] = 1d / sum;
            }

            // Ascending interaction lists for the row loops: the old nested loops only
            // skipped disallowed pairs with a branch; iterating these lists touches the
            // same pairs in the same j order, so the sums stay bit-identical.
            var planetary = new List<int>();
            for (int i = 0; i < mainCount; i++)
            {
                if (!model.MainIsSmallBody[i])
                {
                    planetary.Add(i);
                }
            }

            model.PlanetaryMainIndices = planetary.ToArray();

            var hiddenN16 = new List<int>();
            for (int i = mainCount; i < totalCount; i++)
            {
                if (model.PerturberIsN16[i])
                {
                    hiddenN16.Add(i);
                }
            }

            model.HiddenN16Indices = hiddenN16.ToArray();

            // Barycentre coupling jobs: allowedMuB is precomputed with the exact old
            // member summation order; pairs with allowedMuB <= 0 were skipped by the
            // old pass and get no job.
            var jobGa = new List<int>();
            var jobGb = new List<int>();
            var jobMuB = new List<double>();
            for (int ga = 0; ga < model.GroupMacroCount; ga++)
            {
                int[] la = model.Macros[ga];
                for (int gb = ga + 1; gb < model.MainMacroCount; gb++)
                {
                    int[] lb = model.Macros[gb];
                    double allowedMuB = 0d;
                    for (int kb = 0; kb < lb.Length; kb++)
                    {
                        int j = lb[kb];
                        if (NewtonianPairAllowed(la[0], j, model))
                        {
                            allowedMuB += g * m[j];
                        }
                    }

                    if (!(allowedMuB > 0d))
                    {
                        continue;
                    }

                    jobGa.Add(ga);
                    jobGb.Add(gb);
                    jobMuB.Add(allowedMuB);
                }
            }

            model.BaryJobCount = jobGa.Count;
            model.BaryJobGa = jobGa.ToArray();
            model.BaryJobGb = jobGb.ToArray();
            model.BaryJobAllowedMuB = jobMuB.ToArray();
            model.BaryJobCx = new double[model.BaryJobCount];
            model.BaryJobCy = new double[model.BaryJobCount];
            model.BaryJobCz = new double[model.BaryJobCount];

            if (!useOblateness)
            {
                model.Zonal = new ZonalSource[0];
                model.SatelliteQuadrupolePairs = new SatelliteQuadrupolePair[0];
                return model;
            }

            var sources = new List<ZonalSource>();
            for (int i = 0; i < mainCount; i++)
            {
                OrbitingBody b = bodies[i];
                if (!b.HasZonalHarmonics)
                {
                    continue;
                }

                double mu = b.ResolveStandardGravitationalParameter();
                double rref = b.ResolveOblatenessReferenceRadius();
                if (!(mu > 0d) || !(rref > 0d))
                {
                    continue;
                }

                Vector3d axis = b.SpinAxis;
                double cutoff = PhysicsSolver.J2CutoffRadii * rref;
                var src = new ZonalSource
                {
                    Body = i,
                    Mu = mu,
                    J2 = b.J2,
                    J4 = b.J4,
                    J6 = b.J6,
                    ReferenceRadius = rref,
                    CutoffRadiusSquared = cutoff * cutoff,
                    Sx = axis.X,
                    Sy = axis.Y,
                    Sz = axis.Z
                };
                model.BodyZonalIndex[i] = sources.Count;
                sources.Add(src);
            }

            model.Zonal = sources.ToArray();

            // Tidally locked satellite quadrupoles: only the satellite–parent pair.
            // Planets (children of the root star) keep their existing axisymmetric
            // J2/J4/J6 path untouched; a satellite is a body whose parent itself
            // orbits another body (hierarchy depth >= 2).
            var pairs = new List<SatelliteQuadrupolePair>();
            for (int i = 0; i < mainCount; i++)
            {
                OrbitingBody b = bodies[i];
                if (b.Parent == null || b.Parent.Parent == null)
                {
                    continue;
                }

                if (b.J2 == 0d && b.C22 == 0d)
                {
                    continue;
                }

                int parent = IndexOf(bodies, mainCount, b.Parent);
                if (parent < 0)
                {
                    continue;
                }

                double rrefPair = b.ResolveOblatenessReferenceRadius();
                if (!(rrefPair > 0d))
                {
                    continue;
                }

                pairs.Add(new SatelliteQuadrupolePair
                {
                    Satellite = i,
                    Parent = parent,
                    J2 = b.J2,
                    C22 = b.C22,
                    ReferenceRadius = rrefPair,
                    MuSatellite = g * m[i],
                    MuParent = g * m[parent]
                });
            }

            model.SatelliteQuadrupolePairs = pairs.ToArray();
            return model;
        }

        /// <summary>
        /// Extra acceleration of a tidally locked satellite–parent pair from the
        /// satellite quadrupole (formula used by ComputeRowExtended):
        ///   eps = 1.5·(J2 + 6·C22)·(Req/r)^2
        ///   a_satellite -= eps·G·M_parent/r^2 · rhat
        ///   a_parent    += eps·G·m_satellite/r^2 · rhat
        /// with r = r_satellite - r_parent. The two accelerations are equal and
        /// opposite in momentum (m_sat·a_sat + m_parent·a_parent = 0).
        /// </summary>
        internal static void SatelliteQuadrupolePairAcceleration(
            double dx, double dy, double dz,
            double j2, double c22, double referenceRadius,
            double muSatellite, double muParent,
            out double axSat, out double aySat, out double azSat,
            out double axParent, out double ayParent, out double azParent)
        {
            axSat = 0d;
            aySat = 0d;
            azSat = 0d;
            axParent = 0d;
            ayParent = 0d;
            azParent = 0d;

            if (referenceRadius <= 0d || (j2 == 0d && c22 == 0d))
            {
                return;
            }

            double r2 = (dx * dx) + (dy * dy) + (dz * dz);
            if (r2 < PhysicsSolver.NumericalFloorSqrDistance)
            {
                return;
            }

            double r = Math.Sqrt(r2);
            double invR = 1d / r;
            double rhatX = dx * invR;
            double rhatY = dy * invR;
            double rhatZ = dz * invR;
            double eps = 1.5d * (j2 + (6d * c22)) * (referenceRadius / r) * (referenceRadius / r);
            double satelliteFactor = eps * muParent / r2;
            double parentFactor = eps * muSatellite / r2;
            axSat = -satelliteFactor * rhatX;
            aySat = -satelliteFactor * rhatY;
            azSat = -satelliteFactor * rhatZ;
            axParent = parentFactor * rhatX;
            ayParent = parentFactor * rhatY;
            azParent = parentFactor * rhatZ;
        }

        private static void ComputeRowExtended(int i, double[] p, double[] v, double[] a, ForceModel fm)
        {
            int nMain = fm.MainCount;
            int nTot = fm.TotalCount;
            double[] m = fm.M;
            double g = fm.G;
            int i3 = 3 * i;
            double pxi = p[i3];
            double pyi = p[i3 + 1];
            double pzi = p[i3 + 2];
            double ax = 0d;
            double ay = 0d;
            double az = 0d;

            if (i < nMain)
            {
                // Main body: Newtonian attraction from every other main body and
                // hidden perturbers. JCoupling: planetary bodies feel all hidden
                // bodies; small-body solutions (SB441-N16) feel only the hidden
                // SB441-N16 asteroids (the rest of the 16 are main bodies here).
                bool mainSmall = fm.MainIsSmallBody[i];
                double eihAx = 0d;
                double eihAy = 0d;
                double eihAz = 0d;
                double eihPot = 0d;
                for (int j = 0; j < i; j++)
                {
                    int j3 = 3 * j;
                    double dx = p[j3] - pxi;
                    double dy = p[j3 + 1] - pyi;
                    double dz = p[j3 + 2] - pzi;
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                    double r = Math.Sqrt(r2);
                    double f = (g / (r2 * r)) * m[j];
                    ax += f * dx;
                    ay += f * dy;
                    az += f * dz;
                    if (fm.UseEih1Pn)
                    {
                        eihAx += f * dx;
                        eihAy += f * dy;
                        eihAz += f * dz;
                        eihPot += f * r2;
                    }
                }

                for (int j = i + 1; j < nMain; j++)
                {
                    int j3 = 3 * j;
                    double dx = p[j3] - pxi;
                    double dy = p[j3 + 1] - pyi;
                    double dz = p[j3 + 2] - pzi;
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                    double r = Math.Sqrt(r2);
                    double f = (g / (r2 * r)) * m[j];
                    ax += f * dx;
                    ay += f * dy;
                    az += f * dz;
                    if (fm.UseEih1Pn)
                    {
                        eihAx += f * dx;
                        eihAy += f * dy;
                        eihAz += f * dz;
                        eihPot += f * r2;
                    }
                }

                if (fm.UseEih1Pn)
                {
                    fm.EihAn[i3] = eihAx;
                    fm.EihAn[i3 + 1] = eihAy;
                    fm.EihAn[i3 + 2] = eihAz;
                    fm.EihPot[i] = eihPot;
                }

                if (mainSmall)
                {
                    int[] n16 = fm.HiddenN16Indices;
                    for (int k = 0; k < n16.Length; k++)
                    {
                        int j = n16[k];
                        int j3 = 3 * j;
                        double dx = p[j3] - pxi;
                        double dy = p[j3 + 1] - pyi;
                        double dz = p[j3 + 2] - pzi;
                        double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                        double r = Math.Sqrt(r2);
                        double f = (g / (r2 * r)) * m[j];
                        ax += f * dx;
                        ay += f * dy;
                        az += f * dz;
                    }
                }
                else
                {
                    for (int j = nMain; j < nTot; j++)
                    {
                        int j3 = 3 * j;
                        double dx = p[j3] - pxi;
                        double dy = p[j3 + 1] - pyi;
                        double dz = p[j3 + 2] - pzi;
                        double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                        double r = Math.Sqrt(r2);
                        double f = (g / (r2 * r)) * m[j];
                        ax += f * dx;
                        ay += f * dy;
                        az += f * dz;
                    }
                }

                // Direct zonal field of every oblate main body P != i.
                // The cutoff test is hoisted out of AddZonalAccelerations: out-of-cutoff
                // pairs used to call it for J2, J4 and J6 only to return immediately.
                ZonalSource[] zonals = fm.Zonal;
                for (int z = 0; z < zonals.Length; z++)
                {
                    ZonalSource src = zonals[z];
                    if (src.Body == i)
                    {
                        continue;
                    }

                    int s3 = 3 * src.Body;
                    double dx = pxi - p[s3];
                    double dy = pyi - p[s3 + 1];
                    double dz = pzi - p[s3 + 2];
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                    if (r2 < PhysicsSolver.NumericalFloorSqrDistance || r2 > src.CutoffRadiusSquared)
                    {
                        continue;
                    }

                    PhysicsSolver.AddZonalAccelerations(
                        dx, dy, dz,
                        src.Sx, src.Sy, src.Sz,
                        src.Mu, src.J2, src.J4, src.J6, src.ReferenceRadius,
                        ref ax, ref ay, ref az);
                }

                // Reaction on oblate body i from all bodies j it attracts:
                // a_i -= (m_j / m_i) · a_zonal(P=i on j). This keeps total
                // momentum and the system barycentre invariant.
                int ownZonal = fm.BodyZonalIndex[i];
                if (ownZonal >= 0)
                {
                    ZonalSource src = zonals[ownZonal];
                    double invMi = 1d / m[i];
                    for (int j = 0; j < nTot; j++)
                    {
                        if (j == i)
                        {
                            continue;
                        }

                        int j3 = 3 * j;
                        double dx = p[j3] - pxi;
                        double dy = p[j3 + 1] - pyi;
                        double dz = p[j3 + 2] - pzi;
                        double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                        if (r2 < PhysicsSolver.NumericalFloorSqrDistance || r2 > src.CutoffRadiusSquared)
                        {
                            continue;
                        }

                        double rxj = 0d;
                        double ryj = 0d;
                        double rzj = 0d;
                        PhysicsSolver.AddZonalAccelerations(
                            dx, dy, dz, src.Sx, src.Sy, src.Sz,
                            src.Mu, src.J2, src.J4, src.J6, src.ReferenceRadius,
                            ref rxj, ref ryj, ref rzj);
                        double ratio = m[j] * invMi;
                        ax -= ratio * rxj;
                        ay -= ratio * ryj;
                        az -= ratio * rzj;
                    }
                }

                if (fm.Solar1Pn && v != null && i > 0)
                {
                    double dx = pxi - p[0];
                    double dy = pyi - p[1];
                    double dz = pzi - p[2];
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                    double r = Math.Sqrt(r2);
                    if (r2 > 0d)
                    {
                        double dvx = v[i3] - v[0];
                        double dvy = v[i3 + 1] - v[1];
                        double dvz = v[i3 + 2] - v[2];
                        double rv = (dx * dvx) + (dy * dvy) + (dz * dvz);
                        double v2 = (dvx * dvx) + (dvy * dvy) + (dvz * dvz);
                        double muSun = g * m[0];
                        double f = muSun / (SpeedOfLightSquared * r2 * r);
                        double k = (4d * muSun / r) - v2;
                        ax += f * ((k * dx) + (4d * rv * dvx));
                        ay += f * ((k * dy) + (4d * rv * dvy));
                        az += f * ((k * dz) + (4d * rv * dvz));
                    }
                }
            }
            else
            {
                // Hidden perturber: SB441-N16 asteroids feel all main bodies;
                // the remaining DE441 layer (other asteroids, KBOs, ring) only
                // couples to the planetary bodies (DE441 planet ephemeris does
                // not feed them into Horizons SB441-N16 small-body solutions).
                bool isN16 = fm.PerturberIsN16[i];
                if (isN16)
                {
                    for (int j = 0; j < nMain; j++)
                    {
                        int j3 = 3 * j;
                        double dx = p[j3] - pxi;
                        double dy = p[j3 + 1] - pyi;
                        double dz = p[j3 + 2] - pzi;
                        double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                        double r = Math.Sqrt(r2);
                        double f = (g / (r2 * r)) * m[j];
                        ax += f * dx;
                        ay += f * dy;
                        az += f * dz;
                    }
                }
                else
                {
                    int[] planetary = fm.PlanetaryMainIndices;
                    for (int k = 0; k < planetary.Length; k++)
                    {
                        int j = planetary[k];
                        int j3 = 3 * j;
                        double dx = p[j3] - pxi;
                        double dy = p[j3 + 1] - pyi;
                        double dz = p[j3 + 2] - pzi;
                        double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                        double r = Math.Sqrt(r2);
                        double f = (g / (r2 * r)) * m[j];
                        ax += f * dx;
                        ay += f * dy;
                        az += f * dz;
                    }
                }

                ZonalSource[] zonals = fm.Zonal;
                for (int z = 0; z < zonals.Length; z++)
                {
                    ZonalSource src = zonals[z];
                    int s3 = 3 * src.Body;
                    double dx = pxi - p[s3];
                    double dy = pyi - p[s3 + 1];
                    double dz = pzi - p[s3 + 2];
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                    if (r2 < PhysicsSolver.NumericalFloorSqrDistance || r2 > src.CutoffRadiusSquared)
                    {
                        continue;
                    }

                    PhysicsSolver.AddZonalAccelerations(
                        dx, dy, dz,
                        src.Sx, src.Sy, src.Sz,
                        src.Mu, src.J2, src.J4, src.J6, src.ReferenceRadius,
                        ref ax, ref ay, ref az);
                }
            }

            // Tidally locked satellite quadrupole pair only: satellite toward parent,
            // equal-and-opposite momentum reaction on the parent. Kept out of the
            // Newtonian/zonal summation order so c22=0 and zero satellite J2 remain
            // bit-for-bit identical to the old force model.
            SatelliteQuadrupolePair[] pairs = fm.SatelliteQuadrupolePairs;
            if (i < nMain && pairs.Length > 0)
            {
                for (int k = 0; k < pairs.Length; k++)
                {
                    SatelliteQuadrupolePair pair = pairs[k];
                    if (i != pair.Satellite && i != pair.Parent)
                    {
                        continue;
                    }

                    int s3 = 3 * pair.Satellite;
                    int p3 = 3 * pair.Parent;
                    double dx = p[s3] - p[p3];
                    double dy = p[s3 + 1] - p[p3 + 1];
                    double dz = p[s3 + 2] - p[p3 + 2];
                    SatelliteQuadrupolePairAcceleration(
                        dx, dy, dz, pair.J2, pair.C22, pair.ReferenceRadius,
                        pair.MuSatellite, pair.MuParent,
                        out double axSat, out double aySat, out double azSat,
                        out double axParent, out double ayParent, out double azParent);
                    if (i == pair.Satellite)
                    {
                        ax += axSat;
                        ay += aySat;
                        az += azSat;
                    }

                    if (i == pair.Parent)
                    {
                        ax += axParent;
                        ay += ayParent;
                        az += azParent;
                    }
                }
            }

            a[i3] = ax;
            a[i3 + 1] = ay;
            a[i3 + 2] = az;
        }

        private static bool NewtonianPairAllowed(int i, int j, ForceModel fm)
        {
            if (i >= fm.MainCount && j >= fm.MainCount)
            {
                return false;
            }

            if (i < fm.MainCount && j < fm.MainCount)
            {
                return true;
            }

            int main = i < fm.MainCount ? i : j;
            int other = i < fm.MainCount ? j : i;
            return !fm.MainIsSmallBody[main] || fm.PerturberIsN16[other];
        }

        /// <summary>
        /// DE440/DE441 integrate planetary system barycentres as point masses (the
        /// giant-planet/Pluto satellites are not separate DE bodies). The game keeps
        /// satellites separate so their orbits stay physical; this post-pass removes
        /// the satellite-system quadrupole from the external Newtonian coupling of a
        /// collapsed system while adding the same correction to every member (so all
        /// internal and tidal relative accelerations are untouched). Reactions are
        /// applied to the partner macro-body, keeping total momentum conserved.
        ///
        /// The pass is split into centres, per-pair job sums and the final apply, so the
        /// persistent pool can evaluate the ~385 job sums in parallel while the apply
        /// still runs in the original ga/gb order (bit-identical to the sequential pass).
        /// </summary>
        private static void AddSystemBarycentreCouplings(double[] p, double[] a, ForceModel fm)
        {
            int jobCount = fm.BaryJobCount;
            if (jobCount <= 0)
            {
                return;
            }

            ComputeBaryCentres(p, fm);
            for (int job = 0; job < jobCount; job++)
            {
                ComputeBaryJob(job, p, fm);
            }

            ApplyBarycentreCouplings(a, fm);
        }

        private static void ComputeBaryCentres(double[] p, ForceModel fm)
        {
            int mainMacroCount = fm.MainMacroCount;
            int[][] macros = fm.Macros;
            double[] macroInvMass = fm.MacroInvMass;
            double[] m = fm.M;
            double[] center = fm.MacroCenterScratch;
            for (int mi = 0; mi < mainMacroCount; mi++)
            {
                int[] members = macros[mi];
                double invMass = macroInvMass[mi];
                double cx = 0d;
                double cy = 0d;
                double cz = 0d;
                for (int k = 0; k < members.Length; k++)
                {
                    int idx = members[k];
                    int i3 = 3 * idx;
                    double w = m[idx] * invMass;
                    cx += w * p[i3];
                    cy += w * p[i3 + 1];
                    cz += w * p[i3 + 2];
                }

                center[3 * mi] = cx;
                center[3 * mi + 1] = cy;
                center[3 * mi + 2] = cz;
            }
        }

        private static void ComputeBaryJob(int job, double[] p, ForceModel fm)
        {
            int ga = fm.BaryJobGa[job];
            int gb = fm.BaryJobGb[job];
            int[][] macros = fm.Macros;
            int[] la = macros[ga];
            int[] lb = macros[gb];
            double[] m = fm.M;
            double g = fm.G;

            // True mass-weighted acceleration of A's barycentre due to B.
            double trueX = 0d;
            double trueY = 0d;
            double trueZ = 0d;
            for (int ka = 0; ka < la.Length; ka++)
            {
                int i = la[ka];
                int i3 = 3 * i;
                double pxi = p[i3];
                double pyi = p[i3 + 1];
                double pzi = p[i3 + 2];
                double axi = 0d;
                double ayi = 0d;
                double azi = 0d;
                for (int kb = 0; kb < lb.Length; kb++)
                {
                    int j = lb[kb];
                    int j3 = 3 * j;
                    double dx = p[j3] - pxi;
                    double dy = p[j3 + 1] - pyi;
                    double dz = p[j3 + 2] - pzi;
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                    double r = Math.Sqrt(r2);
                    double f = (g / (r2 * r)) * m[j];
                    axi += f * dx;
                    ayi += f * dy;
                    azi += f * dz;
                }

                double wi = m[i];
                trueX += wi * axi;
                trueY += wi * ayi;
                trueZ += wi * azi;
            }

            double invMassA = fm.MacroInvMass[ga];
            trueX *= invMassA;
            trueY *= invMassA;
            trueZ *= invMassA;

            double[] center = fm.MacroCenterScratch;
            double dxc = center[3 * gb] - center[3 * ga];
            double dyc = center[3 * gb + 1] - center[3 * ga + 1];
            double dzc = center[3 * gb + 2] - center[3 * ga + 2];
            double dc2 = (dxc * dxc) + (dyc * dyc) + (dzc * dzc);
            double dc = Math.Sqrt(dc2);
            double pf = fm.BaryJobAllowedMuB[job] / (dc2 * dc);
            fm.BaryJobCx[job] = (pf * dxc) - trueX;
            fm.BaryJobCy[job] = (pf * dyc) - trueY;
            fm.BaryJobCz[job] = (pf * dzc) - trueZ;
        }

        private static void ApplyBarycentreCouplings(double[] a, ForceModel fm)
        {
            int jobCount = fm.BaryJobCount;
            int[][] macros = fm.Macros;
            double[] macroMass = fm.MacroMass;
            double[] macroInvMass = fm.MacroInvMass;
            for (int job = 0; job < jobCount; job++)
            {
                int ga = fm.BaryJobGa[job];
                int gb = fm.BaryJobGb[job];
                int[] la = macros[ga];
                int[] lb = macros[gb];
                double cx = fm.BaryJobCx[job];
                double cy = fm.BaryJobCy[job];
                double cz = fm.BaryJobCz[job];

                for (int ka = 0; ka < la.Length; ka++)
                {
                    int i3 = 3 * la[ka];
                    a[i3] += cx;
                    a[i3 + 1] += cy;
                    a[i3 + 2] += cz;
                }

                double ratio = -macroMass[ga] * macroInvMass[gb];
                double rx = ratio * cx;
                double ry = ratio * cy;
                double rz = ratio * cz;
                for (int kb = 0; kb < lb.Length; kb++)
                {
                    int j3 = 3 * lb[kb];
                    a[j3] += rx;
                    a[j3 + 1] += ry;
                    a[j3 + 2] += rz;
                }
            }
        }

        private static void AccelExtended(double[] p, double[] v, double[] a, ForceModel fm, ExtendedAccelPool pool)
        {
            if (pool != null)
            {
                pool.Compute(p, v, a, fm);
                if (fm.GroupMacroCount > 0)
                {
                    ApplyBarycentreCouplings(a, fm);
                }

                return;
            }

            for (int i = 0; i < fm.TotalCount; i++)
            {
                ComputeRowExtended(i, p, v, a, fm);
            }

            if (fm.GroupMacroCount > 0)
            {
                AddSystemBarycentreCouplings(p, a, fm);
            }

            if (fm.UseEih1Pn)
            {
                AddEih1Pn(p, v, a, fm);
            }
        }

        /// <summary>
        /// Full EIH/PPN N-body 1PN acceleration (beta = gamma = 1) for the main bodies
        /// (Moyer 2003; Park et al. 2021, AJ 161:105). Added as the difference
        /// a_EIH - a_Newtonian_main to the already accumulated Newtonian + zonal rows;
        /// the Solar1Pn test-particle row term is suppressed when UseEih1Pn is true.
        /// The hidden DE441 perturbers stay Newtonian and are not EIH sources in this pass.
        /// </summary>
        private static void AddEih1Pn(double[] p, double[] v, double[] a, ForceModel fm)
        {
            int nm = fm.MainCount;
            double[] mu = fm.EihMu;
            double[] pot = fm.EihPot;
            double[] an = fm.EihAn;

            // Newtonian accelerations and potential sums of the main bodies.
            for (int i = 0; i < nm; i++)
            {
                pot[i] = 0d;
                int i3 = 3 * i;
                an[i3] = 0d;
                an[i3 + 1] = 0d;
                an[i3 + 2] = 0d;
            }

            for (int i = 0; i < nm; i++)
            {
                int i3 = 3 * i;
                double pxi = p[i3];
                double pyi = p[i3 + 1];
                double pzi = p[i3 + 2];
                double mui = mu[i];
                for (int j = i + 1; j < nm; j++)
                {
                    int j3 = 3 * j;
                    double dx = p[j3] - pxi;
                    double dy = p[j3 + 1] - pyi;
                    double dz = p[j3 + 2] - pzi;
                    double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                    double r = Math.Sqrt(r2);
                    double invR = 1d / r;
                    double invR3 = invR / r2;
                    double fI = mu[j] * invR3;
                    double fJ = mui * invR3;
                    an[i3] += fI * dx;
                    an[i3 + 1] += fI * dy;
                    an[i3 + 2] += fI * dz;
                    an[j3] -= fJ * dx;
                    an[j3 + 1] -= fJ * dy;
                    an[j3 + 2] -= fJ * dz;
                    pot[i] += mu[j] * invR;
                    pot[j] += mui * invR;
                }
            }

            for (int bodyA = 0; bodyA < nm; bodyA++)
            {
                AddEihRow(bodyA, p, v, a, fm);
            }
        }

        /// <summary>
        /// One row of the EIH correction using precomputed main-body Newtonian
        /// accelerations (EihAn) and potential sums (EihPot).
        /// </summary>
        private static void AddEihRow(int bodyA, double[] p, double[] v, double[] a, ForceModel fm)
        {
            int nm = fm.MainCount;
            double[] mu = fm.EihMu;
            double[] pot = fm.EihPot;
            double[] an = fm.EihAn;
            const double c2 = SpeedOfLightSquared;
            int a3 = 3 * bodyA;
            double pax = p[a3];
            double pay = p[a3 + 1];
            double paz = p[a3 + 2];
            double vax = v[a3];
            double vay = v[a3 + 1];
            double vaz = v[a3 + 2];
            double va2 = (vax * vax) + (vay * vay) + (vaz * vaz);
            double potA = pot[bodyA];
            double ax = 0d;
            double ay = 0d;
            double az = 0d;

            for (int bodyB = 0; bodyB < nm; bodyB++)
            {
                if (bodyB == bodyA)
                {
                    continue;
                }

                int b3 = 3 * bodyB;
                double dx = p[b3] - pax;
                double dy = p[b3 + 1] - pay;
                double dz = p[b3 + 2] - paz;
                double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                double r = Math.Sqrt(r2);
                double invR = 1d / r;
                double invR3 = invR / r2;
                double vbx = v[b3];
                double vby = v[b3 + 1];
                double vbz = v[b3 + 2];
                double vb2 = (vbx * vbx) + (vby * vby) + (vbz * vbz);
                double vdot = (vax * vbx) + (vay * vby) + (vaz * vbz);
                double nv = ((-dx * vbx) - (dy * vby) - (dz * vbz)) * invR;
                double nv2 = nv * nv;
                double ab = (dx * an[b3]) + (dy * an[b3 + 1]) + (dz * an[b3 + 2]);
                double bracket = va2 + (2d * vb2) - (4d * vdot) - (1.5d * nv2)
                    - (4d * potA) - pot[bodyB] + (0.5d * ab);
                double coef = mu[bodyB] * invR3;
                double scale = 1d + (bracket / c2);
                ax += coef * dx * scale;
                ay += coef * dy * scale;
                az += coef * dz * scale;

                double nAB4v = ((-dx * ((4d * vax) - (3d * vbx)))
                    + (-dy * ((4d * vay) - (3d * vby)))
                    + (-dz * ((4d * vaz) - (3d * vbz)))) * invR;
                double vcoef = mu[bodyB] * invR * invR * nAB4v / c2;
                ax += vcoef * (vax - vbx);
                ay += vcoef * (vay - vby);
                az += vcoef * (vaz - vbz);

                double acoef = (3.5d / c2) * mu[bodyB] * invR;
                ax += acoef * an[b3];
                ay += acoef * an[b3 + 1];
                az += acoef * an[b3 + 2];
            }

            a[a3] += ax - an[a3];
            a[a3 + 1] += ay - an[a3 + 1];
            a[a3 + 2] += az - an[a3 + 2];
        }

        /// <summary>
        /// Persistent worker pool for the extended force model (n >= 64). Rows are
        /// assigned round-robin separately over main rows (expensive: all main+perturbers)
        /// and perturber rows (cheap: main only), which keeps per-worker cost balanced.
        /// Each row writes only its own 3 accelerations; the collapsed-system barycentre
        /// jobs are distributed by pair count across the same workers. Each worker acks
        /// after both its rows and its barycentre jobs; the caller waits for all acks.
        /// Waiting is hybrid: a short spin for low latency, then a monitor wait. Pure
        /// busy-spinning at 100% on every waiting worker starved the UI and slowed the
        /// bake to a crawl whenever another process (a game, an editor) loaded the machine.
        /// </summary>
        private sealed class ExtendedAccelPool : IDisposable
        {
            private readonly int totalCount;
            private readonly int count;
            private readonly int workerCount;
            private readonly Thread[] threads;
            private readonly int[][] rows;
            private readonly int[][] baryJobs;
            private readonly object gate = new object();
            private double[] p;
            private double[] v;
            private double[] a;
            private ForceModel model;
            private int phase;
            private volatile bool eihPhase;
            private int done;              // workers that finished the current phase (Interlocked)
            private int phaseCounter;      // guarded by gate
            private Exception workerError; // guarded by gate
            private volatile bool stopping;

            public ExtendedAccelPool(int totalBodies, ForceModel forceModel)
            {
                totalCount = totalBodies;
                model = forceModel;
                int logical = Environment.ProcessorCount;
                int overrideWorkers = 0;
                string env = Environment.GetEnvironmentVariable("GRAVITY_STAND_ACCEL_WORKERS");
                if (!string.IsNullOrEmpty(env))
                {
                    int.TryParse(env, out overrideWorkers);
                }

                // Hyper-threaded logical CPUs beyond ~16 slow down the spin barrier
                // more than the extra workers help for a 100+378-body force call
                // (measured: 16 logical workers 1.64 s vs 32 logical 2.18 s per 0.05 y).
                int maxWorkers = logical > 16 ? 16 : logical;
                count = overrideWorkers > 0 ? Math.Min(overrideWorkers, logical) : Math.Min(maxWorkers, totalCount);
                if (count < 1)
                {
                    count = 1;
                }

                if (count > totalCount)
                {
                    count = totalCount;
                }

                var lists = new List<int>[count];
                for (int w = 0; w < count; w++)
                {
                    lists[w] = new List<int>();
                }

                int mainCount = forceModel.MainCount;
                for (int i = 0; i < mainCount; i++)
                {
                    lists[i % count].Add(i);
                }

                for (int i = mainCount; i < totalCount; i++)
                {
                    lists[i % count].Add(i);
                }

                rows = new int[count][];
                for (int w = 0; w < count; w++)
                {
                    rows[w] = lists[w].ToArray();
                }

                int baryCount = forceModel.BaryJobCount;
                baryJobs = new int[count][];
                var jobLists = new List<int>[count];
                for (int w = 0; w < count; w++)
                {
                    jobLists[w] = new List<int>();
                }

                if (baryCount > 0)
                {
                    // Greedy balance by pair count: a job costs |group members| * |other macro members|.
                    var load = new double[count];
                    for (int job = 0; job < baryCount; job++)
                    {
                        int best = 0;
                        for (int w = 1; w < count; w++)
                        {
                            if (load[w] < load[best])
                            {
                                best = w;
                            }
                        }

                        int ga = forceModel.BaryJobGa[job];
                        int gb = forceModel.BaryJobGb[job];
                        load[best] += (double)forceModel.Macros[ga].Length * forceModel.Macros[gb].Length;
                        jobLists[best].Add(job);
                    }
                }

                for (int w = 0; w < count; w++)
                {
                    baryJobs[w] = jobLists[w].ToArray();
                }

                workerCount = count - 1;
                threads = new Thread[Math.Max(0, workerCount)];
                for (int w = 1; w < count; w++)
                {
                    int worker = w;
                    var thread = new Thread(() => WorkerLoop(worker))
                    {
                        IsBackground = true,
                        Name = "EphemerisAccelExt-" + w,
                        // Never let the pool outrank the UI / game thread: the bake is
                        // background work and must yield to the desktop.
                        Priority = ThreadPriority.BelowNormal
                    };
                    threads[w - 1] = thread;
                    thread.Start();
                }
            }

            public void Compute(double[] positions, double[] velocities, double[] accelerations, ForceModel forceModel)
            {
                p = positions;
                v = velocities;
                a = accelerations;
                model = forceModel;

                // Barycentre centres depend only on positions: compute them before the
                // phase is published so workers can evaluate their barycentre jobs right
                // after their rows in the same phase (no extra barrier).
                if (forceModel.BaryJobCount > 0)
                {
                    ComputeBaryCentres(positions, forceModel);
                }

                PublishPhase(false);
                RunRows(0);
                RunBaryJobs(0);
                WaitPhase();

                if (forceModel.UseEih1Pn)
                {
                    PublishPhase(true);
                    RunEihRows(0);
                    WaitPhase();
                }
            }

            private void PublishPhase(bool eih)
            {
                lock (gate)
                {
                    eihPhase = eih;
                    Interlocked.Exchange(ref done, 0);
                    phaseCounter++;
                    Volatile.Write(ref phase, phaseCounter);
                    Monitor.PulseAll(gate);
                }
            }

            private void WaitPhase()
            {
                int spin = 0;
                while (Volatile.Read(ref done) < workerCount)
                {
                    if (spin < 256)
                    {
                        Thread.SpinWait(16);
                        spin++;
                        continue;
                    }

                    lock (gate)
                    {
                        while (Volatile.Read(ref done) < workerCount && workerError == null && !stopping)
                        {
                            Monitor.Wait(gate);
                        }
                    }

                    spin = 0;
                    if (workerError != null || stopping)
                    {
                        break;
                    }
                }

                Exception err = workerError;
                if (err != null)
                {
                    throw new InvalidOperationException("Ошибка в параллельном расчёте ускорений: " + err.Message, err);
                }
            }

            private void WorkerLoop(int w)
            {
                int seen = 0;
                while (true)
                {
                    int gen;
                    int spin = 0;
                    while ((gen = Volatile.Read(ref phase)) == seen)
                    {
                        if (stopping)
                        {
                            return;
                        }

                        if (spin < 512)
                        {
                            Thread.SpinWait(32);
                            spin++;
                            continue;
                        }

                        lock (gate)
                        {
                            while (!stopping && phase == seen)
                            {
                                Monitor.Wait(gate);
                            }

                            if (stopping)
                            {
                                return;
                            }
                        }

                        spin = 0;
                    }

                    if (stopping)
                    {
                        return;
                    }

                    seen = gen;
                    try
                    {
                        if (model.UseEih1Pn && eihPhase)
                        {
                            RunEihRows(w);
                        }
                        else
                        {
                            RunRows(w);
                            RunBaryJobs(w);
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (gate)
                        {
                            if (workerError == null)
                            {
                                workerError = ex;
                            }

                            Monitor.PulseAll(gate);
                        }
                    }

                    if (Interlocked.Increment(ref done) == workerCount)
                    {
                        lock (gate)
                        {
                            Monitor.PulseAll(gate);
                        }
                    }
                }
            }

            private void RunEihRows(int w)
            {
                int[] myRows = rows[w];
                double[] pos = p;
                double[] vel = v;
                double[] acc = a;
                ForceModel fm = model;
                int mainCount = fm.MainCount;
                for (int k = 0; k < myRows.Length; k++)
                {
                    int row = myRows[k];
                    if (row >= mainCount)
                    {
                        break;
                    }

                    AddEihRow(row, pos, vel, acc, fm);
                }
            }

            private void RunRows(int w)
            {
                int[] myRows = rows[w];
                double[] pos = p;
                double[] vel = v;
                double[] acc = a;
                ForceModel fm = model;
                for (int k = 0; k < myRows.Length; k++)
                {
                    ComputeRowExtended(myRows[k], pos, vel, acc, fm);
                }
            }

            private void RunBaryJobs(int w)
            {
                int[] jobs = baryJobs[w];
                if (jobs.Length == 0)
                {
                    return;
                }

                double[] pos = p;
                ForceModel fm = model;
                for (int k = 0; k < jobs.Length; k++)
                {
                    ComputeBaryJob(jobs[k], pos, fm);
                }
            }

            public void Dispose()
            {
                stopping = true;
                lock (gate)
                {
                    phaseCounter++;
                    Volatile.Write(ref phase, phaseCounter);
                    Monitor.PulseAll(gate);
                }

                for (int i = 0; i < threads.Length; i++)
                {
                    if (threads[i] != null)
                    {
                        threads[i].Join(2000);
                    }
                }
            }
        }

        /// <summary>
        /// Persistent worker pool for large n. Each worker computes a contiguous
        /// chunk of rows i against ALL j≠i with the exact per-row arithmetic of the old
        /// AccelParallel (same j order, same expression), writing into its own buffer;
        /// the main thread computes chunk 0 and merges after the barrier. Zero
        /// allocations per call; dispatch is a phase bump on persistent threads instead
        /// of a ThreadPool/Parallel.For launch. Waiting is hybrid (short spin, then
        /// monitor wait) so idle or late threads do not burn cores.
        /// </summary>
        private sealed class AccelPool : IDisposable
        {
            private readonly int n;
            private readonly int count;
            private readonly int workerCount;
            private readonly Thread[] threads;
            private readonly double[][] buffers;
            private readonly int[] starts;
            private readonly int[] ends;
            private readonly object gate = new object();
            private double[] p;
            private double[] v;
            private double[] a;
            private double[] m;
            private double g;
            private bool solar1Pn;
            private int phase;
            private int done;              // workers that finished the current phase (Interlocked)
            private int phaseCounter;      // guarded by gate
            private Exception workerError; // guarded by gate
            private volatile bool stopping;

            public AccelPool(int bodyCount)
            {
                n = bodyCount;
                int logical = Environment.ProcessorCount;
                int overrideWorkers = 0;
                string env = Environment.GetEnvironmentVariable("GRAVITY_STAND_ACCEL_WORKERS");
                if (!string.IsNullOrEmpty(env))
                {
                    int.TryParse(env, out overrideWorkers);
                }

                // Same 16-worker cap as ExtendedAccelPool: beyond that SMT siblings
                // slow the barrier more than they help, and an oversubscribed pool
                // (32 workers on a machine with other work running) stalls every
                // phase on OS time-slicing.
                int maxWorkers = logical > 16 ? 16 : logical;
                count = overrideWorkers > 0 ? Math.Min(overrideWorkers, logical) : Math.Min(maxWorkers, n);
                if (count < 1)
                {
                    count = 1;
                }

                if (count > n)
                {
                    count = n;
                }

                buffers = new double[count][];
                starts = new int[count];
                ends = new int[count];
                for (int w = 0; w < count; w++)
                {
                    buffers[w] = new double[3 * n];
                    starts[w] = (int)((long)n * w / count);
                    ends[w] = (int)((long)n * (w + 1) / count);
                }

                workerCount = count - 1;
                threads = new Thread[Math.Max(0, workerCount)];
                for (int w = 1; w < count; w++)
                {
                    int worker = w;
                    var thread = new Thread(() => WorkerLoop(worker))
                    {
                        IsBackground = true,
                        Name = "EphemerisAccel-" + w,
                        Priority = ThreadPriority.BelowNormal
                    };
                    threads[w - 1] = thread;
                    thread.Start();
                }
            }

            public void Compute(double[] positions, double[] velocities, double[] accelerations, double[] mass, double gravity, bool useSolar1Pn)
            {
                p = positions;
                v = velocities;
                a = accelerations;
                m = mass;
                g = gravity;
                solar1Pn = useSolar1Pn;
                lock (gate)
                {
                    Interlocked.Exchange(ref done, 0);
                    phaseCounter++;
                    Volatile.Write(ref phase, phaseCounter);
                    Monitor.PulseAll(gate);
                }

                ComputeChunk(0);

                int spin = 0;
                while (Volatile.Read(ref done) < workerCount)
                {
                    if (spin < 256)
                    {
                        Thread.SpinWait(16);
                        spin++;
                        continue;
                    }

                    lock (gate)
                    {
                        while (Volatile.Read(ref done) < workerCount && workerError == null && !stopping)
                        {
                            Monitor.Wait(gate);
                        }
                    }

                    spin = 0;
                    if (workerError != null || stopping)
                    {
                        break;
                    }
                }

                Exception err = workerError;
                if (err != null)
                {
                    throw new InvalidOperationException("Ошибка в параллельном расчёте ускорений: " + err.Message, err);
                }

                for (int w = 1; w < count; w++)
                {
                    double[] buf = buffers[w];
                    int i0 = starts[w] * 3;
                    int i1 = ends[w] * 3;
                    Array.Copy(buf, i0, a, i0, i1 - i0);
                }
            }

            private void WorkerLoop(int w)
            {
                int seen = 0;
                while (true)
                {
                    int gen;
                    int spin = 0;
                    while ((gen = Volatile.Read(ref phase)) == seen)
                    {
                        if (stopping)
                        {
                            return;
                        }

                        if (spin < 512)
                        {
                            Thread.SpinWait(32);
                            spin++;
                            continue;
                        }

                        lock (gate)
                        {
                            while (!stopping && phase == seen)
                            {
                                Monitor.Wait(gate);
                            }

                            if (stopping)
                            {
                                return;
                            }
                        }

                        spin = 0;
                    }

                    if (stopping)
                    {
                        return;
                    }

                    seen = gen;
                    try
                    {
                        ComputeChunk(w);
                    }
                    catch (Exception ex)
                    {
                        lock (gate)
                        {
                            if (workerError == null)
                            {
                                workerError = ex;
                            }

                            Monitor.PulseAll(gate);
                        }
                    }

                    if (Interlocked.Increment(ref done) == workerCount)
                    {
                        lock (gate)
                        {
                            Monitor.PulseAll(gate);
                        }
                    }
                }
            }

            private void ComputeChunk(int w)
            {
                double[] pos = p;
                double[] vel = v;
                double[] mass = m;
                double grav = g;
                bool pn = solar1Pn && vel != null;
                double muSun = grav * mass[0];
                int bodyCount = n;
                double[] dest = w == 0 ? a : buffers[w];
                int start = starts[w];
                int end = ends[w];
                for (int i = start; i < end; i++)
                {
                    double pxi = pos[3 * i];
                    double pyi = pos[3 * i + 1];
                    double pzi = pos[3 * i + 2];
                    double ax = 0d;
                    double ay = 0d;
                    double az = 0d;
                    for (int j = 0; j < bodyCount; j++)
                    {
                        if (j == i)
                        {
                            continue;
                        }

                        double dx = pos[3 * j] - pxi;
                        double dy = pos[3 * j + 1] - pyi;
                        double dz = pos[3 * j + 2] - pzi;
                        double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                        double r = Math.Sqrt(r2);
                        double f = (grav / (r2 * r)) * mass[j];
                        ax += f * dx;
                        ay += f * dy;
                        az += f * dz;
                    }

                    if (pn && i > 0)
                    {
                        double dx = pxi - pos[0];
                        double dy = pyi - pos[1];
                        double dz = pzi - pos[2];
                        double r2 = (dx * dx) + (dy * dy) + (dz * dz);
                        double r = Math.Sqrt(r2);
                        if (r2 > 0d)
                        {
                            double dvx = vel[3 * i] - vel[0];
                            double dvy = vel[3 * i + 1] - vel[1];
                            double dvz = vel[3 * i + 2] - vel[2];
                            double rv = (dx * dvx) + (dy * dvy) + (dz * dvz);
                            double v2 = (dvx * dvx) + (dvy * dvy) + (dvz * dvz);
                            double f = muSun / (SpeedOfLightSquared * r2 * r);
                            double k = (4d * muSun / r) - v2;
                            ax += f * ((k * dx) + (4d * rv * dvx));
                            ay += f * ((k * dy) + (4d * rv * dvy));
                            az += f * ((k * dz) + (4d * rv * dvz));
                        }
                    }

                    dest[3 * i] = ax;
                    dest[3 * i + 1] = ay;
                    dest[3 * i + 2] = az;
                }
            }

            public void Dispose()
            {
                stopping = true;
                lock (gate)
                {
                    phaseCounter++;
                    Volatile.Write(ref phase, phaseCounter);
                    Monitor.PulseAll(gate);
                }

                for (int i = 0; i < threads.Length; i++)
                {
                    if (threads[i] != null)
                    {
                        threads[i].Join(2000);
                    }
                }
            }
        }
    }
}
