using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    internal sealed class TransitionBiomes
    {
        private readonly Frame frame;
        private readonly BiomeDef[] cells;
        private readonly BiomeDef[] exterior;
        private BiomeDef[] second;
        private readonly int widthX, widthZ, domainW;
        public readonly List<BiomeDef> biomes;
        private TransitionBiomes(Frame fr, BiomeDef[] grid, List<BiomeDef> found, int wx, int wz, int seed)
        {
            frame = fr; cells = grid; biomes = found; widthX = wx; widthZ = wz;
            domainW = fr.sizeX + 2 * wx;
            exterior = BuildExterior(seed);
        }
        public BiomeDef At(int x, int z)
        {
            if (frame.Contains(x, z)) return cells[z * frame.sizeX + x];
            if (x >= -widthX && x < frame.sizeX + widthX && z >= -widthZ && z < frame.sizeZ + widthZ)
                return exterior[(z + widthZ) * domainW + x + widthX];
            return cells[Mathf.Clamp(z, 0, frame.sizeZ - 1) * frame.sizeX + Mathf.Clamp(x, 0, frame.sizeX - 1)];
        }
        public BiomeDef AtIndex(int i) => cells[i];

        public BiomeDef Second(int x, int z) => frame.Contains(x, z) ? null : second[(z + widthZ) * domainW + x + widthX];

        public void SetExterior(int x, int z, BiomeDef b)
        {
            if (!frame.Contains(x, z)) exterior[(z + widthZ) * domainW + x + widthX] = b;
        }
        public static TransitionBiomes Capture(Map map, Frame fr, int widthX, int widthZ, int seed)
        {
            if (!ModsConfig.IsActive("m00nl1ght.geologicallandforms.biometransitions")) return null;

            Func<IntVec3, BiomeDef> read = null;
            Type type = GenTypes.GetTypeInAnyAssembly("GeologicalLandforms.BiomeGrid");
            var grid = type == null ? null : map.GetComponent(type);
            var enabled = type == null ? null : AccessTools.Property(type, "Enabled");
            var at = type == null ? null : AccessTools.Method(type, "BiomeAt", new[] { typeof(IntVec3) });
            if (grid != null && enabled != null && at != null && (bool)enabled.GetValue(grid))
                read = (Func<IntVec3, BiomeDef>)Delegate.CreateDelegate(typeof(Func<IntVec3, BiomeDef>), grid, at);
            if (read == null && map.MixedBiomeComp != null && map.MixedBiomeComp.IsMixedBiome)
                read = map.MixedBiomeComp.GetBiomeAt;
            if (read == null) return null;
            BiomeDef first = read(fr.Cell(0, 0));
            if (first == null) return null;
            bool mixed = false;
            for (int z = 0; z < fr.sizeZ && !mixed; z++)
                for (int x = 0; x < fr.sizeX; x++)
                {
                    BiomeDef b = read(fr.Cell(x, z));
                    if (b != null && b != first) { mixed = true; break; }
                }
            if (!mixed) return null;
            var cells = new BiomeDef[fr.sizeX * fr.sizeZ];
            var found = new List<BiomeDef>();
            for (int i = 0; i < cells.Length; i++)
            {
                BiomeDef b = read(fr.Cell(i % fr.sizeX, i / fr.sizeX)) ?? first;
                cells[i] = b;
                if (!found.Contains(b)) found.Add(b);
            }
            return new TransitionBiomes(fr, cells, found, widthX, widthZ, seed);
        }

        private BiomeDef[] BuildExterior(int seed)
        {
            int fw = frame.sizeX, fh = frame.sizeZ, dh = fh + 2 * widthZ;
            var result = new BiomeDef[domainW * dh];
            var best = new float[result.Length];
            var next = new float[result.Length];
            second = new BiomeDef[result.Length];
            for (int i = 0; i < best.Length; i++) best[i] = next[i] = float.NegativeInfinity;
            for (int k = 0; k < biomes.Count; k++)
            {
                var mask = new bool[cells.Length];
                for (int i = 0; i < mask.Length; i++) mask[i] = cells[i] == biomes[k];
                float[] signed = FieldOps.Signed(mask, fw, fh, 48f);
                var fit = new EdgeExtrapolator(signed, null, fw, fh, 14f, 1f);
                float runTotal = 0f; int runs = 0;
                for (int row = 0; row < Mathf.Min(32, fh); row += 4)
                    for (int side = 0; side < 2; side++)
                    {
                        int zz = side == 0 ? row : fh - 1 - row, run = 0;
                        for (int xx = 0; xx <= fw; xx++)
                        {
                            if (xx < fw && mask[zz * fw + xx]) run++;
                            else if (run > 0) { runTotal += Mathf.Min(run, 96); runs++; run = 0; }
                        }
                    }
                float scale = Mathf.Clamp(runs > 0 ? runTotal / runs : 38f, 16f, 64f);
                for (int z = -widthZ; z < fh + widthZ; z++)
                    for (int x = -widthX; x < fw + widthX; x++)
                    {
                        if (frame.Contains(x, z)) continue;
                        int px = Mathf.Clamp(x, 0, fw - 1), pz = Mathf.Clamp(z, 0, fh - 1);
                        float anchor = signed[pz * fw + px];
                        float near, d;
                        if (Mathf.Abs(anchor) >= 32f)
                        {
                            near = anchor;
                            float ddx = x - px, ddz = z - pz;
                            d = Mathf.Sqrt(ddx * ddx + ddz * ddz);
                        }
                        else
                        {
                            float projected = fit.Eval(x, z, out d);
                            float edgeFit = fit.Eval(px, pz, out _);
                            float reach = 48f * (1f - Mathf.Exp(-d / 48f));
                            float bend = (Noise.Natural(x / scale, z / scale, seed + 713 + 101 * k) -
                                          Noise.Natural(px / scale, pz / scale, seed + 713 + 101 * k)) * (scale * 0.3f);
                            near = anchor + (projected - edgeFit) * reach / d + bend;
                        }
                        float score = near;
                        if (farField)
                        {
                            float wf = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(6f, 28f, d));
                            if (wf > 0f) score = Mathf.Lerp(near, Mirrored(signed, x, z, d, seed + 719 + 101 * k), wf);
                        }
                        int j = (z + widthZ) * domainW + x + widthX;
                        if (score > best[j]) { next[j] = best[j]; second[j] = result[j]; best[j] = score; result[j] = biomes[k]; }
                        else if (score > next[j]) { next[j] = score; second[j] = biomes[k]; }
                    }
            }
            return result;
        }

        public static bool farField = true;

        private float Mirrored(float[] signed, int x, int z, float d, int seed)
        {
            int fw = frame.sizeX, fh = frame.sizeZ;
            float amp = Mathf.Min(d * 0.45f, 28f);
            float wx = (Noise.Natural(x * 0.018f, z * 0.018f, seed) - 0.5f) * 2f * amp;
            float wz = (Noise.Natural(x * 0.018f + 41.3f, z * 0.018f - 17.9f, seed + 1) - 0.5f) * 2f * amp;
            int mx = Generator.Reflect(Mathf.RoundToInt(x + wx), fw), mz = Generator.Reflect(Mathf.RoundToInt(z + wz), fh);
            return signed[mz * fw + mx];
        }
    }
}
