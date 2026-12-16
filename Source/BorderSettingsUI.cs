using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace BeyondTheBorder
{
    internal static partial class BorderSettingsUI
    {
        private enum SettingsTab { General, Border, Clouds, Performance }

        private struct TintPreset
        {
            public string key;
            public float r, g, b;
            public TintPreset(string key, float r, float g, float b) { this.key = key; this.r = r; this.g = g; this.b = b; }
        }

        private static readonly TintPreset[] TintPresets =
        {
            new TintPreset("BTB_TintNeutral", 1.00f, 1.00f, 1.00f),
            new TintPreset("BTB_TintCool", 0.90f, 0.96f, 1.06f),
            new TintPreset("BTB_TintWarm", 1.08f, 1.01f, 0.91f),
            new TintPreset("BTB_TintStorm", 0.84f, 0.88f, 0.94f),
            new TintPreset("BTB_TintTwilight", 0.98f, 0.91f, 1.06f),
        };

        private static readonly Color CardBg = new Color(1f, 1f, 1f, 0.035f);
        private static readonly Color CardBorder = new Color(1f, 1f, 1f, 0.11f);
        private static readonly Color HeaderColor = new Color(0.95f, 0.86f, 0.62f);
        private static readonly Color RuleColor = new Color(1f, 1f, 1f, 0.12f);
        private static readonly Color MutedColor = new Color(0.72f, 0.72f, 0.72f);
        private static readonly Color ValueDefaultColor = new Color(0.82f, 0.82f, 0.82f);
        private static readonly Color ValueChangedColor = new Color(0.76f, 0.90f, 1.00f);
        private static readonly Color SegWellBg = new Color(0f, 0f, 0f, 0.28f);
        private static readonly Color SegActiveBg = new Color(0.28f, 0.43f, 0.58f, 0.88f);
        private static readonly Color SegActiveBorder = new Color(0.56f, 0.76f, 0.96f, 0.92f);
        private static readonly Color SegIdleBg = new Color(1f, 1f, 1f, 0.03f);
        private static readonly Color SegHoverBg = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color SegIdleBorder = new Color(1f, 1f, 1f, 0.14f);
        private static readonly Color SegIdleText = new Color(0.84f, 0.84f, 0.84f);
        private static readonly Color WarnBg = new Color(0.85f, 0.58f, 0.18f, 0.14f);
        private static readonly Color WarnBorder = new Color(0.95f, 0.72f, 0.30f, 0.55f);
        private static readonly Color WarnText = new Color(1.00f, 0.86f, 0.54f);
        private static readonly Color TintRedColor = new Color(0.96f, 0.60f, 0.58f);
        private static readonly Color TintGreenColor = new Color(0.62f, 0.92f, 0.66f);
        private static readonly Color TintBlueColor = new Color(0.62f, 0.80f, 0.98f);

        private const float RowHeight = 30f;
        private const float RowGap = 4f;
        private const float CardPad = 12f;
        private const float CardGap = 12f;
        private const float HeaderHeight = 24f;
        private const float LabelRatio = 0.36f;

        private static SettingsTab activeTab = SettingsTab.General;
        private static Vector2 scrollPos = Vector2.zero;
        private static readonly float[] lastContentHeight = { 400f, 600f, 600f, 400f };
        private static readonly List<TabRecord> tabRecords = new List<TabRecord>(4);

        public static void Draw(Rect inRect, BorderSettings s)
        {
            const float tabHeight = 32f;
            Rect panelRect = new Rect(inRect.x, inRect.y + tabHeight, inRect.width, inRect.height - tabHeight);

            Widgets.DrawMenuSection(panelRect);

            tabRecords.Clear();
            tabRecords.Add(new TabRecord("BTB_TabGeneral".Translate(), () => SelectTab(SettingsTab.General), activeTab == SettingsTab.General));
            tabRecords.Add(new TabRecord("BTB_TabBorder".Translate(), () => SelectTab(SettingsTab.Border), activeTab == SettingsTab.Border));
            tabRecords.Add(new TabRecord("BTB_TabClouds".Translate(), () => SelectTab(SettingsTab.Clouds), activeTab == SettingsTab.Clouds));
            tabRecords.Add(new TabRecord("BTB_TabPerformance".Translate(), () => SelectTab(SettingsTab.Performance), activeTab == SettingsTab.Performance));
            TabDrawer.DrawTabs(panelRect, tabRecords);

            Rect inner = panelRect.ContractedBy(14f);
            int tabIdx = (int)activeTab;
            bool needsScroll = lastContentHeight[tabIdx] > inner.height + 1f;
            float viewWidth = needsScroll ? inner.width - 18f : inner.width;
            Rect viewRect = new Rect(0f, 0f, viewWidth, Mathf.Max(inner.height, lastContentHeight[tabIdx]));

            Widgets.BeginScrollView(inner, ref scrollPos, viewRect);
            float y = 0f;

            BorderComponent current = Current.ProgramState == ProgramState.Playing ? Find.CurrentMap?.GetComponent<BorderComponent>() : null;
            Frame coverFrame = current != null && current.Ready ? current.frame : new Frame { sizeX = 250, sizeZ = 250 };
            CoverageNeed need = CameraEnvelope.Required(current?.map, coverFrame);
            CameraEnvelope.Extents(s, need, coverFrame.Size, out int nx, out int nz);

            switch (activeTab)
            {
                case SettingsTab.General:
                    DrawGeneralTab(viewWidth, ref y, s, current, need, nx, nz);
                    break;
                case SettingsTab.Border:
                    DrawBorderTab(viewWidth, ref y, s);
                    break;
                case SettingsTab.Clouds:
                    DrawCloudsTab(viewWidth, ref y, s);
                    break;
                case SettingsTab.Performance:
                    DrawPerformanceTab(viewWidth, ref y, s, current, need, nx, nz);
                    break;
            }

            if (Event.current.type == EventType.Layout || lastContentHeight[tabIdx] != y)
                lastContentHeight[tabIdx] = y;

            Widgets.EndScrollView();
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
        }

        private static void SelectTab(SettingsTab tab)
        {
            if (activeTab == tab) return;
            activeTab = tab;
            scrollPos = Vector2.zero;
        }


        private static void DrawGeneralTab(float w, ref float y, BorderSettings s, BorderComponent current, CoverageNeed need, int nx, int nz)
        {
            float innerW = w - CardPad * 2f;

            int displayRows = 2;
            float displayH = CardHeight(null, displayRows * RowHeight + (displayRows - 1) * RowGap);
            Rect c1 = BeginCard(w, ref y, displayH, "BTB_SecDisplay".Translate(), null, out float cy);

            bool prevDisplay = s.display;
            DrawToggleRow(c1.x, ref cy, innerW, "BTB_Display".Translate(), "BTB_DisplayTip".Translate(), ref s.display);
            if (prevDisplay != s.display) BorderMod.ApplyDisplayChange();

            cy += RowGap;
            {
                float btnW = 160f;
                Rect lbl = new Rect(c1.x + 4f, cy, innerW - btnW - 12f, RowHeight);
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(lbl, "BTB_PlayableBorder".Translate() + ": " + StyleLabel(s.playableBorder));
                Text.Anchor = TextAnchor.UpperLeft;
                if (Widgets.ButtonText(new Rect(c1.x + innerW - btnW, cy + 1f, btnW, RowHeight - 2f), "BTB_OpenBorderTab".Translate()))
                    SelectTab(SettingsTab.Border);
                cy += RowHeight;
            }

            if (s.cloudBackdrop)
            {
                float fadeH = CardHeight(null, RowHeight);
                Rect c2 = BeginCard(w, ref y, fadeH, "BTB_SecDistanceFade".Translate(), null, out cy);
                float btnW = 160f;
                Rect msgRect = new Rect(c2.x + 4f, cy, innerW - btnW - 12f, RowHeight);
                Rect btnRect = new Rect(c2.x + innerW - btnW, cy + 1f, btnW, RowHeight - 2f);
                Text.Anchor = TextAnchor.MiddleLeft;
                GUI.color = MutedColor;
                Widgets.Label(msgRect, "BTB_DistanceHazeReplaced".Translate());
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                if (Widgets.ButtonText(btnRect, "BTB_OpenCloudsTab".Translate()))
                    SelectTab(SettingsTab.Clouds);
            }
            else
            {
                string note = "BTB_DistanceHazeNote".Translate();
                float noteH = CalcMutedHeight(note, innerW - 8f);
                float fadeH = CardHeight(null, RowHeight + 6f + noteH);
                Rect c2 = BeginCard(w, ref y, fadeH, "BTB_SecDistanceFade".Translate(), null, out cy);
                string hazeText = s.hazeStart <= 0f ? "BTB_HazeValueOff".Translate() : "BTB_HazeValuePct".Translate(Mathf.RoundToInt(s.hazeStart * 100f));
                DrawSliderRow(c2.x, ref cy, innerW, "BTB_HazeStartLabel".Translate(), "BTB_HazeStartTip".Translate(),
                    ref s.hazeStart, 0f, 0.9f, 0.05f, 0f, hazeText);
                cy += 6f;
                DrawMutedLabel(c2.x + 4f, ref cy, innerW - 8f, note);
            }

            if (current != null)
            {
                DrawCurrentMapCard(w, ref y, s, current, need, nx, nz, includeReshape: true);
            }

            DrawFooterReset(w, ref y, null, "BTB_ResetGeneral".Translate(), () =>
            {
                bool wasDisplay = s.display;
                s.ResetGeneral();
                if (wasDisplay != s.display) BorderMod.ApplyDisplayChange();
            });
        }


        private static void DrawCloudsTab(float w, ref float y, BorderSettings s)
        {
            float innerW = w - CardPad * 2f;

            if (!s.cloudBackdrop)
            {
                string offHint = "BTB_CloudsOffHint".Translate();
                float hintH = CalcMutedHeight(offHint, innerW - 8f);
                float c1H = CardHeight(null, RowHeight + 8f + hintH);
                Rect c1 = BeginCard(w, ref y, c1H, "BTB_SecCloudBackdrop".Translate(), null, out float cy);
                DrawToggleRow(c1.x, ref cy, innerW, "BTB_CloudBackdrop".Translate(), "BTB_CloudBackdropTip".Translate(), ref s.cloudBackdrop);
                cy += 8f;
                DrawMutedLabel(c1.x + 4f, ref cy, innerW - 8f, offHint);
                return;
            }

            float backdropH = CardHeight(null, 4 * RowHeight + 3 * RowGap);
            Rect card1 = BeginCard(w, ref y, backdropH, "BTB_SecCloudBackdrop".Translate(), null, out float y1);
            DrawToggleRow(card1.x, ref y1, innerW, "BTB_CloudBackdrop".Translate(), "BTB_CloudBackdropTip".Translate(), ref s.cloudBackdrop);

            y1 += RowGap;
            string[] styleLabels = { "BTB_CloudStyleCloud".Translate(), "BTB_CloudStyleHaze".Translate(), "BTB_CloudStyleVapor".Translate() };
            int styleIdx = (int)s.cloudStyle;
            if (DrawSegmentedRow(card1.x, ref y1, innerW, "BTB_CloudStyle".Translate(), "BTB_CloudStyleTip".Translate(), styleLabels, ref styleIdx))
                s.cloudStyle = (CloudBackdropStyle)styleIdx;

            CloudBackdropStyle style = s.cloudStyle;
            CloudStyleSettings cs = s.ActiveCloudSettings;
            CloudStyleSettings def = style == CloudBackdropStyle.Vapor
                ? CloudStyleSettings.VaporDefaults
                : style == CloudBackdropStyle.Haze ? CloudStyleSettings.HazeDefaults : CloudStyleSettings.CloudDefaults;

            y1 += RowGap;
            if (style == CloudBackdropStyle.Vapor)
                DrawToggleRow(card1.x, ref y1, innerW, "BTB_VaporDrift".Translate(), "BTB_VaporDriftTip".Translate(), ref s.vaporDrift);
            else if (style == CloudBackdropStyle.Haze)
                DrawToggleRow(card1.x, ref y1, innerW, "BTB_HazeDrift".Translate(), "BTB_HazeDriftTip".Translate(), ref s.hazeDrift);
            else
                DrawToggleRow(card1.x, ref y1, innerW, "BTB_CloudDrift".Translate(), "BTB_CloudDriftTip".Translate(), ref s.cloudDrift);

            bool animOn = style == CloudBackdropStyle.Vapor ? s.vaporDrift : style == CloudBackdropStyle.Haze ? s.hazeDrift : s.cloudDrift;
            y1 += RowGap;
            DrawSliderRow(card1.x, ref y1, innerW, "BTB_CloudDriftSpeed".Translate(), "BTB_CloudDriftSpeedTip".Translate(),
                ref cs.animSpeed, 0.2f, 3.0f, 0.1f, def.animSpeed,
                $"{Mathf.RoundToInt(cs.animSpeed * 100f)}%", disabled: !animOn);

            float shapeH = CardHeight(null, 5 * RowHeight + 4 * RowGap);
            Rect card2 = BeginCard(w, ref y, shapeH, "BTB_SecCloudShape".Translate(), null, out float y2);
            int edgeFadePct = style == CloudBackdropStyle.Vapor ? 60 : style == CloudBackdropStyle.Haze ? 70 : 82;
            string fadeValue = cs.fadeStart <= 0f
                ? "BTB_CloudFadeDefault".Translate(edgeFadePct)
                : "BTB_HazeValuePct".Translate(Mathf.RoundToInt(cs.fadeStart * 100f));
            DrawSliderRow(card2.x, ref y2, innerW, "BTB_CloudFadeLabel".Translate(), "BTB_CloudFadeStartTip".Translate(),
                ref cs.fadeStart, 0f, 0.9f, 0.05f, def.fadeStart, fadeValue);

            y2 += RowGap;
            DrawSliderRow(card2.x, ref y2, innerW, "BTB_CloudScale".Translate(), "BTB_CloudScaleTip".Translate(),
                ref cs.scale, 0.5f, 2.0f, 0.05f, def.scale, $"{Mathf.RoundToInt(cs.scale * 100f)}%");

            y2 += RowGap;
            DrawSliderRow(card2.x, ref y2, innerW, "BTB_CloudDensity".Translate(), "BTB_CloudDensityTip".Translate(),
                ref cs.density, 0.35f, 1.75f, 0.05f, def.density, $"{Mathf.RoundToInt(cs.density * 100f)}%");

            y2 += RowGap;
            DrawSliderRow(card2.x, ref y2, innerW, "BTB_CloudWispiness".Translate(), "BTB_CloudWispinessTip".Translate(),
                ref cs.wispiness, 0f, 1.8f, 0.05f, def.wispiness, $"{Mathf.RoundToInt(cs.wispiness * 100f)}%");

            y2 += RowGap;
            DrawSliderRow(card2.x, ref y2, innerW, "BTB_CloudCornerRound".Translate(), "BTB_CloudCornerRoundTip".Translate(),
                ref cs.cornerRound, 0f, 1.0f, 0.02f, def.cornerRound, $"{Mathf.RoundToInt(cs.cornerRound * 100f)}%");

            float toneH = CardHeight(null, 7 * RowHeight + 6 * RowGap);
            Rect card3 = BeginCard(w, ref y, toneH, "BTB_SecCloudTone".Translate(), null, out float y3);
            DrawSliderRow(card3.x, ref y3, innerW, "BTB_CloudBrightness".Translate(), "BTB_CloudBrightnessTip".Translate(),
                ref cs.brightness, 0.5f, 1.4f, 0.05f, def.brightness, $"{Mathf.RoundToInt(cs.brightness * 100f)}%");

            y3 += RowGap;
            DrawSliderRow(card3.x, ref y3, innerW, "BTB_CloudContrast".Translate(), "BTB_CloudContrastTip".Translate(),
                ref cs.contrast, 0.3f, 2.0f, 0.05f, def.contrast, $"{Mathf.RoundToInt(cs.contrast * 100f)}%");

            y3 += RowGap;
            DrawTintRows(card3.x, ref y3, innerW, cs);

            y3 += RowGap;
            DrawSliderRow(card3.x, ref y3, innerW, "BTB_CloudWeatherReact".Translate(), "BTB_CloudWeatherReactTip".Translate(),
                ref cs.weatherReactivity, 0f, 1.5f, 0.05f, def.weatherReactivity, $"{Mathf.RoundToInt(cs.weatherReactivity * 100f)}%");

            y3 += RowGap;
            DrawSliderRow(card3.x, ref y3, innerW, "BTB_CloudLightning".Translate(), "BTB_CloudLightningTip".Translate(),
                ref cs.lightning, 0f, 2.0f, 0.1f, def.lightning, $"{Mathf.RoundToInt(cs.lightning * 100f)}%");

            y3 += RowGap;
            DrawSliderRow(card3.x, ref y3, innerW, "BTB_CloudNightMin".Translate(), "BTB_CloudNightMinTip".Translate(),
                ref cs.nightMin, 0.10f, 1.0f, 0.02f, def.nightMin, $"{Mathf.RoundToInt(cs.nightMin * 100f)}%");

            string resetLabel = (style == CloudBackdropStyle.Vapor ? "BTB_ResetVaporStyle"
                : style == CloudBackdropStyle.Haze ? "BTB_ResetHazeStyle" : "BTB_ResetCloudStyle").Translate();
            DrawFooterReset(w, ref y, "BTB_CloudLiveNote".Translate(), resetLabel, s.ResetActiveCloudStyle);
        }

        private static void DrawTintRows(float x, ref float y, float w, CloudStyleSettings cs)
        {
            Rect row = new Rect(x, y, w, RowHeight);
            Widgets.DrawHighlightIfMouseover(row);
            TooltipHandler.TipRegion(row, "BTB_CloudTintTip".Translate());

            float labelW = w * LabelRatio;
            Rect labelRect = new Rect(x + 4f, y, labelW - 44f, RowHeight);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(labelRect, "BTB_CloudTint".Translate());
            Text.Anchor = TextAnchor.UpperLeft;

            Rect swatch = new Rect(x + labelW - 36f, y + 6f, 26f, RowHeight - 12f);
            Color preview = new Color(
                Mathf.Clamp01(0.84f * cs.tintR),
                Mathf.Clamp01(0.86f * cs.tintG),
                Mathf.Clamp01(0.88f * cs.tintB));
            Widgets.DrawBoxSolid(swatch, preview);
            GUI.color = new Color(1f, 1f, 1f, 0.35f);
            Widgets.DrawBox(swatch, 1);
            GUI.color = Color.white;

            Rect presetsArea = new Rect(x + labelW, y + 2f, w - labelW, RowHeight - 4f);
            Widgets.DrawBoxSolid(presetsArea, SegWellBg);
            float segW = presetsArea.width / TintPresets.Length;
            for (int i = 0; i < TintPresets.Length; i++)
            {
                TintPreset p = TintPresets[i];
                Rect r = new Rect(presetsArea.x + i * segW, presetsArea.y, segW, presetsArea.height).ContractedBy(1f);
                bool selected = Mathf.Abs(cs.tintR - p.r) < 0.015f
                             && Mathf.Abs(cs.tintG - p.g) < 0.015f
                             && Mathf.Abs(cs.tintB - p.b) < 0.015f;
                DrawSegmentButton(r, p.key.Translate(), selected, () =>
                {
                    cs.tintR = p.r;
                    cs.tintG = p.g;
                    cs.tintB = p.b;
                });
            }
            y += RowHeight + RowGap;

            Rect rgbArea = new Rect(x + labelW, y, w - labelW, RowHeight);
            float gap = 10f;
            float colW = (rgbArea.width - gap * 2f) / 3f;
            DrawCompactChannelSlider(new Rect(rgbArea.x, y, colW, RowHeight), "R", TintRedColor, ref cs.tintR);
            DrawCompactChannelSlider(new Rect(rgbArea.x + colW + gap, y, colW, RowHeight), "G", TintGreenColor, ref cs.tintG);
            DrawCompactChannelSlider(new Rect(rgbArea.x + (colW + gap) * 2f, y, colW, RowHeight), "B", TintBlueColor, ref cs.tintB);
            y += RowHeight;
        }

        private static void DrawCompactChannelSlider(Rect rect, string channel, Color chColor, ref float value)
        {
            Widgets.DrawHighlightIfMouseover(rect);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 1 && Mouse.IsOver(rect))
            {
                value = 1f;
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
            float raw = Widgets.HorizontalSlider(sld, value, 0.4f, 1.2f, middleAlignment: true);
            value = BorderSettings.Snap(raw, 0.4f, 1.2f, 0.02f);

            Text.Anchor = TextAnchor.MiddleRight;
            GUI.color = Mathf.Abs(value - 1f) > 0.005f ? ValueChangedColor : ValueDefaultColor;
            Widgets.Label(val, $"{Mathf.RoundToInt(value * 100f)}%");

            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
        }


        private static void DrawPerformanceTab(float w, ref float y, BorderSettings s, BorderComponent current, CoverageNeed need, int nx, int nz)
        {
            float innerW = w - CardPad * 2f;

            string genNote = "BTB_SecGenerationNote".Translate();
            string autoInfo = s.autoCover ? "BTB_AutoCoverResult".Translate(nx, nz, Mathf.RoundToInt(need.maxSize), need.aspect.ToString("F2")) : null;
            string capInfo = s.autoCover && need.capped ? "BTB_AutoCoverCapped".Translate(CameraEnvelope.MaxOverflow) : null;

            float genBody = RowHeight + RowGap;
            if (s.autoCover)
            {
                genBody += CalcMutedHeight(autoInfo, innerW - 12f) + RowGap;
                if (capInfo != null) genBody += CalcMutedHeight(capInfo, innerW - 12f) + RowGap;
            }
            else
            {
                genBody += RowHeight + RowGap;
            }
            genBody += RowHeight;

            float genH = CardHeight(genNote, genBody, innerW);
            Rect card1 = BeginCard(w, ref y, genH, "BTB_SecGeneration".Translate(), genNote, out float y1);

            DrawToggleRow(card1.x, ref y1, innerW, "BTB_AutoCover".Translate(), "BTB_AutoCoverTip".Translate(), ref s.autoCover);
            y1 += RowGap;
            if (s.autoCover)
            {
                DrawMutedLabel(card1.x + 8f, ref y1, innerW - 12f, autoInfo);
                y1 += RowGap;
                if (capInfo != null)
                {
                    DrawMutedLabel(card1.x + 8f, ref y1, innerW - 12f, capInfo);
                    y1 += RowGap;
                }
            }
            else
            {
                float widthF = s.width;
                DrawSliderRow(card1.x, ref y1, innerW, "BTB_WidthLabel".Translate(), "BTB_WidthTip".Translate(),
                    ref widthF, BorderSettings.MinWidth, BorderSettings.MaxWidth, 8f, 48f,
                    "BTB_WidthValue".Translate(s.width));
                s.width = BorderSettings.ValidWidth(Mathf.RoundToInt(widthF));
                y1 += RowGap;
            }

            DrawSliderRow(card1.x, ref y1, innerW, "BTB_PlantDensityLabel".Translate(), "BTB_PlantDensityTip".Translate(),
                ref s.plantDensity, 0f, 1f, 0.05f, 1.0f, $"{Mathf.RoundToInt(s.plantDensity * 100f)}%");

            string renNote = "BTB_SecRenderingNote".Translate();
            int renRows = 2 + (Integrations.IsoRim != null ? 1 : 0) + (Integrations.WeatherReimagined != null ? 1 : 0);
            float renBody = renRows * RowHeight + (renRows - 1) * RowGap;
            float renH = CardHeight(renNote, renBody, innerW);
            Rect card2 = BeginCard(w, ref y, renH, "BTB_SecRendering".Translate(), renNote, out float y2);

            bool prevShadows = s.exteriorShadows;
            DrawToggleRow(card2.x, ref y2, innerW, "BTB_ExteriorShadows".Translate(), "BTB_ExteriorShadowsTip".Translate(), ref s.exteriorShadows);
            if (prevShadows != s.exteriorShadows) BorderMod.ApplyShadowsChange(s.exteriorShadows);

            y2 += RowGap;
            bool prevLava = s.lavaGlow;
            DrawToggleRow(card2.x, ref y2, innerW, "BTB_LavaGlow".Translate(), "BTB_LavaGlowTip".Translate(), ref s.lavaGlow);
            if (prevLava != s.lavaGlow) BorderMod.ApplyLavaGlowChange();

            if (Integrations.WeatherReimagined != null)
            {
                y2 += RowGap;
                bool prevWr = s.wrExteriorSnow;
                DrawToggleRow(card2.x, ref y2, innerW, "BTB_WrExteriorSnow".Translate(), "BTB_WrExteriorSnowTip".Translate(), ref s.wrExteriorSnow);
                if (prevWr != s.wrExteriorSnow) BorderMod.ApplyWrSnowChange();
            }

            if (Integrations.IsoRim != null)
            {
                y2 += RowGap;
                string[] isoLabels =
                {
                    "BTB_IsoRimTreesCardsShort".Translate(),
                    "BTB_IsoRimTreesNearShort".Translate(),
                    "BTB_IsoRimTrees3DShort".Translate()
                };
                int isoIdx = (int)s.isoRimTrees;
                if (DrawSegmentedRow(card2.x, ref y2, innerW, "BTB_IsoRimTrees".Translate(), "BTB_IsoRimTreesTip".Translate(), isoLabels, ref isoIdx))
                {
                    s.isoRimTrees = (IsoRimTreeStyle)isoIdx;
                    BorderMod.ApplyIsoRimTreesChange();
                }
            }

            if (current != null)
            {
                DrawCurrentMapCard(w, ref y, s, current, need, nx, nz, includeReshape: false);
            }

            DrawFooterReset(w, ref y, null, "BTB_ResetPerformance".Translate(), () =>
            {
                bool prevSh = s.exteriorShadows;
                bool prevLv = s.lavaGlow;
                bool prevWrs = s.wrExteriorSnow;
                IsoRimTreeStyle prevIso = s.isoRimTrees;
                s.ResetPerformance();
                if (prevSh != s.exteriorShadows) BorderMod.ApplyShadowsChange(s.exteriorShadows);
                if (prevLv != s.lavaGlow) BorderMod.ApplyLavaGlowChange();
                if (prevWrs != s.wrExteriorSnow) BorderMod.ApplyWrSnowChange();
                if (prevIso != s.isoRimTrees) BorderMod.ApplyIsoRimTreesChange();
            });
        }


        private static void DrawCurrentMapCard(float w, ref float y, BorderSettings s, BorderComponent current, CoverageNeed need, int nx, int nz, bool includeReshape)
        {
            float innerW = w - CardPad * 2f;
            int ox = current.snap?.widthX ?? 0, oz = current.snap?.widthZ ?? 0;
            bool shortCover = s.autoCover && current.snap != null && (ox < need.overX && ox < nx || oz < need.overZ && oz < nz);
            string warnMsg = shortCover ? "BTB_CoverageShort".Translate(ox, oz, nx, nz) : null;
            string curLine = "BTB_CurrentMapSize".Translate(ox, oz);
            string tgtLine = "BTB_CurrentMapTarget".Translate(nx, nz, Mathf.RoundToInt(s.plantDensity * 100f));
            bool showReshape = includeReshape && current.CanReshapeFar;
            string reshapeExplain = showReshape ? "BTB_ReshapeExplain".Translate() : null;

            float bodyH = 0f;
            float warnBoxH = 0f;
            if (shortCover)
            {
                warnBoxH = Text.CalcHeight(warnMsg, innerW - 18f) + 12f;
                bodyH += warnBoxH + 8f;
            }
            const float btnW = 195f;
            float infoW = innerW - btnW - 12f;
            float curH = Text.CalcHeight(curLine, infoW);
            float tgtH = CalcMutedHeight(tgtLine, infoW);
            float regenBlockH = Mathf.Max(34f, curH + 2f + tgtH);
            bodyH += regenBlockH;

            float reshapeTextH = 0f;
            if (showReshape)
            {
                reshapeTextH = CalcMutedHeight(reshapeExplain, innerW - 8f);
                bodyH += 14f + reshapeTextH + 6f + 32f;
            }

            float cardH = CardHeight(null, bodyH);
            Rect card = BeginCard(w, ref y, cardH, "BTB_SecCurrentMap".Translate(), null, out float cy);

            if (shortCover)
            {
                Rect wb = new Rect(card.x, cy, innerW, warnBoxH);
                Widgets.DrawBoxSolid(wb, WarnBg);
                GUI.color = WarnBorder;
                Widgets.DrawBox(wb, 1);
                GUI.color = WarnText;
                Widgets.Label(wb.ContractedBy(9f, 6f), warnMsg);
                GUI.color = Color.white;
                cy += warnBoxH + 8f;
            }

            float iy = cy;
            Widgets.Label(new Rect(card.x + 4f, iy, infoW, curH + 2f), curLine);
            iy += curH + 2f;
            DrawMutedLabel(card.x + 4f, ref iy, infoW, tgtLine);

            Rect regenBtn = new Rect(card.x + innerW - btnW, cy + (regenBlockH - 32f) * 0.5f, btnW, 32f);
            TooltipHandler.TipRegion(regenBtn, "BTB_RegenerateExplain".Translate(ox, oz));
            if (Widgets.ButtonText(regenBtn, "BTB_RegenerateButton".Translate()))
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "BTB_RegenerateConfirm".Translate(ox, nx, oz, nz, Mathf.RoundToInt(s.plantDensity * 100f)),
                    () =>
                    {
                        bool ok = false;
                        try { ok = current.Recapture(); }
                        catch (Exception e) { BtbLog.Warning($"Could not regenerate this map's landscape; it is unchanged. {e}"); }
                        Messages.Message(
                            ok ? "BTB_RegenerateDone".Translate(current.snap.widthX, current.snap.widthZ) : "BTB_RegenerateFailed".Translate(),
                            ok ? MessageTypeDefOf.NeutralEvent : MessageTypeDefOf.RejectInput,
                            false);
                    }));
            }
            cy += regenBlockH;

            if (showReshape)
            {
                cy += 6f;
                GUI.color = RuleColor;
                Widgets.DrawLineHorizontal(card.x, cy, innerW);
                GUI.color = Color.white;
                cy += 8f;
                DrawMutedLabel(card.x + 4f, ref cy, innerW - 8f, reshapeExplain);
                cy += 6f;
                Rect reshapeBtn = new Rect(card.x + innerW - 260f, cy, 260f, 32f);
                if (Widgets.ButtonText(reshapeBtn, "BTB_ReshapeButton".Translate()))
                {
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("BTB_ReshapeConfirm".Translate(), () =>
                    {
                        string msg = current.ReshapeFar();
                        if (msg != null) Messages.Message(msg, MessageTypeDefOf.NeutralEvent, false);
                    }));
                }
            }
        }


        private static float CardHeight(string subtitle, float bodyHeight, float innerWidth = 0f)
        {
            float h = CardPad + HeaderHeight + 7f + bodyHeight + CardPad;
            if (!string.IsNullOrEmpty(subtitle))
                h += CalcMutedHeight(subtitle, innerWidth - 4f) + 6f;
            return h;
        }

        private static Rect BeginCard(float width, ref float y, float height, string title, string subtitle, out float contentY)
        {
            Rect card = new Rect(0f, y, width, height);
            Widgets.DrawBoxSolid(card, CardBg);
            GUI.color = CardBorder;
            Widgets.DrawBox(card, 1);
            GUI.color = Color.white;

            float x = card.x + CardPad;
            float innerW = width - CardPad * 2f;
            contentY = card.y + CardPad;

            GUI.color = HeaderColor;
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(x, contentY, innerW, HeaderHeight), title);
            Text.Anchor = TextAnchor.UpperLeft;
            contentY += HeaderHeight + 1f;

            GUI.color = RuleColor;
            Widgets.DrawLineHorizontal(x, contentY, innerW);
            GUI.color = Color.white;
            contentY += 6f;

            if (!string.IsNullOrEmpty(subtitle))
            {
                DrawMutedLabel(x + 2f, ref contentY, innerW - 4f, subtitle);
                contentY += 6f;
            }

            y += height + CardGap;
            return new Rect(x, contentY, innerW, card.yMax - contentY - CardPad);
        }

        private static void DrawToggleRow(float x, ref float y, float w, string label, string tip, ref bool value)
        {
            Rect row = new Rect(x, y, w, RowHeight);
            Widgets.DrawHighlightIfMouseover(row);
            if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(row, tip);
            Rect padded = new Rect(row.x + 4f, row.y, row.width - 8f, row.height);
            Widgets.CheckboxLabeled(padded, label, ref value);
            y += RowHeight;
        }

        private static bool DrawSegmentedRow(float x, ref float y, float w, string label, string tip, string[] options, ref int selected)
        {
            Rect row = new Rect(x, y, w, RowHeight);
            Widgets.DrawHighlightIfMouseover(row);
            if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(row, tip);

            float labelW = w * LabelRatio;
            Rect lblRect = new Rect(x + 4f, y, labelW - 10f, RowHeight);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(lblRect, label);
            Text.Anchor = TextAnchor.UpperLeft;

            Rect segWell = new Rect(x + labelW, y + 2f, w - labelW, RowHeight - 4f);
            Widgets.DrawBoxSolid(segWell, SegWellBg);
            float segW = segWell.width / options.Length;
            bool changed = false;
            int current = selected;
            for (int i = 0; i < options.Length; i++)
            {
                int idx = i;
                Rect segRect = new Rect(segWell.x + i * segW, segWell.y, segW, segWell.height).ContractedBy(1f);
                DrawSegmentButton(segRect, options[i], current == idx, () =>
                {
                    if (current != idx) changed = true;
                    current = idx;
                });
            }
            selected = current;
            y += RowHeight;
            return changed;
        }

        private static void DrawSegmentButton(Rect rect, string label, bool selected, Action onClick)
        {
            bool hover = Mouse.IsOver(rect);
            Widgets.DrawBoxSolid(rect, selected ? SegActiveBg : hover ? SegHoverBg : SegIdleBg);
            GUI.color = selected ? SegActiveBorder : SegIdleBorder;
            Widgets.DrawBox(rect, 1);

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = selected ? Color.white : SegIdleText;
            Widgets.Label(rect, label);
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;

            if (Widgets.ButtonInvisible(rect))
            {
                SoundDefOf.Click.PlayOneShotOnCamera();
                onClick?.Invoke();
            }
        }

        private static void DrawSliderRow(float x, ref float y, float w, string label, string tip,
            ref float value, float min, float max, float step, float defaultValue, string readout, bool disabled = false)
        {
            Rect row = new Rect(x, y, w, RowHeight);
            if (!disabled) Widgets.DrawHighlightIfMouseover(row);
            if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(row, tip);

            if (!disabled && Event.current.type == EventType.MouseDown && Event.current.button == 1 && Mouse.IsOver(row))
            {
                value = defaultValue;
                SoundDefOf.Click.PlayOneShotOnCamera();
                Event.current.Use();
            }

            float labelW = w * LabelRatio;
            float valueW = Mathf.Clamp(w * 0.17f, 96f, 145f);
            float sliderX = x + labelW;
            float sliderW = w - labelW - valueW - 8f;

            bool prevEnabled = GUI.enabled;
            Color prevColor = GUI.color;
            if (disabled)
            {
                GUI.enabled = false;
                GUI.color = new Color(1f, 1f, 1f, 0.45f);
            }

            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(x + 4f, y, labelW - 10f, RowHeight), label);

            Rect sliderRect = new Rect(sliderX, y, sliderW, RowHeight);
            float raw = Widgets.HorizontalSlider(sliderRect, value, min, max, middleAlignment: true);
            if (!disabled) value = BorderSettings.Snap(raw, min, max, step);

            Text.Anchor = TextAnchor.MiddleRight;
            bool isDefault = Mathf.Abs(value - defaultValue) < step * 0.25f;
            if (!disabled) GUI.color = isDefault ? ValueDefaultColor : ValueChangedColor;
            Widgets.Label(new Rect(x + w - valueW, y, valueW - 4f, RowHeight), readout);

            GUI.color = prevColor;
            GUI.enabled = prevEnabled;
            Text.Anchor = TextAnchor.UpperLeft;
            y += RowHeight;
        }

        private static void DrawFooterReset(float w, ref float y, string leftNote, string buttonLabel, Action onReset)
        {
            float btnW = 200f;
            float h = 30f;
            if (!string.IsNullOrEmpty(leftNote))
            {
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleLeft;
                GUI.color = MutedColor;
                Widgets.Label(new Rect(2f, y, w - btnW - 12f, h), leftNote);
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
            if (Widgets.ButtonText(new Rect(w - btnW, y, btnW, h), buttonLabel))
            {
                SoundDefOf.Click.PlayOneShotOnCamera();
                onReset?.Invoke();
            }
            y += h + 4f;
        }

        private static float CalcMutedHeight(string text, float width)
        {
            GameFont prev = Text.Font;
            Text.Font = GameFont.Tiny;
            float h = Text.CalcHeight(text, width);
            Text.Font = prev;
            return h;
        }

        private static void DrawMutedLabel(float x, ref float y, float width, string text)
        {
            GameFont prev = Text.Font;
            Text.Font = GameFont.Tiny;
            GUI.color = MutedColor;
            float h = Text.CalcHeight(text, width);
            Widgets.Label(new Rect(x, y, width, h + 2f), text);
            GUI.color = Color.white;
            Text.Font = prev;
            y += h;
        }
    }
}
