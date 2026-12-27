// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // Stands in for RenderTexture in the shared code, with the members it uses. One of three things:
    //  - a texture that is kept (new),
    //  - one for a part of the picture (GetTemporary): from SsrTargets, once its filter is known, so at its first use,
    //  - the picture itself (Picture).
    internal sealed class PassTarget
    {
        public static readonly RenderTargetIdentifier PictureId = new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);

        public readonly int width, height;
        public readonly RenderTextureFormat format;
        private readonly bool _picture, _temporary, _mips;
        private FilterMode _filter = FilterMode.Bilinear;
        private RenderTexture _texture;

        public PassTarget(int width, int height, int depth, RenderTextureFormat format, RenderTextureReadWrite readWrite = RenderTextureReadWrite.Linear)
            : this(width, height, format, false, false, false)
        {
            // Unity does not see references held by a plugin
            _texture = new RenderTexture(width, height, depth, format, readWrite) { hideFlags = HideFlags.DontUnloadUnusedAsset };
        }

        private PassTarget(int width, int height, RenderTextureFormat format, bool picture, bool temporary, bool mips)
        {
            this.width = width;
            this.height = height;
            this.format = format;
            _picture = picture;
            _temporary = temporary;
            _mips = mips;
        }

        public static PassTarget Picture(int width, int height) => new PassTarget(width, height, RenderTextureFormat.ARGBHalf, true, false, false);

        public static PassTarget GetTemporary(int width, int height, int depth, RenderTextureFormat format, RenderTextureReadWrite readWrite = RenderTextureReadWrite.Linear)
        {
            return new PassTarget(width, height, format, false, true, false);
        }

        public static PassTarget GetTemporary(RenderTextureDescriptor wanted)
        {
            return new PassTarget(wanted.width, wanted.height, wanted.format, false, true, wanted.useMipMap);
        }

        public static void ReleaseTemporary(PassTarget target)
        {
            if (target._texture is not null) SsrTargets.Release(target._texture);
        }

        public RenderTexture Unity
        {
            get
            {
                if (_texture is null && _temporary) _texture = SsrTargets.Get(width, height, format, _filter, _mips);
                return _texture;
            }
        }

        public RenderTargetIdentifier Id => _picture ? PictureId : new RenderTargetIdentifier(Unity);

        public static implicit operator Texture(PassTarget target) => target is null ? null : target.Unity;

        // As Unity's: a kept texture that was destroyed is null, too
        public static bool operator ==(PassTarget a, PassTarget b) => a is null || b is null ? IsGone(a) && IsGone(b) : ReferenceEquals(a, b);
        public static bool operator !=(PassTarget a, PassTarget b) => !(a == b);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);

        private static bool IsGone(PassTarget target)
        {
            return target is null || (!target._picture && !target._temporary && target._texture == null);
        }

        public FilterMode filterMode
        {
            set
            {
                if (_temporary) _filter = value;
                else _texture.filterMode = value;
            }
        }

        // (temporary ones always clamp)
        public TextureWrapMode wrapMode { set { if (!_temporary) _texture.wrapMode = value; } }

        public string name { set => _texture.name = value; }
        public TextureDimension dimension { set => _texture.dimension = value; }
        public int volumeDepth { set => _texture.volumeDepth = value; }
        public bool useMipMap { set => _texture.useMipMap = value; }
        public bool autoGenerateMips { set => _texture.autoGenerateMips = value; }
        public HideFlags hideFlags { set => _texture.hideFlags = value; }
        public int mipmapCount => Unity.mipmapCount;

        public bool Create() => _texture.Create();
        public bool IsCreated() => _texture.IsCreated();
        public void Release() => _texture.Release();
        public void GenerateMips() => Graphics.Buffer.GenerateMips(Id);
    }

    // As Unity's: what GetTemporary is asked for
    internal struct RenderTextureDescriptor
    {
        public int width, height;
        public RenderTextureFormat format;
        public bool useMipMap, autoGenerateMips;

        public RenderTextureDescriptor(int width, int height, RenderTextureFormat format, int depth) : this()
        {
            this.width = width;
            this.height = height;
            this.format = format;
        }
    }
}
