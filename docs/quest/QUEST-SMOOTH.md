# Church Smooth · spatial transitions

Smooth addresses two sources of visible squares. It fades individual splats toward a circular boundary in Gaussian space and reduces abrupt changes in detail across whole pages.

## Results on PC

The Church ruin scan contains 23,925,644 splats. The stereo replay used a shared 50,000–62,500 budget, including overlapping pages. All three presets used the same route, source and 750 × 824 images per eye. The middle column isolates the shader change.

| Measure | Church Near | Soft edges only | Smooth |
| --- | ---: | ---: | ---: |
| Peak selected | 62,500 | 62,500 | 62,500 |
| Detail ready on entry | 89.48% | 89.48% | 91.03% |
| Offscreen share of page loads during motion | 66.86% | 66.86% | 70.09% |
| Data read through the route, MB | 40.30 | 40.30 | 35.12 |
| Detail switches during motion | 9,767 | 9,767 | 9,355 |
| Switches initiated without a fade | 184 | 184 | 0 |
| Interrupted fades | 64 | 64 | 76 |
| Worst moving update, pixels changing by >20 luma | 242 | 246 | 120 |
| Average moving update, same threshold | 13.19 | 18.69 | 18.16 |
| Stationary loading, worst patch p95 | 2.26 | 2.21 | 1.62 |
| Movement, worst patch p95 | 6.03 | 5.97 | 5.83 |
| Tower PSNR, dB | 19.15 | 19.30 | 19.35 |
| Tower SSIM | 0.5737 | 0.5765 | 0.5765 |

The largest ordinary update shrank by half. More pixels changed on average, and more fades ended early. A viewer can still see transitions. The soft shader can rasterize a larger area, especially for dim splats. Measure its cost on Quest 2 before drawing conclusions about 72 fps.

## Implementation

- [SpatialCache](../../packages/RigsPlayer/Runtime/SpatialCache.cs) ranks detail radially and prefetches outside the view. Separate entry and exit thresholds reduce churn. Detailed pages must pass both distance and projected spacing tests.
- Smooth keeps resident geometry visible while waiting. It defers a replacement if the incoming and outgoing pages cannot fit together. A normal fade takes 285 ms. During sudden turns the renderer refreshes selection from available pages before drawing.
- [Splat.shader](../../packages/RigsPlayer/Runtime/Shaders/Splat.shader) holds the quad footprint steady during fades and brings opacity to zero at the outer ellipse.

## Reproduce with the local Church dataset

Place the spatial bake at `outputs/Surface/Church-Fine.rigs` and the full-scan tower reference at `outputs/Overdraw/tower-ref.png`. The [reference script](../../tests/tower_reference.py) uses the original decoded scan. With the Unity project closed, use the batch command in the [README](../../README.md) with `RigsV6.Editor.Checks.SmoothChecks` as the method. Allow about 2.3 GB for paired raw samples. Then run `python tests/smooth_metrics.py` from the repository root with NumPy, OpenCV and scikit-image installed.

Each run has 360 stationary frames, 1,800 moving frames and 252 recovery frames. The PC replay advances a synthetic 72 Hz clock with controlled decoding and uploads. The cache finishes with zero missing pages. The separate 1196 × 824 tower comparison uses the raised exterior camera and an independent full-scan renderer.

For each of 600 samples the test renders the previous and current selections at identical camera coordinates. It measures the inner 90% of each image dimension. Patch scores take the 95th percentile of the maximum 32 × 32 mean absolute luma change. There are 295 stationary pairs and 301 ordinary moving pairs. Two instant turns and their following frames are excluded from those statistics. The first frame of each turn drew 15,966 and 8,263 splats with Near, and 39,836 and 52,659 with Smooth.

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by cows is licensed under [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The scan and its renderings remain local.
