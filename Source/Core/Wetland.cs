using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        private const byte WetNone = 0, WetLand = 1, WetWater = 2;
        private const int WetWindow = 24;

        public static byte WetKind(TerrainDef t)
        {
            if (t == null) return WetNone;
            if (t.IsWater) return !t.IsRiver && t.tags != null && t.tags.Contains("WaterMarshy") ? WetWater : WetNone;
            if (t.driesTo != null && t.driesTo.fertility > 0f && t.designationCategory == null && !t.defName.Contains("Sand")) return WetLand;
            return WetNone;
        }

        private class WetModel
        {
            public float frameWet, frameWaterShare, frameMudShare;
            public TerrainDef marsh, mud, marshy;
            public float[][] wet, waterShare, mudShare;
        }

        public static bool lakeMarsh = true;
        public static string lastLakeMarshInfo = "";
        public static int lastWetChanged, lastWetCells;

        private sealed class LakeMarshProfile
        {
            public TerrainDef marshDef;
            public int biomeCells, biomeMarsh;
            public int freshCells, openShore, marshShore, totalShore, marshLakeArea, totalLakeArea, totalMarsh, connMarsh;
            public int realLakeArea, realMarshLakeArea, marshLakeOpenShore, marshLakeMarshShore;
            public float marshLakeFrac, marshLakeShoreShare, connectedMarshFrac;
            public float collarQ25, collarMed, collarQ75;
            public readonly Dictionary<TerrainDef, int> marshDefCounts = new Dictionary<TerrainDef, int>();
            public readonly List<float> outerWidths = new List<float>();

            public bool Active => marshDef != null && openShore >= 12 && marshShore > 0 && marshLakeShoreShare >= 0.20f && marshLakeFrac >= 0.15f;

            public void FinalizeProfile(TerrainDef fallbackMarsh)
            {
                int bestN = -1;
                foreach (var kv in marshDefCounts)
                {
                    if (kv.Value > bestN || (kv.Value == bestN && string.CompareOrdinal(kv.Key.defName, marshDef?.defName) < 0))
                    {
                        bestN = kv.Value;
                        marshDef = kv.Key;
                    }
                }
                if (marshDef == null) marshDef = fallbackMarsh;

                int useTotal = realLakeArea > 0 ? realLakeArea : totalLakeArea;
                int useMarsh = realLakeArea > 0 ? realMarshLakeArea : marshLakeArea;
                marshLakeFrac = useTotal > 0 ? useMarsh / (float)useTotal : 0f;
                marshLakeShoreShare = marshLakeOpenShore > 0 ? marshLakeMarshShore / (float)marshLakeOpenShore : 0f;
                connectedMarshFrac = totalMarsh > 0 ? connMarsh / (float)totalMarsh : 0f;

                if (outerWidths.Count >= 8)
                {
                    outerWidths.Sort();
                    float q25 = outerWidths[Mathf.Clamp(Mathf.RoundToInt(0.25f * (outerWidths.Count - 1)), 0, outerWidths.Count - 1)];
                    float med = outerWidths[Mathf.Clamp(Mathf.RoundToInt(0.50f * (outerWidths.Count - 1)), 0, outerWidths.Count - 1)];
                    float q75 = outerWidths[Mathf.Clamp(Mathf.RoundToInt(0.75f * (outerWidths.Count - 1)), 0, outerWidths.Count - 1)];
                    collarQ25 = Mathf.Clamp(q25, 1.5f, 16f);
                    collarMed = Mathf.Clamp(med, Mathf.Max(2f, collarQ25), 20f);
                    collarQ75 = Mathf.Clamp(q75, Mathf.Max(collarMed + 1f, collarMed * 1.15f), 28f);
                }
                else
                {
                    float med = Mathf.Clamp(connMarsh / Mathf.Max(1f, (float)marshShore), 2f, 14f);
                    collarQ25 = Mathf.Clamp(0.65f * med, 1.5f, 16f);
                    collarMed = Mathf.Clamp(med, Mathf.Max(2f, collarQ25), 20f);
                    collarQ75 = Mathf.Clamp(1.45f * med, Mathf.Max(collarMed + 1f, collarMed * 1.15f), 28f);
                }
            }

            public void CopyMetricsFrom(LakeMarshProfile src)
            {
                marshDef = marshDef ?? src.marshDef;
                freshCells = src.freshCells;
                openShore = src.openShore;
                marshShore = src.marshShore;
                totalShore = src.totalShore;
                marshLakeArea = src.marshLakeArea;
                totalLakeArea = src.totalLakeArea;
                realLakeArea = src.realLakeArea;
                realMarshLakeArea = src.realMarshLakeArea;
                marshLakeOpenShore = src.marshLakeOpenShore;
                marshLakeMarshShore = src.marshLakeMarshShore;
                totalMarsh = src.totalMarsh;
                connMarsh = src.connMarsh;
                marshLakeFrac = src.marshLakeFrac;
                marshLakeShoreShare = src.marshLakeShoreShare;
                connectedMarshFrac = src.connectedMarshFrac;
                collarQ25 = src.collarQ25;
                collarMed = src.collarMed;
                collarQ75 = src.collarQ75;
            }
        }

        private sealed class LakeCollarSpec
        {
            public float targetShoreShare;
            public float sizeFactor;
            public LakeMarshProfile profile;
        }

        private static void Wetland(Ctx cx)
        {
            Frame fr = cx.fr;
            Snapshot snap = cx.snap;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            lastWetChanged = 0; lastWetCells = 0;
            lastLakeMarshInfo = "";

            var kind = new byte[fn];
            TerrainDef[] terr = cx.water.frame;
            ThingDef[] frameRock = FrameRock(cx);
            var valid = new bool[fn];
            var open = new bool[fn];
            var kindCount = new Dictionary<TerrainDef, int>();
            int wetN = 0, eligibleN = 0;
            for (int i = 0; i < fn; i++)
            {
                TerrainDef t = terr[i];
                if (frameRock[i] != null) continue;
                kind[i] = WetKind(t);
                if (t != null && t.IsWater && kind[i] == WetNone) { open[i] = true; continue; }
                valid[i] = true;
                eligibleN++;
                if (kind[i] != WetNone) { wetN++; kindCount[t] = kindCount.TryGetValue(t) + 1; }
            }
            if (wetN == 0) { lastLakeMarshInfo = "no wetland"; return; }

            var model = new WetModel { frameWet = eligibleN > 0 ? wetN / (float)eligibleN : 0f };
            int waterN = 0, mudN = 0;
            int bestMarsh = 0, bestMud = 0, bestMarshy = 0;
            foreach (var kv in kindCount)
            {
                byte k = WetKind(kv.Key);
                if (k == WetWater) { waterN += kv.Value; if (kv.Value > bestMarsh) { bestMarsh = kv.Value; model.marsh = kv.Key; } }
                else if (kv.Key.tags != null && kv.Key.tags.Contains("Mud")) { mudN += kv.Value; if (kv.Value > bestMud) { bestMud = kv.Value; model.mud = kv.Key; } }
                else if (kv.Value > bestMarshy) { bestMarshy = kv.Value; model.marshy = kv.Key; }
            }
            model.frameWaterShare = waterN / (float)wetN;
            model.frameMudShare = wetN - waterN > 0 ? mudN / (float)(wetN - waterN) : 0f;

            bool hasWetLand = model.marshy != null || model.mud != null;
            bool mixed = model.marsh != null && hasWetLand;

            var wetMask = new bool[fw * fh];
            for (int i = 0; i < wetMask.Length; i++) wetMask[i] = kind[i] != WetNone;
            float thickWet = MeasureLobeThickness(wetMask, fw, fh);
            float thickWater = mixed ? MeasureLobeThickness(BuildWaterMask(kind), fw, fh) : thickWet;

            model.wet = new float[4][]; model.waterShare = new float[4][]; model.mudShare = new float[4][];
            int depth = Mathf.Min(WetWindow, Mathf.Min(fw, fh) / 2);
            for (int s = 0; s < 4; s++)
            {
                Side sd = cx.sides[s];
                var colE = new float[sd.len]; var colW = new float[sd.len]; var colA = new float[sd.len]; var colM = new float[sd.len];
                for (int t = 0; t < sd.len; t++)
                    for (int k = 0; k < depth; k++)
                    {
                        IntVec3 c = BandCell(fr, s, t, k);
                        int i = (c.z - fr.originZ) * fw + c.x;
                        if (i < 0 || i >= kind.Length || !valid[i]) continue;
                        colE[t]++;
                        if (kind[i] == WetWater) { colA[t]++; colW[t]++; }
                        else if (kind[i] == WetLand) { colA[t]++; if (terr[i].tags != null && terr[i].tags.Contains("Mud")) colM[t]++; }
                    }
                model.wet[s] = new float[sd.len]; model.waterShare[s] = new float[sd.len]; model.mudShare[s] = new float[sd.len];
                const float Prior = 40f;
                for (int t = 0; t < sd.len; t++)
                {
                    float e = 0f, a = 0f, w = 0f, m = 0f;
                    for (int d = -12; d <= 12; d++)
                    {
                        int u = Reflect(t + d, sd.len);
                        e += colE[u]; a += colA[u]; w += colW[u]; m += colM[u];
                    }
                    model.wet[s][t] = (a + Prior * model.frameWet) / (e + Prior);
                    model.waterShare[s][t] = (w + 4f * model.frameWaterShare) / (a + 4f);
                    model.mudShare[s][t] = (m + 4f * model.frameMudShare) / (a - w + 4f);
                }
            }

            var dryBg = new Surf[4][];
            for (int s = 0; s < 4; s++) dryBg[s] = Nearest(cx.sides[s], sf => ClassOf(sf) == Land && !cx.rough.Contains(sf.terrain) && WetKind(sf.terrain) == WetNone && WetConvertible(sf.terrain, cx.rough));

            float[] sdfWet = SignedValid(wetMask, valid, fw, fh, 24f);
            var extWet = new EdgeExtrapolator(sdfWet, valid, fw, fh, 7f, 1f, anchorEdge: true);
            EdgeExtrapolator extWater = null;
            if (mixed)
            {
                float[] sdfWater = SignedValid(BuildWaterMask(kind), valid, fw, fh, 20f);
                extWater = new EdgeExtrapolator(sdfWater, valid, fw, fh, 7f, 1f, anchorEdge: true);
            }

            int[] nearComp = null;
            int[] bfsDist = null;
            float[] dFresh = null;
            bool[] clearGuard = null;
            List<LakeCollarSpec> collarSpecs = null;
            LakeMarshProfile globalLakeProf = null;
            Dictionary<BiomeDef, LakeMarshProfile> biomeLakeProfs = null;
            bool anyLakeMarshActive = false;
            if (lakeMarsh)
            {
                BuildLakeMarshField(cx, terr, frameRock, model,
                    out globalLakeProf, out biomeLakeProfs, out anyLakeMarshActive,
                    out collarSpecs, out nearComp, out bfsDist, out dFresh, out clearGuard);
            }

            float freq = Mathf.Clamp(0.62f / Mathf.Max(4f, thickWet), 0.055f, 0.095f);
            float lWet = Mathf.Clamp(thickWet * 1.15f, 6f, 15f);
            float lWat = Mathf.Clamp(thickWater * 1.15f, 6f, 14f);
            float toCells = 1f / Mathf.Max(0.01f, freq * 1.3f);

            int dw = snap.DomainW, n = dw * snap.DomainH, wdx = snap.widthX, wdz = snap.widthZ;
            var cand = new List<int>();
            var candCollarOnly = new List<bool>();
            var rank1 = new List<float>();
            var rank2 = new List<float>();
            for (int z = -wdz; z < snap.sizeZ + wdz; z++)
                for (int x = -wdx; x < snap.sizeX + wdx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0;
                    int dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
                    if (Mathf.Max(dx, dz) <= 1) continue;
                    int i = snap.Index(x, z);
                    if (snap.feature[i] != 0 || snap.rock[i] != 0 || cx.cls[i] == Rock) continue;
                    TerrainDef cur = TerrainOf(snap, i);
                    byte k = WetKind(cur);
                    bool inCollar = nearComp != null && nearComp[i] >= 0 && !clearGuard[i];
                    bool collarOnly = false;
                    if (cx.cls[i] == Water)
                    {
                        if (k != WetWater) continue;
                    }
                    else
                    {
                        bool wetOk = k == WetLand || (!cx.rough.Contains(cur) && WetConvertible(cur, cx.rough));
                        bool collarOk = inCollar && !cx.rough.Contains(cur) && LakeCollarConvertible(cur, cx.rough);
                        if (!wetOk && !collarOk) continue;
                        collarOnly = !wetOk;
                    }
                    cand.Add(i);
                    candCollarOnly.Add(collarOnly);
                    rank1.Add(Noise.Natural(x * freq, z * freq, cx.seed + 201) * 0.96f + Noise.Hash(x, z, cx.seed + 203) * 0.04f);
                    rank2.Add(Noise.Natural(x * 0.09f, z * 0.09f, cx.seed + 207));
                }
            if (cand.Count == 0) return;

            float[] s1 = rank1.ToArray(); System.Array.Sort(s1);
            float[] s2 = rank2.ToArray(); System.Array.Sort(s2);

            int nc = cand.Count;
            var phiNear = new float[nc];
            var phiFar = new float[nc];
            var wnArr = new float[nc];
            var u1Arr = new float[nc];
            var u2Arr = new float[nc];
            var bgArr = new float[nc];
            var wsArr = new float[nc];
            var msArr = new float[nc];
            var collarHit = new bool[nc];
            TerrainDef[] collarMarshDef = anyLakeMarshActive && collarSpecs != null && collarSpecs.Count > 0 ? new TerrainDef[n] : null;
            bool anyCollarHit = false;
            int collarCells = 0;
            double targetWet = 0.0;

            for (int c = 0; c < nc; c++)
            {
                int i = cand[c], x = i % dw - wdx, z = i / dw - wdz;
                int dx = x < 0 ? -x : x >= snap.sizeX ? x - snap.sizeX + 1 : 0;
                int dz = z < 0 ? -z : z >= snap.sizeZ ? z - snap.sizeZ + 1 : 0;
                int depthOut = Mathf.Max(dx, dz);

                float u1 = Mathf.Max(0f, System.Array.BinarySearch(s1, rank1[c])) / s1.Length;
                float u2 = Mathf.Max(0f, System.Array.BinarySearch(s2, rank2[c])) / s2.Length;
                u1Arr[c] = u1; u2Arr[c] = u2;

                if (collarMarshDef != null && nearComp[i] >= 0 && !clearGuard[i])
                {
                    LakeCollarSpec spec = collarSpecs[nearComp[i]];
                    LakeMarshProfile cProf = spec.profile;
                    float effDist = Mathf.Max(dFresh[i], bfsDist[i] * 0.7071f);
                    float lobe = Mathf.Clamp01((Noise.Natural(x * 0.032f, z * 0.032f, cx.seed + 631) - 0.5f) * 2.6f + 0.5f);
                    float med = Mathf.Clamp01((Noise.Natural(x * 0.075f, z * 0.075f, cx.seed + 641) - 0.5f) * 2.6f + 0.5f);
                    float fine = (Noise.Fbm(x * 0.16f, z * 0.16f, cx.seed + 653) - 0.5f) * 2.4f;
                    float shape = 0.65f * lobe + 0.35f * med;
                    float wLow = Mathf.Max(2.0f, cProf.collarQ25 * 0.45f) * spec.sizeFactor;
                    float wMid = cProf.collarMed * spec.sizeFactor;
                    float wHigh = cProf.collarQ75 * 1.45f * spec.sizeFactor;
                    float baseW = shape < 0.5f ? Mathf.Lerp(wLow, wMid, shape * 2f) : Mathf.Lerp(wMid, wHigh, (shape - 0.5f) * 2f);
                    float gate = spec.targetShoreShare >= 0.95f
                        ? 1f
                        : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f - spec.targetShoreShare - 0.08f, 1f - spec.targetShoreShare + 0.14f, shape));
                    float width = gate * Mathf.Max(0f, baseW + fine);
                    if (effDist <= width)
                    {
                        collarHit[c] = true;
                        collarMarshDef[i] = cProf.marshDef;
                        anyCollarHit = true;
                        collarCells++;
                    }
                }

                if (candCollarOnly[c]) continue;

                float bg, waterShare, mudShare;
                if (dx == 0)
                {
                    int side = z < 0 ? 0 : 1, ti = Mathf.Clamp(x, 0, cx.sides[side].len - 1);
                    bg = model.wet[side][ti]; waterShare = model.waterShare[side][ti]; mudShare = model.mudShare[side][ti];
                }
                else if (dz == 0)
                {
                    int side = x < 0 ? 2 : 3, ti = Mathf.Clamp(z, 0, cx.sides[side].len - 1);
                    bg = model.wet[side][ti]; waterShare = model.waterShare[side][ti]; mudShare = model.mudShare[side][ti];
                }
                else
                {
                    float wz = Mathf.SmoothStep(0f, 1f, Mathf.Atan2(dz, dx) / (Mathf.PI * 0.5f));
                    int szId = z < 0 ? 0 : 1, sxId = x < 0 ? 2 : 3;
                    int tz = Mathf.Clamp(x, 0, cx.sides[szId].len - 1), tx = Mathf.Clamp(z, 0, cx.sides[sxId].len - 1);
                    bg = Mathf.Lerp(model.wet[sxId][tx], model.wet[szId][tz], wz);
                    waterShare = Mathf.Lerp(model.waterShare[sxId][tx], model.waterShare[szId][tz], wz);
                    mudShare = Mathf.Lerp(model.mudShare[sxId][tx], model.mudShare[szId][tz], wz);
                }

                float farB = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 48f, depthOut));
                bg = Mathf.Lerp(bg, model.frameWet, farB);
                waterShare = Mathf.Lerp(waterShare, model.frameWaterShare, farB);
                mudShare = Mathf.Lerp(mudShare, model.frameMudShare, farB);
                if (anyLakeMarshActive && hasWetLand && model.marsh != null)
                {
                    LakeMarshProfile localProf = cx.biomes != null && biomeLakeProfs != null && biomeLakeProfs.TryGetValue(cx.biomes.At(x, z), out var bp)
                        ? bp
                        : globalLakeProf;
                    if (localProf != null && localProf.Active)
                    {
                        float far = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 28f, depthOut));
                        float marshKeep = 1f - far * localProf.connectedMarshFrac * 0.85f;
                        float bgMarsh = bg * waterShare * marshKeep;
                        float bgLand = bg * (1f - waterShare);
                        float adjBg = bgLand + bgMarsh;
                        waterShare = adjBg > 1e-4f ? bgMarsh / adjBg : 0f;
                    }
                }
                bgArr[c] = bg; wsArr[c] = waterShare; msArr[c] = mudShare;
                targetWet += bg;

                float pn = extWet.Eval(x, z, out float ed);
                float mt = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 8f, ed));
                pn += (Noise.Natural(x * 0.08f, z * 0.08f, cx.seed + 211) - 0.5f) * 3.5f * mt;
                phiNear[c] = pn;
                phiFar[c] = (bg - u1) * toCells;
                wnArr[c] = Mathf.Exp(-(ed / lWet) * (ed / lWet));
            }

            float span = anyCollarHit ? toCells * 0.75f : toCells * 0.25f;
            float lo = -span, hi = span;
            for (int it = 0; it < 22; it++)
            {
                float mid = 0.5f * (lo + hi);
                int cnt = 0;
                for (int c = 0; c < nc; c++)
                    if (collarHit[c] || (!candCollarOnly[c] && wnArr[c] * phiNear[c] + (1f - wnArr[c]) * (phiFar[c] + mid) > 0f)) cnt++;
                if (cnt < targetWet) lo = mid; else hi = mid;
            }
            float offWet = 0.5f * (lo + hi);

            var newKind = new byte[n];
            var isCand = new bool[n];
            for (int c = 0; c < nc; c++)
            {
                int i = cand[c], x = i % dw - wdx, z = i / dw - wdz;
                isCand[i] = true;
                if (collarHit[c])
                {
                    newKind[i] = WetWater;
                    continue;
                }
                if (candCollarOnly[c])
                {
                    newKind[i] = WetNone;
                    continue;
                }
                if (wnArr[c] * phiNear[c] + (1f - wnArr[c]) * (phiFar[c] + offWet) <= 0f)
                {
                    newKind[i] = WetNone;
                    continue;
                }
                if (!hasWetLand)
                {
                    newKind[i] = model.marsh != null ? WetWater : WetNone;
                    continue;
                }
                if (model.marsh == null)
                {
                    newKind[i] = (byte)(u2Arr[c] < msArr[c] && model.mud != null ? 3 : model.marshy != null ? 1 : 3);
                    continue;
                }

                float pnm = extWater.Eval(x, z, out float edw);
                float mtw = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 8f, edw));
                pnm += (Noise.Natural(x * 0.09f, z * 0.09f, cx.seed + 217) - 0.5f) * 3.0f * mtw;
                float pfm = (bgArr[c] * wsArr[c] - u1Arr[c]) * toCells;
                float wnw = Mathf.Exp(-(edw / lWat) * (edw / lWat));
                if (wnw * pnm + (1f - wnw) * pfm > 0f)
                    newKind[i] = WetWater;
                else
                    newKind[i] = (byte)(u2Arr[c] < msArr[c] && model.mud != null ? 3 : model.marshy != null ? 1 : 3);
            }

            if (anyLakeMarshActive) lastLakeMarshInfo += $", collarCells={collarCells}";

            byte KindForClean(int j) => KindOfFixed(snap, j, waterAsMarsh: true);
            byte KindForMajority(int j) => KindOfFixed(snap, j, waterAsMarsh: anyLakeMarshActive);

            Majority(snap, isCand, newKind, KindForMajority);
            byte wetLandFill = model.marshy != null ? (byte)1 : model.mud != null ? (byte)3 : WetWater;
            byte marshSpeckTo = model.marshy != null ? (byte)1 : model.mud != null ? (byte)3 : WetNone;
            CleanWet(snap, isCand, newKind, k => k != WetNone, 6, WetNone, KindForClean);
            CleanWet(snap, isCand, newKind, k => k == WetNone, 4, wetLandFill, KindForClean);
            CleanWet(snap, isCand, newKind, k => k == WetWater, 3, marshSpeckTo, KindForClean);

            foreach (int i in cand)
            {
                TerrainDef cur = TerrainOf(snap, i);
                TerrainDef to;
                switch (newKind[i])
                {
                    case WetWater: to = (collarMarshDef != null && collarMarshDef[i] != null) ? collarMarshDef[i] : model.marsh; break;
                    case 1: to = model.marshy ?? model.mud; break;
                    case 3: to = model.mud ?? model.marshy; break;
                    default:
                        if (WetKind(cur) == WetNone) continue;
                        to = dryBg[cx.srcSide[i]][Mathf.Clamp(Mathf.RoundToInt(cx.srcT[i]), 0, cx.sides[cx.srcSide[i]].len - 1)].terrain;
                        break;
                }
                if (newKind[i] != WetNone) lastWetCells++;
                if (to == null || to == cur || to.IsWater && !cx.water.Supported(to)) continue;
                snap.terrain[i] = snap.TerrainIndexFor(to);
                cx.cls[i] = to.IsWater ? Water : Land;
                snap.rock[i] = 0;
                snap.flowX[i] = 0; snap.flowZ[i] = 0;
                lastWetChanged++;
            }
        }

        private static void BuildLakeMarshField(
            Ctx cx, TerrainDef[] terr, ThingDef[] frameRock, WetModel model,
            out LakeMarshProfile globalProf, out Dictionary<BiomeDef, LakeMarshProfile> biomeProfs, out bool anyActive,
            out List<LakeCollarSpec> specs, out int[] nearComp, out int[] bfsDist, out float[] dFresh, out bool[] clearGuard)
        {
            Frame fr = cx.fr;
            Snapshot snap = cx.snap;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            int dw = snap.DomainW, dh = snap.DomainH, n = dw * dh;

            globalProf = new LakeMarshProfile();
            biomeProfs = cx.biomes != null ? new Dictionary<BiomeDef, LakeMarshProfile>() : null;
            if (biomeProfs != null)
                foreach (BiomeDef b in cx.biomes.biomes) biomeProfs[b] = new LakeMarshProfile();

            var fam = new byte[fn];
            var hostFreshMask = new bool[fn];
            var hostFreshComp = new int[fn];
            int hostFreshCount = 0, hostMarshCount = 0;
            for (int i = 0; i < fn; i++)
            {
                hostFreshComp[i] = -1;
                fam[i] = WaterFamily(terr[i]);
                if (fam[i] == Fresh) { hostFreshMask[i] = true; hostFreshCount++; }
                else if (fam[i] == Marsh) hostMarshCount++;
                globalProf.totalMarsh += fam[i] == Marsh ? 1 : 0;
                if (biomeProfs != null)
                {
                    LakeMarshProfile bp = biomeProfs[cx.biomes.AtIndex(i)];
                    bp.biomeCells++;
                    if (fam[i] == Marsh) { bp.biomeMarsh++; bp.totalMarsh++; }
                }
            }

            var hostCompOpenShore = new List<int>();
            var hostCompMarshShare = new List<float>();
            var hostCompCells = new List<List<int>>();
            var q = new Queue<int>();
            for (int start = 0; start < fn; start++)
            {
                if (fam[start] != Fresh || hostFreshComp[start] >= 0) continue;
                int id = hostCompCells.Count;
                var cells = new List<int>();
                int mc = 0, rk = 0, ow = 0, land = 0;
                var marshDefs = new Dictionary<TerrainDef, int>();
                var biomeCounts = biomeProfs != null ? new Dictionary<BiomeDef, int>() : null;
                hostFreshComp[start] = id;
                q.Enqueue(start);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(), x = cur % fw, z = cur / fw;
                    cells.Add(cur);
                    if (biomeCounts != null)
                    {
                        BiomeDef b = cx.biomes.AtIndex(cur);
                        biomeCounts[b] = biomeCounts.TryGetValue(b) + 1;
                    }
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (fam[j] == Fresh)
                        {
                            if (hostFreshComp[j] < 0) { hostFreshComp[j] = id; q.Enqueue(j); }
                            continue;
                        }
                        if (fam[j] == Marsh) { mc++; marshDefs[terr[j]] = marshDefs.TryGetValue(terr[j]) + 1; }
                        else if (frameRock[j] != null || cx.rough.Contains(terr[j])) rk++;
                        else if (fam[j] == Moving || fam[j] == Ocean) ow++;
                        else land++;
                    }
                }
                int area = cells.Count, open = mc + land, total = open + rk + ow;
                float share = open > 0 ? mc / (float)open : 0f;
                bool isMarshLake = mc > 0 && open > 0 && (mc >= 0.35f * open || mc >= total - mc);
                hostCompCells.Add(cells);
                hostCompOpenShore.Add(open);
                hostCompMarshShare.Add(share);

                BiomeDef domBiome = null;
                if (biomeCounts != null)
                {
                    int bestB = -1;
                    foreach (var kv in biomeCounts) if (kv.Value > bestB) { bestB = kv.Value; domBiome = kv.Key; }
                }

                void Accum(LakeMarshProfile pr)
                {
                    pr.freshCells += area;
                    pr.openShore += open;
                    pr.marshShore += mc;
                    pr.totalShore += total;
                    pr.totalLakeArea += area;
                    if (isMarshLake)
                    {
                        pr.marshLakeArea += area;
                        pr.marshLakeOpenShore += open;
                        pr.marshLakeMarshShore += mc;
                    }
                    if (area >= Mountains.MinArea)
                    {
                        pr.realLakeArea += area;
                        if (isMarshLake) pr.realMarshLakeArea += area;
                    }
                    foreach (var kv in marshDefs) pr.marshDefCounts[kv.Key] = pr.marshDefCounts.TryGetValue(kv.Key) + kv.Value;
                }
                Accum(globalProf);
                if (domBiome != null && biomeProfs.TryGetValue(domBiome, out var bProf)) Accum(bProf);
            }

            if (hostFreshCount > 0 && hostMarshCount > 0)
            {
                float[] hostFreshDist = FieldOps.Distance(hostFreshMask, fw, fh);
                var connMarshMask = new bool[fn];
                q.Clear();
                for (int i = 0; i < fn; i++)
                    if (hostFreshMask[i]) q.Enqueue(i);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(), x = cur % fw, z = cur / fw;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (connMarshMask[j] || fam[j] != Marsh) continue;
                        connMarshMask[j] = true;
                        q.Enqueue(j);
                    }
                }
                for (int i = 0; i < fn; i++)
                {
                    if (!connMarshMask[i]) continue;
                    globalProf.connMarsh++;
                    if (biomeProfs != null) biomeProfs[cx.biomes.AtIndex(i)].connMarsh++;
                    int x = i % fw, z = i / fw;
                    bool isOuter = false;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (fam[j] != Fresh && fam[j] != Marsh && frameRock[j] == null && !cx.rough.Contains(terr[j])) { isOuter = true; break; }
                    }
                    if (isOuter)
                    {
                        globalProf.outerWidths.Add(hostFreshDist[i]);
                        if (biomeProfs != null) biomeProfs[cx.biomes.AtIndex(i)].outerWidths.Add(hostFreshDist[i]);
                    }
                }
            }

            globalProf.FinalizeProfile(model.marsh);
            anyActive = globalProf.Active;
            if (biomeProfs != null)
            {
                foreach (var kv in biomeProfs)
                {
                    LakeMarshProfile bp = kv.Value;
                    bp.FinalizeProfile(model.marsh);
                    if (bp.biomeCells >= 200 && bp.biomeMarsh == 0)
                    {
                        bp.marshLakeFrac = 0f;
                        bp.marshLakeShoreShare = 0f;
                        bp.marshDef = null;
                    }
                    else if (bp.openShore < 12 && bp.biomeMarsh > 0)
                    {
                        bp.CopyMetricsFrom(globalProf);
                    }
                    if (bp.Active) anyActive = true;
                }
            }

            specs = null;
            nearComp = null;
            bfsDist = null;
            dFresh = null;
            clearGuard = null;
            if (!anyActive)
            {
                lastLakeMarshInfo = $"inactive (fresh {globalProf.freshCells}, marshLake {globalProf.marshLakeFrac * 100f:F0}%, shoreShare {globalProf.marshLakeShoreShare * 100f:F0}%)";
                return;
            }

            var collarSeed = new bool[n];
            var compIdOfCell = new int[n];
            for (int i = 0; i < n; i++) compIdOfCell[i] = -1;
            clearGuard = new bool[n];
            specs = new List<LakeCollarSpec>();

            var seenExt = new bool[n];
            var extCells = new List<int>();
            var touchedHost = new Dictionary<int, int>();
            int contCount = 0, detMarshCount = 0, detClearCount = 0;
            for (int z0 = -snap.widthZ; z0 < snap.sizeZ + snap.widthZ; z0++)
                for (int x0 = -snap.widthX; x0 < snap.sizeX + snap.widthX; x0++)
                {
                    if (snap.InMap(x0, z0)) continue;
                    int s = snap.Index(x0, z0);
                    if (seenExt[s] || snap.feature[s] != 0 || WaterFamily(TerrainOf(snap, s)) != Fresh) continue;
                    extCells.Clear();
                    touchedHost.Clear();
                    double sumX = 0.0, sumZ = 0.0;
                    var extBiomeCounts = biomeProfs != null ? new Dictionary<BiomeDef, int>() : null;
                    seenExt[s] = true;
                    q.Clear();
                    q.Enqueue(s);
                    while (q.Count > 0)
                    {
                        int cur = q.Dequeue();
                        extCells.Add(cur);
                        int x = snap.LocalX(cur), z = snap.LocalZ(cur);
                        sumX += x; sumZ += z;
                        if (extBiomeCounts != null)
                        {
                            BiomeDef b = cx.biomes.At(x, z);
                            extBiomeCounts[b] = extBiomeCounts.TryGetValue(b) + 1;
                        }
                        for (int d = 0; d < 4; d++)
                        {
                            IntVec3 o = GenAdj.CardinalDirections[d];
                            int nx = x + o.x, nz = z + o.z;
                            if (!snap.InDomain(nx, nz)) continue;
                            if (snap.InMap(nx, nz))
                            {
                                int fi = nz * fw + nx;
                                int hId = hostFreshComp[fi];
                                if (hId >= 0) touchedHost[hId] = touchedHost.TryGetValue(hId) + 1;
                                continue;
                            }
                            int j = snap.Index(nx, nz);
                            if (seenExt[j] || snap.feature[j] != 0 || WaterFamily(TerrainOf(snap, j)) != Fresh) continue;
                            seenExt[j] = true;
                            q.Enqueue(j);
                        }
                    }

                    LakeMarshProfile prof = globalProf;
                    if (extBiomeCounts != null)
                    {
                        BiomeDef dom = null; int bestB = -1;
                        foreach (var kv in extBiomeCounts) if (kv.Value > bestB) { bestB = kv.Value; dom = kv.Key; }
                        if (dom != null && biomeProfs.TryGetValue(dom, out var bp)) prof = bp;
                    }

                    int area = extCells.Count;
                    bool continued = touchedHost.Count > 0;
                    float targetShoreShare = 0f;
                    if (continued)
                    {
                        int touchedOpen = 0;
                        float weightedShare = 0f;
                        int denom = 0;
                        foreach (var kv in touchedHost)
                        {
                            int w = kv.Value * Mathf.Max(1, hostCompOpenShore[kv.Key]);
                            touchedOpen += hostCompOpenShore[kv.Key];
                            weightedShare += hostCompMarshShare[kv.Key] * w;
                            denom += w;
                        }
                        targetShoreShare = touchedOpen >= 8 && denom > 0
                            ? weightedShare / denom
                            : (prof.Active ? prof.marshLakeShoreShare : 0f);
                    }
                    else if (prof.Active)
                    {
                        if (prof.marshLakeFrac >= 0.92f)
                        {
                            targetShoreShare = prof.marshLakeShoreShare;
                        }
                        else
                        {
                            int cx0 = Mathf.RoundToInt((float)(sumX / area));
                            int cz0 = Mathf.RoundToInt((float)(sumZ / area));
                            NearestSide(snap, cx0, cz0, out int side0, out float along0);
                            int ti = Mathf.Clamp(Mathf.RoundToInt(along0), 0, cx.sides[side0].len - 1);
                            float bias = Mathf.Clamp((model.wet[side0][ti] - model.frameWet) * 0.5f, -0.12f, 0.12f);
                            float u = Noise.Hash(Mathf.FloorToInt(cx0 / 4f), Mathf.FloorToInt(cz0 / 4f), cx.seed + 613);
                            targetShoreShare = u < Mathf.Clamp01(prof.marshLakeFrac + bias) ? prof.marshLakeShoreShare : 0f;
                        }
                    }

                    if (targetShoreShare >= 0.20f && prof.marshDef != null && cx.water.Supported(prof.marshDef))
                    {
                        int compIdx = specs.Count;
                        float sizeFactor = Mathf.Clamp(Mathf.Sqrt(area) / 14f, 0.45f, 1.15f);
                        specs.Add(new LakeCollarSpec { targetShoreShare = targetShoreShare, sizeFactor = sizeFactor, profile = prof });
                        foreach (int cIdx in extCells) { collarSeed[cIdx] = true; compIdOfCell[cIdx] = compIdx; }
                        if (continued)
                        {
                            contCount++;
                            foreach (int hId in touchedHost.Keys)
                                foreach (int fi in hostCompCells[hId])
                                {
                                    int dIdx = snap.Index(fi % fw, fi / fw);
                                    collarSeed[dIdx] = true;
                                    if (compIdOfCell[dIdx] < 0) compIdOfCell[dIdx] = compIdx;
                                }
                        }
                        else detMarshCount++;
                    }
                    else
                    {
                        detClearCount++;
                        foreach (int cIdx in extCells)
                        {
                            int x = snap.LocalX(cIdx), z = snap.LocalZ(cIdx);
                            for (int dz = -2; dz <= 2; dz++)
                                for (int dx = -2; dx <= 2; dx++)
                                {
                                    if (Mathf.Abs(dx) + Mathf.Abs(dz) > 2) continue;
                                    int nx = x + dx, nz = z + dz;
                                    if (snap.IsExterior(nx, nz)) clearGuard[snap.Index(nx, nz)] = true;
                                }
                        }
                    }
                }

            if (specs.Count > 0)
            {
                dFresh = FieldOps.Distance(collarSeed, dw, dh);
                float maxQ75 = globalProf.collarQ75;
                if (biomeProfs != null)
                    foreach (var bp in biomeProfs.Values) if (bp.Active) maxQ75 = Mathf.Max(maxQ75, bp.collarQ75);
                int maxReach = Mathf.CeilToInt(maxQ75 * 1.75f + 6f);
                nearComp = new int[n];
                bfsDist = new int[n];
                q.Clear();
                for (int i = 0; i < n; i++)
                {
                    if (collarSeed[i]) { nearComp[i] = compIdOfCell[i]; bfsDist[i] = 0; q.Enqueue(i); }
                    else { nearComp[i] = -1; bfsDist[i] = int.MaxValue; }
                }
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    int nd = bfsDist[cur] + 1;
                    if (nd > maxReach) continue;
                    int x = snap.LocalX(cur), z = snap.LocalZ(cur);
                    for (int d = 0; d < 4; d++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[d];
                        int nx = x + o.x, nz = z + o.z;
                        if (!snap.InDomain(nx, nz)) continue;
                        int j = snap.Index(nx, nz);
                        if (bfsDist[j] <= nd) continue;
                        if (snap.InMap(nx, nz)) { if (frameRock[nz * fw + nx] != null) continue; }
                        else { if (snap.rock[j] != 0 || cx.cls[j] == Rock) continue; }
                        bfsDist[j] = nd;
                        nearComp[j] = nearComp[cur];
                        q.Enqueue(j);
                    }
                }
            }
            lastLakeMarshInfo = $"active (marshLake {globalProf.marshLakeFrac * 100f:F0}%, shoreShare {globalProf.marshLakeShoreShare * 100f:F0}%, collar q25/med/q75={globalProf.collarQ25:F1}/{globalProf.collarMed:F1}/{globalProf.collarQ75:F1}, connMarsh {globalProf.connectedMarshFrac * 100f:F0}%; ext cont={contCount}, detMarsh={detMarshCount}, detClear={detClearCount})";
        }

        private static bool[] BuildWaterMask(byte[] kind)
        {
            var m = new bool[kind.Length];
            for (int i = 0; i < kind.Length; i++) m[i] = kind[i] == WetWater;
            return m;
        }

        private static float MeasureLobeThickness(bool[] mask, int fw, int fh)
        {
            int fn = fw * fh;
            var seen = new bool[fn];
            var q = new Queue<int>();
            double wSum = 0.0, aSum = 0.0;
            for (int s = 0; s < fn; s++)
            {
                if (!mask[s] || seen[s]) continue;
                int area = 0, perim = 0;
                seen[s] = true;
                q.Enqueue(s);
                while (q.Count > 0)
                {
                    int i = q.Dequeue(), x = i % fw, z = i / fw;
                    area++;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                        int j = nz * fw + nx;
                        if (!mask[j]) { perim++; continue; }
                        if (seen[j]) continue;
                        seen[j] = true;
                        q.Enqueue(j);
                    }
                }
                float th = perim > 0 ? 2f * area / perim : Mathf.Sqrt(area);
                wSum += (double)area * th;
                aSum += area;
            }
            return aSum > 0.0 ? (float)(wSum / aSum) : 8f;
        }

        private static float[] SignedValid(bool[] inside, bool[] valid, int fw, int fh, float clamp)
        {
            int n = fw * fh;
            var dry = new bool[n];
            bool anyIn = false, anyDry = false;
            for (int i = 0; i < n; i++)
            {
                if (inside[i]) anyIn = true;
                else if (valid[i]) { dry[i] = true; anyDry = true; }
            }
            var res = new float[n];
            if (!anyIn || !anyDry)
            {
                float fill = anyIn ? clamp : -clamp;
                for (int i = 0; i < n; i++) res[i] = fill;
                return res;
            }
            float[] dDry = FieldOps.DistanceSq(dry, fw, fh);
            float[] dIn = FieldOps.DistanceSq(inside, fw, fh);
            for (int i = 0; i < n; i++)
                res[i] = Mathf.Clamp(inside[i] ? Mathf.Sqrt(dDry[i]) : -Mathf.Sqrt(dIn[i]), -clamp, clamp);
            return res;
        }

        private static bool WetConvertible(TerrainDef t, HashSet<TerrainDef> rough = null)
        {
            if (t == null || t.IsWater || t.IsRiver || t.designationCategory != null || (t.fertility <= 0f && WetKind(t) == WetNone)) return false;
            if (IsLava(t) || (rough != null && rough.Contains(t))) return false;
            if (t.layerable && !(naturalTop && t.natural)) return false;
            string nm = t.defName;
            if (nm.Contains("Sand") || (!groundProfile && nm.Contains("Gravel")) || nm.Contains("Beach") || nm.Contains("Road") || nm.Contains("Bridge") || nm.Contains("Ice") || nm.Contains("Floor") || nm.Contains("Tile")) return false;
            if (t.modContentPack != null && t.modContentPack.IsOfficialMod) return true;
            if (rough != null) return OrdinaryGround(t, rough);
            return !t.temporary && (t.costList == null || t.costList.Count == 0) &&
                t.affordances != null && t.affordances.Contains(TerrainAffordanceDefOf.Light);
        }

        private static bool LakeCollarConvertible(TerrainDef t, HashSet<TerrainDef> rough)
        {
            if (t == null || IsLava(t) || !OrdinaryGround(t, rough)) return false;
            string nm = t.defName;
            return !(nm.Contains("Sand") || nm.Contains("Beach") || nm.Contains("Ice"));
        }

        private static TerrainDef TerrainOf(Snapshot snap, int i) => DefDatabase<TerrainDef>.GetNamedSilentFail(snap.terrainNames[snap.terrain[i]]);

        private static void CleanWet(Snapshot snap, bool[] isCand, byte[] kinds, System.Func<byte, bool> member, int minSize, byte to, System.Func<int, byte> fixedKind = null)
        {
            fixedKind ??= j => KindOfFixed(snap, j);
            int dw = snap.DomainW, wdx = snap.widthX, wdz = snap.widthZ, n = kinds.Length;
            var seen = new bool[n];
            var cells = new List<int>();
            var q = new Queue<int>();
            for (int s = 0; s < n; s++)
            {
                if (seen[s] || !isCand[s] || !member(kinds[s])) continue;
                cells.Clear();
                bool blocked = false;
                seen[s] = true;
                q.Enqueue(s);
                while (q.Count > 0)
                {
                    int i = q.Dequeue(), x = i % dw - wdx, z = i / dw - wdz;
                    cells.Add(i);
                    for (int k = 0; k < 4; k++)
                    {
                        IntVec3 o = GenAdj.CardinalDirections[k];
                        int nx = x + o.x, nz = z + o.z;
                        if (!snap.InDomain(nx, nz)) continue;
                        int j = snap.Index(nx, nz);
                        if (!isCand[j]) { if (snap.InMap(nx, nz) || member(fixedKind(j))) blocked = true; continue; }
                        if (seen[j] || !member(kinds[j])) continue;
                        seen[j] = true;
                        q.Enqueue(j);
                    }
                }
                if (blocked || cells.Count >= minSize) continue;
                foreach (int i in cells) kinds[i] = to;
            }
        }

        private static void Majority(Snapshot snap, bool[] isCand, byte[] kinds, System.Func<int, byte> fixedKind = null)
        {
            fixedKind ??= j => KindOfFixed(snap, j);
            int dw = snap.DomainW, wdx = snap.widthX, wdz = snap.widthZ;
            var copy = (byte[])kinds.Clone();
            var votes = new int[4];
            for (int i = 0; i < kinds.Length; i++)
            {
                if (!isCand[i]) continue;
                int x = i % dw - wdx, z = i / dw - wdz;
                votes[0] = votes[1] = votes[2] = votes[3] = 0;
                for (int k = 0; k < 8; k++)
                {
                    IntVec3 o = GenAdj.AdjacentCells[k];
                    int nx = x + o.x, nz = z + o.z;
                    if (!snap.InDomain(nx, nz)) continue;
                    int j = snap.Index(nx, nz);
                    byte v = isCand[j] ? copy[j] : snap.InMap(nx, nz) ? (byte)255 : fixedKind(j);
                    if (v < 4) votes[v]++;
                }
                for (byte v = 0; v < 4; v++) if (votes[v] >= 5 && v != copy[i]) { kinds[i] = v; break; }
            }
        }

        private static byte KindOfFixed(Snapshot snap, int i, bool waterAsMarsh = false)
        {
            TerrainDef t = TerrainOf(snap, i);
            byte k = WetKind(t);
            if (k != WetNone) return k == WetLand ? (byte)1 : k;
            if (t != null && t.IsWater) return waterAsMarsh ? WetWater : (byte)255;
            return WetNone;
        }
    }
}
