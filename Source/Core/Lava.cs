using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static partial class Generator
    {
        public static bool lavaBanks = true;
        public static bool rimExcess = true;
        public static string lastLavaInfo = "";
        private const int BankMax = 8;

        public static bool IsLava(TerrainDef t) => t != null && !t.IsWater && t.dangerous && t.glowRadius > 0f && t.burnDamage > 0;

        private static readonly int[] Dx8 = { 1, -1, 0, 0, 1, 1, -1, -1 }, Dz8 = { 0, 0, 1, -1, 1, -1, 1, -1 };

        private static void LavaBanks(Ctx cx)
        {
            lastLavaInfo = "";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Snapshot snap = cx.snap;
            Frame fr = cx.fr;
            int fw = fr.sizeX, fh = fr.sizeZ, fn = fw * fh;
            TerrainDef[] frame = cx.water.frame;
            ThingDef[] rock = FrameRock(cx);

            var fd = new int[fn];
            var q = new Queue<int>();
            int frameLava = 0;
            for (int i = 0; i < fn; i++)
            {
                if (IsLava(frame[i])) { fd[i] = 0; q.Enqueue(i); frameLava++; }
                else fd[i] = int.MaxValue;
            }
            if (frameLava == 0) return;
            while (q.Count > 0)
            {
                int i = q.Dequeue(), x = i % fw, z = i / fw, nd = fd[i] + 1;
                if (nd > BankMax) continue;
                for (int k = 0; k < 8; k++)
                {
                    int nx = x + Dx8[k], nz = z + Dz8[k];
                    if (nx < 0 || nz < 0 || nx >= fw || nz >= fh) continue;
                    int j = nz * fw + nx;
                    if (fd[j] <= nd || rock[j] != null || frame[j] == null || frame[j].IsWater) continue;
                    fd[j] = nd;
                    q.Enqueue(j);
                }
            }
            var near = new Dictionary<TerrainDef, int>();
            for (int i = 0; i < fn; i++)
                if (fd[i] == 1 && frame[i] != null && !IsLava(frame[i])) near[frame[i]] = near.TryGetValue(frame[i]) + 1;
            TerrainDef bankDef = null;
            int best = 0, ring = 0;
            foreach (var kv in near) { ring += kv.Value; if (kv.Value > best) { best = kv.Value; bankDef = kv.Key; } }
            if (bankDef == null || bankDef.IsWater || cx.rough.Contains(bankDef)) { lastLavaInfo = $"lava: {frameLava} map cells, no bank terrain"; return; }
            var tot = new float[BankMax + 1];
            var hit = new float[BankMax + 1];
            float farTot = 0f, farHit = 0f;
            for (int i = 0; i < fn; i++)
            {
                int d = fd[i];
                if (d == int.MaxValue)
                {
                    if (rock[i] != null || frame[i] == null || frame[i].IsWater) continue;
                    farTot++;
                    if (frame[i] == bankDef) farHit++;
                    continue;
                }
                if (d < 1 || d > BankMax) continue;
                tot[d]++;
                if (frame[i] == bankDef) hit[d]++;
            }
            float baseShare = farTot > 0f ? farHit / farTot : 0f;
            var chance = new float[BankMax + 1];
            for (int d = 1; d <= BankMax; d++)
            {
                chance[d] = tot[d] > 0f ? hit[d] / tot[d] : 0f;
                if (d > 1) chance[d] = Mathf.Min(chance[d], chance[d - 1]);
            }
            chance[1] = 1f;
            if (rimExcess)
                for (int d = 2; d <= BankMax; d++)
                    chance[d] = baseShare < 1f ? Mathf.Clamp01((chance[d] - baseShare) / (1f - baseShare)) : 0f;

            int dw = snap.DomainW, n = dw * snap.DomainH, wx = snap.widthX, wz = snap.widthZ;
            var dist = new int[n];
            var isLava = new bool[snap.terrainNames.Count];
            for (int t = 0; t < isLava.Length; t++) isLava[t] = IsLava(DefDatabase<TerrainDef>.GetNamedSilentFail(snap.terrainNames[t]));
            int extLava = 0;
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    int i = snap.Index(x, z);
                    dist[i] = int.MaxValue;
                    bool lava;
                    if (snap.InMap(x, z))
                    {
                        if (x >= BankMax && z >= BankMax && x < fw - BankMax && z < fh - BankMax) continue;
                        lava = IsLava(frame[z * fw + x]);
                    }
                    else
                    {
                        lava = snap.rock[i] == 0 && isLava[snap.terrain[i]];
                        if (lava) extLava++;
                    }
                    if (!lava) continue;
                    dist[i] = 0;
                    q.Enqueue(i);
                }
            while (q.Count > 0)
            {
                int i = q.Dequeue(), x = i % dw - wx, z = i / dw - wz, nd = dist[i] + 1;
                if (nd > BankMax) continue;
                for (int k = 0; k < 8; k++)
                {
                    int nx = x + Dx8[k], nz = z + Dz8[k];
                    if (!snap.InDomain(nx, nz)) continue;
                    int j = snap.Index(nx, nz);
                    if (dist[j] <= nd) continue;
                    if (snap.InMap(nx, nz))
                    {
                        if (nx >= BankMax && nz >= BankMax && nx < fw - BankMax && nz < fh - BankMax) continue;
                        int fi = nz * fw + nx;
                        if (rock[fi] != null || frame[fi] == null || frame[fi].IsWater) continue;
                    }
                    else if (snap.rock[j] != 0) continue;
                    dist[j] = nd;
                    q.Enqueue(j);
                }
            }

            ushort bankIndex = snap.TerrainIndexFor(bankDef);
            int changed = 0;
            for (int z = -wz; z < snap.sizeZ + wz; z++)
                for (int x = -wx; x < snap.sizeX + wx; x++)
                {
                    if (snap.InMap(x, z)) continue;
                    int i = snap.Index(x, z), d = dist[i];
                    if (d < 1 || d > BankMax) continue;
                    if (cx.cls[i] != Land || snap.rock[i] != 0 || snap.feature[i] != 0 || cx.bank[i]) continue;
                    ushort ti = snap.terrain[i];
                    if (ti == bankIndex || ti < isLava.Length && isLava[ti]) continue;
                    TerrainDef cur = TerrainOf(snap, i);
                    if (cur == null || cur.IsWater || cur.IsRiver || cur.designationCategory != null) continue;
                    if (d > 1)
                    {
                        float u = Noise.Natural(x * 0.21f, z * 0.21f, cx.seed + 131) * 0.85f + Noise.Hash(x, z, cx.seed + 137) * 0.15f;
                        u = Mathf.Clamp01((u - 0.5f) * 2.4f + 0.5f);
                        if (u >= chance[d]) continue;
                    }
                    snap.terrain[i] = bankIndex;
                    changed++;
                }
            snap.flags |= Snapshot.FlagLava;
            var sb = new System.Text.StringBuilder();
            sb.Append($"lava: {frameLava} map cells, {extLava} exterior; bank {bankDef.defName} ({best}/{ring} of the map's lava rim, {baseShare:P1} of open ground away from lava), {changed} exterior cells rimmed; rim chance by distance");
            for (int d = 1; d <= BankMax; d++) sb.Append($" {chance[d]:0.00}");
            sb.Append($"; {sw.Elapsed.TotalMilliseconds:F1} ms");
            lastLavaInfo = sb.ToString();
        }
    }
}
