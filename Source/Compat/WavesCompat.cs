using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public sealed class WavesBinding
    {
        public readonly Action<Map> frameUpdate;
        public readonly Func<bool> glowing;
        public readonly Func<bool> layerOff;
        public readonly Func<float> foamReach;
        public readonly Func<Map, bool> planktonLives;

        public readonly Type shoreBeyondDelegateType;
        public readonly Type shoreCellType;
        public readonly ConstructorInfo shoreCellCtor;
        public readonly MethodInfo addShoreBeyond, removeShoreBeyond, shoreBeyondChanged, askShoreBeyond;

        public readonly Func<Map, object> sfPeek;
        internal readonly Func<int> shoreProviderCount;
        public readonly Action<object> sfRenew;
        internal readonly MethodInfo sfAlongFirst, sfWaveSlope;
        public readonly FieldInfo sfMap, sfSizeX, sfSizeZ, sfMapSizeZ, sfMinZ, sfKind, sfSigned, sfCalm;
        private static bool shoreFieldPatched;

        private readonly FieldInfo fWet, fWetT, fBody, fWeb1, fWeb2, fLace, fLaceT, fVeil, fVeilT, fRoller, fRollerT, fSwash, fSwashT;
        private readonly FieldInfo fGlowBand, fGlowSwash, fGlowSwashT, fGlowDots;

        public Material Wet => fWet?.GetValue(null) as Material;
        public Material WetTurned => fWetT?.GetValue(null) as Material;
        public Material Body => fBody?.GetValue(null) as Material;
        public Material WebOne => fWeb1?.GetValue(null) as Material;
        public Material WebTwo => fWeb2?.GetValue(null) as Material;
        public Material Lace => fLace?.GetValue(null) as Material;
        public Material LaceTurned => fLaceT?.GetValue(null) as Material;
        public Material Veil => fVeil?.GetValue(null) as Material;
        public Material VeilTurned => fVeilT?.GetValue(null) as Material;
        public Material Roller => fRoller?.GetValue(null) as Material;
        public Material RollerTurned => fRollerT?.GetValue(null) as Material;
        public Material Swash => fSwash?.GetValue(null) as Material;
        public Material SwashTurned => fSwashT?.GetValue(null) as Material;
        public Material GlowBand => fGlowBand?.GetValue(null) as Material;
        public Material GlowSwash => fGlowSwash?.GetValue(null) as Material;
        public Material GlowSwashTurned => fGlowSwashT?.GetValue(null) as Material;
        public Material[] GlowDots => fGlowDots?.GetValue(null) as Material[];

        public static WavesBinding Create()
        {
            Type mats = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.WaveMaterials");
            Type mod = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.WavesMod");
            Type dev = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.WavesDev");
            Type api = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.WavesApi");
            Type plankton = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.Plankton");
            if (mats == null || mod == null) return null;

            MethodInfo fu = AccessTools.Method(mats, "FrameUpdate", new[] { typeof(Map) });
            if (fu == null) return null;

            WavesCompat.BindMeshHelpers();
            return new WavesBinding(mats, mod, dev, api, plankton, fu);
        }

        private WavesBinding(Type mats, Type mod, Type dev, Type api, Type plankton, MethodInfo fu)
        {
            frameUpdate = (Action<Map>)Delegate.CreateDelegate(typeof(Action<Map>), fu);
            glowing = CompileStaticProp<bool>(mats, "Glowing") ?? (() => false);
            layerOff = CompileStaticField<bool>(dev, "LayerOff") ?? (() => false);

            MethodInfo plM = plankton == null ? null : AccessTools.Method(plankton, "Lives", new[] { typeof(Map) });
            planktonLives = plM != null ? (Func<Map, bool>)Delegate.CreateDelegate(typeof(Func<Map, bool>), plM) : (_ => false);

            PropertyInfo setProp = AccessTools.Property(mod, "Settings");
            FieldInfo reachF = setProp != null ? AccessTools.Field(setProp.PropertyType, "foamReach") : null;
            if (setProp != null && reachF != null && reachF.FieldType == typeof(float))
            {
                MemberExpression s = Expression.Property(null, setProp);
                BinaryExpression nn = Expression.NotEqual(s, Expression.Constant(null, setProp.PropertyType));
                foamReach = Expression.Lambda<Func<float>>(Expression.Condition(nn, Expression.Field(s, reachF), Expression.Constant(70f))).Compile();
            }
            else foamReach = () => 70f;

            fWet = AccessTools.Field(mats, "Wet");
            fWetT = AccessTools.Field(mats, "WetTurned");
            fBody = AccessTools.Field(mats, "Body");
            fWeb1 = AccessTools.Field(mats, "WebOne");
            fWeb2 = AccessTools.Field(mats, "WebTwo");
            fLace = AccessTools.Field(mats, "Lace");
            fLaceT = AccessTools.Field(mats, "LaceTurned");
            fVeil = AccessTools.Field(mats, "Veil");
            fVeilT = AccessTools.Field(mats, "VeilTurned");
            fRoller = AccessTools.Field(mats, "Roller");
            fRollerT = AccessTools.Field(mats, "RollerTurned");
            fSwash = AccessTools.Field(mats, "Swash");
            fSwashT = AccessTools.Field(mats, "SwashTurned");
            fGlowBand = AccessTools.Field(mats, "GlowBand");
            fGlowSwash = AccessTools.Field(mats, "GlowSwash");
            fGlowSwashT = AccessTools.Field(mats, "GlowSwashTurned");
            fGlowDots = AccessTools.Field(mats, "GlowDots");

            shoreBeyondDelegateType = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.ShoreBeyondMap");
            shoreCellType = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.ShoreCell");
            if (shoreCellType != null)
            {
                shoreCellCtor = shoreCellType.GetConstructor(new[]
                {
                    typeof(float), typeof(float), typeof(float), typeof(float),
                    typeof(bool), typeof(bool), typeof(bool), typeof(float)
                });
            }
            if (api != null && shoreBeyondDelegateType != null)
            {
                var count = AccessTools.PropertyGetter(api, "ShoreBeyondCount");
                if (count != null && count.IsStatic && count.ReturnType == typeof(int))
                    shoreProviderCount = count.CreateDelegate<Func<int>>();
                addShoreBeyond = AccessTools.Method(api, "AddShoreBeyondMap", new[] { shoreBeyondDelegateType });
                removeShoreBeyond = AccessTools.Method(api, "RemoveShoreBeyondMap", new[] { shoreBeyondDelegateType });
                shoreBeyondChanged = AccessTools.Method(api, "ShoreBeyondMapChanged", new[] { typeof(Map) });
                if (shoreCellType != null)
                    askShoreBeyond = AccessTools.Method(api, "AskShoreBeyond", new[] { typeof(Map), typeof(int), typeof(int), shoreCellType.MakeByRefType() });
            }

            Type sf = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.ShoreField");
            if (sf != null)
            {
                sfAlongFirst = AccessTools.Method(sf, "AlongFirstDirection", new[] { typeof(int), typeof(int) });
                sfWaveSlope = AccessTools.Method(sf, "WaveSlope", new[] { typeof(int), typeof(int) });
                sfMap = AccessTools.Field(sf, "map");
                sfSizeX = AccessTools.Field(sf, "sizeX");
                sfSizeZ = AccessTools.Field(sf, "sizeZ");
                sfMapSizeZ = AccessTools.Field(sf, "mapSizeZ");
                sfMinZ = AccessTools.Field(sf, "minZ");
                sfKind = AccessTools.Field(sf, "kind");
                sfSigned = AccessTools.Field(sf, "signedDistance");
                sfCalm = AccessTools.Field(sf, "calm");

                MethodInfo peekM = AccessTools.Method(sf, "Peek", new[] { typeof(Map) });
                if (peekM != null)
                {
                    ParameterExpression pM = Expression.Parameter(typeof(Map));
                    sfPeek = Expression.Lambda<Func<Map, object>>(Expression.Convert(Expression.Call(peekM, pM), typeof(object)), pM).Compile();
                }
                MethodInfo renewM = AccessTools.Method(sf, "Renew");
                if (renewM != null)
                {
                    ParameterExpression pSf = Expression.Parameter(typeof(object));
                    sfRenew = Expression.Lambda<Action<object>>(Expression.Call(Expression.Convert(pSf, sf), renewM), pSf).Compile();
                }

                if (!shoreFieldPatched)
                {
                    shoreFieldPatched = true;
                    var h = Integrations.Hooks("waves");
                    try
                    {
                        MethodInfo buildM = AccessTools.Method(sf, "Build");
                        if (buildM != null)
                            h.Patch(buildM, postfix: new HarmonyMethod(typeof(WavesCompat), nameof(WavesCompat.ShoreFieldBuildPostfix)));
                        if (shoreCellType != null && sfMapSizeZ != null && sfMinZ != null && sfSizeZ != null)
                        {
                            MethodInfo beyondM = AccessTools.Method(sf, "Beyond", new[] { typeof(int), typeof(int), shoreCellType.MakeByRefType() });
                            if (beyondM != null && !beyondM.IsStatic && beyondM.ReturnType == typeof(bool))
                                h.Patch(beyondM, transpiler: new HarmonyMethod(typeof(WavesCompat), nameof(WavesCompat.ShoreFieldBeyondTranspiler)));
                        }
                    }
                    catch (Exception e)
                    {
                        Integrations.Rollback(h);
                        BtbLog.WarnOnce("RimWorld: Waves ShoreField seam hook skipped.", e);
                    }
                    if (Integrations.TrueLevels != null)
                    {
                        var levels = Integrations.Hooks("waves-levels");
                        try
                        {
                            MethodInfo rowsM = AccessTools.Method(GenTypes.GetTypeInAnyAssembly("RimWorldWaves.Levels"), "SurfaceRows");
                            if (rowsM != null)
                                levels.Patch(rowsM, postfix: new HarmonyMethod(typeof(WavesCompat), nameof(WavesCompat.TrueLevelsSurfaceRowsPostfix)));
                        }
                        catch (Exception e)
                        {
                            Integrations.Rollback(levels);
                            BtbLog.WarnOnce("RimWorld: Waves True Levels surface rows hook skipped.", e);
                        }
                    }
                }
            }
        }

        private static Func<T> CompileStaticField<T>(Type t, string name)
        {
            if (t == null) return null;
            FieldInfo fi = AccessTools.Field(t, name);
            if (fi == null || !fi.IsStatic || fi.FieldType != typeof(T)) return null;
            return Expression.Lambda<Func<T>>(Expression.Field(null, fi)).Compile();
        }

        private static Func<T> CompileStaticProp<T>(Type t, string name)
        {
            if (t == null) return null;
            PropertyInfo pi = AccessTools.Property(t, name);
            if (pi?.GetMethod == null || !pi.GetMethod.IsStatic || pi.PropertyType != typeof(T)) return null;
            return Expression.Lambda<Func<T>>(Expression.Property(null, pi)).Compile();
        }
    }

    public sealed class WavesCompat : IExteriorCompat
    {
        private const float MaxWater = 64f;
        private const float MaxLand = 8f;

        private readonly WavesBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private readonly ExteriorChunk[] chunks;
        private readonly float shiftZ;
        private readonly int domW, domH;

        private byte[] kind;
        private float[] signedDist;
        private float[] calmDist;
        private bool[] blocked;
        private bool anyOcean;

        private sealed class WaveChunk
        {
            public float minX, minZ, maxX, maxZ;
            public readonly List<DrawPart> baseParts = new List<DrawPart>();
            public readonly List<DrawPart> glowParts = new List<DrawPart>();
        }
        private WaveChunk[] waveChunks;
        private BatchViews wideWaves;
        private Func<IEnumerable<DrawPart>> wideSource;
        private IEnumerable<DrawPart> WideParts()
        {
            foreach (var wc in waveChunks)
                if (wc != null)
                    foreach (var p in wc.baseParts) yield return p;
        }
        private bool built, failed, checkNative, builtGlow, builtSoleProvider;
        private readonly List<(int x, int z, float along, float slope)> samples = new();
        private float builtFoamReach = -1f;
        private bool builtSoftSurf;
        private int lastFrameUpdate = -1;
        internal int FieldVersion { get; private set; }

        private Delegate registeredProvider;
        private static readonly Dictionary<int, WavesCompat> activeByMap = new Dictionary<int, WavesCompat>();
        private bool syncingNative;

        public string Name => "RimWorld: Waves";
        public bool Active => anyOcean && !failed && !b.layerOff();
        public bool SuppressTerrain(TerrainDef def) => false;
        public bool SuppressGenericIce => false;
        public bool SuppressGenericSnow => false;

        public static WavesCompat TryCreate(WavesBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            if (b == null || map == null || snap == null) return null;
            bool hasOcean = false;
            foreach (TerrainDef t in snap.terrainDefs)
                if (IsOcean(t)) { hasOcean = true; break; }
            if (!hasOcean) return null;
            if (Integrations.RealisticWater != null)
            {
                TerrainDef ocean = DefDatabase<TerrainDef>.GetNamedSilentFail("WaterOceanShallow");
                if (ocean != null && Integrations.RealisticWater.ours(ocean)) return null;
            }
            return new WavesCompat(b, map, fr, snap, cov, chunks, shiftZ);
        }

        private static bool IsOcean(TerrainDef t) =>
            t != null && (t.defName == "WaterOceanDeep" || t.defName == "WaterOceanShallow");

        private WavesCompat(WavesBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            this.b = b;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            this.chunks = chunks;
            this.shiftZ = shiftZ;
            this.domW = snap.DomainW;
            this.domH = snap.DomainH;

            BuildShoreField();
            if (anyOcean)
            {
                activeByMap[map.uniqueID] = this;
                RegisterShoreProvider();
                SyncExistingShoreField();
            }
        }

        private Func<int, int, float> nativeAlongFirst, nativeWaveSlope;

        private void SyncExistingShoreField()
        {
            if (b.sfPeek == null) return;
            try
            {
                object sf = b.sfPeek(map);
                if (sf != null)
                {
                    SyncToNativeShoreField(sf, fromBuild: false);
                    b.sfRenew?.Invoke(sf);
                    nativeAlongFirst = b.sfAlongFirst?.CreateDelegate<Func<int, int, float>>(sf);
                    nativeWaveSlope = b.sfWaveSlope?.CreateDelegate<Func<int, int, float>>(sf);
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("RimWorld: Waves ShoreField initial sync skipped.", e);
            }
        }

        internal static IEnumerable<CodeInstruction> ShoreFieldBeyondTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            Type sf = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.ShoreField");
            FieldInfo fMapSizeZ = sf == null ? null : AccessTools.Field(sf, "mapSizeZ");
            FieldInfo fMinZ = sf == null ? null : AccessTools.Field(sf, "minZ");
            FieldInfo fSizeZ = sf == null ? null : AccessTools.Field(sf, "sizeZ");
            var list = new List<CodeInstruction>(instructions);
            if (!TryBounds(list, fMapSizeZ, fMinZ, fSizeZ, out int lower, out int upper))
            {
                BtbLog.WarnOnce("Unrecognized Waves ShoreField.Beyond bounds. Leaving both bounds unchanged.");
                return list;
            }
            list[upper].operand = fMinZ;
            list.InsertRange(upper + 1, new[] { new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, fSizeZ), new CodeInstruction(OpCodes.Add) });
            list[lower] = new CodeInstruction(OpCodes.Ldarg_0);
            list.Insert(lower + 1, new CodeInstruction(OpCodes.Ldfld, fMinZ));
            return list;
        }

        internal static bool TryBounds(List<CodeInstruction> code, FieldInfo mapSize, FieldInfo min, FieldInfo size,
            out int lower, out int upper)
        {
            lower = upper = -1;
            static bool IntField(FieldInfo field) => field != null && !field.IsStatic && field.FieldType == typeof(int);
            static bool Branch(OpCode op) => op == OpCodes.Blt || op == OpCodes.Blt_S || op == OpCodes.Bge || op == OpCodes.Bge_S;
            if (!IntField(mapSize) || !IntField(min) || !IntField(size)) return false;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldfld && Equals(code[i].operand, mapSize))
                {
                    if (upper >= 0 || i < 2 || i + 1 >= code.Count || code[i-2].opcode != OpCodes.Ldarg_2 ||
                        code[i-1].opcode != OpCodes.Ldarg_0 || !Branch(code[i+1].opcode) || code[i].blocks.Count != 0) return false;
                    upper = i;
                }
                if (i > 0 && i + 1 < code.Count && code[i-1].opcode == OpCodes.Ldarg_2 &&
                    code[i].opcode == OpCodes.Ldc_I4_0 && Branch(code[i+1].opcode))
                {
                    if (lower >= 0 || code[i].labels.Count != 0 || code[i].blocks.Count != 0) return false;
                    lower = i;
                }
            }
            return lower >= 0 && upper == lower + 4;
        }

        internal static void TrueLevelsSurfaceRowsPostfix(Map map, ref int minZ, ref int height)
        {
            if (map == null || minZ != 0 || height != map.Size.z) return;
            TrueLevelsBinding tl = Integrations.TrueLevels;
            object layout = tl?.layoutOf(map);
            if (layout == null) return;
            tl.bandRows(layout, 0, out int lo, out int hi);
            if (lo < 0 || hi < lo || hi >= map.Size.z || (lo == 0 && hi == map.Size.z - 1)) return;
            minZ = lo;
            height = hi - lo + 1;
        }

        internal static void ShoreFieldBuildPostfix(object __instance)
        {
            WavesBinding wb = Integrations.Waves;
            if (wb == null || wb.sfMap == null) return;
            Map m = wb.sfMap.GetValue(__instance) as Map;
            if (m == null || !activeByMap.TryGetValue(m.uniqueID, out WavesCompat wc) || !wc.anyOcean) return;
            wc.SyncToNativeShoreField(__instance, fromBuild: true);
        }

        private void SyncToNativeShoreField(object sf, bool fromBuild)
        {
            if (syncingNative || sf == null || b.sfSigned == null || b.sfCalm == null) return;
            syncingNative = true;
            try
            {
                int sfW = (int)b.sfSizeX.GetValue(sf);
                int sfH = (int)b.sfSizeZ.GetValue(sf);
                int sfMinZ = (int)b.sfMinZ.GetValue(sf);
                if (sfW != snap.sizeX || sfH != snap.sizeZ || sfMinZ != fr.originZ) return;

                byte[] sfK = b.sfKind?.GetValue(sf) as byte[];
                float[] sfS = b.sfSigned.GetValue(sf) as float[];
                float[] sfC = b.sfCalm.GetValue(sf) as float[];
                if (sfS == null || sfC == null || sfS.Length != sfW * sfH || sfC.Length != sfW * sfH) return;

                if (fromBuild)
                {
                    if (ShoreChanged())
                    {
                        BuildShoreField();
                        built = false;
                    }
                    else
                    {
                        FieldVersion++;
                        checkNative = true;
                    }
                }

                int wx = snap.widthX, wz = snap.widthZ;
                for (int lz = 0; lz < sfH; lz++)
                {
                    int dzEdge = Math.Min(lz, sfH - 1 - lz);
                    int sRow = lz * sfW;
                    int dRow = (lz + wz) * domW;
                    for (int lx = 0; lx < sfW; lx++)
                    {
                        int edgeDist = Math.Min(dzEdge, Math.Min(lx, sfW - 1 - lx));
                        if (edgeDist >= 24) continue;
                        int sIdx = sRow + lx;
                        if (sfK != null && sfK[sIdx] == 1) continue;
                        int dIdx = dRow + (lx + wx);
                        float w = 1f - Smooth(18f, 24f, edgeDist);
                        sfS[sIdx] = Mathf.Lerp(sfS[sIdx], signedDist[dIdx], w);
                        sfC[sIdx] = Mathf.Lerp(sfC[sIdx], calmDist[dIdx], w);
                    }
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("RimWorld: Waves ShoreField border sync failed.", e);
            }
            finally { syncingNative = false; }
        }

        public void OnCoverageChanged() { }

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            if (!Active) return 0;
            float reach = b.foamReach();
            bool softSurf = Integrations.Spearfishing != null && Integrations.Spearfishing.SoftSurfApplied;
            if (!built || Mathf.Abs(reach - builtFoamReach) > 0.1f || softSurf != builtSoftSurf || (checkNative && NativeChanged()))
            {
                BuildChunkMeshes(softSurf);
                builtFoamReach = reach;
                builtSoftSurf = softSurf;
            }
            checkNative = false;
            if (waveChunks == null) return 0;

            bool glowing = level == 0 && b.glowing();
            bool full = WideBatch.Covers(snap, vMinX, vMinZ, vMaxX, vMaxZ);
            bool broad = full || WideBatch.Partial(vMinZ, vMaxZ);
            WideBatch selected = null;
            if (broad)
            {
                wideWaves ??= new BatchViews();
                selected = wideWaves.Select(full, WideBatch.Detail.Exact, wideSource ??= WideParts);
                selected.Step();
            }
            bool batched = selected?.Usable == true;
            int draws = 0;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            bool updatedFrame = false;

            for (int i = 0; i < waveChunks.Length; i++)
            {
                WaveChunk wc = waveChunks[i];
                if (wc == null) continue;
                if (wc.maxX < vMinX || wc.minX > vMaxX || wc.maxZ < vMinZ || wc.minZ > vMaxZ) continue;
                if (!updatedFrame)
                {
                    EnsureFrameUpdated();
                    updatedFrame = true;
                }
                if (!batched) for (int j = 0; j < wc.baseParts.Count; j++)
                {
                    DrawPart p = wc.baseParts[j];
                    if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                    Graphics.DrawMesh(p.mesh, shifted, p.mat, drawLayer);
                    draws++;
                }
                if (glowing)
                {
                    for (int j = 0; j < wc.glowParts.Count; j++)
                    {
                        DrawPart p = wc.glowParts[j];
                        if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                        Graphics.DrawMesh(p.mesh, shifted, p.mat, drawLayer);
                        draws++;
                    }
                }
            }
            if (batched) draws += selected.Draw(shifted, false, vMinX, vMinZ, vMaxX, vMaxZ);
            return draws;
        }

        internal void EnsureFrameUpdated()
        {
            if (lastFrameUpdate == Time.frameCount) return;
            b.frameUpdate(map);
            lastFrameUpdate = Time.frameCount;
        }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ) => 0;

        private bool ShoreChanged()
        {
            var terrain = map.terrainGrid;
            var edifices = map.edificeGrid;
            for (int z = 0; z < snap.sizeZ; z++)
            {
                int i = (z + snap.widthZ) * domW + snap.widthX;
                for (int x = 0; x < snap.sizeX; x++, i++)
                {
                    IntVec3 cell = fr.Cell(x, z);
                    if (IsOcean(terrain.BaseTerrainAt(cell)) != (kind[i] == 2)) return true;
                    var edifice = edifices[cell];
                    if ((edifice != null && edifice.def.passability == Traversability.Impassable) != blocked[i]) return true;
                }
            }
            return false;
        }

        private bool SoleProvider => registeredProvider != null && b.shoreProviderCount?.Invoke() == 1;

        private bool NativeChanged()
        {
            if (builtGlow != b.planktonLives(map)) return true;
            bool exteriorStable = builtSoleProvider && SoleProvider;
            foreach (var v in samples)
            {
                // Waves samples two cells out plus a corner. Beyond four cells only our
                // unchanged exterior field can contribute when we are the sole provider.
                if (exteriorStable && (v.x < -4 || v.z < -4 || v.x > snap.sizeX + 4 || v.z > snap.sizeZ + 4)) continue;
                if (v.along != AlongFirst(v.x, v.z) || v.slope != WaveSlope(v.x, v.z)) return true;
            }
            return false;
        }

        private void BuildShoreField()
        {
            FieldVersion++;
            int n = domW * domH;
            int wx = snap.widthX, wz = snap.widthZ;
            kind = new byte[n];
            blocked = new bool[n];
            bool anyExtOcean = false;

            TerrainGrid tg = map.terrainGrid;
            EdificeGrid eg = map.edificeGrid;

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
                        TerrainDef td = tg.BaseTerrainAt(c);
                        if (IsOcean(td)) kind[idx] = 2;
                        Building ed = eg[c];
                        blocked[idx] = ed != null && ed.def.passability == Traversability.Impassable;
                    }
                    else
                    {
                        int sIdx = snap.Index(lx, lz);
                        TerrainDef td = snap.terrainDefs[snap.terrain[sIdx]];
                        if (IsOcean(td)) { kind[idx] = 2; anyExtOcean = true; }
                        blocked[idx] = snap.rock[sIdx] != 0 || (snap.ruin != null && snap.ruin[sIdx] != 0);
                    }
                }
            }

            anyOcean = anyExtOcean;
            if (!anyOcean) return;

            var dWater = new float[n];
            var dLand = new float[n];
            for (int i = 0; i < n; i++)
            {
                dWater[i] = kind[i] != 0 ? MaxWater : 0f;
                dLand[i] = kind[i] != 0 ? 0f : MaxLand;
            }
            Chamfer(dWater, domW, domH);
            Chamfer(dLand, domW, domH);

            signedDist = new float[n];
            for (int i = 0; i < n; i++)
                signedDist[i] = kind[i] != 0 ? (dWater[i] - 0.5f) : (0.5f - dLand[i]);

            var tmp = new float[n];
            Blur3(signedDist, tmp, domW, domH);
            Blur3(signedDist, tmp, domW, domH);

            calmDist = new float[n];
            Array.Copy(signedDist, calmDist, n);
            WideBlur19(calmDist, tmp, domW, domH);
            WideBlur19(calmDist, tmp, domW, domH);
        }

        private static void Chamfer(float[] field, int width, int height)
        {
            Sweep(1);
            Sweep(-1);

            void Sweep(int step)
            {
                int x0 = step > 0 ? 0 : width - 1, z0 = step > 0 ? 0 : height - 1;
                int xEnd = step > 0 ? width : -1, zEnd = step > 0 ? height : -1;
                for (int z = z0; z != zEnd; z += step)
                {
                    int row = z * width, previous = row - step * width;
                    for (int x = x0; x != xEnd; x += step)
                    {
                        float distance = field[row + x];
                        if (x != x0) distance = Math.Min(distance, field[row + x - step] + 1f);
                        if (z != z0)
                        {
                            float diagonal = Math.Min(x == 0 ? float.PositiveInfinity : field[previous + x - 1],
                                x + 1 == width ? float.PositiveInfinity : field[previous + x + 1]);
                            distance = Math.Min(distance, Math.Min(field[previous + x] + 1f, diagonal + 1.4142f));
                        }
                        field[row + x] = distance;
                    }
                }
            }
        }

        private static void Blur3(float[] field, float[] scratch, int width, int height)
        {
            Axis(field, scratch, width, height, 1, width);
            Axis(scratch, field, height, width, width, 1);

            static void Axis(float[] input, float[] output, int length, int lines, int step, int stride)
            {
                for (int line = 0; line < lines; line++)
                {
                    int origin = line * stride;
                    for (int i = 0; i < length; i++)
                    {
                        int left = Math.Max(0, i - 1), right = Math.Min(length - 1, i + 1);
                        double sum = input[origin + i * step];
                        if (left != i) sum += input[origin + left * step];
                        if (right != i) sum += input[origin + right * step];
                        output[origin + i * step] = (float)(sum / (right - left + 1));
                    }
                }
            }
        }

        private static void WideBlur19(float[] field, float[] scratch, int width, int height)
        {
            var prefix = new double[Math.Max(width, height) + 1];
            TruncatedAxis(field, scratch, width, height, 1, width, prefix);
            TruncatedAxis(scratch, field, height, width, width, 1, prefix);

            static void TruncatedAxis(float[] input, float[] output, int length, int lines, int step, int stride, Span<double> prefix)
            {
                const int radius = 9;
                prefix[0] = 0;
                for (int line = 0; line < lines; line++)
                {
                    int origin = line * stride;
                    for (int i = 0; i < length; i++) prefix[i + 1] = prefix[i] + input[origin + i * step];
                    double first = input[origin], last = input[origin + (length - 1) * step];
                    for (int i = 0; i < length; i++)
                    {
                        int lower = i - radius, upper = i + radius + 1;
                        double sample = prefix[Math.Min(length, upper)] - prefix[Math.Max(0, lower)];
                        sample += Math.Max(0, -lower) * first + Math.Max(0, upper - length) * last;
                        output[origin + i * step] = (float)(sample / (2 * radius + 1));
                    }
                }
            }
        }

        private void RegisterShoreProvider()
        {
            if (b.addShoreBeyond == null || b.shoreCellCtor == null || b.shoreBeyondDelegateType == null) return;
            try
            {
                MethodInfo helper = typeof(WavesCompat).GetMethod(nameof(QueryShoreCellData), BindingFlags.NonPublic | BindingFlags.Instance);
                ParameterExpression pMap = Expression.Parameter(typeof(Map), "m");
                ParameterExpression pX = Expression.Parameter(typeof(int), "x");
                ParameterExpression pZ = Expression.Parameter(typeof(int), "z");
                ParameterExpression pOut = Expression.Parameter(b.shoreCellType.MakeByRefType(), "cell");

                ParameterExpression vDist = Expression.Variable(typeof(float), "dist");
                ParameterExpression vCalm = Expression.Variable(typeof(float), "calm");
                ParameterExpression vStr = Expression.Variable(typeof(float), "str");
                ParameterExpression vBlk = Expression.Variable(typeof(bool), "blk");
                ParameterExpression vOk = Expression.Variable(typeof(bool), "ok");

                Expression call = Expression.Assign(vOk, Expression.Call(Expression.Constant(this), helper, pMap, pX, pZ, vDist, vCalm, vStr, vBlk));
                Expression makeCell = Expression.New(b.shoreCellCtor,
                    vDist, vStr, Expression.Constant(1f), vCalm,
                    Expression.Constant(false), Expression.Constant(false), vBlk, Expression.Constant(64f));
                Expression assignOut = Expression.IfThenElse(vOk,
                    Expression.Assign(pOut, makeCell),
                    Expression.Assign(pOut, Expression.Default(b.shoreCellType)));

                BlockExpression body = Expression.Block(new[] { vDist, vCalm, vStr, vBlk, vOk }, call, assignOut, vOk);
                registeredProvider = Expression.Lambda(b.shoreBeyondDelegateType, body, pMap, pX, pZ, pOut).Compile();
                b.addShoreBeyond.Invoke(null, new object[] { registeredProvider });
                b.shoreBeyondChanged?.Invoke(null, new object[] { map });
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Waves ShoreBeyondMap registration skipped.", e);
                registeredProvider = null;
            }
        }

        private bool QueryShoreCellData(Map qMap, int physX, int physZ, out float dist, out float calm, out float str, out bool blk)
        {
            dist = -8f; calm = -8f; str = 0f; blk = false;
            if (qMap != map || !anyOcean) return false;
            int lx = physX;
            int lz = physZ - fr.originZ;
            int dx = lx + snap.widthX;
            int dz = lz + snap.widthZ;
            if ((uint)dx >= (uint)domW || (uint)dz >= (uint)domH) return false;
            int idx = dz * domW + dx;
            dist = signedDist[idx];
            calm = calmDist[idx];
            str = kind[idx] == 2 ? 1f : 0f;
            blk = blocked[idx];
            return true;
        }

        internal float Corner(int lx, int lz)
        {
            int wx = snap.widthX, wz = snap.widthZ;
            float sum = 0f; int cnt = 0;
            for (int dz = -1; dz <= 0; dz++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int x = lx + dx + wx, z = lz + dz + wz;
                    if ((uint)x < (uint)domW && (uint)z < (uint)domH) { sum += signedDist[z * domW + x]; cnt++; }
                }
            return cnt > 0 ? sum / cnt : -8f;
        }

        internal float WaveDist(int lx, int lz)
        {
            float c = Corner(lx, lz);
            int x = Mathf.Clamp(lx + snap.widthX, 0, domW - 1);
            int z = Mathf.Clamp(lz + snap.widthZ, 0, domH - 1);
            float cm = calmDist[z * domW + x];
            float t = Mathf.Clamp01((c - 1f) / 9f);
            return Mathf.SmoothStep(c, Mathf.Max(cm, 0f), t);
        }

        internal float Strength(int lx, int lz)
        {
            int wx = snap.widthX, wz = snap.widthZ;
            for (int dz = -2; dz <= 1; dz++)
                for (int dx = -2; dx <= 1; dx++)
                {
                    int x = lx + dx + wx, z = lz + dz + wz;
                    if ((uint)x < (uint)domW && (uint)z < (uint)domH && kind[z * domW + x] == 2) return 1f;
                }
            return 0f;
        }

        private bool IsBlocked(int lx, int lz)
        {
            int wx = snap.widthX, wz = snap.widthZ;
            for (int dz = -1; dz <= 0; dz++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int x = lx + dx + wx, z = lz + dz + wz;
                    if ((uint)x < (uint)domW && (uint)z < (uint)domH && blocked[z * domW + x]) return true;
                }
            return false;
        }

        internal float AlongFirst(int x, int z) => nativeAlongFirst?.Invoke(x, z + fr.originZ) ?? 0.5f;

        internal float WaveSlope(int x, int z) => nativeWaveSlope?.Invoke(x, z + fr.originZ) ?? 1f;

        private void BuildChunkMeshes(bool softSurf)
        {
            DisposeChunks();
            built = true;
            try
            {
                waveChunks = new WaveChunk[chunks.Length];
                float yBase = Altitudes.AltitudeFor(AltitudeLayer.TerrainScatter);
                float cold = 1f - Mathf.Clamp01((map.TileInfo.temperature + 6f) / 24f);
                bool hasGlow = builtGlow = b.planktonLives(map);
                builtSoleProvider = SoleProvider;
                samples.Clear();
                int oz = fr.originZ;

                Material mWet = b.Wet, mWetT = b.WetTurned, mBody = b.Body;
                Material mWeb1 = b.WebOne, mWeb2 = b.WebTwo;
                Material mLace = b.Lace, mLaceT = b.LaceTurned;
                Material mVeil = b.Veil, mVeilT = b.VeilTurned;
                Material mRoller = b.Roller, mRollerT = b.RollerTurned;
                Material mSwash = b.Swash, mSwashT = b.SwashTurned;
                Material mGBand = b.GlowBand, mGSwash = b.GlowSwash, mGSwashT = b.GlowSwashTurned;
                Material[] mGDots = b.GlowDots;

                int capacity = 0;
                foreach (var tile in chunks)
                    capacity = Math.Max(capacity, (tile.maxX - tile.minX + 2) * (tile.maxZ - tile.minZ + 2));
                var scratch = new WaveScratch(capacity);
                var cornerD = new float[capacity];
                var waveD = new float[capacity];
                var strArr = new float[capacity];
                var alongArr = new float[capacity];
                var slopeArr = new float[capacity];
                var blkArr = new bool[capacity];

                for (int ci = 0; ci < chunks.Length; ci++)
                {
                    ExteriorChunk c = chunks[ci];
                    int w = c.maxX - c.minX + 2;
                    int h = c.maxZ - c.minZ + 2;
                    bool anyStr = false;
                    for (int j = 0; j < h; j++)
                    {
                        int lz = c.minZ + j;
                        int r = j * w;
                        for (int k = 0; k < w; k++)
                        {
                            int lx = c.minX + k;
                            // Strictly interior vertices touch no exterior quad.
                            float s = lx > 0 && lx < snap.sizeX && lz > 0 && lz < snap.sizeZ ? 0f : Strength(lx, lz);
                            strArr[r + k] = s;
                            if (s > 0f) anyStr = true;
                        }
                    }
                    if (!anyStr) continue;

                    for (int j = 0; j < h; j++)
                    {
                        int lz = c.minZ + j;
                        int r = j * w;
                        for (int k = 0; k < w; k++)
                        {
                            int lx = c.minX + k;
                            int vi = r + k;
                            cornerD[vi] = Corner(lx, lz);
                            waveD[vi] = WaveDist(lx, lz);
                            if (strArr[vi] > 0f)
                            {
                                alongArr[vi] = AlongFirst(lx, lz);
                                slopeArr[vi] = WaveSlope(lx, lz);
                                blkArr[vi] = IsBlocked(lx, lz);
                                if (nativeAlongFirst != null || nativeWaveSlope != null)
                                    samples.Add((lx, lz, alongArr[vi], slopeArr[vi]));
                            }
                        }
                    }

                    var wc = new WaveChunk { minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ };
                    void Emit(List<DrawPart> dst, Material mat, float y, int turned, bool stopsAtStones, bool needsSlope,
                        Func<float, float, float> alphaFn, Func<float, float, float, Vector2> uvFn,
                        Func<float, float, Color32> colFn = null, Func<float, float, float> patchFn = null)
                    {
                        if (mat == null) return;
                        DrawPart dp = BuildSubLayer(scratch, c, w, h, oz, y, mat, turned, stopsAtStones, needsSlope,
                            cornerD, waveD, strArr, alongArr, slopeArr, blkArr, alphaFn, uvFn, colFn, patchFn);
                        if (dp.mesh != null) dst.Add(dp);
                    }

                    Color32 WaterCol(float d, float s) => WaterColor(d, s, cold);

                    Emit(wc.baseParts, mWet, yBase, 1, true, false, WetAlpha, SwashUv);
                    Emit(wc.baseParts, mWetT, yBase, 2, true, false, WetAlpha, SwashTurnedUv);
                    Emit(wc.baseParts, mBody, yBase, 0, false, false, BodyAlpha, BodyUv, WaterCol);
                    Emit(wc.baseParts, mWeb1, yBase + 0.001f, 0, false, false, OpenLaceAlpha, WebOneUv, null, PatchWebOne);
                    Emit(wc.baseParts, mWeb2, yBase + 0.001f, 0, false, false, OpenLaceAlpha, WebTwoUv, null, PatchWebTwo);
                    if (!softSurf)
                    {
                        Emit(wc.baseParts, mLace, yBase + 0.002f, 1, false, true, LaceAlpha, LaceUv, null, PatchLace);
                        Emit(wc.baseParts, mLaceT, yBase + 0.002f, 2, false, true, LaceAlpha, LaceTurnedUv, null, PatchLace);
                        Emit(wc.baseParts, mVeil, yBase + 0.003f, 1, false, false, VeilAlpha, ShoreUv, WaterCol);
                        Emit(wc.baseParts, mVeilT, yBase + 0.003f, 2, false, false, VeilAlpha, ShoreTurnedUv, WaterCol);
                        Emit(wc.baseParts, mRoller, yBase + 0.004f, 1, false, true, RollerAlpha, ShoreUv);
                        Emit(wc.baseParts, mRollerT, yBase + 0.004f, 2, false, true, RollerAlpha, ShoreTurnedUv);
                    }
                    Emit(wc.baseParts, mSwash, yBase + 0.01f, 1, true, false, SwashAlpha, SwashUv);
                    Emit(wc.baseParts, mSwashT, yBase + 0.01f, 2, true, false, SwashAlpha, SwashTurnedUv);

                    if (hasGlow)
                    {
                        Emit(wc.glowParts, mGBand, yBase + 0.011f, 0, false, false, BandAlpha, BandUv);
                        Emit(wc.glowParts, mGSwash, yBase + 0.012f, 1, true, false, SwashAlpha, SwashUv);
                        Emit(wc.glowParts, mGSwashT, yBase + 0.012f, 2, true, false, SwashAlpha, SwashTurnedUv);
                        if (mGDots != null && mGDots.Length >= 3)
                        {
                            Emit(wc.glowParts, mGDots[0], yBase + 0.013f, 0, true, false, DotsAlpha, DotsOneUv, null, PatchDots);
                            Emit(wc.glowParts, mGDots[1], yBase + 0.013f, 0, true, false, DotsAlpha, DotsTwoUv, null, PatchDots);
                            Emit(wc.glowParts, mGDots[2], yBase + 0.013f, 0, true, false, DotsAlpha, DotsThreeUv, null, PatchDots);
                        }
                    }

                    if (wc.baseParts.Count > 0 || wc.glowParts.Count > 0)
                        waveChunks[ci] = wc;
                }
            }
            catch (Exception e)
            {
                failed = true;
                BtbLog.WarnOnce("RimWorld: Waves exterior build failed.", e);
                DisposeChunks();
            }
        }

        private sealed class WaveScratch
        {
            internal readonly byte[] alpha;
            internal readonly Color32[] colors;
            internal readonly int[] indices;
            internal readonly List<Vector3> vertices = new(128);
            internal readonly List<Vector2> uv = new(128);
            internal readonly List<Color32> tint = new(128);
            internal readonly List<int> triangles = new(256);

            internal WaveScratch(int count)
            {
                alpha = new byte[count];
                colors = new Color32[count];
                indices = new int[count];
            }
        }

        private DrawPart BuildSubLayer(WaveScratch scratch, ExteriorChunk c, int w, int h, int oz, float y, Material mat, int turned, bool stopsAtStones, bool needsSlope,
            float[] cornerD, float[] waveD, float[] strArr, float[] alongArr, float[] slopeArr, bool[] blkArr,
            Func<float, float, float> alphaFn, Func<float, float, float, Vector2> uvFn,
            Func<float, float, Color32> colFn, Func<float, float, float> patchFn)
        {
            var alpha = scratch.alpha;
            var col = scratch.colors;
            var vIdx = scratch.indices;
            Array.Clear(alpha, 0, w * h);
            Array.Clear(col, 0, w * h);
            Array.Fill(vIdx, -1, 0, w * h);

            bool any = false;
            for (int j = 0; j < h; j++)
            {
                int lz = c.minZ + j;
                float pz = lz + oz;
                int r = j * w;
                for (int k = 0; k < w; k++)
                {
                    int lx = c.minX + k;
                    int vi = r + k;
                    float s = strArr[vi];
                    if (s <= 0f) continue;
                    float mult = turned == 1 ? alongArr[vi] : turned == 2 ? (1f - alongArr[vi]) : 1f;
                    if (patchFn != null) mult *= patchFn(lx, pz);
                    if (needsSlope) mult *= slopeArr[vi];
                    if (stopsAtStones && blkArr[vi]) mult = 0f;
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alphaFn(cornerD[vi], s) * mult * 255f), 0, 255);
                    alpha[vi] = a;
                    if (a != 0)
                    {
                        any = true;
                        col[vi] = colFn != null ? colFn(cornerD[vi], s) : new Color32(255, 255, 255, 255);
                    }
                }
            }
            if (!any) return default;

            var verts = scratch.vertices;
            var uvs = scratch.uv;
            var cols = scratch.tint;
            var tris = scratch.triangles;
            verts.Clear();
            uvs.Clear();
            cols.Clear();
            tris.Clear();

            int GetVert(int at)
            {
                if (vIdx[at] >= 0) return vIdx[at];
                int k = at % w, j = at / w;
                int lx = c.minX + k, lz = c.minZ + j;
                float pz = lz + oz;
                int id = verts.Count;
                vIdx[at] = id;
                verts.Add(new Vector3(lx, y, lz + shiftZ));
                Color32 cc = col[at];
                cols.Add(new Color32(cc.r, cc.g, cc.b, alpha[at]));
                uvs.Add(uvFn(lx, pz, waveD[at]));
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
                    int v0 = GetVert(i0), v2 = GetVert(i2), v3 = GetVert(i3), v1 = GetVert(i1);
                    tris.Add(v0); tris.Add(v2); tris.Add(v3);
                    tris.Add(v0); tris.Add(v3); tris.Add(v1);
                }
            }
            if (tris.Count == 0) return default;

            var mesh = new Mesh { name = "BTB_Waves_" + mat.name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            Bounds bounds = mesh.bounds;
            return new DrawPart { mesh = mesh, mat = mat, layer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0,
                minX = bounds.min.x - 1, maxX = bounds.max.x + 1,
                minZ = bounds.min.z - shiftZ - 1, maxZ = bounds.max.z - shiftZ + 1 };
        }

        internal static readonly Func<float, float, float, float> Smooth = BindMeshHelper<Func<float, float, float, float>>("Smooth");
        private static readonly Func<float, float, float> BodyAlpha = BindMeshHelper<Func<float, float, float>>("BodyAlpha");
        internal static readonly Func<float, float, float> LaceAlpha = BindMeshHelper<Func<float, float, float>>("LaceAlpha");
        internal static readonly Func<float, float, float> VeilAlpha = BindMeshHelper<Func<float, float, float>>("VeilAlpha");
        internal static readonly Func<float, float, float> RollerAlpha = BindMeshHelper<Func<float, float, float>>("RollerAlpha");
        private static readonly Func<float, float, float> SwashAlpha = BindMeshHelper<Func<float, float, float>>("SwashAlpha");
        private static readonly Func<float, float, float> WetAlpha = BindMeshHelper<Func<float, float, float>>("WetAlpha");
        private static readonly Func<float, float, float> BandAlpha = BindMeshHelper<Func<float, float, float>>("BandAlpha");
        private static readonly Func<float, float, float> DotsAlpha = BindMeshHelper<Func<float, float, float>>("DotsAlpha");
        private static readonly Func<float, float, float> OpenLaceAlpha = BindMeshHelper<Func<float, float, float>>("OpenLaceAlpha");

        internal static readonly Func<float, float, float, Color32> WaterColor = BindMeshHelper<Func<float, float, float, Color32>>("WaterColor");

        private static readonly Func<float, float, float> PatchWebOne = BindMeshHelper<Func<float, float, float>>("PatchWebOne");
        private static readonly Func<float, float, float> PatchWebTwo = BindMeshHelper<Func<float, float, float>>("PatchWebTwo");
        internal static readonly Func<float, float, float> PatchLace = BindMeshHelper<Func<float, float, float>>("PatchLace");
        private static readonly Func<float, float, float> PatchDots = BindMeshHelper<Func<float, float, float>>("PatchDots");
        internal static readonly Func<float, float, float> Warped = BindMeshHelper<Func<float, float, float>>("Warped");

        internal static readonly Func<float, float, float, Vector2> ShoreUv = BindUv("ShoreUv");
        internal static readonly Func<float, float, float, Vector2> ShoreTurnedUv = BindUv("ShoreTurnedUv");
        internal static readonly Func<float, float, float, Vector2> LaceUv = BindUv("LaceUv");
        internal static readonly Func<float, float, float, Vector2> LaceTurnedUv = BindUv("LaceTurnedUv");
        private static readonly Func<float, float, float, Vector2> BodyUv = BindUv("BodyUv");
        private static readonly Func<float, float, float, Vector2> WebOneUv = BindUv("WebOneUv");
        private static readonly Func<float, float, float, Vector2> WebTwoUv = BindUv("WebTwoUv");
        private static readonly Func<float, float, float, Vector2> SwashUv = BindUv("SwashUv");
        private static readonly Func<float, float, float, Vector2> SwashTurnedUv = BindUv("SwashTurnedUv");
        private static readonly Func<float, float, float, Vector2> BandUv = BindUv("BandUv");
        private static readonly Func<float, float, float, Vector2> DotsOneUv = BindUv("DotsOneUv");
        private static readonly Func<float, float, float, Vector2> DotsTwoUv = BindUv("DotsTwoUv");
        private static readonly Func<float, float, float, Vector2> DotsThreeUv = BindUv("DotsThreeUv");



        internal static void BindMeshHelpers() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(WavesCompat).TypeHandle);

        private static T BindMeshHelper<T>(string name) where T : Delegate
        {
            Type layer = GenTypes.GetTypeInAnyAssembly("RimWorldWaves.SectionLayer_Waves");
            MethodInfo method = AccessTools.Method(layer, name) ?? throw new MissingMethodException(layer?.FullName, name);
            return (T)method.CreateDelegate(typeof(T));
        }

        private static Func<float, float, float, Vector2> BindUv(string name)
        {
            var upstream = BindMeshHelper<Func<float, float, float, Vector3>>(name);
            return (x, z, distance) =>
            {
                Vector3 uv = upstream(x, z, distance);
                return new Vector2(uv.x, uv.y);
            };
        }

        private void DisposeChunks()
        {
            wideWaves?.Release();
            wideWaves = null;
            if (waveChunks == null) return;
            for (int i = 0; i < waveChunks.Length; i++)
            {
                WaveChunk wc = waveChunks[i];
                if (wc == null) continue;
                PrintLayer.Destroy(wc.baseParts);
                PrintLayer.Destroy(wc.glowParts);
            }
            waveChunks = null;
        }

        public void Dispose()
        {
            if (map != null && activeByMap.TryGetValue(map.uniqueID, out WavesCompat cur) && cur == this)
                activeByMap.Remove(map.uniqueID);
            if (registeredProvider != null)
            {
                try
                {
                    b.removeShoreBeyond?.Invoke(null, new object[] { registeredProvider });
                    if (map != null && !map.Disposed) b.shoreBeyondChanged?.Invoke(null, new object[] { map });
                }
                catch (Exception e) { BtbLog.WarnOnce("Waves shoreline provider cleanup failed.", e); }
                registeredProvider = null;
            }
            DisposeChunks();
        }
    }
}
