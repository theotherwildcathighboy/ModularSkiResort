// 1.1 T319 (docs/research/1.1/R18-PATROL-REPORT.md): the ski patrol sweep's side of the custody core. Its own file so the sweep adds to L1's
// class without editing the day code (r18/bootwalk owns the walk). SkiPatrolSweepSystem calls in here, main thread:
//   TakePatroller    a patroller's creature that walks within SkiLiftDayRules.InterceptRadiusM of its trip target is seated on the line
//                    anchor of its lift, hidden, like a day skier at the arrival intercept, but NOT as a day rider (Day false): the
//                    day's MayBoard / InLine / lunch rules never touch it. It stands hidden until ReadyAt (PatrolSweepRules.BoardAt: the
//                    sweep start less its shortest ride), then boards AHEAD of the public line (r20, test slot 13: Rider.Patrol, BoardFrom
//                    seats patrollers first; a non-day rider boards whenever the lift is not held). The line pass reroutes or releases it
//                    from a lift closed for riders (a closed or hazard top: no patroller rides there).
//                    No boot walk (r18, SkiRiderSystem.BootWalk.cs): the visible walk is for day riders only, so a patroller keeps the
//                    hidden walk from its intercept to the line (LiftBatch PS-WALK pins it). r54: one that would stand in line only at or
//                    after its LastBoard is not seated (late: its vanilla trip goes on; no hours hidden in a line for nothing). The hidden
//                    move goes at the patrol pace (PatrolSweepRules.MoveFrames, 20 km/h); guests keep the walk.
//   ReleasePatroller the sweep's watchdog: a patroller still in line past its board window leaves: it is marked Leaving, and the
//                    budgeted line pass releases it at its station (LeaveNow). r20 (slot 13 FAIL 2): the release ran in the sweep's
//                    pass before (ReleaseRider: the walk-lane ring search, 20.6-23.1 ms in one pass); the sweep writes nothing now.
//   EndPatrol        the sweep let it go (its hard end, the board window): a plain non-day rider from now on (no priority).
//   ShortestRideFramesAt the rope's length over its speed: the ride a patroller's BoardAt subtracts (a real ride is never shorter).
//   PatrolInLine     whether the creature still stands in a line (hidden or not).
//   PatrolLoadPoint  (r54) the loading point: the sweep's call times the walk from the trip target to it.
//   CopyLiftPairs    the known lifts (base, top) for the sweep's plan.
// Every touch goes through Live / CanSeat first; every exit is ReleaseRider (EngagedInActivity removed). Nothing here is saved: a load adopts
// a patroller as a plain non-day rider (it boards, skis an open trail at its own pace and goes home at the bottom).

using System.Collections.Generic;
using Game.Creatures;
using Game.Prefabs;
using Game.Objects;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private int m_PatrolTaken, m_PatrolReleased;

        /// <summary>Seats <paramref name="creature"/> (a walking patroller, no vehicle, spawned) on the line anchor of
        /// <paramref name="baseStation"/>'s lift, hidden; it is in line at the later of the walk's end and <paramref name="readyAt"/>.
        /// False when custody is off, the station has no lift of ours, the anchor cannot be made or the creature cannot be seated.
        /// <paramref name="ready"/> (r47): the frame it stands in line (the later of the walk's end and readyAt); the sweep's board window
        /// runs from it. (r54) <paramref name="late"/>: it would stand in line only at or after <paramref name="lastBoard"/> (the walk from here
        /// to the loading point is too long): not seated, false; <paramref name="ready"/> says when it would have been.</summary>
        internal bool TakePatroller(Entity creature, Entity baseStation, uint readyAt, uint lastBoard, out uint ready, out bool late)
        {
            ready = readyAt;
            late = false;
            if (!m_InGame || m_Disabled || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation) || !CanSeat(creature))
                return false;
            EntityManager em = EntityManager;
            if (!em.HasComponent<HumanCurrentLane>(creature) || em.HasComponent<Unspawned>(creature) || !em.HasComponent<Transform>(creature))
                return false;
            uint now = m_Simulation.frameIndex;
            float3 at = em.GetComponentData<Transform>(creature).m_Position;
            uint walkEnd = now + PatrolSweepRules.MoveFrames(math.distance(at.xz, LoadPointOf(baseStation).xz));   // r54: the patrol pace
            uint inLine = SkiLiftDayRules.AtOrAfter(readyAt, walkEnd) ? readyAt : walkEnd;
            if (SkiLiftDayRules.AtOrAfter(inLine, lastBoard))
            {
                ready = inLine;
                late = true;
                return false;
            }
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            var r = new Rider
            {
                Body = creature, State = CustodyState.Line, Vehicle = a.Entity, Host = baseStation, HeldSince = now, Day = false,
                ReadyAt = inLine, Patrol = true,
            };
            Board(r, a.Entity, float3.zero, ActivityType.Standing);
            Hide(r);
            m_DirtyLines.Add(baseStation);
            m_PatrolTaken++;
            ready = r.ReadyAt;
            return true;
        }

        /// <summary>(r54) The lift's loading point (the line's place; the station's position before the loop knows it): the end of a
        /// patroller's hidden walk, so the sweep's call can time it. NaN for a station that is gone.</summary>
        internal float3 PatrolLoadPoint(Entity baseStation) =>
            Live(baseStation) ? LoadPointOf(baseStation) : new float3(float.NaN);

        /// <summary>The creature stands in a lift line (custody state Line).</summary>
        internal bool PatrolInLine(Entity creature) => m_Riders.TryGetValue(creature, out Rider r) && r.State == CustodyState.Line;

        /// <summary>A patroller that still stands in a line at its station leaves it: Leaving, ready now, so the next line pass releases it
        /// at its station within the pass's release budget (LeaveNow: a non-day rider goes to its station's walk lanes). No structural
        /// write here (r20: the sweep's pass must stay under 1 ms). False when it is not in line (on a chair or a ski carrier: those end by
        /// their own rules).</summary>
        internal bool ReleasePatroller(Entity creature)
        {
            if (!m_Riders.TryGetValue(creature, out Rider r) || r.State != CustodyState.Line || r.Leaving || !RiderLive(r))
                return false;
            r.Patrol = false;
            r.Leaving = true;
            r.ReadyAt = m_Simulation.frameIndex;
            m_DirtyLines.Add(r.Host);
            m_PatrolReleased++;
            return true;
        }

        /// <summary>The sweep let this patroller go: a plain non-day rider from now on (it boards in line order, skis its run at its own
        /// pace and goes home at the bottom, as a load adopts one).</summary>
        internal void EndPatrol(Entity creature)
        {
            if (m_Riders.TryGetValue(creature, out Rider r))
                r.Patrol = false;
        }

        /// <summary>The lift's shortest ride (its rope length over its speed, SkiLiftDayRules.RideFrames; 0 for an unknown base or a speed
        /// of 0). PatrolSweepRules.BoardAt subtracts it: the observed ride (RideFramesAtBase) is never shorter.</summary>
        internal uint ShortestRideFramesAt(Entity baseStation)
        {
            if (!m_BaseLoop.TryGetValue(baseStation, out int l))
                return 0u;
            RideLoop loop = m_Loops[l];
            float speed = loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count ? SkiCatalog.Lifts[loop.TypeIndex].SpeedMps : 0f;
            return SkiLiftDayRules.RideFrames(LengthOf(loop), speed);
        }

        /// <summary>The known lifts: base and top station per ride loop (a loop without a top is left out). Clears both lists.</summary>
        internal int CopyLiftPairs(List<Entity> bases, List<Entity> tops)
        {
            bases.Clear();
            tops.Clear();
            foreach (RideLoop loop in m_Loops)
            {
                if (loop.Base == Entity.Null || loop.Top == Entity.Null)
                    continue;
                bases.Add(loop.Base);
                tops.Add(loop.Top);
            }
            return bases.Count;
        }

        /// <summary>The lift at this base takes new riders now (open, not held for riders: IsLiftClosedForRiders and the area's no-open-run
        /// close). The sweep plans only such lifts.</summary>
        internal bool PatrolLiftOpen(Entity baseStation) => m_BaseLoop.ContainsKey(baseStation) && !ClosedForRiders(baseStation);

        /// <summary>Bridge / log: patrollers taken into a line and released from one by the watchdog this load.</summary>
        internal string PatrolCountsJson() => $"\"taken\":{m_PatrolTaken},\"releasedFromLine\":{m_PatrolReleased}";
    }
}
