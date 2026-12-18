# Test project and Python tools

Details for working on RIGS itself. To use RIGS, start with the [README](../../README.md).

[Unity player package](../../packages/RigsPlayer/README.md) · [Quest 2 comparison](../quest/QUEST-SILK-DEVICE.md) · [Range and FOV detail](../quest/QUEST-PRIORITY.md) · [Silk vs Flow on PC](../quest/QUEST-SILK.md) · [Church Flow results](../quest/QUEST-FLOW.md) · [Church Detail results](../quest/QUEST-DETAIL.md) · [Church Steady results](../quest/QUEST-STEADY.md) · [Static converter](../../tools/gs_import/convert.py) · [Animated v6](../formats/RIGS6.md) · [v4 Adaptive](../formats/RIGS4-ADAPTIVE.md)

## Run a scene on PC

Use Unity **6000.3.21f1** with a compute-capable GPU. The tested configuration uses Windows and Direct3D 11. Unity resolves the URP, OpenXR and XR Hands dependencies from the package manifest.

1. From the repository root, generate a small courtyard with a patterned floor and three walls.

   ```sh
   python -m pip install numpy
   python tools/gs_import/demo_scene.py
   ```

2. Open **RigsUnity** in Unity Hub. Let the initial import finish.
3. Choose **RIGS → Play Quest 2 simulator**. The first scene is Church ruin. If its archive is absent, the generated courtyard stands in for Church.
4. Choose **Church ruin**, **Haus**, **Lioness**, **Tree creature** or **MMA**. The scans use Flow automatically. The two animations use their own playback formats. Press **G** in Church to inspect the grass corner. The [Silk comparison](../quest/QUEST-SILK.md) runs separately as a PC benchmark.

| Control | Action |
| --- | --- |
| Mouse drag / wheel | Look around / adjust field of view |
| W A S D / Q E | Move horizontally / lower or raise the camera |
| Left Shift / R | Move faster / return to the start |
| G | Jump to the grass corner in the Church scan |
| F | Cycle the detail priority: Balanced, Range, FOV |
| Space | Pause or resume an animation |
| Tab / H | Toggle stereo view / hide the controls |

The simulator renders both eyes at 750 × 824 with a shared selection and a 50,000–62,500 splat budget. Its frame rate depends on your PC. Use the headset for actual GPU, thermal and frame pacing measurements.

## Quest scene menu

Open **RIGS** (`com.sidequest.rigs`). Choose **Scene**, **Source**, **Scale**, **Quality** and **Detail**. Each change applies by itself, and Menu or B closes the menu. Walking and height changes reach 0.975 and 0.60 metres per second at full input. Physical head tracking, snap turns and two-hand manipulation retain their original response.

| Scene | File on Quest | PC path under outputs |
| --- | --- | --- |
| Church ruin | Church-Refit.rigs | DetailPC/Church-Refit.rigs |
| Haus | Haus-Spatial.rigs | Spatial/Haus-Spatial.rigs |
| Lioness | Lioness-Spatial.rigs | Motion/scans/Lioness-Spatial.rigs |
| Tree creature | Perch-v6.rigs | V6/Perch-v6.rigs |
| MMA | mma.rigs | MMA/mma.rigs |

Sharper copies of Church, Haus and Lioness are in `outputs/Sharp` under the same names. The PC simulator uses them when they exist. They need a Quest build made after 18 December. [Results, sublevel costs and licence note](../quest/QUEST-REFINE.md).

For a local library, launch RIGS once and copy the converted files into **Internal shared storage → Android → media → com.sidequest.rigs → RIGS** over USB. Reopen the menu to rescan this folder. The five names above have predefined camera placements. Additional RGS6 archives appear by filename after the five built-in choices. Keep an independent backup of files on your PC. The previous RIGS Haus package has separate data.

The viewer selects Flow for spatial scans and the existing mobile playback for static, tree and frame archives. Additional files use a generic initial placement. User-added scenes are local only. The supplied `mma.rigs` uses a fitted floor correction in the viewer. The archive itself stays unchanged.

| Spatial quality | Requested Quest 2 eye width | Selection policy |
| --- | ---: | --- |
| Adaptive | 750 px | 50,000–62,500 based on motion and GPU pressure |
| High | 1,008 px | 62,500 target with reduced foveation |
| Ultra | 1,296 px | 62,500 target with foveation disabled |

**Detail** decides where a spatial scan spends its splats. **Balanced** is the default and unchanged. **Range** moves detail further away. **FOV** spreads it towards the edges of the view. All three use the same splat budget, and switching does not reload the scan. [PC results and limits](../quest/QUEST-PRIORITY.md). The `RIGS.apk` built on 17 December predates this row.

Conversion runs on the PC. Local playback checks the shared folder first and falls back to this app's data directory. Streaming fetches byte ranges from `python tools/spatial_server.py --quest` over the USB reverse mapping for TCP 8807. Only converted files are served. The spatial archives preserve every source splat at the finest level in packed form. Treat them as sensitive when the scan itself is private.

For [Lioness](https://superspl.at/scene/7e4e9bcb) by Spenser Dickerson (CC Attribution), run `python tools/gs_import/scan_archives.py lioness` to prepare the static tiers and `python tools/gs_import/lioness_flow.py "path/to/Lioness (Panthera Spelaea).zip"` with the same scan. The spatial file has 1,024 cells and 1,855,777 finest-level splats. With all five files present, the Unity batch method `RigsV6.Editor.Checks.FlowMenuChecks` tests motion, pointer hits, scene changes, both eyes and animation advancement on PC.

## Convert a static scan with Python

Install Node.js 22 and NumPy, then run the following from the repository root. Choose an output path that does not already exist.

```sh
npm ci --prefix tools/gs_import
python tools/gs_import/convert.py scene.ply scene.rigs
python tools/gs_import/fixtures.py
```

The converter produces a **static-gs-1** file with fitted detail tiers. The fixture suite exercises Gaussian PLY, compressed PLY, SPLAT, SPZ v3/v4, SOG and spherical harmonics through degree 3. Export Postshot projects to Gaussian PLY or SPZ first.

The simulator's Church scene requires a **spatial** archive. The courtyard generator creates one directly. The full-scan recipes in [gs_import](../../tools/gs_import) use scene-specific preprocessing and camera coordinates. Renaming a static conversion will not make it spatial.

## Inside the project

| Area | Entry points |
| --- | --- |
| Stereo rendering | [GPU selection](../../packages/RigsPlayer/Runtime/Shaders/Select.compute), [draw commands](../../packages/RigsPlayer/Runtime/RigsGpu.cs), [splat shader](../../packages/RigsPlayer/Runtime/Shaders/Splat.shader) |
| Streaming | [Local and HTTP range reads](../../packages/RigsPlayer/Runtime/RangeSource.cs), [page cache and LOD](../../packages/RigsPlayer/Runtime/SpatialCache.cs), [server](../../tools/spatial_server.py) |
| Camera rigs | [Blender add-on](../../research/rig_capture.py), [Unity capture](../../research/unity/SplatRig.cs), [recorded video](../history/RECORDED-CAPTURE.md) |
| Animation | [Persistent tracking](../history/TRACKING.md), [temporal compression](../formats/RIGS4.md), [anisotropic fitting](../formats/RIGS5.md), [hierarchy](../formats/RIGS6.md) |
| Tests | [Unity checks](../../RigsUnity/Assets/RigsV6/Editor), [format fixtures](../../tools/gs_import/fixtures.py), [Python and browser checks](../../tests) |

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
