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
    // Stands in for UnityEngine.Graphics in the shared code: records into the command buffer of the picture that is being made
    // (SsrView), which the camera runs in its frame.
    internal static class Graphics
    {
        public static CommandBuffer Buffer;

        public static void Blit(PassTarget source, PassTarget target, PassMaterial material, int pass)
        {
            Buffer.Blit(source.Id, target.Id, material.Unity, pass);
        }

        // No pass of ours: the source as it is
        public static void Blit(PassTarget source, PassTarget target) => Buffer.Blit(source.Id, target.Id);
        public static void Blit(Texture source, PassTarget target) => Buffer.Blit(new RenderTargetIdentifier(source), target.Id);

        public static void CopyTexture(PassTarget source, int sourceElement, int sourceMip, PassTarget target, int targetElement, int targetMip)
        {
            Buffer.CopyTexture(source.Id, sourceElement, sourceMip, target.Id, targetElement, targetMip);
        }

        public static void SetRenderTarget(PassTarget target) => Buffer.SetRenderTarget(target.Id);
    }
}
