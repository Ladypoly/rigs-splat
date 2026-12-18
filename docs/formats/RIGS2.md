# RIGS v2 · Progressive geometry

[Play the tree creature and branch](../../outputs/Progressive/Perch.html) · [Open the v1/v2 player](../../outputs/Progressive/Player.html) · [Compare the benchmark renders](../../outputs/Progressive/index.html)

The original clips and RIGS v1 kit remain available. V2 loads an animated preview and adds geometry in three further requests. Every level has the same timeline and supports independent seeking. The first pose includes the header, selected geometry and first motion page. All byte counts are payload bytes. Latency and rendering speed depend on the machine and connection.

## Results

| Clip | V1 file | V2 file | Saving | V1 first pose | V2 preview | V2 full first pose |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Robot | 924,812 | 597,291 | 35.4% | 759,639 | 77,333 | 454,578 |
| Nautilus | 598,365 | 404,709 | 32.4% | 597,906 | 60,820 | 404,250 |
| Tree creature | 1,855,846 | 1,216,010 | 34.5% | 1,762,630 | 171,511 | 1,140,677 |
| Creature with branch | 2,624,643 | 1,664,280 | 36.6% | 2,530,903 | 237,659 | 1,588,585 |

The robot and Nautilus were transcoded from the existing Matched and Refined v1 files. The new creature capture used 14 cameras at three poses and a separate three-camera evaluation rig. All v2 comparisons use the exact corresponding v1 file as input. For the branch shot 69,305 splats were added to 143,900 creature splats before encoding both versions.

| Subject PSNR vs Blender | V1 | Preview | Quarter | Half | Full |
| --- | ---: | ---: | ---: | ---: | ---: |
| Robot | 17.6420 | 16.3479 | 17.0439 | 17.4925 | 17.6420 |
| Nautilus | 17.5632 | 16.1471 | 17.0378 | 17.4903 | 17.5631 |
| Tree creature | 16.2725 | 15.9224 | 16.2527 | 16.3525 | 16.2721 |

RIGS was decoded to standard PLY and rendered through Gracia. Each row uses three held-out camera views for every pose at five settings, totaling 3,780 images. PSNR in dB covers the Blender foreground plus a five-pixel rim. Full-detail motion-compensated mean absolute error on a 0–255 scale changed from 9.18078 to 9.18103 for the robot, 5.75080 to 5.75085 for Nautilus and 6.33862 to 6.33991 for the creature. The tree half-detail score is slightly higher than full detail. Enlarged preview splats smooth the result, so a higher score can accompany less visible texture. The supplied tree file uses deformation. Its rigid motion fits are approximate and the surface matches used for temporal error inherit that approximation.

The additional branch shot has a separate [geometry and size report](../../outputs/Progressive/Perch/stats.json). Nine matched camera views at frames 253, 289 and 324 were inspected or generated for visual review. The branch shot is excluded from the three-clip PSNR table. [Blender example](../../outputs/Progressive/Perch/Blender_36_0.png) · [Decoded example](../../outputs/Progressive/Perch/v2_36_0.png)

## Tree capture and appearance

The Blender source is unchanged. Background Blender 5.2 ran with embedded scripts disabled. It reported invalid driver warnings on the baked rig. The evaluated meshes animate. We sampled source frames 253 through 324 at 24 fps and fitted 156 rigid regions over eight deforming meshes. Studio lighting replaces the original environment. The separate branch pass uses branch_01_GEO and samples its original rigid motion at all 72 poses. The maximum measured rigid fit error was 1.15 micrometres or less. Near and wide captures preserve detail near the creature and extend to the far end of the perch. The 28 listed cameras include 14 wide viewpoints. The branch and character use separate captures, so contact shadows are approximate.

The matte look originates in the appearance representation. Fusion averages colors over cameras and poses, giving one fixed RGB value per splat. Highlights and glints that move with the viewer are lost. The WebGL shader composites those colors directly. Frame 253, held-out view 1, had 77 pixels above 220 in display luma (0.2126 R + 0.7152 G + 0.0722 B) in Blender, zero in v1, zero in v2 and zero in WebGL. This one-frame diagnostic includes Cycles noise. It is separate from the benchmark. The current codec does not preserve materials, dynamic reflections or detailed facial deformation. The creature's mouth opening near the end is underrepresented.

## Play and build

The local HTML files have embedded payloads. For actual progressive network delivery run the built-in loopback server and open http://127.0.0.1:8794/ in a browser with WebGL 2 and DecompressionStream. Append `?level=1` to hold at preview, or use 2, 3 or 4. In Auto mode the player paints each layer before requesting the next. Switching back to a coarser level retains previously fetched data.

```powershell
python research/viewer.py outputs/Progressive/Perch.rigs --port 8794
# Stop the server with Ctrl+C before issuing the next command in the same shell.
python research/rigs2.py outputs/Robot.rigs my-robot.rigs
python research/viewer.py my-robot.rigs --offline my-robot.html
python tests/progressive_codec.py
```

The Python codec needs NumPy. The parity test also needs Node 22. In the full workspace, `research/tracking.py --rigs2` builds directly from fitted geometry. The standalone Python API accepts the same rows, motion matrices and camera metadata as v1. Use `rigs.encode(path, clip, rows, ids, groups, version=2)` or `rigs.Reader(path, level=1)`. The reader defaults to full detail. Reader.ids maps each row at any level back to the original persistent ID.

The workspace tests are `tests/progressive_quality.py`, `tests/progressive_player.cjs` and `tests/lighting.cjs`. They require the original captures and project dependencies. Browser tests verified v1 compatibility, byte-range playback, jumping to the last frame at preview, refinement while paused, cached level switching and offline playback. The last-frame seek added only 4,584 bytes on the robot, 459 on Nautilus, 10,556 on the creature and 10,613 with the branch. All decoded motion integers, RGB values, opacities and track assignments were checked against v1. Python and JavaScript agreed within 0.000004 on the sampled components at all levels. Tests sample every 97th splat across every pose.

## Format changes

RGS2 keeps the 12-byte prefix, JSON directory, independent zlib blocks and byte planes of RGS1. The magic is now ASCII RGS2. The header includes layers (disjoint splat counts), grid (three position denominators) and disc (Boolean). Sizes lists all geometry layers first, then motion pages. The original viewer can still play v1 files. Use the updated viewer for v2.

- For ID i, set g = floor(i/8) and lane = (i + 5g + floor(g/8)) mod 8. Lanes 0, 4, {2,6}, then all odd lanes form the four groups. Store each group in ascending ID order. Clips under eight splats have a single group. Cumulative levels restore ascending IDs and multiply the two tangent scales by sqrt(8), 2, sqrt(2) or 1 to reduce preview holes.
- Quantize the original unsigned position codes onto a detected coarse grid or 8,191 intervals per axis. Store modular unsigned 16-bit differences against the preceding row of that layer, starting from zero. Reconstruct the original coordinate range by rounding accumulated grid codes times 65,535 divided by the grid denominators, with ties to even. This step is lossy.
- Equal X and Y scales permit disc mode. Rotate local Z by the rest quaternion, flip the normal to positive Z, then divide by the sum of absolute components. Pack x+y and x−y as two unsigned bytes mapping −1 through 1 to 0 through 255. Reconstruct the unnormalized normal from the pair and z = max(0, 1−|x|−|y|), normalize, then rotate Z onto that vector. Twist around the normal has no geometric effect for these discs. Unequal tangent scales keep the v1 quaternion.
- Geometry stride is 20 bytes in disc mode or 26 otherwise. Position and log scale codes occupy the first 12 bytes. Orientation is followed by four unsigned bytes for R−G, G, B−G and alpha modulo 256, then a 16-bit track slot.
- Motion pages use the same seven 16-bit fields as v1. Subtract the preceding pose for the same track modulo 65,536 within each page. The first pose is absolute and each page decodes independently. This step is lossless.

The RIGS files and player are independent of Gracia MINT. All user-supplied assets remain local. The kit is for local evaluation.
