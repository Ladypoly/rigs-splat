# Range and FOV detail priority

The menu has a **Detail** row for spatial scans. It decides where the shared 50,000–62,500 splat budget goes. It does not raise the budget.

- **Balanced** is the default. Its selection is unchanged.
- **Range** gives distant surfaces more detail and takes it from nearby ones.
- **FOV** spreads detail towards the edges of the view and takes a little from the centre.

Everything below was measured on PC. Nothing has run on Quest 2, and no APK with this option has been built.

## Results

Edge contrast kept from the full scan, in percent. Higher is better. Nine views per scan, 750 × 824.

| Scan | Area | Balanced | Range | FOV |
| --- | --- | ---: | ---: | ---: |
| Church | Whole view | 31.05 | 30.58 | 31.19 |
| | Far third | 32.38 | 32.70 | 32.41 |
| | Near third | 27.84 | 26.18 | 27.82 |
| | Outer edge | 27.90 | 26.69 | 28.19 |
| Haus | Whole view | 36.67 | 37.53 | 37.93 |
| | Far third | 33.26 | 37.33 | 35.28 |
| | Near third | 35.39 | 33.29 | 36.24 |
| | Outer edge | 31.14 | 31.47 | 33.00 |
| Lioness | Whole view | 33.30 | 32.52 | 33.65 |
| | Far third | 32.68 | 33.12 | 32.78 |
| | Near third | 35.92 | 33.73 | 36.29 |
| | Outer edge | 14.44 | 16.64 | 17.39 |

Range is worth using on Haus. On Church and Lioness it gains 0.3 to 0.4 points in the distance and loses about 2 nearby. FOV scored higher than Balanced over the whole view on all three scans, by 0.1 to 1.3 points.

## Stability and load

25 second route, 1,800 updates. The change counts come from 144 pairs at a fixed camera pose.

| Scan | Measure | Balanced | Range | FOV |
| --- | --- | ---: | ---: | ---: |
| Church | Pixels changing by over 5 levels | 65.9 | 77.4 | 85.3 |
| | Fades cut short | 2 | 116 | 59 |
| | Layers per pixel | 53.8 | 56.5 | 53.5 |
| Haus | Pixels changing by over 5 levels | 416.6 | 423.6 | 392.1 |
| | Fades cut short | 7 | 41 | 6 |
| | Layers per pixel | 60.9 | 63.8 | 62.5 |
| Lioness | Pixels changing by over 5 levels | 418.1 | 362.8 | 360.2 |
| | Fades cut short | 0 | 0 | 0 |
| | Layers per pixel | 12.4 | 12.5 | 12.4 |

- The peak selection was 62,500 in every mode, including fades.
- Range and FOV cut more fades short on Church as movement starts. Church Range changed 139 pixels per update before up to 1,500 splats were kept free on finely divided scans, and 77 after. The cut fades remain.
- Range blends about 5% more layers on Church and Haus. Haus already runs below 72 fps on Quest 2, so it could lose frames there.
- Quest 2 uses strong edge foveation at 750 px. That may hide part of the FOV gain.

## How it works

`SpatialCache.Plan` ranks every cell and level by expected visible benefit per splat. `Ranking` holds the weights for each mode: distance falloff, close-up bonus, finest levels, centre bonus and the width of the view border. The shader and the GPU passes are unchanged. Switching drops the bias towards cells already on screen for one plan, so the new mode shows without a reload.

The weights came from about 100 candidates scored on the same 27 views reported above, so those scores favour the chosen weights. Six separate close views of Church, not used for tuning, kept 36.94% with Balanced, 36.67% with Range and 37.38% with FOV.

## A better default

One more ranking was tested but not added to the menu. It keeps Balanced's close-up bonus, and uses 0.45 for the finest levels, 0.4 for the centre bonus and a sharp cut at the view border. It kept 31.31% on Church, 37.87% on Haus and 33.46% on Lioness. Church changed 80 pixels per update against 66, and Haus read 21% more data. The numbers are in `outputs/Priority/probe/results.json`. The [quality plan](https://claude.ai/artifact/YPoRLZDqzRWvGrgfboBRGs) covers what to do with it.

## Reproduction

Run Unity 6000.3.21f1 in batch mode with `-force-d3d11 -executeMethod RigsV6.Editor.Checks.PriorityAll`, on a project that no editor has open. It checks the menu, live switching, both eyes and the splat limit, and writes the images. Then score and publish:

```powershell
py -3.12 tests/priority_report.py
py -3.12 tests/priority_publish.py
```

Scoring needs the reference images in `outputs/QuestSilk` and `outputs/DetailPC`.

After a new APK is installed, `tests/quest_silk_run.py` accepts `RangeChurch`, `FovHaus` and the other combinations. These runs have not been tried. They need an awake Quest 2, resting off-head.
