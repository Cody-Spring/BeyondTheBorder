using System.Collections.Generic;
using System.IO;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public class LevelGround
    {
        public class Plant { public string def; public float perCell, growth; }
        public class Ground { public string def; public float share; public readonly List<Plant> plants = new List<Plant>(); }

        public readonly List<Ground> terrains = new List<Ground>();

        private const int MinSample = 40;

        public static LevelGround Sample(Map map, CellRect band)
        {
            var count = new Dictionary<TerrainDef, int>();
            var plants = new Dictionary<TerrainDef, Dictionary<ThingDef, (int n, float g)>>();
            int total = 0;
            foreach (IntVec3 c in band)
            {
                Building ed = map.edificeGrid[c];
                if (ed != null && ed.def.building != null && ed.def.building.isNaturalRock) continue;
                TerrainDef t = map.terrainGrid.TerrainAt(c);
                if (t == null || t.dontRender || t.defName == "AB_MountainTop" || t.defName == "AB_RoofSurface") continue;
                if (!t.natural && !t.IsWater) continue;
                count[t] = count.TryGetValue(t, out int n) ? n + 1 : 1;
                total++;
                RimWorld.Plant p = c.GetPlant(map);
                if (p == null || p.def.plant == null || p.def.plant.IsTree && p.def.plant.treeCategory == TreeCategory.Super) continue;
                if (!plants.TryGetValue(t, out var byDef)) plants[t] = byDef = new Dictionary<ThingDef, (int, float)>();
                byDef.TryGetValue(p.def, out var e);
                byDef[p.def] = (e.n + 1, e.g + p.Growth);
            }
            var g = new LevelGround();
            if (total < MinSample) return g;
            foreach (var kv in count)
            {
                float share = kv.Value / (float)total;
                if (share < 0.004f) continue;
                var gr = new Ground { def = kv.Key.defName, share = share };
                if (plants.TryGetValue(kv.Key, out var byDef))
                    foreach (var pk in byDef)
                        gr.plants.Add(new Plant { def = pk.Key.defName, perCell = pk.Value.n / (float)kv.Value, growth = pk.Value.g / pk.Value.n });
                g.terrains.Add(gr);
            }
            return g;
        }

        public void Write(BinaryWriter w)
        {
            w.Write(terrains.Count);
            foreach (Ground t in terrains)
            {
                w.Write(t.def); w.Write(t.share);
                w.Write(t.plants.Count);
                foreach (Plant p in t.plants) { w.Write(p.def); w.Write(p.perCell); w.Write(p.growth); }
            }
        }

        public static LevelGround Read(BinaryReader r)
        {
            var g = new LevelGround();
            int n = r.ReadInt32();
            for (int i = 0; i < n && i < 256; i++)
            {
                var t = new Ground { def = r.ReadString(), share = r.ReadSingle() };
                int pn = r.ReadInt32();
                for (int j = 0; j < pn && j < 256; j++) t.plants.Add(new Plant { def = r.ReadString(), perCell = r.ReadSingle(), growth = r.ReadSingle() });
                g.terrains.Add(t);
            }
            return g;
        }

        public void Paint(Snapshot s, byte[] kinds, int seed)
        {
            var defs = new List<(Ground g, TerrainDef t)>();
            foreach (Ground g in terrains)
            {
                TerrainDef t = DefDatabase<TerrainDef>.GetNamedSilentFail(g.def);
                if (t != null) defs.Add((g, t));
            }
            if (defs.Count == 0) return;
            float waterShare = 0f, landShare = 0f;
            foreach (var d in defs) { if (d.t.IsWater) waterShare += d.g.share; else landShare += d.g.share; }
            var land = defs.FindAll(d => !d.t.IsWater);
            var water = defs.FindAll(d => d.t.IsWater);
            land.Sort((a, b) => b.t.fertility.CompareTo(a.t.fertility));
            if (land.Count == 0) return;

            var cells = new List<int>();
            for (int i = 0; i < kinds.Length; i++)
                if ((kinds[i] & LevelLayers.KindMask) == LevelLayers.Meadow && !s.InMap(s.LocalX(i), s.LocalZ(i))) cells.Add(i);
            if (cells.Count == 0) return;
            float total = waterShare + landShare;
            var wet = new float[cells.Count];
            var band = new float[cells.Count];
            for (int c = 0; c < cells.Count; c++)
            {
                int x = s.LocalX(cells[c]), z = s.LocalZ(cells[c]);
                wet[c] = Noise.Fbm(x * 0.09f, z * 0.09f, seed + 11);
                band[c] = Noise.Fbm(x * 0.06f + 31.7f, z * 0.06f - 12.9f, seed + 13);
            }
            float wetCut = Quantile(wet, waterShare / total);
            var landBand = new List<float>();
            for (int c = 0; c < cells.Count; c++) if (waterShare <= 0f || wet[c] > wetCut) landBand.Add(band[c]);
            landBand.Sort();
            var landCut = new float[land.Count];
            float acc = 0f;
            for (int j = 0; j < land.Count; j++)
            {
                acc += land[j].g.share / landShare;
                landCut[j] = landBand.Count == 0 ? float.MaxValue : landBand[Mathf.Clamp(Mathf.RoundToInt(acc * landBand.Count) - 1, 0, landBand.Count - 1)];
            }

            for (int c = 0; c < cells.Count; c++)
            {
                int i = cells[c], x = s.LocalX(i), z = s.LocalZ(i);
                (Ground g, TerrainDef t) pick;
                if (waterShare > 0f && wet[c] <= wetCut && water.Count > 0)
                {
                    float depth = wetCut - wet[c];
                    pick = water.Count > 1 && depth > 0.04f ? DeepestOf(water) : ShallowestOf(water);
                }
                else
                {
                    int j = 0;
                    while (j < land.Count - 1 && band[c] > landCut[j]) j++;
                    pick = land[j];
                }
                s.terrain[i] = s.TerrainIndexFor(pick.t);
                Plant p = Roll(pick.g, x, z, seed);
                if (p == null) continue;
                ThingDef pd = DefDatabase<ThingDef>.GetNamedSilentFail(p.def);
                if (pd == null) continue;
                uint h = Noise.HashU(x, z, seed + 5);
                s.decos.Add(new Deco
                {
                    def = s.ThingIndexFor(pd),
                    x = x + 0.5f,
                    z = z + 0.5f,
                    growth = Mathf.Clamp(p.growth + (Noise.Hash(x, z, seed + 4) - 0.5f) * 0.3f, 0.15f, 1f),
                    variant = (byte)(h >> 16),
                    flags = (byte)(((h >> 24) & 1) != 0 ? Deco.FlagFlip : 0),
                    color = new Color32(255, 255, 255, 255),
                    seed = (ushort)(h ^ (h >> 16)),
                });
            }
        }

        private static Plant Roll(Ground g, int x, int z, int seed)
        {
            float r = Noise.Hash(x, z, seed + 3);
            foreach (Plant p in g.plants)
            {
                if (r < p.perCell) return p;
                r -= p.perCell;
            }
            return null;
        }

        private static (Ground, TerrainDef) DeepestOf(List<(Ground g, TerrainDef t)> w)
        {
            foreach (var d in w) if (d.t == TerrainDefOf.WaterDeep || d.t.defName.Contains("Deep")) return d;
            return w[0];
        }

        private static (Ground, TerrainDef) ShallowestOf(List<(Ground g, TerrainDef t)> w)
        {
            foreach (var d in w) if (!d.t.defName.Contains("Deep")) return d;
            return w[0];
        }

        private static float Quantile(float[] v, float q)
        {
            if (q <= 0f) return float.MinValue;
            var c = (float[])v.Clone();
            System.Array.Sort(c);
            return c[Mathf.Clamp(Mathf.RoundToInt(q * c.Length) - 1, 0, c.Length - 1)];
        }
    }
}
