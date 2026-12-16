using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public partial class Coverage
    {
#if BTB_COVERAGE_PROBE
        public static long probeCalls, probeGlobal, probePerimeterOnly, probeUnchanged;
        public static long probeLevel, probeFractions, probeGroupSnow, probePaletteSnow;
        public static long probeInputTicks, probeRasterTicks, probeUploadTicks, probeUploads;
#endif
        private const int SeamBlend = 6;

        private readonly Map map;
        private readonly Snapshot snap;
        public readonly Texture2D tex;
        private readonly Color32[] px;

        private readonly byte[] patch;
        private readonly float[] landSnowByPatch = new float[256];
        private readonly int[] proj;
        private readonly int[] plainLand, blended;
        private readonly byte[] landBytes = new byte[256];
        private bool plainSnow;
        private readonly int[] patchStart = new int[257];
        private readonly byte[] seamW;
        private readonly byte[] kind;
        private const int MaxShore = 8;
        private readonly byte[] iceRank;
        private readonly byte[] iceGroup;

        private readonly bool hasSand;
        private int[] plainSand, sandBlended;
        private readonly int[] sandPatchStart = new int[257];
        private readonly float[] sandByPatch = new float[256];
        private readonly byte[] sandLandBytes = new byte[256];
        private bool plainSandAny, sandOrderBuilt;
        private bool firstSandCheck = true;
        private float[] seamSand;
        private float previousSandLevel, lastIdleSandTotalDepth = float.NaN;
        public bool anySand;
        public byte SandByteAt(int i) => (uint)i < (uint)px.Length ? px[i].a : (byte)0;
        public byte SandAt(int x, int z) => snap.InDomain(x, z) ? px[snap.Index(x, z)].a : (byte)0;

        private const int MaxFloodDist = 12;
        private const int FloodBinCount = 8 * MaxFloodDist;
        public readonly TerrainDef[] floodDefs = new TerrainDef[4];
        private readonly ThingDef torrentialFloodDef, seasonalFloodDef;
        private bool floodPossible, floodOrderAttempted, hasFloodable;
        private bool firstFloodCheck = true;
        private int[] mapFlood;
        private byte[] mapFloodBin;
        private readonly int[] floodBinTotal = new int[FloodBinCount];
        private readonly int[] floodBinCount = new int[FloodBinCount];
        private readonly int[] floodSrcTotal = new int[8];
        private readonly float[] floodBinFrac = new float[FloodBinCount];
        private readonly float[] prevFloodBinFrac = new float[FloodBinCount];
        private readonly int[] nonRiverTotal = new int[MaxFloodDist];
        private readonly int[] nonRiverCount = new int[MaxFloodDist];
        private readonly int[] riverTotal = new int[MaxFloodDist];
        private readonly int[] riverCount = new int[MaxFloodDist];
        private readonly float[] nonRiverFrac = new float[MaxFloodDist];
        private readonly float[] riverFrac = new float[MaxFloodDist];
        private int[] extFloodCells;
        private byte[] extFloodBin;
        private byte[] extFloodRank;
        private bool[] extFloodFromMap;
        private sbyte[] waterBaseChan;
        private int floodMinX, floodMinZ, floodMaxX, floodMaxZ;
        private byte[] seamFlood, prevSeamFlood;
        private int[] seamFloodCells;
        private byte[] prevSeamFloodBinary;
        private int secW, secMinZ, secMaxZ;
        private bool[] dirtySeamSections;
        private bool anyDirtySeamSection;
        public Texture2D floodTex;
        private Color32[] floodPx;
        private byte[] floodRaw;
        private byte[] floodBinary;
        public bool anyFlood;
        public byte activeFloodMask;
        public bool dirtyFloodTex;
        public int floodVersion;
        private bool smoothFlood, prevSmoothFlood;
        public bool HasDirtyFloodEdgeSections => anyDirtySeamSection;
        public void SetSmoothFlood(bool on) => smoothFlood = on;
        private bool[] previousFrozen;
        internal int iceVersion;
        internal void TrackIce() => previousFrozen ??= new bool[mapIce.Length];

        private int[] mapIce;
        private byte[] mapIceGroup;
        private readonly int[] groupTotal = new int[MaxShore + 1];
        private readonly int[] groupCovered = new int[MaxShore + 1];
        private readonly float[] groupFrac = new float[MaxShore + 1];
        private readonly float[] groupSnow = new float[MaxShore + 1];
        private short[] mapIcePal;
        private float[] palSnow;
        private int[] palCount;
        private readonly int[] edgeCells;

        private readonly int[] perimeter;
        private readonly float[] seamSnow, previousFractions = new float[MaxShore + 1],
            previousGroupSnow = new float[MaxShore + 1], previousPaletteSnow;
        private readonly byte[] seamFlags;
        private float previousLevel = float.NaN;

        public bool dirtyTex;
        public bool stale = true;
        public bool anySnow, anyIce;
        public int version;
        public byte IceByteAt(int i) => (uint)i < (uint)px.Length ? px[i].g : (byte)0;
        public byte SnowByteAt(int i) => (uint)i < (uint)px.Length ? px[i].r : (byte)0;
        private readonly TerrainDef thinIce;

        private readonly Frame fr;

        public Coverage(Map map, Frame fr, Snapshot snap)
        {
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            int w = snap.DomainW, h = snap.DomainH, n = w * h;
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "BTB_Coverage",
            };
            px = new Color32[n];
            patch = new byte[n];
            proj = new int[n];
            seamW = new byte[n];
            kind = new byte[n];
            iceRank = new byte[n];
            iceGroup = new byte[n];
            thinIce = DefDatabase<TerrainDef>.GetNamedSilentFail("ThinIce");
            if (ModsConfig.OdysseyActive)
            {
                floodDefs[0] = DefDatabase<TerrainDef>.GetNamedSilentFail("ShallowFloodwater");
                floodDefs[1] = DefDatabase<TerrainDef>.GetNamedSilentFail("MarshFlood");
                floodDefs[2] = DefDatabase<TerrainDef>.GetNamedSilentFail("ToxicFlood");
                floodDefs[3] = DefDatabase<TerrainDef>.GetNamedSilentFail("SpringFlood");
                floodPossible = floodDefs[0] != null || floodDefs[1] != null || floodDefs[2] != null || floodDefs[3] != null;
                torrentialFloodDef = DefDatabase<ThingDef>.GetNamedSilentFail("TorrentialRainFlood");
                seasonalFloodDef = DefDatabase<ThingDef>.GetNamedSilentFail("SeasonalFlood");
            }
            hasSand = ModsConfig.OdysseyActive && map.sandGrid != null && !snap.Cavern;

            IntVec3 size = fr.Size;
            for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
            {
                for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                {
                    int i = snap.Index(x, z);
                    proj[i] = -1;
                    if (snap.InMap(x, z)) continue;
                    patch[i] = (byte)(Mathf.Clamp01(Noise.Fbm(x * 0.075f, z * 0.075f, snap.seed + 77)) * 255f);
                    if (snap.pollution[i]) px[i].b = 255;
                    TerrainDef t = snap.terrainDefs[snap.terrain[i]];
                    if (snap.rock[i] != 0 && snap.rockDefs[snap.rock[i] - 1] != null) kind[i] = 3;
                    else if (t.IsWater) kind[i] = (byte)(t.canFreeze && thinIce != null ? 2 : 1);
                    else if (!t.holdSnowOrSand || snap.Cavern) kind[i] = 4;
                    int dx = x < 0 ? -x : (x >= snap.sizeX ? x - snap.sizeX + 1 : 0);
                    int dz = z < 0 ? -z : (z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0);
                    int d = Mathf.Max(dx, dz);
                    if (d <= SeamBlend)
                    {
                        proj[i] = fr.Index(map, Mathf.Clamp(x, 0, size.x - 1), Mathf.Clamp(z, 0, size.z - 1));
                        seamW[i] = (byte)(255f * (1f - (d - 1f) / SeamBlend));
                    }
                }
            }
            BuildIceOrder();

            var cells = new List<int>();
            var seam = new List<int>();
            var whole = new CellRect(0, fr.originZ, fr.sizeX, fr.sizeZ);
            CellRect inner = whole.ContractedBy(8);
            foreach (IntVec3 c in whole)
            {
                if (c.x == whole.minX || c.x == whole.maxX || c.z == whole.minZ || c.z == whole.maxZ)
                    seam.Add(map.cellIndices.CellToIndex(c));
                if (inner.Contains(c) || ((c.x + c.z) & 1) != 0) continue;
                cells.Add(map.cellIndices.CellToIndex(c));
            }
            edgeCells = cells.ToArray();
            perimeter = seam.ToArray();
            seamSnow = new float[perimeter.Length];
            seamFlags = new byte[perimeter.Length];
            previousPaletteSnow = new float[palSnow.Length];

            var slots = new Dictionary<int, int>(perimeter.Length);
            for (int j = 0; j < perimeter.Length; j++) slots.Add(perimeter[j], j);
            var plain = new List<int>();
            var dynamicCells = new List<int>();
            for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
                for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (proj[i] >= 0) proj[i] = slots[proj[i]];
                    if (kind[i] == 0 || kind[i] == 2)
                    {
                        if (kind[i] == 0 && proj[i] < 0) plain.Add(i);
                        else dynamicCells.Add(i);
                    }
                }
            foreach (int i in plain) patchStart[patch[i] + 1]++;
            for (int p = 1; p < patchStart.Length; p++) patchStart[p] += patchStart[p - 1];
            var next = (int[])patchStart.Clone();
            plainLand = new int[plain.Count];
            foreach (int i in plain) plainLand[next[patch[i]]++] = i;
            blended = dynamicCells.ToArray();
        }

        private void EnsureSandOrder()
        {
            if (sandOrderBuilt) return;
            sandOrderBuilt = true;
            int wx = snap.widthX, wz = snap.widthZ;
            var plainList = new List<int>();
            var dynList = new List<int>();
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (kind[i] != 0) continue;
                    TerrainDef t = snap.terrainDefs[snap.terrain[i]];
                    if (t == TerrainDefOf.Sand || t == TerrainDefOf.SoftSand) continue;
                    if (proj[i] < 0) plainList.Add(i);
                    else dynList.Add(i);
                }
            foreach (int i in plainList) sandPatchStart[patch[i] + 1]++;
            for (int p = 1; p < sandPatchStart.Length; p++) sandPatchStart[p] += sandPatchStart[p - 1];
            var sandNext = (int[])sandPatchStart.Clone();
            plainSand = new int[plainList.Count];
            foreach (int i in plainList) plainSand[sandNext[patch[i]]++] = i;
            sandBlended = dynList.ToArray();
            seamSand = new float[perimeter.Length];
        }

        private void BuildIceOrder()
        {
            palSnow = new float[snap.terrainDefs.Length];
            palCount = new int[snap.terrainDefs.Length];
            if (thinIce == null) { mapIce = new int[0]; mapIceGroup = new byte[0]; mapIcePal = new short[0]; return; }
            int wx = snap.widthX, wz = snap.widthZ;
            int dw = snap.DomainW, n = snap.DomainW * snap.DomainH;
            TerrainGrid tg = map.terrainGrid;
            var water = new bool[n];
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    int i = snap.Index(x, z);
                    water[i] = snap.InMap(x, z) ? fr.Contains(x, z) && tg.BaseTerrainAt(fr.Cell(x, z)).IsWater : kind[i] == 1 || kind[i] == 2;
                }
            var dist = new byte[n];
            var queue = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                dist[i] = byte.MaxValue;
                if (!water[i]) continue;
                int x = i % dw - wx, z = i / dw - wz;
                for (int k = 0; k < 4; k++)
                {
                    IntVec3 o = GenAdj.CardinalDirections[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (snap.InDomain(nx, nz) && !water[snap.Index(nx, nz)]) { dist[i] = 0; queue.Enqueue(i); break; }
                }
            }
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                if (dist[i] >= MaxShore) continue;
                int x = i % dw - wx, z = i / dw - wz;
                for (int k = 0; k < 4; k++)
                {
                    IntVec3 o = GenAdj.CardinalDirections[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (!snap.InDomain(nx, nz)) continue;
                    int j = snap.Index(nx, nz);
                    if (!water[j] || dist[j] != byte.MaxValue) continue;
                    dist[j] = (byte)(dist[i] + 1);
                    queue.Enqueue(j);
                }
            }

            var cells = new List<int>();
            var groups = new List<byte>();
            var pals = new List<short>();
            for (int z = 0; z < fr.sizeZ && z < snap.sizeZ; z++)
                for (int x = 0; x < fr.sizeX && x < snap.sizeX; x++)
                {
                    int i = snap.Index(x, z);
                    if (!water[i]) continue;
                    int idx = fr.Index(map, x, z);
                    if (!tg.TerrainAtIgnoreTemp(idx).canFreeze) continue;
                    byte g = (byte)Mathf.Min(dist[i], MaxShore);
                    cells.Add(idx);
                    groups.Add(g);
                    pals.Add((short)System.Array.IndexOf(snap.terrainDefs, tg.TerrainAtIgnoreTemp(idx)));
                    groupTotal[g]++;
                }
            mapIce = cells.ToArray();
            mapIceGroup = groups.ToArray();
            mapIcePal = pals.ToArray();

            var keys = new List<float>[MaxShore + 1];
            var members = new List<int>[MaxShore + 1];
            for (int g = 0; g <= MaxShore; g++) { keys[g] = new List<float>(); members[g] = new List<int>(); }
            for (int i = 0; i < n; i++)
            {
                if (kind[i] != 2) continue;
                int x = i % dw - wx, z = i / dw - wz;
                byte g = (byte)Mathf.Min(dist[i], MaxShore);
                iceGroup[i] = g;
                keys[g].Add(Noise.Value(x * 0.18f, z * 0.18f, snap.seed + 92) * 0.65f + Noise.Hash(x, z, snap.seed + 91) * 0.35f);
                members[g].Add(i);
            }
            for (int g = 0; g <= MaxShore; g++)
            {
                float[] k = keys[g].ToArray();
                int[] m = members[g].ToArray();
                System.Array.Sort(k, m);
                for (int r = 0; r < m.Length; r++) iceRank[m[r]] = (byte)Mathf.Min(254, r * 255 / Mathf.Max(1, m.Length));
            }
        }

        private int FloodChannelOf(TerrainDef td)
        {
            if (td == null) return -1;
            for (int c = 0; c < 4; c++)
                if (td == floodDefs[c]) return c;
            return -1;
        }

        private int WaterFloodChannel(TerrainDef t)
        {
            if (t == null || !t.IsWater) return -1;
            if (t.waterBodyType == WaterBodyType.Saltwater || (t.tags != null && t.tags.Contains("Ocean"))) return -1;
            return FloodChannelOf(t.floodTerrain);
        }

        private static bool HasFullEdifice(Building ed) => ed != null && ed.def.Fillage == FillCategory.Full;

        private void BuildFloodOrder()
        {
            if (!ModsConfig.OdysseyActive) return;
            bool anyDef = false;
            for (int c = 0; c < 4; c++) if (floodDefs[c] != null) { anyDef = true; break; }
            if (!anyDef) return;

            int wx = snap.widthX, wz = snap.widthZ;
            int dw = snap.DomainW, dh = snap.DomainH, n = dw * dh;
            TerrainGrid tg = map.terrainGrid;
            EdificeGrid eg = map.edificeGrid;

            waterBaseChan = new sbyte[n];
            System.Array.Fill(waterBaseChan, (sbyte)-1);
            var dist = new byte[n];
            System.Array.Fill(dist, byte.MaxValue);
            var chan = new byte[n];
            var river = new bool[n];
            var fromMap = new bool[n];
            var blocked = new bool[n];
            var isWater = new bool[n];
            var queue = new Queue<int>();

            for (int z = -wz; z < snap.sizeZ + wz; z++)
            {
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    int i = snap.Index(x, z);
                    if (snap.InMap(x, z))
                    {
                        if (!fr.Contains(x, z)) { blocked[i] = true; continue; }
                        IntVec3 c = fr.Cell(x, z);
                        TerrainDef t = tg.TerrainAtIgnoreTemp(fr.Index(map, x, z));
                        if (t != null && t.IsWater)
                        {
                            isWater[i] = true;
                            int wch = WaterFloodChannel(t);
                            waterBaseChan[i] = (sbyte)wch;
                            if (wch >= 0)
                            {
                                dist[i] = 0;
                                chan[i] = (byte)wch;
                                river[i] = t.IsRiver;
                                fromMap[i] = true;
                                queue.Enqueue(i);
                            }
                        }
                        else
                        {
                            Building ed = eg[c];
                            if (ed != null && ed.def.building != null && ed.def.building.isNaturalRock)
                                blocked[i] = true;
                        }
                    }
                    else
                    {
                        if (kind[i] == 3) { blocked[i] = true; continue; }
                        TerrainDef t = snap.terrainDefs[snap.terrain[i]];
                        if (t != null && t.IsWater)
                        {
                            isWater[i] = true;
                            int wch = WaterFloodChannel(t);
                            waterBaseChan[i] = (sbyte)wch;
                            if (wch >= 0)
                            {
                                dist[i] = 0;
                                chan[i] = (byte)wch;
                                river[i] = t.IsRiver;
                                fromMap[i] = false;
                                queue.Enqueue(i);
                            }
                        }
                    }
                }
            }

            if (queue.Count == 0) { waterBaseChan = null; return; }

            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                if (dist[i] >= MaxFloodDist) continue;
                int x = i % dw - wx, z = i / dw - wz;
                for (int k = 0; k < 4; k++)
                {
                    IntVec3 o = GenAdj.CardinalDirections[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (!snap.InDomain(nx, nz)) continue;
                    int j = snap.Index(nx, nz);
                    if (blocked[j] || isWater[j] || dist[j] != byte.MaxValue) continue;
                    dist[j] = (byte)(dist[i] + 1);
                    chan[j] = chan[i];
                    river[j] = river[i];
                    fromMap[j] = fromMap[i];
                    queue.Enqueue(j);
                }
            }

            var mapCells = new List<int>();
            var mapBins = new List<byte>();
            for (int z = 0; z < fr.sizeZ && z < snap.sizeZ; z++)
            {
                for (int x = 0; x < fr.sizeX && x < snap.sizeX; x++)
                {
                    int i = snap.Index(x, z);
                    if (dist[i] < 1 || dist[i] > MaxFloodDist) continue;
                    int srcKey = (river[i] ? 4 : 0) + chan[i];
                    int ring = dist[i] - 1;
                    byte bin = (byte)(srcKey * MaxFloodDist + ring);
                    mapCells.Add(fr.Index(map, x, z));
                    mapBins.Add(bin);
                    floodBinTotal[bin]++;
                    floodSrcTotal[srcKey]++;
                    if (river[i]) riverTotal[ring]++;
                    else nonRiverTotal[ring]++;
                }
            }

            var keys = new List<float>[FloodBinCount];
            var members = new List<int>[FloodBinCount];
            var memberFromMap = new List<bool>[FloodBinCount];
            for (int b = 0; b < FloodBinCount; b++)
            {
                keys[b] = new List<float>();
                members[b] = new List<int>();
                memberFromMap[b] = new List<bool>();
            }
            var seamList = new List<int>();
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            int extCount = 0;
            for (int z = -wz; z < snap.sizeZ + wz; z++)
            {
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (dist[i] < 1 || dist[i] > MaxFloodDist) continue;
                    int srcKey = (river[i] ? 4 : 0) + chan[i];
                    byte bin = (byte)(srcKey * MaxFloodDist + (dist[i] - 1));
                    keys[bin].Add(Noise.Value(x * 0.18f, z * 0.18f, snap.seed + 131) * 0.65f + Noise.Hash(x, z, snap.seed + 137) * 0.35f);
                    members[bin].Add(i);
                    memberFromMap[bin].Add(fromMap[i]);
                    extCount++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                    int dx = x < 0 ? -x : (x >= snap.sizeX ? x - snap.sizeX + 1 : 0);
                    int dz = z < 0 ? -z : (z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0);
                    if (Mathf.Max(dx, dz) <= SmoothTerrainCompat.Radius) seamList.Add(i);
                }
            }

            if (extCount == 0) { waterBaseChan = null; return; }

            mapFlood = mapCells.ToArray();
            mapFloodBin = mapBins.ToArray();
            extFloodCells = new int[extCount];
            extFloodBin = new byte[extCount];
            extFloodRank = new byte[extCount];
            extFloodFromMap = new bool[extCount];
            int cursor = 0;
            for (int b = 0; b < FloodBinCount; b++)
            {
                int cnt = members[b].Count;
                if (cnt == 0) continue;
                float[] kArr = keys[b].ToArray();
                int[] order = new int[cnt];
                for (int r = 0; r < cnt; r++) order[r] = r;
                System.Array.Sort(kArr, order);
                List<int> mList = members[b];
                List<bool> fmList = memberFromMap[b];
                for (int r = 0; r < cnt; r++)
                {
                    int idx = order[r];
                    extFloodCells[cursor] = mList[idx];
                    extFloodBin[cursor] = (byte)b;
                    extFloodRank[cursor] = (byte)Mathf.Min(254, r * 255 / Mathf.Max(1, cnt));
                    extFloodFromMap[cursor] = fmList[idx];
                    cursor++;
                }
            }

            floodMinX = Mathf.Max(-wx, minX - 2);
            floodMinZ = Mathf.Max(-wz, minZ - 2);
            floodMaxX = Mathf.Min(snap.sizeX + wx - 1, maxX + 2);
            floodMaxZ = Mathf.Min(snap.sizeZ + wz - 1, maxZ + 2);

            seamFlood = new byte[perimeter.Length];
            prevSeamFlood = new byte[perimeter.Length];
            seamFloodCells = seamList.ToArray();
            prevSeamFloodBinary = new byte[seamFloodCells.Length];
            secW = (fr.sizeX + 16) / 17;
            secMinZ = fr.originZ / 17;
            secMaxZ = (fr.originZ + fr.sizeZ - 1) / 17;
            dirtySeamSections = new bool[secW * (secMaxZ - secMinZ + 1)];
            hasFloodable = true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public void Recompute()
        {
#if BTB_COVERAGE_PROBE
            long probeStart = System.Diagnostics.Stopwatch.GetTimestamp();
            probeCalls++;
#endif
            stale = false;
            TerrainGrid tg = map.terrainGrid;
            SnowGrid sg = map.snowGrid;
            CellIndices ci = map.cellIndices;
            SandGrid sandG = hasSand ? map.sandGrid : null;
            bool sampleSand = hasSand && (firstSandCheck || anySand || sandG.TotalDepth != lastIdleSandTotalDepth);
            EdificeGrid eg = sampleSand ? map.edificeGrid : null;
            bool hasPol = ModsConfig.BiotechActive && map.pollutionGrid != null && map.pollutionGrid.TotalPollution > 0;

            float sum = 0f, sandSum = 0f;
            int cnt = 0, sandCnt = 0;
            for (int k = 0; k < edgeCells.Length; k++)
            {
                int idx = edgeCells[k];
                if (map.roofGrid.Roofed(idx)) continue;
                IntVec3 c = ci.IndexToCell(idx);
                TerrainDef t = tg.TerrainAtIgnoreTemp(idx);
                if (t.holdSnowOrSand || tg.TempTerrainAt(idx) != null)
                {
                    sum += sg.GetDepth(c);
                    cnt++;
                }
                if (sampleSand)
                {
                    TerrainDef curT = tg.TerrainAt(idx);
                    if ((curT == null || (curT.holdSnowOrSand && curT != TerrainDefOf.Sand && curT != TerrainDefOf.SoftSand)) &&
                        !HasFullEdifice(eg[idx]))
                    {
                        sandSum += sandG.GetDepth(c);
                        sandCnt++;
                    }
                }
            }
            float level = cnt > 0 ? sum / cnt : 0f;
            float sandLevel = sandCnt > 0 ? sandSum / sandCnt : 0f;

            if (mapIce.Length > 0)
            {
                System.Array.Clear(groupCovered, 0, groupCovered.Length);
                System.Array.Clear(groupSnow, 0, groupSnow.Length);
                System.Array.Clear(palSnow, 0, palSnow.Length);
                System.Array.Clear(palCount, 0, palCount.Length);
                for (int k = 0; k < mapIce.Length; k++)
                {
                    bool covered = Covered(tg.TempTerrainAt(mapIce[k]));
                    if (previousFrozen != null && previousFrozen[k] != covered)
                    {
                        previousFrozen[k] = covered;
                        iceVersion++;
                    }
                    if (!covered) continue;
                    float d = sg.GetDepth(ci.IndexToCell(mapIce[k]));
                    groupCovered[mapIceGroup[k]]++;
                    groupSnow[mapIceGroup[k]] += d;
                    int pi = mapIcePal[k];
                    if (pi >= 0) { palSnow[pi] += d; palCount[pi]++; }
                }
                for (int t = 0; t < palSnow.Length; t++) palSnow[t] = palCount[t] > 0 ? palSnow[t] / palCount[t] : -1f;
                float last = -1f, lastSnow = -1f;
                for (int g = 0; g <= MaxShore; g++)
                {
                    groupFrac[g] = groupTotal[g] > 0 ? (float)groupCovered[g] / groupTotal[g] : last;
                    if (groupTotal[g] > 0) last = groupFrac[g];
                    groupSnow[g] = groupCovered[g] > 0 ? groupSnow[g] / groupCovered[g] : lastSnow;
                    if (groupCovered[g] > 0) lastSnow = groupSnow[g];
                }
                for (int g = MaxShore; g >= 0; g--)
                {
                    if (groupFrac[g] < 0f) groupFrac[g] = g < MaxShore ? Mathf.Max(groupFrac[g + 1], 0f) : 0f;
                    if (groupSnow[g] < 0f) groupSnow[g] = g < MaxShore && groupSnow[g + 1] >= 0f ? groupSnow[g + 1] : level;
                }
            }
            else
            {
                for (int g = 0; g <= MaxShore; g++) groupSnow[g] = level;
                for (int t = 0; t < palSnow.Length; t++) palSnow[t] = -1f;
            }

            bool landChanged = previousLevel != level;
            bool modelChanged = landChanged;
            if (sampleSand && !sandOrderBuilt && sandLevel > 0f) EnsureSandOrder();
            bool sandLandChanged = sampleSand && sandOrderBuilt && previousSandLevel != sandLevel;
            bool sandModelChanged = sandLandChanged;
#if BTB_COVERAGE_PROBE
            if (modelChanged) probeLevel++;
            if (!System.MemoryExtensions.SequenceEqual<float>(groupFrac, previousFractions)) probeFractions++;
            if (!System.MemoryExtensions.SequenceEqual<float>(groupSnow, previousGroupSnow)) probeGroupSnow++;
            if (!System.MemoryExtensions.SequenceEqual<float>(palSnow, previousPaletteSnow)) probePaletteSnow++;
#endif
            previousLevel = level;
            if (sampleSand && sandOrderBuilt) previousSandLevel = sandLevel;
            modelChanged |= Remember(groupFrac, previousFractions);
            modelChanged |= Remember(groupSnow, previousGroupSnow);
            modelChanged |= Remember(palSnow, previousPaletteSnow);
#if BTB_COVERAGE_PROBE
            bool globalChanged = modelChanged;
#endif
            bool anyPerimFlood = false, anyPerimSand = false;
            for (int k = 0; k < perimeter.Length; k++)
            {
                int idx = perimeter[k];
                IntVec3 c = ci.IndexToCell(idx);
                float depth = sg.GetDepth(c);
                byte flags = (byte)(map.roofGrid.Roofed(idx) ? 1 : 0);
                if (tg.TerrainAtIgnoreTemp(idx).IsWater)
                {
                    flags |= 2;
                    if (Covered(tg.TempTerrainAt(idx))) flags |= 4;
                }
                float sDepth = 0f;
                if (sampleSand)
                {
                    sDepth = sandG.GetDepth(c);
                    if (sDepth > 0f) anyPerimSand = true;
                    if (sandOrderBuilt && (flags & 1) == 0 && !HasFullEdifice(eg[idx]))
                    {
                        TerrainDef curT = tg.TerrainAt(idx);
                        if (curT == null || (curT.holdSnowOrSand && curT != TerrainDefOf.Sand && curT != TerrainDefOf.SoftSand))
                            flags |= 8;
                    }
                }
                if (hasPol && map.pollutionGrid.IsPolluted(c)) flags |= 16;
                if (floodPossible)
                {
                    TerrainDef temp = tg.TempTerrainAt(idx);
                    byte pf = 0;
                    if (temp != null)
                    {
                        int pCh = FloodChannelOf(temp);
                        if (pCh >= 0) { pf = (byte)(pCh + 1); anyPerimFlood = true; }
                    }
                    if (seamFlood != null) seamFlood[k] = pf;
                }
                if (depth != seamSnow[k] || (flags & 23) != (seamFlags[k] & 23))
                    modelChanged = true;
                if (sampleSand && sandOrderBuilt && (sDepth != seamSand[k] || (flags & 8) != (seamFlags[k] & 8)))
                    sandModelChanged = true;
                seamSnow[k] = depth;
                seamFlags[k] = flags;
                if (sampleSand && sandOrderBuilt) seamSand[k] = sDepth;
            }
            if (sampleSand && !sandOrderBuilt && anyPerimSand)
            {
                EnsureSandOrder();
                for (int k = 0; k < perimeter.Length; k++)
                {
                    int idx = perimeter[k];
                    IntVec3 c = ci.IndexToCell(idx);
                    seamSand[k] = sandG.GetDepth(c);
                    if ((seamFlags[k] & 1) == 0 && !HasFullEdifice(eg[idx]))
                    {
                        TerrainDef curT = tg.TerrainAt(idx);
                        if (curT == null || (curT.holdSnowOrSand && curT != TerrainDefOf.Sand && curT != TerrainDefOf.SoftSand))
                            seamFlags[k] |= 8;
                    }
                }
                sandModelChanged = true;
            }
#if BTB_COVERAGE_PROBE
            long rasterStart = System.Diagnostics.Stopwatch.GetTimestamp();
            probeInputTicks += rasterStart - probeStart;
            if (globalChanged) probeGlobal++;
            else if (modelChanged) probePerimeterOnly++;
            else probeUnchanged++;
#endif
            bool changed = false;

            if (modelChanged)
            {
                bool iceAny = false;
                if (landChanged)
                {
                    plainSnow = false;
                    for (int p = 0; p < landSnowByPatch.Length; p++)
                    {
                        float pn = p / 255f;
                        landSnowByPatch[p] = level * (1f + (0.5f - pn) * 2f) + (0.5f - pn) * 0.5f * Mathf.Min(level * 4f, 1f) * (1f - level);
                        byte packed = (byte)(Mathf.Clamp01(landSnowByPatch[p]) * 255f);
                        int end = patchStart[p + 1];
                        plainSnow |= packed > 1 && end > patchStart[p];
                        if (packed == landBytes[p]) continue;
                        landBytes[p] = packed;
                        for (int j = patchStart[p]; j < end; j++)
                        {
                            px[plainLand[j]].r = packed;
                            changed = true;
                        }
                    }
                }
                bool snowAny = plainSnow;
                for (int k = 0; k < perimeter.Length; k++)
                {
                    IntVec3 c = ci.IndexToCell(perimeter[k]);
                    int i = snap.Index(c.x, c.z - fr.originZ);
                    WriteCoverage(i, (byte)(Mathf.Clamp01(seamSnow[k]) * 255f), thinIce != null && (seamFlags[k] & 4) != 0);
                    byte polB = (seamFlags[k] & 16) != 0 ? (byte)255 : (byte)0;
                    if (px[i].b != polB) { px[i].b = polB; changed = true; }
                }
                foreach (int i in blended)
                {
                    int p = proj[i];
                    byte flags = p < 0 ? (byte)0 : seamFlags[p];
                    bool water = kind[i] == 2;
                    bool frozen = false;
                    float s = 0f;
                    if (water)
                    {
                        float model = (iceRank[i] + 0.5f) / 255f < groupFrac[iceGroup[i]] ? 1f : 0f;
                        if ((flags & 2) != 0)
                            model = Mathf.Lerp(model, (flags & 4) != 0 ? 1f : 0f, seamW[i] / 255f);
                        frozen = model >= 0.5f;
                        if (frozen)
                        {
                            float lv = palSnow[snap.terrain[i]];
                            if (lv < 0f) lv = groupSnow[iceGroup[i]];
                            s = lv + (0.5f - patch[i] / 255f) * 0.3f * Mathf.Min(lv * 4f, 1f);
                        }
                    }
                    else s = landSnowByPatch[patch[i]];
                    if ((!water || frozen) && p >= 0 && (flags & 1) == 0)
                        s = Mathf.Lerp(s, seamSnow[p], seamW[i] / 255f);
                    WriteCoverage(i, (byte)(Mathf.Clamp01(s) * 255f), frozen);
                }

                void WriteCoverage(int i, byte snow, bool frozen)
                {
                    byte ice = frozen ? (byte)255 : (byte)0;
                    snowAny |= snow > 1;
                    iceAny |= frozen;
                    if (px[i].r == snow && px[i].g == ice) return;
                    if (previousFrozen != null && px[i].g != ice) iceVersion++;
                    px[i].r = snow;
                    px[i].g = ice;
                    changed = true;
                }
                anySnow = snowAny;
                anyIce = iceAny;
            }

            if (sandModelChanged)
            {
                if (sandLandChanged)
                {
                    plainSandAny = false;
                    for (int p = 0; p < sandByPatch.Length; p++)
                    {
                        float pn = p / 255f;
                        sandByPatch[p] = sandLevel * (1f + (0.5f - pn) * 2f) + (0.5f - pn) * 0.5f * Mathf.Min(sandLevel * 4f, 1f) * (1f - sandLevel);
                        byte packed = (byte)(Mathf.Clamp01(sandByPatch[p]) * 255f);
                        int end = sandPatchStart[p + 1];
                        plainSandAny |= packed > 1 && end > sandPatchStart[p];
                        if (packed == sandLandBytes[p]) continue;
                        sandLandBytes[p] = packed;
                        for (int j = sandPatchStart[p]; j < end; j++)
                        {
                            px[plainSand[j]].a = packed;
                            changed = true;
                        }
                    }
                }
                bool sandAny = plainSandAny;
                for (int k = 0; k < perimeter.Length; k++)
                {
                    IntVec3 c = ci.IndexToCell(perimeter[k]);
                    int i = snap.Index(c.x, c.z - fr.originZ);
                    byte packed = (byte)(Mathf.Clamp01(seamSand[k]) * 255f);
                    sandAny |= packed > 1;
                    if (px[i].a != packed) { px[i].a = packed; changed = true; }
                }
                foreach (int i in sandBlended)
                {
                    int p = proj[i];
                    float sd = sandByPatch[patch[i]];
                    if (p >= 0 && (seamFlags[p] & 8) != 0)
                        sd = Mathf.Lerp(sd, seamSand[p], seamW[i] / 255f);
                    byte packed = (byte)(Mathf.Clamp01(sd) * 255f);
                    sandAny |= packed > 1;
                    if (px[i].a != packed) { px[i].a = packed; changed = true; }
                }
                anySand = sandAny;
            }

            if (sampleSand)
            {
                firstSandCheck = false;
                if (!anySand && sandLevel == 0f && !anyPerimSand)
                    lastIdleSandTotalDepth = sandG.TotalDepth;
            }

            if (changed)
            {
                dirtyTex = true;
                version++;
            }

            if (floodPossible)
            {
                bool activeFloodThing = (torrentialFloodDef != null && map.listerThings.ThingsOfDef(torrentialFloodDef).Count > 0)
                    || (seasonalFloodDef != null && map.listerThings.ThingsOfDef(seasonalFloodDef).Count > 0);
                bool wantFlood = anyFlood || anyPerimFlood || activeFloodThing;
                if (!wantFlood && firstFloodCheck)
                {
                    for (int k = 0; k < edgeCells.Length; k++)
                    {
                        TerrainDef temp = tg.TempTerrainAt(edgeCells[k]);
                        if (temp != null && FloodChannelOf(temp) >= 0) { wantFlood = true; break; }
                    }
                }
                firstFloodCheck = false;
                if (wantFlood)
                {
                    if (!floodOrderAttempted)
                    {
                        floodOrderAttempted = true;
                        BuildFloodOrder();
                        if (hasFloodable && anyPerimFlood)
                        {
                            for (int k = 0; k < perimeter.Length; k++)
                            {
                                TerrainDef temp = tg.TempTerrainAt(perimeter[k]);
                                int pCh = temp != null ? FloodChannelOf(temp) : -1;
                                seamFlood[k] = (byte)(pCh >= 0 ? pCh + 1 : 0);
                            }
                        }
                    }
                    if (hasFloodable) RecomputeFlood(tg, ci, anyPerimFlood);
                }
            }
#if BTB_COVERAGE_PROBE
            probeRasterTicks += System.Diagnostics.Stopwatch.GetTimestamp() - rasterStart;
#endif
        }

        private void RecomputeFlood(TerrainGrid tg, CellIndices ci, bool anyPerimFlood)
        {
            System.Array.Clear(floodBinCount, 0, floodBinCount.Length);
            System.Array.Clear(nonRiverCount, 0, nonRiverCount.Length);
            System.Array.Clear(riverCount, 0, riverCount.Length);

            int totalMapFlooded = 0;
            for (int k = 0; k < mapFlood.Length; k++)
            {
                if (FloodChannelOf(tg.TempTerrainAt(mapFlood[k])) < 0) continue;
                byte bin = mapFloodBin[k];
                floodBinCount[bin]++;
                int ring = bin % MaxFloodDist;
                if (bin >= 4 * MaxFloodDist) riverCount[ring]++;
                else nonRiverCount[ring]++;
                totalMapFlooded++;
            }

            if (totalMapFlooded == 0 && !anyPerimFlood)
            {
                if (!anyFlood && prevSmoothFlood == smoothFlood) return;
                System.Array.Clear(floodBinFrac, 0, floodBinFrac.Length);
                System.Array.Clear(prevFloodBinFrac, 0, prevFloodBinFrac.Length);
                System.Array.Clear(prevSeamFlood, 0, prevSeamFlood.Length);
                prevSmoothFlood = smoothFlood;
                if (floodRaw != null) ClearFloodRect(floodRaw);
                if (floodBinary != null) ClearFloodRect(floodBinary);
                if (floodPx != null) ClearFloodRect(floodPx);
                for (int s = 0; s < seamFloodCells.Length; s++)
                {
                    if (prevSeamFloodBinary[s] == 0) continue;
                    prevSeamFloodBinary[s] = 0;
                    MarkDirtySeamSectionsFor(seamFloodCells[s]);
                }
                anyFlood = false;
                activeFloodMask = 0;
                dirtyFloodTex = floodTex != null;
                floodVersion++;
                return;
            }

            for (int r = 0; r < MaxFloodDist; r++)
            {
                nonRiverFrac[r] = nonRiverTotal[r] > 0 ? (float)nonRiverCount[r] / nonRiverTotal[r] : 0f;
                riverFrac[r] = riverTotal[r] > 0 ? (float)riverCount[r] / riverTotal[r] : 0f;
            }
            for (int src = 0; src < 8; src++)
            {
                int baseBin = src * MaxFloodDist;
                if (floodSrcTotal[src] == 0)
                {
                    float[] global = src >= 4 ? riverFrac : nonRiverFrac;
                    for (int r = 0; r < MaxFloodDist; r++) floodBinFrac[baseBin + r] = global[r];
                    continue;
                }
                float outer = 0f;
                for (int r = MaxFloodDist - 1; r >= 0; r--)
                {
                    int b = baseBin + r;
                    if (floodBinTotal[b] > 0)
                    {
                        float f = (float)floodBinCount[b] / floodBinTotal[b];
                        floodBinFrac[b] = f;
                        outer = f;
                    }
                    else
                    {
                        floodBinFrac[b] = outer;
                    }
                }
            }

            bool floodChanged = smoothFlood != prevSmoothFlood;
            floodChanged |= Remember(floodBinFrac, prevFloodBinFrac);
            for (int k = 0; k < seamFlood.Length; k++)
            {
                if (seamFlood[k] == prevSeamFlood[k]) continue;
                prevSeamFlood[k] = seamFlood[k];
                floodChanged = true;
            }
            prevSmoothFlood = smoothFlood;
            if (!floodChanged) return;

            int dw = snap.DomainW, n = dw * snap.DomainH;
            floodPx ??= new Color32[n];
            floodRaw ??= new byte[n];
            floodBinary ??= new byte[n];
            floodTex ??= new Texture2D(dw, snap.DomainH, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "BTB_Flood",
            };

            ClearFloodRect(floodRaw);
            ClearFloodRect(floodBinary);

            for (int k = 0; k < perimeter.Length; k++)
            {
                byte sf = seamFlood[k];
                if (sf == 0) continue;
                IntVec3 c = ci.IndexToCell(perimeter[k]);
                int i = snap.Index(c.x, c.z - fr.originZ);
                floodRaw[i] |= (byte)(1 << (sf - 1));
            }

            byte mask = 0;
            for (int k = 0; k < extFloodCells.Length; k++)
            {
                int i = extFloodCells[k];
                int bin = extFloodBin[k];
                int ch = (bin / MaxFloodDist) & 3;
                float model = (extFloodRank[k] + 0.5f) / 255f < floodBinFrac[bin] ? 1f : 0f;
                int p = proj[i];
                if (p >= 0)
                {
                    byte sf = seamFlood[p];
                    if (sf != 0)
                    {
                        model = Mathf.Lerp(model, 1f, seamW[i] / 255f);
                        if (seamW[i] >= 128) ch = sf - 1;
                    }
                    else if (extFloodFromMap[k] && (seamFlags[p] & 2) == 0)
                    {
                        model = Mathf.Lerp(model, 0f, seamW[i] / 255f);
                    }
                }
                if (model < 0.5f) continue;

                byte bit = (byte)(1 << ch);
                floodBinary[i] = (byte)(ch + 1);
                floodRaw[i] |= bit;
                mask |= bit;

                int x = i % dw - snap.widthX, z = i / dw - snap.widthZ;
                for (int d = 0; d < 4; d++)
                {
                    IntVec3 o = GenAdj.CardinalDirections[d];
                    int nx = x + o.x, nz = z + o.z;
                    if (!snap.InDomain(nx, nz)) continue;
                    int nb = snap.Index(nx, nz);
                    if (waterBaseChan[nb] >= 0) floodRaw[nb] |= bit;
                }
            }

            if (mask == 0 && !anyPerimFlood)
            {
                ClearFloodRect(floodPx);
            }
            else if (!smoothFlood)
            {
                for (int z = floodMinZ; z <= floodMaxZ; z++)
                {
                    bool zInner = z > 1 && z < snap.sizeZ - 2;
                    int row = (z + snap.widthZ) * dw + snap.widthX;
                    for (int x = floodMinX; x <= floodMaxX; x++)
                    {
                        if (zInner && x > 1 && x < snap.sizeX - 2) { x = snap.sizeX - 3; continue; }
                        int i = row + x;
                        byte m = floodRaw[i];
                        floodPx[i] = new Color32(
                            (m & 1) != 0 ? (byte)255 : (byte)0,
                            (m & 2) != 0 ? (byte)255 : (byte)0,
                            (m & 4) != 0 ? (byte)255 : (byte)0,
                            (m & 8) != 0 ? (byte)255 : (byte)0);
                    }
                }
            }
            else
            {
                ClearFloodRect(floodPx);
                PopulateInnerFloodRing(tg);
                byte activeBits = mask;
                for (int k = 0; k < perimeter.Length; k++)
                    if (seamFlood[k] != 0) activeBits |= (byte)(1 << (seamFlood[k] - 1));
                byte b0Mask = (activeBits & 1) != 0 ? (byte)255 : (byte)0;
                byte b1Mask = (activeBits & 2) != 0 ? (byte)255 : (byte)0;
                byte b2Mask = (activeBits & 4) != 0 ? (byte)255 : (byte)0;
                byte b3Mask = (activeBits & 8) != 0 ? (byte)255 : (byte)0;
                int minDomX = -snap.widthX, maxDomX = snap.sizeX + snap.widthX - 1;
                int minDomZ = -snap.widthZ, maxDomZ = snap.sizeZ + snap.widthZ - 1;
                int wx = snap.widthX, wz = snap.widthZ;
                for (int z = floodMinZ; z <= floodMaxZ; z++)
                {
                    bool hasP = z > minDomZ, hasN = z < maxDomZ;
                    int row = (z + wz) * dw + wx;
                    bool zInner = z > 1 && z < snap.sizeZ - 2;
                    uint ColPack(int cx)
                    {
                        int idx = row + cx;
                        uint v = RawToPacked[floodRaw[idx] & 15] << 1;
                        if (hasP) v += RawToPacked[floodRaw[idx - dw] & 15];
                        if (hasN) v += RawToPacked[floodRaw[idx + dw] & 15];
                        return v;
                    }
                    uint col0 = 0u;
                    uint col1 = floodMinX > minDomX ? ColPack(floodMinX - 1) : 0u;
                    uint col2 = ColPack(floodMinX);
                    for (int x = floodMinX; x <= floodMaxX; x++)
                    {
                        if (zInner && x > 1 && x < snap.sizeX - 2)
                        {
                            int nextX = snap.sizeX - 2;
                            if (nextX > floodMaxX) break;
                            x = nextX - 1;
                            col1 = ColPack(x);
                            col2 = ColPack(x + 1);
                            continue;
                        }
                        col0 = col1;
                        col1 = col2;
                        col2 = x < maxDomX ? ColPack(x + 1) : 0u;
                        uint sum = col0 + (col1 << 1) + col2;
                        if (sum == 0u) continue;
                        floodPx[row + x] = new Color32(
                            (byte)(((sum & 0xFFu) * 255u >> 4) & b0Mask),
                            (byte)((((sum >> 8) & 0xFFu) * 255u >> 4) & b1Mask),
                            (byte)((((sum >> 16) & 0xFFu) * 255u >> 4) & b2Mask),
                            (byte)((((sum >> 24) & 0xFFu) * 255u >> 4) & b3Mask));
                    }
                }
            }

            for (int s = 0; s < seamFloodCells.Length; s++)
            {
                int domIdx = seamFloodCells[s];
                byte cur = floodBinary[domIdx];
                if (cur == prevSeamFloodBinary[s]) continue;
                prevSeamFloodBinary[s] = cur;
                MarkDirtySeamSectionsFor(domIdx);
            }

            anyFlood = mask != 0;
            activeFloodMask = mask;
            dirtyFloodTex = true;
            floodVersion++;
        }

        private static readonly uint[] RawToPacked = BuildRawToPacked();

        private static uint[] BuildRawToPacked()
        {
            var t = new uint[16];
            for (int m = 0; m < 16; m++)
                t[m] = ((m & 1) != 0 ? 1u : 0u) |
                       ((m & 2) != 0 ? 0x100u : 0u) |
                       ((m & 4) != 0 ? 0x10000u : 0u) |
                       ((m & 8) != 0 ? 0x1000000u : 0u);
            return t;
        }

        private byte FloodMaskAtCell(TerrainGrid tg, int x, int z)
        {
            if (!fr.Contains(x, z)) return 0;
            int ch = FloodChannelOf(tg.TempTerrainAt(fr.Cell(x, z)));
            return ch >= 0 ? (byte)(1 << ch) : (byte)0;
        }

        private void PopulateInnerFloodRing(TerrainGrid tg)
        {
            int sx = snap.sizeX, sz = snap.sizeZ;
            int zLo = Mathf.Max(1, floodMinZ), zHi = Mathf.Min(sz - 2, floodMaxZ);
            for (int z = zLo; z <= zHi; z++)
            {
                if (1 >= floodMinX && 1 <= floodMaxX) floodRaw[snap.Index(1, z)] = FloodMaskAtCell(tg, 1, z);
                if (2 >= floodMinX && 2 <= floodMaxX && sx - 2 > 2) floodRaw[snap.Index(2, z)] = FloodMaskAtCell(tg, 2, z);
                if (sx - 3 >= floodMinX && sx - 3 <= floodMaxX && sx - 3 > 1) floodRaw[snap.Index(sx - 3, z)] = FloodMaskAtCell(tg, sx - 3, z);
                if (sx - 2 >= floodMinX && sx - 2 <= floodMaxX && sx - 2 > 1) floodRaw[snap.Index(sx - 2, z)] = FloodMaskAtCell(tg, sx - 2, z);
            }
            int xLo = Mathf.Max(3, floodMinX), xHi = Mathf.Min(sx - 4, floodMaxX);
            for (int x = xLo; x <= xHi; x++)
            {
                if (1 >= floodMinZ && 1 <= floodMaxZ) floodRaw[snap.Index(x, 1)] = FloodMaskAtCell(tg, x, 1);
                if (2 >= floodMinZ && 2 <= floodMaxZ && sz - 2 > 2) floodRaw[snap.Index(x, 2)] = FloodMaskAtCell(tg, x, 2);
                if (sz - 3 >= floodMinZ && sz - 3 <= floodMaxZ && sz - 3 > 1) floodRaw[snap.Index(x, sz - 3)] = FloodMaskAtCell(tg, x, sz - 3);
                if (sz - 2 >= floodMinZ && sz - 2 <= floodMaxZ && sz - 2 > 1) floodRaw[snap.Index(x, sz - 2)] = FloodMaskAtCell(tg, x, sz - 2);
            }
        }

        private void ClearFloodRect<T>(T[] arr) where T : struct
        {
            int dw = snap.DomainW, wx = snap.widthX, wz = snap.widthZ;
            int len = floodMaxX - floodMinX + 1;
            for (int z = floodMinZ; z <= floodMaxZ; z++)
                System.Array.Clear(arr, (z + wz) * dw + wx + floodMinX, len);
        }

        private void MarkDirtySeamSectionsFor(int domIdx)
        {
            int lx = snap.LocalX(domIdx);
            int pz = snap.LocalZ(domIdx) + fr.originZ;
            int sx0 = Mathf.Max(0, (lx - SmoothTerrainCompat.Radius) / 17);
            int sx1 = Mathf.Min(secW - 1, (lx + SmoothTerrainCompat.Radius) / 17);
            int sz0 = Mathf.Max(secMinZ, (pz - SmoothTerrainCompat.Radius) / 17);
            int sz1 = Mathf.Min(secMaxZ, (pz + SmoothTerrainCompat.Radius) / 17);
            for (int sz = sz0; sz <= sz1; sz++)
                for (int sx = sx0; sx <= sx1; sx++)
                    dirtySeamSections[(sz - secMinZ) * secW + sx] = true;
            anyDirtySeamSection = true;
        }

        public void ConsumeDirtyFloodEdgeSections(List<IntVec3> outCells)
        {
            outCells.Clear();
            if (!anyDirtySeamSection || dirtySeamSections == null) return;
            for (int sz = secMinZ; sz <= secMaxZ; sz++)
            {
                int row = (sz - secMinZ) * secW;
                for (int sx = 0; sx < secW; sx++)
                {
                    if (!dirtySeamSections[row + sx]) continue;
                    dirtySeamSections[row + sx] = false;
                    outCells.Add(new IntVec3(Mathf.Min(sx * 17, fr.sizeX - 1), 0, Mathf.Clamp(sz * 17, fr.originZ, fr.originZ + fr.sizeZ - 1)));
                }
            }
            anyDirtySeamSection = false;
        }

        public TerrainDef FloodDefAtIndex(int domIdx)
        {
            if (floodBinary == null || (uint)domIdx >= (uint)floodBinary.Length) return null;
            byte v = floodBinary[domIdx];
            return v != 0 ? floodDefs[v - 1] : null;
        }

        private static bool Remember(float[] current, float[] previous)
        {
            if (System.MemoryExtensions.SequenceEqual<float>(current, previous)) return false;
            System.Array.Copy(current, previous, current.Length);
            return true;
        }

        private bool Covered(TerrainDef temp) => temp != null && (temp == thinIce || !temp.IsWater);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public void UploadIfDirty()
        {
            if (dirtyTex)
            {
#if BTB_COVERAGE_PROBE
                long uploadStart = System.Diagnostics.Stopwatch.GetTimestamp();
                probeUploads++;
#endif
                dirtyTex = false;
                tex.SetPixels32(px);
                tex.Apply(false);
#if BTB_COVERAGE_PROBE
                probeUploadTicks += System.Diagnostics.Stopwatch.GetTimestamp() - uploadStart;
#endif
            }
            if (dirtyFloodTex && floodTex != null)
            {
                dirtyFloodTex = false;
                floodTex.SetPixels32(floodPx);
                floodTex.Apply(false);
            }
        }

        public byte SnowAt(int x, int z) => snap.InDomain(x, z) ? px[snap.Index(x, z)].r : (byte)0;
        public bool IceAt(int x, int z) => snap.InDomain(x, z) && px[snap.Index(x, z)].g > 0;

        public void Dispose()
        {
            if (tex != null) Object.Destroy(tex);
            if (floodTex != null) Object.Destroy(floodTex);
        }
    }
}
