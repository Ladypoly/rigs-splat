# RIGS v6 — hierarchical playback for animated splats

[Native Unity renderer](../guides/UNITY6.md) · [Direct3D 11 and Vulkan PC tests](../../outputs/UnityV6/native.html). The measurements below describe the original web renderer.

[Orbit the tree and branch](../../outputs/V6/Perch-v6.html) · [Compare with Blender](../../outputs/V6/index.html) · [Open a clip](../../outputs/V6/Player.html) · [Measurements](../../outputs/V6/study.json)

**The strongest gain comes from close views.** At 4× focal length, the quality preset improved PSNR in all 36 comparisons and reduced average absolute RGB error by 10.3%. At 1× it retained v5's image quality and submitted 181,632 to 193,280 splats. The tradeoff is storage. The full clip grew from 10,214,295 bytes to 23,099,951 bytes.

This is a WebGL 2 and WebXR prototype. The device target is standalone Quest 2 and newer. All measurements here came from a PC. No headset or native Unity runtime has been benchmarked.

## Try it

In the comparison, select a focal length and pose. Click an image to magnify the same area in all three panels. Switch between Quality and Mobile to inspect the tradeoff. The images use matched Blender cameras. The pose control samples 12 points in the animation.

The orbit player plays all 72 poses at a nominal 24 fps. Drag to rotate and scroll to move toward the subject. The lens control changes focal length without moving the camera. Leave geometry on Auto for adaptive detail. The other geometry settings limit available proxy layers. The separate budget control caps the number of submitted splats. Stereo is a side-by-side PC preview.

To test local byte-range delivery from the project or kit root, run `python research/viewer.py outputs/V6/Perch-v6.rigs --port 8794` and open [the local player](http://127.0.0.1:8794/). The server binds to loopback. The standalone HTML embeds all bytes and decompresses on demand. Only the HTTP path saves transfer by skipping unused pages.

## Results against Cycles

Each row aggregates 12 poses and three camera angles at 576 × 576, 512 samples per pixel. The 2× and 4× references are new Blender renders. Each PSNR uses pooled RGB squared error over the reference silhouette dilated by five pixels. The detail score is cosine similarity of high-pass luminance inside the subject. A higher score means a better match for the fine patterns in Blender.

| Focal length | V5 PSNR | V6 quality | V6 mobile | Detail v5 → quality | Peak quality draw |
|---|---:|---:|---:|---:|---:|
| 1× | 24.2535 | 24.2535 | 24.4632 | 0.553 → 0.553 | 193,280 |
| 2× | 24.1880 | 24.1825 | 23.3893 | 0.416 → 0.420 | 199,959 |
| 4× | 24.0571 | 24.6313 | 22.9506 | 0.217 → 0.336 | 200,000 |

At 4× the bark improved from 26.96 to 27.98 dB and the creature from 23.71 to 24.38 dB. The eyes improved by only 0.05 dB. Fine moss and bright reflections still differ from Blender. At 1× the mobile model scored slightly better in PSNR while losing fine texture and increasing mean absolute RGB error from 7.81 to 8.32.

The reference poses and angles were excluded from gradient fitting. The first renderer pass exposed a 0.11 dB regression at 1× and 0.06 dB at 2×. Those results informed the final level switch and the decision to fit the 50k tier separately. Treat these cameras as validation data. Each measurement waited for requested pages, used an independent camera selection with hysteresis disabled, and recorded the WebGL instance count. Playback can differ transiently during a page load or a camera move. Quality scores cover monocular renders, not headset optics or temporal flicker.

## From 384,500 samples to a bounded draw

1. **Fit persistent children.** Split 184,500 mesh samples into two barycentric positions in their own triangles. Retain the 15,500 branch-growth samples. The children inherit the v5 fit and share its animated support. Optimize color, gloss, ellipse and opacity for 48 passes on 60 ordinary and 84 magnified training views. Fit the 50k tier for 36 passes on all 276 training views. The 200,000 v5 proxies remain available separately.
2. **Partition once.** Recursively split along the longest spatial axis in the rest pose. Each of 3,125 terminal clusters covers 64 proxy IDs. The binary hierarchy retains this membership as the creature moves. Per-pose bounds include proxy and leaf centres, support quantization and four sigma of the largest preview footprint.
3. **Choose a shared cut.** Reject a subtree only if both eyes miss it. Complete each coverage level before ranking local upgrades by projected mean radius. A second gate uses the geometric mean of the training cameras' pixel densities, about 105.5 pixels per scene unit. Hysteresis favors existing selections. Whole clusters swap without drawing parents over their children. Unavailable pages fall back to proxies. The draw count includes any occluded candidates, so it bounds the visible count conservatively.
4. **Sort and render.** Expand only the chosen attributes. Stable counting sort uses 8,192 depth bins and a shared view direction. Both eyes use the same buffer with separate viewport, asymmetric projection and shading. One selected splat can be rasterized once per eye. Fill cost and blending still matter.

The hierarchy runs on the CPU. The renderer uses instanced translucent quads. It does not implement GPU occlusion, continuous blending between levels or arbitrary-size out-of-core playback. Touched detail pages stay cached for this clip. Further work should measure temporal popping, overdraw and sustained headset timings before increasing the mobile cap.

## RGS6 directory

The existing 12-byte RIGS prefix carries magic `RGS6`, JSON length and CRC32. Blocks use the existing byte-plane shuffle and deflate encoding. For this 72-pose asset the stream contains the following data.

| Blocks | Purpose | Bytes |
|---|---|---:|
| Header | Directory, cameras and hierarchy settings | 17,061 |
| 0–77 | Exact v5 atlas, four progressive layers, prediction tree and poses | 10,198,956 |
| 78 | Spatially sorted uint32 proxy IDs, high bit for two children | 312,345 |
| 79–150 | One bounds block per pose, six uint16 coordinates and a radius estimate per cluster | 2,492,770 |
| 151 | Fitted 50k records in ascending proxy order | 1,113,339 |
| 152–347 | 196 independently addressable leaf pages, up to 16 clusters per page | 8,965,480 |

The first 25k preview at pose zero requires 1,927,328 payload bytes before prefetch. The desktop player requests at most six leaf pages concurrently. The new reader opens v1 through v6. Earlier readers cannot decode RGS6. The encoder currently targets this mesh-derived fit. Recorded camera tracks still use their v5 pipeline.

## Quest baseline and verification

An immersive WebXR session uses a worker with the first three progressive layers, the fitted mobile tier, a 50k maximum and 0.75 framebuffer scale. Light mode lowers the cap to 25k. Under this profile the worker skips the dense child pages. It decodes, selects and sorts at up to the source cadence. The main thread submits the latest buffer for each eye at each available XR frame. Slow decoding can reduce animation speed. The desktop mobile comparison uses the full directory with the same 50k ceiling. Different eye frusta and loaded geometry can produce different cuts.

The PC test used simulated XR poses with two asymmetric projections, the real worker and WebGL draws. It checked differing left and right images, equal instance counts and at most one upload per stereo frame in both offline and range modes. A separate 72-pose, four-budget Node sweep checked 288 stereo cuts. See [CPU timings](../../outputs/V6/cuts.json). These timings include selection and expansion only. They exclude sorting, transfer, rasterization, headset compositing and thermal behavior. A device run should record frame-time percentiles, missed refreshes, worker lag, memory and sustained heat at 25k and 50k.

## Reproduce in the development workspace

Use the existing v5 fit and training assets. Run the new Blender capture in a background process on the supplied scene. It makes no scene saves. Use the OpenEXR environment for targets and scoring, and the CUDA environment for fitting. The browser scripts require Puppeteer, esbuild and an installed browser.

```powershell
blender --background --disable-autoexec tree_creature_v2.blend --python-exit-code 1 --python research/v6_capture.py
.\.venv\Scripts\python.exe research/v6_train.py --targets
python research/v6_train.py
python research/v6_train.py --mobile
npm run build:rigs
python research/v6_codec.py
node tests/v6_cut.mjs
node tests/v6_browser.cjs v5 v6 mobile
.\.venv\Scripts\python.exe research/v6_score.py
node tests/v6_stream.cjs
node tests/close_orbit.cjs --v6
python research/v6_publish.py --publish --package
node tests/v6_dashboard.cjs
```

[Previous cluster study](../history/GS-CLUSTER-LOD.md) · [XR viewport reference](https://developer.mozilla.org/en-US/docs/Web/API/XRWebGLLayer/getViewport) · [XR projection matrices](https://developer.mozilla.org/en-US/docs/Web/API/XRView/projectionMatrix)
