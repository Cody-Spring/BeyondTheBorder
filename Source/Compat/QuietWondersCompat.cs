using MeshData = Waylith.Graphics.Meshes;
using System.Runtime.InteropServices;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public sealed class QuietWondersBinding
    {
        public readonly Func<object> getSettings;
        public readonly Func<float> qwClock, qwDelta;
        public readonly Func<Map, bool> clearSky;
        public readonly Func<Map, float> fogWeight;
        public readonly Func<Vector2> getCloudDrift, getFogOffset;
        public readonly Func<IList> getClouds;
        public readonly byte[] cloudAlpha;
        public readonly Func<object> fogPicture;
        public readonly Func<object, Color32[]> fogPicturePixels;
        public readonly Func<object, CellRect> fogPictureValid;
        public readonly Func<object, bool> fogPictureHas;
        public readonly Func<int> fogPictureWidth, fogPictureHeight;
        public readonly Func<bool> gustActive;

        public readonly Func<object, Vector2> clCenter;
        public readonly Func<object, float> clR;
        public readonly Func<object, int> clT, clN;
        public readonly Func<object, float[]> clTab;

        public readonly Func<bool> setCloudShadows, setFogBanks, setMist, setGlowTide, setMoonPath, setWisps, setRiver;
        public readonly Func<bool> setRainSplash, setRainSplashGround, setRainRings, setSnowflakes;

        public readonly Dictionary<string, FleckDef> fleckDefs = new Dictionary<string, FleckDef>();

        public static QuietWondersBinding Create()
        {
            Type mod = GenTypes.GetTypeInAnyAssembly("QuietWonders.QuietWondersMod");
            Type sky = GenTypes.GetTypeInAnyAssembly("QuietWonders.QWSky");
            Type time = GenTypes.GetTypeInAnyAssembly("QuietWonders.QWTime");
            Type fx = GenTypes.GetTypeInAnyAssembly("QuietWonders.QWEffects");
            Type gust = GenTypes.GetTypeInAnyAssembly("QuietWonders.QWGust");
            if (mod == null || sky == null || time == null || fx == null) return null;

            FieldInfo setF = AccessTools.Field(mod, "Settings");
            if (setF == null) return null;

            return new QuietWondersBinding(setF, sky, time, fx, gust);
        }

        private QuietWondersBinding(FieldInfo setF, Type sky, Type time, Type fx, Type gust)
        {
            Type setT = setF.FieldType;
            FieldInfo alpha = AccessTools.Field(sky, "CloudAlpha");
            if (alpha != null && alpha.IsStatic && alpha.FieldType == typeof(byte[]))
                cloudAlpha = alpha.GetValue(null) as byte[];
            getSettings = Expression.Lambda<Func<object>>(Expression.Convert(Expression.Field(null, setF), typeof(object))).Compile();

            qwClock = CompileStaticPropOrField<float>(time, "Clock") ?? (() => RealTime.UnpausedRealTime);
            qwDelta = CompileStaticPropOrField<float>(time, "Delta") ?? (() => Time.deltaTime);

            MethodInfo csM = AccessTools.Method(fx, "ClearSky", new[] { typeof(Map) });
            clearSky = csM != null ? (Func<Map, bool>)Delegate.CreateDelegate(typeof(Func<Map, bool>), csM) : (_ => true);

            MethodInfo fwM = AccessTools.Method(sky, "FogWeight", new[] { typeof(Map) });
            fogWeight = fwM != null ? (Func<Map, float>)Delegate.CreateDelegate(typeof(Func<Map, float>), fwM) : (_ => 0f);

            getCloudDrift = CompileStaticPropOrField<Vector2>(sky, "cloudDrift") ?? (() => Vector2.zero);
            getFogOffset = CompileStaticPropOrField<Vector2>(sky, "fogOffset") ?? (() => Vector2.zero);
            Type picture = sky.GetNestedType("FogPic", BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo fogB = AccessTools.Field(sky, "fogB");
            if (picture != null && fogB != null && fogB.IsStatic && fogB.FieldType == picture)
            {
                fogPicture = Expression.Lambda<Func<object>>(Expression.Convert(Expression.Field(null, fogB), typeof(object))).Compile();
                fogPicturePixels = CompileInstField<Color32[]>(picture, "pix");
                fogPictureValid = CompileInstField<CellRect>(picture, "valid");
                fogPictureHas = CompileInstField<bool>(picture, "has");
                fogPictureWidth = CompileStaticPropOrField<int>(sky, "fogW");
                fogPictureHeight = CompileStaticPropOrField<int>(sky, "fogH");
            }
            FieldInfo cloudsF = AccessTools.Field(sky, "clouds");
            if (cloudsF != null && cloudsF.IsStatic)
                getClouds = Expression.Lambda<Func<IList>>(Expression.Convert(Expression.Field(null, cloudsF), typeof(IList))).Compile();

            Type cloudT = sky.GetNestedType("Cloud", BindingFlags.Public | BindingFlags.NonPublic);
            if (cloudT != null)
            {
                clCenter = CompileInstField<Vector2>(cloudT, "c");
                clR = CompileInstField<float>(cloudT, "R");
                clT = CompileInstField<int>(cloudT, "T");
                clN = CompileInstField<int>(cloudT, "N");
                clTab = CompileInstField<float[]>(cloudT, "tab");
            }

            gustActive = gust != null ? (CompileStaticPropOrField<bool>(gust, "Active") ?? (() => false)) : (() => false);

            setCloudShadows = CompileSettingBool(setF, setT, "cloudShadows", true);
            setFogBanks = CompileSettingBool(setF, setT, "fogBanks", true);
            setMist = CompileSettingBool(setF, setT, "mist", true);
            setGlowTide = CompileSettingBool(setF, setT, "glowTide", true);
            setMoonPath = CompileSettingBool(setF, setT, "moonPath", true);
            setWisps = CompileSettingBool(setF, setT, "wisps", true);
            setRiver = CompileSettingBool(setF, setT, "river", true);
            setRainSplash = CompileSettingBool(setF, setT, "rainSplash", true);
            setRainSplashGround = CompileSettingBool(setF, setT, "rainSplashGround", true);
            setRainRings = CompileSettingBool(setF, setT, "rainRings", true);
            setSnowflakes = CompileSettingBool(setF, setT, "snowflakes", true);
        }

        public FleckDef Fleck(string defName)
        {
            if (fleckDefs.TryGetValue(defName, out FleckDef d)) return d;
            d = DefDatabase<FleckDef>.GetNamedSilentFail(defName);
            fleckDefs[defName] = d;
            return d;
        }

        private static Func<object, T> CompileInstField<T>(Type t, string name)
        {
            FieldInfo fi = AccessTools.Field(t, name);
            if (fi == null || fi.FieldType != typeof(T)) return null;
            ParameterExpression p = Expression.Parameter(typeof(object));
            return Expression.Lambda<Func<object, T>>(Expression.Field(Expression.Convert(p, t), fi), p).Compile();
        }

        private static Func<T> CompileStaticPropOrField<T>(Type t, string name)
        {
            if (t == null) return null;
            FieldInfo fi = AccessTools.Field(t, name);
            if (fi != null && fi.IsStatic && fi.FieldType == typeof(T))
                return Expression.Lambda<Func<T>>(Expression.Field(null, fi)).Compile();
            PropertyInfo pi = AccessTools.Property(t, name);
            if (pi?.GetMethod != null && pi.GetMethod.IsStatic && pi.PropertyType == typeof(T))
                return Expression.Lambda<Func<T>>(Expression.Property(null, pi)).Compile();
            return null;
        }

        private static Func<bool> CompileSettingBool(FieldInfo setF, Type setT, string name, bool fallback)
        {
            FieldInfo fi = AccessTools.Field(setT, name);
            if (fi == null || fi.FieldType != typeof(bool)) return () => fallback;
            MemberExpression s = Expression.Field(null, setF);
            BinaryExpression nn = Expression.NotEqual(s, Expression.Constant(null, setT));
            return Expression.Lambda<Func<bool>>(Expression.Condition(nn, Expression.Field(s, fi), Expression.Constant(fallback))).Compile();
        }
    }

    public sealed class QuietWondersCompat : IExteriorCompat
    {
        private const int MaxParticles = 384;
        private const int KindCount = 12;

        private const byte PkMist = 0, PkGlow = 1, PkGlint = 2, PkWisp = 3, PkBubble = 4;
        private const byte PkFloatLeaf = 5, PkPetal = 6, PkIce = 7, PkRipple = 8;
        private const byte PkSplash = 9, PkRainRing = 10, PkSnow = 11;

        private struct Particle
        {
            public bool alive;
            public byte kind;
            public bool airborne;
            public float x, z;
            public float vx, vz;
            public float age, life;
            public float scale;
            public float rot, rotRate;
            public Color color;
        }

        private readonly QuietWondersBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private readonly float shiftZ;
        private readonly int domW, domH;

        private readonly byte[] cellFlags;
        private readonly float[] fogPool;
        private readonly float[] fogKeep;
        private readonly bool hasExtWater, hasExtMarsh, hasExtRiver;

        private const int OverlayTexSize = 128;
        private Texture2D cloudTex, fogTex;
        private Color32[] cloudPx, fogPx;
        private float[] cloudGrid;
        private Material cloudMat, fogMat;
        private Mesh cloudRingMesh, fogRingMesh;
        private int cloudBandZ = int.MinValue, fogBandZ = int.MinValue;
        private Vector2 lastCloudDrift, lastFogOffset;
        private int lastCloudCount = -1;
        private int lastFogPaintFrame = -999;
        private float lastFogPaintAt = -999f;
        private float lastFogWeight = -1f;
        private readonly List<Vector3> ringVerts = new List<Vector3>(16);
        private readonly List<Vector2> ringUvs = new List<Vector2>(16);
        private readonly List<int> ringTris = new List<int>(24);

        private static readonly int[] KindCap = { 32, 48, 48, 8, 16, 12, 8, 12, 8, 48, 48, 96 };
        private readonly Particle[] pool = new Particle[MaxParticles];
        private readonly int[] kindCount = new int[KindCount];
        private readonly Material[] kindMat = new Material[KindCount];
        private readonly Mesh[] kindMesh = new Mesh[KindCount];
        private readonly Vector3[][] kindVerts = new Vector3[KindCount][];
        private readonly Color32[][] kindCols = new Color32[KindCount][];
        private readonly int[] kindPrevQuads = new int[KindCount];
        private bool matsResolved;
        private readonly int[] nextInKind = new int[MaxParticles];
        private readonly int[] firstInKind = new int[KindCount];
        private bool particlesDirty = true;
        private bool tinyRings, tinySplashes, tinySnow;
        private int lastStepFrame = -1;
        private float lastStepClock = -1f;
        private float stepAccum;
        private uint rngState;

        public string Name => "Quiet Wonders";
        public bool Active => true;
        public bool SuppressTerrain(TerrainDef def) => false;
        public bool SuppressGenericIce => false;
        public bool SuppressGenericSnow => false;

        public static QuietWondersCompat TryCreate(QuietWondersBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, float shiftZ)
        {
            if (b == null || map == null || snap == null) return null;
            return new QuietWondersCompat(b, map, fr, snap, cov, shiftZ);
        }

        private QuietWondersCompat(QuietWondersBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, float shiftZ)
        {
            this.b = b;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            this.shiftZ = shiftZ;
            this.domW = snap.DomainW;
            this.domH = snap.DomainH;
            this.rngState = (uint)(map.uniqueID * 2654435761u ^ 0x517cc1b7u);
            if (rngState == 0) rngState = 1;

            int n = domW * domH;
            cellFlags = new byte[n];
            fogPool = new float[n];
            fogKeep = new float[n];
            PrecomputeExteriorMeta(out hasExtWater, out hasExtMarsh, out hasExtRiver);
        }

        private void PrecomputeExteriorMeta(out bool anyW, out bool anyM, out bool anyR)
        {
            anyW = anyM = anyR = false;
            int wx = snap.widthX, wz = snap.widthZ;
            int n = domW * domH;
            var waterDist = new byte[n];

            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    TerrainDef td;
                    bool blocked;
                    if (snap.InMap(lx, lz))
                    {
                        IntVec3 c = fr.Cell(lx, lz);
                        td = map.terrainGrid.TerrainAt(c);
                        Building ed = map.edificeGrid[c];
                        blocked = ed != null && ed.def.Fillage == FillCategory.Full;
                    }
                    else
                    {
                        int sIdx = snap.Index(lx, lz);
                        td = snap.terrainDefs[snap.terrain[sIdx]];
                        blocked = (snap.rock[sIdx] != 0 && snap.rockDefs[snap.rock[sIdx] - 1] != null)
                            || (snap.ruin != null && snap.ruin[sIdx] != 0);
                    }
                    bool w = td != null && td.IsWater;
                    waterDist[idx] = (byte)(w ? 0 : 9);
                    fogKeep[idx] = blocked ? 0.4f : 1f;
                    if (snap.InMap(lx, lz)) continue;

                    byte fl = 0;
                    if (!blocked) fl |= 1;
                    if (w)
                    {
                        fl |= 2;
                        anyW = true;
                        if (td.IsRiver || td.defName.IndexOf("Moving", StringComparison.OrdinalIgnoreCase) >= 0) { fl |= 16; anyR = true; }
                    }
                    if (td != null && (td.defName.IndexOf("Marsh", StringComparison.OrdinalIgnoreCase) >= 0 || td.defName.IndexOf("Bog", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        fl |= 8;
                        anyM = true;
                    }
                    if (td != null && !w && (td.defName.IndexOf("Rough", StringComparison.OrdinalIgnoreCase) >= 0 || td.defName.IndexOf("Rock", StringComparison.OrdinalIgnoreCase) >= 0 || !td.natural))
                        fl |= 64;
                    cellFlags[idx] = fl;
                }
            }

            for (int dz = 0; dz < domH; dz++)
            {
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int i = row + dx;
                    byte v = waterDist[i];
                    if (v == 0) continue;
                    if (dx > 0 && waterDist[i - 1] + 1 < v) v = (byte)(waterDist[i - 1] + 1);
                    if (dz > 0 && waterDist[i - domW] + 1 < v) v = (byte)(waterDist[i - domW] + 1);
                    waterDist[i] = v;
                }
            }
            for (int dz = domH - 1; dz >= 0; dz--)
            {
                int row = dz * domW;
                for (int dx = domW - 1; dx >= 0; dx--)
                {
                    int i = row + dx;
                    byte v = waterDist[i];
                    if (v == 0) continue;
                    if (dx + 1 < domW && waterDist[i + 1] + 1 < v) v = (byte)(waterDist[i + 1] + 1);
                    if (dz + 1 < domH && waterDist[i + domW] + 1 < v) v = (byte)(waterDist[i + domW] + 1);
                    waterDist[i] = v;
                }
            }

            for (int dz = 0; dz < domH; dz++)
            {
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int i = row + dx;
                    fogPool[i] = Mathf.Pow(Mathf.Clamp01(1f - waterDist[i] / 8f), 1.5f);
                    if ((cellFlags[i] & 2) != 0)
                    {
                        if ((dx > 0 && waterDist[i - 1] > 0) || (dx + 1 < domW && waterDist[i + 1] > 0)
                            || (dz > 0 && waterDist[i - domW] > 0) || (dz + 1 < domH && waterDist[i + domW] > 0))
                            cellFlags[i] |= 4;
                    }
                    if (waterDist[i] <= 2) cellFlags[i] |= 32;
                }
            }
        }

        public void OnCoverageChanged() { }

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            EnsureMaterials();
            StepParticles(view);
            return DrawParticleBatches(shifted, airbornePass: false, yAirborne: 0f);
        }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            int draws = 0;
            bool banded = fr.banded;
            int bandMinZ = banded ? Mathf.RoundToInt(localGlobal.m23) : 0;
            float yCloud = banded ? (BorderComponent.WeatherY - 0.008f) : (Altitudes.AltitudeFor(AltitudeLayer.MoteOverhead) + 0.02f);
            float yFog = banded ? (BorderComponent.WeatherY - 0.005f) : (Altitudes.AltitudeFor(AltitudeLayer.MoteOverhead) + 0.04f);
            float yAir = banded ? (BorderComponent.WeatherY + 0.005f) : Altitudes.AltitudeFor(AltitudeLayer.Weather);

            if (b.setCloudShadows())
                draws += DrawExteriorCloudShadows(view, bandMinZ, yCloud);

            if (b.setFogBanks() && AllowsWr("fogBanks"))
                draws += DrawExteriorFogBanks(view, bandMinZ, yFog);

            Matrix4x4 airMat = banded && bandMinZ != fr.originZ
                ? Matrix4x4.Translate(new Vector3(0f, 0f, bandMinZ - shiftZ))
                : Matrix4x4.identity;
            draws += DrawParticleBatches(airMat, airbornePass: true, yAirborne: yAir);

            return draws;
        }

        private bool AllowsWr(string qwKey)
        {
            WeatherReimaginedBinding wr = Integrations.WeatherReimagined;
            return wr == null || wr.AllowsQuietWonders(map, qwKey);
        }


        private int DrawExteriorCloudShadows(CellRect view, int bandMinZ, float y)
        {
            IList clouds = b.getClouds?.Invoke();
            if (clouds == null || clouds.Count == 0 || b.clCenter == null || b.clTab == null || b.cloudAlpha == null || b.cloudAlpha.Length < 1024) return 0;

            float sunGlow = GenCelestial.CurCelestialSunGlow(map);
            float sunFactor = Mathf.Clamp01((sunGlow - 0.35f) / 0.4f);
            float skyFactor = Mathf.Clamp01((map.skyManager.CurSkyGlow - 0.35f) / 0.4f);
            float snow = map.weatherManager.curWeather?.snowRate ?? 0f;
            float rain = map.weatherManager.RainRate;
            float alpha = Mathf.Min(sunFactor, skyFactor) * (1f - Mathf.Clamp01(snow * 2f)) * (rain > 0.1f ? 0.55f : 1f) * 0.32f;
            if (alpha < 0.01f) return 0;

            int domMinX = -snap.widthX, domMaxX = snap.sizeX + snap.widthX;
            int domMinZ = bandMinZ - snap.widthZ, domMaxZ = bandMinZ + snap.sizeZ + snap.widthZ;
            float spanX = Mathf.Max(1f, domMaxX - domMinX);
            float spanZ = Mathf.Max(1f, domMaxZ - domMinZ);

            Vector2 drift = b.getCloudDrift();
            bool needBuild = cloudTex == null || cloudRingMesh == null || cloudBandZ != bandMinZ;
            bool driftStale = (drift - lastCloudDrift).sqrMagnitude >= 64f || clouds.Count != lastCloudCount;
            if (needBuild || driftStale)
            {
                lastCloudDrift = drift;
                lastCloudCount = clouds.Count;
                RepaintCloudTexture(clouds, domMinX, domMinZ, domMaxX, domMaxZ, bandMinZ, needBuild);
            }

            if (cloudRingMesh == null || cloudMat == null) return 0;
            Vector2 dDelta = drift - lastCloudDrift;
            cloudMat.mainTextureOffset = new Vector2(-dDelta.x / spanX, -dDelta.y / spanZ);
            cloudMat.color = new Color(1f, 1f, 1f, alpha);
            Graphics.DrawMesh(cloudRingMesh, Matrix4x4.TRS(new Vector3(0f, y, 0f), Quaternion.identity, Vector3.one), cloudMat, 0);
            return 1;
        }

        private void RepaintCloudTexture(IList clouds, int domMinX, int domMinZ, int domMaxX, int domMaxZ, int bandMinZ, bool rebuildMesh)
        {
            const int tw = OverlayTexSize, th = OverlayTexSize;
            const int n = tw * th;
            cloudPx ??= new Color32[n];
            cloudGrid ??= new float[n];
            Array.Fill(cloudGrid, 1f);

            float spanX = Mathf.Max(1f, domMaxX - domMinX);
            float spanZ = Mathf.Max(1f, domMaxZ - domMinZ);
            float stepX = spanX / tw, stepZ = spanZ / th;
            float invSpanX = tw / spanX, invSpanZ = th / spanZ;
            float surfMinZ = fr.originZ - snap.widthZ;
            // Include the drift allowed between paints and a bilinear sampling margin.
            Span<int> columns = stackalloc int[tw];
            Span<float> fractions = stackalloc float[tw];
            int skipX = Mathf.CeilToInt((snap.widthX + 8f) * invSpanX) + 2;
            int skipZ = Mathf.CeilToInt((snap.widthZ + 8f) * invSpanZ) + 2;

            for (int ci = 0; ci < clouds.Count; ci++)
            {
                object cl = clouds[ci];
                if (cl == null) continue;
                float[] tab = b.clTab(cl);
                if (tab == null) continue;
                Vector2 cc = b.clCenter(cl);
                float cR = b.clR(cl);
                int cT = b.clT(cl);
                int cN = b.clN(cl);
                float cx = cc.x, cz = cc.y;
                float rad = cR * 1.8f;
                int x0 = Mathf.Max(0, Mathf.FloorToInt((cx - rad - domMinX) * invSpanX));
                int x1 = Mathf.Min(tw - 1, Mathf.CeilToInt((cx + rad - domMinX) * invSpanX));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((cz - rad - surfMinZ) * invSpanZ));
                int z1 = Mathf.Min(th - 1, Mathf.CeilToInt((cz + rad - surfMinZ) * invSpanZ));
                if (x0 > x1 || z0 > z1) continue;
                if (x0 >= skipX && x1 < tw - skipX && z0 >= skipZ && z1 < th - skipZ) continue;

                for (int j = x0; j <= x1; j++)
                {
                    float wx = domMinX + (j + 0.5f) * stepX;
                    float tx = cT + 2f * (wx - cx);
                    int ix = Mathf.FloorToInt(tx);
                    columns[j] = ix;
                    fractions[j] = tx - ix;
                }

                for (int k = z0; k <= z1; k++)
                {
                    float wz = surfMinZ + (k + 0.5f) * stepZ;
                    float tz = cT + 2f * (wz - cz);
                    int iz = Mathf.FloorToInt(tz);
                    if (iz < 0 || iz + 1 >= cN) continue;
                    float fz = tz - iz;
                    int r0 = iz * cN, r1 = r0 + cN;
                    int gRow = k * tw;
                    bool middle = k >= skipZ && k < th - skipZ;
                    for (int j = x0; j <= x1; j++)
                    {
                        if (middle && j >= skipX && j < tw - skipX)
                        {
                            j = tw - skipX - 1;
                            continue;
                        }
                        int ix = columns[j];
                        if (ix < 0 || ix + 1 >= cN) continue;
                        float fx = fractions[j];
                        float dens = (tab[r0 + ix] * (1f - fx) + tab[r0 + ix + 1] * fx) * (1f - fz)
                                   + (tab[r1 + ix] * (1f - fx) + tab[r1 + ix + 1] * fx) * fz;
                        cloudGrid[gRow + j] *= 1f - dens;
                    }
                }
            }

            bool changed = rebuildMesh;
            for (int i = 0; i < n; i++)
            {
                int lutIdx = Mathf.Clamp(Mathf.RoundToInt(cloudGrid[i] * 1023f), 0, 1023);
                byte opacity = b.cloudAlpha[lutIdx];
                if (!rebuildMesh && cloudPx[i].a == opacity) continue;
                cloudPx[i] = new Color32(0, 0, 8, opacity);
                changed = true;
            }

            if (!changed) return;
            if (cloudTex == null)
                cloudTex = new Texture2D(tw, th, TextureFormat.RGBA32, false) { name = "BTB_QW_Clouds", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            cloudTex.SetPixels32(cloudPx);
            cloudTex.Apply(false, false);

            if (cloudMat == null)
                cloudMat = new Material(ShaderDatabase.Transparent) { name = "BTB_QW_CloudMat", renderQueue = 2900 };
            cloudMat.mainTexture = cloudTex;

            if (rebuildMesh)
            {
                cloudBandZ = bandMinZ;
                BuildTexturedRingMesh(ref cloudRingMesh, "BTB_QW_CloudRing", domMinX, domMinZ, domMaxX, domMaxZ, 0, bandMinZ, snap.sizeX, bandMinZ + snap.sizeZ);
            }
        }


        private int DrawExteriorFogBanks(CellRect view, int bandMinZ, float y)
        {
            float weight = b.fogWeight(map);
            if (weight < 0.005f) return 0;

            int domMinX = -snap.widthX, domMaxX = snap.sizeX + snap.widthX;
            int domMinZ = bandMinZ - snap.widthZ, domMaxZ = bandMinZ + snap.sizeZ + snap.widthZ;
            float spanX = Mathf.Max(1f, domMaxX - domMinX);
            float spanZ = Mathf.Max(1f, domMaxZ - domMinZ);

            float clk = b.qwClock();
            Vector2 fo = b.getFogOffset();
            bool needBuild = fogTex == null || fogRingMesh == null || fogBandZ != bandMinZ;
            bool weightChanged = Mathf.Abs(weight - lastFogWeight) > 0.025f;
            bool timeAdvanced = Time.frameCount - lastFogPaintFrame >= 12 && (clk - lastFogPaintAt >= 0.65f || clk < lastFogPaintAt);
            if (needBuild || weightChanged || timeAdvanced)
            {
                lastFogPaintFrame = Time.frameCount;
                lastFogPaintAt = clk;
                lastFogWeight = weight;
                lastFogOffset = fo;
                RepaintFogTexture(fo, weight, domMinX, domMinZ, domMaxX, domMaxZ, bandMinZ, needBuild);
            }

            if (fogRingMesh == null || fogMat == null) return 0;
            Vector2 fDelta = fo - lastFogOffset;
            fogMat.mainTextureOffset = new Vector2(-fDelta.x / spanX, -fDelta.y / spanZ);
            Graphics.DrawMesh(fogRingMesh, Matrix4x4.TRS(new Vector3(0f, y, 0f), Quaternion.identity, Vector3.one), fogMat, 0);
            return 1;
        }

        private void RepaintFogTexture(Vector2 fo, float weight, int domMinX, int domMinZ, int domMaxX, int domMaxZ, int bandMinZ, bool rebuildMesh)
        {
            const int tw = OverlayTexSize, th = OverlayTexSize;
            const int n = tw * th;
            fogPx ??= new Color32[n];
            int wx = snap.widthX, wz = snap.widthZ;
            int oz = fr.originZ;
            int sx = snap.sizeX, sz = snap.sizeZ;
            float stepX = (domMaxX - domMinX) / (float)tw;
            float stepZ = (domMaxZ - domMinZ) / (float)th;
            object nativeFog = b.fogPicture?.Invoke();
            Color32[] nativePixels = nativeFog != null && b.fogPictureHas?.Invoke(nativeFog) == true ? b.fogPicturePixels?.Invoke(nativeFog) : null;
            CellRect nativeValid = nativeFog != null && b.fogPictureValid != null ? b.fogPictureValid(nativeFog) : CellRect.Empty;
            int nativeW = b.fogPictureWidth?.Invoke() ?? 0, nativeH = b.fogPictureHeight?.Invoke() ?? 0;
            bool canSampleNative = nativePixels != null && nativeW > 0 && nativeH > 0 && nativePixels.Length >= (nativeW + 1) * (nativeH + 1);

            for (int k = 0; k < th; k++)
            {
                float pz = domMinZ + (k + 0.5f) * stepZ;
                float lz = pz - bandMinZ;
                float surfZ = lz + oz;
                bool inZ = lz >= 2f && lz <= sz - 2f;
                int dz = Mathf.Clamp(Mathf.FloorToInt(lz) + wz, 0, domH - 1);
                int dRow = dz * domW;
                int pRow = k * tw;
                for (int j = 0; j < tw; j++)
                {
                    float px = domMinX + (j + 0.5f) * stepX;
                    if (inZ && px >= 2f && px <= sx - 2f) continue;
                    int dx = Mathf.Clamp(Mathf.FloorToInt(px) + wx, 0, domW - 1);
                    int dIdx = dRow + dx;
                    float cloud = Mathf.PerlinNoise((px - fo.x) * 0.06f + 17f, (surfZ - fo.y) * 0.06f - 9f);
                    float veil = Mathf.Clamp01((cloud - 0.15f) * 1.4f);
                    float water = Mathf.Clamp01(fogPool[dIdx]);
                    float shelter = fogKeep[dIdx] < 0.75f ? 0.65f : 1f;
                    float opacity = Mathf.Min(0.5f, veil * (0.2f + 0.7f * water)) * shelter * weight;
                    Color32 color = new Color32(220, 225, 230, (byte)Mathf.Clamp(Mathf.RoundToInt(opacity * 255f), 0, 255));
                    if (canSampleNative)
                    {
                        int nx = Mathf.Clamp(Mathf.RoundToInt(px), 0, sx);
                        int nz = Mathf.Clamp(Mathf.RoundToInt(surfZ), oz, oz + sz);
                        if (nx >= nativeValid.minX && nx <= nativeValid.maxX && nz >= nativeValid.minZ && nz <= nativeValid.maxZ)
                        {
                            int tx = ((nx % nativeW) + nativeW) % nativeW, tz = ((nz % nativeH) + nativeH) % nativeH;
                            Color32 edge = nativePixels[tz * (nativeW + 1) + tx];
                            float distance = Mathf.Max(Mathf.Max(-px, px - sx), Mathf.Max(-lz, lz - sz));
                            float blend = Mathf.Clamp01(1f - Mathf.Max(0f, distance) * 0.25f);
                            color.r = (byte)Mathf.RoundToInt(Mathf.Lerp(color.r, edge.r, blend));
                            color.g = (byte)Mathf.RoundToInt(Mathf.Lerp(color.g, edge.g, blend));
                            color.b = (byte)Mathf.RoundToInt(Mathf.Lerp(color.b, edge.b, blend));
                            color.a = (byte)Mathf.RoundToInt(Mathf.Lerp(color.a, edge.a * weight, blend));
                        }
                    }
                    fogPx[pRow + j] = color;
                }
            }

            if (fogTex == null)
                fogTex = new Texture2D(tw, th, TextureFormat.RGBA32, false) { name = "BTB_QW_Fog", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            fogTex.SetPixels32(fogPx);
            fogTex.Apply(false, false);

            if (fogMat == null)
                fogMat = new Material(ShaderDatabase.Transparent) { name = "BTB_QW_FogMat", renderQueue = 2901, color = Color.white };
            fogMat.mainTexture = fogTex;

            if (rebuildMesh)
            {
                fogBandZ = bandMinZ;
                BuildTexturedRingMesh(ref fogRingMesh, "BTB_QW_FogRing", domMinX, domMinZ, domMaxX, domMaxZ, 0, bandMinZ, snap.sizeX, bandMinZ + snap.sizeZ);
            }
        }

        private void BuildTexturedRingMesh(ref Mesh mesh, string name, int vx0, int vz0, int vx1, int vz1, int inX0, int inZ0, int inX1, int inZ1)
        {
            ringVerts.Clear();
            ringUvs.Clear();
            ringTris.Clear();
            float invW = 1f / Mathf.Max(1, vx1 - vx0);
            float invH = 1f / Mathf.Max(1, vz1 - vz0);

            void Quad(float x0, float z0, float x1, float z1)
            {
                if (x1 <= x0 || z1 <= z0) return;
                int i = ringVerts.Count;
                float u0 = (x0 - vx0) * invW, u1 = (x1 - vx0) * invW;
                float v0 = (z0 - vz0) * invH, v1 = (z1 - vz0) * invH;
                ringVerts.Add(new Vector3(x0, 0f, z0)); ringUvs.Add(new Vector2(u0, v0));
                ringVerts.Add(new Vector3(x0, 0f, z1)); ringUvs.Add(new Vector2(u0, v1));
                ringVerts.Add(new Vector3(x1, 0f, z1)); ringUvs.Add(new Vector2(u1, v1));
                ringVerts.Add(new Vector3(x1, 0f, z0)); ringUvs.Add(new Vector2(u1, v0));
                ringTris.Add(i); ringTris.Add(i + 1); ringTris.Add(i + 2);
                ringTris.Add(i); ringTris.Add(i + 2); ringTris.Add(i + 3);
            }

            if (vx0 < inX0) Quad(vx0, vz0, Mathf.Min(vx1, inX0), vz1);
            if (vx1 > inX1) Quad(Mathf.Max(vx0, inX1), vz0, vx1, vz1);
            int mx0 = Mathf.Max(vx0, inX0), mx1 = Mathf.Min(vx1, inX1);
            if (mx0 < mx1)
            {
                if (vz0 < inZ0) Quad(mx0, vz0, mx1, Mathf.Min(vz1, inZ0));
                if (vz1 > inZ1) Quad(mx0, Mathf.Max(vz0, inZ1), mx1, vz1);
            }

            if (mesh == null) mesh = new Mesh { name = name };
            else mesh.Clear();
            mesh.SetVertices(ringVerts);
            mesh.SetUVs(0, ringUvs);
            mesh.SetTriangles(ringTris, 0);
            mesh.RecalculateBounds();
        }


        private void EnsureMaterials()
        {
            if (matsResolved) return;
            matsResolved = true;
            string[] names =
            {
                "QW_Mist", "QW_Glow", "QW_Glint", "QW_Wisp", "QW_Bubble",
                "QW_FloatLeaf", "QW_Petal", "QW_Ice", "QW_Ripple",
                "QW_Splash", "QW_RainRing", "QW_SnowNear"
            };
            for (int i = 0; i < KindCount; i++)
            {
                FleckDef fd = b.Fleck(names[i]);
                Material src = fd?.graphicData?.Graphic?.MatSingle;
                if (src != null)
                {
                    var m = new Material(src) { name = "BTB_" + names[i] };
                    if (fr.banded) m.SetFloat("_ZWriteMode", 0f);
                    if (i == PkSnow) m.renderQueue = 3202;
                    else if (fr.banded) m.renderQueue = 2670 + i;
                    else if (m.renderQueue < 2850) m.renderQueue = 2850 + i;
                    kindMat[i] = m;
                }
            }
        }

        private void StepParticles(CellRect view)
        {
            if (lastStepFrame == Time.frameCount) return;
            lastStepFrame = Time.frameCount;

            float clk = b.qwClock();
            float rawDt = lastStepClock < 0f ? 0.033f : Mathf.Clamp(clk - lastStepClock, 0f, 0.25f);
            lastStepClock = clk;
            if (rawDt <= 0f) return;

            stepAccum += rawDt;
            if (stepAccum < 0.033f) return;
            int steps = Mathf.Min(3, (int)(stepAccum / 0.033f));
            float dt = steps * 0.033f;
            stepAccum -= dt;

            float pixels = Screen.height / (2f * Mathf.Max(1f, Find.CameraDriver.ZoomRootSize));
            tinyRings = pixels * 0.28f < (tinyRings ? 0.95f : 0.80f);
            tinySplashes = pixels * 0.46f < (tinySplashes ? 0.95f : 0.80f);
            tinySnow = pixels * 0.38f < (tinySnow ? 0.95f : 0.80f);

            bool anyMoved = false;
            for (int i = 0; i < MaxParticles; i++)
            {
                if (!pool[i].alive) continue;
                anyMoved = true;
                pool[i].age += dt;
                if (pool[i].age >= pool[i].life)
                {
                    kindCount[pool[i].kind]--;
                    pool[i].alive = false;
                    continue;
                }
                pool[i].x += pool[i].vx * dt;
                pool[i].z += pool[i].vz * dt;
                pool[i].rot += pool[i].rotRate * dt;
            }
            if (anyMoved) particlesDirty = true;

            float sun = GenCelestial.CurCelestialSunGlow(map);
            float hour = GenLocalDate.HourFloat(map);
            float temp = map.mapTemperature.OutdoorTemp;
            float rain = map.weatherManager.RainRate;
            float snow = map.weatherManager.curWeather?.snowRate ?? 0f;
            bool clear = b.clearSky(map);

            int vx0 = Mathf.Max(view.minX, -snap.widthX);
            int vx1 = Mathf.Min(view.maxX, snap.sizeX + snap.widthX - 1);
            int vz0 = Mathf.Max(view.minZ, -snap.widthZ);
            int vz1 = Mathf.Min(view.maxZ, snap.sizeZ + snap.widthZ - 1);
            if (vx0 > vx1 || vz0 > vz1) return;

            bool dawn = hasExtWater && clear && hour >= 3.5f && hour < 9f && b.setMist();
            bool tide = hasExtWater && sun <= .22f && temp >= 6 && b.setGlowTide();
            bool reflection = hasExtWater && clear && sun < .16f && b.setMoonPath();
            bool marsh = hasExtMarsh && b.setWisps();
            bool drift = hasExtRiver && snap.Hydro && b.setRiver();
            bool drops = rain > 0 && AllowsWr("rainSplash");
            bool rings = drops && hasExtWater && !tinyRings && b.setRainRings();
            bool splashes = drops && !tinySplashes && b.setRainSplash() && b.setRainSplashGround();
            bool flakes = !tinySnow && snow > 0 && b.setSnowflakes() && AllowsWr("snowflakes");
            if (!(dawn || tide || reflection || marsh || drift || rings || splashes || flakes)) return;

            float wind = map.windManager.WindSpeed;
            float path = Mathf.Lerp(vx0, vx1, .5f + .24f * Mathf.Sin(hour * Mathf.PI / 12));
            float span = 1f + .09f * (vx1 - vx0);
            int budget = steps * Mathf.Clamp((vx1 - vx0 + vz1 - vz0) / 6, 12, 36);
            for (int sample = 0; sample < budget; sample++)
            {
                if (!PickExtCell(vx0, vz0, vx1, vz1, out int x, out int z, out byte flags)) continue;
                float px = x + Rand01(), pz = z + Rand01();
                float phase = Rand01();
                bool open = (flags & 1) != 0;
                bool wet = (flags & 2) != 0;
                int index = snap.Index(x, z);
                bool frozen = wet && cov != null && cov.anyIce && cov.IceByteAt(index) >= 128;
                byte kind;
                float life, size;
                float dx = 0, dz = 0, spin = 0;
                Color tint;
                if (open && flakes && phase < Mathf.Min(.42f, snow * .23f))
                {
                    kind = PkSnow;
                    life = 3 + phase; size = RandRange(.16f, .36f);
                    dx = wind * (b.gustActive() ? 1f : .5f) + RandRange(-.12f, .12f);
                    dz = -1.8f / life; spin = RandRange(-65, 65);
                    tint = new Color(1, 1, 1, .82f);
                }
                else if (!frozen && (wet ? rings : open && splashes) && phase < rain * .4f)
                {
                    kind = wet ? PkRainRing : PkSplash;
                    size = wet ? .27f : (flags & 64) != 0 ? .44f : .29f;
                    life = wet ? .48f : .18f;
                    tint = new Color(.83f, .91f, 1, wet ? .42f : .61f);
                }
                else if (frozen) continue;
                else if (marsh && (flags & 8) != 0 && phase < .12f)
                {
                    bool dark = sun < .2f;
                    kind = dark ? PkWisp : PkBubble;
                    float duration = dark ? 12 : 1;
                    life = duration * RandRange(.75f, 1.25f);
                    size = dark ? 1 : .25f;
                    dx = RandRange(-.45f,.45f) / life; dz = .35f / life;
                    tint = dark ? new Color(.67f,.92f,1,.9f) : new Color(.77f,.88f,.94f,.6f);
                }
                else if (drift && (flags & 16) != 0 && phase < .16f)
                {
                    dx = snap.flowX[index] / (float)Generator.FlowScale;
                    dz = snap.flowZ[index] / (float)Generator.FlowScale;
                    float speed = Mathf.Sqrt(dx*dx + dz*dz);
                    if (speed < .08f) continue;
                    float current = Mathf.Min(.6f, speed) / speed;
                    dx *= current;
                    dz *= current;
                    life = Mathf.Clamp(2 / speed, 2, 7);
                    kind = temp <= 0 ? PkIce : phase < .04f ? PkPetal : PkFloatLeaf;
                    tint = kind == PkIce ? Color.white : kind == PkPetal ?
                        new Color(1,.69f,.8f) : new Color(.58f,.6f,.28f);
                    size = kind == PkIce ? .56f : .37f; spin = wind * 13;
                }
                else if (dawn && (flags & 32) != 0 && phase < .23f)
                {
                    kind = PkMist; life = RandRange(5,9); size = RandRange(1.4f,2.8f);
                    dx = wind * .12f; dz = .08f;
                    tint = new Color(.9f,.95f,1,.21f);
                }
                else if (tide && (flags & 4) != 0 && phase < .18f)
                {
                    kind = PkGlow; size = RandRange(.72f,1.26f); life = 1.25f - phase * 4;
                    tint = new Color(.24f,.8f,1,.39f);
                }
                else if (reflection && wet && Mathf.Abs(px - path) < span * phase)
                {
                    kind = PkGlint; life = RandRange(.26f,.77f); size = phase * .42f + .15f;
                    tint = new Color(.91f,.96f,1,phase);
                }
                else continue;
                if (kindCount[kind] >= KindCap[kind]) continue;
                Spawn(kind, kind == PkSnow, px, pz, dx, dz, life, size, tint,
                    spin == 0 ? 0 : Rand01() * 360, spin);
            }
        }

        private static bool RefreshPool(Mesh mesh, Vector3[] positions, Color32[] colors, bool recolor)
        {
            var engine = mesh.EngineMesh;
            var data = engine.CpuStorage;
            var layout = data.Layout;
            if (!layout.TryGetAttribute(MeshData.VertexAttributeSemantic.Position, out var point) ||
                !layout.TryGetAttribute(MeshData.VertexAttributeSemantic.Color, out var tint) ||
                point.Format != MeshData.VertexAttributeFormat.Float32 || point.Dimension != 3 ||
                tint.Format != MeshData.VertexAttributeFormat.UNorm8 || tint.Dimension != 4) return false;

            var xyz = data.GetVertexStream(point.Stream).AsSpan();
            var rgba = data.GetVertexStream(tint.Stream).AsSpan();
            int stride = layout.GetStreamStride(point.Stream);
            int step = layout.GetStreamStride(tint.Stream);
            if (xyz.Length < stride * positions.Length || rgba.Length < step * colors.Length) return false;
            for (int i = 0; i < positions.Length; i++)
            {
                MemoryMarshal.Write(xyz.Slice(point.OffsetBytes + i * stride), in positions[i]);
                if (recolor) MemoryMarshal.Write(rgba.Slice(tint.OffsetBytes + i * step), in colors[i]);
            }
            engine.MarkCpuStorageChanged();
            return true;
        }

        private Mesh EnsureKindMesh(int k, int needed)
        {
            Mesh mesh = kindMesh[k];
            if (mesh != null && kindVerts[k].Length >= needed * 4) return mesh;
            if (mesh != null) UnityEngine.Object.Destroy(mesh);
            int cap = Mathf.Min(KindCap[k], Mathf.NextPowerOfTwo(Mathf.Max(4, needed)));
            var verts = new Vector3[cap * 4];
            var uvs = new Vector2[cap * 4];
            var cols = new Color32[cap * 4];
            var tris = new int[cap * 6];
            for (int q = 0; q < cap; q++)
            {
                int vi = q * 4, ti = q * 6;
                uvs[vi] = new Vector2(0f, 0f);
                uvs[vi + 1] = new Vector2(0f, 1f);
                uvs[vi + 2] = new Vector2(1f, 1f);
                uvs[vi + 3] = new Vector2(1f, 0f);
                tris[ti] = vi; tris[ti + 1] = vi + 1; tris[ti + 2] = vi + 2;
                tris[ti + 3] = vi; tris[ti + 4] = vi + 2; tris[ti + 5] = vi + 3;
            }
            mesh = new Mesh { name = "BTB_QW_Pool_" + k };
            mesh.MarkDynamic();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.bounds = new Bounds(
                new Vector3(snap.sizeX * 0.5f, 10f, snap.sizeZ * 0.5f + shiftZ),
                new Vector3(domW + 64f, 64f, domH + 64f));
            kindMesh[k] = mesh;
            kindVerts[k] = verts;
            kindCols[k] = cols;
            kindPrevQuads[k] = 0;
            return mesh;
        }

        private int DrawParticleBatches(in Matrix4x4 mat, bool airbornePass, float yAirborne)
        {
            int draws = 0;
            float yGround = Altitudes.AltitudeFor(AltitudeLayer.MoteLow) + 0.01f;
            float zOff = shiftZ;
            if (!airbornePass && particlesDirty)
            {
                Array.Fill(firstInKind, -1);
                for (int i = MaxParticles - 1; i >= 0; i--)
                {
                    if (!pool[i].alive) continue;
                    int kind = pool[i].kind;
                    nextInKind[i] = firstInKind[kind];
                    firstInKind[kind] = i;
                }
            }

            for (int k = 0; k < KindCount; k++)
            {
                if (kindCount[k] <= 0 || kindMat[k] == null) continue;
                if ((k == PkRainRing && tinyRings) || (k == PkSplash && tinySplashes) || (k == PkSnow && tinySnow)) continue;
                bool isAir = k == PkSnow;
                if (isAir != airbornePass) continue;

                Mesh mesh = kindMesh[k];
                if (particlesDirty || mesh == null)
                {
                    mesh = EnsureKindMesh(k, Mathf.Min(kindCount[k], KindCap[k]));
                    Vector3[] verts = kindVerts[k];
                    Color32[] cols = kindCols[k];
                    int cap = verts.Length / 4;
                    float y = airbornePass ? yAirborne : yGround;
                    int quads = 0;

                    bool colorsChanged = false;
                    for (int i = firstInKind[k]; i >= 0 && quads < cap; i = nextInKind[i])
                    {
                        ref Particle p = ref pool[i];
                        float t = p.age / Mathf.Max(0.01f, p.life);
                        float env = t < 0.2f ? (t / 0.2f) : t > 0.75f ? ((1f - t) / 0.25f) : 1f;
                        byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(p.color.a * env * 255f), 0, 255);
                        if (a == 0) continue;
                        Color32 c32 = new Color32((byte)(p.color.r * 255f), (byte)(p.color.g * 255f), (byte)(p.color.b * 255f), a);

                        float hs = p.scale * 0.5f;
                        float rad = p.rot * Mathf.Deg2Rad;
                        float cs = Mathf.Cos(rad) * hs, sn = Mathf.Sin(rad) * hs;
                        float cx = p.x, cz = p.z + zOff;

                        int vi = quads * 4;
                        verts[vi] = new Vector3(cx - cs + sn, y, cz - sn - cs);
                        verts[vi + 1] = new Vector3(cx - cs - sn, y, cz - sn + cs);
                        verts[vi + 2] = new Vector3(cx + cs - sn, y, cz + sn + cs);
                        verts[vi + 3] = new Vector3(cx + cs + sn, y, cz + sn - cs);
                        Color32 prevColor = cols[vi];
                        colorsChanged |= prevColor.a != a || prevColor.r != c32.r || prevColor.g != c32.g || prevColor.b != c32.b;
                        cols[vi] = c32; cols[vi + 1] = c32; cols[vi + 2] = c32; cols[vi + 3] = c32;
                        quads++;
                    }

                    int prev = kindPrevQuads[k];
                    for (int q = quads; q < prev; q++)
                    {
                        int vi = q * 4;
                        verts[vi] = verts[vi + 1] = verts[vi + 2] = verts[vi + 3] = Vector3.zero;
                    }
                    kindPrevQuads[k] = quads;
                    if ((quads > 0 || prev > 0) && !RefreshPool(mesh, verts, cols, colorsChanged))
                    {
                        mesh.SetVertices(verts);
                        if (colorsChanged) mesh.SetColors(cols);
                    }
                }

                if (mesh != null && kindPrevQuads[k] > 0)
                {
                    Graphics.DrawMesh(mesh, mat, kindMat[k], 0);
                    draws++;
                }
            }
            if (airbornePass) particlesDirty = false;
            return draws;
        }

        private bool PickExtCell(int vx0, int vz0, int vx1, int vz1, out int lx, out int lz, out byte flags)
        {
            lx = vx0 + (int)(NextUInt() % (uint)(vx1 - vx0 + 1));
            lz = vz0 + (int)(NextUInt() % (uint)(vz1 - vz0 + 1));
            if (snap.InMap(lx, lz)) { flags = 0; return false; }
            int dx = lx + snap.widthX, dz = lz + snap.widthZ;
            if ((uint)dx >= (uint)domW || (uint)dz >= (uint)domH) { flags = 0; return false; }
            flags = cellFlags[dz * domW + dx];
            return true;
        }

        private void Spawn(byte kind, bool airborne, float x, float z, float vx, float vz, float life, float scale, Color col, float rot, float rotRate)
        {
            for (int i = 0; i < MaxParticles; i++)
            {
                if (pool[i].alive) continue;
                pool[i] = new Particle
                {
                    alive = true, kind = kind, airborne = airborne,
                    x = x, z = z, vx = vx, vz = vz,
                    age = 0f, life = life, scale = scale,
                    rot = rot, rotRate = rotRate, color = col
                };
                kindCount[kind]++;
                particlesDirty = true;
                return;
            }
        }

        private uint NextUInt()
        {
            uint x = rngState;
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            return rngState = x;
        }
        private float Rand01() => (NextUInt() & 0xFFFF) * (1f / 65536f);
        private float RandRange(float a, float b) => a + (b - a) * Rand01();

        public void Dispose()
        {
            if (cloudTex != null) { UnityEngine.Object.Destroy(cloudTex); cloudTex = null; }
            if (fogTex != null) { UnityEngine.Object.Destroy(fogTex); fogTex = null; }
            if (cloudMat != null) { UnityEngine.Object.Destroy(cloudMat); cloudMat = null; }
            if (fogMat != null) { UnityEngine.Object.Destroy(fogMat); fogMat = null; }
            if (cloudRingMesh != null) { UnityEngine.Object.Destroy(cloudRingMesh); cloudRingMesh = null; }
            if (fogRingMesh != null) { UnityEngine.Object.Destroy(fogRingMesh); fogRingMesh = null; }
            for (int i = 0; i < KindCount; i++)
            {
                if (kindMat[i] != null) { UnityEngine.Object.Destroy(kindMat[i]); kindMat[i] = null; }
                if (kindMesh[i] != null) { UnityEngine.Object.Destroy(kindMesh[i]); kindMesh[i] = null; }
            }
        }
    }
}
