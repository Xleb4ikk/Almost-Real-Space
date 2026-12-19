"""Fetch the Voyager 2 flight path for the Gravity Stand mission overlay.

Source: NASA/JPL Horizons API, target -32 (Voyager 2, solution
Voyager_2_ST+refit2022_m), center Sun (500@10), ecliptic J2000, units km and
km/s.  Raw Horizons responses are cached under cache/voyager2/.

Writes Assets/StreamingAssets/GravityStand/voyager2_trajectory.bin:
  magic "GSVGR201" | int32 version=1 | int32 count
  | count * double[7]: tdbJd, xKm, yKm, zKm, vxKmS, vyKmS, vzKmS
The state is heliocentric (relative to the Sun's centre), ecliptic J2000.

Sampling is adaptive: hours around the four giant-planet encounters, days in
the cruise phases near them, and 60 days on the interstellar leg.  The
stand can therefore draw a smooth path at any zoom without huge files.
"""

import datetime
import json
import math
import os
import re
import struct
import sys
import time
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
CACHE = os.path.join(HERE, "cache", "voyager2")
OUT_BIN = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "voyager2_trajectory.bin"))
OUT_META = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "voyager2_trajectory_meta.json"))
API = "https://ssd.jpl.nasa.gov/api/horizons.api"

# (start TDB calendar label, stop TDB calendar label, step).
WINDOWS = [
    ("1977-08-20 15:33", "1977-09-10 00:00", "6 h"),   # launch / escape
    ("1977-09-10 00:00", "1979-06-20 00:00", "3 d"),
    ("1979-06-20 00:00", "1979-07-07 00:00", "1 d"),
    ("1979-07-07 00:00", "1979-07-12 00:00", "1 h"),   # Jupiter encounter
    ("1979-07-12 00:00", "1979-08-10 00:00", "1 d"),
    ("1979-08-10 00:00", "1981-08-10 00:00", "5 d"),
    ("1981-08-10 00:00", "1981-08-24 00:00", "1 d"),
    ("1981-08-24 00:00", "1981-08-29 00:00", "1 h"),   # Saturn encounter
    ("1981-08-29 00:00", "1981-09-10 00:00", "1 d"),
    ("1981-09-10 00:00", "1985-12-20 00:00", "10 d"),
    ("1985-12-20 00:00", "1986-01-22 00:00", "1 d"),
    ("1986-01-22 00:00", "1986-01-27 00:00", "1 h"),   # Uranus encounter
    ("1986-01-27 00:00", "1986-02-10 00:00", "1 d"),
    ("1986-02-10 00:00", "1989-08-10 00:00", "15 d"),
    ("1989-08-10 00:00", "1989-08-23 00:00", "1 d"),
    ("1989-08-23 00:00", "1989-08-27 00:00", "1 h"),   # Neptune / Triton
    ("1989-08-27 00:00", "1989-09-10 00:00", "1 d"),
    ("1989-09-10 00:00", "1990-01-05 00:00", "5 d"),
    ("1990-01-05 00:00", "2026-12-18 00:00", "60 d"),  # interstellar leg
]

RECORD_RE = re.compile(
    r"([0-9]+\.[0-9]+)\s*=\s*A\.D\.[^\n]*\n"
    r"\s*X\s*=\s*([-+0-9.Ee]+)\s+Y\s*=\s*([-+0-9.Ee]+)\s+Z\s*=\s*([-+0-9.Ee]+)\s*\n"
    r"\s*VX\s*=\s*([-+0-9.Ee]+)\s+VY\s*=\s*([-+0-9.Ee]+)\s+VZ\s*=\s*([-+0-9.Ee]+)"
)


def cache_name(start, stop, step):
    raw = "horizons_-32_%s__%s__%s.txt" % (start, stop, step)
    return os.path.join(CACHE, re.sub(r"[^A-Za-z0-9_.-]+", "_", raw))


def http_get(url, path, retries=4):
    if os.path.exists(path):
        with open(path, encoding="utf-8", errors="replace") as fh:
            return fh.read()
    last = None
    for attempt in range(retries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "GravityStand-voyager2/1.0"})
            with urllib.request.urlopen(req, timeout=90) as resp:
                text = resp.read().decode("utf-8", "replace")
            if "$$SOE" not in text and "No ephemeris" not in text:
                raise RuntimeError("unexpected Horizons response: " + text[:300])
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
            return text
        except Exception as exc:  # noqa: BLE001
            last = exc
            time.sleep(1.5 * (attempt + 1))
    raise RuntimeError("Horizons request failed: %s" % last)


def fetch_window(start, stop, step):
    params = {
        "format": "text",
        "COMMAND": "'-32'",
        "OBJ_DATA": "NO",
        "MAKE_EPHEM": "YES",
        "EPHEM_TYPE": "VECTORS",
        "CENTER": "'500@10'",
        "START_TIME": "'%s'" % start,
        "STOP_TIME": "'%s'" % stop,
        "STEP_SIZE": "'%s'" % step,
        "REF_PLANE": "'ECLIPTIC'",
        "REF_SYSTEM": "'J2000'",
        "OUT_UNITS": "'KM-S'",
        "VEC_TABLE": "'2'",
    }
    url = API + "?" + urllib.parse.urlencode(params)
    path = cache_name(start, stop, step)
    text = http_get(url, path)
    a = text.find("$$SOE")
    b = text.find("$$EOE")
    if a < 0 or b < 0 or b <= a:
        raise RuntimeError("Horizons returned no rows for %s .. %s (%s):\n%s" % (start, stop, step, text[:500]))
    rows = []
    for m in RECORD_RE.finditer(text[a:b]):
        v = [float(m.group(i)) for i in range(1, 8)]
        if not all(math.isfinite(x) for x in v):
            raise RuntimeError("non-finite Horizons row in %s" % path)
        rows.append(tuple(v))
    if not rows:
        raise RuntimeError("failed to parse rows for %s .. %s; inspect %s" % (start, stop, path))
    return rows


def main():
    os.makedirs(CACHE, exist_ok=True)
    samples = {}
    for start, stop, step in WINDOWS:
        rows = fetch_window(start, stop, step)
        print("%s .. %s (%s): %d rows" % (start, stop, step, len(rows)), flush=True)
        for row in rows:
            key = round(row[0], 9)
            samples[key] = row

    ordered = [samples[k] for k in sorted(samples)]
    if len(ordered) < 100:
        raise RuntimeError("too few samples: %d" % len(ordered))

    # Sanity: no larger jump than the coarsest declared step (a little slack for calendar labels).
    max_gap_days = 0.0
    for i in range(1, len(ordered)):
        gap = ordered[i][0] - ordered[i - 1][0]
        if gap <= 0:
            raise RuntimeError("non-increasing JD at sample %d" % i)
        max_gap_days = max(max_gap_days, gap)
    if max_gap_days > 62.0:
        raise RuntimeError("unexpected gap of %.3f days between samples" % max_gap_days)
    print("samples: %d, span JD %.6f .. %.6f, max step %.3f d" % (
        len(ordered), ordered[0][0], ordered[-1][0], max_gap_days))

    with open(OUT_BIN, "wb") as fh:
        fh.write(b"GSVGR201")
        fh.write(struct.pack("<ii", 1, len(ordered)))
        for row in ordered:
            fh.write(struct.pack("<7d", *row))

    meta = {
        "schema": 1,
        "format": "GSVGR201: magic(8) | int32 version=1 | int32 count | count * double[7] tdbJd,xKm,yKm,zKm,vxKmS,vyKmS,vzKmS",
        "frame": "heliocentric ecliptic J2000 (Sun centre 500@10)",
        "units": "km, km/s",
        "target": "Voyager 2 (spacecraft), Horizons target -32, solution Voyager_2_ST+refit2022_m",
        "source": "NASA/JPL Horizons API (https://ssd.jpl.nasa.gov/api/horizons.api)",
        "generatedUtc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "sampleCount": len(ordered),
        "startTdbJd": ordered[0][0],
        "endTdbJd": ordered[-1][0],
        "windows": [{"startTdb": s, "endTdb": e, "step": st} for s, e, st in WINDOWS],
        "notes": [
            "Horizons Voyager 2 ephemeris starts at 1977-Aug-20 15:32:32 TDB (about an hour after launch).",
            "Samples are dense around Jupiter, Saturn, Uranus and Neptune/Triton encounters for smooth zooming.",
            "Positions are relative to the Sun centre, matching the stand map's ecliptic J2000 top-down coordinates.",
        ],
    }
    with open(OUT_META, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(meta, fh, ensure_ascii=False, indent=1)
    print("wrote", OUT_BIN, os.path.getsize(OUT_BIN), "bytes")
    print("wrote", OUT_META)


if __name__ == "__main__":
    main()
