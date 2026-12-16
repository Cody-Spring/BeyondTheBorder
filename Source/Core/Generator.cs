using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        private const int Band = 8;
        private const byte Land = 0, Water = 1, Rock = 2, FeatureCls = 3;

        private struct Surf
        {
            public TerrainDef terrain;
            public ThingDef rock;
        }

        private class Feature
        {
            public int side;
            public float center0;
            public float width;
            public float slope;
            public Surf[] profile;
            public bool water;
            public Vector2 flow;
            public int seed;
        }

        private class Side
        {
            public int id, len;
            public Surf[,] band;
            public int[,] key;
            public bool[,] featureCell;
            public byte[] row0Class;
            public float[] waterFrac, rockFrac;
            public Surf[] landBg, waterBg, rockBg;
            public Surf[] plainBg;
            public float[] roughFrac;
            public float[] shear;
            public Plant[,] plants;
            public float[] chunkDensity;
            public int[] plantSource;
            public float[][] stoneWeights;
        }

        private class Ctx
        {
            public Map map;
            public Frame fr;
            public Snapshot snap;
            public Side[] sides;
            public int seed;
            public byte[] cls;
            public byte[] srcSide;
            public float[] srcT;
            public byte[] occ;
            public int[] chunkDecoAt;
            public readonly List<ThingDef> stones = new List<ThingDef>();
            public readonly HashSet<Thing> sourceChunks = new HashSet<Thing>();
            public readonly HashSet<Thing> sourceBoulders = new HashSet<Thing>();
            public HashSet<TerrainDef> rough;
            public ThingDef[] frameRock;
            public Mountains.Result mtn;
            public WaterProfile water;
            public TransitionBiomes biomes;
            public bool[] bank;
            public HashSet<TerrainDef> roadSurfaces;
            public List<Vector2> archean;
            public float archeanRadius;
            public HashSet<TerrainDef> confinedBank;
            public List<string> probe;
        }

        private static ThingDef[] FrameRock(Ctx cx)
        {
            if (cx.frameRock != null) return cx.frameRock;
            int fw = cx.fr.sizeX, fh = cx.fr.sizeZ;
            var a = new ThingDef[fw * fh];
            for (int i = 0; i < a.Length; i++)
            {
                Building ed = cx.fr.Cell(i % fw, i / fw).GetEdifice(cx.map);
                if (ed != null && ed.def.building != null && ed.def.building.isNaturalRock) a[i] = ed.def;
            }
            return cx.frameRock = a;
        }

        public static bool mountainShapes = true;

        private static void ShapeMountains(Ctx cx)
        {
            ThingDef[] fr = FrameRock(cx);
            ReGrowthBoulders rg = Integrations.Boulders;
            var mask = new bool[fr.Length];
            for (int i = 0; i < fr.Length; i++) mask[i] = fr[i] != null && (rg == null || !rg.all.Contains(fr[i]));
            cx.mtn = Mountains.Shape(mask, cx.fr.sizeX, cx.fr.sizeZ, cx.snap.widthX, cx.snap.widthZ, cx.seed);
            BtbStats.lastMountains = cx.mtn.stats.ToString();
            BtbStats.lastMountainMs = cx.mtn.stats.ms;
        }

        public static bool stoneFringe = true;

        public static bool wetland = true;

        public static Snapshot Generate(Map map, Frame fr, int width, float plantDensity) => Generate(map, fr, width, width, plantDensity);

        public static Snapshot Generate(Map map, Frame fr, int widthX, int widthZ, float plantDensity)
        {
            BtbStats.generations++;
            int seed = Gen.HashCombineInt(map.ConstantRandSeed, Find.World?.info?.Seed ?? 0);
            Snapshot snap = Snapshot.Create(fr.Size, widthX, widthZ, seed);
            snap.originZ = fr.originZ;
            if (fr.banded) snap.flags |= Snapshot.FlagBanded;
            snap.flags |= Snapshot.FlagNaturalFar;
            var cx = new Ctx { map = map, fr = fr, snap = snap, seed = seed, sides = new Side[4], rough = RoughStone() };
            cx.biomes = TransitionBiomes.Capture(map, fr, widthX, widthZ, seed);
            cx.water = new WaterProfile(cx);
            if (archeanSoil) ArcheanSource(cx);
            for (int s = 0; s < 4; s++) cx.sides[s] = ReadSide(cx, s);

            var surfTile = map.TileInfo as SurfaceTile;
            bool tileHasRoad = surfTile?.Roads != null && surfTile.Roads.Count > 0;
            var features = new List<Feature>();
            cx.roadSurfaces = RoadSurfaces(map);
            var roadExits = new List<RoadExit>();
            var roadThings = new List<RoadThing>();
            lastRoadInfo = "";
            if (roadModel && tileHasRoad) FindRoads(cx, roadExits);
            for (int s = 0; s < 4; s++) FindFeatures(cx, cx.sides[s], tileHasRoad && !roadModel, features);
            if (hydro) ReserveRiverBands(cx);
            for (int s = 0; s < 4; s++)
            {
                BuildClassFields(cx.sides[s], cx.rough);
                BuildShear(cx.sides[s]);
            }

            int n = snap.DomainW * snap.DomainH;
            cx.cls = new byte[n];
            cx.srcSide = new byte[n];
            cx.srcT = new float[n];
            lastCavernInfo = "";
            if (IsCavernMap(map))
            {
                ProbeReset(cx);
                GenerateCavern(cx, plantDensity);
                snap.decos.RemoveAll(d => d.def == ushort.MaxValue);
                snap.ResolveDefs();
                snap.CapturePollution(map, fr);
                CountForDiagnostics(cx);
                ProbeFinish(cx);
                return snap;
            }
            if (mountainShapes) { ShapeMountains(cx); snap.flags |= Snapshot.FlagMountainShapes; }
            ProbeReset(cx);
            AreaFill(cx);
            Probe(cx, "AreaFill");
            AbsorbSpecks(cx);
            UnifyIceRockMasses(cx);
            Probe(cx, "AbsorbSpecks");
            if (hydro) { Hydrology(cx); Probe(cx, "Hydrology"); }
            foreach (Feature f in features) Rasterize(cx, f);
            cx.occ = new byte[n];
            if (roadExits.Count > 0) RasterizeRoads(cx, roadExits, roadThings);
            Probe(cx, "Features");
            if (stoneFringe) { StoneFringe(cx); snap.flags |= Snapshot.FlagStoneFringe; Probe(cx, "StoneFringe"); }
            if (wetland) { Wetland(cx); snap.flags |= Snapshot.FlagWetland; Probe(cx, "Wetland"); }
            ResolveWaterAndBanks(cx);
            Probe(cx, "WaterAndBanks");
            if (groundProfile) { GroundPatches(cx); snap.flags |= Snapshot.FlagGroundProfile; if (GroundSelector.boundaryField) snap.flags |= Snapshot.FlagGroundField; Probe(cx, "GroundPatches"); }
            else if (soilPatches) { SoilPatches(cx); snap.flags |= Snapshot.FlagSoilPatches; }
            if (lavaBanks) LavaBanks(cx);


            if (roadExits.Count > 0)
            {
                int placed = PlaceRoadThings(cx, roadThings);
                RoadSummary(roadExits, placed, roadThings.Count - placed);
            }
            if (ruins) Ruins(cx);
            if (cx.archean != null) ArcheanTrees(cx);
            snap.ResolveDefs();
            BuildStoneModel(cx);
            PlaceStones(cx);
            PlacePlants(cx, plantDensity);
            snap.decos.RemoveAll(d => d.def == ushort.MaxValue);
            snap.ResolveDefs();
            snap.CapturePollution(map, fr);
            CountForDiagnostics(cx);
            ProbeFinish(cx);
            return snap;
        }

        public static int AddStonesToLegacy(Map map, Frame fr, Snapshot snap)
        {
            var cx = new Ctx { map = map, fr = fr, snap = snap, seed = snap.seed, sides = new Side[4] };
            for (int s = 0; s < 4; s++) cx.sides[s] = ReadSide(cx, s);
            int n = snap.DomainW * snap.DomainH;
            cx.cls = new byte[n];
            cx.srcSide = new byte[n];
            cx.srcT = new float[n];
            cx.occ = new byte[n];
            for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
            {
                for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    TerrainDef t = snap.terrainDefs[snap.terrain[i]];
                    cx.cls[i] = snap.feature[i] != 0 ? FeatureCls : snap.rock[i] != 0 ? Rock : t.IsWater ? Water : Land;
                    NearestSide(snap, x, z, out int side, out float along);
                    cx.srcSide[i] = (byte)side;
                    cx.srcT[i] = along;
                }
            }
            foreach (Deco d in snap.decos)
            {
                int x = Mathf.FloorToInt(d.x), z = Mathf.FloorToInt(d.z);
                if (snap.InDomain(x, z)) cx.occ[snap.Index(x, z)] = 3;
            }
            int before = snap.decos.Count;
            BuildStoneModel(cx);
            PlaceStones(cx);
            snap.decos.RemoveAll(d => d.def == ushort.MaxValue);
            snap.ResolveDefs();
            snap.flags |= Snapshot.FlagStonePlacement;
            snap.CapturePollution(map, fr);
            CountForDiagnostics(cx);
            return snap.decos.Count - before;
        }

        private static void NearestSide(Snapshot snap, int x, int z, out int side, out float along)
        {
            int dx = x < 0 ? -x : (x >= snap.sizeX ? x - snap.sizeX + 1 : 0);
            int dz = z < 0 ? -z : (z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0);
            if (dx >= dz) { side = x < 0 ? 2 : 3; along = Mathf.Clamp(z, 0, snap.sizeZ - 1); }
            else { side = z < 0 ? 0 : 1; along = Mathf.Clamp(x, 0, snap.sizeX - 1); }
        }

        private static void CountForDiagnostics(Ctx cx)
        {
            for (int k = 0; k < DecoKind.Count; k++) { BtbStats.lastSourceCounts[k] = 0; BtbStats.lastPlacedCounts[k] = 0; }
            var seen = new HashSet<Thing>();
            foreach (Side sd in cx.sides)
                for (int t = 0; t < sd.len; t++)
                    for (int k = 0; k < Band; k++)
                        if (sd.plants[t, k] != null && seen.Add(sd.plants[t, k])) BtbStats.lastSourceCounts[DecoKind.Of(sd.plants[t, k].def)]++;
            BtbStats.lastSourceCounts[DecoKind.Chunk] = cx.sourceChunks.Count;
            BtbStats.lastSourceCounts[DecoKind.Boulder] = cx.sourceBoulders.Count;
            foreach (Deco d in cx.snap.decos)
            {
                ThingDef def = cx.snap.thingDefs[d.def];
                if (def != null) BtbStats.lastPlacedCounts[DecoKind.Of(def)]++;
            }
        }


        private static IntVec3 BandCell(Frame fr, int side, int t, int k)
        {
            switch (side)
            {
                case 0: return fr.Cell(t, k);
                case 1: return fr.Cell(t, fr.sizeZ - 1 - k);
                case 2: return fr.Cell(k, t);
                default: return fr.Cell(fr.sizeX - 1 - k, t);
            }
        }

        private static IntVec2 ExteriorCell(Snapshot snap, int side, int t, int d)
        {
            switch (side)
            {
                case 0: return new IntVec2(t, -d);
                case 1: return new IntVec2(t, snap.sizeZ - 1 + d);
                case 2: return new IntVec2(-d, t);
                default: return new IntVec2(snap.sizeX - 1 + d, t);
            }
        }

        public static bool pristinePriors = true;

        internal static bool IsPlayerBuiltTerrain(TerrainDef top) =>
            top != null && (top.designationCategory != null || (top.costList != null && top.costList.Count > 0));

        internal static bool IsPlayerOccupiedGround(Map map, IntVec3 c)
        {
            if (c.GetEdifice(map) != null) return true;
            if (map.roofGrid.Roofed(c)) return true;
            if (IsPlayerBuiltTerrain(map.terrainGrid.TopTerrainAt(c))) return true;
            Zone z = map.zoneManager.ZoneAt(c);
            if (z is Zone_Growing || z is Zone_Stockpile) return true;
            if (c.GetSlotGroup(map) != null) return true;
            Plant p = c.GetPlant(map);
            return p != null && p.sown;
        }

        public static bool naturalTop = true;

        internal static TerrainDef GroundAt(Map map, IntVec3 c)
        {
            TerrainGrid tg = map.terrainGrid;
            TerrainDef top = tg.TopTerrainAt(c);
            return naturalTop && top != null && top.natural ? top : tg.BaseTerrainAt(c);
        }

        private static Surf SurfAt(Map map, IntVec3 c, IntVec3 outward)
        {
            TerrainDef t = GroundAt(map, c) ?? TerrainDefOf.Soil;
            if (Blends.MaybeBlend(t)) t = Blends.Toward(t, outward);
            var s = new Surf { terrain = t };
            Building ed = c.GetEdifice(map);
            if (ed != null && ed.def.building != null && ed.def.building.isNaturalRock) s.rock = ed.def;
            return s;
        }

        private static int KeyOf(Surf s)
        {
            if (s.rock != null) return 100000 + s.rock.index;
            if (s.terrain.IsWater) return -1;
            return s.terrain.index;
        }

        private static byte ClassOf(Surf s) => s.rock != null ? Rock : s.terrain.IsWater ? Water : Land;

        public static bool IsStoneChunk(ThingDef def) => def.category == ThingCategory.Item && def.thingCategories != null && def.IsWithinCategory(ThingCategoryDefOf.StoneChunks);
        public static bool IsChunk(ThingDef def) => def.category == ThingCategory.Item && def.thingCategories != null && def.IsWithinCategory(ThingCategoryDefOf.Chunks);

        private static Side ReadSide(Ctx cx, int side)
        {
            Map map = cx.map;
            ReGrowthBoulders rg = Integrations.Boulders;
            var sd = new Side { id = side, len = side < 2 ? cx.fr.sizeX : cx.fr.sizeZ };
            IntVec3 outward = side == 0 ? IntVec3.South : side == 1 ? IntVec3.North : side == 2 ? IntVec3.West : IntVec3.East;
            sd.band = new Surf[sd.len, Band];
            sd.key = new int[sd.len, Band];
            sd.featureCell = new bool[sd.len, Band];
            sd.plants = new Plant[sd.len, Band];
            for (int t = 0; t < sd.len; t++)
            {
                for (int k = 0; k < Band; k++)
                {
                    IntVec3 c = BandCell(cx.fr, side, t, k);
                    Surf s = SurfAt(map, c, outward);
                    sd.band[t, k] = s;
                    sd.key[t, k] = KeyOf(s);
                    Plant p = c.GetPlant(map);
                    if (p != null && !p.sown && p.def.plant != null) sd.plants[t, k] = p;
                    List<Thing> things = map.thingGrid.ThingsListAtFast(c);
                    bool inStorage = pristinePriors && c.GetSlotGroup(map) != null;
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing th = things[i];
                        if (IsChunk(th.def)) { if (!inStorage) cx.sourceChunks.Add(th); }
                        else if (rg != null && rg.all.Contains(th.def)) cx.sourceBoulders.Add(th);
                    }
                }
            }
            return sd;
        }

        private struct Run { public int start, len, key; public float Center => start + len * 0.5f; }

        private static List<Run> Runs(Side sd, int k)
        {
            var runs = new List<Run>();
            int start = 0;
            for (int t = 1; t <= sd.len; t++)
            {
                if (t == sd.len || sd.key[t, k] != sd.key[start, k])
                {
                    runs.Add(new Run { start = start, len = t - start, key = sd.key[start, k] });
                    start = t;
                }
            }
            return runs;
        }

        private static bool FindMatch(List<Run> runs, int key, float center, float maxOffset, float width, out Run match)
        {
            match = default;
            float best = float.MaxValue;
            foreach (Run r in runs)
            {
                if (r.key != key) continue;
                float off = Mathf.Abs(r.Center - center);
                if (off > maxOffset) continue;
                float ratio = r.len / Mathf.Max(1f, width);
                if (ratio < 0.4f || ratio > 2.5f) continue;
                if (off < best) { best = off; match = r; }
            }
            return best < float.MaxValue;
        }

        private static HashSet<TerrainDef> RoadSurfaces(Map map)
        {
            var set = new HashSet<TerrainDef>();
            if (!(map.TileInfo is SurfaceTile st) || st.Roads == null) return set;
            foreach (SurfaceTile.RoadLink rl in st.Roads)
            {
                if (rl.road?.roadGenSteps == null) continue;
                TerrainDef top = null;
                foreach (RoadDefGenStep g in rl.road.roadGenSteps)
                    if (g is RoadDefGenStep_Place pl && pl.place is TerrainDef t && !pl.onlyIfOriginAllows &&
                        (pl.chancePerPositionCurve == null || pl.chancePerPositionCurve.Evaluate(0f) > 0.5f)) top = t;
                if (top != null) set.Add(top);
            }
            return set;
        }

        private static void FindFeatures(Ctx cx, Side sd, bool tileHasRoad, List<Feature> outList)
        {
            List<Run> row0 = Runs(sd, 0);
            List<Run> row3 = Runs(sd, 3);
            List<Run> row7 = Runs(sd, Band - 1);
            for (int i = 0; i < row0.Count; i++)
            {
                Run r = row0[i];
                bool water = r.key == -1;
                if (r.key >= 100000) continue;
                int leftKey = i > 0 ? row0[i - 1].key : int.MinValue;
                int rightKey = i < row0.Count - 1 ? row0[i + 1].key : int.MinValue;
                if (r.key == leftKey || r.key == rightKey) continue;
                if (r.start == 0 || r.start + r.len == sd.len) continue;

                if (water && hydro) continue;
                if (water)
                {
                    int river = 0;
                    for (int t = r.start; t < r.start + r.len; t++) if (sd.band[t, 0].terrain.IsRiver) river++;
                    if (river * 2 < r.len || r.len > 40) continue;
                }
                else
                {
                    if (!tileHasRoad || r.len > 10) continue;
                    if (!cx.roadSurfaces.Contains(sd.band[r.start, 0].terrain)) continue;
                }

                if (!FindMatch(row3, r.key, r.Center, 3 * 1.5f + 2f, r.len, out Run r3)) continue;
                if (!FindMatch(row7, r.key, r.Center, 7 * 1.5f + 2f, r.len, out Run r7)) continue;

                float c0 = r.Center, c3 = r3.Center, c7 = r7.Center;
                float slope = (0f * c0 + 3f * c3 + 7f * c7 - (10f / 3f) * (c0 + c3 + c7)) / (0f + 9f + 49f - 100f / 3f);
                slope = Mathf.Clamp(slope, -1.5f, 1.5f);

                var profile = new List<Surf>();
                if (i > 0 && row0[i - 1].len <= 6 && row0[i - 1].key < 100000 && row0[i - 1].key != -1)
                    for (int t = row0[i - 1].start; t < r.start; t++) profile.Add(sd.band[t, 0]);
                int bankLeft = profile.Count;
                for (int t = r.start; t < r.start + r.len; t++) profile.Add(sd.band[t, 0]);
                int bankRight = 0;
                if (i < row0.Count - 1 && row0[i + 1].len <= 6 && row0[i + 1].key < 100000 && row0[i + 1].key != -1)
                    for (int t = r.start + r.len; t < row0[i + 1].start + row0[i + 1].len; t++) { profile.Add(sd.band[t, 0]); bankRight++; }

                var f = new Feature
                {
                    side = sd.id,
                    center0 = r.start - bankLeft + (r.len + bankLeft + bankRight) * 0.5f,
                    width = r.len + bankLeft + bankRight,
                    slope = slope,
                    profile = profile.ToArray(),
                    water = water,
                    seed = Gen.HashCombineInt(cx.seed, sd.id * 1000 + r.start),
                };
                if (water)
                {
                    IntVec3 mid = BandCell(cx.fr, sd.id, Mathf.Clamp((int)r.Center, 0, sd.len - 1), 0);
                    Vector3 mv = cx.map.waterInfo.GetWaterMovement(mid.ToVector3Shifted());
                    f.flow = new Vector2(mv.x, mv.z);
                }
                outList.Add(f);

                for (int k = 0; k < Band; k++)
                {
                    float ck = c0 + slope * k;
                    int a = Mathf.FloorToInt(ck - f.width * 0.5f - 1), b = Mathf.CeilToInt(ck + f.width * 0.5f + 1);
                    for (int t = Mathf.Max(0, a); t < Mathf.Min(sd.len, b); t++)
                        if (sd.key[t, k] == r.key) sd.featureCell[t, k] = true;
                }
                for (int t = r.start - bankLeft; t < r.start + r.len + bankRight; t++)
                    if (t >= 0 && t < sd.len) sd.featureCell[t, 0] = true;
            }
        }

        private static void BuildClassFields(Side sd, HashSet<TerrainDef> rough)
        {
            int len = sd.len;
            sd.row0Class = new byte[len];
            for (int t = 0; t < len; t++)
            {
                int pick = t;
                if (sd.featureCell[t, 0])
                {
                    int l = t, r = t;
                    while (l >= 0 && sd.featureCell[l, 0]) l--;
                    while (r < len && sd.featureCell[r, 0]) r++;
                    pick = l < 0 ? r : r >= len ? l : (t - l <= r - t ? l : r);
                    if (pick < 0 || pick >= len) pick = t;
                }
                sd.row0Class[t] = sd.featureCell[pick, 0] ? Land : ClassOf(sd.band[pick, 0]);
            }

            const int Win = 3;
            var colW = new float[len];
            var colR = new float[len];
            var colN = new float[len];
            for (int t = 0; t < len; t++)
            {
                for (int k = 0; k < Band; k++)
                {
                    if (sd.featureCell[t, k]) continue;
                    byte c = ClassOf(sd.band[t, k]);
                    colN[t]++;
                    if (c == Water) colW[t]++;
                    else if (c == Rock) colR[t]++;
                }
            }
            sd.waterFrac = new float[len];
            sd.rockFrac = new float[len];
            for (int t = 0; t < len; t++)
            {
                float w = 0f, r = 0f, n = 0f;
                for (int i = -Win; i <= Win; i++)
                {
                    int u = Reflect(t + i, len);
                    w += colW[u]; r += colR[u]; n += colN[u];
                }
                if (n <= 0f) { sd.waterFrac[t] = sd.row0Class[t] == Water ? 1f : 0f; sd.rockFrac[t] = sd.row0Class[t] == Rock ? 1f : 0f; continue; }
                sd.waterFrac[t] = w / n;
                sd.rockFrac[t] = r / n;
            }

            sd.landBg = Nearest(sd, Land);
            sd.waterBg = Nearest(sd, Water);
            sd.rockBg = Nearest(sd, Rock);
            sd.plainBg = Nearest(sd, s => ClassOf(s) == Land && !rough.Contains(s.terrain) && !(wetland && WetKind(s.terrain) != WetNone));

            var colRough = new float[len];
            var colLand = new float[len];
            for (int t = 0; t < len; t++)
                for (int k = 0; k < Band; k++)
                {
                    if (sd.featureCell[t, k] || ClassOf(sd.band[t, k]) != Land) continue;
                    colLand[t]++;
                    if (rough.Contains(sd.band[t, k].terrain)) colRough[t]++;
                }
            sd.roughFrac = new float[len];
            for (int t = 0; t < len; t++)
            {
                float r = 0f, n = 0f;
                for (int i = -6; i <= 6; i++) { int u = Reflect(t + i, len); r += colRough[u]; n += colLand[u]; }
                sd.roughFrac[t] = n > 0f ? r / n : 0f;
            }
        }

        private static Surf[] Nearest(Side sd, byte cls) => Nearest(sd, s => ClassOf(s) == cls);

        private static Surf[] Nearest(Side sd, System.Func<Surf, bool> ok)
        {
            int len = sd.len;
            var res = new Surf[len];
            var rowDist = new int[len];
            int last = -1;
            for (int t = 0; t < len; t++)
            {
                if (!sd.featureCell[t, 0] && ok(sd.band[t, 0])) last = t;
                rowDist[t] = last < 0 ? int.MaxValue : t - last;
                if (last >= 0) res[t] = sd.band[last, 0];
            }
            last = -1;
            for (int t = len - 1; t >= 0; t--)
            {
                if (!sd.featureCell[t, 0] && ok(sd.band[t, 0])) last = t;
                if (last >= 0 && last - t < rowDist[t]) { rowDist[t] = last - t; res[t] = sd.band[last, 0]; }
            }
            for (int t = 0; t < len; t++)
            {
                if (rowDist[t] <= 6) continue;
                for (int r = 0; r < 24; r++)
                {
                    bool found = false;
                    for (int k = 1; k < Band && !found; k++)
                    {
                        for (int sgn = -1; sgn <= 1 && !found; sgn += 2)
                        {
                            int u = t + sgn * r;
                            if (u < 0 || u >= len || sd.featureCell[u, k] || !ok(sd.band[u, k])) continue;
                            res[t] = sd.band[u, k];
                            found = true;
                        }
                    }
                    if (found) break;
                }
            }
            return res;
        }

        private static void BuildShear(Side sd)
        {
            const int Win = 6, MaxOff = 10;
            int k = Band - 1;
            var raw = new float[sd.len];
            for (int t = 0; t < sd.len; t++)
            {
                float bestScore = float.MinValue;
                int bestO = 0;
                for (int o = -MaxOff; o <= MaxOff; o++)
                {
                    float score = -0.35f * Mathf.Abs(o);
                    for (int i = -Win; i <= Win; i++)
                    {
                        int a = Reflect(t + i, sd.len), b = Reflect(t + i + o, sd.len);
                        if (sd.featureCell[a, 0] || sd.featureCell[b, k]) continue;
                        if (sd.key[a, 0] == sd.key[b, k]) score += 1f;
                    }
                    if (score > bestScore) { bestScore = score; bestO = o; }
                }
                raw[t] = bestO / (float)k;
            }
            sd.shear = new float[sd.len];
            for (int t = 0; t < sd.len; t++)
            {
                float sum = 0f;
                int n = 0;
                for (int i = -4; i <= 4; i++) { sum += raw[Reflect(t + i, sd.len)]; n++; }
                sd.shear[t] = Mathf.Clamp(sum / n, -1.2f, 1.2f);
            }
        }


        public static int Reflect(int t, int len)
        {
            if (len <= 1) return 0;
            int period = 2 * len;
            t %= period;
            if (t < 0) t += period;
            return t < len ? t : period - 1 - t;
        }

        private static float Sample(float[] a, float t)
        {
            float c = Mathf.Clamp(t, 0f, a.Length - 1);
            int i = Mathf.FloorToInt(c);
            int j = Mathf.Min(i + 1, a.Length - 1);
            return Mathf.Lerp(a[i], a[j], c - i);
        }

        private static float SourceT(Side sd, float along, float depth, int seed)
        {
            float tt = Mathf.Clamp(along, 0f, sd.len - 1);
            tt += sd.shear[Mathf.RoundToInt(tt)] * depth;
            float amp = Mathf.Min((depth - 1f) * 0.6f, 18f);
            int ns = seed + 101 * (sd.id + 1);
            float wn = (Noise.Fbm(tt * 0.035f, depth * 0.05f, ns) - 0.5f) * 4f
                     + (Noise.Fbm(tt * 0.11f, depth * 0.11f, ns + 7) - 0.5f) * 1.5f;
            return tt + wn * amp;
        }

        private static void AreaFill(Ctx cx)
        {
            Snapshot snap = cx.snap;
            int seed = cx.seed;
            for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
            {
                for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int dx = x < 0 ? -x : (x >= snap.sizeX ? x - snap.sizeX + 1 : 0);
                    int dz = z < 0 ? -z : (z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0);
                    int sxId = x < 0 ? 2 : 3, szId = z < 0 ? 0 : 1;

                    float wz;
                    if (dx == 0) wz = 1f;
                    else if (dz == 0) wz = 0f;
                    else
                    {
                        float a = Mathf.Atan2(dz, dx) / (Mathf.PI * 0.5f);
                        a += (Noise.Fbm(x * 0.06f, z * 0.06f, seed + 5) - 0.5f) * 0.5f;
                        wz = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.7f, a));
                    }

                    float fw = 0f, fr = 0f, tz = 0f, tx = 0f;
                    if (wz > 0f) { Fields(cx.sides[szId], x, dz, seed, out float w, out float r, out tz); fw += wz * w; fr += wz * r; }
                    if (wz < 1f) { Fields(cx.sides[sxId], z, dx, seed, out float w, out float r, out tx); fw += (1f - wz) * w; fr += (1f - wz) * r; }
                    if (snap.NaturalFar && dx > 0 && dz > 0)
                    {
                        Fields(cx.sides[szId], x, (int)FarFieldFull, seed, out float cw1, out float cr1, out _);
                        Fields(cx.sides[sxId], z, (int)FarFieldFull, seed, out float cw2, out float cr2, out _);
                        float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 12f, Mathf.Min(dx, dz)));
                        fw = Mathf.Lerp(fw, (cw1 + cw2) * 0.5f, k);
                        fr = Mathf.Lerp(fr, (cr1 + cr2) * 0.5f, k);
                    }
                    int dom = wz >= 0.5f ? szId : sxId;
                    float t = wz >= 0.5f ? tz : tx;
                    float depth = Mathf.Max(dx, dz);
                    bool waterSupportedHere = fw > 0f;
                    if (snap.NaturalFar) FarField(x, z, depth + 2f * Mathf.Min(dx, dz), seed, ref fw, ref fr);

                    float nAmp = Mathf.Min(0.22f, depth * 0.02f);
                    float n1 = (Noise.Fbm(x * 0.08f, z * 0.08f, seed + 31) - 0.5f) * 4f * nAmp;
                    float n2 = (Noise.Fbm(x * 0.08f, z * 0.08f, seed + 37) - 0.5f) * 4f * nAmp;
                    int ci = snap.Index(x, z);
                    bool isRock = cx.mtn != null ? cx.mtn.Rock(ci) : fr + n2 > 0.5f;
                    byte c = waterSupportedHere && fw + n1 > 0.5f ? Water : isRock ? Rock : Land;

                    Side sd = cx.sides[dom];
                    int ti = Mathf.Clamp(Mathf.RoundToInt(t), 0, sd.len - 1);
                    Surf s;
                    if (c == Water)
                    {
                        s = sd.waterBg[ti];
                        if (!cx.water.Supported(s.terrain) && dx > 0 && dz > 0)
                        {
                            Side other = cx.sides[dom == szId ? sxId : szId];
                            float along = dom == szId ? tx : tz;
                            s = other.waterBg[Mathf.Clamp(Mathf.RoundToInt(along), 0, other.len - 1)];
                        }
                        if (!cx.water.Supported(s.terrain))
                        {
                            c = Land;
                            s = sd.landBg[ti];
                        }
                    }
                    else if (c == Rock)
                    {
                        s = default;
                        if (cx.mtn != null && cx.mtn.kind[ci] == 1)
                        {
                            int src = cx.mtn.src[ci];
                            if (src >= 0 && cx.frameRock[src] != null)
                                s = new Surf { terrain = GroundAt(cx.map, cx.fr.Cell(src % cx.fr.sizeX, src / cx.fr.sizeX)) ?? TerrainDefOf.Soil, rock = cx.frameRock[src] };
                        }
                        if (s.rock == null) s = sd.rockBg[ti];
                        if (s.rock == null && cx.mtn != null)
                        {
                            int src = cx.mtn.src[ci];
                            if (src >= 0 && cx.frameRock[src] != null) s = new Surf { terrain = GroundAt(cx.map, cx.fr.Cell(src % cx.fr.sizeX, src / cx.fr.sizeX)) ?? TerrainDefOf.Soil, rock = cx.frameRock[src] };
                            else s = cx.sides[dom == szId ? sxId : szId].rockBg[Mathf.Clamp(ti, 0, cx.sides[dom == szId ? sxId : szId].len - 1)];
                        }
                        if (s.rock == null) { c = Land; s = sd.landBg[ti]; }
                    }
                    else s = sd.landBg[ti];
                    if (s.terrain == null)
                    {
                        c = ClassOf(sd.band[ti, 0]);
                        s = sd.band[ti, 0];
                    }

                    if (s.terrain == null || s.terrain.IsWater && !cx.water.Supported(s.terrain))
                    {
                        s = new Surf { terrain = TerrainDefOf.Soil };
                        c = Land;
                    }
                    int i = snap.Index(x, z);
                    cx.cls[i] = c;
                    snap.terrain[i] = snap.TerrainIndexFor(s.terrain);
                    snap.rock[i] = snap.RockIndexFor(c == Rock ? s.rock : null);
                    cx.srcSide[i] = (byte)dom;
                    cx.srcT[i] = t;
                }
            }
        }

        public const float FarFieldStart = 10f, FarFieldFull = 34f;

        private static void FarField(int x, int z, float depth, int seed, ref float water, ref float rock)
        {
            if (depth <= FarFieldStart) return;
            float b = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FarFieldStart, FarFieldFull, depth));
            float ur = Mathf.Clamp01((Noise.Natural(x * 0.03f, z * 0.03f, seed + 61) - 0.5f) * 2.6f + 0.5f);
            float uw = Mathf.Clamp01((Noise.Natural(x * 0.025f, z * 0.025f, seed + 67) - 0.5f) * 2.6f + 0.5f);
            water = Mathf.Lerp(water, Mathf.Clamp01(0.5f + (water - uw) * 3f), b);
            rock = Mathf.Lerp(rock, Mathf.Clamp01(0.5f + (rock - ur) * 3f), b);
        }

        private static void Fields(Side sd, int along, int depth, int seed, out float water, out float rock, out float t)
        {
            t = SourceT(sd, along, depth, seed);
            int ti = Mathf.Clamp(Mathf.RoundToInt(t), 0, sd.len - 1);
            float exactW = sd.row0Class[ti] == Water ? 1f : 0f, exactR = sd.row0Class[ti] == Rock ? 1f : 0f;
            float b = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.5f, 9f, depth));
            water = Mathf.Lerp(exactW, Sample(sd.waterFrac, t), b);
            rock = Mathf.Lerp(exactR, Sample(sd.rockFrac, t), b);
        }

        private static void AbsorbSpecks(Ctx cx)
        {
            const int MinSpeck = 10;
            Snapshot snap = cx.snap;
            int dw = snap.DomainW, n = cx.cls.Length, wx = snap.widthX, wz = snap.widthZ;
            var seen = new bool[n];
            var cells = new List<int>();
            var queue = new Queue<int>();
            var around = new int[3];
            for (int start = 0; start < n; start++)
            {
                int sx = start % dw - wx, sz = start / dw - wz;
                if (seen[start] || snap.InMap(sx, sz)) continue;
                byte c = cx.cls[start];
                cells.Clear();
                bool touchesMap = false;
                seen[start] = true;
                queue.Enqueue(start);
                around[0] = around[1] = around[2] = 0;
                while (queue.Count > 0)
                {
                    int a = queue.Dequeue();
                    cells.Add(a);
                    int ax = a % dw - wx, az = a / dw - wz;
                    for (int k = 0; k < 4; k++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[k];
                        int nx = ax + o.x, nz = az + o.z;
                        if (!snap.InDomain(nx, nz)) continue;
                        if (snap.InMap(nx, nz)) { touchesMap = true; continue; }
                        int j = snap.Index(nx, nz);
                        if (cx.cls[j] != c) { if (cx.cls[j] < 3) around[cx.cls[j]]++; continue; }
                        if (seen[j]) continue;
                        seen[j] = true;
                        queue.Enqueue(j);
                    }
                }
                if (touchesMap || cells.Count >= MinSpeck) continue;
                byte to = c;
                int best = 0;
                for (byte k = 0; k < 3; k++) if (k != c && around[k] > best) { best = around[k]; to = k; }
                if (to == c) continue;
                foreach (int a in cells)
                {
                    Side sd = cx.sides[cx.srcSide[a]];
                    int ti = Mathf.Clamp(Mathf.RoundToInt(cx.srcT[a]), 0, sd.len - 1);
                    Surf s = to == Water ? sd.waterBg[ti] : to == Rock ? sd.rockBg[ti] : sd.landBg[ti];
                    if (s.terrain == null || (to == Rock && s.rock == null) ||
                        (to == Water && !cx.water.Supported(s.terrain))) continue;
                    cx.cls[a] = to;
                    snap.terrain[a] = snap.TerrainIndexFor(s.terrain);
                    snap.rock[a] = snap.RockIndexFor(to == Rock ? s.rock : null);
                }
            }
        }

        private static void UnifyIceRockMasses(Ctx cx)
        {
            Snapshot snap = cx.snap;
            if (snap.rockNames.Count < 2) return;
            var rockDefs = new ThingDef[snap.rockNames.Count + 1];
            bool anyIce = false, anyStone = false;
            for (int r = 0; r < snap.rockNames.Count; r++)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(snap.rockNames[r]);
                rockDefs[r + 1] = d;
                if (d == null) continue;
                if (CastsStoneFringe(d)) anyStone = true; else anyIce = true;
            }
            if (!anyIce || !anyStone) return;

            int dw = snap.DomainW, n = snap.rock.Length, wx = snap.widthX, wz = snap.widthZ;
            var seen = new bool[n];
            var cells = new List<int>();
            var queue = new Queue<int>();
            var counts = new int[snap.rockNames.Count + 1];
            for (int start = 0; start < n; start++)
            {
                if (seen[start] || snap.rock[start] == 0) continue;
                int sx = start % dw - wx, sz = start / dw - wz;
                if (snap.InMap(sx, sz)) continue;
                cells.Clear();
                System.Array.Clear(counts, 0, counts.Length);
                bool touchesMap = false;
                int iceN = 0, stoneN = 0;
                seen[start] = true;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int a = queue.Dequeue();
                    cells.Add(a);
                    byte rk = snap.rock[a];
                    counts[rk]++;
                    if (CastsStoneFringe(rockDefs[rk])) stoneN++; else iceN++;
                    int ax = a % dw - wx, az = a / dw - wz;
                    for (int k = 0; k < 4; k++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[k];
                        int nx = ax + o.x, nz = az + o.z;
                        if (!snap.InDomain(nx, nz)) continue;
                        if (snap.InMap(nx, nz)) { touchesMap = true; continue; }
                        int j = snap.Index(nx, nz);
                        if (snap.rock[j] == 0 || seen[j]) continue;
                        seen[j] = true;
                        queue.Enqueue(j);
                    }
                }
                if (touchesMap || iceN == 0 || stoneN == 0) continue;
                bool wantStone = stoneN >= iceN;
                byte bestRk = 0; int bestC = -1;
                for (int r = 1; r < counts.Length; r++)
                {
                    if (counts[r] <= bestC || rockDefs[r] == null) continue;
                    if (CastsStoneFringe(rockDefs[r]) != wantStone) continue;
                    bestC = counts[r]; bestRk = (byte)r;
                }
                if (bestRk == 0) continue;
                TerrainDef under = rockDefs[bestRk].building?.naturalTerrain ?? rockDefs[bestRk].building?.leaveTerrain;
                ushort underIdx = under != null ? snap.TerrainIndexFor(under) : ushort.MaxValue;
                foreach (int a in cells)
                {
                    if (CastsStoneFringe(rockDefs[snap.rock[a]]) == wantStone) continue;
                    snap.rock[a] = bestRk;
                    if (underIdx != ushort.MaxValue) snap.terrain[a] = underIdx;
                }
            }
        }


        private static bool IsNonRoughRockTerrain(TerrainDef t) => t == null || t.IsIce || t.fertility > 0f;

        public static HashSet<TerrainDef> RoughStone()
        {
            var set = new HashSet<TerrainDef>();
            foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (d.building == null || !d.building.isNaturalRock) continue;
                if (!IsNonRoughRockTerrain(d.building.naturalTerrain)) set.Add(d.building.naturalTerrain);
                if (!IsNonRoughRockTerrain(d.building.leaveTerrain)) set.Add(d.building.leaveTerrain);
            }
            return set;
        }

        private static TerrainDef RoughOf(ThingDef rock)
        {
            if (rock?.building == null || rock.building.isResourceRock) return null;
            TerrainDef t = rock.building.naturalTerrain ?? rock.building.leaveTerrain;
            return IsNonRoughRockTerrain(t) ? null : t;
        }

        private static bool CastsStoneFringe(ThingDef rock) =>
            rock?.building != null && (rock.building.isResourceRock || RoughOf(rock) != null);

        private const int FringeMax = 24, SeamStrip = 8;
        public static int lastFringeGravel;

        private static bool Convertible(TerrainDef t)
        {
            if (t == null || t.IsWater || t.IsRiver || t.temporary || t.designationCategory != null) return false;
            if (t.fertility <= 0f && !t.IsIce) return false;
            if (wetland && WetKind(t) != WetNone) return false;
            if (t.modContentPack == null || !t.modContentPack.IsOfficialMod) return false;
            string n = t.defName;
            return !(n.Contains("Sand") || n.Contains("Gravel") || n.Contains("Beach") || n.Contains("Road") || n.Contains("Bridge") || n.Contains("Mud"));
        }

        private static void StoneFringe(Ctx cx)
        {
            lastFringeGravel = 0;
            Snapshot snap = cx.snap;
            Map map = cx.map;
            Frame fr = cx.fr;
            HashSet<TerrainDef> rough = cx.rough;
            if (rough.Count == 0) return;

            int fw = fr.sizeX, fh = fr.sizeZ;
            var fd = new int[fw * fh];
            var q = new Queue<int>();
            var roughCount = new Dictionary<TerrainDef, int>();
            ThingDef[] frameRock = FrameRock(cx);
            for (int i = 0; i < fd.Length; i++)
            {
                if (frameRock[i] != null && CastsStoneFringe(frameRock[i])) { fd[i] = 0; q.Enqueue(i); }
                else fd[i] = int.MaxValue;
            }
            while (q.Count > 0)
            {
                int i = q.Dequeue(), x = i % fw, z = i / fw, nd = fd[i] + 1;
                if (nd > FringeMax + 1) continue;
                if (x > 0 && fd[i - 1] > nd) { fd[i - 1] = nd; q.Enqueue(i - 1); }
                if (x < fw - 1 && fd[i + 1] > nd) { fd[i + 1] = nd; q.Enqueue(i + 1); }
                if (z > 0 && fd[i - fw] > nd) { fd[i - fw] = nd; q.Enqueue(i - fw); }
                if (z < fh - 1 && fd[i + fw] > nd) { fd[i + fw] = nd; q.Enqueue(i + fw); }
            }
            var tot = new float[FringeMax + 2];
            var hit = new float[FringeMax + 2];
            for (int i = 0; i < fd.Length; i++)
            {
                if (fd[i] == 0 || frameRock[i] != null) continue;
                TerrainDef t = GroundAt(map, fr.Cell(i % fw, i / fw));
                if (t == null || t.IsWater) continue;
                int b = Mathf.Min(fd[i], FringeMax + 1);
                tot[b]++;
                if (rough.Contains(t)) { hit[b]++; roughCount[t] = roughCount.TryGetValue(t) + 1; }
            }
            var chance = new float[FringeMax + 2];
            for (int b = 1; b <= FringeMax + 1; b++)
            {
                float h = hit[b] * 2f, n = tot[b] * 2f;
                if (b > 1) { h += hit[b - 1]; n += tot[b - 1]; }
                if (b <= FringeMax) { h += hit[b + 1]; n += tot[b + 1]; }
                chance[b] = n > 0f ? h / n : 0f;
                if (b > 1) chance[b] = Mathf.Min(chance[b], chance[b - 1]);
            }
            TerrainDef commonRough = null;
            int bestN = 0;
            foreach (var kv in roughCount) if (kv.Value > bestN) { bestN = kv.Value; commonRough = kv.Key; }

            int dw = snap.DomainW, n0 = dw * snap.DomainH, wx = snap.widthX, wz = snap.widthZ;
            var rockDefs = new ThingDef[snap.rockNames.Count + 1];
            for (int r = 0; r < snap.rockNames.Count; r++) rockDefs[r + 1] = DefDatabase<ThingDef>.GetNamedSilentFail(snap.rockNames[r]);
            var dist = new int[n0];
            var type = new TerrainDef[n0];
            bool InField(int x, int z) => !snap.InMap(x, z) || x < SeamStrip || z < SeamStrip || x >= snap.sizeX - SeamStrip || z >= snap.sizeZ - SeamStrip;
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    int i = snap.Index(x, z);
                    dist[i] = int.MaxValue;
                    if (!InField(x, z)) continue;
                    ThingDef rock;
                    if (snap.InMap(x, z)) rock = frameRock[z * fw + x];
                    else rock = snap.rock[i] != 0 ? rockDefs[snap.rock[i]] : null;
                    if (rock == null || !CastsStoneFringe(rock)) continue;
                    dist[i] = 0;
                    type[i] = RoughOf(rock);
                    q.Enqueue(i);
                }
            while (q.Count > 0)
            {
                int i = q.Dequeue(), x = i % dw - wx, z = i / dw - wz, nd = dist[i] + 1;
                if (nd > FringeMax + 1) continue;
                for (int k = 0; k < 4; k++)
                {
                    IntVec3 o = GenAdj.CardinalDirections[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (!snap.InDomain(nx, nz) || !InField(nx, nz)) continue;
                    int j = snap.Index(nx, nz);
                    if (dist[j] <= nd) continue;
                    dist[j] = nd;
                    type[j] = type[i];
                    q.Enqueue(j);
                }
            }

            var cand = new List<int>();
            var noise = new List<float>();
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0, dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
                    if (Mathf.Max(dx, dz) <= 2) continue;
                    int i = snap.Index(x, z);
                    if (cx.cls[i] != Land || snap.feature[i] != 0 || snap.rock[i] != 0) continue;
                    cand.Add(i);
                    noise.Add(Noise.Natural(x * 0.12f, z * 0.12f, cx.seed + 83) * 0.94f + Noise.Hash(x, z, cx.seed + 89) * 0.06f);
                }
            if (cand.Count == 0) return;
            float[] sorted = noise.ToArray();
            System.Array.Sort(sorted);
            var terrainDefs = new Dictionary<ushort, TerrainDef>();
            TerrainDef TerrainAt(int i)
            {
                ushort ti = snap.terrain[i];
                if (!terrainDefs.TryGetValue(ti, out TerrainDef t)) terrainDefs[ti] = t = DefDatabase<TerrainDef>.GetNamedSilentFail(snap.terrainNames[ti]);
                return t;
            }

            var wantMask = new bool[n0];
            var candMask = new bool[n0];
            var pVal = new float[cand.Count];
            for (int c = 0; c < cand.Count; c++)
            {
                int i = cand[c], x = i % dw - wx, z = i / dw - wz;
                int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0, dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
                int depth = Mathf.Max(dx, dz);
                float rank = (float)System.Array.BinarySearch(sorted, noise[c]) / sorted.Length;
                if (rank < 0f) rank = 0f;
                int d = Mathf.Min(dist[i], FringeMax + 1);
                float p = chance[d];
                Side sd = cx.sides[cx.srcSide[i]];
                int t0 = Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, sd.len - 1);
                p = Mathf.Max(p, sd.roughFrac[t0] * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 12f, depth))));
                pVal[c] = p;
                candMask[i] = true;
                wantMask[i] = rank < p && (d <= FringeMax || p >= 0.03f);
            }

            var seenFringe = new bool[n0];
            var fCells = new List<int>();
            var fQueue = new Queue<int>();
            for (int c = 0; c < cand.Count; c++)
            {
                int s = cand[c];
                if (!wantMask[s] || seenFringe[s]) continue;
                fCells.Clear();
                bool anchored = false;
                seenFringe[s] = true;
                fQueue.Enqueue(s);
                while (fQueue.Count > 0)
                {
                    int a = fQueue.Dequeue();
                    fCells.Add(a);
                    if (dist[a] <= 1) anchored = true;
                    int ax = a % dw - wx, az = a / dw - wz;
                    for (int k = 0; k < 4; k++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[k];
                        int nx = ax + o.x, nz = az + o.z;
                        if (!snap.InDomain(nx, nz)) continue;
                        if (snap.InMap(nx, nz)) { anchored = true; continue; }
                        int j = snap.Index(nx, nz);
                        if (!candMask[j])
                        {
                            if (dist[j] == 0 || rough.Contains(TerrainAt(j))) anchored = true;
                            continue;
                        }
                        if (!wantMask[j] || seenFringe[j]) continue;
                        seenFringe[j] = true;
                        fQueue.Enqueue(j);
                    }
                }
                if (!anchored && fCells.Count < 8)
                    foreach (int a in fCells) wantMask[a] = false;
            }

            for (int c = 0; c < cand.Count; c++)
            {
                int i = cand[c];
                int d = Mathf.Min(dist[i], FringeMax + 1);
                Side sd = cx.sides[cx.srcSide[i]];
                int t0 = Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, sd.len - 1);
                bool want = wantMask[i];
                TerrainDef cur = TerrainAt(i);
                bool isRough = rough.Contains(cur);
                TerrainDef to = null;
                if (want)
                {
                    TerrainDef stone = type[i] ?? (isRough ? cur : commonRough);
                    if (!isRough && Convertible(cur)) to = stone;
                    else if (isRough && d <= 6 && type[i] != null && type[i] != cur) to = type[i];
                }
                else if (isRough)
                {
                    to = sd.plainBg[t0].terrain;
                }
                if (to != null && to != cur)
                {
                    if (to.defName == "Gravel") lastFringeGravel++;
                    snap.terrain[i] = snap.TerrainIndexFor(to);
                }
            }
        }

        private static void Rasterize(Ctx cx, Feature f)
        {
            Snapshot snap = cx.snap;
            int maxDepth = (f.side < 2 ? snap.widthZ : snap.widthX) + 2;
            float half = f.width * 0.5f;
            for (int d = 1; d <= maxDepth; d++)
            {
                float meander = (Noise.Fbm(d * 0.035f, 0.5f, f.seed) - 0.5f) * 6f * Mathf.Min(d * 0.45f, 8f + f.width * 0.5f);
                float c = f.center0 - f.slope * d + meander;
                float hw = half * (1f + (Noise.Fbm(d * 0.06f, 3.5f, f.seed + 1) - 0.5f) * Mathf.Min(d * 0.04f, 0.8f));

                if (f.water && d > 2)
                {
                    IntVec2 mid = ExteriorCell(snap, f.side, Mathf.RoundToInt(c), d);
                    if (snap.IsExterior(mid.x, mid.z) && cx.cls[snap.Index(mid.x, mid.z)] == Water) break;
                }
                int a = Mathf.FloorToInt(c - hw), b = Mathf.CeilToInt(c + hw);
                for (int t = a; t < b; t++)
                {
                    IntVec2 cell = ExteriorCell(snap, f.side, t, d);
                    if (!snap.IsExterior(cell.x, cell.z)) continue;
                    int i = snap.Index(cell.x, cell.z);
                    if (f.water && cx.cls[i] == Water) continue;
                    float u = (t + 0.5f - (c - hw)) / (2f * hw);
                    int p = Mathf.Clamp(Mathf.FloorToInt(u * f.profile.Length), 0, f.profile.Length - 1);
                    Surf s = f.profile[p];
                    if (s.terrain.IsWater && !cx.water.Supported(s.terrain)) continue;
                    snap.terrain[i] = snap.TerrainIndexFor(s.terrain);
                    snap.rock[i] = 0;
                    snap.feature[i] = 1;
                    cx.cls[i] = FeatureCls;
                    if (f.water && s.terrain.IsWater && f.flow.sqrMagnitude > 0.0001f)
                    {
                        Vector2 n = f.flow.normalized;
                        snap.flowX[i] = (sbyte)Mathf.RoundToInt(n.x * 127f);
                        snap.flowZ[i] = (sbyte)Mathf.RoundToInt(n.y * 127f);
                    }
                }
            }
        }


        private const int Segment = 16;

        private static void BuildStoneModel(Ctx cx)
        {
            Map map = cx.map;
            Frame fr = cx.fr;
            List<ThingDef> stones = cx.stones;
            int StoneIndex(ThingDef chunk)
            {
                if (chunk == null || !IsStoneChunk(chunk)) return -1;
                int i = stones.IndexOf(chunk);
                if (i < 0) { stones.Add(chunk); i = stones.Count - 1; }
                return i;
            }
            ThingDef ChunkOfRock(ThingDef rock) => rock?.building?.mineableThing;
            void AddMix(List<float> mix, int i, float w)
            {
                if (i < 0) return;
                while (mix.Count <= i) mix.Add(0f);
                mix[i] += w;
            }

            int frameChunks = 0, frameLand = 0;
            var frameMix = new List<float>();
            foreach (Thing th in map.listerThings.ThingsInGroup(ThingRequestGroup.Chunk))
            {
                if (!th.Spawned || !IsStoneChunk(th.def)) continue;
                IntVec3 p = th.Position;
                if (!fr.Contains(p.x, p.z - fr.originZ)) continue;
                if (pristinePriors && p.GetSlotGroup(map) != null) continue;
                frameChunks++;
                AddMix(frameMix, StoneIndex(th.def), 1f);
            }
            for (int z = 0; z < fr.sizeZ; z += 3)
            {
                for (int x = (z / 3) % 3; x < fr.sizeX; x += 3)
                {
                    IntVec3 c = fr.Cell(x, z);
                    Building ed = c.GetEdifice(map);
                    if (ed != null && ed.def.building != null && ed.def.building.isNaturalRock)
                    {
                        AddMix(frameMix, StoneIndex(ChunkOfRock(ed.def)), 0.05f);
                        continue;
                    }
                    if (!GroundAt(map, c).IsWater) frameLand++;
                }
            }
            float frameDensity = frameLand > 0 ? frameChunks / (frameLand * 9f) : 0f;
            if (map.TileInfo != null)
                foreach (ThingDef rock in Find.World.NaturalRockTypesIn(map.Tile))
                    AddMix(frameMix, StoneIndex(ChunkOfRock(rock)), 0.5f);
            bool chunkPriorActive = false;
            if (pristinePriors && map.TileInfo != null && stones.Count > 0)
            {
                float hillPrior = map.TileInfo.hilliness switch
                {
                    Hilliness.Flat => 0.0075f,
                    Hilliness.SmallHills => 0.0110f,
                    Hilliness.LargeHills => 0.0140f,
                    Hilliness.Mountainous => 0.0170f,
                    Hilliness.Impassable => 0.0170f,
                    _ => 0f
                };
                if (hillPrior > 0f && frameDensity < 0.35f * hillPrior)
                {
                    frameDensity = Mathf.Lerp(frameDensity, 0.65f * hillPrior, 1f - frameDensity / (0.35f * hillPrior));
                    chunkPriorActive = true;
                }
            }
            float frameTotal = 0f;
            foreach (float v in frameMix) frameTotal += v;

            const float Prior = 600f;
            const int Win = 32;
            foreach (Side sd in cx.sides)
            {
                var chunksAt = new int[sd.len];
                var landAt = new int[sd.len];
                var segMix = new List<float>[(sd.len + Segment - 1) / Segment];
                for (int s = 0; s < segMix.Length; s++) segMix[s] = new List<float>();
                for (int t = 0; t < sd.len; t++)
                {
                    for (int k = 0; k < Band; k++)
                    {
                        Surf s = sd.band[t, k];
                        if (s.rock != null)
                        {
                            AddMix(segMix[t / Segment], StoneIndex(ChunkOfRock(s.rock)), 0.15f);
                            continue;
                        }
                        if (!s.terrain.IsWater) landAt[t]++;
                        IntVec3 bc = BandCell(fr, sd.id, t, k);
                        if (pristinePriors && bc.GetSlotGroup(map) != null) continue;
                        foreach (Thing th in map.thingGrid.ThingsListAtFast(bc))
                        {
                            if (!IsStoneChunk(th.def)) continue;
                            chunksAt[t]++;
                            AddMix(segMix[t / Segment], StoneIndex(th.def), 3f);
                        }
                    }
                }
                sd.chunkDensity = new float[sd.len];
                for (int t = 0; t < sd.len; t++)
                {
                    float c = 0f, l = 0f;
                    for (int i = -Win; i <= Win; i++)
                    {
                        int u = t + i;
                        if (u < 0 || u >= sd.len) continue;
                        c += chunksAt[u];
                        l += landAt[u];
                    }
                    float d = (c + Prior * frameDensity) / (l + Prior);
                    sd.chunkDensity[t] = chunkPriorActive ? Mathf.Max(d, frameDensity) : d;
                }
                sd.stoneWeights = new float[segMix.Length][];
                for (int s = 0; s < segMix.Length; s++)
                {
                    var w = new float[stones.Count];
                    for (int d = -2; d <= 2; d++)
                    {
                        int q = s + d;
                        if (q < 0 || q >= segMix.Length) continue;
                        float f = d == 0 ? 1f : Mathf.Abs(d) == 1 ? 0.6f : 0.3f;
                        for (int i = 0; i < segMix[q].Count; i++) w[i] += segMix[q][i] * f;
                    }
                    for (int i = 0; i < frameMix.Count && frameTotal > 0f; i++) w[i] += 2f * frameMix[i] / frameTotal;
                    sd.stoneWeights[s] = w;
                }
            }
            foreach (Side sd in cx.sides)
                for (int s = 0; s < sd.stoneWeights.Length; s++)
                    if (sd.stoneWeights[s].Length < stones.Count) System.Array.Resize(ref sd.stoneWeights[s], stones.Count);
        }

        private struct Rng
        {
            private ulong s;
            public Rng(uint seed) { s = seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL; }
            public uint Next()
            {
                s ^= s >> 12; s ^= s << 25; s ^= s >> 27;
                return (uint)((s * 0x2545F4914F6CDD1DUL) >> 32);
            }
            public int Range(int min, int maxExclusive) => min + (int)(Next() % (uint)(maxExclusive - min));
            public float Value => (Next() & 0xFFFFFF) / 16777216f;
        }

        private static bool StoneCell(Ctx cx, int x, int z)
        {
            Snapshot snap = cx.snap;
            if (!snap.IsExterior(x, z)) return false;
            int i = snap.Index(x, z);
            if (cx.cls[i] != Land || cx.occ[i] != 0) return false;
            TerrainDef t = snap.terrainDefs[snap.terrain[i]];
            return t != null && !t.IsWater && t.passability != Traversability.Impassable;
        }

        private static void PlaceStones(Ctx cx)
        {
            Snapshot snap = cx.snap;
            if (cx.stones.Count == 0) return;
            ReGrowthBoulders rg = Integrations.Boulders;
            int n = cx.cls.Length;
            cx.chunkDecoAt = new int[n];
            for (int i = 0; i < n; i++) cx.chunkDecoAt[i] = -1;

            var rockDist = new byte[n];
            var rockOf = new ThingDef[n];
            var queue = new Queue<int>();
            int dw = snap.DomainW, wx = snap.widthX, wz = snap.widthZ;
            for (int i = 0; i < n; i++)
            {
                rockDist[i] = 255;
                if (snap.rock[i] == 0) continue;
                int x = i % dw - wx, z = i / dw - wz;
                if (snap.InMap(x, z)) continue;
                rockDist[i] = 0;
                rockOf[i] = snap.rockDefs[snap.rock[i] - 1];
                queue.Enqueue(i);
            }
            while (queue.Count > 0)
            {
                int a = queue.Dequeue();
                if (rockDist[a] >= 6) continue;
                int ax = a % dw - wx, az = a / dw - wz;
                for (int k = 0; k < 4; k++)
                {
                    IntVec3 o = GenAdj.CardinalDirections[k];
                    if (!snap.IsExterior(ax + o.x, az + o.z)) continue;
                    int j = snap.Index(ax + o.x, az + o.z);
                    if (rockDist[j] <= rockDist[a] + 1) continue;
                    rockDist[j] = (byte)(rockDist[a] + 1);
                    rockOf[j] = rockOf[a];
                    queue.Enqueue(j);
                }
            }

            float perSite = rg != null ? 10.5f + 7f / 12f * 15f : 10.5f;
            int seed = cx.seed ^ 0x51ed270b;
            for (int z = -wz; z < snap.sizeZ + wz; z++)
            {
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (!StoneCell(cx, x, z)) continue;
                    int i = snap.Index(x, z);
                    Side sd = cx.sides[cx.srcSide[i]];
                    int t = Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, sd.len - 1);
                    float p = sd.chunkDensity[t] / perSite;
                    p *= 0.35f + 1.3f * Noise.Fbm(x * 0.05f, z * 0.05f, seed + 1);
                    p *= rockDist[i] <= 4 ? 1.7f : 0.75f;
                    if (Noise.Hash(x, z, seed) >= p) continue;

                    var rng = new Rng(Noise.HashU(x, z, seed + 2));
                    ThingDef nearChunk = rockDist[i] <= 6 ? rockOf[i]?.building?.mineableThing : null;
                    ThingDef stone = PickStone(cx, sd, t, nearChunk, ref rng);
                    if (stone == null) continue;
                    Formation(cx, x, z, stone, ref rng, rg);
                }
            }
        }

        private static ThingDef PickStone(Ctx cx, Side sd, int t, ThingDef nearRockChunk, ref Rng rng)
        {
            float[] w = sd.stoneWeights[Mathf.Clamp(t / Segment, 0, sd.stoneWeights.Length - 1)];
            float total = 0f;
            for (int i = 0; i < w.Length; i++) total += w[i];
            int near = nearRockChunk != null ? cx.stones.IndexOf(nearRockChunk) : -1;
            float nearW = near >= 0 ? total * 1.5f + 1f : 0f;
            if (total + nearW <= 0f) return null;
            float r = rng.Value * (total + nearW);
            if (r < nearW) return cx.stones[near];
            r -= nearW;
            for (int i = 0; i < w.Length; i++)
            {
                if (r < w[i]) return cx.stones[i];
                r -= w[i];
            }
            return null;
        }

        private static readonly IntVec3[] MediumOffsets =
        {
            new IntVec3(2, 0, 0), new IntVec3(-2, 0, 0), new IntVec3(0, 0, 2), new IntVec3(0, 0, -2),
            new IntVec3(2, 0, 2), new IntVec3(-2, 0, 2), new IntVec3(2, 0, -2), new IntVec3(-2, 0, -2),
        };

        private static void Formation(Ctx cx, int x0, int z0, ThingDef stone, ref Rng rng, ReGrowthBoulders rg)
        {
            int want = rng.Range(5, 17);
            var placed = new List<IntVec2>();
            int px = x0, pz = z0;
            for (int attempt = 0; attempt < want * 6 && placed.Count < want; attempt++)
            {
                if (placed.Count > 0)
                {
                    IntVec2 from = rng.Range(0, 3) == 0 ? placed[rng.Range(0, placed.Count)] : placed[placed.Count - 1];
                    IntVec3 o = GenAdj.AdjacentCells[rng.Range(0, 8)];
                    px = from.x + o.x;
                    pz = from.z + o.z;
                }
                if (!StoneCell(cx, px, pz)) continue;
                AddChunk(cx, px, pz, stone, ref rng);
                placed.Add(new IntVec2(px, pz));
            }
            if (rg == null || placed.Count < 10) return;

            float mx = 0f, mz = 0f;
            foreach (IntVec2 p in placed) { mx += p.x; mz += p.z; }
            int ccx = Mathf.RoundToInt(mx / placed.Count) + rng.Range(-2, 3);
            int ccz = Mathf.RoundToInt(mz / placed.Count) + rng.Range(-2, 3);
            bool any = false;
            if (rg.largeFor.TryGetValue(stone, out ThingDef large) && TryBoulder(cx, large, ccx - 1, ccz - 1, ref rng)) any = true;
            if (rg.mediumFor.TryGetValue(stone, out ThingDef medium))
            {
                int count = rng.Range(1, 4), done = 0;
                var order = new int[MediumOffsets.Length];
                for (int i = 0; i < order.Length; i++) order[i] = i;
                for (int i = order.Length - 1; i > 0; i--) { int j = rng.Range(0, i + 1); (order[i], order[j]) = (order[j], order[i]); }
                for (int i = 0; i < order.Length && done < count; i++)
                {
                    IntVec3 o = MediumOffsets[order[i]];
                    int ax = ccx + (o.x > 0 ? 2 : o.x < 0 ? -3 : -1 + rng.Range(0, 2));
                    int az = ccz + (o.z > 0 ? 2 : o.z < 0 ? -3 : -1 + rng.Range(0, 2));
                    if (TryBoulder(cx, medium, ax, az, ref rng)) { done++; any = true; }
                }
            }
            if (!any) return;
            int extra = rng.Range(10, 21);
            for (int attempt = 0; attempt < 80 && extra > 0; attempt++)
            {
                int ex = ccx + rng.Range(-6, 7), ez = ccz + rng.Range(-6, 7);
                if ((ex - ccx) * (ex - ccx) + (ez - ccz) * (ez - ccz) > 36) continue;
                if (!StoneCell(cx, ex, ez)) continue;
                AddChunk(cx, ex, ez, stone, ref rng);
                extra--;
            }
        }

        private static void AddChunk(Ctx cx, int x, int z, ThingDef stone, ref Rng rng)
        {
            Snapshot snap = cx.snap;
            int i = snap.Index(x, z);
            uint h = rng.Next();
            cx.occ[i] = 1;
            cx.chunkDecoAt[i] = snap.decos.Count;
            snap.decos.Add(new Deco
            {
                def = snap.ThingIndexFor(stone),
                x = x + 0.5f,
                z = z + 0.5f,
                growth = 1f,
                variant = (byte)(h >> 8),
                flags = (byte)((h & 1) != 0 ? Deco.FlagFlip : 0),
                color = stone.graphicData != null ? (Color32)stone.graphicData.color : new Color32(255, 255, 255, 255),
                seed = (ushort)(h >> 16),
            });
        }

        private static bool TryBoulder(Ctx cx, ThingDef def, int minX, int minZ, ref Rng rng)
        {
            Snapshot snap = cx.snap;
            int sx = def.size.x, sz = def.size.z;
            for (int z = minZ; z < minZ + sz; z++)
            {
                for (int x = minX; x < minX + sx; x++)
                {
                    if (!snap.IsExterior(x, z)) return false;
                    int i = snap.Index(x, z);
                    if (cx.occ[i] >= 2 || cx.cls[i] != Land) return false;
                    TerrainDef t = snap.terrainDefs[snap.terrain[i]];
                    if (t == null || t.IsWater || t.passability == Traversability.Impassable) return false;
                }
            }
            for (int z = minZ; z < minZ + sz; z++)
            {
                for (int x = minX; x < minX + sx; x++)
                {
                    int i = snap.Index(x, z);
                    if (cx.chunkDecoAt[i] >= 0)
                    {
                        Deco d = snap.decos[cx.chunkDecoAt[i]];
                        d.def = ushort.MaxValue;
                        snap.decos[cx.chunkDecoAt[i]] = d;
                        cx.chunkDecoAt[i] = -1;
                    }
                    cx.occ[i] = 2;
                }
            }
            uint h = rng.Next();
            snap.decos.Add(new Deco
            {
                def = snap.ThingIndexFor(def),
                x = minX + sx * 0.5f,
                z = minZ + sz * 0.5f,
                growth = 1f,
                variant = (byte)(h >> 8),
                flags = 0,
                color = def.graphicData != null ? (Color32)def.graphicData.color : new Color32(255, 255, 255, 255),
                seed = (ushort)(h >> 16),
            });
            return true;
        }

    }
}
