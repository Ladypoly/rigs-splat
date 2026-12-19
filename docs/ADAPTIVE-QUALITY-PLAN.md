# Best quality at a steady frame rate on every device

**Status, 19 December 2026:** player 0.1.12 has the slider, the higher splat limits and the frame rate control for large scans. Measured on PC. Church ran on Quest 2 and led to player 0.1.13, see [Quest 2, first run](#quest-2-first-run). Haus, Lioness and a movie have not run there with the new control. Quest 3, Steam Frame and PCVR are untested.

**In short:** one slider goes from performance to quality, and the frame rate of the display always comes first. At full quality the player keeps adding splats and resolution while frames are on time, and takes them back when they are late. The device only decides where it starts and where it stops.

## What 0.1.12 does

`RigsScene.Quality` is the slider, from 0 (performance) to 1 (quality, the default). It limits how far the player may go up. It works at once and for all players. In the Unity inspector it shows as **Performance to quality** while playing.

| Device | Lowest | Start | Highest | Tested |
| --- | --- | --- | --- | --- |
| Quest 2, unknown headsets | 62,500 at scale 0.42 | 62,500 at 0.52 | 100,000 at 0.70. Without GPU time, as on Quest 2 today: 87,500 at 0.52 | Church only |
| Quest 3, Steam Frame standalone | 62,500 at 0.42 | 75,000 at 0.60 | 150,000 at 1.00 | No |
| PC and PCVR | 62,500 | 200,000 | 400,000 | PC, not PCVR |

Scale is the part of the headset's own eye resolution. On Quest 2, 0.52 is 750 pixels and 0.70 is 1,008. PC resolution is never changed. These are limits for large scans. While the head moves, the player uses 8 to 13% fewer splats, and 20% fewer right after late frames, as before.

### Quest 2, first run

Church on a resting Quest 2, the same 25 second route four times: alone, with twelve objects, with twelve objects, alone. One series per version, numbers only, nobody looked into the headset.

| | Version | Frames per second | Late frames of 1,800 | Width in pixels |
| --- | --- | --- | --- | --- |
| Alone | 0.1.11 | 72.0 and 71.9 | 1 and 1 | 750 |
| Alone | 0.1.12 | 70.6 and 71.2 | 17 and 7 | Up to 1,008 at first, then 606 for 76% of the first run and 750 for 80% of the last |
| Alone | 0.1.13 | 72.0 and 71.9 | 1 and 2 | 750 |
| Twelve objects | 0.1.11 | 70.6 and 70.6 | 4 and 3 | 750 |
| Twelve objects | 0.1.12 | 71.1 and 72.0 | 8 and 0 | 606 to 664, 750 for 2% of one run |
| Twelve objects | 0.1.13 | 70.9 and 71.0 | 6 and 6 | 750 for 9 seconds, then 664 |

- **Every change of the render scale stalls the Quest 2.** Single frames took 57 to 97 ms, up to 0.3 seconds in all, in both directions.
- **0.1.12 took its own stall for a slow GPU.** It stepped down again and again, from 0.70 to 0.42 in 2.5 seconds, and then waited up to two minutes before it tried to go up.
- **0.1.13** ignores the 0.6 seconds after a change, forgives a single slow half second, and ignores frames while another clip opens. Without GPU time a scan no longer raises the scale above its start, because every try costs a stall and a failed one costs two.
- With that, Church alone is the same as with 0.1.11. An earlier build of 0.1.13 that still went up held 866 pixels for two thirds of the route and failed at 1,008 each time, with three stalls per route.
- With twelve objects 0.1.13 steps down once, after 9 seconds, with one stall of 87 ms. It did not come back to 750 in the 16 seconds that were left.
- The first start of 0.1.12 after its install ended in a Vulkan error of the headset's runtime after 9 seconds. It did not come back in 4 more starts of 0.1.12, 4 of 0.1.11 and 13 of 0.1.13. The cause is unknown.

Going above 0.52 on Quest 2 needs step 1 below, GPU time, or a change of resolution that does not stall.

### More splats on PC are visibly sharper

Edge contrast kept from the full scan, in percent. Higher is better. Nine views per scan at 750 x 824, and six or eight close views.

| Splat limit | Church | Church, close | Haus | Haus, close | Lioness | Church at 1500 x 1648 |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 62,500 | 75.6 | 69.7 | 68.6 | 56.0 | 75.2 | 52.6 |
| 100,000 | 83.0 | 73.7 | 75.9 | 67.4 | 76.4 | 61.3 |
| 150,000 | 85.2 | 75.4 | 80.2 | 75.3 | 76.3 | 70.2 |
| 200,000 | 86.2 | 76.1 | 82.2 | 79.2 | 77.1 | 75.0 |
| 400,000 | 86.5 | 80.1 | 86.8 | 85.9 | 78.7 | 78.3 |

- **100,000 is the best step for Quest 2:** 7 points sharper on Church and Haus, with 11 to 14% more overlapping layers. Whether the headset can hold it depends on the scan.
- **Above 200,000** Church at 750 pixels gains almost nothing. Close views, Haus and higher resolutions still do.
- A higher limit alone was not enough. The rules for fine detail were made for 62,500, so Church never used more than about 132,000. Fine detail now reaches further as the limit rises.
- At 62,500 the player picks exactly the same splats as 0.1.11, in all 4,320 logged frames of Church and Haus.

Time per frame on an RTX 4090 for both eyes at 1500 x 1648, while moving:

| Splat limit | Church | Haus | Lioness |
| ---: | ---: | ---: | ---: |
| 62,500 | 2.6 ms | 1.8 ms | 1.0 ms |
| 200,000 | 3.3 ms | 3.3 ms | 1.7 ms |
| 400,000 | 4.2 ms | 4.4 ms | 2.8 ms |

Moving through Church at 200,000 changes more pixels by over 5 levels than at 62,500 (130 against 98 per frame). Haus changes slightly fewer. Loading reads two to three times as much data.

### Not done yet

- The player still cannot read GPU time on Quest. It tries a step up after four calm seconds and goes back if frames are late, then waits 16 seconds or longer. Each try can cost a few late frames.
- On a flat PC, switch on **Player Settings, Frame Timing Stats** so the player can read GPU time. Without it, an app that is slowed down by its processor also loses splats.
- Several players each run their own control. With a large scan in the scene, everything shares the limit of that scan. Scenes with only still scans follow the slider, not the frame rate.
- The level that held last time is not remembered.

## The plan behind it

Written before 0.1.12, so it describes 0.1.11 as today. [Steps](#steps) shows what is done.

### What held quality back

1. **Large scans are limited to 62,500 splats on every device, also on a PC.** `SpatialCache` clamps its budget to 50,000 to 62,500. `VisibleBudget` and the 400,000 of `RigsScene.Budget` cannot raise it for a single large scan. The files already hold finer levels, so no scan has to be converted again.
2. **The player does not see GPU time on Quest 2.** It asks Unity (`TryGetAppGPUTimeLastFrame`), and all 819 logged measurements in our local test logs are 0.00 ms. The GPU times in our reports come from the headset's system log instead. Without this number the player notices trouble only after frames are late, and cannot tell how much room is left.
3. **Large scans never go up in resolution.** The scale is fixed at 0.52 on mobile, which is 750 px per eye on Quest 2. Only animated clips have a controller that goes up and down, and only on mobile.
4. **The platform check knows two kinds of device.** Every Android headset gets the Quest 2 limits. Everything else counts as a strong PC. A Windows or Linux build running on a Steam Frame itself would be treated as a desktop with 400,000 splats.
5. **Several controllers can work against each other.** Movies, large scans and the shared budget each have their own rules, and the lowest resolution wins.

### How it will work

#### 1. Measure

| Where | GPU time from | If that gives nothing |
| --- | --- | --- |
| Quest | OpenXR `XR_META_performance_metrics`, counter `/perfmetrics_meta/app/gpu_frametime` | Frame rate only |
| Steam Frame, standalone | Unity's XR display. Valve's pages do not mention a counter | Frame rate only |
| PCVR | Unity's XR display, to be checked per runtime | Frame rate only |
| Flat PC | Unity `FrameTimingManager`, four frames late | Frame rate only |

`FrameTimingManager` does not report GPU time for XR on Vulkan, so it is no solution for Quest.

With frame rate only, the controller tries one step up after a calm period. If frames are late it steps back and waits longer before the next try, up to two minutes. Animated clips work this way already. It costs a few late frames per try, which is why real GPU time comes first.

The target is the refresh rate the headset reports. On a flat PC it is the lower of the monitor rate and the app's own frame limit.

#### 2. Decide, once per scene

The thresholds are the ones animated clips use now:

| GPU time, share of a frame | At 72 Hz | Action |
| --- | ---: | --- |
| Over 90%, or late frames with a busy GPU | 12.5 ms | Step down at once, as far as needed |
| In between | | Stay |
| Next step predicted under 83% | 11.5 ms | Step up after three calm windows of half a second |

- Late frames with an idle GPU come from the CPU or the app. Lower quality would not help, so it stays.
- The measurement covers the whole app. If a game needs more GPU time, the splats give way.
- The cost of splats and pixels is learned from the running scene, because overlap differs a lot per scan.
- Slow warming up of the headset shows up as rising GPU time and is handled the same way.

#### 3. Spend it where it shows

| Setting | Reacts | Used for |
| --- | --- | --- |
| Splat count | Within frames, through the existing fades | Quick relief, and more detail in close views |
| Resolution per eye | Rarely, in a few fixed steps | Sharpness when there is lasting room |
| Foveation | Rarely | Full on weak devices, less when there is room |

The order of the steps will come from measurements, not from taste: step 2 below scores pictures at different splat counts and resolutions against the full scan.

Two limits to design around:

- **Splats cannot go below 50,000 for a large scan**, because that is the coarsest level in the file. Below that only resolution helps.
- **A change of resolution can cause a hitch**, because the eye textures are made again. Changing only the used part of the texture avoids that, but the player currently switches foveation off on mobile in that mode. Step 4 tests which is cheaper. Until then resolution changes only while the head rests.

#### 4. Start from a profile

The table at the top has the values.

- The chip decides, not the operating system: a mobile GPU never gets a desktop profile.
- PCVR depends on the graphics card of the PC, not on the headset.
- Later, the player remembers the level that held last time, per device and kind of clip, and starts one step below it.
- The app's own render scale stays the upper limit. `Quality = Fixed` and a set `RigsScene.Budget` keep working and switch that part of the controller off.

**About the headsets**

- Meta says the Quest 3 GPU is twice as fast as the one in Quest 2. Its screen has about 30% more pixels.
- Steam Frame has a Snapdragon 8 Gen 3 and 2160 x 2160 pixels per eye. It runs Android APKs.
- Valve's Standalone Verified badge asks for at least 72 fps at 1728 x 1728. That is 4.8 times the pixels we draw on Quest 2, so a large scan may not reach it. This needs a real device.
- Steam Frame supports foveation that follows the eyes. It could pay for a large part of that and is a later step.

## What Quest 2 could gain

GPU time at the start setting, measured with 0.1.6. A frame has 13.9 ms at 72 fps.

| Scan | Now | Expected |
| --- | --- | --- |
| Lioness | 7.6 ms, 71.8 fps | More splats and more resolution |
| Church | 10.4 ms, 71.8 fps | Probably one or two steps up |
| Haus | 12.7 ms, 68.5 fps | Lower resolution, to reach 72 fps |

## Steps

| | Work | Done when | State |
| --- | --- | --- | --- |
| 1 | **See GPU time.** Read the Quest counter, add the flat PC and PCVR sources, log them | Quest 2 value is within 0.5 ms of the system log on Church | Open |
| 2 | **Lift the 62,500 limit** for large scans on capable devices. Make fades, reserves and memory follow the budget. Score splat count against resolution on PC | Church draws 200,000 on PC, sharper than now. 62,500 selects the same as 0.1.11 | Done |
| 3 | **One controller per scene**, with profiles. Replaces the separate rules for clips, scans and the shared budget | Simulated devices at 0.5 to 8 times Quest 2 speed settle without swinging, on 60 to 120 Hz | Large scans done, the rest open |
| 4 | **Quest 2 test** of Church, Haus, Lioness, a movie and the twelve objects, plus the two ways to change resolution | 72 fps held, no scan softer than now unless it missed 72 fps before, no visible hitch | Church and the twelve objects ran, see above. The rest is open |
| 5 | **PCVR and other headsets.** Remembered level, then foveation that follows the eyes | Someone with the device confirms it | Open |

## How we test without every headset

- **Quest 2** is the only headset we test on. Lioness leaves much of it idle, so it can also prove that the controller climbs correctly.
- **The PC** runs simulated devices with different speeds, refresh rates and sudden load.
- **Quest 3, Steam Frame and PCVR stay marked as untested** in the README until someone with the device has run them. The player logs its level and GPU time, so a tester only has to send the log.

## Risks

| Risk | Answer |
| --- | --- |
| The Quest counter does not work from Unity | Frame rate only, with fewer tries |
| Quality changes become visible | Few steps, changes at rest, long waits after a step back |
| More splats need more memory and loading | Limits per profile. Quest 2 needs about 14 MB more |
| A wrong guess for an untested headset | It starts low, and `Fixed` switches the controller off |

## Run the checks

`Checks.QualityAll` with `RIGS_BUDGET` (splats), `RIGS_WIDTH` (750 or 1500) and `RIGS_CASES`, then `tests/quality_report.py`. `tests/quality_reference.py` makes the large reference pictures.

## Sources

Our own numbers: [Quest 2 quality levels and GPU times](quest/QUEST-SILK-DEVICE.md), [chunk loading runs](quest/QUEST-CHUNKS.md), [shared budget](quest/QUEST-SCENES.md). Code: [AutoQuality.cs](../packages/RigsPlayer/Runtime/AutoQuality.cs), [RigsDevice.cs](../packages/RigsPlayer/Runtime/RigsDevice.cs), [SpatialCache.cs](../packages/RigsPlayer/Runtime/SpatialCache.cs), [RigsScene.cs](../packages/RigsPlayer/Runtime/RigsScene.cs).

Read on 19 December 2026:

- [OpenXR performance counters on Meta devices](https://raw.githubusercontent.com/KhronosGroup/OpenXR-Docs/main/specification/sources/chapters/extensions/meta/meta_performance_metrics.adoc)
- [Unity FrameTimingManager support table](https://docs.unity.com/en-us/engine/6000.3/manual/analysis/graphics-performance-profiling/profile-rendering/frame-timing-manager/manager)
- Steam Frame: [Verified rules](https://partner.steamgames.com/doc/steamhardware/steamframe/compat), [APKs](https://partner.steamgames.com/doc/steamhardware/steamframe), [Unity](https://partner.steamgames.com/doc/steamhardware/steamframe/engines/unity), [screen](https://vr.org/steam-frame-specs)
- Quest 3: [GPU claim](https://uploadvr.com/quest-3-gpu-twice-powerful/), [screen](https://developers.meta.com/vr/resources/device-optimization-comparison/)
