using System;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public class TrueLevelsBinding
    {
        public const string HarmonyId = "TrueLevels.Mod";
        internal const int CurtainLayer = 31;
        private static Func<Camera, bool> isLowerCamera;

        public delegate void BandRowsFn(object layout, int level, out int minZ, out int maxZ);

        public readonly Func<Map, object> layoutOf;
        public readonly BandRowsFn bandRows;
        public readonly Func<Map, int> viewedLevel;
        public readonly Func<object, int> sizeX, surfaceZ, minLevel, maxLevel;

        public static TrueLevelsBinding Create(bool installSharedHooks)
        {
            Type levels = GenTypes.GetTypeInAnyAssembly("TrueLevels.MapLevels");
            Type layout = GenTypes.GetTypeInAnyAssembly("TrueLevels.Helpers.LevelLayout");
            Type view = GenTypes.GetTypeInAnyAssembly("TrueLevels.LevelView");
            if (levels == null || layout == null || view == null) return null;
            MethodInfo layoutOf = AccessTools.Method(levels, "LayoutOf", new[] { typeof(Map) });
            MethodInfo rows = AccessTools.Method(layout, "BandRows", new[] { typeof(int), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
            MethodInfo viewed = AccessTools.Method(view, "ViewedLevel", new[] { typeof(Map) });
            if (layoutOf == null || rows == null || viewed == null) return null;
            var b = new TrueLevelsBinding(layout, layoutOf, rows, viewed);
            if (b.sizeX == null || b.surfaceZ == null || b.minLevel == null || b.maxLevel == null) return null;
            var harmony = Integrations.Hooks("truelevels");
            Type lower = GenTypes.GetTypeInAnyAssembly("TrueLevels.LowerLevelView");
            MethodInfo isLower = lower == null ? null : AccessTools.Method(lower, "IsCameraOfALevelBelow");
            MethodInfo copyCamera = AccessTools.Method(typeof(Camera), nameof(Camera.CopyFrom));
            if (isLower != null && copyCamera != null)
            {
                isLowerCamera = (Func<Camera, bool>)Delegate.CreateDelegate(typeof(Func<Camera, bool>), isLower);
                harmony.Patch(copyCamera, postfix: new HarmonyMethod(typeof(TrueLevelsBinding), nameof(AfterCameraCopy)));
            }
            MethodInfo hide = AccessTools.Method(AccessTools.Inner(view, "HideOtherBands"), "Postfix", new[] { typeof(Map) });
            if (hide != null) harmony.Patch(hide, prefix: new HarmonyMethod(typeof(AasbBands), nameof(AasbBands.CurtainPrefix)));
            else BtbLog.Warning("True Levels: LevelView.HideOtherBands.Postfix not found; its gutter cover will hide the landscape north and south of the surface.");
            if (installSharedHooks) BandedHooks.Install(harmony);
            return b;
        }

        public static void AfterCameraCopy(Camera __instance)
        {
            if (Patch_DrawClippers.InteriorThisFrame) return;
            if (isLowerCamera != null && isLowerCamera(__instance))
                __instance.cullingMask &= ~(1 << CurtainLayer);
        }

        private TrueLevelsBinding(Type layout, MethodInfo layoutOfM, MethodInfo rows, MethodInfo viewed)
        {
            layoutOf = (Func<Map, object>)Delegate.CreateDelegate(typeof(Func<Map, object>), layoutOfM);
            viewedLevel = (Func<Map, int>)Delegate.CreateDelegate(typeof(Func<Map, int>), viewed);
            var o = Expression.Parameter(typeof(object), "layout");
            var lv = Expression.Parameter(typeof(int), "level");
            var mn = Expression.Parameter(typeof(int).MakeByRefType(), "minZ");
            var mx = Expression.Parameter(typeof(int).MakeByRefType(), "maxZ");
            bandRows = Expression.Lambda<BandRowsFn>(Expression.Call(Expression.Convert(o, layout), rows, lv, mn, mx), o, lv, mn, mx).Compile();
            sizeX = Getter(layout, "SizeX");
            surfaceZ = Getter(layout, "SurfaceZ");
            minLevel = Getter(layout, "MinLevel");
            maxLevel = Getter(layout, "MaxLevel");
        }

        private static Func<object, int> Getter(Type t, string name)
        {
            PropertyInfo p = AccessTools.Property(t, name);
            if (p == null || p.PropertyType != typeof(int)) return null;
            var o = Expression.Parameter(typeof(object));
            return Expression.Lambda<Func<object, int>>(Expression.Property(Expression.Convert(o, t), p), o).Compile();
        }

        public int ShownLevel(Map map, object layout)
        {
            int level = viewedLevel(map);
            return level < minLevel(layout) || level > maxLevel(layout) ? 0 : level;
        }
    }

    public static class BandedHooks
    {
        private static bool installed;

        public static void Install(Harmony harmony)
        {
            if (installed) return;
            installed = true;
            MethodInfo things = AccessTools.DeclaredMethod(typeof(SectionLayer_Things), nameof(SectionLayer_Things.Regenerate));
            if (things != null) harmony.Patch(things, postfix: new HarmonyMethod(typeof(OverhangWatch), nameof(OverhangWatch.ThingsRegeneratedPostfix)));
            MethodInfo world = AccessTools.Method(typeof(SkyOverlay), nameof(SkyOverlay.DrawWorldOverlay), new[] { typeof(Map), typeof(UnityEngine.Material), typeof(float), typeof(int) });
            MethodInfo screen = AccessTools.Method(typeof(SkyOverlay), nameof(SkyOverlay.DrawScreenOverlay), new[] { typeof(UnityEngine.Material), typeof(float), typeof(int), typeof(UnityEngine.Camera) });
            if (world != null) harmony.Patch(world, prefix: new HarmonyMethod(typeof(AasbBands), nameof(AasbBands.WorldOverlayPrefix)));
            if (screen != null) harmony.Patch(screen, prefix: new HarmonyMethod(typeof(AasbBands), nameof(AasbBands.ScreenOverlayPrefix)));
        }
    }

    public static class LevelBands
    {
        public static bool Any => Integrations.Bands != null || Integrations.TrueLevels != null;

        private static object tlLayout;
        private static int tlRaw = int.MinValue, tlLevel, tlMin, tlMax;

        private static object abComp;
        private static AasbBands.ViewState abKey;
        private static int abLevel, abMin, abMax;

        public static bool Shown(Map map, in Frame fr, out int level, out int minZ, out int maxZ)
        {
            if (fr.levelLayout != null)
            {
                TrueLevelsBinding tl = Integrations.TrueLevels;
                int raw = tl.viewedLevel(map);
                if (raw != tlRaw || fr.levelLayout != tlLayout)
                {
                    object layout = fr.levelLayout;
                    int lv = raw < tl.minLevel(layout) || raw > tl.maxLevel(layout) ? 0 : raw;
                    tl.bandRows(layout, lv, out int mn, out int mx);
                    tlLevel = lv; tlMin = mn; tlMax = mx;
                    tlLayout = layout; tlRaw = raw;
                }
                level = tlLevel; minZ = tlMin; maxZ = tlMax;
                return true;
            }
            AasbBands b = Integrations.Bands;
            if (b != null && fr.banded)
            {
                Probe.ViewState();
                if (b.TryViewState(map, out object comp, out AasbBands.ViewState key) && Integrations.ProgressRenderer == null)
                {
                    if (comp != abComp || !key.Equals(abKey))
                    {
                        Probe.Provider();
                        int render = b.renderBand(map);
                        CellRect rr = b.rectOfBand(map, render);
                        abLevel = render - b.surfaceBand(map);
                        abMin = rr.minZ; abMax = rr.maxZ;
                        abComp = comp; abKey = key;
                    }
                    level = abLevel; minZ = abMin; maxZ = abMax;
                    return true;
                }
                Probe.Fallback();
                int r = b.renderBand(map);
                level = r - b.surfaceBand(map);
                CellRect rect = b.rectOfBand(map, r);
                minZ = rect.minZ;
                maxZ = rect.maxZ;
                return true;
            }
            level = minZ = maxZ = 0;
            return false;
        }

        public static string ProviderName(in Frame fr) => fr.levelLayout != null ? "True Levels" : "As Above, So Below II";
    }
}
