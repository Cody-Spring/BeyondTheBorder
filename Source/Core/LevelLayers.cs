using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public class LevelLayers
    {
        public const byte Open = 0, Ledge = 1, Rock = 2, Meadow = 3, KindMask = 3, FogBit = 0x10;
        private const int Magic = 0x4C425442;
        private const int GroundMagic = 0x47425442;
        private const int Version = 1, RectVersion = 2;

        public int sizeX, sizeZ, widthX, widthZ, originZ;
        public readonly List<byte[]> kinds = new List<byte[]>();
        public readonly List<LevelGround> grounds = new List<LevelGround>();

        public int Count => kinds.Count;

        public bool Matches(Snapshot s) => s.sizeX == sizeX && s.sizeZ == sizeZ && s.widthX == widthX && s.widthZ == widthZ && s.originZ == originZ;


        public static int AddMissing(LevelLayers layers, Map map, Frame fr, Snapshot snap, AasbBands bands, AasbPeaks peaks)
        {
            int surface = bands.surfaceBand(map), count = bands.bandCount(map);
            int before = layers.kinds.Count;
            int thick = surface + 1 + before < count ? ThickDepth(map, fr) : 0;
            byte[] below = before > 0 ? layers.kinds[before - 1] : null;
            for (int band = surface + 1 + before; band < count; band++)
            {
                CellRect r = bands.rectOfBand(map, band);
                if (r.Width != snap.sizeX || r.Height != snap.sizeZ) break;
                byte[] k = BuildLevel(map, r.minZ, snap, below, thick, peaks, band - surface);
                layers.kinds.Add(k);
                below = k;
            }
            int added = layers.kinds.Count - before;
            for (int l = 0; l < layers.kinds.Count; l++)
            {
                while (layers.grounds.Count <= l) layers.grounds.Add(null);
                if (layers.grounds[l] != null) continue;
                CellRect r = bands.rectOfBand(map, surface + 1 + l);
                layers.grounds[l] = LevelGround.Sample(map, r);
                layers.groundAdded = true;
            }
            return added;
        }

        [NonSerialized] public bool groundAdded;

        public static LevelLayers Empty(Snapshot snap) => new LevelLayers { sizeX = snap.sizeX, sizeZ = snap.sizeZ, widthX = snap.widthX, widthZ = snap.widthZ, originZ = snap.originZ };

        public static int AddMissingTrueLevels(LevelLayers layers, Map map, Frame fr, Snapshot snap, TrueLevelsBinding tl)
        {
            int before = layers.Count, max = Mathf.Min(tl.maxLevel(fr.levelLayout), 16);
            int w = snap.DomainW, h = snap.DomainH, n = w * h;
            byte[] clearance = null;
            for (int level = before + 1; level <= max; level++)
            {
                tl.bandRows(fr.levelLayout, level, out int origin, out _);
                byte[] below = level > 1 ? layers.kinds[level - 2] : null;
                int[] rockDist = null;
                int thinDepth = 0;
                if (below == null)
                {
                    thinDepth = ThinDepth(map, fr);
                    rockDist = new int[n];
                    var q = new Queue<int>();
                    for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
                        for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                        {
                            int i = snap.Index(x, z);
                            bool r;
                            if (snap.InMap(x, z))
                            {
                                Building ed = map.edificeGrid[fr.Index(map, x, z)];
                                r = ed != null && ed.def.building != null && ed.def.building.isNaturalRock;
                            }
                            else r = snap.rock[i] != 0;
                            if (r) rockDist[i] = int.MaxValue;
                            else { rockDist[i] = 0; q.Enqueue(i); }
                        }
                    Bfs(rockDist, q, w, h);
                }
                var k = new byte[n];
                for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
                    for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                    {
                        int i = snap.Index(x, z);
                        if (snap.InMap(x, z))
                        {
                            IntVec3 c = new IntVec3(x, 0, origin + z);
                            TerrainDef t = map.terrainGrid.TerrainAt(c);
                            RoofDef roof = map.roofGrid.RoofAt(c);
                            Building ed = map.edificeGrid[c];
                            bool natRock = ed != null && ed.def.building != null && ed.def.building.isNaturalRock;
                            if (t?.defName == "TL_SolidRock" || natRock) k[i] = roof != null && roof.isNatural && roof.isThickRoof ? Rock : Meadow;
                            else if (t?.defName == "TL_RockSurface" || (t != null && t.natural && roof != null && roof.isNatural)) k[i] = Ledge;
                        }
                        else if (below == null) k[i] = snap.rock[i] != 0 && rockDist[i] >= thinDepth ? Rock : Open;
                        else if ((below[i] & KindMask) == Rock) k[i] = Rock;
                        else if ((below[i] & KindMask) == Meadow) k[i] = Ledge;
                    }
                clearance ??= new byte[n];
                if (level == 1) Terrace(Ledge);
                Terrace(Meadow);

                void Terrace(byte kind)
                {
                    Array.Clear(clearance, 0, n);
                    for (int i = 0; i < n; ++i)
                    {
                        if (k[i] != Rock) continue;
                        int x = i % w;
                        if ((x == 0 || k[i-1] == Rock) && (x+1 == w || k[i+1] == Rock) &&
                            (i < w || k[i-w] == Rock) && (i+w >= n || k[i+w] == Rock)) continue;
                        if (snap.InMap(x - snap.widthX, i / w - snap.widthZ)) continue;
                        int a = i - (x > 0 ? 1 : 0);
                        int b = i + (x+1 < w ? 1 : 0);
                        for (int col = a; col <= b; ++col)
                        {
                            clearance[col] = 1;
                            if (col >= w) clearance[col-w] = 1;
                            if (col+w < n) clearance[col+w] = 1;
                        }
                    }
                    for (int z = 0; z < snap.sizeZ; ++z)
                        Array.Clear(clearance, snap.Index(0, z), snap.sizeX);
                    for (int i = 0; i < n; ++i)
                    {
                        if (k[i] != Rock) continue;
                        int x = i % w;
                        if (clearance[i] == 0 && (x == 0 || clearance[i-1] == 0) &&
                            (x+1 >= w || clearance[i+1] == 0) && (i < w || clearance[i-w] == 0) &&
                            (i+w >= n || clearance[i+w] == 0)) continue;
                        if (!snap.InMap(x - snap.widthX, i / w - snap.widthZ)) k[i] = kind;
                    }
                }
                byte[] kk = k;
                ContinueEdge(k, snap, (x, z) => (byte)(kk[snap.Index(x, z)] & KindMask), snap.seed + 7919 * level + 17);
                for (int i = 0; i < n; i++)
                    if (k[i] == Rock || k[i] == Meadow) k[i] |= FogBit;
                layers.kinds.Add(k);
            }
            return layers.Count - before;
        }

        private static int ThickDepth(Map map, Frame fr) => RoofDepth(map, fr, true, 8, 3);
        private static int ThinDepth(Map map, Frame fr) => RoofDepth(map, fr, false, 4, 2);

        private static int RoofDepth(Map map, Frame fr, bool thickOnly, int maxClamp, int fallback)
        {
            int w = fr.sizeX, h = fr.sizeZ;
            var dist = new int[w * h];
            var q = new Queue<int>();
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = z * w + x;
                    Building ed = map.edificeGrid[fr.Index(map, x, z)];
                    if (ed != null && ed.def.building != null && ed.def.building.isNaturalRock) { dist[i] = int.MaxValue; continue; }
                    dist[i] = 0;
                    q.Enqueue(i);
                }
            }
            Bfs(dist, q, w, h);
            var roofAt = new int[16];
            var total = new int[16];
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    int d = dist[z * w + x];
                    if (d <= 0 || d == int.MaxValue) continue;
                    d = Mathf.Min(d, 15);
                    total[d]++;
                    RoofDef roof = map.roofGrid.RoofAt(fr.Cell(x, z));
                    if (roof != null && roof.isNatural && (!thickOnly || roof.isThickRoof)) roofAt[d]++;
                }
            }
            for (int d = 1; d < 16; d++)
                if (total[d] >= 8 && roofAt[d] * 2 >= total[d]) return Mathf.Clamp(d, 1, maxClamp);
            return fallback;
        }

        private static void Bfs(int[] dist, Queue<int> q, int w, int h)
        {
            while (q.Count > 0)
            {
                int a = q.Dequeue();
                int ax = a % w, az = a / w, nd = dist[a] + 1;
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = ax + dx, nz = az + dz;
                        if (nx < 0 || nz < 0 || nx >= w || nz >= h) continue;
                        int j = nz * w + nx;
                        if (dist[j] > nd) { dist[j] = nd; q.Enqueue(j); }
                    }
                }
            }
        }

        public static byte InBandKind(Map map, int x, int originZ, int z)
        {
            var c = new IntVec3(x, 0, originZ + z);
            Building ed = map.edificeGrid[c];
            if (ed != null && (ed.def.mineable || (ed.def.building != null && ed.def.building.isNaturalRock))) return Rock;
            TerrainDef t = map.terrainGrid.TerrainAt(c);
            if (t == null) return Open;
            if (t.defName == "AB_MountainTop") return Ledge;
            if (t.dontRender || t.defName == "AB_RoofSurface") return Open;
            return Meadow;
        }

        private static byte[] BuildLevel(Map map, int originZ, Snapshot snap, byte[] below, int thick, AasbPeaks peaks, int level)
        {
            int W = snap.DomainW, H = snap.DomainH, n = W * H, swx = snap.widthX, swz = snap.widthZ;
            int sx = snap.sizeX, sz = snap.sizeZ;
            byte InMapKind(int x, int z) => InBandKind(map, x, originZ, z);
            bool IsBase(int i, int x, int z)
            {
                if (below != null) return (below[i] & KindMask) == Rock;
                return snap.rock[i] != 0 && snap.rockDefs[snap.rock[i] - 1] != null;
            }

            var solid = new bool[n];
            if (below != null)
            {
                for (int z = -swz; z < sz + swz; z++)
                    for (int x = -swx; x < sx + swx; x++)
                        if (!snap.InMap(x, z)) { int i = snap.Index(x, z); solid[i] = IsBase(i, x, z); }
            }
            else
            {
                var dist = new int[n];
                var q = new Queue<int>();
                for (int z = -swz; z < sz + swz; z++)
                {
                    for (int x = -swx; x < sx + swx; x++)
                    {
                        int i = snap.Index(x, z);
                        bool b;
                        if (snap.InMap(x, z))
                        {
                            Building ed = map.edificeGrid[new IntVec3(x, 0, snap.originZ + z)];
                            b = ed != null && ed.def.building != null && ed.def.building.isNaturalRock;
                        }
                        else b = IsBase(i, x, z);
                        if (b) dist[i] = int.MaxValue;
                        else { dist[i] = 0; q.Enqueue(i); }
                    }
                }
                Bfs(dist, q, W, H);
                var seen = new bool[n];
                var cells = new List<int>();
                for (int start = 0; start < n; start++)
                {
                    int x0 = start % W - swx, z0 = start / W - swz;
                    if (seen[start] || snap.InMap(x0, z0) || !IsBase(start, x0, z0)) continue;
                    cells.Clear();
                    bool rises = false;
                    seen[start] = true;
                    q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        int a = q.Dequeue();
                        cells.Add(a);
                        int ax = a % W - swx, az = a / W - swz;
                        if (dist[a] >= thick) rises = true;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0) continue;
                                int nx = ax + dx, nz = az + dz;
                                if (!snap.InDomain(nx, nz)) continue;
                                if (snap.InMap(nx, nz)) { if (InMapKind(nx, nz) != Open) rises = true; continue; }
                                int j = snap.Index(nx, nz);
                                if (seen[j] || !IsBase(j, nx, nz)) continue;
                                seen[j] = true;
                                q.Enqueue(j);
                            }
                        }
                    }
                    if (rises) foreach (int c in cells) solid[c] = true;
                }
            }

            var edge = new int[n];
            {
                var q = new Queue<int>();
                for (int z = -swz; z < sz + swz; z++)
                {
                    for (int x = -swx; x < sx + swx; x++)
                    {
                        int i = snap.Index(x, z);
                        bool s;
                        if (snap.InMap(x, z))
                        {
                            bool rim = x == 0 || z == 0 || x == sx - 1 || z == sz - 1;
                            s = !rim || InMapKind(x, z) != Open;
                        }
                        else s = solid[i];
                        if (s) edge[i] = GridDistance.Unreached;
                        else { edge[i] = 0; q.Enqueue(i); }
                    }
                }
                GridDistance.Fill(edge, W, H);
            }

            var kind = new byte[n];
            int ns = snap.seed + 7919 * level;
            for (int z = -swz; z < sz + swz; z++)
            {
                for (int x = -swx; x < sx + swx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    if (!solid[i]) continue;
                    float d = edge[i] / (float)GridDistance.Step + (Noise.Fbm(x * 0.16f, z * 0.16f, ns + 3) - 0.5f) * 2.2f;
                    byte k;
                    if (!peaks.naturalPeaks) k = d <= 1.5f ? Ledge : Rock;
                    else if (d > 1.5f && MeadowNoise(x, z, peaks.meadowScale, ns) > peaks.meadowCutoff) k = Meadow;
                    else k = d <= TerraceWidth(Noise01(x * 0.035f, z * 0.035f, ns + 2), peaks.terraceMax) + 0.5f ? Ledge : Rock;
                    kind[i] = k;
                }
            }
            ContinueEdge(kind, snap, InMapKind, ns);

            var fogDist = new int[n];
            {
                var q = new Queue<int>();
                for (int z = -swz; z < sz + swz; z++)
                {
                    for (int x = -swx; x < sx + swx; x++)
                    {
                        int i = snap.Index(x, z);
                        bool rock = snap.InMap(x, z) ? (x > 0 && z > 0 && x < sx - 1 && z < sz - 1) || InMapKind(x, z) == Rock : kind[i] == Rock;
                        if (rock) fogDist[i] = GridDistance.Unreached;
                        else { fogDist[i] = 0; q.Enqueue(i); }
                    }
                }
                GridDistance.Fill(fogDist, W, H);
            }
            for (int i = 0; i < n; i++)
                if (kind[i] == Rock && fogDist[i] >= 2 * GridDistance.Step) kind[i] |= FogBit;
            return kind;
        }

        private const int LobeMaxDepth = 14;

        private static void ContinueEdge(byte[] kind, Snapshot snap, Func<int, int, byte> inMapKind, int seed)
        {
            int sx = snap.sizeX, sz = snap.sizeZ, W = snap.DomainW, H = snap.DomainH, n = W * H;
            var best = new float[n];
            var lobe = new byte[n];
            for (int i = 0; i < n; i++) best[i] = 0f;
            for (int side = 0; side < 4; side++)
            {
                int len = side < 2 ? sx : sz, reachOut = side < 2 ? snap.widthZ : snap.widthX;
                int t0 = 0;
                while (t0 < len)
                {
                    byte k = EdgeKind(side, t0, sx, sz, inMapKind);
                    int t1 = t0;
                    while (t1 + 1 < len && EdgeKind(side, t1 + 1, sx, sz, inMapKind) == k) t1++;
                    int runLen = t1 - t0 + 1;
                    float half = runLen * 0.5f + 1.5f, mid = (t0 + t1) * 0.5f;
                    float depth = Mathf.Clamp(runLen * 0.6f, 2.5f, LobeMaxDepth);
                    int amax = Mathf.Min(reachOut, Mathf.CeilToInt(depth * 1.4f) + 3);
                    int lmax = Mathf.CeilToInt(half * 1.3f) + 3;
                    for (int a = 1; a <= amax; a++)
                    {
                        for (int l = -lmax; l <= lmax; l++)
                        {
                            int t = Mathf.RoundToInt(mid) + l;
                            int x = side < 2 ? t : side == 2 ? -a : sx - 1 + a;
                            int z = side >= 2 ? t : side == 0 ? -a : sz - 1 + a;
                            if (!snap.InDomain(x, z) || snap.InMap(x, z)) continue;
                            float wa = (Noise.Fbm(x * 0.07f, z * 0.07f, seed + 31) - 0.5f) * 9f + (Noise.Fbm(x * 0.22f, z * 0.22f, seed + 33) - 0.5f) * 3f;
                            float wl = (Noise.Fbm(x * 0.07f + 7.7f, z * 0.07f - 3.1f, seed + 37) - 0.5f) * 9f + (Noise.Fbm(x * 0.22f + 2.9f, z * 0.22f + 8.3f, seed + 39) - 0.5f) * 3f;
                            float ramp = Mathf.Clamp01(a / 4f);
                            float da = (a + wa * ramp) / depth, dl = (t + wl * ramp - mid) / half;
                            float score = 1f - Mathf.Sqrt(da * da + dl * dl) + (Noise.Fbm(x * 0.12f, z * 0.12f, seed + 101 * (side * 4099 + t0 + 1)) - 0.5f) * 0.35f * ramp;
                            if (score <= 0f) continue;
                            int i = snap.Index(x, z);
                            if (score > best[i]) { best[i] = score; lobe[i] = (byte)(k + 1); }
                        }
                    }
                    t0 = t1 + 1;
                }
            }
            for (int i = 0; i < n; i++)
                if (lobe[i] != 0) kind[i] = (byte)(lobe[i] - 1);

            var rim = new List<int>();
            for (int z = -snap.widthZ; z < sz + snap.widthZ; z++)
                for (int x = -snap.widthX; x < sx + snap.widthX; x++)
                {
                    int i = snap.Index(x, z);
                    if (lobe[i] == 0) continue;
                    byte k = kind[i];
                    if (k != Rock && k != Meadow) continue;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if ((dx == 0 && dz == 0) || !snap.InDomain(nx, nz)) continue;
                            byte nk = snap.InMap(nx, nz) ? inMapKind(nx, nz) : kind[snap.Index(nx, nz)];
                            if (nk == Open) { rim.Add(i); dz = 2; break; }
                        }
                }
            foreach (int i in rim) kind[i] = Ledge;
        }

        private static byte EdgeKind(int side, int t, int sx, int sz, Func<int, int, byte> inMapKind)
        {
            int x = side < 2 ? t : side == 2 ? 0 : sx - 1;
            int z = side >= 2 ? t : side == 0 ? 0 : sz - 1;
            return inMapKind(x, z);
        }

        private static float MeadowNoise(int x, int z, float scale, int seed)
        {
            float wx = (Noise.Fbm(x * 0.06f, z * 0.06f, seed + 41) - 0.5f) * 14f;
            float wz = (Noise.Fbm(x * 0.06f + 13.1f, z * 0.06f - 5.3f, seed + 43) - 0.5f) * 14f;
            return Noise01((x + wx) * scale, (z + wz) * scale, seed + 1) + (Noise.Fbm(x * 0.11f, z * 0.11f, seed + 47) - 0.5f) * 0.25f;
        }

        private static float Noise01(float x, float z, int seed) => Mathf.Clamp01((Noise.Fbm(x, z, seed) - 0.5f) * 2.4f + 0.5f);

        private static int TerraceWidth(float noise, int max)
        {
            if (noise < 0.5f || max <= 1) return 1;
            return Mathf.Clamp(1 + Mathf.FloorToInt(Mathf.Pow(Mathf.InverseLerp(0.5f, 1f, noise), 1.6f) * max), 1, max);
        }


        public Snapshot LevelSnapshot(Snapshot surface, int level, bool trueLevels = false, byte[] renderKinds = null)
        {
            byte[] k = renderKinds ?? RenderKinds(level, trueLevels);
            var s = Snapshot.Create(new IntVec3(sizeX, 1, sizeZ), widthX, widthZ, surface.seed + level);
            s.originZ = surface.originZ;
            s.flags = surface.flags;
            TerrainDef open = DefDatabase<TerrainDef>.GetNamedSilentFail(trueLevels ? "TL_OpenAir" : "AB_OpenAir");
            TerrainDef top = DefDatabase<TerrainDef>.GetNamedSilentFail(trueLevels ? "TL_RockSurface" : "AB_MountainTop");
            TerrainDef solid = trueLevels ? DefDatabase<TerrainDef>.GetNamedSilentFail("TL_SolidRock") : null;
            if (open == null || top == null) return null;
            ushort openIdx = s.TerrainIndexFor(open), topIdx = s.TerrainIndexFor(top), solidIdx = s.TerrainIndexFor(solid ?? top);
            ThingDef fallbackRock = null;
            for (int i = 0; i < surface.rockDefs.Length && fallbackRock == null; i++) fallbackRock = surface.rockDefs[i];
            fallbackRock ??= ThingDefOf.Granite;
            for (int i = 0; i < k.Length; i++)
            {
                int x = s.LocalX(i), z = s.LocalZ(i);
                if (s.InMap(x, z)) { s.terrain[i] = openIdx; continue; }
                switch (k[i] & KindMask)
                {
                    case Ledge:
                        s.terrain[i] = topIdx;
                        break;
                    case Rock:
                    case Meadow:
                        if (trueLevels)
                        {
                            ThingDef tlRock = ResolveRock(surface, x, z, fallbackRock);
                            s.rock[i] = s.RockIndexFor(tlRock);
                            s.terrain[i] = (k[i] & FogBit) != 0 ? solidIdx : s.TerrainIndexFor(tlRock?.building?.naturalTerrain ?? top);
                            break;
                        }
                        if ((k[i] & KindMask) == Rock)
                        {
                            s.terrain[i] = topIdx;
                            ThingDef r = surface.rock[i] != 0 ? surface.rockDefs[surface.rock[i] - 1] : null;
                            s.rock[i] = s.RockIndexFor(r ?? fallbackRock);
                        }
                        else
                        {
                            TerrainDef t = surface.terrainDefs[surface.terrain[i]];
                            if (t == null || t.IsWater || t.fertility <= 0f) t = TerrainDefOf.Soil;
                            s.terrain[i] = s.TerrainIndexFor(t);
                        }
                        break;
                    default:
                        s.terrain[i] = openIdx;
                        break;
                }
            }
            if (!trueLevels && level - 1 < grounds.Count && grounds[level - 1] != null)
                grounds[level - 1].Paint(s, k, surface.seed + 104729 * level);
            s.ResolveDefs();
            return s;
        }

        private static ThingDef ResolveRock(Snapshot surface, int x, int z, ThingDef fallback)
        {
            int idx = surface.Index(x, z);
            if (surface.rock[idx] != 0 && surface.rockDefs[surface.rock[idx] - 1] != null)
                return surface.rockDefs[surface.rock[idx] - 1];
            for (int r = 1; r <= 4; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                        int nx = x + dx, nz = z + dz;
                        if (!surface.InDomain(nx, nz) || surface.InMap(nx, nz)) continue;
                        byte sr = surface.rock[surface.Index(nx, nz)];
                        if (sr != 0 && surface.rockDefs[sr - 1] != null) return surface.rockDefs[sr - 1];
                    }
            return fallback;
        }

        public byte[] RenderKinds(int level, bool trueLevels) => kinds[level - 1];

        public byte[] RenderKinds(int level, bool trueLevels, Map map, int originZ, Snapshot surface)
        {
            byte[] src = kinds[level - 1];
            if (!trueLevels || surface == null) return src;
            var rk = new byte[src.Length];
            Array.Copy(src, rk, src.Length);
            if (level == 1)
            {
                for (int z = -surface.widthZ; z < surface.sizeZ + surface.widthZ; z++)
                    for (int x = -surface.widthX; x < surface.sizeX + surface.widthX; x++)
                    {
                        if (surface.InMap(x, z)) continue;
                        int i = surface.Index(x, z);
                        if ((rk[i] & KindMask) != Ledge || surface.rock[i] == 0) continue;
                        bool seamTop = false;
                        if (map != null)
                        {
                            for (int d = 0; d < 4; d++)
                            {
                                IntVec3 o = GenAdj.CardinalDirections[d];
                                int nx = x + o.x, nz = z + o.z;
                                if (surface.InMap(nx, nz) && map.terrainGrid.TerrainAt(new IntVec3(nx, 0, originZ + nz))?.defName == "TL_RockSurface")
                                {
                                    seamTop = true;
                                    break;
                                }
                            }
                        }
                        if (seamTop) continue;
                        bool openEdge = false;
                        for (int dz = -1; dz <= 1 && !openEdge; dz++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0) continue;
                                int nx = x + dx, nz = z + dz;
                                if (!surface.InDomain(nx, nz)) continue;
                                if (surface.InMap(nx, nz))
                                {
                                    if (map != null)
                                    {
                                        Building ed = map.edificeGrid[new IntVec3(nx, 0, surface.originZ + nz)];
                                        if (ed == null || ed.def.building == null || !ed.def.building.isNaturalRock) openEdge = true;
                                    }
                                }
                                else if (surface.rock[surface.Index(nx, nz)] == 0)
                                {
                                    openEdge = true;
                                }
                                if (openEdge) break;
                            }
                        if (openEdge) rk[i] = Open;
                    }
            }
            bool IsSolid(int x, int z)
            {
                if (!surface.InDomain(x, z)) return true;
                if (surface.InMap(x, z))
                {
                    if (map == null) return true;
                    var c = new IntVec3(x, 0, originZ + z);
                    if (map.terrainGrid.TerrainAt(c)?.defName == "TL_SolidRock") return true;
                    Building ed = map.edificeGrid[c];
                    return ed != null && ed.def.building != null && ed.def.building.isNaturalRock;
                }
                byte k = (byte)(rk[surface.Index(x, z)] & KindMask);
                return k == Rock || k == Meadow;
            }
            for (int z = -surface.widthZ; z < surface.sizeZ + surface.widthZ; z++)
                for (int x = -surface.widthX; x < surface.sizeX + surface.widthX; x++)
                {
                    if (surface.InMap(x, z)) continue;
                    int i = surface.Index(x, z);
                    byte k = (byte)(rk[i] & KindMask);
                    if (k != Rock && k != Meadow) continue;
                    bool exposed = false;
                    for (int dz = -1; dz <= 1 && !exposed; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                            if ((dx != 0 || dz != 0) && !IsSolid(x + dx, z + dz)) exposed = true;
                    rk[i] = exposed ? k : (byte)(k | FogBit);
                }
            return rk;
        }

        public bool Fogged(int level, int index) => (kinds[level - 1][index] & FogBit) != 0;


        public string Serialize()
        {
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                using (var w = new BinaryWriter(ds))
                {
                    bool rect = widthX != widthZ;
                    w.Write(Magic); w.Write(rect ? RectVersion : Version);
                    w.Write(sizeX); w.Write(sizeZ); w.Write(widthX); w.Write(originZ);
                    if (rect) w.Write(widthZ);
                    w.Write(kinds.Count);
                    foreach (byte[] k in kinds) { w.Write(k.Length); w.Write(k); }
                    w.Write(GroundMagic);
                    w.Write(grounds.Count);
                    foreach (LevelGround g in grounds)
                    {
                        w.Write(g != null);
                        g?.Write(w);
                    }
                }
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        public static LevelLayers TryDeserialize(string raw)
        {
            try
            {
                using (var ms = new MemoryStream(Convert.FromBase64String(raw)))
                using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (var r = new BinaryReader(ds))
                {
                    if (r.ReadInt32() != Magic) return null;
                    int ver = r.ReadInt32();
                    if (ver != Version && ver != RectVersion) return null;
                    var l = new LevelLayers { sizeX = r.ReadInt32(), sizeZ = r.ReadInt32(), widthX = r.ReadInt32(), originZ = r.ReadInt32() };
                    l.widthZ = ver == RectVersion ? r.ReadInt32() : l.widthX;
                    int count = r.ReadInt32();
                    long nl = (long)(l.sizeX + 2 * l.widthX) * (l.sizeZ + 2 * l.widthZ);
                    if (nl <= 0 || nl > Snapshot.MaxDomainCells) return null;
                    int n = (int)nl;

                    if (count < 0 || count > 16) return null;
                    for (int i = 0; i < count; i++)
                    {
                        int len = r.ReadInt32();
                        if (len != n) return null;
                        byte[] k = r.ReadBytes(len);
                        if (k.Length != len) return null;
                        l.kinds.Add(k);
                    }
                    try
                    {
                        if (r.ReadInt32() == GroundMagic)
                        {
                            int gc = r.ReadInt32();
                            for (int i = 0; i < gc && i < 16; i++) l.grounds.Add(r.ReadBoolean() ? LevelGround.Read(r) : null);
                        }
                    }
                    catch (EndOfStreamException) { l.grounds.Clear(); }
                    return l;
                }
            }
            catch
            {
                return null;
            }
        }
    }

    public struct AasbPeaks
    {
        public bool naturalPeaks;
        public float meadowCutoff, meadowScale;
        public int terraceMax;

        public static AasbPeaks Read()
        {
            var p = new AasbPeaks { naturalPeaks = true, meadowCutoff = 0.6f, meadowScale = 0.024f, terraceMax = 4 };
            try
            {
                Type mod = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABMod");
                object s = mod == null ? null : AccessTools.Property(mod, "Settings")?.GetValue(null);
                if (s == null) return p;
                Type t = s.GetType();
                if (AccessTools.Field(t, "naturalPeaks")?.GetValue(s) is bool np) p.naturalPeaks = np;
                if (AccessTools.Field(t, "peakMeadowCutoff")?.GetValue(s) is float mc) p.meadowCutoff = Mathf.Clamp(mc, 0.45f, 0.75f);
                if (AccessTools.Field(t, "peakMeadowScale")?.GetValue(s) is float ms) p.meadowScale = Mathf.Clamp(ms, 0.012f, 0.048f);
                if (AccessTools.Field(t, "peakTerraceMax")?.GetValue(s) is int tm) p.terraceMax = Mathf.Clamp(tm, 1, 6);
            }
            catch { }
            return p;
        }
    }
}
