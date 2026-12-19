# Static Gaussian imports for RIGS v6

Open the [comparison gallery](../../outputs/Formats/index.html) or use the local Windows viewer. The original animated tree remains supported. The static profile preserves independent Gaussian geometry. It has no mesh bindings, inferred animation or reflection atlas.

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

Change the paths to the actual input and output. Use a fresh .rigs destination. The source is read-only. The archive has compact pages, which need RIGS Player 0.1.15 or later. Add `--legacy` for older players. The converter needs temporary disk space for a decoded PLY and intermediate tiers. For large files allow several GB. The viewer is in the Windows kit. Omit -rigsInside to orbit a standalone object. Add -rigsFlip for the opposite interior orientation. The bundled Haus shortcut also sets -rigsHaus for the saved camera positions. With the local server, use `python tools/serve_rigs.py scene.rigs --port 8798` and `PerchStream.exe -rigsUrl http://127.0.0.1:8798/scene.rigs -rigsInside`. Add -rigsMobile for the smaller tier.

| Input | This suite |
|---|---|
| Gaussian PLY | Ordinary, reordered columns, extra camera elements and SH degree 0–3 |
| PlayCanvas compressed PLY | Packed geometry and base color |
| SOG | Local bundled SOG v2 and a generated control |
| Streamed SOG (`lod-meta.json`), also as the zip from SuperSplat | One download with 2,000,000 splats in its full level. Only that level is read |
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


---

## Earlier design notes · historical

# Bringing other Gaussian splats into RIGS

**Proposed design** · [Unity roadmap](../history/UNITY-RENDERER-PLAN.md) · [Current Adaptive workflow](../../README.md) · [RGS4 decoder](../../web/surface.mjs)

A Unity artist should be able to drag in a Gaussian PLY or SOG, see a preview, and decide whether to optimize it. Preserve the source. Show what the conversion changes before baking a new asset. The current RIGS player accepts RGS1–4. This document describes the planned import tools.

## One player with two paths

| Source | First playback path | Optional optimization |
|---|---|---|
| Gaussian PLY, compressed PLY or SOG | Decode independent Gaussians and their directional color | Spatial chunks, progressive levels and selective quantization |
| SPLAT, KSPLAT or SPZ | Add tested readers with explicit defaults for missing fields | Use the same independent Gaussian path |
| PLY sequence | Play frames independently with an explicit frame rate | Validate IDs or estimate tracks, with resets for births, deaths and cuts |
| Mesh animation with calibrated views | Existing Adaptive training path for the tree scene | Generalize mesh bindings and fit a compact RGS4 clip |
| MINT and other animated formats | Separate adapters where a documented decoder exposes the required data | Preserve timing and original playback when the decoder exposes rendered frames only |

**Direct import.** Start with [PlayCanvas SplatTransform](https://github.com/playcanvas/splat-transform/blob/main/README.md) as an offline reader behind an adapter. Test Gaussian PLY and bundled SOG first. Add folder SOG and streamed SOG separately. [SOG](https://developer.playcanvas.com/user-manual/gaussian-splatting/formats/sog/) stores positions, rotations and spherical harmonics in the training coordinate frame. Apply a consistent scene transform to geometry and lighting. Keep large files chunked where the reader allows it.

Store centers, three scales, quaternion, opacity, base color and any spherical harmonic (SH) bands. Record color space, units, axis conventions, bounds, time samples and available IDs. Normalize log scales, opacity logits and quaternion order exactly once per reader. Preserve the original SH basis or transform the view direction into that basis. A point-cloud PLY without Gaussian attributes should produce an explicit diagnostic.

**Adaptive bake.** The current [v4 surface path](../../web/surface.mjs) uses triangle indices, barycentric coordinates, equal in-plane radii, 12% thickness, 0.97 opacity and a material reflection atlas. A general Gaussian need not satisfy any of those assumptions. If a compatible surface is available, project splats onto it and refit against reference views. Without a surface, an inferred proxy is an optional approximation requiring validation. A static scan supplies no animation. Row order across separately trained frames does not establish a track.

## What to build first

1. **Import and inspect.** Use a fixed test scene with asymmetric scales, partially transparent splats, known axes and SH colors. Export PLY and SOG. Verify counts, rotations, projected ellipses, alpha, color and directional response against a trusted render for each file. Include malformed and ordinary point-cloud PLY fixtures.
2. **Share the renderer.** Let independent splats and reconstructed RGS4 splats share projection, culling, sorting, depth testing and compositing. Keep separate appearance evaluators for SH and the RIGS atlas. Bake a Unity cache at import time so the build needs no Node installation.
3. **Enforce the draw budget.** Keep full sources on disk. Use chunk bounds, projected error and hysteresis to choose at most 200,000 visible splats globally. Preserve small bright or thin structures. Measure popping during orbit and seek. Report any simplification.
4. **Add conversion.** Offer RGS4 only after testing surface correspondence and appearance. For arbitrary splats, introduce a versioned independent Gaussian representation after the direct reader works. Keep old RGS4 files readable. Report source and output bytes, first-view bytes, quality by view, highlight recovery, silhouette errors and playback cost.
5. **Add animation.** Validate timebase, correspondence and topology. Encode shared rigid motion once per object where possible. Use fallback blocks for unmatched splats. Measure motion-compensated flicker on cameras excluded from fitting and variant selection.

## Improvements specific to Adaptive

- **Fit color and highlights separately.** Evaluate both average image quality and recovery of small bright reflections. Keep a separate view set for final evaluation. [Experimental material comparison](../../outputs/Detail/materials.html)
- **Optimize movement.** The 9,411,441-byte tree clip spends 5,118,927 bytes on poses and 25,355 on the prediction tree. Test one transform per pose for the rigid branch and moss, with integer corrections for exact reconstruction. Measure the result before changing the format.
- **Improve the preview.** The reflection atlas consumes 621,890 of the first 1,479,301 bytes. Try a low-resolution first atlas and refine it on demand. Prioritize visible contours for the 25k layer, then test transitions up to 200k.
- **Use elongated splats selectively.** Train in-plane aspect ratio, roll and opacity on fine stems and silhouettes. Compare against the current discs at equal count and include the extra bytes. New fields require a versioned decoder.

The first useful release is a working RGS4 player plus validated PLY and SOG import. Each subsequent format should have its own fixtures and a list of supported variants.
