using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public sealed class RealisticWaterBinding
    {
        public readonly Type compType;
        public readonly Type snapshotType;
        public readonly Type resultType;
        public readonly Type matInfoType;
        public readonly Type settingsType;
        public readonly Func<TerrainDef, bool> ours;
        public readonly Func<TerrainDef, bool> isHotSpring;
        public readonly Func<TerrainDef, bool> puddle;
        public readonly MethodInfo buildWorker;
        public readonly MethodInfo snapshotBlends;
        public readonly MethodInfo getPlantArt;
        public readonly MethodInfo packFbmAlpha;
        public readonly MethodInfo tintMethod;
        internal readonly Func<MapComponent, TerrainDef, bool> softTerrain;
        internal delegate byte[] TideSolver(byte[] kind, bool[] sea, bool[] tide, byte[] river,
            bool[] seaMask, bool[] blocked, bool[] floodBlocked, bool[] bridged, int width, int height);
        internal delegate bool[] GapSolver(byte[] kind, bool[] sea, bool[] tide, byte[] river,
            bool[] blocked, int width, int height);
        internal readonly TideSolver tideFields;
        internal readonly GapSolver gapMethod;
        [ThreadStatic] private static BankSelection bankSelection;
        private sealed record BankSelection(object Snapshot, TerrainDef Bank, TerrainDef Alt, Color Color, Color AltColor);
        private static FieldInfo stateSnapshot, stateBank, stateAlt, stateColor, stateAltColor;
        private static bool bankHookInstalled;
        public readonly Func<MapComponent, bool> hasBuiltOnce, anyMarshProp, isMapFlooding;
        public readonly Func<MapComponent, float> marshMistLevel, seasonShown, getMarshBiome;
        public readonly Func<MapComponent, Vector4> computeParams, computeExtra, computeStorm, computeWaveDir, computeBandInfo;
        public readonly Func<object, float> getWaveSpeed, getWaveRandomness;
        public readonly Func<object, bool> getShadows;
        public readonly FieldInfo settingsField;
        public readonly FieldInfo fRockCols, fHasSeaDir, fSeaDir;
        public readonly FieldInfo fBankDef, fAltDef, fStoneDef, fBankColor, fBankColor2, fRiverHalf, fRiverDepth, fKindC, fPvC, fPbC, fBsdC, fSeaRock, fSea, fField, fStoneTint, fPpC, fPlumeReach, fMarshC, fToxTex, fTidePx, fShorePx;
        public readonly FieldInfo sRocks, sLogs, sKeepVanillaPlants, sReeds, sMarshPlants, sLakePlants, sSeaStacks, sShoreShaping;
        private readonly FieldInfo fSrcBankMat, fSrcStillMat, fSrcRiverMat, fSrcFloodMat, fSrcPlumeMat, fSrcMarshMistMat, fSrcFireflyMat;
        public Material SrcBankMat => fSrcBankMat?.GetValue(null) as Material;
        public Material SrcStillMat => fSrcStillMat?.GetValue(null) as Material;
        public Material SrcRiverMat => fSrcRiverMat?.GetValue(null) as Material;
        public Material SrcFloodMat => fSrcFloodMat?.GetValue(null) as Material;
        public Material SrcPlumeMat => fSrcPlumeMat?.GetValue(null) as Material;
        public Material SrcMarshMistMat => fSrcMarshMistMat?.GetValue(null) as Material;
        public Material SrcFireflyMat => fSrcFireflyMat?.GetValue(null) as Material;
        public readonly FieldInfo paMats, paSize, paSlots, paKeep, paWind;
        public readonly FieldInfo smVerts, smColors, smTris;

        internal readonly Action<float[], int, int, int, int, float[]> blurSlice;

        public static RealisticWaterBinding Create()
        {
            Type comp = GenTypes.GetTypeInAnyAssembly("RealisticRivers.MapComponent_Rivers");
            Type mod = GenTypes.GetTypeInAnyAssembly("RealisticRivers.RealisticRiversMod");
            Type bankLayer = GenTypes.GetTypeInAnyAssembly("RealisticRivers.SectionLayer_RiverBank");
            Type mistLayer = GenTypes.GetTypeInAnyAssembly("RealisticRivers.SectionLayer_MarshMist");
            Type flyLayer = GenTypes.GetTypeInAnyAssembly("RealisticRivers.SectionLayer_Fireflies");
            Type shadowT = GenTypes.GetTypeInAnyAssembly("RealisticRivers.ShadowMesh");
            if (comp == null || mod == null || bankLayer == null) return null;

            Type snapT = comp.GetNestedType("BuildSnapshot", BindingFlags.Public | BindingFlags.NonPublic);
            Type resT = comp.GetNestedType("BuildResult", BindingFlags.Public | BindingFlags.NonPublic);
            Type matInfoT = comp.GetNestedType("TerrainMatInfo", BindingFlags.Public | BindingFlags.NonPublic);
            Type plantArtT = comp.GetNestedType("PlantArt", BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo setField = AccessTools.Field(mod, "Settings");
            MethodInfo bw = AccessTools.Method(comp, "BuildWorker", snapT == null ? null : new[] { snapT });
            MethodInfo oursM = AccessTools.Method(comp, "Ours", new[] { typeof(TerrainDef) });
            if (snapT == null || resT == null || matInfoT == null || setField == null || bw == null || oursM == null) return null;

            var binding = new RealisticWaterBinding(comp, snapT, resT, matInfoT, plantArtT, shadowT, setField, bankLayer, mistLayer, flyLayer, bw, oursM);
            if (Integrations.TrueLevels != null)
            {
                MethodInfo findBands = AccessTools.Method(comp, "FindAasbBands");
                if (findBands != null && findBands.ReturnType == typeof((int, int)[]))
                {
                    var hooks = Integrations.Hooks("realisticwater");
                    try { hooks.Patch(findBands, postfix: new HarmonyMethod(typeof(RealisticWaterBinding), nameof(TrueLevelsBandsPostfix))); }
                    catch (Exception e) { Integrations.Rollback(hooks); BtbLog.WarnOnce("Realistic Water True Levels bands hook skipped.", e); }
                }
            }
            BindBankSelection(comp);
            return binding;
        }

        private static void TrueLevelsBandsPostfix(MapComponent __instance, ref (int minZ, int maxZ)[] __result)
        {
            if (__result != null) return;
            TrueLevelsBinding tl = Integrations.TrueLevels;
            Map map = __instance?.map;
            object layout = map == null ? null : tl?.layoutOf(map);
            if (layout == null) return;
            var list = new List<(int, int)>();
            int z = map.Size.z;
            for (int lv = tl.minLevel(layout); lv <= tl.maxLevel(layout); lv++)
            {
                tl.bandRows(layout, lv, out int lo, out int hi);
                if (lo < 0 || hi < lo || hi >= z) continue;
                list.Add((lo, hi));
            }
            if (list.Count <= 1) return;
            list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            __result = list.ToArray();
        }

        private RealisticWaterBinding(Type comp, Type snapT, Type resT, Type matInfoT, Type plantArtT, Type shadowT,
            FieldInfo setField, Type bankLayer, Type mistLayer, Type flyLayer, MethodInfo bw, MethodInfo oursM)
        {
            compType = comp;
            snapshotType = snapT;
            resultType = resT;
            matInfoType = matInfoT;
            settingsField = setField;
            settingsType = setField.FieldType;
            buildWorker = bw;
            ValidateWorker(bw, snapT, resT);
            BindSnapshot(snapT, matInfoT);
            miHasG = RequireField(matInfoT, typeof(bool), "hasGraphic");
            miHasM = RequireField(matInfoT, typeof(bool), "hasMat");
            miTexId = RequireField(matInfoT, typeof(int), "texId");
            miColor = RequireField(matInfoT, typeof(Color), "color");
            blurSlice = AccessTools.Method(comp, "BlurSlice", new[] { typeof(float[]), typeof(int), typeof(int), typeof(int), typeof(int), typeof(float[]) })
                ?.CreateDelegate<Action<float[], int, int, int, int, float[]>>() ?? throw new MissingMethodException(comp.FullName, "BlurSlice");
            ours = (Func<TerrainDef, bool>)Delegate.CreateDelegate(typeof(Func<TerrainDef, bool>), oursM);
            MethodInfo hsM = AccessTools.Method(comp, "IsHotSpring", new[] { typeof(TerrainDef) });
            if (hsM != null) isHotSpring = (Func<TerrainDef, bool>)Delegate.CreateDelegate(typeof(Func<TerrainDef, bool>), hsM);
            MethodInfo pudM = AccessTools.Method(comp, "Puddle", new[] { typeof(TerrainDef) });
            if (pudM != null) puddle = (Func<TerrainDef, bool>)Delegate.CreateDelegate(typeof(Func<TerrainDef, bool>), pudM);

            snapshotBlends = AccessTools.Method(comp, "SnapshotBlends");
            getPlantArt = AccessTools.Method(comp, "GetPlantArt", new[] { typeof(int) });
            packFbmAlpha = AccessTools.Method(comp, "PackFbmAlpha", new[] { typeof(Texture2D) });
            tintMethod = AccessTools.Method(comp, "Tint", new[] { typeof(int) });
            MethodInfo soft = AccessTools.Method(comp, "Soft", new[] { typeof(TerrainDef) });
            if (soft != null)
            {
                var mapComponent = Expression.Parameter(typeof(MapComponent));
                var terrain = Expression.Parameter(typeof(TerrainDef));
                softTerrain = Expression.Lambda<Func<MapComponent, TerrainDef, bool>>(
                    Expression.Call(Expression.Convert(mapComponent, comp), soft, terrain), mapComponent, terrain).Compile();
            }
            tideFields = AccessTools.Method(comp, "TideFields", new[] { typeof(byte[]), typeof(bool[]), typeof(bool[]), typeof(byte[]), typeof(bool[]), typeof(bool[]), typeof(bool[]), typeof(bool[]), typeof(int), typeof(int) })?.CreateDelegate<TideSolver>();
            gapMethod = AccessTools.Method(comp, "Gap", new[] { typeof(byte[]), typeof(bool[]), typeof(bool[]), typeof(byte[]), typeof(bool[]), typeof(int), typeof(int) })?.CreateDelegate<GapSolver>();

            computeParams = CompileCall<Vector4>(comp, "ComputeMapParamsVector");
            computeExtra = CompileCall<Vector4>(comp, "ComputeMapExtraVector");
            computeStorm = CompileCall<Vector4>(comp, "ComputeMapStormVector");
            computeWaveDir = CompileCall<Vector4>(comp, "ComputeMapWaveDirVector");
            computeBandInfo = CompileCall<Vector4>(comp, "ComputeBandInfoVector");
            getMarshBiome = CompileCall<float>(comp, "GetMarshBiome");
            hasBuiltOnce = CompileProp<bool>(comp, "HasBuiltOnce");
            anyMarshProp = CompileProp<bool>(comp, "AnyMarsh");
            isMapFlooding = CompileProp<bool>(comp, "IsMapFlooding");
            marshMistLevel = CompileProp<float>(comp, "MarshMistLevel");
            seasonShown = CompileField<MapComponent, float>(comp, "seasonShown");
            getWaveSpeed = CompileField<object, float>(settingsType, "waveSpeed");
            getWaveRandomness = CompileField<object, float>(settingsType, "waveRandomness");
            getShadows = CompileField<object, bool>(settingsType, "shadows");

            fRockCols = AccessTools.Field(comp, "rockCols");
            fHasSeaDir = AccessTools.Field(comp, "hasSeaDir");
            fSeaDir = AccessTools.Field(comp, "seaDir");
            fBankDef = AccessTools.Field(comp, "BankDef");
            fAltDef = AccessTools.Field(comp, "altDef");
            fStoneDef = AccessTools.Field(comp, "stoneDef");
            fBankColor = AccessTools.Field(comp, "bankColor");
            fBankColor2 = AccessTools.Field(comp, "bankColor2");
            fRiverHalf = AccessTools.Field(comp, "riverHalf");
            fRiverDepth = AccessTools.Field(comp, "riverDepth");
            fKindC = AccessTools.Field(comp, "kindC");
            fPvC = AccessTools.Field(comp, "pvC");
            fPbC = AccessTools.Field(comp, "pbC");
            fBsdC = AccessTools.Field(comp, "bsdC");
            fSea = AccessTools.Field(comp, "sea");
            fSeaRock = AccessTools.Field(comp, "seaRock");
            fField = AccessTools.Field(comp, "field");
            fStoneTint = AccessTools.Field(comp, "stoneTint");
            fPpC = AccessTools.Field(comp, "ppC");
            fPlumeReach = AccessTools.Field(comp, "plumeReach");
            fMarshC = AccessTools.Field(comp, "marshC");
            fToxTex = AccessTools.Field(comp, "toxTex");
            fTidePx = AccessTools.Field(comp, "tidePx");
            fShorePx = AccessTools.Field(comp, "shorePx");

            sRocks = AccessTools.Field(settingsType, "rocks");
            sLogs = AccessTools.Field(settingsType, "logs");
            sKeepVanillaPlants = AccessTools.Field(settingsType, "keepVanillaPlants");
            sReeds = AccessTools.Field(settingsType, "reeds");
            sMarshPlants = AccessTools.Field(settingsType, "marshPlants");
            sLakePlants = AccessTools.Field(settingsType, "lakePlants");
            sSeaStacks = AccessTools.Field(settingsType, "seaStacks");
            sShoreShaping = AccessTools.Field(settingsType, "shoreShaping");

            fSrcBankMat = AccessTools.Field(bankLayer, "Mat");
            fSrcStillMat = AccessTools.Field(bankLayer, "StillMat");
            fSrcRiverMat = AccessTools.Field(bankLayer, "RiverFloodMat");
            fSrcFloodMat = AccessTools.Field(bankLayer, "FloodMat");
            fSrcPlumeMat = AccessTools.Field(bankLayer, "PlumeMat");
            fSrcMarshMistMat = mistLayer == null ? null : AccessTools.Field(mistLayer, "Mat");
            fSrcFireflyMat = flyLayer == null ? null : AccessTools.Field(flyLayer, "Mat");

            if (plantArtT != null)
            {
                paMats = AccessTools.Field(plantArtT, "mats");
                paSize = AccessTools.Field(plantArtT, "size");
                paSlots = AccessTools.Field(plantArtT, "slots");
                paKeep = AccessTools.Field(plantArtT, "keep");
                paWind = AccessTools.Field(plantArtT, "wind");
            }
            if (shadowT != null)
            {
                smVerts = AccessTools.Field(shadowT, "verts");
                smColors = AccessTools.Field(shadowT, "colors");
                smTris = AccessTools.Field(shadowT, "tris");
            }
        }

        private readonly Dictionary<string, FieldInfo> inputs = new(StringComparer.Ordinal);

        internal static void ValidateWorker(MethodInfo worker, Type snapshot, Type result)
        {
            if (!worker.IsStatic || worker.ReturnType != result || worker.GetParameters() is not [{ ParameterType: var input }] || input != snapshot)
                throw new InvalidOperationException($"Incompatible Realistic Water worker: {worker}");
            RequireFields(result, typeof(bool), "anyWater", "anyRiver", "anyStill", "anyMarsh");
            RequireFields(result, typeof(byte[]), "kind");
            RequireFields(result, typeof(Color32[]), "pf", "pv", "pc", "pb", "pd");
        }

        private static FieldInfo RequireField(Type owner, Type type, string name)
        {
            FieldInfo field = owner.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field?.FieldType != type) throw new MissingFieldException(owner.FullName, $"{name} ({type.Name})");
            return field;
        }

        private static void RequireFields(Type owner, Type type, params string[] names)
        {
            foreach (string name in names) RequireField(owner, type, name);
        }

        internal readonly FieldInfo miHasG, miHasM, miTexId, miColor;

        private void BindSnapshot(Type snapshot, Type info)
        {
            void Bind(Type type, params string[] names)
            {
                foreach (string name in names)
                {
                    var f = RequireField(snapshot, type, name);
                    if (f.IsInitOnly) throw new InvalidOperationException($"Read-only Realistic Water input {f.Name}");
                    inputs.Add(f.Name, f);
                }
            }
            Bind(typeof(int), "sx", "sz", "n", "seed", "worldSeed", "neighborSig", "pad", "psx", "psz");
            Bind(typeof(float), "shadowY", "mapRiverWidth", "biomePlantDensity");
            Bind(typeof(bool), "isRimExodus", "settingRocks", "settingLogs", "settingReeds", "settingMarshPlants", "settingLakePlants", "settingSeaStacks");
            Bind(typeof(Vector2), "syncedSeaDir");
            Bind(typeof(Color[]), "rockCols");
            Bind(typeof(TerrainDef[]), "topT", "baseT");
            Bind(typeof(bool[]), "hasFoundation", "hasEdifice", "isNaturalRock", "hasPlant", "isTree", "isFloored", "isVoid");
            Bind(typeof(float[]), "riverFlowMap");
            Bind(typeof(Dictionary<TerrainDef, (TerrainDef, TerrainDef)>), "blends");
            Bind(typeof(Dictionary<,>).MakeGenericType(typeof(TerrainDef), info), "matInfo");
            if (AccessTools.Field(snapshot, "isColdBog") != null) Bind(typeof(bool), "isColdBog");
            if (AccessTools.Field(snapshot, "biomeWildPlantTags") != null) Bind(typeof(HashSet<string>), "biomeWildPlantTags");
        }

        internal bool HasInput(string name) => inputs.ContainsKey(name);

        internal void SetInput(object snapshot, string name, object value)
        {
            inputs[name].SetValue(snapshot, value);
        }

        private static void BindBankSelection(Type component)
        {
            if (bankHookInstalled) return;
            Type state = AccessTools.Inner(component, "BuildState");
            if (state == null) return;
            stateSnapshot = AccessTools.Field(state, "snap");
            stateBank = AccessTools.Field(state, "bankDef");
            stateAlt = AccessTools.Field(state, "altDef");
            stateColor = AccessTools.Field(state, "bankColor");
            stateAltColor = AccessTools.Field(state, "bankColor2");
            MethodInfo pick = AccessTools.Method(component, "PickBankSnap", new[] { state });
            if (pick == null || stateSnapshot?.FieldType != AccessTools.Inner(component, "BuildSnapshot") ||
                stateBank?.FieldType != typeof(TerrainDef) || stateAlt?.FieldType != typeof(TerrainDef) ||
                stateColor?.FieldType != typeof(Color) || stateAltColor?.FieldType != typeof(Color) ||
                stateBank.IsInitOnly || stateAlt.IsInitOnly || stateColor.IsInitOnly || stateAltColor.IsInitOnly) return;
            Integrations.Hooks("rw-bank").Patch(pick,
                postfix: new HarmonyMethod(typeof(RealisticWaterBinding), nameof(UseHostBank)));
            bankHookInstalled = true;
        }

        private static void UseHostBank(object __0)
        {
            var selection = bankSelection;
            if (selection == null || !ReferenceEquals(stateSnapshot.GetValue(__0), selection.Snapshot)) return;
            stateBank.SetValue(__0, selection.Bank);
            stateAlt.SetValue(__0, selection.Alt);
            stateColor.SetValue(__0, selection.Color);
            stateAltColor.SetValue(__0, selection.AltColor);
        }

        internal object BuildExterior(object snapshot, MapComponent host)
        {
            var previous = bankSelection;
            if (bankHookInstalled && fBankDef?.GetValue(host) is TerrainDef bank)
            {
                TerrainDef alt = fAltDef?.GetValue(host) as TerrainDef;
                Color color = fBankColor?.GetValue(host) is Color bankTint ? bankTint : bank.DrawMatSingle.color;
                Color altColor = fBankColor2?.GetValue(host) is Color altTint ? altTint : (alt?.DrawMatSingle?.color ?? color);
                bankSelection = new BankSelection(snapshot, bank, alt, color, altColor);
            }
            try { return buildWorker.Invoke(null, new[] { snapshot }); }
            finally { bankSelection = previous; }
        }

        private static Func<MapComponent, T> CompileCall<T>(Type comp, string name)
        {
            MethodInfo m = AccessTools.Method(comp, name, Type.EmptyTypes);
            if (m == null || m.ReturnType != typeof(T)) return null;
            var p = Expression.Parameter(typeof(MapComponent));
            return Expression.Lambda<Func<MapComponent, T>>(Expression.Call(Expression.Convert(p, comp), m), p).Compile();
        }

        private static Func<MapComponent, T> CompileProp<T>(Type comp, string name)
        {
            PropertyInfo pi = AccessTools.Property(comp, name);
            if (pi?.GetMethod == null || pi.PropertyType != typeof(T)) return null;
            var p = Expression.Parameter(typeof(MapComponent));
            return Expression.Lambda<Func<MapComponent, T>>(Expression.Property(Expression.Convert(p, comp), pi), p).Compile();
        }

        private static Func<TOwner, T> CompileField<TOwner, T>(Type concrete, string name)
        {
            FieldInfo fi = AccessTools.Field(concrete, name);
            if (fi == null || fi.FieldType != typeof(T)) return null;
            var p = Expression.Parameter(typeof(TOwner));
            return Expression.Lambda<Func<TOwner, T>>(Expression.Field(Expression.Convert(p, concrete), fi), p).Compile();
        }
    }

    public sealed class RealisticWaterCompat : IExteriorCompat
    {
        private static readonly int FieldId = Shader.PropertyToID("_RRiv_Field");
        private static readonly int FlowId = Shader.PropertyToID("_RRiv_Flow");
        private static readonly int CellsId = Shader.PropertyToID("_RRiv_Cells");
        private static readonly int BankId = Shader.PropertyToID("_RRiv_Bank");
        private static readonly int BedId = Shader.PropertyToID("_RRiv_Bed");
        private static readonly int DecorId = Shader.PropertyToID("_RRiv_Decor");
        private static readonly int PlumeId = Shader.PropertyToID("_RRiv_Plume");
        private static readonly int ToxId = Shader.PropertyToID("_RRiv_Tox");
        private static readonly int StoneTintId = Shader.PropertyToID("_RRiv_StoneTint");
        private static readonly int SeaId = Shader.PropertyToID("_RRiv_Sea");
        private static readonly int SeaRockId = Shader.PropertyToID("_RRiv_SeaRock");
        private static readonly int Bank2Id = Shader.PropertyToID("_RRiv_Bank2");
        private static readonly int StoneId = Shader.PropertyToID("_RRiv_Stone");
        private static readonly int GravelId = Shader.PropertyToID("_RRiv_Gravel");
        private static readonly int TideId = Shader.PropertyToID("_RRiv_Tide");
        private static readonly int ShoreId = Shader.PropertyToID("_RRiv_Shore");
        private static readonly int BankColorId = Shader.PropertyToID("_RRiv_BankColor");
        private static readonly int BankColor2Id = Shader.PropertyToID("_RRiv_BankColor2");
        private static readonly int StoneColorId = Shader.PropertyToID("_RRiv_StoneColor");
        private static readonly int GravelColorId = Shader.PropertyToID("_RRiv_GravelColor");
        private static readonly int Rock0Id = Shader.PropertyToID("_RRiv_Rock0");
        private static readonly int Rock1Id = Shader.PropertyToID("_RRiv_Rock1");
        private static readonly int Rock2Id = Shader.PropertyToID("_RRiv_Rock2");
        private static readonly int MapSizeId = Shader.PropertyToID("_RRiv_MapSize");
        private static readonly int BandInfoId = Shader.PropertyToID("_RRiv_BandInfo");
        private static readonly int HotId = Shader.PropertyToID("_RRiv_Hot");
        private static readonly int FloodTintAId = Shader.PropertyToID("_RRiv_FloodTintA");
        private static readonly int FloodTintBId = Shader.PropertyToID("_RRiv_FloodTintB");
        private static readonly int FloodTintCId = Shader.PropertyToID("_RRiv_FloodTintC");
        private static readonly int ParamsId = Shader.PropertyToID("_RRiv_Params");
        private static readonly int ExtraId = Shader.PropertyToID("_RRiv_Extra");
        private static readonly int StormId = Shader.PropertyToID("_RRiv_Storm");
        private static readonly int SeasonId = Shader.PropertyToID("_RRiv_Season");
        private static readonly int WaveDirId = Shader.PropertyToID("_RRiv_WaveDir");
        private static readonly int WaveTuneId = Shader.PropertyToID("_RRiv_WaveTune");

        private Texture2D clearTex;
        private Texture2D ClearTex
        {
            get
            {
                if (clearTex == null)
                {
                    clearTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = "BTB_RRiv_Clear" };
                    clearTex.SetPixel(0, 0, Color.clear);
                    clearTex.Apply(false, true);
                }
                return clearTex;
            }
        }

        private readonly RealisticWaterBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private readonly ExteriorChunk[] chunks;
        private readonly float shiftZ;
        private readonly MapComponent hostComp;
        private readonly bool hasExteriorWater;

        private bool built, failed, iceDirty;
        private bool anyWater, anyRiver, anyStill, anyMarsh;
        private int domW, domH;
        private float extRiverHalf = 2f, extRiverDepth = 0.6f;
        private Color32[] plumePx;

        private Texture2D fieldTex, flowTex, cellsTex, bedTex, decorTex, plumeTex, toxTex, stoneTintTex, seaTex, seaRockTex;
        private Texture2D extTideTex, extShoreTex;
        private Texture2D packedBankTex;
        private bool ownsPackedBank;
        private Texture2D matBankTex, matBank2Tex, matStoneTex, matGravelTex;
        private Color matStoneColor, matGravelColor, matBankColor, matBankColor2;
        private Color[] matRockCols;
        private Vector4 matMapSizeVec;
        private Material bankMat, stillMat, riverMat, floodMat, marshMistMat;
        private Material[] allMats;
        private readonly Dictionary<Material, Material> raisedPlantMats = new Dictionary<Material, Material>();
        private Vector4 lastParams, lastExtra, lastStorm, lastSeason, lastWaveDir, lastWaveTune;
        private float lastMistLevel = -1f;
        private bool syncedOnce;
        internal StaticDrawCache waterCache;
        private int cacheGen;

        private byte[] baseKind, baseWaterFlags, baseMarshC, basePlumeR, basePlumeB, baseFieldR, baseSeaR, baseBedA;
        private bool[] baseRealSea;
        private Color32[] baseToxPx, basePvPx, bedPx, extTidePx, extShorePx, toxWorkPx, flowWorkPx;
        private byte[] lastExtTideBytes;
        private float extPlumeReach = 20f;
        private List<DrawPart>[] extraFloodParts;
        private bool floodActive, floodDirty, hadSheetFl, flowFlooded, hasExtTide, anchoredHostTide, lastHostFlooding;
        private int sampledFlood = -1, extTideTick, floodJobGen;
        private Task<(int gen, byte[] fields)> floodJob;

        private sealed class ChunkParts
        {
            public float minX, minZ, maxX, maxZ;
            public readonly List<DrawPart> domainParts = new List<DrawPart>();
            public readonly List<DrawPart> worldParts = new List<DrawPart>();
            public readonly List<DrawPart> uprightPlantParts = new List<DrawPart>();
            public readonly List<DrawPart> shadowParts = new List<DrawPart>();
            public readonly List<DrawPart> mistParts = new List<DrawPart>();
        }
        private ChunkParts[] chunkParts;

        public string Name => "Realistic Water";
        public bool Active => hasExteriorWater && !failed;
        public bool SuppressGenericIce => false;
        public bool SuppressGenericSnow => false;

        public static RealisticWaterCompat TryCreate(RealisticWaterBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            if (b == null || map == null || snap == null) return null;
            MapComponent host = map.GetComponent(b.compType);
            if (host == null) return null;
            bool anyOurWater = false;
            foreach (TerrainDef t in snap.terrainDefs)
                if (t != null && t.IsWater && b.ours(t)) { anyOurWater = true; break; }
            if (!anyOurWater && ModsConfig.OdysseyActive && map.terrainGrid != null)
            {
                TerrainGrid tg = map.terrainGrid;
                int sx = snap.sizeX, sz = snap.sizeZ;
                for (int z = 0; z < sz && !anyOurWater; z++)
                {
                    bool zEdge = z < 12 || z >= sz - 12;
                    for (int x = 0; x < sx; x++)
                    {
                        if (!zEdge && x >= 12 && x < sx - 12) { x = sx - 13; continue; }
                        TerrainDef bt = tg.BaseTerrainAt(fr.Cell(x, z));
                        if (bt != null && bt.IsWater && b.ours(bt)) { anyOurWater = true; break; }
                    }
                }
            }
            if (!anyOurWater) return null;
            return new RealisticWaterCompat(b, map, fr, snap, cov, chunks, shiftZ, host);
        }

        private RealisticWaterCompat(RealisticWaterBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ, MapComponent host)
        {
            this.b = b;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            this.chunks = chunks;
            this.shiftZ = shiftZ;
            this.hostComp = host;
            this.hasExteriorWater = true;
            this.domW = snap.DomainW;
            this.domH = snap.DomainH;
        }

        public bool SuppressTerrain(TerrainDef def)
        {
            return Active && def != null && def.IsWater && b.ours(def);
        }

        public void OnCoverageChanged()
        {
            iceDirty = true;
            if (cov != null && cov.floodVersion != sampledFlood) floodDirty = true;
        }

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            if (!Active) return 0;
            if (!built)
            {
                if (!HostReady()) return 0;
                Build();
                if (failed || !anyWater) return 0;
            }
            if (!anyWater || chunkParts == null) return 0;
            if (iceDirty) UpdateExteriorIce();
            if (floodJob != null && floodJob.IsCompleted)
            {
                try
                {
                    var res = floodJob.Result;
                    floodJob = null;
                    if (res.gen == floodJobGen && res.fields != null && floodActive)
                    {
                        lastExtTideBytes = res.fields;
                        ApplyExtTideFields(res.fields, instant: false);
                    }
                }
                catch (Exception e)
                {
                    floodJob = null;
                    BtbLog.WarnOnce("Realistic Water exterior flood task failed.", e);
                }
            }
            if (cov != null && (floodDirty || cov.floodVersion != sampledFlood))
            {
                UpdateExteriorFlood();
            }
            else if (floodActive && hasExtTide && !anchoredHostTide && lastExtTideBytes != null && b.fTidePx?.GetValue(hostComp) != null)
            {
                ApplyExtTideFields(lastExtTideBytes, instant: true);
            }
            bool hostFlooding = b.isMapFlooding != null && b.isMapFlooding(hostComp);
            if (hostFlooding != lastHostFlooding)
            {
                lastHostFlooding = hostFlooding;
                waterCache?.Invalidate();
                cacheGen++;
            }
            SyncDynamicUniforms();

            Matrix4x4 domMat = local * Matrix4x4.Translate(new Vector3(-snap.widthX, 0f, -snap.widthZ));
            if (level > 0 && fr.levelLayout == null) domMat.m13 += 0.002f;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            bool allowDetails = level == 0 || fr.levelLayout != null;
            int draws = 0;
            bool drawMist = level == 0 && anyMarsh && marshMistMat != null && lastMistLevel > 0.005f;
            object settings = b.settingsField.GetValue(null);
            bool drawShadows = !hostFlooding && allowDetails && DebugViewSettings.drawShadows && !map.info.disableSunShadows
                && (map.Biome == null || !map.Biome.disableShadows)
                && (b.getShadows == null || settings == null || b.getShadows(settings));
            var domNum = Matrix4x4.ToNumerics(domMat);
            var shiftedNum = Matrix4x4.ToNumerics(shifted);
            StaticDrawCache.CacheKey cacheKey = default;
            bool canCache = (ExteriorRenderer.debugSkip & ExteriorRenderer.SkipCommandReplay) == 0;
            if (canCache)
            {
                cacheKey = new StaticDrawCache.CacheKey
                {
                    fMinX = vMinX,
                    fMinZ = vMinZ,
                    fMaxX = vMaxX,
                    fMaxZ = vMaxZ,
                    transform = domNum,
                    transform2 = shiftedNum,
                    level = level,
                    bandZ = drawLayer,
                    gen = cacheGen,
                    allowDetails = allowDetails,
                    shadowsOn = drawShadows,
                    drawMist = drawMist,
                };
                waterCache ??= new StaticDrawCache();
                if (waterCache.TryReplay(in cacheKey, 0, 0, out int replayed))
                    return replayed;
                waterCache.BeginRecordIfStationary(in cacheKey);
            }
            else
            {
                waterCache?.Invalidate();
            }
            bool startedRecord = canCache && waterCache.Recording;
            bool rec = startedRecord;
            for (int i = 0; i < chunkParts.Length; i++)
            {
                ChunkParts cp = chunkParts[i];
                List<DrawPart> ef = extraFloodParts?[i];
                if (cp == null && (ef == null || ef.Count == 0)) continue;
                ExteriorChunk ec = chunks[i];
                if (ec.bMaxX < vMinX || ec.bMinX > vMaxX || ec.bMaxZ < vMinZ || ec.bMinZ > vMaxZ) continue;
                if (cp != null)
                {
                    for (int j = 0; j < cp.domainParts.Count; j++)
                    {
                        DrawPart p = cp.domainParts[j];
                        if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                        if (rec)
                        {
                            waterCache.DrawAndRecord(p.mesh, in domMat, in domNum, p.mat, drawLayer, false);
                            rec = waterCache.Recording;
                        }
                        else Graphics.DrawMesh(p.mesh, domMat, p.mat, drawLayer);
                        draws++;
                    }
                }
                if (ef != null)
                {
                    for (int j = 0; j < ef.Count; j++)
                    {
                        DrawPart p = ef[j];
                        if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                        if (rec)
                        {
                            waterCache.DrawAndRecord(p.mesh, in domMat, in domNum, p.mat, drawLayer, false);
                            rec = waterCache.Recording;
                        }
                        else Graphics.DrawMesh(p.mesh, domMat, p.mat, drawLayer);
                        draws++;
                    }
                }
                if (cp != null && allowDetails)
                {
                    for (int j = 0; j < cp.worldParts.Count; j++)
                    {
                        DrawPart p = cp.worldParts[j];
                        if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                        if (rec)
                        {
                            waterCache.DrawAndRecord(p.mesh, in shifted, in shiftedNum, p.mat, drawLayer, false);
                            rec = waterCache.Recording;
                        }
                        else Graphics.DrawMesh(p.mesh, shifted, p.mat, drawLayer);
                        draws++;
                    }
                    if (!hostFlooding)
                    {
                        for (int j = 0; j < cp.uprightPlantParts.Count; j++)
                        {
                            DrawPart p = cp.uprightPlantParts[j];
                            if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                            if (rec)
                            {
                                waterCache.DrawAndRecord(p.mesh, in shifted, in shiftedNum, p.mat, drawLayer, false);
                                rec = waterCache.Recording;
                            }
                            else Graphics.DrawMesh(p.mesh, shifted, p.mat, drawLayer);
                            draws++;
                        }
                    }
                    if (drawShadows)
                    {
                        for (int j = 0; j < cp.shadowParts.Count; j++)
                        {
                            DrawPart p = cp.shadowParts[j];
                            if (level > 0 && p.mat == MatBases.ShadowMask) continue;
                            if (rec)
                            {
                                waterCache.DrawAndRecord(p.mesh, in domMat, in domNum, p.mat, drawLayer, false);
                                rec = waterCache.Recording;
                            }
                            else Graphics.DrawMesh(p.mesh, domMat, p.mat, drawLayer);
                            draws++;
                        }
                    }
                    if (drawMist)
                    {
                        for (int j = 0; j < cp.mistParts.Count; j++)
                        {
                            DrawPart p = cp.mistParts[j];
                            if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                            if (rec)
                            {
                                waterCache.DrawAndRecord(p.mesh, in domMat, in domNum, marshMistMat, drawLayer, false);
                                rec = waterCache.Recording;
                            }
                            else Graphics.DrawMesh(p.mesh, domMat, marshMistMat, drawLayer);
                            draws++;
                        }
                    }
                }
            }
            if (startedRecord) waterCache.CommitRecord(in cacheKey);
            return draws;
        }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ) => 0;

        private bool HostReady()
        {
            return b.hasBuiltOnce == null || b.hasBuiltOnce(hostComp);
        }

        private void Build()
        {
            built = true;
            waterCache?.Invalidate();
            cacheGen++;
            try
            {
                object rrSnap = BuildDomainSnapshot(out TerrainDef[] topT, out TerrainDef[] baseT, out _);
                object res = b.BuildExterior(rrSnap, hostComp);
                if (res == null) throw new InvalidOperationException("Realistic Water returned no build result.");

                anyWater = GetF<bool>(res, "anyWater");
                if (!anyWater) throw new InvalidOperationException("Realistic Water returned no exterior water.");
                anyRiver = GetF<bool>(res, "anyRiver");
                anyStill = GetF<bool>(res, "anyStill");
                anyMarsh = GetF<bool>(res, "anyMarsh");

                Color32[] pf = GetF<Color32[]>(res, "pf");
                Color32[] pv = GetF<Color32[]>(res, "pv");
                Color32[] pc = GetF<Color32[]>(res, "pc");
                Color32[] pb = GetF<Color32[]>(res, "pb");
                Color32[] pd = GetF<Color32[]>(res, "pd");
                Color32[] pp = GetF<Color32[]>(res, "pp");
                Color32[] ps = GetF<Color32[]>(res, "ps");
                Color32[] pr = GetF<Color32[]>(res, "pr");
                Color32[] pst = GetF<Color32[]>(res, "pst");
                byte[] kind = GetF<byte[]>(res, "kind");
                byte[] marshC = GetF<byte[]>(res, "marshC");
                float[] bsd = GetF<float[]>(res, "bsd");
                bool[] seaNear = GetF<bool[]>(res, "seaNear");
                bool[] seaRiver = GetF<bool[]>(res, "seaRiver");
                bool[] realSea = GetF<bool[]>(res, "realSea");
                Color32[] toxPx = new Color32[domW * domH];

                lastDiag = Diag(kind, pv, GetF<List<int>[]>(res, "plants"), d => { int lx = d % domW - snap.widthX, lz = d / domW - snap.widthZ; return snap.IsExterior(lx, lz); });
                MatchMapRapids(kind, pv, pc);
                MatchMapReeds(kind, GetF<List<int>[]>(res, "plants"));
                MatchMapRiverFlow(kind, pv, pc, pd);
                MatchMapBank(bsd, pf, pb);
                TerrainDef bankDef = GetF<TerrainDef>(res, "bankDef");
                TerrainDef altDef = GetF<TerrainDef>(res, "altDef");
                TerrainDef stoneDef = b.fStoneDef?.GetValue(hostComp) as TerrainDef ?? GetF<TerrainDef>(res, "stoneDef");
                Color cBank = GetF<Color>(res, "bankColor");
                Color cBank2 = GetF<Color>(res, "bankColor2");
                lastBankSeaDiag = $"bank={bankDef?.defName}/{altDef?.defName}";
                BuildExteriorPlume(kind, pp, res);
                MatchMapSea(kind, ps, pst, pf, pp);
                var stackOffsets = MatchSeaStacks(pr, realSea);
                var freshBed = PopulatePaintIceAndTox(pb, pp, toxPx, kind, marshC, baseT, seaNear, seaRiver, realSea);
                MatchPondBanks(bankDef, altDef, baseT, pb, kind, freshBed, seaNear);
                MatchMapMarsh(kind, toxPx, realSea, topT, baseT);
                plumePx = pp;

                int n = domW * domH;
                baseKind = kind;
                baseRealSea = realSea;
                baseToxPx = toxPx;
                basePvPx = anyRiver ? pv : null;
                bedPx = pb;
                baseBedA = new byte[n];
                basePlumeR = new byte[n];
                basePlumeB = new byte[n];
                baseFieldR = new byte[n];
                baseSeaR = new byte[n];
                baseWaterFlags = new byte[n];
                baseMarshC = new byte[n];
                for (int i = 0; i < n; i++)
                {
                    baseBedA[i] = pb[i].a;
                    basePlumeR[i] = pp[i].r;
                    basePlumeB[i] = pp[i].b;
                    baseFieldR[i] = pf[i].r;
                    baseSeaR[i] = ps[i].r;
                    baseMarshC[i] = toxPx[i].a;
                    int lx = i % domW - snap.widthX, lz = i / domW - snap.widthZ;
                    TerrainDef bt = baseT[i];
                    bool isHot = bt != null && b.isHotSpring != null && b.isHotSpring(bt);
                    int cell = snap.Index(lx, lz);
                    bool blocked = !snap.InMap(lx, lz) && (snap.feature[cell] == Snapshot.RoadBridge || snap.rock[cell] != 0 || snap.ruin?[cell] > 0);
                    baseWaterFlags[i] = (byte)((freshBed[i] ? 1 : 0) | (isHot ? 4 : 0) | (blocked ? 8 : 0));
                }

                fieldTex = MakeTex(pf, "BTB_RRiv_Field", FilterMode.Bilinear);
                flowTex = MakeTex(pv, "BTB_RRiv_Flow", FilterMode.Bilinear);
                cellsTex = MakeTex(pc, "BTB_RRiv_Cells", FilterMode.Point);
                bedTex = MakeTex(pb, "BTB_RRiv_Bed", FilterMode.Bilinear);
                decorTex = MakeTex(pd, "BTB_RRiv_Decor", FilterMode.Point, skipIfAllZero: true);
                plumeTex = MakeTex(pp, "BTB_RRiv_Plume", FilterMode.Bilinear);
                toxTex = MakeTex(toxPx, "BTB_RRiv_Tox", FilterMode.Bilinear, skipIfAllZero: true);
                stoneTintTex = MakeTex(pst, "BTB_RRiv_StoneTint", FilterMode.Bilinear);
                seaTex = MakeTex(ps, "BTB_RRiv_Sea", FilterMode.Bilinear);
                seaRockTex = MakeTex(pr, "BTB_RRiv_SeaRock", FilterMode.Bilinear, skipIfAllZero: true);

                float hostHalf = b.fRiverHalf?.GetValue(hostComp) is float hh ? hh : 0f;
                float hostDepth = b.fRiverDepth?.GetValue(hostComp) is float hd ? hd : 0f;
                extRiverHalf = hostHalf > 0f ? hostHalf : GetF<float>(res, "riverHalf");
                extRiverDepth = hostDepth > 0f ? hostDepth : GetF<float>(res, "riverDepth");

                CreateMaterials(res, bankDef, altDef, stoneDef, cBank, cBank2);
                BuildChunkMeshes(kind, pb, marshC, toxPx, realSea, res, stackOffsets);
                iceDirty = cov != null && cov.anyIce;
                sampledFlood = -1;
                floodDirty = cov != null && cov.anyFlood;
                lastHostFlooding = b.isMapFlooding != null && b.isMapFlooding(hostComp);
            }
            catch
            {
                failed = true;
                throw;
            }
        }

        private object BuildDomainSnapshot(out TerrainDef[] topT, out TerrainDef[] baseT, out Dictionary<TerrainDef, (TerrainDef a, TerrainDef b)> blends)
        {
            int n = domW * domH;
            int wx = snap.widthX, wz = snap.widthZ;
            topT = new TerrainDef[n];
            baseT = new TerrainDef[n];
            var hasFoundation = new bool[n];
            var hasEdifice = new bool[n];
            var isNaturalRock = new bool[n];
            var hasPlant = new bool[n];
            var isTree = new bool[n];
            var isFloored = new bool[n];
            var isVoid = new bool[n];
            var riverFlow = new float[n * 2];

            TerrainGrid tg = map.terrainGrid;
            EdificeGrid eg = map.edificeGrid;
            List<float> liveFlow = map.waterInfo?.riverFlowMap;
            int mapSx = map.Size.x, mapSz = map.Size.z;
            var seenDefs = new HashSet<TerrainDef>();

            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    if (snap.InMap(lx, lz))
                    {
                        IntVec3 c = fr.Cell(lx, lz);
                        int mIdx = map.cellIndices.CellToIndex(c);
                        TerrainDef top = tg.TerrainAt(mIdx) ?? TerrainDefOf.Soil;
                        TerrainDef bas = tg.BaseTerrainAt(c) ?? top;
                        topT[idx] = top;
                        baseT[idx] = bas;
                        hasFoundation[idx] = tg.FoundationAt(mIdx) != null;
                        Building ed = eg[mIdx];
                        hasEdifice[idx] = ed != null;
                        isNaturalRock[idx] = ed != null && ed.def.building != null && ed.def.building.isNaturalRock;
                        Plant pl = c.GetPlant(map);
                        hasPlant[idx] = pl != null;
                        isTree[idx] = pl != null && pl.def.plant != null && pl.def.plant.IsTree;
                        isFloored[idx] = top != bas && !top.natural && !top.IsWater;
                        seenDefs.Add(top);
                        seenDefs.Add(bas);
                        if (liveFlow != null && liveFlow.Count == mapSx * mapSz * 2)
                        {
                            int fmIdx = (c.x * mapSz + c.z) * 2;
                            if ((uint)(fmIdx + 1) < (uint)liveFlow.Count)
                            {
                                int dstF = (dx * domH + dz) * 2;
                                riverFlow[dstF] = liveFlow[fmIdx];
                                riverFlow[dstF + 1] = liveFlow[fmIdx + 1];
                            }
                        }
                    }
                    else
                    {
                        int sIdx = snap.Index(lx, lz);
                        TerrainDef td = snap.terrainDefs[snap.terrain[sIdx]] ?? TerrainDefOf.Soil;
                        topT[idx] = td;
                        baseT[idx] = td;
                        bool rock = snap.rock[sIdx] != 0 && snap.rockDefs[snap.rock[sIdx] - 1] != null;
                        isNaturalRock[idx] = rock;
                        hasFoundation[idx] = snap.feature[sIdx] == Snapshot.RoadBridge;
                        hasEdifice[idx] = rock || (snap.ruin != null && snap.ruin[sIdx] != 0);
                        seenDefs.Add(td);
                        if (snap.Hydro)
                        {
                            int dstF = (dx * domH + dz) * 2;
                            riverFlow[dstF] = snap.flowX[sIdx] / 127f;
                            riverFlow[dstF + 1] = snap.flowZ[sIdx] / 127f;
                        }
                    }
                }
            }

            for (int i = 0; i < snap.decos.Count; i++)
            {
                Deco d = snap.decos[i];
                int lx = Mathf.FloorToInt(d.x), lz = Mathf.FloorToInt(d.z);
                if (!snap.IsExterior(lx, lz)) continue;
                int idx = (lz + wz) * domW + (lx + wx);
                ThingDef td = d.def < snap.thingDefs.Length ? snap.thingDefs[d.def] : null;
                if (td?.plant != null)
                {
                    hasPlant[idx] = true;
                    if (td.plant.IsTree) isTree[idx] = true;
                }
            }

            IDictionary matInfo = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(TerrainDef), b.matInfoType));
            var texIds = new Dictionary<Texture2D, int>();
            int nextTexId = 1;
            foreach (TerrainDef td in seenDefs)
            {
                if (td == null || matInfo.Contains(td)) continue;
                Material m = (td.graphic != null || (td.natural && td.smoothedTerrain != null) || td == TerrainDefOf.Gravel) ? td.DrawMatSingle : null;
                Texture2D t2d = m != null ? m.mainTexture as Texture2D : null;
                int tid = 0;
                if (t2d != null && !texIds.TryGetValue(t2d, out tid)) tid = texIds[t2d] = nextTexId++;
                object info = Activator.CreateInstance(b.matInfoType);
                b.miHasG.SetValue(info, td.graphic != null);
                b.miHasM.SetValue(info, m != null);
                b.miTexId.SetValue(info, tid);
                b.miColor.SetValue(info, m != null ? m.color : Color.white);
                matInfo.Add(td, info);
            }

            float mapRiverWidth = 0f;
            if (map.TileInfo is SurfaceTile st && st.Rivers != null)
                foreach (SurfaceTile.RiverLink rl in st.Rivers)
                    if (rl.river != null) mapRiverWidth = Mathf.Max(mapRiverWidth, rl.river.widthOnMap);

            Color[] rockCols = (Color[])b.fRockCols?.GetValue(hostComp);
            if (rockCols == null || rockCols.Length < 3)
            {
                rockCols = new[] { new Color(0.46f, 0.44f, 0.41f), new Color(0.46f, 0.44f, 0.41f), new Color(0.46f, 0.44f, 0.41f) };
            }
            else rockCols = (Color[])rockCols.Clone();

            object settings = b.settingsField.GetValue(null);
            Vector2 seaDir = b.fHasSeaDir != null && (bool)b.fHasSeaDir.GetValue(hostComp) && b.fSeaDir != null
                ? (Vector2)b.fSeaDir.GetValue(hostComp)
                : Vector2.zero;
            object s = Activator.CreateInstance(b.snapshotType);
            b.SetInput(s, "sx", domW);
            b.SetInput(s, "sz", domH);
            b.SetInput(s, "n", n);
            b.SetInput(s, "seed", map.ConstantRandSeed);
            b.SetInput(s, "worldSeed", Find.World?.info?.Seed ?? 0);
            b.SetInput(s, "neighborSig", 0);
            b.SetInput(s, "pad", 0);
            b.SetInput(s, "psx", domW);
            b.SetInput(s, "psz", domH);
            b.SetInput(s, "shadowY", Altitudes.AltitudeFor(AltitudeLayer.Shadows));
            b.SetInput(s, "mapRiverWidth", mapRiverWidth);
            b.SetInput(s, "biomePlantDensity", map.Biome?.plantDensity ?? 0.5f);
            blends = b.snapshotBlends?.Invoke(null, null) as Dictionary<TerrainDef, (TerrainDef a, TerrainDef b)>;
            b.SetInput(s, "isRimExodus", seaDir.sqrMagnitude > 0.25f);
            if (b.HasInput("isColdBog")) b.SetInput(s, "isColdBog", b.getMarshBiome != null && b.getMarshBiome(hostComp) > 1.5f);
            b.SetInput(s, "syncedSeaDir", seaDir);
            b.SetInput(s, "rockCols", rockCols);
            b.SetInput(s, "topT", topT);
            b.SetInput(s, "baseT", baseT);
            b.SetInput(s, "hasFoundation", hasFoundation);
            b.SetInput(s, "hasEdifice", hasEdifice);
            b.SetInput(s, "isNaturalRock", isNaturalRock);
            b.SetInput(s, "hasPlant", hasPlant);
            b.SetInput(s, "isTree", isTree);
            b.SetInput(s, "isFloored", isFloored);
            b.SetInput(s, "isVoid", isVoid);
            b.SetInput(s, "riverFlowMap", riverFlow);
            bool keepVanilla = (bool)(b.sKeepVanillaPlants?.GetValue(settings) ?? false);
            b.SetInput(s, "settingRocks", (bool)(b.sRocks?.GetValue(settings) ?? true));
            b.SetInput(s, "settingLogs", (bool)(b.sLogs?.GetValue(settings) ?? true));
            b.SetInput(s, "settingReeds", !keepVanilla && (bool)(b.sReeds?.GetValue(settings) ?? true));
            b.SetInput(s, "settingMarshPlants", !keepVanilla && (bool)(b.sMarshPlants?.GetValue(settings) ?? true));
            b.SetInput(s, "settingLakePlants", !keepVanilla && (bool)(b.sLakePlants?.GetValue(settings) ?? true));
            b.SetInput(s, "settingSeaStacks", (bool)(b.sSeaStacks?.GetValue(settings) ?? true));
            if (b.HasInput("biomeWildPlantTags"))
            {
                var wildTags = new HashSet<string>();
                if (map.Biome != null)
                    foreach (ThingDef wp in map.Biome.AllWildPlants)
                        if (wp?.plant?.wildTerrainTags != null) wildTags.UnionWith(wp.plant.wildTerrainTags);
                b.SetInput(s, "biomeWildPlantTags", wildTags);
            }
            b.SetInput(s, "blends", blends);
            b.SetInput(s, "matInfo", matInfo);
            return s;
        }

        private const byte GroundPaint = 1 << 7;
        private const byte SheetCoverage = 1 << 6;
        private const byte SheetLap = 1 << 5;
        private const byte SaltEdge = 1 << 4;

        private bool[] PopulatePaintIceAndTox(Color32[] pb, Color32[] pp, Color32[] toxPx, byte[] kind,
            byte[] marshC, TerrainDef[] captureTerrain, bool[] seaNear, bool[] seaRiver, bool[] realSea)
        {
            int wx = snap.widthX, wz = snap.widthZ;
            int n = domW * domH;
            var wetBed = new bool[n];
            var bankSoil = new bool[n];
            var liveBed = b.fPbC?.GetValue(hostComp) as Color32[];
            bool useLiveBed = liveBed?.Length == map.cellIndices.NumGridCells;
            var softCache = new Dictionary<TerrainDef, bool>();
            bool IsSoft(TerrainDef td)
            {
                if (td == null) return false;
                if (softCache.TryGetValue(td, out bool ok)) return ok;
                ok = b.softTerrain?.Invoke(hostComp, td) ?? td.natural;
                return softCache[td] = ok;
            }
            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    bool inside = snap.InMap(lx, lz);
                    TerrainDef td = captureTerrain[idx] ?? TerrainDefOf.Soil;
                    bool blocked, polluted;
                    if (inside)
                    {
                        IntVec3 c = fr.Cell(lx, lz);
                        blocked = c.GetEdifice(map) != null || map.terrainGrid.FoundationAt(c) != null;
                        polluted = c.IsPolluted(map);
                    }
                    else
                    {
                        int sIdx = snap.Index(lx, lz);
                        blocked = snap.feature[sIdx] == Snapshot.RoadBridge || snap.rock[sIdx] != 0 || snap.ruin?[sIdx] > 0;
                        polluted = snap.pollution[sIdx];
                    }
                    bool salt = (realSea?[idx] ?? td.IsOcean) || seaRiver?[idx] == true;
                    wetBed[idx] = kind[idx] != 0 && !blocked && !salt && b.ours(td);
                    bankSoil[idx] = kind[idx] == 0 && !blocked && seaNear?[idx] != true && IsSoft(td);
                    pb[idx].a = (byte)((wetBed[idx] ? GroundPaint : 0) | (seaNear?[idx] == true ? SaltEdge : 0));
                    if (inside && useLiveBed)
                        pb[idx].a = (byte)(liveBed[map.cellIndices.CellToIndex(fr.Cell(lx, lz))].a & (GroundPaint | SaltEdge));
                    pp[idx].a = (byte)(td.IsWater ? 255 : 0);
                    bool tox = td.IsWater && (polluted || td.toxicBuildupFactor > 0f);
                    byte marshA = (marshC != null && marshC.Length == n)
                        ? marshC[idx]
                        : (byte)(td.HasTag("WaterMarshy") ? 255 : 0);
                    toxPx[idx] = new Color32((byte)(tox ? 255 : 0), (byte)(polluted ? 255 : 0), 0, marshA);
                }
            }
            var front = new Queue<int>();
            for (int i = 0; i < n; i++)
                if (wetBed[i]) Extend(i);
            for (int step = 1; step <= 3 && front.Count > 0; step++)
            {
                int count = front.Count;
                for (int i = 0; i < count; i++)
                {
                    int cell = front.Dequeue();
                    int x = cell % domW - wx, z = cell / domW - wz;
                    if (!useLiveBed || !snap.InMap(x, z)) pb[cell].a |= GroundPaint;
                    if (step < 3) Extend(cell);
                }
            }
            return wetBed;

            void Extend(int cell)
            {
                int x = cell % domW;
                if (x > 0) Claim(cell - 1);
                if (x + 1 < domW) Claim(cell + 1);
                if (cell >= domW) Claim(cell - domW);
                if (cell + domW < n) Claim(cell + domW);
            }

            void Claim(int cell)
            {
                if (!bankSoil[cell]) return;
                bankSoil[cell] = false;
                front.Enqueue(cell);
            }
        }

        private bool iceWasPresent;

        private void UpdateExteriorIce()
        {
            iceDirty = false;
            if (plumePx == null || plumeTex == null || cov == null || (!cov.anyIce && !iceWasPresent)) return;
            iceWasPresent = cov.anyIce;
            int n = domW * domH;
            bool changed = false;
            for (int i = 0; i < n; i++)
            {
                byte ice = cov.IceByteAt(i);
                if (plumePx[i].g != ice) { plumePx[i].g = ice; changed = true; }
            }
            if (!changed) return;
            plumeTex.SetPixels32(plumePx);
            plumeTex.Apply(false, false);
        }

        private void CreateMaterials(object res, TerrainDef bankDef, TerrainDef altDef, TerrainDef stoneDef, Color cBank, Color cBank2)
        {
            Texture2D rawBank = (bankDef?.DrawMatSingle?.mainTexture as Texture2D) ?? BaseContent.GreyTex;
            Texture2D hBank = rawBank;
            if (b.packFbmAlpha != null)
            {
                Texture2D packed = b.packFbmAlpha.Invoke(null, new object[] { rawBank }) as Texture2D;
                if (packed != null)
                {
                    hBank = packed;
                    packedBankTex = packed;
                    ownsPackedBank = false;
                }
            }
            matBankTex = hBank;
            matBank2Tex = (altDef?.DrawMatSingle?.mainTexture as Texture2D) ?? hBank;
            matStoneTex = (stoneDef?.DrawMatSingle?.mainTexture as Texture2D) ?? hBank;
            Material gravelMat = TerrainDefOf.Gravel?.DrawMatSingle;
            matGravelTex = (gravelMat?.mainTexture as Texture2D) ?? hBank;
            matStoneColor = GetF<Color>(res, "stoneColor");
            if (matStoneColor == default) matStoneColor = cBank;
            matGravelColor = gravelMat != null ? gravelMat.color : cBank;
            matBankColor = cBank;
            matBankColor2 = cBank2;
            matRockCols = GetF<Color[]>(res, "rockCols");
            matMapSizeVec = new Vector4(domW, domH, 1f / domW, 1f / domH);

            bankMat = CloneSheetMaterial(b.SrcBankMat, "BTB_RRiv_Bank", "RRiv_Bank");
            stillMat = anyStill ? CloneSheetMaterial(b.SrcStillMat, "BTB_RRiv_Still", "RRiv_Ocean") : null;
            riverMat = anyRiver ? CloneSheetMaterial(b.SrcRiverMat, "BTB_RRiv_River", "RRiv_River") : null;
            marshMistMat = anyMarsh ? CloneSheetMaterial(b.SrcMarshMistMat, "BTB_RRiv_MarshMist", "RRiv_MarshMist") : null;
            RebuildAllMatsList();
        }

        private Material CloneSheetMaterial(Material src, string name, string shaderDefName)
        {
            if (src == null || !ShaderContract.Supports(shaderDefName, "_RRiv_MapSize", "_RRiv_Field"))
            {
                if (shaderDefName == "RRiv_MarshMist") return null;
                throw new InvalidOperationException($"Unavailable Realistic Water sheet {shaderDefName}.");
            }
            Texture2D clear = ClearTex;
            Texture2D white = Texture2D.whiteTexture;
            var m = new Material(src) { name = name, renderQueue = src.renderQueue };
            m.SetTexture(FieldId, fieldTex ?? clear);
            m.SetTexture(FlowId, flowTex ?? clear);
            m.SetTexture(CellsId, cellsTex ?? clear);
            m.SetTexture(BankId, matBankTex);
            m.SetTexture(BedId, bedTex ?? clear);
            m.SetTexture(DecorId, decorTex ?? clear);
            m.SetTexture(PlumeId, plumeTex ?? clear);
            m.SetTexture(ToxId, toxTex ?? clear);
            m.SetTexture(StoneTintId, stoneTintTex ?? white);
            m.SetTexture(SeaId, seaTex ?? clear);
            m.SetTexture(SeaRockId, seaRockTex ?? clear);
            m.SetTexture(Bank2Id, matBank2Tex);
            m.SetTexture(StoneId, matStoneTex);
            m.SetTexture(GravelId, matGravelTex);
            m.SetTexture(TideId, hasExtTide && extTideTex != null ? extTideTex : clear);
            m.SetTexture(ShoreId, hasExtTide && extShoreTex != null ? extShoreTex : clear);
            m.SetVector(BandInfoId, Vector4.zero);
            m.SetTexture(HotId, clear);
            m.SetVector(BankColorId, matBankColor);
            m.SetVector(BankColor2Id, matBankColor2);
            m.SetVector(StoneColorId, matStoneColor);
            m.SetVector(GravelColorId, matGravelColor);
            if (matRockCols != null && matRockCols.Length >= 3)
            {
                m.SetColor(Rock0Id, matRockCols[0]);
                m.SetColor(Rock1Id, matRockCols[1]);
                m.SetColor(Rock2Id, matRockCols[2]);
            }
            m.SetVector(MapSizeId, matMapSizeVec);
            if (b.tintMethod != null)
            {
                m.SetVector(FloodTintAId, (Vector4)b.tintMethod.Invoke(hostComp, new object[] { 0 }));
                m.SetVector(FloodTintBId, (Vector4)b.tintMethod.Invoke(hostComp, new object[] { 1 }));
                m.SetVector(FloodTintCId, (Vector4)b.tintMethod.Invoke(hostComp, new object[] { 2 }));
            }
            UseBandOffsetShader(m, shaderDefName);
            return m;
        }

        private void RebuildAllMatsList()
        {
            var list = new List<Material>(5);
            if (bankMat != null) list.Add(bankMat);
            if (stillMat != null) list.Add(stillMat);
            if (riverMat != null) list.Add(riverMat);
            if (floodMat != null) list.Add(floodMat);
            if (marshMistMat != null) list.Add(marshMistMat);
            allMats = list.ToArray();
        }

        [StaticConstructorOnStartup]
        private static class BandAbsShaders
        {
            private static readonly Dictionary<string, UnityEngine.Shader> cache = new Dictionary<string, UnityEngine.Shader>();
            private static readonly HashSet<string> tried = new HashSet<string>();

            public static UnityEngine.Shader GetOrCreate(string shaderDefName, UnityEngine.Shader currentShader)
            {
                if (cache.TryGetValue(shaderDefName, out UnityEngine.Shader cached)) return cached;
                if (!tried.Add(shaderDefName)) return null;
                ShaderDef def = DefDatabase<ShaderDef>.GetNamedSilentFail(shaderDefName);
                if (def?.shaderProgram == null || currentShader != def.Shader) return null;
                var prog = (Waylith.Rendering.ShaderProgramDefinition)AccessTools.Method(typeof(object), "MemberwiseClone").Invoke(def.shaderProgram, null);
                prog.vertexShaderFileName = "BTB_RRivAbs.vert.glsl";
                string key = "BTB_" + shaderDefName + "Abs";
                var shader = Waylith.Rendering.ShaderRegistry.Register(new Waylith.Rendering.Shader(key, key, prog, def.shaderKeywords, null, prog.ToPipelineState(), null));
                UnityEngine.Shader s = UnityEngine.Shader.ForDef(key, shader);
                cache[shaderDefName] = s;
                return s;
            }
        }

        private void UseBandOffsetShader(Material m, string shaderDefName)
        {
            if (m == null || !fr.banded) return;
            try
            {
                Vector4 bi = b.computeBandInfo != null
                    ? b.computeBandInfo(hostComp)
                    : (AccessTools.Method(hostComp.GetType(), "ComputeBandInfoVector")?.Invoke(hostComp, null) is Vector4 v ? v : Vector4.zero);
                if (bi.y <= 0.5f) return;
                UnityEngine.Shader absShader = BandAbsShaders.GetOrCreate(shaderDefName, m.shader);
                if (absShader != null) m.shader = absShader;
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce($"Realistic Water {shaderDefName} offset shader unavailable; exterior waves may not line up on banded maps.", e);
            }
        }

        private void SyncDynamicUniforms()
        {
            if (allMats == null || allMats.Length == 0) return;
            object settings = b.settingsField.GetValue(null);
            Vector4 pVec = b.computeParams != null ? b.computeParams(hostComp) : new Vector4(1f, 0.4f, 1.7f, RealTime.UnpausedRealTime % 3600f);
            Vector4 eVec = b.computeExtra != null ? b.computeExtra(hostComp) : new Vector4(1f, 0f, 0f, 1f);
            Vector4 stVec = b.computeStorm != null ? b.computeStorm(hostComp) : new Vector4(0f, 1f, 0f, -1f);
            stVec.w = (floodActive && hasExtTide) ? Mathf.Clamp01((Find.TickManager.TicksGame - extTideTick) / 120f) : -1f;
            Vector4 wdVec = b.computeWaveDir != null ? b.computeWaveDir(hostComp) : new Vector4(-0.82f, 0.57f, 1f, 0f);
            float sShown = b.seasonShown != null ? b.seasonShown(hostComp) : 0f;
            Vector4 seaVec = new Vector4(sShown, extRiverHalf, extRiverDepth, 0f);
            float wsRaw = b.getWaveSpeed != null && settings != null ? b.getWaveSpeed(settings) : 2.5f;
            float ws = Mathf.Clamp(Mathf.Round(wsRaw * 20f) / 20f, 0.5f, 3f);
            float wr = Mathf.Clamp(b.getWaveRandomness != null && settings != null ? b.getWaveRandomness(settings) : 1f, 0f, 2f);
            float mb = b.getMarshBiome != null ? b.getMarshBiome(hostComp) : 0f;
            Vector4 wtVec = new Vector4(ws, ws * 360f, wr, mb);

            bool dirty = !syncedOnce || pVec != lastParams || eVec != lastExtra || stVec != lastStorm || seaVec != lastSeason || wdVec != lastWaveDir || wtVec != lastWaveTune;
            if (dirty)
            {
                for (int i = 0; i < allMats.Length; i++)
                {
                    Material m = allMats[i];
                    m.SetVector(ParamsId, pVec);
                    m.SetVector(ExtraId, eVec);
                    m.SetVector(StormId, stVec);
                    m.SetVector(SeasonId, seaVec);
                    m.SetVector(WaveDirId, wdVec);
                    m.SetVector(WaveTuneId, wtVec);
                }
                lastParams = pVec; lastExtra = eVec; lastStorm = stVec; lastSeason = seaVec; lastWaveDir = wdVec; lastWaveTune = wtVec;
                syncedOnce = true;
            }
            if (marshMistMat != null && b.marshMistLevel != null)
            {
                float ml = b.marshMistLevel(hostComp);
                if (Mathf.Abs(ml - lastMistLevel) > 0.001f)
                {
                    lastMistLevel = ml;
                    marshMistMat.color = new Color(1f, 1f, 1f, ml);
                }
            }
        }

        private void BuildChunkMeshes(byte[] kind, Color32[] pb, byte[] marshC, Color32[] toxPx, bool[] realSea, object res, Dictionary<int, List<Vector3>> stackOffsets)
        {
            chunkParts = new ChunkParts[chunks.Length];
            int wx = snap.widthX, wz = snap.widthZ;
            float ySheet = Altitudes.AltitudeFor(AltitudeLayer.Terrain) + 0.01f;
            float yMist = Altitudes.AltitudeFor(AltitudeLayer.MoteOverhead);
            var strips = new List<(int x0, int z0, int x1, int z1)>(4);

            var plantLists = GetF<List<int>[]>(res, "plants");
            var shadowMeshes = GetF<object[][]>(res, "shadows");
            var plantsByChunk = plantLists != null ? new Dictionary<int, List<int>>() : null;
            if (plantLists != null && b.getPlantArt != null)
            {
                for (int s = 0; s < plantLists.Length; s++)
                {
                    List<int> pl = plantLists[s];
                    if (pl == null) continue;
                    for (int k = 0; k < pl.Count; k++)
                    {
                        int item = pl[k];
                        int dIdx = item >> 2;
                        int lx = (dIdx % domW) - wx, lz = (dIdx / domW) - wz;
                        if (!snap.IsExterior(lx, lz)) continue;
                        int ci = FindChunkIndex(lx, lz);
                        if (ci < 0) continue;
                        if (!plantsByChunk.TryGetValue(ci, out var list)) plantsByChunk[ci] = list = new List<int>();
                        list.Add(item);
                    }
                }
            }

            for (int ci = 0; ci < chunks.Length; ci++)
            {
                ExteriorChunk c = chunks[ci];
                strips.Clear();
                CollectExteriorSubRects(c.minX, c.minZ, c.maxX, c.maxZ, strips);
                if (strips.Count == 0) continue;

                var cp = new ChunkParts { minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ };
                for (int si = 0; si < strips.Count; si++)
                {
                    var (sx0, sz0, sx1, sz1) = strips[si];
                    bool needBank = false, needStill = false, needRiver = false, needMist = false;
                    int cx0 = Mathf.Max(0, sx0 + wx - 4), cz0 = Mathf.Max(0, sz0 + wz - 4);
                    int cx1 = Mathf.Min(domW - 1, sx1 + wx + 4), cz1 = Mathf.Min(domH - 1, sz1 + wz + 4);
                    for (int dz = cz0; dz <= cz1 && !(needBank && needStill && needRiver && needMist); dz++)
                    {
                        int row = dz * domW;
                        for (int dx = cx0; dx <= cx1; dx++)
                        {
                            int idx = row + dx;
                            byte k = kind[idx];
                            if (k == 1) needStill = true;
                            else if (k == 2) { needRiver = true; needBank = true; }
                            if (k == 1 && (realSea == null || !realSea[idx])) needBank = true;
                            byte marshVal = toxPx != null ? toxPx[idx].a : (marshC != null ? marshC[idx] : (byte)0);
                            if (marshVal > 16) needMist = true;
                        }
                    }

                    if (needBank && bankMat != null)
                        cp.domainParts.Add(MakeSheetQuad(sx0, sz0, sx1 + 1, sz1 + 1, wx, wz, ySheet, bankMat));
                    if (needStill && stillMat != null)
                        cp.domainParts.Add(MakeSheetQuad(sx0, sz0, sx1 + 1, sz1 + 1, wx, wz, ySheet, stillMat));
                    if (needRiver && riverMat != null)
                        cp.domainParts.Add(MakeSheetQuad(sx0, sz0, sx1 + 1, sz1 + 1, wx, wz, ySheet, riverMat));
                    if (needMist && marshMistMat != null)
                        cp.mistParts.Add(MakeSheetQuad(sx0, sz0, sx1 + 1, sz1 + 1, wx, wz, yMist, marshMistMat));
                }

                if (plantsByChunk != null && plantsByChunk.TryGetValue(ci, out var plList))
                    BuildExteriorPlants(cp, plList, wx, wz);

                if (cp.domainParts.Count > 0 || cp.worldParts.Count > 0 || cp.uprightPlantParts.Count > 0 || cp.mistParts.Count > 0)
                    chunkParts[ci] = cp;
            }

            if (b.smVerts == null || b.smColors == null || b.smTris == null) return;
            if (shadowMeshes != null) BuildExteriorShadows(shadowMeshes, wx, wz);
            var seaShadows = GetF<object[][]>(res, "seaShadows");
            if (seaShadows != null) BuildExteriorShadows(seaShadows, wx, wz, stackOffsets);
        }

        // RW budgets stacks per map, regardless of the size of our padded domain.
        // Measure exposed offshore stone on the displayed surface. Reuse whole worker
        // footprints (including their sampling margins) in clear exterior water.
        private Dictionary<int, List<Vector3>> MatchSeaStacks(Color32[] rocks, bool[] sea)
        {
            if (rocks == null || sea == null || sea.Length != rocks.Length || rocks.Length != domW * domH) return null;
            var host = ReadHostTex(b.fSeaRock);
            if (host == null) return null;

            // The installed ocean shader uses red for signed distance and green for height.
            // Leave low shore boulders with their original rocky coastline.
            static bool Stack(Color32 pixel) => pixel.a != 0 && pixel.r < 128 && pixel.g >= 64;
            int water = 0, stone = 0, outside = 0, present = 0;
            for (int i = 0; i < sea.Length; i++)
            {
                if (!sea[i]) continue;
                int x = i % domW - snap.widthX, z = i / domW - snap.widthZ;
                if (snap.InMap(x, z))
                {
                    water++;
                    if (Stack(host[fr.Index(map, x, z)])) stone++;
                }
                else
                {
                    outside++;
                    if (Stack(rocks[i])) present++;
                }
            }
            if (stone == 0 || outside == 0) return null;
            // Bound extrapolation from tiny ocean slivers to one percent coverage.
            int remaining = Math.Min(outside / 100, (int)Math.Round((double)stone * outside / water)) - present;
            if (remaining <= 0) return null;

            var seen = new HashSet<int>();
            var shapes = new List<(List<int> cells, int area)>();
            for (int i = 0; i < rocks.Length; i++)
            {
                if (!Stack(rocks[i]) || !seen.Add(i)) continue;
                var cells = new List<int> { i };
                int area = 0;
                bool clipped = false;
                for (int k = 0; k < cells.Count; k++)
                {
                    int at = cells[k], x = at % domW;
                    if (Stack(rocks[at])) area++;
                    if (x == 0 || x == domW - 1 || at < domW || at >= rocks.Length - domW)
                    {
                        clipped = true;
                        continue;
                    }
                    Visit(at - 1); Visit(at + 1); Visit(at - domW); Visit(at + domW);
                }
                if (!clipped && area > 0) shapes.Add((cells, area));

                void Visit(int at)
                {
                    if (rocks[at].a != 0 && seen.Add(at)) cells.Add(at);
                }
            }
            if (shapes.Count == 0) return null;

            var offsets = new Dictionary<int, List<Vector3>>();
            var random = new System.Random(snap.seed);
            for (int attempt = 0; attempt < 4096 && remaining > 0; attempt++)
            {
                int dest = random.Next(rocks.Length);
                if (!sea[dest] || rocks[dest].a != 0) continue;
                var (cells, area) = shapes[random.Next(shapes.Count)];
                if (area > remaining * 2) continue;
                int dx = dest % domW - cells[0] % domW, dz = dest / domW - cells[0] / domW;
                int delta = dest - cells[0];
                // Keep repeated silhouettes out of the same close coastal view.
                const int separationSquared = 90 * 90;
                var shift = new Vector3(dx, 0, dz);
                if (shift.sqrMagnitude < separationSquared) continue;
                offsets.TryGetValue(cells[0], out var copies);
                bool clear = true;
                if (copies != null)
                    foreach (Vector3 previous in copies)
                        if ((shift - previous).sqrMagnitude < separationSquared) { clear = false; break; }
                if (!clear) continue;
                foreach (int at in cells)
                {
                    int x = at % domW + dx, z = at / domW + dz;
                    if ((uint)x >= domW || (uint)z >= domH || !sea[at + delta] || rocks[at + delta].a != 0
                        || !snap.IsExterior(x - snap.widthX, z - snap.widthZ))
                    {
                        clear = false;
                        break;
                    }
                }
                if (!clear) continue;
                // Every cell in a footprint shares the same shadow translations.
                if (copies == null)
                {
                    copies = new List<Vector3>();
                    foreach (int at in cells) offsets.Add(at, copies);
                }
                copies.Add(shift);
                foreach (int at in cells)
                    rocks[at + delta] = rocks[at];
                remaining -= area;
            }
            return offsets;
        }

        private void BuildExteriorShadows(object[][] shadowMeshes, int wx, int wz, Dictionary<int, List<Vector3>> offsets = null)
        {
            Material[] shadowMats = { MatBases.SunShadow, MatBases.SunShadowFade, MatBases.ShadowMask };
            int secX = (domW + 16) / 17;
            var vertsByChunk = new Dictionary<(int ci, int layer), (List<Vector3> v, List<Color32> c, List<int> t)>();
            for (int si = 0; si < shadowMeshes.Length; si++)
            {
                object[] layers = shadowMeshes[si];
                if (layers == null) continue;
                int sx0 = (si % secX) * 17 - wx;
                int sz0 = (si / secX) * 17 - wz;
                if (sx0 >= 0 && sx0 + 16 < snap.sizeX && sz0 >= 0 && sz0 + 16 < snap.sizeZ) continue;
                for (int li = 0; li < layers.Length && li < 3; li++)
                {
                    object sm = layers[li];
                    if (sm == null) continue;
                    var sv = (List<Vector3>)b.smVerts.GetValue(sm);
                    var sc = (List<Color32>)b.smColors.GetValue(sm);
                    var st = (List<int>)b.smTris.GetValue(sm);
                    if (sv == null || st == null || st.Count < 3) continue;
                    for (int ti = 0; ti + 2 < st.Count; ti += 3)
                    {
                        Vector3 v0 = sv[st[ti]], v1 = sv[st[ti + 1]], v2 = sv[st[ti + 2]];
                        int cx = Mathf.FloorToInt((v0.x + v1.x + v2.x) * (1f / 3f)) - wx;
                        int cz = Mathf.FloorToInt((v0.z + v1.z + v2.z) * (1f / 3f)) - wz;
                        Emit(Vector3.zero);
                        if (offsets != null && offsets.TryGetValue((cz + wz) * domW + cx + wx, out var copies))
                            foreach (Vector3 shift in copies) Emit(shift);

                        void Emit(Vector3 shift)
                        {
                            int x = cx + (int)shift.x, z = cz + (int)shift.z;
                            if (!snap.IsExterior(x, z)) return;
                            int ci = FindChunkIndex(x, z);
                            if (ci < 0) return;
                            var key = (ci, li);
                            if (!vertsByChunk.TryGetValue(key, out var buf))
                                vertsByChunk[key] = buf = (new List<Vector3>(64), new List<Color32>(64), new List<int>(96));
                            int baseIdx = buf.v.Count;
                            buf.v.Add(v0 + shift); buf.v.Add(v1 + shift); buf.v.Add(v2 + shift);
                            buf.c.Add(sc[st[ti]]); buf.c.Add(sc[st[ti + 1]]); buf.c.Add(sc[st[ti + 2]]);
                            buf.t.Add(baseIdx); buf.t.Add(baseIdx + 1); buf.t.Add(baseIdx + 2);
                        }
                    }
                }
            }
            foreach (var kv in vertsByChunk)
            {
                int ci = kv.Key.ci, li = kv.Key.layer;
                var buf = kv.Value;
                if (buf.v.Count == 0) continue;
                ChunkParts cp = chunkParts[ci];
                if (cp == null)
                {
                    ExteriorChunk c = chunks[ci];
                    cp = chunkParts[ci] = new ChunkParts { minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ };
                }
                var mesh = new Mesh { name = "BTB_RRiv_Shadow_" + li };
                if (buf.v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(buf.v);
                mesh.SetColors(buf.c);
                mesh.SetTriangles(buf.t, 0);
                mesh.RecalculateBounds();
                cp.shadowParts.Add(new DrawPart { mesh = mesh, mat = shadowMats[li], layer = 0, minX = cp.minX, minZ = cp.minZ, maxX = cp.maxX, maxZ = cp.maxZ });
            }
        }

        private void BuildExteriorPlants(ChunkParts cp, List<int> items, int wx, int wz)
        {
            var pFlat = new PrintLayer(map, shiftZ);
            var pUpright = new PrintLayer(map, shiftZ);
            float yBase = Altitudes.AltitudeFor(AltitudeLayer.LowPlant);
            float sortSpan = Mathf.Max(0.004f, (Altitudes.AltitudeFor(AltitudeLayer.MoteLow) - yBase) * 0.78f);
            float mapZ = Mathf.Max(1f, domH);
            var cols = new Color32[4];
            for (int i = 0; i < 4; i++) cols[i] = new Color32(255, 255, 255, 0);

            Rand.PushState();
            try
            {
                for (int idx = 0; idx < items.Count; idx++)
                {
                    int item = items[idx];
                    int dIdx = item >> 2;
                    int lx = (dIdx % domW) - wx, lz = (dIdx / domW) - wz;
                    if (!snap.IsExterior(lx, lz)) continue;
                    if (snap.feature[dIdx] == Snapshot.RoadBridge) continue;
                    object art = b.getPlantArt.Invoke(null, new object[] { item & 3 });
                    if (art == null) continue;
                    Material[] mats = (Material[])b.paMats.GetValue(art);
                    if (mats == null || mats.Length == 0) continue;
                    FloatRange sizeRange = (FloatRange)b.paSize.GetValue(art);
                    int slots = (int)b.paSlots.GetValue(art);
                    float keep = (float)b.paKeep.GetValue(art);
                    byte wind = (byte)b.paWind.GetValue(art);

                    TerrainDef td = snap.terrainDefs[snap.terrain[snap.Index(lx, lz)]];
                    if (td == null || !td.IsWater) continue;
                    Rand.Seed = new IntVec3(lx, 0, lz + (int)shiftZ).GetHashCode();
                    cols[1].a = cols[2].a = wind;
                    bool flat = wind == 0;
                    PrintLayer target = flat ? pFlat : pUpright;
                    bool marshy = td.HasTag("WaterMarshy");
                    float keepEff = marshy && !flat ? Mathf.Min(keep + 0.12f, 0.86f) : keep;
                    int gridN = slots == 1 ? 1 : 2;
                    for (int s = 0; s < slots; s++)
                    {
                        float sz = sizeRange.RandomInRange * (marshy && !flat ? Rand.Range(0.95f, 1.12f) : 1f);
                        Vector3 off = Gen.RandomHorizontalVector(0.28f / gridN);
                        float px = lx + ((s / gridN) + 0.5f) / gridN + off.x;
                        float pz = lz + ((s % gridN) + 0.5f) / gridN + off.z;
                        float py = flat ? yBase : yBase + 0.001f + sortSpan * (1f - Mathf.Clamp01((pz + wz) / mapZ));
                        Vector3 center = new Vector3(px, py, flat ? pz : pz + sz * 0.44f);
                        bool flip = Rand.Bool;
                        Material mat = mats[Rand.Range(0, mats.Length)];
                        if (Rand.Value > keepEff) continue;
                        Printer_Plane.PrintPlane(target, center, new Vector2(sz, sz), mat, 0f, flip, null, cols, 0f, (float)Rand.Range(0, 1024));
                    }
                }
            }
            finally { Rand.PopState(); }
            pFlat.Harvest(cp.worldParts);
            pUpright.Harvest(cp.uprightPlantParts);
            if (fr.banded)
            {
                void RaisePlants(List<DrawPart> parts)
                {
                    for (int i = 0; i < parts.Count; i++)
                    {
                        DrawPart dp = parts[i];
                        if (dp.mat == null) continue;
                        if (!raisedPlantMats.TryGetValue(dp.mat, out Material rm))
                        {
                            rm = new Material(dp.mat) { name = dp.mat.name + " (BTB raised)" };
                            rm.SetFloat("_ZWriteMode", 0f);
                            if (rm.renderQueue < 2700) rm.renderQueue = 2790;
                            raisedPlantMats[dp.mat] = rm;
                        }
                        dp.mat = rm;
                        parts[i] = dp;
                    }
                }
                RaisePlants(cp.worldParts);
                RaisePlants(cp.uprightPlantParts);
            }
        }

        private const int RiverFlowBlend = 6;
        private const int EdgeDetailCells = 6;

        private const float SeaBlend = 24f;
        private const float RiverDepthBlend = 16f;
        private const float BeachBlend = 8f;
        private const float ShoreBlend = 6f;
        public static string lastBankSeaDiag = "";

        // Realistic Water can select sand and riverbank, leaving mud without a palette
        // entry. Its nearest material can then be a distant beach. Use the live mix at
        // muddy pond edges only for the exterior pond and its three-cell painted shoreline.
        private void MatchPondBanks(TerrainDef bank, TerrainDef alt, TerrainDef[] terrain,
            Color32[] bed, byte[] kind, bool[] fresh, bool[] seaNear)
        {
            static bool Beach(TerrainDef t) => t == TerrainDefOf.Sand || t == TerrainDefOf.SoftSand || t.HasTag("Beach");
            if (bank == null || alt == null || Beach(bank) == Beach(alt) ||
                b.fPbC?.GetValue(hostComp) is not Color32[] live || live.Length != map.cellIndices.NumGridCells ||
                b.fBankDef?.GetValue(hostComp) != bank || b.fAltDef?.GetValue(hostComp) != alt) return;

            bool Pond(int i) => fresh[i] && kind[i] == 1 && seaNear?[i] != true &&
                !terrain[i].HasTag("WaterMarshy") && (bed[i].a & GroundPaint) != 0;
            bool Mud(int i) => kind[i] == 0 && seaNear?[i] != true &&
                (bed[i].a & GroundPaint) != 0 && terrain[i]?.HasTag("Mud") == true;
            bool MuddyEdge(int i) => Pond(i) && (Mud(i - 1) || Mud(i + 1) || Mud(i - domW) || Mud(i + domW));

            int sum = 0, count = 0;
            for (int z = 1; z < snap.sizeZ - 1; z++)
                for (int x = 1; x < snap.sizeX - 1; x++)
                {
                    int i = snap.Index(x, z);
                    if (!MuddyEdge(i)) continue;
                    sum += bed[i].g;
                    count++;
                }
            if (count == 0) return;
            byte mix = ToByte((float)sum / count);
            bool sandFirst = Beach(bank);
            if (sandFirst ? mix < 128 : mix >= 128) return;

            var pending = new Queue<int>();
            var shore = new Queue<int>();
            var seen = new bool[bed.Length];
            for (int z = 1; z < domH - 1; z++)
                for (int x = 1; x < domW - 1; x++)
                {
                    int i = z * domW + x;
                    if (MuddyEdge(i)) Visit(i);
                }
            // Finish the water first so the dry reach is measured from the waterline.
            while (pending.Count > 0)
            {
                int i = pending.Dequeue();
                shore.Enqueue(i);
                Expand(i, true);
            }
            for (int step = 0; step < 3 && shore.Count > 0; step++)
                for (int left = shore.Count; left > 0; left--)
                    Expand(shore.Dequeue(), false);

            void Expand(int i, bool water)
            {
                if (i % domW != 0) Visit(i - 1, water);
                if (i % domW != domW - 1) Visit(i + 1, water);
                if (i >= domW) Visit(i - domW, water);
                if (i + domW < bed.Length) Visit(i + domW, water);
            }

            void Visit(int i, bool water = true)
            {
                if (seen[i] || snap.InMap(i % domW - snap.widthX, i / domW - snap.widthZ)) return;
                if (water)
                {
                    if (!Pond(i)) return;
                    pending.Enqueue(i);
                }
                else
                {
                    if (kind[i] != 0 || (bed[i].a & GroundPaint) == 0 || seaNear?[i] == true ||
                        terrain[i] == null || Beach(terrain[i])) return;
                    shore.Enqueue(i);
                }
                seen[i] = true;
                if (sandFirst ? bed[i].g < mix : bed[i].g > mix) bed[i].g = mix;
            }
        }

        private void MatchMapBank(float[] distance, Color32[] field, Color32[] bed)
        {
            int count = map.cellIndices.NumGridCells;
            var liveBed = b.fPbC?.GetValue(hostComp) as Color32[];
            var liveDistance = b.fBsdC?.GetValue(hostComp) as float[];
            bool hasBed = liveBed?.Length == count && bed != null;
            bool hasDistance = liveDistance?.Length == count && distance != null && field != null;
            if (!hasBed && !hasDistance) return;

            int reach = (int)ShoreBlend;
            for (int z = -reach; z < snap.sizeZ + reach; z++)
                for (int x = -reach; x < snap.sizeX + reach; x++)
                {
                    if (!snap.InDomain(x, z) || snap.InMap(x, z)) continue;
                    int cx = Math.Clamp(x, 0, snap.sizeX - 1), cz = Math.Clamp(z, 0, snap.sizeZ - 1);
                    float edge = Math.Max(Math.Abs(x - cx), Math.Abs(z - cz));
                    float weight = Mathf.SmoothStep(1f, 0f, (edge - 1f) / ShoreBlend);
                    int target = snap.Index(x, z), source = snap.Index(cx, cz);
                    int live = map.cellIndices.CellToIndex(fr.Cell(cx, cz));
                    if (hasBed)
                        bed[target].g = ToByte(bed[target].g + weight * (liveBed[live].g - bed[source].g));
                    if (hasDistance)
                    {
                        distance[target] += weight * (liveDistance[live] - distance[source]);
                        field[target].a = EncodeBankDistance(distance[target]);
                    }
                }

            for (int z = 0; z < snap.sizeZ; z++)
                for (int x = 0; x < snap.sizeX; x++)
                {
                    int di = snap.Index(x, z), mi = map.cellIndices.CellToIndex(fr.Cell(x, z));
                    if (hasBed) bed[di].g = liveBed[mi].g;
                    if (hasDistance)
                    {
                        distance[di] = liveDistance[mi];
                        field[di].a = EncodeBankDistance(distance[di]);
                    }
                }
        }

        private static byte EncodeBankDistance(float distance) => ToByte((distance + 4f) * (255f / 16f));
        private static byte ToByte(float value) => (byte)Math.Clamp(Mathf.RoundToInt(value), 0, 255);

        private void BoxBlur(float[] cells, int width, int height, int radius, float[] scratch) =>
            b.blurSlice(cells, width, 0, height, radius, scratch);


        private Color32[] ReadHostTex(FieldInfo fi)
        {
            Texture2D t = fi?.GetValue(hostComp) as Texture2D;
            if (t == null || !t.isReadable || t.width != map.Size.x || t.height != map.Size.z) return null;
            try
            {
                Color32[] px = t.GetPixels32();
                return px != null && px.Length == map.cellIndices.NumGridCells ? px : null;
            }
            catch { return null; }
        }

        private void BuildExteriorPlume(byte[] kind, Color32[] pp, object res)
        {
            if (!anyRiver || !anyStill || kind == null || pp == null || pp.Length != domW * domH) return;
            float reach = b.fPlumeReach?.GetValue(hostComp) is float hr && hr > 0.5f ? hr : GetF<float>(res, "plumeReach");
            if (reach <= 0.5f) reach = 20f;
            extPlumeReach = reach;

            int n = domW * domH;
            var dist = new float[n];
            for (int i = 0; i < n; i++) dist[i] = 10000f;
            var pq = new PriorityQueue<int, float>();
            for (int i = 0; i < n; i++)
            {
                if (kind[i] != 2) continue;
                int x = i % domW, z = i / domW;
                bool touchesStill = false;
                for (int dz = -1; dz <= 1 && !touchesStill; dz++)
                {
                    int nz = z + dz;
                    if ((uint)nz >= (uint)domH) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = x + dx;
                        if ((uint)nx < (uint)domW && kind[nz * domW + nx] == 1) { touchesStill = true; break; }
                    }
                }
                if (touchesStill)
                {
                    dist[i] = 0f;
                    pq.Enqueue(i, 0f);
                }
            }

            while (pq.TryDequeue(out int el, out float prio))
            {
                if (prio > dist[el] || prio >= reach) continue;
                int x = el % domW, z = el / domW;
                for (int dz = -1; dz <= 1; dz++)
                {
                    int nz = z + dz;
                    if ((uint)nz >= (uint)domH) continue;
                    int row = nz * domW;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = x + dx;
                        if ((uint)nx >= (uint)domW) continue;
                        int nb = row + nx;
                        if (kind[nb] == 0) continue;
                        float nd = prio + ((dx != 0 && dz != 0) ? 1.4142f : 1f);
                        if (nd < dist[nb])
                        {
                            dist[nb] = nd;
                            pq.Enqueue(nb, nd);
                        }
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                pp[i].r = (kind[i] != 0 && dist[i] < reach)
                    ? (byte)Mathf.Clamp(Mathf.RoundToInt((1f - dist[i] / reach) * 255f), 0, 255)
                    : (byte)0;
            }
        }

        private void MatchMapSea(byte[] kind, Color32[] ps, Color32[] pst, Color32[] pf, Color32[] pp)
        {
            if (kind == null) return;
            byte[] mk = b.fKindC?.GetValue(hostComp) as byte[];
            int mn = map.cellIndices.NumGridCells;
            if (mk == null || mk.Length != mn) return;

            Color32[] mp = ps != null && ps.Length == kind.Length ? ReadHostTex(b.fSea) : null;
            Color32[] mSt = pst != null && pst.Length == kind.Length ? ReadHostTex(b.fStoneTint) : null;
            Color32[] mPf = pf != null && pf.Length == kind.Length ? ReadHostTex(b.fField) : null;
            bool hostFlooding = b.isMapFlooding != null && b.isMapFlooding(hostComp);
            Color32[] mPp = !hostFlooding && pp != null && pp.Length == kind.Length ? b.fPpC?.GetValue(hostComp) as Color32[] : null;
            if (mPp != null && mPp.Length != mn) mPp = null;

            int wx = snap.widthX, wz = snap.widthZ, sx = snap.sizeX, sz = snap.sizeZ;

            for (int lz = 0; lz < sz; lz++)
            {
                int row = (lz + wz) * domW + wx;
                for (int lx = 0; lx < sx; lx++)
                {
                    int di = row + lx;
                    int mi = map.cellIndices.CellToIndex(fr.Cell(lx, lz));
                    if (mp != null) ps[di] = mp[mi];
                    if (mSt != null) pst[di].a = mSt[mi].a;
                    if (mPp != null) pp[di].r = mPp[mi].r;
                    if (mPf != null)
                    {
                        pf[di].r = mPf[mi].r;
                        pf[di].g = mPf[mi].g;
                        if (mk[mi] == 2) pf[di].b = mPf[mi].b;
                    }
                }
            }

            int reach = Mathf.CeilToInt(Mathf.Max(Mathf.Max(SeaBlend, RiverDepthBlend), Mathf.Max(BeachBlend, ShoreBlend))) + 1;
            for (int lz = -reach; lz < sz + reach; lz++)
            {
                for (int lx = -reach; lx < sx + reach; lx++)
                {
                    if (!snap.IsExterior(lx, lz)) continue;
                    int di = (lz + wz) * domW + (lx + wx);
                    if (di < 0 || di >= kind.Length) continue;
                    int cx = Mathf.Clamp(lx, 0, sx - 1), cz = Mathf.Clamp(lz, 0, sz - 1);
                    int mi = map.cellIndices.CellToIndex(fr.Cell(cx, cz));
                    float dx = lx - cx, dz = lz - cz, d = Mathf.Sqrt(dx * dx + dz * dz);

                    if (kind[di] != 0 && mk[mi] != 0)
                    {
                        float t = Mathf.Clamp01((d - 1f) / SeaBlend);
                        float w = 1f - t * t * (3f - 2f * t);
                        if (w > 0f)
                        {
                            if (mp != null)
                            {
                                Color32 a = ps[di], m = mp[mi];
                                float extCoast = a.r * (36f / 255f) - 4f;
                                float wSea = (kind[di] == 1 && d > 2f && m.g > a.g && extCoast < 4f)
                                    ? w * Mathf.Lerp(1f, Mathf.Clamp01(extCoast / 4f), Mathf.Clamp01((d - 2f) / 3f))
                                    : w;
                                ps[di] = new Color32(
                                    (byte)Mathf.RoundToInt(Mathf.Lerp(a.r, m.r, wSea)),
                                    (byte)Mathf.RoundToInt(Mathf.Lerp(a.g, m.g, wSea)),
                                    (byte)Mathf.RoundToInt(Mathf.Lerp(a.b, m.b, wSea)),
                                    (byte)Mathf.RoundToInt(Mathf.Lerp(a.a, m.a, wSea)));
                            }
                            if (mSt != null)
                            {
                                pst[di].a = (byte)Mathf.RoundToInt(Mathf.Lerp(pst[di].a, mSt[mi].a, w));
                            }
                            if (mPp != null)
                            {
                                pp[di].r = (byte)Mathf.RoundToInt(Mathf.Lerp(pp[di].r, mPp[mi].r, w));
                            }
                        }
                        if (mPf != null)
                        {
                            float tr = Mathf.Clamp01((d - 1f) / RiverDepthBlend);
                            float wr = 1f - tr * tr * (3f - 2f * tr);
                            if (wr > 0f)
                            {
                                pf[di].g = (byte)Mathf.RoundToInt(Mathf.Lerp(pf[di].g, mPf[mi].g, wr));
                                if (kind[di] == 2 && mk[mi] == 2)
                                    pf[di].b = (byte)Mathf.RoundToInt(Mathf.Lerp(pf[di].b, mPf[mi].b, wr));
                            }
                        }
                    }
                    else if (kind[di] == 0 && mk[mi] == 0 && d <= BeachBlend + 1f && mp != null && ps[di].a > 0 && mp[mi].a > 0)
                    {
                        float tb = Mathf.Clamp01((d - 1f) / BeachBlend);
                        float wb = 1f - tb * tb * (3f - 2f * tb);
                        if (wb > 0f)
                        {
                            Color32 a = ps[di], m = mp[mi];
                            ps[di] = new Color32(
                                (byte)Mathf.RoundToInt(Mathf.Lerp(a.r, m.r, wb)),
                                (byte)Mathf.RoundToInt(Mathf.Lerp(a.g, m.g, wb)),
                                (byte)Mathf.RoundToInt(Mathf.Lerp(a.b, m.b, wb)),
                                (byte)Mathf.RoundToInt(Mathf.Lerp(a.a, m.a, wb)));
                            if (mSt != null) pst[di].a = (byte)Mathf.RoundToInt(Mathf.Lerp(pst[di].a, mSt[mi].a, wb));
                        }
                    }

                    if (mPf != null && d <= ShoreBlend + 1f && (kind[di] != 0) == (mk[mi] != 0))
                    {
                        float ts = Mathf.Clamp01((d - 1f) / ShoreBlend);
                        float ws = 1f - ts * ts * (3f - 2f * ts);
                        if (ws > 0f)
                        {
                            pf[di].r = (byte)Mathf.RoundToInt(Mathf.Lerp(pf[di].r, mPf[mi].r, ws));
                            if (kind[di] == 0 && mk[mi] == 0)
                                pf[di].g = (byte)Mathf.RoundToInt(Mathf.Lerp(pf[di].g, mPf[mi].g, ws));
                        }
                    }
                }
            }

            Vector2 seaDir = b.fHasSeaDir != null && (bool)b.fHasSeaDir.GetValue(hostComp) && b.fSeaDir != null
                ? (Vector2)b.fSeaDir.GetValue(hostComp)
                : Vector2.zero;
            lastBankSeaDiag += $"; seaDir={seaDir}, mp={(mp != null)}, mSt={(mSt != null)}, mPf={(mPf != null)}, mPp={(mPp != null)}";
        }

        private void MatchMapMarsh(byte[] kind, Color32[] toxPx, bool[] realSea, TerrainDef[] topT, TerrainDef[] baseT)
        {
            if (toxPx == null || kind == null || toxPx.Length != domW * domH) return;
            int mn = map.cellIndices.NumGridCells;
            int wx = snap.widthX, wz = snap.widthZ, sx = snap.sizeX, sz = snap.sizeZ;

            Color32[] hostTox = ReadHostTex(b.fToxTex);
            byte[] hostMarsh = b.fMarshC?.GetValue(hostComp) as byte[];
            if (hostMarsh != null && hostMarsh.Length != mn) hostMarsh = null;
            byte[] hostKind = b.fKindC?.GetValue(hostComp) as byte[];
            if (hostKind != null && hostKind.Length != mn) hostKind = null;
            bool floodMidLoad = (b.isMapFlooding != null && b.isMapFlooding(hostComp)) || (cov != null && cov.anyFlood);

            if (hostTox != null || hostMarsh != null)
            {
                for (int lz = 0; lz < sz; lz++)
                {
                    int row = (lz + wz) * domW + wx;
                    for (int lx = 0; lx < sx; lx++)
                    {
                        int di = row + lx;
                        int mi = map.cellIndices.CellToIndex(fr.Cell(lx, lz));
                        if (hostTox != null)
                        {
                            toxPx[di].r = hostTox[mi].r;
                            toxPx[di].g = hostTox[mi].g;
                            toxPx[di].a = (floodMidLoad && hostMarsh != null) ? hostMarsh[mi] : hostTox[mi].a;
                        }
                        else
                        {
                            toxPx[di].a = hostMarsh[mi];
                        }
                    }
                }

                int reach = Mathf.CeilToInt(ShoreBlend) + 1;
                for (int lz = -reach; lz < sz + reach; lz++)
                {
                    for (int lx = -reach; lx < sx + reach; lx++)
                    {
                        if (!snap.IsExterior(lx, lz)) continue;
                        int di = (lz + wz) * domW + (lx + wx);
                        if ((uint)di >= (uint)toxPx.Length || kind[di] != 1) continue;
                        TerrainDef tTop = topT[di], tBase = baseT[di];
                        bool isSea = (realSea != null && realSea[di])
                            || (tTop != null && tTop.IsOcean)
                            || (tBase != null && tBase.IsOcean);
                        bool isHot = b.isHotSpring != null
                            && ((tTop != null && b.isHotSpring(tTop)) || (tBase != null && b.isHotSpring(tBase)));
                        if (isSea || isHot) continue;

                        int cx = Mathf.Clamp(lx, 0, sx - 1), cz = Mathf.Clamp(lz, 0, sz - 1);
                        int mi = map.cellIndices.CellToIndex(fr.Cell(cx, cz));
                        if (hostKind != null && hostKind[mi] != 1) continue;

                        float dx = lx - cx, dz = lz - cz, d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d > ShoreBlend + 1f) continue;
                        float t = Mathf.Clamp01((d - 1f) / ShoreBlend);
                        float w = 1f - t * t * (3f - 2f * t);
                        if (w <= 0f) continue;
                        byte hA = (floodMidLoad && hostMarsh != null) ? hostMarsh[mi] : (hostTox != null ? hostTox[mi].a : hostMarsh[mi]);
                        toxPx[di].a = (byte)Mathf.RoundToInt(Mathf.Lerp(toxPx[di].a, hA, w));
                    }
                }
            }

            if (!anyMarsh)
            {
                for (int dz = 0; dz < domH && !anyMarsh; dz++)
                {
                    int lz = dz - wz;
                    int row = dz * domW;
                    for (int dx = 0; dx < domW; dx++)
                    {
                        if (!snap.IsExterior(dx - wx, lz)) continue;
                        if (toxPx[row + dx].a > 16) { anyMarsh = true; break; }
                    }
                }
            }
        }

        private void MatchMapRapids(byte[] kind, Color32[] pv, Color32[] pc)
        {
            lastRapidsScale = 1f;
            byte[] mk = b.fKindC?.GetValue(hostComp) as byte[];
            Color32[] mv = b.fPvC?.GetValue(hostComp) as Color32[];
            int mn = map.cellIndices.NumGridCells;
            if (mk == null || mv == null || mk.Length != mn || mv.Length != mn || kind == null || pv == null || pv.Length != kind.Length) return;
            long inSum = 0; int inN = 0;
            for (int lz = 0; lz < snap.sizeZ; lz++)
                for (int lx = 0; lx < snap.sizeX; lx++)
                {
                    int i = map.cellIndices.CellToIndex(fr.Cell(lx, lz));
                    if (mk[i] == 2) { inSum += mv[i].a; inN++; }
                }
            long exSum = 0; int exN = 0;
            for (int i = 0; i < kind.Length; i++)
            {
                if (kind[i] != 2 || !snap.IsExterior(i % domW - snap.widthX, i / domW - snap.widthZ)) continue;
                exSum += pv[i].a; exN++;
            }
            if (inN < 16 || exN < 16 || exSum == 0) return;
            float f = Mathf.Clamp01((inSum / (float)inN) / (exSum / (float)exN));
            lastRapidsScale = f;
            if (f >= 0.95f) return;
            for (int i = 0; i < kind.Length; i++)
            {
                if (kind[i] != 2) continue;
                pv[i].a = (byte)(pv[i].a * f);
                if (pc != null && pc.Length == kind.Length && pc[i].r != 0 && (uint)(i * 2654435761u) / 4294967296f > f) pc[i].r = 0;
            }
        }

        public static float lastRapidsScale = 1f;
        public static string lastReeds = "";

        private void MatchMapReeds(byte[] kind, List<int>[] plants)
        {
            if (kind == null || plants == null || plants.Length == 0) return;
            object settings = b.settingsField?.GetValue(null);
            if (settings != null && ((b.sKeepVanillaPlants != null && (bool)b.sKeepVanillaPlants.GetValue(settings)) || (b.sReeds != null && !(bool)b.sReeds.GetValue(settings))))
                return;
            byte[] mk = AccessTools.Field(hostComp.GetType(), "kindC")?.GetValue(hostComp) as byte[];
            List<int>[] mp = AccessTools.Field(hostComp.GetType(), "plants")?.GetValue(hostComp) as List<int>[];
            int mn = map.cellIndices.NumGridCells, msx = map.Size.x;
            if (mk == null || mp == null || mk.Length != mn) return;
            bool MapBank(int i)
            {
                if (mk[i] != 2) return false;
                int x = i % msx, z = i / msx;
                return (x > 0 && mk[i - 1] == 0) || (x < msx - 1 && mk[i + 1] == 0) || (z > 0 && mk[i - msx] == 0) || (i + msx < mn && mk[i + msx] == 0);
            }
            var inBand = new HashSet<int>();
            int inBank = 0;
            for (int lz = 0; lz < snap.sizeZ; lz++)
                for (int lx = 0; lx < snap.sizeX; lx++)
                {
                    int i = map.cellIndices.CellToIndex(fr.Cell(lx, lz));
                    inBand.Add(i);
                    if (MapBank(i)) inBank++;
                }
            var inCells = new HashSet<int>();
            foreach (List<int> l in mp) if (l != null) foreach (int it in l) if ((it & 3) == 1 && inBand.Contains(it >> 2)) inCells.Add(it >> 2);
            if (inBank < 16) return;
            float target = Mathf.Clamp01(inCells.Count / (float)inBank);

            bool ExtBank(int i)
            {
                if (kind[i] != 2) return false;
                int x = i % domW, z = i / domW;
                return (x > 0 && kind[i - 1] == 0) || (x < domW - 1 && kind[i + 1] == 0) || (z > 0 && kind[i - domW] == 0) || (z < domH - 1 && kind[i + domW] == 0);
            }
            var exCells = new HashSet<int>();
            foreach (List<int> l in plants) if (l != null) foreach (int it in l) exCells.Add(it >> 2);
            var bank = new List<int>();
            int have = 0;
            for (int i = 0; i < kind.Length; i++)
            {
                if (!ExtBank(i) || !snap.IsExterior(i % domW - snap.widthX, i / domW - snap.widthZ)) continue;
                if (exCells.Contains(i)) have++; else bank.Add(i);
            }
            int total = have + bank.Count;
            int want = Mathf.RoundToInt(target * total) - have;
            lastReeds = $"in-map {inCells.Count}/{inBank} bank cells, exterior {have}/{total}, adding {Math.Max(0, want)}";
            if (want <= 0 || bank.Count == 0) return;
            float Hash(int x, int z, int k) { uint h = (uint)(x * 73856093 ^ z * 19349663 ^ k * 83492791 ^ snap.seed); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (h & 0xFFFFFF) / 16777216f; }
            float Clump(int i) { int x = i % domW - snap.widthX, z = i / domW - snap.widthZ; return Hash(Mathf.FloorToInt(x / 5f), Mathf.FloorToInt(z / 5f), 1) * 0.75f + Hash(x, z, 2) * 0.25f; }
            bank.Sort((a, c) => Clump(c).CompareTo(Clump(a)));
            int secW = (domW + 16) / 17;
            for (int k = 0; k < want && k < bank.Count; k++)
            {
                int i = bank[k];
                int sec = (i % domW) / 17 + (i / domW) / 17 * secW;
                if (sec < 0 || sec >= plants.Length) sec = 0;
                (plants[sec] ?? (plants[sec] = new List<int>())).Add((i << 2) | 1);
            }
        }

        public static string lastDiag = "";

        public static string Diag(byte[] kind, Color32[] pv, List<int>[] plants, Func<int, bool> keep)
        {
            if (kind == null || pv == null || pv.Length != kind.Length) return "no data";
            int river = 0, strong = 0; long sum = 0;
            for (int i = 0; i < kind.Length; i++)
            {
                if (kind[i] != 2 || !keep(i)) continue;
                river++; sum += pv[i].a; if (pv[i].a > 60) strong++;
            }
            int pl = 0; var kinds = new int[4];
            if (plants != null) foreach (List<int> l in plants) if (l != null) foreach (int it in l) if (keep(it >> 2)) { pl++; kinds[it & 3]++; }
            return $"river cells {river}, foam mean {(river > 0 ? sum / (float)river : 0f):0.0}/255, strong {strong}, plants {pl} (art {kinds[0]}/{kinds[1]}/{kinds[2]}/{kinds[3]})";
        }

        private void MatchMapRiverFlow(byte[] kind, Color32[] pv, Color32[] pc, Color32[] pd)
        {
            int n = domW * domH;
            int wx = snap.widthX, wz = snap.widthZ, sx = snap.sizeX, sz = snap.sizeZ;
            bool hasFlow = pv != null && pv.Length == n;
            var anchored = anyRiver && hasFlow && kind?.Length == n ? ExtendRiverFlow(kind, pv) : null;
            bool hasRocks = pc?.Length == n, hasDecor = pd?.Length == n;
            int reach = Math.Max(EdgeDetailCells, RiverFlowBlend);

            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int oz = lz < 0 ? -lz : lz >= sz ? lz - sz + 1 : 0;
                if (oz > reach) continue;
                for (int lx = Math.Max(-wx, -reach); lx < sx + Math.Min(wx, reach); lx++)
                {
                    int ox = lx < 0 ? -lx : lx >= sx ? lx - sx + 1 : 0;
                    int d = Math.Max(ox, oz);
                    if (d == 0) continue;
                    int i = dz * domW + lx + wx;
                    if (hasFlow && d <= RiverFlowBlend && anchored?.ContainsKey(i) != true)
                    {
                        float t = (d - 1f) / RiverFlowBlend;
                        pv[i].a = (byte)(pv[i].a * t * t * (3f - 2f * t));
                    }
                    if (d > EdgeDetailCells) continue;
                    if (hasRocks) pc[i].r = 0;
                    if (hasDecor) pd[i] = default;
                }
            }
        }

        private Dictionary<int, (int depth, Color32 flow)> ExtendRiverFlow(byte[] kind, Color32[] pv)
        {
            byte[] hostKind = b.fKindC?.GetValue(hostComp) as byte[];
            Color32[] hostFlow = b.fPvC?.GetValue(hostComp) as Color32[];
            int mapCells = map.cellIndices.NumGridCells;
            if (hostKind?.Length != mapCells || hostFlow?.Length != mapCells) return null;

            int sx = snap.sizeX, sz = snap.sizeZ;
            const int overlap = 4;
            for (int z = 0; z < sz; z++)
            {
                int src = map.cellIndices.CellToIndex(fr.Cell(0, z));
                int dst = snap.Index(0, z);
                if (z < overlap || z >= sz - overlap || sx <= 2 * overlap)
                    Array.Copy(hostFlow, src, pv, dst, sx);
                else
                {
                    Array.Copy(hostFlow, src, pv, dst, overlap);
                    Array.Copy(hostFlow, src + sx - overlap, pv, dst + sx - overlap, overlap);
                }
            }

            var anchors = new Dictionary<int, (int depth, Color32 flow)>();
            var frontier = new Queue<int>();
            bool ExteriorRiver(int x, int z) => snap.IsExterior(x, z) && kind[snap.Index(x, z)] == 2;

            void Seed(int x, int z, int ex, int ez)
            {
                int mi = map.cellIndices.CellToIndex(fr.Cell(x, z));
                if (hostKind[mi] != 2 || !ExteriorRiver(ex, ez)) return;
                int i = snap.Index(ex, ez);
                anchors.Add(i, (0, hostFlow[mi]));
                frontier.Enqueue(i);
            }

            for (int x = 0; x < sx; x++)
            {
                Seed(x, 0, x, -1);
                Seed(x, sz - 1, x, sz);
            }
            for (int z = 0; z < sz; z++)
            {
                Seed(0, z, -1, z);
                Seed(sx - 1, z, sx, z);
            }

            void Visit(int x, int z, int depth)
            {
                if (!ExteriorRiver(x, z)) return;
                int i = snap.Index(x, z);
                if (anchors.TryAdd(i, (depth, default))) frontier.Enqueue(i);
            }

            while (frontier.TryDequeue(out int i))
            {
                int x = snap.LocalX(i), z = snap.LocalZ(i);
                var (depth, flow) = anchors[i];
                if (depth > 0)
                {
                    Vector4 sum = default;
                    int weight = 0;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (!snap.InDomain(nx, nz) || !anchors.TryGetValue(snap.Index(nx, nz), out var parent) || parent.depth != depth - 1) continue;
                            bool diagonal = dx != 0 && dz != 0;
                            if (diagonal && (!ExteriorRiver(nx, z) || !ExteriorRiver(x, nz))) continue;
                            int w = diagonal ? 1 : 2;
                            sum += new Vector4(parent.flow.r, parent.flow.g, parent.flow.b, parent.flow.a) * w;
                            weight += w;
                        }
                    Vector4 mean = sum / weight;
                    flow = new Color32((byte)Mathf.RoundToInt(mean.x), (byte)Mathf.RoundToInt(mean.y),
                        (byte)Mathf.RoundToInt(mean.z), (byte)Mathf.RoundToInt(mean.w));
                    anchors[i] = (depth, flow);
                }

                float t = depth / (float)RiverFlowBlend;
                pv[i] = Color32.Lerp(flow, pv[i], t * t * (3f - 2f * t));
                if (depth + 1 >= RiverFlowBlend) continue;
                Visit(x - 1, z, depth + 1);
                Visit(x + 1, z, depth + 1);
                Visit(x, z - 1, depth + 1);
                Visit(x, z + 1, depth + 1);
            }
            return anchors;
        }

        private int FindChunkIndex(int lx, int lz)
        {
            for (int i = 0; i < chunks.Length; i++)
            {
                ExteriorChunk c = chunks[i];
                if (lx >= c.minX && lx <= c.maxX && lz >= c.minZ && lz <= c.maxZ) return i;
            }
            return -1;
        }

        private void CollectExteriorSubRects(int x0, int z0, int x1, int z1, List<(int, int, int, int)> outRects)
        {
            int sx = snap.sizeX, sz = snap.sizeZ;
            if (x1 < 0 || x0 >= sx || z1 < 0 || z0 >= sz)
            {
                outRects.Add((x0, z0, x1, z1));
                return;
            }
            if (x0 < 0) outRects.Add((x0, z0, Mathf.Min(x1, -1), z1));
            if (x1 >= sx) outRects.Add((Mathf.Max(x0, sx), z0, x1, z1));
            int mx0 = Mathf.Max(x0, 0), mx1 = Mathf.Min(x1, sx - 1);
            if (mx0 <= mx1)
            {
                if (z0 < 0) outRects.Add((mx0, z0, mx1, Mathf.Min(z1, -1)));
                if (z1 >= sz) outRects.Add((mx0, Mathf.Max(z0, sz), mx1, z1));
            }
        }

        private static DrawPart MakeSheetQuad(int x0, int z0, int x1, int z1, int wx, int wz, float y, Material mat)
        {
            var mesh = new Mesh { name = mat.name + "_Quad" };
            mesh.SetVertices(new[]
            {
                new Vector3(x0 + wx, y, z0 + wz),
                new Vector3(x0 + wx, y, z1 + wz),
                new Vector3(x1 + wx, y, z1 + wz),
                new Vector3(x1 + wx, y, z0 + wz),
            });
            mesh.SetUVs(0, new[]
            {
                new Vector2(wx, wz),
                new Vector2(wx, wz),
                new Vector2(wx, wz),
                new Vector2(wx, wz),
            });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.RecalculateBounds();
            return new DrawPart { mesh = mesh, mat = mat, layer = 0, minX = x0, minZ = z0, maxX = x1, maxZ = z1 };
        }

        private Texture2D MakeTex(Color32[] px, string name, FilterMode filter, bool skipIfAllZero = false)
        {
            if (px == null || px.Length != domW * domH) return null;
            if (skipIfAllZero)
            {
                bool any = false;
                for (int i = 0; i < px.Length; i++)
                    if (px[i].r != 0 || px[i].g != 0 || px[i].b != 0 || px[i].a != 0) { any = true; break; }
                if (!any) return null;
            }
            var t = new Texture2D(domW, domH, TextureFormat.RGBA32, false, true)
            {
                name = name,
                filterMode = filter,
                wrapMode = TextureWrapMode.Clamp
            };
            t.SetPixels32(px);
            t.Apply(false, false);
            return t;
        }

        private void UpdateExteriorFlood()
        {
            floodDirty = false;
            if (cov == null || baseKind == null) return;
            sampledFlood = cov.floodVersion;
            if (!cov.anyFlood)
            {
                if (floodActive) ClearExteriorFlood();
                return;
            }

            int n = domW * domH;
            int wx = snap.widthX, wz = snap.widthZ, sx = snap.sizeX, sz = snap.sizeZ;
            var fl = new bool[n];
            var curDef = new TerrainDef[n];
            bool anyExtFl = false;
            TerrainGrid tg = map.terrainGrid;
            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    if (baseKind[idx] != 0) continue;
                    if (snap.InMap(lx, lz))
                    {
                        if (!fr.Contains(lx, lz)) continue;
                        TerrainDef temp = tg.TempTerrainAt(fr.Cell(lx, lz));
                        if (temp != null && temp.IsWater && b.ours(temp))
                        {
                            fl[idx] = true;
                            curDef[idx] = temp;
                        }
                    }
                    else
                    {
                        TerrainDef fd = cov.FloodDefAtIndex(snap.Index(lx, lz));
                        if (fd != null && b.ours(fd))
                        {
                            fl[idx] = true;
                            curDef[idx] = fd;
                            anyExtFl = true;
                        }
                    }
                }
            }

            if (!anyExtFl)
            {
                if (floodActive) ClearExteriorFlood();
                return;
            }

            bool isSeasonal = ThingDefOf.SeasonalFlood != null && map.listerThings.ThingsOfDef(ThingDefOf.SeasonalFlood).Count > 0;
            TerrainDef hsFlood = DefDatabase<TerrainDef>.GetNamedSilentFail("SpringFlood");
            byte[] rfl = LabelFloodConnections(fl, curDef, hsFlood, isSeasonal);

            int numRiverFl = 0, numStillFl = 0, numSheetFl = 0;
            bool anyMarshFlood = false, anyToxicFlood = false, anySpringFlood = false;
            for (int i = 0; i < n; i++)
            {
                if (rfl[i] == 1) numRiverFl++;
                else if (rfl[i] == 2) numStillFl++;
                else if (fl[i]) numSheetFl++;
                if (!fl[i]) continue;
                TerrainDef td = curDef[i];
                if (td == hsFlood) anySpringFlood = true;
                else if (td.defName == "MarshFlood") anyMarshFlood = true;
                if (td.toxicBuildupFactor > 0f) anyToxicFlood = true;
            }

            bool[] floodBlocked = null;
            bool[] emptyTide = null;
            if (numRiverFl > 0 || numStillFl > 0)
            {
                floodBlocked = new bool[n];
                emptyTide = new bool[n];
                EdificeGrid eg = map.edificeGrid;
                for (int dz = 0; dz < domH; dz++)
                {
                    int lz = dz - wz;
                    int row = dz * domW;
                    for (int dx = 0; dx < domW; dx++)
                    {
                        int lx = dx - wx;
                        int idx = row + dx;
                        if (baseKind[idx] != 0 || rfl[idx] != 0) continue;
                        if (snap.InMap(lx, lz))
                        {
                            if (!fr.Contains(lx, lz)) continue;
                            IntVec3 c = fr.Cell(lx, lz);
                            Building ed = eg[c];
                            bool impass = ed != null && ed.def.passability == Traversability.Impassable;
                            floodBlocked[idx] = impass || tg.FoundationAt(c) != null;
                        }
                        else
                        {
                            floodBlocked[idx] = (baseWaterFlags[idx] & 8) != 0;
                        }
                    }
                }
            }

            if ((numRiverFl > 0 || numStillFl > 0) && b.tideFields != null)
            {
                if (extTidePx == null)
                {
                    floodJobGen++;
                    floodJob = null;
                    byte[] fields = b.tideFields(baseKind, baseRealSea, emptyTide, rfl, null, null, floodBlocked, null, domW, domH);
                    if (fields != null)
                    {
                        lastExtTideBytes = fields;
                        ApplyExtTideFields(fields, instant: true);
                    }
                }
                else
                {
                    int gen = ++floodJobGen;
                    byte[] kindRef = baseKind;
                    bool[] seaRef = baseRealSea;
                    bool[] emptyRef = emptyTide;
                    int dw = domW, dh = domH;
                    var tf = b.tideFields;
                    floodJob = Task.Run(() => (gen, tf(kindRef, seaRef, emptyRef, rfl, null, null, floodBlocked, null, dw, dh)));
                }
            }
            else
            {
                floodJobGen++;
                floodJob = null;
                lastExtTideBytes = null;
                hasExtTide = false;
                anchoredHostTide = false;
                BindTextureOnAll(TideId, ClearTex);
                BindTextureOnAll(ShoreId, ClearTex);
            }

            bool[] gapC = null;
            if (numRiverFl > 0 && b.gapMethod != null)
            {
                emptyTide ??= new bool[n];
                gapC = b.gapMethod(baseKind, baseRealSea, emptyTide, rfl, floodBlocked, domW, domH);
            }

            if (plumePx != null && plumeTex != null)
            {
                for (int i = 0; i < n; i++)
                {
                    plumePx[i].r = basePlumeR[i];
                    plumePx[i].g = cov.IceByteAt(i);
                    plumePx[i].b = (anySpringFlood && curDef[i] == hsFlood) ? Math.Max(basePlumeB[i], (byte)102) : basePlumeB[i];
                    plumePx[i].a = (byte)((baseKind[i] != 0 || fl[i]) ? 255 : 0);
                }
                if ((anyRiver || numRiverFl > 0) && (anyStill || numStillFl > 0))
                {
                    var dist = new float[n];
                    for (int i = 0; i < n; i++) dist[i] = 10000f;
                    var pq = new PriorityQueue<int, float>();
                    bool IsRiverSrc(int idx) => baseKind[idx] == 2 || rfl[idx] == 1 || (gapC != null && gapC[idx]);
                    bool IsStillTgt(int idx) => baseKind[idx] == 1 || rfl[idx] == 2;
                    for (int i = 0; i < n; i++)
                    {
                        if (!IsRiverSrc(i) || (baseWaterFlags[i] & 8) != 0) continue;
                        int x = i % domW, z = i / domW;
                        bool touches = false;
                        for (int dz = -1; dz <= 1 && !touches; dz++)
                        {
                            int nz = z + dz;
                            if ((uint)nz >= (uint)domH) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0) continue;
                                int nx = x + dx;
                                if ((uint)nx < (uint)domW && (baseWaterFlags[nz * domW + nx] & 8) == 0 && IsStillTgt(nz * domW + nx)) { touches = true; break; }
                            }
                        }
                        if (touches) { dist[i] = 0f; pq.Enqueue(i, 0f); }
                    }
                    while (pq.TryDequeue(out int el, out float prio))
                    {
                        if (prio > dist[el] || prio >= extPlumeReach) continue;
                        int x = el % domW, z = el / domW;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            int nz = z + dz;
                            if ((uint)nz >= (uint)domH) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0) continue;
                                int nx = x + dx;
                                if ((uint)nx >= (uint)domW) continue;
                                int nb = nz * domW + nx;
                                if ((baseWaterFlags[nb] & 8) != 0 || (baseKind[nb] == 0 && !IsRiverSrc(nb) && !IsStillTgt(nb))) continue;
                                float nd = prio + ((dx != 0 && dz != 0) ? 1.4142f : 1f);
                                if (nd < dist[nb]) { dist[nb] = nd; pq.Enqueue(nb, nd); }
                            }
                        }
                    }
                    for (int i = 0; i < n; i++)
                        plumePx[i].r = ((baseKind[i] != 0 || IsRiverSrc(i) || IsStillTgt(i)) && dist[i] < extPlumeReach)
                            ? (byte)Mathf.Clamp(Mathf.RoundToInt((1f - dist[i] / extPlumeReach) * 255f), 0, 255)
                            : (byte)0;
                    Color32[] mPp = b.fPpC?.GetValue(hostComp) as Color32[];
                    if (mPp != null && mPp.Length == map.cellIndices.NumGridCells)
                    {
                        for (int lz = 0; lz < sz; lz++)
                            for (int lx = 0; lx < sx; lx++)
                                plumePx[(lz + wz) * domW + (lx + wx)].r = mPp[map.cellIndices.CellToIndex(fr.Cell(lx, lz))].r;
                    }
                }
                plumeTex.SetPixels32(plumePx);
                plumeTex.Apply(false, false);
            }

            toxWorkPx ??= new Color32[n];
            Array.Copy(baseToxPx, toxWorkPx, n);
            for (int i = 0; i < n; i++)
            {
                byte rflB = rfl[i];
                bool sheetHere = fl[i] && rflB == 0;
                toxWorkPx[i].b = (byte)(rflB == 2 ? 64 : (sheetHere ? 255 : 0));
            }
            if (numSheetFl > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    if (baseKind[i] == 0 || toxWorkPx[i].b != 0) continue;
                    int x = i % domW, z = i / domW;
                    bool adj = false;
                    for (int dz = -1; dz <= 1 && !adj; dz++)
                    {
                        int nz = z + dz;
                        if ((uint)nz >= (uint)domH) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            if ((uint)nx < (uint)domW && fl[nz * domW + nx] && rfl[nz * domW + nx] == 0) { adj = true; break; }
                        }
                    }
                    if (adj) toxWorkPx[i].b = 255;
                }
            }
            if (anyMarshFlood || (anyMarsh && numStillFl > 0))
            {
                var mNum = new float[n];
                var mDen = new float[n];
                var mTmp = new float[n];
                var mSeen = new bool[n];
                var mq = new Queue<int>();
                for (int i = 0; i < n; i++)
                {
                    if (baseKind[i] == 1 && (baseWaterFlags[i] & 1) != 0 && (baseWaterFlags[i] & 4) == 0)
                    {
                        mSeen[i] = true;
                        mNum[i] = baseMarshC[i] / 255f;
                        mDen[i] = 1f;
                        mq.Enqueue(i);
                    }
                }
                ExtendFloodValues(mq, mSeen, rfl, null, 2, mNum);
                for (int i = 0; i < n; i++)
                    if (mSeen[i]) mDen[i] = 1f;
                if (anyMarshFlood)
                {
                    for (int i = 0; i < n; i++)
                        if (fl[i] && !mSeen[i] && curDef[i].defName == "MarshFlood") { mNum[i] = 1f; mDen[i] = 1f; }
                }
                for (int pass = 0; pass < 2; pass++)
                {
                    BoxBlur(mNum, domW, domH, 3, mTmp);
                    BoxBlur(mDen, domW, domH, 3, mTmp);
                }
                for (int i = 0; i < n; i++)
                {
                    if ((baseKind[i] != 1 || rfl[i] != 0) && mDen[i] > 0.0001f)
                        toxWorkPx[i].a = (byte)Mathf.Clamp(Mathf.RoundToInt(mNum[i] / mDen[i] * 255f), 0, 255);
                }
                Color32[] hostTox = ReadHostTex(b.fToxTex);
                if (hostTox != null)
                {
                    for (int lz = 0; lz < sz; lz++)
                        for (int lx = 0; lx < sx; lx++)
                            toxWorkPx[(lz + wz) * domW + (lx + wx)].a = hostTox[map.cellIndices.CellToIndex(fr.Cell(lx, lz))].a;
                }
            }
            if (anyToxicFlood)
            {
                var toxF = new float[n];
                var toxTmp = new float[n];
                bool anyT = false, anyC = false;
                for (int i = 0; i < n; i++)
                {
                    if (fl[i] && curDef[i].toxicBuildupFactor > 0f)
                    {
                        toxF[i] = 1f; anyT = true;
                    }
                    else if (baseKind[i] != 0 || fl[i])
                    {
                        float curR = baseToxPx[i].r / 255f;
                        toxF[i] = curR;
                        if (curR > 0f) anyT = true; else anyC = true;
                    }
                    else toxF[i] = -1f;
                }
                if (anyT && anyC)
                {
                    for (int pass = 0; pass < 2; pass++)
                    {
                        FilterToxicWater(toxF, toxTmp, domW, domH, 1, domW);
                        FilterToxicWater(toxTmp, toxF, domH, domW, domW, 1);
                    }
                }
                for (int z = 0; z < domH; z++)
                {
                    int row = z * domW;
                    for (int x = 0; x < domW; x++)
                    {
                        int idx = row + x;
                        float v = toxF[idx];
                        if (v < 0f)
                        {
                            float s = 0f, c = 0f;
                            for (int dz = Math.Max(0, z - 1); dz <= Math.Min(domH - 1, z + 1); dz++)
                                for (int dx = Math.Max(0, x - 1); dx <= Math.Min(domW - 1, x + 1); dx++)
                                {
                                    float nv = toxF[dz * domW + dx];
                                    if (nv >= 0f) { s += nv; c++; }
                                }
                            v = c > 0f ? s / c : 0f;
                        }
                        toxWorkPx[idx].r = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                    }
                }
            }
            if (toxTex == null)
            {
                toxTex = MakeTex(toxWorkPx, "BTB_RRiv_Tox", FilterMode.Bilinear, skipIfAllZero: false);
                BindTextureOnAll(ToxId, toxTex ?? ClearTex);
            }
            else
            {
                toxTex.SetPixels32(toxWorkPx);
                toxTex.Apply(false, false);
            }

            if (numRiverFl > 0 && basePvPx != null && flowTex != null)
            {
                flowWorkPx ??= new Color32[n];
                Array.Copy(basePvPx, flowWorkPx, n);
                var fSeen = new bool[n];
                var fq = new Queue<int>();
                for (int i = 0; i < n; i++)
                {
                    if (baseKind[i] == 2) { fq.Enqueue(i); fSeen[i] = true; }
                }
                ExtendFloodValues(fq, fSeen, rfl, gapC, 1, flowWorkPx);
                flowTex.SetPixels32(flowWorkPx);
                flowTex.Apply(false, false);
                flowFlooded = true;
            }
            else if (flowFlooded && basePvPx != null && flowTex != null)
            {
                flowTex.SetPixels32(basePvPx);
                flowTex.Apply(false, false);
                flowFlooded = false;
            }

            if ((numSheetFl > 0 || hadSheetFl) && bedPx != null && bedTex != null)
            {
                for (int i = 0; i < n; i++) bedPx[i].a = baseBedA[i];
                if (numSheetFl > 0)
                {
                    for (int cell = 0; cell < n; cell++)
                    {
                        if (!fl[cell] || rfl[cell] != 0) continue;
                        bedPx[cell].a |= SheetCoverage;
                        int x = cell % domW;
                        if (x > 0) MarkSheetEdge(cell, cell - 1);
                        if (x + 1 < domW) MarkSheetEdge(cell, cell + 1);
                        if (cell >= domW) MarkSheetEdge(cell, cell - domW);
                        if (cell + domW < n) MarkSheetEdge(cell, cell + domW);
                    }
                    var hostBed = b.fPbC?.GetValue(hostComp) as Color32[];
                    if (hostBed?.Length == map.cellIndices.NumGridCells)
                    {
                        for (int z = 0; z < sz; z++)
                        for (int x = 0; x < sx; x++)
                        {
                            int cell = snap.Index(x, z);
                            byte live = hostBed[map.cellIndices.CellToIndex(fr.Cell(x, z))].a;
                            bedPx[cell].a = (byte)(baseBedA[cell] | (live & (SheetCoverage | SheetLap)));
                        }
                    }
                }
                bedTex.SetPixels32(bedPx);
                bedTex.Apply(false, false);
                hadSheetFl = numSheetFl > 0;
            }

            void MarkSheetEdge(int source, int neighbor)
            {
                if (fl[neighbor] || (baseWaterFlags[neighbor] & 8) != 0) return;
                if ((baseWaterFlags[neighbor] & 1) != 0) bedPx[source].a |= SheetLap;
                else if (baseKind[neighbor] == 0) bedPx[neighbor].a |= SheetCoverage;
            }

            bool matAdded = false;
            if (numStillFl > 0 && stillMat == null) { stillMat = CloneSheetMaterial(b.SrcStillMat, "BTB_RRiv_Still", "RRiv_Ocean"); matAdded |= stillMat != null; }
            if (numRiverFl > 0 && riverMat == null) { riverMat = CloneSheetMaterial(b.SrcRiverMat, "BTB_RRiv_River", "RRiv_River"); matAdded |= riverMat != null; }
            if (numSheetFl > 0 && floodMat == null) { floodMat = CloneSheetMaterial(b.SrcFloodMat, "BTB_RRiv_Flood", "RRiv_Ocean"); matAdded |= floodMat != null; }
            if (matAdded) RebuildAllMatsList();

            DestroyExtraFloodParts();
            extraFloodParts = new List<DrawPart>[chunks.Length];
            float ySheet = Altitudes.AltitudeFor(AltitudeLayer.Terrain) + 0.01f;
            var strips = new List<(int x0, int z0, int x1, int z1)>(4);
            for (int ci = 0; ci < chunks.Length; ci++)
            {
                ExteriorChunk c = chunks[ci];
                strips.Clear();
                CollectExteriorSubRects(c.minX, c.minZ, c.maxX, c.maxZ, strips);
                if (strips.Count == 0) continue;
                ChunkParts cp = chunkParts[ci];
                List<DrawPart> efList = null;
                for (int si = 0; si < strips.Count; si++)
                {
                    var (sx0, sz0, sx1, sz1) = strips[si];
                    bool needStill = false, needRiver = false, needFlood = false;
                    int cx0 = Mathf.Max(0, sx0 + wx - 4), cz0 = Mathf.Max(0, sz0 + wz - 4);
                    int cx1 = Mathf.Min(domW - 1, sx1 + wx + 4), cz1 = Mathf.Min(domH - 1, sz1 + wz + 4);
                    for (int dz = cz0; dz <= cz1 && !(needStill && needRiver && needFlood); dz++)
                    {
                        int row = dz * domW;
                        for (int dx = cx0; dx <= cx1; dx++)
                        {
                            int idx = row + dx;
                            if (!fl[idx]) continue;
                            byte rb = rfl[idx];
                            if (rb == 2) needStill = true;
                            else if (rb == 1) needRiver = true;
                            else needFlood = true;
                        }
                    }
                    if (needStill && stillMat != null && !HasDomainSheet(cp, stillMat, sx0, sz0, sx1 + 1, sz1 + 1))
                        (efList ??= new List<DrawPart>()).Add(MakeSheetQuad(sx0, sz0, sx1 + 1, sz1 + 1, wx, wz, ySheet, stillMat));
                    if (needRiver && riverMat != null && !HasDomainSheet(cp, riverMat, sx0, sz0, sx1 + 1, sz1 + 1))
                        (efList ??= new List<DrawPart>()).Add(MakeSheetQuad(sx0, sz0, sx1 + 1, sz1 + 1, wx, wz, ySheet, riverMat));
                    if (needFlood && floodMat != null)
                        (efList ??= new List<DrawPart>()).Add(MakeSheetQuad(sx0, sz0, sx1 + 1, sz1 + 1, wx, wz, ySheet, floodMat));
                }
                if (efList != null) extraFloodParts[ci] = efList;
            }

            floodActive = true;
            syncedOnce = false;
            waterCache?.Invalidate();
            cacheGen++;
        }

        private Queue<int> floodFrontier;

        private byte[] LabelFloodConnections(bool[] flooding, TerrainDef[] terrain, TerrainDef spring, bool seasonal)
        {
            const byte Unclaimed = byte.MaxValue;
            var labels = new byte[flooding.Length];
            for (int i = 0; i < labels.Length; i++)
                if (flooding[i] && terrain[i] != spring && b.puddle?.Invoke(terrain[i]) != true)
                    labels[i] = Unclaimed;

            var queue = floodFrontier ??= new Queue<int>();
            queue.Clear();
            for (int stage = seasonal ? 0 : 1; stage <= 1; stage++)
            {
                for (int i = 0; i < labels.Length; i++)
                {
                    byte source = baseKind[i];
                    if (source == 0 || (stage == 0 && source != 2) ||
                        (baseWaterFlags[i] & 7) != 1 || baseRealSea?[i] == true) continue;
                    Grow(i, source == 2 || seasonal ? (byte)1 : (byte)2);
                }
                while (queue.TryDequeue(out int i)) Grow(i, labels[i]);
            }
            for (int i = 0; i < labels.Length; i++)
                if (labels[i] == Unclaimed) labels[i] = seasonal ? (byte)1 : (byte)0;
            return labels;

            void Grow(int cell, byte label)
            {
                Span<int> neighbors = stackalloc int[4];
                int count = 0;
                int x = cell % domW;
                if (x > 0) neighbors[count++] = cell - 1;
                if (x + 1 < domW) neighbors[count++] = cell + 1;
                if (cell >= domW) neighbors[count++] = cell - domW;
                if (cell + domW < labels.Length) neighbors[count++] = cell + domW;
                foreach (int next in neighbors[..count])
                {
                    if (labels[next] != Unclaimed) continue;
                    labels[next] = label;
                    queue.Enqueue(next);
                }
            }
        }

        private void ExtendFloodValues<T>(Queue<int> frontier, bool[] assigned, byte[] connected,
            bool[] gaps, byte channel, T[] field)
        {
            Span<int> neighbor = stackalloc int[4];
            while (frontier.TryDequeue(out int cell))
            {
                int count = 0;
                int x = cell % domW;
                if (x != 0) neighbor[count++] = cell - 1;
                if (x + 1 < domW) neighbor[count++] = cell + 1;
                if (cell >= domW) neighbor[count++] = cell - domW;
                if (cell + domW < field.Length) neighbor[count++] = cell + domW;
                foreach (int next in neighbor[..count])
                {
                    if (assigned[next] || (connected[next] != channel && gaps?[next] != true)) continue;
                    assigned[next] = true;
                    field[next] = field[cell];
                    frontier.Enqueue(next);
                }
            }
        }

        private static void FilterToxicWater(float[] source, float[] dest, int length, int lines, int step, int stride)
        {
            for (int line = 0; line < lines; line++)
            {
                int origin = line * stride;
                double sum = 0d;
                int wet = 0;
                for (int i = 0; i < Math.Min(length, 2); i++) Accumulate(i, 1);
                for (int i = 0; i < length; i++)
                {
                    if (i + 2 < length) Accumulate(i + 2, 1);
                    if (i >= 3) Accumulate(i - 3, -1);
                    int at = origin + i * step;
                    dest[at] = source[at] >= 0f ? (float)(sum / wet) : -1f;
                }

                void Accumulate(int i, int sign)
                {
                    float value = source[origin + i * step];
                    if (value < 0f) return;
                    sum += value * sign;
                    wet += sign;
                }
            }
        }

        private static bool HasDomainSheet(ChunkParts cp, Material mat, int x0, int z0, int x1, int z1)
        {
            if (cp == null || mat == null) return false;
            for (int j = 0; j < cp.domainParts.Count; j++)
            {
                DrawPart p = cp.domainParts[j];
                if (p.mat == mat && p.minX <= x0 && p.maxX >= x1 && p.minZ <= z0 && p.maxZ >= z1) return true;
            }
            return false;
        }

        private void BindTextureOnAll(int propId, Texture2D tex)
        {
            if (allMats == null) return;
            Texture2D t = tex ?? ClearTex;
            for (int i = 0; i < allMats.Length; i++)
                allMats[i]?.SetTexture(propId, t);
        }

        private byte[] tideAnchoring;

        private void ApplyExtTideFields(byte[] f, bool instant)
        {
            int n = domW * domH;
            if (f == null || f.Length < 4 * n) return;
            extTidePx ??= new Color32[n];
            extShorePx ??= new Color32[n];

            if (tideAnchoring == null || tideAnchoring.Length != 4 * n) tideAnchoring = new byte[4 * n];
            byte[] target = tideAnchoring;
            Array.Copy(f, target, target.Length);
            if (baseRealSea != null)
                for (int i = 0; i < n; i++)
                        if (baseRealSea[i] && target[4 * i] <= baseFieldR[i])
                        target[4 * i + 1] = baseSeaR[i];

            Color32[] hTide = b.fTidePx?.GetValue(hostComp) as Color32[];
            Color32[] hShore = b.fShorePx?.GetValue(hostComp) as Color32[];
            int mn = map.cellIndices.NumGridCells;
            if (hTide != null && hShore != null && hTide.Length == mn && hShore.Length == mn)
            {
                anchoredHostTide = true;
                int wx = snap.widthX, wz = snap.widthZ, sx = snap.sizeX, sz = snap.sizeZ;
                int reach = Mathf.CeilToInt(ShoreBlend) + 1;
                for (int lz = -reach; lz < sz + reach; lz++)
                {
                    for (int lx = -reach; lx < sx + reach; lx++)
                    {
                        if (!snap.IsExterior(lx, lz)) continue;
                        int di = (lz + wz) * domW + (lx + wx);
                        if ((uint)di >= (uint)n) continue;
                        int cx = Mathf.Clamp(lx, 0, sx - 1), cz = Mathf.Clamp(lz, 0, sz - 1);
                        float dx = lx - cx, dz = lz - cz, d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d > ShoreBlend + 1f) continue;
                        float s = Mathf.Clamp01((d - 1f) / ShoreBlend);
                        float w = 1f - s * s * (3f - 2f * s);
                        if (w <= 0f) continue;
                        int cdi = (cz + wz) * domW + (cx + wx);
                        int mi = map.cellIndices.CellToIndex(fr.Cell(cx, cz));
                        target[4 * di] = (byte)Mathf.Clamp(Mathf.RoundToInt(target[4 * di] + (hTide[mi].g - target[4 * cdi]) * w), 0, 255);
                        target[4 * di + 1] = (byte)Mathf.Clamp(Mathf.RoundToInt(target[4 * di + 1] + (hTide[mi].a - target[4 * cdi + 1]) * w), 0, 255);
                        target[4 * di + 2] = (byte)Mathf.Clamp(Mathf.RoundToInt(target[4 * di + 2] + (hShore[mi].g - target[4 * cdi + 2]) * w), 0, 255);
                        target[4 * di + 3] = (byte)Mathf.Clamp(Mathf.RoundToInt(target[4 * di + 3] + (hShore[mi].a - target[4 * cdi + 3]) * w), 0, 255);
                    }
                }
                for (int lz = 0; lz < sz; lz++)
                {
                    int row = (lz + wz) * domW + wx;
                    for (int lx = 0; lx < sx; lx++)
                    {
                        int di = row + lx;
                        int mi = map.cellIndices.CellToIndex(fr.Cell(lx, lz));
                        target[4 * di] = hTide[mi].g;
                        target[4 * di + 1] = hTide[mi].a;
                        target[4 * di + 2] = hShore[mi].g;
                        target[4 * di + 3] = hShore[mi].a;
                    }
                }
            }
            else
            {
                anchoredHostTide = false;
            }

            int ticksGame = Find.TickManager.TicksGame;
            bool init = instant || !hasExtTide;
            float k = init ? 1f : Mathf.Clamp01((ticksGame - extTideTick) / 120f);
            byte Ramp(byte from, byte to)
            {
                float reach = Math.Max(1f, Math.Abs(to - from) * k);
                return (byte)Mathf.RoundToInt(Mathf.MoveTowards(from, to, reach));
            }
            for (int i = 0; i < n; i++)
            {
                if (init)
                {
                    extTidePx[i] = new Color32(target[4 * i], target[4 * i], target[4 * i + 1], target[4 * i + 1]);
                    extShorePx[i] = new Color32(target[4 * i + 2], target[4 * i + 2], target[4 * i + 3], target[4 * i + 3]);
                }
                else
                {
                    Color32 vt = extTidePx[i], vs = extShorePx[i];
                    extTidePx[i] = new Color32(Ramp(vt.r, vt.g), target[4 * i], Ramp(vt.b, vt.a), target[4 * i + 1]);
                    extShorePx[i] = new Color32(Ramp(vs.r, vs.g), target[4 * i + 2], Ramp(vs.b, vs.a), target[4 * i + 3]);
                }
            }
            extTideTick = init ? ticksGame - 120 : ticksGame;
            if (extTideTex == null)
            {
                extTideTex = MakeTex(extTidePx, "BTB_RRiv_Tide", FilterMode.Bilinear);
                extShoreTex = MakeTex(extShorePx, "BTB_RRiv_Shore", FilterMode.Bilinear);
                hasExtTide = extTideTex != null && extShoreTex != null;
                BindTextureOnAll(TideId, extTideTex);
                BindTextureOnAll(ShoreId, extShoreTex);
            }
            else
            {
                extTideTex.SetPixels32(extTidePx);
                extTideTex.Apply(false, false);
                extShoreTex.SetPixels32(extShorePx);
                extShoreTex.Apply(false, false);
                hasExtTide = true;
            }
            syncedOnce = false;
        }

        private void ClearExteriorFlood()
        {
            floodJobGen++;
            floodJob = null;
            lastExtTideBytes = null;
            int n = domW * domH;
            if (plumePx != null && plumeTex != null && basePlumeR != null)
            {
                for (int i = 0; i < n; i++)
                {
                    plumePx[i].r = basePlumeR[i];
                    plumePx[i].g = cov != null ? cov.IceByteAt(i) : (byte)0;
                    plumePx[i].b = basePlumeB[i];
                    plumePx[i].a = (byte)(baseKind[i] != 0 ? 255 : 0);
                }
                plumeTex.SetPixels32(plumePx);
                plumeTex.Apply(false, false);
            }
            if (toxTex != null && baseToxPx != null)
            {
                toxTex.SetPixels32(baseToxPx);
                toxTex.Apply(false, false);
            }
            if (flowFlooded && flowTex != null && basePvPx != null)
            {
                flowTex.SetPixels32(basePvPx);
                flowTex.Apply(false, false);
                flowFlooded = false;
            }
            if (hadSheetFl && bedTex != null && bedPx != null && baseBedA != null)
            {
                for (int i = 0; i < n; i++) bedPx[i].a = baseBedA[i];
                bedTex.SetPixels32(bedPx);
                bedTex.Apply(false, false);
                hadSheetFl = false;
            }
            BindTextureOnAll(TideId, ClearTex);
            BindTextureOnAll(ShoreId, ClearTex);
            hasExtTide = false;
            anchoredHostTide = false;
            DestroyExtraFloodParts();
            floodActive = false;
            syncedOnce = false;
            waterCache?.Invalidate();
            cacheGen++;
        }

        private void DestroyExtraFloodParts()
        {
            if (extraFloodParts == null) return;
            for (int i = 0; i < extraFloodParts.Length; i++)
                if (extraFloodParts[i] != null) PrintLayer.Destroy(extraFloodParts[i]);
            extraFloodParts = null;
        }

        private static T GetF<T>(object obj, string name)
        {
            if (obj == null) { BtbLog.WarnOnce("Realistic Water returned no exterior data. Using default field values."); return default; }
            return obj.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(obj) is T v ? v : default;
        }

        public void Dispose()
        {
            floodJobGen++;
            floodJob = null;
            DestroyExtraFloodParts();
            waterCache?.Release();
            waterCache = null;
            cacheGen++;
            if (chunkParts != null)
            {
                for (int i = 0; i < chunkParts.Length; i++)
                {
                    ChunkParts cp = chunkParts[i];
                    if (cp == null) continue;
                    PrintLayer.Destroy(cp.domainParts);
                    PrintLayer.Destroy(cp.worldParts);
                    PrintLayer.Destroy(cp.uprightPlantParts);
                    PrintLayer.Destroy(cp.shadowParts);
                    PrintLayer.Destroy(cp.mistParts);
                }
                chunkParts = null;
            }
            if (allMats != null)
            {
                for (int i = 0; i < allMats.Length; i++)
                    if (allMats[i] != null) UnityEngine.Object.Destroy(allMats[i]);
                allMats = null;
            }
            foreach (Material rm in raisedPlantMats.Values)
                if (rm != null) UnityEngine.Object.Destroy(rm);
            raisedPlantMats.Clear();
            bankMat = stillMat = riverMat = floodMat = marshMistMat = null;
            DestroyTex(ref fieldTex);
            DestroyTex(ref flowTex);
            DestroyTex(ref cellsTex);
            DestroyTex(ref bedTex);
            DestroyTex(ref decorTex);
            DestroyTex(ref plumeTex);
            DestroyTex(ref toxTex);
            DestroyTex(ref stoneTintTex);
            DestroyTex(ref seaTex);
            DestroyTex(ref seaRockTex);
            DestroyTex(ref extTideTex);
            DestroyTex(ref extShoreTex);
            DestroyTex(ref clearTex);
            if (ownsPackedBank) DestroyTex(ref packedBankTex);
            else packedBankTex = null;
        }

        private static void DestroyTex(ref Texture2D t)
        {
            if (t != null) { UnityEngine.Object.Destroy(t); t = null; }
        }
    }
}
