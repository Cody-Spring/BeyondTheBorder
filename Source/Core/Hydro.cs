using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeyondTheBorder
{
    public static class FieldOps
    {
        private const double Inf = 1e20;

        public static float[] DistanceSq(bool[] seed, int w, int h)
        {
            var d = new double[w * h];
            int m = Math.Max(w, h);
            var f = new double[m];
            var g = new double[m];
            var v = new int[m];
            var z = new double[m + 1];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) f[x] = seed[y * w + x] ? 0 : Inf;
                Line(f, w, g, v, z);
                for (int x = 0; x < w; x++) d[y * w + x] = g[x];
            }
            var res = new float[w * h];
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++) f[y] = d[y * w + x];
                Line(f, h, g, v, z);
                for (int y = 0; y < h; y++) res[y * w + x] = (float)Math.Min(g[y], 1e18);
            }
            return res;
        }

        private static void Line(double[] f, int n, double[] d, int[] v, double[] z)
        {
            int k = 0;
            v[0] = 0; z[0] = double.NegativeInfinity; z[1] = double.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                double s = (f[q] + (double)q * q - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= z[k])
                {
                    k--;
                    s = (f[q] + (double)q * q - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                }
                k++;
                v[k] = q; z[k] = s; z[k + 1] = double.PositiveInfinity;
            }
            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q) k++;
                double dq = q - v[k];
                d[q] = dq * dq + f[v[k]];
            }
        }

        public static float[] Distance(bool[] seed, int w, int h)
        {
            float[] d = DistanceSq(seed, w, h);
            for (int i = 0; i < d.Length; i++) d[i] = Mathf.Sqrt(d[i]);
            return d;
        }

        public static float[] Signed(bool[] inside, int w, int h, float clamp)
        {
            int n = w * h;
            var outside = new bool[n];
            bool anyIn = false, anyOut = false;
            for (int i = 0; i < n; i++) { outside[i] = !inside[i]; anyIn |= inside[i]; anyOut |= !inside[i]; }
            var res = new float[n];
            if (!anyIn || !anyOut)
            {
                for (int i = 0; i < n; i++) res[i] = anyIn ? clamp : -clamp;
                return res;
            }
            float[] dOut = DistanceSq(outside, w, h), dIn = DistanceSq(inside, w, h);
            for (int i = 0; i < n; i++)
                res[i] = Mathf.Clamp(inside[i] ? Mathf.Sqrt(dOut[i]) : -Mathf.Sqrt(dIn[i]), -clamp, clamp);
            return res;
        }
    }

    public sealed class EdgeExtrapolator
    {
        private readonly int fw, fh;
        private readonly float[] c, gx, gz;

        public EdgeExtrapolator(float[] f, bool[] valid, int fw, int fh, float radius, float gmax, bool anchorEdge = false)
        {
            this.fw = fw; this.fh = fh;
            int slots = 2 * fw + 2 * fh;
            c = new float[slots]; gx = new float[slots]; gz = new float[slots];
            int R = Mathf.CeilToInt(radius);
            float inv2s2 = 1f / (2f * (radius * 0.5f) * (radius * 0.5f));
            for (int slot = 0; slot < slots; slot++)
            {
                Point(slot, out int px, out int pz);
                double s0 = 0, sx = 0, sz = 0, sxx = 0, szz = 0, sxz = 0, b0 = 0, bx = 0, bz = 0;
                for (int dz = -R; dz <= R; dz++)
                {
                    int z = pz + dz;
                    if (z < 0 || z >= fh) continue;
                    for (int dx = -R; dx <= R; dx++)
                    {
                        int x = px + dx;
                        if (x < 0 || x >= fw) continue;
                        int r2 = dx * dx + dz * dz;
                        if (r2 > R * R) continue;
                        int i = z * fw + x;
                        if (valid != null && !valid[i]) continue;
                        double w = Math.Exp(-r2 * inv2s2), v = f[i];
                        s0 += w; sx += w * dx; sz += w * dz; sxx += w * dx * dx; szz += w * dz * dz; sxz += w * dx * dz;
                        b0 += w * v; bx += w * v * dx; bz += w * v * dz;
                    }
                }
                if (s0 < 1e-6) continue;
                double ridge = 0.05 * s0;
                double a00 = s0, a01 = sx, a02 = sz, a11 = sxx + ridge, a12 = sxz, a22 = szz + ridge;
                double det = a00 * (a11 * a22 - a12 * a12) - a01 * (a01 * a22 - a12 * a02) + a02 * (a01 * a12 - a11 * a02);
                double cc, cx, cz;
                if (Math.Abs(det) < 1e-9) { cc = b0 / s0; cx = cz = 0; }
                else
                {
                    cc = (b0 * (a11 * a22 - a12 * a12) - a01 * (bx * a22 - a12 * bz) + a02 * (bx * a12 - a11 * bz)) / det;
                    cx = (a00 * (bx * a22 - a12 * bz) - b0 * (a01 * a22 - a12 * a02) + a02 * (a01 * bz - bx * a02)) / det;
                    cz = (a00 * (a11 * bz - bx * a12) - a01 * (a01 * bz - bx * a02) + b0 * (a01 * a12 - a11 * a02)) / det;
                }
                double gm = Math.Sqrt(cx * cx + cz * cz);
                if (gm > gmax) { cx *= gmax / gm; cz *= gmax / gm; }
                if (anchorEdge && (valid == null || valid[pz * fw + px]))
                {
                    float fv = f[pz * fw + px];
                    cc = (fv > 0f) != (cc > 0.0) ? 0.5 * fv : 0.5 * cc + 0.5 * fv;
                }
                c[slot] = (float)cc; gx[slot] = (float)cx; gz[slot] = (float)cz;
            }
        }

        private void Point(int slot, out int px, out int pz)
        {
            if (slot < fw) { px = slot; pz = 0; }
            else if (slot < 2 * fw) { px = slot - fw; pz = fh - 1; }
            else if (slot < 2 * fw + fh) { px = 0; pz = slot - 2 * fw; }
            else { px = fw - 1; pz = slot - 2 * fw - fh; }
        }

        public float Eval(int x, int z, out float dist)
        {
            int px = x < 0 ? 0 : x >= fw ? fw - 1 : x, pz = z < 0 ? 0 : z >= fh ? fh - 1 : z;
            int slot = pz == 0 ? px : pz == fh - 1 ? fw + px : px == 0 ? 2 * fw + pz : 2 * fw + fh + pz;
            float dx = x - px, dz = z - pz;
            dist = Mathf.Sqrt(dx * dx + dz * dz);
            return c[slot] + gx[slot] * dx + gz[slot] * dz;
        }
    }

    public sealed class HydroInput
    {
        public int fw, fh, wdx, wdz, seed;
        public byte[] family;
        public bool[] deep;
        public float[] flowX, flowZ;
        public bool oceanDeep, riverDeep;
    }

    public sealed class RiverPath
    {
        public readonly List<Vector2> p = new List<Vector2>();
        public readonly List<float> wl = new List<float>(), wr = new List<float>();
        public readonly List<float> dh = new List<float>();
        public int flowDir = 1;
        public float flowMag, meanHalf, curvStd;
        public float deepCover, deepMargin;
        public int frameStations, extStart, extEnd;
        public string startEnd = "", endEnd = "";
    }

    public sealed class HydroResult
    {
        public const byte None = 0, OceanShallow = 1, OceanDeep = 2, RiverShallow = 3, RiverDeep = 4;
        public byte[] kind;
        public bool[] oceanModel;
        public float[] flowX, flowZ;
        public readonly List<RiverPath> rivers = new List<RiverPath>();
        public float islandScale;
        public float shelf = -1f, minDeep = -1f;
        public int oceanCells, deepCells, riverCells, riverDropped;
        public double ms;
        public string Info()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"hydrology: ocean {oceanCells} exterior cells ({deepCells} deep, shelf {shelf:F1}, deep from {minDeep:F1}), river {riverCells} cells, {riverDropped} isolated dropped, {ms:F1} ms;");
            if (islandScale > 0) sb.Append($" island scale {islandScale:F1};");
            foreach (RiverPath r in rivers)
                sb.Append($" river {r.frameStations} stations + {r.extStart}/{r.extEnd} extended ({r.startEnd}/{r.endEnd}), half width {r.meanHalf:F1}, deep cover {r.deepCover:F2} margin {r.deepMargin:F1}, flow {r.flowMag:F2} dir {r.flowDir}, curvature sd {r.curvStd:F3};");
            return sb.ToString();
        }
    }

    public static class Hydro
    {
        public static HydroResult Run(HydroInput g)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int fw = g.fw, fh = g.fh, wdx = g.wdx, wdz = g.wdz, dw = fw + 2 * wdx, dh = fh + 2 * wdz, n = dw * dh, fn = fw * fh;
            var r = new HydroResult { kind = new byte[n], flowX = new float[n], flowZ = new float[n] };
            var ocean = new bool[n];
            Coast(g, r, ocean);
            Rivers(g, r, ocean);
            for (int i = 0; i < n; i++)
            {
                byte k = r.kind[i];
                if (k == HydroResult.OceanShallow || k == HydroResult.OceanDeep) r.oceanCells++;
                if (k == HydroResult.OceanDeep) r.deepCells++;
                if (k == HydroResult.RiverShallow || k == HydroResult.RiverDeep) r.riverCells++;
            }
            r.ms = sw.Elapsed.TotalMilliseconds;
            return r;
        }

        private static bool InFrame(HydroInput g, int x, int z) => x >= 0 && z >= 0 && x < g.fw && z < g.fh;


        // A single headland or a river delta should still use the continental fit.
        // Count separated masses in the surface frame, ignoring tiny offshore rocks.
        private static float IslandScale(HydroInput g, bool[] sea, int seaCells)
        {
            int w = g.fw, h = g.fh, land = sea.Length - seaCells;
            if (seaCells < sea.Length * 0.35f || land < 120) return 0;
            int sides = 0;
            for (int x = 0; x < w; x++)
            {
                if (sea[x]) sides |= 1;
                if (sea[sea.Length - w + x]) sides |= 2;
            }
            for (int i = 0; i < sea.Length; i += w)
            {
                if (sea[i]) sides |= 4;
                if (sea[i + w - 1]) sides |= 8;
            }
            if (System.Numerics.BitOperations.PopCount((uint)sides) < 3) return 0;

            var seen = (bool[])sea.Clone();
            var queue = new int[sea.Length];
            int masses = 0, enclosed = 0, perimeter = 0, largest = 0;
            for (int i = 0; i < sea.Length; i++)
            {
                if (seen[i]) continue;
                seen[i] = true;
                queue[0] = i;
                int end = 1;
                bool touchesEdge = false;
                for (int k = 0; k < end; k++)
                {
                    int p = queue[k];
                    if (p < w || p >= sea.Length - w || p % w == 0 || p % w == w - 1) touchesEdge = true;
                    if (p % w != 0) Visit(p - 1);
                    if (p % w != w - 1) Visit(p + 1);
                    if (p >= w) Visit(p - w);
                    if (p + w < sea.Length) Visit(p + w);
                }
                if (end >= Math.Max(40, land / 100))
                {
                    masses++;
                    if (!touchesEdge) enclosed++;
                }
                largest = Math.Max(largest, end);

                void Visit(int p)
                {
                    if (sea[p]) perimeter++;
                    else if (!seen[p]) { seen[p] = true; queue[end++] = p; }
                }
            }
            if (masses < 3 || (enclosed == 0 && masses < 5) || largest > land * 0.85f) return 0;
            return Mathf.Clamp(4f * land / perimeter, 12f, 48f);
        }

        // Use the observed land fraction and shoreline density to set the contour
        // and wavelength. Only the immediate seam follows the edge tangent.
        private static void Islands(HydroInput g, HydroResult r, bool[] ocean, float[] phi, float scale, float landShare)
        {
            int dw = g.fw + 2 * g.wdx;
            var edge = new EdgeExtrapolator(phi, null, g.fw, g.fh, 7f, 1f, true);
            var field = new float[ocean.Length];
            var bins = new int[1024];
            int count = 0;
            for (int i = 0; i < ocean.Length; i++)
            {
                int x = i % dw - g.wdx, z = i / dw - g.wdz;
                if (InFrame(g, x, z)) continue;
                r.oceanModel[i] = true;
                float u = x / scale, v = z / scale;
                float value = 0.85f * Noise.Natural(u, v, g.seed + 1311)
                    + 0.15f * Noise.Rounded(u - v, u + v, g.seed + 1315);
                field[i] = value;
                bins[Math.Min(1023, (int)(1024 * value))]++;
                count++;
            }
            // Keep channels open even when a large central island dominates the sample.
            float contour = Quantile(bins, count, Math.Min(0.42f, landShare));
            for (int i = 0; i < ocean.Length; i++)
            {
                int x = i % dw - g.wdx, z = i / dw - g.wdz;
                if (InFrame(g, x, z)) continue;
                float near = edge.Eval(x, z, out float d);
                // Distant open water carries no usable tangent. Bound its influence
                // and vary the transition width so it cannot cut a rectangular moat.
                float reach = scale * (0.35f + 1.3f * Noise.Rounded(2f * x / scale, 2f * z / scale, g.seed + 1313));
                float limit = 0.35f * scale;
                near = Mathf.Clamp(near, -limit, limit);
                float t = Mathf.Clamp01(d / reach);
                t = t * t * (3f - 2f * t);
                float far = (field[i] - contour) * scale * 2.6f;
                ocean[i] = Mathf.Lerp(near, far, t) > 0;
            }
        }

        private static float Quantile(int[] bins, int count, float fraction)
        {
            int target = (int)(count * fraction), bin = 0;
            while (bin < bins.Length - 1 && target >= bins[bin]) target -= bins[bin++];
            return bin / (float)bins.Length;
        }

        // In island chains the deep water forms pockets between shoals. A single
        // shelf width can classify the entire observed sea as shallow.
        private static void IslandDepth(HydroInput g, HydroResult r, bool[] ocean, float[] shore,
            EdgeExtrapolator edge, float scale, float deepShare)
        {
            int dw = g.fw + 2 * g.wdx;
            var field = new float[ocean.Length];
            var bins = new int[1024];
            int count = 0;
            for (int i = 0; i < ocean.Length; i++)
            {
                if (!r.oceanModel[i] || !ocean[i]) continue;
                int x = i % dw - g.wdx, z = i / dw - g.wdz;
                float basin = Noise.Rounded(x / scale, z / scale, g.seed + 1337);
                float clearance = Mathf.Clamp01((shore[i] - r.minDeep) / (0.45f * scale));
                float v = basin * (0.5f + 0.5f * clearance);
                field[i] = v;
                bins[Math.Min(1023, (int)(1024 * v))]++;
                count++;
            }
            float contour = Quantile(bins, count, 1f - deepShare);
            var deep = new bool[ocean.Length];
            for (int z = 0; z < g.fh; z++)
                for (int x = 0; x < g.fw; x++)
                {
                    int f = z * g.fw + x;
                    deep[(z + g.wdz) * dw + x + g.wdx] = g.family[f] == 3 && g.deep[f];
                }
            for (int i = 0; i < ocean.Length; i++)
            {
                if (!r.oceanModel[i] || !ocean[i]) continue;
                int x = i % dw - g.wdx, z = i / dw - g.wdz;
                float near = edge.Eval(x, z, out float d);
                float far = (field[i] - contour) * scale;
                near = Mathf.Clamp(near, -6f, 6f);
                float t = Mathf.Clamp01(d / (10f + 10f * Noise.Rounded(2f * x / scale, 2f * z / scale, g.seed + 1341)));
                deep[i] = shore[i] >= r.minDeep && Mathf.Lerp(near, far, t * t * (3f - 2f * t)) > 0;
            }
            Despeckle(g, deep, 16, positivesOnly: true);
            for (int i = 0; i < ocean.Length; i++)
                if (r.oceanModel[i] && ocean[i])
                    r.kind[i] = deep[i] ? HydroResult.OceanDeep : HydroResult.OceanShallow;
        }

        private static void Coast(HydroInput g, HydroResult r, bool[] ocean)
        {
            int fw = g.fw, fh = g.fh, wdx = g.wdx, wdz = g.wdz, dw = fw + 2 * wdx, dh = fh + 2 * wdz, n = dw * dh, fn = fw * fh;
            var sea = new bool[fn];
            int seaCells = 0;
            for (int i = 0; i < fn; i++) if (g.family[i] == 3) { sea[i] = true; seaCells++; }
            for (int z = 0; z < fh; z++)
                for (int x = 0; x < fw; x++)
                    ocean[(z + wdz) * dw + x + wdx] = sea[z * fw + x];
            if (seaCells == 0) return;
            r.oceanModel = new bool[n];

            float[] phi = FieldOps.Signed(sea, fw, fh, 48f);
            float scale = r.islandScale = IslandScale(g, sea, seaCells);
            if (scale > 0)
                Islands(g, r, ocean, phi, scale, (fn - seaCells) / (float)fn);
            else
            {
                var nearC = new EdgeExtrapolator(phi, null, fw, fh, 12f, 1f);
                var broad = new EdgeExtrapolator(phi, null, fw, fh, 48f, 1f);
                for (int i = 0; i < n; i++)
                {
                    int x = i % dw - wdx, z = i / dw - wdz;
                    if (InFrame(g, x, z)) continue;
                    r.oceanModel[i] = true;
                    float vn = nearC.Eval(x, z, out float d), vb = broad.Eval(x, z, out _);
                    float w = Mathf.Exp(-(d / 18f) * (d / 18f));
                    float v = w * vn + (1f - w) * vb;
                    float amp = Mathf.Min(14f, d * 0.15f);
                    v += amp * (Noise.Natural(x * 0.016f, z * 0.016f, g.seed + 1301) - 0.5f) * 2.2f;
                    ocean[i] = v > 0f;
                }
            }
            Despeckle(g, ocean, 40);

            var shoreSeed = new bool[n];
            for (int i = 0; i < n; i++) shoreSeed[i] = !ocean[i];
            float[] shore = FieldOps.Distance(shoreSeed, dw, dh);
            int deepCount = 0;
            for (int i = 0; i < fn; i++) if (sea[i] && g.deep[i]) deepCount++;
            EdgeExtrapolator dext = null;
            float shelf = 0f, minDeep = 0f;
            if (deepCount > 0 && g.oceanDeep)
            {
                var frameShore = FieldOps.Distance(Invert(sea), fw, fh);
                var deepMask = new bool[fn];
                for (int i = 0; i < fn; i++) deepMask[i] = sea[i] && g.deep[i];
                dext = new EdgeExtrapolator(FieldOps.Signed(deepMask, fw, fh, 24f), null, fw, fh, 12f, 1f, scale > 0);
                if (scale > 0)
                {
                    r.minDeep = float.MaxValue;
                    for (int i = 0; i < fn; i++)
                        if (deepMask[i]) r.minDeep = Math.Min(r.minDeep, frameShore[i]);
                    IslandDepth(g, r, ocean, shore, dext, scale, deepCount / (float)seaCells);
                    return;
                }
                int maxD = 0;
                for (int i = 0; i < fn; i++) if (sea[i]) maxD = Math.Max(maxD, Mathf.CeilToInt(frameShore[i]));
                var deepAt = new int[maxD + 2];
                var shallowAt = new int[maxD + 2];
                minDeep = float.MaxValue;
                for (int i = 0; i < fn; i++)
                {
                    if (!sea[i]) continue;
                    int b = Mathf.Clamp(Mathf.CeilToInt(frameShore[i]), 0, maxD + 1);
                    if (g.deep[i]) { deepAt[b]++; minDeep = Mathf.Min(minDeep, frameShore[i]); } else shallowAt[b]++;
                }
                int best = 0, bestErr = int.MaxValue;
                for (int t = 0; t <= maxD + 1; t++)
                {
                    int err = 0;
                    for (int b = 0; b <= maxD + 1; b++) err += b <= t ? deepAt[b] : shallowAt[b];
                    if (err < bestErr) { bestErr = err; best = t; }
                }
                shelf = best + 0.5f;
                r.shelf = shelf; r.minDeep = minDeep;
            }
            for (int i = 0; i < n; i++)
            {
                int x = i % dw - wdx, z = i / dw - wdz;
                if (InFrame(g, x, z) || !ocean[i]) continue;
                bool deep = false;
                if (dext != null && shore[i] >= minDeep)
                {
                    float near = dext.Eval(x, z, out float d);
                    float far = shore[i] - shelf + 3.5f * (Noise.Natural(x * 0.03f, z * 0.03f, g.seed + 1307) - 0.5f) * 2f;
                    float w = Mathf.Exp(-(d / 10f) * (d / 10f));
                    deep = w * near + (1f - w) * far > 0f;
                }
                r.kind[i] = deep ? HydroResult.OceanDeep : HydroResult.OceanShallow;
            }
        }

        private static bool[] Invert(bool[] a)
        {
            var b = new bool[a.Length];
            for (int i = 0; i < a.Length; i++) b[i] = !a[i];
            return b;
        }

        private static void Despeckle(HydroInput g, bool[] ocean, int minSize, bool positivesOnly = false)
        {
            int dw = g.fw + 2 * g.wdx, dh = g.fh + 2 * g.wdz, n = dw * dh;
            var seen = new bool[n];
            var cells = new List<int>();
            var stack = new Stack<int>();
            for (int s = 0; s < n; s++)
            {
                if (seen[s] || (positivesOnly && !ocean[s])) continue;
                int sx0 = s % dw - g.wdx, sz0 = s / dw - g.wdz;
                if (InFrame(g, sx0, sz0)) { seen[s] = true; continue; }
                bool val = ocean[s], anchored = false;
                cells.Clear();
                seen[s] = true; stack.Push(s);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), x = i % dw, z = i / dw;
                    cells.Add(i);
                    if (x == 0 || z == 0 || x == dw - 1 || z == dh - 1) anchored = true;
                    for (int o = 0; o < 4; o++)
                    {
                        int nx = x + (o == 0 ? 1 : o == 1 ? -1 : 0), nz = z + (o == 2 ? 1 : o == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= dw || nz >= dh) continue;
                        int j = nz * dw + nx;
                        if (ocean[j] != val) continue;
                        if (InFrame(g, nx - g.wdx, nz - g.wdz)) { anchored = true; continue; }
                        if (!seen[j]) { seen[j] = true; stack.Push(j); }
                    }
                }
                if (anchored || cells.Count >= minSize) continue;
                foreach (int i in cells) ocean[i] = !val;
            }
        }


        private struct Station
        {
            public Vector2 p;
            public float wl, wr;
            public float deep;
        }

        private enum End { None, Exit, Mouth, Dead }

        private static void Rivers(HydroInput g, HydroResult r, bool[] ocean)
        {
            int fw = g.fw, fh = g.fh, fn = fw * fh, wdx = g.wdx, wdz = g.wdz, dw = fw + 2 * wdx, dh = fh + 2 * wdz, n = dw * dh;
            var comp = new int[fn];
            for (int i = 0; i < fn; i++) comp[i] = -1;
            var sizes = new List<int>();
            var stack = new Stack<int>();
            for (int s = 0; s < fn; s++)
            {
                if (g.family[s] != 2 || comp[s] >= 0) continue;
                int id = sizes.Count, size = 0;
                comp[s] = id; stack.Push(s);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), x = i % fw, z = i / fw;
                    size++;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                            int j = nz * fw + nx;
                            if (g.family[j] == 2 && comp[j] < 0) { comp[j] = id; stack.Push(j); }
                        }
                }
                sizes.Add(size);
            }
            if (sizes.Count == 0) return;

            var notRiver = new bool[fn];
            for (int i = 0; i < fn; i++) notRiver[i] = g.family[i] != 2;
            float[] inner = FieldOps.Distance(notRiver, fw, fh);

            var claimed = new bool[n];
            var best = new float[n];
            for (int id = 0; id < sizes.Count; id++)
            {
                if (sizes[id] < 12) continue;
                bool touches = false;
                for (int t = 0; t < fw && !touches; t++) touches = comp[t] == id || comp[(fh - 1) * fw + t] == id;
                for (int t = 0; t < fh && !touches; t++) touches = comp[t * fw] == id || comp[t * fw + fw - 1] == id;
                if (!touches) continue;

                int seedCell = -1;
                float seedD = -1f;
                for (int i = 0; i < fn; i++) if (comp[i] == id && inner[i] > seedD) { seedD = inner[i]; seedCell = i; }
                var paths = new List<RiverPath>();
                RiverPath main = TraceMain(g, comp, id, seedCell, seedD, inner);
                if (main != null) paths.Add(main);
                foreach (Vector2 cross in Crossings(g, comp, id))
                {
                    bool covered = false;
                    foreach (RiverPath p in paths)
                        for (int k = 0; k < p.p.Count && !covered; k++)
                            covered = (p.p[k] - cross).sqrMagnitude <= Sq(Mathf.Max(p.wl[k], p.wr[k]) + 3f);
                    if (covered) continue;
                    RiverPath b = TraceBranch(g, comp, id, cross, paths, seedD);
                    if (b != null) paths.Add(b);
                }
                foreach (RiverPath p in paths)
                {
                    Stats(g, comp, id, p);
                    Extend(g, p, ocean, true);
                    Extend(g, p, ocean, false);
                    Rasterize(g, r, p, ocean, claimed, best);
                    r.rivers.Add(p);
                }
            }

            for (int side = 0; side < 4; side++)
            {
                int len = side < 2 ? fw : fh;
                for (int t = 0; t < len; t++)
                {
                    int fx = side < 2 ? t : side == 2 ? 0 : fw - 1, fz = side >= 2 ? t : side == 0 ? 0 : fh - 1;
                    int f = fz * fw + fx;
                    if (g.family[f] != 2) continue;
                    int ex = fx + (side == 2 ? -1 : side == 3 ? 1 : 0), ez = fz + (side == 0 ? -1 : side == 1 ? 1 : 0);
                    int i = (ez + wdz) * dw + ex + wdx;
                    if (ocean[i] || r.kind[i] == HydroResult.RiverShallow || r.kind[i] == HydroResult.RiverDeep) continue;
                    r.kind[i] = g.deep[f] && g.riverDeep ? HydroResult.RiverDeep : HydroResult.RiverShallow;
                    r.flowX[i] = g.flowX[f]; r.flowZ[i] = g.flowZ[f];
                }
            }

            var keep = new bool[n];
            var q = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                if (!IsRiver(r.kind[i])) continue;
                int x = i % dw - wdx, z = i / dw - wdz;
                for (int o = 0; o < 4 && !keep[i]; o++)
                {
                    int nx = x + (o == 0 ? 1 : o == 1 ? -1 : 0), nz = z + (o == 2 ? 1 : o == 3 ? -1 : 0);
                    if (InFrame(g, nx, nz) && g.family[nz * fw + nx] == 2) { keep[i] = true; q.Enqueue(i); }
                }
            }
            while (q.Count > 0)
            {
                int i = q.Dequeue(), x = i % dw, z = i / dw;
                for (int o = 0; o < 4; o++)
                {
                    int nx = x + (o == 0 ? 1 : o == 1 ? -1 : 0), nz = z + (o == 2 ? 1 : o == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= dw || nz >= dh) continue;
                    int j = nz * dw + nx;
                    if (!keep[j] && IsRiver(r.kind[j])) { keep[j] = true; q.Enqueue(j); }
                }
            }
            for (int i = 0; i < n; i++)
                if (IsRiver(r.kind[i]) && !keep[i]) { r.kind[i] = HydroResult.None; r.flowX[i] = r.flowZ[i] = 0f; r.riverDropped++; }
        }

        private static bool IsRiver(byte k) => k == HydroResult.RiverShallow || k == HydroResult.RiverDeep;
        private static float Sq(float v) => v * v;

        private static List<Vector2> Crossings(HydroInput g, int[] comp, int id)
        {
            var res = new List<Vector2>();
            int fw = g.fw, fh = g.fh;
            for (int side = 0; side < 4; side++)
            {
                int len = side < 2 ? fw : fh, start = -1;
                for (int t = 0; t <= len; t++)
                {
                    bool on = false;
                    if (t < len)
                    {
                        int x = side < 2 ? t : side == 2 ? 0 : fw - 1, z = side >= 2 ? t : side == 0 ? 0 : fh - 1;
                        on = comp[z * fw + x] == id;
                    }
                    if (on && start < 0) start = t;
                    if (!on && start >= 0)
                    {
                        float m = (start + t) * 0.5f;
                        res.Add(side < 2 ? new Vector2(m, side == 0 ? 0.5f : fh - 0.5f) : new Vector2(side == 2 ? 0.5f : fw - 0.5f, m));
                        start = -1;
                    }
                }
            }
            return res;
        }

        private static Vector2 FlowAt(HydroInput g, int[] comp, int id, Vector2 p)
        {
            int cx = Mathf.FloorToInt(p.x), cz = Mathf.FloorToInt(p.y);
            float fx = 0f, fz = 0f;
            int k = 0;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (!InFrame(g, x, z)) continue;
                    int i = z * g.fw + x;
                    if (comp[i] != id) continue;
                    fx += g.flowX[i]; fz += g.flowZ[i]; k++;
                }
            return k == 0 ? Vector2.zero : new Vector2(fx / k, fz / k);
        }

        private static bool InRiver(HydroInput g, int[] comp, int id, int x, int z) => InFrame(g, x, z) && comp[z * g.fw + x] == id;

        private static float Chord(HydroInput g, int[] comp, int id, Vector2 p, Vector2 u, out bool cut, out int deep, out int cells)
        {
            cut = false; deep = 0; cells = 0;
            int lastCell = int.MinValue;
            for (float t = 0f; t < 60f; t += 0.5f)
            {
                Vector2 q = p + u * t;
                int x = Mathf.FloorToInt(q.x), z = Mathf.FloorToInt(q.y);
                if (!InFrame(g, x, z)) { cut = true; return t; }
                if (comp[z * g.fw + x] != id) return Mathf.Max(0.5f, t);
                int ci = z * g.fw + x;
                if (ci != lastCell) { lastCell = ci; cells++; if (g.deep[ci]) deep++; }
            }
            cut = true;
            return 60f;
        }

        private static List<Station> March(HydroInput g, int[] comp, int id, Vector2 pos, Vector2 tan, float sign, ref float halfTyp, out End end, List<RiverPath> stopAt)
        {
            var list = new List<Station>();
            int maxSteps = 3 * (g.fw + g.fh);
            end = End.Dead;
            var visits = new Dictionary<int, int>();
            for (int step = 0; step < maxSteps; step++)
            {
                Vector2 nl = new Vector2(-tan.y, tan.x);
                float L = Chord(g, comp, id, pos, nl, out bool cutL, out int dL, out int cL);
                float R = Chord(g, comp, id, pos, -nl, out bool cutR, out int dR, out int cR);
                float shift;
                if (!cutL && !cutR) { shift = (L - R) * 0.5f; halfTyp = Mathf.Lerp(halfTyp, (L + R) * 0.5f, 0.15f); }
                else if (cutL && !cutR) shift = halfTyp - R;
                else if (!cutL && cutR) shift = L - halfTyp;
                else shift = 0f;
                shift = Mathf.Clamp(shift * 0.6f, -1.5f, 1.5f);
                pos += nl * shift;
                var st = new Station { p = pos, wl = cutL ? float.NaN : L - shift, wr = cutR ? float.NaN : R + shift, deep = cutL || cutR ? float.NaN : (dL + dR) / (float)Mathf.Max(1, cL + cR) };
                list.Add(st);
                if (pos.x < -1.5f || pos.y < -1.5f || pos.x > g.fw + 1.5f || pos.y > g.fh + 1.5f) { end = End.Exit; break; }
                if (stopAt != null && step > 2)
                {
                    bool joined = false;
                    foreach (RiverPath p in stopAt)
                        for (int k = 0; k < p.p.Count && !joined; k++) joined = (p.p[k] - pos).sqrMagnitude <= Sq(halfTyp);
                    if (joined) { end = End.None; break; }
                }
                Vector2 f = FlowAt(g, comp, id, pos) * sign;
                if (f.magnitude > 0.15f)
                {
                    Vector2 fn = f.normalized;
                    if (Vector2.Dot(fn, tan) > -0.2f) tan = (tan * 0.7f + fn * 0.3f).normalized;
                }
                Vector2 next = pos + tan;
                int nx = Mathf.FloorToInt(next.x), nz = Mathf.FloorToInt(next.y);
                if (InFrame(g, nx, nz) && comp[nz * g.fw + nx] != id)
                {
                    bool sea = false;
                    for (int dz = -2; dz <= 2 && !sea; dz++)
                        for (int dx = -2; dx <= 2 && !sea; dx++)
                            sea = InFrame(g, nx + dx, nz + dz) && g.family[(nz + dz) * g.fw + nx + dx] == 3;
                    if (sea) { end = End.Mouth; break; }
                    bool found = false;
                    for (float o = 0.5f; o <= 3f && !found; o += 0.5f)
                        for (int sgn = -1; sgn <= 1 && !found; sgn += 2)
                        {
                            Vector2 c = next + nl * (o * sgn);
                            if (InRiver(g, comp, id, Mathf.FloorToInt(c.x), Mathf.FloorToInt(c.y))) { next = c; found = true; }
                        }
                    if (!found) { end = End.Dead; break; }
                    tan = (next - pos).normalized;
                }
                pos = next;
                int key = Mathf.FloorToInt(pos.y) * 4096 + Mathf.FloorToInt(pos.x);
                visits.TryGetValue(key, out int v);
                if (v >= 2) { end = End.Dead; break; }
                visits[key] = v + 1;
            }
            return list;
        }

        private static RiverPath TraceMain(HydroInput g, int[] comp, int id, int seedCell, float seedD, float[] inner)
        {
            var start = new Vector2(seedCell % g.fw + 0.5f, seedCell / g.fw + 0.5f);
            Vector2 f = FlowAt(g, comp, id, start);
            Vector2 tan;
            if (f.magnitude > 0.15f) tan = f.normalized;
            else
            {
                double sx = 0, sz = 0, sxx = 0, szz = 0, sxz = 0; int k = 0;
                for (int i = 0; i < comp.Length; i++)
                {
                    if (comp[i] != id) continue;
                    double x = i % g.fw, z = i / g.fw;
                    sx += x; sz += z; sxx += x * x; szz += z * z; sxz += x * z; k++;
                }
                double mx = sx / k, mz = sz / k, vxx = sxx / k - mx * mx, vzz = szz / k - mz * mz, vxz = sxz / k - mx * mz;
                double phi = 0.5 * Math.Atan2(2 * vxz, vxx - vzz);
                tan = new Vector2((float)Math.Cos(phi), (float)Math.Sin(phi));
            }
            float half = Mathf.Max(1f, seedD);
            List<Station> down = March(g, comp, id, start, tan, 1f, ref half, out End endDown, null);
            float half2 = Mathf.Max(1f, seedD);
            List<Station> up = March(g, comp, id, start, -tan, -1f, ref half2, out End endUp, null);
            var path = new RiverPath();
            var all = new List<Station>();
            for (int k = up.Count - 1; k >= 1; k--) all.Add(up[k]);
            all.AddRange(down);
            if (all.Count < 3) return null;
            Fill(path, all, (half + half2) * 0.5f);
            path.startEnd = endUp.ToString();
            path.endEnd = endDown.ToString();
            return path;
        }

        private static RiverPath TraceBranch(HydroInput g, int[] comp, int id, Vector2 cross, List<RiverPath> others, float seedD)
        {
            Vector2 inward;
            if (cross.y < 1f) inward = new Vector2(0, 1);
            else if (cross.y > g.fh - 1f) inward = new Vector2(0, -1);
            else if (cross.x < 1f) inward = new Vector2(1, 0);
            else inward = new Vector2(-1, 0);
            Vector2 f = FlowAt(g, comp, id, cross);
            float sign = Vector2.Dot(f, inward) >= 0f ? 1f : -1f;
            float half = Mathf.Max(1f, seedD * 0.7f);
            List<Station> st = March(g, comp, id, cross, inward, sign, ref half, out End end, others);
            if (st.Count < 3) return null;
            st.Reverse();
            var path = new RiverPath();
            Fill(path, st, half);
            path.startEnd = end.ToString();
            path.endEnd = "Exit";
            path.flowDir = sign > 0f ? -1 : 1;
            return path;
        }

        private static void Fill(RiverPath path, List<Station> st, float halfTyp)
        {
            var pts = new Vector2[st.Count];
            for (int k = 0; k < st.Count; k++) pts[k] = st[k].p;
            for (int it = 0; it < 3; it++)
            {
                var nxt = (Vector2[])pts.Clone();
                for (int k = 2; k < pts.Length - 2; k++)
                    nxt[k] = (pts[k - 2] + pts[k - 1] * 2f + pts[k] * 3f + pts[k + 1] * 2f + pts[k + 2]) / 9f;
                pts = nxt;
            }
            for (int k = 0; k < st.Count; k++)
            {
                path.p.Add(pts[k]);
                path.wl.Add(float.IsNaN(st[k].wl) ? halfTyp : st[k].wl);
                path.wr.Add(float.IsNaN(st[k].wr) ? halfTyp : st[k].wr);
            }
            path.meanHalf = halfTyp;
            path.frameStations = st.Count;
            int valid = 0;
            var margins = new List<float>();
            var core = new float[st.Count];
            for (int k = 0; k < st.Count; k++)
            {
                core[k] = float.NaN;
                if (float.IsNaN(st[k].deep)) continue;
                valid++;
                float h = (st[k].wl + st[k].wr) * 0.5f;
                core[k] = st[k].deep * h;
                if (st[k].deep > 0f) margins.Add(h - core[k]);
            }
            for (int k = 0; k < st.Count; k++)
            {
                float v = 0f;
                if (!float.IsNaN(core[k])) v = core[k];
                else
                    for (int o = 1; o < st.Count; o++)
                    {
                        if (k - o >= 0 && !float.IsNaN(core[k - o])) { v = core[k - o]; break; }
                        if (k + o < st.Count && !float.IsNaN(core[k + o])) { v = core[k + o]; break; }
                    }
                path.dh.Add(v);
            }
            margins.Sort();
            path.deepCover = valid > 0 ? margins.Count / (float)valid : 0f;
            path.deepMargin = margins.Count > 0 ? margins[margins.Count / 2] : 0f;
            float deepSum = 0f; int deepN = 0;
            foreach (Station s in st) if (!float.IsNaN(s.wl) && !float.IsNaN(s.wr)) { deepSum += (s.wl + s.wr) * 0.5f; deepN++; }
            if (deepN >= 3) path.meanHalf = deepSum / deepN;
        }

        private static void Stats(HydroInput g, int[] comp, int id, RiverPath p)
        {
            int m = p.p.Count;
            float agree = 0f;
            var mags = new List<float>();
            var curv = new List<float>();
            for (int k = 0; k < m; k++)
            {
                Vector2 t = Tangent(p, k);
                Vector2 f = FlowAt(g, comp, id, p.p[k]);
                if (f.magnitude > 0.1f) { mags.Add(f.magnitude); agree += Vector2.Dot(f.normalized, t); }
                if (k > 0 && k < m - 1)
                {
                    float a0 = Mathf.Atan2(Tangent(p, k - 1).y, Tangent(p, k - 1).x), a1 = Mathf.Atan2(Tangent(p, k + 1).y, Tangent(p, k + 1).x);
                    float ds = Mathf.Max(0.5f, (p.p[k + 1] - p.p[k - 1]).magnitude);
                    curv.Add(Mathf.DeltaAngle(a0 * Mathf.Rad2Deg, a1 * Mathf.Rad2Deg) * Mathf.Deg2Rad / ds);
                }
            }
            mags.Sort();
            p.flowMag = mags.Count > 0 ? mags[mags.Count / 2] : 0f;
            if (mags.Count >= 3) p.flowDir = agree >= 0f ? 1 : -1;
            else if (p.startEnd == "Mouth") p.flowDir = -1;
            else if (p.endEnd == "Mouth") p.flowDir = 1;
            float mean = 0f;
            foreach (float c in curv) mean += c;
            mean = curv.Count > 0 ? mean / curv.Count : 0f;
            float var = 0f;
            foreach (float c in curv) var += (c - mean) * (c - mean);
            p.curvStd = Mathf.Clamp(curv.Count > 1 ? Mathf.Sqrt(var / (curv.Count - 1)) : 0.02f, 0.004f, 0.05f);
        }

        private static Vector2 Tangent(RiverPath p, int k)
        {
            int m = p.p.Count;
            int a = Mathf.Max(0, k - 2), b = Mathf.Min(m - 1, k + 2);
            Vector2 d = p.p[b] - p.p[a];
            return d.sqrMagnitude < 1e-6f ? Vector2.right : d.normalized;
        }

        private static float EndCurvature(RiverPath p, bool atStart)
        {
            int m = p.p.Count, span = Mathf.Min(10, m - 3);
            if (span < 2) return 0f;
            float sum = 0f; int k0 = atStart ? 1 : m - 1 - span;
            for (int k = k0; k < k0 + span - 1; k++)
            {
                Vector2 t0 = Tangent(p, k), t1 = Tangent(p, k + 1);
                float ds = Mathf.Max(0.5f, (p.p[k + 1] - p.p[k]).magnitude);
                sum += Mathf.DeltaAngle(Mathf.Atan2(t0.y, t0.x) * Mathf.Rad2Deg, Mathf.Atan2(t1.y, t1.x) * Mathf.Rad2Deg) * Mathf.Deg2Rad / ds;
            }
            float c = sum / (span - 1);
            return Mathf.Clamp(atStart ? -c : c, -0.08f, 0.08f);
        }

        private static void Extend(HydroInput g, RiverPath p, bool[] ocean, bool atStart)
        {
            int m = p.p.Count;
            Vector2 P = atStart ? p.p[0] : p.p[m - 1];
            bool exitEnd = (atStart ? p.startEnd : p.endEnd) == "Exit";
            if (!exitEnd && P.x >= -1f && P.y >= -1f && P.x <= g.fw + 1f && P.y <= g.fh + 1f) return;
            Vector2 T = atStart ? p.p[0] - p.p[Mathf.Min(3, m - 1)] : p.p[m - 1] - p.p[Mathf.Max(0, m - 4)];
            if (T.sqrMagnitude < 1e-6f) return;
            T.Normalize();
            float theta = Mathf.Atan2(T.y, T.x), theta0 = theta;
            float kEnd = EndCurvature(p, atStart);
            float wlEnd = 0f, wrEnd = 0f; int ne = 0;
            for (int j = 0; j < Mathf.Min(6, m); j++)
            {
                int k = atStart ? j : m - 1 - j;
                wlEnd += p.wl[k]; wrEnd += p.wr[k]; ne++;
            }
            wlEnd /= ne; wrEnd /= ne;
            float dhEnd = 0f;
            for (int j = 0; j < Mathf.Min(4, m); j++) dhEnd += p.dh[atStart ? j : m - 1 - j];
            dhEnd /= Mathf.Min(4, m);
            if (atStart) { float tmp = wlEnd; wlEnd = wrEnd; wrEnd = tmp; }
            int dw = g.fw + 2 * g.wdx, dh = g.fh + 2 * g.wdz;
            int seed = g.seed + 7717 * (atStart ? 1 : 2) + Mathf.RoundToInt(P.x) * 31 + Mathf.RoundToInt(P.y) * 977;
            float gateThr = DeepGateThreshold(p.deepCover, seed + 2);
            var ext = new List<Vector2>();
            var el = new List<float>();
            var er = new List<float>();
            var ed = new List<float>();
            float s = 0f, maxLen = 3f * (dw + dh);
            float margin = Mathf.Max(wlEnd, wrEnd) + 3f;
            while (s < maxLen)
            {
                float k = kEnd * Mathf.Exp(-s / 12f) + p.curvStd * 2.4f * (Noise.Fbm(s / 22f, 0.5f, seed) - 0.5f) * 2f
                          - Mathf.DeltaAngle(theta0 * Mathf.Rad2Deg, theta * Mathf.Rad2Deg) * Mathf.Deg2Rad * 0.012f;
                theta += k;
                Vector2 dir = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
                float cxp = Mathf.Clamp(P.x, 0f, g.fw), czp = Mathf.Clamp(P.y, 0f, g.fh);
                Vector2 nOut = new Vector2(P.x - cxp, P.y - czp);
                if (nOut.sqrMagnitude > 1e-4f)
                {
                    nOut.Normalize();
                    if (Vector2.Dot(dir, nOut) < 0.3f)
                    {
                        float target = Mathf.Atan2(nOut.y, nOut.x);
                        theta = Mathf.MoveTowardsAngle(theta * Mathf.Rad2Deg, target * Mathf.Rad2Deg, 3f) * Mathf.Deg2Rad;
                        dir = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
                    }
                }
                P += dir;
                s += 1f;
                float gw = 1f + 0.22f * (Noise.Fbm(s / 30f, 7.5f, seed + 1) - 0.5f) * 2f;
                float ease = 1f - Mathf.Exp(-s / 40f);
                ext.Add(P);
                float l = Mathf.Max(0.75f, Mathf.Lerp(wlEnd, p.meanHalf, ease) * gw), rr = Mathf.Max(0.75f, Mathf.Lerp(wrEnd, p.meanHalf, ease) * gw);
                el.Add(l);
                er.Add(rr);
                float coreTyp = 0f;
                if (p.deepCover > 0f)
                {
                    float a = Mathf.Clamp01((Noise.Fbm(s / 26f, 3.3f, seed + 2) - gateThr) / 0.06f);
                    coreTyp = a * Mathf.Max(0f, (l + rr) * 0.5f - p.deepMargin);
                }
                ed.Add(Mathf.Lerp(dhEnd, coreTyp, 1f - Mathf.Exp(-s / 10f)));
                if (P.x < -g.wdx - margin || P.y < -g.wdz - margin || P.x > g.fw + g.wdx + margin || P.y > g.fh + g.wdz + margin) break;
                int ix = Mathf.FloorToInt(P.x) + g.wdx, iz = Mathf.FloorToInt(P.y) + g.wdz;
                if (ix >= 0 && iz >= 0 && ix < dw && iz < dh && ocean[iz * dw + ix]) { if (atStart) p.startEnd += "+sea"; else p.endEnd += "+sea"; break; }
            }
            if (atStart)
            {
                ext.Reverse(); el.Reverse(); er.Reverse();
                ed.Reverse();
                p.p.InsertRange(0, ext); p.wl.InsertRange(0, er); p.wr.InsertRange(0, el); p.dh.InsertRange(0, ed);
                p.extStart = ext.Count;
            }
            else
            {
                p.p.AddRange(ext); p.wl.AddRange(el); p.wr.AddRange(er); p.dh.AddRange(ed);
                p.extEnd = ext.Count;
            }
        }

        private static float DeepGateThreshold(float cover, int seed)
        {
            if (cover <= 0f) return 2f;
            if (cover >= 0.97f) return -2f;
            var v = new float[512];
            for (int i = 0; i < v.Length; i++) v[i] = Noise.Fbm(i * 2f / 26f, 3.3f, seed);
            System.Array.Sort(v);
            return v[Mathf.Clamp(Mathf.RoundToInt((1f - cover) * v.Length), 0, v.Length - 1)] - 0.03f;
        }

        private static void Rasterize(HydroInput g, HydroResult r, RiverPath p, bool[] ocean, bool[] claimed, float[] best)
        {
            int fw = g.fw, fh = g.fh, wdx = g.wdx, wdz = g.wdz, dw = fw + 2 * wdx, dh = fh + 2 * wdz;
            int m = p.p.Count;
            if (m < 2) return;
            var touched = new List<int>();
            var segOf = new Dictionary<int, (int seg, float u, float off)>();
            for (int k = 0; k < m - 1; k++)
            {
                Vector2 A = p.p[k], B = p.p[k + 1], AB = B - A;
                float len2 = AB.sqrMagnitude;
                if (len2 < 1e-6f) continue;
                float reach = Mathf.Max(Mathf.Max(p.wl[k], p.wr[k]), Mathf.Max(p.wl[k + 1], p.wr[k + 1])) + 1.5f;
                int x0 = Mathf.FloorToInt(Mathf.Min(A.x, B.x) - reach), x1 = Mathf.CeilToInt(Mathf.Max(A.x, B.x) + reach);
                int z0 = Mathf.FloorToInt(Mathf.Min(A.y, B.y) - reach), z1 = Mathf.CeilToInt(Mathf.Max(A.y, B.y) + reach);
                for (int z = Mathf.Max(z0, -wdz); z <= Mathf.Min(z1, fh + wdz - 1); z++)
                    for (int x = Mathf.Max(x0, -wdx); x <= Mathf.Min(x1, fw + wdx - 1); x++)
                    {
                        if (InFrame(g, x, z)) continue;
                        Vector2 c = new Vector2(x + 0.5f, z + 0.5f);
                        float u = Mathf.Clamp01(Vector2.Dot(c - A, AB) / len2);
                        Vector2 q = A + AB * u;
                        float d = (c - q).magnitude;
                        int i = (z + wdz) * dw + x + wdx;
                        if (!segOf.TryGetValue(i, out var cur)) touched.Add(i);
                        else if (cur.off != float.MaxValue && Mathf.Abs(cur.off) <= d) continue;
                        float cross = AB.x * (c.y - A.y) - AB.y * (c.x - A.x);
                        segOf[i] = (k, u, cross >= 0f ? d : -d);
                    }
            }
            foreach (int i in touched)
            {
                if (claimed[i] || ocean[i]) continue;
                var (k, u, off) = segOf[i];
                float wl = Mathf.Lerp(p.wl[k], p.wl[k + 1], u), wr = Mathf.Lerp(p.wr[k], p.wr[k + 1], u);
                if (off > wl || off < -wr) continue;
                float mid = (wl - wr) * 0.5f, half = (wl + wr) * 0.5f;
                float core = Mathf.Lerp(p.dh[k], p.dh[k + 1], u);
                bool deep = g.riverDeep && core > 0.25f && Mathf.Abs(off - mid) < core;
                r.kind[i] = deep ? HydroResult.RiverDeep : HydroResult.RiverShallow;
                Vector2 t = (p.p[k + 1] - p.p[k]).normalized * (p.flowDir * p.flowMag);
                r.flowX[i] = t.x; r.flowZ[i] = t.y;
                claimed[i] = true;
            }
        }
    }
}
