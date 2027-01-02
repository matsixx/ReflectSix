// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // Draws the reflections into the picture (in place) once the opaque scene and the sky are drawn, so the fog that comes after
    // sees a scene that already reflects. Flatscreen, both VR eyes and the scope's picture, each with a history of its own.
    //
    // Here: a picture from start to end (Passes) and the values the shader gets. The denoiser, TraceSix's voxels and what the
    // steps share have files of their own. SsrRenderer.Game.cs of each SPT version has Render, which finds the camera, its
    // matrices and the picture, and what else the game or the engine does differently: SPT 4.1 draws at once, SPT 5.0 records
    // into a command buffer (its PassMaterial, PassTarget and Graphics).
    internal static partial class SsrRenderer
    {
        // What a voxel-marched ray goes by (ReflectSix.shader vxLeft, vxThrough): the summed coverage at which it starts to be shut
        // (x) and is (y); how far before the point the picture last saw it the march starts (z, voxels an axis: 0 lets light
        // through along beams), and the most voxels spent on that (w).
        private static readonly Vector4 VoxEdge = new Vector4(0.25f, 0.45f, 0.5f, 10f);

        private static readonly int IdGiReflFrame = Shader.PropertyToID("_GiRtReflFrame"), IdSkyReflMap = Shader.PropertyToID("_SsrSkyReflMap"),
            IdGameSkyCube = Shader.PropertyToID("_MyGlobalReflectionProbe"), IdFogStamp = Shader.PropertyToID("_FogSixVolStamp"),
            IdFogVolume = Shader.PropertyToID("_FogSixScatterVol");

        private static PassMaterial _mat;
        internal static PassMaterial Mat => _mat;
        private static bool _triedLoad;
        private static float _nextLog;
        private static float _rain;             // the rain on the walls: runs on for a while after a shower
        private static int _rainFrame = -1;

        // The bundle's material, unless it is another version's
        private static void Take(PassMaterial material)
        {
            if (material != null && Pass.Find(material)) _mat = material;
            if (_mat != null) Plugin.LogDetail("[ReflectSix] Material loaded.");
            else Plugin.MyLog.LogError("[ReflectSix] The shader bundle does not belong to this ReflectSix.dll: copy the mod's whole folder again. The game's own reflections stay on.");
        }

        //--- what the settings ask for ---------------------------------------------------------------------------

        private static bool Stochastic => SsrConfig.Stochastic.Value && !SsrBench.Mirror;
        private static float Smoothing => Mathf.Clamp(SsrConfig.TemporalSmoothing.Value, 0f, 0.95f);
        private static bool Accumulates => Smoothing > 0.001f;

        // These two views are drawn by the composite, over the normal passes
        private static bool DebugOfDenoiser(ESsrDebugView view) => view == ESsrDebugView.HistoryLength || view == ESsrDebugView.MotionCheck;

        // "Reflections Ray-Traced Only" goes straight from TraceSix's answers to the denoiser (RTSHADE): no scene mips, trace, upsample
        // or voxel answers. Not for the debug views of the trace, and only with the whole denoiser.
        private static bool DirectAsked()
        {
            ESsrDebugView view = SsrConfig.DebugView.Value;
            return SsrConfig.RtOnly.Value && SsrConfig.NewDenoiser.Value && Stochastic && SsrConfig.DenoiseBlur.Value && Accumulates
                   && (view == ESsrDebugView.Off || DebugOfDenoiser(view));
        }

        // The ray a pixel draws this frame. SSRRTRAYS draws the same one early in the frame.
        // x = stochastic, y = the new denoiser's sampler, z = the noise sequence's step: with the half-res trace one step a round of the
        // 2 x 2, or each pixel of it would only ever see every fourth sample.
        internal static Vector4 SampleFor(bool halfRes)
        {
            bool dn = SsrConfig.NewDenoiser.Value;
            return new Vector4(Stochastic ? 1f : 0f, dn ? 1f : 0f, ((dn && halfRes) ? (Time.frameCount >> 2) : Time.frameCount) & 1023, 0f);
        }

        // xy = the pixel of each 2 x 2 the half-res trace traces this frame: every pixel gets its own ray in turn.
        // zw = a rough surface's rays by turns (z = 1), and whose turn it is.
        internal static Vector4 QuadOfsFor(bool halfRes)
        {
            if (!SsrConfig.NewDenoiser.Value) return Vector4.zero;
            int frame = Time.frameCount, phase = frame & 3;
            float turns = DirectAsked() ? 1f : 0f;
            if (!halfRes) return new Vector4(0f, 0f, turns, frame & 1);
            return new Vector4(phase == 1 || phase == 2 ? 1f : 0f, phase == 1 || phase == 3 ? 1f : 0f, turns, (frame + (frame >> 2)) & 1);
        }

        //--- the picture -----------------------------------------------------------------------------------------

        // Everything drawn for one picture: source is the picture, read and written in place. projNoJit: the projection without
        // the sub-pixel shift, for the reprojection.
        private static void Passes(Camera cam, bool scope, Camera.MonoOrStereoscopicEye eye, Matrix4x4 view, Matrix4x4 proj, Matrix4x4 projNoJit, PassTarget source)
        {
            Frame f = _frame;
            f.cam = cam; f.scope = scope; f.eye = eye; f.source = source;
            f.view = view; f.proj = proj; f.projNoJit = projNoJit; f.invProj = InverseD(proj);
            f.w = source.width; f.h = source.height;
            // (rounded up: resolution scaling gives odd sizes, and a half pixel h stands for the full ones 2h and 2h + 1)
            f.halfW = (f.w + 1) / 2; f.halfH = (f.h + 1) / 2;
            f.halfRes = SsrConfig.HalfRes.Value;
            f.traceW = f.halfRes ? f.halfW : f.w; f.traceH = f.halfRes ? f.halfH : f.h;
            f.stochastic = Stochastic;
            f.dn = SsrConfig.NewDenoiser.Value;
            f.debug = SsrConfig.DebugView.Value;
            f.quadOfs = QuadOfsFor(f.halfRes);
            try
            {
                SetTrace(f);
                SetSky(f);
                SetOffScreen(f);
                Draw(f);
                // (the cost log stops a frame early: a temporary target would stay bound)
                if (SsrBench.UpTo != 0) Graphics.SetRenderTarget(source);
            }
            finally { f.Release(); }
        }

        private static void Draw(Frame f)
        {
            int upTo = SsrBench.UpTo;
            CopyScene(f);
            if (upTo == 1) return;

            bool skip = SkipBuffers(f, out PassTarget minZ8, out PassTarget minZ64);
            bool traceView = f.debug != ESsrDebugView.Off && !DebugOfDenoiser(f.debug);
            _mat.SetFloat("_SsrDebug", traceView ? (int)f.debug : 0f);
            if (traceView)
            {
                _mat.SetFloat("_SsrTraceScale", 1f);
                Graphics.Blit(f.scene, f.source, _mat, Pass.Debug);
                return;
            }

            if (!f.scope) SsrBench.See(f.w, f.h, f.dn, f.voxels, f.march);
            if (f.dn && !f.rtDirect)
            {
                // every pixel's roughness, measured once
                PassTarget alpha = f.Temp(f.w, f.h, RenderTextureFormat.RFloat, FilterMode.Point);
                Graphics.Blit(f.scene, alpha, _mat, Pass.DnAlpha);
                _mat.SetTexture("_SsrAlphaTex", alpha);
                _mat.SetFloat("_SsrFastOn", 1f);
            }
            if (SsrBench.ShareAsk && !f.scope) CountReflecting(f.scene);
            if (upTo == 2) return;

            _mat.SetVector("_SsrQuadOfs", f.quadOfs);
            if (!f.rtDirect && !Trace(f)) return;
            if (skip) { f.Drop(minZ8); f.Drop(minZ64); }
            if (upTo == 3) return;
            if (!f.rtDirect) AnswerOffScreen(f);
            if (upTo == 4) return;

            EyeHistory view = View(f.cam, f.eye);
            // A view that was not drawn for some frames (a scope is off between aims) starts over.
            if (Time.frameCount - view.lastFrame > 3) view.valid = false;
            view.lastFrame = Time.frameCount;
            f.temporal = Accumulates;
            f.blur = f.dn && f.temporal && f.stochastic && SsrConfig.DenoiseBlur.Value;
            ESsrHalfDenoise half = !f.blur ? ESsrHalfDenoise.Off : SsrBench.HalfDn >= 0 ? (ESsrHalfDenoise)SsrBench.HalfDn : SsrConfig.HalfDenoise.Value;
            f.halfAll = half == ESsrHalfDenoise.Everything;
            f.halfBlur = half == ESsrHalfDenoise.BlursOnly;
            if (half != ESsrHalfDenoise.Off) _mat.SetVector("_SsrDnHalf", new Vector4(f.w, f.h, f.halfW, f.halfH));
            _mat.SetFloat("_SsrDnHistHalf", f.halfAll ? 1f : 0f);
            _mat.SetFloat("_SsrDnUp", 0f);
            _mat.SetFloat("_SsrBlurOn", f.blur ? 1f : 0f);
            if (f.temporal) EnsureHistory(view, f.halfAll ? f.halfW : f.w, f.halfAll ? f.halfH : f.h, f.dn);
            bool history = f.temporal && view.valid;

            if (!Resolve(f, history ? view : null) || upTo == 5 || upTo == 6) { view.valid = false; return; }

            // how many frames the roughest and the mirror-like lobes are averaged over
            float rough = Mathf.Clamp(Mathf.LerpUnclamped(1f, 32f, Smoothing / 0.8f), 1f, 48f), mirror = Mathf.Clamp(rough / 8f, 1f, 4f);
            if (!SsrConfig.Stochastic.Value) rough = mirror;
            // motion vectors, for what moves in front of the camera, where the camera draws them anyway
            bool motion = f.dn && (f.cam.depthTextureMode & DepthTextureMode.MotionVectors) != 0 && MotionVectorsFit(f.source);
            _mat.SetFloat("_SsrMvOn", motion ? 1f : 0f);
            _mat.SetVector("_SsrDnFrames", new Vector4(rough, mirror,
                f.debug == ESsrDebugView.HistoryLength ? 1f : f.debug == ESsrDebugView.MotionCheck ? 2f : 0f, 0f));

            float turn = (Time.frameCount & 1023) * 0.618034f;
            PassTarget frame = f.blur ? BlurFrame(f, turn) : f.resolved;
            if (upTo == 7) { view.valid = false; return; }

            PassTarget shown = f.resolved;
            Texture info = Texture2D.blackTexture;
            bool stabilized = false;
            if (f.temporal)
            {
                if (history) Accumulate(f, view, frame, turn);
                else
                {
                    Graphics.Blit(frame, view.write);
                    if (f.dn) Graphics.Blit(Texture2D.blackTexture, view.infoWrite);
                }
                if (f.dn)
                {
                    Graphics.Blit(f.scene, view.geo, _mat, f.halfAll ? Pass.DnGeoHalf : Pass.DnGeo);
                    (view.infoRead, view.infoWrite) = (view.infoWrite, view.infoRead);
                    info = view.infoRead;
                    view.prevInvProj = f.invProj;
                }
                view.prevView = f.view;
                view.prevProjNoJit = f.projNoJit;
                view.valid = true;
                (view.read, view.write) = (view.write, view.read);
                shown = view.read;
                stabilized = Stabilize(f, view, ref shown);
            }
            view.stabValid = stabilized;
            if (upTo == 8 || upTo == 9) return;

            Log(f, rough, mirror, motion, stabilized);
            _mat.SetTexture("_SsrDnInfo", info);
            if (f.dn && f.temporal && f.stochastic && !f.blur)
            {
                // "Rough Reflection Denoising" off: a small filter for the picture only
                PassTarget filtered = f.Temp(f.w, f.h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
                _mat.SetVector("_SsrDnFilter", new Vector4(FilterPx, FilterFreshPx, 0f, 0f));
                Graphics.Blit(shown, filtered, _mat, Pass.DnFilter);
                shown = filtered;
            }
            Composite(f, view, shown);
        }

        //--- the steps -------------------------------------------------------------------------------------------

        // The composite reads the scene while it writes over it, so the passes read a copy. The rays' colours come from its mips,
        // so what goes into those is scrubbed first: one broken or blinding pixel would be in every mip over it.
        private static void CopyScene(Frame f)
        {
            f.scene = f.Temp(new RenderTextureDescriptor(f.w, f.h, f.source.format, 0) { useMipMap = !f.rtDirect, autoGenerateMips = false }, FilterMode.Trilinear);
            if (f.rtDirect) Graphics.CopyTexture(f.source, 0, 0, f.scene, 0, 0);
            else
            {
                Graphics.Blit(f.source, f.scene, _mat, Pass.Sanitize);
                f.scene.GenerateMips();
            }
            _mat.SetFloat("_SsrSceneMaxMip", Mathf.Max(0, f.scene.mipmapCount - 1));
        }

        // The nearest depth of each 8 x 8 and 64 x 64 block, which the "Previous" march jumps over empty space with. The newer marches
        // lost more on it than they saved.
        private static bool SkipBuffers(Frame f, out PassTarget minZ8, out PassTarget minZ64)
        {
            minZ8 = minZ64 = null;
            bool on = !f.rtDirect && f.march == 0 && !SsrBench.NoSkip;
            _mat.SetFloat("_SsrMinZOn", on ? 1f : 0f);
            if (!on) return false;
            int w8 = (f.w + 7) / 8, h8 = (f.h + 7) / 8, w64 = (w8 + 7) / 8, h64 = (h8 + 7) / 8;
            minZ8 = f.Temp(w8, h8, RenderTextureFormat.RFloat, FilterMode.Point);
            minZ64 = f.Temp(w64, h64, RenderTextureFormat.RFloat, FilterMode.Point);
            minZ8.wrapMode = minZ64.wrapMode = TextureWrapMode.Clamp;
            _mat.SetVector("_SsrMinZ8Size", new Vector4(w8, h8, 1f / w8, 1f / h8));
            _mat.SetVector("_SsrMinZ64Size", new Vector4(w64, h64, 1f / w64, 1f / h64));
            Graphics.Blit(f.scene, minZ8, _mat, Pass.MinZ);
            Graphics.Blit(minZ8, minZ64, _mat, Pass.MinZDown);
            _mat.SetTexture("_SsrMinZ8", minZ8);
            _mat.SetTexture("_SsrMinZ64", minZ64);
            return true;
        }

        // Where each ray ends (ARGBFloat: half floats would move a far hit by most of a pixel). false = stopped by the cost log
        private static bool Trace(Frame f)
        {
            f.hits = f.Temp(f.w, f.h, RenderTextureFormat.ARGBFloat, FilterMode.Point);
            PassTarget traced = f.hits;
            if (f.halfRes) traced = f.halfHits = f.Temp(f.halfW, f.halfH, RenderTextureFormat.ARGBFloat, FilterMode.Point);
            _mat.SetFloat("_SsrTraceScale", f.halfRes ? 2f : 1f);
            Graphics.Blit(f.scene, traced, _mat, Pass.Trace);
            if (SsrBench.ProbeAsk && !f.scope) ProbeTrace(f);
            if (!f.halfRes) return true;
            if (SsrBench.UpTo == 3 && SsrBench.NoUpsample) return false;
            _mat.SetTexture("_SsrHalfTex", f.halfHits);
            Graphics.Blit(f.scene, f.hits, _mat, Pass.Upsample);
            return true;
        }

        // The rays that left the picture: TraceSix's ray-traced answers re-packed, or its voxels asked, one ray to a block of trace pixels
        // (a pass of its own: marched inside the trace, the few that march hold up every batch of pixels)
        private static void AnswerOffScreen(Frame f)
        {
            if (f.rtAnswers)
            {
                PassTarget open = f.Temp(f.traceW, f.traceH, RenderTextureFormat.ARGBHalf, FilterMode.Point);
                PassTarget colour = f.Temp(f.traceW, f.traceH, RenderTextureFormat.ARGBHalf, FilterMode.Point);
                Graphics.Blit(f.scene, open, _mat, Pass.WorldRtOpen);
                Graphics.Blit(f.scene, colour, _mat, Pass.WorldRtCol);
                _mat.SetTexture("_SsrWorldTex", open);
                _mat.SetTexture("_SsrWorldCol", colour);
                _mat.SetVector("_SsrWorldBlock", new Vector4(1f, 1f, 0f, 0f));
            }
            else if (f.voxels)
            {
                PassTarget open = f.Temp((f.traceW + f.block - 1) / f.block, (f.traceH + f.block - 1) / f.block, RenderTextureFormat.ARGBHalf, FilterMode.Point);
                if (!f.halfRes) _mat.SetTexture("_SsrHitTex", f.hits);
                Graphics.Blit(f.scene, open, _mat, Pass.World);
                _mat.SetTexture("_SsrWorldTex", open);
                _mat.SetVector("_SsrWorldBlock", new Vector4(f.block, 1f, 0f, 0f));
            }
        }

        // This frame's reflection. The new denoiser's comes without the surface's own shine: the composite puts that on, so no blur
        // smears it. history = null: none yet. false = stopped by the cost log
        private static bool Resolve(Frame f, EyeHistory history)
        {
            if (f.hits != null) _mat.SetTexture("_SsrHitTex", f.hits);
            if (!f.dn)
            {
                f.resolved = f.Temp(f.w, f.h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
                Graphics.Blit(f.scene, f.resolved, _mat, Pass.Shade);
                return true;
            }
            _mat.SetTexture("_SsrDnInfoPrev", history != null ? (Texture)history.infoRead : Texture2D.blackTexture);
            if (SsrConfig.Stochastic.Value)
            {
                // each pixel's surface packed for whoever reads a neighbour's, and each traced ray's hit shaded once
                f.guide = f.Temp(f.w, f.h, RenderTextureFormat.ARGBHalf, FilterMode.Point);
                Graphics.Blit(f.scene, f.guide, _mat, Pass.DnGuide);
                _mat.SetTexture("_SsrGuideTex", f.guide);
                if (!f.rtDirect)
                {
                    PassTarget rays = f.Temp(f.traceW, f.traceH, RenderTextureFormat.ARGBFloat, FilterMode.Point);
                    Graphics.Blit(f.scene, rays, _mat, Pass.DnRay);
                    _mat.SetTexture("_SsrRayTex", rays);
                }
            }
            if (SsrBench.UpTo == 5) return false;
            if (f.halfAll)
            {
                f.resolvedHalf = f.Temp(f.halfW, f.halfH, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
                Graphics.Blit(f.scene, f.resolvedHalf, _mat, f.rtDirect ? Pass.RtShadeHalf : Pass.DnShadeHalf);
            }
            else
            {
                f.resolved = f.Temp(f.w, f.h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
                Graphics.Blit(f.scene, f.resolved, _mat, f.rtDirect ? Pass.RtShade : Pass.DnShade);
            }
            return true;
        }

        // The reflection over the scene, into the picture. Stochastic rays have the lobe's blur already, so the pyramid is only for
        // "Reflection Softness" then; without them it is what makes rough surfaces blurry.
        private static void Composite(Frame f, EyeHistory view, PassTarget shown)
        {
            bool pyramid = SsrConfig.Glossy.Value && (!f.dn || !SsrConfig.Stochastic.Value || SsrConfig.ReflSoftness.Value > 0.01f);
            bool up = f.halfAll;            // the composite brings a half-res reflection up itself - but the pyramid wants a full-res one
            if (pyramid)
            {
                if (f.hits == null) _mat.SetTexture("_SsrHitTex", Texture2D.blackTexture);
                if (up)
                {
                    PassTarget full = f.Temp(f.w, f.h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
                    _mat.SetTexture("_SsrDnIn", shown);
                    _mat.SetVector("_SsrDnUpA", new Vector4(1f, 0f, 0f, 0f));
                    Graphics.Blit(f.scene, full, _mat, Pass.DnUp);
                    shown = full;
                    up = false;
                }
                BuildGlossPyramid(view, shown, f.w, f.h);
            }
            _mat.SetFloat("_SsrDnUp", up ? 1f : 0f);
            _mat.SetFloat("_SsrGlossOn", pyramid ? 1f : 0f);
            _mat.SetFloat("_SsrGlossScale", SsrConfig.GlossyScale.Value);
            _mat.SetFloat("_SsrGlossAniso", pyramid ? SsrConfig.GlossyAniso.Value : 0f);
            _mat.SetFloat("_SsrGlossMinLod", SsrConfig.ReflSoftness.Value);
            _mat.SetTexture("_SsrReflTex", shown);
            Graphics.Blit(f.scene, f.source, _mat, f.dn ? Pass.DnComposite : Pass.Composite);
        }

        //--- the values ------------------------------------------------------------------------------------------

        private static void SetTrace(Frame f)
        {
            _mat.SetMatrix("_SsrProjM", f.proj);
            _mat.SetMatrix("_SsrInvProjM", f.invProj);
            _mat.SetMatrix("_SsrViewM", f.view);
            _mat.SetMatrix("_SsrInvViewM", InverseD(f.view));
            SetFarRay(f.invProj);
            _mat.SetFloat("_SsrPixWorld", 2f / (Mathf.Abs(f.proj.m11) * f.h));
            _mat.SetFloat("_SsrFastOn", 0f);                // until this frame's roughness is drawn
            _mat.SetVector("_SsrQuadOfs", Vector4.zero);    // until the trace: the debug views trace every pixel

            ESsrMarch march = SsrConfig.March.Value;
            f.march = SsrBench.March >= 0 ? SsrBench.March : march == ESsrMarch.Previous ? 0 : march == ESsrMarch.FastExact ? 2 : 1;
            _mat.SetFloat("_SsrMarch", f.march);
            _mat.SetInt("_SsrSteps", SsrBench.Steps > 0 ? SsrBench.Steps : Mathf.Max(1, SsrConfig.Steps.Value));
            _mat.SetFloat("_SsrStridePx", Mathf.Max(1f, SsrConfig.MarchStride.Value));
            _mat.SetFloat("_SsrStrideGrow", Mathf.Clamp(SsrConfig.StrideGrowth.Value, 1f, 1.1f));
            _mat.SetFloat("_SsrMaxDist", SsrConfig.MaxDistance.Value);
            _mat.SetFloat("_SsrThickness", SsrConfig.Thickness.Value);
            _mat.SetFloat("_SsrSkimMin", SsrConfig.SkimRejection.Value);
            _mat.SetFloat("_SsrSelfZ", SsrConfig.SelfExclusion.Value);
            _mat.SetFloat("_SsrEdgeFade", SsrConfig.EdgeFade.Value);
            _mat.SetFloat("_SsrFirefly", SsrConfig.Firefly.Value);
            _mat.SetFloat("_SsrSpecAA", SsrConfig.SpecularAA.Value);
            _mat.SetFloat("_SsrIntensity", SsrConfig.Intensity.Value);
            // (not under one 8-bit step: dry leaves and bare ground have smoothness 0 and reflect nothing at any cutoff)
            _mat.SetFloat("_SsrSmoothCutoff", Mathf.Max(SsrConfig.SmoothnessCutoff.Value, 1f / 255f));
            // VR: the headset's lens mask is in the depth, just past the near plane
            bool vrEye = EngineCalls.IsStereo(f.cam) || f.eye != Camera.MonoOrStereoscopicEye.Mono;
            _mat.SetFloat("_SsrMaskDepth", vrEye ? f.cam.nearClipPlane * 2f : 0f);

            // The noise goes by the frame, not the eye: the eyes never disagree.
            Vector4 sample = SampleFor(f.halfRes);
            _mat.SetFloat("_SsrStochastic", sample.x);
            _mat.SetFloat("_SsrDn", sample.y);
            _mat.SetFloat("_SsrFrameIdx", sample.z);
            Texture2D blue = f.dn ? BlueNoise() : null;
            if (blue != null) _mat.SetTexture("_SsrBlueTex", blue);
            _mat.SetFloat("_SsrBlueOn", blue != null ? 1f : 0f);
            _mat.SetFloat("_SsrResolveSpacing", f.halfRes ? 2f : 1f);

            // As the game's own reflections: how strong, taken in place of its cube reflection (where its ambient pass is known),
            // and less on what GPU Instancer draws
            float gameReflection = SsrGameAmbient.ReflectionIntensity;
            _mat.SetFloat("_SsrGlossCurve", (int)SsrConfig.GlossCurve.Value);
            _mat.SetFloat("_SsrGameBlend", gameReflection >= 0f ? 1f : 0f);
            _mat.SetFloat("_SsrGameReflInt", Mathf.Max(gameReflection, 0f));
            _mat.SetFloat("_SsrGameSsrOff", SsrConfig.SuppressGameSsr.Value ? 1f : 0f);
            _mat.SetFloat("_SsrGpuiFoliage", SsrGameAmbient.InstancedFoliage);
            _mat.SetFloat("_SsrGpuiOn", SsrGameAmbient.GpuiDepthValid ? 1f : 0f);
            _mat.SetFloat("_SsrOccRefl", SsrConfig.OcclusionDims.Value ? 1f : 0f);
            _mat.SetFloat("_SsrFresnelCap", 1f);

            // FogSix's fog on what is reflected, while it draws its volume
            Vector4 fog = Shader.GetGlobalVector(IdFogStamp);
            bool fogOn = fog.x > 0f && Time.frameCount - fog.x < 5f && Shader.GetGlobalTexture(IdFogVolume) != null;
            _mat.SetFloat("_SsrFogOn", fogOn ? 1f : 0f);
            _mat.SetFloat("_SsrFogFlipV", fog.y);
        }

        // The sky a ray sees that finds nothing: CloudSix's map, else the cube the game's ambient pass reflects (only once this raid's
        // is known). The roof grid keeps it out of what stands under a roof - and the rain off walls that do.
        private static void SetSky(Frame f)
        {
            bool on = SsrConfig.SkyRefl.Value;
            Texture map = Shader.GetGlobalTexture(IdSkyReflMap);
            Texture cube = map == null && SsrGameAmbient.ReflectionIntensity >= 0f ? Shader.GetGlobalTexture(IdGameSkyCube) : null;
            if (cube != null && cube.dimension != TextureDimension.Cube) cube = null;
            Texture sky = map != null ? map : cube;
            f.skyMap = on && sky != null;
            _mat.SetFloat("_SsrSkyOn", on ? 1f : 0f);
            _mat.SetFloat("_SsrSkyMapOn", f.skyMap ? 1f : 0f);
            _mat.SetFloat("_SsrSkyFromCube", f.skyMap && map == null ? 1f : 0f);
            // the shader's sky mip is for the map's 81.5 texels a radian; a cube's face spans 90 degrees
            _mat.SetFloat("_SsrSkyLodBias", cube != null ? Mathf.Log(cube.width / (Mathf.PI * 0.5f) / 81.5f, 2f) : 0f);
            _mat.SetFloat("_SsrSkyMapMaxLod", f.skyMap ? Mathf.Max(0, sky.mipmapCount - 1) : 0f);

            if (Time.frameCount != _rainFrame)
            {
                _rainFrame = Time.frameCount;
                float now = 0f;
                try { now = Mathf.Clamp01(RainController.Intensity); } catch { }
                _rain = Mathf.Max(now, _rain - Time.deltaTime / 20f);
            }
            float flow = SsrConfig.RainFlow.Value * _rain;
            f.rainFlow = flow > 0.01f;
            _mat.SetFloat("_SsrRainFlow", f.rainFlow ? flow : 0f);
            _mat.SetFloat("_SsrTime", Time.time);

            if (!f.skyMap && !f.rainFlow) return;
            Matrix4x4 toWorld = f.view.inverse;
            Vector3 at = toWorld.MultiplyPoint3x4(Vector3.zero);
            SsrSkyGrid grid = f.scope ? SsrSkyGrid.Scope : SsrSkyGrid.Main;
            grid.Update(f.scope ? AimPoint(at, toWorld.MultiplyVector(Vector3.back).normalized) : at);
            grid.Apply(_mat);
            SsrSkyGrid.ApplyNear(_mat, f.scope ? SsrSkyGrid.Main : null);
        }

        // Who answers the rays that leave the picture: TraceSix's ray tracing (it traced the rays SsrRtRays made early this frame), its
        // voxels, or nobody (the roof grid says sky or none). A scope looks at places where the voxels are metres wide: nobody.
        private static void SetOffScreen(Frame f)
        {
            bool world = !f.scope && SsrConfig.WorldRays.Value && GiVoxelsUp();
            f.voxels = world && f.skyMap;       // (they only say how much sky a ray sees)
            float answered = Shader.GetGlobalFloat(IdGiReflFrame);
            f.rtAnswers = world && SsrConfig.WorldRaysRt.Value && answered > 0f && Time.frameCount - answered < 0.5f
                          && SsrRtRays.OfferedFrame == Time.frameCount && SsrRtRays.OfferW == f.traceW && SsrRtRays.OfferH == f.traceH;
            bool rtOnly = f.rtAnswers && f.skyMap && SsrConfig.RtOnly.Value;
            f.rtDirect = rtOnly && DirectAsked();
            _mat.SetFloat("_SsrVoxOn", f.voxels ? 1f : 0f);
            _mat.SetFloat("_SsrRtOn", f.rtAnswers ? 1f : 0f);
            _mat.SetFloat("_SsrRtOnly", rtOnly ? 1f : 0f);
            _mat.SetVector("_SsrRtPath", new Vector4(f.rtDirect ? 1f : 0f, f.traceW, f.traceH, 0f));

            bool soft = SsrConfig.WorldRays.Value && SsrConfig.WorldRaysSoft.Value;
            _mat.SetFloat("_SsrVoxBlend", SsrConfig.WorldRaysSoft.Value ? 1f : 0f);
            _mat.SetFloat("_SsrVxCovOn", f.voxels && soft && VoxCopies() ? 1f : 0f);
            if (!soft) DropVoxCopies();
            _mat.SetVector("_SsrVoxEdge", VoxEdge);
            f.block = f.rtAnswers ? 1 : Mathf.Max(1, SsrConfig.WorldRaySpacing.Value / (f.halfRes ? 2 : 1));
            _mat.SetVector("_SsrWorldBlock", new Vector4(f.block, 0f, 0f, 0f));     // (no answers yet)
        }

        // What a scope is aimed at: its roof grid stands there. Nothing in reach = a point well out.
        private static Vector3 AimPoint(Vector3 from, Vector3 fwd)
        {
            return Physics.Raycast(from + fwd * 2f, fwd, out RaycastHit hit, 600f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                ? hit.point : from + fwd * 150f;
        }

        // Blue-noise masks for the ray sampler. null = the shader's hash
        private static Texture2D _blue;
        private static bool _blueTried;

        private static Texture2D BlueNoise()
        {
            if (_blue != null || _blueTried) return _blue;
            _blueTried = true;
            try
            {
                using (Stream s = typeof(SsrRenderer).Assembly.GetManifestResourceStream("ReflectSix.bluenoise128.bin"))
                {
                    byte[] data = new byte[128 * 128 * 3];
                    int read = 0, n;
                    while (s != null && read < data.Length && (n = s.Read(data, read, data.Length - read)) > 0) read += n;
                    if (read != data.Length) throw new IOException("resource missing or short (" + read + " bytes)");
                    _blue = NoiseTexture(data);
                }
            }
            catch (System.Exception e)
            {
                Plugin.MyLog.LogWarning("[ReflectSix] Blue-noise masks unavailable, using the hash fallback: " + e.Message);
            }
            return _blue;
        }

        //--- the logs --------------------------------------------------------------------------------------------

        // The cost log: how much of the picture reflects
        private static void CountReflecting(PassTarget scene)
        {
            SsrBench.ShareAsk = false;
            if (!SsrBench.CanRead) { SsrBench.NoCount(); return; }
            PassTarget rt = new PassTarget(scene.width, scene.height, 0, SsrBench.CountFormat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            Graphics.Blit(scene, rt, _mat, Pass.Count);
            SsrBench.Count(rt);
        }

        // ... and how the rays go: the trace once more
        private static void ProbeTrace(Frame f)
        {
            SsrBench.ProbeAsk = false;
            if (!SsrBench.CanRead) { SsrBench.NoProbe(); return; }
            PassTarget rt = new PassTarget(f.traceW, f.traceH, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            Graphics.Blit(f.scene, rt, _mat, Pass.Probe);
            SsrBench.Probe(rt);
        }

        private static void Log(Frame f, float rough, float mirror, bool motion, bool stabilized)
        {
            if (!SsrConfig.Debug.Value || Time.unscaledTime < _nextLog) return;
            _nextLog = Time.unscaledTime + 5f;
            string sky = !SsrConfig.SkyRefl.Value ? "off" : !f.skyMap ? "only what is on screen" : Shader.GetGlobalTexture(IdSkyReflMap) != null ? "CloudSix's map" : "the game's cube";
            string rays = f.rtDirect ? "all ray-traced by TraceSix" : f.rtAnswers ? "ray-traced by TraceSix off screen"
                : f.voxels ? "TraceSix's voxels off screen, one ray to " + f.block + "x" + f.block + " (" + _vxCovDrawn + " volumes copied so far)" : "roof grid off screen";
            string denoiser = !f.dn ? "old" : "new, " + (f.halfAll ? "all at half resolution" : f.halfBlur ? "blurs at half resolution" : "full resolution");
            Plugin.MyLog.LogInfo($"[ReflectSix] {f.eye}{(f.scope ? " scope" : "")} {f.w}x{f.h} {PictureDetails(f.cam, f.eye, f.view, f.proj)}trace {f.traceW}x{f.traceH}, rays: {rays}; " +
                $"sky: {sky}; rain {_rain:F2}; denoiser: {denoiser}, frames {(f.temporal ? rough : 0f):F0}/{(f.temporal ? mirror : 0f):F0}, motion vectors {(motion ? "on" : "off")}, " +
                $"blur {(f.blur ? "on" : "off")}, stabilize {(stabilized ? "on" : "off")}");
            if (f.skyMap || f.rainFlow) Plugin.MyLog.LogInfo("[ReflectSix] " + (f.scope ? "scope " + SsrSkyGrid.Scope.Describe() : SsrSkyGrid.Main.Describe()));
        }

        //---------------------------------------------------------------------------------------------------------

        // In doubles: Matrix4x4.inverse is off by enough to move every reconstructed point a part of a pixel.
        private static Matrix4x4 InverseD(Matrix4x4 m)
        {
            double a00 = m.m00, a01 = m.m01, a02 = m.m02, a03 = m.m03;
            double a10 = m.m10, a11 = m.m11, a12 = m.m12, a13 = m.m13;
            double a20 = m.m20, a21 = m.m21, a22 = m.m22, a23 = m.m23;
            double a30 = m.m30, a31 = m.m31, a32 = m.m32, a33 = m.m33;

            double b00 = a00 * a11 - a01 * a10;
            double b01 = a00 * a12 - a02 * a10;
            double b02 = a00 * a13 - a03 * a10;
            double b03 = a01 * a12 - a02 * a11;
            double b04 = a01 * a13 - a03 * a11;
            double b05 = a02 * a13 - a03 * a12;
            double b06 = a20 * a31 - a21 * a30;
            double b07 = a20 * a32 - a22 * a30;
            double b08 = a20 * a33 - a23 * a30;
            double b09 = a21 * a32 - a22 * a31;
            double b10 = a21 * a33 - a23 * a31;
            double b11 = a22 * a33 - a23 * a32;

            double det = b00 * b11 - b01 * b10 + b02 * b09 + b03 * b08 - b04 * b07 + b05 * b06;
            if (System.Math.Abs(det) < 1e-30)
                return m.inverse;   // degenerate — fall back
            double id = 1.0 / det;

            Matrix4x4 r = default;
            r.m00 = (float)((a11 * b11 - a12 * b10 + a13 * b09) * id);
            r.m01 = (float)((a02 * b10 - a01 * b11 - a03 * b09) * id);
            r.m02 = (float)((a31 * b05 - a32 * b04 + a33 * b03) * id);
            r.m03 = (float)((a22 * b04 - a21 * b05 - a23 * b03) * id);
            r.m10 = (float)((a12 * b08 - a10 * b11 - a13 * b07) * id);
            r.m11 = (float)((a00 * b11 - a02 * b08 + a03 * b07) * id);
            r.m12 = (float)((a32 * b02 - a30 * b05 - a33 * b01) * id);
            r.m13 = (float)((a20 * b05 - a22 * b02 + a23 * b01) * id);
            r.m20 = (float)((a10 * b10 - a11 * b08 + a13 * b06) * id);
            r.m21 = (float)((a01 * b08 - a00 * b10 - a03 * b06) * id);
            r.m22 = (float)((a30 * b04 - a31 * b02 + a33 * b00) * id);
            r.m23 = (float)((a21 * b02 - a20 * b04 - a23 * b00) * id);
            r.m30 = (float)((a11 * b07 - a10 * b09 - a12 * b06) * id);
            r.m31 = (float)((a00 * b09 - a01 * b07 + a02 * b06) * id);
            r.m32 = (float)((a31 * b01 - a30 * b03 - a32 * b00) * id);
            r.m33 = (float)((a20 * b03 - a21 * b01 + a22 * b00) * id);
            return r;
        }
    }
}
