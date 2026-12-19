using System;
using System.Globalization;

namespace Galilego.Stand
{
    /// <summary>
    /// Civil UTC calendar <-> TDB Julian Date for the Gravity Stand.
    /// The ephemerides are integrated in TDB seconds from the stand epoch
    /// (1970-01-01 00:00:00 UTC); the UI shows UTC wall-clock dates.
    /// TAI-UTC follows the IERS table from 1972 and the pre-1972 UTC
    /// "rubber second" linear segments (SOFA iauDat) before it; TDB-TT keeps the
    /// leading 1.657 ms periodic term (Fairhead &amp; Bretagnon). At 1970-01-01
    /// this reproduces the JPL/ERFA TDB JD 2440587.5004650927 to 1e-10 day.
    /// </summary>
    public static class GravityStandTime
    {
        public const double SecondsPerDay = 86400d;
        public const double J2000Jd = 2451545.0d;
        public const double UnixEpochJd = 2440587.5d;

        /// <summary>UTC start of each leap-second era (JD UTC) and TAI-UTC afterwards, seconds.</summary>
        private static readonly double[] LeapJd =
        {
            Jd(1972, 1, 1), Jd(1972, 7, 1), Jd(1973, 1, 1), Jd(1974, 1, 1), Jd(1975, 1, 1),
            Jd(1976, 1, 1), Jd(1977, 1, 1), Jd(1978, 1, 1), Jd(1979, 1, 1), Jd(1980, 1, 1),
            Jd(1981, 7, 1), Jd(1982, 7, 1), Jd(1983, 7, 1), Jd(1985, 7, 1), Jd(1988, 1, 1),
            Jd(1990, 1, 1), Jd(1991, 1, 1), Jd(1992, 7, 1), Jd(1993, 7, 1), Jd(1994, 7, 1),
            Jd(1996, 1, 1), Jd(1997, 7, 1), Jd(1999, 1, 1), Jd(2006, 1, 1), Jd(2009, 1, 1),
            Jd(2012, 7, 1), Jd(2015, 7, 1), Jd(2017, 1, 1)
        };

        private static readonly int[] TaiMinusUtcAfter =
        {
            10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24,
            25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37
        };

        // SOFA iauDat pre-1972 UTC segments: start JD (UTC), base TAI-UTC at
        // reference MJD, slope seconds/day, reference MJD.  Needed for the
        // 1970-01-01 stand epoch (TAI-UTC = 8.000082 s, not the 1972 value 10 s).
        private static readonly double[] Pre1972StartJd =
        {
            Jd(1960, 1, 1), Jd(1961, 1, 1), Jd(1961, 8, 1), Jd(1962, 1, 1),
            Jd(1963, 11, 1), Jd(1964, 1, 1), Jd(1964, 4, 1), Jd(1964, 9, 1),
            Jd(1965, 1, 1), Jd(1965, 3, 1), Jd(1965, 7, 1), Jd(1965, 9, 1),
            Jd(1966, 1, 1), Jd(1968, 2, 1)
        };

        private static readonly double[] Pre1972Base =
        {
            1.4178180, 1.4228180, 1.3728180, 1.8458580, 1.9458580,
            3.2401300, 3.3401300, 3.4401300, 3.5401300, 3.6401300,
            3.7401300, 3.8401300, 4.3131700, 4.2131700
        };

        private static readonly double[] Pre1972Slope =
        {
            0.0012960, 0.0012960, 0.0012960, 0.0011232, 0.0011232,
            0.0012960, 0.0012960, 0.0012960, 0.0012960, 0.0012960,
            0.0012960, 0.0012960, 0.0025920, 0.0025920
        };

        private static readonly double[] Pre1972RefMjd =
        {
            37300.0, 37300.0, 37300.0, 37665.0, 37665.0,
            38761.0, 38761.0, 38761.0, 38761.0, 38761.0,
            38761.0, 38761.0, 39126.0, 39126.0
        };

        public static double TaiMinusUtc(double utcJd)
        {
            if (utcJd < LeapJd[0])
            {
                int seg = 0;
                for (int i = 0; i < Pre1972StartJd.Length; i++)
                {
                    if (utcJd >= Pre1972StartJd[i])
                    {
                        seg = i;
                    }
                    else
                    {
                        break;
                    }
                }

                double mjd = utcJd - 2400000.5d;
                return Pre1972Base[seg] + ((mjd - Pre1972RefMjd[seg]) * Pre1972Slope[seg]);
            }

            int value = 10;
            for (int i = 0; i < LeapJd.Length; i++)
            {
                if (utcJd >= LeapJd[i])
                {
                    value = TaiMinusUtcAfter[i];
                }
                else
                {
                    break;
                }
            }

            return value;
        }

        /// <summary>TDB - TT periodic term, seconds (leading Fairhead-Bretagnon harmonic).</summary>
        public static double TdbMinusTtSeconds(double ttJd)
        {
            double d = ttJd - J2000Jd;
            double g = (357.53d + 0.9856003d * d) * (Math.PI / 180d);
            return 0.001657d * Math.Sin(g);
        }

        public static double UtcJdToTdbJd(double utcJd)
        {
            double ttJd = utcJd + (TaiMinusUtc(utcJd) + 32.184d) / SecondsPerDay;
            return ttJd + TdbMinusTtSeconds(ttJd) / SecondsPerDay;
        }

        public static double TdbJdToUtcJd(double tdbJd)
        {
            double ttGuess = tdbJd - TdbMinusTtSeconds(tdbJd) / SecondsPerDay;
            double utcGuess = ttGuess;
            for (int i = 0; i < 3; i++)
            {
                utcGuess = ttGuess - (TaiMinusUtc(utcGuess) + 32.184d) / SecondsPerDay;
                ttGuess = tdbJd - TdbMinusTtSeconds(utcGuess + (TaiMinusUtc(utcGuess) + 32.184d) / SecondsPerDay) / SecondsPerDay;
            }

            return utcGuess;
        }

        /// <summary>Gregorian calendar date/time (UTC fields) to Julian Date (UTC scale).</summary>
        public static double Jd(int year, int month, int day, int hour = 0, int minute = 0, double second = 0d)
        {
            int y = year;
            int m = month;
            if (m <= 2)
            {
                y -= 1;
                m += 12;
            }

            int a = y / 100;
            int b = 2 - a + (a / 4);
            double dayFraction = (hour + (minute / 60d) + (second / 3600d)) / 24d;
            return Math.Floor(365.25d * (y + 4716)) + Math.Floor(30.6001d * (m + 1)) + day + b - 1524.5d + dayFraction;
        }

        /// <summary>Julian Date to UTC DateTime (for display; Gregorian calendar).</summary>
        public static DateTime UtcJdToDateTime(double utcJd)
        {
            double unixSeconds = (utcJd - UnixEpochJd) * SecondsPerDay;
            long ticks = (long)Math.Round(unixSeconds * TimeSpan.TicksPerSecond);
            var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            if (ticks <= DateTime.MinValue.Ticks - epoch.Ticks)
            {
                return DateTime.MinValue;
            }

            if (ticks >= DateTime.MaxValue.Ticks - epoch.Ticks)
            {
                return DateTime.MaxValue;
            }

            return epoch.AddTicks(ticks);
        }

        public static double DateTimeToUtcJd(DateTime utc)
        {
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            TimeSpan span = utc.ToUniversalTime() - epoch;
            return UnixEpochJd + (span.TotalSeconds / SecondsPerDay);
        }

        /// <summary>Parse a user-supplied UTC date: "YYYY-MM-DD", "YYYY-MM-DD HH:mm[:ss]", "DD.MM.YYYY[ HH:mm[:ss]]".</summary>
        public static bool TryParseUtc(string text, out double utcJd)
        {
            utcJd = 0d;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string s = text.Trim();
            if (s.EndsWith("UTC", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 3).Trim();
            }
            else if (s.EndsWith("Z", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 1).Trim();
            }

            string[] formats =
            {
                "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss",
                "dd.MM.yyyy", "dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss"
            };
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime dt))
            {
                if (dt.Year < 1900 || dt.Year > 2200)
                {
                    return false;
                }

                utcJd = DateTimeToUtcJd(dt);
                return true;
            }

            return false;
        }
    }

    /// <summary>Stand clock: TDB seconds from the dataset epoch (1970-01-01 00:00:00 UTC) and UTC labels.</summary>
    public sealed class GravityStandClock
    {
        public readonly double EpochUtcJd;
        public readonly double EpochTdbJd;
        public readonly string EpochUtcText;

        public GravityStandClock(string epochUtcText, double epochTdbJd)
        {
            EpochUtcText = epochUtcText;
            if (!GravityStandTime.TryParseUtc(epochUtcText, out double utcJd))
            {
                throw new ArgumentException("Некорректная эпоха UTC: " + epochUtcText);
            }

            EpochUtcJd = utcJd;
            EpochTdbJd = epochTdbJd > 0d ? epochTdbJd : GravityStandTime.UtcJdToTdbJd(utcJd);
        }

        public double UtcJdToSeconds(double utcJd)
        {
            return (GravityStandTime.UtcJdToTdbJd(utcJd) - EpochTdbJd) * GravityStandTime.SecondsPerDay;
        }

        public double SecondsToUtcJd(double secondsFromEpoch)
        {
            double tdbJd = EpochTdbJd + secondsFromEpoch / GravityStandTime.SecondsPerDay;
            return GravityStandTime.TdbJdToUtcJd(tdbJd);
        }

        public double SecondsToTdbJd(double secondsFromEpoch)
        {
            return EpochTdbJd + secondsFromEpoch / GravityStandTime.SecondsPerDay;
        }

        public DateTime SecondsToUtcDateTime(double secondsFromEpoch)
        {
            return GravityStandTime.UtcJdToDateTime(SecondsToUtcJd(secondsFromEpoch));
        }

        private static DateTime RoundForDisplay(DateTime dt, bool milliseconds)
        {
            // JD doubles carry ~10-40 microseconds of round-off; formatting must round,
            // not truncate, or 04:00:00.00000 can print as 03:59:59.
            long unit = milliseconds ? TimeSpan.TicksPerMillisecond : TimeSpan.TicksPerSecond;
            if (unit <= 0L)
            {
                return dt;
            }

            long ticks = dt.Ticks;
            long rounded = ((ticks + (unit / 2L)) / unit) * unit;
            if (rounded < DateTime.MinValue.Ticks) rounded = DateTime.MinValue.Ticks;
            if (rounded > DateTime.MaxValue.Ticks) rounded = DateTime.MaxValue.Ticks;
            return new DateTime(rounded, DateTimeKind.Utc);
        }

        public string FormatUtc(double secondsFromEpoch, bool milliseconds = false)
        {
            DateTime dt = RoundForDisplay(SecondsToUtcDateTime(secondsFromEpoch), milliseconds);
            return dt.ToString(milliseconds ? "dd.MM.yyyy HH:mm:ss.fff" : "dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        }

        public string FormatUtcDate(double secondsFromEpoch)
        {
            return SecondsToUtcDateTime(secondsFromEpoch).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        }

        public string FormatIsoUtc(double secondsFromEpoch, bool milliseconds = false)
        {
            DateTime dt = RoundForDisplay(SecondsToUtcDateTime(secondsFromEpoch), milliseconds);
            return dt.ToString(milliseconds ? "yyyy-MM-ddTHH:mm:ss.fffZ" : "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        }

        /// <summary>"5 г 12 д 03:04:05" or "12 д 03:04:05" — elapsed model time from the epoch.</summary>
        public static string FormatElapsed(double seconds)
        {
            bool negative = seconds < 0d;
            double s = Math.Abs(seconds);
            long whole = (long)Math.Floor(s);
            const long year = 365L * 86400L;
            long y = whole / year;
            long d = whole % year / 86400L;
            long h = whole % 86400L / 3600L;
            long m = whole % 3600L / 60L;
            long ss = whole % 60L;
            string text = (y > 0 ? y.ToString(CultureInfo.InvariantCulture) + "г " : string.Empty)
                + d.ToString(CultureInfo.InvariantCulture) + "д "
                + h.ToString("00", CultureInfo.InvariantCulture) + ":"
                + m.ToString("00", CultureInfo.InvariantCulture) + ":"
                + ss.ToString("00", CultureInfo.InvariantCulture);
            return negative ? "-" + text : text;
        }
    }
}
