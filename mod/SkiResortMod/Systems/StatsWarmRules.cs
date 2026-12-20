// The hub Stats rebuild's warm-up steps (SkiResortStatsSystem.WarmStep): which step a due rebuild takes this frame. Since r249 also the
// provider step (the Burst S_all job one frame before the rebuild, SkiResortStatsSystem.ProviderStep) and the scoped index's sign test.
// Pure file (System only): tests/ResortBatch StatsWarmTests.

namespace SkiResortMod.Systems
{
    public static class StatsWarmRules
    {
        /// <summary>This frame's step. Rebuild and FinishLinks rebuild this frame (FinishLinks takes the worker's answers first); the others
        /// hold the rebuild for a frame.</summary>
        public enum Act : byte
        {
            Rebuild = 0,
            LooseEnds = 1,
            StartLinks = 2,
            WaitLinks = 3,
            FinishLinks = 4,
        }

        /// <summary>The next step of a due rebuild from <paramref name="step"/> (0 for a new rebuild; the caller keeps what this writes):
        /// the trails' loose ends when their cache is stale, then the run-link worker when wanted, then a wait for it of at most
        /// <paramref name="maxFrames"/> frames (<paramref name="framesWaited"/> counts them), then its answers. Each step runs at most once
        /// per rebuild, so a rebuild waits at most 2 + maxFrames frames, and a warm one not at all. Step 0 again after a rebuild.</summary>
        public static Act Next(ref int step, bool looseStale, bool linksWanted, bool linksRunning, bool linksDone, ref int framesWaited,
                               int maxFrames)
        {
            if (step == 0)
            {
                step = 1;
                if (looseStale)
                    return Act.LooseEnds;
            }
            if (step == 1)
            {
                step = 2;
                if (linksWanted)
                {
                    framesWaited = 0;
                    return Act.StartLinks;
                }
            }
            step = 0;
            if (!linksRunning)
                return Act.Rebuild;
            if (!linksDone && ++framesWaited < maxFrames)
            {
                step = 2;
                return Act.WaitLinks;
            }
            return Act.FinishLinks;
        }

        /// <summary>The shortest wall-clock gap (s) between two trail-edit rebuilds: a burst of edits (an undo chain, a planner build) costs at
        /// most 10 rebuilds a second (one costs 1-3 ms); an edit inside the gap rebuilds when it ends.</summary>
        public const float TrailEditMinIntervalS = 0.1f;

        /// <summary>A due trail-edit rebuild: the trails' Version moved since the last rebuild and the last one is at least
        /// <see cref="TrailEditMinIntervalS"/> old. No quiet wait and no heartbeat: a hub row must show a click's result (park on and its Edit,
        /// Close, signs) at once: the heartbeat is up to 5 s away, long enough for a second click.</summary>
        public static bool TrailEditNow(int trailsVersion, int sigTrails, float now, float lastRebuild) =>
            trailsVersion != sigTrails && now - lastRebuild >= TrailEditMinIntervalS;

        /// <summary>A due heartbeat rebuilds unless the game is paused and the world signature (the building and provider queries'
        /// order versions, CustomName's: a placement, a road connection's Updated tag, a rename) has not moved since the last rebuild. Paused,
        /// nothing the heartbeat covers (efficiency, budget, attractiveness) moves; a heartbeat would walk every park and provider of the city
        /// for the same rows every 5 s. Unpaused, every due heartbeat rebuilds as before.</summary>
        public static bool HeartbeatRebuilds(bool paused, ulong worldSig, ulong sigAtLastRebuild) =>
            !paused || worldSig != sigAtLastRebuild;

        /// <summary>The provider step of a due rebuild (r249). Walk = no job wanted: the rebuild walks the providers itself. Schedule = start the
        /// Burst sum and hold the rebuild. Wait = the job runs: hold one more frame. Take = the job finished, or it waited
        /// <paramref name="maxFrames"/> frames: complete it and rebuild with its sum.</summary>
        public enum ProviderAct : byte
        {
            Walk = 0,
            Schedule = 1,
            Wait = 2,
            Take = 3,
        }

        /// <summary>Frames a held rebuild waits for the provider job at most, then completes it (a bounded wait, PIPELINE r239).</summary>
        public const int ProviderMaxWaitFrames = 4;

        /// <summary>The next provider step. A live job is always taken or waited for, even when no longer wanted, so it is never left running
        /// unread. <paramref name="framesWaited"/> counts the frames of one job (reset at its schedule).</summary>
        public static ProviderAct ProviderNext(bool wanted, bool jobLive, bool jobDone, ref int framesWaited, int maxFrames)
        {
            if (jobLive)
                return jobDone || ++framesWaited >= maxFrames ? ProviderAct.Take : ProviderAct.Wait;
            if (!wanted)
                return ProviderAct.Walk;
            framesWaited = 0;
            return ProviderAct.Schedule;
        }

        /// <summary>The scoped index takes a cached sign only with a finite plan position: the cache holds NaN for a sign without a Transform,
        /// which the walk's query (Building, Park, PrefabRef, Transform) never lists.</summary>
        public static bool SignInIndex(float x, float z) => !float.IsNaN(x) && !float.IsInfinity(x) && !float.IsNaN(z) && !float.IsInfinity(z);

        /// <summary>The paused heartbeat's world signature. The three order versions cover placements, road connections and renames. The
        /// settings apply count covers every Options edit and the Money view's default prices (they save the options). The area edit count
        /// covers a hub area price, pass plan or "Use default" edit (a SkiPassPlan write moves no order version).</summary>
        public static ulong PausedWorldSig(uint buildingOrder, uint attractOrder, uint nameOrder, int settingsApplied, int areaPriceEdits)
        {
            unchecked
            {
                ulong h = buildingOrder;
                h = h * 1000003UL + attractOrder;
                h = h * 1000003UL + nameOrder;
                h = h * 1000003UL + (uint)settingsApplied;
                return h * 1000003UL + (uint)areaPriceEdits;
            }
        }
    }
}
