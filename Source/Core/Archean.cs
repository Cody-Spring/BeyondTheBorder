using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool archeanSoil = true;
        public static int lastArcheanTrees, lastArcheanCells;
        private const float ArcheanExtra = 1.9f, ArcheanExtraChance = 0.33f, ArcheanSpacing = 12f;

        private static bool Terraformable(TerrainDef t) =>
            t != null && t.canEverTerraform && t.passability != Traversability.Impassable && !t.isFoundation &&
            t.affordances != null && t.affordances.Contains(TerrainAffordanceDefOf.Light);

        private static void ArcheanSource(Ctx cx)
        {
            lastArcheanTrees = lastArcheanCells = 0;
            Map map = cx.map;
            ThingDef arch = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreeArchean");
            if (arch == null || !ModsConfig.OdysseyActive) return;
            bool mutator = false;
            IList<TileMutatorDef> muts = map.TileInfo?.Mutators;
            if (muts != null) foreach (TileMutatorDef m in muts) if (m.Worker is TileMutatorWorker_ArcheanTrees) mutator = true;
            if (!mutator) return;
            var inMap = new List<Vector2>();
            foreach (Thing t in map.listerThings.ThingsOfDef(arch))
            {
                int x = t.Position.x, z = t.Position.z - cx.fr.originZ;
                if (cx.fr.Contains(x, z)) inMap.Add(new Vector2(x, z));
            }
            if (inMap.Count == 0) return;
            cx.archean = inMap;
            cx.archeanRadius = arch.GetCompProperties<CompProperties_Terraformer>()?.radius ?? 6.9f;
        }

        private static void ArcheanTrees(Ctx cx)
        {
            Map map = cx.map;
            ThingDef arch = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreeArchean");
            Frame fr = cx.fr;
            Snapshot snap = cx.snap;
            List<Vector2> inMap = cx.archean;
            float radius = cx.archeanRadius;

            ThingDef[] frameRock = FrameRock(cx);
            int fw = fr.sizeX, mapLand = 0;
            for (int i = 0; i < frameRock.Length; i++)
            {
                if (frameRock[i] != null) continue;
                TerrainDef t = GroundAt(map, fr.Cell(i % fw, i / fw));
                if (t != null && !t.IsWater) mapLand++;
            }
            int wx = snap.widthX, wz = snap.widthZ, extLand = 0, seed = cx.seed ^ 0x51a7c3;
            var pal = new Dictionary<ushort, TerrainDef>();
            int reach = Mathf.CeilToInt(radius + 2f);
            var cand = new List<int>();
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    TerrainDef t = PaletteTerrain(snap, snap.terrain[i], pal);
                    if (snap.rock[i] != 0 || t == null || t.IsWater) continue;
                    if (cx.biomes != null && cx.biomes.At(x, z) != map.Biome) continue;
                    extLand++;
                    int depth = Mathf.Max(x < 0 ? -x : x - snap.sizeX + 1, z < 0 ? -z : z - snap.sizeZ + 1);
                    if (depth < reach || x < -wx + reach || z < -wz + reach || x >= snap.sizeX + wx - reach || z >= snap.sizeZ + wz - reach) continue;
                    if (cx.cls[i] != Land || snap.feature[i] != 0 || cx.occ[i] != 0 || !Terraformable(t)) continue;
                    cand.Add(i);
                }
            float want = mapLand > 0 ? inMap.Count / (float)mapLand * extLand : 0f;
            int count = Mathf.FloorToInt(want) + (Noise.Hash(7, 11, seed) < want - Mathf.Floor(want) ? 1 : 0);

            var keys = new float[cand.Count];
            for (int c = 0; c < cand.Count; c++) keys[c] = Noise.Hash(snap.LocalX(cand[c]), snap.LocalZ(cand[c]), seed + 1);
            int[] order = new int[cand.Count];
            for (int c = 0; c < order.Length; c++) order[c] = c;
            System.Array.Sort(keys, order);
            var trees = new List<Vector2>();
            int r0 = Mathf.CeilToInt(radius);
            for (int o = 0; o < order.Length && trees.Count < count; o++)
            {
                int i = cand[order[o]];
                var p = new Vector2(snap.LocalX(i), snap.LocalZ(i));
                bool far = true;
                foreach (Vector2 q in trees) if ((q - p).sqrMagnitude < ArcheanSpacing * ArcheanSpacing) { far = false; break; }
                foreach (Vector2 q in inMap) if ((q - p).sqrMagnitude < ArcheanSpacing * ArcheanSpacing) { far = false; break; }
                if (!far) continue;
                int ok = 0;
                for (int dz = -r0; dz <= r0 && ok < 5; dz++)
                    for (int dx = -r0; dx <= r0 && ok < 5; dx++)
                    {
                        if (dx * dx + dz * dz > radius * radius) continue;
                        int j = snap.Index((int)p.x + dx, (int)p.y + dz);
                        if (ConvertibleAt(cx, j, pal)) ok++;
                    }
                if (ok < 5) continue;
                trees.Add(p);
            }

            ushort rich = snap.TerrainIndexFor(TerrainDefOf.SoilRich);
            int rr = Mathf.CeilToInt(radius + ArcheanExtra);
            void Patch(Vector2 c)
            {
                for (int dz = -rr; dz <= rr; dz++)
                    for (int dx = -rr; dx <= rr; dx++)
                    {
                        int x = (int)c.x + dx, z = (int)c.y + dz;
                        if (!snap.IsExterior(x, z)) continue;
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d > radius + ArcheanExtra) continue;
                        if (d > radius && Noise.Hash(x, z, seed + 2) >= ArcheanExtraChance) continue;
                        int j = snap.Index(x, z);
                        if (!ConvertibleAt(cx, j, pal) || snap.terrain[j] == rich) continue;
                        snap.terrain[j] = rich;
                        lastArcheanCells++;
                    }
            }
            foreach (Vector2 c in inMap)
                if (c.x < rr || c.y < rr || c.x >= snap.sizeX - rr || c.y >= snap.sizeZ - rr) Patch(c);
            foreach (Vector2 c in trees)
            {
                Patch(c);
                int i = snap.Index((int)c.x, (int)c.y);
                uint h = Noise.HashU((int)c.x, (int)c.y, seed + 3);
                cx.occ[i] = 3;
                snap.decos.Add(new Deco
                {
                    def = snap.ThingIndexFor(arch),
                    x = c.x + 0.5f,
                    z = c.y + 0.5f,
                    growth = 1f,
                    variant = (byte)(h >> 16),
                    flags = (byte)(((h >> 24) & 1) != 0 ? Deco.FlagFlip : 0),
                    color = new Color32(255, 255, 255, 255),
                    seed = (ushort)(h ^ (h >> 16)),
                });
            }
            lastArcheanTrees = trees.Count;
            snap.flags |= Snapshot.FlagArchean;
        }

        private static bool ConvertibleAt(Ctx cx, int j, Dictionary<ushort, TerrainDef> pal)
        {
            Snapshot snap = cx.snap;
            if (j < 0 || j >= snap.terrain.Length || snap.InMap(snap.LocalX(j), snap.LocalZ(j))) return false;
            if (snap.rock[j] != 0 || snap.feature[j] != 0 || cx.occ[j] != 0 || cx.cls[j] != Land) return false;
            return Terraformable(PaletteTerrain(snap, snap.terrain[j], pal));
        }

        private static TerrainDef PaletteTerrain(Snapshot snap, ushort ti, Dictionary<ushort, TerrainDef> pal)
        {
            if (!pal.TryGetValue(ti, out TerrainDef t)) pal[ti] = t = DefDatabase<TerrainDef>.GetNamedSilentFail(snap.terrainNames[ti]);
            return t;
        }
    }
}
