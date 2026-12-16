using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;
using MeshData = Waylith.Graphics.Meshes;

namespace BeyondTheBorder
{
    public sealed class SpearfishingBinding
    {
        public readonly Func<bool> softSurfApplied;
        public readonly Func<bool> softSurfSwellApplied;
        public readonly Func<int?> underwaterQueue;
        public readonly Func<int?> seaArtQueue;
        public readonly Func<int?> surfVeilQueue;
        public readonly Func<int?> swellQueue;
        public readonly Func<Texture2D> rollerTexture;
        public readonly Func<Vector2> surfOffset;
        public readonly Func<Color> veilTint;
        public readonly Func<bool, Material> foamMaterial;
        public readonly Action syncFoam;
        public readonly Func<bool, Material> rollerBoostMaterial;
        public readonly Func<bool, Material> rollerBoreMaterial;
        public readonly Action<float, float> syncRollerBoost;

        public readonly Func<Texture2D, Texture2D> softVeilTex;
        public readonly Func<Texture2D, float[]> foamCycle;
        public readonly Func<Texture2D, float[]> boreCycle;
        public readonly int foamFrameCount;
        public readonly Func<Texture2D, Texture2D> swellFaceTex;
        public readonly Func<Texture2D, Texture2D> swellShadeTex;
        public readonly Func<Texture2D, Texture2D> swellWideFaceTex;
        public readonly Func<Texture2D, Texture2D> swellWideShadeTex;
        public readonly Func<Texture2D, Texture2D> swellSineLightTex;
        public readonly Func<Texture2D, Texture2D> swellSineDarkTex;

        public readonly Func<int> kelpFrame;
        public readonly Func<float, float> shoalLag;
        internal delegate Mesh[] KelpFrameBuilder(LayerSubMesh mesh, Map map, Mesh[] kept, ref ulong key, object beyond, float amplitude);
        internal readonly KelpFrameBuilder buildKelpFrames;
        internal readonly MethodInfo kelpDepthSampler;
        internal readonly Action<int, int, int, int, List<int>> surfTriangles;
        public readonly Action<Material, Material, float> weighFoam;
        public readonly Action<Map> kelpMapUpdate;

        public readonly Func<Map, object> fishStockOf;
        public readonly Func<object, int> reefCellCount;
        public readonly Func<object, int> kelpCellCount, seagrassCellCount;
        public readonly Func<object, IntVec3, byte> generatedMarkAt;
        public readonly Func<object, IntVec3, byte> liveMarkAt;

        public readonly Func<object> reefSettings;
        public readonly Func<object, float, byte> kelpForTemp;
        public readonly FieldInfo gsMinShore, gsMaxShore, gsNearThresh, gsFarThresh, gsNoiseFreq;
        public readonly FieldInfo gsKelpNear, gsKelpFar, gsKelpMinShore, gsKelpFadeCells, gsKelpFadeRaise;
        public readonly Type reefTuningType;
        public readonly FieldInfo rtMinShore, rtMaxShore, rtNearThresh, rtFarThresh;
        public readonly FieldInfo rtKelpNear, rtKelpFar, rtKelpMinShore, rtKelpFadeCells, rtKelpFadeRaise;

        public readonly Func<int, int, int, int, Func<int, int, byte>, Func<int, int, byte>, object, byte, Func<int, int, double>, Func<int, int, double>, bool, Func<int, int, double>, object> makeEdgeReefLayout;
        public readonly Func<object, int, int, byte> layoutMarkAt;
        public readonly Func<object, int, int, byte> layoutTerrainAt;

        public readonly Func<Map, bool, object> swellFieldFor;
        public readonly Func<object, int, int, float> swellFieldDistance;
        public readonly Func<object, int, int, float> swellFieldPhase;
        public readonly FieldInfo sfMap, sfRing, sfWidth, sfHeight, sfEdgeRing, sfSea;
        public readonly Func<bool[], int, int, object> swellLayoutBuild;
        public readonly FieldInfo slDistance, slPhase;
        internal readonly Func<float, float> farSwellShade;
        internal readonly Func<float[], int, int, int, int, float> swellCorner;
        internal readonly Func<float, float, float, float, float> offshorePhase;
        internal readonly float swellFadeStart, swellFadeEnd, swellWideStart, swellWideEnd;
        internal readonly float swellBlendFrom, swellWarpFrom;
        internal readonly Color swellFaceTint, swellShadeTint, swellWideFaceTint, swellWideShadeTint, swellSineLightTint, swellSineDarkTint;

        public readonly Type reefLayerType, kelpBrownLayerType, kelpOliveLayerType, seagrassLayerType, swellLayerType, surfVeilLayerType, surfRollerLayerType;

        private static bool patched;
        private static Type[] abBelowExtras;
        private static Type[] abSeenTypes, abWidenedTypes;

        public bool SoftSurfApplied => softSurfApplied != null && weighFoam != null && shoalLag != null && foamFrameCount > 0 && softSurfApplied();
        public bool SwellApplied => softSurfSwellApplied != null && shoalLag != null && softSurfSwellApplied();

        public static SpearfishingBinding Create()
        {
            Type softSurf = GenTypes.GetTypeInAnyAssembly("Spearfishing.SoftSurf");
            Type wavesBridge = GenTypes.GetTypeInAnyAssembly("Spearfishing.WavesBridge");
            Type surfArt = GenTypes.GetTypeInAnyAssembly("Spearfishing.SurfArt");
            Type kelpSway = GenTypes.GetTypeInAnyAssembly("Spearfishing.KelpSway");
            Type fishStock = GenTypes.GetTypeInAnyAssembly("Spearfishing.MapComponent_FishStock");
            Type genStepReef = GenTypes.GetTypeInAnyAssembly("Spearfishing.GenStep_Reef");
            Type reefTuning = GenTypes.GetTypeInAnyAssembly("Spearfishing.ReefTuning");
            Type edgeLayout = GenTypes.GetTypeInAnyAssembly("Spearfishing.EdgeReefLayout");
            Type floorMark = GenTypes.GetTypeInAnyAssembly("Spearfishing.FloorMark");
            Type edgeTerrain = GenTypes.GetTypeInAnyAssembly("Spearfishing.EdgeTerrain");
            Type reefBeyond = GenTypes.GetTypeInAnyAssembly("Spearfishing.ReefBeyondEdge");
            Type swellField = GenTypes.GetTypeInAnyAssembly("Spearfishing.SwellField");
            Type swellLayout = GenTypes.GetTypeInAnyAssembly("Spearfishing.SwellLayout");
            if (fishStock == null && softSurf == null) return null;

            var b = new SpearfishingBinding(
                softSurf, wavesBridge, surfArt, kelpSway, fishStock, genStepReef,
                reefTuning, edgeLayout, floorMark, edgeTerrain, reefBeyond, swellField, swellLayout);
            return b.surfTriangles == null ? null : b;
        }

        private SpearfishingBinding(
            Type softSurf, Type wavesBridge, Type surfArt, Type kelpSway, Type fishStock, Type genStepReef,
            Type reefTuning, Type edgeLayout, Type floorMark, Type edgeTerrain, Type reefBeyond, Type swellField, Type swellLayout)
        {
            softSurfApplied = CompileStaticProp<bool>(softSurf, "Applied");
            softSurfSwellApplied = CompileStaticProp<bool>(softSurf, "SwellApplied") ?? (() => false);

            underwaterQueue = CompileStaticProp<int?>(wavesBridge, "UnderwaterRenderQueue") ?? (() => null);
            seaArtQueue = CompileStaticProp<int?>(wavesBridge, "SeaArtRenderQueue") ?? (() => null);
            surfVeilQueue = CompileStaticProp<int?>(wavesBridge, "SurfVeilRenderQueue") ?? (() => null);
            swellQueue = CompileStaticProp<int?>(wavesBridge, "SwellRenderQueue") ?? (() => null);
            rollerTexture = CompileStaticProp<Texture2D>(wavesBridge, "RollerTexture") ?? (() => null);
            surfOffset = CompileStaticProp<Vector2>(wavesBridge, "SurfOffset") ?? (() => Vector2.zero);
            veilTint = CompileStaticProp<Color>(wavesBridge, "VeilTint") ?? (() => Color.white);
            foamMaterial = CompileStaticMethod<Func<bool, Material>>(wavesBridge, "FoamMaterial", typeof(bool));
            syncFoam = CompileStaticMethod<Action>(wavesBridge, "SyncFoam");
            rollerBoostMaterial = CompileStaticMethod<Func<bool, Material>>(wavesBridge, "RollerBoostMaterial", typeof(bool));
            rollerBoreMaterial = CompileStaticMethod<Func<bool, Material>>(wavesBridge, "RollerBoreMaterial", typeof(bool));
            syncRollerBoost = CompileStaticMethod<Action<float, float>>(wavesBridge, "SyncRollerBoost", typeof(float), typeof(float));

            Type surfFoam = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_SurfFoam");
            foamFrameCount = surfFoam != null && AccessTools.Field(surfFoam, "FoamFrames")?.GetRawConstantValue() is int count ? count : 0;
            weighFoam = CompileStaticMethod<Action<Material, Material, float>>(surfFoam, "Weigh", typeof(Material), typeof(Material), typeof(float));
            shoalLag = CompileStaticMethod<Func<float, float>>(surfArt, "ShoalLag", typeof(float));
            if (kelpSway != null && edgeLayout != null)
            {
                MethodInfo frames = AccessTools.Method(kelpSway, "BuildFrames", new[]
                {
                    typeof(LayerSubMesh), typeof(Map), typeof(Mesh[]), typeof(ulong).MakeByRefType(), edgeLayout, typeof(float)
                });
                kelpDepthSampler = AccessTools.Method(kelpSway, "DeepShare", new[] { typeof(Map), typeof(Vector3), edgeLayout });
                if (frames != null)
                {
                    var mesh = Expression.Parameter(typeof(LayerSubMesh));
                    var map = Expression.Parameter(typeof(Map));
                    var kept = Expression.Parameter(typeof(Mesh[]));
                    var key = Expression.Parameter(typeof(ulong).MakeByRefType());
                    var beyond = Expression.Parameter(typeof(object));
                    var amplitude = Expression.Parameter(typeof(float));
                    buildKelpFrames = Expression.Lambda<KelpFrameBuilder>(Expression.Call(frames,
                        mesh, map, kept, key, Expression.Convert(beyond, edgeLayout), amplitude),
                        mesh, map, kept, key, beyond, amplitude).Compile();
                }
            }
            Type surfGrid = GenTypes.GetTypeInAnyAssembly("Spearfishing.SurfGrid");
            surfTriangles = CompileStaticMethod<Action<int, int, int, int, List<int>>>(surfGrid, "Triangles",
                typeof(int), typeof(int), typeof(int), typeof(int), typeof(List<int>));

            if (surfArt != null)
            {
                softVeilTex = CompileStaticMethod<Func<Texture2D, Texture2D>>(surfArt, "SoftVeil", typeof(Texture2D));
                foamCycle = CompileStaticMethod<Func<Texture2D, float[]>>(surfArt, "FoamCycle", typeof(Texture2D));
                boreCycle = CompileStaticMethod<Func<Texture2D, float[]>>(surfArt, "BoreCycle", typeof(Texture2D));
                swellFaceTex = CompileStaticMethod<Func<Texture2D, Texture2D>>(surfArt, "SwellFace", typeof(Texture2D));
                swellShadeTex = CompileStaticMethod<Func<Texture2D, Texture2D>>(surfArt, "SwellShade", typeof(Texture2D));
                swellWideFaceTex = CompileStaticMethod<Func<Texture2D, Texture2D>>(surfArt, "SwellWideFace", typeof(Texture2D));
                swellWideShadeTex = CompileStaticMethod<Func<Texture2D, Texture2D>>(surfArt, "SwellWideShade", typeof(Texture2D));
                swellSineLightTex = CompileStaticMethod<Func<Texture2D, Texture2D>>(surfArt, "SwellSineLight", typeof(Texture2D));
                swellSineDarkTex = CompileStaticMethod<Func<Texture2D, Texture2D>>(surfArt, "SwellSineDark", typeof(Texture2D));
            }

            if (kelpSway != null)
            {
                kelpFrame = CompileStaticProp<int>(kelpSway, "Frame") ?? (() => 0);
                kelpMapUpdate = CompileStaticMethod<Action<Map>>(kelpSway, "MapUpdate", typeof(Map));
            }
            else kelpFrame = () => 0;

            MethodInfo ofM = fishStock == null ? null : AccessTools.Method(fishStock, "Of", new[] { typeof(Map) });
            if (ofM != null)
            {
                var pMap = Expression.Parameter(typeof(Map));
                fishStockOf = Expression.Lambda<Func<Map, object>>(Expression.Convert(Expression.Call(ofM, pMap), typeof(object)), pMap).Compile();
            }
            reefCellCount = CompileInstancePropOrField<int>(fishStock, "ReefCellCount");
            kelpCellCount = CompileInstancePropOrField<int>(fishStock, "KelpCellCount");
            seagrassCellCount = CompileInstancePropOrField<int>(fishStock, "SeagrassCellCount");
            generatedMarkAt = CompileInstanceEnumByte(fishStock, "GeneratedMarkAt", typeof(IntVec3));
            liveMarkAt = CompileInstanceEnumByte(fishStock, "LiveMarkAt", typeof(IntVec3));

            if (genStepReef != null)
            {
                PropertyInfo setP = AccessTools.Property(genStepReef, "Settings");
                if (setP?.GetMethod != null)
                    reefSettings = Expression.Lambda<Func<object>>(Expression.Convert(Expression.Property(null, setP), typeof(object))).Compile();
                MethodInfo kfM = AccessTools.Method(genStepReef, "KelpFor", new[] { typeof(float) });
                if (kfM != null)
                {
                    var pObj = Expression.Parameter(typeof(object));
                    var pTemp = Expression.Parameter(typeof(float));
                    kelpForTemp = Expression.Lambda<Func<object, float, byte>>(
                        Expression.Convert(Expression.Call(Expression.Convert(pObj, genStepReef), kfM, pTemp), typeof(byte)),
                        pObj, pTemp).Compile();
                }
                gsMinShore = AccessTools.Field(genStepReef, "minShoreDistance");
                gsMaxShore = AccessTools.Field(genStepReef, "maxShoreDistance");
                gsNearThresh = AccessTools.Field(genStepReef, "nearThreshold");
                gsFarThresh = AccessTools.Field(genStepReef, "farThreshold");
                gsNoiseFreq = AccessTools.Field(genStepReef, "noiseFrequency");
                gsKelpNear = AccessTools.Field(genStepReef, "kelpNearThreshold");
                gsKelpFar = AccessTools.Field(genStepReef, "kelpFarThreshold");
                gsKelpMinShore = AccessTools.Field(genStepReef, "kelpMinShoreDistance");
                gsKelpFadeCells = AccessTools.Field(genStepReef, "kelpFadeCells");
                gsKelpFadeRaise = AccessTools.Field(genStepReef, "kelpFadeRaise");
            }

            reefTuningType = reefTuning;
            if (reefTuning != null)
            {
                rtMinShore = AccessTools.Field(reefTuning, "MinShoreDistance");
                rtMaxShore = AccessTools.Field(reefTuning, "MaxShoreDistance");
                rtNearThresh = AccessTools.Field(reefTuning, "NearThreshold");
                rtFarThresh = AccessTools.Field(reefTuning, "FarThreshold");
                rtKelpNear = AccessTools.Field(reefTuning, "KelpNearThreshold");
                rtKelpFar = AccessTools.Field(reefTuning, "KelpFarThreshold");
                rtKelpMinShore = AccessTools.Field(reefTuning, "KelpMinShoreDistance");
                rtKelpFadeCells = AccessTools.Field(reefTuning, "KelpFadeCells");
                rtKelpFadeRaise = AccessTools.Field(reefTuning, "KelpFadeRaise");
            }

            if (edgeLayout != null && reefTuning != null && floorMark != null && edgeTerrain != null)
            {
                makeEdgeReefLayout = CompileEdgeReefLayoutCtor(edgeLayout, reefTuning, floorMark, edgeTerrain);
                layoutMarkAt = CompileInstanceIntIntByte(edgeLayout, "MarkAt");
                layoutTerrainAt = CompileInstanceIntIntByte(edgeLayout, "TerrainAt");
            }

            if (swellField != null)
            {
                var bridge = swellField.Assembly.GetType("Spearfishing.WavesBridge");
                var factory = bridge?.GetMethod("Instance", BindingFlags.Static | BindingFlags.NonPublic |
                    BindingFlags.Public, null, new[] { typeof(Type), typeof(string) }, null);
                if (factory?.IsGenericMethodDefinition == true && factory.GetGenericArguments().Length == 1)
                {
                    var reader = factory.MakeGenericMethod(typeof(float))
                        .CreateDelegate<Func<Type, string, Func<object, int, int, float>>>();
                    swellFieldDistance = reader(swellField, "Distance");
                    swellFieldPhase = reader(swellField, "Phase");
                    if (swellFieldDistance != null && swellFieldPhase != null)
                        swellFieldFor = AccessTools.Method(swellField, "For", new[] { typeof(Map), typeof(bool) })
                            ?.CreateDelegate<Func<Map, bool, object>>();
                }
                sfMap = AccessTools.Field(swellField, "map");
                sfRing = AccessTools.Field(swellField, "ring");
                sfWidth = AccessTools.Field(swellField, "width");
                sfHeight = AccessTools.Field(swellField, "height");
                sfEdgeRing = AccessTools.Field(swellField, "edgeRing");
                sfSea = AccessTools.Field(swellField, "sea");
            }

            if (swellLayout != null)
            {
                MethodInfo buildM = AccessTools.Method(swellLayout, "Build", new[] { typeof(bool[]), typeof(int), typeof(int) });
                if (buildM != null)
                {
                    var ps = Expression.Parameter(typeof(bool[]));
                    var pw = Expression.Parameter(typeof(int));
                    var ph = Expression.Parameter(typeof(int));
                    swellLayoutBuild = Expression.Lambda<Func<bool[], int, int, object>>(
                        Expression.Convert(Expression.Call(buildM, ps, pw, ph), typeof(object)), ps, pw, ph).Compile();
                    Type resT = buildM.ReturnType;
                    slDistance = AccessTools.Field(resT, "Distance");
                    slPhase = AccessTools.Field(resT, "Phase");
                }
            }

            reefLayerType = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_Reef");
            kelpBrownLayerType = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_KelpBrown");
            seagrassLayerType = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_Seagrass");
            kelpOliveLayerType = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_KelpOlive");
            swellLayerType = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_Swell");
            swellCorner = CompileStaticMethod<Func<float[], int, int, int, int, float>>(swellLayout, "Corner",
                typeof(float[]), typeof(int), typeof(int), typeof(int), typeof(int));
            farSwellShade = CompileStaticMethod<Func<float, float>>(swellLayout, "FarShade", typeof(float));
            offshorePhase = CompileStaticMethod<Func<float, float, float, float, float>>(swellLayout, "OffshorePhase", typeof(float), typeof(float), typeof(float), typeof(float));
            swellBlendFrom = ReadConstant(swellLayout, "BlendFrom");
            swellWarpFrom = ReadConstant(swellLayout, "WarpFadeFrom");
            Color ReadTint(string name) => AccessTools.Field(swellLayerType, name)?.GetValue(null) is Color tint ? tint : Color.white;
            if (swellLayerType != null)
            {
                float ReadDistance(string name) => ReadConstant(swellLayerType, name);
                swellFadeStart = ReadDistance("FadeInFrom");
                swellFadeEnd = ReadDistance("FadeInTo");
                swellWideStart = ReadDistance("WideFrom");
                swellWideEnd = ReadDistance("WideTo");
                swellFaceTint = ReadTint("FaceTint");
                swellShadeTint = ReadTint("ShadeTint");
                swellWideFaceTint = ReadTint("WideFaceTint");
                swellWideShadeTint = ReadTint("WideShadeTint");
                swellSineLightTint = ReadTint("SineLightTint");
                swellSineDarkTint = ReadTint("SineDarkTint");
            }
            surfVeilLayerType = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_SurfVeil");
            surfRollerLayerType = GenTypes.GetTypeInAnyAssembly("Spearfishing.SectionLayer_SurfRoller");

            if (!patched)
            {
                patched = true;
                var h = Integrations.Hooks("spearfishing");
                try
                {
                    if (reefBeyond != null)
                    {
                        MethodInfo fmM = AccessTools.Method(reefBeyond, "ForMapSection", new[] { typeof(Map) });
                        if (fmM != null)
                            h.Patch(fmM, postfix: new HarmonyMethod(typeof(SpearfishingCompat), nameof(SpearfishingCompat.ForMapSectionPostfix)));
                    }
                    if (swellField != null)
                    {
                        MethodInfo fsM = AccessTools.Method(swellField, "FillSea");
                        if (fsM != null)
                            h.Patch(fsM, prefix: new HarmonyMethod(typeof(SpearfishingCompat), nameof(SpearfishingCompat.FillSeaPrefix)));
                    }
                    if (Integrations.Bands != null)
                    {
                        Type abForeign = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABBelowForeignLayers");
                        MethodInfo typesM = abForeign == null ? null : AccessTools.Method(abForeign, "Types", Type.EmptyTypes);
                        if (typesM != null && typesM.ReturnType == typeof(Type[]))
                        {
                            var extras = new List<Type>(4);
                            if (reefLayerType != null) extras.Add(reefLayerType);
                            if (surfVeilLayerType != null) extras.Add(surfVeilLayerType);
                            if (surfRollerLayerType != null) extras.Add(surfRollerLayerType);
                            if (swellLayerType != null) extras.Add(swellLayerType);
                            if (extras.Count > 0)
                            {
                                abBelowExtras = extras.ToArray();
                                h.Patch(typesM, postfix: new HarmonyMethod(typeof(SpearfishingBinding), nameof(WithSpearfishingBelowLayers)));
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Integrations.Rollback(h);
                    BtbLog.WarnOnce("Wild Waters: Spearfishing seam hooks skipped.", e);
                }
            }
        }

        private static void WithSpearfishingBelowLayers(ref Type[] __result)
        {
            if (__result == null || abBelowExtras == null) return;
            if (__result != abSeenTypes)
            {
                abSeenTypes = __result;
                var merged = new List<Type>(__result.Length + abBelowExtras.Length);
                merged.AddRange(__result);
                for (int i = 0; i < abBelowExtras.Length; i++)
                    if (Array.IndexOf(__result, abBelowExtras[i]) < 0) merged.Add(abBelowExtras[i]);
                abWidenedTypes = merged.Count == __result.Length ? __result : merged.ToArray();
            }
            __result = abWidenedTypes;
        }

        private static Func<int, int, int, int, Func<int, int, byte>, Func<int, int, byte>, object, byte, Func<int, int, double>, Func<int, int, double>, bool, Func<int, int, double>, object>
            CompileEdgeReefLayoutCtor(Type edgeLayout, Type reefTuning, Type floorMark, Type edgeTerrain)
        {
            Type terrainFnT = typeof(Func<,,>).MakeGenericType(typeof(int), typeof(int), edgeTerrain);
            Type markFnT = typeof(Func<,,>).MakeGenericType(typeof(int), typeof(int), floorMark);
            Type[] parameters =
            {
                typeof(int), typeof(int), typeof(int), typeof(int),
                terrainFnT, markFnT, reefTuning, floorMark,
                typeof(Func<int, int, double>), typeof(Func<int, int, double>), typeof(bool)
            };
            ConstructorInfo ctor = edgeLayout.GetConstructor(parameters);
            bool hasSeagrassInputs = ctor == null;
            if (hasSeagrassInputs)
                ctor = edgeLayout.GetConstructor(new[]
                {
                    typeof(int), typeof(int), typeof(int), typeof(int),
                    terrainFnT, markFnT, reefTuning, floorMark,
                    typeof(Func<int, int, double>), typeof(Func<int, int, double>), typeof(bool),
                    typeof(bool), typeof(Func<int, int, double>)
                });
            if (ctor == null) return null;

            var pW = Expression.Parameter(typeof(int));
            var pH = Expression.Parameter(typeof(int));
            var pRing = Expression.Parameter(typeof(int));
            var pBand = Expression.Parameter(typeof(int));
            var pTerrain = Expression.Parameter(typeof(Func<int, int, byte>));
            var pMapMark = Expression.Parameter(typeof(Func<int, int, byte>));
            var pTuning = Expression.Parameter(typeof(object));
            var pKelp = Expression.Parameter(typeof(byte));
            var pReefNoise = Expression.Parameter(typeof(Func<int, int, double>));
            var pKelpNoise = Expression.Parameter(typeof(Func<int, int, double>));
            var pAny = Expression.Parameter(typeof(bool));
            var grass = Expression.Parameter(typeof(Func<int, int, double>));

            var ix = Expression.Parameter(typeof(int));
            var iz = Expression.Parameter(typeof(int));
            LambdaExpression wrapTerrain = Expression.Lambda(terrainFnT, Expression.Convert(Expression.Invoke(pTerrain, ix, iz), edgeTerrain), ix, iz);
            var mx = Expression.Parameter(typeof(int));
            var mz = Expression.Parameter(typeof(int));
            LambdaExpression wrapMark = Expression.Lambda(markFnT, Expression.Convert(Expression.Invoke(pMapMark, mx, mz), floorMark), mx, mz);

            Expression[] inputs =
            {
                pW, pH, pRing, pBand,
                wrapTerrain, wrapMark, Expression.Convert(pTuning, reefTuning), Expression.Convert(pKelp, floorMark),
                pReefNoise, pKelpNoise, pAny
            };
            if (hasSeagrassInputs)
            {
                int count = inputs.Length;
                Array.Resize(ref inputs, count + 2);
                inputs[count] = Expression.NotEqual(grass, Expression.Constant(null, grass.Type));
                inputs[count + 1] = grass;
            }
            NewExpression call = Expression.New(ctor, inputs);

            return Expression.Lambda<Func<int, int, int, int, Func<int, int, byte>, Func<int, int, byte>, object, byte, Func<int, int, double>, Func<int, int, double>, bool, Func<int, int, double>, object>>(
                Expression.Convert(call, typeof(object)),
                pW, pH, pRing, pBand, pTerrain, pMapMark, pTuning, pKelp, pReefNoise, pKelpNoise, pAny, grass).Compile();
        }

        private static float ReadConstant(Type type, string name) =>
            AccessTools.Field(type, name)?.GetRawConstantValue() is float value ? value : float.PositiveInfinity;

        private static Func<T> CompileStaticProp<T>(Type t, string name)
        {
            if (t == null) return null;
            PropertyInfo pi = AccessTools.Property(t, name);
            if (pi?.GetMethod == null || !pi.GetMethod.IsStatic || pi.PropertyType != typeof(T)) return null;
            return Expression.Lambda<Func<T>>(Expression.Property(null, pi)).Compile();
        }

        private static T CompileStaticMethod<T>(Type t, string name, params Type[] args) where T : Delegate
        {
            if (t == null) return null;
            MethodInfo mi = AccessTools.Method(t, name, args);
            return mi != null && mi.IsStatic ? Delegate.CreateDelegate(typeof(T), mi, false) as T : null;
        }

        private static Func<object, T> CompileInstancePropOrField<T>(Type t, string name)
        {
            if (t == null) return null;
            var p = Expression.Parameter(typeof(object));
            PropertyInfo pi = AccessTools.Property(t, name);
            if (pi?.GetMethod != null && pi.PropertyType == typeof(T))
                return Expression.Lambda<Func<object, T>>(Expression.Property(Expression.Convert(p, t), pi), p).Compile();
            FieldInfo fi = AccessTools.Field(t, name);
            if (fi != null && fi.FieldType == typeof(T))
                return Expression.Lambda<Func<object, T>>(Expression.Field(Expression.Convert(p, t), fi), p).Compile();
            return null;
        }

        private static Func<object, IntVec3, byte> CompileInstanceEnumByte(Type t, string name, Type argType)
        {
            if (t == null) return null;
            MethodInfo mi = AccessTools.Method(t, name, new[] { argType });
            if (mi == null) return null;
            var po = Expression.Parameter(typeof(object));
            var pc = Expression.Parameter(typeof(IntVec3));
            return Expression.Lambda<Func<object, IntVec3, byte>>(
                Expression.Convert(Expression.Call(Expression.Convert(po, t), mi, pc), typeof(byte)), po, pc).Compile();
        }

        private static Func<object, int, int, byte> CompileInstanceIntIntByte(Type t, string name)
        {
            if (t == null) return null;
            MethodInfo mi = AccessTools.Method(t, name, new[] { typeof(int), typeof(int) });
            if (mi == null) return null;
            var po = Expression.Parameter(typeof(object));
            var px = Expression.Parameter(typeof(int));
            var pz = Expression.Parameter(typeof(int));
            return Expression.Lambda<Func<object, int, int, byte>>(
                Expression.Convert(Expression.Call(Expression.Convert(po, t), mi, px, pz), typeof(byte)), po, px, pz).Compile();
        }


    }

    public sealed class SpearfishingCompat : IExteriorCompat
    {
        private const byte MarkBare = 0;
        private const byte MarkReef = 1;
        private const byte MarkKelpBrown = 2;
        private const byte MarkKelpOlive = 3;
        private const byte MarkSeagrass = 4;

        private const byte TerrainNone = 0;
        private const byte TerrainLand = 1;
        private const byte TerrainShallow = 2;
        private const byte TerrainDeep = 3;

        private const int CarryOverBand = 6;
        private const int ReefSeedPart = 731402117;



        private readonly SpearfishingBinding b;
        private WavesCompat waves;
        internal void DetachWaves() => waves = null;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly ExteriorChunk[] chunks;
        private readonly float shiftZ;

        private object edgeReefLayout;
        private bool hasFloor, hasGrass;
        private bool reefBuilt;
        private Material reefMat, kelpBrownMat, kelpOliveMat, kelpBrownOverMat, kelpOliveOverMat, grassMat, grassOverMat;

        private sealed class FloorChunk
        {
            public float minX, minZ, maxX, maxZ;
            public Mesh reefMesh;
            public Mesh[] kelpBrownFrames;
            public Mesh[] kelpOliveFrames, grassFrames;
        }
        private FloorChunk[] floorChunks;

        private bool surfBuilt;
        private bool builtSoftSurf;
        private int builtFieldVersion = -1;
        private Material veilMat, veilTurnedMat;
        private Material foamLeaveMat, foamLeaveTurnedMat, foamEnterMat, foamEnterTurnedMat;
        private int veilSyncFrame = -1, foamSyncFrame = -1, rollerSyncFrame = -1;
        private int curFoamFrame, curFoamNextFrame;

        private sealed class SurfChunk
        {
            public float minX, minZ, maxX, maxZ;
            public Mesh veilMesh, veilTurnedMesh;
            public Mesh[] foamFrames, foamTurnedFrames;
            public Mesh rollerMesh, rollerTurnedMesh, boreMesh, boreTurnedMesh;
        }
        private SurfChunk[] surfChunks;

        private bool swellBuilt;
        private bool builtSwell;
        private int swellFieldVersion = -1;
        private Material swellShadeMat, swellWideShadeMat, swellSineDarkMat;
        private Material swellFaceMat, swellWideFaceMat, swellSineLightMat;
        private int swellSyncFrame = -1;

        private sealed class SwellChunk
        {
            public float minX, minZ, maxX, maxZ;
            public Mesh nearMesh, wideMesh, farMesh;
        }
        private SwellChunk[] swellChunks;

        private static readonly Dictionary<int, SpearfishingCompat> activeByMap = new Dictionary<int, SpearfishingCompat>();

        public string Name => "Wild Waters: Spearfishing";
        private bool HasWaves => waves != null && waves.Active;
        public bool Active => hasFloor || HasWaves;
        public bool SuppressTerrain(TerrainDef def) => false;
        public bool SuppressGenericIce => false;
        public bool SuppressGenericSnow => false;

        public static SpearfishingCompat TryCreate(SpearfishingBinding b, WavesCompat waves, Map map, Frame fr, Snapshot snap, ExteriorChunk[] chunks, float shiftZ)
        {
            if (b == null || map == null || snap == null) return null;
            var adapter = new SpearfishingCompat(b, waves, map, fr, snap, chunks, shiftZ);
            return adapter.Active ? adapter : null;
        }

        private SpearfishingCompat(SpearfishingBinding b, WavesCompat waves, Map map, Frame fr, Snapshot snap, ExteriorChunk[] chunks, float shiftZ)
        {
            this.b = b;
            this.waves = waves;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.chunks = chunks;
            this.shiftZ = shiftZ;

            InitEdgeReefLayout();
            if (!Active) return;
            activeByMap[map.uniqueID] = this;
            if (edgeReefLayout != null && !fr.banded)
                RefreshInMapReefBorder();
        }

        private static bool IsOcean(TerrainDef t) =>
            t != null && (t.defName == "WaterOceanDeep" || t.defName == "WaterOceanShallow");

        // Older layouts have no grass inputs. Ask the installed gen step which climates qualify.
        private Func<int, int, double> GrassSampler(object settings, object tuning, float temperature, int seed, int origin)
        {
            if (b.seagrassLayerType == null) return null;
            Type step = settings.GetType();
            if (step.GetMethod("SeagrassFor", new[] { typeof(float) })?.Invoke(settings, new object[] { temperature }) is not true
                || step.GetField("seagrassNoiseFrequency")?.GetValue(settings) is not float frequency) return null;
            foreach (string suffix in new[] { "MinShoreDistance", "FullTo", "MaxShoreDistance", "NearThreshold", "FarThreshold", "FadeRaise" })
            {
                FieldInfo input = step.GetField("seagrass" + suffix);
                FieldInfo output = tuning.GetType().GetField("Seagrass" + suffix);
                if (input == null || output == null || input.FieldType != output.FieldType) return null;
                output.SetValue(tuning, input.GetValue(settings));
            }
            var noise = new Perlin(frequency, 2.0, 0.5, 3, Gen.HashCombineInt(seed, 2), QualityMode.Medium);
            return (x, z) => noise.GetValue(x, 0, z + origin);
        }

        private void InitEdgeReefLayout()
        {
            if (b.fishStockOf == null || b.makeEdgeReefLayout == null || b.reefSettings == null || b.reefTuningType == null
                || b.generatedMarkAt == null || b.liveMarkAt == null || b.layoutMarkAt == null || b.layoutTerrainAt == null) return;
            try
            {
                object floor = b.fishStockOf(map);
                if (floor == null) return;
                int reefCnt = b.reefCellCount != null ? b.reefCellCount(floor) : 0;
                int kelpCnt = b.kelpCellCount != null ? b.kelpCellCount(floor) : 0;
                int grassCnt = b.seagrassCellCount?.Invoke(floor) ?? 0;
                if (reefCnt + kelpCnt + grassCnt <= 0) return;

                object gs = b.reefSettings();
                if (gs == null) return;

                object tuning = Activator.CreateInstance(b.reefTuningType);
                b.rtMinShore?.SetValue(tuning, b.gsMinShore.GetValue(gs));
                b.rtMaxShore?.SetValue(tuning, b.gsMaxShore.GetValue(gs));
                b.rtNearThresh?.SetValue(tuning, b.gsNearThresh.GetValue(gs));
                b.rtFarThresh?.SetValue(tuning, b.gsFarThresh.GetValue(gs));
                b.rtKelpNear?.SetValue(tuning, b.gsKelpNear.GetValue(gs));
                b.rtKelpFar?.SetValue(tuning, b.gsKelpFar.GetValue(gs));
                b.rtKelpMinShore?.SetValue(tuning, b.gsKelpMinShore.GetValue(gs));
                b.rtKelpFadeCells?.SetValue(tuning, b.gsKelpFadeCells.GetValue(gs));
                b.rtKelpFadeRaise?.SetValue(tuning, b.gsKelpFadeRaise.GetValue(gs));

                float noiseFreq = (float)b.gsNoiseFreq.GetValue(gs);
                int seed = Gen.HashCombineInt(map.Tile.tileId, ReefSeedPart);
                var reefNoise = new Perlin(noiseFreq, 2.0, 0.5, 3, seed, QualityMode.Medium);
                var kelpNoise = new Perlin(noiseFreq, 2.0, 0.5, 3, Gen.HashCombineInt(seed, 1), QualityMode.Medium);
                float temperature = Find.WorldGrid[map.Tile].temperature;
                byte kelp = b.kelpForTemp?.Invoke(gs, temperature) ?? MarkBare;
                var grass = GrassSampler(gs, tuning, temperature, seed, fr.originZ);
                hasGrass = grass != null || grassCnt > 0;

                int ring = Math.Max(snap.widthX, snap.widthZ);
                int oz = fr.originZ;
                TerrainGrid tg = map.terrainGrid;

                Func<int, int, byte> terrainAt = (lx, lz) =>
                {
                    TerrainDef td;
                    if (snap.InMap(lx, lz))
                        td = tg.TerrainAt(fr.Cell(lx, lz));
                    else if (snap.InDomain(lx, lz))
                        td = snap.terrainDefs[snap.terrain[snap.Index(lx, lz)]];
                    else
                        return TerrainNone;
                    if (td == null) return TerrainNone;
                    if (td == TerrainDefOf.WaterOceanDeep) return TerrainDeep;
                    if (td == TerrainDefOf.WaterOceanShallow) return TerrainShallow;
                    return TerrainLand;
                };

                Func<int, int, byte> mapMark = (lx, lz) =>
                {
                    IntVec3 c = fr.Cell(lx, lz);
                    return c.InBounds(map) ? b.generatedMarkAt(floor, c) : MarkBare;
                };

                edgeReefLayout = b.makeEdgeReefLayout(
                    snap.sizeX, snap.sizeZ, ring, CarryOverBand,
                    terrainAt, mapMark, tuning, kelp,
                    (lx, lz) => reefNoise.GetValue(lx, 0.0, lz + oz),
                    (lx, lz) => kelpNoise.GetValue(lx, 0.0, lz + oz),
                    true, grass);
                hasFloor = edgeReefLayout != null;
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Spearfishing exterior reef layout failed.", e);
                edgeReefLayout = null;
                hasFloor = false;
            }
        }

        private void RefreshInMapReefBorder()
        {
            if (map.mapDrawer == null) return;
            try
            {
                if (map.mapDrawer.SectionAt(IntVec3.Zero) == null) return;
                int sx = map.Size.x, sz = map.Size.z;
                var done = new HashSet<Section>();
                void RebuildAt(IntVec3 c)
                {
                    Section sec = map.mapDrawer.SectionAt(c);
                    if (sec == null || !done.Add(sec)) return;
                    if (b.reefLayerType != null) sec.GetLayer(b.reefLayerType)?.Regenerate();
                    if (b.kelpBrownLayerType != null) sec.GetLayer(b.kelpBrownLayerType)?.Regenerate();
                    if (b.seagrassLayerType != null) sec.GetLayer(b.seagrassLayerType)?.Regenerate();
                    if (b.kelpOliveLayerType != null) sec.GetLayer(b.kelpOliveLayerType)?.Regenerate();
                }
                for (int x = 0; x < sx; x += 17)
                {
                    RebuildAt(new IntVec3(x, 0, 0));
                    RebuildAt(new IntVec3(x, 0, sz - 1));
                }
                for (int z = 0; z < sz; z += 17)
                {
                    RebuildAt(new IntVec3(0, 0, z));
                    RebuildAt(new IntVec3(sx - 1, 0, z));
                }
                RebuildAt(new IntVec3(sx - 1, 0, sz - 1));
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Spearfishing border reef refresh skipped.", e);
            }
        }

        internal static void ForMapSectionPostfix(Map map, ref object __result)
        {
            if (__result != null || map == null) return;
            if (activeByMap.TryGetValue(map.uniqueID, out SpearfishingCompat sc) && sc.edgeReefLayout != null && !sc.fr.banded)
                __result = sc.edgeReefLayout;
        }

        internal static bool FillSeaPrefix(object __instance, object withRing, ref bool __result)
        {
            if (withRing != null) return true;
            SpearfishingBinding sb = Integrations.Spearfishing;
            if (sb == null || sb.sfMap == null) return true;
            Map m = sb.sfMap.GetValue(__instance) as Map;
            if (m == null || !activeByMap.TryGetValue(m.uniqueID, out SpearfishingCompat sc) || !sc.HasWaves) return true;
            return !sc.TryFillSwellSea(__instance, out __result);
        }

        private bool TryFillSwellSea(object swellFieldInstance, out bool result)
        {
            result = false;
            try
            {
                int extRing = Math.Max(snap.widthX, snap.widthZ);
                int w = map.Size.x + 2 * extRing;
                int h = map.Size.z + 2 * extRing;
                int oz = fr.originZ;
                var sea = new bool[w * h];
                TerrainGrid tg = map.terrainGrid;
                for (int i = 0; i < h; i++)
                {
                    int physZ = i - extRing;
                    int lz = physZ - oz;
                    int row = i * w;
                    for (int j = 0; j < w; j++)
                    {
                        int lx = j - extRing;
                        bool isSea;
                        if (snap.InMap(lx, lz))
                            isSea = IsOcean(tg.BaseTerrainAt(new IntVec3(lx, 0, physZ)));
                        else if (snap.InDomain(lx, lz))
                            isSea = IsOcean(snap.terrainDefs[snap.terrain[snap.Index(lx, lz)]]);
                        else
                            isSea = true;
                        sea[row + j] = isSea;
                    }
                }
                b.sfEdgeRing?.SetValue(swellFieldInstance, null);
                b.sfRing?.SetValue(swellFieldInstance, extRing);
                b.sfWidth?.SetValue(swellFieldInstance, w);
                b.sfHeight?.SetValue(swellFieldInstance, h);
                b.sfSea?.SetValue(swellFieldInstance, sea);
                result = true;
                return true;
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Spearfishing SwellField border sync skipped.", e);
                return false;
            }
        }

        public void OnCoverageChanged() { }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ) => 0;

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            if (!Active) return 0;

            int draws = 0;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            bool softSurf = HasWaves && b.SoftSurfApplied;

            if (hasFloor)
            {
                if (!reefBuilt) BuildFloorChunks();
                if (floorChunks != null)
                {
                    bool updatedKelp = false;
                    int kFrame = 0;
                    for (int i = 0; i < floorChunks.Length; i++)
                    {
                        FloorChunk fc = floorChunks[i];
                        if (fc == null) continue;
                        if (fc.maxX < vMinX || fc.minX > vMaxX || fc.maxZ < vMinZ || fc.minZ > vMaxZ) continue;

                        if (fc.reefMesh != null && reefMat != null)
                        {
                            Graphics.DrawMesh(fc.reefMesh, shifted, reefMat, drawLayer);
                            draws++;
                        }
                        if (fc.kelpBrownFrames != null || fc.kelpOliveFrames != null || fc.grassFrames != null)
                        {
                            if (!updatedKelp)
                            {
                                b.kelpMapUpdate?.Invoke(map);
                                kFrame = Math.Max(0, b.kelpFrame());
                                updatedKelp = true;
                            }
                            draws += DrawSway(fc.kelpBrownFrames, kelpBrownMat, kelpBrownOverMat, kFrame, softSurf, shifted, drawLayer);
                            draws += DrawSway(fc.kelpOliveFrames, kelpOliveMat, kelpOliveOverMat, kFrame, softSurf, shifted, drawLayer);
                            draws += DrawSway(fc.grassFrames, grassMat, grassOverMat, kFrame, softSurf, shifted, drawLayer);
                        }
                    }
                }
            }

            if (!HasWaves) return draws;
            bool swell = b.SwellApplied;
            int fieldVer = waves.FieldVersion;
            if (!surfBuilt || softSurf != builtSoftSurf || (softSurf && fieldVer != builtFieldVersion))
            {
                if (softSurf) BuildSurfChunks();
                else DisposeSurfChunks();
                surfBuilt = true;
                builtSoftSurf = softSurf;
                builtFieldVersion = fieldVer;
            }

            if (softSurf && surfChunks != null)
            {
                bool waveSynced = false;
                Material rBoost0 = null, rBoost1 = null, rBore0 = null, rBore1 = null;
                bool rollerMatsLoaded = false;

                for (int i = 0; i < surfChunks.Length; i++)
                {
                    SurfChunk sc = surfChunks[i];
                    if (sc == null) continue;
                    if (sc.maxX < vMinX || sc.minX > vMaxX || sc.maxZ < vMinZ || sc.minZ > vMaxZ) continue;

                    if (!waveSynced)
                    {
                        waves.EnsureFrameUpdated();
                        waveSynced = true;
                    }

                    if (sc.veilMesh != null || sc.veilTurnedMesh != null)
                    {
                        SyncVeilMaterials();
                        if (sc.veilMesh != null && veilMat != null) { Graphics.DrawMesh(sc.veilMesh, shifted, veilMat, drawLayer); draws++; }
                        if (sc.veilTurnedMesh != null && veilTurnedMat != null) { Graphics.DrawMesh(sc.veilTurnedMesh, shifted, veilTurnedMat, drawLayer); draws++; }
                    }

                    if (sc.foamFrames != null || sc.foamTurnedFrames != null)
                    {
                        SyncFoamMaterials();
                        if (foamLeaveMat != null && foamEnterMat != null)
                        {
                            for (int pass = 0; pass < 2; pass++)
                            {
                                if (sc.foamFrames != null)
                                {
                                    Graphics.DrawMesh(sc.foamFrames[curFoamFrame], shifted, foamLeaveMat, drawLayer);
                                    Graphics.DrawMesh(sc.foamFrames[curFoamNextFrame], shifted, foamEnterMat, drawLayer);
                                    draws += 2;
                                }
                                if (sc.foamTurnedFrames != null)
                                {
                                    Graphics.DrawMesh(sc.foamTurnedFrames[curFoamFrame], shifted, foamLeaveTurnedMat, drawLayer);
                                    Graphics.DrawMesh(sc.foamTurnedFrames[curFoamNextFrame], shifted, foamEnterTurnedMat, drawLayer);
                                    draws += 2;
                                }
                            }
                        }
                    }

                    if (sc.rollerMesh != null || sc.rollerTurnedMesh != null || sc.boreMesh != null || sc.boreTurnedMesh != null)
                    {
                        SyncRollerMaterials();
                        if (!rollerMatsLoaded)
                        {
                            rollerMatsLoaded = true;
                            rBoost0 = b.rollerBoostMaterial?.Invoke(false);
                            rBoost1 = b.rollerBoostMaterial?.Invoke(true);
                            rBore0 = b.rollerBoreMaterial?.Invoke(false);
                            rBore1 = b.rollerBoreMaterial?.Invoke(true);
                        }
                        if (sc.rollerMesh != null && rBoost0 != null)
                        {
                            Graphics.DrawMesh(sc.rollerMesh, shifted, rBoost0, drawLayer);
                            Graphics.DrawMesh(sc.rollerMesh, shifted, rBoost0, drawLayer);
                            draws += 2;
                        }
                        if (sc.rollerTurnedMesh != null && rBoost1 != null)
                        {
                            Graphics.DrawMesh(sc.rollerTurnedMesh, shifted, rBoost1, drawLayer);
                            Graphics.DrawMesh(sc.rollerTurnedMesh, shifted, rBoost1, drawLayer);
                            draws += 2;
                        }
                        if (sc.boreMesh != null && rBore0 != null)
                        {
                            Graphics.DrawMesh(sc.boreMesh, shifted, rBore0, drawLayer);
                            draws++;
                        }
                        if (sc.boreTurnedMesh != null && rBore1 != null)
                        {
                            Graphics.DrawMesh(sc.boreTurnedMesh, shifted, rBore1, drawLayer);
                            draws++;
                        }
                    }
                }
            }

            if (!swellBuilt || swell != builtSwell || (swell && fieldVer != swellFieldVersion))
            {
                if (swell) BuildSwellChunks();
                else DisposeSwellChunks();
                swellBuilt = true;
                builtSwell = swell;
                swellFieldVersion = fieldVer;
            }

            if (swell && swellChunks != null)
            {
                bool swellSynced = false;
                for (int i = 0; i < swellChunks.Length; i++)
                {
                    SwellChunk sc = swellChunks[i];
                    if (sc == null) continue;
                    if (sc.maxX < vMinX || sc.minX > vMaxX || sc.maxZ < vMinZ || sc.minZ > vMaxZ) continue;
                    if (!swellSynced)
                    {
                        waves.EnsureFrameUpdated();
                        SyncSwellMaterials();
                        swellSynced = true;
                    }
                    if (sc.nearMesh != null && swellShadeMat != null) { Graphics.DrawMesh(sc.nearMesh, shifted, swellShadeMat, drawLayer); draws++; }
                    if (sc.wideMesh != null && swellWideShadeMat != null) { Graphics.DrawMesh(sc.wideMesh, shifted, swellWideShadeMat, drawLayer); draws++; }
                    if (sc.farMesh != null && swellSineDarkMat != null) { Graphics.DrawMesh(sc.farMesh, shifted, swellSineDarkMat, drawLayer); draws++; }
                    if (sc.nearMesh != null && swellFaceMat != null) { Graphics.DrawMesh(sc.nearMesh, shifted, swellFaceMat, drawLayer); draws++; }
                    if (sc.wideMesh != null && swellWideFaceMat != null) { Graphics.DrawMesh(sc.wideMesh, shifted, swellWideFaceMat, drawLayer); draws++; }
                    if (sc.farMesh != null && swellSineLightMat != null) { Graphics.DrawMesh(sc.farMesh, shifted, swellSineLightMat, drawLayer); draws++; }
                }
            }

            return draws;
        }


        private void SyncVeilMaterials()
        {
            if (veilSyncFrame == Time.frameCount || veilMat == null) return;
            veilSyncFrame = Time.frameCount;
            Vector2 off = b.surfOffset();
            Color tint = b.veilTint();
            veilMat.mainTextureOffset = off;
            veilTurnedMat.mainTextureOffset = off;
            veilMat.color = tint;
            veilTurnedMat.color = tint;
        }

        private void SyncFoamMaterials()
        {
            if (foamSyncFrame == Time.frameCount) return;
            foamSyncFrame = Time.frameCount;
            b.syncFoam?.Invoke();
            Material f0 = b.foamMaterial?.Invoke(false);
            Material f1 = b.foamMaterial?.Invoke(true);
            if (f0 == null || f1 == null) return;
            if (foamLeaveMat == null)
            {
                foamLeaveMat = new Material(f0) { name = "BTB_SF_FoamLeave" };
                foamLeaveTurnedMat = new Material(f1) { name = "BTB_SF_FoamLeaveT" };
                foamEnterMat = new Material(f0) { name = "BTB_SF_FoamEnter" };
                foamEnterTurnedMat = new Material(f1) { name = "BTB_SF_FoamEnterT" };
            }
            float pos = Mathf.Repeat(b.surfOffset().y, 1f) * b.foamFrameCount;
            curFoamFrame = Mathf.FloorToInt(pos) % b.foamFrameCount;
            curFoamNextFrame = (curFoamFrame + 1) % b.foamFrameCount;
            float frac = pos - Mathf.Floor(pos);
            b.weighFoam(foamLeaveMat, f0, 1f - frac);
            b.weighFoam(foamLeaveTurnedMat, f1, 1f - frac);
            b.weighFoam(foamEnterMat, f0, frac);
            b.weighFoam(foamEnterTurnedMat, f1, frac);
        }


        private void SyncRollerMaterials()
        {
            if (rollerSyncFrame == Time.frameCount) return;
            rollerSyncFrame = Time.frameCount;
            b.syncRollerBoost?.Invoke(1f, 2f);
        }

        private void SyncSwellMaterials()
        {
            if (swellSyncFrame == Time.frameCount || swellFaceMat == null) return;
            swellSyncFrame = Time.frameCount;
            Vector2 off = b.surfOffset();
            swellShadeMat.mainTextureOffset = off;
            swellWideShadeMat.mainTextureOffset = off;
            swellSineDarkMat.mainTextureOffset = off;
            swellFaceMat.mainTextureOffset = off;
            swellWideFaceMat.mainTextureOffset = off;
            swellSineLightMat.mainTextureOffset = off;
        }


        private static int DrawSway(Mesh[] frames, Material mat, Material veil, int frame, bool soft, in Matrix4x4 transform, int layer)
        {
            if (frames == null || frames.Length == 0 || mat == null) return 0;
            Mesh mesh = frames[Math.Min(frame, frames.Length - 1)];
            Graphics.DrawMesh(mesh, transform, mat, layer);
            if (soft || veil == null) return 1;
            Graphics.DrawMesh(mesh, transform, veil, layer);
            return 2;
        }

        private void EnsureFloorMaterials()
        {
            int? underQ = b.underwaterQueue();
            int? seaArtQ = b.seaArtQueue();
            if (reefMat == null) reefMat = MakeFloorMat("Spearfishing/Terrain/ReefOverlay", underQ);
            if (kelpBrownMat == null)
            {
                kelpBrownMat = MakeFloorMat("Spearfishing/Terrain/KelpOverlayBrown", underQ);
                kelpBrownOverMat = MakeOverVeilMat(kelpBrownMat, seaArtQ);
            }
            if (kelpOliveMat == null)
            {
                kelpOliveMat = MakeFloorMat("Spearfishing/Terrain/KelpOverlayOlive", underQ);
                kelpOliveOverMat = MakeOverVeilMat(kelpOliveMat, seaArtQ);
            }
        }

        private static Material MakeFloorMat(string texPath, int? queue)
        {
            Texture2D tex = ContentFinder<Texture2D>.Get(texPath, false);
            if (tex == null) return null;
            tex.wrapMode = TextureWrapMode.Repeat;
            var m = new Material(ShaderDatabase.TransparentPostLight)
            {
                name = "BTB_SF_" + tex.name,
                mainTexture = tex
            };
            if (queue.HasValue) m.renderQueue = queue.Value;
            return m;
        }

        private static Material MakeOverVeilMat(Material under, int? seaArtQ)
        {
            if (under == null || !seaArtQ.HasValue || seaArtQ.Value == under.renderQueue) return null;
            return new Material(under)
            {
                name = under.name + "_OverVeil",
                renderQueue = seaArtQ.Value,
                color = new Color(1f, 1f, 1f, 0.45f)
            };
        }

        private void BuildFloorChunks()
        {
            DisposeFloorChunks();
            reefBuilt = true;
            if (edgeReefLayout == null) return;
            try
            {
                EnsureFloorMaterials();
                object floor = b.fishStockOf(map);
                TerrainGrid tg = map.terrainGrid;
                float y = Altitudes.AltitudeFor(AltitudeLayer.TerrainScatter) - 0.001f;
                int oz = fr.originZ;
                floorChunks = new FloorChunk[chunks.Length];

                for (int ci = 0; ci < chunks.Length; ci++)
                {
                    ExteriorChunk c = chunks[ci];
                    Mesh reef = BuildFloorMesh(c, MarkReef, floor, tg, y, oz, false, out _, out _, out _, out _);
                    Mesh[] kBrown = BuildKelpFrames(c, MarkKelpBrown, floor, tg, y, oz);
                    Mesh[] kOlive = BuildKelpFrames(c, MarkKelpOlive, floor, tg, y, oz);
                    Mesh[] grass = hasGrass ? BuildKelpFrames(c, MarkSeagrass, floor, tg, y, oz) : null;
                    if (grass != null && grassMat == null)
                    {
                        grassMat = MakeFloorMat("Spearfishing/Terrain/SeagrassOverlay", b.underwaterQueue());
                        grassOverMat = MakeOverVeilMat(grassMat, b.seaArtQueue());
                    }
                    if (reef != null || kBrown != null || kOlive != null || grass != null)
                    {
                        floorChunks[ci] = new FloorChunk
                        {
                            minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ,
                            reefMesh = reef,
                            kelpBrownFrames = kBrown,
                            kelpOliveFrames = kOlive, grassFrames = grass
                        };
                    }
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Spearfishing exterior reef/kelp build failed.", e);
                DisposeFloorChunks();
            }
        }

        private float CellFloorStrength(int lx, int lz, byte mark, object floor, TerrainGrid tg)
        {
            if (snap.InMap(lx, lz))
            {
                if (floor == null) return 0f;
                IntVec3 c = fr.Cell(lx, lz);
                if (!c.InBounds(map) || b.liveMarkAt(floor, c) != mark) return 0f;
                return tg.TerrainAt(c) == TerrainDefOf.WaterOceanDeep ? 0.7f : 1f;
            }
            if (b.layoutMarkAt(edgeReefLayout, lx, lz) != mark) return 0f;
            return b.layoutTerrainAt(edgeReefLayout, lx, lz) == TerrainDeep ? 0.7f : 1f;
        }

        private float CornerDeepShare(int lx, int lz, TerrainGrid tg)
        {
            int deep = 0, total = 0;
            for (int dz = -1; dz <= 0; dz++)
            {
                for (int dx = -1; dx <= 0; dx++)
                {
                    int cx = lx + dx, cz = lz + dz;
                    if (snap.InMap(cx, cz))
                    {
                        IntVec3 c = fr.Cell(cx, cz);
                        if (c.InBounds(map))
                        {
                            total++;
                            if (tg.TerrainAt(c) == TerrainDefOf.WaterOceanDeep) deep++;
                        }
                    }
                    else
                    {
                        byte t = b.layoutTerrainAt(edgeReefLayout, cx, cz);
                        if (t != TerrainNone)
                        {
                            total++;
                            if (t == TerrainDeep) deep++;
                        }
                    }
                }
            }
            return total > 0 ? (float)deep / total : 0f;
        }

        private Mesh BuildFloorMesh(ExteriorChunk c, byte mark, object floor, TerrainGrid tg, float y, int oz, bool wantRaw,
            out List<Vector3> rawVerts, out List<Vector2> rawUvs, out List<Color32> rawCols, out List<int> rawTris)
        {
            rawVerts = null; rawUvs = null; rawCols = null; rawTris = null;
            int w = c.maxX - c.minX + 2;
            int h = c.maxZ - c.minZ + 2;

            int sw = w + 1, sh = h + 1;
            var str = new float[sw * sh];
            bool any = false;
            for (int j = 0; j < sh; j++)
            {
                int cz = c.minZ - 1 + j;
                int row = j * sw;
                for (int k = 0; k < sw; k++)
                {
                    float s = CellFloorStrength(c.minX - 1 + k, cz, mark, floor, tg);
                    str[row + k] = s;
                    if (s > 0f) any = true;
                }
            }
            if (!any) return null;

            var alpha = new byte[w * h];
            for (int j = 0; j < h; j++)
            {
                int r = j * w;
                int sr0 = j * sw, sr1 = sr0 + sw;
                for (int k = 0; k < w; k++)
                {
                    float sum = str[sr0 + k] + str[sr0 + k + 1] + str[sr1 + k] + str[sr1 + k + 1];
                    alpha[r + k] = (byte)Mathf.RoundToInt(sum * 0.25f * 255f);
                }
            }

            var vIdx = new int[w * h];
            for (int i = 0; i < vIdx.Length; i++) vIdx[i] = -1;
            var verts = new List<Vector3>(128);
            var uvs = new List<Vector2>(128);
            var cols = new List<Color32>(128);
            var tris = new List<int>(256);

            int GetVert(int at)
            {
                if (vIdx[at] >= 0) return vIdx[at];
                int k = at % w, j = at / w;
                int lx = c.minX + k, lz = c.minZ + j;
                int id = verts.Count;
                vIdx[at] = id;
                verts.Add(new Vector3(lx, y, lz + shiftZ));
                cols.Add(new Color32(255, 255, 255, alpha[at]));
                uvs.Add(new Vector2(lx / 8f, (lz + oz) / 8f));
                return id;
            }

            for (int j = 0; j < h - 1; j++)
            {
                int lz = c.minZ + j;
                int r = j * w;
                for (int k = 0; k < w - 1; k++)
                {
                    int lx = c.minX + k;
                    if (snap.InMap(lx, lz)) continue;
                    int i0 = r + k, i1 = i0 + 1, i2 = i0 + w, i3 = i2 + 1;
                    if (alpha[i0] == 0 && alpha[i1] == 0 && alpha[i2] == 0 && alpha[i3] == 0) continue;
                    b.surfTriangles(GetVert(i0), GetVert(i2), GetVert(i3), GetVert(i1), tris);
                }
            }
            if (tris.Count == 0) return null;

            if (wantRaw)
            {
                rawVerts = verts; rawUvs = uvs; rawCols = cols; rawTris = tris;
                return null;
            }

            var mesh = new Mesh { name = "BTB_SF_Reef" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        [ThreadStatic] private static SpearfishingCompat kelpMeshOwner;
        private static bool kelpDepthPatched;

        private static bool SampleBandedKelpDepth(Map __0, Vector3 __1, ref float __result)
        {
            var owner = kelpMeshOwner;
            if (owner == null || __0 != owner.map) return true;
            __result = owner.CornerDeepShare(Mathf.RoundToInt(__1.x),
                Mathf.RoundToInt(__1.z - owner.shiftZ), __0.terrainGrid);
            return false;
        }

        private Mesh[] BuildKelpFrames(ExteriorChunk c, byte mark, object floor, TerrainGrid tg, float y, int oz)
        {
            if (b.buildKelpFrames == null) return null;
            BuildFloorMesh(c, mark, floor, tg, y, oz, true, out var verts, out var uvs, out var cols, out var tris);
            if (verts == null || tris.Count == 0) return null;
            if (fr.banded && !kelpDepthPatched)
            {
                if (b.kelpDepthSampler == null) return null;
                new Harmony(BorderMod.HarmonyId + ".kelp-exterior").Patch(b.kelpDepthSampler,
                    prefix: new HarmonyMethod(typeof(SpearfishingCompat), nameof(SampleBandedKelpDepth)));
                kelpDepthPatched = true;
            }

            var stagingMesh = new Mesh();
            var previousOwner = kelpMeshOwner;
            try
            {
                var input = new LayerSubMesh(stagingMesh, null);
                input.verts.AddRange(verts);
                input.colors.AddRange(cols);
                input.tris.AddRange(tris);
                foreach (Vector2 uv in uvs) input.uvs.Add(new Vector3(uv.x, uv.y));
                if (fr.banded) kelpMeshOwner = this;
                ulong fingerprint = 0;
                Mesh[] frames = b.buildKelpFrames(input, map, null, ref fingerprint, edgeReefLayout, mark == MarkSeagrass ? 0.5f : 1f);
                if (frames != null)
                    foreach (Mesh mesh in frames)
                        mesh?.RecalculateBounds();
                return frames;
            }
            finally
            {
                kelpMeshOwner = previousOwner;
                UnityEngine.Object.Destroy(stagingMesh);
            }
        }



        private static float BoreCoverage(float distance, float strength)
        {
            float coverage = Mathf.Clamp01(1f - Mathf.Abs(distance - 1f) / 2f);
            return strength * coverage * coverage;
        }

        private static float SampleCycle(float[] cycle, float phase)
        {
            float sample = Mathf.Repeat(phase, 1f) * cycle.Length;
            int start = (int)sample;
            return Mathf.Lerp(cycle[start % cycle.Length], cycle[(start + 1) % cycle.Length], sample - start);
        }

        private static float[] OnFrameGrid(float[] cycle, int samples)
        {
            if (cycle.Length == samples) return cycle;
            var aligned = new float[samples];
            for (int i = 0; i < samples; i++)
                aligned[i] = SampleCycle(cycle, (float)i / samples);
            return aligned;
        }

        private void BuildSurfChunks()
        {
            DisposeSurfChunks();
            try
            {
                Texture2D rollerTex = b.rollerTexture();
                int? veilQ = b.surfVeilQueue();
                if (rollerTex == null || !veilQ.HasValue || b.softVeilTex == null || b.foamCycle == null || b.boreCycle == null) return;

                Texture2D svTex = b.softVeilTex(rollerTex);
                if (svTex == null) return;
                if (veilMat == null)
                {
                    veilMat = new Material(ShaderDatabase.TransparentPostLight) { name = "BTB_SF_Veil", mainTexture = svTex, renderQueue = veilQ.Value };
                    veilTurnedMat = new Material(ShaderDatabase.TransparentPostLight) { name = "BTB_SF_VeilT", mainTexture = svTex, renderQueue = veilQ.Value };
                }

                float[] fCycle = b.foamCycle(rollerTex);
                float[] bCycle = b.boreCycle(rollerTex);
                bool hasFoam = b.foamFrameCount > 0 && fCycle?.Length > 0 && bCycle?.Length > 0;
                if (hasFoam)
                {
                    int count = b.foamFrameCount;
                    int grid = ((Math.Max(fCycle.Length, bCycle.Length) + count - 1) / count) * count;
                    fCycle = OnFrameGrid(fCycle, grid);
                    bCycle = OnFrameGrid(bCycle, grid);
                }
                float cold = 1f - Mathf.Clamp01((map.TileInfo.temperature + 6f) / 24f);
                float yBase = Altitudes.AltitudeFor(AltitudeLayer.TerrainScatter);
                float yVeil = yBase + 0.002f;
                float yFoam = yBase + 0.003f;
                float yRoller = yBase + 0.005f;
                int oz = fr.originZ;
                var whiteWater = new Color32(240, 248, 245, 255);

                surfChunks = new SurfChunk[chunks.Length];

                for (int ci = 0; ci < chunks.Length; ci++)
                {
                    ExteriorChunk c = chunks[ci];
                    int w = c.maxX - c.minX + 2;
                    int h = c.maxZ - c.minZ + 2;
                    int n = w * h;

                    var strArr = new float[n];
                    bool anyStr = false;
                    for (int j = 0; j < h; j++)
                    {
                        int lz = c.minZ + j, r = j * w;
                        for (int k = 0; k < w; k++)
                        {
                            float s = waves.Strength(c.minX + k, lz);
                            strArr[r + k] = s;
                            if (s > 0f) anyStr = true;
                        }
                    }
                    if (!anyStr) continue;

                    var distArr = new float[n];
                    var shoalArr = new float[n];
                    var alongArr = new float[n];
                    var slopeArr = new float[n];
                    for (int j = 0; j < h; j++)
                    {
                        int lz = c.minZ + j, r = j * w;
                        for (int k = 0; k < w; k++)
                        {
                            int lx = c.minX + k, vi = r + k;
                            if (strArr[vi] <= 0f) continue;
                            float d = waves.Corner(lx, lz);
                            distArr[vi] = d;
                            shoalArr[vi] = waves.WaveDist(lx, lz) - b.shoalLag(d);
                            alongArr[vi] = waves.AlongFirst(lx, lz);
                            slopeArr[vi] = waves.WaveSlope(lx, lz);
                        }
                    }

                    var sc = new SurfChunk { minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ };
                    sc.veilMesh = BuildVeilMesh(c, w, h, oz, yVeil, cold, whiteWater, false, distArr, shoalArr, strArr, alongArr);
                    sc.veilTurnedMesh = BuildVeilMesh(c, w, h, oz, yVeil, cold, whiteWater, true, distArr, shoalArr, strArr, alongArr);

                    if (hasFoam)
                    {
                        sc.foamFrames = BuildFoamFrames(c, w, h, oz, yFoam, false, fCycle, bCycle, distArr, shoalArr, strArr, alongArr, slopeArr);
                        sc.foamTurnedFrames = BuildFoamFrames(c, w, h, oz, yFoam, true, fCycle, bCycle, distArr, shoalArr, strArr, alongArr, slopeArr);
                    }

                    sc.rollerMesh = BuildRollerMesh(c, w, h, oz, yRoller, false, false, distArr, shoalArr, strArr, alongArr, slopeArr);
                    sc.rollerTurnedMesh = BuildRollerMesh(c, w, h, oz, yRoller, true, false, distArr, shoalArr, strArr, alongArr, slopeArr);
                    sc.boreMesh = BuildRollerMesh(c, w, h, oz, yRoller, false, true, distArr, shoalArr, strArr, alongArr, slopeArr);
                    sc.boreTurnedMesh = BuildRollerMesh(c, w, h, oz, yRoller, true, true, distArr, shoalArr, strArr, alongArr, slopeArr);

                    if (sc.veilMesh != null || sc.veilTurnedMesh != null || sc.foamFrames != null || sc.foamTurnedFrames != null ||
                        sc.rollerMesh != null || sc.rollerTurnedMesh != null || sc.boreMesh != null || sc.boreTurnedMesh != null)
                        surfChunks[ci] = sc;
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Spearfishing exterior SoftSurf build failed.", e);
                DisposeSurfChunks();
            }
        }

        private Mesh BuildVeilMesh(ExteriorChunk c, int w, int h, int oz, float y, float cold, Color32 whiteWater, bool turned,
            float[] distArr, float[] shoalArr, float[] strArr, float[] alongArr)
        {
            int n = w * h;
            var alpha = new byte[n];
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                float s = strArr[i];
                if (s <= 0f) continue;
                float mult = turned ? (1f - alongArr[i]) : alongArr[i];
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(WavesCompat.VeilAlpha(distArr[i], s) * mult * 255f), 0, 255);
                alpha[i] = a;
                if (a != 0) any = true;
            }
            if (!any) return null;

            var vIdx = new int[n];
            for (int i = 0; i < n; i++) vIdx[i] = -1;
            var verts = new List<Vector3>(128);
            var uvs = new List<Vector2>(128);
            var cols = new List<Color32>(128);
            var tris = new List<int>(256);

            int GetVert(int at)
            {
                if (vIdx[at] >= 0) return vIdx[at];
                int k = at % w, j = at / w;
                int lx = c.minX + k, lz = c.minZ + j;
                float pz = lz + oz;
                int id = verts.Count;
                vIdx[at] = id;
                verts.Add(new Vector3(lx, y, lz + shiftZ));
                Color32 baseCol = WavesCompat.WaterColor(distArr[at], strArr[at], cold);
                Color32 col = Color32.Lerp(baseCol, whiteWater, 0.25f);
                cols.Add(new Color32(col.r, col.g, col.b, alpha[at]));
                uvs.Add(turned ? WavesCompat.ShoreTurnedUv(lx, pz, shoalArr[at]) : WavesCompat.ShoreUv(lx, pz, shoalArr[at]));
                return id;
            }

            for (int j = 0; j < h - 1; j++)
            {
                int lz = c.minZ + j, r = j * w;
                for (int k = 0; k < w - 1; k++)
                {
                    int lx = c.minX + k;
                    if (snap.InMap(lx, lz)) continue;
                    int i0 = r + k, i1 = i0 + 1, i2 = i0 + w, i3 = i2 + 1;
                    if (alpha[i0] == 0 && alpha[i1] == 0 && alpha[i2] == 0 && alpha[i3] == 0) continue;
                    b.surfTriangles(GetVert(i0), GetVert(i2), GetVert(i3), GetVert(i1), tris);
                }
            }
            if (tris.Count == 0) return null;

            var mesh = new Mesh { name = turned ? "BTB_SF_VeilT" : "BTB_SF_Veil" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private Mesh[] BuildFoamFrames(ExteriorChunk c, int w, int h, int oz, float y, bool turned,
            float[] cycle, float[] boreCycle, float[] distArr, float[] shoalArr, float[] strArr, float[] alongArr, float[] slopeArr)
        {
            int n = w * h;
            var fStr = new float[n];
            var bStr = new float[n];
            bool any = false;
            for (int j = 0; j < h; j++)
            {
                int lz = c.minZ + j;
                float pz = lz + oz;
                int r = j * w;
                for (int k = 0; k < w; k++)
                {
                    int vi = r + k;
                    float s = strArr[vi];
                    if (s <= 0f) continue;
                    int lx = c.minX + k;
                    float d = distArr[vi];
                    float mult = turned ? (1f - alongArr[vi]) : alongArr[vi];
                    float slope = slopeArr[vi];
                    float crest = WavesCompat.RollerAlpha(d, s) * slope;
                    float lace = WavesCompat.LaceAlpha(d, s) * WavesCompat.PatchLace(lx, pz);
                    float fs = mult * Mathf.Sqrt(Mathf.Clamp01(crest) * Mathf.Clamp01(lace));
                    float bs = mult * BoreCoverage(d, s);
                    fStr[vi] = fs;
                    bStr[vi] = bs;
                    if (fs > 0f || bs > 0f) any = true;
                }
            }
            if (!any) return null;

            var vIdx = new int[n];
            for (int i = 0; i < n; i++) vIdx[i] = -1;
            var verts = new List<Vector3>(128);
            var uvs = new List<Vector2>(128);
            var tris = new List<int>(256);
            var vFoam = new List<float>(128);
            var vBore = new List<float>(128);
            var vWave = new List<float>(128);

            int GetVert(int at)
            {
                if (vIdx[at] >= 0) return vIdx[at];
                int k = at % w, j = at / w;
                int lx = c.minX + k, lz = c.minZ + j;
                float pz = lz + oz;
                float sd = shoalArr[at];
                int id = verts.Count;
                vIdx[at] = id;
                verts.Add(new Vector3(lx, y, lz + shiftZ));
                uvs.Add(turned ? WavesCompat.LaceTurnedUv(lx, pz, sd) : WavesCompat.LaceUv(lx, pz, sd));
                vFoam.Add(fStr[at]);
                vBore.Add(bStr[at]);
                vWave.Add(WavesCompat.ShoreUv(lx, pz, sd).y);
                return id;
            }

            for (int j = 0; j < h - 1; j++)
            {
                int lz = c.minZ + j, r = j * w;
                for (int k = 0; k < w - 1; k++)
                {
                    int lx = c.minX + k;
                    if (snap.InMap(lx, lz)) continue;
                    int i0 = r + k, i1 = i0 + 1, i2 = i0 + w, i3 = i2 + 1;
                    if (fStr[i0] <= 0f && fStr[i1] <= 0f && fStr[i2] <= 0f && fStr[i3] <= 0f &&
                        bStr[i0] <= 0f && bStr[i1] <= 0f && bStr[i2] <= 0f && bStr[i3] <= 0f) continue;
                    b.surfTriangles(GetVert(i0), GetVert(i2), GetVert(i3), GetVert(i1), tris);
                }
            }
            if (tris.Count == 0) return null;

            int vc = verts.Count;
            var frames = new Mesh[b.foamFrameCount];
            var colBuf = new Color32[vc];
            int samples = cycle.Length;
            int samplesPerFrame = samples / frames.Length;
            MeshData.CpuMeshData template = null;
            MeshData.VertexAttribute color = default;
            var sampleBase = new int[vc];
            var fraction = new float[vc];
            var bounds = new Bounds(verts[0], Vector3.zero);
            for (int i = 0; i < vc; i++)
            {
                float sample = Mathf.Repeat(vWave[i], 1f) * samples;
                int index = (int)sample;
                sampleBase[i] = index == samples ? 0 : index;
                fraction[i] = sample - index;
                bounds.Encapsulate(verts[i]);
            }

            for (int f = 0; f < frames.Length; f++)
            {
                int phase = f * samplesPerFrame;
                for (int i = 0; i < vc; i++)
                {
                    int aIndex = sampleBase[i] + phase;
                    if (aIndex >= samples) aIndex -= samples;
                    int bIndex = aIndex + 1 == samples ? 0 : aIndex + 1;
                    float lace = Mathf.Clamp01(vFoam[i] * Mathf.LerpUnclamped(cycle[aIndex], cycle[bIndex], fraction[i]));
                    float bore = Mathf.Clamp01(vBore[i] * Mathf.LerpUnclamped(boreCycle[aIndex], boreCycle[bIndex], fraction[i]));
                    float a = lace + (1f - lace) * bore;
                    colBuf[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
                var mesh = new Mesh { name = turned ? "BTB_SF_FoamT" : "BTB_SF_Foam" };
                if (template != null)
                {
                    var copy = template.Clone();
                    mesh.EngineMesh.ReplaceCpuStorage(copy);
                    var stream = copy.GetVertexStream(color.Stream).AsSpan();
                    int stride = copy.Layout.GetStreamStride(color.Stream);
                    int alpha = color.OffsetBytes + 3;
                    for (int i = 0; i < vc; i++, alpha += stride)
                        stream[alpha] = colBuf[i].a;
                }
                else
                {
                    mesh.SetVertices(verts);
                    mesh.SetTriangles(tris, 0, false);
                    mesh.SetColors(colBuf);
                    mesh.SetUVs(0, uvs);
                    mesh.bounds = bounds;
                    var data = mesh.EngineMesh.CpuStorage;
                    if (f == 0 && data.Layout.TryGetAttribute(MeshData.VertexAttributeSemantic.Color, out color)
                        && color.Format == MeshData.VertexAttributeFormat.UNorm8 && color.Dimension == 4)
                        template = data;
                }
                frames[f] = mesh;
            }
            return frames;
        }

        private Mesh BuildRollerMesh(ExteriorChunk c, int w, int h, int oz, float y, bool turned, bool bore,
            float[] distArr, float[] shoalArr, float[] strArr, float[] alongArr, float[] slopeArr)
        {
            int n = w * h;
            var alpha = new byte[n];
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                float s = strArr[i];
                if (s <= 0f) continue;
                float d = distArr[i];
                float mult = turned ? (1f - alongArr[i]) : alongArr[i];
                float rStr = WavesCompat.RollerAlpha(d, s) * mult * slopeArr[i];
                float val;
                if (bore)
                {
                    float bStr = BoreCoverage(d, s) * mult;
                    val = Mathf.Max(bStr - rStr, 0f);
                }
                else val = rStr;
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(val * 255f), 0, 255);
                alpha[i] = a;
                if (a != 0) any = true;
            }
            if (!any) return null;

            var vIdx = new int[n];
            for (int i = 0; i < n; i++) vIdx[i] = -1;
            var verts = new List<Vector3>(128);
            var uvs = new List<Vector2>(128);
            var cols = new List<Color32>(128);
            var tris = new List<int>(256);

            int GetVert(int at)
            {
                if (vIdx[at] >= 0) return vIdx[at];
                int k = at % w, j = at / w;
                int lx = c.minX + k, lz = c.minZ + j;
                float pz = lz + oz;
                int id = verts.Count;
                vIdx[at] = id;
                verts.Add(new Vector3(lx, y, lz + shiftZ));
                cols.Add(new Color32(255, 255, 255, alpha[at]));
                uvs.Add(turned ? WavesCompat.ShoreTurnedUv(lx, pz, shoalArr[at]) : WavesCompat.ShoreUv(lx, pz, shoalArr[at]));
                return id;
            }

            for (int j = 0; j < h - 1; j++)
            {
                int lz = c.minZ + j, r = j * w;
                for (int k = 0; k < w - 1; k++)
                {
                    int lx = c.minX + k;
                    if (snap.InMap(lx, lz)) continue;
                    int i0 = r + k, i1 = i0 + 1, i2 = i0 + w, i3 = i2 + 1;
                    if (alpha[i0] == 0 && alpha[i1] == 0 && alpha[i2] == 0 && alpha[i3] == 0) continue;
                    b.surfTriangles(GetVert(i0), GetVert(i2), GetVert(i3), GetVert(i1), tris);
                }
            }
            if (tris.Count == 0) return null;

            var mesh = new Mesh { name = bore ? (turned ? "BTB_SF_BoreT" : "BTB_SF_Bore") : (turned ? "BTB_SF_RollerT" : "BTB_SF_Roller") };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }


        private void EnsureSwellMaterials(Texture2D rollerTex, int queue)
        {
            if (swellFaceMat != null) return;
            Material Make(Texture2D tex, Color tint, string name) =>
                tex == null ? null : new Material(ShaderDatabase.TransparentPostLight) { name = name, mainTexture = tex, color = tint, renderQueue = queue };

            swellShadeMat = Make(b.swellShadeTex?.Invoke(rollerTex), b.swellShadeTint, "BTB_SF_SwellShade");
            swellWideShadeMat = Make(b.swellWideShadeTex?.Invoke(rollerTex), b.swellWideShadeTint, "BTB_SF_SwellWideShade");
            swellSineDarkMat = Make(b.swellSineDarkTex?.Invoke(rollerTex), b.swellSineDarkTint, "BTB_SF_SwellSineDark");
            swellFaceMat = Make(b.swellFaceTex?.Invoke(rollerTex), b.swellFaceTint, "BTB_SF_SwellFace");
            swellWideFaceMat = Make(b.swellWideFaceTex?.Invoke(rollerTex), b.swellWideFaceTint, "BTB_SF_SwellWideFace");
            swellSineLightMat = Make(b.swellSineLightTex?.Invoke(rollerTex), b.swellSineLightTint, "BTB_SF_SwellSineLight");
        }

        private void BuildSwellChunks()
        {
            DisposeSwellChunks();
            if (b.farSwellShade == null || b.offshorePhase == null) return;
            try
            {
                Texture2D rollerTex = b.rollerTexture();
                int? sq = b.swellQueue();
                if (rollerTex == null || !sq.HasValue) return;
                EnsureSwellMaterials(rollerTex, sq.Value);
                if (swellFaceMat == null) return;

                object sharedSwell = null;
                float[] localDist = null, localPhase = null;
                int domW = snap.DomainW, domH = snap.DomainH;

                sharedSwell = b.swellFieldFor?.Invoke(map, false);
                if (sharedSwell != null && b.sfRing?.GetValue(sharedSwell) is int ring && ring == 0)
                    sharedSwell = null;
                if (sharedSwell == null && b.swellLayoutBuild != null && b.swellCorner != null &&
                    b.slDistance != null && b.slPhase != null)
                {
                    var sea = new bool[domW * domH];
                    TerrainGrid tg = map.terrainGrid;
                    int wx = snap.widthX, wz = snap.widthZ;
                    for (int dz = 0; dz < domH; dz++)
                    {
                        int lz = dz - wz, row = dz * domW;
                        for (int dx = 0; dx < domW; dx++)
                        {
                            int lx = dx - wx;
                            TerrainDef td = snap.InMap(lx, lz)
                                ? tg.BaseTerrainAt(fr.Cell(lx, lz))
                                : snap.terrainDefs[snap.terrain[snap.Index(lx, lz)]];
                            sea[row + dx] = IsOcean(td);
                        }
                    }
                    object res = b.swellLayoutBuild(sea, domW, domH);
                    if (res != null)
                    {
                        localDist = b.slDistance.GetValue(res) as float[];
                        localPhase = b.slPhase.GetValue(res) as float[];
                    }
                }

                bool hasSwell = sharedSwell != null || (localDist != null && localPhase != null);
                float ySwell = Altitudes.AltitudeFor(AltitudeLayer.TerrainScatter) + 0.004f;
                int oz = fr.originZ;
                swellChunks = new SwellChunk[chunks.Length];

                for (int ci = 0; ci < chunks.Length; ci++)
                {
                    ExteriorChunk c = chunks[ci];
                    int w = c.maxX - c.minX + 2;
                    int h = c.maxZ - c.minZ + 2;
                    int n = w * h;

                    var aNear = new byte[n];
                    var aWide = new byte[n];
                    var aFar = new byte[n];
                    var uvs = new Vector2[n];
                    bool anyNear = false, anyWide = false, anyFar = false;

                    for (int j = 0; j < h; j++)
                    {
                        int lz = c.minZ + j;
                        float pz = lz + oz;
                        int r = j * w;
                        for (int k = 0; k < w; k++)
                        {
                            int lx = c.minX + k, vi = r + k;
                            if (waves.Strength(lx, lz) < 1f) continue;

                            float d = waves.Corner(lx, lz);
                            float fade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(b.swellFadeStart, b.swellFadeEnd, d));
                            if (fade <= 0f) continue;

                            float tWide = Mathf.InverseLerp(b.swellWideStart, b.swellWideEnd, d);
                            float shoreWeight = 1f - Mathf.SmoothStep(0f, 1f, tWide);
                            float own = 0f, ph = 0f;
                            if (sharedSwell != null)
                            {
                                own = b.swellFieldDistance(sharedSwell, lx, lz + oz);
                                if (own > b.swellBlendFrom) ph = b.swellFieldPhase(sharedSwell, lx, lz + oz);
                            }
                            else if (localDist != null)
                            {
                                own = b.swellCorner(localDist, domW, domH, lx + snap.widthX, lz + snap.widthZ);
                                if (own > b.swellBlendFrom) ph = b.swellCorner(localPhase, domW, domH, lx + snap.widthX, lz + snap.widthZ);
                            }

                            float farShade = hasSwell ? b.farSwellShade(own) : 0f;
                            byte bn = (byte)Mathf.RoundToInt(fade * shoreWeight * 255f);
                            byte bw = (byte)Mathf.RoundToInt(fade * (1f - shoreWeight) * (1f - farShade) * 255f);
                            byte bf = (byte)Mathf.RoundToInt(fade * (1f - shoreWeight) * farShade * 255f);
                            aNear[vi] = bn; aWide[vi] = bw; aFar[vi] = bf;
                            if (bn != 0) anyNear = true;
                            if (bw != 0) anyWide = true;
                            if (bf != 0) anyFar = true;

                            float shoaled = waves.WaveDist(lx, lz) - b.shoalLag(d);
                            float waveDist;
                            if (!hasSwell || own <= b.swellBlendFrom)
                                waveDist = shoaled;
                            else
                            {
                                float wobble = own > b.swellWarpFrom ? WavesCompat.Warped(lx, pz) : 0f;
                                waveDist = b.offshorePhase(shoaled, ph, own, wobble);
                            }
                            uvs[vi] = WavesCompat.ShoreUv(lx, pz, waveDist);
                        }
                    }

                    if (!anyNear && !anyWide && !anyFar) continue;
                    var sc = new SwellChunk
                    {
                        minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ,
                        nearMesh = anyNear ? BuildSwellBandMesh(c, w, h, ySwell, aNear, uvs, "BTB_SF_SwellNear") : null,
                        wideMesh = anyWide ? BuildSwellBandMesh(c, w, h, ySwell, aWide, uvs, "BTB_SF_SwellWide") : null,
                        farMesh = anyFar ? BuildSwellBandMesh(c, w, h, ySwell, aFar, uvs, "BTB_SF_SwellFar") : null
                    };
                    if (sc.nearMesh != null || sc.wideMesh != null || sc.farMesh != null)
                        swellChunks[ci] = sc;
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Spearfishing exterior swell build failed.", e);
                DisposeSwellChunks();
            }
        }

        private Mesh BuildSwellBandMesh(ExteriorChunk c, int w, int h, float y, byte[] alpha, Vector2[] uvs, string meshName)
        {
            int n = w * h;
            var vIdx = new int[n];
            for (int i = 0; i < n; i++) vIdx[i] = -1;
            var verts = new List<Vector3>(128);
            var outUvs = new List<Vector2>(128);
            var cols = new List<Color32>(128);
            var tris = new List<int>(256);

            int GetVert(int at)
            {
                if (vIdx[at] >= 0) return vIdx[at];
                int k = at % w, j = at / w;
                int id = verts.Count;
                vIdx[at] = id;
                verts.Add(new Vector3(c.minX + k, y, c.minZ + j + shiftZ));
                cols.Add(new Color32(255, 255, 255, alpha[at]));
                outUvs.Add(uvs[at]);
                return id;
            }

            for (int j = 0; j < h - 1; j++)
            {
                int lz = c.minZ + j, r = j * w;
                for (int k = 0; k < w - 1; k++)
                {
                    int lx = c.minX + k;
                    if (snap.InMap(lx, lz)) continue;
                    int i0 = r + k, i1 = i0 + 1, i2 = i0 + w, i3 = i2 + 1;
                    if (alpha[i0] == 0 && alpha[i1] == 0 && alpha[i2] == 0 && alpha[i3] == 0) continue;
                    b.surfTriangles(GetVert(i0), GetVert(i2), GetVert(i3), GetVert(i1), tris);
                }
            }
            if (tris.Count == 0) return null;

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, outUvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }


        private static void DestroyMesh(ref Mesh m)
        {
            if (m != null) { UnityEngine.Object.Destroy(m); m = null; }
        }

        private static void DestroyMeshes(ref Mesh[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
                if (arr[i] != null) UnityEngine.Object.Destroy(arr[i]);
            arr = null;
        }

        private static void DestroyMat(ref Material m)
        {
            if (m != null) { UnityEngine.Object.Destroy(m); m = null; }
        }

        private void DisposeFloorChunks()
        {
            if (floorChunks == null) return;
            for (int i = 0; i < floorChunks.Length; i++)
            {
                FloorChunk fc = floorChunks[i];
                if (fc == null) continue;
                DestroyMesh(ref fc.reefMesh);
                DestroyMeshes(ref fc.kelpBrownFrames);
                DestroyMeshes(ref fc.kelpOliveFrames);
                DestroyMeshes(ref fc.grassFrames);
            }
            floorChunks = null;
        }

        private void DisposeSurfChunks()
        {
            if (surfChunks == null) return;
            for (int i = 0; i < surfChunks.Length; i++)
            {
                SurfChunk sc = surfChunks[i];
                if (sc == null) continue;
                DestroyMesh(ref sc.veilMesh);
                DestroyMesh(ref sc.veilTurnedMesh);
                DestroyMeshes(ref sc.foamFrames);
                DestroyMeshes(ref sc.foamTurnedFrames);
                DestroyMesh(ref sc.rollerMesh);
                DestroyMesh(ref sc.rollerTurnedMesh);
                DestroyMesh(ref sc.boreMesh);
                DestroyMesh(ref sc.boreTurnedMesh);
            }
            surfChunks = null;
        }

        private void DisposeSwellChunks()
        {
            if (swellChunks == null) return;
            for (int i = 0; i < swellChunks.Length; i++)
            {
                SwellChunk sc = swellChunks[i];
                if (sc == null) continue;
                DestroyMesh(ref sc.nearMesh);
                DestroyMesh(ref sc.wideMesh);
                DestroyMesh(ref sc.farMesh);
            }
            swellChunks = null;
        }

        public void Dispose()
        {
            if (map != null && activeByMap.TryGetValue(map.uniqueID, out SpearfishingCompat cur) && cur == this)
                activeByMap.Remove(map.uniqueID);

            DisposeFloorChunks();
            DisposeSurfChunks();
            DisposeSwellChunks();

            DestroyMat(ref reefMat);
            DestroyMat(ref kelpBrownMat);
            DestroyMat(ref kelpOliveMat);
            DestroyMat(ref grassMat);
            DestroyMat(ref grassOverMat);
            DestroyMat(ref kelpBrownOverMat);
            DestroyMat(ref kelpOliveOverMat);
            DestroyMat(ref veilMat);
            DestroyMat(ref veilTurnedMat);
            DestroyMat(ref foamLeaveMat);
            DestroyMat(ref foamLeaveTurnedMat);
            DestroyMat(ref foamEnterMat);
            DestroyMat(ref foamEnterTurnedMat);
            DestroyMat(ref swellShadeMat);
            DestroyMat(ref swellWideShadeMat);
            DestroyMat(ref swellSineDarkMat);
            DestroyMat(ref swellFaceMat);
            DestroyMat(ref swellWideFaceMat);
            DestroyMat(ref swellSineLightMat);
        }
    }
}
