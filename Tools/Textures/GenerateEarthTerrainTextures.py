"""Seamless Earth-like terrain albedo set for the PlanetSurface shader.

The previous photo set was a flat fill (low/mid differed by ~1 sRGB unit), so
close ground read as painted cloth: no blades, no soil, no stones, no cavity.
This generator keeps the same 1024 px, ~25 m tile and the same mean tone, but
builds it from three scales that survive mipmapping:

  * macro patches  (8-64 cells)   dry meadow / lush meadow / soil
  * meso clumps    (64-256)       grass tufts, rock plates
  * micro grain    (256-1024)     blades, grit, cavity

Run from the project root:
    python Tools/Textures/GenerateEarthTerrainTextures.py

Writes over Assets/_Project/Textures/Terrain/terrain_*_clean.jpg in place, so
the TerrainProfileAsset references (GUID) do not change. A backup is written to
baseline/textures/terrain_orig/ the first time it runs.
"""

from __future__ import annotations

import os
import shutil

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy.ndimage import gaussian_filter

SIZE = 1024
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
TEX_DIR = os.path.join(ROOT, "Assets", "_Project", "Textures", "Terrain")
BACKUP_DIR = os.path.join(ROOT, "baseline", "textures", "terrain_orig")


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def periodic_value_noise(rng, cells: int, size: int = SIZE) -> np.ndarray:
    """Bilinear value noise on a wrapped lattice, smoothstep interpolated."""
    g = rng.random((cells, cells)).astype(np.float32)
    t = np.arange(size, dtype=np.float32) * (cells / size)
    i0 = np.floor(t).astype(np.int32) % cells
    i1 = (i0 + 1) % cells
    f = t - np.floor(t)
    f = f * f * (3.0 - 2.0 * f)
    # rows then columns, keeping the lattice periodic
    a = g[i0][:, i0]
    b = g[i0][:, i1]
    c = g[i1][:, i0]
    d = g[i1][:, i1]
    fx = f[None, :]
    fy = f[:, None]
    return (a * (1 - fx) * (1 - fy) + b * fx * (1 - fy)
            + c * (1 - fx) * fy + d * fx * fy)


def fbm(rng, cells_list, weights=None, size: int = SIZE) -> np.ndarray:
    if weights is None:
        weights = [0.5 ** i for i in range(len(cells_list))]
    total = float(sum(weights))
    out = np.zeros((size, size), dtype=np.float32)
    for cells, w in zip(cells_list, weights):
        out += periodic_value_noise(rng, cells, size) * (w / total)
    return out


def strokes_mask(seed: int, count: int, length=(4, 14), width=(1, 2),
                 blur=0.7) -> np.ndarray:
    """Random short line strokes, wrapped across the tile edges."""
    rng = np.random.default_rng(seed)
    img = Image.new("L", (SIZE, SIZE), 0)
    draw = ImageDraw.Draw(img)
    for _ in range(count):
        x = rng.uniform(0, SIZE)
        y = rng.uniform(0, SIZE)
        ang = rng.uniform(-0.9, 0.9) + (np.pi / 2 if rng.random() < 0.5 else 0.0)
        ln = rng.uniform(*length)
        dx = np.cos(ang) * ln
        dy = np.sin(ang) * ln
        w = int(rng.integers(width[0], width[1] + 1))
        for ox in (-SIZE, 0, SIZE):
            for oy in (-SIZE, 0, SIZE):
                draw.line([(x + ox, y + oy), (x + dx + ox, y + dy + oy)],
                          fill=int(rng.uniform(120, 255)), width=w)
    arr = np.asarray(img, dtype=np.float32) / 255.0
    if blur > 0:
        arr = gaussian_filter(arr, blur, mode="wrap")
    return arr


def stones_mask(seed: int, density: float = 0.0035) -> np.ndarray:
    rng = np.random.default_rng(seed)
    img = Image.new("L", (SIZE, SIZE), 0)
    draw = ImageDraw.Draw(img)
    n = int(SIZE * SIZE * density)
    for _ in range(n):
        x = rng.uniform(0, SIZE)
        y = rng.uniform(0, SIZE)
        r = rng.uniform(0.7, 2.4)
        v = int(rng.uniform(120, 235))
        for ox in (-SIZE, 0, SIZE):
            for oy in (-SIZE, 0, SIZE):
                draw.ellipse([x + ox - r, y + oy - r, x + ox + r, y + oy + r],
                             fill=v)
    return gaussian_filter(np.asarray(img, dtype=np.float32) / 255.0, 0.55,
                           mode="wrap")


def mix(a, b, t):
    return a * (1.0 - t[..., None]) + b * t[..., None]


def srgb(rgb):
    return np.array(rgb, dtype=np.float32) / 255.0


def save_jpg(arr: np.ndarray, name: str, quality: int = 94):
    path = os.path.join(TEX_DIR, name)
    img = Image.fromarray(np.clip(arr * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGB")
    img.save(path, quality=quality, subsampling=0)
    print("wrote", path)


def save_normal(height: np.ndarray, name: str, strength: float = 2.2):
    gy, gx = np.gradient(height.astype(np.float32))
    nx = -gx * strength
    ny = -gy * strength
    nz = np.ones_like(nx)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    nx, ny, nz = nx / ln, ny / ln, nz / ln
    out = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5], axis=-1)
    path = os.path.join(TEX_DIR, name)
    Image.fromarray(np.clip(out * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGB") \
        .save(path, optimize=True)
    print("wrote", path)


def backup_once():
    os.makedirs(BACKUP_DIR, exist_ok=True)
    for name in os.listdir(TEX_DIR):
        if not name.endswith("_clean.jpg"):
            continue
        src = os.path.join(TEX_DIR, name)
        dst = os.path.join(BACKUP_DIR, name)
        if not os.path.exists(dst):
            shutil.copy2(src, dst)
    print("backup:", BACKUP_DIR)


def build_grass(seed: int, dry: float, soil: float, base_tone, dark_tone,
                light_tone, name: str):
    rng = np.random.default_rng(seed)

    # --- macro patches -----------------------------------------------------
    macro = fbm(rng, [4, 8, 16, 32, 64], [0.45, 0.25, 0.15, 0.1, 0.05])
    macro2 = fbm(rng, [8, 16, 32, 64], [0.5, 0.25, 0.15, 0.1])
    meso = fbm(rng, [64, 128, 256], [0.55, 0.3, 0.15])
    micro = fbm(rng, [256, 512, 1024], [0.6, 0.3, 0.1])

    base = srgb(base_tone)
    dark = srgb(dark_tone)
    light = srgb(light_tone)
    dirt = srgb((99, 78, 52))
    drygr = srgb((126, 122, 62))
    stone = srgb((96, 92, 82))

    # Lush/dark patches and sunlit dry tufts.
    lush_w = smoothstep(0.30, 0.62, macro) * 0.55
    dry_w = smoothstep(0.55, 0.85, macro2) * (0.22 + dry)
    col = np.ones((SIZE, SIZE, 3), np.float32) * base
    col = mix(col, dark, lush_w)
    col = mix(col, light, dry_w * 0.55)
    col = mix(col, drygr, smoothstep(0.62, 0.9, macro) * dry * 0.55)

    # Soil patches: a separate low-frequency mask so bare earth reads as
    # patches, not as a uniform brown wash.
    soil_n = fbm(rng, [8, 16, 32], [0.6, 0.25, 0.15])
    soil_w = smoothstep(0.58, 0.78, soil_n) * soil
    soil_col = dirt * (0.82 + 0.36 * meso[..., None]) * (0.9 + 0.2 * micro[..., None])
    col = mix(col, soil_col, soil_w)

    # Grass blades: a wrapped stroke mask, bright tips and dark gaps.
    blades = strokes_mask(seed + 11, int(2600 + 1400 * (1.0 - dry)))
    blade_dark = strokes_mask(seed + 29, 1800, length=(3, 9), width=(1, 2),
                              blur=0.9)
    col = mix(col, light * 1.08, blades * 0.30 * (0.5 + 0.5 * meso))
    col = mix(col, dark * 0.62, blade_dark * 0.22)

    # Grit: fine multiplicative grain and a few small stones.
    grain = 0.90 + 0.20 * micro[..., None]
    col *= grain
    stones = stones_mask(seed + 41, 0.0005 + 0.0007 * (1.0 - dry))
    col = mix(col, stone * (0.85 + 0.3 * micro[..., None]), stones * 0.40)

    # Keep the authored mean (the shader's mean-albedo assumptions and the
    # distance palette were tuned to the old flat fill).
    target_mean = srgb(base_tone).mean()
    col *= target_mean / max(1e-4, col.mean())

    # Cavity: darker in the gaps between blades and tufts, brighter on tops.
    cavity = 0.55 * (1.0 - blades) + 0.45 * meso
    occ = 0.80 + 0.16 * cavity + 0.03 * micro
    occ = np.clip(occ, 0.55, 1.0)

    # Micro relief for the normal map: blades + grit + clumps.
    height = 0.55 * blades + 0.25 * meso + 0.20 * micro
    height = gaussian_filter(height, 0.7, mode="wrap")

    save_jpg(col, name)
    return occ, height


def build_rock(seed: int, name: str, tone, strata_tone, cool: bool):
    rng = np.random.default_rng(seed)
    macro = fbm(rng, [4, 8, 16, 32], [0.4, 0.3, 0.2, 0.1])
    # Anisotropic bands: wide in x, thin in y => sedimentary strata.
    strata = periodic_value_noise(rng, 8)
    strata = gaussian_filter(strata, (7.0, 1.2), mode="wrap")
    strata = (strata - strata.min()) / max(1e-6, strata.max() - strata.min())
    meso = fbm(rng, [32, 64, 128], [0.55, 0.3, 0.15])
    micro = fbm(rng, [128, 256, 512, 1024], [0.4, 0.3, 0.2, 0.1])

    base = srgb(tone)
    band = srgb(strata_tone)
    dark = base * 0.62
    stone = srgb((132, 128, 120)) if not cool else srgb((120, 124, 128))

    col = np.ones((SIZE, SIZE, 3), np.float32) * base
    col = mix(col, band, smoothstep(0.25, 0.75, strata) * 0.55)
    col = mix(col, dark, smoothstep(0.55, 0.35, macro) * 0.35)
    col *= (0.82 + 0.36 * meso[..., None]) * (0.9 + 0.2 * micro[..., None])

    # Fracture lines: a soft ridge network, not a contour map. Keep it faint:
    # at a 25 m tile the eye reads it as relief, not as drawn outlines.
    r = np.abs(meso - 0.5)
    cracks = 1.0 - smoothstep(0.0, 0.05, r)
    col = mix(col, dark * 0.7, cracks * 0.16)

    grit = stones_mask(seed + 7, 0.004)
    col = mix(col, stone * (0.8 + 0.4 * micro[..., None]), grit * 0.45)

    target_mean = srgb(tone).mean()
    col *= target_mean / max(1e-4, col.mean())

    occ = 0.72 + 0.22 * meso + 0.06 * micro - 0.15 * cracks
    occ = np.clip(occ, 0.45, 1.0)

    height = 0.6 * meso + 0.25 * micro + 0.15 * strata
    height = gaussian_filter(height, 0.8, mode="wrap")

    save_jpg(col, name)
    return occ, height


def main():
    backup_once()

    occ_low, h_low = build_grass(
        1101, dry=0.10, soil=0.28,
        base_tone=(40, 100, 52), dark_tone=(22, 62, 30), light_tone=(104, 132, 62),
        name="terrain_low_clean.jpg")
    occ_mid, h_mid = build_grass(
        2202, dry=0.55, soil=0.50,
        base_tone=(41, 99, 51), dark_tone=(30, 72, 36), light_tone=(120, 126, 58),
        name="terrain_mid_clean.jpg")
    occ_high, h_high = build_rock(
        3303, "terrain_high_clean.jpg", tone=(94, 84, 71),
        strata_tone=(78, 69, 58), cool=False)
    occ_steep, h_steep = build_rock(
        4404, "terrain_steep_clean.jpg", tone=(80, 80, 77),
        strata_tone=(62, 64, 64), cool=True)

    # One cavity map serves the whole height blend: the shader multiplies it
    # by the same weights as the albedo, so a seam between sets would show.
    occ = 0.25 * occ_low + 0.25 * occ_mid + 0.25 * occ_high + 0.25 * occ_steep
    oc = np.stack([occ, occ, occ], axis=-1)
    save_jpg(oc, "terrain_occlusion_clean.jpg", quality=92)

    # Micro-relief normal map. The Earth profiles use the ground set; the steep
    # variant is not wired into any profile yet, so it is not written.
    save_normal(h_low, "terrain_detail_normal.png", strength=1.6)

    print("done. means:")
    for name in ("terrain_low_clean.jpg", "terrain_mid_clean.jpg",
                 "terrain_high_clean.jpg", "terrain_steep_clean.jpg",
                 "terrain_occlusion_clean.jpg"):
        a = np.asarray(Image.open(os.path.join(TEX_DIR, name)).convert("RGB"),
                       dtype=np.float32)
        print(" ", name, a.reshape(-1, 3).mean(0).round(1))


if __name__ == "__main__":
    main()
