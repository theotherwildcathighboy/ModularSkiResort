// r53 L3: the ski-day trip measure of one game day, for the `SkiDays [trips]` day line and the `SkiDays [hour]` line (developer log).
// It answers "why do car guests ride the bus: long walks to stops, waits, or price?" and "when do guests decide and arrive?".
// - By hour (0-23, the clock of the pass that counted it): claims sent (and tourists), fresh decisions (and with a car), on-time
//   arrivals, outing arrivals (vanilla tourist sightseeing meetings at our sign or lodges: people, parties, people at a lodge).
// - By trip cell (travel class x main mode, SkiDayTiming.TripCellOf): arrivals, held cars, the four phases (SkiDayTiming.TripPhasesOf),
//   all waits at a stop, the walk to the first stop or vehicle, the give-ups at a stop (r58), the first transit fare.
// - The parking at the target lodges (ParkingFees, from the lodge parking census) against the fares.
// Writer: SkiDaySystem (TripDayPass), main thread only. In memory only (no saved type): a load starts a partial day.
// Pure file: System, System.Globalization, System.Text only. Tests: tests/ResortBatch SkiDayTripTests.

using System;
using System.Globalization;
using System.Text;

namespace SkiResortMod.Systems
{
    /// <summary>r53 L3: the car spaces of a ski area's target lodges at the line (the census per lodge, SkiLodgeParkingSystem). The lodges'
    /// 600 m circles can overlap, so a space near two lodges counts twice: the fee range and the mean stay right.</summary>
    public struct ParkingFees
    {
        public int Lodges, Spaces, FreeSpaces, FeeMin, FeeMax;   // FeeMin -1 = no counted space
        public long FeeSpaceSum;                                 // sum of fee x spaces

        public static ParkingFees None => new ParkingFees { FeeMin = -1 };

        /// <summary>Adds one lodge's census. A lodge with no counted space adds to Lodges only.</summary>
        public void AddLodge(int spaces, int freeSpaces, int feeMin, int feeMax, long feeSpaceSum)
        {
            Lodges++;
            if (spaces <= 0)
                return;
            Spaces += spaces;
            FreeSpaces += Math.Max(0, freeSpaces);
            FeeSpaceSum += Math.Max(0L, feeSpaceSum);
            if (feeMin >= 0)
                FeeMin = FeeMin < 0 ? feeMin : Math.Min(FeeMin, feeMin);
            FeeMax = Math.Max(FeeMax, feeMax);
        }
    }

    public sealed class SkiDayTripDay
    {
        public const int Classes = 3, Modes = 5, Cells = Classes * Modes, Hours = 24;
        /// <summary>The R-a mark: the share of the day's intake before this hour (11:00).</summary>
        public const int MorningEndHour = 11;
        public const int NoDay = int.MinValue;

        private static readonly string[] s_ClassWords = { "walkers", "car class", "no car" };
        private static readonly string[] s_ModeWords = { "foot", "car", "transit", "taxi", "bike" };

        public int DayKey = NoDay;
        /// <summary>The minute of the first pass counted this day (-1 none): over 0 means the day started after a load.</summary>
        public int FirstMinute = -1;
        public int TiltOnPasses, TiltOffPasses;

        public readonly int[] Sent = new int[Hours], SentTourists = new int[Hours], Fresh = new int[Hours], FreshWithCar = new int[Hours],
                              Arrived = new int[Hours], OutingPeople = new int[Hours], OutingParties = new int[Hours], OutingAtLodge = new int[Hours];

        public readonly int[] N = new int[Cells], StopN = new int[Cells], Held = new int[Cells], FareN = new int[Cells], Waited = new int[Cells],
                              GaveUp = new int[Cells];
        public readonly double[] WalkTo = new double[Cells], Wait = new double[Cells], Ride = new double[Cells], WalkFrom = new double[Cells],
                                 WaitAll = new double[Cells], StopM = new double[Cells], Fare = new double[Cells];

        /// <summary>Anything counted this day.</summary>
        public bool HasData => FirstMinute >= 0;

        /// <summary>Clears every count and starts <paramref name="dayKey"/>.</summary>
        public void Reset(int dayKey)
        {
            DayKey = dayKey;
            FirstMinute = -1;
            TiltOnPasses = TiltOffPasses = 0;
            foreach (int[] a in new[] { Sent, SentTourists, Fresh, FreshWithCar, Arrived, OutingPeople, OutingParties, OutingAtLodge, N, StopN, Held, FareN, Waited, GaveUp })
                Array.Clear(a, 0, a.Length);
            foreach (double[] a in new[] { WalkTo, Wait, Ride, WalkFrom, WaitAll, StopM, Fare })
                Array.Clear(a, 0, a.Length);
        }

        /// <summary>The hour bin of a minute of the day (clamped 0..23).</summary>
        public static int HourOf(int minute) => Math.Max(0, Math.Min(Hours - 1, minute / 60));

        /// <summary>One pass: its clock (minute of the day), the tilt option of the pass, and its counts.</summary>
        public void AddPass(int minute, bool tiltOn, int sent, int sentTourists, int fresh, int freshWithCar, int arrived)
        {
            int h = HourOf(minute);
            if (FirstMinute < 0)
                FirstMinute = Math.Max(0, minute);
            if (tiltOn)
                TiltOnPasses++;
            else
                TiltOffPasses++;
            Sent[h] += Math.Max(0, sent);
            SentTourists[h] += Math.Max(0, sentTourists);
            Fresh[h] += Math.Max(0, fresh);
            FreshWithCar[h] += Math.Max(0, freshWithCar);
            Arrived[h] += Math.Max(0, arrived);
        }

        /// <summary>Outing arrivals seen since the last pass, booked at this pass's hour.</summary>
        public void AddOuting(int minute, int people, int parties, int atLodge)
        {
            int h = HourOf(minute);
            OutingPeople[h] += Math.Max(0, people);
            OutingParties[h] += Math.Max(0, parties);
            OutingAtLodge[h] += Math.Max(0, atLodge);
        }

        /// <summary>One trip cell's sums from a pass (the job's RM.Trip* counts and RH.Trip* sums of one row). gaveUp: r58, the arrivals
        /// whose walker gave up waiting at a stop on the way (the game's wait limit).</summary>
        public void AddCell(int cell, int n, int stopN, int held, int fareN, int waited, int gaveUp, double walkTo, double wait, double ride,
                            double walkFrom, double waitAll, double stopM, double fare)
        {
            if ((uint)cell >= Cells)
                return;
            N[cell] += n;
            StopN[cell] += stopN;
            Held[cell] += held;
            FareN[cell] += fareN;
            Waited[cell] += waited;
            GaveUp[cell] += gaveUp;
            WalkTo[cell] += walkTo;
            Wait[cell] += wait;
            Ride[cell] += ride;
            WalkFrom[cell] += walkFrom;
            WaitAll[cell] += waitAll;
            StopM[cell] += stopM;
            Fare[cell] += fare;
        }

        /// <summary>The sum of a[0 .. hour - 1].</summary>
        public static int SumBefore(int[] a, int hour)
        {
            int s = 0;
            for (int h = 0; h < Math.Min(hour, a.Length); h++)
                s += a[h];
            return s;
        }

        public static int Total(int[] a) => SumBefore(a, a.Length);

        /// <summary>A whole percent of part in whole, "n/a" when whole is 0.</summary>
        public static string Pct(int part, int whole)
            => whole > 0 ? ((int)Math.Round(100.0 * part / whole, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) + " %" : "n/a";

        /// <summary>The share of the day's count before MorningEndHour, 0..1 (NaN with no count). The R-a check reads it on Arrived.</summary>
        public static double ShareBeforeMorningEnd(int[] a)
        {
            int all = Total(a);
            return all > 0 ? SumBefore(a, MorningEndHour) / (double)all : double.NaN;
        }

        /// <summary>"on", "off", or "mixed (on in N of M passes)" when the option changed during the day.</summary>
        public string TiltText()
        {
            if (TiltOffPasses == 0)
                return "on";
            if (TiltOnPasses == 0)
                return "off";
            return Inv($"mixed (on in {TiltOnPasses} of {TiltOnPasses + TiltOffPasses} passes)");
        }

        /// <summary>The hourly line, written at the first pass of the next hour (Measurement diagnostics). <paramref name="day"/> is the day
        /// text, <paramref name="hour"/> the finished hour.</summary>
        /// <summary>True when the hour counted nothing (no send, decision, arrival or outing arrival): its [hour] line is skipped.</summary>
        public bool HourEmpty(int hour)
        {
            int h = Math.Max(0, Math.Min(Hours - 1, hour));
            return Sent[h] == 0 && SentTourists[h] == 0 && Fresh[h] == 0 && FreshWithCar[h] == 0 && Arrived[h] == 0 && OutingPeople[h] == 0 &&
                   OutingParties[h] == 0 && OutingAtLodge[h] == 0;
        }

        public string HourLine(string day, int hour)
        {
            int h = Math.Max(0, Math.Min(Hours - 1, hour));
            return Inv($"SkiDays [hour] {day} {h:D2}:00-{h + 1:D2}:00, morning tilt {TiltText()}: sent {Sent[h]} (tourists {SentTourists[h]}), ") +
                   Inv($"fresh decisions {Fresh[h]} ({FreshWithCar[h]} with a car), arrived {Arrived[h]}, outing arrivals {OutingPeople[h]} people in ") +
                   Inv($"{OutingParties[h]} parties ({OutingAtLodge[h]} at a lodge); day so far: sent {SumBefore(Sent, h + 1)}, arrived ") +
                   Inv($"{SumBefore(Arrived, h + 1)}, outing people {SumBefore(OutingPeople, h + 1)}");
        }

        /// <summary>The day line, written at the first pass of the next day. <paramref name="day"/> is the day text, <paramref name="fees"/>
        /// the parking at the target lodges at the line.</summary>
        public string DayLine(string day, in ParkingFees fees)
        {
            var sb = new StringBuilder(1024);
            sb.Append("SkiDays [trips] ").Append(day);
            if (FirstMinute > 0)
                sb.Append(Inv($" (from {FirstMinute / 60:D2}:{FirstMinute % 60:D2}, since the load)"));
            sb.Append(", all ski areas, morning tilt ").Append(TiltText()).Append(": ");
            Part(sb, "sent", Sent);
            sb.Append(", ");
            Part(sb, "arrived", Arrived);
            sb.Append(", ");
            Part(sb, "fresh decisions", Fresh);
            sb.Append(", outing arrivals ").Append(Total(OutingPeople)).Append(" people in ").Append(Total(OutingParties)).Append(" parties (")
              .Append(Total(OutingAtLodge)).Append(" at a lodge, ").Append(SumBefore(OutingPeople, MorningEndHour)).Append(" people by 11:00 = ")
              .Append(Pct(SumBefore(OutingPeople, MorningEndHour), Total(OutingPeople))).Append(')');
            sb.Append("; trips (arrivals, held a car, mean h walk before the first ride / stop waits before the first and after the last ride / ")
              .Append("first to last ride / walk after the last ride, all stop waits h, mean walk m to the first stop or vehicle, waited at a stop, ")
              .Append("gave up at a stop, mean fare):");
            int cells = 0;
            for (int cell = 0; cell < Cells; cell++)
            {
                if (N[cell] <= 0)
                    continue;
                cells++;
                sb.Append(cells == 1 ? " " : "; ").Append(CellText(cell));
            }
            if (cells == 0)
                sb.Append(" none");
            sb.Append("; parking at the target lodges: ").Append(FeesText(fees));
            sb.Append("; by hour 00-23: sent ").Append(Series(Sent)).Append(", fresh ").Append(Series(Fresh)).Append(", arrived ").Append(Series(Arrived))
              .Append(", outing people ").Append(Series(OutingPeople));
            return sb.ToString();
        }

        /// <summary>One cell: "car class by transit 92 (held a car 69): 0.60 / 0.90 / 1.30 / 0.50 h, waits 1.10 h, walk 410 m (90), waited 80,
        /// gave up 3, fare 1.0 (92)".</summary>
        public string CellText(int cell)
        {
            if ((uint)cell >= Cells || N[cell] <= 0)
                return "";
            int n = N[cell];
            int cls = cell / Modes, mode = cell % Modes;
            var sb = new StringBuilder(160);
            sb.Append(s_ClassWords[cls]).Append(" by ").Append(s_ModeWords[mode]).Append(' ').Append(n);
            if (cls == 1)
                sb.Append(" (held a car ").Append(Held[cell]).Append(')');
            sb.Append(Inv($": {WalkTo[cell] / n:F2} / {Wait[cell] / n:F2} / {Ride[cell] / n:F2} / {WalkFrom[cell] / n:F2} h, waits {WaitAll[cell] / n:F2} h, "));
            sb.Append(StopN[cell] > 0 ? Inv($"walk {StopM[cell] / StopN[cell]:F0} m ({StopN[cell]})") : "walk n/a");
            sb.Append(", waited ").Append(Waited[cell]).Append(", gave up ").Append(GaveUp[cell]);
            sb.Append(FareN[cell] > 0 ? Inv($", fare {Fare[cell] / FareN[cell]:F1} ({FareN[cell]})") : ", fare n/a");
            return sb.ToString();
        }

        /// <summary>"536 spaces at 3 lodges, 0 free, fee 10-10, mean 10.0", or "no counted space at N lodges".</summary>
        public static string FeesText(in ParkingFees f)
        {
            if (f.Spaces <= 0)
                return Inv($"no counted space at {f.Lodges} lodge(s)");
            return Inv($"{f.Spaces} spaces at {f.Lodges} lodge(s), {f.FreeSpaces} free, fee {Math.Max(0, f.FeeMin)}-{f.FeeMax}, ") +
                   Inv($"mean {f.FeeSpaceSum / (double)f.Spaces:F1}");
        }

        private static void Part(StringBuilder sb, string what, int[] a)
        {
            int all = Total(a), early = SumBefore(a, MorningEndHour);
            sb.Append(what).Append(' ').Append(all).Append(" (").Append(early).Append(" by 11:00 = ").Append(Pct(early, all)).Append(')');
        }

        private static string Series(int[] a)
        {
            var sb = new StringBuilder(96);
            for (int h = 0; h < a.Length; h++)
                sb.Append(h == 0 ? "" : ",").Append(a[h].ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
    }
}
