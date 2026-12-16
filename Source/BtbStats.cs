using Verse;

namespace BeyondTheBorder
{
    public static class BtbStats
    {
        public static bool measureFrames = GenCommandLine.TryGetCommandLineArg("btbbench", out _);
        public static long shadowReceiverDraws;
        public static long awarenessTicks, awarenessAllocBytes, awarenessDraws;
        public static long frames;
        public static long fastPathFrames;
        public static long drawTicks;
        public static long drawAllocBytes;
        public static long drawCalls;
        public static long updateTicks;
        public static long updateAllocBytes;
        public static long chunkBuilds;
        public static long chunkBuildTicks;
        public static long iceRebuilds;
        public static long plantBucketRebuilds;
        public static long wideMerges;
        public static long buildThingsCalls;
        public static long lastCovTicks, lastSigTicks, lastChunkLoopTicks, lastRebuildTicks, lastWideCtorTicks, lastWideStepTicks, lastWideDrawTicks, lastCompatTicks;
        public static long sumCovTicks, sumSigTicks, sumChunkLoopTicks, sumRebuildTicks, sumWideCtorTicks, sumWideStepTicks, sumWideDrawTicks, sumCompatTicks;
        public static double lastCaptureMs;
        public static double lastWarmUpMs;
        public static double lastLightWarmUpMs;
        public static double lastMountainMs;
        public static string lastMountains;
        public static int generations;
        public static int hazeRebuilds;
        public static int realtimePlantDefs;
        public static long decoFailures;
        public static int captures;
        public static int levelSetups;
        public static int layoutRepairs;
        public static int layoutDeferrals;

        public static readonly int[] lastSourceCounts = new int[DecoKind.Count];
        public static readonly int[] lastPlacedCounts = new int[DecoKind.Count];
    }

    public static class DecoKind
    {
        public const int Tree = 0, Plant = 1, Chunk = 2, Boulder = 3, Count = 4;
        public static readonly string[] Names = { "trees", "plants", "chunks", "boulders" };

        public static int Of(ThingDef def)
        {
            if (def.plant != null) return def.plant.IsTree ? Tree : Plant;
            return def.size.x > 1 || def.size.z > 1 ? Boulder : Chunk;
        }
    }
}

namespace BeyondTheBorder
{
    public static class Probe
    {
        public static long curtainCalls, curtainHits, curtainTicks, curtainFirst;
        public static long clipCalls, clipGateHits, clipTicks, clipFirst;
        public static long viewStateReads, providerQueries, fallbacks, viewRefreshes, fullPaths;
        private static int curtainFrame = -1, clipFrame = -1;
        public static bool hitFlag;

        [System.Diagnostics.Conditional("BTB_PROBE")] public static void Hit() => hitFlag = true;

        [System.Diagnostics.Conditional("BTB_PROBE")]
        public static void Curtain(bool hit, long ticks)
        {
            int f = UnityEngine.Time.frameCount;
            curtainCalls++; curtainTicks += ticks;
            if (hit) curtainHits++;
            if (clipFrame != f) curtainFirst++;
            curtainFrame = f;
        }

        [System.Diagnostics.Conditional("BTB_PROBE")]
        public static void Clip(bool gateHit, long ticks)
        {
            int f = UnityEngine.Time.frameCount;
            clipCalls++; clipTicks += ticks;
            if (gateHit) clipGateHits++;
            if (curtainFrame != f) clipFirst++;
            clipFrame = f;
        }

        [System.Diagnostics.Conditional("BTB_PROBE")] public static void ViewState() => viewStateReads++;
        [System.Diagnostics.Conditional("BTB_PROBE")] public static void Provider() => providerQueries++;
        [System.Diagnostics.Conditional("BTB_PROBE")] public static void Fallback() => fallbacks++;
        [System.Diagnostics.Conditional("BTB_PROBE")] public static void Refresh() => viewRefreshes++;
        [System.Diagnostics.Conditional("BTB_PROBE")] public static void Full() => fullPaths++;
    }
}
