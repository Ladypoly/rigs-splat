# RIGS Splat

**Play huge Gaussian splat scans and animated splats in Unity, on a PC or on Quest 2.**

![Moving around a church ruin scan drawn by the RIGS Player in Unity](docs/images/hero.webp)

*23.9 million splats in the file, at most 62,500 drawn per frame. Scan: [Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by [cows](https://superspl.at/user/notcows), [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/), converted to RIGS and [sharpened](docs/quest/QUEST-REFINE.md) with a separate research tool. [Picture licence](#licences).*

RIGS turns a splat file into a `.rigs` archive. The player streams that archive and draws only the splats that matter for the current view.

## How it works

1. **Convert** your splat file to `.rigs`, in the [browser](#convert-in-the-browser) or in [Unity](#convert-in-unity).
2. **Play** it in your Unity project with the [RIGS Player](#play-it-in-unity).

| Part | What it is for | Guide |
| --- | --- | --- |
| Browser converter | Convert one file without installing anything | [web/convert](web/convert/README.md) |
| RIGS Converter | Convert many files inside the Unity Editor | [RigsConverter](packages/RigsConverter/README.md) |
| RIGS Player | Show `.rigs` files in your own Unity project | [RigsPlayer](packages/RigsPlayer/README.md) |
| RigsUnity | Test project with a PC simulator and the Quest test app | [docs/guides/testing.md](docs/guides/testing.md) |

The Unity parts need **Unity 6000.3**. The player also needs **URP 17.3**.

## Convert in the browser

1. Open **https://rigs-convert.bonto.page** in Chrome or Edge.
2. Drop a PLY, SPLAT, SPZ, SOG, KSPLAT or compressed PLY file on the page.
3. Press **Convert** and choose where to save the `.rigs` file.

Your file stays on your computer. Nothing is uploaded.

<img src="docs/images/browser-converter.webp" width="480" alt="Sped-up recording of the browser converter converting the church scan with 23.9 million splats">

*Sped up. This scan took 82 seconds on the development PC.*

## Convert in Unity

1. Install the converter. In **Window → Package Manager → +**, choose **Install package from disk** and pick `packages/RigsConverter/package.json` from a copy of this repository.
2. Choose **RIGS → Convert...**.
3. Drop files or folders on the window. Add more at any time, they wait in the queue.
4. Find the results in `Assets/RIGS/Output`.

![Sped-up recording of the converter window working through two files](docs/images/converter-queue.webp)

*Sped up. The church scan took 29 seconds here, without Sharpen.*

With the RIGS Player installed too, **Preview** shows a finished still scan. Drag to turn it, scroll to zoom.

<img src="docs/images/converter-preview.webp" width="360" alt="Turning the preview of the church scan in the converter window">

- PLY and SPLAT need nothing else. SPZ, SOG, KSPLAT and compressed PLY need Node.js 20 or newer on your PC. The packed `.tgz` version of the plugin contains it.
- The window also lists MINT files and a **Sharpen** option. Both depend on separate tools that are not included here, and the Sharpen tool is for non-commercial research only. [Details](packages/RigsConverter/README.md#use).
- Archives can be several gigabytes. Keep `Assets/RIGS` out of Git.

## Play it in Unity

1. Install the player. In **Window → Package Manager → +**, choose one:
   - **Install package from disk** and pick `packages/RigsPlayer/package.json`.
   - **Install package from tarball**. Make the file first with `python packages/RigsPlayer/Build~/pack.py`, then pick it in `outputs/Player`.
2. Choose **RIGS → Create viewer**. This also sets up your URP renderer.
3. In the inspector, press **Choose .rigs file...**.
4. Press Play.

<img src="docs/images/player-inspector.png" width="460" alt="The RIGS Player component in the inspector">

### From a script

```csharp
using RigsV6;
using UnityEngine;

public class ShowScan : MonoBehaviour
{
    void Start()
    {
        var player = gameObject.AddComponent<RigsPlayer>();
        player.Loaded += () => Debug.Log("Ready");
        player.Failed += error => Debug.Log(error.Message);
        player.Load("https://example.com/scan.rigs"); // or a file path
    }
}
```

This needs the renderer step too: run **RIGS → Add to URP renderer** once.

| To do this | Use |
| --- | --- |
| Open or close a scan | `Load(...)`, `Unload()` |
| Control an animation | `Play()`, `Pause()`, `Seek(frame)`, `Speed`, `Loop` |
| Choose where detail goes | `DetailPriority`: `Balanced`, `Range` or `Fov` |
| Set the splat limit yourself | `Quality = RigsQuality.Fixed`, then `VisibleBudget` |

[All methods, settings and web server requirements](packages/RigsPlayer/README.md#use-it-from-code)

## Try it without a scan

The test project can show a small generated courtyard, so you need no files of your own.

1. In the repository folder, run:

   ```sh
   python -m pip install numpy
   python tools/gs_import/demo_scene.py
   ```

2. Open the **RigsUnity** folder in Unity Hub with Unity 6000.3.21f1.
3. Choose **RIGS → Play Quest 2 simulator**.

![The PC simulator with the generated courtyard and with the church scan, both as a stereo pair](docs/images/simulator.webp)

Drag to look around, use **W A S D** to move and **Tab** for both eyes. The five scene buttons expect scan files that are not in this repository. Without its file, **Church ruin** shows the courtyard. [All controls](docs/guides/testing.md#run-a-scene-on-pc).

## Quest test app

RigsUnity also builds a test app for **Quest 2**. Its menu changes the scene, source, scale, quality and detail while you look at the scan. Point at an arrow, then pinch or pull the trigger. There is no ready-made APK in this repository.

<img src="docs/images/quest-menu.png" width="460" alt="The Quest menu, drawn on a PC">

[Copy your own files to the headset and choose a quality](docs/guides/testing.md#quest-scene-menu)

## What works today

| Platform | State |
| --- | --- |
| Windows, Direct3D 11 | Tested |
| Quest 2, Vulkan and OpenXR | The renderer is tested in the test app. The separate player package has not run on a headset yet. |
| Quest 3, other headsets, macOS, Linux | Not tested |
| Built-in pipeline, HDRP, WebGL | Not supported |

## Repository layout

| Folder | What is in it |
| --- | --- |
| [packages](packages) | The two Unity packages: RigsPlayer and RigsConverter |
| [RigsUnity](RigsUnity) | Unity test project and Quest test app |
| [web](web) | Browser converter and web viewers |
| [tools](tools) | Python converters and local scan servers |
| [research](research) | Older Python experiments: capture, animation and video |
| [docs](docs/README.md) | Guides, file format and test reports |
| [tests](tests) | Checks and report scripts |

## Licences

- The **RIGS Player** is [MIT](packages/RigsPlayer/LICENSE.md). The rest of the repository has no licence file yet.
- Software bundled with the converters keeps its own licence. See the [converter](packages/RigsConverter/README.md#rebuild-the-plugin-file) and [browser](web/convert/vendor/LICENSES.txt) notes.
- The pictures and animations of the church ruin show a scan by cows and are shared under the same licence, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/): credit the author, non-commercial use only.
- Scans, footage and converted archives are not included.

## More

[Test project and Python tools](docs/guides/testing.md) · [Converter measurements](docs/guides/UNITY-CONVERT.md) · [Unity integration](docs/guides/UNITY6.md) · [Animated format](docs/formats/RIGS6.md) · [Quest 2 measurements](docs/quest/QUEST-SILK-DEVICE.md)
