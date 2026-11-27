"""Grayscale leaf-clump detail for the low-poly trees.

The tree meshes are cloned low-poly crowns with one vertex colour each; at the
launch site a whole treeline reads as one flat green mass. This is a seam-free
detail map (linear, not sRGB) that modulates the vertex colour: leaf clusters,
gaps and a little bark variation. Mean ~0.82, so TreeSolid's _BaseColor is
lifted by 1/0.82 to keep the old average brightness.

Run from the project root:
    python Tools/Textures/GenerateFoliageDetail.py
"""

import os

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter

SIZE = 512
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Assets", "_Project", "Textures", "Decor",
                   "tree_foliage_detail.png")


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
    rng = np.random.default_rng(4242)
    base = 0.60 + 0.30 * noise(rng, 8)
    clumps = noise(rng, 16)
    leaf = noise(rng, 64)
    fine = noise(rng, 256)

    detail = base + 0.22 * (clumps - 0.5) + 0.18 * (leaf - 0.5) + 0.10 * (fine - 0.5)
    # Leaf-gap darkening: thin, high-frequency lines rather than blobs.
    gaps = np.abs(leaf - 0.5)
    detail -= (1.0 - np.clip(gaps / 0.08, 0, 1)) * 0.10
    detail = np.clip(detail, 0.45, 1.0)
    detail = gaussian_filter(detail, 0.6, mode="wrap")
    # Normalize the mean to what TreeSolid's _BaseColor compensates for.
    target = 0.82
    detail *= target / detail.mean()

    rgb = np.stack([detail * 0.94, detail, detail * 0.90], axis=-1)
    a = np.ones((SIZE, SIZE, 1), np.float32)
    out = np.concatenate([rgb, a], axis=-1)
    Image.fromarray(np.clip(out * 255 + 0.5, 0, 255).astype(np.uint8), "RGBA") \
        .save(OUT, optimize=True)
    print("wrote", OUT, "mean", detail.mean())


if __name__ == "__main__":
    main()
