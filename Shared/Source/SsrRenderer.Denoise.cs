// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using UnityEngine;

namespace ReflectSix.Source
{
    // The denoiser: this frame's reflection -> blurred, accumulated over frames, blurred again. ReflectSix.shader has the why.
    internal static partial class SsrRenderer
    {
        // Radii are shares of the picture's height (0.0125 = 12 px at 960), so a blur covers the same part of the view at any
        // resolution. The numbers come from a model of these passes (Tools/gisix/dnsim.py).
        private const float
            BlurPre = 0.0125f,          // the largest radius before the accumulation; wider flattens what a lobe still resolves
            BlurLobeShare = 0.5f,       // no radius reaches further than this share of the lobe's size on screen
            BlurPost = 0.025f,          // the radius after it with no history,
            BlurFall = 1f,              // ... / (1 + this x frames),
            BlurMinPx = 1f,             // ... and where it ends up
            BlurNormal = 0.3f,          // two normals may differ by this share of the lobe's half angle with a long history,
            BlurNormalFresh = 0.6f,     // ... with none and before the accumulation
            BlurRoom = 0.25f,           // a wide lobe's history may differ from the frame by this share of the signal: more = steadier, slower
            HalfBlurLo = 2.5f, HalfBlurHi = 4f,     // Blurs Only: the radius (px) over which the half-res blur takes over from the full-res one
            StabFrames = 32f,           // Stabilize Output: its most frames,
            StabBox = 2f,               // ... how far it may stray from this frame (spreads of the accumulation),
            StabFloor = 0.02f,          // ... and at least (share of the value)
            FilterPx = 1f, FilterFreshPx = 3.5f;    // the display filter's tap spacing: a long history / none

        // One camera's one eye: what is kept from frame to frame. read = last frame's reflection, write = this frame's target
        private partial class EyeHistory
        {
            public PassTarget read, write;
            public PassTarget infoRead, infoWrite;   // where each pixel's history lies, and how many frames it is
            public PassTarget geo;                   // last frame's surface
            public PassTarget stabRead, stabWrite;   // Stabilize Output
            public PassTarget gloss;                 // the pyramid of Glossy Reflections
            public int glossMips;
            public Matrix4x4 prevView, prevProjNoJit, prevInvProj;
            public bool valid, dn, stabValid;        // dn: the New Denoiser's (the old one keeps something else)
            public int lastFrame;
        }

        private static void Drop(ref PassTarget rt)
        {
            if (rt == null) return;
            rt.Release();
            Object.Destroy(rt);
            rt = null;
        }

        private static void DropAll(EyeHistory h)
        {
            Drop(ref h.read);
            Drop(ref h.write);
            Drop(ref h.gloss);
            DropDenoiser(h);
            h.valid = false;
        }

        private static void DropDenoiser(EyeHistory h)
        {
            Drop(ref h.infoRead);
            Drop(ref h.infoWrite);
            Drop(ref h.geo);
            Drop(ref h.stabRead);
            Drop(ref h.stabWrite);
            h.stabValid = false;
        }

        private static PassTarget Kept(int w, int h, FilterMode filter)
        {
            return new PassTarget(w, h, 0, RenderTextureFormat.ARGBHalf) { filterMode = filter };
        }

        // The history's targets at this size. A new size, or the other denoiser, starts it over.
        private static void EnsureHistory(EyeHistory h, int w, int height, bool dn)
        {
            if (h.read == null || h.read.width != w || h.read.height != height)
            {
                Drop(ref h.read);
                Drop(ref h.write);
                h.read = Kept(w, height, FilterMode.Bilinear);
                h.write = Kept(w, height, FilterMode.Bilinear);
                h.valid = false;
            }
            if (!dn) DropDenoiser(h);
            else if (h.geo == null || h.geo.width != w || h.geo.height != height)
            {
                DropDenoiser(h);
                h.infoRead = Kept(w, height, FilterMode.Bilinear);
                h.infoWrite = Kept(w, height, FilterMode.Bilinear);
                h.geo = Kept(w, height, FilterMode.Point);
                h.valid = false;
            }
            if (h.dn != dn) h.valid = false;
            h.dn = dn;
        }

        private static void EnsureStab(EyeHistory h, int w, int height)
        {
            if (h.stabRead != null && h.stabRead.width == w && h.stabRead.height == height) return;
            Drop(ref h.stabRead);
            Drop(ref h.stabWrite);
            h.stabRead = Kept(w, height, FilterMode.Bilinear);
            h.stabWrite = Kept(w, height, FilterMode.Bilinear);
            h.stabValid = false;
        }

        // The rough lobes' blur before the accumulation. Returns the frame that is accumulated.
        private static PassTarget BlurFrame(Frame f, float turn)
        {
            _mat.SetVector("_SsrBlurB", new Vector4(BlurPre * f.h, BlurLobeShare, BlurPost * f.h, BlurFall));
            _mat.SetVector("_SsrBlurC", new Vector4(BlurMinPx, BlurNormal, BlurNormalFresh, BlurRoom));
            _mat.SetVector("_SsrBlurA", new Vector4(0f, turn % 1f, 0f, 0f));
            if (!f.halfAll && !f.halfBlur)
            {
                PassTarget full = f.Temp(f.w, f.h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
                Graphics.Blit(f.resolved, full, _mat, Pass.DnBlur);
                return full;
            }
            PassTarget half = f.Temp(f.halfW, f.halfH, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
            _mat.SetTexture("_SsrDnIn", f.halfAll ? f.resolvedHalf : f.resolved);
            _mat.SetFloat("_SsrDnInHalf", f.halfAll ? 1f : 0f);
            Graphics.Blit(f.scene, half, _mat, Pass.DnBlurHalf);
            if (f.halfAll) return half;
            // Blurs Only: wide lobes from the half-res blur, narrow ones blurred at full res
            PassTarget both = f.Temp(f.w, f.h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
            _mat.SetTexture("_SsrDnIn", half);
            _mat.SetVector("_SsrDnUpA", new Vector4(0f, HalfBlurLo, HalfBlurHi, 0f));
            Graphics.Blit(f.resolved, both, _mat, Pass.DnUp);
            return both;
        }

        // This frame into the history (h.write) - and the blur after it, into the history too
        private static void Accumulate(Frame f, EyeHistory h, PassTarget frame, float turn)
        {
            // At rest both sides get the same matrix: the difference between them is exactly zero.
            bool rest = h.prevView == f.view && h.prevProjNoJit == f.projNoJit;
            _mat.SetMatrix("_SsrReprojPrev", rest ? f.projNoJit : h.prevProjNoJit * (h.prevView * InverseD(f.view)));
            _mat.SetMatrix("_SsrProjNoJitM", f.projNoJit);
            _mat.SetTexture("_SsrHistTex", h.read);
            if (!f.dn)
            {
                _mat.SetFloat("_SsrTemporal", Smoothing);
                Graphics.Blit(f.resolved, h.write, _mat, Pass.Temporal);
                return;
            }
            _mat.SetMatrix("_SsrPrevToCurM", rest ? Matrix4x4.identity : f.view * InverseD(h.prevView));
            _mat.SetMatrix("_SsrPrevInvProjM", h.prevInvProj);
            _mat.SetTexture("_SsrPrevGeo", h.geo);
            _mat.SetTexture("_SsrDnInfoPrev", h.infoRead);
            bool blurAfter = f.blur && SsrBench.UpTo != 8;
            PassTarget into = h.write;
            if (blurAfter) into = f.accumulated = f.Temp(h.write.width, h.write.height, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
            // (the half-res passes are drawn from the scene's copy: a full pixel stays _MainTex's)
            PassTarget from = f.halfAll ? f.scene : frame;
            if (f.halfAll)
            {
                _mat.SetTexture("_SsrDnIn", frame);
                _mat.SetFloat("_SsrDnInHalf", 1f);
            }
            Graphics.Blit(from, h.infoWrite, _mat, f.halfAll ? Pass.DnReprojectHalf : Pass.DnReproject);
            _mat.SetTexture("_SsrDnInfo", h.infoWrite);
            Graphics.Blit(from, into, _mat, f.halfAll ? Pass.DnTemporalHalf : Pass.DnTemporal);
            if (!blurAfter) return;
            _mat.SetVector("_SsrBlurA", new Vector4(1f, (turn + 0.37f) % 1f, 0f, 0f));
            if (f.halfAll) _mat.SetTexture("_SsrDnIn", f.accumulated);
            Graphics.Blit(f.halfAll ? f.scene : f.accumulated, h.write, _mat, f.halfAll ? Pass.DnBlurHalf : Pass.DnBlur);
        }

        // "Stabilize Output": the denoised reflection averaged once more over the frames, for the picture only. Its history lies
        // where the reflection's own does. Full res only.
        private static bool Stabilize(Frame f, EyeHistory h, ref PassTarget shown)
        {
            if (!f.dn || f.halfAll || f.accumulated == null || !SsrConfig.Stabilize.Value) return false;
            EnsureStab(h, f.w, f.h);
            _mat.SetTexture("_SsrDnInfo", h.infoRead);
            _mat.SetTexture("_SsrStabHist", h.stabRead);
            _mat.SetTexture("_SsrStabRef", f.accumulated);
            _mat.SetVector("_SsrStab", new Vector4(StabFrames, StabBox, h.stabValid ? 1f : 0f, StabFloor));
            Graphics.Blit(shown, h.stabWrite, _mat, Pass.DnStabilize);
            (h.stabRead, h.stabWrite) = (h.stabWrite, h.stabRead);
            shown = h.stabRead;
            return true;
        }

        // The reflection's pyramid for Glossy Reflections: each level a blurred half of the one above. The composite cone-traces it.
        private static void BuildGlossPyramid(EyeHistory h, PassTarget refl, int w, int height)
        {
            if (h.gloss == null || h.gloss.width != w || h.gloss.height != height)
            {
                Drop(ref h.gloss);
                h.gloss = new PassTarget(w, height, 0, RenderTextureFormat.ARGBHalf) { useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear };
                h.gloss.Create();
                h.glossMips = 1;                 // down to ~8 px: wider than that reads as murk
                while (h.glossMips < 6 && (Mathf.Min(w, height) >> h.glossMips) >= 8) h.glossMips++;
            }
            Graphics.CopyTexture(refl, 0, 0, h.gloss, 0, 0);
            PassTarget prev = refl;
            for (int i = 1; i < h.glossMips; i++)
            {
                PassTarget cur = PassTarget.GetTemporary(Mathf.Max(1, w >> i), Mathf.Max(1, height >> i), 0, RenderTextureFormat.ARGBHalf);
                cur.filterMode = FilterMode.Bilinear;
                Graphics.Blit(prev, cur, _mat, Pass.GlossDown);
                Graphics.CopyTexture(cur, 0, 0, h.gloss, 0, i);
                if (prev != refl) PassTarget.ReleaseTemporary(prev);
                prev = cur;
            }
            if (prev != refl) PassTarget.ReleaseTemporary(prev);
            _mat.SetTexture("_SsrGlossTex", h.gloss);
            _mat.SetFloat("_SsrGlossMaxMip", h.glossMips - 1);
        }
    }
}
