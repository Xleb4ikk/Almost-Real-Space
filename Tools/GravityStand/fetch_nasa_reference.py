"""Fetch a NASA/JPL Horizons DE441 reference grid for the Gravity Stand comparison.

Writes Assets/StreamingAssets/GravityStand/nasa_reference.bin:
  magic "GSNASA01" | int32 version=1 | int32 nBodies | int32 nEpochs
  | double[nEpochs] tdbJd
  | for each epoch: for each body: double p[3], v[3]  (heliocentric, m, m/s, ecliptic J2000)

Epochs: 1970-01-01 00:00:00 UTC + n calendar years, n = 0..80 (1970..2050).
Planet centres are reconstructed from DE441 system barycentres minus the
mass-weighted relative moon offsets, exactly like solar100_1970.json.
"""

import datetime
import json
import math
import os
import struct
import sys

from astropy.time import Time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fetch_solar100 as fs  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
OUT_BIN = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "nasa_reference.bin"))
DATASET = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "StreamingAssets", "GravityStand", "solar100_1970.json"))
YEARS = 80  # 1970..2050 inclusive -> 81 epochs

# Same system barycentres as fetch_solar100: planet -> (DE441 barycentre command, moons in our 100-body set)
SYSTEMS = {
    "Earth": ("3", ["Moon"]),
    "Mars": ("4", []),
    "Jupiter": ("5", ["Io", "Europa", "Ganymede", "Callisto"]),
    "Saturn": ("6", ["Mimas", "Enceladus", "Tethys", "Dione", "Rhea", "Titan", "Iapetus"]),
    "Uranus": ("7", ["Miranda", "Ariel", "Umbriel", "Titania", "Oberon"]),
    "Neptune": ("8", ["Triton", "Proteus", "Nereid"]),
    "Pluto": ("9", ["Charon"]),
}

CHUNK = 27


def epoch_list():
    out = []
    for n in range(YEARS + 1):
        dt = datetime.datetime(1970 + n, 1, 1, 0, 0, 0, tzinfo=datetime.timezone.utc)
        jd = float(Time(dt, scale="utc").tdb.jd)
        out.append((dt.strftime("%Y-%m-%dT%H:%M:%SZ"), jd))
    return out


def fetch_chunked(command, jds, tag):
    rows = []
    for start in range(0, len(jds), CHUNK):
        part = jds[start:start + CHUNK]
        part_rows = fs.fetch_vectors(command, part, "nasa1970_" + tag + "_%02d" % (start // CHUNK))
        if len(part_rows) != len(part):
            raise RuntimeError("chunk size mismatch for %s: %d != %d" % (command, len(part_rows), len(part)))
        rows.extend(part_rows)
    return rows


def main():
    data = json.load(open(DATASET, encoding="utf-8"))
    bodies = data["bodies"]
    ids = {b["name"]: i for i, b in enumerate(bodies)}
    epochs = epoch_list()
    jds = [e[1] for e in epochs]
    print("epochs", len(epochs), epochs[0][0], "->", epochs[-1][0])

    from concurrent.futures import ThreadPoolExecutor, as_completed

    # 1) All bodies at the grid times (barycentric, m, m/s)
    body_rows = {}
    sys_rows = {}
    tasks = {}
    with ThreadPoolExecutor(max_workers=6) as pool:
        for b in bodies:
            cmd = b["horizonsId"]
            tasks[pool.submit(fetch_chunked, cmd, jds, "b_" + b["name"].replace(" ", "_").replace("'", "").replace("!", "").replace("|", ""))] = ("body", b["name"])
        for sysname, (cmd, _moons) in SYSTEMS.items():
            tasks[pool.submit(fetch_chunked, cmd, jds, "sys_" + sysname)] = ("sys", sysname)
        done = 0
        total = len(tasks)
        for fut in as_completed(tasks):
            kind, name = tasks[fut]
            try:
                rows = fut.result()
            except Exception as exc:  # noqa: BLE001
                print("FAILED", kind, name, str(exc)[:200])
                raise
            if kind == "body":
                body_rows[name] = rows
            else:
                sys_rows[name] = rows
            done += 1
            if done % 10 == 0 or done == total:
                print("fetched %d/%d" % (done, total), flush=True)

    # 2) Reconstruct body-centre states consistent with DE441 system barycentres,
    #    then convert to heliocentric (Sun = barycentric side, same subtraction in the inertial frame).
    n_epochs = len(epochs)
    n_bodies = len(bodies)
    # raw[e][i] = (p, v) barycentric
    raw_p = [[None] * n_bodies for _ in range(n_epochs)]
    raw_v = [[None] * n_bodies for _ in range(n_epochs)]
    for i, b in enumerate(bodies):
        rows = body_rows[b["name"]]
        if len(rows) != n_epochs:
            raise RuntimeError("rows mismatch %s" % b["name"])
        for e in range(n_epochs):
            raw_p[e][i] = rows[e][1]
            raw_v[e][i] = rows[e][2]

    # Reconstruct per system
    for sysname, (_cmd, moon_names) in SYSTEMS.items():
        pidx = ids[sysname]
        moons = [ids[m] for m in moon_names if m in ids]
        moon_gm_sum = sum(bodies[m]["gmKm3S2"] for m in moons)
        sys_gm = bodies[pidx]["systemGmKm3S2"] if "systemGmKm3S2" in bodies[pidx] else bodies[pidx]["gmKm3S2"] + moon_gm_sum
        bary_rows = sys_rows[sysname]
        for e in range(n_epochs):
            rp = raw_p[e][pidx]
            rv = raw_v[e][pidx]
            bp = bary_rows[e][1]
            bv = bary_rows[e][2]
            rels = []
            num_p = [0.0, 0.0, 0.0]
            num_v = [0.0, 0.0, 0.0]
            for mi in moons:
                mp = raw_p[e][mi]
                mv = raw_v[e][mi]
                r = [mp[k] - rp[k] for k in range(3)]
                dv = [mv[k] - rv[k] for k in range(3)]
                rels.append((r, dv))
                w = bodies[mi]["gmKm3S2"] / sys_gm
                for k in range(3):
                    num_p[k] += w * r[k]
                    num_v[k] += w * dv[k]
            pp = [bp[k] - num_p[k] for k in range(3)]
            pv = [bv[k] - num_v[k] for k in range(3)]
            raw_p[e][pidx] = pp
            raw_v[e][pidx] = pv
            for mi, (r, dv) in zip(moons, rels):
                raw_p[e][mi] = [pp[k] + r[k] for k in range(3)]
                raw_v[e][mi] = [pv[k] + dv[k] for k in range(3)]

    # Heliocentric relative to Sun
    sun_idx = ids["Sun"]
    states = []
    for e in range(n_epochs):
        sp = raw_p[e][sun_idx]
        sv = raw_v[e][sun_idx]
        for i in range(n_bodies):
            p = raw_p[e][i]
            v = raw_v[e][i]
            states.append([p[k] - sp[k] for k in range(3)] + [v[k] - sv[k] for k in range(3)])

    # Write binary
    with open(OUT_BIN, "wb") as fh:
        fh.write(b"GSNASA01")
        fh.write(struct.pack("<iii", 1, n_bodies, n_epochs))
        fh.write(struct.pack("<%dd" % n_epochs, *jds))
        for row in states:
            fh.write(struct.pack("<6d", *row))
    print("wrote", OUT_BIN, "bytes", os.path.getsize(OUT_BIN), "bodies", n_bodies, "epochs", n_epochs)

    # Also write a small human-readable meta file
    meta = {
        "format": "GSNASA01: magic(8) int32 version,bodyCount,epochCount; double epochTdbJd[nEpochs]; double state[nEpochs][nBodies][6] heliocentric m,m/s ecliptic J2000",
        "source": "NASA/JPL Horizons API (DE441 planets/moons + small-body solutions), reconstructed planet centres",
        "generatedUtc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "bodyCount": n_bodies,
        "epochCount": n_epochs,
        "startUtc": epochs[0][0],
        "endUtc": epochs[-1][0],
        "step": "1 calendar year (1 Jan)",
        "epochs": [{"utc": e[0], "tdbJd": e[1]} for e in epochs],
    }
    with open(os.path.join(os.path.dirname(OUT_BIN), "nasa_reference_meta.json"), "w", encoding="utf-8") as fh:
        json.dump(meta, fh, ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
