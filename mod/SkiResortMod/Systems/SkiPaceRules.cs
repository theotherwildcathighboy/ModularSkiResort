// SkiPaceRules: pure rules of a skier's pace over the day: what a lap costs on the game clock, by ability.
// Two clocks: what the player sees moves in real time (the mover's clock); the day clock runs about ClockRatio (19.8) times faster.
// Visible movement is never compressed (a seen skier skis at its tier's speed); a hidden skier takes a real skier's time in game minutes.
// Tests: tests/LiftBatch PaceTests and the day simulation PaceSimTests. Pure file: System, Unity.Mathematics, SkiCarrierRules and
// SkiLiftDayRules (Burst-safe scalar members).
// Engine notes: EngineNotes/SkiPaceRules.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiPaceRules
    {
        /// <summary>Simulation frames per game day (SkiDayRules.TicksPerDay; LiftBatch pins the pair).</summary>
        public const int FramesPerDay = 262144;

        /// <summary>Simulation frames per game second (the day clock): FramesPerDay / 86,400 = 3.034.</summary>
        public const double FramesPerGameSecond = FramesPerDay / 86400.0;

        /// <summary>Mover seconds per game second: the visible world runs this many times slower than the day clock (60 / 3.034 = 19.78).</summary>
        public const float ClockRatio = (float)(SkiLiftDayRules.FramesPerSecond / FramesPerGameSecond);

        /// <summary>A hidden glide or transfer at a lift top (SkiCarrierSystem: the rider Unspawned) moves this many times faster than a shown
        /// one: on the game clock. It is never seen; it shows again at its spine entry (clamped there, never past it).</summary>
        public const float HiddenRate = ClockRatio;

        /// <summary>Mean pace over a whole run by tier (green, blue, black, double black), km/h, with the turns, the stops and the
        /// regrouping (est: about 0.6 of the radar speeds, around the 25 km/h smartphone split between intermediate and advanced).</summary>
        public static readonly float[] MeanRunKmh = { 12f, 20f, 27f, 32f };

        /// <summary>A hidden run down never takes less than this (frames: one game minute).</summary>
        public const uint MinHiddenRunFrames = 182;

        /// <summary>A visible skier's progress along the spine against its own speed: the S-turns make its line about 1.17 times as long as
        /// the spine (a sine of amplitude A over a wave W crossing at 2 pi A / W = 0.84, every tier after FitToRun), plus the ramps.</summary>
        public const float VisibleSpineShare = 0.85f;

        /// <summary>The tier index, clamped.</summary>
        public static int TierIndex(byte tier) => math.min((int)tier, SkiCarrierRules.TierCount - 1);

        /// <summary>Frames of a hidden run down a lift of <paramref name="liftLengthM"/> (the run SkiLiftDayRules.RunDetour x the lift) for a
        /// skier of <paramref name="tier"/>: the real-world time at MeanRunKmh, on the game clock; at least MinHiddenRunFrames.</summary>
        public static uint HiddenRunFrames(float liftLengthM, byte tier)
        {
            double runM = math.max(0f, liftLengthM) * SkiLiftDayRules.RunDetour;
            double realS = runM / (MeanRunKmh[TierIndex(tier)] / 3.6);
            return (uint)math.max(MinHiddenRunFrames, math.ceil(realS * FramesPerGameSecond));
        }

        /// <summary>Frames a visible ski-down of a lift of <paramref name="liftLengthM"/> takes a skier of <paramref name="tier"/> (the estimate
        /// of the lap decisions at the top): the run (RunDetour x the lift) at the tier's speed x VisibleSpineShare, plus the glide-in and
        /// lead-out (SkiCarrierRules.LapOverheadS). The mover's clock: it is seen.</summary>
        public static uint VisibleRunFrames(float liftLengthM, byte tier)
        {
            float v = SkiCarrierRules.SpeedMps[TierIndex(tier)] * VisibleSpineShare;
            double s = math.max(0f, liftLengthM) * SkiLiftDayRules.RunDetour / v + SkiCarrierRules.LapOverheadS;
            return (uint)math.ceil(s * SkiLiftDayRules.FramesPerSecond);
        }

        /// <summary>A last run that starts before the deadline may end this long after it (frames: half a game hour, =
        /// SkiLiftDayRules.AfterCloseHomeFrames): the skier who rode the last chair skis down where the player can see it, as at a real resort,
        /// instead of taking the hidden way home from the top.</summary>
        public const uint LastRunGraceFrames = 5461;

        /// <summary>A day rider at the top (the lap rule before any ski carrier; SkiLiftDayRules.DayTop is the stricter rule): its lodge gone, or the
        /// deadline reached: Leave (the hidden way home). Else a Lap (a ski carrier, else the hidden run down) when the run down
        /// (<paramref name="runFrames"/>, VisibleRunFrames) ends within LastRunGraceFrames of the deadline. At a run's end past the deadline
        /// the skier goes home from there (SkiCarrierRules.LapFits). Wrap-safe.</summary>
        public static TopExit AtTop(uint now, uint deadline, uint runFrames, bool lodgeStands)
        {
            if (!lodgeStands || SkiLiftDayRules.AtOrAfter(now, deadline))
                return TopExit.Leave;
            return SkiLiftDayRules.AtOrAfter(now + runFrames, deadline + LastRunGraceFrames) ? TopExit.Leave : TopExit.Lap;
        }

        /// <summary>The last run down of the day ends at most this long after the deadline (frames: two game hours): one for the ride up that may
        /// end after closing (SkiLiftDayRules.LastRideGraceFrames), one for the run.</summary>
        public const uint LastRunDownFrames = 2u * SkiLiftDayRules.LastRideGraceFrames;

        /// <summary>A day rider whose day ends at the top (AtTop: Leave) still has the time to ski down in sight (<paramref name="runFrames"/>,
        /// VisibleRunFrames). With its lodge gone it goes home at once. Wrap-safe.</summary>
        public static bool LastRunFits(uint now, uint deadline, uint runFrames, bool lodgeStands) =>
            lodgeStands && SkiLiftDayRules.AtOrAfter(deadline + LastRunDownFrames, now + runFrames);

        /// <summary>A hidden glide's next arc: <paramref name="s"/> advanced by <paramref name="advanced"/> (the shown rate x HiddenRate), never
        /// past the spine entry <paramref name="entryS"/> while it is still before it (it shows there and skis on at the shown rate).</summary>
        public static float HiddenGlideS(float s, float advanced, float entryS) => s < entryS ? math.min(advanced, entryS) : advanced;
    }
}
