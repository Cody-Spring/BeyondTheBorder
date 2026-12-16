using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public sealed class CelestialLightingBinding
    {
        public const int MaxSheets = 40;

        public delegate int ReadCloudSheetsDelegate(Map map, float[] cx, float[] cz, float[] size, float[] alpha, int[] blob, byte[] flips);
        public delegate void GradientAxisDelegate(Map map, out int axisU, out int axisV);
        public delegate float GradientWarmthDelegate(float u, float v, int axisU, int axisV);

        public readonly Func<bool> lowLightDesatEnabled;
        public readonly Func<Material> nightWashMaterial;
        public readonly Func<float> nightExposedFactor;

        public readonly Func<Map, float> snowGlareAlpha;

        public readonly Func<Map, float> cloudShadowAlpha;
        public readonly Func<Map, float> cloudUnderlightAlpha;
        public readonly Func<Map, Color> cloudHotTint;
        public readonly Func<Map, Color> cloudCoolTint;
        public readonly GradientAxisDelegate cloudGradientAxis;
        public readonly GradientWarmthDelegate cloudGradientWarmth;
        public readonly ReadCloudSheetsDelegate readCloudSheets;
        public readonly Func<float[]> cloudOverlapDepths;
        public readonly Func<float, float> cloudOverlapBoost;
        public readonly Func<Texture2D> cloudAtlas;

        public static CelestialLightingBinding Create()
        {
            Type nightOverlay = GenTypes.GetTypeInAnyAssembly("CelestialLighting.NightDesaturationOverlay");
            Type features = GenTypes.GetTypeInAnyAssembly("CelestialLighting.CelestialLightingFeatures");
            Type snowGlare = GenTypes.GetTypeInAnyAssembly("CelestialLighting.SnowGlare");
            Type cloudLayers = GenTypes.GetTypeInAnyAssembly("CelestialLighting.CloudLayers");
            Type cloudDraw = GenTypes.GetTypeInAnyAssembly("CelestialLighting.CloudSheetDraw");
            Type cloudLayout = GenTypes.GetTypeInAnyAssembly("CelestialLighting.CloudSheetLayout");
            Type cloudOverlay = GenTypes.GetTypeInAnyAssembly("CelestialLighting.CloudSheetOverlay");
            Type cloudMath = GenTypes.GetTypeInAnyAssembly("CelestialLighting.CloudSheetMath");
            Type cloudField = GenTypes.GetTypeInAnyAssembly("CelestialLighting.CloudField");
            if (nightOverlay == null && snowGlare == null && cloudLayers == null) return null;

            return new CelestialLightingBinding(nightOverlay, features, snowGlare, cloudLayers, cloudDraw, cloudLayout, cloudOverlay, cloudMath, cloudField);
        }

        private CelestialLightingBinding(Type nightOverlay, Type features, Type snowGlare,
            Type cloudLayers, Type cloudDraw, Type cloudLayout, Type cloudOverlay, Type cloudMath, Type cloudField)
        {
            lowLightDesatEnabled = CompileStaticPropOrField<bool>(features, "LowLightDesaturation");
            nightWashMaterial = CompileStaticPropOrField<Material>(nightOverlay, "Material");
            nightExposedFactor = CompileStaticPropOrField<float>(nightOverlay, "ExposedFactor");

            snowGlareAlpha = CompileStaticFunc<Map, float>(snowGlare, "AlphaFor");

            cloudShadowAlpha = CompileStaticFunc<Map, float>(cloudLayers, "ShadowAlphaFor");
            cloudUnderlightAlpha = CompileStaticFunc<Map, float>(cloudLayers, "StrengthFor");
            cloudHotTint = CompileRgbToColor(cloudLayers, "HotTintFor");
            cloudCoolTint = CompileRgbToColor(cloudLayers, "CoolTintFor");
            cloudOverlapDepths = CompileStaticPropOrField<float[]>(cloudDraw, "OverlapDepths");
            cloudOverlapBoost = CompileStaticFunc<float, float>(cloudMath, "OverlapBoost") ?? (_ => 1f);
            cloudAtlas = CompileStaticPropOrField<Texture2D>(cloudOverlay, "Atlas");

            MethodInfo axisM = cloudLayers == null ? null : AccessTools.Method(cloudLayers, "GradientAxisFor", new[] { typeof(Map), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
            if (axisM != null) cloudGradientAxis = (GradientAxisDelegate)Delegate.CreateDelegate(typeof(GradientAxisDelegate), axisM);

            MethodInfo warmthM = cloudField == null ? null : AccessTools.Method(cloudField, "GradientWarmth", new[] { typeof(float), typeof(float), typeof(int), typeof(int) });
            if (warmthM != null) cloudGradientWarmth = (GradientWarmthDelegate)Delegate.CreateDelegate(typeof(GradientWarmthDelegate), warmthM);

            if (cloudDraw != null && cloudLayout != null)
                readCloudSheets = CompileReadCloudSheets(cloudDraw, cloudLayout);
        }

        private static Func<T> CompileStaticPropOrField<T>(Type t, string name)
        {
            if (t == null) return null;
            PropertyInfo p = AccessTools.Property(t, name);
            if (p != null && typeof(T).IsAssignableFrom(p.PropertyType) && p.GetGetMethod(true)?.IsStatic == true)
                return Expression.Lambda<Func<T>>(Expression.Convert(Expression.Property(null, p), typeof(T))).Compile();
            FieldInfo f = AccessTools.Field(t, name);
            if (f != null && f.IsStatic && typeof(T).IsAssignableFrom(f.FieldType))
                return Expression.Lambda<Func<T>>(Expression.Convert(Expression.Field(null, f), typeof(T))).Compile();
            return null;
        }

        private static Func<TArg, TRes> CompileStaticFunc<TArg, TRes>(Type t, string name)
        {
            if (t == null) return null;
            MethodInfo m = AccessTools.Method(t, name, new[] { typeof(TArg) });
            if (m == null || !m.IsStatic || m.ReturnType != typeof(TRes)) return null;
            return (Func<TArg, TRes>)Delegate.CreateDelegate(typeof(Func<TArg, TRes>), m);
        }

        private static Func<Map, Color> CompileRgbToColor(Type cloudLayers, string methodName)
        {
            if (cloudLayers == null) return null;
            MethodInfo m = AccessTools.Method(cloudLayers, methodName, new[] { typeof(Map) });
            if (m == null || !m.IsStatic) return null;
            Type rgbT = m.ReturnType;
            FieldInfo fR = AccessTools.Field(rgbT, "R");
            FieldInfo fG = AccessTools.Field(rgbT, "G");
            FieldInfo fB = AccessTools.Field(rgbT, "B");
            ConstructorInfo colorCtor = typeof(Color).GetConstructor(new[] { typeof(float), typeof(float), typeof(float), typeof(float) });
            if (fR == null || fG == null || fB == null || colorCtor == null) return null;

            ParameterExpression mapP = Expression.Parameter(typeof(Map), "map");
            ParameterExpression rgbV = Expression.Variable(rgbT, "rgb");
            BlockExpression body = Expression.Block(
                new[] { rgbV },
                Expression.Assign(rgbV, Expression.Call(m, mapP)),
                Expression.New(colorCtor,
                    Expression.Field(rgbV, fR),
                    Expression.Field(rgbV, fG),
                    Expression.Field(rgbV, fB),
                    Expression.Constant(1f)));
            return Expression.Lambda<Func<Map, Color>>(body, mapP).Compile();
        }

        private static ReadCloudSheetsDelegate CompileReadCloudSheets(Type cloudDraw, Type cloudLayout)
        {
            Type placementT = cloudLayout.GetNestedType("Placement", BindingFlags.Public | BindingFlags.NonPublic);
            if (placementT == null) return null;
            Type arrT = placementT.MakeArrayType();
            MethodInfo placeM = AccessTools.Method(cloudDraw, "PlaceSheets", new[] { typeof(Map), arrT.MakeByRefType() });
            MethodInfo blobM = AccessTools.Method(cloudLayout, "BlobFor", new[] { placementT.MakeByRefType(), typeof(int) });
            FieldInfo fCx = AccessTools.Field(placementT, "CenterX");
            FieldInfo fCz = AccessTools.Field(placementT, "CenterZ");
            FieldInfo fSz = AccessTools.Field(placementT, "Size");
            FieldInfo fAl = AccessTools.Field(placementT, "Alpha");
            FieldInfo fFu = AccessTools.Field(placementT, "FlipU");
            FieldInfo fFv = AccessTools.Field(placementT, "FlipV");
            if (placeM == null || blobM == null || fCx == null || fCz == null || fSz == null || fAl == null || fFu == null || fFv == null)
                return null;

            ParameterExpression mapP = Expression.Parameter(typeof(Map), "map");
            ParameterExpression cxP = Expression.Parameter(typeof(float[]), "cx");
            ParameterExpression czP = Expression.Parameter(typeof(float[]), "cz");
            ParameterExpression szP = Expression.Parameter(typeof(float[]), "sz");
            ParameterExpression alP = Expression.Parameter(typeof(float[]), "al");
            ParameterExpression blobP = Expression.Parameter(typeof(int[]), "blob");
            ParameterExpression flipsP = Expression.Parameter(typeof(byte[]), "flips");

            ParameterExpression arrV = Expression.Variable(arrT, "arr");
            ParameterExpression countV = Expression.Variable(typeof(int), "count");
            ParameterExpression iV = Expression.Variable(typeof(int), "i");
            ParameterExpression pV = Expression.Variable(placementT, "p");
            LabelTarget breakLbl = Expression.Label("break");

            Expression flipByte = Expression.Convert(
                Expression.Or(
                    Expression.Condition(Expression.Field(pV, fFu), Expression.Constant(1), Expression.Constant(0)),
                    Expression.Condition(Expression.Field(pV, fFv), Expression.Constant(2), Expression.Constant(0))),
                typeof(byte));

            Expression loopBody = Expression.Block(
                Expression.IfThen(Expression.GreaterThanOrEqual(iV, countV), Expression.Break(breakLbl)),
                Expression.Assign(pV, Expression.ArrayIndex(arrV, iV)),
                Expression.Assign(Expression.ArrayAccess(cxP, iV), Expression.Field(pV, fCx)),
                Expression.Assign(Expression.ArrayAccess(czP, iV), Expression.Field(pV, fCz)),
                Expression.Assign(Expression.ArrayAccess(szP, iV), Expression.Field(pV, fSz)),
                Expression.Assign(Expression.ArrayAccess(alP, iV), Expression.Field(pV, fAl)),
                Expression.Assign(Expression.ArrayAccess(blobP, iV), Expression.Call(blobM, pV, Expression.Constant(3))),
                Expression.Assign(Expression.ArrayAccess(flipsP, iV), flipByte),
                Expression.PostIncrementAssign(iV));

            BlockExpression body = Expression.Block(
                new[] { arrV, countV, iV, pV },
                Expression.Assign(countV, Expression.Call(placeM, mapP, arrV)),
                Expression.IfThen(
                    Expression.GreaterThan(countV, Expression.ArrayLength(cxP)),
                    Expression.Assign(countV, Expression.ArrayLength(cxP))),
                Expression.IfThen(
                    Expression.Equal(arrV, Expression.Constant(null, arrT)),
                    Expression.Assign(countV, Expression.Constant(0))),
                Expression.Assign(iV, Expression.Constant(0)),
                Expression.Loop(loopBody, breakLbl),
                countV);

            return Expression.Lambda<ReadCloudSheetsDelegate>(body, mapP, cxP, czP, szP, alP, blobP, flipsP).Compile();
        }
    }

    public sealed class CelestialLightingCompat : IExteriorCompat
    {
        private readonly CelestialLightingBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly float shiftZ;

        private Mesh ringMesh;
        private Material nightWashMat;
        private Material snowGlareMat;
        private float lastNightAlpha = -1f;
        private float lastGlareAlpha = -1f;

        private Mesh cloudShadowMesh;
        private Mesh cloudUnderlightMesh;
        private Material cloudShadowMat;
        private Material cloudUnderlightMat;
        private bool cloudShadowHasTris;
        private bool cloudUnderlightHasTris;
        private int lastCloudTick = int.MinValue;
        private int lastCloudBandZ = int.MinValue;
        private float lastShadowAlpha = -1f;
        private float lastUnderlightAlpha = -1f;

        private readonly float[] shCx = new float[CelestialLightingBinding.MaxSheets];
        private readonly float[] shCz = new float[CelestialLightingBinding.MaxSheets];
        private readonly float[] shSize = new float[CelestialLightingBinding.MaxSheets];
        private readonly float[] shAlpha = new float[CelestialLightingBinding.MaxSheets];
        private readonly int[] shBlob = new int[CelestialLightingBinding.MaxSheets];
        private readonly byte[] shFlips = new byte[CelestialLightingBinding.MaxSheets];
        private readonly List<Vector3> verts = new List<Vector3>(128);
        private readonly List<Vector2> uvs = new List<Vector2>(128);
        private readonly List<Color32> colors = new List<Color32>(128);
        private readonly List<int> tris = new List<int>(192);

        public string Name => "Celestial Lighting";
        public bool Active => true;
        public bool SuppressTerrain(TerrainDef def) => false;
        public bool SuppressGenericIce => false;
        public bool SuppressGenericSnow => false;

        public static CelestialLightingCompat TryCreate(CelestialLightingBinding b, Map map, Frame fr, Snapshot snap, float shiftZ)
        {
            if (b == null || map == null || snap == null) return null;
            return new CelestialLightingCompat(b, map, fr, snap, shiftZ);
        }

        private CelestialLightingCompat(CelestialLightingBinding b, Map map, Frame fr, Snapshot snap, float shiftZ)
        {
            this.b = b;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.shiftZ = shiftZ;
        }

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ) => 0;

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            int draws = 0;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;

            if (b.nightWashMaterial != null && b.nightExposedFactor != null && (b.lowLightDesatEnabled == null || b.lowLightDesatEnabled()))
            {
                Material srcMat = b.nightWashMaterial();
                if (srcMat != null)
                {
                    float a = srcMat.color.a * Mathf.Clamp01(b.nightExposedFactor());
                    if (a > 0.0005f)
                    {
                        EnsureRingMesh();
                        if (nightWashMat == null)
                        {
                            nightWashMat = new Material(ShaderDatabase.Transparent)
                            {
                                name = "BTB_CL_NightDesat",
                                mainTexture = BaseContent.WhiteTex,
                                color = new Color(0.11f, 0.11f, 0.11f, a)
                            };
                            lastNightAlpha = a;
                        }
                        else if (Mathf.Abs(a - lastNightAlpha) > 0.0005f)
                        {
                            nightWashMat.color = new Color(0.11f, 0.11f, 0.11f, a);
                            lastNightAlpha = a;
                        }
                        Matrix4x4 m = shiftedGlobal * Matrix4x4.Translate(new Vector3(0f, Altitudes.AltitudeFor((AltitudeLayer)31), 0f));
                        Graphics.DrawMesh(ringMesh, m, nightWashMat, drawLayer);
                        draws++;
                    }
                }
            }

            if (b.snowGlareAlpha != null)
            {
                float glare = b.snowGlareAlpha(map);
                if (glare > 0.0005f)
                {
                    EnsureRingMesh();
                    if (snowGlareMat == null)
                    {
                        snowGlareMat = new Material(ShaderDatabase.MoteGlow)
                        {
                            name = "BTB_CL_SnowGlare",
                            color = new Color(1f, 1f, 1f, glare)
                        };
                        lastGlareAlpha = glare;
                    }
                    else if (Mathf.Abs(glare - lastGlareAlpha) > 0.0005f)
                    {
                        snowGlareMat.color = new Color(1f, 1f, 1f, glare);
                        lastGlareAlpha = glare;
                    }
                    Matrix4x4 m = shiftedGlobal * Matrix4x4.Translate(new Vector3(0f, Altitudes.AltitudeFor((AltitudeLayer)33), 0f));
                    Graphics.DrawMesh(ringMesh, m, snowGlareMat, drawLayer);
                    draws++;
                }
            }

            if (b.readCloudSheets != null && b.cloudAtlas != null)
            {
                float shadowAlpha = b.cloudShadowAlpha != null ? b.cloudShadowAlpha(map) : 0f;
                float underAlpha = b.cloudUnderlightAlpha != null ? b.cloudUnderlightAlpha(map) : 0f;
                if (shadowAlpha > 0.0005f || underAlpha > 0.0005f)
                {
                    int tick = Find.TickManager?.TicksAbs ?? 0;
                    int bandMinZ = fr.banded ? Mathf.RoundToInt(localGlobal.m23) : 0;
                    if (tick != lastCloudTick || bandMinZ != lastCloudBandZ || Mathf.Abs(shadowAlpha - lastShadowAlpha) > 0.002f || Mathf.Abs(underAlpha - lastUnderlightAlpha) > 0.002f)
                    {
                        lastCloudTick = tick;
                        lastCloudBandZ = bandMinZ;
                        lastShadowAlpha = shadowAlpha;
                        lastUnderlightAlpha = underAlpha;
                        RebuildExteriorClouds(shadowAlpha, underAlpha, bandMinZ);
                    }
                    float yCloud = Altitudes.AltitudeFor((AltitudeLayer)33);
                    Matrix4x4 m = shiftedGlobal * Matrix4x4.Translate(new Vector3(0f, yCloud, 0f));
                    if (underAlpha > 0.0005f && cloudUnderlightHasTris && cloudUnderlightMesh != null && cloudUnderlightMat != null)
                    {
                        Graphics.DrawMesh(cloudUnderlightMesh, m, cloudUnderlightMat, drawLayer);
                        draws++;
                    }
                    if (shadowAlpha > 0.0005f && cloudShadowHasTris && cloudShadowMesh != null && cloudShadowMat != null)
                    {
                        Graphics.DrawMesh(cloudShadowMesh, m, cloudShadowMat, drawLayer);
                        draws++;
                    }
                }
            }

            return draws;
        }

        private void EnsureRingMesh()
        {
            if (ringMesh != null) return;
            float far = Mathf.Max(500f, snap.MaxWidth + CameraEnvelope.MaxOverflow + 64f);
            float sx = snap.sizeX, sz = snap.sizeZ;
            verts.Clear();
            uvs.Clear();
            tris.Clear();
            AddFlatQuad(-far, 0f, 0f, sz);
            AddFlatQuad(sx, 0f, sx + far, sz);
            AddFlatQuad(-far, sz, sx + far, sz + far);
            AddFlatQuad(-far, -far, sx + far, 0f);
            ringMesh = new Mesh { name = "BTB_CL_ExteriorRing" };
            ringMesh.SetVertices(verts);
            ringMesh.SetUVs(0, uvs);
            ringMesh.SetTriangles(tris, 0);
            ringMesh.RecalculateBounds();
        }

        private void AddFlatQuad(float x0, float z0, float x1, float z1)
        {
            int n = verts.Count;
            verts.Add(new Vector3(x0, 0f, z0 + shiftZ));
            verts.Add(new Vector3(x0, 0f, z1 + shiftZ));
            verts.Add(new Vector3(x1, 0f, z1 + shiftZ));
            verts.Add(new Vector3(x1, 0f, z0 + shiftZ));
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(0f, 1f));
            uvs.Add(new Vector2(1f, 1f));
            uvs.Add(new Vector2(1f, 0f));
            tris.Add(n); tris.Add(n + 1); tris.Add(n + 2);
            tris.Add(n); tris.Add(n + 2); tris.Add(n + 3);
        }

        private void RebuildExteriorClouds(float shadowAlpha, float underAlpha, int bandMinZ)
        {
            cloudShadowHasTris = false;
            cloudUnderlightHasTris = false;
            Texture2D atlas = b.cloudAtlas();
            if (atlas == null) return;

            int count = b.readCloudSheets(map, shCx, shCz, shSize, shAlpha, shBlob, shFlips);
            if (count <= 0) return;
            float[] depths = b.cloudOverlapDepths?.Invoke();
            float mapX = map.Size.x, mapZ = map.Size.z;
            float sx = snap.sizeX, sz = snap.sizeZ;
            float oz = bandMinZ;

            if (shadowAlpha > 0.0005f)
            {
                verts.Clear(); uvs.Clear(); colors.Clear(); tris.Clear();
                for (int i = 0; i < count; i++)
                {
                    float half = shSize[i] * 0.5f;
                    float cx = shCx[i], cz = shCz[i];
                    if (cx + half <= 0f || cx - half >= mapX || cz + half <= 0f || cz - half >= mapZ) continue;
                    float lx0 = cx - half, lx1 = cx + half;
                    float lz0 = cz - half - oz, lz1 = cz + half - oz;
                    if (lx0 >= 0f && lx1 <= sx && lz0 >= 0f && lz1 <= sz) continue;
                    float boost = depths != null && i < depths.Length ? b.cloudOverlapBoost(depths[i]) : 1f;
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(shadowAlpha * shAlpha[i] * boost, 1f) * 255f), 0, 255);
                    if (a == 0) continue;
                    EmitExteriorClippedCloud(lx0, lz0, lx1, lz1, shBlob[i], shFlips[i], sx, sz, new Color32(0, 0, 0, a));
                }
                if (tris.Count > 0)
                {
                    if (cloudShadowMat == null)
                        cloudShadowMat = new Material(ShaderDatabase.Transparent) { name = "BTB_CL_CloudShadow", mainTexture = atlas, color = Color.white };
                    else if (cloudShadowMat.mainTexture != atlas)
                        cloudShadowMat.mainTexture = atlas;
                    cloudShadowMesh ??= new Mesh { name = "BTB_CL_CloudShadowMesh" };
                    cloudShadowMesh.Clear();
                    cloudShadowMesh.SetVertices(verts);
                    cloudShadowMesh.SetUVs(0, uvs);
                    cloudShadowMesh.SetColors(colors);
                    cloudShadowMesh.SetTriangles(tris, 0);
                    cloudShadowMesh.RecalculateBounds();
                    cloudShadowHasTris = true;
                }
            }

            if (underAlpha > 0.0005f && b.cloudHotTint != null && b.cloudCoolTint != null && b.cloudGradientAxis != null && b.cloudGradientWarmth != null)
            {
                Color hot = b.cloudHotTint(map);
                Color cool = b.cloudCoolTint(map);
                b.cloudGradientAxis(map, out int axisU, out int axisV);
                verts.Clear(); uvs.Clear(); colors.Clear(); tris.Clear();
                for (int i = 0; i < count; i++)
                {
                    float half = shSize[i] * 0.5f;
                    float cx = shCx[i], cz = shCz[i];
                    if (cx + half <= 0f || cx - half >= mapX || cz + half <= 0f || cz - half >= mapZ) continue;
                    float lx0 = cx - half, lx1 = cx + half;
                    float lz0 = cz - half - oz, lz1 = cz + half - oz;
                    if (lx0 >= 0f && lx1 <= sx && lz0 >= 0f && lz1 <= sz) continue;
                    float boost = depths != null && i < depths.Length ? b.cloudOverlapBoost(depths[i]) : 1f;
                    float aF = Mathf.Min(underAlpha * shAlpha[i] * boost, 1f);
                    if (aF <= 0.001f) continue;
                    float t = b.cloudGradientWarmth(cx / mapX, cz / mapZ, axisU, axisV);
                    Color32 col = new Color(
                        cool.r + (hot.r - cool.r) * t,
                        cool.g + (hot.g - cool.g) * t,
                        cool.b + (hot.b - cool.b) * t,
                        aF);
                    EmitExteriorClippedCloud(lx0, lz0, lx1, lz1, shBlob[i], shFlips[i], sx, sz, col);
                }
                if (tris.Count > 0)
                {
                    if (cloudUnderlightMat == null)
                        cloudUnderlightMat = new Material(ShaderDatabase.MoteGlow) { name = "BTB_CL_CloudUnderlight", mainTexture = atlas, color = Color.white };
                    else if (cloudUnderlightMat.mainTexture != atlas)
                        cloudUnderlightMat.mainTexture = atlas;
                    cloudUnderlightMesh ??= new Mesh { name = "BTB_CL_CloudUnderlightMesh" };
                    cloudUnderlightMesh.Clear();
                    cloudUnderlightMesh.SetVertices(verts);
                    cloudUnderlightMesh.SetUVs(0, uvs);
                    cloudUnderlightMesh.SetColors(colors);
                    cloudUnderlightMesh.SetTriangles(tris, 0);
                    cloudUnderlightMesh.RecalculateBounds();
                    cloudUnderlightHasTris = true;
                }
            }
        }

        private void EmitExteriorClippedCloud(float x0, float z0, float x1, float z1, int blob, byte flips, float sx, float sz, Color32 col)
        {
            float spanX = x1 - x0, spanZ = z1 - z0;
            if (spanX <= 0.01f || spanZ <= 0.01f) return;
            const float cell = 1f / 3f;
            float uMin = (blob % 3) * cell, uMax = uMin + cell;
            float vMin = (blob / 3) * cell, vMax = vMin + cell;
            if ((flips & 1) != 0) { float tmp = uMin; uMin = uMax; uMax = tmp; }
            if ((flips & 2) != 0) { float tmp = vMin; vMin = vMax; vMax = tmp; }

            if (x0 < 0f) EmitCloudSubQuad(x0, z0, Mathf.Min(x1, 0f), z1, x0, z0, spanX, spanZ, uMin, uMax, vMin, vMax, col);
            if (x1 > sx) EmitCloudSubQuad(Mathf.Max(x0, sx), z0, x1, z1, x0, z0, spanX, spanZ, uMin, uMax, vMin, vMax, col);
            float mx0 = Mathf.Max(x0, 0f), mx1 = Mathf.Min(x1, sx);
            if (mx0 < mx1)
            {
                if (z0 < 0f) EmitCloudSubQuad(mx0, z0, mx1, Mathf.Min(z1, 0f), x0, z0, spanX, spanZ, uMin, uMax, vMin, vMax, col);
                if (z1 > sz) EmitCloudSubQuad(mx0, Mathf.Max(z0, sz), mx1, z1, x0, z0, spanX, spanZ, uMin, uMax, vMin, vMax, col);
            }
        }

        private void EmitCloudSubQuad(float rx0, float rz0, float rx1, float rz1,
            float ox, float oz, float spanX, float spanZ,
            float uMin, float uMax, float vMin, float vMax, Color32 col)
        {
            if (rx0 >= rx1 || rz0 >= rz1) return;
            float u0 = Mathf.Lerp(uMin, uMax, (rx0 - ox) / spanX);
            float u1 = Mathf.Lerp(uMin, uMax, (rx1 - ox) / spanX);
            float v0 = Mathf.Lerp(vMin, vMax, (rz0 - oz) / spanZ);
            float v1 = Mathf.Lerp(vMin, vMax, (rz1 - oz) / spanZ);
            int n = verts.Count;
            verts.Add(new Vector3(rx0, 0f, rz0 + shiftZ));
            verts.Add(new Vector3(rx0, 0f, rz1 + shiftZ));
            verts.Add(new Vector3(rx1, 0f, rz1 + shiftZ));
            verts.Add(new Vector3(rx1, 0f, rz0 + shiftZ));
            uvs.Add(new Vector2(u0, v0));
            uvs.Add(new Vector2(u0, v1));
            uvs.Add(new Vector2(u1, v1));
            uvs.Add(new Vector2(u1, v0));
            colors.Add(col); colors.Add(col); colors.Add(col); colors.Add(col);
            tris.Add(n); tris.Add(n + 1); tris.Add(n + 2);
            tris.Add(n); tris.Add(n + 2); tris.Add(n + 3);
        }

        public void OnCoverageChanged() { }

        public void Dispose()
        {
            if (ringMesh != null) { UnityEngine.Object.Destroy(ringMesh); ringMesh = null; }
            if (nightWashMat != null) { UnityEngine.Object.Destroy(nightWashMat); nightWashMat = null; }
            if (snowGlareMat != null) { UnityEngine.Object.Destroy(snowGlareMat); snowGlareMat = null; }
            if (cloudShadowMesh != null) { UnityEngine.Object.Destroy(cloudShadowMesh); cloudShadowMesh = null; }
            if (cloudUnderlightMesh != null) { UnityEngine.Object.Destroy(cloudUnderlightMesh); cloudUnderlightMesh = null; }
            if (cloudShadowMat != null) { UnityEngine.Object.Destroy(cloudShadowMat); cloudShadowMat = null; }
            if (cloudUnderlightMat != null) { UnityEngine.Object.Destroy(cloudUnderlightMat); cloudUnderlightMat = null; }
        }
    }
}
