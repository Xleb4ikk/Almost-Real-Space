"""Fetch the DE441 small-body perturber layer for the Gravity Stand.

The list matches the JPL validation dossier headline model: the 343 main-belt
asteroids from JPL IOM 392R-21-005 Table 1 (Tools/P1bTests/Study/jpl/
de441_asteroids.csv), the 30 KBOs from add_kbos.py and the smooth 36-mass KBO
ring from add_kbo_ring.py (DE441 header.441), 409 nominal perturbers in all.

Bodies that are already among the 100 main bodies of solar100_1976.json are
excluded: their mass is already carried by the main-body layer and keeping a
duplicate would double-count it (and make a body attract its own copy).

States are JPL Horizons DE441 / small-body solutions at the dataset epoch
1976-08-20 00:00:00 UTC = TDB JD 2443010.5005460978, barycentric ecliptic
J2000, metres and metres/second.

Output: Assets/StreamingAssets/GravityStand/perturbers_1976.bin
Format (little-endian):
  magic "GSPERT01" (8 bytes)
  int32 version = 1
  int32 count
  double epochTdbJd
  double totalGmM3S2
  per body (80 bytes):
    char name[24] (ASCII, NUL padded)
    double gmM3S2
    double p[3], v[3]  (barycentric ecliptic J2000, m, m/s)

Raw Horizons responses are cached in Tools/GravityStand/cache/perturbers/.

Usage:
    python fetch_asteroid_perturbers.py            # fetch missing cache entries, write BIN
    python fetch_asteroid_perturbers.py --check    # print the selection only
"""

import argparse
import csv
import json
import math
import os
import re
import struct
import sys
import time
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor, as_completed

HERE = os.path.dirname(os.path.abspath(__file__))
CACHE = os.path.join(HERE, "cache", "perturbers")
DATASET = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "solar100_1976.json"))
OUT_BIN = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "perturbers_1976.bin"))
OUT_META = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "perturbers_1976.json"))
DE441_CSV = os.path.abspath(os.path.join(HERE, "..", "P1bTests", "Study", "jpl", "de441_asteroids.csv"))

AU = 1.495978707e11
DAY = 86400.0
AU3_DAY2 = AU * AU * AU / (DAY * DAY)

# 30 KBO perturbers from Tools/P1bTests/Study/jpl/add_kbos.py (GM, au^3/day^2,
# JPL IOM 392R-21-005 Table 1). Name, number (or None), GM.
KBOS = [
    ("Orcus", 90482, 9.4096246431561093e-14),
    ("2002 MS4", 307261, 7.6535017490671978e-14),
    ("2006 QH181", None, 6.9916025897378817e-14),
    ("Salacia", 120347, 6.5117020793631265e-14),
    ("2003 UZ413", 455502, 6.4838580755817233e-14),
    ("2003 AZ84", 208996, 6.0821235283947692e-14),
    ("2002 AW197", 55565, 6.0247324245997600e-14),
    ("Haumea", 136108, 5.9616300545042843e-13),
    ("Varuna", 20000, 5.4950752234118650e-14),
    ("Ixion", 28978, 4.5176656225097590e-14),
    ("Varda", 174567, 3.9657768869641912e-14),
    ("2004 GV9", 90568, 3.7193502373824432e-14),
    ("2004 XA192", 230965, 3.6450226020091094e-15),
    ("2005 RN43", 145452, 3.6285479917789626e-14),
    ("Makemake", 136472, 3.4318555006292089e-13),
    ("2010 KZ39", None, 2.9579875156960054e-14),
    ("2004 XR190", None, 2.9040995181884837e-14),
    ("2001 UR163", 42301, 2.7251938920337723e-14),
    ("2007 JJ43", 278361, 2.6769158975337699e-14),
    ("Gonggong", 225088, 2.5856788277090390e-13),
    ("2010 FX86", None, 2.5710342570810209e-14),
    ("Chaos", 19521, 2.5383796456297310e-14),
    ("Eris", 136199, 2.4854480302873160e-12),
    ("2002 TC302", 84522, 2.2819963431204538e-13),
    ("2008 ST291", 528381, 2.1338903510045792e-14),
    ("2010 RE64", 523639, 1.9128866968694360e-14),
    ("2002 UX25", 55637, 1.8603512445448687e-14),
    ("2010 RF43", None, 1.7561425934907343e-14),
    ("Quaoar", 50000, 1.5294877459751145e-13),
    ("Sedna", 90377, 1.4934867884244863e-13),
]

# Smooth KBO ring: 36 equal masses at 44 au, from DE441 header.441
# (0.552276997169882142e-12 au^3/day^2 per point), circular ecliptic orbit.
RING_GM_AU = 0.552276997169882142e-12
RING_COUNT = 36
RING_RADIUS_M = 44.0 * AU
RING_SUN_MU = 1.32712440041279419e20  # DE440/DE441 solar GM, m^3/s^2


def safe_cache_name(tag):
    return re.sub(r"[^A-Za-z0-9_.-]+", "_", tag) + ".txt"


def http_get(url, cache_path, retries=5):
    if os.path.exists(cache_path):
        with open(cache_path, encoding="utf-8") as fh:
            text = fh.read()
        if "$$SOE" in text and "$$EOE" in text:
            return text
    last = None
    for attempt in range(retries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "AlmostRealSpace-GravityStand/1.0"})
            with urllib.request.urlopen(req, timeout=120) as resp:
                text = resp.read().decode("utf-8", errors="replace")
            if "$$SOE" not in text or "$$EOE" not in text:
                raise RuntimeError(text[:300])
            os.makedirs(os.path.dirname(cache_path), exist_ok=True)
            with open(cache_path, "w", encoding="utf-8") as fh:
                fh.write(text)
            return text
        except Exception as exc:  # noqa: BLE001
            last = exc
            time.sleep(1.5 * (attempt + 1))
    raise RuntimeError("Horizons request failed: " + str(last))


def parse_single_state(text):
    inside = False
    for line in text.splitlines():
        s = line.strip()
        if s == "$$SOE":
            inside = True
            continue
        if s == "$$EOE":
            break
        if not inside or not s:
            continue
        parts = [p.strip() for p in s.split(",")]
        if len(parts) < 8:
            continue
        jd = float(parts[0])
        p = [float(parts[2]) * 1000.0, float(parts[3]) * 1000.0, float(parts[4]) * 1000.0]
        v = [float(parts[5]) * 1000.0, float(parts[6]) * 1000.0, float(parts[7]) * 1000.0]
        return jd, p, v
    raise RuntimeError("no state row in Horizons response")


def fetch_state(commands, epoch_tdb_jd):
    last = None
    for cmd in commands:
        cache_path = os.path.join(CACHE, safe_cache_name(cmd) + "__1976.txt")
        params = {
            "format": "text",
            "COMMAND": "'" + cmd + "'",
            "EPHEM_TYPE": "'VECTORS'",
            "CENTER": "'500@0'",
            "TLIST": "'%.10f'" % epoch_tdb_jd,
            "VEC_TABLE": "'2'",
            "REF_PLANE": "'ECLIPTIC'",
            "REF_SYSTEM": "'J2000'",
            "OUT_UNITS": "'KM-S'",
            "CSV_FORMAT": "'YES'",
            "OBJ_DATA": "'NO'",
            "MAKE_EPHEM": "'YES'",
        }
        url = "https://ssd.jpl.nasa.gov/api/horizons.api?" + urllib.parse.urlencode(params)
        try:
            text = http_get(url, cache_path)
            jd, p, v = parse_single_state(text)
            if abs(jd - epoch_tdb_jd) > 1e-6:
                raise RuntimeError("epoch mismatch: %f vs %f" % (jd, epoch_tdb_jd))
            return p, v
        except Exception as exc:  # noqa: BLE001
            last = exc
            continue
    raise RuntimeError("; ".join("%s: %s" % (c, last) for c in commands))


def designated_commands(label, number):
    if number is not None:
        return [str(number) + ";"]
    return [label, "DES=" + label + ";"]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--workers", type=int, default=6)
    args = ap.parse_args()

    data = json.load(open(DATASET, encoding="utf-8"))
    epoch_tdb_jd = float(data["epochTdbJd"])
    sun = next(b for b in data["bodies"] if b["name"] == "Sun")
    sun_p = sun["stateEpoch"]["p"]
    sun_v = sun["stateEpoch"]["v"]

    main_ids = {}
    main_names = set()
    for b in data["bodies"]:
        main_ids[b["horizonsId"]] = b["name"]
        main_names.add(b["name"])
        main_names.add(re.sub(r"[^A-Za-z0-9]+", "", b["name"]).lower())

    perturbers = []

    with open(DE441_CSV, encoding="utf-8") as fh:
        rows = list(csv.DictReader(fh))

    skipped_ast = []
    for row in rows:
        num = int(row["number"])
        gm = float(row["gm_au3d2"]) * AU3_DAY2
        cmd = str(num) + ";"
        if cmd in main_ids:
            skipped_ast.append((num, main_ids[cmd]))
            continue
        perturbers.append({
            "name": "Ast%d" % num,
            "commands": [cmd],
            "gm": gm,
            "kind": "asteroid",
        })

    skipped_kbo = []
    for label, number, gm_au in KBOS:
        cmds = designated_commands(label, number)
        key = None
        if number is not None:
            key = str(number) + ";"
        name_key = re.sub(r"[^A-Za-z0-9]+", "", label).lower()
        if (key is not None and key in main_ids) or label in main_names or name_key in main_names:
            skipped_kbo.append((label, main_ids.get(key, "by name")))
            continue
        perturbers.append({
            "name": "Kbo" + (str(number) if number is not None else name_key),
            "commands": cmds,
            "gm": gm_au * AU3_DAY2,
            "kind": "kbo",
        })

    # Smooth KBO ring: barycentric = heliocentric circular + Sun barycentric state.
    gm_ring = RING_GM_AU * AU3_DAY2
    v_circ = math.sqrt(RING_SUN_MU / RING_RADIUS_M)
    for k in range(RING_COUNT):
        theta = 2.0 * math.pi * k / RING_COUNT
        c = math.cos(theta)
        s = math.sin(theta)
        perturbers.append({
            "name": "Kbr%d" % k,
            "p": [sun_p[0] + RING_RADIUS_M * c, sun_p[1] + RING_RADIUS_M * s, sun_p[2]],
            "v": [sun_v[0] - v_circ * s, sun_v[1] + v_circ * c, sun_v[2]],
            "gm": gm_ring,
            "kind": "kbo_ring",
        })

    total_gm = sum(x["gm"] for x in perturbers)
    counts = {}
    for x in perturbers:
        counts[x["kind"]] = counts.get(x["kind"], 0) + 1
    print("nominal 409 = 343 asteroids + 30 KBOs + 36 ring")
    print("excluded duplicates already in 100-body main set: asteroids=%d %s; KBOs=%d %s" % (
        len(skipped_ast), [x[1] for x in skipped_ast], len(skipped_kbo), [x[0] for x in skipped_kbo]))
    print("perturbers=%d %s, total GM = %.6f m^3/s^2" % (len(perturbers), counts, total_gm))
    if args.check:
        return

    to_fetch = [x for x in perturbers if "p" not in x]
    print("fetching %d Horizons states at TDB JD %.10f (cache %s)..." % (len(to_fetch), epoch_tdb_jd, CACHE))
    failures = []

    def work(item):
        p, v = fetch_state(item["commands"], epoch_tdb_jd)
        return item, p, v

    done = 0
    with ThreadPoolExecutor(max_workers=max(1, args.workers)) as pool:
        futures = {pool.submit(work, item): item for item in to_fetch}
        for fut in as_completed(futures):
            item = futures[fut]
            done += 1
            try:
                _, p, v = fut.result()
                item["p"] = p
                item["v"] = v
            except Exception as exc:  # noqa: BLE001
                failures.append((item["name"], item["commands"], str(exc)[:200]))
                print("FAIL", item["name"], exc, flush=True)
            if done % 25 == 0 or done == len(to_fetch):
                print("  %d/%d" % (done, len(to_fetch)), flush=True)

    if failures:
        print("FAILURES:", len(failures))
        for f in failures:
            print(" ", f)
        sys.exit(1)

    # Stable output order: asteroids, KBOs, ring.
    order = {"asteroid": 0, "kbo": 1, "kbo_ring": 2}
    perturbers.sort(key=lambda x: (order[x["kind"]], x["name"]))

    with open(OUT_BIN, "wb") as fh:
        fh.write(b"GSPERT01")
        fh.write(struct.pack("<iidd", 1, len(perturbers), epoch_tdb_jd, total_gm))
        for item in perturbers:
            raw = item["name"].encode("ascii", errors="replace")[:24]
            fh.write(raw + b"\0" * (24 - len(raw)))
            fh.write(struct.pack("<d3d3d", item["gm"],
                                 item["p"][0], item["p"][1], item["p"][2],
                                 item["v"][0], item["v"][1], item["v"][2]))

    n16_numbers = {1, 2, 3, 4, 7, 10, 15, 16, 31, 52, 65, 87, 88, 107, 511, 704}
    hidden_n16 = sorted(
        x["name"] for x in perturbers
        if x["kind"] == "asteroid" and int(x["name"][3:]) in n16_numbers
    )
    meta = {
        "format": "GSPERT01: magic(8) int32 version,count; double epochTdbJd,totalGmM3S2; per body char name[24], double gmM3S2, p[3], v[3] (barycentric ecliptic J2000, m, m/s)",
        "epochUtc": data["epochUtc"],
        "epochTdbJd": epoch_tdb_jd,
        "source": "NASA/JPL Horizons DE441 / small-body solutions; DE441 small-body GMs from JPL IOM 392R-21-005 Table 1; KBO ring from DE441 header.441",
        "generatedUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "nominalCount": 409,
        "count": len(perturbers),
        "countsByKind": counts,
        "totalGmM3S2": total_gm,
        "sb441N16": {
            "asteroidNumbers": sorted(n16_numbers),
            "hiddenAsteroids": hidden_n16,
            "note": "JPL IOM 392R-21-005 SB441-N16 (16 most massive main-belt asteroids; Horizons small-body solutions use planets DE441 + these 16). Six are already main bodies; the 10 hidden ones couple to small-body main solutions, the remaining hidden layer couples to planetary main bodies only.",
        },
        "excludedMainBodyDuplicates": {
            "asteroids": [{"number": n, "name": nm} for n, nm in skipped_ast],
            "kbos": [{"label": lab, "name": nm} for lab, nm in skipped_kbo],
        },
        "notes": [
            "Full hidden layer couples to DE441 planetary main bodies (Sun, planets, moons, Pluto/Charon); its SB441-N16 subset also couples to asteroid/TNO small-body solutions. Hidden perturbers do not interact with each other.",
            "The split follows the JPL reference architecture: DE440/DE441 planet ephemerides integrate the 343 asteroids + 30 KBOs + KBO ring, while Horizons small-body solutions use DE441 planets + SB441-N16 (16 asteroids).",
            "Bodies already present in solar100_1976.json are excluded to avoid double-counting mass and self-attraction.",
            "The 36 KBO-ring points are placed on a 44 au circular ecliptic ring in the barycentric frame at the dataset epoch.",
        ],
    }
    with open(OUT_META, "w", encoding="utf-8") as fh:
        json.dump(meta, fh, indent=1, ensure_ascii=False)

    print("wrote", OUT_BIN, "bytes", os.path.getsize(OUT_BIN), "count", len(perturbers), "totalGM", total_gm)
    print("wrote", OUT_META)


if __name__ == "__main__":
    main()
