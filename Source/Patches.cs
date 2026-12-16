using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    [HarmonyPatch(typeof(SectionLayer_LightingOverlay), nameof(SectionLayer_LightingOverlay.Regenerate))]
    public static class Patch_LightingOverlayEastEdge
    {
        public static void Postfix(SectionLayer_LightingOverlay __instance) => ExteriorLocalLight.FixEastEdge(__instance);
    }

    [HarmonyPatch(typeof(MapEdgeClipDrawer), nameof(MapEdgeClipDrawer.DrawClippers))]
    public static class Patch_DrawClippers
    {
        private static Map cachedMap;
        private static BorderComponent cachedComp;
        private static bool? otherRenderer;

        private static int interiorFrame = -1;
        private static Map interiorMap;
        private static bool interiorCurtain;

        public static bool InteriorNow(Map map) => interiorFrame == Time.frameCount && interiorMap == map;

        public static bool InteriorThisFrame => interiorFrame == Time.frameCount;

        public static bool InteriorCurtain => interiorCurtain;

        private static void MarkInterior(Map map, int frame, bool curtain)
        {
            interiorFrame = Integrations.ProgressRenderer == null ? frame : -1;
            interiorMap = map;
            interiorCurtain = curtain;
        }

        private static Map abMap;
        private static object abBand;
        private static BorderComponent abComp;
        private static nint abOffView = -1, abOffCount, abOffHeight, abOffSurface;
        private static int abView, abCount, abHeight, abSurface, abSkip, abGen;
        private static bool abOwns, abCurtainRun;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool AasbSame(Map map)
        {
            object b = abBand;
            return map == abMap && b != null &&
                AasbBands.Raw(b, abOffView) == abView && AasbBands.Raw(b, abOffCount) == abCount &&
                AasbBands.Raw(b, abOffHeight) == abHeight && AasbBands.Raw(b, abOffSurface) == abSurface;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool AasbCurtain(Map map, out bool run)
        {
            run = abCurtainRun;
            return AasbSame(map) && ExteriorRenderer.debugSkip == abSkip && BorderMod.Settings.display && abComp.Ready;
        }

        private static void RecordAasb(Map map, BorderComponent comp, int level)
        {
            AasbBands b = Integrations.Bands;
            if (b == null || AasbBands.rawView < 0 || Integrations.ProgressRenderer != null || !comp.frame.banded || comp.frame.levelLayout != null ||
                !b.TryViewState(map, out object band, out AasbBands.ViewState key))
            {
                if (abMap != null) abGen++;
                abMap = null; abBand = null;
                return;
            }
            if (map != abMap || band != abBand || comp != abComp || key.viewBand != abView || key.bandCount != abCount ||
                key.bandHeight != abHeight || key.surfaceBand != abSurface)
                abGen++;
            abOffView = AasbBands.rawView; abOffCount = AasbBands.rawCount; abOffHeight = AasbBands.rawHeight; abOffSurface = AasbBands.rawSurface;
            abView = key.viewBand; abCount = key.bandCount; abHeight = key.bandHeight; abSurface = key.surfaceBand;
            abSkip = ExteriorRenderer.debugSkip;
            abOwns = level >= 0;
            abCurtainRun = !abOwns || (abSkip & ExteriorRenderer.KeepAasbCurtain) != 0;
            abComp = comp; abBand = band; abMap = map;
        }

        private static Map gateMap;
        private static BorderComponent gateComp;
        private static int gateMinX, gateMinZ, gateMaxX, gateMaxZ;
        private static bool gateResult, gateAasb, gateMarks;
        private static int gateGen;
        private static bool? gateUsable;

        [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "lastViewRect")]
        private static extern ref CellRect LastViewRect(CameraDriver driver);
        [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "lastViewRectGetFrame")]
        private static extern ref int LastViewRectFrame(CameraDriver driver);

        private static bool GateUsable()
        {
            if (gateUsable.HasValue) return gateUsable.Value;
            bool ok;
            try
            {
                _ = LastViewRectFrame(null);
                _ = LastViewRect(null);
                ok = true;
                Patches info = Harmony.GetPatchInfo(AccessTools.PropertyGetter(typeof(CameraDriver), nameof(CameraDriver.CurrentViewRect)));
                if (info != null)
                    foreach (string owner in info.Owners)
                        if (owner != TrueLevelsBinding.HarmonyId && owner != AasbBands.AasbHarmonyId) { ok = false; break; }
            }
            catch (Exception) { ok = false; }
            gateUsable = ok;
            return ok;
        }

        private static void SetGate(Map map, BorderComponent comp, int minX, int minZ, int maxX, int maxZ, bool result, bool marks = true)
        {
            bool aasb = comp.frame.banded && comp.frame.levelLayout == null;
            if (Integrations.ProgressRenderer != null || Integrations.IsoRim != null || (aasb && (abMap != map || abComp != comp)) || !GateUsable())
            {
                gateMap = null;
                return;
            }
            gateMap = map; gateComp = comp; gateResult = result; gateAasb = aasb; gateMarks = marks; gateGen = abGen;
            gateMinX = minX; gateMinZ = minZ; gateMaxX = maxX; gateMaxZ = maxZ;
        }

        private static BorderComponent CompFor(Map map)
        {
            if (map != cachedMap)
            {
                cachedMap = map;
                cachedComp = map.GetComponent<BorderComponent>();
            }
            BorderComponent comp = cachedComp;
            if (comp == null || !comp.Ready) return null;
            otherRenderer ??= OtherEdgeRendererPresent();
            return otherRenderer.Value ? null : comp;
        }

        public static bool HandlesBandCurtain(Map map)
        {
            if (AasbSame(map) && BorderMod.Settings.display && abComp.Ready) return abOwns;
            if (!BorderMod.Settings.display || map == null) return false;
            BorderComponent comp = CompFor(map);
            if (comp == null || !comp.frame.banded) return false;
            if (!LevelBands.Shown(map, comp.frame, out int level, out _, out _)) return false;
            RecordAasb(map, comp, level);
            return level >= 0;
        }

        public static bool HandlesUnderground(Map map)
        {
            if (!BorderMod.Settings.display || map == null) return false;
            BorderComponent comp = CompFor(map);
            if (comp == null || comp.frame.levelLayout == null) return false;
            return LevelBands.Shown(map, comp.frame, out int level, out _, out _) && level < 0;
        }

        public static bool HandlesCurtainOrUnderground(Map map)
        {
            if (!BorderMod.Settings.display || map == null) return false;
            BorderComponent comp = CompFor(map);
            if (comp == null || !LevelBands.Shown(map, comp.frame, out int level, out _, out _)) return false;
            RecordAasb(map, comp, level);
            return level >= 0 ? comp.frame.banded : comp.frame.levelLayout != null;
        }

        public static bool DrawsBandedBorder(Map map)
        {
            if (!BorderMod.Settings.display || map == null) return false;
            BorderComponent comp = CompFor(map);
            return comp != null && comp.frame.banded;
        }

        public static bool HandlesMapEdge(Map map)
        {
            if (!BorderMod.Settings.display || map == null) return false;
            BorderComponent comp = CompFor(map);
            if (comp == null) return false;
            if (!comp.frame.banded) return true;
            return LevelBands.Shown(map, comp.frame, out int level, out _, out _) && level >= 0;
        }

        private static Func<CellRect> unclippedView;
        private static readonly AccessTools.FieldRef<int> viewRectFrame =
            AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(CameraDriver), "lastViewRectGetFrame"));

        private static CellRect PhysicalView(out int frame)
        {
            frame = Time.frameCount;
            if (viewRectFrame() != frame) { Probe.Refresh(); _ = Find.CameraDriver.CurrentViewRect; }
            unclippedView ??= System.Linq.Expressions.Expression.Lambda<Func<CellRect>>(
                System.Linq.Expressions.Expression.Field(null, AccessTools.Field(typeof(CameraDriver), "lastViewRect"))).Compile();
            return unclippedView();
        }

        internal static CellRect UnclippedViewRect()
        {
            if (Integrations.IsoRim != null && Integrations.IsoRim.ViewReady)
                return Integrations.IsoRim.ShownViewRect();
            unclippedView ??= System.Linq.Expressions.Expression.Lambda<Func<CellRect>>(
                System.Linq.Expressions.Expression.Field(null, AccessTools.Field(typeof(CameraDriver), "lastViewRect"))).Compile();
            return unclippedView();
        }

        [HarmonyPriority(Priority.High)]
        [HarmonyBefore("isorim.core")]
        public static bool Prefix(Map map)
        {
#if BTB_PROBE
            Probe.hitFlag = false;
            long t0 = Stopwatch.GetTimestamp();
            bool r = PrefixBody(map);
            Probe.Clip(Probe.hitFlag, Stopwatch.GetTimestamp() - t0);
            return r;
        }

        private static bool PrefixBody(Map map)
        {
#endif
            if (map == gateMap)
            {
                int f = Time.frameCount;
                if (LastViewRectFrame(null) == f)
                {
                    ref CellRect v = ref LastViewRect(null);
                    if (v.minX >= gateMinX && v.minZ >= gateMinZ && v.maxX <= gateMaxX && v.maxZ <= gateMaxZ &&
                        BorderMod.Settings.display && gateComp.Ready && (!gateAasb || (gateGen == abGen && AasbSame(map))))
                    {
                        Probe.Hit();
                        if (gateMarks)
                        {
                            interiorFrame = f;
                            interiorMap = map;
                        }
                        if (BtbStats.measureFrames)
                        {
                            BtbStats.frames++;
                            if (!gateResult) BtbStats.fastPathFrames++;
                        }
                        return gateResult;
                    }
                }
                gateMap = null;
            }
            if (Integrations.ProgressRenderer != null && Integrations.ProgressRenderer.IsRendering(map)) return false;
            if (!BorderMod.Settings.display) { interiorFrame = -1; return true; }
            BorderComponent comp = CompFor(map);
            if (comp == null) { interiorFrame = -1; return true; }
            try
            {
                if (!BtbStats.measureFrames) return DrawView(map, comp);
                long t0 = Stopwatch.GetTimestamp();
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                BtbStats.frames++;
                try { return DrawView(map, comp); }
                finally
                {
                    BtbStats.drawTicks += Stopwatch.GetTimestamp() - t0;
                    BtbStats.drawAllocBytes += GC.GetAllocatedBytesForCurrentThread() - a0;
                }
            }
            catch (Exception e)
            {
                interiorFrame = -1;
                comp.Fail(e);
                return true;
            }
        }

        private static bool DrawView(Map map, BorderComponent comp)
        {
            Probe.Full();
            const int margin = (int)ExteriorRenderer.Overhang + 1;
            if (comp.frame.banded)
            {
                if (!LevelBands.Shown(map, comp.frame, out int level, out int bandMinZ, out int bandMaxZ)) { interiorFrame = -1; return true; }
                RecordAasb(map, comp, level);
                if (level < 0)
                {
                    interiorFrame = -1;
                    if (comp.frame.levelLayout == null)
                    {
                        SetGate(map, comp, int.MinValue, int.MinValue, int.MaxValue, int.MaxValue, true, false);
                        return true;
                    }
                    CellRect uv = PhysicalView(out int frameUg);
                    if (uv.minX < margin || uv.minZ < bandMinZ + margin || uv.maxX > comp.frame.sizeX - 1 - margin || uv.maxZ > bandMaxZ - margin)
                    {
                        comp.DrawUnderground(bandMinZ);
                        return false;
                    }
                    MarkInterior(map, frameUg, true);
                    SetGate(map, comp, margin, bandMinZ + margin, comp.frame.sizeX - 1 - margin, bandMaxZ - margin, true);
                    return true;
                }
                CellRect view;
                int frameNow;
                if (Integrations.IsoRim != null && Integrations.IsoRim.ViewReady)
                {
                    _ = Find.CameraDriver.CurrentViewRect;
                    view = Integrations.IsoRim.ShownViewRect();
                    frameNow = Time.frameCount;
                }
                else view = PhysicalView(out frameNow);
                if (view.minX < margin || view.minZ < bandMinZ + margin ||
                    view.maxX > comp.frame.sizeX - 1 - margin || view.maxZ > bandMaxZ - margin)
                {
                    interiorFrame = -1;
                    return !comp.DrawBanded(view, new CellRect(0, bandMinZ, comp.frame.sizeX, bandMaxZ - bandMinZ + 1), level);
                }
                MarkInterior(map, frameNow, true);
                SetGate(map, comp, margin, bandMinZ + margin, comp.frame.sizeX - 1 - margin, bandMaxZ - margin, false);
            }
            else
            {
                CellRect view = Find.CameraDriver.CurrentViewRect;
                IntVec3 size = map.Size;
                if (view.minX < margin || view.minZ < margin || view.maxX >= size.x - margin || view.maxZ >= size.z - margin)
                {
                    interiorFrame = -1;
                    return !comp.Draw(view);
                }
                MarkInterior(map, Time.frameCount, false);
                SetGate(map, comp, margin, margin, size.x - 1 - margin, size.z - 1 - margin, false);
            }
            if (BtbStats.measureFrames) BtbStats.fastPathFrames++;
            return false;
        }

        private static bool OtherEdgeRendererPresent()
        {
            Patches info = Harmony.GetPatchInfo(AccessTools.Method(typeof(MapEdgeClipDrawer), nameof(MapEdgeClipDrawer.DrawClippers)));
            if (info == null) return false;
            foreach (string owner in info.Owners)
            {
                if (owner == BorderMod.HarmonyId) continue;
                if (owner == "isorim.core" && Integrations.IsoRim != null) continue;
                if (owner == ProgressRendererBinding.HarmonyId) continue;
                if (owner == TrueLevelsBinding.HarmonyId && Integrations.TrueLevels != null) continue;
                BtbLog.WarnOnce($"Exterior scenery disabled because {owner} also patches the map edge.");
                return true;
            }
            return false;
        }
    }
}
