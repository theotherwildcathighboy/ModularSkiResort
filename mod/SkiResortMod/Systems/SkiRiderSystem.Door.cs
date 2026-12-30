// SkiRiderSystem.Door: a guest walks to its lodge's door before custody takes it (pure rules SkiLiftDayRules.DoorStepOf).
//   seen    the intercept pass finds a walker within InterceptRadiusM that could be taken: it goes on the watch list and walks on
//   taken   every ProximityEvery render frames a watched walker at the door, arrived by vanilla's rule or standing still is
//           taken the intercept's way (TakeSolo, or the whole family once its leader is there), in the intercept's frame budget
// Memory only: a watched walker is still vanilla's, and the intercept sees it again after a load. Its judging adds no sync of its own:
// structural checks plus the Transform read that Proximity already waited for on the same frame. Main thread.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>A walker on its way to its lodge's door: a solo, or the leader of a family (<see cref="Group"/>).</summary>
        private sealed class DoorWalker
        {
            public Entity Creature, Citizen, Lodge;
            public bool Outing, Group;
            public float2 Mark;    // where it last was DoorMoveM farther on, and when
            public uint MarkAt, SeenAt;
        }

        private readonly List<DoorWalker> m_DoorWalkers = new List<DoorWalker>();
        private readonly HashSet<Entity> m_DoorWatched = new HashSet<Entity>();   // the creatures of m_DoorWalkers
        private readonly Dictionary<Entity, float2[]> m_DoorPoints = new Dictionary<Entity, float2[]>();   // per intercept pass: lodge -> its door points
        private readonly List<float2> m_DoorScratch = new List<float2>();
        private int m_DoorNext;                    // the pass's cursor (a pass past the frame's budget goes on in the next frame)
        private bool m_DoorPassOpen;
        private int m_TakeFrame = -1;              // the frame of m_TakeT0 / m_TakeMoved: the door pass and the intercept share one budget
        private long m_TakeT0;
        private bool m_TakeMoved;
        private int m_DoorSeen, m_DoorWaits;       // this load: watches begun (a family counts once, by its leader); stalls not counted at a red light or in a queue
        private readonly int[] m_DoorEnds = new int[(int)DoorStep.Count];   // this load: watches ended, by their one end. Seen = their sum + watched now
        private readonly List<float3> m_DoorStalls = new List<float3>();    // the taken Stalled ones: map x, z, meters to the door (DoorStallNote)

        /// <summary>SkiCarrierSystem's lodge door toward a base station's line (BootRoute.Door); NaN without one. Null while skiers are off.</summary>
        internal Func<Entity, Entity, float2> BootDoor { get; set; }

        private void ForgetDoor()
        {
            ForgetDoorWalkers();
            m_DoorPoints.Clear();
            m_TakeFrame = -1;
            m_DoorSeen = m_DoorWaits = 0;
            Array.Clear(m_DoorEnds, 0, m_DoorEnds.Length);
            m_DoorStalls.Clear();
        }

        private void ForgetDoorWalkers()
        {
            m_DoorWalkers.Clear();
            m_DoorWatched.Clear();
            m_DoorNext = 0;
            m_DoorPassOpen = false;
        }

        /// <summary>The start of this frame's take budget: the first of the door pass and the intercept sets it, the other goes on with it.
        /// <paramref name="moved"/>: a step of either already ran in this frame.</summary>
        private long TakeBudgetStart(out bool moved)
        {
            if (m_TakeFrame != m_Frame)
            {
                m_TakeFrame = m_Frame;
                m_TakeT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                m_TakeMoved = false;
            }
            moved = m_TakeMoved;
            return m_TakeT0;
        }

        /// <summary>The intercept found this walker <paramref name="toLodge"/> meters from its lodge: true when it walks on to the door under
        /// watch. False when it is to be judged now: it is at the door already, or no lift, no time (TakeSolo names the reason).</summary>
        private bool WatchToDoor(Entity creature, Entity citizen, Entity lodge, float3 at, float toLodge, uint deadline, bool outing, bool group, uint now)
        {
            if (m_DoorWatched.Contains(creature))
                return true;
            Entity nearest = EntryLiftOf(lodge, citizen);
            if (!SkiLiftDayRules.Intercept(toLodge, nearest != Entity.Null, true, now, deadline))
                return false;
            float2 mark = at.xz;
            uint markAt = now;
            if (SkiLiftDayRules.DoorStepOf(toLodge, DoorDistance(lodge, at.xz), ArrivedAt(citizen, lodge), at.xz, now, now, ref mark, ref markAt) != DoorStep.Wait)
                return false;
            m_DoorWalkers.Add(new DoorWalker { Creature = creature, Citizen = citizen, Lodge = lodge, Outing = outing, Group = group, Mark = mark, MarkAt = markAt, SeenAt = now });
            m_DoorWatched.Add(creature);
            m_DoorSeen++;
            BootRouteLength?.Invoke(lodge, nearest);   // the route out of the door is asked for now, so it is built when the walker is taken
            return true;
        }

        /// <summary>The lodge's nearest open lift, once per intercept pass.</summary>
        private Entity NearestLiftOf(Entity lodge)
        {
            if (!m_LodgeLift.TryGetValue(lodge, out Entity nearest))
                m_LodgeLift[lodge] = nearest = NearestOpenLift(lodge, Entity.Null);
            return nearest;
        }

        /// <summary>Vanilla's arrival: the citizen is in its lodge while its creature still stands outside (ResidentAISystem.ReachTarget, then
        /// TripResetSystem adds CurrentBuilding). A walker on its way has no CurrentBuilding, so the data is read only at an arrival.</summary>
        private bool ArrivedAt(Entity citizen, Entity lodge)
        {
            EntityManager em = EntityManager;
            return citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<CurrentBuilding>(citizen) &&
                   em.GetComponentData<CurrentBuilding>(citizen).m_CurrentBuilding == lodge;
        }

        /// <summary>Meters (plan) from a spot to the nearest door point of the lodge: the door toward its lift's line, and vanilla's walk-in
        /// spots of the building. MaxValue with none (the arrival or the stall then takes the walker).</summary>
        private float DoorDistance(Entity lodge, float2 at)
        {
            if (!m_DoorPoints.TryGetValue(lodge, out float2[] doors))
                m_DoorPoints[lodge] = doors = DoorPointsOf(lodge);
            float best = float.MaxValue;
            foreach (float2 d in doors)
                best = math.min(best, math.distance(d, at));
            return best;
        }

        private float2[] DoorPointsOf(Entity lodge)
        {
            m_DoorScratch.Clear();
            Entity lift = NearestLiftOf(lodge);
            if (BootDoor != null && lift != Entity.Null)
            {
                float2 door = BootDoor(lodge, lift);
                if (math.all(math.isfinite(door)))
                    m_DoorScratch.Add(door);
            }
            AddWalkInSpots(lodge, m_DoorScratch);
            return m_DoorScratch.ToArray();
        }

        /// <summary>Vanilla's walk-in spots of a building.</summary>
        private void AddWalkInSpots(Entity building, List<float2> into)
        {
            EntityManager em = EntityManager;
            if (em.TryGetBuffer(building, true, out DynamicBuffer<SpawnLocationElement> spots))
                for (int i = 0; i < spots.Length; i++)
                {
                    Entity s = spots[i].m_SpawnLocation;
                    // a walk-in spot, never a deck seat (an activity location)
                    if (spots[i].m_Type == SpawnLocationType.SpawnLocation && em.Exists(s) && em.HasComponent<Transform>(s) &&
                        !em.HasComponent<Game.Objects.ActivityLocation>(s))
                        into.Add(em.GetComponentData<Transform>(s).m_Position.xz);
                }
        }

        /// <summary>The door pass: every watched walker judged; those due are taken. It stops at the frame's take budget and goes on in the next
        /// frame, ahead of the intercept.</summary>
        private void DoorPass()
        {
            if (m_Time == null || m_SkiDays == null || m_BaseLoop.Count == 0 || !m_Claimed.IsCreated || !IntakeHours())
            {
                m_DoorEnds[(int)DoorStep.Closed] += m_DoorWalkers.Count;
                ForgetDoorWalkers();
                return;
            }
            uint now = m_Simulation.frameIndex;
            long t0 = TakeBudgetStart(out bool moved);
            bool memosFresh = m_PassOpen;   // an intercept pass under way keeps its own memos
            m_DoorPassOpen = true;
            while (m_DoorNext < m_DoorWalkers.Count)
            {
                if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiFrameCost.Ms(t0), 0.0))
                {
                    CarryPass();
                    return;
                }
                bool first = !moved;
                m_TakeMoved = moved = true;
                DoorWalker w = m_DoorWalkers[m_DoorNext];
                DoorStep step = JudgeDoor(w, now, out float2 at, out float toDoor);
                if (step == DoorStep.Wait)
                {
                    m_DoorNext++;
                    continue;
                }
                bool take = step != DoorStep.Left && step != DoorStep.Gone;
                if (take && !SkiLiftDayRules.InterceptGoesOn(!first, SkiFrameCost.Ms(t0), TakeEstimate(w.Group)))
                {
                    CarryPass();
                    return;   // the same walker first in the next frame
                }
                m_DoorWatched.Remove(w.Creature);
                m_DoorWalkers[m_DoorNext] = m_DoorWalkers[m_DoorWalkers.Count - 1];   // the last one takes its place and is judged next
                m_DoorWalkers.RemoveAt(m_DoorWalkers.Count - 1);
                if (!take)
                {
                    m_DoorEnds[(int)step]++;
                    continue;
                }
                if (!memosFresh)
                {
                    memosFresh = true;
                    m_LodgeLift.Clear();   // the last intercept pass's memos may be 64 frames old
                    m_OutingLodgeMemo.Clear();
                    m_OutingPriceMemo.Clear();
                    BeginEntryPass();
                }
                if (!TakeAtDoor(w, now))
                    step = DoorStep.Refused;
                m_DoorEnds[(int)step]++;
                if (step == DoorStep.Stalled)
                {
                    if (m_DoorStalls.Count >= DoorStallNote.Kept)
                        m_DoorStalls.RemoveAt(0);
                    m_DoorStalls.Add(new float3(at, toDoor));
                }
            }
            m_DoorNext = 0;
            m_DoorPassOpen = false;
        }

        /// <summary>One watched walker now. Left: it no longer walks to this lodge as it was seen (the next intercept pass judges it anew). Gone:
        /// vanilla took it into the lodge first.</summary>
        private DoorStep JudgeDoor(DoorWalker w, uint now, out float2 at, out float toDoor)
        {
            at = float2.zero;
            toDoor = float.MaxValue;
            EntityManager em = EntityManager;
            Entity c = w.Creature;
            if (!Live(w.Lodge) || !em.HasComponent<Transform>(w.Lodge))
                return DoorStep.Left;
            if (!Live(c))
                return ArrivedAt(w.Citizen, w.Lodge) ? DoorStep.Gone : DoorStep.Left;
            if (!em.HasComponent<HumanCurrentLane>(c) || em.HasComponent<CurrentVehicle>(c) || em.HasComponent<Unspawned>(c) || em.HasComponent<Temp>(c) ||
                m_Riders.ContainsKey(c) || (m_GroupGuard && InWalkingGroup(em, c)) != w.Group)
                return DoorStep.Left;
            at = em.GetComponentData<Transform>(c).m_Position.xz;
            toDoor = DoorDistance(w.Lodge, at);
            float toLodge = math.distance(at, em.GetComponentData<Transform>(w.Lodge).m_Position.xz);
            DoorStep step = SkiLiftDayRules.DoorStepOf(toLodge, toDoor, ArrivedAt(w.Citizen, w.Lodge), at, w.SeenAt, now, ref w.Mark, ref w.MarkAt);
            if (step == DoorStep.Stalled && now - w.SeenAt < SkiLiftDayRules.DoorWatchFrames && WaitsOnTheWay(c))
            {
                w.MarkAt = now;   // the 20 s start again
                m_DoorWaits++;
                return DoorStep.Wait;
            }
            return step;
        }

        /// <summary>A walker that stands has a reason to: vanilla holds it at a red light (HumanNavigationSystem :1208-1220, WaitSignal) or in a
        /// queue. This read waits for the walkers' jobs, so it is asked only for a stalled walker, once in DoorStallFrames, where the take
        /// would wait for them anyway.</summary>
        private bool WaitsOnTheWay(Entity creature)
        {
            HumanCurrentLane lane = EntityManager.GetComponentData<HumanCurrentLane>(creature);
            return (lane.m_Flags & CreatureLaneFlags.WaitSignal) != 0 || lane.m_QueueEntity != Entity.Null;
        }

        /// <summary>Takes a watched walker the intercept's way, by the same rules read again now. False: it walks on as vanilla does.</summary>
        private bool TakeAtDoor(DoorWalker w, uint now)
        {
            EntityManager em = EntityManager;
            Entity c = w.Creature, citizen = w.Citizen, lodge = w.Lodge;
            if (!em.Exists(citizen) || !em.TryGetComponent(citizen, out CurrentTransport ct) || ct.m_CurrentTransport != c ||
                !em.TryGetComponent(c, out Target target) || target.m_Target != lodge)
                return false;
            long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int taken = 0;
            if (w.Group)
                InterceptGroup(c, lodge, now, ref taken, true);
            else
            {
                float3 at = em.GetComponentData<Transform>(c).m_Position;
                float toLodge = math.distance(at.xz, em.GetComponentData<Transform>(lodge).m_Position.xz);
                uint deadline;
                if (w.Outing)
                {
                    if (!OutingHeadsTo(citizen, lodge) ||
                        SkiOutingRules.DoorSkip(m_OutingPassOn, m_OutingTaken.Contains(citizen), OutingTurnedAway(citizen, lodge)) != OutingSkip.None)
                        return false;
                    deadline = OutingDeadline(citizen, lodge);
                }
                else
                {
                    if (!m_Claimed.Contains(citizen) || !em.TryGetComponent(citizen, out Leisure leisure) || leisure.m_TargetAgent != lodge)
                        return false;
                    deadline = DayDeadline(leisure.m_LastPossibleFrame);
                }
                OutingSkip why = TakeSolo(c, citizen, lodge, at, toLodge, deadline, w.Outing, now);
                if (why == OutingSkip.None)
                    taken = 1;
                else if (w.Outing)
                    m_OutingSkip[citizen] = why;
            }
            if (taken == 0)
                return false;
            NoteTake(w.Group, SkiFrameCost.Ms(s0));
            return true;
        }

        /// <summary>The frames an arrival stays out of its line: the hidden walk from where it was taken, never shorter than the route from the
        /// lodge's door that it is then seen walking (BootWalkRules.HiddenFor).</summary>
        private uint EntryWalkFrames(Entity lodge, Entity lift, uint straight) =>
            BootWalkRules.HiddenFor(straight, BootRouteLength != null ? BootRouteLength(lodge, lift) : -1f);

        private string DoorText() =>
            $"lodge doors: {m_DoorSeen} walks watched (a family is one, a guest seen again counts again), {m_DoorEnds[(int)DoorStep.Door]} taken at the door, " +
            $"{m_DoorEnds[(int)DoorStep.Arrived]} arrived, {m_DoorEnds[(int)DoorStep.Stalled]} stopped on the way{StallText()}, {m_DoorEnds[(int)DoorStep.Left]} turned away or left the area, " +
            $"{m_DoorEnds[(int)DoorStep.Refused]} not taken, {m_DoorEnds[(int)DoorStep.Closed]} at the end of the intake, {m_DoorEnds[(int)DoorStep.Gone]} gone in before they were taken, " +
            $"{m_DoorWalkers.Count} on their way now; {m_DoorWaits} waits at a red light or in a queue";

        private string StallText() => m_DoorStalls.Count > 0 ? $" ({DoorStallNote.Text(m_DoorStalls)})" : "";

        private string DoorJson() =>
            $"\"door\":{{\"seen\":{m_DoorSeen},\"atDoor\":{m_DoorEnds[(int)DoorStep.Door]},\"arrived\":{m_DoorEnds[(int)DoorStep.Arrived]}," +
            $"\"stalled\":{m_DoorEnds[(int)DoorStep.Stalled]},\"left\":{m_DoorEnds[(int)DoorStep.Left]},\"refused\":{m_DoorEnds[(int)DoorStep.Refused]}," +
            $"\"closed\":{m_DoorEnds[(int)DoorStep.Closed]},\"gone\":{m_DoorEnds[(int)DoorStep.Gone]},\"watching\":{m_DoorWalkers.Count},\"waits\":{m_DoorWaits}," +
            $"\"stalls\":\"{DoorStallNote.Text(m_DoorStalls)}\"}},";
    }
}
