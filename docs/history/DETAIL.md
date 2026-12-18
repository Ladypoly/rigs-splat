# Adaptive detail at 200,000 splats

[Orbit the final fit](../../outputs/Detail/protected-32.html) · [Compare all variants and Blender](../../outputs/Detail/index.html) · [Offline player](../../outputs/Detail/Player.html) · [Scores](../../outputs/Detail/study.json)

The tree creature and moving branch use the existing RGS4 player and compression. The original source and earlier clips are unchanged. The final fit covers Blender frames 253–324, or 72 frames at 24 source fps. The 25k, 50k, 100k and 200k levels share persistent IDs. At full detail 144,776 splats cover the creature, 39,724 cover bark and 15,500 represent moss and shoots. The 58,021 support vertices are used for interpolation only.

## Comparison

| Fit | MB | Subject PSNR ↑ | Mean RGB error ↓ | Detail similarity ↑ | Glint recall ↑ | Spill pixels ↓ |
|---|---:|---:|---:|---:|---:|---:|
| Original v4 | 7.70 | 21.45 dB | 11.39 | 0.154 | 44.2% | 4 |
| Adaptive placement before fitting | 8.53 | 21.43 dB | 11.87 | 0.228 | 45.5% | 539 |
| 24 passes | 9.36 | 23.12 dB | 9.69 | 0.322 | 11.4% | 4 |
| 32 passes, selected | 9.41 | 22.74 dB | 10.06 | 0.314 | 53.0% | 4 |

We selected the 32-pass fit for its stronger eye glints and surface contrast. The first fit achieved the lowest absolute error but suppressed many bright highlights. Both clips are in the kit. Drop Adaptive.rigs into Player.html for the 24-pass version. The final version is protected-32.rigs.

Every selected-fit view scored higher in PSNR than original v4. The gain comes from allocation, new geometry, smaller footprints and appearance training together. Placement alone slightly worsened aggregate PSNR. Growth is still approximate, fine stems can look dotted, and skin texture is softer than Cycles. The test poses and cameras were excluded from fitting. The first evaluation informed the second training recipe, and these same views guided selection. This is a development comparison on one scene.

## Method

The encoder ranks visible mesh triangles using contrast across six training poses, normal variation, camera coverage and part weights. It retains a minimum per represented triangle, then assigns remaining capacity by diminishing returns. Clustering within each triangle across three poses preserves motion bindings. The budget stays fixed throughout the animation.

Branch particles are recovered from the object-zero foreground and depth of 32 training cameras at frame 253. Cells 52 mm across need at least two distinct views. A measured point near the cell mean becomes the center. Two neighboring samples set the support area without moving that center. The branch’s rigid fit was verified against its evaluated vertices across all 72 poses with maximum residual below 0.003 mm. That residual measures branch motion, not reconstruction accuracy of individual shoots. Particle normals use an estimate from cameras and adjacent bark. This step assumes that the unnumbered foreground belongs to branch growth and that the branch moves rigidly.

The GPU fit uses 192 Cycles images at 896 × 896, six poses and 32 cameras per pose. It projects fixed oriented discs, computes their front-to-back alpha contributions and optimizes six color keys plus gloss gain with Adam. The training renderer approximates WebGL, including its depth bins, footprint filter and directional reflection sampling. The second fit emphasizes bright pixels, protects eye gain, boosts the strongest atlas responses and increases local contrast on solid regions. The RGS4 format and player shader stay unchanged.

## Measurements

WebGL rendered four variants at 12 independent poses and three cameras each, against 576 × 576 Blender Cycles references with 512 samples. Subject PSNR and absolute RGB error use a five-pixel dilation of the silhouette, in 8-bit display space. Detail similarity compares high-frequency luminance by cosine similarity, after subtracting a Gaussian blur with sigma 1.25 pixels. The mask is the reference grayscale above 12 eroded three pixels. A score of 1 means coincident high-frequency patterns up to a positive scale. Interior detail RMS contrast rose from 5.23 to 6.93, versus 8.83 in Blender.

Glint recall counts opaque reference pixels brighter than 220 in luma with a similarly bright rendered pixel within two pixels. Spill counts pixels with any channel above 25 more than three pixels beyond Blender’s alpha mask. It is a proxy for stray pixels and cannot count detached points. Per-region statistics use reference object IDs and alpha above 0.98. Mean absolute RGB error fell from 12.75 to 12.18 on the creature, 11.33 to 10.33 on the eyes, 8.69 to 7.83 on bark and 12.58 to 9.28 on unnumbered foreground.

The selected file is 9,411,441 bytes, up from 7,703,558. The first preview needs 1,479,301 bytes before prefetch. The largest uncached pose dependency set costs 1,136,397 bytes with shared data loaded. Every decoded record at all four levels matched the selected fit's own pre-compression representation for all 72 poses. HTTP seeking, cached layer changes and offline playback were tested in Edge.

## Playback and reproduction

Open the standalone HTML or serve the selected file from the workspace or extracted kit.

```powershell
python research/viewer.py outputs/Detail/protected-32.rigs --port 8837
```

Open http://127.0.0.1:8837/ in a WebGL 2 browser. The portable ZIP contains the player, two clips and comparison data. Reproduction requires the full workspace with the v3 Blender training and test passes, v4 baseline, Node and Puppeteer, and a main Python environment with NumPy, SciPy, Pillow, OpenCV and CUDA PyTorch. The project .venv provides OpenEXR. The training run was tested on an RTX 4090. GPU reductions can vary slightly across runs.

```powershell
.\.venv\Scripts\python.exe research/detail_targets.py
python research/detail_model.py
python research/detail_train.py --plain
python research/detail_train.py
python research/detail_encode.py initial Adaptive protected-32
node tests/surface_browser.cjs --detail
.\.venv\Scripts\python.exe research/surface_score.py --detail v4 initial Adaptive protected-32
node tests/temporal.mjs --detail
python research/detail_study.py --package
node tests/surface_stream.cjs --detail
```

These commands assume a fresh outputs/Detail directory. Encoding uses exclusive creation, so use a separate workspace for a fresh run. The camera and object layout is specific to the supplied creature scene.
