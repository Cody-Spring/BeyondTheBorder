using Verse;

namespace BeyondTheBorder
{
    public struct Frame
    {
        public int originZ, sizeX, sizeZ;
        public bool banded;
        public object levelLayout;

        public static Frame WholeMap(Map map) => new Frame { originZ = 0, sizeX = map.Size.x, sizeZ = map.Size.z };

        public static Frame For(Map map)
        {
            AasbBands b = Integrations.Bands;
            if (b == null && ModsConfig.IsActive("astryl.AsAboveSoBelow2") ||
                Integrations.TrueLevels == null && ModsConfig.IsActive("TrueLevels.Mod"))
                throw new System.InvalidOperationException("Active level provider could not be bound. Cannot determine surface bounds.");
            if (b != null && b.banded(map))
            {
                int surface = b.surfaceBand(map);
                if (surface < 0 || surface >= b.bandCount(map)) throw new System.InvalidOperationException("Invalid surface band.");
                CellRect r = b.rectOfBand(map, surface);
                ValidateSurface(map.Size, r.minX, r.Width, r.minZ, r.maxZ);
                return new Frame { originZ = r.minZ, sizeX = r.Width, sizeZ = r.Height, banded = true };
            }
            TrueLevelsBinding tl = Integrations.TrueLevels;
            object layout = tl?.layoutOf(map);
            if (layout != null)
            {
                tl.bandRows(layout, 0, out int minZ, out int maxZ);
                int width = tl.sizeX(layout);
                ValidateSurface(map.Size, 0, width, minZ, maxZ);
                if (tl.surfaceZ(layout) != maxZ - minZ + 1 || tl.minLevel(layout) > 0 || tl.maxLevel(layout) < 0)
                    throw new System.InvalidOperationException("Inconsistent True Levels surface layout.");
                return new Frame { originZ = minZ, sizeX = width, sizeZ = maxZ - minZ + 1, banded = true, levelLayout = layout };
            }
            return WholeMap(map);
        }

        internal static void ValidateSurface(IntVec3 size, int x, int width, int lo, int hi)
        {
            if (x != 0 || width != size.x || lo < 0 || hi < lo || hi >= size.z)
                throw new System.InvalidOperationException($"Invalid surface bounds x={x}, width={width}, z={lo}..{hi} on {size}.");
        }

        public IntVec3 Size => new IntVec3(sizeX, 1, sizeZ);
        public IntVec3 Cell(int x, int z) => new IntVec3(x, 0, z + originZ);
        public bool Contains(int x, int z) => x >= 0 && z >= 0 && x < sizeX && z < sizeZ;
        public int Index(Map map, int x, int z) => map.cellIndices.CellToIndex(x, z + originZ);
        public bool Matches(Snapshot s) => s.originZ == originZ && s.sizeX == sizeX && s.sizeZ == sizeZ &&
            (s.Banded == banded || (levelLayout != null && originZ == 0 && !s.Banded));

        public string Describe() => $"{sizeX}x{sizeZ} at z {originZ}{(levelLayout != null ? " (True Levels level 0)" : banded ? " (As Above, So Below II surface band)" : "")}";
    }
}
