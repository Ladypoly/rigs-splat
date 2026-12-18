# Church Flow on PC

> This is a report of an earlier test. The simulator now opens one `.rigs` file that you choose, without scene or technique buttons.

**Flow** starts at the tower in the Unity simulator. Press **G** for the grass corner, then switch between **Detail** and **Flow** to compare without moving. Press **R** for the tower. Both use the same local `Church-Refit.rigs` archive. The courtyard fallback uses Steady.

## What changed

- The [page selector](../../packages/RigsPlayer/Runtime/SpatialCache.cs) projects surface centers into a 22 × 22 depth grid shared by both eyes. It uses nearby surfaces to reduce the priority of refinements likely hidden behind them. The grid only affects ranking. It never removes the pinned coverage of a visible cell.
- During motion the selector revisits the plan after six frames of sufficient movement, limits fringe requests to 18 per plan and favors keeping active detail. It tolerates a queue of up to 30 small pages before treating the backlog as pressure. Frame timing and rapid motion still lower the target.
- The cache reserves between 1,024 and 3,200 slots at high detail, depending on how many cells have refinements. This gives incoming base cells room on the first turn from rest. The moving cut also reserves space while an outgoing page fades.
- The [shader](../../packages/RigsPlayer/Runtime/Shaders/Splat.shader) blends pages over 370 ms, or 205 ms when releasing detail under pressure. A largely linear fade limits the rate of change around the midpoint. The opacity adjustment compensates for two translucent layers overlapping. It approximates the effect at the splat core.

## Compared with Church Detail

Unity 6000.3.21f1 on PC, Direct3D 11, 750 × 824 per eye, simulated 72 Hz clock and local reads. The shared adaptive target remained within 50,000–62,500. The number drawn can be lower after culling. New GPU buffer allocations were unnecessary. Unity reported 58,953,440 bytes in both presets. The extra CPU work for ranking has yet to be timed on a headset.

| Measure | Detail | Flow |
| --- | ---: | ---: |
| Six close views, retained edge contrast | 35.78% | 36.94% |
| Six close views, SSIM | 0.5081 | 0.5171 |
| Approaching the corner, edge contrast | 33.49% | 36.20% |
| Approaching the corner, largest adjacent sharpness jump | 44.69 pp | 32.04 pp |
| Approach, mean pixels changing by over 5 levels | 132.58 | 72.43 |
| Approach, worst 32 × 32 patch at p95 | 3.43 | 2.43 |
| Approach, interrupted fades | 2 | 0 |
| Wider views, retained edge contrast | 27.54% | 30.37% |
| Wider views, SSIM | 0.5847 | 0.5990 |
| Wider route, mean pixels changing by over 5 levels | 212.91 | 105.44 |
| Wider route, worst 32 × 32 patch at p95 | 4.17 | 2.55 |
| Wider route, peak pixels changing by over 20 levels | 395 | 395 |
| Wider route, interrupted fades | 0 | 0 |
| Wider route, level changes | 21,722 | 18,610 |
| Wider route, page ready on entry | 93.03% | 89.94% |
| Wider route, MB read | 30.32 | 31.10 |
| Peak selection including fades, both routes | 62,500 | 62,268 |

Measurements use the [Detail method](QUEST-DETAIL.md). The left-eye brightness test compares consecutive selections at the same camera pose. It includes updates to lighting and depth sorting. The mean absolute change rose from 0.095 to 0.104 levels on the approach and 0.125 to 0.132 on the wider route. Changes spread over more frames, and some borders can still be seen. The largest adjacent sharpness jump averaged across six settled poses rose from 41.72 to 43.58 percentage points.

## Isolating page changes

A second replay recomputes depth order and view-dependent color for the prior selection at the new camera pose before advancing the cache. It uses the same camera for the updated draw. The tests exclude four instantaneous turns and the next update after each from the wider route, keeping 1,792 comparisons. All 720 approach updates count. The right eye is sampled every sixth frame.

On the approach the average number of pixels changing by over five levels due to page updates fell from 62.18 to 9.66 in the left eye and 51.08 to 8.56 in the sampled right eye. No measured Flow pixel crossed 20 levels in the central crop of either eye on the approach.

On the wider route the same count fell from 116.53 to 15.56 in the left eye and 142.82 to 13.40 in the sampled right eye. The largest count above 20 fell from 356 to zero in the left eye and 503 to zero in the sampled right eye. This is a thresholded measurement on two paths. Gradual changes can still be visible.

All four audit traces matched the ordinary replays in target, selected count, transitions, page loads and bytes at every frame. Forcing the old selection to re-sort also refreshes frustum culling. Draw counts therefore occasionally differ from the normal replay, which reuses sort results for small head movements.

## Replay

1. Prepare [Church Detail](QUEST-DETAIL.md) with its reference PNGs, Refit close scores and wider route JSON. The new tests use the same local archive. Generate the courtyard as in the [README](../../README.md) to include the fallback check.
2. Run the Unity batch command in the README with each of the following methods on `RigsV6.Editor.Checks` in order. `FlowWalk` records Detail and Flow, `VerifyFlow` checks the demo and records Flow again including the wide route and close-ups, and `PageAudit` repeats both routes to isolate swaps. The name Control in the walk and audit refers to Detail. Allow about 22 GB for temporary captures.
3. With the same Python environment and FFmpeg with libx264 on PATH, run `python tests/flow_report.py close route walk Corner Route video report`. Open `outputs/FlowPC/index.html`. The 36 fps comparison contains every other left-eye frame. The raw luma pairs supply the measurements before compression.
4. The resulting HTML uses the PNG files, JSON measurements, stats script and MP4. Re-run the Unity tests to regenerate temporary raw captures when recalculating the measurements.

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The scan, renders and video remain local.
