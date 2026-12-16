using System;

namespace Galilego.Universe
{
    /// <summary>
    /// Tiny double-precision 3-vector for the weather model. The weather model is
    /// deliberately free of UnityEngine so it can be unit-tested outside the editor
    /// and evaluated on worker threads.
    /// </summary>
    internal struct WVec3
    {
        public double X;
        public double Y;
        public double Z;

        public WVec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double Dot(WVec3 o)
        {
            return (X * o.X) + (Y * o.Y) + (Z * o.Z);
        }

        public double Length
        {
            get { return Math.Sqrt((X * X) + (Y * Y) + (Z * Z)); }
        }

        public WVec3 Normalized
        {
            get
            {
                double l = Length;
                return l > 1e-300 ? new WVec3(X / l, Y / l, Z / l) : new WVec3(0d, 1d, 0d);
            }
        }

        public static WVec3 operator +(WVec3 a, WVec3 b)
        {
            return new WVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        public static WVec3 operator -(WVec3 a, WVec3 b)
        {
            return new WVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static WVec3 operator *(WVec3 a, double s)
        {
            return new WVec3(a.X * s, a.Y * s, a.Z * s);
        }
    }

    /// <summary>
    /// Math helpers shared by the weather model: smooth shaping functions, a counter-
    /// based hash (deterministic across platforms and threads) and 3D value noise.
    ///
    /// Body-frame convention (the same one the cloud shader and EarthMask use):
    /// +Y is the spin axis, longitude L runs (cos L, 0, -sin L), so
    ///   up    = (cos φ cos L,  sin φ, -cos φ sin L)
    ///   east  = (-sin L, 0, -cos L)
    ///   north = (-sin φ cos L, cos φ, sin φ sin L)
    /// and east × north = up.
    /// </summary>
    internal static class WeatherMath
    {
        public const double Deg = Math.PI / 180d;
        public const double TwoPi = 2d * Math.PI;

        public static double Clamp01(double x)
        {
            return x < 0d ? 0d : (x > 1d ? 1d : x);
        }

        public static double Clamp(double x, double lo, double hi)
        {
            return x < lo ? lo : (x > hi ? hi : x);
        }

        public static double Lerp(double a, double b, double t)
        {
            return a + ((b - a) * t);
        }

        public static double Smooth(double a, double b, double x)
        {
            double t = Clamp01((x - a) / (b - a));
            return t * t * (3d - (2d * t));
        }

        /// <summary>exp(-0.5 (x/w)^2): unit-height Gaussian bump with sigma w.</summary>
        public static double Gauss(double x, double w)
        {
            double t = x / w;
            return Math.Exp(-0.5d * t * t);
        }

        public static double WrapPi(double a)
        {
            a %= TwoPi;
            if (a > Math.PI)
            {
                a -= TwoPi;
            }
            else if (a < -Math.PI)
            {
                a += TwoPi;
            }

            return a;
        }

        public static WVec3 FromLatLon(double lat, double lon)
        {
            double cl = Math.Cos(lat);
            return new WVec3(cl * Math.Cos(lon), Math.Sin(lat), -cl * Math.Sin(lon));
        }

        public static void TangentBasis(double lat, double lon, out WVec3 east, out WVec3 north)
        {
            double sl = Math.Sin(lon);
            double cl = Math.Cos(lon);
            double sp = Math.Sin(lat);
            double cp = Math.Cos(lat);
            east = new WVec3(-sl, 0d, -cl);
            north = new WVec3(-sp * cl, cp, sp * sl);
        }

        // ---- hashing ----------------------------------------------------------

        private static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                h ^= h >> 16;
                return h;
            }
        }

        public static uint Hash(uint a, uint b, uint c, uint d)
        {
            unchecked
            {
                uint h = Mix((a * 0x9E3779B1u) + 0x85EBCA6Bu);
                h = Mix(h ^ ((b * 0xC2B2AE35u) + 0x27D4EB2Fu));
                h = Mix(h ^ ((c * 0x165667B1u) + 0x9E3779B9u));
                h = Mix(h ^ ((d * 0x85EBCA77u) + 0xC2B2AE3Du));
                return h;
            }
        }

        /// <summary>[0,1) from a hash.</summary>
        public static double U01(uint h)
        {
            return (h >> 8) * (1d / 16777216d);
        }

        public static double Rand(uint seed, int a, int b, int salt)
        {
            return U01(Hash(seed, unchecked((uint)a), unchecked((uint)b), unchecked((uint)salt)));
        }

        // ---- 3D value noise ---------------------------------------------------

        private static double Lattice(int x, int y, int z, uint seed)
        {
            return U01(Hash(seed, unchecked((uint)x), unchecked((uint)y), unchecked((uint)z)));
        }

        private static double Fade(double t)
        {
            return t * t * t * ((t * ((t * 6d) - 15d)) + 10d);
        }

        /// <summary>Smooth value noise in [0,1].</summary>
        public static double Value3(double x, double y, double z, uint seed)
        {
            int xi = (int)Math.Floor(x);
            int yi = (int)Math.Floor(y);
            int zi = (int)Math.Floor(z);
            double fx = Fade(x - xi);
            double fy = Fade(y - yi);
            double fz = Fade(z - zi);

            double n000 = Lattice(xi, yi, zi, seed);
            double n100 = Lattice(xi + 1, yi, zi, seed);
            double n010 = Lattice(xi, yi + 1, zi, seed);
            double n110 = Lattice(xi + 1, yi + 1, zi, seed);
            double n001 = Lattice(xi, yi, zi + 1, seed);
            double n101 = Lattice(xi + 1, yi, zi + 1, seed);
            double n011 = Lattice(xi, yi + 1, zi + 1, seed);
            double n111 = Lattice(xi + 1, yi + 1, zi + 1, seed);

            double x00 = n000 + ((n100 - n000) * fx);
            double x10 = n010 + ((n110 - n010) * fx);
            double x01 = n001 + ((n101 - n001) * fx);
            double x11 = n011 + ((n111 - n011) * fx);
            double y0 = x00 + ((x10 - x00) * fy);
            double y1 = x01 + ((x11 - x01) * fy);
            return y0 + ((y1 - y0) * fz);
        }

        /// <summary>fBm of value noise, normalised back to roughly [0,1] and contrast-stretched around 0.5.</summary>
        public static double Fbm3(double x, double y, double z, int octaves, uint seed)
        {
            double sum = 0d;
            double amp = 0.5d;
            double norm = 0d;
            for (int i = 0; i < octaves; i++)
            {
                sum += (Value3(x, y, z, seed + (uint)(i * 7919)) - 0.5d) * amp;
                norm += amp;
                amp *= 0.5d;
                x = (x * 2.03d) + 17.1d;
                y = (y * 2.03d) + 9.7d;
                z = (z * 2.03d) + 3.3d;
            }

            // value noise sums sit near 0.5 with a narrow spread: stretch so the field uses [0,1].
            double v = 0.5d + ((sum / norm) * 1.9d);
            return Clamp01(v);
        }

        /// <summary>Value noise on a plane (storm-relative coordinates).</summary>
        public static double Plane2(double x, double y, double seedOffset, uint seed)
        {
            return Value3(x, y, seedOffset, seed);
        }
    }
}
