# Church Detail on PC

> This is a report of an earlier test. The simulator now opens one `.rigs` file that you choose, without scene or technique buttons.

Choose **RIGS → Play Quest 2 simulator** in Unity. Select **Detail**, press **G** to look down at the grass corner, then switch to **Steady**. The camera stays in place. Allow a few seconds for each cold load. Press **R** to return to the tower. The corner is an approximation of the reported view.

## Why a sharp patch could appear with zero pending requests

The previous level of detail jumped from 1.5 million proxies to the original 23.9 million splats. One patch could spend a large share of the available budget on the original samples while its neighbors stayed coarse. The pending counter only covers requested pages.

[Page subdivision](../../tools/gs_import/church_facets.py) tests three starting directions and six refinement steps per direction. It doubles the number of irregular surface regions from 6,144 to 12,288 and keeps one additional sky region. All original samples remain in the archive. [Fitting](../../tools/gs_import/church_detail.py) runs ten iterations using position and luminance to produce a 4,199,982-splat level and refit the 1.5 million proxies. It preserves the 50k base and 200k level.

The [cache](../../packages/RigsPlayer/Runtime/SpatialCache.cs) checks projected spacing and proximity. It favors the fitted level near the camera and limits original pages to undersampled surfaces within 0.72 scan units. It admits up to ten smaller uploads per frame and keeps Steady's 0.31-second fade. Existing four-level archives remain supported. The five-level file requires the updated reader.

## Results

Unity 6000.3.21f1, Direct3D 11, 750 × 824 per eye, shared adaptive target of 50,000–62,500 splats. Selection peaked at 62,500 including transitions. Frustum and GPU culling can make the final draw smaller. The replay uses a 72 Hz clock and controlled local reads. Quest frame time, battery and network behavior remain unmeasured.

| Measurement | Steady | Detail |
| --- | ---: | ---: |
| Six close views, retained edge contrast | 21.51% | 35.78% |
| Mean close SSIM | 0.4080 | 0.5081 |
| Mean close PSNR | 21.47 dB | 22.35 dB |
| Grass corner, settled contrast | 17.86% | 36.23% |
| Grass corner, settled largest sharpness jump | 60.0 pp | 31.8 pp |
| Approach midpoint, contrast | 16.65% | 33.49% |
| Approach midpoint, largest sharpness jump | 36.8 pp | 44.7 pp |
| Approach, mean pixels changing by over 5 luma levels | 72.1 | 132.6 |
| Approach, interrupted fades | 0 | 2 |
| Wider route, retained edge contrast | 25.49% | 27.54% |
| Wider route, mean pixels changing by over 5 levels | 178.9 | 212.9 |
| Wider route, mean pixels changing by over 20 levels | 2.82 | 2.91 |
| Wider route, interrupted fades | 0 | 0 |
| Page loads through end of wider route | 6,042 | 9,200 |
| MB read through end of wider route | 32.24 | 30.32 |
| GPU buffer allocation | 58.56 MB | 58.95 MB |
| Local archive | 1.738 GB | 2.066 GB |

The increase in sharpness came mainly from the fitted levels. With smaller pages alone the close average reached 21.63%. More near priority raised it to 25.04%. Adding the 4.2 million level reached 33.66%. Refitting the 1.5 million level brought it to 35.78%. A 0.485-second fade with more preference for active pages interrupted seven fades on approach. The shorter fade gave the better result at the corner.

All six close views improved in edge contrast. Some patches still look softer, especially in motion. Steady remains available for lower shimmer. Both presets reached zero measured change over the last 36 left-eye updates and six right-eye samples of the wider route.

## Method and replay

[Close measurements](../../tests/close_quality.py) compare settled left-eye frames with independent full-scan renders. Edge contrast measures gradient magnitude at strong reference edges, capped at the reference magnitude per pixel. The sharpness jump is the largest difference in relative mean gradient between adjacent textured 48 × 48 tiles, in percentage points. It depends on the tile grid and is a proxy for visible borders.

For the 720-frame approach and the [original route](QUEST-STEADY.md), each pair renders consecutive selections at the same camera pose. The table counts left-eye changes in the central 90% of each dimension. The right eye is sampled every sixth frame. The wider route includes 1,792 ordinary updates after excluding four snap turns and their immediate successors.

1. Prepare the [Steady baseline](QUEST-STEADY.md) including the Nested metrics, route PNGs and full-scan references. Use the same local Church inputs and Python environment.
2. Run `python tools/gs_import/church_facets.py` followed by `python tools/gs_import/church_detail.py --refit`. This writes `outputs/DetailPC/Church-Refit.rigs`.
3. Run `python tests/detail_reference.py`. Use the [Unity batch command](../../README.md) with methods on `RigsV6.Editor.Checks` in order, one invocation each. Use `CloseChecks`, `RefitChecks`, `ApproachChecks` and `RefitRoute`. The test label Refit means the released Detail preset. The older test label Detail means the smaller pages with near priority alone.
4. Run the following from the repository root and open `outputs/DetailPC/index.html`. The dashboard uses PNG and JSON files. Large raw luma pairs are needed only to recompute movement metrics.

```sh
python tests/close_quality.py Steady Facets Detail Refit Balanced
python tests/detail_report.py walk Steady Refit
python tests/detail_report.py route Refit
python tests/detail_report.py report Refit
```

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The data, renders and derived archives remain local.
