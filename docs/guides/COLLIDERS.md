# Colliders that fit a splat scan

Investigated on 18 December 2026 with the Church scan. Nothing is built into the converters or the player yet.

**Recommendation:** add a **Make collider** option to both converters. It makes **one simplified mesh**, used by one Unity mesh collider. For the Church and its yard, 5,000 triangles are enough.

![Church splats, and the single collider mesh with 5,000 and 3,000 triangles](../images/collider-one-mesh.webp)

## One simple mesh

Reducing the raw collision mesh directly keeps bumps from stone, gravel and plants. Smoothing it first gives a similar fit with a third of the triangles:

1. Sample the distance to the raw collision mesh on a 10 cm grid.
2. Fill everything under the ground and all closed spaces inside walls, so no hidden faces remain. Remove loose parts under 1 m³.
3. Blur the distances slightly (0.8 cells) and extract a new surface.
4. Reduce that surface with meshoptimizer.

The smoothing and new surface took about 5 s on top of making the raw mesh, and the reduction under 1 s.

| One mesh, 28 × 26 m churchyard | Typical error | Invisible obstacle | Gap | Loading in Unity on PC |
| --- | ---: | ---: | ---: | ---: |
| Before: 15,000 triangles, not smoothed | 6.2 cm | 2.1% | 1.4% | 7.4 ms |
| **Smoothed, 5,000 triangles** | 5.8 cm | 1.9% | 4.2% | 2.3 ms |
| Smoothed, 3,000 triangles | 7.6 cm | 2.8% | 4.9% | 1.0 ms |

Loading was measured on the same meshes before one last cleanup of small loose parts. Smoothing drops thin things such as twigs, which is part of the larger gap figure. With 3,000 triangles, doorways and gravestones get noticeably rougher. In an earlier variant, 1,000 triangles closed most of the walkable area. Not tested on Quest 2 or on another scan.

## Making the raw mesh

1. **Crop.** Use the box that holds 2 to 98% of the splats on each axis, plus a 10% margin. Church has stray splats up to 27 km away, and the uncropped scan was still in its first step when stopped after 100 s. On Church this rule gives nearly the 60 × 20 × 60 m test box. Let the user make the box smaller.
2. **Voxelize at 5 cm, opacity 0.5, then fill below the floor and keep only the space a person can reach.** [SplatTransform 3.13.1](https://developer.playcanvas.com/user-manual/splat-transform/collision/) does this. It is MIT licensed and both converters already use it to read files.
3. **Smooth and reduce to one mesh** as described above, with [meshoptimizer](https://github.com/zeux/meshoptimizer) (MIT, WebAssembly), which runs in Node.js and browsers.
4. **Save in the archive**, with a `.glb` copy for editing in Blender. The current player rejects archives with extra data, so this needs a new header field and a player update first.

The user needs three settings at most: on or off, the box, and one point in open space where a person can stand. The point defaults to the scan's origin, which worked for Church but will not suit every scan.

## Earlier results without smoothing

The reference is the visible surface in 478,078 view rays from 40 head-height positions. "Invisible obstacle" means the collider is over 25 cm in front of what you see. "Gap" means it is over 25 cm behind.

| Method | Triangles | Build time | Typical error | Within 10 cm | Invisible obstacle | Gap |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| **1.5M level, 5 cm** | 100,000 | 24 s | 6.7 cm | 69% | 6.1% | 3.2% |
| **1.5M level, 5 cm** | 50,000 | 24 s | 7.5 cm | 63% | 6.9% | 4.3% |
| 1.5M level, 5 cm | 30,000 | 24 s | 8.0 cm | 60% | 7.2% | 5.7% |
| 1.5M level, 10 cm | 100,000 | 7 s | 12.1 cm | 42% | 15.3% | 2.1% |
| All 24M splats, 5 cm | 100,000 | 82 s | 7.4 cm | 64% | 7.4% | 3.5% |
| All splats, 20 cm, no reachable-space step | 100,000 | 49 s | 23.7 cm | 24% | 44.1% | 3.4% |
| Own processor-only prototype, 5 cm | 100,000 | 66 s | 6.1 cm | 73% | 1.3% | 10.6% |
| Depth images fused into a mesh, 10 cm | 100,000 | 397 s | 8.3 cm | 57% | 6.4% | 4.2% |

Build times leave out the 2 to 4 s for reducing. Other findings:

- **The reduced level is as good as the full scan** and takes less than a third of the time and memory (1.3 GB instead of 3.9 GB).
- **Walking works.** With the recommended mesh, a person-sized capsule can reach 523 m² from the middle of the church, including the ground on the tower side. The ground is off by 3.5 cm typically and 12 cm at worst (95th percentile).
- **10,000 triangles is too few for this box.** In the full-scan test the floor rose above chest height in places and closed off the test position.
- **A smaller box is the best saving.** Only 16% of the triangles belong to the churchyard. The rest are trees, houses and the car park.
- **Plants become solid.** Bushes and trees act like rocks. Removing them would need manual editing.

## Smaller area, and the existing Collider Tool

Collider Tool 0.9.0 is our own Unity package, used in AltspaceCampfire. It turns a mesh into boxes, capsules, spheres and convex pieces. It needs a mesh as input, so it cannot read splats itself. Its solver runs outside Unity, so it was run unchanged on the Church collision mesh, cut to the 28 × 26 m churchyard and reduced to 30,000 triangles.

![Church splats, the 15,000-triangle mesh, and two Collider Tool results](../images/collider-tool-church.webp)

Scores count only the 408,561 view rays inside the churchyard, so they cannot be compared with the table above.

| Collider for the churchyard | Pieces | Typical error | Invisible obstacle | Gap | Reachable ground | Preparing in Unity |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| **Triangle mesh, 15,000 triangles** | 1 | 6.2 cm | 2.1% | 1.4% | 456 m² | 7 ms |
| Triangle mesh, 5,000 triangles | 1 | 6.8 cm | 2.5% | 3.2% | 459 m² | 2 ms |
| Collider Tool, 2 m blocks, up to 16 each | 2,057 | 11.8 cm | 12.2% | 0.3% | 449 m² | 161 ms |
| Collider Tool, 4 m blocks, up to 32 each | 829 | 17.4 cm | 29.8% | 0.2% | 56 m² | 105 ms |

- **For the building and ground, keep the triangle mesh.** It fits better with far less data. With 4 m blocks the convex pieces closed the way out of the church.
- **For loose objects, use Collider Tool.** Unity does not allow triangle mesh colliders on moving physics objects, and that is the job the tool was made for.
- The tool took 30 to 38 s on 14 threads. Cutting into blocks was added for this test, because the tool allows at most 128 pieces per mesh. Its doorway protection works per mesh, so cuts through an opening may have weakened it. Other settings were not tried.
- For the Unity timing, its 70 and 127 boxes and capsules were loaded as convex meshes too. Ray and capsule times were too uneven in this run to rank the options.

## Cost in Unity

Unity 6000.3.21f1 on the PC, static `MeshCollider`, mesh made from all splats:

| Mesh | Preparing the colliders | Longest single step | One ray | One capsule step |
| --- | ---: | ---: | ---: | ---: |
| 100,000 triangles, one piece | 36 ms | 36 ms | 0.9 µs | 2.8 µs |
| 100,000 triangles, 66 pieces | 27 ms | 1.7 ms | 1.2 µs | 4.0 µs |
| 30,000 triangles, 66 pieces | 7 ms | 0.5 ms | 1.1 µs | 3.7 µs |
| 1.6 million triangles, one piece | 1,196 ms | 1,196 ms | 1.0 µs | 6.0 µs |

The headset was not used. Quest 2 times will be higher and need a test. Preparing can run off the main thread with `Physics.BakeMesh`. The 100,000-triangle mesh is 1.8 MB before compression, against 2 GB for the Church archive.

## Fitting it into the converters

| | Browser converter | Unity converter |
| --- | --- | --- |
| Works today? | Yes, tested in the app's built-in browser with WebGPU: 7 s at 10 cm (1.3M splats), 25 s at 5 cm (3.6M splats) | Not yet. The plugin leaves out the WebGPU module that SplatTransform needs. |
| What is missing | Bundling `writeVoxel`, a WebGPU device and meshoptimizer | The Windows WebGPU files (33 MB unpacked), or our own voxelizer in C# |
| Without a usable GPU | No collider; convert as usual and say so | Same |

Start with SplatTransform in both, because it is tested and gives both the same mesh. One risk: it lost the graphics device in 2 of 15 runs on the RTX 4090, once with 20 cm voxels on all splats and once while isolating the main object on the uncropped scan. It never happened with the reduced level (5 runs), but the converter must retry and must never fail a conversion over it.

The processor-only prototype is the fallback plan. It needs no GPU and had the fewest invisible obstacles, but its gaps must come down first, and C# and JavaScript versions would both have to be maintained.

## Options not recommended

- **Surface reconstruction (SuGaR, 2DGS, MILo):** these retrain or regularize the scan and generally need the original photos, which a converter does not have.
- **Depth images fused into a mesh:** works from the splats alone, but was slowest here and its floor was off by 13 cm. The version tested was not tuned, and its rasterizer is licensed for non-commercial use.
- **Boxes or convex pieces for the whole scan:** tested above. Right for objects that move, worse for buildings.
- **One collider per splat:** far too many, and faint splats would become solid.

## Limits of this test

- One outdoor scan. Closed rooms need SplatTransform's `--voxel-external-fill` instead of the floor fill, so the converter needs an indoor or outdoor choice or a way to detect it.
- The 1.5M level came from the sharpened Church archive. Levels from a normal conversion are not tested.
- The sizes assume 1 unit is 1 m, which fits the parked cars in Church. Scans at another scale need the voxel size scaled too.
- The 2 to 98% rule was checked against the splat positions, but the meshes were made with the fixed box.
- SplatTransform crops and writes meshes with X and Y negated compared with the PLY. The archive keeps PLY coordinates, so the converter must turn them back.

Test scripts and the unreduced mesh are in `outputs/Colliders` on the development PC. Scan: [Church ruin](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). A collider made from a scan falls under that scan's licence.
