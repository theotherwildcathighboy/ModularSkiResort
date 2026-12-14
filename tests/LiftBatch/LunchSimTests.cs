// LunchSimTests - r12 (test slot 6 finding 1): a day of lunch decisions over many skiers and seeds. Where-tags `lunchsim/LT-n`.
// Slot 6 (main e6c34326, Mt Corwen, 41-53 day skiers in custody): 11 lunches over the day, first start 12:05, peak 6 at 13:26, at 12:30
// only 2 of 5 lodges had a luncher. Question: the design working at low volume, or a bias?
// The model (pure, from the real rules): a skier enters a base line, waits, rides (SkiLiftDayRules.RideFrames at the catalog speed), unloads
// at the top, skis down (RunDownFrames x 0.6-1.4: skiers differ) and enters the line of a random lift. The base line arrival and the top
// unload are the two decision points (T351 design 4.2). Taker, hungry minute and stay are the real hashes (SkiLunchRules). The lodge is
// PickLodge over the station's links with the seats the slot read (assumed link map below: the slot's per-lodge station counts 3/3/3/1/1
// over 7 linked stations; the real distances were not read). Two rules:
//   Old   a lunch starts at the first decision point at or after the hungry minute (main e6c34326).
//   Lead  r12: at the decision point nearest the hungry minute (SkiLunchRules.HungryAt with LeadMinutes of the gap to the next point).
//   Seats r12: Lead, and the lodge: the nearest on half the draws, else drawn by free seats among the lodges in reach (PickLodgeBySeats).
// Resorts: "Corwen" = the slot's four loops (one way 1315 m fixed grip, 438 m fixed grip, 1722 m gondola, 1209 m detachable: rides of
// 2.9 h, 58 min, 1.7 h and 1.3 h); "compact" = three short lifts (300-600 m: rides of 26-40 game minutes; a simulation frame moves a
// carrier in real time, a game minute is 182 frames, so even a short lift takes half a game hour).
// - LT-1 the diagnosis: Old starts a lunch about half a lap after the hungry minute (Corwen +39 min, the peak past 13:00 on most days;
//        compact +20 min), never before it.
// - LT-2 the fix: Corwen, Lead: the mean start is the hungry minute within 12 min, more takers lunch, the peak of skiers at lunch falls
//        12:00-13:00 at a resort's volume (400 skiers); no start before 11:15 or after 13:45.
// - LT-3 compact resort: Lead centers the start too (within 6 min) and never takes fewer lunches.
// - LT-4 the slot's volume (45 skiers, 400 days): the proposed slot checks (peak 11:45-13:15, mean start 11:50-12:50, every nearest
//        lodge a lunch) pass on 90 % of the days under Lead and tell the rules apart; the old wording "every linked lodge present at
//        12:30" fails under either rule (a lodge that is never the nearest gets only the overflow: design 4.2 "spread by geography").
// - LT-5 the seat-weighted pick (Seats vs Lead): every lodge in reach of a station has a lunch on 90 % of the days at 45 skiers; the
//        Grand (no station's nearest) takes a real share; the walk grows by at most 50 m a lunch; the timing checks still pass; a
//        resort with one lodge per station picks exactly as Lead.
// - LT-6 (r12/lunch2, test slot 7: all 9 lunches at the Mid lodge) the real Corwen link table and lifts (CorwenReal). With the old
//        boarding a base arrival is rarely a decision point (the board pass boards before the line pass asks: Race), so almost every lunch
//        starts at a top and the base lodges miss most days; with SkiLunchRules.HoldForAsk every base arrival asks, the lodges share the
//        lunches (none over 60 %), and the timing is better than the race's. The assumed maps above never modeled the race (LT-1..LT-5
//        are unchanged: they asked at every base arrival, as the fix now does).
// - LT-7 (r14/lunch3, test slot 8: the busiest lunch hour 13:30-14:30) in LunchSim8Tests.cs: the slot's Gully day as a fixture, the
//        cause, idea 3, and the Late rule (SkiLunchRules.NotTooLate + LateStayMinutes) on the fixture and the real Corwen link table.
// LIFTBATCH_ONLY=lunchsim prints the table (LUNCHSIM lines) and runs only these checks.

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static partial class LunchSimTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        private enum Rule
        {
            Old,
            Lead,
            Seats,
            Late,     // r14/lunch3: Seats, and NotTooLate + LateStayMinutes (the mod's rule from r14)
            Late60,   // r14/lunch3: Late with 60 minutes for LateMinutes (the alternative in the report)
        }

        private struct Lift
        {
            public float OneWayM, Speed;
            public int BaseStation, TopStation;
            public uint RideOverride;    // r12/lunch2: the observed ride (the tram's shuttle has no catalog speed); 0 = RideFrames
            public double LineWaitMin;   // the most a rider waits in this line (game minutes, uniform draw); the old resorts: 5
            public double AskOld;        // r12/lunch2: the share of base arrivals the old boarding asks (the race, Race below); 1 = all

            public Lift(float oneWayM, float speed, int baseStation, int topStation, uint rideOverride = 0, double lineWaitMin = 5.0,
                        double askOld = 1.0)
            {
                OneWayM = oneWayM;
                Speed = speed;
                BaseStation = baseStation;
                TopStation = topStation;
                RideOverride = rideOverride;
                LineWaitMin = lineWaitMin;
                AskOld = askOld;
            }

            public uint Ride => RideOverride > 0 ? RideOverride : SkiLiftDayRules.RideFrames(OneWayM, Speed);
        }

        private struct Lodge
        {
            public string Name;
            public int Seats, Others;

            public Lodge(string name, int seats, int others)
            {
                Name = name;
                Seats = seats;
                Others = others;
            }
        }

        private sealed class Resort
        {
            public string Name;
            public Lift[] Lifts;
            public Lodge[] Lodges;
            public List<(int lodge, float dist)>[] Links;   // per station
            public int[] Entry;      // r12/lunch2: the lifts a new skier enters first (null = any lift)
            public int[][] NextOf;   // r12/lunch2: per lift, the lifts its top's runs lead to (null = any lift)
        }

        private struct Point
        {
            public int Minute, Rider, Station;
            public uint GapFrames;
            public bool Base;
        }

        private sealed class DayOut
        {
            public int Riders, Takers, Lunched, Early, First = int.MaxValue, Last = int.MinValue, PeakMinute = -1, PeakCount;
            public long SumStart, SumHungry, SumDelta;
            public double SumWalk;
            public readonly int[] PresentAt1230 = new int[8], LunchesAt = new int[8];
            public int AtBase;   // r12/lunch2: lunches decided at a base line arrival
            public long SumDeltaBase;
            public int BusyFrom = -1;   // r14/lunch3: the start of the busiest hour (BusiestHour)
        }

        private sealed class Agg
        {
            public int Days, Riders, Takers, Lunched, Early, First = int.MaxValue, Last = int.MinValue, PeakIn12To13;
            public int SlotPeak, SlotMean, SlotLodges, SlotAll;   // the proposed slot checks (SlotCheck), days that pass each and all
            public int SlotReach, SlotAllReach;   // r12: every lodge in reach of a station has a lunch; with peak and mean
            public long SumStart, SumHungry, SumDelta;
            public double SumWalk;
            public readonly List<int> Peaks = new List<int>();
            public readonly int[] PresentDays = new int[8];
            public readonly long[] Lunches = new long[8];
            public readonly int[] LunchDays = new int[8];   // r12/lunch2: days with at least one lunch at this lodge
            public int LodgesPresentSum, AtBase;
            public long SumDeltaBase;
            public int BusyOk, BusyMeanOk;   // r14/lunch3: days with the busiest hour in 11:45-13:15; and the mean start in 12:00-12:45
            public readonly List<int> Busy = new List<int>();

            public double MaxShare()
            {
                double m = 0.0;
                for (int l = 0; l < Lunches.Length; l++)
                    m = Math.Max(m, LunchShare(l));
                return m;
            }

            public double DayShare(int lodge) => Days > 0 ? (double)LunchDays[lodge] / Days : 0.0;

            public double TakeShare => Takers > 0 ? (double)Lunched / Takers : 0.0;
            public double MeanStart => Lunched > 0 ? (double)SumStart / Lunched : 0.0;
            public double MeanHungry => Lunched > 0 ? (double)SumHungry / Lunched : 0.0;
            public double MeanDelta => Lunched > 0 ? (double)SumDelta / Lunched : 0.0;
            public double PeakShare => Days > 0 ? (double)PeakIn12To13 / Days : 0.0;
            public double MeanWalk => Lunched > 0 ? SumWalk / Lunched : 0.0;
            public double LunchShare(int lodge) => Lunched > 0 ? (double)Lunches[lodge] / Lunched : 0.0;

            public int MedianPeak()
            {
                if (Peaks.Count == 0)
                    return -1;
                var s = new List<int>(Peaks);
                s.Sort();
                return s[s.Count / 2];
            }

            public int MedianBusy()
            {
                if (Busy.Count == 0)
                    return -1;
                var s = new List<int>(Busy);
                s.Sort();
                return s[s.Count / 2];
            }
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Resort corwen = Corwen(), compact = Compact();
            Agg cOld = Many(corwen, 400, 60, Rule.Old), cLead = Many(corwen, 400, 60, Rule.Lead);
            Agg kOld = Many(compact, 400, 60, Rule.Old), kLead = Many(compact, 400, 60, Rule.Lead);
            Agg sOld = Many(corwen, 45, 400, Rule.Old), sLead = Many(corwen, 45, 400, Rule.Lead);
            Agg cSeats = Many(corwen, 400, 60, Rule.Seats), kSeats = Many(compact, 400, 60, Rule.Seats), sSeats = Many(corwen, 45, 400, Rule.Seats);
            Line(corwen, 400, Rule.Old, cOld);
            Line(corwen, 400, Rule.Lead, cLead);
            Line(compact, 400, Rule.Old, kOld);
            Line(compact, 400, Rule.Lead, kLead);
            Line(corwen, 45, Rule.Old, sOld);
            Line(corwen, 45, Rule.Lead, sLead);
            Line(corwen, 400, Rule.Seats, cSeats);
            Line(compact, 400, Rule.Seats, kSeats);
            Line(corwen, 45, Rule.Seats, sSeats);
            Lt1Diagnosis(cOld, kOld);
            Lt2Fix(cOld, cLead);
            Lt3Compact(kOld, kLead);
            Lt4SlotVolume(corwen, sOld, sLead);
            Lt5Seats(corwen, cLead, cSeats, kLead, kSeats, sLead, sSeats);
            Lt6Real();
            Lt7Slot8();
            s_Check = null;
        }

        // ------------------------------------------------------------ the resorts

        /// <summary>Stations: lift i has base 2i and top 2i+1. Lodges and their seats / others inside are the slot's 12:30 read.</summary>
        private static Resort Corwen()
        {
            var r = new Resort
            {
                Name = "Corwen",
                Lifts = new[]
                {
                    new Lift(1315f, 2.5f, 0, 1),   // 276 chairs, 2630 m loop: fixed grip (the Gully: 2.9 game hours up)
                    new Lift(438f, 2.5f, 2, 3),    // 92 chairs, 876 m loop: fixed grip
                    new Lift(1722f, 5.5f, 4, 5),   // 56 cabins, 3445 m loop: gondola
                    new Lift(1209f, 5.0f, 6, 7),   // 86 chairs, 2418 m loop: detachable
                },
                Lodges = new[]
                {
                    new Lodge("A-frame", 100, 70), new Lodge("Grand", 300, 111), new Lodge("Chalet", 200, 0), new Lodge("Summit", 135, 0),
                    new Lodge("Hut", 55, 0),
                },
                Links = NewLinks(8),
            };
            // assumed map: 7 linked stations (lift 1's top has none), station counts per lodge 3/3/3/1/1 as in the slot's lunchread
            Link(r, 0, 0, 80f);
            Link(r, 0, 1, 150f);   // Gully base: A-frame nearer than the Grand
            Link(r, 1, 3, 60f);    // Gully top: the Summit
            Link(r, 2, 2, 70f);    // lift 1 base: the Chalet
            Link(r, 4, 0, 90f);
            Link(r, 4, 1, 160f);   // gondola base: A-frame nearer than the Grand
            Link(r, 5, 4, 50f);    // gondola top: the Hut
            Link(r, 6, 2, 60f);
            Link(r, 6, 0, 170f);
            Link(r, 6, 1, 190f);   // detachable base: the Chalet first
            Link(r, 7, 2, 120f);   // detachable top: the Chalet
            return r;
        }

        // r12/lunch2: the real Corwen of test slot 7 (bridgeTS3parties). Lifts from the slot's Mod.log ("Lifts [state]", "ChairPinSystem
        // [loop]", "TramShuttle [rebuild]"), links from `rider lunchlinks` (D-lunchlinks-1530.json, plan meters), seats and others from the
        // 14:00 lunchread. Stations: lift i has base 2i and top 2i+1.
        //   0 Gully        fixed grip 2630 m loop (1315 one way, 2.5 m/s, 276 chairs): base 467601 (A-frame 46.4, Grand 104.3), top 519880 (Mid 32.5)
        //   1 First Time   fixed grip 876 m loop (438, 92 chairs): base 467600 (A-frame 157.5, Grand 177.4), top 519879 (no lodge)
        //   2 Gondola      3445 m loop (1722, 5.5 m/s, 56 cabins): base 452532 (A-frame 103.3, Grand 155.0), top 173380 (Summit 69.7)
        //   3 Tram         shuttle, 1350.6 m path, trip 147.6 s + 60 s dwell: base 618372 (no lodge), top 173379 (Hut 49.9, Mid 194.7)
        //   4 Detachable   2418 m loop (1209, 5.0 m/s, 86 chairs): base 925826 (no lodge, the upper mountain), top 884355 (Mid 54.6)
        // AskOld (the race, estimated, not measured): a fixed grip has a chair with a free seat in the 14 m station circle at every board
        // pass (9.5 m spacing), the detachable too; the gondola's 61.5 m spacing leaves a pass without a cabin now and then; the tram's
        // cabin stands at the base for its 60 s dwell of a 415 s cycle, so most riders wait through a line pass.
        // Where a run leads is not read in game (the slot logged "7 run ends at a lift, 4 onto another run"): two assumed maps.
        //   spread   every top's runs lead to any lift's line (the First Time top to the base area only)
        //   upper    half the runs off the Gully, tram and detachable tops end at the detachable's base (riders lap the upper mountain)
        private const uint TramRideFrames = 10700u, TramWaitFrames = 24900u;   // 60 s dwell + 147.6 s trip; one 415 s cycle

        private static Resort CorwenReal(bool upper)
        {
            int[] any = { 0, 1, 2, 3, 4 }, baseArea = { 0, 1, 2, 3 }, upperLoop = { 4, 4, 4, 4, 0, 1, 2, 3 };
            var r = new Resort
            {
                Name = upper ? "Real/up" : "Real",
                Lifts = new[]
                {
                    new Lift(1315f, 2.5f, 0, 1, askOld: 0.05),
                    new Lift(438f, 2.5f, 2, 3, askOld: 0.05),
                    new Lift(1722f, 5.5f, 4, 5, askOld: 0.15),
                    new Lift(1350.6f, 0f, 6, 7, TramRideFrames, TramWaitFrames / SkiLunchRules.FramesPerMinute, 0.85),
                    new Lift(1209f, 5.0f, 8, 9, askOld: 0.05),
                },
                Lodges = new[]
                {
                    new Lodge("A-frame", 100, 73), new Lodge("Grand", 300, 114), new Lodge("Mid", 200, 0), new Lodge("Summit", 135, 0),
                    new Lodge("Hut", 55, 0),
                },
                Links = NewLinks(10),
                Entry = baseArea,
                NextOf = upper ? new[] { upperLoop, baseArea, baseArea, upperLoop, upperLoop } : new[] { any, baseArea, any, any, any },
            };
            Link(r, 0, 0, 46.4f);
            Link(r, 0, 1, 104.3f);
            Link(r, 1, 2, 32.5f);
            Link(r, 2, 0, 157.5f);
            Link(r, 2, 1, 177.4f);
            Link(r, 4, 0, 103.3f);
            Link(r, 4, 1, 155.0f);
            Link(r, 5, 3, 69.7f);
            Link(r, 7, 4, 49.9f);
            Link(r, 7, 2, 194.7f);
            Link(r, 9, 2, 54.6f);
            return r;
        }

        private static Resort Compact()
        {
            var r = new Resort
            {
                Name = "compact",
                Lifts = new[] { new Lift(400f, 5.0f, 0, 1), new Lift(600f, 5.0f, 2, 3), new Lift(300f, 2.5f, 4, 5) },
                Lodges = new[] { new Lodge("Base", 200, 40), new Lodge("Top", 100, 0) },
                Links = NewLinks(6),
            };
            Link(r, 0, 0, 60f);
            Link(r, 2, 0, 120f);
            Link(r, 4, 0, 90f);
            Link(r, 1, 1, 40f);
            Link(r, 3, 1, 150f);
            return r;
        }

        private static List<(int, float)>[] NewLinks(int stations)
        {
            var a = new List<(int, float)>[stations];
            for (int i = 0; i < stations; i++)
                a[i] = new List<(int, float)>();
            return a;
        }

        private static void Link(Resort r, int station, int lodge, float dist) => r.Links[station].Add((lodge, dist));

        // ------------------------------------------------------------ one day

        private const int DayKey = 24338;
        private const int FromMinute = 7 * 60 + 30, ToMinute = 15 * 60;

        private static int ToMinutes(uint frames) => (int)Math.Round(frames / SkiLunchRules.FramesPerMinute);

        private static Agg Many(Resort resort, int riders, int seeds, Rule rule, bool race = false, int permille = MainPermille)
        {
            var agg = new Agg();
            for (int s = 0; s < seeds; s++)
            {
                DayOut d = Day(resort, riders, 7919 * (s + 1), rule, race, permille);
                agg.AtBase += d.AtBase;
                agg.SumDeltaBase += d.SumDeltaBase;
                agg.Days++;
                agg.Riders += d.Riders;
                agg.Takers += d.Takers;
                agg.Lunched += d.Lunched;
                agg.Early += d.Early;
                agg.SumStart += d.SumStart;
                agg.SumHungry += d.SumHungry;
                agg.SumDelta += d.SumDelta;
                agg.SumWalk += d.SumWalk;
                if (d.Lunched > 0)
                {
                    agg.First = Math.Min(agg.First, d.First);
                    agg.Last = Math.Max(agg.Last, d.Last);
                    agg.Peaks.Add(d.PeakMinute);
                    if (d.PeakMinute >= 12 * 60 && d.PeakMinute <= 13 * 60)
                        agg.PeakIn12To13++;
                    agg.Busy.Add(d.BusyFrom);
                    bool busyOk = d.BusyFrom >= BusyFromMin && d.BusyFrom <= BusyFromMax;
                    agg.BusyOk += busyOk ? 1 : 0;
                    agg.BusyMeanOk += busyOk && d.SumStart >= (long)MeanMin * d.Lunched && d.SumStart <= (long)MeanMax * d.Lunched ? 1 : 0;
                }
                int present = 0;
                for (int l = 0; l < resort.Lodges.Length; l++)
                {
                    if (d.PresentAt1230[l] > 0)
                    {
                        agg.PresentDays[l]++;
                        present++;
                    }
                    agg.Lunches[l] += d.LunchesAt[l];
                    if (d.LunchesAt[l] > 0)
                        agg.LunchDays[l]++;
                }
                agg.LodgesPresentSum += present;
                bool peak = d.Lunched > 0 && d.PeakMinute >= SlotPeakFrom && d.PeakMinute <= SlotPeakTo;
                bool mean = d.Lunched > 0 && d.SumStart >= (long)SlotMeanFrom * d.Lunched && d.SumStart <= (long)SlotMeanTo * d.Lunched;
                bool lodges = true;
                foreach (int l in NearestLodges(resort))
                    lodges &= d.LunchesAt[l] > 0;
                agg.SlotPeak += peak ? 1 : 0;
                agg.SlotMean += mean ? 1 : 0;
                agg.SlotLodges += lodges ? 1 : 0;
                agg.SlotAll += peak && mean && lodges ? 1 : 0;
                bool reach = true;
                foreach (int l in ReachLodges(resort))
                    reach &= d.LunchesAt[l] > 0;
                agg.SlotReach += reach ? 1 : 0;
                agg.SlotAllReach += peak && mean && reach ? 1 : 0;
            }
            return agg;
        }

        /// <summary>The proposed slot checks for one ski day (replacing T351A section 6 step 2's "peak 12:00-13:00" and "every linked lodge
        /// present at 12:30", which a day at the slot's volume fails often under a correct rule: LT-4): the peak of skiers at lunch
        /// 11:45-13:15 (later by StayShiftMin), the mean start 11:50-12:50, and every lodge that is the nearest linked lodge of a station has a lunch that day.</summary>
        private const int SlotPeakFrom = 11 * 60 + 45, SlotPeakTo = 13 * 60 + 15 + StayShiftMin, SlotMeanFrom = 11 * 60 + 50, SlotMeanTo = 12 * 60 + 50;

        /// <summary>The lodges that are the nearest link of at least one station (PickLodge's first choice there).</summary>
        private static List<int> NearestLodges(Resort resort)
        {
            var set = new List<int>();
            foreach (List<(int lodge, float dist)> links in resort.Links)
            {
                int best = -1;
                float bd = float.MaxValue;
                foreach ((int lodge, float dist) in links)
                    if (dist < bd)
                    {
                        bd = dist;
                        best = lodge;
                    }
                if (best >= 0 && !set.Contains(best))
                    set.Add(best);
            }
            return set;
        }

        /// <summary>r12: the lodges in reach of at least one station (within ReachExtraM of the station's nearest link; seats aside).</summary>
        private static List<int> ReachLodges(Resort resort)
        {
            var set = new List<int>();
            foreach (List<(int lodge, float dist)> links in resort.Links)
            {
                float bd = float.MaxValue;
                foreach ((int _, float dist) in links)
                    bd = Math.Min(bd, dist);
                foreach ((int lodge, float dist) in links)
                    if (dist <= bd + SkiLunchRules.ReachExtraM && !set.Contains(lodge))
                        set.Add(lodge);
            }
            return set;
        }

        /// <summary>One day: every skier's decision points (the line arrival and the top unload of each lap) from its arrival to 15:00, then
        /// all points in time order through the rule, PickLodge with the seats and our lunchers at that minute.</summary>
        /// <summary>One day. <paramref name="race"/> (r12/lunch2, the old boarding): a base line arrival is a decision point only on the
        /// share of arrivals the lift's AskOld gives (the line pass asks only a rider still in line, and the board pass, twice as often and
        /// first in the frame, boards a ready rider whenever a carrier with a free seat is at the base). Its own random stream, so the
        /// arrivals and the rides are the same with and without the race.</summary>
        private static DayOut Day(Resort resort, int riders, int seed, Rule rule, bool race = false, int permille = MainPermille)
        {
            var rng = new Random(seed);
            var ask = new Random(seed ^ 0x5A17);
            var points = new List<Point>(riders * 8);
            for (int i = 0; i < riders; i++)
            {
                double t = FromMinute + rng.NextDouble() * (11 * 60 + 30 - FromMinute);   // taken into custody 07:30-11:30
                int lift = resort.Entry != null ? resort.Entry[rng.Next(resort.Entry.Length)] : rng.Next(resort.Lifts.Length);
                while (t < ToMinute)
                {
                    Lift lf = resort.Lifts[lift];
                    uint ride = lf.Ride, down = SkiLiftDayRules.RunDownFrames(lf.OneWayM);
                    if (!race || ask.NextDouble() < lf.AskOld)
                        points.Add(new Point { Minute = (int)t, Rider = i, Station = lf.BaseStation, GapFrames = ride, Base = true });   // a base line arrival
                    t += rng.NextDouble() * lf.LineWaitMin + ride / SkiLunchRules.FramesPerMinute;                       // the line, the ride
                    points.Add(new Point { Minute = (int)t, Rider = i, Station = lf.TopStation, GapFrames = down });    // the top unload
                    t += down / SkiLunchRules.FramesPerMinute * (0.6 + rng.NextDouble() * 0.8);                       // the run down
                    int[] next = resort.NextOf?[lift];
                    lift = next != null ? next[rng.Next(next.Length)] : rng.Next(resort.Lifts.Length);
                }
            }
            points.Sort((a, b) => a.Minute != b.Minute ? a.Minute.CompareTo(b.Minute) : a.Rider.CompareTo(b.Rider));

            var d = new DayOut { Riders = riders };
            var taker = new bool[riders];
            var hungry = new int[riders];
            var stay = new int[riders];
            var lunched = new bool[riders];
            int baseIndex = seed;   // seeds are 7,919 apart: no two days share a citizen index
            for (int i = 0; i < riders; i++)
            {
                taker[i] = SkiLunchRules.IsTaker(baseIndex + i, 1, DayKey, permille);
                hungry[i] = SkiLunchRules.HungryMinute(baseIndex + i, 1, DayKey);
                stay[i] = SkiLunchRules.StayMinutes(baseIndex + i, 1, DayKey);
                if (taker[i])
                    d.Takers++;
            }
            var atLunch = new int[24 * 60];
            var lunches = new List<(int lodge, int from, int to)>();
            var cands = new List<LunchCandidate>();
            foreach (Point p in points)
            {
                int i = p.Rider;
                if (!taker[i] || lunched[i])
                    continue;
                int lead = rule != Rule.Old ? SkiLunchRules.LeadMinutes(p.GapFrames) : 0;
                if (!SkiLunchRules.HungryAt(p.Minute, hungry[i], lead))
                    continue;
                if (rule >= Rule.Late && !SkiLunchRules.NotTooLate(p.Minute, hungry[i], LateOf(rule)))
                    continue;
                List<(int lodge, float dist)> links = resort.Links[p.Station];
                if (links.Count == 0)
                    continue;
                cands.Clear();
                foreach ((int lodge, float dist) in links)
                {
                    int ours = 0;
                    foreach ((int l, int from, int to) in lunches)
                        if (l == lodge && from <= p.Minute && p.Minute < to)
                            ours++;
                    Lodge lo = resort.Lodges[lodge];
                    cands.Add(new LunchCandidate(lodge, dist, lo.Seats, lo.Others, ours, 0));
                }
                int pick = rule >= Rule.Seats
                    ? SkiLunchRules.PickLodgeBySeats(cands, 1, SkiLunchRules.PickDraw(baseIndex + i, 1, DayKey))
                    : SkiLunchRules.PickLodge(cands, 1);
                if (pick < 0)
                    continue;
                int st = rule >= Rule.Late ? SkiLunchRules.LateStayMinutes(p.Minute, hungry[i], stay[i]) : stay[i];
                int at = cands[pick].Key, end = p.Minute + st;
                lunched[i] = true;
                lunches.Add((at, p.Minute, end));
                d.Lunched++;
                d.LunchesAt[at]++;
                if (p.Base)
                {
                    d.AtBase++;
                    d.SumDeltaBase += p.Minute - hungry[i];
                }
                d.SumWalk += cands[pick].DistM;
                d.SumStart += p.Minute;
                d.SumHungry += hungry[i];
                d.SumDelta += p.Minute - hungry[i];
                if (p.Minute < hungry[i])
                    d.Early++;
                d.First = Math.Min(d.First, p.Minute);
                d.Last = Math.Max(d.Last, p.Minute);
                for (int m = p.Minute; m < end && m < atLunch.Length; m++)
                    atLunch[m]++;
                if (p.Minute <= 12 * 60 + 30 && 12 * 60 + 30 < end)
                    d.PresentAt1230[at]++;
            }
            for (int m = 0; m < atLunch.Length; m++)
                if (atLunch[m] > d.PeakCount)
                {
                    d.PeakCount = atLunch[m];
                    d.PeakMinute = m;
                }
            d.BusyFrom = BusiestHour(atLunch);
            return d;
        }

        // ------------------------------------------------------------ the checks

        /// <summary>The mechanism, pinned: "the first point after the hungry minute" starts a lunch about half a lap late (a lap is a game
        /// hour or more even on a short lift), so the peak moves past 13:00 on a big mountain.</summary>
        private static void Lt1Diagnosis(Agg cOld, Agg kOld)
        {
            const string W = "lunchsim/LT-1";
            s_Check(cOld.MeanDelta > 25.0, W, $"Corwen Old: lunches start {cOld.MeanDelta:F1} min after the hungry minute (the bias: > 25)");
            s_Check(cOld.PeakShare < 0.5, W, $"Corwen Old, 400 skiers: the peak falls 12:00-13:00 on {cOld.PeakShare:P0} of the days (the bias: < 50 %)");
            s_Check(kOld.MeanDelta > 10.0, W, $"compact Old: {kOld.MeanDelta:F1} min after the hungry minute (the same bias, smaller: > 10)");
            s_Check(cOld.Early == 0 && kOld.Early == 0, W, "Old: never a start before the hungry minute");
        }

        /// <summary>The lead rule: the start centers on the hungry minute (what is left is the 11:15 floor and the 90-minute cap), more
        /// takers find a decision point in the window, the peak falls 12:00-13:00 at a resort's volume, the window holds.</summary>
        private static void Lt2Fix(Agg cOld, Agg cLead)
        {
            const string W = "lunchsim/LT-2";
            s_Check(Math.Abs(cLead.MeanDelta) <= 12.0, W, $"Corwen Lead: mean start - hungry {cLead.MeanDelta:F1} min (need within 12)");
            s_Check(cLead.TakeShare >= cOld.TakeShare + 0.05, W,
                    $"Corwen Lead: {cLead.TakeShare:P0} of the takers lunch vs Old {cOld.TakeShare:P0} (need 5 points more)");
            s_Check(cLead.PeakShare >= 0.9, W, $"Corwen Lead, 400 skiers: the peak falls 12:00-13:00 on {cLead.PeakShare:P0} of the days (need 90 %)");
            s_Check(cLead.First >= SkiLunchRules.HungryFromMinute && cLead.Last <= SkiLunchRules.LastStartMinute, W,
                    $"Corwen Lead: starts {Hm(cLead.First)}-{Hm(cLead.Last)} (need 11:15-13:45)");
        }

        /// <summary>A compact resort: the lead rule centers the start too and never takes fewer lunches.</summary>
        private static void Lt3Compact(Agg kOld, Agg kLead)
        {
            const string W = "lunchsim/LT-3";
            s_Check(Math.Abs(kLead.MeanDelta) <= 6.0, W, $"compact Lead: mean start - hungry {kLead.MeanDelta:F1} min (need within 6)");
            s_Check(kLead.TakeShare >= kOld.TakeShare - 0.01, W,
                    $"compact: take share Lead {kLead.TakeShare:P0} vs Old {kOld.TakeShare:P0} (never fewer)");
            s_Check(kLead.PeakShare >= 0.95, W, $"compact Lead: the peak falls 12:00-13:00 on {kLead.PeakShare:P0} of the days (need 95 %)");
        }

        /// <summary>The slot's volume (45 skiers, one day per seed): the proposed slot checks (SlotCheck) pass on almost every day under the
        /// lead rule, and fail often under the old one; the old wording ("every linked lodge present at 12:30") fails on most days under
        /// either rule (the assumed map has a lodge that is never the nearest one: it gets only the overflow).</summary>
        private static void Lt4SlotVolume(Resort corwen, Agg sOld, Agg sLead)
        {
            const string W = "lunchsim/LT-4";
            double leadAll = (double)sLead.SlotAll / sLead.Days, oldAll = (double)sOld.SlotAll / sOld.Days;
            s_Check(leadAll >= 0.9, W, $"45 skiers, Lead: the proposed slot checks pass on {leadAll:P0} of the days (need 90 %)");
            s_Check(oldAll <= leadAll - 0.2, W, $"45 skiers: the proposed checks tell the rules apart (Old {oldAll:P0} vs Lead {leadAll:P0})");
            double everyLodge = (double)sLead.PresentDays[1] / sLead.Days;
            s_Check(sLead.LodgesPresentSum < sLead.Days * corwen.Lodges.Length, W,
                    $"45 skiers, Lead: the old wording (all {corwen.Lodges.Length} lodges present at 12:30) fails on some days (Grand present {everyLodge:P0})");
        }

        /// <summary>r12, the seat-weighted pick: every lodge in reach gets lunches, the Grand (300 seats, never the nearest) takes a real
        /// share, the walk grows a little, the timing holds; one lodge per station = Lead exactly.</summary>
        private static void Lt5Seats(Resort corwen, Agg cLead, Agg cSeats, Agg kLead, Agg kSeats, Agg sLead, Agg sSeats)
        {
            const string W = "lunchsim/LT-5";
            const int grand = 1;
            double reach = (double)sSeats.SlotReach / sSeats.Days, reachLead = (double)sLead.SlotReach / sLead.Days;
            s_Check(reach >= 0.9, W, $"45 skiers, Seats: every lodge in reach of a station has a lunch on {reach:P0} of the days (Lead {reachLead:P0}; need 90 %)");
            s_Check(cSeats.LunchShare(grand) >= 0.10 && cLead.LunchShare(grand) <= cSeats.LunchShare(grand) / 2, W,
                    $"400 skiers: the Grand takes {cSeats.LunchShare(grand):P0} of the lunches (Lead, overflow only: {cLead.LunchShare(grand):P0}; need 10 %, " +
                    "at least twice Lead's)");
            double walk = cSeats.MeanWalk - cLead.MeanWalk;
            s_Check(walk >= 0.0 && walk <= 50.0, W, $"400 skiers: the walk to lunch {cLead.MeanWalk:F0} -> {cSeats.MeanWalk:F0} m (need at most +50 m)");
            double all = (double)sSeats.SlotAllReach / sSeats.Days;
            s_Check(all >= 0.9, W, $"45 skiers, Seats: peak, mean start and every lodge in reach pass together on {all:P0} of the days (need 90 %)");
            s_Check(Math.Abs(cSeats.TakeShare - cLead.TakeShare) <= 0.02 && cSeats.PeakShare >= 0.9, W,
                    $"400 skiers: the timing holds (take share {cSeats.TakeShare:P0} vs {cLead.TakeShare:P0}, peak 12-13 on {cSeats.PeakShare:P0})");
            bool same = kSeats.Lunched == kLead.Lunched && kSeats.SumStart == kLead.SumStart;
            for (int l = 0; l < kSeats.Lunches.Length; l++)
                same &= kSeats.Lunches[l] == kLead.Lunches[l];
            s_Check(same, W, "compact (one lodge in reach at every station): Seats picks exactly as Lead");
        }

        /// <summary>r12/lunch2 (test slot 7: 9 of 9 lunches at the Mid lodge, none at the A-frame or the Grand): the real Corwen (CorwenReal)
        /// under the r12 rule (Seats), with the old boarding (race: a base arrival is asked only on the lift's AskOld share) and with the fix
        /// (asked: every base arrival is a decision point, SkiLunchRules.HoldForAsk). Both assumed run maps; 12 skiers (the slot's day), 45
        /// and 400.
        ///   LT-6a the diagnosis: with the race, under 10 % of the lunches start at a base, the base lodges miss most days at the slot's
        ///         volume, the Mid lodge takes the most.
        ///   LT-6b the target (the lead's design call): asked, a quarter or more of the lunches start at a base; every lodge in reach of a
        ///         busy station has a lunch on 90 % of the days at 45 skiers and the base lodges on half the days at 12; no lodge over 60 %
        ///         of the lunches (5 lodges in reach); the A-frame and the Grand each take 10 % at 400 skiers.
        ///   LT-6c the timing: asked lunches more takers and closer to the hungry minute than the race, the busiest hour falls 12:00-13:00
        ///         on at least as many days, and the slot checks (peak 11:45-13:15, mean start 11:50-12:50) pass on 90 % of the days at 400.</summary>
        private static void Lt6Real()
        {
            const string W = "lunchsim/LT-6";
            foreach (bool upper in new[] { false, true })
            {
                Resort real = CorwenReal(upper);
                var race = new Dictionary<int, Agg>();
                var asked = new Dictionary<int, Agg>();
                foreach (int n in new[] { 12, 45, 400 })
                {
                    int days = n >= 400 ? 60 : 400;
                    race[n] = Many(real, n, days, Rule.Seats, true);
                    asked[n] = Many(real, n, days, Rule.Seats);
                    Short(real, n, "race", race[n]);
                    Short(real, n, "asked", asked[n]);
                }
                string m = real.Name;
                const int aFrame = 0, grand = 1, mid = 2;
                foreach (int n in new[] { 12, 45 })
                {
                    Agg r = race[n];
                    s_Check(BaseShare(r) < 0.10 && r.LunchShare(mid) >= r.MaxShare() - 1e-9, W,
                            $"{m} {n} skiers, race: {BaseShare(r):P0} of the lunches start at a base (need under 10 %), the Mid lodge the largest share ({r.LunchShare(mid):P0})");
                }
                s_Check(race[12].DayShare(aFrame) < 0.25 && race[12].DayShare(grand) < 0.25 && race[45].DayShare(aFrame) < 0.5 && race[45].DayShare(grand) < 0.5, W,
                        $"{m} race: base lodges a lunch on A-frame {race[12].DayShare(aFrame):P0} / Grand {race[12].DayShare(grand):P0} of the days at 12 skiers, " +
                        $"{race[45].DayShare(aFrame):P0} / {race[45].DayShare(grand):P0} at 45 (the slot's FAIL is the likely day)");
                foreach (int n in new[] { 12, 45, 400 })
                {
                    Agg a = asked[n];
                    s_Check(BaseShare(a) >= 0.25, W, $"{m} {n} skiers, asked: {BaseShare(a):P0} of the lunches start at a base (need 25 %)");
                    s_Check(a.MaxShare() <= 0.60, W, $"{m} {n} skiers, asked: the largest lodge share {a.MaxShare():P0} (need at most 60 %)");
                }
                for (int l = 0; l < real.Lodges.Length; l++)
                    s_Check(asked[45].DayShare(l) >= 0.90, W,
                            $"{m} 45 skiers, asked: {real.Lodges[l].Name} has a lunch on {asked[45].DayShare(l):P0} of the days (need 90 %)");
                s_Check(asked[12].DayShare(aFrame) >= 0.5 && asked[12].DayShare(grand) >= 0.5, W,
                        $"{m} 12 skiers, asked: A-frame {asked[12].DayShare(aFrame):P0}, Grand {asked[12].DayShare(grand):P0} of the days have a lunch (need half)");
                s_Check(asked[400].LunchShare(aFrame) >= 0.10 && asked[400].LunchShare(grand) >= 0.10, W,
                        $"{m} 400 skiers, asked: A-frame {asked[400].LunchShare(aFrame):P0}, Grand {asked[400].LunchShare(grand):P0} of the lunches (need 10 % each)");
                foreach (int n in new[] { 45, 400 })
                {
                    Agg r = race[n], a = asked[n];
                    s_Check(a.TakeShare >= r.TakeShare + 0.15 && Math.Abs(a.MeanDelta) <= Math.Abs(r.MeanDelta) - 10.0 && a.PeakShare >= r.PeakShare, W,
                            $"{m} {n} skiers: takers lunch {r.TakeShare:P0} -> {a.TakeShare:P0}, start - hungry {r.MeanDelta:+0.0} -> {a.MeanDelta:+0.0} min, " +
                            $"peak 12-13 {r.PeakShare:P0} -> {a.PeakShare:P0} of the days (need +15 points, 10 min closer, not fewer peak days)");
                }
                Agg big = asked[400];
                s_Check((double)big.SlotPeak / big.Days >= 0.9 && (double)big.SlotMean / big.Days >= 0.9, W,
                        $"{m} 400 skiers, asked: the slot checks pass on {(double)big.SlotPeak / big.Days:P0} (peak {Hm(SlotPeakFrom)}-{Hm(SlotPeakTo)}) and " +
                        $"{(double)big.SlotMean / big.Days:P0} (mean start 11:50-12:50) of the days (need 90 %)");
            }
        }

        private static double BaseShare(Agg a) => a.Lunched > 0 ? (double)a.AtBase / a.Lunched : 0.0;

        private static void Short(Resort resort, int riders, string tag, Agg a)
        {
            var lodges = new List<string>();
            for (int l = 0; l < resort.Lodges.Length; l++)
                lodges.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:P0} ({2:P0} of days)", resort.Lodges[l].Name, a.LunchShare(l), a.DayShare(l)));
            Report.Add(string.Format(CultureInfo.InvariantCulture,
                "{0,-7} {1,3} skiers {2,-5} {3:F1} lunches a day, {4:P0} at a base; takers lunch {5:P0}, mean start {6} ({7:+0.0;-0.0} vs hungry), " +
                "peak 12-13 {8:P0} median {11}, slot peak {12:P0} mean {13:P0}; base delta {14:+0.0;-0.0}, top delta {15:+0.0;-0.0}; max share {9:P0}; {10}", resort.Name, riders, tag, (double)a.Lunched / a.Days,
                a.Lunched > 0 ? (double)a.AtBase / a.Lunched : 0.0, a.TakeShare, Hm((int)a.MeanStart), a.MeanDelta, a.PeakShare, a.MaxShare(),
                string.Join(", ", lodges), Hm(a.MedianPeak()), (double)a.SlotPeak / a.Days, (double)a.SlotMean / a.Days, a.AtBase > 0 ? (double)a.SumDeltaBase / a.AtBase : 0.0, a.Lunched > a.AtBase ? (double)(a.SumDelta - a.SumDeltaBase) / (a.Lunched - a.AtBase) : 0.0));
        }

        // ------------------------------------------------------------ the table

        private static void Line(Resort resort, int riders, Rule rule, Agg a)
        {
            var lodges = new List<string>();
            for (int l = 0; l < resort.Lodges.Length; l++)
                lodges.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:P0} / {2:F1}", resort.Lodges[l].Name,
                                         (double)a.PresentDays[l] / a.Days, (double)a.Lunches[l] / a.Days));
            Report.Add(string.Format(CultureInfo.InvariantCulture,
                "{0,-7} {1,3} skiers {2,-4} {3,3} days: takers lunch {4,4:P0} ({5:F1} lunches a day), start {6}-{7}, mean start {8} " +
                "(hungry {9}, start - hungry {10:+0.0;-0.0} min, {11:P0} before hungry), peak 12:00-13:00 on {12:P0} of the days " +
                "(median peak {13}), lodges with a luncher at 12:30 {14:F1} of {15}; per lodge present at 12:30 / lunches a day: {16}; " +
                "proposed slot checks pass on: peak 11:45-13:15 {17:P0}, mean start 11:50-12:50 {18:P0}, every nearest lodge a lunch {19:P0}, " +
                "all three {20:P0}; every lodge in reach a lunch {21:P0}, with peak and mean {22:P0}; walk to lunch {23:F0} m",
                resort.Name, riders, rule, a.Days, a.TakeShare, (double)a.Lunched / a.Days, Hm(a.First), Hm(a.Last), Hm((int)a.MeanStart),
                Hm((int)a.MeanHungry), a.MeanDelta, a.Lunched > 0 ? (double)a.Early / a.Lunched : 0.0, a.PeakShare, Hm(a.MedianPeak()),
                (double)a.LodgesPresentSum / a.Days, resort.Lodges.Length, string.Join(", ", lodges), (double)a.SlotPeak / a.Days,
                (double)a.SlotMean / a.Days, (double)a.SlotLodges / a.Days, (double)a.SlotAll / a.Days, (double)a.SlotReach / a.Days,
                (double)a.SlotAllReach / a.Days, a.MeanWalk));
        }

        private static string Hm(int minute) =>
            minute < 0 || minute == int.MaxValue || minute == int.MinValue ? "--:--" : $"{minute / 60:00}:{minute % 60:00}";
    }
}
