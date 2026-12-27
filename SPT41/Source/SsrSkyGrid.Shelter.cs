// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using UnityEngine;

namespace ReflectSix.Source
{
    internal sealed partial class SsrSkyGrid
    {
        // Is the point inside one of the game's shelter volumes?
        private static bool Sheltered(Vector3 p)
        {
            for (int k = 0; k < _shelters.Count; k++)
            {
                Vector3 q = _shelters[k].MultiplyPoint3x4(p);
                if (Mathf.Abs(q.x) < 0.5f && Mathf.Abs(q.y) < 0.5f && Mathf.Abs(q.z) < 0.5f) return true;
            }
            return false;
        }
    }
}
