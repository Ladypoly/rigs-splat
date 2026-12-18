# RIGS v1

RIGS stores a set of persistent Gaussian splats and independently seekable blocks of rigid motion. A clip includes its calibration, geometry, material values, group assignments and motion. The Python codec needs NumPy. The browser decoder uses DecompressionStream and WebGL 2. Playback is independent of Gracia. A .rigs file requires a RIGS reader. It cannot be opened as a native Gracia MINT.

## Play a clip

Open [RIGS-player.html](../../outputs/RIGS-player.html) and select or drop [Robot.rigs](../../outputs/Robot.rigs) or [Nautilus.rigs](../../outputs/Nautilus.rigs). To play without a file picker, open [Robot-RIGS.html](../../outputs/Robot-RIGS.html) or [Nautilus-RIGS.html](../../outputs/Nautilus-RIGS.html). The local kit uses the same relative paths. Its example assets are for local testing. Check the original asset terms before sharing robot content.

To serve a single local file on loopback or build a self-contained HTML page, use Python 3 from the project or kit directory.

```powershell
python research/viewer.py outputs/Robot.rigs --port 8794
# Open http://127.0.0.1:8794/ and stop the server with Ctrl+C.
python research/viewer.py outputs/Robot.rigs --offline outputs/MyRobot.html
python research/viewer.py --player outputs/MyPlayer.html
```

The HTTP player requires byte range support with 206 and Content-Range responses. Its first pose needs the directory, all rest geometry and one motion block. The browser caches four motion blocks and a bounded set of decoded frames. Local standalone pages embed the whole clip. Use the file picker or HTTP mode for larger captures.

## Measured results

| Clip | Persistent splats | Tracks | Frames | Tracked .4dgs | .rigs | Change |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Reap the Whirlwind, Matched | 60,749 | 102 | 148 | 1,468,743 B | 924,812 B | −37.03% |
| Nautilus, Refined | 53,110 | 2 | 32 | 380,542 B | 598,365 B | +57.24% |

These files were migrated from the saved tracked rest geometry using the original capture matrices. The robot is 5.92 seconds at 25 fps. Its 737,961-byte geometry dominates first access. The prefix, directory, geometry and first 16 poses cost 759,639 bytes across four range requests. Seeking to frames 147 and 51 and returning to frame 0 increased the total to 783,315 bytes. Numbers exclude HTTP headers, HTML and JavaScript. At 179,006 bytes, the entire motion layer averages about 242 kbit/s over the clip after separating out the static data. This is a payload average, not measured network throughput.

Nautilus demonstrates the cost of the fixed geometry representation. Its rest geometry alone takes 589,838 bytes. Reducing the motion chunk size cannot close that gap. Geometry compression and progressive startup are the main opportunities for the next version.

### Robot quality

The original and new decoders each supplied static PLYs to the same Gracia GPU renderer. Each was scored against the original Blender reference from three held-out cameras across all 148 frames. Image PSNR uses the subject region with a five-pixel border. Temporal error uses 1,399,774 matched surface pixels. These scores assess the reconstruction and codec together. They do not measure native MINT or WebGL rendering.

| Metric | Matched .4dgs | RIGS v1 |
| --- | ---: | ---: |
| Subject PSNR, higher is better | 17.64206 dB | 17.64202 dB |
| Full image PSNR | 28.15510 dB | 28.15507 dB |
| Motion-compensated mean absolute error, lower is better | 9.17911 | 9.18078 |

See the [reference results](../../outputs/RobotComparison/results.json) and [RIGS results](../../outputs/RigsComparison/results.json). The scores are almost unchanged. Pixel-level agreement is not guaranteed. The JS and Python tests checked all 14 components of every 97th splat across every pose on both clips. Maximum absolute component difference was under 0.0000034.

## Write from a 3D application

Any adapter can call `rigs.encode(path, clip, rows, ids, groups, block=16)`. The output path must be unused. Only the optional project migration adapter imports fourdgs. For example, the following code generates a two-pose test clip with a single Gaussian.

```python
from pathlib import Path
import numpy as np
from rigs import encode, Reader

identity = np.eye(4)
move = identity.copy()
move[0, 3] = 0.4
clip = dict(name="Test", frames=2, fps=2, center=[0, 0, 0], radius=1,
            cameras=[], width=640, height=480)
rows = np.array([[0,0,0, 0.15,0.12,0.08, 0,0,0,1, 0.1,0.8,1,1]])
groups = [dict(id=10, matrices=[identity, move])]
encode(Path("test.rigs"), clip, rows, [10], groups)
assert np.allclose(Reader("test.rigs").frame(1)[0,:3], [0.4,0,0])
```

- Geometry is right-handed, Z up, in metres. The row number is the persistent identity. Each row has 14 values in XYZ, three positive standard deviations, XYZW unit quaternion and display RGB plus opacity in [0,1] order.
- Each entry of ids is the group's integer ID. Each group supplies one 4×4 affine matrix per frame. Matrices multiply homogeneous column vectors and map rest coordinates directly to world space. Rotations must be orthonormal with positive determinant. A pose is sampled at the midpoint of each frame interval.
- The player expects center and radius to describe the entire animated scene. Each optional camera has name, fx and a Blender-style 4×4 camera-to-world matrix c2w. The player assumes centered principal point and equal focal lengths. The current calibration is constant over the clip.
- v1 supports one rigid group per splat, fixed opacity, shape and RGB, and a constant frame rate. It does not encode soft skinning, births and deaths, varying materials, view-dependent color, audio or progressive geometry. No Unity decoder for RIGS is included.

## Binary specification

All integers are little-endian. The prefix is 12 bytes. Bytes 0–3 are ASCII RGS1, bytes 4–7 contain the unsigned 32-bit JSON length and bytes 8–11 contain its unsigned CRC-32 as returned by zlib. The following UTF-8 JSON directory is capped at 8 MiB.

The directory includes name, width, height, center, radius, orbitScale, cameras, frames, fps, count (splats), tracks (ordered group IDs), block (frames per motion block), bounds, motion and sizes. The sizes array lists stored byte lengths of the geometry block followed by each motion block. Absolute offsets are the prefix plus JSON length plus the sum of all preceding sizes. Motion block index is floor(frame / block) + 1 in the sizes array. The last block can be short.

Each block is an independent zlib stream with its standard Adler-32. Before compression, bytes are transposed into planes. For N records with stride S, byte j of record i goes to byte j×N+i. Decode by reversing this permutation. No padding or trailing data is required.

| Geometry field | Offset | Representation |
| --- | ---: | --- |
| Rest XYZ and natural log of three scales | 0 | 6 × uint16 using bounds |
| Rest orientation XYZW | 12 | 4 × int16 |
| RGB and opacity | 20 | 4 × uint8 divided by 255 |
| Track slot | 24 | uint16 index into tracks |

Geometry stride is 26 bytes. Motion stride is 14 bytes. Motion records are frame-major then track-major, including every track at every frame. The first six bytes are three uint16 translations using motion. The remaining eight bytes are four int16 quaternion components. Both bounds and motion contain a vector of minima and a vector of steps. Reconstruct each scalar as minimum + code × step. A constant channel has zero step. Exponentiate the three log scales. Divide signed quaternion components by 32767 and normalize. Pose centers with R × rest + translation and orientations by left-multiplying the rest quaternion by the pose quaternion.

## Project integration and tests

The following commands require the full project and its captures. The local kit contains the standalone codec, browser player, examples, metrics and parity test.

```powershell
$py = '.\.venv\Scripts\python.exe'
& $py research/tracking.py outputs/Motion outputs/NewTake --rigs
& $py research/rigs.py outputs/Matched outputs/RobotMotion outputs/Export.rigs --block 16
& $py tests/rigs_quality.py outputs/Export.rigs outputs/RobotMotion outputs/NewComparison
python tests/rigs_codec.py
npm run build:rigs
node tests/rigs_player.cjs
```

The tracking flag saves scene.rigs alongside the existing output from the fitted splats. The migration command needs the matching motion folder from the same capture. The parity test needs NumPy and Node 22. Browser tests use Puppeteer and PUPPETEER_EXECUTABLE_PATH.
