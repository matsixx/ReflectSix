// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using ReflectSix.Patches;
using ReflectSix.Source;

namespace ReflectSix
{
    [BepInPlugin("com.matsix.reflectsix", "ReflectSix", ModVersion.Text)]
    public class Plugin : BasePlugin
    {
        public static ManualLogSource MyLog;

        internal static void LogDetail(string message)
        {
            if (SsrConfig.Debug != null && SsrConfig.Debug.Value) MyLog.LogInfo(message);
        }

        public override void Load()
        {
            MyLog = Log;
            SsrConfig.Bind(Config);

            new CameraRenderPatch().Enable();
            new CameraDisposePatch().Enable();
            new GameSsrPatch().Enable();

            MyLog.LogInfo("ReflectSix loaded!");
        }
    }
}
