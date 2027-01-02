# ReflectSix

Screen-space reflections for Single Player Tarkov. ReflectSix replaces Tarkov's built-in SSR with its own
reflections on water, puddles, glass and wet ground. They stay stable in motion and are correct in VR, where
the game's own SSR doesn't work at all. Works on flatscreen and in VR.

Support my work on Ko-fi: https://ko-fi.com/matsix

## Features

- Smooth reflections on rough surfaces
- Follows the game's own rules for how strongly things reflect, so leaves and grass stay natural in the rain
- Water flows down walls when it's raining
- Better Water: the sea, lakes, rivers and flooded rooms keep Tarkov's colours but mirror like real water
- Water that moves: swell and breaking waves on the coasts, currents and rapids in rivers, ripples on ponds, made for each map
- The raid's wind moves the water: still ponds when it is calm, rough water and gusts when it blows
- Compatible with CloudSix, base game SSR does not reflect my clouds
- Compatible with SPT-VR

## Requirements

- SPT 4.1 or SPT 5.0. Each has its own download.

## Install

1. Extract the release for your SPT version into your SPT folder. You should end up with:
   ```
   BepInEx/plugins/ReflectSix/ReflectSix.dll
   BepInEx/plugins/ReflectSix/Assets/reflectsix
   BepInEx/plugins/ReflectSix/Assets/reflectsixwater
   ```
2. In Tarkov's graphics settings, turn **SSR on**. ReflectSix stops the game's SSR from rendering, but the setting
   puts the game's materials in the state ReflectSix's reflections expect. With it off, wet surfaces can show
   blinding baked reflections, especially at night.
3. Launch the game.

## Settings

Open the in-game configuration manager (F12) or edit `BepInEx/config/com.matsix.reflectsix.cfg`.
These are the main ones. The Advanced view has many more.

| Setting | Default | What it does |
|---|---|---|
| Enabled | On | Turns ReflectSix's reflections on or off. |
| Disable Tarkov SSR Render | On | Stops the game's own SSR from drawing, so the two never stack. |
| Intensity | 1 | Reflection strength. 1 is physically based. |
| Smoothness Cutoff | 0.7 | Only surfaces at least this smooth reflect. Lower it for reflections on duller surfaces too; 0 lets every surface with any gloss reflect, as the game's own SSR does. |
| Reflection Softness | 0 | Extra blur on every reflection. 0 is razor sharp. |
| Better Water | On | Draws the game's water with ReflectSix's own shader. Off brings back Tarkov's water. |
| Water Mirror Strength | 0.02 | How much the water mirrors looking straight down. 0.02 is real water, 0.06 to 0.12 gives clearer reflections near you, 0.44 is Tarkov's sea on SPT 5.0. |
| Water Waves | On | The surface of the water really moves. Only looks: where the water counts as water for the game does not change. Off is a flat surface. |
| Wave Height | 1 | How high the waves are. 0.5 is calm, 2 is rough. |
| Waves Follow Wind | On | The raid's wind moves the water: ponds and lakes lie almost still when it is calm and get rough when it blows. Off is always a light breeze. |
| Rain Streaks On Walls | 0.4 | Strength of the rain running down walls. |
| Game Gloss Curve | Strength | The game SSR's strength curve: half-glossy surfaces (leaves, wet grass, painted metal) reflect far less, mirror-like ones stay the same. StrengthAndBlur softens those reflections too; Off is the old curve. |
| Instanced Foliage Reflection | 0.25 | Reflection kept on the grass and plants the game draws with GPU Instancer. 0.25 is the game's own share; 1 is no change. (SPT 4.1 only.) |
| Occlusion Dims Reflections | On | The game's own occlusion rule for its sky reflection, applied to these. Dark crevices and the inside of bushes reflect less. In SPT 4.1 trees and grass are drawn fully occluded, so rain gloss on leaves stays dim too. |
| Temporal Smoothing | 0.8 | Denoises the reflections, at the cost of some smudging in motion. |
| Ray Steps | 160 | How far a ray can travel across the screen. |
| Max Distance | 160 | How far a reflected ray may travel, in metres. |

The Advanced view also has glossy and stochastic options, trace tuning, a half-resolution trace and debug views.

## Performance

If you need frames back:

- Keep **Half-Resolution Trace** on (Advanced view, on by default). It's the biggest win for a small quality cost.
- Lower **Ray Steps**. This also tends to make reflections steadier.
- Raise **Smoothness Cutoff** so fewer surfaces are traced.
- Turn **Water Waves** off. It only costs anything while water is in view, apart from a very small fixed part.
- Keep **Half-Resolution Denoising** at **Everything** (Advanced view, the default). **Off** gives sharper mirror-like reflections and costs more.

## Compatibility

- **CloudSix (optional, recommended):** turn on CloudSix's **Publish Sky For Reflections** and ReflectSix reflects the live sky and clouds in every direction, with no seam. A roof check keeps clouds out of indoor reflections. Without CloudSix, sky that isn't on screen falls back to the game's baked reflection probes.
- **FogSix:** reflections are drawn before the fog, so they get fogged like the rest of the scene. The path from the surface to what it reflects is fogged too. ReflectSix works the same with or without FogSix.
- **SPT-VR:** supported.

## Known limitations

- Reflections are drawn before transparent objects, so they appear under glass and smoke rather than on top.
- Reflections in a magnified scope (Reflections In Scopes, on by default) cost about as much again while you aim through it.

## Building from source

```sh
dotnet build ReflectSix.sln -c Release
```

This builds both versions: `bin/Release/SPT41/ReflectSix.dll` and `bin/Release/SPT50/ReflectSix.dll`. `Shared` holds the
code both use, `SPT41` and `SPT50` what differs. Add `-p:DeployMod=true` to copy each DLL into the game folder set as
`GameFolder` in its project file.

The SPT 5.0 project reads its references from the SPT 5.0 folder set as `GameFolder` in `SPT50/ReflectSix.SPT50.csproj`.
Start that game once first.

The SPT 4.1 project references the game's DLLs from a local `libs/` folder that isn't in the repository. Copy these
into it from your SPT 4.1 install:

- From `EscapeFromTarkov_Data/Managed`: `Assembly-CSharp.dll`, `Comfort.dll`, `Comfort.Unity.dll`, `UnityEngine.dll`, `UnityEngine.CoreModule.dll`, `UnityEngine.PhysicsModule.dll`, `UnityEngine.AssetBundleModule.dll`, `Unity.Postprocessing.Runtime.dll`
- From `BepInEx/core`: `0Harmony.dll`, `BepInEx.dll`
- From `BepInEx/plugins/spt`: `spt-reflection.dll`

The shaders ship compiled in the `reflectsix` bundle in each release, one for each SPT version. `reflectsixwater` holds the water data
of the maps and is the same for both. Their sources aren't part of this repository.

## Credits

- Tomasz Stachowiak, "Stochastic Screen-Space Reflections" (Frostbite, SIGGRAPH 2015).
- Morgan McGuire and Michael Mara, "Efficient GPU Screen-Space Ray Tracing" (2014).
- AMD FidelityFX SSSR.

## License

Copyright (C) 2026 matsix

The code in this repository is free software: you can redistribute it and/or modify it under the terms of the GNU
General Public License version 3 as published by the Free Software Foundation.

It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.

You should have received a copy of the GNU General Public License along with it in `LICENSE.txt`. If not, see
<https://www.gnu.org/licenses/>.
