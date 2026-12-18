# RIGS Converter

A Unity Editor plugin that turns Gaussian splat files into `.rigs` archives. It works in any Unity 6000.3 project, does not need the RIGS player, and adds nothing to builds. There is no converter on the headset.

## Install

In **Window → Package Manager → +**, choose one of these:

- **Install package from tarball** and pick `com.sidequest.rigs.converter-1.1.0.tgz`.
- **Install package from disk** and pick `package.json` in this folder.
- **Install package from git URL** with `https://github.com/Ladypoly/rigs-splat.git?path=/RigsConverter#codex/rigs-splat`. The repository is private, so Git on this PC needs access to it.

RigsUnity in this repository already uses the plugin.

## Use

Choose **RIGS → Convert...** and drop files or folders on the window. Each splat file joins the queue and is converted to `Assets/RIGS/Output` without further steps. Drop more at any time, also during a conversion.

A file that fails or is cancelled does not stop the others. Converting the same file again adds a number to the name, so nothing is replaced.

| Input | Needs |
| --- | --- |
| PLY, SPLAT | Nothing else |
| SPZ, SOG, KSPLAT, compressed PLY | Node.js 22 and one click on **Install reader** once the queue is idle, which downloads SplatTransform 3.13.1 (about 250 MB) into the project's `Library` folder |
| MINT | Windows, the RIGS repository, Python with NumPy and the separate `mintfmt` package |
| Sharpen option | Windows, the RIGS repository, an NVIDIA GPU and Python with `diff_gaussian_rasterization`, whose licence is non-commercial |

Outside the RIGS repository, choose its folder under **Options** to enable MINT and Sharpen.

Options apply to the files you add afterwards. Archives can be several gigabytes, so keep `Assets/RIGS` out of version control.

A project with the RIGS player also has a **Preview** button for each finished still scan. It does this by setting `ConvertWindow.Preview`, as [ConvertPreview.cs](../RigsUnity/Assets/RigsV6/Editor/ConvertPreview.cs) does.

## From a script

```csharp
var job = RigsV6.Convert.Converter.Start(new RigsV6.Convert.Options { source = "scan.ply", output = "scan.rigs" });
job.Task.Wait();
```

`Task.Wait` throws if the conversion fails.
