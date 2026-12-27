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
    // On the main camera (SsrRenderer.Render adds it)
    internal partial class SsrRtRays : MonoBehaviour
    {
        private const CameraEvent Evt = CameraEvent.AfterReflections;

        private Camera _cam;
        private CommandBuffer _cb;
        private bool _attached;

        private void Awake() => _cam = GetComponent<Camera>();

        private void OnPreRender()
        {
            if (!Wanted(_cam))
            {
                Detach();
                return;
            }
            if (_cb == null) _cb = new CommandBuffer { name = "ReflectSix RT Rays" };
            Record(_cam, _cb);
            if (_attached) return;
            _cam.AddCommandBuffer(Evt, _cb);
            _attached = true;
        }

        private void SetTargets(CommandBuffer buffer) => buffer.SetRenderTarget(new RenderTargetIdentifier[] { _o, _d }, _o);

        private void Detach()
        {
            if (_attached && _cam != null && _cb != null) _cam.RemoveCommandBuffer(Evt, _cb);
            _attached = false;
            OfferedFrame = -1;
        }

        private void OnDisable() => Detach();

        private void OnDestroy()
        {
            Detach();
            _cb?.Release();
            _cb = null;
            Free();
        }
    }
}
