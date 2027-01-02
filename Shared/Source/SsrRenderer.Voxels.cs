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
    // TraceSix's voxel world, which answers the rays that leave the picture (ReflectSix.shader worldSkyOpen)
    internal static partial class SsrRenderer
    {
        // TraceSix publishes its layout's number with the volumes; a volume that is built has a voxel size in its origin's w.
        private const float GiVoxFormat = 1f;
        private static readonly int IdGiVoxFormat = Shader.PropertyToID("_GiVoxFormat"), IdGiVoxStamp = Shader.PropertyToID("_GiVoxStamp"),
            IdGiVoxRes = Shader.PropertyToID("_GiVoxRes"), IdVxSrc = Shader.PropertyToID("_SsrVxSrc"), IdVxSlice = Shader.PropertyToID("_SsrVxSlice");
        private static readonly int[] IdGiVoxOrigin = Ids("_GiVoxOrigin"), IdGiVox = Ids("_GiVox"), IdVxCov = Ids("_SsrVxCov");

        private static int[] Ids(string name)
        {
            var ids = new int[4];
            for (int i = 0; i < 4; i++) ids[i] = Shader.PropertyToID(name + i);
            return ids;
        }

        private static bool GiVoxelsUp()
        {
            if (Shader.GetGlobalFloat(IdGiVoxFormat) != GiVoxFormat) return false;
            for (int l = 0; l < 4; l++)
                if (Shader.GetGlobalVector(IdGiVoxOrigin[l]).w > 0f) return true;
            return false;
        }

        // "Off-Screen Rays Soft Edges": a copy of each volume's coverages that the GPU can filter (pass VXCOPY, vxFacingBlend) -
        // two volumes wide, 16 MB a volume, redrawn when TraceSix has rebuilt the volume (its build count, _GiVoxStamp; without
        // one a copy could go stale behind a door, so there are none and the march reads the voxels one by one).
        private static readonly PassTarget[] _vxCov = new PassTarget[4];
        private static readonly Texture[] _vxCovSrc = new Texture[4];
        private static readonly Vector4[] _vxCovOrg = new Vector4[4];
        private static readonly float[] _vxCovStamp = new float[4];
        private static int _vxCovDrawn;          // for the debug log

        private static bool VoxCopies()
        {
            Vector4 stamp = Shader.GetGlobalVector(IdGiVoxStamp);
            int res = Mathf.RoundToInt(Shader.GetGlobalFloat(IdGiVoxRes));
            if (res <= 0) return false;
            for (int l = 0; l < 4; l++)
            {
                Vector4 org = Shader.GetGlobalVector(IdGiVoxOrigin[l]);
                if (org.w <= 0f) continue;                      // not built: the march never asks it
                Texture src = Shader.GetGlobalTexture(IdGiVox[l]);
                if (stamp[l] <= 0f || src == null) return false;
                PassTarget rt = _vxCov[l];
                bool fresh = rt == null || rt.height != res || !rt.IsCreated();
                if (fresh)
                {
                    Drop(ref _vxCov[l]);
                    rt = new PassTarget(res * 2, res, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                    {
                        name = "ReflectSix Voxel Coverage " + l, dimension = TextureDimension.Tex3D, volumeDepth = res,
                        filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.DontSave
                    };
                    if (!rt.Create()) { rt.Release(); Object.Destroy(rt); return false; }
                    _vxCov[l] = rt;
                }
                if (fresh || !EngineCalls.IsSame(src, _vxCovSrc[l]) || org != _vxCovOrg[l] || stamp[l] != _vxCovStamp[l])
                {
                    DrawVoxCopy(src, rt, res);
                    _vxCovSrc[l] = src;
                    _vxCovOrg[l] = org;
                    _vxCovStamp[l] = stamp[l];
                    _vxCovDrawn++;
                }
                _mat.SetTexture(IdVxCov[l], rt);
            }
            return true;
        }

        private static void DropVoxCopies()
        {
            for (int l = 0; l < 4; l++)
            {
                Drop(ref _vxCov[l]);
                _vxCovSrc[l] = null;
            }
        }
    }
}
