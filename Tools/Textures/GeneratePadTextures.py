"""Weathered concrete launch-pad albedo + normal, seamless 1024 px.

The old pad albedo was a flat near-black fill (mean ~30 sRGB), so the largest
surface in the opening shot read as a black hole: every bit of fill light was
absorbed and the rocket's shadow was indistinguishable from the pad. A real
launch pad is weathered concrete (albedo ~0.25-0.35) with aggregate, repairs,
oil stains and hairline cracks. This writes that texture over
Assets/_Project/Textures/Decor/asphalt_pad_albedo.png and its normal map,
keeping the GUIDs the RoadAsphalt material references.

Run from the project root:
    python Tools/Textures/GeneratePadTextures.py
"""

from __future__ import annotations

import os
import shutil

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy.ndimage import gaussian_filter

SIZE = 2048
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
TEX_DIR = os.path.join(ROOT, "Assets", "_Project", "Textures", "Decor")
BACKUP_DIR = os.path.join(ROOT, "baseline", "textures", "pad_orig")


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def periodic_noise(rng, cells, size=SIZE):
    g = rng.random((cells, cells)).astype(np.float32)
    t = np.arange(size, dtype=np.float32) * (cells / size)
    i0 = np.floor(t).astype(np.int32) % cells
    i1 = (i0 + 1) % cells
    f = t - np.floor(t)
    f = f * f * (3.0 - 2.0 * f)
    a = g[i0][:, i0]
    b = g[i0][:, i1]
    c = g[i1][:, i0]
    d = g[i1][:, i1]
    fx = f[None, :]
    fy = f[:, None]
    return (a * (1 - fx) * (1 - fy) + b * fx * (1 - fy)
            + c * (1 - fx) * fy + d * fx * fy)


def fbm(rng, cells_list, weights=None):
    if weights is None:
        weights = [0.5 ** i for i in range(len(cells_list))]
    total = sum(weights)
    out = np.zeros((SIZE, SIZE), np.float32)
    for cells, w in zip(cells_list, weights):
        out += periodic_noise(rng, cells) * (w / total)
    return out


def cracks(seed, count=26):
    rng = np.random.default_rng(seed)
    img = Image.new("L", (SIZE, SIZE), 0)
    draw = ImageDraw.Draw(img)
    for _ in range(count):
        x = rng.uniform(0, SIZE)
        y = rng.uniform(0, SIZE)
        ang = rng.uniform(0, 2 * np.pi)
        pts = [(x, y)]
        for _ in range(int(rng.integers(4, 12))):
            ang += rng.uniform(-0.7, 0.7)
            ln = rng.uniform(8, 42)
            x += np.cos(ang) * ln
            y += np.sin(ang) * ln
            pts.append((x, y))
        for ox in (-SIZE, 0, SIZE):
            for oy in (-SIZE, 0, SIZE):
                draw.line([(px + ox, py + oy) for px, py in pts],
                          fill=int(rng.uniform(160, 255)),
                          width=int(rng.integers(1, 3)))
    arr = np.asarray(img, dtype=np.float32) / 255.0
    return gaussian_filter(arr, 0.55, mode="wrap")


def mix(a, b, t):
    return a * (1.0 - t[..., None]) + b * t[..., None]


def srgb(rgb):
    return np.array(rgb, dtype=np.float32) / 255.0


def main():
    os.makedirs(BACKUP_DIR, exist_ok=True)
    for name in ("asphalt_pad_albedo.png", "asphalt_pad_normal.png"):
        src = os.path.join(TEX_DIR, name)
        dst = os.path.join(BACKUP_DIR, name)
        if os.path.exists(src) and not os.path.exists(dst):
            shutil.copy2(src, dst)
    ramp_src = os.path.join(ROOT, "Assets", "_Project", "Models", "LaunchPad",
                            "launchpad_lowpoly.fbm", "launchpad_ramp.png")
    ramp_dst = os.path.join(BACKUP_DIR, "launchpad_ramp.png")
    if os.path.exists(ramp_src) and not os.path.exists(ramp_dst):
        shutil.copy2(ramp_src, ramp_dst)

    rng = np.random.default_rng(7707)

    # --- base concrete -----------------------------------------------------
    base = srgb((104, 100, 94))
    light = srgb((132, 126, 116))
    dark = srgb((72, 70, 67))
    stain = srgb((82, 77, 71))
    rust = srgb((110, 88, 68))

    macro = fbm(rng, [4, 8, 16, 32, 64], [0.4, 0.25, 0.2, 0.1, 0.05])
    meso = fbm(rng, [32, 64, 128, 256], [0.45, 0.3, 0.15, 0.1])
    fine = fbm(rng, [256, 512, 1024], [0.5, 0.3, 0.2])

    col = np.ones((SIZE, SIZE, 3), np.float32) * base
    col = mix(col, light, smoothstep(0.55, 0.85, macro) * 0.55)
    col = mix(col, dark, smoothstep(0.45, 0.15, macro) * 0.45)

    # Repair patches: rectangular-ish islands with a slightly different tone,
    # the way a pad is patched over the years.
    patches = smoothstep(0.62, 0.66, periodic_noise(rng, 8))
    patches = gaussian_filter(patches, 6, mode="wrap")
    col = mix(col, light * 0.98, patches * 0.35)

    # Oil / soot stains: a separate mask, soft and warm-dark.
    stain_mask = smoothstep(0.60, 0.78, fbm(rng, [8, 16, 32], [0.55, 0.3, 0.15]))
    stain_mask = gaussian_filter(stain_mask, 2.0, mode="wrap")
    col = mix(col, stain, stain_mask * 0.35)

    # Rusty streaks near old fittings.
    rust_mask = smoothstep(0.72, 0.9, fbm(rng, [16, 32, 64], [0.5, 0.3, 0.2]))
    col = mix(col, rust, rust_mask * 0.18)

    # Aggregate: coarse speckle, bright quartz and dark basalt grains.
    aggregate = periodic_noise(rng, 512)
    col *= (0.86 + 0.28 * fine[..., None])
    quartz = smoothstep(0.78, 0.92, aggregate)
    basalt = smoothstep(0.22, 0.08, aggregate)
    col = mix(col, light * 1.05, quartz * 0.45)
    col = mix(col, dark * 0.75, basalt * 0.45)

    # Hairline cracks.
    cr = cracks(8811, 30)
    col = mix(col, dark * 0.65, cr * 0.45)

    # Small pitting / chipping.
    pits = smoothstep(0.86, 0.97, periodic_noise(rng, 256) * fine)
    col = mix(col, dark * 0.8, pits * 0.30)

    # Keep a sane mean: the shader's lighting was calibrated against a dark
    # pad, but the point of the pass is to lift it; 0.36 linear-ish is the
    # concrete the pad should read as.
    target = srgb((104, 100, 94)).mean()
    col *= target / max(1e-4, col.mean())

    occ = 0.82 + 0.12 * meso + 0.06 * fine - 0.12 * cr
    occ = np.clip(occ, 0.55, 1.0)

    # Height for the normal: aggregate + cracks + patch edges.
    height = (0.35 * meso + 0.25 * fine + 0.20 * quartz - 0.25 * cr)
    height = gaussian_filter(height, 0.65, mode="wrap")

    img = Image.fromarray(np.clip(col * 255 + 0.5, 0, 255).astype(np.uint8), "RGB")
    img.save(os.path.join(TEX_DIR, "asphalt_pad_albedo.png"), optimize=True)

    gy, gx = np.gradient(height)
    nx, ny, nz = -gx * 1.9, -gy * 1.9, np.ones_like(gx)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    n = np.stack([nx / ln * 0.5 + 0.5, ny / ln * 0.5 + 0.5, nz / ln * 0.5 + 0.5],
                 axis=-1)
    Image.fromarray(np.clip(n * 255 + 0.5, 0, 255).astype(np.uint8), "RGB") \
        .save(os.path.join(TEX_DIR, "asphalt_pad_normal.png"), optimize=True)

    print("pad albedo mean", (col.reshape(-1, 3).mean(0) * 255).round(1))

    # The raised pad platform (`launchpad_lowpoly`) carries its yellow markings
    # baked into a dark 1024 texture. Keep the markings exactly where the model
    # expects them, but put weathered concrete underneath instead of the flat
    # near-black fill. The original lives in the model's .fbm folder.
    tarmac = os.path.join(ROOT, "Assets", "_Project", "Models", "LaunchPad",
                          "launchpad_lowpoly.fbm", "launchpad_tarmac.png")
    if os.path.exists(tarmac):
        old = np.asarray(Image.open(tarmac).convert("RGB").resize((SIZE, SIZE), Image.NEAREST),
                         dtype=np.float32) / 255.0
        # Yellow paint: red+green high, blue low. Extract before the rewrite,
        # so a second run cannot erode the lines.
        yellow = ((old[..., 0] > 0.45) & (old[..., 1] > 0.35)
                  & (old[..., 2] < 0.45)
                  & (old[..., 0] > old[..., 2] * 1.6)).astype(np.float32)
        paint = np.stack([np.ones_like(yellow) * 0.82,
                          np.ones_like(yellow) * 0.66,
                          np.ones_like(yellow) * 0.16], axis=-1)
        worn = 0.75 + 0.25 * fine[..., None]
        out = col * 0.92
        out = out * (1.0 - yellow[..., None]) + paint * worn * yellow[..., None]
        Image.fromarray(np.clip(out * 255 + 0.5, 0, 255).astype(np.uint8),
                        "RGB").save(tarmac, optimize=True)
        print("tarmac mean", (out.reshape(-1, 3).mean(0) * 255).round(1),
              "paint px", int(yellow.sum()))

    # The access ramp is a separate FBX texture: dark asphalt with yellow edge
    # lines. It met the bright apron as a hard black wedge. Put the same
    # concrete under the ramp's own edge lines instead.
    ramp = os.path.join(ROOT, "Assets", "_Project", "Models", "LaunchPad",
                        "launchpad_lowpoly.fbm", "launchpad_ramp.png")
    if os.path.exists(ramp):
        # Concrete only. The ramp used to carry its own yellow edge lines and
        # they never matched the pad's markings at the joint; the ramp's red
        # trim is geometry, so it stays.
        out = col * 0.95
        Image.fromarray(np.clip(out * 255 + 0.5, 0, 255).astype(np.uint8),
                        "RGB").save(ramp, optimize=True)
        print("ramp mean", (out.reshape(-1, 3).mean(0) * 255).round(1))


if __name__ == "__main__":
    main()
