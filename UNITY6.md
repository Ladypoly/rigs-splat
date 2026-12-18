# RIGS v6 for Unity

The demo renders the animated tree creature, its perch and the branch growth in Unity 6000.3.21f1 with URP 17.3.0. It uses C#, compute shaders and a transparent indirect draw. The full clip has 384,500 source splats, 72 poses and a 24 fps animation clock.

**PC verification is complete.** The project targets Quest 2 and newer through OpenXR 1.17.1. No Android build, headset session, mobile GPU timing or thermal test was performed.

## Run the sample

For Windows, extract the entire demo archive and run `Perch.exe` alongside its data folder. For Unity, open the project folder containing `Assets`, `Packages` and `ProjectSettings` in Unity Hub. Open `Assets/Sample/TreeCreature.unity` and press Play. The clip decodes on a worker before the first image appears.

| Control | Action |
|---|---|
| Drag with left mouse | Orbit |
| Scroll wheel | Zoom |
| Space | Pause or resume |
| Left and right arrows | Pause and step by one pose |
| 1 / 2 / 3 / 4 | Set the visible cap to 25k / 50k / 100k / 200k |
| R | Reset the camera |

The sample starts at 50k. For a desktop close-up press 4 and move in. The renderer can spend fewer slots when clusters leave the view. A complete cluster replaces its lower level only when the replacement fits.

## Use it in another URP project

> The player is now a package, and its [README](RigsPlayer/README.md) has the current steps. The steps below describe the first version.

1. Copy the `Assets/RigsV6/Runtime` folder with its Unity metadata. Use Unity 6.3 and URP 17.3 with Render Graph enabled.
2. Add **Rigs Feature** to the Universal Renderer Data used by the camera. The sample asset is `Assets/Sample/PerchRenderer.asset`.
3. Add **Rigs Player** to a GameObject. Assign the clip, `Select.compute` and `Splat.shader` in its inspector. The sample `Perch-v6.bytes` is the unmodified binary RGS6 clip with Unity's TextAsset extension.
4. Use a uniform positive scale. The sample uses 0.1. The transform origin is the clip centre. The renderer maps the source Z axis to Unity Y.
5. The public controls are `playing`, `frame`, `speed`, `visibleBudget`, `Ready` and `FrameCount`. To change the clip or dense residency, disable the component, assign the new values and enable it again.

The runtime currently supports the v6 surface profile with six color keys, 64 proxies per cluster, 16 clusters per page, the 30 × 96 × 192 appearance atlas and the fitted mobile tier. It reads a local asset and preloads the pose sequence. There is no network page scheduler in this Unity version. The web player still supports byte-range delivery.

## GPU pipeline

- The decoder checks header CRC, block sizes, Adler checksums and binding indices, restores predicted colors and reconstructs the integer pose hierarchy. During playback a pose change uploads 58,021 eight-byte vertex records and 3,125 pairs of bounds vectors, about 564 kB. Camera motion can reuse that data.
- The GPU tests all terminal cluster bounds against the union of the eye frusta. It bins radius in screen pixels and accounts for the cost of each level. A prefix scan selects whole upgrades in stable cluster order. This implementation scans terminal clusters in parallel instead of traversing the web player's CPU tree.
- The next dispatch reconstructs only chosen Gaussians, including anisotropic tangent axes, opacity, normal thickness, light response and interpolated colors. Three stable radix passes sort 13-bit depth keys using the mean eye direction. The sorted buffer and instance count stay on the GPU. Only the verification scripts read them back.
- The URP pass blends premultiplied splats before transparents and tests against opaque depth. The stereo instancing path doubles the physical instance count in the indirect arguments and routes alternating instances to the two target slices. Hardware multiview uses one instance per splat. Both eyes use the same selection and order, with independent projections and reflection directions. The cap counts unique selected splats per player and camera. Each eye still incurs rasterization and blending costs.

The Android profile uses Vulkan, ARM64, IL2CPP, OpenXR Single Pass Instanced and Meta Quest Support. The sample configures the OpenXR loader for Android only. On Android the runtime clamps to 50k, retains the regular proxy hierarchy and the separately fitted 50k tier, and skips decompression and GPU storage for the dense children. The compressed TextAsset still includes those pages. The 25k setting is available if 50k costs too much. A 50k selection with two eyes can issue 100k physical instances in one draw.

## PC evidence

Testing used an RTX 4090. Editor tests used two synthetic eye transforms and a two-slice render target. They exercised the stereo instancing shader and indirect command without a headset. The single-eye controls kept the same stereo selection and order and changed the drawing matrix.

| Check | Result |
|---|---|
| Native pose decoder | SHA-256 matched the WebGL decoder for all 72 poses |
| D3D11 and desktop Vulkan | 72 poses × four budgets × two APIs, 576 draws checked |
| Visibility and ordering | All prefix offsets, draw caps, ID permutations and sorted keys passed |
| Stereo slices vs independent eye draws | Exact on Vulkan, at most 1/255 difference per channel on D3D11 |
| Standalone Windows URP player | Both 50k and 200k ran through 72 poses with valid captured frames |
| Image validation | 216 D3D11 captures against 108 Cycles views at 576 × 576 |

| PSNR against Blender | 1× | 2× | 4× |
|---|---:|---:|---:|
| Unity mobile, 50k | 24.46 | 23.38 | 22.95 |
| WebGL mobile, 50k | 24.46 | 23.39 | 22.95 |
| Unity quality, 200k | 24.25 | 24.16 | 24.50 |
| WebGL quality, 200k | 24.25 | 24.18 | 24.63 |

Higher dB means a closer match. Each value pools RGB error across the Cycles silhouette plus a five-pixel border in 36 matched images. The Unity cut uses quantized priority and cluster-local ordering, so some close views differ from the web renderer. The tests cover one animated object and perspective cameras. Multiple players each receive their own budget and depth sort. Overlapping translucent objects can exhibit ordering artifacts. Smooth cross-fades, hardware multiview behavior, XR head tracking and sustained device frame rate still need headset validation.

## Reproduce the tests

In the source workspace use the Unity editor with `-batchmode -quit -force-d3d11 -projectPath <absolute project path> -executeMethod RigsV6.Editor.Checks.Sweep`. Keep graphics enabled. Repeat with `-force-vulkan` for the desktop Vulkan sweep. The tests write to `../outputs/UnityV6` relative to the project. Run `node tests/unity_v6.mjs` to validate the pose hashes and use `unity_score.py` in the OpenEXR environment to score the captures. The reference images and training data are in the development workspace.

The editor entry point `RigsV6.Editor.Checks.BuildPC` builds Windows x64. With a writable build folder, `Perch.exe -batchmode -force-d3d11 -rigsTest` runs the two-budget packaged test and writes screenshots beside the executable. The regular player has no verification readbacks.

Unity references for [single-pass stereo](https://docs.unity3d.com/6000.0/Documentation/Manual/SinglePassInstancing.html) and [indirect procedural draws](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Rendering.CommandBuffer.DrawProceduralIndirect.html).
