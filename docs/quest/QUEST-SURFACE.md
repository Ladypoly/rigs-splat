# RIGS v6 · Surface detail on Quest 2

[Compare the headset captures](../../outputs/Surface/index.html) · [Results](../../outputs/Surface/results.json) · [APK](../../outputs/Surface/Haus-Fine.apk) · [Unity project](../../outputs/RIGS-Surface-Source.zip)

## Try it

The installed app offers **Haus Fine**, **Church Fine**, **Haus 750** and **Church 750**. The last two use the previous Adaptive 750 settings. The older Church ruin entry is a different, smaller scan test. Use the left controller Menu button or the existing hand gesture, select Test and apply. The selected scene supports the existing navigation and two-hand manipulation. The APK keeps the normal launch preset. Run `./Quest-Surface.ps1` to open the interactive Haus Fine view. Use `-Install` only for reinstalling on the configured Quest 2.

These tests used local files. The [Haus archive](../../outputs/Spatial/Haus-Spatial.rigs), [original Church hierarchy](../../outputs/Residency/Church-Spatial.rigs) and [Church Fine hierarchy](../../outputs/Surface/Church-Fine.rigs) are separate from the APK and source bundle. Together they take approximately 3.92 GB. The server script also maps both Church files. Network performance was outside this comparison.

## What changed

- Haus uses its original SH3 archive. A smaller center bonus spreads more intermediate and source-level detail across the view. Four calibration poses and 54 combinations informed the initial tuning. Scores on those poses can overstate how well it generalizes.
- Church uses a new SH2 hierarchy. Each of three proxy levels groups source splats spatially. A weighted covariance fit aligns the replacement splats with the local surface. Wider cells receive more samples. The pinned layer reserves 1,536 of its 50,000 entries for distant radiance sampled from the source scan beyond 42 scene units, using directions independent of the test route. This is a fixed-distance approximation with limited parallax. It restores background coverage and contributes substantially to the PSNR improvement.
- All 4,096 finest Church pages match the previous compressed bytes exactly. The additional background cell has no finer representation. The archive includes every one of the 23,925,644 original packed splats. The base, middle and high proxy tiers still total 50k, 200k and 1.5M.
- The GPU reuses radial sorting for small shifts, recomputes projection in both eyes and trims faint Gaussian tails. Broad splats receive opacity compensation. Fine uses 165 ms fades and normally replans after 12 moving frames. An experiment with a tighter cutoff increased shimmer and was discarded. The final Fine mode requests sustained performance hints from OpenXR. These are requests to the runtime, with no change to global device settings.
- Both modes now wait for stereo initialization before drawing, pad GPU scratch storage to whole workgroups and guard scatter writes. Before these changes several launches gave zero draws and blank images, with Vulkan submission errors observed on Haus. Those runs were excluded. The cause was not isolated and successful retries cannot establish that the issue is permanently resolved.

## Method

The main comparison uses the same APK, Quest 2, Vulkan multiview, local storage, 750 px eye width, fixed foveation and camera path per scene. After 360 warmup frames, Unity recorded 1,800 stereo submission intervals. The app frame rate is 1,000 divided by the mean interval in milliseconds. Late counts use intervals over 20.83 ms. Averages can hide poor pacing, and the compositor can reproject during missed frames.

Each route is followed by four separate left-eye renders on the headset at 750 × 824, 90° vertical field of view, and a requested 62,500 after page loads and fades settle. These are controlled renders outside the timing window, not captures of the moving eye buffer or the optical headset view. The independent original PLY reference was rendered on PC. PSNR pools squared RGB error before logarithmic conversion. SSIM averages four structural similarity scores. Center is a 12° radius and edge error compares Sobel gradient magnitudes. Small differences can arise from page history. Fades count toward the cap. The target may stay at 50k while moving, and the actual count can be lower during page misses.


## Results from the final build

| Scene | App fps | Late intervals | p99 ms | Full PSNR dB | Center PSNR dB | SSIM |
|---|---:|---:|---:|---:|---:|---:|
| Haus 750 | 66.11 | 7 | 19.56 | 19.18 | 25.00 | 0.487 |
| Haus Fine | 68.67 | 40 | 23.50 | 19.83 | 24.23 | 0.517 |
| Church 750 | 63.68 | 50 | 22.99 | 13.05 | 20.07 | 0.484 |
| Church Fine | 70.24 | 9 | 17.82 | 23.28 | 23.31 | 0.636 |

Neither scene sustained 72 fps. Haus Fine gained full-frame agreement while losing center fidelity and producing more late frames. Church Fine improved on all six measures, although it still averaged 26.9 pending pages and loses fine surface texture. Both stayed at or below 62,500 selected splats. The maximum requested detail target during movement was 57,500 on Haus and 50,000 on Church. Temporary fades used the remaining capacity.

A separate PC rotation sweep measured centrally reprojected pixel changes over 20/255. Haus increased from 0.027% to 0.040% on average, with a peak of 0.901% versus 0.416%. Church stayed below 0.01% even at peak. These are PC temporal checks only. The timing table uses the last complete pair in the same APK, one route per setting. Earlier successful tests of the previous preset averaged 66.81 and 64.62 fps respectively. Rates can vary between launches and with thermal load. The timing results include the entire preset, including the performance hints.

## Reproduce

1. Build the Windows-hosted Unity 6000.3.21f1 project `RigsQuest` with the Android target and `RigsV6.Editor.Checks.HausAndroid`. The app uses the existing package ID. `Quest-Surface.ps1 -Install` installs the prepared build and checksums local scene files.
2. To regenerate Church from its original spatial archive, run `python tools/gs_import/surface.py Church` then `python tools/gs_import/surface_bake.py` and `python tests/verify_surface.py`. The far-field sampling step caches a NumPy file in the output directory. Regenerate it when changing the input. Python dependencies include NumPy, SciPy, Numba, Pillow, scikit-image and OpenCV.
3. For an unattended test, keep the headset awake and resting off-head. The Unity activity accepts the string extra `hausTest` with `baseHaus`, `fineHaus`, `baseChurch` or `fineChurch`. Each runs a scripted route with sudden turns. Save the Unity process log to `outputs/Surface/<mode>.log` and pull the matching CSV and four PNG files from the app's files directory. Relaunch the interactive player afterward.
4. Run `python tests/quest_surface.py` to validate the saved draws, timestamps, targets and images, then open the report. The bundled CSVs, logs, 16 headset images and eight original references support this step without a connected device.

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by [cows](https://superspl.at/user/notcows). The hierarchy and derived images retain [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). [Original notice](../../outputs/Residency/church-license.txt). Haus was provided for local testing.
