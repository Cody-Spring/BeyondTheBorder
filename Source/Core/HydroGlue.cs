using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool hydro = true;
        public static string lastHydroInfo = "";

        public const float FlowScale = 32f;

        private static void ReserveRiverBands(Ctx cx)
        {
            foreach (Side sd in cx.sides)
                for (int t = 0; t < sd.len; t++)
                    for (int k = 0; k < Band; k++)
                        if (sd.band[t, k].terrain != null && sd.band[t, k].terrain.IsRiver) sd.featureCell[t, k] = true;
        }

        private static TerrainDef Observed(Ctx cx, string defName, byte family, bool deep, Dictionary<TerrainDef, int> seen, TerrainDef shallow = null)
        {
            TerrainDef named = DefDatabase<TerrainDef>.GetNamedSilentFail(defName);
            if (cx.water.Supported(named)) return named;
            if (deep && shallow != null && DepthPair(shallow, out _, out string sib))
            {
                TerrainDef paired = DefDatabase<TerrainDef>.GetNamedSilentFail(sib);
                if (paired != shallow && cx.water.Supported(paired)) return paired;
            }
            TerrainDef best = null; int bestN = 0;
            foreach (var kv in seen)
                if (WaterFamily(kv.Key) == family && DeepWater(kv.Key) == deep && kv.Value > bestN) { best = kv.Key; bestN = kv.Value; }
            return best;
        }

        private static void Hydrology(Ctx cx)
        {
            Snapshot snap = cx.snap;
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            var g = new HydroInput
            {
                fw = fw, fh = fh, wdx = snap.widthX, wdz = snap.widthZ, seed = cx.seed,
                family = new byte[fn], deep = new bool[fn], flowX = new float[fn], flowZ = new float[fn],
            };
            var seen = new Dictionary<TerrainDef, int>();
            for (int i = 0; i < fn; i++)
            {
                TerrainDef t = cx.water.frame[i];
                byte f = WaterFamily(t);
                g.family[i] = f;
                if (f == 0) continue;
                seen[t] = seen.TryGetValue(t) + 1;
                g.deep[i] = DeepWater(t);
                if (f == Moving)
                {
                    Vector3 mv = cx.map.waterInfo.GetWaterMovement(fr.Cell(i % fw, i / fw).ToVector3Shifted());
                    g.flowX[i] = mv.x; g.flowZ[i] = mv.z;
                }
            }
            TerrainDef oceanShallow = Observed(cx, "WaterOceanShallow", Ocean, false, seen);
            TerrainDef oceanDeep = Observed(cx, "WaterOceanDeep", Ocean, true, seen, oceanShallow);
            TerrainDef riverShallow = Observed(cx, "WaterMovingShallow", Moving, false, seen);
            TerrainDef riverDeep = Observed(cx, "WaterMovingChestDeep", Moving, true, seen, riverShallow);
            g.oceanDeep = oceanDeep != null;
            g.riverDeep = riverDeep != null;
            if (oceanShallow == null) for (int i = 0; i < fn; i++) if (g.family[i] == Ocean) g.family[i] = 0;
            if (riverShallow == null) for (int i = 0; i < fn; i++) if (g.family[i] == Moving) g.family[i] = 0;

            HydroResult r = Hydro.Run(g);
            lastHydroInfo = r.Info();

            int n = snap.DomainW * snap.DomainH;
            for (int i = 0; i < n; i++)
            {
                int x = snap.LocalX(i), z = snap.LocalZ(i);
                if (snap.InMap(x, z)) continue;
                byte k = r.kind[i];
                if (k == HydroResult.OceanShallow || k == HydroResult.OceanDeep)
                {
                    snap.terrain[i] = snap.TerrainIndexFor(k == HydroResult.OceanDeep ? oceanDeep : oceanShallow);
                    snap.rock[i] = 0; snap.feature[i] = 0; snap.flowX[i] = 0; snap.flowZ[i] = 0;
                    cx.cls[i] = Water;
                    continue;
                }
                if (k == HydroResult.RiverShallow || k == HydroResult.RiverDeep)
                {
                    snap.terrain[i] = snap.TerrainIndexFor(k == HydroResult.RiverDeep ? riverDeep : riverShallow);
                    snap.rock[i] = 0; snap.feature[i] = 1;
                    snap.flowX[i] = (sbyte)Mathf.Clamp(Mathf.RoundToInt(r.flowX[i] * FlowScale), -127, 127);
                    snap.flowZ[i] = (sbyte)Mathf.Clamp(Mathf.RoundToInt(r.flowZ[i] * FlowScale), -127, 127);
                    cx.cls[i] = Water;
                    continue;
                }
                if (cx.cls[i] != Water) continue;
                byte fam = WaterFamily(TerrainOf(snap, i));
                if (fam == Moving || fam == Ocean && r.oceanModel != null) MakeLand(cx, i);
            }
            if (lakeShapes) ShapeLakes(cx, r, seen);
            snap.flags |= Snapshot.FlagHydro;
        }

        public static bool lakeShapes = true;
        public static string lastLakeInfo = "";

        private sealed class LakeComp
        {
            public int id, area, minX, maxX, minZ, maxZ;
            public readonly List<int> cells = new List<int>();
            public TerrainDef shallowDef;
        }

        private sealed class LakeRun
        {
            public int side, compId, t0, t1;
            public bool merged;
            public int W => t1 - t0 + 1;
        }

        private static readonly int[] LakeNX = { 0, 0, -1, 1 }, LakeNZ = { -1, 1, 0, 0 };

        private static int InwardReach(int[] compId, int comp, int side, int fw, int fh, int t0, int t1)
        {
            int maxIn = side < 2 ? fh : fw;
            int best = 1;
            for (int t = t0; t <= t1; t++)
            {
                int d = 0;
                for (; d < maxIn; d++)
                {
                    int x = side < 2 ? t : (side == 2 ? d : fw - 1 - d);
                    int z = side >= 2 ? t : (side == 0 ? d : fh - 1 - d);
                    if (compId[z * fw + x] != comp) break;
                }
                if (d > best) best = d;
            }
            return best;
        }

        private static float LinearSlope(List<(int d, int v)> pts)
        {
            if (pts.Count < 3) return 0f;
            double sx = 0, sy = 0, sxx = 0, sxy = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                sx += pts[i].d;
                sy += pts[i].v;
            }
            double mx = sx / pts.Count, my = sy / pts.Count;
            for (int i = 0; i < pts.Count; i++)
            {
                double dx = pts[i].d - mx;
                sxx += dx * dx;
                sxy += dx * (pts[i].v - my);
            }
            return sxx > 1e-6 ? (float)(sxy / sxx) : 0f;
        }

        private static float ComputeCapExtent(int[] compId, LakeRun run, int fw, int fh, int maxOut, out int rRun, out float drift)
        {
            int s = run.side, sideLen = s < 2 ? fw : fh;
            int t0 = run.t0, t1 = run.t1, W = run.W;
            float h = 0.5f * W;
            rRun = InwardReach(compId, run.compId, s, fw, fh, t0, t1);
            int maxIn = s < 2 ? fh : fw;
            int win = System.Math.Min(rRun - 1, Mathf.Clamp(Mathf.RoundToInt(W * 0.35f), 6, 24));
            var loPts = new List<(int d, int v)>(win + 1);
            var hiPts = new List<(int d, int v)>(win + 1);
            int loB = t0, hiB = t1;
            for (int d = 0; d <= win && d < maxIn; d++)
            {
                int minT = int.MaxValue, maxT = int.MinValue;
                int searchLo = Mathf.Max(0, loB - 6), searchHi = Mathf.Min(sideLen - 1, hiB + 6);
                for (int t = searchLo; t <= searchHi; t++)
                {
                    int x = s < 2 ? t : (s == 2 ? d : fw - 1 - d);
                    int z = s >= 2 ? t : (s == 0 ? d : fh - 1 - d);
                    if (compId[z * fw + x] != run.compId) continue;
                    if (t < minT) minT = t;
                    if (t > maxT) maxT = t;
                }
                if (minT > maxT) break;
                loB = minT; hiB = maxT;
                loPts.Add((d, loB));
                hiPts.Add((d, hiB));
            }

            bool useLo = t0 > 0 && loPts.Count >= 3;
            bool useHi = t1 < sideLen - 1 && hiPts.Count >= 3;
            float sLo = useLo ? -LinearSlope(loPts) : 0f;
            float sHi = useHi ? LinearSlope(hiPts) : 0f;

            float rEff = Mathf.Max(rRun, 0.35f * h);
            float eChord = (h * h) / rEff;
            float ext;
            if (useLo || useHi)
            {
                float avgSlope = (useLo && useHi) ? 0.5f * (sLo + sHi) : (useLo ? sLo : sHi);
                float sConv = Mathf.Clamp(avgSlope, -0.55f, 1.5f);
                float eArc = h / (sConv + Mathf.Sqrt(1f + sConv * sConv));
                ext = Mathf.Sqrt(Mathf.Max(1f, eChord) * Mathf.Max(1f, eArc)) * 1.2f;
            }
            else
            {
                ext = eChord;
            }

            float minExt = Mathf.Clamp(h, 1.5f, 2.5f);
            float maxExt = Mathf.Min(1.15f * W, Mathf.Max(8f, maxOut - 6f));
            if (maxExt < minExt) maxExt = minExt;
            ext = Mathf.Clamp(ext, minExt, maxExt);

            drift = (useLo && useHi) ? Mathf.Clamp(0.5f * (sLo - sHi), -0.35f, 0.35f) : 0f;
            if (Mathf.Abs(drift) * ext > 0.35f * h)
                drift = Mathf.Sign(drift) * (0.35f * h / Mathf.Max(ext, 1e-4f));
            return ext;
        }

        private static void ShapeLakes(Ctx cx, HydroResult hydroRes, Dictionary<TerrainDef, int> seen)
        {
            Snapshot snap = cx.snap;
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            int dw = snap.DomainW, dh = snap.DomainH, n = dw * dh;
            int wx = snap.widthX, wz = snap.widthZ;

            var freshMask = new bool[fn];
            int freshCount = 0;
            for (int i = 0; i < fn; i++)
            {
                if (WaterFamily(cx.water.frame[i]) != Fresh) continue;
                freshMask[i] = true;
                freshCount++;
            }

            int removed = 0;
            for (int i = 0; i < n; i++)
            {
                int x = snap.LocalX(i), z = snap.LocalZ(i);
                if (snap.InMap(x, z) || cx.cls[i] != Water) continue;
                if (WaterFamily(TerrainOf(snap, i)) == Fresh) { MakeLand(cx, i); removed++; }
            }

            TerrainDef freshShallow = Observed(cx, "WaterShallow", Fresh, false, seen)
                ?? Observed(cx, "WaterDeep", Fresh, true, seen);
            if (freshCount == 0 || freshShallow == null)
            {
                lastLakeInfo = $"no fresh lakes (removed {removed} legacy cells)";
                return;
            }

            var compId = new int[fn];
            for (int i = 0; i < fn; i++) compId[i] = -1;
            var comps = new List<LakeComp>();
            var fq = new Queue<int>();
            double wSpanSum = 0.0, wAreaSum = 0.0, areaSum = 0.0;
            int completeArea = 0, realLakes = 0;
            for (int start = 0; start < fn; start++)
            {
                if (!freshMask[start] || compId[start] >= 0) continue;
                int id = comps.Count;
                var comp = new LakeComp { id = id, minX = fw, maxX = -1, minZ = fh, maxZ = -1 };
                bool touchesEdge = false;
                var defCounts = new Dictionary<TerrainDef, int>();
                compId[start] = id;
                fq.Enqueue(start);
                while (fq.Count > 0)
                {
                    int cur = fq.Dequeue(), x = cur % fw, z = cur / fw;
                    comp.cells.Add(cur);
                    if (x < comp.minX) comp.minX = x;
                    if (x > comp.maxX) comp.maxX = x;
                    if (z < comp.minZ) comp.minZ = z;
                    if (z > comp.maxZ) comp.maxZ = z;
                    if (x == 0 || z == 0 || x == fw - 1 || z == fh - 1) touchesEdge = true;
                    TerrainDef ft = cx.water.frame[cur];
                    if (ft != null)
                    {
                        if (DeepWater(ft) && DepthPair(ft, out string shName, out _))
                        {
                            TerrainDef shDef = DefDatabase<TerrainDef>.GetNamedSilentFail(shName);
                            if (shDef != null && cx.water.Supported(shDef)) ft = shDef;
                        }
                        if (!DeepWater(ft)) defCounts[ft] = defCounts.TryGetValue(ft) + 1;
                    }
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (!freshMask[j] || compId[j] >= 0) continue;
                        compId[j] = id;
                        fq.Enqueue(j);
                    }
                }
                int bestDefN = -1;
                foreach (var kv in defCounts)
                    if (kv.Value > bestDefN) { bestDefN = kv.Value; comp.shallowDef = kv.Key; }
                if (comp.shallowDef == null) comp.shallowDef = freshShallow;
                comp.area = comp.cells.Count;
                comps.Add(comp);

                if (comp.area < Mountains.MinArea) continue;
                realLakes++;
                if (!touchesEdge) completeArea += comp.area;
                double span = 0.5 * ((comp.maxX - comp.minX + 1) + (comp.maxZ - comp.minZ + 1));
                wSpanSum += comp.area * span;
                wAreaSum += (double)comp.area * comp.area;
                areaSum += comp.area;
            }

            var runs = new List<LakeRun>();
            for (int side = 0; side < 4; side++)
            {
                int sideLen = side < 2 ? fw : fh;
                var byComp = new Dictionary<int, List<int>>();
                for (int t = 0; t < sideLen; t++)
                {
                    int fx = side < 2 ? t : (side == 2 ? 0 : fw - 1);
                    int fz = side >= 2 ? t : (side == 0 ? 0 : fh - 1);
                    int cid = compId[fz * fw + fx];
                    if (cid < 0) continue;
                    if (!byComp.TryGetValue(cid, out var list)) byComp[cid] = list = new List<int>();
                    list.Add(t);
                }
                foreach (var kv in byComp)
                {
                    List<int> ts = kv.Value;
                    int r0 = ts[0], r1 = ts[0];
                    for (int k = 1; k < ts.Count; k++)
                    {
                        if (ts[k] <= r1 + 3) r1 = ts[k];
                        else
                        {
                            runs.Add(new LakeRun { side = side, compId = kv.Key, t0 = r0, t1 = r1 });
                            r0 = r1 = ts[k];
                        }
                    }
                    runs.Add(new LakeRun { side = side, compId = kv.Key, t0 = r0, t1 = r1 });
                }
            }

            var mask = new byte[n];
            var isExt = new bool[n];
            var contDef = new TerrainDef[n];
            for (int i = 0; i < n; i++)
            {
                int x = snap.LocalX(i), z = snap.LocalZ(i);
                if (snap.InMap(x, z) || hydroRes.kind[i] != 0) continue;
                isExt[i] = true;
            }

            var cornerDefs = new (int sideZ, int sideX, int cx0, int cz0, bool zStart, bool xStart)[]
            {
                (0, 2, 0, 0, true, true),
                (0, 3, fw - 1, 0, false, true),
                (1, 2, 0, fh - 1, true, false),
                (1, 3, fw - 1, fh - 1, false, false),
            };
            int contRuns = 0;
            foreach (var cd in cornerDefs)
            {
                int targetTZ = cd.zStart ? 0 : fw - 1;
                int targetTX = cd.xStart ? 0 : fh - 1;
                foreach (LakeRun rz in runs)
                {
                    if (rz.merged || rz.side != cd.sideZ) continue;
                    if (cd.zStart ? rz.t0 != targetTZ : rz.t1 != targetTZ) continue;
                    LakeRun rx = null;
                    foreach (LakeRun cand in runs)
                    {
                        if (cand.merged || cand.side != cd.sideX || cand.compId != rz.compId) continue;
                        if (cd.xStart ? cand.t0 == targetTX : cand.t1 == targetTX) { rx = cand; break; }
                    }
                    if (rx == null) continue;
                    rz.merged = true;
                    rx.merged = true;
                    contRuns += 2;

                    float extZ = ComputeCapExtent(compId, rz, fw, fh, wz, out _, out _);
                    float extX = ComputeCapExtent(compId, rx, fw, fh, wx, out _, out _);
                    extZ = Mathf.Clamp(extZ, 2f, Mathf.Max(2f, Mathf.Min(1.15f * rz.W, wz - 6f)));
                    extX = Mathf.Clamp(extX, 2f, Mathf.Max(2f, Mathf.Min(1.15f * rx.W, wx - 6f)));

                    int nxDir = LakeNX[cd.sideX], nzDir = LakeNZ[cd.sideZ];
                    int wxRun = rz.W, wzRun = rx.W;
                    float nAmpMax = Mathf.Clamp(Mathf.Max(extX, extZ) * 0.22f, 2f, 7f) + 3f;
                    int reachX = Mathf.CeilToInt(extX + nAmpMax + 4);
                    int reachZ = Mathf.CeilToInt(extZ + nAmpMax + 4);
                    int xMin = Mathf.Max(-wx, Mathf.Min(cd.cx0 - wxRun - 2, cd.cx0 + nxDir * reachX) - 2);
                    int xMax = Mathf.Min(fw + wx - 1, Mathf.Max(cd.cx0 + wxRun + 2, cd.cx0 + nxDir * reachX) + 2);
                    int zMin = Mathf.Max(-wz, Mathf.Min(cd.cz0 - wzRun - 2, cd.cz0 + nzDir * reachZ) - 2);
                    int zMax = Mathf.Min(fh + wz - 1, Mathf.Max(cd.cz0 + wzRun + 2, cd.cz0 + nzDir * reachZ) + 2);
                    TerrainDef cDef = comps[rz.compId].shallowDef;
                    int cSeed = cx.seed + 517 + rz.compId * 31;

                    for (int z = zMin; z <= zMax; z++)
                        for (int x = xMin; x <= xMax; x++)
                        {
                            if (snap.InMap(x, z)) continue;
                            int di = snap.Index(x, z);
                            if (!isExt[di]) continue;
                            float ox = (x - cd.cx0) * nxDir;
                            float oz = (z - cd.cz0) * nzDir;
                            if (ox <= 0f && oz <= 0f) continue;
                            float radX = ox > 0f ? extX : wxRun;
                            float radZ = oz > 0f ? extZ : wzRun;
                            float px = ox / radX, pz = oz / radZ;
                            float rho = Mathf.Sqrt(px * px + pz * pz);
                            float g = Mathf.Sqrt((px / radX) * (px / radX) + (pz / radZ) * (pz / radZ));
                            float phi = (1f - rho) * rho / Mathf.Max(g, 1e-6f);
                            float dOut = Mathf.Max(Mathf.Max(0f, ox), Mathf.Max(0f, oz));
                            float fade = Mathf.Clamp01((dOut - 1f) / 5f);
                            float nAmp = Mathf.Clamp(Mathf.Max(extX, extZ) * 0.22f, 2f, 7f) * fade;
                            float noise = (Noise.Natural(x * 0.045f, z * 0.045f, cSeed) - 0.5f) * 2.2f * nAmp
                                        + (Noise.Fbm(x * 0.11f, z * 0.11f, cx.seed + 523) - 0.5f) * 2.6f * fade;
                            if (phi + noise > 0f)
                            {
                                mask[di] = 1;
                                contDef[di] = cDef;
                            }
                        }
                }
            }

            foreach (LakeRun run in runs)
            {
                if (run.merged) continue;
                contRuns++;
                int s = run.side, maxOut = s < 2 ? wz : wx;
                float ext = ComputeCapExtent(compId, run, fw, fh, maxOut, out int rRun, out float drift);
                float h = 0.5f * run.W;
                float tc = 0.5f * (run.t0 + run.t1);
                float rEll = Mathf.Max(rRun, 0.35f * ext);
                float a = 0.5f * (rEll + ext);
                float xc = 0.5f * (rEll - ext);
                float b = h * a / Mathf.Sqrt(rEll * ext);

                float nAmpMax = Mathf.Clamp(ext * 0.22f, 2f, 7f);
                int maxD = Mathf.Min(maxOut, Mathf.CeilToInt(ext + nAmpMax + 4f));
                int pad = Mathf.CeilToInt(Mathf.Abs(drift) * maxD + nAmpMax + 6f);
                int tMin = Mathf.Max(-(s < 2 ? wx : wz), Mathf.FloorToInt(run.t0 - pad));
                int tMax = Mathf.Min((s < 2 ? fw + wx : fh + wz) - 1, Mathf.CeilToInt(run.t1 + pad));
                TerrainDef cDef = comps[run.compId].shallowDef;
                int cSeed = cx.seed + 517 + run.compId * 31;

                for (int dOut = 1; dOut <= maxD; dOut++)
                {
                    float fade = Mathf.Clamp01((dOut - 1f) / 5f);
                    float nAmp = nAmpMax * fade;
                    float xIn = -dOut;
                    float centerT = tc + drift * dOut;
                    for (int t = tMin; t <= tMax; t++)
                    {
                        int x = s < 2 ? t : (s == 2 ? -dOut : fw - 1 + dOut);
                        int z = s >= 2 ? t : (s == 0 ? -dOut : fh - 1 + dOut);
                        if (!snap.InDomain(x, z) || snap.InMap(x, z)) continue;
                        int di = snap.Index(x, z);
                        if (!isExt[di]) continue;
                        float tRel = t - centerT;
                        float px = (xIn - xc) / a;
                        float pt = tRel / b;
                        float rho = Mathf.Sqrt(px * px + pt * pt);
                        float g = Mathf.Sqrt((px / a) * (px / a) + (pt / b) * (pt / b));
                        float phi = (1f - rho) * rho / Mathf.Max(g, 1e-6f);
                        float noise = (Noise.Natural(x * 0.045f, z * 0.045f, cSeed) - 0.5f) * 2.2f * nAmp
                                    + (Noise.Fbm(x * 0.11f, z * 0.11f, cx.seed + 523) - 0.5f) * 2.6f * fade;
                        if (phi + noise > 0f)
                        {
                            mask[di] = 1;
                            contDef[di] = cDef;
                        }
                    }
                }
            }

            for (int side = 0; side < 4; side++)
            {
                int sideLen = side < 2 ? fw : fh;
                for (int t = 0; t < sideLen; t++)
                {
                    int fx = side < 2 ? t : (side == 2 ? 0 : fw - 1);
                    int fz = side >= 2 ? t : (side == 0 ? 0 : fh - 1);
                    int ex = fx + LakeNX[side], ez = fz + LakeNZ[side];
                    int di = snap.Index(ex, ez);
                    if (!isExt[di]) continue;
                    int fi = fz * fw + fx;
                    if (freshMask[fi])
                    {
                        mask[di] = 1;
                        TerrainDef ft = cx.water.frame[fi];
                        if (ft != null && DeepWater(ft) && DepthPair(ft, out string shName, out _))
                        {
                            TerrainDef shDef = DefDatabase<TerrainDef>.GetNamedSilentFail(shName);
                            if (shDef != null && cx.water.Supported(shDef)) ft = shDef;
                        }
                        contDef[di] = ft ?? freshShallow;
                    }
                    else
                    {
                        mask[di] = 0;
                        contDef[di] = null;
                    }
                }
            }

            float[] dCont = null;
            bool anyCont = false;
            for (int i = 0; i < n; i++) if (mask[i] == 1) { anyCont = true; break; }
            if (anyCont)
            {
                var contSeed = new bool[n];
                for (int i = 0; i < n; i++) contSeed[i] = mask[i] == 1;
                dCont = FieldOps.Distance(contSeed, dw, dh);
            }

            float bgScale = areaSum > 0.0 ? Mathf.Clamp((float)(wSpanSum / areaSum) * 1.35f, 14f, 72f) : 24f;
            float bgCover = realLakes > 0 ? Mathf.Lerp(completeArea / (float)fn, freshCount / (float)fn, 0.35f) : 0f;
            if (bgCover > 0f)
            {
                Dictionary<BiomeDef, int> biomeCells = null, biomeFresh = null;
                if (cx.biomes != null)
                {
                    biomeCells = new Dictionary<BiomeDef, int>();
                    biomeFresh = new Dictionary<BiomeDef, int>();
                    for (int fi = 0; fi < fn; fi++)
                    {
                        BiomeDef b = cx.biomes.AtIndex(fi);
                        biomeCells[b] = biomeCells.TryGetValue(b) + 1;
                        if (freshMask[fi]) biomeFresh[b] = biomeFresh.TryGetValue(b) + 1;
                    }
                }
                float detailScale = bgScale > 18f ? Mathf.Clamp(bgScale * 0.30f, 10f, 22f) : 0f;
                var bgNoise = new float[n];
                var all = new List<float>(n);
                for (int i = 0; i < n; i++)
                {
                    if (!isExt[i]) continue;
                    int x = snap.LocalX(i), z = snap.LocalZ(i);
                    float v = Noise.Rounded(x / bgScale, z / bgScale, cx.seed + 541);
                    if (detailScale > 0f)
                        v += (Noise.Natural(x / detailScale, z / detailScale, cx.seed + 557) - 0.5f) * 0.09f;
                    bgNoise[i] = v;
                    all.Add(v);
                }
                if (all.Count > 0)
                {
                    all.Sort();
                    float bgCut = all[Mathf.Clamp(Mathf.RoundToInt(bgCover * (all.Count - 1)), 0, all.Count - 1)];
                    float spread = Mathf.Max(1e-4f, all[(int)(all.Count * 0.6f)] - all[(int)(all.Count * 0.4f)]);
                    for (int i = 0; i < n; i++)
                    {
                        if (!isExt[i] || mask[i] != 0) continue;
                        if (dCont != null && dCont[i] < 12f) continue;
                        int x = snap.LocalX(i), z = snap.LocalZ(i);
                        int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0;
                        int dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
                        if (Mathf.Max(dx, dz) <= 4) continue;
                        if (cx.biomes != null)
                        {
                            BiomeDef b = cx.biomes.At(x, z);
                            if (biomeCells.TryGetValue(b) >= 250 && biomeFresh.TryGetValue(b) == 0) continue;
                        }
                        float dEdge = Mathf.Sqrt(dx * dx + dz * dz);
                        float edgeWarp = (Noise.Natural(x * 0.045f, z * 0.045f, cx.seed + 547) - 0.5f) * 18f
                                       + (Noise.Fbm(x * 0.12f, z * 0.12f, cx.seed + 563) - 0.5f) * 5f;
                        float edgeFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5f, 24f, dEdge + edgeWarp));
                        float contFade = dCont == null ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 26f, dCont[i] + edgeWarp * 0.5f));
                        float fade = Mathf.Min(edgeFade, contFade);
                        if (fade <= 0f) continue;
                        if (bgNoise[i] < bgCut - (1f - fade) * spread * 1.65f) mask[i] = 2;
                    }
                }
            }

            var copy = (byte[])mask.Clone();
            for (int i = 0; i < n; i++)
            {
                if (!isExt[i]) continue;
                int x = snap.LocalX(i), z = snap.LocalZ(i);
                int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0;
                int dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
                if (Mathf.Max(dx, dz) <= 2) continue;
                int waterN = 0;
                byte bestK = 2;
                TerrainDef bestDef = null;
                for (int d = 0; d < 8; d++)
                {
                    IntVec3 o = GenAdj.AdjacentCells[d];
                    int nx = x + o.x, nz = z + o.z;
                    if (!snap.InDomain(nx, nz)) continue;
                    if (snap.InMap(nx, nz)) { if (freshMask[nz * fw + nx]) { waterN++; bestK = 1; } continue; }
                    int ni = snap.Index(nx, nz);
                    byte nk = copy[ni];
                    if (nk != 0) { waterN++; if (nk == 1) { bestK = 1; bestDef ??= contDef[ni]; } }
                }
                if (copy[i] == 0 && waterN >= 5) { mask[i] = bestK; if (bestK == 1 && contDef[i] == null) contDef[i] = bestDef; }
                else if (copy[i] != 0 && waterN <= 2) mask[i] = 0;
            }

            float weightedArea = areaSum > 0.0 ? (float)(wAreaSum / areaSum) : 0f;
            int minLake = Mathf.Clamp(Mathf.RoundToInt(weightedArea * 0.06f), 14, 50);
            var visited = new bool[n];
            var compList = new List<int>();
            var q = new Queue<int>();
            for (int start = 0; start < n; start++)
            {
                if (visited[start] || mask[start] == 0) continue;
                compList.Clear();
                bool touchesMap = false;
                visited[start] = true;
                q.Enqueue(start);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    compList.Add(cur);
                    int x = snap.LocalX(cur), z = snap.LocalZ(cur);
                    for (int d = 0; d < 4; d++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[d];
                        int nx = x + o.x, nz = z + o.z;
                        if (!snap.InDomain(nx, nz)) continue;
                        if (snap.InMap(nx, nz)) { if (freshMask[nz * fw + nx]) touchesMap = true; continue; }
                        int j = snap.Index(nx, nz);
                        if (visited[j] || mask[j] == 0) continue;
                        visited[j] = true;
                        q.Enqueue(j);
                    }
                }
                if (!touchesMap && compList.Count < minLake)
                    foreach (int c in compList) mask[c] = 0;
            }

            int placed = 0, contCells = 0, detCells = 0;
            for (int i = 0; i < n; i++)
            {
                if (mask[i] == 0) continue;
                TerrainDef t = mask[i] == 1 ? (contDef[i] ?? freshShallow) : freshShallow;
                snap.terrain[i] = snap.TerrainIndexFor(t);
                snap.rock[i] = 0; snap.feature[i] = 0; snap.flowX[i] = 0; snap.flowZ[i] = 0;
                cx.cls[i] = Water;
                placed++;
                if (mask[i] == 1) contCells++;
                else detCells++;
            }
            lastLakeInfo = $"lakes: {contRuns} runs, {contCells} continued + {detCells} detached = {placed} placed (removed {removed} legacy)";
        }

        private static void MakeLand(Ctx cx, int i)
        {
            Snapshot snap = cx.snap;
            Side sd = cx.sides[Mathf.Clamp(cx.srcSide[i], 0, 3)];
            int ti = Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, sd.len - 1);
            Surf s = sd.landBg[ti];
            byte c = Land;
            if (cx.mtn != null && cx.mtn.Rock(i) && sd.rockBg[ti].rock != null) { s = sd.rockBg[ti]; c = Rock; }
            if (s.terrain == null || s.terrain.IsWater) s = new Surf { terrain = TerrainDefOf.Soil };
            snap.terrain[i] = snap.TerrainIndexFor(s.terrain);
            snap.rock[i] = snap.RockIndexFor(c == Rock ? s.rock : null);
            snap.feature[i] = 0; snap.flowX[i] = 0; snap.flowZ[i] = 0;
            cx.cls[i] = c;
        }
    }
}
