# Refitted detail levels

The reduced levels of Church, Haus and Lioness are now fitted to images of the full scan. The viewer draws the same number of splats and keeps about twice as much edge contrast.

The refitted Church has also run on Quest 2. Haus and Lioness have only been measured in Unity on PC.

## Quest 2, Church

Flow, Balanced, 750 px per eye, 18 December 2026. Four automatic 25-second routes in the order old, new, new, old. The battery went from 29 to 33 °C.

| Measure | Original | Refitted |
| --- | ---: | ---: |
| Frames per second | 71.8, 71.8 | 71.8, 71.8 |
| GPU time, mean (ms) | 10.49, 10.52 | 10.10, 10.07 |
| GPU time, 95th percentile (ms) | 11.4, 11.6 | 11.1, 11.2 |
| Frames slower than 48 fps | 0, 0 | 0, 0 |
| Most splats selected (cap 62,500) | 62,489 | 62,495 |
| Edge contrast, nine views | 29.3% | 73.3% |
| Pixels changing by over 5 levels | 84 | 92 |
| Pixels changing by over 20 levels | 1.3 | 7.6 |

The refitted scan is much sharper at the same speed. Detail changes are more noticeable: larger brightness jumps affect more pixels than before, though still under 0.002% of the image.

`tests/quest_refine_run.py` runs the comparison. The viewer draws nothing unless the headset counts as worn.

## PC results

750 × 824, Balanced detail, 50,000–62,500 splats. Edge contrast is the share of the full scan's edge strength that survives. Nine views per scan, none used in fitting.

| Measure | Church | Haus | Lioness |
| --- | ---: | ---: | ---: |
| Edge contrast, still | 31 to 76% | 37 to 69% | 33 to 75% |
| Edge contrast, moving | 31 to 72% | 33 to 64% | 30 to 70% |
| Edge contrast, close up | 37 to 70% | 35 to 56% | not measured |
| PSNR, still (dB) | 20.1 to 26.9 | 20.2 to 23.3 | 24.8 to 32.6 |
| Layers per pixel | 53.8 to 57.0 | 60.9 to 50.5 | 12.4 to 11.8 |
| Pixels changing by over 5 levels | 66 to 98 | 417 to 211 | 418 to 277 |
| Pixels changing by over 20 levels | 1.3 to 9.1 | 20.5 to 6.7 | 11.8 to 14.3 |
| Fades cut short in 25 s | 2 to 33 | 7 to 12 | 0 to 0 |
| Data read in 25 s (MB) | 31.6 to 31.5 | 51.7 to 45.8 | 9.3 to 9.2 |
| File (MB) | 2,066 to 2,065 | 455 to 682 | 307 to 307 |

- The peak selection was 62,500 or less in every run, including fades. The page memory on the GPU is a fixed pool and did not grow.
- The change counts compare the same camera pose before and after one update, out of about 500,000 pixels.
- Church changes are more visible than before, because its levels now carry more contrast. Transitions are not invisible on any scan.
- Church blends about 6% more layers, so it needs a Quest 2 timing check first.
- Close views: six of Church, eight of Haus. Fine gravel and distant stone still look streaky at this budget.

## What more sublevels cost

Haus and Lioness were also built with seven levels, each about twice the previous one, and fitted the same way.

| Measure | Haus, 4 levels | Haus, 7 levels | Lioness, 4 levels | Lioness, 7 levels |
| --- | ---: | ---: | ---: | ---: |
| File (MB) | 454 | 682 | 307 | 495 |
| Edge contrast, still | 68.3% | 69.0% | 75.2% | 76.3% |
| Edge contrast, moving | 60.3% | 64.3% | 70.2% | 72.1% |
| Edge contrast, close up | 53.6% | 56.3% | not measured | not measured |
| Pixels changing by over 5 levels | 180 | 211 | 277 | 249 |
| Level changes in 25 s | 2,493 | 4,771 | 882 | 1,728 |
| Data read in 25 s (MB) | 69.3 | 45.8 | 9.2 | 10.0 |
| Layers per pixel | 46.3 | 50.5 | 11.8 | 13.4 |
| Planning on the PC processor (ms) | 0.16 | 0.19 | 0.15 | 0.19 |

More levels make each change smaller but about twice as frequent, so they do not hide transitions by themselves. They do spend the budget better while moving and close up. Haus now uses seven levels. Lioness stays at four, because it gains 1 to 2 points for a 61% larger file.

A slower fade helps more. On Haus with four levels, 0.6 s instead of 0.37 s lowered the pixels changing by over 5 levels from 248 to 180. Church keeps 0.37 s: with 0.6 s it cut 127 fades short and changed only 4% fewer pixels.

### Church

Church was tested with 550,000 and 10 million splats added between its five levels.

| Measure | 5 levels | 7 levels |
| --- | ---: | ---: |
| File (MB) | 2,065 | 2,808 |
| Edge contrast, still | 75.9% | 73.8% |
| Edge contrast, moving | 72.2% | 70.5% |
| Edge contrast, close up | 69.9% | 71.7% |
| Pixels changing by over 5 levels | 98 | 80 |
| Pixels changing by over 20 levels | 9.1 | 6.1 |
| Layers per pixel | 57.0 | 63.1 |
| Planning on the PC processor (ms) | 1.84 | 2.15 |

Church stays at five levels. Seven gained 1.7 points close up and changed 19% fewer pixels, but lost about 2 points in the normal views, blended 11% more layers and added 743 MB. The seven-level fit started from the finished five-level one and ran 24,000 steps instead of 36,000, so part of the loss may be shorter fitting.

Spatial files over 2 GB now open in the viewer. Before this, offsets were limited to 2 GB.

Detail cannot exceed the scan. The finest level already holds every source splat.

## How it works

`tools/gs_import/refine.py` renders the full scan from 900 to 2,200 random cameras. It then optimises all reduced levels together, using random mixtures of levels like the viewer picks. Cells, splat counts and the file layout stay the same. Splats that end up nearly invisible are moved to where the error is largest, inside the same cell and level.

Fitting took 5 to 20 minutes per scan on the PC graphics card. Church needs the card to itself.

The archive header has two new optional fields. `fitted` turns off the size and opacity corrections the viewer applied to the old levels. `tiers` tells it which detail class an extra level belongs to. Archives without these fields render exactly as before.

**Compatibility:** Quest builds from before 18 December 2026, 13:40, predate both fields. They refuse the seven-level Haus file and show the other two with the old corrections. Install a new build before copying these files.

**Quest 2 status:** a build with both fields and the refitted Church are installed. The original stays in the same folder as `Church-Refit.old`. Haus and Lioness on the headset are still the original files.

**Licence:** fitting uses `diff_gaussian_rasterization` from Inria, which is licensed for non-commercial research. Check this before using the refitted files commercially. The viewer does not use it.

## Reproduction

The refitted files are in `outputs/Sharp` under their original names. The originals are unchanged, and the PC simulator prefers the refitted copy when it exists.

```powershell
python tools/gs_import/refine_scans.py Church outputs/Sharp/Church-Refit.rigs
python tools/gs_import/refine_scans.py Lioness outputs/Sharp/Lioness-Spatial.rigs
python tools/gs_import/refine_scans.py Haus outputs/Refine/Haus-Fit.rigs
python tools/gs_import/ladder.py outputs/Refine/Haus-Fit.rigs outputs/Refine/Haus-Start.rigs 100000 400000 1500000
python tools/gs_import/refine_scans.py Haus outputs/Sharp/Haus-Spatial.rigs --source outputs/Refine/Haus-Start.rigs
```

To measure, set `RIGS_CASES` to `Haus-Before|Haus|Spatial/Haus-Spatial.rigs;Haus-After|Haus|Sharp/Haus-Spatial.rigs` and so on. Run the Unity batch method `RigsV6.Editor.Checks.RefineAll` with `-force-d3d11`, then `py -3.12 tests/refine_report.py Haus-Before Haus-After` and `py -3.12 tests/refine_publish.py`. `tests/refine_close.py` picks the close Haus views.

The first Haus fit came from an earlier version of the script, so a rerun will be close but not identical.
