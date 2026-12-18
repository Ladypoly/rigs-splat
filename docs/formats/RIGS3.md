# RIGS v3 · Tree creature and branch

[Orbit the animation](../../outputs/SurfaceStudy/Perch-200k.html) · [Compare views](../../outputs/SurfaceStudy/index.html) · [Local player](../../outputs/SurfaceStudy/Player.html)

The final file contains exactly **200,000 persistent Gaussian splats** for the whole clip. The creature uses 165,391 and the moving branch uses 34,609. The four cumulative levels have 25k, 50k, 100k and 200k splats. The clip covers Blender frames 253–324, or three seconds at 24 source frames per second. Playback rate depends on hardware. The original source file is untouched.

Use the reflections button while orbiting to switch between the learned directional response and each material’s mean gloss. The comparison page lets you inspect v2, v3 and the reference at the same camera. Select **Isolate reflections** for the same 200k geometry on both sides. Click a detail to center the crop.

## Results

The table uses the same WebGL renderer at 36 withheld 576 × 576 views of the complete character and branch. All three held-out camera directions and all 12 evaluation poses were excluded from color fitting. Animated mesh geometry is available for all frames. Earlier v2 reports used a different renderer and test set.

| Render | Splats | Subject PSNR ↑ | Mean RGB error ↓ | Spill pixels ↓ | Glint recall ↑ |
| --- | ---: | ---: | ---: | ---: | ---: |
| Original v2 | 213,205 | 18.87 dB | 17.04 | 17,250 | 0.0% |
| v3 mean gloss | 200,000 | 21.14 dB | 12.78 | 3 | 0.0% |
| v3 directional | 200,000 | 21.45 dB | 11.39 | 4 | 44.2% |

Mean error uses the 0–255 display range, with a five-pixel rim around the subject. The 33.2% improvement over v2 includes changes to geometry, capture and appearance. At fixed geometry the reflection model alone lowered the error from 12.78 to 11.39. Comparing the complete v3 fit with the uncapped 396,810-splat training model, mean error rose from 11.13 to 11.39.

Spill counts rendered pixels above 25 in any channel lying more than three pixels beyond the Cycles alpha mask. It is an image-space proxy, not a count of detached splats. Glint recall measures the fraction of 3,076 reference pixels above 220 in display luma with a similarly bright render pixel within two pixels. Of 612 bright v3 pixels, 601 were near a reference highlight. These thresholds also respond to render noise. See [measurements](../../outputs/SurfaceStudy/metrics.json).

## Why floaters can survive synthetic capture

Exact source images can still be fused incorrectly across depth edges, occlusions and changing poses. Fitting rigid subregions to skin can move a previously valid center away from the surface. A Gaussian also has finite visible width, so even a precisely placed center can spill across the silhouette.

This fit uses Blender’s evaluated mesh topology directly. Each center is a weighted combination of three source vertices at every frame. Cluster reductions never merge across a face boundary. Of 2.4 million decoded center checks, none exceeded 0.272 mm from the assigned point on the source triangle. That is an upper bound on nearest surface distance. V2’s nearest-surface comparison found 297,039 of 2,558,460 center samples over 5 cm from the nine reference meshes. The reference omits particle instances, so v2 distances can include valid moss. See [per-pose distances](../../outputs/SurfaceStudy/distances.json).

The surface constraint substantially reduces detached geometry. It cannot guarantee zero artifacts or reconstruct missing material detail. Thin moss cards and some small branch protrusions are absent. The mouth, eyelids and thin geometry remain approximations. The branch uses the evaluated multiresolution level selected for the fit. Blender reported invalid rig drivers with embedded scripts disabled. The evaluated meshes moved and passed stable topology checks over all 72 poses.

## Quality-first training

- The combined studio scene was rendered in Cycles at 896 × 896 from 32 training cameras at six poses, 256 samples per pixel, plus 14 wide views at 192 samples. The 36 separate reference images use 512 samples. Training collected 4,944,000 weighted directional observations after checking depth, opacity, object ID and normal consistency.
- A dense set of 478,947 triangle samples yielded 396,810 supported candidates. The final allocation retains at least one per supported triangle and allocates additional density by appearance variation and feature priority. Within-face clustering uses three animated poses. Color and local gloss gain are refit from the dense solution. The 200,000 maximum is enforced by the final encoder.
- The model separates glossy direct and indirect passes from scene-linear color. It fits six material responses with five incidence bins each by regularized alternating least squares. The shader looks up the reflected world direction and interpolates adjacent angle bins. Color changes interpolate between six source poses. The captured studio lighting is fixed. Reflections do not respond to arbitrary new environments or nearby objects added after export. They are learned approximations, not ray tracing.

## File and streaming cost

The RGS3 file is 24,730,624 bytes versus 1,664,280 for v2. About 20.2 MB stores the deforming vertex positions and normals. Splat count and stream size are distinct constraints. V3 favors accurate deformation and independent seeks. The first 25k pose requires 1,433,991 payload bytes before prefetch, or 4,812,788 bytes for the first full pose. The standalone HTML embeds the entire file. For byte-range delivery run the following from the kit or project directory.

```powershell
python research/viewer.py outputs/SurfaceStudy/Perch-200k.rigs --port 8837
```

Open http://127.0.0.1:8837/ or append ?level=1 to hold preview detail. The included WebGL player handles RGS1, RGS2 and RGS3. Gracia MINT and Unity support for RGS3 are outside this build.

RGS3 keeps the 12-byte RIGS prefix and JSON directory. Block zero holds a square-root encoded HDR RGB atlas, followed by four disjoint geometry layers in v2 order, then one independent deformation block per pose. The payload uses byte planes and zlib. Each geometry record holds three uint16 vertex indices, two byte barycentric weights, a subdivision factor scaled by 16, material ID, gloss gain and six RGB keys. Pose records contain differenced quantized XYZ and an octahedral normal. The shared support vertices are used for interpolation only and are never drawn as additional splats.

## Reproduction in the full workspace

The portable archive contains the capped clip, WebGL player, comparison views and measurements. The full project additionally contains the training code and source captures. Run Python scripts from the workspace. The main Python environment has NumPy and SciPy. The project .venv provides OpenEXR, NumPy and Pillow. Use a separate background Blender process with embedded scripts disabled.

1. Run research/surface_capture.py with the supplied blend and outputs/SurfaceStudy as its destination. It uses the project training and wide rig calibrations. Existing completed pose folders are reused.
2. Run research/surface_model.py, then research/surface_observe.py in .venv. Run research/surface_fit.py and research/surface_budget.py in the main environment.
3. Run research/surface_codec.py with a fresh target path. It refuses to overwrite an existing clip. Build the player with npm run build:rigs and use research/viewer.py with --offline.
4. Run tests/surface_browser.cjs in Node with Puppeteer and PUPPETEER_EXECUTABLE_PATH set. Run research/surface_score.py in .venv. Run research/surface_distances.py in factory background Blender. Rebuild the comparison and archive using research/surface_pack.py, then run tests/surface_stream.cjs.

The data and example assets are intended for local evaluation. No capture was uploaded.
