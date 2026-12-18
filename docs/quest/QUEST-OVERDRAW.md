# RIGS v6 · Church Near and the desktop Quest preview

> This is a report of an earlier test. The simulator now opens one `.rigs` file that you choose, without scene or technique buttons.

## Try it in Unity

Open **RigsUnity** with Unity 6000.3.21f1 on Windows and choose **RIGS → Play Quest 2 simulator**, or open **Assets/Sample/QuestSimulator.unity** and press Play. Focus the Game tab. No headset, server or OpenXR session is required. Leave the outputs folder next to RigsUnity.

| Control | Effect |
|---|---|
| Drag with either mouse button | Look around |
| W A S D | Move horizontally |
| Q / E | Descend / ascend |
| Left Shift | Move faster |
| Mouse wheel | Change field of view |
| R | Restore the scene's starting camera |
| Tab | Show one eye or both eyes |
| Space | Pause or resume MMA |
| H | Hide or restore controls |

The top row switches among Church Near, Church Indexed, Church Fine, Haus Indexed, Haus Fine and MMA. Switching presets within the same scan keeps your position. The local files are outputs/Surface/Church-Fine.rigs, outputs/Spatial/Haus-Spatial.rigs and outputs/MMA/mma.rigs. The source kit excludes these large scene files. Run the menu command in the original workspace for the fully populated demo.

The preview renders two 750 × 824 textures using a shared stereo cut, a 0.064 scan-unit eye separation and a 72 fps target. Both textures are rendered even with one eye displayed. It uses the real local range reader, GPU selection, page cache, fade budget and stereo instanced shader. Its FPS counter measures the PC. Mobile tiling, foveation, controller input, thermal limits, the Quest compositor and Vulkan multiview timing require headset tests.

## Exterior camera

The Church starting point and reset use (-8.1, 2.2, -9.5) in Unity scan coordinates. A nearby sample of the scan has a median height of -0.66. The desktop shot faces 15° to the right of forward with a 15.5° upward pitch and a 70° vertical field of view. The camera fit uses the tower, ledges and arches as landmarks. It is an approximation of the supplied view with increased clearance. The headset keeps the same position and heading, with the headset controlling pitch and field of view.

The new stereo replay follows the courtyard at heights 2.08–2.32. Its 1,800 intervals are sampled every twelfth frame. It includes sharp turns and a separate stationary recovery check. At rest an upgrade may briefly need many small pages. The controller now lets that queue drain. It still reduces the budget on a late frame.

| Raised route on PC | Indexed | Church Near |
|---|---:|---:|
| Detail pages ready on entry | 1,440 / 1,864 | 1,595 / 1,903 |
| Mean visible requests pending | 37.81 | 26.44 |
| New loads outside both eyes after the first sample | 0% | 57.5% |
| Data read including startup | 23.00 MB | 36.76 MB |
| GPU buffers | 58.43 MB | 58.43 MB |
| Peak selection in samples | 62,493 | 62,499 |
| Level switches | 9,257 | 9,793 |
| Settled tower PSNR | 18.63 dB | 19.14 dB |
| Pixels below half opacity in four moving views | 117 | 52 |

Near preloads a band extending to 1.45 times the projected view bounds, weighted toward the turn. The visible queue goes first. A plan admits up to 32 speculative pages and leaves space for priority work. 940 of 2,394 offscreen loads subsequently received a direct request during this route. Read traffic and level switches increased. The test does not show that visible popping is gone.

The finest pages require an estimated surface distance below 2.52 scan units on entry and exit beyond 2.8. The next level uses 6.75 and 7.5. The estimate subtracts half the robust cell span, capped at 1.25, from center distance. A bounded projected scale increase targets smaller coarse splats, with no extra enlargement for the finest level or environment shell. With the same Near cut and extra scaling disabled, tower PSNR was 18.71 dB and 117 pixels fell below half opacity. The four images total 2,472,000 pixels. Low opacity can reflect real openings. Walls and sky still lack some full-scan detail. The earlier, lower route had 118 small isolated low-opacity pixels both ways. Its results are kept separately in near.json.

The large tower image is a settled 1196 × 824 monoscopic capture. Its independent reference projects the source PLY through the same desktop camera. Use RigsV6.Editor.Checks.ExteriorChecks and tests/exterior_metrics.py for the elevated replay. The full reference can be regenerated with tests/church_map.py and tests/tower_reference.py. This requires the original Church ZIP, several GB of temporary space and the project's Python dependencies.

## Quest 2 overdraw comparison

Earlier local tests used the original route with a 360-frame warmup and 1,800 timed intervals for each mode, 750 px per eye, Vulkan and single-pass multiview. Each API sample covers one second. A late interval exceeds 20.83 ms. The two indexed runs each reached 72 in all 24 sampled seconds with zero stale frames. This does not guarantee every interval met 13.89 ms. The raised route and final stationary fix await hardware verification.

| Measured on Quest 2 | Haus Fine | Haus Indexed | Church Fine | Church Indexed |
|---|---:|---:|---:|---:|
| Mean fps | 68.41 | 71.84 | 70.09 | 71.84 |
| GPU time in ms | 11.40 | 8.68 | 11.19 | 7.42 |
| Late intervals | 44 | 0 | 10 | 0 |
| Stale frames | 193 | 0 | 64 | 0 |
| Layers per pixel | 38.20 | 36.69 | 41.42 | 40.53 |
| PSNR vs scan in dB | 19.822 | 19.838 | 23.273 | 23.265 |
| SSIM vs scan | 0.519 | 0.518 | 0.640 | 0.640 |

Indexed reuses four corners per quad, premultiplies vertex color, and clips faint tails using opacity after the fade. Layers count covered fragments in a separate additive half-float pass on four settled views. The GPU gain includes all changes. The test does not isolate a contribution from overdraw alone. Camera-matched images and runtime samples are in outputs/Overdraw. Run python tests/quest_overdraw.py for the original comparison.

## MMA and installation

The local conversion uses the supplied mintfmt Python source in .research/mint-supplied/src. Run python tools/convert_mma.py followed by the path to mma.mint. It targets the supplied layout 3 clip. It retains all 1,619 frames at 50 fps, uses stable per-segment weighted sampling and encodes 50,000 live points per frame. RGS6 profile frame-gs-1 stores three 16-bit coordinates, half-float radius and 8-bit RGBA. Rotation and higher SH terms are omitted. Independent sampling across segments can shimmer. The 971,400,134-byte file needs about 240 Mbps before protocol overhead for real-time streaming. Prefer Local. Slower links can hold a frame until its successor arrives. The PC loop returned to a byte-identical opening image. Quest 2 verified the local checksum and a stereo draw of 50,000 splats. Sustained headset playback remains unmeasured.

The updated APK is outputs/Overdraw/Church-Near.apk. In this workspace Quest-Near.ps1 -Install installs it on the previously identified Quest 2 and copies the local test files. Without -Install the script only opens the interactive viewer. No automatic turns are started. Church Near is selected when the full Church file is available at launch. Both Unity projects disable the splash screen and Unity logo. The earlier hardware build includes MMA and splash removal. The raised camera APK was built after the headset went offline.

[Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by cows. Derived Church captures and archive are licensed under [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). See outputs/Residency/church-license.txt. Keep MMA local.
