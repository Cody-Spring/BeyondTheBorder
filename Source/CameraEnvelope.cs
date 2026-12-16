using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public struct CoverageNeed
    {
        public int overX, overZ;
        public float rawX, rawZ;
        public float maxSize, aspect;
        public bool capped;
        public bool known;
    }

    public static class CameraEnvelope
    {
        public const int MaxOverflow = 512;
        public const int Step = 8, Margin = 4;

        private static bool resolved;
        private static Func<int, object> aasbLimits;
        private static FieldInfo limitsZoom, limitsMargin, clampSetting;
        private static Func<object> aasbSettings;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type bounds = AccessTools.TypeByName("AsAboveSoBelow.ABCameraBounds");
                MethodInfo forLevel = bounds == null ? null : AccessTools.Method(bounds, "For");
                Type limits = forLevel?.ReturnType;
                if (forLevel != null && limits != null)
                {
                    aasbLimits = level => forLevel.Invoke(null, new object[] { level });
                    limitsZoom = AccessTools.Field(limits, "maxZoom");
                    limitsMargin = AccessTools.Field(limits, "panMargin");
                }
                Type mod = AccessTools.TypeByName("AsAboveSoBelow.ABMod");
                FieldInfo settings = mod == null ? null : AccessTools.Field(mod, "Settings");
                PropertyInfo settingsProp = settings == null && mod != null ? AccessTools.Property(mod, "Settings") : null;
                if (settings != null) aasbSettings = () => settings.GetValue(null);
                else if (settingsProp != null) aasbSettings = () => settingsProp.GetValue(null);
                Type st = AccessTools.TypeByName("AsAboveSoBelow.ABSettings");
                clampSetting = st == null ? null : AccessTools.Field(st, "clampZoomToLevel");
            }
            catch (Exception e)
            {
                BtbLog.Warning($"Could not read As Above, So Below II's camera limits; its documented defaults are used. {e.Message}");
                aasbLimits = null;
            }
        }

        public static CoverageNeed Required(Map map, Frame fr) => Required(map, fr, 0f);

        public static CoverageNeed Required(Map map, Frame fr, float aspectOverride)
        {
            var need = new CoverageNeed { aspect = 16f / 9f, maxSize = 60f };
            CameraDriver cam = Find.CameraDriver;
            if (cam != null && cam.config != null)
            {
                need.maxSize = cam.config.sizeRange.max;
                need.known = true;
            }
            if (UI.screenWidth > 0 && UI.screenHeight > 0) need.aspect = UI.screenWidth / (float)UI.screenHeight;
            if (aspectOverride > 0f) need.aspect = aspectOverride;
            float panMarginZ = -1f;
            if (fr.banded && Integrations.Bands != null && fr.levelLayout == null)
            {
                Resolve();
                float halfBand = fr.sizeZ * 0.5f, zoomCap = halfBand, margin = 63.5f;
                bool clamp = true;
                try
                {
                    if (aasbLimits != null)
                    {
                        int levels = Mathf.Max(1, Integrations.Bands.bandCount(map) - Integrations.Bands.surfaceBand(map));
                        zoomCap = 0f; margin = 0f;
                        for (int l = 0; l < levels; l++)
                        {
                            object lim = aasbLimits(l);
                            float z = limitsZoom != null ? (float)limitsZoom.GetValue(lim) : 0f;
                            float m = limitsMargin != null ? (float)limitsMargin.GetValue(lim) : 63.5f;
                            zoomCap = Mathf.Max(zoomCap, z > 0f ? z : halfBand);
                            margin = Mathf.Max(margin, m);
                        }
                    }
                    object s = aasbSettings?.Invoke();
                    if (s != null && clampSetting != null) clamp = (bool)clampSetting.GetValue(s);
                }
                catch { zoomCap = halfBand; margin = 63.5f; clamp = true; }
                if (clamp) need.maxSize = Mathf.Min(need.maxSize, zoomCap);
                panMarginZ = Mathf.Max(0f, margin);
            }
            need.rawX = need.maxSize * need.aspect - 2f + 1f;
            need.rawZ = panMarginZ >= 0f ? Mathf.Min(panMarginZ, 1.5f * need.maxSize) + 1f : need.maxSize - 2f + 1f;
            need.overX = Round(need.rawX, ref need.capped);
            need.overZ = Round(need.rawZ, ref need.capped);
            return need;
        }

        private static int Round(float over, ref bool capped)
        {
            int v = Mathf.CeilToInt((Mathf.Max(0f, over) + Margin) / Step) * Step;
            if (v > MaxOverflow) { capped = true; v = MaxOverflow; }
            return v;
        }

        public static void Extents(BorderSettings s, CoverageNeed need, IntVec3 frameSize, out int wx, out int wz)
        {
            int baseW = BorderSettings.ValidWidth(s.width);
            wx = wz = baseW;
            if (s.autoCover)
            {
                wx = Mathf.Max(baseW, need.overX);
                wz = Mathf.Max(baseW, need.overZ);
            }
            while (!Snapshot.ValidExtents(frameSize, wx, wz) && (wx > baseW || wz > baseW))
            {
                if (wx >= wz && wx > baseW) wx -= Step; else wz -= Step;
            }
        }

        public static string Describe(CoverageNeed n) =>
            $"max zoom {n.maxSize:F0}, aspect {n.aspect:F2}: overflow {n.rawX:F0} east/west, {n.rawZ:F0} north/south{(n.capped ? $" (capped at {MaxOverflow})" : "")}";
    }
}
