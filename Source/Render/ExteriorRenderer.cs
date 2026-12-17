using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public class ExteriorChunk
    {
        public int minX, minZ, maxX, maxZ;
        public float bMinX, bMinZ, bMaxX, bMaxZ;
        public readonly List<DrawPart> ground = new List<DrawPart>();
        public readonly List<DrawPart> water = new List<DrawPart>();
        internal sealed class SeamSubStrip
        {
            public int minX, minZ, maxX, maxZ;
            public bool dirty;
            public readonly List<DrawPart> ground = new(), water = new();
            public readonly List<Material> groundMats = new(), waterMats = new();
        }
        public readonly List<DrawPart> seamGround = new(), seamWater = new();
        internal SeamSubStrip[] seamStrips;
        internal bool seamOwnedByStrips;
        internal ushort[] seamBuiltTemp;
        internal short[] seamCellX, seamCellZ;
        public bool hasStrip;
        public int stripMinX, stripMinZ, stripMaxX, stripMaxZ;
        public readonly List<DrawPart> overlay = new List<DrawPart>();
        public readonly List<DrawPart> pollutionClouds = new List<DrawPart>();
        public readonly List<DrawPart> fixedThings = new();
        public readonly List<DrawPart> fixedShadows = new();
        public bool fixedThingsDirty = true;
        public readonly List<DrawPart> things = new List<DrawPart>();
        public List<DrawPart>[] levelThings;
        public readonly List<DrawPart> shadows = new List<DrawPart>();
        public List<DrawPart>[] levelShadows;
        public readonly List<DrawPart> snow = new List<DrawPart>();
        public readonly List<DrawPart> ice = new List<DrawPart>();
        internal readonly List<PlantProbe> probes = new();
        internal readonly record struct PlantProbe(int cell, int def, short hideThreshold, bool snow, bool ice, bool hasShadow, bool realtime);
        internal sealed class PlantBucket
        {
            public int[] decos;
            public PlantProbe[] probes;
            public byte[] builtState;
            public byte[] cachedState;
            public int[] quadStart;
            public ushort[] quadCount;
            public readonly List<DrawPart> things = new(), shadows = new();
            public readonly List<Material> thingMats = new(), shadowMats = new();
            public readonly List<Material> cacheMats = new();
            public readonly Dictionary<Material, int> cacheMatMap = new();
            public readonly List<PlantQuad> quadPool = new();
            public readonly List<int> quadVert = new();
            public int[] matVerts, matDead;
            public readonly int[] rendered = new int[DecoKind.Count];
            public int liveQuads;
            public bool dirty = true, shadowsDirty = true, hasShadows, canCacheQuads = true;
            public float builtAt = -100f;
        }
        internal PlantBucket[] plantBuckets;
        internal bool thingsOwnedByBuckets;
        public readonly List<int> decos = new List<int>();
        internal List<int> stableDecos, seasonalDecos;
        internal int[] stableCounts;
        internal List<PrintLayer.Prefix> stableSprites, stableShadows;
        public readonly int[] rendered = new int[DecoKind.Count];
        public int[] seamCells;
        public List<int> bridges;
        public bool hasWork, built, failed, groundDirty, thingsDirty, shadowsDirty;
        public float thingsBuiltAt = -100f;
        public bool iceDirty;
        public int iceSig;
        public float groundBuiltAt = -100f;
        public List<Material> thingMats, shadowMats;
        public readonly List<Material> groundMats = new(), waterMats = new(), seamGroundMats = new(), seamWaterMats = new();
        public List<Material>[] levelMats, levelShadowMats;
        internal bool[] staleLevels;
        public int seamSig, thingsSig, seamRevision = -1, plantRevision = -1;
        public int rubbleCount, rubbleHash;
    }

    [StaticConstructorOnStartup]
    public partial class ExteriorRenderer
    {
        public const int ChunkSize = 64;
        public const float Overhang = 3f;

        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private readonly ExteriorChunk[] chunks;
        private readonly List<DrawPart> globalParts = new List<DrawPart>();
        private ExteriorLocalLight localLight;
        private ExteriorAwareness awareness;
        private CompatHost compat;
        internal CompatHost Compat => compat;
        private IsoRimCompat isoRim;
        private readonly List<DrawPart> hazeParts = new List<DrawPart>();
        private readonly List<DrawPart> cloudParts = new List<DrawPart>();
        private Material cloudMat;
        private bool cloudUnavailable;
        private MaterialPropertyBlock cloudProperties;
        private int cloudFlashTick = -1;
        private float cloudFlash;
        private WeatherEvent cloudEvent;
        private float cloudFlashSeed;
        private float cloudDriftPhase;
        private float cloudDriftLastTime = -1f;
        private readonly Material snowMat, iceMat;
        private Material sandMat;
        private bool sandMatAttempted;
        private readonly Material[] floodMats = new Material[4];
        private readonly Material[] floodDepthMats = new Material[4];
        private readonly bool[] floodMatAttempted = new bool[4];
        private readonly Dictionary<(int x, int z), Texture2D> flowPages = new();
        private readonly Dictionary<(TerrainDef def, int x, int z), Material> flowMats = new();
        private Vector4 domainVec;
        private int domainBandZ;
        private static readonly int BtbDomainId = Shader.PropertyToID("_BtbDomain");
        private static readonly int BtbFloodChannelId = Shader.PropertyToID("_BtbFloodChannel");
        private static readonly int BtbSmoothEdgeId = Shader.PropertyToID("_BtbSmoothEdge");
        private static readonly int BtbFloodTexId = Shader.PropertyToID("_CovTex");
        private PrintLayer printer, waterPrinter;
        private bool[] leafless;

        private bool wrSnowOn;
        private byte[] snowMode;
        private readonly byte[] wrStageLut = new byte[256];
        private readonly bool[] wrOverLut = new bool[256], vanOverLut = new bool[256];
        private float nextWrCheck;
        private int wrSettingsVersion = -1;
        private Vector2[] realtimePlantSize;
        private bool sigStale = true;
        private int warmCursor;
        private bool warmComplete;
        private BatchViews wideThings, wideFixedThings;
        private Func<IEnumerable<DrawPart>> thingSource, fixedThingSource;
        private WideBatch wideGround, regionalGround, lowerGround, wideSnow, wideIce;
        private int floodBatchGen;
        private float nextFloodSeamDirtyAt;
        private readonly List<IntVec3> tmpFloodDirtyCells = new List<IntVec3>();
        private ExteriorRenderer upperGround;
        private int groundGeneration, upperGeneration;
        private bool failedGround;

        internal void SetUpperGround(ExteriorRenderer above)
        {
            if (above.levelKinds == null || above.smooth != null || above.failedGround ||
                !above.warmComplete || (debugSkip & SkipGround) != 0) return;
            upperGround = above;
            upperGeneration = above.groundGeneration;
        }

        private bool CoveredAbove(DrawPart p)
        {
            int left = Mathf.FloorToInt(p.minX) - 1, right = Mathf.CeilToInt(p.maxX);
            int bottom = Mathf.FloorToInt(p.minZ) - 1, top = Mathf.CeilToInt(p.maxZ);
            if (!snap.InDomain(left, bottom) || !snap.InDomain(right, top)) return false;
            for (int z = bottom; z <= top; z++)
                for (int x = left; x <= right; x++)
                {
                    if (snap.InMap(x, z)) return false;
                    int i = snap.Index(x, z);
                    if (fr.levelLayout != null && (upperGround.levelKinds[i] & LevelLayers.FogBit) == 0) return false;
                    if ((upperGround.levelKinds[i] & LevelLayers.KindMask) != LevelLayers.Rock ||
                        upperGround.EffectiveRock(i) == null) return false;
                }
            return upperGround.MatFor(new TKey { def = TerrainDefOf.Underwall }, false)?.shader == ShaderDatabase.TerrainHard;
        }
        private int groundFrames;

        private void ReleaseGround()
        {
            InvalidateStaticCache();
            ordered?.Release();
            ordered = null;
            groundGeneration++;
            lowerGround?.Release();
            lowerGround = null;
            regionalGround?.Release();
            regionalGround = null;
            wideGround?.Release();
            wideSnow?.Release();
            wideIce?.Release();
            wideGround = wideSnow = wideIce = null;
            floodBatchGen++;
            groundFrames = 0;
        }

        private IEnumerable<DrawPart> GroundParts(int pass, bool lower = false)
        {
            foreach (var c in chunks)
            {
                if (c.failed) continue;
                foreach (var p in pass == 0 ? c.ground : pass == 1 ? c.snow : c.ice)
                    if (!lower || !CoveredAbove(p)) yield return p;
                if (pass == 0) foreach (var p in c.water) yield return p;
            }
        }


        private int wideFrames, wideFixedFrames;
        private float wideRetryAt, wideSeasonalMergeAt, wideSeasonalMergeDeadline;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void InvalidateSeasonalWide()
        {
            InvalidateStaticCache();
            ordered?.Release();
            ordered = null;
            if ((debugOpt & OptNoPreserveWide) != 0)
            {
                if (wideThings != null || wideRetryAt > 0f) wideRetryAt = Time.realtimeSinceStartup + 3.5f;
                wideThings?.Release();
                wideThings = null;
                wideFrames = 0;
                return;
            }
            wideThings?.Invalidate();
            float now = Time.realtimeSinceStartup;
            if (wideSeasonalMergeDeadline <= 0f) wideSeasonalMergeDeadline = now + 0.6f;
            wideSeasonalMergeAt = Math.Min(now + 0.15f, wideSeasonalMergeDeadline);
        }

        private void InvalidateWide(bool release = false)
        {
            InvalidateStaticCache();
            ordered?.Release();
            ordered = null;
            if (release || (debugOpt & OptNoPreserveWide) != 0)
            {
                if (!release && (wideThings != null || wideRetryAt > 0f)) wideRetryAt = Time.realtimeSinceStartup + 3.5f;
                wideFixedThings?.Release();
                wideFixedThings = null;
                wideFixedFrames = 0;
                wideThings?.Release();
                wideThings = null;
                wideFrames = 0;
                return;
            }
            wideFixedThings?.Invalidate();
            wideThings?.Invalidate();
        }

        private OrderedBatch ordered;
        private int orderedKind, orderedFrames;
        private List<DrawPart>[] orderedStay;
        private OrderedBatch NewOrdered(int kind)
        {
            var list = new List<OrderedBatch.Source>();
            var blocked = new HashSet<int>();
            void Block(List<DrawPart> parts) { foreach (var p in parts) if (p.mat != null) blocked.Add(p.mat.renderQueue); }
            foreach (var c in chunks)
            {
                if (c.failed) continue;
                Block(c.ground); Block(c.water); Block(c.seamGround); Block(c.seamWater);
                Block(c.ice); Block(c.snow); Block(c.overlay); Block(c.pollutionClouds);
            }
            if (sandMat != null) blocked.Add(sandMat.renderQueue);
            bool sprites = kind == 2;
            orderedStay = sprites ? new List<DrawPart>[chunks.Length] : null;
            for (int i = 0; i < chunks.Length; i++)
            {
                var c = chunks[i];
                if (c.failed) continue;
                void Add(List<DrawPart> parts, bool sprite)
                {
                    foreach (var p in parts)
                    {
                        if (sprites && p.mat != null && blocked.Contains(p.mat.renderQueue))
                        {
                            (orderedStay[i] ??= new List<DrawPart>()).Add(p);
                            continue;
                        }
                        if (sprites) list.Add(new OrderedBatch.Source { part = p });
                        if (sprite && p.shadowReceiver != null) list.Add(new OrderedBatch.Source { part = p, receiver = true });
                    }
                }
                Add(c.fixedThings, true);
                Add(c.things, true);
                if (!sprites || !shadowsOn) continue;
                Add(c.fixedShadows, false);
                Add(c.shadows, false);
            }
            return new OrderedBatch(list, shiftZ, blocked);
        }

        private IEnumerable<DrawPart> WideParts()
        {
            foreach (var c in chunks)
            {
                if (c.failed) continue;
                foreach (var p in c.fixedThings) yield return p;
                foreach (var p in c.things) yield return p;
                if (!shadowsOn) continue;
                foreach (var p in c.fixedShadows) yield return p;
                foreach (var p in c.shadows) yield return p;
            }
        }

        private IEnumerable<DrawPart> WideFixedParts()
        {
            foreach (var c in chunks)
            {
                if (c.failed) continue;
                foreach (var p in c.fixedThings) yield return p;
                if (!shadowsOn) continue;
                foreach (var p in c.fixedShadows) yield return p;
            }
        }

        private IEnumerable<DrawPart> WideSeasonalParts()
        {
            foreach (var c in chunks)
            {
                if (c.failed) continue;
                foreach (var p in c.things) yield return p;
                if (!shadowsOn) continue;
                foreach (var p in c.shadows) yield return p;
            }
        }
        private int coverageFrame = -1, coverageTick = -1, signatureEpoch = -1;
        private float nextWinterSample;
        private int coverageEpoch = -1, checkedCoverageVersion = -1, seamRevision, plantRevision;
        private readonly int waterLayer;
        private readonly int baseLayer;
        private readonly int seamDepth;
        private readonly SmoothTerrainCompat smooth;
        private SmoothGround smoothGround;
        private static bool smoothFailed;
        private static readonly int GravshipExcludeLayer = LayerMask.NameToLayer("GravshipExclude");

        private static Material hazeMat;
        private static Material pollutionCloudMat;
        private MaterialPropertyBlock pollutionCloudProperties;
        private static bool loggedBuildError;

        private readonly ScatteredStones stones;
        private byte[] blockers;
        private Dictionary<Color32, Graphic> rubbleGraphics;

        private bool shadowsOn;
        private PrintLayer shadowPrinter;
        private Dictionary<Material, Material> shadowReceivers;
        private const float ShadowReach = 15f;

        private readonly float[] levelScales;
        private readonly Mesh curtainMesh;
        private static Material depthCurtainMat;

        public static int debugSkip;
        public static int debugOpt;
        public const int OptNoPreserveWide = 1 << 0, OptNoPlantTiles = 1 << 1;
        public const int SkipGround = 1, SkipWater = 2, SkipFog = 4, SkipEdgeShadows = 8, SkipRocks = 16, SkipDecos = 32, SkipDecoShadows = 64, SkipCoverage = 128;
        public const int SkipHaze = 256, SkipLight = 512, SkipDepthCurtain = 1024, KeepAasbCurtain = 2048, KeepAasbEdgeFog = 4096;
        public const int SkipRubble = 1 << 16;
        public const int SkipSkyLightOverlay = 1 << 17, SkipSkyShadowMask = 1 << 18, SkipEdgeFans = 1 << 19;
        public const int KeepThingDepth = 1 << 20, SkipRainMask = 1 << 21, KeepWeatherAltitude = 1 << 22, KeepRainStencil = 1 << 23;
        public const int KeepEdgeShadowQueue = 1 << 26, SkipEdgeOverhang = 1 << 27;
        public const int SkipShadowReceivers = 1 << 24;
        public const int SkipRuins = 1 << 28, SkipWideBatch = 1 << 29;
        public const int TryOrderedSprites = 1 << 25, SkipReceiverBatch = 1 << 30;
        public const int SkipSectionOverhang = 1 << 14, SkipCommandReplay = 1 << 15;
        public const int SkipSeamSplit = 1 << 13;
        private const int SeamSubStripSize = 16;
        public static readonly long[] phaseSamples = new long[24];
        private static long phaseAt;
        private static int phaseDraws;
        [System.Diagnostics.Conditional("BTB_PROBE")]
        private static void Phase(int i, int draws)
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            if (i >= 0) { phaseSamples[2 * i] += t - phaseAt; phaseSamples[2 * i + 1] += draws - phaseDraws; }
            phaseDraws = draws;
            phaseAt = t;
        }

        public int ChunkCount => chunks.Length;

        private readonly byte[] levelKinds;
        private readonly Snapshot surfaceSnap;
        public bool IsLevel => levelKinds != null;
        private bool IsAasbLevel => levelKinds != null && fr.levelLayout == null;
        private bool IsTrueLevelsLevel => levelKinds != null && fr.levelLayout != null;

        private FogVeil fogVeil;
        private int fogVeilPerimeterSig;
        internal ThingDef[] VeilRock => fogVeil?.rock;

        private ThingDef EffectiveRock(int i)
        {
            byte r = snap.rock[i];
            if (r != 0)
            {
                ThingDef def = snap.rockDefs[r - 1];
                if (def != null) return def;
            }
            return fogVeil?.rock[i];
        }

        private bool DecoVeiled(Deco d, ThingDef def)
        {
            if (fogVeil == null) return false;
            ThingDef[] vr = fogVeil.rock;
            if (def.plant == null && (def.size.x > 1 || def.size.z > 1))
            {
                DecoFootprint(d, def, out int minX, out int minZ);
                for (int z = minZ; z < minZ + def.size.z; z++)
                    for (int x = minX; x < minX + def.size.x; x++)
                        if (snap.InDomain(x, z) && vr[snap.Index(x, z)] != null) return true;
                return false;
            }
            int cx = Mathf.FloorToInt(d.x), cz = Mathf.FloorToInt(d.z);
            return snap.InDomain(cx, cz) && vr[snap.Index(cx, cz)] != null;
        }

        private readonly float shiftZ;
        public float ShiftZ => shiftZ;

        private readonly bool cavernRoofed;

        private static bool HasOceanTerrain(Snapshot s)
        {
            if (s.terrainDefs == null) return false;
            for (int i = 0; i < s.terrainDefs.Length; i++)
            {
                TerrainDef t = s.terrainDefs[i];
                if (t != null && t.IsWater && (t.waterBodyType == WaterBodyType.Saltwater || t.tags?.Contains("Ocean") == true))
                    return true;
            }
            return false;
        }

        private bool IsOceanCell(int i)
        {
            TerrainDef t = snap.terrainDefs[snap.terrain[i]];
            return t != null && t.IsWater && (t.waterBodyType == WaterBodyType.Saltwater || t.tags?.Contains("Ocean") == true);
        }

        public ExteriorRenderer(Map map, Frame fr, Snapshot snap, Coverage cov, byte[] levelKinds = null, Snapshot surfaceSnap = null)
        {
            this.levelKinds = levelKinds;
            this.surfaceSnap = surfaceSnap;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            cavernRoofed = snap.Cavern && !HasOceanTerrain(snap);
            shiftZ = fr.banded ? fr.originZ : 0f;
            stones = Integrations.Stones;
            shadowsOn = BorderMod.Settings.exteriorShadows;
            waterLayer = SubcameraDefOf.WaterDepth.LayerId;
            baseLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            smooth = Integrations.Smooth;
            seamDepth = smooth != null ? SmoothTerrainCompat.Radius + 1 : 2;
            leafless = new bool[snap.thingNames.Count];
            realtimePlantSize = RealtimePlant.Detect(snap.thingDefs);
            wrSnowOn = BorderMod.Settings.wrExteriorSnow && Integrations.WeatherReimagined != null && Integrations.IsoRim == null && WrSnow.Bind();
            if (wrSnowOn) RecomputeSnowModes();

            int cw = (snap.DomainW + ChunkSize - 1) / ChunkSize, ch = (snap.DomainH + ChunkSize - 1) / ChunkSize;
            var list = new List<ExteriorChunk>();
            var grid = new ExteriorChunk[cw * ch];
            var spillSeam = new HashSet<int>();
            for (int cz = 0; cz < ch; cz++)
            {
                for (int cx = 0; cx < cw; cx++)
                {
                    var c = new ExteriorChunk
                    {
                        minX = -snap.widthX + cx * ChunkSize,
                        minZ = -snap.widthZ + cz * ChunkSize,
                    };
                    c.maxX = Mathf.Min(c.minX + ChunkSize, snap.sizeX + snap.widthX) - 1;
                    c.maxZ = Mathf.Min(c.minZ + ChunkSize, snap.sizeZ + snap.widthZ) - 1;
                    var seam = new List<int>();
                    int sd = seamDepth;
                    for (int z = c.minZ; z <= c.maxZ; z++)
                    {
                        for (int x = c.minX; x <= c.maxX; x++)
                        {
                            if (!snap.InMap(x, z))
                            {
                                c.hasWork = true;
                                int cell = snap.Index(x, z);
                                if (snap.feature[cell] == Snapshot.RoadBridge)
                                    (c.bridges ??= new List<int>()).Add(cell);
                                if (levelKinds == null && SpillDistance(x, z) <= RoofSpill)
                                {
                                    int ex = Mathf.Clamp(x, 0, snap.sizeX - 1), ez = Mathf.Clamp(z, 0, snap.sizeZ - 1);
                                    bool inChunk = ex >= c.minX && ex <= c.maxX && ez >= c.minZ && ez <= c.maxZ;
                                    bool counted = inChunk && (ex < sd || ez < sd || ex >= snap.sizeX - sd || ez >= snap.sizeZ - sd);
                                    if (!counted) spillSeam.Add(fr.Index(map, ex, ez));
                                }
                                continue;
                            }
                            if (x < sd || z < sd || x >= snap.sizeX - sd || z >= snap.sizeZ - sd)
                                seam.Add(fr.Index(map, x, z));
                        }
                    }
                    if (!c.hasWork) { spillSeam.Clear(); continue; }
                    seam.AddRange(spillSeam);
                    spillSeam.Clear();
                    c.seamCells = seam.ToArray();
                    if (smooth != null && c.seamCells.Length != 0)
                    {
                        int d = SmoothGround.SeamStrip;
                        c.stripMinX = Mathf.Max(c.minX, -d); c.stripMaxX = Mathf.Min(c.maxX, snap.sizeX - 1 + d);
                        c.stripMinZ = Mathf.Max(c.minZ, -d); c.stripMaxZ = Mathf.Min(c.maxZ, snap.sizeZ - 1 + d);
                        c.hasStrip = c.stripMinX <= c.stripMaxX && c.stripMinZ <= c.stripMaxZ;
                        if (c.hasStrip) InitSeamSubStrips(c);
                    }
                    c.bMinX = c.minX - Overhang; c.bMinZ = c.minZ - Overhang;
                    c.bMaxX = c.maxX + 1 + Overhang; c.bMaxZ = c.maxZ + 1 + Overhang;
                    list.Add(c);
                    grid[cz * cw + cx] = c;
                }
            }
            chunks = list.ToArray();
            Dictionary<ExteriorChunk, (List<int>[] d, List<ExteriorChunk.PlantProbe>[] p)> bucketLists = null;
            for (int i = 0; i < snap.decos.Count; i++)
            {
                Deco d = snap.decos[i];
                int x = Mathf.FloorToInt(d.x), z = Mathf.FloorToInt(d.z);
                ExteriorChunk owner = snap.InDomain(x, z)
                    ? grid[((z + snap.widthZ) / ChunkSize) * cw + (x + snap.widthX) / ChunkSize]
                    : null;
                owner?.decos.Add(i);
                bool seasonal = false;
                ExteriorChunk.PlantProbe probe = default;
                if (snap.IsExterior(x, z) && d.def < snap.thingDefs.Length && snap.thingDefs[d.def] is ThingDef td && td.plant is PlantProperties pp)
                {
                    bool snow = pp.snowOverlayGraphic != null || pp.leaflessSnowOverlayGraphic != null || pp.immatureSnowOverlayGraphic != null;
                    bool ice = !pp.showInFrozenWater && snap.terrainDefs[snap.terrain[snap.Index(x, z)]]?.IsWater == true;
                    bool wrCand = wrSnowOn && (pp.IsTree || pp.maxMeshCount <= 4);
                    seasonal = snow || ice || wrCand || td.hideAtSnowOrSandDepth < 1f || pp.leaflessGraphic != null || pp.leaflessImmatureGraphic != null;
                    if (seasonal)
                    {
                        short hideThreshold = 256;
                        if (td.hideAtSnowOrSandDepth < 1f)
                        {
                            int t = Mathf.FloorToInt(td.hideAtSnowOrSandDepth * 255f) + 1;
                            while (t > 0 && (t - 1) / 255f > td.hideAtSnowOrSandDepth) t--;
                            while (t <= 255 && t / 255f <= td.hideAtSnowOrSandDepth) t++;
                            hideThreshold = (short)Mathf.Clamp(t, 0, 256);
                        }
                        bool rt = realtimePlantSize != null && realtimePlantSize[d.def].x > 0f;
                        bool hasSh = rt
                            ? (BaseGraphic(td)?.data?.shadowData != null || pp.immatureGraphic?.data?.shadowData != null || pp.leaflessGraphic?.data?.shadowData != null || pp.leaflessImmatureGraphic?.data?.shadowData != null)
                            : td.graphicData?.shadowData != null;
                        probe = new ExteriorChunk.PlantProbe(snap.Index(x, z), d.def, hideThreshold, snow, ice, hasSh, rt);
                        owner?.probes.Add(probe);
                    }
                }
                else if (wrSnowOn && snap.IsExterior(x, z) && d.def < snap.thingDefs.Length && snap.thingDefs[d.def] is ThingDef sd0 && sd0.plant == null && WrItemCandidate(sd0))
                {
                    seasonal = true;
                    probe = new ExteriorChunk.PlantProbe(snap.Index(x, z), d.def, 256, false, false, sd0.graphicData?.shadowData != null, false);
                    owner?.probes.Add(probe);
                }
                if (!fr.banded && Integrations.IsoRim == null && snap.IsExterior(x, z) && owner != null)
                {
                    if (seasonal)
                    {
                        (owner.seasonalDecos ??= new()).Add(i);
                        int bi = (probe.hideThreshold <= 255 || probe.ice) ? 0 : 1;
                        bucketLists ??= new Dictionary<ExteriorChunk, (List<int>[] d, List<ExteriorChunk.PlantProbe>[] p)>();
                        if (!bucketLists.TryGetValue(owner, out var pair))
                        {
                            pair = (new List<int>[2], new List<ExteriorChunk.PlantProbe>[2]);
                            bucketLists[owner] = pair;
                        }
                        (pair.d[bi] ??= new List<int>()).Add(i);
                        (pair.p[bi] ??= new List<ExteriorChunk.PlantProbe>()).Add(probe);
                    }
                    else (owner.stableDecos ??= new()).Add(i);
                }
                ThingDef sdef = d.def < snap.thingDefs.Length ? snap.thingDefs[d.def] : null;
                if (sdef != null && sdef.plant == null && sdef.category == ThingCategory.Building && sdef.size.x == 1 && sdef.size.z == 1 &&
                    (sdef.castEdgeShadows || sdef.staticSunShadowHeight > 0f) && snap.IsExterior(x, z))
                    (structures ??= new Dictionary<int, ThingDef>())[snap.Index(x, z)] = sdef;
            }
            if (bucketLists != null)
            {
                foreach (var kv in bucketLists)
                {
                    ExteriorChunk owner = kv.Key;
                    var (bd, bp) = kv.Value;
                    var built = new List<ExteriorChunk.PlantBucket>(2);
                    for (int bi = 0; bi < 2; bi++)
                    {
                        if (bd[bi] == null) continue;
                        int n = bd[bi].Count;
                        var bs = new byte[n];
                        var cs = new byte[n];
                        for (int k = 0; k < n; k++) { bs[k] = 255; cs[k] = 255; }
                        bool hasSh = false;
                        var pArr = bp[bi].ToArray();
                        for (int k = 0; k < pArr.Length; k++) if (pArr[k].hasShadow) { hasSh = true; break; }
                        built.Add(new ExteriorChunk.PlantBucket
                        {
                            decos = bd[bi].ToArray(),
                            probes = pArr,
                            builtState = bs,
                            cachedState = cs,
                            quadStart = new int[n],
                            quadCount = new ushort[n],
                            hasShadows = hasSh,
                        });
                    }
                    if (built.Count > 0) owner.plantBuckets = built.ToArray();
                }
            }

            snowMat = new Material(CoverageShaders.Snow) { name = "BTB_Snow" };
            CopyTex(MatBases.Snow, snowMat, "_MainTex", "_PollutedTex", "_MacroTex", "_AlphaAddTex");
            snowMat.SetTexture("_CovTex", cov.tex);
            snowMat.SetVector(BtbFloodChannelId, new Vector4(1,0,0,0));
            var domain = new Vector4(snap.widthX, snap.widthZ - shiftZ, 1f / snap.DomainW, 1f / snap.DomainH);
            snowMat.SetVector(BtbDomainId, domain);
            domainVec = domain;
            domainBandZ = fr.banded ? fr.originZ : 0;

            TerrainDef thinIce = DefDatabase<TerrainDef>.GetNamedSilentFail("ThinIce");
            if (thinIce != null)
            {
                Material src = map.terrainGrid.GetMaterial(thinIce, false, null);
                iceMat = new Material(CoverageShaders.Fade) { name = "BTB_Ice" };
                CopyTex(src, iceMat, "_MainTex", "_AlphaAddTex");
                iceMat.color = src.color;
                iceMat.SetTexture("_CovTex", cov.tex);
                iceMat.SetVector(BtbFloodChannelId, new Vector4(0,1,0,0));
                iceMat.SetVector("_BtbDomain", domain);
                int waterTop = 0;
                foreach (TerrainDef t in snap.terrainDefs)
                    if (t != null && t.IsWater)
                        waterTop = Mathf.Max(waterTop, Mathf.Max(t.DrawMatSingle?.renderQueue ?? 0, t.waterDepthMaterial?.renderQueue ?? 0));
                iceMat.renderQueue = Mathf.Max(iceMat.renderQueue, waterTop + 1);
                snowMat.renderQueue = Mathf.Max(snowMat.renderQueue, iceMat.renderQueue + 1);
            }
            cov.SetSmoothFlood(smooth != null && !smoothFailed && smooth.Meshing);

            printer = NewPrinter();
            if (levelKinds == null) fogVeil = FogVeil.Build(map, fr, snap, out fogVeilPerimeterSig);
            if (fr.banded && levelKinds == null) OverhangWatch.Add(map, this);
            BuildGlobal();
            BuildSkyLight();

            AasbBands bands = Integrations.Bands;
            if (fr.banded && levelKinds == null)
            {
                if (bands != null && fr.levelLayout == null)
                {
                    int sky = bands.bandCount(map) - 1 - bands.surfaceBand(map);
                    levelScales = new float[Mathf.Max(0, sky) + 1];
                    for (int l = 1; l < levelScales.Length; l++) levelScales[l] = bands.ScaleForLevels(l);
                }
                curtainMesh = MakeQuad();
                depthCurtainMat ??= MakeDepthCurtain();
                MakeStencilMaterials();
            }
            if (Surveillance.Enabled) awareness = Surveillance.Register(map, fr, snap, levelKinds);
            compat = CompatHost.Create(map, fr, snap, cov, chunks, shiftZ, levelKinds == null, this);
            if (Integrations.IsoRim != null && levelKinds == null)
                isoRim = new IsoRimCompat(Integrations.IsoRim, map, fr, snap, cov, chunks, shiftZ);
        }

        private static void CopyTex(Material from, Material to, params string[] names)
        {
            foreach (string n in names)
            {
                Texture t = n == "_MainTex" ? from.mainTexture : from.GetTexture(n);
                if (t != null) to.SetTexture(n, t);
            }
        }


        public int Draw(CellRect view, in Matrix4x4 m, int level) => Draw(view, m, level, m);

        public int Draw(CellRect view, in Matrix4x4 local, int level, in Matrix4x4 localGlobal, bool drawGlobal = true)
        {
            Phase(-1, 0);
            bool prof = BtbStats.measureFrames;
            long profT0 = 0;
            if (prof)
            {
                BtbStats.lastCovTicks = BtbStats.lastSigTicks = BtbStats.lastChunkLoopTicks =
                    BtbStats.lastRebuildTicks = BtbStats.lastWideCtorTicks = BtbStats.lastWideStepTicks =
                    BtbStats.lastWideDrawTicks = BtbStats.lastCompatTicks = 0;
            }
            Matrix4x4 m = local, global = localGlobal;
            if (shiftZ != 0f)
            {
                m.m03 -= shiftZ * m.m02; m.m13 -= shiftZ * m.m12; m.m23 -= shiftZ * m.m22;
                global.m03 -= shiftZ * global.m02; global.m13 -= shiftZ * global.m12; global.m23 -= shiftZ * global.m22;
            }
            if (fr.banded && levelKinds == null)
            {
                int bandMinZ = Mathf.RoundToInt(local.m23);
                if (bandMinZ != domainBandZ) SyncDomainBand(bandMinZ);
            }
            float vMinX = view.minX, vMinZ = view.minZ, vMaxX = view.maxX + 1, vMaxZ = view.maxZ + 1;
            if (isoRim != null) isoRim.SyncFrame();
            if (level > 0 && levelScales != null && level < levelScales.Length) CheckLevelScale(level);
            int spriteLevel = SpriteLevel(level);
            if (levelKinds == null)
            {
                if (prof) profT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                int tick = Find.TickManager.TicksGame;
                int epoch = (tick + map.uniqueID) / 250;
                int frame = Time.frameCount;
                if (signatureEpoch != epoch) { sigStale = true; signatureEpoch = epoch; }
                bool returning = frame - coverageFrame > 1;
                coverageFrame = frame;
                bool catchUp = tick != coverageTick && (returning || Find.TickManager.Paused);
                if (cov.stale || catchUp || (coverageEpoch != epoch &&
                    ((!cov.anySnow && !cov.anyIce && !cov.anySand && !cov.anyFlood) || Time.realtimeSinceStartup >= nextWinterSample)))
                {
                    nextWinterSample = Time.realtimeSinceStartup + 1.2f;
                    int prevCovVer = cov.version;
                    int prevFloodVer = cov.floodVersion;
                    cov.Recompute();
                    coverageEpoch = epoch;
                    coverageTick = tick;
                    sigStale = true;
                    if (cov.version != prevCovVer || cov.floodVersion != prevFloodVer)
                    {
                        compat?.OnCoverageChanged();
                        isoRim?.OnCoverageChanged();
                    }
                }
                if (cov.HasDirtyFloodEdgeSections && smooth != null && !smoothFailed && smooth.Meshing &&
                    (!cov.anyFlood || catchUp || Time.realtimeSinceStartup >= nextFloodSeamDirtyAt))
                {
                    nextFloodSeamDirtyAt = Time.realtimeSinceStartup + ThingsRebuildInterval;
                    cov.ConsumeDirtyFloodEdgeSections(tmpFloodDirtyCells);
                    SmoothTerrainCompat.DirtyEdgeSectionCells(map, tmpFloodDirtyCells);
                }
                cov.UploadIfDirty();
                if (wrSnowOn && Time.realtimeSinceStartup >= nextWrCheck && (cov.anySnow || WrSnow.UsedCount != 0))
                    WrSnowTick();
                if (fogVeil != null && fogVeil.AnyGapUnfogged(map.fogGrid))
                    RefreshFogVeil();
                if (prof)
                {
                    long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0;
                    BtbStats.lastCovTicks += dt;
                    BtbStats.sumCovTicks += dt;
                }
            }
            if (sigStale)
            {
                if (prof) profT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                CheckSignatures();
                if (prof)
                {
                    long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0;
                    BtbStats.lastSigTicks += dt;
                    BtbStats.sumSigTicks += dt;
                }
            }

            Phase(0, 0);
            int draws = 0;
            bool iso3D = isoRim != null && isoRim.Ready;
            bool suppressShadows = iso3D && isoRim.SunShadowsReplaceGround;
            bool skipVanillaWater = iso3D && isoRim.ActiveWater;
            bool receivers = shadowsOn && !suppressShadows && DebugViewSettings.drawShadows && (debugSkip & SkipShadowReceivers) == 0;
            bool aasbSky = level > 0 && fr.levelLayout == null;
            bool drawIce = cov.anyIce && iceMat != null && (compat == null || aasbSky || !compat.SuppressGenericIce);
            bool drawSnow = cov.anySnow && (compat == null || aasbSky || !compat.SuppressGenericSnow);
            bool drawSand = cov.anySand && levelKinds == null && DebugViewSettings.drawSand && EnsureSandMaterial();
            byte floodMask = 0;
            if (cov.anyFlood && levelKinds == null && cov.floodTex != null && (debugSkip & SkipCoverage) == 0)
            {
                for (int ch = 0; ch < 4; ch++)
                {
                    if ((cov.activeFloodMask & (1 << ch)) == 0) continue;
                    TerrainDef fd = cov.floodDefs[ch];
                    if (fd == null || (compat != null && compat.SuppressTerrain(fd))) continue;
                    if (EnsureFloodMaterials(ch)) floodMask |= (byte)(1 << ch);
                }
            }
            bool rebuiltThisFrame = false, heavyRebuiltThisFrame = false, bucketWorkThisFrame = false;
            bool bucketWave = nowWaveFrame(out float waveNow);
            long bucketTicksThisFrame = 0;
            bool full = warmComplete && !iso3D && WideBatch.Covers(snap, vMinX, vMinZ, vMaxX, vMaxZ);
            bool broad = full || (warmComplete && !iso3D && WideBatch.Partial(vMinZ, vMaxZ));
            bool batchThings = broad && level == 0 && !fr.banded;
            int kind = fr.banded && level == 0 && spriteLevel == 0 && warmComplete && !iso3D && !suppressShadows
                ? ((debugSkip & TryOrderedSprites) != 0 ? 2 : (debugSkip & SkipReceiverBatch) == 0 && shadowsOn ? 1 : 0) : 0;
            if (kind == 2 || orderedKind == 2)
            {
                if (kind != orderedKind) { ordered?.Release(); ordered = null; orderedKind = kind; orderedFrames = 0; InvalidateStaticCache(); }
                if (kind == 2 && ordered == null && ++orderedFrames >= 24) ordered = NewOrdered(kind);
                ordered?.Step();
            }
            if (kind == 1 && ordered == null) kind = 0;
            bool useOrdered = kind != 0 && ordered?.Usable == true;
            bool batchedSprites = useOrdered && kind == 2;
            int batchedUpTo = -1;
            bool lower = !drawGlobal && upperGround != null && upperGeneration == upperGround.groundGeneration &&
                !upperGround.failedGround && (debugSkip & SkipGround) == 0;
            bool useSurface = (drawSnow && levelKinds == null) || drawSand || floodMask != 0;
            if (!useSurface && wideSnow != null)
            {
                wideSnow.Release();
                wideSnow = null;
                floodBatchGen++;
            }
            if (broad && (groundFrames >= 24 || ++groundFrames >= 24))
            {
                if (lower) (lowerGround ??= new WideBatch(GroundParts(0, true), true)).Step();
                else if (full) (wideGround ??= new WideBatch(GroundParts(0))).Step();
                else (regionalGround ??= new WideBatch(GroundParts(0), true)).Step();
                if (useSurface) (wideSnow ??= new WideBatch(GroundParts(1), true, denseCoverage: true)).Step();
                if (drawIce) (wideIce ??= new WideBatch(GroundParts(2), true, denseCoverage: true)).Step();
            }
            WideBatch activeGroundBatch = lower ? lowerGround : full ? wideGround : regionalGround;
            bool deferGround = broad && activeGroundBatch?.Usable == true;
            bool deferSnow = broad && drawSnow && wideSnow?.Usable == true;
            bool deferIce = broad && drawIce && wideIce?.Usable == true;
            bool grouped = broad && wideSnow?.Usable == true;
            bool deferSand = drawSand && grouped;
            byte floodDeferMask = grouped ? (byte)floodMask : (byte)0;
            bool drawGas = (level == 0 || fr.levelLayout != null) && DebugViewSettings.drawGas;
            bool batchesSettled = (kind == 0 || (ordered != null && ordered.Usable)) &&
                (!broad || groundFrames >= 24) &&
                (activeGroundBatch == null || activeGroundBatch.Complete) &&
                (!useSurface || wideSnow == null || wideSnow.Complete) &&
                (!drawIce || wideIce == null || wideIce.Complete);
            bool canCache = (debugSkip & SkipCommandReplay) == 0 &&
                (!fr.banded || fr.levelLayout == null) && levelKinds == null &&
                level == 0 && spriteLevel == 0 && warmComplete &&
                !iso3D && !suppressShadows && !skipVanillaWater &&
                kind != 2 && batchesSettled;
            StaticDrawCache.CacheKey cacheKey = default;
            if (canCache)
            {
                cacheKey = new StaticDrawCache.CacheKey
                {
                    minX = view.minX,
                    minZ = view.minZ,
                    maxX = view.maxX,
                    maxZ = view.maxZ,
                    bandZ = domainBandZ,
                    level = level,
                    spriteLevel = spriteLevel,
                    transform = Matrix4x4.ToNumerics(m),
                    debugSkip = debugSkip,
                    gen = staticCacheGen,
                    seamRevision = seamRevision,
                    plantRevision = plantRevision,
                    shadowsOn = shadowsOn,
                    receivers = receivers,
                    drawIce = drawIce,
                    drawSnow = drawSnow,
                    drawSand = drawSand,
                    drawGas = drawGas,
                    batchThings = batchThings,
                    orderedKind = kind,
                    useOrdered = useOrdered,
                    deferGround = deferGround,
                    deferSnow = deferSnow,
                    deferIce = deferIce,
                    deferSand = deferSand,
                    floodMask = floodMask,
                    floodDeferMask = floodDeferMask,
                    floodBatchGen = floodBatchGen,
                    orderedRef = ordered,
                    groundBatchRef = activeGroundBatch,
                    snowBatchRef = wideSnow,
                    iceBatchRef = wideIce,
                    sandBatchRef = wideSnow,
                };
            }
            float nowFrame = Time.realtimeSinceStartup;
            if (prof) profT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            long profRebuildStart = 0;
            bool replayedThisFrame = false;
            if (canCache && staticCache.TryReplay(in cacheKey, seamRevision, plantRevision, nowFrame, out int replayed))
            {
                replayedThisFrame = true;
                draws += replayed;
                Phase(1, draws);
                Phase(2, draws);
            }
            else
            {
                submissions.Begin(m);
                int startGen = staticCacheGen;
                if (canCache) staticCache.BeginRecordIfStationary(in cacheKey);
                else staticCache.Invalidate();
                for (int i = 0; i < chunks.Length; i++)
                {
                    ExteriorChunk c = chunks[i];
                    if (c.bMaxX < vMinX || c.bMinX > vMaxX || c.bMaxZ < vMinZ || c.bMinZ > vMaxZ) continue;
                    if (iso3D && !isoRim.ChunkVisible(c)) continue;
                    if (c.failed) continue;
                    if (c.built && (c.seamRevision != seamRevision || c.plantRevision != plantRevision)) CheckChunk(c);
                    if (!c.built)
                    {
                        if (prof) profRebuildStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        Build(c);
                        if (prof) { long rdt = System.Diagnostics.Stopwatch.GetTimestamp() - profRebuildStart; BtbStats.lastRebuildTicks += rdt; BtbStats.sumRebuildTicks += rdt; }
                    }
                    else if (c.thingsDirty && !c.groundDirty && !c.shadowsDirty && !c.fixedThingsDirty && BucketOwned(c))
                    {
                        if (bucketWave && !heavyRebuiltThisFrame && bucketTicksThisFrame < BucketFrameBudgetTicks)
                        {
                            while (ReadyForThingsRebuild(c, nowFrame) && bucketTicksThisFrame < BucketFrameBudgetTicks && !c.failed)
                            {
                                long bw0 = System.Diagnostics.Stopwatch.GetTimestamp();
                                RebuildNextPlantBucket(c, nowFrame);
                                long bwd = System.Diagnostics.Stopwatch.GetTimestamp() - bw0;
                                bucketTicksThisFrame += bwd;
                                bucketWorkThisFrame = true;
                                rebuiltThisFrame = true;
                                if (prof) { BtbStats.lastRebuildTicks += bwd; BtbStats.sumRebuildTicks += bwd; }
                            }
                        }
                    }
                    else if (!rebuiltThisFrame && (c.groundDirty || c.shadowsDirty || c.fixedThingsDirty || (c.thingsDirty && ReadyForThingsRebuild(c, nowFrame))))
                    {
                        rebuiltThisFrame = true;
                        heavyRebuiltThisFrame = true;
                        if (prof) profRebuildStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        if (c.groundDirty) Build(c);
                        else if (c.shadowsDirty || c.fixedThingsDirty || c.plantBuckets == null || (debugOpt & OptNoPlantTiles) != 0 || !c.thingsOwnedByBuckets)
                            BuildThings(c, spriteLevel);
                        else
                            RebuildNextPlantBucket(c, nowFrame);
                        if (prof) { long rdt = System.Diagnostics.Stopwatch.GetTimestamp() - profRebuildStart; BtbStats.lastRebuildTicks += rdt; BtbStats.sumRebuildTicks += rdt; }
                    }
                    else if (!rebuiltThisFrame && c.iceDirty && nowFrame - c.groundBuiltAt > ThingsRebuildInterval)
                    {
                        rebuiltThisFrame = true;
                        heavyRebuiltThisFrame = true;
                        if (prof) profRebuildStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        RebuildIceGround(c);
                        if (prof) { long rdt = System.Diagnostics.Stopwatch.GetTimestamp() - profRebuildStart; BtbStats.lastRebuildTicks += rdt; BtbStats.sumRebuildTicks += rdt; }
                    }
                    else if (!rebuiltThisFrame && spriteLevel > 0 && c.staleLevels != null && c.staleLevels[spriteLevel])
                    {
                        rebuiltThisFrame = true;
                        heavyRebuiltThisFrame = true;
                        if (prof) profRebuildStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        BuildLevelThings(c, spriteLevel);
                        if (prof) { long rdt = System.Diagnostics.Stopwatch.GetTimestamp() - profRebuildStart; BtbStats.lastRebuildTicks += rdt; BtbStats.sumRebuildTicks += rdt; }
                    }
                    if (staticCache.Recording)
                    {
                        if (!c.built || c.failed || c.groundDirty || c.shadowsDirty || c.fixedThingsDirty ||
                            c.seamRevision != seamRevision || c.plantRevision != plantRevision ||
                            (drawGas && c.pollutionClouds.Count != 0))
                            staticCache.AbortRecord();
                        else
                        {
                            staticCache.RecordChunk(c);
                            if (c.iceDirty) staticCache.DeferUntil(c.groundBuiltAt + ThingsRebuildInterval);
                            if (c.thingsDirty) DeferThingsUntil(c);
                        }
                    }
                    if (c.failed) continue;
                    if (!deferGround) draws += DrawList(c.ground, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    if (!skipVanillaWater && !deferGround) draws += DrawList(c.water, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    if (c.seamGround.Count != 0) draws += DrawList(c.seamGround, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    if (!skipVanillaWater && c.seamWater.Count != 0) draws += DrawList(c.seamWater, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    if (floodMask != 0)
                    {
                        for (int ch = 0; ch < 4; ch++)
                        {
                            if ((floodMask & (1 << ch)) == 0 || (floodDeferMask & (1 << ch)) != 0) continue;
                            draws += DrawListWithMat(c.snow, floodMats[ch], baseLayer, vMinX, vMinZ, vMaxX, vMaxZ, m);
                            if (!skipVanillaWater && floodDepthMats[ch] != null)
                                draws += DrawListWithMat(c.snow, floodDepthMats[ch], waterLayer, vMinX, vMinZ, vMaxX, vMaxZ, m);
                        }
                    }
                    if (drawIce && !deferIce) draws += DrawList(c.ice, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    if (drawSnow && !deferSnow) draws += DrawList(c.snow, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    if (drawSand && !deferSand) draws += DrawListWithMat(c.snow, sandMat, baseLayer, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    draws += DrawList(c.overlay, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    if (drawGas && c.pollutionClouds.Count != 0)
                    {
                        pollutionCloudProperties ??= new MaterialPropertyBlock();
                        pollutionCloudProperties.SetFloat(ShaderPropertyIDs.AgeSecsPausable, RealTime.UnpausedRealTime);
                        foreach (DrawPart cloud in c.pollutionClouds)
                        {
                            if (cloud.maxX < vMinX || cloud.minX > vMaxX || cloud.maxZ < vMinZ || cloud.minZ > vMaxZ) continue;
                            Graphics.DrawMesh(cloud.mesh, m, cloud.mat, cloud.layer, null, 0, pollutionCloudProperties);
                            draws++;
                        }
                    }
                    if (batchedSprites && ordered == null && batchedUpTo < 0) batchedUpTo = i;
                    if (batchedSprites && batchedUpTo < 0)
                    {
                        var stay = orderedStay?[i];
                        if (stay != null) draws += DrawList(stay, vMinX, vMinZ, vMaxX, vMaxZ, m, receivers);
                        continue;
                    }
                    if (batchThings) continue;
                    List<DrawPart> things = spriteLevel > 0 && c.levelThings?[spriteLevel] != null ? c.levelThings[spriteLevel] : c.things;
                    bool chunkReceivers = receivers && !useOrdered;
                    if (c.fixedThings.Count != 0) draws += DrawList(c.fixedThings, vMinX, vMinZ, vMaxX, vMaxZ, m, chunkReceivers);
                    draws += DrawList(things, vMinX, vMinZ, vMaxX, vMaxZ, m, chunkReceivers);
                    if (shadowsOn && !suppressShadows)
                    {
                        List<DrawPart> sh = spriteLevel > 0 && c.levelShadows?[spriteLevel] != null ? c.levelShadows[spriteLevel] : c.shadows;
                        if (c.fixedShadows.Count != 0) draws += DrawList(c.fixedShadows, vMinX, vMinZ, vMaxX, vMaxZ, m);
                        draws += DrawList(sh, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    }
                }
                Phase(1, draws);
                if (useOrdered)
                {
                    if (ordered?.Usable == true) draws += ordered.Draw(submissions, m, receivers, vMinX, vMinZ, vMaxX, vMaxZ, staticCache.Recording ? staticCache : null);
                    else for (int i = 0; i < chunks.Length; i++)
                    {
                        var c = chunks[i];
                        if (c.failed || c.bMaxX < vMinX || c.bMinX > vMaxX || c.bMaxZ < vMinZ || c.bMinZ > vMaxZ) continue;
                        if (!batchedSprites) { if (receivers) { draws += DrawReceivers(c.fixedThings, vMinX, vMinZ, vMaxX, vMaxZ, m); draws += DrawReceivers(c.things, vMinX, vMinZ, vMaxX, vMaxZ, m); } continue; }
                        if (batchedUpTo >= 0 && i >= batchedUpTo) continue;
                        var stay = orderedStay?[i];
                        draws += DrawListExcept(c.fixedThings, stay, vMinX, vMinZ, vMaxX, vMaxZ, m, receivers);
                        draws += DrawListExcept(c.things, stay, vMinX, vMinZ, vMaxX, vMaxZ, m, receivers);
                        if (!shadowsOn) continue;
                        draws += DrawListExcept(c.fixedShadows, stay, vMinX, vMinZ, vMaxX, vMaxZ, m, false);
                        draws += DrawListExcept(c.shadows, stay, vMinX, vMinZ, vMaxX, vMaxZ, m, false);
                    }
                }
                Phase(2, draws);
                if (deferGround) draws += DrawDeferred(activeGroundBatch, 0, vMinX, vMinZ, vMaxX, vMaxZ, m);
                if (floodDeferMask != 0)
                {
                    for (int ch = 0; ch < 4; ch++)
                    {
                        if ((floodDeferMask & (1 << ch)) == 0) continue;
                        draws += DrawDeferredMat(wideSnow, floodMats[ch], baseLayer, vMinX, vMinZ, vMaxX, vMaxZ, m);
                        if (!skipVanillaWater && floodDepthMats[ch] != null)
                            draws += DrawDeferredMat(wideSnow, floodDepthMats[ch], waterLayer, vMinX, vMinZ, vMaxX, vMaxZ, m);
                    }
                }
                if (deferSnow) draws += DrawDeferred(wideSnow, 1, vMinX, vMinZ, vMaxX, vMaxZ, m);
                if (deferIce) draws += DrawDeferred(wideIce, 2, vMinX, vMinZ, vMaxX, vMaxZ, m);
                if (deferSand) draws += DrawDeferredMat(wideSnow, sandMat, baseLayer, vMinX, vMinZ, vMaxX, vMaxZ, m);
                if (staticCache.Recording)
                {
                    if (!rebuiltThisFrame && staticCacheGen == startGen && (useOrdered == (kind != 0 && ordered?.Usable == true)))
                        staticCache.CommitRecord(in cacheKey);
                    else
                        staticCache.AbortRecord();
                }
            }
            if (bucketWave && !bucketWorkThisFrame && !replayedThisFrame) bucketWaveAt = waveNow + BucketWaveInterval;
            if (prof)
            {
                long cdt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0 - BtbStats.lastRebuildTicks;
                if (cdt < 0) cdt = 0;
                BtbStats.lastChunkLoopTicks += cdt;
                BtbStats.sumChunkLoopTicks += cdt;
            }
            if (batchThings)
            {
                if ((debugOpt & OptNoPreserveWide) != 0)
                {
                    if (prof) profT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (wideThings == null && ++wideFrames >= 24 && Time.realtimeSinceStartup >= wideRetryAt)
                    {
                        wideThings = new BatchViews();
                        wideRetryAt = 0f;
                    }
                    var active = wideThings?.Select(full, WideBatch.Detail.Sprites, thingSource ??= WideParts);
                    if (prof) { long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0; BtbStats.lastWideCtorTicks += dt; BtbStats.sumWideCtorTicks += dt; profT0 = System.Diagnostics.Stopwatch.GetTimestamp(); }
                    active?.Step();
                    if (prof) { long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0; BtbStats.lastWideStepTicks += dt; BtbStats.sumWideStepTicks += dt; profT0 = System.Diagnostics.Stopwatch.GetTimestamp(); }
                    if (active?.Usable == true) draws += active.Draw(m, receivers, vMinX, vMinZ, vMaxX, vMaxZ);
                    else
                    {
                        submissions.Begin(m);
                        foreach (var c in chunks)
                        {
                            if (c.failed) continue;
                            draws += DrawList(c.fixedThings, vMinX, vMinZ, vMaxX, vMaxZ, m, receivers);
                            draws += DrawList(c.things, vMinX, vMinZ, vMaxX, vMaxZ, m, receivers);
                            if (!shadowsOn) continue;
                            draws += DrawList(c.fixedShadows, vMinX, vMinZ, vMaxX, vMaxZ, m);
                            draws += DrawList(c.shadows, vMinX, vMinZ, vMaxX, vMaxZ, m);
                        }
                    }
                    if (prof) { long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0; BtbStats.lastWideDrawTicks += dt; BtbStats.sumWideDrawTicks += dt; }
                }
                else
                {
                    if (prof) profT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (wideFixedThings == null && ++wideFixedFrames >= 24) wideFixedThings = new BatchViews();
                    var activeFixed = wideFixedThings?.Select(full, WideBatch.Detail.Sprites, fixedThingSource ??= WideFixedParts);
                    if (wideThings == null && ++wideFrames >= 24) wideThings = new BatchViews();
                    var active = wideThings?.Select(full, WideBatch.Detail.Sprites, thingSource ??= WideSeasonalParts);
                    if (prof) { long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0; BtbStats.lastWideCtorTicks += dt; BtbStats.sumWideCtorTicks += dt; profT0 = System.Diagnostics.Stopwatch.GetTimestamp(); }

                    activeFixed?.Step();
                    if (!rebuiltThisFrame && nowFrame >= wideSeasonalMergeAt)
                    {
                        active?.Step();
                        if (active?.Complete == true) wideSeasonalMergeDeadline = 0f;
                    }
                    if (prof) { long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0; BtbStats.lastWideStepTicks += dt; BtbStats.sumWideStepTicks += dt; profT0 = System.Diagnostics.Stopwatch.GetTimestamp(); }

                    bool useFixed = activeFixed?.CanDraw == true;
                    bool useSeasonal = active?.CanDraw == true;
                    if (!useFixed || !useSeasonal) submissions.Begin(m);

                    if (useFixed) draws += activeFixed.Draw(m, receivers, vMinX, vMinZ, vMaxX, vMaxZ);
                    else
                    {
                        foreach (var c in chunks)
                        {
                            if (c.failed || c.bMaxX < vMinX || c.bMinX > vMaxX || c.bMaxZ < vMinZ || c.bMinZ > vMaxZ) continue;
                            draws += DrawList(c.fixedThings, vMinX, vMinZ, vMaxX, vMaxZ, m, receivers);
                            if (shadowsOn) draws += DrawList(c.fixedShadows, vMinX, vMinZ, vMaxX, vMaxZ, m);
                        }
                    }

                    if (useSeasonal) draws += active.Draw(m, receivers, vMinX, vMinZ, vMaxX, vMaxZ);
                    else
                    {
                        foreach (var c in chunks)
                        {
                            if (c.failed || c.bMaxX < vMinX || c.bMinX > vMaxX || c.bMaxZ < vMinZ || c.bMinZ > vMaxZ) continue;
                            draws += DrawList(c.things, vMinX, vMinZ, vMaxX, vMaxZ, m, receivers);
                            if (shadowsOn) draws += DrawList(c.shadows, vMinX, vMinZ, vMaxX, vMaxZ, m);
                        }
                    }
                    if (prof) { long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0; BtbStats.lastWideDrawTicks += dt; BtbStats.sumWideDrawTicks += dt; }
                }
            }
            Phase(3, draws);
            if (prof) profT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (level == 0 || fr.levelLayout != null) draws += DrawOverhang(vMinX, vMinZ, vMaxX, vMaxZ, m);
            Phase(4, draws);
            if (iso3D)
            {
                if (skipVanillaWater) draws += isoRim.DrawWater(m, vMinX, vMinZ, vMaxX, vMaxZ);
                if (isoRim.NeedDepthPlane) draws += isoRim.DrawDepthPlane(m);
            }
            if (compat != null)
            {
                draws += compat.DrawGround(view, local, m, level, vMinX, vMinZ, vMaxX, vMaxZ);
                Phase(5, draws);
                draws += compat.DrawGlobal(view, localGlobal, global, level, vMinX, vMinZ, vMaxX, vMaxZ);
            }
            if (Integrations.IrisBloom != null && !iso3D && !IsLevel && (level == 0 || fr.levelLayout != null) &&
                (debugSkip & SkipLight) == 0 && ReachesRing(view, 0, 0))
                draws += Integrations.IrisBloom.Draw(map, snap, view, local, fr.banded ? baseLayer : GravshipExcludeLayer);
            Phase(6, draws);
            if (drawGlobal)
            {
                if (awareness != null) Surveillance.Present(map, awareness, view, global, shiftZ);
                if ((debugSkip & SkipHaze) == 0 && !(iso3D && isoRim.SuppressHazeAndClouds))
                {
                    if (BorderMod.Settings.cloudBackdrop && !cloudUnavailable)
                    {
                        BorderSettings s = BorderMod.Settings;
                        CloudStyleSettings cs = s.ActiveCloudSettings;
                        CloudBackdropStyle style = s.cloudStyle;
                        float defaultFade = style == CloudBackdropStyle.Vapor ? 0.60f : style == CloudBackdropStyle.Haze ? 0.70f : 0.82f;
                        float fadeStart = cs.fadeStart > 0f ? cs.fadeStart : defaultFade;
                        float wisp = cs.wispiness;
                        float wispReach = style == CloudBackdropStyle.Vapor
                            ? 0.34f + 0.43f * wisp
                            : style == CloudBackdropStyle.Haze
                                ? Mathf.Max(0.14f, 0.38f * wisp - 0.24f)
                                : 0.28f * wisp + 0.02f;
                        float clearDist = Mathf.Max(0f, fadeStart - wispReach * Mathf.Max(1f - fadeStart, 0.08f));
                        float straight = 1f - cs.cornerRound;
                        float cornerMargin = clearDist <= straight ? clearDist : straight + (clearDist - straight) * 0.7071f;
                        float margin = Mathf.Max(0f, cornerMargin - 0.02f);
                        if (ReachesRing(view, snap.widthX * margin, snap.widthZ * margin))
                            draws += DrawCloudBackdrop(global, fadeStart, fr.banded ? Mathf.Round(localGlobal.m23) : 0f);
                    }
                    else if (ReachesRing(view, hazeInnerX, hazeInnerZ))
                    {
                        draws += DrawList(hazeParts, vMinX, vMinZ, vMaxX, vMaxZ, global, globalPass: true);
                    }
                }
                if ((debugSkip & SkipLight) == 0)
                {
                    bool isoLight = iso3D && isoRim.LightingFix;
                    Matrix4x4 lightMat = isoLight ? isoRim.LightingMatrix * global : global;
                    foreach (DrawPart p in globalParts)
                    {
                        if (fr.levelLayout != null && GravshipCapturer.IsGravshipRenderInProgress) continue;
                        bool lighting = p.mat == MatBases.LightOverlay;
                        if (lighting ? (debugSkip & SkipSkyLightOverlay) != 0 : ((debugSkip & SkipSkyShadowMask) != 0 || suppressShadows)) continue;
                        bool outerMask = !lighting && shadowsOn;
                        if (!ReachesRing(view, outerMask ? snap.widthX : 0, outerMask ? snap.widthZ : 0)) continue;
                        if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                        Mesh mesh = p.mesh;
                        if (lighting)
                        {
                            localLight ??= new ExteriorLocalLight(map, fr, snap, shiftZ);
                            mesh = localLight.Prepare() ?? mesh;
                        }
                        Material drawMat = lighting && isoLight ? isoRim.OverlayMaterial(p.mat) : p.mat;
                        Matrix4x4 drawMx = lighting ? lightMat : global;
                        Graphics.DrawMesh(mesh, drawMx, drawMat, p.layer);
                        draws++;
                        if (lighting && localLight != null)
                            draws += localLight.DrawFans(vMinX, vMinZ, vMaxX, vMaxZ, drawMx, drawMat, p.layer);
                    }
                }
            }
            Phase(7, draws);
            if (prof)
            {
                long dt = System.Diagnostics.Stopwatch.GetTimestamp() - profT0;
                BtbStats.lastCompatTicks += dt;
                BtbStats.sumCompatTicks += dt;
            }
            if (rebuiltThisFrame) { lastPrintAt = Time.realtimeSinceStartup; phaseSamples[18]++; }
            else if (!warmComplete) WarmUpOne();
            else if ((printer != null || (smoothGround != null && smoothGround.Pooled)) && Time.realtimeSinceStartup - lastPrintAt > PrinterIdleSeconds) DropPrinters();
            return draws;
        }

        private void SyncDomainBand(int bandMinZ)
        {
            domainBandZ = bandMinZ;
            domainVec = new Vector4(snap.widthX, snap.widthZ - bandMinZ, 1f / snap.DomainW, 1f / snap.DomainH);
            snowMat?.SetVector(BtbDomainId, domainVec);
            iceMat?.SetVector(BtbDomainId, domainVec);
            sandMat?.SetVector(BtbDomainId, domainVec);
            for (int ch = 0; ch < 4; ch++)
            {
                floodMats[ch]?.SetVector(BtbDomainId, domainVec);
                floodDepthMats[ch]?.SetVector(BtbDomainId, domainVec);
            }
        }

        private bool EnsureSandMaterial()
        {
            if (sandMatAttempted) return sandMat != null;
            sandMatAttempted = true;
            if (!ModsConfig.OdysseyActive || MatBases.Sand == null) return false;
            Shader sh = CoverageShaders.Snow;
            if (sh == null) return false;
            sandMat = new Material(sh) { name = "BTB_Sand" };
            CopyTex(MatBases.Sand, sandMat, "_MainTex", "_PollutedTex", "_MacroTex", "_AlphaAddTex");
            if (ModsConfig.BiotechActive && sandMat.GetTexture(ShaderPropertyIDs.PollutedTex) == null)
            {
                Texture2D pol = ContentFinder<Texture2D>.Get("Other/WindsweptSandPolluted", false);
                if (pol != null) sandMat.SetTexture(ShaderPropertyIDs.PollutedTex, pol);
            }
            sandMat.SetTexture("_CovTex", cov.tex);
            sandMat.SetVector(BtbFloodChannelId, new Vector4(0,0,0,1));
            sandMat.SetVector(BtbDomainId, domainVec);
            sandMat.renderQueue = snowMat.renderQueue;
            return true;
        }

        private bool EnsureFloodMaterials(int ch)
        {
            if (floodMatAttempted[ch]) return floodMats[ch] != null;
            floodMatAttempted[ch] = true;
            TerrainDef fdef = cov.floodDefs[ch];
            if (fdef == null || cov.floodTex == null) return false;
            Material src = map.terrainGrid.GetMaterial(fdef, false, null);
            if (src == null) return false;
            var chanVec = new Vector4(ch == 0 ? 1f : 0f, ch == 1 ? 1f : 0f, ch == 2 ? 1f : 0f, ch == 3 ? 1f : 0f);
            float smoothEdge = smooth != null && !smoothFailed && smooth.Meshing ? 1f : 0f;
            bool isWaterShader = src.shader == ShaderDatabase.TerrainWater || fdef.waterDepthMaterial != null;
            Shader sh = isWaterShader ? CoverageShaders.Water : CoverageShaders.Fade;
            if (sh == null) return false;
            var m = new Material(sh) { name = "BTB_Flood_" + fdef.defName };
            if (isWaterShader)
            {
                CopyTex(src, m, "_MainTex", "_AlphaAddTex", "_WaterReflectionTex", "_NoiseTex");
                m.renderQueue = fdef.renderPrecedence < 350 ? Mathf.Max(2327, src.renderQueue + 2) : Mathf.Min(2393, src.renderQueue - 1);
            }
            else
            {
                CopyTex(src, m, "_MainTex", "_AlphaAddTex");
                m.renderQueue = Mathf.Max(2327, src.renderQueue + 2);
            }
            m.color = src.color;
            m.SetTexture(BtbFloodTexId, cov.floodTex);
            m.SetVector(BtbDomainId, domainVec);
            m.SetVector(BtbFloodChannelId, chanVec);
            m.SetFloat(BtbSmoothEdgeId, smoothEdge);
            floodMats[ch] = m;

            if (isWaterShader)
            {
                Shader dsh = CoverageShaders.Depth;
                if (dsh != null)
                {
                    Material dSrc = fdef.waterDepthMaterial ?? TerrainDefOf.WaterShallow?.waterDepthMaterial;
                    var dm = new Material(dsh) { name = "BTB_FloodDepth_" + fdef.defName };
                    if (dSrc != null)
                    {
                        CopyTex(dSrc, dm, "_RippleTex");
                        dm.SetFloat("_WaterDepthIntensity", dSrc.HasProperty("_WaterDepthIntensity") ? dSrc.GetFloat("_WaterDepthIntensity") : 1f);
                        dm.SetFloat("_WaterRippleDensity", dSrc.HasProperty("_WaterRippleDensity") ? dSrc.GetFloat("_WaterRippleDensity") : 1f);
                    }
                    else
                    {
                        dm.SetFloat("_WaterDepthIntensity", 1f);
                        dm.SetFloat("_WaterRippleDensity", 1f);
                    }
                    dm.SetFloat("_UseWaterOffset", 0f);
                    dm.SetTexture(BtbFloodTexId, cov.floodTex);
                    dm.SetVector(BtbDomainId, domainVec);
                    dm.SetVector(BtbFloodChannelId, chanVec);
                    dm.SetFloat(BtbSmoothEdgeId, smoothEdge);
                    floodDepthMats[ch] = dm;
                }
            }
            return true;
        }

        private bool ReachesRing(CellRect view, float insetX, float insetZ) =>
            view.minX < -insetX || view.maxX + 1 > snap.sizeX + insetX ||
            view.minZ < -insetZ || view.maxZ + 1 > snap.sizeZ + insetZ;

        private int DrawDeferred(WideBatch batch, int pass, float x0, float z0, float x1, float z1, in Matrix4x4 matrix)
        {
            if (batch != null) return batch.Draw(matrix, false, x0, z0, x1, z1, staticCache.Recording ? staticCache : null);
            int draws = 0;
            foreach (var c in chunks)
            {
                if (c.failed) continue;
                draws += DrawList(pass == 0 ? c.ground : pass == 1 ? c.snow : c.ice, x0, z0, x1, z1, matrix);
                if (pass == 0) draws += DrawList(c.water, x0, z0, x1, z1, matrix);
            }
            return draws;
        }

        private int DrawDeferredMat(WideBatch batch, Material mat, int layer, float x0, float z0, float x1, float z1, in Matrix4x4 matrix)
        {
            if (batch != null) return batch.DrawReady(matrix, false, x0, z0, x1, z1, staticCache.Recording ? staticCache : null, mat, layer);
            int draws = 0;
            foreach (var c in chunks)
            {
                if (c.failed) continue;
                draws += DrawListWithMat(c.snow, mat, layer, x0, z0, x1, z1, matrix);
            }
            return draws;
        }

        private readonly MeshSubmissions submissions = new();
        private readonly StaticDrawCache staticCache = new();
        private int staticCacheGen;
        private void InvalidateStaticCache() { staticCacheGen++; staticCache.Invalidate(); }

        private int DrawListExcept(List<DrawPart> parts, List<DrawPart> except, float vMinX, float vMinZ, float vMaxX, float vMaxZ, in Matrix4x4 m, bool shadowReceivers)
        {
            if (except == null) return DrawList(parts, vMinX, vMinZ, vMaxX, vMaxZ, m, shadowReceivers);
            int n = 0;
            foreach (var p in parts)
            {
                if (except.Exists(e => ReferenceEquals(e.mesh, p.mesh) && ReferenceEquals(e.mat, p.mat))) continue;
                if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                submissions.Draw(p.mesh, m, p.mat, p.layer);
                n++;
                if (shadowReceivers && p.shadowReceiver != null) { submissions.Draw(p.mesh, m, p.shadowReceiver, p.layer); BtbStats.shadowReceiverDraws++; n++; }
            }
            return n;
        }

        private int DrawReceivers(List<DrawPart> parts, float vMinX, float vMinZ, float vMaxX, float vMaxZ, in Matrix4x4 m)
        {
            int n = 0;
            foreach (var p in parts)
            {
                if (p.shadowReceiver == null || p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                submissions.Draw(p.mesh, m, p.shadowReceiver, p.layer);
                BtbStats.shadowReceiverDraws++;
                n++;
            }
            return n;
        }

        private int DrawListWithMat(List<DrawPart> parts, Material mat, int layer, float vMinX, float vMinZ, float vMaxX, float vMaxZ, in Matrix4x4 m)
        {
            int n = 0;
            bool rec = staticCache.Recording;
            for (int i = 0; i < parts.Count; i++)
            {
                DrawPart p = parts[i];
                if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                if (rec) staticCache.DrawAndRecord(p.mesh, m, mat, layer, false);
                else submissions.Draw(p.mesh, m, mat, layer);
                n++;
            }
            return n;
        }

        private int DrawList(List<DrawPart> parts, float vMinX, float vMinZ, float vMaxX, float vMaxZ, in Matrix4x4 m,
            bool shadowReceivers = false, bool globalPass = false)
        {
            int n = 0;
            bool rec = !globalPass && staticCache.Recording;
            for (int i = 0; i < parts.Count; i++)
            {
                DrawPart p = parts[i];
                if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                if (globalPass) Graphics.DrawMesh(p.mesh, m, p.mat, p.layer);
                else if (rec) staticCache.DrawAndRecord(p.mesh, m, p.mat, p.layer, false);
                else submissions.Draw(p.mesh, m, p.mat, p.layer);
                n++;
                if (shadowReceivers && p.shadowReceiver != null)
                {
                    if (rec) staticCache.DrawAndRecord(p.mesh, m, p.shadowReceiver, p.layer, true);
                    else submissions.Draw(p.mesh, m, p.shadowReceiver, p.layer);
                    n++;
                    BtbStats.shadowReceiverDraws++;
                }
            }
            return n;
        }


        public int DrawDepthCurtain(int bandMinZ, int bandMaxZ, float y) =>
            DrawDepthCurtain(bandMinZ, bandMaxZ, y, CellRect.WholeMap(map));

        internal int DrawDepthCurtain(int bandMinZ, int bandMaxZ, float y, CellRect view)
        {
            if (curtainMesh == null || depthCurtainMat == null || (debugSkip & SkipDepthCurtain) != 0) return 0;
            float x0 = -2f, x1 = map.Size.x + 2f;
            if (view.maxX + 1 < x0 || view.minX > x1) return 0;
            int n = 0;
            bool clear = stencilClearMat != null && (debugSkip & KeepRainStencil) == 0;
            if (bandMinZ > 0 && view.minZ <= bandMinZ && view.maxZ + 1 >= -2) { DrawCurtainQuad(x0, x1, -2f, bandMinZ, y, clear); n += clear ? 2 : 1; }
            if (bandMaxZ < map.Size.z - 1 && view.maxZ + 1 >= bandMaxZ + 1 && view.minZ <= map.Size.z + 2) { DrawCurtainQuad(x0, x1, bandMaxZ + 1, map.Size.z + 2f, y, clear); n += clear ? 2 : 1; }
            return n;
        }

        private void DrawCurtainQuad(float x0, float x1, float z0, float z1, float y, bool clear)
        {
            Matrix4x4 m = Matrix4x4.TRS(new Vector3((x0 + x1) * 0.5f, y, (z0 + z1) * 0.5f), Quaternion.identity, new Vector3(x1 - x0, 1f, z1 - z0));
            bool tl = fr.levelLayout != null;
            Camera target = tl ? Find.Camera : null;
            int layer = tl ? TrueLevelsBinding.CurtainLayer : 0;
            Graphics.DrawMesh(curtainMesh, m, depthCurtainMat, layer, target);
            if (clear) Graphics.DrawMesh(curtainMesh, m, stencilClearMat, layer, target);
        }

        private static Material stencilClearMat, lateIndoorMask;
        private const int StencilClearQueue = 3190, LateMaskQueue = 3195;

        private static void MakeStencilMaterials()
        {
            if (stencilClearMat != null) return;
            Shader sh = ShaderDatabase.LoadShader("BTB_StencilClear");
            if (sh == null) return;
            stencilClearMat = new Material(sh) { name = "BTB_StencilClear", renderQueue = StencilClearQueue };
            lateIndoorMask = new Material(MatBases.IndoorMask) { name = "BTB_IndoorMaskLate", renderQueue = LateMaskQueue };
        }

        private void LateMask(List<DrawPart> parts)
        {
            if (lateIndoorMask == null || (debugSkip & KeepRainStencil) != 0) return;
            for (int i = 0; i < parts.Count; i++)
            {
                DrawPart p = parts[i];
                if (p.mat != MatBases.IndoorMask) continue;
                p.mat = lateIndoorMask;
                parts[i] = p;
            }
        }

        private static Material earlyEdgeShadow;
        private const int EarlyEdgeShadowQueue = 2890;

        private void EarlyEdgeShadows(List<DrawPart> parts)
        {
            if ((debugSkip & KeepEdgeShadowQueue) != 0) return;
            earlyEdgeShadow ??= new Material(MatBases.EdgeShadow) { name = "BTB_EdgeShadowEarly", renderQueue = EarlyEdgeShadowQueue };
            for (int i = 0; i < parts.Count; i++)
            {
                DrawPart p = parts[i];
                if (p.mat != MatBases.EdgeShadow) continue;
                p.mat = earlyEdgeShadow;
                parts[i] = p;
            }
        }

        private static Mesh MakeQuad()
        {
            var mesh = new Mesh { name = "BTB_DepthCurtain" };
            mesh.SetVertices(new List<Vector3> { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) });
            mesh.SetTriangles(new List<int> { 0, 1, 2, 0, 2, 3 }, 0);
            var c = new Color32(0, 0, 0, 0);
            mesh.SetColors(new List<Color32> { c, c, c, c });
            mesh.UploadMeshData(false);
            return mesh;
        }

        private Mesh levelOccluder;
        private bool levelOccluderBuilt;
        private const float OccluderDrop = 0.005f;

        public int DrawLevelOccluder(in Matrix4x4 local)
        {
            if (levelKinds == null || depthCurtainMat == null || (debugSkip & SkipDepthCurtain) != 0) return 0;
            if (!levelOccluderBuilt) { levelOccluderBuilt = true; levelOccluder = BuildLevelOccluder(); }
            if (levelOccluder == null) return 0;
            Matrix4x4 m = local;
            m.m13 -= OccluderDrop;
            bool tl = fr.levelLayout != null;
            Graphics.DrawMesh(levelOccluder, m, depthCurtainMat, tl ? TrueLevelsBinding.CurtainLayer : 0, tl ? Find.Camera : null);
            return 1;
        }

        private Mesh BuildLevelOccluder()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
            {
                int run = int.MinValue;
                for (int x = -snap.widthX; x <= snap.sizeX + snap.widthX; x++)
                {
                    bool covered = x < snap.sizeX + snap.widthX && !snap.InMap(x, z) &&
                        (levelKinds[snap.Index(x, z)] & LevelLayers.KindMask) != LevelLayers.Open;
                    if (covered) { if (run == int.MinValue) run = x; continue; }
                    if (run == int.MinValue) continue;
                    int v = verts.Count;
                    verts.Add(new Vector3(run, 0f, z)); verts.Add(new Vector3(run, 0f, z + 1));
                    verts.Add(new Vector3(x, 0f, z + 1)); verts.Add(new Vector3(x, 0f, z));
                    tris.Add(v); tris.Add(v + 1); tris.Add(v + 2); tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
                    run = int.MinValue;
                }
            }
            if (verts.Count == 0) return null;
            var mesh = new Mesh { name = "BTB_LevelOccluder" };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material MakeDepthCurtain()
        {
            Shader sh = ShaderDatabase.SolidColor;
            if (sh == null) return null;
            var m = new Material(sh) { name = "BTB_DepthCurtain", renderQueue = 1000 };
            m.SetFloat("_BlendSrc", 0f);
            m.SetFloat("_BlendDst", 1f);
            m.SetFloat("_CullMode", 0f);
            m.SetFloat("_ZWriteMode", 1f);
            m.SetFloat("_ZTestMode", 4f);
            return m;
        }

        private int SpriteLevel(int level)
        {
            if (levelScales == null || level <= 0 || level >= levelScales.Length || levelScales[level] >= 0.999f) return 0;
            for (int i = 1; i < level; i++)
                if (levelScales[i] == levelScales[level]) return i;
            return level;
        }

        private void CheckLevelScale(int level)
        {
            float s = Integrations.Bands.ScaleForLevels(level);
            if (Mathf.Abs(s - levelScales[level]) < 0.0001f) return;
            for (int l = 1; l < levelScales.Length; l++) levelScales[l] = Integrations.Bands.ScaleForLevels(l);
            foreach (ExteriorChunk c in chunks) if (c.built) c.thingsDirty = true;
            InvalidateStaticCache();
        }

        public void MarkThingsDirty()
        {
            InvalidateStaticCache();
            foreach (ExteriorChunk c in chunks) if (c.built) { c.fixedThingsDirty = c.thingsDirty = true; c.thingsBuiltAt = -100f; }
        }

        private const float ThingsRebuildInterval = 3f;

        private static bool prejitted;
        private static void PrejitEventPaths()
        {
            if (prejitted) return;
            prejitted = true;
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (Type t in new[] { typeof(ExteriorRenderer), typeof(WideBatch), typeof(PrintLayer), typeof(Coverage) })
            {
                foreach (MethodBase m in t.GetMethods(all))
                    Prejit(m);
                foreach (MethodBase m in t.GetConstructors(all))
                    Prejit(m);
            }
        }

        private static void Prejit(MethodBase m)
        {
            if ((m.MethodImplementationFlags & MethodImplAttributes.AggressiveOptimization) == 0 || m.IsAbstract || m.ContainsGenericParameters) return;
            try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); }
            catch { }
        }

        public void WarmUpAll()
        {
            PrejitEventPaths();
            if (levelKinds == null && cov.stale) cov.Recompute();
            if (levelKinds == null && !warmComplete && SampleLeafless()) plantRevision++;
            while (!WarmUpOne()) { }
            if (fr.banded && levelKinds == null && shadowsOn && ordered == null &&
                Integrations.IsoRim == null && (debugSkip & (SkipReceiverBatch | TryOrderedSprites)) == 0)
            {
                orderedKind = 1;
                ordered = NewOrdered(1);
                ordered.Finish();
                if (!ordered.Usable) ordered = null;
            }
            compat?.WarmUpWater();
        }

        public void WarmUpLight()
        {
            if (localLight != null || (debugSkip & SkipLight) != 0) return;
            foreach (DrawPart p in globalParts)
            {
                if (p.mat != MatBases.LightOverlay) continue;
                localLight = new ExteriorLocalLight(map, fr, snap, shiftZ);
                localLight.Prepare();
                return;
            }
        }

        public bool WarmUpOne()
        {
            if (warmComplete) return true;
            for (int k = 0; k < chunks.Length; k++)
            {
                ExteriorChunk c = chunks[(warmCursor + k) % chunks.Length];
                if (c.failed || (c.built && !c.shadowsDirty)) continue;
                warmCursor = (warmCursor + k + 1) % chunks.Length;
                if (c.built) BuildThings(c);
                else Build(c);
                return false;
            }
            DropPrinters();
            warmComplete = true;
            return true;
        }

        public void MarkStale()
        {
            cov.stale = true;
            sigStale = true;
        }


        private bool SampleLeafless()
        {
            bool changed = false;
            for (int t = 0; t < leafless.Length; t++)
            {
                ThingDef def = snap.thingDefs[t];
                if (def?.plant == null || (def.plant.leaflessGraphic == null && def.plant.leaflessImmatureGraphic == null)) continue;
                List<Thing> list = map.listerThings.ThingsOfDef(def);
                if (list.Count == 0) continue;
                int stride = Mathf.Max(1, list.Count / 40), yes = 0, n = 0;
                for (int i = 0; i < list.Count; i += stride)
                {
                    if (list[i] is Plant p) { n++; if (p.LeaflessNow) yes++; }
                }
                bool bare = n > 0 && yes * 2 > n;
                if (bare != leafless[t]) { leafless[t] = bare; changed = true; }
            }
            return changed;
        }

        private void CheckSignatures()
        {
            sigStale = false;
            bool checkPlants = checkedCoverageVersion != cov.version;
            checkedCoverageVersion = cov.version;
            if (SampleLeafless()) checkPlants = true;

            seamRevision++;
            if (checkPlants) plantRevision++;
            if (levelKinds == null && FogVeil.PerimeterSignature(map, fr, snap) != fogVeilPerimeterSig)
                RefreshFogVeil();
        }

        private void RefreshFogVeil()
        {
            InvalidateStaticCache();
            FogVeil prev = fogVeil;
            fogVeil = FogVeil.Build(map, fr, snap, out fogVeilPerimeterSig);
            blockers = null;
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            if (prev != null)
            {
                minX = Math.Min(minX, prev.minX); minZ = Math.Min(minZ, prev.minZ);
                maxX = Math.Max(maxX, prev.maxX); maxZ = Math.Max(maxZ, prev.maxZ);
            }
            if (fogVeil != null)
            {
                minX = Math.Min(minX, fogVeil.minX); minZ = Math.Min(minZ, fogVeil.minZ);
                maxX = Math.Max(maxX, fogVeil.maxX); maxZ = Math.Max(maxZ, fogVeil.maxZ);
            }
            if (minX <= maxX)
            {
                int pad = smooth != null ? SmoothTerrainCompat.Radius + 2 : 2;
                minX -= pad; minZ -= pad; maxX += pad; maxZ += pad;
                foreach (ExteriorChunk c in chunks)
                    if (c.built && c.maxX >= minX && c.minX <= maxX && c.maxZ >= minZ && c.minZ <= maxZ)
                        c.groundDirty = true;
            }
            if (smooth != null) SmoothTerrainCompat.DirtyEdgeSections(map, fr);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void CheckChunk(ExteriorChunk c)
        {
            if (c.seamRevision != seamRevision)
            {
                c.seamRevision = seamRevision;
                if (c.seamCells.Length != 0 && SeamSignature(c) != c.seamSig) c.groundDirty = true;
                else if (smooth != null && c.seamCells.Length != 0 && !c.groundDirty && !c.iceDirty)
                {
                    if (c.seamBuiltTemp != null && c.seamOwnedByStrips && (debugSkip & SkipSeamSplit) == 0)
                    {
                        TerrainGrid tg = map.terrainGrid;
                        bool[] see = smooth.seeThrough();
                        int[] cells = c.seamCells;
                        ushort[] builtTemp = c.seamBuiltTemp;
                        for (int k = 0; k < cells.Length; k++)
                        {
                            if (EffectiveTempHash(tg, cells[k], see) != builtTemp[k])
                            {
                                c.iceDirty = true;
                                break;
                            }
                        }
                    }
                    else if (IceSignature(c) != c.iceSig) c.iceDirty = true;
                }
            }
            if (c.plantRevision != plantRevision)
            {
                c.plantRevision = plantRevision;
                if (c.plantBuckets != null && (debugOpt & OptNoPlantTiles) == 0 && c.thingsOwnedByBuckets)
                {
                    if (!c.groundDirty) CheckPlantBuckets(c);
                }
                else if (!c.groundDirty && !c.thingsDirty && ThingsSignature(c) != c.thingsSig) c.thingsDirty = true;
            }
        }

        private byte EvalPlantState(in ExteriorChunk.PlantProbe p)
        {
            byte snow = cov.SnowByteAt(p.cell);
            byte sand = cov.SandByteAt(p.cell);
            byte depth = snow >= sand ? snow : sand;
            bool hidden = depth >= p.hideThreshold || (p.ice && cov.IceByteAt(p.cell) != 0);
            if (hidden) return 4;
            if (snowMode == null) return (byte)((leafless[p.def] ? 2 : 0) | (p.snow && snow > 204 ? 1 : 0));
            int s = leafless[p.def] ? 2 : 0;
            switch (snowMode[p.def])
            {
                case 1: if (p.snow && vanOverLut[snow]) s |= 1; break;
                case 2: if (wrOverLut[snow]) s |= 8; if (p.snow && snow > 204) s |= 1; break;
                case 3: s |= wrStageLut[snow] << 3; if (p.snow && snow > 204) s |= 1; break;
                case 4: if (wrOverLut[snow]) s |= 8; break;
            }
            return (byte)s;
        }

        private void RecomputeSnowModes()
        {
            WrSnow.ReadSettings();
            wrSettingsVersion = WrSnow.SettingsVersion;
            int n = snap.thingDefs.Length;
            snowMode ??= new byte[n];
            for (int t = 0; t < n; t++)
            {
                ThingDef def = snap.thingDefs[t];
                byte mode = 0;
                if (def?.plant != null)
                {
                    PlantProperties pp = def.plant;
                    bool rt = realtimePlantSize != null && t < realtimePlantSize.Length && realtimePlantSize[t].x > 0f;
                    mode = 1;
                    if (!rt && !WrSnow.NoSnow(def))
                    {
                        if (pp.IsTree) { if (WrSnow.Trees) mode = 3; }
                        else if (pp.maxMeshCount <= 4 && WrSnow.Bushes) mode = 2;
                    }
                }
                else if (def != null && WrItemCandidate(def))
                    mode = (byte)((def.category == ThingCategory.Item ? WrSnow.Items : WrSnow.Buildings) ? 4 : 0);
                snowMode[t] = mode;
            }
            for (int b = 0; b < 256; b++)
            {
                float depth = b / 255f;
                wrOverLut[b] = depth >= WrSnow.Threshold;
                vanOverLut[b] = depth > WrSnow.Threshold;
                wrStageLut[b] = depth >= WrSnow.FirstDepth ? (byte)(1 + WrSnow.Stage(depth)) : (byte)0;
            }
        }

        private static bool WrItemCandidate(ThingDef def) =>
            (def.category == ThingCategory.Item || (def.category == ThingCategory.Building && (int)def.altitudeLayer >= (int)AltitudeLayer.DoorMoveable)) &&
            !WrSnow.NoSnow(def);

        private void WrSnowTick()
        {
            nextWrCheck = Time.realtimeSinceStartup + 0.5f;
            bool settings = WrSnow.ReadSettings() || wrSettingsVersion != WrSnow.SettingsVersion;
            int r = WrSnow.Revalidate();
            if (settings)
            {
                RecomputeSnowModes();
                plantRevision++;
                WrSnowRefresh(urgent: r == 2);
            }
            else if (r != 0) WrSnowRefresh(urgent: r == 2);
        }

        private bool HasWrProbe(IReadOnlyList<ExteriorChunk.PlantProbe> probes)
        {
            for (int i = 0; i < probes.Count; i++) if (snowMode[probes[i].def] >= 2) return true;
            return false;
        }

        private void WrSnowRefresh(bool urgent)
        {
            WrSnow.Forget();
            bool any = false;
            foreach (ExteriorChunk c in chunks)
            {
                if (!c.built || c.failed) continue;
                if (BucketOwned(c))
                {
                    bool touched = false;
                    foreach (var pb in c.plantBuckets)
                    {
                        if (!HasWrProbe(pb.probes)) continue;
                        pb.dirty = true;
                        pb.canCacheQuads = false;
                        pb.builtAt = -100f;
                        if (urgent)
                        {
                            PrintLayer.Destroy(pb.things);
                            Array.Clear(pb.rendered, 0, pb.rendered.Length);
                        }
                        touched = true;
                    }
                    if (!touched) continue;
                    if (urgent) SyncPlantBuckets(c);
                    c.thingsDirty = true;
                    any = true;
                }
                else if (c.probes.Count != 0 && HasWrProbe(c.probes))
                {
                    if (urgent) PrintLayer.Destroy(c.things);
                    c.thingsDirty = true;
                    c.thingsBuiltAt = -100f;
                    any = true;
                }
            }
            if (!any) return;
            bucketWaveAt = 0f;
            if (urgent) InvalidateWide(release: true);
            else InvalidateSeasonalWide();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void CheckPlantBuckets(ExteriorChunk c)
        {
            bool anyDirty = false;
            ExteriorChunk.PlantBucket[] buckets = c.plantBuckets;
            for (int b = 0; b < buckets.Length; b++)
            {
                ExteriorChunk.PlantBucket pb = buckets[b];
                bool dirty = pb.dirty;
                bool shDirty = pb.shadowsDirty;
                if (dirty && (!pb.hasShadows || shDirty))
                {
                    anyDirty = true;
                    continue;
                }
                ExteriorChunk.PlantProbe[] probes = pb.probes;
                byte[] builtState = pb.builtState;
                for (int k = 0; k < probes.Length; k++)
                {
                    ref readonly var p = ref probes[k];
                    byte state = EvalPlantState(in p);
                    byte prev = builtState[k];
                    if (state == prev) continue;
                    dirty = true;
                    if (p.hasShadow && ((state == 4) != (prev == 4) || (p.realtime && ((state & 2) != (prev & 2)))))
                        shDirty = true;
                    if (!pb.hasShadows || shDirty) break;
                }
                if (dirty) { pb.dirty = true; anyDirty = true; }
                if (shDirty) pb.shadowsDirty = true;
            }
            if (anyDirty) c.thingsDirty = true;
        }

        private bool ReadyForThingsRebuild(ExteriorChunk c, float now)
        {
            if (c.plantBuckets == null || (debugOpt & OptNoPlantTiles) != 0 || !c.thingsOwnedByBuckets)
                return now - c.thingsBuiltAt > ThingsRebuildInterval;
            ExteriorChunk.PlantBucket[] buckets = c.plantBuckets;
            for (int i = 0; i < buckets.Length; i++)
                if (buckets[i].dirty && now - buckets[i].builtAt > ThingsRebuildInterval)
                    return true;
            return false;
        }

        private const float BucketWaveInterval = 2f;
        private static readonly long BucketFrameBudgetTicks = System.Diagnostics.Stopwatch.Frequency / 1000;
        private float bucketWaveAt;

        private bool nowWaveFrame(out float now)
        {
            now = Time.realtimeSinceStartup;
            return now >= bucketWaveAt;
        }

        private bool BucketOwned(ExteriorChunk c) =>
            c.plantBuckets != null && (debugOpt & OptNoPlantTiles) == 0 && c.thingsOwnedByBuckets;

        private void DeferThingsUntil(ExteriorChunk c)
        {
            if (c.plantBuckets == null || (debugOpt & OptNoPlantTiles) != 0 || !c.thingsOwnedByBuckets)
            {
                staticCache.DeferUntil(c.thingsBuiltAt + ThingsRebuildInterval);
                return;
            }
            float minAt = float.MaxValue;
            ExteriorChunk.PlantBucket[] buckets = c.plantBuckets;
            for (int i = 0; i < buckets.Length; i++)
                if (buckets[i].dirty && buckets[i].builtAt < minAt) minAt = buckets[i].builtAt;
            if (minAt < float.MaxValue) staticCache.DeferUntil(Math.Max(minAt + ThingsRebuildInterval, bucketWaveAt));
        }

        private int SeamSignature(ExteriorChunk c)
        {
            unchecked
            {
                int h = 17;
                TerrainGrid tg = map.terrainGrid;
                foreach (int idx in c.seamCells)
                {
                    h = h * 31 + tg.TerrainAtIgnoreTemp(idx).shortHash;
                    h = h * 31 + (tg.ColorAt(idx)?.shortHash ?? 0);
                    h = h * 31 + (tg.FoundationAt(idx) != null ? 1 : 0);
                    Building ed = map.edificeGrid[idx];
                    h = h * 31 + (ed != null && (ed.def.coversFloor || ed.def.castEdgeShadows) ? ed.def.shortHash : 0);
                    h = h * 31 + (int)map.linkGrid.LinkFlagsAt(map.cellIndices.IndexToCell(idx));
                    h = h * 31 + (map.fogGrid.IsFogged(idx) ? 1 : 0);
                    h = h * 31 + (map.roofGrid.RoofAt(idx)?.shortHash ?? 0);
                }
                return h;
            }
        }

        private int IceSignature(ExteriorChunk c)
        {
            if (smooth == null) return 0;
            unchecked
            {
                int h = 19;
                TerrainGrid tg = map.terrainGrid;
                foreach (int idx in c.seamCells) h = h * 31 + (tg.TempTerrainAt(idx)?.shortHash ?? 0);
                return h;
            }
        }

        private static ushort EffectiveTempHash(TerrainGrid tg, int idx, bool[] see)
        {
            TerrainDef td = tg.TempTerrainAt(idx);
            if (td == null || (see != null && td.index < see.Length && see[td.index])) return 0;
            return td.shortHash != 0 ? td.shortHash : (ushort)1;
        }

        private void InitSeamSubStrips(ExteriorChunk c)
        {
            var subs = new List<ExteriorChunk.SeamSubStrip>(6);
            void AddArm(int ax0, int az0, int ax1, int az1)
            {
                if (ax0 > ax1 || az0 > az1) return;
                if (ax1 - ax0 >= az1 - az0)
                {
                    for (int x = ax0; x <= ax1; x += SeamSubStripSize)
                        subs.Add(new ExteriorChunk.SeamSubStrip { minX = x, minZ = az0, maxX = Math.Min(x + SeamSubStripSize - 1, ax1), maxZ = az1 });
                }
                else
                {
                    for (int z = az0; z <= az1; z += SeamSubStripSize)
                        subs.Add(new ExteriorChunk.SeamSubStrip { minX = ax0, minZ = z, maxX = ax1, maxZ = Math.Min(z + SeamSubStripSize - 1, az1) });
                }
            }
            int x0 = c.stripMinX, z0 = c.stripMinZ, x1 = c.stripMaxX, z1 = c.stripMaxZ;
            int sx = snap.sizeX, sz = snap.sizeZ;
            if (x1 < 0 || x0 >= sx || z1 < 0 || z0 >= sz)
            {
                AddArm(x0, z0, x1, z1);
            }
            else
            {
                if (x0 < 0) AddArm(x0, z0, Math.Min(x1, -1), z1);
                if (x1 >= sx) AddArm(Math.Max(x0, sx), z0, x1, z1);
                int mx0 = Math.Max(x0, 0), mx1 = Math.Min(x1, sx - 1);
                if (mx0 <= mx1)
                {
                    if (z0 < 0) AddArm(mx0, z0, mx1, Math.Min(z1, -1));
                    if (z1 >= sz) AddArm(mx0, Math.Max(z0, sz), mx1, z1);
                }
            }
            c.seamStrips = subs.ToArray();
            int n = c.seamCells.Length;
            c.seamBuiltTemp = new ushort[n];
            c.seamCellX = new short[n];
            c.seamCellZ = new short[n];
            CellIndices ci = map.cellIndices;
            for (int k = 0; k < n; k++)
            {
                IntVec3 cell = ci.IndexToCell(c.seamCells[k]);
                c.seamCellX[k] = (short)cell.x;
                c.seamCellZ[k] = (short)(cell.z - fr.originZ);
            }
        }

        private void RecordSeamTemp(ExteriorChunk c)
        {
            if (c.seamBuiltTemp == null || smooth == null) return;
            TerrainGrid tg = map.terrainGrid;
            bool[] see = smooth.seeThrough();
            int[] cells = c.seamCells;
            ushort[] builtTemp = c.seamBuiltTemp;
            for (int k = 0; k < cells.Length; k++)
                builtTemp[k] = EffectiveTempHash(tg, cells[k], see);
        }

        private static void DestroySeamStrips(ExteriorChunk c)
        {
            if (c.seamOwnedByStrips && c.seamStrips != null)
            {
                for (int i = 0; i < c.seamStrips.Length; i++)
                {
                    var sub = c.seamStrips[i];
                    PrintLayer.Destroy(sub.ground);
                    PrintLayer.Destroy(sub.water);
                    sub.dirty = false;
                }
                c.seamGround.Clear();
                c.seamWater.Clear();
            }
            else
            {
                PrintLayer.Destroy(c.seamGround);
                PrintLayer.Destroy(c.seamWater);
                if (c.seamStrips != null)
                {
                    for (int i = 0; i < c.seamStrips.Length; i++)
                    {
                        var sub = c.seamStrips[i];
                        PrintLayer.Destroy(sub.ground);
                        PrintLayer.Destroy(sub.water);
                        sub.dirty = false;
                    }
                }
            }
            c.seamOwnedByStrips = false;
        }

        private static void SyncSeamLists(ExteriorChunk c)
        {
            c.seamGround.Clear();
            c.seamWater.Clear();
            if (c.seamStrips == null) return;
            for (int i = 0; i < c.seamStrips.Length; i++)
            {
                var sub = c.seamStrips[i];
                c.seamGround.AddRange(sub.ground);
                c.seamWater.AddRange(sub.water);
            }
            c.seamOwnedByStrips = true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void RebuildIceGround(ExteriorChunk c)
        {
            if (smooth == null || smoothFailed || !smooth.Meshing || (debugSkip & (SkipGround | SkipWater)) != 0) { Build(c); return; }
            if (!c.hasStrip) { Build(c); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if ((debugSkip & SkipSeamSplit) != 0 || c.seamStrips == null || c.seamStrips.Length == 0 || c.seamBuiltTemp == null)
            {
                InvalidateStaticCache();
                DestroySeamStrips(c);
                if (!PrintSmoothGround(c, true)) { Build(c); return; }
                c.iceSig = IceSignature(c);
                c.iceDirty = false;
                c.groundBuiltAt = Time.realtimeSinceStartup;
                UpdateBounds(c);
                BtbStats.iceRebuilds++;
                BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                return;
            }
            if (!c.seamOwnedByStrips)
            {
                InvalidateStaticCache();
                DestroySeamStrips(c);
                for (int s = 0; s < c.seamStrips.Length; s++) c.seamStrips[s].dirty = true;
                if (!PrintSmoothSeamStripsSafe(c)) { Build(c); return; }
                SyncSeamLists(c);
                RecordSeamTemp(c);
                c.iceSig = IceSignature(c);
                c.iceDirty = false;
                c.groundBuiltAt = Time.realtimeSinceStartup;
                UpdateBounds(c);
                BtbStats.iceRebuilds++;
                BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                return;
            }
            TerrainGrid tg = map.terrainGrid;
            bool[] see = smooth.seeThrough();
            int[] cells = c.seamCells;
            ushort[] builtTemp = c.seamBuiltTemp;
            short[] cx = c.seamCellX, cz = c.seamCellZ;
            ExteriorChunk.SeamSubStrip[] subs = c.seamStrips;
            for (int s = 0; s < subs.Length; s++) subs[s].dirty = false;
            const int depR = SmoothTerrainCompat.Radius;
            bool anySubDirty = false;
            for (int k = 0; k < cells.Length; k++)
            {
                ushort cur = EffectiveTempHash(tg, cells[k], see);
                if (cur == builtTemp[k]) continue;
                builtTemp[k] = cur;
                int mx = cx[k], mz = cz[k];
                for (int s = 0; s < subs.Length; s++)
                {
                    var sub = subs[s];
                    if (mx >= sub.minX - depR && mx <= sub.maxX + depR &&
                        mz >= sub.minZ - depR && mz <= sub.maxZ + depR)
                    {
                        sub.dirty = true;
                        anySubDirty = true;
                    }
                }
            }
            if (!anySubDirty)
            {
                c.iceSig = IceSignature(c);
                c.iceDirty = false;
                BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                return;
            }
            InvalidateStaticCache();
            if (!PrintSmoothSeamStripsSafe(c)) { Build(c); return; }
            SyncSeamLists(c);
            c.iceSig = IceSignature(c);
            c.iceDirty = false;
            c.groundBuiltAt = Time.realtimeSinceStartup;
            UpdateBounds(c);
            BtbStats.iceRebuilds++;
            BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private int ThingsSignature(ExteriorChunk c)
        {
            unchecked
            {
                int h = 23;
                foreach (var p in c.probes) h = h * 31 + EvalPlantState(in p);
                return h;
            }
        }

        private bool IsSnowy(Deco d) => cov.SnowAt(Mathf.FloorToInt(d.x), Mathf.FloorToInt(d.z)) > 204;

        private bool Hidden(Deco d, ThingDef def)
        {
            int x = Mathf.FloorToInt(d.x), z = Mathf.FloorToInt(d.z);
            if (def.hideAtSnowOrSandDepth < 1f && Math.Max(cov.SnowAt(x, z), cov.SandAt(x, z)) / 255f > def.hideAtSnowOrSandDepth) return true;
            return def.plant != null && !def.plant.showInFrozenWater && cov.IceAt(x, z);
        }


        private void Build(ExteriorChunk c)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BuildInner(c);
            BtbStats.chunkBuilds++;
            BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        private void BuildInner(ExteriorChunk c)
        {
            ReleaseGround();
            PrintLayer.Destroy(c.ground);
            PrintLayer.Destroy(c.water);
            DestroySeamStrips(c);
            PrintLayer.Destroy(c.overlay);
            PrintLayer.Destroy(c.pollutionClouds);
            PrintLayer.Destroy(c.snow);
            PrintLayer.Destroy(c.ice);
            try
            {
                printer ??= NewPrinter();
                if (!(smooth != null && !smoothFailed && smooth.Meshing && PrintSmoothGround(c)))
                {
                    bool ground = (debugSkip & SkipGround) == 0, water = (debugSkip & SkipWater) == 0;
                    if (water) waterPrinter ??= NewPrinter();
                    if (ground || water) PrintGround(c, ground, water);
                    printer.Harvest(c.ground, baseLayer);
                    if (water) waterPrinter.Harvest(c.water, waterLayer);
                }
                if ((debugSkip & SkipFog) == 0) PrintFog(c);
                if ((debugSkip & SkipEdgeShadows) == 0) PrintEdgeShadows(c);
                if (IsAasbLevel && (debugSkip & SkipRocks) == 0) PrintAasbMountainCaps(c);
                if (IsTrueLevelsLevel && (debugSkip & SkipGround) == 0) PrintTrueLevelsFloorEdges(c);
                printer.Harvest(c.overlay, fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : -1);
                if (fr.banded) { LateMask(c.overlay); EarlyEdgeShadows(c.overlay); }
                if (levelKinds == null && ModsConfig.BiotechActive) PrintPollutionClouds(c);
                if ((debugSkip & SkipCoverage) == 0 && levelKinds == null) PrintCoverageMesh(c, snowMat, false);
                printer.Harvest(c.snow, baseLayer);
                if (iceMat != null && (debugSkip & SkipCoverage) == 0 && levelKinds == null)
                {
                    PrintCoverageMesh(c, iceMat, true);
                    printer.Harvest(c.ice, baseLayer);
                }
                c.seamSig = SeamSignature(c);
                c.iceSig = IceSignature(c);
                c.iceDirty = false;
                c.groundBuiltAt = Time.realtimeSinceStartup;
                c.groundDirty = false;
                c.built = true;
                c.fixedThingsDirty = true;
                BuildThings(c);
            }
            catch (Exception e)
            {
                Fail(c, e);
            }
        }

        private static readonly Dictionary<Material, Material> noDepth = new Dictionary<Material, Material>();
        private static readonly FieldInfo WindMaterials = AccessTools.Field(typeof(WindManager), "plantMaterials");

        private static void RegisterWindClone(Material source, Material clone)
        {
            if (!source.HasProperty(ShaderPropertyIDs.SwayHead) || !clone.HasProperty(ShaderPropertyIDs.SwayHead)) return;
            clone.SetFloat(ShaderPropertyIDs.SwayHead, source.GetFloat(ShaderPropertyIDs.SwayHead));
            WindManager.Notify_PlantMaterialCreated(clone);
        }

        private void Unraise(List<DrawPart> parts)
        {
            if (!fr.banded || (debugSkip & KeepThingDepth) != 0) return;
            for (int i = 0; i < parts.Count; i++)
            {
                DrawPart p = parts[i];
                if (p.mat == null) continue;
                if (isoRim != null && isoRim.IsIsoRimSolidMaterial(p.mat)) continue;
                if (!noDepth.TryGetValue(p.mat, out Material m))
                {
                    m = new Material(p.mat) { name = p.mat.name + " (BTB raised)" };
                    m.SetFloat("_ZWriteMode", 0f);
                    if (m.renderQueue < 2700)
                        m.renderQueue = 2700 + Mathf.Clamp((p.mat.renderQueue - 2000) / 5, 0, 140);
                    RegisterWindClone(p.mat, m);
                    noDepth[p.mat] = m;
                }
                p.mat = m;
                parts[i] = p;
            }
        }

        private void BindShadowReceivers(List<DrawPart> parts)
        {
            shadowReceivers ??= new Dictionary<Material, Material>();
            for (int i = 0; i < parts.Count; i++)
            {
                DrawPart part = parts[i];
                if (!shadowReceivers.TryGetValue(part.mat, out Material receiver))
                {
                    string name = part.mat.shader?.name switch
                    {
                        "Cutout" => "BTB_ShadowReceiver",
                        "CutoutPlant" or "WR_SnowPlant" => "BTB_ShadowReceiverPlant",
                        "CutoutComplex" => "BTB_ShadowReceiverComplex",
                        "CutoutWithOverlay" => "BTB_ShadowReceiverOverlay",
                        _ => null
                    };
                    if (name != null && Waylith.Rendering.ShaderRegistry.TryResolve(name, out var program) && !program.HasErrors)
                    {
                        Shader shader = ShaderDatabase.LoadShader(name);
                        if (shader != null)
                        {
                            receiver = new Material(part.mat) { shader = shader, name = part.mat.name + " (BTB shadow receiver)", renderQueue = 3166 };
                            RegisterWindClone(part.mat, receiver);
                        }
                    }
                    shadowReceivers.Add(part.mat, receiver);
                }
                part.shadowReceiver = receiver;
                parts[i] = part;
            }
        }

        private static void DestroyPlantBuckets(ExteriorChunk c)
        {
            if (c.thingsOwnedByBuckets && c.plantBuckets != null)
            {
                for (int i = 0; i < c.plantBuckets.Length; i++)
                {
                    var pb = c.plantBuckets[i];
                    PrintLayer.Destroy(pb.things);
                    PrintLayer.Destroy(pb.shadows);
                }
                c.things.Clear();
                c.shadows.Clear();
            }
            else
            {
                PrintLayer.Destroy(c.things);
                PrintLayer.Destroy(c.shadows);
                if (c.plantBuckets != null)
                {
                    for (int i = 0; i < c.plantBuckets.Length; i++)
                    {
                        var pb = c.plantBuckets[i];
                        PrintLayer.Destroy(pb.things);
                        PrintLayer.Destroy(pb.shadows);
                    }
                }
            }
            c.thingsOwnedByBuckets = false;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private static void SyncPlantBuckets(ExteriorChunk c)
        {
            c.things.Clear();
            c.shadows.Clear();
            if (c.stableCounts != null) Array.Copy(c.stableCounts, c.rendered, c.rendered.Length);
            else Array.Clear(c.rendered, 0, c.rendered.Length);
            if (c.plantBuckets == null) return;
            for (int i = 0; i < c.plantBuckets.Length; i++)
            {
                var pb = c.plantBuckets[i];
                c.things.AddRange(pb.things);
                c.shadows.AddRange(pb.shadows);
                for (int k = 0; k < c.rendered.Length; k++) c.rendered[k] += pb.rendered[k];
            }
            c.thingsOwnedByBuckets = true;
        }

        private readonly List<int> tmpBucketMarks = new();
        private readonly List<PlantQuad> tmpCapturedQuads = new();
        private readonly List<PlantQuad> tmpCompactQuads = new();
        private readonly List<DrawPart> tmpNewBucketParts = new();
        private LayerSubMesh[] dirtySubMeshMap = new LayerSubMesh[64];

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void BuildPlantBucket(ExteriorChunk c, ExteriorChunk.PlantBucket pb, bool initialBuild)
        {
            PrintLayer.Destroy(pb.things);
            PrintLayer.Destroy(pb.shadows);
            Array.Clear(pb.rendered, 0, pb.rendered.Length);
            pb.cacheMats.Clear();
            pb.cacheMatMap.Clear();
            pb.quadPool.Clear();
            pb.quadVert.Clear();
            pb.liveQuads = 0;
            pb.canCacheQuads = true;

            printer.Seed(pb.thingMats);
            if (shadowsOn) shadowPrinter.Seed(pb.shadowMats);
            for (int k = 0; k < pb.decos.Length; k++)
            {
                pb.cachedState[k] = 255;
                pb.quadStart[k] = 0;
                pb.quadCount[k] = 0;
                byte state = EvalPlantState(in pb.probes[k]);
                pb.builtState[k] = state;
                Deco d = snap.decos[pb.decos[k]];
                ThingDef def = snap.thingDefs[d.def];
                if (def == null || def.graphicData == null || DecoVeiled(d, def) || state == 4) continue;
                try
                {
                    if (pb.canCacheQuads) printer.MarkSubMeshCounts(tmpBucketMarks);
                    if (def.plant != null) PrintPlant(d, def, leafless[d.def], emitShadow: shadowsOn && pb.probes[k].hasShadow);
                    else PrintStone(d, def, emitShadow: shadowsOn && pb.probes[k].hasShadow);
                    if (pb.canCacheQuads)
                    {
                        if (printer.TryCaptureQuadsSince(tmpBucketMarks, pb.cacheMats, pb.cacheMatMap, tmpCapturedQuads, tmpCapturedVerts))
                        {
                            pb.quadStart[k] = pb.quadPool.Count;
                            pb.quadCount[k] = (ushort)tmpCapturedQuads.Count;
                            pb.quadPool.AddRange(tmpCapturedQuads);
                            pb.quadVert.AddRange(tmpCapturedVerts);
                            pb.liveQuads += tmpCapturedQuads.Count;
                            pb.cachedState[k] = state;
                        }
                        else pb.canCacheQuads = false;
                    }
                    pb.rendered[DecoKind.Of(def)]++;
                }
                catch (Exception e)
                {
                    pb.canCacheQuads = false;
                    ReportDecoFailure(d, def, e);
                }
            }
            printer.Harvest(pb.things, baseLayer, pb.thingMats);
            if (shadowsOn) BindShadowReceivers(pb.things);
            Unraise(pb.things);
            if (shadowsOn) HarvestShadows(pb.shadows, pb.shadowMats);
            int nm = pb.cacheMats.Count;
            if (pb.matVerts == null || pb.matVerts.Length < nm) { pb.matVerts = new int[nm + 8]; pb.matDead = new int[nm + 8]; }
            Array.Clear(pb.matVerts, 0, pb.matVerts.Length);
            Array.Clear(pb.matDead, 0, pb.matDead.Length);
            for (int i = 0; i < pb.things.Count; i++)
                if (pb.things[i].mat != null && pb.cacheMatMap.TryGetValue(pb.things[i].mat, out int mi))
                    pb.matVerts[mi] = pb.things[i].mesh.vertexCount;
            pb.dirty = false;
            pb.shadowsDirty = false;
            pb.builtAt = Time.realtimeSinceStartup;
        }

        private readonly List<int> tmpCapturedVerts = new();
        private bool[] bucketFull = new bool[64], bucketIndex = new bool[64];
        private List<int>[] bucketTris = new List<int>[64];
        private readonly List<Material> tmpSeedMats = new();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void FinishBucketRebuild(ExteriorChunk c)
        {
            SyncPlantBuckets(c);
            c.thingsDirty = false;
            for (int i = 0; i < c.plantBuckets.Length; i++) if (c.plantBuckets[i].dirty) { c.thingsDirty = true; break; }
            UpdateBounds(c);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void RebuildNextPlantBucket(ExteriorChunk c, float now)
        {
            ExteriorChunk.PlantBucket target = null;
            for (int i = 0; i < c.plantBuckets.Length; i++)
            {
                var pb = c.plantBuckets[i];
                if (pb.dirty && now - pb.builtAt > ThingsRebuildInterval) { target = pb; break; }
            }
            if (target == null) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                printer ??= NewPrinter();
                if (shadowsOn) shadowPrinter ??= NewPrinter();
                if (!target.canCacheQuads || (debugSkip & SkipDecos) != 0)
                {
                    InvalidateSeasonalWide();
                    BuildPlantBucket(c, target, initialBuild: true);
                    FinishBucketRebuild(c);
                    BtbStats.plantBucketRebuilds++;
                    BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                    return;
                }

                bool anyPlantChanged = false;
                bool cacheFailed = false;
                printer.Discard();
                int capMats = Math.Max(target.cacheMats.Count + 16, 64);
                if (bucketFull.Length < capMats) { bucketFull = new bool[capMats * 2]; bucketIndex = new bool[capMats * 2]; Array.Resize(ref bucketTris, capMats * 2); }
                Array.Clear(bucketFull, 0, bucketFull.Length);
                Array.Clear(bucketIndex, 0, bucketIndex.Length);

                for (int k = 0; k < target.decos.Length; k++)
                {
                    ref readonly var p = ref target.probes[k];
                    byte newState = EvalPlantState(in p);
                    byte oldState = target.builtState[k];
                    if (newState == oldState) continue;

                    anyPlantChanged = true;
                    Deco d = snap.decos[target.decos[k]];
                    ThingDef def = snap.thingDefs[d.def];
                    bool drawable = def != null && def.graphicData != null && !DecoVeiled(d, def);
                    bool wasShown = oldState != 4 && oldState != 255;
                    bool shown = newState != 4 && drawable;

                    if (shown && target.cachedState[k] != newState)
                    {
                        int q0 = target.quadStart[k], q1 = q0 + target.quadCount[k];
                        for (int q = q0; q < q1; q++) bucketFull[target.quadPool[q].matIndex] = true;
                        try
                        {
                            printer.MarkSubMeshCounts(tmpBucketMarks);
                            if (def.plant != null) PrintPlant(d, def, leafless[d.def], emitShadow: false);
                            else PrintStone(d, def, emitShadow: false);
                            if (!printer.TryCaptureQuadsSince(tmpBucketMarks, target.cacheMats, target.cacheMatMap, tmpCapturedQuads))
                            {
                                cacheFailed = true;
                                break;
                            }
                        }
                        catch (Exception e)
                        {
                            ReportDecoFailure(d, def, e);
                            cacheFailed = true;
                            break;
                        }
                        if (bucketFull.Length < target.cacheMats.Count)
                        {
                            Array.Resize(ref bucketFull, target.cacheMats.Count * 2);
                            Array.Resize(ref bucketIndex, target.cacheMats.Count * 2);
                            Array.Resize(ref bucketTris, target.cacheMats.Count * 2);
                        }
                        int oldCnt = target.quadCount[k], newCnt = tmpCapturedQuads.Count;
                        target.liveQuads += newCnt - oldCnt;
                        int qs;
                        if (newCnt <= oldCnt) qs = target.quadStart[k];
                        else
                        {
                            qs = target.quadPool.Count;
                            for (int q = 0; q < newCnt; q++) { target.quadPool.Add(default); target.quadVert.Add(-1); }
                        }
                        for (int q = 0; q < newCnt; q++)
                        {
                            target.quadPool[qs + q] = tmpCapturedQuads[q];
                            target.quadVert[qs + q] = -1;
                            bucketFull[tmpCapturedQuads[q].matIndex] = true;
                        }
                        target.quadStart[k] = qs;
                        target.quadCount[k] = (ushort)newCnt;
                        target.cachedState[k] = newState;
                    }
                    else if (shown != wasShown)
                    {
                        int q0 = target.quadStart[k], q1 = q0 + target.quadCount[k];
                        for (int q = q0; q < q1; q++)
                        {
                            int mi = target.quadPool[q].matIndex;
                            if (target.quadVert[q] < 0) { if (shown) bucketFull[mi] = true; continue; }
                            bucketIndex[mi] = true;
                            target.matDead[mi] += shown ? -4 : 4;
                        }
                    }

                    if (drawable)
                    {
                        int dk = DecoKind.Of(def);
                        if (wasShown) target.rendered[dk]--;
                        if (newState != 4) target.rendered[dk]++;
                    }
                    target.builtState[k] = newState;
                }
                printer.Discard();

                if (cacheFailed)
                {
                    InvalidateSeasonalWide();
                    BuildPlantBucket(c, target, initialBuild: true);
                    FinishBucketRebuild(c);
                    BtbStats.plantBucketRebuilds++;
                    BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                    return;
                }

                int nMats = target.cacheMats.Count;
                if (target.matVerts.Length < nMats)
                {
                    Array.Resize(ref target.matVerts, nMats + 8);
                    Array.Resize(ref target.matDead, nMats + 8);
                }
                bool anyIndex = false, anyFull = false;
                for (int mi = 0; mi < nMats; mi++)
                {
                    if (bucketIndex[mi] && !bucketFull[mi] && target.matDead[mi] * 2 > target.matVerts[mi]) bucketFull[mi] = true;
                    if (bucketFull[mi]) { bucketIndex[mi] = false; anyFull = true; }
                    if (bucketIndex[mi]) { anyIndex = true; (bucketTris[mi] ??= new List<int>()).Clear(); }
                }

                if (anyIndex)
                {
                    for (int k = 0; k < target.decos.Length; k++)
                    {
                        if (target.builtState[k] == 4 || target.quadCount[k] == 0) continue;
                        int q0 = target.quadStart[k], q1 = q0 + target.quadCount[k];
                        for (int q = q0; q < q1; q++)
                        {
                            int mi = target.quadPool[q].matIndex;
                            if (!bucketIndex[mi]) continue;
                            int v = target.quadVert[q];
                            if (v < 0) { bucketIndex[mi] = false; bucketFull[mi] = true; anyFull = true; continue; }
                            var tri = bucketTris[mi];
                            tri.Add(v); tri.Add(v + 1); tri.Add(v + 2);
                            tri.Add(v); tri.Add(v + 2); tri.Add(v + 3);
                        }
                    }
                    for (int mi = 0; mi < nMats; mi++)
                        if (bucketIndex[mi] && bucketTris[mi].Count == 0) { bucketIndex[mi] = false; bucketFull[mi] = true; anyFull = true; }
                }

                bool meshChanged = false;
                if (anyFull)
                {
                    meshChanged = true;
                    for (int i = target.things.Count - 1; i >= 0; i--)
                    {
                        Material pm = target.things[i].mat;
                        if (pm != null && target.cacheMatMap.TryGetValue(pm, out int mi) && bucketFull[mi])
                        {
                            if (target.things[i].mesh != null) UnityEngine.Object.Destroy(target.things[i].mesh);
                            target.things.RemoveAt(i);
                        }
                    }
                    if (dirtySubMeshMap.Length < nMats) dirtySubMeshMap = new LayerSubMesh[nMats + 16];
                    Array.Clear(dirtySubMeshMap, 0, dirtySubMeshMap.Length);
                    tmpSeedMats.Clear();
                    for (int mi = 0; mi < nMats; mi++) if (bucketFull[mi]) tmpSeedMats.Add(target.cacheMats[mi]);
                    printer.Seed(tmpSeedMats);
                    for (int mi = 0; mi < nMats; mi++)
                        if (bucketFull[mi]) { dirtySubMeshMap[mi] = printer.GetSubMesh(target.cacheMats[mi]); target.matDead[mi] = 0; }

                    for (int k = 0; k < target.decos.Length; k++)
                    {
                        int q0 = target.quadStart[k], q1 = q0 + target.quadCount[k];
                        bool visible = target.builtState[k] != 4;
                        for (int q = q0; q < q1; q++)
                        {
                            PlantQuad pq = target.quadPool[q];
                            LayerSubMesh sm = dirtySubMeshMap[pq.matIndex];
                            if (sm == null) continue;
                            if (!visible) { target.quadVert[q] = -1; continue; }
                            target.quadVert[q] = sm.verts.Count;
                            PrintLayer.AppendQuad(sm, in pq);
                        }
                    }
                    for (int mi = 0; mi < nMats; mi++)
                        if (dirtySubMeshMap[mi] != null) target.matVerts[mi] = dirtySubMeshMap[mi].verts.Count;
                    Array.Clear(dirtySubMeshMap, 0, dirtySubMeshMap.Length);

                    tmpNewBucketParts.Clear();
                    printer.Harvest(tmpNewBucketParts, baseLayer);
                    if (shadowsOn) BindShadowReceivers(tmpNewBucketParts);
                    Unraise(tmpNewBucketParts);
                    target.things.AddRange(tmpNewBucketParts);
                    tmpNewBucketParts.Clear();

                    target.thingMats.Clear();
                    for (int i = 0; i < target.things.Count; i++)
                        if (target.things[i].mat != null) target.thingMats.Add(target.things[i].mat);
                }

                if (anyIndex)
                {
                    meshChanged = true;
                    for (int i = 0; i < target.things.Count; i++)
                    {
                        DrawPart part = target.things[i];
                        if (part.mat == null || !target.cacheMatMap.TryGetValue(part.mat, out int mi) || !bucketIndex[mi]) continue;
                        Mesh mesh = part.mesh;
                        Bounds b = mesh.bounds;
                        mesh.SetTriangles(bucketTris[mi], 0);
                        mesh.bounds = b;
                        WideBatch.MarkEdited(mesh);
                    }
                }

                bool wideInvalidated = false;
                if (meshChanged)
                {
                    InvalidateSeasonalWide();
                    wideInvalidated = true;
                }

                if (target.shadowsDirty && shadowsOn && (debugSkip & (SkipDecos | SkipDecoShadows)) == 0)
                {
                    if (!wideInvalidated) { InvalidateSeasonalWide(); wideInvalidated = true; }
                    PrintLayer.Destroy(target.shadows);
                    shadowPrinter.Seed(target.shadowMats);
                    for (int k = 0; k < target.decos.Length; k++)
                    {
                        if (target.builtState[k] == 4 || !target.probes[k].hasShadow) continue;
                        Deco d = snap.decos[target.decos[k]];
                        ThingDef def = snap.thingDefs[d.def];
                        if (def == null || def.graphicData == null || DecoVeiled(d, def)) continue;
                        PrintPlantShadowOnly(d, def, leafless[d.def]);
                    }
                    HarvestShadows(target.shadows, target.shadowMats);
                }

                if (target.quadPool.Count > target.liveQuads * 2 + 256)
                {
                    tmpCompactQuads.Clear();
                    tmpCapturedVerts.Clear();
                    for (int k = 0; k < target.decos.Length; k++)
                    {
                        int cnt = target.quadCount[k];
                        if (cnt == 0) continue;
                        int oldStart = target.quadStart[k];
                        target.quadStart[k] = tmpCompactQuads.Count;
                        for (int q = 0; q < cnt; q++)
                        {
                            tmpCompactQuads.Add(target.quadPool[oldStart + q]);
                            tmpCapturedVerts.Add(target.quadVert[oldStart + q]);
                        }
                    }
                    target.quadPool.Clear();
                    target.quadPool.AddRange(tmpCompactQuads);
                    target.quadVert.Clear();
                    target.quadVert.AddRange(tmpCapturedVerts);
                    tmpCompactQuads.Clear();
                    tmpCapturedVerts.Clear();
                }

                target.dirty = false;
                target.shadowsDirty = false;
                target.builtAt = now;
                if (wideInvalidated || anyPlantChanged) FinishBucketRebuild(c);
                else
                {
                    c.thingsDirty = false;
                    for (int i = 0; i < c.plantBuckets.Length; i++) if (c.plantBuckets[i].dirty) { c.thingsDirty = true; break; }
                }
                BtbStats.plantBucketRebuilds++;
                BtbStats.chunkBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            }
            catch (Exception e)
            {
                Fail(c, e);
            }
        }

        private void BuildThings(ExteriorChunk c, int spriteLevel = 0)
        {
            BtbStats.buildThingsCalls++;
            bool canSplitFixed = !fr.banded && Integrations.IsoRim == null && (debugOpt & OptNoPreserveWide) == 0;
            if (c.fixedThingsDirty || (debugOpt & OptNoPreserveWide) != 0) InvalidateWide(release: false);
            else InvalidateSeasonalWide();
            DestroyPlantBuckets(c);
            try
            {
                printer ??= NewPrinter();
                if (shadowsOn) shadowPrinter ??= NewPrinter();
                if (c.fixedThingsDirty)
                {
                    PrintLayer.Destroy(c.fixedThings);
                    PrintLayer.Destroy(c.fixedShadows);
                    if (c.bridges != null)
                    {
                        Material deck = MatFor(new TKey { def = TerrainDefOf.Bridge, foundation = true }, false);
                        foreach (int cell in c.bridges)
                            EmitTile(printer, deck, snap.LocalX(cell), snap.LocalZ(cell), AltitudeLayer.Terrain.AltitudeFor() + 0.04f);
                    }
                    bool isoRocks = isoRim != null && isoRim.Active3DRocks;
                    if ((debugSkip & SkipRocks) == 0)
                    {
                        if (isoRocks) isoRim.PrintRocks3D(printer, c, EffectiveRock, Rockish, Fogged, (debugSkip & SkipFog) != 0);
                        else PrintRocks(c);
                    }
                    if (snap.HasRuins && (debugSkip & SkipRuins) == 0)
                    {
                        if (isoRocks) isoRim.PrintRuins3D(printer, c, EffectiveRock, IsWallOrRockSolid);
                        else PrintRuins(c);
                    }
                    if (stones != null && (debugSkip & SkipRubble) == 0) PrintRubble(c);
                    if (shadowsOn && !(isoRim != null && isoRim.Ready && isoRim.SunShadowsReplaceGround)) PrintRockShadows(c);
                    if (canSplitFixed && c.stableDecos != null && (debugSkip & SkipDecos) == 0)
                    {
                        c.stableCounts ??= new int[DecoKind.Count];
                        Array.Clear(c.stableCounts, 0, c.stableCounts.Length);
                        PrintDecos(1f, c.stableDecos, c.stableCounts);
                    }
                    c.stableSprites = c.stableShadows = null;
                    printer.Harvest(c.fixedThings, baseLayer);
                    if (shadowsOn) BindShadowReceivers(c.fixedThings);
                    Unraise(c.fixedThings);
                    if (shadowsOn) HarvestShadows(c.fixedShadows);
                    c.fixedThingsDirty = false;
                }
                if (canSplitFixed && c.plantBuckets != null && (debugOpt & OptNoPlantTiles) == 0 && (debugSkip & SkipDecos) == 0)
                {
                    for (int i = 0; i < c.plantBuckets.Length; i++)
                    {
                        c.plantBuckets[i].shadowsDirty = shadowsOn && c.plantBuckets[i].hasShadows;
                        BuildPlantBucket(c, c.plantBuckets[i], initialBuild: true);
                    }
                    SyncPlantBuckets(c);
                }
                else
                {
                    printer.Seed(c.thingMats);
                    if (shadowsOn) shadowPrinter.Seed(c.shadowMats);
                    Array.Clear(c.rendered, 0, c.rendered.Length);
                    if ((debugSkip & SkipDecos) == 0)
                    {
                        if (canSplitFixed)
                        {
                            if (c.stableCounts != null) Array.Copy(c.stableCounts, c.rendered, c.rendered.Length);
                            if (c.seasonalDecos != null) PrintDecos(1f, c.seasonalDecos, c.rendered);
                        }
                        else if (c.stableDecos == null || c.seasonalDecos == null) PrintDecos(1f, c.decos, c.rendered);
                        else
                        {
                            if (c.stableSprites == null)
                            {
                                PrintDecos(1f, c.stableDecos, c.rendered);
                                c.stableCounts ??= new int[DecoKind.Count];
                                Array.Copy(c.rendered, c.stableCounts, c.rendered.Length);
                                c.stableSprites = printer.SavePrefix();
                                if (shadowsOn) c.stableShadows = shadowPrinter.SavePrefix();
                            }
                            else
                            {
                                Array.Copy(c.stableCounts, c.rendered, c.rendered.Length);
                                foreach (var part in c.stableSprites) part.Restore(printer);
                                if (shadowsOn) foreach (var part in c.stableShadows) part.Restore(shadowPrinter);
                            }
                            PrintDecos(1f, c.seasonalDecos, c.rendered);
                        }
                    }
                    printer.Harvest(c.things, baseLayer, c.thingMats ??= new List<Material>());
                    if (shadowsOn) BindShadowReceivers(c.things);
                    Unraise(c.things);
                    if (shadowsOn) HarvestShadows(c.shadows, c.shadowMats ??= new List<Material>());
                }
                if (levelScales != null && c.decos.Count != 0)
                {
                    bool first = c.staleLevels == null;
                    c.staleLevels ??= new bool[levelScales.Length];
                    for (int l = 1; l < levelScales.Length; l++)
                    {
                        if (SpriteLevel(l) != l) continue;
                        c.staleLevels[l] = true;
                        if (first || l == spriteLevel) PrintLevelThings(c, l);
                    }
                }
                c.shadowsDirty = false;
                c.thingsSig = ThingsSignature(c);
                c.thingsDirty = false;
                c.thingsBuiltAt = Time.realtimeSinceStartup;
                UpdateBounds(c);
            }
            catch (Exception e)
            {
                Fail(c, e);
            }
        }

        private void PrintLevelThings(ExteriorChunk c, int l)
        {
            PrintLayer.Destroy(c.levelThings?[l]);
            PrintLayer.Destroy(c.levelShadows?[l]);
            c.levelThings ??= new List<DrawPart>[levelScales.Length];
            c.levelThings[l] ??= new List<DrawPart>();
            c.levelMats ??= new List<Material>[levelScales.Length];
            c.levelShadowMats ??= new List<Material>[levelScales.Length];
            printer.Seed(c.levelMats[l]);
            if (shadowsOn) shadowPrinter.Seed(c.levelShadowMats[l]);
            if ((debugSkip & SkipDecos) == 0) PrintDecos(levelScales[l], c.decos);
            printer.Harvest(c.levelThings[l], baseLayer, c.levelMats[l] ??= new List<Material>());
            if (shadowsOn) BindShadowReceivers(c.levelThings[l]);
            Unraise(c.levelThings[l]);
            if (shadowsOn)
            {
                c.levelShadows ??= new List<DrawPart>[levelScales.Length];
                c.levelShadows[l] ??= new List<DrawPart>();
                HarvestShadows(c.levelShadows[l], c.levelShadowMats[l] ??= new List<Material>());
            }
            c.staleLevels[l] = false;
        }

        private void BuildLevelThings(ExteriorChunk c, int l)
        {
            InvalidateStaticCache();
            try
            {
                printer ??= NewPrinter();
                if (shadowsOn) shadowPrinter ??= NewPrinter();
                PrintLevelThings(c, l);
                UpdateBounds(c);
            }
            catch (Exception e)
            {
                Fail(c, e);
            }
        }

        private PrintLayer NewPrinter() => new PrintLayer(map, shiftZ) { recycle = true };

        private const float PrinterIdleSeconds = 10f;
        private float lastPrintAt;

        private void DropPrinters()
        {
            waterPrinter?.ReleasePool();
            waterPrinter = null;
            printer?.ReleasePool();
            shadowPrinter?.ReleasePool();
            smoothGround?.ReleasePool();
            printer = null;
            shadowPrinter = null;
        }

        private void Fail(ExteriorChunk c, Exception e)
        {
            ReleaseGround();
            InvalidateWide(release: true);
            failedGround = true;
            c.failed = true;
            DropPrinters();
            if (!loggedBuildError)
            {
                loggedBuildError = true;
                BtbLog.Warning($"Could not build exterior chunk at ({c.minX},{c.minZ}); that part of the edge is left empty. {e}");
            }
        }

        private static void UpdateBounds(ExteriorChunk c)
        {
            float minX = c.minX, minZ = c.minZ, maxX = c.maxX + 1, maxZ = c.maxZ + 1;
            void Acc(List<DrawPart> l)
            {
                foreach (DrawPart p in l)
                {
                    minX = Mathf.Min(minX, p.minX); minZ = Mathf.Min(minZ, p.minZ);
                    maxX = Mathf.Max(maxX, p.maxX); maxZ = Mathf.Max(maxZ, p.maxZ);
                }
            }
            Acc(c.ground); Acc(c.water); Acc(c.seamGround); Acc(c.seamWater); Acc(c.overlay); Acc(c.pollutionClouds); Acc(c.fixedThings); Acc(c.fixedShadows); Acc(c.things); Acc(c.shadows);
            if (c.levelShadows != null) foreach (var level in c.levelShadows) if (level != null) Acc(level);
            c.bMinX = minX; c.bMinZ = minZ; c.bMaxX = maxX; c.bMaxZ = maxZ;
        }

        private void PrintDirtySubStrips(ExteriorChunk c, bool g, bool w, ThingDef[] veil, bool retainCoverage = false)
        {
            for (int i = 0; i < c.seamStrips.Length; i++)
            {
                var sub = c.seamStrips[i];
                if (!sub.dirty) continue;
                PrintLayer.Destroy(sub.ground);
                PrintLayer.Destroy(sub.water);
                smoothGround.Print(c, sub.ground, sub.water, waterLayer, g, w, sub.minX, sub.minZ, sub.maxX, sub.maxZ, 1, sub.groundMats, sub.waterMats, veil, baseLayer, retainCoverage);
                sub.dirty = false;
            }
        }

        private bool PrintSmoothSeamStripsSafe(ExteriorChunk c)
        {
            try
            {
                smoothGround ??= new SmoothGround(smooth, map, fr, snap, compat, snap.Hydro ? FlowMat : null);
                PrintDirtySubStrips(c, (debugSkip & SkipGround) == 0, (debugSkip & SkipWater) == 0, fogVeil?.rock, retainCoverage: true);
                return true;
            }
            catch (Exception e)
            {
                HandleSmoothFail(c, e);
                return false;
            }
        }

        private void HandleSmoothFail(ExteriorChunk c, Exception e)
        {
            ReleaseGround();
            smoothFailed = true;
            smoothGround?.ReleasePool();
            smoothGround = null;
            PrintLayer.Destroy(c.ground);
            PrintLayer.Destroy(c.water);
            DestroySeamStrips(c);
            BtbLog.WarnOnce("Smooth Terrain's printers could not draw the landscape; the ordinary exterior is drawn instead.", e);
        }

        private bool PrintSmoothGround(ExteriorChunk c, bool seamOnly = false)
        {
            try
            {
                smoothGround ??= new SmoothGround(smooth, map, fr, snap, compat, snap.Hydro ? FlowMat : null);
                bool g = (debugSkip & SkipGround) == 0, w = (debugSkip & SkipWater) == 0;
                ThingDef[] veil = fogVeil?.rock;
                if (!c.hasStrip) smoothGround.Print(c, c.ground, c.water, waterLayer, g, w, c.minX, c.minZ, c.maxX, c.maxZ, 0, c.groundMats, c.waterMats, veil, baseLayer);
                else
                {
                    if (!seamOnly) smoothGround.Print(c, c.ground, c.water, waterLayer, g, w, c.minX, c.minZ, c.maxX, c.maxZ, 2, c.groundMats, c.waterMats, veil, baseLayer);
                    if (!seamOnly && c.seamStrips != null && c.seamStrips.Length != 0 && (debugSkip & SkipSeamSplit) == 0)
                    {
                        for (int i = 0; i < c.seamStrips.Length; i++) c.seamStrips[i].dirty = true;
                        PrintDirtySubStrips(c, g, w, veil);
                        SyncSeamLists(c);
                        RecordSeamTemp(c);
                    }
                    else
                    {
                        smoothGround.Print(c, c.seamGround, c.seamWater, waterLayer, g, w, c.stripMinX, c.stripMinZ, c.stripMaxX, c.stripMaxZ, 1, c.seamGroundMats, c.seamWaterMats, veil, baseLayer);
                        c.seamOwnedByStrips = false;
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                HandleSmoothFail(c, e);
                return false;
            }
        }

        internal void RestoreGround()
        {
            ReleaseGround();
            MarkGroundDirty();
        }

        public void MarkGroundDirty()
        {
            InvalidateStaticCache();
            bool smoothMeshing = smooth != null && !smoothFailed && smooth.Meshing;
            cov.SetSmoothFlood(smoothMeshing);
            float se = smoothMeshing ? 1f : 0f;
            for (int ch = 0; ch < 4; ch++)
            {
                floodMats[ch]?.SetFloat(BtbSmoothEdgeId, se);
                floodDepthMats[ch]?.SetFloat(BtbSmoothEdgeId, se);
            }
            foreach (ExteriorChunk c in chunks) if (c.built) c.groundDirty = true;
        }

        private void PrintPollutionClouds(ExteriorChunk c)
        {
            pollutionCloudMat ??= MaterialPool.MatFrom(ContentFinder<Texture2D>.Get("Other/PollutionCloud"), ShaderDatabase.PollutionCloud, Color.white, 3000);
            pollutionCloudMat.SetTexture(ShaderPropertyIDs.FadeTex, ContentFinder<Texture2D>.Get("Other/PollutionCloudFade"));
            pollutionCloudMat.SetVector(ShaderPropertyIDs.TexScrollSpeed, new Vector2(0.035f, 0.0125f));
            pollutionCloudMat.SetVector(ShaderPropertyIDs.TexScale, new Vector2(0.15f, 0.15f));
            int minSX = Mathf.FloorToInt(c.minX / 17f), maxSX = Mathf.FloorToInt(c.maxX / 17f);
            int minSZ = Mathf.FloorToInt((c.minZ + fr.originZ) / 17f), maxSZ = Mathf.FloorToInt((c.maxZ + fr.originZ) / 17f);
            var chosen = new List<IntVec3>(6);
            for (int sz = minSZ; sz <= maxSZ; sz++)
                for (int sx = minSX; sx <= maxSX; sx++)
                {
                    int x0 = sx * 17, z0 = sz * 17 - fr.originZ, polluted = 0, count = 0;
                    for (int z = z0; z < z0 + 17; z++)
                        for (int x = x0; x < x0 + 17; x++)
                        {
                            if (!snap.InDomain(x, z)) continue;
                            count++;
                            if (CloudPolluted(x, z)) polluted++;
                        }
                    if (count == 0 || polluted < count * 0.35f) continue;
                    int patches = Mathf.CeilToInt(Mathf.Lerp(3f, 6f, Mathf.InverseLerp(10f, 20f, polluted)));
                    chosen.Clear();
                    Rand.PushState(Gen.HashCombineInt(snap.seed, Gen.HashCombineInt(sx, sz)));
                    try
                    {
                        for (int n = 0; n < patches; n++)
                            for (int attempt = 0; attempt < 15; attempt++)
                            {
                                int x = x0 + Rand.Range(0, 17), z = z0 + Rand.Range(0, 17);
                                if (!snap.InDomain(x, z) || !CloudPolluted(x, z)) continue;
                                TerrainDef terrain = snap.InMap(x, z) ? map.terrainGrid.TerrainAt(fr.Cell(x, z)) : snap.TerrainAt(x, z);
                                if (terrain == null || terrain.IsWater) continue;
                                var cell = new IntVec3(x, 0, z);
                                bool accepted = !chosen.Contains(cell);
                                foreach (var other in chosen) if (!other.InHorDistOf(cell, 5f)) { accepted = false; break; }
                                if (!accepted) continue;
                                chosen.Add(cell);
                                if (!snap.InMap(x, z) && x >= c.minX && x <= c.maxX && z >= c.minZ && z <= c.maxZ)
                                    PrintPollutionPatch(cell, terrain.pollutionCloudColor, sx * 17 + n);
                                break;
                            }
                    }
                    finally { Rand.PopState(); }
                }
            printer.Harvest(c.pollutionClouds, baseLayer);
        }

        private bool CloudPolluted(int x, int z) => snap.InMap(x, z) ? fr.Cell(x, z).IsPolluted(map) : snap.pollution[snap.Index(x, z)];

        private void PrintPollutionPatch(IntVec3 cell, Color color, int seed)
        {
            Rand.PushState(seed);
            try
            {
                float scale = Rand.Range(7f, 11f), ox = Rand.Range(-1f, 1f), oz = Rand.Range(-1f, 1f);
                float y = AltitudeLayer.Gas.AltitudeFor() + Rand.Range(-0.01f, 0.01f);
                LayerSubMesh sm = printer.Buffered(pollutionCloudMat);
                int n = sm.verts.Count;
                sm.verts.Add(new Vector3(cell.x - scale + ox, y, cell.z - scale + oz));
                sm.verts.Add(new Vector3(cell.x - scale + ox, y, cell.z + 1 + scale + oz));
                sm.verts.Add(new Vector3(cell.x + 1 + scale + ox, y, cell.z + 1 + scale + oz));
                sm.verts.Add(new Vector3(cell.x + 1 + scale + ox, y, cell.z - scale + oz));
                sm.uvs.Add(new Vector3(0, 0, seed)); sm.uvs.Add(new Vector3(0, 1, seed));
                sm.uvs.Add(new Vector3(1, 1, seed)); sm.uvs.Add(new Vector3(1, 0, seed));
                for (int i = 0; i < 4; i++) sm.colors.Add(color);
                sm.tris.Add(n); sm.tris.Add(n + 1); sm.tris.Add(n + 2);
                sm.tris.Add(n); sm.tris.Add(n + 2); sm.tris.Add(n + 3);
            }
            finally { Rand.PopState(); }
        }


        private struct TKey : IEquatable<TKey>
        {
            public TerrainDef def;
            public ColorDef color;
            public bool foundation;
            public bool polluted;
            public bool Equals(TKey o) => def == o.def && color == o.color && polluted == o.polluted;
        }

        private static readonly Color32 White = new Color32(255, 255, 255, 255);
        private static readonly Color32 Clear = new Color32(255, 255, 255, 0);
        private readonly TKey[] nb = new TKey[8];
        private readonly bool[] nbExterior = new bool[8];
        private readonly List<TKey> fanSet = new List<TKey>();
        private readonly bool[] fanDirs = new bool[8];

        private TKey ExteriorKey(int x, int z)
        {
            int i = snap.Index(x, z);
            if (EffectiveRock(i) != null) return new TKey { def = TerrainDefOf.Underwall };
            return new TKey { def = snap.terrainDefs[snap.terrain[i]], polluted = snap.pollution[i] };
        }

        private TKey MapKey(IntVec3 c, bool asNeighbour)
        {
            int idx = map.cellIndices.CellToIndex(c);
            TerrainGrid tg = map.terrainGrid;
            var k = new TKey { def = tg.TerrainAtIgnoreTemp(idx), color = tg.ColorAt(idx), foundation = tg.FoundationAt(idx) != null, polluted = c.IsPolluted(map) && map.snowGrid.GetDepth(c) < 0.4f && c.GetSandDepth(map) < 0.4f };
            if (asNeighbour)
            {
                Building ed = map.edificeGrid[idx];
                if (ed != null && ed.def.coversFloor) k.def = TerrainDefOf.Underwall;
            }
            return k;
        }

        private Material MatFor(TKey k, bool water, int x = 0, int z = 0)
        {
            if (water && snap.Hydro && k.def.IsRiver) return FlowMat(k.def, x, z) ?? k.def.waterDepthMaterial;
            if (water) return k.def.waterDepthMaterial;
            if (k.def.dontRender) return null;
            if (compat != null && compat.SuppressTerrain(k.def)) return null;
            return map.terrainGrid.GetMaterial(k.def, k.polluted && k.def.graphicPolluted != BaseContent.BadGraphic && !WorldComponent_GravshipController.DisableDrawingPollution, k.color);
        }

        private void PrintGround(ExteriorChunk c, bool ground, bool water)
        {
            float y = AltitudeLayer.Terrain.AltitudeFor();
            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    bool inMap = snap.InMap(x, z);
                    if (inMap && x != 0 && z != 0 && x != snap.sizeX - 1 && z != snap.sizeZ - 1) continue;
                    TKey self;
                    if (inMap)
                    {
                        self = MapKey(fr.Cell(x, z), false);
                        if (self.foundation || (IsAasbLevel && (self.def.dontRender || self.def.defName == "AB_MountainTop"))) continue;
                    }
                    else
                    {
                        self = ExteriorKey(x, z);
                        if (IsAasbLevel && self.def.dontRender) continue;
                        if (ground) EmitTile(printer, MatFor(self, false), x, z, y);
                        if (water) EmitTile(waterPrinter, MatFor(self, true, x, z), x, z, y);
                        if (IsAasbLevel && (levelKinds[snap.Index(x, z)] & LevelLayers.KindMask) == LevelLayers.Ledge) continue;
                    }

                    fanSet.Clear();
                    bool anyExterior = false;
                    for (int k = 0; k < 8; k++)
                    {
                        IntVec3 o = GenAdj.AdjacentCellsAroundBottom[k];
                        int nx = x + o.x, nz = z + o.z;
                        nbExterior[k] = false;
                        if (!snap.InDomain(nx, nz)) { nb[k] = self; continue; }
                        if (snap.InMap(nx, nz))
                        {
                            if (inMap) { nb[k] = MapKey(fr.Cell(nx, nz), true); continue; }
                            nb[k] = MapKey(fr.Cell(nx, nz), true);
                            if (Integrations.Naname) nb[k].def = Blends.Toward(nb[k].def, new IntVec3(-o.x, 0, -o.z));
                        }
                        else
                        {
                            nb[k] = ExteriorKey(nx, nz);
                            nbExterior[k] = true;
                            anyExterior = true;
                        }
                        TKey t = nb[k];
                        if (!t.Equals(self) && t.def.edgeType != TerrainDef.TerrainEdgeType.Hard && !t.foundation && t.def.renderPrecedence >= self.def.renderPrecedence && !fanSet.Contains(t))
                            fanSet.Add(t);
                    }
                    if (inMap && (!anyExterior || (debugSkip & SkipEdgeFans) != 0)) continue;
                    foreach (TKey t in fanSet)
                    {
                        if (ground) EmitFan(printer, MatFor(t, false), t, x, z, inMap);
                        if (water) EmitFan(waterPrinter, MatFor(t, true, x, z), t, x, z, inMap);
                    }
                }
            }
        }

        private static void EmitTile(PrintLayer layer, Material mat, int x, int z, float y)
        {
            if (mat == null) return;
            LayerSubMesh sm = layer.Buffered(mat);
            int n = sm.verts.Count;
            sm.verts.Add(new Vector3(x, y, z));
            sm.verts.Add(new Vector3(x, y, z + 1));
            sm.verts.Add(new Vector3(x + 1, y, z + 1));
            sm.verts.Add(new Vector3(x + 1, y, z));
            sm.colors.Add(White); sm.colors.Add(White); sm.colors.Add(White); sm.colors.Add(White);
            sm.tris.Add(n); sm.tris.Add(n + 1); sm.tris.Add(n + 2);
            sm.tris.Add(n); sm.tris.Add(n + 2); sm.tris.Add(n + 3);
        }

        private void EmitFan(PrintLayer layer, Material mat, TKey t, int x, int z, bool inMap)
        {
            if (mat == null) return;
            LayerSubMesh sm = layer.Buffered(mat);
            int n = sm.verts.Count;
            sm.verts.Add(new Vector3(x + 0.5f, 0f, z));
            sm.verts.Add(new Vector3(x, 0f, z));
            sm.verts.Add(new Vector3(x, 0f, z + 0.5f));
            sm.verts.Add(new Vector3(x, 0f, z + 1));
            sm.verts.Add(new Vector3(x + 0.5f, 0f, z + 1));
            sm.verts.Add(new Vector3(x + 1, 0f, z + 1));
            sm.verts.Add(new Vector3(x + 1, 0f, z + 0.5f));
            sm.verts.Add(new Vector3(x + 1, 0f, z));
            sm.verts.Add(new Vector3(x + 0.5f, 0f, z + 0.5f));
            for (int j = 0; j < 8; j++) fanDirs[j] = false;
            for (int k = 0; k < 8; k++)
            {
                if (!nb[k].Equals(t)) continue;
                if (inMap && !nbExterior[k]) continue;
                if (k % 2 == 0) { fanDirs[(k + 7) % 8] = true; fanDirs[k] = true; fanDirs[(k + 1) % 8] = true; }
                else fanDirs[k] = true;
            }
            for (int j = 0; j < 8; j++) sm.colors.Add(fanDirs[j] ? White : Clear);
            sm.colors.Add(Clear);
            for (int j = 0; j < 8; j++)
            {
                sm.tris.Add(n + j);
                sm.tris.Add(n + (j + 1) % 8);
                sm.tris.Add(n + 8);
            }
        }

        private static readonly Dictionary<Material, Material> tlFloorEdgeMats = new();
        private readonly Material[] tlAround = new Material[8];

        private static Material TlFloorEdgeMat(Material source)
        {
            if (source == null) return null;
            if (!tlFloorEdgeMats.TryGetValue(source, out Material raised))
            {
                raised = new Material(source) { name = source.name + " (BTB TL floor edge)", renderQueue = 2910 };
                tlFloorEdgeMats[source] = raised;
            }
            return raised;
        }

        private static bool TlFadesAtEdge(TerrainDef def) =>
            def != null && def.edgeType != TerrainDef.TerrainEdgeType.Hard && !def.dontRender
            && def.defName != "TL_OpenAir" && def.defName != "TL_Void" && def.defName != "TL_SolidRock";

        private void PrintTrueLevelsFloorEdges(ExteriorChunk c)
        {
            float y = AltitudeLayer.Floor.AltitudeFor();
            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    bool inMap = snap.InMap(x, z);
                    if (inMap)
                    {
                        if (x != 0 && z != 0 && x != snap.sizeX - 1 && z != snap.sizeZ - 1) continue;
                        if (map.terrainGrid.TerrainAt(fr.Cell(x, z))?.defName != "TL_OpenAir") continue;
                    }
                    else if ((levelKinds[snap.Index(x, z)] & LevelLayers.KindMask) != LevelLayers.Open)
                    {
                        continue;
                    }
                    bool any = false;
                    for (int k = 0; k < 8; k++)
                    {
                        tlAround[k] = null;
                        IntVec3 o = GenAdj.AdjacentCellsAroundBottom[k];
                        int nx = x + o.x, nz = z + o.z;
                        if (!snap.InDomain(nx, nz)) continue;
                        bool nbInMap = snap.InMap(nx, nz);
                        if (inMap && nbInMap) continue;
                        TKey key;
                        if (nbInMap)
                        {
                            IntVec3 nc = fr.Cell(nx, nz);
                            int mi = map.cellIndices.CellToIndex(nc);
                            TerrainDef td = map.terrainGrid.TerrainAtIgnoreTemp(mi);
                            if (!TlFadesAtEdge(td)) continue;
                            Building ed = map.edificeGrid[mi];
                            if (ed != null && ed.def.coversFloor) continue;
                            key = MapKey(nc, false);
                        }
                        else
                        {
                            int ni = snap.Index(nx, nz);
                            if (EffectiveRock(ni) != null) continue;
                            key = ExteriorKey(nx, nz);
                            if (!TlFadesAtEdge(key.def)) continue;
                        }
                        Material mat = TlFloorEdgeMat(MatFor(key, false));
                        if (mat == null) continue;
                        tlAround[k] = mat;
                        any = true;
                    }
                    if (!any) continue;
                    for (int k = 0; k < 8; k++)
                    {
                        Material mat = tlAround[k];
                        if (mat == null) continue;
                        bool seen = false;
                        for (int p = 0; p < k; p++)
                            if (tlAround[p] == mat) { seen = true; break; }
                        if (seen) continue;
                        LayerSubMesh sm = printer.GetSubMesh(mat);
                        for (int side = 0; side < 8; side += 2)
                        {
                            bool solid = tlAround[side] == mat;
                            IntVec3 normal = GenAdj.AdjacentCellsAroundBottom[side];
                            Vector3 outDir = new Vector3(normal.x, 0, normal.z);
                            Vector3 tangent = new Vector3(normal.z, 0, -normal.x);
                            Vector3 middle = new Vector3(x + .5f, y, z + .5f);
                            for (int end = -1; end <= 1; end += 2)
                            {
                                bool cap = solid || tlAround[(side + end + 8) & 7] == mat
                                    || tlAround[(side + end * 2 + 8) & 7] == mat;
                                if (!cap) continue;
                                int start = sm.verts.Count;
                                Vector3 corner = outDir + tangent * end;
                                Vector3 left = end < 0 ? corner : outDir;
                                Vector3 right = end < 0 ? outDir : corner;
                                sm.verts.Add(middle + left * .5f);
                                sm.verts.Add(middle + right * .5f);
                                sm.verts.Add(middle + left * .21875f);
                                sm.verts.Add(middle + right * .21875f);
                                sm.colors.Add(solid || end < 0 ? White : Clear);
                                sm.colors.Add(solid || end > 0 ? White : Clear);
                                sm.colors.Add(Clear);
                                sm.colors.Add(Clear);
                                sm.tris.Add(start); sm.tris.Add(start + 1); sm.tris.Add(start + 2);
                                sm.tris.Add(start + 2); sm.tris.Add(start + 1); sm.tris.Add(start + 3);
                            }
                        }
                    }
                }
            }
        }


        private bool Rockish(int x, int z)
        {
            if (!snap.InDomain(x, z)) return true;
            if (snap.InMap(x, z))
            {
                IntVec3 c = fr.Cell(x, z);
                if (map.fogGrid.IsFogged(c)) return true;
                Building ed = c.GetEdifice(map);
                return ed != null && ed.def.building != null && ed.def.building.isNaturalRock;
            }
            int i = snap.Index(x, z);
            return EffectiveRock(i) != null;
        }

        private bool Fogged(int x, int z)
        {
            if (!snap.InDomain(x, z)) return true;
            if (snap.InMap(x, z)) return map.fogGrid.IsFogged(fr.Cell(x, z));
            if (levelKinds != null) return (levelKinds[snap.Index(x, z)] & LevelLayers.FogBit) != 0;
            if (!Rockish(x, z)) return false;
            for (int k = 0; k < 8; k++)
            {
                IntVec3 o = GenAdj.AdjacentCells[k];
                if (!Rockish(x + o.x, z + o.z)) return false;
            }
            return true;
        }

        private readonly bool[] covered = new bool[9];

        private void PrintFog(ExteriorChunk c)
        {
            bool isoLid = isoRim != null && isoRim.ActiveFogLid;
            float y = isoLid ? isoRim.FogAltitude() : AltitudeLayer.FogOfWar.AltitudeFor();
            object palette = Integrations.Fog?.PaletteFor(map);
            bool spill = levelKinds == null && !isoLid && !cavernRoofed;
            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    bool hasRock = EffectiveRock(i) != null || (fr.levelLayout != null && levelKinds != null && (levelKinds[i] & LevelLayers.FogBit) != 0);
                    bool roofedCave = !hasRock && snap.Cavern && !IsOceanCell(i);
                    if (!hasRock && !roofedCave)
                    {
                        if (spill) PrintRoofSpill(x, z);
                        continue;
                    }
                    if ((debugSkip & SkipRainMask) == 0)
                    {
                        LayerSubMesh mk = printer.Buffered(MatBases.IndoorMask);
                        int m0 = mk.verts.Count;
                        mk.verts.Add(new Vector3(x, y, z));
                        mk.verts.Add(new Vector3(x, y, z + 1));
                        mk.verts.Add(new Vector3(x + 1, y, z + 1));
                        mk.verts.Add(new Vector3(x + 1, y, z));
                        mk.colors.Add(White); mk.colors.Add(White); mk.colors.Add(White); mk.colors.Add(White);
                        mk.tris.Add(m0); mk.tris.Add(m0 + 1); mk.tris.Add(m0 + 2);
                        mk.tris.Add(m0); mk.tris.Add(m0 + 2); mk.tris.Add(m0 + 3);
                    }
                    if (!hasRock) continue;
                    if (spill && !Fogged(x, z)) PrintRoofSpill(x, z, true);
                    bool any = false;
                    if (Fogged(x, z))
                    {
                        for (int k = 0; k < 9; k++) covered[k] = true;
                        any = true;
                    }
                    else
                    {
                        for (int k = 0; k < 9; k++) covered[k] = false;
                        if (Fogged(x, z + 1)) { covered[2] = covered[3] = covered[4] = true; }
                        if (Fogged(x, z - 1)) { covered[6] = covered[7] = covered[0] = true; }
                        if (Fogged(x + 1, z)) { covered[4] = covered[5] = covered[6] = true; }
                        if (Fogged(x - 1, z)) { covered[0] = covered[1] = covered[2] = true; }
                        if (Fogged(x - 1, z - 1)) covered[0] = true;
                        if (Fogged(x - 1, z + 1)) covered[2] = true;
                        if (Fogged(x + 1, z + 1)) covered[4] = true;
                        if (Fogged(x + 1, z - 1)) covered[6] = true;
                        for (int k = 0; k < 9; k++) any |= covered[k];
                    }
                    if (!any) continue;
                    LayerSubMesh sm = printer.Buffered(MatBases.FogOfWar);
                    int v0 = sm.verts.Count;
                    AddNineVerts(sm, x, z, y);
                    if (isoLid && (x == -1 || x == snap.sizeX || z == -1 || z == snap.sizeZ))
                    {
                        for (int k = 0; k < 9; k++)
                        {
                            Vector3 v = sm.verts[v0 + k];
                            if (v.x == 0f || v.x == snap.sizeX || v.z == 0f || v.z == snap.sizeZ)
                            {
                                v.y = IsoSeamFogY(v.x, v.z, y);
                                sm.verts[v0 + k] = v;
                            }
                        }
                    }
                    for (int k = 0; k < 9; k++)
                    {
                        Vector3 v = sm.verts[v0 + k];
                        float a = covered[k] ? 255f : 0f;
                        Color32 col = palette == null ? new Color32(255, 255, 255, 255)
                            : (Color32)Integrations.Fog.Sample(palette, Mirror(v.x, snap.sizeX), Mirror(v.z, snap.sizeZ) + fr.originZ);
                        col.a = (byte)a;
                        sm.colors.Add(col);
                    }
                }
            }
        }

        private const int RoofSpill = 5;
        private const float RoofedSkyCover = 100f;

        private int SpillDistance(int x, int z)
        {
            int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0;
            int dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
            return Math.Max(dx, dz);
        }

        private bool RoofedEdge(int x, int z, bool rock = false)
        {
            IntVec3 c = fr.Cell(x, z);
            RoofDef r = map.roofGrid.RoofAt(c);
            if (r == null || !r.isNatural) return false;
            if (rock) return true;
            Building ed = map.edificeGrid[c];
            return ed == null || ed.def.building == null || !ed.def.building.isNaturalRock;
        }

        private float RoofSpillAt(float vx, float vz, bool rock = false)
        {
            float px = Mathf.Clamp(vx, 0f, snap.sizeX), pz = Mathf.Clamp(vz, 0f, snap.sizeZ);
            float d = Mathf.Max(Mathf.Abs(vx - px), Mathf.Abs(vz - pz));
            if (d >= RoofSpill) return 0f;
            int roofed = 0, n = 0;
            for (int k = 0; k < 4; k++)
            {
                int cx = Mathf.FloorToInt(px - 0.01f + (k & 1) * 0.02f), cz = Mathf.FloorToInt(pz - 0.01f + (k >> 1) * 0.02f);
                if (!snap.InMap(cx, cz)) continue;
                n++;
                if (RoofedEdge(cx, cz, rock)) roofed++;
            }
            if (roofed == 0) return 0f;
            float t = 1f - d / RoofSpill;
            return (float)roofed / n * t * t * (3f - 2f * t);
        }

        private void PrintRoofSpill(int x, int z, bool rock = false)
        {
            if (SpillDistance(x, z) > RoofSpill) return;
            int ex = Mathf.Clamp(x, 0, snap.sizeX - 1), ez = Mathf.Clamp(z, 0, snap.sizeZ - 1);
            bool near = false;
            for (int k = -1; k <= 1 && !near; k++)
            {
                int ax = Mathf.Clamp(ex + (z < 0 || z >= snap.sizeZ ? k : 0), 0, snap.sizeX - 1);
                int az = Mathf.Clamp(ez + (x < 0 || x >= snap.sizeX ? k : 0), 0, snap.sizeZ - 1);
                near = RoofedEdge(ax, az, rock);
            }
            if (!near) return;
            LayerSubMesh sm = printer.Buffered(MatBases.LightOverlay);
            sm.renderLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : GravshipExcludeLayer;
            int v0 = sm.verts.Count;
            AddNineVerts(sm, x, z, AltitudeLayer.LightingOverlay.AltitudeFor());
            for (int k = 0; k < 9; k++)
            {
                Vector3 v = sm.verts[v0 + k];
                sm.colors.Add(new Color32(0, 0, 0, (byte)Mathf.RoundToInt(RoofedSkyCover * RoofSpillAt(v.x, v.z, rock))));
            }
        }

        private float IsoSeamFogY(float vx, float vz, float highY)
        {
            float maxTop = 0f;
            bool anyFog = false;
            SampleIsoSeam(vx - 0.02f, vz - 0.02f, ref maxTop, ref anyFog);
            SampleIsoSeam(vx + 0.02f, vz - 0.02f, ref maxTop, ref anyFog);
            SampleIsoSeam(vx - 0.02f, vz + 0.02f, ref maxTop, ref anyFog);
            SampleIsoSeam(vx + 0.02f, vz + 0.02f, ref maxTop, ref anyFog);
            return anyFog ? isoRim.FogAltitudeFor(maxTop) : highY;
        }

        private void SampleIsoSeam(float px, float pz, ref float maxTop, ref bool anyFog)
        {
            int cx = Mathf.FloorToInt(px), cz = Mathf.FloorToInt(pz);
            if (!snap.InMap(cx, cz)) return;
            IntVec3 cell = fr.Cell(cx, cz);
            float t = isoRim.MapCellTop(cell);
            if (t > maxTop) maxTop = t;
            if (map.fogGrid.IsFogged(cell)) anyFog = true;
        }

        private static float Mirror(float v, float size)
        {
            if (v < 0f) v = -v;
            else if (v > size) v = 2f * size - v;
            return Mathf.Clamp(v, 0f, size);
        }

        private static void AddNineVerts(LayerSubMesh sm, int i, int j, float y)
        {
            int start = sm.verts.Count;
            for (int corner = 0; corner < 4; corner++)
            {
                int next = (corner + 1) & 3;
                var a = CellCorner(i, j, y, corner);
                var b = CellCorner(i, j, y, next);
                sm.verts.Add(a);
                sm.verts.Add((a + b) * .5f);
                int tip = 2 * corner;
                int before = start + ((tip + 7) & 7);
                int after = start + tip + 1;
                sm.tris.Add(before); sm.tris.Add(start + tip); sm.tris.Add(after);
                sm.tris.Add(before); sm.tris.Add(after); sm.tris.Add(start + 8);
            }
            sm.verts.Add(new Vector3(i + .5f, y, j + .5f));
        }

        private static Vector3 CellCorner(int x, int z, float y, int corner) =>
            new Vector3(x + (corner >> 1), y, z + ((corner ^ (corner >> 1)) & 1));


        private bool CastsEdgeShadow(int x, int z, bool exteriorOnly)
        {
            if (!snap.InDomain(x, z)) return false;
            if (snap.InMap(x, z))
            {
                if (exteriorOnly) return false;
                Building ed = map.edificeGrid[fr.Index(map, x, z)];
                return ed != null && ed.def.castEdgeShadows;
            }
            int i = snap.Index(x, z);
            ThingDef r = EffectiveRock(i);
            if (r == null && structures != null && structures.TryGetValue(i, out ThingDef st)) return st.castEdgeShadows;
            return r != null ? r.castEdgeShadows : snap.RuinAt(i)?.castEdgeShadows == true;
        }

        private static readonly Color32 Shadowed = new Color32(195, 195, 195, 255);
        private static readonly Color32 Lit = new Color32(255, 255, 255, 255);

        private void PrintEdgeShadows(ExteriorChunk c)
        {
            if (!DebugViewSettings.drawShadows || map.Biome?.disableShadows == true) return;
            float y = AltitudeLayer.Shadows.AltitudeFor();
            for (int i = c.minX; i <= c.maxX; i++)
            {
                for (int j = c.minZ; j <= c.maxZ; j++)
                {
                    bool inMap = snap.InMap(i, j);
                    if (inMap && i != 0 && j != 0 && i != snap.sizeX - 1 && j != snap.sizeZ - 1) continue;
                    if (inMap)
                    {
                        int ci = fr.Index(map, i, j);
                        Building ed = map.edificeGrid[ci];
                        if (ed != null && ed.def.castEdgeShadows) continue;
                        if (map.fogGrid.IsFogged(ci)) continue;
                    }
                    LayerSubMesh sm = printer.Buffered(MatBases.EdgeShadow);
                    if (IsAasbLevel)
                    {
                        if (!inMap && (levelKinds[snap.Index(i, j)] & LevelLayers.KindMask) == LevelLayers.Open)
                        {
                            EmitAasbDropShadow(sm, i, j, y, exteriorOnly: false);
                            continue;
                        }
                        if (inMap && AasbCellKind(i, j) == LevelLayers.Open)
                        {
                            EmitAasbDropShadow(sm, i, j, y, exteriorOnly: true);
                            continue;
                        }
                    }
                    if (!inMap && CastsEdgeShadow(i, j, false))
                    {
                        Footprint(sm, new Vector3(i + .5f, y, j + .5f), .5f, .5f, Shadowed);
                        continue;
                    }
                    int sides = 0;
                    if (CastsEdgeShadow(i - 1, j, inMap)) sides |= 1;
                    if (CastsEdgeShadow(i, j + 1, inMap)) sides |= 2;
                    if (CastsEdgeShadow(i + 1, j, inMap)) sides |= 4;
                    if (CastsEdgeShadow(i, j - 1, inMap)) sides |= 8;
                    PrintContactShadow(sm, i, j, y, sides, inMap);
                }
            }
        }

        private void PrintContactShadow(LayerSubMesh sm, int x, int z, float y, int sides, bool border)
        {
            const float reach = .45f;
            for (int side = 0; side < 4; side++)
            {
                bool previous = (sides & (1 << ((side + 3) & 3))) != 0;
                int next = (side + 1) & 3;
                Vector3 p = CellCorner(x, z, y, side);
                Vector3 q = CellCorner(x, z, y, next);
                int start = sm.verts.Count;
                if ((sides & (1 << side)) == 0)
                {
                    if (previous || !CastsEdgeShadow(2 * (int)p.x - x - 1, 2 * (int)p.z - z - 1, border)) continue;
                    sm.verts.Add(p);
                    sm.verts.Add(p + (q - p) * reach);
                    sm.verts.Add(p + (CellCorner(x, z, y, (side + 3) & 3) - p) * reach);
                    sm.colors.Add(Shadowed); sm.colors.Add(Lit); sm.colors.Add(Lit);
                    sm.tris.Add(start); sm.tris.Add(start + 1); sm.tris.Add(start + 2);
                    continue;
                }
                Vector3 along = (q - p) * reach;
                Vector3 inward = new Vector3(along.z, 0, -along.x);
                sm.verts.Add(p); sm.verts.Add(q);
                sm.verts.Add(p + inward + (previous ? along : Vector3.zero));
                sm.verts.Add(q + inward - ((sides & (1 << next)) != 0 ? along : Vector3.zero));
                sm.colors.Add(Shadowed); sm.colors.Add(Shadowed); sm.colors.Add(Lit); sm.colors.Add(Lit);
                sm.tris.Add(start); sm.tris.Add(start + 1); sm.tris.Add(start + 2);
                sm.tris.Add(start + 2); sm.tris.Add(start + 1); sm.tris.Add(start + 3);
            }
        }


        private int[] coverageIndices;
        private byte[] coverageCorners;
        private void PrintCoverageMesh(ExteriorChunk c, Material mat, bool ice)
        {
            int width = c.maxX - c.minX + 1, height = c.maxZ - c.minZ + 1;
            int pitch = width + 1, stride = width * 2 + 1;
            int count = stride * (height * 2 + 1), corners = pitch * (height + 1);
            if (coverageIndices == null || coverageIndices.Length < count) coverageIndices = new int[count];
            if (coverageCorners == null || coverageCorners.Length < corners) coverageCorners = new byte[corners];
            Array.Clear(coverageCorners, 0, corners);
            Array.Fill(coverageIndices, -1, 0, count);
            for (int z = 0; z < height; ++z)
            for (int x = 0; x < width; ++x)
            {
                if (!CoverageCell(c.minX + x, c.minZ + z, ice)) continue;
                int k = z * pitch + x;
                coverageCorners[k] |= 8;
                coverageCorners[k+1] |= 4;
                coverageCorners[k+pitch] |= 2;
                coverageCorners[k+pitch+1] |= 1;
            }

            var mesh = printer.Buffered(mat);
            float altitude = AltitudeLayer.Terrain.AltitudeFor();
            int At(int u, int v)
            {
                ref int slot = ref coverageIndices[v * stride + u];
                if (slot < 0)
                {
                    slot = mesh.verts.Count;
                    mesh.verts.Add(new Vector3(c.minX + u * .5f, altitude, c.minZ + v * .5f));
                    mesh.colors.Add(White);
                }
                return slot;
            }
            void Patch(int left, int bottom, int right, int top)
            {
                int sw = At(left,bottom), nw = At(left,top), ne = At(right,top), se = At(right,bottom);
                mesh.tris.Add(sw); mesh.tris.Add(nw); mesh.tris.Add(ne);
                mesh.tris.Add(ne); mesh.tris.Add(se); mesh.tris.Add(sw);
            }
            for (int z = 0; z <= height; ++z)
            for (int x = 0; x <= width; ++x)
            {
                int mask = coverageCorners[z * pitch + x];
                if (mask == 0) continue;
                int u = 2 * x, v = 2 * z;
                if (mask == 15) Patch(u-1,v-1,u+1,v+1);
                else
                {
                    if ((mask & 1) != 0) Patch(u-1,v-1,u,v);
                    if ((mask & 2) != 0) Patch(u,v-1,u+1,v);
                    if ((mask & 4) != 0) Patch(u-1,v,u,v+1);
                    if ((mask & 8) != 0) Patch(u,v,u+1,v+1);
                }
            }
        }

        private bool CoverageCell(int x, int z, bool ice)
        {
            if (!snap.IsExterior(x, z)) return false;
            int i = snap.Index(x, z);
            if (!ice) return EffectiveRock(i) == null;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (!snap.InDomain(nx, nz)) continue;
                    if (snap.InMap(nx, nz)) continue;
                    TerrainDef t = snap.terrainDefs[snap.terrain[snap.Index(nx, nz)]];
                    if (t.IsWater && t.canFreeze) return true;
                }
            }
            return false;
        }


        private static class RockCorners
        {
            private static readonly Type GraphicType = typeof(Graphic_LinkedCornerFiller);
            internal static readonly float Radius = (float)AccessTools.Field(GraphicType, "CoverOffsetDist").GetValue(null);
            internal static readonly Vector2[] UV = (Vector2[])AccessTools.Field(GraphicType, "CornerFillUVs").GetValue(null);
        }

        private sealed class WallTile
        {
            public Material material;
            public Vector2[] uvs, corner = RockCorners.UV;
        }

        private readonly Dictionary<(Material, int), WallTile> wallTiles = new();

        private WallTile LinkedTile(Material root, int links)
        {
            if (wallTiles.TryGetValue((root, links), out WallTile tile)) return tile;
            Material sub = MaterialAtlasPool.SubMaterialFromAtlas(root, (LinkDirections)links);
            tile = new WallTile { material = sub };
            if ((root.shader == ShaderDatabase.Cutout || root.shader == ShaderDatabase.CutoutComplex) &&
                root.shader.passCount == 1 && root.mainTextureOffset.Equals(Vector2.zero) && root.mainTextureScale.Equals(Vector2.one))
            {
                Vector2 origin = sub.mainTextureOffset, scale = sub.mainTextureScale;
                tile.material = root;
                tile.uvs = new Vector2[4];
                Printer_Plane.GetUVs(new Rect(origin, scale), out tile.uvs[0], out tile.uvs[1], out tile.uvs[2], out tile.uvs[3], false);
                Vector2 corner = origin + Vector2.Scale(scale, RockCorners.UV[0]);
                tile.corner = new[] { corner, corner, corner, corner };
            }
            wallTiles.Add((root, links), tile);
            return tile;
        }

        private bool RockLinks(int x, int z, ThingDef def)
        {
            if (!snap.InDomain(x, z)) return true;
            if (snap.InMap(x, z))
            {
                IntVec3 c = fr.Cell(x, z);
                if ((map.linkGrid.LinkFlagsAt(c) & def.graphicData.linkFlags) != 0) return true;
                return fogVeil != null && map.fogGrid.IsFogged(c);
            }
            int i = snap.Index(x, z);
            ThingDef r = EffectiveRock(i);
            if (r != null && (r.graphicData.linkFlags & def.graphicData.linkFlags) != 0) return true;
            ThingDef w = snap.RuinAt(i);
            return w != null && (w.graphicData.linkFlags & def.graphicData.linkFlags) != 0;
        }

        private void PrintRocks(ExteriorChunk c)
        {
            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    ThingDef def = EffectiveRock(i);
                    Graphic graphic = def == null ? null : BaseGraphic(def);
                    if (graphic == null) continue;
                    if ((debugSkip & SkipFog) == 0 && Fogged(x, z)) continue;
                    var center = new Vector3(x + 0.5f, def.Altitude, z + 0.5f);
                    if (!(graphic is Graphic_Linked linked))
                    {
                        PrintResolvedRock(graphic, def, x, z, center);
                        continue;
                    }
                    int bits = 0, bit = 1;
                    for (int k = 0; k < 4; k++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[k];
                        if (RockLinks(x + o.x, z + o.z, def)) bits += bit;
                        bit *= 2;
                    }
                    WallTile tile = LinkedTile(linked.SubGraphic.MatSingle, bits);
                    Printer_Plane.PrintPlane(printer, center, Vector2.one, tile.material, uvs: tile.uvs);
                    if (!(linked is Graphic_LinkedCornerFiller)) continue;
                    bool w = RockLinks(x - 1, z, def), e = RockLinks(x + 1, z, def), s = RockLinks(x, z - 1, def), n = RockLinks(x, z + 1, def);
                    for (int k = 0; k < 4; k++)
                    {
                        IntVec3 o = GenAdj.DiagonalDirectionsAround[k];
                        if (!RockLinks(x + o.x, z + o.z, def)) continue;
                        if (k == 0 && !(w && s)) continue;
                        if (k == 1 && !(w && n)) continue;
                        if (k == 2 && !(e && n)) continue;
                        if (k == 3 && !(e && s)) continue;
                        Vector3 cc = center + o.ToVector3().normalized * RockCorners.Radius + Altitudes.AltIncVect + new Vector3(0f, 0f, 0.09f);
                        var size = new Vector2(0.5f, 0.5f);
                        float top = cc.z + 0.25f, limit = z + 1;
                        if (o.z > 0 && top > limit && snap.InMap(x + o.x, z + o.z))
                        {
                            size.y = 0.5f - (top - limit);
                            cc.z = limit - size.y * 0.5f;
                        }
                        Printer_Plane.PrintPlane(printer, cc, size, tile.material, uvs: tile.corner);
                    }
                }
            }
        }

        private void PrintResolvedRock(Graphic g, ThingDef def, int x, int z, Vector3 center)
        {
            if (g is Graphic_Random random && random.SubGraphicsCount > 0)
                g = random.SubGraphicAtIndex(RockVariant(def, x, z, random.SubGraphicsCount));
            Material mat = g.MatSingle;
            if (mat == null) return;
            Vector2 size = g.drawSize;
            center += g.DrawOffset(Rot4.North);
            if (size.x <= 1.0001f && size.y <= 1.0001f) { Printer_Plane.PrintPlane(printer, center, size, mat); return; }
            if (!fr.banded) { Printer_Plane.PrintPlane(printer, center, size, mat); return; }
            float x0 = center.x - size.x * 0.5f, x1 = center.x + size.x * 0.5f;
            float z0 = center.z - size.y * 0.5f, z1 = center.z + size.y * 0.5f;
            float mx1 = snap.sizeX, mz1 = snap.sizeZ;
            if (x1 <= 0f || x0 >= mx1 || z1 <= 0f || z0 >= mz1) { Printer_Plane.PrintPlane(printer, center, size, mat); return; }
            if (z0 < 0f) PrintRockPart(mat, center.y, x0, x1, z0, Mathf.Min(z1, 0f), x0, x1, z0, z1);
            if (z1 > mz1) PrintRockPart(mat, center.y, x0, x1, Mathf.Max(z0, mz1), z1, x0, x1, z0, z1);
            float bz0 = Mathf.Max(z0, 0f), bz1 = Mathf.Min(z1, mz1);
            if (bz1 > bz0)
            {
                if (x0 < 0f) PrintRockPart(mat, center.y, x0, Mathf.Min(x1, 0f), bz0, bz1, x0, x1, z0, z1);
                if (x1 > mx1) PrintRockPart(mat, center.y, Mathf.Max(x0, mx1), x1, bz0, bz1, x0, x1, z0, z1);
            }
        }

        private void PrintRockPart(Material mat, float y, float px0, float px1, float pz0, float pz1, float x0, float x1, float z0, float z1)
        {
            if (px1 - px0 < 0.001f || pz1 - pz0 < 0.001f) return;
            var uv = new Rect((px0 - x0) / (x1 - x0), (pz0 - z0) / (z1 - z0), (px1 - px0) / (x1 - x0), (pz1 - pz0) / (z1 - z0));
            var uvs = new Vector2[4];
            Printer_Plane.GetUVs(uv, out uvs[0], out uvs[1], out uvs[2], out uvs[3], false);
            float fz0 = (pz0 - z0) / (z1 - z0), fz1 = (pz1 - z0) / (z1 - z0);
            Printer_Plane.PrintPlane(printer, new Vector3((px0 + px1) * 0.5f, y + 0.01f * fz0, (pz0 + pz1) * 0.5f), new Vector2(px1 - px0, pz1 - pz0), mat,
                uvs: uvs, topVerticesAltitudeBias: 0.01f * (fz1 - fz0));
        }

        internal static int RockVariant(ThingDef def, int x, int z, int count)
        {
            uint h = (uint)Gen.HashCombineInt(Gen.HashCombineInt(def.shortHash, x * 73856093), z * 19349663);
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12;
            return (int)(h % (uint)count);
        }


        private Material[] ruinMats;

        private Material RuinMat(int k)
        {
            ruinMats ??= new Material[snap.ruinWalls.Count];
            if (ruinMats[k] != null) return ruinMats[k];
            ThingDef def = snap.ruinDefs[k], stuff = snap.ruinStuff[k];
            if (!(def?.graphicData?.Graphic is Graphic_Linked g)) return null;
            Color col = stuff != null ? def.GetColorForStuff(stuff) : def.graphicData.color;
            Graphic colored = g;
            if (!def.graphicData.ignoreThingDrawColor && !(col.IndistinguishableFrom(g.Color) && def.graphicData.colorTwo.IndistinguishableFrom(g.ColorTwo)))
                colored = g.GetColoredVersion(g.Shader, col, def.graphicData.colorTwo);
            Graphic sub = ((Graphic_Linked)colored).SubGraphic;
            return ruinMats[k] = sub is Graphic_Appearances ga ? ga.SubGraphicFor(stuff).MatSingle : sub.MatSingle;
        }

        private bool RuinLinks(int x, int z, LinkFlags flags)
        {
            if (!snap.InDomain(x, z)) return (flags & LinkFlags.MapEdge) != 0;
            if (snap.InMap(x, z)) return (map.linkGrid.LinkFlagsAt(fr.Cell(x, z)) & flags) != 0;
            int i = snap.Index(x, z);
            ThingDef r = EffectiveRock(i) ?? snap.RuinAt(i);
            return r?.graphicData != null && (r.graphicData.linkFlags & flags) != 0;
        }

        private bool IsWallOrRockSolid(int x, int z)
        {
            if (!snap.InDomain(x, z)) return false;
            if (snap.InMap(x, z))
            {
                Building ed = map.edificeGrid[fr.Index(map, x, z)];
                return ed != null && (ed.def.fillPercent >= 0.99f || (ed.def.building != null && ed.def.building.isNaturalRock));
            }
            int i = snap.Index(x, z);
            return EffectiveRock(i) != null || snap.RuinAt(i) != null;
        }

        private void PrintRuins(ExteriorChunk c)
        {
            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    int k = snap.ruin[i];
                    if (k == 0 || EffectiveRock(i) != null) continue;
                    ThingDef def = snap.ruinDefs[k - 1];
                    if (def == null) continue;
                    Material baseMat = RuinMat(k - 1);
                    if (baseMat == null) continue;
                    LinkFlags flags = def.graphicData.linkFlags;
                    var center = new Vector3(x + 0.5f, def.Altitude, z + 0.5f);
                    int bits = 0, bit = 1;
                    for (int d = 0; d < 4; d++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[d];
                        if (RuinLinks(x + o.x, z + o.z, flags)) bits += bit;
                        bit *= 2;
                    }
                    WallTile tile = LinkedTile(baseMat, bits);
                    Printer_Plane.PrintPlane(printer, center, Vector2.one, tile.material, uvs: tile.uvs);
                    if (!(def.graphicData.Graphic is Graphic_LinkedCornerFiller)) continue;
                    bool w = RuinLinks(x - 1, z, flags), e = RuinLinks(x + 1, z, flags), s = RuinLinks(x, z - 1, flags), n = RuinLinks(x, z + 1, flags);
                    for (int d = 0; d < 4; d++)
                    {
                        IntVec3 o = GenAdj.DiagonalDirectionsAround[d];
                        if (!RuinLinks(x + o.x, z + o.z, flags)) continue;
                        if (d == 0 && !(w && s)) continue;
                        if (d == 1 && !(w && n)) continue;
                        if (d == 2 && !(e && n)) continue;
                        if (d == 3 && !(e && s)) continue;
                        Vector3 cc = center + o.ToVector3().normalized * RockCorners.Radius + Altitudes.AltIncVect + new Vector3(0f, 0f, 0.09f);
                        var size = new Vector2(0.5f, 0.5f);
                        float top = cc.z + 0.25f, limit = z + 1;
                        if (o.z > 0 && top > limit && snap.InMap(x + o.x, z + o.z))
                        {
                            size.y = 0.5f - (top - limit);
                            cc.z = limit - size.y * 0.5f;
                        }
                        Printer_Plane.PrintPlane(printer, cc, size, tile.material, uvs: tile.corner);
                    }
                }
            }
        }


        private readonly Color32[] windColors = new Color32[4];
        private readonly Color32[] vColors = new Color32[4];
        private readonly int[] posIdx = new int[25];

        private readonly List<int> vertMarks = new List<int>();

        private void PrintDecos(float scale, List<int> indices, int[] counts = null)
        {
            if (indices == null) return;
            for (int k = 0; k < indices.Count; k++)
            {
                Deco d = snap.decos[indices[k]];
                ThingDef def = snap.thingDefs[d.def];
                if (def == null || def.graphicData == null || DecoVeiled(d, def)) continue;
                try
                {
                    if (scale < 1f) MarkVerts();
                    if (def.plant != null) { if (Hidden(d, def)) continue; PrintPlant(d, def, leafless[d.def]); }
                    else PrintStone(d, def);
                    if (scale < 1f) ShrinkSinceMark(DecoCenter(d, def), scale);
                    if (counts != null) counts[DecoKind.Of(def)]++;
                }
                catch (Exception e)
                {
                    ReportDecoFailure(d, def, e);
                }
            }
        }

        private static HashSet<string> reportedDecoDefs;

        private void ReportDecoFailure(Deco d, ThingDef def, Exception e)
        {
            BtbStats.decoFailures++;
            reportedDecoDefs ??= new HashSet<string>();
            if (reportedDecoDefs.Count >= 3 || !reportedDecoDefs.Add(def.defName)) return;
            string detail;
            try
            {
                if (def.plant != null)
                {
                    PlantProperties pp = def.plant;
                    bool harvestable = pp.Harvestable && d.growth > pp.harvestMinGrowth;
                    bool lf = leafless[d.def];
                    bool snowy = IsSnowy(d);
                    Graphic g = PickGraphic(def, harvestable, lf);
                    Graphic sg = snowy ? PickSnowGraphic(def, harvestable, lf) : null;
                    detail = $"growth {d.growth:F2}, harvestable {harvestable}, leafless {lf}, snowy {snowy}, variant {d.variant}, " +
                             $"graphic {Describe(g)}, snow graphic {Describe(sg)}";
                }
                else detail = $"variant {d.variant}, graphic {Describe(def.graphic)}";
            }
            catch (Exception e2) { detail = "details unavailable: " + e2.Message; }
            BtbLog.Warning($"Could not draw an exterior {def.defName} at ({d.x:F1}, {d.z:F1}); skipping this instance. {detail}\n{e}{(reportedDecoDefs.Count == 3 ? " Further decoration failures suppressed." : "")}");
        }

        private static string Describe(Graphic g)
        {
            if (g == null) return "none";
            string s = $"{g.GetType().Name} '{g.path}'";
            if (g is Graphic_Random gr) s += $" ({gr.SubGraphicsCount} variants)";
            return s;
        }

        private readonly List<int> shadowMarks = new List<int>();

        private void MarkVerts()
        {
            Mark(printer, vertMarks);
            if (shadowsOn) Mark(shadowPrinter, shadowMarks);
        }

        private static void Mark(PrintLayer layer, List<int> marks)
        {
            marks.Clear();
            for (int i = 0; i < layer.subMeshes.Count; i++) marks.Add(layer.subMeshes[i].verts.Count);
        }

        private void ShrinkSinceMark(Vector3 centre, float s)
        {
            Shrink(printer, vertMarks, centre, s);
            if (shadowsOn) Shrink(shadowPrinter, shadowMarks, centre, s);
        }

        private static void Shrink(PrintLayer layer, List<int> marks, Vector3 centre, float s)
        {
            for (int i = 0; i < layer.subMeshes.Count; i++)
            {
                List<Vector3> v = layer.subMeshes[i].verts;
                for (int j = i < marks.Count ? marks[i] : 0; j < v.Count; j++)
                {
                    Vector3 p = v[j];
                    v[j] = new Vector3(centre.x + (p.x - centre.x) * s, p.y, centre.z + (p.z - centre.z) * s);
                }
            }
        }

        private static Vector3 DecoCenter(Deco d, ThingDef def) =>
            def.plant != null ? new Vector3(Mathf.Floor(d.x) + 0.5f, 0f, Mathf.Floor(d.z) + 0.5f) : new Vector3(d.x, 0f, d.z);

        private static Graphic BaseGraphic(ThingDef def) => def.graphicData?.Graphic ?? def.graphic;

        private static Graphic PickGraphic(ThingDef def, bool harvestable, bool leaflessNow)
        {
            PlantProperties p = def.plant;
            if (p.leaflessImmatureGraphic != null && leaflessNow && !harvestable) return p.leaflessImmatureGraphic;
            if (p.leaflessGraphic != null && leaflessNow) return p.leaflessGraphic;
            if (p.immatureGraphic != null && !harvestable) return p.immatureGraphic;
            return BaseGraphic(def);
        }

        private static Graphic PickSnowGraphic(ThingDef def, bool harvestable, bool leaflessNow)
        {
            PlantProperties p = def.plant;
            if (p.immatureSnowOverlayGraphic != null && !harvestable) return p.immatureSnowOverlayGraphic;
            if (p.leaflessSnowOverlayGraphic != null && leaflessNow) return p.leaflessSnowOverlayGraphic;
            return p.snowOverlayGraphic;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void PrintPlant(Deco d, ThingDef def, bool leaflessNow, bool emitShadow = true)
        {
            PlantProperties pp = def.plant;
            int cellX = Mathf.FloorToInt(d.x), cellZ = Mathf.FloorToInt(d.z);
            float growth = d.growth;
            bool harvestable = pp.Harvestable && growth > pp.harvestMinGrowth;
            bool snowy = IsSnowy(d);
            Graphic g = PickGraphic(def, harvestable, leaflessNow);
            if (g == null) return;
            Vector3 trueCenter = new Vector3(cellX + 0.5f, def.Altitude, cellZ + 0.5f);
            bool isRealtime = realtimePlantSize != null && realtimePlantSize[d.def].x > 0f;
            Graphic sg = snowy && !isRealtime ? PickSnowGraphic(def, harvestable, leaflessNow) : null;
            if (snowMode != null && !isRealtime)
            {
                byte sb = cov.SnowAt(cellX, cellZ);
                byte mode = snowMode[d.def];
                if (mode == 1) sg = vanOverLut[sb] ? PickSnowGraphic(def, harvestable, leaflessNow) : null;
                else if (mode == 2 || mode == 3)
                {
                    bool on = mode == 3 ? wrStageLut[sb] != 0 : wrOverLut[sb];
                    Graphic wg = on && !(g is Graphic_StackCount)
                        ? WrSnow.PlantGraphic(g, mode == 3, mode == 3 ? wrStageLut[sb] - 1 : 1, (int)((uint)(d.seed * 7919) % 3u))
                        : null;
                    if (wg != null) { g = wg; sg = null; }
                }
            }
            if (isoRim != null && isoRim.TryPrintPlant3D(printer, d, def, harvestable, leaflessNow, snowy, g, sg, isRealtime, trueCenter, windColors, posIdx))
            {
                if (emitShadow && !isoRim.SunShadowsReplaceGround && (debugSkip & SkipDecoShadows) == 0)
                {
                    ShadowData sd3 = isRealtime ? g.data?.shadowData : def.graphicData.shadowData;
                    if (sd3 != null)
                    {
                        float sf = isRealtime ? 1f : pp.visualSizeRange.LerpThroughRange(growth);
                        Vector3 sc = (isRealtime ? trueCenter + g.DrawOffset(Rot4.North) : trueCenter) + sd3.offset * sf;
                        if (!isRealtime) sc.y -= 0.03658537f;
                        PrintShadow(sc, sd3.volume * sf);
                    }
                }
                return;
            }
            if (isRealtime)
            {
                PrintRealtimePlant(d, def, g, trueCenter, emitShadow);
                return;
            }

            Rand.PushState(d.seed * 7919 + cellX * 31 + cellZ);
            try
            {
                int meshes = Mathf.Max(1, Mathf.CeilToInt(growth * pp.maxMeshCount));
                float sizeF = pp.visualSizeRange.LerpThroughRange(growth);
                float size = def.graphicData.drawSize.x * sizeF;
                int side = pp.maxMeshCount switch { 4 => 2, 9 => 3, 16 => 4, 25 => 5, _ => 1 };
                int slots = side * side;
                for (int i = 0; i < slots; i++) posIdx[i] = i;
                for (int i = slots - 1; i > 0; i--)
                {
                    int j = Rand.Range(0, i + 1);
                    (posIdx[i], posIdx[j]) = (posIdx[j], posIdx[i]);
                }
                bool clampedZ = false;
                byte wind = (byte)Mathf.Min(255f * pp.topWindExposure, 255f);
                for (int m = 0; m < Mathf.Min(meshes, slots); m++)
                {
                    Vector3 pos;
                    if (pp.maxMeshCount == 1)
                    {
                        pos = trueCenter + Gen.RandomHorizontalVector(0.05f);
                        if (pos.z - sizeF / 2f < cellZ)
                        {
                            pos.z = cellZ + sizeF / 2f;
                            clampedZ = true;
                        }
                    }
                    else
                    {
                        float step = 1f / side;
                        int pi = posIdx[m];
                        pos = new Vector3(cellX + 0.5f * step + (pi / side) * step, def.Altitude, cellZ + 0.5f * step + (pi % side) * step);
                        pos += Gen.RandomHorizontalVector(step * 0.3f);
                    }
                    bool flip = m == 0 ? d.Flip : Rand.Bool;
                    Material mat = g.MatSingle;
                    Material snowMatPlant = sg?.MatSingle;
                    if (g is Graphic_Random gr)
                    {
                        if (gr.SubGraphicsCount == 0) continue;
                        int idx = m == 0 ? d.variant % gr.SubGraphicsCount : Rand.Range(0, gr.SubGraphicsCount);
                        mat = gr.SubGraphicAtIndex(idx).MatSingle;
                        if (sg is Graphic_Random sgr) snowMatPlant = sgr.SubGraphicAtIndex(idx % sgr.SubGraphicsCount).MatSingle;
                    }
                    Graphic.TryGetTextureAtlasReplacementInfo(mat, def.category.ToAtlasGroup(), flip, false, out mat, out Vector2[] uvs, out _);
                    for (int v = 0; v < 4; v++) windColors[v] = new Color32(255, 255, 255, 255);
                    windColors[1].a = windColors[2].a = wind;
                    windColors[0].a = windColors[3].a = 0;
                    var sz = new Vector2(size, size);
                    Printer_Plane.PrintPlane(printer, pos, sz, mat, 0f, flip, uvs, windColors, 0.1f, d.seed % 1024);
                    if (snowMatPlant != null)
                    {
                        Graphic.TryGetTextureAtlasReplacementInfo(snowMatPlant, def.category.ToAtlasGroup(), flip, false, out snowMatPlant, out uvs, out _);
                        Printer_Plane.PrintPlane(printer, pos.WithYOffset(0.0003658537f), sz, snowMatPlant, 0f, flip, uvs, windColors, 0.1f, d.seed % 1024);
                    }
                }
                ShadowData sd = def.graphicData.shadowData;
                if (emitShadow && sd != null && (debugSkip & SkipDecoShadows) == 0)
                {
                    Vector3 center = trueCenter + sd.offset * sizeF;
                    if (clampedZ) center.z = cellZ + 0.5f + sd.offset.z;
                    center.y -= 0.03658537f;
                    PrintShadow(center, sd.volume * sizeF);
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        private void PrintPlantShadowOnly(Deco d, ThingDef def, bool leaflessNow)
        {
            PlantProperties pp = def.plant;
            int cellX = Mathf.FloorToInt(d.x), cellZ = Mathf.FloorToInt(d.z);
            float growth = d.growth;
            bool harvestable = pp.Harvestable && growth > pp.harvestMinGrowth;
            Vector3 trueCenter = new Vector3(cellX + 0.5f, def.Altitude, cellZ + 0.5f);
            bool isRealtime = realtimePlantSize != null && realtimePlantSize[d.def].x > 0f;
            if (isRealtime)
            {
                Graphic g = PickGraphic(def, harvestable, leaflessNow);
                if (g == null) return;
                Graphic sub = g;
                if (g is Graphic_StackCount gsc) sub = gsc.SubGraphicForStackCount(1, def);
                else if (g is Graphic_Random gr)
                {
                    if (gr.SubGraphicsCount == 0) return;
                    sub = gr.SubGraphicAtIndex(d.variant % gr.SubGraphicsCount);
                }
                ShadowData sdRt = g.data?.shadowData;
                if (sdRt == null) return;
                Vector3 pos = trueCenter + g.DrawOffset(Rot4.North);
                pos.y += ((cellX * 73 + d.def * 17 + (d.seed & 15)) & 63) * 0.00012f;
                PrintShadow(pos + sdRt.offset, sdRt.volume);
                return;
            }
            ShadowData sd = def.graphicData.shadowData;
            if (sd == null) return;
            float sizeF = pp.visualSizeRange.LerpThroughRange(growth);
            bool clampedZ = false;
            if (pp.maxMeshCount == 1)
            {
                Rand.PushState(d.seed * 7919 + cellX * 31 + cellZ);
                try
                {
                    Vector3 pos = trueCenter + Gen.RandomHorizontalVector(0.05f);
                    if (pos.z - sizeF / 2f < cellZ) clampedZ = true;
                }
                finally
                {
                    Rand.PopState();
                }
            }
            Vector3 center = trueCenter + sd.offset * sizeF;
            if (clampedZ) center.z = cellZ + 0.5f + sd.offset.z;
            center.y -= 0.03658537f;
            PrintShadow(center, sd.volume * sizeF);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void PrintRealtimePlant(Deco d, ThingDef def, Graphic g, Vector3 trueCenter, bool emitShadow = true)
        {
            Graphic sub = g;
            if (g is Graphic_StackCount gsc) sub = gsc.SubGraphicForStackCount(1, def);
            else if (g is Graphic_Random gr)
            {
                if (gr.SubGraphicsCount == 0) return;
                sub = gr.SubGraphicAtIndex(d.variant % gr.SubGraphicsCount);
            }
            Vector3 pos = trueCenter + g.DrawOffset(Rot4.North);
            int cellX = Mathf.FloorToInt(trueCenter.x);
            pos.y += ((cellX * 73 + d.def * 17 + (d.seed & 15)) & 63) * 0.00012f;
            Material mat = sub.MatAt(Rot4.North);
            for (int v = 0; v < 4; v++) windColors[v] = new Color32(255, 255, 255, 0);
            Graphic.TryGetTextureAtlasReplacementInfo(mat, def.category.ToAtlasGroup(), false, false, out mat, out Vector2[] uvs, out _);
            Printer_Plane.PrintPlane(printer, pos, sub.drawSize, mat, 0f, false, uvs, windColors, 0.1f, d.seed % 1024);
            ShadowData sd = g.data?.shadowData;
            if (emitShadow && sd != null && (debugSkip & SkipDecoShadows) == 0)
                PrintShadow(pos + sd.offset, sd.volume);
        }

        private float spMin, spMax, spOff;

        private void PrintStone(Deco d, ThingDef def, bool emitShadow = true)
        {
            if (isoRim != null && isoRim.TryPrintStone3D(printer, d, def))
            {
                if (!isoRim.SunShadowsReplaceGround && (debugSkip & SkipDecoShadows) == 0)
                {
                    ShadowData sd3 = def.graphicData.shadowData;
                    if (sd3 != null) PrintShadow(new Vector3(d.x, def.Altitude, d.z) + sd3.offset, sd3.volume);
                }
                return;
            }
            Graphic g = BaseGraphic(def);
            if (g == null) return;
            Color tint = d.color;
            Graphic baseG = g;
            if (!def.graphicData.ignoreThingDrawColor && !tint.IndistinguishableFrom(g.Color))
                g = g.GetColoredVersion(g.Shader, tint, g.ColorTwo);
            bool spread = stones != null && g == baseG && (debugSkip & SkipRubble) == 0 && stones.Spread(def, out spMin, out spMax, out spOff);
            if (g is Graphic_Random gr && gr.SubGraphicsCount > 0) g = gr.SubGraphicAtIndex(d.variant % gr.SubGraphicsCount);
            Vector2 size = g.drawSize;
            bool multi = def.size.x > 1 || def.size.z > 1;
            bool flip = !multi && d.Flip;
            var center = new Vector3(d.x, def.Altitude, d.z) + g.DrawOffset(Rot4.North);
            Material mat = g.MatSingle;
            if (spread)
            {
                int hash = new IntVec3(Mathf.FloorToInt(d.x), 0, Mathf.FloorToInt(d.z)).GetHashCode();
                float rot = Rand.RangeInclusiveSeeded(0, 360, hash);
                float scale = Rand.RangeSeeded(spMin, spMax, hash);
                float ox = Rand.RangeSeeded(-spOff, spOff, hash), oz = Rand.RangeSeeded(-spOff, spOff, hash);
                center += new Vector3(ox, 0f, oz);
                Material src = mat;
                Graphic.TryGetTextureAtlasReplacementInfo(mat, TextureAtlasGroup.Item, false, true, out mat, out Vector2[] suvs, out Color32 svc);
                vColors[0] = vColors[1] = vColors[2] = vColors[3] = svc;
                Printer_Plane.PrintPlane(printer, center, size * scale, mat, rot, false, suvs, vColors, 0.01f, 0f);
                PrintWrThingSnow(d, def, src, center, size * scale, rot, false);
            }
            else
            {
                Material src = mat;
                Graphic.TryGetTextureAtlasReplacementInfo(mat, def.category.ToAtlasGroup(), flip, true, out mat, out Vector2[] uvs, out Color32 vc);
                vColors[0] = vColors[1] = vColors[2] = vColors[3] = vc;
                Printer_Plane.PrintPlane(printer, center, size, mat, 0f, flip, uvs, vColors);
                PrintWrThingSnow(d, def, src, center, size, 0f, flip);
            }
            ShadowData sd = def.graphicData.shadowData;
            if (emitShadow && sd != null && (debugSkip & SkipDecoShadows) == 0) PrintShadow(center + sd.offset, sd.volume);
        }

        private void PrintWrThingSnow(Deco d, ThingDef def, Material src, Vector3 center, Vector2 size, float rot, bool flip)
        {
            if (snowMode == null || snowMode[d.def] != 4 || src == null) return;
            if (!wrOverLut[cov.SnowAt(Mathf.FloorToInt(d.x), Mathf.FloorToInt(d.z))]) return;
            if (src.mainTexture is not Texture2D tex) return;
            Material snowMat = WrSnow.ItemMaterial(tex, def);
            if (snowMat == null) return;
            center.y += 0.0003658537f;
            Printer_Plane.PrintPlane(printer, center, size, snowMat, rot, flip, null, null, 0.01f, 0f);
        }

        public void RebuildAll()
        {
            warmComplete = false;
            foreach (ExteriorChunk c in chunks) { c.built = false; c.failed = false; }
            WarmUpAll();
        }

        internal const int ShadowStride = 8;

        private static void Panel(LayerSubMesh mesh, int a, int b, int c, int d)
        {
            var indices = mesh.tris;
            indices.Add(a); indices.Add(b); indices.Add(c);
            indices.Add(c); indices.Add(d); indices.Add(a);
        }

        private static int Footprint(LayerSubMesh mesh, Vector3 center, float dx, float dz, Color32 color)
        {
            int first = mesh.verts.Count;
            for (int corner = 0; corner < 4; corner++)
            {
                float x = center.x + (corner < 2 ? -dx : dx);
                float z = center.z + (corner == 0 || corner == 3 ? -dz : dz);
                mesh.verts.Add(new Vector3(x, center.y, z));
                mesh.colors.Add(color);
            }
            Panel(mesh, first, first+1, first+2, first+3);
            return first;
        }

        private void PrintShadow(Vector3 center, Vector3 volume)
        {
            if (!shadowsOn || !DebugViewSettings.drawShadows) return;
            var mesh = shadowPrinter.Buffered(MatBases.SunShadowFade);
            center.y = 0;
            int baseIndex = Footprint(mesh, center, Mathf.Abs(volume.x) * .5f, Mathf.Abs(volume.z) * .5f, default);
            var ink = new Color32(255, 0, 0, (byte)(Mathf.Clamp01(volume.y) * 255f));
            for (int corner = 0; corner < 4; ++corner)
            {
                mesh.verts.Add(mesh.verts[baseIndex + corner]);
                mesh.colors.Add(ink);
            }
            for (int edge = 0; edge < 3; ++edge)
            {
                int a = baseIndex + ((5 - edge) & 3);
                int b = baseIndex + ((4 - edge) & 3);
                Panel(mesh, a, b, b + 4, a + 4);
            }
        }

        private int DrawCloudBackdrop(in Matrix4x4 matrix, float fadeStart, float activeShiftZ)
        {
            if (cloudUnavailable) return 0;
            if (cloudMat == null)
            {
                Shader shader = ShaderDatabase.LoadShader("BTB_CloudBackdrop");
                if (shader == null) { cloudUnavailable = true; return 0; }
                Texture2D texture = ContentFinder<Texture2D>.Get("Environment/BTBClouds", false);
                if (texture == null) { cloudUnavailable = true; return 0; }
                texture.wrapMode = TextureWrapMode.Repeat;
                Texture2D hazeTex = ContentFinder<Texture2D>.Get("Environment/BTBHazeNoise", false) ?? texture;
                hazeTex.wrapMode = TextureWrapMode.Repeat;
                cloudMat = new Material(shader) { name = "BTB_CloudBackdrop", mainTexture = texture };
                cloudMat.SetTexture("_HazeTex", hazeTex);
                cloudProperties = new MaterialPropertyBlock();
                var p = new PrintLayer(map, shiftZ);
                LayerSubMesh sm = p.GetSubMesh(cloudMat);
                RingBand(sm, snap.sizeX, snap.sizeZ,
                    0f, 0f,
                    snap.widthX + FarReach, snap.widthZ + FarReach, 0, 255,
                    AltitudeLayer.WorldClipper.AltitudeFor());
                p.Harvest(cloudParts, baseLayer);
            }
            int tick = Find.TickManager.TicksGame;
            if (cloudFlashTick != tick)
            {
                cloudFlashTick = tick;
                cloudFlash = 0f;
                WeatherEvent strongest = null;
                var events = map.weatherManager.eventHandler.LiveEventsListForReading;
                for (int i = 0; i < events.Count; i++)
                    if (events[i] is WeatherEvent_LightningFlash && events[i].SkyTargetLerpFactor > cloudFlash)
                    {
                        cloudFlash = events[i].SkyTargetLerpFactor;
                        strongest = events[i];
                    }
                if (strongest != cloudEvent)
                {
                    cloudEvent = strongest;
                    if (strongest != null) cloudFlashSeed = tick % 10000;
                }
            }
            BorderSettings s = BorderMod.Settings;
            CloudStyleSettings cs = s.ActiveCloudSettings;
            bool driftOn = s.cloudStyle == CloudBackdropStyle.Vapor
                ? s.vaporDrift
                : s.cloudStyle == CloudBackdropStyle.Haze ? s.hazeDrift : s.cloudDrift;
            float now = RealTime.UnpausedRealTime;
            float driftTime = 0f;
            if (driftOn)
            {
                if (cloudDriftLastTime < 0f)
                {
                    cloudDriftPhase = now;
                }
                else
                {
                    float dt = now - cloudDriftLastTime;
                    if (dt > 0f && dt < 5f) cloudDriftPhase += dt * cs.animSpeed;
                }
                driftTime = cloudDriftPhase;
            }
            cloudDriftLastTime = now;

            cloudProperties.SetColor("_Sky", map.skyManager.CurSky.colors.sky);
            cloudProperties.SetVector("_Bounds", new Vector4(snap.sizeX, snap.sizeZ, snap.widthX, snap.widthZ));
            cloudProperties.SetVector("_Weather", new Vector4(map.weatherManager.RainRate, map.weatherManager.SnowRate, cloudFlash, driftTime));
            cloudProperties.SetVector("_CloudShape", new Vector4(cs.scale, cs.density, cs.wispiness, cs.cornerRound));
            cloudProperties.SetVector("_CloudTone", new Vector4(cs.brightness, cs.contrast, cs.weatherReactivity, cs.nightMin));
            cloudProperties.SetVector("_CloudTint", new Vector4(cs.tintR, cs.tintG, cs.tintB, cs.lightning));
            cloudProperties.SetFloat("_ShiftZ", activeShiftZ);
            cloudProperties.SetFloat("_Glow", map.skyManager.CurSkyGlow);
            cloudProperties.SetFloat("_FlashSeed", cloudFlashSeed);
            cloudProperties.SetFloat("_FadeStart", fadeStart);
            cloudProperties.SetFloat("_Mode", (float)(int)s.cloudStyle);
            foreach (DrawPart part in cloudParts)
                Graphics.DrawMesh(part.mesh, matrix, cloudMat, part.layer, null, 0, cloudProperties);
            return cloudParts.Count;
        }


        private float appliedHaze = -1f;
        private float hazeInnerX, hazeInnerZ;
        public float AppliedHaze => appliedHaze;
        public int HazeTriangles { get; private set; }

        private void BuildGlobal() => BuildHaze(BorderMod.Settings.hazeStart);

        private float FarReach => Mathf.Max(500f, snap.MaxWidth + CameraEnvelope.MaxOverflow + 64f);

        private void BuildHaze(float hazeStart)
        {
            float Far = FarReach;
            float sx = snap.sizeX, sz = snap.sizeZ, wx = snap.widthX, wz = snap.widthZ;
            hazeStart = Mathf.Clamp(hazeStart, 0f, 0.9f);
            bool gradient = hazeStart > 0f;
            hazeInnerX = wx * (gradient ? hazeStart : 1f);
            hazeInnerZ = wz * (gradient ? hazeStart : 1f);

            PrintLayer.Destroy(hazeParts);
            hazeParts.Clear();
            HazeTriangles = 0;
            appliedHaze = hazeStart;
            hazeMat ??= MakeHazeMat();
            if (hazeMat == null) return;
            const int Steps = 10;
            float yH = AltitudeLayer.WorldClipper.AltitudeFor();
            PrintLayer p = printer ?? new PrintLayer(map, shiftZ);
            LayerSubMesh sm = p.GetSubMesh(hazeMat);
            for (int s = gradient ? 0 : Steps; s <= Steps; s++)
            {
                float f0 = s < Steps ? Mathf.Lerp(hazeStart, 1f, s / (float)Steps) : 1f;
                float f1 = s < Steps ? Mathf.Lerp(hazeStart, 1f, (s + 1) / (float)Steps) : -1f;
                float t0 = s < Steps ? s / (float)Steps : 1f, t1 = s < Steps ? (s + 1) / (float)Steps : 1f;
                byte a0 = (byte)(255f * t0 * t0 * (3f - 2f * t0)), a1 = (byte)(255f * t1 * t1 * (3f - 2f * t1));
                float rx1 = f1 < 0f ? wx + Far : f1 * wx, rz1 = f1 < 0f ? wz + Far : f1 * wz;
                RingBand(sm, sx, sz, f0 * wx, f0 * wz, rx1, rz1, a0, a1, yH);
            }
            HazeTriangles = sm.tris.Count / 3;
            p.Harvest(hazeParts, baseLayer);
        }

        public bool SetHaze(float hazeStart)
        {
            hazeStart = Mathf.Clamp(hazeStart, 0f, 0.9f);
            if (Mathf.Abs(hazeStart - appliedHaze) < 0.001f) return false;
            BuildHaze(hazeStart);
            return true;
        }

        private void BuildSkyLight()
        {
            float Far = FarReach;
            float sx = snap.sizeX, sz = snap.sizeZ;
            float yL = AltitudeLayer.LightingOverlay.AltitudeFor();
            printer ??= NewPrinter();
            foreach (Material m in new[] { MatBases.LightOverlay, MatBases.ShadowMask })
            {
                float ox = m == MatBases.ShadowMask && shadowsOn ? snap.widthX : 0f;
                float oz = m == MatBases.ShadowMask && shadowsOn ? snap.widthZ : 0f;
                LayerSubMesh sm = printer.GetSubMesh(m);
                sm.renderLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : GravshipExcludeLayer;
                var fill = m == MatBases.LightOverlay && cavernRoofed ? new Color32(0, 0, 0, 100) : new Color32(0, 0, 0, 0);
                void Rect(float x0, float z0, float x1, float z1)
                {
                    int n = sm.verts.Count;
                    sm.verts.Add(new Vector3(x0, yL, z0));
                    sm.verts.Add(new Vector3(x0, yL, z1));
                    sm.verts.Add(new Vector3(x1, yL, z1));
                    sm.verts.Add(new Vector3(x1, yL, z0));
                    sm.colors.Add(fill); sm.colors.Add(fill); sm.colors.Add(fill); sm.colors.Add(fill);
                    sm.tris.Add(n); sm.tris.Add(n + 1); sm.tris.Add(n + 2);
                    sm.tris.Add(n); sm.tris.Add(n + 2); sm.tris.Add(n + 3);
                }
                Rect(-Far, -oz, -ox, sz + oz);
                Rect(sx + ox, -oz, sx + Far, sz + oz);
                Rect(-Far, sz + oz, sx + Far, sz + Far);
                Rect(-Far, -Far, sx + Far, -oz);
            }
            printer.Harvest(globalParts);
        }


        public bool ShadowsOn => shadowsOn;

        public void ResetLocalLight()
        {
            localLight?.Dispose();
            localLight = null;
        }

        public void SetShadows(bool on)
        {
            if (on == shadowsOn) return;
            InvalidateWide(release: true);
            shadowsOn = on;
            if (on) warmComplete = false;
            foreach (ExteriorChunk c in chunks)
            {
                DestroyShadows(c);
                PrintLayer.Destroy(c.fixedShadows);
                c.fixedThingsDirty = true;
                c.shadowsDirty = on && c.built && !c.failed;
            }
            if (!on)
            {
                shadowPrinter?.ReleasePool();
                shadowPrinter = null;
                shadowMarks.Clear();
                shadowMarks.TrimExcess();
                ReleaseShadowReceivers();
            }
            PrintLayer.Destroy(globalParts);
            BuildSkyLight();
        }

        private static void DestroyShadows(ExteriorChunk c)
        {
            if (c.thingsOwnedByBuckets && c.plantBuckets != null)
            {
                for (int i = 0; i < c.plantBuckets.Length; i++)
                    PrintLayer.Destroy(c.plantBuckets[i].shadows);
                c.shadows.Clear();
            }
            else
            {
                PrintLayer.Destroy(c.shadows);
                if (c.plantBuckets != null)
                    for (int i = 0; i < c.plantBuckets.Length; i++)
                        PrintLayer.Destroy(c.plantBuckets[i].shadows);
            }
            if (c.levelShadows != null) { foreach (List<DrawPart> l in c.levelShadows) PrintLayer.Destroy(l); c.levelShadows = null; }
        }

        private void ReleaseShadowReceivers()
        {
            if (shadowReceivers == null) return;
            var wind = (List<Material>)WindMaterials.GetValue(null);
            foreach (Material material in shadowReceivers.Values)
            {
                if (material == null) continue;
                if (material.HasProperty(ShaderPropertyIDs.SwayHead)) wind.Remove(material);
                UnityEngine.Object.Destroy(material);
            }
            shadowReceivers = null;
        }

        private void HarvestShadows(List<DrawPart> into, List<Material> used = null)
        {
            int first = into.Count;
            shadowPrinter.Harvest(into, baseLayer, used);
            for (int i = first; i < into.Count; i++)
            {
                DrawPart p = into[i];
                p.minX -= ShadowReach; p.minZ -= ShadowReach; p.maxX += ShadowReach; p.maxZ += ShadowReach;
                Bounds b = p.mesh.bounds;
                b.SetMinMax(b.min - new Vector3(ShadowReach, 0f, ShadowReach), b.max + new Vector3(ShadowReach, 0f, ShadowReach));
                p.mesh.bounds = b;
                into[i] = p;
            }
        }

        private Dictionary<int, ThingDef> structures;

        private float SunShadowHeight(int x, int z)
        {
            if (!snap.InDomain(x, z)) return -1f;
            if (snap.InMap(x, z))
            {
                IntVec3 c = fr.Cell(x, z);
                if (IsTrueLevelsLevel && map.terrainGrid.TerrainAt(c)?.defName == "TL_SolidRock") return 1f;
                Building ed = map.edificeGrid[c];
                if (ed != null && ed.def.staticSunShadowHeight > 0f) return ed.def.staticSunShadowHeight;
                return fogVeil != null && map.fogGrid.IsFogged(c) ? 1f : 0f;
            }
            int i = snap.Index(x, z);
            ThingDef r = EffectiveRock(i);
            if (r == null) r = snap.RuinAt(i);
            if (r == null && structures != null) structures.TryGetValue(i, out r);
            return r == null ? 0f : r.staticSunShadowHeight;
        }

        private void PrintRockShadows(ExteriorChunk c)
        {
            if (cavernRoofed || !DebugViewSettings.drawShadows || map.Biome?.disableShadows == true) return;
            float y = AltitudeLayer.Shadows.AltitudeFor();
            LayerSubMesh sm = null;
            var low = new Color32(0, 0, 0, 0);
            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    bool inMap = snap.InMap(x, z);
                    if (inMap && x != 0 && z != 0 && x != snap.sizeX - 1 && z != snap.sizeZ - 1) continue;
                    float h = SunShadowHeight(x, z);
                    if (h <= 0f) continue;
                    sm ??= shadowPrinter.Buffered(MatBases.SunShadow);
                    var item = new Color32(0, 0, 0, (byte)(255f * h));
                    int n = sm.verts.Count;
                    sm.verts.Add(new Vector3(x, y, z));
                    sm.verts.Add(new Vector3(x, y, z + 1));
                    sm.verts.Add(new Vector3(x + 1, y, z + 1));
                    sm.verts.Add(new Vector3(x + 1, y, z));
                    sm.colors.Add(low); sm.colors.Add(low); sm.colors.Add(low); sm.colors.Add(low);
                    if (!inMap)
                    {
                        sm.tris.Add(n); sm.tris.Add(n + 1); sm.tris.Add(n + 2);
                        sm.tris.Add(n); sm.tris.Add(n + 2); sm.tris.Add(n + 3);
                    }
                    void Skirt(int from, int to, int dx, int dz)
                    {
                        if (inMap && snap.InMap(x+dx, z+dz)) return;
                        float adjacent = SunShadowHeight(x+dx, z+dz);
                        if (adjacent < 0 || adjacent >= h) return;
                        int a = n + from, b = n + to, tip = sm.verts.Count;
                        sm.verts.Add(sm.verts[a]);
                        sm.verts.Add(sm.verts[b]);
                        sm.colors.Add(item);
                        sm.colors.Add(item);
                        sm.tris.Add(a); sm.tris.Add(b); sm.tris.Add(tip);
                        sm.tris.Add(tip); sm.tris.Add(b); sm.tris.Add(tip+1);
                    }
                    Skirt(1, 0, -1, 0);
                    Skirt(3, 2, 1, 0);
                    Skirt(0, 3, 0, -1);
                    if (Integrations.CelestialLighting != null) Skirt(2, 1, 0, 1);
                }
            }
        }


        private void BuildBlockers()
        {
            blockers = new byte[snap.DomainW * snap.DomainH];
            for (int z = -snap.widthZ; z < snap.sizeZ + snap.widthZ; z++)
                for (int x = -snap.widthX; x < snap.sizeX + snap.widthX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    ThingDef r = EffectiveRock(i) ?? snap.RuinAt(i);
                    if (r != null && Blocks(r)) blockers[i] = 1;
                }
            foreach (Deco d in snap.decos)
            {
                ThingDef def = d.def < snap.thingDefs.Length ? snap.thingDefs[d.def] : null;
                if (def == null || !Blocks(def) || DecoVeiled(d, def)) continue;
                DecoFootprint(d, def, out int minX, out int minZ);
                for (int z = minZ; z < minZ + def.size.z; z++)
                    for (int x = minX; x < minX + def.size.x; x++)
                        if (snap.InDomain(x, z) && !snap.InMap(x, z) && blockers[snap.Index(x, z)] < 255) blockers[snap.Index(x, z)]++;
            }
        }

        private static bool Blocks(ThingDef d) => d.fillPercent == 1f || d.passability != Traversability.Standable;

        private static void DecoFootprint(Deco d, ThingDef def, out int minX, out int minZ)
        {
            minX = Mathf.RoundToInt(d.x - def.size.x * 0.5f);
            minZ = Mathf.RoundToInt(d.z - def.size.z * 0.5f);
        }

        private bool WaterAt(int x, int z)
        {
            if (snap.InMap(x, z)) return map.terrainGrid.TerrainAt(fr.Cell(x, z))?.IsWater ?? true;
            TerrainDef t = snap.terrainDefs[snap.terrain[snap.Index(x, z)]];
            return t == null || t.IsWater;
        }

        private bool CliffFaceExposed(int x, int z)
        {
            int n = 0;
            for (int k = 0; k < 4; k++)
            {
                IntVec3 o = GenAdj.CardinalDirections[k];
                int nx = x + o.x, nz = z + o.z;
                if (!snap.InDomain(nx, nz)) continue;
                if (WaterAt(nx, nz)) return false;
                if (snap.InMap(nx, nz))
                {
                    List<Thing> list = map.thingGrid.ThingsListAtFast(fr.Cell(nx, nz));
                    for (int t = 0; t < list.Count; t++) if (Blocks(list[t].def)) n++;
                }
                else n += blockers[snap.Index(nx, nz)];
            }
            return n <= 3;
        }

        private ExteriorChunk rubbleChunk;

        private void PrintRubble(ExteriorChunk c)
        {
            if (blockers == null) BuildBlockers();
            rubbleChunk = c;
            c.rubbleCount = 0; c.rubbleHash = 17;
            bool onWater = stones.AllowOnWater;
            if (!IsLevel)
            {
                for (int k = 0; k < c.decos.Count; k++)
                {
                    Deco d = snap.decos[c.decos[k]];
                    ThingDef def = d.def < snap.thingDefs.Length ? snap.thingDefs[d.def] : null;
                    if (def == null || DecoVeiled(d, def)) continue;
                    if (stones.IsChunk(def))
                    {
                        int x = Mathf.FloorToInt(d.x), z = Mathf.FloorToInt(d.z);
                        if (!onWater && WaterAt(x, z)) continue;
                        PrintRubbleStamp(x, z, d.color);
                    }
                    else if (stones.IsCliff(def))
                    {
                        DecoFootprint(d, def, out int minX, out int minZ);
                        int x = minX + (def.size.x - 1) / 2, z = minZ + (def.size.z - 1) / 2;
                        if (CliffFaceExposed(x, z)) PrintRubbleStamp(x, z, def.graphicData?.color ?? Color.white);
                    }
                }
            }
            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z);
                    ThingDef def = EffectiveRock(i);
                    if (def == null || !stones.IsCliff(def) || Fogged(x, z) || !CliffFaceExposed(x, z)) continue;
                    PrintRubbleStamp(x, z, def.graphicData?.color ?? Color.white);
                }
            }
        }

        private void PrintRubbleStamp(int x, int z, Color color)
        {
            unchecked { rubbleChunk.rubbleCount++; rubbleChunk.rubbleHash = rubbleChunk.rubbleHash * 31 + x * 7919 + z; }
            ThingDef def = stones.rubble;
            rubbleGraphics ??= new Dictionary<Color32, Graphic>();
            Color32 key = color;
            if (!rubbleGraphics.TryGetValue(key, out Graphic g))
            {
                g = def.graphicData.Graphic;
                if (!color.IndistinguishableFrom(g.Color)) g = g.GetColoredVersion(g.Shader, color, g.ColorTwo);
                rubbleGraphics[key] = g;
            }
            if (g is Graphic_Random gr && gr.SubGraphicsCount > 0)
                g = gr.SubGraphicAtIndex((int)(Noise.HashU(x, z, 0x51A7E5) % (uint)gr.SubGraphicsCount));
            var center = new Vector3(x + 0.5f, def.Altitude, z + 0.5f) + g.DrawOffset(Rot4.North);
            Material mat = g.MatSingle;
            Graphic.TryGetTextureAtlasReplacementInfo(mat, def.category.ToAtlasGroup(), false, true, out mat, out Vector2[] uvs, out Color32 vc);
            vColors[0] = vColors[1] = vColors[2] = vColors[3] = vc;
            Printer_Plane.PrintPlane(printer, center, g.drawSize, mat, 0f, false, uvs, vColors);
        }

        private static void RingBand(LayerSubMesh sm, float sx, float sz, float rx0, float rz0, float rx1, float rz1, byte a0, byte a1, float y)
        {
            var c0 = new Color32(255, 255, 255, a0);
            var c1 = new Color32(255, 255, 255, a1);
            void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
            {
                int n = sm.verts.Count;
                sm.verts.Add(p0); sm.verts.Add(p1); sm.verts.Add(p2); sm.verts.Add(p3);
                sm.colors.Add(c0); sm.colors.Add(c0); sm.colors.Add(c1); sm.colors.Add(c1);
                sm.tris.Add(n); sm.tris.Add(n + 1); sm.tris.Add(n + 2);
                sm.tris.Add(n); sm.tris.Add(n + 2); sm.tris.Add(n + 3);
            }
            Quad(new Vector3(-rx0, y, -rz0), new Vector3(sx + rx0, y, -rz0), new Vector3(sx + rx1, y, -rz1), new Vector3(-rx1, y, -rz1));
            Quad(new Vector3(sx + rx0, y, sz + rz0), new Vector3(-rx0, y, sz + rz0), new Vector3(-rx1, y, sz + rz1), new Vector3(sx + rx1, y, sz + rz1));
            Quad(new Vector3(-rx0, y, sz + rz0), new Vector3(-rx0, y, -rz0), new Vector3(-rx1, y, -rz1), new Vector3(-rx1, y, sz + rz1));
            Quad(new Vector3(sx + rx0, y, -rz0), new Vector3(sx + rx0, y, sz + rz0), new Vector3(sx + rx1, y, sz + rz1), new Vector3(sx + rx1, y, -rz1));
        }

        private static Material MakeHazeMat()
        {
            Shader sh = ShaderDatabase.LoadShader("BTB_Haze");
            if (sh == null) return null;
            var m = new Material(sh) { name = "BTB_Haze" };
            m.color = MapEdgeClipDrawer.ClipMat.color;
            return m;
        }

        public void Dispose()
        {
            Integrations.IrisBloom?.Release(map, snap);
            ReleaseGround();
            DropPrinters();
            InvalidateWide(release: true);
            DestroyPlayableBorder();
            localLight?.Dispose();
            ReleaseShadowReceivers();
            foreach (ExteriorChunk c in chunks)
            {
                DestroyShadows(c);
                PrintLayer.Destroy(c.fixedThings);
                PrintLayer.Destroy(c.fixedShadows);
                PrintLayer.Destroy(c.ground);
                PrintLayer.Destroy(c.water);
                DestroySeamStrips(c);
                PrintLayer.Destroy(c.overlay);
                PrintLayer.Destroy(c.pollutionClouds);
                DestroyPlantBuckets(c);
                PrintLayer.Destroy(c.snow);
                PrintLayer.Destroy(c.ice);
                if (c.levelThings != null) foreach (List<DrawPart> l in c.levelThings) PrintLayer.Destroy(l);
            }
            PrintLayer.Destroy(globalParts);
            PrintLayer.Destroy(hazeParts);
            PrintLayer.Destroy(cloudParts);
            if (cloudMat != null) UnityEngine.Object.Destroy(cloudMat);
            compat?.Dispose();
            compat = null;
            isoRim?.Dispose();
            isoRim = null;
            DisposeOverhang();
            OverhangWatch.Remove(this);
            if (curtainMesh != null) UnityEngine.Object.Destroy(curtainMesh);
            if (levelOccluder != null) UnityEngine.Object.Destroy(levelOccluder);
            levelOccluder = null;
            if (snowMat != null) UnityEngine.Object.Destroy(snowMat);
            if (iceMat != null) UnityEngine.Object.Destroy(iceMat);
            if (sandMat != null) UnityEngine.Object.Destroy(sandMat);
            for (int ch = 0; ch < 4; ch++)
            {
                if (floodMats[ch] != null) UnityEngine.Object.Destroy(floodMats[ch]);
                if (floodDepthMats[ch] != null) UnityEngine.Object.Destroy(floodDepthMats[ch]);
            }
            foreach (Material m in flowMats.Values) UnityEngine.Object.Destroy(m);
            flowMats.Clear();
            foreach (var page in flowPages.Values) UnityEngine.Object.Destroy(page);
            flowPages.Clear();
        }

        private Material FlowMat(TerrainDef def, int x, int z)
        {
            int w = map.Size.x, h = map.Size.z;
            if (w < 3 || h < 3 || def.waterDepthMaterial == null) return null;
            static int Start(int cell, int period, int margin)
            {
                int span = period - 2;
                int rem = (cell + margin) % span;
                return cell - (rem < 0 ? rem + span : rem) - 1;
            }
            int left = Start(x, w, snap.widthX);
            int bottom = Start(z, h, snap.widthZ) + (int)shiftZ;
            var key = (def, left, bottom);
            if (flowMats.TryGetValue(key, out var existing)) return existing;
            if (!flowPages.TryGetValue((left, bottom), out var page))
            {
                page = CreateFlowPage(left, bottom, w, h);
                flowPages.Add((left, bottom), page);
            }
            var material = new Material(def.waterDepthMaterial) { name = $"BTB river {left},{bottom} {def.defName}" };
            material.SetTexture("_WaterOffsetTex", page);
            material.SetFloat("_UseWaterOffset", 1f);
            flowMats.Add(key, material);
            return material;
        }

        private Texture2D CreateFlowPage(int left, int bottom, int w, int h)
        {
            var pixels = new Waylith.Math.Color[w * h];
            var flow = map.waterInfo?.riverFlowMap;
            int col = (left % w + w) % w;
            int row = (bottom % h + h) % h;
            for (int j = 0; j < h; j++)
            {
                int z = Mathf.Clamp(bottom + j - (int)shiftZ, -snap.widthZ, snap.sizeZ + snap.widthZ - 1);
                int offset = (h - 1 - row) * w;
                for (int i = 0; i < w; i++)
                {
                    int x = Mathf.Clamp(left + i, -snap.widthX, snap.sizeX + snap.widthX - 1);
                    if (snap.InMap(x, z))
                    {
                        IntVec3 c = fr.Cell(x, z);
                        int k = 2 * (c.x * h + c.z);
                        if (flow != null && k + 1 < flow.Count) pixels[offset + col] = new Waylith.Math.Color(flow[k], flow[k+1], 0);
                    }
                    else
                    {
                        int k = snap.Index(x, z);
                        pixels[offset + col] = new Waylith.Math.Color(snap.flowX[k] / (float)Generator.FlowScale,
                            snap.flowZ[k] / (float)Generator.FlowScale, 0);
                    }
                    if (++col == w) col = 0;
                }
                if (++row == h) row = 0;
            }
            var tex = new Texture2D(w, h, TextureFormat.RGFloat, false)
            {
                name = $"BTB river offsets {left},{bottom}",
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
            };
            tex.CoreTexture.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        public int[] RenderedCounts()
        {
            var r = new int[DecoKind.Count];
            foreach (ExteriorChunk c in chunks)
                for (int k = 0; k < r.Length; k++) r[k] += c.rendered[k];
            return r;
        }

        public string FeatureStats()
        {
            int stamps = 0, hash = 17, built = 0, shadowParts = 0; long shadowVerts = 0;
            foreach (ExteriorChunk c in chunks)
            {
                if (!c.built) continue;
                built++;
                stamps += c.rubbleCount;
                unchecked { hash = hash * 31 + c.rubbleHash; }
                foreach (DrawPart p in c.shadows) { shadowParts++; shadowVerts += p.mesh.vertexCount; }
                foreach (DrawPart p in c.fixedShadows) { shadowParts++; shadowVerts += p.mesh.vertexCount; }
            }
            return $"chunks built {built}/{chunks.Length}, rubble stamps {stamps} (hash {hash:X8}), shadow parts {shadowParts}, shadow verts {shadowVerts}, shadows {(shadowsOn ? "on" : "off")}, stones {(stones != null ? "on" : "off")}";
        }

        public Dictionary<string, Vector2Int> FeatureSpots()
        {
            var r = new Dictionary<string, Vector2Int>();
            var chunkCells = new HashSet<Vector2Int>();
            foreach (Deco d in snap.decos)
            {
                ThingDef def = d.def < snap.thingDefs.Length ? snap.thingDefs[d.def] : null;
                if (def != null && def.plant == null && DecoKind.Of(def) == DecoKind.Chunk) chunkCells.Add(new Vector2Int(Mathf.FloorToInt(d.x), Mathf.FloorToInt(d.z)));
            }
            int Depth(Vector2Int p) => Mathf.Max(p.x < 0 ? -p.x : p.x - snap.sizeX + 1, p.y < 0 ? -p.y : p.y - snap.sizeZ + 1);
            int Near(Vector2Int p, int rad)
            {
                int n = 0;
                foreach (Vector2Int q in chunkCells) if (q != p && Mathf.Abs(q.x - p.x) <= rad && Mathf.Abs(q.y - p.y) <= rad) n++;
                return n;
            }
            int RockNear(int x, int z, int rad)
            {
                int n = 0;
                for (int dz = -rad; dz <= rad; dz++)
                    for (int dx = -rad; dx <= rad; dx++)
                        if (snap.InDomain(x + dx, z + dz) && !snap.InMap(x + dx, z + dz) && snap.rock[snap.Index(x + dx, z + dz)] != 0 && !Fogged(x + dx, z + dz)) n++;
                return n;
            }
            Vector2Int best = default; int bestScore = int.MinValue;
            foreach (Vector2Int p in chunkCells)
            {
                int dp = Depth(p);
                if (dp < 2 || dp > 30 || Near(p, 3) > 0 || RockNear(p.x, p.y, 2) > 0) continue;
                int score = -dp;
                if (score > bestScore) { bestScore = score; best = p; }
            }
            if (bestScore != int.MinValue) r["isolated_chunk"] = best;
            bestScore = int.MinValue;
            foreach (Vector2Int p in chunkCells)
            {
                int dp = Depth(p);
                if (dp < 3 || dp > 24) continue;
                int score = Near(p, 3) * 10 - dp;
                if (score > bestScore) { bestScore = score; best = p; }
            }
            if (bestScore != int.MinValue) r["chunk_cluster"] = best;
            bestScore = int.MinValue;
            foreach (ExteriorChunk c in chunks)
            {
                var p = new Vector2Int(c.minX, c.minZ);
                if (!snap.InDomain(p.x, p.y) || snap.InMap(p.x, p.y) || p.x == -snap.widthX || p.y == -snap.widthZ) continue;
                int dp = Depth(p);
                if (dp < 2 || dp > snap.BaseWidth - 10) continue;

                int score = RockNear(p.x, p.y, 6) * 3 + Near(p, 6) * 10 - dp;
                if (score > bestScore) { bestScore = score; best = p; }
            }
            if (bestScore != int.MinValue) r["render_chunk_corner"] = best;
            bestScore = int.MinValue;
            for (int z = -snap.widthZ + 1; z < snap.sizeZ + snap.widthZ - 1; z++)
                for (int x = -snap.widthX + 1; x < snap.sizeX + snap.widthX - 1; x++)
                {
                    if (snap.InMap(x, z) || !WaterAt(x, z)) continue;
                    var p = new Vector2Int(x, z);
                    int dp = Depth(p);
                    if (dp < 3 || dp > 30 || (x & 1) != 0 || (z & 1) != 0) continue;
                    bool land = false;
                    for (int k = 0; k < 4; k++) { IntVec3 o = GenAdj.CardinalDirections[k]; if (snap.InDomain(x + o.x, z + o.z) && !snap.InMap(x + o.x, z + o.z) && !WaterAt(x + o.x, z + o.z)) land = true; }
                    if (!land) continue;
                    int score = RockNear(x, z, 4) * 3 + Near(p, 5) * 10 - dp;
                    if (score > bestScore) { bestScore = score; best = p; }
                }
            if (bestScore != int.MinValue) r["shore"] = best;
            return r;
        }

        public void GroundStats(out int parts, out long verts)
        {
            parts = 0; verts = 0;
            foreach (ExteriorChunk c in chunks)
                foreach (var l in new[] { c.ground, c.water, c.seamGround, c.seamWater })
                    foreach (DrawPart p in l) { parts++; verts += p.mesh.vertexCount; }
        }

        public void Stats(out int built, out int total, out long verts)
        {
            built = 0; total = chunks.Length; verts = 0;
            foreach (ExteriorChunk c in chunks)
            {
                if (c.built) built++;
                foreach (var l in new[] { c.ground, c.water, c.seamGround, c.seamWater, c.overlay, c.fixedThings, c.things, c.snow, c.ice })
                    foreach (DrawPart p in l) verts += p.mesh.vertexCount;
            }
        }
    }
}
