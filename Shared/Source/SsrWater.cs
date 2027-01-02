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
    // "Better Water": the game's water drawn with a shader of our own. Same surfaces, colours, waves, foam and refraction values
    // (the game hands them over with every draw), but a mirror as strong as water's (2 % looking straight down unless the setting says more, the rest by
    // angle; the game's is 56 to 89 %), waves filtered for their distance, foam broken up instead of a solid line, and a shore
    // without a rim where the reflections stop.
    internal static partial class SsrWater
    {
        private static readonly int IdMinGloss = Shader.PropertyToID("_WaterMinGloss");
        private static readonly int IdMirror = Shader.PropertyToID("_WaterMirror");
        private static Shader _flat, _moving, _game;

        // moving: for "Water Waves", with the shader that makes its waves
        public static void SetShaders(Shader flat, Shader moving, Shader waves)
        {
            _flat = flat != null && flat.isSupported ? flat : null;
            _moving = moving != null && moving.isSupported ? moving : null;
            SsrWaterShape.SetShader(waves);
            if (_flat == null) Plugin.MyLog.LogWarning("[ReflectSix] The water shader is missing from the bundle: Better Water does nothing.");
        }

        // At each scan of the raid's materials, and when a setting changes. A raid brings its water with it.
        public static void Apply()
        {
            if (!SsrConfig.Enabled.Value || !SsrConfig.BetterWater.Value)
            {
                SsrWaterShape.Stop();
                if (_game != null) DrawWith(_game);
                _game = null;
                return;
            }
            if (!SsrRenderer.LoadShader() || _flat == null) return;
            // As rough as waves far away make it, but never so rough that it gets no reflections (they are full 0.15 above the cutoff)
            Shader.SetGlobalFloat(IdMinGloss, Mathf.Min(SsrConfig.SmoothnessCutoff.Value + 0.156f, 0.95f));
            Shader.SetGlobalFloat(IdMirror, SsrConfig.WaterMirror.Value);
            if (SsrConfig.WaterWaves.Value && _moving != null && SsrWaterShape.Apply())
            {
                DrawWith(_moving);
                return;
            }
            SsrWaterShape.Stop();
            DrawWith(_flat);
        }

        private static void DrawWith(Shader wanted)
        {
            for (int shaders = 0; shaders < 3; shaders++)
            {
                Shader now = ShaderOtherThan(wanted);
                if (now == null) return;
                if (!EngineCalls.IsSame(now, _flat) && !EngineCalls.IsSame(now, _moving))
                {
                    _game = now;
                    Keep(now);
                }
                int swapped = Swap(now, wanted);
                Plugin.LogDetail($"[ReflectSix] Better Water: {swapped} water materials drawn with {wanted.name} instead of {now.name}.");
            }
        }
    }
}
