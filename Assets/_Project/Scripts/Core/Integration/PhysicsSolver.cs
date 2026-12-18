using System;
using System.Collections.Generic;

namespace Galilego.Core
{
    public static class PhysicsSolver
    {
        public const double GravitationalConstant = 6.67430e-11d;

        public static double MassToStandardGravitationalParameter(double mass)
        {
            return GravitationalConstant * mass;
        }

        public static double StandardGravitationalParameterToMass(double standardGravitationalParameter)
        {
            return standardGravitationalParameter / GravitationalConstant;
        }

        public static Vector3d CalculateAcceleration(Vector3d currentPos, Vector3d anchorPos, double anchorMass)
        {
            return CalculateAccelerationFromStandardGravitationalParameter(
                currentPos,
                anchorPos,
                MassToStandardGravitationalParameter(anchorMass));
        }

        /// <summary>
        /// Purely numerical floor against division by zero in trial RK substages.
        /// No physical meaning: the touch-down event must stop the ship earlier;
        /// this floor is the last safeguard against Inf/NaN, not a model.
        /// </summary>
        public const double NumericalFloorSqrDistance = 1e-6d;

        /// <summary>
        /// Zonal harmonics (J2/J4/J6) are applied only closer than this many reference radii:
        /// the term falls as 1/r⁴ for J2, so beyond ~100 R it is far below 1e-6 of the point-mass
        /// pull for Earth-like J2. 50 R used to exclude the Earth–Moon pair (60.3 R_E) and
        /// Saturn–Iapetus (59.1 R_S) even though both satellites secularly need the quadrupole;
        /// 100 R keeps the ship field and the n-body ephemeris field identical.
        /// </summary>
        public const double J2CutoffRadii = 100d;

        /// <summary>
        /// Acceleration from the second zonal harmonic of a body (equatorial bulge), in vector form
        /// (no basis needed): a = -(3/2)·J2·μ·R²/r⁵ · [ (1 − 5·zc²/r²)·ρ + 2·zc·ẑ ],
        /// ρ = shipPos − bodyPos, zc = ρ·ẑ, ẑ = unit spin axis, R = equatorial reference radius.
        /// Added ON TOP of the point-mass term; returns zero beyond J2CutoffRadii·R.
        /// </summary>
        public static Vector3d CalculateJ2Acceleration(
            Vector3d relativePosition, Vector3d spinAxisUnit, double standardGravitationalParameter, double j2, double referenceRadius)
        {
            if (j2 == 0d || referenceRadius <= 0d || standardGravitationalParameter == 0d)
            {
                return Vector3d.Zero;
            }

            double r2 = relativePosition.SqrMagnitude;
            double cutoff = J2CutoffRadii * referenceRadius;
            if (r2 < NumericalFloorSqrDistance || r2 > cutoff * cutoff)
            {
                return Vector3d.Zero;
            }

            double r = Math.Sqrt(r2);
            double zc = Vector3d.Dot(relativePosition, spinAxisUnit);
            double k = -1.5d * j2 * standardGravitationalParameter * referenceRadius * referenceRadius / (r2 * r2 * r);
            return (relativePosition * ((1d - (5d * zc * zc / r2)) * k)) + (spinAxisUnit * (2d * zc * k));
        }

        /// <summary>
        /// Acceleration from one zonal harmonic J_n (even n >= 2) of a body, added ON TOP of
        /// the point-mass term. Vector form from the Legendre expansion of the external
        /// potential U = -μ/r·[1 − Σ J_n·(R/r)^n·P_n(z/r)] (JPL/NASA gravity-field
        /// convention; same form as JplAccZonal in Tools/P1bTests/Study/jpl/Jpl1Pn.cs):
        ///   a = μ·J_n·R^n / r^(n+3) · [ (n+1)·P_n(c)·ρ − r·P'_n(c)·(s − c·ρ/r) ],
        /// where ρ = r_body − r_center, c = (ρ·s)/r, s = unit north pole.
        /// n = 2 delegates to the exact closed form <see cref="CalculateJ2Acceleration"/> so
        /// that J2-only results are bit-for-bit identical to the ship field.
        /// </summary>
        public static Vector3d CalculateZonalAcceleration(
            Vector3d relativePosition, Vector3d spinAxisUnit, double standardGravitationalParameter,
            double jn, int degree, double referenceRadius)
        {
            if (jn == 0d || referenceRadius <= 0d || standardGravitationalParameter == 0d)
            {
                return Vector3d.Zero;
            }

            if (degree == 2)
            {
                return CalculateJ2Acceleration(relativePosition, spinAxisUnit, standardGravitationalParameter, jn, referenceRadius);
            }

            if (degree < 2 || (degree & 1) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(degree), degree, "Zonal harmonic degree must be an even integer >= 2.");
            }

            double ax = 0d;
            double ay = 0d;
            double az = 0d;
            AddZonalAcceleration(
                relativePosition.X, relativePosition.Y, relativePosition.Z,
                spinAxisUnit.X, spinAxisUnit.Y, spinAxisUnit.Z,
                standardGravitationalParameter, jn, degree, referenceRadius,
                ref ax, ref ay, ref az);
            return new Vector3d(ax, ay, az);
        }

        /// <summary>
        /// Scalar hot-path version of <see cref="CalculateZonalAcceleration"/>: adds the zonal
        /// acceleration of a center body on a target at relative vector (dx,dy,dz) to
        /// (ax,ay,az). J2 uses the exact closed-form arithmetic of CalculateJ2Acceleration;
        /// J4/J6 use the Legendre polynomial recurrence. Returns without touching the
        /// accumulators outside the shared J2CutoffRadii·R cutoff or at the numerical floor.
        /// </summary>
        public static void AddZonalAcceleration(
            double dx, double dy, double dz,
            double sx, double sy, double sz,
            double standardGravitationalParameter, double jn, int degree, double referenceRadius,
            ref double ax, ref double ay, ref double az)
        {
            if (jn == 0d || referenceRadius <= 0d || standardGravitationalParameter == 0d)
            {
                return;
            }

            double r2 = (dx * dx) + (dy * dy) + (dz * dz);
            double cutoff = J2CutoffRadii * referenceRadius;
            if (r2 < NumericalFloorSqrDistance || r2 > cutoff * cutoff)
            {
                return;
            }

            if (degree == 2)
            {
                double r = Math.Sqrt(r2);
                double zc = (dx * sx) + (dy * sy) + (dz * sz);
                double k = -1.5d * jn * standardGravitationalParameter * referenceRadius * referenceRadius / (r2 * r2 * r);
                double radialScale = (1d - (5d * zc * zc / r2)) * k;
                double axialScale = 2d * zc * k;
                ax += (dx * radialScale) + (sx * axialScale);
                ay += (dy * radialScale) + (sy * axialScale);
                az += (dz * radialScale) + (sz * axialScale);
                return;
            }

            double rr = Math.Sqrt(r2);
            double c = ((dx * sx) + (dy * sy) + (dz * sz)) / rr;
            Legendre(degree, c, out double pn, out double dpn);
            double rn = Math.Pow(referenceRadius / rr, degree);
            double factor = standardGravitationalParameter * jn * rn / (r2 * rr);
            double first = (degree + 1d) * pn;
            double second = rr * dpn;
            double bx = (first * dx) - (second * (sx - (c * dx / rr)));
            double by = (first * dy) - (second * (sy - (c * dy / rr)));
            double bz = (first * dz) - (second * (sz - (c * dz / rr)));
            ax += factor * bx;
            ay += factor * by;
            az += factor * bz;
        }

        /// <summary>Sum of the J2, J4 and J6 zonal terms of one body.</summary>
        public static Vector3d CalculateZonalAccelerations(
            Vector3d relativePosition, Vector3d spinAxisUnit, double standardGravitationalParameter,
            double j2, double j4, double j6, double referenceRadius)
        {
            double ax = 0d;
            double ay = 0d;
            double az = 0d;
            AddZonalAccelerations(
                relativePosition.X, relativePosition.Y, relativePosition.Z,
                spinAxisUnit.X, spinAxisUnit.Y, spinAxisUnit.Z,
                standardGravitationalParameter, j2, j4, j6, referenceRadius,
                ref ax, ref ay, ref az);
            return new Vector3d(ax, ay, az);
        }

        /// <summary>Scalar hot-path sum of the J2, J4 and J6 zonal terms of one body.</summary>
        public static void AddZonalAccelerations(
            double dx, double dy, double dz,
            double sx, double sy, double sz,
            double standardGravitationalParameter, double j2, double j4, double j6, double referenceRadius,
            ref double ax, ref double ay, ref double az)
        {
            AddZonalAcceleration(dx, dy, dz, sx, sy, sz, standardGravitationalParameter, j2, 2, referenceRadius, ref ax, ref ay, ref az);
            AddZonalAcceleration(dx, dy, dz, sx, sy, sz, standardGravitationalParameter, j4, 4, referenceRadius, ref ax, ref ay, ref az);
            AddZonalAcceleration(dx, dy, dz, sx, sy, sz, standardGravitationalParameter, j6, 6, referenceRadius, ref ax, ref ay, ref az);
        }

        private static void Legendre(int degree, double c, out double pn, out double dpn)
        {
            double p0 = 1d;
            double p1 = c;
            double d0 = 0d;
            double d1 = 1d;
            for (int k = 2; k <= degree; k++)
            {
                double pk = ((((2d * k) - 1d) * c * p1) - ((k - 1d) * p0)) / k;
                double dk = ((((2d * k) - 1d) * (p1 + (c * d1))) - ((k - 1d) * d0)) / k;
                p0 = p1;
                p1 = pk;
                d0 = d1;
                d1 = dk;
            }

            pn = p1;
            dpn = d1;
        }

        /// <summary>
        /// Geometric "inside body" predicate: sqrDistance &lt; radius².
        /// Separate from the numerical floor above — it does not replace acceleration
        /// with zero, it arms AltitudeCrossingDetector (Falling/Touchdown).
        /// </summary>
        public static bool IsInsideBodySqr(double sqrDistance, double bodyRadius)
        {
            if (bodyRadius <= 0d)
            {
                return false;
            }

            return sqrDistance < bodyRadius * bodyRadius;
        }

        /// <summary>
        /// Computes gravitational acceleration from a single body.
        ///
        /// NOTE: The math must match AccelerationEvaluator.BodyGravity (Burst double3
        /// version, not present in this repo — parity is not verified automatically,
        /// see T34). The formula both sides must share:
        /// - NumericalFloorSqrDistance = 1e-6 m² (only guards r=0)
        /// - a = (bodyPos - shipPos) * (μ / r³)
        /// </summary>
        public static Vector3d CalculateAccelerationFromStandardGravitationalParameter(
            Vector3d currentPos,
            Vector3d anchorPos,
            double standardGravitationalParameter)
        {
            if (standardGravitationalParameter == 0d)
            {
                return Vector3d.Zero;
            }

            Vector3d offset = anchorPos - currentPos;
            double sqrDistance = offset.SqrMagnitude;

            if (sqrDistance < NumericalFloorSqrDistance)
            {
                return Vector3d.Zero;
            }

            double inverseDistance = 1d / Math.Sqrt(sqrDistance);
            double inverseDistanceCubed = inverseDistance / sqrDistance;
            double accelerationScale = standardGravitationalParameter * inverseDistanceCubed;

            return offset * accelerationScale;
        }

        /// <summary>
        /// Variant for the planner/preview (Lambert/porkchop), where there is no ship
        /// and no event can fire. false = point inside the body (by radius); the
        /// trajectory candidate is marked invalid instead of silently zeroed.
        /// Finiteness is guaranteed: below the numerical floor it is also false.
        /// </summary>
        public static bool TryCalculateAccelerationFromStandardGravitationalParameter(
            Vector3d currentPos,
            Vector3d anchorPos,
            double standardGravitationalParameter,
            double bodyRadius,
            out Vector3d acceleration)
        {
            Vector3d offset = anchorPos - currentPos;
            double sqrDistance = offset.SqrMagnitude;

            if (sqrDistance < NumericalFloorSqrDistance || IsInsideBodySqr(sqrDistance, bodyRadius))
            {
                acceleration = Vector3d.Zero;
                return false;
            }

            if (standardGravitationalParameter == 0d)
            {
                acceleration = Vector3d.Zero;
                return true;
            }

            double inverseDistance = 1d / Math.Sqrt(sqrDistance);
            double inverseDistanceCubed = inverseDistance / sqrDistance;
            acceleration = offset * (standardGravitationalParameter * inverseDistanceCubed);
            return acceleration.IsFinite;
        }

        [Obsolete("Legacy B9 cluster: gravity now flows through StarSystem.EvaluateShipAcceleration into SpacecraftPhysics. Chain: StepShip -> OrbitIntegrator -> RK4/CelestialBody.")]
#pragma warning disable 0618 // Legacy B9 cluster: internal delegation within obsolete surface.
        public static Vector3d CalculateAcceleration(Vector3d currentPos, List<CelestialBody> anchors)
        {
            if (anchors == null)
            {
                throw new ArgumentNullException(nameof(anchors));
            }

            Vector3d totalAcceleration = Vector3d.Zero;

            for (int i = 0; i < anchors.Count; i++)
            {
                CelestialBody anchor = anchors[i];

                if (anchor == null || anchor.Mass == 0d)
                {
                    continue;
                }

                totalAcceleration += CalculateAccelerationFromStandardGravitationalParameter(
                    currentPos,
                    anchor.Position,
                    anchor.StandardGravitationalParameter);
            }

            return totalAcceleration;
        }
#pragma warning restore 0618

        [Obsolete("Legacy B9 cluster: use SpacecraftPhysics (SpacecraftOrbitIntegrator). Chain: StepShip -> OrbitIntegrator -> RK4/CelestialBody.")]
#pragma warning disable 0618 // Legacy B9 cluster: internal delegation within obsolete surface.
        public static IntegrationResult IntegrateRK4(CelestialBody currentBody, List<CelestialBody> anchors, double dt)
        {
            if (currentBody == null)
            {
                throw new ArgumentNullException(nameof(currentBody));
            }

            if (anchors == null)
            {
                throw new ArgumentNullException(nameof(anchors));
            }

            Vector3d position = currentBody.Position;
            Vector3d velocity = currentBody.Velocity;
            double halfDt = dt * 0.5d;
            double sixthDt = dt / 6d;

            Vector3d k1Position = velocity;
            Vector3d k1Velocity = CalculateAcceleration(position, anchors);

            Vector3d k2Position = velocity + (k1Velocity * halfDt);
            Vector3d k2Velocity = CalculateAcceleration(position + (k1Position * halfDt), anchors);

            Vector3d k3Position = velocity + (k2Velocity * halfDt);
            Vector3d k3Velocity = CalculateAcceleration(position + (k2Position * halfDt), anchors);

            Vector3d k4Position = velocity + (k3Velocity * dt);
            Vector3d k4Velocity = CalculateAcceleration(position + (k3Position * dt), anchors);

            Vector3d newPosition = position + ((k1Position + (2d * k2Position) + (2d * k3Position) + k4Position) * sixthDt);
            Vector3d newVelocity = velocity + ((k1Velocity + (2d * k2Velocity) + (2d * k3Velocity) + k4Velocity) * sixthDt);

            return new IntegrationResult(newPosition, newVelocity);
        }
#pragma warning restore 0618

        [Obsolete("Legacy B9 cluster: use SpacecraftPhysics (SpacecraftOrbitIntegrator). Chain: StepShip -> OrbitIntegrator -> RK4/CelestialBody.")]
#pragma warning disable 0618 // Legacy B9 cluster: internal delegation within obsolete surface.
        public static IntegrationResult RK4(CelestialBody currentBody, List<CelestialBody> anchors, double dt)
        {
            return IntegrateRK4(currentBody, anchors, dt);
        }
#pragma warning restore 0618

        [Obsolete("Legacy B9 cluster: use SpacecraftPhysics (SpacecraftOrbitIntegrator). Chain: StepShip -> OrbitIntegrator -> RK4/CelestialBody.")]
#pragma warning disable 0618 // Legacy B9 cluster: internal delegation within obsolete surface.
        public static IntegrationResult RK4(
            CelestialBody currentBody,
            double currentTimeSeconds,
            double dt,
            Func<Vector3d, double, Vector3d> accelerationProvider)
        {
            if (currentBody == null)
            {
                throw new ArgumentNullException(nameof(currentBody));
            }

            return RK4(currentBody.Position, currentBody.Velocity, currentTimeSeconds, dt, accelerationProvider);
        }
#pragma warning restore 0618

        [Obsolete("Legacy B9 cluster: use SpacecraftPhysics (SpacecraftOrbitIntegrator). Chain: StepShip -> OrbitIntegrator -> RK4/CelestialBody.")]
        public static IntegrationResult RK4(
            Vector3d position,
            Vector3d velocity,
            double currentTimeSeconds,
            double dt,
            Func<Vector3d, double, Vector3d> accelerationProvider)
        {
            if (accelerationProvider == null)
            {
                throw new ArgumentNullException(nameof(accelerationProvider));
            }

            double halfDt = dt * 0.5d;
            double sixthDt = dt / 6d;

            Vector3d k1Position = velocity;
            Vector3d k1Velocity = accelerationProvider(position, currentTimeSeconds);

            Vector3d k2Position = velocity + (k1Velocity * halfDt);
            Vector3d k2Velocity = accelerationProvider(position + (k1Position * halfDt), currentTimeSeconds + halfDt);

            Vector3d k3Position = velocity + (k2Velocity * halfDt);
            Vector3d k3Velocity = accelerationProvider(position + (k2Position * halfDt), currentTimeSeconds + halfDt);

            Vector3d k4Position = velocity + (k3Velocity * dt);
            Vector3d k4Velocity = accelerationProvider(position + (k3Position * dt), currentTimeSeconds + dt);

            Vector3d newPosition = position + ((k1Position + (2d * k2Position) + (2d * k3Position) + k4Position) * sixthDt);
            Vector3d newVelocity = velocity + ((k1Velocity + (2d * k2Velocity) + (2d * k3Velocity) + k4Velocity) * sixthDt);

            return new IntegrationResult(newPosition, newVelocity);
        }
    }
}
