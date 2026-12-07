// 1.1 T319 (docs/research/1.1/R18-PATROL-REPORT.md): the ski patrol sweep's side of the custody core. Its own file so the sweep adds to L1's
// class without editing the day code (r18/bootwalk owns the walk). SkiPatrolSweepSystem calls in here, main thread:
//   TakePatroller    a patroller's creature that walks within SkiLiftDayRules.InterceptRadiusM of its trip target is seated on the line
//                    anchor of its lift, hidden, like a day skier at the arrival intercept, but NOT as a day rider (Day false): the
//                    day's MayBoard / InLine / lunch rules never touch it. It stands hidden until ReadyAt (PatrolSweepRules.BoardAt, past
//                    the closing), then boards like any line rider (BoardFrom boards a non-day rider whenever the lift is not held). The
//                    line pass reroutes or releases it from a lift closed for riders (a closed or hazard top: no patroller rides there).
//                    No boot walk (r18, SkiRiderSystem.BootWalk.cs): the visible walk is for day riders only, so a patroller keeps the
//                    hidden walk from its intercept to the line (LiftBatch PS-WALK pins it).
//   ReleasePatroller the sweep's watchdog: a patroller still in line past the board window is released at its station (ReleaseRider).
//   PatrolInLine     whether the creature still stands in a line (hidden or not).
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
        /// False when custody is off, the station has no lift of ours, the anchor cannot be made or the creature cannot be seated.</summary>
        internal bool TakePatroller(Entity creature, Entity baseStation, uint readyAt)
        {
            if (!m_InGame || m_Disabled || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation) || !CanSeat(creature))
                return false;
            EntityManager em = EntityManager;
            if (!em.HasComponent<HumanCurrentLane>(creature) || em.HasComponent<Unspawned>(creature) || !em.HasComponent<Transform>(creature))
                return false;
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            uint now = m_Simulation.frameIndex;
            float3 at = em.GetComponentData<Transform>(creature).m_Position;
            uint walkEnd = now + SkiLiftDayRules.WalkFrames(math.distance(at.xz, LoadPointOf(baseStation).xz));
            var r = new Rider
            {
                Body = creature, State = CustodyState.Line, Vehicle = a.Entity, Host = baseStation, HeldSince = now, Day = false,
                ReadyAt = SkiLiftDayRules.AtOrAfter(readyAt, walkEnd) ? readyAt : walkEnd,
            };
            Board(r, a.Entity, float3.zero, ActivityType.Standing);
            Hide(r);
            m_DirtyLines.Add(baseStation);
            m_PatrolTaken++;
            return true;
        }

        /// <summary>The creature stands in a lift line (custody state Line).</summary>
        internal bool PatrolInLine(Entity creature) => m_Riders.TryGetValue(creature, out Rider r) && r.State == CustodyState.Line;

        /// <summary>Releases a patroller that still stands in a line at its station (the vanilla release ladder). False when it is not in
        /// line (on a chair or a ski carrier: those end by their own rules).</summary>
        internal bool ReleasePatroller(Entity creature)
        {
            if (!m_Riders.TryGetValue(creature, out Rider r) || r.State != CustodyState.Line || !RiderLive(r))
                return false;
            ReleaseRider(r, null, r.Host);
            m_DirtyLines.Add(r.Host);
            m_PatrolReleased++;
            return true;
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
