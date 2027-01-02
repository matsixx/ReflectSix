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
    // Engine calls the shared code makes that differ between the SPT versions. SPT50 has the same methods. Here each is Unity's
    // own call and nothing else.
    internal static class EngineCalls
    {
        public static string ModFolder => System.IO.Path.Combine(BepInEx.Paths.PluginPath, "ReflectSix");

        public static bool IsStereo(Camera camera) => camera.stereoEnabled;

        public static bool IsSame(Object a, Object b) => ReferenceEquals(a, b);

        public static RenderTexture AsRenderTexture(Texture texture) => texture as RenderTexture;

        // Every object of a type that is loaded, assets and switched off ones included / that is switched on in a loaded scene
        public static T[] FindLoaded<T>() where T : Object => Resources.FindObjectsOfTypeAll<T>();
        public static T[] FindInScene<T>() where T : Component => Object.FindObjectsOfType<T>();

        public static T Load<T>(AssetBundle bundle, string name) where T : Object
        {
            T asset = bundle.LoadAsset<T>(name);
            if (asset != null) asset.hideFlags |= HideFlags.DontUnloadUnusedAsset;   // what only a shader uses counts as unused: the game would unload it
            return asset;
        }
    }
}
