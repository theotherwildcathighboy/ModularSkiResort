// Pure rules of the lift day: a claimed skier who reaches its
// lodge is taken into custody, walks hidden to a base station, waits in the lift line (a serpentine corral on the snow beside the
// terminal, on the loading side, clear of the station building), boards, rides, and at the top laps (hidden run down, back in
// line) or leaves (hidden walk to the lodge, released there, the leisure visit ends). The player's Close lift and the day's closing run
// the lift until it is empty. The run down is a ski carrier when SkiCarrierSystem takes the rider: the
// ski-down IS the lap's way down, and the lap bookkeeping runs before the hand-off (DayTop). SkiRiderSystem.Day.cs applies these rules;
// tests/LiftBatch LiftDayTests (LD-1..LD-16) pins them. The hub's "Last ride" line reads LastRideMinute.
// Time: simulation frames. A carrier's speed in m/s is meters per 60 simulation frames (the chair mover's clock), so a walk or a run
// down is distance / speed x 60 frames. A game hour is SkiCustodyRules.HoldWindowFrames (10,923) frames.
// Pure file: System and Unity.Mathematics only (Burst-safe).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The lift's service as the hub shows it (the hub owns the text). Open: boarding. Closing: Close lift requested, riders still on
    /// the carriers (the lift runs until they are off). Closed: requested and empty (the carriers hold).</summary>
    public enum LiftServiceState : byte { Open = 0, Closing = 1, Closed = 2 }

    /// <summary>What a rider in line does now.</summary>
    public enum LineExit : byte { Stay = 0, Leave = 1 }

    /// <summary>What a day rider does at the top.</summary>
    public enum TopExit : byte { Lap = 0, Leave = 1 }

    /// <summary>What the intercept does with a walker near its lodge (SkiLiftDayRules.DoorStepOf). Wait: it walks on to the door, watched.
    /// Door, Arrived, Stalled: taken now, at the door, inside by vanilla's rule, or where it stands still. Left: off the list. Gone: in the
    /// lodge before it was taken. Refused: due, but the take's rules said no. Closed: still on the way when the intake ended.</summary>
    public enum DoorStep : byte { Wait = 0, Door = 1, Arrived = 2, Stalled = 3, Left = 4, Gone = 5, Refused = 6, Closed = 7, Count = 8 }

    public static class SkiLiftDayRules
    {
        /// <summary>Simulation frames per carrier-second (the mover's m/s clock).</summary>
        public const int FramesPerSecond = 60;

        /// <summary>Walking speed of a hidden walk (m/s, the vanilla pedestrian speed the SkiDay trip math uses).</summary>
        public const float WalkMps = 1.67f;

        /// <summary>Mean speed of a run down (m/s, estimate: a mixed-ability skier with stops) and the detour
        /// of a trail against the lift line.</summary>
        public const float SkiDownMps = 9f, RunDetour = 1.3f;

        /// <summary>Within this distance (m) of its lodge the arrival intercept sees a claimed walker and watches it to the door
        /// (DoorStepOf). A patroller is taken at this distance.</summary>
        public const float InterceptRadiusM = 60f;

        /// <summary>A watched walker this close (m) to a door point of its lodge is taken into custody: a walk of about 215 simulation
        /// frames, more than three door checks at sim speed 8 (8 render frames of 8 simulation frames each), so nobody slips past into the
        /// building between two checks.</summary>
        public const float DoorRadiusM = 6f;

        /// <summary>A watched walker that moved less than DoorMoveM in this many simulation frames (20 s of walking) stands: it is taken where
        /// it is. A walk around the building is no stall, though it comes no closer to the door in a straight line. A walker moves only
        /// along its path, and the path ends at the lodge (Arrived).</summary>
        public const uint DoorStallFrames = 1200;
        public const float DoorMoveM = 2f;

        /// <summary>The longest a walker is watched, moving or waiting (one game hour): then it is taken where it is.</summary>
        public const uint DoorWatchFrames = SkiCustodyRules.HoldWindowFrames;

        /// <summary>One check of a walker on its way to its lodge's door. <paramref name="mark"/> and <paramref name="markAt"/>: where
        /// it last was DoorMoveM farther on, and when (start with its place and now). A family is judged by its leader.</summary>
        public static DoorStep DoorStepOf(float toLodgeM, float toDoorM, bool arrived, float2 at, uint seenAt, uint now, ref float2 mark, ref uint markAt)
        {
            if (arrived)
                return DoorStep.Arrived;
            if (toDoorM <= DoorRadiusM)
                return DoorStep.Door;
            if (!(toLodgeM <= InterceptRadiusM))
                return DoorStep.Left;   // walked away again (the next intercept sees it when it comes back)
            if ((int)(now - seenAt) >= (int)DoorWatchFrames)
                return DoorStep.Stalled;
            if (math.distance(at, mark) >= DoorMoveM)
            {
                mark = at;
                markAt = now;
                return DoorStep.Wait;
            }
            return (int)(now - markAt) >= (int)DoorStallFrames ? DoorStep.Stalled : DoorStep.Wait;
        }

        /// <summary>The intercept pass's main-thread budget in one frame (ms). Past it the pass stops before its next take and goes on in the next frame
        /// from the same walker, in the same order (InterceptGoesOn).</summary>
        public const double InterceptBudgetMs = 3.0;

        /// <summary>The intercept goes on to its next step in this frame: always when nothing moved yet this frame (the pass moves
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
        /// Nobody boards after the deadline (MayBoard).</summary>
        public const uint LastRideGraceFrames = 10923;

        /// <summary>Line slots drawn. Riders behind them wait hidden (a long line costs no draw calls).</summary>
        public const int VisibleSlots = 96;

        /// <summary>The line pass's structural writes per frame. A closing (every day rider leaves at once, then
        /// is released at its lodge) would otherwise do all of them in one frame. Releases (ReleaseRider: about 10 structural changes,
        /// 0.11 ms each) at most LinePassReleases per pass; hide / show changes (Unspawned on / off) and the leave /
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

        /// <summary>Corral geometry: a lane holds LaneSlots riders side by side (SkiCustodyRules.SlotSpacingM apart), each lane LaneGapM
        /// behind the one ahead.</summary>
        public const float LaneGapM = 1.2f;
        public const int LaneSlots = 12;
        /// <summary>The odd lanes' sideways shift, m (half a slot): a lane's ski tips reach past the tails of the lane ahead (1.2 m
        /// apart, the skis 1.65 m long), so they stand between its riders, side by side, not on its skis.</summary>
        public const float LaneStaggerM = 0.4f;
        /// <summary>The nearest slot's middle this far outside the station building's widest side, m: a rider's widest part (the planted
        /// pole tips, 0.32 + the basket 0.045 off the middle; the shoulders about 0.25) plus a gap.</summary>
        public const float LineClearM = 0.6f;

        // The station buildings' plan, prefab-local (x across, z along the line; the line leaves the base toward -z): the widest |x| of
        // the shipped base terminal (its manifest bounds) and the haul rope's lane |x| (half the gauge). LiftBatch LD-7 reads the
        // manifests (assets/import/stations/...) and fails when these drift.
        /// <summary>Fixed grip: SkiLiftBaseStationU bounds x, the wide side 6.228 (the operator hut on the loading side), lanes +-1.80.</summary>
        public const float FixedGripHalfXM = 6.228f, FixedGripLaneXM = 1.80f;
        /// <summary>Detachable: SkiDQBaseStationG bounds_prefab x -7.50 .. 7.97 (the operator cab), lanes +-2.60.</summary>
        public const float DetachableHalfXM = 7.97f, DetachableLaneXM = 2.60f;
        /// <summary>Gondola: SkiGondolaBaseStationG bounds_prefab x -8.25 .. 8.25, lanes +-3.00.</summary>
        public const float GondolaHalfXM = 8.25f, GondolaLaneXM = 3.00f;
        /// <summary>T-bar: SkiTBarBaseA bounds_game x -5.70 .. 3.58 (the attendant's hut on the loading side), lanes +-1.50.</summary>
        public const float TBarHalfXM = 5.70f, TBarLaneXM = 1.50f;

        /// <summary>The corral's offset across the line from the load point, m: the first slot stands LineClearM outside the building's
        /// widest side, whichever side the loading lane is on (the load point stands on the up lane; the corral is on its outer side).
        /// An unknown lift type keeps 3 m.</summary>
        public static float LineSideM(string liftTypeId)
        {
            switch (liftTypeId)
            {
                case "fixedGrip": return LineSideM(FixedGripHalfXM, FixedGripLaneXM);
                case "detachable": return LineSideM(DetachableHalfXM, DetachableLaneXM);
                case "gondola": return LineSideM(GondolaHalfXM, GondolaLaneXM);
                case "tram": return TramLineSideM;
                case "tbar": return LineSideM(TBarHalfXM, TBarLaneXM);
                default: return 3f;
            }
        }

        // The tram base: its riders board inside the hall (the cabin docks at prefab z -5.5), so no corral fits beside a load point. The
        // line stands behind the hall instead, on the side away from the line, centered on the line axis: the shipped SkiTramBaseStation
        // A-D bounds reach z +12.00 (lot 6 x 3, z +-12) and the axis sits at prefab x +4.00 (SkiCatalog StationTramBase). Before this the
        // line anchor stood 4 m up the line and 4 m aside of the origin: inside the hall, and the boot walk to it crossed its own building.
        /// <summary>Tram base: the line axis (prefab x) and the hall's back face (prefab z), m.</summary>
        public const float TramAxisXM = 4.00f, TramBackZM = 12.00f;

        /// <summary>The tram line's head in the station's prefab frame: on the axis, LineClearM + 1 m behind the back face (the hall's
        /// steps and plinth).</summary>
        public static float3 TramCorralLocal => new float3(TramAxisXM, 0f, TramBackZM + LineClearM + 1f);

        /// <summary>The line for the ride down behind a tram's top hall: the same back face (the shipped SkiTramTopStation bounds, z -12.00 ..
        /// +11.60), the line axis at prefab x 0 (SkiCatalog StationTramTop).</summary>
        public static float3 TramTopCorralLocal => new float3(0f, 0f, TramBackZM + LineClearM + 1f);

        /// <summary>The tram corral's side offset: its lanes run across the axis, centered on it (CorralSlot's x = side + pos x step).</summary>
        public static float TramLineSideM => -(LaneSlots - 1) * SkiCustodyRules.SlotSpacingM * 0.5f;

        /// <summary>LineSideM from a building's widest |x| and the loading lane's |x|.</summary>
        public static float LineSideM(float buildingHalfXM, float laneXM) => buildingHalfXM - laneXM + LineClearM;

        // ---- the load point (ChairPinSystem.TryLoadPoint, the line anchor's pose) ----

        /// <summary>A loop point counts as the load point only on the straight up lane: its travel within about 14 deg of base-to-top. With
        /// any point traveling toward the top, on the fixed grip (its bullwheel 0.2 m behind the station's origin, 1.8 m radius) a sample
        /// on the back of the bullwheel can win: the line faces across the station and stands behind the counterweight.</summary>
        public const float LoadAlignCos = 0.97f;
        /// <summary>The fine passes around the best sample: this many steps each way over one step of the pass before (two passes: a
        /// 14 m coarse step of a 1.8 km lift ends at about 1.4 cm).</summary>
        public const int LoadRefineSteps = 32;

        /// <summary>A loop sampler: the position and the travel tangent at loop distance s in [0, length).</summary>
        public delegate void LoopSampler(double s, out float3 position, out float3 tangent);

        /// <summary>Whether a loop point with travel <paramref name="tangentXZ"/> is on the up lane (LoadAlignCos) for the base-to-top
        /// direction <paramref name="upXZ"/> (unit).</summary>
        public static bool LoadCandidate(float2 tangentXZ, float2 upXZ) => math.dot(math.normalizesafe(tangentXZ), upXZ) >= LoadAlignCos;

        /// <summary>The load point's loop distance: the up-lane point (LoadCandidate) nearest the base station in plan, from
        /// <paramref name="samples"/> even samples and a fine pass of LoadRefineSteps each way around the best one (the coarse step of a
        /// 1 km lift is about 8 m). False with no up-lane sample.</summary>
        public static bool FindLoadPoint(double loopLength, int samples, float2 baseXZ, float2 upXZ, LoopSampler sample, out double sAt)
        {
            sAt = 0.0;
            if (!(loopLength > 0.0) || samples < 1 || sample == null)
                return false;
            double step = loopLength / samples, best = double.MaxValue, bestS = 0.0;
            for (int i = 0; i < samples; i++)
                TryLoad(sample, i * step, baseXZ, upXZ, ref best, ref bestS);
            if (best == double.MaxValue)
                return false;
            for (int pass = 0; pass < 2; pass++)
            {
                double center = bestS;
                for (int j = -LoadRefineSteps; j <= LoadRefineSteps; j++)
                {
                    double s = center + step * j / LoadRefineSteps;
                    s -= math.floor(s / loopLength) * loopLength;   // wrap into [0, length)
                    TryLoad(sample, s, baseXZ, upXZ, ref best, ref bestS);
                }
                step /= LoadRefineSteps;
            }
            sAt = bestS;
            return true;
        }

        private static void TryLoad(LoopSampler sample, double s, float2 baseXZ, float2 upXZ, ref double best, ref double bestS)
        {
            sample(s, out float3 p, out float3 t);
            if (!LoadCandidate(t.xz, upXZ))
                return;
            double d = math.distancesq(p.xz, baseXZ);
            if (d < best)
            {
                best = d;
                bestS = s;
            }
        }

        /// <summary>Whether the line anchor moves to a new pose: more than 0.25 m or about 3 deg off (a rebuilt or new loop, an anchor
        /// made before its loop was known, a save's anchor from an older load point).</summary>
        public static bool AnchorMoves(float3 at, quaternion rot, float3 want, quaternion wantRot) =>
            math.distancesq(at, want) > 0.0625f || math.abs(math.dot(rot.value, wantRot.value)) < 0.9997f;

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

        /// <summary>Whether a day rider boarding now gets off within its deadline + LastRideGraceFrames (a long lift, e.g. 1,284 m of
        /// fixed grip one way at a 2.8-hour ride, would
        /// otherwise carry riders well past the 22:00 closing). The deadline is never past the day's closing (DayDeadline), so no
        /// carrier holds a day rider past closing + grace.</summary>
        public static bool RideEndsInTime(uint now, uint deadline, uint rideFrames) =>
            (int)(now + rideFrames - (deadline + LastRideGraceFrames)) <= 0;

        /// <summary>The day rider's boarding gate (LD-11): never after its deadline (which is never past the
        /// lift's closing, DayDeadline), and only when the ride ends by the deadline + LastRideGraceFrames (RideEndsInTime). The grace is
        /// for the ride, not for the boarding: the hub's "Last ride" must never read after the closing.</summary>
        public static bool MayBoard(uint now, uint deadline, uint rideFrames) =>
            (int)(now - deadline) <= 0 && RideEndsInTime(now, deadline, rideFrames);

        /// <summary>A rider who boarded fewer frames ago than this (or than half its ride) never gets off at the base: it is on its
        /// way up (a carrier boards anywhere within StationRadiusM of the base, also one still coming down).</summary>
        public const uint BaseWindowFrames = 2048;

        /// <summary>Whether a rider gets off a carrier that is coming down into the base. Without this, a rider seated on the down
        /// side (the even-spacing restart at a load moves the chairs) would ride down past the base and all the way up again: up to a
        /// loop plus a ride. Every rider gets off at the next station. A rider who boarded within max(BaseWindowFrames, half a
        /// ride) is on its way up and stays on; one with no boarding frame (0: adopted at a load) gets off.</summary>
        public static bool OffAtBase(bool comingDown, uint boardedAt, uint now, uint rideFrames) =>
            comingDown && (boardedAt == 0u || (int)(now - boardedAt) > (int)math.max(BaseWindowFrames, rideFrames / 2u));

        /// <summary>A closed tram (the player's Close, a debris or storm close, its ski area closed) unloads a cabin still docked at its
        /// base: the riders get off there as at an arrival, instead of a full trip up a closed lift. A cabin on its way finishes the
        /// trip (not docked); a docked cabin of an open tram keeps its riders.</summary>
        public static bool OffAtBaseOnClose(bool closed, bool dockedAtBase, int riders) => closed && dockedAtBase && riders > 0;

        /// <summary>The longest a day skier's hidden way home (the run down and the walk to its lodge) lasts past the later of its
        /// deadline and the moment it starts home. Half a game hour.</summary>
        public const uint AfterCloseHomeFrames = 5461;

        /// <summary>The frame a day skier who starts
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

        /// <summary>The hub's "Last ride": the last minute of the day a day rider may board a
        /// lift whose ride takes <paramref name="rideFrames"/>: MayBoard with the deadline at the closing (<paramref name="closeHour"/>,
        /// SkiDayRules.CloseHourOf). The closing itself at the latest; earlier on a lift whose ride would end past closing +
        /// LastRideGraceFrames. Minutes after midnight, floored (the first frame of that minute boards); never before midnight.</summary>
        public static int LastRideMinute(double closeHour, uint rideFrames)
        {
            double close = closeHour * 60.0;
            double minutes = math.min(close, close + ((double)LastRideGraceFrames - rideFrames) * 1440.0 / FramesPerDay);
            return minutes <= 0.0 ? 0 : (int)math.floor(minutes);
        }

        /// <summary>Minutes a posted lift time steps by (a quarter hour, as a resort posts its last chair).</summary>
        public const int PostedStepMinutes = 15;

        /// <summary>The lift's time as the hub posts it ("Closes 16:15", "Last ride 16:15"): LastRideMinute floored to the quarter
        /// hour, so a long lift reads 16:15, not 16:23. Never later than the exact minute, so a rider who reads it always boards; boarding
        /// itself still runs to the exact minute (MayBoard). Negative stays as is (no time).</summary>
        public static int PostedMinute(int lastRideMinute) =>
            lastRideMinute < 0 ? lastRideMinute : lastRideMinute - lastRideMinute % PostedStepMinutes;

        /// <summary>Wrap-safe "a is at or after b" for frame stamps less than half the uint range apart.</summary>
        public static bool AtOrAfter(uint a, uint b) => (int)(a - b) >= 0;

        /// <summary>A skier taken in at its lodge stands in the line no earlier than
        /// this hour, half an hour before the first chair (= LiftHoursRules.SpinUpHour, when the carriers start; LiftBatch pins the pair).
        /// The claims still start at SkiDayRules.ClaimStartHour: an early guest waits inside the lodge (hidden, its boot walk planned to
        /// end at the intake), never in a line.</summary>
        public const double IntakeStartHour = SkiDayRules.LiftsOpenHour - 0.5;

        /// <summary>The frame a rider taken in at <paramref name="now"/> (game hour <paramref name="hourNow"/>) stands in its line: the end
        /// of its walk (<paramref name="walkFrames"/>), never before today's IntakeStartHour. From the intake on (and for NaN) the walk's end.</summary>
        public static uint IntakeReadyAt(uint now, uint walkFrames, double hourNow)
        {
            uint ready = now + walkFrames;
            if (!(hourNow < IntakeStartHour) || !(hourNow >= 0.0))
                return ready;
            uint open = now + (uint)math.ceil((IntakeStartHour - hourNow) * (FramesPerDay / 24.0));
            return AtOrAfter(ready, open) ? ready : open;
        }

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

        /// <summary>A day rider's deadline: its Leisure's m_LastPossibleFrame, never past the latest lift
        /// closing of the day (<paramref name="closingFrame"/>, 22:00: SkiDayRules.TryClosingFrame with a night run open). A claim already
        /// caps its Leisure at its area's closing (SkiDayRules.ClaimDeadline); a Leisure from elsewhere (an adopted rider, a visit vanilla
        /// started) did not, and kept custody filling past closing. Outside the claim hours (<paramref name="inHours"/> false: the day is
        /// over) the deadline is now: the rider leaves on the next line pass.</summary>
        public static uint DayDeadline(uint leisureDeadline, bool inHours, uint closingFrame, uint now) =>
            !inHours ? now : AtOrAfter(leisureDeadline, closingFrame) ? closingFrame : leisureDeadline;

        /// <summary>The deadline a day rider boards by at a lift: its own, never past the lift's closing (<paramref name="closing"/>: sunset,
        /// 22:00 with the area's night run). A guest's own deadline can be later: a visit no claim capped, or a night run that closed after
        /// the guest came. With it MayBoard keeps the hub's "Last ride" for every guest.</summary>
        public static uint LiftDeadline(uint deadline, uint closing) => AtOrAfter(deadline, closing) ? closing : deadline;

        /// <summary>A rider in line: stays until boarded while it may still board (up to its deadline); after the deadline it leaves
        /// (the last boarding is never after closing).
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

        /// <summary>A day rider at the top, before any ski carrier: the lap bookkeeping first. Only the day deadline (a run
        /// down that ends past it) or the rider's lodge gone send it home: Leave (DayAtTop's way home, never a carrier). A closing or Closed
        /// lift does not: with day left it is a Lap, a ski carrier when SkiCarrierSystem takes the rider, else the hidden run down, after which the line
        /// pass reroutes it to another open lift (SkiCustodyRules.Decide Line x CloseLift = Reroute). Both count as a lap.</summary>
        public static TopExit DayTop(uint now, uint deadline, uint runDownFrames, bool lodgeStands) =>
            !lodgeStands ? TopExit.Leave : AtTop(now, deadline, runDownFrames);

        /// <summary>At a ski run's end, with a known lift at the bottom: a day rider takes its line while its lodge stands,
        /// even when that lift takes no riders now (the line rules then reroute it from a closed lift, hold it for power, or send it home
        /// at the deadline); with its lodge gone it takes no line. Any other skier takes the line only when the lift takes riders. No line:
        /// released at the bottom station (the release ladder: its walk lanes, else the nearest).</summary>
        public static bool CarrierLapAtBottom(bool liftKnown, bool liftAccepts, bool dayRider, bool lodgeStands) =>
            liftKnown && (dayRider ? lodgeStands : liftAccepts);

        /// <summary>Whether a held skier counts as ON SITE at its lodge in the ski-day books (SkiRiderSystem.CopyDayCustody, read by
        /// SkiDaySystem's ResolveJob and SkiGuestCounterSystem). A day rider in the custody table (line, chair,
        /// hidden lap) counts while it has a citizen and a lodge. A day rider on a ski carrier (the ski-down IS the lap) counts
        /// too, while its creature lives and its lodge stands; otherwise its claim would resolve to Left and "room on the hill" would
        /// free while it still lapped. Custody that never breaks is also the one-ticket rule: the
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

        // ================================================================ the load gate: riders are seen in line before they ride

        /// <summary>A line rider stands this long in its corral slot, seen, before it may move up to the load gate (frames: 5 s at sim
        /// speed 1). Without it a ready rider boards at the next board pass (8 render frames), mostly before any line pass drew
        /// it: riders appear on the chairs and the bases look empty while 50-80 ride.</summary>
        public const uint LineStandFrames = 300;
        /// <summary>The shuffle from the corral to the load gate, m/s (skiers skate forward in a lift line).</summary>
        public const float ShuffleMps = 0.9f;
        /// <summary>The load gate in the load point's frame: the riders of the next carrier stand side by side GatePitchM apart, GateAheadM
        /// past the load line (the carrier comes from behind them).</summary>
        public const float GateAheadM = 0.3f, GatePitchM = 0.6f;
        /// <summary>The gate has two rows: the next carrier's riders at the load line, the one after them GateRowM behind; when the front
        /// row boards, the back row steps up (GateStepUp). With one row the line's skate (about 6 s) would miss every other chair.</summary>
        public const float GateRowM = 0.9f;
        public const int GateRows = 2, GateMaxPlaces = 16;

        /// <summary>The gate's places for a carrier of <paramref name="seats"/>: GateRows rows, at most GateMaxPlaces (0 for none).</summary>
        public static int GatePlaces(int seats) => seats <= 0 ? 0 : math.min(seats * GateRows, GateMaxPlaces);

        /// <summary>The front place a back-row rider at <paramref name="place"/> steps up to, -1 when it is in the front row.</summary>
        public static int GateStepUp(int place, int seats) => seats > 0 && place >= seats ? place - seats : -1;

        /// <summary>Gate places abreast: a carrier of more than 4 (a gondola cabin) lines up in two rows at its door, never 8 abreast.</summary>
        public static int GateCols(int seats) => seats > 4 && seats % 2 == 0 ? seats / 2 : math.max(1, seats);
        /// <summary>A carrier boards at the load point: within LoadLateralM of it across the travel and LoadBackM behind to LoadAheadM past it
        /// along the travel (7 m: a gondola at sim speed 8 moves under 6 m between board passes, so none passes unseen).</summary>
        public const float LoadLateralM = 1.5f, LoadBackM = 1.0f, LoadAheadM = 6.0f;
        /// <summary>A ready line rider that never reached the gate in this long boards anyway (the old rule; a stuck layout must never stop
        /// a lift). Counted and logged.</summary>
        public const uint LineFallbackFrames = 7200;

        /// <summary>Whether a line rider laid out (shown in a corral slot) at <paramref name="laidOutAt"/> (0 = not laid out) may move up to the
        /// load gate now: it stood LineStandFrames and its place in line (<paramref name="rank"/>, 0 = the head, among those not at the gate
        /// yet) fits the gate's free places (<paramref name="gateFree"/>).</summary>
        public static bool ToGate(uint laidOutAt, uint now, int rank, int gateFree) =>
            laidOutAt != 0u && AtOrAfter(now, laidOutAt + LineStandFrames) && rank >= 0 && rank < gateFree;

        /// <summary>Whether a line rider may board a carrier at the load point: it stands at the gate (its shuffle ended at
        /// <paramref name="gateAt"/>, 0 = not at the gate), or it waited LineFallbackFrames since it was ready.</summary>
        public static bool MayBoardFromLine(uint gateAt, uint readyAt, uint now) =>
            (gateAt != 0u && AtOrAfter(now, gateAt)) || AtOrAfter(now, readyAt + LineFallbackFrames);

        /// <summary>The shuffle's frames over <paramref name="distanceM"/> at ShuffleMps (at least one frame).</summary>
        public static uint ShuffleFrames(float distanceM) => (uint)math.max(1f, math.ceil(math.max(0f, distanceM) / ShuffleMps * FramesPerSecond));

        /// <summary>Gate place <paramref name="place"/> for a carrier of <paramref name="seats"/> in the load point's frame (x across, z along
        /// the travel): GateCols abreast centered on the lane GatePitchM apart, rows GateRowM apart from GateAheadM past the load line back.
        /// The next carrier's group takes the first seats places, the group after it the rest (GateStepUp: the same column, one group
        /// back).</summary>
        public static float2 GateSpot(int place, int seats)
        {
            int n = math.max(1, seats), cols = GateCols(n);
            int p = math.clamp(place, 0, GatePlaces(n) - 1);
            int col = p % cols, row = p / cols;
            return new float2((col - (cols - 1) * 0.5f) * GatePitchM, GateAheadM - row * GateRowM);
        }

        /// <summary>Whether a carrier at <paramref name="local"/> (its position in the load point's frame, xz) is at the load point.</summary>
        public static bool AtLoadPoint(float2 local) =>
            math.abs(local.x) <= LoadLateralM && local.y >= -LoadBackM && local.y <= LoadAheadM;

        /// <summary>Slot <paramref name="slot"/> of the line in the load point's frame (+z = the carriers' travel at the load point, uphill;
        /// +x = the loading lane's outer side, away from the down lane): a serpentine corral of lanes LaneSlots long, the first lane abreast
        /// of the load point and <paramref name="sideM"/> (LineSideM) out, so no rider stands in the terminal, under its bullwheel or in
        /// a carrier's path; each lane LaneGapM farther back, the odd lanes LaneStaggerM farther out. Slot 0 (the head, next to board) is
        /// the first lane's nearest spot. Every rider faces the lift (+z, <paramref name="facing"/>): a rider facing along a lane would
        /// stand on the skis of the one ahead.</summary>
        public static float2 CorralSlot(int slot, float sideM, out float2 facing)
        {
            float step = SkiCustodyRules.SlotSpacingM;
            if (slot < 0)
                slot = 0;
            facing = new float2(0f, 1f);
            int lane = slot / LaneSlots, pos = slot % LaneSlots;
            float z = -lane * LaneGapM;
            bool outward = (lane & 1) == 0;   // even lanes run from the head outward (+x), odd lanes back
            float x = sideM + (outward ? pos * step : (LaneSlots - 1 - pos) * step + LaneStaggerM);
            return new float2(x, z);
        }
    }
}
