# Recorded RIGS v5 · Stereo and persistent tracks

[Compare the seven exports](../../outputs/Stereo/index.html) · [Orbit the selected clip](../../outputs/Stereo/branch/tracked-36.html) · [Download RGS5](../../outputs/Stereo/branch/tracked-36.rigs) · [Measurements](../../outputs/Stereo/study.json) · [Camera setup](RECORDED-CAPTURE.md)

**Selected export · 384 wide · 200,000 splats · 7.47 MB.** An expanded capture volume recovered more of the branch. This version scored highest in overall image similarity and silhouette overlap, and used fewer bytes than the two other trained 200k grid sizes. Click a detail in the viewer to center all three crops.

## What was measured

The inputs are the [camera pilot's](../../outputs/CameraPilot/take.json) 18 synchronized color videos, 18 foreground masks and calibration. They were simulated from Blender training views at six poses, spaced at 2 fps in the pilot. They represent Blender frames 253, 265, 278, 290, 307 and 323. There is no 24 fps reconstruction or interpolation in these exports.

The reconstruction, tracking and fitting stages had no mesh, object labels, depth, EXR passes or reference images. Evaluation used 14 additional Cycles cameras for the same six poses, giving 84 images at 896 × 896. We rerendered both the pilot and every stereo variant from their actual encoded files in the WebGL player. These evaluation views informed the choice of volume and fit. Physical studio footage and a fresh test scene remain unverified.

| Version | Splats | Size | Subject PSNR ↑ | Absolute RGB error ↓ | Silhouette overlap ↑ |
|---|---:|---:|---:|---:|---:|
| [Original camera pilot](../../outputs/CameraPilot/pilot.html) | 20k | 2.35 MB | 16.75 dB | 25.37 | 68.9% |
| [Stereo, same count and box](../../outputs/Stereo/control-36.html) | 20k | 2.53 MB | 19.18 dB | 17.28 | 78.7% |
| [Stereo before fitting](../../outputs/Stereo/tracked-0.html) | 200k | 6.28 MB | 18.64 dB | 18.35 | 78.1% |
| [256, original box](../../outputs/Stereo/tracked-36.html) | 200k | 7.47 MB | 19.04 dB | 16.98 | 79.1% |
| [512, original box](../../outputs/Stereo/fine/tracked-36.html) | 200k | 7.53 MB | 18.87 dB | 17.77 | 78.3% |
| [512, expanded box](../../outputs/Stereo/wide/tracked-36.html) | 200k | 7.52 MB | 19.27 dB | 16.87 | 84.7% |
| [**384, expanded box**](../../outputs/Stereo/branch/tracked-36.html) | **200k** | **7.47 MB** | **20.03 dB** | **14.72** | **87.7%** |

The 20k control measures the combined benefit of stereo, tracking, changed surface sampling and v5 fitting at the same count. The two 256-cell 200k versions isolate fitting on identical geometry. For the expanded variants we changed the box from 13 × 12 × 13 to 19 × 12 × 17 metres, shifted its center by (2.5, 0, 2) metres, and lowered the minimum camera coverage from nine to six. The 512 wide fit also allowed a wider silhouette margin. The selected fit gains from both increased coverage and the new reconstruction method.

[Scoring](../../research/stereo_score.py) pools RGB errors over the subject plus a five-pixel rim, on black. Overlap is intersection over union using Blender alpha above 0.5 and a rendered channel above 25/255. Spill counts rendered pixels beyond a three-pixel margin. Selected spill fell from 574,217 to 87,236 across the 84 images. The original-box 256 fit had slightly better fine-detail correlation, 0.147 versus 0.139, and less spill, but clipped the branch. Sharp highlights remain difficult. Only 0.19% of opaque Blender pixels above 220/255 luminance had a bright match within two pixels in the selected export. Thin shoots and tendrils sometimes disappear or break into disconnected fragments. The mesh-native v5 study uses different camera views and poses, so its score is not directly comparable.

## How the reconstruction works

1. **Stereo.** [The reconstructor](../../research/video_stereo.py) builds an initial silhouette hull, distributes 20,000 patches over the surface and uses projected depth buffers for visibility. For each patch it tests 35 offsets along the surface normal. Nine texels on each candidate plane are reprojected into up to five cameras. Color and normalized texture differences, field of view, incidence and a depth prior determine the match. Low-confidence patches keep the hull estimate with limited neighbor correction. This local search cannot recover geometry far inside an unobserved cavity.
2. **Track.** [The tracker](../../research/video_tracks.py) follows projected patches through forward and backward pyramidal optical flow. It solves the multiview ray constraints for displacement, downweights inconsistent measurements and propagates nearby compatible motion. Mutual nearest-neighbor assignment in position, normal and color preserves one-to-one correspondence. Distance, orientation and color gates mark failed links as resets. The surface tangent follows each accepted link.
3. **Fit.** [The recorded-input adapter](../../research/video_fit.py) estimates a shared directional reflection atlas from the camera colors. It allocates 6–14 splats per patch from accumulated visible error, then calls [the same v5 optimizer](../../research/v5_train.py) for 36 passes over 108 images. Each pass fits shape, roll, opacity, color and gloss. Video inputs have different initialization and learning rates. Resets stop temporal color regularization. A reused slot still shares static shape and gloss parameters over the short clip.
4. **Stream.** [The encoder](../../research/video_encode.py) stores three support vertices per patch and the RGS5 ellipse records. The selected clip uses 60,000 support vertices. The optional `patchResets` directory holds one base64, low-bit-first bitmap per transition. The first triangle vertex divided by three identifies the patch. [The decoder](../../web/surface.mjs) exposes `trackIds(frame)` as slot ID plus generation × full splat count. Storage IDs remain stable across levels. Each reset increments generation so a consumer can discard old history. A fresh preview uses 1,100,615 bytes and full detail before prefetch uses 5,840,425 bytes.

## Tracking quality and limits

Of 100,000 patch transitions, 83,525 were accepted. Some rely on neighboring motion where two-camera flow could not be established directly. **9,744 of 20,000 patches and 93,513 of 200,000 splats kept one ID throughout**. The most difficult transition was between poses three and four, with 5,018 resets. The 2 fps sampling leaves large motion between frames. Higher-rate synchronized footage is the most useful next input for testing continuity.

The [independent motion check](../../tests/stereo_motion.py) finds the closest of 478,947 Blender mesh samples within 7.5 cm at the start of each transition and compares the sample's known displacement with the decoded splat movement. The median error on 664,553 eligible accepted transitions was 4.10 cm. For the 362,766 of those moving over 10 cm it was 4.31 cm, versus 15.04 cm for predicting zero movement. This is a local proxy for motion accuracy. It excludes resets and distant points, and the sampled mesh omits particle moss. The pilot offers no physical correspondence, so its array positions are only a storage-order baseline.

As a separate geometry check, the median distance from selected patch centers to the nearest sampled Blender surface fell from 2.73 cm on the initial hull to 2.08 cm after stereo refinement. The 90th percentile remained 15.42 cm. [Detailed motion results](../../outputs/Stereo/motion.json) · [Geometry check](../../outputs/Stereo/geometry-check.json) · [Per-step resets](../../outputs/Stereo/branch/tracking.json)

## Reproduce the selected export

Follow the [recording guide](RECORDED-CAPTURE.md) for calibrated camera files and masks. Use an unused output directory per recording and configuration. Training requires Python, NumPy, OpenCV, SciPy, scikit-image, Pillow and CUDA PyTorch. The WebGL bundle is included. To rebuild it from source use Node and `npm run build:rigs`. The selected test used a GeForce RTX 4090.

```powershell
$env:OPENBLAS_NUM_THREADS='1'
$take='outputs/CameraPilot/branch.json'
$dest='outputs/MyStereo'
python research/video_stereo.py $take $dest --grid 384
python research/video_tracks.py $take $dest
python research/video_fit.py $take $dest --epochs 36
python research/video_encode.py --manifest $take --out $dest tracked-36
python research/viewer.py "$dest/tracked-36.rigs" --port 8837
```

Open [local streaming playback](http://127.0.0.1:8837/) or the standalone HTML next to the file. The same command sequence accepts another calibrated manifest with 1–64 aligned frames, covering a short take. Cache and GPU memory grow with resolution, camera count and frame count. Use the same manifest for every stage. `--control` on the fit produces `control-36` with 20,000 splats. The grid override accepts 64, 128, 256, 384 or 512 cells per axis. The optional manifest fields `min_views` and `stereo_margin` control camera coverage and final mask tolerance in pixels.

## Repeat the comparison in the original workspace

Use the original pilot manifest and output directory `outputs/Stereo` for the 256 runs, including the control. Use its `fine` subdirectory for 512. The 512 wide run uses [extended.json](../../outputs/CameraPilot/extended.json) and `wide`. The selected 384 run uses [branch.json](../../outputs/CameraPilot/branch.json) and `branch`. The checks below need the original Blender evaluation assets and Puppeteer with a WebGL 2 browser.

```powershell
python tests/stereo_refs.py
node tests/stereo_render.cjs pilot control-36 tracked-0 tracked-36 fine wide branch
node tests/stereo_decode.mjs pilot control-36 tracked-0 tracked-36 fine/tracked-36 wide/tracked-36 branch/tracked-36
python tests/stereo_motion.py
python research/stereo_score.py
python research/stereo_publish.py
node tests/stereo_dashboard.cjs
```

The [cluster LOD investigation](GS-CLUSTER-LOD.md) describes how a future renderer could skip invisible patches before sorting and invalidate history after a reset.
