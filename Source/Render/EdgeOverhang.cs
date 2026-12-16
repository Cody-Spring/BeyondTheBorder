using HarmonyLib;
using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal class CaptureLayer : SectionLayer
    {
        public CaptureLayer(Section s) : base(s) { }
        public override bool Visible => false;
        public override void DrawLayer() { }
        public override void RefreshSubMeshBounds() { }
        public override void Regenerate() { }
    }

    public partial class ExteriorRenderer
    {
        private const int OverhangReach = 3;
        private const float OverhangRebuildInterval = 0.5f;
        private readonly List<DrawPart>[] overhang = { new List<DrawPart>(), new List<DrawPart>(), new List<DrawPart>(), new List<DrawPart>() };
        private readonly int[] overhangQuads = new int[4];
        private int overhangDirty = 15;
        private float overhangBuiltAt = -100f;
        private CaptureLayer capture;
        public static int lastOverhangQuads;

        private sealed class SegBucket
        {
            public Material mat;
            public readonly List<Vector3> verts = new();
            public readonly List<Vector3> uvs = new();
            public readonly List<Color32> colors = new();
        }

        private sealed class OverhangSeg
        {
            public bool dirty = true;
            public int quadCount;
            public readonly List<SegBucket> buckets = new();

            public void ClearData()
            {
                quadCount = 0;
                for (int i = 0; i < buckets.Count; i++)
                {
                    buckets[i].verts.Clear();
                    buckets[i].uvs.Clear();
                    buckets[i].colors.Clear();
                }
            }

            public SegBucket GetBucket(Material m)
            {
                for (int i = 0; i < buckets.Count; i++)
                    if (ReferenceEquals(buckets[i].mat, m)) return buckets[i];
                var b = new SegBucket { mat = m };
                buckets.Add(b);
                return b;
            }

            public bool EqualsContent(OverhangSeg other)
            {
                if (quadCount != other.quadCount) return false;
                int nonEmptyA = 0, nonEmptyB = 0;
                for (int i = 0; i < buckets.Count; i++) if (buckets[i].verts.Count != 0) nonEmptyA++;
                for (int i = 0; i < other.buckets.Count; i++) if (other.buckets[i].verts.Count != 0) nonEmptyB++;
                if (nonEmptyA != nonEmptyB) return false;
                for (int i = 0; i < buckets.Count; i++)
                {
                    SegBucket a = buckets[i];
                    if (a.verts.Count == 0) continue;
                    SegBucket b = null;
                    for (int j = 0; j < other.buckets.Count; j++)
                        if (ReferenceEquals(other.buckets[j].mat, a.mat) && other.buckets[j].verts.Count != 0) { b = other.buckets[j]; break; }
                    if (b == null || a.verts.Count != b.verts.Count || a.uvs.Count != b.uvs.Count || a.colors.Count != b.colors.Count) return false;
                    for (int k = 0; k < a.verts.Count; k++)
                        if (a.verts[k] != b.verts[k] || a.uvs[k] != b.uvs[k] || !ColorEq(a.colors[k], b.colors[k])) return false;
                }
                return true;
            }

            public void CopyFrom(OverhangSeg src)
            {
                ClearData();
                quadCount = src.quadCount;
                for (int i = 0; i < src.buckets.Count; i++)
                {
                    SegBucket sb = src.buckets[i];
                    if (sb.verts.Count == 0) continue;
                    SegBucket db = GetBucket(sb.mat);
                    db.verts.AddRange(sb.verts);
                    db.uvs.AddRange(sb.uvs);
                    db.colors.AddRange(sb.colors);
                }
            }

            private static bool ColorEq(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        private OverhangSeg[][] overhangSegs;
        private readonly bool[] stripBuilt = new bool[4];
        private bool overhangSectionMode;
        private OverhangSeg scratchSeg;

        public bool NearBandEdge(IntVec3 c)
        {
            if (!fr.banded || levelKinds != null) return false;
            int x = c.x, z = c.z - fr.originZ;
            if (x < 0 || z < 0 || x >= fr.sizeX || z >= fr.sizeZ) return false;
            return x < OverhangReach || z < OverhangReach || x >= fr.sizeX - OverhangReach || z >= fr.sizeZ - OverhangReach;
        }

        public void OverhangBand(out int originZ, out int sizeX, out int sizeZ, out int reach)
        {
            originZ = fr.originZ; sizeX = fr.sizeX; sizeZ = fr.sizeZ; reach = OverhangReach;
        }

        public void MarkOverhangStrips(int strips)
        {
            overhangDirty |= strips;
            if (overhangSegs == null) return;
            for (int s = 0; s < 4; s++)
            {
                if ((strips & (1 << s)) == 0) continue;
                OverhangSeg[] segs = overhangSegs[s];
                for (int k = 0; k < segs.Length; k++) segs[k].dirty = true;
            }
        }

        public void MarkOverhangSegment(int strip, int seg)
        {
            if ((uint)strip >= 4u) return;
            overhangDirty |= 1 << strip;
            if (overhangSegs == null) return;
            OverhangSeg[] segs = overhangSegs[strip];
            if ((uint)seg < (uint)segs.Length) segs[seg].dirty = true;
        }

        public void MarkOverhangDirty(IntVec3 c)
        {
            int x = c.x, z = c.z - fr.originZ;
            int strip = z < OverhangReach ? 0 : z >= fr.sizeZ - OverhangReach ? 1 : x < OverhangReach ? 2 : 3;
            int seg = strip < 2 ? x / Section.Size : c.z / Section.Size - (fr.originZ + OverhangReach) / Section.Size;
            MarkOverhangSegment(strip, seg);
        }

        private int DrawOverhang(float vMinX, float vMinZ, float vMaxX, float vMaxZ, in Matrix4x4 m)
        {
            if (!fr.banded || levelKinds != null || (debugSkip & SkipEdgeOverhang) != 0) return 0;
            bool sectionMode = (debugSkip & SkipSectionOverhang) == 0;
            if (sectionMode != overhangSectionMode && overhangSegs != null)
            {
                overhangSectionMode = sectionMode;
                MarkOverhangStrips(15);
            }
            if (overhangDirty != 0 && Time.realtimeSinceStartup - overhangBuiltAt > OverhangRebuildInterval) BuildOverhang();
            int draws = 0;
            for (int i = 0; i < overhang.Length; i++) draws += DrawList(overhang[i], vMinX, vMinZ, vMaxX, vMaxZ, m);
            return draws;
        }

        private void EnsureOverhangSegs()
        {
            if (overhangSegs != null) return;
            int sx = fr.sizeX, sz = fr.sizeZ;
            int countX = (sx + Section.Size - 1) / Section.Size;
            int minSecZ = (fr.originZ + OverhangReach) / Section.Size;
            int maxSecZ = (fr.originZ + sz - OverhangReach - 1) / Section.Size;
            int countZ = Math.Max(0, maxSecZ - minSecZ + 1);
            overhangSegs = new OverhangSeg[4][];
            for (int s = 0; s < 4; s++)
            {
                int len = s < 2 ? countX : countZ;
                overhangSegs[s] = new OverhangSeg[len];
                for (int k = 0; k < len; k++) overhangSegs[s][k] = new OverhangSeg();
            }
            overhangSectionMode = (debugSkip & SkipSectionOverhang) == 0;
        }

        private void BuildOverhang()
        {
            bool sectionMode = (debugSkip & SkipSectionOverhang) == 0;
            overhangSectionMode = sectionMode;
            int dirty = overhangDirty == 0 ? 15 : overhangDirty;
            overhangDirty = 0;
            overhangBuiltAt = Time.realtimeSinceStartup;
            if (!sectionMode)
            {
                for (int strip = 0; strip < overhang.Length; strip++)
                    if ((dirty & (1 << strip)) != 0)
                    {
                        BuildOverhangStrip(strip);
                        stripBuilt[strip] = false;
                    }
            }
            else
            {
                EnsureOverhangSegs();
                for (int strip = 0; strip < overhang.Length; strip++)
                    if ((dirty & (1 << strip)) != 0) BuildOverhangStripSegmented(strip);
            }
            lastOverhangQuads = 0;
            for (int i = 0; i < overhangQuads.Length; i++) lastOverhangQuads += overhangQuads[i];
        }

        private void BuildOverhangStripSegmented(int strip)
        {
            OverhangSeg[] segs = overhangSegs[strip];
            bool anyChanged = !stripBuilt[strip];
            int sx = fr.sizeX, sz = fr.sizeZ;
            int zStart = strip == 0 ? 0 : strip == 1 ? Math.Max(0, sz - OverhangReach) : OverhangReach;
            int zEnd = strip == 0 ? Math.Min(sz - 1, OverhangReach - 1) : strip == 1 ? sz - 1 : sz - OverhangReach - 1;
            int xStart = strip == 2 ? 0 : strip == 3 ? Math.Max(OverhangReach, sx - OverhangReach) : 0;
            int xEnd = strip == 2 ? Math.Min(sx - 1, OverhangReach - 1) : sx - 1;
            int minSecZ = (fr.originZ + OverhangReach) / Section.Size;

            try
            {
                capture ??= new CaptureLayer(map.mapDrawer.SectionAt(fr.Cell(0, 0)));
                scratchSeg ??= new OverhangSeg();
                for (int segIdx = 0; segIdx < segs.Length; segIdx++)
                {
                    OverhangSeg seg = segs[segIdx];
                    if (!seg.dirty) continue;
                    int segX0 = strip < 2 ? segIdx * Section.Size : xStart;
                    int segX1 = strip < 2 ? Math.Min(sx - 1, (segIdx + 1) * Section.Size - 1) : xEnd;
                    int segZ0 = strip < 2 ? zStart : Math.Max(zStart, (minSecZ + segIdx) * Section.Size - fr.originZ);
                    int segZ1 = strip < 2 ? zEnd : Math.Min(zEnd, (minSecZ + segIdx + 1) * Section.Size - 1 - fr.originZ);

                    scratchSeg.ClearData();
                    if (segX0 <= segX1 && segZ0 <= segZ1)
                    {
                        for (int z = segZ0; z <= segZ1; z++)
                        {
                            for (int x = segX0; x <= segX1; x++)
                            {
                                IntVec3 cell = fr.Cell(x, z);
                                if (map.fogGrid.IsFogged(cell)) continue;
                                Plant p = cell.GetPlant(map);
                                if (p == null || p.def.drawerType == DrawerType.RealtimeOnly) continue;
                                p.Print(capture);
                            }
                        }
                        float x0 = 0f, x1 = sx, z0 = fr.originZ, z1 = fr.originZ + sz;
                        foreach (LayerSubMesh sm in capture.subMeshes)
                        {
                            SegBucket dst = null;
                            ClipSubMesh(sm, x0, x1, z0, z1, m => dst ??= scratchSeg.GetBucket(m),
                                (b, q, ax, bx, az, bz, xa, xb, za, zb) =>
                                {
                                    if (Emit(sm, b.verts, b.uvs, b.colors, null, q, ax, bx, az, bz, xa, xb, za, zb))
                                        scratchSeg.quadCount++;
                                });
                            sm.Clear(MeshParts.All);
                        }
                    }

                    if (!seg.EqualsContent(scratchSeg))
                    {
                        seg.CopyFrom(scratchSeg);
                        anyChanged = true;
                    }
                    seg.dirty = false;
                }

                if (!anyChanged) return;
                List<DrawPart> parts = overhang[strip];
                PrintLayer.Destroy(parts);
                PrintLayer pl = printer ?? new PrintLayer(map, shiftZ);
                int totalQuads = 0;
                for (int segIdx = 0; segIdx < segs.Length; segIdx++)
                {
                    OverhangSeg seg = segs[segIdx];
                    totalQuads += seg.quadCount;
                    for (int b = 0; b < seg.buckets.Count; b++)
                    {
                        SegBucket sb = seg.buckets[b];
                        if (sb.verts.Count == 0) continue;
                        LayerSubMesh outSm = pl.GetSubMesh(sb.mat);
                        int baseV = outSm.verts.Count;
                        outSm.verts.AddRange(sb.verts);
                        outSm.uvs.AddRange(sb.uvs);
                        outSm.colors.AddRange(sb.colors);
                        for (int q = 0; q < sb.verts.Count; q += 4)
                        {
                            int n = baseV + q;
                            outSm.tris.Add(n); outSm.tris.Add(n + 1); outSm.tris.Add(n + 2);
                            outSm.tris.Add(n); outSm.tris.Add(n + 2); outSm.tris.Add(n + 3);
                        }
                    }
                }
                pl.Harvest(parts, baseLayer);
                Unraise(parts);
                overhangQuads[strip] = totalQuads;
                stripBuilt[strip] = true;
            }
            catch (System.Exception e)
            {
                PrintLayer.Destroy(overhang[strip]);
                overhangQuads[strip] = 0;
                stripBuilt[strip] = false;
                for (int k = 0; k < segs.Length; k++) segs[k].dirty = true;
                if (capture != null) foreach (LayerSubMesh sm in capture.subMeshes) sm.Clear(MeshParts.All);
                if (!loggedBuildError)
                {
                    loggedBuildError = true;
                    BtbLog.Warning($"Could not print map plants crossing the band edge. {e}");
                }
            }
        }

        private static void ClipSubMesh<T>(LayerSubMesh sm, float x0, float x1, float z0, float z1, Func<Material, T> getDst,
            Action<T, int, float, float, float, float, float, float, float, float> emit)
        {
            List<Vector3> v = sm.verts;
            bool quads = sm.material != null && v.Count % 4 == 0 && sm.tris.Count == v.Count / 4 * 6 && sm.uvs.Count == v.Count && sm.colors.Count == v.Count;
            if (!quads || sm.material == MatBases.SunShadowFade) return;
            T dst = default;
            bool hasDst = false;
            for (int q = 0; q < v.Count; q += 4)
            {
                float xa = v[q].x, xb = v[q + 2].x, za = v[q].z, zb = v[q + 1].z;
                if (xb <= xa || zb <= za) continue;
                if (xa >= x0 && xb <= x1 && za >= z0 && zb <= z1) continue;
                if (!hasDst) { dst = getDst(sm.material); hasDst = true; }
                if (zb > z1) emit(dst, q, xa, xb, Mathf.Max(za, z1), zb, xa, xb, za, zb);
                if (za < z0) emit(dst, q, xa, xb, za, Mathf.Min(zb, z0), xa, xb, za, zb);
                float ma = Mathf.Max(za, z0), mb = Mathf.Min(zb, z1);
                if (mb > ma)
                {
                    if (xa < x0) emit(dst, q, xa, Mathf.Min(xb, x0), ma, mb, xa, xb, za, zb);
                    if (xb > x1) emit(dst, q, Mathf.Max(xa, x1), xb, ma, mb, xa, xb, za, zb);
                }
            }
        }

        private void BuildOverhangStrip(int strip)
        {
            List<DrawPart> parts = overhang[strip];
            PrintLayer.Destroy(parts);
            lastOverhangQuads = 0;
            try
            {
                capture ??= new CaptureLayer(map.mapDrawer.SectionAt(fr.Cell(0, 0)));
                PrintLayer pl = printer ?? new PrintLayer(map, shiftZ);
                int sx = fr.sizeX, sz = fr.sizeZ;
                for (int z = 0; z < sz; z++)
                {
                    bool rowEdge = z < OverhangReach || z >= sz - OverhangReach;
                    for (int x = 0; x < sx; x++)
                    {
                        if (!rowEdge && x == OverhangReach) x = sx - OverhangReach;
                        int owner = z < OverhangReach ? 0 : z >= sz - OverhangReach ? 1 : x < OverhangReach ? 2 : 3;
                        if (owner != strip) continue;
                        IntVec3 cell = fr.Cell(x, z);
                        if (map.fogGrid.IsFogged(cell)) continue;
                        Plant p = cell.GetPlant(map);
                        if (p == null || p.def.drawerType == DrawerType.RealtimeOnly) continue;
                        p.Print(capture);
                    }
                }
                float x0 = 0f, x1 = sx, z0 = fr.originZ, z1 = fr.originZ + sz;
                foreach (LayerSubMesh sm in capture.subMeshes)
                {
                    ClipSubMesh(sm, x0, x1, z0, z1, m => pl.GetSubMesh(m),
                        (outSm, q, ax, bx, az, bz, xa, xb, za, zb) =>
                        {
                            if (Emit(sm, outSm.verts, outSm.uvs, outSm.colors, outSm.tris, q, ax, bx, az, bz, xa, xb, za, zb))
                                lastOverhangQuads++;
                        });
                    sm.Clear(MeshParts.All);
                }
                pl.Harvest(parts, baseLayer);
                Unraise(parts);
                overhangQuads[strip] = lastOverhangQuads;
            }
            catch (System.Exception e)
            {
                PrintLayer.Destroy(parts);
                overhangQuads[strip] = 0;
                if (capture != null) foreach (LayerSubMesh sm in capture.subMeshes) sm.Clear(MeshParts.All);
                if (!loggedBuildError)
                {
                    loggedBuildError = true;
                    BtbLog.Warning($"Could not print map plants crossing the band edge. {e}");
                }
            }
        }

        private bool Emit(LayerSubMesh from, List<Vector3> verts, List<Vector3> uvs, List<Color32> colors, List<int> tris,
            int q, float ax, float bx, float az, float bz, float xa, float xb, float za, float zb)
        {
            if (bx - ax < 0.001f || bz - az < 0.001f) return false;
            float s0 = (ax - xa) / (xb - xa), s1 = (bx - xa) / (xb - xa), t0 = (az - za) / (zb - za), t1 = (bz - za) / (zb - za);
            int n = verts.Count;
            Corner(from, verts, uvs, colors, q, s0, t0, ax, az);
            Corner(from, verts, uvs, colors, q, s0, t1, ax, bz);
            Corner(from, verts, uvs, colors, q, s1, t1, bx, bz);
            Corner(from, verts, uvs, colors, q, s1, t0, bx, az);
            if (tris != null)
            {
                tris.Add(n); tris.Add(n + 1); tris.Add(n + 2);
                tris.Add(n); tris.Add(n + 2); tris.Add(n + 3);
            }
            return true;
        }

        private void Corner(LayerSubMesh from, List<Vector3> verts, List<Vector3> uvs, List<Color32> colors, int q, float s, float t, float x, float z)
        {
            float w00 = (1f - s) * (1f - t), w01 = (1f - s) * t, w11 = s * t, w10 = s * (1f - t);
            List<Vector3> v = from.verts, uv = from.uvs;
            float y = v[q].y * w00 + v[q + 1].y * w01 + v[q + 2].y * w11 + v[q + 3].y * w10;
            verts.Add(new Vector3(x, y, z - fr.originZ));
            uvs.Add(uv[q] * w00 + uv[q + 1] * w01 + uv[q + 2] * w11 + uv[q + 3] * w10);
            Color32 c00 = from.colors[q], c01 = from.colors[q + 1], c11 = from.colors[q + 2], c10 = from.colors[q + 3];
            colors.Add(new Color32(
                (byte)Mathf.RoundToInt(c00.r * w00 + c01.r * w01 + c11.r * w11 + c10.r * w10),
                (byte)Mathf.RoundToInt(c00.g * w00 + c01.g * w01 + c11.g * w11 + c10.g * w10),
                (byte)Mathf.RoundToInt(c00.b * w00 + c01.b * w01 + c11.b * w11 + c10.b * w10),
                (byte)Mathf.RoundToInt(c00.a * w00 + c01.a * w01 + c11.a * w11 + c10.a * w10)));
        }

        private void DisposeOverhang()
        {
            foreach (var parts in overhang) PrintLayer.Destroy(parts);
            overhangSegs = null;
            scratchSeg = null;
        }
    }
}

namespace BeyondTheBorder
{
    public static class OverhangWatch
    {
        private struct Entry
        {
            public MapDrawer drawer;
            public ExteriorRenderer r;
            public int minX, maxX, minZ, maxZ;
            public int inMinX, inMaxX, inMinZ, inMaxZ;
            public int minSecZ;
        }
        private static Entry[] watched = new Entry[0];
        private static readonly ulong thingsFlag = MapMeshFlagDefOf.Things;

        public static void Add(Map map, ExteriorRenderer r)
        {
            r.OverhangBand(out int originZ, out int sx, out int sz, out int reach);
            var e = new Entry
            {
                drawer = map.mapDrawer, r = r,
                minX = 0, maxX = sx - 1, minZ = originZ, maxZ = originZ + sz - 1,
                inMinX = reach, inMaxX = sx - 1 - reach, inMinZ = originZ + reach, inMaxZ = originZ + sz - 1 - reach,
                minSecZ = (originZ + reach) / Section.Size,
            };
            var next = new Entry[watched.Length + 1];
            Array.Copy(watched, next, watched.Length);
            next[watched.Length] = e;
            watched = next;
        }

        public static void Remove(ExteriorRenderer r)
        {
            int keep = 0;
            foreach (Entry e in watched) if (e.r != r) keep++;
            if (keep == watched.Length) return;
            var next = new Entry[keep];
            int k = 0;
            foreach (Entry e in watched) if (e.r != r) next[k++] = e;
            watched = next;
        }

        private static readonly AccessTools.FieldRef<SectionLayer, Section> SectionOf = AccessTools.FieldRefAccess<SectionLayer, Section>("section");

        public static void ThingsRegeneratedPostfix(SectionLayer __instance)
        {
            Entry[] w = watched;
            if (w.Length == 0) return;
            Section s = SectionOf(__instance);
            if (s == null) return;
            MapDrawer drawer = s.map?.mapDrawer;
            int x0 = s.botLeft.x, z0 = s.botLeft.z, x1 = x0 + Section.Size - 1, z1 = z0 + Section.Size - 1;
            for (int i = 0; i < w.Length; i++)
            {
                ref Entry e = ref w[i];
                if (e.drawer != drawer || z1 < e.minZ || z0 > e.maxZ || x1 < e.minX || x0 > e.maxX) continue;
                if (x0 >= e.inMinX && x1 <= e.inMaxX && z0 >= e.inMinZ && z1 <= e.inMaxZ) continue;
                if ((ExteriorRenderer.debugSkip & ExteriorRenderer.SkipSectionOverhang) != 0)
                {
                    int strips = 0;
                    if (z0 < e.inMinZ) strips |= 1;
                    if (z1 > e.inMaxZ) strips |= 2;
                    if (x0 < e.inMinX) strips |= 4;
                    if (x1 > e.inMaxX) strips |= 8;
                    e.r.MarkOverhangStrips(strips);
                    continue;
                }
                int sx0 = x0 / Section.Size, sx1 = x1 / Section.Size;
                int sz0 = z0 / Section.Size - e.minSecZ, sz1 = z1 / Section.Size - e.minSecZ;
                if (z0 < e.inMinZ) for (int sx = sx0; sx <= sx1; sx++) e.r.MarkOverhangSegment(0, sx);
                if (z1 > e.inMaxZ) for (int sx = sx0; sx <= sx1; sx++) e.r.MarkOverhangSegment(1, sx);
                if (z1 >= e.inMinZ && z0 <= e.inMaxZ)
                {
                    if (x0 < e.inMinX) for (int sz = sz0; sz <= sz1; sz++) e.r.MarkOverhangSegment(2, sz);
                    if (x1 > e.inMaxX) for (int sz = sz0; sz <= sz1; sz++) e.r.MarkOverhangSegment(3, sz);
                }
            }
        }
    }
}
