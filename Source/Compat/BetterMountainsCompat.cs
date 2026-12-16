using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace BeyondTheBorder
{
    public class BetterMountainsBinding
    {
        public static BetterMountainsBinding Create()
        {
            Type refresh = GenTypes.GetTypeInAnyAssembly("BetterMountains.LiveMapRefresh");
            MethodInfo all = refresh == null ? null : AccessTools.Method(refresh, "RefreshAll");
            if (all == null) return null;
            Integrations.Hooks("bettermountains").Patch(all, postfix: new HarmonyMethod(typeof(BetterMountainsBinding), nameof(RefreshAllPostfix)));
            return new BetterMountainsBinding();
        }

        public static void RefreshAllPostfix()
        {
            if (Current.Game == null || Find.Maps == null) return;
            foreach (Map m in Find.Maps) m.GetComponent<BorderComponent>()?.MarkThingsDirty();
        }
    }
}
