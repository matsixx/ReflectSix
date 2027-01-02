// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReflectSix.Source
{
    // "Water Waves": the water's surface really moves. What it does at a place comes from maps made from the ground under each
    // map's water (Assets/reflectsixwater): which way and how fast it flows, how deep and how open it lies, how long a wave needs
    // to the shore. The game draws most of its water as two huge triangles; they are replaced by finer meshes that lie in the same
    // plane, which the shader cuts finer still near the camera. The waves themselves are made once a frame, for all cameras.
    internal static partial class SsrWaterShape
    {
        private sealed class MapOfWater
        {
            public string name;
            public Vector4 rect, kind;
            public readonly List<Patch> patches = new List<Patch>();
        }

        private struct Patch { public string mesh; public Vector3 center, size; }

        // One water of the game and the mesh it had
        private sealed class Water { public MeshFilter filter; public Renderer renderer; public Mesh game; public HideFlags flags; public Action redraw = null; }

        private const int Pieces = 4, Waves = 33, Texels = 256;     // (as in WaveMake.shader)
        private const double Loop = 1024.0;
        private const string NoMesh = "-", EmptyMesh = "nothing", KeepMesh = "=";

        private static readonly int IdMap = Shader.PropertyToID("_SixWaterMap"), IdShore = Shader.PropertyToID("_SixWaterShore");
        private static readonly int IdFoam = Shader.PropertyToID("_SixFoam"), IdRect = Shader.PropertyToID("_SixWaterRect");
        private static readonly int IdKind = Shader.PropertyToID("_SixWaterKind"), IdTime = Shader.PropertyToID("_SixWaveTime");
        private static readonly int IdLoop = Shader.PropertyToID("_SixWaveLoop"), IdPiece = Shader.PropertyToID("_SixWavePiece");
        private static readonly int IdMove = Shader.PropertyToID("_SixWaveMove"), IdSlope = Shader.PropertyToID("_SixWaveSlope");
        private static readonly int[] IdSums = { Shader.PropertyToID("_SixWaveA"), Shader.PropertyToID("_SixWaveB"), Shader.PropertyToID("_SixWaveC") };

        private static readonly List<MapOfWater> Maps = new List<MapOfWater>();
        private static readonly List<Water> Moved = new List<Water>();
        private static Material _make;
        private static RenderTexture[] _sums;
        private static RenderTexture _move, _slope;
        private static CommandBuffer _buffer;
        private static AssetBundle _data;
        private static MapOfWater _map;
        private static Vector4 _kind;
        private static bool _tried, _on;
        private static int _frame = -1;

        public static void SetShader(Shader make) => _make = make != null && make.isSupported ? new Material(make) { hideFlags = HideFlags.DontSave | HideFlags.DontUnloadUnusedAsset } : null;

        // At each scan of the raid. false = no waves here (no water, or the data is missing): the flat water then.
        public static bool Apply()
        {
            List<Water> waters = Waters();
            if (waters.Count == 0 || _make == null || !LoadIndex())
            {
                Stop();
                return false;
            }
            if (_map == null) _map = Recognize(waters);
            Vector4 kind = _map != null ? _map.kind : new Vector4(0f, 1f, -0.6f, -0.8f);
            Vector4 rect = _map != null ? _map.rect : new Vector4(1e6f, 1e6f, 1f, 1f);      // (nowhere)
            int finer = 0;
            foreach (Water water in waters)
            {
                Bounds box = BoxOf(water);
                if (_map == null)
                {
                    if (Mathf.Max(box.size.x, box.size.z) > 500f) kind.x = 1f;              // the sea around a map
                    continue;
                }
                if (IsMoved(water) || !Find(_map, box, out Patch patch) || patch.mesh == KeepMesh) continue;
                Mesh mesh = Load<Mesh>(patch.mesh == NoMesh ? EmptyMesh : patch.mesh);
                if (mesh == null) continue;
                mesh.bounds = water.game.bounds;                                            // where the game thinks it is
                water.flags = water.game.hideFlags;
                water.game.hideFlags |= HideFlags.DontUnloadUnusedAsset;                    // (nothing else holds it now)
                water.filter.sharedMesh = mesh;
                water.redraw?.Invoke();
                Moved.Add(water);
                finer++;
            }
            if (!_on || finer > 0)
            {
                Shader.SetGlobalTexture(IdMap, _map != null ? Load<Texture2D>(_map.name + "_flow") : Texture2D.blackTexture);
                Shader.SetGlobalTexture(IdShore, _map != null ? Load<Texture2D>(_map.name + "_shore") : Texture2D.blackTexture);
                Shader.SetGlobalTexture(IdFoam, Load<Texture2D>("foam"));
                Plugin.LogDetail($"[ReflectSix] Water Waves: {waters.Count} waters, " + (_map != null
                    ? $"{Moved.Count} of them with the finer meshes of '{_map.name}'." : "none known from a map: calm water."));
            }
            kind.y = SsrConfig.WaveHeight.Value;
            _kind = kind;
            Shader.SetGlobalVector(IdRect, rect);
            Shader.SetGlobalVector(IdKind, kind);
            MakeTextures();
            _on = true;
            Frame();
            return true;
        }

        // The game's meshes back
        public static void Stop()
        {
            foreach (Water water in Moved)
            {
                if (water.game != null) water.game.hideFlags = water.flags;
                if (water.filter == null) continue;
                water.filter.sharedMesh = water.game;
                water.redraw?.Invoke();
            }
            Moved.Clear();
            _on = false;
        }

        // The raid is over: its water is gone, the data of its map can go
        public static void Forget()
        {
            Stop();
            SsrWaterWind.Forget();
            _map = null;
            if (_data != null) _data.Unload(true);
            _data = null;
        }

        // Every frame: the waves of this moment
        public static void Frame()
        {
            if (!_on || _frame == Time.frameCount) return;
            _frame = Time.frameCount;
            if (!_move.IsCreated() || !_slope.IsCreated() || !_sums[0].IsCreated()) CreateTextures();       // (lost with the device)
            double time = Time.time;
            time -= Math.Floor(time / Loop) * Loop;
            float loop = (float)(time / Loop);
            Shader.SetGlobalFloat(IdLoop, loop);
            Shader.SetGlobalVector(IdTime, new Vector4(loop, (float)time, 0f, 0f));
            SsrWaterWind.Frame(new Vector2(_kind.z, _kind.w), _map != null && (_map.name == "factory" || _map.name == "labyrinth"), Time.deltaTime);
            RenderTexture active = RenderTexture.active;
            UnityEngine.Graphics.ExecuteCommandBuffer(_buffer);
            RenderTexture.active = active;
        }

        private static void MakeTextures()
        {
            if (_buffer != null) return;
            _sums = new RenderTexture[IdSums.Length];
            for (int index = 0; index < _sums.Length; index++)
            {
                _sums[index] = NewTexture(Pieces * Waves, RenderTextureFormat.ARGBFloat);
                _sums[index].filterMode = FilterMode.Point;
            }
            _move = NewTexture(Texels, RenderTextureFormat.ARGBHalf);
            _slope = NewTexture(Texels, RenderTextureFormat.ARGBHalf);
            foreach (RenderTexture texture in new[] { _move, _slope })
            {
                texture.dimension = TextureDimension.Tex2DArray;
                texture.volumeDepth = Pieces;
                texture.useMipMap = true;
                texture.autoGenerateMips = false;
                texture.wrapMode = TextureWrapMode.Repeat;
                texture.filterMode = FilterMode.Trilinear;
            }
            CreateTextures();

            _buffer = new CommandBuffer { name = "ReflectSix water waves" };
            SetTargets(_buffer, 0, _sums);
            _buffer.DrawProcedural(Matrix4x4.identity, _make, 0, MeshTopology.Triangles, 3);
            for (int index = 0; index < _sums.Length; index++) _buffer.SetGlobalTexture(IdSums[index], new RenderTargetIdentifier(_sums[index]));
            for (int piece = 0; piece < Pieces; piece++)
            {
                _buffer.SetGlobalInt(IdPiece, piece);
                SetTargets(_buffer, piece, _move, _slope);
                _buffer.DrawProcedural(Matrix4x4.identity, _make, 1, MeshTopology.Triangles, 3);
            }
            _buffer.GenerateMips(new RenderTargetIdentifier(_move));
            _buffer.GenerateMips(new RenderTargetIdentifier(_slope));
            Shader.SetGlobalTexture(IdMove, _move);
            Shader.SetGlobalTexture(IdSlope, _slope);
        }

        private static RenderTexture NewTexture(int width, RenderTextureFormat format) =>
            new RenderTexture(width, Texels, 0, format, RenderTextureReadWrite.Linear)
            {
                name = "ReflectSix Waves",
                hideFlags = HideFlags.DontSave | HideFlags.DontUnloadUnusedAsset,
            };

        private static void CreateTextures()
        {
            foreach (RenderTexture texture in _sums) texture.Create();
            _move.Create();
            _slope.Create();
        }

        //--- which map this is ---------------------------------------------------------------------------------------

        private static bool LoadIndex()
        {
            if (_data == null && !(_tried && Maps.Count == 0))
            {
                _tried = true;
                string path = Path.Combine(EngineCalls.ModFolder, "Assets", "reflectsixwater");
                _data = File.Exists(path) ? AssetBundle.LoadFromFile(path) : null;
                if (_data == null) Plugin.MyLog.LogWarning("[ReflectSix] " + path + " is missing or damaged: Water Waves does nothing.");
                else if (Maps.Count == 0) ReadIndex(Load<TextAsset>("index").text);
            }
            return _data != null;
        }

        // map <name> <for which SPT: 41, 50, both> <corner x, z> <size x, z> <open sea around it> <swell x, z>, then its waters:
        // mesh <name> <middle x, y, z> <size x, y, z>, or keep = ... where the game's own mesh is fine enough
        private static void ReadIndex(string text)
        {
            foreach (string line in text.Split('\n'))
            {
                string[] word = line.Trim().Split(' ');
                if (word[0] == "map")
                {
                    if (word[2] != Version && word[2] != "both")
                    {
                        Maps.Add(new MapOfWater { name = null });
                        continue;
                    }
                    Maps.Add(new MapOfWater
                    {
                        name = word[1],
                        rect = new Vector4(Number(word[3]), Number(word[4]), 1f / Number(word[5]), 1f / Number(word[6])),
                        kind = new Vector4(Number(word[7]), 1f, Number(word[8]), Number(word[9])),
                    });
                }
                else if (word[0] == "mesh" || word[0] == "keep")
                    Maps[Maps.Count - 1].patches.Add(new Patch
                    {
                        mesh = word[1],
                        center = new Vector3(Number(word[2]), Number(word[3]), Number(word[4])),
                        size = new Vector3(Number(word[5]), Number(word[6]), Number(word[7])),
                    });
            }
            Maps.RemoveAll(map => map.name == null);
        }

        private static float Number(string word) => float.Parse(word, CultureInfo.InvariantCulture);

        // By where its waters lie, so that it does not matter what a map is called
        private static MapOfWater Recognize(List<Water> waters)
        {
            MapOfWater best = null;
            int most = 0;
            foreach (MapOfWater map in Maps)
            {
                int found = 0;
                foreach (Water water in waters) if (Find(map, BoxOf(water), out _)) found++;
                if (found <= most) continue;
                most = found;
                best = map;
            }
            return best;
        }

        private static bool Find(MapOfWater map, Bounds box, out Patch found)
        {
            foreach (Patch patch in map.patches)
            {
                found = patch;
                float near = 0.25f + 0.0005f * Mathf.Max(patch.size.x, patch.size.z);
                Vector3 away = patch.center - box.center, other = patch.size - box.size;
                if (Mathf.Abs(away.x) < near && Mathf.Abs(away.y) < 0.25f && Mathf.Abs(away.z) < near
                    && Mathf.Abs(other.x) < 2f * near && Mathf.Abs(other.y) < 0.5f && Mathf.Abs(other.z) < 2f * near) return true;
            }
            found = default;
            return false;
        }

        // In the world, from the game's mesh (the renderer's own bounds are not kept while it is switched off)
        private static Bounds BoxOf(Water water)
        {
            Bounds box = water.game.bounds;
            Matrix4x4 place = water.renderer.localToWorldMatrix;
            Vector3 half = box.extents;
            Vector3 size = new Vector3(
                Mathf.Abs(place.m00) * half.x + Mathf.Abs(place.m01) * half.y + Mathf.Abs(place.m02) * half.z,
                Mathf.Abs(place.m10) * half.x + Mathf.Abs(place.m11) * half.y + Mathf.Abs(place.m12) * half.z,
                Mathf.Abs(place.m20) * half.x + Mathf.Abs(place.m21) * half.y + Mathf.Abs(place.m22) * half.z);
            return new Bounds(place.MultiplyPoint3x4(box.center), 2f * size);
        }

        private static bool IsMoved(Water water)
        {
            foreach (Water moved in Moved) if (EngineCalls.IsSame(moved.filter, water.filter)) return true;
            return false;
        }

        private static T Load<T>(string name) where T : UnityEngine.Object => EngineCalls.Load<T>(_data, name);
    }
}
