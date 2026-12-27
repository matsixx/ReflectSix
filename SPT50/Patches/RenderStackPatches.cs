// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using HarmonyLib;
using ReflectSix.Source;
using RenderStackStructure.Core;
using RenderStackStructure.SsrStructure;
using SPTushonka.Reflection.Patching;
using System.Reflection;

namespace ReflectSix.Patches
{
    // Runs for every camera of the game's renderer, in every scene. Afterwards the size and projection of this frame are
    // set and the camera is about to draw. Last of all mods: TraceSix hooks in here too, and its reflection answers must be
    // this frame's.
    internal class CameraRenderPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CameraRenderer), nameof(CameraRenderer.Render));
        }

        [PatchPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(CameraRenderer __instance)
        {
            SsrView.PreRender(__instance);
        }
    }

    internal class CameraDisposePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CameraRenderer), nameof(CameraRenderer.Dispose));
        }

        [PatchPrefix]
        private static void Prefix(CameraRenderer __instance)
        {
            SsrView.Release(__instance);
        }
    }

    // The game's own reflections, recorded every frame for each camera. The setting itself stays on: it puts the game's
    // materials in the state our reflections expect.
    internal class GameSsrPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ScreenSpaceReflectionsRenderer), nameof(ScreenSpaceReflectionsRenderer.Render));
        }

        [PatchPrefix]
        private static bool Prefix(ScreenSpaceReflectionsRenderer __instance)
        {
            if (!SsrView.Replaces(__instance)) return true;
            __instance._commandBuffer.Clear();
            return false;
        }
    }
}
