# Several scans in one scene

**Status:** player 0.1.11, measured on PC on 19 December 2026. The Quest 2 run is open.

**Result:** a church world with twelve objects draws 57,000 splats per frame on average instead of 314,000. On the PC a frame takes 2.5 to 2.7 ms instead of 3.1 to 3.3 ms. Objects that stand behind a wall of the church are now hidden by it.

![Church with twelve objects. Left: every player draws on its own. Right: the shared list](../images/scenes-church.webp)

Left, every player draws on its own, as before 0.1.11. Objects behind the wall show through it. Right, all players share one list of 62,500 splats. The wall and the objects are softer, because they share the budget that the church had alone before. The scan is [Church ruin (24M SH2)](https://superspl.at/scene/2a91c8c0) by [cows](https://superspl.at/user/notcows), [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The picture shows rings as objects. The measurements below used rings and two detailed scans.

## How it works

1. **Shares.** Every object gets a part of the budget by the square root of its area on screen times `Importance`. It never gets more than half a splat per pixel it covers. A spatial scan counts as 2.5 times a full screen, and gives back what it has no use for. Shares change gradually.
2. **Smaller versions.** When a still scan opens, pairs of splats are merged again and again, down to 64 or fewer. Any group of 64 splats can be swapped for its two finer groups, so the count follows the share in small steps. This happens in memory. Archives are unchanged.
3. **One list.** All cuts go into one list, which is sorted once and drawn once. Each splat carries the number of its player. The list is kept while nothing changes and the head rests.
4. **Hidden objects.** Unity tests a sphere around each object against the baked occlusion culling of the scene.

One player on its own uses none of this.

## Measurements

A walk through `Church-Refit.rigs` with twelve half-metre objects, 750 x 824 pixels, both eyes, budget 62,500.

| | Every player on its own | Shared |
| --- | ---: | ---: |
| Splats per frame, church and objects | 313,777 | 56,678 |
| Most splats in a measured frame | 472,791 | 68,731 |
| Time per frame on the PC | 3.1 to 3.3 ms | 2.5 to 2.7 ms |
| Recording on the main thread | 0.20 to 0.22 ms | 0.22 to 0.24 ms |
| Splats per frame, objects only | 258,925 | 34,710 |
| Time per frame, objects only | 1.7 ms | 0.5 ms |

- The total is over 65,000 splats in 42 of 574 sampled frames, and over 70,000 in 2. That happens while the church fades between two levels.
- Each kind of clip gives the same picture through the shared list as on its own. The largest difference is 8 of 255 levels.
- On a walk of 1 m/s towards twelve objects, rebuilding the list changes about 400 of 618,000 pixels by more than 5 levels, and 54 by more than 20.

## Open

- Speed on Quest 2. 62,500 splats are what the headset holds at 72 fps with one scan. More overlap between objects may cost more.
- A look in the headset at the softer walls and at the changes between sizes.
- Two players with the same file each load a copy. Sharing it would save memory.

## Run the checks

`Checks.SceneSpeed`, `SceneDetail`, `ScenePops` and `SceneCover` in [SceneChecks.cs](../../RigsUnity/Assets/RigsV6/Editor/SceneChecks.cs). Results go to `outputs/Scene`.
