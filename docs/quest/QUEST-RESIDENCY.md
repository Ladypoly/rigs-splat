# RIGS v6 · Adaptive page residency

[Compare the scenes](../../outputs/Residency/index.html) · [Raw results](../../outputs/Residency/metrics.json) · [PC launcher](../../Residency-PC.ps1)

This PC experiment targets 72 Hz using a 750 × 824 image per eye, a 50,000–62,500 detail target and a hard limit of 62,500 submitted splats including transition overlap. The original Motion setting stays available. No headset was connected to the test process. Sustained headset performance remains unverified.

## What changed

- A pinned fallback covers the scene. When a finer page is late, the renderer can retain the current representation or use a cached intermediate level. The cache favors active and fading pages, then small pages that have been loaded repeatedly.
- The adaptive mode reduces the size of the draw and sort buffers from 200,000 to 62,500 entries. Roughly 11 MB of the savings go into 64-record blocks for additional pages. The renderer still uses one shared selection for both eyes. The CPU chooses detail pages and the GPU culls, expands and sorts splats.
- Detail depends on distance, coverage and direction relative to the center of the head. This works without eye tracking. Hysteresis favors the current level. The renderer normally replans after ten moving frames. Snap turns and budget changes can trigger an earlier plan.
- A 138 ms fade fits into about ten refreshes at 72 Hz. Large outgoing pages get first claim on unused slots. Transitions can still be skipped when space runs out. The original shared radial sort is retained.
- Motion, frame intervals and the number of missing pages govern the budget. The XR path also checks sustained low FPS or reported app GPU time above 12.2 ms. Misses back off to 50k. A quiet view can reach 62.5k in steps of 2.5k after recovery. 50k is a target floor. Sparse views and pending upgrades can draw fewer.
- Spatial input supports the two tested SH layouts, SH3 for Haus and SH2 for Church. The Church archive contains 4,096 spatial cells and four levels totaling 50k, 200k, 1.5M and 23,925,644 splats. Every source row is represented in the finest level with packed attributes. Lower levels use representative samples, so close-ups can look soft.

## PC results

Stock Motion is held at its normal upper resolution of 664 × 730. Motion 750 keeps the previous policy at the new resolution. Both Motion runs use a 50k target with up to 4,096 additional splats for fades. The dashboard also includes a fixed 62.5k target on that previous policy.

| Scene and configuration | Evictions | Reloads | Read MB | GPU buffers MB | Mean / worst pan change | Center / full PSNR (dB) |
|---|---:|---:|---:|---:|---:|---:|
| Haus · Motion 664 | 256 | 4 | 46.12 | 56.86 | 0.049% / 0.764% | 23.92 / 19.05 |
| Haus · Motion 750 | 234 | 4 | 45.87 | 56.86 | 0.053% / 0.767% | 23.81 / 19.02 |
| Haus · Adaptive 750 | 121 | 9 | 60.66 | 56.71 | 0.027% / 0.416% | 24.58 / 18.77 |
| Church · Motion 664 | 1,730 | 783 | 65.22 | 57.06 | 0.243% / 17.385% | 18.74 / 12.53 |
| Church · Motion 750 | 1,717 | 777 | 65.16 | 57.06 | 0.241% / 17.258% | 18.73 / 12.53 |
| Church · Adaptive 750 | 130 | 59 | 58.78 | 56.92 | 0% / 0% | 18.72 / 12.57 |

Haus gains center fidelity and fewer large jumps, at the cost of roughly 15 MB more reads and lower full-frame agreement. Repeated loads increased from four to nine despite fewer evictions. Church benefits most from reuse. Its mean pending upgrades still reach 27.4 and much fine stonework remains unresolved. At the sampled points Church usually requested 50k while moving. The extra room was used for transitions. A zero in the pan test only means no changes crossed the chosen threshold.

## How the tests work

Unity 6000.3.21f1 on Windows uses D3D11 to render 144 warmup frames and a 25-second deterministic stereo replay per configuration with 64 mm eye spacing, 90° vertical field of view and 72 simulation steps per second. The Church route includes wide turns. The local decoder admits five queued pages and publishes up to three per frame. Counters include warmup. Buffer totals cover the RIGS buffers and probe, excluding eye targets, driver allocations and the rest of Unity. Read totals count compressed local file bytes. PC timings average 12-frame batches including readback. A separate six-second hold injects a missed refresh after three seconds. Both scenes recovered their maximum target in 76 steps.

The image comparison uses four matched left-eye poses against independent CPU renders of the original PLY, with a 12° center radius. PSNR pools squared RGB error before conversion to dB. The edge metric compares Sobel magnitudes. The separate 73-image monocular pan advances 0.375° per frame about a fixed point. Previous images are reprojected by the known rotation. A large change is mean absolute RGB error above 20 on a 0–255 scale in the shared central 450 × 644 region. Comparisons resample the lower resolution to the same grid. These are limited views and interpolation, softness and aliasing affect the scores.

The Quest 2 estimate uses an existing 9.75375 ms Haus app measurement at 664 × 730 and a 51,022 mean PC draw count. The model fixes 15% of cost, scales 25% or 65% with pixel count and the rest with drawn splats. The adaptive mean is 11.16–11.74 ms on Haus and 10.58–11.55 ms on Church. Both sampled peaks are about 11.94 ms, within a 13.89 ms budget. This is a sensitivity estimate. It does not emulate mobile hardware or predict overdraw, network stalls, thermals, startup issues or compositor misses. Church uses the Haus calibration.

## Run locally

From the workspace, run `./Residency-PC.ps1 Haus` or `./Residency-PC.ps1 Church` for the desktop viewer. Drag to look, use WASD and Q/E to move, Shift for faster travel and R to reset. The desktop window is monocular. The editor replay is the stereo test.

1. Place the [Haus archive](../../outputs/Spatial/Haus-Spatial.rigs) and [Church archive](../../outputs/Residency/Church-Spatial.rigs) in the indicated directories. They are separate from the source bundle. To regenerate Church, place the supplied ZIP in Downloads and run `python tools/gs_import/church_spatial.py`.
2. Run Unity with `-batchmode -quit -force-d3d11 -projectPath "<absolute path to RigsUnity>" -executeMethod RigsV6.Editor.Checks.ResidencyChecks`. To rebuild the desktop player use `RigsV6.Editor.Checks.ResidencyPC` with the Windows build target.
3. The included reference PNGs match the saved poses. To regenerate them, configure the input PLY and ZIP paths in `tools/gs_import/residency_reference.py`, use an empty reference output set and run the script after the replay. Use NumPy, SciPy, Pillow and Numba.
4. Run `python tests/residency.py` with NumPy and OpenCV. Open the comparison page in a browser. The metrics include all eight runs.

## Credits and scope

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by [cows](https://superspl.at/user/notcows). The hierarchy and rendered derivatives retain [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). See [source notice](../../outputs/Residency/church-license.txt). Haus was supplied for local testing.

The RIGS Unity rendering path is custom. It uses Unity URP, OpenXR and XR Hands, with gesture code adapted from Greenfield. The Gracia Unity package is absent. Separate offline MINT experiments use the Gracia Python SDK.
