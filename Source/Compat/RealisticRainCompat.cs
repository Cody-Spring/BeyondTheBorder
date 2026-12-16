using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace BeyondTheBorder
{
    public sealed class RealisticRainBinding
    {
        public readonly Type compType;
        public readonly Func<Map> activeMap;
        public readonly Func<Map> snowMap;
        public readonly Func<bool> snowPatchesSetting;
        public readonly Func<bool> puddlesSetting;
        public readonly Func<float> puddleAmountSetting;
        public readonly Func<TerrainDef, float> wetnessFactor;
        internal readonly Func<Color32[]> basePixels;
        internal readonly Func<Texture2D> baseTexture;
        internal readonly Func<RenderTexture> reflectionTexture;
        public readonly Func<MapComponent, float[]> getWaterArr;
        public readonly Func<MapComponent, float[]> getWetArr;
        private readonly FieldInfo fSnowMat;
        public readonly Shader rrRainShader, rrSnowfallShader;

        public Material SourceSnowMat => fSnowMat?.GetValue(null) as Material;
        public bool SnowPatchesOn => snowPatchesSetting == null || snowPatchesSetting();
        public bool PuddlesOn => puddlesSetting == null || puddlesSetting();
        public float PuddleAmount => puddleAmountSetting != null ? puddleAmountSetting() : 1f;

        public static RealisticRainBinding Create()
        {
            Type mod = GenTypes.GetTypeInAnyAssembly("RealisticRain.RealisticRainMod");
            Type render = GenTypes.GetTypeInAnyAssembly("RealisticRain.PuddleRender");
            Type comp = GenTypes.GetTypeInAnyAssembly("RealisticRain.MapComponent_Puddles");
            Type wet = GenTypes.GetTypeInAnyAssembly("RealisticRain.Wetness");
            if (mod == null || render == null || comp == null || wet == null) return null;

            FieldInfo setField = AccessTools.Field(mod, "Settings");
            MethodInfo factorM = AccessTools.Method(wet, "Factor", new[] { typeof(TerrainDef) });
            if (setField == null || factorM == null) return null;

            return new RealisticRainBinding(setField, render, comp, factorM);
        }

        private RealisticRainBinding(FieldInfo setField, Type render, Type comp, MethodInfo factorM)
        {
            compType = comp;
            Type setT = setField.FieldType;
            activeMap = CompileStaticField<Map>(render, "ActiveMap");
            snowMap = CompileStaticField<Map>(render, "SnowMap");
            fSnowMat = AccessTools.Field(render, "SnowMat");
            Type reflection = GenTypes.GetTypeInAnyAssembly("RealisticRain.ReflectionCapture");
            if (reflection != null) baseTexture = CompileStaticField<Texture2D>(reflection, "baseTex");
            if (reflection != null) basePixels = CompileStaticField<Color32[]>(reflection, "basePx");
            if (reflection != null) reflectionTexture = CompileStaticField<RenderTexture>(reflection, "boundThingsTex");

            snowPatchesSetting = CompileSettingField<bool>(setField, setT, "snowPatches", true);
            puddlesSetting = CompileSettingField<bool>(setField, setT, "puddles", true);
            puddleAmountSetting = CompileSettingField<float>(setField, setT, "puddleAmount", 1f);
            wetnessFactor = (Func<TerrainDef, float>)Delegate.CreateDelegate(typeof(Func<TerrainDef, float>), factorM);
            getWaterArr = CompileInstField<MapComponent, float[]>(comp, "water");
            getWetArr = CompileInstField<MapComponent, float[]>(comp, "wet");

            rrRainShader = DefDatabase<ShaderDef>.GetNamedSilentFail("RR_Rain")?.Shader;
            rrSnowfallShader = DefDatabase<ShaderDef>.GetNamedSilentFail("RR_Snowfall")?.Shader;

            if (rrRainShader != null || rrSnowfallShader != null)
            {
                MethodInfo worldOverlay = AccessTools.Method(typeof(SkyOverlay), nameof(SkyOverlay.DrawWorldOverlay),
                    new[] { typeof(Map), typeof(Material), typeof(float), typeof(int) });
                if (worldOverlay != null)
                {
                    var harmony = Integrations.Hooks("rr");
                    harmony.Patch(worldOverlay, postfix: new HarmonyMethod(typeof(RealisticRainCompat), nameof(RealisticRainCompat.WorldOverlayPostfix)));
                }
            }
        }

        private static Func<T> CompileStaticField<T>(Type t, string name)
        {
            FieldInfo fi = AccessTools.Field(t, name);
            if (fi == null || !fi.IsStatic || fi.FieldType != typeof(T)) return null;
            return Expression.Lambda<Func<T>>(Expression.Field(null, fi)).Compile();
        }

        private static Func<T> CompileSettingField<T>(FieldInfo setField, Type setT, string name, T fallback)
        {
            FieldInfo fi = AccessTools.Field(setT, name);
            if (fi == null || fi.FieldType != typeof(T)) return () => fallback;
            MemberExpression s = Expression.Field(null, setField);
            BinaryExpression notNull = Expression.NotEqual(s, Expression.Constant(null, setT));
            ConditionalExpression body = Expression.Condition(notNull, Expression.Field(s, fi), Expression.Constant(fallback, typeof(T)));
            return Expression.Lambda<Func<T>>(body).Compile();
        }

        private static Func<TOwner, T> CompileInstField<TOwner, T>(Type concrete, string name)
        {
            FieldInfo fi = AccessTools.Field(concrete, name);
            if (fi == null || fi.FieldType != typeof(T)) return null;
            ParameterExpression p = Expression.Parameter(typeof(TOwner));
            return Expression.Lambda<Func<TOwner, T>>(Expression.Field(Expression.Convert(p, concrete), fi), p).Compile();
        }
    }

    public sealed class RealisticRainCompat : IExteriorCompat
    {
        private static readonly int ReflectionTexId = Shader.PropertyToID("_RR_ThingsTex");
        private static readonly int DataTexId = Shader.PropertyToID("_DataTex");
        private static readonly int MapSizeId = Shader.PropertyToID("_MapSize");

        private static readonly Dictionary<Map, RealisticRainCompat> ActiveByMap = new Dictionary<Map, RealisticRainCompat>();

        private readonly RealisticRainBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private readonly float shiftZ;
        private readonly MapComponent hostComp;
        private readonly int domW, domH;

        private readonly float[] extFactor;
        private readonly byte[] shoreSdPacked;

        private struct CellPair { public int domIdx, mapCellIdx; }
        private struct ExtOpenCell
        {
            public int domIdx;
            public float factor;
            public float basin;
            public byte shoreSd;
            public bool isWater;
            public bool polluted;
        }
        private CellPair[] intPerimCells;
        private CellPair[] intSampleCells;
        private ExtOpenCell[] extOpenCells;
        private int openInteriorCount;

        private WeatherPass puddleTex;
        private int puddleOriginZ = int.MinValue;
        private Color32[] puddlePx;
        private Material puddleMat;
        private RenderTexture boundReflection;
        private DrawPart[] puddleChunkParts;
        private bool puddleReady, puddleFailed, anyExtPuddle;
        private int lastPuddleBucket = int.MinValue;
        private bool lastPuddlesOn, lastAnyLiveRain;
        private float lastPuddleAmt = -1f;
        private float lastPuddleSyncTime = -999f;
        private byte lastWetByte = 255, lastWaterByte = 255;
        private int lastPuddleCovVer = int.MinValue;

        private WeatherPass snowTex;
        private Color32[] snowPx;
        private int snowOriginZ = int.MinValue;
        private Material snowMat;
        private DrawPart[] snowChunkParts;
        private bool snowReady, snowFailed, anyExtSnow, lastHasSnow;
        private float lastSnowTotal = float.NaN;
        private int lastCovVersion = -1;
        private float lastSnowSyncTime = -999f;

        private Mesh weatherRing;
        private int wrMinX, wrMinZ, wrMaxX, wrMaxZ, wrBandMinZ, wrBandMaxZ;
        private readonly List<Vector3> wVerts = new List<Vector3>(16);
        private readonly List<int> wTris = new List<int>(24);

        private int lastDrawnFrame = -1;
        private CellRect lastViewLocal;
        private int lastBandMinZ;
        private bool lastBanded;

        public string Name => "Realistic Rain";
        public bool Active => hostComp != null;
        public bool SuppressTerrain(TerrainDef def) => false;
        public bool SuppressGenericIce => false;
        public bool SuppressGenericSnow => b.SnowPatchesOn && !snowFailed;

        public static RealisticRainCompat TryCreate(RealisticRainBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, float shiftZ)
        {
            if (b == null || map == null || snap == null || cov == null) return null;
            MapComponent host = map.GetComponent(b.compType);
            if (host == null) return null;
            return new RealisticRainCompat(b, map, fr, snap, cov, shiftZ, host);
        }

        private RealisticRainCompat(RealisticRainBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, float shiftZ, MapComponent host)
        {
            this.b = b;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            this.shiftZ = shiftZ;
            this.hostComp = host;
            this.domW = snap.DomainW;
            this.domH = snap.DomainH;

            int n = domW * domH;
            extFactor = new float[n];
            shoreSdPacked = new byte[n];
            PrecomputeExteriorFields();

            ActiveByMap[map] = this;
        }

        private void PrecomputeExteriorFields()
        {
            int wx = snap.widthX, wz = snap.widthZ;
            int n = domW * domH;
            var perlin = new Perlin(0.045, 2.0, 0.5, 3, map.ConstantRandSeed, QualityMode.Medium);
            var waterMask = new bool[n];
            var extBasin = new float[n];
            var extOpen = new bool[n];

            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int physZ = lz + fr.originZ;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    if (snap.InMap(lx, lz))
                    {
                        IntVec3 c = fr.Cell(lx, lz);
                        TerrainDef td = map.terrainGrid.TerrainAt(c);
                        waterMask[idx] = td != null && td.IsWater;
                        extFactor[idx] = td != null ? b.wetnessFactor(td) : 0f;
                        extOpen[idx] = true;
                        continue;
                    }
                    int sIdx = snap.Index(lx, lz);
                    TerrainDef etd = snap.terrainDefs[snap.terrain[sIdx]] ?? TerrainDefOf.Soil;
                    bool blocked = (snap.rock[sIdx] != 0 && snap.rockDefs[snap.rock[sIdx] - 1] != null)
                        || (snap.ruin != null && snap.ruin[sIdx] != 0);
                    waterMask[idx] = etd.IsWater;
                    extFactor[idx] = blocked ? 0f : b.wetnessFactor(etd);
                    extOpen[idx] = !blocked;
                    extBasin[idx] = Mathf.Clamp(1f + 0.85f * (float)perlin.GetValue(lx, 0.0, physZ), 0.35f, 1.8f);
                }
            }

            var dWater = new byte[n];
            var dLand = new byte[n];
            for (int i = 0; i < n; i++)
            {
                dWater[i] = (byte)(waterMask[i] ? 0 : 4);
                dLand[i] = (byte)(waterMask[i] ? 4 : 0);
            }
            PropagateDist4(dWater, domW, domH);
            PropagateDist4(dLand, domW, domH);
            for (int i = 0; i < n; i++)
            {
                float sd = waterMask[i] ? Mathf.Clamp(dLand[i] - 0.5f, 0f, 3f) : Mathf.Clamp(-(dWater[i] - 0.5f), -3f, 0f);
                shoreSdPacked[i] = (byte)Mathf.Clamp(Mathf.RoundToInt((sd + 3f) * (255f / 6f)), 0, 255);
            }

            var perim = new List<CellPair>(3200);
            var sample = new List<CellPair>(4096);
            var extList = new List<ExtOpenCell>(n / 2);
            int openInt = 0;
            int sx = snap.sizeX, sz = snap.sizeZ;
            for (int lz = 0; lz < sz; lz++)
            {
                bool perimZ = lz == 0 || lz == sz - 1;
                bool sampZ = (lz & 3) == 0;
                int row = (lz + wz) * domW;
                for (int lx = 0; lx < sx; lx++)
                {
                    int idx = row + (lx + wx);
                    if (extFactor[idx] > 0f) openInt++;
                    bool perimX = lx == 0 || lx == sx - 1;
                    bool sampX = (lx & 3) == 0;
                    if (!perimX && !perimZ && !(sampX && sampZ)) continue;
                    int mIdx = map.cellIndices.CellToIndex(fr.Cell(lx, lz));
                    var pair = new CellPair { domIdx = idx, mapCellIdx = mIdx };
                    if (perimX || perimZ)
                    {
                        perim.Add(pair);
                    }
                    if (sampX && sampZ && extFactor[idx] > 0.05f) sample.Add(pair);
                }
            }
            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    if (snap.InMap(lx, lz)) continue;
                    int idx = row + dx;
                    if (!extOpen[idx]) continue;
                    int sIdx = snap.Index(lx, lz);
                    extList.Add(new ExtOpenCell
                    {
                        domIdx = idx,
                        factor = extFactor[idx],
                        basin = extBasin[idx],
                        shoreSd = shoreSdPacked[idx],
                        isWater = extFactor[idx] < 0f,
                        polluted = snap.pollution != null && snap.pollution[sIdx],
                    });
                }
            }
            openInteriorCount = Mathf.Max(1, openInt);
            intPerimCells = perim.ToArray();
            intSampleCells = sample.ToArray();
            extOpenCells = extList.ToArray();
        }

        private static void PropagateDist4(byte[] d, int w, int h)
        {
            for (int z = 0; z < h; z++)
            {
                int row = z * w;
                for (int x = 0; x < w; x++)
                {
                    int i = row + x;
                    byte v = d[i];
                    if (v == 0) continue;
                    if (x > 0 && d[i - 1] + 1 < v) v = (byte)(d[i - 1] + 1);
                    if (z > 0 && d[i - w] + 1 < v) v = (byte)(d[i - w] + 1);
                    d[i] = v;
                }
            }
            for (int z = h - 1; z >= 0; z--)
            {
                int row = z * w;
                for (int x = w - 1; x >= 0; x--)
                {
                    int i = row + x;
                    byte v = d[i];
                    if (v == 0) continue;
                    if (x + 1 < w && d[i + 1] + 1 < v) v = (byte)(d[i + 1] + 1);
                    if (z + 1 < h && d[i + w] + 1 < v) v = (byte)(d[i + w] + 1);
                    d[i] = v;
                }
            }
        }

        public void OnCoverageChanged() => lastCovVersion = -1;

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            lastDrawnFrame = Time.frameCount;
            lastViewLocal = view;
            lastBanded = fr.banded;
            lastBandMinZ = fr.banded ? Mathf.RoundToInt(local.m23) : 0;

            if (level > 0 && fr.levelLayout == null) return 0;

            int draws = 0;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            float now = Time.realtimeSinceStartup;

            if (!puddleFailed && b.activeMap != null && b.activeMap() == map)
            {
                int bucket = Find.TickManager.TicksGame / 180;
                bool pOn = b.PuddlesOn;
                float pAmt = b.PuddleAmount;
                bool anyLiveRain = map.weatherManager.RainRate > 0.001f;
                bool forcePuddle = !puddleReady || pOn != lastPuddlesOn || Mathf.Abs(pAmt - lastPuddleAmt) > 0.001f || anyLiveRain != lastAnyLiveRain || (anyExtPuddle && puddleOriginZ != lastBandMinZ);
                float interval = !anyLiveRain && cov != null && cov.anySnow ? 1.2f : 0.50f;
                if (forcePuddle || (bucket != lastPuddleBucket && now - lastPuddleSyncTime >= interval))
                {
                    SyncPuddleTexture(pOn, pAmt, anyLiveRain, forcePuddle);
                    lastPuddleBucket = bucket;
                    lastPuddlesOn = pOn;
                    lastPuddleAmt = pAmt;
                    lastAnyLiveRain = anyLiveRain;
                    lastPuddleSyncTime = now;
                }
                if (anyExtPuddle && puddleMat != null && puddleChunkParts != null)
                {
                    BindBases();
                    RenderTexture reflection = b.reflectionTexture?.Invoke();
                    if (!ReferenceEquals(reflection, boundReflection))
                    {
                        boundReflection = reflection;
                        puddleMat.SetTexture(ReflectionTexId, reflection);
                    }
                    draws += DrawChunks(puddleChunkParts, shifted, drawLayer, vMinX, vMinZ, vMaxX, vMaxZ);
                }
            }

            if (!snowFailed && b.SnowPatchesOn && b.snowMap != null && b.snowMap() == map)
            {
                float snowTot = map.snowGrid.TotalDepth;
                int covVer = cov != null ? cov.version : 0;
                bool hasSnowNow = snowTot > 0.0001f || (cov != null && cov.anySnow);
                bool forceSnow = !snowReady || hasSnowNow != lastHasSnow || (hasSnowNow && snowOriginZ != lastBandMinZ);
                bool snowChanged = covVer != lastCovVersion || Mathf.Abs(snowTot - lastSnowTotal) >= Mathf.Max(1f, openInteriorCount * 0.01f);
                if (forceSnow || (snowChanged && now - lastSnowSyncTime >= 0.40f))
                {
                    SyncSnowTexture(snowTot);
                    lastSnowTotal = snowTot;
                    lastCovVersion = covVer;
                    lastHasSnow = hasSnowNow;
                    lastSnowSyncTime = now;
                }
                if (anyExtSnow && snowMat != null && snowChunkParts != null)
                    draws += DrawChunks(snowChunkParts, shifted, drawLayer, vMinX, vMinZ, vMaxX, vMaxZ);
            }

            return draws;
        }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ) => 0;

        private static int DrawChunks(DrawPart[] parts, in Matrix4x4 shifted, int layer, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            int draws = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                DrawPart p = parts[i];
                if (p.mesh == null) continue;
                if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                Graphics.DrawMesh(p.mesh, shifted, p.mat, layer);
                draws++;
            }
            return draws;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void SyncPuddleTexture(bool puddlesOn, float puddleAmt, bool anyLiveRain, bool force)
        {
            puddleReady = true;
            float[] liveWater = b.getWaterArr?.Invoke(hostComp);
            float[] liveWet = b.getWetArr?.Invoke(hostComp);
            if (liveWater == null || liveWet == null)
            {
                anyExtPuddle = false;
                return;
            }

            if (puddleMat == null)
            {
                if (!InitPuddleResources()) { puddleFailed = true; anyExtPuddle = false; return; }
            }

            RoofGrid rg = map.roofGrid;
            EdificeGrid eg = map.edificeGrid;

            double sumWaterNorm = 0.0, sumWet = 0.0;
            int cntWater = 0, cntWet = 0;
            CellPair[] samples = intSampleCells;
            for (int i = 0; i < samples.Length; i++)
            {
                int mIdx = samples[i].mapCellIdx;
                if (rg.Roofed(mIdx)) continue;
                Building ed = eg[mIdx];
                if (ed != null && ed.def.Fillage == FillCategory.Full) continue;
                float fac = extFactor[samples[i].domIdx];
                sumWet += liveWet[mIdx];
                cntWet++;
                if (puddlesOn)
                {
                    sumWaterNorm += liveWater[mIdx] / fac;
                    cntWater++;
                }
            }

            float avgWet = cntWet > 0 ? Mathf.Clamp01((float)(sumWet / cntWet)) : 0f;
            float avgWaterPerFac = cntWater > 0 ? (float)(sumWaterNorm / cntWater) : 0f;
            bool anyExt = anyLiveRain || avgWet > 0.004f || avgWaterPerFac > 0.004f;
            if (!anyExt)
            {
                anyExtPuddle = false;
                lastWetByte = 0;
                lastWaterByte = 0;
                return;
            }

            byte wetByte = (byte)Mathf.Clamp((int)(avgWet * 255f + 0.5f), 0, 255);
            byte waterByte = (byte)Mathf.Clamp((int)(avgWaterPerFac * 128f + 0.5f), 0, 255);
            int covVer = cov != null ? cov.version : 0;
            if (!force && puddleTex != null && anyExtPuddle
                && Math.Abs(wetByte - lastWetByte) <= 2
                && Math.Abs(waterByte - lastWaterByte) <= 2
                && covVer == lastPuddleCovVer)
            {
                return;
            }
            lastWetByte = wetByte;
            lastWaterByte = waterByte;
            lastPuddleCovVer = covVer;

            if (puddleTex == null)
                puddleTex = new WeatherPass(this, puddleMat, "BTB_RR_PuddleData", out puddlePx);
            puddleOriginZ = lastBandMinZ;
            CellPair[] perim = intPerimCells;
            for (int i = 0; i < perim.Length; i++)
            {
                int idx = perim[i].domIdx;
                int mIdx = perim[i].mapCellIdx;
                float wVal = puddlesOn ? liveWater[mIdx] : 0f;
                float wetVal = liveWet[mIdx];
                float fac = extFactor[idx];
                Building ed = eg[mIdx];
                bool open = !(ed != null && ed.def.Fillage == FillCategory.Full) && !rg.Roofed(mIdx);
                byte rB = (byte)Mathf.Clamp((int)(wVal * 255f + 0.5f), 0, 255);
                byte gB = (byte)Mathf.Clamp((int)(wetVal * 255f + 0.5f), 0, 255);
                byte bB = (byte)(open && fac < 0f ? 255 : 0);
                byte aB = (byte)(open && fac != 0f ? 255 : 0);
                puddlePx[i] = new Color32(rB, gB, bB, aB);
            }

            puddleTex.Refresh(puddlePx, snap.widthX, snap.widthZ - lastBandMinZ,
                new Vector4(puddlesOn ? Mathf.Max(0f, avgWaterPerFac) : 0f, wetByte / 255f,
                    Mathf.Clamp(0.35f + 0.65f * puddleAmt, 0.4f, 1f), 0));
            anyExtPuddle = puddleChunkParts.Length != 0;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void SyncSnowTexture(float snowTotal)
        {
            snowReady = true;
            if (snowTotal <= 0.0001f && !cov.anySnow)
            {
                anyExtSnow = false;
                return;
            }
            if (snowMat == null)
            {
                if (!InitSnowResources()) { snowFailed = true; anyExtSnow = false; return; }
            }

            if (snowTex == null)
                snowTex = new WeatherPass(this, snowMat, "BTB_RR_SnowData", out snowPx);
            snowOriginZ = lastBandMinZ;
            SnowGrid sg = map.snowGrid;
            RoofGrid rg = map.roofGrid;
            EdificeGrid eg = map.edificeGrid;
            bool hasPol = ModsConfig.BiotechActive && map.pollutionGrid != null && map.pollutionGrid.TotalPollution > 0;
            CellPair[] perim = intPerimCells;
            for (int i = 0; i < perim.Length; i++)
            {
                int idx = perim[i].domIdx;
                int mIdx = perim[i].mapCellIdx;
                Building ed = eg[mIdx];
                bool eligible = !(ed != null && ed.def.Fillage == FillCategory.Full) && !rg.Roofed(mIdx);
                float d = eligible ? Mathf.Clamp01(sg.GetDepth(map.cellIndices.IndexToCell(mIdx))) : 0f;
                byte rB = (byte)Mathf.Clamp((int)(d * 255f + 0.5f), 0, 255);
                byte gB = (byte)(hasPol && map.pollutionGrid.IsPolluted(map.cellIndices.IndexToCell(mIdx)) ? 255 : 0);
                snowPx[i] = new Color32(rB, gB, (byte)(eligible ? 255 : 0), shoreSdPacked[idx]);
            }

            bool useCov = cov.anySnow;
            float fallback = useCov ? 0f : Mathf.Clamp01(snowTotal / openInteriorCount);
            anyExtSnow = extOpenCells.Length != 0 && (useCov || fallback >= 0.5f / 255f);
            if (!anyExtSnow) return;
            snowTex.Refresh(snowPx, snap.widthX, snap.widthZ - lastBandMinZ,
                new Vector4(-1f, useCov ? -1f : fallback, 0f, 0f));
        }

        private static readonly Dictionary<string, Shader> atlasShaders = new Dictionary<string, Shader>();

        private static Shader WeatherAtlasShader(string name)
        {
            if (atlasShaders.TryGetValue(name, out Shader shader)) return shader;
            ShaderDef def = DefDatabase<ShaderDef>.GetNamedSilentFail(name);
            if (def?.shaderProgram == null || !ShaderContract.Supports(name, "_MapSize", "_DataTex")) return null;

            var program = (Waylith.Rendering.ShaderProgramDefinition)AccessTools.Method(typeof(object), "MemberwiseClone")
                .Invoke(def.shaderProgram, null);
            program.textureWrapOverrides = program.textureWrapOverrides == null
                ? new Dictionary<string, Waylith.Rendering.TextureWrapMode>()
                : new Dictionary<string, Waylith.Rendering.TextureWrapMode>(program.textureWrapOverrides);
            program.textureWrapOverrides["_DataTex"] = Waylith.Rendering.TextureWrapMode.Repeat;
            string key = "BTB_" + name + "_Atlas";
            var variant = Waylith.Rendering.ShaderRegistry.Register(new Waylith.Rendering.Shader(
                key, key, program, def.shaderKeywords, null, program.ToPipelineState(), null));
            shader = Shader.ForDef(key, variant);
            atlasShaders.Add(name, shader);
            return shader;
        }


        private bool InitPuddleResources()
        {
            Shader sh = WeatherAtlasShader("RR_Puddle");
            if (sh == null) return false;
            puddleMat = new Material(sh) { name = "BTB_RR_Puddles", renderQueue = 2400, color = Color.white };
            puddleChunkParts = BuildEligibilityMesh(puddleMat, "BTB_RR_PuddleMask", puddles: true);
            return true;
        }

        private bool InitSnowResources()
        {
            Material src = b.SourceSnowMat;
            Shader shader = WeatherAtlasShader("RR_Snow");
            if (src == null || shader == null) return false;
            snowMat = new Material(src) { name = "BTB_RR_Snow", shader = shader, renderQueue = 2402 };
            snowChunkParts = BuildEligibilityMesh(snowMat, "BTB_RR_SnowMask", puddles: false);
            return true;
        }

        private Texture2D terrainData, paddedBases;
        private Color32[] boundBases, baseBuffer;
        private Texture2D nativeBases;
        private Mesh packTriangle;
        private int hardHeight => Math.Max(map.Size.z, domH + 2);
        private int atlasWidth => domW + 4;
        private int atlasHeight => hardHeight + domH + 2;

        private void BindBases()
        {
            if (hardHeight == map.Size.z && b.baseTexture != null)
            {
                var source = b.baseTexture();
                if (!ReferenceEquals(nativeBases, source))
                {
                    nativeBases = source;
                    puddleMat.SetTexture("_RR_BaseTex", source);
                }
                return;
            }
            Color32[] bases = b.basePixels?.Invoke();
            if (bases == null || ReferenceEquals(bases, boundBases) || bases.Length != map.Size.x * map.Size.z) return;
            if (paddedBases == null)
                paddedBases = new Texture2D(map.Size.x, hardHeight, TextureFormat.RGBA32, false, true)
                    { name = "BTB_RR_Bases", filterMode = FilterMode.Point };
            baseBuffer ??= new Color32[map.Size.x * hardHeight];
            Array.Copy(bases, baseBuffer, bases.Length);
            paddedBases.SetPixels32(baseBuffer);
            paddedBases.Apply(false, false);
            puddleMat.SetTexture("_RR_BaseTex", paddedBases);
            boundBases = bases;
        }

        private void InitPack()
        {
            if (terrainData != null) return;
            var cells = new Color32[domW * domH];
            for (int i = 0; i < cells.Length; i++) cells[i].a = shoreSdPacked[i];
            foreach (ref readonly ExtOpenCell cell in extOpenCells.AsSpan())
            {
                int scale = Mathf.Clamp(Mathf.RoundToInt(cell.factor * cell.basin * 8192f), 0, 65535);
                int flags = 1 | (cell.isWater ? 2 : 0) | (cell.polluted ? 4 : 0) | (cell.factor != 0f ? 8 : 0);
                cells[cell.domIdx] = new Color32((byte)scale, (byte)(scale >> 8), (byte)flags, cell.shoreSd);
            }
            for (int i = 0; i < intPerimCells.Length; i++)
                cells[intPerimCells[i].domIdx] = new Color32((byte)i, (byte)(i >> 8), 255, 0);
            terrainData = new Texture2D(domW, domH, TextureFormat.RGBA32, false, true)
                { name = "BTB_RR_Terrain", filterMode = FilterMode.Point };
            terrainData.SetPixels32(cells);
            terrainData.Apply(false, true);
            packTriangle = new Mesh { name = "BTB_RR_Pack" };
            packTriangle.vertices = new[] { new Vector3(-1,-1,0), new Vector3(3,-1,0), new Vector3(-1,3,0) };
            packTriangle.triangles = new[] { 0, 1, 2 };
        }

        private sealed class PackFeature : Waylith.Rendering.IRenderFeature, IDisposable
        {
            public readonly Waylith.Rendering.RenderTextureDrawFeature draws;
            public readonly List<Waylith.Rendering.RenderTexture> targets = new(2);

            public PackFeature()
            {
                var app = Waylith.EngineApplication.Instance;
                draws = new Waylith.Rendering.RenderTextureDrawFeature(app.GraphicsDevice, app.RenderContext);
                app.FrameRenderer.InsertFeature(0, this);
            }

            public bool IsActive => draws.IsActive;
            public IReadOnlyList<Waylith.Rendering.IRenderPass> Passes => draws.Passes;
            public object CaptureFrame(in Waylith.Rendering.FrameTiming timing) => draws.CaptureFrame(in timing);
            public void OnRenderTargetRebuilt(Waylith.Graphics.IRenderTarget target) => draws.OnRenderTargetRebuilt(target);

            public void Dispose()
            {
                foreach (var target in targets) target.Dispose();
                targets.Clear();
                draws.Dispose();
            }
        }

        private PackFeature packFeature;

        private sealed class WeatherPass : IDisposable
        {
            private readonly Waylith.Rendering.RenderTexture target;
            private readonly Waylith.Rendering.Texture2D view;
            private readonly Waylith.Rendering.RenderTextureBatch batch;
            private readonly Material pack;
            private readonly Texture2D edge;
            private Color32[] uploaded;
            private readonly Mesh triangle;
            public WeatherPass(RealisticRainCompat owner, Material destination, string label, out Color32[] pixels)
            {
                owner.InitPack();
                triangle = owner.packTriangle;
                pixels = new Color32[owner.intPerimCells.Length];
                edge = new Texture2D(pixels.Length, 1, TextureFormat.RGBA32, false, true)
                    { name = label + "_Edge", filterMode = FilterMode.Point };
                bool snow = destination == owner.snowMat;
                int width = owner.atlasWidth, height = snow ? owner.domH + 4 : owner.atlasHeight;
                target = new Waylith.Rendering.RenderTexture(width, height, depthFormat: Brutal.VulkanApi.VkFormat.D32SFloat,
                    wrap: Waylith.Rendering.RenderTextureWrap.Repeat, name: label);
                target.Create();
                owner.packFeature ??= new PackFeature();
                owner.packFeature.targets.Add(target);
                batch = owner.packFeature.draws.CreateBatch(target);
                var identity = System.Numerics.Matrix4x4.Identity;
                batch.View = new Waylith.Rendering.CameraView(identity, identity, identity, -1);
                view = Waylith.Rendering.Texture2D.CreateUnbacked(width, height);
                view.GpuResource = target.Color;
                view.wrapMode = Waylith.Rendering.TextureWrapMode.Repeat;
                destination.engineMaterial.SetTexture(DataTexId, view);
                destination.SetVector(MapSizeId, new Vector4(owner.map.Size.x, snow ? height : owner.hardHeight, 1f / width, 1f / height));
                pack = new Material(ShaderDatabase.LoadShader("BTB_WeatherPack"));
                pack.SetTexture("_TerrainData", owner.terrainData);
                pack.SetTexture("_Coverage", owner.cov.tex);
                pack.SetTexture("_Edge", edge);
            }

            public void Refresh(Color32[] pixels, int wx, int wz, Vector4 weather)
            {
                // Coverage and weather can change independently of the perimeter.
                if (uploaded == null || !System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan())
                    .SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(uploaded.AsSpan())))
                {
                    edge.SetPixels32(pixels);
                    edge.Apply(false, false);
                    uploaded ??= new Color32[pixels.Length];
                    pixels.CopyTo(uploaded, 0);
                }
                pack.SetVector("_Region", new Vector4(wx, wz % target.Height, target.Width, target.Height));
                pack.SetVector("_Weather", weather);
                batch.Reset();
                batch.DrawMesh(triangle.EngineMesh, System.Numerics.Matrix4x4.Identity, pack.engineMaterial, 0, 0);
                batch.Submit();
            }

            public void Dispose()
            {
                view.GpuResource = null;
                view.Dispose();
                UnityEngine.Object.Destroy(pack);
                UnityEngine.Object.Destroy(edge);
            }
        }

        private DrawPart[] BuildEligibilityMesh(Material mat, string name, bool puddles)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            float y = Altitudes.AltitudeFor(AltitudeLayer.Terrain) + 0.01f;

            int i = 0;
            while (i < extOpenCells.Length)
            {
                ref ExtOpenCell start = ref extOpenCells[i++];
                if (puddles && start.factor == 0f) continue;
                int row = start.domIdx / domW;
                int end = start.domIdx;
                while (i < extOpenCells.Length && extOpenCells[i].domIdx == end + 1
                    && extOpenCells[i].domIdx / domW == row && (!puddles || extOpenCells[i].factor != 0f))
                    end = extOpenCells[i++].domIdx;

                float x0 = start.domIdx % domW - snap.widthX;
                float x1 = end % domW - snap.widthX + 1;
                float z = row - snap.widthZ + shiftZ;
                int v = vertices.Count;
                vertices.Add(new Vector3(x0, y, z));
                vertices.Add(new Vector3(x0, y, z + 1));
                vertices.Add(new Vector3(x1, y, z + 1));
                vertices.Add(new Vector3(x1, y, z));
                triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
                triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
            }
            if (triangles.Count == 0) return Array.Empty<DrawPart>();
            var mesh = new Mesh { name = name };
            if (vertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return new[] { new DrawPart { mesh = mesh, mat = mat,
                minX = -snap.widthX, maxX = snap.sizeX + snap.widthX,
                minZ = -snap.widthZ, maxZ = snap.sizeZ + snap.widthZ } };
        }



        public static void WorldOverlayPostfix(Map map, Material mat, float altitude, int layer)
        {
            if (map == null || mat == null || map != Find.CurrentMap || !BorderMod.Settings.display) return;
            RealisticRainBinding rb = Integrations.RealisticRain;
            if (rb == null) return;
            Shader sh = mat.shader;
            if (sh != rb.rrRainShader && sh != rb.rrSnowfallShader) return;
            if (!ActiveByMap.TryGetValue(map, out RealisticRainCompat rr)) return;
            rr.DrawExteriorWeatherPlane(mat, altitude, layer);
        }

        private void DrawExteriorWeatherPlane(Material mat, float altitude, int layer)
        {
            if (Patch_DrawClippers.InteriorNow(map)) return;
            if (!ResolveVisibleExterior(out int vMinX, out int vMinZ, out int vMaxX, out int vMaxZ, out int bandMinZ))
                return;

            if (vMinX >= vMaxX || vMinZ >= vMaxZ) return;
            Mesh ring = fr.banded
                ? GetOrUpdateWeatherRing(vMinX, vMinZ, vMaxX, vMaxZ, bandMinZ)
                : GetOrUpdateWeatherRing(-snap.widthX, -snap.widthZ, snap.sizeX + snap.widthX, snap.sizeZ + snap.widthZ, 0);
            if (ring == null || ring.vertexCount == 0) return;

            Graphics.DrawMesh(ring, Matrix4x4.TRS(new Vector3(0f, altitude, 0f), Quaternion.identity, Vector3.one), mat, layer);
            BtbStats.drawCalls++;
        }

        private bool ResolveVisibleExterior(out int minX, out int minZ, out int maxX, out int maxZ, out int bandMinZ)
        {
            if (Time.frameCount - lastDrawnFrame <= 1)
            {
                bandMinZ = lastBandMinZ;
                CellRect lv = lastViewLocal;
                if (lv.minX < 0 || lv.maxX >= snap.sizeX || lv.minZ < 0 || lv.maxZ >= snap.sizeZ)
                {
                    minX = Mathf.Max(lv.minX - 2, -snap.widthX);
                    maxX = Mathf.Min(lv.maxX + 3, snap.sizeX + snap.widthX);
                    minZ = Mathf.Max(lv.minZ - 2, -snap.widthZ) + bandMinZ;
                    maxZ = Mathf.Min(lv.maxZ + 3, snap.sizeZ + snap.widthZ) + bandMinZ;
                    return true;
                }
            }

            minX = minZ = maxX = maxZ = bandMinZ = 0;
            CameraDriver cd = Find.CameraDriver;
            if (cd == null) return false;
            if (fr.banded)
            {
                if (!Patch_DrawClippers.HandlesBandCurtain(map)) return false;
                LevelBands.Shown(map, fr, out _, out bandMinZ, out _);
            }
            CellRect cv = fr.banded ? Patch_DrawClippers.UnclippedViewRect() : cd.CurrentViewRect;
            int lx0 = cv.minX, lx1 = cv.maxX;
            int lz0 = cv.minZ - bandMinZ, lz1 = cv.maxZ - bandMinZ;
            if (lx0 >= 0 && lx1 < snap.sizeX && lz0 >= 0 && lz1 < snap.sizeZ) return false;

            minX = Mathf.Max(lx0 - 2, -snap.widthX);
            maxX = Mathf.Min(lx1 + 3, snap.sizeX + snap.widthX);
            minZ = Mathf.Max(lz0 - 2, -snap.widthZ) + bandMinZ;
            maxZ = Mathf.Min(lz1 + 3, snap.sizeZ + snap.widthZ) + bandMinZ;
            return true;
        }

        private Mesh GetOrUpdateWeatherRing(int vx0, int vz0, int vx1, int vz1, int bandMinZ)
        {
            int mapW = map.Size.x, mapH = map.Size.z;
            if (weatherRing != null && vx0 == wrMinX && vz0 == wrMinZ && vx1 == wrMaxX && vz1 == wrMaxZ
                && 0 == wrBandMinZ && mapH == wrBandMaxZ)
                return weatherRing;

            wrMinX = vx0; wrMinZ = vz0; wrMaxX = vx1; wrMaxZ = vz1;
            wrBandMinZ = 0; wrBandMaxZ = mapH;

            wVerts.Clear();
            wTris.Clear();
            if (vx0 < 0) AddQuad(vx0, vz0, Mathf.Min(vx1, 0), vz1);
            if (vx1 > mapW) AddQuad(Mathf.Max(vx0, mapW), vz0, vx1, vz1);
            int mx0 = Mathf.Max(vx0, 0), mx1 = Mathf.Min(vx1, mapW);
            if (mx0 < mx1)
            {
                if (vz0 < 0) AddQuad(mx0, vz0, mx1, Mathf.Min(vz1, 0));
                if (vz1 > mapH) AddQuad(mx0, Mathf.Max(vz0, mapH), mx1, vz1);
            }

            if (weatherRing == null) weatherRing = new Mesh { name = "BTB_RR_WeatherRing" };
            else weatherRing.Clear();
            weatherRing.SetVertices(wVerts);
            weatherRing.SetTriangles(wTris, 0);
            weatherRing.RecalculateBounds();
            return weatherRing;
        }

        private void AddQuad(float x0, float z0, float x1, float z1)
        {
            if (x1 <= x0 || z1 <= z0) return;
            int i = wVerts.Count;
            wVerts.Add(new Vector3(x0, 0f, z0));
            wVerts.Add(new Vector3(x0, 0f, z1));
            wVerts.Add(new Vector3(x1, 0f, z1));
            wVerts.Add(new Vector3(x1, 0f, z0));
            wTris.Add(i); wTris.Add(i + 1); wTris.Add(i + 2);
            wTris.Add(i); wTris.Add(i + 2); wTris.Add(i + 3);
        }

        public void Dispose()
        {
            if (ActiveByMap.TryGetValue(map, out var cur) && cur == this)
                ActiveByMap.Remove(map);
            DestroyParts(ref puddleChunkParts);
            DestroyParts(ref snowChunkParts);
            if (puddleMat != null) { UnityEngine.Object.Destroy(puddleMat); puddleMat = null; }
            if (snowMat != null) { UnityEngine.Object.Destroy(snowMat); snowMat = null; }
            if (packFeature != null) Waylith.EngineApplication.Instance.FrameRenderer.RemoveFeature(packFeature);
            packFeature = null;
            puddleTex?.Dispose();
            snowTex?.Dispose();
            puddleTex = snowTex = null;
            if (terrainData != null) UnityEngine.Object.Destroy(terrainData);
            if (packTriangle != null) UnityEngine.Object.Destroy(packTriangle);
            if (paddedBases != null) UnityEngine.Object.Destroy(paddedBases);
            if (weatherRing != null) { UnityEngine.Object.Destroy(weatherRing); weatherRing = null; }
        }

        private static void DestroyParts(ref DrawPart[] parts)
        {
            if (parts == null) return;
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].mesh != null) UnityEngine.Object.Destroy(parts[i].mesh);
            parts = null;
        }
    }
}
