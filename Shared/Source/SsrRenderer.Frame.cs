// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using UnityEngine;

namespace ReflectSix.Source
{
    internal static partial class SsrRenderer
    {
        // ReflectSix.shader's passes, by name
        internal static class Pass
        {
            public static int Trace, Upsample, Shade, Composite, Debug, GlossDown, Temporal, Sanitize, DnShade, DnReproject, DnTemporal, DnGeo,
                DnComposite, DnFilter, MinZ, MinZDown, World, DnGuide, DnBlur, DnAlpha, DnRay, VxCopy, Count, Probe, DnShadeHalf, DnReprojectHalf,
                DnTemporalHalf, DnGeoHalf, DnBlurHalf, DnUp, RtRays = -1, WorldRtOpen, WorldRtCol, DnStabilize, RtShade, RtShadeHalf;

            // Once the material is there. false = a bundle of another version
            public static bool Find(PassMaterial mat)
            {
                bool all = true;
                int Of(string name)
                {
                    int pass = mat.FindPass(name);
                    all &= pass >= 0;
                    return pass;
                }
                Trace = Of("TRACE"); Upsample = Of("UPSAMPLE"); Shade = Of("SHADE"); Composite = Of("COMPOSITE"); Debug = Of("DEBUG");
                GlossDown = Of("GLOSSDOWN"); Temporal = Of("TEMPORAL"); Sanitize = Of("SANITIZE"); DnShade = Of("DNSHADE");
                DnReproject = Of("DNREPROJECT"); DnTemporal = Of("DNTEMPORAL"); DnGeo = Of("DNGEO"); DnComposite = Of("DNCOMPOSITE");
                DnFilter = Of("DNFILTER"); MinZ = Of("MINZ"); MinZDown = Of("MINZDOWN"); World = Of("WORLD"); DnGuide = Of("DNGUIDE");
                DnBlur = Of("DNBLUR"); DnAlpha = Of("DNALPHA"); DnRay = Of("DNRAY"); VxCopy = Of("VXCOPY"); Count = Of("SSRCOUNT");
                Probe = Of("SSRPROBE"); DnShadeHalf = Of("DNSHADEHALF"); DnReprojectHalf = Of("DNREPROJECTHALF");
                DnTemporalHalf = Of("DNTEMPORALHALF"); DnGeoHalf = Of("DNGEOHALF"); DnBlurHalf = Of("DNBLURHALF"); DnUp = Of("DNUP");
                RtRays = Of("SSRRTRAYS"); WorldRtOpen = Of("WORLDRTOPEN"); WorldRtCol = Of("WORLDRTCOL"); DnStabilize = Of("DNSTABILIZE");
                RtShade = Of("RTSHADE"); RtShadeHalf = Of("RTSHADEHALF");
                return all;
            }
        }

        // The picture being made: what its steps go by, and the targets they pass on
        private sealed class Frame
        {
            public Camera cam;
            public bool scope;
            public Camera.MonoOrStereoscopicEye eye;
            public Matrix4x4 view, proj, projNoJit, invProj;
            public PassTarget source;               // the picture, read and written in place
            public int w, h, halfW, halfH, traceW, traceH;

            public bool halfRes, stochastic, dn;    // Half-Resolution Trace, Stochastic Reflections, New Denoiser
            public bool temporal, blur;             // the denoiser's accumulation, and the blurs round it
            public bool halfAll, halfBlur;          // Half-Resolution Denoising: Everything / Blurs Only
            public bool skyMap, rainFlow, voxels;   // a sky source, wet walls, TraceSix's voxels answer the rays that leave the picture
            public bool rtAnswers;                  // TraceSix traced this frame's rays
            public bool rtDirect;                   // ... and they are all there is: from its answers straight to the denoiser
            public int march, block;                // Ray March, trace pixels to a side of an off-screen ray's block
            public Vector4 quadOfs;                 // the pixel of each 2 x 2 traced this frame
            public ESsrDebugView debug;

            public PassTarget scene;                // a copy of the picture (with mips, unless rtDirect)
            public PassTarget hits, halfHits;       // hit records, at the picture's and at the trace's size
            public PassTarget guide;                // each pixel's surface, packed
            public PassTarget resolved, resolvedHalf;   // this frame's reflection
            public PassTarget accumulated;          // the accumulation before the blur after it

            private readonly List<PassTarget> _temporary = new List<PassTarget>();

            // A target for this frame
            public PassTarget Temp(int width, int height, RenderTextureFormat format, FilterMode filter)
            {
                PassTarget target = PassTarget.GetTemporary(width, height, 0, format, RenderTextureReadWrite.Linear);
                target.filterMode = filter;
                _temporary.Add(target);
                return target;
            }

            public PassTarget Temp(RenderTextureDescriptor wanted, FilterMode filter)
            {
                PassTarget target = PassTarget.GetTemporary(wanted);
                target.filterMode = filter;
                _temporary.Add(target);
                return target;
            }

            public void Drop(PassTarget target)
            {
                _temporary.Remove(target);
                PassTarget.ReleaseTemporary(target);
            }

            public void Release()
            {
                foreach (PassTarget target in _temporary) PassTarget.ReleaseTemporary(target);
                _temporary.Clear();
                cam = null;
                source = scene = hits = halfHits = guide = resolved = resolvedHalf = accumulated = null;
            }
        }
        private static readonly Frame _frame = new Frame();
    }
}
