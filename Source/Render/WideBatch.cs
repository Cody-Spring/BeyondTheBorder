using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal sealed class BatchViews
    {
        private WideBatch whole, partial, distant;
        private bool reduced;
        public WideBatch Select(bool full, WideBatch.Detail detail, Func<IEnumerable<DrawPart>> source)
        {
            if (!full) return Current(ref partial, source, true, WideBatch.Detail.Exact);
            if (detail != WideBatch.Detail.Exact)
                reduced = Find.CameraDriver.ZoomRootSize >= Screen.height * (reduced ? 0.24f : 0.26f);
            if (reduced)
                return Current(ref distant, source, false, detail);
            return Current(ref whole, source, false, WideBatch.Detail.Exact);
        }

        private static WideBatch Current(ref WideBatch slot, Func<IEnumerable<DrawPart>> source,
            bool regional, WideBatch.Detail detail)
        {
            if (slot == null || slot.Stale) slot = new WideBatch(source(), regional, detail, slot);
            return slot;
        }

        public void Invalidate()
        {
            whole?.Invalidate();
            partial?.Invalidate();
            distant?.Invalidate();
        }

        public void Release()
        {
            whole?.Release();
            partial?.Release();
            distant?.Release();
        }
    }

    internal sealed class WideBatch
    {
        private const int MaxVertices = 100000;
        private const int MaxGroup = 32000;
        private readonly bool regional;
        public enum Detail { Exact, Sprites, Water }
        private readonly Detail detail;
        public static bool Partial(float z0, float z1) => z1 - z0 >= 160 &&
            (ExteriorRenderer.debugSkip & ExteriorRenderer.SkipWideBatch) == 0;
        private readonly List<DrawPart> owned = new();
        private readonly List<DrawPart> ready = new();
        private List<List<DrawPart>> groups;
        private DrawPart[] merged;
        private int pendingMerges;
        private int cursor;
        private WideBatch previous;
        private readonly List<List<DrawPart>> inputs = new();
        private readonly List<long> inputEdits = new();
        private Dictionary<(Material, Material, int), List<int>> inputIndex;

        private sealed class KeyComparer : IEqualityComparer<(Material, Material, int, int, int)>, IEqualityComparer<(Material, Material, int)>
        {
            public static readonly KeyComparer Instance = new();
            public bool Equals((Material, Material, int, int, int) a, (Material, Material, int, int, int) b) =>
                ReferenceEquals(a.Item1, b.Item1) && ReferenceEquals(a.Item2, b.Item2) && a.Item3 == b.Item3 && a.Item4 == b.Item4 && a.Item5 == b.Item5;
            public int GetHashCode((Material, Material, int, int, int) k) =>
                ((RuntimeHelpers.GetHashCode(k.Item1) * 31 + (k.Item2 == null ? 0 : RuntimeHelpers.GetHashCode(k.Item2))) * 31 + k.Item3) * 31 + k.Item4 * 7919 + k.Item5;
            public bool Equals((Material, Material, int) a, (Material, Material, int) b) =>
                ReferenceEquals(a.Item1, b.Item1) && ReferenceEquals(a.Item2, b.Item2) && a.Item3 == b.Item3;
            public int GetHashCode((Material, Material, int) k) =>
                (RuntimeHelpers.GetHashCode(k.Item1) * 31 + (k.Item2 == null ? 0 : RuntimeHelpers.GetHashCode(k.Item2))) * 31 + k.Item3;
        }

        private static readonly ConditionalWeakTable<Mesh, StrongBox<int>> edits = new();
        public static void MarkEdited(Mesh mesh)
        {
            if (mesh != null) edits.GetOrCreateValue(mesh).Value++;
        }
        private static long EditSum(List<DrawPart> parts)
        {
            long sum = 0;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].mesh != null && edits.TryGetValue(parts[i].mesh, out var box)) sum += box.Value;
            return sum;
        }
        public bool Stale { get; private set; }

        public void Invalidate()
        {
            if (Stale) return;
            Stale = true;
            replayCache?.Invalidate();
            previous?.Release();
            previous = null;
            groups = null;
            ready.Clear();
            selected = null;
            merged = null;
            pendingMerges = 0;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void EnsureInputIndex()
        {
            if (inputIndex != null) return;
            inputIndex = new Dictionary<(Material, Material, int), List<int>>(KeyComparer.Instance);
            for (int i = 0; i < inputs.Count; i++)
            {
                if (owned[i].mesh == null) continue;
                var old = inputs[i];
                var key = (old[0].mat, old[0].shadowReceiver, old[0].layer);
                if (!inputIndex.TryGetValue(key, out var list))
                {
                    list = new List<int>(4);
                    inputIndex[key] = list;
                }
                list.Add(i);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private DrawPart Take(List<DrawPart> parts)
        {
            if (inputs.Count == 0) return default;
            EnsureInputIndex();
            var key = (parts[0].mat, parts[0].shadowReceiver, parts[0].layer);
            if (!inputIndex.TryGetValue(key, out var candidates)) return default;
            for (int k = 0; k < candidates.Count; k++)
            {
                int i = candidates[k];
                var old = inputs[i];
                if (old.Count != parts.Count) continue;
                int j = 0;
                while (j < old.Count && ReferenceEquals(old[j].mesh, parts[j].mesh)) j++;
                if (j != old.Count || EditSum(parts) != inputEdits[i]) continue;
                var result = owned[i];
                owned[i] = default;
                int last = candidates.Count - 1;
                if (k != last) candidates[k] = candidates[last];
                candidates.RemoveAt(last);
                return result;
            }
            return default;
        }
        private int[] selected;
        private bool disabled;
        internal StaticDrawCache replayCache;
        public bool Complete => groups == null;
        public bool CanDraw => !disabled && !Stale;

        public static bool Covers(Snapshot s, float x0, float z0, float x1, float z1) =>
            (ExteriorRenderer.debugSkip & ExteriorRenderer.SkipWideBatch) == 0 &&
            x0 <= -s.widthX && z0 <= -s.widthZ && x1 >= s.sizeX + s.widthX && z1 >= s.sizeZ + s.widthZ;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public WideBatch(IEnumerable<DrawPart> source, bool regional = false, Detail detail = Detail.Exact, WideBatch previous = null, bool denseCoverage = false)
        {
            int groupLimit = denseCoverage ? 64000 : MaxGroup;
            this.previous = previous;
            this.regional = regional;
            this.detail = detail;
            var byState = new Dictionary<(Material, Material, int, int, int), int>(KeyComparer.Instance);
            groups = new();
            var groupVerts = new List<int>();
            foreach (var p in source)
            {
                int x = regional ? Mathf.FloorToInt((p.minX + p.maxX + 128f) / 320f) : 0;
                int z = regional ? Mathf.FloorToInt((p.minZ + p.maxZ + 128f) / 320f) : 0;
                var key = (p.mat, p.shadowReceiver, p.layer, x, z);
                int vertices = p.mesh.vertexCount;
                if (!byState.TryGetValue(key, out int gi) || groupVerts[gi] + vertices > groupLimit)
                {
                    gi = groups.Count;
                    groups.Add(new List<DrawPart>());
                    groupVerts.Add(0);
                    byState[key] = gi;
                }
                groups[gi].Add(p);
                groupVerts[gi] += vertices;
            }

            selected = new int[groups.Count];
            var rank = new List<(float cost, int index)>();
            for (int i = 0; i < groups.Count; i++)
            {
                var parts = groups[i];
                if (parts.Count < 2) continue;
                int vertices = groupVerts[i];
                if (vertices > groupLimit) continue;
                int saved = (parts.Count - 1) * (parts[0].shadowReceiver == null ? 1 : 2);
                rank.Add(((float)vertices / saved, i));
                selected[i] = vertices;
            }
            rank.Sort();
            int remaining = denseCoverage ? 3 * MaxVertices : MaxVertices;
            foreach (var entry in rank)
            {
                int i = entry.index;
                if (selected[i] > remaining) selected[i] = 0;
                else remaining -= selected[i];
            }
            merged = new DrawPart[groups.Count];
            if (previous != null)
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    if (selected[i] == 0) continue;
                    var reused = previous.Take(groups[i]);
                    if (reused.mesh != null)
                    {
                        merged[i] = reused;
                        owned.Add(reused);
                        inputs.Add(groups[i]);
                        inputEdits.Add(EditSum(groups[i]));
                        selected[i] = 0;
                    }
                }
                previous.Release();
                this.previous = null;
            }
            for (int i = 0; i < selected.Length; i++)
                if (selected[i] > 0) pendingMerges++;
            RebuildReady();
            if (pendingMerges == 0)
            {
                groups = null;
                selected = null;
                merged = null;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void RebuildReady()
        {
            ready.Clear();
            if (groups == null) return;
            for (int i = 0; i < groups.Count; i++)
            {
                if (merged != null && merged[i].mesh != null) ready.Add(merged[i]);
                else ready.AddRange(groups[i]);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public void Step()
        {
            if (groups == null) return;
            try
            {
                while (cursor < groups.Count)
                {
                    int i = cursor++;
                    int count = selected[i];
                    if (count == 0) continue;
                    var m = Merge(groups[i], count);
                    BtbStats.wideMerges++;
                    if (m.mesh != null)
                    {
                        merged[i] = m;
                        owned.Add(m);
                        inputs.Add(groups[i]);
                        inputEdits.Add(EditSum(groups[i]));
                    }
                    selected[i] = 0;
                    pendingMerges--;
                    RebuildReady();
                    replayCache?.Invalidate();
                    if (pendingMerges > 0) return;
                    break;
                }
            }
            catch (Exception e)
            {
                Release();
                disabled = true;
                BtbLog.WarnOnce("Exterior batching failed. Using original meshes.", e);
                return;
            }
            previous?.Release();
            previous = null;
            selected = null;
            merged = null;
            groups = null;
        }

        public bool Usable => Complete && !disabled && !Stale;

        private static readonly List<Vector3> sV = new(), sN = new(), sPos = new();
        private static readonly List<Vector4> sUv = new(), sUv2 = new(), sTex = new();
        private static readonly List<Color32> sCol = new(), sTint = new();
        private static readonly List<int> sTri = new(), sIndices = new();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private DrawPart Merge(List<DrawPart> parts, int count)
        {
            var v = sV; v.Clear(); if (v.Capacity < count) v.Capacity = count;
            var n = sN; n.Clear();
            var uv = sUv; uv.Clear();
            var uv2 = sUv2; uv2.Clear();
            var col = sCol; col.Clear();
            var tri = sTri; tri.Clear();
            var pos = sPos; pos.Clear();
            var tex = sTex; tex.Clear();
            var tint = sTint; tint.Clear();
            var indices = sIndices; indices.Clear();
            foreach (var p in parts)
            {
                Mesh src = p.mesh;
                if (src.subMeshCount != 1 || !src.isReadable) return default;
                int offset = v.Count;
                src.GetVertices(pos); v.AddRange(pos);
                src.GetNormals(pos); n.AddRange(pos);
                src.GetUVs(0, tex); uv.AddRange(tex);
                src.GetUVs(1, tex); uv2.AddRange(tex);
                src.GetColors(tint); col.AddRange(tint);
                src.GetTriangles(indices, 0);
                int stride = p.mat == MatBases.SunShadowFade ? ExteriorRenderer.ShadowStride : 4;
                int block = stride == ExteriorRenderer.ShadowStride ? 24 : 6;
                if (detail == Detail.Sprites && src.vertexCount % stride == 0 &&
                    indices.Count == src.vertexCount / stride * block)
                {
                    for (int i = 0; i < indices.Count; i += block)
                    {
                        int start = offset + i / block * stride;
                        var bounds2 = new Bounds(v[start], Vector3.zero);
                        bool independent = true;
                        for (int j = 0; j < block; j++)
                        {
                            int at = offset + indices[i + j];
                            if (at < start || at >= start + stride) independent = false;
                            bounds2.Encapsulate(v[at]);
                        }
                        if (independent && bounds2.size.x < 0.4f && bounds2.size.z < 0.4f &&
                            (stride == 4 || (tint.Count == src.vertexCount && tint[start - offset + 4].a < 40))) continue;
                        for (int j = 0; j < block; j++) tri.Add(offset + indices[i + j]);
                    }
                }
                else if (detail == Detail.Water && tint.Count == src.vertexCount)
                {
                    for (int i = 0; i < indices.Count; i += 3)
                    {
                        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                        if ((tint[a].a | tint[b].a | tint[c].a) <= 1) continue;
                        tri.Add(offset + a); tri.Add(offset + b); tri.Add(offset + c);
                    }
                }
                else foreach (int index in indices) tri.Add(offset + index);
            }
            if (v.Count != count || (n.Count != 0 && n.Count != count) ||
                (uv.Count != 0 && uv.Count != count) || (uv2.Count != 0 && uv2.Count != count) ||
                (col.Count != 0 && col.Count != count)) return default;
            var mesh = new Mesh { name = "BTB_Wide" };
            try
            {
                mesh.SetVertices(v);
                if (n.Count != 0) mesh.SetNormals(n);
                if (uv.Count != 0) mesh.SetUVs(0, uv);
                if (uv2.Count != 0) mesh.SetUVs(1, uv2);
                if (col.Count != 0) mesh.SetColors(col);
                mesh.SetTriangles(tri, 0);
                Bounds bounds = parts[0].mesh.bounds;
                foreach (var p in parts) bounds.Encapsulate(p.mesh.bounds);
                mesh.bounds = bounds;
                var result = parts[0];
                result.mesh = mesh;
                foreach (var part in parts)
                {
                    result.minX = Math.Min(result.minX, part.minX);
                    result.minZ = Math.Min(result.minZ, part.minZ);
                    result.maxX = Math.Max(result.maxX, part.maxX);
                    result.maxZ = Math.Max(result.maxZ, part.maxZ);
                }
                return result;
            }
            catch { UnityEngine.Object.Destroy(mesh); throw; }
            finally
            {
                v.Clear(); n.Clear(); uv.Clear(); uv2.Clear(); col.Clear();
                tri.Clear(); pos.Clear(); tex.Clear(); tint.Clear(); indices.Clear();
            }
        }

        public int Draw(in Matrix4x4 matrix, bool receivers, float x0 = 0, float z0 = 0, float x1 = 0, float z1 = 0, StaticDrawCache recorder = null)
        {
            if (recorder == null)
            {
                if (Usable && (ExteriorRenderer.debugSkip & ExteriorRenderer.SkipCommandReplay) == 0)
                {
                    var key = new StaticDrawCache.CacheKey
                    {
                        transform = Matrix4x4.ToNumerics(matrix),
                        receivers = receivers,
                        fMinX = regional ? x0 : 0f,
                        fMinZ = regional ? z0 : 0f,
                        fMaxX = regional ? x1 : 0f,
                        fMaxZ = regional ? z1 : 0f,
                    };
                    replayCache ??= new StaticDrawCache();
                    if (replayCache.TryReplay(in key, 0, 0, out int replayed)) return replayed;
                    replayCache.BeginRecordIfStationary(in key);
                    bool started = replayCache.Recording;
                    int count = DrawReady(in matrix, receivers, x0, z0, x1, z1, started ? replayCache : null);
                    if (started) replayCache.CommitRecord(in key);
                    return count;
                }
                replayCache?.Invalidate();
            }
            return DrawReady(in matrix, receivers, x0, z0, x1, z1, recorder);
        }

        internal int DrawReady(in Matrix4x4 matrix, bool receivers, float x0, float z0, float x1, float z1, StaticDrawCache recorder, Material cover = null, int coverLayer = 0)
        {
            int draws = 0;
            bool rec = recorder != null && recorder.Recording;
            foreach (var p in ready)
            {
                if (regional && (p.maxX < x0 || p.minX > x1 || p.maxZ < z0 || p.minZ > z1)) continue;
                var material = cover ?? p.mat;
                int layer = ReferenceEquals(cover, null) ? p.layer : coverLayer;
                if (rec)
                {
                    recorder.DrawAndRecord(p.mesh, matrix, material, layer, false);
                    rec = recorder.Recording;
                }
                else Graphics.DrawMesh(p.mesh, matrix, material, layer);
                draws++;
                if (!receivers || p.shadowReceiver == null) continue;
                if (rec)
                {
                    recorder.DrawAndRecord(p.mesh, matrix, p.shadowReceiver, p.layer, true);
                    rec = recorder.Recording;
                }
                else Graphics.DrawMesh(p.mesh, matrix, p.shadowReceiver, p.layer);
                BtbStats.shadowReceiverDraws++;
                draws++;
            }
            return draws;
        }

        public void Release()
        {
            replayCache?.Release();
            replayCache = null;
            previous?.Release();
            previous = null;
            inputs.Clear();
            inputEdits.Clear();
            inputIndex = null;
            PrintLayer.Destroy(owned);
            ready.Clear();
            selected = null;
            merged = null;
            pendingMerges = 0;
            groups = null;
        }
    }
}
