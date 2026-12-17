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
    [StaticConstructorOnStartup]
    public static class Integrations
    {
        public static readonly ReGrowthBoulders Boulders;
        public static readonly AasbBands Bands;
        public static readonly TrueLevelsBinding TrueLevels;
        public static readonly BetterMountainsBinding BetterMountains;
        public static readonly FogColors Fog;
        public static readonly SmoothTerrainCompat Smooth;
        public static readonly bool Naname;
        public static readonly ScatteredStones Stones;
        public static readonly RealisticWaterBinding RealisticWater;
        public static readonly WeatherReimaginedBinding WeatherReimagined;
        public static readonly RealisticRainBinding RealisticRain;
        public static readonly WavesBinding Waves;
        public static readonly SpearfishingBinding Spearfishing;
        public static readonly LivingWatersBinding LivingWaters;
        public static readonly QuietWondersBinding QuietWonders;
        public static readonly IsoRimBinding IsoRim;
        public static readonly CelestialLightingBinding CelestialLighting;
        public static readonly RaycastLightingBinding RaycastLighting;
        internal static readonly RimIrisBloom IrisBloom;
        public static readonly ProgressRendererBinding ProgressRenderer;

        static Integrations()
        {
            Boulders = Try("ReGrowth 2", "ReGrowth.BOTR.Core", ReGrowthBoulders.Create);
            Bands = Try("As Above, So Below II", "astryl.AsAboveSoBelow2", AasbBands.Create);
            TrueLevels = Try("True Levels", "TrueLevels.Mod", () => TrueLevelsBinding.Create(installSharedHooks: Bands == null));
            BetterMountains = Try("Better Mountains", "ChaoticEnrico.BetterMountains", BetterMountainsBinding.Create);
            Fog = Try("Fog Color Changer", "ChaoticEnrico.FogColorChanger", FogColors.Create);
            Smooth = Try("Smooth Terrain", "ChaoticEnrico.SmoothTerrain", SmoothTerrainCompat.Create);
            Naname = ModsConfig.IsActive("oels.nanamefloors");
            Stones = Try("Scattered Stones", "Owlchemist.ScatteredStones", ScatteredStones.Create);
            RealisticWater = Try("Realistic Water", "holocenehorror.realisticrivers", RealisticWaterBinding.Create);
            WeatherReimagined = Try("Weather Reimagined", "evileyeguy.weatherreimagined", WeatherReimaginedBinding.Create);
            RealisticRain = Try("Realistic Rain", "holocenehorror.realisticrain", RealisticRainBinding.Create);
            Waves = Try("RimWorld: Waves", "patrickschwarzer.waves", WavesBinding.Create);
            Spearfishing = Try("Wild Waters: Spearfishing", "kylemhb.wildwaters.spearfishing", SpearfishingBinding.Create);
            LivingWaters = Try("RimWorld: Living Waters", "patrickschwarzer.rivers", LivingWatersBinding.Create);
            QuietWonders = Try("Quiet Wonders", "choco.quietwonders", QuietWondersBinding.Create);
            IsoRim = Try("IsoRim Waylith", "Peren.IsoRim17", IsoRimBinding.Create);
            CelestialLighting = Try("Celestial Lighting", "joof.celestiallighting", CelestialLightingBinding.Create);
            RaycastLighting = Try("Raycast Lighting", "Lexif.RaycastLighting", RaycastLightingBinding.Create);
            IrisBloom = Try("RimIris ground bloom", "RimIris.RimIris.Beta", RimIrisBloom.Create);
            ProgressRenderer = Try("Progress Renderer", "neptimus7.progressrenderer", ProgressRendererBinding.Create);
        }

        private static List<Harmony> installing;

        internal static Harmony Hooks(string suffix)
        {
            var owner = new Harmony(BorderMod.HarmonyId + "." + suffix);
            installing?.Add(owner);
            return owner;
        }

        internal static void Rollback(Harmony owner)
        {
            try { owner.UnpatchAll(owner.Id); }
            catch (Exception e) { BtbLog.Warning($"Failed to remove {owner.Id} hooks: {e.Message}"); }
        }

        private static T Try<T>(string name, string packageId, Func<T> create) where T : class
        {
            if (!ModsConfig.IsActive(packageId)) return null;
            installing = new List<Harmony>();
            try
            {
                T t = create();
                if (t != null)
                {
                    installing.Clear();
                    if (BtbLog.Benchmark) BtbLog.Message($"{name} support enabled.");
                }
                else BtbLog.Warning($"{name} is active but its integration points were not found; it is left alone.");
                return t;
            }
            catch (Exception e)
            {
                BtbLog.Warning($"{name} support could not be set up and is left off: {e.Message}");
                return null;
            }
            finally
            {
                var hooks = installing;
                installing = null;
                for (int i = hooks.Count - 1; i >= 0; i--) Rollback(hooks[i]);
            }
        }
    }

    public class ReGrowthBoulders
    {
        public readonly Dictionary<ThingDef, ThingDef> mediumFor = new Dictionary<ThingDef, ThingDef>();
        public readonly Dictionary<ThingDef, ThingDef> largeFor = new Dictionary<ThingDef, ThingDef>();
        public readonly HashSet<ThingDef> all = new HashSet<ThingDef>();

        public static ReGrowthBoulders Create()
        {
            Type props = GenTypes.GetTypeInAnyAssembly("ReGrowthCore.BoulderProperties");
            FieldInfo chunkField = props == null ? null : AccessTools.Field(props, "chunkDefToSpawn");
            if (chunkField == null) return null;
            var r = new ReGrowthBoulders();
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.modExtensions == null || def.graphicData == null) continue;
                foreach (DefModExtension ext in def.modExtensions)
                {
                    if (ext == null || ext.GetType() != props) continue;
                    if (!(chunkField.GetValue(ext) is ThingDef chunk)) continue;
                    if (def.size.x == 2 && def.size.z == 2) r.mediumFor[chunk] = def;
                    else if (def.size.x == 3 && def.size.z == 3) r.largeFor[chunk] = def;
                    else continue;
                    r.all.Add(def);
                }
            }
            return r.all.Count > 0 ? r : null;
        }
    }

    public class AasbBands
    {
        public readonly Func<Map, bool> banded;
        public readonly Func<Map, int> surfaceBand, renderBand, bandCount;
        public readonly Func<Map, int, CellRect> rectOfBand;
        public readonly Func<int, float> scaleForLevels;
        private readonly Func<Map, bool> generationInFlight;
        private readonly MethodInfo curtainDraw;

        public readonly struct ViewState : IEquatable<ViewState>
        {
            public readonly int viewBand, bandCount, bandHeight, surfaceBand;
            public ViewState(int viewBand, int bandCount, int bandHeight, int surfaceBand)
            {
                this.viewBand = viewBand; this.bandCount = bandCount; this.bandHeight = bandHeight; this.surfaceBand = surfaceBand;
            }
            public bool Equals(ViewState o) => viewBand == o.viewBand && bandCount == o.bandCount && bandHeight == o.bandHeight && surfaceBand == o.surfaceBand;
        }

        private readonly Func<Map, object> compOf;
        private readonly Func<object, ViewState> viewState;
        private Map stateMap;
        private object stateComp;

        public bool TryViewState(Map map, out object comp, out ViewState state)
        {
            if (viewState == null || map == null) { comp = null; state = default; return false; }
            if (map != stateMap)
            {
                stateComp = compOf(map);
                stateMap = map;
            }
            comp = stateComp;
            if (comp == null) { state = default; return false; }
            state = viewState(comp);
            return true;
        }

        private object gutterComp;
        private ViewState gutterKey;
        private int gutterSlot, gutterHeight;
        private bool gutterBanded;

        internal const string AasbHarmonyId = "astryl.asabovesobelow";

        internal static nint rawView = -1, rawCount = -1, rawHeight = -1, rawSurface = -1;
        private sealed class RawData { public byte data; }
        private delegate ref int RefInt(object o);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal static int Raw(object o, nint offset) =>
            System.Runtime.CompilerServices.Unsafe.As<byte, int>(ref System.Runtime.CompilerServices.Unsafe.AddByteOffset(
                ref System.Runtime.CompilerServices.Unsafe.As<RawData>(o).data, offset));

        private static void InitRawOffsets(Type bandMap, FieldInfo fv, FieldInfo fc, FieldInfo fh, FieldInfo fs)
        {
            try
            {
                if (bandMap.IsValueType || bandMap.IsArray) return;
                object scratch = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(bandMap);
                nint Offset(FieldInfo f)
                {
                    var dm = new System.Reflection.Emit.DynamicMethod("btb_ref_" + f.Name, typeof(int).MakeByRefType(), new[] { typeof(object) }, typeof(AasbBands).Module, true);
                    var il = dm.GetILGenerator();
                    il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
                    il.Emit(System.Reflection.Emit.OpCodes.Castclass, bandMap);
                    il.Emit(System.Reflection.Emit.OpCodes.Ldflda, f);
                    il.Emit(System.Reflection.Emit.OpCodes.Ret);
                    var get = (RefInt)dm.CreateDelegate(typeof(RefInt));
                    return System.Runtime.CompilerServices.Unsafe.ByteOffset(ref System.Runtime.CompilerServices.Unsafe.As<RawData>(scratch).data,
                        ref System.Runtime.CompilerServices.Unsafe.As<int, byte>(ref get(scratch)));
                }
                nint v = Offset(fv), c = Offset(fc), h = Offset(fh), s = Offset(fs);
                fv.SetValue(scratch, 11); fc.SetValue(scratch, 22); fh.SetValue(scratch, 33); fs.SetValue(scratch, 44);
                if (Raw(scratch, v) != 11 || Raw(scratch, c) != 22 || Raw(scratch, h) != 33 || Raw(scratch, s) != 44) return;
                rawView = v; rawCount = c; rawHeight = h; rawSurface = s;
            }
            catch (Exception e)
            {
                rawView = rawCount = rawHeight = rawSurface = -1;
                if (BtbLog.Benchmark) BtbLog.Warning($"As Above, So Below II view state offsets unavailable. Using full interior checks: {e.Message}");
            }
        }

        public static AasbBands Create()
        {
            Type bands = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABBands");
            Type view = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABBandView");
            Type depth = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABDepthView");
            Type curtain = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABBandCurtain");
            if (bands == null || view == null) return null;
            var a = new AasbBands(bands, view, depth, curtain);
            return a.banded == null || a.surfaceBand == null || a.renderBand == null || a.rectOfBand == null || a.bandCount == null ? null : a;
        }

        private AasbBands(Type bands, Type view, Type depth, Type curtain)
        {
            banded = Del<Func<Map, bool>>(bands, "Banded");
            surfaceBand = Del<Func<Map, int>>(bands, "SurfaceBand");
            bandCount = Del<Func<Map, int>>(bands, "BandCount");
            rectOfBand = Del<Func<Map, int, CellRect>>(bands, "RectOfBand");
            renderBand = Del<Func<Map, int>>(view, "RenderBand");
            scaleForLevels = depth == null ? null : Del<Func<int, float>>(depth, "ScaleForLevels");
            curtainDraw = curtain == null ? null : AccessTools.Method(curtain, "Draw", new[] { typeof(Map) });
            try
            {
                Type bandMap = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABBandMap");
                MethodInfo compOfM = AccessTools.Method(bands, "CompOf", new[] { typeof(Map) });
                FieldInfo fv = bandMap == null ? null : AccessTools.Field(bandMap, "viewBand"), fc = bandMap == null ? null : AccessTools.Field(bandMap, "bandCount"),
                    fh = bandMap == null ? null : AccessTools.Field(bandMap, "bandHeight"), fs = bandMap == null ? null : AccessTools.Field(bandMap, "surfaceBand");
                if (compOfM != null && fv != null && fc != null && fh != null && fs != null &&
                    fv.FieldType == typeof(int) && fc.FieldType == typeof(int) && fh.FieldType == typeof(int) && fs.FieldType == typeof(int))
                {
                    var mp = Expression.Parameter(typeof(Map));
                    compOf = Expression.Lambda<Func<Map, object>>(Expression.Convert(Expression.Call(compOfM, mp), typeof(object)), mp).Compile();
                    var op = Expression.Parameter(typeof(object));
                    var c = Expression.Convert(op, bandMap);
                    ConstructorInfo ctor = typeof(ViewState).GetConstructor(new[] { typeof(int), typeof(int), typeof(int), typeof(int) });
                    viewState = Expression.Lambda<Func<object, ViewState>>(Expression.New(ctor,
                        Expression.Field(c, fv), Expression.Field(c, fc), Expression.Field(c, fh), Expression.Field(c, fs)), op).Compile();
                    InitRawOffsets(bandMap, fv, fc, fh, fs);
                }
            }
            catch (Exception e)
            {
                compOf = null;
                viewState = null;
                if (BtbLog.Benchmark) BtbLog.Warning($"As Above, So Below II view state unavailable. Querying the current level directly: {e.Message}");
            }
            var harmony = Integrations.Hooks("aasb");
            if (curtainDraw != null)
            {
                harmony.Patch(curtainDraw, prefix: new HarmonyMethod(typeof(AasbBands), nameof(CurtainPrefix)));
            }
            BandedHooks.Install(harmony);
            Type below = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.SectionLayer_ABBelowV2");
            MethodInfo foggedForView = below == null ? null : AccessTools.Method(below, "FoggedForView");
            if (foggedForView != null)
            {
                harmony.Patch(foggedForView, postfix: new HarmonyMethod(typeof(AasbBands), nameof(FoggedForViewPostfix)));
                framePatched = true;
            }
            MethodInfo link = AccessTools.Method(typeof(Graphic_Linked), nameof(Graphic_Linked.ShouldLinkWith));
            if (link != null) harmony.Patch(link, postfix: new HarmonyMethod(typeof(AasbBands), nameof(ShouldLinkWithPostfix)));
            Type cap = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.SectionLayer_ABMountainCap");
            MethodInfo capLinked = cap == null ? null : AccessTools.Method(cap, "Linked", new[] { typeof(Map), typeof(TerrainGrid), typeof(TerrainDef), typeof(IntVec3) });
            if (capLinked != null) harmony.Patch(capLinked, postfix: new HarmonyMethod(typeof(AasbBands), nameof(CapLinkedPostfix)));
            Type gen = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABBandedGeneration");
            generationInFlight = gen == null ? null : Del<Func<Map, bool>>(gen, "RealGenerationInFlight");
            if (generationInFlight != null)
            {
                var post = new HarmonyMethod(typeof(AasbBands), nameof(GenerateMapPostfix)) { priority = Priority.Last, after = new[] { AasbHarmonyId } };
                harmony.Patch(AccessTools.Method(typeof(MapGenerator), nameof(MapGenerator.GenerateMap)), postfix: post);
            }
        }

        public bool LayoutPending(Map map) => generationInFlight != null && generationInFlight(map) && !banded(map);

        public static void GenerateMapPostfix() => BorderComponent.LayoutSettled();

        private static T Del<T>(Type t, string name) where T : Delegate
        {
            MethodInfo m = AccessTools.Method(t, name);
            return m == null ? null : (T)Delegate.CreateDelegate(typeof(T), m, false);
        }

        private static bool framePatched;

        public static void WorldOverlayPrefix(Map map, ref float altitude)
        {
            if ((ExteriorRenderer.debugSkip & ExteriorRenderer.KeepWeatherAltitude) != 0 || !Patch_DrawClippers.HandlesBandCurtain(map)) return;
            if (altitude < BorderComponent.WeatherY) altitude = BorderComponent.WeatherY;
        }

        private static readonly float ScreenLift = 0.03658537f;

        public static void ScreenOverlayPrefix(ref float altitude)
        {
            if ((ExteriorRenderer.debugSkip & ExteriorRenderer.KeepWeatherAltitude) != 0 || !Patch_DrawClippers.HandlesBandCurtain(Find.CurrentMap)) return;
            if (altitude < BorderComponent.WeatherY + ScreenLift) altitude = BorderComponent.WeatherY + ScreenLift;
        }

        public static void FoggedForViewPostfix(Map map, IntVec3 b, ref bool __result)
        {
            if (!__result || (ExteriorRenderer.debugSkip & ExteriorRenderer.KeepAasbEdgeFog) != 0) return;
            if (b.InBounds(map) && !InGutter(map, b.z)) return;
            if (!Patch_DrawClippers.DrawsBandedBorder(map)) return;
            __result = false;
        }

        public static void ShouldLinkWithPostfix(IntVec3 c, Thing parent, ref bool __result)
        {
            if (__result || (ExteriorRenderer.debugSkip & ExteriorRenderer.KeepAasbEdgeFog) != 0) return;
            ThingDef d = parent?.def;
            if (d?.building == null || !d.building.isNaturalRock || (d.graphicData.linkFlags & LinkFlags.MapEdge) == 0) return;
            Map map = parent.MapHeld;
            if (map == null || !c.InBounds(map) || !InGutter(map, c.z)) return;
            AasbBands b = Integrations.Bands;
            CellRect r0 = b.rectOfBand(map, 0), r1 = b.rectOfBand(map, 1);
            int slot = r1.minZ - r0.minZ;
            if (slot <= 0 || parent.Position.z / slot < b.surfaceBand(map)) return;
            if (!Patch_DrawClippers.DrawsBandedBorder(map)) return;
            __result = true;
        }

        public static void CapLinkedPostfix(Map map, IntVec3 c, ref bool __result)
        {
            if (__result || map == null || (ExteriorRenderer.debugSkip & ExteriorRenderer.KeepAasbEdgeFog) != 0) return;
            if (!c.InBounds(map) || !InGutter(map, c.z) || !Patch_DrawClippers.DrawsBandedBorder(map)) return;
            BorderComponent comp = map.GetComponent<BorderComponent>();
            if (comp?.levels == null || comp.snap == null) return;
            AasbBands b = Integrations.Bands;
            if (b == null || !b.banded(map) || b.bandCount(map) < 2) return;
            CellRect r0 = b.rectOfBand(map, 0), r1 = b.rectOfBand(map, 1);
            int slot = r1.minZ - r0.minZ, height = r0.Height;
            if (slot <= height) return;
            int surface = b.surfaceBand(map), bandBelow = c.z / slot, offsetInSlot = c.z % slot;
            int level, lz;
            if (offsetInSlot == height && bandBelow > surface) { level = bandBelow - surface; lz = height; }
            else if (offsetInSlot == slot - 1 && bandBelow + 1 > surface) { level = bandBelow + 1 - surface; lz = -1; }
            else return;
            if (level < 1 || level > comp.levels.Count) return;
            if (!comp.snap.InDomain(c.x, lz)) { __result = true; return; }
            byte[] k = comp.levels.RenderKinds(level, false);
            if ((k[comp.snap.Index(c.x, lz)] & LevelLayers.KindMask) != LevelLayers.Open) __result = true;
        }

        private static bool InGutter(Map map, int z)
        {
            AasbBands b = Integrations.Bands;
            if (b == null) return false;
            if (b.TryViewState(map, out object comp, out ViewState key))
            {
                if (comp != b.gutterComp || !key.Equals(b.gutterKey))
                {
                    b.gutterBanded = b.banded(map) && b.bandCount(map) >= 2;
                    if (b.gutterBanded)
                    {
                        CellRect g0 = b.rectOfBand(map, 0), g1 = b.rectOfBand(map, 1);
                        b.gutterSlot = g1.minZ - g0.minZ;
                        b.gutterHeight = g0.Height;
                    }
                    b.gutterComp = comp;
                    b.gutterKey = key;
                }
                return b.gutterBanded && b.gutterSlot > b.gutterHeight && z >= 0 && z % b.gutterSlot >= b.gutterHeight;
            }
            if (!b.banded(map) || b.bandCount(map) < 2) return false;
            CellRect r0 = b.rectOfBand(map, 0), r1 = b.rectOfBand(map, 1);
            int slot = r1.minZ - r0.minZ, height = r0.Height;
            return slot > height && z >= 0 && z % slot >= height;
        }

        public void RefreshLevelEdges(Map map)
        {
            if (!framePatched || map?.mapDrawer == null || !banded(map)) return;
            MapMeshFlagDef flag = DefDatabase<MapMeshFlagDef>.GetNamedSilentFail("AB_BelowThings") ?? MapMeshFlagDefOf.Terrain;
            int surface = surfaceBand(map), count = bandCount(map);
            for (int band = surface + 1; band < count; band++)
            {
                CellRect r = rectOfBand(map, band);
                foreach (IntVec3 c in r.EdgeCells)
                    if ((c.x % 17 == 0) || (c.z % 17 == 0) || c.x == r.maxX || c.z == r.maxZ)
                        map.mapDrawer.MapMeshDirty(c, flag, false, false);
            }
            for (int band = surface; band < count; band++)
            {
                CellRect r = rectOfBand(map, band);
                for (int x = r.minX; x <= r.maxX; x += 17)
                {
                    map.mapDrawer.MapMeshDirty(new IntVec3(x, 0, r.minZ), MapMeshFlagDefOf.Things, false, false);
                    map.mapDrawer.MapMeshDirty(new IntVec3(x, 0, r.maxZ), MapMeshFlagDefOf.Things, false, false);
                }
                map.mapDrawer.MapMeshDirty(new IntVec3(r.maxX, 0, r.minZ), MapMeshFlagDefOf.Things, false, false);
                map.mapDrawer.MapMeshDirty(new IntVec3(r.maxX, 0, r.maxZ), MapMeshFlagDefOf.Things, false, false);
            }
        }

        public static bool CurtainPrefix(Map map)
        {
#if BTB_PROBE
            Probe.hitFlag = false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            bool r = CurtainBody(map);
            Probe.Curtain(Probe.hitFlag, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            return r;
        }

        private static bool CurtainBody(Map map)
        {
#endif
            if (Patch_DrawClippers.AasbCurtain(map, out bool run))
            {
                Probe.Hit();
                return run;
            }
            if (Patch_DrawClippers.InteriorNow(map))
            {
                Probe.Hit();
                return !Patch_DrawClippers.InteriorCurtain || (ExteriorRenderer.debugSkip & ExteriorRenderer.KeepAasbCurtain) != 0;
            }
            return (ExteriorRenderer.debugSkip & ExteriorRenderer.KeepAasbCurtain) != 0 || !Patch_DrawClippers.HandlesCurtainOrUnderground(map);
        }

        public float ScaleForLevels(int levels) => scaleForLevels == null || levels <= 0 ? 1f : scaleForLevels(levels);
    }

    public class FogColors
    {
        private readonly Func<bool> active;
        private readonly Func<Map, object> prepare;
        private readonly Func<object, float, float, Color> sample;

        public static FogColors Create()
        {
            Type mod = GenTypes.GetTypeInAnyAssembly("FogColorChanger.FogColorChangerMod");
            Type settingsT = GenTypes.GetTypeInAnyAssembly("FogColorChanger.FogColorChangerSettings");
            Type rockFog = GenTypes.GetTypeInAnyAssembly("FogColorChanger.LocalRockFog");
            Type palette = rockFog?.GetNestedType("Palette", BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo settings = mod == null ? null : AccessTools.Field(mod, "settings");
            MemberInfo isActive = settingsT == null ? null : (MemberInfo)AccessTools.Property(settingsT, "IsActive") ?? AccessTools.Field(settingsT, "IsActive");
            MemberInfo auto = settingsT == null ? null : (MemberInfo)AccessTools.Property(settingsT, "AutomaticRockColor") ?? AccessTools.Field(settingsT, "AutomaticRockColor");
            MethodInfo prep = rockFog == null ? null : AccessTools.Method(rockFog, "Prepare", new[] { typeof(Map), settingsT });
            MethodInfo smp = palette == null ? null : AccessTools.Method(palette, "Sample", new[] { typeof(float), typeof(float) });
            if (settings == null || isActive == null || auto == null || prep == null || smp == null) return null;

            Expression s = Expression.MakeMemberAccess(null, settings);
            Expression notNull = Expression.NotEqual(s, Expression.Constant(null, settingsT));
            var activeExpr = Expression.AndAlso(notNull, Expression.AndAlso(
                Expression.Convert(Expression.MakeMemberAccess(s, isActive), typeof(bool)),
                Expression.Convert(Expression.MakeMemberAccess(s, auto), typeof(bool))));
            var mapP = Expression.Parameter(typeof(Map));
            var objP = Expression.Parameter(typeof(object));
            var xP = Expression.Parameter(typeof(float));
            var zP = Expression.Parameter(typeof(float));
            return new FogColors(
                Expression.Lambda<Func<bool>>(activeExpr).Compile(),
                Expression.Lambda<Func<Map, object>>(Expression.Convert(Expression.Call(prep, mapP, s), typeof(object)), mapP).Compile(),
                Expression.Lambda<Func<object, float, float, Color>>(Expression.Call(Expression.Convert(objP, palette), smp, xP, zP), objP, xP, zP).Compile());
        }

        private FogColors(Func<bool> active, Func<Map, object> prepare, Func<object, float, float, Color> sample)
        {
            this.active = active;
            this.prepare = prepare;
            this.sample = sample;
        }

        public object PaletteFor(Map map) => active() ? prepare(map) : null;

        public Color Sample(object palette, float x, float z) => sample(palette, x, z);
    }

    public class ScatteredStones
    {
        public readonly ThingDef rubble;
        private readonly HashSet<ushort> chunkDefs, cliffDefs;
        private readonly FieldInfo allowOnWater, minF, maxF, offF;
        private readonly Type randomDraw;

        public bool AllowOnWater => (bool)allowOnWater.GetValue(null);
        public bool IsChunk(ThingDef d) => d != null && chunkDefs.Contains(d.index);
        public bool IsCliff(ThingDef d) => d != null && cliffDefs.Contains(d.index);

        public static ScatteredStones Create()
        {
            Type util = GenTypes.GetTypeInAnyAssembly("ScatteredStones.ScatteredStonesUtility");
            Type settings = GenTypes.GetTypeInAnyAssembly("ScatteredStones.ModSettings_ScatteredStones");
            Type rd = GenTypes.GetTypeInAnyAssembly("ScatteredStones.RandomDraw");
            Type mod = GenTypes.GetTypeInAnyAssembly("ScatteredStones.Mod_ScatteredStones");
            ThingDef rubble = DefDatabase<ThingDef>.GetNamedSilentFail("Owl_Filth_Rocks");
            var chunks = util == null ? null : AccessTools.Field(util, "stoneChunks")?.GetValue(null) as HashSet<ushort>;
            var cliffs = util == null ? null : AccessTools.Field(util, "stoneCliff")?.GetValue(null) as HashSet<ushort>;
            FieldInfo water = settings == null ? null : AccessTools.Field(settings, "allowOnWater");
            if (rubble?.graphicData == null || chunks == null || cliffs == null || water == null || rd == null) return null;
            var s = new ScatteredStones(rubble, chunks, cliffs, water, rd);
            MethodInfo write = mod == null ? null : AccessTools.Method(mod, "WriteSettings");
            if (write != null)
                Integrations.Hooks("stones").Patch(write, postfix: new HarmonyMethod(typeof(ScatteredStones), nameof(SettingsWritten)));
            return s;
        }

        private ScatteredStones(ThingDef rubble, HashSet<ushort> chunks, HashSet<ushort> cliffs, FieldInfo water, Type rd)
        {
            this.rubble = rubble;
            chunkDefs = chunks;
            cliffDefs = cliffs;
            allowOnWater = water;
            randomDraw = rd;
            minF = AccessTools.Field(rd, "minSizeModified");
            maxF = AccessTools.Field(rd, "maxSizeModified");
            offF = AccessTools.Field(rd, "offsetRangeModified");
        }

        public bool Spread(ThingDef def, out float minSize, out float maxSize, out float offset)
        {
            minSize = maxSize = 1f; offset = 0f;
            if (def.modExtensions == null) return false;
            foreach (DefModExtension e in def.modExtensions)
            {
                if (e == null || !randomDraw.IsInstanceOfType(e)) continue;
                minSize = (float)minF.GetValue(e);
                maxSize = (float)maxF.GetValue(e);
                offset = (float)offF.GetValue(e);
                return true;
            }
            return false;
        }

        public static void SettingsWritten()
        {
            if (Current.Game == null) return;
            foreach (Map m in Find.Maps) m.GetComponent<BorderComponent>()?.MarkThingsDirty();
        }
    }

    public class ProgressRendererBinding
    {
        public const string HarmonyId = "rimworld.neptimus7.progressrenderer";

        private readonly Type compType;
        private readonly Func<MapComponent, bool> isRendering;
        private Map cachedMap;
        private MapComponent cachedComp;

        public static ProgressRendererBinding Create()
        {
            Type t = GenTypes.GetTypeInAnyAssembly("ProgressRenderer.MapComponent_RenderManager");
            if (t == null || !typeof(MapComponent).IsAssignableFrom(t)) return null;
            PropertyInfo prop = AccessTools.Property(t, "Rendering");
            if (prop == null || prop.PropertyType != typeof(bool)) return null;
            var p = Expression.Parameter(typeof(MapComponent));
            var getter = Expression.Lambda<Func<MapComponent, bool>>(
                Expression.Property(Expression.Convert(p, t), prop), p).Compile();
            return new ProgressRendererBinding(t, getter);
        }

        private ProgressRendererBinding(Type compType, Func<MapComponent, bool> isRendering)
        {
            this.compType = compType;
            this.isRendering = isRendering;
        }

        public bool IsRendering(Map map)
        {
            if (map == null) return false;
            if (map != cachedMap)
            {
                cachedMap = map;
                cachedComp = map.GetComponent(compType);
            }
            return cachedComp != null && isRendering(cachedComp);
        }
    }
}
