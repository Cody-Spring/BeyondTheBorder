using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool ruins = true;
        public static string lastRuinsInfo = "";
        private const int MinFrameWalls = 24, RuinMargin = 2;

        private sealed class RuinModel
        {
            public readonly List<(ThingDef def, ThingDef stuff)> walls = new List<(ThingDef, ThingDef)>();
            public readonly List<float> wallW = new List<float>();
            public readonly List<TerrainDef> floors = new List<TerrainDef>();
            public readonly List<float> floorW = new List<float>();
            public readonly List<IntVec2> rooms = new List<IntVec2>();
            public readonly List<(ThingDef def, float perCell)> debris = new List<(ThingDef, float)>();
            public float share, wallsPerCell, floorMix;
            public float[][] edge;
            public int frameWalls, frameDoors, frameFloors, footprint, land;
        }

        private static bool IsRuinWall(ThingDef d) =>
            d.building != null && !d.building.isNaturalRock && d.graphicData != null && d.size.x == 1 && d.size.z == 1 &&
            (d.graphicData.linkFlags & LinkFlags.Wall) != 0 && d.graphicData.Graphic is Graphic_Linked && !d.IsDoor;

        private static bool IsRuinFloor(TerrainGrid tg, IntVec3 c, out TerrainDef top)
        {
            top = tg.TopTerrainAt(c);
            return tg.UnderTerrainAt(c) != null && top != null && !top.IsWater && top.designationCategory == null && !top.IsSubstructure;
        }

        private static bool IsNaturalRuinFilth(ThingDef d)
        {
            if (d.filth == null) return false;
            if (!pristinePriors) return true;
            if (d.filth.rainWashes || d.filth.canFilthAttach) return false;
            string nm = d.defName;
            if (nm.Contains("Blood") || nm.Contains("Vomit") || nm.Contains("Flesh") || nm.Contains("Smear") ||
                nm.Contains("Hair") || nm.Contains("Floordrawing") || nm.Contains("Slime") || nm.Contains("Bile"))
                return false;
            return true;
        }

        private static bool IsDebris(ThingDef d) =>
            d.graphicData != null && d.size.x == 1 && d.size.z == 1 && d.plant == null && !d.MadeFromStuff &&
            ((d.category == ThingCategory.Filth && IsNaturalRuinFilth(d)) ||
             d.category == ThingCategory.Building && d.passability == Traversability.Standable && d.graphicData.graphicClass == typeof(Graphic_Random));

        private static void Ruins(Ctx cx)
        {
            lastRuinsInfo = "";
            BiomeDef scar = DefDatabase<BiomeDef>.GetNamedSilentFail("Scarlands");
            if (scar == null) return;
            if (cx.biomes == null ? cx.map.Biome != scar : !cx.biomes.biomes.Contains(scar)) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            RuinModel m = MeasureRuins(cx, out byte[] frameWall, out TerrainDef[] frameFloor);
            if (m == null) { lastRuinsInfo = "no ruins on the map"; return; }

            Snapshot snap = cx.snap;
            int dw = snap.DomainW, n = dw * snap.DomainH, wx = snap.widthX, wz = snap.widthZ;
            var allowed = new bool[n];
            var paletteDefs = new TerrainDef[snap.terrainNames.Count];
            for (int k = 0; k < paletteDefs.Length; k++) paletteDefs[k] = DefDatabase<TerrainDef>.GetNamedSilentFail(snap.terrainNames[k]);
            int land = 0;
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (cx.cls[i] != Land || snap.feature[i] != 0 || snap.rock[i] != 0) continue;
                    TerrainDef t = paletteDefs[snap.terrain[i]];
                    if (t == null || t.IsWater || IsLava(t) || t.passability == Traversability.Impassable) continue;
                    if (cx.biomes != null && cx.biomes.At(x, z) != scar) continue;
                    allowed[i] = true;
                    land++;
                }
            if (land == 0) return;

            var plan = new byte[n];
            var floorOf = new TerrainDef[n];
            var wallOf = new byte[n];
            int seed = cx.seed ^ 0x2a17e5d3;
            int planned = 0, plannedWalls = 0, compounds = 0, continued = 0;

            void Mark(int x, int z, bool wall, TerrainDef floor, byte wallType)
            {
                if (!snap.IsExterior(x, z)) return;
                int i = snap.Index(x, z);
                if (!allowed[i]) return;
                if (plan[i] == 0) planned++;
                if (wall && plan[i] != 2) { plan[i] = 2; plannedWalls++; wallOf[i] = wallType; floorOf[i] ??= floor; return; }
                if (plan[i] == 0) { plan[i] = 1; floorOf[i] = floor; }
            }

            for (int s = 0; s < 4; s++)
            {
                int len = s < 2 ? cx.fr.sizeX : cx.fr.sizeZ;
                int last = -1;
                for (int t = 0; t < len; t++)
                {
                    if (!CutWall(cx, frameWall, s, t)) continue;
                    if (last >= 0 && t - last >= 3 && t - last <= 18)
                    {
                        IntVec3 mid = BandCell(cx.fr, s, (last + t) / 2, 0);
                        TerrainDef floor = frameFloor[(mid.z - cx.fr.originZ) * cx.fr.sizeX + mid.x] ?? m.floors[0];
                        var rng = new Rng(Noise.HashU(s, t, seed + 3));
                        IntVec2 room = m.rooms[rng.Range(0, m.rooms.Count)];
                        int depth = Mathf.Clamp(rng.Range(0, 2) == 0 ? room.x : room.z, 3, 14) + 1;
                        byte wallType = WallTypeOf(cx, frameWall, s, t, m);
                        for (int d = 1; d <= depth; d++)
                            for (int u = last; u <= t; u++)
                            {
                                IntVec2 c = ExteriorCell(snap, s, u, d);
                                Mark(c.x, c.z, u == last || u == t || d == depth, floor, wallType);
                            }
                        continued++;
                    }
                    last = t;
                }
            }

            int lot = Mathf.Clamp(Mathf.RoundToInt(3.6f * (Median(m.rooms, false) + 1)), 18, 44);
            int ox = (int)(Noise.HashU(1, 2, seed) % (uint)lot), oz = (int)(Noise.HashU(3, 4, seed) % (uint)lot);
            int gx0 = Mathf.FloorToInt((-wx - ox) / (float)lot), gz0 = Mathf.FloorToInt((-wz - oz) / (float)lot);
            int gx1 = Mathf.CeilToInt((snap.sizeX + wx - ox) / (float)lot), gz1 = Mathf.CeilToInt((snap.sizeZ + wz - oz) / (float)lot);
            var lots = new List<(float score, RectInt r)>();
            for (int gz = gz0; gz <= gz1; gz++)
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    var rng = new Rng(Noise.HashU(gx, gz, seed + 5));
                    int lx = ox + gx * lot, lz = oz + gz * lot;
                    int m0 = rng.Range(1, lot / 5 + 2), m1 = rng.Range(1, lot / 5 + 2), m2 = rng.Range(1, lot / 5 + 2), m3 = rng.Range(1, lot / 5 + 2);
                    var r = new RectInt(lx + m0, lz + m1, lot - m0 - m2, lot - m1 - m3);
                    if (r.width < 6 || r.height < 6) continue;
                    int inside = 0, ok = 0, blocked = 0;
                    for (int z = r.yMin; z < r.yMax; z++)
                        for (int x = r.xMin; x < r.xMax; x++)
                        {
                            if (!snap.InDomain(x, z)) continue;
                            if (snap.InMap(x, z) || snap.Depth(x, z) < RuinMargin) { blocked++; continue; }
                            inside++;
                            int i = snap.Index(x, z);
                            if (plan[i] != 0) blocked++;
                            else if (allowed[i]) ok++;
                        }
                    if (blocked > 0 || inside < r.width * r.height * 0.6f || ok < r.width * r.height * 0.7f) continue;
                    float cxl = r.center.x, czl = r.center.y;
                    float score = Noise.Natural(cxl * 0.012f, czl * 0.012f, seed + 7) * 0.75f + rng.Value * 0.25f + EdgeBoost(snap, m, cxl, czl);
                    lots.Add((score, r));
                }
            lots.Sort((a, b) => b.score.CompareTo(a.score));
            float target = m.share * land;
            foreach (var (_, r) in lots)
            {
                if (planned >= target) break;
                var rng = new Rng(Noise.HashU(r.xMin, r.yMin, seed + 11));
                byte wallType = PickWall(m, ref rng);
                Compound(snap, m, r, wallType, ref rng, Mark);
                compounds++;
            }
            if (planned == 0) { lastRuinsInfo = "no room for ruins beyond the edge"; return; }

            float keep = Mathf.Clamp(m.wallsPerCell * planned / Mathf.Max(1, plannedWalls), 0.25f, 0.88f);
            var rank = new float[n];
            var ranks = new List<float>(plannedWalls);
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (plan[i] != 2) continue;
                    bool alongX = IsPlannedWall(snap, plan, x - 1, z) || IsPlannedWall(snap, plan, x + 1, z);
                    float u = alongX ? Noise.Natural(x * 0.23f, z * 1.7f, seed + 23) : Noise.Natural(x * 1.7f, z * 0.23f, seed + 29);
                    rank[i] = u * 0.8f + Noise.Hash(x, z, seed + 31) * 0.2f;
                    ranks.Add(rank[i]);
                }
            ranks.Sort();
            float cutoff = ranks.Count == 0 ? 0f : ranks[Mathf.Clamp(Mathf.RoundToInt(keep * ranks.Count), 0, ranks.Count - 1)];
            int walls = 0, floors = 0, debris = 0;
            var debrisCount = new int[m.debris.Count];
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (plan[i] == 0) continue;
                    cx.occ[i] = 2;
                    TerrainDef floor = floorOf[i];
                    if (plan[i] == 1 && m.floorMix > 0f && Noise.Hash(x, z, seed + 13) < m.floorMix)
                        floor = Noise.Hash(x, z, seed + 17) < 0.5f ? null : PickFloor(m, Noise.Hash(x, z, seed + 19));
                    if (floor != null) { snap.terrain[i] = snap.TerrainIndexFor(floor); floors++; }
                    if (plan[i] == 2)
                    {
                        if (rank[i] < cutoff)
                        {
                            snap.ruin ??= new byte[n];
                            snap.ruin[i] = wallOf[i];
                            walls++;
                            continue;
                        }
                    }
                    for (int k = 0; k < m.debris.Count; k++)
                    {
                        if (Noise.Hash(x, z, seed + 101 + 7 * k) >= m.debris[k].perCell) continue;
                        ThingDef def = m.debris[k].def;
                        uint h = Noise.HashU(x, z, seed + 211 + k);
                        snap.decos.Add(new Deco
                        {
                            def = snap.ThingIndexFor(def),
                            x = x + 0.5f,
                            z = z + 0.5f,
                            growth = 1f,
                            variant = (byte)(h >> 8),
                            flags = (byte)((h & 1) != 0 ? Deco.FlagFlip : 0),
                            color = def.graphicData != null ? (Color32)def.graphicData.color : new Color32(255, 255, 255, 255),
                            seed = (ushort)(h >> 16),
                        });
                        debrisCount[k]++;
                        debris++;
                        break;
                    }
                }
            if (walls > 0)
            {
                snap.ruinWalls.Clear();
                foreach (var (def, stuff) in m.walls) snap.RuinIndexFor(def, stuff);
                CompactRuinPalette(snap);
                snap.flags |= Snapshot.FlagRuins;
            }
            else { snap.ruin = null; snap.ruinWalls.Clear(); }

            var sb = new System.Text.StringBuilder();
            sb.Append($"map: {m.frameWalls} walls, {m.frameDoors} doors, {m.frameFloors} ruin floor cells, footprint {m.footprint}/{m.land} land ({100f * m.share:0.0}%), ");
            sb.Append($"walls per ruin cell {m.wallsPerCell:0.000}, rooms {m.rooms.Count} (median {Median(m.rooms, true)}x{Median(m.rooms, false)}), floor mix {m.floorMix:0.00}; ");
            sb.Append("walls " + string.Join(", ", Weighted(m.walls.ConvertAll(w => w.def.defName + "/" + (w.stuff?.defName ?? "-")), m.wallW)) + "; ");
            sb.Append("floors " + string.Join(", ", Weighted(m.floors.ConvertAll(f => f.defName), m.floorW)) + "; ");
            sb.Append("debris " + string.Join(", ", m.debris.ConvertAll(d => $"{d.def.defName} {d.perCell:0.000}/cell")) + ". ");
            sb.Append($"exterior: {land} eligible land, lot {lot}, {compounds} compounds + {continued} edge rooms, footprint {planned} ({100f * planned / land:0.0}%), ");
            sb.Append($"planned walls {plannedWalls}, keep {keep:0.00}, walls {walls} ({(float)walls / Mathf.Max(1, planned):0.000}/cell), floors {floors}, debris {debris} (");
            for (int k = 0; k < m.debris.Count; k++) sb.Append((k > 0 ? ", " : "") + m.debris[k].def.defName + " " + debrisCount[k]);
            sb.Append($"); {sw.Elapsed.TotalMilliseconds:0.0} ms");
            lastRuinsInfo = sb.ToString();
        }

        private static IEnumerable<string> Weighted(List<string> names, List<float> w)
        {
            float tot = 0f;
            foreach (float v in w) tot += v;
            for (int i = 0; i < names.Count; i++) yield return $"{names[i]} {100f * w[i] / Mathf.Max(1e-6f, tot):0}%";
        }

        private static bool IsPlannedWall(Snapshot snap, byte[] plan, int x, int z) => snap.IsExterior(x, z) && plan[snap.Index(x, z)] == 2;

        private static void CompactRuinPalette(Snapshot snap)
        {
            var used = new bool[snap.ruinWalls.Count + 1];
            for (int i = 0; i < snap.ruin.Length; i++) used[snap.ruin[i]] = true;
            var map = new byte[used.Length];
            var list = new List<RuinWall>();
            for (int k = 1; k < used.Length; k++)
            {
                if (!used[k]) continue;
                list.Add(snap.ruinWalls[k - 1]);
                map[k] = (byte)list.Count;
            }
            if (list.Count == snap.ruinWalls.Count) return;
            for (int i = 0; i < snap.ruin.Length; i++) snap.ruin[i] = map[snap.ruin[i]];
            snap.ruinWalls.Clear();
            snap.ruinWalls.AddRange(list);
        }

        private delegate void MarkFn(int x, int z, bool wall, TerrainDef floor, byte wallType);

        private static void Compound(Snapshot snap, RuinModel m, RectInt r, byte wallType, ref Rng rng, MarkFn mark)
        {
            var rooms = new List<RectInt>();
            var stack = new Stack<(RectInt rect, int level)>();
            stack.Push((r, 0));
            TerrainDef main = m.floors[0];
            var corridors = new List<RectInt>();
            while (stack.Count > 0)
            {
                var (q, level) = stack.Pop();
                int iw = q.width - 2, ih = q.height - 2;
                IntVec2 target = m.rooms[rng.Range(0, m.rooms.Count)];
                int tShort = target.x, tLong = target.z;
                bool alongX = iw >= ih;
                int span = alongX ? iw : ih, other = alongX ? ih : iw;
                int want = other >= tLong ? tShort : tLong;
                if (span <= want * 1.35f + 1 || level > 12)
                {
                    rooms.Add(q);
                    continue;
                }
                if (level == 0 && span > 3 * want && rng.Value < 0.5f)
                {
                    int at = rng.Range(want + 1, span - want - 3);
                    RectInt a = alongX ? new RectInt(q.xMin, q.yMin, at + 2, q.height) : new RectInt(q.xMin, q.yMin, q.width, at + 2);
                    RectInt c = alongX ? new RectInt(q.xMin + at + 1, q.yMin, 4, q.height) : new RectInt(q.xMin, q.yMin + at + 1, q.width, 4);
                    RectInt b = alongX ? new RectInt(q.xMin + at + 4, q.yMin, q.width - at - 4, q.height) : new RectInt(q.xMin, q.yMin + at + 4, q.width, q.height - at - 4);
                    corridors.Add(c);
                    stack.Push((a, level + 1));
                    stack.Push((b, level + 1));
                    continue;
                }
                int cut = rng.Value < 0.5f ? want + 1 : span - want;
                RectInt first = alongX ? new RectInt(q.xMin, q.yMin, cut + 1, q.height) : new RectInt(q.xMin, q.yMin, q.width, cut + 1);
                RectInt second = alongX ? new RectInt(q.xMin + cut, q.yMin, q.width - cut, q.height) : new RectInt(q.xMin, q.yMin + cut, q.width, q.height - cut);
                stack.Push((first, level + 1));
                stack.Push((second, level + 1));
            }
            foreach (RectInt c in corridors)
                for (int z = c.yMin; z < c.yMax; z++)
                    for (int x = c.xMin; x < c.xMax; x++)
                        mark(x, z, false, main, wallType);
            foreach (RectInt q in rooms)
            {
                TerrainDef floor = PickFloor(m, rng.Value);
                for (int z = q.yMin; z < q.yMax; z++)
                    for (int x = q.xMin; x < q.xMax; x++)
                    {
                        bool edge = z == q.yMin || z == q.yMax - 1 || x == q.xMin || x == q.xMax - 1;
                        mark(x, z, edge, edge ? main : floor, wallType);
                    }
            }
        }

        private static TerrainDef PickFloor(RuinModel m, float u)
        {
            float tot = 0f;
            foreach (float w in m.floorW) tot += w;
            u *= tot;
            for (int i = 0; i < m.floors.Count; i++)
            {
                if (u < m.floorW[i]) return m.floors[i];
                u -= m.floorW[i];
            }
            return m.floors[m.floors.Count - 1];
        }

        private static byte PickWall(RuinModel m, ref Rng rng)
        {
            float tot = 0f;
            foreach (float w in m.wallW) tot += w;
            float u = rng.Value * tot;
            for (int i = 0; i < m.walls.Count; i++)
            {
                if (u < m.wallW[i]) return (byte)(i + 1);
                u -= m.wallW[i];
            }
            return (byte)m.walls.Count;
        }

        private static byte WallTypeOf(Ctx cx, byte[] frameWall, int side, int t, RuinModel m)
        {
            IntVec3 c = BandCell(cx.fr, side, t, 0);
            int v = frameWall[(c.z - cx.fr.originZ) * cx.fr.sizeX + c.x];
            return v >= 3 ? (byte)(v - 2) : (byte)1;
        }

        private static bool CutWall(Ctx cx, byte[] frameWall, int side, int t)
        {
            IntVec3 a = BandCell(cx.fr, side, t, 0), b = BandCell(cx.fr, side, t, 1);
            int fw = cx.fr.sizeX, oz = cx.fr.originZ;
            return frameWall[(a.z - oz) * fw + a.x] >= 3 && frameWall[(b.z - oz) * fw + b.x] >= 3;
        }

        private static float EdgeBoost(Snapshot snap, RuinModel m, float x, float z)
        {
            int dx = x < 0 ? Mathf.CeilToInt(-x) : x >= snap.sizeX ? Mathf.CeilToInt(x - snap.sizeX + 1) : 0;
            int dz = z < 0 ? Mathf.CeilToInt(-z) : z >= snap.sizeZ ? Mathf.CeilToInt(z - snap.sizeZ + 1) : 0;
            int side; float t; float d;
            if (dx >= dz) { side = x < 0 ? 2 : 3; t = z; d = dx; }
            else { side = z < 0 ? 0 : 1; t = x; d = dz; }
            float[] e = m.edge[side];
            float near = e[Mathf.Clamp(Mathf.RoundToInt(t), 0, e.Length - 1)];
            return 1.5f * near * Mathf.Clamp01(1f - d / 48f);
        }

        private static int Median(List<IntVec2> rooms, bool shortSide)
        {
            var v = rooms.ConvertAll(r => shortSide ? r.x : r.z);
            v.Sort();
            return v.Count == 0 ? 5 : v[v.Count / 2];
        }

        private static RuinModel MeasureRuins(Ctx cx, out byte[] frameWall, out TerrainDef[] frameFloor)
        {
            Map map = cx.map;
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            TerrainGrid tg = map.terrainGrid;
            var m = new RuinModel();
            frameWall = new byte[fn];
            frameFloor = new TerrainDef[fn];
            var floorCount = new Dictionary<TerrainDef, int>();
            for (int i = 0; i < fn; i++)
            {
                IntVec3 c = fr.Cell(i % fw, i / fw);
                Building ed = c.GetEdifice(map);
                if (ed != null && ed.Faction != Faction.OfPlayer)
                {
                    if (ed.def.IsDoor) { frameWall[i] = 1; m.frameDoors++; }
                    else if (IsRuinWall(ed.def))
                    {
                        int k = m.walls.FindIndex(w => w.def == ed.def && w.stuff == ed.Stuff);
                        if (k < 0) { m.walls.Add((ed.def, ed.Stuff)); m.wallW.Add(0f); k = m.walls.Count - 1; }
                        m.wallW[k]++;
                        frameWall[i] = (byte)Mathf.Min(255, k + 3);
                        m.frameWalls++;
                    }
                }
                if (IsRuinFloor(tg, c, out TerrainDef top))
                {
                    frameFloor[i] = top;
                    m.frameFloors++;
                }
                if (FrameRock(cx)[i] == null)
                {
                    TerrainDef b = cx.water.frame[i];
                    if (b != null && !b.IsWater) m.land++;
                }
            }
            if (m.frameWalls < MinFrameWalls || m.frameFloors == 0 || m.walls.Count > 250) return null;

            var foot = new bool[fn];
            for (int i = 0; i < fn; i++)
            {
                foot[i] = frameWall[i] != 0 || frameFloor[i] != null;
                if (foot[i]) m.footprint++;
            }
            m.share = Mathf.Clamp01(m.footprint / (float)Mathf.Max(1, m.land));
            m.wallsPerCell = m.frameWalls / (float)Mathf.Max(1, m.footprint);

            var seen = new bool[fn];
            var q = new Queue<int>();
            var cells = new List<int>();
            float dominant = 0f, roomCells = 0f;
            for (int s0 = 0; s0 < fn; s0++)
            {
                if (seen[s0] || frameFloor[s0] == null || frameWall[s0] != 0) continue;
                cells.Clear();
                seen[s0] = true;
                q.Enqueue(s0);
                int x0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, z1 = int.MinValue;
                while (q.Count > 0)
                {
                    int a = q.Dequeue(), ax = a % fw, az = a / fw;
                    cells.Add(a);
                    x0 = Mathf.Min(x0, ax); x1 = Mathf.Max(x1, ax); z0 = Mathf.Min(z0, az); z1 = Mathf.Max(z1, az);
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = ax + Dx8[k], nz = az + Dz8[k];
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (seen[j] || frameFloor[j] == null || frameWall[j] != 0) continue;
                        seen[j] = true;
                        q.Enqueue(j);
                    }
                }
                if (cells.Count < 6) continue;
                floorCount.Clear();
                foreach (int a in cells) floorCount[frameFloor[a]] = floorCount.TryGetValue(frameFloor[a]) + 1;
                TerrainDef best = null;
                int bestN = 0;
                foreach (var kv in floorCount) if (kv.Value > bestN) { bestN = kv.Value; best = kv.Key; }
                int fi = m.floors.IndexOf(best);
                if (fi < 0) { m.floors.Add(best); m.floorW.Add(0f); fi = m.floors.Count - 1; }
                m.floorW[fi]++;
                dominant += bestN;
                roomCells += cells.Count;
                int w = x1 - x0 + 1, h = z1 - z0 + 1;
                if (cells.Count >= 0.85f * w * h && w >= 2 && h >= 2 && Mathf.Max(w, h) <= 24)
                    m.rooms.Add(new IntVec2(Mathf.Min(w, h), Mathf.Max(w, h)));
            }
            if (m.floors.Count == 0)
                foreach (TerrainDef f in frameFloor) if (f != null && !m.floors.Contains(f)) { m.floors.Add(f); m.floorW.Add(1f); }
            if (m.rooms.Count == 0) m.rooms.Add(new IntVec2(4, 7));
            m.floorMix = roomCells > 0f ? Mathf.Clamp01(1f - dominant / roomCells) : 0f;
            for (int i = 1; i < m.floors.Count; i++)
                if (m.floorW[i] > m.floorW[0]) { (m.floors[0], m.floors[i]) = (m.floors[i], m.floors[0]); (m.floorW[0], m.floorW[i]) = (m.floorW[i], m.floorW[0]); }

            var debris = new Dictionary<ThingDef, int>();
            for (int i = 0; i < fn; i++)
            {
                if (!foot[i] || frameWall[i] >= 3) continue;
                IntVec3 cell = fr.Cell(i % fw, i / fw);
                if (pristinePriors && (map.roofGrid.Roofed(cell) || map.zoneManager.ZoneAt(cell) != null)) continue;
                List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
                for (int k = 0; k < things.Count; k++)
                    if (IsDebris(things[k].def)) debris[things[k].def] = debris.TryGetValue(things[k].def) + 1;
            }
            int floorCells = m.footprint - m.frameWalls;
            foreach (var kv in debris)
            {
                float p = kv.Value / (float)Mathf.Max(1, floorCells);
                if (p >= 0.002f) m.debris.Add((kv.Key, p));
            }
            m.debris.Sort((a, b) => b.perCell.CompareTo(a.perCell));

            m.edge = new float[4][];
            for (int s = 0; s < 4; s++)
            {
                int len = s < 2 ? fw : fh;
                var raw = new float[len];
                for (int t = 0; t < len; t++)
                    for (int k = 0; k < 16; k++)
                    {
                        IntVec3 c = BandCell(fr, s, t, k);
                        if (foot[(c.z - fr.originZ) * fw + c.x]) raw[t] += 1f / 16f;
                    }
                var e = new float[len];
                for (int t = 0; t < len; t++)
                {
                    float sum = 0f;
                    int cnt = 0;
                    for (int d = -12; d <= 12; d++) { int u = t + d; if (u < 0 || u >= len) continue; sum += raw[u]; cnt++; }
                    e[t] = sum / cnt;
                }
                m.edge[s] = e;
            }

            return m;
        }
    }
}
