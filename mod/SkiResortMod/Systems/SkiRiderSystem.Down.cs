// The ride down (RideDownRules): the line at the top station of a gondola or tram, its boarding and its fallbacks.
// A rider on its way down is Rider.Down: State Line on the top station's line anchor, then State Chair in a cabin. Its Host is the lift's
// BASE all the way, so every exit of the custody core (a deleted cabin, Delete all, a power cut, custody off) releases it at the base,
// never at a top without a road. Saved as before: a line anchor whose m_Host is a top station (read back by NoteTopLine), or an ordinary
// cabin rider (it gets off at the base). No new save data.
// Every lift that stops sends its top line on the hidden trip home (EndRideDown): checked each frame for the stations, each line pass for
// the rest. Main thread. One "Riders [down]" line per fallback.

using System;
using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private readonly Dictionary<Entity, int> m_TopLoop = new Dictionary<Entity, int>();   // top station -> m_Loops index, lifts that carry down only
        private readonly HashSet<Entity> m_TopOpen = new HashSet<Entity>();   // base stations whose top has an open way to ski (the carrier graph)
        private readonly HashSet<Entity> m_TopLit = new HashSet<Entity>();   // those of them with an open lit trail in reach
        private readonly Dictionary<Entity, int> m_TopWaiting = new Dictionary<Entity, int>();   // base or top station -> riders in the top line
        private readonly Dictionary<Entity, uint> m_DownBoardedAt = new Dictionary<Entity, uint>();   // base -> the last boarding at its top
        private readonly Dictionary<Entity, DownStop> m_DownStops = new Dictionary<Entity, DownStop>();   // per pass: base -> StopOf
        private readonly List<Rider> m_DownScratch = new List<Rider>();
        private int m_DownAboard;   // riders in a cabin on their way down (CountCarrierRiders)
        private readonly HashSet<Entity> m_DownCabins = new HashSet<Entity>();   // the cabins with a rider on its way down (CountCarrierRiders)
        private int m_DownBoarded, m_RodeDown, m_DownEnded;   // this load: boardings at a top, riders off at a base, fallbacks
        private int m_MidDown, m_MidUp;   // this load: riders that changed to the lower / the upper lift at a mid station

        private void ForgetDown()
        {
            m_TopLoop.Clear();
            m_TopOpen.Clear();
            m_TopLit.Clear();
            m_TopWaiting.Clear();
            m_DownBoardedAt.Clear();
            m_DownCabins.Clear();
            m_DownAboard = m_DownBoarded = m_RodeDown = m_DownEnded = m_MidDown = m_MidUp = 0;
            ForgetThrough();
        }

        /// <summary>Custody is off and nothing counts until it starts again: no lift is kept running for riders that are gone.</summary>
        private void ForgetOccupied()
        {
            m_CarrierCount.Clear();
            m_TopWaiting.Clear();
            m_DownCabins.Clear();
            m_DownAboard = 0;
        }

        /// <summary>The lifts whose top reaches an open trail, and those that reach an open lit one, from each carrier graph build.
        /// Null = no graph, no way to ski.</summary>
        internal void SetTopOpen(HashSet<Entity> bases, HashSet<Entity> lit)
        {
            m_TopOpen.Clear();
            m_TopLit.Clear();
            if (bases != null)
                m_TopOpen.UnionWith(bases);
            if (lit != null)
                m_TopLit.UnionWith(lit);
        }

        /// <summary>Riders in the line at the top of the lift at this station (its base or its top). The last update's count.</summary>
        internal int TopWaiting(Entity station) => m_TopWaiting.TryGetValue(station, out int n) ? n : 0;

        /// <summary>The lift at this station must run (RideDownRules.Occupied): the loop gates of ChairPinSystem and TramShuttleSystem.</summary>
        internal bool OccupiedLift(Entity station) => RideDownRules.Occupied(CarrierRiders(station), TopWaiting(station));

        // ================================================================ the loops

        /// <summary>RefreshLoops: the tops of the lifts that carry riders down. A top that is also the base of a lift, or the top of a second
        /// one, is left out: its line anchor belongs to that lift's line.</summary>
        private void MapTops()
        {
            m_TopLoop.Clear();
            for (int l = 0; l < m_Loops.Count; l++)
            {
                RideLoop loop = m_Loops[l];
                if (loop.Top == Entity.Null || loop.Base == Entity.Null || !RideDownRules.Carries(KindOf(loop)) || m_BaseLoop.ContainsKey(loop.Top) ||
                    m_TopLoop.ContainsKey(loop.Top) || !m_BaseLoop.TryGetValue(loop.Base, out int first) || first != l)
                    continue;
                m_TopLoop[loop.Top] = l;
            }
            // a rider the load put on a top's line before this lift was known
            foreach (Rider r in m_Riders.Values)
                NoteTopLine(r);
        }

        /// <summary>A line rider whose anchor stands at a top station is on its way down (a load: nothing is saved but the anchor's host; or
        /// the lift that started at this station is gone). One on its way home or in a family is not (RideDownRules.WaitsForRide): it keeps
        /// this station as its host, and the line pass, its party or the sweep sends it home.</summary>
        private void NoteTopLine(Rider r)
        {
            if (r.State != CustodyState.Line || r.Down || !m_Anchors.TryGetValue(r.Vehicle, out Anchor a) || !m_TopLoop.TryGetValue(a.Host, out int l) ||
                !RideDownRules.WaitsForRide(r.Leaving, r.HomeWait, PartyOfRider(r.Body) == null))
                return;
            r.Down = true;
            r.Host = m_Loops[l].Base;
            r.HeldSince = m_Simulation.frameIndex;   // the wait for a cabin starts now, not in the line of the lift that is gone
            m_DirtyLines.Add(a.Host);
        }

        /// <summary>The loop whose line stands at this station: the base's, else the one that rides down from this top.</summary>
        private bool LoopOfLine(Entity station, out int l) => m_BaseLoop.TryGetValue(station, out l) || m_TopLoop.TryGetValue(station, out l);

        /// <summary>The top line's pose at a gondola: the point of the down lane nearest the top station, facing the cabins' travel, on the
        /// terrain. The mirror of the base's (LinePose), and the top station's hall is as wide as the base's.</summary>
        private bool TopLinePose(Entity station, out Transform pose)
        {
            pose = default;
            if (!m_TopLoop.TryGetValue(station, out int l) || !m_Loops[l].TopLoadKnown)
                return false;
            pose = PoseAt(m_Loops[l].TopLoadPoint, m_Loops[l].TopLoadDir);
            return true;
        }

        /// <summary>This lift takes the riders of its top station down. Of two lifts with one top, only the one MapTops chose: the line there
        /// is that lift's. The guests of the other one keep the hidden trip, and a blocked top puts them off at their base.</summary>
        private bool BringsDown(in RideLoop loop) => m_TopLoop.TryGetValue(loop.Top, out int l) && m_Loops[l].Base == loop.Base;

        // ================================================================ joining the top line

        /// <summary>What stops the lift of this rider or loop now (RideDownRules.StopOf).</summary>
        private DownStop DownStopOf(Entity baseStation, Entity top)
        {
            bool baseStands = Live(baseStation), topStands = Live(top);
            if (!baseStands || !topStands)
                return DownStop.StationGone;
            ReadClose(baseStation, top, out _, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            bool known = m_TopLoop.TryGetValue(top, out int l) && m_Loops[l].Base == baseStation && m_Loops[l].Vehicles.Length > 0;
            return RideDownRules.StopOf(true, true, known, baseDestroyed || topDestroyed, debris, storm,
                                        m_Charge != null && m_Charge.IsNoPowerHeld(baseStation, top));
        }

        /// <summary>The lift brings riders down now: its top block leaves those who can ride down in their cabins (they ride up and back
        /// down).</summary>
        private bool RidesDown(in RideLoop loop) =>
            BringsDown(loop) && (loop.Shuttle || loop.TopLoadKnown) && DownStopOf(loop.Base, loop.Top) == DownStop.None;

        /// <summary>A trail is open for a rider whose day is over at this top (RideDownRules.OpenWay).</summary>
        private bool OpenWayAt(in RideLoop loop) =>
            RideDownRules.OpenWay(m_TopOpen.Contains(loop.Base) && !SeasonClosedAt(loop), m_TopLit.Contains(loop.Base), m_DarkPhase,
                                  m_Charge != null && m_Charge.IsOutOfHours(loop.Base, loop.Top));

        /// <summary>The top line of this lift takes this day rider down (RideDownRules.Rides).</summary>
        private bool TakesDown(in RideLoop loop, Entity body) =>
            BringsDown(loop) && RideDownRules.Rides(RideDownRules.Carries(KindOf(loop)), loop.Shuttle || loop.TopLoadKnown, DownStopOf(loop.Base, loop.Top),
                                                    PartyOfRider(body) == null);

        /// <summary>A day rider at the top that no ski carrier took goes into the top line. False: the caller goes on with the hidden trip
        /// (DayAtTop).</summary>
        private bool RideDown(in RideLoop loop, Rider r, TopExit exit)
        {
            if (!r.Day || !TakesDown(loop, r.Body))
                return false;
            Anchor line = AnchorAt(loop.Top, SkiCustodyRules.KindLineAnchor);
            if (line == null)
                return false;
            uint now = m_Simulation.frameIndex;
            if (LoadOf(line.Entity) == 0)
                PauseLoadPointWatch(loop.Top, now);   // the watch starts with the line
            Hand(r, line.Entity, float3.zero, ActivityType.Standing);
            r.State = CustodyState.Line;
            r.Host = loop.Base;
            r.Down = true;
            r.DownHome = exit == TopExit.Leave;
            r.HeldSince = r.ReadyAt = now;
            Hide(r);   // LayOutLine places and shows it
            m_DirtyLines.Add(loop.Top);
            return true;
        }

        // ================================================================ the mid station (MidStationRules)

        private MidStationSystem m_Mid;

        /// <summary>The lift that ends at the front of this base station (a mid station), as one that brings riders down.</summary>
        private bool LiftBelow(Entity upperBase, out RideLoop lower)
        {
            lower = default;
            m_Mid ??= World.GetExistingSystemManaged<MidStationSystem>();
            if (m_Mid == null || !m_Mid.TryGetPartner(upperBase, out Entity top) || !m_TopLoop.TryGetValue(top, out int l))
                return false;
            lower = m_Loops[l];
            return true;
        }

        /// <summary>A day rider of this lodge at a mid station goes on down with the lift below (MidStationRules.GoesOnDown), and that lift
        /// takes it now.</summary>
        private bool GoesOnDown(Entity body, Entity lodge, Entity upperBase, bool leaving, out RideLoop lower) =>
            LiftBelow(upperBase, out lower) &&
            MidStationRules.GoesOnDown(leaving, SeasonClosedStation(upperBase), DistanceTo(upperBase, lodge), DistanceTo(lower.Base, lodge)) &&
            TakesDown(lower, body);

        /// <summary>Off at the upper base of a mid station: into the top line of the lift below. False: no mid station here, the rider stays,
        /// or that lift takes nobody down (the caller goes on as at any base).</summary>
        private bool RideOnDown(Rider r, Entity upperBase, bool leaving)
        {
            if (!r.Day || !GoesOnDown(r.Body, r.Lodge, upperBase, leaving, out RideLoop lower) || !RideDown(lower, r, leaving ? TopExit.Leave : TopExit.Lap))
                return false;
            m_DirtyLines.Add(upperBase);
            m_MidDown++;
            return true;
        }

        /// <summary>A reroute from a mid station to the lift below is a ride down: the rider stands in the upper base's line.</summary>
        private bool ToLowerBase(Rider r, Entity from, Entity to, uint now)
        {
            if (!r.Day || r.State != CustodyState.Line || to == Entity.Null || !SkiLiftDayRules.AtOrAfter(now, r.ReadyAt) || !LiftBelow(from, out RideLoop lower) ||
                lower.Base != to || !RideDown(lower, r, TopExit.Lap))
                return false;
            r.WalkPlanned = false;
            m_DirtyLines.Add(from);
            m_MidDown++;
            return true;
        }

        /// <summary>Off-season a sightseer at the top of the lower lift stays seated, or walks across the mid station into the upper lift's line
        /// (MidStationRules.GoesOnUp). A family stays with the lower lift, as on the ride down.</summary>
        private bool RideOnUp(in RideLoop loop, Rider r, TopExit exit)
        {
            m_Mid ??= World.GetExistingSystemManaged<MidStationSystem>();
            if (m_Mid == null || PartyOfRider(r.Body) != null || !m_Mid.TryGetPartner(loop.Top, out Entity upper))
                return false;
            uint now = m_Simulation.frameIndex, ready = now + SkiLiftDayRules.WalkFrames(DistanceTo(loop.Top, upper));
            if (!MidStationRules.GoesOnUp(SeasonClosedAt(loop), exit == TopExit.Lap, TakesTransfer(upper),
                                          SkiLiftDayRules.InLine(now, LiftDeadlineAt(upper, r.Deadline), ready, RideFramesAt(upper)) == LineExit.Stay))
                return false;
            if (StayUp(r.Body, loop.Top, upper))
                return true;
            Anchor line = AnchorAt(upper, SkiCustodyRules.KindLineAnchor);
            if (line == null)
                return false;
            Hand(r, line.Entity, float3.zero, ActivityType.Standing);
            r.State = CustodyState.Line;
            r.Host = upper;
            r.HeldSince = now;
            r.ReadyAt = ready;
            Hide(r);   // LayOutLine places and shows it
            m_DirtyLines.Add(upper);
            m_MidUp++;
            return true;
        }

        // ================================================================ boarding (Proximity)

        /// <summary>The line at this loop's top when somebody stands in it and this loop brings it down (BringsDown): another lift's cabin at
        /// the same station would take these riders to the wrong base.</summary>
        private bool TopLineOf(in RideLoop loop, out Anchor line)
        {
            line = null;
            return m_TopLoop.Count > 0 && loop.Top != Entity.Null && BringsDown(loop) && m_LineAnchors.TryGetValue(loop.Top, out line) &&
                   LoadOf(line.Entity) > 0;
        }

        /// <summary>The cabin stands where the top line boards: a tram cabin anywhere in its hall, a gondola cabin at the top load point (or in
        /// the hall when none passed that point for LineFallbackFrames, as at the base).</summary>
        private bool AtTopLoadPoint(in RideLoop loop, float3 position, uint now)
        {
            if (loop.Shuttle)
                return true;
            if (!loop.TopLoadKnown || !SkiLiftDayRules.AtLoadPoint(LoadLocal(loop.TopLoadPoint, loop.TopLoadDir, position)))
                return LoadPointLost(loop.Top, now);
            m_LoadPointSeen[loop.Top] = now;
            return true;
        }

        /// <summary>Fills the free seats of cabin v from the top line, in line order. No hour, deadline or close stops it.</summary>
        private void BoardDown(in RideLoop loop, Entity v, int seats, Anchor line, bool liftHeld, uint now)
        {
            int used = LoadOf(v);
            if (used >= seats)
                return;
            m_Scratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.Down && r.State == CustodyState.Line && r.Vehicle == line.Entity && RideDownRules.MayBoard(liftHeld, GateAtOf(r, true), r.ReadyAt, now))
                    m_Scratch.Add(r);
            if (m_Scratch.Count == 0)
                return;
            m_Scratch.Sort((a, b) => a.ReadyAt != b.ReadyAt ? (SkiLiftDayRules.AtOrAfter(a.ReadyAt, b.ReadyAt) ? 1 : -1) : a.Body.Index.CompareTo(b.Body.Index));
            EnsureTagged(v, KindOf(loop));
            ulong taken = SeatsTaken(loop, v, seats);
            foreach (Rider r in m_Scratch)
            {
                try
                {
                    if (used >= seats)
                        break;
                    if (!RiderLive(r))
                        continue;
                    int seat = SkiCustodyRules.FreeSeat(taken, seats);
                    if (seat < 0)
                        break;
                    taken = SkiCustodyRules.Take(taken, seat);
                    Hand(r, v, SeatAt(loop, seat), ActivityOf(loop), SeatTurn(loop));
                    Show(r);
                    r.State = CustodyState.Chair;
                    r.BoardedAt = now;
                    used++;
                    m_DownBoarded++;
                    m_DownBoardedAt[loop.Base] = now;
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "ride down", e))
                        throw;
                }
            }
            m_DirtyLines.Add(loop.Top);
        }

        /// <summary>A rider on its way down sits in this cabin.</summary>
        private bool DownAboard(Entity v) => m_DownCabins.Contains(v);

        /// <summary>Off at the base after the ride down (OffAtBase put the rider on the base's line): one that was leaving at the top walks home
        /// from here, the others stand in the line, where the line pass decides (another ride, another lift, the way home).</summary>
        private void HomeAfterRide(Rider r, uint now)
        {
            r.Leaving = true;
            r.ReadyAt = SkiLiftDayRules.HomeReadyAt(now, SkiLiftDayRules.WalkFrames(DistanceTo(r.Host, r.Lodge)), LiftDeadlineOf(r));
            m_Leaving++;
            PlanHomeWalk(r, now, HomeExit.Down);
        }

        // ================================================================ the fallbacks

        /// <summary>Every frame, before the sweep and the heal: a top or base station removed or destroyed in this frame ends its top line.</summary>
        private void DownHostCheck()
        {
            bool gone = false;
            foreach (Entity station in m_TopWaiting.Keys)
                gone |= !LodgeStands(station);   // any building: live and no ruin
            if (gone)
                EndStoppedLines(false);
        }

        /// <summary>The line pass: a lift that stopped, or a line nobody took for RideDownRules.WaitFrames.</summary>
        private void DownPass()
        {
            if (m_TopWaiting.Count > 0)
                EndStoppedLines(true);
        }

        private void EndStoppedLines(bool all)
        {
            uint now = m_Simulation.frameIndex;
            m_DownStops.Clear();
            m_DownScratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.Down && r.State == CustodyState.Line)
                    m_DownScratch.Add(r);
            int ended = 0;
            DownStop why = DownStop.None;
            foreach (Rider r in m_DownScratch)
            {
                try
                {
                    if (!RiderLive(r) || !m_Anchors.TryGetValue(r.Vehicle, out Anchor a))
                        continue;
                    if (!m_DownStops.TryGetValue(a.Host, out DownStop stop))
                    {
                        if (all)
                        {
                            stop = DownStopOf(r.Host, a.Host);
                            m_DirtyLines.Add(a.Host);
                        }
                        else
                            stop = LodgeStands(r.Host) && LodgeStands(a.Host) ? DownStop.None : DownStop.StationGone;
                        m_DownStops[a.Host] = stop;
                    }
                    if (stop == DownStop.None && all &&
                        RideDownRules.TimedOut(r.HeldSince, m_DownBoardedAt.TryGetValue(r.Host, out uint last) ? last : 0u,
                                               RideDownRules.WaitFrames(m_Loops[m_TopLoop[a.Host]].Shuttle, RideFramesAt(r.Host)), now))
                        stop = DownStop.TimedOut;
                    if (stop == DownStop.None)
                        continue;
                    if (m_VisBudget <= 0 || m_ReleaseBudget <= 0)
                    {
                        m_LineBacklog = true;   // hidden and moved (or released) whole or not at all in this pass
                        break;
                    }
                    if (m_ReleaseBudget != int.MaxValue)
                        m_ReleaseBudget--;
                    why = stop;
                    EndRideDown(r, a.Host);
                    ended++;
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "line at the top", e))
                        throw;
                }
            }
            if (ended > 0)
                LogAfterFrame($"Riders [down]: {ended} rider(s) waiting at a top went home the hidden way ({why}), at frame {now}");
        }

        /// <summary>The ride down ends without a cabin: today's hidden trip from the top (DayAtTop, on the base's line anchor), and without a
        /// base station the release at the lodge. Nobody stays at the top and nobody is released there.</summary>
        private void EndRideDown(Rider r, Entity top)
        {
            uint now = m_Simulation.frameIndex;
            bool leaving = r.DownHome;
            r.Down = r.DownHome = false;
            r.BoardedAt = 0;
            m_DownEnded++;
            if (!r.Day)
            {
                ReleaseRider(r, null, r.Host);
                return;
            }
            RideLoop loop = m_BaseLoop.TryGetValue(r.Host, out int l) ? m_Loops[l] : new RideLoop { Base = r.Host, Top = top, TypeIndex = -1 };
            if (DayAtTop(loop, r, RideDownRules.FallbackExit(leaving, DayExitAtTop(loop, r))))
                return;
            LeaveNow(r, now);
        }

        /// <summary>CountCarrierRiders' walk over the table: a rider on its way down, at the top or in a cabin.</summary>
        private void CountDown(Rider r)
        {
            if (r.State == CustodyState.Chair)
            {
                m_DownAboard++;
                m_DownCabins.Add(r.Vehicle);
                return;
            }
            m_TopWaiting[r.Host] = TopWaiting(r.Host) + 1;
            if (m_Anchors.TryGetValue(r.Vehicle, out Anchor a) && a.Host != r.Host)
                m_TopWaiting[a.Host] = TopWaiting(a.Host) + 1;
        }
    }
}
