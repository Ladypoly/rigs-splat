# RIGS v4 Adaptive

**[Static GS converter](../guides/GS-IMPORT.md)** · [Format suite](../../outputs/Formats/index.html) · [Haus viewer](../../outputs/RIGS-Haus-Windows.zip) · [Converter and source](../../outputs/RIGS-Static-Tools.zip)

**[RIGS v6 streaming on Quest 2 and PC](../history/UNITY-STREAM.md)** · [Memory and quality](../../outputs/UnityStream/index.html) · [Player kit](../../outputs/RIGS-Stream-Kit.zip) · [Unity source](../../outputs/RIGS-Stream-Project.zip)

**[Native Unity 6.3 renderer for v6](../guides/UNITY6.md)** · [PC stereo and image comparison](../../outputs/UnityV6/native.html) · [Windows demo](../../outputs/RIGS-Unity-Windows.zip) · [Unity project](../../outputs/RIGS-Unity-Project.zip)

**[RIGS v6 hierarchical playback](RIGS6.md)** · [Compare v5, v6 and Blender](../../outputs/V6/index.html) · [Orbit the tree and branch](../../outputs/V6/Perch-v6.html) · [Download the offline kit](../../outputs/RIGS-v6.zip)

V6 selects up to 200,000 visible splats from 384,500 source samples. It includes a separately fitted 50,000-splat tier for mobile and a WebXR prototype. The native streaming player has also been tested in single-pass stereo on Quest 2.

[Recorded stereo comparison](../../outputs/Stereo/index.html) · [Multiview recording and tracking](../history/STEREO.md) · [Cluster LOD feasibility study](../history/GS-CLUSTER-LOD.md)

**New in [RIGS v5](RIGS5.md)** · [Compare v5, v4 and Blender](../../outputs/V5/index.html) · [Orbit the 200k clip](../../outputs/V5/fit-36.html) · [Recorded-camera workflow](../history/RECORDED-CAPTURE.md)

V5 learns elliptical footprints and opacity and moves splats toward areas with higher image error. It reduced average RGB error by 22.4% on the tree creature at the same 200,000-splat limit. The v4 workflow and files below remain available.

[![Tree creature on a mossy branch, rendered in the RIGS WebGL player](../rigs-adaptive.png)](../../outputs/Detail/protected-32.html)

**[Play the animation](../../outputs/Detail/protected-32.html)** · [Compare with Blender](../../outputs/Detail/index.html) · [Download the clip](../../outputs/Detail/protected-32.rigs) · [Open the dashboard](../../Progress.html) · [Unity renderer plan](../history/UNITY-RENDERER-PLAN.md)

RIGS is a format and player we built in this project for **streaming animated Gaussian splats**. The tree creature demonstrates the idea. Orbit around it while it moves, pause on a frame, and watch the reflection cross its eyes as you move the camera. The complete three-second clip fits in **9.41 MB**.

**v4** is the file format. It compresses the animated surface with integer prediction and can reconstruct the encoded poses exactly. **Adaptive** is the way we spent the 200,000-splat budget and trained the appearance. Both the earlier v4 clip and the adaptive clip use the same decoder.

## Try it in a minute

| What you want to do | Where to start |
|---|---|
| Play offline | Open the [standalone HTML](../../outputs/Detail/protected-32.html) in a WebGL 2 browser. The animation is embedded. |
| Load your own RIGS clip | Open the [file player](../../outputs/Detail/Player.html) and drop in a `.rigs` file. |
| Inspect the training result | Open [Adaptive detail](../../outputs/Detail/index.html). Pick a pose and click any image to magnify the same spot in all three views. |
| Explore native Gracia playback | Open the [MINT comparison](../../outputs/MintLight/index.html) to see how another renderer handles the same splats. |
| Take the demo offline | Extract the [portable kit](../../outputs/RIGS-Adaptive-200k.zip) and open `outputs/Detail/protected-32.html`. |

Drag to orbit, scroll to zoom, or select a calibrated camera. Scrub the timeline to pause. **Auto detail** starts at 25,000 splats and adds three more layers. Try switching from Preview to Full while looking at the branch.

The media links above point into this workspace’s generated `outputs/` directory. A source-only checkout needs the corresponding assets. The standalone player does not require Blender, Python, Node or a Gracia installation.

## How it works

The source is the supplied `tree_creature_v2.blend`, including `branch_01_GEO`, on Blender frames 253–324. We use both the evaluated mesh and calibrated Cycles renders. The mesh tells us where the surface moves. The images tell us how it looks from each direction.

| Stage | What happens | Implementation |
|---|---|---|
| Capture | Record stable mesh topology, camera transforms, depth, normals and appearance passes. | [Blender capture](../../research/surface_capture.py) |
| Allocate | Rank visible triangles by contrast, curvature and camera coverage. Cluster samples within their own triangles across poses. | [Adaptive placement](../../research/detail_model.py) |
| Track | Store each splat’s triangle and its weights on the three corners. Reconstruct its center and normal as the triangle moves. | [Surface model](../../research/surface_model.py) |
| Fit | Optimize six color keys and gloss through the projected Gaussian footprints over 192 training images. The chosen fit uses 32 passes. | [GPU fitting](../../research/detail_train.py) |
| Encode | Store the splats once, then compress the supporting surface’s movement across 72 poses. | [Surface encoder](../../research/surface_codec.py) · [Temporal encoder](../../research/temporal.py) |
| Play | Fetch the required ranges, reconstruct surface-aligned discs, sort by depth and composite them with view-dependent lighting. | [Decoder](../../web/rigs.mjs) · [WebGL renderer](../../web/display.js) |

### Where the 200,000 splats go

| Surface | Splats | Share |
|---|---:|---:|
| Creature, eyes and fine features | 144,776 | 72.39% |
| Branch and bark | 39,724 | 19.86% |
| Moss and shoots | 15,500 | 7.75% |
| **Total** | **200,000** | **100%** |

The 58,021 supporting vertices never draw as additional splats. All four levels of detail share the same persistent IDs. The moss and shoots come from foreground depth samples supported by at least two training views. They follow the branch’s measured rigid motion.

### Why the reflections move

Each splat carries a material index and a gloss gain. The player reflects the current viewing direction around the animated surface normal and samples an embedded lighting atlas. Six materials and five incidence angles per material give 30 maps. Orbiting changes the lookup even when the timeline is paused.

The lighting reproduces the captured studio. A new light placed in another engine will require a separate relighting model.

## Stream it locally

From the project directory, start the included Python server.

```powershell
python research/viewer.py outputs/Detail/protected-32.rigs --port 8837
```

[Open the stream](http://127.0.0.1:8837/) or [hold the 25k preview](http://127.0.0.1:8837/?level=1). The player requests byte ranges over HTTP. A deployment server must support `206 Partial Content` and return the correct `Content-Range`. The browser’s network panel shows which blocks arrive as you refine or seek.

| Measured payload | Size |
|---|---:|
| First pose at 25k, before prefetch | 1.48 MB |
| First pose at 200k, before prefetch | 4.63 MB |
| Largest uncached pose jump with shared data loaded | 1.14 MB |
| Entire animation at 24 source fps | 9.41 MB |

The file starts with `RGS4` and a checksummed directory. The next blocks hold the lighting atlas, four progressive splat layers, a motion prediction tree and one compressed pose block per frame. Poses 0, 24, 48 and 71 decode independently. Other poses interpolate between nearby decoded endpoints and add exact integer corrections. A cold seek can require up to seven pose blocks. This trades more work on a random jump for a smaller stream during playback.

See the [v4 format notes](RIGS4.md) for the byte layout and the [adaptive measurements](../../outputs/Detail/study.json) for this clip. The original v4 benchmark in the format notes uses the earlier 7.70 MB fit.

## What changed visually

The same WebGL player rendered each variant at 12 poses and three cameras. We scored the 36 images against Blender Cycles at 576 × 576 pixels. Higher PSNR and highlight recovery are better. Lower RGB error is better.

| Fit | Size | Subject PSNR | Mean RGB error / 255 | Highlight recovery |
|---|---:|---:|---:|---:|
| Original v4 | 7.70 MB | 21.45 dB | 11.39 | 44.2% |
| Adaptive, 24 passes | 9.36 MB | **23.12 dB** | **9.69** | 11.4% |
| **Adaptive, 32 passes** | **9.41 MB** | **22.74 dB** | **10.06** | **53.0%** |

The 24-pass fit minimizes average error but dulls the eye glints. We chose the 32-pass fit for its reflections and surface contrast. It reduces mean RGB error by 11.7% relative to original v4. The thin shoots can still look dotted up close, and some fine skin texture remains softer than Blender. These results cover one scene. The comparison images guided model selection.

## Choosing a playback path

**RIGS** keeps this clip at 9.41 MB. The WebGL reference player supports progressive refinement and reproduces the fitted studio highlights. The [Unity playback plan](../history/UNITY-RENDERER-PLAN.md) proposes reconstructing the splats on the GPU from the moving support vertices. The existing [Unity component](../../research/unity/SplatRig.cs) handles camera capture only.

**MINT** gives us a path into the [Gracia Unity package](https://marketplace.unity.com/packages/sdk/gracia-3dgs-4dgs-885433), which already offers Timeline, scene depth, streaming and XR. Our 122.26 MB export stores explicit rotations and uses spherical harmonics for directional color. In Gracia’s Python player it scored 24.21 dB against Blender, ahead of the WebGL RIGS result of 22.74 dB. RIGS retained more sharp highlights, recovering 53% versus 16%. Unity playback of this file still needs testing. [See the measured tradeoffs](../history/MINT-LIGHT.md).

## Build and extend

- [PLY, SOG and other formats](../guides/GS-IMPORT.md) describes the proposed import and conversion paths. Direct import is planned.
- [Material experiments](../../outputs/Detail/materials.html) compares four combinations of the existing fits on the same 200,000 splats.

- [Recreate the adaptive experiment](../history/DETAIL.md) covers training assets, dependencies, commands and known limitations. The current particle and material rules are specific to the creature scene.
- [Camera capture guide](../history/CAPTURE.md) covers Blender rigs, Unity capture and the earlier independent-frame pipeline. Porting the adaptive workflow to a new scene also needs stable mesh correspondence or another motion model.
- [Surface lighting study](RIGS3.md) explains the fitted maps and why even synthetic captures can produce stray splats.
- [Unity renderer plan](../history/UNITY-RENDERER-PLAN.md) covers streaming, GPU reconstruction, rendering, profiling and acceptance tests.

To rebuild just the RIGS reference player and repeat the decoder checks in a workspace with the study assets, use Node 22 and Python.

```powershell
npm ci
npm run build:rigs
python research/viewer.py outputs/Detail/protected-32.rigs --offline outputs/Detail/protected-32.html
node tests/temporal.mjs --detail
```

The parity check compares all 72 poses at four detail levels with their own pre-compression representation. This verifies the codec. The separate Blender comparison measures how faithfully the splats represent the scene.
