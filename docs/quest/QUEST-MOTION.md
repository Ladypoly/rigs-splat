# RIGS v6 · Haus Motion

[Interactive results](../../outputs/Motion/index.html) · [Android APK](../../outputs/Motion/Haus-Motion.apk) · [Installer](../../Quest-Motion.ps1)

The default Motion preset uses the full three-million-splat Haus archive, a 50,000-splat target and a hard limit of 200,000 visible splats shared by both eyes. Up to 4,096 temporary splats can soften a change at the lower budget. At 200k there is no extra transition allowance.

## Controls

| Action | Bare hands | Touch |
|---|---|---|
| Walk or strafe | Pinch left thumb and middle finger, then move forward, back or sideways | Left stick |
| Climb or descend | Raise or lower the same left pinch, including while walking | Hold left trigger and move left stick vertically. Sideways still strafes |
| Turn or change height | Right middle pinch, drag sideways or vertically | Right stick |
| Open menu | Left palm toward you, use the Quest menu pinch | Left Menu button |
| Point and select | Aim the hand and pinch thumb to index | Aim and press trigger |
| Grab the scene | Close both fists, or pinch index and middle together against each thumb | Hold both grips |
| Reset placement | Use the controller or reload a scene | A with menu closed |

Open your hands briefly after putting down the controllers. The viewer reads each side separately. Moving both grabs moves the model, changing their separation scales it, and turning the line between them rotates it about the vertical axis. Release either side to stop. Scale stays within 0.1× to 10×. Height has a 3.5 cm neutral region and reaches 0.4 m/s at 12.5 cm of vertical hand travel. B switches the Haus spatial budget between 50k and the 200k stress test.

The app adapts Greenfield's FlexaBody 0.0.37 gesture processor, hand aim, pinch joysticks and synthetic test fixture under RigsV6.Flexa. The XR Hands adapter converts joints directly and reads the OpenXR interaction profile per side. The optional Meta simultaneous tracking extension activated on this Quest 2. Greenfield was read only. The local source kit contains project-derived code for this workspace.

## What to try

* **Haus Motion** uses detail hysteresis, a small frustum margin, a 96 ms blend and radial ordering. Smaller resident pages can remain visible during upgrades.
* **Haus HD** starts at 52% render scale and can climb to 60% or back off when frames are late. **Haus HD near** also increases the priority of nearby cells. Both are experimental. Normal Motion tops out at 46%.
* **Haus Adaptive**, **Haus Walk**, **Haus Previous** and **Tree creature** remain available.
* **Lioness** and **Church ruin** are 50k static mobile tests with separate 200k desktop tiers. They load a selected tier. Only Haus uses on-demand spatial pages.

Run `./Quest-Motion.ps1 -Install` from PowerShell in the extracted kit with ADB available. It checks the paired Quest 2 identity, updates com.rigs.haus and verifies the local files. For PC streaming, leave `python tools/spatial_server.py --quest` running, then run `./Quest-Motion.ps1 -Stream`. The app uses localhost through USB reverse. Its network presets simulate link limits. Measurements below used local storage.

## What the tests show

Four Quest 2 replays each measured 1,800 single-pass stereo frames after 360 warmup frames, with lateral travel, approach and snap turns. Timing is measured between Unity stereo submissions. Late means over 20.83 ms. The two healthy runs also reported at least 72 FPS in all 24 full runtime samples.

| Run | FPS | p99 ms | Late | Mean eye width |
|---|---:|---:|---:|---:|
| Adaptive 1 | 70.35 | 24.77 | 37 | 581 |
| Motion 1 | 72.03 | 14.38 | 0 | 659 |
| Adaptive 2 | 72.02 | 16.67 | 0 | 674 |
| Motion 2 | 69.89 | 24.23 | 32 | 553 |

Adaptive 1 and Motion 2 both stalled at startup and lost indirect draw readbacks. Android reported an intermittent GPU page fault on startup. The final code delays diagnostic readback until 16 passes and bounds-checks vertex buffer indices. One subsequent hybrid launch had working stereo and repeated valid counts. A durable 72 FPS lock and a permanent fix for the startup fault remain unverified. The four replays predate the final guards, Greenfield integration and left elevation change. The dashboard keeps both pairs in the table. The main route files carry the runs with valid counters. The initial and repeat directories preserve both original pairs.

Five 49-frame local camera sweeps isolated flicker over 18°. The large-change rate in the shared central region fell from 0.739% to 0.094% after rotation compensation. Freezing frustum cells alone gave 0.734%. Holding the page choices fixed gave 0.053%, with or without GPU culling. There were no cache evictions in that sweep. On the longer moving route, Adaptive and Motion recorded 131 and 122 evictions. Actual streaming and disocclusion can still cause pops.

At 576 px the Quest 2 center PSNR was 23.09 dB for Adaptive and 23.08 dB for Motion. The independent PC study rendered 54 views at 576, 864 and 1152 px, with 50k, 100k or 200k visible limits and two distance weights. Against a native 1152 px reference the center score at 50k rose from 23.62 to 23.84 dB at 864 px. At 200k it rose from 27.50 to 31.92 dB. Extra near weighting improved the full image but cost 1.36 dB at the center at 100k and 864 px. PC timing and image results cannot establish headset performance for the HD presets.

## PC simulation after disconnect

The headset was left idle after the final APK was installed and hash-checked. The Greenfield input test preceded the new left-hand elevation feature. Unity's synthetic joint checks passed for climbing while moving forward, descending, stopping, and the controller modifier. The left-side height change still needs a hands-on headset check.

The PC test ran 15 configurations of the Haus route at 72 simulation steps per second, with 144 warmup frames and 1,800 measured frames each. It used D3D11 stereo instancing, shared geometry, 64 mm eye spacing, an assumed 90° vertical field of view, height 1.1 times eye width and the mobile shading profile. The buffer allocation was 56,855,276 bytes excluding render targets. Local decoding filled the five-page queue between frames, with up to three page uploads per frame. This differs from concurrent loading and headset multiview. Every 12 frames the run synchronized with the GPU. The script checked both eye images and the indirect counts.

The estimates use the healthy Motion replay's mean App time of 9.754 ms near 664 px. They assume 15% fixed cost and either 25% or 65% proportional to pixel area. The remaining cost scales with mean drawn splats. These are sensitivity scenarios. No desktop-to-headset speed conversion, exact Quest hardware emulation, thermal throttling or network delay is implied.

| Per-eye width | Target | Extra near priority | Estimated ms | Cache evictions |
|---|---:|---|---:|---:|
| 750 | 50k | Off | 10.42–11.50 | 234 |
| 750 | 62.5k | On | 11.80–11.96 | 1,076 |
| 750 | 75k | On | 12.38–13.07 | 1,694 |
| 866 | 50k | Off | 11.46–14.20 | 256 |
| 866 | 200k | Off | 17.29–20.73 | 4,858 |

750 px and 50k is the first candidate for further movement tests. The 62.5k near case leaves room on paper but churns the page cache more than four times as often. Those intermediate budgets are PC experiments. The app's HD presets remain adaptive. Run RigsV6.Editor.Checks.QuestSimulation from the PC project and then tests/quest_simulation.py for the full results.

## Additional files

* [Lioness (Panthera Spelaea)](https://superspl.at/scene/7e4e9bcb) by Spenser DIckerson, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The converter joined only the finest SOG tiles, 1,855,777 Gaussians, then reduced them to SH3 RIGS tiers.
* [Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by cows, [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The converted Church data and renders retain this license. Noncommercial use only. The converter reduced 23,925,644 inputs in 16 batches to 1,048,576 candidates before fitting the two SH2 tiers. Loss of fine structure is substantial.
* MMA is a 32.38 s MINT video. The public Gracia SDK produced 776 valid samples and 34 empty samples at 25 samples per second on PC. Retrying reproduced the gaps. Large seeks returned stale frames. The original video stays outside the kit and there is no MINT import in this viewer.

## Reproduction

The Unity 6000.3.21f1 projects share Assets/RigsV6. Run the editor entry points RigsV6.Editor.Checks.CheckHybrid, CheckGrab, DetailChecks, ScanChecks and HausAndroid in the appropriate PC or Android project. The Android launch extra hausTest accepts routeA, routeB, sweepA, sweepCells, sweepHold, sweepLock, sweepB and still. Automated routes move the camera abruptly. Leave the headset resting. The PC scripts tests/motion_results.py and tests/motion_detail.py calculate the metrics from the captures. All original inputs remain unchanged.
