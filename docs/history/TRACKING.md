# Persistent splat tracking

[Dashboard](../../Progress.html) · [Robot viewer](../../outputs/Whirlwind.html) · [Robot comparison](../../outputs/RobotComparison/index.html) · [Nautilus comparison](../../outputs/Comparison/index.html) · [Packed Blender scene](../../outputs/Whirlwind.blend)

## Reap the Whirlwind

The uploaded FBX has one skinned mesh with 87,929 vertices and a 70-bone armature. The action spans frames 1–148 at 25 fps (5.92 seconds). The robot study uses Blender Cycles at 448 × 448 with 14 reconstruction cameras and three independent evaluation cameras. All 2,072 training and 444 reference renders completed. The Blender scene uses the supplied base colors, roughness, metallic, emission and hologram texture where present. It uses new studio lighting. Unused maps, including DirectX normals, cavity and clearcoat, are omitted. The reference is this imported scene. It does not measure fidelity to another engine's original shaders.

| Variant | Mean visible splats | File bytes | Full PSNR ↑ | Subject PSNR ↑ | RGB MAE ↓ | Temporal MAE ↓ |
|---|---:|---:|---:|---:|---:|---:|
| [Independent](../../outputs/RobotOriginal/scene.4dgs) | 60,771.5 | 59,671,865 | 27.75 | 17.23 | 20.33 | 11.28 |
| [Tracked, matched](../../outputs/Matched/scene.4dgs) | 60,749 | 1,468,743 | 28.16 | 17.64 | 19.64 | 9.18 |
| [Tracked, full](../../outputs/Whirlwind/scene.4dgs) | 95,646 | 1,742,351 | 28.21 | 17.69 | 19.39 | 9.24 |

**Recommendation** — use the matched variant as the starting point for this robot. It cuts bytes by 97.54%, increases full-frame PSNR by 0.41 dB and lowers motion-compensated error by 18.64%. Full density adds 0.05 dB at around 57% more splats. Similar counts do not guarantee equal GPU time. Both tracked variants improve the measured spatial and temporal scores on all three views. [Per-view data](../../outputs/RobotComparison/results.json) and [video](../../outputs/RobotComparison.mp4) are included. The video shows the full-density version.

The baseline re-fuses every frame at 45 mm. Tracking groups triangles by predominant skin weight and divides blended areas into approximate weight bands. A least-squares rigid transform is fitted from evaluated Blender vertices per region per frame with a reflection correction. Each captured pixel's material index identifies its region. The inverse pose maps positions and normals from 15 training poses (zero-based 0, 10, …, 140) to the first pose. Fusing within each region gives persistent discs including surfaces revealed later. The full model uses 45 mm and the matched model uses about 57.21 mm, picked from the count alone. Both use a tighter Gaussian footprint than the original. The robot test compares complete pipelines, including these changes.

There are 102 moving regions. Their transforms approximate blended skinning. The RMS vertex fit error across region memberships is about 9.9 mm, with a worst local error about 40 cm. Vertices on boundaries can count in several regions. Foot seams, rapidly bending joints, thin parts and partially transparent holograms can break up. Lighting and highlights are baked, so view-dependent reflections will not follow the viewer. This approach assumes fixed topology, no spawning or deletion, and direct access to evaluated mesh data. A Unity runtime bone and skin export path is still needed for equivalent game captures.

## Nautilus control

| Variant | File bytes | Full PSNR ↑ | RGB MAE ↓ | Temporal MAE ↓ |
|---|---:|---:|---:|---:|
| Original | 9,973,405 | 23.92 | 17.26 | 6.58 |
| Tracking alone | 388,485 | 23.59 | 19.74 | 6.15 |
| Refined tracking | 380,542 | 24.75 | 16.92 | 5.75 |

For 32 frames at 16 fps, two exact motion groups carry 53,110 splats. The base experiment uses the original voxel spacing and footprint, capturing one reference frame with an object index. Tracking alone loses 0.32 dB. The refined variant estimates stable color from eight moments in the training set with depth and normal rejection, and tightens the disc footprint. These refinements followed inspection of the first comparison. The views were excluded from fusion but reused to evaluate the revisions. [Per-view data](../../outputs/Comparison/results.json).

## Measurement and playback

Both paths use the same open fourdgs 0.7.0 encoder. The tracked file stores a single persistent array with stable source indices, motion membership, infinite temporal width, exact validity window and sampled object tracks. Each pose rotates the splat center and its orientation. The tests verify ID completeness and pose application against independent matrix multiplication. This verifies the encoded transformations separately from the approximation of skinned surfaces.

For quality, each decoded sample at the frame midpoint is re-expressed as standard PLY and rendered by the Gracia Python SDK at the calibrated pose. The subject region is Blender alpha above 0.01 dilated by five pixels. PSNR in dB uses pooled RGB squared error on black. RGB MAE is the mean absolute subject error in 8-bit levels. Temporal MAE is the change in signed RGB error after warping the next frame to the same surface with bilinear sampling. The comparison rejects uncertain visibility, opacity, depth mismatch over 25 mm and different region IDs. It uses fitted motion for the robot, so this is a stability proxy with a shared motion model. It covers 1,399,774 matched pixel pairs for the robot and 1,774,576 for Nautilus. It is not a perceptual benchmark.

Sizes include geometry, IDs, table, tracks and index. They exclude the HTML viewer, captures, MP4 and diagnostic PLY files. The matched file averages 1.98 Mbit/s over this clip. HTTP range playback fetches all shared geometry and tracks before displaying the first frame. Subsequent seeks reuse the data. The original starts with a smaller chunk. Long live streams need time segmentation. No Gracia MINT output or native Unity tracking playback is claimed.

## Reproduce

Use the Python environment in [README](../../README.md) with Blender 5.3. Commands below assume a fresh output directory and PowerShell at the project root. Keep the existing results by working from a separate checkout or using fresh folder names. Unpack the supplied archive under `outputs/RobotAssets` with `source` and `textures` as siblings. Omit `--optix` for CPU rendering.

~~~powershell
$blender = 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe'
$py = '.\.venv\Scripts\python.exe'
& $blender -b --factory-startup --python-exit-code 1 -P research/robot_capture.py -- outputs/RobotAssets outputs/RobotMotion --optix --samples 24 --size 448
& $py research/robot_baseline.py outputs/RobotMotion/train outputs/RobotOriginal
$poses = 0,10,20,30,40,50,60,70,80,90,100,110,120,130,140
& $py research/tracking.py outputs/RobotMotion outputs/Whirlwind --voxel .045 --poses $poses --dashboard
& $py research/tracking.py outputs/RobotMotion outputs/Matched --voxel .045 --poses $poses --budget 60772 --dashboard
& $py compare.py outputs/RobotMotion outputs/RobotComparison outputs/RobotOriginal outputs/Whirlwind outputs/Matched --dashboard
& $py research/viewer.py outputs/Whirlwind --offline outputs/Whirlwind.html
& $py research/viewer.py outputs/Matched --offline outputs/Matched.html
~~~

For rigid Blender projects with a single Splat origin, export tracked groups in a separate process. The demonstration uses the original Studio.blend. Refinement requires the matching 32-frame calibration and EXRs.

~~~powershell
& $blender -b outputs/Studio.blend --python-exit-code 1 -P research/motion_capture.py -- outputs/Motion --holdouts --dashboard
& $py research/tracking.py outputs/Motion outputs/Tracked --ply --dashboard
& $py research/tracking.py outputs/Motion outputs/Refined --refine-from outputs/NautilusCapture --ply --dashboard
& $py compare.py outputs/Motion outputs/Comparison outputs/Studio outputs/Tracked outputs/Refined --dashboard
& $py comparison_page.py
& $py tests/tracking.py
~~~

For HTTP playback run `python research/viewer.py outputs/Matched` and open [localhost](http://127.0.0.1:8794/). Run `node tests/stream.cjs --robot` with Puppeteer available and PUPPETEER_EXECUTABLE_PATH pointing to Edge. The synchronized comparisons use PNG sequences next to their HTML. Keep their folders intact. Use the single-file interactive HTMLs for portable playback. The archive excludes large intermediate EXRs, PLY sequences and original source FBX. Regenerate those from the supplied source and commands as needed.
