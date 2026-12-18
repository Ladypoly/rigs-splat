# Faster loading and unloading of chunks

While walking through Church, sharp detail arrived up to 4.5 seconds late. The player now loads it within 0.11 seconds on the same PC walk. The scan files are unchanged.

**Status:** measured on PC, player 0.1.8, 18 December 2026. The speed on Quest 2 and the look in the headset have not been checked yet.

## Causes

1. **A limit by count.** The player took at most 10 chunks per frame. Most chunks in Church are tiny, 16 splats at the first refined level, so a new view of 1,000 chunks needed over a second. Logs of an [earlier Quest 2 run](QUEST-FAR.md) show the same limit on the headset: nearly every frame with a backlog loaded exactly 10, and 26% of the frames on the route were waiting for chunks.
2. **Loading ahead stopped when the memory was full.** Old chunks were only dropped when a new one needed the room.
3. **Slow handling.** Each dropped chunk searched the whole scan, and unpacking checked and sorted the data byte by byte.

## What changed

- A frame takes up to 96 chunks or 4,096 splats, whichever comes first. Neighbouring blocks go to the GPU in one copy.
- Unpacking takes about half the time: 50 to 55 instead of 99 microseconds for a chunk of the second level on PC. The unpacked data is identical.
- Chunks for the place the head will reach in 40 frames load ahead, up to 48 per plan, plus the 8 that just missed the splat budget. Scans opened over a network keep the previous limit of 18, to save data.
- Chunks out of use for 16 plans are dropped early when room gets short. Finding them only looks at chunks in memory.
- Choosing what to load takes about a quarter less time in the slow frames.

The splat budget, the cap of 62,500 and the fades are unchanged.

## PC results, Church

750 x 824 per eye, a simulated 72 Hz clock. Waits are in frames, for chunks that were displayed in the end. The walk goes 8 scan units forwards and 6 sideways and back, at up to about 0.8 m/s, with the head turning.

| Measure | Walk before | Walk after | Device route before | Device route after |
| --- | ---: | ---: | ---: | ---: |
| Frames with chunks still to load | 56.8% | 17.6% | 30.6% | 12.4% |
| Wait for loading, 95th percentile | 125 | 5 | 25 | 3 |
| Wait for loading, longest | 328 | 8 | 67 | 4 |
| Wait until displayed, 95th percentile | 125 | 15 | 27 | 15 |
| Wait until displayed, longest | 328 | 57 | 69 | 69 |
| Wanted detail not on display | 10.1% | 3.9% | 2.3% | 1.0% |
| Main thread, 95th percentile (ms, Unity editor) | 9.7 | 7.5 | 9.8 | 7.5 |
| Data read (MB) | 20 | 45 | 24 | 50 |

What remains of the wait until display is room in the splat budget, not loading.

Three sets of quick head turns: the longest wait for loading fell from 35, 65 and 52 frames to 2, 5 and 3. Fades cut short rose from 685 to 1,374 in total. Pixels jumping by over 20 levels went from 33, 76 and 7 to 55, 34 and 0 per frame, so one set got worse and two got better.

The simulated worker always keeps up with the limits. On a headset it may not, so the gain there can be smaller.

## Sharpness and other scans

Edge contrast compared with the full scan:

| | Church | Haus | Lioness |
| --- | ---: | ---: | ---: |
| At rest | 75.6%, same | 68.6%, same | 75.2%, same |
| Close | 69.7%, same | 55.6%, same | not measured |
| Moving | 71.8 to 71.5% | 63.2 to 62.7% | 70.2%, same |
| Data read on the route (MB) | 32 to 59 | 44 to 125 | 9 to 31 |

Layers per pixel are the same on all three.

## Reproduction

Run the batch method `RigsV6.Editor.Checks.ChunkFlow` with `-force-d3d11` and `RIGS_LOG` set to a name, then `py -3.12 tests/chunk_report.py <name>`. `ChunkDecode` times the unpacking and prints a hash of the data. Both read `outputs/Sharp/Church-Refit.rigs` unless `RIGS_SCAN` names another file. `tests/quest_build_run.py` compares two builds on a Quest 2.
