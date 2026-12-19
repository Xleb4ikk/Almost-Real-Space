"""Build the modelled Voyager 2 temporary Earth parking orbit (MECO 1 -> MES 2).

The public JPL Horizons ephemeris for Voyager 2 (-32) starts only at
1977-Aug-20 15:32:32 TDB, after the Centaur second burn and the propulsion
module (Star-37E) burn.  The launch phase itself is documented in
NASA-CR-174571 (1983), Table 3-1 "Launch Mark Events for Voyager 2":
  MES 1        1977-08-20 14:37:44.3 UTC   Centaur first burn starts
  MECO 1       1977-08-20 14:39:24.9 UTC   parking orbit insertion
  MES 2        1977-08-20 15:22:14   UTC   Centaur second burn starts
  MECO 2       1977-08-20 15:27:52   UTC   Centaur second burn ends
  SIC sep      1977-08-20 15:30:42   UTC   spacecraft / Centaur separation
  PM ignition  1977-08-20 15:30:58   UTC   propulsion module (Star-37E) burn
  PM burnout   1977-08-20 15:31:40   UTC   (numbers actually 15:31:42 nominal / 15:31:40 actual)
NASA-CR-174571 and DSN Progress Report 42-44 describe the orbit as a
circular ~90 nautical mile (166.68 km) parking orbit, coasting ~42 minutes,
with the second Centaur burn above the Indian Ocean west of Australia.

The public sources do not provide a state vector for the parking orbit, so
this script builds a transparent model:
  * circular two-body orbit, a = 6378.137 km + 90 nmi = 6544.817 km,
    mu_E = 398600.4418 km^3/s^2, period ~87.82 min, speed ~7.804 km/s;
  * orbit plane from the geocentric JPL Horizons state of Voyager 2 at
    1977-08-20 15:33 TDB (center 500@399, ecliptic J2000) after the final
    boost: inclination 41.7121 deg, RAAN 332.2028 deg (Earth equator J2000);
  * phase anchored so that at MES 2 (15:22:14 UTC) the sub-spacecraft point
    is in the Indian Ocean west of Australia at ~22.6 S, 105 E.
This is a model of the documented orbit, not reconstructed tracking data.

Writes:
  Assets/StreamingAssets/GravityStand/voyager2_parking_orbit.bin
    magic "GSVGPK01" | int32 version=1 | int32 count
    | count * double[7]: tdbJd, xKm, yKm, zKm, vxKmS, vyKmS, vzKmS
    (geocentric ecliptic J2000, km and km/s relative Earth centre)
  Assets/StreamingAssets/GravityStand/voyager2_parking_orbit_meta.json
"""

import datetime
import json
import math
import os
import struct

HERE = os.path.dirname(os.path.abspath(__file__))
OUT_DIR = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand"))
OUT_BIN = os.path.join(OUT_DIR, "voyager2_parking_orbit.bin")
OUT_META = os.path.join(OUT_DIR, "voyager2_parking_orbit_meta.json")

# Constants matching GravityStandTime / Earth dataset.
OBLIQUITY_ARCSEC = 84381.412
MU_EARTH = 398600.4418          # km^3/s^2 (WGS-84 / EGM)
R_EARTH_EQ = 6378.137           # km, WGS-84 equatorial radius
ALTITUDE_NMI = 90.0
ALT_KM = ALTITUDE_NMI * 1.852   # 166.68 km
A_KM = R_EARTH_EQ + ALT_KM      # 6544.817 km
J2000_JD = 2451545.0

# Geocentric JPL Horizons state at 1977-08-20 15:33:00 TDB:
# target -32, center 500@399, reference plane ecliptic J2000, km and km/s.
HORIZONS_GEO_STATE = {
    "utc": "1977-08-20T15:33:00Z TDB",
    "tdbJd": 2443376.147916667,
    "rKm": [7319.701593554809, -754.8319684330831, 2271.741331288375],
    "vKmS": [6.120957566729589, 11.89462163737800, 5.212925301397595],
}

# Actual UTC event times from NASA-CR-174571 Table 3-1.
EVENTS_UTC = {
    "mes1": datetime.datetime(1977, 8, 20, 14, 37, 44, 300000),
    "meco1": datetime.datetime(1977, 8, 20, 14, 39, 24, 900000),
    "mes2": datetime.datetime(1977, 8, 20, 15, 22, 14, 0),
    "meco2": datetime.datetime(1977, 8, 20, 15, 27, 52, 0),
    "sic_separation": datetime.datetime(1977, 8, 20, 15, 30, 42, 0),
    "pm_ignition": datetime.datetime(1977, 8, 20, 15, 30, 58, 0),
    "pm_burnout": datetime.datetime(1977, 8, 20, 15, 31, 40, 0),
    "pm_separation": datetime.datetime(1977, 8, 20, 15, 43, 1, 0),
}

TARGET_LON_DEG = 105.0  # Indian Ocean west of Australia at MES 2 (representative)
SAMPLE_COUNT = 2571     # ~1 s step over 2569.1 s coast


def utc_to_jd(dt):
    # dt naive UTC -> Julian Date UTC
    if dt.tzinfo is not None:
        dt = dt.astimezone(datetime.timezone.utc).replace(tzinfo=None)
    epoch = datetime.datetime(1970, 1, 1)
    return 2440587.5 + (dt - epoch).total_seconds() / 86400.0


def utc_to_tdb_jd(dt):
    utc_jd = utc_to_jd(dt)
    tai_minus_utc = 16  # 1977-01-01 .. 1977-12-31
    tt_jd = utc_jd + (tai_minus_utc + 32.184) / 86400.0
    d = tt_jd - J2000_JD
    g = math.radians(357.53 + 0.9856003 * d)
    tdb_minus_tt = 0.001657 * math.sin(g)
    return tt_jd + tdb_minus_tt / 86400.0


def gmst_deg_from_utc_jd(jd_utc):
    T = (jd_utc - J2000_JD) / 36525.0
    g = 280.46061837 + 360.98564736629 * (jd_utc - J2000_JD) + 0.000387933 * T * T - T * T * T / 38710000.0
    return g % 360.0


def ecl_to_eq(w):
    eps = math.radians(OBLIQUITY_ARCSEC / 3600.0)
    return [w[0], w[1] * math.cos(eps) - w[2] * math.sin(eps),
            w[1] * math.sin(eps) + w[2] * math.cos(eps)]


def eq_to_ecl(w):
    eps = math.radians(OBLIQUITY_ARCSEC / 3600.0)
    return [w[0], w[1] * math.cos(eps) + w[2] * math.sin(eps),
            -w[1] * math.sin(eps) + w[2] * math.cos(eps)]


def main():
    # Plane normal from the Horizons post-boost geocentric state (equatorial J2000).
    req = ecl_to_eq(HORIZONS_GEO_STATE["rKm"])
    veq = ecl_to_eq(HORIZONS_GEO_STATE["vKmS"])
    h = [req[1] * veq[2] - req[2] * veq[1],
         req[2] * veq[0] - req[0] * veq[2],
         req[0] * veq[1] - req[1] * veq[0]]
    hn = math.sqrt(sum(x * x for x in h))
    h = [x / hn for x in h]
    inc_deg = math.degrees(math.acos(h[2]))
    raan_deg = math.degrees(math.atan2(h[0], -h[1])) % 360.0
    raan = math.radians(raan_deg)
    node = [math.cos(raan), math.sin(raan), 0.0]
    mvec = [h[1] * node[2] - h[2] * node[1],
            h[2] * node[0] - h[0] * node[2],
            h[0] * node[1] - h[1] * node[0]]
    mn = math.sqrt(sum(x * x for x in mvec))
    mvec = [x / mn for x in mvec]

    period = 2.0 * math.pi * math.sqrt(A_KM ** 3 / MU_EARTH)
    n = 2.0 * math.pi / period
    speed = math.sqrt(MU_EARTH / A_KM)

    t_meco1 = EVENTS_UTC["meco1"]
    t_mes2 = EVENTS_UTC["mes2"]
    coast_s = (t_mes2 - t_meco1).total_seconds()

    def latlon_eq(point_eq, dt):
        r = math.sqrt(sum(x * x for x in point_eq))
        lat = math.degrees(math.asin(point_eq[2] / r))
        lon = (math.degrees(math.atan2(point_eq[1], point_eq[0])) - gmst_deg_from_utc_jd(utc_to_jd(dt))) % 360.0
        if lon > 180.0:
            lon -= 360.0
        return lat, lon

    # Find argument of latitude at MES 2 whose sub-spacecraft longitude is TARGET_LON_DEG.
    best = None
    for k in range(72000):
        u = 2.0 * math.pi * k / 72000.0
        p_eq = [A_KM * (math.cos(u) * node[i] + math.sin(u) * mvec[i]) for i in range(3)]
        lat, lon = latlon_eq(p_eq, t_mes2)
        d = abs(((lon - TARGET_LON_DEG + 180.0) % 360.0) - 180.0)
        if best is None or d < best[0]:
            best = (d, u, lat, lon)
    u_mes2 = best[1]
    u_meco1 = (u_mes2 - n * coast_s) % (2.0 * math.pi)

    # Sample MECO 1 -> MES 2 uniformly (~1 s), endpoints exact.
    rows = []
    jd0 = utc_to_tdb_jd(t_meco1)
    for i in range(SAMPLE_COUNT):
        frac = i / (SAMPLE_COUNT - 1)
        t_s = coast_s * frac
        utc_dt = t_meco1 + datetime.timedelta(seconds=t_s)
        tdb_jd = utc_to_tdb_jd(utc_dt)
        u = (u_meco1 + n * t_s) % (2.0 * math.pi)
        cu, su = math.cos(u), math.sin(u)
        p_eq = [A_KM * (cu * node[j] + su * mvec[j]) for j in range(3)]
        v_eq = [speed * (-su * node[j] + cu * mvec[j]) for j in range(3)]
        p_ecl = eq_to_ecl(p_eq)
        v_ecl = eq_to_ecl(v_eq)
        rows.append([tdb_jd] + p_ecl + v_ecl)
    # keep jd0 referenced for clarity in meta
    _ = jd0

    with open(OUT_BIN, "wb") as fh:
        fh.write(b"GSVGPK01")
        fh.write(struct.pack("<ii", 1, SAMPLE_COUNT))
        for row in rows:
            fh.write(struct.pack("<7d", *row))

    def u_to_latlon_eq(u_rad, dt):
        p_eq = [A_KM * (math.cos(u_rad) * node[i] + math.sin(u_rad) * mvec[i]) for i in range(3)]
        return latlon_eq(p_eq, dt)

    lat0, lon0 = u_to_latlon_eq(u_meco1, t_meco1)
    lat1, lon1 = u_to_latlon_eq(u_mes2, t_mes2)
    arc_deg = (math.degrees(u_mes2 - u_meco1)) % 360.0
    # verify sample start/end match expected
    p0 = rows[0][1:4]
    p1 = rows[-1][1:4]
    assert abs(math.sqrt(sum(x * x for x in p0)) - A_KM) < 1e-6
    assert abs(math.sqrt(sum(x * x for x in p1)) - A_KM) < 1e-6

    meta = {
        "schema": 1,
        "format": "GSVGPK01: magic(8) | int32 version=1 | int32 count | count * double[7] tdbJd,xKm,yKm,zKm,vxKmS,vyKmS,vzKmS",
        "frame": "Earth-centred ecliptic J2000; velocities relative to Earth centre",
        "units": "km, km/s",
        "body": "Earth",
        "altitudeNmi": ALTITUDE_NMI,
        "altitudeKm": ALT_KM,
        "refRadiusKm": R_EARTH_EQ,
        "semiMajorAxisKm": A_KM,
        "eccentricity": 0.0,
        "inclinationDeg": inc_deg,
        "raanDeg": raan_deg,
        "obliquityJ2000Arcsec": OBLIQUITY_ARCSEC,
        "periodSeconds": period,
        "periodMinutes": period / 60.0,
        "meanMotionRadS": n,
        "speedKmS": speed,
        "uInsertionDeg": math.degrees(u_meco1),
        "uManeuverDeg": math.degrees(u_mes2),
        "arcDegrees": arc_deg,
        "coastSeconds": coast_s,
        "sampleCount": SAMPLE_COUNT,
        "stepSeconds": coast_s / (SAMPLE_COUNT - 1),
        "epochInsertionUtc": t_meco1.strftime("%Y-%m-%dT%H:%M:%S.") + "%03dZ" % (t_meco1.microsecond // 1000),
        "epochManeuverUtc": t_mes2.strftime("%Y-%m-%dT%H:%M:%SZ"),
        "epochMeco2Utc": EVENTS_UTC["meco2"].strftime("%Y-%m-%dT%H:%M:%SZ"),
        "insertionTdbJd": rows[0][0],
        "maneuverTdbJd": rows[-1][0],
        "groundPointInsertion": {"latDeg": lat0, "lonDeg": lon0},
        "groundPointManeuver": {"latDeg": lat1, "lonDeg": lon1},
        "planeSource": {
            "target": "JPL Horizons -32 (Voyager 2), center 500@399 (Earth), ecliptic J2000",
            "epoch": "1977-08-20 15:33:00 TDB (first post-boost geocentric state)",
            "tdbJd": HORIZONS_GEO_STATE["tdbJd"],
            "rKm": HORIZONS_GEO_STATE["rKm"],
            "vKmS": HORIZONS_GEO_STATE["vKmS"],
        },
        "phaseAnchor": "Аргумент широты в момент MES 2 выбран так, чтобы подспутниковая долгота была 105,0° в.д. (Индийский океан к западу от Австралии — по NASA-CR-174571 / DSN PR 42-44).",
        "model": "Модель, а не восстановленная телеметрия: круговая орбита 90 мор. миль (166,68 км) над экваториальным радиусом Земли по WGS-84; плоскость взята из геоцентрического состояния JPL Horizons после выведения; фаза привязана к MES 2 над Индийским океаном к западу от Австралии. В Horizons нет эфемериды «Вояджера-2» раньше 1977-08-20 15:32:32 TDB.",
        "sources": [
            "NASA-CR-174571 (1983), Table 3-1 Launch Mark Events for Voyager 2 (14:29:44.256 launch, MES 1 14:37:44.3, MECO 1 14:39:24.9, MES 2 15:22:14, MECO 2 15:27:52, SIC sep 15:30:42)",
            "NASA-CR-174571 section 3: circular ~90 nautical mile parking orbit, ~42 minute coast, second Centaur burn above the Indian Ocean west of Australia",
            "DSN Progress Report 42-44 (JPL, 1978), Tracking Operations During the Voyager 2 Launch Phase: launch azimuth 124.09 deg, 14:29:44.27 GMT liftoff",
            "JPL Horizons API, target -32, center 500@399, 1977-08-20 15:33 TDB (geocentric plane orientation)",
        ],
    }
    with open(OUT_META, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(meta, fh, ensure_ascii=False, indent=1)

    print("a=%.3f km, period=%.3f min, v=%.4f km/s" % (A_KM, period / 60.0, speed))
    print("plane: i=%.5f deg, RAAN=%.5f deg" % (inc_deg, raan_deg))
    print("coast %.1f s (%.3f orbit), arc %.2f deg" % (coast_s, coast_s / period, arc_deg))
    print("MECO1 ground point: lat %.2f lon %.2f; MES2: lat %.2f lon %.2f" % (lat0, lon0, lat1, lon1))
    print("wrote", OUT_BIN, os.path.getsize(OUT_BIN), "bytes;", SAMPLE_COUNT, "samples")
    print("wrote", OUT_META)


if __name__ == "__main__":
    main()
