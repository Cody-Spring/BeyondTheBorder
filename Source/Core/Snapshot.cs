using System;
using System.Collections.Generic;
using System.IO;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public struct Deco
    {
        public ushort def;
        public float x, z;
        public float growth;
        public byte variant;
        public byte flags;
        public Color32 color;
        public ushort seed;

        public const byte FlagFlip = 1;
        public bool Flip => (flags & FlagFlip) != 0;
    }

    public struct RuinWall : IEquatable<RuinWall>
    {
        public string def, stuff;
        public bool Equals(RuinWall o) => def == o.def && stuff == o.stuff;
        public override bool Equals(object o) => o is RuinWall w && Equals(w);
        public override int GetHashCode() => (def?.GetHashCode() ?? 0) * 31 + (stuff?.GetHashCode() ?? 0);
    }

    public class Snapshot
    {
        public const int Magic = 0x31425442;
        public const int CurrentVersion = 4;

        public const int FlagBanded = 1;
        public const int FlagStonePlacement = 2;
        public const int FlagNaturalFar = 4;
        public const int FlagStoneFringe = 8;
        public const int FlagWetland = 16;
        public const int FlagSoilPatches = 32;
        public const int FlagGroundProfile = 64;
        public const int FlagMountainShapes = 128;
        public const int FlagHydro = 256;
        public const int FlagHabitat = 512;
        public const int FlagGroundField = 1024;
        public const int FlagLava = 2048;
        public const int FlagRuins = 4096;
        public const int FlagArchean = 8192;
        public const int FlagCavern = 16384;

        public int version = CurrentVersion;
        public int sizeX, sizeZ, seed;
        public int widthX, widthZ;
        public int originZ;
        public int flags;
        public bool Banded => (flags & FlagBanded) != 0;
        public bool NaturalFar => (flags & FlagNaturalFar) != 0;
        public bool Hydro => (flags & FlagHydro) != 0;
        public bool Cavern => (flags & FlagCavern) != 0;

        public List<string> terrainNames = new List<string>();
        public List<string> rockNames = new List<string>();
        public List<string> thingNames = new List<string>();

        public ushort[] terrain;
        public byte[] rock;
        public sbyte[] flowX, flowZ;
        public bool[] pollution;
        // The v4 feature byte keeps the river terrain and flow beneath a wooden road bridge.
        public const byte RoadBridge = 2;
        public byte[] feature;
        public byte[] ruin;
        public List<RuinWall> ruinWalls = new List<RuinWall>();
        public bool HasRuins => ruin != null && ruinWalls.Count > 0;
        public List<Deco> decos = new List<Deco>();

        [NonSerialized] public TerrainDef[] terrainDefs;
        [NonSerialized] public ThingDef[] rockDefs;
        [NonSerialized] public ThingDef[] thingDefs;
        [NonSerialized] public ThingDef[] ruinDefs, ruinStuff;

        public bool Square => widthX == widthZ;
        public int BaseWidth => Math.Min(widthX, widthZ);
        public int MaxWidth => Math.Max(widthX, widthZ);
        public int DomainW => sizeX + 2 * widthX;
        public int DomainH => sizeZ + 2 * widthZ;
        public int Index(int x, int z) => (z + widthZ) * DomainW + (x + widthX);
        public int LocalX(int i) => i % DomainW - widthX;
        public int LocalZ(int i) => i / DomainW - widthZ;
        public bool InDomain(int x, int z) => x >= -widthX && z >= -widthZ && x < sizeX + widthX && z < sizeZ + widthZ;
        public bool InMap(int x, int z) => x >= 0 && z >= 0 && x < sizeX && z < sizeZ;
        public bool IsExterior(int x, int z) => InDomain(x, z) && !InMap(x, z);

        public const int MaxDomainAxis = 2047, MaxDomainCells = 4_000_000;
        public static bool ValidExtents(IntVec3 mapSize, int widthX, int widthZ) =>
            widthX >= 1 && widthZ >= 1 && mapSize.x + 2 * widthX <= MaxDomainAxis && mapSize.z + 2 * widthZ <= MaxDomainAxis &&
            (long)(mapSize.x + 2 * widthX) * (mapSize.z + 2 * widthZ) <= MaxDomainCells;

        public static Snapshot Create(IntVec3 mapSize, int width, int seed) => Create(mapSize, width, width, seed);

        public static Snapshot Create(IntVec3 mapSize, int widthX, int widthZ, int seed)
        {
            if (!ValidExtents(mapSize, widthX, widthZ)) throw new ArgumentException($"landscape extents {widthX}x{widthZ} beyond a {mapSize.x}x{mapSize.z} map exceed the supported domain");
            var s = new Snapshot { sizeX = mapSize.x, sizeZ = mapSize.z, widthX = widthX, widthZ = widthZ, seed = seed, flags = FlagStonePlacement };
            int n = s.DomainW * s.DomainH;
            s.terrain = new ushort[n];
            s.rock = new byte[n];
            s.flowX = new sbyte[n];
            s.flowZ = new sbyte[n];
            s.feature = new byte[n];
            s.pollution = new bool[n];
            return s;
        }

        public TerrainDef TerrainAt(int x, int z) => terrainDefs[terrain[Index(x, z)]];
        public ThingDef RockAt(int x, int z)
        {
            int r = rock[Index(x, z)];
            return r == 0 ? null : rockDefs[r - 1];
        }

        public ushort TerrainIndexFor(TerrainDef def) => (ushort)PaletteIndex(terrainNames, def.defName);
        public byte RockIndexFor(ThingDef def) => def == null ? (byte)0 : (byte)(PaletteIndex(rockNames, def.defName) + 1);
        public ushort ThingIndexFor(ThingDef def) => (ushort)PaletteIndex(thingNames, def.defName);

        public byte RuinIndexFor(ThingDef def, ThingDef stuff) => RuinIndexFor(new RuinWall { def = def.defName, stuff = stuff?.defName ?? "" });

        public byte RuinIndexFor(RuinWall w)
        {
            ruin ??= new byte[terrain.Length];
            int i = ruinWalls.IndexOf(w);
            if (i < 0) { if (ruinWalls.Count >= 255) return 0; ruinWalls.Add(w); i = ruinWalls.Count - 1; }
            return (byte)(i + 1);
        }

        public ThingDef RuinAt(int i)
        {
            if (ruin == null) return null;
            int r = ruin[i];
            return r == 0 ? null : ruinDefs[r - 1];
        }

        public int Depth(int x, int z)
        {
            int dx = x < 0 ? -x : x >= sizeX ? x - sizeX + 1 : 0;
            int dz = z < 0 ? -z : z >= sizeZ ? z - sizeZ + 1 : 0;
            return Math.Max(dx, dz);
        }

        public void TakeNear(Snapshot near, int depth)
        {
            if (near.sizeX != sizeX || near.sizeZ != sizeZ || near.widthX != widthX || near.widthZ != widthZ) throw new ArgumentException("snapshot dimensions differ");
            for (int z = -widthZ; z < sizeZ + widthZ; z++)
            {
                for (int x = -widthX; x < sizeX + widthX; x++)
                {
                    int d = Depth(x, z);
                    if (d == 0 || d >= depth) continue;
                    int i = Index(x, z);
                    terrain[i] = (ushort)PaletteIndex(terrainNames, near.terrainNames[near.terrain[i]]);
                    rock[i] = near.rock[i] == 0 ? (byte)0 : (byte)(PaletteIndex(rockNames, near.rockNames[near.rock[i] - 1]) + 1);
                    flowX[i] = near.flowX[i];
                    flowZ[i] = near.flowZ[i];
                    feature[i] = near.feature[i];
                    pollution[i] = near.pollution[i];
                    if (ruin != null || near.HasRuins)
                    {
                        int r = near.ruin != null ? near.ruin[i] : 0;
                        if (r == 0) { if (ruin != null) ruin[i] = 0; }
                        else ruin[i] = RuinIndexFor(near.ruinWalls[r - 1]);
                    }
                }
            }
            decos.RemoveAll(d => Depth((int)Math.Floor(d.x), (int)Math.Floor(d.z)) < depth);
            foreach (Deco d in near.decos)
            {
                if (Depth((int)Math.Floor(d.x), (int)Math.Floor(d.z)) >= depth) continue;
                Deco c = d;
                c.def = (ushort)PaletteIndex(thingNames, near.thingNames[d.def]);
                decos.Add(c);
            }
            CompactTerrainPalette();
            if (ruin != null && ruinWalls.Count > 0) flags |= FlagRuins;
            ResolveDefs();
        }

        public void CompactTerrainPalette()
        {
            if (terrainNames.Count == 0) return;
            var used = new bool[terrainNames.Count];
            used[0] = true;
            for (int i = 0; i < terrain.Length; i++) used[terrain[i]] = true;
            var map = new ushort[terrainNames.Count];
            var names = new List<string>();
            for (int i = 0; i < used.Length; i++)
            {
                if (!used[i]) continue;
                map[i] = (ushort)names.Count;
                names.Add(terrainNames[i]);
            }
            if (names.Count == terrainNames.Count) return;
            for (int i = 0; i < terrain.Length; i++) terrain[i] = map[terrain[i]];
            terrainNames = names;
        }

        private static int PaletteIndex(List<string> list, string name)
        {
            int i = list.IndexOf(name);
            if (i >= 0) return i;
            list.Add(name);
            return list.Count - 1;
        }

        public void ResolveDefs()
        {
            terrainDefs = new TerrainDef[terrainNames.Count];
            for (int i = 0; i < terrainNames.Count; i++)
                terrainDefs[i] = DefDatabase<TerrainDef>.GetNamedSilentFail(terrainNames[i]) ?? TerrainDefOf.Soil;
            rockDefs = new ThingDef[rockNames.Count];
            for (int i = 0; i < rockNames.Count; i++)
                rockDefs[i] = DefDatabase<ThingDef>.GetNamedSilentFail(rockNames[i]);
            thingDefs = new ThingDef[thingNames.Count];
            for (int i = 0; i < thingNames.Count; i++)
                thingDefs[i] = DefDatabase<ThingDef>.GetNamedSilentFail(thingNames[i]);
            ruinDefs = new ThingDef[ruinWalls.Count];
            ruinStuff = new ThingDef[ruinWalls.Count];
            for (int i = 0; i < ruinWalls.Count; i++)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(ruinWalls[i].def);
                ThingDef st = ruinWalls[i].stuff.Length == 0 ? null : DefDatabase<ThingDef>.GetNamedSilentFail(ruinWalls[i].stuff);
                if (d != null && d.MadeFromStuff && st == null) d = null;
                ruinDefs[i] = d;
                ruinStuff[i] = st;
            }
        }

        private static bool HasNativePollution(Map map)
        {
            if (map.TileInfo == null) return true;
            if (map.TileInfo.pollution > 0.001f) return true;
            if (map.Biome != null && map.Biome.pollutionOffset > 0f) return true;
            IList<TileMutatorDef> muts = map.TileInfo.Mutators;
            if (muts != null)
                for (int i = 0; i < muts.Count; i++)
                    if (muts[i]?.defName != null && muts[i].defName.IndexOf("Pollut", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
            return false;
        }

        public void CapturePollution(Map map, Frame frame)
        {
            Array.Clear(pollution, 0, pollution.Length);
            if (!ModsConfig.BiotechActive) return;
            if (Generator.pristinePriors && !HasNativePollution(map)) return;
            var sources = new Dictionary<(int, ushort), bool>();
            for (int z = -widthZ; z < sizeZ + widthZ; z++)
                for (int x = -widthX; x < sizeX + widthX; x++)
                {
                    if (InMap(x, z)) continue;
                    int i = Index(x, z);
                    int ex = Math.Max(0, Math.Min(sizeX - 1, x));
                    int ez = Math.Max(0, Math.Min(sizeZ - 1, z));
                    var key = (ez * sizeX + ex, terrain[i]);
                    if (!sources.TryGetValue(key, out bool value))
                    {
                        TerrainDef target = terrainDefs[terrain[i]];
                        int best = int.MaxValue, bx = ex, bz = ez;
                        const int radius = 24;
                        for (int ring = 0; ring <= radius && best == int.MaxValue; ring++)
                            for (int dz = -ring; dz <= ring; dz++)
                                for (int dx = -ring; dx <= ring; dx++)
                                {
                                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
                                    int xx = ex + dx, zz = ez + dz, dist = dx * dx + dz * dz;
                                    if (dist >= best || !frame.Contains(xx, zz)) continue;
                                    if (map.terrainGrid.TerrainAt(frame.Cell(xx, zz)) != target) continue;
                                    best = dist; bx = xx; bz = zz;
                                }
                        value = frame.Cell(bx, bz).IsPolluted(map);
                        sources.Add(key, value);
                    }
                    pollution[i] = value;
                }
        }


        public string Serialize()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                w.Write(Magic);
                w.Write(version);
                if (version < 3 && !Square) throw new InvalidOperationException("a rectangular landscape needs format version 3");
                w.Write(sizeX); w.Write(sizeZ); w.Write(widthX); w.Write(seed);
                if (version >= 2) { w.Write(originZ); w.Write(flags); }
                if (version >= 3) w.Write(widthZ);
                WriteList(w, terrainNames);
                WriteList(w, rockNames);
                WriteList(w, thingNames);
                for (int z = -widthZ; z < sizeZ + widthZ; z++)
                {
                    for (int x = -widthX; x < sizeX + widthX; x++)
                    {
                        if (InMap(x, z)) continue;
                        int i = Index(x, z);
                        w.Write(terrain[i]);
                        w.Write(rock[i]);
                        w.Write(flowX[i]);
                        w.Write(flowZ[i]);
                        w.Write(feature[i]);
                    }
                }
                w.Write(decos.Count);
                foreach (Deco d in decos)
                {
                    w.Write(d.def);
                    w.Write((ushort)Mathf.Clamp(Mathf.RoundToInt((d.x + widthX) * 32f), 0, 65535));
                    w.Write((ushort)Mathf.Clamp(Mathf.RoundToInt((d.z + widthZ) * 32f), 0, 65535));
                    w.Write((byte)Mathf.Clamp(Mathf.RoundToInt(d.growth * 255f), 0, 255));
                    w.Write(d.variant);
                    w.Write(d.flags);
                    w.Write(d.color.r); w.Write(d.color.g); w.Write(d.color.b); w.Write(d.color.a);
                    w.Write(d.seed);
                }
                if (version >= 4)
                {
                    int bits = 0, used = 0;
                    for (int z = -widthZ; z < sizeZ + widthZ; z++)
                        for (int x = -widthX; x < sizeX + widthX; x++)
                        {
                            if (InMap(x, z)) continue;
                            if (pollution[Index(x, z)]) bits |= 1 << used;
                            if (++used == 8) { w.Write((byte)bits); bits = used = 0; }
                        }
                    if (used != 0) w.Write((byte)bits);
                }
                if ((flags & FlagRuins) != 0)
                {
                    if (version < 4) throw new InvalidOperationException("ruins need format version 4");
                    w.Write(ruinWalls.Count);
                    foreach (RuinWall rw in ruinWalls) { w.Write(rw.def); w.Write(rw.stuff); }
                    for (int z = -widthZ; z < sizeZ + widthZ; z++)
                        for (int x = -widthX; x < sizeX + widthX; x++)
                            if (!InMap(x, z)) w.Write(ruin == null ? (byte)0 : ruin[Index(x, z)]);
                }
            }
            return Convert.ToBase64String(CompressUtility.Compress(ms.ToArray())).AddLineBreaksToLongString();
        }

        public enum ReadResult { Ok, Unreadable, Newer }

        public static ReadResult TryDeserialize(string data, out Snapshot snap)
        {
            snap = null;
            try
            {
                string clean = data.Replace("\n", "").Replace("\r", "").Trim();
                byte[] bytes = CompressUtility.Decompress(Convert.FromBase64String(clean));
                using var r = new BinaryReader(new MemoryStream(bytes));
                if (r.ReadInt32() != Magic) return ReadResult.Unreadable;
                int ver = r.ReadInt32();
                if (ver > CurrentVersion) return ReadResult.Newer;
                int sx = r.ReadInt32(), sz = r.ReadInt32(), wd = r.ReadInt32(), sd = r.ReadInt32();
                int origin = 0, flags = 0, wz = wd;
                if (ver >= 2) { origin = r.ReadInt32(); flags = r.ReadInt32(); }
                if (ver >= 3) wz = r.ReadInt32();
                if (!ValidExtents(new IntVec3(sx, 1, sz), wd, wz)) return ReadResult.Unreadable;
                var s = Create(new IntVec3(sx, 1, sz), wd, wz, sd);
                s.version = ver;
                s.originZ = origin;
                s.flags = flags;
                s.terrainNames = ReadList(r);
                s.rockNames = ReadList(r);
                s.thingNames = ReadList(r);
                for (int z = -wz; z < sz + wz; z++)
                {
                    for (int x = -wd; x < sx + wd; x++)
                    {
                        if (s.InMap(x, z)) continue;
                        int i = s.Index(x, z);
                        s.terrain[i] = r.ReadUInt16();
                        s.rock[i] = r.ReadByte();
                        s.flowX[i] = r.ReadSByte();
                        s.flowZ[i] = r.ReadSByte();
                        s.feature[i] = r.ReadByte();
                    }
                }
                int n = r.ReadInt32();
                s.decos = new List<Deco>(n);
                for (int k = 0; k < n; k++)
                {
                    var d = new Deco
                    {
                        def = r.ReadUInt16(),
                        x = r.ReadUInt16() / 32f - wd,
                        z = r.ReadUInt16() / 32f - wz,
                        growth = r.ReadByte() / 255f,
                        variant = r.ReadByte(),
                        flags = r.ReadByte(),
                        color = new Color32(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte()),
                        seed = r.ReadUInt16(),
                    };
                    s.decos.Add(d);
                }
                if (ver >= 4)
                {
                    int bits = 0, remaining = 0;
                    for (int z = -wz; z < sz + wz; z++)
                        for (int x = -wd; x < sx + wd; x++)
                        {
                            if (s.InMap(x, z)) continue;
                            if (remaining == 0) { bits = r.ReadByte(); remaining = 8; }
                            s.pollution[s.Index(x, z)] = (bits & 1) != 0;
                            bits >>= 1; remaining--;
                        }
                }
                if (ver >= 4 && (flags & FlagRuins) != 0)
                {
                    int walls = r.ReadInt32();
                    if (walls < 0 || walls > 255) return ReadResult.Unreadable;
                    for (int k = 0; k < walls; k++) s.ruinWalls.Add(new RuinWall { def = r.ReadString(), stuff = r.ReadString() });
                    s.ruin = new byte[s.terrain.Length];
                    for (int z = -wz; z < sz + wz; z++)
                        for (int x = -wd; x < sx + wd; x++)
                        {
                            if (s.InMap(x, z)) continue;
                            byte b = r.ReadByte();
                            if (b > walls) return ReadResult.Unreadable;
                            s.ruin[s.Index(x, z)] = b;
                        }
                }
                for (int i = 0; i < s.terrain.Length; i++)
                    if (s.terrain[i] >= s.terrainNames.Count && s.terrainNames.Count > 0) return ReadResult.Unreadable;
                snap = s;
                return ReadResult.Ok;
            }
            catch
            {
                return ReadResult.Unreadable;
            }
        }

        private static void WriteList(BinaryWriter w, List<string> list)
        {
            w.Write(list.Count);
            foreach (string s in list) w.Write(s);
        }

        private static List<string> ReadList(BinaryReader r)
        {
            int n = r.ReadInt32();
            var list = new List<string>(n);
            for (int i = 0; i < n; i++) list.Add(r.ReadString());
            return list;
        }
    }
}
