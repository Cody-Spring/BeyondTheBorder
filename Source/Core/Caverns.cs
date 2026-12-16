using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool caverns = true;
        public static string lastCavernInfo = "";

        internal static bool IsCavernMap(Map map)
        {
            if (!caverns) return false;
            IList<TileMutatorDef> muts = map?.TileInfo?.Mutators;
            if (muts == null) return false;
            for (int i = 0; i < muts.Count; i++)
            {
                TileMutatorDef m = muts[i];
                if (m != null && (m.defName == "Cavern" || m.Worker is TileMutatorWorker_Cavern))
                    return true;
            }
            return false;
        }

        private struct EdgeOpening
        {
            public int side, start, end;
            public int Width => end - start + 1;
            public float Center => (start + end) * 0.5f;
        }

        private static readonly int[] CavNX = { 0, 0, -1, 1 };
        private static readonly int[] CavNZ = { -1, 1, 0, 0 };
        private static readonly int[] CavLX = { 1, 1, 0, 0 };
        private static readonly int[] CavLZ = { 0, 0, 1, 1 };
        private static readonly float[] CavOutAngle = { -90f, 90f, 180f, 0f };

        private static void GenerateCavern(Ctx cx, float plantDensity)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Snapshot snap = cx.snap;
            Frame fr = cx.fr;
            Map map = cx.map;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            int wx = snap.widthX, wz = snap.widthZ, dw = snap.DomainW, dh = snap.DomainH, n = dw * dh;
            int seed = cx.seed;

            for (int z = -wz; z < snap.sizeZ + wz; z++)
            {
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    NearestSide(snap, x, z, out int side, out float along);
                    cx.srcSide[i] = (byte)side;
                    cx.srcT[i] = along;
                }
            }

            var oceanMask = new bool[n];
            int oceanCells = PreserveCavernOcean(cx, oceanMask);

            ThingDef[] frameRock = FrameRock(cx);
            ReGrowthBoulders rg = Integrations.Boulders;
            var isFrameMtn = new bool[fn];
            var rockCounts = new Dictionary<ThingDef, int>();
            for (int i = 0; i < fn; i++)
            {
                ThingDef rd = frameRock[i];
                if (rd != null && (rg == null || !rg.all.Contains(rd)))
                {
                    isFrameMtn[i] = true;
                    if (!rd.building.isResourceRock)
                        rockCounts[rd] = rockCounts.TryGetValue(rd) + 1;
                }
            }
            var rockList = new List<ThingDef>();
            var rockShares = new List<float>();
            int totalStone = 0;
            foreach (var kv in rockCounts) totalStone += kv.Value;
            foreach (var kv in rockCounts)
            {
                rockList.Add(kv.Key);
                rockShares.Add(totalStone > 0 ? kv.Value / (float)totalStone : 1f);
            }
            if (rockList.Count == 0 && map.TileInfo != null)
            {
                foreach (ThingDef rd in Find.World.NaturalRockTypesIn(map.Tile))
                {
                    if (rd == null || rockList.Contains(rd)) continue;
                    rockList.Add(rd);
                    rockShares.Add(1f);
                }
            }
            if (rockList.Count == 0)
            {
                rockList.Add(DefDatabase<ThingDef>.GetNamedSilentFail("Granite") ?? ThingDefOf.Sandstone);
                rockShares.Add(1f);
            }
            var rockOrder = new List<(ThingDef def, float share)>(rockList.Count);
            for (int r = 0; r < rockList.Count; r++) rockOrder.Add((rockList[r], rockShares[r]));
            rockOrder.Sort((a, b) => string.CompareOrdinal(a.def.defName, b.def.defName));
            var strataDefs = new ThingDef[rockOrder.Count];
            var strataBias = new float[rockOrder.Count];
            for (int r = 0; r < rockOrder.Count; r++)
            {
                strataDefs[r] = rockOrder[r].def;
                strataBias[r] = 0.16f * Mathf.Log(Mathf.Max(0.05f, rockOrder[r].share));
            }
            TerrainDef fallbackRough = RoughOf(strataDefs[0]) ?? TerrainDefOf.Gravel;

            int caveFloorN = 0, gravelN = 0, poolN = 0, lavaN = 0;
            var poolDefs = new Dictionary<TerrainDef, int>();
            var lavaDefs = new Dictionary<TerrainDef, int>();
            for (int i = 0; i < fn; i++)
            {
                if (isFrameMtn[i]) continue;
                IntVec3 c = fr.Cell(i % fw, i / fw);
                RoofDef roof = map.roofGrid.RoofAt(c);
                if (roof == null || !roof.isNatural) continue;
                TerrainDef top = map.terrainGrid.TopTerrainAt(c);
                if (IsPlayerBuiltTerrain(top)) continue;
                TerrainDef t = GroundAt(map, c);
                if (t == null) continue;
                caveFloorN++;
                if (t == TerrainDefOf.Gravel) gravelN++;
                else if (WaterFamily(t) == Fresh) poolDefs[t] = poolDefs.TryGetValue(t) + 1;
                else if (IsLava(t)) lavaDefs[t] = lavaDefs.TryGetValue(t) + 1;
            }
            TerrainDef cavePoolDef = null;
            int bestPool = 0;
            foreach (var kv in poolDefs) { poolN += kv.Value; if (kv.Value > bestPool) { bestPool = kv.Value; cavePoolDef = kv.Key; } }
            TerrainDef caveLavaDef = null;
            int bestLava = 0;
            foreach (var kv in lavaDefs) { lavaN += kv.Value; if (kv.Value > bestLava) { bestLava = kv.Value; caveLavaDef = kv.Key; } }
            if (cavePoolDef == null)
            {
                TerrainDef ws = DefDatabase<TerrainDef>.GetNamedSilentFail("WaterShallow");
                if (cx.water.Supported(ws)) cavePoolDef = ws;
            }
            float gravelShare = caveFloorN >= 150 ? Mathf.Clamp(gravelN / (float)caveFloorN, 0.16f, 0.48f) : 0.30f;
            float poolShare = cavePoolDef == null ? 0f : (caveFloorN >= 150 ? Mathf.Clamp(poolN / (float)caveFloorN, 0.015f, 0.14f) : 0.035f);
            float lavaShare = caveLavaDef == null || caveFloorN < 150 ? 0f : Mathf.Clamp(lavaN / (float)caveFloorN, 0f, 0.12f);

            var cave = new bool[n];
            var openings = FindEdgeOpenings(cx, isFrameMtn);
            int tunnelsDug = 0;
            int tunnelSerial = 0, carved = 0;
            int rim = Mathf.Clamp(Math.Min(fw, fh) / 10, 1, 32);
            int rimCells = 0, rimOpen = 0;
            for (int z = 0; z < fh; z++)
                for (int x = 0; x < fw; x++)
                {
                    if (Math.Min(Math.Min(x, fw - 1 - x), Math.Min(z, fh - 1 - z)) >= rim) continue;
                    int i = z * fw + x;
                    if (WaterFamily(cx.water.frame[i]) == Ocean) continue;
                    rimCells++;
                    if (!isFrameMtn[i]) rimOpen++;
                }
            float openShare = rimOpen / (float)Math.Max(1, rimCells);
            int openTarget = Mathf.RoundToInt(openShare * (n - fn - oceanCells));
            var rng = new Rng((uint)(seed ^ 0x43617665));

            foreach (EdgeOpening op in openings)
            {
                int reach = Mathf.Clamp(op.Width / 2, 2, 24);
                for (int t = op.start; t <= op.end; t++)
                {
                    int inset = Math.Min(t - op.start, op.end - t);
                    int depth = op.Width <= 2 ? 2 : 1 + Mathf.RoundToInt((reach - 1) *
                        Mathf.Sqrt(Mathf.Clamp01(4f * inset * (op.Width - 1 - inset) /
                            ((op.Width - 1f) * (op.Width - 1f)))));
                    for (int d = 1; d <= depth; d++)
                    {
                        IntVec2 c = ExteriorCell(snap, op.side, t, d);
                        if (!snap.IsExterior(c.x, c.z)) break;
                        int i = snap.Index(c.x, c.z);
                        if (oceanMask[i] || cave[i]) continue;
                        cave[i] = true;
                        carved++;
                    }
                }

                float baseDir = MeasureOpeningDir(fr, isFrameMtn, op);
                IntVec2 mouth = ExteriorCell(snap, op.side, Mathf.RoundToInt(op.Center), 1);
                tunnelsDug += DigCavernTunnel(snap, cave, oceanMask, mouth.x + 0.5f, mouth.z + 0.5f,
                    baseDir, Mathf.Clamp(op.Width, 2.5f, 9f), rng.Range(65, 130), 0, true, seed, ref tunnelSerial, ref rng, ref carved);
            }

            var starts = new List<IntVec2>();
            const int spacing = 56;
            for (int gz = -wz; gz < fh + wz; gz += spacing)
                for (int gx = -wx; gx < fw + wx; gx += spacing)
                {
                    int x = gx + rng.Range(0, spacing), z = gz + rng.Range(0, spacing);
                    if (snap.IsExterior(x, z) && snap.Depth(x, z) >= 14)
                        starts.Add(new IntVec2(x, z));
                }
            for (int left = starts.Count; left > 0 && carved < openTarget * 0.65f; left--)
            {
                int pick = rng.Range(0, left);
                IntVec2 start = starts[pick];
                starts[pick] = starts[left - 1];
                int i = snap.Index(start.x, start.z);
                if (oceanMask[i] || cave[i]) continue;
                tunnelsDug += DigCavernTunnel(snap, cave, oceanMask, start.x + 0.5f, start.z + 0.5f,
                    rng.Value * 360f, 3.8f + rng.Value * 2.0f, rng.Range(65, 145),
                    0, false, seed, ref tunnelSerial, ref rng, ref carved);
            }

            CarveCavernChambers(snap, cave, oceanMask, seed, openTarget - carved);

            CleanupCavernMask(snap, cave, oceanMask);

            var caveCells = new List<int>(n / 3);
            var gravelNoise = new List<float>(n / 3);
            var poolNoise = new List<float>(n / 3);
            int rockTotal = 0, extTotal = 0;

            for (int z = -wz; z < fh + wz; z++)
            {
                for (int x = -wx; x < fw + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    extTotal++;
                    if (oceanMask[i]) continue;

                    int depth = snap.Depth(x, z);
                    ThingDef localRock = ResolveCavernRock(x, z, depth, fw, fh, frameRock, isFrameMtn, strataDefs, strataBias, seed);

                    if (!cave[i])
                    {
                        rockTotal++;
                        cx.cls[i] = Rock;
                        snap.rock[i] = snap.RockIndexFor(localRock);
                        TerrainDef under = RoughOf(localRock) ?? fallbackRough;
                        snap.terrain[i] = snap.TerrainIndexFor(under);
                    }
                    else
                    {
                        cx.cls[i] = Land;
                        snap.rock[i] = 0;
                        if (depth <= 2)
                        {
                            TerrainDef seamT = NearestEdgeCaveTerrain(cx, x, z, isFrameMtn) ?? RoughOf(localRock) ?? fallbackRough;
                            snap.terrain[i] = snap.TerrainIndexFor(seamT);
                            if (seamT.IsWater) cx.cls[i] = Water;
                        }
                        else
                        {
                            TerrainDef rough = RoughOf(localRock) ?? fallbackRough;
                            snap.terrain[i] = snap.TerrainIndexFor(rough);
                            caveCells.Add(i);
                            gravelNoise.Add(Noise.Natural(x * 0.09f, z * 0.09f, seed + 601));
                            poolNoise.Add(Noise.Rounded(x * 0.055f, z * 0.055f, seed + 613));
                        }
                    }
                }
            }

            int gravelPlaced = 0, poolPlaced = 0;
            if (caveCells.Count > 0)
            {
                float[] gSort = gravelNoise.ToArray();
                Array.Sort(gSort);
                float gCut = gSort[Mathf.Clamp(Mathf.RoundToInt(gravelShare * (gSort.Length - 1)), 0, gSort.Length - 1)];

                float pCut = float.MinValue;
                if (cavePoolDef != null && poolShare > 0.005f)
                {
                    float[] pSort = poolNoise.ToArray();
                    Array.Sort(pSort);
                    pCut = pSort[Mathf.Clamp(Mathf.RoundToInt(poolShare * (pSort.Length - 1)), 0, pSort.Length - 1)];
                }
                float lCut = float.MinValue;
                if (caveLavaDef != null && lavaShare > 0.005f)
                {
                    float[] pSort = poolNoise.ToArray();
                    Array.Sort(pSort);
                    lCut = pSort[Mathf.Clamp(Mathf.RoundToInt((1f - lavaShare) * (pSort.Length - 1)), 0, pSort.Length - 1)];
                }

                ushort gravelIdx = snap.TerrainIndexFor(TerrainDefOf.Gravel);
                ushort poolIdx = cavePoolDef != null ? snap.TerrainIndexFor(cavePoolDef) : (ushort)0;
                ushort lavaIdx = caveLavaDef != null ? snap.TerrainIndexFor(caveLavaDef) : (ushort)0;

                for (int k = 0; k < caveCells.Count; k++)
                {
                    int i = caveCells[k];
                    if (cavePoolDef != null && poolNoise[k] < pCut)
                    {
                        snap.terrain[i] = poolIdx;
                        cx.cls[i] = Water;
                        poolPlaced++;
                    }
                    else if (caveLavaDef != null && poolNoise[k] > lCut)
                    {
                        snap.terrain[i] = lavaIdx;
                        cx.cls[i] = Land;
                    }
                    else if (gravelNoise[k] < gCut)
                    {
                        snap.terrain[i] = gravelIdx;
                        gravelPlaced++;
                    }
                }
            }

            if (lavaBanks && caveLavaDef != null) LavaBanks(cx);

            cx.occ = new byte[n];
            snap.ResolveDefs();
            BuildStoneModel(cx);
            PlaceStones(cx);
            int cavePlants = PlaceCavernPlants(cx, plantDensity);

            snap.flags |= Snapshot.FlagCavern;
            float rockPct = extTotal > 0 ? 100f * rockTotal / extTotal : 0f;
            lastCavernInfo = $"cavern: {rockPct:F1}% rock, {openings.Count} border mouths, {tunnelsDug} tunnels, {gravelPlaced} gravel, {poolPlaced} pool, {cavePlants} cave plants"
                + (oceanCells > 0 ? $", {oceanCells} ocean" : "") + $"; {sw.Elapsed.TotalMilliseconds:F1} ms";
            BtbStats.lastMountains = lastCavernInfo;
            BtbStats.lastMountainMs = sw.Elapsed.TotalMilliseconds;
            lastHydroInfo = "";
            lastLakeInfo = "";
            lastRuinsInfo = "";
            lastArcheanTrees = 0;
            lastArcheanCells = 0;
        }

        private static int PreserveCavernOcean(Ctx cx, bool[] oceanMask)
        {
            Snapshot snap = cx.snap;
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            var seen = new Dictionary<TerrainDef, int>();
            bool anyOcean = false;
            for (int i = 0; i < fn; i++)
            {
                TerrainDef t = cx.water.frame[i];
                if (WaterFamily(t) != Ocean) continue;
                anyOcean = true;
                seen[t] = seen.TryGetValue(t) + 1;
            }
            if (!anyOcean) return 0;

            TerrainDef oceanShallow = Observed(cx, "WaterOceanShallow", Ocean, false, seen);
            TerrainDef oceanDeep = Observed(cx, "WaterOceanDeep", Ocean, true, seen, oceanShallow);
            if (oceanShallow == null) return 0;

            var g = new HydroInput
            {
                fw = fw, fh = fh, wdx = snap.widthX, wdz = snap.widthZ, seed = cx.seed,
                family = new byte[fn], deep = new bool[fn], flowX = new float[fn], flowZ = new float[fn],
                oceanDeep = oceanDeep != null, riverDeep = false,
            };
            for (int i = 0; i < fn; i++)
            {
                TerrainDef t = cx.water.frame[i];
                if (WaterFamily(t) != Ocean) continue;
                g.family[i] = Ocean;
                g.deep[i] = DeepWater(t);
            }
            HydroResult r = Hydro.Run(g);
            int placed = 0;
            for (int i = 0; i < oceanMask.Length; i++)
            {
                int x = snap.LocalX(i), z = snap.LocalZ(i);
                if (snap.InMap(x, z)) continue;
                byte k = r.kind[i];
                if (k != HydroResult.OceanShallow && k != HydroResult.OceanDeep) continue;
                oceanMask[i] = true;
                snap.terrain[i] = snap.TerrainIndexFor(k == HydroResult.OceanDeep ? oceanDeep : oceanShallow);
                snap.rock[i] = 0; snap.feature[i] = 0; snap.flowX[i] = 0; snap.flowZ[i] = 0;
                cx.cls[i] = Water;
                placed++;
            }
            if (placed > 0) snap.flags |= Snapshot.FlagHydro;
            return placed;
        }

        private static List<EdgeOpening> FindEdgeOpenings(Ctx cx, bool[] isFrameMtn)
        {
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ;
            var list = new List<EdgeOpening>();
            for (int s = 0; s < 4; s++)
            {
                int len = s < 2 ? fw : fh;
                int start = -1;
                for (int t = 0; t <= len; t++)
                {
                    bool open = false;
                    if (t < len)
                    {
                        int x = s < 2 ? t : (s == 2 ? 0 : fw - 1);
                        int z = s >= 2 ? t : (s == 0 ? 0 : fh - 1);
                        int fi = z * fw + x;
                        open = !isFrameMtn[fi] && WaterFamily(cx.water.frame[fi]) != Ocean;
                    }
                    if (open && start < 0) start = t;
                    else if (!open && start >= 0)
                    {
                        list.Add(new EdgeOpening { side = s, start = start, end = t - 1 });
                        start = -1;
                    }
                }
            }
            return list;
        }

        private static float MeasureOpeningDir(Frame fr, bool[] isFrameMtn, EdgeOpening op)
        {
            int fw = fr.sizeX, fh = fr.sizeZ;
            int s = op.side;
            float outAngle = CavOutAngle[s];
            int nx = CavNX[s], nz = CavNZ[s];
            float mx = s < 2 ? op.Center : (s == 2 ? 0f : fw - 1f);
            float mz = s >= 2 ? op.Center : (s == 0 ? 0f : fh - 1f);

            const int MaxSteps = 14;
            var visited = new HashSet<int>();
            var q = new Queue<(int x, int z, int d)>();
            for (int t = op.start; t <= op.end; t++)
            {
                int x = s < 2 ? t : (s == 2 ? 0 : fw - 1);
                int z = s >= 2 ? t : (s == 0 ? 0 : fh - 1);
                int fi = z * fw + x;
                if (visited.Add(fi)) q.Enqueue((x, z, 0));
            }
            double sumX = 0, sumZ = 0, sumW = 0;
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                if (cur.d > 0)
                {
                    double w = cur.d;
                    sumX += cur.x * w;
                    sumZ += cur.z * w;
                    sumW += w;
                }
                if (cur.d >= MaxSteps) continue;
                for (int k = 0; k < 4; k++)
                {
                    int ax = cur.x + CavNX[k], az = cur.z + CavNZ[k];
                    if (ax < 0 || az < 0 || ax >= fw || az >= fh) continue;
                    int fi = az * fw + ax;
                    if (isFrameMtn[fi] || !visited.Add(fi)) continue;
                    q.Enqueue((ax, az, cur.d + 1));
                }
            }
            if (sumW < 4.0) return outAngle;
            float vx = mx - (float)(sumX / sumW);
            float vz = mz - (float)(sumZ / sumW);
            if (vx * nx + vz * nz <= 0.1f) return outAngle;
            float measured = Mathf.Atan2(vz, vx) * Mathf.Rad2Deg;
            float delta = Mathf.Clamp(Mathf.DeltaAngle(outAngle, measured), -55f, 55f);
            return outAngle + delta;
        }

        private static int DigCavernTunnel(
            Snapshot snap, bool[] cave, bool[] oceanMask,
            float startX, float startZ, float dirDeg, float width, int maxSteps,
            int branchDepth, bool fromEdge, int seed, ref int serial, ref Rng rng, ref int carved)
        {
            int tid = ++serial;
            int count = 1;
            float x = startX, z = startZ;
            float dir = dirDeg;
            float dist = 0f;
            int sinceBranch = 0;
            int overlapRun = 0;
            bool branchedLeft = false, branchedRight = false;
            var own = new HashSet<int>();

            int totalSubSteps = maxSteps * 2;
            for (int step = 0; step < totalSubSteps; step++)
            {
                int ix = Mathf.FloorToInt(x), iz = Mathf.FloorToInt(z);
                if (!snap.IsExterior(ix, iz)) break;
                int centerIdx = snap.Index(ix, iz);
                if (oceanMask[centerIdx]) break;

                float wNoise = (Noise.Fbm(x * 0.055f, z * 0.055f, seed + 701 + tid * 13) - 0.5f) * 3.0f;
                float curW = Mathf.Clamp(width + wNoise, 1.8f, Mathf.Max(8.2f, width));
                float rad = curW * 0.5f;
                if (!fromEdge || dist > 30f)
                {
                    float setback = 4f + 14f * Noise.Value(ix * 0.045f, iz * 0.045f, seed + 719);
                    if (snap.Depth(ix, iz) <= rad + setback) break;
                }
                int rCeil = Mathf.CeilToInt(rad);
                float r2 = rad * rad;

                bool hitOther = false;
                for (int dz = -rCeil; dz <= rCeil; dz++)
                {
                    for (int dx = -rCeil; dx <= rCeil; dx++)
                    {
                        if (dx * dx + dz * dz > r2) continue;
                        int cx0 = ix + dx, cz0 = iz + dz;
                        if (!snap.IsExterior(cx0, cz0)) continue;
                        int j = snap.Index(cx0, cz0);
                        if (oceanMask[j]) continue;
                        if (snap.Depth(cx0, cz0) <= 2) continue;
                        if (!cave[j]) carved++;
                        if (cave[j] && !own.Contains(j)) hitOther = true;
                        cave[j] = true;
                        own.Add(j);
                    }
                }

                if (hitOther && dist > 10f)
                {
                    overlapRun++;
                    if (overlapRun >= 8) break;
                }
                else overlapRun = 0;

                if (branchDepth < 2 && dist >= 16f && sinceBranch >= 20 && width >= 2.6f)
                {
                    if (!branchedLeft && rng.Value < 0.022f)
                    {
                        branchedLeft = true;
                        sinceBranch = 0;
                        float bDir = dir + rng.Range(42, 82);
                        float bW = Mathf.Max(2.2f, width * (0.72f + rng.Value * 0.18f));
                        count += DigCavernTunnel(snap, cave, oceanMask, x, z, bDir, bW,
                            rng.Range(35, 85), branchDepth + 1, false, seed, ref serial, ref rng, ref carved);
                    }
                    else if (!branchedRight && rng.Value < 0.022f)
                    {
                        branchedRight = true;
                        sinceBranch = 0;
                        float bDir = dir - rng.Range(42, 82);
                        float bW = Mathf.Max(2.2f, width * (0.72f + rng.Value * 0.18f));
                        count += DigCavernTunnel(snap, cave, oceanMask, x, z, bDir, bW,
                            rng.Range(35, 85), branchDepth + 1, false, seed, ref serial, ref rng, ref carved);
                    }
                }

                float radAng = dir * Mathf.Deg2Rad;
                x += Mathf.Cos(radAng) * 0.5f;
                z += Mathf.Sin(radAng) * 0.5f;
                dist += 0.5f;
                sinceBranch++;

                float turn = (Noise.Fbm(dist * 0.032f, tid * 3.71f, seed + 733) - 0.5f) * 135f;
                dir = dirDeg + turn * Mathf.Clamp01(dist / 10f);
                width -= width > 7f ? 0.24f : 0.01f;
                if (width < 1.8f) break;
            }
            return count;
        }

        private static void CarveCavernChambers(Snapshot snap, bool[] cave, bool[] oceanMask, int seed, int remaining)
        {
            if (remaining <= 0) return;
            int wx = snap.widthX, wz = snap.widthZ, fw = snap.sizeX, fh = snap.sizeZ;
            int n = snap.DomainW * snap.DomainH;
            var field = new float[n];
            var samples = new List<float>(n / 2);

            for (int z = -wz; z < fh + wz; z++)
            {
                for (int x = -wx; x < fw + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (cave[i] || oceanMask[i]) continue;
                    if (snap.Depth(x, z) <= 2) continue;
                    float dxW = (Noise.Fbm(x * 0.018f, z * 0.018f, seed + 401) - 0.5f) * 26f;
                    float dzW = (Noise.Fbm(x * 0.018f + 13.7f, z * 0.018f - 8.3f, seed + 409) - 0.5f) * 26f;
                    float v = Noise.Rounded((x + dxW) * 0.040f, (z + dzW) * 0.040f, seed + 419);
                    v += (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 26f, snap.Depth(x, z))));
                    field[i] = v;
                    samples.Add(v);
                }
            }
            if (samples.Count == 0) return;
            samples.Sort();
            float cut = samples[Math.Min(remaining - 1, samples.Count - 1)];


            for (int z = -wz; z < fh + wz; z++)
            {
                for (int x = -wx; x < fw + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (cave[i] || oceanMask[i]) continue;
                    if (snap.Depth(x, z) > 2 && field[i] <= cut)
                        cave[i] = true;
                }
            }
        }

        private static void CleanupCavernMask(Snapshot snap, bool[] cave, bool[] oceanMask)
        {
            int dw = snap.DomainW, n = cave.Length, wx = snap.widthX, wz = snap.widthZ;
            var seen = new bool[n];
            var comp = new List<int>(32);
            var q = new Queue<int>();

            for (int pass = 0; pass < 2; pass++)
            {
                bool target = pass == 0;
                int minSize = target ? 16 : 4;
                Array.Clear(seen, 0, n);
                for (int start = 0; start < n; start++)
                {
                    if (seen[start] || oceanMask[start] || cave[start] != target) continue;
                    int sx = start % dw - wx, sz = start / dw - wz;
                    if (snap.InMap(sx, sz)) continue;
                    comp.Clear();
                    bool touchesNear = false;
                    seen[start] = true;
                    q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        int cur = q.Dequeue();
                        comp.Add(cur);
                        int ax = cur % dw - wx, az = cur / dw - wz;
                        if (snap.Depth(ax, az) <= 2) touchesNear = true;
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = ax + CavNX[k], nz = az + CavNZ[k];
                            if (!snap.InDomain(nx, nz)) continue;
                            if (snap.InMap(nx, nz)) { touchesNear = true; continue; }
                            int j = snap.Index(nx, nz);
                            if (seen[j] || oceanMask[j] || cave[j] != target) continue;
                            seen[j] = true;
                            q.Enqueue(j);
                        }
                    }
                    if (!touchesNear && comp.Count < minSize)
                        for (int c = 0; c < comp.Count; c++) cave[comp[c]] = !target;
                }
            }
        }

        private static ThingDef ResolveCavernRock(
            int x, int z, int depth, int fw, int fh,
            ThingDef[] frameRock, bool[] isFrameMtn,
            ThingDef[] strataDefs, float[] strataBias, int seed)
        {
            ThingDef edgeRock = null;
            if (depth <= 14)
            {
                int ex = Mathf.Clamp(x, 0, fw - 1);
                int ez = Mathf.Clamp(z, 0, fh - 1);
                int fi = ez * fw + ex;
                if (isFrameMtn[fi]) edgeRock = frameRock[fi];
            }
            if (depth <= 2 && edgeRock != null) return edgeRock;
            if (strataDefs.Length == 1) return strataDefs[0];

            float edgeBonus = 0f;
            if (edgeRock != null && !edgeRock.building.isResourceRock && depth <= 14)
                edgeBonus = (1f - Mathf.InverseLerp(2f, 14f, depth)) * 0.65f;

            ThingDef best = strataDefs[0];
            float bestScore = float.MinValue;
            for (int r = 0; r < strataDefs.Length; r++)
            {
                float s = Noise.Fbm(x * 0.014f, z * 0.014f, seed + 311 + r * 37) + strataBias[r];
                if (edgeBonus > 0f && strataDefs[r] == edgeRock) s += edgeBonus;
                if (s > bestScore) { bestScore = s; best = strataDefs[r]; }
            }
            return best;
        }

        private static TerrainDef NearestEdgeCaveTerrain(Ctx cx, int x, int z, bool[] isFrameMtn)
        {
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ;
            int ex = Mathf.Clamp(x, 0, fw - 1);
            int ez = Mathf.Clamp(z, 0, fh - 1);
            int fi = ez * fw + ex;
            if (!isFrameMtn[fi])
            {
                TerrainDef t = GroundAt(cx.map, fr.Cell(ex, ez));
                if (t != null && WaterFamily(t) != Ocean) return t;
            }
            for (int r = 1; r <= 4; r++)
            {
                for (int dz = -r; dz <= r; dz++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;
                        int nx = ex + dx, nz = ez + dz;
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int nfi = nz * fw + nx;
                        if (isFrameMtn[nfi]) continue;
                        TerrainDef t = GroundAt(cx.map, fr.Cell(nx, nz));
                        if (t != null && WaterFamily(t) != Ocean) return t;
                    }
                }
            }
            return null;
        }

        private static int PlaceCavernPlants(Ctx cx, float density)
        {
            if (density <= 0f) return 0;
            Snapshot snap = cx.snap;
            Frame fr = cx.fr;
            Map map = cx.map;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;

            var obsCounts = new Dictionary<ThingDef, int>();
            var growthSum = new Dictionary<ThingDef, float>();
            int roofedFertile = 0, obsTotal = 0;
            for (int i = 0; i < fn; i++)
            {
                IntVec3 c = fr.Cell(i % fw, i / fw);
                RoofDef roof = map.roofGrid.RoofAt(c);
                if (roof == null || !roof.isNatural) continue;
                if (c.GetEdifice(map) != null) continue;
                TerrainDef t = GroundAt(map, c);
                if (t == null || t.IsWater) continue;
                if (t.fertility >= 0.5f) roofedFertile++;
                Plant p = c.GetPlant(map);
                if (p == null || p.sown || p.def.plant == null || !p.def.plant.cavePlant || Special(p.def)) continue;
                obsCounts[p.def] = obsCounts.TryGetValue(p.def) + 1;
                growthSum[p.def] = growthSum.TryGetValue(p.def) + p.Growth;
                obsTotal++;
            }

            var species = new List<(ThingDef def, float weight, float meanGrowth)>();
            var seen = new HashSet<ThingDef>();
            foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (d.plant == null || !d.plant.cavePlant || Special(d)) continue;
                float w = d.plant.cavePlantWeight;
                int obs = obsCounts.TryGetValue(d);
                if (w <= 0f && obs == 0) continue;
                float effW = obsTotal >= 20 ? (obs * 2f + w * 4f) : (w + obs * 0.5f);
                if (effW <= 0f) continue;
                float mg = obs > 0 ? growthSum[d] / obs : 0.72f;
                species.Add((d, effW, mg));
                seen.Add(d);
            }
            foreach (var kv in obsCounts)
            {
                if (seen.Contains(kv.Key)) continue;
                species.Add((kv.Key, kv.Value, growthSum[kv.Key] / kv.Value));
            }
            if (species.Count == 0) return 0;
            species.Sort((a, b) => a.def.shortHash.CompareTo(b.def.shortHash));

            float obsDens = roofedFertile >= 80 ? obsTotal / (float)roofedFertile : 0f;
            float baseDens = obsDens > 0.04f ? Mathf.Clamp(obsDens, 0.08f, 0.42f) : 0.24f;

            int wx = snap.widthX, wz = snap.widthZ;
            int seed = snap.seed ^ 0x63617670;
            int placed = 0;
            var eligible = new List<(ThingDef def, float weight, float meanGrowth)>(species.Count);

            for (int z = -wz; z < snap.sizeZ + wz; z++)
            {
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (cx.occ[i] != 0 || snap.rock[i] != 0 || cx.cls[i] != Land) continue;
                    TerrainDef terr = snap.terrainDefs[snap.terrain[i]];
                    if (terr == null || terr.IsWater) continue;

                    eligible.Clear();
                    float totalW = 0f;
                    for (int s = 0; s < species.Count; s++)
                    {
                        if (!CanGrowOn(species[s].def, terr)) continue;
                        eligible.Add(species[s]);
                        totalW += species[s].weight;
                    }
                    if (eligible.Count == 0 || totalW <= 0f) continue;

                    float fertScale = terr.fertility >= 0.4f ? 1f : 0.25f;
                    float clump = 0.25f + 1.5f * Noise.Fbm(x * 0.11f, z * 0.11f, seed + 17);
                    float chance = density * baseDens * fertScale * clump;
                    if (Noise.Hash(x, z, seed + 3) >= chance) continue;

                    uint h = Noise.HashU(x, z, seed);
                    float roll = Noise.Hash(x, z, seed + 7) * totalW;
                    ThingDef pick = eligible[0].def;
                    float mg = eligible[0].meanGrowth;
                    for (int s = 0; s < eligible.Count; s++)
                    {
                        pick = eligible[s].def;
                        mg = eligible[s].meanGrowth;
                        if (roll < eligible[s].weight) break;
                        roll -= eligible[s].weight;
                    }
                    float growth = Mathf.Clamp(mg + (Noise.Hash(x, z, seed + 4) - 0.5f) * 0.35f, 0.2f, 1f);
                    cx.occ[i] = 3;
                    snap.decos.Add(new Deco
                    {
                        def = snap.ThingIndexFor(pick),
                        x = x + 0.5f,
                        z = z + 0.5f,
                        growth = growth,
                        variant = (byte)(h >> 16),
                        flags = (byte)(((h >> 24) & 1) != 0 ? Deco.FlagFlip : 0),
                        color = new Color32(255, 255, 255, 255),
                        seed = (ushort)(h ^ (h >> 16)),
                    });
                    placed++;
                }
            }
            return placed;
        }
    }
}
