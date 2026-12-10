// Pure rules of the lift day (1.1 L2, docs/research/1.1/PLAN-1.1.md "L2 The lift day", L2-REPORT.md): a claimed skier who reaches its
// lodge is taken into custody, walks hidden to a base station, waits in the lift line (head at the load point, the rest single file
// through an enclosed terminal and into a serpentine corral on the snow), boards, rides, and at the top laps (hidden run down, back in
// line) or leaves (hidden walk to the lodge, released there, the leisure visit ends). The player's Close lift and the day's closing run
// the lift until it is empty. Since the wave-1 merge (DECISIONS 722) the run down is a ski carrier when S1a takes the rider: the
// ski-down IS the lap's way down, and the lap bookkeeping runs before the hand-off (DayTop). SkiRiderSystem.Day.cs applies these rules;
// tests/LiftBatch LiftDayTests (LD-1..LD-16) pins them. T6 reads LastRideMinute for the hub's "Last ride" line.
// Time: simulation frames. A carrier's speed in m/s is meters per 60 simulation frames (the chair mover's clock), so a walk or a run
// down is distance / speed x 60 frames. A game hour is SkiCustodyRules.HoldWindowFrames (10,923) frames.
// Pure file: System and Unity.Mathematics only (Burst-safe).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The lift's service as the hub shows it (L3 owns the text). Open: boarding. Closing: Close lift requested, riders still on
    /// the carriers (the lift runs until they are off). Closed: requested and empty (the carriers hold).</summary>
    public enum LiftServiceState : byte { Open = 0, Closing = 1, Closed = 2 }

    /// <summary>What a rider in line does now.</summary>
    public enum LineExit : byte { Stay = 0, Leave = 1 }

    /// <summary>What a day rider does at the top.</summary>
    public enum TopExit : byte { Lap = 0, Leave = 1 }

    public static class SkiLiftDayRules
    {
        /// <summary>Simulation frames per carrier-second (the mover's m/s clock).</summary>
        public const int FramesPerSecond = 60;

        /// <summary>Walking speed of a hidden walk (m/s, the vanilla pedestrian speed the SkiDay trip math uses).</summary>
        public const float WalkMps = 1.67f;

        /// <summary>Mean speed of a run down (m/s, estimate: a mixed-ability skier with stops, SKI-CAPACITY-REAL-WORLD s1.2) and the detour
        /// of a trail against the lift line.</summary>
        public const float SkiDownMps = 9f, RunDetour = 1.3f;

        /// <summary>Within this distance (m) of its lodge a claimed walker is taken into custody (the arrival intercept).</summary>
        public const float InterceptRadiusM = 60f;

        /// <summary>(r86, the r85 check: the first intercept pass of the process took 9.38 ms, 7.65 ms of it not the boot route) The
        /// intercept pass's main-thread budget in one frame (ms). Past it the pass stops before its next take and goes on in the next frame
        /// from the same walker, in the same order (InterceptGoesOn).</summary>
        public const double InterceptBudgetMs = 3.0;

        /// <summary>(r86) The intercept goes on to its next step in this frame: always when nothing moved yet this frame (the pass moves
        /// on), else when <paramref name="spentMs"/> plus the step's estimate still fits InterceptBudgetMs. The estimate
        /// <paramref name="unitMs"/> is the last measured cost of that kind of take (0 for a walker that is only judged). NaN: that kind
        /// was never measured in this process, so it counts as the whole budget and runs only first in a frame (a first take pays the
        /// process's first-use costs: new entity archetypes, the first boot route).</summary>
        public static bool InterceptGoesOn(bool movedThisFrame, double spentMs, double unitMs)
        {
            if (!movedThisFrame)
                return true;
            double est = unitMs >= 0.0 && !double.IsInfinity(unitMs) ? unitMs : InterceptBudgetMs;
            return spentMs + est <= InterceptBudgetMs;
        }

        /// <summary>A base station farther than this (m) from the lodge is out of reach on foot.</summary>
        public const float LiftReachM = 1500f;

        /// <summary>A skier joins the line only with at least this many frames left before its deadline (half a game hour).</summary>
        public const uint MinDayLeftFrames = 5461;

        /// <summary>A ride boarded by the deadline may end up to this long after it (one game hour): the lift runs until empty, with an end.
        /// Since wave 3 (DECISIONS 745 call 3) nobody boards after the deadline (MayBoard); before, a rider in line still boarded within it.</summary>
        public const uint LastRideGraceFrames = 10923;

        /// <summary>Line slots drawn. Riders behind them wait hidden (a long line costs no draw calls).</summary>
        public const int VisibleSlots = 96;

        /// <summary>Critic 2026-12-04 item 7: the line pass's structural writes per frame. A closing (every day rider leaves at once, then
        /// is released at its lodge) did all of them in one frame. Releases (ReleaseRider: about 10 structural changes, measured 0.11 ms
        /// each in the 2026-12 perf log) at most LinePassReleases per pass; hide / show changes (Unspawned on / off) and the leave /
        /// reroute starts that hide at most LinePassVisibility. Work past the budget stays as it is (a leaving rider keeps its ReadyAt, a
        /// line keeps its old pose) and the next frame runs the pass again until the backlog is gone: nothing is lost, only later.</summary>
        public const int LinePassReleases = 24;

        /// <summary>See LinePassReleases.</summary>
        public const int LinePassVisibility = 128;

        /// <summary>Takes one unit of a per-pass budget: true (and one less left) while any is left.</summary>
        public static bool Take(ref int budget)
        {
            if (budget <= 0)
                return false;
            budget--;
            return true;
        }

        /// <summary>Corral geometry: the head stands this far behind the load point; a corral lane holds LaneSlots slots; lanes are this
        /// far apart; the corral starts this far behind the terminal's end.</summary>
        public const float HeadBackM = 1.5f, LaneGapM = 1.2f, CorralGapM = 1.0f;
        public const int LaneSlots = 12;

        /// <summary>The terminal's depth (m) behind the load point that the line walks through single file before the corral (estimate per
        /// station building; a critic look in game sets the final value). Fixed grip and tram load at an open platform: 0.</summary>
        public static float TerminalDepthM(string liftTypeId)
        {
            switch (liftTypeId)
            {
                case "detachable": return 14f;
                case "gondola": return 16f;
                default: return 0f;
            }
        }

        /// <summary>Frames of a hidden walk over this distance.</summary>
        public static uint WalkFrames(float distanceM) =>
            (uint)math.ceil(math.max(0f, distanceM) / WalkMps * FramesPerSecond);

        /// <summary>Frames of a hidden run down a lift of this length (the run is RunDetour x the lift's length).</summary>
        public static uint RunDownFrames(float liftLengthM) =>
            (uint)math.ceil(math.max(0f, liftLengthM) * RunDetour / SkiDownMps * FramesPerSecond);

        /// <summary>Frames of a ride up a lift of this length at this rope speed (the mover's clock: m/s per 60 simulation frames). An
        /// unknown speed (0, the tram's shuttle) reads 0: the observed ride (SkiRiderSystem) stands in.</summary>
        public static uint RideFrames(float liftLengthM, float speedMps) =>
            speedMps > 0f ? (uint)math.ceil(math.max(0f, liftLengthM) / speedMps * FramesPerSecond) : 0u;

        /// <summary>Whether a day rider boarding now gets off within its deadline + LastRideGraceFrames (wave-1 T-L2 on long lifts,
        /// WAVE1-MERGE 5.10: Gully, 1,284 m of fixed grip one way, a 2.8-hour ride, still carried riders 2.5 game hours after the 21:00
        /// closing). The deadline is never past the day's closing (DayDeadline), so no carrier holds a day rider past closing + grace.</summary>
        public static bool RideEndsInTime(uint now, uint deadline, uint rideFrames) =>
            (int)(now + rideFrames - (deadline + LastRideGraceFrames)) <= 0;

        /// <summary>The day rider's boarding gate (LD-11, wave 3 DECISIONS 745 call 3): never after its deadline (which is never past the
        /// lift's closing, DayDeadline), and only when the ride ends by the deadline + LastRideGraceFrames (RideEndsInTime). The grace is
        /// for the ride, not for the boarding: the wave-2 slot showed "Last ride 21:16" on a lift that closes at 21:00.</summary>
        public static bool MayBoard(uint now, uint deadline, uint rideFrames) =>
            (int)(now - deadline) <= 0 && RideEndsInTime(now, deadline, rideFrames);

        /// <summary>T339: a rider who boarded fewer frames ago than this (or than half its ride) never gets off at the base: it is on its
        /// way up (a carrier boards anywhere within StationRadiusM of the base, also one still coming down).</summary>
        public const uint BaseWindowFrames = 2048;

        /// <summary>T339 (test slot 1: Close lift on Gully with 53 riders took 4 h 20 min to drain): whether a rider gets off a carrier that
        /// is coming down into the base. Before, a carrier unloaded only at the top, so a rider seated on the down side (the even-spacing
        /// restart at a load moves the chairs, OD-7) rode down past the base and all the way up again: up to a loop plus a ride (Gully:
        /// 5.8 + 2.8 game hours). Now every rider gets off at the next station. A rider who boarded within max(BaseWindowFrames, half a
        /// ride) is on its way up and stays on; one with no boarding frame (0: adopted at a load) gets off.</summary>
        public static bool OffAtBase(bool comingDown, uint boardedAt, uint now, uint rideFrames) =>
            comingDown && (boardedAt == 0u || (int)(now - boardedAt) > (int)math.max(BaseWindowFrames, rideFrames / 2u));

        /// <summary>T339: the longest a day skier's hidden way home (the run down and the walk to its lodge) lasts past the later of its
        /// deadline and the moment it starts home. Half a game hour.</summary>
        public const uint AfterCloseHomeFrames = 5461;

        /// <summary>T339 (test slot 1: day riders in custody until 23:29 and 01:38 after the 21:00 closing): the frame a day skier who starts
        /// home now is released at its lodge. The hidden run down and walk (<paramref name="hiddenFrames"/>) at a skier's pace, a game
        /// hour or more on a long lift, capped at AfterCloseHomeFrames past the later of now and its deadline. The skier is hidden all the
        /// way, so nobody sees it arrive early; the lift empties within the grace of its closing.</summary>
        public static uint HomeReadyAt(uint now, uint hiddenFrames, uint deadline)
        {
            uint natural = now + hiddenFrames;
            uint cap = (AtOrAfter(now, deadline) ? now : deadline) + AfterCloseHomeFrames;
            return AtOrAfter(natural, cap) ? cap : natural;
        }

        /// <summary>Simulation frames in a game day (SkiDayRules.TicksPerDay; a game hour is about LastRideGraceFrames).</summary>
        public const int FramesPerDay = 262144;

        /// <summary>The hub's "Last ride" (1.1 T6, DECISIONS 736; wave 3, 745 call 3): the last minute of the day a day rider may board a
        /// lift whose ride takes <paramref name="rideFrames"/>: MayBoard with the deadline at the closing (<paramref name="closeHour"/>,
        /// SkiDayRules.CloseHourOf). The closing itself at the latest; earlier on a lift whose ride would end past closing +
        /// LastRideGraceFrames. Minutes after midnight, floored (the first frame of that minute boards); never before midnight.</summary>
        public static int LastRideMinute(double closeHour, uint rideFrames)
        {
            double close = closeHour * 60.0;
            double minutes = math.min(close, close + ((double)LastRideGraceFrames - rideFrames) * 1440.0 / FramesPerDay);
            return minutes <= 0.0 ? 0 : (int)math.floor(minutes);
        }

        /// <summary>Wrap-safe "a is at or after b" for frame stamps less than half the uint range apart.</summary>
        public static bool AtOrAfter(uint a, uint b) => (int)(a - b) >= 0;

        /// <summary>Line order: holding riders first (their carrier was taken away), then by the frame the rider reached the line (FIFO),
        /// then by entity index (a stable tie). Negative: a boards before b.</summary>
        public static int LineOrder(bool holdingA, uint readyA, int indexA, bool holdingB, uint readyB, int indexB)
        {
            if (holdingA != holdingB)
                return holdingA ? -1 : 1;
            if (readyA != readyB)
                return AtOrAfter(readyA, readyB) ? 1 : -1;
            return indexA.CompareTo(indexB);
        }

        /// <summary>Whether a day skier walking to its lodge is taken into custody now: close enough to the lodge, a lift in reach, inside
        /// the lift hours and enough of the day left.</summary>
        public static bool Intercept(float distanceToLodgeM, bool liftInReach, bool liftHours, uint now, uint deadline) =>
            distanceToLodgeM <= InterceptRadiusM && liftInReach && liftHours && !AtOrAfter(now + MinDayLeftFrames, deadline);

        /// <summary>A day rider's deadline (wave-1 T-L2, WAVE1-MERGE 5.8): its Leisure's m_LastPossibleFrame, never past the latest lift
        /// closing of the day (<paramref name="closingFrame"/>, 21:00: SkiDayRules.TryClosingFrame with a night run open). A claim already
        /// caps its Leisure at its area's closing (SkiDayRules.ClaimDeadline); a Leisure from elsewhere (an adopted rider, a visit vanilla
        /// started) did not, and kept custody filling past closing. Outside the claim hours (<paramref name="inHours"/> false: the day is
        /// over) the deadline is now: the rider leaves on the next line pass.</summary>
        public static uint DayDeadline(uint leisureDeadline, bool inHours, uint closingFrame, uint now) =>
            !inHours ? now : AtOrAfter(leisureDeadline, closingFrame) ? closingFrame : leisureDeadline;

        /// <summary>A rider in line: stays until boarded while it may still board (up to its deadline); after the deadline it leaves (wave 3,
        /// DECISIONS 745 call 3: the last boarding is never after closing; before, it stayed for a last ride within LastRideGraceFrames).
        /// One that reached the line after its deadline leaves.</summary>
        public static LineExit InLine(uint now, uint deadline, uint readyFrame) => InLine(now, deadline, readyFrame, 0u);

        /// <summary>InLine on a lift whose ride takes <paramref name="rideFrames"/>: a rider who can no longer board (MayBoard: past its
        /// deadline, or a ride that would end after the deadline + LastRideGraceFrames) leaves.</summary>
        public static LineExit InLine(uint now, uint deadline, uint readyFrame, uint rideFrames)
        {
            if (AtOrAfter(readyFrame, deadline) && readyFrame != deadline)
                return LineExit.Leave;
            return MayBoard(now, deadline, rideFrames) ? LineExit.Stay : LineExit.Leave;
        }

        /// <summary>A day rider at the top: another lap when it would be back in line before its deadline, else it leaves.</summary>
        public static TopExit AtTop(uint now, uint deadline, uint runDownFrames) =>
            AtOrAfter(now + runDownFrames, deadline) ? TopExit.Leave : TopExit.Lap;

        /// <summary>A day rider at the top, before any ski carrier (DECISIONS 722): the lap bookkeeping first. Only the day deadline (a run
        /// down that ends past it) or the rider's lodge gone send it home: Leave (DayAtTop's way home, never a carrier). A closing or Closed
        /// lift does not: with day left it is a Lap, a ski carrier when S1a takes the rider, else the hidden run down, after which L2's line
        /// pass reroutes it to another open lift (SkiCustodyRules.Decide Line x CloseLift = Reroute). Both count as a lap.</summary>
        public static TopExit DayTop(uint now, uint deadline, uint runDownFrames, bool lodgeStands) =>
            !lodgeStands ? TopExit.Leave : AtTop(now, deadline, runDownFrames);

        /// <summary>At a ski run's end (DECISIONS 722), with a known lift at the bottom: a day rider takes its line while its lodge stands,
        /// even when that lift takes no riders now (L2's line rules then reroute it from a closed lift, hold it for power, or send it home
        /// at the deadline); with its lodge gone it takes no line. Any other skier takes the line only when the lift takes riders. No line:
        /// released at the bottom station (the release ladder: its walk lanes, else the nearest).</summary>
        public static bool CarrierLapAtBottom(bool liftKnown, bool liftAccepts, bool dayRider, bool lodgeStands) =>
            liftKnown && (dayRider ? lodgeStands : liftAccepts);

        /// <summary>Whether a held skier counts as ON SITE at its lodge in the ski-day books (SkiRiderSystem.CopyDayCustody, read by
        /// SkiDaySystem's ResolveJob and SkiGuestCounterSystem; critic 2026-12-04 item 3). A day rider in the custody table (line, chair,
        /// hidden lap) counts while it has a citizen and a lodge. A day rider on a ski carrier (DECISIONS 722: the ski-down IS the lap) counts
        /// too, while its creature lives and its lodge stands; before this rule it dropped out at the first top handoff, so its claim
        /// resolved to Left and "room on the hill" freed while it still lapped. Custody that never breaks is also the one-ticket rule: the
        /// counter books an arrival only when a guest turns up on site (a set difference per scan), so an unbroken lap books none.</summary>
        public static bool CountsOnSite(bool day, bool hasCitizen, bool hasLodge, bool onCarrier, bool bodyLive, bool lodgeStands) =>
            day && hasCitizen && hasLodge && (!onCarrier || (bodyLive && lodgeStands));

        /// <summary>Whether a carrier at the base takes riders: the loop runs (not held for power or closing), the player has not closed
        /// the lift, the area is open (a run is open) and the lift hours have begun.</summary>
        public static bool BoardingOpen(bool held, bool playerClosed, bool areaClosed, bool liftHours) =>
            !held && !playerClosed && !areaClosed && liftHours;

        // ------------------------------------------------------------ Close lift (SkiLiftService.m_Flags, bit 0)

        /// <summary>SkiLiftService.m_Flags bit 0: the player closed the lift. The only saved bit; the rest is rebuilt.</summary>
        public const int FlagCloseRequested = 1;

        /// <summary>A Close lift / Open lift request applied to the saved flags (read-modify-write: other bits kept).</summary>
        public static int ApplyRequest(int flags, bool close) =>
            close ? flags | FlagCloseRequested : flags & ~FlagCloseRequested;

        public static bool CloseRequested(int flags) => (flags & FlagCloseRequested) != 0;

        /// <summary>The service state from the saved choice and the riders still on the carriers.</summary>
        public static LiftServiceState ServiceOf(bool closeRequested, int carrierRiders) =>
            !closeRequested ? LiftServiceState.Open : carrierRiders > 0 ? LiftServiceState.Closing : LiftServiceState.Closed;

        // ------------------------------------------------------------ the corral

        /// <summary>Slot <paramref name="slot"/> of the line in the load point's frame (+z = the carriers' travel at the load point, uphill;
        /// +x = right, the up lane's side, away from the down lane): the head HeadBackM behind the load point, single file back through the
        /// terminal (<paramref name="terminalDepthM"/>), then a serpentine corral of lanes LaneSlots long on the right, each lane LaneGapM
        /// farther back. <paramref name="facing"/> is the unit xz direction the rider looks (toward the slot ahead).</summary>
        public static float2 CorralSlot(int slot, float terminalDepthM, out float2 facing)
        {
            float step = SkiCustodyRules.SlotSpacingM;
            int inTerminal = terminalDepthM > 0f ? (int)math.floor(terminalDepthM / step) : 0;
            if (slot < 0)
                slot = 0;
            if (slot <= inTerminal)
            {
                facing = new float2(0f, 1f);
                return new float2(0f, -HeadBackM - slot * step);
            }
            int k = slot - inTerminal - 1;
            int lane = k / LaneSlots, pos = k % LaneSlots;
            float z = -HeadBackM - inTerminal * step - CorralGapM - lane * LaneGapM;
            bool outward = (lane & 1) == 0;   // even lanes run from the terminal's line outward (+x), odd lanes back
            float x = outward ? pos * step : (LaneSlots - 1 - pos) * step;
            if (outward)
                facing = pos == 0 ? new float2(0f, 1f) : new float2(-1f, 0f);
            else
                facing = pos == 0 ? new float2(0f, 1f) : new float2(1f, 0f);
            return new float2(x, z);
        }
    }
}
