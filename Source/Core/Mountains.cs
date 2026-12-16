using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeyondTheBorder
{
    public static class Mountains
    {
        public const int MinArea = 6;

        public sealed class Stats
        {
            public int masses, tiny, complete, edge, corner, rockCells;
            public float coverage, completeCoverage, bgCover;
            public float medArea, p90Area, medThick, p90Thick, medSpan, p90Span;
            public int maxArea, samples;
            public int continued, background;
            public double ms;
            public List<string> detail = new List<string>();

            public override string ToString() =>
                $"{masses} masses ({complete} complete, {edge} at the edge, {corner} on two sides, {tiny} tiny), rock {coverage * 100f:F1}% of the map, area median {medArea:F0} p90 {p90Area:F0} max {maxArea}, thickness median {medThick:F1} p90 {p90Thick:F1}, extent median {medSpan:F0} p90 {p90Span:F0}; exterior rock {continued} continued + {background} free-standing; {ms:F1} ms";
        }

        public sealed class Result
        {
            public byte[] kind;
            public int[] src;
            public Stats stats;
            public bool Rock(int i) => kind[i] != 0;
        }

        private sealed class Mass
        {
            public int id, area, minX, maxX, minZ, maxZ, perim;
            public double sx, sz, sxx, szz, sxz;
            public readonly List<int> contacts = new List<int>();
            public readonly int[] contactsOn = new int[4];
            public float thickness, extent, lateral;
            public readonly float[] drift = new float[4];
            public bool Complete => contacts.Count == 0;
            public int SpanX => maxX - minX + 1;
            public int SpanZ => maxZ - minZ + 1;
            public int Reach(int side, int fw, int fh) => side == 0 ? maxZ + 1 : side == 1 ? fh - minZ : side == 2 ? maxX + 1 : fw - minX;
        }

        private static readonly int[] NX = { 0, 0, -1, 1 }, NZ = { -1, 1, 0, 0 }, LX = { 1, 1, 0, 0 }, LZ = { 0, 0, 1, 1 };

        public static Result Shape(bool[] rock, int fw, int fh, int width, int seed) => Shape(rock, fw, fh, width, width, seed);

        public static Result Shape(bool[] rock, int fw, int fh, int widthX, int widthZ, int seed)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var st = new Stats();
            int nf = fw * fh;

            var label = new int[nf];
            for (int i = 0; i < nf; i++) label[i] = -1;
            var masses = new List<Mass>();
            var queue = new Queue<int>();
            for (int start = 0; start < nf; start++)
            {
                if (!rock[start] || label[start] >= 0) continue;
                var m = new Mass { id = masses.Count, minX = int.MaxValue, minZ = int.MaxValue, maxX = -1, maxZ = -1 };
                masses.Add(m);
                label[start] = m.id;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue(), x = i % fw, z = i / fw;
                    m.area++;
                    if (x < m.minX) m.minX = x;
                    if (x > m.maxX) m.maxX = x;
                    if (z < m.minZ) m.minZ = z;
                    if (z > m.maxZ) m.maxZ = z;
                    m.sx += x; m.sz += z; m.sxx += (double)x * x; m.szz += (double)z * z; m.sxz += (double)x * z;
                    if (z == 0) m.contacts.Add(0 << 16 | x);
                    if (z == fh - 1) m.contacts.Add(1 << 16 | x);
                    if (x == 0) m.contacts.Add(2 << 16 | z);
                    if (x == fw - 1) m.contacts.Add(3 << 16 | z);
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (!rock[j]) { m.perim++; continue; }
                        if (label[j] >= 0) continue;
                        label[j] = m.id;
                        queue.Enqueue(j);
                    }
                }
                foreach (int c in m.contacts) m.contactsOn[c >> 16]++;
                m.thickness = m.perim > 0 ? Mathf.Max(1f, 2f * m.area / m.perim) : Mathf.Sqrt(m.area);
                st.rockCells += m.area;
            }

            var areas = new List<float>();
            var thick = new List<float>();
            var spans = new List<float>();
            int completeCells = 0;
            foreach (Mass m in masses)
            {
                if (m.area < MinArea) { st.tiny++; continue; }
                st.masses++;
                areas.Add(m.area);
                thick.Add(m.thickness);
                st.maxArea = Math.Max(st.maxArea, m.area);
                if (m.Complete)
                {
                    st.complete++;
                    completeCells += m.area;
                    spans.Add(m.SpanX);
                    spans.Add(m.SpanZ);
                }
                else
                {
                    st.edge++;
                    int sides = 0;
                    for (int s = 0; s < 4; s++) if (m.contactsOn[s] > 0) sides++;
                    if (sides >= 2) st.corner++;
                }
            }
            if (spans.Count < 6)
                foreach (Mass m in masses)
                    if (!m.Complete && m.area >= MinArea) { spans.Add(m.SpanX); spans.Add(m.SpanZ); }
            areas.Sort(); thick.Sort(); spans.Sort();
            st.samples = spans.Count;
            st.medArea = Quantile(areas, 0.5f); st.p90Area = Quantile(areas, 0.9f);
            st.medThick = Quantile(thick, 0.5f); st.p90Thick = Quantile(thick, 0.9f);
            st.medSpan = Quantile(spans, 0.5f); st.p90Span = Quantile(spans, 0.9f);
            st.coverage = st.rockCells / (float)nf;
            st.completeCoverage = completeCells / (float)nf;

            foreach (Mass m in masses)
            {
                if (m.Complete) continue;
                float sum = 0f, wsum = 0f;
                for (int s = 0; s < 4; s++)
                {
                    if (m.contactsOn[s] == 0) continue;
                    float r = m.Reach(s, fw, fh);
                    float e = Mathf.Sqrt(r * Beyond(spans, r));
                    sum += e * m.contactsOn[s];
                    wsum += m.contactsOn[s];
                }
                m.extent = Mathf.Max(2.5f, sum / wsum);
                m.lateral = Mathf.Max(1.5f, m.thickness * 0.35f + 1f);

                double cx = m.sx / m.area, cz = m.sz / m.area;
                double vxx = m.sxx / m.area - cx * cx, vzz = m.szz / m.area - cz * cz, vxz = m.sxz / m.area - cx * cz;
                double phi = 0.5 * Math.Atan2(2 * vxz, vxx - vzz);
                double tr = vxx + vzz, det = vxx * vzz - vxz * vxz, disc = Math.Sqrt(Math.Max(0, tr * tr / 4 - det));
                double l1 = tr / 2 + disc, l2 = Math.Max(0.25, tr / 2 - disc);
                float elong = (float)Math.Sqrt(l1 / l2);
                float k = Mathf.Clamp01((elong - 1.3f) / 1.5f);
                m.lateral += 0.35f * m.extent * (1f - k);
                float ux = (float)Math.Cos(phi), uz = (float)Math.Sin(phi);
                for (int s = 0; s < 4; s++)
                {
                    float un = ux * NX[s] + uz * NZ[s], ul = ux * LX[s] + uz * LZ[s];
                    m.drift[s] = Mathf.Abs(un) < 0.25f ? 0f : Mathf.Clamp(ul / un * k, -1.2f, 1.2f);
                }
            }

            int WX = widthX, WZ = widthZ, dw = fw + 2 * WX, dh = fh + 2 * WZ, n = dw * dh;
            var res = new Result { kind = new byte[n], src = new int[n], stats = st };
            var best = new float[n];
            var second = new float[n];
            var owner = new int[n];
            var dMass = new float[n];
            var qMass = new int[n];
            for (int i = 0; i < n; i++) { best[i] = second[i] = -9f; owner[i] = -1; res.src[i] = -1; dMass[i] = float.MaxValue; }
            var touched = new List<int>();
            const float GMax = 1.35f, FlankJitter = 2.2f;
            var warpX = new float[n];
            var warpZ = new float[n];
            var jitter = new float[n];
            for (int i = 0; i < n; i++)
            {
                int x = i % dw - WX, z = i / dw - WZ;
                if (x >= 0 && z >= 0 && x < fw && z < fh) continue;
                warpX[i] = (Noise.Fbm(x * 0.045f, z * 0.045f, seed + 223) - 0.5f) * 3f;
                warpZ[i] = (Noise.Fbm(x * 0.045f + 17.3f, z * 0.045f - 9.1f, seed + 227) - 0.5f) * 3f;
                jitter[i] = (Noise.Fbm(x * 0.21f, z * 0.21f, seed + 229) - 0.5f) * 4f;
            }
            foreach (Mass m in masses)
            {
                if (m.Complete) continue;
                touched.Clear();
                float f = 1f / Mathf.Max(6f, m.extent * 0.9f);
                int ms = seed + 7919 * (m.id + 1);
                foreach (int c in m.contacts)
                {
                    int s = c >> 16, t = c & 0xFFFF;
                    int qx = s < 2 ? t : s == 2 ? 0 : fw - 1, qz = s >= 2 ? t : s == 0 ? 0 : fh - 1;
                    float drift = m.drift[s];
                    int depth = 0;
                    for (int d = 0; d < Math.Max(fw, fh); d++)
                    {
                        int x = qx - NX[s] * d + Mathf.RoundToInt(-drift * d * LX[s]);
                        int z = qz - NZ[s] * d + Mathf.RoundToInt(-drift * d * LZ[s]);
                        if (x < 0 || z < 0 || x >= fw || z >= fh || label[z * fw + x] != m.id) break;
                        depth++;
                    }
                    float A = Mathf.Max(2.5f, Mathf.Sqrt(depth * m.extent));
                    float B = m.lateral;
                    float amp = Mathf.Min(0.2f * m.extent, 10f);
                    int amax = Mathf.CeilToInt(A * GMax + amp) + 1;
                    int lmax = Mathf.CeilToInt(B * GMax + Mathf.Abs(drift) * amax + amp + FlankJitter * 2f) + 1;
                    for (int a = 1; a <= amax; a++)
                    {
                        for (int l = -lmax; l <= lmax; l++)
                        {
                            int x = qx + NX[s] * a + LX[s] * l, z = qz + NZ[s] * a + LZ[s] * l;
                            if (x < -WX || z < -WZ || x >= fw + WX || z >= fh + WZ) continue;
                            if (x >= 0 && z >= 0 && x < fw && z < fh) continue;
                            int along = s < 2 ? x : z, len = s < 2 ? fw : fh;
                            int over = along < 0 ? -along : along > len - 1 ? along - (len - 1) : 0;
                            float rate = 0.35f + 0.55f * Noise.Fbm(x * 0.09f, z * 0.09f, seed + 233);
                            float bEff = Mathf.Min(B, 0.5f + rate * (a - 1) + (0.4f + rate) * over);
                            int wi = (z + WZ) * dw + (x + WX);
                            float wamp = amp * Mathf.Clamp01((Mathf.Max(a, over) - 1) / 6f);
                            float aw = a + wamp * (warpX[wi] * NX[s] + warpZ[wi] * NZ[s]);
                            float lw = l + wamp * (warpX[wi] * LX[s] + warpZ[wi] * LZ[s]) + FlankJitter * Mathf.Clamp01((Mathf.Max(a, over) - 1) / 3f) * jitter[wi];
                            if (aw < 0.5f) continue;
                            float lat = lw - drift * Mathf.Max(0f, aw - 1f);
                            float da = aw / A, dl = lat / bEff;
                            float dn = Mathf.Sqrt(da * da + dl * dl);
                            if (dn > GMax) continue;
                            int i = (z + WZ) * dw + (x + WX);
                            if (dMass[i] == float.MaxValue) touched.Add(i);
                            if (dn < dMass[i]) { dMass[i] = dn; qMass[i] = qz * fw + qx; }
                        }
                    }
                }
                foreach (int i in touched)
                {
                    int x = i % dw - WX, z = i / dw - WZ;
                    float g = 0.7f + 0.65f * Rank(Noise.Natural(x * f, z * f, ms));
                    float mg = 1f - dMass[i] / g + (Noise.Fbm(x * 0.15f, z * 0.15f, seed + 191) - 0.5f) * 0.12f;
                    if (mg > best[i])
                    {
                        if (owner[i] != m.id) second[i] = best[i];
                        best[i] = mg; owner[i] = m.id; res.src[i] = qMass[i];
                    }
                    else if (mg > second[i]) second[i] = mg;
                    dMass[i] = float.MaxValue;
                }
            }

            st.bgCover = Mathf.Lerp(st.completeCoverage, st.coverage, 0.35f);
            float bgScale = Mathf.Clamp(Quantile(spans, 0.75f), 8f, 60f) * 1.2f;
            var bgNoise = new float[n];
            var all = new List<float>(n);
            for (int z = -WZ; z < fh + WZ; z++)
            {
                for (int x = -WX; x < fw + WX; x++)
                {
                    if (x >= 0 && z >= 0 && x < fw && z < fh) continue;
                    int i = (z + WZ) * dw + (x + WX);
                    bgNoise[i] = Noise.Natural(x / bgScale, z / bgScale, seed + 211);
                    all.Add(bgNoise[i]);
                }
            }
            all.Sort();
            float bgCut = st.bgCover <= 0f ? float.MinValue : all[Mathf.Clamp(Mathf.RoundToInt(st.bgCover * (all.Count - 1)), 0, all.Count - 1)];
            float spread = Mathf.Max(1e-4f, all[(int)(all.Count * 0.6f)] - all[(int)(all.Count * 0.4f)]);
            for (int z = -WZ; z < fh + WZ; z++)
            {
                for (int x = -WX; x < fw + WX; x++)
                {
                    if (x >= 0 && z >= 0 && x < fw && z < fh) continue;
                    int i = (z + WZ) * dw + (x + WX);
                    if (best[i] > 0f && !(second[i] > -0.1f && best[i] - second[i] < 0.15f))
                    {
                        res.kind[i] = 1;
                        st.continued++;
                        continue;
                    }
                    res.src[i] = -1;
                    if (best[i] > -0.35f || st.bgCover <= 0f) continue;
                    int dx = x < 0 ? -x : x >= fw ? x - fw + 1 : 0, dz = z < 0 ? -z : z >= fh ? z - fh + 1 : 0;
                    float fade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 16f, Mathf.Max(dx, dz)));
                    if (fade <= 0f) continue;
                    if (bgNoise[i] < bgCut - (1f - fade) * spread * 2f) { res.kind[i] = 2; st.background++; }
                }
            }

            for (int s = 0; s < 4; s++)
            {
                int len = s < 2 ? fw : fh, inward = s < 2 ? fh : fw;
                int first = s == 0 ? 0 : s == 1 ? (fh - 1) * fw : s == 2 ? 0 : fw - 1;
                int id = label[first];
                if (id < 0) continue;
                Mass m = masses[id];
                if (m.contactsOn[s] != len || m.area < nf / 4 || m.Reach(s, fw, fh) < inward / 2) continue;
                int width = s < 2 ? WZ : WX;
                for (int t = 0; t < len; t++)
                {
                    int qx = s < 2 ? t : s == 2 ? 0 : fw - 1;
                    int qz = s >= 2 ? t : s == 0 ? 0 : fh - 1;
                    for (int a = 1; a <= width; a++)
                    {
                        int x = qx + NX[s] * a, z = qz + NZ[s] * a;
                        int i = (z + WZ) * dw + x + WX;
                        if (res.kind[i] == 2) st.background--;
                        if (res.kind[i] != 1) st.continued++;
                        res.kind[i] = 1;
                        res.src[i] = qz * fw + qx;
                    }
                }
            }

            foreach (Mass m in masses)
                if (!m.Complete && m.area >= MinArea)
                    st.detail.Add($"mass {m.id}: area {m.area}, span {m.SpanX}x{m.SpanZ}, contacts S{m.contactsOn[0]} N{m.contactsOn[1]} W{m.contactsOn[2]} E{m.contactsOn[3]}, reach S{(m.contactsOn[0] > 0 ? m.Reach(0, fw, fh) : 0)} N{(m.contactsOn[1] > 0 ? m.Reach(1, fw, fh) : 0)} W{(m.contactsOn[2] > 0 ? m.Reach(2, fw, fh) : 0)} E{(m.contactsOn[3] > 0 ? m.Reach(3, fw, fh) : 0)}, thickness {m.thickness:F1}, extent {m.extent:F1}, lateral {m.lateral:F1}");
            st.ms = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        private static float Beyond(List<float> sorted, float r)
        {
            int first = sorted.BinarySearch(r + 0.5f);
            if (first < 0) first = ~first;
            int count = sorted.Count - first;
            if (count < 2) return 0.5f * r;
            float med = sorted[first + count / 2];
            return Mathf.Max(1f, med - r);
        }

        private static float Quantile(List<float> sorted, float q)
        {
            if (sorted.Count == 0) return 0f;
            return sorted[Mathf.Clamp(Mathf.RoundToInt(q * (sorted.Count - 1)), 0, sorted.Count - 1)];
        }

        private static float Rank(float v) => Mathf.Clamp01((v - 0.5f) * 2.6f + 0.5f);
    }
}
