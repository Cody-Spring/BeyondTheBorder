using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace BeyondTheBorder
{
    public sealed class LivingWatersBinding
    {
        public readonly Action<Map> frameUpdate;
        public readonly Func<Map, object> waterFieldFor;
        public readonly Func<Map, object> waterFieldPeek;
        public readonly Func<Map, Vector2> windDirectionFor;
        public readonly Func<object, float> riverHalfWidth;
        public readonly Func<object, float> liveliness;
        public readonly Func<object, Vector2> meanFlow;
        public readonly Func<object, int, int, float> alongCorner;
        public readonly Func<object, int, int, float> awayFromSea;
        public readonly Func<bool> layerOff, floodsOff;
        public readonly Func<bool> setShores, setFlow, setRocks, setLakes, setPonds, setIce, setSprings, setToxic, setFloods;
        public readonly Func<float> setDuckweed;

        public readonly Func<TerrainDef, byte> classify;
        public readonly Func<TerrainDef, byte> flavorOf;
        public readonly Func<TerrainDef, bool> isFloodwater;
        public readonly Func<TerrainDef, bool> naturallyImpassable;
        public readonly Func<object, int, int, float> lakeExtentNear, caveNear, swampNear, iceCorner, marshCorner, marshReach, notFrozen;
        public readonly Func<object, int, int, bool> movingNear, stillNear, oursNear, marshNear;
        public readonly Func<object, int, int, byte> flavorNear;

        public readonly Func<object, Map> fieldMap;
        public readonly FieldInfo wfMap, wfSizeX, wfSizeZ, wfKind, wfSigned, wfDeep, wfAlong;
        public readonly PropertyInfo wfVersion;
        private static bool waterFieldPatched;

        private readonly FieldInfo fWet, fBody, fShallows, fSilt, fSparkle1, fSparkle2, fVeil;
        private readonly FieldInfo fWhite1, fWhite2, fCushion, fRock, fBoulder;
        private readonly FieldInfo fRipple1, fRipple2, fGust1, fGust2;
        private readonly FieldInfo fPondBody, fPondSheen, fPondWeed, fDuckweed, fMarshMud, fMarshBody, fMarshWeed;
        private readonly FieldInfo fSpringBody, fSpringCrust, fSpringRim, fSpringRimFar, fSteam1, fSteam2;
        private readonly FieldInfo fToxicEdge, fToxicCrust;
        private readonly FieldInfo fIceBody, fIceFlow, fIceCracksRiver, fIceCracks, fBubbles, fSnow, fIceRim;
        private readonly FieldInfo fLilies, fLeaflets, fSwampLog, fSwampTwig, fPondLeaf, fPondLeafAutumn;

        public Material Wet => fWet?.GetValue(null) as Material;
        public Material Body => fBody?.GetValue(null) as Material;
        public Material Shallows => fShallows?.GetValue(null) as Material;
        public Material Silt => fSilt?.GetValue(null) as Material;
        public Material SparkleOne => fSparkle1?.GetValue(null) as Material;
        public Material SparkleTwo => fSparkle2?.GetValue(null) as Material;
        public Material Veil => fVeil?.GetValue(null) as Material;
        public Material WhiteOne => fWhite1?.GetValue(null) as Material;
        public Material WhiteTwo => fWhite2?.GetValue(null) as Material;
        public Material Cushion => fCushion?.GetValue(null) as Material;
        public Material Rock => fRock?.GetValue(null) as Material;
        public Material Boulder => fBoulder?.GetValue(null) as Material;
        public Material RippleOne => fRipple1?.GetValue(null) as Material;
        public Material RippleTwo => fRipple2?.GetValue(null) as Material;
        public Material GustOne => fGust1?.GetValue(null) as Material;
        public Material GustTwo => fGust2?.GetValue(null) as Material;
        public Material PondBody => fPondBody?.GetValue(null) as Material;
        public Material PondSheen => fPondSheen?.GetValue(null) as Material;
        public Material PondWeed => fPondWeed?.GetValue(null) as Material;
        public Material Duckweed => fDuckweed?.GetValue(null) as Material;
        public Material MarshMud => fMarshMud?.GetValue(null) as Material;
        public Material MarshBody => fMarshBody?.GetValue(null) as Material;
        public Material MarshWeed => fMarshWeed?.GetValue(null) as Material;
        public Material SpringBody => fSpringBody?.GetValue(null) as Material;
        public Material SpringCrust => fSpringCrust?.GetValue(null) as Material;
        public Material SpringRim => fSpringRim?.GetValue(null) as Material;
        public Material SpringRimFar => fSpringRimFar?.GetValue(null) as Material;
        public Material SteamOne => fSteam1?.GetValue(null) as Material;
        public Material SteamTwo => fSteam2?.GetValue(null) as Material;
        public Material ToxicEdge => fToxicEdge?.GetValue(null) as Material;
        public Material ToxicCrust => fToxicCrust?.GetValue(null) as Material;
        public Material IceBody => fIceBody?.GetValue(null) as Material;
        public Material IceFlow => fIceFlow?.GetValue(null) as Material;
        public Material IceCracksRiver => fIceCracksRiver?.GetValue(null) as Material;
        public Material IceCracks => fIceCracks?.GetValue(null) as Material;
        public Material Bubbles => fBubbles?.GetValue(null) as Material;
        public Material Snow => fSnow?.GetValue(null) as Material;
        public Material IceRim => fIceRim?.GetValue(null) as Material;
        public Material Lilies => fLilies?.GetValue(null) as Material;
        public Material Leaflets => fLeaflets?.GetValue(null) as Material;
        public Material SwampLog => fSwampLog?.GetValue(null) as Material;
        public Material[] SwampTwig => fSwampTwig?.GetValue(null) as Material[];
        public Material[] PondLeaf => fPondLeaf?.GetValue(null) as Material[];
        public Material[] PondLeafAutumn => fPondLeafAutumn?.GetValue(null) as Material[];

        public bool AnyLayerEnabled => setShores() || setFlow() || setRocks() || setLakes() || setPonds() || setIce() || setSprings() || setToxic();
        public bool FloodsEnabled => setFloods() && !floodsOff() && setShores();

        public static LivingWatersBinding Create()
        {
            Type mats = GenTypes.GetTypeInAnyAssembly("RimWorldRivers.RiverMaterials");
            Type mod = GenTypes.GetTypeInAnyAssembly("RimWorldRivers.RiversMod");
            Type wf = GenTypes.GetTypeInAnyAssembly("RimWorldRivers.WaterField");
            Type dev = GenTypes.GetTypeInAnyAssembly("RimWorldRivers.RiversDev");
            if (mats == null || mod == null || wf == null) return null;

            MethodInfo fu = AccessTools.Method(mats, "FrameUpdate", new[] { typeof(Map) });
            MethodInfo wfFor = AccessTools.Method(wf, "For", new[] { typeof(Map) });
            if (fu == null || wfFor == null) return null;

            LivingWatersCompat.BindMeshHelpers();
            return new LivingWatersBinding(mats, mod, wf, dev, fu, wfFor);
        }

        private LivingWatersBinding(Type mats, Type mod, Type wf, Type dev, MethodInfo fu, MethodInfo wfFor)
        {
            ParameterExpression pMap = Expression.Parameter(typeof(Map));
            ParameterExpression pWf = Expression.Parameter(typeof(object));
            frameUpdate = (Action<Map>)Delegate.CreateDelegate(typeof(Action<Map>), fu);
            waterFieldFor = Expression.Lambda<Func<Map, object>>(Expression.Convert(Expression.Call(wfFor, pMap), typeof(object)), pMap).Compile();

            MethodInfo wfPeek = AccessTools.Method(wf, "Peek", new[] { typeof(Map) });
            waterFieldPeek = wfPeek != null
                ? Expression.Lambda<Func<Map, object>>(Expression.Convert(Expression.Call(wfPeek, pMap), typeof(object)), pMap).Compile()
                : waterFieldFor;

            MethodInfo windM = AccessTools.Method(mats, "WindDirectionFor", new[] { typeof(Map) });
            windDirectionFor = windM != null ? (Func<Map, Vector2>)Delegate.CreateDelegate(typeof(Func<Map, Vector2>), windM) : (_ => new Vector2(0.8f, 0.6f));

            riverHalfWidth = CompileInstProp<float>(wf, "RiverHalfWidth", 3.5f);
            liveliness = CompileInstProp<float>(wf, "Liveliness", 0.5f);
            meanFlow = CompileInstProp<Vector2>(wf, "MeanFlow", new Vector2(1f, 0f));

            MethodInfo acM = AccessTools.Method(wf, "AlongCorner", new[] { typeof(int), typeof(int) });
            if (acM != null && acM.ReturnType == typeof(float))
            {
                ParameterExpression px = Expression.Parameter(typeof(int));
                ParameterExpression pz = Expression.Parameter(typeof(int));
                alongCorner = Expression.Lambda<Func<object, int, int, float>>(
                    Expression.Call(Expression.Convert(pWf, wf), acM, px, pz), pWf, px, pz).Compile();
            }

            MethodInfo afsM = AccessTools.Method(wf, "AwayFromSea", new[] { typeof(int), typeof(int) });
            if (afsM != null && afsM.ReturnType == typeof(float))
            {
                ParameterExpression px = Expression.Parameter(typeof(int));
                ParameterExpression pz = Expression.Parameter(typeof(int));
                awayFromSea = Expression.Lambda<Func<object, int, int, float>>(
                    Expression.Call(Expression.Convert(pWf, wf), afsM, px, pz), pWf, px, pz).Compile();
            }

            layerOff = CompileStaticField<bool>(dev, "LayerOff") ?? (() => false);
            floodsOff = CompileStaticField<bool>(dev, "FloodsOff") ?? (() => false);

            PropertyInfo setProp = AccessTools.Property(mod, "Settings");
            Type setT = setProp?.PropertyType;
            setShores = CompileSettingBool(setProp, setT, "shores", true);
            setFlow = CompileSettingBool(setProp, setT, "flow", true);
            setRocks = CompileSettingBool(setProp, setT, "rocks", true);
            setLakes = CompileSettingBool(setProp, setT, "lakes", true);
            setPonds = CompileSettingBool(setProp, setT, "ponds", true);
            setIce = CompileSettingBool(setProp, setT, "ice", true);
            setSprings = CompileSettingBool(setProp, setT, "springs", true);
            setToxic = CompileSettingBool(setProp, setT, "toxic", true);
            setFloods = CompileSettingBool(setProp, setT, "floods", true);

            PropertyInfo duckP = setT == null ? null : AccessTools.Property(setT, "Duckweed");
            if (setProp != null && duckP?.GetMethod != null && duckP.PropertyType == typeof(float))
            {
                MemberExpression s = Expression.Property(null, setProp);
                BinaryExpression nn = Expression.NotEqual(s, Expression.Constant(null, setT));
                setDuckweed = Expression.Lambda<Func<float>>(Expression.Condition(nn, Expression.Property(s, duckP), Expression.Constant(0f))).Compile();
            }
            else setDuckweed = () => 0f;

            fWet = AccessTools.Field(mats, "Wet");
            fBody = AccessTools.Field(mats, "Body");
            fShallows = AccessTools.Field(mats, "Shallows");
            fSilt = AccessTools.Field(mats, "Silt");
            fSparkle1 = AccessTools.Field(mats, "SparkleOne");
            fSparkle2 = AccessTools.Field(mats, "SparkleTwo");
            fVeil = AccessTools.Field(mats, "Veil");
            fWhite1 = AccessTools.Field(mats, "WhiteOne");
            fWhite2 = AccessTools.Field(mats, "WhiteTwo");
            fCushion = AccessTools.Field(mats, "Cushion");
            fRock = AccessTools.Field(mats, "Rock");
            fBoulder = AccessTools.Field(mats, "Boulder");
            fRipple1 = AccessTools.Field(mats, "RippleOne");
            fRipple2 = AccessTools.Field(mats, "RippleTwo");
            fGust1 = AccessTools.Field(mats, "GustOne");
            fGust2 = AccessTools.Field(mats, "GustTwo");
            fPondBody = AccessTools.Field(mats, "PondBody");
            fPondSheen = AccessTools.Field(mats, "PondSheen");
            fPondWeed = AccessTools.Field(mats, "PondWeed");
            fDuckweed = AccessTools.Field(mats, "Duckweed");
            fMarshMud = AccessTools.Field(mats, "MarshMud");
            fMarshBody = AccessTools.Field(mats, "MarshBody");
            fMarshWeed = AccessTools.Field(mats, "MarshWeed");
            fSpringBody = AccessTools.Field(mats, "SpringBody");
            fSpringCrust = AccessTools.Field(mats, "SpringCrust");
            fSpringRim = AccessTools.Field(mats, "SpringRim");
            fSpringRimFar = AccessTools.Field(mats, "SpringRimFar");
            fSteam1 = AccessTools.Field(mats, "SteamOne");
            fSteam2 = AccessTools.Field(mats, "SteamTwo");
            fToxicEdge = AccessTools.Field(mats, "ToxicEdge");
            fToxicCrust = AccessTools.Field(mats, "ToxicCrust");
            fIceBody = AccessTools.Field(mats, "IceBody");
            fIceFlow = AccessTools.Field(mats, "IceFlow");
            fIceCracksRiver = AccessTools.Field(mats, "IceCracksRiver");
            fIceCracks = AccessTools.Field(mats, "IceCracks");
            fBubbles = AccessTools.Field(mats, "Bubbles");
            fSnow = AccessTools.Field(mats, "Snow");
            fIceRim = AccessTools.Field(mats, "IceRim");
            fLilies = AccessTools.Field(mats, "Lilies");
            fLeaflets = AccessTools.Field(mats, "Leaflets");
            fSwampLog = AccessTools.Field(mats, "SwampLog");
            fSwampTwig = AccessTools.Field(mats, "SwampTwig");
            fPondLeaf = AccessTools.Field(mats, "PondLeaf");
            fPondLeafAutumn = AccessTools.Field(mats, "PondLeafAutumn");

            Type crossing = GenTypes.GetTypeInAnyAssembly("RimWorldRivers.RiverCrossing");
            classify = CompileStatic<Func<TerrainDef, byte>>(wf, "Classify", typeof(TerrainDef));
            flavorOf = CompileStatic<Func<TerrainDef, byte>>(wf, "FlavorOf", typeof(TerrainDef));
            isFloodwater = CompileStatic<Func<TerrainDef, bool>>(wf, "IsFloodwater", typeof(TerrainDef));
            naturallyImpassable = CompileStatic<Func<TerrainDef, bool>>(crossing, "NaturallyImpassable", typeof(TerrainDef));
            lakeExtentNear = CompileXZ<float>(wf, "LakeExtentNear");
            caveNear = CompileXZ<float>(wf, "CaveNear");
            swampNear = CompileXZ<float>(wf, "SwampNear");
            iceCorner = CompileXZ<float>(wf, "IceCorner");
            marshCorner = CompileXZ<float>(wf, "MarshCorner");
            marshReach = CompileXZ<float>(wf, "MarshReach");
            notFrozen = CompileXZ<float>(wf, "NotFrozen");
            movingNear = CompileXZ<bool>(wf, "MovingNear");
            stillNear = CompileXZ<bool>(wf, "StillNear");
            oursNear = CompileXZ<bool>(wf, "OursNear");
            marshNear = CompileXZ<bool>(wf, "MarshNear");
            flavorNear = CompileXZ<byte>(wf, "FlavorNear");

            wfMap = AccessTools.Field(wf, "map");
            if (wfMap?.FieldType == typeof(Map))
                fieldMap = Expression.Lambda<Func<object, Map>>(
                    Expression.Field(Expression.Convert(pWf, wf), wfMap), pWf).Compile();
            wfSizeX = AccessTools.Field(wf, "sizeX");
            wfSizeZ = AccessTools.Field(wf, "sizeZ");
            wfKind = AccessTools.Field(wf, "kind");
            wfSigned = AccessTools.Field(wf, "signedDistance");
            wfDeep = AccessTools.Field(wf, "deepDistance");
            wfAlong = AccessTools.Field(wf, "along");
            wfVersion = AccessTools.Property(wf, "Version");

            if (!waterFieldPatched)
            {
                waterFieldPatched = true;
                var h = Integrations.Hooks("livingwaters");
                try
                {
                    MethodInfo buildM = AccessTools.Method(wf, "Build");
                    if (buildM != null)
                        h.Patch(buildM, postfix: new HarmonyMethod(typeof(LivingWatersCompat), nameof(LivingWatersCompat.WaterFieldBuildPostfix)));
                    MethodInfo cornerM = AccessTools.Method(wf, "Corner", new[] { typeof(int), typeof(int) });
                    MethodInfo deepM = AccessTools.Method(wf, "DeepCorner", new[] { typeof(int), typeof(int) });
                    void PatchCorner(MethodInfo method, string fallback)
                    {
                        if (method == null || method.ReturnType != typeof(float) || method.IsStatic) return;
                        if (wfSizeX?.IsStatic == false && wfSizeZ?.IsStatic == false &&
                            wfSizeX?.FieldType == typeof(int) && wfSizeZ?.FieldType == typeof(int))
                        {
                            h.Patch(method, transpiler: new HarmonyMethod(typeof(LivingWatersCompat), nameof(LivingWatersCompat.GuardCorner)));
                            return;
                        }
                        h.Patch(method, postfix: new HarmonyMethod(typeof(LivingWatersCompat), fallback));
                    }
                    PatchCorner(cornerM, nameof(LivingWatersCompat.WaterFieldCornerPostfix));
                    PatchCorner(deepM, nameof(LivingWatersCompat.WaterFieldDeepCornerPostfix));
                }
                catch (Exception e)
                {
                    Integrations.Rollback(h);
                    BtbLog.WarnOnce("RimWorld: Living Waters WaterField seam hook skipped.", e);
                }
            }
        }

        private static TDel CompileStatic<TDel>(Type t, string name, params Type[] args) where TDel : Delegate
        {
            if (t == null) return null;
            try
            {
                MethodInfo m = AccessTools.Method(t, name, args);
                if (m == null || !m.IsStatic) return null;
                return (TDel)Delegate.CreateDelegate(typeof(TDel), m, false);
            }
            catch { return null; }
        }

        private static Func<object, int, int, T> CompileXZ<T>(Type wf, string name)
        {
            MethodInfo m = AccessTools.Method(wf, name, new[] { typeof(int), typeof(int) });
            if (m == null || m.IsStatic || m.ReturnType != typeof(T)) return null;
            ParameterExpression pW = Expression.Parameter(typeof(object));
            ParameterExpression px = Expression.Parameter(typeof(int));
            ParameterExpression pz = Expression.Parameter(typeof(int));
            return Expression.Lambda<Func<object, int, int, T>>(Expression.Call(Expression.Convert(pW, wf), m, px, pz), pW, px, pz).Compile();
        }

        private static Func<T> CompileStaticField<T>(Type t, string name)
        {
            if (t == null) return null;
            FieldInfo fi = AccessTools.Field(t, name);
            if (fi == null || !fi.IsStatic || fi.FieldType != typeof(T)) return null;
            return Expression.Lambda<Func<T>>(Expression.Field(null, fi)).Compile();
        }

        private static Func<object, T> CompileInstProp<T>(Type t, string name, T fallback)
        {
            PropertyInfo pi = AccessTools.Property(t, name);
            if (pi?.GetMethod == null || pi.PropertyType != typeof(T)) return _ => fallback;
            ParameterExpression p = Expression.Parameter(typeof(object));
            BinaryExpression nn = Expression.NotEqual(p, Expression.Constant(null));
            return Expression.Lambda<Func<object, T>>(Expression.Condition(nn, Expression.Property(Expression.Convert(p, t), pi), Expression.Constant(fallback, typeof(T))), p).Compile();
        }

        private static Func<bool> CompileSettingBool(PropertyInfo setProp, Type setT, string name, bool fallback)
        {
            if (setProp == null || setT == null) return () => fallback;
            FieldInfo fi = AccessTools.Field(setT, name);
            if (fi == null || fi.FieldType != typeof(bool)) return () => fallback;
            MemberExpression s = Expression.Property(null, setProp);
            BinaryExpression nn = Expression.NotEqual(s, Expression.Constant(null, setT));
            return Expression.Lambda<Func<bool>>(Expression.Condition(nn, Expression.Field(s, fi), Expression.Constant(fallback))).Compile();
        }
    }

    public sealed class LivingWatersCompat : IExteriorCompat
    {
        private const byte KindLand = 0, KindStill = 1, KindMoving = 2, KindMarsh = 3, KindOcean = 4;
        private const byte FlavNormal = 0, FlavSpring = 1, FlavToxic = 2;
        private const int ModeAny = 0, ModeMoving = 1, ModeStill = 2, ModeIce = 3, ModeMarsh = 4;
        private const int IceMargin = 39;
        private const int IceProbe = 10;

        private static readonly bool Diag = GenCommandLine.CommandLineArgPassed("btblwdiag");

        private readonly LivingWatersBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private sealed class WaterTile
        {
            public readonly int minX, minZ, maxX, maxZ;
            public readonly float bMinX, bMinZ, bMaxX, bMaxZ;

            public WaterTile(ExteriorChunk source, Snapshot snap)
            {
                minX = source.minX; maxX = source.maxX;
                minZ = source.minZ; maxZ = source.maxZ;
                if (minX >= 0 && maxX < snap.sizeX)
                {
                    if (minZ < 0 && maxZ < snap.sizeZ) maxZ = Math.Min(maxZ, -1);
                    else if (minZ >= 0 && maxZ >= snap.sizeZ) minZ = Math.Max(minZ, snap.sizeZ);
                }
                else if (minZ >= 0 && maxZ < snap.sizeZ)
                {
                    if (minX < 0 && maxX < snap.sizeX) maxX = Math.Min(maxX, -1);
                    else if (minX >= 0 && maxX >= snap.sizeX) minX = Math.Max(minX, snap.sizeX);
                }
                bMinX = source.bMinX + (minX - source.minX);
                bMinZ = source.bMinZ + (minZ - source.minZ);
                bMaxX = source.bMaxX - (source.maxX - maxX);
                bMaxZ = source.bMaxZ - (source.maxZ - maxZ);
            }
        }
        private readonly WaterTile[] chunks;
        private readonly float shiftZ;
        private readonly int domW, domH;

        private byte[] kind;
        private byte[] flavor;
        private bool[] deep;
        private float[] shoreDist;
        private float[] deepDist;
        private float[] seaDist;
        private float[] marshDist;
        private float[] marshReachF;
        private float[] along;
        private ushort[] lakeBody;
        private bool[] lakeBlocks;
        private int lakeStride;
        private float[] bodyExt, bodyRoof, bodyMarsh;
        private bool anyFreshwater;
        private bool anyNearEdgeFresh;
        private bool anyInMapOcean;
        private bool anyMarshDomain;
        private Vector2 flowDir = new Vector2(1f, 0f);
        private float halfWidth = 3.5f;
        private float riverLiveliness = 0.5f;
        private int bodiesTouchingEdge;

        private sealed class RiverChunk
        {
            public float minX, minZ, maxX, maxZ;
            public readonly List<DrawPart> parts = new List<DrawPart>();
            public readonly List<DrawPart> steamParts = new List<DrawPart>();
            public readonly List<DrawPart> lilyParts = new List<DrawPart>();
            public int iceParts;
            public ChunkCtx context;
        }
        private RiverChunk[] riverChunks;
        private BatchViews wideWater;
        private Func<IEnumerable<DrawPart>> wideSource;
        private int wideFrames;
        private float wideRetryAt;
        private IEnumerable<DrawPart> WideParts()
        {
            foreach (var rc in riverChunks)
                if (rc != null)
                    foreach (var p in rc.parts) yield return p;
        }

        private void ResetWide(bool keepGroups = false)
        {
            if (wideWater != null || wideRetryAt > 0f) wideRetryAt = Time.realtimeSinceStartup + 1f;
            if (keepGroups) wideWater?.Invalidate();
            else
            {
                wideWater?.Release();
                wideWater = null;
            }
            wideFrames = 0;
        }

        private bool[] initialized, hasWater;
        private long[] chunkIceSig;
        private int[] checkedEpoch;
        private int iceEpoch, dirtyCursor;
        private bool pendingEpoch;
        private CellRect lastIceView;
        private const int CornerCapacity = (ExteriorRenderer.ChunkSize + 1) * (ExteriorRenderer.ChunkSize + 1);
        private readonly ulong[] activeRows = new ulong[ExteriorRenderer.ChunkSize + 1];
        private readonly int[] icyCorners = new int[CornerCapacity];
        private int icyCount;
        private readonly byte[] layerAlpha = new byte[CornerCapacity];
        private readonly float[] layerDistance = new float[CornerCapacity];
        private readonly int[] layerIndex = new int[CornerCapacity];
        private WaterVertex[] packedLayer;
        private ushort[] packedIndices;
        private bool[] iceFrozen;
        private float[] iceIn, iceOut;
        private int sampledIce, initializedCount;
        private bool built, failed;
        private int settingsSig = -1;
        private int lastFrameUpdate = -1;
        private static readonly Dictionary<int, LivingWatersCompat> activeByMap = new Dictionary<int, LivingWatersCompat>();
        private bool syncingNative;

        private sealed class FloodChunk
        {
            public float minX, minZ, maxX, maxZ;
            public long sig;
            public DrawPart body, silt;
        }
        private FloodChunk[] floodChunks;
        private int[] floodCheckedEpoch;
        private int floodEpoch;
        private int sampledFlood = -1;
        private static readonly int[] FloodStencil = { 1, 5, 10, 10, 5, 1 };
        private TerrainDef[] floodGridScratch;
        private Color32[] floodTintScratch;

        public string Name => "RimWorld: Living Waters";
        public bool Active => (anyFreshwater || (anyNearEdgeFresh && b.FloodsEnabled && cov != null && cov.anyFlood)) && !failed && !b.layerOff() && b.AnyLayerEnabled;
        public bool SuppressTerrain(TerrainDef def) => false;
        public bool SuppressGenericIce => false;
        public bool SuppressGenericSnow => false;

        public static LivingWatersCompat TryCreate(LivingWatersBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            if (b == null || map == null || snap == null) return null;
            bool hasFresh = false;
            foreach (TerrainDef t in snap.terrainDefs)
            {
                byte k = KindOf(b, t);
                if (k == KindStill || k == KindMoving || k == KindMarsh) { hasFresh = true; break; }
            }
            if (!hasFresh && ModsConfig.OdysseyActive && map.terrainGrid != null)
            {
                TerrainGrid tg = map.terrainGrid;
                int sx = snap.sizeX, sz = snap.sizeZ;
                for (int z = 0; z < sz && !hasFresh; z++)
                {
                    bool zEdge = z < 12 || z >= sz - 12;
                    for (int x = 0; x < sx; x++)
                    {
                        if (!zEdge && x >= 12 && x < sx - 12) { x = sx - 13; continue; }
                        byte k = KindOf(b, tg.BaseTerrainAt(fr.Cell(x, z)));
                        if (k == KindStill || k == KindMoving || k == KindMarsh) { hasFresh = true; break; }
                    }
                }
            }
            if (!hasFresh) return null;
            if (Integrations.RealisticWater != null)
            {
                TerrainDef riv = DefDatabase<TerrainDef>.GetNamedSilentFail("WaterMovingShallow");
                if (riv != null && Integrations.RealisticWater.ours(riv)) return null;
            }
            return new LivingWatersCompat(b, map, fr, snap, cov, chunks, shiftZ);
        }

        private static byte KindOf(LivingWatersBinding b, TerrainDef t)
        {
            if (t == null) return KindLand;
            if (b.classify != null) return b.classify(t);
            return ClassifyRaw(t);
        }

        private static byte ClassifyRaw(TerrainDef t)
        {
            if (t == null || !t.IsWater) return KindLand;
            string n = t.defName;
            if (t.IsOcean || n.IndexOf("Ocean", StringComparison.OrdinalIgnoreCase) >= 0) return KindOcean;
            if (t.waterDepthShader == null) return KindMarsh;
            if (t.IsRiver) return KindMoving;
            return KindStill;
        }

        private byte FlavorOf(TerrainDef t, byte k)
        {
            if (t == null || k == KindLand || k == KindOcean) return FlavNormal;
            if (b.flavorOf != null) return b.flavorOf(t);
            string n = t.defName;
            if (n.IndexOf("HotSpring", StringComparison.OrdinalIgnoreCase) >= 0) return FlavSpring;
            if (n.IndexOf("Toxic", StringComparison.OrdinalIgnoreCase) >= 0) return FlavToxic;
            return FlavNormal;
        }

        private bool DeepOf(TerrainDef t, byte k)
        {
            if (t == null || k == KindLand) return false;
            if (b.naturallyImpassable != null) return b.naturallyImpassable(t);
            return t.defName.IndexOf("Deep", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private LivingWatersCompat(LivingWatersBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            this.b = b;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            this.chunks = new WaterTile[chunks.Length];
            for (int i = 0; i < chunks.Length; i++) this.chunks[i] = new WaterTile(chunks[i], snap);
            this.shiftZ = shiftZ;
            this.domW = snap.DomainW;
            this.domH = snap.DomainH;

            BuildWaterField(b.waterFieldFor(map));
            if (anyFreshwater)
            {
                cov.TrackIce();
                activeByMap[map.uniqueID] = this;
                RefreshBandRows();
                SyncExistingWaterField();
            }
        }

        private void SyncExistingWaterField()
        {
            try
            {
                object wf = b.waterFieldPeek(map);
                if (wf != null)
                {
                    SyncToNativeWaterField(wf, fromBuild: false);
                    if (b.wfVersion?.SetMethod != null)
                    {
                        int v = (int)b.wfVersion.GetValue(wf);
                        b.wfVersion.SetValue(wf, v + 1);
                    }
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("RimWorld: Living Waters WaterField initial sync skipped.", e);
            }
        }

        internal static void WaterFieldBuildPostfix(object __instance)
        {
            LivingWatersBinding lb = Integrations.LivingWaters;
            if (lb == null || lb.fieldMap == null) return;
            Map m = lb.fieldMap(__instance);
            if (m == null || !activeByMap.TryGetValue(m.uniqueID, out LivingWatersCompat lw) || !lw.anyFreshwater) return;
            lw.SyncToNativeWaterField(__instance, fromBuild: true);
        }

        private static bool[] bandRows = Array.Empty<bool>();
        private static void RefreshBandRows()
        {
            int size = 0;
            foreach (var lw in activeByMap.Values)
                if (lw.fr.banded) size = Math.Max(size, lw.fr.originZ + lw.snap.sizeZ + 1);
            if (size == 0) { bandRows = Array.Empty<bool>(); return; }
            var rows = new bool[size];
            foreach (var lw in activeByMap.Values)
                if (lw.fr.banded) rows[lw.fr.originZ] = rows[lw.fr.originZ + lw.snap.sizeZ] = true;
            bandRows = rows;
        }

        private static bool IsBoundary(int x, int z, int width, int height)
        {
            var rows = bandRows;
            return x == 0 || x == width || z == 0 || z == height || ((uint)z < (uint)rows.Length && rows[z]);
        }

        internal static IEnumerable<CodeInstruction> GuardCorner(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase original)
        {
            var native = generator.DefineLabel();
            var result = generator.DeclareLocal(typeof(float));
            yield return new CodeInstruction(OpCodes.Ldarg_1);
            yield return new CodeInstruction(OpCodes.Ldarg_2);
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(original.DeclaringType, "sizeX"));
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(original.DeclaringType, "sizeZ"));
            yield return CodeInstruction.Call(typeof(LivingWatersCompat), nameof(IsBoundary));
            yield return new CodeInstruction(OpCodes.Brfalse, native);
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Ldarg_1);
            yield return new CodeInstruction(OpCodes.Ldarg_2);
            yield return new CodeInstruction(original.Name == "DeepCorner" ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            yield return new CodeInstruction(OpCodes.Ldloca, result);
            yield return CodeInstruction.Call(typeof(LivingWatersCompat), nameof(TrySeamCorner));
            yield return new CodeInstruction(OpCodes.Brfalse, native);
            yield return new CodeInstruction(OpCodes.Ldloc, result);
            yield return new CodeInstruction(OpCodes.Ret);
            yield return new CodeInstruction(OpCodes.Nop).WithLabels(native);
            foreach (var instruction in instructions) yield return instruction;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TrySeamCorner(object field, int x, int z, bool deep, out float result)
        {
            result = 0;
            Map m = Integrations.LivingWaters?.fieldMap?.Invoke(field);
            if (m == null || !activeByMap.TryGetValue(m.uniqueID, out var lw) || !lw.anyFreshwater ||
                (deep ? lw.deepDist : lw.shoreDist) == null) return false;
            int lz = z - lw.fr.originZ;
            if ((uint)x > (uint)lw.snap.sizeX || (uint)lz > (uint)lw.snap.sizeZ ||
                (x != 0 && x != lw.snap.sizeX && lz != 0 && lz != lw.snap.sizeZ)) return false;
            result = deep ? lw.CornerDeep(x, lz) : lw.CornerDist(x, lz);
            return true;
        }

        internal static void WaterFieldCornerPostfix(object __instance, int x, int z, ref float __result)
        {
            if (TrySeamCorner(__instance, x, z, false, out float value)) __result = value;
        }

        internal static void WaterFieldDeepCornerPostfix(object __instance, int x, int z, ref float __result)
        {
            if (TrySeamCorner(__instance, x, z, true, out float value)) __result = value;
        }

        private void SyncToNativeWaterField(object wf, bool fromBuild)
        {
            if (syncingNative || wf == null || b.wfSigned == null || b.wfDeep == null) return;
            syncingNative = true;
            try
            {
                int wfW = (int)b.wfSizeX.GetValue(wf);
                int wfH = (int)b.wfSizeZ.GetValue(wf);
                float[] wfS = b.wfSigned.GetValue(wf) as float[];
                float[] wfD = b.wfDeep.GetValue(wf) as float[];
                if (wfS == null || wfD == null || wfS.Length != wfW * wfH || wfD.Length != wfW * wfH) return;

                if (fromBuild)
                {
                    BuildWaterField(wf);
                    built = false;
                }
                if (shoreDist == null) return;

                int wx = snap.widthX, wz = snap.widthZ, oz = fr.originZ;
                int sW = snap.sizeX, sH = snap.sizeZ;

                int zMin = fr.banded ? -2 : 0;
                int zMax = fr.banded ? sH + 1 : sH - 1;
                for (int lz = zMin; lz <= zMax; lz++)
                {
                    int pz = lz + oz;
                    if (pz < 0 || pz >= wfH) continue;
                    int dzEdge = lz < 0 ? -1 : (lz >= sH ? -1 : Math.Min(lz, sH - 1 - lz));
                    int pRow = pz * wfW;
                    int dRow = (lz + wz) * domW;
                    if ((uint)(lz + wz) >= (uint)domH) continue;

                    for (int lx = 0; lx < sW && lx < wfW; lx++)
                    {
                        int edgeDist = dzEdge < 0 ? -1 : Math.Min(dzEdge, Math.Min(lx, sW - 1 - lx));
                        if (edgeDist >= 12) continue;
                        int pIdx = pRow + lx;
                        int dIdx = dRow + (lx + wx);
                        float w = edgeDist < 0 ? 1f : (1f - Smooth(6f, 12f, edgeDist));
                        wfS[pIdx] = Mathf.Lerp(wfS[pIdx], shoreDist[dIdx], w);
                        if (deepDist != null) wfD[pIdx] = Mathf.Lerp(wfD[pIdx], deepDist[dIdx], w);
                    }
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("RimWorld: Living Waters WaterField border sync failed.", e);
            }
            finally { syncingNative = false; }
        }

        public void OnCoverageChanged()
        {
            if (cov != null && sampledFlood != cov.floodVersion) SyncFloodEpoch();
            if (!built || riverChunks == null || sampledIce == cov.iceVersion) return;
            sampledIce = cov.iceVersion;
            iceEpoch++;
            pendingEpoch = true;
        }

        private void SyncFloodEpoch()
        {
            if (cov == null) return;
            sampledFlood = cov.floodVersion;
            if (!b.FloodsEnabled || !cov.anyFlood)
            {
                DisposeFloodChunks();
                floodEpoch = 0;
                return;
            }
            floodEpoch++;
            floodChunks ??= new FloodChunk[chunks.Length];
            floodCheckedEpoch ??= new int[chunks.Length];
        }

        private int SettingsSignature()
        {
            int s = 0;
            if (b.setShores()) s |= 1;
            if (b.setFlow()) s |= 2;
            if (b.setLakes()) s |= 4;
            if (b.setPonds()) s |= 8;
            if (b.setSprings()) s |= 16;
            if (b.setToxic()) s |= 32;
            if (b.setIce()) s |= 64;
            if (b.setRocks()) s |= 128;
            s |= Mathf.RoundToInt(b.setDuckweed() * 10f) << 8;
            if (b.FloodsEnabled) s |= 1 << 16;
            return s;
        }

        private readonly MeshSubmissions submissions = new();

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            if (!Active) return 0;
            int sig = SettingsSignature();
            if (anyFreshwater && (!built || sig != settingsSig))
            {
                BuildChunkMeshes();
                settingsSig = sig;
                sampledFlood = -1;
            }
            else if (!anyFreshwater && sig != settingsSig)
            {
                settingsSig = sig;
                DisposeFloodChunks();
                sampledFlood = -1;
            }
            if (anyFreshwater && riverChunks == null) return 0;

            bool prepared = false;
            int draws = 0;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            bool updatedFrame = false;
            submissions.Begin(shifted);

            if (anyFreshwater)
            {
                if (sampledIce != cov.iceVersion) OnCoverageChanged();
                if (iceEpoch != 0 && (pendingEpoch || lastIceView.minX != view.minX || lastIceView.maxX != view.maxX ||
                                      lastIceView.minZ != view.minZ || lastIceView.maxZ != view.maxZ))
                {
                    lastIceView = view;
                    RebuildOneDirtyChunk(vMinX, vMinZ, vMaxX, vMaxZ);
                }
                if (riverChunks == null) return 0;

                bool flora = Find.CameraDriver.ZoomRootSize <= 50f;
                bool full = !flora && WideBatch.Covers(snap, vMinX, vMinZ, vMaxX, vMaxZ);
                bool broad = full || !flora && WideBatch.Partial(vMinZ, vMaxZ);
                WideBatch selected = null;
                if (broad && initializedCount == chunks.Length && !pendingEpoch && ((wideWater != null && wideRetryAt == 0f) || (++wideFrames >= 24 && Time.realtimeSinceStartup >= wideRetryAt)))
                {
                    wideWater ??= new BatchViews();
                    wideRetryAt = 0f;
                    selected = wideWater.Select(full, WideBatch.Detail.Water, wideSource ??= WideParts);
                    selected.Step();
                }
                bool batched = selected?.Usable == true;

                for (int i = 0; i < riverChunks.Length; i++)
                {
                    WaterTile c = chunks[i];
                    if (c.bMaxX < vMinX || c.bMinX > vMaxX || c.bMaxZ < vMinZ || c.bMinZ > vMaxZ) continue;
                    if (!initialized[i])
                    {
                        try
                        {
                            initialized[i] = true; initializedCount++;
                            hasWater[i] = AnyWaterNear(c);
                            if (!hasWater[i]) continue;
                            if (!prepared) { PrepareBuild(); prepared = true; }
                            chunkIceSig[i] = IceSignature(c);
                            checkedEpoch[i] = iceEpoch;
                            riverChunks[i] = BuildChunk(c, chunkIceSig[i]);
                        }
                        catch (Exception e)
                        {
                            failed = true;
                            BtbLog.WarnOnce("Living Waters exterior build failed.", e);
                            DisposeChunks();
                            return draws;
                        }
                    }
                    RiverChunk rc = riverChunks[i];
                    if (rc == null || (rc.parts.Count == 0 && rc.steamParts.Count == 0 && rc.lilyParts.Count == 0)) continue;
                    if (rc.maxX < vMinX || rc.minX > vMaxX || rc.maxZ < vMinZ || rc.minZ > vMaxZ) continue;
                    if (!updatedFrame && lastFrameUpdate != Time.frameCount)
                    {
                        b.frameUpdate(map);
                        lastFrameUpdate = Time.frameCount;
                        updatedFrame = true;
                    }
                    if (!batched) for (int j = 0; j < rc.parts.Count; j++)
                    {
                        DrawPart p = rc.parts[j];
                        if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                        submissions.Draw(p.mesh, shifted, p.mat, drawLayer);
                        draws++;
                    }
                    if (flora)
                    {
                        for (int j = 0; j < rc.lilyParts.Count; j++)
                        {
                            DrawPart p = rc.lilyParts[j];
                            if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                            submissions.Draw(p.mesh, shifted, p.mat, drawLayer);
                            draws++;
                        }
                    }
                    if (level == 0)
                    {
                        for (int j = 0; j < rc.steamParts.Count; j++)
                        {
                            DrawPart p = rc.steamParts[j];
                            if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                            submissions.Draw(p.mesh, shifted, p.mat, drawLayer);
                            draws++;
                        }
                    }
                }
                if (batched) draws += selected.Draw(shifted, false, vMinX, vMinZ, vMaxX, vMaxZ);
            }

            if (cov != null && sampledFlood != cov.floodVersion) SyncFloodEpoch();
            if (!b.FloodsEnabled && floodChunks != null) DisposeFloodChunks();
            if (b.FloodsEnabled && cov != null && cov.anyFlood && floodChunks != null)
            {
                for (int i = 0; i < chunks.Length; i++)
                {
                    WaterTile c = chunks[i];
                    if (c.bMaxX < vMinX || c.bMinX > vMaxX || c.bMaxZ < vMinZ || c.bMinZ > vMaxZ) continue;
                    if (floodCheckedEpoch[i] != floodEpoch)
                    {
                        floodCheckedEpoch[i] = floodEpoch;
                        long fSig = FloodSignature(c);
                        if (fSig == 0)
                        {
                            DisposeFloodChunk(i);
                            continue;
                        }
                        if (floodChunks[i] == null || floodChunks[i].sig != fSig)
                        {
                            if (!prepared) { PrepareBuild(); prepared = true; }
                            FloodChunk next = BuildFloodChunk(c, fSig);
                            DisposeFloodChunk(i);
                            floodChunks[i] = next;
                        }
                    }
                    FloodChunk fc = floodChunks[i];
                    if (fc == null || (fc.body.mesh == null && fc.silt.mesh == null)) continue;
                    if (fc.maxX < vMinX || fc.minX > vMaxX || fc.maxZ < vMinZ || fc.minZ > vMaxZ) continue;
                    if (!updatedFrame && lastFrameUpdate != Time.frameCount)
                    {
                        b.frameUpdate(map);
                        lastFrameUpdate = Time.frameCount;
                        updatedFrame = true;
                    }
                    if (fc.body.mesh != null && fc.body.maxX >= vMinX && fc.body.minX <= vMaxX && fc.body.maxZ >= vMinZ && fc.body.minZ <= vMaxZ)
                    {
                        submissions.Draw(fc.body.mesh, shifted, fc.body.mat, drawLayer);
                        draws++;
                    }
                    if (fc.silt.mesh != null && fc.silt.maxX >= vMinX && fc.silt.minX <= vMaxX && fc.silt.maxZ >= vMinZ && fc.silt.minZ <= vMaxZ)
                    {
                        submissions.Draw(fc.silt.mesh, shifted, fc.silt.mat, drawLayer);
                        draws++;
                    }
                }
            }
            return draws;
        }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ) => 0;


        private void BuildWaterField(object wf)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int n = domW * domH;
            int wx = snap.widthX, wz = snap.widthZ;
            kind = new byte[n];
            flavor = new byte[n];
            deep = new bool[n];
            bool anyExtFresh = false, anyNearFresh = false, anyOcean = false, anyDeep = false, anyMarsh = false, anyStill = false, anyExtMoving = false;
            anyInMapOcean = false;
            double sumFx = 0.0, sumFz = 0.0;
            int flowCnt = 0;

            TerrainGrid tg = map.terrainGrid;
            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    bool inMap = snap.InMap(lx, lz);
                    TerrainDef td;
                    if (inMap)
                    {
                        td = tg.BaseTerrainAt(fr.Cell(lx, lz));
                    }
                    else
                    {
                        int sIdx = snap.Index(lx, lz);
                        td = snap.terrainDefs[snap.terrain[sIdx]];
                        if (snap.Hydro && td != null && td.IsRiver)
                        {
                            float fx = snap.flowX[sIdx] / 127f;
                            float fz = snap.flowZ[sIdx] / 127f;
                            if (fx * fx + fz * fz > 0.01f) { sumFx += fx; sumFz += fz; flowCnt++; }
                        }
                    }
                    byte k = KindOf(b, td);
                    kind[idx] = k;
                    if (k == KindLand) continue;
                    flavor[idx] = FlavorOf(td, k);
                    if (k != KindMarsh && DeepOf(td, k)) { deep[idx] = true; anyDeep = true; }
                    if (k == KindOcean)
                    {
                        anyOcean = true;
                        if (inMap) anyInMapOcean = true;
                        continue;
                    }
                    if (k == KindMarsh) anyMarsh = true;
                    if (k == KindStill) anyStill = true;
                    if (!inMap)
                    {
                        anyExtFresh = true;
                        if (k == KindMoving) anyExtMoving = true;
                    }
                    else if (lx < 12 || lx >= snap.sizeX - 12 || lz < 12 || lz >= snap.sizeZ - 12)
                    {
                        anyNearFresh = true;
                    }
                }
            }

            anyFreshwater = anyExtFresh;
            anyNearEdgeFresh = anyNearFresh;
            anyMarshDomain = anyMarsh;
            if (!anyFreshwater)
            {
                if (anyNearEdgeFresh) BuildBodies(wf, anyStill);
                return;
            }

            var a = new float[n];
            var o = new float[n];
            var tmp = new float[n];

            for (int i = 0; i < n; i++)
            {
                byte k = kind[i];
                bool w = k == KindStill || k == KindMoving || k == KindOcean;
                a[i] = w ? 32f : 0f;
                o[i] = w ? 0f : 6f;
            }
            Chamfer(a, domW, domH);
            Chamfer(o, domW, domH);
            shoreDist = new float[n];
            for (int i = 0; i < n; i++)
            {
                byte k = kind[i];
                shoreDist[i] = (k == KindStill || k == KindMoving || k == KindOcean) ? a[i] - 0.5f : 0.5f - o[i];
            }
            Blur3(shoreDist, tmp, domW, domH);
            Blur3(shoreDist, tmp, domW, domH);

            deepDist = null;
            if (anyDeep)
            {
                for (int i = 0; i < n; i++) { a[i] = deep[i] ? 32f : 0f; o[i] = deep[i] ? 0f : 6f; }
                Chamfer(a, domW, domH);
                Chamfer(o, domW, domH);
                deepDist = new float[n];
                for (int i = 0; i < n; i++) deepDist[i] = deep[i] ? a[i] - 0.5f : 0.5f - o[i];
                Blur3(deepDist, tmp, domW, domH);
                Blur3(deepDist, tmp, domW, domH);
            }

            marshDist = null;
            marshReachF = null;
            if (anyMarsh)
            {
                marshReachF = new float[n];
                for (int i = 0; i < n; i++)
                {
                    bool w = kind[i] != KindLand;
                    a[i] = w ? 32f : 0f;
                    o[i] = w ? 0f : 6f;
                    marshReachF[i] = kind[i] == KindMarsh ? 0f : 6f;
                }
                Chamfer(a, domW, domH);
                Chamfer(o, domW, domH);
                Chamfer(marshReachF, domW, domH);
                marshDist = new float[n];
                for (int i = 0; i < n; i++) marshDist[i] = kind[i] != KindLand ? a[i] - 0.5f : 0.5f - o[i];
                Blur3(marshDist, tmp, domW, domH);
                Blur3(marshDist, tmp, domW, domH);
            }

            seaDist = null;
            if (anyOcean)
            {
                seaDist = a;
                for (int i = 0; i < n; i++) seaDist[i] = kind[i] == KindOcean ? 0f : 32f;
                Chamfer(seaDist, domW, domH);
            }

            if (wf != null)
            {
                halfWidth = Mathf.Max(1.5f, b.riverHalfWidth(wf));
                riverLiveliness = Mathf.Clamp01(b.liveliness(wf));
                Vector2 mf = b.meanFlow(wf);
                if (mf.sqrMagnitude > 0.01f) flowDir = mf.normalized;
            }
            else if (flowCnt > 0)
            {
                flowDir = new Vector2((float)sumFx, (float)sumFz).normalized;
            }

            BuildBodies(wf, anyStill);
            BuildAlong(wf, anyExtMoving);
            if (Diag) BtbLog.Message($"LW diag: water field {domW}x{domH} built in {sw.Elapsed.TotalMilliseconds:0.0} ms (deep {anyDeep}, marsh {anyMarsh}, still {anyStill}, moving outside {anyExtMoving}, ocean {anyOcean}, edge-crossing still bodies {bodiesTouchingEdge}).");
        }

        private void BuildBodies(object wf, bool anyStill)
        {
            lakeBody = null;
            lakeBlocks = null;
            bodyExt = bodyRoof = bodyMarsh = null;
            bodiesTouchingEdge = 0;
            if (!anyStill) return;
            int n = domW * domH;
            lakeBody = new ushort[n];
            lakeStride = (domW + 15) >> 4;
            lakeBlocks = new bool[lakeStride * ((domH + 15) >> 4)];
            var ext = new List<float> { 0f };
            var roof = new List<float> { 0f };
            var marshy = new List<float> { 0f };
            var stack = new Stack<int>();
            var cells = new List<int>();
            int oz = fr.originZ;
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantInMap = pass == 0;
                for (int start = 0; start < n; start++)
                {
                    if (kind[start] != KindStill) continue;
                    if (pass == 0) lakeBlocks[(start / domW >> 4) * lakeStride + (start % domW >> 4)] = true;
                    if (lakeBody[start] != 0) continue;
                    int sx = start % domW - snap.widthX, sz = start / domW - snap.widthZ;
                    if (snap.InMap(sx, sz) != wantInMap) continue;
                    if (ext.Count >= ushort.MaxValue) continue;
                    ushort id = (ushort)ext.Count;
                    cells.Clear();
                    stack.Push(start);
                    lakeBody[start] = id;
                    int bestEdge = 0;
                    while (stack.Count > 0)
                    {
                        int i = stack.Pop();
                        cells.Add(i);
                        int lx = i % domW - snap.widthX, lz = i / domW - snap.widthZ;
                        for (int d = 0; d < 4; d++)
                        {
                            int nx = lx + (d == 0 ? -1 : d == 1 ? 1 : 0);
                            int nz = lz + (d == 2 ? -1 : d == 3 ? 1 : 0);
                            if (!snap.InDomain(nx, nz)) continue;
                            int j = snap.Index(nx, nz);
                            if (kind[j] != KindStill) continue;
                            bool jIn = snap.InMap(nx, nz);
                            if (jIn == wantInMap)
                            {
                                if (lakeBody[j] == 0) { lakeBody[j] = id; stack.Push(j); }
                            }
                            else if (!wantInMap && lakeBody[j] != 0)
                            {
                                if (bestEdge == 0 || ext[lakeBody[j]] > ext[bestEdge]) bestEdge = lakeBody[j];
                            }
                        }
                    }
                    float e = Mathf.Sqrt(cells.Count), r = 0f, m = 0f;
                    if (wantInMap)
                    {
                        if (wf != null && b.lakeExtentNear != null)
                        {
                            int cx = sx + 1, cz = sz + oz + 1;
                            e = b.lakeExtentNear(wf, cx, cz);
                            r = b.caveNear != null ? b.caveNear(wf, cx, cz) : 0f;
                            m = b.swampNear != null ? b.swampNear(wf, cx, cz) : 0f;
                        }
                    }
                    else if (bestEdge != 0)
                    {
                        e = ext[bestEdge]; r = roof[bestEdge]; m = marshy[bestEdge];
                        bodiesTouchingEdge++;
                    }
                    ext.Add(e); roof.Add(r); marshy.Add(m);
                }
            }
            bodyExt = ext.ToArray();
            bodyRoof = roof.ToArray();
            bodyMarsh = marshy.ToArray();
        }

        private void BuildAlong(object wf, bool anyExtMoving)
        {
            along = null;
            if (!anyExtMoving) return;
            int n = domW * domH;
            along = new float[n];
            var state = new byte[n];
            float[] nat = wf != null ? b.wfAlong?.GetValue(wf) as float[] : null;
            int mapW = map.Size.x, oz = fr.originZ;
            var cur = new List<int>(512);
            var next = new List<int>(512);
            int sX = snap.sizeX, sZ = snap.sizeZ;

            for (int lz = 0; lz < sZ; lz++)
                for (int lx = 0; lx < sX; lx++)
                {
                    if (lx > 0 && lx < sX - 1 && lz > 0 && lz < sZ - 1) { lx = sX - 2; continue; }
                    int idx = snap.Index(lx, lz);
                    if (kind[idx] != KindMoving) continue;
                    int mi = (lz + oz) * mapW + lx;
                    along[idx] = nat != null && (uint)mi < (uint)nat.Length ? nat[mi] : lx * flowDir.x + (lz + oz) * flowDir.y;
                    state[idx] = 2;
                    cur.Add(idx);
                }

            while (cur.Count > 0)
            {
                next.Clear();
                for (int q = 0; q < cur.Count; q++)
                {
                    int i = cur[q];
                    int lx = i % domW - snap.widthX, lz = i / domW - snap.widthZ;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            int nx = lx + dx, nz = lz + dz;
                            if (!snap.InDomain(nx, nz) || snap.InMap(nx, nz)) continue;
                            int j = snap.Index(nx, nz);
                            if (kind[j] != KindMoving || state[j] != 0) continue;
                            state[j] = 1;
                            next.Add(j);
                        }
                }
                for (int q = 0; q < next.Count; q++)
                {
                    int i = next[q];
                    int lx = i % domW - snap.widthX, lz = i / domW - snap.widthZ;
                    Vector2 f = FlowAtCell(lx, lz);
                    float sum = 0f; int cnt = 0;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            int nx = lx + dx, nz = lz + dz;
                            if (!snap.InDomain(nx, nz)) continue;
                            int j = snap.Index(nx, nz);
                            if (state[j] != 2 || kind[j] != KindMoving) continue;
                            sum += along[j] - (dx * f.x + dz * f.y);
                            cnt++;
                        }
                    along[i] = cnt > 0 ? sum / cnt : lx * flowDir.x + (lz + oz) * flowDir.y;
                }
                for (int q = 0; q < next.Count; q++) state[next[q]] = 2;
                List<int> t = cur; cur = next; next = t;
            }

            for (int i = 0; i < n; i++)
            {
                if (kind[i] != KindMoving || state[i] == 2) continue;
                int lx = i % domW - snap.widthX, lz = i / domW - snap.widthZ;
                if (snap.InMap(lx, lz)) continue;
                along[i] = lx * flowDir.x + (lz + oz) * flowDir.y;
                state[i] = 2;
            }

            var copy = new float[n];
            for (int pass = 0; pass < 2; pass++)
            {
                Array.Copy(along, copy, n);
                for (int i = 0; i < n; i++)
                {
                    if (kind[i] != KindMoving || state[i] != 2) continue;
                    int lx = i % domW - snap.widthX, lz = i / domW - snap.widthZ;
                    if (snap.InMap(lx, lz)) continue;
                    float sum = 0f; int cnt = 0;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = lx + dx, nz = lz + dz;
                            if (!snap.InDomain(nx, nz)) continue;
                            int j = snap.Index(nx, nz);
                            if (kind[j] != KindMoving || state[j] != 2) continue;
                            sum += copy[j]; cnt++;
                        }
                    if (cnt > 0) along[i] = sum / cnt;
                }
            }
        }


        private bool IsSeamCorner(int lx, int lz) =>
            ((lx == 0 || lx == snap.sizeX) && lz >= 0 && lz <= snap.sizeZ) ||
            ((lz == 0 || lz == snap.sizeZ) && lx >= 0 && lx <= snap.sizeX);

        private float CornerDist(int lx, int lz) => CornerAvg(shoreDist, lx, lz, -6f);
        private float CornerDeep(int lx, int lz) => deepDist == null ? -5.5f : CornerAvg(deepDist, lx, lz, -6f);
        private float CornerSea(int lx, int lz) => seaDist == null ? 32f : CornerAvg(seaDist, lx, lz, 32f);
        private float CornerMarsh(int lx, int lz) => marshDist == null ? -6f : CornerAvg(marshDist, lx, lz, -6f);

        private float CornerAvg(float[] f, int lx, int lz, float none)
        {
            int wx = snap.widthX, wz = snap.widthZ;
            float sum = 0f; int cnt = 0;
            for (int dz = -1; dz <= 0; dz++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int x = lx + dx + wx, z = lz + dz + wz;
                    if ((uint)x < (uint)domW && (uint)z < (uint)domH) { sum += f[z * domW + x]; cnt++; }
                }
            return cnt > 0 ? sum / cnt : none;
        }

        private float CornerMarshReach(int lx, int lz)
        {
            if (marshReachF == null) return 6f;
            int wx = snap.widthX, wz = snap.widthZ;
            float r = 6f;
            for (int dz = -1; dz <= 0; dz++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int x = lx + dx + wx, z = lz + dz + wz;
                    if ((uint)x < (uint)domW && (uint)z < (uint)domH) r = Mathf.Min(r, marshReachF[z * domW + x]);
                }
            return r;
        }

        private float CornerAlongExt(int lx, int lz, float[] nat)
        {
            int wx = snap.widthX, wz = snap.widthZ, oz = fr.originZ, mapW = map.Size.x;
            float sum = 0f; int cnt = 0;
            for (int dz = -1; dz <= 0; dz++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int x = lx + dx, z = lz + dz;
                    int di = (z + wz) * domW + (x + wx);
                    if ((uint)(x + wx) >= (uint)domW || (uint)(z + wz) >= (uint)domH || kind[di] != KindMoving) continue;
                    if (snap.InMap(x, z))
                    {
                        int mi = (z + oz) * mapW + x;
                        if (nat == null || (uint)mi >= (uint)nat.Length) continue;
                        sum += nat[mi];
                    }
                    else
                    {
                        if (along == null) continue;
                        sum += along[di];
                    }
                    cnt++;
                }
            return cnt > 0 ? sum / cnt : 0f;
        }

        private int LakeNear(int lx, int lz)
        {
            if (lakeBody == null) return 0;
            int x0 = lx + snap.widthX, z0 = lz + snap.widthZ;
            int left = Math.Max(0, x0 - 5), right = Math.Min(domW - 1, x0 + 4);
            int bottom = Math.Max(0, z0 - 5), top = Math.Min(domH - 1, z0 + 4);
            if (left > right || bottom > top) return 0;
            int lo = (bottom >> 4) * lakeStride, hi = (top >> 4) * lakeStride;
            if (!lakeBlocks[lo + (left >> 4)] && !lakeBlocks[lo + (right >> 4)] &&
                !lakeBlocks[hi + (left >> 4)] && !lakeBlocks[hi + (right >> 4)]) return 0;
            for (int i = 0; i <= 4; i++)
                for (int j = -1 - i; j <= i; j++)
                    for (int k = -1 - i; k <= i; k++)
                    {
                        if (i > 0 && j > -1 - i && j < i && k > -1 - i && k < i) continue;
                        int x = lx + k, z = lz + j;
                        if (!snap.InDomain(x, z)) continue;
                        int idx = snap.Index(x, z);
                        if (kind[idx] == KindStill) return lakeBody[idx];
                    }
            return 0;
        }

        private bool FrozenCell(int lx, int lz)
        {
            if (!snap.InDomain(lx, lz)) return false;
            int idx = snap.Index(lx, lz);
            if (kind[idx] == KindLand) return false;
            if (snap.InMap(lx, lz))
            {
                IntVec3 c = fr.Cell(lx, lz);
                TerrainDef temp = map.terrainGrid.TempTerrainAt(c);
                return temp != null && !temp.IsWater;
            }
            return cov.IceAt(lx, lz);
        }

        private int[] frozenStamp;
        private uint[] frozenBits;
        private int wordStride;

        private uint FrozenWord(int word, int row)
        {
            int slot = row * wordStride + word;
            if (frozenStamp[slot] == iceEpoch + 1) return frozenBits[slot];
            int x = word << 5, end = Math.Min(x + 32, domW);
            uint bits = 0;
            for (int i = row * domW + x; x < end; x++, i++)
            {
                if (kind[i] == KindLand) continue;
                int lx = x - snap.widthX, lz = row - snap.widthZ;
                if (snap.InMap(lx, lz) ? FrozenCell(lx, lz) : cov.IceByteAt(i) != 0)
                    bits |= 1u << (x & 31);
            }
            frozenStamp[slot] = iceEpoch + 1;
            return frozenBits[slot] = bits;
        }

        private long IceSignature(WaterTile c)
        {
            int left = Math.Max(0, c.minX + snap.widthX - IceProbe);
            int right = Math.Min(domW - 1, c.maxX + snap.widthX + 1 + IceProbe);
            int end = Math.Min(domH - 1, c.maxZ + snap.widthZ + 1 + IceProbe);
            long h = 17;
            for (int row = Math.Max(0, c.minZ + snap.widthZ - IceProbe); row <= end; row++)
                for (int word = left >> 5; word <= right >> 5; word++)
                {
                    uint bits = FrozenWord(word, row);
                    if (word == left >> 5) bits &= uint.MaxValue << (left & 31);
                    if (word == right >> 5) bits &= uint.MaxValue >> (31 - (right & 31));
                    if (bits != 0) h = unchecked((h * 1000003 + row * wordStride + word) * 1000003 + bits);
                }
            return h;
        }

        private bool AnyWaterNear(WaterTile c)
        {
            for (int lz = c.minZ - IceProbe; lz <= c.maxZ + 1 + IceProbe; lz++)
                for (int lx = c.minX - IceProbe; lx <= c.maxX + 1 + IceProbe; lx++)
                    if (snap.InDomain(lx, lz) && kind[snap.Index(lx, lz)] != KindLand) return true;
            return false;
        }

        private Vector2 FlowAtCell(int lx, int lz)
        {
            if (snap.Hydro && snap.InDomain(lx, lz) && !snap.InMap(lx, lz))
            {
                int sIdx = snap.Index(lx, lz);
                float fx = snap.flowX[sIdx] / 127f;
                float fz = snap.flowZ[sIdx] / 127f;
                float sq = fx * fx + fz * fz;
                if (sq > 0.01f) return new Vector2(fx, fz) / Mathf.Sqrt(sq);
            }
            return flowDir;
        }

        private float AwaySeaAt(int lx, int lz, float seaD, object wf, int oz)
        {
            float baseFade = Smooth(4f, 16f, seaD);
            if (anyInMapOcean || baseFade >= 0.99f || wf == null || b.awayFromSea == null) return baseFade;
            int dxOut = lx < 0 ? -lx : (lx > snap.sizeX ? lx - snap.sizeX : 0);
            int dzOut = lz < 0 ? -lz : (lz > snap.sizeZ ? lz - snap.sizeZ : 0);
            float distOut = Mathf.Sqrt(dxOut * dxOut + dzOut * dzOut);
            if (distOut >= 7f) return baseFade;
            int sx = Mathf.Clamp(lx, 0, snap.sizeX - 1);
            int sz = Mathf.Clamp(lz, 0, snap.sizeZ - 1);
            float seamAway = b.awayFromSea(wf, sx, sz + oz);
            float oceanCut = Smooth(0.5f, 3.5f, seaD);
            return Mathf.Lerp(seamAway * oceanCut, baseFade, Smooth(0f, 7f, distOut));
        }


        private struct IcePattern
        {
            public float cracks, bubbles, snow;
        }

        private sealed class ChunkCtx
        {
            public WaterTile c;
            public int w, h;
            public readonly Dictionary<(Material, float), OpenLayer> layers = new();
            public bool[] near, ours, mov, still, marsh;
            public byte[] flav;
            public float[] dist, deep, sea, open, ice, marshD, marshR, alongC, sizeC, caveF, pond, swamp, lakeScale;
            public IcePattern[] icePattern;
            public List<PondSprite> pondSprites;
            public List<int> rockSites;
            public float pondDuckweed;
            public float[] rockWeights;
            public Color32 rockTint;
            public int rockParts;
            public (Material, Material, Material, Material, Material) rockMaterials;
            public float[] flowWarp;
            public bool anyMov, anyStill, anyMarsh, anySpring, anyTox, anyFrozen;
        }

        private delegate float AlphaFn(float d, bool marsh, bool moving);
        private delegate Vector2 UvFn(int vi, float x, float z);
        private delegate Color32 ColFn(int vi, float d, float x, float z);
        private delegate float PatchFn(int vi, float x, float z);

        private float yBase, ySteam, cold, arid, swampBiome, duckweed;
        private Vector2 wind, windTwo, gustOne, gustTwo, lwMeanFlow;
        private bool doShores, doFlow, doRocks, doLakes, doPonds, doSprings, doToxic, doIce, floraClimate;
        private object bwf;
        private float[] bNat;
        private Color32 stoneTint;

        private static readonly Color32 WetColor = ReadRiverColor(nameof(WetColor));
        private static readonly Color32 ToxicWetColor = ReadRiverColor(nameof(ToxicWetColor));
        private static readonly Color32 ShallowsColor = ReadRiverColor(nameof(ShallowsColor));
        private static readonly Color32 DesertSandColor = ReadRiverColor(nameof(DesertSandColor));
        private static readonly Color32 RiverShallowsColor = ReadRiverColor(nameof(RiverShallowsColor));
        private static readonly Color32 SiltColor = ReadRiverColor("SiltColor");
        private static readonly Color32 SparkleColor = ReadRiverColor(nameof(SparkleColor));
        private static readonly Color32 FoamColor = ReadRiverColor(nameof(FoamColor));
        private static readonly Color32 RippleColor = ReadRiverColor(nameof(RippleColor));
        private static readonly Color32 ToxicRippleColor = ReadRiverColor(nameof(ToxicRippleColor));
        private static readonly Color32 DuckweedColor = ReadRiverColor(nameof(DuckweedColor));
        private static readonly Color32 MarshMudColor = ReadRiverColor(nameof(MarshMudColor));
        private static readonly Color32 SwampWoodColor = ReadRiverColor("SwampWoodColor");
        private static readonly Color32 PondLeafGreen = ReadRiverColor("PondLeafGreen");
        private static readonly Color32 PondLeafBrown = ReadRiverColor("PondLeafBrown");
        private static readonly Color32 AutumnLeafYellow = ReadRiverColor("AutumnLeafYellow");
        private static readonly Color32 AutumnLeafOrange = ReadRiverColor("AutumnLeafOrange");
        private static readonly Color32 CrackColor = ReadRiverColor(nameof(CrackColor));
        private static readonly Color32 SnowColor = ReadRiverColor(nameof(SnowColor));
        private static readonly Color32 CrustColor = ReadRiverColor(nameof(CrustColor));
        private static readonly Color32 RimNearColor = ReadRiverColor(nameof(RimNearColor));
        private static readonly Color32 SteamColor = ReadRiverColor(nameof(SteamColor));
        private static readonly Color32 ToxicEdgeColor = ReadRiverColor(nameof(ToxicEdgeColor));
        private static readonly Color32 ToxicCrustColor = ReadRiverColor(nameof(ToxicCrustColor));
        private static readonly Func<Map, float> Aridity = BindMeshHelper<Func<Map, float>>("Aridity");

        private object detachedRiverLayer;
        private FieldInfo detachedRiverWidth, detachedRiverAridity;
        private AlphaFn WetAlpha, ShallowsAlpha, VeilAlpha, IceBodyAlpha, IceFlowAlpha, RiverCracksAlpha, LakeCracksAlpha;
        private Func<float, bool, Color32> IceColor;

        private void SetRiverAlphaWidth()
        {
            if (detachedRiverLayer == null)
            {
                Type type = GenTypes.GetTypeInAnyAssembly("RimWorldRivers.SectionLayer_Rivers");
                Section section = map.mapDrawer.SectionAt(fr.Cell(0, 0));
                detachedRiverLayer = Activator.CreateInstance(type, section);
                detachedRiverWidth = AccessTools.Field(type, "halfWidth")
                    ?? throw new MissingFieldException(type.FullName, "halfWidth");
                detachedRiverAridity = AccessTools.Field(type, "arid")
                    ?? throw new MissingFieldException(type.FullName, "arid");
                T Bind<T>(string name) where T : Delegate =>
                    AccessTools.Method(type, name).CreateDelegate<T>(detachedRiverLayer);
                WetAlpha = Bind<AlphaFn>(nameof(WetAlpha));
                ShallowsAlpha = Bind<AlphaFn>(nameof(ShallowsAlpha));
                VeilAlpha = Bind<AlphaFn>(nameof(VeilAlpha));
                IceBodyAlpha = Bind<AlphaFn>(nameof(IceBodyAlpha));
                IceFlowAlpha = Bind<AlphaFn>(nameof(IceFlowAlpha));
                RiverCracksAlpha = Bind<AlphaFn>(nameof(RiverCracksAlpha));
                LakeCracksAlpha = Bind<AlphaFn>(nameof(LakeCracksAlpha));
                IceColor = Bind<Func<float, bool, Color32>>(nameof(IceColor));
            }
            detachedRiverWidth.SetValue(detachedRiverLayer, halfWidth);
            detachedRiverAridity.SetValue(detachedRiverLayer, arid);
        }

        private void PrepareBuild()
        {
            yBase = Altitudes.AltitudeFor(AltitudeLayer.TerrainScatter);
            ySteam = Altitudes.AltitudeFor(AltitudeLayer.MoteOverhead);
            float temperature = map.TileInfo.temperature;
            cold = 1f - Mathf.InverseLerp(0f, 20f, temperature);
            arid = Aridity(map);
            SetRiverAlphaWidth();
            string bName = map.Biome?.defName ?? "";
            swampBiome = (bName.Contains("Swamp") || bName.Contains("Bog") || bName.Contains("Marsh")) ? 1f : 0f;
            floraClimate = temperature >= 4f && arid < 0.75f;
            wind = b.windDirectionFor(map);
            float spread = Mathf.Lerp(6f, 18f, Noise.Hash(0, 0, snap.seed));
            windTwo = Turn(wind, spread);
            gustOne = Turn(wind, -spread * 0.5f);
            gustTwo = Turn(wind, spread * 0.5f);
            doShores = b.setShores();
            doFlow = b.setFlow();
            doRocks = b.setRocks();
            doLakes = b.setLakes();
            doPonds = b.setPonds();
            doSprings = b.setSprings();
            doToxic = b.setToxic();
            doIce = b.setIce();
            duckweed = b.setDuckweed();
            bwf = b.waterFieldPeek(map);
            bNat = bwf != null ? b.wfAlong?.GetValue(bwf) as float[] : null;
            lwMeanFlow = bwf != null ? b.meanFlow(bwf) : flowDir;
            stoneTint = ResolveStoneTint();
        }

        internal void WarmUp()
        {
            if (built || !Active || b.Body == null) return;
            try
            {
                BuildChunkMeshes();
                settingsSig = SettingsSignature();
                PrepareBuild();
                if (bwf == null) { DisposeChunks(); built = false; return; }
                for (int i = 0; i < chunks.Length; i++)
                {
                    initialized[i] = true; initializedCount++;
                    hasWater[i] = AnyWaterNear(chunks[i]);
                    if (!hasWater[i]) continue;
                    chunkIceSig[i] = IceSignature(chunks[i]);
                    riverChunks[i] = BuildChunk(chunks[i], chunkIceSig[i]);
                }
            }
            catch (Exception e)
            {
                DisposeChunks();
                built = false;
                if (BtbLog.Benchmark) BtbLog.WarnOnce("Deferring Living Waters until first draw.", e);
            }
        }

        private void BuildChunkMeshes()
        {
            DisposeChunks();
            built = true;
            riverChunks = new RiverChunk[chunks.Length];
            initialized = new bool[chunks.Length];
            hasWater = new bool[chunks.Length];
            chunkIceSig = new long[chunks.Length];
            wordStride = (domW + 31) >> 5;
            frozenStamp = new int[wordStride * domH];
            frozenBits = new uint[frozenStamp.Length];
            checkedEpoch = new int[chunks.Length];
            iceEpoch = dirtyCursor = 0;
            pendingEpoch = false;
            sampledIce = cov.iceVersion;
            initializedCount = 0;
            if (Diag) { PrepareBuild(); LogDiagnostics(); }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void RebuildOneDirtyChunk(float x0, float z0, float x1, float z1)
        {
            for (int step = 0; step < chunks.Length; step++)
            {
                int ci = (dirtyCursor + step) % chunks.Length;
                if (!hasWater[ci] || checkedEpoch[ci] == iceEpoch) continue;
                WaterTile c = chunks[ci];
                if (c.bMaxX < x0 || c.bMinX > x1 || c.bMaxZ < z0 || c.bMinZ > z1) continue;
                checkedEpoch[ci] = iceEpoch;
                long sig = IceSignature(c);
                if (sig == chunkIceSig[ci]) continue;
                pendingEpoch = true;
                dirtyCursor = ci + 1;
                try
                {
                    PrepareBuild();
                    var next = BuildChunk(c, sig, riverChunks[ci]);
                    ResetWide(true);
                    DisposeChunk(ci);
                    riverChunks[ci] = next;
                    chunkIceSig[ci] = sig;
                }
                catch (Exception e)
                {
                    failed = true;
                    BtbLog.WarnOnce("Living Waters exterior rebuild failed.", e);
                    DisposeChunks();
                }
                return;
            }
            pendingEpoch = false;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private ChunkCtx FillCorners(WaterTile c, ChunkCtx previous, bool anyFrozen)
        {
            int w = c.maxX - c.minX + 2;
            int h = c.maxZ - c.minZ + 2;
            if (previous != null)
            {
                ComputeChunkIce(previous, anyFrozen);
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                    {
                        int x = c.minX + i, z = c.minZ + j, v = j * w + i;
                        if (bwf != null && IsSeamCorner(x, z) && b.oursNear != null)
                        {
                            previous.open[v] = b.notFrozen(bwf, x, z + fr.originZ);
                            previous.ice[v] = b.iceCorner(bwf, x, z + fr.originZ);
                        }
                        previous.near[v] = previous.dist[v] > -2.6f || previous.marshR[v] < 2.5f ||
                            previous.open[v] < 1f || previous.ice[v] > -1.2f;
                    }
                return previous;
            }
            int count = w * h;
            var k = new ChunkCtx
            {
                near = new bool[count], ours = new bool[count], mov = new bool[count], still = new bool[count], marsh = new bool[count],
                flav = new byte[count],
                dist = new float[count], deep = new float[count], sea = new float[count], open = new float[count], ice = new float[count],
                marshD = new float[count], marshR = new float[count], alongC = new float[count], sizeC = new float[count], caveF = new float[count],
                pond = new float[count], swamp = new float[count], lakeScale = new float[count],
            };
            k.c = c; k.w = w; k.h = h;
            k.anyMov = k.anyStill = k.anyMarsh = k.anySpring = k.anyTox = false;
            ComputeChunkIce(k, anyFrozen);
            int wx = snap.widthX, wz = snap.widthZ, oz = fr.originZ;
            object wf = bwf;
            for (int j = 0; j < h; j++)
            {
                int lz = c.minZ + j;
                for (int i = 0; i < w; i++)
                {
                    int lx = c.minX + i;
                    int vi = j * w + i;
                    float ext, roofRaw, marshyRaw;
                    if (wf != null && IsSeamCorner(lx, lz) && b.oursNear != null)
                    {
                        int mx = lx, mz = lz + oz;
                        k.ours[vi] = b.oursNear(wf, mx, mz);
                        k.mov[vi] = b.movingNear(wf, mx, mz);
                        k.still[vi] = b.stillNear(wf, mx, mz);
                        k.marsh[vi] = b.marshNear(wf, mx, mz);
                        k.flav[vi] = b.flavorNear(wf, mx, mz);
                        k.dist[vi] = CornerDist(lx, lz);
                        k.deep[vi] = CornerDeep(lx, lz);
                        k.sea[vi] = b.awayFromSea != null ? b.awayFromSea(wf, mx, mz) : 1f;
                        k.open[vi] = b.notFrozen(wf, mx, mz);
                        k.ice[vi] = b.iceCorner(wf, mx, mz);
                        k.marshD[vi] = b.marshCorner(wf, mx, mz);
                        k.marshR[vi] = b.marshReach(wf, mx, mz);
                        k.alongC[vi] = b.alongCorner != null ? b.alongCorner(wf, mx, mz) : 0f;
                        ext = b.lakeExtentNear(wf, mx, mz);
                        roofRaw = b.caveNear(wf, mx, mz);
                        marshyRaw = b.swampNear(wf, mx, mz);
                    }
                    else
                    {
                        bool o = false, mv = false, st = false, ms = false;
                        byte fl = FlavNormal;
                        for (int dz = -2; dz <= 1; dz++)
                            for (int dx = -2; dx <= 1; dx++)
                            {
                                int x = lx + dx + wx, z = lz + dz + wz;
                                if ((uint)x >= (uint)domW || (uint)z >= (uint)domH) continue;
                                int idx = z * domW + x;
                                byte kd = kind[idx];
                                if (kd != KindLand && kd != KindOcean && flavor[idx] > fl) fl = flavor[idx];
                                if (dx < -1 || dz < -1 || dx > 0 || dz > 0) continue;
                                if (kd == KindMoving) { o = true; mv = true; }
                                else if (kd == KindStill) { o = true; st = true; }
                                else if (kd == KindMarsh) ms = true;
                            }
                        k.ours[vi] = o; k.mov[vi] = mv; k.still[vi] = st; k.marsh[vi] = ms; k.flav[vi] = fl;
                        k.dist[vi] = CornerDist(lx, lz);
                        k.deep[vi] = CornerDeep(lx, lz);
                        k.sea[vi] = AwaySeaAt(lx, lz, CornerSea(lx, lz), wf, oz);
                        k.marshD[vi] = CornerMarsh(lx, lz);
                        k.marshR[vi] = CornerMarshReach(lx, lz);
                        k.alongC[vi] = mv ? CornerAlongExt(lx, lz, bNat) : 0f;
                        int body = LakeNear(lx, lz);
                        ext = body > 0 ? bodyExt[body] : 0f;
                        roofRaw = body > 0 ? bodyRoof[body] : 0f;
                        marshyRaw = body > 0 ? bodyMarsh[body] : 0f;
                    }
                    float caveF = Smooth(0.55f, 0.85f, roofRaw);
                    float sizeC = Smooth(20f, 40f, ext);
                    k.caveF[vi] = caveF;
                    k.sizeC[vi] = sizeC;
                    k.pond[vi] = (1f - sizeC) * (1f - caveF);
                    k.swamp[vi] = Mathf.Max(swampBiome, Smooth(0.75f, 0.95f, marshyRaw)) * (1f - caveF);
                    k.lakeScale[vi] = Mathf.Lerp(0.45f, 1f, Smooth(25f, 90f, ext));
                    bool n = k.dist[vi] > -2.6f || k.marshR[vi] < 2.5f || k.open[vi] < 1f || k.ice[vi] > -1.2f;
                    k.near[vi] = n;
                    if (!n) continue;
                    if (k.mov[vi]) k.anyMov = true;
                    if (k.still[vi]) k.anyStill = true;
                    if (k.marshR[vi] < 2.5f) k.anyMarsh = true;
                    if (k.flav[vi] == FlavSpring) k.anySpring = true;
                    if (k.flav[vi] == FlavToxic) k.anyTox = true;
                }
            }
            return k;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void ComputeChunkIce(ChunkCtx k, bool anyFrozen, int margin = IceProbe)
        {
            WaterTile c = k.c;
            int w = k.w, h = k.h;
            k.anyFrozen = anyFrozen;
            if (!anyFrozen)
            {
                for (int i = 0; i < w * h; i++) { k.open[i] = 1f; k.ice[i] = -5.5f; }
                return;
            }
            int x0 = c.minX - 1 - margin, z0 = c.minZ - 1 - margin;
            int ww = (c.maxX + 1) - (c.minX - 1) + 1 + 2 * margin;
            int wh = (c.maxZ + 1) - (c.minZ - 1) + 1 + 2 * margin;
            int wn = ww * wh;
            const int side = ExteriorRenderer.ChunkSize + 3 + 2 * IceMargin;
            var fz = iceFrozen ??= new bool[side * side];
            var a = iceIn ??= new float[side * side];
            var o = iceOut ??= new float[side * side];
            Array.Clear(fz, 0, wn);
            Array.Clear(a, 0, wn);
            Array.Fill(o, 6f, 0, wn);
            int left = x0 + snap.widthX, bottom = z0 + snap.widthZ;
            int first = Math.Max(0, left), last = Math.Min(domW - 1, left + ww - 1);
            int end = Math.Min(domH, bottom + wh);
            for (int row = Math.Max(0, bottom); row < end; row++)
                for (int word = first >> 5; word <= last >> 5; word++)
                {
                    uint bits = FrozenWord(word, row);
                    if (word == first >> 5) bits &= uint.MaxValue << (first & 31);
                    if (word == last >> 5) bits &= uint.MaxValue >> (31 - (last & 31));
                    int offset = (row - bottom) * ww + word * 32 - left;
                    while (bits != 0)
                    {
                        int wi = offset + System.Numerics.BitOperations.TrailingZeroCount(bits);
                        bits &= bits - 1;
                        fz[wi] = true;
                        a[wi] = 32f;
                        o[wi] = 0f;
                    }
                }
            Chamfer(a, ww, wh);
            if (margin < IceMargin)
                for (int j = margin - 2; j < wh - margin + 2; j++)
                    for (int i = margin - 2; i < ww - margin + 2; i++)
                        if (a[j * ww + i] >= margin - 2)
                        {
                            ComputeChunkIce(k, true, IceMargin);
                            return;
                        }
            Chamfer(o, ww, wh);
            for (int wi = 0; wi < wn; wi++) a[wi] = fz[wi] ? a[wi] - 0.5f : 0.5f - o[wi];
            Blur3(a, o, ww, wh);
            Blur3(a, o, ww, wh);
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int a0 = (j + margin) * ww + i + margin, a1 = a0 + ww;
                    float sum = a[a0] + a[a0 + 1] + a[a1] + a[a1 + 1];
                    bool fr0 = fz[a0] | fz[a0 + 1] | fz[a1] | fz[a1 + 1];
                    int vi = j * w + i;
                    k.ice[vi] = sum * 0.25f;
                    k.open[vi] = fr0 ? 0f : 1f;
                }
        }

        private sealed class OpenLayer
        {
            public readonly List<(ushort index, byte alpha)> support = new();
            public byte[] last;
            public DrawPart part;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private RiverChunk BuildChunk(WaterTile c, long signature, RiverChunk old = null)
        {
            usedAccumulators = 0;
            ChunkCtx k = FillCorners(c, old?.context, signature != 17);
            var rc = new RiverChunk { context = k, minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ };
            int oz = fr.originZ;

            void Emit(Material mat, float y, int mode, int flavFilter, AlphaFn alphaAt, UvFn uvAt, ColFn colAt, PatchFn patch = null, bool ice = false)
            {
                OpenLayer layer = null;
                if (!ice && mat != null && !k.layers.TryGetValue((mat, y), out layer))
                    k.layers.Add((mat, y), layer = new OpenLayer());
                DrawPart dp = BuildLayer(k, y, mat, mode, flavFilter, alphaAt, uvAt, colAt, patch, layer);
                if (layer != null)
                {
                    if (old != null && dp.mesh != null && dp.mesh == layer.part.mesh)
                    {
                        for (int i = 0; i < old.parts.Count; i++)
                            if (ReferenceEquals(old.parts[i].mesh, dp.mesh)) { old.parts.RemoveAt(i); break; }
                    }
                    layer.part = dp;
                }
                if (dp.mesh == null) return;
                rc.parts.Add(dp);
                if (ice) rc.iceParts++;
            }

            Color32 Water(int vi, float d) => LwWaterColor(d, k.mov[vi], k.deep[vi], cold, k.flav[vi], arid, k.pond[vi], k.caveF[vi], k.swamp[vi]);
            Vector2 FlowUv(int vi, float x, float z, float wavelength, float width, float jitter = 2f)
            {
                k.flowWarp ??= new float[k.w * k.h];
                ref float offset = ref k.flowWarp[vi];
                if (offset == 0f) offset = Noise.Value(x / 24f, z / 24f, snap.seed) - 0.5f;
                return new Vector2(k.alongC[vi] / wavelength, (k.dist[vi] + offset * jitter) / width);
            }

            float Surface(int slot) => yBase + slot * 0.00025f;
            const float SurfacePeriod = 48f;
            const float DetailPeriod = 16f;
            Vector2 SurfaceUv(int vi, float x, float z) => new Vector2(x, z) / SurfacePeriod;
            Vector2 DetailUv(int vi, float x, float z) => new Vector2(x, z) / DetailPeriod;
            Vector2 WaveUv(Vector2 direction, float x, float z, float length, int band) =>
                LakeUv(direction, x, z, length, length / 8f, (snap.seed & 1023) + band);
            float LakeExposure(int vi) => k.sizeC[vi] * (1f - k.caveF[vi]);
            Color32 CrestTint(int vi) => k.flav[vi] == FlavToxic ? ToxicRippleColor : RippleColor;

            if (doShores)
            {
                Emit(b.Wet, Surface(-2), ModeAny, -2, WetAlpha, DetailUv,
                    (vi, d, x, z) => k.flav[vi] == FlavToxic ? ToxicWetColor : WetColor, (vi, x, z) => WetPatch(x, z));
                Emit(b.Body, Surface(0), ModeAny, -1, BodyAlpha, SurfaceUv, (vi, d, x, z) => Water(vi, d));
                Color32 sand = Color32.Lerp(ShallowsColor, DesertSandColor, arid);
                Emit(b.Shallows, Surface(4), ModeAny, FlavNormal, ShallowsAlpha, DetailUv,
                    (vi, d, x, z) => k.mov[vi] ? RiverShallowsColor : sand,
                    (vi, x, z) => ShallowsPatch(x, z) * (1f - k.caveF[vi]));
                if (k.anyMov)
                    Emit(b.Silt, Surface(3), ModeMoving, FlavNormal, BodyAlpha, SurfaceUv, (vi, d, x, z) => SiltColor);
            }

            if (doPonds)
            {
                if (k.anyStill)
                {
                    Emit(b.PondBody, Surface(2), ModeStill, FlavNormal, PondBodyAlpha, SurfaceUv,
                        (vi, d, x, z) => LwWaterColor(d, false, k.deep[vi], cold, k.flav[vi], arid, 1f, 0f, k.swamp[vi]),
                        (vi, x, z) => k.pond[vi]);
                    Emit(b.PondSheen, Surface(10), ModeStill, FlavNormal, PondSheenAlpha,
                        (vi, x, z) => WaveUv(wind, x, z, 24f, 1),
                        (vi, d, x, z) => SparkleColor, (vi, x, z) => k.pond[vi]);
                }
                if (anyMarshDomain && k.anyMarsh)
                {
                    Emit(b.MarshMud, Surface(-3), ModeMarsh, -1, MarshMudAlpha, DetailUv,
                        (vi, d, x, z) => MarshMudColor, (vi, x, z) => MarshShare(k.marshR[vi]) * WetPatch(x, z));
                    Emit(b.MarshBody, Surface(-1), ModeMarsh, -1, MarshBodyAlpha, SurfaceUv,
                        (vi, d, x, z) => MarshColor(d, cold, x, z), (vi, x, z) => MarshShare(k.marshR[vi]));
                }
                if (duckweed > 0f)
                {
                    if (k.anyStill)
                    {
                        Emit(b.PondWeed, Surface(55), ModeStill, FlavNormal, PondWeedAlpha, DetailUv,
                            (vi, d, x, z) => DuckweedColor, (vi, x, z) => k.pond[vi] * WeedPatch(x, z, duckweed));
                        Emit(b.Duckweed, Surface(54), ModeStill, FlavNormal, DuckweedAlpha, DetailUv,
                            (vi, d, x, z) => DuckweedTone(x, z), (vi, x, z) => k.swamp[vi] * DuckweedField(x, z, duckweed));
                    }
                    if (anyMarshDomain && k.anyMarsh)
                        Emit(b.MarshWeed, Surface(53), ModeMarsh, -1, MarshWeedAlpha, DetailUv,
                            (vi, d, x, z) => DuckweedTone(x, z),
                            (vi, x, z) => MarshShare(k.marshR[vi]) * MarshWeedField(x, z, duckweed));
                }
                PrintPondSprites(k, rc);
            }

            void MineralEdge(Material mat, byte subtype, int slot, Color32 tint, float center, float width)
            {
                float Coverage(float distance, bool marsh, bool moving)
                {
                    float edge = Mathf.Clamp01(1f - Mathf.Abs(distance - center) / width);
                    return edge * edge;
                }
                Emit(mat, Surface(slot), ModeAny, subtype, Coverage, DetailUv, (vi, d, x, z) => tint);
            }

            if (doSprings && k.anySpring)
            {
                Emit(b.SpringBody, Surface(5), ModeAny, FlavSpring, BodyAlpha, SurfaceUv, (vi, d, x, z) => Water(vi, d));
                MineralEdge(b.SpringCrust, FlavSpring, 6, CrustColor, 0f, 1.5f);
                MineralEdge(b.SpringRim, FlavSpring, 7, RimNearColor, 0.75f, 1.5f);

                void Steam(Material mat, int band, Vector2 direction)
                {
                    DrawPart part = BuildLayer(k, ySteam + (Surface(band) - yBase), mat, ModeAny, FlavSpring,
                        (d, ms, mv) => Mathf.SmoothStep(0f, 0.5f, Mathf.InverseLerp(0f, 2f, d)),
                        (vi, x, z) => WaveUv(direction, x, z, 24f, band), (vi, d, x, z) => SteamColor, null);
                    if (part.mesh != null) rc.steamParts.Add(part);
                }

                Steam(b.SteamOne, 0, wind);
                Steam(b.SteamTwo, 2, windTwo);
            }

            if (doToxic && k.anyTox)
            {
                MineralEdge(b.ToxicEdge, FlavToxic, 8, ToxicEdgeColor, 0f, 2f);
                MineralEdge(b.ToxicCrust, FlavToxic, 9, ToxicCrustColor, 0.5f, 1f);
            }

            if (doLakes && k.anyStill)
            {
                void Wave(Material mat, int slot, Vector2 dir, bool gust, PatchFn variation)
                {
                    float span = gust ? 32f : 16f;
                    Emit(mat, Surface(slot), ModeStill, -2, gust ? GustAlpha : RippleAlpha,
                        (vi, x, z) => WaveUv(dir, x, z, span * k.lakeScale[vi], slot),
                        (vi, d, x, z) => gust ? Water(vi, d) : CrestTint(vi),
                        (vi, x, z) => variation(vi, x, z) * LakeExposure(vi));
                }

                Wave(b.RippleOne, 12, wind, false, (vi, x, z) => RipplePatchOne(x, z));
                Wave(b.RippleTwo, 13, windTwo, false, (vi, x, z) => RipplePatchTwo(x, z));
                Wave(b.GustOne, 14, gustOne, true, (vi, x, z) => 1f);
                Wave(b.GustTwo, 15, gustTwo, true, (vi, x, z) => 1f);
            }

            if (doIce && k.anyFrozen)
            {
                icyCount = 0;
                for (int vi = 0; vi < k.w * k.h; vi++)
                {
                    if (k.open[vi] >= 1f || !k.near[vi] || k.sea[vi] <= 0f) continue;
                    icyCorners[icyCount++] = vi;
                    k.icePattern ??= new IcePattern[k.w * k.h];
                    ref IcePattern pattern = ref k.icePattern[vi];
                    if (pattern.cracks > 0f) continue;
                    float x = c.minX + vi % k.w, z = c.minZ + vi / k.w + oz;
                    pattern.cracks = CrackPatch(x, z);
                    pattern.bubbles = BubblePatch(x, z);
                    pattern.snow = SnowPatch(x, z);
                }
                Vector2 mf = lwMeanFlow;
                PatchFn onIce = (vi, x, z) => IceEnvelope(k.ice[vi]);
                Emit(b.IceBody, Surface(36), ModeIce, -1, IceBodyAlpha,
                    (vi, x, z) => k.mov[vi] ? FlowUv(vi, x, z, 24f, 12f, 0.5f) : DetailUv(vi, x, z),
                    (vi, d, x, z) => IceColor(d, k.mov[vi]), onIce, true);
                Emit(b.IceFlow, Surface(37), ModeIce, -1, IceFlowAlpha, (vi, x, z) => FlowUv(vi, x, z, 12f, 8f), (vi, d, x, z) => SparkleColor, onIce, true);
                Emit(b.IceCracksRiver, Surface(38), ModeIce, -1, RiverCracksAlpha,
                    (vi, x, z) => new Vector2((x * mf.x + z * mf.y) / (2f * DetailPeriod), (-x * mf.y + z * mf.x) / DetailPeriod),
                    (vi, d, x, z) => CrackColor, (vi, x, z) => onIce(vi, x, z) * k.icePattern[vi].cracks, true);
                Emit(b.IceCracks, Surface(40), ModeIce, -1, LakeCracksAlpha, DetailUv,
                    (vi, d, x, z) => CrackColor, (vi, x, z) => onIce(vi, x, z) * k.icePattern[vi].cracks, true);
                Emit(b.Bubbles, Surface(42), ModeIce, -1, BubblesAlpha, DetailUv,
                    (vi, d, x, z) => CrackColor, (vi, x, z) => onIce(vi, x, z) * k.icePattern[vi].bubbles, true);
                Emit(b.Snow, Surface(44), ModeIce, -1, SnowAlpha, DetailUv,
                    (vi, d, x, z) => SnowColor, (vi, x, z) => onIce(vi, x, z) * k.icePattern[vi].snow, true);
                Emit(b.IceRim, Surface(46), ModeIce, -1, RimAlpha, DetailUv,
                    (vi, d, x, z) => SnowColor, (vi, x, z) => RimEnvelope(k.ice[vi]), true);
            }

            if (doFlow && k.anyMov)
            {
                Emit(b.SparkleOne, Surface(16), ModeMoving, -1, SparkleAlphaOne, (vi, x, z) => FlowUv(vi, x, z, 12f, 8f),
                    (vi, d, x, z) => SparkleColor, (vi, x, z) => SparklePatchOne(x, z));
                Emit(b.SparkleTwo, Surface(18), ModeMoving, -1, SparkleAlphaTwo, (vi, x, z) => FlowUv(vi, x, z, 12f, 8f),
                    (vi, d, x, z) => SparkleColor, (vi, x, z) => SparklePatchTwo(x, z));
                Emit(b.Veil, Surface(20), ModeMoving, -1, VeilAlpha, (vi, x, z) => FlowUv(vi, x, z, 24f, 12f), (vi, d, x, z) => Water(vi, d));
            }

            if (doRocks && k.anyMov)
                BuildChunkRocks(c, rc, old, yBase, oz, bwf, stoneTint, FoamColor);

            return rc;
        }

        private TerrainDef FloodDefAtCell(int lx, int lz)
        {
            if (!snap.InDomain(lx, lz)) return null;
            int di = snap.Index(lx, lz);
            if (kind[di] != KindLand) return null;
            if (snap.InMap(lx, lz))
            {
                TerrainDef tmp = map.terrainGrid.TempTerrainAt(fr.Cell(lx, lz));
                return tmp != null && (b.isFloodwater != null ? b.isFloodwater(tmp) : tmp.IsWater) ? tmp : null;
            }
            return cov.FloodDefAtIndex(di);
        }

        private long FloodSignature(WaterTile c)
        {
            long h = 17;
            bool any = false;
            for (int lz = c.minZ - 3; lz <= c.maxZ + 3; lz++)
                for (int lx = c.minX - 3; lx <= c.maxX + 3; lx++)
                {
                    TerrainDef fd = FloodDefAtCell(lx, lz);
                    if (fd == null) continue;
                    any = true;
                    h = unchecked((h * 1000003 + lx * 73856093L + lz * 19349663L) * 1000003 + fd.shortHash);
                }
            return any ? (h == 0 ? 1 : h) : 0;
        }

        private Color32 FloodBaseColor(WaterTile tile, out bool nearRiver)
        {
            int cx = (tile.minX + tile.maxX) / 2, cz = (tile.minZ + tile.maxZ) / 2;
            int closestLake = -1, lakeDistance = int.MaxValue, riverDistance = int.MaxValue;
            int reach = 13 + Math.Max(tile.maxX - cx, tile.maxZ - cz);
            for (int z = Math.Max(-snap.widthZ, cz - reach); z <= Math.Min(snap.sizeZ + snap.widthZ - 1, cz + reach); z++)
            for (int x = Math.Max(-snap.widthX, cx - reach); x <= Math.Min(snap.sizeX + snap.widthX - 1, cx + reach); x++)
            {
                int at = snap.Index(x, z), dx = x - cx, dz = z - cz;
                int dist = dx * dx + dz * dz;
                if (kind[at] == KindMoving) riverDistance = Math.Min(riverDistance, dist);
                if (kind[at] == KindStill && flavor[at] == FlavNormal && dist < lakeDistance)
                {
                    closestLake = at;
                    lakeDistance = dist;
                }
            }

            nearRiver = riverDistance != int.MaxValue;
            Color32 river = LwWaterColor(0f, true, -5.5f, cold, FlavNormal, arid, 0f, 0f, 0f);
            if (closestLake < 0) return river;
            int body = lakeBody?[closestLake] ?? 0;
            float cave = Smooth(0.55f, 0.85f, body > 0 ? bodyRoof[body] : 0f);
            float pond = (1f - Smooth(20f, 40f, body > 0 ? bodyExt[body] : 0f)) * (1f - cave);
            float swamp = Math.Max(swampBiome, Smooth(0.75f, 0.95f, body > 0 ? bodyMarsh[body] : 0f)) * (1f - cave);
            Color32 lake = LwWaterColor(0f, false, -5.5f, cold, FlavNormal, arid, pond, cave, swamp);
            return riverDistance == int.MaxValue ? lake : Color32.Lerp(lake, river,
                (lakeDistance + 1f) / (lakeDistance + (float)riverDistance + 2f));
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private FloodChunk BuildFloodChunk(WaterTile c, long sig)
        {
            int gw = c.maxX - c.minX + 7;
            int gh = c.maxZ - c.minZ + 7;
            if (floodGridScratch == null || floodGridScratch.Length < gw * gh)
                floodGridScratch = new TerrainDef[gw * gh];

            for (int dz = 0; dz < gh; dz++)
            {
                int lz = c.minZ - 3 + dz;
                int row = dz * gw;
                for (int dx = 0; dx < gw; dx++)
                    floodGridScratch[row + dx] = FloodDefAtCell(c.minX - 3 + dx, lz);
            }

            Color32 baseTint = FloodBaseColor(c, out bool nearRiver);

            int w = c.maxX - c.minX + 2;
            int h = c.maxZ - c.minZ + 2;
            int oz = fr.originZ;
            var alpha = layerAlpha;
            var tint = floodTintScratch ??= new Color32[CornerCapacity];
            Array.Clear(alpha, 0, w * h);
            var rows = activeRows;
            Array.Clear(rows, 0, h);
            bool any = false;

            for (int k = 0; k < h; k++)
            {
                int lz = c.minZ + k;
                for (int l = 0; l < w; l++)
                {
                    int lx = c.minX + l;
                    int vi = k * w + l;
                    int mass = 0, nearest = int.MaxValue;
                    TerrainDef bestDef = null;
                    for (int rz = 0; rz < FloodStencil.Length; rz++)
                    for (int rx = 0; rx < FloodStencil.Length; rx++)
                    {
                        TerrainDef wet = floodGridScratch[(k + rz) * gw + l + rx];
                        if (wet == null) continue;
                        mass += FloodStencil[rx] * FloodStencil[rz];
                        int dx = 2 * rx - 5, dz = 2 * rz - 5;
                        int distance = dx * dx + dz * dz;
                        if (distance >= nearest) continue;
                        nearest = distance;
                        bestDef = wet;
                    }
                    if (mass == 0) continue;
                    float opacity = nearest <= 2 ? 1f : Mathf.SmoothStep(0f, 1f, mass / 358.4f);
                    byte ab = (byte)Mathf.RoundToInt(opacity * 0.94f * 255f);
                    if (ab == 0) continue;
                    alpha[vi] = ab;
                    ulong mask = l == 0 ? 1UL : 1UL << (l - 1);
                    if (l < w - 1) mask |= 1UL << l;
                    rows[k] |= mask;
                    any = true;

                    Color32 col = baseTint;
                    if (bestDef != null)
                    {
                        byte bf = b.flavorOf != null ? b.flavorOf(bestDef) : FlavorOf(bestDef, KindOf(b, bestDef));
                        if (KindOf(b, bestDef) == KindMarsh)
                            col = MarshColor(1f, cold, lx, lz + oz);
                        else if (bf != FlavNormal)
                            col = LwWaterColor(0f, false, -5.5f, cold, bf, arid, 0f, 0f, 0f);
                    }
                    tint[vi] = col;
                }
            }

            var fc = new FloodChunk { minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ, sig = sig };
            if (!any) return fc;

            DrawPart EmitFloodQuads(Material mat, float y, bool silt)
            {
                if (mat == null) return default;
                var vIdx = layerIndex;
                Array.Fill(vIdx, -1, 0, w * h);
                var verts = packedLayer ??= new WaterVertex[CornerCapacity];
                var tris = packedIndices ??= new ushort[6 * ExteriorRenderer.ChunkSize * ExteriorRenderer.ChunkSize];
                int vertexCount = 0, indexCount = 0;
                int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;

                ushort GetVert(int at, int lx, int lz)
                {
                    if (vIdx[at] >= 0) return (ushort)vIdx[at];
                    float pz = lz + oz;
                    int id = vertexCount++;
                    vIdx[at] = id;
                    minX = Math.Min(minX, lx); maxX = Math.Max(maxX, lx);
                    minZ = Math.Min(minZ, lz); maxZ = Math.Max(maxZ, lz);
                    Color32 cc = silt ? SiltColor : tint[at];
                    cc.a = alpha[at];
                    verts[id] = new WaterVertex { position = new Vector3(lx, y, lz + shiftZ),
                        color = cc, uv = new Vector4(lx / 40f, pz / 40f, 0f, 0f) };
                    return (ushort)id;
                }

                for (int j = 0; j < h - 1; j++)
                {
                    int lz = c.minZ + j;
                    int r = j * w;
                    for (ulong mask = rows[j] | rows[j + 1]; mask != 0; mask &= mask - 1)
                    {
                        int i = System.Numerics.BitOperations.TrailingZeroCount(mask);
                        int lx = c.minX + i;
                        if (snap.InMap(lx, lz) || !snap.InDomain(lx, lz) || snap.rock[snap.Index(lx, lz)] != 0) continue;
                        int i0 = r + i, i1 = i0 + 1, i2 = i0 + w, i3 = i2 + 1;
                        if (alpha[i0] == 0 && alpha[i1] == 0 && alpha[i2] == 0 && alpha[i3] == 0) continue;
                        ushort v0 = GetVert(i0, lx, lz), v2 = GetVert(i2, lx, lz + 1);
                        ushort v3 = GetVert(i3, lx + 1, lz + 1), v1 = GetVert(i1, lx + 1, lz);
                        tris[indexCount++] = v0; tris[indexCount++] = v2; tris[indexCount++] = v3;
                        tris[indexCount++] = v0; tris[indexCount++] = v3; tris[indexCount++] = v1;
                    }
                }
                if (indexCount == 0) return default;
                var mesh = new Mesh { name = silt ? "BTB_LW_FloodSilt" : "BTB_LW_FloodBody" };
                var bounds = new Bounds(new Vector3(minX, y, minZ + shiftZ), Vector3.zero);
                bounds.Encapsulate(new Vector3(maxX, y, maxZ + shiftZ));
                UploadLayer(mesh, verts, vertexCount, tris, indexCount, bounds);
                return WaterPart(mesh, mat, shiftZ);
            }

            fc.body = EmitFloodQuads(b.Body, yBase + 0.001f, false);
            if (nearRiver) fc.silt = EmitFloodQuads(b.Silt, yBase + 0.0025f, true);
            return fc;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private DrawPart BuildLayer(ChunkCtx k, float y, Material mat, int mode, int flavFilter, AlphaFn alphaAt, UvFn uvAt, ColFn colAt, PatchFn patch, OpenLayer layer = null)
        {
            if (mat == null) return default;
            if (layer?.last != null)
            {
                int n = 0;
                for (; n < layer.support.Count; n++)
                {
                    var (at, opacity) = layer.support[n];
                    if (!k.near[at] || k.open[at] <= 0f) opacity = 0;
                    else if (k.open[at] < 1f) break;
                    if (layer.last[n] != opacity) break;
                }
                if (n == layer.support.Count) return layer.part;
            }
            WaterTile c = k.c;
            int w = k.w, h = k.h, oz = fr.originZ;
            var alpha = layerAlpha;
            Array.Clear(alpha, 0, w * h);
            var vd = layerDistance;
            bool any = false;
            var rows = activeRows;
            Array.Clear(rows, 0, h);
            void Mark(int i, int j)
            {
                ulong mask = i == 0 ? 1UL : 1UL << (i - 1);
                if (i < w - 1) mask |= 1UL << i;
                rows[j] |= mask;
            }
            if (mode == ModeIce)
            {
                for (int n = 0; n < icyCount; n++)
                {
                    int vi = icyCorners[n], j = vi / w, i = vi - j * w;
                    float weight = k.sea[vi];
                    if (patch != null) weight *= patch(vi, c.minX + i, c.minZ + j + oz);
                    if (weight <= 0f) continue;
                    float d = Mathf.Max(k.dist[vi], k.ice[vi]);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alphaAt(d, k.marsh[vi], k.mov[vi]) * weight * 255f), 0, 255);
                    if (a == 0) continue;
                    alpha[vi] = a;
                    vd[vi] = d;
                    Mark(i, j);
                    any = true;
                }
            }
            else if (layer?.last == null)
            {
                for (int j = 0; j < h; j++)
                {
                    float pz = c.minZ + j + oz;
                    for (int i = 0; i < w; i++)
                    {
                        int vi = j * w + i;
                        if (layer == null && !k.near[vi]) continue;
                        bool mv = k.mov[vi];
                        float d = mode == ModeMarsh ? k.marshD[vi] : k.dist[vi];
                        bool sel;
                        switch (mode)
                        {
                            case ModeMarsh: sel = k.marshR[vi] < 2.5f; break;
                            case ModeStill: sel = k.still[vi] && !mv; break;
                            case ModeMoving: sel = mv; break;
                            default: sel = k.ours[vi] || d < 0f; break;
                        }
                        if (sel && flavFilter != -1) sel = flavFilter == -2 ? k.flav[vi] != FlavSpring : k.flav[vi] == flavFilter;
                        if (!sel) continue;
                        float wgt = k.sea[vi] * (layer != null ? 1f : k.open[vi]);
                        if (wgt <= 0f) continue;
                        if (patch != null) wgt *= patch(vi, c.minX + i, pz);
                        if (wgt <= 0f) continue;
                        byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alphaAt(d, k.marsh[vi], mv) * wgt * 255f), 0, 255);
                        if (layer != null)
                        {
                            if (a != 0) layer.support.Add(((ushort)vi, a));
                            continue;
                        }
                        alpha[vi] = a;
                        vd[vi] = d;
                        if (a != 0) { Mark(i, j); any = true; }
                    }
                }
            }
            if (layer != null)
            {
                bool changed = layer.last == null;
                layer.last ??= new byte[layer.support.Count];
                for (int n = 0; n < layer.support.Count; n++)
                {
                    var (vi, a) = layer.support[n];
                    float d = mode == ModeMarsh ? k.marshD[vi] : k.dist[vi];
                    if (!k.near[vi] || k.open[vi] <= 0f) a = 0;
                    else if (k.open[vi] < 1f)
                    {
                        float weight = k.sea[vi] * k.open[vi];
                        if (patch != null) weight *= patch(vi, c.minX + vi % w, c.minZ + vi / w + oz);
                        a = (byte)Mathf.Clamp(Mathf.RoundToInt(alphaAt(d, k.marsh[vi], k.mov[vi]) * weight * 255f), 0, 255);
                    }
                    changed |= layer.last[n] != a;
                    layer.last[n] = alpha[vi] = a;
                    vd[vi] = d;
                    if (a != 0) { Mark(vi % w, vi / w); any = true; }
                }
                if (!changed) return layer.part;
            }
            if (!any) return default;

            var vIdx = layerIndex;
            Array.Fill(vIdx, -1, 0, w * h);
            var verts = packedLayer ??= new WaterVertex[CornerCapacity];
            var tris = packedIndices ??= new ushort[6 * ExteriorRenderer.ChunkSize * ExteriorRenderer.ChunkSize];
            int vertexCount = 0, indexCount = 0;
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;

            ushort GetVert(int at, int lx, int lz)
            {
                if (vIdx[at] >= 0) return (ushort)vIdx[at];
                float pz = lz + oz;
                int id = vertexCount++;
                vIdx[at] = id;
                minX = Math.Min(minX, lx); maxX = Math.Max(maxX, lx);
                minZ = Math.Min(minZ, lz); maxZ = Math.Max(maxZ, lz);
                Color32 cc = alpha[at] != 0 ? colAt(at, vd[at], lx, pz) : new Color32(255, 255, 255, 0);
                cc.a = alpha[at];
                Vector2 uv = uvAt(at, lx, pz);
                verts[id] = new WaterVertex { position = new Vector3(lx, y, lz + shiftZ),
                    color = cc, uv = new Vector4(uv.x, uv.y, 0, 0) };
                return (ushort)id;
            }

            for (int j = 0; j < h - 1; j++)
            {
                int lz = c.minZ + j;
                int r = j * w;
                for (ulong mask = rows[j] | rows[j + 1]; mask != 0; mask &= mask - 1)
                {
                    int i = System.Numerics.BitOperations.TrailingZeroCount(mask);
                    int lx = c.minX + i;
                    if (snap.InMap(lx, lz)) continue;
                    int i0 = r + i, i1 = i0 + 1, i2 = i0 + w, i3 = i2 + 1;
                    ushort v0 = GetVert(i0, lx, lz), v2 = GetVert(i2, lx, lz + 1);
                    ushort v3 = GetVert(i3, lx + 1, lz + 1), v1 = GetVert(i1, lx + 1, lz);
                    tris[indexCount++] = v0; tris[indexCount++] = v2; tris[indexCount++] = v3;
                    tris[indexCount++] = v0; tris[indexCount++] = v3; tris[indexCount++] = v1;
                }
            }
            if (indexCount == 0) return default;

            var mesh = new Mesh { name = "BTB_LW_" + mat.name };
            var bounds = new Bounds(new Vector3(minX, y, minZ + shiftZ), Vector3.zero);
            bounds.Encapsulate(new Vector3(maxX, y, maxZ + shiftZ));
            UploadLayer(mesh, verts, vertexCount, tris, indexCount, bounds);
            return WaterPart(mesh, mat, shiftZ);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct WaterVertex
        {
            public Vector3 position;
            public Color32 color;
            public Vector4 uv;
        }
        private static readonly VertexAttributeDescriptor[] waterLayout =
        {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4)
        };
        private static bool useStandardUpload;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void UploadLayer(Mesh mesh, WaterVertex[] verts, int vertexCount, ushort[] tris, int indexCount, Bounds bounds)
        {
            if (!useStandardUpload)
            {
                try
                {
                    var data = Mesh.AllocateWritableMeshData(1);
                    bool applied = false;
                    try
                    {
                        var layer = data[0];
                        layer.SetVertexBufferParams(vertexCount, waterLayout);
                        layer.SetIndexBufferParams(indexCount, IndexFormat.UInt16);
                        if (layer.GetVertexBufferStride(0) != 32) throw new InvalidOperationException("Unexpected water vertex stride");
                        Unity.Collections.NativeArray<WaterVertex>.Copy(verts, layer.GetVertexData<WaterVertex>(), vertexCount);
                        Unity.Collections.NativeArray<ushort>.Copy(tris, layer.GetIndexData<ushort>(), indexCount);
                        layer.subMeshCount = 1;
                        layer.SetSubMesh(0, new SubMeshDescriptor(0, indexCount) { bounds = bounds, vertexCount = vertexCount });
                        Mesh.ApplyAndDisposeWritableMeshData(data, mesh);
                        applied = true;
                        mesh.bounds = bounds;
                        return;
                    }
                    finally { if (!applied) data.Dispose(); }
                }
                catch (Exception e)
                {
                    useStandardUpload = true;
                    BtbLog.WarnOnce("Living Waters could not upload the mesh directly. Using the compatibility upload.", e);
                }
            }
            var positions = new List<Vector3>(vertexCount);
            var uv = new List<Vector2>(vertexCount);
            var colors = new List<Color32>(vertexCount);
            var indices = new List<int>(indexCount);
            for (int i = 0; i < vertexCount; i++)
            {
                positions.Add(verts[i].position);
                uv.Add(new Vector2(verts[i].uv.x, verts[i].uv.y));
                colors.Add(verts[i].color);
            }
            for (int i = 0; i < indexCount; i++) indices.Add(tris[i]);
            mesh.SetVertices(positions);
            mesh.SetUVs(0, uv);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
        }

        private enum PondArt : byte { Log, Twig, SummerLeaf, AutumnLeaf, Lily, LeafRaft }

        private readonly record struct PondSprite(int Cell, PondArt Art, int Variant, Vector2 Center,
            float Angle, float Size, Color32 Color, bool Mirror);

        private bool ScatterSite(int x, int z, int spacing, int channel)
        {
            int bx = (int)Math.Floor((double)x / spacing);
            int bz = (int)Math.Floor((double)z / spacing);
            uint winner = Noise.HashU(bx, bz, Gen.HashCombineInt(snap.seed, channel)) % (uint)(spacing * spacing);
            return (x - bx * spacing) + (z - bz * spacing) * spacing == winner;
        }

        private List<PondSprite> PlanPondSprites(WaterTile tile)
        {
            var sprites = new List<PondSprite>();
            int woodVariants = b.SwampTwig?.Length ?? 0;
            int leafVariants = b.PondLeaf?.Length ?? 0;
            int dryLeafVariants = b.PondLeafAutumn?.Length ?? 0;
            bool hasLilies = b.Lilies != null;
            bool hasRafts = b.Leaflets != null;
            for (int z = tile.minZ; z <= tile.maxZ; z++)
            for (int x = tile.minX; x <= tile.maxX; x++)
            {
                if (!snap.IsExterior(x, z)) continue;
                int index = snap.Index(x, z);
                bool marsh = kind[index] == KindMarsh;
                if (!marsh && (kind[index] != KindStill || flavor[index] != FlavNormal)) continue;
                bool wood = ScatterSite(x, z, 6, (int)PondArt.Log);
                bool leaf = !marsh && ScatterSite(x, z, 2, (int)PondArt.SummerLeaf);
                bool lily = !marsh && hasLilies && floraClimate && ScatterSite(x, z, 6, (int)PondArt.Lily);
                bool raft = !marsh && hasRafts && floraClimate && duckweed > 0f && ScatterSite(x, z, 4, (int)PondArt.LeafRaft);
                if (!wood && !leaf && !lily && !raft) continue;

                int body = marsh ? 0 : LakeNear(x, z);
                if (body > 0 && (bodyExt[body] > 32f || bodyRoof[body] >= 0.5f)) continue;
                float distance = shoreDist[index];
                float shelter = body > 0 ? Math.Max(swampBiome, bodyMarsh[body]) : swampBiome;
                float Chance(int slot) => Noise.Hash(x, z, Gen.HashCombineInt(snap.seed, slot));

                if (lily && distance >= 1.5f && Chance(0) > shelter)
                    Add(PondArt.Lily, 2f, Color.white, 3);
                else if (raft && distance < 2f && Chance(0) < duckweed)
                    Add(PondArt.LeafRaft, 1f, Color.white, 3);
                else if (wood && (marsh ? CornerMarsh(x, z) >= 0.75f : shelter > 0.5f && distance < 3f))
                {
                    bool log = b.SwampLog != null && (woodVariants == 0 || Chance(1) > 0.7f);
                    Add(log ? PondArt.Log : PondArt.Twig, log ? 2f : 0.8f, SwampWoodColor, log ? 1 : woodVariants);
                }
                else if (leaf)
                {
                    float pigment = Chance(1);
                    bool dry = pigment > 0.5f;
                    Color32 tint = dry ? Color32.Lerp(AutumnLeafYellow, AutumnLeafOrange, (pigment - 0.5f) * 2f)
                        : Color32.Lerp(PondLeafGreen, PondLeafBrown, pigment * 2f);
                    Add(dry ? PondArt.AutumnLeaf : PondArt.SummerLeaf, 0.4f, tint, dry ? dryLeafVariants : leafVariants);
                }

                void Add(PondArt art, float diameter, Color32 tint, int variants)
                {
                    if (variants == 0) return;
                    var center = new Vector2(x + 0.25f + Chance(2) * 0.5f, z + shiftZ + 0.25f + Chance(3) * 0.5f);
                    sprites.Add(new PondSprite(index, art, (int)(Chance(4) * variants), center, 360f * Chance(5),
                        Mathf.Lerp(0.75f, 1.25f, Chance(6)) * diameter, tint, Chance(7) > 0.5f));
                }
            }
            return sprites;
        }

        private static Rect AtlasCell(Material material, int index, int columns, int rows)
        {
            float x = 1f / columns, y = 1f / rows;
            Texture texture = material.mainTexture;
            float insetX = texture != null ? 0.5f / texture.width : 0f;
            float insetY = texture != null ? 0.5f / texture.height : 0f;
            return new Rect(index % columns * x + insetX, (rows - 1 - index / columns) * y + insetY,
                x - 2f * insetX, y - 2f * insetY);
        }

        private void PrintPondSprites(ChunkCtx k, RiverChunk rc)
        {
            if (k.pondSprites == null || k.pondDuckweed != duckweed)
            {
                k.pondDuckweed = duckweed;
                k.pondSprites = PlanPondSprites(k.c);
            }
            Dictionary<(Material mat, bool flora), MeshAcc> batches = null;
            foreach (PondSprite sprite in k.pondSprites)
            {
                int x = sprite.Cell % domW - snap.widthX, z = sprite.Cell / domW - snap.widthZ;
                if (FrozenCell(x, z)) continue;
                int variant = sprite.Variant;
                Material mat = sprite.Art switch
                {
                    PondArt.Log => b.SwampLog,
                    PondArt.Twig => b.SwampTwig?[variant],
                    PondArt.SummerLeaf => b.PondLeaf?[variant],
                    PondArt.AutumnLeaf => b.PondLeafAutumn?[variant],
                    PondArt.Lily => b.Lilies,
                    _ => b.Leaflets
                };
                if (mat == null) continue;
                bool flora = sprite.Art is PondArt.Lily or PondArt.LeafRaft;
                float angle = sprite.Angle * Mathf.Deg2Rad;
                Vector2 along = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle));
                Vector2 across = new Vector2(-along.y, along.x);
                Rect uv = new Rect(0, 0, 1, 1);
                if (flora)
                {
                    uv = AtlasCell(mat, variant, 3, 1);
                    along = new Vector2(Mathf.Cos(angle), -Mathf.Sin(angle));
                    across = new Vector2(-along.y, along.x);
                    if (sprite.Mirror) along = -along;
                }
                else (along, across) = (across, -along);
                float height = flora ? 0.015f : 0.014f;
                batches ??= new Dictionary<(Material, bool), MeshAcc>();
                if (!batches.TryGetValue((mat, flora), out MeshAcc mesh))
                    batches.Add((mat, flora), mesh = NextAccumulator());
                AddQuad(mesh, yBase + height, sprite.Center, along, across,
                    sprite.Size * 0.5f, sprite.Size * 0.5f, uv, sprite.Color);
            }
            if (batches != null)
                foreach (var batch in batches)
                    FlushAcc(batch.Key.flora ? rc.lilyParts : rc.parts, batch.Value, batch.Key.mat, k.c, "PondSprite");
        }

        private DrawPart WaterPart(Mesh mesh, Material mat, float shift)
        {
            Bounds bounds = mesh.bounds;
            return new DrawPart { mesh = mesh, mat = mat,
                layer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0,
                minX = bounds.min.x - 1, maxX = bounds.max.x + 1,
                minZ = bounds.min.z - shift - 1, maxZ = bounds.max.z - shift + 1 };
        }

        private void FlushAcc(List<DrawPart> into, MeshAcc acc, Material mat, WaterTile c, string tag)
        {
            if (mat == null || acc.tris.Count == 0) return;
            var m = new Mesh { name = "BTB_LW_" + tag };
            m.SetVertices(acc.verts);
            m.SetUVs(0, acc.uvs);
            m.SetColors(acc.cols);
            m.SetTriangles(acc.tris, 0);
            m.RecalculateBounds();
            into.Add(WaterPart(m, mat, shiftZ));
        }

        private Color32 ResolveStoneTint()
        {
            Color col = new Color(0.45f, 0.43f, 0.4f);
            try
            {
                foreach (ThingDef item in Find.World.NaturalRockTypesIn(map.Tile))
                {
                    if (item?.graphicData != null) { col = item.graphicData.color; break; }
                }
            }
            catch { }
            return Color.Lerp(col, Color.white, 0.25f);
        }

        private List<int> RockSites(WaterTile c)
        {
            var sites = new List<int>();
            int spacing = halfWidth > 6f ? 4 : 6;
            for (int z = c.minZ; z <= c.maxZ; z++)
            for (int x = c.minX; x <= c.maxX; x++)
            {
                if (!snap.IsExterior(x, z) || !ScatterSite(x, z, spacing, 32)) continue;
                int i = snap.Index(x, z);
                if (kind[i] == KindMoving && shoreDist[i] > 0.5f) sites.Add(i);
            }
            return sites;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void BuildChunkRocks(WaterTile c, RiverChunk rc, RiverChunk old, float yBase, int oz, object wf, Color32 stoneTint, Color32 foamCol)
        {
            Material mRock = b.Rock, mBoulder = b.Boulder, mCushion = b.Cushion, mW1 = b.WhiteOne, mW2 = b.WhiteTwo;
            if (mRock == null && mW1 == null && mW2 == null)
            {
                rc.context.rockParts = 0;
                rc.context.rockMaterials = default;
                return;
            }

            var k = rc.context;
            k.rockSites ??= RockSites(c);
            if (k.rockSites.Count == 0) return;
            k.rockWeights ??= new float[k.rockSites.Count];
            var materials = (mRock, mBoulder, mCushion, mW1, mW2);
            bool changed = old == null || !k.rockTint.Equals(stoneTint) || k.rockMaterials != materials;
            k.rockMaterials = materials;
            k.rockTint = stoneTint;
            for (int i = 0; i < k.rockSites.Count; i++)
            {
                int idx = k.rockSites[i], lx = idx % domW - snap.widthX, lz = idx / domW - snap.widthZ;
                float weight = FrozenCell(lx, lz) ? 0f :
                    AwaySeaAt(lx, lz, seaDist != null ? seaDist[idx] : 32f, wf, oz);
                changed |= k.rockWeights[i] != weight;
                k.rockWeights[i] = weight;
            }
            if (!changed)
            {
                int first = old.parts.Count - k.rockParts;
                for (int i = first; i < old.parts.Count; i++) rc.parts.Add(old.parts[i]);
                old.parts.RemoveRange(first, k.rockParts);
                return;
            }
            int start = rc.parts.Count;
            var rockB = NextAccumulator();
            var boulderB = NextAccumulator();
            var cushionB = NextAccumulator();
            var white1B = NextAccumulator();
            var white2B = NextAccumulator();

            for (int i = 0; i < k.rockSites.Count; i++)
            {
                float away = k.rockWeights[i];
                if (away <= 0.05f) continue;
                int idx = k.rockSites[i], lx = idx % domW - snap.widthX, lz = idx / domW - snap.widthZ;
                float sd = shoreDist[idx];
                Vector2 fl = FlowAtCell(lx, lz);
                Vector2 acr = new Vector2(-fl.y, fl.x);
                float Pick(int channel) => Noise.Hash(lx, lz, Gen.HashCombineInt(snap.seed, channel));
                Vector2 at = new Vector2(lx + 0.25f + Pick(33) * 0.5f, lz + shiftZ + 0.25f + Pick(34) * 0.5f);
                float size = Mathf.Min(Mathf.Lerp(0.5f, 2f, Pick(35)), sd * 2f);
                bool submerged = deep[idx] && size < sd;
                Color32 tint = Shade(stoneTint, Mathf.Lerp(0.85f, 1.1f, Pick(36)));
                if (!submerged)
                {
                    bool boulder = mBoulder != null && (mRock == null || size >= 1.5f);
                    Material material = boulder ? mBoulder : mRock;
                    if (material != null)
                    {
                        int columns = boulder ? 2 : 4;
                        int variant = (int)(Pick(37) * columns * 2);
                        Vector2 along = Turn(fl, Mathf.Lerp(-60f, 60f, Pick(38)));
                        Vector2 across = new Vector2(-along.y, along.x);
                        AddQuad(boulder ? boulderB : rockB, yBase + 0.013f, at, along, across,
                            size * 0.5f, size * 0.4f, AtlasCell(material, variant, columns, 2), tint);
                    }
                    if (mCushion != null)
                    {
                        Color32 cushion = foamCol;
                        cushion.a = (byte)Mathf.RoundToInt(away * 128f);
                        AddQuad(cushionB, yBase + 0.0105f, at - fl * (size * 0.35f), fl, acr,
                            size * 0.45f, size * 0.6f, new Rect(0f, 0f, 1f, 1f), cushion);
                    }
                }
                AddRockWake(white1B, white2B, yBase, at, fl, size, Pick(39), away, riverLiveliness, submerged, foamCol);
            }

            FlushAcc(rc.parts, white1B, mW1, c, "White1");
            FlushAcc(rc.parts, white2B, mW2, c, "White2");
            FlushAcc(rc.parts, cushionB, mCushion, c, "Cushion");
            FlushAcc(rc.parts, rockB, mRock, c, "Rock");
            FlushAcc(rc.parts, boulderB, mBoulder, c, "Boulder");
            k.rockParts = rc.parts.Count - start;
        }

        private readonly List<MeshAcc> accumulators = new();
        private int usedAccumulators;
        private MeshAcc NextAccumulator()
        {
            if (usedAccumulators == accumulators.Count) accumulators.Add(new MeshAcc());
            MeshAcc a = accumulators[usedAccumulators++];
            a.verts.Clear(); a.uvs.Clear(); a.cols.Clear(); a.tris.Clear();
            return a;
        }

        private sealed class MeshAcc
        {
            public readonly List<Vector3> verts = new List<Vector3>(64);
            public readonly List<Vector2> uvs = new List<Vector2>(64);
            public readonly List<Color32> cols = new List<Color32>(64);
            public readonly List<int> tris = new List<int>(96);
        }

        private static void AddQuad(MeshAcc a, float y, Vector2 ctr, Vector2 along, Vector2 across, float hAl, float hAc, Rect uv, Color32 col)
        {
            int b = a.verts.Count;
            Vector2 p0 = ctr - along * hAl - across * hAc;
            Vector2 p1 = ctr + along * hAl - across * hAc;
            Vector2 p2 = ctr + along * hAl + across * hAc;
            Vector2 p3 = ctr - along * hAl + across * hAc;
            a.verts.Add(new Vector3(p0.x, y, p0.y));
            a.verts.Add(new Vector3(p1.x, y, p1.y));
            a.verts.Add(new Vector3(p2.x, y, p2.y));
            a.verts.Add(new Vector3(p3.x, y, p3.y));
            a.uvs.Add(new Vector2(uv.xMin, uv.yMin));
            a.uvs.Add(new Vector2(uv.xMax, uv.yMin));
            a.uvs.Add(new Vector2(uv.xMax, uv.yMax));
            a.uvs.Add(new Vector2(uv.xMin, uv.yMax));
            a.cols.Add(col); a.cols.Add(col); a.cols.Add(col); a.cols.Add(col);
            float cross = (p3.x - p0.x) * (p1.y - p0.y) - (p3.y - p0.y) * (p1.x - p0.x);
            if (cross >= 0f)
            {
                a.tris.Add(b); a.tris.Add(b + 1); a.tris.Add(b + 2);
                a.tris.Add(b); a.tris.Add(b + 2); a.tris.Add(b + 3);
            }
            else
            {
                a.tris.Add(b); a.tris.Add(b + 2); a.tris.Add(b + 1);
                a.tris.Add(b); a.tris.Add(b + 3); a.tris.Add(b + 2);
            }
        }

        private static void AddRockWake(MeshAcc main, MeshAcc faint, float altitude, Vector2 center,
            Vector2 flow, float diameter, float seed, float visibility, float current, bool submerged, Color32 tint)
        {
            float reach = Mathf.Lerp(1f, 1.8f, Mathf.Clamp01(current)) * diameter + 0.6f;
            Vector2 cross = new Vector2(-flow.y, flow.x);
            AddFoamStrip(main, altitude + 0.008f, center, flow, reach, diameter * 0.29f,
                diameter * 0.48f, seed, visibility * 0.68f, submerged, tint);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 branch = (flow + cross * (side * 0.24f)).normalized;
                Vector2 root = center + flow * (diameter * 0.19f) + cross * (side * diameter * 0.27f);
                AddFoamStrip(faint, altitude + 0.009f, root, branch, reach * 0.86f, diameter * 0.16f,
                    diameter * 0.34f, seed + side * 0.23f, visibility * 0.34f, submerged, tint);
            }
        }

        private static void AddFoamStrip(MeshAcc mesh, float y, Vector2 from, Vector2 direction, float length,
            float startWidth, float crestWidth, float seed, float opacity, bool softStart, Color32 tint)
        {
            Vector2 step = direction * (length / 4f);
            Vector2 sideways = new Vector2(-direction.y, direction.x);
            int first = mesh.verts.Count;
            ReadOnlySpan<float> cross = stackalloc float[] { -1f, -0.38f, 0.38f, 1f };
            for (int row = 0; row <= 4; row++)
            {
                float travel = row * 0.25f;
                float remain = 1f - travel;
                float bulge = 4f * travel * remain;
                float width = Mathf.Lerp(startWidth * (1f - 0.5f * travel), crestWidth, bulge);
                float fade = remain * (1f + travel);
                if (softStart) fade *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(travel * 3f));
                byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * opacity * fade), 0, 255);
                Vector2 center = from + row * step;
                for (int col = 0; col < cross.Length; col++)
                {
                    float across = width * cross[col];
                    Vector2 point = center + sideways * across;
                    mesh.verts.Add(new Vector3(point.x, y, point.y));
                    mesh.uvs.Add(new Vector2(seed + travel * length * 0.125f, seed * 3.7f + across * 0.25f));
                    mesh.cols.Add(new Color32(tint.r, tint.g, tint.b, col is 0 or 3 ? (byte)0 : alpha));
                }
                if (row == 0) continue;
                int near = first + (row - 1) * cross.Length;
                int far = near + cross.Length;
                for (int col = 0; col + 1 < cross.Length; col++, near++, far++)
                {
                    mesh.tris.Add(near); mesh.tris.Add(far + 1); mesh.tris.Add(far);
                    mesh.tris.Add(near); mesh.tris.Add(near + 1); mesh.tris.Add(far + 1);
                }
            }
        }


        private void LogDiagnostics()
        {
            object wf = bwf;
            int oz = fr.originZ, sX = snap.sizeX, sZ = snap.sizeZ;
            var sb = new System.Text.StringBuilder();
            if (lakeBody != null)
            {
                var seen = new HashSet<int>();
                for (int side = 0; side < 4; side++)
                {
                    int len = side < 2 ? sZ : sX;
                    for (int t = 0; t < len; t++)
                    {
                        int ix, iz, ox, oz2;
                        switch (side)
                        {
                            case 0: ix = 0; iz = t; ox = -1; oz2 = t; break;
                            case 1: ix = sX - 1; iz = t; ox = sX; oz2 = t; break;
                            case 2: ix = t; iz = 0; ox = t; oz2 = -1; break;
                            default: ix = t; iz = sZ - 1; ox = t; oz2 = sZ; break;
                        }
                        int ii = snap.Index(ix, iz), oi = snap.Index(ox, oz2);
                        if (kind[ii] != KindStill || kind[oi] != KindStill) continue;
                        int eb = lakeBody[oi];
                        if (!seen.Add(eb)) continue;
                        float inExt = wf != null ? b.lakeExtentNear(wf, ix + 1, iz + oz + 1) : float.NaN;
                        float inCave = wf != null ? Smooth(0.55f, 0.85f, b.caveNear(wf, ix + 1, iz + oz + 1)) : 0f;
                        float pondIn = (1f - Smooth(20f, 40f, inExt)) * (1f - inCave);
                        int cb = LakeNear(ox, oz2);
                        float outExt = cb > 0 ? bodyExt[cb] : 0f;
                        float pondOut = (1f - Smooth(20f, 40f, outExt)) * (1f - Smooth(0.55f, 0.85f, cb > 0 ? bodyRoof[cb] : 0f));
                        sb.Append($"\n  pond {"WESN"[side]} edge at ({ix},{iz}): map extent {inExt:0.0} Pond {pondIn:0.00} | exterior extent {outExt:0.0} Pond {pondOut:0.00}");
                    }
                }
            }
            if (wf != null && b.alongCorner != null && b.movingNear != null)
            {
                for (int side = 0; side < 4; side++)
                {
                    int len = side < 2 ? sZ : sX;
                    float maxOut = 0f, maxIn = 0f, maxOld = 0f, sumIn = 0f; int cnt = 0, first = -1, last = -1;
                    for (int t = 1; t < len; t++)
                    {
                        int cx, cz, nx, nz;
                        switch (side)
                        {
                            case 0: cx = 0; cz = t; nx = 1; nz = 0; break;
                            case 1: cx = sX; cz = t; nx = -1; nz = 0; break;
                            case 2: cx = t; cz = 0; nx = 0; nz = 1; break;
                            default: cx = t; cz = sZ; nx = 0; nz = -1; break;
                        }
                        if (!b.movingNear(wf, cx, cz + oz) || !b.movingNear(wf, cx + nx, cz + nz + oz)) continue;
                        float a0 = b.alongCorner(wf, cx, cz + oz);
                        float aIn = b.alongCorner(wf, cx + nx, cz + nz + oz);
                        float aIn2 = b.alongCorner(wf, cx + 2 * nx, cz + 2 * nz + oz);
                        float aOut = CornerAlongExt(cx - nx, cz - nz, bNat);
                        float old = (cx * flowDir.x + (cz + oz) * flowDir.y) - (aIn - aIn2) * 0f;
                        maxOut = Mathf.Max(maxOut, Mathf.Abs(aOut - a0));
                        maxIn = Mathf.Max(maxIn, Mathf.Abs(a0 - aIn));
                        sumIn += Mathf.Abs(aIn - aIn2);
                        maxOld = Mathf.Max(maxOld, Mathf.Abs(old - aIn));
                        cnt++;
                        if (first < 0) first = t;
                        last = t;
                    }
                    if (cnt > 0)
                        sb.Append($"\n  river {"WESN"[side]} edge t {first}-{last} ({cnt} corners): seam->outside step max {maxOut:0.00}, seam->inside step max {maxIn:0.00}, inside normal step mean {sumIn / cnt:0.00} cells");
                }
            }
            int fresh = 0, iced = 0;
            for (int lz = -snap.widthZ; lz < sZ + snap.widthZ; lz++)
                for (int lx = -snap.widthX; lx < sX + snap.widthX; lx++)
                {
                    if (snap.InMap(lx, lz)) continue;
                    byte kd = kind[snap.Index(lx, lz)];
                    if (kd != KindStill && kd != KindMoving && kd != KindMarsh) continue;
                    fresh++;
                    if (cov.IceAt(lx, lz)) iced++;
                }
            sb.Append($"\n  ice: cov.anyIce {cov.anyIce}, exterior fresh water iced {iced}/{fresh} ({(fresh > 0 ? 100.0 * iced / fresh : 0):0.0}%), LW ice setting {doIce}");
            BtbLog.Message("LW diag:" + sb);
        }


        private static readonly AlphaFn BodyAlpha = BindMeshHelper<AlphaFn>("BodyAlpha");
        private static readonly AlphaFn SparkleAlphaOne = BindMeshHelper<AlphaFn>("SparkleAlphaOne");
        private static readonly AlphaFn SparkleAlphaTwo = BindMeshHelper<AlphaFn>("SparkleAlphaTwo");
        private static readonly AlphaFn RippleAlpha = BindMeshHelper<AlphaFn>("RippleAlpha");
        private static readonly AlphaFn GustAlpha = BindMeshHelper<AlphaFn>("GustAlpha");
        private static readonly AlphaFn PondBodyAlpha = BindMeshHelper<AlphaFn>("PondBodyAlpha");
        private static readonly AlphaFn PondSheenAlpha = BindMeshHelper<AlphaFn>("PondSheenAlpha");
        private static readonly AlphaFn PondWeedAlpha = BindMeshHelper<AlphaFn>("PondWeedAlpha");
        private static readonly AlphaFn DuckweedAlpha = BindMeshHelper<AlphaFn>("DuckweedAlpha");
        private static readonly AlphaFn MarshMudAlpha = BindMeshHelper<AlphaFn>("MarshMudAlpha");
        private static readonly AlphaFn MarshBodyAlpha = BindMeshHelper<AlphaFn>("MarshBodyAlpha");
        private static readonly AlphaFn MarshWeedAlpha = BindMeshHelper<AlphaFn>("MarshWeedAlpha");
        private static float MarshShare(float reach) => 1f - Smooth(1f, 2.5f, reach);

        private static readonly AlphaFn BubblesAlpha = BindMeshHelper<AlphaFn>("BubblesAlpha");
        private static readonly AlphaFn SnowAlpha = BindMeshHelper<AlphaFn>("SnowAlpha");
        private static readonly AlphaFn RimAlpha = BindMeshHelper<AlphaFn>("RimAlpha");
        private static readonly Func<float, float> RimEnvelope = BindMeshHelper<Func<float, float>>("RimEnvelope");
        private static readonly Func<float, float, float> BubblePatch = BindMeshHelper<Func<float, float, float>>("BubblePatch");
        private static readonly Func<float, float, float> CrackPatch = BindMeshHelper<Func<float, float, float>>("CrackPatch");
        private static readonly Func<float, float, float> SnowPatch = BindMeshHelper<Func<float, float, float>>("SnowPatch");

        private static readonly Func<float, float, float, float> WeedPatch = BindMeshHelper<Func<float, float, float, float>>("WeedPatch");
        private static readonly Func<float, float, float, float> DuckweedField = BindMeshHelper<Func<float, float, float, float>>("DuckweedField");
        private static readonly Func<float, float, float, float> MarshWeedField = BindMeshHelper<Func<float, float, float, float>>("MarshWeedField");
        private static readonly Func<float, float, Color32> DuckweedTone = BindMeshHelper<Func<float, float, Color32>>("DuckweedTone");
        private static readonly Func<float, float, float, float, Color32> MarshColor = BindMeshHelper<Func<float, float, float, float, Color32>>("MarshColor");
        private static readonly Func<Color32, float, Color32> Shade = BindMeshHelper<Func<Color32, float, Color32>>("Shade");

        private static readonly Func<float, bool, float, float, byte, float, float, float, float, Color32> LwWaterColor =
            BindMeshHelper<Func<float, bool, float, float, byte, float, float, float, float, Color32>>("WaterColor");

        private static float Smooth(float a, float b, float v) { float t = Mathf.Clamp01((v - a) / (b - a)); return t * t * (3f - 2f * t); }
        private static readonly Func<Vector2, float, Vector2> Turn = BindMeshHelper<Func<Vector2, float, Vector2>>("Turn");
        private static readonly Func<Vector2, float, float, float, float, float, Vector3> nativeLakeUv =
            BindMeshHelper<Func<Vector2, float, float, float, float, float, Vector3>>("LakeUv");
        private static readonly Func<float, float> IceEnvelope = BindMeshHelper<Func<float, float>>("IceEnvelope");

        private static Vector2 LakeUv(Vector2 wind, float x, float z, float cells, float jitter, float seed)
        {
            Vector3 uv = nativeLakeUv(wind, x, z, cells, jitter, seed);
            return new Vector2(uv.x, uv.y);
        }

        private static Color32 ReadRiverColor(string name)
        {
            Type type = GenTypes.GetTypeInAnyAssembly("RimWorldRivers.SectionLayer_Rivers");
            return (Color32)(AccessTools.Field(type, name) ?? throw new MissingFieldException(type.FullName, name)).GetValue(null);
        }

        private static readonly Func<float, float, float> WetPatch = BindMeshHelper<Func<float, float, float>>("WetPatch");
        private static readonly Func<float, float, float> ShallowsPatch = BindMeshHelper<Func<float, float, float>>("ShallowsPatch");
        private static readonly Func<float, float, float> SparklePatchOne = BindMeshHelper<Func<float, float, float>>("SparklePatchOne");
        private static readonly Func<float, float, float> SparklePatchTwo = BindMeshHelper<Func<float, float, float>>("SparklePatchTwo");
        private static readonly Func<float, float, float> RipplePatchOne = BindMeshHelper<Func<float, float, float>>("RipplePatchOne");
        private static readonly Func<float, float, float> RipplePatchTwo = BindMeshHelper<Func<float, float, float>>("RipplePatchTwo");

        private static readonly Func<float, float, float> Warp = BindNoise<Func<float, float, float>>("Warp");

        private static readonly Action<float[], int, int> Chamfer = BindRequired<Action<float[], int, int>>(
            "RimWorldRivers.WaterField", "Chamfer", new[] { typeof(float[]), typeof(int), typeof(int) });

        internal static void BindMeshHelpers() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(LivingWatersCompat).TypeHandle);

        private static T BindMeshHelper<T>(string name) where T : Delegate =>
            BindRequired<T>("RimWorldRivers.SectionLayer_Rivers", name);

        private static T BindNoise<T>(string name) where T : Delegate =>
            BindRequired<T>("RimWorldRivers.Noise", name);

        private static T BindRequired<T>(string typeName, string name, Type[] parameters = null) where T : Delegate
        {
            Type type = GenTypes.GetTypeInAnyAssembly(typeName);
            MethodInfo method = AccessTools.Method(type, name, parameters) ?? throw new MissingMethodException(typeName, name);
            return (T)method.CreateDelegate(typeof(T));
        }

        private static void Blur3(float[] field, float[] scratch, int width, int height)
        {
            BoxAxis(field, scratch, width, height, 1, width);
            BoxAxis(scratch, field, height, width, width, 1);

            static void BoxAxis(float[] source, float[] dest, int length, int lines, int step, int lineStep)
            {
                for (int line = 0; line < lines; line++)
                {
                    int first = line * lineStep;
                    if (length == 1) { dest[first] = source[first]; continue; }
                    int last = first + (length - 1) * step;
                    dest[first] = (source[first] + source[first + step]) * 0.5f;
                    for (int i = first + step; i < last; i += step)
                        dest[i] = (source[i] + source[i - step] + source[i + step]) / 3f;
                    dest[last] = (source[last] + source[last - step]) * 0.5f;
                }
            }
        }

        private void DisposeChunk(int ci)
        {
            if (riverChunks == null || riverChunks[ci] == null) return;
            PrintLayer.Destroy(riverChunks[ci].parts);
            PrintLayer.Destroy(riverChunks[ci].steamParts);
            PrintLayer.Destroy(riverChunks[ci].lilyParts);
            riverChunks[ci] = null;
        }

        private void DisposeFloodChunk(int ci)
        {
            if (floodChunks == null || floodChunks[ci] == null) return;
            FloodChunk fc = floodChunks[ci];
            if (fc.body.mesh != null) UnityEngine.Object.Destroy(fc.body.mesh);
            if (fc.silt.mesh != null) UnityEngine.Object.Destroy(fc.silt.mesh);
            floodChunks[ci] = null;
        }

        private void DisposeFloodChunks()
        {
            if (floodChunks == null) return;
            for (int i = 0; i < floodChunks.Length; i++) DisposeFloodChunk(i);
            floodChunks = null;
            floodCheckedEpoch = null;
        }

        private void DisposeChunks()
        {
            ResetWide();
            DisposeFloodChunks();
            if (riverChunks == null) return;
            for (int i = 0; i < riverChunks.Length; i++) DisposeChunk(i);
            riverChunks = null;
            accumulators.Clear();
        }

        public void Dispose()
        {
            if (map != null && activeByMap.TryGetValue(map.uniqueID, out LivingWatersCompat cur) && cur == this)
            {
                activeByMap.Remove(map.uniqueID);
                RefreshBandRows();
            }
            DisposeChunks();
        }
    }
}
