# Church Silk on PC

Silk explores two sources of shimmer in [Church Flow](QUEST-FLOW.md). It uses the same Church-Refit archive and an adaptive 50,000–62,500 splat budget shared between both eyes. Each eye renders at 750 × 824. Flow remains the only selectable technique for spatial scenes on Quest and in the simulator. The Silk experiment is available through the PC benchmark.

## What changed

Flow sorts splats using a shared 20-bit radial key. Two overlapping splats can still abruptly exchange order. After sorting, Silk looks through up to 96 preceding entries for one nearby, nearly coincident partner. The shader estimates its footprint separately for each eye. At a depth tie it mixes the two possible compositing orders equally inside the overlap. This approximation cannot resolve every multilayer intersection. It reuses the sort buffer and leaves the Church GPU buffer total at 58,953,440 bytes. The extra compute and pixel work still needs device profiling.

The camera and projection follow input immediately. Only the viewpoint used for spherical harmonic color gets a 24 ms exponential filter. Large position or time jumps reset it. Both eyes use the same filtered lighting origin.

## Results

The left-eye test renders the previous and current states at the same camera pose, then compares the central 90% of each dimension in 8-bit luma. Counts below are per update. The 10-second approach uses 720 updates. The wider route uses 1,792 updates after excluding four abrupt turns and their immediate successors.

| Measure | Flow | Silk |
| --- | ---: | ---: |
| Approach, mean pixels changing by over 5 levels | 72.50 | 13.14 |
| Wider route, mean pixels changing by over 5 levels | 105.44 | 24.62 |
| Approach, peak pixels changing by over 20 levels | 86 | 0 |
| Wider route, peak pixels changing by over 20 levels | 395 | 1 |
| Approach, mean absolute luma change | 0.1043 | 0.1077 |
| Wider route, mean absolute luma change | 0.1323 | 0.1361 |
| Six close views, retained reference edge contrast | 36.94% | 36.89% |
| Five wider views, retained reference edge contrast | 30.37% | 30.29% |
| Peak selection including fades | 62,268 | 62,268 |
| Interrupted fades | 0 | 0 |

The larger flashes became much less frequent. Small changes remain and the mean absolute luma change rose about 3%. Right-eye samples taken every sixth update also improved at the five-level threshold, from 66.87 to 11.55 pixels on approach and 91.35 to 20.05 on the wider route. These controlled local reads use a 72 Hz timeline. They do not measure headset frame rate.

## Lighting check

Six fixed views held geometry, selection, order and projection constant. Only the lighting origin oscillated at 9 and 13 Hz with amplitudes of 0.006 and 0.004 scan units. Across 95 successive pairs per view the mean absolute luma difference fell from 0.01760 to 0.00994 levels (43.5%). This synthetic effect is small. The final six stationary luma images in each of the 12 runs matched that view’s pre-test image exactly.

## Reproduce

1. Prepare the [Detail references](QUEST-DETAIL.md) and [Flow baseline](QUEST-FLOW.md), including the wider route. To refresh it, use the Unity method `RigsV6.Editor.Checks.FlowRoute` followed by `python tests/detail_report.py route Flow`.
2. Run the [Unity batch command](../guides/testing.md#verify-a-fresh-checkout) with `RigsV6.Editor.Checks.SilkCompare`. Allow at least 11 GB for temporary captures. This records the lighting probe, both approaches and the wider Silk route.
3. With FFmpeg and libx264 on PATH, run `python tests/silk_report.py lighting close walk route video report`. Open `outputs/SilkPC/index.html`. The 36 fps replay shows every other left-eye frame. Measurements use uncompressed images. The additional scene gallery uses the captures from `RigsV6.Editor.Checks.FlowMenuChecks`.

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The scan, renders and video stay local.
