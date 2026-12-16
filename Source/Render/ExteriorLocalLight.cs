using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Unity.Collections;
using UnityEngine;
using Verse;
using Verse.Glow;

namespace BeyondTheBorder
{
    internal sealed class ExteriorLocalLight : IDisposable
    {
        private static readonly AccessTools.FieldRef<GlowGrid, NativeList<GlowLight>> Lights =
            AccessTools.FieldRefAccess<GlowGrid, NativeList<GlowLight>>("lights");
        private static readonly AccessTools.FieldRef<GlowGrid, NativeBitArray> Blockers =
            AccessTools.FieldRefAccess<GlowGrid, NativeBitArray>("lightBlockers");
        private sealed class GridLights
        {
            public readonly GlowGrid grid;
            public readonly List<ExteriorLocalLight> list = new List<ExteriorLocalLight>();
            public GridLights(GlowGrid grid) { this.grid = grid; }
        }
        private static readonly ConditionalWeakTable<GlowGrid, GridLights> Listeners = new();
        private static GridLights last;

        private static List<ExteriorLocalLight> ListenersOf(GlowGrid grid)
        {
            GridLights l = last;
            if (l != null && l.grid == grid) return l.list;
            if (!Listeners.TryGetValue(grid, out l)) return null;
            last = l;
            return l.list;
        }

        private readonly Map map;
        private readonly Frame frame;
        private readonly Snapshot snapshot;
        private readonly float shiftZ;
        private readonly bool cavernRoofed;
        private readonly float altitude = AltitudeLayer.LightingOverlay.AltitudeFor();
        private readonly Dictionary<IntVec3, Color32> samples = new();
        private readonly Dictionary<IntVec3, Color32> plantSamples = new();
        private readonly List<GlowLight> plantLights = new();
        private readonly List<CellRect> fixedLightSeams = new();
        private readonly int[] perimeter;
        private readonly Color32[] edgeGlow;
        private readonly byte[] edgeBlock;
        private bool plantsDirty = true;
        private CellRect? changedFixedArea;
        private readonly SortedDictionary<int, SortedSet<int>> meshCells = new();
        private readonly HashSet<IntVec3> liveSamples = new();
        private HashSet<IntVec3> liveFans = new(), previousLiveFans = new();
        private readonly HashSet<(int x, int z)> dirtyRegions = new();
        private readonly Dictionary<(int, bool, bool), Flood> floods = new();
        private readonly List<(int, bool, bool)> removed = new();
        private readonly List<Flood> orderedFloods = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> triangles = new();
        private Mesh mesh;
        private readonly List<FanPart> fanParts = new();
        private sealed class FanPart
        {
            public Mesh mesh;
            public int x, z;
        }
        private const int FanChunkSize = 64;
        private int[] cornerIndices;
        private bool dirty = true;
        private bool rlActive;
        private float rlContrast = 1f, rlSat = 1f, rlRoofScale = 1f;

        private sealed class Flood
        {
            public GlowLight source;
            public Color32[] colors;
            public bool dirty = true;
            public bool used;
        }

        public ExteriorLocalLight(Map map, Frame frame, Snapshot snapshot, float shiftZ)
        {
            this.map = map;
            this.frame = frame;
            this.snapshot = snapshot;
            this.shiftZ = shiftZ;
            bool hasOcean = false;
            if (snapshot.Cavern && snapshot.terrainDefs != null)
            {
                for (int i = 0; i < snapshot.terrainDefs.Length; i++)
                {
                    TerrainDef td = snapshot.terrainDefs[i];
                    if (td != null && td.IsWater && (td.waterBodyType == WaterBodyType.Saltwater || td.tags?.Contains("Ocean") == true))
                    {
                        hasOcean = true;
                        break;
                    }
                }
            }
            cavernRoofed = snapshot.Cavern && !hasOcean;
            Listeners.GetValue(map.glowGrid, g => new GridLights(g)).list.Add(this);
            var glowers = new List<CompProperties_Glower>[snapshot.thingDefs.Length];
            for (int i = 0; i < glowers.Length; i++)
            {
                ThingDef def = snapshot.thingDefs[i];
                if (def?.category != ThingCategory.Plant || def.comps == null) continue;
                foreach (CompProperties comp in def.comps)
                    if (comp is CompProperties_Glower glow && glow.glowRadius > 0f && glow.glowRadius <= GlowGrid.MaxLightRadius)
                        (glowers[i] ??= new List<CompProperties_Glower>()).Add(glow);
            }
            foreach (Deco deco in snapshot.decos)
            {
                if (deco.def >= glowers.Length || glowers[deco.def] == null) continue;
                ThingDef def = snapshot.thingDefs[deco.def];
                var pos = new IntVec3(Mathf.FloorToInt(deco.x), 0, Mathf.FloorToInt(deco.z) + frame.originZ);
                foreach (CompProperties_Glower glow in glowers[deco.def])
                    plantLights.Add(new GlowLight(0, pos, glow.glowRadius, glow.glowColor, glow.overlightRadius,
                        glow.overrideIsCavePlant || def.plant.cavePlant, 0));
            }
            if (BorderMod.Settings.lavaGlow) AddTerrainGlow();
            var surface = new CellRect(0, frame.originZ, frame.sizeX, frame.sizeZ);
            foreach (GlowLight light in plantLights)
                if (light.AffectedRect.Overlaps(surface)) fixedLightSeams.Add(light.AffectedRect);
            var indices = new List<int>(2 * (frame.sizeX + frame.sizeZ));
            foreach (IntVec3 cell in surface.EdgeCells) indices.Add(map.cellIndices.CellToIndex(cell));
            perimeter = indices.ToArray();
            edgeGlow = new Color32[perimeter.Length];
            edgeBlock = new byte[perimeter.Length];
        }

        private readonly List<(IntVec3 cell, Color32 color)> terrainSaturated = new();
        public int terrainLights;

        private void AddTerrainGlow()
        {
            TerrainDef[] defs = snapshot.terrainDefs;
            if (defs == null) return;
            bool any = false;
            foreach (TerrainDef t in defs) any |= t != null && t.glowRadius > 0f && t.glowRadius <= GlowGrid.MaxLightRadius;
            if (!any) return;
            int wx = snapshot.widthX, wz = snapshot.widthZ;
            for (int z = -wz; z < snapshot.sizeZ + wz; z++)
                for (int x = -wx; x < snapshot.sizeX + wx; x++)
                {
                    if (snapshot.InMap(x, z)) continue;
                    int i = snapshot.Index(x, z);
                    if (snapshot.rock[i] != 0) continue;
                    TerrainDef t = defs[snapshot.terrain[i]];
                    if (t == null || t.glowRadius <= 0f || t.glowRadius > GlowGrid.MaxLightRadius) continue;
                    int r = Mathf.CeilToInt(t.glowRadius);
                    bool interior = true;
                    for (int dz = -r; dz <= r && interior; dz++)
                        for (int dx = -r; dx <= r; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (!snapshot.IsExterior(nx, nz)) { interior = false; break; }
                            int j = snapshot.Index(nx, nz);
                            if (snapshot.rock[j] != 0 || defs[snapshot.terrain[j]] != t) { interior = false; break; }
                        }
                    if (interior)
                    {
                        ColorInt c = t.glowColor;
                        terrainSaturated.Add((new IntVec3(x, 0, z), new ColorInt(c.r * 8, c.g * 8, c.b * 8, 0).ProjectToColor32()));
                    }
                    else plantLights.Add(new GlowLight(0, new IntVec3(x, 0, z + frame.originZ), t.glowRadius, t.glowColor, 0f, false, 0));
                    terrainLights++;
                }
        }

        [HarmonyPatch(typeof(GlowGrid), nameof(GlowGrid.DirtyCell))]
        private static class DirtyCellPatch
        {
            private static void Postfix(GlowGrid __instance, IntVec3 cell)
            {
                List<ExteriorLocalLight> list = ListenersOf(__instance);
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    ExteriorLocalLight light = list[i];
                    int z = cell.z - light.frame.originZ;
                    if (light.frame.Contains(cell.x, z) &&
                        (cell.x <= 1 || z <= 1 || cell.x >= light.frame.sizeX - 2 || z >= light.frame.sizeZ - 2))
                        light.dirty = true;
                }
            }
        }

        [HarmonyPatch(typeof(GlowGrid), nameof(GlowGrid.LightBlockerAdded))]
        private static class BlockerAddedPatch
        {
            private static void Postfix(GlowGrid __instance, IntVec3 cell) => BlockerChanged(__instance, cell);
        }

        [HarmonyPatch(typeof(GlowGrid), nameof(GlowGrid.LightBlockerRemoved))]
        private static class BlockerRemovedPatch
        {
            private static void Postfix(GlowGrid __instance, IntVec3 cell) => BlockerChanged(__instance, cell);
        }

        private static void BlockerChanged(GlowGrid grid, IntVec3 cell)
        {
            List<ExteriorLocalLight> list = ListenersOf(grid);
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                ExteriorLocalLight light = list[i];
                if (!light.frame.Contains(cell.x, cell.z - light.frame.originZ)) continue;
                int localZ = cell.z - light.frame.originZ;
                int edgeDistance = Math.Min(Math.Min(cell.x, light.frame.sizeX - 1 - cell.x),
                    Math.Min(localZ, light.frame.sizeZ - 1 - localZ));
                if (edgeDistance < GlowGrid.MaxLightRadius)
                    foreach (var rect in light.fixedLightSeams)
                        if (rect.Contains(cell))
                        {
                            var local = rect.MovedBy(new IntVec3(0, 0, -light.frame.originZ));
                            if (light.changedFixedArea is CellRect previous)
                                local = CellRect.FromLimits(Math.Min(local.minX, previous.minX), Math.Min(local.minZ, previous.minZ),
                                    Math.Max(local.maxX, previous.maxX), Math.Max(local.maxZ, previous.maxZ));
                            light.changedFixedArea = local;
                            light.dirty = true;
                        }
                foreach (var flood in light.floods.Values)
                {
                    if (!flood.source.AffectedRect.Contains(cell)) continue;
                    flood.dirty = true;
                    light.dirty = true;
                }
            }
        }

        public Mesh Prepare()
        {
            bool rlChanged = false;
            RaycastLightingBinding rl = Integrations.RaycastLighting;
            if (rl != null)
            {
                rl.GetLook(out bool active, out float c, out float sat, out float roofScale);
                if (active != rlActive || Mathf.Abs(c - rlContrast) > 0.002f ||
                    Mathf.Abs(sat - rlSat) > 0.002f || Mathf.Abs(roofScale - rlRoofScale) > 0.01f)
                {
                    rlActive = active; rlContrast = c; rlSat = sat; rlRoofScale = roofScale;
                    rlChanged = true;
                }
            }
            if (!dirty)
            {
                if (rlChanged && fanParts.Count > 0)
                    for (int i = 0; i < fanParts.Count; i++) BuildFanRegion(fanParts[i].x, fanParts[i].z);
                return mesh;
            }
            dirty = false;
            bool fixedChanged = plantsDirty;
            bool changed = fixedChanged || changedFixedArea.HasValue;
            dirtyRegions.Clear();
            foreach (var flood in floods.Values) flood.used = false;
            int activeCount = 0;
            var lights = Lights(map.glowGrid);
            for (int i = 0; i < lights.Length; i++)
            {
                GlowLight source = lights[i];
                int x = source.position.x, z = source.position.z - frame.originZ;
                if (!frame.Contains(x, z)) continue;
                int boundary = Math.Min(Math.Min(x, frame.sizeX - 1 - x), Math.Min(z, frame.sizeZ - 1 - z));
                if (boundary + 1 > source.glowRadius || source.glowRadius > GlowGrid.MaxLightRadius) continue;
                var key = (source.id, source.isTerrain, source.isCustom);
                if (!floods.TryGetValue(key, out var flood)) floods.Add(key, flood = new Flood());
                if (flood.dirty || flood.source.position != source.position || flood.source.glowRadius != source.glowRadius ||
                    flood.source.glowColor != source.glowColor || flood.source.overlightRadius != source.overlightRadius ||
                    flood.source.isCavePlant != source.isCavePlant)
                {
                    changed = true;
                    if (flood.colors != null) MarkFlood(flood.source);
                    MarkFlood(source);
                    Fill(flood, source);
                    flood.dirty = false;
                }
                flood.source = source;
                flood.used = true;
                if (activeCount == orderedFloods.Count) orderedFloods.Add(flood);
                else if (orderedFloods[activeCount] != flood)
                {
                    MarkFlood(orderedFloods[activeCount].source);
                    MarkFlood(source);
                    orderedFloods[activeCount] = flood;
                    changed = true;
                }
                activeCount++;
            }
            if (activeCount < orderedFloods.Count) orderedFloods.RemoveRange(activeCount, orderedFloods.Count - activeCount);
            removed.Clear();
            foreach (var pair in floods)
                if (!pair.Value.used) removed.Add(pair.Key);
            foreach (var key in removed)
            {
                MarkFlood(floods[key].source);
                floods.Remove(key);
            }
            changed |= removed.Count != 0;
            if (plantLights.Count != 0 || terrainSaturated.Count != 0 || floods.Count != 0)
                changed |= ReadEdgeLight();
            if (rlChanged && fanParts.Count > 0)
            {
                for (int i = 0; i < fanParts.Count; i++) dirtyRegions.Add((fanParts[i].x, fanParts[i].z));
                changed = true;
            }
            if (!changed) return mesh;

            if (fixedChanged)
            {
                samples.Clear();
                meshCells.Clear();
                liveFans.Clear();
                RefreshFixedSamples(null);
                plantSamples.Clear();
                foreach (var pair in samples)
                {
                    plantSamples.Add(pair.Key, pair.Value);
                    AddAdjacentCells(pair.Key.x, pair.Key.z, false);
                }
                plantsDirty = false;
            }
            else
            {
                foreach (IntVec3 cell in liveSamples)
                {
                    if (plantSamples.TryGetValue(cell, out Color32 color)) samples[cell] = color;
                    else samples.Remove(cell);
                }
                foreach (IntVec3 cell in liveFans)
                {
                    var row = meshCells[cell.z];
                    row.Remove(cell.x);
                    if (row.Count == 0) meshCells.Remove(cell.z);
                }
            }
            bool fixedTopologyChanged = false;
            if (!fixedChanged && changedFixedArea is CellRect area)
                fixedTopologyChanged = RefreshFixedArea(area);
            changedFixedArea = null;
            (previousLiveFans, liveFans) = (liveFans, previousLiveFans);
            liveFans.Clear();
            liveSamples.Clear();
            foreach (Flood flood in orderedFloods) Accumulate(flood.source, flood.colors, true);
            if (floods.Count == 0 && plantSamples.Count == 0)
            {
                ReleaseMesh();
                return null;
            }

            foreach (IntVec3 cell in liveSamples) AddAdjacentCells(cell.x, cell.z, true);
            foreach (var flood in floods.Values)
            {
                var rect = flood.source.AffectedRect;
                int x0 = Math.Max(0, rect.minX - 1), x1 = Math.Min(frame.sizeX - 1, rect.maxX + 1);
                int z0 = Math.Max(0, rect.minZ - frame.originZ - 1), z1 = Math.Min(frame.sizeZ - 1, rect.maxZ - frame.originZ + 1);
                AddSeam(x0, x1, z0, z1);
            }
            if (meshCells.Count == 0)
            {
                ReleaseMesh();
                return null;
            }
            if (fixedChanged || fixedTopologyChanged || mesh == null || !previousLiveFans.SetEquals(liveFans)) BuildAmbientMesh();
            if (fixedChanged)
            {
                ReleaseFans();
                foreach (var row in meshCells)
                    foreach (int x in row.Value) dirtyRegions.Add(Region(x, row.Key));
            }
            foreach (var region in dirtyRegions) BuildFanRegion(region.x, region.z);
            return mesh;
        }

        private void RefreshFixedSamples(CellRect? area)
        {
            var scratch = new Flood();
            var kernels = new Dictionary<(float, float, ColorInt, bool, ulong), Color32[]>();
            CellRect? physical = area?.MovedBy(new IntVec3(0, 0, frame.originZ));
            foreach (GlowLight source in plantLights)
            {
                if (physical.HasValue && !physical.Value.Overlaps(source.AffectedRect)) continue;
                if (source.diameter <= 8)
                {
                    ulong mask = BlockerMask(source);
                    var key = (source.glowRadius, source.overlightRadius, source.glowColor, source.isCavePlant, mask);
                    if (!kernels.TryGetValue(key, out var colors))
                    {
                        Fill(scratch, source);
                        colors = scratch.colors;
                        if (kernels.Count < 256) kernels.Add(key, (Color32[])colors.Clone());
                    }
                    Accumulate(source, colors, area: area);
                }
                else
                {
                    Fill(scratch, source);
                    Accumulate(source, scratch.colors, area: area);
                }
            }
            foreach (var (cell, color) in terrainSaturated)
                if (!area.HasValue || area.Value.Contains(cell)) samples[cell] = color;
        }

        private bool RefreshFixedArea(CellRect area)
        {
            foreach (IntVec3 cell in area) samples.Remove(cell);
            RefreshFixedSamples(area);
            foreach (IntVec3 cell in area)
            {
                if (samples.TryGetValue(cell, out var color)) plantSamples[cell] = color;
                else plantSamples.Remove(cell);
            }

            bool topologyChanged = false;
            foreach (IntVec3 cell in area.ExpandedBy(1))
            {
                if (frame.Contains(cell.x, cell.z)) continue;
                dirtyRegions.Add(Region(cell.x, cell.z));
                bool needed = false;
                for (int dz = -1; dz <= 1 && !needed; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (plantSamples.ContainsKey(new IntVec3(cell.x + dx, 0, cell.z + dz))) { needed = true; break; }
                meshCells.TryGetValue(cell.z, out var row);
                if (needed)
                {
                    if (row == null) meshCells.Add(cell.z, row = new SortedSet<int>());
                    topologyChanged |= row.Add(cell.x);
                }
                else if (row != null && row.Remove(cell.x))
                {
                    if (row.Count == 0) meshCells.Remove(cell.z);
                    topologyChanged = true;
                }
            }
            return topologyChanged;
        }

        private bool ReadEdgeLight()
        {
            bool changed = false;
            for (int i = 0; i < perimeter.Length; i++)
            {
                int idx = perimeter[i];
                Color32 color = map.glowGrid.VisualGlowAt(idx);
                Building edifice = map.edificeGrid.InnerArray[idx];
                byte flags = (byte)(edifice != null && edifice.def.blockLight ? 1 : 0);
                RoofDef roof = map.roofGrid.RoofAt(idx);
                if (roof != null && (roof.isThickRoof || edifice == null || !edifice.def.holdsRoof ||
                    edifice.def.altitudeLayer == AltitudeLayer.DoorMoveable)) flags |= 2;
                if (color.Equals(edgeGlow[i]) && flags == edgeBlock[i]) continue;
                IntVec3 cell = map.cellIndices.IndexToCell(idx);
                int z = cell.z - frame.originZ;
                MarkNear(cell.x, z);
                if (!frame.banded && cell.x == 0) MarkNear(frame.sizeX, z - 1);
                edgeGlow[i] = color;
                edgeBlock[i] = flags;
                changed = true;
            }
            return changed;
        }

        private static (int x, int z) Region(int x, int z) =>
            (Mathf.FloorToInt(x / (float)FanChunkSize), Mathf.FloorToInt(z / (float)FanChunkSize));

        private void MarkNear(int x, int z)
        {
            var min = Region(x - 2, z - 2);
            var max = Region(x + 2, z + 2);
            for (int rz = min.z; rz <= max.z; rz++)
                for (int rx = min.x; rx <= max.x; rx++) dirtyRegions.Add((rx, rz));
        }

        private void MarkFlood(GlowLight source)
        {
            var rect = source.AffectedRect;
            var min = Region(rect.minX - 2, rect.minZ - frame.originZ - 2);
            var max = Region(rect.maxX + 2, rect.maxZ - frame.originZ + 2);
            for (int z = min.z; z <= max.z; z++)
                for (int x = min.x; x <= max.x; x++) dirtyRegions.Add((x, z));
        }

        private ulong BlockerMask(GlowLight source)
        {
            var blockers = Blockers(map.glowGrid);
            int x0 = source.position.x - source.radius, z0 = source.position.z - frame.originZ - source.radius;
            ulong mask = 0;
            for (int dz = 0; dz < source.diameter; dz++)
                for (int dx = 0; dx < source.diameter; dx++)
                {
                    int x = x0 + dx, z = z0 + dz;
                    bool blocked = frame.Contains(x, z) ? blockers.IsSet(frame.Index(map, x, z)) : ExteriorRock(x, z);
                    if (blocked) mask |= 1UL << (dz * source.diameter + dx);
                }
            return mask;
        }

        private void Fill(Flood flood, GlowLight source)
        {
            int r = source.radius, width = source.diameter;
            int offsetX = source.position.x - r, offsetZ = source.position.z - r;
            int count = source.diameter * source.diameter;
            if (flood.colors == null || flood.colors.Length != count) flood.colors = new Color32[count];
            using var lights = new NativeList<GlowLight>(1, Allocator.Temp);
            using var areas = new NativeList<LocalGlowArea>(1, Allocator.Temp);
            using var states = new NativeArray<GlowUniqueState>(1, Allocator.Temp);
            using var blocked = new NativeBitArray(width * width, Allocator.Temp);
            var area = LocalGlowArea.AllocateNew();
            var state = GlowUniqueState.AllocateNew();
            try
            {
                var realBlockers = Blockers(map.glowGrid);
                for (int dz = 0; dz < width; dz++)
                    for (int dx = 0; dx < width; dx++)
                    {
                        int x = offsetX + dx, physicalZ = offsetZ + dz, z = physicalZ - frame.originZ;
                        bool opaque = frame.Contains(x, z)
                            ? realBlockers.IsSet(map.cellIndices.CellToIndex(x, physicalZ))
                            : ExteriorRock(x, z);
                        if (opaque) blocked.Set(dz * width + dx, true);
                    }
                lights.Add(new GlowLight(source.id, new IntVec3(r, 0, r), source.glowRadius,
                    source.glowColor, source.overlightRadius, source.isCavePlant, 0));
                areas.Add(area);
                var stateBuffer = states;
                stateBuffer[0] = state;
                var job = new ComputeGlowGridsJob
                {
                    lights = lights, glowPool = areas, statePool = states, lightBlockers = blocked,
                    indices = new CellIndices(width, width), mapSize = new IntVec3(width, 1, width)
                };
                job.Execute(0);
                for (int i = 0; i < count; i++) flood.colors[i] = area.colors[i];
            }
            finally
            {
                state.Dispose();
                area.Dispose();
            }
        }

        private bool ExteriorRock(int x, int z) => snapshot.InDomain(x, z) && snapshot.rock[snapshot.Index(x, z)] != 0;

        private void Accumulate(GlowLight source, Color32[] contributions, bool live = false, CellRect? area = null)
        {
            for (int i = 0; i < source.diameter * source.diameter; i++)
            {
                Color32 color = contributions[i];
                if ((color.r | color.g | color.b) == 0) continue;
                IntVec3 cell = source.position + source.IndexToLocalDelta(i);
                cell.z -= frame.originZ;
                if (frame.Contains(cell.x, cell.z) || (area.HasValue && !area.Value.Contains(cell))) continue;
                if (snapshot.InDomain(cell.x, cell.z) &&
                    snapshot.TerrainAt
(cell.x, cell.z)?.exposesToVacuum == true) continue;
                if (live) liveSamples.Add(cell);
                samples.TryGetValue(cell, out var old);
                ColorInt sum = new ColorInt(old.r + color.r, old.g + color.g, old.b + color.b,
                    color.a < source.overlightRadius ? 1 : old.a);
                samples[cell] = sum.ProjectToColor32();
            }
        }

        private void AddSeam(int x0, int x1, int z0, int z1)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (z0 == 0) AddSeamSample(x, 0);
                if (z1 == frame.sizeZ - 1) AddSeamSample(x, z1);
            }
            for (int z = z0; z <= z1; z++)
            {
                if (x0 == 0) AddSeamSample(0, z);
                if (x1 == frame.sizeX - 1) AddSeamSample(x1, z);
            }
        }

        private void AddSeamSample(int x, int z)
        {
            Color32 color = map.glowGrid.VisualGlowAt(frame.Index(map, x, z));
            if ((color.r | color.g | color.b) != 0) AddAdjacentCells(x, z, true);
        }

        private void AddAdjacentCells(int x, int z, bool live)
        {
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = x + dx, cz = z + dz;
                    if (frame.Contains(cx, cz)) continue;
                    if (!meshCells.TryGetValue(cz, out var row)) meshCells.Add(cz, row = new SortedSet<int>());
                    if (row.Add(cx) && live) liveFans.Add(new IntVec3(cx, 0, cz));
                }
        }

        private static readonly AccessTools.FieldRef<SectionLayer_LightingOverlay, CellRect> OverlayRect =
            AccessTools.FieldRefAccess<SectionLayer_LightingOverlay, CellRect>("sectRect");
        private static readonly AccessTools.FieldRef<SectionLayer_LightingOverlay, Section> OverlaySection =
            AccessTools.FieldRefAccess<SectionLayer_LightingOverlay, Section>("section");
        private static readonly AccessTools.FieldRef<SectionLayer_LightingOverlay, int> OverlayCenter =
            AccessTools.FieldRefAccess<SectionLayer_LightingOverlay, int>("firstCenterInd");

        internal static void FixEastEdge(SectionLayer_LightingOverlay layer)
        {
            Map map = OverlaySection(layer).map;
            List<ExteriorLocalLight> list = ListenersOf(map.glowGrid);
            if (list == null || list.Count == 0 || list[0].frame.banded) return;
            CellRect rect = OverlayRect(layer);
            int sx = map.Size.x, sz = map.Size.z;
            if (rect.maxX != sx - 1) return;
            LayerSubMesh sub = layer.GetSubMesh(MatBases.LightOverlay);
            Color32[] colors = sub.mesh.colors32;
            int width = rect.Width, first = OverlayCenter(layer);
            if (colors == null || colors.Length < first) return;
            Building[] edifices = map.edificeGrid.InnerArray;
            (Color32 glow, int weight, bool shade) Read(int row)
            {
                if ((uint)row >= (uint)sz) return default;
                int cell = sx * (row + 1) - 1;
                var def = edifices[cell]?.def;
                var roof = map.roofGrid.RoofAt(cell);
                bool exposed = roof == null || (!roof.isThickRoof && def?.holdsRoof == true &&
                    def.altitudeLayer != AltitudeLayer.DoorMoveable);
                if (def?.blockLight == true) return (default, 0, !exposed);
                return (map.glowGrid.VisualGlowAt(cell), 1, !exposed);
            }

            var previous = Read(rect.minZ - 1);
            int dest = width;
            for (int row = rect.minZ; row <= rect.maxZ + 1; ++row)
            {
                var next = Read(row);
                Color32 value = previous.weight == 0 ? next.glow : previous.glow;
                if (previous.weight + next.weight == 2)
                {
                    ColorInt pair = default;
                    pair += previous.glow;
                    pair += next.glow;
                    value = (pair / 2).ProjectToColor32();
                }
                if (previous.shade || next.shade) value.a = Math.Max((byte)100, value.a);
                colors[dest] = value;
                dest += width + 1;
                previous = next;
            }
            for (int z = rect.minZ; z <= rect.maxZ; z++)
            {
                int bl = (z - rect.minZ) * (width + 1) + width - 1;
                ColorInt sum = default;
                sum += colors[bl];
                sum += colors[bl + 1];
                sum += colors[bl + width + 1];
                sum += colors[bl + width + 2];
                var c = new Color32((byte)(sum.r / 4), (byte)(sum.g / 4), (byte)(sum.b / 4), (byte)(sum.a / 4));
                int cell = z * sx + sx - 1;
                if (c.a < 100 && map.roofGrid.Roofed(cell))
                {
                    Building edifice = edifices[cell];
                    if (edifice == null || !edifice.def.holdsRoof) c.a = 100;
                }
                colors[first + (z - rect.minZ) * width + width - 1] = c;
            }
            sub.mesh.colors32 = colors;
        }

        private Color32 Corner(int x, int z)
        {
            bool seam = x >= 0 && x <= frame.sizeX && z >= 0 && z <= frame.sizeZ &&
                        (x == 0 || x == frame.sizeX || z == 0 || z == frame.sizeZ);
            ColorInt sum = default;
            int count = 0;
            bool roofed = false;
            for (int dz = -1; dz <= 0; dz++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    int cx = x + dx, cz = z + dz;
                    if (seam && !frame.banded && x != frame.sizeX)
                    {
                        int basis = z * frame.sizeX + x;
                        int index = basis + dz * frame.sizeX + dx;
                        if (!map.cellIndices.Contains(index) || index / frame.sizeX != basis / frame.sizeX + dz) continue;
                        cx = index % frame.sizeX;
                        cz = index / frame.sizeX;
                    }
                    if (frame.Contains(cx, cz))
                    {
                        int index = frame.Index(map, cx, cz);
                        Building edifice = map.edificeGrid.InnerArray[index];
                        RoofDef roof = map.roofGrid.RoofAt(index);
                        roofed |= roof != null && (roof.isThickRoof || edifice == null || !edifice.def.holdsRoof ||
                                                   edifice.def.altitudeLayer == AltitudeLayer.DoorMoveable);
                        if (edifice != null && edifice.def.blockLight) continue;
                        sum += map.glowGrid.VisualGlowAt(index);
                    }
                    else
                    {
                        if (cavernRoofed) roofed = true;
                        if (seam || ExteriorRock(cx, cz)) continue;
                        samples.TryGetValue(new IntVec3(cx, 0, cz), out var color);
                        sum += color;
                    }
                    count++;
                }
            Color32 result = count == 0 ? default : (sum / count).ProjectToColor32();
            if (roofed && result.a < 100) result.a = 100;
            if (rlActive) Integrations.RaycastLighting.GradeCorner(ref result, roofed, rlContrast, rlSat, rlRoofScale);
            return result;
        }

        private void BuildAmbientMesh()
        {
            const int far = 500;
            vertices.Clear();
            colors.Clear();
            triangles.Clear();
            int z = -far;
            foreach (var pair in meshCells)
            {
                int row = pair.Key;
                AmbientRows(z, row);
                int x = -far;
                foreach (int cell in pair.Value)
                {
                    AmbientRow(x, cell, row);
                    x = cell + 1;
                }
                AmbientRow(x, frame.sizeX + far, row);
                z = row + 1;
            }
            AmbientRows(z, frame.sizeZ + far);
            mesh ??= new Mesh { name = "BTB exterior lighting", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetIndices(triangles, MeshTopology.Triangles, 0);

        }

        private void BuildFanRegion(int rx, int rz)
        {
            int x0 = rx * FanChunkSize, z0 = rz * FanChunkSize;
            vertices.Clear(); colors.Clear(); triangles.Clear();
            cornerIndices ??= new int[(FanChunkSize + 1) * (FanChunkSize + 1)];
            Array.Fill(cornerIndices, -1);
            for (int z = z0; z < z0 + FanChunkSize; z++)
            {
                if (!meshCells.TryGetValue(z, out var row)) continue;
                foreach (int x in row.GetViewBetween(x0, x0 + FanChunkSize - 1))
                    AddFan(x, z, x0, z0);
            }
            FanPart part = null;
            for (int i = 0; i < fanParts.Count; i++)
                if (fanParts[i].x == rx && fanParts[i].z == rz) { part = fanParts[i]; break; }
            if (vertices.Count == 0)
            {
                if (part != null) { UnityEngine.Object.Destroy(part.mesh); fanParts.Remove(part); }
                return;
            }
            if (part == null)
            {
                part = new FanPart { x = rx, z = rz, mesh = new Mesh { name = "BTB exterior light region",
                    indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 } };
                fanParts.Add(part);
            }
            else part.mesh.Clear();
            part.mesh.SetVertices(vertices);
            part.mesh.SetColors(colors);
            part.mesh.SetIndices(triangles, MeshTopology.Triangles, 0);
        }

        public int DrawFans(float minX, float minZ, float maxX, float maxZ, Matrix4x4 matrix, Material material, int layer)
        {
            int draws = 0;
            foreach (var part in fanParts)
            {
                float x = part.x * FanChunkSize, z = part.z * FanChunkSize;
                if (x + FanChunkSize < minX || x > maxX || z + FanChunkSize < minZ || z > maxZ) continue;
                Graphics.DrawMesh(part.mesh, matrix, material, layer);
                draws++;
            }
            return draws;
        }

        private void AmbientRows(int from, int to)
        {
            const int far = 500;
            Quad(-far, from, frame.sizeX + far, Math.Min(0, to));
            Quad(-far, Math.Max(0, from), 0, Math.Min(frame.sizeZ, to));
            Quad(frame.sizeX, Math.Max(0, from), frame.sizeX + far, Math.Min(frame.sizeZ, to));
            Quad(-far, Math.Max(frame.sizeZ, from), frame.sizeX + far, to);
        }

        private void AmbientRow(int from, int to, int z)
        {
            if ((uint)z >= (uint)frame.sizeZ) Quad(from, z, to, z + 1);
            else
            {
                Quad(from, z, Math.Min(0, to), z + 1);
                Quad(Math.Max(frame.sizeX, from), z, to, z + 1);
            }
        }

        private Color32 AmbientFill()
        {
            if (!cavernRoofed) return default;
            var c = new Color32(0, 0, 0, 100);
            if (rlActive) Integrations.RaycastLighting.GradeCorner(ref c, true, rlContrast, rlSat, rlRoofScale);
            return c;
        }

        private void Quad(int x0, int z0, int x1, int z1)
        {
            if (x0 >= x1 || z0 >= z1) return;
            Color32 fill = AmbientFill();
            int n = vertices.Count;
            Vertex(x0, z0, fill);
            Vertex(x0, z1, fill);
            Vertex(x1, z1, fill);
            Vertex(x1, z0, fill);
            Triangle(n, n + 1, n + 2);
            Triangle(n, n + 2, n + 3);
        }

        private int FanCorner(int x, int z, int originX, int originZ)
        {
            ref int index = ref cornerIndices[(z - originZ) * (FanChunkSize + 1) + x - originX];
            if (index >= 0) return index;
            index = vertices.Count;
            Vertex(x, z, Corner(x, z));
            return index;
        }

        private void AddFan(int x, int z, int originX, int originZ)
        {
            int bl = FanCorner(x, z, originX, originZ), tl = FanCorner(x, z + 1, originX, originZ);
            int tr = FanCorner(x + 1, z + 1, originX, originZ), br = FanCorner(x + 1, z, originX, originZ);
            ColorInt sum = default;
            sum += colors[bl]; sum += colors[tl]; sum += colors[tr]; sum += colors[br];
            int center = vertices.Count;
            Vertex(x + 0.5f, z + 0.5f, (sum / 4).ProjectToColor32());
            Triangle(bl, center, br);
            Triangle(bl, tl, center);
            Triangle(tl, tr, center);
            Triangle(tr, br, center);
        }

        private void Vertex(float x, float z, Color32 color)
        {
            vertices.Add(new Vector3(x, altitude, z + shiftZ));
            colors.Add(color);
        }

        private void Triangle(int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        private void ReleaseFans()
        {
            foreach (var part in fanParts) UnityEngine.Object.Destroy(part.mesh);
            fanParts.Clear();
        }

        private void ReleaseMesh()
        {
            ReleaseFans();
            if (mesh == null) return;
            UnityEngine.Object.Destroy(mesh);
            mesh = null;
        }

        public void Dispose()
        {
            if (Listeners.TryGetValue(map.glowGrid, out GridLights gl)) gl.list.Remove(this);
            if (last != null && last.list.Count == 0) last = null;
            ReleaseMesh();
        }
    }
}
