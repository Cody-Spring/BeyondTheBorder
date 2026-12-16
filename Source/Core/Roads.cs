using System.Collections.Generic;
using System.Text;
using RimWorld;
using RimWorld.BaseGen;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool roadModel = true;
        public static string lastRoadInfo = "";
        private const int RoadFitRows = 16;

        private sealed class RoadStep
        {
            public TerrainDef terrain;
            public List<TerrainDef> flagstones;
            public ThingDef thing;
            public SimpleCurve curve;
            public float aa;
            public bool suppressWater;
        }

        private sealed class RoadKind
        {
            public RoadDef def;
            public float bridgeRadius;
            public readonly List<RoadStep> steps = new List<RoadStep>();
            public readonly HashSet<TerrainDef> surface = new HashSet<TerrainDef>();
            public readonly HashSet<TerrainDef> placed = new HashSet<TerrainDef>();
            public float reach;
        }

        private sealed class RoadExit
        {
            public int side;
            public float a, b;
            public RoadKind kind;
            public TerrainDef flagstone;
            public int seed, rows, t0, t1;
            public string source;
            public float coreWidth, roadWidth;
            public int cells;
            public float length;
            public readonly Dictionary<TerrainDef, int> laid = new Dictionary<TerrainDef, int>();
        }

        private struct RoadThing { public int x, z; public ThingDef def; }

        private static List<RoadKind> RoadKinds(Map map)
        {
            var kinds = new List<RoadKind>();
            if (!(map.TileInfo is SurfaceTile st) || st.Roads == null) return kinds;
            List<TerrainDef> flag = null;
            foreach (SurfaceTile.RoadLink rl in st.Roads)
            {
                RoadDef def = rl.road;
                if (def?.roadGenSteps == null || kinds.Exists(k => k.def == def)) continue;
                var kind = new RoadKind { def = def };
                TerrainDef top = null;
                foreach (RoadDefGenStep g in def.roadGenSteps)
                {
                    if (!(g is RoadDefGenStep_Place pl) || pl.chancePerPositionCurve == null) continue;
                    // Keep foundation steps outside the dry-road sequence so its noise seeds stay stable.
                    if (pl.place == TerrainDefOf.Bridge)
                    {
                        kind.bridgeRadius = CurveReach(pl.chancePerPositionCurve);
                        continue;
                    }
                    if (pl.onlyIfOriginAllows) continue;
                    var step = new RoadStep { curve = pl.chancePerPositionCurve, aa = pl.antialiasingMultiplier, suppressWater = pl.suppressOnTerrainTag == "Water" };
                    if (pl.place is TerrainDef t)
                    {
                        if (t.bridge) continue;
                        step.terrain = t;
                        if (t == TerrainDefOf.FlagstoneSandstone) step.flagstones = flag ??= RegionalFlagstones(map);
                        float r = CurveReach(pl.chancePerPositionCurve);
                        if (r > kind.reach) kind.reach = r;
                        if (step.flagstones != null) foreach (TerrainDef f in step.flagstones) kind.placed.Add(f);
                        else kind.placed.Add(t);
                        if (pl.chancePerPositionCurve.Evaluate(0f) > 0.5f) top = t;
                    }
                    else if (pl.place is ThingDef th)
                    {
                        if (pl.periodicSpacing > 0 || pl.proximitySpacing > 0 || th.category != ThingCategory.Building) continue;
                        if (th.size.x != 1 || th.size.z != 1 || th.graphicData == null) continue;
                        step.thing = th;
                    }
                    else continue;
                    kind.steps.Add(step);
                }
                if (top == null) continue;
                if (top == TerrainDefOf.FlagstoneSandstone) foreach (TerrainDef f in flag) kind.surface.Add(f);
                else kind.surface.Add(top);
                kinds.Add(kind);
            }
            return kinds;
        }

        private static List<TerrainDef> RegionalFlagstones(Map map)
        {
            var res = new List<TerrainDef>();
            foreach (ThingDef rock in Find.World.NaturalRockTypesIn(map.Tile))
            {
                ThingDef chunk = rock?.building?.mineableThing;
                ThingDef block = chunk?.butcherProducts != null && chunk.butcherProducts.Count > 0 ? chunk.butcherProducts[0].thingDef : null;
                TerrainDef t = BaseGenUtility.CorrespondingTerrainDef(block, false);
                if (t != null && !res.Contains(t)) res.Add(t);
            }
            if (res.Count == 0) res.Add(TerrainDefOf.FlagstoneSandstone);
            return res;
        }

        private static float CurveReach(SimpleCurve c)
        {
            float r = 0f;
            for (int i = 0; i < c.PointsCount; i++) if (c[i].y > 0f) r = Mathf.Max(r, c[i].x);
            for (int i = 0; i < c.PointsCount - 1; i++) if (c[i].y > 0f && c[i + 1].x > r) r = c[i + 1].x;
            return r;
        }

        private static TerrainDef TopAt(Ctx cx, int side, int t, int k)
        {
            int len = side < 2 ? cx.fr.sizeX : cx.fr.sizeZ;
            int depth = side < 2 ? cx.fr.sizeZ : cx.fr.sizeX;
            if (t < 0 || t >= len || k < 0 || k >= depth) return null;
            return cx.map.terrainGrid.TopTerrainAt(BandCell(cx.fr, side, t, k));
        }

        private static bool PavedOverRoadExit(Ctx cx, int side, int t0, int t1)
        {
            int len = side < 2 ? cx.fr.sizeX : cx.fr.sizeZ;
            int depth = side < 2 ? cx.fr.sizeZ : cx.fr.sizeX;
            for (int kk = 0; kk < 4 && kk < depth; kk++)
                for (int t = Mathf.Max(0, t0 - 1); t <= Mathf.Min(len - 1, t1 + 1); t++)
                {
                    IntVec3 c = BandCell(cx.fr, side, t, kk);
                    if (IsPlayerBuiltTerrain(cx.map.terrainGrid.TopTerrainAt(c))) return true;
                    Building ed = c.GetEdifice(cx.map);
                    if (ed != null && ed.Faction == Faction.OfPlayer) return true;
                }
            return false;
        }

        private static void FindRoads(Ctx cx, List<RoadExit> exits)
        {
            var sb = new StringBuilder();
            List<RoadKind> kinds = RoadKinds(cx.map);
            if (kinds.Count == 0) { lastRoadInfo = "no road"; return; }
            var anySurface = new HashSet<TerrainDef>();
            foreach (RoadKind k in kinds) anySurface.UnionWith(k.surface);
            Frame fr = cx.fr;

            var tiles = new List<int>[4];
            for (int s = 0; s < 4; s++) tiles[s] = new List<int>();
            int foreign = 0;
            List<IntVec3> edge = cx.map.roadInfo?.roadEdgeTiles;
            if (edge != null)
                foreach (IntVec3 c in edge)
                {
                    int x = c.x, z = c.z - fr.originZ;
                    if (!fr.Contains(x, z)) { foreign++; continue; }
                    if (z == 0) tiles[0].Add(x);
                    if (z == fr.sizeZ - 1) tiles[1].Add(x);
                    if (x == 0) tiles[2].Add(z);
                    if (x == fr.sizeX - 1) tiles[3].Add(z);
                }
            sb.Append($"roads [{string.Join(", ", kinds.ConvertAll(k => k.def.defName))}], edge tiles {edge?.Count ?? 0} ({foreign} off this frame)");

            for (int side = 0; side < 4; side++)
            {
                Side sd = cx.sides[side];
                var clusters = new List<(int t0, int t1, string src)>();
                if (tiles[side].Count > 0)
                {
                    tiles[side].Sort();
                    int s0 = tiles[side][0], prev = s0;
                    for (int i = 1; i <= tiles[side].Count; i++)
                    {
                        if (i < tiles[side].Count && tiles[side][i] - prev <= 2) { prev = tiles[side][i]; continue; }
                        clusters.Add((s0, prev, "edge tiles"));
                        if (i < tiles[side].Count) s0 = prev = tiles[side][i];
                    }
                }
                else
                {
                    int start = -1, last = -2;
                    for (int t = 0; t <= sd.len; t++)
                    {
                        bool on = t < sd.len && (anySurface.Contains(TopAt(cx, side, t, 0)) || anySurface.Contains(TopAt(cx, side, t, 1)));
                        if (on) { if (start < 0 || t - last > 2) { if (start >= 0) clusters.Add((start, last, "surface band")); start = t; } last = t; }
                    }
                    if (start >= 0) clusters.Add((start, last, "surface band"));
                }

                foreach (var (t0, t1, src) in clusters)
                {
                    bool meta = src == "edge tiles";
                    RoadKind kind = null;
                    int bestN = 0;
                    foreach (RoadKind k in kinds)
                    {
                        int n = 0;
                        for (int kk = 0; kk < 4; kk++)
                            for (int t = t0 - 2; t <= t1 + 2; t++)
                                if (k.surface.Contains(TopAt(cx, side, t, kk))) n++;
                        if (n > bestN) { bestN = n; kind = k; }
                    }
                    if (kind == null)
                    {
                        if (pristinePriors && meta && PavedOverRoadExit(cx, side, t0, t1))
                        {
                            kind = kinds[0];
                        }
                        else
                        {
                            sb.Append($" | side {side} {src} {t0}-{t1}: no road surface, skipped");
                            continue;
                        }
                    }
                    float maxSpan = 2f * kind.reach + 3f;
                    if (!meta && t1 - t0 + 1 > maxSpan) { sb.Append($" | side {side} {src} {t0}-{t1}: wider than the road, skipped"); continue; }

                    RoadExit ex = FitRoad(cx, side, kind, t0, t1, meta);
                    if (ex == null)
                    {
                        if (pristinePriors && meta && PavedOverRoadExit(cx, side, t0, t1))
                        {
                            ex = new RoadExit
                            {
                                side = side,
                                a = (t0 + t1 + 1) * 0.5f,
                                b = 0f,
                                kind = kind,
                                flagstone = kind.steps.Find(st => st.flagstones != null)?.flagstones[0],
                                seed = Gen.HashCombineInt(cx.seed, side * 1009 + t0),
                                t0 = t0,
                                t1 = t1,
                                source = "edge tiles (paved over)",
                                coreWidth = t1 - t0 + 1,
                                roadWidth = t1 - t0 + 1,
                            };
                        }
                        else
                        {
                            sb.Append($" | side {side} {src} {t0}-{t1}: too few rows of road, skipped");
                            continue;
                        }
                    }
                    else ex.source = src;
                    exits.Add(ex);
                    for (int k = 0; k < Band; k++)
                    {
                        float c = ex.a + ex.b * k, cosf = 1f / Mathf.Sqrt(1f + ex.b * ex.b), r = (kind.reach + 0.5f) / cosf;
                        for (int t = Mathf.FloorToInt(c - r); t <= Mathf.CeilToInt(c + r); t++)
                        {
                            if (t < 0 || t >= sd.len) continue;
                            TerrainDef top = TopAt(cx, side, t, k);
                            if (kind.placed.Contains(top) || kind.placed.Contains(sd.band[t, k].terrain) && Mathf.Abs(t + 0.5f - c) * cosf <= kind.reach)
                                sd.featureCell[t, k] = true;
                        }
                    }
                }
            }
            lastRoadInfo = sb.ToString();
        }

        private static RoadExit FitRoad(Ctx cx, int side, RoadKind kind, int t0, int t1, bool meta)
        {
            float sum = 0f; int n0 = 0;
            for (int t = t0 - 1; t <= t1 + 1; t++) if (kind.surface.Contains(TopAt(cx, side, t, 0))) { sum += t + 0.5f; n0++; }
            float a = n0 > 0 ? sum / n0 : (t0 + t1 + 1) * 0.5f, b = 0f;
            float W = kind.reach + 2f;
            double sw = 0, sk = 0, sc = 0, skk = 0, skc = 0;
            int rows = 0, firstRow = -1, lastRow = -1;
            var coreW = new List<float>();
            var roadW = new List<float>();
            var seen = new Dictionary<TerrainDef, int>();
            for (int k = 0; k < RoadFitRows; k++)
            {
                float pred = a + b * k, win = W * Mathf.Sqrt(1f + b * b) + 1f;
                int lo = Mathf.FloorToInt(pred - win), hi = Mathf.CeilToInt(pred + win);
                float s = 0f; int n = 0, cmin = int.MaxValue, cmax = int.MinValue;
                for (int t = lo; t <= hi; t++)
                {
                    TerrainDef top = TopAt(cx, side, t, k);
                    if (top == null || !kind.surface.Contains(top)) continue;
                    s += t + 0.5f; n++;
                    cmin = Mathf.Min(cmin, t); cmax = Mathf.Max(cmax, t);
                    seen[top] = seen.TryGetValue(top) + 1;
                }
                if (n == 0) continue;
                float c = s / n;
                rows++;
                if (firstRow < 0) firstRow = k;
                lastRow = k;
                coreW.Add(cmax - cmin + 1);
                int rmin = cmin, rmax = cmax;
                while (rmin - 1 >= lo && kind.placed.Contains(TopAt(cx, side, rmin - 1, k))) rmin--;
                while (rmax + 1 <= hi && kind.placed.Contains(TopAt(cx, side, rmax + 1, k))) rmax++;
                roadW.Add(rmax - rmin + 1);
                double w = n;
                sw += w; sk += w * k; sc += w * c; skk += w * k * k; skc += w * k * c;
                double den = sw * skk - sk * sk;
                if (rows >= 2 && den > 1e-6)
                {
                    b = (float)((sw * skc - sk * sc) / den);
                    b = Mathf.Clamp(b, -1.5f, 1.5f);
                    a = (float)((sc - b * sk) / sw);
                }
                else a = c - b * k;
            }
            int need = meta ? 3 : 4;
            if (rows < need || lastRow - firstRow < 3) return null;
            coreW.Sort(); roadW.Sort();
            var ex = new RoadExit
            {
                side = side, a = a, b = b, kind = kind, rows = rows, t0 = t0, t1 = t1,
                coreWidth = coreW[coreW.Count / 2], roadWidth = roadW[roadW.Count / 2],
                seed = Gen.HashCombineInt(cx.seed, 7919 * (side + 1) + t0),
            };
            if (kind.steps.Exists(st => st.flagstones != null))
            {
                int best = 0;
                foreach (var kv in seen) if (kv.Value > best && kind.placed.Contains(kv.Key)) { best = kv.Value; ex.flagstone = kv.Key; }
            }
            return ex;
        }

        private sealed class RoadField
        {
            public readonly int stride, gW, gH, wx, wz, domW, domH;
            public readonly bool[] inMap, hard, isBoundary;
            public readonly float[] rockFrac, marshFrac, riverFrac;
            public readonly int[] distHard, distRock, distMap;

            public RoadField(Ctx cx)
            {
                Snapshot snap = cx.snap;
                wx = snap.widthX; wz = snap.widthZ;
                domW = snap.DomainW; domH = snap.DomainH;
                stride = domW * domH > 1_000_000 ? 4 : 3;
                gW = (domW + stride - 1) / stride;
                gH = (domH + stride - 1) / stride;
                int gn = gW * gH;
                inMap = new bool[gn];
                hard = new bool[gn];
                isBoundary = new bool[gn];
                rockFrac = new float[gn];
                marshFrac = new float[gn];
                riverFrac = new float[gn];

                for (int gz = 0; gz < gH; gz++)
                {
                    int dz0 = gz * stride, dz1 = Mathf.Min(domH, dz0 + stride);
                    for (int gx = 0; gx < gW; gx++)
                    {
                        int dx0 = gx * stride, dx1 = Mathf.Min(domW, dx0 + stride);
                        int extN = 0, hardN = 0, rockN = 0, marshN = 0, riverN = 0;
                        for (int dz = dz0; dz < dz1; dz++)
                        {
                            int lz = dz - wz;
                            for (int dx = dx0; dx < dx1; dx++)
                            {
                                int lx = dx - wx;
                                if (!snap.IsExterior(lx, lz)) continue;
                                extN++;
                                int si = snap.Index(lx, lz);
                                TerrainDef cur = TerrainOf(snap, si);
                                byte fam = WaterFamily(cur);
                                if (fam == Ocean || fam == Fresh || IsLava(cur)) hardN++;
                                else if (fam == Marsh) marshN++;
                                else if (fam == Moving) riverN++;
                                if (cx.cls[si] == Rock || snap.rock[si] != 0) rockN++;
                            }
                        }
                        int ci = gz * gW + gx;
                        inMap[ci] = extN == 0;
                        hard[ci] = hardN > 0;
                        if (extN > 0)
                        {
                            float inv = 1f / extN;
                            rockFrac[ci] = rockN * inv;
                            marshFrac[ci] = marshN * inv;
                            riverFrac[ci] = riverN * inv;
                        }
                        isBoundary[ci] = !inMap[ci] && !hard[ci] && (gx == 0 || gx == gW - 1 || gz == 0 || gz == gH - 1);
                    }
                }

                const int Big = GridDistance.Unreached;
                distHard = new int[gn];
                distRock = new int[gn];
                distMap = new int[gn];
                for (int i = 0; i < gn; i++)
                {
                    distHard[i] = hard[i] ? 0 : Big;
                    distRock[i] = rockFrac[i] >= 0.5f ? 0 : Big;
                    distMap[i] = inMap[i] ? 0 : Big;
                }
                GridDistance.Fill(distHard, gW, gH);
                GridDistance.Fill(distRock, gW, gH);
                GridDistance.Fill(distMap, gW, gH);
            }

            public int CoarseIndex(float lx, float lz)
            {
                int gx = Mathf.Clamp(Mathf.FloorToInt((lx + wx) / stride), 0, gW - 1);
                int gz = Mathf.Clamp(Mathf.FloorToInt((lz + wz) / stride), 0, gH - 1);
                return gz * gW + gx;
            }

            public float HardClearanceCells(float lx, float lz) => distHard[CoarseIndex(lx, lz)] * stride / 3f;
            public float RockClearanceCells(float lx, float lz) => distRock[CoarseIndex(lx, lz)] * stride / 3f;

            public Vector2 CellCenter(int ci)
            {
                int gx = ci % gW, gz = ci / gW;
                float lx = Mathf.Clamp((gx + 0.5f) * stride - wx, -wx + 0.5f, domW - wx - 0.5f);
                float lz = Mathf.Clamp((gz + 0.5f) * stride - wz, -wz + 0.5f, domH - wz - 0.5f);
                return new Vector2(lx, lz);
            }
        }

        private static bool IsRoadHard(Ctx cx, int lx, int lz)
        {
            Snapshot snap = cx.snap;
            if (!snap.IsExterior(lx, lz)) return false;
            TerrainDef cur = TerrainOf(snap, snap.Index(lx, lz));
            byte fam = WaterFamily(cur);
            return fam == Ocean || fam == Fresh || IsLava(cur);
        }

        private static bool IsRoadRock(Ctx cx, int lx, int lz)
        {
            Snapshot snap = cx.snap;
            if (!snap.IsExterior(lx, lz)) return false;
            int i = snap.Index(lx, lz);
            return cx.cls[i] == Rock || snap.rock[i] != 0;
        }

        private static void ExitStart(Snapshot snap, RoadExit ex, out Vector2 p0, out Vector2 dir0)
        {
            float cBorder = ex.a - 0.5f * ex.b;
            switch (ex.side)
            {
                case 0:
                    p0 = new Vector2(cBorder, 0f);
                    dir0 = new Vector2(-ex.b, -1f).normalized;
                    break;
                case 1:
                    p0 = new Vector2(cBorder, snap.sizeZ);
                    dir0 = new Vector2(-ex.b, 1f).normalized;
                    break;
                case 2:
                    p0 = new Vector2(0f, cBorder);
                    dir0 = new Vector2(-1f, -ex.b).normalized;
                    break;
                default:
                    p0 = new Vector2(snap.sizeX, cBorder);
                    dir0 = new Vector2(1f, -ex.b).normalized;
                    break;
            }
        }

        private static float DeltaAngleRad(float from, float to)
        {
            float d = (to - from + Mathf.PI) % (Mathf.PI * 2f);
            if (d < 0f) d += Mathf.PI * 2f;
            return d - Mathf.PI;
        }

        private static Vector2 HardClearanceGrad(RoadField f, float lx, float lz)
        {
            float h = f.stride;
            float gx = f.HardClearanceCells(lx + h, lz) - f.HardClearanceCells(lx - h, lz);
            float gz = f.HardClearanceCells(lx, lz + h) - f.HardClearanceCells(lx, lz - h);
            var g = new Vector2(gx, gz);
            return g.sqrMagnitude > 1e-4f ? g.normalized : Vector2.zero;
        }

        private static List<Vector2> PolishPath(Ctx cx, RoadField f, RoadExit ex, Vector2 p0, Vector2 dir0, List<Vector2> pts, int passes)
        {
            Snapshot snap = cx.snap;
            float safeClear = ex.kind.reach + 2f;
            for (int iter = 0; iter < passes; iter++)
            {
                for (int j = 1; j < pts.Count - 1; j++)
                {
                    Vector2 cand = 0.25f * pts[j - 1] + 0.5f * pts[j] + 0.25f * pts[j + 1];
                    int cx0 = Mathf.FloorToInt(cand.x), cz0 = Mathf.FloorToInt(cand.y);
                    if (snap.InMap(cx0, cz0) || IsRoadHard(cx, cx0, cz0)) continue;
                    if (j == 1)
                    {
                        Vector2 d1 = cand - p0;
                        if (d1.sqrMagnitude < 1e-4f || Vector2.Dot(d1.normalized, dir0) < 0.7f) continue;
                    }
                    if (snap.InDomain(cx0, cz0))
                    {
                        float cClear = f.HardClearanceCells(cand.x, cand.y);
                        if (cClear < safeClear && cClear < f.HardClearanceCells(pts[j].x, pts[j].y)) continue;
                        if (snap.IsExterior(cx0, cz0) && IsRoadRock(cx, cx0, cz0) && !IsRoadRock(cx, Mathf.FloorToInt(pts[j].x), Mathf.FloorToInt(pts[j].y))) continue;
                    }
                    pts[j] = cand;
                }
            }
            return pts;
        }

        private static readonly float[] AvoidAngles = { 0.18f, -0.18f, 0.36f, -0.36f, 0.60f, -0.60f, 0.90f, -0.90f, 1.25f, -1.25f };

        private static List<Vector2> WalkOrganicRoad(Ctx cx, RoadField f, RoadExit ex, Vector2 p0, Vector2 dir0, List<Vector2> guide)
        {
            Snapshot snap = cx.snap;
            var pts = new List<Vector2>(256) { p0 };
            Vector2 pos = p0;
            float theta = Mathf.Atan2(dir0.y, dir0.x);
            float f0 = Noise.Fbm(0f, 0.5f, ex.seed);
            int gCursor = 0;
            float s = 0f;
            float maxLen = (snap.DomainW + snap.DomainH) * 1.4f;
            const float Step = 1.0f;

            while (s < maxLen)
            {
                int scanEnd = Mathf.Min(guide.Count - 1, gCursor + 16);
                float bestD2 = (guide[gCursor] - pos).sqrMagnitude;
                for (int k = gCursor + 1; k <= scanEnd; k++)
                {
                    float d2 = (guide[k] - pos).sqrMagnitude;
                    if (d2 <= bestD2) { bestD2 = d2; gCursor = k; }
                }

                float dH = f.HardClearanceCells(pos.x, pos.y);
                float dR = f.RockClearanceCells(pos.x, pos.y);
                float look = dH < 10f ? 12f : 26f;
                int ti = gCursor;
                while (ti < guide.Count - 1 && Vector2.Distance(guide[ti], pos) < look) ti++;
                Vector2 target = guide[ti];
                float thetaGuide = Mathf.Atan2(target.y - pos.y, target.x - pos.x);

                float nLo = Noise.Fbm(s * 0.014f, 0.5f, ex.seed) - f0;
                float nHi = Noise.Fbm(s * 0.034f, 3.7f, ex.seed + 17) - 0.5f;
                float ramp = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 16f, s));
                float clearW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 14f, dH)) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 8f, dR));
                float wander = (nLo * 1.25f + nHi * 0.40f) * ramp * clearW;
                float thetaDesired = thetaGuide + wander;

                if (dH < 10f)
                {
                    Vector2 away = HardClearanceGrad(f, pos.x, pos.y);
                    if (away.sqrMagnitude > 1e-4f)
                    {
                        var desVec = new Vector2(Mathf.Cos(thetaDesired), Mathf.Sin(thetaDesired));
                        if (Vector2.Dot(desVec, away) < 0.35f)
                        {
                            float repW = 1f - Mathf.InverseLerp(3.5f, 10f, dH);
                            float thetaAway = Mathf.Atan2(away.y, away.x);
                            thetaDesired += DeltaAngleRad(thetaDesired, thetaAway) * repW;
                        }
                    }
                }

                float maxTurn = dH < 5f ? 0.14f : 0.055f;
                float candTheta = theta + Mathf.Clamp(DeltaAngleRad(theta, thetaDesired), -maxTurn, maxTurn);
                Vector2 nextPos = pos + new Vector2(Mathf.Cos(candTheta), Mathf.Sin(candTheta)) * Step;
                int nx = Mathf.FloorToInt(nextPos.x), nz = Mathf.FloorToInt(nextPos.y);

                if (snap.InMap(nx, nz) || IsRoadHard(cx, nx, nz))
                {
                    float bestClear = -1f;
                    float safeTheta = candTheta;
                    Vector2 safePos = nextPos;
                    for (int ai = 0; ai < AvoidAngles.Length; ai++)
                    {
                        float altTheta = thetaGuide + AvoidAngles[ai];
                        Vector2 altPos = pos + new Vector2(Mathf.Cos(altTheta), Mathf.Sin(altTheta)) * Step;
                        int ax = Mathf.FloorToInt(altPos.x), az = Mathf.FloorToInt(altPos.y);
                        if (snap.InMap(ax, az) || IsRoadHard(cx, ax, az)) continue;
                        float c = snap.InDomain(ax, az) ? f.HardClearanceCells(altPos.x, altPos.y) : 100f;
                        if (c > bestClear) { bestClear = c; safeTheta = altTheta; safePos = altPos; }
                    }
                    if (bestClear < 0f) return null;
                    candTheta = safeTheta;
                    nextPos = safePos;
                    nx = Mathf.FloorToInt(nextPos.x);
                    nz = Mathf.FloorToInt(nextPos.y);
                }

                theta = candTheta;
                pos = nextPos;
                s += Step;
                pts.Add(pos);

                if (!snap.InDomain(nx, nz) && s > 8f)
                {
                    for (int extra = 0; extra < 6; extra++)
                    {
                        pos += new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)) * Step;
                        pts.Add(pos);
                    }
                    return PolishPath(cx, f, ex, p0, dir0, pts, 6);
                }
            }
            return null;
        }

        private static List<Vector2> PlanRoadPath(Ctx cx, RoadField f, RoadExit ex, Vector2 p0, Vector2 dir0)
        {
            Snapshot snap = cx.snap;
            int gn = f.gW * f.gH;
            Vector2 pStart = p0 + dir0 * 1.5f;
            int startIdx = f.CoarseIndex(pStart.x, pStart.y);
            for (int step = 0; step < f.stride * 3 && f.inMap[startIdx]; step++)
            {
                pStart += dir0;
                startIdx = f.CoarseIndex(pStart.x, pStart.y);
            }

            var best = new float[gn];
            var prev = new int[gn];
            var visited = new bool[gn];
            for (int i = 0; i < gn; i++) { best[i] = float.PositiveInfinity; prev[i] = -1; }

            var frontier = new PriorityQueue<int, float>(Mathf.Max(256, gn / 4));
            if (!f.inMap[startIdx])
            {
                best[startIdx] = 0f;
                frontier.Enqueue(startIdx, 0f);
            }

            while (frontier.TryDequeue(out int u, out _))
            {
                if (visited[u]) continue;
                visited[u] = true;
                float dU = best[u];
                int ux = u % f.gW, uz = u / f.gW;
                for (int dz = -1; dz <= 1; dz++)
                {
                    int vz = uz + dz;
                    if (vz < 0 || vz >= f.gH) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int vx = ux + dx;
                        if (vx < 0 || vx >= f.gW) continue;
                        int v = vz * f.gW + vx;
                        if (visited[v] || f.inMap[v] || f.hard[v]) continue;

                        float stepLen = (dx != 0 && dz != 0) ? 1.4142135f : 1f;
                        Vector2 vPos = f.CellCenter(v);
                        Vector2 stepDir = new Vector2(dx, dz) / stepLen;
                        float align = Vector2.Dot(stepDir, dir0);
                        float distFromExit = (vPos - p0).magnitude;

                        float c = 1f;
                        float dH = f.distHard[v] * f.stride / 3f;
                        if (dH < 14f) { float t = 1f - dH / 14f; c += 16f * t * t; }
                        c += f.rockFrac[v] * 14f;
                        float dR = f.distRock[v] * f.stride / 3f;
                        if (dR < 6f) c += 2.5f * (1f - dR / 6f);
                        c += f.marshFrac[v] * 6f;
                        c += f.riverFrac[v] * 1.8f;
                        c += 0.30f * Noise.Fbm(vPos.x * 0.025f, vPos.y * 0.025f, ex.seed);
                        c += 0.55f * (1f - align);
                        if (distFromExit < 12f && align < 0.25f) c += 8f;
                        float dM = f.distMap[v] * f.stride / 3f;
                        if (distFromExit > 14f && dM < 6f) c += 4f * (1f - dM / 6f);

                        float nd = dU + stepLen * c;
                        if (nd < best[v])
                        {
                            best[v] = nd;
                            prev[v] = u;
                            frontier.Enqueue(v, nd);
                        }
                    }
                }
            }

            int bestGoal = -1;
            float bestScore = float.PositiveInfinity;
            float maxW = Mathf.Max(snap.widthX, snap.widthZ);
            for (int c = 0; c < gn; c++)
            {
                if (!f.isBoundary[c] || float.IsPositiveInfinity(best[c])) continue;
                Vector2 bPos = f.CellCenter(c);
                Vector2 toB = bPos - p0;
                float lenB = toB.magnitude;
                float dot = lenB > 1e-3f ? Vector2.Dot(toB / lenB, dir0) : 1f;
                float directSteps = lenB / f.stride;
                float detour = Mathf.Max(0f, best[c] - directSteps);
                float score = detour + (1f - dot) * (maxW * 1.25f / f.stride) + best[c] * 0.12f;
                if (score < bestScore) { bestScore = score; bestGoal = c; }
            }

            if (bestGoal >= 0)
            {
                var chain = new List<int>();
                for (int cur = bestGoal; cur >= 0; cur = prev[cur]) chain.Add(cur);
                chain.Reverse();

                var raw = new List<Vector2>(chain.Count + 3) { p0 };
                Vector2 pAnchor = p0 + dir0 * 2f;
                int ax = Mathf.FloorToInt(pAnchor.x), az = Mathf.FloorToInt(pAnchor.y);
                if (snap.IsExterior(ax, az) && !IsRoadHard(cx, ax, az)) raw.Add(pAnchor);
                foreach (int ci in chain)
                {
                    Vector2 cc = f.CellCenter(ci);
                    if ((cc - raw[raw.Count - 1]).sqrMagnitude > 0.25f) raw.Add(cc);
                }

                int gxEnd = bestGoal % f.gW, gzEnd = bestGoal / f.gW;
                Vector2 outDir = Vector2.zero;
                if (gxEnd == 0) outDir.x -= 1f;
                if (gxEnd == f.gW - 1) outDir.x += 1f;
                if (gzEnd == 0) outDir.y -= 1f;
                if (gzEnd == f.gH - 1) outDir.y += 1f;
                if (outDir.sqrMagnitude < 1e-4f) outDir = dir0;
                else outDir.Normalize();
                raw.Add(raw[raw.Count - 1] + outDir * 10f);

                var guide = new List<Vector2> { raw[0] };
                const float GuideStep = 2.0f;
                for (int i = 0; i < raw.Count - 1; i++)
                {
                    Vector2 a = raw[i], b = raw[i + 1];
                    float seg = Vector2.Distance(a, b);
                    int sub = Mathf.Max(1, Mathf.RoundToInt(seg / GuideStep));
                    for (int s = 1; s <= sub; s++) guide.Add(Vector2.Lerp(a, b, s / (float)sub));
                }

                List<Vector2> organic = WalkOrganicRoad(cx, f, ex, p0, dir0, guide);
                if (organic != null) return organic;
                return PolishPath(cx, f, ex, p0, dir0, guide, 28);
            }

            var fallback = new List<Vector2> { p0 };
            float maxD = Mathf.Max(snap.widthX, snap.widthZ) * 1.5f;
            float theta0 = Mathf.Atan2(dir0.y, dir0.x), f0 = Noise.Fbm(0f, 0.5f, ex.seed);
            Vector2 curP = p0;
            for (float d = 1.5f; d <= maxD; d += 1.5f)
            {
                float bend = (Noise.Fbm(d * 0.02f, 0.5f, ex.seed) - f0) * 1.6f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 30f, d));
                Vector2 dir = new Vector2(Mathf.Cos(theta0 + bend), Mathf.Sin(theta0 + bend));
                curP += dir * 1.5f;
                int lx = Mathf.FloorToInt(curP.x), lz = Mathf.FloorToInt(curP.y);
                if (!snap.IsExterior(lx, lz) || IsRoadHard(cx, lx, lz)) break;
                fallback.Add(curP);
            }
            return fallback;
        }

        private static float DistPointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + ab * t);
        }

        private static void RasterizeRoads(Ctx cx, List<RoadExit> exits, List<RoadThing> things)
        {
            var field = new RoadField(cx);
            foreach (RoadExit ex in exits) RasterizeRoad(cx, field, ex, things);
        }

        // Require the road centre to enter the river. A shoulder grazing a bank needs no deck.
        private static bool RiverCrossing(Ctx cx, Dictionary<int, float> distances, int x, int z, float radius)
        {
            int r = Mathf.CeilToInt(radius);
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (!cx.snap.IsExterior(x + dx, z + dz)) continue;
                    int i = cx.snap.Index(x + dx, z + dz);
                    if (distances.TryGetValue(i, out float d) && d <= 0.707107f &&
                        WaterFamily(TerrainOf(cx.snap, i)) == Moving) return true;
                }
            return false;
        }

        private static void RasterizeRoad(Ctx cx, RoadField field, RoadExit ex, List<RoadThing> things)
        {
            Snapshot snap = cx.snap;
            RoadKind kind = ex.kind;
            float span = kind.reach + 1.5f;
            var placedThings = new HashSet<ThingDef>();
            foreach (RoadStep st in kind.steps) if (st.thing != null && cx.map.listerThings.ThingsOfDef(st.thing).Count > 0) placedThings.Add(st.thing);

            ExitStart(snap, ex, out Vector2 p0, out Vector2 dir0);
            List<Vector2> pts = PlanRoadPath(cx, field, ex, p0, dir0);
            var poly = new List<Vector2>(pts.Count + 1) { p0 - dir0 * 4f };
            poly.AddRange(pts);

            for (int j = 1; j < poly.Count - 1; j++)
            {
                Vector2 mid = 0.5f * (poly[j] + poly[j + 1]);
                if (snap.InDomain(Mathf.FloorToInt(mid.x), Mathf.FloorToInt(mid.y)))
                    ex.length += Vector2.Distance(poly[j], poly[j + 1]);
            }

            int xMinDom = -snap.widthX, xMaxDom = snap.sizeX + snap.widthX - 1;
            int zMinDom = -snap.widthZ, zMaxDom = snap.sizeZ + snap.widthZ - 1;
            var minDist = new Dictionary<int, float>(2048);
            for (int j = 0; j < poly.Count - 1; j++)
            {
                Vector2 a = poly[j], b = poly[j + 1];
                int loX = Mathf.Max(xMinDom, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - span));
                int hiX = Mathf.Min(xMaxDom, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + span));
                int loZ = Mathf.Max(zMinDom, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - span));
                int hiZ = Mathf.Min(zMaxDom, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + span));
                for (int lz = loZ; lz <= hiZ; lz++)
                    for (int lx = loX; lx <= hiX; lx++)
                    {
                        if (!snap.IsExterior(lx, lz)) continue;
                        float d = DistPointToSegment(new Vector2(lx + 0.5f, lz + 0.5f), a, b);
                        if (d > span) continue;
                        int idx = snap.Index(lx, lz);
                        if (!minDist.TryGetValue(idx, out float prevD) || d < prevD) minDist[idx] = d;
                    }
            }

            foreach (var kv in minDist)
            {
                int i = kv.Key;
                float dist = kv.Value;
                int lx = snap.LocalX(i), lz = snap.LocalZ(i);
                TerrainDef cur = TerrainOf(snap, i);
                bool blocked = cx.cls[i] == Water || (cur != null && (cur.IsWater || IsLava(cur)));
                if (blocked)
                {
                    if (kind.bridgeRadius > 0f && dist <= kind.bridgeRadius &&
                        WaterFamily(cur) == Moving && snap.feature[i] != Snapshot.RoadBridge &&
                        RiverCrossing(cx, minDist, lx, lz, kind.bridgeRadius))
                    {
                        snap.feature[i] = Snapshot.RoadBridge;
                        cx.occ[i] = 1;
                        ex.cells++;
                        ex.laid[TerrainDefOf.Bridge] = ex.laid.TryGetValue(TerrainDefOf.Bridge) + 1;
                    }
                    continue;
                }
                TerrainDef laid = null;
                for (int si = 0; si < kind.steps.Count; si++)
                {
                    RoadStep st = kind.steps[si];
                    float jitter = Noise.Hash(lx, lz, ex.seed + 31 * si + 1);
                    float x = Mathf.LerpUnclamped(dist, Mathf.Abs(dist + jitter - 0.5f), st.aa);
                    float chance = st.curve.Evaluate(x);
                    if (chance <= 0f || Noise.Hash(lx, lz, ex.seed + 31 * si + 2) >= chance) continue;
                    if (st.terrain != null) laid = st.flagstones != null ? ex.flagstone ?? st.flagstones[0] : st.terrain;
                    else if (placedThings.Contains(st.thing) && (laid != null || cx.cls[i] == Land && snap.rock[i] == 0))
                        things.Add(new RoadThing { x = lx, z = lz, def = st.thing });
                }
                if (laid == null) continue;
                snap.terrain[i] = snap.TerrainIndexFor(laid);
                snap.rock[i] = 0;
                snap.feature[i] = 1;
                cx.cls[i] = FeatureCls;
                ex.cells++;
                ex.laid[laid] = ex.laid.TryGetValue(laid) + 1;
            }
        }

        private static int PlaceRoadThings(Ctx cx, List<RoadThing> things)
        {
            Snapshot snap = cx.snap;
            int placed = 0;
            foreach (RoadThing rt in things)
            {
                if (!snap.IsExterior(rt.x, rt.z)) continue;
                int i = snap.Index(rt.x, rt.z);
                if (cx.occ[i] != 0 || snap.rock[i] != 0 || cx.cls[i] == Water || cx.cls[i] == Rock) continue;
                TerrainDef t = TerrainOf(snap, i);
                if (t == null || t.IsWater || t.passability == Traversability.Impassable) continue;
                if (rt.def.terrainAffordanceNeeded != null && (t.affordances == null || !t.affordances.Contains(rt.def.terrainAffordanceNeeded))) continue;
                uint h = Noise.HashU(rt.x, rt.z, cx.seed + 0x5eed);
                cx.occ[i] = 2;
                snap.decos.Add(new Deco
                {
                    def = snap.ThingIndexFor(rt.def),
                    x = rt.x + 0.5f,
                    z = rt.z + 0.5f,
                    growth = 1f,
                    variant = (byte)(h >> 8),
                    flags = 0,
                    color = rt.def.graphicData.color,
                    seed = (ushort)(h >> 16),
                });
                placed++;
            }
            return placed;
        }

        private static void RoadSummary(List<RoadExit> exits, int things, int dropped)
        {
            var sb = new StringBuilder(lastRoadInfo);
            foreach (RoadExit ex in exits)
            {
                sb.Append($" | {ex.kind.def.defName} side {ex.side} ({ex.source} {ex.t0}-{ex.t1}): centre {ex.a:F1}, slope {ex.b:F2}/row over {ex.rows} rows, ");
                sb.Append($"surface width {ex.coreWidth:F0}, road width {ex.roadWidth:F0}{(ex.flagstone != null ? ", flagstone " + ex.flagstone.defName : "")}; ");
                sb.Append($"outside {ex.length:F0} cells long, {ex.cells} cells laid (");
                foreach (var kv in ex.laid) sb.Append($"{kv.Key.defName} {kv.Value} ");
                sb.Append(")");
            }
            sb.Append($" | road things {things} placed, {dropped} dropped");
            lastRoadInfo = sb.ToString();
        }
    }
}
