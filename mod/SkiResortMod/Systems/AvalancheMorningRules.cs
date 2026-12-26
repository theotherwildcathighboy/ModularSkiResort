// The avalanche morning: the player's choice for the trails of a ski area that wait for the patrol's morning control.
// Nobody has to choose. Without a choice the trails open as AvalancheRules.MorningOpenHour says.
//   Blast   costs BlastCostPerTrail a trail and opens them at BlastOpenHour. It cannot be taken back.
//   Wait    the default, chosen on purpose.
//   Closed  the trails stay closed until the night close. Wait and Closed can be changed into each other and into Blast.
// Pure file (System + AvalancheRules + SkiDayRules), linked into tests/ResortBatch (AV-M1..AV-M6).

using System;

namespace SkiResortMod.Systems
{
    /// <summary>The player's choice, saved with its day (SkiSetting.AvalancheMorning): append only. bindings.ts AVALANCHE_MORNING.
    /// NoPatrol is never saved: the row of an area whose dangerous trails no patrol covers.</summary>
    public enum MorningChoice : byte { None = 0, Blast = 1, Closed = 2, Wait = 3, NoPatrol = 4 }

    public static class AvalancheMorningRules
    {
        public const int BlastCostPerTrail = 1500;
        public const double BlastHours = 1.0;      // from the choice to the open trails, and never before the first chair
        public const double MinGainHours = 0.5;    // Blast is offered while it opens a trail at least this much sooner
        public const double FirstBlastHours = 0.1;   // from the choice to the first release: time to look there
        private const double StepsPerHour = 12.0;  // the blast's opening time is a multiple of 5 minutes

        public static int Pack(int dayKey, MorningChoice choice) => dayKey * 4 + ((int)choice & 3);

        /// <summary>The choice in <paramref name="saved"/> when it was made on <paramref name="dayKey"/>, else None.</summary>
        public static MorningChoice ChoiceOf(int saved, int dayKey) => saved >> 2 == dayKey ? (MorningChoice)(saved & 3) : MorningChoice.None;

        /// <summary>The message stands from the patrol's decision until the lifts close.</summary>
        public static bool InWindow(double hour) => hour >= AvalancheRules.ControlHour && hour < SkiDayRules.CloseHour;

        /// <summary>The hour the trails open when the patrol blasts at <paramref name="hour"/>.</summary>
        public static double BlastOpenHour(double hour) =>
            Math.Max(SkiDayRules.LiftsOpenHour, Math.Ceiling((hour + BlastHours) * StepsPerHour - 1e-6) / StepsPerHour);

        /// <summary><paramref name="lastOpenHour"/>: the hour the last waiting trail opens without the blast.</summary>
        public static bool BlastHelps(double hour, double lastOpenHour) => lastOpenHour - BlastOpenHour(hour) >= MinGainHours;

        public static bool CanChoose(MorningChoice now, MorningChoice next, bool blastHelps) =>
            now != MorningChoice.Blast && now != MorningChoice.NoPatrol && next != now &&
            (next == MorningChoice.Wait || next == MorningChoice.Closed || (next == MorningChoice.Blast && blastHelps));

        public static int Cost(int trails) => BlastCostPerTrail * Math.Max(0, trails);

        /// <summary>The until frame of one waiting trail after the choice. <paramref name="until"/>: its frame now,
        /// <paramref name="waitHour"/>: the hour it opens without a choice. 0 = it opens at once.</summary>
        public static int UntilFrame(MorningChoice was, MorningChoice next, int until, double waitHour, double hour, uint now)
        {
            switch (next)
            {
                case MorningChoice.Blast:
                    int blast = AvalancheRules.FrameIn(now, BlastOpenHour(hour) - hour);
                    return AvalancheRules.FrameAfter(until, (uint)blast) ? blast : until;
                case MorningChoice.Closed:
                    return AvalancheRules.FrameIn(now, SkiDayRules.NightCloseHour - hour);
                case MorningChoice.Wait when was == MorningChoice.Closed:
                    return waitHour > hour ? AvalancheRules.FrameIn(now, waitHour - hour) : 0;
                default:
                    return until;
            }
        }
    }
}
