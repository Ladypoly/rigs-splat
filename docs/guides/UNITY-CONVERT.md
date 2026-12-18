# Converting inside Unity

The converter is the [RigsConverter](../../packages/RigsConverter/README.md) plugin.

**RIGS → Convert...** turns a splat file into a `.rigs` archive. PLY and SPLAT run entirely in C#. Other formats use an installed tool, listed in the [converter guide](../../packages/RigsConverter/README.md#use).

Everything below was measured on PC on 18 December 2026. No archive from this converter has run on Quest 2.

## Speed

| Scan | Splats | Time |
| --- | ---: | ---: |
| Haus | 3,000,000 | 6 s |
| Church ruin | 23,925,644 | 21 s |
| MMA (MINT, through Python) | 1,619 frames | 118 s |

These times, and the sharpening times of about 10 minutes for Haus and 7 minutes for a scan of 1.4 million splats, were measured at full speed on an RTX 4090. By default the converter leaves room for other programs. Sharpening then took 17 minutes for the scan of 1.4 million splats and 18 minutes for a 23.9 million splat Church archive, which used 15.3 GB of graphics memory.

## Quality

Same nine views, splat budget and score as [the refit report](../quest/QUEST-REFINE.md). Edge contrast is the share of the full scan's edge strength that survives. Higher is better for both scores.

| Scan and converter | Edge contrast | PSNR (dB) | Layers per pixel |
| --- | ---: | ---: | ---: |
| Haus, earlier Python | 36.7% | 20.2 | 60.9 |
| Haus, Unity | 46.6% | 20.7 | 42.8 |
| Haus, Unity with Sharpen | 59.7% | 22.3 | 39.2 |
| Lioness, earlier Python | 33.3% | 24.8 | 12.4 |
| Lioness, Unity | 36.1% | 24.1 | 10.1 |
| Church, earlier Python | 31.1% | 20.1 | 53.8 |
| Church, Unity | 33.6% | 19.7 | 64.3 |

- The refitted Church, Haus and Lioness files in `outputs/Sharp` remain the best versions, at 69 to 76%. Their cameras were chosen by hand for each scan.
- The Haus and Lioness sources were rebuilt from the finest level of the existing archives, because the original Haus PLY is no longer at its old path. The two reduction weights were chosen on these same Haus and Lioness views.
- For the Lioness comparison, the archive header was given the center and radius of the earlier file so that both were drawn from the same camera.
- Church blends about 20% more layers than the earlier file, which may cost frame rate on Quest 2.

## How it works

The scan is split at the median into 256 to 16,384 cells of up to about 3,000 splats. Each cell gets four levels. The totals are 50,000, 200,000, a middle value and every usable splat. A level is made from the next finer one by joining the pairs of neighbours that change position and color least. The joined splat keeps their combined shape and average color.

Splats with invalid numbers are left out and counted in the log. Harmonics below degree 2 are padded with zeros in spatial archives. A fourth degree is dropped.

## Limits

- Scans under 750,000 splats use the static format, which draws at most 200,000 splats on PC and 50,000 on Quest. The current player rejects smaller spatial files.
- The window previews still scans. Animated MINT clips play in the simulator.
- The MINT floor normal and center default to the MMA clip. Set them for other clips.
- KSPLAT is passed to the reader but has not been tested.

## Tests

The plugin was also tested in an empty Unity 6000.3.21f1 project without the player: dropping files, the queue, cancelling, and converting PLY, SPZ and SOG with the included reader.

`RigsV6.Editor.Checks.ConvertChecks` covers harmonics of every degree, both archive types, scaling, broken input, cancelling, and keeping an existing file after a failure. `Checks.ConvertFiles` converts the files listed in `RIGS_CONVERT` and saves two pictures of each still scan. PLY, SPLAT, SPZ 3 and 4, SOG and compressed PLY files were converted this way.
