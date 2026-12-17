# RIGS Splat

A Unity renderer and capture toolkit for animated Gaussian splats and large static scans. RIGS v6 streams geometry in pages so a scene can hold millions of splats while each frame draws a smaller selection.

[Unity runtime](RigsUnity/Assets/RigsV6/Runtime) · [Church Smooth results](QUEST-SMOOTH.md) · [Static converter](gs_import/convert.py) · [Animated v6](RIGS6.md) · [v4 Adaptive](RIGS4-ADAPTIVE.md)

## Run a scene on PC

Use Unity **6000.3.21f1** with a compute-capable GPU. The tested configuration uses Windows and Direct3D 11. Unity resolves the URP, OpenXR and XR Hands dependencies from the package manifest.

1. From the repository root, generate a small courtyard with a patterned floor and three walls.

   ```sh
   python -m pip install numpy
   python gs_import/demo_scene.py
   ```

2. Open **RigsUnity** in Unity Hub. Let the initial import finish.
3. Choose **RIGS → Play Quest 2 simulator**. The Game view starts in **Smooth**. When the Church archive is absent, the Church presets use the generated courtyard.
4. Switch between **Smooth** and **Church Near** without moving the camera. Look at transitions across the walls as you walk and turn.

| Control | Action |
| --- | --- |
| Mouse drag / wheel | Look around / adjust field of view |
| W A S D / Q E | Move horizontally / lower or raise the camera |
| Left Shift / R | Move faster / return to the start |
| Tab / H | Toggle stereo view / hide the controls |

The simulator renders both eyes at 750 × 824 with a shared selection and a 50,000–62,500 splat budget. Its frame rate depends on your PC. Use the headset for actual GPU, thermal and frame pacing measurements.

## Convert a static scan

Install Node.js 22 and NumPy, then run the following from the repository root. Choose an output path that does not already exist.

```sh
npm ci --prefix gs_import
python gs_import/convert.py scene.ply scene.rigs
python gs_import/fixtures.py
```

The converter produces a **static-gs-1** file with fitted detail tiers. The fixture suite exercises Gaussian PLY, compressed PLY, SPLAT, SPZ v3/v4, SOG and spherical harmonics through degree 3. Export Postshot projects to Gaussian PLY or SPZ first.

The simulator's Church presets require a **spatial** archive. The courtyard generator creates one directly. The full-scan recipes in [gs_import](gs_import) use scene-specific preprocessing and camera coordinates. Renaming a static conversion will not make it spatial.

## Inside the project

| Area | Entry points |
| --- | --- |
| Stereo rendering | [GPU selection](RigsUnity/Assets/RigsV6/Runtime/Select.compute), [draw commands](RigsUnity/Assets/RigsV6/Runtime/RigsGpu.cs), [splat shader](RigsUnity/Assets/RigsV6/Runtime/Splat.shader) |
| Streaming | [Local and HTTP range reads](RigsUnity/Assets/RigsV6/Runtime/RangeSource.cs), [page cache and LOD](RigsUnity/Assets/RigsV6/Runtime/SpatialCache.cs), [server](spatial_server.py) |
| Camera rigs | [Blender add-on](rig_capture.py), [Unity capture](Unity/SplatRig.cs), [recorded video](RECORDED-CAPTURE.md) |
| Animation | [Persistent tracking](TRACKING.md), [temporal compression](RIGS4.md), [anisotropic fitting](RIGS5.md), [hierarchy](RIGS6.md) |
| Tests | [Unity checks](RigsUnity/Assets/RigsV6/Editor), [format fixtures](gs_import/fixtures.py), [Python and browser checks](tests) |

## Verify a fresh checkout

After generating the courtyard, run Unity with the project closed and graphics enabled. The check loads pages, renders 600 frames, checks the selection limit and writes `outputs/Demo/preview.png`.

```powershell
$unity = "C:\Program Files\Unity\Hub\Editor\6000.3.21f1\Editor\Unity.exe"
& $unity -batchmode -quit -force-d3d11 -projectPath "$PWD\RigsUnity" -executeMethod RigsV6.Editor.Checks.CheckDemo -logFile "$PWD\demo.log"
```

For the browser player and a synthetic Python–JavaScript codec check, run the following.

```sh
npm ci
npm run build
python tests/rigs_codec.py --synthetic-only
```

## Source and data boundaries

The repository includes the Unity player, Touch controller input, source tools and procedural fixtures. Scans, animation footage, private hand gestures, external SDKs, device launchers, generated archives and builds stay local. The Haus, Church, tree creature and MMA presets require their respective local files. The optional MMA conversion script expects a separately supplied `mintfmt` package.

The research notes describe earlier experiments. Their local output links, historical dashboards and external comparison tools require the original workspace. The Python requirements cover common processing tools. Blender, training frameworks and specialized capture dependencies are separate.
