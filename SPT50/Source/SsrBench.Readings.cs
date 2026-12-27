// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime.InteropTypes.Arrays;
using System.Collections;
using UnityEngine;

namespace ReflectSix.Source
{
    internal static partial class SsrBench
    {
        public static bool CanRead => true;
        public static RenderTextureFormat CountFormat => RenderTextureFormat.ARGB32;

        // A picture the frame's passes fill, read once the camera has surely drawn it.
        private const int FramesToRead = 4;
        private static RenderTexture _countPicture, _probePicture;
        private static int _readAt;

        // white where a pixel reflects
        public static void Count(PassTarget picture) => Keep(picture, ref _countPicture);

        // the probe pass's picture (ARGBFloat: how the ray ended, loop turns, depth reads, crossings bisected)
        public static void Probe(PassTarget picture) => Keep(picture, ref _probePicture);

        private static void Keep(PassTarget picture, ref RenderTexture kept)
        {
            picture.Create();
            kept = picture.Unity;
            _readAt = Time.frameCount + FramesToRead;
        }

        private static Il2CppStructArray<Color> Read(ref RenderTexture source)
        {
            Texture2D copy = new Texture2D(source.width, source.height, source.format == RenderTextureFormat.ARGBFloat ? TextureFormat.RGBAFloat : TextureFormat.RGBA32, false, true);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = source;
            copy.ReadPixels(new Rect(0f, 0f, source.width, source.height), 0, 0);
            RenderTexture.active = previous;
            Il2CppStructArray<Color> pixels = copy.GetPixels();
            Object.Destroy(copy);
            source.Release();
            Object.Destroy(source);
            source = null;
            return pixels;
        }

        private static void ReadPictures()
        {
            if (Time.frameCount < _readAt) return;
            if (_countPicture != null)
            {
                _reflecting = 0;
                System.ReadOnlySpan<Color> pixels = Read(ref _countPicture).AsSpan();
                _all = pixels.Length;
                foreach (Color pixel in pixels) if (pixel.r > 0.5f) _reflecting++;
            }
            if (_probePicture != null)
            {
                for (int e = 0; e < Ends; e++) { _rays[e] = 0; _iters[e] = _reads[e] = _refines[e] = 0.0; _longest[e] = 0f; }
                foreach (Color pixel in Read(ref _probePicture).AsSpan())
                {
                    int e = Mathf.Clamp(Mathf.RoundToInt(pixel.r), 0, Ends - 1);
                    _rays[e]++;
                    _iters[e] += pixel.g;
                    _reads[e] += pixel.b;
                    _refines[e] += pixel.a;
                    if (pixel.g > _longest[e]) _longest[e] = pixel.g;
                }
                _probe = 1;
            }
        }

        private static IEnumerator _run;

        // Once a frame
        public static void Tick()
        {
            if (_run == null)
            {
                if (!SsrConfig.CostNow.Value) return;
                SsrConfig.CostNow.Value = false;
                _run = Run();
            }
            ReadPictures();
            if (!_run.MoveNext()) _run = null;
        }
    }
}
