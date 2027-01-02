// ReflectSix - screen-space reflections for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using EFT.EnvironmentEffect;
using System.Collections.Generic;
using UnityEngine;

namespace ReflectSix.Source
{
    // "Is there open sky over this spot?", for the rays that find nothing: a small grid that stands still in the world, and each
    // reflecting surface asks its own cell, so a puddle seen from a doorway keeps its sky and the floor inside gets none.
    //
    // A cell is roofed when a physics ray straight up from its centre hits something, or when its centre is inside one of the
    // game's shelter volumes (IndoorTrigger, which its rain, exposure and reverb go by). Underground the ray alone does not do:
    // a cell's centre is mostly earth beside the corridor, and ground colliders are only hit from above.
    //
    // Two grids: round the player for the main view, round what a scope is aimed at. The scope reads both: a point inside the
    // player's grid is answered there, else by the aim point's, a point in neither by the one whose edge is nearer (ApplyNear).
    internal sealed partial class SsrSkyGrid
    {
        private const int N = 8;            // N x N cells (must match SSR_SKYGRID_N in the shader)
        private const float CELL = 8f;      // metres per cell -> 64x64m coverage
        private const float RAY_LEN = 80f;

        public static readonly SsrSkyGrid Main = new SsrSkyGrid();
        public static readonly SsrSkyGrid Scope = new SsrSkyGrid();

        private readonly FloatArray _open = new float[N * N];   // what the shader gets: 1 = sky above, 0 = roofed
        private readonly bool[] _roofed = new bool[N * N];   // the ray up from the cell's centre hit something
        private readonly bool[] _inside = new bool[N * N];   // the centre is inside a shelter volume
        private readonly bool[] _known = new bool[N * N];
        private float _originX, _originZ;                    // world xz of cell (0,0) corner
        private bool _originValid;
        private float _y;
        private int _cursor;

        // The game's shelter volumes: unit cubes in their own space (IndoorTrigger.Check = |local| < 0.5).
        // Static scene objects; read again after every scene load (a raid's scenes arrive one by one).
        private static readonly List<Matrix4x4> _shelters = new List<Matrix4x4>();
        private static bool _sheltersRead;

        public static void ClearAll()
        {
            _sheltersRead = false;
            _shelters.Clear();
            Main.Clear();
            Scope.Clear();
        }

        private void Clear()
        {
            _originValid = false;
            _cursor = 0;
            for (int i = 0; i < N * N; i++) { _open[i] = 1f; _roofed[i] = _inside[i] = _known[i] = false; }
        }

        private static void ReadShelters()
        {
            _sheltersRead = true;
            _shelters.Clear();
            foreach (IndoorTrigger t in EngineCalls.FindInScene<IndoorTrigger>())
                if (t != null) _shelters.Add(t.transform.worldToLocalMatrix);
            // every cell is looked at again
            for (int i = 0; i < N * N; i++) Main._known[i] = Scope._known[i] = false;
        }

        // at = the place the grid is centred on, and the height its cells are judged at: the camera for the
        // main view, the surface a scope is aimed at for its own.
        public void Update(Vector3 at)
        {
            if (!_sheltersRead) ReadShelters();
            _y = at.y;

            // World-snapped origin so cells are STABLE as the centre moves (a surface keeps its cell).
            float ox = (Mathf.Floor(at.x / CELL) - N / 2) * CELL;
            float oz = (Mathf.Floor(at.z / CELL) - N / 2) * CELL;
            if (!_originValid || ox != _originX || oz != _originZ)
            {
                // Shift: carry over the overlapping cells; the newcomers are looked at below.
                int dx = _originValid ? Mathf.RoundToInt((ox - _originX) / CELL) : N;
                int dz = _originValid ? Mathf.RoundToInt((oz - _originZ) / CELL) : N;
                var roofed = new bool[N * N];
                var inside = new bool[N * N];
                var known = new bool[N * N];
                for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int sx = x + dx, sz = z + dz;
                    if (sx < 0 || sx >= N || sz < 0 || sz >= N) continue;
                    int to = z * N + x, from = sz * N + sx;
                    roofed[to] = _roofed[from]; inside[to] = _inside[from]; known[to] = _known[from];
                }
                System.Array.Copy(roofed, _roofed, N * N);
                System.Array.Copy(inside, _inside, N * N);
                System.Array.Copy(known, _known, N * N);
                _originX = ox; _originZ = oz; _originValid = true;
            }

            // (an unknown cell counts as open sky)
            for (int i = 0; i < N * N; i++)
                if (!_known[i]) Probe(i, at.y);

            // One cell a frame looked at again (colliders that arrive with a scene's later parts).
            Probe(_cursor, at.y);
            _cursor = (_cursor + 1) % (N * N);
        }

        // y = the height the cells are judged at.
        private void Probe(int i, float y)
        {
            int cx = i % N, cz = i / N;
            Vector3 p = new Vector3(_originX + (cx + 0.5f) * CELL, y + 1f, _originZ + (cz + 0.5f) * CELL);
            _roofed[i] = Physics.Raycast(p, Vector3.up, RAY_LEN, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            // At the reference height itself: a shelter box is the height of its rooms.
            _inside[i] = Sheltered(new Vector3(p.x, y, p.z));
            _known[i] = true;
        }

        public void Apply(PassMaterial mat)
        {
            FillOpen(_open);
            mat.SetFloatArray("_SsrSkyGrid", _open);
            mat.SetVector("_SsrSkyGridParams", new Vector4(_originX, _originZ, 1f / CELL, N));
        }

        private void FillOpen(FloatArray open)
        {
            for (int i = 0; i < N * N; i++) open[i] = (_roofed[i] || _inside[i]) ? 0f : 1f;
        }

        private static readonly FloatArray _nearOpen = new float[N * N];

        // A scope's picture also reads the player's own grid: its grid sits round the aim point, so aimed out of a
        // garage the garage round you lay past its edge and took the outdoor edge cells. near = null: none (main view).
        public static void ApplyNear(PassMaterial mat, SsrSkyGrid near)
        {
            if (near == null || !near._originValid)
            {
                mat.SetVector("_SsrSkyGridNearParams", Vector4.zero);
                return;
            }
            near.FillOpen(_nearOpen);
            mat.SetFloatArray("_SsrSkyGridNear", _nearOpen);
            mat.SetVector("_SsrSkyGridNearParams", new Vector4(near._originX, near._originZ, 1f / CELL, N));
        }

        // Debug Log: the grid as it stands. One row per z, cells 8 m apart, its centre in the middle.
        //   R = something overhead (ray), I = inside a shelter volume, B = both, . = open sky, ? = not looked at yet
        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("roof grid: ").Append(_shelters.Count).Append(" shelter volumes in the map, judged at y ").Append(_y.ToString("F1"))
              .Append(", cells from (").Append(_originX.ToString("F0")).Append(", ").Append(_originZ.ToString("F0")).Append(')');
            for (int z = N - 1; z >= 0; z--)
            {
                sb.Append("\n    ");
                for (int x = 0; x < N; x++)
                {
                    int i = z * N + x;
                    sb.Append(!_known[i] ? '?' : _roofed[i] && _inside[i] ? 'B' : _roofed[i] ? 'R' : _inside[i] ? 'I' : '.').Append(' ');
                }
            }
            return sb.ToString();
        }
    }
}
