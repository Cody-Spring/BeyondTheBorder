using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        private const byte Fresh = 1, Moving = 2, Ocean = 3, Marsh = 4;
        private const int BankReach = 8, BankWindow = 24;

        private static byte WaterFamily(TerrainDef t)
        {
            if (t == null || !t.IsWater || t.IsIce || t.temporary) return 0;
            if (t.IsRiver) return Moving;
            if (t.waterBodyType == WaterBodyType.Saltwater || t.tags?.Contains("Ocean") == true) return Ocean;
            return WetKind(t) == WetWater ? Marsh : Fresh;
        }

        private sealed class WaterProfile
        {
            public readonly TerrainDef[] frame;
            private readonly HashSet<TerrainDef> allowed = new();
            public bool Supported(TerrainDef t) => t != null && allowed.Contains(t);

            public WaterProfile(Ctx cx)
            {
                Frame fr = cx.fr;
                frame = new TerrainDef[fr.sizeX * fr.sizeZ];
                for (int z = 0; z < fr.sizeZ; z++)
                    for (int x = 0; x < fr.sizeX; x++)
                    {
                        var c = fr.Cell(x, z);
                        TerrainDef t = GroundAt(cx.map, c);
                        frame[z * fr.sizeX + x] = t;
                        if (WaterFamily(t) != 0) allowed.Add(t);
                    }
            }
        }

        private static bool BankTerrain(TerrainDef t, byte family) =>
            t != null && family != Marsh && (WetKind(t) == WetLand ||
                family == Ocean && (t.defName.Contains("Sand") || t.defName.Contains("Beach")));

        private static bool EligibleBank(Ctx cx, TerrainDef t) => t != null && !cx.rough.Contains(t) &&
            (WetKind(t) == WetLand || BankTerrain(t, Ocean) && t.natural || OrdinaryGround(t, cx.rough)) &&
            t.designationCategory == null && (t.costList == null || t.costList.Count == 0);

        private sealed class BankSample
        {
            public int total;
            public readonly Dictionary<TerrainDef, int> materials = new();

            public void Add(TerrainDef t, bool bank)
            {
                total++;
                if (bank) materials[t] = materials.TryGetValue(t) + 1;
            }
        }

        private sealed class WaterBody
        {
            public int real, deep, deepestStart = int.MaxValue;
            public readonly List<int> exterior = new();
            public readonly List<int> realCells = new();
        }

        private static void ResolveWaterAndBanks(Ctx cx)
        {
            Snapshot s = cx.snap;
            int stride = s.DomainW, rows = s.DomainH, count = stride * rows, wx = s.widthX, wz = s.widthZ;
            var family = new byte[count];
            var real = new bool[count];
            var open = new bool[count];
            var terrain = new TerrainDef[count];
            var rocks = FrameRock(cx);
            for (int i = 0; i < count; i++)
            {
                int x = i % stride - wx, z = i / stride - wz;
                real[i] = s.InMap(x, z);
                if (real[i])
                {
                    int f = z * s.sizeX + x;
                    terrain[i] = cx.water.frame[f];
                    var cell = cx.fr.Cell(x, z);
                    TerrainDef top = cx.map.terrainGrid.TerrainAt(cell);
                    open[i] = rocks[f] == null && (top == terrain[i] || top?.designationCategory == null);
                }
                else
                {
                    terrain[i] = TerrainOf(s, i);
                    open[i] = s.rock[i] == 0 && s.feature[i] == 0;
                }
                family[i] = WaterFamily(terrain[i]);
            }
            ShapeWaterDepth(cx, family, real, terrain);

            var distance = new byte[count];
            var shore = new byte[count];
            var queue = new Queue<int>();
            void TraceShore(byte[] distances, byte[] families, bool frameOnly)
            {
                for (int i = 0; i < count; i++)
                    if ((!frameOnly || real[i]) && family[i] != 0 && family[i] != Marsh)
                    {
                        families[i] = family[i];
                        queue.Enqueue(i);
                    }
                FloodDistances(stride, rows, queue, (from, to) =>
                {
                    if (frameOnly && !real[to] || families[to] != 0 || family[to] != 0 ||
                        !open[to] || distances[from] >= BankReach) return false;
                    families[to] = families[from];
                    distances[to] = (byte)(distances[from] + 1);
                    return true;
                });
            }
            void TraceShoreEuclid(byte[] distances, byte[] families, bool frameOnly)
            {
                float[] bestD = null;
                foreach (byte fam in new[] { Fresh, Moving, Ocean, Marsh })
                {
                    var seed = new bool[count];
                    bool any = false;
                    for (int i = 0; i < count; i++)
                        if ((!frameOnly || real[i]) && family[i] == fam) { seed[i] = true; any = true; }
                    if (!any) continue;
                    float[] d2 = FieldOps.DistanceSq(seed, stride, rows);
                    if (bestD == null) { bestD = new float[count]; for (int i = 0; i < count; i++) bestD[i] = float.MaxValue; }
                    int maxR = fam == Marsh ? 5 : BankReach;
                    for (int i = 0; i < count; i++)
                    {
                        if (family[i] != 0 || !open[i] || frameOnly && !real[i]) continue;
                        float dd = Mathf.Sqrt(d2[i]);
                        if (dd > maxR + 0.49f || dd >= bestD[i]) continue;
                        bestD[i] = dd;
                        families[i] = fam;
                        distances[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(dd), 1, maxR);
                    }
                }
            }
            var measuredDistance = new byte[count];
            var measuredFamily = new byte[count];
            if (hydro) { TraceShoreEuclid(measuredDistance, measuredFamily, true); TraceShoreEuclid(distance, shore, false); }
            else { TraceShore(measuredDistance, measuredFamily, true); TraceShore(distance, shore, false); }

            var learned = new HashSet<(byte, TerrainDef)>();
            var learnedApron = new HashSet<(byte, TerrainDef)>();
            if (hydro)
            {
                var landCount = new Dictionary<TerrainDef, int>();
                var nearCount = new Dictionary<(byte, TerrainDef), int>();
                var nearTotal = new int[5];
                int landTotal = 0;
                for (int i = 0; i < count; i++)
                {
                    if (!real[i] || family[i] != 0 || !EligibleBank(cx, terrain[i])) continue;
                    landTotal++;
                    landCount[terrain[i]] = landCount.TryGetValue(terrain[i]) + 1;
                    if (measuredDistance[i] == 0 || measuredDistance[i] > 2) continue;
                    byte f = measuredFamily[i];
                    nearTotal[f]++;
                    nearCount[(f, terrain[i])] = nearCount.TryGetValue((f, terrain[i])) + 1;
                }
                foreach (var kv in nearCount)
                {
                    byte f = kv.Key.Item1;
                    TerrainDef t = kv.Key.Item2;
                    float share = kv.Value / (float)nearTotal[f], overall = landCount[t] / (float)landTotal;
                    if (f != Marsh && kv.Value >= 8 && share >= 0.15f && share >= 3f * overall) learned.Add(kv.Key);
                    else if ((f == Marsh || f == Fresh) && WetKind(t) == WetNone && OrdinaryGround(t, cx.rough) &&
                        kv.Value >= 16 && share >= 0.65f && share >= 1.6f * overall && share - overall >= 0.25f)
                        learnedApron.Add(kv.Key);
                }
            }
            bool IsBank(TerrainDef t, byte f) => BankTerrain(t, f) || learned.Contains((f, t)) || learnedApron.Contains((f, t));
            Dictionary<BiomeDef, HashSet<TerrainDef>> biomeTerrains = null;
            if (cx.biomes != null && learnedApron.Count > 0)
            {
                biomeTerrains = new Dictionary<BiomeDef, HashSet<TerrainDef>>();
                int fn = s.sizeX * s.sizeZ;
                for (int fi = 0; fi < fn; fi++)
                {
                    TerrainDef t = cx.water.frame[fi];
                    if (t == null) continue;
                    BiomeDef b = cx.biomes.AtIndex(fi);
                    if (!biomeTerrains.TryGetValue(b, out var set)) biomeTerrains[b] = set = new HashSet<TerrainDef>();
                    set.Add(t);
                }
            }

            int nw = (s.sizeX + BankWindow - 1) / BankWindow;
            var local = new Dictionary<(int, byte, byte), BankSample>();
            var broad = new Dictionary<(byte, byte), BankSample>();
            var materials = new SortedDictionary<string, TerrainDef>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                if (measuredDistance[i] == 0 || !EligibleBank(cx, terrain[i])) continue;
                byte f = measuredFamily[i], d = measuredDistance[i];
                int x = i % stride - wx, z = i / stride - wz;
                var key = (z / BankWindow * nw + x / BankWindow, f, d);
                if (!local.TryGetValue(key, out var patch)) local.Add(key, patch = new BankSample());
                if (!broad.TryGetValue((f, d), out var overall)) broad.Add((f, d), overall = new BankSample());
                bool isBank = IsBank(terrain[i], f);
                patch.Add(terrain[i], isBank);
                overall.Add(terrain[i], isBank);
                if (isBank) materials[terrain[i].defName] = terrain[i];
            }

            cx.bank = new bool[count];
            for (int i = 0; i < count; i++)
            {
                if (real[i])
                {
                    cx.bank[i] = measuredDistance[i] != 0 && EligibleBank(cx, terrain[i]) && IsBank(terrain[i], measuredFamily[i]);
                    continue;
                }
                byte f = shore[i], d = distance[i];
                if (d == 0 || !EligibleBank(cx, terrain[i]) || !broad.TryGetValue((f, d), out var overall)) continue;
                if (!open[i] || cx.cls[i] != Land || materials.Count == 0) continue;
                int x = i % stride - wx, z = i / stride - wz;
                if (f == Marsh && s.Depth(x, z) <= 2) continue;
                float sx = Mathf.Clamp(Reflect(x, s.sizeX) / (float)BankWindow - 0.5f, 0f, nw - 1);
                int nh = (s.sizeZ + BankWindow - 1) / BankWindow;
                float sz = Mathf.Clamp(Reflect(z, s.sizeZ) / (float)BankWindow - 0.5f, 0f, nh - 1);
                int x0 = (int)sx, z0 = (int)sz;
                float u = sx - x0, v = sz - z0;
                float pick = f == Marsh
                    ? Mathf.Clamp01(0.5f + (Noise.Natural(x * 0.10f, z * 0.10f, cx.seed + 811) - 0.5f) * 2.8f)
                    : Mathf.Clamp01(0.5f + (Noise.Natural(x * 0.13f, z * 0.13f, cx.seed + 811) - 0.5f) * 2f);
                if (pick >= 1f) pick = 0.999999f;
                foreach (TerrainDef t in materials.Values)
                {
                    float prior = overall.materials.TryGetValue(t) / (float)overall.total;
                    float P(int dx, int dz)
                    {
                        if (!local.TryGetValue(((z0 + dz) * nw + x0 + dx, f, d), out var sample) ||
                            x0 + dx >= nw || z0 + dz >= nh) return prior;
                        return (sample.materials.TryGetValue(t) + 8f * prior) / (sample.total + 8f);
                    }
                    pick -= Mathf.Lerp(Mathf.Lerp(P(0, 0), P(1, 0), u), Mathf.Lerp(P(0, 1), P(1, 1), u), v);
                    if (pick >= 0f) continue;
                    if (learnedApron.Contains((f, t)) && !BankTerrain(t, f) && !learned.Contains((f, t)) &&
                        biomeTerrains != null && (!biomeTerrains.TryGetValue(cx.biomes.At(x, z), out var bSet) || !bSet.Contains(t)))
                        continue;
                    s.terrain[i] = s.TerrainIndexFor(t);
                    cx.bank[i] = true;
                    break;
                }
            }
            if (hydro && shoreConfine) ConfineShore(cx, real, family, terrain, open, measuredDistance, measuredFamily, distance, shore, learned);
        }

        public static bool shoreConfine = true;
        public static string lastShoreInfo = "";

        private static void ConfineShore(Ctx cx, bool[] real, byte[] family, TerrainDef[] terrain, bool[] open,
            byte[] measuredDistance, byte[] measuredFamily, byte[] distance, byte[] shore, HashSet<(byte, TerrainDef)> learned)
        {
            Snapshot s = cx.snap;
            int count = real.Length, stride = s.DomainW;
            var sb = new System.Text.StringBuilder();

            var reachOf = new Dictionary<TerrainDef, (byte family, byte max)>();
            foreach ((byte f, TerrainDef t) in learned)
            {
                int n = 0, near = 0; byte max = 0;
                for (int i = 0; i < count; i++)
                {
                    if (!real[i] || family[i] != 0 || !open[i] || terrain[i] != t) continue;
                    n++;
                    if (measuredFamily[i] != f || measuredDistance[i] == 0) continue;
                    near++;
                    if (measuredDistance[i] > max) max = measuredDistance[i];
                }
                if (n >= 20 && near >= 0.97f * n) reachOf[t] = (f, max);
                sb.Append($"{t.defName}: {near}/{n} map cells within reach of family {f} (max {max}); ");
            }
            cx.confinedBank = reachOf.Count > 0 ? new HashSet<TerrainDef>(reachOf.Keys) : null;

            int fixedCells = 0, noSample = 0;
            if (reachOf.Count > 0)
            {
                var inland = new Surf[4][];
                for (int i = 0; i < count; i++)
                {
                    if (real[i] || s.feature[i] != 0 || s.rock[i] != 0 || cx.cls[i] != Land) continue;
                    TerrainDef t = TerrainOf(s, i);
                    if (t == null || !reachOf.TryGetValue(t, out var r)) continue;
                    if (shore[i] == r.family && distance[i] != 0 && distance[i] <= r.max) { cx.bank[i] = true; continue; }
                    int side = Mathf.Clamp(cx.srcSide[i], 0, 3);
                    Side sd = cx.sides[side];
                    inland[side] ??= Nearest(sd, x => ClassOf(x) == Land && !reachOf.ContainsKey(x.terrain) && OrdinaryGround(x.terrain, cx.rough));
                    Surf g = inland[side][Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, sd.len - 1)];
                    if (g.terrain == null) { noSample++; continue; }
                    s.terrain[i] = s.TerrainIndexFor(g.terrain);
                    cx.bank[i] = false;
                    fixedCells++;
                }
            }
            sb.Append($"off-shore bank cells replaced {fixedCells} ({noSample} without an inland sample)");

            if (cx.biomes != null)
                foreach (BiomeDef b in cx.biomes.biomes)
                {
                    int n = 0, banks = 0;
                    var mats = new HashSet<TerrainDef>();
                    for (int i = 0; i < count; i++)
                    {
                        if (!real[i] || family[i] != 0 || !open[i] || terrain[i] == null) continue;
                        int x = i % stride - s.widthX, z = i / stride - s.widthZ;
                        if (cx.biomes.AtIndex(z * s.sizeX + x) != b) continue;
                        n++;
                        if (cx.bank[i]) { banks++; mats.Add(terrain[i]); }
                    }
                    if (n < 20 || banks < 0.97f * n) continue;
                    int gained = 0, yielded = 0;
                    for (int i = 0; i < count; i++)
                    {
                        if (real[i]) continue;
                        int x = i % stride - s.widthX, z = i / stride - s.widthZ;
                        TerrainDef t = TerrainOf(s, i);
                        if (t == null || t.IsWater || cx.cls[i] == Water) continue;
                        bool ownBank = cx.bank[i] && mats.Contains(t);
                        BiomeDef cur = cx.biomes.At(x, z);
                        if (cur == b && !ownBank)
                        {
                            BiomeDef other = cx.biomes.Second(x, z);
                            if (other == null || other == b) continue;
                            cx.biomes.SetExterior(x, z, other);
                            yielded++;
                        }
                        else if (cur != b && ownBank)
                        {
                            cx.biomes.SetExterior(x, z, b);
                            gained++;
                        }
                    }
                    sb.Append($"; riparian {b.defName}: {banks}/{n} map dry cells are bank ({string.Join(",", mats.Select(m => m.defName))}), exterior gained {gained} bank cells, yielded {yielded} dry cells");
                }
            lastShoreInfo = sb.ToString();
        }

        private static void FitFreshShelf(List<int> realCells, float[] shore, TerrainDef[] terrain, string deepName, out float shelf, out float minDeep)
        {
            int maxD = 0;
            for (int k = 0; k < realCells.Count; k++)
                maxD = Math.Max(maxD, Mathf.CeilToInt(shore[realCells[k]]));
            var deepAt = new int[maxD + 2];
            var shallowAt = new int[maxD + 2];
            minDeep = float.MaxValue;
            for (int k = 0; k < realCells.Count; k++)
            {
                int at = realCells[k];
                int b = Mathf.Clamp(Mathf.CeilToInt(shore[at]), 0, maxD + 1);
                bool isDeep = deepName != null ? terrain[at].defName == deepName : DeepWater(terrain[at]);
                if (isDeep) { deepAt[b]++; minDeep = Mathf.Min(minDeep, shore[at]); }
                else shallowAt[b]++;
            }
            int best = 0, bestErr = int.MaxValue;
            for (int t = 0; t <= maxD + 1; t++)
            {
                int err = 0;
                for (int b = 0; b <= maxD + 1; b++) err += b <= t ? deepAt[b] : shallowAt[b];
                if (err < bestErr) { bestErr = err; best = t; }
            }
            shelf = best + 0.5f;
            if (minDeep == float.MaxValue) minDeep = shelf;
        }

        private static void ShapeWaterDepth(Ctx cx, byte[] family, bool[] real, TerrainDef[] terrain)
        {
            Snapshot s = cx.snap;
            int stride = s.DomainW, rows = s.DomainH, count = family.Length;
            int fw = s.sizeX, fh = s.sizeZ, wx = s.widthX, wz = s.widthZ;
            var distance = new int[count];
            var queue = new Queue<int>();

            float[] freshShore = null;
            bool[] deepMask = null;
            EdgeExtrapolator dext = null;
            int mapFreshTotal = 0, mapFreshDeep = 0;
            float mapShelf = float.MaxValue, mapMinDeep = float.MaxValue;

            if (hydro)
            {
                var notFresh = new bool[count];
                bool anyFresh = false;
                for (int i = 0; i < count; i++) { notFresh[i] = family[i] != Fresh; anyFresh |= !notFresh[i]; }
                if (!anyFresh) return;
                freshShore = FieldOps.Distance(notFresh, stride, rows);

                deepMask = new bool[fw * fh];
                var allRealFresh = new List<int>();
                for (int z = 0; z < fh; z++)
                    for (int x = 0; x < fw; x++)
                    {
                        int di = (z + wz) * stride + (x + wx);
                        if (family[di] != Fresh || !DepthPair(terrain[di], out _, out string deepN)) continue;
                        mapFreshTotal++;
                        allRealFresh.Add(di);
                        if (terrain[di].defName == deepN)
                        {
                            deepMask[z * fw + x] = true;
                            mapFreshDeep++;
                        }
                    }
                if (mapFreshDeep > 0)
                {
                    dext = new EdgeExtrapolator(FieldOps.Signed(deepMask, fw, fh, 32f), null, fw, fh, 12f, 1f, anchorEdge: true);
                    FitFreshShelf(allRealFresh, freshShore, terrain, null, out mapShelf, out mapMinDeep);
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    if (!DepthPair(terrain[i], out _, out _)) continue;
                    int x = i % stride, z = i / stride;
                    byte f = family[i];
                    if (x > 0 && family[i - 1] != f || x + 1 < stride && family[i + 1] != f ||
                        z > 0 && family[i - stride] != f || z + 1 < rows && family[i + stride] != f)
                    {
                        distance[i] = 1;
                        queue.Enqueue(i);
                    }
                }
                FloodDistances(stride, rows, queue, (from, to) =>
                {
                    if (distance[to] != 0 || family[to] != family[from]) return false;
                    distance[to] = distance[from] + 1;
                    return true;
                });
            }

            int mapFreshDeepStart = int.MaxValue;
            if (!hydro)
            {
                for (int i = 0; i < count; i++)
                {
                    if (!real[i] || family[i] != Fresh || !DepthPair(terrain[i], out _, out string deepN)) continue;
                    mapFreshTotal++;
                    if (terrain[i].defName == deepN)
                    {
                        mapFreshDeep++;
                        mapFreshDeepStart = Math.Min(mapFreshDeepStart, Math.Max(1, distance[i]));
                    }
                }
            }

            var seen = new bool[count];
            for (int i = 0; i < count; i++)
            {
                if (seen[i] || family[i] == 0 || family[i] == Marsh) continue;
                if (hydro && (family[i] == Ocean || family[i] == Moving)) continue;
                var body = new WaterBody();
                void Sample(int at)
                {
                    seen[at] = true;
                    if (!DepthPair(terrain[at], out _, out string deep)) return;
                    if (real[at])
                    {
                        body.real++;
                        body.realCells.Add(at);
                        if (terrain[at].defName == deep)
                        {
                            body.deep++;
                            body.deepestStart = Math.Min(body.deepestStart, Math.Max(1, distance[at]));
                        }
                    }
                    else if (s.feature[at] == 0) body.exterior.Add(at);
                }
                Sample(i);
                queue.Enqueue(i);
                FloodDistances(stride, rows, queue, (from, to) =>
                {
                    if (seen[to] || family[to] != family[from]) return false;
                    Sample(to);
                    return true;
                });
                if (body.exterior.Count == 0) continue;
                DepthPair(terrain[body.exterior[0]], out string shallowName, out string deepName);
                TerrainDef shallow = DefDatabase<TerrainDef>.GetNamedSilentFail(shallowName),
                    deepDef = DefDatabase<TerrainDef>.GetNamedSilentFail(deepName);
                if (!cx.water.Supported(shallow)) continue;

                if (hydro)
                {
                    bool allowDeep = false;
                    float shelf = mapShelf, minDeep = mapMinDeep;
                    if (cx.water.Supported(deepDef) && mapFreshDeep > 0)
                    {
                        if (body.real > 0 && body.deep > 0)
                        {
                            allowDeep = true;
                            FitFreshShelf(body.realCells, freshShore, terrain, deepName, out shelf, out minDeep);
                        }
                        else if (body.real > 0 && body.deep == 0)
                        {
                            float maxRealShore = 0f;
                            for (int k = 0; k < body.realCells.Count; k++)
                            {
                                float sd = freshShore[body.realCells[k]];
                                if (sd > maxRealShore) maxRealShore = sd;
                            }
                            if (maxRealShore < mapShelf) allowDeep = true;
                        }
                        else if (body.real == 0)
                        {
                            allowDeep = true;
                        }
                    }

                    foreach (int at in body.exterior)
                    {
                        if (!allowDeep) { s.terrain[at] = s.TerrainIndexFor(shallow); continue; }
                        int x = s.LocalX(at), z = s.LocalZ(at);
                        float noise = 2.5f * (Noise.Natural(x * 0.05f, z * 0.05f, cx.seed + 1411) - 0.5f) * 2f;
                        float far = freshShore[at] - shelf + noise;
                        bool isDeep;
                        if (body.real > 0)
                        {
                            float near = dext.Eval(x, z, out float d);
                            float w = Mathf.Exp(-(d / 10f) * (d / 10f));
                            float val = w * near + (1f - w) * far;
                            isDeep = val > 0f && (freshShore[at] >= Mathf.Max(1.5f, minDeep - 2f) || (d <= 3.5f && near > 0f && freshShore[at] >= 1.5f));
                            if (isDeep && s.Depth(x, z) == 1)
                            {
                                int bx = Mathf.Clamp(x, 0, fw - 1), bz = Mathf.Clamp(z, 0, fh - 1);
                                if (!deepMask[bz * fw + bx]) isDeep = false;
                            }
                        }
                        else
                        {
                            isDeep = far > 0f && freshShore[at] >= minDeep;
                        }
                        s.terrain[at] = s.TerrainIndexFor(isDeep ? deepDef : shallow);
                    }
                    continue;
                }

                int budget = 0;
                if (cx.water.Supported(deepDef))
                {
                    if (body.real > 0)
                        budget = Mathf.RoundToInt(body.exterior.Count * (float)body.deep / body.real);
                    else if (family[body.exterior[0]] == Fresh && mapFreshDeep > 0 && mapFreshTotal > 0)
                    {
                        budget = Mathf.RoundToInt(body.exterior.Count * (float)mapFreshDeep / mapFreshTotal);
                        body.deepestStart = mapFreshDeepStart;
                    }
                }
                if (body.real > 0)
                    foreach (int at in body.exterior)
                        if (terrain[at] == deepDef && s.Depth(s.LocalX(at), s.LocalZ(at)) <= 2) budget--;
                if (budget > 0)
                    body.exterior.Sort((a, b) =>
                    {
                        int compare = distance[b].CompareTo(distance[a]);
                        if (compare != 0) return compare;
                        return Noise.Hash(a % stride, a / stride, cx.seed).CompareTo(Noise.Hash(b % stride, b / stride, cx.seed));
                    });
                foreach (int at in body.exterior)
                {
                    int x = s.LocalX(at), z = s.LocalZ(at);
                    if (s.Depth(x, z) <= 2 && body.real > 0) continue;
                    if (budget > 0 && distance[at] >= body.deepestStart)
                    {
                        s.terrain[at] = s.TerrainIndexFor(deepDef);
                        budget--;
                    }
                    else s.terrain[at] = s.TerrainIndexFor(shallow);
                }
            }
        }

        private static bool DepthPair(TerrainDef t, out string shallow, out string deep)
        {
            (shallow, deep) = t?.defName switch
            {
                "WaterShallow" or "WaterDeep" => ("WaterShallow", "WaterDeep"),
                "WaterOceanShallow" or "WaterOceanDeep" => ("WaterOceanShallow", "WaterOceanDeep"),
                "WaterMovingShallow" or "WaterMovingChestDeep" => ("WaterMovingShallow", "WaterMovingChestDeep"),
                _ => InferredPair(t)
            };
            return shallow != null;
        }

        private static readonly Dictionary<TerrainDef, bool> deepWater = new();
        private static bool DeepWater(TerrainDef t)
        {
            if (t == null || !t.IsWater) return false;
            if (!deepWater.TryGetValue(t, out bool d))
            {
                d = true;
                if (t.affordances != null)
                    foreach (TerrainAffordanceDef a in t.affordances)
                        if (a.defName == "ShallowWater") { d = false; break; }
                deepWater[t] = d;
            }
            return d;
        }

        private static (string, string) InferredPair(TerrainDef t)
        {
            byte fam = WaterFamily(t);
            if (fam == 0) return (null, null);
            string n = t.defName;
            bool deep = DeepWater(t);
            string[] tries = deep
                ? new[] { n.Replace("ChestDeep", "Shallow"), n.Replace("Deep", "Shallow") }
                : new[] { n.Replace("Shallow", "ChestDeep"), n.Replace("Shallow", "Deep") };
            foreach (string other in tries)
            {
                if (other == n) continue;
                TerrainDef o = DefDatabase<TerrainDef>.GetNamedSilentFail(other);
                if (o == null || WaterFamily(o) != fam || DeepWater(o) == deep) continue;
                return deep ? (other, n) : (n, other);
            }
            return (null, null);
        }

        private static void FloodDistances(int stride, int rows, Queue<int> queue, Func<int, int, bool> step)
        {
            while (queue.TryDequeue(out int i))
            {
                int x = i % stride, z = i / stride;
                if (x > 0 && step(i, i - 1)) queue.Enqueue(i - 1);
                if (x + 1 < stride && step(i, i + 1)) queue.Enqueue(i + 1);
                if (z > 0 && step(i, i - stride)) queue.Enqueue(i - stride);
                if (z + 1 < rows && step(i, i + stride)) queue.Enqueue(i + stride);
            }
        }
    }
}
