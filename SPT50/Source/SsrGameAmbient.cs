// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

namespace ReflectSix.Source
{
    // What the shared passes need from the game for the picture that is being made (SsrRenderer.Render fills it in).
    internal static class SsrGameAmbient
    {
        // How strongly the game's ambient pass added its sky cube's reflection, -1 = no ambient pass
        public static float ReflectionIntensity = -1f;

        // Nothing marks what GPU Instancer draws in SPT 5.0
        public static bool GpuiDepthValid => false;
        public static float InstancedFoliage => 1f;
    }
}
