// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using Il2CppInterop.Runtime;
using System.Collections.Generic;
using UnityEngine;

namespace ReflectSix.Source
{
    // Engine calls the shared code makes that differ between the SPT versions. SPT41 has the same methods.
    internal static class EngineCalls
    {
        public static string ModFolder => System.IO.Path.GetDirectoryName(typeof(EngineCalls).Assembly.Location);

        // Not Camera.stereoEnabled: the game never calls it, and its interop wrapper reads the engine's 1-byte answer as 4 bytes
        // (true in flatscreen).
        public static bool IsStereo(Camera camera) => camera.stereoActiveEye != Camera.MonoOrStereoscopicEye.Mono;

        // (each call that hands out an object makes a new wrapper for it)
        public static bool IsSame(Object a, Object b) => a is not null && b is not null && a.Pointer == b.Pointer;

        public static RenderTexture AsRenderTexture(Texture texture) => texture == null ? null : texture.TryCast<RenderTexture>();

        // Every object of a type that is loaded, assets and switched off ones included / that is switched on in a loaded scene
        public static IEnumerable<T> FindLoaded<T>() where T : Object
        {
            foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<T>())) yield return found.TryCast<T>();
        }

        public static IEnumerable<T> FindInScene<T>() where T : Component
        {
            foreach (T found in FindLoaded<T>())
                if (found != null && found.gameObject.activeInHierarchy) yield return found;
        }

        public static T Load<T>(AssetBundle bundle, string name) where T : Object
        {
            Object asset = bundle.LoadAsset(name, Il2CppType.Of<T>());
            if (asset == null) return null;
            asset.hideFlags |= HideFlags.DontUnloadUnusedAsset;   // Unity does not see references held by a plugin
            return asset.TryCast<T>();
        }
    }
}
