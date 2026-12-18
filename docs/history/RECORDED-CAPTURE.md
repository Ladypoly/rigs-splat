# From synchronized camera recordings to RIGS v5

This page covers camera setup and the original silhouette pilot. The [stereo and tracking workflow](STEREO.md) uses the same inputs to train up to 200,000 splats. [Compare both methods with Blender](../../outputs/Stereo/index.html).

[Play the pilot](../../outputs/CameraPilot/pilot.html) · [Example camera manifest](../../outputs/CameraPilot/take.json) · [Reconstruction code](../../research/recorded_capture.py) · [Camera test results](../../outputs/CameraPilot/pilot.capture.json)

This offline importer accepts **fixed, calibrated cameras recording the same moving subject**. It reconstructs a colored surface for each instant using silhouettes. You can play the result from other angles in the RGS5 viewer. It needs no depth pass, mesh, motion capture suit or Blender installation.

[Gracia describes its multiview captures](https://gracia.ai/ego2twin/methodology) as synchronized recordings with persistent geometry. Our first importer reconstructs each frame independently. It preserves the timing of aligned frames, but spatial ordering only approximates motion correspondence. It does not drive camera hardware, synchronize shutters, infer a full performance from one phone, or reproduce Gracia's proprietary reconstruction.

## Recording a usable take

1. Place at least three fixed cameras around a bounded capture area. For a first trial, use as many overlapping angles as available, including elevated views. Keep the whole subject in view. Avoid placing every camera on a line.
2. Lock resolution, focus, exposure, white balance and zoom. Disable digital stabilization and automatic reframing. Use synchronized shutters or timecode where available. Record a visible sync event and verify alignment again at the end. The importer can skip a whole number of frames per camera. It cannot correct fractional timing errors or drift.
3. Calibrate at the recording resolution. Collect pinhole intrinsics and lens distortion for each camera. Supply the camera pose in a common world frame or supply measured landmarks for the pose solver. Keep a few separate landmarks to check calibration.
4. Record constant-rate color video and a matching white-on-black foreground mask video for each camera. Alternatively, record an empty, static background image before the subject enters. The simple difference mask is sensitive to shadows, noise and exposure changes. Prefer clean masks.
5. Use a short segment first. Check the silhouette from all sides and the timing of fast hand or limb motion before processing longer takes.

## Manifest

Copy the [complete 18-camera example](../../outputs/CameraPilot/take.json) and replace its data. Relative file paths resolve from the manifest folder. Use common world coordinates and metres throughout. The example below shows **one camera entry**.

```json
{
  "video": "camera01.mp4",
  "mask": "camera01-mask.mp4",
  "width": 1920,
  "height": 1080,
  "start": 2,
  "K": [[1620,0,959.5],[0,1620,539.5],[0,0,1]],
  "distortion": [0,0,0,0,0],
  "c2w": [[1,0,0,0],[0,0,1,-3],[0,-1,0,1],[0,0,0,1]]
}
```

| Field | Meaning |
|---|---|
| `name`, `fps`, `frames` | Output title, shared recording rate and number of aligned instants. Process 1–240 instants per clip. |
| `center`, `size` | World-space XYZ center and full side lengths of the box to reconstruct. Material outside it is cut off. |
| `grid` | 64, 128 or 256 cells per axis. Use 128 for a first check and 256 for more detail. |
| `splats` | 8–21,845 per frame. Each pilot splat uses three of the available 65,535 support vertices. The separate tree trainer shares vertices across 200,000 splats. |
| `allowed_misses` | Maximum disagreeing masks at a voxel, default 0. Increase cautiously for noisy masks. More tolerance can create stray geometry. |
| `cameras` | List of camera entries. Each uses local files, matching dimensions and the shared frame rate. |
| `start` | Number of frames to skip in this camera's video and mask. Both files must have the same starting instant. |
| `K`, `distortion` | Zero-skew OpenCV pinhole matrix and optional OpenCV distortion coefficients. Pixel centers start at (0,0). Rectify fisheye footage first. |
| `c2w` | Row-major camera-to-world transform. Camera axes are right, down, forward. Invert world-to-camera calibration before supplying it. |
| `landmarks` | Alternative to `c2w`. Provide at least six well-spread, noncoplanar [X,Y,Z,u,v] observations in the original distorted image. The default `max_reprojection_px` is 2 RMS pixels. |
| `mask` or `background` | Choose one. For a background image, `threshold` defaults to 32 out of 255 for the largest channel difference. |

## Run locally

Use a Python environment with NumPy, SciPy, scikit-image and OpenCV. The viewer bundle is included. Choose an unused output name.

```powershell
python research/recorded_capture.py recordings/take.json outputs/Recording/take.rigs
python research/viewer.py outputs/Recording/take.rigs --port 8837
```

Open the matching HTML offline or use [HTTP playback](http://127.0.0.1:8837/). The camera menu recalls camera poses with centered preview framing. Reconstruction uses the supplied calibrated intrinsics. The adjacent `.capture.json` reports surface samples that obtained color directly instead of from a neighboring point.

## What the pilot establishes

The test converted 18 MP4 color streams and 18 foreground masks into six 20,000-splat poses. The videos were synthesized from Blender training poses 0, 12, 25, 37, 54 and 70, spaced uniformly at 2 fps for an input test. This is separate from the 72-frame, 24 fps quality benchmark. The importer read only videos and calibration. Direct color coverage ranged from 89.9% to 95.4%. This measures availability of color samples, not geometric accuracy. Hardware recordings remain untested.

The importer intersects projected masks, extracts a smoothed visual hull, samples its surface and blends visible camera colors. It fills unseen samples from their nearest colored neighbor. Deep concavities can fill in, thin stems can disappear and changing samples can shimmer. The pilot stores round discs, fixed opacity and frame colors in RGS5. The learned shape, opacity, reflection atlas and stable triangle tracking of the Blender route require a separate fit. This is an offline reconstruction prototype for segmented footage.

To regenerate the test in the workspace with the training cache, use the commands below with a fresh pilot output. Browser testing requires Puppeteer and WebGL 2.

```powershell
python tests/camera_pilot.py
python research/recorded_capture.py outputs/CameraPilot/take.json outputs/CameraPilot/pilot.rigs
python tests/recorded_checks.py
node tests/camera_playback.cjs
node tests/v5.mjs
```
