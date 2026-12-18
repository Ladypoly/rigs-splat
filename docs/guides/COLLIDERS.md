# Colliders that fit a splat scan

Investigated on 18 December 2026 with the Church scan. Nothing is built into the converters or the player yet.

**Recommendation:** add a **Make collider** option to both converters. It builds a collision mesh from the 1.5-million-splat detail level that the converter already makes, reduces it to at most 100,000 triangles, and stores it in the archive. The player then creates the Unity colliders by itself.

![Church splats above, the 100,000-triangle collider below](../images/collider-church.webp)

## What to build

1. **Crop.** Use the box that holds 2 to 98% of the splats on each axis, plus a 10% margin. Church has stray splats up to 27 km away, and the uncropped scan was still in its first step when stopped after 100 s. On Church this rule gives nearly the 60 × 20 × 60 m test box. Let the user make the box smaller.
2. **Voxelize at 5 cm, opacity 0.5, then fill below the floor and keep only the space a person can reach.** [SplatTransform 3.13.1](https://developer.playcanvas.com/user-manual/splat-transform/collision/) does this. It is MIT licensed and both converters already use it to read files.
3. **Reduce** with [meshoptimizer](https://github.com/zeux/meshoptimizer) (MIT, WebAssembly), which runs in Node.js and browsers. It took 2 to 3 s.
4. **Split into 8 m pieces** so that no single collider takes long to load.
5. **Save in the archive**, with a `.glb` copy for editing in Blender. The current player rejects archives with extra data, so this needs a new header field and a player update first.

The user needs three settings at most: on or off, the box, and one point in open space where a person can stand. The point defaults to the scan's origin, which worked for Church but will not suit every scan.

## Results on Church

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
- **Boxes or convex pieces:** fast, and right for small objects that move. Convex pieces close doorways and windows in a building unless there are very many.
- **One collider per splat:** far too many, and faint splats would become solid.

## Limits of this test

- One outdoor scan. Closed rooms need SplatTransform's `--voxel-external-fill` instead of the floor fill, so the converter needs an indoor or outdoor choice or a way to detect it.
- The 1.5M level came from the sharpened Church archive. Levels from a normal conversion are not tested.
- The sizes assume 1 unit is 1 m, which fits the parked cars in Church. Scans at another scale need the voxel size scaled too.
- The 2 to 98% rule was checked against the splat positions, but the meshes were made with the fixed box.
- SplatTransform crops and writes meshes with X and Y negated compared with the PLY. The archive keeps PLY coordinates, so the converter must turn them back.

Test scripts and the unreduced mesh are in `outputs/Colliders` on the development PC. Scan: [Church ruin](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). A collider made from a scan falls under that scan's licence.
