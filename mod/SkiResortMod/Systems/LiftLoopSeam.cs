// The two loops of a mid station and the seam between them: where it is, when the cabins run through, and which cabins cross.
// No entity is read here: ChairPinSystem.Seam.cs brings the stations, the holds and the clock (tests/MoverBench SeamBench runs the same code).
// At an angle (MidBend) the seam is the plane in the middle of the turn, and each loop runs half of the curve between the two fronts.
// Every change of a speed, an offset or a turn keeps the cabins where they are, or happens while no cabin is where it would show.

using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class LiftLoopSeam
    {
        public const float MaxOffsetM = 1f;   // the two up lanes (and the two down lanes) may lie this far apart across the line

        public LiftLoopCache.Loop Lower, Upper;
        public LiftLoopCache.SeamTurn LowerTurn, UpperTurn;
        public float3 Up, Down, Axis;      // the seam on the way up and on the way down, and the way up
        public SeamState State;
        public bool Part;                  // one of the two is about to stop alone
        public bool Changed;               // a speed, an offset or a turn is new: the mover, the wheels and the sounds read the loops again

        private byte m_Wants;              // this poll: 1 = the lower lift has to stand, 2 = the upper one
        private bool m_Stood, m_Together, m_Resume;   // both stood before this poll; both stop, or both start, at the next one
        private bool m_OrderDirty = true;
        private int[] m_LowerOrder, m_UpperOrder;   // rank along the loop -> index in Loop.m_Chairs
        private int m_LastRank, m_LastChair = -1;   // the lower cabin that crossed last

        public double LowerPitch => Lower.m_Length / Lower.m_Chairs.Count;
        public double UpperPitch => Upper.m_Length / Upper.m_Chairs.Count;

        /// <summary>The seam between the lower lift's top station and the upper lift's base station, <paramref name="topFrontM"/> and
        /// <paramref name="baseFrontM"/> from their origins to their fronts. Gives both loops their turn there and the same seconds between cabins. Null
        /// with the reason, and nothing changed, when that does not work.</summary>
        public static LiftLoopSeam Make(LiftLoopCache.Loop lower, LiftLoopCache.Loop upper, float3 top, float topFrontM, float3 bas, float baseFrontM, out string why) =>
            Make(lower, upper, top, topFrontM, bas, baseFrontM, MidBend.Straight, default, default, out why);

        /// <summary>The same for a pair at an angle. <paramref name="topWay"/>, <paramref name="baseWay"/>: the way up at the two stations, level.</summary>
        public static LiftLoopSeam Make(LiftLoopCache.Loop lower, LiftLoopCache.Loop upper, float3 top, float topFrontM, float3 bas, float baseFrontM,
                                        MidBend bend, float3 topWay, float3 baseWay, out string why)
        {
            why = null;
            if (lower.m_Seam != null || upper.m_Seam != null)
                why = "a lift with two mid stations runs through one of them";
            else if (lower.m_Chairs.Count < 2 || upper.m_Chairs.Count < 2)
                why = "no cabins";
            if (why != null)
                return null;
            if (!LiftLoopCache.TryArc(lower, true, out _, out float3 lowerIn, out float3 lowerOut) ||
                !LiftLoopCache.TryArc(upper, false, out _, out float3 upperIn, out float3 upperOut))
            {
                why = "no turn found";
                return null;
            }
            LiftLoopSeam seam;
            if (bend != MidBend.Straight)
            {
                seam = Bent(lower, upper, top + topWay * topFrontM, topWay, bas - baseWay * baseFrontM, baseWay, lowerIn, lowerOut, upperIn, upperOut, out why);
                return seam == null ? null : Fit(seam, ref why);
            }
            float3 axis = bas - top;
            axis.y = 0f;
            axis = math.normalizesafe(axis, new float3(0f, 0f, 1f));
            float3 plane = 0.5f * (top + axis * topFrontM + bas - axis * baseFrontM);   // midway between the two fronts
            plane.y = 0.5f * (lowerIn.y + upperIn.y);
            float3 OnPlane(float3 p)
            {
                p += axis * math.dot(plane - p, axis);
                p.y = plane.y;
                return p;
            }
            float3 up1 = OnPlane(lowerIn), up2 = OnPlane(upperOut), down1 = OnPlane(upperIn), down2 = OnPlane(lowerOut);
            if (math.distance(up1, up2) > MaxOffsetM || math.distance(down1, down2) > MaxOffsetM)
            {
                why = FormattableString.Invariant($"the lanes do not meet ({math.distance(up1, up2):F2} m up, {math.distance(down1, down2):F2} m down)");
                return null;
            }
            seam = new LiftLoopSeam { Lower = lower, Upper = upper, Up = 0.5f * (up1 + up2), Down = 0.5f * (down1 + down2), Axis = axis };
            seam.LowerTurn = LiftLoopCache.MakeSeamTurn(lower, true, seam.Up, seam.Down);
            seam.UpperTurn = LiftLoopCache.MakeSeamTurn(upper, false, seam.Down, seam.Up);
            return Fit(seam, ref why);
        }

        /// <summary>The curves of a pair at an angle. <paramref name="a"/>, <paramref name="b"/> = the middle of the two fronts,
        /// <paramref name="wayA"/>, <paramref name="wayB"/> = the way up there. Each lane turns evenly from one front to the other.</summary>
        private static LiftLoopSeam Bent(LiftLoopCache.Loop lower, LiftLoopCache.Loop upper, float3 a, float3 wayA, float3 b, float3 wayB,
                                         float3 lowerIn, float3 lowerOut, float3 upperIn, float3 upperOut, out string why)
        {
            why = null;
            float y = 0.5f * (lowerIn.y + upperIn.y), angle = math.acos(math.clamp(math.dot(wayA, wayB), -1f, 1f));
            float3 mid = math.normalizesafe(wayA + wayB), outside = math.normalizesafe(wayA - wayB);
            float3 OnFront(float3 p, float3 front, float3 way)
            {
                p += way * math.dot(front - p, way);
                p.y = y;
                return p;
            }
            float3 upA = OnFront(lowerIn, a, wayA), upB = OnFront(upperOut, b, wayB), downA = OnFront(lowerOut, a, wayA), downB = OnFront(upperIn, b, wayB);
            float3 Mid(float3 p, float3 q) => 0.5f * (p + q) + outside * (0.5f * math.distance(p, q) * math.tan(0.25f * angle));
            float upOff = math.abs(math.dot(upB - upA, outside)), downOff = math.abs(math.dot(downB - downA, outside));
            if (!(angle > 0.1f && angle < 1f) || !(upOff <= MaxOffsetM && downOff <= MaxOffsetM) || math.dot(upB - upA, mid) < 0.5f || math.dot(downB - downA, mid) < 0.5f)
            {
                why = FormattableString.Invariant($"the lanes do not meet at an angle of {math.degrees(angle):F0} degrees ({upOff:F2} m up, {downOff:F2} m down)");
                return null;
            }
            var seam = new LiftLoopSeam { Lower = lower, Upper = upper, Up = Mid(upA, upB), Down = Mid(downA, downB), Axis = mid };
            // An eighth of the angle: half of the turn as one curve
            float handle = 4f / 3f * math.tan(0.125f * angle) / (2f * math.sin(0.5f * angle));
            Bezier4x3 Half(float3 p, float3 wayP, float3 q, float3 wayQ, float chord) => new Bezier4x3(p, p + wayP * (handle * chord), q - wayQ * (handle * chord), q);
            float up = math.distance(upA, upB), down = math.distance(downA, downB);
            seam.LowerTurn = LiftLoopCache.MakeSeamTurn(lower, true, Half(upA, wayA, seam.Up, mid, up), Half(seam.Down, -mid, downA, -wayA, down));
            seam.UpperTurn = LiftLoopCache.MakeSeamTurn(upper, false, Half(downB, -wayB, seam.Down, -mid, down), Half(seam.Up, mid, upB, wayB, up));
            return seam;
        }

        /// <summary>Gives both loops their turn and the same seconds between cabins, or says why not.</summary>
        private static LiftLoopSeam Fit(LiftLoopSeam seam, ref string why)
        {
            LiftLoopCache.Loop lower = seam.Lower, upper = seam.Upper;
            if (seam.LowerTurn == null || seam.UpperTurn == null)
            {
                why = "the seam is too far behind a wheel";
                return null;
            }
            double lowerPitch = seam.LowerTurn.Length / lower.m_Chairs.Count, upperPitch = seam.UpperTurn.Length / upper.m_Chairs.Count;
            if (lowerPitch <= seam.LowerTurn.ArcM + 1.0 || upperPitch <= seam.UpperTurn.ArcM + 1.0)
            {
                why = "the cabins are too close together";
                return null;
            }
            if (!MidSeamRules.Speeds(lower.m_NominalMps, lowerPitch, upperPitch, out double lowerMps, out double upperMps))
            {
                why = FormattableString.Invariant($"the cabins are {lowerPitch:F1} m apart on one gondola and {upperPitch:F1} m on the other");
                return null;
            }
            LiftLoopCache.SetTurn(lower, seam.LowerTurn, false);
            LiftLoopCache.SetTurn(upper, seam.UpperTurn, false);
            lower.m_SpeedMps = lower.m_NominalMps = lowerMps;
            upper.m_SpeedMps = upper.m_NominalMps = upperMps;
            return seam;
        }

        /// <summary>The offset that keeps a cabin where it was, on the loop as it is now. Its loop may have got or lost a mid station, and with it
        /// another speed and another turn. <paramref name="clock"/>: the time it stands at, <paramref name="nextClock"/>: the time the new offset
        /// counts from. The same loop at the same clock: the same offset, bit for bit.</summary>
        public static double Carried(double offset, LiftLoopCache.Loop old, LiftLoopCache.Loop loop, double clock, double nextClock)
        {
            if (old.m_SpeedMps == loop.m_SpeedMps && clock == nextClock && math.abs(old.m_Length - loop.m_Length) <= 1e-3)
                return offset;
            double place = MidSeamRules.Wrap(offset + old.m_SpeedMps * clock, old.m_Length);
            place = LiftLoopCache.FromPlain(loop.m_Seam, LiftLoopCache.ToPlain(old.m_Seam, place));
            return MidSeamRules.Wrap(place - loop.m_SpeedMps * nextClock, loop.m_Length);
        }

        /// <summary>A cabin's place along its loop at this clock.</summary>
        public static double PlaceOf(LiftLoopCache.Loop loop, int chair, double clock) =>
            MidSeamRules.Wrap(loop.m_Offsets[chair] + loop.m_SpeedMps * clock, loop.m_Length);

        /// <summary>How far the upper loop must gain until both are in step, m. A lift that stands has the clock of its stop.</summary>
        public double BehindM(double lowerClock, double upperClock) =>
            UpperPitch * MidSeamRules.Behind(PlaceOf(Lower, 0, lowerClock), LowerTurn.SeamS, LowerPitch, PlaceOf(Upper, 0, upperClock), UpperTurn.SeamS, UpperPitch);

        /// <summary>The pair starts in step, with the cabins running through: at a load, where nobody saw them before.</summary>
        public void Start(double lowerClock, double upperClock)
        {
            Gain(BehindM(lowerClock, upperClock));
            Turn(true);
            Crossings(lowerClock, upperClock, new List<(int, int)>());   // none yet: from here on they count, the next pass's too
        }

        /// <summary>The seam of the last build, whose loops kept every cabin where it was.</summary>
        public void Continue(LiftLoopSeam old)
        {
            if (old.State != SeamState.Open && old.State != SeamState.InStep)
                return;
            State = old.State;
            Part = old.Part;
            m_Together = old.m_Together;
            m_Resume = old.m_Resume;
            if (State != SeamState.Open)
                return;
            LiftLoopCache.SetTurn(Lower, LowerTurn, true);
            LiftLoopCache.SetTurn(Upper, UpperTurn, true);
            m_LastChair = old.m_LastChair >= 0 ? Lower.m_Chairs.IndexOf(old.Lower.m_Chairs[old.m_LastChair]) : -1;   // the build may list the cabins in another order
        }

        /// <summary>One pass, <paramref name="dt"/> s after the last. The clocks: a lift that stands has the clock of its stop. True: the cabins
        /// turn from now on, or run through from now on.</summary>
        public bool Step(double dt, bool lowerHeld, bool upperHeld, double lowerClock, double upperClock)
        {
            if (dt <= 0.0 && lowerHeld == upperHeld)
                return false;   // paused
            double behind = BehindM(lowerClock, upperClock);
            bool clear = MidSeamRules.Clear(PlaceOf(Lower, 0, lowerClock), LowerPitch, LowerTurn.ArcS, LowerTurn.ArcM) &&
                         MidSeamRules.Clear(PlaceOf(Upper, 0, upperClock), UpperPitch, UpperTurn.ArcS, UpperTurn.ArcM);
            SeamState next = MidSeamRules.Next(State, lowerHeld, upperHeld, Part, behind, MidSeamRules.SyncShare * Upper.m_NominalMps * math.max(0.0, dt) + 0.02,
                                               MidSeamRules.LooseShare * UpperPitch, clear);
            if (next == State && next != SeamState.Syncing)
                return false;
            SeamState was = State;
            State = next;
            if (next == SeamState.Syncing)
            {
                SetSpeed(Upper, Upper.m_NominalMps * (1.0 + (behind > 0.0 ? MidSeamRules.SyncShare : -MidSeamRules.SyncShare)), upperClock);
                return false;
            }
            SetSpeed(Upper, Upper.m_NominalMps, upperClock);
            if (was == SeamState.Syncing && next == SeamState.InStep)
                Gain(behind);
            if (next != SeamState.Open && was != SeamState.Open)
                return false;
            Turn(next == SeamState.Open);
            State = next;
            return true;
        }

        /// <summary>A station is gone: the cabins turn at once. True: they ran through until now.</summary>
        public bool Stop(double upperClock)
        {
            bool open = State == SeamState.Open;
            if (open)
                Turn(false);
            State = SeamState.Turning;
            SetSpeed(Upper, Upper.m_NominalMps, upperClock);
            return open;
        }

        private void Turn(bool open)
        {
            LiftLoopCache.SetTurn(Lower, LowerTurn, open);
            LiftLoopCache.SetTurn(Upper, UpperTurn, open);
            State = open ? SeamState.Open : SeamState.Turning;
            m_LastChair = -1;
            m_OrderDirty = Changed = true;
            Part = m_Together = m_Resume = false;
        }

        /// <summary>Another speed from this clock on, with every cabin where it is.</summary>
        private void SetSpeed(LiftLoopCache.Loop loop, double mps, double clock)
        {
            if (loop.m_SpeedMps == mps)
                return;
            for (int i = 0; i < loop.m_Offsets.Count; i++)
                loop.m_Offsets[i] = MidSeamRules.Wrap(loop.m_Offsets[i] + (loop.m_SpeedMps - mps) * clock, loop.m_Length);
            loop.m_SpeedMps = mps;
            m_OrderDirty = Changed = true;
        }

        private void Gain(double byM)
        {
            for (int i = 0; i < Upper.m_Offsets.Count; i++)
                Upper.m_Offsets[i] = MidSeamRules.Wrap(Upper.m_Offsets[i] + byM, Upper.m_Length);
            m_OrderDirty = Changed = true;
        }

        // While the cabins run through, both lifts stop in one frame and start in one frame, so a poll decides for the next one. One that has to
        // stand alone runs on until no cabin is between the stations: then the seam closes (Part) and it stops. That takes a few seconds.
        // The other way round, one that may start alone starts with the other one, and the seam closes the same way.

        public void BeforePoll(bool lowerHeld, bool upperHeld)
        {
            m_Wants = 0;
            m_Stood = lowerHeld && upperHeld;
        }

        /// <summary>Whether this lift stands from now on. <paramref name="hold"/>: it has to (no power, closed).</summary>
        public bool Stops(bool lower, bool hold)
        {
            if (State != SeamState.Open)
                return hold;
            if (hold)
                m_Wants |= (byte)(lower ? 1 : 2);
            return m_Stood ? !m_Resume : hold && m_Together;
        }

        /// <summary>True: poll again in the next frame.</summary>
        public bool AfterPoll(bool lowerHeld, bool upperHeld)
        {
            bool open = State == SeamState.Open, runs = open && !lowerHeld && !upperHeld;
            m_Together = runs && m_Wants == 3;
            m_Resume = open && lowerHeld && upperHeld && m_Wants != 3;
            Part = runs && (m_Wants == 1 || m_Wants == 2);
            m_OrderDirty = true;   // a lift that started again has new offsets
            return m_Together || m_Resume;
        }

        private static int[] OrderOf(LiftLoopCache.Loop loop)
        {
            var order = new int[loop.m_Offsets.Count];
            var at = new double[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
                at[i] = loop.m_Offsets[i];
            }
            Array.Sort(at, order);
            return order;
        }

        private static int LastPast(LiftLoopCache.Loop loop, int[] order, double seamS, double timeS, double earlyM) =>
            MidSeamRules.LastPast(loop.m_Offsets[order[0]] + loop.m_SpeedMps * timeS, loop.m_Length / order.Length, seamS, order.Length, earlyM);

        /// <summary>The cabins that crossed the seam since the last pass, oldest first: one of the lower loop with the one of the upper loop that takes its
        /// place, as places in the loops' lists. Asked once in every pass while the seam is open, and in the pass in which both lifts stop too: their
        /// cabins still moved in it. The clocks as in Step.</summary>
        public void Crossings(double lowerClock, double upperClock, List<(int Lower, int Upper)> into)
        {
            into.Clear();
            if (m_OrderDirty)
            {
                m_OrderDirty = false;
                m_LowerOrder = OrderOf(Lower);
                m_UpperOrder = OrderOf(Upper);
                m_LastRank = m_LastChair >= 0 ? Array.IndexOf(m_LowerOrder, m_LastChair) : -1;
            }
            int n = m_LowerOrder.Length, now = LastPast(Lower, m_LowerOrder, LowerTurn.SeamS, lowerClock, 0.0);
            int passed = m_LastRank < 0 ? 0 : MidSeamRules.Passed(m_LastRank, now, n);
            if (m_LastRank >= 0 && passed == 0)
                return;
            // The lower cabin crossed in this frame. The upper one did too, but for the rounding of a clock of days
            int upperNow = LastPast(Upper, m_UpperOrder, UpperTurn.SeamS, upperClock, 0.05);
            for (int k = passed - 1; k >= 0; k--)
                into.Add((m_LowerOrder[(now + k) % n], m_UpperOrder[(upperNow + k) % m_UpperOrder.Length]));
            m_LastRank = now;
            m_LastChair = m_LowerOrder[now];
        }

        /// <summary>The way to the seam that a cabin still has, m. Behind it: below 0.</summary>
        public double AheadM(bool lower, int chair, double clock) =>
            (lower ? LowerTurn : UpperTurn).SeamS - PlaceOf(lower ? Lower : Upper, chair, clock);

        /// <summary>The way since the seam, m: once around the loop at most.</summary>
        public double SinceM(bool lower, int chair, double clock)
        {
            LiftLoopCache.Loop loop = lower ? Lower : Upper;
            return MidSeamRules.Wrap(PlaceOf(loop, chair, clock) - (lower ? LowerTurn : UpperTurn).SeamS, loop.m_Length);
        }

        /// <summary>The cabins' places along the whole gondola, the lower loop's and then the upper one's: up the lower line, up and down the upper
        /// one, down the lower one.</summary>
        public void JoinedPlaces(double lowerClock, double upperClock, List<double> into)
        {
            into.Clear();
            for (int i = 0; i < Lower.m_Offsets.Count; i++)
            {
                double s = PlaceOf(Lower, i, lowerClock);
                into.Add(s < LowerTurn.SeamS ? s : s + Upper.m_Length);
            }
            for (int i = 0; i < Upper.m_Offsets.Count; i++)
                into.Add(LowerTurn.SeamS + MidSeamRules.Wrap(PlaceOf(Upper, i, upperClock) - UpperTurn.SeamS, Upper.m_Length));
        }
    }
}
