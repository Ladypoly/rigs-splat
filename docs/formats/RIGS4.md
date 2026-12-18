# RIGS v4 · Lossless temporal compression

[Play the tree creature](../../outputs/Temporal/Perch-v4.html) · [Compare v3, v4 and Blender](../../outputs/Temporal/index.html) · [Open a clip](../../outputs/Temporal/Player.html) · [Measurements](../../outputs/Temporal/metrics.json)

This is the same 72-frame creature and moving branch from the v3 study, covering Blender frames 253–324 at 24 source fps. The 200,000 persistent splats include 165,391 on the creature and 34,609 on the branch. All four progressive levels use subsets of the same IDs. The 42,521 mesh vertices are interpolation inputs and never draw as splats.

## Measurements

| Measurement | v3 | v4 |
|---|---:|---:|
| Complete clip, bytes | 24,730,624 | 7,703,558 |
| Motion, including the v4 parent tree | 20,198,903 | 4,270,870 |
| Header, lighting and splat layers | 4,531,721 | 3,432,688 |
| First pose at 25k, before prefetch | 1,433,991 | 1,277,310 |
| First pose at 200k, before prefetch | 4,812,788 | 3,692,718 |
| Subject PSNR against Cycles | 21.45 dB | 21.45 dB |
| Mean absolute RGB error, 0–255 | 11.39 | 11.39 |
| Silhouette spill pixels across 36 images | 4 | 4 |

The complete clip shrank by 68.9%. Motion shrank by 78.9%. Reversible color prediction and vertex reindexing also contributed to the file savings. These sizes apply to the binary .rigs files. The standalone HTML embeds a base64 copy, while the ZIP includes both the clip and the visual study.

We decoded every pose in shuffled order at 25k, 50k, 100k and 200k. IDs, the reflection atlas and all 16 float channels of every decoded splat matched byte for byte. Sequential full-detail decoding requested every block once. Two fresh sets of 36 WebGL renders at 576 × 576 pixels were compared to each other and to the original scored v3 images. Every RGB pixel matched, so the v3 measurements apply exactly. PSNR and RGB error cover the subject and a five-pixel rim. Spill counts pixels with any channel above 25 more than three pixels beyond the Cycles silhouette. These are measurements of one asset.

Lossless here means exact reproduction of the decoded v3 splats. The original approximation to Blender remains, including missing particle moss and some fine highlights. Each splat carries a material index and gloss gain. Its animated normal and view direction sample a shared, fitted reflection atlas embedded in the clip. This recreates the captured studio lighting. Normal v4 playback always uses the directional response.

## Streaming tradeoff

We tried independent poses and intervals of 4, 8, 12, 16, 18, 24 and 32. The 24-frame interval gave the smallest pose payload in this test. Frames 0, 24, 48 and 71 are independently coded. The player can calculate every dependency before making requests, fetch them in parallel, and reuse decoded poses. A cold jump with the shared data loaded costs 723,047 pose bytes on average. The largest jump, to zero-based frame 26, needs seven blocks totaling 899,200 bytes. V3 needs one 281,006-byte block for that pose. The 8-frame option reduces the maximum to 699,501 bytes and adds 912,080 bytes to the pose payload. Shorter intervals can suit frequent random seeking.

## Reuse

Use the included HTML directly, or serve only this clip from the project or extracted kit with Python.

```powershell
python research/viewer.py outputs/Temporal/Perch-v4.rigs --port 8837
```

Open http://127.0.0.1:8837/ or use /?level=1 to hold preview detail. The supplied WebGL player accepts RGS1 through RGS4. Older embedded players cannot open RGS4. This release targets the RIGS player. Native MINT and Unity decoding are outside this build.

To convert another four-layer RGS3 clip with up to 200,000 splats, install NumPy and SciPy and choose an unused output path. The offline encoder analyzes the entire take in memory and needs stable v3 surface indices. It does not require the Blender scene or another training run.

```powershell
python research/temporal.py input.rigs compressed.rigs --span 24
python research/viewer.py compressed.rigs --offline compressed.html
```

## Format

RGS4 uses the RIGS 12-byte prefix, JSON directory with CRC32 and individually deflated blocks with byte planes. All multibyte integers are little-endian. The directory adds span in the range 2–32. Blocks in order are the unchanged HDR atlas, four progressive attribute layers, one uint16 parent distance per support vertex, then one pose block per frame.

Unused support vertices are removed. A minimum spanning tree favors neighbors with similar motion. Depth-first ordering puts every parent before its children. The root has distance zero. Each attribute record retains the v3 fields with remapped triangle indices. RGB becomes (R−G, G, B−G) modulo 256, then later color keys subtract the first transformed key.

Recursively split each interval at the floor midpoint. An interior frame predicts the five integer channels of each vertex by linearly interpolating the enclosing reconstructed endpoints, rounding half upward. Boundary frames predict zero. For XYZ, subtract the parent’s temporal residual from each child’s residual before encoding. The two octahedral normal channels use temporal prediction alone. Store signed modular values using zigzag in three 16-bit and two 8-bit fields. Reverse spatial differencing before adding the temporal prediction. Keeping all operations in integer space avoids drift.

## Repeat the study in the full workspace

Use the original v3 study data, Python with NumPy, SciPy and Pillow, Node with Puppeteer and esbuild, and a WebGL-capable browser. Set PUPPETEER_EXECUTABLE_PATH if needed. The portable ZIP contains the player, transcoder, comparison and measurements. The original v3 data and benchmark scripts live in the workspace.

```powershell
npm run build:rigs
python research/temporal.py
python research/viewer.py outputs/Temporal/Perch-v4.rigs --offline outputs/Temporal/Perch-v4.html
python tests/temporal_spans.py
node tests/temporal.mjs
node tests/surface_browser.cjs --temporal
python research/temporal_study.py --package
node tests/surface_stream.cjs --temporal
```

The default encoder creates a new file and refuses to overwrite an existing clip. Skip the encode step if the final file is already present.
