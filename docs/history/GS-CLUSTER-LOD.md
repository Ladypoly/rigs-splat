# View-dependent detail for animated RIGS

**Implementation update** · [RIGS v6](../formats/RIGS6.md) now implements the experiment below, including spatial pages, a fitted mobile level and shared stereo selection. [Inspect the measured results](../../outputs/V6/index.html).

**Feasibility study and implementation plan** · [RGS5](../formats/RIGS5.md) · [Unity roadmap](UNITY-RENDERER-PLAN.md) · [Orbit the tree](../../outputs/V5/fit-36.html)

**Start with a local renderer experiment.** Select clusters before sorting and measure the result. Add trained lower-detail representations next. Introduce spatial streaming only if camera paths actually reuse a small working set. The production player still uses four global levels. The analysis below used existing decoded clips and made no changes to their playback.

The useful idea from [Epic’s Nanite cluster traversal](https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-technical-details) is to refine the parts of a scene that matter to the current view. Gaussian splats have partial opacity, overlapping footprints and directional color, so visual error must include compositing. [Kerbl et al., SIGGRAPH 2024](https://repo-sam.inria.fr/fungraph/hierarchical-3d-gaussians/) show how to optimize intermediate Gaussians and transition between levels. [Spark’s renderer](https://github.com/sparkjsdev/spark/blob/main/docs/docs/new-features-2.0.md) provides a useful precedent for a shared splat budget and paged storage. Here we also need to preserve motion and handle lost tracks.

## What the camera can skip

Run the [read-only probe](../../tests/cluster_probe.mjs) from the project root with Node 22 and the local study assets.

```powershell
node tests/cluster_probe.mjs
```

I ran a read-only frustum test on [the 200,000-splat tree and branch](../../outputs/V5/fit-36.rigs) at all 12 comparison poses and three cameras. Each additional zoom multiplies the camera focal length at the same position. These are counts of candidates before depth sorting, with no visibility buffer, no occlusion test and no lower-detail replacements.

| Framing | Mean candidates in surviving clusters | Mean with individual tests | Cluster rejection | Unique clusters needed over 36 views |
|---|---:|---:|---:|---:|
| Original | 186,478 | 184,849 | 6.8% | 1,552 / 1,563 |
| 2× focal length | 171,342 | 166,142 | 14.3% | 1,488 / 1,563 |
| 4× focal length | 102,779 | 86,889 | 48.6% | 1,297 / 1,563 |

At normal framing the camera eventually needs almost every cluster. At close range many candidates can skip sorting. Camera movement can still fetch most pages over a full orbit. These measurements establish neither a frame-rate gain nor network savings. With the same 200k source, pruning cannot recover missing surface detail. A sharper close-up would require a better fit or a denser source while keeping the 200k draw cap.

**How to repeat the count.** Use [openRigs](../../web/rigs.mjs) at level 4. Quantize frame-zero centers to 10 bits per axis using the cube from clip center minus 24 to center plus 24. Sort by interleaved Morton bits in XYZ order, then by original ID. Split into consecutive groups of 128 and retain the final 64. Use each pose in [the test list](../../outputs/SurfaceStudy/info.json) with its corresponding 576 × 576 cameras. For every member at that pose, apply the first camera-space rejection in [display.js](../../web/display.js). With positive forward depth z, focal length f, largest radius σ and slope s = 288/f, the side threshold is sz + 4σ√(1+s²) + 2z/f. Set separate bits for left, right, top, bottom and z ≤ max(0.01, 4σ). Reject a group only if the bitwise AND of all member masks is nonzero. This oracle examines every member. A runtime implementation needs precomputed bounds to avoid that work.

## What the network can skip

Measured from the binary directories, before prefetch. MB are decimal. The stereo example uses the original pilot volume.

| Clip | Total | Four attribute layers | Pose blocks + parent table | First 25k | First 200k |
|---|---:|---:|---:|---:|---:|
| [Tree, 72 frames](../../outputs/V5/fit-36.rigs) | 10.214 MB | 4.433 MB | 5.144 MB | 1.579 MB | 5.431 MB |
| [Tracked stereo, six frames](../../outputs/Stereo/tracked-36.rigs) | 7.469 MB | 5.416 MB | 1.996 MB | 1.101 MB | 5.835 MB |

The remaining bytes are the header and reflection atlas. The [surface decoder](../../web/surface.mjs) currently fetches whole layers. The [motion predictor](../../web/temporal.mjs) reconstructs complete support poses, with dependencies across frames and vertices. Selecting clusters after decode saves **zero transfer bytes**. Even if every refinement after the tree’s 25k preview were skipped, the current layout would save at most 3.852 MB across a full playthrough. Actual savings must account for the new index, proxy data, repeated blocks and prefetch.

## Implementation order

### 1. Cull full-detail clusters in memory

- Start with 128 splats per leaf and compare 64 and 256. Partition by connected surface, material and similar motion before Morton ordering. Bind all splats from a recorded patch together where practical. Keep original IDs for tie-breaking in the global depth sort. Sorting only the clusters produces errors when their translucent members overlap.
- Precompute conservative center boxes and maximum major, minor and thickness radii over short pose windows. Try four poses first. Traverse using those bounds, then tighten against the current pose. Expand for covariance, filter width, pose quantization and camera jitter. Traverse uncertain near-plane intersections and keep the existing per-splat close-orbit guard. For interpolated playback, bound the entire swept interval or disable early rejection there.
- On a recorded patch reset, end its old motion segment. Refit bounds for the new generation, invalidate its history and never interpolate across the break. Use the decoder’s `trackIds(frame)` and `patchResets`. A slot may refer to a different physical surface after an occlusion.
- In Unity URP, test against a depth pyramid from **opaque scene geometry** only. Cull only if the nearest possible splat depth lies behind the farthest opaque depth throughout the complete projected footprint, allowing bias and reversed Z. Any uncovered pixel keeps the cluster. Treat previous-frame visibility as a scheduling hint. Disable occlusion after cuts and seeks until current depth is available. The standalone tree has no opaque scene occluders.

### 2. Fit local detail levels and enforce the budget

Build a four-way tree of nearby leaves. Seed a coarse representation from a subset of existing support bindings. Match opacity-weighted spatial moments, then fit color, scale, roll, opacity and gloss through the v5 compositor across poses, directions and projected sizes. Keep distinct materials, thin shoots, eye reflections and dissimilar motion separate. Store error estimates for silhouette, color and highlights. Validate against newly withheld renders.

Begin with a coarse covering set across visible clips. Rank each replacement by estimated screen-space error reduction per additional splat. Split only if all required children and pose dependencies are resident. Keep either a parent or its complete replacement at each location. Stop when predicted error is small, the global count would exceed **200,000**, or projected pixel coverage exceeds the measured fill budget. A large translucent ellipse can cost more than several small ones.

Try a 1.2-pixel split threshold and 0.8-pixel merge threshold with a short dwell time. These are tuning parameters. Interpolate matched proxy parameters only within a track generation. For unmatched groups, calibrate fading in optical depth and check for brightness pulses. Count both outgoing and incoming splats during every fade. Reserve up to 10,000 slots inside the cap while transitions run. If a batch cannot fit, defer it or exchange the complete group atomically. Stable views can spend the full 200k. For stereo displays use one selection from the union of both eyes and evaluate projection, shading and ordering per eye.

### 3. Page the expensive data

Keep the first experiment compatible with RGS5 by using a local index keyed to the clip hash. For true byte-range streaming, test a separate versioned archive with independently decompressible 32–64 KiB attribute pages. A logical cluster and a transfer page are different sizes. Pack spatial neighbors together. Store offsets, compressed size, checksum, child links, swept bounds, errors and support dependencies. Pin coarse coverage and the current pose. Schedule upcoming motion first, visible refinements second, then predicted near-future views. Coalesce adjacent requests, cancel stale seeks, and evict unpinned pages by recency. A missing child must leave its parent visible.

Keep whole-pose decoding for the first archive trial. Only then test local support prediction with explicit boundary anchors and independently seekable time segments. Track lost compression from duplicated anchors. A single 200k clip can be cheaper to preload than to page. Future large static scans or multi-clip scenes offer a better stress test. Retain the current file and decoder as fallback.

## Decision tests

| Experiment | Measurements and proposed gate |
|---|---|
| Full-detail culling | Reproduce all 36 tree views, 84 recorded views, the 337° orbit, rapid cuts and randomized seeks. Require identical pixels to normal full-detail rendering with no occluders. |
| Quality under budget | Compare current 25k, 50k, 100k and 200k levels at matched draw counts. Record PSNR, RGB error, glint recall, spill, silhouette overlap and temporal error after compensating for motion. At 200k aim within 0.2 dB and three percentage points of full-detail glint recall. Log the maximum count during every transition. |
| Runtime | Profile the same GPU, resolution, source poses and camera path with and without traversal. Include bounds, pose reconstruction, sorting, blending, p50/p95 frame time and peak resident memory. Test open views and a separate opaque-wall scene. Require lower total cost on the intended device before enabling by default. |
| Streaming | Replay identical paths from cold and warm caches. Measure time to first useful frame, bytes through first close-up and full orbit, request count, stalls, canceled bytes and archive overhead. Simulate latency, stalled pages and packet loss. Keep global layers if total traffic or startup regresses without a compensating quality benefit. |

**First deliverable.** A debug view showing cluster bounds, projected error, selected splat count and the cost of each rendering stage. Use that evidence to decide whether local proxies and a new archive warrant the added complexity.
