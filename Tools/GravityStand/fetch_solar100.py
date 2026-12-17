"""Fetch the 100 largest Solar System bodies for the Gravity Stand.

Data source: NASA/JPL Horizons API (DE441 for planets/moons, small-body
solutions for asteroids/TNOs).  Epoch: 1976-08-20 00:00:00 UTC, expressed as
its TDB Julian Date (Horizons vectors are TDB).  Frames: ICRF/J2000 ecliptic,
solar-system barycentre (500@0); units converted to m and m/s.

The "100 largest" list is the Wikipedia "List of Solar System objects by size"
mean-radius ranking (captured 2026-12-17 in cache/wiki_top140.json), with five
trans-Neptunian binaries' satellites replaced by the next largest bodies: JPL
Horizons has no pre-2000 ephemeris for Dysnomia, Vanth, Ilmare, Actaea and
Hi'iaka.  Replacements: Interamnia, 2007 OC10, 52 Europa, 1999 CD158 and
2023 KQ14.

Usage:
    python fetch_solar100.py            # fetch missing cache entries, write JSON
    python fetch_solar100.py --check    # only print what would be done
"""

import argparse
import io
import json
import os
import re
import sys
import time
import urllib.parse
import urllib.request

from astropy.time import Time

HERE = os.path.dirname(os.path.abspath(__file__))
CACHE = os.path.join(HERE, "cache")
HORIZONS_CACHE = os.path.join(CACHE, "horizons")
WIKI_CACHE = os.path.join(CACHE, "wiki_top140.json")
OUT = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "solar100_1976.json"))

G = 6.67430e-11
AU = 1.495978707e11

PLANET_IDS = {
    "Mercury": "199", "Venus": "299", "Earth": "399", "Mars": "499",
    "Jupiter": "599", "Saturn": "699", "Uranus": "799", "Neptune": "899",
    "Pluto": "999",
}
PLANET_NAMES = {
    "199": "Mercury", "299": "Venus", "399": "Earth", "499": "Mars",
    "599": "Jupiter", "699": "Saturn", "799": "Uranus", "899": "Neptune",
    "999": "Pluto",
}
# DE441 system barycentre commands: Horizons "planet centre" targets for the
# giant planets are merged satellite solutions (e.g. ura184_merged) that carry a
# several-hundred-km offset/drift relative to DE441's barycentre; a barycentre +
# relative-moon reconstruction is the consistent frame.
SYSTEM_BARYCENTERS = {
    "Earth": ("3", ["Moon"]),
    "Mars": ("4", []),
    "Jupiter": ("5", ["Io", "Europa", "Ganymede", "Callisto"]),
    "Saturn": ("6", ["Mimas", "Enceladus", "Tethys", "Dione", "Rhea", "Titan", "Iapetus"]),
    "Uranus": ("7", ["Miranda", "Ariel", "Umbriel", "Titania", "Oberon"]),
    "Neptune": ("8", ["Triton", "Proteus", "Nereid"]),
    "Pluto": ("9", ["Charon"]),
}
# DE441 system GMs (km^3/s^2) from the JPL dossier horizons_real_2016_10y.json
# (fetched from Horizons; system = planet + all satellites).  The planet's own
# GM is then system - sum(our moon GMs), so the 100-body total mass matches DE441
# even when a tiny inner moon is not in the top-100 list.
SYSTEM_GM_KM3S2 = {
    "Jupiter": 126712761.6438,
    "Saturn": 37940583.244356,
    "Uranus": 5794551.8803,
    "Neptune": 6836528.465,
}
MOON_IDS = {
    "Moon": ("301", "Earth"), "Io": ("501", "Jupiter"), "Europa": ("502", "Jupiter"),
    "Ganymede": ("503", "Jupiter"), "Callisto": ("504", "Jupiter"),
    "Mimas": ("601", "Saturn"), "Enceladus": ("602", "Saturn"), "Tethys": ("603", "Saturn"),
    "Dione": ("604", "Saturn"), "Rhea": ("605", "Saturn"), "Titan": ("606", "Saturn"),
    "Hyperion": ("607", "Saturn"), "Iapetus": ("608", "Saturn"),
    "Miranda": ("705", "Uranus"), "Ariel": ("701", "Uranus"), "Umbriel": ("702", "Uranus"),
    "Titania": ("703", "Uranus"), "Oberon": ("704", "Uranus"),
    "Triton": ("801", "Neptune"), "Nereid": ("802", "Neptune"), "Proteus": ("808", "Neptune"),
    "Charon": ("901", "Pluto"),
}
# Satellites of TNOs: no Horizons ephemeris before 2000 -> replaced.
SKIP_RAW_PREFIXES = ["Dysnomia", "Vanth", "Ilmare", "Actaea", "Hi?iaka", "Hiʻiaka", "Hi'iaka"]

# UTC instants to sample: the epoch and a validation grid (Voyager 2 key dates + later).
# 1979-07-09 06:09 UTC Jupiter closest approach; 1981-08-26 04:00 Saturn;
# 1986-01-24 17:00 Uranus; 1989-08-25 04:00 Neptune (approximate closest-approach days).
CHECK_DATES = [
    ("1976-08-20T00:00:00Z", "epoch (00:00 UTC)"),
    ("1977-08-20T14:29:00Z", "Voyager 2 launch"),
    ("1979-07-09T06:09:00Z", "Voyager 2 Jupiter"),
    ("1981-08-26T04:00:00Z", "Voyager 2 Saturn"),
    ("1986-01-24T17:00:00Z", "Voyager 2 Uranus"),
    ("1989-08-25T04:00:00Z", "Voyager 2 Neptune"),
    ("1990-01-01T00:00:00Z", "1990"),
    ("2000-01-01T00:00:00Z", "2000"),
    ("2016-01-01T00:00:00Z", "2016"),
    ("2026-01-01T00:00:00Z", "2026"),
]

# Exact DE441 small-body GMs (km^3/s^2 -> m^3/s^2 via *1e9) from
# Tools/P1bTests/Study/jpl/de441_asteroids.csv (au^3/day^2).
DE441_CSV = os.path.abspath(os.path.join(HERE, "..", "P1bTests", "Study", "jpl", "de441_asteroids.csv"))

DISPLAY_OVERRIDES = {
    "G?kun??homdima": "G!kun||'homdima",
    "Mani": "Mani",
    "2014 UZ224 (DeeDee)": "2014 UZ224",
    "2018 VG18 (Farout)": "2018 VG18",
    "2012 VP113 (Biden)": "2012 VP113",
    "2004 XR190 (Buffy)": "2004 XR190",
    "2023 KQ14 (Ammonite)": "2023 KQ14",
}


def load_wiki_rows():
    with open(WIKI_CACHE, encoding="utf-8") as fh:
        rows = json.load(fh)
    rows.sort(key=lambda r: -r["radius"])
    return rows


def compact_name(raw):
    raw = raw.strip()
    for key, val in DISPLAY_OVERRIDES.items():
        raw = raw.replace(key, val)
    return raw


def classify(row):
    """Return dict(name, type, parent, command, radiusKm) or None to skip."""
    raw = compact_name(row["raw"])
    radius = float(row["radius"])
    typ = (row.get("type") or "").lower()

    # Sun
    if raw == "Sun":
        return dict(name="Sun", kind="star", parent=None, command="10", radiusKm=radius)

    # Planets
    first = raw.split()[0]
    if first in PLANET_IDS and raw == first:
        kind = "dwarf" if first == "Pluto" else "planet"
        return dict(name=first, kind=kind, parent=None if first == "Pluto" else None,
                    command=PLANET_IDS[first], radiusKm=radius)

    # Known planetary moons: raw starts with moon name followed by planet + roman numeral
    if first in MOON_IDS and len(raw.split()) >= 3:
        mid, parent = MOON_IDS[first]
        return dict(name=first, kind="moon", parent=parent, command=mid, radiusKm=radius)

    # Satellites of TNOs (Dysnomia, Vanth, Ilmare, Actaea, Hi'iaka): no pre-2000 Horizons ephemeris.
    if "moon of" in typ:
        return None
    if any(raw.startswith(p) for p in SKIP_RAW_PREFIXES):
        return None

    # Trailing catalogue number? e.g. "Ceres 1", "Vesta 4", "Aya 55565", "2004 NT33 444030"
    tokens = raw.split()
    number = None
    if len(tokens) >= 2 and tokens[-1].isdigit() and int(tokens[-1]) != 0:
        number = tokens[-1]
        name = " ".join(tokens[:-1])
    else:
        name = raw

    name = name.strip()
    if number is not None:
        # Pluto's 134340 is handled as planet above? "Pluto 134340" would land here otherwise.
        if number == "134340":
            return dict(name="Pluto", kind="dwarf", parent=None, command="999", radiusKm=radius)
        if name == "Europa":
            name = "52 Europa"  # avoid collision with Jupiter's moon Europa
        command = number + ";"
    else:
        # Designation only, e.g. "2021 DR15", "2014 UZ224", "2014 AN55".
        command = "DES=" + name + ";"

    # keep the name short and ASCII: drop parenthetical nicknames already stripped
    lower = typ
    if "moon" in lower:
        kind = "moon"
    elif "belt asteroid" in lower or "trojan" in lower or "centaur" in lower:
        kind = "asteroid"
    elif "dwarf" in lower or name in ("Ceres",):
        kind = "dwarf"
    else:
        kind = "tno"
    return dict(name=name, kind=kind, parent=None, command=command, radiusKm=radius)


def build_selection(limit=100):
    rows = load_wiki_rows()
    selected = []
    for row in rows:
        item = classify(row)
        if item is None:
            continue
        item["wikiRaw"] = row["raw"]
        item["wikiRadiusRaw"] = row.get("radius_raw")
        item["wikiMassRaw"] = row.get("mass")
        item["wikiType"] = row.get("type")
        item["wikiTable"] = row.get("table", 1)
        selected.append(item)
        if len(selected) >= limit:
            break
    return selected


def parse_mass_kg(mass_raw, table):
    """Parse Wikipedia mass cell to kg. Table 0 is 10^21 kg, tables 1/2 are 10^18 kg."""
    if not mass_raw or mass_raw == "nan":
        return None
    s = str(mass_raw)
    m = re.search(r"(\d+(?:\.\d+)?)", s.replace("\xa0", " ").replace(",", ""))
    if not m:
        return None
    val = float(m.group(1))
    # decide scale: table0 has 21, tables 1/2 have 18. The parser stored "table".
    factor = 1e21 if table == 0 else 1e18
    return val * factor


def jd_tdb(utc_iso):
    t = Time(utc_iso, scale="utc")
    return float(t.tdb.jd)


def http_get(url, cache_path, retries=4):
    if os.path.exists(cache_path):
        with open(cache_path, encoding="utf-8") as fh:
            return fh.read()
    last = None
    for attempt in range(retries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "AlmostRealSpace-GravityStand/1.0"})
            with urllib.request.urlopen(req, timeout=120) as resp:
                text = resp.read().decode("utf-8", errors="replace")
            if "API ERROR" in text and "$$SOE" not in text:
                raise RuntimeError(text[:300])
            with open(cache_path, "w", encoding="utf-8") as fh:
                fh.write(text)
            return text
        except Exception as exc:  # noqa: BLE001
            last = exc
            time.sleep(1.5 * (attempt + 1))
    raise RuntimeError("Horizons request failed: " + str(last))


def fetch_vectors(command, jds, tag):
    cache_name = re.sub(r"[^A-Za-z0-9_.-]+", "_", command) + "__" + tag + ".txt"
    cache_path = os.path.join(HORIZONS_CACHE, cache_name)
    params = {
        "format": "text",
        "COMMAND": "'" + command + "'",
        "EPHEM_TYPE": "'VECTORS'",
        "CENTER": "'500@0'",
        "TLIST": "'" + ",".join("%.10f" % jd for jd in jds) + "'",
        "VEC_TABLE": "'2'",
        "REF_PLANE": "'ECLIPTIC'",
        "REF_SYSTEM": "'J2000'",
        "OUT_UNITS": "'KM-S'",
        "CSV_FORMAT": "'YES'",
        "OBJ_DATA": "'NO'",
        "MAKE_EPHEM": "'YES'",
    }
    url = "https://ssd.jpl.nasa.gov/api/horizons.api?" + urllib.parse.urlencode(params)
    text = http_get(url, cache_path)
    kind = "head"
    rows = []
    for line in text.splitlines():
        s = line.strip()
        if s == "$$SOE":
            kind = "body"
            continue
        if s == "$$EOE":
            break
        if kind != "body" or not s:
            continue
        parts = [p.strip() for p in s.split(",")]
        if len(parts) < 8:
            continue
        jd = float(parts[0])
        p = [float(parts[2]) * 1000.0, float(parts[3]) * 1000.0, float(parts[4]) * 1000.0]
        v = [float(parts[5]) * 1000.0, float(parts[6]) * 1000.0, float(parts[7]) * 1000.0]
        rows.append((jd, p, v))
    if len(rows) != len(jds):
        raise RuntimeError("%s: expected %d rows, got %d (%s)" % (command, len(jds), len(rows), text[-300:]))
    return rows


def fetch_obj_data(command):
    cache_name = re.sub(r"[^A-Za-z0-9_.-]+", "_", command) + "__obj.txt"
    cache_path = os.path.join(HORIZONS_CACHE, cache_name)
    params = {
        "format": "text",
        "COMMAND": "'" + command + "'",
        "OBJ_DATA": "'YES'",
        "MAKE_EPHEM": "'NO'",
    }
    url = "https://ssd.jpl.nasa.gov/api/horizons.api?" + urllib.parse.urlencode(params)
    return http_get(url, cache_path)


def parse_obj_data(text):
    gm = None
    radius_km = None
    for line in text.splitlines():
        s = line.strip()
        # GM, km^3/s^2 = 398600.435436 ; GM (km^3/s^2) = ...
        m = re.search(r"\bGM\b[^=\n]*=\s*([0-9]+(?:\.[0-9]*)?(?:[Ee][+\-]?[0-9]+)?)", s)
        if m and gm is None:
            gm = float(m.group(1))
        m = re.search(r"(?:Vol\.?\s*mean\s*radius|Mean\s*radius|Vol\.\s*Mean\s*Radius)[^=\n]*=\s*([0-9]+(?:\.[0-9]*)?)", s, re.I)
        if m and radius_km is None:
            radius_km = float(m.group(1))
        m = re.search(r"\bRAD\s*=\s*([0-9]+(?:\.[0-9]*)?)", s)
        if m and radius_km is None:
            radius_km = float(m.group(1))
    return gm, radius_km


def load_de441_gms():
    table = {}
    if not os.path.exists(DE441_CSV):
        return table
    AU3_DAY2 = AU * AU * AU / 86400.0 / 86400.0
    with open(DE441_CSV, encoding="utf-8") as fh:
        next(fh, None)
        for line in fh:
            parts = line.strip().split(",")
            if len(parts) != 2:
                continue
            try:
                num = int(parts[0])
                gm = float(parts[1]) * AU3_DAY2 / 1e9  # m^3/s^2 -> km^3/s^2
                table[num] = gm
            except ValueError:
                continue
    return table


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--limit", type=int, default=100)
    args = ap.parse_args()

    os.makedirs(HORIZONS_CACHE, exist_ok=True)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)

    selection = build_selection(args.limit)
    print("selected", len(selection))
    if args.check:
        for i, s in enumerate(selection, 1):
            print("%3d %-22s %-8s parent=%-8s cmd=%-28s R=%8.2f km" % (
                i, s["name"], s["kind"], str(s["parent"]), s["command"], s["radiusKm"]))
        return

    # Legacy Keplerian elements from Horizons are not needed: vectors + GM are.
    epochs_utc = [d for d, _ in CHECK_DATES]
    jds = [jd_tdb(d) for d in epochs_utc]
    check_meta = [{"utc": d, "label": lab, "tdbJd": jd} for (d, lab), jd in zip(CHECK_DATES, jds)]

    de441_gm_km = load_de441_gms()

    # Parent relationships: planets orbit the Sun; moons orbit their planet;
    # small bodies orbit the Sun.  (Pluto is a heliocentric "dwarf" body; Charon orbits Pluto.)
    def fetch_one(item):
        rows = fetch_vectors(item["command"], jds, "main")
        try:
            obj_text = fetch_obj_data(item["command"])
            gm_km, rad_km = parse_obj_data(obj_text)
        except Exception:  # noqa: BLE001
            gm_km, rad_km = None, None
        return rows, gm_km, rad_km

    from concurrent.futures import ThreadPoolExecutor
    results = {}
    failures = []
    with ThreadPoolExecutor(max_workers=6) as pool:
        futures = {pool.submit(fetch_one, item): item for item in selection}
        from concurrent.futures import as_completed
        done = 0
        for fut in as_completed(futures):
            item = futures[fut]
            done += 1
            try:
                results[item["name"]] = fut.result()
                if done % 10 == 0 or done == len(selection):
                    print("fetched %d/%d (%s)" % (done, len(selection), item["name"]), flush=True)
            except Exception as exc:  # noqa: BLE001
                failures.append((item["name"], item["command"], str(exc)[:200]))
                print("FAIL", item["name"], item["command"], str(exc)[:160], flush=True)

    # System barycentre states for the consistent planet+moons reconstruction.
    bary_results = {}
    for sysname, (cmd, _moons) in SYSTEM_BARYCENTERS.items():
        try:
            bary_results[sysname] = fetch_vectors(cmd, jds, "bary")
        except Exception as exc:  # noqa: BLE001
            print("WARN barycentre", sysname, cmd, str(exc)[:120])

    out_bodies = []
    for idx, item in enumerate(selection):
        name = item["name"]
        if name not in results:
            continue
        rows, gm_km, rad_km = results[name]

        radius_km = item["radiusKm"]
        gm_source = ""
        if item["command"] in ("10",):
            gm_source = "Horizons DE441"
        # Use DE441 exact GMs for numbered small bodies if available
        num = None
        m = re.match(r"^(\d+);$", item["command"])
        if m:
            num = int(m.group(1))
        if item["kind"] == "star":
            gm_km = gm_km or 132712440041.93938
            gm_source = "Horizons (DE441)"
        elif item["kind"] == "planet":
            gm_source = "Horizons (DE441)"
        elif item["kind"] == "moon" and gm_km is not None:
            gm_source = "Horizons satellite physical data"
        elif item["kind"] == "dwarf" and name == "Pluto" and gm_km is not None:
            gm_source = "Horizons (PLU060)"
        elif num is not None and num in de441_gm_km:
            gm_km = de441_gm_km[num]
            gm_source = "DE441 IOM 392R-21-005 Table 1"
        elif gm_km is not None:
            gm_source = "Horizons small-body data"
        else:
            mass_kg = parse_mass_kg(item.get("wikiMassRaw"), item.get("wikiTable", 1))
            if mass_kg is not None:
                gm_km = G * mass_kg / 1e9
                gm_source = "Wikipedia mass estimate -> G*M"
            else:
                # Nominal: 1 g/cm^3 sphere; dynamically negligible.
                r_m = radius_km * 1000.0
                mass_kg = (4.0 / 3.0) * 3.141592653589793 * r_m ** 3 * 1000.0
                gm_km = G * mass_kg / 1e9
                gm_source = "nominal 1 g/cm^3 estimate"

        if gm_km is None or gm_km <= 0:
            gm_km = 1e-12
            gm_source = "placeholder"

        parent = item["parent"]
        if parent is None and item["kind"] != "star":
            parent = "Sun"

        body = {
            "rank": idx + 1,
            "name": name,
            "kind": item["kind"],
            "parent": parent,
            "horizonsId": item["command"],
            "wikiRaw": item.get("wikiRaw"),
            "wikiType": item.get("wikiType"),
            "radiusKm": radius_km,
            "radiusMeters": radius_km * 1000.0,
            "gmKm3S2": gm_km,
            "gmM3S2": gm_km * 1e9,
            "gmSource": gm_source,
            "massKg": (gm_km * 1e9) / G,
            "stateEpoch": {"tdbJd": rows[0][0], "p": rows[0][1], "v": rows[0][2]},
            "checks": [
                {"tdbJd": rows[k][0], "utc": check_meta[k]["utc"], "label": check_meta[k]["label"],
                 "p": rows[k][1], "v": rows[k][2]}
                for k in range(len(rows))
            ],
        }
        out_bodies.append(body)

    # ------------------------------------------------------------------
    # Reconstruct consistent planet centres: DE441 system barycentre B minus
    # the mass-weighted relative moon offsets r_m (measured from the merged
    # planet-centre solution; relative moon states are the accurate part):
    #   R_planet = B - Σ (gm_m / GM_system) r_m ;  R_moon = R_planet + r_m.
    # Then the mass-weighted barycentre of the system is exactly B.
    # ------------------------------------------------------------------
    body_map = {b["name"]: b for b in out_bodies}
    for sysname, (bary_cmd, moon_names) in SYSTEM_BARYCENTERS.items():
        if sysname not in body_map or sysname not in bary_results:
            continue
        planet = body_map[sysname]
        moons = [body_map[m] for m in moon_names if m in body_map]
        moon_gm_sum = sum(m["gmKm3S2"] for m in moons)
        if sysname in SYSTEM_GM_KM3S2:
            sys_gm = SYSTEM_GM_KM3S2[sysname]
        else:
            sys_gm = planet["gmKm3S2"] + moon_gm_sum
        new_planet_gm = sys_gm - moon_gm_sum
        if new_planet_gm <= 0:
            raise RuntimeError("bad system GM split for " + sysname)
        planet["gmKm3S2"] = new_planet_gm
        planet["gmM3S2"] = new_planet_gm * 1e9
        planet["massKg"] = planet["gmM3S2"] / G
        planet["systemGmKm3S2"] = sys_gm
        planet["systemBarycenterId"] = bary_cmd
        planet["gmSource"] = planet["gmSource"] + " (DE441 system GM split: planet = system − moons)"

        bary_rows = bary_results[sysname]
        if len(bary_rows) != len(jds):
            raise RuntimeError("barycentre rows mismatch for " + sysname)

        def reconstruct(raw_planet_p, raw_planet_v, raw_moons_pv, bary_p, bary_v):
            num_p = [0.0, 0.0, 0.0]
            num_v = [0.0, 0.0, 0.0]
            rels = []
            for m, (mp, mv) in zip(moons, raw_moons_pv):
                rp = [mp[k] - raw_planet_p[k] for k in range(3)]
                rv = [mv[k] - raw_planet_v[k] for k in range(3)]
                rels.append((rp, rv))
                w = m["gmKm3S2"] / sys_gm
                for k in range(3):
                    num_p[k] += w * rp[k]
                    num_v[k] += w * rv[k]
            pp = [bary_p[k] - num_p[k] for k in range(3)]
            pv = [bary_v[k] - num_v[k] for k in range(3)]
            return pp, pv, rels

        # Epoch state
        raw_p = planet["stateEpoch"]["p"]
        raw_v = planet["stateEpoch"]["v"]
        raw_moons = [(m["stateEpoch"]["p"], m["stateEpoch"]["v"]) for m in moons]
        pp, pv, rels = reconstruct(raw_p, raw_v, raw_moons, bary_rows[0][1], bary_rows[0][2])
        planet["stateEpoch"]["p"] = pp
        planet["stateEpoch"]["v"] = pv
        for m, (rp, rv) in zip(moons, rels):
            m["stateEpoch"]["p"] = [pp[k] + rp[k] for k in range(3)]
            m["stateEpoch"]["v"] = [pv[k] + rv[k] for k in range(3)]

        # Check epochs
        for j in range(len(jds)):
            raw_p = planet["checks"][j]["p"]
            raw_v = planet["checks"][j]["v"]
            raw_moons = [(m["checks"][j]["p"], m["checks"][j]["v"]) for m in moons]
            pp, pv, rels = reconstruct(raw_p, raw_v, raw_moons, bary_rows[j][1], bary_rows[j][2])
            planet["checks"][j]["p"] = pp
            planet["checks"][j]["v"] = pv
            for m, (rp, rv) in zip(moons, rels):
                m["checks"][j]["p"] = [pp[k] + rp[k] for k in range(3)]
                m["checks"][j]["v"] = [pv[k] + rv[k] for k in range(3)]

    # Resolve parent names -> indices, validate hierarchy and names.
    by_name = {b["name"]: i for i, b in enumerate(out_bodies)}
    for b in out_bodies:
        p = b["parent"]
        b["parentIndex"] = -1 if p is None else by_name.get(p, -2)
        if p is not None and b["parentIndex"] < 0:
            raise RuntimeError("unknown parent %s for %s" % (p, b["name"]))

    data = {
        "schema": 1,
        "title": "Solar System — 100 largest bodies (Gravity Stand)",
        "epochUtc": CHECK_DATES[0][0],
        "epochTdbJd": jds[0],
        "timeScaleNote": "Epoch is 1976-08-20 00:00:00 UTC; Horizons vectors evaluated at TDB JD %.10f (+47.1828 s)." % jds[0],
        "frame": "ICRF/J2000 ecliptic, solar-system barycentre (Horizons 500@0)",
        "units": "m, m/s, kg, m^3/s^2",
        "source": "NASA/JPL Horizons API (DE441 planets/moons + small-body solutions); radii from Wikipedia 'List of Solar System objects by size' (2026-12-17 snapshot); DE441 small-body GMs from JPL IOM 392R-21-005 Table 1",
        "notes": [
            "List = top 100 by mean radius; five TNO satellites without pre-2000 Horizons ephemerides were replaced by the next largest bodies: Interamnia, 2007 OC10, 52 Europa, 1999 CD158, 2023 KQ14.",
            "Positions/velocities are centre-of-mass states in the ecliptic J2000 frame, barycentric.",
            "Planet centres are reconstructed from DE441 system barycentres minus the mass-weighted relative moon offsets (Horizons planet-centre merged solutions for Uranus drift by hundreds of km from DE441); total system GMs match DE441.",
            "GMs: exact DE441/satellite values where published; Wikipedia mass or nominal density estimates for minor TNOs (dynamically negligible).",
        ],
        "checkEpochs": check_meta,
        "bodies": out_bodies,
    }
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump(data, fh, indent=1, ensure_ascii=False)
    print("wrote", OUT, "bodies:", len(out_bodies))
    if failures:
        print("FAILURES:", len(failures))
        for f in failures:
            print("  ", f)
        sys.exit(1)


if __name__ == "__main__":
    main()
