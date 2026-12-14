// LunchSim8Tests - r14/lunch3 (test slot 8: the busiest lunch hour 13:30-14:30, the bar 11:45-13:15). Where-tags `lunchsim/LT-7`.
// Part of LunchSimTests (the same Day/Many model and the real Corwen link table, CorwenReal).
// The slot (Corwen, bridgeTS3parties, loaded 10:53): every skier rode only the Gully (fixed grip 1315 m one way, 2.5 m/s: a 2.9 game-hour
// ride; the run estimate RunDownFrames 63 min, the real descent about 1.1-2.1x that). 45 lunches started: A-frame 25, Grand 10, Mid 10;
// mean start 12:48. The fixture (Fix8.Fit) is the slot's own curves after the load: 12 skiers on the runs, 28 chairs' riders on the up
// side (top unloads 12 by 11:07, then 12:00-13:48), 21 on the down side that come off at the base over 3 hours (T339), 15 arrivals.
// The cause: almost every rider is on the chair or a long run at its hungry minute, so its first decision point is late (an unload,
// a base arrival from the down side, a new arrival), and each late lunch keeps its full stay: the busiest hour moves late. The
// lead (HungryAt) cannot help (no earlier point exists), the hold window is at most 5.6 game minutes, and idea 3 (a top decides for the
// base lodges at the bottom of its run) changes nothing: the base arrival is a decision point already, with a 86-minute lead.
// - LT-7a the diagnosis: the fixture under the lunch2 rule (Seats) fails the busiest-hour bar on almost every day, most lunches start at
//         the base; the real Corwen at 400 skiers fails it on most days too.
// - LT-7b idea 3 is a no-op on the fixture (the same lunches at the same minutes).
// - LT-7c the fix (Late): the busiest hour and the mean start pass on the fixture and on the real Corwen; the spread holds (base lodges
//         a fair share, no lodge over 60 %); compact unchanged; the cost (fewer takers lunch) is pinned. The Late runs use the r14
//         TakerPermille (775): the lunches a day on the real Corwen table at 400 skiers stay at 95-110 % of main's (600, Seats).
//         LUNCH8_SWEEP=1 prints the Late lines for the taker shares 600 / 750 / 775 / 800.
using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static partial class LunchSimTests
    {
        private enum Fix8
        {
            Fit,       // the slot's own curves after the 10:53 load
            Morning,   // a session from the morning (no load): the same lift, riders arrive 08:00-15:00
        }

        private struct P8
        {
            public int Minute, Rider, Down;   // Down: the real descent after this top (minutes)
            public bool Base;
            public uint Gap;
        }

        private sealed class Day8
        {
            public int Lunched, AtBase, Takers, BusyFrom = -1;
            public long SumStart;
            public readonly int[] At = new int[3];
            public readonly List<(int start, int lodge)> Starts = new List<(int, int)>();
        }

        private sealed class Agg8
        {
            public int Days, Lunched, AtBase, Takers, BusyOk, MeanOk, BothOk;
            public long SumStart;
            public readonly long[] At = new long[3];
            public readonly List<int> Busy = new List<int>();
            public readonly List<(int start, int lodge)> Starts = new List<(int, int)>();

            public double Share(int l) => Lunched > 0 ? (double)At[l] / Lunched : 0.0;
            public double MaxShare => Math.Max(Share(0), Math.Max(Share(1), Share(2)));
            public double MeanStart => Lunched > 0 ? (double)SumStart / Lunched : 0.0;
            public double BaseShare => Lunched > 0 ? (double)AtBase / Lunched : 0.0;
            public double TakeShare => Takers > 0 ? (double)Lunched / Takers : 0.0;
            public double Rate(int n) => Days > 0 ? (double)n / Days : 0.0;

            public int MedianBusy()
            {
                if (Busy.Count == 0)
                    return -1;
                var s = new List<int>(Busy);
                s.Sort();
                return s[s.Count / 2];
            }
        }

        private enum V8
        {
            Seats,   // the lunch2 rule (main 7fd6b273)
            Idea3,   // Seats, and a top that is not yet hungry decides for the base lodges at the bottom of its run
            Late,    // the r14 rule
            Late60,  // the r14 rule with LateMinutes 60
        }

        private const int Load8 = 10 * 60 + 53;
        /// <summary>The taker share of main 7fd6b273 (permille): the r12 calibration of LT-1..LT-6 and the Seats baseline of LT-7.</summary>
        private const int MainPermille = 600;
        // the slot bars (TEST-SLOT-8-REPORT section 3): the busiest hour starts 11:45-12:15 (it lies in 11:45-13:15), the mean start 12:00-12:45,
        // for a 40-minute mean stay. A lunch's skier-minutes center half its stay after its start, so the busiest hour and the peak minute
        // move by half the mean stay over 40 minutes (SkiLunchRules.StayMinMinutes..StayMaxMinutes); the mean start bar stays.
        private const int StayShiftMin = ((SkiLunchRules.StayMinMinutes + SkiLunchRules.StayMaxMinutes) / 2 - 40) / 2;
        private const int BusyFromMin = 11 * 60 + 45, BusyFromMax = 12 * 60 + 15 + StayShiftMin, MeanMin = 12 * 60, MeanMax = 12 * 60 + 45;
        private const double DownF0 = 1.1, DownF1 = 2.1;   // the real descent / RunDownFrames (the slot's chained runs)

        private static int Mn(int h, int m) => h * 60 + m;

        private static int LateOf(Rule rule) => rule == Rule.Late60 ? 60 : SkiLunchRules.LateMinutes;

        /// <summary>One Gully-only day (k copies of the fixture's riders). Links as in the slot: the base A-frame 46.4 m (100 seats, 73 others
        /// inside) and Grand 104.3 m (300, 114); the top Mid 32.5 m (200, 0).</summary>
        private static Day8 Gully8(int seed, Fix8 fix, int k, V8 v, int permille)
        {
            var rng = new Random(seed);
            uint ride = SkiLiftDayRules.RideFrames(1315f, 2.5f), downEst = SkiLiftDayRules.RunDownFrames(1315f);
            double rideMin = ride / SkiLunchRules.FramesPerMinute, downMin = downEst / SkiLunchRules.FramesPerMinute;
            var pts = new List<P8>();
            int n = 0;
            double Draw() => downMin * (DownF0 + rng.NextDouble() * (DownF1 - DownF0));
            void Lap(int i, double t, bool atBase)
            {
                while (t < 15 * 60)
                {
                    if (atBase)
                    {
                        pts.Add(new P8 { Minute = (int)t, Rider = i, Base = true, Gap = ride });
                        t += rng.NextDouble() * 5.0 + rideMin;
                    }
                    double d = Draw();
                    pts.Add(new P8 { Minute = (int)t, Rider = i, Base = false, Gap = downEst, Down = (int)(t + d) - (int)t });
                    t += d;
                    atBase = true;
                }
            }
            void Bins(bool atBase, params (int from, int to, int count)[] bins)
            {
                foreach ((int from, int to, int count) in bins)
                    for (int j = 0; j < count; j++)
                        Lap(n++, from + rng.NextDouble() * (to - from), atBase);
            }
            for (int c = 0; c < k; c++)
            {
                if (fix == Fix8.Fit)
                {
                    // the 12 skiing at the load restart their descent
                    for (int j = 0; j < 12; j++)
                        Lap(n++, Load8 + Draw(), true);
                    // the up side: top unloads at the slot's lunchAskTop curve (12 by 11:07, then 12:00-13:48)
                    Bins(false, (Load8, Mn(11, 7), 12), (Mn(12, 0), Mn(12, 13), 6), (Mn(12, 27), Mn(12, 43), 2), (Mn(13, 0), Mn(13, 13), 6),
                         (Mn(13, 41), Mn(13, 48), 2));
                    // the down side: off at the base (T339) 10 by 12:27, 18 by 13:27, 21 by 14:27
                    Bins(true, (Load8, Mn(12, 27), 10), (Mn(12, 27), Mn(13, 27), 8), (Mn(13, 27), Mn(14, 27), 3));
                    // arrivals after the load (taken in: 2 by 12:27, 9 by 13:27, 10 by 14:27, 15 by 15:20)
                    Bins(true, (Load8, Mn(12, 27), 2), (Mn(12, 27), Mn(13, 27), 7), (Mn(13, 27), Mn(14, 27), 1), (Mn(14, 27), Mn(15, 20), 5));
                }
                else
                    Bins(true, (Mn(8, 0), Mn(11, 30), 61), (Mn(11, 30), Mn(15, 0), 15));
            }
            pts.Sort((a, b) => a.Minute != b.Minute ? a.Minute.CompareTo(b.Minute) : a.Rider.CompareTo(b.Rider));
            var d8 = new Day8();
            var lunched = new bool[n];
            var atLunch = new int[24 * 60];
            var lunches = new List<(int lodge, int from, int to)>();
            var cands = new List<LunchCandidate>();
            int baseIndex = seed, late = v == V8.Late60 ? 60 : SkiLunchRules.LateMinutes;
            for (int i = 0; i < n; i++)
                if (SkiLunchRules.IsTaker(baseIndex + i, 1, DayKey, permille))
                    d8.Takers++;
            foreach (P8 p in pts)
            {
                int i = p.Rider, idx = baseIndex + i;
                if (lunched[i] || !SkiLunchRules.IsTaker(idx, 1, DayKey, permille) || p.Minute > SkiLunchRules.LastStartMinute)
                    continue;
                int hungry = SkiLunchRules.HungryMinute(idx, 1, DayKey);
                bool ok = SkiLunchRules.HungryAt(p.Minute, hungry, SkiLunchRules.LeadMinutes(p.Gap));
                int start = p.Minute;
                bool atBase = p.Base;
                if (!ok && v == V8.Idea3 && !p.Base)
                {
                    int bottom = p.Minute + p.Down;
                    if (bottom <= SkiLunchRules.LastStartMinute && SkiLunchRules.HungryAt(bottom, hungry, SkiLunchRules.LeadMinutes(ride)))
                    {
                        ok = true;
                        start = bottom;
                        atBase = true;
                    }
                }
                if (v >= V8.Late)
                    ok &= SkiLunchRules.NotTooLate(start, hungry, late);
                if (!ok)
                    continue;
                cands.Clear();
                if (atBase)
                {
                    cands.Add(new LunchCandidate(0, 46.4f, 100, 73, Ours(lunches, 0, start), 0));
                    cands.Add(new LunchCandidate(1, 104.3f, 300, 114, Ours(lunches, 1, start), 0));
                }
                else
                    cands.Add(new LunchCandidate(2, 32.5f, 200, 0, Ours(lunches, 2, start), 0));
                int pick = SkiLunchRules.PickLodgeBySeats(cands, 1, SkiLunchRules.PickDraw(idx, 1, DayKey));
                if (pick < 0)
                    continue;
                int stay = SkiLunchRules.StayMinutes(idx, 1, DayKey);
                if (v >= V8.Late)
                    stay = SkiLunchRules.LateStayMinutes(start, hungry, stay);
                int at = cands[pick].Key, end = start + stay;
                lunched[i] = true;
                lunches.Add((at, start, end));
                d8.Lunched++;
                d8.At[at]++;
                d8.AtBase += atBase ? 1 : 0;
                d8.SumStart += start;
                d8.Starts.Add((start, at));
                for (int m = start; m < end && m < atLunch.Length; m++)
                    atLunch[m]++;
            }
            d8.BusyFrom = BusiestHour(atLunch);
            return d8;
        }

        private static int Ours(List<(int lodge, int from, int to)> lunches, int lodge, int minute)
        {
            int n = 0;
            foreach ((int l, int from, int to) in lunches)
                if (l == lodge && from <= minute && minute < to)
                    n++;
            return n;
        }

        /// <summary>The start minute of the 60-minute window with the most skier-minutes at lunch (the slot's "busiest hour"); -1 when none.</summary>
        private static int BusiestHour(int[] atLunch)
        {
            int best = -1;
            long bestSum = 0, sum = 0;
            for (int m = 0; m < 60; m++)
                sum += atLunch[m];
            for (int m = 0; m + 60 <= atLunch.Length; m++)
            {
                if (sum > bestSum)
                {
                    bestSum = sum;
                    best = m;
                }
                if (m + 60 < atLunch.Length)
                    sum += atLunch[m + 60] - atLunch[m];
            }
            return best;
        }

        private static Agg8 Many8(Fix8 fix, int k, int days, V8 v, int permille = MainPermille)
        {
            var a = new Agg8();
            for (int s = 0; s < days; s++)
            {
                Day8 d = Gully8(7919 * (s + 1), fix, k, v, permille);
                a.Days++;
                a.Lunched += d.Lunched;
                a.AtBase += d.AtBase;
                a.Takers += d.Takers;
                a.SumStart += d.SumStart;
                a.Starts.AddRange(d.Starts);
                for (int l = 0; l < 3; l++)
                    a.At[l] += d.At[l];
                if (d.Lunched == 0)
                    continue;
                a.Busy.Add(d.BusyFrom);
                bool busy = d.BusyFrom >= BusyFromMin && d.BusyFrom <= BusyFromMax;
                double mean = (double)d.SumStart / d.Lunched;
                bool meanOk = mean >= MeanMin && mean <= MeanMax;
                a.BusyOk += busy ? 1 : 0;
                a.MeanOk += meanOk ? 1 : 0;
                a.BothOk += busy && meanOk ? 1 : 0;
            }
            return a;
        }

        private static void Line8(string tag, Agg8 a) =>
            Report.Add(string.Format(CultureInfo.InvariantCulture,
                "slot8 {0,-18} {1:F1} lunches a day ({2:P0} of takers), {3:P0} at a base; A-frame {4:P0} Grand {5:P0} Mid {6:P0}; mean start {7}; " +
                "busiest hour from {8} (median); busiest from {12}-{13} {9:P0}, mean 12:00-12:45 {10:P0}, both {11:P0}",
                tag, (double)a.Lunched / a.Days, a.TakeShare, a.BaseShare, a.Share(0), a.Share(1), a.Share(2), Hm((int)a.MeanStart),
                Hm(a.MedianBusy()), a.Rate(a.BusyOk), a.Rate(a.MeanOk), a.Rate(a.BothOk), Hm(BusyFromMin), Hm(BusyFromMax)));

        private static void RealLine(string tag, Resort r, int n, Rule rule, Agg a) =>
            Report.Add(string.Format(CultureInfo.InvariantCulture,
                "slot8 {0,-7} {1,3} skiers {2,-6} {3:F1} lunches a day, takers {4:P0}, at a base {5:P0}, max share {6:P0} ({11}); mean start {7}; " +
                "busiest from {8} (median); busiest from {12}-{13} {9:P0}, with mean 12:00-12:45 {10:P0}",
                tag, n, rule, (double)a.Lunched / a.Days, a.TakeShare, BaseShare(a), a.MaxShare(), Hm((int)a.MeanStart), Hm(a.MedianBusy()),
                (double)a.BusyOk / a.Days, (double)a.BusyMeanOk / a.Days, Shares(r, a), Hm(BusyFromMin), Hm(BusyFromMax)));

        private static string Shares(Resort r, Agg a)
        {
            var s = new List<string>();
            for (int l = 0; l < r.Lodges.Length; l++)
                s.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:P0}", r.Lodges[l].Name, a.LunchShare(l)));
            return string.Join(", ", s);
        }

        /// <summary>The same start minutes (sorted) and lodge shares within 2 points (an idea-3 decision is made at the top, before the
        /// lunches that start between the top and the bottom are known, so a few seat draws pick the other base lodge).</summary>
        private static bool SameStarts(Agg8 a, Agg8 b)
        {
            if (a.Lunched != b.Lunched || a.Starts.Count != b.Starts.Count || a.AtBase != b.AtBase)
                return false;
            var sa = a.Starts.ConvertAll(s => s.start);
            var sb = b.Starts.ConvertAll(s => s.start);
            sa.Sort();
            sb.Sort();
            for (int i = 0; i < sa.Count; i++)
                if (sa[i] != sb[i])
                    return false;
            for (int l = 0; l < 3; l++)
                if (Math.Abs(a.Share(l) - b.Share(l)) > 0.02)
                    return false;
            return true;
        }

        private static void Lt7Slot8()
        {
            const string W = "lunchsim/LT-7";
            const int aFrame = 0, grand = 1, mid = 2;
            // the fixture: one slot's worth of riders (k = 1, 400 days) and five (k = 5, the same curves at a resort's volume, 200 days)
            Agg8 fit = Many8(Fix8.Fit, 1, 400, V8.Seats), fit5 = Many8(Fix8.Fit, 5, 200, V8.Seats);
            Agg8 idea3 = Many8(Fix8.Fit, 1, 400, V8.Idea3), idea35 = Many8(Fix8.Fit, 5, 200, V8.Idea3);
            int tp = SkiLunchRules.TakerPermille;   // the r14 taker share (Seats, Idea3 and the main baseline keep MainPermille)
            Agg8 late = Many8(Fix8.Fit, 1, 400, V8.Late, tp), late5 = Many8(Fix8.Fit, 5, 200, V8.Late, tp);
            Agg8 l60 = Many8(Fix8.Fit, 1, 400, V8.Late60, tp), l605 = Many8(Fix8.Fit, 5, 200, V8.Late60, tp);
            Agg8 morn = Many8(Fix8.Morning, 1, 400, V8.Seats), mornLate = Many8(Fix8.Morning, 1, 400, V8.Late, tp);
            Line8("fit Seats", fit);
            Line8("fit Seats x5", fit5);
            Line8("fit Idea3", idea3);
            Line8("fit Idea3 x5", idea35);
            Line8("fit Late", late);
            Line8("fit Late x5", late5);
            Line8("fit Late60", l60);
            Line8("fit Late60 x5", l605);
            Line8("morning Seats", morn);
            Line8("morning Late", mornLate);
            if (Environment.GetEnvironmentVariable("LUNCH8_SWEEP") == "1")
                foreach (int sw in new[] { 600, 750, 775, 800 })
                {
                    Line8($"fit Late tp{sw}", Many8(Fix8.Fit, 1, 400, V8.Late, sw));
                    Line8($"fit Late x5 tp{sw}", Many8(Fix8.Fit, 5, 200, V8.Late, sw));
                    foreach (bool up in new[] { false, true })
                        foreach (int n in new[] { 45, 400 })
                        {
                            Resort rr = CorwenReal(up);
                            RealLine($"{rr.Name} tp{sw}", rr, n, Rule.Late, Many(rr, n, n >= 400 ? 60 : 300, Rule.Late, false, sw));
                        }
                    RealLine($"compact tp{sw}", Compact(), 400, Rule.Late, Many(Compact(), 400, 60, Rule.Late, false, sw));
                }

            // LT-7a the diagnosis (the fixture reproduces the slot: the busiest hour late, the base lodges most of the lunches)
            s_Check(fit.Rate(fit.BusyOk) <= 0.10 && fit5.Rate(fit5.BusyOk) <= 0.10, W,
                    $"fixture, Seats: the busiest hour from {Hm(BusyFromMin)}-{Hm(BusyFromMax)} on {fit.Rate(fit.BusyOk):P0} (x5 {fit5.Rate(fit5.BusyOk):P0}) of the days " +
                    $"(the slot's FAIL: need at most 10 %), median from {Hm(fit.MedianBusy())}");
            s_Check(fit.BaseShare >= 0.6 && fit.MeanStart >= MeanMin + 20, W,
                    $"fixture, Seats: {fit.BaseShare:P0} of the lunches at a base (slot 78 %), mean start {Hm((int)fit.MeanStart)} (slot 12:48)");

            // LT-7b idea 3: a no-op (the base arrival at the bottom is a decision point already, with the ride's 86-minute lead)
            s_Check(SameStarts(idea3, fit) && SameStarts(idea35, fit5), W,
                    $"fixture: idea 3 (a top decides for the base lodges at the bottom of its run) starts the same lunches at the same minutes " +
                    $"({idea3.Lunched} vs {fit.Lunched}, {idea3.BaseShare:P0} vs {fit.BaseShare:P0} at a base, lodge shares within 2 points)");

            // LT-7c the fix on the fixture
            s_Check(late5.Rate(late5.BothOk) >= 0.90, W,
                    $"fixture x5, Late: the busiest hour and the mean start pass together on {late5.Rate(late5.BothOk):P0} of the days (need 90 %)");
            s_Check(late.Rate(late.BothOk) >= 0.80, W,
                    $"fixture, Late: busiest hour and mean start pass together on {late.Rate(late.BothOk):P0} of the days (Seats {fit.Rate(fit.BothOk):P0}; need 80 %)");
            s_Check(late.Share(aFrame) >= 0.2 && late.Share(grand) >= 0.2 && late.Share(mid) >= 0.1 && late.MaxShare <= 0.6, W,
                    $"fixture, Late: the spread holds (A-frame {late.Share(aFrame):P0}, Grand {late.Share(grand):P0}, Mid {late.Share(mid):P0}; " +
                    "need 20 / 20 / 10 %, none over 60 %)");
            s_Check(mornLate.Rate(mornLate.BusyOk) >= morn.Rate(morn.BusyOk), W,
                    $"morning session on the Gully: Late never worse ({morn.Rate(morn.BusyOk):P0} -> {mornLate.Rate(mornLate.BusyOk):P0} busiest-hour days)");

            // LT-7c the fix on the real Corwen link table (both run maps; the slot's volume and a resort's)
            foreach (bool upper in new[] { false, true })
            {
                Resort real = CorwenReal(upper);
                string m = real.Name;
                foreach (int n in new[] { 45, 400 })
                {
                    int days = n >= 400 ? 60 : 300;
                    Agg seats = Many(real, n, days, Rule.Seats), lt = Many(real, n, days, Rule.Late, false, tp), lt60 = Many(real, n, days, Rule.Late60, false, tp);
                    RealLine(m, real, n, Rule.Seats, seats);
                    RealLine(m, real, n, Rule.Late, lt);
                    RealLine(m, real, n, Rule.Late60, lt60);
                    double busy = (double)lt.BusyMeanOk / lt.Days, busySeats = (double)seats.BusyMeanOk / seats.Days;
                    if (n >= 400)
                    {
                        s_Check(busySeats <= 0.5, W, $"{m} 400 skiers, Seats: busiest hour + mean pass on {busySeats:P0} of the days (the bias: at most 50 %)");
                        s_Check(busy >= 0.95, W, $"{m} 400 skiers, Late: busiest hour + mean pass on {busy:P0} of the days (Seats {busySeats:P0}; need 95 %)");
                        // r14 (lead call): the larger taker share brings the lunches a day back to main's count, and not far past it
                        double count = (double)lt.Lunched / lt.Days, main = (double)seats.Lunched / seats.Days;
                        s_Check(count >= 0.95 * main && count <= 1.10 * main, W,
                                $"{m} 400 skiers, Late at TakerPermille {tp}: {count:F1} lunches a day vs main {main:F1} ({count / main:P0}; need 95-110 %)");
                    }
                    else
                        s_Check(busy >= busySeats + 0.2, W, $"{m} 45 skiers, Late: busiest hour + mean pass on {busy:P0} of the days (Seats {busySeats:P0}; need +20 points)");
                    s_Check(lt.MaxShare() <= 0.60 && BaseShare(lt) >= 0.25 && lt.LunchShare(aFrame) >= 0.10 && lt.LunchShare(grand) >= 0.10, W,
                            $"{m} {n} skiers, Late: the spread holds (largest lodge {lt.MaxShare():P0}, at a base {BaseShare(lt):P0}, A-frame " +
                            $"{lt.LunchShare(aFrame):P0}, Grand {lt.LunchShare(grand):P0}; need at most 60 %, 25 %, 10 % each)");
                    s_Check(lt.TakeShare >= seats.TakeShare - 0.30 && lt.MeanStart >= MeanMin && lt.MeanStart <= MeanMax && lt.First >= SkiLunchRules.HungryFromMinute && lt.Last <= SkiLunchRules.LastStartMinute, W,
                            $"{m} {n} skiers, Late: the cost, takers lunch {seats.TakeShare:P0} -> {lt.TakeShare:P0} (at most 30 points), mean start {Hm((int)lt.MeanStart)} (12:00-12:45), starts {Hm(lt.First)}-{Hm(lt.Last)}");
                }
            }
            Resort compact = Compact();
            Agg kSeats = Many(compact, 400, 60, Rule.Seats), kLate = Many(compact, 400, 60, Rule.Late, false, tp);
            RealLine(compact.Name, compact, 400, Rule.Seats, kSeats);
            RealLine(compact.Name, compact, 400, Rule.Late, kLate);
            s_Check((double)kLate.BusyMeanOk / kLate.Days >= 0.95 && kLate.TakeShare >= kSeats.TakeShare - 0.05, W,
                    $"compact, Late: busiest hour + mean pass on {(double)kLate.BusyMeanOk / kLate.Days:P0} of the days, takers lunch " +
                    $"{kSeats.TakeShare:P0} -> {kLate.TakeShare:P0} (need 95 %, at most 5 points fewer)");
        }
    }
}
