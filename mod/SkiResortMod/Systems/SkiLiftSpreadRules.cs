// Lift spread (r62): skiers explore the mountain, avoid long lines and still lap the lift they just rode. Pure rules, host-tested (tests/LiftBatch
// LiftSpreadTests, LS-*). SkiCarrierSystem.Spread.cs applies them at a lift top and at a run's end; SkiRiderSystem.Day.cs at the lodge.
//   The field case (r59 field check, r61 diagnosis): every lodge fed its NEAREST lift only; at a run's end a skier lapped the run's NEAREST base
//   while its time allowed; a chain onto another run came only when that lap was refused. So the lodge's lift kept its skiers all day
//   (65-90 riders) while lifts reachable only by skiing, or sharing the base area, stayed empty.
//   The lift factor  every choice that leads to a lift (a top run by the lift at its end, a top transfer by its target, a choice at a run's
//                    end by the lift it leads to) is weighted by that lift: LineFactor (a wait as long as the ride halves it; never under
//                    LineFloor) x ExploreBonus for a lift the skier has not ridden today x StayBonus for the lift it just rode (it laps a
//                    lift a few times before it moves on) x ClosedShare for a lift that takes no riders now. A soft weight: PickTop's and
//                    PickRoute's classes stay (a route home first, the ability's fit), so a beginner is never sent down a run it does not fit.
//   The run's end    with time for a lap, the options are: lap the run's own base (the S1a / S1b default), lead out to another base within
//                    BottomReachM of the end (a shared base area: RunGraph.NearBases), or ski a Run exit whose run ends at another lift
//                    (one hop; its band must fit the skier, SkiCarrierRules.BandFits) at ChainShare. Each move must fit the skier's time
//                    (MoveInTime: the lap through that lift, plus the longer walk home from it for a day skier, plus HomeMarginFrames), so
//                    late in the day skiers drift back toward their lodge. One seeded weighted draw (SkiAbilityRules.PickSeed):
//                    deterministic per skier and frame window, no saved state.
//   The lodge        a lodge feeds every open lift whose base lies within EntryExtraM of its nearest one (the same 150 m a run's end
//                    reaches; at the hidden walk's 1.67 m/s that is 90 s of movement, about HomeMarginFrames = 30 game minutes, less than
//                    one lap), weighted by EntryWeight (the extra walk plus the line wait against EntryKneeS). Never a far lift: the hidden
//                    walk runs at about 300 m per game hour.
//   Feed             why a lift gets riders or not, for the "Skiers [lifts]" line: a lodge feeds it, skiers reach it (from a lodge's lift
//                    through top runs, top transfers, run ends and their base areas), or not: no run ends at its base and no top transfer
//                    reaches it (NoWayIn), or only runs and transfers from unfed lifts do (OnlyFromUnfed). An empty unfed lift is honest.
// Nothing is saved: the ridden-today memory is per load (SkiCarrierSystem.Spread.cs); a load starts every skier fresh.
// Pure file: System.Collections.Generic, Unity.Mathematics, SkiCarrierRules, SkiRunGraphRules and SkiLiftDayRules (scalar members Burst-safe).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why a lift gets riders (SkiLiftSpreadRules.Feed). Unknown = no graph.</summary>
    public enum LiftFeed : byte { Unknown = 0, Lodge = 1, Skiing = 2, NoWayIn = 3, OnlyFromUnfed = 4 }

    /// <summary>One option at a run's end: lap the run's own base, lead out to another base of the base area, or ski a run to another lift.</summary>
    public enum SpreadKind : byte { Lap = 0, Base = 1, Chain = 2 }

    public static class SkiLiftSpreadRules
    {
        /// <summary>A lift the skier has not ridden today weighs this much more (est): skiers explore the mountain.</summary>
        public const float ExploreBonus = 2f;
        /// <summary>The lift the skier just rode weighs this much more (est): it laps its lift a few times before it moves on. With two
        /// ridden lifts the stay share at a run's end is 1.5 / 2.5 = 60 %, so a skier laps a lift 2.5 times on average.</summary>
        public const float StayBonus = 1.5f;
        /// <summary>The line factor never falls under this (soft: a long line is avoided, never refused).</summary>
        public const float LineFloor = 0.1f;
        /// <summary>The line knee is the ride time, but at least this (s): a very short ride does not make every line look long.</summary>
        public const float LineKneeMinS = 60f;
        /// <summary>A lift that takes no riders now (closed, held, its top blocked) weighs this share: a run there still leads home.</summary>
        public const float ClosedShare = 0.1f;
        /// <summary>A run toward another lift weighs this share of a lead-out (est): one more run before the next lift.</summary>
        public const float ChainShare = 0.75f;
        /// <summary>Options at a run's end at most (a base area and its junctions; the rest are dropped, nearest first).</summary>
        public const int MaxOptions = 8;

        /// <summary>A lodge feeds the open lifts whose base lies at most this much farther than its nearest one (m): the reach of a run's end
        /// (BottomReachM). At the hidden walk speed that is EntryExtraM / WalkMps = 90 s of movement, about HomeMarginFrames.</summary>
        public const float EntryExtraM = SkiCarrierRules.BottomReachM;
        /// <summary>The entry knee (s): the extra walk plus the line wait at which an entry lift's weight halves (the walk of EntryExtraM).</summary>
        public const float EntryKneeS = EntryExtraM / SkiLiftDayRules.WalkMps;
        /// <summary>An entry lift never weighs less than this.</summary>
        public const float EntryFloor = 0.05f;

        /// <summary>A game day in sim frames (TimeSystem: 262,144): the ridden-today memory starts again each day.</summary>
        public const uint DayFrames = 262144u;

        // ================================================================ weights

        /// <summary>The line factor: 1 / (1 + (wait / knee)^2), knee = the ride (at least LineKneeMinS), never under LineFloor. A wait as long
        /// as the ride halves the weight (SkiRunGraphRules.LineBusy's "long").</summary>
        public static float LineFactor(float waitS, float rideS)
        {
            float x = math.max(0f, waitS) / math.max(LineKneeMinS, rideS);
            return math.max(LineFloor, 1f / (1f + x * x));
        }

        /// <summary>The lift factor of a choice that leads to a lift: LineFactor x ExploreBonus (not ridden today) x StayBonus (the lift just
        /// ridden) x ClosedShare (takes no riders now).</summary>
        public static float LiftFactor(float waitS, float rideS, bool riddenToday, bool justRidden, bool takesRiders)
        {
            float f = LineFactor(waitS, rideS);
            if (!riddenToday)
                f *= ExploreBonus;
            if (justRidden)
                f *= StayBonus;
            if (!takesRiders)
                f *= ClosedShare;
            return f;
        }

        /// <summary>The weight of an option at a run's end: a lap or a lead-out to another base = its lift factor; a run toward another lift
        /// = ChainShare x the lift factor, and 0 when its band does not fit the skier (a beginner never takes a harder run to explore).</summary>
        public static float OptionWeight(SpreadKind kind, byte tier, sbyte band, float liftFactor)
        {
            if (kind != SpreadKind.Chain)
                return math.max(0f, liftFactor);
            return SkiCarrierRules.BandFits(tier, band) ? ChainShare * math.max(0f, liftFactor) : 0f;
        }

        /// <summary>The weight of an entry lift: the extra walk past the nearest base (m) plus its line wait (s) against EntryKneeS; 0 past
        /// EntryExtraM.</summary>
        public static float EntryWeight(float extraWalkM, float waitS)
        {
            if (extraWalkM > EntryExtraM + 1e-3f)
                return 0f;
            float x = (math.max(0f, extraWalkM) / SkiLiftDayRules.WalkMps + math.max(0f, waitS)) / EntryKneeS;
            return math.max(EntryFloor, 1f / (1f + x * x));
        }

        /// <summary>A move to another lift fits the skier's day: the lap through it (<paramref name="lapFrames"/>: its line, its ride, a run)
        /// plus the longer hidden walk home from it (<paramref name="extraHomeM"/>: how much farther its base lies from the skier's lodge than
        /// the run's own base, at the walk speed) plus HomeMarginFrames before the deadline (SkiCarrierRules.AtBottom). Early in the day any
        /// reachable lift fits; late in the day a skier drifts back toward its lodge instead of ending far away.</summary>
        public static bool MoveInTime(uint now, uint deadline, bool hasDeadline, uint lapFrames, float extraHomeM)
        {
            uint walk = SkiLiftDayRules.WalkFrames(math.max(0f, extraHomeM));
            uint total = (uint)math.min((double)lapFrames + walk, 1e9);
            return SkiCarrierRules.AtBottom(now, deadline, hasDeadline, total, true) == BottomChoice.AnotherLap;
        }

        /// <summary>A weighted draw: index i with probability w[i] / sum over the seed; -1 when no weight is above 0. Deterministic.</summary>
        public static int Pick(IReadOnlyList<float> weights, int count, uint seed)
        {
            double total = 0;
            for (int i = 0; i < count; i++)
                total += math.max(0f, weights[i]);
            if (!(total > 0))
                return -1;
            double u = ((math.hash(new uint2(seed, 0x5B2Eu)) >> 8) * (1.0 / 16777216.0)) * total;
            int last = -1;
            for (int i = 0; i < count; i++)
            {
                double w = math.max(0f, weights[i]);
                if (w <= 0)
                    continue;
                last = i;
                if (u < w)
                    return i;
                u -= w;
            }
            return last;
        }

        // ================================================================ the ridden-today memory

        /// <summary>The bit of a lift (by its base station's entity index and version) in a skier's 64-bit ridden-today mask. Two lifts may
        /// share a bit (a resort with many lifts): the second then reads as ridden, which only drops its explore bonus.</summary>
        public static ulong LiftBit(int index, int version) => 1UL << (int)(math.hash(new int2(index, version)) & 63u);

        /// <summary>The game day of a sim frame (the day stamp before the calendar is known). The frame count starts at the load, not at
        /// midnight, so a day by it rolls mid-morning: callers use DayStamp once the TimeSystem is there.</summary>
        public static uint DayOf(uint frame) => frame / DayFrames;

        /// <summary>The game calendar day as the day stamp (r65: SkiDayRules.DayKey, the one day key of the mod, so the spread day rolls at
        /// midnight like the other day lines).</summary>
        public static uint DayStamp(int year, float normalizedDate, int daysPerYear) => (uint)SkiDayRules.DayKey(year, normalizedDate, daysPerYear);

        // ================================================================ the graph

        /// <summary>The lift a run leads to directly: its LiftBase exit, else its run-out; -1 when its end reaches a lift only through other
        /// runs, or none.</summary>
        public static int LeadLift(RunGraph g, int run)
        {
            RunExit e = g?.First(run, RunExitKind.LiftBase) ?? default;
            if (e.Kind == RunExitKind.None && g != null)
                e = g.First(run, RunExitKind.LiftRunOut);
            return e.Kind == RunExitKind.None ? -1 : e.Target;
        }

        /// <summary>Why each lift gets riders: a lodge feeds it (<paramref name="lodgeFed"/>), skiers reach it from a lodge's lift (top runs,
        /// top transfers, Run exits, the lift at a run's end and its base area: SkiRunGraphRules.Reachable with nearBases), or not: no run
        /// ends within reach of its base and no top transfer reaches it (NoWayIn), or only those of unfed lifts do (OnlyFromUnfed).</summary>
        public static LiftFeed[] Feed(RunGraph g, LiftGraph lg, IReadOnlyList<bool> lodgeFed)
        {
            int nl = lg?.Links?.Length ?? 0;
            var feed = new LiftFeed[nl];
            if (g == null || lg == null)
                return feed;
            SkiRunGraphRules.Reachable(g, lg, lodgeFed ?? new bool[nl], out bool[] fed, nearBases: true);
            var wayIn = new bool[nl];
            for (int r = 0; r < g.Exits.Length; r++)
            {
                foreach (RunExit e in g.Exits[r])
                    if ((e.Kind == RunExitKind.LiftBase || e.Kind == RunExitKind.LiftRunOut) && e.Target >= 0 && e.Target < nl)
                        wayIn[e.Target] = true;
                if (g.NearBases != null && r < g.NearBases.Length && g.NearBases[r] != null)
                    foreach (int l in g.NearBases[r])
                        if (l >= 0 && l < nl)
                            wayIn[l] = true;
            }
            for (int a = 0; a < nl; a++)
                foreach (LiftLink k in lg.Links[a])
                    if (k.Target >= 0 && k.Target < nl)
                        wayIn[k.Target] = true;
            for (int l = 0; l < nl; l++)
            {
                bool lodge = lodgeFed != null && l < lodgeFed.Count && lodgeFed[l];
                feed[l] = lodge ? LiftFeed.Lodge : fed[l] ? LiftFeed.Skiing : wayIn[l] ? LiftFeed.OnlyFromUnfed : LiftFeed.NoWayIn;
            }
            return feed;
        }

        /// <summary>The log phrase of an unfed lift's reason (the "Skiers [lifts]" line).</summary>
        public static string WhyText(LiftFeed f)
        {
            switch (f)
            {
                case LiftFeed.NoWayIn: return "no run ends at its base and no top transfer reaches it";
                case LiftFeed.OnlyFromUnfed: return "only runs or transfers from unfed lifts reach its base";
                case LiftFeed.Lodge: return "a lodge feeds it";
                case LiftFeed.Skiing: return "skiers reach it on the runs";
                default: return "no graph yet";
            }
        }
    }
}
