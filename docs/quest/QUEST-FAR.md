# Flicker of distant parts

On Quest 2 the refitted Church only flickered on very far background elements. Two causes were found on PC and fixed in the player on 18 December 2026. The scan files are unchanged.

**Status:** the first fix was better in the headset, but the distance still flickered a little when the head moved. A second fix is measured on PC, and its speed on Quest 2. Nobody has judged its look in the headset yet.

## Second fix: head turns

The first check compared two selections of splats at the same pose, so it could not see anything that depends on the pose itself. Two more causes showed up when each image was turned back to the one before it.

1. **Size limit of large splats.** The shader fades out splats that cover over 8.5 to 15% of the picture. Perspective stretches a splat towards the edge of the view, so large sky splats faded out there and came back as the head turned. Past 8 to 12 scan units the limit now uses the angular size, which does not depend on where the head points.
2. **Late entry.** The visible cells are planned every six frames. In a quick turn a strip at the leading edge stayed empty until the next plan. Cells that the turn will bring into view within seven frames now enter early.

PC, five quick turns of 35 to 75 degrees in 0.45 seconds at three standing positions. Mean change per frame in brightness levels, after turning the image back and a light blur:

| Distance in scan units | Church before | Church after | Haus before | Haus after |
| --- | ---: | ---: | ---: | ---: |
| Under 12 | 0.68 | 0.41 | 0.50 | 0.45 |
| 12 to 30 | 0.96 | 0.44 | 0.85 | 0.74 |
| 30 to 80 | 2.14 | 0.50 | 0.70 | 0.65 |
| Over 80 | 0.54 | 0.23 | none | none |

Sharpness changes by at most 0.4 points on all three scans. The cost is more overlap in the picture: 60.7 layers per pixel instead of 56.2 in Church, 51.2 instead of 50.1 in Haus, the same in Lioness. Early entry also cuts more fades short in Church (685 instead of 241 in this test), which is included in the numbers above.

Quest 2, Church, Flow, Balanced, 750 px per eye. Four automatic routes in the order old, new, new, old, where old is the build with the first fix:

| Measure | Before | After |
| --- | ---: | ---: |
| Frames per second | 71.8, 71.8 | 71.8, 71.8 |
| GPU time, mean (ms) | 10.19, 10.09 | 10.44, 10.45 |
| GPU time, 95th percentile (ms) | 11.4, 11.4 | 11.4, 11.6 |
| Frames slower than 48 fps | 0, 0 | 0, 0 |
| Most splats selected (cap 62,500) | 61,547 | 61,974 |
| Edge contrast, nine views | 73.1% | 72.9% |

`RigsV6.Editor.Checks.FarTurns` renders the turns and `tests/far_turns.py` compares them. It needs the same debug line as below.

The sections below describe the first fix.

## Causes

1. **Splats larger than their cell.** The visibility test used a box around the splat centers. Sky and tree splats reach up to 20 degrees and more past it, so they vanished in one frame, without a fade, while still partly in view. Distant cells now use a box that includes the splat size. It is computed from the first level when the file opens.
2. **Budget changes with head motion.** The splat budget falls from 62,500 to 50,000 in motion and rises again at rest. Distant cells have the lowest rank, so they lost their level and got it back each time. They are now planned with a fixed budget of 54,000 and hold their level twice as strongly. Nearby cells take up the changes.

Distant means over 10 scan units. Past 7.5 units only the first two levels are used. Lioness has no such cells and is unchanged.

## Quest 2 speed, Church

Flow, Balanced, 750 px per eye, the same refitted scan with both builds. Four automatic routes of about 25 seconds on 18 December 2026, in the order old, new, new, old.

| Measure | Before | After |
| --- | ---: | ---: |
| Frames per second | 71.8, 71.8 | 71.8, 71.8 |
| GPU time, mean (ms) | 10.12, 10.12 | 10.20, 10.20 |
| GPU time, 95th percentile (ms) | 11.2, 11.3 | 11.4, 11.4 |
| Frames slower than 48 fps | 0, 0 | 0, 1 |
| Most splats selected (cap 62,500) | 62,495 | 61,547 |
| Edge contrast, nine views | 73.3% | 73.1% |
| Pixels changing by over 5 levels | 92 | 93 |
| Pixels changing by over 20 levels | 7.6 | 7.7 |

The last two rows cover the whole image on the moving route, so they do not show the change in the distance. `tests/quest_build_run.py` runs the comparison. The comparison was resumed once, because the log capture stopped during the third run.

## PC results, Church

Three standing positions, 24 seconds each, with sway and a head turn every four seconds. 750 x 824, left eye.

| Measure | Before | After |
| --- | ---: | ---: |
| Level changes past 12 units | 8,926 | 2,881 |
| Of these, undone within 5 seconds | 5,306 | 1,375 |
| Pixels changed over half a second at rest, 12 to 30 units (per 10,000, three positions) | 28, 116, 83 | 17, 67, 24 |
| The same, under 12 units | 124, 64, 41 | 184, 104, 56 |
| Pixels jumping in one frame at the border of the view, 30 to 80 units (per 10,000) | 8.5, 4.6, 3.2 | 1.8, 2.4, 3.2 |
| Pixels jumping in one frame on the whole route, over 20 levels | 9.1 | 9.0 |

"Changed" and "jumping" mean over 8 brightness levels unless stated. The under 12 units row is the cost: nearby parts now change about half as much again when the head comes to rest, through fades.

## Sharpness

Share of the full scan's edge contrast, nine views per scan.

| | Church | Haus | Lioness |
| --- | ---: | ---: | ---: |
| At rest | 75.9 to 75.6 | 69.0 to 68.7 | 75.2, same |
| Moving | 72.2 to 71.7 | 64.3 to 63.6 | 70.2, same |
| Close | 69.9 to 69.8 | 56.3 to 55.7 | not measured |

Layers per pixel fall slightly (Church 57.0 to 56.2, Haus 50.5 to 50.1). The cap of 62,500 splats holds on every route. Haus gains little from the fix because few of its pixels are distant.

Larger boxes for all cells were tried and dropped: they cost Haus 3.7 points of edge contrast in motion.

## Reproduction

Set `RIGS_CASES` to `Church-Far|Church|Sharp/Church-Refit.rigs` and `RIGS_LOG` to a name, then run the batch method `RigsV6.Editor.Checks.FarFlicker` with `-force-d3d11`, then `py -3.12 tests/far_report.py <name>`. The distance bands need a debug line in `Splat.shader` before `o.color` is set:

```hlsl
if(_FarView>0){float far=length(s.pos.xyz-cam.xyz);rgb=float3(far>12.,far>30.,far>80.);}
```

Declare `float _FarView;` with the other uniforms. Without this line every pixel lands in the wrong band, so add it in a test copy only. It is not in the shipped shader.
