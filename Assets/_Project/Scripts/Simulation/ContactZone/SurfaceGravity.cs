using Galilego.Core;
using Galilego.Universe;

namespace Galilego.Simulation.ContactZone
{
    /// <summary>
    /// The ONE definition of "weight" on a body's surface, shared by the contact zone (PhysX frame gravity)
    /// and the walking player. Effective acceleration of a site frame, in its axes (east, north, up):
    /// total gravity at the origin (ALL bodies as point masses + the root-frame indirect term; no J2, see below)
    /// − acceleration of the frame origin (the planet's own acceleration) − centrifugal term of the planet's spin.
    ///
    /// Why all bodies: the planet's acceleration (finite difference of its velocity) contains the star's pull
    /// (~6e-3 m/s² at 1 AU). Subtracting it from the planet's gravity alone (as before) left a spurious uniform
    /// "away from the star" acceleration of that size; with the star's own pull included only the true tidal
    /// term (~5e-7 m/s²) remains. Coriolis is not modeled (order ω·v ≈ 1e-3 m/s² on landing).
    /// </summary>
    public static class SurfaceGravity
    {
        /// <summary>
        /// Half-width of the finite difference used for the origin's acceleration (s).
        /// Central in the interior; one-sided in the first/last half-width of a baked product,
        /// where a central difference would query outside [T0, End].
        /// </summary>
        private const double DifferenceHalfWidthSeconds = 0.5d;

        public static Vector3d EffectiveLocal(StarSystem system, OrbitingBody body, SiteFrame f, double t)
        {
            Vector3d origin = f.Origin;
            body.EvaluateWorldState(t, out Vector3d bodyPosition, out Vector3d velocityAt);

            // A baked ephemeris is a finite product: a central difference at its first or
            // last half-width would query outside [T0, End] and throw. Use a one-sided
            // difference at those two edges; the truncation error is O(h) only in the
            // first/last half-second of the product and the acceleration is smooth there.
            double half = DifferenceHalfWidthSeconds;
            double start = body.Baked != null ? body.Baked.T0Seconds : double.NegativeInfinity;
            double end = body.Baked != null ? body.Baked.EndSeconds : double.PositiveInfinity;
            Vector3d frameAcceleration;
            if (t - half < start)
            {
                body.EvaluateWorldState(t + half, out _, out Vector3d velocityAfter);
                frameAcceleration = (velocityAfter - velocityAt) * (1d / half);
            }
            else if (t + half > end)
            {
                body.EvaluateWorldState(t - half, out _, out Vector3d velocityBefore);
                frameAcceleration = (velocityAt - velocityBefore) * (1d / half);
            }
            else
            {
                body.EvaluateWorldState(t - half, out _, out Vector3d velocityBefore);
                body.EvaluateWorldState(t + half, out _, out Vector3d velocityAfter);
                frameAcceleration = (velocityAfter - velocityBefore) * (1d / (2d * half));
            }

            // Point masses (no J2): the ground is a sphere, and J2 over a sphere flips the equator/pole sign of weight.
            Vector3d gravity = system.EvaluateShipAccelerationCached(origin, t, includeOblateness: false);

            Vector3d w = f.AngularVelocity;
            Vector3d centrifugal = Vector3d.Cross(w, Vector3d.Cross(w, origin - bodyPosition));

            Vector3d effective = gravity - frameAcceleration - centrifugal;
            return new Vector3d(Vector3d.Dot(effective, f.East), Vector3d.Dot(effective, f.North), Vector3d.Dot(effective, f.Up));
        }
    }
}
