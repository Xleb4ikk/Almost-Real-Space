"""Panel-lined metal hull for the fuel tank (the hero object on the pad).

FuelTank_Metal was a plain HDRP/Lit material: base colour 0.8 grey, metallic
1, smoothness 0.96, no maps. At ten metres the tank read as a bare plastic
cylinder. This adds barrel-section seams, rivets, a thin accent band and
subtle weathering as albedo, a tangent normal and an HDRP mask map (metallic /
AO / detail / smoothness), so the metal catches the sky in panels instead of
one mirror.

Run from the project root:
    python Tools/Textures/GenerateRocketHull.py
"""

import os

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy.ndimage import gaussian_filter

SIZE = 1024
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Assets", "_Project", "Textures", "Parts")


def noise(rng, cells):
    g = rng.random((cells, cells)).astype(np.float32)
    t = np.arange(SIZE, dtype=np.float32) * (cells / SIZE)
    i0 = np.floor(t).astype(np.int32) % cells
    i1 = (i0 + 1) % cells
    f = t - np.floor(t)
    f = f * f * (3 - 2 * f)
    a, b = g[i0][:, i0], g[i0][:, i1]
    c, d = g[i1][:, i0], g[i1][:, i1]
    fx, fy = f[None, :], f[:, None]
    return a * (1 - fx) * (1 - fy) + b * fx * (1 - fy) + c * (1 - fx) * fy + d * fx * fy


def main():
    rng = np.random.default_rng(12321)

    fine = noise(rng, 256) * 0.6 + noise(rng, 512) * 0.4
    macro = noise(rng, 8) * 0.5 + noise(rng, 32) * 0.3 + noise(rng, 64) * 0.2
    streak = gaussian_filter(noise(rng, 64), (12, 0.8), mode="wrap")

    base = 0.80 + 0.03 * (macro - 0.5) + 0.02 * (fine - 0.5)
    # Weathering streaks running down the barrel (v is vertical on the tank).
    base -= np.clip(streak - 0.55, 0, 1) * 0.10

    img = Image.fromarray(np.clip(base * 255, 0, 255).astype(np.uint8), "L")
    draw = ImageDraw.Draw(img)

    # Barrel sections: horizontal seams, with alternating vertical panel joints.
    bands = [0.08, 0.20, 0.34, 0.50, 0.66, 0.80, 0.92]
    for i, v in enumerate(bands):
        y = int(v * SIZE)
        draw.line([(0, y), (SIZE, y)], fill=170, width=3)
        draw.line([(0, y + 3), (SIZE, y + 3)], fill=205, width=1)
        # vertical joint offset per band
        ux = (i % 2) * (SIZE // 8)
        for k in range(4):
            x = (ux + k * (SIZE // 4)) % SIZE
            draw.line([(x, y), (x, int(bands[i + 1] * SIZE) if i + 1 < len(bands) else SIZE)],
                      fill=175, width=2)
        # rivets
        for x in range(6, SIZE, 26):
            draw.ellipse([x - 2, y - 5, x + 2, y - 1], fill=215)
            draw.ellipse([x - 2, y + 5, x + 2, y + 9], fill=215)

    # Thin accent band near the top: orange, a hint of the pad's hazard yellow.
    band_y = int(0.955 * SIZE)
    draw.rectangle([0, band_y, SIZE, band_y + 14], fill=225)
    accent = np.asarray(img, dtype=np.float32) / 255.0
    orange = np.zeros((SIZE, SIZE, 3), np.float32)
    orange[...] = np.array([0.85, 0.36, 0.10], np.float32)
    # Accent only where the band is: convert to an RGB image below.

    detail = gaussian_filter(np.asarray(img, dtype=np.float32) / 255.0, 0.4, mode="wrap")

    rgb = np.stack([detail, detail * 0.995, detail * 0.985], -1)
    band_mask = np.zeros((SIZE, SIZE), np.float32)
    band_mask[band_y:band_y + 14, :] = 1.0
    rgb = rgb * (1 - band_mask[..., None]) + orange * band_mask[..., None]

    h = (detail - 0.8) * 2.2
    h = gaussian_filter(h, 0.8, mode="wrap")

    gy, gx = np.gradient(h)
    nx, ny, nz = -gx * 2.4, -gy * 2.4, np.ones_like(gx)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    n = np.stack([nx / ln * 0.5 + 0.5, ny / ln * 0.5 + 0.5, nz / ln * 0.5 + 0.5], -1)
    Image.fromarray(np.clip(n * 255 + 0.5, 0, 255).astype(np.uint8), "RGB") \
        .save(os.path.join(OUT, "rocket_hull_normal.png"), optimize=True)

    # HDRP mask: R metallic, G AO, B detail, A smoothness.
    smooth = 0.90 - np.clip(streak - 0.55, 0, 1) * 0.22
    smooth = gaussian_filter(smooth, 1.0, mode="wrap")
    ao = 0.86 + 0.14 * (detail / max(detail.mean(), 1e-4))
    ao = np.clip(ao, 0, 1)
    mask = np.stack([np.ones_like(detail), ao, np.full_like(detail, 0.5), smooth], -1)
    Image.fromarray(np.clip(mask * 255 + 0.5, 0, 255).astype(np.uint8), "RGBA") \
        .save(os.path.join(OUT, "rocket_hull_mask.png"), optimize=True)

    Image.fromarray(np.clip(rgb * 255 + 0.5, 0, 255).astype(np.uint8), "RGB") \
        .save(os.path.join(OUT, "rocket_hull_albedo.png"), optimize=True)
    print("wrote rocket hull, mean", rgb.reshape(-1, 3).mean(0).round(3))


if __name__ == "__main__":
    main()
