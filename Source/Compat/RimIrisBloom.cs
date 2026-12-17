using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal sealed class RimIrisBloom
    {
        private readonly Func<Map, bool> enabled;
        private readonly Func<float> sunlight;
        private readonly Action<Map, CellRect> bake, geometry;
        private readonly Action<Map> release;
        private readonly Action<int, int, int, int> addBand;
        private readonly AccessTools.FieldRef<MethodInfo> roofSupply;
        private readonly MethodInfo roofs = AccessTools.Method(typeof(RimIrisBloom), nameof(ReadRoofs));
        private readonly AccessTools.FieldRef<MethodInfo> supply;
        private readonly AccessTools.FieldRef<Material> material;
        private readonly AccessTools.FieldRef<Map> fieldMap;
        private readonly AccessTools.FieldRef<bool> registered;
        private readonly List<Mesh> meshes;
        private readonly MethodInfo source = AccessTools.Method(typeof(RimIrisBloom), nameof(ReadTerrain));
        private Snapshot owner;
        private bool failed;
        [ThreadStatic] private static Snapshot input;

        internal static RimIrisBloom Create() => new RimIrisBloom();

        private RimIrisBloom()
        {
            Type ring = AccessTools.TypeByName("RimIris.RingGroundGlowField") ?? throw new TypeLoadException("RingGroundGlowField");
            AccessTools.FieldRef<T> Field<T>(string name)
            {
                FieldInfo field = AccessTools.Field(ring, name);
                if (field == null || !field.IsStatic || field.FieldType != typeof(T)) throw new MissingFieldException(ring.FullName, name);
                return AccessTools.StaticFieldRefAccess<T>(field);
            }
            enabled = AccessTools.Method("RimIris.GroundGlowBaker:IsOn").CreateDelegate<Func<Map, bool>>();
            sunlight = AccessTools.Method("RimIris.SunData:GroundGlowGate").CreateDelegate<Func<float>>();
            bake = AccessTools.Method(ring, "EnsureBaked").CreateDelegate<Action<Map, CellRect>>();
            geometry = AccessTools.Method(ring, "EnsureStrips").CreateDelegate<Action<Map, CellRect>>();
            release = AccessTools.Method(ring, "MapRemoved").CreateDelegate<Action<Map>>();
            addBand = AccessTools.Method(ring, "AddBand").CreateDelegate<Action<int, int, int, int>>();
            roofSupply = Field<MethodInfo>("mCopy");
            registered = Field<bool>("registered");
            supply = Field<MethodInfo>("mCopyTerrain");
            fieldMap = Field<Map>("fieldMap");
            material = Field<Material>("drawMat");
            meshes = Field<List<Mesh>>("stripMeshes")();
        }

        private static void ReadTerrain(Map map, string channel, CellRect area, TerrainDef[] destination)
        {
            Snapshot s = input;
            if (s == null || channel != "terrain.top" || area.Width != s.DomainW || area.Height != s.DomainH ||
                area.minX != -s.widthX || area.minZ != BakeOffset(map, s) - s.widthZ || destination.Length != s.terrain.Length)
                throw new InvalidOperationException("Unexpected RimIris terrain request");
            for (int i = 0; i < destination.Length; i++)
                destination[i] = s.terrainDefs[s.terrain[i]];
            if (map.Size.z != s.sizeZ)
                for (int z = 0; z < s.sizeZ; z++)
                    for (int x = 0; x < s.sizeX; x++)
                        destination[s.Index(x, z)] = map.terrainGrid.TerrainAt(new IntVec3(x, 0, z + s.originZ));
        }

        private static int BakeOffset(Map map, Snapshot s) => map.Size.z == s.sizeZ ? 0 : map.Size.z + s.widthZ;

        private static void ReadRoofs(Map map, string channel, CellRect area, float[] destination)
        {
            Snapshot s = input;
            if (s == null || channel != "surface.roof" || destination.Length != s.terrain.Length)
                throw new InvalidOperationException("Unexpected RimIris roof request");
            Array.Clear(destination, 0, destination.Length);
            for (int z = 0; z < s.sizeZ; z++)
                for (int x = 0; x < s.sizeX; x++)
                    if (map.roofGrid.Roofed(new IntVec3(x, 0, z + s.originZ))) destination[s.Index(x, z)] = 1f;
        }

        private void BuildLevelBands(Snapshot s, int offset)
        {
            for (int side = 0; side < 2; side++)
            {
                int x = side == 0 ? -s.widthX : s.sizeX;
                int z = side == 0 ? -s.widthZ : s.sizeZ;
                addBand(x, offset - s.widthZ, x + s.widthX, offset + s.sizeZ + s.widthZ);
                addBand(0, offset + z, s.sizeX, offset + z + s.widthZ);
            }
        }

        internal int Draw(Map map, Snapshot snapshot, CellRect view, in Matrix4x4 transform, int layer)
        {
            if (failed || registered() || supply() != null || input != null) return 0;
            try
            {
                if (!enabled(map) || sunlight() <= 0.001f || map.Size.x != snapshot.sizeX || snapshot.originZ < 0 || snapshot.originZ + snapshot.sizeZ > map.Size.z) return 0;
                int offset = BakeOffset(map, snapshot);
                if (offset != 0 && roofSupply() != null) return 0;
                if (owner != snapshot && owner != null && fieldMap() != null) release(fieldMap());
                owner = snapshot;
                var bounds = new CellRect(-snapshot.widthX, offset - snapshot.widthZ, snapshot.DomainW, snapshot.DomainH);
                input = snapshot;
                supply() = source;
                try
                {
                    if (offset != 0) roofSupply() = roofs;
                    bake(map, bounds);
                }
                finally
                {
                    if (offset != 0) roofSupply() = null;
                    supply() = null;
                    input = null;
                }
                Material glow = material();
                if (fieldMap() != map || glow == null || glow.mainTexture == null) return 0;
                Matrix4x4 placement = transform;
                if (offset == 0) geometry(map, bounds);
                else
                {
                    if (meshes.Count == 0) BuildLevelBands(snapshot, offset);
                    placement.m23 -= offset;
                    view.minZ += offset;
                    view.maxZ += offset;
                }
                int drawn = 0;
                foreach (Mesh mesh in meshes)
                {
                    Bounds b = mesh.bounds;
                    if (b.max.x <= view.minX || b.min.x >= view.maxX + 1 ||
                        b.max.z <= view.minZ || b.min.z >= view.maxZ + 1) continue;
                    Graphics.DrawMesh(mesh, placement, glow, layer);
                    drawn++;
                }
                return drawn;
            }
            catch (Exception e)
            {
                failed = true;
                BtbLog.Warning("RimIris exterior bloom disabled: " + e.Message);
                return 0;
            }
        }

        internal void Release(Map map, Snapshot snapshot)
        {
            if (owner == null || owner != snapshot || registered() || supply() != null) return;
            owner = null;
            try { release(map); }
            catch (Exception e) { failed = true; BtbLog.Warning("RimIris bloom cleanup failed: " + e.Message); }
        }
    }
}
