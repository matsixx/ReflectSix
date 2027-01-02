// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using HarmonyLib;
using System.Reflection;
using UnityEngine;
using WaterSSR;

namespace ReflectSix.Source
{
    // SPT 4.1: a map with water has a WaterRendererv3, which makes one material from its shader for every water of the map.
    internal static partial class SsrWater
    {
        private static readonly FieldInfo MadeMaterial = AccessTools.Field(typeof(WaterRendererv3), "material_0");

        private static Shader ShaderOtherThan(Shader shader)
        {
            foreach (WaterRendererv3 water in EngineCalls.FindInScene<WaterRendererv3>())
                if (water._shader != null && !EngineCalls.IsSame(water._shader, shader)) return water._shader;
            return null;
        }

        private static void Keep(Shader shader) { }

        private static int Swap(Shader from, Shader to)
        {
            int count = 0;
            foreach (WaterRendererv3 water in EngineCalls.FindInScene<WaterRendererv3>())
            {
                if (water._shader != from) continue;
                water._shader = to;
                Material made = MadeMaterial?.GetValue(water) as Material;
                if (made == null) continue;
                made.shader = to;
                count++;
            }
            return count;
        }
    }
}
