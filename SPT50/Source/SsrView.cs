// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.CameraControl;
using RenderStackStructure.AmbientLightStructure;
using RenderStackStructure.Core;
using RenderStackStructure.SsrStructure;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // One camera of the game that gets reflections (the main one and the scope's), with its command buffer.
    internal sealed class SsrView
    {
        private const string MainCameraType = "MainCamera", ScopeCameraType = "OpticCamera";
        // The game's slots (RenderStack injection points). Reflections: after the sky and the clouds, before the fog.
        // Rays for TraceSix: the finished GBuffer, before the lighting.
        private const string PointReflections = "HBAO", PointRays = "StaticDecals";
        private const int MostErrors = 20;

        private static readonly int IdReflectionIntensity = Shader.PropertyToID("_ReflectionIntensity");
        private static readonly Dictionary<IntPtr, SsrView> Views = new Dictionary<IntPtr, SsrView>();

        public Camera Camera { get; private set; }
        public bool IsScope { get; private set; }
        // The ambient pass's _ReflectionIntensity this frame: how strongly it added its sky cube's reflection to the picture.
        // -1 = no ambient pass (the hideout): the shader then fades the pixel toward the reflection.
        public float GameReflectionIntensity { get; private set; }

        private readonly CameraRenderer _cameraRenderer;
        private readonly CommandBuffer _buffer = new CommandBuffer();
        private readonly SsrRtRays _rays = new SsrRtRays();
        private FeatureContext _context;
        private InjectionPoint _pointReflections, _pointRays;
        private IntPtr _gameRenderer;
        private AmbientLightRenderer _ambient;
        private OpticCameraUpdaterRs _scopeUpdater;
        private bool _idle, _attached, _raysAttached, _drawn, _saidRunning;
        private int _errors;

        private SsrView(CameraRenderer cameraRenderer)
        {
            _cameraRenderer = cameraRenderer;
        }

        // Every frame, right before the camera of this renderer draws
        public static void PreRender(CameraRenderer cameraRenderer)
        {
            if (!Views.TryGetValue(cameraRenderer.Pointer, out SsrView view))
                Views[cameraRenderer.Pointer] = view = new SsrView(cameraRenderer);
            if (view._idle) return;
            try
            {
                if (view._context == null) view.Setup();
                if (!view._idle) view.Update();
            }
            catch (Exception exception)
            {
                view.Fail(exception);
            }
        }

        public static void Release(CameraRenderer cameraRenderer)
        {
            if (!Views.Remove(cameraRenderer.Pointer, out SsrView view)) return;
            try
            {
                view.Detach();
                view._buffer.Release();
                view._rays.Release();
                SsrRenderer.Forget(view);
            }
            catch (Exception exception)
            {
                // Never keep the game from cleaning up its own renderer
                Plugin.MyLog.LogWarning("[ReflectSix] Clean-up: " + exception.Message);
            }
        }

        // The game's own reflections stay off where ours are drawn. They are recorded before ours, so this is last frame's
        // answer.
        public static bool Replaces(ScreenSpaceReflectionsRenderer gameRenderer)
        {
            if (!SsrConfig.SuppressGameSsr.Value) return false;
            foreach (SsrView view in Views.Values)
                if (view._drawn && view._gameRenderer == gameRenderer.Pointer) return true;
            return false;
        }

        private void Setup()
        {
            _context = _cameraRenderer._context;
            Camera = _context.Camera;
            string cameraType = _context.CameraType.name;
            IsScope = cameraType == ScopeCameraType;
            if (IsScope || cameraType == MainCameraType) FindGameRenderers();
            if (_gameRenderer == IntPtr.Zero)   // a camera the game gives no reflections either, such as the main menu's
            {
                _idle = true;
                return;
            }
            foreach (var entry in _context._renderOrderManager._map)
            {
                InjectionPoint point = entry.Key;
                if (point.name == PointReflections) _pointReflections = point;
                else if (point.name == PointRays) _pointRays = point;
            }
            if (_pointReflections == null || _pointRays == null)
                throw new InvalidOperationException("the game's render slots were not found");
            if (IsScope) _scopeUpdater = Camera.GetComponent<OpticCameraUpdaterRs>();
        }

        private void FindGameRenderers()
        {
            var renderers = _cameraRenderer._renderers;
            for (int index = 0; index < renderers.Count; index++)
            {
                ScreenSpaceReflectionsRenderer reflections = renderers[index].TryCast<ScreenSpaceReflectionsRenderer>();
                if (reflections != null) _gameRenderer = reflections.Pointer;
                _ambient ??= renderers[index].TryCast<AmbientLightRenderer>();
            }
        }

        private void Update()
        {
            SsrMapEvents.Tick();
            if (!Wanted())
            {
                Detach();
                return;
            }
            Camera.depthTextureMode |= DepthTextureMode.Depth;   // the tracer walks the depth buffer
            GameReflectionIntensity = ReadGameReflections();

            bool raysReady = !IsScope && _rays.Record(Camera);
            if (raysReady != _raysAttached)
            {
                if (raysReady) Attach(_pointRays, _rays.Buffer, "ReflectSix RT Rays");
                else _context.RemoveCommandBuffer(_pointRays, _rays.Buffer);
                _raysAttached = raysReady;
            }

            long started = Stopwatch.GetTimestamp();
            SsrTargets.Sweep();
            _buffer.Clear();
            Graphics.Buffer = _buffer;
            SsrRenderer.Render(this);
            if (SsrBench.Running) SsrBench.OwnTicks += Stopwatch.GetTimestamp() - started;

            if (!_attached)
            {
                Attach(_pointReflections, _buffer, "ReflectSix");
                _attached = true;
            }
            _drawn = true;
            if (!_saidRunning)
            {
                _saidRunning = true;
                Plugin.MyLog.LogInfo("[ReflectSix] Reflections run on the " + (IsScope ? "scope's" : "main") + " picture ('" + Camera.name + "', "
                    + Camera.pixelWidth + "x" + Camera.pixelHeight + ", sky reflection of the game " + GameReflectionIntensity.ToString("0.###") + ").");
            }
        }

        private bool Wanted()
        {
            if (!SsrConfig.Enabled.Value || SsrBench.Off) return false;
            if (IsScope && (!SsrConfig.ScopeRefl.Value || IsThermal())) return false;
            if (Camera.actualRenderingPath != RenderingPath.DeferredShading || !Camera.allowHDR) return false;
            return SsrRenderer.LoadShader();
        }

        // A thermal sight's picture is heat, drawn over whatever is under it.
        private bool IsThermal()
        {
            OpticCameraManagerRs manager = _scopeUpdater == null ? null : _scopeUpdater._opticCameraManagerRs;
            return manager != null && manager._visionMode == OpticCameraManagerRs.EOpticVisionMode.ThermalVision;
        }

        private float ReadGameReflections()
        {
            Material material = _ambient == null ? null : _ambient._screenAmbientMaterial;
            return material == null ? -1f : material.GetFloat(IdReflectionIntensity);
        }

        // The game puts "[rs] " before the name each time a buffer is added.
        private void Attach(InjectionPoint point, CommandBuffer buffer, string bufferName)
        {
            buffer.name = bufferName;
            _context.AddCommandBuffer(point, buffer);
        }

        private void Detach()
        {
            _drawn = false;
            if (_attached) _context.RemoveCommandBuffer(_pointReflections, _buffer);
            if (_raysAttached) _context.RemoveCommandBuffer(_pointRays, _rays.Buffer);
            _attached = _raysAttached = false;
        }

        private void Fail(Exception exception)
        {
            _errors++;
            Plugin.MyLog.LogError("[ReflectSix] No reflections in this picture: " + exception);
            if (_errors >= MostErrors)
            {
                _idle = true;
                Plugin.MyLog.LogError("[ReflectSix] Too many errors: off until the next map.");
            }
            try
            {
                _buffer.Clear();   // nothing half recorded
                Detach();
            }
            catch (Exception detachException)
            {
                Plugin.MyLog.LogWarning("[ReflectSix] Clean-up: " + detachException.Message);
            }
        }
    }
}
