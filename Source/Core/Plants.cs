using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        private const int ShoreMax = 4;

        private class Habitat
        {
            public readonly Dictionary<long, int> cells = new Dictionary<long, int>();
            public readonly Dictionary<long, Dictionary<ThingDef, int>> plants = new Dictionary<long, Dictionary<ThingDef, int>>();
            public readonly Dictionary<ThingDef, float> growthSum = new Dictionary<ThingDef, float>();
            public readonly Dictionary<ThingDef, int> growthN = new Dictionary<ThingDef, int>();
            public static long Key(TerrainDef t, int shore) => ((long)t.index << 4) | (long)shore;
            public float MeanGrowth(ThingDef d) => growthN.TryGetValue(d, out int n) && n > 0 ? growthSum[d] / n : 0.8f;
        }

        public static bool IsHabitat(TerrainDef t) => t != null && (t.IsWater || WetKind(t) != WetNone);

        public static bool landHabitat = true;
        private const int LandMinCells = 40;

        private sealed class LandHabitat
        {
            public readonly Dictionary<long, int> cells = new Dictionary<long, int>();
            public readonly Dictionary<long, Dictionary<ThingDef, int>> plants = new Dictionary<long, Dictionary<ThingDef, int>>();
            public int landCells, landPlants;
            public bool localBiome;
            public BiomeDef biome;
            public WildPlantSpawner spawner;
            public HashSet<TerrainDef> exclude;
            public static long Key(TerrainDef t, int b) => ((long)t.index << 4) | (long)b;
            public readonly Dictionary<long, (List<KeyValuePair<ThingDef, float>> mix, float dens, bool ok)> cache = new Dictionary<long, (List<KeyValuePair<ThingDef, float>>, float, bool)>();

            public (List<KeyValuePair<ThingDef, float>> mix, float dens, bool ok) For(TerrainDef t, int b)
            {
                long key = Key(t, b);
                if (cache.TryGetValue(key, out var r)) return r;
                int c = cells.TryGetValue(key), p = 0;
                var acc = new Dictionary<ThingDef, int>();
                void Take(long k)
                {
                    if (plants.TryGetValue(k, out var m)) foreach (var kv in m) { acc[kv.Key] = acc.TryGetValue(kv.Key) + kv.Value; p += kv.Value; }
                }
                if (c >= LandMinCells) Take(key);
                else
                {
                    c = 0;
                    for (int bb = 0; bb < ShoreBuckets; bb++) { c += cells.TryGetValue(Key(t, bb)); Take(Key(t, bb)); }
                }
                if (localBiome && c == 0)
                {
                    if (exclude == null) { c = landCells; foreach (var entry in plants) Take(entry.Key); }
                    else
                        foreach (var entry in cells)
                        {
                            bool skip = false;
                            foreach (TerrainDef et in exclude) if (et.index == (int)(entry.Key >> 4)) { skip = true; break; }
                            if (skip) continue;
                            c += entry.Value;
                            Take(entry.Key);
                        }
                }
                var species = new Dictionary<ThingDef, int>();
                for (int bb = 0; bb < ShoreBuckets; bb++)
                    if (plants.TryGetValue(Key(t, bb), out var m)) foreach (var kv in m) species[kv.Key] = species.TryGetValue(kv.Key) + kv.Value;
                if (species.Count == 0) species = acc;
                var mix = new List<KeyValuePair<ThingDef, float>>();
                foreach (var kv in species) if (CanGrowOn(kv.Key, t)) mix.Add(new KeyValuePair<ThingDef, float>(kv.Key, kv.Value));
                float dens = c > 0 ? p / (float)c : 0f;
                bool ok = localBiome || c >= LandMinCells;
                if (pristinePriors && biome != null && !IsHabitat(t))
                    ApplyBiomePlantPrior(t, c, ref mix, ref dens, ref ok);
                mix.Sort((a, b2) => a.Key.shortHash.CompareTo(b2.Key.shortHash));
                r = (mix, dens, ok);
                cache[key] = r;
                return r;
            }

            private void ApplyBiomePlantPrior(TerrainDef t, int sampleCells, ref List<KeyValuePair<ThingDef, float>> mix, ref float dens, ref bool ok)
            {
                var bMix = new List<KeyValuePair<ThingDef, float>>();
                float bTotal = 0f, bTree = 0f;
                bool anyIgnoreFert = false;
                foreach (ThingDef pd in biome.AllWildPlants)
                {
                    if (pd?.plant == null || Special(pd) || !CanGrowOn(pd, t)) continue;
                    float w = localBiome || spawner == null ? biome.CommonalityOfPlant(pd) : spawner.GetCommonalityPctOfPlant(pd);
                    if (w <= 0f) continue;
                    bMix.Add(new KeyValuePair<ThingDef, float>(pd, w));
                    bTotal += w;
                    if (pd.plant.IsTree) bTree += w;
                    if (pd.plant.completelyIgnoreFertility) anyIgnoreFert = true;
                }
                if (bTotal <= 0f) return;

                float expectedDens = t.fertility <= 0.01f
                    ? (anyIgnoreFert ? Mathf.Clamp(0.15f * biome.plantDensity, 0f, 0.25f) : 0f)
                    : Mathf.Clamp(biome.plantDensity * Mathf.Min(t.fertility, 1.3f) * 0.85f, 0f, 0.85f);

                float lowSample = Mathf.Clamp01(1f - sampleCells / 60f);
                float lowCover = expectedDens > 0.05f && dens < 0.40f * expectedDens
                    ? Mathf.Clamp01(1f - dens / (0.40f * expectedDens))
                    : 0f;
                float restore = Mathf.Max(lowSample, lowCover);

                if (restore > 0f)
                {
                    if (expectedDens > 0f) dens = Mathf.Max(dens, Mathf.Lerp(dens, 0.72f * expectedDens, restore));
                    var merged = new Dictionary<ThingDef, float>();
                    float obsTotal = 0f;
                    foreach (var kv in mix) obsTotal += kv.Value;
                    if (obsTotal > 0f)
                        foreach (var kv in mix) merged[kv.Key] = (kv.Value / obsTotal) * (1f - restore);
                    float bWeight = obsTotal > 0f ? restore : 1f;
                    foreach (var kv in bMix)
                        merged[kv.Key] = merged.TryGetValue(kv.Key) + (kv.Value / bTotal) * bWeight;
                    mix = new List<KeyValuePair<ThingDef, float>>(merged);
                    ok = mix.Count > 0;
                    return;
                }

                float bTreeShare = bTree / bTotal;
                if (t.fertility >= 0.5f && bTreeShare >= 0.15f && mix.Count > 0)
                {
                    float obsTotal = 0f, obsTree = 0f;
                    foreach (var kv in mix) { obsTotal += kv.Value; if (kv.Key.plant.IsTree) obsTree += kv.Value; }
                    float obsTreeShare = obsTotal > 0f ? obsTree / obsTotal : 0f;
                    if (obsTotal > 0f && obsTreeShare < 0.25f * bTreeShare)
                    {
                        float targetTreeShare = 0.65f * bTreeShare;
                        float addTotal = obsTotal * (targetTreeShare - obsTreeShare) / Mathf.Max(0.1f, 1f - targetTreeShare);
                        var merged = new Dictionary<ThingDef, float>();
                        foreach (var kv in mix) merged[kv.Key] = kv.Value;
                        foreach (var kv in bMix)
                            if (kv.Key.plant.IsTree)
                                merged[kv.Key] = merged.TryGetValue(kv.Key) + addTotal * (kv.Value / bTree);
                        mix = new List<KeyValuePair<ThingDef, float>>(merged);
                    }
                }
            }
        }

        private const int ShoreBuckets = 5;
        private static int ShoreBucket(float d) => d <= 1.5f ? 0 : d <= 2.5f ? 1 : d <= 4.5f ? 2 : d <= 8.5f ? 3 : 4;

        private static LandHabitat BuildLandHabitat(Ctx cx, float[] frameShore, BiomeDef biome = null)
        {
            Map map = cx.map;
            Frame fr = cx.fr;
            int fw = fr.sizeX;
            var hab = new LandHabitat { localBiome = biome != null, biome = biome ?? map.Biome, spawner = map.wildPlantSpawner };
            for (int i = 0; i < frameShore.Length; i++)
            {
                if (biome != null && cx.biomes.AtIndex(i) != biome) continue;
                IntVec3 c = fr.Cell(i % fw, i / fw);
                TerrainDef t = cx.water.frame[i];
                if (t == null || IsHabitat(t) || t.designationCategory != null) continue;
                if (pristinePriors)
                {
                    if (IsPlayerOccupiedGround(map, c)) continue;
                }
                else
                {
                    if (c.GetEdifice(map) != null) continue;
                }
                Plant p = c.GetPlant(map);
                if (p != null && p.sown) continue;
                long key = LandHabitat.Key(t, ShoreBucket(frameShore[i]));
                hab.cells[key] = hab.cells.TryGetValue(key) + 1;
                hab.landCells++;
                if (p == null || p.def.plant == null || Special(p.def)) continue;
                hab.landPlants++;
                if (!hab.plants.TryGetValue(key, out var mix)) hab.plants[key] = mix = new Dictionary<ThingDef, int>();
                mix[p.def] = mix.TryGetValue(p.def) + 1;
            }
            return hab;
        }

        public static bool coverByTerrain = true;

        private static float[] LocalCover(Ctx cx, Side sd, LandHabitat hab, float[] frameShore, BiomeDef biome = null)
        {
            int len = sd.len;
            var pl = new float[len];
            var land = new float[len];
            var expect = new float[len];
            for (int t = 0; t < len; t++)
                for (int k = 0; k < Band; k++)
                {
                    if (biome != null && EdgeBiome(cx, sd, t, k) != biome) continue;
                    Surf s = sd.band[t, k];
                    if (s.rock != null || s.terrain == null || IsHabitat(s.terrain) || sd.featureCell[t, k]) continue;
                    IntVec3 c = BandCell(cx.fr, sd.id, t, k);
                    if (pristinePriors && IsPlayerOccupiedGround(cx.map, c)) continue;
                    land[t]++;
                    if (sd.plants[t, k] != null) pl[t]++;
                    if (coverByTerrain)
                    {
                        float sh = frameShore[(c.z - cx.fr.originZ) * cx.fr.sizeX + c.x];
                        expect[t] += hab.For(s.terrain, ShoreBucket(sh)).dens;
                    }
                }
            float mapDens = hab.landCells > 0 ? hab.landPlants / (float)hab.landCells : 0f;
            var res = new float[len];
            for (int t = 0; t < len; t++)
            {
                float a = 0f, b = 0f, e = 0f;
                for (int o = -12; o <= 12; o++) { int u = Reflect(t + o, len); a += pl[u]; b += land[u]; e += expect[u]; }
                if (!coverByTerrain) { res[t] = mapDens <= 0f || b < 8f ? 1f : Mathf.Clamp((a + 4f * mapDens) / (b + 4f) / mapDens, 0.3f, 2.5f); continue; }
                float mean = b > 0f ? e / b : 0f;
                res[t] = b < 8f || mean <= 0f ? 1f : Mathf.Clamp((a + 4f * mean) / (e + 4f * mean), 0.3f, 2.5f);
            }
            return res;
        }

        public static bool Special(ThingDef def) => def?.plant != null && def.plant.treeCategory == TreeCategory.Super;

        public static bool CanGrowOn(ThingDef def, TerrainDef t)
        {
            PlantProperties pp = def?.plant;
            if (pp == null || t == null) return false;
            if (!pp.completelyIgnoreFertility && t.fertility < pp.fertilityMin) return false;
            if (pp.WildTerrainTags.Count > 0 && (t.tags == null || !pp.WildTerrainTags.Overlaps(t.tags))) return false;
            if (pp.terrainBlacklist != null && pp.terrainBlacklist.Contains(t)) return false;
            return true;
        }

        private static Habitat BuildHabitat(Ctx cx, out int[] mapShore, BiomeDef biome = null)
        {
            Map map = cx.map;
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ;
            var hab = new Habitat();
            var terr = new TerrainDef[fw * fh];
            for (int i = 0; i < terr.Length; i++) terr[i] = GroundAt(map, fr.Cell(i % fw, i / fw));
            mapShore = ShoreField(fw, fh, i => terr[i] != null && terr[i].IsWater);
            for (int i = 0; i < terr.Length; i++)
            {
                if (biome != null && cx.biomes.AtIndex(i) != biome) continue;
                TerrainDef t = terr[i];
                IntVec3 c = fr.Cell(i % fw, i / fw);
                Plant p = c.GetPlant(map);
                if (p != null && Special(p.def)) p = null;
                if (p != null && !p.sown && p.def.plant != null)
                {
                    hab.growthSum[p.def] = hab.growthSum.TryGetValue(p.def) + p.Growth;
                    hab.growthN[p.def] = hab.growthN.TryGetValue(p.def) + 1;
                }
                if (!IsHabitat(t)) continue;
                Building ed = c.GetEdifice(map);
                if (ed != null && ed.def.passability == Traversability.Impassable) continue;
                long key = Habitat.Key(t, t.IsWater ? mapShore[i] : 0);
                hab.cells[key] = hab.cells.TryGetValue(key) + 1;
                if (p == null || p.sown || p.def.plant == null) continue;
                if (!hab.plants.TryGetValue(key, out var mix)) hab.plants[key] = mix = new Dictionary<ThingDef, int>();
                mix[p.def] = mix.TryGetValue(p.def) + 1;
            }
            return hab;
        }

        private static int[] ShoreField(int w, int h, System.Func<int, bool> water)
        {
            var d = new int[w * h];
            var q = new Queue<int>();
            for (int i = 0; i < d.Length; i++) { if (water(i)) d[i] = ShoreMax; else { d[i] = 0; q.Enqueue(i); } }
            while (q.Count > 0)
            {
                int i = q.Dequeue(), x = i % w, z = i / w, nd = d[i] + 1;
                if (nd >= ShoreMax) continue;
                if (x > 0 && d[i - 1] > nd) { d[i - 1] = nd; q.Enqueue(i - 1); }
                if (x < w - 1 && d[i + 1] > nd) { d[i + 1] = nd; q.Enqueue(i + 1); }
                if (z > 0 && d[i - w] > nd) { d[i - w] = nd; q.Enqueue(i - w); }
                if (z < h - 1 && d[i + w] > nd) { d[i + w] = nd; q.Enqueue(i + w); }
            }
            return d;
        }

        private static bool HabitatMix(Ctx cx, Habitat hab, TerrainDef t, int shore, List<KeyValuePair<ThingDef, float>> mix, out float density, BiomeDef localBiome = null)
        {
            mix.Clear();
            density = 0f;
            int cells = 0, plants = 0;
            var acc = new Dictionary<ThingDef, int>();
            for (int r = 0; r <= ShoreMax && cells < 20; r++)
            {
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    int s = shore + sgn * r;
                    if (s < 0 || s > ShoreMax || (r == 0 && sgn > 0)) continue;
                    long key = Habitat.Key(t, s);
                    cells += hab.cells.TryGetValue(key);
                    if (hab.plants.TryGetValue(key, out var m))
                        foreach (var kv in m) { acc[kv.Key] = acc.TryGetValue(kv.Key) + kv.Value; plants += kv.Value; }
                }
                if (!t.IsWater) break;
            }
            if (cells >= 20)
            {
                density = plants / (float)cells;
                foreach (var kv in acc) if (CanGrowOn(kv.Key, t)) mix.Add(new KeyValuePair<ThingDef, float>(kv.Key, kv.Value));
                return mix.Count > 0;
            }
            BiomeDef biome = localBiome ?? cx.map.Biome;
            if (biome == null) return false;
            foreach (ThingDef p in biome.AllWildPlants)
            {
                if (p.plant == null || p.plant.WildTerrainTags.Count == 0 || !CanGrowOn(p, t)) continue;
                float c = localBiome == null ? cx.map.wildPlantSpawner.GetCommonalityPctOfPlant(p) : biome.CommonalityOfPlant(p);
                if (c > 0f) mix.Add(new KeyValuePair<ThingDef, float>(p, c));
            }
            if (mix.Count == 0) return false;
            float shoreW = t.IsWater ? Mathf.Clamp01(1f - shore / 4f) : 1f;
            density = 0.5f * 0.1f * biome.plantDensity * shoreW;
            return true;
        }

        private static int[] PlantSource(Side sd)
        {
            if (sd.plantSource != null) return sd.plantSource;
            int len = sd.len;
            var has = new bool[len];
            for (int t = 0; t < len; t++)
                for (int k = 0; k < Band && !has[t]; k++) has[t] = sd.plants[t, k] != null;
            var src = new int[len];
            for (int t = 0; t < len; t++)
            {
                src[t] = t;
                if (has[t] || sd.rockFrac[t] < 0.5f) continue;
                for (int r = 1; r < len; r++)
                {
                    if (t - r >= 0 && has[t - r]) { src[t] = t - r; break; }
                    if (t + r < len && has[t + r]) { src[t] = t + r; break; }
                    if (t - r < 0 && t + r >= len) break;
                }
            }
            return sd.plantSource = src;
        }

        private static BiomeDef EdgeBiome(Ctx cx, Side sd, int t, int k)
        {
            IntVec3 c = BandCell(cx.fr, sd.id, t, k);
            return cx.biomes.At(c.x, c.z - cx.fr.originZ);
        }

        private static void PlacePlants(Ctx cx, float density)
        {
            Snapshot snap = cx.snap;
            Frame fr = cx.fr;
            int wx = snap.widthX, wz = snap.widthZ, seed = snap.seed ^ 0x2c1b3c6d, dw = snap.DomainW;
            Habitat hab = BuildHabitat(cx, out int[] mapShore);
            LandHabitat land = null;
            float[] domShore = null;
            float[][] cover = null;
            if (landHabitat)
            {
                int fwn = fr.sizeX * fr.sizeZ;
                var fwat = new bool[fwn];
                for (int i = 0; i < fwn; i++) fwat[i] = cx.water.frame[i] != null && cx.water.frame[i].IsWater;
                float[] fshore = FieldOps.Distance(fwat, fr.sizeX, fr.sizeZ);
                land = BuildLandHabitat(cx, fshore);
                int nd = snap.DomainW * snap.DomainH;
                var dwat = new bool[nd];
                for (int i = 0; i < nd; i++)
                {
                    int x = i % dw - wx, z = i / dw - wz;
                    dwat[i] = snap.InMap(x, z) ? fwat[z * fr.sizeX + x] : snap.terrainDefs[snap.terrain[i]]?.IsWater == true;
                }
                domShore = FieldOps.Distance(dwat, dw, snap.DomainH);
                cover = new float[4][];
                for (int s = 0; s < 4; s++) cover[s] = LocalCover(cx, cx.sides[s], land, fshore);
                snap.flags |= Snapshot.FlagHabitat;
            }

            int n = snap.DomainW * snap.DomainH;
            int[] shore = ShoreField(dw, snap.DomainH, i =>
            {
                int x = i % dw - wx, z = i / dw - wz;
                if (snap.InMap(x, z)) return mapShore[z * fr.sizeX + x] > 0;
                TerrainDef t = snap.terrainDefs[snap.terrain[i]];
                return t != null && t.IsWater;
            });

            var mix = new List<KeyValuePair<ThingDef, float>>();
            var cache = new Dictionary<long, (List<KeyValuePair<ThingDef, float>> mix, float dens, bool ok)>();
            Dictionary<BiomeDef, Habitat> habitats = null;
            Dictionary<BiomeDef, LandHabitat> lands = null;
            Dictionary<BiomeDef, float[][]> covers = null;
            Dictionary<BiomeDef, Dictionary<long, (List<KeyValuePair<ThingDef, float>> mix, float dens, bool ok)>> caches = null;
            if (cx.biomes != null)
            {
                habitats = new Dictionary<BiomeDef, Habitat>();
                lands = new Dictionary<BiomeDef, LandHabitat>();
                covers = new Dictionary<BiomeDef, float[][]>();
                caches = new Dictionary<BiomeDef, Dictionary<long, (List<KeyValuePair<ThingDef, float>>, float, bool)>>();
                var fwat = new bool[fr.sizeX * fr.sizeZ];
                for (int i = 0; i < fwat.Length; i++) fwat[i] = cx.water.frame[i]?.IsWater == true;
                float[] frameShore = FieldOps.Distance(fwat, fr.sizeX, fr.sizeZ);
                foreach (BiomeDef b in cx.biomes.biomes)
                {
                    habitats[b] = BuildHabitat(cx, out _, b);
                    caches[b] = new Dictionary<long, (List<KeyValuePair<ThingDef, float>>, float, bool)>();
                    if (land != null)
                    {
                        lands[b] = BuildLandHabitat(cx, frameShore, b);
                        lands[b].exclude = cx.confinedBank;
                        var localCover = new float[4][];
                        for (int side = 0; side < 4; side++) localCover[side] = LocalCover(cx, cx.sides[side], lands[b], frameShore, b);
                        covers[b] = localCover;
                    }
                }
            }
            for (int z = -wz; z < snap.sizeZ + wz; z++)
            {
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (cx.occ[i] != 0 || snap.rock[i] != 0 || cx.cls[i] == Rock) continue;
                    TerrainDef terr = snap.terrainDefs[snap.terrain[i]];
                    if (terr == null) continue;

                    BiomeDef biome = cx.biomes?.At(x, z);
                    Habitat cellHab = biome == null ? hab : habitats[biome];
                    LandHabitat cellLand = biome == null ? land : (land == null ? null : lands[biome]);
                    float[][] cellCover = biome == null ? cover : (land == null ? null : covers[biome]);
                    var cellCache = biome == null ? cache : caches[biome];
                    Side sd = cx.sides[cx.srcSide[i]];
                    uint h = Noise.HashU(x, z, seed);
                    int k = (int)(h % Band);
                    int dt = (int)((h >> 8) % 9) - 4;
                    int t0 = Mathf.RoundToInt(cx.srcT[i]);
                    if (cx.mtn != null) t0 = PlantSource(sd)[Mathf.Clamp(t0, 0, sd.len - 1)];
                    int t = Reflect(t0 + dt, sd.len);

                    float depth = Mathf.Max(x < 0 ? -x : x - snap.sizeX + 1, z < 0 ? -z : z - snap.sizeZ + 1);
                    float keep = density;
                    if (depth > snap.BaseWidth * 0.35f)
                        keep *= Mathf.Lerp(1f, 0.45f + 1.1f * Noise.Fbm(x * 0.035f, z * 0.035f, seed + 9), Mathf.InverseLerp(snap.BaseWidth * 0.35f, snap.BaseWidth * 0.6f, depth));
                    float roll = Noise.Hash(x, z, seed + 3);

                    ThingDef def = null;
                    float growth = 0f;
                    if (!IsHabitat(terr) && cellLand != null && cx.cls[i] == Land && cellLand.For(terr, ShoreBucket(domShore[i])).ok)
                    {
                        var lm = cellLand.For(terr, ShoreBucket(domShore[i]));
                        float local = Mathf.Lerp(cellCover[cx.srcSide[i]][Mathf.Clamp(t0, 0, sd.len - 1)], 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 30f, depth)));
                        float clump = 0.3f + 1.4f * Noise.Fbm(x * 0.09f, z * 0.09f, seed + 23);
                        if (cx.probe != null) ProbePlant(cx, x, z, "land", biome, terr, lm.dens, local, clump, keep * lm.dens * local * clump, lm.mix.Count > 0 && roll < keep * lm.dens * local * clump, null);
                        if (lm.mix.Count == 0 || roll >= keep * lm.dens * local * clump) continue;
                        for (int a = 0; a < 4 && def == null; a++)
                        {
                            uint h2 = Noise.HashU(x, z, seed + 60 + a);
                            Plant p = sd.plants[Reflect(t0 + (int)((h2 >> 8) % 13) - 6, sd.len), (int)(h2 % Band)];
                            if (p == null || !CanGrowOn(p.def, terr)) continue;
                            foreach (var kv in lm.mix) if (kv.Key == p.def) { def = p.def; growth = p.Growth; break; }
                        }
                        if (def == null)
                        {
                            float total = 0f;
                            foreach (var kv in lm.mix) total += kv.Value;
                            float r = Noise.Hash(x, z, seed + 7) * total;
                            foreach (var kv in lm.mix)
                            {
                                def = kv.Key;
                                if (r < kv.Value) break;
                                r -= kv.Value;
                            }
                            growth = cellHab.MeanGrowth(def);
                        }
                    }
                    else if (!IsHabitat(terr))
                    {
                        if (cx.cls[i] != Land) continue;
                        Plant p = sd.plants[t, k];
                        if (biome != null && EdgeBiome(cx, sd, t, k) != biome) continue;
                        if (cx.probe != null) ProbePlant(cx, x, z, "copy", biome, terr, p == null ? 0f : 1f, 1f, 1f, keep, p != null && roll < keep, p?.def);
                        if (p == null || roll >= keep || Special(p.def) || !CanGrowOn(p.def, terr)) continue;
                        def = p.def;
                        growth = p.Growth;
                    }
                    else
                    {
                        int sh = terr.IsWater ? shore[i] : 0;
                        long key = Habitat.Key(terr, sh);
                        if (!cellCache.TryGetValue(key, out var hm))
                        {
                            var m = new List<KeyValuePair<ThingDef, float>>();
                            bool ok = HabitatMix(cx, cellHab, terr, sh, m, out float dens, biome);
                            cellCache[key] = hm = (m, dens, ok);
                        }
                        if (!hm.ok) continue;
                        float clump = 0.35f + 1.3f * Noise.Fbm(x * 0.11f, z * 0.11f, seed + 17);
                        if (cx.probe != null) ProbePlant(cx, x, z, "habitat", biome, terr, hm.dens, 1f, clump, keep * hm.dens * clump, roll < keep * hm.dens * clump, null);
                        if (roll >= keep * hm.dens * clump) continue;
                        for (int a = 0; a < 4 && def == null; a++)
                        {
                            uint h2 = Noise.HashU(x, z, seed + 40 + a);
                            Plant p = sd.plants[Reflect(t0 + (int)((h2 >> 8) % 13) - 6, sd.len), (int)(h2 % Band)];
                            if (p == null || !CanGrowOn(p.def, terr)) continue;
                            foreach (var kv in hm.mix) if (kv.Key == p.def) { def = p.def; growth = p.Growth; break; }
                        }
                        if (def == null)
                        {
                            float total = 0f;
                            foreach (var kv in hm.mix) total += kv.Value;
                            float r = Noise.Hash(x, z, seed + 5) * total;
                            foreach (var kv in hm.mix)
                            {
                                def = kv.Key;
                                if (r < kv.Value) break;
                                r -= kv.Value;
                            }
                            if (def == null) continue;
                            growth = cellHab.MeanGrowth(def);
                        }
                    }
                    growth = Mathf.Clamp01(growth + (Noise.Hash(x, z, seed + 4) - 0.5f) * 0.2f);
                    cx.occ[i] = 3;
                    snap.decos.Add(new Deco
                    {
                        def = snap.ThingIndexFor(def),
                        x = x + 0.5f,
                        z = z + 0.5f,
                        growth = Mathf.Max(growth, 0.15f),
                        variant = (byte)(h >> 16),
                        flags = (byte)(((h >> 24) & 1) != 0 ? Deco.FlagFlip : 0),
                        color = new Color32(255, 255, 255, 255),
                        seed = (ushort)(h ^ (h >> 16)),
                    });
                }
            }
        }
    }
}
