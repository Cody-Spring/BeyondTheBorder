using System;
using UnityEngine;
using Waylith.Rendering;

namespace BeyondTheBorder
{
    internal sealed class StaticDrawCache
    {
        private static readonly Func<UnityEngine.Material, Waylith.Rendering.Material[]> Extra =
            typeof(UnityEngine.Material).GetProperty("ExtraPassMaterials",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.GetMethod?.CreateDelegate<Func<UnityEngine.Material, Waylith.Rendering.Material[]>>();

        internal struct CacheKey : IEquatable<CacheKey>
        {
            public int minX, minZ, maxX, maxZ;
            public int bandZ;
            public int level, spriteLevel;
            public System.Numerics.Matrix4x4 transform, transform2;
            public float fMinX, fMinZ, fMaxX, fMaxZ;
            public int debugSkip, gen, seamRevision, plantRevision;
            public bool shadowsOn, receivers, drawIce, drawSnow, drawSand, drawGas, allowDetails, drawMist, batchThings;
            public int orderedKind;
            public bool useOrdered, deferGround, deferSnow, deferIce, deferSand;
            public byte floodMask, floodDeferMask;
            public int floodBatchGen;
            public OrderedBatch orderedRef;
            public WideBatch groundBatchRef, snowBatchRef, iceBatchRef, sandBatchRef;

            public bool Equals(CacheKey o) =>
                minX == o.minX && minZ == o.minZ && maxX == o.maxX && maxZ == o.maxZ &&
                fMinX == o.fMinX && fMinZ == o.fMinZ && fMaxX == o.fMaxX && fMaxZ == o.fMaxZ &&
                bandZ == o.bandZ && level == o.level && spriteLevel == o.spriteLevel &&
                debugSkip == o.debugSkip && gen == o.gen &&
                seamRevision == o.seamRevision && plantRevision == o.plantRevision &&
                shadowsOn == o.shadowsOn && receivers == o.receivers &&
                drawIce == o.drawIce && drawSnow == o.drawSnow && drawSand == o.drawSand && drawGas == o.drawGas &&
                allowDetails == o.allowDetails && drawMist == o.drawMist && batchThings == o.batchThings &&
                orderedKind == o.orderedKind && useOrdered == o.useOrdered &&
                deferGround == o.deferGround && deferSnow == o.deferSnow && deferIce == o.deferIce && deferSand == o.deferSand &&
                floodMask == o.floodMask && floodDeferMask == o.floodDeferMask && floodBatchGen == o.floodBatchGen &&
                ReferenceEquals(orderedRef, o.orderedRef) &&
                ReferenceEquals(groundBatchRef, o.groundBatchRef) &&
                ReferenceEquals(snowBatchRef, o.snowBatchRef) &&
                ReferenceEquals(iceBatchRef, o.iceBatchRef) &&
                ReferenceEquals(sandBatchRef, o.sandBatchRef) &&
                transform == o.transform && transform2 == o.transform2;
        }

        private struct LayerCheck
        {
            public int layer;
            public byte passId;
        }

        private struct MatCheck
        {
            public UnityEngine.Material unityMat;
            public Waylith.Rendering.Material engineMat;
            public UnityEngine.Shader shader;
        }

        private MeshDrawCommand[] commands;
        private int commandCount, receiverDrawCount;
        private ExteriorChunk[] visChunks;
        private int visChunkCount;
        private LayerCheck[] layerChecks;
        private int layerCheckCount;
        private MatCheck[] matChecks;
        private int matCheckCount;

        private CacheKey cachedKey, pendingKey;
        private System.Numerics.Matrix4x4 recordingMatrix;
        private int stableCount;
        private bool valid, recordOk;
        private float nextRebuildAt = float.MaxValue;

        public bool Recording { get; private set; }
        public long hits, misses, builds, fallbacks;
        public int lastCount;

        public bool TryReplay(in CacheKey key, int seamRevision, int plantRevision, out int draws)
            => TryReplay(in key, seamRevision, plantRevision, -1f, out draws);

        public bool TryReplay(in CacheKey key, int seamRevision, int plantRevision, float now, out int draws)
        {
            if (!valid || !cachedKey.Equals(key))
            {
                misses++;
                draws = 0;
                return false;
            }
            if (now >= 0f && now > nextRebuildAt)
            {
                Invalidate();
                misses++;
                fallbacks++;
                draws = 0;
                return false;
            }

            ExteriorChunk[] chunks = visChunks;
            int cc = visChunkCount;
            for (int i = 0; i < cc; i++)
            {
                ExteriorChunk c = chunks[i];
                if (!c.built || c.failed || c.groundDirty || c.shadowsDirty ||
                    c.seamRevision != seamRevision || c.plantRevision != plantRevision)
                {
                    Invalidate();
                    misses++;
                    fallbacks++;
                    draws = 0;
                    return false;
                }
            }

            LayerCheck[] lcs = layerChecks;
            int lcCount = layerCheckCount;
            for (int i = 0; i < lcCount; i++)
            {
                ref LayerCheck lc = ref lcs[i];
                if (LayerPassRouter.Resolve(lc.layer) != lc.passId)
                {
                    Invalidate();
                    misses++;
                    fallbacks++;
                    draws = 0;
                    return false;
                }
            }

            MatCheck[] mcs = matChecks;
            int mcCount = matCheckCount;
            var extra = Extra;
            for (int i = 0; i < mcCount; i++)
            {
                ref MatCheck mc = ref mcs[i];
                if (!mc.unityMat ||
                    !ReferenceEquals(mc.unityMat.engineMaterial, mc.engineMat) ||
                    !ReferenceEquals(mc.unityMat.shader, mc.shader) ||
                    extra(mc.unityMat).Length != 0)
                {
                    Invalidate();
                    misses++;
                    fallbacks++;
                    draws = 0;
                    return false;
                }
            }

            MeshDrawCommand[] arr = commands;
            int n = commandCount;
            for (int i = 0; i < n; i++)
                MeshDrawSubmission.Enqueue(in arr[i]);
            BtbStats.shadowReceiverDraws += receiverDrawCount;
            draws = n;
            hits++;
            return true;
        }

        public void BeginRecordIfStationary(in CacheKey key)
        {
            bool samePose = valid &&
                cachedKey.minX == key.minX && cachedKey.minZ == key.minZ &&
                cachedKey.maxX == key.maxX && cachedKey.maxZ == key.maxZ &&
                cachedKey.fMinX == key.fMinX && cachedKey.fMinZ == key.fMinZ &&
                cachedKey.fMaxX == key.fMaxX && cachedKey.fMaxZ == key.fMaxZ &&
                cachedKey.bandZ == key.bandZ && cachedKey.transform == key.transform &&
                cachedKey.transform2 == key.transform2;
            if (samePose || key.Equals(pendingKey))
            {
                if (samePose || ++stableCount >= 1)
                {
                    commandCount = 0;
                    receiverDrawCount = 0;
                    visChunkCount = 0;
                    layerCheckCount = 0;
                    matCheckCount = 0;
                    recordOk = Extra != null;
                    Recording = recordOk;
                    recordingMatrix = key.transform;
                    nextRebuildAt = float.MaxValue;
                }
            }
            else
            {
                pendingKey = key;
                stableCount = 0;
                Recording = false;
            }
        }

        public void DeferUntil(float readyAt)
        {
            if (readyAt < nextRebuildAt) nextRebuildAt = readyAt;
        }

        public void RecordChunk(ExteriorChunk c)
        {
            if (!Recording || !recordOk) return;
            visChunks ??= new ExteriorChunk[32];
            if (visChunkCount == visChunks.Length) Array.Resize(ref visChunks, visChunkCount * 2);
            visChunks[visChunkCount++] = c;
        }

        public void AbortRecord()
        {
            recordOk = false;
            Recording = false;
        }

        public void DrawAndRecord(Mesh mesh, in Matrix4x4 matrix, UnityEngine.Material mat, int layer, bool receiver)
            => DrawAndRecord(mesh, in matrix, in recordingMatrix, mat, layer, receiver);

        public void DrawAndRecord(Mesh mesh, in Matrix4x4 matrix, in System.Numerics.Matrix4x4 numericsMatrix, UnityEngine.Material mat, int layer, bool receiver)
        {
            var extra = Extra;
            if (extra != null && mesh && mat && mesh.subMeshCount == 1)
            {
                var em = mat.engineMaterial;
                var sh = mat.shader;
                var emesh = mesh.EngineMesh;
                if (em != null && emesh != null && extra(mat).Length == 0)
                {
                    byte pass = LayerPassRouter.Resolve(layer);
                    var cmd = new MeshDrawCommand(emesh, em, default, numericsMatrix, 0, pass, layer: layer);
                    MeshDrawSubmission.Enqueue(in cmd);
                    if (Recording && recordOk)
                    {
                        commands ??= new MeshDrawCommand[512];
                        if (commandCount == commands.Length) Array.Resize(ref commands, commandCount * 2);
                        commands[commandCount++] = cmd;
                        AddLayerCheck(layer, pass);
                        AddMatCheck(mat, em, sh);
                        if (receiver) receiverDrawCount++;
                    }
                    return;
                }
            }
            AbortRecord();
            UnityEngine.Graphics.DrawMesh(mesh, matrix, mat, layer);
        }

        private void AddLayerCheck(int layer, byte pass)
        {
            layerChecks ??= new LayerCheck[8];
            for (int i = 0; i < layerCheckCount; i++)
                if (layerChecks[i].layer == layer) return;
            if (layerCheckCount == layerChecks.Length) Array.Resize(ref layerChecks, layerCheckCount * 2);
            layerChecks[layerCheckCount++] = new LayerCheck { layer = layer, passId = pass };
        }

        private void AddMatCheck(UnityEngine.Material mat, Waylith.Rendering.Material em, UnityEngine.Shader sh)
        {
            matChecks ??= new MatCheck[64];
            for (int i = 0; i < matCheckCount; i++)
                if (ReferenceEquals(matChecks[i].unityMat, mat)) return;
            if (matCheckCount == matChecks.Length) Array.Resize(ref matChecks, matCheckCount * 2);
            matChecks[matCheckCount++] = new MatCheck { unityMat = mat, engineMat = em, shader = sh };
        }

        public void CommitRecord(in CacheKey key)
        {
            if (Recording && recordOk)
            {
                cachedKey = key;
                valid = true;
                lastCount = commandCount;
                builds++;
            }
            else
            {
                valid = false;
            }
            Recording = false;
        }

        public void Invalidate()
        {
            valid = false;
            Recording = false;
            stableCount = 0;
        }

        public void Release()
        {
            Invalidate();
            commands = null;
            visChunks = null;
            layerChecks = null;
            matChecks = null;
            cachedKey = default;
            pendingKey = default;
            commandCount = receiverDrawCount = visChunkCount = layerCheckCount = matCheckCount = 0;
        }
    }
}
