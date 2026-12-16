using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool groundProfile = true;
        public static string lastProfileInfo = "";
        public static int lastGroundChanged;

        private static bool OrdinaryGround(TerrainDef t, HashSet<TerrainDef> rough)
        {
            if (t == null || t.IsWater || t.IsRiver || t.temporary || t.designationCategory != null || t.costList != null && t.costList.Count > 0) return false;
            if (rough.Contains(t) || WetKind(t) != WetNone || t.layerable && !(naturalTop && t.natural)) return false;
            string nm = t.defName;
            if (nm.Contains("Road") || nm.Contains("Bridge") || nm.Contains("Floor") || nm.Contains("Tile")) return false;
            return t.affordances != null && t.affordances.Contains(TerrainAffordanceDefOf.Light);
        }

        public static bool lavaGround = true;

        private static bool Ground(TerrainDef t, HashSet<TerrainDef> rough) => OrdinaryGround(t, rough) || lavaGround && IsLava(t);

        private static void GroundPatches(Ctx cx)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Map map = cx.map;
            Frame fr = cx.fr;
            Snapshot snap = cx.snap;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh, wdx = snap.widthX, wdz = snap.widthZ;
            lastGroundChanged = 0;

            var palette = new List<TerrainDef>();
            var index = new Dictionary<TerrainDef, int>();
            var mapKind = new int[fn];
            ThingDef[] rock = FrameRock(cx);
            for (int i = 0; i < fn; i++)
            {
                TerrainDef t = cx.water.frame[i];
                mapKind[i] = -1;
                if (cx.bank[snap.Index(i % fw, i / fw)]) continue;
                if (rock[i] != null) continue;
                if (!Ground(t, cx.rough)) continue;
                if (!index.TryGetValue(t, out int k)) { k = palette.Count; palette.Add(t); index[t] = k; }
                mapKind[i] = k;
            }
            if (cx.archean != null)
            {
                float r = cx.archeanRadius + ArcheanExtra;
                int rr = (int)System.Math.Ceiling(r);
                foreach (UnityEngine.Vector2 c in cx.archean)
                    for (int dz = -rr; dz <= rr; dz++)
                        for (int dx = -rr; dx <= rr; dx++)
                        {
                            int x = (int)c.x + dx, z = (int)c.y + dz;
                            if (x < 0 || z < 0 || x >= fw || z >= fh || dx * dx + dz * dz > r * r) continue;
                            mapKind[z * fw + x] = -1;
                        }
            }
            if (palette.Count == 0) return;

            var roadTerrain = new HashSet<TerrainDef>();
            if (map.TileInfo is SurfaceTile st && st.Roads != null)
                foreach (SurfaceTile.RoadLink rl in st.Roads)
                    if (rl.road?.roadGenSteps != null)
                        foreach (RoadDefGenStep step in rl.road.roadGenSteps)
                            if (step is RoadDefGenStep_Place pl && pl.place is TerrainDef td) roadTerrain.Add(td);
            var seen = new bool[fn];
            var cells = new List<int>();
            var stack = new Stack<int>();
            for (int s = 0; s < fn; s++)
            {
                int kind = mapKind[s];
                if (kind < 0 || seen[s]) continue;
                TerrainDef t = palette[kind];
                if (!roadTerrain.Contains(t)) continue;
                cells.Clear();
                int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
                seen[s] = true; stack.Push(s);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), x = i % fw, z = i / fw;
                    cells.Add(i);
                    if (x < minX) minX = x; if (x > maxX) maxX = x; if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                    for (int o = 0; o < 4; o++)
                    {
                        int nx = x + (o == 0 ? 1 : o == 1 ? -1 : 0), nz = z + (o == 2 ? 1 : o == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (mapKind[j] == kind && !seen[j]) { seen[j] = true; stack.Push(j); }
                    }
                }
                float thickness = cells.Count / (float)System.Math.Max(maxX - minX + 1, maxZ - minZ + 1);
                if (thickness < 3.5f)
                    foreach (int i in cells) mapKind[i] = -1;
            }

            int dw = snap.DomainW, n = dw * snap.DomainH;
            var extKind = new int[n];
            var cand = new bool[n];
            for (int i = 0; i < n; i++)
            {
                extKind[i] = -1;
                int x = i % dw - wdx, z = i / dw - wdz;
                if (snap.InMap(x, z)) continue;
                TerrainDef cur = TerrainOf(snap, i);
                if (!Ground(cur, cx.rough) || cx.bank[i]) continue;
                if (cx.cls[i] != Land || snap.feature[i] != 0 || snap.rock[i] != 0) continue;
                if (index.TryGetValue(cur, out int k)) extKind[i] = k;
                int dx = x < 0 ? -x : x >= fw ? x - fw + 1 : 0, dz = z < 0 ? -z : z >= fh ? z - fh + 1 : 0;
                if (System.Math.Max(dx, dz) > 2) cand[i] = true;
            }

            var g = new GroundInput
            {
                K = palette.Count, names = palette.ConvertAll(t => t.defName).ToArray(), patchOnly = palette.ConvertAll(t => IsLava(t)).ToArray(),
                fw = fw, fh = fh, mapKind = mapKind, wdx = wdx, wdz = wdz, extKind = extKind, cand = cand, seed = cx.seed,
            };
            double readMs = sw.Elapsed.TotalMilliseconds;
            GroundProfileStats stats;
            int[] res;
            if (cx.biomes == null) res = GroundSelector.Select(g, out stats);
            else
            {
                res = (int[])extKind.Clone();
                stats = null;
                foreach (BiomeDef biome in cx.biomes.biomes)
                {
                    var localMap = new int[fn];
                    var localKinds = new bool[palette.Count];
                    for (int i = 0; i < fn; i++)
                    {
                        int kind = cx.biomes.AtIndex(i) == biome ? mapKind[i] : -1;
                        localMap[i] = kind;
                        if (kind >= 0) localKinds[kind] = true;
                    }
                    var localCand = new bool[n];
                    var localExt = new int[n];
                    for (int i = 0; i < n; i++)
                    {
                        bool same = cx.biomes.At(i % dw - wdx, i / dw - wdz) == biome;
                        localCand[i] = cand[i] && same;
                        localExt[i] = same && extKind[i] >= 0 && localKinds[extKind[i]] ? extKind[i] : -1;
                    }
                    var local = new GroundInput { K = g.K, names = g.names, patchOnly = g.patchOnly, fw = fw, fh = fh, mapKind = localMap,
                        wdx = wdx, wdz = wdz, extKind = localExt, cand = localCand, seed = g.seed };
                    int[] selected = GroundSelector.Select(local, out GroundProfileStats localStats);
                    if (stats == null || localStats.eligible > stats.eligible) stats = localStats;
                    for (int i = 0; i < n; i++) if (localCand[i]) res[i] = selected[i];
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (!cand[i] || res[i] < 0 || res[i] == extKind[i]) continue;
                snap.terrain[i] = snap.TerrainIndexFor(palette[res[i]]);
                lastGroundChanged++;
            }
            var sb = new System.Text.StringBuilder();
            sb.Append($"ground profile{(cx.biomes == null ? "" : " (largest biome)")}: {stats.eligible} eligible cells, {stats.crossings} edge crossings, {lastGroundChanged} exterior cells changed; read {readMs:F1} ms, profile {stats.profileMs:F1} ms, select {stats.selectMs:F1} ms, total {sw.Elapsed.TotalMilliseconds:F1} ms;");
            for (int k = 0; k < palette.Count; k++)
                sb.Append($" {palette[k].defName} {stats.count[k]} ({stats.frameFrac[k] * 100f:F2}%, patch {stats.patchScale[k]:F1}, largest {stats.largestPatch[k]})");
            for (int b = 0; b < (stats.candidates?.Length ?? 0); b++)
            {
                sb.Append($" | band {b}: {stats.candidates[b]} candidates, old boost +{stats.oldExtra[b]:F1};");
                for (int k = 0; k < palette.Count; k++)
                {
                    int j = b * palette.Count + k;
                    sb.Append($" {palette[k].defName} kept {stats.retained[j]}, locked {stats.locked[j]}, target {stats.targets[j]:F1}, selected {stats.selected[j]};");
                }
            }
            lastProfileInfo = sb.ToString();
        }
    }
}
