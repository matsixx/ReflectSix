// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using MathF = System.MathF;

namespace ReflectSix.Source
{
    // Unity's Mathf in plain C#: from a plugin, every UnityEngine.Mathf function is a call into the game.
    internal static class Mathf
    {
        public const float PI = MathF.PI;

        public static float Abs(float value) => MathF.Abs(value);
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Clamp(float value, float least, float most) => value < least ? least : value > most ? most : value;
        public static int Clamp(int value, int least, int most) => value < least ? least : value > most ? most : value;
        public static float Clamp01(float value) => Clamp(value, 0f, 1f);
        public static float LerpUnclamped(float from, float to, float share) => from + (to - from) * share;
        public static float Log(float value, float toBase) => MathF.Log(value, toBase);
        public static float Floor(float value) => MathF.Floor(value);
        public static int RoundToInt(float value) => (int)MathF.Round(value);
    }
}
