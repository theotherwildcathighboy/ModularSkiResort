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
// LIFTBATCH_ONLY=lunchsim prints the table (LUNCHSIM lines) and runs only these checks.

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class LunchSimTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        private enum Rule
        {
            Old,
            Lead,
            Seats,
        }

        private struct Lift
        {
            public float OneWayM, Speed;
            public int BaseStation, TopStation;

            public Lift(float oneWayM, float speed, int baseStation, int topStation)
            {
                OneWayM = oneWayM;
                Speed = speed;
                BaseStation = baseStation;
                TopStation = topStation;
            }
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
        }

        private struct Point
        {
            public int Minute, Rider, Station;
            public uint GapFrames;
        }

        private sealed class DayOut
        {
            public int Riders, Takers, Lunched, Early, First = int.MaxValue, Last = int.MinValue, PeakMinute = -1, PeakCount;
            public long SumStart, SumHungry, SumDelta;
            public double SumWalk;
            public readonly int[] PresentAt1230 = new int[8], LunchesAt = new int[8];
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
            public int LodgesPresentSum;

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

        private static Agg Many(Resort resort, int riders, int seeds, Rule rule)
        {
            var agg = new Agg();
            for (int s = 0; s < seeds; s++)
            {
                DayOut d = Day(resort, riders, 7919 * (s + 1), rule);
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
        /// 11:45-13:15, the mean start 11:50-12:50, and every lodge that is the nearest linked lodge of a station has a lunch that day.</summary>
        private const int SlotPeakFrom = 11 * 60 + 45, SlotPeakTo = 13 * 60 + 15, SlotMeanFrom = 11 * 60 + 50, SlotMeanTo = 12 * 60 + 50;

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
        private static DayOut Day(Resort resort, int riders, int seed, Rule rule)
        {
            var rng = new Random(seed);
            var points = new List<Point>(riders * 8);
            for (int i = 0; i < riders; i++)
            {
                double t = FromMinute + rng.NextDouble() * (11 * 60 + 30 - FromMinute);   // taken into custody 07:30-11:30
                int lift = rng.Next(resort.Lifts.Length);
                while (t < ToMinute)
                {
                    Lift lf = resort.Lifts[lift];
                    uint ride = SkiLiftDayRules.RideFrames(lf.OneWayM, lf.Speed), down = SkiLiftDayRules.RunDownFrames(lf.OneWayM);
                    points.Add(new Point { Minute = (int)t, Rider = i, Station = lf.BaseStation, GapFrames = ride });   // a base line arrival
                    t += rng.NextDouble() * 5.0 + ride / SkiLunchRules.FramesPerMinute;                                // the line, the ride
                    points.Add(new Point { Minute = (int)t, Rider = i, Station = lf.TopStation, GapFrames = down });    // the top unload
                    t += down / SkiLunchRules.FramesPerMinute * (0.6 + rng.NextDouble() * 0.8);                       // the run down
                    lift = rng.Next(resort.Lifts.Length);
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
                taker[i] = SkiLunchRules.IsTaker(baseIndex + i, 1, DayKey);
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
                int pick = rule == Rule.Seats
                    ? SkiLunchRules.PickLodgeBySeats(cands, 1, SkiLunchRules.PickDraw(baseIndex + i, 1, DayKey))
                    : SkiLunchRules.PickLodge(cands, 1);
                if (pick < 0)
                    continue;
                int at = cands[pick].Key, end = p.Minute + stay[i];
                lunched[i] = true;
                lunches.Add((at, p.Minute, end));
                d.Lunched++;
                d.LunchesAt[at]++;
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
            s_Check(cSeats.LunchShare(grand) >= 0.10 && cLead.LunchShare(grand) < 0.02, W,
                    $"400 skiers: the Grand takes {cSeats.LunchShare(grand):P0} of the lunches (Lead {cLead.LunchShare(grand):P0}; need 10 %)");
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
