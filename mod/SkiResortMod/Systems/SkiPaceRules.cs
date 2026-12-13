// Pure rules of a skier's pace over the day: what a lap costs on the game clock, by ability. Two clocks run in the mod. Everything a
// player can see moves in real time: a chair, a cabin and a skier on a trail move their meters per second per 60 simulation frames (the
// mover's clock). The day clock runs about ClockRatio (19.8) times faster: a game day is 262,144 frames, so a game hour is only about 182 s
// of movement. A visible lap (line, ride, ski-down) therefore costs game hours, and with the stricter lap rules a day skier did 1.4-3.7 laps.
//   Visible     never compressed. A skier the player can see skis at its tier's speed (SkiCarrierRules.SpeedMps: 20 / 32 / 44 / 50 km/h;
//               the radar studies below measured 19.9 / 32.4 / 44.5 km/h for beginners / intermediates / advanced), and a chair moves at its
//               rope speed.
//   Hidden      runs on the game clock: a skier nobody sees takes the time a real skier would take, in game minutes (HiddenRunFrames: the run
//               at its tier's mean pace with stops, MeanRunKmh). The hidden run down of a lap that no ski carrier takes and the hidden glide
//               or transfer at a lift top (SkiCarrierSystem, HiddenRate) both use it.
//   Estimates   the lap decisions estimate a visible run at the skier's own tier (VisibleRunFrames), not at one mixed speed.
// Research (est where marked): radar speeds by ability: JSAMS Plus 2023 (beginner 19.9, intermediate 32.4, advanced 44.5 km/h); PLOS ONE 2015
// (416 adults: slow 39, moderate 48, fast 54 km/h); an Alpine radar study of 1,399 skiers (mean 43.4 km/h). Mean pace over a run with
// turns and stops: a smartphone study (Salzburg Research, 31 skiers) split intermediate from advanced at 25 km/h average speed; the
// tiers' MeanRunKmh 12 / 20 / 27 / 32 sit around it (est). A day: Slopes app resort averages of 10-14 runs a day (Palisades Tahoe 10 runs,
// 10,320 ft); in the game the visible ride alone costs 0.5-3 game hours, so the target is 3-4 laps a day skier.
// Tests: tests/LiftBatch PaceTests (PC-*) and the day simulation PaceSimTests (PS-*). Pure file: System, Unity.Mathematics,
// SkiCarrierRules and SkiLiftDayRules (Burst-safe scalar members).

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

        /// <summary>A hidden glide's next arc: <paramref name="s"/> advanced by <paramref name="advanced"/> (the shown rate x HiddenRate), never
        /// past the spine entry <paramref name="entryS"/> while it is still before it (it shows there and skis on at the shown rate).</summary>
        public static float HiddenGlideS(float s, float advanced, float entryS) => s < entryS ? math.min(advanced, entryS) : advanced;
    }
}
