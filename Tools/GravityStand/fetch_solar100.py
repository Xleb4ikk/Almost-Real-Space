"""Fetch the 103-body Solar System dataset for the Gravity Stand.

Data source: NASA/JPL Horizons API (DE441/DE442 for planets/moons, small-body
solutions for asteroids/TNOs).  Epoch: 1970-01-01 00:00:00 UTC, expressed as
its TDB Julian Date (Horizons vectors are TDB).  Frames: ICRF/J2000 ecliptic,
solar-system barycentre (500@0); units converted to m and m/s.

The base list is the Wikipedia "List of Solar System objects by size"
mean-radius ranking (captured 2026-12-17 in cache/wiki_top140.json), with five
trans-Neptunian binaries' satellites replaced by the next largest bodies: JPL
Horizons has no pre-2000 ephemeris for Dysnomia, Vanth, Ilmare, Actaea and
Hi'iaka.  Replacements: Interamnia, 2007 OC10, 52 Europa, 1999 CD158 and
2023 KQ14.  Three small moons required by the matching JPL satellite solutions
are appended: Puck (Uranus), Hyperion and Phoebe (Saturn).

Usage:
    python fetch_solar100.py            # fetch missing cache entries, write JSON
    python fetch_solar100.py --check    # only print what would be done
"""

import argparse
import io
import json
import math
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
OUT = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "solar100_1970.json"))

G = 6.67430e-11
AU = 1.495978707e11
OBLIQUITY_J2000_ARCSEC = 84381.412  # JPL SSD astrodynamic parameters (IAU 2006)

# Oblateness and rotation-pole data added in schema 2.  Every number is sourced;
# the exact values and references were retrieved on 2026-12-18.
# j2/j4/j6/c22 are UNNORMALIZED harmonics at j2ReferenceRadiusMeters.
# Pole RA/Dec are ICRF J2000 values from NAIF pck00011.tpc (IAU WGCCRE 2015;
# Earth/Moon from IAU 2009), rotated to ecliptic J2000 below.
OBLATENESS = {
    "Sun": dict(
        j2=2.0e-7, j4=0.0, j6=0.0, c22=0.0, r=695700000.0, ra=286.13, dec=63.87,
        src="NASA/JPL DE421 (Folkner et al. 2008) solar J2=2.0e-7; radius IAU 2015 nominal / NAIF pck00011; retrieved 2026-12-18"),
    "Earth": dict(
        j2=1.0826263354394277e-3, j4=-1.6199743057822201e-6, j6=5.406167899402316e-7, c22=0.0,
        r=6378136.3, ra=0.0, dec=90.0,
        src="NASA/JPL D-32296 Appendix C.2 (GGM02C, normalized Jn converted to unnormalized Jn by sqrt(2n+1)); retrieved 2026-12-18"),
    "Moon": dict(
        j2=2.0326102753311434e-4, j4=-9.64228635084e-6, j6=-1.3574145711033257e-5, c22=0.0,
        r=1738000.0, ra=269.9949, dec=66.5392,
        src="NASA/JPL D-32296 Appendix C.1 (LP150Q, normalized Jn converted to unnormalized Jn by sqrt(2n+1)); retrieved 2026-12-18"),
    "Mars": dict(
        j2=1.956608633534895e-3, j4=-1.53876451692e-5, j6=-4.854808220916071e-6, c22=0.0,
        r=3396000.0, ra=317.269202, dec=54.432516,
        src="NASA/JPL PDS MRO120F SHADR (Konopliv et al. 2020), pds-geosciences.wustl.edu/mro/mro-m-rss-5-sdp-v1/mrors_1xxx/data/shadr/jgmro_120f_sha.tab, retrieved 2026-12-18 (normalized C20/C40/C60 converted)"),
    "Jupiter": dict(
        j2=0.0146965063, j4=-0.0005866085, j6=0.0000342007, c22=0.0,
        r=71492000.0, ra=268.056595, dec=64.495303,
        src="NASA/JPL JUP365.26 (jup365.cmt J502=1.46965063e-2, J504, J506; Rref=71,492 km, unnormalized); retrieved 2026-12-19"),
    "Saturn": dict(
        j2=0.01629061510215236, j4=-0.0009351185734877162, j6=8.676367491774778e-5, c22=0.0,
        r=60330000.0, ra=40.59487211316282, dec=83.53435144537646,
        poleSrc="NASA/JPL SAT441.24 sat441.cmt (ZACPL6/ZDEPL6)",
        src="NASA/JPL SAT441.24 (sat441.cmt: J602/J604/J606 at R=60,330 km; pole ZACPL6/ZDEPL6); retrieved 2026-12-20"),
    "Uranus": dict(
        j2=3.508966976546036e-3, j4=-3.579347133056984e-5, j6=5.75e-7, c22=0.0,
        r=25559000.0, ra=77.31186370800411, dec=15.17140155748226,
        poleSrc="NASA/JPL URA182.21 ura184_part-3.cmt (ZACPL7/ZDEPL7)",
        src="NASA/JPL URA182.21 (ura184_part-3.cmt: J702/J704/J706 at R=25,559 km; pole ZACPL7/ZDEPL7); fields used by the major moons in ura184_merged; retrieved 2026-12-20"),
    # SURROGATE, not a physical Puck gravity field.  Horizons' ura184_merged gives
    # Puck from URA184 (J2=4.035987277058390e-3) while the five major moons come
    # from URA182 (J2=3.508966976546036e-3).  One central J2 cannot satisfy both;
    # the engine's satellite quadrupole pair adds 1.5*(J2+6*C22)*(R/r)^2 on the
    # satellite-parent pair, so C22=dJ2/6 with R=R_Uranus applies the missing
    # central J2 difference to Puck only (J2/J4/J6 stay zero, no extra zonal source).
    "Puck": dict(
        j2=0.0, j4=0.0, j6=0.0,
        c22=(4.035987277058390e-3 - 3.508966976546036e-3) / 6.0,
        r=25559000.0,
        src="SURROGATE effective central J2 delta (URA184 J2 - URA182 J2)/6 via C22; NOT physical Puck oblateness"),
    "Neptune": dict(
        j2=3.536205996177839e-3, j4=-3.595236402334314e-5, j6=5.461372305640038e-7, c22=0.0,
        r=24764000.0, ra=299.4129156863023, dec=43.35186141539896,
        poleSrc="NASA/JPL NEP098 nep098_part-1.cmt (ZACPL8/ZDEPL8)",
        src="NASA/JPL NEP098 (nep098_part-1.cmt: J802/J804/J806 at R=24,764 km; pole ZACPL8/ZDEPL8); retrieved 2026-12-20"),
    # Saturn/Jupiter satellites: unnormalized J2/C22, reference equatorial radius.
    "Enceladus": dict(
        j2=0.005434, j4=0.0, j6=0.0, c22=0.001493, r=256600.0,
        src="NASA/JPL SAT441 (sat441.cmt, S2=Enceladus: unnormalized J2/C22; reference equatorial radius from SAT441 paper Table 7/Jacobson 2022 AJ 164 199); retrieved 2026-12-18"),
    "Rhea": dict(
        j2=0.0008929, j4=0.0, j6=0.0, c22=0.0002392, r=765000.0,
        src="NASA/JPL SAT441 (sat441.cmt, S5=Rhea: unnormalized J2/C22; reference equatorial radius from SAT441 paper Table 7/Jacobson 2022 AJ 164 199); retrieved 2026-12-18"),
    "Dione": dict(
        j2=0.001456, j4=0.0, j6=0.0, c22=0.0003557, r=563400.0,
        src="NASA/JPL SAT441 (sat441.cmt, S4=Dione: unnormalized J2/C22; reference equatorial radius from SAT441 paper Table 7/Jacobson 2022 AJ 164 199); retrieved 2026-12-18"),
    "Titan": dict(
        j2=3.244e-05, j4=0.0, j6=0.0, c22=1.037e-05, r=2575000.0,
        src="NASA/JPL SAT441 (sat441.cmt, S6=Titan: unnormalized J2/C22; reference equatorial radius from SAT441 paper Table 7/Jacobson 2022 AJ 164 199); retrieved 2026-12-18"),
    "Io": dict(
        j2=0.0018236, j4=0.0, j6=0.0, c22=0.0005497, r=1829400.0,
        src="NASA/JPL JUP365 (jup365.cmt, S1=Io: S*J2, S*C22, S*RADEQ, unnormalized); retrieved 2026-12-18"),
    "Europa": dict(
        j2=0.0004389, j4=0.0, j6=0.0, c22=0.0001324, r=1562600.0,
        src="NASA/JPL JUP365 (jup365.cmt, S2=Europa: S*J2, S*C22, S*RADEQ, unnormalized); retrieved 2026-12-18"),
    "Ganymede": dict(
        j2=0.0001335, j4=0.0, j6=0.0, c22=4e-05, r=2631200.0,
        src="NASA/JPL JUP365 (jup365.cmt, S3=Ganymede: S*J2, S*C22, S*RADEQ, unnormalized); retrieved 2026-12-18"),
    "Callisto": dict(
        j2=3.66e-05, j4=0.0, j6=0.0, c22=1e-05, r=2410300.0,
        src="NASA/JPL JUP365 (jup365.cmt, S4=Callisto: S*J2, S*C22, S*RADEQ, unnormalized); retrieved 2026-12-18"),
}


def pole_ecliptic_j2000(ra_deg, dec_deg):
    """ICRF equatorial RA/Dec -> unit vector in ecliptic J2000."""
    eps = math.radians(OBLIQUITY_J2000_ARCSEC / 3600.0)
    a = math.radians(ra_deg)
    d = math.radians(dec_deg)
    xe = math.cos(d) * math.cos(a)
    ye = math.cos(d) * math.sin(a)
    ze = math.sin(d)
    x = xe
    y = ye * math.cos(eps) + ze * math.sin(eps)
    z = -ye * math.sin(eps) + ze * math.cos(eps)
    return [x, y, z]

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
    "Saturn": ("6", ["Mimas", "Enceladus", "Tethys", "Dione", "Rhea", "Titan", "Hyperion", "Iapetus", "Phoebe"]),
    "Uranus": ("7", ["Miranda", "Ariel", "Umbriel", "Titania", "Oberon", "Puck"]),
    "Neptune": ("8", ["Triton", "Proteus", "Nereid"]),
    "Pluto": ("9", ["Charon"]),
}
# Planet body GMs (km^3/s^2) from the matching JPL satellite solutions.  Where a
# solution's central mass must be represented without extra body records, the
# mass of unmodelled central material is added to the planet GM (documented).
# The represented system GM is then planet GM + our moon GMs and is stored as
# systemGmKm3S2; this avoids the old "system GM minus whatever moons are in the
# top-100 list" bug (Neptune lost Proteus and Nereid twice).
PLANET_GM_KM3S2 = {
    "Jupiter": (
        126686532.09772185,
        "NASA/JPL JUP365.26 Jupiter GM 126686531.9003704 + unrepresented inner moons "
        "(Amalthea+Thebe+Adrastea+Metis = 0.197351453 km^3/s^2)"),
    "Saturn": (
        37931207.357837416,
        "NASA/JPL SAT441.24 Saturn GM 37931206.23436167 + rings RINGM1+RINGM2+RINGM4 "
        "(1.123) + unrepresented Helene (0.000475742) = SAT441 System"),
    "Uranus": (
        5793950.608872973,
        "NASA/JPL URA184 Uranus GM (ura184_part-3.cmt); major-moon dynamics uses the URA182 J2/J4/J6 field above"),
    "Neptune": (
        6835100.562039915,
        "NASA/JPL NEP098 Neptune GM 6835099.968446816 + inner moons Naiad..Larissa "
        "(total 0.593593098; Hippocamp GM=0)"),
    "Pluto": (
        869.3261226311508,
        "NASA/JPL PLU060 Pluto GM (plu060.cmt)"),
}
# Satellite GMs from the corresponding JPL satellite ephemeris solutions (km^3/s^2).
# These override Horizons' *_obj.txt values, which are often older/rounded and
# inconsistent with the states of the merged satellite ephemeris (e.g. Uranus moons).
SATELLITE_GM_KM3S2 = {
    # JUP365.26 (jup365.cmt)
    "Io": (5959.915466180539, "NASA/JPL JUP365.26 (jup365.cmt)"),
    "Europa": (3202.712099607295, "NASA/JPL JUP365.26 (jup365.cmt)"),
    "Ganymede": (9887.832752719638, "NASA/JPL JUP365.26 (jup365.cmt)"),
    "Callisto": (7179.283402579837, "NASA/JPL JUP365.26 (jup365.cmt)"),
    # SAT441.24 (sat441.cmt)
    "Mimas": (2.503488768152587, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Enceladus": (7.210366688598896, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Tethys": (41.21352885489587, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Dione": (73.11607172482067, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Rhea": (153.9417519146563, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Titan": (8978.137095521046, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Hyperion": (0.3704913747932265, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Iapetus": (120.5151060137642, "NASA/JPL SAT441.24 (sat441.cmt)"),
    "Phoebe": (0.5547860052791678, "NASA/JPL SAT441.24 (sat441.cmt)"),
    # URA182.21 (ura184_part-3.cmt)
    "Miranda": (4.105527241181560, "NASA/JPL URA182.21 (ura184_part-3.cmt)"),
    "Ariel": (83.43074677282458, "NASA/JPL URA182.21 (ura184_part-3.cmt)"),
    "Umbriel": (85.40300422326412, "NASA/JPL URA182.21 (ura184_part-3.cmt)"),
    "Titania": (222.800635187975400, "NASA/JPL URA182.21 (ura184_part-3.cmt)"),
    "Oberon": (214.209839940734700, "NASA/JPL URA182.21 (ura184_part-3.cmt)"),
    "Puck": (0.12894251811034, "NASA/JPL URA184 (ura184_part-3.cmt)"),
    # NEP098 (nep098_part-1.cmt)
    "Triton": (1428.495462910464, "NASA/JPL NEP098 (nep098_part-1.cmt)"),
    "Proteus": (2.583422379120727, "NASA/JPL NEP098 (nep098_part-1.cmt)"),
    "Nereid": (1e-12, "NASA/JPL NEP098 lists GM=0 (negligible; stored as 1e-12 placeholder)"),
    # PLU060 (plu060.cmt)
    "Charon": (106.1011388236118, "NASA/JPL PLU060 (plu060.cmt)"),
}
MOON_IDS = {
    "Moon": ("301", "Earth"), "Io": ("501", "Jupiter"), "Europa": ("502", "Jupiter"),
    "Ganymede": ("503", "Jupiter"), "Callisto": ("504", "Jupiter"),
    "Mimas": ("601", "Saturn"), "Enceladus": ("602", "Saturn"), "Tethys": ("603", "Saturn"),
    "Dione": ("604", "Saturn"), "Rhea": ("605", "Saturn"), "Titan": ("606", "Saturn"),
    "Hyperion": ("607", "Saturn"), "Iapetus": ("608", "Saturn"), "Phoebe": ("609", "Saturn"),
    "Miranda": ("705", "Uranus"), "Ariel": ("701", "Uranus"), "Umbriel": ("702", "Uranus"),
    "Titania": ("703", "Uranus"), "Oberon": ("704", "Uranus"), "Puck": ("715", "Uranus"),
    "Triton": ("801", "Neptune"), "Nereid": ("802", "Neptune"), "Proteus": ("808", "Neptune"),
    "Charon": ("901", "Pluto"),
}
# Three dynamically important moons are below the top-100 radius cutoff but are
# part of the JPL satellite solutions above: Hyperion (4:3 resonance with Titan),
# Phoebe (SAT441 outer moon) and Puck (strong pull on the Uranian moons).  They
# are appended after the top-100 selection and bring the dataset to 103 bodies.
EXTRA_BODIES = [
    dict(name="Puck", kind="moon", parent="Uranus", command="715", radiusKm=80.9,
         wikiRaw=None, wikiType="moon of Uranus", wikiMassRaw=None, wikiTable=1),
    dict(name="Hyperion", kind="moon", parent="Saturn", command="607", radiusKm=135.0,
         wikiRaw="Hyperion Saturn VII", wikiType="moon of Saturn", wikiMassRaw=None, wikiTable=2),
    dict(name="Phoebe", kind="moon", parent="Saturn", command="609", radiusKm=106.5,
         wikiRaw="Phoebe Saturn IX", wikiType="moon of Saturn", wikiMassRaw=None, wikiTable=2),
]
# Satellites of TNOs: no Horizons ephemeris before 2000 -> replaced.
SKIP_RAW_PREFIXES = ["Dysnomia", "Vanth", "Ilmare", "Actaea", "Hi?iaka", "Hiʻiaka", "Hi'iaka"]

# UTC instants to sample: the epoch and a validation grid (Voyager 2 key dates + later).
# 1979-07-09 06:09 UTC Jupiter closest approach; 1981-08-26 04:00 Saturn;
# 1986-01-24 17:00 Uranus; 1989-08-25 04:00 Neptune (approximate closest-approach days).
CHECK_DATES = [
    ("1970-01-01T00:00:00Z", "epoch (00:00 UTC)"),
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
    names = {item["name"] for item in selected}
    for extra in EXTRA_BODIES:
        if extra["name"] not in names:
            selected.append(dict(extra))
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
        rows = fetch_vectors(item["command"], jds, "main1970")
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
            bary_results[sysname] = fetch_vectors(cmd, jds, "bary1970")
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
        elif name in PLANET_GM_KM3S2:
            gm_km, gm_source = PLANET_GM_KM3S2[name]
        elif item["kind"] == "planet":
            gm_source = "Horizons (DE441)"
        elif item["kind"] == "moon" and name in SATELLITE_GM_KM3S2:
            gm_km, gm_source = SATELLITE_GM_KM3S2[name]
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

        obl = OBLATENESS.get(name)
        if obl is not None:
            if "pole" in obl or "ra" not in obl:
                pole = list(obl.get("pole", [0.0, 0.0, 1.0]))
                pole_source = "default ecliptic north pole (no oblate pole required)"
            else:
                pole = pole_ecliptic_j2000(obl["ra"], obl["dec"])
                pole_source = (obl.get("poleSrc", "NASA/JPL NAIF pck00011.tpc (IAU WGCCRE 2015; Earth/Moon from IAU 2009)") +
                               "; RA=%.9f Dec=%.9f deg, rotated from ICRF equator to ecliptic J2000 with "
                               "obliquity 84381.412 arcsec" % (obl["ra"], obl["dec"]))
            obl_fields = {
                "j2": obl["j2"],
                "j4": obl["j4"],
                "j6": obl["j6"],
                "c22": obl.get("c22", 0.0),
                "j2ReferenceRadiusMeters": obl["r"],
                "polarAxisEcliptic": pole,
                "oblatenessSource": obl["src"],
                "poleSource": pole_source,
            }
        else:
            obl_fields = {
                "j2": 0.0,
                "j4": 0.0,
                "j6": 0.0,
                "c22": 0.0,
                "j2ReferenceRadiusMeters": 0.0,
                "polarAxisEcliptic": [0.0, 0.0, 1.0],
                "oblatenessSource": "point mass (no zonal harmonics in this model)",
                "poleSource": "default ecliptic north pole (no oblate pole required)",
            }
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
            **obl_fields,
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
        if planet["gmKm3S2"] <= 0:
            raise RuntimeError("bad planet GM for " + sysname)
        # Planet GM is already the solution value (with lumped unrepresented
        # central mass where applicable); the represented system mass is the sum
        # of planet + our moon GMs.
        sys_gm = planet["gmKm3S2"] + moon_gm_sum
        planet["systemGmKm3S2"] = sys_gm
        planet["systemBarycenterId"] = bary_cmd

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
        "schema": 2,
        "title": "Solar System — 103 bodies: 100 largest + Puck, Hyperion, Phoebe (Gravity Stand)",
        "epochUtc": CHECK_DATES[0][0],
        "epochTdbJd": jds[0],
        "timeScaleNote": "Epoch is 1970-01-01 00:00:00 UTC; Horizons vectors evaluated at TDB JD %.10f." % jds[0],
        "frame": "ICRF/J2000 ecliptic, solar-system barycentre (Horizons 500@0)",
        "units": "m, m/s, kg, m^3/s^2",
        "source": "NASA/JPL Horizons API (DE441 planets/moons + small-body solutions); radii from Wikipedia 'List of Solar System objects by size' (2026-12-17 snapshot); DE441 small-body GMs from JPL IOM 392R-21-005 Table 1",
        "notes": [
            "List = top 100 by mean radius; five TNO satellites without pre-2000 Horizons ephemerides were replaced by the next largest bodies: Interamnia, 2007 OC10, 52 Europa, 1999 CD158, 2023 KQ14.",
            "Positions/velocities are centre-of-mass states in the ecliptic J2000 frame, barycentric.",
            "Three moons below the top-100 radius cutoff are appended (103 bodies total): Puck (Uranus), Hyperion and Phoebe (Saturn), required by the matching JPL satellite solutions.",
            "Planet centres are reconstructed from DE441 system barycentres minus the mass-weighted relative moon offsets (Horizons planet-centre merged solutions for Uranus drift by hundreds of km from DE441); total system GMs match the source satellite solutions (SAT441, URA184, NEP098, PLU060).",
            "Planet GMs are explicit satellite-solution values; lumped central mass: Jupiter inner moons, Saturn rings+Helene, Neptune inner Naiad..Larissa. Source provenance is in each body's gmSource.",
            "Uranus mixed-solution note: ura184_merged uses URA182 gravity field (J2=3.508967e-3) for the major moons but URA184 (J2=4.035987e-3) for Puck. Puck's C22=8.78367e-5 at R=25,559 km is a documented surrogate for the missing central J2 difference, not a physical Puck oblateness; major moons keep the URA182 field.",
            "GMs: exact DE441/satellite values where published; Wikipedia mass or nominal density estimates for minor TNOs (dynamically negligible).",
            "Schema 2 adds J2/J4/J6/C22, reference equatorial radius, spin pole in ecliptic J2000 and provenance for the oblate bodies (Sun, Earth, Moon, Mars, Jupiter, Saturn, Uranus, Neptune and 8 Saturn/Jupiter moons); point-mass fallback is zero.",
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
