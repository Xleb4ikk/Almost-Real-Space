"""Independent REBOUND IAS15 check of the 100-body dataset against JPL Horizons."""
import json, math, sys, time
import rebound
from astropy.time import Time

path = r"Assets/StreamingAssets/GravityStand/solar100_1970.json"
data = json.load(open(path, encoding="utf-8"))
sim = rebound.Simulation()
sim.G = 6.67430e-11
sim.units = ("m", "s", "kg")
for b in data["bodies"]:
    st = b["stateEpoch"]
    sim.add(m=b["gmM3S2"] / sim.G, x=st["p"][0], y=st["p"][1], z=st["p"][2],
            vx=st["v"][0], vy=st["v"][1], vz=st["v"][2])
sim.move_to_com()
sim.integrator = "ias15"
# default epsilon
print("N", sim.N, "G", sim.G)

epoch = data["epochTdbJd"]
checks = data["checkEpochs"]
targets = [1, 2, 3, 4, 5, 6, 7]  # launch
t_end = (data["bodies"][0]["checks"][1]["tdbJd"] - epoch) * 86400.0
t0 = time.time()
sim.integrate(t_end, exact_finish_time=1)
print("integrated", t_end / 86400.0, "days in %.2f s" % (time.time() - t0))
sun = sim.particles[0]
names = [b["name"] for b in data["bodies"]]
idx = {n: i for i, n in enumerate(names)}
for j in [1]:
    sunchk = data["bodies"][0]["checks"][j]
    print("check", checks[j]["label"])
    for nm in ["Mercury", "Venus", "Earth", "Moon", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune", "Pluto"]:
        b = data["bodies"][idx[nm]]
        chk = b["checks"][j]
        p = sim.particles[idx[nm]]
        rx = p.x - sun.x; ry = p.y - sun.y; rz = p.z - sun.z
        hx = chk["p"][0] - sunchk["p"][0]; hy = chk["p"][1] - sunchk["p"][1]; hz = chk["p"][2] - sunchk["p"][2]
        err = math.sqrt((rx - hx) ** 2 + (ry - hy) ** 2 + (rz - hz) ** 2) / 1000.0
        print("  %-10s err vs Horizons = %10.3f km" % (nm, err))
