using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal static class WrSnow
    {
        private static bool initDone;
        public static bool Available { get; private set; }

        public static bool Trees, Bushes, Items, Buildings, Shader;
        public static int TreeStages = 5;
        public static float Threshold = 0.2f, FirstDepth = 0.03f;
        public static int Quality;
        private static int settingsSig;
        public static int SettingsVersion;

        private static FieldInfo fSchwelle, fBaumStufen, fShaderAn, fBaeume, fBueschen, fMoebel, fGegenstaende, fGrenzen;
        private static PropertyInfo pQualitaet;
        private static Func<float, int, int> stufe;
        private static Func<int, int, float> menge;
        private static Func<Graphic, int, int, int, Graphic> ersatz;
        private static Func<ThingDef, bool> ohneSchnee;
        private static Func<Texture2D, ThingDef, Thing, bool, Material> fuerDing;
        private static object shaderLock, vorratLock;
        private static Func<Graphic, int, object> findField;
        private static Dictionary<(Graphic, int, int), Graphic> bilder, fertig;
        private static FieldInfo fFeldFertig, fFeldFehler;
        private static MethodInfo bauen;
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<(int stage, int stages, int quality), Graphic>> exteriorStages = new();

        private static Func<Graphic, int, object> BindFields<T>(object fields) where T : class
        {
            if (fields is not IReadOnlyDictionary<(Graphic, int), T> cache) return null;
            return (source, variant) => cache.TryGetValue((source, variant), out T field) ? field : null;
        }

        private static void Init()
        {
            if (initDone) return;
            initDone = true;
            try
            {
                Type mod = GenTypes.GetTypeInAnyAssembly("SnowOnTrees.SchneeMod");
                Type vorrat = GenTypes.GetTypeInAnyAssembly("SnowOnTrees.SchneeVorrat");
                Type shader = GenTypes.GetTypeInAnyAssembly("SnowOnTrees.SchneeShader");
                Type qual = GenTypes.GetTypeInAnyAssembly("SnowOnTrees.SchneeQualitaet");
                Type einst = GenTypes.GetTypeInAnyAssembly("WeatherReimagined.Einstellungen");
                if (mod == null || vorrat == null || einst == null) return;
                const BindingFlags S = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                fSchwelle = mod.GetField("Schwelle", S);
                fBaumStufen = vorrat.GetField("BaumStufen", S);
                fGrenzen = vorrat.GetField("Grenzen", S);
                fBaeume = einst.GetField("Baeume", S);
                fBueschen = einst.GetField("Bueschen", S);
                fMoebel = einst.GetField("Moebel", S);
                fGegenstaende = einst.GetField("Gegenstaende", S);
                pQualitaet = qual?.GetProperty("Stufe", S);
                MethodInfo mStufe = vorrat.GetMethod("Stufe", S, null, new[] { typeof(float), typeof(int) }, null);
                MethodInfo fallback = vorrat.GetMethod("Ersatz", S, null, new[] { typeof(Graphic), typeof(int), typeof(int), typeof(int) }, null);
                if (fallback?.ReturnType == typeof(Graphic))
                    ersatz = fallback.CreateDelegate<Func<Graphic, int, int, int, Graphic>>();
                MethodInfo mMenge = vorrat.GetMethod("Menge", S, null, new[] { typeof(int), typeof(int) }, null);
                MethodInfo mOhne = mod.GetMethod("OhneSchnee", S, null, new[] { typeof(ThingDef) }, null);
                MethodInfo mDing = vorrat.GetMethod("FuerDing", S, null, new[] { typeof(Texture2D), typeof(ThingDef), typeof(Thing), typeof(bool) }, null);
                if (fSchwelle?.FieldType != typeof(float) || fBaumStufen?.FieldType != typeof(int) ||
                    fBaeume?.FieldType != typeof(bool) || fBueschen?.FieldType != typeof(bool) || mStufe == null || mOhne == null)
                    throw new InvalidOperationException("Incompatible object snow settings or stage methods.");
                if (fMoebel?.FieldType != typeof(bool)) fMoebel = null;
                if (fGegenstaende?.FieldType != typeof(bool)) fGegenstaende = null;
                stufe = (Func<float, int, int>)Delegate.CreateDelegate(typeof(Func<float, int, int>), mStufe);
                if (mMenge != null) menge = (Func<int, int, float>)Delegate.CreateDelegate(typeof(Func<int, int, float>), mMenge);
                ohneSchnee = (Func<ThingDef, bool>)Delegate.CreateDelegate(typeof(Func<ThingDef, bool>), mOhne);
                if (mDing != null) fuerDing = (Func<Texture2D, ThingDef, Thing, bool, Material>)Delegate.CreateDelegate(typeof(Func<Texture2D, ThingDef, Thing, bool, Material>), mDing);
                vorratLock = vorrat.GetField("sperre", S)?.GetValue(null);
                fertig = vorrat.GetField("fertig", S)?.GetValue(null) as Dictionary<(Graphic, int, int), Graphic>;
                if (shader != null)
                {
                    fShaderAn = shader.GetField("An", S);
                    shaderLock = shader.GetField("sperre", S)?.GetValue(null);
                    bilder = shader.GetField("bilder", S)?.GetValue(null) as Dictionary<(Graphic, int, int), Graphic>;
                    Type feld = shader.GetNestedType("Feld", BindingFlags.NonPublic | BindingFlags.Public);
                    if (feld?.IsClass == true)
                    {
                        object fields = shader.GetField("felder", S)?.GetValue(null);
                        findField = (Func<Graphic, int, object>)typeof(WrSnow).GetMethod(nameof(BindFields), S)
                            .MakeGenericMethod(feld).Invoke(null, new[] { fields });
                    }
                    fFeldFertig = feld?.GetField("fertig");
                    fFeldFehler = feld?.GetField("fehler");
                    bauen = feld != null ? shader.GetMethod("Bauen", S, null, new[] { feld, typeof(float) }, null) : null;
                }
                if (fShaderAn?.FieldType != typeof(bool) || fFeldFertig?.FieldType != typeof(bool) ||
                    fFeldFehler?.FieldType != typeof(bool) || bauen?.ReturnType != typeof(Graphic)) bauen = null;
                Available = vorratLock != null && fertig != null;
                if (Available) ReadSettings();
            }
            catch (Exception e)
            {
                Available = false;
                BtbLog.Warning("Weather Reimagined object snow could not be bound; exterior plants keep the vanilla snow overlay. " + e.Message);
            }
        }

        public static bool Bind() { Init(); return Available; }

        private static bool ShaderReady => bauen != null && findField != null && bilder != null && shaderLock != null && fFeldFertig != null && fFeldFehler != null && menge != null;

        public static bool ReadSettings()
        {
            Trees = (bool)fBaeume.GetValue(null);
            Bushes = (bool)fBueschen.GetValue(null);
            Buildings = fMoebel != null && (bool)fMoebel.GetValue(null);
            Items = fuerDing != null && fGegenstaende != null && (bool)fGegenstaende.GetValue(null);
            Shader = fShaderAn != null && ShaderReady && (bool)fShaderAn.GetValue(null);
            TreeStages = Mathf.Clamp((int)fBaumStufen.GetValue(null), 2, 5);
            Threshold = (float)fSchwelle.GetValue(null);
            FirstDepth = fGrenzen?.GetValue(null) is float[] g && g.Length > 0 ? g[0] : 0.03f;
            Quality = pQualitaet != null ? Convert.ToInt32(pQualitaet.GetValue(null)) : 0;
            unchecked
            {
                int sig = (Trees ? 1 : 0) | (Bushes ? 2 : 0) | (Buildings ? 4 : 0) | (Items ? 8 : 0) | (Shader ? 16 : 0);
                sig = sig * 31 + TreeStages;
                sig = sig * 31 + Threshold.GetHashCode();
                sig = sig * 31 + FirstDepth.GetHashCode();
                sig = sig * 31 + Quality;
                if (sig == settingsSig) return false;
                settingsSig = sig;
                SettingsVersion++;
                return true;
            }
        }

        public static int Stage(float depth) => stufe(depth, TreeStages);
        public static bool NoSnow(ThingDef def) => ohneSchnee(def);


        private readonly struct Key : IEquatable<Key>
        {
            public readonly object a;
            public readonly int stage, variant;
            public Key(object a, int stage, int variant) { this.a = a; this.stage = stage; this.variant = variant; }
            public bool Equals(Key o) => ReferenceEquals(a, o.a) && stage == o.stage && variant == o.variant;
            public override bool Equals(object o) => o is Key k && Equals(k);
            public override int GetHashCode() => unchecked((System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a) * 31 + stage) * 31 + variant);
        }

        private static readonly Dictionary<Key, (object result, byte kind, ThingDef def)> used = new();
        public static int UsedCount => used.Count;

        public static Graphic PlantGraphic(Graphic quelle, bool tree, int stage, int variant, bool build = true)
        {
            Graphic g = tree ? ResolveTree(quelle, stage, variant, build) : ResolveBaked(quelle, 1, 0);
            used[new Key(quelle, tree ? stage : -1, tree ? variant : 0)] = (g, tree ? (byte)0 : (byte)1, null);
            return g;
        }

        public static Material ItemMaterial(Texture2D tex, ThingDef def)
        {
            Material m = fuerDing(tex, def, null, false);
            used[new Key(tex, -2, 0)] = (m, 2, def);
            return m;
        }

        private static Graphic ResolveTree(Graphic quelle, int stage, int variant, bool build) =>
            ResolveShaderTree(quelle, stage, variant, build) ?? ResolveBaked(quelle, stage, variant);

        private static Graphic ResolveShaderTree(Graphic quelle, int stage, int variant, bool build)
        {
            if (!Shader) return null;

            var key = (quelle, variant, stage);
            lock (shaderLock)
            {
                if (bilder.TryGetValue(key, out Graphic cached)) return cached;
                object field = findField(quelle, variant);
                if (field == null) return null;
                var localKey = (stage, TreeStages, Quality);
                if (exteriorStages.TryGetValue(field, out var stages) && stages.TryGetValue(localKey, out cached)) return cached;
                if (!build || !(bool)fFeldFertig.GetValue(field) || (bool)fFeldFehler.GetValue(field)) return null;

                float amount = menge(stage, TreeStages);
                Graphic graphic = bauen.Invoke(null, new object[] { field, amount }) as Graphic;
                if (graphic != null) (stages ?? exteriorStages.GetOrCreateValue(field))[localKey] = graphic;
                return graphic;
            }
        }

        private static Graphic ResolveBaked(Graphic quelle, int stage, int variant)
        {
            lock (vorratLock)
            {
                if (fertig.TryGetValue((quelle, stage + Quality * 10, variant), out Graphic g) && g != null) return g;
                return ersatz?.Invoke(quelle, stage, variant, Quality);
            }
        }

        private static readonly List<KeyValuePair<Key, (object result, byte kind, ThingDef def)>> tmpUsed = new();

        public static int Revalidate()
        {
            if (used.Count == 0) return 0;
            int result = 0;
            tmpUsed.Clear();
            tmpUsed.AddRange(used);
            foreach (var kv in tmpUsed)
            {
                Key k = kv.Key;
                object now;
                switch (kv.Value.kind)
                {
                    case 0: now = ResolveTree((Graphic)k.a, k.stage, k.variant, build: true); break;
                    case 1: now = ResolveBaked((Graphic)k.a, 1, 0); break;
                    default: now = fuerDing((Texture2D)k.a, kv.Value.def, null, false); break;
                }
                if (ReferenceEquals(now, kv.Value.result)) continue;
                if (kv.Value.result != null) { result = 2; break; }
                result = 1;
            }
            tmpUsed.Clear();
            if (result != 0) used.Clear();
            return result;
        }

        public static void Forget() => used.Clear();
    }
}
