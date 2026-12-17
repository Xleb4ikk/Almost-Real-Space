import json, math, time
import rebound

data = json.load(open(r"Assets/StreamingAssets/GravityStand/solar100_1976.json", encoding="utf-8"))
bodies = data["bodies"]
epoch = data["epochTdbJd"]
j = 1
t_end = (bodies[0]["checks"][j]["tdbJd"] - epoch) * 86400.0
sun = bodies[0]
sunchk = bodies[0]["checks"][j]
names = [b["name"] for b in bodies]
idx = {n: i for i, n in enumerate(names)}
test_names = ["Mercury", "Venus", "Earth", "Moon", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune", "Pluto"]

def run(label, filter_fn=None, scale_gm=None):
    sim = rebound.Simulation()
    sim.units = ("m", "s", "kg")
    kept = []
    for i, b in enumerate(bodies):
        if filter_fn and not filter_fn(b):
            continue
        st = b["stateEpoch"]
        gm = b["gmM3S2"]
        if scale_gm:
            gm = scale_gm(b, gm)
        sim.add(m=gm / sim.G, x=st["p"][0], y=st["p"][1], z=st["p"][2],
                vx=st["v"][0], vy=st["v"][1], vz=st["v"][2])
        kept.append(b["name"])
    sim.move_to_com()
    sim.integrator = "ias15"
    t0 = time.time()
    sim.integrate(t_end, exact_finish_time=1)
    kidx = {n: i for i, n in enumerate(kept)}
    sunp = sim.particles[kidx["Sun"]]
    out = []
    for nm in test_names:
        b = bodies[idx[nm]]
        chk = b["checks"][j]
        p = sim.particles[kidx[nm]]
        rx = p.x - sunp.x; ry = p.y - sunp.y; rz = p.z - sunp.z
        hx = chk["p"][0] - sunchk["p"][0]; hy = chk["p"][1] - sunchk["p"][1]; hz = chk["p"][2] - sunchk["p"][2]
        err = math.sqrt((rx - hx) ** 2 + (ry - hy) ** 2 + (rz - hz) ** 2) / 1000.0
        out.append("%s=%.2f" % (nm, err))
    print("%-22s N=%3d %.1fs  %s" % (label, len(kept), time.time() - t0, " ".join(out)), flush=True)

run("all100")
run("planets+moons", lambda b: b["kind"] in ("star", "planet", "moon") or b["name"] in ("Pluto", "Charon"))
run("no TNO mass", lambda b: True, lambda b, gm: 1e-6 if b["kind"] in ("tno", "asteroid") else gm)
run("planets only", lambda b: b["kind"] in ("star", "planet") or b["name"] == "Pluto")
