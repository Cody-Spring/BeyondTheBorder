using System;
using HarmonyLib;
using RimWorld.Planet;
using RimWorld;
using Verse;

namespace BeyondTheBorder
{
    [HarmonyPatch(typeof(StaticConstructorOnStartupUtility), nameof(StaticConstructorOnStartupUtility.CallAll))]
    public static class ExitBorderStartup
    {
        public static void Postfix() => ExitBorderCompat.Install();
    }

    public static class ExitBorderCompat
    {
        public static bool Enabled { get; private set; }
        private static AasbBands bands;

        public static void Install()
        {
            if (Enabled || !ModsConfig.IsActive("Timuttie.JustLeaveAlready.fork.mitasamodel")) return;
            Type patchType = GenTypes.GetTypeInAnyAssembly("LeaveTheMap.Harmony_ExitMapGrid+ExitMapGrid_MapUsesExitGrid_Patch");
            var target = AccessTools.PropertyGetter(typeof(ExitMapGrid), nameof(ExitMapGrid.MapUsesExitGrid));
            var info = Harmony.GetPatchInfo(target);
            bool loaded = false;
            if (patchType != null && info != null)
                foreach (var patch in info.Postfixes)
                    if (patch.PatchMethod.DeclaringType == patchType) { loaded = true; break; }
            if (!loaded)
            {
                BtbLog.Warning("Just Leave Already is active but its exit-grid patch is not loaded; exit border support is disabled.");
                return;
            }
            bands = Integrations.Bands;
            new Harmony(BorderMod.HarmonyId + ".exitborder").Patch(
                AccessTools.Method(typeof(ExitMapGrid), nameof(ExitMapGrid.ExitMapGridUpdate)),
                prefix: new HarmonyMethod(typeof(ExitBorderCompat), bands != null ? nameof(PrefixBanded) : nameof(Prefix)));
            Enabled = true;
            if (BtbLog.Benchmark) BtbLog.Message("Just Leave Already exit border support enabled.");
        }

        private static Map exitMap;
        private static Faction exitFaction;
        private static bool exitOwn;

        private static bool OwnSettlement(Map map)
        {
            Faction faction = (map.Parent as Settlement)?.Faction;
            if (map != exitMap || faction != exitFaction)
            {
                exitOwn = faction != null && faction == Faction.OfPlayer;
                exitMap = map;
                exitFaction = faction;
            }
            return exitOwn;
        }

        public static bool Prefix(Map ___map)
        {
            if (!BorderMod.Settings.hideExitBorder || ___map == null) return true;
            return !OwnSettlement(___map);
        }

        public static bool PrefixBanded(Map ___map)
        {
            if (___map == null) return true;
            if (BorderMod.Settings.hideExitBorder && OwnSettlement(___map)) return false;
            return bands.renderBand(___map) == bands.surfaceBand(___map) || !bands.banded(___map);
        }
    }
}
