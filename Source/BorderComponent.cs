using System;
using System.Collections.Generic;
using System.Diagnostics;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public class BorderComponent : MapComponent
    {
        public enum State { None, Ok, Unreadable, Newer, Ineligible, Failed, FrameMismatch, RepairFailed }

        private string raw;
        public Snapshot snap;
        public State state = State.None;
        private Coverage coverage;
        private ExteriorRenderer renderer;
        public double captureMs;
        public Frame frame;
        public int migratedStones = -1;
        public string repairedFrom;

        private string levelsRaw;
        public LevelLayers levels;
        private ExteriorRenderer[] levelRenderers;
        public int levelsAdded;
        public double levelsMs;

        public BorderComponent(Map map) : base(map) { }

        public bool Ready => state == State.Ok && renderer != null;
        public ExteriorRenderer Renderer => renderer;
        public Coverage Coverage => coverage;
        public int SavedChars => raw?.Length ?? 0;

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving && snap != null && raw == null)
                raw = snap.Serialize();
            Scribe_Values.Look(ref raw, "snapshot");
            if (Scribe.mode == LoadSaveMode.Saving && levels != null && levelsRaw == null)
                levelsRaw = levels.Serialize();
            Scribe_Values.Look(ref levelsRaw, "levels");
            if (Surveillance.Enabled) Surveillance.Expose(map);
        }

        public override void FinalizeInit()
        {
            if (MapGenerator.mapBeingGenerated == map) return;
            if (raw != null)
            {
                switch (Snapshot.TryDeserialize(raw, out Snapshot s))
                {
                    case Snapshot.ReadResult.Ok:
                        s.ResolveDefs();
                        snap = s;
                        state = State.Ok;
                        break;
                    case Snapshot.ReadResult.Newer:
                        state = State.Newer;
                        BtbLog.Warning($"Map {map.uniqueID}: The landscape was saved by a newer version of the mod. It is kept as is and the vanilla edge is drawn.");
                        break;
                    default:
                        state = State.Unreadable;
                        BtbLog.Warning($"Map {map.uniqueID}: The saved landscape could not be read. It is kept as is and the vanilla edge is drawn.");
                        break;
                }
            }
            else
            {
                pendingCapture = true;
            }
            QueueInitRendering();
        }

        public override void MapGenerated()
        {
            pendingCapture = true;
            QueueInitRendering();
        }

        private bool pendingCapture;

        private void QueueInitRendering()
        {
            if (pendingCapture && Integrations.Bands == null) { pendingCapture = false; Capture(); }
            if (!pendingCapture && (state != State.Ok || snap == null)) return;
            LongEventHandler.ExecuteWhenFinished(InitRendering);
        }

        private static readonly System.Collections.Generic.List<BorderComponent> awaitingLayout = new System.Collections.Generic.List<BorderComponent>();

        public static void LayoutSettled()
        {
            if (awaitingLayout.Count == 0) return;
            BorderComponent[] ready = awaitingLayout.ToArray();
            awaitingLayout.Clear();
            foreach (BorderComponent c in ready) LongEventHandler.ExecuteWhenFinished(c.InitRendering);
        }

        private void CheckLoaded()
        {
            frame = Frame.For(map);
            if (!frame.Matches(snap))
            {
                ResolveLayoutMismatch();
                return;
            }
            if (snap.version < 2)
            {
                if ((snap.flags & Snapshot.FlagStonePlacement) == 0 && !GenCommandLine.CommandLineArgPassed("btbnomigrate"))
                {
                    migratedStones = Generator.AddStonesToLegacy(map, frame, snap);
                }
                snap.CapturePollution(map, frame);
                snap.version = Snapshot.CurrentVersion;
                raw = null;
            }
            if (snap.version < 4)
            {
                snap.CapturePollution(map, frame);
                snap.version = Snapshot.CurrentVersion;
                raw = null;
            }
            int blends = Blends.ResolveStored(snap);
            if (blends > 0)
            {
                raw = null;
            }
        }

        private static string Describe(bool banded, int sx, int sz, int originZ) => $"{(banded ? "surface level" : "whole map")} {sx}x{sz} at z {originZ}";
        private static string Describe(Snapshot s) => Describe(s.Banded, s.sizeX, s.sizeZ, s.originZ);
        private static string Describe(Frame f) => Describe(f.banded, f.sizeX, f.sizeZ, f.originZ);

        private bool WholeMapOnBandedMap(Snapshot s) =>
            frame.banded && !s.Banded && s.originZ == 0 && s.sizeX == map.Size.x && s.sizeZ == map.Size.z;

        private void ResolveLayoutMismatch()
        {
            Snapshot old = snap;
            snap = null;
            if (!WholeMapOnBandedMap(old))
            {
                state = State.FrameMismatch;
                BtbLog.Warning($"Map {map.uniqueID}: The saved landscape was captured for a different layout ({Describe(old)}, now {Describe(frame)}). It is kept as is and the vanilla edge is drawn.");
                return;
            }
            if (!Eligible(map))
            {
                state = State.Ineligible;
                return;
            }
            var sw = Stopwatch.StartNew();
            Snapshot candidate = null;
            Coverage cov = null;
            ExteriorRenderer rend = null;
            string step = "capturing the surface level";
            int widthX = old.widthX, widthZ = old.widthZ;
            if (!Snapshot.ValidExtents(frame.Size, widthX, widthZ)) widthX = widthZ = BorderSettings.ValidWidth(BorderMod.Settings.width);
            try
            {
                candidate = Generator.Generate(map, frame, widthX, widthZ, BorderMod.Settings.plantDensity);
                step = "checking the new landscape";
                if (!frame.Matches(candidate) || candidate.widthX != widthX || candidate.widthZ != widthZ || candidate.version != Snapshot.CurrentVersion)
                    throw new InvalidOperationException($"it came out as {Describe(candidate)}, extents {candidate.widthX} x {candidate.widthZ}");
                step = "setting up its renderer";
                cov = new Coverage(map, frame, candidate);
                rend = new ExteriorRenderer(map, frame, candidate, cov);
                rend.WarmUpAll();
            }
            catch (Exception e)
            {
                rend?.Dispose();
                cov?.Dispose();
                state = State.RepairFailed;
                BtbLog.Warning($"Map {map.uniqueID}: could not convert {Describe(old)} to the {LevelBands.ProviderName(frame)} {Describe(frame)} while {step} ({e.GetType().Name}: {e.Message}). Keeping the original landscape and using the vanilla edge until reload.");
                return;
            }
            snap = candidate;
            coverage = cov;
            renderer = rend;
            raw = null;
            state = State.Ok;
            repairedFrom = Describe(old);
            captureMs = sw.Elapsed.TotalMilliseconds;
            BtbStats.layoutRepairs++;
            BtbLog.Message($"Map {map.uniqueID}: rebuilt the saved landscape from {Describe(old)} for the {LevelBands.ProviderName(frame)} {Describe(frame)}. The repair will be stored on the next save.");
        }

        public static bool Eligible(Map map)
        {
            if (map == null || !map.DrawMapClippers) return false;
            if (map.info.isPocketMap) return false;
            if (map.TileInfo?.Layer?.Def?.isSpace == true) return false;
            if (map.Biome?.inVacuum == true) return false;
            return map.MapEdgeMaterial == MapEdgeClipDrawer.ClipMat;
        }

        private void Capture()
        {
            if (!Eligible(map))
            {
                state = State.Ineligible;
                return;
            }
            var sw = Stopwatch.StartNew();
            BorderSettings s = BorderMod.Settings;
            try
            {
                frame = Frame.For(map);
                CoverageNeed need = CameraEnvelope.Required(map, frame);
                CameraEnvelope.Extents(s, need, frame.Size, out int wx, out int wz);
                snap = Generator.Generate(map, frame, wx, wz, s.plantDensity);
                raw = null;
                state = State.Ok;
                BtbStats.captures++;
            }
            catch (Exception e)
            {
                state = State.Failed;
                snap = null;
                BtbLog.Error($"Map {map.uniqueID}: Landscape capture failed. Using the vanilla edge. {e}");
            }
            captureMs = sw.Elapsed.TotalMilliseconds;
            BtbStats.lastCaptureMs = captureMs;
        }

        private void InitRendering()
        {
            if (Find.Maps == null || !Find.Maps.Contains(map)) return;
            if (pendingCapture)
            {
                if (Integrations.Bands != null && Integrations.Bands.LayoutPending(map))
                {
                    if (!awaitingLayout.Contains(this)) { awaitingLayout.Add(this); BtbStats.layoutDeferrals++; }
                    return;
                }
                pendingCapture = false;
                Capture();
            }
            else if (state == State.Ok && snap != null && renderer == null)
            {
                try { CheckLoaded(); }
                catch (Exception e)
                {
                    state = State.Failed;
                    snap = null;
                    BtbLog.Error($"Map {map.uniqueID}: Could not update the saved landscape. Keeping it unchanged and using the vanilla edge. {e}");
                }
            }
            if (state != State.Ok || snap == null) return;
            try
            {
                if (renderer == null)
                {
                    coverage = new Coverage(map, frame, snap);
                    renderer = new ExteriorRenderer(map, frame, snap, coverage);
                    WarmUpAll();
                }
                if (Integrations.Smooth != null) SmoothTerrainCompat.DirtyEdgeSections(map, frame);
                if (frame.banded) SetUpLevels();
                if (frame.banded) Integrations.Bands?.RefreshLevelEdges(map);
            }
            catch (Exception e)
            {
                state = State.Failed;
                BtbLog.Error($"Map {map.uniqueID}: Landscape renderer setup failed. Using the vanilla edge. {e}");
                DisposeRendering();
            }
        }

        public bool CanReshapeFar => Ready && snap != null && !snap.NaturalFar;

        public string ReshapeFar()
        {
            if (!CanReshapeFar) return null;
            Snapshot old = snap;
            Snapshot fresh;
            try
            {
                fresh = Generator.Generate(map, frame, old.widthX, old.widthZ, BorderMod.Settings.plantDensity);
                fresh.TakeNear(old, (int)Generator.FarFieldStart);
                if (!frame.Matches(fresh)) throw new InvalidOperationException("layout mismatch");
            }
            catch (Exception e)
            {
                BtbLog.Warning($"Could not reshape this map's distant landscape; it is unchanged. {e}");
                return "BTB_ReshapeFailed".Translate();
            }
            if (!Install(fresh)) return "BTB_ReshapeFailed".Translate();
            return "BTB_ReshapeDone".Translate();
        }

        private bool Install(Snapshot fresh)
        {
            Coverage cov = null;
            ExteriorRenderer rend = null;
            try
            {
                if (!frame.Matches(fresh)) throw new InvalidOperationException($"it came out as {Describe(fresh)}, the map is {Describe(frame)}");
                cov = new Coverage(map, frame, fresh);
                rend = new ExteriorRenderer(map, frame, fresh, cov);
                rend.WarmUpAll();
            }
            catch (Exception e)
            {
                rend?.Dispose();
                cov?.Dispose();
                BtbLog.Warning($"Could not set up the new landscape; the current one is kept and drawn. {e}");
                return false;
            }
            DisposeRendering();
            snap = fresh;
            coverage = cov;
            renderer = rend;
            raw = null;
            levels = null;
            levelsRaw = null;
            state = State.Ok;
            if (Integrations.Smooth != null) SmoothTerrainCompat.DirtyEdgeSections(map, frame);
            if (frame.banded) { SetUpLevels(); Integrations.Bands?.RefreshLevelEdges(map); }
            return true;
        }

        public bool Recapture()
        {
            if (!Ready) return false;
            BorderSettings s = BorderMod.Settings;
            CoverageNeed need = CameraEnvelope.Required(map, frame);
            CameraEnvelope.Extents(s, need, frame.Size, out int wx, out int wz);
            float density = Mathf.Clamp01(s.plantDensity);
            var sw = Stopwatch.StartNew();
            Snapshot fresh;
            try
            {
                fresh = Generator.Generate(map, frame, wx, wz, density);
                if (fresh.widthX != wx || fresh.widthZ != wz) throw new InvalidOperationException($"it came out {fresh.widthX} x {fresh.widthZ} instead of {wx} x {wz}");
            }
            catch (Exception e)
            {
                BtbLog.Warning($"Could not regenerate this map's landscape; it is unchanged. {e}");
                return false;
            }
            if (!Install(fresh)) return false;
            captureMs = sw.Elapsed.TotalMilliseconds;
            BtbStats.lastCaptureMs = captureMs;
            return true;
        }

        public int SetHaze(float hazeStart)
        {
            int n = 0;
            if (renderer != null && renderer.SetHaze(hazeStart)) n++;
            if (levelRenderers != null) foreach (ExteriorRenderer r in levelRenderers) if (r.SetHaze(hazeStart)) n++;
            return n;
        }

        private void SetUpLevels()
        {
            bool trueLevels = frame.levelLayout != null;
            AasbBands bands = Integrations.Bands;
            TrueLevelsBinding tl = Integrations.TrueLevels;
            if (levelRenderers != null || (trueLevels ? tl == null : bands == null)) return;
            int sky = trueLevels ? tl.maxLevel(frame.levelLayout) : bands.bandCount(map) - 1 - bands.surfaceBand(map);
            if (sky <= 0) return;
            var sw = Stopwatch.StartNew();
            var built = new System.Collections.Generic.List<ExteriorRenderer>();
            try
            {
                if (levels == null && levelsRaw != null)
                {
                    levels = LevelLayers.TryDeserialize(levelsRaw);
                    if (levels == null || !levels.Matches(snap))
                    {
                        BtbLog.Warning($"Map {map.uniqueID}: The saved sky level landscape could not be used; it is derived again from the surface landscape.");
                        levels = null;
                        levelsRaw = null;
                    }
                }
                levels ??= LevelLayers.Empty(snap);
                levelsAdded = trueLevels ? LevelLayers.AddMissingTrueLevels(levels, map, frame, snap, tl) : LevelLayers.AddMissing(levels, map, frame, snap, bands, AasbPeaks.Read());
                if (levelsAdded > 0 || levels.groundAdded) levelsRaw = null;
                int surface = trueLevels ? 0 : bands.surfaceBand(map);
                for (int l = 1; l <= levels.Count; l++)
                {
                    int row;
                    if (trueLevels) tl.bandRows(frame.levelLayout, l, out row, out _);
                    else row = bands.rectOfBand(map, surface + l).minZ;
                    byte[] rk = levels.RenderKinds(l, trueLevels, map, row, snap);
                    Snapshot ls = levels.LevelSnapshot(snap, l, trueLevels, rk);
                    if (ls == null) break;
                    var lf = new Frame { originZ = row, sizeX = frame.sizeX, sizeZ = frame.sizeZ, banded = true, levelLayout = frame.levelLayout };
                    var lr = new ExteriorRenderer(map, lf, ls, coverage, rk, snap);
                    built.Add(lr);
                    lr.WarmUpAll();
                }
                levelRenderers = built.ToArray();
                for (int l = 0; l < levelRenderers.Length; l++)
                    (l == 0 ? renderer : levelRenderers[l - 1]).SetUpperGround(levelRenderers[l]);
                levelsMs = sw.Elapsed.TotalMilliseconds;
                BtbStats.levelSetups++;
            }
            catch (Exception e)
            {
                foreach (ExteriorRenderer r in built) r.Dispose();
                levelRenderers = null;
                BtbLog.Warning($"Could not set up the landscape seen from sky levels; the surface landscape is drawn around them instead. {e}");
            }
        }

        private void WarmUpAll()
        {
            var sw = Stopwatch.StartNew();
            try
            {
                renderer.WarmUpAll();
                long t = sw.ElapsedTicks;
                renderer.WarmUpLight();
                BtbStats.lastLightWarmUpMs = (sw.ElapsedTicks - t) * 1000.0 / Stopwatch.Frequency;
            }
            catch (Exception e)
            {
                Fail(e);
            }
            BtbStats.lastWarmUpMs = sw.Elapsed.TotalMilliseconds;
        }

        public int lastDraws;

        public bool Draw(CellRect view)
        {
            lastDraws = renderer.Draw(view, Matrix4x4.identity, 0);
            lastDraws += renderer.DrawPlayableBorder(map.Size.x, map.Size.z, 0, 0);
            BtbStats.drawCalls += lastDraws;
            return true;
        }

        public bool DrawBanded(CellRect view, CellRect band, int level)
        {
            int bandMinZ = band.minZ, bandMaxZ = band.maxZ;
            int n = renderer.DrawDepthCurtain(bandMinZ, bandMaxZ, CurtainY, view);
            var local = new CellRect(view.minX, view.minZ - bandMinZ, view.Width, view.Height);
            bool iso3D = level == 0 && Integrations.IsoRim != null && Integrations.IsoRim.ViewReady;
            Matrix4x4 m = iso3D
                ? Matrix4x4.Translate(new Vector3(0f, BandGroundY, bandMinZ))
                : Matrix4x4.TRS(new Vector3(0f, BandGroundY, bandMinZ), Quaternion.identity, new Vector3(1f, AltitudeSquash, 1f));
            ExteriorRenderer[] lv = levelRenderers;
            if (level > 0 && lv != null && level <= lv.Length)
            {
                int slots = level + 1;
                float slice = SlabHeight / slots, squash = AltitudeSquash / slots;
                Matrix4x4 Slot(int k) => Matrix4x4.TRS(new Vector3(0f, CurtainY + 0.02f + k * slice, bandMinZ), Quaternion.identity, new Vector3(1f, squash, 1f));
                Matrix4x4 top = Slot(level);
                for (int l = 1; l <= level; l++) n += lv[l - 1].DrawLevelOccluder(Slot(l));
                n += renderer.Draw(local, Slot(0), level, top, false);
                for (int l = 1; l <= level; l++) n += lv[l - 1].Draw(local, Slot(l), 0, top, l == level);
            }
            else n += renderer.Draw(local, m, level);
            n += renderer.DrawPlayableBorder(band.Width, band.Height, band.minX, bandMinZ, CurtainY + SlabHeight + 0.05f - Altitudes.AltitudeFor(AltitudeLayer.MetaOverlays));
            lastDraws = n;
            BtbStats.drawCalls += n;
            return true;
        }

        private Mesh undergroundRing;

        public void DrawUnderground(int bandMinZ)
        {
            if (snap == null) return;
            if (undergroundRing == null)
            {
                float sx = frame.sizeX, sz = frame.sizeZ, wx = 500f, wz = 500f;
                var verts = new List<Vector3>();
                var tris = new List<int>();
                void Quad(float x0, float z0, float x1, float z1)
                {
                    int v = verts.Count;
                    verts.Add(new Vector3(x0, 0f, z0)); verts.Add(new Vector3(x0, 0f, z1));
                    verts.Add(new Vector3(x1, 0f, z1)); verts.Add(new Vector3(x1, 0f, z0));
                    tris.Add(v); tris.Add(v + 1); tris.Add(v + 2); tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
                }
                Quad(-wx, -wz, sx + wx, 0f);
                Quad(-wx, sz, sx + wx, sz + wz);
                Quad(-wx, 0f, 0f, sz);
                Quad(sx, 0f, sx + wx, sz);
                var cols = new Color32[verts.Count];
                for (int i = 0; i < cols.Length; i++) cols[i] = new Color32(255, 255, 255, 255);
                undergroundRing = new Mesh { name = "BTB underground ring" };
                undergroundRing.SetVertices(verts);
                undergroundRing.SetTriangles(tris, 0);
                undergroundRing.colors32 = cols;
                undergroundRing.RecalculateBounds();
            }
            int layer = frame.levelLayout != null ? TrueLevelsBinding.CurtainLayer : 0;
            Graphics.DrawMesh(undergroundRing, Matrix4x4.Translate(new Vector3(0f, AltitudeLayer.FogOfWar.AltitudeFor(), bandMinZ)), MatBases.FogOfWar, layer);
            lastDraws = 1;
            BtbStats.drawCalls++;
        }

        private static readonly float CurtainY = Altitudes.AltitudeFor((AltitudeLayer)36) + 0.01f;
        internal static readonly float BandGroundY = CurtainY + 0.02f;
        public static readonly float WeatherY = CurtainY + 0.02f + SlabHeight + 0.01f;
        private const float AltitudeSquash = 0.05f;
        private const float SlabHeight = 0.75f;

        public void MarkThingsDirty()
        {
            renderer?.MarkThingsDirty();
            if (levelRenderers != null) foreach (ExteriorRenderer r in levelRenderers) r.MarkThingsDirty();
        }

        public void ResetLocalLight()
        {
            renderer?.ResetLocalLight();
            if (levelRenderers != null) foreach (ExteriorRenderer r in levelRenderers) r.ResetLocalLight();
        }

        public void SetShadows(bool on)
        {
            renderer?.SetShadows(on);
            if (levelRenderers != null) foreach (ExteriorRenderer r in levelRenderers) r.SetShadows(on);
        }

        public void ResetRendering()
        {
            if (state != State.Ok || snap == null || renderer == null) return;
            DisposeRendering();
            LongEventHandler.ExecuteWhenFinished(InitRendering);
        }

        public void Fail(Exception e)
        {
            state = State.Failed;
            BtbLog.Error($"Map {map.uniqueID}: Landscape drawing failed. Using the vanilla edge for the rest of this session. {e}");
            DisposeRendering();
        }

        public override void MapRemoved()
        {
            DisposeRendering();
            if (Surveillance.Enabled) Surveillance.Remove(map);
        }

        private void DisposeRendering()
        {
            bool had = renderer != null;
            if (levelRenderers != null) foreach (ExteriorRenderer r in levelRenderers) r.Dispose();
            levelRenderers = null;
            renderer?.Dispose();
            renderer = null;
            coverage?.Dispose();
            coverage = null;
            if (undergroundRing != null) { UnityEngine.Object.Destroy(undergroundRing); undergroundRing = null; }
            if (had && frame.banded) Integrations.Bands?.RefreshLevelEdges(map);
        }
    }
}
