# RIGS v5 · Adaptive surface ellipses

[Orbit the tree creature](../../outputs/V5/fit-36.html) · [Compare with v4 and Blender](../../outputs/V5/index.html) · [Get the RGS5 file](../../outputs/V5/fit-36.rigs) · [Open a clip](../../outputs/V5/Player.html) · [Recorded-camera guide](../history/RECORDED-CAPTURE.md)

The tree creature and moving branch use **200,000 splats** for all 72 poses at 24 fps. The primary export uses 36 training passes. In the comparison, click the brow, a finger or the moss to magnify the same spot in each image.

## What changed on screen

| Clip | MB | Subject PSNR ↑ | RGB error ↓ | Detail similarity ↑ | Glint recall ↑ | Spill pixels ↓ |
|---|---:|---:|---:|---:|---:|---:|
| [v4 Adaptive](../../outputs/Detail/protected-32.html) | 9.41 | 22.74 dB | 10.06 | 0.314 | 53.0% | 4 |
| [v5 · 8 passes](../../outputs/V5/fit-8.html) | 10.26 | 24.20 dB | 7.85 | 0.544 | **56.5%** | 1 |
| [v5 · 20 passes](../../outputs/V5/fit-20.html) | 10.23 | 24.24 dB | 7.81 | 0.552 | 54.5% | 1 |
| **v5 · 36 passes** | **10.21** | **24.25 dB** | **7.81** | **0.553** | **54.1%** | **1** |

The 36-pass clip reduced mean absolute RGB error by 22.4% and scored higher in PSNR in every view. It preserved more fine detail, especially on the body and branch. The eight-pass clip recovered slightly more bright spots and had the lowest average eye error. We selected 36 passes for its overall accuracy and detail. Fine growth still looks softer than the reference.

| Mean absolute RGB error / 255 | Creature | Eyes | Bark | Moss and unnumbered foreground |
|---|---:|---:|---:|---:|
| v4 Adaptive | 12.18 | 10.33 | 7.83 | 9.28 |
| v5 · 36 passes | 9.83 | 9.04 | 5.82 | 6.85 |

The [measurements](../../outputs/V5/study.json) use the same WebGL renderer and 36 Cycles references as the [v4 study](../history/DETAIL.md). Twelve poses × three cameras at 576 × 576, 512 Cycles samples. Error covers the subject plus a five-pixel rim. Detail similarity compares high-frequency luminance patterns. Glint recall counts bright reference pixels with a bright match within two pixels. Spill counts visible pixels outside a three-pixel silhouette margin. One spill pixel does not imply all free-orbit views are artifact-free.

The 36 test images were excluded from fitting. We used them to compare checkpoints, so these results describe this scene and development set. They do not measure other assets, physical recordings or Unity playback.

## How it works

1. **Allocate by image error.** [The allocator](../../research/v5_allocate.py) projects v4 into 192 training images, measures per-splat visible contributions to RGB error and redistributes 6,500 low-impact slots. It splits high-error samples along an available triangle edge, retaining at least 75% of each donor face. Both new centers remain on the triangle. The final allocation is 145,497 creature splats, 39,003 bark splats and 15,500 moss and shoot splats.
2. **Learn the footprint.** [The CUDA trainer](../../research/v5_train.py) differentiates through projected ellipses, front-to-back transparency and the studio reflections. It fits a symmetric positive-definite in-plane transform, opacity, six base colors and a gloss gain for each splat. It reuses candidate pixel lists from the initial geometry to control GPU memory. Larger learned footprints can extend beyond those training lists. Final images use the actual player.
3. **Carry shape through motion.** The major axis follows a learned offset from the projected first triangle edge. The two radii scale with the triangle's area. The median encoded axis ratio is 1.83 and the median opacity is 0.631. Both are constant per splat in the local frame. The animated normal still drives the reflection lookup.
4. **Stream four levels.** The [encoder](../../research/v5_codec.py) retains the v4 support motion, parent tree and reflection maps. Geometry refines from 25k through 50k and 100k to 200k using the same IDs.

### Binary layout

RGS5 shares the [RGS4](RIGS4.md) header, checked directory, compression and motion predictor. The magic changes to `RGS5`. Each attribute row appends four unsigned bytes **after** the predicted color keys. The new stride is `15 + 3 × keyCount`. Color prediction stops before those final bytes.

| Tail offset | Value at playback |
|---|---|
| 0 | Major radius multiplier, byte / 128 |
| 1 | Minor radius multiplier, byte / 128 |
| 2 | In-plane rotation, byte × π / 256 radians |
| 3 | Peak opacity, byte / 255 |

The original area-based radius sets the scale. Thickness remains 0.12 times that radius. The [surface decoder](../../web/surface.mjs) composes the roll with the normal quaternion, then sends the same 16-float row to WebGL. Use the updated file player for RGS1–5. Older embedded players cannot decode v5.

| Transfer | v4 | v5 |
|---|---:|---:|
| First 25k pose before prefetch | 1,479,301 B | 1,578,735 B |
| First 200k pose before prefetch | 4,628,173 B | 5,431,027 B |
| Entire clip | 9,411,441 B | 10,214,295 B |

[Decoder checks](../../outputs/V5/checks.json) cover every pose at each level, shuffled seeks, valid rotations, scales and opacity. Browser tests cover progressive HTTP range requests, cached level changes, a seek to pose 26, both close-orbit budgets and repeatable v4/v5 PNG renders.

## Reproduce the tree study

Use the original workspace with [Adaptive assets](../history/DETAIL.md), including the trained v4 clip, cached training targets, evaluated meshes and Cycles comparison EXRs. The training environment used Python with NumPy, SciPy, OpenCV, PyTorch 2.7.1 CUDA and a 4090. The scoring environment needs OpenEXR, Pillow and fourdgs. Browser tests use Node, Puppeteer, esbuild and a WebGL 2 browser. Run from the project directory with unused clip filenames. The binary writer refuses to overwrite an existing clip.

```powershell
npm run build:rigs
python research/v5_allocate.py
python research/v5_train.py
python research/v5_codec.py fit-36 fit-20 fit-8
node tests/surface_browser.cjs --v5
.\.venv\Scripts\python.exe -c "import sys;sys.path.insert(0,'research');from surface_score import main,Path;main(Path('outputs/V5'),['v4','fit-8','fit-20','fit-36'],True)"
python research/v5_study.py
node tests/surface_stream.cjs --v5
node tests/close_orbit.cjs --v5
```

The allocator reuses `outputs/V5/errors.npz` if present. Recompute that cache for a different source. To stream the exported file, run `python research/viewer.py outputs/V5/fit-36.rigs --port 8837` and open [the local player](http://127.0.0.1:8837/). The standalone HTML also works offline.
