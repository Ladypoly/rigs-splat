# Splat Capture · Camera rigs and earlier experiments

[Back to RIGS v4 Adaptive](../../README.md) · [Unity renderer plan](UNITY-RENDERER-PLAN.md)

The Nautilus instructions below describe the earlier independent-frame 4DGS pipeline. The tree creature uses the [surface-based adaptive workflow](DETAIL.md).

**Close orbit and local MINT playback** · [Fixed player](../../outputs/Detail/protected-32.html) · [Before and after](../../outputs/MintStudy/index.html) · [Experimental MINT](../../outputs/MintStudy/Perch-200k.mint) · [Investigation](MINT-SUPPLIED.md)

**Adaptive detail · RIGS v4 at 200,000 splats** · [Orbit the creature and branch](../../outputs/Detail/protected-32.html) · [Compare against v4 and Blender](../../outputs/Detail/index.html) · [Method and measurements](DETAIL.md) · [Portable kit](../../outputs/RIGS-Adaptive-200k.zip)

**RIGS v4 · Lossless temporal compression** · [Play the 200k clip](../../outputs/Temporal/Perch-v4.html) · [Compare v3, v4 and Blender](../../outputs/Temporal/index.html) · [Format and measurements](../formats/RIGS4.md) · [Portable kit](../../outputs/RIGS-v4-200k.zip)

**RIGS v3 · 200,000 splats** · [Orbit the creature and branch](../../outputs/SurfaceStudy/Perch-200k.html) · [Compare v2, v3 and Blender](../../outputs/SurfaceStudy/index.html) · [Training and evaluation](../formats/RIGS3.md) · [Portable study](../../outputs/RIGS-v3-200k.zip)

**Progressive RIGS v2** · [Compare three clips with v1](../../outputs/Progressive/index.html) · [Open the player](../../outputs/Progressive/Player.html) · [Wire format and benchmark](../formats/RIGS2.md) · [Portable kit](../../outputs/RIGS-v2.zip)

**RIGS v1** is our independent, seekable rigid-splat format. [Play the robot](../../outputs/Robot-RIGS.html), [open a local file](../../outputs/RIGS-player.html), [download the local kit](../../outputs/RIGS-v1.zip) or [read the specification and measurements](../formats/RIGS.md).

**Earlier MINT input investigation** · [Input test and downloads](../../MINT-test.html) · [Public source findings and reproduction](MINT-PUBLIC.md). The robot camera and tracked PLY packages are ready for encoder evaluation.

**Persistent tracking is now available.** See the [robot and rigid-body study](TRACKING.md), [interactive robot](../../outputs/Whirlwind.html) and [synchronized comparison](../../outputs/RobotComparison/index.html). The original independent-frame workflow follows below.

Open **Progress.html** in Edge or Chrome for the local demos and status. Drag to orbit, scroll to zoom, select a camera, or pause and scrub. The status panel polls every four seconds while visible. A background browser may throttle updates.

## What works

| Artifact | Purpose |
| --- | --- |
| [Studio.blend](../../outputs/Studio.blend) | Editable animated submarine with 14 calibrated cameras and a common origin |
| [Nautilus.html](../../outputs/Nautilus.html) | Standalone offline player with the actual 4DGS data embedded |
| [scene.4dgs](../../outputs/Studio/scene.4dgs) | Indexed, compressed open-format animation for range requests |
| [Gracia.mp4](../../outputs/Gracia.mp4) | Gracia Python SDK renders of our PLYs, one static scene per frame |
| [Studio/ply](../../outputs/Studio/ply) | Binary standard Gaussian PLY sequence in the working directory |
| [Studio/multivideo](../../outputs/Studio/multivideo) | Synchronized MP4s, reference PNGs, calibrated COLMAP text poses and rig metadata |
| [SplatRig.cs](../../research/unity/SplatRig.cs) | Unity 6 URP component for a project or a game with an authorized extension point |
| [MINT research](MINT.md) | Observations, primary sources, limits and a vendor test request |

The starter ZIP includes the player, scene, video, handoff, scripts and both calibrated rigs. Rebuild the intermediate EXRs and PLYs with the demo commands below. The working directory already has the complete 448 EXRs in `outputs/NautilusCapture`.

## Measured result

Blender 5.3, Cycles, 24 samples, 14 views at 384 × 384, 32 frames at 16 fps. The independent frames have about 53,000 splats each. The 115,379,700-byte PLY sequence became 9,973,405 bytes with the reference encoder. At 2 seconds that averages **39.9 Mbit/s**, before HTTP overhead, with no audio. The index reports 307,190 to 315,605 bytes of chunk data per frame, plus initial index access. This is a localhost experiment. WAN smoothness and headset performance remain unmeasured.

All 14 streams passed FFprobe checks. The plane regression measured less than 0.000001 m of axial error. An interchange test recovered the same geometry for 9,216 pixels. The validator accepted the open file. Edge played, paused, sought to the last frame and selected a camera over HTTP and offline. The Unity script compiled against 6000.3.21f1. Unity Play Mode, the Gracia Unity package and Gracia cloud processing have not been tested.

## Repeat the demo on Windows

Run PowerShell from this folder. Blender uses its bundled Python. The rest uses Python 3.12 x64, NumPy, OpenEXR, Pillow, fourdgs and the Windows Gracia Vulkan wheel. Have FFmpeg and FFprobe on PATH for video export and checks. The existing project environment is ready. For a fresh install run these once.

~~~powershell
uv venv --python 3.12 .venv
uv pip install --system-certs -r requirements.txt
~~~

Use new output folder names for each take. The CLI refuses to mix frames. The optional dashboard writes local status to `progress-data.js`. Keep one writer active at a time.

~~~powershell
$blender = 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe'
$py = '.\.venv\Scripts\python.exe'
& $blender -b --factory-startup --python-exit-code 1 -P research/rig_capture.py -- --demo --rig research/rig.json --count 32 --samples 24 --save outputs/New.blend --out outputs/NewCapture --dashboard
& $py research/reconstruct.py outputs/NewCapture outputs/New --voxel 0.015 --movies --dashboard
.\.venv\Scripts\fourdgs.exe validate outputs/New/scene.4dgs
& $py gracia_preview.py outputs/New
& $py research/viewer.py outputs/New --offline outputs/New.html
& $py research/viewer.py outputs/New
~~~

The last command serves [the player](http://127.0.0.1:8794/) on loopback until Ctrl+C. To stream the existing demo use `python research/viewer.py outputs/Studio`. The player requests the file header, index and chunks via HTTP 206. The offline HTML contains the entire file. The player handles the centered pinhole, degree-zero, independent-frame and rigid-track outputs here. It samples at each frame midpoint. General temporal models, audio and SH lighting need additional player work.

## Capture a different Blender scene

1. Install [rig_capture.py](../../research/rig_capture.py) using Preferences → Add-ons → Install from Disk, then enable Splat Capture. Alternatively run that file once in Blender's Text Editor.
2. Open the 3D View sidebar with N. Under Splats, import [rig.json](../../research/rig.json) for the tabletop rig or [stage60.json](../../research/stage60.json) for 60 views around a standing subject. These are presets in Blender units. The importer adds a named collection, lens and parented cameras. Move or rotate **Splat origin** and leave it fixed throughout the take. Edit the JSON to change the bounds or lens. The generated calibration records actual camera transforms.
3. Isolate the subject on the active view layer. A spherical crop removes distant points after capture, but an occluding foreground object still blocks the subject. Bake simulations. Use one eye, centered perspective and a static lens. Remove camera cuts. Keep the subject inside the crop and all intended fields of view.
4. Set FPS and frame range. Select Splat origin, choose **Capture selected rig to folder**, and use an empty folder. This is a blocking offline render. Try one or two frames first. Prefer a separate Blender process for long captures. Reuse the reconstruction and viewing commands above with that folder.

For background capture in a scene without an existing rig, use the following command. The source blend is left on disk unchanged.

~~~powershell
& $blender -b 'D:\Shots\MyScene.blend' --python-exit-code 1 -P research/rig_capture.py -- --rig research/stage60.json --start 1 --count 2 --samples 8 --out outputs/Shot --dashboard
~~~

To export calibration only, append `--layout-only` and choose a new output folder. The generated [14-view](../../outputs/Studio/multivideo/rig.json) and [60-view](../../outputs/Stage60/rig.json) layouts can be used without Blender in the destination engine. The 60-view preset was instantiated and exported, with no full render benchmark.

## Unity 6 and other hosts

Copy [Unity/SplatRig.cs](../../research/unity/SplatRig.cs) and one **expanded** rig.json into Assets. Attach the component to a stationary unit-scale GameObject, assign the JSON TextAsset, select subject layers and enable Capture On Start. The script creates disabled cameras at runtime and submits all views within one LateUpdate per simulation tick. It temporarily sets Time.captureDeltaTime. It writes under Application.persistentDataPath/Splats and logs the take directory. Reconstruct the output with the same Python command. Keep unrelated cameras, scripts and UI off the selected layers. Test one short take before relying on it.

The Unity depth path uses CPU raycasts. Opaque surfaces need accurate non-trigger colliders on the selected layers. Animated skins need refreshed geometry, and primitive proxy colliders produce errors. Shader displacement, hair, transparency, particles, cutouts, reflections and LOD changes can mismatch. RGB-only mode skips the raycasts and produces PNGs for a separate multiview trainer. It cannot run the local depth fusion. For production, use an engine-native linear depth and world-normal render pass with asynchronous GPU readback and buffered disk writes. The component uses [Unity URP render requests](https://docs.unity3d.com/6000.0/Documentation/Manual/urp/User-Render-Requests.html). It does not patch other processes.

For another application, implement this contract in a plugin, replay tool or source build.

- Read expanded `rig.json`. The rig-local world uses metres, right-handed Z-up. The four camera-to-world rows map Blender local X right, Y up, negative Z forward. The alternate COLMAP world-to-camera quaternion is scalar first, with X right, Y down, Z forward. Unity uses (x,z,y). Time is zero-based frame number divided by fps.
- Advance simulation once per frame, then draw all cameras at that same instant. Lock exposure, LOD and random seeds. Disable TAA jitter, motion blur, DOF, UI and dynamic resolution. Write the unchanged calibration alongside the camera folders. Update count and fps to match the actual export.
- For each view provide `cam-000/000000.png` in display RGB and `cam-000/000000.f32` with four little-endian float32s per pixel, top row first. Store positive axial depth in metres, then XYZ unit normal in the rig's Z-up space. Set depth to zero for a miss. Convert device depth and reversed Z to linear camera Z first. Write a file named `complete` with the frame count only when every pair exists. The Blender path uses multipart linear EXR instead.
- Pixel centres are (x+0.5,y+0.5). Recover camera position samples as ((x+0.5−cx)Z/fx, (cy−y−0.5)Z/fy, −Z). Transform to world, reject grazing samples, fuse by voxel, fit oriented Gaussian discs and encode display color as the DC term. A tilted plane and asymmetric subject catch axis and depth errors.

## Where quality can improve

Direct RGB-D fusion avoids pose solving and training. It approximates opaque surfaces with fixed visual appearance. Independent voxel grids give no persistent identity. Thin details may flicker or disappear. The script zeroes false velocity matches between equal-size frames. For game assets, surface IDs, triangle barycentrics, skinning weights and motion vectors allow a persistent splat set. Separate static backgrounds from moving objects and use keyframes plus motion for delivery. For RGB-only sources, use calibrated multiview optimization and temporal regularization. Validate quality against held-out cameras, silhouettes and adjacent frames. Choose a target device, bandwidth, frame rate, clip duration, audio clock and latency budget before scaling. The reference encoder assembles the whole take in RAM. Segment long recordings into short takes first.

## Tests and viewer build

Run `& $blender -b --factory-startup --python-exit-code 1 -P tests/plane.py -- outputs/plane` once if the plane fixture is missing. Run `& $py tests/check.py` against the working demo and fixture. The optional Edge test requires Puppeteer, PUPPETEER_EXECUTABLE_PATH and a running demo server on port 8794. Run `node tests/player.cjs`. For delivered MINT content, `& $py gracia_preview.py outputs/Studio --mint path/to/clip.mint` samples the supplied file using the demo's output frame count.

The bundled player works without Node. Its decoder comes from the Apache-2.0 [Avala 4DGS SDK](https://github.com/avala-ai/4dgs/tree/58261645e2df88fc7592790df2d0a06cdec5b9ef/typescript). See [license](../../web/LICENSE-4dgs.txt) and [notice](../../web/NOTICE-4dgs.txt). To rebuild in a fresh checkout, place that revision at `.research/format`, run `npm ci`, then `npm run build`. The npm decoder packages checked during development contained placeholders. Rebuild the standalone HTML after changing the bundle.
