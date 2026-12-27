// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    internal static partial class SsrBench
    {
        public static bool CanRead => SystemInfo.supportsAsyncGPUReadback;
        public static RenderTextureFormat CountFormat => SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8) ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;

        // rt: white where a pixel reflects. Let go once read.
        public static void Count(RenderTexture rt)
        {
            _all = (long)rt.width * rt.height;
            AsyncGPUReadback.Request(rt, 0, r =>
            {
                _reflecting = -1;
                if (!r.hasError)
                {
                    var d = r.GetData<byte>();
                    int stride = Mathf.Max(1, d.Length / Mathf.Max(1, r.width * r.height));
                    long n = 0;
                    for (int i = 0; i < d.Length; i += stride) if (d[i] > 127) n++;
                    _reflecting = n;
                }
                Free(rt);
            });
        }

        // rt: the probe pass's picture (ARGBFloat: how the ray ended, loop turns, depth reads, crossings bisected).
        public static void Probe(RenderTexture rt)
        {
            AsyncGPUReadback.Request(rt, 0, r =>
            {
                if (!r.hasError)
                {
                    var d = r.GetData<float>();
                    for (int e = 0; e < Ends; e++) { _rays[e] = 0; _iters[e] = _reads[e] = _refines[e] = 0.0; _longest[e] = 0f; }
                    for (int i = 0; i + 3 < d.Length; i += 4)
                    {
                        int e = Mathf.Clamp(Mathf.RoundToInt(d[i]), 0, Ends - 1);
                        _rays[e]++;
                        _iters[e] += d[i + 1];
                        _reads[e] += d[i + 2];
                        _refines[e] += d[i + 3];
                        if (d[i + 1] > _longest[e]) _longest[e] = d[i + 1];
                    }
                    _probe = 1;
                }
                Free(rt);
            });
        }

        private static void Free(RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            Object.Destroy(rt);
        }
    }
}
