# Church Steady

> This is a report of an earlier test. The simulator now opens one `.rigs` file that you choose, without scene or technique buttons.

The PC simulator starts with **Steady**. Switch to **Smooth** for the previous renderer, **Steady 4k** for the new renderer on the original pages, or **Crisp** for stronger splat centers. The presets share the same camera pose. Press R to return to the tower. If Unity already has the scene open, restart Play and select Steady in the toolbar.

## What changed

- **Depth ordering** uses 20 bits of radial distance and four stable five-bit GPU sort passes. Both eyes use the same order. The original 13-bit order remains available in Smooth. Steady refreshes the order after 4 mm of translation in scan units, down from 27 mm.
- **Page transitions** retain visible detail until the replacement fits. Normal fades last 310 ms. When a sudden budget decrease puts the cache under pressure, outgoing detail can fade to its parent over 108 ms to make space. Both representations count against the cap.
- **Irregular pages** keep the exact fitted geometry, color, orientation and opacity. The [partitioner](../../tools/gs_import/church_nested.py) splits the 2,048 pages with the most intermediate proxies. Six balanced clustering iterations assign those proxies to two local neighborhoods. Nearby children follow their parent at the next level. All 23,925,644 original splats stay in the finest layer.
- **Residency** allows up to five smaller page uploads per frame versus three previously. The file still contains four representations and a pinned sky page. The shared selection uses the same adaptive 50,000–62,500 target. Culling and cold starts can draw fewer.

## PC results

| Measure | Smooth | Depth only | Steady 4k | Steady | Crisp |
| --- | ---: | ---: | ---: | ---: | ---: |
| Surface pages | 4,096 | 4,096 | 4,096 | 6,144 | 6,144 |
| Mean pixels changing by >5 luma | 1,029 | 149 | 181 | 179 | 208 |
| Mean pixels changing by >20 luma | 42.26 | 7.63 | 2.58 | 2.82 | 4.16 |
| Peak pixels changing by >20 luma | 1,521 | 1,299 | 395 | 395 | 496 |
| Worst 32 × 32 patch, p95 | 12.64 | 3.68 | 3.84 | 3.95 | 4.33 |
| Interrupted fades | 76 | 76 | 5 | 0 | 0 |
| Data read, MB | 35.12 | 35.12 | 36.45 | 32.24 | 32.24 |
| Ready on entry | 91.0% | 91.0% | 91.1% | 89.3% | 89.3% |
| Edge contrast retained | 25.54% | 25.59% | 25.23% | 25.49% | 25.36% |
| PSNR, dB | 19.78 | 19.79 | 19.73 | 19.76 | 19.93 |
| SSIM | 0.57755 | 0.57764 | 0.57488 | 0.57632 | 0.57818 |

Depth precision produced the biggest reduction in average changes. The new page layout and upload allowance reduced bytes read and eliminated interrupted fades on this route. They also raised the number of page loads from 4,668 to 6,042. Compared with Steady 4k, Steady retained more edge contrast but had slightly more large pixel changes. Staggering transition start times across each surface raised the mean count above 5 levels to 202 and was left off. A [separate rebuild](../../tools/gs_import/church_patches.py) that refit all proxy geometry reduced retained edge contrast to 22.07% in the initial trial.

The worst changes still occur during travel. Startup mean luma change rose from 0.038 to 0.043. Each of the final 36 left-eye updates and six sampled right-eye updates showed no change. The new archive is 1,738,208,276 bytes versus 1,730,076,380. Unity reported 58,560,224 versus 58,429,152 bytes of GPU buffers. The additional sort pass and more frequent updates cost GPU work. This PC experiment does not establish Quest frame rates.

## Measurement

Unity submitted 2,412 frames per preset at 750 × 824 per eye on a simulated 72 Hz timeline. For each matched comparison, the previous selection and current selection were drawn at the same camera pose. This separates sorting, lighting and page updates from image motion. The metric excludes the outer 5% on each side. It cannot measure every source of perceived shimmer.

The main table covers 1,792 moving left-eye updates. Four instantaneous turns and the next frame after each are excluded. The right eye was sampled every sixth frame, giving 296 ordinary moving comparisons. Its average count above 5 luma fell from 1,055 to 195. The [earlier Smooth study](QUEST-SMOOTH.md) used a smaller set of 301 moving samples. On that subset, Smooth and Steady averaged 18.16 and 2.66 pixels above 20 levels.

Fidelity compares five matched left-eye frames with an independent renderer of the full scan. Edge contrast measures the sum of rendered gradient magnitude capped at the reference magnitude, divided by the reference sum over strong reference edges. It uses a Sobel scale of 1/8 and a threshold of 12. It is a proxy for sharpness. No temporal image averaging or post-process sharpening was applied.

## Reproduce

Use the original local `outputs/Surface/Church-Fine.rigs` and `outputs/Overdraw/church.npy`. Install the processing requirements plus Numba for the independent renderer. The six full replays produce about 21 GB of temporary paired luma samples.

1. Run `python tools/gs_import/church_nested.py` and `python tests/steady_reference.py` from the repository root.
2. Follow the [Unity batch instructions](../../README.md) with `RigsV6.Editor.Checks.SteadyChecks`. The smaller `ConfirmSteady` test runs the demo, depth-only and Steady.
3. Run `python tests/steady_metrics.py Smooth D20 Stable Nested Stages Crisp` and `python tests/steady_map.py`.
4. Copy `tests/steady.html` to `outputs/Steady/index.html` and open it. JSON results, screenshots and page maps are sufficient for the report. Raw pairs are needed only to recompute the metrics.

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The data, renders and derived archives remain local.
