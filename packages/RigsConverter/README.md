# RIGS Converter

A Unity Editor plugin that turns Gaussian splat files into `.rigs` archives. It works in any Unity 6000.3 project, does not need the RIGS player, and adds nothing to builds. There is no converter on the headset.

## Install

In **Window → Package Manager → +**, choose one of these:

- **Install package from tarball** and pick `com.sidequest.creator-sdk.rigs-converter-1.5.0.tgz`. This one also contains Node.js for Windows.
- **Install package from disk** and pick `package.json` in this folder.
- **Install package from git URL** with `https://github.com/SideQuestVR/rigs-splat.git?path=/packages/RigsConverter#main`. The repository is private, so Git on this PC needs access to it.

RigsUnity in this repository already uses the plugin.

## Use

Choose **RIGS → Convert...** and drop files or folders on the window. Each splat file joins the queue and is converted to `Assets/RIGS/Output` without further steps. Drop more at any time, also during a conversion.

A file that fails or is cancelled does not stop the others. Converting the same file again adds a number to the name, so nothing is replaced.

| Input | Tools | Where they come from |
| --- | --- | --- |
| PLY, SPLAT | None | |
| SPZ, SOG, KSPLAT, compressed PLY, `lod-meta.json`, `meta.json` | SplatTransform 3.13.1 and Node.js 20 or newer | SplatTransform is included. Node.js is in the plugin file. With the other two ways to install, it is found on the PC. |
| Zip with one splat file in it, such as a download from SuperSplat | As for the file inside. Listed as needing Node.js before it is unpacked | |
| MINT | Python 3.10 or newer with NumPy 1.26 or newer, and the `mintfmt` package | Found on the PC. `mintfmt` has no licence, so it cannot be included. |
| Sharpen option | NVIDIA GPU, Python with PyTorch, Numba and `diff_gaussian_rasterization` | Found on the PC. Each candidate draws a test splat first, and the first that works is used. The rasterizer is licensed for non-commercial research only. |

The search covers `PATH`, python.org installs, conda and virtual environments, nvm, Volta and fnm, plus the folders around the project. **Options** shows what was found, and a path typed there replaces it.

Conversions leave room for other programs. They use half of the processor threads at low priority, and Sharpen pauses between steps and leaves part of the graphics memory free. **Use full speed** under Options turns this off. The result is the same for a normal conversion. From a script, set `fullSpeed = true`.

Sharpen never uses more graphics memory than is free. A scan that does not fit is still converted, and the list says that it was not sharpened.

**Smaller file** under Options is on at first. It stores every splat with fewer bits, and the harmonics once in a shared palette. A scan without harmonics gets a third smaller, a scan with harmonics up to five times smaller, with a small loss in view-dependent colour. These files need RIGS Player 0.1.16 or later (0.1.15 for still scans without harmonics), so turn it off for older players. Sharpened scans are written the older way for now. From a script, set `compact = false`.

Options apply to the files you add afterwards. Archives can be several gigabytes, so keep `Assets/RIGS` out of version control.

A project with the RIGS player also has a **Preview** button for each finished still scan. It does this by setting `ConvertWindow.Preview`, as [ConvertPreview.cs](../RigsPlayer/Editor/ConvertPreview.cs) does.

## From a script

```csharp
var job = RigsV6.Convert.Converter.Start(RigsV6.Convert.ConvertWindow.FindTools(
    new RigsV6.Convert.Options { source = "scan.ply", output = "scan.rigs" }));
job.Task.Wait();
```

`Task.Wait` throws if the conversion fails.

## Rebuild the plugin file

`python packages/RigsConverter/Build~/pack.py` refreshes the included scripts and SplatTransform from this repository and writes the `.tgz` to `outputs/Converter`. Run it after changing `tools/convert_mint.py`, `refine.py` or `refine_any.py`. It needs `npm ci --prefix tools/gs_import` and Node.js 22.22.0 for Windows.

Licences: Node.js, SplatTransform, SPZ and PlayCanvas in `Reader~`, the fonts in `Editor/Window/Fonts/OFL.txt`. The look follows the [AltVR branding](https://altvr.app/branding).
