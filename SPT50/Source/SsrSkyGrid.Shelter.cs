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
        // Is the point inside one of the game's shelter volumes? In plain maths: a Matrix4x4 method is a call into the game.
        private static bool Sheltered(Vector3 p)
        {
            for (int k = 0; k < _shelters.Count; k++)
            {
                Matrix4x4 m = _shelters[k];
                if (Mathf.Abs(m.m00 * p.x + m.m01 * p.y + m.m02 * p.z + m.m03) < 0.5f
                    && Mathf.Abs(m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13) < 0.5f
                    && Mathf.Abs(m.m20 * p.x + m.m21 * p.y + m.m22 * p.z + m.m23) < 0.5f) return true;
            }
            return false;
        }
    }
}
