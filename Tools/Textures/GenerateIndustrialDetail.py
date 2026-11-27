"""Industrial panel detail map + normal for the VAB.

The VAB is HDRP/Lit with flat base colours (no textures at all), so a 100 m
wall reads as one painted plane. The model has UVs and the material has the
HDRP detail-map slots free; this adds seams and grime as a *detail* map
(neutral at 0.5, so the authored base colours stay the palette), plus a
tangent-space normal. No rivets: the player asked for them to be removed.

Run from the project root:
    python Tools/Textures/GenerateIndustrialDetail.py
"""

import os

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy.ndimage import gaussian_filter

SIZE = 512
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT_DIR = os.path.join(ROOT, "Assets", "_Project", "Textures", "Decor")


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
    rng = np.random.default_rng(9901)

    base = 0.50 + 0.035 * (noise(rng, 4) - 0.5)
    grime = noise(rng, 8) * 0.5 + noise(rng, 32) * 0.3 + noise(rng, 64) * 0.2
    # Dirt runs down from horizontal seams: stretch the grime vertically.
    streak = gaussian_filter(noise(rng, 64), (10, 0.6), mode="wrap")
    base -= (grime - 0.5) * 0.10 + (streak - 0.5) * 0.05

    img = Image.fromarray(np.clip(base * 255, 0, 255).astype(np.uint8), "L")
    draw = ImageDraw.Draw(img)

    # Big panel seams every 256 px, secondary every 128 px. Keep them quiet:
    # at a close wall the old 3 px black grid read as bathroom tiles.
    for x in (0, 128, 256, 384):
        draw.line([(x, 0), (x, SIZE)], fill=92, width=2)
        draw.line([(x + 2, 0), (x + 2, SIZE)], fill=115, width=1)
    for y in (0, 128, 256, 384):
        draw.line([(0, y), (SIZE, y)], fill=92, width=2)
        draw.line([(0, y + 2), (SIZE, y + 2)], fill=115, width=1)

    # No rivets: the player asked for them to be removed entirely. The seams
    # alone carry the panel rhythm; rivets read as polka dots at close range.

    detail = np.asarray(img, dtype=np.float32) / 255.0
    detail = gaussian_filter(detail, 0.4, mode="wrap")
    # Neutral is 0.5 for HDRP's 2x detail decode; measure it and shift, not
    # scale (scaling would move the seams too).
    detail += 0.5 - detail.mean()
    detail = np.clip(detail, 0.0, 1.0)

    # Height: seams and rivets in the opposite sense of the albedo.
    h = (detail - 0.5) * 1.6
    h = gaussian_filter(h, 0.8, mode="wrap")
    gy, gx = np.gradient(h)
    nx, ny, nz = -gx * 1.4, -gy * 1.4, np.ones_like(gx)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    nx, ny = nx / ln, ny / ln

    # HDRP Lit packs the detail map as R=albedo, G=normal.y, B=smoothness,
    # A=normal.x (see LitDataIndividualLayer.hlsl). Decode of R is 2r-1, so
    # 0.5 is neutral; the same for the smoothness in B.
    out = np.stack([
        detail,
        ny * 0.5 + 0.5,
        np.full_like(detail, 0.5),
        nx * 0.5 + 0.5,
    ], axis=-1)
    Image.fromarray(np.clip(out * 255 + 0.5, 0, 255).astype(np.uint8), "RGBA") \
        .save(os.path.join(OUT_DIR, "vab_panel_detail.png"), optimize=True)
    print("wrote vab detail, mean", detail.mean())


if __name__ == "__main__":
    main()
