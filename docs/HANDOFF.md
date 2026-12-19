# RIGS Splat handoff

Updated 18 December 2026. This handoff reflects the local workspace at the time of writing. The repository has extensive uncommitted changes and untracked files. Preserve them when continuing.

## Goal and current status

RIGS is a capture, conversion and playback toolkit for static and animated Gaussian splats. The long-term goal is to capture content from 3D applications and recorded multiview footage, encode it for streaming, and render it efficiently in Unity on Quest 2 and newer headsets. The user values sharpness, stable transitions and large scans. For the current mobile baseline, use a shared 50,000–62,500 visible-splat budget at 750 pixels per eye, with 72 fps as the target. Other quality settings may trade frame rate for fidelity.

The current Unity renderer uses spatial pages, adaptive selection, shared stereo sorting and a Flow transition strategy. The interactive Quest app uses Flow for spatial scans. Silk is an experimental depth-crossing and lighting filter evaluated on PC and Quest 2. It reduces larger brightness changes but is too expensive to use as the default on Quest 2.

The user wants the local [progress page](../Progress.html) kept open and updated during future work. It currently shows the refitted scans from PC. The Quest 2 Flow versus Silk comparison is still in its view list. Use `research/progress.py` and the report scripts to update `progress-data.js` atomically. The dashboard and local output files are workspace artifacts.

## Where to start

- [README](../README.md) covers setup, controls, conversion and the device library.
- [Quest 2 Flow and Silk results](quest/QUEST-SILK-DEVICE.md) describes the latest headset tests and their limits.
- [Refitted detail levels](quest/QUEST-REFINE.md) covers the newest quality work: refitted copies of all three scans in `outputs/Sharp`, what extra sublevels cost, and the licence note. On Quest 2 the refitted Church holds 71.8 fps, like the original. Haus and Lioness are measured on PC only.
- [Flicker of distant parts](quest/QUEST-FAR.md) explains why far sky and trees flickered in Church and what changed in the player. Flicker measured on PC, Church still runs at 71.8 fps on Quest 2 with both fixes. A look at the second one, for head turns, in the headset is open.
- [Faster chunk loading](quest/QUEST-CHUNKS.md) explains why detail arrived late while walking and what changed in player 0.1.8. The longest backlog on Quest 2 fell from 89 to 4 frames at the same 71.8 fps. Player 0.1.10 shows loaded chunks sooner and plans in less time, its Quest 2 run is open.
- [Quality on every device](ADAPTIVE-QUALITY-PLAN.md) covers the performance to quality slider and the higher splat limits in player 0.1.12. Measured on PC only, its Quest 2 run is open.
- [Several scans in one scene](quest/QUEST-SCENES.md) covers the shared splat budget, the smaller versions of still scans and the combined sort in player 0.1.11. Measured on PC only, its Quest 2 run is open.
- [Occlusion culling](quest/QUEST-OCCLUSION.md) measures how much of Church is hidden by itself and tests a depth map made from the largest splats. It removes 38% of the blending on PC but costs 4.8 ms on Quest 2, so it was not added.
- [Converting inside Unity](guides/UNITY-CONVERT.md) covers **RIGS → Convert...** from the separate [RigsConverter](../packages/RigsConverter/README.md) plugin, its C# packer and the optional sharpening of any scan. Its output has not run on Quest 2.
- [Range and FOV detail priority](quest/QUEST-PRIORITY.md) covers the Detail menu option, its PC results and limits.
- [PC Silk experiment](quest/QUEST-SILK.md) and [Church Flow](quest/QUEST-FLOW.md) explain the renderer changes and previous comparisons.
- The player is the [RigsPlayer](../packages/RigsPlayer/README.md) package. [RigsTestHarness.cs](../RigsUnity/Assets/RigsV6/Sample/RigsTestHarness.cs) holds the presets, ports and benchmark modes of the test app and drives that package.
- The Unity project is [RigsUnity](../RigsUnity). Use Unity 6000.3.21f1. The PC simulator is launched through **RIGS → Play Quest 2 simulator**.
- Core renderer files are [RigsGpu.cs](../packages/RigsPlayer/Runtime/RigsGpu.cs), [Select.compute](../packages/RigsPlayer/Runtime/Shaders/Select.compute), [Splat.shader](../packages/RigsPlayer/Runtime/Shaders/Splat.shader) and [SpatialCache.cs](../packages/RigsPlayer/Runtime/SpatialCache.cs).
- [RigsPlayer.cs](../packages/RigsPlayer/Runtime/RigsPlayer.cs), [HausMenu.cs](../RigsUnity/Assets/RigsV6/Sample/HausMenu.cs), [PerchViewer.cs](../RigsUnity/Assets/RigsV6/Sample/PerchViewer.cs) and [SceneLibrary.cs](../RigsUnity/Assets/RigsV6/Sample/SceneLibrary.cs) implement playback, placement, controls and file selection.
- [QuestComparison.cs](../RigsUnity/Assets/RigsV6/Sample/QuestComparison.cs) and [MotionTrial.cs](../RigsUnity/Assets/RigsV6/Sample/MotionTrial.cs) provide opt-in device benchmark routes.
- [gs_import](../tools/gs_import) contains converters and scene-specific spatial preprocessing. [spatial_server.py](../tools/spatial_server.py) serves converted archives over local HTTP range requests.

## Files and deployment

Five verified archives are available in `E:\Rigs`. They are Church-Refit.rigs, Haus-Spatial.rigs, Lioness-Spatial.rigs, Perch-v6.rigs and mma.rigs. The checksum record is [archives.json](../outputs/QuestSilk/archives.json). The files were also copied to Quest 2 and verified against their PC copies.

The current Quest app is **RIGS**, package `com.sidequest.rigs`. Its APK is [RIGS.apk](../outputs/QuestSilk/RIGS.apk). The previous `com.rigs.haus` installation was left intact with separate data. The user can put additional compatible RGS6 archives in `Android/media/com.sidequest.rigs/RIGS` over USB. Reopen the menu to rescan. Known archives have predefined placements. Additional files use a generic initial placement and local playback.

The Unity project has a new Detail row in the menu (Balanced, Range, FOV). It is checked on PC only, and the installed app and current APK do not include it. The menu offers scene, source, scale and quality. Spatial quality settings are Adaptive at 750 px, High at 1,008 px and Ultra at 1,296 px per eye. High and Ultra target 62,500 splats and reduce foveation. Tree Creature and MMA use their own animated playback paths. Hand and controller locomotion, pointer interaction and two-hand manipulation have been implemented. Earlier user testing confirmed the Greenfield-style hand gestures and controller movement worked. The latest menu and MMA orientation still need an in-headset user check.

The menu follows the [AltVR branding](https://altvr.app/branding). Colours and brand files are in `AltTheme.cs` and `Resources/AltVR`, and `HausPanel.shader` draws the rounded shapes. The menu shows no logo, by request. Labels use Varela Round unless `Montserrat-SemiBold.ttf` is added to that folder. `Checks.BrandMenu` renders the menu states on PC. The new look has not been installed on Quest 2.

MMA now has a complete conversion, `outputs/MMA/mma-full.rigs`, made by [convert_mint.py](../tools/convert_mint.py). It keeps every splat, orientation, animated color and harmonics from the MINT, and loads in place of `mma.rigs` when both are in the same folder. Playback is in [RigsAnimatedClip.cs](../packages/RigsPlayer/Runtime/RigsAnimatedClip.cs) and [RigsMovie.compute](../packages/RigsPlayer/Runtime/Shaders/RigsMovie.compute). New conversions use the profile name `anim-1`. The player still opens the older name `mint-gs-1`, which `mma-full.rigs` has. PC draws all splats. Mobile uses Auto by default ([AutoQuality.cs](../packages/RigsPlayer/Runtime/AutoQuality.cs)). It glides between 40,000 and 120,000 splats and steps the eye resolution to hold the display rate, also for Tree Creature (resolution only). Fixed 100,000 and 150,000 remain selectable. `Checks.AutoChecks` simulates the controller on PC. Auto has not been tried on a headset yet. In a short Quest 2 session on 2026-12-18 with the headset worn, 62,500 splats at 750 px held about 71 fps, 100,000 at 1,008 px about 52 fps, and 150,000 at 1,296 px about 30 fps. Visual approval is still open. `Checks.MintChecks` renders the reference views.

MMA's supplied archive has a tilted floor. `PerchViewer.SubjectRotation` applies a fitted correction to the known MMA scene without rewriting the archive. The corrected view was checked on PC. The user had reported an approximately 45-degree tilt in the headset.

Conversion is performed on PC. The device reads converted RIGS data locally or streams byte ranges. Spatial archives retain all source splats in a packed finest level, so the geometry is recoverable. The generic static converter is not a universal spatial converter. The full spatial pipelines are currently scene-specific. The existing MINT work uses public code and user-provided data. Do not assume native Gracia compatibility.

## Latest measurements

The following are single Quest 2 runs with local archives. Each timed route has 1,800 stereo updates after warmup. The comparison used 750 px per eye and an adaptive shared 50,000–62,500 budget.

| Scene | Flow FPS | Silk FPS | Pixels changing by over five luma levels per update, Flow to Silk |
| --- | ---: | ---: | ---: |
| Church | 71.8 | 50.7 | 84.1 to 25.0 |
| Haus | 68.5 | 42.1 | 496.5 to 324.5 |
| Lioness | 71.8 | 65.8 | 379.6 to 95.4 |

Nine matched still views per scene showed retained edge contrast differences under 0.08 percentage points. Mean absolute brightness change increased slightly on Church and Haus and decreased slightly on Lioness. The paired image test holds camera pose fixed to measure rendering changes, so it excludes head motion and compositor effects.

On Church with Flow, High averaged 61.7 fps and Ultra 34.6 fps. Those higher-quality trials measured timing. The sharpness comparison above was performed at 750 px. Tests were individual runs without thermal normalization. The main Flow and Silk comparison used the benchmark build before the package rename. High and Ultra used the new package and shared folder. One earlier startup failed to render off-head, and another lost Vulkan submission. Both were discarded.

The interactive results, matched images and raw JSON are under [outputs/QuestSilk](../outputs/QuestSilk). [QUEST-SILK-DEVICE.md](quest/QUEST-SILK-DEVICE.md) gives the measurement definitions and commands. The progress page is the easiest way to inspect the images.

## Reproduction and safeguards

For PC, open the Unity project and run the simulator as described in the README. The editor method `RigsV6.Editor.Checks.FlowMenuChecks` checks menu mappings, pointer regions, motion, scene changes and both eyes when local scene files are available.

For Quest benchmarking, use [tests/quest_silk_run.py](../tests/quest_silk_run.py) with the verified Quest 2 serial and `--resting`. The user explicitly requested Quest 2 only. Do not use Quest 3. Automated routes include abrupt turns, so establish that the headset is awake and resting off-head before starting. The script guards against concurrent viewer processes and GPU failures. Use the commands in [QUEST-SILK-DEVICE.md](quest/QUEST-SILK-DEVICE.md), then run the results and publish scripts. Full-scan references require the original source files and the local Church array described in that document.

The user has previously asked for PC-only tests when the headset was charging. Follow the scope specified for each new request. Headset performance, thermals and user comfort cannot be established from the PC simulator.

## Outstanding work

0. Sync the Detail option into `RigsQuest`, build a new APK and run `RangeChurch`, `FovChurch`, `RangeHaus`, `FovHaus`, `RangeLioness` and `FovLioness` on Quest 2 beside fresh Flow runs. Then follow the [quality plan](https://claude.ai/artifact/YPoRLZDqzRWvGrgfboBRGs).
1. Validate the new package, file browser, High and Ultra settings and corrected MMA orientation with the user wearing Quest 2. Device installation and archive checksums succeeded, while interactive validation of this latest build remains open.
2. Reduce Silk's GPU cost before considering it for normal mobile playback. Profile the 96-entry neighbor search, additional shader work and GPU frame time on the device. Compare against Flow on identical routes and preserve sharpness and the selection budget.
3. Continue reducing chunk transitions, shimmer and holes without introducing visible rectangular regions. Compare both motion and settled image quality against the full scan, and report the time and memory costs.
4. The Unity converter now builds spatial archives from any still scan of 750,000 splats or more. Test its output on Quest 2, and lower that limit in `SpatialCache.Open` if smaller scans need it. Preserve input attributes and validate supported PLY, SPLAT, SPZ and SOG variants. Animated and recorded-footage pipelines need separate validation.
5. Review the current uncommitted changes and private assets before any commit or push. The private repository was initialized previously, but the latest work has not been committed or pushed. Generated scans, footage, APKs and caches are local and should not be published inadvertently.

## Git and workspace notes

Run `git status --short` before editing. The worktree contains changes spanning several previous tasks, including renderer code, Unity settings, conversion scripts, reports and documentation. Do not reset or discard them. `RigsQuest` is the Android build project and `RigsBench` is the isolated PC benchmark project. They are local build copies. Check synchronization with `RigsUnity` before using them. Avoid overwriting changes in an open Unity editor.

The latest automated checks included Unity menu and pointer checks, Quest stereo routes, archive hashes, Python report generation and a headless browser check of the progress comparison. See the linked reports for actual test scope and limitations.
