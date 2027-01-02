// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // SPT 5.0: nothing is drawn here. The passes are recorded into a command buffer of the camera (SsrView), right before it
    // renders, and run in the game's slot for it.
    internal static partial class SsrRenderer
    {
        // By the camera's view (SsrView) and eye
        private static readonly Dictionary<(SsrView view, int eye), EyeHistory> _history = new Dictionary<(SsrView view, int eye), EyeHistory>();
        private static SsrView _drawing;

        // A camera's buffers, with the camera
        public static void Forget(SsrView view)
        {
            for (int eye = 0; eye <= (int)Camera.MonoOrStereoscopicEye.Mono; eye++)
                if (_history.Remove((view, eye), out EyeHistory hb)) DropAll(hb);
            _drawing = null;
            if (_history.Count > 0) return;
            DropVoxCopies();
            SsrTargets.Clear();
        }

        // The state of one camera's one eye
        private static EyeHistory View(Camera cam, Camera.MonoOrStereoscopicEye eye)
        {
            if (!_history.TryGetValue((_drawing, (int)eye), out EyeHistory hb)) _history[(_drawing, (int)eye)] = hb = new EyeHistory();
            return hb;
        }

        // Records this frame's passes into the view's buffer.
        public static void Render(SsrView view)
        {
            _drawing = view;
            Camera cam = view.Camera;
            SsrGameAmbient.ReflectionIntensity = view.GameReflectionIntensity;

            // Right before the camera draws its matrices ARE the raster's, with the sub-pixel shift TAA and the upscalers add,
            // so rays and depth share one lattice. VR eye projections are off-axis, so they come from the stereo getters.
            Camera.MonoOrStereoscopicEye eye = cam.stereoActiveEye;
            PassTarget picture = PassTarget.Picture(cam.pixelWidth, cam.pixelHeight);
            if (eye == Camera.MonoOrStereoscopicEye.Mono)
            {
                Passes(cam, view.IsScope, eye, cam.worldToCameraMatrix, cam.projectionMatrix, cam.nonJitteredProjectionMatrix, picture);
            }
            else
            {
                Camera.StereoscopicEye stereoEye = eye == Camera.MonoOrStereoscopicEye.Right ? Camera.StereoscopicEye.Right : Camera.StereoscopicEye.Left;
                Matrix4x4 proj = cam.GetStereoProjectionMatrix(stereoEye);
                Passes(cam, view.IsScope, eye, cam.GetStereoViewMatrix(stereoEye), proj, proj, picture);
            }
            // the game's next passes find the camera's own target bound
            Graphics.SetRenderTarget(picture);
        }

        // (the buffer is this frame's when the passes run: nothing to measure yet)
        private static bool MotionVectorsFit(PassTarget source) => true;

        // One volume of TraceSix's voxels into its copy, a slice a draw
        private static void DrawVoxCopy(Texture src, PassTarget rt, int res)
        {
            CommandBuffer buffer = Graphics.Buffer;
            buffer.SetGlobalTexture(IdVxSrc, new RenderTargetIdentifier(src));
            for (int z = 0; z < res; z++)
            {
                buffer.SetGlobalFloat(IdVxSlice, z);
                buffer.SetRenderTarget(rt.Id, 0, CubemapFace.Unknown, z);
                buffer.DrawProcedural(Matrix4x4.identity, _mat, Pass.VxCopy, MeshTopology.Triangles, 3);
            }
        }

        private static Texture2D NoiseTexture(byte[] data)
        {
            Il2CppStructArray<Color32> colors = new Il2CppStructArray<Color32>(128 * 128);
            for (int i = 0; i < 128 * 128; i++)
                colors[i] = new Color32(data[i * 3], data[i * 3 + 1], data[i * 3 + 2], 255);
            Texture2D t = new Texture2D(128, 128, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave,
            };
            t.SetPixels32(colors);
            t.Apply(false, true);
            return t;
        }

        private static System.Numerics.Vector3 FarRay(Matrix4x4 m, float u, float v)
        {
            float x = u * 2f - 1f, y = v * 2f - 1f;
            float w = m.m30 * x + m.m31 * y + m.m32 + m.m33;
            return new System.Numerics.Vector3((m.m00 * x + m.m01 * y + m.m02 + m.m03) / w, (m.m10 * x + m.m11 * y + m.m12 + m.m13) / w,
                (m.m20 * x + m.m21 * y + m.m22 + m.m23) / w);
        }

        // viewRayToFar(uv) is a plane in uv whenever the projection's w does not depend on x and y - every
        // projection the game renders with. Handed to the shader as three vectors (two mads a tap instead of
        // a matrix and a divide); the flag stays 0, and the shader uses the matrix, if a projection ever is not.
        private static void SetFarRay(Matrix4x4 invProj)
        {
            System.Numerics.Vector3 r0 = FarRay(invProj, 0f, 0f);
            System.Numerics.Vector3 rx = FarRay(invProj, 1f, 0f) - r0, ry = FarRay(invProj, 0f, 1f) - r0;
            float err = Mathf.Max((FarRay(invProj, 1f, 1f) - (r0 + rx + ry)).Length(),
                                  (FarRay(invProj, 0.3f, 0.7f) - (r0 + rx * 0.3f + ry * 0.7f)).Length());
            bool plane = err <= 1e-4f * Mathf.Max(r0.Length(), 1f);
            _mat.SetVector("_SsrRay0", new Vector4(r0.X, r0.Y, r0.Z, plane ? 1f : 0f));
            _mat.SetVector("_SsrRayX", new Vector4(rx.X, rx.Y, rx.Z, 0f));
            _mat.SetVector("_SsrRayY", new Vector4(ry.X, ry.Y, ry.Z, 0f));
        }

        // For the debug log
        private static string PictureDetails(Camera cam, Camera.MonoOrStereoscopicEye eye, Matrix4x4 view, Matrix4x4 proj) => "";

        public static bool LoadShader()
        {
            if (_mat != null) return _mat.Unity != null;
            if (_triedLoad) return false;
            _triedLoad = true;
            string bundlePath = Path.Combine(Path.GetDirectoryName(typeof(SsrRenderer).Assembly.Location), "Assets", "reflectsix");
            AssetBundle bundle = File.Exists(bundlePath) ? AssetBundle.LoadFromFile(bundlePath) : null;
            if (bundle == null)
            {
                Plugin.MyLog.LogError("[ReflectSix] Shader bundle missing or damaged: " + bundlePath + ". The game's own reflections stay on.");
                return false;
            }
            PassMaterial found = null;
            Shader water = null, waves = null, waveMake = null;
            foreach (Object asset in bundle.LoadAllAssets(Il2CppType.Of<Material>()))
            {
                Material material = asset.TryCast<Material>();
                if (material == null) continue;
                Shader shader = material.shader;
                if (!shader.isSupported) continue;
                // Unity does not see references held by a plugin: without this a map change unloads them.
                shader.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                if (material.name == "reflectSixWaterMat") water = shader;
                else if (material.name == "reflectSixWavesMat") waves = shader;
                else if (material.name == "reflectSixWaveMakeMat") waveMake = shader;
                else if (material.name == "reflectSixMat") found = new PassMaterial(new Material(shader) { hideFlags = HideFlags.DontSave });
            }
            Take(found);
            SsrWater.SetShaders(water, waves, waveMake);
            return _mat != null;
        }
    }
}
