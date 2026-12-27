// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // One for each camera's view (SsrView)
    internal sealed partial class SsrRtRays
    {
        public readonly CommandBuffer Buffer = new CommandBuffer();
        private readonly Il2CppStructArray<RenderTargetIdentifier> _targets = new Il2CppStructArray<RenderTargetIdentifier>(2);

        // Every frame, before SsrRenderer.Render. false = no rays this frame.
        public bool Record(Camera cam)
        {
            if (!Wanted(cam))
            {
                OfferedFrame = -1;
                return false;
            }
            Record(cam, Buffer);
            Buffer.SetRenderTarget(PassTarget.PictureId);   // the game goes on drawing there
            return true;
        }

        private void SetTargets(CommandBuffer buffer)
        {
            _targets[0] = new RenderTargetIdentifier(_o);
            _targets[1] = new RenderTargetIdentifier(_d);
            buffer.SetRenderTarget(_targets, _targets[0]);
        }

        public void Release()
        {
            Buffer.Release();
            Free();
        }
    }
}
