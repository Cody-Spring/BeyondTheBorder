using System.Collections.Generic;
using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace BeyondTheBorder
{
    public static class Blends
    {
        private static readonly string[] Corners = { "_NorthEast_", "_SouthEast_", "_SouthWest_", "_NorthWest_" };

        public struct Parts
        {
            public TerrainDef baseDef, coverDef;
            public Rot4 rotation;
        }

        private static readonly Dictionary<string, Parts?> cache = new Dictionary<string, Parts?>();

        public static bool TryParse(string name, out Parts parts)
        {
            parts = default;
            if (string.IsNullOrEmpty(name) || name.IndexOf('_') < 0) return false;
            if (cache.TryGetValue(name, out Parts? hit))
            {
                if (hit == null) return false;
                parts = hit.Value;
                return true;
            }
            Parts? found = null;
            for (int r = 0; r < Corners.Length && found == null; r++)
            {
                int at = name.LastIndexOf(Corners[r], System.StringComparison.Ordinal);
                if (at <= 0) continue;
                TerrainDef cover = DefDatabase<TerrainDef>.GetNamedSilentFail(name.Substring(at + Corners[r].Length));
                if (cover == null) continue;
                string left = name.Substring(0, at);
                for (int u = left.LastIndexOf('_'); u > 0; u = left.LastIndexOf('_', u - 1))
                {
                    TerrainDef b = DefDatabase<TerrainDef>.GetNamedSilentFail(left.Substring(0, u));
                    if (b != null && b != cover) { found = new Parts { baseDef = b, coverDef = cover, rotation = new Rot4(r) }; break; }
                }
            }
            cache[name] = found;
            if (found == null) return false;
            parts = found.Value;
            return true;
        }

        public static bool MaybeBlend(TerrainDef def) => def != null && def.GetType() != typeof(TerrainDef);

        public static TerrainDef Toward(TerrainDef def, IntVec3 dir)
        {
            if (!MaybeBlend(def) || !TryParse(def.defName, out Parts p)) return def;
            return Toward(p, dir);
        }

        public static TerrainDef Toward(Parts p, IntVec3 dir)
        {
            bool cover;
            if (dir.x != 0 && dir.z != 0)
                cover = IsCoverSide(p.rotation, new IntVec3(dir.x, 0, 0)) && IsCoverSide(p.rotation, new IntVec3(0, 0, dir.z));
            else
                cover = IsCoverSide(p.rotation, new IntVec3(System.Math.Sign(dir.x), 0, System.Math.Sign(dir.z)));
            return cover ? p.coverDef : p.baseDef;
        }

        private static readonly Lazy<Func<Rot4, IntVec3, bool>> coverSide = new Lazy<Func<Rot4, IntVec3, bool>>(() =>
        {
            Type t = GenTypes.GetTypeInAnyAssembly("ChaoticEnrico.SmoothTerrain.TerrainSmoother");
            MethodInfo m = t != null ? AccessTools.Method(t, "IsCoverSide", new[] { typeof(Rot4), typeof(IntVec3) }) : null;
            return m != null && m.IsStatic && m.ReturnType == typeof(bool)
                ? (Func<Rot4, IntVec3, bool>)Delegate.CreateDelegate(typeof(Func<Rot4, IntVec3, bool>), m) : null;
        });

        public static bool IsCoverSide(Rot4 rotation, IntVec3 dir)
        {
            var installed = coverSide.Value;
            if (installed != null) return installed(rotation, dir);
            IntVec3 f = rotation.FacingCell;
            return dir.x * (f.x + f.z) + dir.z * (f.z - f.x) > 0;
        }

        public static int ResolveStored(Snapshot snap)
        {
            var remap = new Dictionary<int, Parts>();
            for (int i = 0; i < snap.terrainNames.Count; i++)
            {
                TerrainDef d = DefDatabase<TerrainDef>.GetNamedSilentFail(snap.terrainNames[i]);
                if ((d == null || MaybeBlend(d)) && TryParse(snap.terrainNames[i], out Parts p)) remap[i] = p;
            }
            if (remap.Count == 0) return 0;
            int changed = 0;
            for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
            {
                for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (!remap.TryGetValue(snap.terrain[i], out Parts p)) continue;
                    snap.terrain[i] = snap.TerrainIndexFor(Toward(p, Outward(snap, x, z)));
                    changed++;
                }
            }
            snap.CompactTerrainPalette();
            snap.ResolveDefs();
            return changed;
        }

        public static IntVec3 Outward(Snapshot snap, int x, int z)
        {
            int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0;
            int dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
            if (dx >= dz) return new IntVec3(x < 0 ? -1 : 1, 0, 0);
            return new IntVec3(0, 0, z < 0 ? -1 : 1);
        }
    }
}
