# Plan: best quality at a steady frame rate on every device

**Status:** plan from 19 December 2026. Nothing here is built. It describes player 0.1.11.

**In short:** one controller per scene measures how much of each frame the GPU uses. It spends what is left on sharper eyes and more splats, and takes it back before frames drop. A device profile only decides where it starts. Quest 2 keeps the settings that were tested on it as its starting point.

## What holds quality back today

1. **Large scans are limited to 62,500 splats on every device, also on a PC.** `SpatialCache` clamps its budget to 50,000 to 62,500. `VisibleBudget` and the 400,000 of `RigsScene.Budget` cannot raise it for a single large scan. The files already hold finer levels, so no scan has to be converted again.
2. **The player does not see GPU time on Quest 2.** It asks Unity (`TryGetAppGPUTimeLastFrame`), and all 819 logged measurements in our local test logs are 0.00 ms. The GPU times in our reports come from the headset's system log instead. Without this number the player notices trouble only after frames are late, and cannot tell how much room is left.
3. **Large scans never go up in resolution.** The scale is fixed at 0.52 on mobile, which is 750 px per eye on Quest 2. Only animated clips have a controller that goes up and down, and only on mobile.
4. **The platform check knows two kinds of device.** Every Android headset gets the Quest 2 limits. Everything else counts as a strong PC. A Windows or Linux build running on a Steam Frame itself would be treated as a desktop with 400,000 splats.
5. **Several controllers can work against each other.** Movies, large scans and the shared budget each have their own rules, and the lowest resolution wins.

## How it will work

### 1. Measure

| Where | GPU time from | If that gives nothing |
| --- | --- | --- |
| Quest | OpenXR `XR_META_performance_metrics`, counter `/perfmetrics_meta/app/gpu_frametime` | Frame rate only |
| Steam Frame, standalone | Unity's XR display. Valve's pages do not mention a counter | Frame rate only |
| PCVR | Unity's XR display, to be checked per runtime | Frame rate only |
| Flat PC | Unity `FrameTimingManager`, four frames late | Frame rate only |

`FrameTimingManager` does not report GPU time for XR on Vulkan, so it is no solution for Quest.

With frame rate only, the controller tries one step up after a calm period. If frames are late it steps back and waits longer before the next try, up to two minutes. Animated clips work this way already. It costs a few late frames per try, which is why real GPU time comes first.

The target is the refresh rate the headset reports. On a flat PC it is the lower of the monitor rate and the app's own frame limit.

### 2. Decide, once per scene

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

### 3. Spend it where it shows

| Setting | Reacts | Used for |
| --- | --- | --- |
| Splat count | Within frames, through the existing fades | Quick relief, and more detail in close views |
| Resolution per eye | Rarely, in a few fixed steps | Sharpness when there is lasting room |
| Foveation | Rarely | Full on weak devices, less when there is room |

The order of the steps will come from measurements, not from taste: step 2 below scores pictures at different splat counts and resolutions against the full scan.

Two limits to design around:

- **Splats cannot go below 50,000 for a large scan**, because that is the coarsest level in the file. Below that only resolution helps.
- **A change of resolution can cause a hitch**, because the eye textures are made again. Changing only the used part of the texture avoids that, but the player currently switches foveation off on mobile in that mode. Step 4 tests which is cheaper. Until then resolution changes only while the head rests.

### 4. Start from a profile

These are **starting guesses**, except for the Quest 2 row. The controller moves from there.

| Device | Start: width per eye, splats | May climb to | Tested by us |
| --- | --- | --- | --- |
| Quest 2 | 750 px, 50,000 to 62,500 | 1,008 px, 62,500 | Start: yes |
| Quest 3 and 3S | 1,008 px, 62,500 | 1,500 px, 150,000 | No |
| Steam Frame, standalone | 1,008 px, 62,500 | 1,728 px, 150,000 | No |
| PCVR, also streamed to a Quest or Steam Frame | Headset default, 150,000 | Headset default, 400,000 | No |
| Flat PC | Window size, 200,000 | Window size, 400,000 | Yes, planned |
| Unknown Android headset | Same as Quest 2 | Same as Quest 3 | No |

- The chip decides, not the operating system: a mobile GPU never gets a desktop profile.
- PCVR depends on the graphics card of the PC, not on the headset.
- The player remembers the level that held last time, per device and kind of clip, and starts one step below it.
- The app's own render scale stays the upper limit. `Quality = Fixed` and a set `RigsScene.Budget` keep working and switch that part of the controller off.

**About the headsets**

- Meta says the Quest 3 GPU is twice as fast as the one in Quest 2. Its screen has about 30% more pixels.
- Steam Frame has a Snapdragon 8 Gen 3 and 2160 x 2160 pixels per eye. It runs Android APKs.
- Valve's Standalone Verified badge asks for at least 72 fps at 1728 x 1728. That is 4.8 times the pixels we draw on Quest 2, so a large scan may not reach it. This needs a real device.
- Steam Frame supports foveation that follows the eyes. It could pay for a large part of that and is a later step.

## What Quest 2 could gain

Estimates from the measured GPU times, assuming that 40% of the cost follows pixels. That share was tuned on animated clips.

| Scan | Now at 750 px | Expected |
| --- | --- | --- |
| Lioness | 7.6 ms, 71.8 fps | Room for about 1,130 px, so it would reach the 1,008 px limit |
| Church | 10.4 ms, 71.8 fps | Little room, about 840 px |
| Haus | 12.7 ms, 68.5 fps | Goes down in resolution to reach 72 fps |

So on Quest 2 light scans get sharper and heavy ones get steadier. The large gains in splat count are for stronger devices.

## Steps

| | Work | Done when |
| --- | --- | --- |
| 1 | **See GPU time.** Read the Quest counter, add the flat PC and PCVR sources, log them | Quest 2 value is within 0.5 ms of the system log on Church |
| 2 | **Lift the 62,500 limit** for large scans on capable devices. Make fades, reserves and memory follow the budget. Score splat count against resolution on PC | Church draws 200,000 on PC, sharper than now. Quest 2 selection is identical to 0.1.11 |
| 3 | **One controller per scene**, with profiles. Replaces the separate rules for clips, scans and the shared budget | Simulated devices at 0.5 to 8 times Quest 2 speed settle without swinging, on 72, 90 and 120 Hz |
| 4 | **Quest 2 test** of Church, Haus, Lioness, a movie and the twelve objects, plus the two ways to change resolution | 72 fps held, no scan softer than now unless it missed 72 fps before, no visible hitch |
| 5 | **PCVR and other headsets.** Remembered level, then foveation that follows the eyes | Someone with the device confirms it |

Steps 1 and 2 are useful without the rest. Each step is its own player version.

## How we test without every headset

- **Quest 2** is the only headset we test on. Lioness leaves much of it idle, so it can also prove that the controller climbs correctly.
- **The PC** runs simulated devices with different speeds, refresh rates and sudden load.
- **Quest 3, Steam Frame and PCVR stay marked as untested** in the README until someone with the device has run them. The player logs its level and GPU time, so a tester only has to send the log.

## Risks

| Risk | Answer |
| --- | --- |
| The Quest counter does not work from Unity | Frame rate only, with fewer tries |
| Quality changes become visible | Few steps, changes at rest, long waits after a step back |
| More splats need more memory and loading | Limits per profile. Quest 2 memory stays as it is |
| A wrong guess for an untested headset | It starts low, and `Fixed` switches the controller off |

## Sources

Our own numbers: [Quest 2 quality levels and GPU times](quest/QUEST-SILK-DEVICE.md), [chunk loading runs](quest/QUEST-CHUNKS.md), [shared budget](quest/QUEST-SCENES.md). Code: [AutoQuality.cs](../packages/RigsPlayer/Runtime/AutoQuality.cs), [AdaptiveResolution.cs](../packages/RigsPlayer/Runtime/AdaptiveResolution.cs), [SpatialCache.cs](../packages/RigsPlayer/Runtime/SpatialCache.cs), [RigsScene.cs](../packages/RigsPlayer/Runtime/RigsScene.cs).

Read on 19 December 2026:

- [OpenXR performance counters on Meta devices](https://raw.githubusercontent.com/KhronosGroup/OpenXR-Docs/main/specification/sources/chapters/extensions/meta/meta_performance_metrics.adoc)
- [Unity FrameTimingManager support table](https://docs.unity.com/en-us/engine/6000.3/manual/analysis/graphics-performance-profiling/profile-rendering/frame-timing-manager/manager)
- Steam Frame: [Verified rules](https://partner.steamgames.com/doc/steamhardware/steamframe/compat), [APKs](https://partner.steamgames.com/doc/steamhardware/steamframe), [Unity](https://partner.steamgames.com/doc/steamhardware/steamframe/engines/unity), [screen](https://vr.org/steam-frame-specs)
- Quest 3: [GPU claim](https://uploadvr.com/quest-3-gpu-twice-powerful/), [screen](https://developers.meta.com/vr/resources/device-optimization-comparison/)
