# RIGS Splat

A Unity renderer and capture toolkit for animated Gaussian splats and large static scans. RIGS v6 streams geometry in pages so a scene can hold millions of splats while each frame draws a smaller selection.

[Unity runtime](RigsUnity/Assets/RigsV6/Runtime) · [Quest 2 comparison](QUEST-SILK-DEVICE.md) · [Range and FOV detail](QUEST-PRIORITY.md) · [Silk vs Flow on PC](QUEST-SILK.md) · [Church Flow results](QUEST-FLOW.md) · [Church Detail results](QUEST-DETAIL.md) · [Church Steady results](QUEST-STEADY.md) · [Static converter](gs_import/convert.py) · [Animated v6](RIGS6.md) · [v4 Adaptive](RIGS4-ADAPTIVE.md)

## Run a scene on PC

Use Unity **6000.3.21f1** with a compute-capable GPU. The tested configuration uses Windows and Direct3D 11. Unity resolves the URP, OpenXR and XR Hands dependencies from the package manifest.

1. From the repository root, generate a small courtyard with a patterned floor and three walls.

   ```sh
   python -m pip install numpy
   python gs_import/demo_scene.py
   ```

2. Open **RigsUnity** in Unity Hub. Let the initial import finish.
3. Choose **RIGS → Play Quest 2 simulator**. The first scene is Church ruin. If its archive is absent, the generated courtyard stands in for Church.
4. Choose **Church ruin**, **Haus**, **Lioness**, **Tree creature** or **MMA**. The scans use Flow automatically. The two animations use their own playback formats. Press **G** in Church to inspect the grass corner. The [Silk comparison](QUEST-SILK.md) runs separately as a PC benchmark.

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

Sharper copies of Church, Haus and Lioness are in `outputs/Sharp` under the same names. The PC simulator uses them when they exist. They need a Quest build made after 18 December. [Results, sublevel costs and licence note](QUEST-REFINE.md).

For a local library, launch RIGS once and copy the converted files into **Internal shared storage → Android → media → com.sidequest.rigs → RIGS** over USB. Reopen the menu to rescan this folder. The five names above have predefined camera placements. Additional RGS6 archives appear by filename after the five built-in choices. Keep an independent backup of files on your PC. The previous RIGS Haus package has separate data.

The viewer selects Flow for spatial scans and the existing mobile playback for static, tree and frame archives. Additional files use a generic initial placement. User-added scenes are local only. The supplied `mma.rigs` uses a fitted floor correction in the viewer. The archive itself stays unchanged.

| Spatial quality | Requested Quest 2 eye width | Selection policy |
| --- | ---: | --- |
| Adaptive | 750 px | 50,000–62,500 based on motion and GPU pressure |
| High | 1,008 px | 62,500 target with reduced foveation |
| Ultra | 1,296 px | 62,500 target with foveation disabled |

**Detail** decides where a spatial scan spends its splats. **Balanced** is the default and unchanged. **Range** moves detail further away. **FOV** spreads it towards the edges of the view. All three use the same splat budget, and switching does not reload the scan. [PC results and limits](QUEST-PRIORITY.md). The `RIGS.apk` built on 17 December predates this row.

Conversion runs on the PC. Local playback checks the shared folder first and falls back to this app's data directory. Streaming fetches byte ranges from `python spatial_server.py --quest` over the USB reverse mapping for TCP 8807. Only converted files are served. The spatial archives preserve every source splat at the finest level in packed form. Treat them as sensitive when the scan itself is private.

For [Lioness](https://superspl.at/scene/7e4e9bcb) by Spenser Dickerson (CC Attribution), run `python gs_import/scan_archives.py lioness` to prepare the static tiers and `python gs_import/lioness_flow.py "path/to/Lioness (Panthera Spelaea).zip"` with the same scan. The spatial file has 1,024 cells and 1,855,777 finest-level splats. With all five files present, the Unity batch method `RigsV6.Editor.Checks.FlowMenuChecks` tests motion, pointer hits, scene changes, both eyes and animation advancement on PC.

## Convert inside Unity

The converter is a separate Unity plugin, [RigsConverter](RigsConverter/README.md). RigsUnity already uses it, and it can be installed in other projects without the player.

Choose **RIGS → Convert...** and drop files or folders on the window. They are converted one by one into `Assets/RIGS/Output`, which Git ignores, and more can be dropped at any time. **Preview** opens a finished still scan that you can turn, move and zoom.

| Input | What runs | Needs |
| --- | --- | --- |
| PLY, SPLAT | C# inside Unity | Nothing else |
| SPZ, SOG, KSPLAT, compressed PLY | SplatTransform reads the file, then the same C# code | Node.js 20 or newer, found automatically. The packed plugin file includes it. |
| MINT | `convert_mint.py` | Python with NumPy and the separate `mintfmt` package, both found automatically |

- Scans from 750,000 splats become **spatial** archives and keep every usable splat in the finest level. Smaller scans become **static** archives with at most 200,000 splats on PC and 50,000 on Quest.
- **Metres per unit** rescales the scan. The viewer loads the finest detail within about 2 m, so a scan in other units needs this.
- **Sharpen** fits the reduced levels to renders of the full scan with [refine_any.py](gs_import/refine_any.py). It needs an NVIDIA GPU and Python with `diff_gaussian_rasterization`, whose licence is non-commercial.
- Unity waits with script reloads and play mode until a conversion ends. Existing archives are never replaced. A repeated name gets a number.

The preview needs the RIGS player, so only projects that contain it show one. [Measurements and limits](UNITY-CONVERT.md). `RigsV6.Editor.Checks.ConvertChecks` tests it without any scans.

## Convert a static scan with Python

Install Node.js 22 and NumPy, then run the following from the repository root. Choose an output path that does not already exist.

```sh
npm ci --prefix gs_import
python gs_import/convert.py scene.ply scene.rigs
python gs_import/fixtures.py
```

The converter produces a **static-gs-1** file with fitted detail tiers. The fixture suite exercises Gaussian PLY, compressed PLY, SPLAT, SPZ v3/v4, SOG and spherical harmonics through degree 3. Export Postshot projects to Gaussian PLY or SPZ first.

The simulator's Church scene requires a **spatial** archive. The courtyard generator creates one directly. The full-scan recipes in [gs_import](gs_import) use scene-specific preprocessing and camera coordinates. Renaming a static conversion will not make it spatial.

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
