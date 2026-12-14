// Sightseeing skiers over the day: the staggered start of an outing taken in before the first chair, the stay from that start, and
// the first chair at 09:00 (SkiOutingRules.StartAt, ShiftDeadline; SkiDayRules.LiftsOpenHour). Where-tags `outing/OS-*`.
// - OS-START   StartAt: from the first chair on (and for NaN) the walk's end; before it a start in [intake, intake + StartSpreadHours],
//              never before the walk's end, one draw per citizen and day, spread over the window. ShiftDeadline caps at the closing.
// - OS-MODEL   the pure day model on the outing intakes of the AB check session (377 intakes by hour, a 15-minute walk): skiers on
//              the mountain (in line, riding or skiing: from the line to the deadline) at each full hour, the old rule (first chair
//              08:00, stay from the intake) against the new (first chair 09:00, staggered start, stay from the start). More skiers from
//              11:00 to 15:00 (10:00 keeps at least 70 % of the old count), fewer waiting for the first chair.

using System;
using System.Collections.Generic;
using System.Text;
using SkiResortMod.Systems;
using O = SkiResortMod.Systems.SkiOutingRules;

namespace ResortBatch
{
    public static class OutingStartTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;
        private const uint Day0 = 1000000u;   // midnight of the model's day

        private static uint FrameAt(double hour) => Day0 + (uint)Math.Round(hour * SkiDayRules.FramesPerHour);
        private static double HourAt(uint frame) => (frame - Day0) / SkiDayRules.FramesPerHour;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Start();
            Model();
        }

        private static void Start()
        {
            const string W = "outing/OS-START";
            uint now = FrameAt(7.0), ready = FrameAt(7.25);
            s_Check(O.StartAt(FrameAt(9.5), FrameAt(9.75), 9.5, 9.0, 8.5, 5u, 3u) == FrameAt(9.75), W, "after the first chair: not the walk's end");
            s_Check(O.StartAt(now, ready, double.NaN, 9.0, 8.5, 5u, 3u) == ready, W, "NaN hour: not the walk's end");
            double lo = double.MaxValue, hi = double.MinValue;
            int[] bins = new int[4];
            for (uint c = 0; c < 6000; c++)
            {
                uint s = O.StartAt(now, ready, 7.0, 9.0, 8.5, c * 2654435761u, 3u);
                double h = HourAt(s);
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
                bins[Math.Min(3, (int)((h - 8.5) / (O.StartSpreadHours / 4.0)))]++;
                s_Check(s == O.StartAt(now, ready, 7.0, 9.0, 8.5, c * 2654435761u, 3u), W, "not one draw per citizen and day");
            }
            s_Check(lo >= 8.5 - 1e-3 && hi <= 8.5 + O.StartSpreadHours + 1e-3 && lo < 8.6 && hi > 8.5 + O.StartSpreadHours - 0.1, W, $"the starts span {lo:F2}..{hi:F2}");
            foreach (int b in bins)
                s_Check(b > 1300 && b < 1700, W, "the starts bunch: " + string.Join("/", bins));
            // a long walk: never before its end
            uint late = FrameAt(12.0);
            s_Check(O.StartAt(now, late, 7.0, 9.0, 8.5, 77u, 3u) == late, W, "a start before the walk's end");
            s_Check(O.ShiftDeadline(FrameAt(14.0), FrameAt(16.0) - FrameAt(14.0), FrameAt(16.5)) == FrameAt(16.0) &&
                    O.ShiftDeadline(FrameAt(15.0), FrameAt(17.0) - FrameAt(15.0), FrameAt(16.5)) == FrameAt(16.5), W, "ShiftDeadline");
        }

        private static void Model()
        {
            const string W = "outing/OS-MODEL";
            // the AB check session's outing intakes by hour (07:00 .. 13:00): 377
            int[] byHour = { 169, 68, 31, 66, 27, 13, 3 };
            const double Walk = 0.25, Close = 16.5;
            int[] oldOn = new int[24], newOn = new int[24];
            int oldFirst = 0, newFirst = 0, k = 0;
            for (int h = 0; h < byHour.Length; h++)
                for (int i = 0; i < byHour[h]; i++, k++)
                {
                    double intake = 7.0 + h + (i + 0.5) / byHour[h];
                    uint hash = (uint)(k + 1) * 2246822519u, day = 41u;
                    double stay = O.StayFrames(hash, day) / SkiDayRules.FramesPerHour;
                    // the old rule: in line from max(walk's end, 07:30), the stay from the intake
                    double oldReady = Math.Max(intake + Walk, 7.5), oldDead = Math.Min(intake + stay, Close);
                    // the new rule: in line from max(walk's end, 08:30) or the staggered start, the stay from then
                    double ready0 = Math.Max(intake + Walk, SkiDayRules.LiftsOpenHour - 0.5);
                    uint start = O.StartAt(FrameAt(intake), FrameAt(ready0), intake, SkiDayRules.LiftsOpenHour, SkiDayRules.LiftsOpenHour - 0.5, hash, day);
                    double newReady = HourAt(start);
                    double newDead = HourAt(O.Deadline(start, O.StayFrames(hash, day), true, FrameAt(Close)));
                    for (int t = 0; t < 24; t++)
                    {
                        if (oldReady <= t && t < oldDead)
                            oldOn[t]++;
                        if (newReady <= t && t < newDead)
                            newOn[t]++;
                    }
                    if (oldReady <= 8.0 && oldDead > 8.0)
                        oldFirst++;
                    if (newReady <= SkiDayRules.LiftsOpenHour && newDead > SkiDayRules.LiftsOpenHour)
                        newFirst++;
                }
            var line = new StringBuilder();
            for (int t = 8; t <= 16; t++)
                line.Append(t == 8 ? "" : ", ").Append(t.ToString("D2")).Append(":00 ").Append(oldOn[t]).Append(" -> ").Append(newOn[t]);
            for (int t = 11; t <= 15; t++)
                s_Check(newOn[t] >= oldOn[t], W, $"{t:D2}:00: {newOn[t]} on the mountain, fewer than before ({oldOn[t]})");
            s_Check(newOn[10] * 10 >= oldOn[10] * 7, W, $"10:00: {newOn[10]} on the mountain, under 70 % of before ({oldOn[10]})");
            s_Check(newFirst < oldFirst, W, $"the first chair: {newFirst} waiting, not fewer than before ({oldFirst})");
            int oldPeak = 0, newPeak = 0;
            for (int t = 0; t < 24; t++)
            {
                oldPeak = Math.Max(oldPeak, oldOn[t]);
                newPeak = Math.Max(newPeak, newOn[t]);
            }
            s_Check(newOn[13] * 2 >= newPeak, W, $"13:00 holds {newOn[13]}, under half the peak {newPeak}");
            Report.Add($"OS-MODEL {k} outing intakes, on the mountain at the full hour (old 08:00 first chair, stay from the intake -> new): {line}");
            Report.Add($"OS-MODEL in line for the first chair: {oldFirst} (08:00) -> {newFirst} (09:00); peak {oldPeak} -> {newPeak}; " +
                       $"13:00 {oldOn[13]} -> {newOn[13]}, 15:00 {oldOn[15]} -> {newOn[15]}");
        }
    }
}
