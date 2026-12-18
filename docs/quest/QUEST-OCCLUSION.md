# Occlusion culling

Investigated on 18 December 2026 with the refitted Church scan. The player is unchanged.

**Result: not worth adding in this form.** The depth map removes 38% of the blending work on PC, but on Quest 2 it makes Church slower: GPU time rises from 10.4 to 15.3 ms and the frame rate falls from 71.8 to 56.3 fps. See [Quest 2 result](#quest-2-result). The sections before the test build are the investigation as written before that run.

**Recommendation before the test:** let the scan hide itself. Before the splats are drawn, make a small depth map from the largest splats, then reject everything behind it. In the simulation this removed 38% of the blending work with almost no visible change. Build it as a Quest 2 speed test first, because the headset gain is only an estimate.

![Church now, layers drawn, layers that can be seen, layers after the depth test, and the resulting picture](../images/occlusion-church.webp)

## What the player does today

- Cells outside the view are skipped, on the CPU and the GPU.
- Opaque objects in front of the scan already hide splats through the normal depth test. Hidden splats still cost sorting and vertex work.
- `SpatialCache.Coverage` guesses which cells are behind near surfaces and gives them less detail. It never hides them. It is worth keeping: without it, edge contrast falls from 75.6 to 73.0%.
- Splats never hide other splats.

## How much is hidden

27 views: nine standing, six close, four inside the church and eight along the test route. 750 x 824, both eyes.

| Share of the work that adds nothing visible | Mean | Range |
| --- | ---: | ---: |
| Blended layers behind an already solid surface (over 99.6% covered) | 59% | 29 to 73% |
| Splats that never add more than 0.2% to any pixel | 47% | 33 to 80% |
| Splats in cells that are hidden completely | 25% | 12 to 48% |

So most of the waste is inside each pixel. Skipping whole cells reaches less than half of it.

## Options

Layers saved are relative to the 60.8 layers per pixel drawn today. "Changed pixels" differ by more than 8 of 255 brightness levels.

| Option | Layers saved | Splats saved | Changed pixels | Verdict |
| --- | ---: | ---: | ---: | --- |
| **Small depth map from the largest 20% of splats, tested per pixel** | 38% | 0% | 0.06% | Recommended first |
| The same from all splats | 47% | 0% | 0.12% | Twice through all vertices, likely too expensive |
| The same map from all splats, also skipping whole splats | 47% | 34% | 0.12% | Possible later step |
| Skip cells hidden by the scan itself | 14% | 18% | 0.01% | Recommended second, for sharpness |
| Skip cells hidden by the 5,000-triangle collider mesh | 16% | 20% | 0.6% | Not recommended |
| Collider mesh as a depth test, 0.5 m behind its surface | 65% | 0% | 17% | Rejected, black gaps at windows and edges |
| Depth pyramid from opaque scene objects | none here | none here | none | Only useful with large solid objects in front of a scan |

**Collider mesh.** It closes small openings and is off by 5.8 cm typically, and by much more around windows. It also needs an extra mesh in every scan.

**Depth pyramid from opaque objects.** This is what the older plans describe. A scan on its own has no opaque objects, and the depth test already rejects the pixels behind any that are added. It also needs the scene depth before the splats are selected, which means last frame's depth on Quest.

**Front to back drawing with an early stop.** Not measured. The [VR-Pipe paper](https://arxiv.org/abs/2502.17078) reports that software versions on normal graphics APIs gain little or get slower, and proposes new hardware instead.

Related work: [Proxy-GS](https://arxiv.org/abs/2509.24421) culls with a proxy mesh and reports over 2.5x on dense city scenes. [NVGS](https://arxiv.org/abs/2511.19202) trains a small network per asset. Neither is a Quest 2 result.

## Sharpness instead of speed

Skipping hidden cells frees splats for visible ones. This was run in the real player in Unity, with the hidden cells calculated beforehand for each settled view.

| Edge contrast kept from the full scan | Today | Cells hidden by the scan | Perfect knowledge |
| --- | ---: | ---: | ---: |
| Nine standing views | 75.6% | 77.1% | 77.3% |
| Six close views | 69.8% | 71.0% | 71.5% |
| Layers per pixel, standing | 56.2 | 52.1 | 49.5 |
| Layers per pixel, close | 75.3 | 62.3 | 60.4 |

A simple test gets most of the possible gain, but the gain itself is small.

## Expected gain on Quest 2

**This is an estimate, not a measurement.** Earlier runs of [Church, Haus and Lioness](QUEST-SILK-DEVICE.md) suggest about 0.07 to 0.10 ms of GPU time per layer. The scans differ in other ways too, and the refitted Church got faster despite 6% more layers, so this is rough.

- Saving 38% of Church's 57 layers would give about 1.5 to 2.2 ms of its 10.1 ms, **before** the cost of making the depth map.
- The depth map draws about 11,500 splats at 1/64 of the pixels. Its cost on Quest 2 is unknown.
- Church already holds 71.8 fps. The benefit would be headroom for higher resolution or for a world around the scan. Haus, at 68.5 fps before the refit, may gain frames, but its occlusion was not measured.

## Proposed design

1. Before the main pass, draw the largest splats into a 94 x 103 half-float target per eye, storing depth, squared depth and coverage. Use the current head pose, so there is no delay when the head moves.
2. Where coverage is over 96%, take the mean depth plus three standard deviations, then the farthest value of the neighboring 3 x 3 pixels, plus 0.1 scan units. Elsewhere leave the depth open.
3. At the start of the splat pass, draw this as a coarse grid into the depth buffer, with depth set per vertex. Writing depth in the fragment shader can [switch off Adreno's early depth rejection](https://docs.mesa3d.org/drivers/freedreno/hw/lrz.html).
4. Draw the splats as today. Their depth test is already on.

The simulation used one flat depth per 8 x 8 block. A vertex grid must keep the farthest value at shared corners.

To check:

- The grid stays in the depth buffer. Transparent objects drawn later would be hidden behind solid scan surfaces, which they are not today.
- The map must be made before the camera's main pass. Extra passes in the middle lose the picture on Quest.
- Flicker at the edges of the blocks when the head moves or levels fade. Only still views were simulated.

**Go or stop:** run the Church route on Quest 2 with the depth map off, on, and made but not used. Continue only if the net gain is at least 1 ms with no visible flicker. Cell skipping comes after that. It can reuse the same map through a delayed readback, with a margin and the existing fades.

## Test build, PC results

Built on 18 December 2026 in a separate copy of player 0.1.7, as a switch. The player here is unchanged. 750 x 824, Church, compared with the same splats drawn without the map.

| Map | Splats in the map | Layers saved, mean (worst view) | Changed pixels, mean (worst view) |
| --- | ---: | ---: | ---: |
| Splats over 16 pixels, corners take the farthest of 4 x 4 map pixels | 12,396 | 38% (19%) | 0.03% (0.40%) |
| The same, farthest of 2 x 2 | 12,396 | 43% (24%) | 0.12% (0.93%) |
| Splats over 30 pixels, 4 x 4 | 8,142 | 35% (18%) | 0.03% (0.40%) |
| Splats over 60 pixels, 4 x 4 | 5,238 | 29% (16%) | 0.02% (0.40%) |

27 still views, 64.6 layers per pixel without the map. Means are for the left eye, the worst view covers both eyes. "Changed" means over 8 of 255 levels.

In motion, the first version changed 0.05% of pixels on the device route and 0.05 to 0.07% in three quick head turns, at most 0.40% in any measured frame. The difference itself changed in at most 0.27% of pixels from one frame to the next. Nothing was visible in the worst frames.

## Quest 2 result

Church route, 1,800 frames, 750 pixels per eye, one run each, 18 December 2026. The same test app with the map off and on (splats over 16 pixels, 4 x 4).

| | Map off | Map on |
| --- | ---: | ---: |
| GPU time, mean (ms) | 10.4 | 15.3 |
| GPU time, 95th percentile (ms) | 11.5 | 16.5 |
| Frames per second | 71.8 | 56.3 |
| Splats selected, mean | 54,087 | 50,460 |

- The goal was to save at least 1 ms. The map costs 4.8 ms instead, although the player also selected 7% fewer splats to keep up.
- The picture on the headset stays the same: 0.01% of pixels differ by over 8 levels on average, 0.05% in the worst of nine views.
- The cause is not known. The planned run with the map made but not used did not happen, so the cost of making the map and the effect of writing depth are not separated. Candidates are the second vertex pass over the large splats, the 16 map reads per grid corner, and depth writes changing how the tile GPU handles the main pass.
- One run per setting, in the order off, on. The gap is far larger than the 0.1 ms between repeated runs in [earlier tests](QUEST-FAR.md). The log capture on the PC stopped during the second run, so its log was read from the headset afterwards. The run itself was complete.

## Method and limits

- The player's real splat selection was dumped from Unity and drawn again by a CPU copy of the Flow shader. The copy matches the Unity picture at 47 to 50 dB on the three views checked, and its layer count matches on the view compared (51.7).
- Picture comparisons are for the left eye. Skipping a cell or splat always requires both eyes to miss it.
- Worst view for the recommended option: 46.8 dB against today's picture, 0.55% changed pixels. The smallest saving was 16%.
- One outdoor scan. Haus and Lioness were not measured. Lioness blends only 12 layers, so it has little to gain.
- PC layer counts ignore Quest's edge foveation.

Scripts and dumps are in `outputs/Occlusion` on the development PC. Scan: [Church ruin](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The picture above falls under that licence.
