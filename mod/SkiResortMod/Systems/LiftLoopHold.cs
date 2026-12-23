// Pure math of a chairlift loop that stops and resumes, plus LiftHoursRules (the carriers' and the hub's lift hours).
// An unpowered lift's carriers stop: ChairPinSystem holds a loop per station pair (transient, no save data) and uses this arithmetic.
// Chair i stands at s_i = (offset_i + PhaseOf) % L; a resume rebase shifts every offset alike. Linked into tests/LiftBatch.
// GateOf fails open: a loop the census cannot explain keeps running. ExpectsLoop: a Shuttle (the tram) never owes a loop.
// Pure file: System and Unity.Mathematics only, plus the pure siblings LiftServedRule.cs, SkiCatalog.cs and SkiDayRules.cs. Static and
// Burst-safe except HeldSuffix (a log string, managed callers only). net48: no double.IsFinite (use math.isfinite), no Math.Clamp.
// Engine notes: EngineNotes/LiftLoopHold.md

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What ChairPin does with one loop this poll.</summary>
    public enum LoopGate : byte { Run = 0, Hold = 1 }

    public static class LiftLoopHold
    {
        /// <summary>Run when no census row is known for the loop's station pair, the row is not Complete, or the lift carries
        /// (LiftServedRule.Carries). Hold otherwise, i.e. exactly for a known Complete row that is unpowered (with PowerGatesService) or
        /// closed.</summary>
        public static LoopGate GateOf(bool rowKnown, bool complete, LiftPower power, bool closed)
        {
            return !rowKnown || !complete || LiftServedRule.Carries(complete, power, closed) ? LoopGate.Run : LoopGate.Hold;
        }

        /// <summary>The closed input of GateOf: the area has no open run (<paramref name="areaClosed"/>, SkiLiftChargeSystem.IsLiftClosed)
        /// or the player closed the lift (<paramref name="playerClosed"/>, SkiLiftService bit 0), and no rider of ours is on a carrier: a lift
        /// runs until it is empty, then holds. A power cut is not this input (GateOf holds an unpowered lift whatever rides it).</summary>
        public static bool ClosedForGate(bool areaClosed, bool playerClosed, bool occupied) => (areaClosed || playerClosed) && !occupied;

        /// <summary>ClosedForGate with the idle input (<see cref="IdleForGate"/>): an idle lift also runs until empty, then holds.</summary>
        public static bool ClosedForGate(bool areaClosed, bool playerClosed, bool occupied, bool idle) =>
            (areaClosed || playerClosed || idle) && !occupied;

        /// <summary>The lift has nothing to do. Outside the carriers' hours (<paramref name="restsOutOfHours"/>,
        /// LiftHoursRules.Rests) while nobody waits in its line ready to board (<paramref name="lineWaiting"/>: a night patroller or a
        /// last guest starts it again), or its top offers no open trail (<paramref name="topBlocked"/>, HazardRules.TopBlocksBoarding)
        /// unless that top only waits for a timed morning control (<paramref name="topWaitsForOpening"/>: its line waits, the lift must take
        /// it at the opening).</summary>
        public static bool IdleForGate(bool restsOutOfHours, bool lineWaiting, bool topBlocked, bool topWaitsForOpening) =>
            (restsOutOfHours && !lineWaiting) || (topBlocked && !topWaitsForOpening);

        /// <summary>IdleForGate with the dark: a lift whose top has only unlit trails rests after sunset (<paramref name="topDark"/>,
        /// DaylightRules.ClosesLift) while nobody waits in its line. Its guests went to another lift or home, so whoever waits there is a
        /// night patroller, and the lift starts again for it.</summary>
        public static bool IdleForGate(bool restsOutOfHours, bool lineWaiting, bool topBlocked, bool topWaitsForOpening, bool topDark) =>
            IdleForGate(restsOutOfHours, lineWaiting, topBlocked, topWaitsForOpening) || (topDark && !lineWaiting);

        /// <summary>The phase a held loop stands at: speed x frozenTimeS, the product ChairPinSystem.PhaseOf computes at the frozen
        /// clock, bit for bit.</summary>
        public static double FrozenPhase(double speedMps, double frozenTimeS)
        {
            return speedMps * frozenTimeS;
        }

        /// <summary>Re-base one offset at the resume so that (offset' + speed x nowTimeS) mod L == (offset + speed x frozenTimeS) mod L (to
        /// double rounding). offset' in [0, L). nowTimeS == frozenTimeS and offset in [0, L) return offset bit for bit. L not &gt; 0 or a
        /// non-finite input returns offset unchanged.</summary>
        public static double Rebase(double offset, double speedMps, double frozenTimeS, double nowTimeS, double lengthM)
        {
            if (!(lengthM > 0.0) || !math.isfinite(offset) || !math.isfinite(speedMps) || !math.isfinite(frozenTimeS) ||
                !math.isfinite(nowTimeS) || !math.isfinite(lengthM))
                return offset;
            double r = (offset + speedMps * (frozenTimeS - nowTimeS)) % lengthM;
            if (r < 0.0)
                r += lengthM;
            if (r >= lengthM)
                r -= lengthM;
            return r;
        }

        /// <summary>True when a complete lift of this type should have a ChairPin loop (Loop mover, or untyped). False for a
        /// Shuttle.</summary>
        public static bool ExpectsLoop(LiftTypeDef type)
        {
            return type == null || type.Mover != MoverKind.Shuttle;
        }

        /// <summary>The rebuild signature's held part: "" when nothing is held. Otherwise ", N held (why)", where why names the non-zero
        /// reasons: "no power", "closed", or "p no power, c closed". Negative counts read as 0.</summary>
        public static string HeldSuffix(int heldForPower, int heldClosed)
        {
            int p = Math.Max(heldForPower, 0), c = Math.Max(heldClosed, 0);
            if (p + c == 0)
                return string.Empty;
            string why = p > 0 && c > 0 ? p + " no power, " + c + " closed" : p > 0 ? "no power" : "closed";
            return ", " + (p + c) + " held (" + why + ")";
        }
    }

    /// <summary>The lift hours of the carriers and of the hub. The guests' hours are SkiDayRules':
    /// the first chair at LiftsOpenHour (09:00), the closing at CloseHourOf (sunset, 22:00 with a night run). The carriers spin up
    /// SpinUpLeadHours before the opening (SkiLiftDayRules.IntakeStartHour takes the first guests into the line then), so a line never
    /// waits at a held lift. Pure.</summary>
    public static class LiftHoursRules
    {
        /// <summary>The carriers start this long before the opening: the line forms from then on (game hours).</summary>
        public const double SpinUpLeadHours = 0.5;

        /// <summary>The hour the carriers start (08:30).</summary>
        public const double SpinUpHour = SkiDayRules.LiftsOpenHour - SpinUpLeadHours;

        /// <summary>Outside the guests' lift hours: before the opening or at or after <paramref name="closeHour"/> (the hub's "closed for
        /// the night"). NaN reads outside.</summary>
        public static bool OutOfHours(double hour, double closeHour) => !(hour >= SkiDayRules.LiftsOpenHour && hour < closeHour);

        /// <summary>Outside the carriers' hours: before the spin-up or at or after <paramref name="closeHour"/>. A lift rests then once
        /// its carriers and its line are empty (LiftLoopHold.IdleForGate). NaN reads outside.</summary>
        public static bool Rests(double hour, double closeHour) => !(hour >= SpinUpHour && hour < closeHour);
    }
}
