# RIGS on Quest 2

Open **RIGS Haus** on the headset. The default is **Haus Adaptive** with the local archive at 1×. When Haus-Spatial.rigs is present in the application's files directory the PC can be disconnected for local playback.

## Menu and controls

Press **Menu on the left Touch controller** to place a world-space panel in front of you. Aim at a left or right arrow. The highlighted control responds to a squeeze of that hand's index trigger. Select **Apply** to commit or **Cancel** to revert your scale preview. The right hand has initial priority if both rays intersect. Either stick also navigates the panel. Up and down select a row. Left and right change a value. A applies, B or Menu cancels.

* **Test** selects Haus Adaptive, Haus Walk, Haus Previous or the animated tree creature and branch. Previous loads the old fitted 50k tier. Walk and Adaptive share the same 3M spatial file. Switching a test or source reloads the scene and recenters it.
* **Source** selects Local, PC direct, Wi-Fi, 4G or Weak. The last three are simulated profiles of the USB stream. Select Local to return to offline use.
* **Scale** ranges from 0.1× to 10×. Haus scales around your current eye position so the perspective stays aligned. Move to see the change in parallax. The creature scales around its own center.

With the panel closed, move using the left stick. Turn 30° at a time with the right stick or use it vertically for height. A resets your placement. X switches between Walk and Adaptive on the spatial file. B toggles the spatial 50k and 200k limits for inspection. 200k can be slow. The menu and pointer suppress locomotion while open. A fresh launch restores the default settings.

## Set up another session

The playback kit includes the APK and three scene files, totaling about 505 MB of scene data. Installing the APK alone on a clean device leaves the scene files to be copied. The included PowerShell helper is scoped to the verified Quest 2. Run it from the extracted kit with adb available.

* To install and copy all three files, run `.\Quest-Haus.ps1 -Install`. The script verifies file checksums and starts the viewer. This step is already complete on the test device.
* To stream, run `python tools/spatial_server.py --quest` from the kit in a PC terminal and leave it open. It serves only three named routes on 127.0.0.1 port 8807. Use a second terminal to run `.\Quest-Haus.ps1 -Stream`. Select a PC source in the menu. Recreate this USB tunnel after a cable disconnect or adb restart. If a link fails, select Local to recover.
* The app ID is com.rigs.haus. Files on device are under /sdcard/Android/data/com.rigs.haus/files. Their names are Haus-Spatial.rigs, Haus-Previous.rigs and Perch-v6.rigs. The previous animated Perch application is separate.

## Measurements

Open **outputs/Adaptive/index.html**. The first three 576 × 576 Quest 2 Vulkan captures were compared to offline rasterizations of the full 3M Haus PLY. All four Walk images from headset storage were byte-identical to their prior USB counterparts. Network traffic was zero in local mode. The audit in the previous spatial report verifies all packed source splats including duplicate multiplicities.

| At a 50k draw budget | Walk | Adaptive |
|---|---:|---:|
| Center PSNR | 20.80 dB | 23.09 dB |
| Center SSIM | 0.649 | 0.769 |
| Outer PSNR | 19.48 dB | 18.46 dB |
| Whole-image PSNR | 19.59 dB | 18.75 dB |
| Stationary fps | 71.80 | 71.83 |
| Mean eye target width | 606 px | 685 px |
| Highest sampled process PSS | 412.1 MB | 410.7 MB |
| Allocated renderer buffers | 56.9 MB | 56.9 MB |

Center is a circle with diameter 35% of the image width. PSNR pools squared RGB error across three views. The fixed targets isolate page allocation and shader changes. They exclude headset optics and final eye scaling. PSS is the largest of four post-capture samples. The GPU cache retains enough capacity for the 200k inspection setting.

Quest 2 uses the midpoint of the two eye views and the headset forward axis to approximate gaze. The selector weights cells by angular distance, projected size and distance to the viewer. Resident pages have a small preference to reduce turnover. The adaptive pass also requests fixed foveation through OpenXR and trims faint outer edges of peripheral splats. The resolution controller uses 36-frame windows, responds faster to overload than to spare capacity, and uses measured frame pacing when reliable GPU timings are unavailable. The observed headset reported fixed foveation level 3.

Each stationary stereo phase ran for 36 seconds with the first six excluded. The renderer sampled 2,160 frames per profile. In a separate live 1.5× test with turns and menu use, the next 30 one-second runtime samples after scale application averaged **70.9 fps**, with a low of **61**. The earlier Walk movement test averaged 69.2 fps on a different route with USB streaming. There is no sustained 72 fps guarantee during movement. The stationary comparison used the same placement and source. These measurements preceded the pointer-only UI change.

## Simulated connections

All PC profiles use actual HTTP byte ranges over USB. Delays apply to completed uncached responses on the background worker and include a deterministic jitter sequence. The delay subtracts elapsed fetch time. Local seeks and cache hits bypass it. This models delivery timing of serial requests. It does not throttle the USB hardware, emulate radio interference or model packet loss and TCP congestion.

| Source | Rate | Round trip | Load plus 30 draws |
|---|---:|---:|---:|
| Local | Device storage | — | 0.65 s |
| PC direct | Unrestricted | USB | 0.80 s |
| Wi-Fi | 50 Mbps | 20 ± 6 ms | 1.60 s |
| 4G | 12 Mbps | 60 ± 20 ms | 4.54 s |
| Weak | 4 Mbps | 120 ± 45 ms | 12.15 s |

Times are single runs of Haus Adaptive with GPU readback, alternating 1× and 1.25×. Further detail continued arriving. All four tests produced valid GPU counts with both direct and local sources. The three simulated checks used Haus Adaptive. Initial detail exceeds five MB, so the weakest link has a visible start delay.

## Source and repeatability

The source kit uses Unity 6000.3.21f1, OpenXR, URP and Android ARM64 Vulkan. Open RigsQuest and use the Editor method RigsV6.Editor.Checks.HausAndroid. The editor builds Builds/Haus.apk. The sample scripts are under Assets/RigsV6. The menu uses a single stereo mesh for the panel and another for the controller ray. No controller raycasting plugin is required.

The Android launch extra **hausTest** accepts fast and focus for Walk and Adaptive captures, pace for consecutive live stereo phases, and menucheck for automatic switching. The latter requires the PC tunnel and temporarily changes scenes. Keep all other extras absent for regular use. The Python report script tests/haus_adaptive.py reads the included measurements. The original source PLY is only needed to regenerate the reference cameras. It is not included.
