// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using RenderStackStructure.WaterStructure;
using UnityEngine;

namespace ReflectSix.Source
{
    // SPT 5.0: one profile for all maps names the shader, and every camera with a render stack (a scope's too) makes a material
    // from it.
    internal static partial class SsrWater
    {
        private static Shader ShaderOtherThan(Shader shader)
        {
            foreach (WaterProfile profile in EngineCalls.FindLoaded<WaterProfile>())
            {
                Shader now = profile._waterSettings?._shader;
                if (now != null && !EngineCalls.IsSame(now, shader)) return now;
            }
            return null;
        }

        // Unity does not see references held by a plugin
        private static void Keep(Shader shader) => shader.hideFlags |= HideFlags.DontUnloadUnusedAsset;

        private static int Swap(Shader from, Shader to)
        {
            foreach (WaterProfile profile in EngineCalls.FindLoaded<WaterProfile>())
            {
                RenderStackStructure.WaterStructure.WaterSettings settings = profile._waterSettings;
                if (settings != null && EngineCalls.IsSame(settings._shader, from)) settings._shader = to;
            }
            int count = 0;
            foreach (Material material in EngineCalls.FindLoaded<Material>())
            {
                if (material == null || !EngineCalls.IsSame(material.shader, from)) continue;
                material.shader = to;
                count++;
            }
            return count;
        }
    }
}
