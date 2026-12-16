using System;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public sealed class RaycastLightingBinding
    {
        private delegate void ApplyGrade(float contrast, float saturation, ref float red, ref float green, ref float blue);
        private readonly ApplyGrade applyGrade;
        private readonly Func<bool> getActive;
        private readonly Func<float> getContrast;
        private readonly Func<float> getLightSat;
        private readonly Func<float> getIndoorDarkness;
        private readonly Func<bool> getStackDarkness;
        private readonly Func<float> getSkyKept;
        private readonly Func<bool> getShaderLook;

        public static RaycastLightingBinding Create()
        {
            Type mod = GenTypes.GetTypeInAnyAssembly("RaycastLighting.Integration.RaycastLightingMod");
            if (mod == null) return null;
            PropertyInfo activeP = AccessTools.Property(mod, "Active");
            PropertyInfo settingsP = AccessTools.Property(mod, "Settings");
            if (activeP == null || settingsP == null) return null;
            Type setT = settingsP.PropertyType;
            Type skyPatches = GenTypes.GetTypeInAnyAssembly("RaycastLighting.Integration.SkyPatches");
            Type overlayMats = GenTypes.GetTypeInAnyAssembly("RaycastLighting.Integration.OverlayMaterials");
            Type grade = GenTypes.GetTypeInAnyAssembly("RaycastLighting.Core.ColourGrade");
            MethodInfo apply = grade != null ? AccessTools.Method(grade, "Apply", new[] { typeof(float), typeof(float), typeof(float).MakeByRefType(), typeof(float).MakeByRefType(), typeof(float).MakeByRefType() }) : null;
            if (apply == null || !apply.IsStatic || apply.ReturnType != typeof(void)) return null;
            return new RaycastLightingBinding(activeP, settingsP, setT, skyPatches, overlayMats, apply);
        }

        private RaycastLightingBinding(PropertyInfo activeP, PropertyInfo settingsP, Type setT, Type skyPatches, Type overlayMats, MethodInfo apply)
        {
            applyGrade = (ApplyGrade)Delegate.CreateDelegate(typeof(ApplyGrade), apply);
            getActive = Expression.Lambda<Func<bool>>(Expression.Property(null, activeP)).Compile();
            getContrast = CompileSettingField<float>(settingsP, setT, "contrast", 1f);
            getLightSat = CompileSettingField<float>(settingsP, setT, "lightSaturation", 1f);
            getIndoorDarkness = CompileSettingField<float>(settingsP, setT, "indoorDarkness", 0f);
            getStackDarkness = CompileSettingField<bool>(settingsP, setT, "stackDarkness", true);
            getSkyKept = CompileStaticProp<float>(skyPatches, "SkyKept", 1f);
            getShaderLook = CompileStaticProp<bool>(overlayMats, "ShaderLook", true);
        }

        private static Func<T> CompileSettingField<T>(PropertyInfo settingsP, Type setT, string fieldName, T fallback)
        {
            FieldInfo f = AccessTools.Field(setT, fieldName);
            if (f == null || f.FieldType != typeof(T)) return () => fallback;
            MemberExpression settingsExpr = Expression.Property(null, settingsP);
            return Expression.Lambda<Func<T>>(
                Expression.Condition(
                    Expression.NotEqual(settingsExpr, Expression.Constant(null, setT)),
                    Expression.Field(settingsExpr, f),
                    Expression.Constant(fallback))).Compile();
        }

        private static Func<T> CompileStaticProp<T>(Type t, string propName, T fallback)
        {
            if (t == null) return () => fallback;
            PropertyInfo p = AccessTools.Property(t, propName);
            if (p == null || p.PropertyType != typeof(T) || p.GetGetMethod(true)?.IsStatic != true) return () => fallback;
            return Expression.Lambda<Func<T>>(Expression.Property(null, p)).Compile();
        }

        public void GetLook(out bool active, out float contrast, out float lightSat, out float roofScale)
        {
            active = getActive();
            if (!active)
            {
                contrast = 1f;
                lightSat = 1f;
                roofScale = 1f;
                return;
            }
            contrast = getContrast();
            lightSat = getLightSat();
            float indoor = getIndoorDarkness();
            float baseScale = 1f + indoor * 1.55f;
            if (!getShaderLook() || getStackDarkness())
            {
                roofScale = baseScale;
                return;
            }
            float kept = getSkyKept();
            if (kept >= 1f) { roofScale = baseScale; return; }
            if (kept <= 0f) { roofScale = 1f; return; }
            const float roofedCover = 100f / 255f;
            float target = Mathf.Min(1f, roofedCover * baseScale);
            float adjusted = 1f - (1f - target) / kept;
            roofScale = Mathf.Max(roofedCover, adjusted) / roofedCover;
        }

        public void GradeCorner(ref Color32 color, bool roofed, float contrast, float sat, float roofScale)
        {
            if ((color.r | color.g | color.b) != 0 && (Mathf.Abs(contrast - 1f) > 0.0001f || Mathf.Abs(sat - 1f) > 0.0001f))
            {
                float r = color.r / 255f, g = color.g / 255f, b = color.b / 255f;
                applyGrade(contrast, sat, ref r, ref g, ref b);
                float maxCh = Mathf.Max(r, Mathf.Max(g, b));
                float norm = maxCh > 1f ? 255f / maxCh : 255f;
                color.r = (byte)Mathf.Clamp(Mathf.RoundToInt(r * norm), 0, 255);
                color.g = (byte)Mathf.Clamp(Mathf.RoundToInt(g * norm), 0, 255);
                color.b = (byte)Mathf.Clamp(Mathf.RoundToInt(b * norm), 0, 255);
            }
            if (roofed && roofScale > 1.001f)
            {
                byte scaled = (byte)Mathf.Clamp(Mathf.RoundToInt(100f * roofScale), 0, 255);
                if (color.a < scaled) color.a = scaled;
            }
        }
    }
}
