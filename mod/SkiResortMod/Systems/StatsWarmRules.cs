// The hub Stats rebuild's warm-up steps (SkiResortStatsSystem.WarmStep): which step a due rebuild takes this frame.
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
    }
}
