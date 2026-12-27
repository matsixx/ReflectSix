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
    // The textures that live for a part of one picture. Only recorded passes use them, one after another in the order they
    // are recorded, so one that is given back can be handed out again at once: later in the same picture, or for the scope's.
    // (Unity's own temporary textures would be free for others to draw into before these passes have run.)
    internal static class SsrTargets
    {
        private const int FramesKept = 120;   // unused for longer: another resolution or setting

        private sealed class Target
        {
            public RenderTexture texture;
            public int width, height, lastUsed;
            public RenderTextureFormat format;
            public FilterMode filter;
            public bool mips, taken;
        }

        private static readonly List<Target> _targets = new List<Target>();
        private static int _sweptAt;

        public static RenderTexture Get(int width, int height, RenderTextureFormat format, FilterMode filter, bool mips = false)
        {
            foreach (Target target in _targets)
            {
                if (target.taken || target.width != width || target.height != height || target.format != format
                    || target.filter != filter || target.mips != mips) continue;
                target.taken = true;
                target.lastUsed = Time.frameCount;
                return target.texture;
            }

            RenderTexture texture = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
            {
                name = "ReflectSix Pass",
                filterMode = filter,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = mips,
                autoGenerateMips = false,
                hideFlags = HideFlags.DontUnloadUnusedAsset,   // Unity does not see references held by a plugin
            };
            texture.Create();
            _targets.Add(new Target
            {
                texture = texture, width = width, height = height, format = format, filter = filter, mips = mips,
                taken = true, lastUsed = Time.frameCount,
            });
            return texture;
        }

        public static void Release(RenderTexture texture)
        {
            foreach (Target target in _targets)
                if (target.texture.Pointer == texture.Pointer) target.taken = false;
        }

        // Once a frame, before the first picture: what an error left behind is free again, what nothing uses any more goes.
        public static void Sweep()
        {
            int frame = Time.frameCount;
            if (frame == _sweptAt) return;
            _sweptAt = frame;
            for (int index = _targets.Count - 1; index >= 0; index--)
            {
                Target target = _targets[index];
                target.taken = false;
                if (frame - target.lastUsed <= FramesKept) continue;
                Free(target.texture);
                _targets.RemoveAt(index);
            }
        }

        public static void Clear()
        {
            foreach (Target target in _targets) Free(target.texture);
            _targets.Clear();
        }

        private static void Free(RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            Object.Destroy(texture);
        }
    }
}
