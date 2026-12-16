using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public sealed class IsoRimBinding
    {
        public readonly Func<bool> viewReady;
        internal readonly Action<LayerSubMesh, Vector3, Vector3, Vector3, Vector3, Color32> quad;
        internal readonly Action<LayerSubMesh, Vector3, Vector3, Vector3, Vector3, Vector2, Vector2, Vector2, Vector2, Color32> texturedQuad;
        internal readonly IntVec3[] FaceOut, FaceRight;
        internal readonly int[] CornerX, CornerZ, FaceLeft, FaceRightCorner;
        public readonly Func<bool> viewActive;
        public readonly Func<bool> perspective;
        public readonly Func<float> squash;
        public readonly Func<float> wallHeight;
        public readonly Func<bool> fogLid;
        public readonly Func<Matrix4x4> lightingMatrix;
        public readonly Func<CellRect> shownViewRect;

        public readonly Func<bool> walls3D;
        public readonly Func<bool> texturedWalls;
        public readonly Func<bool> ruggedRock;
        public readonly Func<bool> trees3D;
        public readonly Func<bool> models3D;
        public readonly Func<bool> uprightPlants;
        public readonly Func<float> plantCardSize;
        public readonly Func<bool> waterStyle;
        public readonly Func<bool> effects3D;
        public readonly Func<bool> outlines;
        public readonly Func<bool> texturedModels;
        public readonly Func<bool> lightingFix;
        public readonly Func<bool> skyEnabled;
        public readonly Func<bool> distanceFog;

        public readonly Func<bool> sunShadowsReplaceGround;
        public readonly Func<Map, bool> openSky;
        public readonly Func<Map, bool> isSpaceMap;
        public readonly Func<bool> cullEnabled;
        public readonly Func<Vector3, Vector3, bool> boxVisible;
        public readonly Func<Material, Material> overlayFor;
        public readonly Func<Material, Material> cardFor;
        public readonly Func<string, Shader> shaderOf;
        public readonly Func<string, Texture2D> getTex;
        public readonly Func<Material> waterOverlay;
        public readonly Func<Map, IntVec3, float> topOf;
        public readonly Func<int, int, int, float> hashUnit;
        internal readonly Color[] waterPalette;
        internal readonly Action loadWaves;
        internal readonly FieldInfo rippleSource, currentSource;
        internal readonly Func<TerrainDef, int> waterDepth;
        internal readonly Action<List<Vector3>, List<Vector2>, List<int>, IntVec3, float, Vector3, Vector3, float> waveCell;
        public readonly Func<TerrainDef, bool> isMovingWater;
        private readonly Func<object, int, bool> modelOwnColour;

        private readonly MethodInfo modelTryGet;
        private readonly FieldInfo meDef, meVariants, meImmature;
        private readonly MethodInfo meFit, meYaw, meSwapped;
        private readonly FieldInfo mdScale, mdScaleJitter, mdRandomRotation, mdGrowthScale, mdScatter, mdOffset, mdOutline, mdFlat, mdLayFlat;
        private readonly FieldInfo mPositions, mNormals, mColors, mTinted, mUvs, mMaterial, mMaterials, mHull, mNoOutline, mMaxY;
        private readonly FieldInfo mmTexture, mmColor, mmLeaf, mmTwig, mmFire, mmGlow, mmSheet, mmRuntimeTex;

        private readonly Dictionary<ThingDef, CachedModelEntry> modelCache = new Dictionary<ThingDef, CachedModelEntry>();

        private static Func<SectionLayer, Map> sectionLayerMap;
        private static bool edgePatched;

        public bool ViewReady => viewReady();
        public CellRect ShownViewRect() => shownViewRect();

        public static IsoRimBinding Create()
        {
            Type view3D = GenTypes.GetTypeInAnyAssembly("IsoRim.View3D");
            Type mod = GenTypes.GetTypeInAnyAssembly("IsoRim.IsoRimMod");
            Type r3dMat = GenTypes.GetTypeInAnyAssembly("IsoRim.R3DMaterials");
            Type r3dTex = GenTypes.GetTypeInAnyAssembly("IsoRim.R3DTextures");
            Type isoGlow = GenTypes.GetTypeInAnyAssembly("IsoRim.IsoGlow");
            Type isoCellMap = GenTypes.GetTypeInAnyAssembly("IsoRim.IsoCellMap");
            Type cards = GenTypes.GetTypeInAnyAssembly("IsoRim.UprightCards");
            Type sky = GenTypes.GetTypeInAnyAssembly("IsoRim.Sky");
            Type spaceEdges = GenTypes.GetTypeInAnyAssembly("IsoRim.SpaceEdges");
            Type sss = GenTypes.GetTypeInAnyAssembly("IsoRim.SunShadowsSS");
            Type cull = GenTypes.GetTypeInAnyAssembly("IsoRim.Cull");
            Type edgeLayer = GenTypes.GetTypeInAnyAssembly("IsoRim.SectionLayer_IsoRimEdge");
            Type modelLib = GenTypes.GetTypeInAnyAssembly("IsoRim.ModelLibrary");
            Type modelEntry = GenTypes.GetTypeInAnyAssembly("IsoRim.ModelEntry");
            Type modelT = GenTypes.GetTypeInAnyAssembly("IsoRim.Model");
            Type modelMat = GenTypes.GetTypeInAnyAssembly("IsoRim.ModelMaterial");
            Type modelDef = GenTypes.GetTypeInAnyAssembly("IsoRim.ModelDef");

            if (view3D == null || mod == null || r3dMat == null) return null;

            var b = new IsoRimBinding(view3D, mod, r3dMat, r3dTex, isoGlow, isoCellMap, cards, sky, spaceEdges, sss, cull, edgeLayer, modelLib, modelEntry, modelT, modelMat, modelDef);
            if (b.viewReady == null || b.squash == null || b.wallHeight == null || b.shaderOf == null || b.hashUnit == null || b.isMovingWater == null || b.modelOwnColour == null) return null;
            return b;
        }

        private IsoRimBinding(Type view3D, Type mod, Type r3dMat, Type r3dTex, Type isoGlow, Type isoCellMap, Type cards,
            Type sky, Type spaceEdges, Type sss, Type cull, Type edgeLayer,
            Type modelLib, Type modelEntry, Type modelT, Type modelMat, Type modelDef)
        {
            var writer = GenTypes.GetTypeInAnyAssembly("IsoRim.MeshWriter");
            var walls = GenTypes.GetTypeInAnyAssembly("IsoRim.WallBoxes");
            if (writer == null || walls == null) return;
            var vector = typeof(Vector3);
            quad = AccessTools.Method(writer, "Quad", new[] { typeof(LayerSubMesh), vector, vector, vector, vector, typeof(Color32) })
                ?.CreateDelegate<Action<LayerSubMesh, Vector3, Vector3, Vector3, Vector3, Color32>>();
            texturedQuad = AccessTools.Method(writer, "TexturedQuad")
                ?.CreateDelegate<Action<LayerSubMesh, Vector3, Vector3, Vector3, Vector3, Vector2, Vector2, Vector2, Vector2, Color32>>();
            T[] FaceData<T>(string name) => AccessTools.Field(walls, name)?.GetValue(null) as T[];
            FaceOut = FaceData<IntVec3>(nameof(FaceOut));
            FaceRight = FaceData<IntVec3>(nameof(FaceRight));
            CornerX = FaceData<int>(nameof(CornerX));
            CornerZ = FaceData<int>(nameof(CornerZ));
            FaceLeft = FaceData<int>(nameof(FaceLeft));
            FaceRightCorner = FaceData<int>(nameof(FaceRightCorner));
            if (quad == null || texturedQuad == null || FaceOut?.Length != 4 || FaceRight?.Length != 4 ||
                CornerX?.Length != 4 || CornerZ?.Length != 4 || FaceLeft?.Length != 4 || FaceRightCorner?.Length != 4) return;

            Type hashing = GenTypes.GetTypeInAnyAssembly("IsoRim.Hashing");
            MethodInfo unit = hashing != null ? AccessTools.Method(hashing, "Unit", new[] { typeof(int), typeof(int), typeof(int) }) : null;
            hashUnit = unit != null && unit.IsStatic && unit.ReturnType == typeof(float)
                ? (Func<int, int, int, float>)Delegate.CreateDelegate(typeof(Func<int, int, int, float>), unit) : null;
            Type waterLayer = GenTypes.GetTypeInAnyAssembly("IsoRim.SectionLayer_IsoRimWater");
            if (waterLayer == null) return;
            loadWaves = AccessTools.Method(waterLayer, "LoadWaves", Type.EmptyTypes)?.CreateDelegate<Action>();
            rippleSource = AccessTools.Field(waterLayer, "ripples");
            currentSource = AccessTools.Field(waterLayer, "flow");
            waterPalette = AccessTools.Field(waterLayer, "Bands")?.GetValue(null) as Color[];
            waterDepth = AccessTools.Method(waterLayer, "DepthOf")?.CreateDelegate<Func<TerrainDef, int>>();
            waveCell = AccessTools.Method(waterLayer, "AddWaveQuad")?.CreateDelegate<Action<List<Vector3>, List<Vector2>, List<int>, IntVec3, float, Vector3, Vector3, float>>();
            if (waterPalette == null || waterPalette.Length < 2 || waterDepth == null || waveCell == null) return;
            MethodInfo moving = waterLayer != null ? AccessTools.Method(waterLayer, "IsMoving", new[] { typeof(TerrainDef) }) : null;
            isMovingWater = moving != null && moving.IsStatic && moving.ReturnType == typeof(bool)
                ? (Func<TerrainDef, bool>)Delegate.CreateDelegate(typeof(Func<TerrainDef, bool>), moving) : null;
            MethodInfo own = modelT != null ? AccessTools.Method(modelT, "OwnColour", new[] { typeof(int) }) : null;
            if (own != null && !own.IsStatic && own.ReturnType == typeof(bool))
            {
                var model = Expression.Parameter(typeof(object));
                var index = Expression.Parameter(typeof(int));
                modelOwnColour = Expression.Lambda<Func<object, int, bool>>(Expression.Call(Expression.Convert(model, modelT), own, index), model, index).Compile();
            }
            viewReady = CompileStaticMember<bool>(view3D, "Ready");
            viewActive = CompileStaticMember<bool>(view3D, "Active") ?? (() => false);
            perspective = CompileStaticMember<bool>(view3D, "Perspective") ?? (() => false);
            squash = CompileStaticMember<float>(view3D, "Squash");
            wallHeight = CompileStaticMember<float>(view3D, "WallHeight");
            fogLid = CompileStaticMember<bool>(view3D, "FogLid") ?? (() => true);
            lightingMatrix = CompileStaticMember<Matrix4x4>(view3D, "LightingMatrix") ?? (() => Matrix4x4.identity);
            MethodInfo svr = AccessTools.Method(view3D, "ShownViewRect", Type.EmptyTypes);
            shownViewRect = svr != null ? (Func<CellRect>)Delegate.CreateDelegate(typeof(Func<CellRect>), svr) : (() => Find.CameraDriver.CurrentViewRect);

            MemberInfo setMember = (MemberInfo)AccessTools.Property(mod, "Settings") ?? AccessTools.Field(mod, "Settings");
            Type stType = setMember is PropertyInfo sp ? sp.PropertyType : (setMember is FieldInfo sf ? sf.FieldType : null);
            walls3D = CompileSetting(setMember, stType, "walls3D", true);
            texturedWalls = CompileSetting(setMember, stType, "texturedWalls", true);
            ruggedRock = CompileSetting(setMember, stType, "ruggedRock", true);
            trees3D = CompileSetting(setMember, stType, "trees3D", true);
            models3D = CompileSetting(setMember, stType, "models3D", true);
            uprightPlants = CompileSetting(setMember, stType, "uprightPlants", true);
            plantCardSize = CompileSetting(setMember, stType, "plantCardSize", 1f);
            waterStyle = CompileSetting(setMember, stType, "waterStyle", true);
            effects3D = CompileSetting(setMember, stType, "effects3D", true);
            outlines = CompileSetting(setMember, stType, "outlines", true);
            texturedModels = CompileSetting(setMember, stType, "texturedModels", true);
            lightingFix = CompileSetting(setMember, stType, "lightingFix", true);
            skyEnabled = CompileSetting(setMember, stType, "sky", true);
            distanceFog = CompileSetting(setMember, stType, "distanceFog", true);

            sunShadowsReplaceGround = sss != null ? (CompileStaticMember<bool>(sss, "ReplacesGround") ?? (() => false)) : (() => false);
            MethodInfo openSkyM = sky != null ? AccessTools.Method(sky, "OpenSky", new[] { typeof(Map) }) : null;
            openSky = openSkyM != null ? (Func<Map, bool>)Delegate.CreateDelegate(typeof(Func<Map, bool>), openSkyM) : (_ => true);
            MethodInfo isSpaceM = spaceEdges != null ? AccessTools.Method(spaceEdges, "IsSpaceMap", new[] { typeof(Map) }) : null;
            isSpaceMap = isSpaceM != null ? (Func<Map, bool>)Delegate.CreateDelegate(typeof(Func<Map, bool>), isSpaceM) : (_ => false);
            cullEnabled = cull != null ? (CompileStaticMember<bool>(cull, "Enabled") ?? (() => false)) : (() => false);
            MethodInfo boxVisM = cull != null ? AccessTools.Method(cull, "BoxVisible", new[] { typeof(Vector3), typeof(Vector3) }) : null;
            boxVisible = boxVisM != null ? (Func<Vector3, Vector3, bool>)Delegate.CreateDelegate(typeof(Func<Vector3, Vector3, bool>), boxVisM) : ((_, __) => true);

            MethodInfo ovM = isoGlow != null ? AccessTools.Method(isoGlow, "OverlayFor", new[] { typeof(Material) }) : null;
            overlayFor = ovM != null ? (Func<Material, Material>)Delegate.CreateDelegate(typeof(Func<Material, Material>), ovM) : (m => m);
            MethodInfo cardM = cards != null ? AccessTools.Method(cards, "For", new[] { typeof(Material) }) : null;
            cardFor = cardM != null ? (Func<Material, Material>)Delegate.CreateDelegate(typeof(Func<Material, Material>), cardM) : (_ => null);
            MethodInfo shM = AccessTools.Method(r3dMat, "ShaderOf", new[] { typeof(string) });
            shaderOf = shM != null ? (Func<string, Shader>)Delegate.CreateDelegate(typeof(Func<string, Shader>), shM) : null;
            MethodInfo texM = r3dTex != null ? AccessTools.Method(r3dTex, "Get", new[] { typeof(string) }) : null;
            getTex = texM != null ? (Func<string, Texture2D>)Delegate.CreateDelegate(typeof(Func<string, Texture2D>), texM) : (_ => null);
            waterOverlay = CompileStaticMember<Material>(r3dMat, "WaterOverlay") ?? (() => null);
            MethodInfo topM = isoCellMap != null ? AccessTools.Method(isoCellMap, "TopOf", new[] { typeof(Map), typeof(IntVec3) }) : null;
            topOf = topM != null ? (Func<Map, IntVec3, float>)Delegate.CreateDelegate(typeof(Func<Map, IntVec3, float>), topM) : ((_, __) => 0f);

            if (modelLib != null && modelEntry != null && modelT != null && modelMat != null && modelDef != null)
            {
                modelTryGet = AccessTools.Method(modelLib, "TryGet", new[] { typeof(ThingDef), modelEntry.MakeByRefType() });
                meDef = AccessTools.Field(modelEntry, "def");
                meVariants = AccessTools.Field(modelEntry, "variants");
                meImmature = AccessTools.Field(modelEntry, "immature");
                meFit = AccessTools.Method(modelEntry, "Fit", new[] { typeof(ThingDef) });
                meYaw = AccessTools.Method(modelEntry, "Yaw", new[] { typeof(Rot4) });
                meSwapped = AccessTools.Method(modelEntry, "Swapped", new[] { typeof(ThingDef) });

                mdScale = AccessTools.Field(modelDef, "scale");
                mdScaleJitter = AccessTools.Field(modelDef, "scaleJitter");
                mdRandomRotation = AccessTools.Field(modelDef, "randomRotation");
                mdGrowthScale = AccessTools.Field(modelDef, "growthScale");
                mdScatter = AccessTools.Field(modelDef, "scatter");
                mdOffset = AccessTools.Field(modelDef, "offset");
                mdOutline = AccessTools.Field(modelDef, "outline");
                mdFlat = AccessTools.Field(modelDef, "flat");
                mdLayFlat = AccessTools.Field(modelDef, "layFlat");

                mPositions = AccessTools.Field(modelT, "positions");
                mNormals = AccessTools.Field(modelT, "normals");
                mColors = AccessTools.Field(modelT, "colors");
                mTinted = AccessTools.Field(modelT, "tinted");
                mUvs = AccessTools.Field(modelT, "uvs");
                mMaterial = AccessTools.Field(modelT, "material");
                mMaterials = AccessTools.Field(modelT, "materials");
                mHull = AccessTools.Field(modelT, "hull");
                mNoOutline = AccessTools.Field(modelT, "noOutline");
                mMaxY = AccessTools.Field(modelT, "maxY");

                mmTexture = AccessTools.Field(modelMat, "texture");
                mmColor = AccessTools.Field(modelMat, "color");
                mmLeaf = AccessTools.Field(modelMat, "leaf");
                mmTwig = AccessTools.Field(modelMat, "twig");
                mmFire = AccessTools.Field(modelMat, "fire");
                mmGlow = AccessTools.Field(modelMat, "glow");
                mmSheet = AccessTools.Field(modelMat, "sheet");
                mmRuntimeTex = AccessTools.Field(modelMat, "runtimeTexture");
            }

            PatchEdgeLayer(edgeLayer);
        }

        private static void PatchEdgeLayer(Type edgeLayer)
        {
            if (edgePatched || edgeLayer == null) return;
            MethodInfo visGetter = AccessTools.PropertyGetter(edgeLayer, "Visible");
            FieldInfo secField = AccessTools.Field(typeof(SectionLayer), "section");
            FieldInfo mapField = AccessTools.Field(typeof(Section), "map");
            if (visGetter == null || secField == null || mapField == null) return;

            ParameterExpression pLayer = Expression.Parameter(typeof(SectionLayer));
            MemberExpression sec = Expression.Field(pLayer, secField);
            Expression mapExpr = Expression.Condition(
                Expression.NotEqual(sec, Expression.Constant(null, typeof(Section))),
                Expression.Field(sec, mapField),
                Expression.Constant(null, typeof(Map)));
            sectionLayerMap = Expression.Lambda<Func<SectionLayer, Map>>(mapExpr, pLayer).Compile();

            Integrations.Hooks("isorim").Patch(visGetter,
                postfix: new HarmonyMethod(typeof(IsoRimBinding), nameof(EdgeVisiblePostfix)));
            edgePatched = true;
        }

        public static void EdgeVisiblePostfix(SectionLayer __instance, ref bool __result)
        {
            if (!__result || sectionLayerMap == null) return;
            Map map = sectionLayerMap(__instance);
            if (map != null && Patch_DrawClippers.HandlesMapEdge(map))
                __result = false;
        }

        public CachedModelEntry GetModelEntry(ThingDef def)
        {
            if (def == null || modelTryGet == null) return null;
            if (modelCache.TryGetValue(def, out CachedModelEntry cached)) return cached;
            cached = ReadModelEntry(def);
            modelCache[def] = cached;
            return cached;
        }

        private CachedModelEntry ReadModelEntry(ThingDef def)
        {
            try
            {
                object[] args = { def, null };
                if (!(bool)modelTryGet.Invoke(null, args) || args[1] == null) return null;
                object entry = args[1];
                object mdef = meDef?.GetValue(entry);
                if (mdef == null) return null;
                if (mdFlat != null && (bool)mdFlat.GetValue(mdef)) return null;
                if (mdLayFlat != null && (bool)mdLayFlat.GetValue(mdef)) return null;

                Array rawVars = meVariants?.GetValue(entry) as Array;
                if (rawVars == null || rawVars.Length == 0) return null;
                CachedModel[] variants = UnpackModels(rawVars);
                if (variants == null || variants.Length == 0) return null;

                Array rawImm = meImmature?.GetValue(entry) as Array;
                CachedModel[] immature = rawImm != null && rawImm.Length > 0 ? UnpackModels(rawImm) : null;

                Vector3 fit = meFit != null ? (Vector3)meFit.Invoke(entry, new object[] { def }) : Vector3.one;
                float yaw = meYaw != null ? (float)meYaw.Invoke(entry, new object[] { Rot4.North }) : 0f;
                if (meSwapped != null && (bool)meSwapped.Invoke(entry, new object[] { def })) yaw += 90f;

                return new CachedModelEntry
                {
                    variants = variants,
                    immature = immature,
                    scale = mdScale != null ? (float)mdScale.GetValue(mdef) : 1f,
                    scaleJitter = mdScaleJitter != null ? (float)mdScaleJitter.GetValue(mdef) : 0f,
                    randomRotation = mdRandomRotation != null && (bool)mdRandomRotation.GetValue(mdef),
                    growthScale = mdGrowthScale != null && (bool)mdGrowthScale.GetValue(mdef),
                    scatter = mdScatter != null ? (float)mdScatter.GetValue(mdef) : 0f,
                    offset = mdOffset != null ? (Vector3)mdOffset.GetValue(mdef) : Vector3.zero,
                    outline = mdOutline != null ? (float)mdOutline.GetValue(mdef) : 1f,
                    fit = fit,
                    baseYaw = yaw,
                };
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce($"Could not read the IsoRim model for {def.defName}.", e);
                return null;
            }
        }

        private CachedModel[] UnpackModels(Array raw)
        {
            var list = new List<CachedModel>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                object m = raw.GetValue(i);
                if (m == null) continue;
                var pos = mPositions?.GetValue(m) as Vector3[];
                var col = mColors?.GetValue(m) as Color[];
                if (pos == null || pos.Length < 3 || col == null) continue;
                Array rawMats = mMaterials?.GetValue(m) as Array;
                CachedMat[] mats = null;
                if (rawMats != null && rawMats.Length > 0)
                {
                    mats = new CachedMat[rawMats.Length];
                    for (int k = 0; k < rawMats.Length; k++)
                    {
                        object mm = rawMats.GetValue(k);
                        if (mm == null) continue;
                        mats[k] = new CachedMat
                        {
                            texture = mmTexture?.GetValue(mm) as string,
                            runtimeTexture = mmRuntimeTex?.GetValue(mm) as Texture2D,
                            color = mmColor != null ? (Color)mmColor.GetValue(mm) : Color.white,
                            leaf = mmLeaf != null && (bool)mmLeaf.GetValue(mm),
                            twig = mmTwig != null && (bool)mmTwig.GetValue(mm),
                            fire = mmFire != null && (bool)mmFire.GetValue(mm),
                            glow = mmGlow != null && (bool)mmGlow.GetValue(mm),
                            sheet = mmSheet != null && (bool)mmSheet.GetValue(mm),
                        };
                    }
                }
                var ownFaces = new bool[pos.Length];
                for (int vertex = 0; vertex + 2 < pos.Length; vertex += 3) ownFaces[vertex] = modelOwnColour(m, vertex);
                list.Add(new CachedModel
                {
                    positions = pos,
                    normals = mNormals?.GetValue(m) as Vector3[],
                    colors = col,
                    tinted = mTinted?.GetValue(m) as bool[],
                    uvs = mUvs?.GetValue(m) as Vector2[],
                    material = mMaterial?.GetValue(m) as int[],
                    materials = mats,
                    hull = mHull?.GetValue(m) as Vector3[],
                    noOutline = mNoOutline?.GetValue(m) as bool[],
                    ownFaces = ownFaces,
                    maxY = mMaxY != null ? (float)mMaxY.GetValue(m) : 1f,
                });
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        private static Func<T> CompileStaticMember<T>(Type t, string name)
        {
            if (t == null) return null;
            PropertyInfo p = AccessTools.Property(t, name);
            if (p != null && p.PropertyType == typeof(T) && p.GetGetMethod(true)?.IsStatic == true)
                return Expression.Lambda<Func<T>>(Expression.Property(null, p)).Compile();
            FieldInfo f = AccessTools.Field(t, name);
            if (f != null && f.FieldType == typeof(T) && f.IsStatic)
                return Expression.Lambda<Func<T>>(Expression.Field(null, f)).Compile();
            return null;
        }

        private static Func<T> CompileSetting<T>(MemberInfo setMember, Type stType, string fieldName, T fallback)
        {
            if (setMember == null || stType == null) return () => fallback;
            FieldInfo f = AccessTools.Field(stType, fieldName);
            if (f == null || f.FieldType != typeof(T)) return () => fallback;
            Expression s = Expression.MakeMemberAccess(null, setMember);
            Expression nn = Expression.NotEqual(s, Expression.Constant(null, stType));
            return Expression.Lambda<Func<T>>(Expression.Condition(nn, Expression.Field(s, f), Expression.Constant(fallback))).Compile();
        }
    }

    public sealed class CachedMat
    {
        public string texture;
        public Texture2D runtimeTexture;
        public Color color;
        public bool leaf, twig, fire, glow, sheet;
    }

    public sealed class CachedModel
    {
        public Vector3[] positions, normals, hull;
        public Color[] colors;
        public bool[] tinted, noOutline, ownFaces;
        public Vector2[] uvs;
        public int[] material;
        public CachedMat[] materials;
        public float maxY;

        public bool OwnColour(int i) => ownFaces != null && i >= 0 && i < ownFaces.Length && ownFaces[i];
    }

    public sealed class CachedModelEntry
    {
        public CachedModel[] variants, immature;
        public float scale, scaleJitter, scatter, outline, baseYaw;
        public bool randomRotation, growthScale;
        public Vector3 offset, fit;
    }

    public sealed class IsoRimCompat : IDisposable
    {
        public const float Near3DRadius = 24f;
        private const float OutlineMaxDist = 28f;
        private const float TopShade = 0.88f;
        private const float SlopeLight = 0.14f;
        private const float OutlineWidth = 0.045f;
        private const float Gap = 0.008f;
        private const float OutlineShade = 0.25f;
        private const float TextureLift = 1.08f;
        private const float FaceLift = 0.004f;
        private const float FogAbove = 0.012f;
        private const int WaterReach = 3;

        private static readonly int LightModeId = Shader.PropertyToID("_LightMode");
        private static readonly int GlowModeId = Shader.PropertyToID("_GlowMode");
        private static readonly int ColorTwoId = Shader.PropertyToID("_IsoColorTwo");
        private static readonly Color32 White = new Color32(255, 255, 255, 255);
        private static readonly Color OwnBase = new Color(TextureLift, TextureLift, TextureLift, 1f);



        private readonly IsoRimBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private readonly ExteriorChunk[] chunks;
        private readonly float shiftZ;

        private bool lastReady;
        private int lastThingsSig = int.MinValue;
        private int lastFogSig = int.MinValue;
        private bool lastWaterOn;

        public bool Ready { get; private set; }
        public bool Perspective { get; private set; }
        public float Squash { get; private set; } = 0.003f;
        public float WallHeight { get; private set; } = 1.2f;
        public bool Walls3D { get; private set; }
        public bool RuggedRock { get; private set; }
        public bool TexturedWalls { get; private set; }
        public bool Trees3D { get; private set; }
        public bool Models3D { get; private set; }
        public bool UprightPlants { get; private set; }
        public float PlantCardSize { get; private set; } = 1f;
        public bool WaterStyle { get; private set; }
        public bool Effects3D { get; private set; }
        public bool Outlines { get; private set; }
        public bool TexturedModels { get; private set; }
        public bool LightingFix { get; private set; }
        public bool FogLid { get; private set; }
        public bool SunShadowsReplaceGround { get; private set; }
        public bool CullEnabled { get; private set; }
        public Matrix4x4 LightingMatrix { get; private set; } = Matrix4x4.identity;
        public bool SuppressHazeAndClouds { get; private set; }
        public bool NeedDepthPlane { get; private set; }

        public bool Active3DRocks => Ready && Walls3D;
        public bool ActiveFogLid => Ready && FogLid;
        public bool ActiveWater => Ready && WaterStyle && Integrations.RealisticWater == null;

        private Material solidMat, litModelMat, litWallMat, outlineMat, depthPlaneMat;
        private Material ripplesMat, flowMat;
        private bool matsInit;
        private readonly Dictionary<long, Material> texMats = new Dictionary<long, Material>();
        private readonly Dictionary<ThingDef, Material> rockCapMats = new Dictionary<ThingDef, Material>();
        private readonly List<Material> ownedMats = new List<Material>();
        private readonly Dictionary<Material, Material> exteriorCardMats = new Dictionary<Material, Material>();

        private Mesh depthPlaneMesh;

        private sealed class WaterChunk
        {
            public Mesh baseMesh, rippleMesh, flowMesh;
            public bool built, hasWater;
            public int iceSig;
            public float bMinX, bMinZ, bMaxX, bMaxZ;
        }
        private WaterChunk[] waterChunks;
        private int[] wDist, wDeep, waterNodes;
        private int wBufCap;
        private readonly List<Vector3> wVerts = new List<Vector3>(), wRVerts = new List<Vector3>(), wFVerts = new List<Vector3>();
        private readonly List<Color32> wCols = new List<Color32>();
        private readonly List<Vector2> wRUvs = new List<Vector2>(), wFUvs = new List<Vector2>();
        private readonly List<int> wTris = new List<int>(), wRTris = new List<int>(), wFTris = new List<int>();

        private readonly Vector3[] rockGround = new Vector3[4], rockMid = new Vector3[4], rockTop = new Vector3[4];
        private readonly Dictionary<Material, LayerSubMesh> matSlotCache = new Dictionary<Material, LayerSubMesh>();
        private CachedModelEntry[] defModels;
        private bool[] defModelsChecked;

        public IsoRimCompat(IsoRimBinding binding, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            b = binding;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            this.chunks = chunks;
            this.shiftZ = shiftZ;
            defModels = new CachedModelEntry[snap.thingDefs.Length];
            defModelsChecked = new bool[snap.thingDefs.Length];
            RefreshFrameState();
            lastReady = Ready;
            lastThingsSig = ComputeThingsSig();
            lastFogSig = ComputeFogSig();
            lastWaterOn = ActiveWater;
        }

        private void RefreshFrameState()
        {
            bool r = b.viewReady();
            Ready = r;
            if (!r)
            {
                Perspective = false;
                SuppressHazeAndClouds = false;
                NeedDepthPlane = false;
                SunShadowsReplaceGround = false;
                CullEnabled = false;
                return;
            }
            Perspective = b.perspective();
            Squash = Mathf.Clamp(b.squash(), 0.001f, 0.01f);
            WallHeight = Mathf.Clamp(b.wallHeight(), 0.5f, 4f);
            Walls3D = b.walls3D();
            TexturedWalls = b.texturedWalls();
            RuggedRock = b.ruggedRock();
            Trees3D = b.trees3D();
            Models3D = b.models3D();
            UprightPlants = b.uprightPlants();
            PlantCardSize = Mathf.Clamp(b.plantCardSize(), 0.3f, 1.5f);
            WaterStyle = b.waterStyle();
            Effects3D = b.effects3D();
            Outlines = b.outlines();
            TexturedModels = b.texturedModels();
            LightingFix = b.lightingFix();
            FogLid = b.fogLid();
            SunShadowsReplaceGround = b.sunShadowsReplaceGround();
            CullEnabled = b.cullEnabled();
            LightingMatrix = b.lightingMatrix();

            bool open = Perspective && b.openSky(map) && !b.isSpaceMap(map);
            NeedDepthPlane = open && (b.skyEnabled() || b.distanceFog());
            SuppressHazeAndClouds = NeedDepthPlane;
        }

        private int ComputeThingsSig()
        {
            if (!Ready) return 0;
            unchecked
            {
                int h = 17;
                h = h * 31 + Mathf.RoundToInt(Squash * 10000f);
                h = h * 31 + Mathf.RoundToInt(WallHeight * 100f);
                h = h * 31 + (Walls3D ? 1 : 0);
                h = h * 31 + (TexturedWalls ? 1 : 0);
                h = h * 31 + (RuggedRock ? 1 : 0);
                h = h * 31 + (Trees3D ? 1 : 0);
                h = h * 31 + (Models3D ? 1 : 0);
                h = h * 31 + (UprightPlants ? 1 : 0);
                h = h * 31 + Mathf.RoundToInt(PlantCardSize * 100f);
                h = h * 31 + (Outlines ? 1 : 0);
                h = h * 31 + (TexturedModels ? 1 : 0);
                h = h * 31 + (int)BorderMod.Settings.isoRimTrees;
                return h;
            }
        }

        private int ComputeFogSig()
        {
            if (!Ready || !FogLid) return 0;
            unchecked { return 73 + Mathf.RoundToInt(Squash * 10000f) * 31 + Mathf.RoundToInt(WallHeight * 100f); }
        }

        public void SyncFrame()
        {
            RefreshFrameState();
            int tSig = ComputeThingsSig();
            int fSig = ComputeFogSig();
            bool wOn = ActiveWater;

            if (Ready != lastReady || tSig != lastThingsSig)
            {
                bool fogChanged = fSig != lastFogSig;
                lastReady = Ready;
                lastThingsSig = tSig;
                lastFogSig = fSig;
                for (int i = 0; i < chunks.Length; i++)
                {
                    ExteriorChunk c = chunks[i];
                    if (!c.built) continue;
                    c.fixedThingsDirty = true;
                    c.thingsDirty = true;
                    c.thingsBuiltAt = -100f;
                    if (fogChanged) c.groundDirty = true;
                }
            }
            else if (fSig != lastFogSig)
            {
                lastFogSig = fSig;
                for (int i = 0; i < chunks.Length; i++)
                    if (chunks[i].built) chunks[i].groundDirty = true;
            }

            if (wOn != lastWaterOn)
            {
                lastWaterOn = wOn;
                if (!wOn) DisposeWaterChunks();
            }
        }

        public bool ChunkVisible(ExteriorChunk c)
        {
            if (!Ready || !CullEnabled) return true;
            float topY = Mathf.Max(WallHeight + 1f, 6f) / Squash;
            var min = new Vector3(c.bMinX, -2f, c.bMinZ + shiftZ);
            var max = new Vector3(c.bMaxX, topY, c.bMaxZ + shiftZ);
            return b.boxVisible(min, max);
        }

        public Material OverlayMaterial(Material gameMat) => Ready && LightingFix ? b.overlayFor(gameMat) : gameMat;

        public bool IsIsoRimSolidMaterial(Material m) => m != null && (m == solidMat || m == litModelMat || m == litWallMat || m == outlineMat || ownedMats.Contains(m));


        private void EnsureMaterials()
        {
            if (matsInit) return;
            matsInit = true;
            Shader sSolid = b.shaderOf("IsoRimSolid");
            Shader sOutline = b.shaderOf("IsoRimOutline");
            Shader sDepth = b.shaderOf("IsoRimDepthPlane");

            if (sSolid != null)
            {
                solidMat = TrackMat(new Material(sSolid) { name = "BTB_IsoRim_Solid" });
                solidMat.SetFloat(LightModeId, 0f);
                solidMat.SetFloat(GlowModeId, 0f);

                litModelMat = TrackMat(new Material(sSolid) { name = "BTB_IsoRim_LitModel" });
                litModelMat.SetFloat(LightModeId, 1f);
                litModelMat.SetFloat(GlowModeId, 0f);

                litWallMat = TrackMat(new Material(sSolid) { name = "BTB_IsoRim_LitWall" });
                litWallMat.SetFloat(LightModeId, 2f);
                litWallMat.SetFloat(GlowModeId, 0f);
            }
            if (sOutline != null)
            {
                outlineMat = TrackMat(new Material(sOutline) { name = "BTB_IsoRim_Outline" });
                outlineMat.SetFloat(LightModeId, 0f);
                outlineMat.SetFloat(GlowModeId, 0f);
            }
            if (sDepth != null)
            {
                depthPlaneMat = TrackMat(new Material(sDepth) { name = "BTB_IsoRim_DepthPlane", renderQueue = 3180 });
            }
            if (b.rippleSource != null && b.currentSource != null)
            {
                b.loadWaves?.Invoke();
                ripplesMat = b.rippleSource.GetValue(null) as Material;
                flowMat = b.currentSource.GetValue(null) as Material;
            }
        }

        private Material TrackMat(Material m)
        {
            if (m != null) ownedMats.Add(m);
            return m;
        }

        private Material GetTexturedMat(Texture2D tex, Color color, int lightMode, Color? colorTwo = null)
        {
            if (tex == null) return null;
            Color32 c1 = color;
            Color32 c2 = colorTwo ?? new Color32(0, 0, 0, 0);
            int has2 = colorTwo.HasValue ? 1 : 0;
            long key;
            unchecked
            {
                key = ((long)tex.GetInstanceID() * 397L) ^ ((c1.r << 16) | (c1.g << 8) | c1.b);
                key = (key * 31L) ^ (lightMode | (has2 << 3));
                if (has2 != 0) key = (key * 397L) ^ ((c2.r << 16) | (c2.g << 8) | c2.b);
            }
            if (texMats.TryGetValue(key, out Material m)) return m;
            Shader s = b.shaderOf("IsoRimSolidTex");
            if (s == null) return null;
            m = TrackMat(new Material(s) { name = "BTB_IsoRim_Tex_" + tex.name });
            m.mainTexture = tex;
            color.a = 1f;
            m.color = color;
            m.SetFloat(LightModeId, lightMode);
            m.SetFloat(GlowModeId, 0f);
            if (colorTwo.HasValue)
            {
                Color ct = colorTwo.Value;
                ct.a = 1f;
                m.SetColor(ColorTwoId, ct);
            }
            texMats[key] = m;
            return m;
        }

        private Material RockCapMaterial(ThingDef def)
        {
            if (rockCapMats.TryGetValue(def, out Material m)) return m;
            m = null;
            TerrainDef terrain = def?.building?.naturalTerrain;
            Material tm = terrain?.graphic?.MatSingle;
            Texture2D tex = tm?.mainTexture as Texture2D;
            if (tex != null)
            {
                Color c = tm.HasProperty("_Color") ? tm.color : Color.white;
                c = new Color(c.r * TopShade, c.g * TopShade, c.b * TopShade, 1f);
                m = GetTexturedMat(tex, c, 0);
            }
            rockCapMats[def] = m;
            return m;
        }

        private Material WallMaterial(string kindName, bool top, bool sloped, Color tint, Color? second = null)
        {
            string path = "IsoRim/Walls/" + kindName + (top ? "Top" : "Side");
            Texture2D tex = b.getTex(path);
            if (tex == null) return null;
            float shade = top ? TopShade : (sloped ? 1f + SlopeLight * 1.4f : 1f);
            Color c1 = new Color(tint.r * shade, tint.g * shade, tint.b * shade, 1f);
            Color? c2 = second.HasValue ? (Color?)new Color(second.Value.r * shade, second.Value.g * shade, second.Value.b * shade, 1f) : null;
            return GetTexturedMat(tex, c1, top ? 0 : 2, c2);
        }

        private Material CardMaterialFor(Material src)
        {
            if (src == null) return null;
            if (exteriorCardMats.TryGetValue(src, out Material card)) return card;
            card = b.cardFor(src);
            exteriorCardMats[src] = card;
            return card;
        }


        public int DrawDepthPlane(in Matrix4x4 m)
        {
            if (!NeedDepthPlane) return 0;
            EnsureMaterials();
            if (depthPlaneMat == null) return 0;
            if (depthPlaneMesh == null) depthPlaneMesh = BuildDepthPlaneMesh();
            Graphics.DrawMesh(depthPlaneMesh, m, depthPlaneMat, fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0);
            return 1;
        }

        private Mesh BuildDepthPlaneMesh()
        {
            float sx = snap.sizeX, sz = snap.sizeZ;
            float x0 = -snap.widthX, x1 = sx + snap.widthX;
            float z0 = -snap.widthZ + shiftZ, z1 = sz + snap.widthZ + shiftZ;
            float mZ0 = shiftZ, mZ1 = sz + shiftZ;
            var v = new List<Vector3>(16);
            var t = new List<int>(24);
            void Quad(float ax, float az, float bx, float bz)
            {
                int n = v.Count;
                v.Add(new Vector3(ax, 0f, az));
                v.Add(new Vector3(ax, 0f, bz));
                v.Add(new Vector3(bx, 0f, bz));
                v.Add(new Vector3(bx, 0f, az));
                t.Add(n); t.Add(n + 1); t.Add(n + 2);
                t.Add(n); t.Add(n + 2); t.Add(n + 3);
            }
            Quad(x0, z0, x1, mZ0);
            Quad(x0, mZ1, x1, z1);
            Quad(x0, mZ0, 0f, mZ1);
            Quad(sx, mZ0, x1, mZ1);
            var mesh = new Mesh { name = "BTB_IsoRim_DepthPlane" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            return mesh;
        }


        public float FogAltitude() => FogAltitudeFor(WallHeight);

        public float FogAltitudeFor(float top)
        {
            float baseAlt = AltitudeLayer.FogOfWar.AltitudeFor();
            if (!ActiveFogLid) return baseAlt;
            float y = baseAlt + (top + FogAbove) / Squash;
            return fr.banded ? Mathf.Max(baseAlt, y - BorderComponent.BandGroundY) : y;
        }

        public float MapCellTop(IntVec3 c) => b.topOf(map, c);

        private float HashUnit(int a, int z, int salt) => b.hashUnit(a, z, salt);

        private static Color32 Shaded(Color c, float factor) => new Color32(
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * factor * 255f), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * factor * 255f), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * factor * 255f), 0, 255),
            255);

        private Vector3 ToWorld(Vector3 cells)
        {
            float y = cells.y / Squash;
            if (fr.banded && cells.y > 0.01f) y = Mathf.Max(0f, y - BorderComponent.BandGroundY);
            return new Vector3(cells.x, y, cells.z);
        }

        private static Vector2 SideUV(Vector3 p, Vector3 right) =>
            new Vector2((p.x * right.x + p.z * right.z) * 0.5f, p.y / 1.5f);

        private static Vector2 CapUV(Vector3 p, bool hasTerrainCap) =>
            hasTerrainCap ? new Vector2(p.x / 6f, p.z / 6f) : new Vector2(p.x * 0.5f, p.z * 0.5f);

        private static class ExteriorRockCorner
        {
            private delegate void Corner(Map map, int x, int z, float height, out Vector3 mid, out Vector3 top);
            private static Corner installed;
            private static bool attempted, usable;
            private static readonly object sync = new object();
            [ThreadStatic] private static Func<int, int, bool> exteriorRock;
            [ThreadStatic] private static Map exteriorMap;
            [ThreadStatic] private static int exteriorOrigin;
            [ThreadStatic] private static int observed;

            private static bool ShapesRockPrefix(Map map, IntVec3 c, ref bool __result)
            {
                if (exteriorRock == null || map != exteriorMap) return true;
                observed++;
                __result = exteriorRock(c.x, c.z - exteriorOrigin);
                return false;
            }

            public static bool Ensure(Map map, int origin)
            {
                lock (sync)
                {
                    if (attempted) return usable;
                    attempted = true;
                    Func<int, int, bool> oldRock = exteriorRock;
                    Map oldMap = exteriorMap;
                    int oldOrigin = exteriorOrigin, oldObserved = observed;
                    try
                    {
                        Type wallBoxes = GenTypes.GetTypeInAnyAssembly("IsoRim.WallBoxes");
                        MethodInfo corner = AccessTools.Method(wallBoxes, "RockCorner", new[] { typeof(Map), typeof(int), typeof(int), typeof(float), typeof(Vector3).MakeByRefType(), typeof(Vector3).MakeByRefType() });
                        MethodInfo occupancy = AccessTools.Method(wallBoxes, "ShapesRock", new[] { typeof(Map), typeof(IntVec3), typeof(float) });
                        if (corner == null || occupancy == null) throw new MissingMethodException("IsoRim rock methods were not found");
                        installed = (Corner)Delegate.CreateDelegate(typeof(Corner), corner, false);
                        if (installed == null) throw new InvalidOperationException("IsoRim corner delegate could not bind");
                        new Harmony(BorderMod.HarmonyId + ".isorock").Patch(occupancy, prefix: new HarmonyMethod(typeof(ExteriorRockCorner), nameof(ShapesRockPrefix)));
                        exteriorMap = map; exteriorOrigin = origin; exteriorRock = (_, _) => false; observed = 0;
                        installed(map, 0, origin, 1f, out _, out _);
                        usable = observed == 4;
                        if (!usable) BtbLog.Warning("IsoRim rock occupancy bridge could not intercept the installed helper; using flat rocks.");
                    }
                    catch (Exception e) { BtbLog.Warning("IsoRim rock corner binding unavailable. Using flat rocks. " + e.Message); usable = false; }
                    finally { exteriorRock = oldRock; exteriorMap = oldMap; exteriorOrigin = oldOrigin; observed = oldObserved; }
                    return usable;
                }
            }

            public static void Compute(Map map, int origin, int x, int z, float height, Func<int, int, bool> rock, out Vector3 mid, out Vector3 top)
            {
                Func<int, int, bool> oldRock = exteriorRock;
                Map oldMap = exteriorMap;
                int oldOrigin = exteriorOrigin, oldObserved = observed;
                try
                {
                    exteriorRock = rock; exteriorMap = map; exteriorOrigin = origin;
                    installed(map, x, z + origin, height, out mid, out top);
                    mid.z -= origin; top.z -= origin;
                }
                finally { exteriorRock = oldRock; exteriorMap = oldMap; exteriorOrigin = oldOrigin; observed = oldObserved; }
            }
        }

        private void ComputeRockCorner(int cx, int cz, float height, Func<int, int, bool> isRock, out Vector3 mid, out Vector3 top)
        {
            ExteriorRockCorner.Compute(map, fr.originZ, cx, cz, height, isRock, out mid, out top);
        }

        public void PrintRocks3D(PrintLayer printer, ExteriorChunk c, Func<int, ThingDef> effectiveRock, Func<int, int, bool> isRock, Func<int, int, bool> isFogged, bool skipFog)
        {
            EnsureMaterials();
            if (solidMat == null || litWallMat == null) return;
            float height = WallHeight;
            bool rugged = RuggedRock && ExteriorRockCorner.Ensure(map, fr.originZ);
            bool textured = TexturedWalls;
            LayerSubMesh solid = printer.GetSubMesh(solidMat);
            LayerSubMesh litSide = printer.GetSubMesh(litWallMat);

            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int idx = snap.Index(x, z);
                    ThingDef def = effectiveRock(idx);
                    if (def == null) continue;
                    if (!skipFog && isFogged(x, z)) continue;

                    bool isOre = def.building != null && def.building.isResourceRock;
                    string kindName = isOre ? "RockOre" : "Rock";
                    Color tint = def.graphicData?.color ?? Color.gray;
                    Color? oreSecond = isOre && def.graphicData != null && def.graphicData.colorTwo != Color.white ? (Color?)def.graphicData.colorTwo : null;
                    var cap = !isOre && textured ? RockCapMaterial(def) : null;
                    PrintShell(printer, solid, litSide, x, z, height, kindName, tint, oreSecond, isRock, cap, rugged);
                }
            }
        }

        public void PrintRuins3D(PrintLayer printer, ExteriorChunk c, Func<int, ThingDef> effectiveRock, Func<int, int, bool> isWallOrRock)
        {
            EnsureMaterials();
            if (solidMat == null || litWallMat == null) return;
            float height = WallHeight;
            LayerSubMesh solid = printer.GetSubMesh(solidMat);
            LayerSubMesh litSide = printer.GetSubMesh(litWallMat);

            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int idx = snap.Index(x, z);
                    int k = snap.ruin[idx];
                    if (k == 0 || effectiveRock(idx) != null) continue;
                    ThingDef def = snap.ruinDefs[k - 1];
                    ThingDef stuff = snap.ruinStuff[k - 1];
                    if (def == null) continue;
                    Color tint = stuff != null ? def.GetColorForStuff(stuff) : (def.graphicData?.color ?? Color.gray);
                    string kindName = WallKindForStuff(stuff);
                    PrintShell(printer, solid, litSide, x, z, height, kindName, tint, null, isWallOrRock, null, false);
                }
            }
        }

        private static string WallKindForStuff(ThingDef stuff)
        {
            if (stuff?.stuffProps?.categories != null)
            {
                for (int i = 0; i < stuff.stuffProps.categories.Count; i++)
                {
                    string n = stuff.stuffProps.categories[i]?.defName;
                    if (n == "Stony") return "Bricks";
                    if (n == "Woody") return "Planks";
                    if (n == "Metallic") return "Metal";
                }
            }
            return "Bricks";
        }

        private void PrintShell(PrintLayer printer, LayerSubMesh body, LayerSubMesh walls,
            int x, int z, float height, string kind, Color paint, Color? accent,
            Func<int,int,bool> occupied, Material terrain, bool sculpted)
        {
            int edges = 0;
            for (int k = 0; k != 4; ++k)
            {
                var dir = b.FaceOut[k];
                if (!occupied(x + dir.x, z + dir.z)) edges |= 1 << k;
                int px = x + b.CornerX[k], pz = z + b.CornerZ[k];
                rockGround[k] = new Vector3(px, 0, pz);
                if (sculpted) ComputeRockCorner(px, pz, height, occupied, out rockMid[k], out rockTop[k]);
                else rockTop[k] = new Vector3(px, height, pz);
            }

            bool detailed = TexturedWalls;
            Material roof = terrain ?? (detailed ? WallMaterial(kind, true, false, paint, accent) : null);
            if (roof != null)
            {
                var top = printer.GetSubMesh(roof);
                bool natural = terrain != null;
                b.texturedQuad(top, ToWorld(rockTop[0]), ToWorld(rockTop[1]), ToWorld(rockTop[2]), ToWorld(rockTop[3]),
                    CapUV(rockTop[0], natural), CapUV(rockTop[1], natural),
                    CapUV(rockTop[2], natural), CapUV(rockTop[3], natural), White);
            }
            Vector3 Lid(int k)
            {
                var v = rockTop[k];
                if (roof != null) v.y -= .01f;
                return ToWorld(v);
            }
            b.quad(body, Lid(0), Lid(1), Lid(2), Lid(3), Shaded(paint, roof == null ? TopShade : .9f));
            if (edges == 0) return;

            var lower = detailed ? WallMaterial(kind, false, false, paint, accent) : null;
            var upper = detailed && sculpted ? WallMaterial(kind, false, true, paint, accent) : null;
            var ink = Shaded(paint, .22f);
            var rise = new Vector3(0, OutlineWidth * .7f, 0);
            var lift = new Vector3(0, .002f, 0);
            for (int edge = 0; edge < 4; ++edge)
            {
                if ((edges & (1 << edge)) == 0) continue;
                int start = b.FaceLeft[edge], end = b.FaceRightCorner[edge];
                var normal = b.FaceOut[edge].ToVector3();
                var axis = b.FaceRight[edge].ToVector3();
                var gap = normal * Gap;
                void Strip(Vector3[] floor, Vector3[] ceiling, Material tile, float light)
                {
                    Vector3 a = floor[start], d = floor[end], h = ceiling[start], k = ceiling[end];
                    if (tile != null)
                    {
                        b.texturedQuad(printer.GetSubMesh(tile), ToWorld(a), ToWorld(h), ToWorld(k), ToWorld(d),
                            SideUV(a, axis), SideUV(h, axis), SideUV(k, axis), SideUV(d, axis), White);
                        a -= gap; h -= gap; k -= gap; d -= gap;
                    }
                    b.quad(walls, ToWorld(a), ToWorld(h), ToWorld(k), ToWorld(d), Shaded(paint, light));
                }
                Strip(rockGround, sculpted ? rockMid : rockTop, lower, .9f);
                if (sculpted) Strip(rockMid, rockTop, upper, .9f * (1 + 1.4f * SlopeLight));
                if (!Outlines) continue;
                var inset = normal * OutlineWidth;
                var left = rockTop[start];
                var right = rockTop[end];
                b.quad(body, ToWorld(left + lift), ToWorld(left - inset + lift),
                    ToWorld(right - inset + lift), ToWorld(right + lift), ink);
                left = rockGround[start] + gap;
                right = rockGround[end] + gap;
                b.quad(body, ToWorld(left), ToWorld(left + rise), ToWorld(right + rise), ToWorld(right), ink);
            }
        }


        private float DistOutsideMap(float x, float z)
        {
            float dx = x < 0f ? -x : (x > snap.sizeX ? x - snap.sizeX : 0f);
            float dz = z < 0f ? -z : (z > snap.sizeZ ? z - snap.sizeZ : 0f);
            return Mathf.Max(dx, dz);
        }

        private CachedModelEntry ModelForDef(int defIdx, ThingDef def)
        {
            if (defIdx >= defModelsChecked.Length) return b.GetModelEntry(def);
            if (!defModelsChecked[defIdx])
            {
                defModelsChecked[defIdx] = true;
                defModels[defIdx] = b.GetModelEntry(def);
            }
            return defModels[defIdx];
        }

        public bool TryPrintPlant3D(PrintLayer printer, Deco d, ThingDef def, bool harvestable, bool leaflessNow, bool snowy,
            Graphic g, Graphic sg, bool isRealtime, Vector3 trueCenter, Color32[] windColors, int[] posIdx)
        {
            if (!Ready) return false;
            PlantProperties pp = def.plant;
            bool isTree = pp != null && pp.IsTree;

            if (isTree && !isRealtime && Models3D && Trees3D)
            {
                IsoRimTreeStyle style = BorderMod.Settings.isoRimTrees;
                float dist = DistOutsideMap(d.x, d.z);
                bool want3D = style == IsoRimTreeStyle.Models3D || (style == IsoRimTreeStyle.Near3D && dist <= Near3DRadius);
                if (want3D)
                {
                    CachedModelEntry entry = ModelForDef(d.def, def);
                    if (entry != null && BakeModel(printer, entry, d, def, trueCenter, harvestable, leaflessNow, Color.white, dist))
                        return true;
                }
            }

            if (!UprightPlants) return false;

            if (isRealtime)
            {
                PrintRealtimePlantCard(printer, d, def, g, trueCenter, windColors);
                return true;
            }
            PrintPlantCards(printer, d, def, harvestable, snowy, g, sg, trueCenter, windColors, posIdx);
            return true;
        }

        public bool TryPrintStone3D(PrintLayer printer, Deco d, ThingDef def)
        {
            if (!Ready || !Models3D) return false;
            CachedModelEntry entry = ModelForDef(d.def, def);
            if (entry == null) return false;
            float dist = DistOutsideMap(d.x, d.z);
            var center = new Vector3(d.x, 0f, d.z);
            return BakeModel(printer, entry, d, def, center, true, false, d.color, dist);
        }

        private bool BakeModel(PrintLayer printer, CachedModelEntry entry, Deco d, ThingDef def, Vector3 center,
            bool harvestable, bool bare, Color tint, float distOutside)
        {
            EnsureMaterials();
            if (solidMat == null || litModelMat == null) return false;

            CachedModel[] pool = (!harvestable && entry.immature != null && entry.immature.Length > 0) ? entry.immature : entry.variants;
            if (pool == null || pool.Length == 0) return false;
            CachedModel m = pool[Math.Abs(d.variant) % pool.Length];
            int n = m.positions.Length;
            if (n < 3) return false;

            int id = d.seed;
            float scale = entry.scale;
            float yaw = entry.baseYaw;
            if (entry.randomRotation) yaw += HashUnit(id, 7, 1) * 360f;
            if (entry.scaleJitter > 0f) scale *= 1f + (HashUnit(id, 11, 2) * 2f - 1f) * entry.scaleJitter;
            if (entry.growthScale && def.plant != null)
                scale *= def.plant.visualSizeRange.LerpThroughRange(d.growth);

            Vector3 pos = new Vector3(center.x, 0f, center.z);
            if (entry.scatter > 0f)
            {
                pos.x += (HashUnit(id, 13, 3) - 0.5f) * entry.scatter;
                pos.z += (HashUnit(id, 17, 4) - 0.5f) * entry.scatter;
            }

            Vector3 fit = entry.fit * scale;
            Quaternion turn = Quaternion.AngleAxis(yaw, Vector3.up);
            Vector3 offset = entry.offset;
            float squash = Squash;

            LayerSubMesh plain = printer.GetSubMesh(litModelMat);
            LayerSubMesh glowSm = null;
            bool doOutline = Outlines && outlineMat != null && m.hull != null && entry.outline > 0f && distOutside <= OutlineMaxDist;
            LayerSubMesh outlineSm = doOutline ? printer.GetSubMesh(outlineMat) : null;
            float biggest = Mathf.Max(fit.x, Mathf.Max(fit.y, fit.z));
            float hullScale = entry.outline * Mathf.Min(1f, 1f / Mathf.Max(0.01f, biggest));

            Vector3 Project(Vector3 local)
            {
                var v = turn * (offset + Vector3.Scale(local, fit));
                v.y = v.y > 0 ? v.y / squash : 0;
                return pos + v;
            }

            static void Emit(LayerSubMesh dst, Vector3 point, Color32 rgba, Vector3 uv = default)
            {
                int index = dst.verts.Count;
                dst.colors.Add(rgba);
                dst.uvs.Add(uv);
                dst.verts.Add(point);
                dst.tris.Add(index);
            }

            matSlotCache.Clear();
            LayerSubMesh Skin(CachedMat slot, bool authored, int start)
            {
                if (!TexturedModels || m.uvs == null || slot == null) return null;
                var image = slot.runtimeTexture;
                if (image == null && slot.texture != null) image = b.getTex(slot.texture);
                if (image == null) return null;
                Color dye = m.tinted?[start] == true ? tint : Color.white;
                var paint = GetTexturedMat(image, authored ? OwnBase : slot.color * dye * TextureLift, slot.glow ? 0 : 1);
                if (paint == null) return null;
                if (!matSlotCache.TryGetValue(paint, out var output))
                    matSlotCache.Add(paint, output = printer.GetSubMesh(paint));
                return output;
            }

            for (int face = 0; face < n / 3; ++face)
            {
                int first = 3 * face;
                int slotIndex = first < (m.material?.Length ?? 0) ? m.material[first] : 0;
                var slot = (uint)slotIndex < (uint)(m.materials?.Length ?? 0) ? m.materials[slotIndex] : null;
                if (slot != null && (slot.fire || (bare ? slot.leaf : slot.twig))) continue;
                var body = plain;
                if (slot?.glow == true) body = glowSm ??= printer.GetSubMesh(solidMat);
                bool authored = slot != null && TexturedModels && m.uvs != null && m.OwnColour(first);
                var skin = Skin(slot, authored, first);
                var lift = skin == null ? Vector3.zero : FaceLift *
                    (first < (m.normals?.Length ?? 0) ? m.normals[first] : Vector3.up);
                int end = first + 3;
                for (int v = first; v != end; ++v)
                {
                    var local = m.positions[v];
                    var dye = m.colors[v];
                    if (m.tinted?[v] == true) dye *= tint;
                    var rgba = Shaded(dye, 1);
                    var shell = m.hull == null ? Vector3.zero : hullScale * m.hull[v];
                    Emit(body, Project(skin == null ? local : local - shell * 0.1f), rgba);
                    if (outlineSm != null && m.noOutline?[v] != true)
                        Emit(outlineSm, Project(local + shell), Shaded(dye, OutlineShade));
                    if (skin != null)
                    {
                        var uv = m.uvs[v];
                        Emit(skin, Project(local + lift), authored ? rgba : White, new Vector3(uv.x, uv.y, 0));
                    }
                }
            }
            return true;
        }

        private void EmitCardQuad(PrintLayer printer, Material srcMat, Vector3 center, Vector2 size, float footZ,
            bool flip, Vector2[] uvs, Color32[] colors, float cardScale, float fallSeed)
        {
            Material cardMat = CardMaterialFor(srcMat);
            if (cardMat == null)
            {
                Printer_Plane.PrintPlane(printer, center, size, srcMat, 0f, flip, uvs, colors, 0.1f, fallSeed);
                return;
            }
            LayerSubMesh sm = printer.GetSubMesh(cardMat);
            int start = sm.verts.Count;
            var hinge = new Vector3(center.x, center.y, footZ);
            float hx = size.x * 0.5f * cardScale;
            float hz = size.y * cardScale;
            sm.verts.Add(hinge);
            sm.verts.Add(hinge);
            sm.verts.Add(hinge);
            sm.verts.Add(hinge);
            sm.uvsChannelTwo.Add(new Vector3(-hx, 0f, 0f));
            sm.uvsChannelTwo.Add(new Vector3(-hx, 0f, hz));
            sm.uvsChannelTwo.Add(new Vector3(hx, 0f, hz));
            sm.uvsChannelTwo.Add(new Vector3(hx, 0f, 0f));
            if (uvs != null && uvs.Length >= 4)
            {
                if (!flip)
                {
                    sm.uvs.Add(new Vector3(uvs[0].x, uvs[0].y, fallSeed));
                    sm.uvs.Add(new Vector3(uvs[1].x, uvs[1].y, fallSeed));
                    sm.uvs.Add(new Vector3(uvs[2].x, uvs[2].y, fallSeed));
                    sm.uvs.Add(new Vector3(uvs[3].x, uvs[3].y, fallSeed));
                }
                else
                {
                    sm.uvs.Add(new Vector3(uvs[3].x, uvs[3].y, fallSeed));
                    sm.uvs.Add(new Vector3(uvs[2].x, uvs[2].y, fallSeed));
                    sm.uvs.Add(new Vector3(uvs[1].x, uvs[1].y, fallSeed));
                    sm.uvs.Add(new Vector3(uvs[0].x, uvs[0].y, fallSeed));
                }
            }
            else if (!flip)
            {
                sm.uvs.Add(new Vector3(0f, 0f, fallSeed));
                sm.uvs.Add(new Vector3(0f, 1f, fallSeed));
                sm.uvs.Add(new Vector3(1f, 1f, fallSeed));
                sm.uvs.Add(new Vector3(1f, 0f, fallSeed));
            }
            else
            {
                sm.uvs.Add(new Vector3(1f, 0f, fallSeed));
                sm.uvs.Add(new Vector3(1f, 1f, fallSeed));
                sm.uvs.Add(new Vector3(0f, 1f, fallSeed));
                sm.uvs.Add(new Vector3(0f, 0f, fallSeed));
            }
            for (int i = 0; i < 4; i++) sm.colors.Add(colors[i]);
            sm.tris.Add(start); sm.tris.Add(start + 1); sm.tris.Add(start + 2);
            sm.tris.Add(start); sm.tris.Add(start + 2); sm.tris.Add(start + 3);
        }

        private void PrintPlantCards(PrintLayer printer, Deco d, ThingDef def, bool harvestable, bool snowy,
            Graphic g, Graphic sg, Vector3 trueCenter, Color32[] windColors, int[] posIdx)
        {
            PlantProperties pp = def.plant;
            int cellX = Mathf.FloorToInt(d.x), cellZ = Mathf.FloorToInt(d.z);
            float cardScale = pp.IsTree ? 1f : PlantCardSize;
            float fallSeed = d.seed % 1024;
            Rand.PushState(d.seed * 7919 + cellX * 31 + cellZ);
            try
            {
                int meshes = Mathf.Max(1, Mathf.CeilToInt(d.growth * pp.maxMeshCount));
                float sizeF = pp.visualSizeRange.LerpThroughRange(d.growth);
                float size = def.graphicData.drawSize.x * sizeF;
                int side = pp.maxMeshCount switch { 4 => 2, 9 => 3, 16 => 4, 25 => 5, _ => 1 };
                int slots = side * side;
                for (int i = 0; i < slots; i++) posIdx[i] = i;
                for (int i = slots - 1; i > 0; i--)
                {
                    int j = Rand.Range(0, i + 1);
                    (posIdx[i], posIdx[j]) = (posIdx[j], posIdx[i]);
                }
                byte wind = (byte)Mathf.Min(255f * pp.topWindExposure, 255f);
                var sz = new Vector2(size, size);
                for (int m = 0; m < Mathf.Min(meshes, slots); m++)
                {
                    Vector3 pos;
                    float footZ;
                    if (pp.maxMeshCount == 1)
                    {
                        pos = trueCenter + Gen.RandomHorizontalVector(0.05f);
                        footZ = cellZ + 0.5f;
                    }
                    else
                    {
                        float step = 1f / side;
                        int pi = posIdx[m];
                        pos = new Vector3(cellX + 0.5f * step + (pi / side) * step, def.Altitude, cellZ + 0.5f * step + (pi % side) * step);
                        pos += Gen.RandomHorizontalVector(step * 0.3f);
                        footZ = pos.z;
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
                    for (int v = 0; v < 4; v++) windColors[v] = White;
                    windColors[1].a = windColors[2].a = wind;
                    windColors[0].a = windColors[3].a = 0;
                    EmitCardQuad(printer, mat, pos, sz, footZ, flip, uvs, windColors, cardScale, fallSeed);
                    if (snowMatPlant != null)
                    {
                        Graphic.TryGetTextureAtlasReplacementInfo(snowMatPlant, def.category.ToAtlasGroup(), flip, false, out snowMatPlant, out uvs, out _);
                        EmitCardQuad(printer, snowMatPlant, pos.WithYOffset(0.0003658537f), sz, footZ, flip, uvs, windColors, cardScale, fallSeed);
                    }
                }
            }
            finally { Rand.PopState(); }
        }

        private void PrintRealtimePlantCard(PrintLayer printer, Deco d, ThingDef def, Graphic g, Vector3 trueCenter, Color32[] windColors)
        {
            Graphic sub = g;
            if (g is Graphic_StackCount gsc) sub = gsc.SubGraphicForStackCount(1, def);
            else if (g is Graphic_Random gr)
            {
                if (gr.SubGraphicsCount == 0) return;
                sub = gr.SubGraphicAtIndex(d.variant % gr.SubGraphicsCount);
            }
            Vector3 pos = trueCenter + g.DrawOffset(Rot4.North);
            Material mat = sub.MatAt(Rot4.North);
            for (int v = 0; v < 4; v++) windColors[v] = new Color32(255, 255, 255, 0);
            Graphic.TryGetTextureAtlasReplacementInfo(mat, def.category.ToAtlasGroup(), false, false, out mat, out Vector2[] uvs, out _);
            EmitCardQuad(printer, mat, pos, sub.drawSize, trueCenter.z, false, uvs, windColors, 1f, d.seed % 1024);
        }


        private static bool IsIsoWater(TerrainDef def)
        {
            if (def == null) return false;
            string n = def.defName ?? "";
            if (n.IndexOf("Marsh", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return (def.tags != null && def.tags.Contains("Water")) || n.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool IsMovingWater(TerrainDef t) => b.isMovingWater(t);

        private TerrainDef DomainWaterAt(int x, int z, out bool isIce)
        {
            isIce = false;
            if (!snap.InDomain(x, z)) return null;
            if (snap.InMap(x, z))
            {
                TerrainDef t = map.terrainGrid.TerrainAt(fr.Cell(x, z));
                return IsIsoWater(t) ? t : null;
            }
            if (cov.IceAt(x, z)) { isIce = true; return null; }
            TerrainDef ext = snap.terrainDefs[snap.terrain[snap.Index(x, z)]];
            return IsIsoWater(ext) ? ext : null;
        }

        private bool DomainIsWater(int x, int z)
        {
            if (!snap.InDomain(x, z)) return true;
            return DomainWaterAt(x, z, out _) != null;
        }

        private byte[] shore;

        private void MeasureShore(int x0, int z0, int width, int height)
        {
            int stride = width + 2 * WaterReach, rows = height + 2 * WaterReach;
            int count = stride * rows;
            if (shore == null || shore.Length < count) shore = new byte[count];
            const int far = WaterReach + 1;
            for (int j = 0; j < rows; j++)
            {
                int z = z0 + j - WaterReach;
                int row = j * stride;
                int d = far;
                for (int u = 0; u < stride; u++)
                {
                    int x = x0 + u - WaterReach;
                    d = snap.InDomain(x, z) && DomainWaterAt(x, z, out _) == null ? 0 : Math.Min(d + 1, far);
                    shore[row + u] = (byte)d;
                }
                for (int k = row + stride - 2; k >= row; --k)
                    shore[k] = (byte)Math.Min(shore[k], shore[k + 1] + 1);
            }
            for (int i = 0; i < width * height; ++i)
            {
                if (wDist[i] == 0) continue;
                int k = (i / width + WaterReach) * stride + i % width + WaterReach;
                int d = shore[k];
                for (int r = 1; r < d; r++)
                {
                    int nearest = Math.Min(shore[k - r * stride], shore[k + r * stride]);
                    d = Math.Min(d, Math.Max(r, nearest));
                }
                wDist[i] = d;
            }
        }

        private void BuildWaterChunk(WaterChunk wc, ExteriorChunk c)
        {
            DestroyWaterChunk(wc);
            wc.built = true;
            wc.hasWater = false;
            wc.bMinX = c.minX; wc.bMinZ = c.minZ; wc.bMaxX = c.maxX + 1; wc.bMaxZ = c.maxZ + 1;

            int rx0 = c.minX - 2, rz0 = c.minZ - 2;
            int rw = (c.maxX - c.minX + 1) + 4, rh = (c.maxZ - c.minZ + 1) + 4;
            int need = rw * rh;
            if (wBufCap < need) { wDist = new int[need]; wDeep = new int[need]; waterNodes = new int[need]; wBufCap = need; }

            bool anyWater = false;
            int iceSig = 17;
            for (int j = 0; j < rh; j++)
            {
                int z = rz0 + j;
                for (int i = 0; i < rw; i++)
                {
                    int x = rx0 + i;
                    TerrainDef wt = DomainWaterAt(x, z, out bool ice);
                    if (ice) unchecked { iceSig = iceSig * 31 + x * 73 + z; }
                    int d = 0, dp = 0;
                    if (wt != null)
                    {
                        anyWater = true;
                        d = WaterReach + 1;
                        dp = b.waterDepth(wt);
                    }
                    wDist[j * rw + i] = d;
                    wDeep[j * rw + i] = dp;
                }
            }
            wc.iceSig = iceSig;
            if (!anyWater) return;
            MeasureShore(rx0, rz0, rw, rh);

            float y = AltitudeLayer.Terrain.AltitudeFor() + 0.012f;
            Array.Fill(waterNodes, -1, 0, need);
            float Score(int cell) => wDeep[cell] + wDist[cell] * (1f - 0.5f / WaterReach);
            int Node(int x, int z)
            {
                int cell = (z - rz0) * rw + x - rx0;
                if (waterNodes[cell] >= 0) return waterNodes[cell];
                float sw = Score(cell-rw-1) + Score(cell-rw);
                float nw = Score(cell-1) + Score(cell);
                var ramp = b.waterPalette;
                float shade = Mathf.Min((sw + nw) * 0.25f, ramp.Length - 1);
                int band = Mathf.Clamp((int)shade, 0, ramp.Length - 2);
                waterNodes[cell] = wVerts.Count;
                wVerts.Add(new Vector3(x, y, z + shiftZ));
                wCols.Add(Shaded(Color.Lerp(ramp[band], ramp[band+1], shade-band), 1));
                return waterNodes[cell];
            }
            void Face(int left, int peak, int right)
            {
                wTris.Add(left);
                wTris.Add(peak);
                wTris.Add(right);
            }

            void Bevel(int cx, int cz, int dx, int dz)
            {
                if (!DomainIsWater(cx+dx,cz) || !DomainIsWater(cx,cz+dz) ||
                    !DomainIsWater(cx+dx,cz+dz)) return;
                int root = Node(cx + (dx+1)/2, cz + (dz+1)/2);
                Vector3 v = wVerts[root];
                int start = wVerts.Count;
                const float radius = 0.375f;
                wVerts.Add(v - new Vector3(dx * radius, 0, 0));
                wVerts.Add(v - new Vector3(0, 0, dz * radius));
                wCols.Add(wCols[root]);
                wCols.Add(wCols[root]);
                if (dx == dz) Face(root, start+1, start);
                else Face(root, start, start+1);
            }

            wVerts.Clear(); wCols.Clear(); wTris.Clear();
            wRVerts.Clear(); wRUvs.Clear(); wRTris.Clear();
            wFVerts.Clear(); wFUvs.Clear(); wFTris.Clear();
            float yWaves = y + 0.004f;
            bool hasFlow = snap.Hydro && snap.flowX != null && snap.flowZ != null;

            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    TerrainDef wt = DomainWaterAt(x, z, out _);
                    if (wt == null)
                    {
                        Bevel(x,z,-1,-1);
                        Bevel(x,z,-1, 1);
                        Bevel(x,z, 1, 1);
                        Bevel(x,z, 1,-1);
                        continue;
                    }
                    int sw = Node(x,z), ne = Node(x+1,z+1);
                    Face(sw, Node(x,z+1), ne);
                    Face(ne, Node(x+1,z), sw);

                    if (IsMovingWater(wt))
                    {
                        float fx = 0f, fz = 1f;
                        if (hasFlow)
                        {
                            int si = snap.Index(x, z);
                            fx = snap.flowX[si]; fz = snap.flowZ[si];
                            if (fx * fx + fz * fz < 0.001f) { fx = 0f; fz = 1f; }
                        }
                        float angle = Mathf.Round(Mathf.Atan2(fx, fz) / (Mathf.PI / 8f)) * (Mathf.PI / 8f);
                        float ax = Mathf.Sin(angle), az = Mathf.Cos(angle);
                        float rx = az, rz = -ax;
                        AddWaveQuad(wFVerts, wFUvs, wFTris, x, z, yWaves, ax, az, rx, rz, 0.30f);
                    }
                    else
                    {
                        AddWaveQuad(wRVerts, wRUvs, wRTris, x, z, yWaves, 0f, 1f, 1f, 0f, 0.28f);
                    }
                }
            }

            if (wVerts.Count > 0)
            {
                wc.hasWater = true;
                wc.baseMesh = MakeWaterMesh("BTB_IsoRim_Water", wVerts, wCols, null, wTris);
                if (wRVerts.Count > 0) wc.rippleMesh = MakeWaterMesh("BTB_IsoRim_Ripples", wRVerts, null, wRUvs, wRTris);
                if (wFVerts.Count > 0) wc.flowMesh = MakeWaterMesh("BTB_IsoRim_Flow", wFVerts, null, wFUvs, wFTris);
            }
        }

        private void AddWaveQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris, int x, int z, float y,
            float alongX, float alongZ, float acrossX, float acrossZ, float scale)
        {
            int start = verts.Count;
            b.waveCell(verts, uvs, tris, new IntVec3(x, 0, z), y,
                new Vector3(alongX, 0, alongZ), new Vector3(acrossX, 0, acrossZ), scale);
            if (shiftZ != 0)
                for (int i = start; i < verts.Count; i++)
                    verts[i] += new Vector3(0, 0, shiftZ);
        }

        private static Mesh MakeWaterMesh(string name, List<Vector3> verts, List<Color32> cols, List<Vector2> uvs, List<int> tris)
        {
            var m = new Mesh { name = name };
            if (verts.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(verts);
            if (cols != null) m.SetColors(cols);
            if (uvs != null) m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        public void OnCoverageChanged()
        {
            if (waterChunks == null) return;
            for (int i = 0; i < waterChunks.Length; i++)
                if (waterChunks[i] != null) waterChunks[i].built = false;
        }

        public int DrawWater(in Matrix4x4 m, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            if (!ActiveWater) return 0;
            EnsureMaterials();
            Material baseMat = b.waterOverlay();
            if (baseMat == null) return 0;
            if (waterChunks == null)
            {
                waterChunks = new WaterChunk[chunks.Length];
                for (int i = 0; i < chunks.Length; i++) waterChunks[i] = new WaterChunk();
            }

            bool fx = Effects3D && (ripplesMat != null || flowMat != null);
            int draws = 0;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            bool rebuiltOne = false;
            for (int i = 0; i < chunks.Length; i++)
            {
                ExteriorChunk c = chunks[i];
                if (c.bMaxX < vMinX || c.bMinX > vMaxX || c.bMaxZ < vMinZ || c.bMinZ > vMaxZ) continue;
                if (!ChunkVisible(c)) continue;
                WaterChunk wc = waterChunks[i];
                if (!wc.built && !rebuiltOne)
                {
                    BuildWaterChunk(wc, c);
                    rebuiltOne = true;
                }
                if (!wc.hasWater) continue;
                if (wc.baseMesh != null) { Graphics.DrawMesh(wc.baseMesh, m, baseMat, drawLayer); draws++; }
                if (fx)
                {
                    if (wc.rippleMesh != null && ripplesMat != null) { Graphics.DrawMesh(wc.rippleMesh, m, ripplesMat, drawLayer); draws++; }
                    if (wc.flowMesh != null && flowMat != null) { Graphics.DrawMesh(wc.flowMesh, m, flowMat, drawLayer); draws++; }
                }
            }
            return draws;
        }

        private static void DestroyWaterChunk(WaterChunk wc)
        {
            if (wc.baseMesh != null) UnityEngine.Object.Destroy(wc.baseMesh);
            if (wc.rippleMesh != null) UnityEngine.Object.Destroy(wc.rippleMesh);
            if (wc.flowMesh != null) UnityEngine.Object.Destroy(wc.flowMesh);
            wc.baseMesh = wc.rippleMesh = wc.flowMesh = null;
            wc.hasWater = false;
        }

        private void DisposeWaterChunks()
        {
            if (waterChunks == null) return;
            for (int i = 0; i < waterChunks.Length; i++)
                if (waterChunks[i] != null) DestroyWaterChunk(waterChunks[i]);
            waterChunks = null;
        }

        public void Dispose()
        {
            DisposeWaterChunks();
            if (depthPlaneMesh != null) UnityEngine.Object.Destroy(depthPlaneMesh);
            depthPlaneMesh = null;
            for (int i = 0; i < ownedMats.Count; i++)
                if (ownedMats[i] != null) UnityEngine.Object.Destroy(ownedMats[i]);
            ownedMats.Clear();
            texMats.Clear();
            rockCapMats.Clear();
            exteriorCardMats.Clear();
            solidMat = litModelMat = litWallMat = outlineMat = depthPlaneMat = ripplesMat = flowMat = null;
        }
    }
}
