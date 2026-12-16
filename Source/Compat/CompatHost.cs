using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public interface IExteriorCompat : IDisposable
    {
        string Name { get; }
        bool Active { get; }
        bool SuppressTerrain(TerrainDef def);
        bool SuppressGenericIce { get; }
        bool SuppressGenericSnow { get; }
        int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ);
        int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ);
        void OnCoverageChanged();
    }

    public sealed class CompatHost : IDisposable
    {
        private readonly List<IExteriorCompat> adapters;
        private RealisticWaterCompat water;
        private WeatherReimaginedCompat ice;
        private RealisticRainCompat snow;
        private readonly Snapshot snap;
        private readonly ExteriorRenderer renderer;
        public bool HasAdapters => adapters.Count > 0;

        public static CompatHost Create(Map map, Frame fr, Snapshot snap, Coverage cov, ExteriorChunk[] chunks, float shiftZ, bool isSurface, ExteriorRenderer renderer)
        {
            if (!isSurface) return null;
            var list = new List<IExteriorCompat>();
            T CreateAdapter<T>(Func<T> create) where T : class, IExteriorCompat
            {
                try { return create(); }
                catch (Exception e)
                {
                    BtbLog.WarnOnce($"Skipping {typeof(T).Name} on this map.", e);
                    return null;
                }
            }
            if (Integrations.RealisticWater != null)
            {
                var rw = CreateAdapter(() => RealisticWaterCompat.TryCreate(Integrations.RealisticWater, map, fr, snap, cov, chunks, shiftZ));
                if (rw != null) list.Add(rw);
            }
            if (Integrations.WeatherReimagined != null)
            {
                var wr = CreateAdapter(() => WeatherReimaginedCompat.TryCreate(Integrations.WeatherReimagined, map, fr, snap, cov, chunks, shiftZ));
                if (wr != null) list.Add(wr);
            }
            if (Integrations.RealisticRain != null)
            {
                var rr = CreateAdapter(() => RealisticRainCompat.TryCreate(Integrations.RealisticRain, map, fr, snap, cov, shiftZ));
                if (rr != null) list.Add(rr);
            }
            WavesCompat wv = null;
            if (Integrations.Waves != null)
            {
                wv = CreateAdapter(() => WavesCompat.TryCreate(Integrations.Waves, map, fr, snap, cov, chunks, shiftZ));
                if (wv != null) list.Add(wv);
            }
            if (Integrations.Spearfishing != null)
            {
                var sf = CreateAdapter(() => SpearfishingCompat.TryCreate(Integrations.Spearfishing, wv, map, fr, snap, chunks, shiftZ));
                if (sf != null) list.Add(sf);
            }
            if (Integrations.LivingWaters != null)
            {
                var lw = CreateAdapter(() => LivingWatersCompat.TryCreate(Integrations.LivingWaters, map, fr, snap, cov, chunks, shiftZ));
                if (lw != null) list.Add(lw);
            }
            if (Integrations.QuietWonders != null)
            {
                var qw = CreateAdapter(() => QuietWondersCompat.TryCreate(Integrations.QuietWonders, map, fr, snap, cov, shiftZ));
                if (qw != null) list.Add(qw);
            }
            if (Integrations.CelestialLighting != null)
            {
                var cl = CreateAdapter(() => CelestialLightingCompat.TryCreate(Integrations.CelestialLighting, map, fr, snap, shiftZ));
                if (cl != null) list.Add(cl);
            }
            if (list.Count == 0) return null;
            return new CompatHost(renderer, snap, list);
        }

        private CompatHost(ExteriorRenderer renderer, Snapshot snap, List<IExteriorCompat> list)
        {
            this.renderer = renderer;
            this.snap = snap;
            adapters = list;
            foreach (var adapter in list)
            {
                if (adapter is RealisticWaterCompat rw) water = rw;
                if (adapter is WeatherReimaginedCompat wr) ice = wr;
                if (adapter is RealisticRainCompat rr) snow = rr;
            }
            if (ice != null) ice.snowOwner = snow;
        }

        internal void WarmUpWater()
        {
            for (int i = 0; i < adapters.Count; i++)
                if (adapters[i] is LivingWatersCompat water)
                    try { water.WarmUp(); }
                    catch (Exception e) { Disable(i--, e); }
        }

        private void Disable(int index, Exception error)
        {
            IExteriorCompat a = adapters[index];
            adapters.RemoveAt(index);
            BtbLog.WarnOnce($"Disabled {a.Name} for this map renderer.", error);
            if (a == water) water = null;
            if (a == ice) ice = null;
            if (a == snow)
            {
                snow = null;
                if (ice != null) ice.snowOwner = null;
            }
            if (a is WavesCompat)
                for (int i = adapters.Count - 1; i >= 0; i--)
                    if (adapters[i] is SpearfishingCompat sf) sf.DetachWaves();
            try { a.Dispose(); }
            catch (Exception e) { BtbLog.WarnOnce($"Could not dispose {a.Name}.", e); }
            if (a is RealisticWaterCompat) renderer.RestoreGround();
        }

        public bool SuppressTerrain(TerrainDef def)
        {
            if (water == null || def == null || !def.IsWater) return false;
            try { return water.SuppressTerrain(def); }
            catch (Exception e) { Disable(adapters.IndexOf(water), e); return false; }
        }

        public bool SuppressGenericIce
        {
            get
            {
                try { return ice != null && ice.SuppressGenericIce; }
                catch (Exception e) { Disable(adapters.IndexOf(ice), e); return false; }
            }
        }

        public bool SuppressGenericSnow
        {
            get
            {
                try { return snow != null && snow.SuppressGenericSnow; }
                catch (Exception e) { Disable(adapters.IndexOf(snow), e); return false; }
            }
        }

        public bool ExteriorVisible(CellRect view) =>
            view.minX < 0 || view.maxX >= snap.sizeX || view.minZ < 0 || view.maxZ >= snap.sizeZ;

        public int DrawGround(CellRect view, in Matrix4x4 local, in Matrix4x4 shifted, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            if (!ExteriorVisible(view)) return 0;
            int draws = 0;
            for (int i = 0; i < adapters.Count; i++)
            {
                IExteriorCompat a = adapters[i];
                try { if (a.Active) draws += a.DrawGround(view, local, shifted, level, vMinX, vMinZ, vMaxX, vMaxZ); }
                catch (Exception e) { Disable(i--, e); }
            }
            return draws;
        }

        public int DrawGlobal(CellRect view, in Matrix4x4 localGlobal, in Matrix4x4 shiftedGlobal, int level, float vMinX, float vMinZ, float vMaxX, float vMaxZ)
        {
            if (!ExteriorVisible(view)) return 0;
            int draws = 0;
            for (int i = 0; i < adapters.Count; i++)
            {
                IExteriorCompat a = adapters[i];
                try { if (a.Active) draws += a.DrawGlobal(view, localGlobal, shiftedGlobal, level, vMinX, vMinZ, vMaxX, vMaxZ); }
                catch (Exception e) { Disable(i--, e); }
            }
            return draws;
        }

        public void OnCoverageChanged()
        {
            for (int i = 0; i < adapters.Count; i++)
                try { adapters[i].OnCoverageChanged(); }
                catch (Exception e) { Disable(i--, e); }
        }

        public void Dispose()
        {
            for (int i = 0; i < adapters.Count; i++)
            {
                try { adapters[i].Dispose(); }
                catch (Exception e) { BtbLog.WarnOnce($"Could not dispose {adapters[i].Name}.", e); }
            }
            adapters.Clear();
            water = null;
            ice = null;
            snow = null;
        }
    }
}
