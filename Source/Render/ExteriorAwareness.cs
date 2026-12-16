using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal sealed class ExteriorAwareness : IDisposable
    {
        private const int TileSize = 16, TextureSize = TileSize + 2, Far = 500;
        private const int SoftQueue = 4300, HardQueue = 3900;
        private readonly Map map;
        internal readonly Frame frame;
        private Snapshot snapshot;
        private byte[] levelKinds;
        private readonly HashSet<IntVec3> ownVisible = new(), mergedVisible = new(), discovered = new();
        private readonly HashSet<IntVec3> edgeSamples = new();
        private readonly HashSet<(int x, int z)> wanted = new();
        private readonly Dictionary<(int x, int z), Tile> tiles = new();
        private readonly List<(int x, int z)> removed = new();
        private readonly SortedDictionary<int, SortedSet<int>> rows = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<int> indices = new();
        private float[] a, b;
        private bool[] barriers;
        private bool[] realOwn, realVisible, realDiscovered;
        private bool revealed, merged, submittedSoft;
        private int revision = -1, maskVersion, renderedVersion = -1, lastStyle = -1;
        private bool lastSoft, lastPlan, lastValid;
        private Mesh baseMesh;
        private Material baseMaterial, baseGrade, baseUndiscovered;
        private CellRect view;
        private Matrix4x4 matrix;

        private sealed class Tile : IDisposable
        {
            public Mesh mesh;
            public readonly float[] current = new float[TextureSize * TextureSize];
            public readonly float[] target = new float[TextureSize * TextureSize];
            public readonly bool[] hard = new bool[TextureSize * TextureSize];
            public readonly bool[] unknown = new bool[TextureSize * TextureSize];
            public readonly Color32[] pixels = new Color32[TextureSize * TextureSize];
            public Texture2D opacity, obstruction, undiscovered;
            public Material normal, grade, hardNormal, hardGrade, unexplored;
            public bool dirty = true, wanted, fading;

            public Tile() => Array.Fill(current, 1f);

            public void Dispose()
            {
                UnityEngine.Object.Destroy(mesh);
                UnityEngine.Object.Destroy(normal);
                UnityEngine.Object.Destroy(grade);
                UnityEngine.Object.Destroy(hardNormal);
                UnityEngine.Object.Destroy(hardGrade);
                UnityEngine.Object.Destroy(unexplored);
                UnityEngine.Object.Destroy(opacity);
                UnityEngine.Object.Destroy(obstruction);
                UnityEngine.Object.Destroy(undiscovered);
            }
        }

        public ExteriorAwareness(Map map, Frame frame, Snapshot snapshot, byte[] levelKinds)
        {
            this.map = map;
            this.frame = frame;
            this.snapshot = snapshot;
            this.levelKinds = levelKinds;
        }

        internal void SetSnapshot(Snapshot value, byte[] kinds)
        {
            if (value == snapshot) return;
            snapshot = value;
            levelKinds = kinds;
            revision = -1;
        }

        internal void Accept(HashSet<Surveillance.Observer> observers, int newRevision, bool reveal, bool isMerged, bool soft,
            bool[] own, bool[] visible, bool[] known, ExteriorAwareness below = null)
        {
            realOwn = own;
            realVisible = visible;
            realDiscovered = known;
            if (revision == newRevision && (below == null || below.maskVersion == lowerVersion))
            {
                int currentHash = EdgeHash();
                if (currentHash != edgeHash)
                {
                    edgeHash = currentHash;
                    maskVersion++;
                }
                return;
            }
            revision = newRevision;
            lowerVersion = below?.maskVersion ?? -1;
            maskVersion++;
            revealed = reveal;
            merged = isMerged;
            submittedSoft = soft;
            ownVisible.Clear();
            mergedVisible.Clear();
            edgeSamples.Clear();
            foreach (var observer in observers)
            {
                Cast(observer);
                EdgeSamples(observer);
            }
            if (merged && below != null)
            {
                ProjectBelow(below.ownVisible);
                ProjectBelow(below.mergedVisible);
            }
            if (submittedSoft)
            {
                discovered.UnionWith(ownVisible);
                discovered.UnionWith(mergedVisible);
                if (below != null && levelKinds != null)
                    foreach (IntVec3 cell in below.discovered)
                        if (IsOpen(cell.x, cell.z)) discovered.Add(cell);
            }
            edgeHash = EdgeHash();
        }

        private int lowerVersion = -1, edgeHash;

        private void EdgeSamples(Surveillance.Observer observer)
        {
            int z = observer.Origin.z - frame.originZ;
            if (!frame.Contains(observer.Origin.x, z)) return;
            IntVec3 center = observer.ScopeCenter.IsValid ? observer.ScopeCenter : observer.Origin;
            int x = center.x, cz = center.z - frame.originZ, radius = observer.Radius;
            int firstX = Math.Max(0, x - radius), lastX = Math.Min(frame.sizeX - 1, x + radius);
            int firstZ = Math.Max(0, cz - radius), lastZ = Math.Min(frame.sizeZ - 1, cz + radius);
            for (int px = firstX; px <= lastX; px++)
            {
                if (firstZ == 0) edgeSamples.Add(new IntVec3(px, 0, 0));
                if (lastZ == frame.sizeZ - 1) edgeSamples.Add(new IntVec3(px, 0, lastZ));
            }
            for (int pz = firstZ; pz <= lastZ; pz++)
            {
                if (firstX == 0) edgeSamples.Add(new IntVec3(0, 0, pz));
                if (lastX == frame.sizeX - 1) edgeSamples.Add(new IntVec3(lastX, 0, pz));
            }
        }

        private int EdgeHash()
        {
            if (realVisible == null) return 0;
            int hash = 0;
            foreach (IntVec3 cell in edgeSamples)
            {
                int i = frame.Index(map, cell.x, cell.z);
                hash = unchecked(hash * 31 + (realVisible[i] ? 1 : 0) + (realOwn[i] ? 2 : 0));
            }
            return hash;
        }

        private void ProjectBelow(HashSet<IntVec3> lower)
        {
            foreach (IntVec3 cell in lower)
                if (IsOpen(cell.x, cell.z)) mergedVisible.Add(cell);
        }

        private bool IsOpen(int x, int z) => levelKinds != null && InLandscape(x, z) &&
            (levelKinds[snapshot.Index(x, z)] & LevelLayers.KindMask) is LevelLayers.Open or LevelLayers.Ledge;

        private bool InLandscape(int x, int z) => snapshot.InDomain(x, z);

        private void Cast(Surveillance.Observer observer)
        {
            int x = observer.Origin.x, z = observer.Origin.z - frame.originZ;
            if (!frame.Contains(x, z)) return;
            if (observer.ScopeCenter.IsValid)
            {
                Scope(observer, x, z);
                return;
            }
            int first = 0, second = 0;
            if (observer.Cone)
            {
                (first, second) = observer.Rotation.AsInt switch
                {
                    0 => (1, 2), 1 => (0, 7), 2 => (5, 6), _ => (3, 4)
                };
            }
            for (int octant = 0; octant < 8; octant++)
            {
                if (observer.Cone && octant != first && octant != second) continue;
                (int vx, int vz, int wx, int wz) = octant switch
                {
                    0 => (1, 0, 0, 1), 1 => (0, 1, 1, 0), 2 => (0, 1, -1, 0), 3 => (-1, 0, 0, 1),
                    4 => (-1, 0, 0, -1), 5 => (0, -1, -1, 0), 6 => (0, -1, 1, 0), _ => (1, 0, 0, -1)
                };
                if (Distance(x, z, vx, vz) > observer.Radius && Distance(x, z, wx, wz) > observer.Radius) continue;
                Scan(observer, x, z, vx, vz, wx, wz, 1, 0f, observer.Slope);
            }
        }

        private int Distance(int x, int z, int dx, int dz) => dx switch
        {
            1 => frame.sizeX - x, -1 => x + 1, _ => dz == 1 ? frame.sizeZ - z : z + 1
        };

        private void Scan(Surveillance.Observer observer, int x0, int z0, int vx, int vz, int wx, int wz,
            int depth, float minimum, float maximum)
        {
            while (depth <= observer.Radius && minimum < maximum)
            {
                bool opaque = false;
                int first = Mathf.FloorToInt(depth * minimum + 0.5f);
                int last = Mathf.FloorToInt(depth * maximum + 0.5f);
                for (int row = first; row <= last; row++)
                {
                    int dx = vx * depth + wx * row, dz = vz * depth + wz * row;
                    int x = x0 + dx, z = z0 + dz;
                    bool wall = Blocks(x, z, observer);
                    bool pinched = !wall && dx != 0 && dz != 0 &&
                        Blocks(x - Math.Sign(dx), z, observer) && Blocks(x, z - Math.Sign(dz), observer);
                    bool inside = frame.Contains(x, z);
                    bool nextOpaque = wall || pinched || (!inside && !InLandscape(x, z));
                    if (!inside && !nextOpaque && depth * depth + row * row <= observer.Radius * observer.Radius)
                        ownVisible.Add(new IntVec3(x, 0, z));
                    float slope = (row - 0.5f) / depth;
                    if (nextOpaque && !opaque && slope > minimum)
                        Scan(observer, x0, z0, vx, vz, wx, wz, depth + 1, minimum, slope);
                    if (!nextOpaque && opaque) minimum = slope;
                    opaque = nextOpaque;
                }
                if (opaque) return;
                depth++;
            }
        }

        private bool Blocks(int x, int z, Surveillance.Observer observer)
        {
            if (!frame.Contains(x, z)) return Rock(x, z);
            if (observer.OverRock) return false;
            int index = frame.Index(map, x, z);
            Building ed = map.edificeGrid.InnerArray[index];
            if (ed == null || ed.CanBeSeenOver() || Surveillance.SeeThrough(ed)) return false;
            return !observer.OverWalls || ed.def.building.isNaturalRock || map.roofGrid.Roofed(index);
        }

        private bool Rock(int x, int z) => InLandscape(x, z) && snapshot.rock[snapshot.Index(x, z)] != 0;

        private void Scope(Surveillance.Observer observer, int fromX, int fromZ)
        {
            int cx = observer.ScopeCenter.x, cz = observer.ScopeCenter.z - frame.originZ, r = observer.Radius;
            for (int z = cz - r; z <= cz + r; z++)
                for (int x = cx - r; x <= cx + r; x++)
                {
                    int dx = x - cx, dz = z - cz;
                    if (dx * dx + dz * dz > r * r || frame.Contains(x, z) || !InLandscape(x, z) || Rock(x, z)) continue;
                    int px = fromX, pz = fromZ, sx = Math.Sign(x - px), sz = Math.Sign(z - pz);
                    int ax = Math.Abs(x - px), az = Math.Abs(z - pz), error = ax - az;
                    bool open = true;
                    while (px != x || pz != z)
                    {
                        int twice = 2 * error, previousX = px, previousZ = pz;
                        if (twice > -az) { error -= az; px += sx; }
                        if (twice < ax) { error += ax; pz += sz; }
                        if (Blocks(px, pz, observer) || (px != previousX && pz != previousZ &&
                            Blocks(previousX, pz, observer) && Blocks(px, previousZ, observer)))
                        {
                            open = false;
                            break;
                        }
                    }
                    if (open) ownVisible.Add(new IntVec3(x, 0, z));
                }
        }

        internal void Place(CellRect currentView, in Matrix4x4 transform, float shiftZ)
        {
            view = currentView;
            matrix = Matrix4x4.identity;
            matrix.m23 = transform.m23 + shiftZ * transform.m22;
            matrix.m13 = frame.banded ? transform.m13 + 0.8f : AltitudeLayer.MapDataOverlay.AltitudeFor() + 0.05f;
        }

        internal void Draw(bool soft, bool plan, bool valid)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            try { DrawMasks(soft, plan, valid); }
            finally
            {
                BtbStats.awarenessTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
                BtbStats.awarenessAllocBytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
            }
        }

        private void DrawMasks(bool soft, bool plan, bool valid)
        {
            if (!frame.banded)
                matrix.m13 = soft ? AltitudeLayer.MapDataOverlay.AltitudeFor() + 0.05f : AltitudeLayer.Weather.AltitudeFor() + 0.05f;
            bool graded = soft && Surveillance.UsesGrade();
            bool unexplored = soft && Surveillance.UsesUndiscovered();
            int style = Surveillance.StyleVersion();
            float shade = soft ? Surveillance.Brightness() : 25f / 255f;
            var tint = new Color(shade, shade, shade, 1f);
            float screenBlur = graded ? Surveillance.ScreenBlur() : 0f;

            bool reset = lastSoft != soft || lastPlan != plan || lastValid != valid || renderedVersion < 0;
            bool changed = reset || renderedVersion != maskVersion || lastStyle != style;
            if (changed)
            {
                renderedVersion = maskVersion;
                lastStyle = style;
                lastSoft = soft;
                lastPlan = plan;
                lastValid = valid;
                UpdateTargets(soft, plan, valid, unexplored, reset);
            }

            bool clear = valid && !plan && revealed;
            int drawLayer = frame.levelLayout != null ? TrueLevelsBinding.CurtainLayer : Surveillance.DrawLayer();
            if (!clear)
            {
                if (baseMesh == null) BuildBase();
                Material material;
                if (graded)
                {
                    baseGrade ??= Surveillance.GradeMaterial("BTB graded exterior fog", BaseContent.WhiteTex, SoftQueue);
                    Surveillance.ApplyGrade(baseGrade, screenBlur);
                    material = baseGrade;
                }
                else if (!soft) material = Surveillance.DarkMaterial();
                else
                {
                    baseMaterial ??= MakeMaterial(BaseContent.WhiteTex, SoftQueue);
                    baseMaterial.color = tint;
                    material = baseMaterial;
                }
                Submit(baseMesh, matrix, material, drawLayer);
                if (unexplored)
                {
                    baseUndiscovered ??= MakeMaterial(BaseContent.WhiteTex, SoftQueue + 2);
                    baseUndiscovered.color = tint;
                    Submit(baseMesh, matrix, baseUndiscovered, drawLayer);
                }
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            float fadeIn = dt / Mathf.Max(0.0001f, Surveillance.FadeIn());
            float fadeOut = dt / Mathf.Max(0.0001f, Surveillance.FadeOut());
            removed.Clear();
            foreach (var pair in tiles)
            {
                var (x, z) = pair.Key;
                Tile tile = pair.Value;
                if (tile.fading) tile.fading = Step(tile, fadeIn, fadeOut);
                if (!tile.wanted && !tile.fading)
                {
                    removed.Add(pair.Key);
                }
                if (x + TileSize <= view.minX || z + TileSize <= view.minZ || x > view.maxX || z > view.maxZ) continue;
                DrawTile(tile, tint, graded, soft, unexplored, screenBlur, drawLayer);
            }
            if (removed.Count != 0)
            {
                foreach (var key in removed)
                {
                    tiles[key].Dispose();
                    tiles.Remove(key);
                }
                InvalidateBase();
            }
        }

        private void UpdateTargets(bool soft, bool plan, bool valid, bool unexplored, bool reset)
        {
            wanted.Clear();
            int influence = soft ? Math.Max(0, Surveillance.BlurRadius()) * Math.Max(1, Surveillance.BlurPasses()) + 1 : 0;
            if (valid && !plan && !revealed)
            {
                foreach (IntVec3 cell in ownVisible) Want(cell.x, cell.z, influence);
                foreach (IntVec3 cell in mergedVisible) Want(cell.x, cell.z, influence);
                if (soft) WantBoundary(influence);
            }
            if (plan || unexplored)
                foreach (IntVec3 cell in discovered) Want(cell.x, cell.z, influence);
            foreach (var key in wanted)
                if (!tiles.ContainsKey(key))
                {
                    var tile = new Tile();
                    var (x, z) = key;
                    ClearGeometry();
                    Outside(x, z, x + TileSize, z + TileSize, x, z, true);
                    tile.mesh = MeshFromGeometry("BTB exterior awareness tile");
                    tiles.Add(key, tile);
                    InvalidateBase();
                }
            foreach (var pair in tiles)
            {
                Tile tile = pair.Value;
                tile.wanted = wanted.Contains(pair.Key);
                Target(tile, pair.Key.x, pair.Key.z, soft, plan, valid);
                tile.dirty = true;
                if (reset || !soft) Array.Copy(tile.target, tile.current, tile.current.Length);
                tile.fading = !reset && soft;
            }
        }

        private void WantBoundary(int margin)
        {
            if (realVisible == null) return;
            foreach (IntVec3 cell in edgeSamples)
            {
                if (!realVisible[frame.Index(map, cell.x, cell.z)]) continue;
                if (cell.z == 0) Want(cell.x, -1, margin);
                if (cell.z == frame.sizeZ - 1) Want(cell.x, frame.sizeZ, margin);
                if (cell.x == 0) Want(-1, cell.z, margin);
                if (cell.x == frame.sizeX - 1) Want(frame.sizeX, cell.z, margin);
            }
        }

        private void Want(int x, int z, int margin)
        {
            int x0 = (x - margin) & -TileSize, z0 = (z - margin) & -TileSize;
            for (int tz = z0; tz <= z + margin; tz += TileSize)
                for (int tx = x0; tx <= x + margin; tx += TileSize)
                    if (!(frame.Contains(tx, tz) && frame.Contains(tx + TileSize - 1, tz + TileSize - 1)))
                        wanted.Add((tx, tz));
        }

        private void Target(Tile tile, int x0, int z0, bool soft, bool plan, bool valid)
        {
            int radius = soft ? Math.Clamp(Surveillance.BlurRadius(), 0, 12) : 0;
            int passes = Math.Clamp(Surveillance.BlurPasses(), 1, 6), pad = radius * passes;
            int width = TextureSize + 2 * pad, length = width * width;
            if (a == null || a.Length < length)
            {
                a = new float[length];
                b = new float[length];
                barriers = new bool[length];
            }
            bool walls = soft && Surveillance.HardWalls();
            for (int z = 0; z < width; z++)
                for (int x = 0; x < width; x++)
                {
                    int px = x0 + x - pad - 1, pz = z0 + z - pad - 1, index = z * width + x;
                    a[index] = Visible(px, pz, plan, valid, merged && !soft) ? 0f : 1f;
                    barriers[index] = walls && IsBarrier(px, pz);
                }
            if (radius > 0)
                for (int pass = 0; pass < passes; pass++)
                {
                    Blur(a, b, width, radius, false);
                    Blur(b, a, width, radius, true);
                }
            float edge = Surveillance.EdgeCenter(), half = Mathf.Max(0.001f, Surveillance.EdgeWidth()) * 0.5f;
            for (int z = 0; z < TextureSize; z++)
                for (int x = 0; x < TextureSize; x++)
                {
                    int px = x0 + x - 1, pz = z0 + z - 1, i = z * TextureSize + x;
                    float value = a[(z + pad) * width + x + pad];
                    if (radius > 0)
                    {
                        value = Mathf.Clamp01((value - edge + half) / (2f * half));
                        value = value * value * (3f - 2f * value);
                    }
                    if (soft && merged && !plan && Visible(px, pz, false, valid, true) &&
                        !Visible(px, pz, false, valid, false)) value = 0f;
                    tile.unknown[i] = !Discovered(px, pz);
                    tile.hard[i] = walls && !IsBarrier(px, pz) && HasBarrierNeighbor(px, pz);
                    tile.target[i] = value;
                }
        }

        private bool Visible(int x, int z, bool plan, bool valid, bool includeMerged)
        {
            if (plan) return Discovered(x, z);
            if (!valid) return false;
            if (revealed) return true;
            if (!frame.Contains(x, z))
            {
                var cell = new IntVec3(x, 0, z);
                return ownVisible.Contains(cell) || (includeMerged && mergedVisible.Contains(cell));
            }
            bool[] source = includeMerged ? realVisible : realOwn;
            return source != null && source[frame.Index(map, x, z)];
        }

        private bool Discovered(int x, int z)
        {
            if (!frame.Contains(x, z)) return discovered.Contains(new IntVec3(x, 0, z));
            return realDiscovered != null && realDiscovered[frame.Index(map, x, z)];
        }

        private bool IsBarrier(int x, int z)
        {
            if (!frame.Contains(x, z)) return Rock(x, z);
            Building ed = map.edificeGrid.InnerArray[frame.Index(map, x, z)];
            return ed != null && !ed.CanBeSeenOver() && !Surveillance.SeeThrough(ed);
        }

        private bool HasBarrierNeighbor(int x, int z)
        {
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (IsBarrier(x + dx, z + dz)) return true;
            return false;
        }

        private void Blur(float[] input, float[] output, int width, int radius, bool vertical)
        {
            int stride = vertical ? width : 1;
            float scale = 1f / (radius * 2 + 1);
            for (int row = 0; row < width; row++)
            {
                int origin = vertical ? row : row * width, start = 0;
                while (start < width)
                {
                    int first = origin + start * stride;
                    if (barriers[first])
                    {
                        output[first] = input[first];
                        start++;
                        continue;
                    }
                    int end = start;
                    while (end + 1 < width && !barriers[origin + (end + 1) * stride]) end++;
                    float sum = input[first] * (radius + 1);
                    for (int i = 1; i <= radius; i++) sum += input[origin + Math.Min(start + i, end) * stride];
                    for (int i = start; i <= end; i++)
                    {
                        output[origin + i * stride] = sum * scale;
                        sum += input[origin + Math.Min(i + radius + 1, end) * stride] - input[origin + Math.Max(i - radius, start) * stride];
                    }
                    start = end + 1;
                }
            }
        }

        private static bool Step(Tile tile, float fadeIn, float fadeOut)
        {
            bool moving = false;
            for (int i = 0; i < tile.current.Length; i++)
            {
                float old = tile.current[i], next = tile.target[i];
                if (old == next) continue;
                tile.current[i] = old < next ? Mathf.Min(old + fadeIn, next) : Mathf.Max(old - fadeOut, next);
                tile.dirty = true;
                moving |= tile.current[i] != next;
            }
            return moving;
        }

        private void DrawTile(Tile tile, Color tint, bool graded, bool soft, bool unexplored, float blur, int layer)
        {
            if (tile.opacity == null)
            {
                tile.opacity = MakeTexture(soft ? FilterMode.Bilinear : FilterMode.Point);
                tile.obstruction = MakeTexture(FilterMode.Point);
                tile.undiscovered = MakeTexture(FilterMode.Bilinear);
            }
            bool hard = soft && Surveillance.HardOcclusion();
            if (tile.dirty)
            {
                FilterMode filter = soft ? FilterMode.Bilinear : FilterMode.Point;
                if (tile.opacity.filterMode != filter) tile.opacity.filterMode = filter;
                Upload(tile, tile.opacity, 0);
                Upload(tile, tile.obstruction, 1);
                Upload(tile, tile.undiscovered, 2);
                tile.dirty = false;
            }
            Material mat;
            if (graded)
            {
                tile.grade ??= Surveillance.GradeMaterial("BTB graded awareness tile", tile.opacity, SoftQueue);
                Surveillance.ApplyGrade(tile.grade, blur);
                mat = tile.grade;
            }
            else
            {
                tile.normal ??= MakeMaterial(tile.opacity, SoftQueue);
                tile.normal.color = tint;
                tile.normal.renderQueue = soft ? SoftQueue : HardQueue;
                mat = tile.normal;
            }
            Submit(tile.mesh, matrix, mat, layer);
            if (hard)
            {
                if (graded)
                {
                    tile.hardGrade ??= Surveillance.GradeMaterial("BTB graded obstruction tile", tile.obstruction, SoftQueue + 1);
                    Surveillance.ApplyGrade(tile.hardGrade, blur);
                    mat = tile.hardGrade;
                }
                else
                {
                    tile.hardNormal ??= MakeMaterial(tile.obstruction, SoftQueue + 1);
                    tile.hardNormal.color = tint;
                    mat = tile.hardNormal;
                }
                Submit(tile.mesh, matrix, mat, layer);
            }
            if (unexplored)
            {
                tile.unexplored ??= MakeMaterial(tile.undiscovered, SoftQueue + 2);
                tile.unexplored.color = tint;
                Submit(tile.mesh, matrix, tile.unexplored, layer);
            }
        }

        private static void Upload(Tile tile, Texture2D texture, int pass)
        {
            int sharpness = Math.Max(1, Surveillance.Sharpness());
            for (int i = 0; i < tile.pixels.Length; i++)
            {
                float value = tile.current[i];
                if (pass == 1) value = tile.hard[i] ? Mathf.Pow(value, sharpness) : 0f;
                if (pass == 2 && !tile.unknown[i]) value = 0f;
                tile.pixels[i] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(value) * 255f));
            }
            texture.SetPixelData(tile.pixels, 0);
            texture.Apply(false, false);
        }

        private static Texture2D MakeTexture(FilterMode filter) => new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false, true)
        {
            wrapMode = TextureWrapMode.Clamp, filterMode = filter
        };

        private static Material MakeMaterial(Texture texture, int queue) => new Material(ShaderDatabase.Transparent)
        {
            mainTexture = texture, renderQueue = queue
        };

        private static void Submit(Mesh mesh, in Matrix4x4 transform, Material material, int layer)
        {
            Graphics.DrawMesh(mesh, transform, material, layer);
            BtbStats.awarenessDraws++;
        }

        private void BuildBase()
        {
            ClearGeometry();
            rows.Clear();
            foreach (var key in tiles.Keys)
            {
                if (!rows.TryGetValue(key.z, out var row)) rows.Add(key.z, row = new SortedSet<int>());
                row.Add(key.x);
            }
            int cursorZ = -Far;
            foreach (var pair in rows)
            {
                Outside(-Far, cursorZ, frame.sizeX + Far, pair.Key);
                int cursorX = -Far;
                foreach (int x in pair.Value)
                {
                    Outside(cursorX, pair.Key, x, pair.Key + TileSize);
                    cursorX = x + TileSize;
                }
                Outside(cursorX, pair.Key, frame.sizeX + Far, pair.Key + TileSize);
                cursorZ = pair.Key + TileSize;
            }
            Outside(-Far, cursorZ, frame.sizeX + Far, frame.sizeZ + Far);
            baseMesh = MeshFromGeometry("BTB uniform exterior awareness");
        }

        private void ClearGeometry()
        {
            vertices.Clear();
            uvs.Clear();
            indices.Clear();
        }

        private void Outside(int x0, int z0, int x1, int z1, int tx = 0, int tz = 0, bool textured = false)
        {
            Quad(x0, z0, x1, Math.Min(z1, 0), tx, tz, textured);
            Quad(x0, Math.Max(0, z0), Math.Min(x1, 0), Math.Min(z1, frame.sizeZ), tx, tz, textured);
            Quad(Math.Max(x0, frame.sizeX), Math.Max(0, z0), x1, Math.Min(z1, frame.sizeZ), tx, tz, textured);
            Quad(x0, Math.Max(z0, frame.sizeZ), x1, z1, tx, tz, textured);
        }

        private void Quad(int x0, int z0, int x1, int z1, int tx, int tz, bool textured)
        {
            if (x0 >= x1 || z0 >= z1) return;
            int n = vertices.Count;
            vertices.Add(new Vector3(x0, 0f, z0));
            vertices.Add(new Vector3(x0, 0f, z1));
            vertices.Add(new Vector3(x1, 0f, z1));
            vertices.Add(new Vector3(x1, 0f, z0));
            float a = textured ? (x0 - tx + 1f) / TextureSize : 0f;
            float b = textured ? (x1 - tx + 1f) / TextureSize : 1f;
            float c = textured ? (z0 - tz + 1f) / TextureSize : 0f;
            float d = textured ? (z1 - tz + 1f) / TextureSize : 1f;
            uvs.Add(new Vector2(a, c)); uvs.Add(new Vector2(a, d)); uvs.Add(new Vector2(b, d)); uvs.Add(new Vector2(b, c));
            indices.Add(n); indices.Add(n + 1); indices.Add(n + 2);
            indices.Add(n); indices.Add(n + 2); indices.Add(n + 3);
        }

        private Mesh MeshFromGeometry(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            return mesh;
        }

        private void InvalidateBase()
        {
            if (baseMesh == null) return;
            UnityEngine.Object.Destroy(baseMesh);
            baseMesh = null;
        }

        internal string Save()
        {
            if (discovered.Count == 0) return null;
            var cells = new List<int>(discovered.Count);
            foreach (IntVec3 cell in discovered)
                if (InLandscape(cell.x, cell.z)) cells.Add(snapshot.Index(cell.x, cell.z));
            cells.Sort();
            using var output = new MemoryStream();
            using (var zip = new DeflateStream(output, CompressionLevel.Fastest, true))
            using (var writer = new BinaryWriter(zip))
            {
                writer.Write(frame.sizeX);
                writer.Write(frame.sizeZ);
                writer.Write(snapshot.Square ? snapshot.widthX : snapshot.widthX | snapshot.widthZ << 16);
                writer.Write7BitEncodedInt(cells.Count);
                int previous = 0;
                foreach (int cell in cells)
                {
                    writer.Write7BitEncodedInt(cell - previous);
                    previous = cell;
                }
            }
            return Convert.ToBase64String(output.ToArray());
        }

        internal void Load(string data)
        {
            try
            {
                using var input = new MemoryStream(Convert.FromBase64String(data));
                using var zip = new DeflateStream(input, CompressionMode.Decompress);
                using var reader = new BinaryReader(zip);
                if (reader.ReadInt32() != frame.sizeX || reader.ReadInt32() != frame.sizeZ || reader.ReadInt32() != (snapshot.Square ? snapshot.widthX : snapshot.widthX | snapshot.widthZ << 16)) return;

                int index = 0, max = snapshot.DomainW * snapshot.DomainH;
                int count = reader.Read7BitEncodedInt();
                if (count < 0 || count > max) throw new InvalidDataException();
                for (int i = 0; i < count; i++)
                {
                    int delta = reader.Read7BitEncodedInt();
                    if (delta < 0 || delta >= max - index || (i > 0 && delta == 0)) throw new InvalidDataException();
                    index += delta;
                    int x = snapshot.LocalX(index), z = snapshot.LocalZ(index);

                    if (!frame.Contains(x, z)) discovered.Add(new IntVec3(x, 0, z));
                }
            }
            catch (Exception e) when (e is FormatException or InvalidDataException or EndOfStreamException)
            {
                discovered.Clear();
                BtbLog.Warning($"Map {map.uniqueID}: could not read saved exterior discoveries. Discovery progress was reset. {e.Message}");
            }
        }

        public void Dispose()
        {
            foreach (Tile tile in tiles.Values) tile.Dispose();
            tiles.Clear();
            InvalidateBase();
            UnityEngine.Object.Destroy(baseMaterial);
            UnityEngine.Object.Destroy(baseGrade);
            UnityEngine.Object.Destroy(baseUndiscovered);
        }
    }
}
