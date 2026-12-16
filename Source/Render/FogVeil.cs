using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal sealed class FogVeil
    {
        public readonly ThingDef[] rock;
        public readonly int[] gapCellIndices;
        public readonly int minX, minZ, maxX, maxZ;
        public readonly int cellCount;

        private FogVeil(ThingDef[] rock, int[] gapCellIndices, int minX, int minZ, int maxX, int maxZ, int cellCount)
        {
            this.rock = rock;
            this.gapCellIndices = gapCellIndices;
            this.minX = minX;
            this.minZ = minZ;
            this.maxX = maxX;
            this.maxZ = maxZ;
            this.cellCount = cellCount;
        }

        public bool AnyGapUnfogged(FogGrid fogGrid)
        {
            for (int i = 0; i < gapCellIndices.Length; i++)
                if (!fogGrid.IsFogged(gapCellIndices[i])) return true;
            return false;
        }

        public static int PerimeterSignature(Map map, Frame fr, Snapshot snap)
        {
            FogGrid fog = map.fogGrid;
            int sx = fr.sizeX, sz = fr.sizeZ;
            int h = 0;
            for (int x = 0; x < sx; x++)
            {
                if (IsGap(fog, fr, snap, x, 0)) h = h * 31 + (x + 1);
                if (sz > 1 && IsGap(fog, fr, snap, x, sz - 1)) h = h * 31 + (x + 1 + 0x10000);
            }
            for (int z = 1; z < sz - 1; z++)
            {
                if (IsGap(fog, fr, snap, 0, z)) h = h * 31 + (z + 1 + 0x20000);
                if (sx > 1 && IsGap(fog, fr, snap, sx - 1, z)) h = h * 31 + (z + 1 + 0x30000);
            }
            return h;
        }

        private static bool HasSnapRock(Snapshot snap, int x, int z)
        {
            if (!snap.InDomain(x, z)) return true;
            int i = snap.Index(x, z);
            byte r = snap.rock[i];
            return r != 0 && snap.rockDefs[r - 1] != null;
        }

        private static bool IsGap(FogGrid fog, Frame fr, Snapshot snap, int x, int z)
        {
            if (!fog.IsFogged(fr.Cell(x, z))) return false;
            int sx = fr.sizeX, sz = fr.sizeZ;
            if (z == 0 && !HasSnapRock(snap, x, -1)) return true;
            if (z == sz - 1 && !HasSnapRock(snap, x, sz)) return true;
            if (x == 0 && !HasSnapRock(snap, -1, z)) return true;
            if (x == sx - 1 && !HasSnapRock(snap, sx, z)) return true;
            if (x == 0 && z == 0 && !HasSnapRock(snap, -1, -1)) return true;
            if (x == 0 && z == sz - 1 && !HasSnapRock(snap, -1, sz)) return true;
            if (x == sx - 1 && z == 0 && !HasSnapRock(snap, sx, -1)) return true;
            if (x == sx - 1 && z == sz - 1 && !HasSnapRock(snap, sx, sz)) return true;
            return false;
        }

        private static readonly int[] NX = { 0, 0, -1, 1 }, NZ = { -1, 1, 0, 0 }, LX = { 1, 1, 0, 0 }, LZ = { 0, 0, 1, 1 };

        private sealed class Mass
        {
            public int id, area, minX, maxX, minZ, maxZ, perim;
            public double sx, sz, sxx, szz, sxz;
            public readonly List<int> contacts = new List<int>();
            public readonly int[] contactsOn = new int[4];
            public bool hasFogGap;
            public ThingDef rockDef;
            public bool Complete => contacts.Count == 0;
            public int SpanX => maxX - minX + 1;
            public int SpanZ => maxZ - minZ + 1;
            public int Reach(int side, int fw, int fh) => side == 0 ? maxZ + 1 : side == 1 ? fh - minZ : side == 2 ? maxX + 1 : fw - minX;
        }

        public static FogVeil Build(Map map, Frame fr, Snapshot snap, out int perimeterSig)
        {
            perimeterSig = PerimeterSignature(map, fr, snap);
            if (perimeterSig == 0) return null;

            FogGrid fog = map.fogGrid;
            int fw = fr.sizeX, fh = fr.sizeZ, nf = fw * fh;
            var gapEdge = new bool[nf];
            var gapIndices = new List<int>();
            void CheckEdge(int x, int z)
            {
                if (!IsGap(fog, fr, snap, x, z)) return;
                int fi = z * fw + x;
                if (gapEdge[fi]) return;
                gapEdge[fi] = true;
                gapIndices.Add(fr.Index(map, x, z));
            }
            for (int x = 0; x < fw; x++) { CheckEdge(x, 0); if (fh > 1) CheckEdge(x, fh - 1); }
            for (int z = 1; z < fh - 1; z++) { CheckEdge(0, z); if (fw > 1) CheckEdge(fw - 1, z); }
            if (gapIndices.Count == 0) return null;

            ReGrowthBoulders rg = Integrations.Boulders;
            var mask = new bool[nf];
            var frameRock = new ThingDef[nf];
            for (int z = 0; z < fh; z++)
            {
                for (int x = 0; x < fw; x++)
                {
                    IntVec3 c = fr.Cell(x, z);
                    int fi = z * fw + x;
                    Building ed = map.edificeGrid[c];
                    ThingDef rd = ed != null && ed.def.building != null && ed.def.building.isNaturalRock && (rg == null || !rg.all.Contains(ed.def)) ? ed.def : null;
                    frameRock[fi] = rd;
                    mask[fi] = rd != null || fog.IsFogged(c);
                }
            }

            ThingDef fallbackRock = PickFallbackRock(map, snap);

            var label = new int[nf];
            for (int i = 0; i < nf; i++) label[i] = -1;
            var masses = new List<Mass>();
            var queue = new Queue<int>();
            var rockCounts = new Dictionary<ThingDef, int>();
            for (int start = 0; start < nf; start++)
            {
                if (!mask[start] || label[start] >= 0) continue;
                var m = new Mass { id = masses.Count, minX = int.MaxValue, minZ = int.MaxValue, maxX = -1, maxZ = -1 };
                masses.Add(m);
                label[start] = m.id;
                queue.Enqueue(start);
                rockCounts.Clear();
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue(), x = i % fw, z = i / fw;
                    m.area++;
                    if (x < m.minX) m.minX = x;
                    if (x > m.maxX) m.maxX = x;
                    if (z < m.minZ) m.minZ = z;
                    if (z > m.maxZ) m.maxZ = z;
                    m.sx += x; m.sz += z; m.sxx += (double)x * x; m.szz += (double)z * z; m.sxz += (double)x * z;
                    if (gapEdge[i]) m.hasFogGap = true;
                    ThingDef rd = frameRock[i];
                    if (rd != null) rockCounts[rd] = rockCounts.TryGetValue(rd, out int cnt) ? cnt + 1 : 1;
                    if (z == 0) m.contacts.Add(0 << 16 | x);
                    if (z == fh - 1) m.contacts.Add(1 << 16 | x);
                    if (x == 0) m.contacts.Add(2 << 16 | z);
                    if (x == fw - 1) m.contacts.Add(3 << 16 | z);
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (!mask[j]) { m.perim++; continue; }
                        if (label[j] >= 0) continue;
                        label[j] = m.id;
                        queue.Enqueue(j);
                    }
                }
                foreach (int c in m.contacts) m.contactsOn[c >> 16]++;
                if (m.hasFogGap) m.rockDef = PickMassRock(rockCounts, fallbackRock);
            }

            var spans = new List<float>();
            foreach (Mass m in masses)
                if (m.area >= Mountains.MinArea && m.Complete) { spans.Add(m.SpanX); spans.Add(m.SpanZ); }
            if (spans.Count < 6)
                foreach (Mass m in masses)
                    if (m.area >= Mountains.MinArea && !m.Complete) { spans.Add(m.SpanX); spans.Add(m.SpanZ); }
            spans.Sort();

            int wx = snap.widthX, wz = snap.widthZ, dw = snap.DomainW, dh = snap.DomainH, n = dw * dh;
            int seed = snap.seed;
            var rawVeil = new ThingDef[n];
            var dMass = new Dictionary<int, float>(1024);
            var drift = new float[4];
            const float GMax = 1.35f;

            foreach (Mass m in masses)
            {
                if (!m.hasFogGap) continue;
                float sum = 0f, wsum = 0f;
                for (int s = 0; s < 4; s++)
                {
                    if (m.contactsOn[s] == 0) continue;
                    float r = m.Reach(s, fw, fh);
                    float e = Mathf.Sqrt(r * Beyond(spans, r));
                    sum += e * m.contactsOn[s];
                    wsum += m.contactsOn[s];
                }
                float ext = Mathf.Max(2.5f, wsum > 0f ? sum / wsum : 2.5f);
                float thickness = m.perim > 0 ? Mathf.Max(1f, 2f * m.area / m.perim) : Mathf.Sqrt(m.area);
                float lat = Mathf.Max(1.5f, thickness * 0.35f + 1f);

                double cx = m.sx / m.area, cz = m.sz / m.area;
                double vxx = m.sxx / m.area - cx * cx, vzz = m.szz / m.area - cz * cz, vxz = m.sxz / m.area - cx * cz;
                double phi = 0.5 * Math.Atan2(2 * vxz, vxx - vzz);
                double tr = vxx + vzz, det = vxx * vzz - vxz * vxz, disc = Math.Sqrt(Math.Max(0, tr * tr / 4 - det));
                double l1 = tr / 2 + disc, l2 = Math.Max(0.25, tr / 2 - disc);
                float elong = (float)Math.Sqrt(l1 / l2);
                float kEl = Mathf.Clamp01((elong - 1.3f) / 1.5f);
                lat += 0.35f * ext * (1f - kEl);
                float ux = (float)Math.Cos(phi), uz = (float)Math.Sin(phi);
                for (int s = 0; s < 4; s++)
                {
                    float un = ux * NX[s] + uz * NZ[s], ul = ux * LX[s] + uz * LZ[s];
                    drift[s] = Mathf.Abs(un) < 0.25f ? 0f : Mathf.Clamp(ul / un * kEl, -1.2f, 1.2f);
                }

                float f = 1f / Mathf.Max(6f, ext * 0.9f);
                int ms = seed + 7919 * (m.id + 1);
                dMass.Clear();
                foreach (int c in m.contacts)
                {
                    int s = c >> 16, t = c & 0xFFFF;
                    int qx = s < 2 ? t : s == 2 ? 0 : fw - 1;
                    int qz = s >= 2 ? t : s == 0 ? 0 : fh - 1;
                    if (!gapEdge[qz * fw + qx]) continue;
                    if (HasSnapRock(snap, qx + NX[s], qz + NZ[s])) continue;

                    float dr = drift[s];
                    int depth = 0;
                    for (int d = 0; d < Math.Max(fw, fh); d++)
                    {
                        int x = qx - NX[s] * d + Mathf.RoundToInt(-dr * d * LX[s]);
                        int z = qz - NZ[s] * d + Mathf.RoundToInt(-dr * d * LZ[s]);
                        if (x < 0 || z < 0 || x >= fw || z >= fh || label[z * fw + x] != m.id) break;
                        depth++;
                    }
                    float A = Mathf.Max(2.5f, Mathf.Sqrt(depth * ext));
                    float B = lat;
                    float amp = Mathf.Min(0.2f * ext, 10f);
                    int amax = Mathf.CeilToInt(A * GMax + amp * 1.6f) + 2;
                    int lmax = Mathf.CeilToInt(B * GMax + Mathf.Abs(dr) * amax + amp * 1.6f) + 2;
                    for (int a = 1; a <= amax; a++)
                    {
                        for (int l = -lmax; l <= lmax; l++)
                        {
                            int x = qx + NX[s] * a + LX[s] * l, z = qz + NZ[s] * a + LZ[s] * l;
                            if (x < -wx || z < -wz || x >= fw + wx || z >= fh + wz) continue;
                            if (x >= 0 && z >= 0 && x < fw && z < fh) continue;
                            int along = s < 2 ? x : z, len = s < 2 ? fw : fh;
                            int over = along < 0 ? -along : along > len - 1 ? along - (len - 1) : 0;
                            float bEff = Mathf.Min(B, 0.5f + 0.5f * (a - 1) + 0.8f * over);
                            float wamp = amp * Mathf.Clamp01((Mathf.Max(a, over) - 1) / 6f);
                            float aw = a, lw = l;
                            if (wamp > 0f)
                            {
                                float wxv = (Noise.Fbm(x * 0.045f, z * 0.045f, seed + 223) - 0.5f) * 3f;
                                float wzv = (Noise.Fbm(x * 0.045f + 17.3f, z * 0.045f - 9.1f, seed + 227) - 0.5f) * 3f;
                                aw = a + wamp * (wxv * NX[s] + wzv * NZ[s]);
                                lw = l + wamp * (wxv * LX[s] + wzv * LZ[s]);
                            }
                            if (aw < 0.5f) continue;
                            float da = aw / A, dl = (lw - dr * aw) / bEff;
                            float dn = Mathf.Sqrt(da * da + dl * dl);
                            if (dn > GMax) continue;
                            int idx = (z + wz) * dw + (x + wx);
                            if (!dMass.TryGetValue(idx, out float cur) || dn < cur) dMass[idx] = dn;
                        }
                    }
                }

                ThingDef rdef = m.rockDef ?? fallbackRock;
                foreach (KeyValuePair<int, float> kv in dMass)
                {
                    int idx = kv.Key;
                    if (snap.rock[idx] != 0 && snap.rockDefs[snap.rock[idx] - 1] != null) continue;
                    int x = idx % dw - wx, z = idx / dw - wz;
                    float g = 0.7f + 0.65f * Rank(Noise.Natural(x * f, z * f, ms));
                    float mg = 1f - kv.Value / g + (Noise.Fbm(x * 0.15f, z * 0.15f, seed + 191) - 0.5f) * 0.12f;
                    if (mg > 0f) rawVeil[idx] = rdef;
                }
            }

            void SeedCell(int x, int z, ThingDef def)
            {
                if (!snap.IsExterior(x, z) || HasSnapRock(snap, x, z)) return;
                int idx = snap.Index(x, z);
                if (rawVeil[idx] == null) rawVeil[idx] = def;
            }
            for (int fi = 0; fi < nf; fi++)
            {
                if (!gapEdge[fi]) continue;
                int x = fi % fw, z = fi / fw;
                ThingDef def = (label[fi] >= 0 ? masses[label[fi]].rockDef : null) ?? fallbackRock;
                if (z == 0) SeedCell(x, -1, def);
                if (z == fh - 1) SeedCell(x, fh, def);
                if (x == 0) SeedCell(-1, z, def);
                if (x == fw - 1) SeedCell(fw, z, def);
                if (x == 0 && z == 0) SeedCell(-1, -1, def);
                if (x == 0 && z == fh - 1) SeedCell(-1, fh, def);
                if (x == fw - 1 && z == 0) SeedCell(fw, -1, def);
                if (x == fw - 1 && z == fh - 1) SeedCell(fw, fh, def);
            }

            var rock = new ThingDef[n];
            var bfs = new Queue<int>();
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue, count = 0;
            void EnqueueSeed(int x, int z)
            {
                if (!snap.IsExterior(x, z)) return;
                int idx = snap.Index(x, z);
                if (rawVeil[idx] == null || rock[idx] != null) return;
                rock[idx] = rawVeil[idx];
                bfs.Enqueue(idx);
            }
            for (int fi = 0; fi < nf; fi++)
            {
                if (!gapEdge[fi]) continue;
                int x = fi % fw, z = fi / fw;
                if (z == 0) EnqueueSeed(x, -1);
                if (z == fh - 1) EnqueueSeed(x, fh);
                if (x == 0) EnqueueSeed(-1, z);
                if (x == fw - 1) EnqueueSeed(fw, z);
                if (x == 0 && z == 0) EnqueueSeed(-1, -1);
                if (x == 0 && z == fh - 1) EnqueueSeed(-1, fh);
                if (x == fw - 1 && z == 0) EnqueueSeed(fw, -1);
                if (x == fw - 1 && z == fh - 1) EnqueueSeed(fw, fh);
            }
            while (bfs.Count > 0)
            {
                int idx = bfs.Dequeue();
                int x = idx % dw - wx, z = idx / dw - wz;
                count++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + NX[k], nz = z + NZ[k];
                    if (!snap.IsExterior(nx, nz)) continue;
                    int j = snap.Index(nx, nz);
                    if (rawVeil[j] == null || rock[j] != null) continue;
                    rock[j] = rawVeil[j];
                    bfs.Enqueue(j);
                }
            }

            if (count > 0)
            {
                int bw = maxX - minX + 1, bh = maxZ - minZ + 1;
                var holeSeen = new bool[bw * bh];
                var pocket = new List<int>(16);
                for (int hz = minZ; hz <= maxZ; hz++)
                {
                    for (int hx = minX; hx <= maxX; hx++)
                    {
                        int hi = (hz - minZ) * bw + (hx - minX);
                        if (holeSeen[hi] || !snap.IsExterior(hx, hz)) continue;
                        int idx0 = snap.Index(hx, hz);
                        if (rock[idx0] != null || HasSnapRock(snap, hx, hz)) continue;
                        holeSeen[hi] = true;
                        pocket.Clear();
                        bfs.Clear();
                        bfs.Enqueue(idx0);
                        bool escapes = false;
                        ThingDef fillDef = null;
                        while (bfs.Count > 0)
                        {
                            int cur = bfs.Dequeue();
                            pocket.Add(cur);
                            int cx = cur % dw - wx, cz = cur / dw - wz;
                            if (cx == minX || cx == maxX || cz == minZ || cz == maxZ || pocket.Count >= 10) escapes = true;
                            for (int k = 0; k < 4; k++)
                            {
                                int nx = cx + NX[k], nz = cz + NZ[k];
                                if (!snap.InDomain(nx, nz)) { escapes = true; continue; }
                                if (snap.InMap(nx, nz))
                                {
                                    if (!mask[nz * fw + nx]) escapes = true;
                                    continue;
                                }
                                int nj = snap.Index(nx, nz);
                                if (rock[nj] != null) { fillDef ??= rock[nj]; continue; }
                                if (HasSnapRock(snap, nx, nz)) continue;
                                if (nx < minX || nx > maxX || nz < minZ || nz > maxZ) { escapes = true; continue; }
                                int nhi = (nz - minZ) * bw + (nx - minX);
                                if (holeSeen[nhi]) continue;
                                holeSeen[nhi] = true;
                                bfs.Enqueue(nj);
                            }
                        }
                        if (!escapes)
                        {
                            ThingDef def = fillDef ?? fallbackRock;
                            for (int p = 0; p < pocket.Count; p++) { rock[pocket[p]] = def; count++; }
                        }
                    }
                }
            }

            return count > 0 ? new FogVeil(rock, gapIndices.ToArray(), minX, minZ, maxX, maxZ, count) : null;
        }

        private static ThingDef PickMassRock(Dictionary<ThingDef, int> counts, ThingDef fallback)
        {
            ThingDef bestStone = null, bestAny = null;
            int bestStoneCnt = 0, bestAnyCnt = 0;
            foreach (KeyValuePair<ThingDef, int> kv in counts)
            {
                ThingDef d = kv.Key;
                int c = kv.Value;
                if (c > bestAnyCnt) { bestAnyCnt = c; bestAny = d; }
                if (!d.building.isResourceRock && c > bestStoneCnt) { bestStoneCnt = c; bestStone = d; }
            }
            return bestStone ?? bestAny ?? fallback;
        }

        private static ThingDef PickFallbackRock(Map map, Snapshot snap)
        {
            if (snap.rockDefs != null)
            {
                for (int i = 0; i < snap.rockDefs.Length; i++)
                {
                    ThingDef d = snap.rockDefs[i];
                    if (d != null && d.building != null && !d.building.isResourceRock) return d;
                }
                for (int i = 0; i < snap.rockDefs.Length; i++)
                    if (snap.rockDefs[i] != null) return snap.rockDefs[i];
            }
            if (Find.World != null && map.Tile.Valid)
            {
                foreach (ThingDef d in Find.World.NaturalRockTypesIn(map.Tile))
                    if (d != null) return d;
            }
            return DefDatabase<ThingDef>.GetNamedSilentFail("Granite") ?? ThingDefOf.MineableSteel;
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

        private static float Rank(float v) => Mathf.Clamp01((v - 0.5f) * 2.6f + 0.5f);
    }
}
