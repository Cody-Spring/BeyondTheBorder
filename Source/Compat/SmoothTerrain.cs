using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public sealed class SmoothTerrainCompat
    {
        public const int Radius = 6;
        public const int Subdivisions = 8;

        public delegate bool SmoothCellFn(SectionLayer_Terrain layer, object s, object table, IntVec3 c, int x, int z, int w, float y, double blur, bool rimIris);
        public delegate void VanillaCellFn(SectionLayer_Terrain layer, object s, object table, IntVec3 c, int x, int z, int w, float y, bool smoothedNeighboursOnly);
        public delegate void UpdateFn(object cache, object table, double roundness, double blur, int[] keys, int ox, int oz, int w, int h, int n);

        private Func<bool> shaderActive;
        public Func<float> roundness, blur;
        public Action ensureTable;
        public Func<object> table;
        public Func<bool[]> smoothable, seeThrough;
        public Func<object> newScratch, newCache;
        public Action<object, int> ensure;
        public Func<object, CellTerrain[]> sTerrains;
        public Func<object, int[]> sKeys;
        public Func<object, bool[]> sInBounds, sCoversFloor, sFoundation;
        public Func<object, TerrainDef[]> sSnowDefs;
        public Func<object, object> sShape;
        public Action<object, object> sSetCoverage;
        public Action<object> clearCache;
        public UpdateFn update;
        public Action<object, object, double, double> configure;
        public Func<object, int, int, bool> allowed;
        public SmoothCellFn drawSmooth;
        public VanillaCellFn drawVanilla;
        public Action<SectionLayer_Terrain, CellTerrain, IntVec3, float> drawQuad;

        public bool Meshing => shaderActive();

        public static SmoothTerrainCompat Create()
        {
            Type mod = GenTypes.GetTypeInAnyAssembly("ChaoticEnrico.SmoothTerrain.SmoothTerrainMod");
            Type settingsT = GenTypes.GetTypeInAnyAssembly("ChaoticEnrico.SmoothTerrain.SmoothTerrainSettings");
            Type st = GenTypes.GetTypeInAnyAssembly("ChaoticEnrico.SmoothTerrain.ShaderTerrain");
            Type cov = GenTypes.GetTypeInAnyAssembly("ChaoticEnrico.SmoothTerrain.TerrainCoverage");
            if (mod == null || settingsT == null || st == null || cov == null) return null;
            Type scratch = st.GetNestedType("Scratch", BindingFlags.Public | BindingFlags.NonPublic);
            Type tableT = cov.GetNestedType("Table", BindingFlags.Public | BindingFlags.NonPublic);
            Type cacheT = cov.GetNestedType("SectionCache", BindingFlags.Public | BindingFlags.NonPublic);
            Type shapeT = cov.GetNestedType("Shape", BindingFlags.Public | BindingFlags.NonPublic);
            if (scratch == null || tableT == null || cacheT == null || shapeT == null) return null;

            if (!ConstIs(st, "DependencyRadius", Radius) || !ConstIs(st, "Subdivisions", Subdivisions)) return null;

            var a = new SmoothTerrainCompat();
            FieldInfo settings = AccessTools.Field(mod, "settings");
            PropertyInfo active = AccessTools.Property(mod, "ShaderActive");
            FieldInfo round = AccessTools.Field(settingsT, "shaderRoundness");
            FieldInfo bl = AccessTools.Field(settingsT, "shaderBlur");
            if (settings == null || !settings.IsStatic || settings.FieldType != settingsT || active?.PropertyType != typeof(bool)
                || round?.FieldType != typeof(float) || bl?.FieldType != typeof(float)) return null;
            a.shaderActive = Expression.Lambda<Func<bool>>(Expression.Property(null, active)).Compile();
            a.roundness = SettingFloat(settings, round, 0.75f);
            a.blur = SettingFloat(settings, bl, 1f);

            a.ensureTable = Bind<Action>(AccessTools.Method(st, "EnsureTable", Type.EmptyTypes));
            a.table = StaticGet<object>(st, "table", tableT);
            a.smoothable = StaticGet<bool[]>(st, "smoothable", typeof(bool[]));
            a.seeThrough = StaticGet<bool[]>(st, "seeThrough", typeof(bool[]));
            a.newScratch = New(scratch);
            a.newCache = New(cacheT);
            a.ensure = Bind<Action<object, int>>(AccessTools.Method(scratch, "Ensure", new[] { typeof(int) }));
            a.sTerrains = Get<CellTerrain[]>(scratch, "terrains");
            a.sKeys = Get<int[]>(scratch, "keys");
            a.sInBounds = Get<bool[]>(scratch, "inBounds");
            a.sCoversFloor = Get<bool[]>(scratch, "coversFloor");
            a.sFoundation = Get<bool[]>(scratch, "foundation");
            a.sSnowDefs = Get<TerrainDef[]>(scratch, "snowDefs");
            a.sShape = Get<object>(scratch, "shape", shapeT);
            a.sSetCoverage = Set(scratch, "coverage", cacheT);
            a.clearCache = Bind<Action<object>>(AccessTools.Method(cacheT, "Clear", Type.EmptyTypes));
            a.update = Bind<UpdateFn>(AccessTools.Method(cacheT, "Update", new[] { tableT, typeof(double), typeof(double), typeof(int[]), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int) }));
            a.configure = Bind<Action<object, object, double, double>>(AccessTools.Method(shapeT, "Configure", new[] { tableT, typeof(double), typeof(double) }));
            a.allowed = Bind<Func<object, int, int, bool>>(AccessTools.Method(tableT, "Allowed", new[] { typeof(int), typeof(int) }));
            a.drawSmooth = Bind<SmoothCellFn>(AccessTools.Method(st, "DrawSmoothCell", new[] { typeof(SectionLayer_Terrain), scratch, tableT, typeof(IntVec3), typeof(int), typeof(int), typeof(int), typeof(float), typeof(double), typeof(bool) }));
            a.drawVanilla = Bind<VanillaCellFn>(AccessTools.Method(st, "DrawVanillaCell", new[] { typeof(SectionLayer_Terrain), scratch, tableT, typeof(IntVec3), typeof(int), typeof(int), typeof(int), typeof(float), typeof(bool) }));
            a.drawQuad = Bind<Action<SectionLayer_Terrain, CellTerrain, IntVec3, float>>(AccessTools.Method(st, "DrawQuad", new[] { typeof(SectionLayer_Terrain), typeof(CellTerrain), typeof(IntVec3), typeof(float) }));

            MethodInfo readCells = AccessTools.Method(st, "ReadCells", new[] { scratch, typeof(Section), typeof(bool) });
            MethodInfo redraw = AccessTools.Method(st, "RedrawLoadedMaps", Type.EmptyTypes);

            if (a.ensureTable == null || a.table == null || a.smoothable == null || a.seeThrough == null || a.newScratch == null || a.newCache == null
                || a.ensure == null || a.sTerrains == null || a.sKeys == null || a.sInBounds == null || a.sCoversFloor == null || a.sFoundation == null
                || a.sSnowDefs == null || a.sShape == null || a.sSetCoverage == null || a.clearCache == null || a.update == null || a.configure == null
                || a.allowed == null || a.drawSmooth == null || a.drawVanilla == null || a.drawQuad == null || readCells == null || redraw == null)
                return null;

            var h = Integrations.Hooks("smoothterrain");
            h.Patch(readCells, postfix: new HarmonyMethod(typeof(SmoothTerrainCompat), nameof(ReadCellsPostfix)));
            h.Patch(redraw, postfix: new HarmonyMethod(typeof(SmoothTerrainCompat), nameof(RedrawPostfix)));
            return a;
        }


        public static int ExteriorCell(Snapshot snap, int x, int z, bool[] smoothable, out CellTerrain t, out bool coversFloor, ThingDef[] veilRock = null, Coverage cov = null, CompatHost compat = null)
        {
            int i = snap.Index(x, z);
            coversFloor = (snap.rock[i] != 0 && snap.rockDefs[snap.rock[i] - 1] != null) || (veilRock != null && veilRock[i] != null);
            TerrainDef def = null;
            if (!coversFloor && cov != null && cov.anyFlood)
            {
                TerrainDef fd = cov.FloodDefAtIndex(i);
                if (fd != null && (compat == null || !compat.SuppressTerrain(fd))) def = fd;
            }
            def ??= snap.terrainDefs[snap.terrain[i]];
            t = new CellTerrain(def, snap.pollution[i], 0f, 0f, null);
            return !coversFloor && def.index < smoothable.Length && smoothable[def.index] ? def.index : -1;
        }

        public static int MapCell(Map map, IntVec3 c, bool[] smoothable, bool[] seeThrough, out CellTerrain t, out bool coversFloor, out bool foundation)
        {
            TerrainGrid tg = map.terrainGrid;
            TerrainDef def = tg.TerrainAt(c);
            if (def != null && def.index < seeThrough.Length && seeThrough[def.index]) def = tg.BaseTerrainAt(c);
            t = new CellTerrain(def, c.IsPolluted(map), map.snowGrid.GetDepth(c), c.GetSandDepth(map), tg.ColorAt(c));
            bool smooth = def != null && def.index < smoothable.Length && smoothable[def.index];
            Building ed = c.GetEdifice(map);
            coversFloor = ed != null && ed.def.coversFloor;
            TerrainDef f = tg.FoundationAt(c);
            foundation = f != null && (f.index >= seeThrough.Length || !seeThrough[f.index]);
            return smooth && !coversFloor && !foundation ? def.index : -1;
        }


        private static bool loggedFill;

        public static void ReadCellsPostfix(object s, Section section, bool loadMaterials)
        {
            SmoothTerrainCompat a = Integrations.Smooth;
            if (a == null || section?.map == null) return;
            try { a.FillBeyondFrame(s, section, loadMaterials); }
            catch (Exception e)
            {
                if (loggedFill) return;
                loggedFill = true;
                BtbLog.WarnOnce("Could not join Smooth Terrain's map edge to the landscape; the map edge is smoothed on its own.", e);
            }
        }

        private void FillBeyondFrame(object s, Section section, bool loadMaterials)
        {
            Map map = section.map;
            CellRect r = section.CellRect;
            int ox = r.minX - Radius, oz = r.minZ - Radius, w = r.Width + 2 * Radius, h = r.Height + 2 * Radius;
            if (!LevelBands.Any && ox >= 0 && oz >= 0 && ox + w <= map.Size.x && oz + h <= map.Size.z) return;
            if (!BorderMod.Settings.display) return;
            BorderComponent comp = map.GetComponent<BorderComponent>();
            if (comp == null || !comp.Ready) return;
            Frame fr = comp.frame;
            Snapshot snap = comp.snap;
            if (fr.banded && (r.maxZ < fr.originZ || r.minZ >= fr.originZ + fr.sizeZ)) return;
            int lz0 = oz - fr.originZ;
            if (ox >= 0 && lz0 >= 0 && ox + w <= fr.sizeX && lz0 + h <= fr.sizeZ) return;

            int[] keys = sKeys(s);
            bool[] inBounds = sInBounds(s);
            bool[] smooth = smoothable();
            CellTerrain[] terrains = loadMaterials ? sTerrains(s) : null;
            bool[] covers = loadMaterials ? sCoversFloor(s) : null;
            bool[] found = loadMaterials ? sFoundation(s) : null;
            TerrainDef[] snowDefs = loadMaterials ? null : sSnowDefs(s);
            for (int j = 0; j < h; j++)
            {
                int lz = lz0 + j;
                for (int i = 0; i < w; i++)
                {
                    int lx = ox + i;
                    if (fr.Contains(lx, lz)) continue;
                    int idx = i + j * w;
                    if (!snap.InDomain(lx, lz))
                    {
                        inBounds[idx] = false;
                        keys[idx] = -1;
                        if (snowDefs != null) snowDefs[idx] = null;
                        continue;
                    }
                    keys[idx] = ExteriorCell(snap, lx, lz, smooth, out CellTerrain t, out bool cf, comp.Renderer.VeilRock, comp.Coverage, comp.Renderer.Compat);
                    if (loadMaterials)
                    {
                        inBounds[idx] = true;
                        terrains[idx] = t;
                        covers[idx] = cf;
                        found[idx] = false;
                    }
                    else
                    {
                        inBounds[idx] = false;
                        snowDefs[idx] = t.def;
                    }
                }
            }
        }

        public static void DirtyEdgeSections(Map map, Frame fr)
        {
            if (map?.mapDrawer == null || Integrations.Smooth == null) return;
            ulong flags = (ulong)MapMeshFlagDefOf.Terrain | (ulong)MapMeshFlagDefOf.Snow;
            int d = Radius + 1;
            try
            {
                for (int x = 0; x < fr.sizeX; x++)
                {
                    for (int k = 0; k < d; k++)
                    {
                        Mark(map, fr.Cell(x, Mathf.Min(k, fr.sizeZ - 1)), flags);
                        Mark(map, fr.Cell(x, Mathf.Max(fr.sizeZ - 1 - k, 0)), flags);
                    }
                }
                for (int z = 0; z < fr.sizeZ; z++)
                {
                    for (int k = 0; k < d; k++)
                    {
                        Mark(map, fr.Cell(Mathf.Min(k, fr.sizeX - 1), z), flags);
                        Mark(map, fr.Cell(Mathf.Max(fr.sizeX - 1 - k, 0), z), flags);
                    }
                }
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Could not redraw the map edge for Smooth Terrain.", e);
            }
        }

        private static void Mark(Map map, IntVec3 c, ulong flags)
        {
            if (!c.InBounds(map)) return;
            Section s = map.mapDrawer.SectionAt(c);
            if (s != null) s.dirtyFlags |= flags;
        }

        public static void DirtyEdgeSectionCells(Map map, List<IntVec3> cells)
        {
            if (map?.mapDrawer == null || Integrations.Smooth == null || cells == null || cells.Count == 0) return;
            ulong flags = (ulong)MapMeshFlagDefOf.Terrain;
            try
            {
                for (int i = 0; i < cells.Count; i++)
                    Mark(map, cells[i], flags);
            }
            catch (Exception e)
            {
                BtbLog.WarnOnce("Could not redraw map-edge flood sections for Smooth Terrain.", e);
            }
        }

        public static void RedrawPostfix()
        {
            if (Current.Game == null || Find.Maps == null) return;
            foreach (Map map in Find.Maps)
            {
                BorderComponent comp = map?.GetComponent<BorderComponent>();
                if (comp != null && comp.Ready) comp.Renderer.MarkGroundDirty();
            }
        }


        private static bool ConstIs(Type t, string name, int value)
        {
            FieldInfo f = AccessTools.Field(t, name);
            return f != null && f.IsLiteral && f.FieldType == typeof(int) && (int)f.GetRawConstantValue() == value;
        }

        private static Func<float> SettingFloat(FieldInfo settings, FieldInfo field, float fallback)
        {
            Expression s = Expression.Field(null, settings);
            return Expression.Lambda<Func<float>>(Expression.Condition(Expression.Equal(s, Expression.Constant(null, settings.FieldType)),
                Expression.Constant(fallback), Expression.Field(s, field))).Compile();
        }

        private static Func<T> StaticGet<T>(Type owner, string name, Type expected)
        {
            FieldInfo f = AccessTools.Field(owner, name);
            if (f == null || !f.IsStatic || f.FieldType != expected) return null;
            return Expression.Lambda<Func<T>>(Expression.Convert(Expression.Field(null, f), typeof(T))).Compile();
        }

        private static Func<object, T> Get<T>(Type owner, string name, Type expected = null)
        {
            FieldInfo f = AccessTools.Field(owner, name);
            if (f == null || f.IsStatic || f.FieldType != (expected ?? typeof(T))) return null;
            ParameterExpression o = Expression.Parameter(typeof(object));
            return Expression.Lambda<Func<object, T>>(Expression.Convert(Expression.Field(Expression.Convert(o, owner), f), typeof(T)), o).Compile();
        }

        private static Action<object, object> Set(Type owner, string name, Type expected)
        {
            FieldInfo f = AccessTools.Field(owner, name);
            if (f == null || f.IsStatic || f.IsInitOnly || f.FieldType != expected) return null;
            ParameterExpression o = Expression.Parameter(typeof(object)), v = Expression.Parameter(typeof(object));
            return Expression.Lambda<Action<object, object>>(Expression.Assign(Expression.Field(Expression.Convert(o, owner), f), Expression.Convert(v, expected)), o, v).Compile();
        }

        private static Func<object> New(Type t)
        {
            if (t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) == null) return null;
            return Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(t), typeof(object))).Compile();
        }

        private static T Bind<T>(MethodInfo m) where T : Delegate
        {
            if (m == null) return null;
            MethodInfo inv = typeof(T).GetMethod("Invoke");
            ParameterInfo[] dps = inv.GetParameters();
            ParameterInfo[] mps = m.GetParameters();
            int off = m.IsStatic ? 0 : 1;
            if (dps.Length != mps.Length + off) return null;
            if (inv.ReturnType != m.ReturnType) return null;
            var ps = new ParameterExpression[dps.Length];
            for (int i = 0; i < dps.Length; i++) ps[i] = Expression.Parameter(dps[i].ParameterType);
            Expression inst = null;
            if (!m.IsStatic && (inst = Conv(ps[0], m.DeclaringType)) == null) return null;
            var args = new Expression[mps.Length];
            for (int i = 0; i < mps.Length; i++)
                if ((args[i] = Conv(ps[i + off], mps[i].ParameterType)) == null) return null;
            return Expression.Lambda<T>(Expression.Call(inst, m, args), ps).Compile();
        }

        private static Expression Conv(ParameterExpression p, Type target)
        {
            if (p.Type == target) return p;
            if (p.Type == typeof(object) && !target.IsValueType) return Expression.Convert(p, target);
            return null;
        }
    }

    public sealed class BtbTerrainLayer : SectionLayer_Terrain
    {
        public bool water;
        public CompatHost compat;
        public Func<TerrainDef, int, int, Material> flowMaterial;
        public int flowX, flowZ;

        public BtbTerrainLayer(Section section) : base(section) { relevantChangeTypes = 0; }

        public override bool Visible => false;
        public override void DrawLayer() { }
        public override void RefreshSubMeshBounds() { }

        public override Material GetMaterialFor(CellTerrain cellTerrain)
        {
            if (water) return cellTerrain.def.IsRiver && flowMaterial != null ? flowMaterial(cellTerrain.def, flowX, flowZ) ?? cellTerrain.def.waterDepthMaterial : cellTerrain.def.waterDepthMaterial;
            if (compat != null && compat.SuppressTerrain(cellTerrain.def)) return null;
            return base.GetMaterialFor(cellTerrain);
        }

        public override void Regenerate() { }
    }

    public sealed class SmoothGround
    {
        private readonly SmoothTerrainCompat st;
        private readonly Map map;
        private readonly Frame fr;
        private float shiftZ => fr.banded ? fr.originZ : 0f;
        private readonly Snapshot snap;
        private readonly object scratch, transientCache;

        private (int x, int z, object cache)[] recent;
        private int nextSlot;

        private object SeamCache(int x, int z)
        {
            recent ??= new (int, int, object)[6];
            foreach (var slot in recent)
                if (slot.cache != null && slot.x == x && slot.z == z) return slot.cache;
            object entry = st.newCache();
            recent[nextSlot] = (x, z, entry);
            nextSlot = (nextSlot + 1) % recent.Length;
            return entry;
        }
        private readonly BtbTerrainLayer layer;

        private Dictionary<Material, LayerSubMesh> pool;
        public bool Pooled => recent != null || (pool != null && pool.Count != 0);
        public void ReleasePool()
        {
            recent = null;
            nextSlot = 0;
            PrintLayer.ReleasePool(pool);
            pool = null;
        }

        public SmoothGround(SmoothTerrainCompat st, Map map, Frame fr, Snapshot snap, CompatHost compat, Func<TerrainDef, int, int, Material> flowMaterial = null)
        {
            this.st = st;
            this.map = map;
            this.fr = fr;
            this.snap = snap;
            scratch = st.newScratch();
            transientCache = st.newCache();
            layer = new BtbTerrainLayer(map.mapDrawer.SectionAt(IntVec3.Zero)) { compat = compat, flowMaterial = flowMaterial };
        }

        public const int SeamStrip = SmoothTerrainCompat.Radius;

        public bool InSeamStrip(int x, int z)
        {
            int dx = x < 0 ? -x : x >= fr.sizeX ? x - fr.sizeX + 1 : 0;
            int dz = z < 0 ? -z : z >= fr.sizeZ ? z - fr.sizeZ + 1 : 0;
            return Math.Max(dx, dz) <= SeamStrip;
        }

        public void Print(ExteriorChunk c, List<DrawPart> ground, List<DrawPart> water, int waterLayer, bool printGround, bool printWater,
            int aMinX, int aMinZ, int aMaxX, int aMaxZ, int strip, List<Material> groundUsed, List<Material> waterUsed, ThingDef[] veilRock = null, int groundLayer = -1, bool retainCoverage = false)
        {
            st.ensureTable();
            object tbl = st.table();
            bool[] smooth = st.smoothable(), see = st.seeThrough();
            int R = SmoothTerrainCompat.Radius;
            int ox = aMinX - R, oz = aMinZ - R;
            int w = aMaxX - aMinX + 1 + 2 * R, h = aMaxZ - aMinZ + 1 + 2 * R;
            st.ensure(scratch, w * h);
            CellTerrain[] terrains = st.sTerrains(scratch);
            int[] keys = st.sKeys(scratch);
            bool[] inBounds = st.sInBounds(scratch), covers = st.sCoversFloor(scratch), found = st.sFoundation(scratch);

            bool anyWater = false;
            for (int j = 0; j < h; j++)
            {
                int z = oz + j;
                for (int i = 0; i < w; i++)
                {
                    int x = ox + i, idx = i + j * w;
                    if (snap.InMap(x, z))
                    {
                        keys[idx] = SmoothTerrainCompat.MapCell(map, fr.Cell(x, z), smooth, see, out terrains[idx], out covers[idx], out found[idx]);
                        inBounds[idx] = true;
                        if (printWater && !anyWater && terrains[idx].def != null && terrains[idx].def.waterDepthMaterial != null)
                            anyWater = true;
                    }
                    else if (snap.InDomain(x, z))
                    {
                        keys[idx] = SmoothTerrainCompat.ExteriorCell(snap, x, z, smooth, out terrains[idx], out covers[idx], veilRock);
                        found[idx] = false;
                        inBounds[idx] = true;
                        if (printWater && !anyWater && terrains[idx].def != null && terrains[idx].def.waterDepthMaterial != null)
                            anyWater = true;
                    }
                    else
                    {
                        keys[idx] = -1;
                        inBounds[idx] = false;
                        covers[idx] = false;
                        found[idx] = false;
                    }
                }
            }

            double roundness = st.roundness(), blur = st.blur();
            st.configure(st.sShape(scratch), tbl, roundness, blur);
            object cache = retainCoverage ? SeamCache(ox, oz) : transientCache;
            st.update(cache, tbl, roundness, blur, keys, ox, oz, w, h, SmoothTerrainCompat.Subdivisions);
            st.sSetCoverage(scratch, cache);
            float y = AltitudeLayer.Terrain.AltitudeFor();
            try
            {
                if (printGround)
                {
                    layer.water = false;
                    pool ??= new Dictionary<Material, LayerSubMesh>();
                    PrintLayer.Seed(layer.subMeshes, pool, groundUsed);
                    PrintCells(aMinX, aMinZ, aMaxX, aMaxZ, strip, tbl, keys, terrains, ox, oz, w, y, blur);
                    PrintLayer.Recycle(layer.subMeshes, ground, groundLayer, shiftZ, pool, groundUsed);
                }
                if (printWater && anyWater)
                {
                    layer.water = true;
                    pool ??= new Dictionary<Material, LayerSubMesh>();
                    PrintLayer.Seed(layer.subMeshes, pool, waterUsed);
                    PrintCells(aMinX, aMinZ, aMaxX, aMaxZ, strip, tbl, keys, terrains, ox, oz, w, y, blur);
                    PrintLayer.Recycle(layer.subMeshes, water, waterLayer, shiftZ, pool, waterUsed);
                }
                else if (printWater)
                {
                    waterUsed?.Clear();
                }
            }
            finally
            {
                st.sSetCoverage(scratch, null);
                if (!retainCoverage) st.clearCache(cache);
                foreach (LayerSubMesh sm in layer.subMeshes) UnityEngine.Object.Destroy(sm.mesh);
                layer.subMeshes.Clear();
            }
        }

        private void PrintCells(int aMinX, int aMinZ, int aMaxX, int aMaxZ, int strip, object tbl, int[] keys, CellTerrain[] terrains, int ox, int oz, int w, float y, double blur)
        {
            for (int z = aMinZ; z <= aMaxZ; z++)
            {
                int zi = z - oz;
                for (int x = aMinX; x <= aMaxX; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    if (strip != 0 && InSeamStrip(x, z) != (strip == 1)) continue;
                    int xi = x - ox, idx = xi + zi * w;
                    CellTerrain t = terrains[idx];
                    if (t.def == null || t.def.dontRender) continue;
                    var cell = new IntVec3(x, 0, z);
                    if (layer.water) { layer.flowX = x; layer.flowZ = z; }
                    int key = keys[idx];
                    if (key == -1)
                    {
                        st.drawVanilla(layer, scratch, tbl, cell, xi, zi, w, y, false);
                        continue;
                    }
                    bool flat = true;
                    for (int dz = -3; dz <= 3 && flat; dz++)
                    {
                        for (int dx = -3; dx <= 3; dx++)
                        {
                            int k = keys[xi + dx + (zi + dz) * w];
                            if (k != -1 && k != key && st.allowed(tbl, key, k)) { flat = false; break; }
                        }
                    }
                    if (flat || !st.drawSmooth(layer, scratch, tbl, cell, xi, zi, w, y, blur, false))
                        st.drawQuad(layer, t, cell, y);
                    st.drawVanilla(layer, scratch, tbl, cell, xi, zi, w, y, true);
                }
            }
        }
    }
}
