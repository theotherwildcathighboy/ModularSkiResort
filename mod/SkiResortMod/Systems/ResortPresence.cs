// The one cheap "is there a resort of ours in this city" bit: any Ski Area Welcome Sign, run area, trail (1.1, T2c) or lift.
// Systems that must cost ~0 in a city without a resort read Present first and return before any query, sync or allocation.
// Writers: SkiRunOwnershipSystem (signs and runs, also Reset() at load, and MarkUnknown() when it is disabled by an exception, so Present
// fails open), TrailSystem (trails, on every census and sign sweep, T2c) and LiftCensusSystem (lifts, after every BuildCensus). Main thread, plain static fields.
// Order: ownership's load handler runs Reset() before it counts, and the census sets its count at its first build after load, so Lifts is 0
// for the first frames. Readers must re-test every pass, never latch "absent".
// Log: one "Resort [present]" line on the first refresh after a load and whenever the bit changes. EverSeen is what the daily
// INFO lines wait for. The ownership sweep sets signs and runs first, so that first line reads "lifts 0". The first SetLifts after a
// load logs once more, marked "; census", even when the bit did not change, so a healthy load shows its lift count.

namespace SkiResortMod.Systems
{
    internal static class ResortPresence
    {
        public static int Signs { get; private set; }
        public static int Runs { get; private set; }
        public static int Lifts { get; private set; }
        public static int Trails { get; private set; }

        /// <summary>True after the ownership sweep failed: callers behave as before this bit existed.</summary>
        public static bool Unknown { get; private set; }

        /// <summary>Anything of ours seen since this load (the daily INFO lines stay silent until true).</summary>
        public static bool EverSeen { get; private set; }

        /// <summary>The bit. Fails open when the writers are unreliable.</summary>
        public static bool Present => Unknown || Signs > 0 || Runs > 0 || Trails > 0 || Lifts > 0;

        /// <summary>The bit without failing open: something of ours was counted. For writers of saved facts (SkiNewbornSystem's Local mark)
        /// that must not act on a guess.</summary>
        public static bool Counted => Signs > 0 || Runs > 0 || Trails > 0 || Lifts > 0;

        private static int s_Logged = -1;   // -1 nothing logged this load, 0 "no", 1 "yes"
        private static bool s_CensusLogged;  // the first SetLifts of this load has logged its line

        /// <summary>Per-load reset (SkiRunOwnershipSystem.OnGameLoadingComplete).</summary>
        public static void Reset()
        {
            Signs = Runs = Lifts = Trails = 0;
            Unknown = false;
            EverSeen = false;
            s_Logged = -1;
            s_CensusLogged = false;
        }

        public static void SetSignsRuns(int signs, int runs)
        {
            Signs = signs;
            Runs = runs;
            Refresh();
        }

        /// <summary>The live trail count (TrailSystem). Logs only when the bit changes.</summary>
        public static void SetTrails(int trails)
        {
            Trails = trails;
            Refresh();
        }

        public static void SetLifts(int lifts)
        {
            Lifts = lifts;
            bool first = !s_CensusLogged;
            s_CensusLogged = true;
            Refresh(first);
        }

        /// <summary>The ownership sweep is disabled: fail open (Present true), logged.</summary>
        public static void MarkUnknown()
        {
            Unknown = true;
            EverSeen = true;
            Refresh();
        }

        /// <param name="census">The first lift count of this load: log even when the bit did not change.</param>
        private static void Refresh(bool census = false)
        {
            if (Signs > 0 || Runs > 0 || Trails > 0 || Lifts > 0)
                EverSeen = true;
            int now = Present ? 1 : 0;
            if (now == s_Logged && !census)
                return;
            s_Logged = now;
            Mod.Log.Info($"Resort [present] {(now == 1 ? "yes" : "no")} (signs {Signs}, runs {Runs}, trails {Trails}, lifts {Lifts}" +
                         (census ? "; census" : "") + (Unknown ? "; ownership sweep disabled, bit held open" : "") + ")");
        }
    }
}
