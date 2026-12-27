// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // Stands in for the material in the shared code. The values the shader reads go into the buffer as globals, in the order of
    // the passes: a value set on the material would be the last one written, for every pass of the frame.
    internal sealed class PassMaterial
    {
        private static readonly Dictionary<string, int> Ids = new Dictionary<string, int>();

        public readonly Material Unity;
        public readonly int passCount;

        public PassMaterial(Material material)
        {
            Unity = material;
            passCount = material.passCount;
        }

        public static implicit operator Material(PassMaterial material) => material.Unity;

        private static int Id(string name)
        {
            if (!Ids.TryGetValue(name, out int id)) Ids[name] = id = Shader.PropertyToID(name);
            return id;
        }

        public int FindPass(string name) => Unity.FindPass(name);
        public bool HasProperty(string name) => Unity.HasProperty(name);

        public void SetFloat(string name, float value) => Graphics.Buffer.SetGlobalFloat(Id(name), value);
        public void SetInt(string name, int value) => Graphics.Buffer.SetGlobalInt(Id(name), value);
        public void SetVector(string name, Vector4 value) => Graphics.Buffer.SetGlobalVector(Id(name), value);
        public void SetMatrix(string name, Matrix4x4 value) => Graphics.Buffer.SetGlobalMatrix(Id(name), value);
        public void SetFloatArray(string name, FloatArray values) => Graphics.Buffer.SetGlobalFloatArray(Id(name), values);
        public void SetTexture(string name, Texture texture) => SetTexture(Id(name), texture);
        public void SetTexture(int id, Texture texture) => Graphics.Buffer.SetGlobalTexture(id, new RenderTargetIdentifier(texture));
    }
}
