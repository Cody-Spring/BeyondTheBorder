using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal sealed class OrderedBatch
    {
        private const int MaxGroup = 32000;
        private const int StepVertices = 60000;
        private const float Margin = 0.5f;

        public struct Source
        {
            public DrawPart part;
            public bool receiver;
        }

        private sealed class Data
        {
            public Vector3[] v, n;
            public Vector4[] uv, uv2;
            public Color32[] col;
            public int[] tri;
            public int stride, block, sig;
            public bool readable;
        }

        private sealed class Group
        {
            public Material mat;
            public int layer, vertices, sig;
            public bool receiver, sealedGroup;
            public List<(Data data, Mesh mesh, int block)> items = new();
            public float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            public Bounds meshBounds;
            public bool hasBounds;
            public Mesh draw;
            public bool owned;
        }

        private List<Source> sources;
        private readonly float shiftZ;
        private readonly HashSet<int> blockedQueues;
        private List<Group> groups;
        private int cursor;
        private bool failed;
        public bool Usable => groups != null && cursor >= groups.Count && !failed;
        public int Groups => groups?.Count ?? 0;
        public int SourceCount { get; private set; }

        public OrderedBatch(List<Source> sources, float shiftZ, HashSet<int> blockedQueues)
        {
            this.sources = sources;
            this.shiftZ = shiftZ;
            this.blockedQueues = blockedQueues;
            SourceCount = sources.Count;
        }

        public void Finish()
        {
            while (!failed && !Usable) Step();
        }

        public void Step()
        {
            if (failed || (groups != null && cursor >= groups.Count)) return;
            try
            {
                if (groups == null) { Analyse(); return; }
                int budget = StepVertices;
                while (cursor < groups.Count && budget > 0)
                {
                    var g = groups[cursor++];
                    if (g.items.Count == 1 && g.items[0].block < 0) { g.draw = g.items[0].mesh; g.items = null; continue; }
                    g.draw = Merge(g);
                    g.items = null;
                    g.owned = true;
                    budget -= g.vertices;
                }
            }
            catch (Exception e)
            {
                Release();
                failed = true;
                BtbLog.WarnOnce("Banded sprite batching failed. Using original meshes.", e);
            }
        }

        private static Data Read(Mesh m)
        {
            var d = new Data();
            if (m == null || !m.isReadable || m.subMeshCount != 1) return d;
            d.readable = true;
            var pos = new List<Vector3>(); m.GetVertices(pos); d.v = pos.ToArray();
            int count = d.v.Length;
            pos.Clear(); m.GetNormals(pos); d.n = pos.Count == count ? pos.ToArray() : null;
            var tex = new List<Vector4>();
            m.GetUVs(0, tex); d.uv = tex.Count == count ? tex.ToArray() : null;
            tex.Clear(); m.GetUVs(1, tex); d.uv2 = tex.Count == count ? tex.ToArray() : null;
            var tint = new List<Color32>(); m.GetColors(tint); d.col = tint.Count == count ? tint.ToArray() : null;
            var idx = new List<int>(); m.GetTriangles(idx, 0); d.tri = idx.ToArray();
            d.sig = (d.n != null ? 1 : 0) | (d.uv != null ? 2 : 0) | (d.uv2 != null ? 4 : 0) | (d.col != null ? 8 : 0);
            foreach (var (stride, block) in new[] { (4, 6), (ExteriorRenderer.ShadowStride, 24) })
            {
                if (count == 0 || count % stride != 0 || d.tri.Length != count / stride * block) continue;
                bool independent = true;
                for (int i = 0; i < d.tri.Length && independent; i += block)
                {
                    int start = i / block * stride;
                    for (int j = 0; j < block; j++)
                    {
                        int at = d.tri[i + j];
                        if (at < start || at >= start + stride) { independent = false; break; }
                    }
                }
                if (!independent) continue;
                d.stride = stride;
                d.block = block;
                break;
            }
            return d;
        }

        private void Analyse()
        {
            var cache = new Dictionary<Mesh, Data>();
            var data = new Data[sources.Count];
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            for (int i = 0; i < sources.Count; i++)
            {
                var p = sources[i].part;
                if (!cache.TryGetValue(p.mesh, out var d))
                    cache[p.mesh] = d = Read(p.mesh);
                data[i] = d;
                x0 = Math.Min(x0, p.minX); z0 = Math.Min(z0, p.minZ + shiftZ);
                x1 = Math.Max(x1, p.maxX); z1 = Math.Max(z1, p.maxZ + shiftZ);
                if (!d.readable) continue;
                foreach (var v in d.v) { x0 = Math.Min(x0, v.x); x1 = Math.Max(x1, v.x); z0 = Math.Min(z0, v.z); z1 = Math.Max(z1, v.z); }
            }
            groups = new List<Group>();
            if (sources.Count == 0) { sources = null; return; }
            int ox = Mathf.FloorToInt(x0 - Margin) - 1, oz = Mathf.FloorToInt(z0 - Margin) - 1;
            int w = Mathf.CeilToInt(x1 + Margin) - ox + 2, h = Mathf.CeilToInt(z1 + Margin) - oz + 2;
            var cover = new Dictionary<int, int[]>();
            var latest = new Dictionary<(Material, int, int), int>();
            for (int i = 0; i < sources.Count; i++)
            {
                var s = sources[i];
                var d = data[i];
                Material mat = s.receiver ? s.part.shadowReceiver : s.part.mat;
                int queue = mat.renderQueue;
                if (!s.receiver && blockedQueues.Contains(queue)) throw new InvalidOperationException("queue " + queue + " shared with ground");
                int[] grid = null;
                if (!s.receiver && !cover.TryGetValue(queue, out grid))
                {
                    grid = new int[w * h];
                    Array.Fill(grid, -1);
                    cover[queue] = grid;
                }
                var key = (mat, s.part.layer, d.readable ? d.sig : -1 - i);
                int count = d.readable && d.stride != 0 ? d.v.Length / d.stride : 1;
                int vertsPer = d.readable && d.stride != 0 ? d.stride : d.readable ? d.v.Length : 0;
                for (int b = 0; b < count; b++)
                {
                    float ax0, az0, ax1, az1;
                    if (!d.readable) { ax0 = s.part.minX; ax1 = s.part.maxX; az0 = s.part.minZ + shiftZ; az1 = s.part.maxZ + shiftZ; }
                    else
                    {
                        int first = d.stride != 0 ? b * d.stride : 0;
                        ax0 = az0 = float.MaxValue; ax1 = az1 = float.MinValue;
                        for (int k = first; k < first + vertsPer; k++)
                        {
                            var v = d.v[k];
                            if (v.x < ax0) ax0 = v.x; if (v.x > ax1) ax1 = v.x;
                            if (v.z < az0) az0 = v.z; if (v.z > az1) az1 = v.z;
                        }
                    }
                    int cx0 = Mathf.FloorToInt(ax0 - Margin) - ox, cx1 = Mathf.FloorToInt(ax1 + Margin) - ox;
                    int cz0 = Mathf.FloorToInt(az0 - Margin) - oz, cz1 = Mathf.FloorToInt(az1 + Margin) - oz;
                    int target = -1;
                    if (d.readable && latest.TryGetValue(key, out int gi) && groups[gi].vertices + vertsPer <= MaxGroup)
                    {
                        target = gi;
                        if (grid != null)
                            for (int z = cz0; z <= cz1 && target >= 0; z++)
                                for (int x = cx0, row = z * w; x <= cx1; x++)
                                    if (grid[row + x] > gi) { target = -1; break; }
                    }
                    if (target < 0)
                    {
                        target = groups.Count;
                        groups.Add(new Group { mat = mat, layer = s.part.layer, sig = d.sig, receiver = s.receiver, sealedGroup = !d.readable });
                        if (d.readable) latest[key] = target;
                    }
                    if (grid != null)
                        for (int z = cz0; z <= cz1; z++)
                            for (int x = cx0, row = z * w; x <= cx1; x++)
                                if (grid[row + x] < target) grid[row + x] = target;
                    var g = groups[target];
                    g.items.Add((d, s.part.mesh, d.stride != 0 ? b : -1));
                    g.vertices += vertsPer;
                    g.minX = Math.Min(g.minX, ax0 - Margin); g.maxX = Math.Max(g.maxX, ax1 + Margin);
                    g.minZ = Math.Min(g.minZ, az0 - Margin - shiftZ); g.maxZ = Math.Max(g.maxZ, az1 + Margin - shiftZ);
                    if (!g.hasBounds) { g.meshBounds = s.part.mesh.bounds; g.hasBounds = true; }
                    else g.meshBounds.Encapsulate(s.part.mesh.bounds);
                }
            }
            sources = null;
        }

        private static Mesh Merge(Group g)
        {
            int n = g.vertices;
            var v = new List<Vector3>(n);
            var nor = (g.sig & 1) != 0 ? new List<Vector3>(n) : null;
            var uv = (g.sig & 2) != 0 ? new List<Vector4>(n) : null;
            var uv2 = (g.sig & 4) != 0 ? new List<Vector4>(n) : null;
            var col = (g.sig & 8) != 0 ? new List<Color32>(n) : null;
            var tri = new List<int>(n * 2);
            foreach (var (d, _, b) in g.items)
            {
                int first = b < 0 ? 0 : b * d.stride, count = b < 0 ? d.v.Length : d.stride;
                int offset = v.Count - first;
                for (int k = first; k < first + count; k++)
                {
                    v.Add(d.v[k]);
                    nor?.Add(d.n[k]);
                    uv?.Add(d.uv[k]);
                    uv2?.Add(d.uv2[k]);
                    col?.Add(d.col[k]);
                }
                if (b < 0) foreach (int i in d.tri) tri.Add(i + offset);
                else for (int j = b * d.block, e = j + d.block; j < e; j++) tri.Add(d.tri[j] + offset);
            }
            var mesh = new Mesh { name = "BTB_Ordered" };
            try
            {
                mesh.SetVertices(v);
                if (nor != null) mesh.SetNormals(nor);
                if (uv != null) mesh.SetUVs(0, uv);
                if (uv2 != null) mesh.SetUVs(1, uv2);
                if (col != null) mesh.SetColors(col);
                mesh.SetTriangles(tri, 0);
                mesh.bounds = g.meshBounds;
                return mesh;
            }
            catch { UnityEngine.Object.Destroy(mesh); throw; }
        }

        public int Draw(MeshSubmissions submissions, in Matrix4x4 matrix, bool receivers, float x0, float z0, float x1, float z1, StaticDrawCache recorder = null)
        {
            int draws = 0;
            bool rec = recorder != null && recorder.Recording;
            foreach (var g in groups)
            {
                if (g.receiver && !receivers) continue;
                if (g.maxX < x0 || g.minX > x1 || g.maxZ < z0 || g.minZ > z1) continue;
                if (rec) recorder.DrawAndRecord(g.draw, matrix, g.mat, g.layer, g.receiver);
                else submissions.Draw(g.draw, matrix, g.mat, g.layer);
                draws++;
                if (g.receiver) BtbStats.shadowReceiverDraws++;
            }
            return draws;
        }

        public void Release()
        {
            if (groups != null)
                foreach (var g in groups)
                    if (g.owned && g.draw != null) UnityEngine.Object.Destroy(g.draw);
            groups = null;
            sources = null;
            failed = true;
        }
    }
}
