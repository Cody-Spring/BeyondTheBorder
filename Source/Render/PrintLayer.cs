using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public struct DrawPart
    {
        public Mesh mesh;
        public Material mat;
        public Material shadowReceiver;
        public int layer;
        public float minX, minZ, maxX, maxZ;
    }

    internal struct PlantQuad
    {
        public int matIndex;
        public Vector3 v0, v1, v2, v3;
        public Vector3 uv0, uv1, uv2, uv3;
        public Color32 c0, c1, c2, c3;
    }

    public class PrintLayer : MapDrawLayer
    {
        public PrintLayer(Map map) : this(map, 0f) { }
        public PrintLayer(Map map, float shiftZ) : base(map) { this.shiftZ = shiftZ; }
        public override bool Visible => false;

        public readonly float shiftZ;

        public override void Regenerate() { }

        public void Harvest(List<DrawPart> into, int layerOverride = -1) => Harvest(into, layerOverride, null);

        private Dictionary<Material, LayerSubMesh> pool;
        public bool recycle;

        internal sealed class Prefix
        {
            private readonly Material material;
            private readonly int layer;
            private readonly Vector3[] vertices, uv, uv2, normals, pollution;
            private readonly Color32[] colors;
            private readonly int[] indices;

            internal Prefix(LayerSubMesh sm)
            {
                material = sm.material;
                layer = sm.renderLayer;
                vertices = sm.verts.ToArray();
                uv = sm.uvs.ToArray();
                uv2 = sm.uvsChannelTwo.ToArray();
                colors = sm.colors.ToArray();
                normals = sm.normals.ToArray();
                pollution = sm.pollution.ToArray();
                indices = sm.tris.ToArray();
            }

            internal void Restore(PrintLayer printer)
            {
                var sm = printer.GetSubMesh(material);
                sm.renderLayer = layer;
                sm.verts.AddRange(vertices);
                sm.uvs.AddRange(uv);
                sm.uvsChannelTwo.AddRange(uv2);
                sm.colors.AddRange(colors);
                sm.normals.AddRange(normals);
                sm.pollution.AddRange(pollution);
                sm.tris.AddRange(indices);
            }
        }

        internal List<Prefix> SavePrefix()
        {
            var prefix = new List<Prefix>(subMeshes.Count);
            foreach (var sm in subMeshes)
                if (sm.verts.Count > 0) prefix.Add(new Prefix(sm));
            return prefix;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        internal void MarkSubMeshCounts(List<int> marks)
        {
            marks.Clear();
            for (int i = 0; i < subMeshes.Count; i++)
                marks.Add(subMeshes[i].verts.Count);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        internal bool TryCaptureQuadsSince(List<int> marks, List<Material> matPalette, Dictionary<Material, int> matMap, List<PlantQuad> dest, List<int> destVert = null)
        {
            dest.Clear();
            destVert?.Clear();
            for (int i = 0; i < subMeshes.Count; i++)
            {
                LayerSubMesh sm = subMeshes[i];
                int prevV = i < marks.Count ? marks[i] : 0;
                int curV = sm.verts.Count;
                if (curV == prevV) continue;
                int dv = curV - prevV;
                if ((dv & 3) != 0) return false;
                int quads = dv >> 2;
                if (sm.normals.Count != 0 || sm.uvsChannelTwo.Count != 0 || sm.pollution.Count != 0) return false;
                if (sm.uvs.Count != curV || sm.colors.Count != curV) return false;
                int prevT = (prevV >> 2) * 6;
                if (sm.tris.Count != prevT + quads * 6) return false;
                for (int q = 0; q < quads; q++)
                {
                    int vi = prevV + (q << 2);
                    int ti = prevT + q * 6;
                    if (sm.tris[ti] != vi || sm.tris[ti + 1] != vi + 1 || sm.tris[ti + 2] != vi + 2 ||
                        sm.tris[ti + 3] != vi || sm.tris[ti + 4] != vi + 2 || sm.tris[ti + 5] != vi + 3)
                        return false;
                }
                Material mat = sm.material;
                if (mat == null) return false;
                if (!matMap.TryGetValue(mat, out int matIdx))
                {
                    matIdx = matPalette.Count;
                    matPalette.Add(mat);
                    matMap[mat] = matIdx;
                }
                for (int q = 0; q < quads; q++)
                {
                    int vi = prevV + (q << 2);
                    dest.Add(new PlantQuad
                    {
                        matIndex = matIdx,
                        v0 = sm.verts[vi], v1 = sm.verts[vi + 1], v2 = sm.verts[vi + 2], v3 = sm.verts[vi + 3],
                        uv0 = sm.uvs[vi], uv1 = sm.uvs[vi + 1], uv2 = sm.uvs[vi + 2], uv3 = sm.uvs[vi + 3],
                        c0 = sm.colors[vi], c1 = sm.colors[vi + 1], c2 = sm.colors[vi + 2], c3 = sm.colors[vi + 3],
                    });
                    destVert?.Add(vi);
                }
            }
            return true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        internal static void AppendQuad(LayerSubMesh sm, in PlantQuad q)
        {
            int n = sm.verts.Count;
            sm.verts.Add(q.v0); sm.verts.Add(q.v1); sm.verts.Add(q.v2); sm.verts.Add(q.v3);
            sm.uvs.Add(q.uv0); sm.uvs.Add(q.uv1); sm.uvs.Add(q.uv2); sm.uvs.Add(q.uv3);
            sm.colors.Add(q.c0); sm.colors.Add(q.c1); sm.colors.Add(q.c2); sm.colors.Add(q.c3);
            sm.tris.Add(n); sm.tris.Add(n + 1); sm.tris.Add(n + 2);
            sm.tris.Add(n); sm.tris.Add(n + 2); sm.tris.Add(n + 3);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        internal void Discard()
        {
            pool ??= new Dictionary<Material, LayerSubMesh>();
            for (int i = 0; i < subMeshes.Count; i++)
            {
                LayerSubMesh sm = subMeshes[i];
                sm.Clear(MeshParts.All);
                sm.renderLayer = 0;
                if (sm.material == null) { Object.Destroy(sm.mesh); continue; }
                if (pool.TryGetValue(sm.material, out LayerSubMesh old) && old != sm) Object.Destroy(old.mesh);
                pool[sm.material] = sm;
            }
            subMeshes.Clear();
        }

        internal LayerSubMesh Buffered(Material material)
        {
            if (pool != null && pool.Remove(material, out LayerSubMesh buffer))
            {
                for (int i = 0; i < subMeshes.Count; i++)
                    if (subMeshes[i].material == material)
                    {
                        Object.Destroy(buffer.mesh);
                        return subMeshes[i];
                    }
                subMeshes.Add(buffer);
                return buffer;
            }
            return GetSubMesh(material);
        }

        public void Seed(List<Material> materials) => Seed(subMeshes, pool, materials);

        public void Harvest(List<DrawPart> into, int layerOverride, List<Material> used)
        {
            if (!recycle) { used?.Clear(); Harvest(subMeshes, into, layerOverride, shiftZ); return; }
            Recycle(subMeshes, into, layerOverride, shiftZ, pool ??= new Dictionary<Material, LayerSubMesh>(), used);
        }

        public static void Seed(List<LayerSubMesh> subMeshes, Dictionary<Material, LayerSubMesh> pool, List<Material> materials)
        {
            if (materials == null || pool == null) return;
            foreach (Material m in materials)
            {
                if (m == null || !pool.TryGetValue(m, out LayerSubMesh sm)) continue;
                pool.Remove(m);
                subMeshes.Add(sm);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public static void Recycle(List<LayerSubMesh> subMeshes, List<DrawPart> into, int layerOverride, float shiftZ,
            Dictionary<Material, LayerSubMesh> pool, List<Material> used)
        {
            used?.Clear();
            for (int i = 0; i < subMeshes.Count; i++)
            {
                LayerSubMesh sm = subMeshes[i];
                bool empty = sm.verts.Count == 0 || sm.tris.Count == 0;
                if (!empty)
                {
                    Harvest(sm, into, layerOverride, shiftZ);
                    used?.Add(sm.material);
                    sm.mesh = new Mesh();
                }
                sm.Clear(MeshParts.All);
                sm.renderLayer = 0;
                if (sm.material == null) { Object.Destroy(sm.mesh); continue; }
                if (pool.TryGetValue(sm.material, out LayerSubMesh old) && old != sm) Object.Destroy(old.mesh);
                pool[sm.material] = sm;
            }
            subMeshes.Clear();
        }

        public static void ReleasePool(Dictionary<Material, LayerSubMesh> pool)
        {
            if (pool == null) return;
            foreach (LayerSubMesh sm in pool.Values) Object.Destroy(sm.mesh);
            pool.Clear();
        }

        public void ReleasePool()
        {
            ReleasePool(pool);
            pool = null;
            foreach (LayerSubMesh sm in subMeshes) Object.Destroy(sm.mesh);
            subMeshes.Clear();
        }

        public static void Harvest(List<LayerSubMesh> subMeshes, List<DrawPart> into, int layerOverride = -1, float shiftZ = 0f)
        {
            for (int i = 0; i < subMeshes.Count; i++)
            {
                LayerSubMesh sm = subMeshes[i];
                if (sm.verts.Count == 0 || sm.tris.Count == 0)
                {
                    Object.Destroy(sm.mesh);
                    continue;
                }
                Harvest(sm, into, layerOverride, shiftZ);
            }
            subMeshes.Clear();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private static void Harvest(LayerSubMesh sm, List<DrawPart> into, int layerOverride, float shiftZ)
        {
            {
                float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
                float minY = float.MaxValue, maxY = float.MinValue;
                List<Vector3> v = sm.verts;
                for (int k = 0; k < v.Count; k++)
                {
                    Vector3 p = v[k];
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.z < minZ) minZ = p.z;
                    if (p.z > maxZ) maxZ = p.z;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }
                if (shiftZ != 0f)
                    for (int k = 0; k < v.Count; k++) { Vector3 p = v[k]; p.z += shiftZ; v[k] = p; }
                if (v.Count > 65535) sm.mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                sm.FinalizeMesh(MeshParts.All);
                var b = new Bounds();
                b.SetMinMax(new Vector3(minX, minY - 1f, minZ + shiftZ), new Vector3(maxX, maxY + 1f, maxZ + shiftZ));
                sm.mesh.bounds = b;
                into.Add(new DrawPart
                {
                    mesh = sm.mesh,
                    mat = sm.material,
                    layer = layerOverride >= 0 ? layerOverride : sm.renderLayer,
                    minX = minX, minZ = minZ, maxX = maxX, maxZ = maxZ,
                });
            }
        }

        public static void Destroy(List<DrawPart> parts)
        {
            if (parts == null) return;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].mesh != null) Object.Destroy(parts[i].mesh);
            parts.Clear();
        }
    }
}
