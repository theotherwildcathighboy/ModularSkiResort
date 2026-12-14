// PaceSimTests - the skier pace: a test-host day of skiers on three areas, the old rules against the new. Where-tags `pacesim/PD-n`.
// The model (pure, from the real rules; an event queue over simulation frames):
//   Crowd     outing skiers (the bulk: 1,096 of 1,126 intakes in a check session of the test city) arrive by the check session's intake hours (07:00-13:00,
//             OutingStartTests), walk a quarter hour and start by SkiOutingRules.StartAt (the 08:30-10:30 spread); their deadline is
//             SkiOutingRules.Deadline with the stay (old: the frozen 3-6 h draw of every level; new: StayFrames by level). Claimed day skiers
//             (one in ten) are ready 08:30-12:00, their deadline the closing (16:30). Level by the mix (SkiAbilityRules.BaseSkill).
//   Lifts     FIFO lines; a carrier leaves the load point every spacing / speed and boards up to its seats from riders who stood
//             SkiLiftDayRules.LineStandFrames; before each carrier a rider who may no longer board leaves (SkiLiftDayRules.InLine). The
//             ride is SkiLiftDayRules.RideFrames. Boarding from 09:00 (LiftsOpenHour).
//   Top       old: SkiLiftDayRules.DayTop with RunDownFrames at 9 m/s; new: SkiPaceRules.AtTop (the last run may end half an hour past the
//             deadline) with SkiPaceRules.VisibleRunFrames by level. A lap:
//             a ski carrier with VisibleShare (the run 1.1-1.5 x the lift at the skier's line speed x VisibleSpineShare, plus the overhead,
//             the mover's clock) or the hidden run down to the same line (old: RunDownFrames; new: SkiPaceRules.HiddenRunFrames). Leave: home.
//   Bottom    the next lift drawn among the lifts whose top band fits the level (SkiCarrierRules.BandFits); old: SkiCarrierRules.AtBottom
//             with LapFrames (line, ride, overhead, the run just skied) + the half-hour margin; new: LapFits with LapBudgetFrames. The line
//             wait estimate is SkiCarrierRules.LineWaitS over the riders in line at the catalog's design spacing (LiftNumbersAt).
//   Not modeled: lunch, the boot walk's own time (a quarter hour), families, transfers, the lift spread's weights, closures.
// Areas: "corwen" = the test city's four loops (one way 1,315 m fixed grip, 438 m fixed grip, 1,722 m gondola, 1,209 m detachable: rides of
// 2.9 h, 58 min, 1.6 h and 1.1 h); "typical" = four mid-size lifts (fixed grip 500 m green, detachable 900 m and 1,100 m blue, 1,000 m
// black); "compact" = three short fixed grips (300-600 m). Rise = 0.3 x the length (est). Fixed-grip spacing 9.5 m (the shipped prefab's
// pitch, the hub's 2,834/h) or 15 m (the wider line spacing, 1,800/h).
// - PD-1 the typical area, the adult mix, the new rules: a day skier does 3-4 laps (mean of all skiers 3.0-4.6); with the 15 m fixed-grip
//        spacing (its green lift then binds) at least 2.9.
// - PD-2 the new rules give more laps than the old on every area and every crowd, and on Corwen at least 40 % more.
// - PD-3 by level on the typical area: an expert does more laps and more vertical than a beginner; a beginner's lap takes longer.
// - PD-4 honest: nobody boards after its deadline; nobody boards after the area's closing; every ride ends within the closing + the
//        grace + the longest ride; no skier is on the hill past 22:00.
// - PD-5 lines stay plausible with more laps: the typical area's mean wait under 20 game minutes at 500 skiers; the report shows the
//        waits, the busiest lift's peak rides per game hour against its capacity, and the wider fixed-grip spacing.
// LIFTBATCH_ONLY=pacesim prints the table (PACESIM lines) and runs only these checks.

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class PaceSimTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        private const uint Base = 4u * 262144u;   // day 4 at midnight: frames never near 0 or the wrap
        private const double CloseHour = SkiDayRules.CloseHour;
        private const double VisibleShare = 0.9;   // laps a ski carrier takes (one playtest: all 304; one check session: 130 of 749)

        private static uint FrameAt(double hour) => Base + (uint)Math.Round(hour * SkiDayRules.FramesPerHour);
        private static double HourAt(uint frame) => (frame - Base) / SkiDayRules.FramesPerHour;

        private sealed class Lift
        {
            public string Name;
            public float LenM, Speed, SpacingM;
            public int Seats;
            public sbyte Band;
            public uint Ride => SkiLiftDayRules.RideFrames(LenM, Speed);
            public uint Interval => (uint)Math.Ceiling(SpacingM / Speed * 60.0);
            public float RiseM => 0.3f * LenM;
            public double CapacityPerGameHour => Seats * SkiDayRules.FramesPerHour / Interval;
            // run state
            public readonly List<Skier> Line = new List<Skier>();
            public int Rides, PeakLine;
            public int[] RidesByHour = new int[24];
        }

        private enum State : byte { Before, Line, Ride, Ski, Hidden, Done }

        private sealed class Skier
        {
            public int Id;
            public byte Tier;
            public bool Outing;
            public uint Ready, Deadline;
            public float SkiMps;
            public State State;
            public int Lift;
            public uint LineSince;
            public int Rides;
            public double VerticalM;
            public uint LapSum;     // frames from one boarding to the next (laps that came back)
            public int LapCount;
            public uint LastBoard;
            public float LastRunM;
            public bool Lunched;    // one lunch stop at most (Simulate lunch)
            public double ReadyHour, DeadlineHour;
        }

        private struct Ev
        {
            public bool IsLift;
            public int Index;
        }

        public sealed class Result
        {
            public string Area, Rules, Mix;
            public float FgSpacing;
            public int Skiers, Rides;
            public double LapsMean, VerticalPerSkier, MeanWaitMin, P95WaitMin, MaxWaitMin;
            public double[] LapsByTier = new double[4], VertByTier = new double[4], LapMinByTier = new double[4];
            public int[] CountByTier = new int[4];
            public int BoardsAfterDeadline, BoardsAfterClose, RidesPastEnd, OnHillLate;
            public string Busiest;
            public double BusiestPeakPerHour, BusiestCapacity;
            public int PeakLine;
            // by crowd (outing / claimed ski day), and the day each crowd had (ready to deadline, game hours)
            public int NOuting, NDay, RidersOuting, RidersDay;
            public double LapsOuting, LapsDay, HoursOuting, HoursDay;
        }

        private static readonly float[] MixAdult = SkiCarrierRules.MixCumulative;
        private static readonly float[] MixBeginners = SkiAbilityRules.MixLocal;
        private static readonly float[] MixExperts = { 0.05f, 0.40f, 0.80f, 1.00f };

        private static List<Lift> Area(string name, float fgSpacing)
        {
            float dq = 30f, gd = 60f;   // the catalog's design spacings (SkiCatalog DesignSpacingM)
            var l = new List<Lift>();
            void Add(string n, float len, float speed, float spacing, int seats, sbyte band) =>
                l.Add(new Lift { Name = n, LenM = len, Speed = speed, SpacingM = spacing, Seats = seats, Band = band });
            switch (name)
            {
                case "corwen":
                    Add("Gully FG 1315", 1315f, 2.5f, fgSpacing, 3, 2);
                    Add("FG 438", 438f, 2.5f, fgSpacing, 3, 1);
                    Add("Gondola 1722", 1722f, 5.5f, gd, 8, 2);
                    Add("DQ 1209", 1209f, 5.0f, dq, 4, 3);
                    break;
                case "typical":
                    Add("FG 500", 500f, 2.5f, fgSpacing, 3, 1);
                    Add("DQ 900", 900f, 5.0f, dq, 4, 2);
                    Add("DQ 1100", 1100f, 5.0f, dq, 4, 2);
                    Add("DQ 1000", 1000f, 5.0f, dq, 4, 3);
                    break;
                case "typical2":   // the typical area with a second green fixed grip beside the first
                    Add("FG 500", 500f, 2.5f, fgSpacing, 3, 1);
                    Add("FG 500 b", 500f, 2.5f, fgSpacing, 3, 1);
                    Add("DQ 900", 900f, 5.0f, dq, 4, 2);
                    Add("DQ 1100", 1100f, 5.0f, dq, 4, 2);
                    Add("DQ 1000", 1000f, 5.0f, dq, 4, 3);
                    break;
                default:
                    Add("FG 300", 300f, 2.5f, fgSpacing, 3, 1);
                    Add("FG 450", 450f, 2.5f, fgSpacing, 3, 2);
                    Add("FG 600", 600f, 2.5f, fgSpacing, 3, 2);
                    break;
            }
            return l;
        }

        /// <summary>The old outing stay: 3-6 h for every level, the same hash draw.</summary>
        private static uint OldStayFrames(uint hash, uint day)
        {
            uint h = Unity.Mathematics.math.hash(new Unity.Mathematics.uint2(hash, day ^ 0x6f75u));
            double u = h / 4294967296.0;
            return (uint)Math.Floor((3.0 + 3.0 * u) * SkiDayRules.FramesPerHour);
        }

        private static int PickLift(List<Lift> lifts, byte tier, Random rnd)
        {
            var fit = new List<int>();
            for (int i = 0; i < lifts.Count; i++)
                if (SkiCarrierRules.BandFits(tier, lifts[i].Band))
                    fit.Add(i);
            if (fit.Count == 0)
            {
                int easiest = 0;
                for (int i = 1; i < lifts.Count; i++)
                    if (lifts[i].Band < lifts[easiest].Band)
                        easiest = i;
                return easiest;
            }
            return fit[rnd.Next(fit.Count)];
        }

        /// <summary>One simulated day. <paramref name="outingShare"/> = the outing skiers' share (a check session took in
        /// 468 outing and 73 ski-day skiers: 0.865); <paramref name="lunch"/> = one lunch stop at the bottom between the hungry minutes
        /// (SkiLunchRules: TakerPermille, StayMin..MaxMinutes plus a 10 min walk each way), not modeled before.</summary>
        public static Result Simulate(string area, bool newRules, float[] mix, string mixName, int skiers, float fgSpacing, int seed,
                                      double outingShare = 0.9, bool lunch = false)
        {
            var lifts = Area(area, fgSpacing);
            var rnd = new Random(seed);
            const uint Day = 41u;
            uint closing = FrameAt(CloseHour), open = FrameAt(SkiDayRules.LiftsOpenHour), end = FrameAt(24.0);
            int[] byHour = { 169, 68, 31, 66, 27, 13, 3 };
            int byHourSum = 0;
            foreach (int n in byHour)
                byHourSum += n;
            var people = new List<Skier>(skiers);
            var queue = new PriorityQueue<Ev, long>();
            long seq = 0;
            void Push(uint at, Ev e) => queue.Enqueue(e, ((long)(at - Base) << 20) | (seq++ & 0xFFFFF));
            for (int i = 0; i < skiers; i++)
            {
                uint hash = (uint)(i + 1) * 2246822519u + (uint)seed * 97u;
                byte tier = SkiAbilityRules.TierOf(SkiAbilityRules.BaseSkill(hash, mix));
                SkiLine line = SkiCarrierRules.LineFor(tier, hash);
                var s = new Skier { Id = i, Tier = tier, SkiMps = line.SpeedMps, Outing = rnd.NextDouble() < outingShare, State = State.Before };
                if (s.Outing)
                {
                    int k = rnd.Next(byHourSum), h = 0;
                    while (k >= byHour[h])
                        k -= byHour[h++];
                    double intake = 7.0 + h + rnd.NextDouble();
                    double ready0 = Math.Max(intake + 0.25, SkiDayRules.LiftsOpenHour - 0.5);
                    uint start = SkiOutingRules.StartAt(FrameAt(intake), FrameAt(ready0), intake, SkiDayRules.LiftsOpenHour,
                                                        SkiDayRules.LiftsOpenHour - 0.5, hash, Day);
                    uint stay = newRules ? SkiOutingRules.StayFrames(hash, Day, tier) : OldStayFrames(hash, Day);
                    s.Ready = start;
                    s.Deadline = SkiOutingRules.Deadline(start, stay, true, closing);
                }
                else
                {
                    s.Ready = FrameAt(8.5 + rnd.NextDouble() * 3.5);
                    s.Deadline = closing;
                }
                s.Lift = PickLift(lifts, tier, rnd);
                s.ReadyHour = HourAt(s.Ready);
                s.DeadlineHour = HourAt(s.Deadline);
                people.Add(s);
                Push(s.Ready, new Ev { IsLift = false, Index = i });
            }
            for (int l = 0; l < lifts.Count; l++)
                Push(open + (uint)rnd.Next((int)lifts[l].Interval), new Ev { IsLift = true, Index = l });

            var waits = new List<double>();
            var r = new Result { Area = area, Rules = newRules ? "new" : "old", Mix = mixName, FgSpacing = fgSpacing, Skiers = skiers };
            uint maxRide = 0;
            foreach (Lift lf in lifts)
                maxRide = Math.Max(maxRide, lf.Ride);

            while (queue.TryDequeue(out Ev ev, out long key))
            {
                uint t = Base + (uint)(key >> 20);
                if (t > end)
                    break;
                if (ev.IsLift)
                {
                    Lift lf = lifts[ev.Index];
                    // the line pass: a rider who may no longer board leaves (InLine with the ride)
                    for (int q = lf.Line.Count - 1; q >= 0; q--)
                    {
                        Skier w = lf.Line[q];
                        if (SkiLiftDayRules.InLine(t, w.Deadline, w.LineSince, lf.Ride) == LineExit.Leave)
                        {
                            w.State = State.Done;
                            lf.Line.RemoveAt(q);
                        }
                    }
                    int boarded = 0;
                    for (int q = 0; q < lf.Line.Count && boarded < lf.Seats;)
                    {
                        Skier w = lf.Line[q];
                        if (!SkiLiftDayRules.AtOrAfter(t, w.LineSince + SkiLiftDayRules.LineStandFrames))
                        {
                            q++;
                            continue;
                        }
                        lf.Line.RemoveAt(q);
                        boarded++;
                        if (!SkiLiftDayRules.MayBoard(t, w.Deadline, lf.Ride))
                            r.BoardsAfterDeadline++;
                        if (SkiLiftDayRules.AtOrAfter(t, closing + 1u))
                            r.BoardsAfterClose++;
                        waits.Add((t - w.LineSince) / (SkiDayRules.FramesPerHour / 60.0));
                        if (w.LastBoard != 0u)
                        {
                            w.LapSum += t - w.LastBoard;
                            w.LapCount++;
                        }
                        w.LastBoard = t;
                        w.Rides++;
                        w.VerticalM += lf.RiseM;
                        lf.Rides++;
                        int hr = (int)Math.Floor(HourAt(t));
                        if (hr >= 0 && hr < 24)
                            lf.RidesByHour[hr]++;
                        w.State = State.Ride;
                        uint top = t + lf.Ride;
                        if (top > closing + SkiLiftDayRules.LastRideGraceFrames + maxRide)
                            r.RidesPastEnd++;
                        Push(top, new Ev { IsLift = false, Index = w.Id });
                    }
                    if (t < end)
                        Push(t + lf.Interval, ev);
                    continue;
                }
                Skier s = people[ev.Index];
                switch (s.State)
                {
                    case State.Before:
                    case State.Hidden:
                    {
                        // into the line (the intake, or back from a hidden run down)
                        Lift lf = lifts[s.Lift];
                        s.State = State.Line;
                        s.LineSince = t;
                        lf.Line.Add(s);
                        lf.PeakLine = Math.Max(lf.PeakLine, lf.Line.Count);
                        break;
                    }
                    case State.Ride:
                    {
                        Lift lf = lifts[s.Lift];
                        uint est = newRules ? SkiPaceRules.VisibleRunFrames(lf.LenM, s.Tier) : SkiLiftDayRules.RunDownFrames(lf.LenM);
                        TopExit top = newRules ? SkiPaceRules.AtTop(t, s.Deadline, est, true) : SkiLiftDayRules.DayTop(t, s.Deadline, est, true);
                        if (top == TopExit.Leave)
                        {
                            s.State = State.Done;   // the hidden way home
                            if (HourAt(t) > 22.0)
                                r.OnHillLate++;
                            break;
                        }
                        if (rnd.NextDouble() < VisibleShare)
                        {
                            float runM = lf.LenM * (float)(1.1 + 0.4 * rnd.NextDouble());
                            s.LastRunM = runM;
                            double sec = runM / (s.SkiMps * SkiPaceRules.VisibleSpineShare) + SkiCarrierRules.LapOverheadS;
                            s.State = State.Ski;
                            Push(t + (uint)Math.Ceiling(sec * 60.0), ev);
                        }
                        else
                        {
                            uint down = newRules ? SkiPaceRules.HiddenRunFrames(lf.LenM, s.Tier) : SkiLiftDayRules.RunDownFrames(lf.LenM);
                            s.State = State.Hidden;
                            Push(t + down, ev);
                        }
                        break;
                    }
                    case State.Ski:
                    {
                        if (HourAt(t) > 22.0)
                            r.OnHillLate++;
                        double minute = HourAt(t) * 60.0;
                        if (lunch && !s.Lunched && minute >= SkiLunchRules.HungryFromMinute && minute <= SkiLunchRules.HungryToMinute)
                        {
                            s.Lunched = true;
                            if (rnd.Next(1000) < SkiLunchRules.TakerPermille)
                            {
                                double stayMin = SkiLunchRules.StayMinMinutes + rnd.NextDouble() * (SkiLunchRules.StayMaxMinutes - SkiLunchRules.StayMinMinutes) + 20.0;
                                Push(t + (uint)Math.Ceiling(stayMin * SkiDayRules.FramesPerHour / 60.0), ev);   // back at the bottom after lunch
                                break;
                            }
                        }
                        int next = PickLift(lifts, s.Tier, rnd);
                        Lift nl = lifts[next];
                        float waitS = SkiCarrierRules.LineWaitS(nl.Line.Count, nl.Seats, nl.Speed, nl.SpacingM);
                        BottomChoice c = newRules
                            ? SkiCarrierRules.LapFits(t, s.Deadline, true, SkiCarrierRules.LapBudgetFrames(waitS, nl.LenM, nl.Speed), true)
                            : SkiCarrierRules.AtBottom(t, s.Deadline, true, SkiCarrierRules.LapFrames(waitS, nl.LenM, nl.Speed, s.LastRunM, s.SkiMps), true);
                        if (c == BottomChoice.GoHome)
                        {
                            s.State = State.Done;
                            break;
                        }
                        s.Lift = next;
                        s.State = State.Line;
                        s.LineSince = t;
                        nl.Line.Add(s);
                        nl.PeakLine = Math.Max(nl.PeakLine, nl.Line.Count);
                        break;
                    }
                }
            }

            double laps = 0, vert = 0;
            var lapMinSum = new double[4];
            var lapMinN = new int[4];
            foreach (Skier s in people)
            {
                laps += s.Rides;
                vert += s.VerticalM;
                r.LapsByTier[s.Tier] += s.Rides;
                r.VertByTier[s.Tier] += s.VerticalM;
                r.CountByTier[s.Tier]++;
                if (s.LapCount > 0)
                {
                    lapMinSum[s.Tier] += s.LapSum / (SkiDayRules.FramesPerHour / 60.0) / s.LapCount;
                    lapMinN[s.Tier]++;
                }
                r.Rides += s.Rides;
                double hours = Math.Max(0.0, s.DeadlineHour - s.ReadyHour);
                if (s.Outing)
                {
                    r.NOuting++;
                    r.LapsOuting += s.Rides;
                    r.HoursOuting += hours;
                    if (s.Rides > 0) r.RidersOuting++;
                }
                else
                {
                    r.NDay++;
                    r.LapsDay += s.Rides;
                    r.HoursDay += hours;
                    if (s.Rides > 0) r.RidersDay++;
                }
            }
            for (int t = 0; t < 4; t++)
            {
                if (r.CountByTier[t] > 0)
                {
                    r.LapsByTier[t] /= r.CountByTier[t];
                    r.VertByTier[t] /= r.CountByTier[t];
                }
                r.LapMinByTier[t] = lapMinN[t] > 0 ? lapMinSum[t] / lapMinN[t] : 0;
            }
            r.LapsMean = laps / Math.Max(1, skiers);
            r.VerticalPerSkier = vert / Math.Max(1, skiers);
            waits.Sort();
            double wsum = 0;
            foreach (double w in waits)
                wsum += w;
            r.MeanWaitMin = waits.Count > 0 ? wsum / waits.Count : 0;
            r.P95WaitMin = waits.Count > 0 ? waits[(int)(0.95 * (waits.Count - 1))] : 0;
            r.MaxWaitMin = waits.Count > 0 ? waits[waits.Count - 1] : 0;
            Lift busiest = lifts[0];
            foreach (Lift lf in lifts)
            {
                if (lf.Rides > busiest.Rides)
                    busiest = lf;
                r.PeakLine = Math.Max(r.PeakLine, lf.PeakLine);
            }
            int peak = 0;
            foreach (int n in busiest.RidesByHour)
                peak = Math.Max(peak, n);
            r.Busiest = busiest.Name;
            r.BusiestPeakPerHour = peak;
            r.BusiestCapacity = busiest.CapacityPerGameHour;
            return r;
        }

        private static string Row(Result r) => string.Format(CultureInfo.InvariantCulture,
            "{0,-7} {1,-3} {2,-9} FG {3,4:F1} m | laps {4:F2} (green {5:F2} blue {6:F2} black {7:F2} dbl {8:F2}) | rides {9} | vertical/skier {10:F0} m " +
            "| lap min g/b/k/d {11:F0}/{12:F0}/{13:F0}/{14:F0} | wait mean {15:F1} p95 {16:F1} max {17:F1} game min | peak line {18} | busiest {19} " +
            "{20:F0}/h of {21:F0}/h",
            r.Area, r.Rules, r.Mix, r.FgSpacing, r.LapsMean, r.LapsByTier[0], r.LapsByTier[1], r.LapsByTier[2], r.LapsByTier[3], r.Rides,
            r.VerticalPerSkier, r.LapMinByTier[0], r.LapMinByTier[1], r.LapMinByTier[2], r.LapMinByTier[3], r.MeanWaitMin, r.P95WaitMin,
            r.MaxWaitMin, r.PeakLine, r.Busiest, r.BusiestPeakPerHour, r.BusiestCapacity);

        /// <summary>The mean of three seeds.</summary>
        private static Result Avg(string area, bool newRules, float[] mix, string mixName, int skiers, float fg)
        {
            Result a = null;
            const int Seeds = 3;
            for (int k = 0; k < Seeds; k++)
            {
                Result r = Simulate(area, newRules, mix, mixName, skiers, fg, 1380 + k * 17);
                if (a == null)
                {
                    a = r;
                    continue;
                }
                a.LapsMean += r.LapsMean;
                a.VerticalPerSkier += r.VerticalPerSkier;
                a.MeanWaitMin += r.MeanWaitMin;
                a.P95WaitMin += r.P95WaitMin;
                a.MaxWaitMin = Math.Max(a.MaxWaitMin, r.MaxWaitMin);
                a.Rides += r.Rides;
                for (int t = 0; t < 4; t++)
                {
                    a.LapsByTier[t] += r.LapsByTier[t];
                    a.VertByTier[t] += r.VertByTier[t];
                    a.LapMinByTier[t] += r.LapMinByTier[t];
                }
                a.BoardsAfterDeadline += r.BoardsAfterDeadline;
                a.BoardsAfterClose += r.BoardsAfterClose;
                a.RidesPastEnd += r.RidesPastEnd;
                a.OnHillLate += r.OnHillLate;
                a.PeakLine = Math.Max(a.PeakLine, r.PeakLine);
                a.BusiestPeakPerHour = Math.Max(a.BusiestPeakPerHour, r.BusiestPeakPerHour);
            }
            a.LapsMean /= Seeds;
            a.VerticalPerSkier /= Seeds;
            a.MeanWaitMin /= Seeds;
            a.P95WaitMin /= Seeds;
            a.Rides /= Seeds;
            for (int t = 0; t < 4; t++)
            {
                a.LapsByTier[t] /= Seeds;
                a.VertByTier[t] /= Seeds;
                a.LapMinByTier[t] /= Seeds;
            }
            return a;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            var pairs = new List<(Result Old, Result New)>();
            string[] areas = { "corwen", "typical", "compact" };
            int[] crowd = { 500, 500, 200 };
            var mixes = new (float[] Mix, string Name)[] { (MixAdult, "adult"), (MixBeginners, "beginners"), (MixExperts, "experts") };
            Result typicalNew = null, corwenOld = null, corwenNew = null;
            for (int a = 0; a < areas.Length; a++)
                foreach (var m in mixes)
                {
                    Result o = Avg(areas[a], false, m.Mix, m.Name, crowd[a], 9.5f);
                    Result n = Avg(areas[a], true, m.Mix, m.Name, crowd[a], 9.5f);
                    pairs.Add((o, n));
                    Report.Add(Row(o));
                    Report.Add(Row(n));
                    if (m.Name == "adult" && areas[a] == "typical")
                        typicalNew = n;
                    if (m.Name == "adult" && areas[a] == "corwen")
                    {
                        corwenOld = o;
                        corwenNew = n;
                    }
                }
            // the fixed grip at the wider 15 m (1,800/h)
            Result typical15 = null;
            foreach (string area in areas)
            {
                int n = area == "compact" ? 200 : 500;
                Report.Add(Row(Avg(area, false, MixAdult, "adult", n, 15f)));
                Result r15 = Avg(area, true, MixAdult, "adult", n, 15f);
                Report.Add(Row(r15));
                if (area == "typical")
                    typical15 = r15;
            }
            // a check session's crowd (494 skiers) doubled: where the lines start to bind
            Report.Add(Row(Avg("corwen", true, MixAdult, "adult", 1000, 15f)));
            Report.Add(Row(Avg("typical", true, MixAdult, "adult", 1000, 15f)));
            // The same crowd at the shipped 9.5 m pitch, for the 9.5 m vs 15 m table
            Report.Add(Row(Avg("corwen", true, MixAdult, "adult", 1000, 9.5f)));
            Report.Add(Row(Avg("typical", true, MixAdult, "adult", 1000, 9.5f)));
            // the long-line lever. The typical area's crowd of 1,000 at the 15 m fixed grip, with and without a second green fixed grip.
            Result lineOne = Avg("typical", true, MixAdult, "adult", 1000, 15f);
            Result lineTwo = Avg("typical2", true, MixAdult, "adult", 1000, 15f);
            Report.Add(Row(lineTwo));

            // PD-1
            s_Check(typicalNew.LapsMean >= 3.0 && typicalNew.LapsMean <= 4.6, "pacesim/PD-1",
                    $"typical area, adult mix: {typicalNew.LapsMean:F2} laps per skier, not 3-4");
            s_Check(typical15.LapsMean >= 2.9, "pacesim/PD-1", $"typical area with the 15 m fixed grip: {typical15.LapsMean:F2} laps per skier, under 2.9");
            // PD-2
            foreach (var p in pairs)
                s_Check(p.New.LapsMean > p.Old.LapsMean, "pacesim/PD-2",
                        $"{p.New.Area} {p.New.Mix}: new {p.New.LapsMean:F2} laps not above old {p.Old.LapsMean:F2}");
            s_Check(corwenNew.LapsMean >= 1.4 * corwenOld.LapsMean, "pacesim/PD-2",
                    $"Corwen: {corwenOld.LapsMean:F2} -> {corwenNew.LapsMean:F2} laps, under +40 %");
            // PD-3
            s_Check(typicalNew.LapsByTier[3] > typicalNew.LapsByTier[0] && typicalNew.VertByTier[3] > typicalNew.VertByTier[0], "pacesim/PD-3",
                    $"experts {typicalNew.LapsByTier[3]:F2} laps / {typicalNew.VertByTier[3]:F0} m vs beginners {typicalNew.LapsByTier[0]:F2} / {typicalNew.VertByTier[0]:F0} m");
            s_Check(typicalNew.LapMinByTier[0] > typicalNew.LapMinByTier[3], "pacesim/PD-3",
                    $"a beginner's lap {typicalNew.LapMinByTier[0]:F0} min, not longer than an expert's {typicalNew.LapMinByTier[3]:F0}");
            // PD-4
            foreach (var p in pairs)
                s_Check(p.New.BoardsAfterDeadline == 0 && p.New.BoardsAfterClose == 0 && p.New.RidesPastEnd == 0 && p.New.OnHillLate == 0,
                        "pacesim/PD-4", $"{p.New.Area} {p.New.Mix}: {p.New.BoardsAfterDeadline} boardings past the deadline, {p.New.BoardsAfterClose} " +
                                        $"past closing, {p.New.RidesPastEnd} rides past the end, {p.New.OnHillLate} on the hill after 22:00");
            // PD-5
            s_Check(typicalNew.MeanWaitMin < 20.0, "pacesim/PD-5", $"typical area: mean wait {typicalNew.MeanWaitMin:F1} game minutes");
            // PD-6 (r141): a second lift of the same band shortens the lines (the hub's long-line lever line "add a lift beside it")
            // (the mean moves less: the blue lift beside them is full too. Measured: mean 41.5 -> 34.4, p95 185 -> 98, peak line 310 -> 175)
            s_Check(lineTwo.MeanWaitMin < 0.9 * lineOne.MeanWaitMin && lineTwo.P95WaitMin < 0.7 * lineOne.P95WaitMin &&
                    lineTwo.PeakLine < 0.7 * lineOne.PeakLine, "pacesim/PD-6",
                    $"1,000 skiers, 15 m: wait mean {lineOne.MeanWaitMin:F1} p95 {lineOne.P95WaitMin:F1} peak line {lineOne.PeakLine} with one green lift, " +
                    $"{lineTwo.MeanWaitMin:F1} / {lineTwo.P95WaitMin:F1} / {lineTwo.PeakLine} with two: the long lines are not shorter");
        }
    }
}
