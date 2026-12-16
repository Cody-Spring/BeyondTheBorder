using System.Collections.Generic;
using UnityEngine;

namespace BeyondTheBorder
{
    public class GroundInput
    {
        public int K;
        public string[] names;
        public int fw, fh;
        public int[] mapKind;
        public int wdx, wdz;
        public int[] extKind;
        public bool[] cand;
        public int seed;
        public bool[] patchOnly;
    }

    public class GroundProfileStats
    {
        public int eligible, crossings;
        public int[] count;
        public float[] frameFrac, patchScale;
        public int[] largestPatch;
        public double profileMs, selectMs;
        public int[] candidates, retained, locked, selected;
        public double[] targets, oldExtra;
    }

    public static class GroundSelector
    {
        private const int Win = 24, Along = 12;

        public static bool boundaryField = true;
        private const float Prior = 40f;

        private struct Crossing
        {
            public int kind, side;
            public float c0, width, slope, reach;
        }

        private static int? PatchFirst(GroundInput g, int a, int b)
        {
            if (g.patchOnly == null || g.patchOnly[a] == g.patchOnly[b]) return null;
            return g.patchOnly[a] ? -1 : 1;
        }

        public static int[] Select(GroundInput g, out GroundProfileStats st)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int K = g.K, fw = g.fw, fh = g.fh, wdx = g.wdx, wdz = g.wdz, wd = System.Math.Min(wdx, wdz);
            st = new GroundProfileStats { count = new int[K], frameFrac = new float[K], patchScale = new float[K], largestPatch = new int[K] };

            int fn = fw * fh;
            for (int i = 0; i < fn; i++) if (g.mapKind[i] >= 0) { st.count[g.mapKind[i]]++; st.eligible++; }
            var result = new int[g.extKind.Length];
            for (int i = 0; i < result.Length; i++) result[i] = g.extKind[i];
            if (st.eligible == 0 || K == 0) return result;
            for (int k = 0; k < K; k++) st.frameFrac[k] = st.count[k] / (float)st.eligible;

            var comp = new int[fn];
            var compSize = new List<int>();
            for (int i = 0; i < fn; i++) comp[i] = -1;
            var stack = new Stack<int>();
            var sumSq = new double[K];
            for (int s = 0; s < fn; s++)
            {
                int kind = g.mapKind[s];
                if (kind < 0 || comp[s] >= 0) continue;
                int id = compSize.Count, size = 0;
                comp[s] = id; stack.Push(s);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), x = i % fw, z = i / fw;
                    size++;
                    if (x > 0 && g.mapKind[i - 1] == kind && comp[i - 1] < 0) { comp[i - 1] = id; stack.Push(i - 1); }
                    if (x < fw - 1 && g.mapKind[i + 1] == kind && comp[i + 1] < 0) { comp[i + 1] = id; stack.Push(i + 1); }
                    if (z > 0 && g.mapKind[i - fw] == kind && comp[i - fw] < 0) { comp[i - fw] = id; stack.Push(i - fw); }
                    if (z < fh - 1 && g.mapKind[i + fw] == kind && comp[i + fw] < 0) { comp[i + fw] = id; stack.Push(i + fw); }
                }
                compSize.Add(size);
                sumSq[kind] += (double)size * size;
                if (size > st.largestPatch[kind]) st.largestPatch[kind] = size;
            }
            var freq = new float[K];
            for (int k = 0; k < K; k++)
            {
                float L = st.count[k] > 0 ? Mathf.Sqrt((float)(sumSq[k] / st.count[k])) : 8f;
                st.patchScale[k] = L;
                float minFreq = g.patchOnly != null && g.patchOnly[k] ? 0.035f : 0.012f;
                freq[k] = Mathf.Clamp(0.75f / Mathf.Max(L, 1f), minFreq, 0.18f);
            }

            var win = new float[4][];
            var cross = new List<Crossing>[4];
            for (int side = 0; side < 4; side++)
            {
                int len = side < 2 ? fw : fh, deep = side < 2 ? fh : fw;
                int depth = Mathf.Min(Win, deep / 2);
                var col = new float[len * K];
                var colN = new float[len];
                for (int t = 0; t < len; t++)
                    for (int d = 0; d < depth; d++)
                    {
                        int kind = g.mapKind[Cell(side, t, d, fw, fh)];
                        if (kind < 0) continue;
                        col[t * K + kind]++; colN[t]++;
                    }
                var w = new float[len * K];
                for (int t = 0; t < len; t++)
                {
                    float n = 0f;
                    for (int o = -Along; o <= Along; o++) n += colN[Generator.Reflect(t + o, len)];
                    for (int k = 0; k < K; k++)
                    {
                        float a = 0f;
                        for (int o = -Along; o <= Along; o++) a += col[Generator.Reflect(t + o, len) * K + k];
                        w[t * K + k] = (a + Prior * st.frameFrac[k]) / (n + Prior);
                    }
                }
                win[side] = w;
                if (boundaryField) continue;

                var list = new List<Crossing>();
                int sideW = side < 2 ? wdz : wdx, maxIn = Mathf.Min(2 * sideW, deep);
                int start = 0;
                for (int t = 1; t <= len; t++)
                {
                    int k0 = g.mapKind[Cell(side, start, 0, fw, fh)];
                    if (t < len && g.mapKind[Cell(side, t, 0, fw, fh)] == k0) continue;
                    if (k0 >= 0)
                        list.Add(Measure(g, side, start, t, k0, maxIn, comp, compSize, sideW));
                    start = t;
                }
                cross[side] = list;
                st.crossings += list.Count;
            }
            st.profileMs = sw.Elapsed.TotalMilliseconds;
            if (boundaryField) return SelectField(g, st, freq, win, result, sw);

            int dw = fw + 2 * wdx, dh = fh + 2 * wdz, dn = dw * dh;
            var candIdx = new List<int>();
            for (int i = 0; i < dn; i++) if (g.cand[i]) candIdx.Add(i);
            int nc = candIdx.Count;
            var rankU = new float[K][];
            var raw = new float[nc];
            var sorted = new float[nc];
            for (int k = 0; k < K; k++)
            {
                for (int c = 0; c < nc; c++)
                {
                    int i = candIdx[c], x = i % dw - wdx, z = i / dw - wdz;
                    raw[c] = Noise.Natural(x * freq[k], z * freq[k], g.seed + 601 + 37 * k) * 0.97f + Noise.Hash(x, z, g.seed + 603 + k) * 0.03f;
                }
                System.Array.Copy(raw, sorted, nc);
                System.Array.Sort(sorted);
                var u = new float[nc];
                for (int c = 0; c < nc; c++) u[c] = Mathf.Max(0, System.Array.BinarySearch(sorted, raw[c])) / (float)Mathf.Max(1, nc);
                rankU[k] = u;
            }
            var order = new int[K];
            for (int k = 0; k < K; k++) order[k] = k;
            int[] cnt = st.count;
            System.Array.Sort(order, (a, b) => PatchFirst(g, a, b) ?? (cnt[a] != cnt[b] ? cnt[a].CompareTo(cnt[b]) : a.CompareTo(b)));

            var P = new float[nc * K];
            var bgOf = new int[nc];
            var crossOf = new int[nc];
            var pCrossOf = new float[nc];
            const int NB = 3;
            var bandOf = new byte[nc];
            var target = new double[NB * K];
            var locked = new bool[dn];
            st.candidates = new int[NB];
            st.retained = new int[NB * K];
            st.locked = new int[NB * K];
            st.selected = new int[NB * K];
            st.oldExtra = new double[NB];
            st.targets = target;
            for (int i = 0; i < dn; i++)
            {
                if (g.cand[i] || g.extKind[i] < 0) continue;
                int depth = Depth(i, dw, wdx, wdz, fw, fh);
                if (depth > 0) st.retained[Band(depth, wd) * K + g.extKind[i]]++;
            }
            for (int c = 0; c < nc; c++)
            {
                int i = candIdx[c], x = i % dw - wdx, z = i / dw - wdz;
                int dx = x < 0 ? -x : x >= fw ? x - fw + 1 : 0, dz = z < 0 ? -z : z >= fh ? z - fh + 1 : 0;
                int o0 = c * K;
                int dmax = Mathf.Max(dx, dz);
                int band = Band(dmax, wd);
                bandOf[c] = (byte)band;
                st.candidates[band]++;
                int crossKind = -1; float crossF = float.MaxValue;
                float wsum = 0f;
                for (int pass = 0; pass < 2; pass++)
                {
                    int side, d; float t;
                    if (pass == 0) { if (dx == 0) continue; side = x < 0 ? 2 : 3; d = dx; t = z; }
                    else { if (dz == 0) continue; side = z < 0 ? 0 : 1; d = dz; t = x; }
                    float wgt = dx > 0 && dz > 0 ? (float)d / (dx + dz) : 1f;
                    int len = side < 2 ? fw : fh;
                    int tc = Mathf.Clamp(Mathf.RoundToInt(t), 0, len - 1);
                    float lam = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dmax - 2f) / Mathf.Min(32f, 0.6f * wd)));
                    for (int k = 0; k < K; k++) P[o0 + k] += wgt * Mathf.Lerp(win[side][tc * K + k], st.frameFrac[k], lam);
                    wsum += wgt;
                    float jitter = 0.75f + 0.5f * Noise.Natural(x * 0.15f, z * 0.15f, g.seed + 520 + side);
                    foreach (Crossing cr in cross[side])
                    {
                        if (d >= cr.reach) continue;
                        float centre = cr.c0 - cr.slope * d;
                        float half = 0.5f * cr.width * Mathf.Sqrt(1f - (d / cr.reach) * (d / cr.reach)) * jitter;
                        float off = Mathf.Abs(t + 0.5f - centre);
                        if (off > half + 2f) continue;
                        float f = off / Mathf.Max(half, 0.01f);
                        if (f < crossF) { crossF = f; crossKind = cr.kind; }
                    }
                }
                if (wsum > 0f) for (int k = 0; k < K; k++) P[o0 + k] /= wsum;
                int bg = 0;
                for (int k = 1; k < K; k++) if (P[o0 + k] > P[o0 + bg]) bg = k;
                bgOf[c] = bg;
                crossOf[c] = crossKind;
                pCrossOf[c] = crossKind >= 0 ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 1.3f, crossF)) : 0f;
                for (int k = 0; k < K; k++) target[band * K + k] += P[o0 + k];
                if (crossKind < 0) continue;
                float old = P[o0 + crossKind];
                st.oldExtra[band] += Mathf.Max(0f, pCrossOf[c] - old);
                if (band == 0 && pCrossOf[c] >= 1f)
                {
                    locked[i] = true;
                    st.locked[band * K + crossKind]++;
                }
                float boosted = Mathf.Max(old, pCrossOf[c] * 0.75f);
                float rest = old < 1f ? (1f - boosted) / (1f - old) : 0f;
                for (int k = 0; k < K; k++) if (k != crossKind) P[o0 + k] *= rest;
                P[o0 + crossKind] = boosted;
            }
            for (int b = 0; b < NB; b++)
            {
                int nKeep = 0, nLocked = 0;
                double sum = 0;
                for (int k = 0; k < K; k++) nKeep += st.retained[b * K + k];
                for (int k = 0; k < K; k++)
                {
                    int j = b * K + k;
                    nLocked += st.locked[j];
                    target[j] = System.Math.Max(0, target[j] + nKeep * st.frameFrac[k] - st.retained[j] - st.locked[j]);
                    sum += target[j];
                }
                double budget = st.candidates[b] - nLocked;
                if (sum > 0) for (int k = 0; k < K; k++) target[b * K + k] *= budget / sum;
            }

            var gain = new float[NB * K];
            for (int k = 0; k < NB * K; k++) gain[k] = 1f;
            var realized = new int[NB * K];
            for (int iter = 0; iter < 7; iter++)
            {
                for (int c = 0; c < nc; c++)
                {
                    int o0 = c * K, bg = bgOf[c], ck = crossOf[c], gb = bandOf[c] * K;
                    if (locked[candIdx[c]])
                    {
                        result[candIdx[c]] = ck;
                        continue;
                    }
                    int chosen = bg;
                    float rem = 1f;
                    bool done = false;
                    if (ck >= 0 && pCrossOf[c] > 0f)
                    {
                        float pk = P[o0 + ck];
                        if (rankU[ck][c] < Mathf.Min(1f, pk * (ck == bg ? 1f : gain[gb + ck]))) { chosen = ck; done = true; }
                        else rem -= pk;
                    }
                    for (int o = 0; o < K && !done && rem > 1e-4f; o++)
                    {
                        int k = order[o];
                        if (k == bg || k == ck) continue;
                        float q = P[o0 + k] * gain[gb + k] / rem;
                        if (rankU[k][c] < q) { chosen = k; done = true; }
                        else rem -= P[o0 + k];
                    }
                    result[candIdx[c]] = chosen;
                }
                Absorb(g, result, dw, dh, 5, locked);
                if (iter == 6) break;
                for (int k = 0; k < NB * K; k++) realized[k] = 0;
                for (int c = 0; c < nc; c++)
                    if (!locked[candIdx[c]]) realized[bandOf[c] * K + result[candIdx[c]]]++;
                bool close = true;
                for (int j = 0; j < NB * K; j++)
                {
                    if (j % K == order[K - 1] || target[j] < 1.0 && realized[j] == 0) continue;
                    float r = (float)(target[j] / System.Math.Max(1, realized[j]));
                    if (r < 0.95f || r > 1.05f) close = false;
                    gain[j] = Mathf.Clamp(gain[j] * r, 0.01f, 8f);
                }
                if (close) break;
                for (int c = 0; c < nc; c++) result[candIdx[c]] = g.extKind[candIdx[c]];
            }
            for (int c = 0; c < nc; c++) st.selected[bandOf[c] * K + result[candIdx[c]]]++;
            st.selectMs = sw.Elapsed.TotalMilliseconds - st.profileMs;
            return result;
        }

        private static int[] SelectField(GroundInput g, GroundProfileStats st, float[] freq, float[][] win, int[] result, System.Diagnostics.Stopwatch sw)
        {
            int K = g.K, fw = g.fw, fh = g.fh, wdx = g.wdx, wdz = g.wdz, fn = fw * fh;
            int dw = fw + 2 * wdx, dh = fh + 2 * wdz, dn = dw * dh, baseW = System.Math.Min(wdx, wdz);
            var candIdx = new List<int>();
            for (int i = 0; i < dn; i++) if (g.cand[i]) candIdx.Add(i);
            int nc = candIdx.Count;
            st.candidates = new int[] { nc };
            st.retained = new int[K]; st.locked = new int[K]; st.selected = new int[K]; st.targets = new double[K]; st.oldExtra = new double[1];
            if (nc == 0) return result;

            var P = new float[nc * K];
            var dist = new float[nc];
            var cx = new int[nc];
            var cz = new int[nc];
            for (int c = 0; c < nc; c++)
            {
                int i = candIdx[c], x = i % dw - wdx, z = i / dw - wdz;
                cx[c] = x; cz[c] = z;
                int dx = x < 0 ? -x : x >= fw ? x - fw + 1 : 0, dz = z < 0 ? -z : z >= fh ? z - fh + 1 : 0;
                dist[c] = Mathf.Sqrt(dx * dx + dz * dz);
                float wsum = 0f;
                for (int pass = 0; pass < 2; pass++)
                {
                    int side, d; float t;
                    if (pass == 0) { if (dx == 0) continue; side = x < 0 ? 2 : 3; d = dx; t = z; }
                    else { if (dz == 0) continue; side = z < 0 ? 0 : 1; d = dz; t = x; }
                    float wgt = dx > 0 && dz > 0 ? (float)d / (dx + dz) : 1f;
                    int len = side < 2 ? fw : fh;
                    int tc = Mathf.Clamp(Mathf.RoundToInt(t), 0, len - 1);
                    float lam = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dist[c] - 2f) / Mathf.Min(32f, 0.6f * baseW)));
                    for (int k = 0; k < K; k++) P[c * K + k] += wgt * Mathf.Lerp(win[side][tc * K + k], st.frameFrac[k], lam);
                    wsum += wgt;
                }
                if (wsum > 0f) for (int k = 0; k < K; k++) P[c * K + k] /= wsum;
            }

            var order = new int[K];
            for (int k = 0; k < K; k++) order[k] = k;
            int[] cnt = st.count;
            System.Array.Sort(order, (a, b) => PatchFirst(g, a, b) ?? (cnt[a] != cnt[b] ? cnt[a].CompareTo(cnt[b]) : a.CompareTo(b)));
            int bgKind = order[K - 1];

            var parent = new int[K];
            for (int k = 0; k < K; k++) parent[k] = -1;
            if (K >= 3)
            {
                var adj = new int[K * K];
                var perim = new int[K];
                for (int z = 0; z < fh; z++)
                {
                    int row = z * fw;
                    for (int x = 0; x < fw; x++)
                    {
                        int a = g.mapKind[row + x];
                        if (a < 0) continue;
                        if (x + 1 < fw)
                        {
                            int b = g.mapKind[row + x + 1];
                            if (b >= 0 && b != a) { adj[a * K + b]++; adj[b * K + a]++; perim[a]++; perim[b]++; }
                        }
                        if (z + 1 < fh)
                        {
                            int b = g.mapKind[row + fw + x];
                            if (b >= 0 && b != a) { adj[a * K + b]++; adj[b * K + a]++; perim[a]++; perim[b]++; }
                        }
                    }
                }
                for (int k = 0; k < K; k++)
                {
                    if (k == bgKind || st.count[k] == 0 || perim[k] < 40) continue;
                    if (g.patchOnly != null && g.patchOnly[k]) continue;
                    int bestB = -1, bestAdj = 0;
                    for (int b = 0; b < K; b++)
                    {
                        if (b == k || b == bgKind || st.count[b] == 0) continue;
                        if (g.patchOnly != null && g.patchOnly[b]) continue;
                        int v = adj[k * K + b];
                        if (v > bestAdj) { bestAdj = v; bestB = b; }
                    }
                    if (bestB < 0) continue;
                    float bShare = bestAdj / (float)perim[k];
                    float bgShare = adj[k * K + bgKind] / (float)perim[k];
                    float bBgShare = perim[bestB] > 0 ? adj[bestB * K + bgKind] / (float)perim[bestB] : 1f;
                    if (bShare >= 0.55f && bShare >= 2.0f * st.frameFrac[bestB] &&
                        bgShare < 0.7f * st.frameFrac[bgKind] && bBgShare > bgShare + 0.15f)
                        parent[k] = bestB;
                }
            }
            var root = new int[K];
            var nestDepth = new int[K];
            var hasChild = new bool[K];
            for (int k = 0; k < K; k++)
            {
                int r = k, d = 0;
                while (parent[r] >= 0 && d < K) { hasChild[parent[r]] = true; r = parent[r]; d++; }
                root[k] = r;
                nestDepth[k] = d;
            }
            bool anyNested = false;
            for (int k = 0; k < K; k++) if (hasChild[k]) { anyNested = true; break; }
            if (anyNested)
            {
                var groupCount = new int[K];
                for (int k = 0; k < K; k++) groupCount[root[k]] += cnt[k];
                System.Array.Sort(order, 0, K - 1, Comparer<int>.Create((a, b) =>
                {
                    int? pf = PatchFirst(g, a, b);
                    if (pf.HasValue) return pf.Value;
                    int ra = root[a], rb = root[b];
                    if (ra != rb)
                    {
                        int gc = groupCount[ra].CompareTo(groupCount[rb]);
                        return gc != 0 ? gc : ra.CompareTo(rb);
                    }
                    int dc = nestDepth[b].CompareTo(nestDepth[a]);
                    if (dc != 0) return dc;
                    int cc = cnt[a].CompareTo(cnt[b]);
                    return cc != 0 ? cc : a.CompareTo(b);
                }));
            }
            bool InSubtree(int m, int ancestor)
            {
                int cur = m;
                for (int step = 0; step < K && cur >= 0; step++)
                {
                    if (cur == ancestor) return true;
                    cur = parent[cur];
                }
                return false;
            }

            float[][] groupRaw = anyNested ? new float[K][] : null;
            float[] groupFreq = anyNested ? new float[K] : null;
            float[] groupScale = anyNested ? new float[K] : null;
            if (anyNested)
            {
                var gSeen = new bool[fn];
                var gStack = new Stack<int>();
                for (int r = 0; r < K; r++)
                {
                    if (!hasChild[r] || parent[r] >= 0) continue;
                    System.Array.Clear(gSeen, 0, fn);
                    double sSq = 0; int tot = 0;
                    for (int s = 0; s < fn; s++)
                    {
                        int mk = g.mapKind[s];
                        if (mk < 0 || root[mk] != r || gSeen[s]) continue;
                        int sz = 0;
                        gSeen[s] = true; gStack.Push(s);
                        while (gStack.Count > 0)
                        {
                            int i = gStack.Pop(), x = i % fw, z = i / fw;
                            sz++;
                            if (x > 0 && !gSeen[i - 1] && g.mapKind[i - 1] >= 0 && root[g.mapKind[i - 1]] == r) { gSeen[i - 1] = true; gStack.Push(i - 1); }
                            if (x < fw - 1 && !gSeen[i + 1] && g.mapKind[i + 1] >= 0 && root[g.mapKind[i + 1]] == r) { gSeen[i + 1] = true; gStack.Push(i + 1); }
                            if (z > 0 && !gSeen[i - fw] && g.mapKind[i - fw] >= 0 && root[g.mapKind[i - fw]] == r) { gSeen[i - fw] = true; gStack.Push(i - fw); }
                            if (z < fh - 1 && !gSeen[i + fw] && g.mapKind[i + fw] >= 0 && root[g.mapKind[i + fw]] == r) { gSeen[i + fw] = true; gStack.Push(i + fw); }
                        }
                        sSq += (double)sz * sz;
                        tot += sz;
                    }
                    float Lr = tot > 0 ? Mathf.Sqrt((float)(sSq / tot)) : st.patchScale[r];
                    groupScale[r] = Lr;
                    groupFreq[r] = Mathf.Clamp(0.75f / Mathf.Max(Lr, 1f), 0.012f, 0.18f);
                    var gr = new float[nc];
                    float fr = groupFreq[r];
                    float gj = 0.03f * Mathf.Clamp01(fr / 0.04f);
                    for (int c = 0; c < nc; c++)
                        gr[c] = Noise.Natural(cx[c] * fr, cz[c] * fr, g.seed + 601 + 37 * r) * (1f - gj) + Noise.Hash(cx[c], cz[c], g.seed + 603 + r) * gj;
                    groupRaw[r] = gr;
                }
            }

            var valid = new bool[fn];
            for (int i = 0; i < fn; i++) valid[i] = g.mapKind[i] >= 0;
            var taken = new bool[nc];
            var chosen = new int[nc];
            for (int c = 0; c < nc; c++) chosen[c] = bgKind;
            var raw = new float[nc];
            var sorted = new float[nc];
            var phiNear = new float[nc];
            var phiFar = new float[nc];
            var wNear = new float[nc];
            var rem = new float[nc];
            for (int c = 0; c < nc; c++) rem[c] = 1f;
            for (int o = 0; o < K - 1; o++)
            {
                int k = order[o];
                if (st.count[k] == 0) continue;
                bool grouped = parent[k] >= 0 || hasChild[k];
                int r = root[k];
                var inside = new bool[fn];
                if (hasChild[k])
                    for (int i = 0; i < fn; i++) inside[i] = g.mapKind[i] >= 0 && InSubtree(g.mapKind[i], k);
                else
                    for (int i = 0; i < fn; i++) inside[i] = g.mapKind[i] == k;
                float scaleK = grouped ? Mathf.Max(st.patchScale[k], hasChild[k] ? groupScale[r] : st.patchScale[k]) : st.patchScale[k];
                float sdfClamp = Mathf.Clamp(scaleK * 0.6f, 24f, 36f);
                float[] sdf = FieldOps.Signed(inside, fw, fh, sdfClamp);
                var ext = new EdgeExtrapolator(sdf, valid, fw, fh, 10f, 1f);
                float L = Mathf.Clamp(scaleK * 1.2f, 6f, grouped ? 28f : 22f);
                float fk = grouped ? groupFreq[r] : freq[k];
                if (grouped)
                {
                    float[] gr = groupRaw[r];
                    if (k == r) System.Array.Copy(gr, raw, nc);
                    else
                        for (int c = 0; c < nc; c++)
                            raw[c] = gr[c] * 0.94f + Noise.Natural(cx[c] * (fk * 1.4f), cz[c] * (fk * 1.4f), g.seed + 907 + 37 * k) * 0.06f;
                }
                else
                {
                    float hj = 0.03f * Mathf.Clamp01(fk / 0.04f);
                    for (int c = 0; c < nc; c++)
                        raw[c] = Noise.Natural(cx[c] * fk, cz[c] * fk, g.seed + 601 + 37 * k) * (1f - hj) + Noise.Hash(cx[c], cz[c], g.seed + 603 + k) * hj;
                }
                System.Array.Copy(raw, sorted, nc);
                System.Array.Sort(sorted);
                float toCells = 1f / Mathf.Max(0.01f, fk * 1.3f);
                double target = 0;
                for (int c = 0; c < nc; c++)
                {
                    float u = Mathf.Max(0, System.Array.BinarySearch(sorted, raw[c])) / (float)nc;
                    float pk = P[c * K + k];
                    target += pk;
                    float pEval = pk;
                    if (hasChild[k])
                    {
                        pEval = 0f;
                        for (int m = 0; m < K; m++) if (InSubtree(m, k)) pEval += P[c * K + m];
                    }
                    float q = rem[c] > 1e-4f ? Mathf.Clamp01(pEval / rem[c]) : 0f;
                    phiFar[c] = (q - u) * toCells;
                    phiNear[c] = ext.Eval(cx[c], cz[c], out float d);
                    float wn = d / L;
                    wNear[c] = Mathf.Exp(-wn * wn);
                }
                if (!grouped)
                {
                    for (int c = 0; c < nc; c++) rem[c] = Mathf.Max(0f, rem[c] - P[c * K + k]);
                }
                else if (k == r)
                {
                    for (int c = 0; c < nc; c++)
                    {
                        float pGrp = 0f;
                        for (int m = 0; m < K; m++) if (root[m] == r) pGrp += P[c * K + m];
                        rem[c] = Mathf.Max(0f, rem[c] - pGrp);
                    }
                }
                st.targets[k] = target;
                float span = Mathf.Max(60f, toCells * 1.5f);
                float lo = -span, hi = span;
                for (int it = 0; it < 32; it++)
                {
                    float mid = 0.5f * (lo + hi);
                    int n = 0;
                    for (int c = 0; c < nc; c++)
                        if (!taken[c] && wNear[c] * phiNear[c] + (1f - wNear[c]) * (phiFar[c] + mid) > 0f) n++;
                    if (n < target) lo = mid; else hi = mid;
                }
                float off = 0.5f * (lo + hi);
                for (int c = 0; c < nc; c++)
                {
                    if (taken[c]) continue;
                    if (wNear[c] * phiNear[c] + (1f - wNear[c]) * (phiFar[c] + off) > 0f) { taken[c] = true; chosen[c] = k; }
                }
            }
            for (int c = 0; c < nc; c++) result[candIdx[c]] = chosen[c];
            st.targets[bgKind] = nc;
            for (int k = 0; k < K; k++) if (k != bgKind) st.targets[bgKind] -= st.targets[k];
            var locked = new bool[dn];
            Absorb(g, result, dw, dh, 5, locked);
            for (int c = 0; c < nc; c++) st.selected[result[candIdx[c]]]++;
            st.selectMs = sw.Elapsed.TotalMilliseconds - st.profileMs;
            return result;
        }


        private static int Band(int depth, int width) =>
            depth <= Mathf.Max(3, width / 6) ? 0 : depth <= width / 3 ? 1 : 2;

        private static int Depth(int i, int stride, int wdx, int wdz, int fw, int fh)
        {
            int x = i % stride - wdx, z = i / stride - wdz;
            return Mathf.Max(0, Mathf.Max(Mathf.Max(-x, x - fw + 1), Mathf.Max(-z, z - fh + 1)));
        }

        private static int Cell(int side, int t, int d, int fw, int fh)
        {
            switch (side)
            {
                case 0: return d * fw + t;
                case 1: return (fh - 1 - d) * fw + t;
                case 2: return t * fw + d;
                default: return t * fw + (fw - 1 - d);
            }
        }

        private static Crossing Measure(GroundInput g, int side, int a, int b, int kind, int maxIn, int[] comp, List<int> compSize, int wd)
        {
            int fw = g.fw, fh = g.fh, len = side < 2 ? fw : fh;
            float sum = 0f; int biggest = 0;
            var ids = new HashSet<int>();
            for (int t = a; t < b; t++)
            {
                int d = 0;
                while (d < maxIn && g.mapKind[Cell(side, t, d, fw, fh)] == kind) d++;
                sum += d;
                int ci = comp[Cell(side, t, 0, fw, fh)];
                if (ids.Add(ci) && compSize[ci] > biggest) biggest = compSize[ci];
            }
            float reachIn = sum / (b - a);
            int depthMax = Mathf.Min(12, Mathf.CeilToInt(reachIn) + 2);
            float sk = 0f, sc = 0f, skk = 0f, skc = 0f; int n = 0;
            for (int k = 0; k <= depthMax; k++)
            {
                int lo = Mathf.Max(0, Mathf.FloorToInt(a - 1.5f * k - 2f)), hi = Mathf.Min(len, Mathf.CeilToInt(b + 1.5f * k + 2f));
                float cs = 0f; int cn = 0;
                for (int t = lo; t < hi; t++)
                {
                    int i = Cell(side, t, k, fw, fh);
                    if (g.mapKind[i] == kind && ids.Contains(comp[i])) { cs += t + 0.5f; cn++; }
                }
                if (cn == 0) continue;
                float centre = cs / cn;
                sk += k; sc += centre; skk += k * k; skc += k * centre; n++;
            }
            float slope = 0f;
            if (n >= 3)
            {
                float den = n * skk - sk * sk;
                if (den > 1e-3f) slope = Mathf.Clamp((n * skc - sk * sc) / den, -1.5f, 1.5f);
            }
            float reach = reachIn + 1f;
            if (biggest > 600) reach = Mathf.Max(reach, 0.5f * Mathf.Sqrt(biggest));
            reach = Mathf.Clamp(reach, 2f, wd * 1.5f);
            return new Crossing { kind = kind, side = side, c0 = (a + b) * 0.5f, width = b - a, slope = slope, reach = reach + 2f };
        }

        private static void Absorb(GroundInput g, int[] kinds, int dw, int dh, int minSize, bool[] locked)
        {
            int n = kinds.Length;
            var seen = new bool[n];
            var cells = new List<int>();
            var around = new int[g.K];
            var stack = new Stack<int>();
            for (int s = 0; s < n; s++)
            {
                if (!g.cand[s] || seen[s]) continue;
                int kind = kinds[s];
                cells.Clear();
                bool anchored = locked[s];
                for (int k = 0; k < g.K; k++) around[k] = 0;
                seen[s] = true; stack.Push(s);
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    anchored |= locked[i];
                    cells.Add(i);
                    int x = i % dw, z = i / dw;
                    for (int o = 0; o < 4; o++)
                    {
                        int nx = x + (o == 0 ? 1 : o == 1 ? -1 : 0), nz = z + (o == 2 ? 1 : o == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= dw || nz >= dh) continue;
                        int j = nz * dw + nx;
                        int kj = InMapOrKind(g, kinds, j, dw);
                        if (kj == kind)
                        {
                            if (!g.cand[j]) anchored = true;
                            else if (!seen[j]) { seen[j] = true; stack.Push(j); }
                        }
                        else if (kj >= 0) around[kj]++;
                    }
                }
                if (anchored || cells.Count >= minSize) continue;
                int best = -1;
                for (int k = 0; k < g.K; k++) if (around[k] > 0 && (best < 0 || around[k] > around[best])) best = k;
                if (best < 0) continue;
                foreach (int i in cells) kinds[i] = best;
            }
        }

        private static int InMapOrKind(GroundInput g, int[] kinds, int j, int dw)
        {
            int x = j % dw - g.wdx, z = j / dw - g.wdz;
            if (x >= 0 && z >= 0 && x < g.fw && z < g.fh) return g.mapKind[z * g.fw + x];
            return kinds[j];
        }
    }
}
