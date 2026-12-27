// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // SPT 4.1: called by the game's opaque image effect hook (SsrOpaquePatch), once per eye, and draws there and then.
    internal static partial class SsrRenderer
    {
        private static CommandBuffer _vxCb;

        private partial class EyeHistory
        {
            public Camera cam;
        }

        private static readonly Dictionary<long, EyeHistory> _history = new Dictionary<long, EyeHistory>();
        private static readonly List<long> _dead = new List<long>();

        // Every view's buffers (a raid's cameras are gone once the next scene loads).
        public static void ClearViews()
        {
            foreach (EyeHistory hb in _history.Values) DropAll(hb);
            _history.Clear();
            DropVoxCopies();
            _scope.Clear();
            _thermal.Clear();
        }

        // A scope's picture is a second camera (the game's optic camera), and it gets reflections of its own
        // ("Reflections In Scopes"): its own history and buffers (View), restarted with every aim (the camera
        // is switched off in between), and its own roof grid around what it is aimed at (SsrSkyGrid.Scope).
        // With the setting off it is left entirely to the game - no ReflectSix reflections there, and the game's
        // own SSR not suppressed there either (SuppressGameSsrPatch).
        private static readonly Dictionary<int, bool> _scope = new Dictionary<int, bool>();
        private static readonly Dictionary<int, ThermalVision> _thermal = new Dictionary<int, ThermalVision>();

        // Does this scope's picture get reflections? Not with the setting off, and never a thermal sight: its
        // picture is heat, drawn by an effect of its own over whatever is under it.
        public static bool ScopeActive(Camera cam)
        {
            if (cam == null || !SsrConfig.Enabled.Value || !SsrConfig.ScopeRefl.Value) return false;
            int id = cam.GetInstanceID();
            if (!_thermal.TryGetValue(id, out ThermalVision tv))
            {
                tv = cam.GetComponent<ThermalVision>();
                _thermal[id] = tv;
            }
            return tv == null || !tv.enabled || !tv.On;
        }

        public static bool IsScope(Camera cam)
        {
            if (cam == null) return false;
            int id = cam.GetInstanceID();
            if (!_scope.TryGetValue(id, out bool scope))
            {
                scope = cam.GetComponent<EFT.CameraControl.OpticComponentUpdater>() != null;
                _scope[id] = scope;
            }
            return scope;
        }

        // The state of one camera's one eye. Views whose camera is gone are let go when a new one arrives.
        private static EyeHistory View(Camera cam, Camera.MonoOrStereoscopicEye eye)
        {
            long key = ((long)cam.GetInstanceID() << 2) | (long)(int)eye;
            if (_history.TryGetValue(key, out EyeHistory hb)) return hb;
            _dead.Clear();
            foreach (KeyValuePair<long, EyeHistory> kv in _history)
                if (kv.Value.cam == null) { DropAll(kv.Value); _dead.Add(kv.Key); }
            foreach (long k in _dead) _history.Remove(k);
            hb = new EyeHistory { cam = cam };
            _history[key] = hb;
            return hb;
        }

        public static void Render(TOD_Scattering scattering, RenderTexture source)
        {
            if (_mat == null) LoadShader();
            if (_mat == null) return;                       // bundle missing -> scene stays vanilla

            Camera cam = scattering.GetComponent<Camera>();
            if (cam == null) return;
            bool scope = IsScope(cam);
            if (scope && !ScopeActive(cam)) return;

            cam.depthTextureMode |= DepthTextureMode.Depth; // the tracer walks the depth buffer

            // Per-eye view/projection (mono in flatscreen, each eye in VR). VR eye projections are
            // off-axis asymmetric, so they MUST come from the stereo getters. The LIVE projection matrix
            // is the raster's (verified: nothing in EFT rewrites camera state between raster and image
            // effects), and it carries whatever sub-pixel jitter the raster used — TAA on flatscreen,
            // VRJitterComponent under VR upscalers — so rays and depth share one lattice automatically.
            Camera.MonoOrStereoscopicEye eye = (Camera.current != null) ? Camera.current.stereoActiveEye : cam.stereoActiveEye;
            // LIVE matrices for BOTH modes (2026-07-17). This hook fires mid-eye-render, where the live
            // camera matrices ARE the raster truth for the eye being drawn — exactly what flatscreen
            // (which works) reads. The old VR path guessed the eye via Camera.current.stereoActiveEye and
            // pulled the stereo getters; any staleness/eye-mix there costs centimetre depth error that
            // only GRAZING rays notice (steep rays cross silhouettes decisively) — the VR-only grazing
            // failure fingerprint. The eye enum stays for history keying; the debug log prints the
            // live-vs-getter delta so a mismatch shows up as a number, not a vibe.
            Matrix4x4 view = cam.worldToCameraMatrix;
            Matrix4x4 proj = cam.projectionMatrix;
            Matrix4x4 projNoJit = cam.nonJitteredProjectionMatrix;   // reprojection pair: AVERAGE jitter, don't chase it

            // "Off-Screen Rays Ray-Traced": makes the rays, from the next frame on
            if (!scope && !cam.stereoEnabled && cam.GetComponent<SsrRtRays>() == null) cam.gameObject.AddComponent<SsrRtRays>();

            Passes(cam, scope, eye, view, proj, projNoJit, source);
        }

        // The buffer has to share the picture's pixel lattice (EFT renders through sub-viewports under resolution scaling).
        private static bool MotionVectorsFit(RenderTexture source)
        {
            Texture mvTex = Shader.GetGlobalTexture("_CameraMotionVectorsTexture");
            return mvTex != null && mvTex.width == source.width && mvTex.height == source.height;
        }

        // One volume of TraceSix's voxels into its copy, a slice a draw
        private static void DrawVoxCopy(Texture src, RenderTexture rt, int res)
        {
            if (_vxCb == null) _vxCb = new CommandBuffer { name = "ReflectSix Voxel Coverage" };
            _vxCb.Clear();
            _vxCb.SetGlobalTexture(IdVxSrc, src);
            for (int z = 0; z < res; z++)
            {
                _vxCb.SetGlobalFloat(IdVxSlice, z);
                _vxCb.SetRenderTarget(new RenderTargetIdentifier(rt, 0, CubemapFace.Unknown, z));
                _vxCb.DrawProcedural(Matrix4x4.identity, _mat, PassVxCopy, MeshTopology.Triangles, 3);
            }
            RenderTexture was = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(_vxCb);
            RenderTexture.active = was;
        }

        private static Texture2D NoiseTexture(byte[] data)
        {
            Texture2D t = new Texture2D(128, 128, TextureFormat.RGB24, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave,
            };
            t.LoadRawTextureData(data);
            t.Apply(false, true);
            return t;
        }

        private static Vector3 FarRay(Matrix4x4 invProj, float u, float v)
        {
            Vector4 q = invProj * new Vector4(u * 2f - 1f, v * 2f - 1f, 1f, 1f);
            return new Vector3(q.x / q.w, q.y / q.w, q.z / q.w);
        }

        // viewRayToFar(uv) is a plane in uv whenever the projection's w does not depend on x and y - every
        // projection the game renders with. Handed to the shader as three vectors (two mads a tap instead of
        // a matrix and a divide); the flag stays 0, and the shader uses the matrix, if a projection ever is not.
        private static void SetFarRay(Matrix4x4 invProj)
        {
            Vector3 r0 = FarRay(invProj, 0f, 0f);
            Vector3 rx = FarRay(invProj, 1f, 0f) - r0, ry = FarRay(invProj, 0f, 1f) - r0;
            float err = Mathf.Max((FarRay(invProj, 1f, 1f) - (r0 + rx + ry)).magnitude,
                                  (FarRay(invProj, 0.3f, 0.7f) - (r0 + rx * 0.3f + ry * 0.7f)).magnitude);
            bool plane = err <= 1e-4f * Mathf.Max(r0.magnitude, 1f);
            _mat.SetVector("_SsrRay0", new Vector4(r0.x, r0.y, r0.z, plane ? 1f : 0f));
            _mat.SetVector("_SsrRayX", rx);
            _mat.SetVector("_SsrRayY", ry);
        }

        // Max absolute element difference between two matrices (the live-vs-getter probe).
        private static float MatDelta(Matrix4x4 a, Matrix4x4 b)
        {
            float d = 0f;
            for (int i = 0; i < 16; i++) d = Mathf.Max(d, Mathf.Abs(a[i] - b[i]));
            return d;
        }

        // For the debug log
        private static string PictureDetails(Camera cam, Camera.MonoOrStereoscopicEye eye, Matrix4x4 view, Matrix4x4 proj)
        {
            // Buffer-registration probe (the flatscreen round-11 lesson, re-run for VR): the trace
            // assumes source, the camera viewport, and the depth texture share one pixel lattice.
            // A mismatch here = errors that GROW with ray length (contact reflections fine, distant
            // objects never found) — check these agree before chasing anything in the shader.
            RenderTexture dt = Shader.GetGlobalTexture("_CameraDepthTexture") as RenderTexture;
            Camera pc = Camera.current != null ? Camera.current : cam;
            // Live-vs-stereo-getter deltas: nonzero here = the old getter path was tracing with
            // matrices that are NOT what rastered this eye (the VR grazing-failure suspect).
            string mdelta = "";
            if (eye != Camera.MonoOrStereoscopicEye.Mono)
            {
                Camera.StereoscopicEye sE = (eye == Camera.MonoOrStereoscopicEye.Right)
                    ? Camera.StereoscopicEye.Right : Camera.StereoscopicEye.Left;
                mdelta = $" dProj={MatDelta(proj, cam.GetStereoProjectionMatrix(sE)):E2}" +
                         $" dView={MatDelta(view, cam.GetStereoViewMatrix(sE)):E2}";
            }
            return $"px={pc.pixelWidth}x{pc.pixelHeight} rect=({pc.rect.x:F3},{pc.rect.y:F3},{pc.rect.width:F3},{pc.rect.height:F3}) " +
                $"depth={(dt != null ? dt.width + "x" + dt.height : "null")}{mdelta} ";
        }

        public static void LoadShader()
        {
            if (_mat != null || _triedLoad) return;
            _triedLoad = true;
            try
            {
                // (renamed from SSRSix 2026-10-16: the bundle "ssr" with "ssrMat" became "reflectsix" with "reflectSixMat")
                string bundlePath = Path.Combine(BepInEx.Paths.PluginPath, "ReflectSix", "Assets", "reflectsix");
                AssetBundle bundle = File.Exists(bundlePath) ? AssetBundle.LoadFromFile(bundlePath) : null;
                if (bundle == null)
                {
                    Plugin.MyLog.LogError("[ReflectSix] Failed to load AssetBundle at " + bundlePath + " - build the 'reflectsix' bundle in Unity and copy it there.");
                    return;
                }
                _mat = bundle.LoadAsset<Material>("reflectSixMat");
                if (_mat == null)
                    Plugin.MyLog.LogError("[ReflectSix] 'reflectSixMat' material not found in the bundle (an old SSRSix bundle?).");
                else
                    Plugin.LogDetail("[ReflectSix] Material loaded.");
            }
            catch (System.Exception e)
            {
                Plugin.MyLog.LogError("[ReflectSix] Shader load failed: " + e);
            }
        }
    }
}
