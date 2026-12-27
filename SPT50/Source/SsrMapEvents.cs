// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReflectSix.Source
{
    // What has to happen once a frame and when a map's scenes arrive (a raid's come one by one).
    internal static class SsrMapEvents
    {
        private static int _frame = -1;
        private static int _sceneCount = -1;

        public static void Tick()
        {
            if (Time.frameCount == _frame) return;
            _frame = Time.frameCount;

            int sceneCount = SceneManager.sceneCount;
            if (sceneCount != _sceneCount)
            {
                _sceneCount = sceneCount;
                SsrSkyGrid.ClearAll();
                SsrBakedCube.Request(2f);
            }
            SsrBakedCube.Tick();
            SsrBench.Tick();
        }
    }
}
