using System;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace BeyondTheBorder
{
    [StaticConstructorOnStartup]
    internal static partial class BorderSettingsUI
    {
        private struct LinePreset
        {
            public string key; public Color color;
            public LinePreset(string key, float r, float g, float b) { this.key = key; color = new Color(r, g, b); }
        }

        private static readonly LinePreset[] LinePresets =
        {
            new LinePreset("BTB_LineColSurvey", 0.77f, 0.79f, 0.77f),
            new LinePreset("BTB_LineColWhite", 1.00f, 1.00f, 1.00f),
            new LinePreset("BTB_LineColCharcoal", 0.10f, 0.11f, 0.12f),
            new LinePreset("BTB_LineColBlue", 0.35f, 0.62f, 0.95f),
            new LinePreset("BTB_LineColAmber", 0.98f, 0.72f, 0.25f),
            new LinePreset("BTB_LineColRed", 0.90f, 0.28f, 0.24f),
            new LinePreset("BTB_LineColGreen", 0.42f, 0.78f, 0.40f),
        };

        private static readonly PlayableBorderStyle[] StyleOrder =
        {
            PlayableBorderStyle.Off, PlayableBorderStyle.SurveyDashes, PlayableBorderStyle.SolidLine, PlayableBorderStyle.Dotted,
            PlayableBorderStyle.DoubleLine, PlayableBorderStyle.ShadedRim, PlayableBorderStyle.SoftGlow, PlayableBorderStyle.CornerBrackets,
        };

        private static string StyleLabel(PlayableBorderStyle st) => st switch
        {
            PlayableBorderStyle.SurveyDashes => "BTB_BorderDashes".Translate(),
            PlayableBorderStyle.ShadedRim => "BTB_BorderRim".Translate(),
            PlayableBorderStyle.SolidLine => "BTB_BorderSolid".Translate(),
            PlayableBorderStyle.Dotted => "BTB_BorderDotted".Translate(),
            PlayableBorderStyle.DoubleLine => "BTB_BorderDouble".Translate(),
            PlayableBorderStyle.SoftGlow => "BTB_BorderGlow".Translate(),
            PlayableBorderStyle.CornerBrackets => "BTB_BorderBrackets".Translate(),
            _ => "BTB_BorderOff".Translate(),
        };

        private const float PreviewHeight = 96f;
        private const float PreviewPxPerCell = 32f;
        private static Texture2D previewTex;
        private static Color32[] previewPx;
        private static int previewSig, previewW;

        private static void DrawBorderTab(float w, ref float y, BorderSettings s)
        {
            float innerW = w - CardPad * 2f;
            PlayableBorderStyle style = s.playableBorder;
            bool on = style != PlayableBorderStyle.Off;
            BorderLineSettings p = on ? s.ActiveBorderLine : null;
            int sigBefore = on ? p.Signature() : 0;

            int rows = 2;
            float body = rows * RowHeight + (rows - 1) * RowGap;
            if (on) body += RowGap + 8f + PreviewHeight;
            if (ExitBorderCompat.Enabled) body += RowGap + RowHeight;
            string note = "BTB_BorderTabNote".Translate();
            Rect c1 = BeginCard(w, ref y, CardHeight(note, body, innerW), "BTB_SecBorderLine".Translate(), note, out float cy);
            if (DrawStyleGrid(c1.x, ref cy, innerW, ref style))
            {
                s.playableBorder = style;
                on = style != PlayableBorderStyle.Off;
                p = on ? s.ActiveBorderLine : null;
                sigBefore = on ? p.Signature() : 0;
            }
            if (on)
            {
                cy += RowGap + 4f;
                DrawBorderPreview(new Rect(c1.x, cy, innerW, PreviewHeight), style, p);
                cy += PreviewHeight + 4f;
            }
            if (ExitBorderCompat.Enabled)
            {
                cy += RowGap;
                DrawToggleRow(c1.x, ref cy, innerW, "BTB_HideExitBorder".Translate(), "BTB_HideExitBorderTip".Translate(), ref s.hideExitBorder);
            }
            if (!on) return;

            BorderLineSettings def = BorderLineSettings.Default(style);
            bool rim = style == PlayableBorderStyle.ShadedRim;
            bool glow = style == PlayableBorderStyle.SoftGlow;
            bool hasOutline = !rim && !glow;

            int colorRows = 2 + 2;
            if (hasOutline) colorRows += 1 + (p.outline ? 4 : 0);
            Rect c2 = BeginCard(w, ref y, CardHeight(null, colorRows * RowHeight + (colorRows - 1) * RowGap), "BTB_SecBorderColor".Translate(), null, out cy);
            DrawLineColorRows(c2.x, ref cy, innerW, "BTB_LineColor".Translate(), "BTB_LineColorTip".Translate(),
                ref p.r, ref p.g, ref p.b, def.r, def.g, def.b);
            cy += RowGap;
            DrawSliderRow(c2.x, ref cy, innerW, "BTB_LineOpacity".Translate(), "BTB_LineOpacityTip".Translate(),
                ref p.opacity, 0f, 1f, 0.01f, def.opacity, Pct(p.opacity));
            cy += RowGap;
            DrawSliderRow(c2.x, ref cy, innerW, "BTB_LineNightDim".Translate(), "BTB_LineNightDimTip".Translate(),
                ref p.nightDim, 0f, 1f, 0.05f, def.nightDim, p.nightDim <= 0f ? "BTB_HazeValueOff".Translate().ToString() : Pct(p.nightDim));
            if (hasOutline)
            {
                cy += RowGap;
                DrawToggleRow(c2.x, ref cy, innerW, "BTB_LineOutline".Translate(), "BTB_LineOutlineTip".Translate(), ref p.outline);
                if (p.outline)
                {
                    cy += RowGap;
                    DrawLineColorRows(c2.x, ref cy, innerW, "BTB_LineOutlineColor".Translate(), null,
                        ref p.outlineR, ref p.outlineG, ref p.outlineB, def.outlineR, def.outlineG, def.outlineB);
                    cy += RowGap;
                    DrawSliderRow(c2.x, ref cy, innerW, "BTB_LineOutlineOpacity".Translate(), null,
                        ref p.outlineOpacity, 0f, 1f, 0.01f, def.outlineOpacity, Pct(p.outlineOpacity));
                    cy += RowGap;
                    DrawSliderRow(c2.x, ref cy, innerW, "BTB_LineOutlineWidth".Translate(), "BTB_LineOutlineWidthTip".Translate(),
                        ref p.outlineMul, 0.1f, 2f, 0.05f, def.outlineMul, Pct(p.outlineMul));
                }
            }

            int shapeRows = 3;
            if (!rim) shapeRows += 2;
            switch (style)
            {
                case PlayableBorderStyle.SurveyDashes: shapeRows += 3; break;
                case PlayableBorderStyle.Dotted: shapeRows += 2; break;
                case PlayableBorderStyle.DoubleLine: shapeRows += 1; break;
                case PlayableBorderStyle.ShadedRim: shapeRows += 3; break;
                case PlayableBorderStyle.SoftGlow: shapeRows += 2; break;
                case PlayableBorderStyle.CornerBrackets: shapeRows += 1; break;
            }
            Rect c3 = BeginCard(w, ref y, CardHeight(null, shapeRows * RowHeight + (shapeRows - 1) * RowGap), "BTB_SecBorderShape".Translate(), null, out cy);
            bool first = true;
            void Gap() { if (!first) cy += RowGap; first = false; }
            if (!rim)
            {
                Gap();
                DrawToggleRow(c3.x, ref cy, innerW, "BTB_LinePixelWidth".Translate(), "BTB_LinePixelWidthTip".Translate(), ref p.pixelWidth);
                Gap();
                string widthLabel = (style == PlayableBorderStyle.Dotted ? "BTB_LineDotSize" : "BTB_LineWidth").Translate();
                if (p.pixelWidth)
                    DrawSliderRow(c3.x, ref cy, innerW, widthLabel, "BTB_LineWidthTip".Translate(),
                        ref p.widthPx, 1f, 16f, 0.5f, def.widthPx, "BTB_ValuePx".Translate(p.widthPx.ToString("0.#")));
                else
                    DrawSliderRow(c3.x, ref cy, innerW, widthLabel, "BTB_LineWidthTip".Translate(),
                        ref p.width, 0.01f, 0.5f, 0.005f, def.width, Cells(p.width, "0.###"));
            }
            switch (style)
            {
                case PlayableBorderStyle.SurveyDashes:
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_LineDash".Translate(), null, ref p.dashLength, 0.1f, 4f, 0.05f, def.dashLength, Cells(p.dashLength, "0.##"));
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_LineGap".Translate(), null, ref p.gapLength, 0.05f, 4f, 0.05f, def.gapLength, Cells(p.gapLength, "0.##"));
                    Gap();
                    DrawToggleRow(c3.x, ref cy, innerW, "BTB_LineSnap".Translate(), "BTB_LineSnapTip".Translate(), ref p.snapCorners);
                    break;
                case PlayableBorderStyle.Dotted:
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_LineDotSpacing".Translate(), null, ref p.dotSpacing, 0.25f, 4f, 0.05f, def.dotSpacing, Cells(p.dotSpacing, "0.##"));
                    Gap();
                    DrawToggleRow(c3.x, ref cy, innerW, "BTB_LineSnap".Translate(), "BTB_LineSnapTip".Translate(), ref p.snapCorners);
                    break;
                case PlayableBorderStyle.DoubleLine:
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_LineDoubleSpacing".Translate(), "BTB_LineDoubleSpacingTip".Translate(),
                        ref p.doubleSpacing, 1.5f, 10f, 0.1f, def.doubleSpacing, "BTB_ValueTimesWidth".Translate(p.doubleSpacing.ToString("0.0")));
                    break;
                case PlayableBorderStyle.ShadedRim:
                {
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_RimDepth".Translate(), null, ref p.rimDepth, 0.25f, 6f, 0.25f, def.rimDepth, Cells(p.rimDepth, "0.##"));
                    Gap();
                    string[] sides = { "BTB_RimOutside".Translate(), "BTB_RimInside".Translate(), "BTB_RimBoth".Translate() };
                    int side = (int)p.rimSide;
                    if (DrawSegmentedRow(c3.x, ref cy, innerW, "BTB_RimSide".Translate(), "BTB_RimSideTip".Translate(), sides, ref side)) p.rimSide = (BorderRimSide)side;
                    Gap();
                    string[] falls = { "BTB_RimLinear".Translate(), "BTB_RimSmooth".Translate(), "BTB_RimHard".Translate() };
                    int fall = (int)p.rimFalloff;
                    if (DrawSegmentedRow(c3.x, ref cy, innerW, "BTB_RimFalloff".Translate(), null, falls, ref fall)) p.rimFalloff = (BorderRimFalloff)fall;
                    break;
                }
                case PlayableBorderStyle.SoftGlow:
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_GlowRadius".Translate(), "BTB_GlowRadiusTip".Translate(),
                        ref p.glowRadius, 1f, 20f, 0.5f, def.glowRadius, "BTB_ValueTimesWidth".Translate(p.glowRadius.ToString("0.#")));
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_GlowIntensity".Translate(), null, ref p.glowIntensity, 0f, 1f, 0.05f, def.glowIntensity, Pct(p.glowIntensity));
                    break;
                case PlayableBorderStyle.CornerBrackets:
                    Gap();
                    DrawSliderRow(c3.x, ref cy, innerW, "BTB_BracketArm".Translate(), null, ref p.armLength, 1f, 40f, 1f, def.armLength, Cells(p.armLength, "0"));
                    break;
            }
            Gap();
            string offText = Mathf.Abs(p.offset) < 0.001f ? "BTB_LineOffsetEdge".Translate().ToString()
                : (p.offset > 0f ? "BTB_LineOffsetOut" : "BTB_LineOffsetIn").Translate(Mathf.Abs(p.offset).ToString("0.##")).ToString();
            DrawSliderRow(c3.x, ref cy, innerW, "BTB_LineOffset".Translate(), "BTB_LineOffsetTip".Translate(), ref p.offset, -1f, 1f, 0.05f, def.offset, offText);
            Gap();
            DrawSliderRow(c3.x, ref cy, innerW, "BTB_LineHideZoom".Translate(), "BTB_LineHideZoomTip".Translate(),
                ref p.hideZoom, 0f, 40f, 1f, def.hideZoom, p.hideZoom <= 0f ? "BTB_LineHideZoomNever".Translate().ToString() : p.hideZoom.ToString("0"));
            Gap();
            DrawToggleRow(c3.x, ref cy, innerW, "BTB_ShowBorderToggle".Translate(), "BTB_ShowBorderToggleTip".Translate(), ref s.showBorderToggle);

            DrawFooterReset(w, ref y, "BTB_BorderLiveNote".Translate(), "BTB_ResetBorderStyle".Translate(), s.ResetActiveBorderLine);

            if (s.playableBorder != PlayableBorderStyle.Off && s.ActiveBorderLine.Signature() != sigBefore)
                BorderLineSettings.Version++;
        }

        private static string Pct(float v) => $"{Mathf.RoundToInt(v * 100f)}%";
        private static string Cells(float v, string fmt) => "BTB_ValueCells".Translate(v.ToString(fmt));

        private static bool DrawStyleGrid(float x, ref float y, float w, ref PlayableBorderStyle style)
        {
            const int perRow = 4;
            Rect row0 = new Rect(x, y, w, RowHeight * 2f + RowGap);
            TooltipHandler.TipRegion(row0, "BTB_PlayableBorderTip".Translate());
            float labelW = w * LabelRatio;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(x + 4f, y, labelW - 10f, RowHeight), "BTB_PlayableBorder".Translate());
            Text.Anchor = TextAnchor.UpperLeft;
            bool changed = false;
            PlayableBorderStyle cur = style;
            for (int r = 0; r < 2; r++)
            {
                Rect well = new Rect(x + labelW, y + r * (RowHeight + RowGap) + 2f, w - labelW, RowHeight - 4f);
                Widgets.DrawBoxSolid(well, SegWellBg);
                float segW = well.width / perRow;
                for (int i = 0; i < perRow; i++)
                {
                    PlayableBorderStyle st = StyleOrder[r * perRow + i];
                    Rect seg = new Rect(well.x + i * segW, well.y, segW, well.height).ContractedBy(1f);
                    DrawSegmentButton(seg, StyleLabel(st), cur == st, () =>
                    {
                        if (cur != st) changed = true;
                        cur = st;
                    });
                }
            }
            style = cur;
            y += RowHeight * 2f + RowGap;
            return changed;
        }

        private static void DrawLineColorRows(float x, ref float y, float w, string label, string tip,
            ref float r, ref float g, ref float b, float dr, float dg, float db)
        {
            Rect row = new Rect(x, y, w, RowHeight);
            Widgets.DrawHighlightIfMouseover(row);
            if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(row, tip);
            float labelW = w * LabelRatio;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(x + 4f, y, labelW - 44f, RowHeight), label);
            Text.Anchor = TextAnchor.UpperLeft;
            Rect swatch = new Rect(x + labelW - 36f, y + 6f, 26f, RowHeight - 12f);
            Widgets.DrawBoxSolid(swatch, new Color(r, g, b));
            GUI.color = new Color(1f, 1f, 1f, 0.35f);
            Widgets.DrawBox(swatch, 1);
            GUI.color = Color.white;

            Rect area = new Rect(x + labelW, y + 2f, w - labelW, RowHeight - 4f);
            Widgets.DrawBoxSolid(area, SegWellBg);
            float segW = area.width / LinePresets.Length;
            for (int i = 0; i < LinePresets.Length; i++)
            {
                LinePreset lp = LinePresets[i];
                Rect chip = new Rect(area.x + i * segW, area.y, segW, area.height).ContractedBy(3f);
                bool sel = Mathf.Abs(r - lp.color.r) < 0.006f && Mathf.Abs(g - lp.color.g) < 0.006f && Mathf.Abs(b - lp.color.b) < 0.006f;
                Widgets.DrawBoxSolid(chip, lp.color);
                GUI.color = sel ? SegActiveBorder : SegIdleBorder;
                Widgets.DrawBox(chip, sel ? 2 : 1);
                GUI.color = Color.white;
                TooltipHandler.TipRegion(chip, lp.key.Translate());
                if (Widgets.ButtonInvisible(chip))
                {
                    SoundDefOf.Click.PlayOneShotOnCamera();
                    r = lp.color.r; g = lp.color.g; b = lp.color.b;
                }
            }
            y += RowHeight + RowGap;

            Rect rgb = new Rect(x + labelW, y, w - labelW, RowHeight);
            const float gap = 10f;
            float colW = (rgb.width - gap * 2f) / 3f;
            DrawChannel01(new Rect(rgb.x, y, colW, RowHeight), "R", TintRedColor, ref r, dr);
            DrawChannel01(new Rect(rgb.x + colW + gap, y, colW, RowHeight), "G", TintGreenColor, ref g, dg);
            DrawChannel01(new Rect(rgb.x + (colW + gap) * 2f, y, colW, RowHeight), "B", TintBlueColor, ref b, db);
            y += RowHeight;
        }

        private static void DrawChannel01(Rect rect, string channel, Color chColor, ref float value, float def)
        {
            Widgets.DrawHighlightIfMouseover(rect);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 1 && Mouse.IsOver(rect))
            {
                value = def;
                SoundDefOf.Click.PlayOneShotOnCamera();
                Event.current.Use();
            }
            Rect lbl = new Rect(rect.x + 2f, rect.y, 16f, rect.height);
            Rect val = new Rect(rect.xMax - 38f, rect.y, 36f, rect.height);
            Rect sld = new Rect(lbl.xMax + 2f, rect.y + 4f, val.x - lbl.xMax - 6f, rect.height - 8f);
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = chColor;
            Widgets.Label(lbl, channel);
            GUI.color = Color.white;
            value = BorderSettings.Snap(Widgets.HorizontalSlider(sld, value, 0f, 1f, middleAlignment: true), 0f, 1f, 0.01f);
            Text.Anchor = TextAnchor.MiddleRight;
            GUI.color = Mathf.Abs(value - def) > 0.005f ? ValueChangedColor : ValueDefaultColor;
            Widgets.Label(val, Pct(value));
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
        }

        private static void DrawBorderPreview(Rect rect, PlayableBorderStyle style, BorderLineSettings p)
        {
            int tw = Mathf.Max(16, Mathf.RoundToInt(rect.width)), th = Mathf.RoundToInt(PreviewHeight);
            int sig = unchecked(p.Signature() * 31 + (int)style);
            if (previewTex == null || previewW != tw)
            {
                if (previewTex != null) UnityEngine.Object.Destroy(previewTex);
                previewTex = new Texture2D(tw, th, TextureFormat.RGBA32, false) { name = "BTB_BorderPreview", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                previewPx = new Color32[tw * th];
                previewW = tw;
                previewSig = sig + 1;
            }
            if (sig != previewSig)
            {
                previewSig = sig;
                const float cpp = 1f / PreviewPxPerCell;
                float minX = 2.5f, minZ = 1.25f, maxX = minX + 250f, maxZ = minZ + 250f;
                Color inside = new Color(0.36f, 0.40f, 0.26f), outside = new Color(0.30f, 0.33f, 0.23f);
                for (int py = 0; py < th; py++)
                {
                    float z = (py + 0.5f) * cpp;
                    for (int px = 0; px < tw; px++)
                    {
                        float x = (px + 0.5f) * cpp;
                        bool inMap = x >= minX && z >= minZ;
                        Color bg = inMap ? inside : outside;
                        if (inMap && ((px % (int)PreviewPxPerCell) == 0 || (py % (int)PreviewPxPerCell) == 0)) bg *= 0.93f;
                        Color c = BorderLinePattern.Evaluate(style, p, x, z, minX, minZ, maxX, maxZ, cpp);
                        Color o = Color.Lerp(bg, new Color(c.r, c.g, c.b), c.a);
                        o.a = 1f;
                        previewPx[py * tw + px] = o;
                    }
                }
                previewTex.SetPixels32(previewPx);
                previewTex.Apply(false, false);
            }
            GUI.DrawTexture(new Rect(rect.x, rect.y, tw, th), previewTex);
            GUI.color = new Color(1f, 1f, 1f, 0.25f);
            Widgets.DrawBox(new Rect(rect.x, rect.y, tw, th), 1);
            GUI.color = Color.white;
        }
    }
}
