using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public enum BorderRimSide { Outside, Inside, Both }
    public enum BorderRimFalloff { Linear, Smooth, Hard }

    public class BorderLineSettings : IExposable
    {
        public static int Version;

        public float r = 1f, g = 1f, b = 1f;
        public float opacity = 1f;
        public float width = 0.1f;
        public float widthPx = 3f;
        public bool pixelWidth;
        public bool outline = true;
        public float outlineR, outlineG, outlineB;
        public float outlineOpacity = 0.75f;
        public float outlineMul = 0.6f;
        public float offset;
        public float nightDim;
        public float hideZoom;
        public bool snapCorners = true;
        public float dashLength = 0.6f;
        public float gapLength = 0.4f;
        public float dotSpacing = 1f;
        public float doubleSpacing = 2.5f;
        public float rimDepth = 1f;
        public BorderRimSide rimSide = BorderRimSide.Outside;
        public BorderRimFalloff rimFalloff = BorderRimFalloff.Linear;
        public float glowRadius = 4f;
        public float glowIntensity = 0.7f;
        public float armLength = 6f;

        public Color LineColor => new Color(r, g, b, opacity);
        public Color OutlineColor => new Color(outlineR, outlineG, outlineB, outlineOpacity);

        public BorderLineSettings Copy() => (BorderLineSettings)MemberwiseClone();

        public int Signature()
        {
            unchecked
            {
                int h = 17;
                void F(float v) { h = h * 31 + Mathf.RoundToInt(v * 1000f); }
                F(r); F(g); F(b); F(opacity); F(width); F(widthPx); F(pixelWidth ? 1 : 0); F(outline ? 1 : 0);
                F(outlineR); F(outlineG); F(outlineB); F(outlineOpacity); F(outlineMul); F(offset); F(nightDim);
                F(hideZoom); F(snapCorners ? 1 : 0); F(dashLength); F(gapLength); F(dotSpacing); F(doubleSpacing);
                F(rimDepth); F((int)rimSide); F((int)rimFalloff); F(glowRadius); F(glowIntensity); F(armLength);
                return h;
            }
        }

        public static BorderLineSettings Default(PlayableBorderStyle style)
        {
            var p = new BorderLineSettings();
            switch (style)
            {
                case PlayableBorderStyle.SurveyDashes:
                    p.r = 0.77f; p.g = 0.79f; p.b = 0.77f; p.opacity = 0.95f;
                    p.width = 0.055f; p.widthPx = 2f;
                    p.outlineR = 0.08f; p.outlineG = 0.09f; p.outlineB = 0.10f; p.outlineOpacity = 0.75f;
                    p.outlineMul = 0.6f;
                    break;
                case PlayableBorderStyle.ShadedRim:
                    p.r = 0.10f; p.g = 0.11f; p.b = 0.12f; p.opacity = 0.34f;
                    p.outline = false;
                    break;
                case PlayableBorderStyle.SolidLine:
                    p.r = 0.85f; p.g = 0.86f; p.b = 0.84f; p.opacity = 0.85f;
                    p.width = 0.06f; p.widthPx = 2f;
                    p.outlineR = 0.08f; p.outlineG = 0.09f; p.outlineB = 0.10f; p.outlineOpacity = 0.6f;
                    p.outlineMul = 0.5f;
                    break;
                case PlayableBorderStyle.Dotted:
                    p.r = 0.77f; p.g = 0.79f; p.b = 0.77f; p.opacity = 0.9f;
                    p.width = 0.16f; p.widthPx = 5f;
                    p.outlineR = 0.08f; p.outlineG = 0.09f; p.outlineB = 0.10f; p.outlineOpacity = 0.7f;
                    p.outlineMul = 0.25f;
                    p.dotSpacing = 1f;
                    p.hideZoom = 10f;
                    break;
                case PlayableBorderStyle.DoubleLine:
                    p.r = 0.85f; p.g = 0.86f; p.b = 0.84f; p.opacity = 0.85f;
                    p.width = 0.04f; p.widthPx = 1.5f;
                    p.outlineR = 0.08f; p.outlineG = 0.09f; p.outlineB = 0.10f; p.outlineOpacity = 0.5f;
                    p.outlineMul = 0.5f;
                    p.doubleSpacing = 3f;
                    break;
                case PlayableBorderStyle.SoftGlow:
                    p.r = 0.62f; p.g = 0.84f; p.b = 1.00f; p.opacity = 0.8f;
                    p.width = 0.05f; p.widthPx = 2f;
                    p.outline = false;
                    p.glowRadius = 5f; p.glowIntensity = 0.6f;
                    p.nightDim = 0f;
                    break;
                case PlayableBorderStyle.CornerBrackets:
                    p.r = 0.85f; p.g = 0.86f; p.b = 0.84f; p.opacity = 0.9f;
                    p.width = 0.1f; p.widthPx = 3f;
                    p.outlineR = 0.08f; p.outlineG = 0.09f; p.outlineB = 0.10f; p.outlineOpacity = 0.7f;
                    p.outlineMul = 0.4f;
                    p.armLength = 6f;
                    break;
            }
            return p;
        }

        public void Clamp()
        {
            r = BorderSettings.Snap(r, 0f, 1f, 0.01f);
            g = BorderSettings.Snap(g, 0f, 1f, 0.01f);
            b = BorderSettings.Snap(b, 0f, 1f, 0.01f);
            opacity = BorderSettings.Snap(opacity, 0f, 1f, 0.01f);
            width = BorderSettings.Snap(width, 0.01f, 0.5f, 0.005f);
            widthPx = BorderSettings.Snap(widthPx, 1f, 16f, 0.5f);
            outlineR = BorderSettings.Snap(outlineR, 0f, 1f, 0.01f);
            outlineG = BorderSettings.Snap(outlineG, 0f, 1f, 0.01f);
            outlineB = BorderSettings.Snap(outlineB, 0f, 1f, 0.01f);
            outlineOpacity = BorderSettings.Snap(outlineOpacity, 0f, 1f, 0.01f);
            outlineMul = BorderSettings.Snap(outlineMul, 0.1f, 2f, 0.05f);
            offset = BorderSettings.Snap(offset, -1f, 1f, 0.05f);
            nightDim = BorderSettings.Snap(nightDim, 0f, 1f, 0.05f);
            hideZoom = BorderSettings.Snap(hideZoom, 0f, 40f, 1f);
            dashLength = BorderSettings.Snap(dashLength, 0.1f, 4f, 0.05f);
            gapLength = BorderSettings.Snap(gapLength, 0.05f, 4f, 0.05f);
            dotSpacing = BorderSettings.Snap(dotSpacing, 0.25f, 4f, 0.05f);
            doubleSpacing = BorderSettings.Snap(doubleSpacing, 1.5f, 10f, 0.1f);
            rimDepth = BorderSettings.Snap(rimDepth, 0.25f, 6f, 0.25f);
            if ((int)rimSide < 0 || (int)rimSide > 2) rimSide = BorderRimSide.Outside;
            if ((int)rimFalloff < 0 || (int)rimFalloff > 2) rimFalloff = BorderRimFalloff.Linear;
            glowRadius = BorderSettings.Snap(glowRadius, 1f, 20f, 0.5f);
            glowIntensity = BorderSettings.Snap(glowIntensity, 0f, 1f, 0.05f);
            armLength = BorderSettings.Snap(armLength, 1f, 40f, 1f);
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref r, "r", 1f, true);
            Scribe_Values.Look(ref g, "g", 1f, true);
            Scribe_Values.Look(ref b, "b", 1f, true);
            Scribe_Values.Look(ref opacity, "opacity", 1f, true);
            Scribe_Values.Look(ref width, "width", 0.1f, true);
            Scribe_Values.Look(ref widthPx, "widthPx", 3f, true);
            Scribe_Values.Look(ref pixelWidth, "pixelWidth", false, true);
            Scribe_Values.Look(ref outline, "outline", true, true);
            Scribe_Values.Look(ref outlineR, "outlineR", 0f, true);
            Scribe_Values.Look(ref outlineG, "outlineG", 0f, true);
            Scribe_Values.Look(ref outlineB, "outlineB", 0f, true);
            Scribe_Values.Look(ref outlineOpacity, "outlineOpacity", 0.75f, true);
            Scribe_Values.Look(ref outlineMul, "outlineMul", 0.6f, true);
            Scribe_Values.Look(ref offset, "offset", 0f, true);
            Scribe_Values.Look(ref nightDim, "nightDim", 0f, true);
            Scribe_Values.Look(ref hideZoom, "hideZoom", 0f, true);
            Scribe_Values.Look(ref snapCorners, "snapCorners", true, true);
            Scribe_Values.Look(ref dashLength, "dashLength", 0.6f, true);
            Scribe_Values.Look(ref gapLength, "gapLength", 0.4f, true);
            Scribe_Values.Look(ref dotSpacing, "dotSpacing", 1f, true);
            Scribe_Values.Look(ref doubleSpacing, "doubleSpacing", 2.5f, true);
            Scribe_Values.Look(ref rimDepth, "rimDepth", 1f, true);
            Scribe_Values.Look(ref rimSide, "rimSide", BorderRimSide.Outside, true);
            Scribe_Values.Look(ref rimFalloff, "rimFalloff", BorderRimFalloff.Linear, true);
            Scribe_Values.Look(ref glowRadius, "glowRadius", 4f, true);
            Scribe_Values.Look(ref glowIntensity, "glowIntensity", 0.7f, true);
            Scribe_Values.Look(ref armLength, "armLength", 6f, true);
        }
    }

    public static class BorderLinePattern
    {
        public static Color Evaluate(PlayableBorderStyle style, BorderLineSettings p, float x, float z,
            float minX, float minZ, float maxX, float maxZ, float cpp)
        {
            if (style == PlayableBorderStyle.Off) return Color.clear;
            float aa = Mathf.Max(cpp, 1e-4f);

            float eW = minX - x, eE = x - maxX, eS = minZ - z, eN = z - maxZ;
            float d = eW; float t = z - minZ; float len = maxZ - minZ;
            if (eE > d) { d = eE; t = maxZ - z; len = maxZ - minZ; }
            if (eS > d) { d = eS; t = maxX - x; len = maxX - minX; }
            if (eN > d) { d = eN; t = x - minX; len = maxX - minX; }

            if (style == PlayableBorderStyle.ShadedRim)
            {
                float s0 = d - p.offset;
                float u = -1f;
                if (p.rimSide != BorderRimSide.Inside && s0 >= 0f) u = s0 / p.rimDepth;
                else if (p.rimSide != BorderRimSide.Outside && s0 <= 0f) u = -s0 / p.rimDepth;
                if (u < 0f || u > 1f) return Color.clear;
                float k = 1f - u;
                if (p.rimFalloff == BorderRimFalloff.Smooth) k = k * k * (3f - 2f * k);
                else if (p.rimFalloff == BorderRimFalloff.Hard) k = Mathf.Clamp01((1f - u) * p.rimDepth / aa);
                return new Color(p.r, p.g, p.b, p.opacity * k);
            }

            float w = p.pixelWidth ? p.widthPx * cpp : p.width;
            float hw = w * 0.5f;
            float o = p.outline ? hw * p.outlineMul * 2f : 0f;
            float s = d - p.offset;
            float tt = t + p.offset, L = len + 2f * p.offset;
            float halfAll = hw + o;

            float fill, outer;
            switch (style)
            {
                case PlayableBorderStyle.SurveyDashes:
                {
                    float P = p.dashLength + p.gapLength;
                    float scale = 1f;
                    if (p.snapCorners) { float n = Mathf.Max(1f, Mathf.Floor(L / P + 0.5f)); scale = L / n / P; }
                    float Ps = P * scale, dash = p.dashLength * scale, gap = p.gapLength * scale;
                    float local = Mod(tt, Ps) - Ps * 0.5f;
                    float along = Cov(dash * 0.5f - Mathf.Abs(local), aa);
                    if (p.snapCorners) along = Mathf.Max(along, Mathf.Max(Cov(gap * 0.5f - tt, aa), Cov(gap * 0.5f - (L - tt), aa)));
                    along = Mathf.Max(along, Mathf.Max(Cov(-tt, aa), Cov(tt - L, aa)));
                    fill = along * Cov(hw - Mathf.Abs(s), aa);
                    outer = along * Cov(halfAll - Mathf.Abs(s), aa);
                    break;
                }
                case PlayableBorderStyle.Dotted:
                {
                    float P = p.dotSpacing;
                    if (p.snapCorners) P = L / Mathf.Max(1f, Mathf.Floor(L / P + 0.5f));
                    float c = Mathf.Floor(tt / P + 0.5f) * P;
                    float dist = Mathf.Sqrt((tt - c) * (tt - c) + s * s);
                    fill = Cov(hw - dist, aa);
                    outer = Cov(halfAll - dist, aa);
                    break;
                }
                case PlayableBorderStyle.DoubleLine:
                {
                    float half = w * p.doubleSpacing * 0.5f;
                    float a1 = Mathf.Abs(s - half), a2 = Mathf.Abs(s + half);
                    fill = Mathf.Max(Cov(hw - a1, aa), Cov(hw - a2, aa));
                    outer = Mathf.Max(Cov(halfAll - a1, aa), Cov(halfAll - a2, aa));
                    break;
                }
                case PlayableBorderStyle.SoftGlow:
                {
                    float core = Cov(hw - Mathf.Abs(s), aa);
                    float rr = Mathf.Max(w * p.glowRadius, aa);
                    float q = Mathf.Clamp01(1f - Mathf.Max(Mathf.Abs(s) - hw, 0f) / rr);
                    float glow = p.glowIntensity * q * q;
                    return new Color(p.r, p.g, p.b, p.opacity * Mathf.Max(core, glow));
                }
                case PlayableBorderStyle.CornerBrackets:
                {
                    float arm = Mathf.Max(Cov(p.armLength - tt, aa), Cov(p.armLength - (L - tt), aa));
                    fill = arm * Cov(hw - Mathf.Abs(s), aa);
                    outer = Mathf.Max(Cov(p.armLength + o - tt, aa), Cov(p.armLength + o - (L - tt), aa)) * Cov(halfAll - Mathf.Abs(s), aa);
                    break;
                }
                default:
                    fill = Cov(hw - Mathf.Abs(s), aa);
                    outer = Cov(halfAll - Mathf.Abs(s), aa);
                    break;
            }
            float la = fill * p.opacity;
            float oa = p.outline ? Mathf.Max(outer - fill, 0f) * p.outlineOpacity : 0f;
            float a = la + oa * (1f - la);
            if (a <= 0f) return Color.clear;
            float inv = 1f / a;
            return new Color(
                (p.r * la + p.outlineR * oa * (1f - la)) * inv,
                (p.g * la + p.outlineG * oa * (1f - la)) * inv,
                (p.b * la + p.outlineB * oa * (1f - la)) * inv, a);
        }

        private static float Cov(float signedDist, float aa) => Mathf.Clamp01(signedDist / aa + 0.5f);
        private static float Mod(float a, float m) => a - m * Mathf.Floor(a / m);

        public static void Reach(PlayableBorderStyle style, BorderLineSettings p, float cellsPerPixel, out float inward, out float outward)
        {
            float pad = 2f * cellsPerPixel + 0.02f;
            if (style == PlayableBorderStyle.ShadedRim)
            {
                outward = p.rimSide == BorderRimSide.Inside ? 0f : p.rimDepth;
                inward = p.rimSide == BorderRimSide.Outside ? 0f : p.rimDepth;
                outward = Mathf.Max(0f, outward + p.offset) + pad;
                inward = Mathf.Max(0f, inward - p.offset) + pad;
                return;
            }
            float w = p.pixelWidth ? p.widthPx * cellsPerPixel : p.width;
            float half = w * 0.5f * (1f + (p.outline ? p.outlineMul * 2f : 0f));
            if (style == PlayableBorderStyle.DoubleLine) half += w * p.doubleSpacing * 0.5f;
            if (style == PlayableBorderStyle.SoftGlow) half = w * 0.5f + w * p.glowRadius;
            outward = Mathf.Max(0f, half + p.offset) + pad;
            inward = Mathf.Max(0f, half - p.offset) + pad;
        }
    }
}
