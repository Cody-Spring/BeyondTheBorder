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
    public sealed class WeatherReimaginedBinding
    {
        public readonly Func<bool> eisAn;
        public readonly Func<bool> eisdeckeAn;
        public readonly Func<int> eisdeckeZellen;
        public readonly Func<float> eisdeckeKachel;
        public readonly Func<bool> innenAus;
        public readonly int weatherLayer;
        public readonly Shader moteGroundShader, moteTreeShader, auroraShader;
        public readonly TerrainDef wrIceShallow, wrIceDeep;

        private readonly Func<HashSet<string>> getFremdAus;
        private readonly Func<WeatherDef, int> getFremdArt;
        private WeatherDef cachedQwWeather;
        private int cachedQwAusCount = -1;
        private bool cachedQwFog = true, cachedQwLightning = true, cachedQwRain = true, cachedQwSnow = true;
        private static readonly string[] QwWetterKeys =
        {
            "choco.quietwonders|rain", "choco.quietwonders|torrentialRain", "choco.quietwonders|bloodRain",
            "choco.quietwonders|toxRain", "choco.quietwonders|snowGentle", "choco.quietwonders|snowHard",
            "choco.quietwonders|blizzard", "choco.quietwonders|fog", "choco.quietwonders|lightning"
        };

        private readonly FieldInfo auroraMat;
        private readonly Func<bool> auroraSetting;

        public bool IsIceEnabled => (eisAn == null || eisAn()) && (eisdeckeAn == null || eisdeckeAn());
        public int LiveIceCells => eisdeckeZellen != null ? eisdeckeZellen() : 0;
        public float IceTileScale => eisdeckeKachel != null ? eisdeckeKachel() : 0.1f;
        public bool IndoorSuppressionOn => innenAus == null || innenAus();

        public static WeatherReimaginedBinding Create()
        {
            Type frei = GenTypes.GetTypeInAnyAssembly("LivingWeather.Freiflaeche");
            Type schicht = GenTypes.GetTypeInAnyAssembly("LivingWeather.SchichtUeberlagerung");
            Type eisdecke = GenTypes.GetTypeInAnyAssembly("LivingWeather.Eisdecke");
            Type eis = GenTypes.GetTypeInAnyAssembly("WeatherReimagined.Eis");
            Type kachel = GenTypes.GetTypeInAnyAssembly("LivingWeather.Kachelgitter");
            Type shaderPruef = GenTypes.GetTypeInAnyAssembly("WeatherReimagined.ShaderPruefung");
            if (frei == null || schicht == null) return null;

            MethodInfo zeichnen = AccessTools.Method(frei, "Zeichnen",
                new[] { typeof(Map), typeof(Matrix4x4), typeof(Material), typeof(bool), typeof(bool), typeof(bool) });
            if (zeichnen == null) return null;

            var b = new WeatherReimaginedBinding(frei, schicht, eisdecke, eis, kachel, shaderPruef, zeichnen);
            return b;
        }

        private WeatherReimaginedBinding(Type frei, Type schicht, Type eisdecke, Type eis, Type kachel, Type shaderPruef, MethodInfo zeichnen)
        {
            eisAn = CompileStaticField<bool>(eis, "An");
            eisdeckeAn = CompileStaticField<bool>(eisdecke, "An");
            eisdeckeZellen = CompileStaticField<int>(eisdecke, "Zellen");
            eisdeckeKachel = CompileStaticField<float>(eisdecke, "Kachel");
            innenAus = CompileStaticField<bool>(schicht, "InnenAus");

            int layer = 0;
            FieldInfo ebeneF = kachel == null ? null : AccessTools.Field(kachel, "Ebene");
            if (ebeneF != null && ebeneF.GetValue(null) is int l && l >= 0) layer = l;
            weatherLayer = layer;

            MethodInfo progM = shaderPruef == null ? null : AccessTools.Method(shaderPruef, "Programm", new[] { typeof(string) });
            if (progM != null)
            {
                moteGroundShader = progM.Invoke(null, new object[] { "WR_MoteGround" }) as Shader;
                moteTreeShader = progM.Invoke(null, new object[] { "WR_MoteTree" }) as Shader;
                auroraShader = progM.Invoke(null, new object[] { "WR_Aurora" }) as Shader;
            }

            wrIceShallow = DefDatabase<TerrainDef>.GetNamedSilentFail("WR_Ice");
            wrIceDeep = DefDatabase<TerrainDef>.GetNamedSilentFail("WR_IceDeep");

            Type fremd = GenTypes.GetTypeInAnyAssembly("WeatherReimagined.Fremdwetter");
            if (fremd != null)
            {
                getFremdAus = CompileStaticField<HashSet<string>>(fremd, "aus");
                MethodInfo artM = AccessTools.Method(fremd, "Art", new[] { typeof(WeatherDef) });
                if (artM != null && artM.IsStatic)
                {
                    ParameterExpression wp = Expression.Parameter(typeof(WeatherDef));
                    Expression call = Expression.Call(artM, wp);
                    if (artM.ReturnType.IsEnum || artM.ReturnType == typeof(int))
                    {
                        getFremdArt = Expression.Lambda<Func<WeatherDef, int>>(Expression.Convert(call, typeof(int)), wp).Compile();
                    }
                    else if (Nullable.GetUnderlyingType(artM.ReturnType) is Type u && u.IsEnum)
                    {
                        var v = Expression.Variable(artM.ReturnType);
                        var body = Expression.Block(new[] { v },
                            Expression.Assign(v, call),
                            Expression.Condition(
                                Expression.Property(v, "HasValue"),
                                Expression.Convert(Expression.Property(v, "Value"), typeof(int)),
                                Expression.Constant(-1)));
                        getFremdArt = Expression.Lambda<Func<WeatherDef, int>>(body, wp).Compile();
                    }
                }
            }

            Type auroraT = GenTypes.GetTypeInAnyAssembly("LivingWeather.Aurora");
            Type einstT = GenTypes.GetTypeInAnyAssembly("WeatherReimagined.Einstellungen");
            if (auroraT != null) auroraMat = AccessTools.Field(auroraT, "material");
            if (einstT != null) auroraSetting = CompileStaticField<bool>(einstT, "Aurora");

            var harmony = Integrations.Hooks("wr");
            harmony.Patch(zeichnen, postfix: new HarmonyMethod(typeof(WeatherReimaginedCompat), nameof(WeatherReimaginedCompat.FreiflaechePostfix)));

            MethodInfo auroraDraw = auroraT == null ? null : AccessTools.Method(auroraT, "Zeichnen", new[] { typeof(Map) });
            if (auroraDraw != null)
                harmony.Patch(auroraDraw, postfix: new HarmonyMethod(typeof(WeatherReimaginedCompat), nameof(WeatherReimaginedCompat.AuroraPostfix)));
        }

        public bool AllowsQuietWonders(Map map, string qwEffectKey)
        {
            if (getFremdAus == null || map == null) return true;
            HashSet<string> aus = getFremdAus();
            int ausCount = aus != null ? aus.Count : 0;
            if (ausCount == 0) return true;
            WeatherDef curW = map.weatherManager?.curWeather;
            if (curW != cachedQwWeather || ausCount != cachedQwAusCount)
            {
                cachedQwWeather = curW;
                cachedQwAusCount = ausCount;
                cachedQwLightning = !aus.Contains("choco.quietwonders|lightning");
                cachedQwFog = !aus.Contains("choco.quietwonders|fog");
                cachedQwRain = true;
                cachedQwSnow = true;
                if (getFremdArt != null && curW != null)
                {
                    int artIdx = getFremdArt(curW);
                    if ((uint)artIdx < (uint)QwWetterKeys.Length)
                    {
                        if (artIdx <= 3) cachedQwRain = !aus.Contains(QwWetterKeys[artIdx]);
                        else if (artIdx <= 6) cachedQwSnow = !aus.Contains(QwWetterKeys[artIdx]);
                    }
                }
            }
            if (qwEffectKey == "fogBanks") return cachedQwFog;
            if (qwEffectKey == "rainSplash") return cachedQwRain;
            if (qwEffectKey == "snowflakes") return cachedQwSnow;
            if (qwEffectKey == "lightning") return cachedQwLightning;
            return true;
        }

        public bool IsWrIceDef(TerrainDef t) => t != null && (t == wrIceShallow || t == wrIceDeep);

        public Material GetAuroraMat() => auroraMat?.GetValue(null) as Material;
        public bool IsAuroraEnabled => auroraSetting == null || auroraSetting();

        private static Func<T> CompileStaticField<T>(Type t, string name)
        {
            if (t == null) return null;
            FieldInfo fi = AccessTools.Field(t, name);
            if (fi == null || !fi.IsStatic || fi.FieldType != typeof(T)) return null;
            return Expression.Lambda<Func<T>>(Expression.Field(null, fi)).Compile();
        }
    }

    public sealed class WeatherReimaginedCompat : IExteriorCompat
    {
        private static readonly int WrEisId = Shader.PropertyToID("_WR_Eis");
        private readonly int maskWidth, maskHeight;
        private Func<IntVec3, float> freezeResistance;
        private static readonly int WrEisMaskeId = Shader.PropertyToID("_WR_EisMaske");

        private static readonly Dictionary<Map, WeatherReimaginedCompat> ActiveByMap = new Dictionary<Map, WeatherReimaginedCompat>();

        private const byte FamNone = 0, FamFlach = 1, FamTief = 2, FamFluss = 3, FamMeer = 4;

        private readonly WeatherReimaginedBinding b;
        private readonly Map map;
        private readonly Frame fr;
        private readonly Snapshot snap;
        private readonly Coverage cov;
        private readonly ExteriorChunk[] chunks;
        private readonly float shiftZ;
        private readonly int domW, domH;

        private readonly byte[] fam;
        private readonly byte[] landDist;
        private readonly bool[] isWater;
        private readonly bool[] isDeep;
        private readonly bool hasExteriorWater;

        private struct IntWaterCell { public int maskIdx; public int mapCellIdx; public byte fam; }
        private struct ExtWaterCell { public int maskIdx; public int lx, physZ; public byte fam, landDist; public bool isDeep; public float cachedScore; }
        private IntWaterCell[] intWaterCells;
        private ExtWaterCell[] extWaterCells;
        private int cachedNoiseYear = int.MinValue;
        private readonly int[] famTotal = new int[5];
        private readonly int[] famFrozen = new int[5];
        private readonly float[] maxWiderstand = new float[5];

        private Texture2D iceMaskTex;
        private Color32[] iceMaskPx;
        private bool maskDirty;
        private Material iceMat;
        private DrawPart[] iceChunkParts;
        private bool iceBuilt, iceFailed, anyExtIce, lastColdRiverReach;
        private int lastLiveIceCells = -1;
        private int lastCovVersion = -1;
        private int lastYear = -1;
        private float lastIceSyncTime = -999f;

        private Mesh ringMesh;
        private int ringMinX, ringMinZ, ringMaxX, ringMaxZ, ringBandMinZ, ringBandMaxZ;
        private readonly List<Vector3> rVerts = new List<Vector3>(16);
        private readonly List<Vector2> rUvs = new List<Vector2>(16);
        private readonly List<int> rTris = new List<int>(24);
        private readonly Dictionary<(Material src, bool boden), Material> extOverlayMats = new Dictionary<(Material, bool), Material>();

        private int lastDrawnFrame = -1;
        private CellRect lastViewLocal;
        private int lastBandMinZ;
        private bool lastBanded;
        private int lastLevel;

        public string Name => "Weather Reimagined";
        public bool Active => true;
        public bool SuppressTerrain(TerrainDef def) => false;
        public bool SuppressGenericIce => b.IsIceEnabled && !iceFailed;
        public bool SuppressGenericSnow => false;

        public static WeatherReimaginedCompat TryCreate(WeatherReimaginedBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            if (b == null || map == null || snap == null) return null;
            return new WeatherReimaginedCompat(b, map, fr, snap, cov, chunks, shiftZ);
        }

        private WeatherReimaginedCompat(WeatherReimaginedBinding b, Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ)
        {
            this.b = b;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            this.cov = cov;
            this.chunks = chunks;
            this.shiftZ = shiftZ;
            this.domW = snap.DomainW;
            this.domH = snap.DomainH;
            maskWidth = domW + 8;
            maskHeight = domH + 8;

            int n = domW * domH;
            fam = new byte[n];
            landDist = new byte[n];
            isWater = new bool[n];
            isDeep = new bool[n];
            hasExteriorWater = ClassifyDomainWater();

            ActiveByMap[map] = this;
        }

        private bool ClassifyDomainWater()
        {
            int wx = snap.widthX, wz = snap.widthZ;
            bool anyExtW = false;
            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    TerrainDef td;
                    if (snap.InMap(lx, lz))
                    {
                        IntVec3 c = fr.Cell(lx, lz);
                        td = map.terrainGrid.TerrainAtIgnoreTemp(map.cellIndices.CellToIndex(c));
                    }
                    else
                    {
                        td = snap.terrainDefs[snap.terrain[snap.Index(lx, lz)]];
                    }
                    if (td != null && td.IsWater)
                    {
                        isWater[idx] = true;
                        isDeep[idx] = td.defName.IndexOf("Deep", StringComparison.Ordinal) >= 0;
                        fam[idx] = ClassifyWaterFamily(td);
                        landDist[idx] = 5;
                        if (!snap.InMap(lx, lz)) anyExtW = true;
                    }
                    else
                    {
                        landDist[idx] = 0;
                    }
                }
            }
            if (!anyExtW) return false;

            for (int dz = 0; dz < domH; dz++)
            {
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int idx = row + dx;
                    byte d = landDist[idx];
                    if (d == 0) continue;
                    if (dx > 0 && landDist[idx - 1] + 1 < d) d = (byte)(landDist[idx - 1] + 1);
                    if (dz > 0 && landDist[idx - domW] + 1 < d) d = (byte)(landDist[idx - domW] + 1);
                    landDist[idx] = d;
                }
            }
            for (int dz = domH - 1; dz >= 0; dz--)
            {
                int row = dz * domW;
                for (int dx = domW - 1; dx >= 0; dx--)
                {
                    int idx = row + dx;
                    byte d = landDist[idx];
                    if (d == 0) continue;
                    if (dx + 1 < domW && landDist[idx + 1] + 1 < d) d = (byte)(landDist[idx + 1] + 1);
                    if (dz + 1 < domH && landDist[idx + domW] + 1 < d) d = (byte)(landDist[idx + domW] + 1);
                    landDist[idx] = d;
                }
            }

            var intList = new List<IntWaterCell>(2048);
            var extList = new List<ExtWaterCell>(4096);
            for (int dz = 0; dz < domH; dz++)
            {
                int lz = dz - wz;
                int physZ = lz + fr.originZ;
                int row = dz * domW;
                for (int dx = 0; dx < domW; dx++)
                {
                    int lx = dx - wx;
                    int idx = row + dx;
                    if (!isWater[idx]) continue;
                    if (snap.InMap(lx, lz))
                    {
                        intList.Add(new IntWaterCell
                        {
                            maskIdx = lx < 4 || lz < 4 || lx >= snap.sizeX - 4 || lz >= snap.sizeZ - 4 ? MaskIndex(lx, physZ) : -1,
                            mapCellIdx = map.cellIndices.CellToIndex(fr.Cell(lx, lz)),
                            fam = fam[idx],
                        });
                    }
                    else
                    {
                        extList.Add(new ExtWaterCell
                        {
                            maskIdx = MaskIndex(lx, physZ),
                            lx = lx,
                            physZ = physZ,
                            fam = fam[idx],
                            landDist = landDist[idx],
                            isDeep = isDeep[idx],
                        });
                    }
                }
            }
            intWaterCells = intList.ToArray();
            extWaterCells = extList.ToArray();
            return true;
        }

        private static byte ClassifyWaterFamily(TerrainDef t)
        {
            if (t == null || !t.IsWater) return FamNone;
            string n = t.defName;
            if (n.IndexOf("Flood", StringComparison.Ordinal) >= 0 || n.IndexOf("Lava", StringComparison.Ordinal) >= 0)
                return FamNone;
            if (t.IsOcean || n.IndexOf("Ocean", StringComparison.Ordinal) >= 0)
                return n.IndexOf("Deep", StringComparison.Ordinal) >= 0 ? FamNone : FamMeer;
            if (t.IsRiver || n.IndexOf("Moving", StringComparison.Ordinal) >= 0)
                return FamFluss;
            if (n.IndexOf("Deep", StringComparison.Ordinal) >= 0)
                return FamTief;
            return t.canFreeze ? FamFlach : FamNone;
        }

        public void OnCoverageChanged() => lastCovVersion = -1;

        internal IExteriorCompat snowOwner;
        private bool rainSnow;

        private int MaskIndex(int x, int z)
        {
            int col = x % maskWidth, row = z % maskHeight;
            if (col < 0) col += maskWidth;
            if (row < 0) row += maskHeight;
            return row * maskWidth + col;
        }

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            lastDrawnFrame = Time.frameCount;
            lastViewLocal = view;
            lastBanded = fr.banded;
            lastBandMinZ = fr.banded ? Mathf.RoundToInt(local.m23) : 0;
            lastLevel = level;

            if ((level > 0 && fr.levelLayout == null) || !hasExteriorWater || !b.IsIceEnabled || iceFailed) return 0;

            int liveCells = b.LiveIceCells;
            int year = GenLocalDate.Year(map);
            bool coldRiver = map.mapTemperature.OutdoorTemp < -22f;
            int covVer = cov != null ? cov.version : 0;
            bool forceIce = !iceBuilt || year != lastYear || (liveCells > 0) != (lastLiveIceCells > 0);
            int cellStep = Math.Max(12, intWaterCells != null ? intWaterCells.Length / 40 : 12);
            bool iceChanged = Math.Abs(liveCells - lastLiveIceCells) >= cellStep
                || (liveCells > 0 && (coldRiver != lastColdRiverReach || covVer != lastCovVersion));
            float now = Time.realtimeSinceStartup;
            if (forceIce || (iceChanged && now - lastIceSyncTime >= 0.50f))
            {
                RebuildIceMask(liveCells, year, coldRiver);
                lastLiveIceCells = liveCells;
                lastCovVersion = covVer;
                lastYear = year;
                lastColdRiverReach = coldRiver;
                lastIceSyncTime = now;
            }
            if (!anyExtIce || iceMat == null || iceChunkParts == null) return 0;

            bool lateIce = snowOwner != null && snowOwner.Active && snowOwner.SuppressGenericSnow;
            if (rainSnow != lateIce)
            {
                rainSnow = lateIce;
                iceMat.renderQueue = lateIce ? 2600 : 2400;
            }

            int draws = 0;
            int drawLayer = fr.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            for (int i = 0; i < iceChunkParts.Length; i++)
            {
                DrawPart p = iceChunkParts[i];
                if (p.mesh == null) continue;
                if (p.maxX < vMinX || p.minX > vMaxX || p.maxZ < vMinZ || p.minZ > vMaxZ) continue;
                Graphics.DrawMesh(p.mesh, shifted, iceMat, drawLayer);
                draws++;
            }
            return draws;
        }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ) => 0;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void RebuildIceMask(int liveCells, int year, bool coldRiver)
        {
            iceBuilt = true;
            if (liveCells <= 0)
            {
                anyExtIce = false;
                return;
            }

            if (iceMat == null)
            {
                if (!InitIceMaterialAndMeshes())
                {
                    iceFailed = true;
                    anyExtIce = false;
                    BtbLog.WarnOnce("Weather Reimagined ice shader, texture or freeze calculation unavailable. Using generic exterior ice.");
                    return;
                }
            }

            iceMaskPx ??= new Color32[maskWidth * maskHeight];

            if (cachedNoiseYear != year)
            {
                for (int i = 0; i < extWaterCells.Length; i++)
                {
                    ref ExtWaterCell ew = ref extWaterCells[i];
                    if (ew.fam == FamNone || (ew.fam == FamMeer && ew.landDist > 3)
                        || (ew.fam == FamFluss && ew.landDist > 4)) continue;
                    float shoreBias = ew.landDist <= 1 ? -0.14f : ew.landDist == 2 ? -0.05f : 0.04f;
                    ew.cachedScore = freezeResistance(new IntVec3(ew.lx, 0, ew.physZ)) + shoreBias;
                }
                cachedNoiseYear = year;
            }

            Array.Clear(famTotal, 0, 5);
            Array.Clear(famFrozen, 0, 5);
            TerrainGrid tg = map.terrainGrid;
            for (int i = 0; i < intWaterCells.Length; i++)
            {
                ref readonly IntWaterCell iw = ref intWaterCells[i];
                TerrainDef temp = tg.TempTerrainAt(iw.mapCellIdx);
                bool frozen = b.IsWrIceDef(temp);
                if (iw.fam != FamNone)
                {
                    famTotal[iw.fam]++;
                    if (frozen) famFrozen[iw.fam]++;
                }
                if (iw.maskIdx < 0) continue;
                byte r = (byte)(frozen ? 255 : 0);
                byte g = (byte)(frozen && temp == b.wrIceDeep ? 255 : 0);
                WriteMask(iw.maskIdx, r, g);
            }

            for (int f = 1; f <= 4; f++)
            {
                if (famFrozen[f] <= 0 || famTotal[f] <= 0)
                {
                    maxWiderstand[f] = -1f;
                    continue;
                }
                maxWiderstand[f] = Mathf.Clamp01((float)famFrozen[f] / famTotal[f]);
            }

            int riverMaxDist = coldRiver ? 4 : 3;
            bool anyExt = false;
            for (int i = 0; i < extWaterCells.Length; i++)
            {
                ref readonly ExtWaterCell ew = ref extWaterCells[i];
                bool frozen = false;
                float thresh = maxWiderstand[ew.fam];
                if (thresh > 0f)
                {
                    bool reachOk = true;
                    if (ew.fam == FamFluss) reachOk = ew.landDist <= riverMaxDist;
                    else if (ew.fam == FamMeer) reachOk = ew.landDist <= 3;

                    if (reachOk)
                        frozen = thresh >= 0.995f || ew.cachedScore <= thresh;
                }
                if (frozen) anyExt = true;
                WriteMask(ew.maskIdx, (byte)(frozen ? 255 : 0), (byte)(frozen && ew.isDeep ? 255 : 0));
            }

            anyExtIce = anyExt;
            if (!anyExt) return;

            if (iceMaskTex == null)
            {
                iceMaskTex = new Texture2D(maskWidth, maskHeight, TextureFormat.RGBA32, false, true)
                {
                    name = "BTB_WR_IceMask",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Repeat
                };
            }
            if (maskDirty)
            {
                iceMaskTex.SetPixels32(iceMaskPx);
                iceMaskTex.Apply(false, false);
                maskDirty = false;
            }

            iceMat.SetTexture(WrEisMaskeId, iceMaskTex);
            iceMat.SetVector(WrEisId, new Vector4(maskWidth, maskHeight, b.IceTileScale, 0f));
        }

        private void WriteMask(int index, byte ice, byte deep)
        {
            ref Color32 pixel = ref iceMaskPx[index];
            if (pixel.r == ice && pixel.g == deep && pixel.b == 255) return;
            pixel = new Color32(ice, deep, 255, 255);
            maskDirty = true;
        }

        private bool InitIceMaterialAndMeshes()
        {
            if (!ShaderContract.Supports("WR_Ice", "_WR_Eis", "_WR_EisMaske")) return false;
            Shader sh = DefDatabase<ShaderDef>.GetNamedSilentFail("WR_Ice")?.Shader;
            Texture2D mainTex = ContentFinder<Texture2D>.Get("Terrain/WR_Ice", false);
            Type type = GenTypes.GetTypeInAnyAssembly("LivingWeather.Vereisung");
            MethodInfo score = type?.GetMethod("Widerstand", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new[] { typeof(IntVec3) }, null);
            if (sh == null || !sh.isSupported || mainTex == null || score?.ReturnType != typeof(float) ||
                map.GetComponent(type) is not MapComponent component) return false;
            freezeResistance = (Func<IntVec3, float>)Delegate.CreateDelegate(typeof(Func<IntVec3, float>), component, score, false);
            if (freezeResistance == null) return false;

            iceMat = new Material(sh) { name = "BTB_WR_Ice", color = Color.white, mainTexture = mainTex };
            iceMat.SetFloat("_WR_EisModus", 0f);

            iceChunkParts = new DrawPart[chunks.Length];
            int wx = snap.widthX, wz = snap.widthZ;
            float y = Altitudes.AltitudeFor(AltitudeLayer.Terrain) + 0.12f;
            var strips = new List<(int x0, int z0, int x1, int z1)>(4);

            for (int ci = 0; ci < chunks.Length; ci++)
            {
                ExteriorChunk c = chunks[ci];
                bool hasW = false;
                int cx0 = Mathf.Max(0, c.minX + wx - 3), cz0 = Mathf.Max(0, c.minZ + wz - 3);
                int cx1 = Mathf.Min(domW - 1, c.maxX + wx + 3), cz1 = Mathf.Min(domH - 1, c.maxZ + wz + 3);
                for (int dz = cz0; dz <= cz1 && !hasW; dz++)
                {
                    int row = dz * domW;
                    for (int dx = cx0; dx <= cx1; dx++)
                        if (isWater[row + dx]) { hasW = true; break; }
                }
                if (!hasW) continue;

                strips.Clear();
                CollectExteriorSubRects(c.minX, c.minZ, c.maxX, c.maxZ, strips);
                if (strips.Count == 0) continue;

                var verts = new Vector3[strips.Count * 4];
                var tris = new int[strips.Count * 6];
                for (int si = 0; si < strips.Count; si++)
                {
                    var (sx0, sz0, sx1, sz1) = strips[si];
                    float px0 = sx0, px1 = sx1 + 1;
                    float pz0 = sz0 + shiftZ, pz1 = sz1 + 1 + shiftZ;
                    int vi = si * 4, ti = si * 6;
                    verts[vi] = new Vector3(px0, y, pz0);
                    verts[vi + 1] = new Vector3(px0, y, pz1);
                    verts[vi + 2] = new Vector3(px1, y, pz1);
                    verts[vi + 3] = new Vector3(px1, y, pz0);
                    tris[ti] = vi; tris[ti + 1] = vi + 1; tris[ti + 2] = vi + 2;
                    tris[ti + 3] = vi; tris[ti + 4] = vi + 2; tris[ti + 5] = vi + 3;
                }
                var uv = new Vector2[verts.Length];
                for (int k = 0; k < verts.Length; k++)
                    uv[k] = new Vector2(verts[k].x / maskWidth, verts[k].z / maskHeight);
                var mesh = new Mesh { name = "BTB_WR_Ice_Chunk" };
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                iceChunkParts[ci] = new DrawPart { mesh = mesh, mat = iceMat, layer = 0, minX = c.bMinX, minZ = c.bMinZ, maxX = c.bMaxX, maxZ = c.bMaxZ };
            }
            return true;
        }

        private void CollectExteriorSubRects(int x0, int z0, int x1, int z1, List<(int, int, int, int)> outRects)
        {
            int sx = snap.sizeX, sz = snap.sizeZ;
            if (x1 < 0 || x0 >= sx || z1 < 0 || z0 >= sz)
            {
                outRects.Add((x0, z0, x1, z1));
                return;
            }
            if (x0 < 0) outRects.Add((x0, z0, Mathf.Min(x1, -1), z1));
            if (x1 >= sx) outRects.Add((Mathf.Max(x0, sx), z0, x1, z1));
            int mx0 = Mathf.Max(x0, 0), mx1 = Mathf.Min(x1, sx - 1);
            if (mx0 <= mx1)
            {
                if (z0 < 0) outRects.Add((mx0, z0, mx1, Mathf.Min(z1, -1)));
                if (z1 >= sz) outRects.Add((mx0, Mathf.Max(z0, sz), mx1, z1));
            }
        }


        public static void FreiflaechePostfix(Map map, Matrix4x4 matrix, Material mat, bool nurGebaut, bool boden, bool eigen)
        {
            if (map == null || Patch_DrawClippers.InteriorNow(map) || mat == null || map != Find.CurrentMap) return;
            if (!ActiveByMap.TryGetValue(map, out WeatherReimaginedCompat wr)) return;
            wr.DrawExteriorOverlay(matrix, mat, boden, eigen);
        }

        public static void AuroraPostfix(Map map)
        {
            if (map == null || Patch_DrawClippers.InteriorNow(map) || !LevelBands.Any || map != Find.CurrentMap) return;
            WeatherReimaginedBinding binding = Integrations.WeatherReimagined;
            if (binding == null || binding.IndoorSuppressionOn) return;
            if (!ActiveByMap.TryGetValue(map, out WeatherReimaginedCompat wr)) return;
            if (!Patch_DrawClippers.HandlesBandCurtain(map)) return;
            if (!wr.b.IsAuroraEnabled) return;
            Material mat = wr.b.GetAuroraMat();
            if (mat == null) return;
            if (map.gameConditionManager?.GetActiveCondition<GameCondition_Aurora>() == null) return;
            wr.DrawExteriorOverlay(Matrix4x4.TRS(new Vector3(0f, Altitudes.AltitudeFor(AltitudeLayer.Weather), 0f), Quaternion.identity, Vector3.one), mat, boden: false, eigen: true);
        }

        private void DrawExteriorOverlay(Matrix4x4 matrix, Material mat, bool boden, bool eigen)
        {
            if (!ResolveVisibleExterior(out int vMinX, out int vMinZ, out int vMaxX, out int vMaxZ, out int bandMinZ, out bool banded))
                return;
            if (boden && lastLevel > 0) return;

            if (vMinX >= vMaxX || vMinZ >= vMaxZ) return;
            Mesh ring = fr.banded
                ? GetOrUpdateRingMesh(vMinX, vMinZ, vMaxX, vMaxZ, bandMinZ)
                : GetOrUpdateRingMesh(-snap.widthX, -snap.widthZ, snap.sizeX + snap.widthX, snap.sizeZ + snap.widthZ, 0);
            if (ring == null || ring.vertexCount == 0) return;

            Material drawMat = eigen ? mat : GetExteriorOverlayMat(mat, boden);
            float y;
            if (banded)
            {
                if (boden)
                {
                    float curtainY = Altitudes.AltitudeFor((AltitudeLayer)36) + 0.01f;
                    y = curtainY + 0.02f + matrix.m13 * 0.05f;
                }
                else
                {
                    y = BorderComponent.WeatherY;
                }
            }
            else
            {
                y = matrix.m13;
            }

            Graphics.DrawMesh(ring, Matrix4x4.TRS(new Vector3(0f, y, 0f), Quaternion.identity, Vector3.one), drawMat, b.weatherLayer);
            BtbStats.drawCalls++;
        }

        private bool ResolveVisibleExterior(out int minX, out int minZ, out int maxX, out int maxZ, out int bandMinZ, out bool banded)
        {
            if (Patch_DrawClippers.InteriorNow(map))
            {
                minX = minZ = maxX = maxZ = bandMinZ = 0;
                banded = false;
                return false;
            }
            if (Time.frameCount - lastDrawnFrame <= 1)
            {
                banded = lastBanded;
                bandMinZ = lastBandMinZ;
                CellRect lv = lastViewLocal;
                if (lv.minX < 0 || lv.maxX >= snap.sizeX || lv.minZ < 0 || lv.maxZ >= snap.sizeZ)
                {
                    minX = Mathf.Max(lv.minX - 2, -snap.widthX);
                    maxX = Mathf.Min(lv.maxX + 3, snap.sizeX + snap.widthX);
                    minZ = Mathf.Max(lv.minZ - 2, -snap.widthZ) + bandMinZ;
                    maxZ = Mathf.Min(lv.maxZ + 3, snap.sizeZ + snap.widthZ) + bandMinZ;
                    return true;
                }
            }

            minX = minZ = maxX = maxZ = bandMinZ = 0;
            banded = false;
            CameraDriver cd = Find.CameraDriver;
            if (cd == null) return false;
            if (fr.banded)
            {
                if (!Patch_DrawClippers.HandlesBandCurtain(map)) return false;
                LevelBands.Shown(map, fr, out _, out bandMinZ, out _);
                banded = true;
            }
            CellRect cv = banded ? Patch_DrawClippers.UnclippedViewRect() : cd.CurrentViewRect;
            int lx0 = cv.minX, lx1 = cv.maxX;
            int lz0 = cv.minZ - bandMinZ, lz1 = cv.maxZ - bandMinZ;
            if (lx0 >= 0 && lx1 < snap.sizeX && lz0 >= 0 && lz1 < snap.sizeZ) return false;

            minX = Mathf.Max(lx0 - 2, -snap.widthX);
            maxX = Mathf.Min(lx1 + 3, snap.sizeX + snap.widthX);
            minZ = Mathf.Max(lz0 - 2, -snap.widthZ) + bandMinZ;
            maxZ = Mathf.Min(lz1 + 3, snap.sizeZ + snap.widthZ) + bandMinZ;
            return true;
        }

        private Material GetExteriorOverlayMat(Material src, bool boden)
        {
            var key = (src, boden);
            if (!extOverlayMats.TryGetValue(key, out Material m) || m == null)
            {
                Shader target = boden ? (b.moteGroundShader ?? src.shader) : (b.moteTreeShader ?? src.shader);
                m = new Material(src) { name = "BTB_WR_" + (boden ? "Ground" : "Air"), shader = target };
                extOverlayMats[key] = m;
            }
            m.color = src.color;
            m.mainTextureScale = src.mainTextureScale;
            m.mainTextureOffset = src.mainTextureOffset;
            return m;
        }

        private Mesh GetOrUpdateRingMesh(int vx0, int vz0, int vx1, int vz1, int bandMinZ)
        {
            int bandMaxZ = bandMinZ + snap.sizeZ;
            if (ringMesh != null && vx0 == ringMinX && vz0 == ringMinZ && vx1 == ringMaxX && vz1 == ringMaxZ
                && bandMinZ == ringBandMinZ && bandMaxZ == ringBandMaxZ)
                return ringMesh;

            ringMinX = vx0; ringMinZ = vz0; ringMaxX = vx1; ringMaxZ = vz1;
            ringBandMinZ = bandMinZ; ringBandMaxZ = bandMaxZ;

            rVerts.Clear();
            rUvs.Clear();
            rTris.Clear();

            int sx = snap.sizeX;
            if (vx0 < 0) AddQuad(vx0, vz0, Mathf.Min(vx1, 0), vz1);
            if (vx1 > sx) AddQuad(Mathf.Max(vx0, sx), vz0, vx1, vz1);
            int mx0 = Mathf.Max(vx0, 0), mx1 = Mathf.Min(vx1, sx);
            if (mx0 < mx1)
            {
                if (vz0 < bandMinZ) AddQuad(mx0, vz0, mx1, Mathf.Min(vz1, bandMinZ));
                if (vz1 > bandMaxZ) AddQuad(mx0, Mathf.Max(vz0, bandMaxZ), mx1, vz1);
            }

            if (ringMesh == null) ringMesh = new Mesh { name = "BTB_WR_OverlayRing" };
            else ringMesh.Clear();
            ringMesh.SetVertices(rVerts);
            ringMesh.SetUVs(0, rUvs);
            ringMesh.SetTriangles(rTris, 0);
            ringMesh.RecalculateBounds();
            return ringMesh;
        }

        private void AddQuad(float x0, float z0, float x1, float z1)
        {
            if (x1 <= x0 || z1 <= z0) return;
            int i = rVerts.Count;
            rVerts.Add(new Vector3(x0, 0f, z0));
            rVerts.Add(new Vector3(x0, 0f, z1));
            rVerts.Add(new Vector3(x1, 0f, z1));
            rVerts.Add(new Vector3(x1, 0f, z0));
            rUvs.Add(new Vector2(x0, z0));
            rUvs.Add(new Vector2(x0, z1));
            rUvs.Add(new Vector2(x1, z1));
            rUvs.Add(new Vector2(x1, z0));
            rTris.Add(i); rTris.Add(i + 1); rTris.Add(i + 2);
            rTris.Add(i); rTris.Add(i + 2); rTris.Add(i + 3);
        }

        public void Dispose()
        {
            if (ActiveByMap.TryGetValue(map, out var cur) && cur == this)
                ActiveByMap.Remove(map);
            if (iceChunkParts != null)
            {
                for (int i = 0; i < iceChunkParts.Length; i++)
                    if (iceChunkParts[i].mesh != null) UnityEngine.Object.Destroy(iceChunkParts[i].mesh);
                iceChunkParts = null;
            }
            if (iceMat != null) { UnityEngine.Object.Destroy(iceMat); iceMat = null; }
            if (iceMaskTex != null) { UnityEngine.Object.Destroy(iceMaskTex); iceMaskTex = null; }
            if (ringMesh != null) { UnityEngine.Object.Destroy(ringMesh); ringMesh = null; }
            foreach (Material m in extOverlayMats.Values)
                if (m != null) UnityEngine.Object.Destroy(m);
            extOverlayMats.Clear();
        }
    }
}
