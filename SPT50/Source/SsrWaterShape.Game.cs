// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RenderStackStructure.WaterStructure;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // SPT 5.0: every water is a WaterObject. The game draws from a list it made before: a water that is switched off and on again
    // is drawn with the mesh it has now.
    internal static partial class SsrWaterShape
    {
        private const string Version = "50";

        private static List<Water> Waters()
        {
            List<Water> found = new List<Water>();
            foreach (WaterObject water in EngineCalls.FindInScene<WaterObject>())
            {
                MeshFilter filter = water.GetComponent<MeshFilter>();
                Renderer renderer = water.GetComponent<Renderer>();
                if (filter == null || renderer == null || filter.sharedMesh == null) continue;
                found.Add(new Water { filter = filter, renderer = renderer, game = filter.sharedMesh, redraw = () => Redraw(water) });
            }
            return found;
        }

        private static void Redraw(WaterObject water)
        {
            if (water == null || !water.enabled) return;
            water.enabled = false;
            water.enabled = true;
        }

        private static void SetTargets(CommandBuffer buffer, int layer, params RenderTexture[] textures)
        {
            Il2CppStructArray<RenderTargetIdentifier> targets = new Il2CppStructArray<RenderTargetIdentifier>(textures.Length);
            for (int index = 0; index < textures.Length; index++) targets[index] = new RenderTargetIdentifier(textures[index]);
            buffer.SetRenderTarget(targets, targets[0], 0, CubemapFace.Unknown, layer);
        }
    }
}
