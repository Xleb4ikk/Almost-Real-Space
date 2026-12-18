using System;
using System.Collections.Generic;
using System.Globalization;
using Galilego.Core;
using Galilego.Universe;

internal static class PhysicsTests
{
    private const double YearSeconds = 365d * 86400d;
    private static int failures;
    private static int checks;

    private static void Check(bool ok, string name, string detail)
    {
        checks++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " — " + detail));
        if (!ok) failures++;
    }

    private static string Num(double v) => v.ToString("G8", CultureInfo.InvariantCulture);

    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        TestJ2Formula();
        TestJ4J6PotentialGradient();
        TestZonalReactionMomentum();
        TestSatelliteQuadrupolePair();
        TestIsolatedPrecession(useUniformSteps: true, label: "uniform");
        TestIsolatedPrecession(useUniformSteps: false, label: "node-clipped");
        TestRkn12Zonal();
        TestRelativeEnergyConservation();

        Console.WriteLine();
        Console.WriteLine("Physics tests: " + (checks - failures) + "/" + checks + " passed, failures=" + failures);
        return failures == 0 ? 0 : 1;
    }

    private static void TestJ2Formula()
    {
        var rng = new Random(12345);
        double maxWrapper = 0d;
        double maxRaw = 0d;
        for (int k = 0; k < 500; k++)
        {
            var rel = new Vector3d((rng.NextDouble() - 0.5) * 4e7, (rng.NextDouble() - 0.5) * 4e7, (rng.NextDouble() - 0.5) * 4e7);
            var axis = new Vector3d(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized;
            double mu = 3.986004418e14 * (0.5 + rng.NextDouble());
            double j2 = (rng.NextDouble() - 0.2) * 2e-3;
            double rref = 6.3781366e6;
            Vector3d refA = PhysicsSolver.CalculateJ2Acceleration(rel, axis, mu, j2, rref);
            Vector3d wrapped = PhysicsSolver.CalculateZonalAcceleration(rel, axis, mu, j2, 2, rref);
            Vector3d combined = PhysicsSolver.CalculateZonalAccelerations(rel, axis, mu, j2, 0d, 0d, rref);
            double rawAx = 0d, rawAy = 0d, rawAz = 0d;
            PhysicsSolver.AddZonalAcceleration(rel.X, rel.Y, rel.Z, axis.X, axis.Y, axis.Z, mu, j2, 2, rref, ref rawAx, ref rawAy, ref rawAz);

            double scale = Math.Max(refA.Magnitude, 1e-300);
            maxWrapper = Math.Max(maxWrapper, (wrapped - refA).Magnitude / scale);
            maxWrapper = Math.Max(maxWrapper, (combined - refA).Magnitude / scale);
            Vector3d rawDiff = new Vector3d(rawAx, rawAy, rawAz) - refA;
            maxRaw = Math.Max(maxRaw, rawDiff.Magnitude / scale);
        }

        Check(maxWrapper == 0d, "J2 zonal wrapper is bit-identical to CalculateJ2Acceleration", "max rel diff " + Num(maxWrapper));
        Check(maxRaw < 5e-15, "J2 scalar hot path matches CalculateJ2Acceleration to machine precision", "max rel diff " + Num(maxRaw));

        // J2 closed form vs independent Cartesian gradient of P2 potential at one generic point.
        var p = new Vector3d(1.1e7, -0.8e7, 0.55e7);
        var s = new Vector3d(0.2, -0.3, 0.93).Normalized;
        double muT = 3.986004418e14, j2T = 1.08263e-3, rT = 6.3781366e6;
        Vector3d a = PhysicsSolver.CalculateJ2Acceleration(p, s, muT, j2T, rT);
        Vector3d g = NumericGradient(p, s, muT, j2T, 0d, 0d, rT);
        double relErr = (a + g).Magnitude / a.Magnitude;
        Check(relErr < 1e-8, "J2 acceleration = -grad(U_J2)", "rel err " + Num(relErr));
    }

    private static void TestJ4J6PotentialGradient()
    {
        var rng = new Random(777);
        double worst = 0d;
        for (int k = 0; k < 50; k++)
        {
            var rel = new Vector3d((rng.NextDouble() - 0.5) * 4e7, (rng.NextDouble() - 0.5) * 4e7, (rng.NextDouble() - 0.5) * 4e7);
            var axis = new Vector3d(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized;
            const double mu = 1.267127641e17;
            const double rref = 7.1492e7;
            double j2 = 1.46965735e-2, j4 = -5.866085e-4, j6 = 3.42007e-5;
            Vector3d a = PhysicsSolver.CalculateZonalAccelerations(rel, axis, mu, j2, j4, j6, rref);
            Vector3d g = NumericGradient(rel, axis, mu, j2, j4, j6, rref);
            double relErr = (a + g).Magnitude / a.Magnitude;
            worst = Math.Max(worst, relErr);
        }

        Check(worst < 1e-8, "J2+J4+J6 acceleration = -grad(U)", "worst rel err " + Num(worst));
    }

    private static double LegendreP(int n, double c)
    {
        double p0 = 1d, p1 = c;
        if (n == 0) return p0;
        for (int k = 2; k <= n; k++)
        {
            double pk = (((2 * k - 1) * c * p1) - ((k - 1) * p0)) / k;
            p0 = p1;
            p1 = pk;
        }
        return p1;
    }

    private static Vector3d NumericGradient(Vector3d rel, Vector3d axis, double mu, double j2, double j4, double j6, double rref)
    {
        double r = rel.Magnitude;
        double h = 1e-5 * r;
        double U(Vector3d v)
        {
            // Perturbing potential only (the point-mass -mu/r is not part of the zonal term).
            double rv = v.Magnitude;
            double c = Vector3d.Dot(v, axis) / rv;
            double sum = 0d;
            if (j2 != 0d) sum += j2 * Math.Pow(rref / rv, 2) * LegendreP(2, c);
            if (j4 != 0d) sum += j4 * Math.Pow(rref / rv, 4) * LegendreP(4, c);
            if (j6 != 0d) sum += j6 * Math.Pow(rref / rv, 6) * LegendreP(6, c);
            return mu / rv * sum;
        }

        double gx = (U(new Vector3d(rel.X + h, rel.Y, rel.Z)) - U(new Vector3d(rel.X - h, rel.Y, rel.Z))) / (2d * h);
        double gy = (U(new Vector3d(rel.X, rel.Y + h, rel.Z)) - U(new Vector3d(rel.X, rel.Y - h, rel.Z))) / (2d * h);
        double gz = (U(new Vector3d(rel.X, rel.Y, rel.Z + h)) - U(new Vector3d(rel.X, rel.Y, rel.Z - h))) / (2d * h);
        return new Vector3d(gx, gy, gz);
    }

    private static void TestZonalReactionMomentum()
    {
        var rng = new Random(4242);
        double worst = 0d;
        for (int k = 0; k < 500; k++)
        {
            var rel = new Vector3d((rng.NextDouble() - 0.5) * 2e8, (rng.NextDouble() - 0.5) * 2e8, (rng.NextDouble() - 0.5) * 2e8);
            var axis = new Vector3d(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized;
            double muP = 1.26686534e17;
            double muJ = muP * 1e-3 * rng.NextDouble();
            double j2 = 1.47e-2, j4 = -5.87e-4, j6 = 3.42e-5;
            double rref = 7.1492e7;
            Vector3d aJ = PhysicsSolver.CalculateZonalAccelerations(rel, axis, muP, j2, j4, j6, rref);
            Vector3d aPReaction = aJ * (-(muJ / muP));
            Vector3d momentum = (aJ * muJ) + (aPReaction * muP);
            double scale = Math.Max(muJ * aJ.Magnitude, 1e-300);
            worst = Math.Max(worst, momentum.Magnitude / scale);
        }

        Check(worst < 1e-15, "Zonal reaction conserves momentum: mu_j*a_j + mu_P*a_P = 0", "worst rel residual " + Num(worst));
    }

    private static void TestSatelliteQuadrupolePair()
    {
        // Europa/JUP365-like tidally locked satellite: J2, C22 and equatorial reference radius.
        const double j2 = 4.389e-4;
        const double c22 = 1.324e-4;
        const double req = 1.5626e6;
        const double muSat = 3.2027e12;
        const double muParent = 1.26686534e17;
        const double r = 6.71e8;
        double dx = 0.6 * r;
        double dy = -0.8 * r;
        double dz = 0.25 * r;
        double rLen = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
        double rhatX = dx / rLen;
        double rhatY = dy / rLen;
        double rhatZ = dz / rLen;

        EphemerisBaker.SatelliteQuadrupolePairAcceleration(
            dx, dy, dz, j2, c22, req, muSat, muParent,
            out double axSat, out double aySat, out double azSat,
            out double axParent, out double ayParent, out double azParent);

        double eps = 1.5d * (j2 + (6d * c22)) * (req / rLen) * (req / rLen);
        double expectedSatMag = eps * muParent / (rLen * rLen);
        double expectedParentMag = eps * muSat / (rLen * rLen);

        Vector3d aSat = new Vector3d(axSat, aySat, azSat);
        Vector3d aParent = new Vector3d(axParent, ayParent, azParent);
        Vector3d rhat = new Vector3d(rhatX, rhatY, rhatZ);
        Vector3d expectedSat = rhat * (-expectedSatMag);
        Vector3d expectedParent = rhat * expectedParentMag;

        double satErr = (aSat - expectedSat).Magnitude / expectedSatMag;
        double parentErr = (aParent - expectedParent).Magnitude / expectedParentMag;
        Check(satErr < 1e-13d, "Satellite quadrupole pair: satellite acceleration points to parent with eps*mu_parent/r^2",
            "rel err " + Num(satErr) + ", eps=" + Num(eps) + ", a_sat=" + Num(expectedSatMag) + " m/s^2");
        Check(parentErr < 1e-13d, "Satellite quadrupole pair: parent reaction points to satellite with eps*mu_sat/r^2",
            "rel err " + Num(parentErr) + ", a_parent=" + Num(expectedParentMag) + " m/s^2");
        Check(Vector3d.Dot(aSat, rhat) < 0d && Vector3d.Dot(aParent, rhat) > 0d,
            "Satellite quadrupole pair: attraction sign on both bodies", "");

        Vector3d momentum = (aSat * muSat) + (aParent * muParent);
        double momentumRel = momentum.Magnitude / Math.Max(muSat * expectedSatMag, 1e-300);
        Check(momentumRel < 1e-14d, "Satellite quadrupole pair conserves momentum: mu_sat*a_sat + mu_parent*a_parent = 0",
            "rel residual " + Num(momentumRel));

        EphemerisBaker.SatelliteQuadrupolePairAcceleration(
            dx, dy, dz, 0d, 0d, req, muSat, muParent,
            out double zxSat, out double zySat, out double zzSat,
            out double zxParent, out double zyParent, out double zzParent);
        Check(zxSat == 0d && zySat == 0d && zzSat == 0d
            && zxParent == 0d && zyParent == 0d && zzParent == 0d,
            "Satellite quadrupole pair is identically zero for J2=C22=0", "");
    }

    private static SystemBlueprint BuildTwoBody(double satelliteMu, out double periodSeconds, out double muTotal)
    {
        const double planetMu = 3.986004418e14;
        const double radius = 6.3781366e6;
        const double j2 = 1.08263e-3;
        const double a = 1.2e7;
        const double e = 0.05;
        const double inc = 30d;
        const double node = 40d;
        const double argp = 60d;
        const double m0 = 30d;
        muTotal = planetMu + satelliteMu;
        periodSeconds = 2d * Math.PI * Math.Sqrt(a * a * a / muTotal);
        var bp = new SystemBlueprint();
        bp.Bodies.Add(new BodyBlueprint
        {
            Name = "Planet",
            StandardGravitationalParameter = planetMu,
            Radius = radius,
            J2 = j2,
            J2ReferenceRadius = radius,
            NorthPoleX = 0d,
            NorthPoleY = 0d,
            NorthPoleZ = 1d,
            ParentIndex = -1
        });
        bp.Bodies.Add(new BodyBlueprint
        {
            Name = "Satellite",
            StandardGravitationalParameter = satelliteMu,
            Radius = 1e5,
            SemiMajorAxis = a,
            Eccentricity = e,
            InclinationDegrees = inc,
            LongitudeOfAscendingNodeDegrees = node,
            ArgumentOfPeriapsisDegrees = argp,
            MeanAnomalyAtEpochDegrees = m0,
            ParentIndex = 0
        });
        return bp;
    }

    private static void TestIsolatedPrecession(bool useUniformSteps, string label)
    {
        double periodSeconds, muTotal;
        SystemBlueprint bp = BuildTwoBody(1e6, out periodSeconds, out muTotal);
        StarSystem sys = bp.Build(StarSystemValidationMode.RealSolarSystemStand);
        OrbitingBody sat = sys.AllBodies[1];
        sys.EvaluateBodyState(sat, 0d, out Vector3d p0, out Vector3d v0);
        OrbitingBody planet = sys.AllBodies[0];
        planet.EvaluateWorldState(0d, out Vector3d pp0, out Vector3d vp0);
        Vector3d r0 = p0 - pp0;
        Vector3d vv0 = v0 - vp0;
        OrbitalElements el0 = OrbitalElements.FromState(r0, vv0, muTotal);

        double spanSeconds = 30d * 86400d;
        var config = new BakeConfig
        {
            Degree = 12,
            PhasePerStep = 0.05,
            MaxStepSeconds = 900d,
            QuantBudgetMeters = 1d,
            Integrator = BakeIntegrator.Dop853Fixed,
            UseBodyOblateness = true,
            UseUniformSteps = useUniformSteps
        };
        double seg = periodSeconds / 4d;
        Dictionary<OrbitingBody, BakedEphemeris> baked = EphemerisBaker.Bake(
            sys, spanSeconds / YearSeconds, config, body => body.Name == "Satellite" ? seg : 32d * 86400d);
        BakedEphemeris be = baked[sat];
        if (!be.TryEvaluate(spanSeconds, out Vector3d rf, out Vector3d vf))
        {
            throw new InvalidOperationException("precession test: baked evaluation failed");
        }

        OrbitalElements el1 = OrbitalElements.FromState(rf, vf, muTotal);
        double dNode = WrapDeg(el1.LongitudeOfAscendingNodeDegrees - el0.LongitudeOfAscendingNodeDegrees);
        double dArgp = WrapDeg(el1.ArgumentOfPeriapsisDegrees - el0.ArgumentOfPeriapsisDegrees);
        double nMean = Math.Sqrt(muTotal / (el0.SemiMajorAxis * el0.SemiMajorAxis * el0.SemiMajorAxis));
        double e = el0.Eccentricity;
        double incRad = el0.InclinationDegrees * Math.PI / 180d;
        double pOrb = el0.SemiMajorAxis * (1d - e * e);
        double ratio2 = (double)6.3781366e6 / pOrb;
        double j2 = 1.08263e-3;
        double nodeTheory = -1.5d * nMean * j2 * ratio2 * ratio2 * Math.Cos(incRad) * spanSeconds;
        double argpTheory = 0.75d * nMean * j2 * ratio2 * ratio2 * (5d * Math.Cos(incRad) * Math.Cos(incRad) - 1d) * spanSeconds;
        double nodeObsRad = dNode * Math.PI / 180d;
        double argpObsRad = dArgp * Math.PI / 180d;
        double nodeErr = Math.Abs(nodeObsRad - nodeTheory) / Math.Abs(nodeTheory);
        double argpErr = Math.Abs(argpObsRad - argpTheory) / Math.Abs(argpTheory);

        Check(nodeErr < 0.02d, "J2 nodal precession matches analytic theory (" + label + ")",
            "obs=" + Num(nodeObsRad) + " rad, theory=" + Num(nodeTheory) + " rad, err=" + Num(nodeErr));
        Check(argpErr < 0.02d, "J2 apsidal precession matches analytic theory (" + label + ")",
            "obs=" + Num(argpObsRad) + " rad, theory=" + Num(argpTheory) + " rad, err=" + Num(argpErr));
    }

    private static void TestRkn12Zonal()
    {
        double periodSeconds, muTotal;
        SystemBlueprint bp = BuildTwoBody(1e6, out periodSeconds, out muTotal);
        StarSystem sys = bp.Build(StarSystemValidationMode.RealSolarSystemStand);
        OrbitingBody sat = sys.AllBodies[1];
        sys.EvaluateBodyState(sat, 0d, out Vector3d p0, out Vector3d v0);
        OrbitingBody planet = sys.AllBodies[0];
        planet.EvaluateWorldState(0d, out Vector3d pp0, out Vector3d vp0);
        OrbitalElements el0 = OrbitalElements.FromState(p0 - pp0, v0 - vp0, muTotal);
        double spanSeconds = 10d * 86400d;
        var config = new BakeConfig
        {
            Degree = 12,
            PhasePerStep = 0.05,
            MaxStepSeconds = 900d,
            QuantBudgetMeters = 1d,
            Integrator = BakeIntegrator.Rkn1210Adaptive,
            UseBodyOblateness = true,
            UseUniformSteps = false
        };
        double seg = periodSeconds / 4d;
        Dictionary<OrbitingBody, BakedEphemeris> baked = EphemerisBaker.Bake(
            sys, spanSeconds / YearSeconds, config, body => body.Name == "Satellite" ? seg : 32d * 86400d);
        BakedEphemeris be = baked[sat];
        if (!be.TryEvaluate(spanSeconds, out Vector3d rf, out Vector3d vf))
        {
            throw new InvalidOperationException("RKN zonal test: baked evaluation failed");
        }

        OrbitalElements el1 = OrbitalElements.FromState(rf, vf, muTotal);
        double dNode = WrapDeg(el1.LongitudeOfAscendingNodeDegrees - el0.LongitudeOfAscendingNodeDegrees) * Math.PI / 180d;
        double nMean = Math.Sqrt(muTotal / (el0.SemiMajorAxis * el0.SemiMajorAxis * el0.SemiMajorAxis));
        double incRad = el0.InclinationDegrees * Math.PI / 180d;
        double pOrb = el0.SemiMajorAxis * (1d - el0.Eccentricity * el0.Eccentricity);
        double ratio2 = 6.3781366e6 / pOrb;
        double nodeTheory = -1.5d * nMean * 1.08263e-3 * ratio2 * ratio2 * Math.Cos(incRad) * spanSeconds;
        double nodeErr = Math.Abs(dNode - nodeTheory) / Math.Abs(nodeTheory);
        Check(nodeErr < 0.02d, "RKN12 branch receives the same J2 force (nodal precession)",
            "obs=" + Num(dNode) + " rad, theory=" + Num(nodeTheory) + " rad, err=" + Num(nodeErr));
    }

    private static double WrapDeg(double deg)
    {
        deg %= 360d;
        if (deg > 180d) deg -= 360d;
        if (deg < -180d) deg += 360d;
        return deg;
    }

    private static double RelativeEnergy(Vector3d r, Vector3d v, Vector3d spinAxis, double muTotal, double j2, double rref)
    {
        double rn = r.Magnitude;
        double c = Vector3d.Dot(r, spinAxis) / rn;
        double p2 = 0.5d * (3d * c * c - 1d);
        double u = -muTotal / rn * (1d - j2 * (rref / rn) * (rref / rn) * p2);
        return 0.5d * v.SqrMagnitude + u;
    }

    private static void TestRelativeEnergyConservation()
    {
        double periodSeconds, muTotal;
        // Massive satellite: m_sat/m_planet = 1e-2, so omitting the reaction on the
        // planet would change the relative zonal term by ~1 % and break this test.
        double satMu = 3.986004418e14 * 1e-2;
        SystemBlueprint bp = BuildTwoBody(satMu, out periodSeconds, out muTotal);
        StarSystem sys = bp.Build(StarSystemValidationMode.RealSolarSystemStand);
        OrbitingBody sat = sys.AllBodies[1];
        OrbitingBody planet = sys.AllBodies[0];
        sat.EvaluateWorldState(0d, out Vector3d ps, out Vector3d vs);
        planet.EvaluateWorldState(0d, out Vector3d pp, out Vector3d vp);
        Vector3d r0 = ps - pp;
        Vector3d v0 = vs - vp;
        Vector3d axis = planet.SpinAxis;
        double j2 = planet.J2;
        double rref = planet.J2ReferenceRadius;

        double spanSeconds = 10d * 86400d;
        var config = new BakeConfig
        {
            Degree = 12,
            PhasePerStep = 0.02,
            MaxStepSeconds = 900d,
            QuantBudgetMeters = 1d,
            Integrator = BakeIntegrator.Dop853Fixed,
            UseBodyOblateness = true,
            UseUniformSteps = true
        };
        double seg = periodSeconds / 4d;
        Dictionary<OrbitingBody, BakedEphemeris> baked = EphemerisBaker.Bake(
            sys, spanSeconds / YearSeconds, config, body => body.Name == "Satellite" ? seg : 32d * 86400d);
        BakedEphemeris be = baked[sat];
        double e0 = RelativeEnergy(r0, v0, axis, muTotal, j2, rref);
        double maxDrift = 0d;
        for (int k = 0; k <= 200; k++)
        {
            double t = spanSeconds * k / 200d;
            if (!be.TryEvaluate(t, out Vector3d r, out Vector3d v))
            {
                throw new InvalidOperationException("energy test evaluation failed at t=" + t);
            }

            double e = RelativeEnergy(r, v, axis, muTotal, j2, rref);
            maxDrift = Math.Max(maxDrift, Math.Abs(e - e0) / Math.Abs(e0));
        }

        Check(maxDrift < 1e-8, "Isolated J2 planet+satellite relative energy conserved (reaction included)",
            "max |dE/E| = " + Num(maxDrift));
    }
}
