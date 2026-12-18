# RIGS v4 Adaptive for Unity

**Implementation update** · [The native Unity v6 renderer](../guides/UNITY6.md) includes a URP Render Graph feature, GPU cluster selection, sorting and a single-pass stereo draw. [PC verification results](../../outputs/UnityV6/native.html) cover the tree creature with its branch. The remainder of this document records the earlier design plan.

[The cluster LOD study](GS-CLUSTER-LOD.md) measures which groups of splats a renderer could skip before sorting. The [recorded-video workflow](STEREO.md) adds track resets to respect during interpolation and culling.

**Implementation plan · Unity 6 URP · 200,000 splats per clip**

The first milestone is a Unity scene where you can drag in the tree creature, press Play, orbit freely, and scrub all 72 poses while the branch stays attached and highlights move across the eyes. The same component should open a local file or a URL, show a preview quickly, and refine it during playback.

[Watch the target clip](../../outputs/Detail/protected-32.html) · [Compare with Blender](../../outputs/Detail/index.html) · [Read the wire format](../formats/RIGS4.md) · [Review the adaptive fit](DETAIL.md)

## What we have

[Unity/SplatRig.cs](../../research/unity/SplatRig.cs) captures calibrated views. Playback needs a separate runtime. The [WebGL player](../../web/rigs-player.js) is the reference implementation and the existing [adaptive clip](../../outputs/Detail/protected-32.rigs) is the first test asset. Adaptive describes how the encoder distributed and fitted the splats. The file still uses the RGS4 decoder.

The proposed package owns its decoder, streaming and shaders. Gracia is a reference for the convenient Unity player experience. A project using this package will load `.rigs` directly, with no MINT conversion or Gracia runtime dependency. The first release targets a Windows x64 standalone player, Direct3D 12, a single perspective camera, and one visible animated clip. Pin the exact Unity 6 editor and URP package versions in the test project before implementation.

## How this differs from Gracia

| Decision | [Gracia Unity package](https://marketplace.unity.com/packages/sdk/gracia-3dgs-4dgs-885433) | Proposed RIGS player |
|---|---|---|
| Availability | Published Unity 6 URP package | Design and WebGL reference player |
| Inputs | Local MINT, PLY and SOG, plus HTTP(S) MINT | Local or HTTP range requests for RGS4 files, with 25k, 50k, 100k and 200k layers for this clip |
| Unity integration | Timeline, Transform, scene depth, visibility masks and compositor materials | Start with Transform, playback controls and opaque depth testing. Add Timeline later. |
| Target hardware | Desktop, mobile, XR and AR on supported platforms | Windows x64, D3D12, one perspective camera and one clip first |
| Tree creature | Test the 122.26 MB MINT export in Unity | Keep the 9.41 MB RIGS file and its fitted reflection maps |

Use Gracia first if the priority is getting an existing MINT video onto a supported Unity target. Build RIGS if the priority is streaming this project's compact assets directly and preserving their lighting. The [image comparison](MINT-LIGHT.md) uses Python and WebGL. Neither Unity path has been benchmarked here. The sizes describe these two exports, and the MINT result depends heavily on our choice of explicit rotations.

## PLY, SOG and additional formats

The [multi-format import plan](../guides/GS-IMPORT.md) extends the desktop roadmap. Design the render interface in phase 2 for both independent Gaussians and surface-bound RGS4 clips. Then add Gaussian PLY and SOG as the first importers. Reuse culling, sorting and blending while keeping SH and atlas shading separate. Offer an optional Adaptive bake when a source has reliable surface correspondence. The schedule below covers the original RGS4 player only.

## The key optimization

For [RGS5](../formats/RIGS5.md), extend the surface record by four bytes after the color keys. Decode major and minor scale, triangle-relative roll and opacity in the reconstruction kernel. Keep the original v4 path for legacy assets. [The updated WebGL reference](../../web/surface.mjs) and [v5 study](../../outputs/V5/study.json) provide a second acceptance fixture. The estimates below describe v4.

**Keep the splats on the GPU. Upload only the moving support vertices.** The creature and branch have 200,000 persistent splats bound to 58,021 support vertices. Once per source pose, decode the compact vertex data on a worker and upload it in one batch. The GPU reconstructs the splats. A camera move updates projection, shading and sorting even when playback is paused.

| Tree creature budget | Amount | Why it matters |
|---|---:|---|
| Entire file | 9,411,441 bytes | 3 seconds at 24 source fps |
| Initial preview | 1,479,301 bytes | Header, atlas, first 25k layer, parent table and first pose |
| First full-detail pose | 4,628,173 bytes | Before animation prefetch |
| Largest uncached seek | 1,136,397 bytes | Seven pose blocks with shared data loaded |
| Packed support upload | 464,168 bytes per pose | 11.14 MB/s at 24 fps |
| Expanded 16-float splat upload | 12,800,000 bytes per pose | 307.2 MB/s at 24 fps |

By byte count, this design transfers **27.6× less data per source pose** than uploading the expanded WebGL rows. Unity playback speed still needs to be measured. File and range counts come from [decoder parity](../../outputs/Detail/parity.json) and the [seek study](../../outputs/Detail/study.json).

## Package and player experience

Create an embedded UPM package under `Packages/com.rigs.player` in the test project. Keep the CPU decoder free of Unity dependencies so its tests can run outside the Editor.

| Component | Responsibility |
|---|---|
| `RigsClip` and importer | Read the directory, show duration, counts, bounds and preview. Preserve the compressed file as a streamable asset in the build. |
| `RigsPlayer` | Select asset, file or URL. Expose play, pause, loop, speed, time, seek, detail ceiling, auto-refine and buffering events. |
| `RigsStream` and `Rgs4Decoder` | Read ranges, validate blocks, schedule pose dependencies, pool buffers and publish completed poses. |
| `RigsRendererFeature` | Register visible players, dispatch compute work and draw sorted quads in URP. Share decoded poses across cameras. |
| Sample scene and diagnostics | Supply orbit controls, an opaque occlusion test, camera presets, timeline scrubber, visible count, bytes received, cache hits, decode time and GPU timing. |

Use the GameObject transform for placement, rotation and uniform scale. Offer an explicit choice of clip origin or orbit target as pivot. Start with the existing capture adapter’s mapping from Blender XYZ to Unity XZY. Validate it with asymmetric axis markers and camera reprojection. Transform the reflection direction back into the original clip basis before sampling the atlas.

## Streaming and decoding

1. **Validate once.** Read the 12-byte prefix and CRC-protected UTF-8 JSON directory. Reject invalid counts, nonfinite bounds, overflowing offsets, inconsistent block lengths and unsupported versions before allocating. Limit the header to 8 MiB and the clip to 200k splats. Match [rigs.mjs](../../web/rigs.mjs) and test malformed input separately.
2. **Load the first view.** Request blocks 0, 1, 5 and 6 for the atlas, first layer, parent distances and frame zero. Use bounded zlib decompression with exact output sizes, reverse byte planes and restore the modular color predictors. Verify the inflater on both Editor and IL2CPP builds. The fixture has six RGB keys and 29 bytes per splat. Read the actual stride from the key count.
3. **Decode poses off the main thread.** Follow [temporal.mjs](../../web/temporal.mjs) exactly. Undo zigzag and XYZ parent differencing in parent order, then add rounded integer endpoint predictions. Preserve 16-bit position and 8-bit octahedral normal wraparound. Pack each vertex into two 32-bit words. Parallelize independent block inflation first, keeping the parent pass sequential until profiling justifies more complexity.
4. **Schedule for playback.** Prioritize the requested pose, then the next three source poses and missing detail layers. Deduplicate shared requests. Keep a bounded cache of 25 decoded poses for this 24-frame span, about 11.60 MB packed. On seek, compute the dependency set in advance, fetch independent ranges concurrently and discard stale completions using a generation counter. Show the previous complete pose during stalls. Never draw partial pose data.
5. **Refine atomically.** Preserve original stable IDs using the exact layer selection in the JS reader. Append newly decoded layer records to a resident GPU buffer and retain an ID mapping. Switch the active count and footprint multiplier together at a frame boundary. Start at 25k, then 50k, 100k and 200k. Default to full quality when loaded. Make automatic performance-driven reductions opt-in.

For HTTP, verify 206 responses, exact Content-Range and consistent file identity. Handle 200 responses with one bounded full download for small clips or a clear range-support error. Test against the existing local server from the repository root.

```powershell
python research/viewer.py outputs/Detail/protected-32.rigs --port 8837
```

Set the sample player's URL to `http://127.0.0.1:8837/scene.rigs`. Exercise file and HTTP paths with identical fixtures.

## GPU rendering

Record a URP Render Graph feature after opaque geometry and sky, before regular transparents. Declare every buffer read and write, including the indirect arguments. Unity documents the [compute pass workflow](https://docs.unity3d.com/6000.0/Documentation/Manual/urp/render-graph-compute-shader-run.html) and [structured buffer layout](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/GraphicsBuffer.Target.Structured.html).

1. **Reconstruct.** A compute thread per active splat gathers three vertices, applies the stored barycentric binding, interpolates normals, calculates radius from deformed triangle area, and blends the squared base-color keys. Retain the reference thickness of 0.12 times the radius and the level-dependent radius multiplier. Cache these camera-independent results until the pose, geometry level or playback time changes. Start with exact 24 fps stepping. Add optional interpolation between adjacent decoded vertex poses after parity passes.
2. **Project and shade.** Transform each disc into camera space. For equal tangent radii, form covariance directly as `r²(I − (1 − 0.12²)nnᵀ)`. Apply the camera projection Jacobian and reference pixel filter. Reject off-screen and near-plane footprints before division. Port both smooth fades from [display.js](../../web/display.js) to prevent the full-screen orbit artifact. Evaluate reflections once per visible splat with the material index, gain and two adjacent incidence layers. Use a linear UNorm texture array, horizontal wrap, vertical clamp and the same square-root decoding as WebGL.
3. **Sort.** Compact visible IDs on GPU. Begin with the reference 8,192 depth buckets and original ID as tie-breaker. A 13-bit depth key plus 18-bit ID fits one 32-bit key. Sort far-to-near using GPU radix passes. Keep indices and counts on-device. Reuse the sorted result only when the camera, clip transform, active level and pose are unchanged.
4. **Draw.** Submit one indirect procedural draw per camera using six vertices per visible instance. Use a three-sigma quad, Gaussian alpha, premultiplied blending, opaque depth testing and no depth writes. Respect reversed Z and the active render target orientation. The first pass approximates depth by splat center. Transparent interleaving and multi-clip sorting need separate tests. See [Unity indirect draw arguments](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Rendering.CommandBuffer.DrawProceduralIndirect.html).

For image parity, render into a display-space test target with post-processing and MSAA off. Also test a production linear-color path against bright and dark opaque backgrounds. WebGL blends display-encoded colors. A linear URP scene can differ even with correct geometry. Save both sets of results and avoid double gamma conversion.

## Delivery order

Estimates assume one graphics engineer with a working Unity project and access to a desktop GPU. The ranges are planning estimates, not measured development times.

| Phase | Effort | Exit test |
|---|---:|---|
| 1 · Decoder and fixture | 2–3 days | Decode frame 0, the last frame and random seeks locally. Verify all integer fields and IDs against the JS reader. |
| 2 · First playable scene | 3–5 days | Show frame 33 of the creature at 200k with oriented discs, active reflections and correct opaque occlusion. Orbit, then play all 72 poses. |
| 3 · GPU optimization | 3–5 days | Replace temporary CPU ordering with device culling, sorting and indirect draw. Profile upload, projection, sorting and overdraw separately. |
| 4 · Progressive streaming | 2–4 days | Show preview first, seek before refinement completes, survive cancellation, play a loop and recover from a simulated network stall. |
| 5 · Package and quality checks | 2–4 days | Import into a clean URP project, build standalone, run image and memory tests, document controls and measured limits. |

**Allow 12–21 engineering days for the first desktop release.** After that, prioritize stereo XR, Timeline integration and multiple clips according to the actual deployment target. XR should share reconstructed poses while using eye-specific projection, reflection and visibility tests. Separate per-eye sorting is the quality baseline. Benchmark shared sorting only after measuring stereo artifacts.

## Acceptance criteria

These are proposed targets. No Unity playback benchmark has been run yet.

- **Correctness.** Use [the JS parity harness](../../tests/temporal.mjs) as the fixture generator. Compare 72 poses at four levels, including shuffled seeks. Require exact integer poses and stable IDs. Allow at most 0.1 mm center deviation in clip space after float reconstruction. Validate channel order and atlas orientation independently.
- **Visual quality.** Compare all 36 matched 576 × 576 cameras using the same subject mask as [surface_score.py](../../research/surface_score.py). Baseline WebGL scores are 22.74 dB, RGB error 10.06, 53% highlight recall and four spill pixels. Target within 0.2 dB and three percentage points of highlight recall. Inspect direct Unity-to-WebGL difference images and flag localized failures even if aggregate scores pass.
- **Close orbit.** Replay all eight close views and home from [the orbit regression](../../tests/close_orbit.cjs) at 25k and 200k, including frame 33 at 337°. Confirm no full-screen obstruction, no disappearing subject and no clipping of normal views.
- **Streaming.** Confirm the first preview requests 1,479,301 payload bytes before prefetch. Jump to zero-based frame 26 with only shared data resident. Its seven pose blocks are 24, 25, 26, 27, 30, 36 and 48. Expect 1,136,397 bytes. Confirm switching detail never refetches resident layers.
- **Efficiency.** Target 60 Hz presentation at 1920 × 1080 with all 200k splats on the project RTX 4090, measured in a standalone build. Aim for p95 below 4 ms of GPU time and 1 ms of main-thread work attributable to the player. Budget 64 MiB GPU allocations for one clip and camera, excluding URP-owned targets. Target zero steady-state managed allocations and zero per-frame CPU readbacks. Log missed source poses, overdraw and p50/p95/p99 timings over 60 seconds after warm-up. Repeat on the intended minimum-spec device before promising hardware support.

**First build decision.** Start with local decoding and a fixed-camera reference frame. That isolates coordinate, projection and lighting errors before adding asynchronous streaming and GPU sorting.
