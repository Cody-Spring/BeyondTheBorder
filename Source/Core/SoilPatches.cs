using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool soilPatches = true;
        public static int lastRichChanged, lastRichCells;

        public static bool IsRichSoil(TerrainDef t) =>
            t != null && !t.IsWater && t.fertility > 1.05f && WetKind(t) == WetNone && WetConvertible(t);

        private static void SoilPatches(Ctx cx)
        {
            Map map = cx.map;
            Frame fr = cx.fr;
            Snapshot snap = cx.snap;
            int fw = fr.sizeX, fh = fr.sizeZ;
            lastRichChanged = 0; lastRichCells = 0;

            var rich = new bool[fw * fh];
            var elig = new bool[fw * fh];
            var count = new Dictionary<TerrainDef, int>();
            int richN = 0, eligN = 0;
            for (int i = 0; i < rich.Length; i++)
            {
                IntVec3 c = fr.Cell(i % fw, i / fw);
                TerrainDef t = GroundAt(map, c);
                Building ed = c.GetEdifice(map);
                if (t == null || t.IsWater || ed != null && ed.def.building != null && ed.def.building.isNaturalRock) continue;
                elig[i] = true; eligN++;
                if (!IsRichSoil(t)) continue;
                rich[i] = true; richN++;
                count[t] = count.TryGetValue(t) + 1;
            }
            if (richN == 0) return;
            TerrainDef richDef = null;
            int best = 0;
            foreach (var kv in count) if (kv.Value > best || kv.Value == best && richDef != null && string.CompareOrdinal(kv.Key.defName, richDef.defName) < 0) { best = kv.Value; richDef = kv.Key; }
            float frameFrac = richN / (float)eligN;

            var comp = new int[rich.Length];
            var compSize = new List<int>();
            for (int i = 0; i < comp.Length; i++) comp[i] = -1;
            var q = new Queue<int>();
            for (int s = 0; s < rich.Length; s++)
            {
                if (!rich[s] || comp[s] >= 0) continue;
                int id = compSize.Count, size = 0;
                comp[s] = id; q.Enqueue(s);
                while (q.Count > 0)
                {
                    int i = q.Dequeue(), x = i % fw, z = i / fw;
                    size++;
                    if (x > 0 && rich[i - 1] && comp[i - 1] < 0) { comp[i - 1] = id; q.Enqueue(i - 1); }
                    if (x < fw - 1 && rich[i + 1] && comp[i + 1] < 0) { comp[i + 1] = id; q.Enqueue(i + 1); }
                    if (z > 0 && rich[i - fw] && comp[i - fw] < 0) { comp[i - fw] = id; q.Enqueue(i - fw); }
                    if (z < fh - 1 && rich[i + fw] && comp[i + fw] < 0) { comp[i + fw] = id; q.Enqueue(i + fw); }
                }
                compSize.Add(size);
            }

            int depth = Mathf.Min(WetWindow, Mathf.Min(fw, fh) / 2), wdx = snap.widthX, wdz = snap.widthZ, wd = snap.BaseWidth;
            var frac = new float[4][];
            var cReach = new float[4][];
            for (int s = 0; s < 4; s++)
            {
                Side sd = cx.sides[s];
                var colE = new float[sd.len]; var colA = new float[sd.len]; var colD = new int[sd.len];
                int maxK = Mathf.Min(2 * wd, s < 2 ? fh : fw);
                for (int t = 0; t < sd.len; t++)
                {
                    for (int k = 0; k < depth; k++)
                    {
                        IntVec3 c = BandCell(fr, s, t, k);
                        int i = (c.z - fr.originZ) * fw + c.x;
                        if (i < 0 || i >= rich.Length || !elig[i]) continue;
                        colE[t]++;
                        if (rich[i]) colA[t]++;
                    }
                    for (int k = 0; k < maxK; k++)
                    {
                        IntVec3 c = BandCell(fr, s, t, k);
                        if (!rich[(c.z - fr.originZ) * fw + c.x]) break;
                        colD[t]++;
                    }
                }
                frac[s] = new float[sd.len];
                cReach[s] = new float[sd.len];
                const float Prior = 40f;
                for (int t = 0; t < sd.len; t++)
                {
                    float e = 0f, a = 0f;
                    for (int d = -12; d <= 12; d++) { int u = Reflect(t + d, sd.len); e += colE[u]; a += colA[u]; }
                    frac[s][t] = (a + Prior * frameFrac) / (e + Prior);
                    float r = 0f, nR = 0f;
                    for (int u = Mathf.Max(0, t - 3); u <= Mathf.Min(sd.len - 1, t + 3); u++)
                        if (colD[u] > 0) { r += colD[u]; nR++; }
                    if (nR > 0f) cReach[s][t] = r / nR + 1f;
                }
            }

            var plainBg = new Surf[4][];
            for (int s = 0; s < 4; s++)
                plainBg[s] = Nearest(cx.sides[s], sf => ClassOf(sf) == Land && !cx.rough.Contains(sf.terrain) && WetKind(sf.terrain) == WetNone && !IsRichSoil(sf.terrain) && WetConvertible(sf.terrain));

            int dw = snap.DomainW, n = dw * snap.DomainH;
            var dist = new float[n];
            var reach = new float[n];
            var from = new bool[n];
            var bq = new Queue<int>();
            for (int s = 0; s < 4; s++)
            {
                Side sd = cx.sides[s];
                for (int t = 0; t < sd.len; t++)
                {
                    IntVec3 c = BandCell(fr, s, t, 0);
                    int fi = (c.z - fr.originZ) * fw + c.x;
                    if (!rich[fi] || cReach[s][t] <= 0f) continue;
                    float r = cReach[s][t];
                    int size = compSize[comp[fi]];
                    if (size > 600) r = Mathf.Max(r, 0.5f * Mathf.Sqrt(size));
                    r = Mathf.Clamp(r, 2f, wd * 1.5f);
                    IntVec2 e = ExteriorCell(snap, s, t, 1);
                    if (!snap.IsExterior(e.x, e.z)) continue;
                    int ei = snap.Index(e.x, e.z);
                    if (from[ei] && reach[ei] >= r) continue;
                    dist[ei] = 1f; reach[ei] = r; from[ei] = true;
                    bq.Enqueue(ei);
                }
            }
            while (bq.Count > 0)
            {
                int i = bq.Dequeue(), x = i % dw - wdx, z = i / dw - wdz;
                float nd = dist[i] + 1f;
                if (nd > reach[i] * 1.4f + 2f) continue;
                for (int k = 0; k < 4; k++)
                {
                    IntVec3 o = GenAdj.CardinalDirections[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (!snap.IsExterior(nx, nz)) continue;
                    int j = snap.Index(nx, nz);
                    if (from[j] && dist[j] / reach[j] <= nd / reach[i]) continue;
                    if (cx.cls[j] != Land) continue;
                    dist[j] = nd; reach[j] = reach[i]; from[j] = true;
                    bq.Enqueue(j);
                }
            }

            var cand = new List<int>();
            var rank = new List<float>();
            for (int z = -wdz; z < snap.sizeZ + wdz; z++)
                for (int x = -wdx; x < snap.sizeX + wdx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0, dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
                    if (Mathf.Max(dx, dz) <= 2) continue;
                    int i = snap.Index(x, z);
                    if (cx.cls[i] != Land || snap.feature[i] != 0 || snap.rock[i] != 0 || cx.bank?[i] == true) continue;
                    TerrainDef cur = TerrainOf(snap, i);
                    if (cur == null || cx.rough.Contains(cur) || WetKind(cur) != WetNone || !WetConvertible(cur)) continue;
                    cand.Add(i);
                    rank.Add(Noise.Natural(x * 0.045f, z * 0.045f, cx.seed + 311) * 0.96f + Noise.Hash(x, z, cx.seed + 313) * 0.04f);
                }
            if (cand.Count == 0) return;
            float[] sorted = rank.ToArray(); System.Array.Sort(sorted);
            var kind = new byte[n];
            var isCand = new bool[n];
            for (int c = 0; c < cand.Count; c++)
            {
                int i = cand[c];
                isCand[i] = true;
                float u = Mathf.Max(0f, System.Array.BinarySearch(sorted, rank[c])) / sorted.Length;
                int side = cx.srcSide[i];
                int t = Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, cx.sides[side].len - 1);
                float p = frac[side][t];
                if (from[i])
                {
                    float f = dist[i] / reach[i];
                    p = Mathf.Max(p, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1.35f, f)));
                }
                kind[i] = u < p ? (byte)1 : (byte)0;
            }

            byte Fixed(int j) => IsRichSoil(TerrainOf(snap, j)) ? (byte)1 : (byte)0;
            CleanWet(snap, isCand, kind, k => k == 1, 6, 0, Fixed);
            CleanWet(snap, isCand, kind, k => k == 0, 4, 1, Fixed);

            foreach (int i in cand)
            {
                TerrainDef cur = TerrainOf(snap, i);
                TerrainDef to;
                if (kind[i] == 1) { lastRichCells++; to = IsRichSoil(cur) ? cur : richDef; }
                else
                {
                    if (!IsRichSoil(cur)) continue;
                    int side = cx.srcSide[i];
                    to = plainBg[side][Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, cx.sides[side].len - 1)].terrain;
                }
                if (to == null || to == cur) continue;
                snap.terrain[i] = snap.TerrainIndexFor(to);
                lastRichChanged++;
            }
        }
    }
}
