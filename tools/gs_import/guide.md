# Static Gaussian imports for RIGS v6

Open the [comparison gallery](outputs/Formats/index.html) or use the local Windows viewer. The original animated tree remains supported. The static profile preserves independent Gaussian geometry. It has no mesh bindings, inferred animation or reflection atlas.

## View Haus

Extract RIGS-Haus-Windows.zip. Run **Haus.cmd** for the 200k tier or **Haus-Mobile.cmd** for the 50k tier. Both run on Windows. The source project and an internet connection are unnecessary for playback.

Drag to look, use WASD to move, Q/E to change height and Shift for faster travel. C cycles through three saved Haus views. R resets the current view. I switches between orbiting the bounds and moving inside the capture. F flips the interior orientation by 180 degrees around X. In orbit mode scroll to zoom. Lower number keys thin a loaded tier. Launch the mobile preset for the separately fitted 50k tier.

The 7.12 GB .psht is a Postshot project. The installed Postshot 1.1 CLI returned “Postshot Studio license required”. [Jawset's plans](https://www.jawset.com/shop/postshot-beta-expires/) list splat export for Indie and command-line access for Studio. The project was left unchanged. This test used the adjacent Haus PLY with the same timestamp, 2025-10-21 16:39:34 UTC. The matching names are evidence of association. I could not verify an identical project revision. A project may also contain cameras, source images and training state. No direct .psht decoder is included.

| Haus | Amount |
|---|---:|
| Gaussian PLY | 3,000,000 splats · 744,001,532 bytes |
| RGS6 static file, both tiers | 26,710,514 bytes |
| Desktop HTTP payload | 200,000 tier · 21,287,536 bytes |
| Mobile HTTP payload | 50,000 tier · 5,423,248 bytes |

Haus retained all 45 non-DC coefficients, or degree-three spherical harmonics. Compression here includes lossy simplification of the scene. The house, window frames, foliage and ground soften considerably at 50k. There are holes and bright streaks in the background. The gallery compares fitted tiers, with no numerical claim about similarity to the 3M source. Sky panoramas need an inside view. A single-view scan cannot reveal surfaces behind the camera.

## Convert a new file

Use Python with NumPy and Node.js. The adapter pins [PlayCanvas SplatTransform](https://github.com/playcanvas/splat-transform) 3.13.1 for format reading, spatial ordering and adaptive simplification. Tests used Node 22.22.0. The viewer itself needs neither Python nor Node.

```powershell
npm ci --prefix tools/gs_import --ignore-scripts --no-audit --no-fund
python -m pip install numpy Pillow
python tools/gs_import/convert.py "D:\Scans\scene.sog" "scene.rigs"
.\PerchStream.exe -rigsFile "D:\Scans\scene.rigs" -rigsInside
```

Change the paths to the actual input and output. Use a fresh .rigs destination. The source is read-only. The archive has compact pages, which need RIGS Player 0.1.15 or later. Add `--legacy` for older players. The converter needs temporary disk space for a decoded PLY and intermediate tiers. For large files allow several GB. The viewer is in the Windows kit. Omit -rigsInside to orbit a standalone object. Add -rigsFlip for the opposite interior orientation. The bundled Haus shortcut also sets -rigsHaus for the saved camera positions. With the local server, use `python serve_rigs.py scene.rigs --port 8798` and `PerchStream.exe -rigsUrl http://127.0.0.1:8798/scene.rigs -rigsInside`. Add -rigsMobile for the smaller tier.

| Input | This suite |
|---|---|
| Gaussian PLY | Ordinary, reordered columns, extra camera elements and SH degree 0–3 |
| PlayCanvas compressed PLY | Packed geometry and base color |
| SOG | Local bundled SOG v2 and a generated control |
| SPZ | Real v2, v3 and v4 files, generated v3 and v4 controls |
| SPLAT | Standard 32-byte records |
| KSPLAT | Adapter entry point only, unverified |
| Mesh PLY, generic point cloud, 2DGS, animated sequences, MINT, .psht | Outside this converter's supported profile |

### File and renderer

The static-gs-1 profile keeps the RGS6 magic, little-endian JSON length, header CRC32 and a byte-range directory. The old web player and previously installed animated APK lack this decoder. Use the updated Unity project or included PC build. Static playback was tested on PC. The earlier headset measurements apply to the tree animation.

The converter normalizes into PLY space, uses adaptive simplification to at most 200,000 splats and derives a second tier capped at 50,000. Files under the mobile cap share a single tier. Each tier stores 64-splat Morton cluster bounds and byte-plane shuffled records with zlib checksums. The record carries float32 position, normalized int16 quaternion (wxyz), half-precision natural log scales, linear alpha, DC and optional half-precision SH. The renderer evaluates directional color along the central viewing direction for stereo. PLY coordinate conventions vary, so world orientation and scene scale may need adjustment. RIGS uses its own footprint filter. Source camera metadata, optional extensions and source-specific antialiasing flags are not reproduced.

Each tier is an independent HTTP range. The selected tier is fully decoded, with no per-frame motion payload. The GPU culls 64-splat clusters, enforces the draw cap, expands anisotropic axes and reuses the animated renderer's sorting and stereo projection. Static files currently lack the animated path's fine-page replacement. Keeping both tiers can produce a larger file than an already compressed source. This happened for the packed PLY, bundled SOG and both small SPZ examples.

### Reproduce the suite

The tools kit includes the 20 converted cases and existing result metadata. Open RigsUnity in Unity 6000.3.21f1. From the package root, run the following in PowerShell with the project closed.

```powershell
$unity = "C:\Program Files\Unity\Hub\Editor\6000.3.21f1\Editor\Unity.exe"
$project = (Resolve-Path RigsUnity).Path
& $unity -batchmode -quit -projectPath $project -force-d3d11 -executeMethod RigsV6.Editor.Checks.FormatRelease -logFile "$PWD\d3d.log" | Out-Host
& $unity -batchmode -quit -projectPath $project -force-vulkan -executeMethod RigsV6.Editor.Checks.FormatChecks -logFile "$PWD\vk.log" | Out-Host
.\tests\format_player.ps1
python tools/gs_import/score.py
```

To regenerate the source-format controls, run `python tools/gs_import/fixtures.py`. To prepare a fresh suite from the original scans, use `python tools/gs_import/suite.py "D:\Scans" "D:\Scans\Haus.ply"`. It uses the names listed in real_suite.py and reuses existing converted files. The original scans are not distributed in the tools archive.

The suite checks 480 GPU draws and 400 static images across Direct3D 11 and Vulkan. It checks sorted permutations, budget, stereo disparity, nonempty images, header and payload rejection, a tree regression frame and six bad inputs. The largest mean absolute channel difference in the matched ring-format tests was 0.455 or less on a scale of 0–255. The directional controls test for a change from the base ring, not an independent reference for the SH basis. Windows playback uses Direct3D 11. Vulkan was exercised in Unity Editor.
