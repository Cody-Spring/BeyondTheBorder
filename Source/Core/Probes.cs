using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static List<IntVec2> probeCells;
        public static List<(string label, int x0, int z0, int x1, int z1)> probeRects;
        public static string lastProbeInfo = "";

        private static void ProbeReset(Ctx cx)
        {
            lastProbeInfo = "";
            cx.probe = probeCells != null || probeRects != null ? new List<string>() : null;
        }

        private static void Probe(Ctx cx, string stage)
        {
            if (cx.probe == null || probeCells == null) return;
            var sb = new StringBuilder(stage).Append(':');
            foreach (IntVec2 p in probeCells)
            {
                if (!cx.snap.IsExterior(p.x, p.z)) continue;
                int i = cx.snap.Index(p.x, p.z);
                sb.Append($" ({p.x},{p.z}) {TerrainOf(cx.snap, i)?.defName} c{cx.cls[i]} f{cx.snap.feature[i]}{(cx.biomes != null ? " " + cx.biomes.At(p.x, p.z)?.defName : "")}{(cx.bank != null && cx.bank[i] ? " bank" : "")};");
            }
            cx.probe.Add(sb.ToString());
        }

        private sealed class PlantProbe
        {
            public int n, placed, saturated;
            public double dens, local, clump, p;
        }

        private static Dictionary<string, PlantProbe> plantProbes;

        private static void ProbePlant(Ctx cx, int x, int z, string branch, BiomeDef biome, TerrainDef t, float dens, float local, float clump, float p, bool placed, ThingDef def)
        {
            if (probeRects != null)
                foreach (var r in probeRects)
                {
                    if (x < r.x0 || x > r.x1 || z < r.z0 || z > r.z1) continue;
                    plantProbes ??= new Dictionary<string, PlantProbe>();
                    string key = $"{r.label} {t.defName} {branch}";
                    if (!plantProbes.TryGetValue(key, out PlantProbe pp)) plantProbes[key] = pp = new PlantProbe();
                    pp.n++; pp.dens += dens; pp.local += local; pp.clump += clump; pp.p += p;
                    if (p >= 1f) pp.saturated++;
                    if (placed) pp.placed++;
                }
            if (probeCells != null && probeCells.Contains(new IntVec2(x, z)))
                cx.probe.Add($"plant ({x},{z}) {t.defName} {biome?.defName} {branch}: dens {dens:F3} local {local:F2} clump {clump:F2} p {p:F3} -> {(placed ? def?.defName : "none")}");
        }

        private static void ProbeFinish(Ctx cx)
        {
            if (cx.probe == null) return;
            if (plantProbes != null)
                foreach (var kv in plantProbes)
                {
                    PlantProbe pp = kv.Value;
                    cx.probe.Add($"plants {kv.Key}: {pp.n} cells, placed {pp.placed} ({100.0 * pp.placed / pp.n:F0}%), mean dens {pp.dens / pp.n:F3} local {pp.local / pp.n:F2} clump {pp.clump / pp.n:F2} p {pp.p / pp.n:F3}, p>=1 {100.0 * pp.saturated / pp.n:F0}%");
                }
            plantProbes = null;
            lastProbeInfo = string.Join("\n", cx.probe);
        }
    }
}
