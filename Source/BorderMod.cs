using HarmonyLib;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public enum PlayableBorderStyle { Off, SurveyDashes, ShadedRim, SolidLine, Dotted, DoubleLine, SoftGlow, CornerBrackets }
    public enum CloudBackdropStyle { Cloud, Haze, Vapor }
    public enum IsoRimTreeStyle { UprightCards, Near3D, Models3D }

    public class CloudStyleSettings : IExposable
    {
        public float animSpeed = 1f;
        public float fadeStart = 0.45f;
        public float scale = 1.35f;
        public float density = 1.40f;
        public float wispiness = 1.00f;
        public float cornerRound = 0.66f;
        public float brightness = 1f;
        public float contrast = 1f;
        public float tintR = 1f;
        public float tintG = 1f;
        public float tintB = 1f;
        public float weatherReactivity = 1f;
        public float lightning = 1f;
        public float nightMin = 0.42f;

        public static readonly CloudStyleSettings CloudDefaults = DefaultCloud();
        public static readonly CloudStyleSettings HazeDefaults = DefaultHaze();
        public static readonly CloudStyleSettings VaporDefaults = DefaultVapor();

        public static CloudStyleSettings DefaultCloud() => new CloudStyleSettings
        {
            animSpeed = 1f,
            fadeStart = 0.45f,
            scale = 1.35f,
            density = 1.40f,
            wispiness = 1.00f,
            cornerRound = 0.66f,
            brightness = 1f,
            contrast = 1f,
            tintR = 1f,
            tintG = 1f,
            tintB = 1f,
            weatherReactivity = 1f,
            lightning = 1f,
            nightMin = 0.42f,
        };

        public static CloudStyleSettings DefaultHaze() => new CloudStyleSettings
        {
            animSpeed = 1f,
            fadeStart = 0.45f,
            scale = 2.00f,
            density = 1.75f,
            wispiness = 1.10f,
            cornerRound = 0.66f,
            brightness = 1f,
            contrast = 1f,
            tintR = 1f,
            tintG = 1f,
            tintB = 1f,
            weatherReactivity = 1f,
            lightning = 1f,
            nightMin = 0.42f,
        };

        public static CloudStyleSettings DefaultVapor() => new CloudStyleSettings
        {
            animSpeed = 1f,
            fadeStart = 0.35f,
            scale = 1.00f,
            density = 1.00f,
            wispiness = 1.00f,
            cornerRound = 0.62f,
            brightness = 1f,
            contrast = 1f,
            tintR = 1f,
            tintG = 1f,
            tintB = 1f,
            weatherReactivity = 1f,
            lightning = 1f,
            nightMin = 0.42f,
        };

        public void Clamp()
        {
            animSpeed = BorderSettings.Snap(animSpeed, 0.2f, 3.0f, 0.1f);
            fadeStart = BorderSettings.ValidHaze(fadeStart);
            scale = BorderSettings.Snap(scale, 0.5f, 2.0f, 0.05f);
            density = BorderSettings.Snap(density, 0.35f, 1.75f, 0.05f);
            wispiness = BorderSettings.Snap(wispiness, 0f, 1.8f, 0.05f);
            cornerRound = BorderSettings.Snap(cornerRound, 0f, 1.0f, 0.02f);
            brightness = BorderSettings.Snap(brightness, 0.5f, 1.4f, 0.05f);
            contrast = BorderSettings.Snap(contrast, 0.3f, 2.0f, 0.05f);
            tintR = BorderSettings.Snap(tintR, 0.4f, 1.2f, 0.02f);
            tintG = BorderSettings.Snap(tintG, 0.4f, 1.2f, 0.02f);
            tintB = BorderSettings.Snap(tintB, 0.4f, 1.2f, 0.02f);
            weatherReactivity = BorderSettings.Snap(weatherReactivity, 0f, 1.5f, 0.05f);
            lightning = BorderSettings.Snap(lightning, 0f, 2.0f, 0.1f);
            nightMin = BorderSettings.Snap(nightMin, 0.10f, 1.0f, 0.02f);
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref animSpeed, "animSpeed", 1f, true);
            Scribe_Values.Look(ref fadeStart, "fadeStart", 0.45f, true);
            Scribe_Values.Look(ref scale, "scale", 1.35f, true);
            Scribe_Values.Look(ref density, "density", 1.40f, true);
            Scribe_Values.Look(ref wispiness, "wispiness", 1.00f, true);
            Scribe_Values.Look(ref cornerRound, "cornerRound", 0.66f, true);
            Scribe_Values.Look(ref brightness, "brightness", 1f, true);
            Scribe_Values.Look(ref contrast, "contrast", 1f, true);
            Scribe_Values.Look(ref tintR, "tintR", 1f, true);
            Scribe_Values.Look(ref tintG, "tintG", 1f, true);
            Scribe_Values.Look(ref tintB, "tintB", 1f, true);
            Scribe_Values.Look(ref weatherReactivity, "weatherReactivity", 1f, true);
            Scribe_Values.Look(ref lightning, "lightning", 1f, true);
            Scribe_Values.Look(ref nightMin, "nightMin", 0.42f, true);
        }
    }

    public class BorderSettings : ModSettings
    {
        private const PlayableBorderStyle DefaultBorder = PlayableBorderStyle.Dotted;
        private const CloudBackdropStyle DefaultCloudStyle = CloudBackdropStyle.Cloud;
        private const int DefaultWidth = 56;
        private const bool DefaultHideExitBorder = false;

        public PlayableBorderStyle playableBorder = DefaultBorder;
        public const int BorderStyleCount = 8;
        public BorderLineSettings[] borderLines = DefaultBorderLines();
        public bool hideExitBorder = DefaultHideExitBorder;
        public bool borderLineVisible = true;
        public bool showBorderToggle;
        public bool display = true;
        public int width = DefaultWidth;
        public float plantDensity = 1f;
        public float hazeStart = 0f;
        public bool exteriorShadows = true;
        public bool lavaGlow = true;
        public bool wrExteriorSnow = true;
        public bool cloudBackdrop;
        public CloudBackdropStyle cloudStyle = DefaultCloudStyle;
        public bool cloudDrift = true;
        public bool hazeDrift = false;
        public bool vaporDrift = false;
        public CloudStyleSettings cloudSettings = CloudStyleSettings.DefaultCloud();
        public CloudStyleSettings hazeSettings = CloudStyleSettings.DefaultHaze();
        public CloudStyleSettings vaporSettings = CloudStyleSettings.DefaultVapor();
        public bool autoCover = true;
        public IsoRimTreeStyle isoRimTrees = IsoRimTreeStyle.Near3D;

        public CloudStyleSettings ActiveCloudSettings =>
            cloudStyle == CloudBackdropStyle.Vapor
                ? (vaporSettings ??= CloudStyleSettings.DefaultVapor())
                : cloudStyle == CloudBackdropStyle.Haze
                    ? (hazeSettings ??= CloudStyleSettings.DefaultHaze())
                    : (cloudSettings ??= CloudStyleSettings.DefaultCloud());

        public static BorderLineSettings[] DefaultBorderLines()
        {
            var a = new BorderLineSettings[BorderStyleCount];
            for (int i = 1; i < a.Length; i++) a[i] = BorderLineSettings.Default((PlayableBorderStyle)i);
            return a;
        }

        public BorderLineSettings BorderLineFor(PlayableBorderStyle style)
        {
            int i = Mathf.Clamp((int)style, 1, BorderStyleCount - 1);
            if (borderLines == null || borderLines.Length != BorderStyleCount) borderLines = DefaultBorderLines();
            return borderLines[i] ??= BorderLineSettings.Default((PlayableBorderStyle)i);
        }

        public BorderLineSettings ActiveBorderLine => BorderLineFor(playableBorder);

        private static readonly string[] BorderLineKeys =
            { null, "borderDashes", "borderRim", "borderSolid", "borderDotted", "borderDouble", "borderGlow", "borderBrackets" };

        public override void ExposeData()
        {
            Scribe_Values.Look(ref playableBorder, "playableBorder", DefaultBorder);
            if (borderLines == null || borderLines.Length != BorderStyleCount) borderLines = DefaultBorderLines();
            for (int i = 1; i < BorderStyleCount && (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.LoadingVars); i++)
            {
                if (Scribe.mode == LoadSaveMode.LoadingVars) borderLines[i] = BorderLineSettings.Default((PlayableBorderStyle)i);
                BorderLineSettings line = borderLines[i];
                if (Scribe.EnterNode(BorderLineKeys[i]))
                {
                    try { line.ExposeData(); }
                    finally { Scribe.ExitNode(); }
                }
            }
            Scribe_Values.Look(ref hideExitBorder, "hideExitBorder", DefaultHideExitBorder);
            Scribe_Values.Look(ref borderLineVisible, "borderLineVisible", true);
            Scribe_Values.Look(ref showBorderToggle, "showBorderToggle", false);
            Scribe_Values.Look(ref display, "display", true);
            Scribe_Values.Look(ref width, "width", DefaultWidth);
            Scribe_Values.Look(ref plantDensity, "plantDensity", 1f);
            Scribe_Values.Look(ref hazeStart, "hazeStart", 0f);
            Scribe_Values.Look(ref exteriorShadows, "exteriorShadows", true);
            Scribe_Values.Look(ref lavaGlow, "lavaGlow", true);
            Scribe_Values.Look(ref wrExteriorSnow, "wrExteriorSnow", true);
            Scribe_Values.Look(ref cloudBackdrop, "cloudBackdrop", false);
            Scribe_Values.Look(ref cloudStyle, "cloudStyle", DefaultCloudStyle);
            Scribe_Values.Look(ref cloudDrift, "cloudDrift", true);
            Scribe_Values.Look(ref hazeDrift, "hazeDrift", false);
            Scribe_Values.Look(ref vaporDrift, "vaporDrift", false);
            Scribe_Deep.Look(ref cloudSettings, "cloudSettings");
            Scribe_Deep.Look(ref hazeSettings, "hazeSettings");
            Scribe_Deep.Look(ref vaporSettings, "vaporSettings");
            Scribe_Values.Look(ref autoCover, "autoCover", true);
            Scribe_Values.Look(ref isoRimTrees, "isoRimTrees", IsoRimTreeStyle.Near3D);
            if (Scribe.mode == LoadSaveMode.PostLoadInit || Scribe.mode == LoadSaveMode.LoadingVars)
            {
                if ((int)playableBorder < 0 || (int)playableBorder >= BorderStyleCount) playableBorder = DefaultBorder;
                if ((int)cloudStyle < 0 || (int)cloudStyle > 2) cloudStyle = DefaultCloudStyle;
                if ((int)isoRimTrees < 0 || (int)isoRimTrees > 2) isoRimTrees = IsoRimTreeStyle.Near3D;
                cloudSettings ??= CloudStyleSettings.DefaultCloud();
                hazeSettings ??= CloudStyleSettings.DefaultHaze();
                vaporSettings ??= CloudStyleSettings.DefaultVapor();
                ClampAll();
            }
        }

        public const int MinWidth = 16, MaxWidth = 96;
        public static int ValidWidth(int w) => Mathf.Clamp(Mathf.RoundToInt(w / 8f) * 8, MinWidth, MaxWidth);
        public static float ValidHaze(float h) => Mathf.Clamp(Mathf.Round(h * 20f) / 20f, 0f, 0.9f);
        public static float Snap(float value, float min, float max, float step) =>
            Mathf.Clamp(Mathf.Round(value / step) * step, min, max);

        public void ClampAll()
        {
            width = ValidWidth(width);
            plantDensity = Snap(plantDensity, 0f, 1f, 0.05f);
            hazeStart = ValidHaze(hazeStart);
            cloudSettings ??= CloudStyleSettings.DefaultCloud();
            hazeSettings ??= CloudStyleSettings.DefaultHaze();
            vaporSettings ??= CloudStyleSettings.DefaultVapor();
            cloudSettings.Clamp();
            hazeSettings.Clamp();
            vaporSettings.Clamp();
            for (int i = 1; i < BorderStyleCount; i++) BorderLineFor((PlayableBorderStyle)i).Clamp();
            BorderLineSettings.Version++;
        }

        public void ResetGeneral()
        {
            display = true;
            if (!cloudBackdrop) hazeStart = 0f;
        }

        public void ResetActiveBorderLine()
        {
            if (playableBorder == PlayableBorderStyle.Off) return;
            borderLines[(int)playableBorder] = BorderLineSettings.Default(playableBorder);
            BorderLineSettings.Version++;
        }

        public void ResetActiveCloudStyle()
        {
            if (cloudStyle == CloudBackdropStyle.Vapor)
            {
                vaporDrift = false;
                vaporSettings = CloudStyleSettings.DefaultVapor();
            }
            else if (cloudStyle == CloudBackdropStyle.Haze)
            {
                hazeDrift = false;
                hazeSettings = CloudStyleSettings.DefaultHaze();
            }
            else
            {
                cloudDrift = true;
                cloudSettings = CloudStyleSettings.DefaultCloud();
            }
        }

        public void ResetPerformance()
        {
            autoCover = true;
            width = DefaultWidth;
            plantDensity = 1f;
            exteriorShadows = true;
            lavaGlow = true;
            wrExteriorSnow = true;
            isoRimTrees = IsoRimTreeStyle.Near3D;
        }
    }

    public class BorderMod : Mod
    {
        public const string HarmonyId = "cody.beyondtheborder";
        public static BorderSettings Settings;

        public BorderMod(ModContentPack content) : base(content)
        {
            Waylith.Rendering.ShaderSourceLoader.RegisterShaderSourceDirectory(System.IO.Path.Combine(content.RootDir, "Shaders"));
            Settings = GetSettings<BorderSettings>();
            var harmony = new Harmony(HarmonyId);
            harmony.PatchAll(typeof(BorderMod).Assembly);
            BorderToggleButton.Refresh();
            Surveillance.Install();
        }

        public override string SettingsCategory() => "Beyond the Border";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            BorderSettingsUI.Draw(inRect, Settings);
            BorderToggleButton.Refresh();
        }

        internal static void ApplyDisplayChange()
        {
            if (Current.Game == null || Find.Maps == null) return;
            if (Integrations.Smooth != null)
            {
                foreach (Map map in Find.Maps)
                {
                    BorderComponent comp = map.GetComponent<BorderComponent>();
                    if (comp != null && comp.Ready) SmoothTerrainCompat.DirtyEdgeSections(map, comp.frame);
                }
            }
            if (Integrations.Bands != null)
            {
                foreach (Map map in Find.Maps) Integrations.Bands.RefreshLevelEdges(map);
            }
        }

        internal static void ApplyShadowsChange(bool enabled)
        {
            if (Current.Game == null || Find.Maps == null) return;
            foreach (Map map in Find.Maps) map.GetComponent<BorderComponent>()?.SetShadows(enabled);
        }

        internal static void ApplyLavaGlowChange()
        {
            if (Current.Game == null || Find.Maps == null) return;
            foreach (Map map in Find.Maps) map.GetComponent<BorderComponent>()?.ResetLocalLight();
        }

        internal static void ApplyWrSnowChange()
        {
            if (Current.Game == null || Find.Maps == null) return;
            foreach (Map map in Find.Maps) map.GetComponent<BorderComponent>()?.ResetRendering();
        }

        internal static void ApplyIsoRimTreesChange()
        {
            if (Current.Game == null || Find.Maps == null) return;
            foreach (Map map in Find.Maps) map.GetComponent<BorderComponent>()?.MarkThingsDirty();
        }

        public override void WriteSettings()
        {
            Settings.ClampAll();
            base.WriteSettings();
            if (Current.ProgramState != ProgramState.Playing || Find.Maps == null) return;
            int n = 0;
            foreach (Map map in Find.Maps)
            {
                BorderComponent comp = map.GetComponent<BorderComponent>();
                if (comp != null && comp.Ready) n += comp.SetHaze(Settings.hazeStart);
            }
            BtbStats.hazeRebuilds += n;
        }
    }
}