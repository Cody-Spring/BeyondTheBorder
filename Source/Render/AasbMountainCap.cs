using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public partial class ExteriorRenderer
    {
        private const int AasbRootQueue = 2670;
        private const int AasbFieldQueue = 2675;
        private const int AasbCapQueue = 2680;
        private const int AasbFadeQueueBase = 2685;
        private const int AasbCliffDepth = 2;
        private const float AasbFaceDarkest = 0.42f;
        private const float AasbFillerOffset = 0.25f;
        private const float AasbFillerNorthShift = 0.09f;
        private const float AasbFillerAltBias = 0.03f;
        private const float AasbMeadowFadeAltBias = 0.04f;

        private static readonly IntVec3[] AasbSearch =
        {
            IntVec3.South,
            IntVec3.East,
            IntVec3.North,
            IntVec3.West,
            IntVec3.South + IntVec3.East,
            IntVec3.North + IntVec3.East,
            IntVec3.South + IntVec3.West,
            IntVec3.North + IntVec3.West,
        };

        private static readonly Dictionary<Material, Material> aasbRootMats = new();
        private static readonly Dictionary<Material, Material> aasbFieldMats = new();
        private static readonly Dictionary<Material, Material> aasbCapMats = new();
        private static readonly Dictionary<Material, Material> aasbFadeMats = new();

        private readonly TerrainDef[] aasbMeadowAdj = new TerrainDef[8];
        private TerrainDef aasbMountainTopDef;
        private TerrainDef aasbRoofSurfaceDef;
        private bool aasbDefsResolved;

        private void EnsureAasbDefs()
        {
            if (aasbDefsResolved) return;
            aasbDefsResolved = true;
            aasbMountainTopDef = DefDatabase<TerrainDef>.GetNamedSilentFail("AB_MountainTop");
            aasbRoofSurfaceDef = DefDatabase<TerrainDef>.GetNamedSilentFail("AB_RoofSurface");
        }

        private static Material AasbRootMat(Material source) => GetAasbClone(aasbRootMats, source, AasbRootQueue, fade: false);

        private static Material AasbCapMat(Material source) => GetAasbClone(aasbCapMats, source, AasbCapQueue, fade: false);

        private static Material AasbFieldMat(Material source) => GetAasbClone(aasbFieldMats, source, AasbFieldQueue, fade: true);

        private static Material AasbFadeMat(Material source)
        {
            if (source == null) return null;
            int step = Mathf.Clamp((source.renderQueue - 2000) / 25, 0, 10);
            return GetAasbClone(aasbFadeMats, source, AasbFadeQueueBase + step, fade: true);
        }

        private static Material GetAasbClone(Dictionary<Material, Material> cache, Material source, int queue, bool fade)
        {
            if (source == null) return null;
            if (cache.TryGetValue(source, out Material m)) return m;
            if (cache.Count > 512) cache.Clear();
            m = new Material(source) { name = source.name + " (BTB AASB cap)", renderQueue = queue };
            if (fade && m.shader == ShaderDatabase.TerrainHard && ShaderDatabase.TerrainFadeRough != null)
            {
                m.shader = ShaderDatabase.TerrainFadeRough;
                m.SetTexture(ShaderPropertyIDs.AlphaAddTex, TexGame.AlphaAddTex);
            }
            if (m.HasProperty("_ZWriteMode")) m.SetFloat("_ZWriteMode", 0f);
            cache[source] = m;
            return m;
        }

        private bool IsAasbMeadowTerrain(TerrainDef t)
        {
            if (t == null || t.dontRender || t.IsWater || t == aasbMountainTopDef) return false;
            if (t == TerrainDefOf.Soil || t == TerrainDefOf.Gravel || t == aasbRoofSurfaceDef) return true;
            if (t.edgeType == TerrainDef.TerrainEdgeType.Hard) return false;
            return t.natural || t.fertility > 0f;
        }

        private byte AasbCellKind(int x, int z)
        {
            EnsureAasbDefs();
            if (!snap.InDomain(x, z)) return LevelLayers.Ledge;
            if (snap.InMap(x, z))
            {
                IntVec3 c = fr.Cell(x, z);
                Building ed = map.edificeGrid[c];
                if (ed != null && (ed.def.mineable || (ed.def.building != null && ed.def.building.isNaturalRock)))
                    return LevelLayers.Rock;
                TerrainDef t = map.terrainGrid.TerrainAt(c);
                if (t == null) return LevelLayers.Open;
                if (t == aasbMountainTopDef) return LevelLayers.Ledge;
                if (t.dontRender || t.IsWater) return LevelLayers.Open;
                return IsAasbMeadowTerrain(t) ? LevelLayers.Meadow : LevelLayers.Open;
            }
            return (byte)(levelKinds[snap.Index(x, z)] & LevelLayers.KindMask);
        }

        private bool AasbCapLinked(int x, int z) => !snap.InDomain(x, z) || AasbCellKind(x, z) != LevelLayers.Open;

        private bool AasbIsMass(int x, int z)
        {
            if (!snap.InDomain(x, z)) return false;
            byte k = AasbCellKind(x, z);
            return k == LevelLayers.Rock || k == LevelLayers.Ledge;
        }

        private int AasbFaceDepth(int x, int z)
        {
            for (int i = 0; i < AasbCliffDepth; i++)
            {
                int nz = z - 1 - i;
                if (!snap.InDomain(x, nz)) return -1;
                byte k = AasbCellKind(x, nz);
                if (k == LevelLayers.Open) return i;
                if (k != LevelLayers.Rock && k != LevelLayers.Ledge) return -1;
            }
            return -1;
        }

        private static Color32 AasbFaceShade(int depthFromDrop, bool northEdge)
        {
            if (depthFromDrop < 0) return White;
            float t = Mathf.Clamp01((depthFromDrop + (northEdge ? 1f : 0f)) / AasbCliffDepth);
            byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(AasbFaceDarkest, 1f, t) * 255f), 0, 255);
            return new Color32(b, b, b, 255);
        }

        private ThingDef AasbHostRockAt(int x, int z)
        {
            if (surfaceSnap != null && surfaceSnap.InDomain(x, z) && !surfaceSnap.InMap(x, z))
            {
                int i = surfaceSnap.Index(x, z);
                byte r = surfaceSnap.rock[i];
                if (r != 0 && surfaceSnap.rockDefs[r - 1] != null) return surfaceSnap.rockDefs[r - 1];
                for (int k = 0; k < 8; k++)
                {
                    IntVec3 o = GenAdj.AdjacentCells[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (!surfaceSnap.InDomain(nx, nz)) continue;
                    if (surfaceSnap.InMap(nx, nz))
                    {
                        Building ed = map.edificeGrid[new IntVec3(nx, 0, surfaceSnap.originZ + nz)];
                        if (ed != null && ed.def.mineable && ed.def.building != null && !ed.def.building.isResourceRock && ed.def.building.naturalTerrain != null)
                            return ed.def;
                    }
                    else
                    {
                        byte nr = surfaceSnap.rock[surfaceSnap.Index(nx, nz)];
                        if (nr != 0 && surfaceSnap.rockDefs[nr - 1] != null) return surfaceSnap.rockDefs[nr - 1];
                    }
                }
            }
            if (surfaceSnap?.rockDefs != null)
                foreach (ThingDef rd in surfaceSnap.rockDefs)
                    if (rd != null) return rd;
            if (snap.rockDefs != null)
                foreach (ThingDef rd in snap.rockDefs)
                    if (rd != null) return rd;
            return ThingDefOf.Granite;
        }

        private TerrainDef AasbSampleSurfaceTerrain(int x, int z)
        {
            EnsureAasbDefs();
            if (surfaceSnap != null && surfaceSnap.InDomain(x, z))
            {
                if (surfaceSnap.InMap(x, z))
                {
                    TerrainDef mt = map.terrainGrid.TerrainAt(new IntVec3(x, 0, surfaceSnap.originZ + z));
                    if (mt != null && !mt.dontRender && !mt.IsWater && mt != aasbMountainTopDef) return mt;
                }
                else
                {
                    int si = surfaceSnap.Index(x, z);
                    byte sr = surfaceSnap.rock[si];
                    if (sr != 0 && surfaceSnap.rockDefs[sr - 1]?.building?.naturalTerrain is TerrainDef rt) return rt;
                    TerrainDef st = surfaceSnap.terrainDefs[surfaceSnap.terrain[si]];
                    if (st != null && !st.dontRender && !st.IsWater && st != aasbMountainTopDef) return st;
                }
            }
            return null;
        }

        private Material AasbBelowGroundMat(int nx, int nz, int fallbackX, int fallbackZ)
        {
            TerrainDef t = AasbSampleSurfaceTerrain(nx, nz) ?? AasbSampleSurfaceTerrain(fallbackX, fallbackZ);
            if (t == null) return null;
            return map.terrainGrid.GetMaterial(t, false, null);
        }

        private Material AasbMeadowTerrainAt(int x, int z, out TerrainDef def)
        {
            def = null;
            if (!snap.InDomain(x, z)) return null;
            if (snap.InMap(x, z))
            {
                IntVec3 c = fr.Cell(x, z);
                TerrainDef t = map.terrainGrid.TerrainAt(c);
                if (!IsAasbMeadowTerrain(t)) return null;
                Building ed = map.edificeGrid[c];
                if (ed != null && ed.def.coversFloor) return null;
                def = t;
                return map.terrainGrid.GetMaterial(t, false, map.terrainGrid.ColorAt(c));
            }
            int i = snap.Index(x, z);
            if ((levelKinds[i] & LevelLayers.KindMask) != LevelLayers.Meadow) return null;
            TerrainDef st = snap.terrainDefs[snap.terrain[i]];
            if (!IsAasbMeadowTerrain(st)) return null;
            def = st;
            return map.terrainGrid.GetMaterial(st, false, null);
        }

        private void PrintAasbMountainCaps(ExteriorChunk c)
        {
            if (aasbCover.Value == null) return;
            EnsureAasbDefs();
            float yRoot = AltitudeLayer.Terrain.AltitudeFor();
            float yCap = AltitudeLayer.Filth.AltitudeFor();

            for (int z = c.minZ; z <= c.maxZ; z++)
            {
                for (int x = c.minX; x <= c.maxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int idx = snap.Index(x, z);
                    byte kind = (byte)(levelKinds[idx] & LevelLayers.KindMask);
                    if (kind == LevelLayers.Rock)
                    {
                        if ((debugSkip & SkipFog) == 0 && Fogged(x, z)) continue;
                        PrintAasbRockRoot(x, z, yRoot);
                    }
                    else if (kind == LevelLayers.Ledge)
                    {
                        PrintAasbLedgeCell(x, z, yRoot, yCap);
                    }
                }
            }
        }

        private void PrintAasbRockRoot(int x, int z, float yRoot)
        {
            bool exposed = false;
            for (int k = 0; k < 8; k++)
            {
                IntVec3 o = GenAdj.AdjacentCells[k];
                if (AasbCellKind(x + o.x, z + o.z) != LevelLayers.Rock) { exposed = true; break; }
            }
            if (!exposed) return;

            for (int k = 0; k < AasbSearch.Length; k++)
            {
                IntVec3 o = AasbSearch[k];
                int nx = x + o.x, nz = z + o.z;
                if (!snap.InDomain(nx, nz)) continue;
                byte nk = AasbCellKind(nx, nz);
                if (nk == LevelLayers.Rock) continue;

                if (nk == LevelLayers.Open)
                {
                    Material gm = AasbBelowGroundMat(nx, nz, x, z);
                    if (gm == null) continue;
                    Material rootMat = AasbRootMat(gm);
                    if (rootMat != null)
                        AddAasbColorQuad(printer.GetSubMesh(rootMat), x, z, x + 1f, z + 1f, yRoot, Shadowed, Shadowed);
                    return;
                }

                if (nk == LevelLayers.Ledge)
                {
                    ThingDef rockDef = AasbHostRockAt(nx, nz);
                    if (BaseGraphic(rockDef) is Graphic_Linked linked && linked.SubGraphic?.MatSingle != null)
                    {
                        WallTile tile = LinkedTile(linked.SubGraphic.MatSingle, 15);
                        Material rootMat = AasbRootMat(tile.material);
                        if (rootMat != null)
                        {
                            LayerSubMesh sm = printer.GetSubMesh(rootMat);
                            AddAasbTexturedQuad(sm, x, z, x + 1f, z + 1f, yRoot, 0f, White, White, tile.uvs);
                            for (int dx = -1; dx <= 1; dx += 2)
                                for (int dz = -1; dz <= 1; dz += 2)
                                {
                                    float cx = x + 0.5f + dx * AasbFillerOffset;
                                    float cz = z + 0.5f + dz * AasbFillerOffset;
                                    AddAasbTexturedQuad(sm, cx - AasbFillerOffset, cz - AasbFillerOffset, cx + AasbFillerOffset, cz + AasbFillerOffset, yRoot + AasbFillerAltBias, 0.01f, White, White, tile.corner);
                                }
                            return;
                        }
                    }
                    TerrainDef natural = AasbHostRockAt(x, z)?.building?.naturalTerrain;
                    Material fallbackMat = natural != null ? AasbRootMat(map.terrainGrid.GetMaterial(natural, false, null)) : null;
                    if (fallbackMat != null)
                    {
                        AddAasbColorQuad(printer.GetSubMesh(fallbackMat), x, z, x + 1f, z + 1f, yRoot, White, White);
                        return;
                    }
                    continue;
                }

                if (nk == LevelLayers.Meadow)
                {
                    Material mm = AasbMeadowTerrainAt(nx, nz, out _);
                    Material rootMat = AasbRootMat(mm);
                    if (rootMat != null)
                    {
                        AddAasbColorQuad(printer.GetSubMesh(rootMat), x, z, x + 1f, z + 1f, yRoot, White, White);
                        return;
                    }
                }
            }
        }

        private void PrintAasbLedgeCell(int x, int z, float yRoot, float yCap)
        {
            bool n = AasbCapLinked(x, z + 1);
            bool e = AasbCapLinked(x + 1, z);
            bool s = AasbCapLinked(x, z - 1);
            bool w = AasbCapLinked(x - 1, z);
            bool nw = AasbCapLinked(x - 1, z + 1);
            bool ne = AasbCapLinked(x + 1, z + 1);
            bool sw = AasbCapLinked(x - 1, z - 1);
            bool se = AasbCapLinked(x + 1, z - 1);

            bool allLinked = n && e && s && w && nw && ne && sw && se;
            int linkMask = (n ? 1 : 0) | (e ? 2 : 0) | (s ? 4 : 0) | (w ? 8 : 0);

            int faceDepth = AasbFaceDepth(x, z);
            Color32 shadeS = AasbFaceShade(faceDepth, northEdge: false);
            Color32 shadeN = AasbFaceShade(faceDepth, northEdge: true);

            ThingDef rockDef = AasbHostRockAt(x, z);
            Graphic graphic = BaseGraphic(rockDef);
            bool hasLinked = graphic is Graphic_Linked gl && gl.SubGraphic?.MatSingle != null;

            if (!allLinked)
            {
                Material gm = null;
                for (int k = 0; k < AasbSearch.Length; k++)
                {
                    IntVec3 o = AasbSearch[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (snap.InDomain(nx, nz) && AasbCellKind(nx, nz) == LevelLayers.Open)
                    {
                        gm = AasbBelowGroundMat(nx, nz, x, z);
                        if (gm != null) break;
                    }
                }
                if (gm == null)
                {
                    TerrainDef fallbackT = rockDef?.building?.naturalTerrain ?? TerrainDefOf.Gravel;
                    if (fallbackT != null) gm = map.terrainGrid.GetMaterial(fallbackT, false, null);
                }
                Material rootMat = AasbRootMat(gm);
                if (rootMat != null)
                    AddAasbColorQuad(printer.GetSubMesh(rootMat), x, z, x + 1f, z + 1f, yRoot, Shadowed, Shadowed);
            }

            if (hasLinked)
            {
                WallTile tile = LinkedTile(((Graphic_Linked)graphic).SubGraphic.MatSingle, linkMask);
                Material capMat = AasbCapMat(tile.material);
                if (capMat != null)
                {
                    LayerSubMesh sm = printer.GetSubMesh(capMat);
                    AddAasbTexturedQuad(sm, x, z, x + 1f, z + 1f, yCap, 0.01f, shadeS, shadeN, tile.uvs);
                    if (sw && s && w) AddAasbCornerFiller(sm, x, z, -1, -1, yCap, shadeS, tile.corner);
                    if (nw && n && w) AddAasbCornerFiller(sm, x, z, -1, 1, yCap, shadeN, tile.corner);
                    if (ne && n && e) AddAasbCornerFiller(sm, x, z, 1, 1, yCap, shadeN, tile.corner);
                    if (se && s && e) AddAasbCornerFiller(sm, x, z, 1, -1, yCap, shadeS, tile.corner);
                }
            }
            else
            {
                TerrainDef rough = rockDef?.building?.naturalTerrain ?? TerrainDefOf.Gravel;
                Material fieldMat = rough != null ? AasbFieldMat(map.terrainGrid.GetMaterial(rough, false, null)) : null;
                if (fieldMat != null)
                {
                    LayerSubMesh fsm = printer.GetSubMesh(fieldMat);
                    if (allLinked)
                    {
                        AddAasbColorQuad(fsm, x, z, x + 1f, z + 1f, yCap, shadeS, shadeN);
                    }
                    else
                    {
                        CoverNineFan(covered, n, s, e, w, sw, nw, ne, se);
                        AddNineVerts(fsm, x, z, yCap);
                        Color32 mid = new Color32((byte)((shadeS.r + shadeN.r) / 2), (byte)((shadeS.g + shadeN.g) / 2), (byte)((shadeS.b + shadeN.b) / 2), 255);
                        Color32[] edgeCols = { shadeS, mid, shadeN, shadeN, shadeN, mid, shadeS, shadeS, mid };
                        for (int k = 0; k < 9; k++)
                            fsm.colors.Add(new Color32(edgeCols[k].r, edgeCols[k].g, edgeCols[k].b, (byte)(covered[k] ? 255 : 0)));
                    }
                }

                if (graphic is Graphic_Random gr && gr.SubGraphicsCount > 0)
                {
                    Graphic sub = gr.SubGraphicAtIndex(RockVariant(rockDef, x, z, gr.SubGraphicsCount));
                    Material capMat = AasbCapMat(sub?.MatSingle);
                    if (capMat != null)
                    {
                        Vector2 sz = sub.drawSize;
                        float hx = Mathf.Max(sz.x, 1f) * 0.5f, hz = Mathf.Max(sz.y, 1f) * 0.5f;
                        float x0 = x + 0.5f - hx, x1 = x + 0.5f + hx;
                        float z0 = z + 0.5f - hz, z1 = z + 0.5f + hz;
                        if (x1 > 0f && x0 < snap.sizeX && z1 > 0f && z0 < snap.sizeZ)
                        {
                            if (z1 > 0f && z < 0) z1 = 0f;
                            if (z0 < snap.sizeZ && z >= snap.sizeZ) z0 = snap.sizeZ;
                            if (x1 > 0f && x < 0) x1 = 0f;
                            if (x0 < snap.sizeX && x >= snap.sizeX) x0 = snap.sizeX;
                        }
                        if (x1 - x0 > 0.001f && z1 - z0 > 0.001f)
                            AddAasbTexturedQuad(printer.GetSubMesh(capMat), x0, z0, x1, z1, yCap + 0.01f, 0.01f, shadeS, shadeN, null);
                    }
                }
            }

            if (allLinked) EmitAasbMeadowFade(x, z, yCap);
        }

        private void EmitAasbMeadowFade(int x, int z, float yCap)
        {
            AasbMeadowTerrainAt(x, z + 1, out aasbMeadowAdj[0]);
            AasbMeadowTerrainAt(x, z - 1, out aasbMeadowAdj[1]);
            AasbMeadowTerrainAt(x + 1, z, out aasbMeadowAdj[2]);
            AasbMeadowTerrainAt(x - 1, z, out aasbMeadowAdj[3]);
            AasbMeadowTerrainAt(x - 1, z - 1, out aasbMeadowAdj[4]);
            AasbMeadowTerrainAt(x - 1, z + 1, out aasbMeadowAdj[5]);
            AasbMeadowTerrainAt(x + 1, z + 1, out aasbMeadowAdj[6]);
            AasbMeadowTerrainAt(x + 1, z - 1, out aasbMeadowAdj[7]);

            bool any = false;
            for (int k = 0; k < 8; k++) if (aasbMeadowAdj[k] != null) { any = true; break; }
            if (!any) return;

            for (int k = 0; k < 8; k++)
            {
                TerrainDef td = aasbMeadowAdj[k];
                if (td == null) continue;
                bool dup = false;
                for (int j = 0; j < k; j++) if (aasbMeadowAdj[j] == td) { dup = true; break; }
                if (dup) continue;

                Material fadeMat = AasbFadeMat(map.terrainGrid.GetMaterial(td, false, null));
                if (fadeMat == null) continue;
                CoverNineFan(covered,
                    aasbMeadowAdj[0] == td, aasbMeadowAdj[1] == td, aasbMeadowAdj[2] == td, aasbMeadowAdj[3] == td,
                    aasbMeadowAdj[4] == td, aasbMeadowAdj[5] == td, aasbMeadowAdj[6] == td, aasbMeadowAdj[7] == td);
                LayerSubMesh sm = printer.GetSubMesh(fadeMat);
                AddNineVerts(sm, x, z, yCap + AasbMeadowFadeAltBias);
                for (int c = 0; c < 9; c++) sm.colors.Add(covered[c] ? White : Clear);
            }
        }

        private void EmitAasbDropShadow(LayerSubMesh sm, int x, int z, float y, bool exteriorOnly)
        {
            bool MassAt(int nx, int nz) => !(exteriorOnly && snap.InMap(nx, nz)) && AasbIsMass(nx, nz);
            bool n = MassAt(x, z + 1);
            bool s = MassAt(x, z - 1);
            bool e = MassAt(x + 1, z);
            bool w = MassAt(x - 1, z);
            bool sw = MassAt(x - 1, z - 1);
            bool nw = MassAt(x - 1, z + 1);
            bool ne = MassAt(x + 1, z + 1);
            bool se = MassAt(x + 1, z - 1);
            if (!(n || s || e || w || sw || nw || ne || se)) return;

            CoverNineFan(covered, n, s, e, w, sw, nw, ne, se);
            AddNineVerts(sm, x, z, y);
            for (int c = 0; c < 9; c++) sm.colors.Add(covered[c] ? Shadowed : Lit);
        }

        private delegate void AasbCover(bool[] covered, bool north, bool south, bool east, bool west, bool southWest, bool northWest, bool northEast, bool southEast);
        private static readonly Lazy<AasbCover> aasbCover = new Lazy<AasbCover>(() =>
        {
            Type t = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABNineFan");
            MethodInfo m = t != null ? AccessTools.Method(t, "Cover") : null;
            return m != null && m.IsStatic ? Delegate.CreateDelegate(typeof(AasbCover), m, false) as AasbCover : null;
        });

        private static void CoverNineFan(bool[] cov, bool n, bool s, bool e, bool w, bool sw, bool nw, bool ne, bool se)
        {
            var cover = aasbCover.Value;
            cover(cov, n, s, e, w, sw, nw, ne, se);
        }

        private void AddAasbCornerFiller(LayerSubMesh sm, int x, int z, int dx, int dz, float yCap, Color32 color, Vector2[] cornerUvs)
        {
            float cx = x + 0.5f + dx * AasbFillerOffset;
            float cz = z + 0.5f + dz * AasbFillerOffset + AasbFillerNorthShift;
            float x0 = cx - AasbFillerOffset, x1 = cx + AasbFillerOffset;
            float z0 = cz - AasbFillerOffset, z1 = cz + AasbFillerOffset;
            if (dz < 0) z0 -= AasbFillerNorthShift;
            if (dz > 0 && z1 > z + 1f && snap.InMap(x + dx, z + dz)) z1 = z + 1f;
            if (z1 - z0 <= 0.001f) return;
            AddAasbTexturedQuad(sm, x0, z0, x1, z1, yCap + AasbFillerAltBias, 0.01f, color, color, cornerUvs);
        }

        private static void AddAasbTexturedQuad(LayerSubMesh sm, float x0, float z0, float x1, float z1, float y, float northSlope, Color32 south, Color32 north, Vector2[] uvs)
        {
            int v = sm.verts.Count;
            sm.verts.Add(new Vector3(x0, y, z0));
            sm.verts.Add(new Vector3(x0, y + northSlope, z1));
            sm.verts.Add(new Vector3(x1, y + northSlope, z1));
            sm.verts.Add(new Vector3(x1, y, z0));
            if (uvs != null)
            {
                for (int k = 0; k < 4; k++) sm.uvs.Add(new Vector3(uvs[k].x, uvs[k].y, 0f));
            }
            else
            {
                sm.uvs.Add(new Vector3(0f, 0f, 0f));
                sm.uvs.Add(new Vector3(0f, 1f, 0f));
                sm.uvs.Add(new Vector3(1f, 1f, 0f));
                sm.uvs.Add(new Vector3(1f, 0f, 0f));
            }
            sm.colors.Add(south); sm.colors.Add(north); sm.colors.Add(north); sm.colors.Add(south);
            sm.tris.Add(v); sm.tris.Add(v + 1); sm.tris.Add(v + 2);
            sm.tris.Add(v); sm.tris.Add(v + 2); sm.tris.Add(v + 3);
        }

        private static void AddAasbColorQuad(LayerSubMesh sm, float x0, float z0, float x1, float z1, float y, Color32 south, Color32 north)
        {
            int v = sm.verts.Count;
            sm.verts.Add(new Vector3(x0, y, z0));
            sm.verts.Add(new Vector3(x0, y, z1));
            sm.verts.Add(new Vector3(x1, y, z1));
            sm.verts.Add(new Vector3(x1, y, z0));
            sm.colors.Add(south); sm.colors.Add(north); sm.colors.Add(north); sm.colors.Add(south);
            sm.tris.Add(v); sm.tris.Add(v + 1); sm.tris.Add(v + 2);
            sm.tris.Add(v); sm.tris.Add(v + 2); sm.tris.Add(v + 3);
        }
    }
}
