// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using WaterSSR;

namespace ReflectSix.Source
{
    // SPT 4.1: every water belongs to a WaterForSSRv3, and is drawn anew each frame
    internal static partial class SsrWaterShape
    {
        private const string Version = "41";

        private static List<Water> Waters()
        {
            List<Water> found = new List<Water>();
            foreach (WaterForSSRv3 group in EngineCalls.FindInScene<WaterForSSRv3>())
                foreach (WaterObject water in group.Targets)
                    if (water?.Filter != null && water.Renderer != null && water.Filter.sharedMesh != null)
                        found.Add(new Water { filter = water.Filter, renderer = water.Renderer, game = water.Filter.sharedMesh });
            return found;
        }

        private static void SetTargets(CommandBuffer buffer, int layer, params RenderTexture[] textures)
        {
            RenderTargetIdentifier[] targets = new RenderTargetIdentifier[textures.Length];
            for (int index = 0; index < targets.Length; index++) targets[index] = new RenderTargetIdentifier(textures[index]);
            buffer.SetRenderTarget(targets, targets[0], 0, CubemapFace.Unknown, layer);
        }
    }
}
