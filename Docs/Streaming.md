# Terrain & decor streaming — why it popped and how it is ordered now

Symptoms reported from play: on first load mountains could disappear, trees grew in
and then vanished completely and grew again; the same happened to the Moon on a
fast approach; loading in general looked erratic. There was no single bug — four
independent couplings in `PlanetSurfaceRenderer` all broke the same way.

## What was wrong

### 1. Async loading had no coarse level to fall back to

`Traverse` emits only the desired **leaves**. Async builds queued those leaves
directly; parents were kept only if they had been built earlier as leaves of a
previous view. After a cache clear, a first visit, or a teleport, no ancestor
existed: tiles appeared one by one in an empty hemisphere.

`keep` also let a built parent and some already-finalized children draw **at the
same time**: `FinalizeChunk` called `SetChunkVisible(true)` immediately while the
parent was kept as a hole plug until all four children were built. Coarse and
fine geometry overlapped on the finished quadrants (z-fighting and visible shape
changes during every LOD transition).

### 2. The startup reset (exclusions and profile invalidated terrain)

`Update` compares `TerrainNoiseParams` and, on any difference, calls
`ClearChunkCache()` which destroys **every terrain chunk and all decor**.

* `DecorExclusionTable.Apply` runs in `Update`, after `Start` took the noise
  snapshot. On the first scan the site/road exclusion table changed →
  `ParamsEqual` went false → the whole terrain was wiped ~0.5 s after spawn and
  rebuilt asynchronously. That is the "trees appeared, then everything vanished,
  then appeared".
* The same happened on any real site/road move (only tolerated on jitter by a
  table comparison tolerance), although exclusions affect **decor only**, never
  the terrain shape.
* A `GroundDecorPreset` change also called `ClearChunkCache` even though the
  terrain geometry is independent of decor.

### 3. Decor lived inside terrain LOD chunks

Every chunk owned its own decor pools (`Chunk.Decor`). A chunk that split or
merged was hidden or evicted, taking its pools with it; the new nodes started
with no decor and had to grow it again. The speed tier changed `EffectiveMaxDepth`
and `EffectiveSplitFactor`, so one tier flip invalidated the decor of the whole
visible field (the header comment even documented the measured `214 → 76 → 214`
pool drop). Walking across any LOD ring boundary produced local "all trees
disappear here, then regrow" events.

### 4. Motion tier, prefetch and the far-disc hand-over

* `UpdateMotionTier` and `UpdatePredictedCamera` ran **after** the traversal that
  reads `EffectiveMaxDepth` / `EffectiveSplitFactor`, despite the comment saying
  "before". A tier change took effect one frame late.
* `UpdatePrefetchPass()` was never called: prefetch was dead code.
* A teleport produced one enormous frame velocity (`position delta / dt`); the
  smoothing kept it alive for seconds and forced the Extreme tier for the first
  seconds on the ground.
* `BodyFarDiscView` cut the disc unconditionally when `nearSurface <= 1.6 R` and
  `SurfaceVisible` was true. `SurfaceVisible` only means "the renderer may draw",
  not "the terrain is covered". Crossing 1.6 R at speed exposed a mostly unbuilt
  sphere, which read as the Moon vanishing.

## The streaming model now

### Terrain: desired quadtree → wanted tree → cover frontier

Each frame:

1. **Traverse** produces `desired` (leaves) exactly as before, with split/merge
   hysteresis and the quality tier applied **before** the traversal.
2. **`BuildWantedNodes`** expands the desired tree into every node the view
   needs: all root→leaf ancestors plus all four children of every split node.
   Culled siblings (horizon/back-face) are included: a parent may hand over only
   when the complete sibling set exists.
3. **`BuildChunkQueue`** sorts missing wanted nodes coarse-first (`priority =
   depth`, nearest first inside a level) and appends speculative prefetch nodes
   from the predicted camera at a lower priority. The queue is rebuilt every
   frame (no stale entries, no age drop).
4. On the first frame of a view and after any cache clear, **`syncCoverPending`**
   builds the coarse levels synchronously inside `InitialSyncBudgetMs` (120 ms)
   so the planet/surface is whole immediately instead of freezing for seconds or
   showing holes. Everything finer arrives through the async jobs.
5. **`ApplyChunkVisibility`** resolves one **cover frontier** per desired leaf:
   starting at the root, walk onto the child only when **all four** children are
   built; otherwise the current built node is the leaf's cover. The union of
   covers is the only visible set. A parent and its child are therefore never
   drawn together; all four children switch in atomically. Leaves without any
   built ancestor are the only possible holes, and the cold sync cover prevents
   that on frame one.
6. **Coverage** (`ViewCoverage`) counts desired leaves whose cover is at most one
   level coarser, with the near-band check. It feeds the far disc and the
   catch-up finalize budget. `viewBuiltShare` counts exact leaf matches for the
   catch-up budget.
7. **Keep** is every wanted node present in the cache (covers, ancestor plugs
   and complete sibling sets). It is computed **after** finalization each frame,
   so a chunk that finished building this frame cannot be evicted before it is
   ever shown.
8. `PumpChunkBuilds` finalizes invisible nodes; visibility changes on the next
   frame. Transforms are still written only for `visibleChunks`.

### Motion, tiers and prefetch

* Surface velocity is measured in double as before, but a jump larger than
  `max(20 km, 0.2 R)` in one frame is treated as a teleport: velocity, smoothed
  velocity and decor speed reset to zero instead of poisoning the next seconds.
* `UpdateMotionTier` runs before the traversal. Tier-up needs `TierUpDelaySeconds`
  (0.15 s) of sustained speed; tier-down keeps its 1.5 s delay. A one-frame spike
  no longer reshuffles the LOD.
* `UpdatePredictedCamera` and `UpdatePrefetchPass` run before the main traversal.
  Prefetch walks a second quadtree at the predicted camera into its own desired
  set; `BuildChunkQueue` adds missing prefetch chain nodes at
  `PrefetchPriorityBase + depth`, capped by `MaxPrefetchQueued`. Prefetch nodes
  never enter `wanted`/`keep`, so they never become visible on their own.

Because tier changes now only move the cover frontier between built levels
(and queue the new finer levels coarse-first), changing tier no longer leaves
gaps or touches decor.

### Decor: fixed body-fixed cells, independent of terrain LOD

`DecorCell` is a fixed quadtree node **per layer** at a depth chosen from the
layer's reach:

* grass (per-instance density): depth where the cell arc is about
  `MaxDistanceMeters * 2` (clamped 128…1024 m) — on Terra depth 12 (438 m), the
  same size as the old near leaf, so cloud rebuild cost stays comparable;
* large layers (`MaxDistanceMeters >= 2 km`, trees): arc ≈ `MaxDistance / 6`
  (Terra: depth 10, 1.75 km cells, ~150 active cells instead of 566 LOD chunks);
* other props: arc near `clamp(MaxDistance * 0.5, 128, 512 m)`.

A cell is created only when it enters `EffectiveMaxDistance(layer) +
SpawnMarginMeters`; it persists while in range and retires beyond
`+ max(80 m, 0.25 * maxDistance)` (grass as before +20 m). Cells never split or
merge with the camera. A terrain LOD transition, tier flip or parent/child
switch cannot hide, retire or rebuild them.

* **Seating is analytic.** Decor jobs evaluate the same `TerrainNoise` height
  function as physics/render (`AnalyticDecorSurfacePoint` /
  `GroundDecorExpandJob.AnalyticSurfacePoint`) instead of tearing heights out of
  `chunk.Mesh.vertices`. The old `MeshSurfacePoint` dependency was the only
  reason decor was tied to a particular terrain mesh; it is gone. The Burst jobs
  no longer copy chunk vertex arrays (`MeshVertices`/`CoreN`).
* **Exclusions are decor-only.** `Update` compares geometry parameters without
  `DecorExclusions`; a changed exclusion table updates `noiseParams`, cancels
  decor sessions and invalidates only the cells whose spherical cap overlaps a
  changed zone (`InvalidateDecorForExclusions`). Terrain chunks are never
  touched by a site/road exclusion.
* **Profile changes are decor-only** (`ResetDecorTables`), not a terrain clear.
* **Grass cloud rebuilds** (`RefreshMovingDecor`) pick one stale cell per scan as
  before and carry over grown blades from the previous runtime of the same cell.
* **Collision registry** iterates the colliding cells near the player instead of
  chunks.
* **Bounds** for cell matrices/frustum culling are computed from the runtime's
  own instance AABB plus a mesh-scale margin (`ComputeRuntimeLocalBounds`);
  there is no render mesh to borrow bounds from.

`ClearChunkCache` still clears both terrain and decor because geometry/noise
really changed. `DecorExclusionTable` and profile changes only touch decor.

### Far-disc hand-over

`BodyFarDiscView` now keeps the disc while `ViewCoverage < HandoverCoverage`:

* Outside `HandoverRadii`: opacity = max(distance fade, hold).
* Crossing `HandoverRadii` **continuously** with the terrain not covered yet:
  the disc is held until coverage is ready, then fades out (1.5 /s).
* Already inside the radius (start, teleport, or a committed hand-over): the
  disc is never resurrected in front of the ground; the renderer's cold sync
  cover provides immediate geometry while the async levels refine.
* `handoverCommitted` resets once `nearSurface > handoverMeters * 1.05`; a jump
  larger than `3 R` in one frame is not treated as a continuous crossing.

## How to check

* Play starts at Terra: no `cached=0` after the initial fill; `fin` (cumulative
  `ChunksFinalized`) only grows, `desired` stabilises near the ground value
  (~1300 at the pad) and `ViewCoverage` reaches 1.
* Decor stays put across terrain LOD transitions and tier changes: `pools`
  count no longer drops when `tier` changes or when a chunk split finishes.
* First load coarse-to-fine: at frame 1 a handful of coarse chunks exist; the
  visible set grows monotonically to `desired` without holes.
* Fast approach to Artemis: hold the disc through 1.6 R while `ViewCoverage <
  0.98`, visible set switches only on complete sibling sets, no overlap.
* `SurfacePerf.HudLine()` shows chunks in cache / visible / in keep, decor pools
  and instances; `[Hitch]` log lines include `tier`, `enq`, `fin`, `queued`,
  `inflight`, `vis`, `desired`, `keep`, `cached`, `pools`.
