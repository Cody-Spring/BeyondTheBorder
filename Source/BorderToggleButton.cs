using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    [StaticConstructorOnStartup]
    public static class BorderToggleButton
    {
        private static Texture2D icon;
        private static Texture2D Icon => icon ??= ContentFinder<Texture2D>.Get("UI/BTBBorderToggle", false) ?? BaseContent.BadTex;

        private static readonly Harmony harmony = new Harmony(BorderMod.HarmonyId + ".toggle");
        private static MethodInfo target;
        private static bool installed, unavailable;

        public static bool Wanted(BorderSettings s) => s != null && s.showBorderToggle && s.playableBorder != PlayableBorderStyle.Off;

        public static void Refresh()
        {
            bool want = Wanted(BorderMod.Settings);
            if (want == installed || unavailable) return;
            try
            {
                target ??= AccessTools.Method(typeof(PlaySettings), nameof(PlaySettings.DoPlaySettingsGlobalControls), new[] { typeof(WidgetRow), typeof(bool) });
                if (target == null)
                {
                    unavailable = true;
                    BtbLog.Warning("PlaySettings.DoPlaySettingsGlobalControls not found; the border toggle button is unavailable.");
                    return;
                }
                if (want) harmony.Patch(target, postfix: new HarmonyMethod(typeof(BorderToggleButton), nameof(Postfix)));
                else harmony.Unpatch(target, HarmonyPatchType.Postfix, harmony.Id);
                installed = want;
            }
            catch (Exception e)
            {
                unavailable = true;
                BtbLog.Warning($"Border toggle button not installed: {e.Message}");
            }
        }

        public static void Postfix(WidgetRow row, bool worldView)
        {
            if (worldView || row == null) return;
            BorderSettings s = BorderMod.Settings;
            if (s == null || s.playableBorder == PlayableBorderStyle.Off) return;
            bool shown = s.borderLineVisible;
            row.ToggleableIcon(ref shown, Icon, "BTB_BorderToggleTip".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            if (shown != s.borderLineVisible)
            {
                s.borderLineVisible = shown;
                s.Write();
            }
        }

    }
}
