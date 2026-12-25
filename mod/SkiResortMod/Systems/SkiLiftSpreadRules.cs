// Lift spread: skiers explore the mountain, avoid long lines and still lap the lift they just rode. Pure rules, host-tested (tests/LiftBatch
// LiftSpreadTests, LS-*). SkiCarrierSystem.Spread.cs applies them at a lift top and at a run's end; SkiRiderSystem.Day.cs at the lodge.
// Every choice that leads to a lift is weighted by that lift (LineFactor, ExploreBonus, StayBonus, ClosedShare); a soft weight, so the
// ability's class rules stay. At a run's end the options are: lap the own base, lead out to another base, or chain onto another run.
// One seeded weighted draw (SkiAbilityRules.PickSeed): deterministic per skier and frame window, no saved state.
// Nothing is saved: the ridden-today memory is per load (SkiCarrierSystem.Spread.cs); a load starts every skier fresh.
// Pure file: System.Collections.Generic, System.Globalization, Unity.Mathematics, SkiCarrierRules, SkiRunGraphRules and SkiLiftDayRules (scalar members Burst-safe).
// Engine notes: EngineNotes/SkiLiftSpreadRules.md

using System.Collections.Generic;
using System.Globalization;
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

        /// <summary>A tram draws its riders from farther away (m, lodge to base station): guests walk across the base village to the big
        /// lift to the summit, so a lodge within this reach feeds a tram whatever its nearest lift is (EntryWeight still falls with the
        /// extra walk). Off-season SummerLodge has the same reach.</summary>
        public const float TramReachM = 400f;

        /// <summary>A tram's summer lodge: within TramReachM of its base station, or in its base area. It stays open for the sightseers
        /// (OffSeasonRules.CloseActionOf), and the tram runs only while one stands (LiftClosedRule.ClosedForLift with the intake).</summary>
        public static bool SummerLodge(float distanceM, bool sameBase) => distanceM <= TramReachM || sameBase;

        /// <summary>The lodge feeds this base as an entry lift: within EntryExtraM of its nearest lift's distance, or a tram within
        /// TramReachM of the lodge. The base area plays no part: it could only add a walk over TramReachM to a guest who has a nearer lift.</summary>
        public static bool FeedsEntry(float distanceM, float nearestM, bool tram) =>
            distanceM - nearestM <= EntryExtraM || (tram && distanceM <= TramReachM);

        /// <summary>EntryWeight of a tram: the same knee, no cut-off at EntryExtraM (FeedsEntry decides the reach).</summary>
        public static float EntryWeight(float extraWalkM, float waitS, bool tram)
        {
            if (!tram)
                return EntryWeight(extraWalkM, waitS);
            float x = (math.max(0f, extraWalkM) / SkiLiftDayRules.WalkMps + math.max(0f, waitS)) / EntryKneeS;
            return math.max(EntryFloor, 1f / (1f + x * x));
        }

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

        /// <summary>A move to another lift fits the skier's day: the budget of a lap through it (<paramref name="budgetFrames"/>,
        /// SkiCarrierRules.LapBudgetFrames: its line and the part of its ride past the grace) plus the longer hidden walk home from it
        /// (<paramref name="extraHomeM"/>: how much farther its base lies from the skier's lodge than the run's own base, at the walk speed)
        /// before the deadline (SkiCarrierRules.LapFits). Early in the day any reachable lift fits; late in the day a skier drifts back toward
        /// its lodge instead of ending far away.</summary>
        public static bool MoveInTime(uint now, uint deadline, bool hasDeadline, uint budgetFrames, float extraHomeM)
        {
            uint walk = SkiLiftDayRules.WalkFrames(math.max(0f, extraHomeM));
            uint total = (uint)math.min((double)budgetFrames + walk, 1e9);
            return SkiCarrierRules.LapFits(now, deadline, hasDeadline, total, true) == BottomChoice.AnotherLap;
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

        /// <summary>The game calendar day as the day stamp (SkiDayRules.DayKey, the one day key of the mod, so the spread day rolls at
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
        /// top transfers, Run and Split exits, the lift at a run's end and its base area: SkiRunGraphRules.Reachable with nearBases), or not: no run
        /// ends within reach of its base and no top transfer reaches it (NoWayIn), or only those of unfed lifts do (OnlyFromUnfed).
        /// A lift out of service (<paramref name="outOfService"/>, as in LodgeFedByLayout) carries nobody up: a lift that only its top leads
        /// to is OnlyFromUnfed. Null = every lift runs.</summary>
        public static LiftFeed[] Feed(RunGraph g, LiftGraph lg, IReadOnlyList<bool> lodgeFed, IReadOnlyList<bool> outOfService = null)
        {
            int nl = lg?.Links?.Length ?? 0;
            var feed = new LiftFeed[nl];
            if (g == null || lg == null)
                return feed;
            SkiRunGraphRules.Reachable(g, lg, lodgeFed ?? new bool[nl], out bool[] fed, nearBases: true, stands: outOfService);
            var others = new bool[nl];
            for (int l = 0; l < nl; l++)
            {
                bool lodge = lodgeFed != null && l < lodgeFed.Count && lodgeFed[l];
                if (lodge || fed[l])
                {
                    feed[l] = lodge ? LiftFeed.Lodge : LiftFeed.Skiing;
                    continue;
                }
                // a way in from ANOTHER lift (its runs, transfers, run-outs): the lift's own runs that lap back to its own base are no way
                // in (an island lift is NoWayIn, not "reached only from lifts without riders")
                for (int k = 0; k < nl; k++)
                    others[k] = k != l;
                SkiRunGraphRules.Reachable(g, lg, others, out bool[] fromOthers, nearBases: true);
                feed[l] = WayInFromOthers(l, fromOthers) ? LiftFeed.OnlyFromUnfed : LiftFeed.NoWayIn;
            }
            return feed;
        }

        /// <summary>The riders of the day before count until this hour: the first hour of the lifts, when the first riders of the day are still
        /// in the line or on the way up (a ride counts at the top).</summary>
        public const double RiddenUntilHour = SkiDayRules.LiftsOpenHour + 1.0;

        /// <summary>What the hub hears of a lift's layout feed. A lift that had a rider today never reads as unreached, whatever way the rider
        /// came (the nearest lift closed by snow, a lodge that is gone): Unknown then. After midnight the riders of the day before count until
        /// RiddenUntilHour, so the row does not come at night.</summary>
        public static LiftFeed FeedShown(LiftFeed layout, bool riddenToday, bool riddenYesterday, double hour)
        {
            bool ridden = riddenToday || (riddenYesterday && hour < RiddenUntilHour);
            return ridden && (layout == LiftFeed.NoWayIn || layout == LiftFeed.OnlyFromUnfed) ? LiftFeed.Unknown : layout;
        }

        /// <summary>A standing lodge that guests arrive at, seen by a skier yet or not: at a road, not a merged building (it holds skiers, it
        /// takes no arrivals), not destroyed, near the slopes as for a ski day (SkiDayRules.IsSlopeside), and open or closed by the resort for
        /// a while. One the player switched off feeds no lift.</summary>
        public static bool TakesArrivals(bool hasRoad, bool merged, bool destroyed, bool slopeside, bool open, bool closedByResort) =>
            hasRoad && !merged && !destroyed && slopeside && (open || closedByResort);

        /// <summary>The standing lodges are read again: not read yet this load, a lodge joined or left (<paramref name="set"/>), or the
        /// attraction worked everything out again (<paramref name="recompute"/>: a lodge moved, or lost its road while closed).</summary>
        public static bool ReadLodgesAgain(bool read, int set, int readSet, int recompute, int readRecompute) =>
            !read || set != readSet || recompute != readRecompute;

        /// <summary>The lodge side of the layout's Feed: for each lodge spot the nearest base within the walk and the bases FeedsEntry adds. A
        /// base lift the snow, the night or the season closed feeds nobody now, but its place is right. One out of service (<paramref name="outOfService"/>:
        /// the player closed it, or it has no power) is passed over for the nearest, as the guests walk on to the next one. It stays fed itself.
        /// With every lift in reach out of service the nearest counts.</summary>
        public static bool[] LodgeFedByLayout(IReadOnlyList<float2> lodges, IReadOnlyList<GraphLift> lifts, IReadOnlyList<bool> shuttle,
                                              IReadOnlyList<bool> outOfService)
        {
            int nl = lifts?.Count ?? 0;
            var fed = new bool[nl];
            for (int k = 0; lodges != null && k < lodges.Count; k++)
            {
                float nearest = float.MaxValue, nearestRuns = float.MaxValue;
                for (int l = 0; l < nl; l++)
                {
                    float d = math.distance(lodges[k], lifts[l].Base);
                    nearest = math.min(nearest, d);
                    if (outOfService == null || l >= outOfService.Count || !outOfService[l])
                        nearestRuns = math.min(nearestRuns, d);
                }
                if (nearestRuns <= SkiLiftDayRules.LiftReachM)
                    nearest = nearestRuns;
                if (nearest > SkiLiftDayRules.LiftReachM)
                    continue;
                for (int l = 0; l < nl; l++)
                {
                    float d = math.distance(lodges[k], lifts[l].Base);
                    fed[l] |= d <= SkiLiftDayRules.LiftReachM && FeedsEntry(d, nearest, shuttle != null && l < shuttle.Count && shuttle[l]);
                }
            }
            return fed;
        }

        /// <summary>Whether lift <paramref name="l"/> is reached from the other lifts (SkiRunGraphRules.Reachable seeded with every lift but
        /// l): seeds stay marked, so l counts only when the spread reached it.</summary>
        public static bool WayInFromOthers(int l, bool[] fromOthers) => fromOthers != null && l >= 0 && l < fromOthers.Length && fromOthers[l];

        /// <summary>Why no lodge feeds a lift, for the "Skiers [lifts]" line: no lodge stands (<paramref name="nearestM"/> null), the
        /// nearest lodge beyond the walk, or a nearer lift takes its skiers. Without <paramref name="distance"/> it is the line's compare
        /// key: a nearest-lodge distance that wobbles does not rewrite the line.</summary>
        public static string LodgeText(float? nearestM, bool distance)
        {
            if (nearestM == null)
                return "no lodge stands at a road";
            float best = nearestM.Value;
            string d = distance ? best.ToString("F0", CultureInfo.InvariantCulture) : "~";
            return best > SkiLiftDayRules.LiftReachM
                ? $"no lodge feeds it: the nearest lodge is {d} m away, past the {SkiLiftDayRules.LiftReachM.ToString("F0", CultureInfo.InvariantCulture)} m walk"
                : $"no lodge feeds it: the nearest lodge, {d} m away, feeds a nearer lift";
        }

        /// <summary>The log phrase of an unfed lift's reason (the "Skiers [lifts]" line).</summary>
        public static string WhyText(LiftFeed f)
        {
            switch (f)
            {
                case LiftFeed.NoWayIn: return "no lodge in reach and no run or transfer from another lift reaches its base";
                case LiftFeed.OnlyFromUnfed: return "only runs or transfers from unfed lifts reach its base";
                case LiftFeed.Lodge: return "a lodge feeds it";
                case LiftFeed.Skiing: return "skiers reach it on the runs";
                default: return "no graph yet";
            }
        }
    }
}
