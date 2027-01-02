// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.Weather;
using System;
using UnityEngine;

namespace ReflectSix.Source
{
    // The game's wind on the water: how high the small waves are, which way they run, and the gusts that go over it. The game
    // gives a new strength and one of eight directions every few minutes, and goes from one to the next in a straight line.
    internal static class SsrWaterWind
    {
        private const float Breeze = 0.25f;         // the wind without a wind: indoors, or switched off
        private const float TurnSeconds = 30f, StrengthSeconds = 12f;

        private static readonly int IdWay = Shader.PropertyToID("_SixWindWay"), IdWind = Shader.PropertyToID("_SixWind");

        private static Vector2 _way, _next, _blown;
        private static float _strength, _turned, _ask;
        private static bool _begun;
        private static Vector2 _game;
        private static bool _hasGame;

        public static void Forget() => _begun = false;

        // Once a frame, this long after the last. usual = where the waves run to without a wind
        public static void Frame(Vector2 usual, bool indoors, float passed)
        {
            _ask -= passed;
            if (_ask <= 0f || !_begun)
            {
                _ask = 1f;
                _hasGame = !indoors && SsrConfig.WavesFollowWind.Value && Read(out _game);
            }
            float strength = _hasGame ? Mathf.Clamp01(_game.magnitude) : Breeze;
            Vector2 way = !_hasGame ? usual.normalized : strength > 0.02f ? _game.normalized : _begun ? Latest : usual.normalized;
            if (!_begun)
            {
                _begun = true;
                _way = _next = way;
                _strength = strength;
                _turned = 0f;
                _blown = Vector2.zero;
                Plugin.LogDetail($"[ReflectSix] Water Waves: " + (_hasGame ? $"the game's wind, strength {strength:F2}, blowing to {way.x:F2}, {way.y:F2}." : "no wind here, a light breeze."));
            }
            _strength += (strength - _strength) * (1f - (float)Math.Exp(-passed / StrengthSeconds));

            // Waves cannot be turned (far from the map's middle they would race sideways): the ones that run the new way grow while
            // the old ones die down.
            if (_turned <= 0f && Vector2.Dot(way, _way) < 0.91f)
            {
                _next = way;
                _turned = 1e-4f;
            }
            if (_turned > 0f)
            {
                _turned += passed / TurnSeconds;
                if (_turned >= 1f)
                {
                    _way = _next;
                    _turned = 0f;
                }
            }
            _blown += Vector2.Lerp(_way, _next, _turned) * ((1.2f + 6f * _strength) * passed);
            Shader.SetGlobalVector(IdWay, new Vector4(_way.x, _way.y, _next.x, _next.y));
            Shader.SetGlobalVector(IdWind, new Vector4(_strength, (float)Math.Sin(_turned * Math.PI * 0.5), _blown.x, _blown.y));
        }

        private static Vector2 Latest => _turned > 0f ? _next : _way;

        private static bool Read(out Vector2 wind)
        {
            IWeatherCurve weather = WeatherController.Instance?.WeatherCurve;
            wind = weather != null ? weather.Wind : Vector2.zero;
            return weather != null;
        }
    }
}
