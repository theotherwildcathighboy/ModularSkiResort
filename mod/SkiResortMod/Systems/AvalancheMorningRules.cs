// The avalanche morning: the player's choice for the trails of a ski area that the patrol controls.
// Nobody has to choose. Without a choice every trail opens and closes as AvalancheRules.Step says.
//   Blast   costs money for each trail that gains by it, and opens them at BlastOpenHour. It cannot be taken back.
//   Wait    the default, chosen on purpose.   Closed  the trails stay closed until the night close, and Wait takes that back.
//   A quiet morning (danger from MorningAt, no control): a blast prevents the closure of a trail whose danger reaches ControlAt later today.
// Pure file (System + AvalancheRules + SkiDayRules), linked into tests/ResortBatch (AV-M1..AV-M8). Engine note: AvalancheMorningRules.md

using System;

namespace SkiResortMod.Systems
{
    /// <summary>The player's choice, saved with its day (SkiSetting.AvalancheMorning): append only. bindings.ts AVALANCHE_MORNING.
    /// NoPatrol is never saved: the row of an area whose dangerous trails no patrol covers.</summary>
    public enum MorningChoice : byte { None = 0, Blast = 1, Closed = 2, Wait = 3, NoPatrol = 4 }

    public static class AvalancheMorningRules
    {
        public const double MorningAt = 0.15;      // the message of a quiet morning; the control's own bar is AvalancheRules.ControlAt
        public const int BlastCostPerTrail = 1500, QuietCostPerTrail = 500;
        public const double BlastHours = 1.0;      // from the choice to the open trails, and never before the first chair
        public const double MinGainHours = 0.5;    // a blast must give a trail at least this much more open time
        public const double CloseMarginHours = 1.0;   // and open it at least this long before the trail closes
        public const double FirstBlastHours = 0.1;   // from the choice to the first release: time to look there
        private const double StepsPerHour = 12.0;  // the blast's opening time is a multiple of 5 minutes
        private const double NightSlackHours = 0.3;

        public static int Pack(int dayKey, MorningChoice choice) => dayKey * 4 + ((int)choice & 3);

        /// <summary>The choice in <paramref name="saved"/> when it was made on <paramref name="dayKey"/>, else None.</summary>
        public static MorningChoice ChoiceOf(int saved, int dayKey) => saved >> 2 == dayKey ? (MorningChoice)(saved & 3) : MorningChoice.None;

        /// <summary>The message stands from the patrol's decision until the lifts close.</summary>
        public static bool InWindow(double hour) => hour >= AvalancheRules.ControlHour && hour < SkiDayRules.CloseHour;

        /// <summary>The hour the trails open when the patrol blasts at <paramref name="hour"/>.</summary>
        public static double BlastOpenHour(double hour) =>
            Math.Max(SkiDayRules.LiftsOpenHour, Math.Ceiling((hour + BlastHours) * StepsPerHour - 1e-6) / StepsPerHour);

        /// <summary>A blast at <paramref name="hour"/> pays for a trail that opens at <paramref name="waitHour"/> without it. The trail takes
        /// skiers from <paramref name="openHour"/> to <paramref name="closeHour"/> today (0 = not at all).</summary>
        public static bool BlastGains(double hour, double waitHour, double openHour, double closeHour)
        {
            double open = Math.Max(BlastOpenHour(hour), openHour);
            return closeHour - open >= CloseMarginHours && Math.Min(waitHour, closeHour) - open >= MinGainHours;
        }

        // ------------------------------------------------------------------------------------------------ the quiet morning

        /// <summary>A quiet morning's blast is done before the first chair: it never closes an open trail.</summary>
        public static bool QuietWindow(double hour) => hour >= AvalancheRules.ControlHour && BlastOpenHour(hour) <= SkiDayRules.LiftsOpenHour;

        /// <summary>The danger of a trail now ([0]) and in the hours after it, from the year's table as the hourly pass will read it.</summary>
        public static void Forecast(float[] precip, float[] ambient, int hourNow, int armedHours, float startY, float baseHeightM, float lapsePerM,
                                    float freezingC, float terrain, double stormScale, int frequencyPct, double[] into)
        {
            for (int k = 0; k < into.Length; k++)
            {
                AvalancheRules.Weather(precip, ambient, hourNow + k, armedHours + k, startY, baseHeightM, lapsePerM, freezingC, out double newCm, out int warm);
                into[k] = AvalancheRules.DangerOf(terrain, newCm, warm, stormScale, frequencyPct);
            }
        }

        /// <summary>In how many hours AvalancheRules.Step closes a trail for the rising danger, 0 = not in these hours. The area's danger
        /// counts for an Experts-only trail.</summary>
        public static int RiseIn(double[] own, double[] area, bool expertsOnly)
        {
            for (int k = 1; k < own.Length; k++)
                if (own[k - 1] < AvalancheRules.ControlAt && AvalancheRules.MorningDanger(own[k], area[k], expertsOnly) >= AvalancheRules.ControlAt)
                    return k;
            return 0;
        }

        /// <summary>The closure that begins at <paramref name="riseHour"/> takes open hours from the trail, so its blast is worth the money.</summary>
        public static bool QuietGains(double hour, double riseHour, double openHour, double closeHour) =>
            QuietWindow(hour) && riseHour > hour && closeHour - openHour >= CloseMarginHours &&
            Math.Min(riseHour + AvalancheRules.RiseCloseHours, closeHour) - Math.Max(riseHour, openHour) >= MinGainHours;

        // ------------------------------------------------------------------------------------------------ the choice

        /// <summary><paramref name="now"/>: what the row shows. <paramref name="gains"/>: a trail gains by a blast.</summary>
        public static bool CanChoose(MorningChoice now, MorningChoice next, bool gains, bool quiet)
        {
            if (now == MorningChoice.Blast || now == MorningChoice.NoPatrol || next == now)
                return false;
            return next == MorningChoice.Wait || (next == MorningChoice.Closed && !quiet) || (next == MorningChoice.Blast && gains);
        }

        public static int Cost(int waiting, int quiet) => BlastCostPerTrail * Math.Max(0, waiting) + QuietCostPerTrail * Math.Max(0, quiet);

        /// <summary>The until frame of a trail that the patrol blasts now. <paramref name="until"/>: its frame without that; 0 or a frame that passed = none.</summary>
        public static int BlastUntil(int until, double hour, uint now)
        {
            int blast = AvalancheRules.FrameIn(now, BlastOpenHour(hour) - hour);
            return until == 0 || !AvalancheRules.FrameAfter(until, now) || AvalancheRules.FrameAfter(until, (uint)blast) ? blast : until;
        }

        /// <summary>The until frame of a trail that stays closed today.</summary>
        public static int HoldUntil(double hour, uint now) => AvalancheRules.FrameIn(now, SkiDayRules.NightCloseHour - hour);

        /// <summary>The frame at which a trail that stays closed would open without that choice; 0 = it does not stay closed by choice.
        /// <paramref name="saved"/>: SkiSetting.AvalancheMorningOpen, valid when it lies between this morning's decision and the until frame.
        /// Without it (a piece of a cut trail) a trail that is closed until the night close opens at <paramref name="decisionHour"/>.</summary>
        public static int HeldFrom(int saved, int until, double decisionHour, double hour, uint now)
        {
            uint morning = now - (uint)Math.Round(Math.Max(0.0, hour - AvalancheRules.ControlHour) * AvalancheRules.FramesPerHour);
            if (saved != 0 && (int)((uint)saved - morning) >= 0 && (int)((uint)until - (uint)saved) > 0)
                return saved;
            double untilHour = hour + (int)((uint)until - now) / AvalancheRules.FramesPerHour;
            if (Math.Abs(untilHour - SkiDayRules.NightCloseHour) > NightSlackHours || decisionHour > SkiDayRules.NightCloseHour - NightSlackHours)
                return 0;
            int from = (int)(now + (uint)(int)Math.Round((decisionHour - hour) * AvalancheRules.FramesPerHour));
            return from == 0 ? 1 : from;
        }
    }
}
