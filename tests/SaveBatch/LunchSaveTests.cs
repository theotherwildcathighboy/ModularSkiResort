// SL-LU (1.1 T351a, fix check item 3): a lunch that ends within one lunch job interval (64 frames) before a save.
//   SL-LU1 the job runs every 64 frames. For every end phase and every save frame up to the next pass, the saved buffer holds the entry
//          exactly when no pass ran between the end and the save. After the load the maps are empty (memory only) and the claims are
//          gone. Vanilla's load cleanup (RequiredComponentSystem.CleanupComponents, 1.7.0f1) keeps the entry when the citizen's
//          CurrentVisit is on (worst case, unverified in game). Before the fix the first pass kept it (a town visitor with no building:
//          KeepTown). With the custody sweep the first pass removes it as Ended, on always, off inside LoadSweepFrames.
//   SL-LU2 the sweep touches nothing else: a town visitor with no building, a custody rider inside this lodge (CurrentBuilding = it),
//          a rider at lunch here, and off after the window (the 1.0.5 rule) are kept.

using System;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class LunchSaveTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Lu1SaveWindow();
            Lu2SweepScope();
            s_Check = null;
        }

        // the first job pass after the load, for an entry of a custody rider (no CurrentBuilding, not at lunch, claims gone)
        private static LunchBufferAct FirstPass(bool on, bool sweep, bool custody, bool hasCb, bool inside, bool lunchingHere)
        {
            bool ours = LunchBufferRule.Ours(lunchingHere, false, false, sweep && custody && !hasCb);
            return LunchBufferRule.Classify(on, lunchingHere, ours, true, hasCb, inside, false, false, false);
        }

        private static void Lu1SaveWindow()
        {
            const string W = "SL-LU1";
            const uint jobEvery = 64u;
            int saved = 0, leftBefore = 0, leftAfter = 0, cases = 0;
            for (uint endPhase = 0; endPhase < jobEvery; endPhase++)
            {
                uint end = 640000u + endPhase;                                   // the lunch ends (NoteLunchEnded)
                uint nextPass = (end / jobEvery + 1u) * jobEvery;               // the first job pass after the end removes the entry
                for (uint save = end; save < end + jobEvery + 8u; save++)
                {
                    cases++;
                    bool inSave = save < nextPass;                              // no pass between the end and the save
                    if (!inSave)
                        continue;
                    saved++;
                    // vanilla's load cleanup, worst case: CurrentVisit on, no CurrentBuilding -> kept (the entry reaches the first pass)
                    foreach (bool on in new[] { false, true })
                    {
                        if (!LunchBufferRule.Removes(FirstPass(on, false, true, false, false, false)))
                            leftBefore++;
                        bool sweep = LunchBufferRule.Sweeps(on, true, 1000u, 1000u + 64u);   // the first pass, inside the window
                        LunchBufferAct act = FirstPass(on, sweep, true, false, false, false);
                        if (act != LunchBufferAct.RemoveEnded)
                            leftAfter++;
                    }
                }
            }
            s_Check(saved == 2080, W, "saves inside the window " + saved + ", want 2080 (64 + 63 + ... + 1)");
            s_Check(leftBefore == saved * 2, W, "the old rule removed a leftover (" + leftBefore + " of " + saved * 2 + "): the case is not real");
            s_Check(leftAfter == 0, W, leftAfter + " leftover(s) after the first pass with the sweep");
            s_Check(cases == 64 * 72, W, "cases " + cases);
        }

        private static void Lu2SweepScope()
        {
            const string W = "SL-LU2";
            // a town visitor with no building (not in custody): kept in both modes, also during the sweep
            foreach (bool on in new[] { false, true })
                s_Check(FirstPass(on, true, false, false, false, false) == LunchBufferAct.KeepTown, W, "town visitor, no building, on " + on);
            // a custody rider listed in this lodge with CurrentBuilding = this lodge: not swept
            s_Check(FirstPass(true, true, true, true, true, false) == LunchBufferAct.KeepTown, W, "custody rider inside this lodge");
            // a custody rider at lunch here (on): kept as lunch
            s_Check(FirstPass(true, true, true, false, false, true) == LunchBufferAct.KeepLunch, W, "at lunch here");
            // the window: off sweeps inside LoadSweepFrames after the riders came back, not after; on always; not before the riders came
            uint from = 5000u;
            s_Check(LunchBufferRule.Sweeps(false, true, from, from), W, "off, window start");
            s_Check(LunchBufferRule.Sweeps(false, true, from, from + LunchBufferRule.LoadSweepFrames - 1u), W, "off, window end");
            s_Check(!LunchBufferRule.Sweeps(false, true, from, from + LunchBufferRule.LoadSweepFrames), W, "off, after the window");
            s_Check(!LunchBufferRule.Sweeps(false, false, 0u, 100u), W, "off, riders not back yet");
            s_Check(LunchBufferRule.Sweeps(true, false, 0u, 900000u), W, "on: always");
            uint wrapFrom = uint.MaxValue - 100u;
            s_Check(LunchBufferRule.Sweeps(false, true, wrapFrom, wrapFrom + 200u), W, "off, window across the wrap");
            // off after the window: the leftover gets the 1.0.5 rule (kept: a town visitor with no building)
            s_Check(FirstPass(false, false, true, false, false, false) == LunchBufferAct.KeepTown, W, "off after the window: 1.0.5");
        }
    }
}
