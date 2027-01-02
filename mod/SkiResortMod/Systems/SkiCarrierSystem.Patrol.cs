// The ski patrol sweep's side of the ski carriers. Two one-line hooks in this class
// call in here (OnTopHandoff, DecideOwn); the plan and the day state are SkiPatrolSweepSystem's, the pure rules PatrolSweepRules.
//   top     a patroller (SkiPatrolSweepSystem.IsOnPatrol) takes the trail the sweep gives it at this top (PickTrail over CandidatesAt: open
//           runs only, so never a closed or hazard trail). It skis an expert's line on skis at PatrolSweepRules.SweepSpeedMps, never faster
//           than the slowest skier, so it stays behind every skier on that trail. With every open trail at the top already swept or taken
//           it skis down a plain descent, nothing marked: the open run whose end leads to a lift whose top still has a trail left for
//           nobody (SkiPatrolSweepSystem.PlainDescent; the lap at the bottom takes it up there), else the first open one; with no open run
//           it returns false (the rider system releases it at the top, as a skier). Not counted in the day ledger (it is staff, not a guest).
//   bottom  near the trail's end (DecideOwn) the sweep marks the trail swept (NoteTrailEnd) and asks for another lap: only when the lift at
//           the bottom takes riders, its top still has an unswept open trail and the lap (the ride up and the descent) ends by the lap cap
//           (PatrolSweepRules.AnotherLap). Else the skier rules send it home: it has no Leisure, so no chain from a base and the
//           release at the base's walk lanes.
//   views   CopyOpenRunsAt: the open runs at a top (the sweep's plan and its lap check).
// Save: nothing new. A load adopts a patroller's carrier like a skier's (m_Aux = its frozen skill, the expert's); it then skis that run at the
// expert's pace (the sweep pace is memory only) and goes home at the bottom.

using System.Collections.Generic;
using Game.Objects;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private readonly List<Entity> m_PatrolRuns = new List<Entity>();
        private readonly List<sbyte> m_PatrolBands = new List<sbyte>();
        private readonly List<float> m_PatrolLengths = new List<float>();
        private readonly List<int> m_PatrolCand = new List<int>();
        private readonly List<Entity> m_PatrolBottoms = new List<Entity>();   // the lift base each open run leads to
        private int m_PatrolStarts, m_PatrolDescents;

        /// <summary>The distinct open runs a skier can start from this top station (CandidatesAt: open, reachable within GlideMaxM), with
        /// each run's band and its longest spine length. Clears the lists. 0 while the skiers are off.</summary>
        internal int CopyOpenRunsAt(Entity topStation, List<Entity> runs, List<sbyte> bands = null, List<float> lengths = null)
        {
            runs.Clear();
            bands?.Clear();
            lengths?.Clear();
            if (!m_Armed || m_Disabled || !Live(topStation))
                return 0;
            m_Job.Complete();
            foreach (Candidate k in CandidatesAt(topStation))
            {
                int i = runs.IndexOf(k.Spine.Run);
                if (i < 0)
                {
                    runs.Add(k.Spine.Run);
                    bands?.Add(k.Spine.Band);
                    lengths?.Add(k.Spine.Length);
                }
                else if (lengths != null && k.Spine.Length > lengths[i])
                    lengths[i] = k.Spine.Length;
            }
            return runs.Count;
        }

        /// <summary>OnTopHandoff's patrol branch. False: not a patroller (the skier rules go on). True: <paramref name="taken"/> says
        /// whether a carrier took it (false: the rider system releases it at the top).</summary>
        private bool TryPatrolHandoff(Entity creature, Entity topStation, List<Candidate> list, out bool taken)
        {
            taken = false;
            SkiPatrolSweepSystem patrol = SkiPatrolSweepSystem.Current;
            if (patrol == null || !patrol.IsOnPatrol(creature))
                return false;
            m_PatrolRuns.Clear();
            m_PatrolBands.Clear();
            m_PatrolLengths.Clear();
            m_PatrolCand.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                Spine s = list[i].Spine;
                int j = m_PatrolRuns.IndexOf(s.Run);
                if (j < 0)
                {
                    m_PatrolRuns.Add(s.Run);
                    m_PatrolBands.Add(s.Band);
                    m_PatrolLengths.Add(s.Length);
                    m_PatrolCand.Add(i);
                }
                else if (s.Length > m_PatrolLengths[j])
                {
                    m_PatrolLengths[j] = s.Length;
                    m_PatrolCand[j] = i;   // the trail's longest spine (a bowl: its longest fall line)
                }
            }
            if (m_PatrolRuns.Count == 0)
                return true;   // no open run at this top: released at the top
            int pick = patrol.PickTrail(creature, topStation, m_PatrolRuns, m_PatrolBands, m_PatrolLengths);
            bool sweep = pick >= 0;
            if (!sweep)
            {
                // everything here is swept or taken: a plain descent; on the run toward a lift whose top still has a trail left for nobody
                // (the lap at its end goes up there), else the first open run
                m_PatrolBottoms.Clear();
                for (int j = 0; j < m_PatrolRuns.Count; j++)
                    m_PatrolBottoms.Add(PatrolBottomOf(list[m_PatrolCand[j]].Spine));
                pick = patrol.PlainDescent(creature, m_PatrolBottoms);
                if (pick < 0 || pick >= m_PatrolRuns.Count)
                    pick = 0;
            }
            taken = StartPatrol(creature, topStation, list[m_PatrolCand[pick]]);
            if (!taken)
                patrol.DropClaim(creature);   // the carrier did not take it: the trail goes back to the pool
            else if (sweep)
                m_PatrolStarts++;
            else
                m_PatrolDescents++;
            return true;
        }

        /// <summary>The lift base a spine's end leads to, as DecideOwn reads it at the bottom (the graph's lift base, else its lift
        /// run-out; before the first graph the nearest base). Entity.Null: none.</summary>
        private Entity PatrolBottomOf(Spine sp)
        {
            RunGraph g = m_Graph;
            int gi = g != null ? sp.Graph : -1;
            if (gi < 0)
            {
                if (sp.U.Pos == null)
                    return Entity.Null;
                sp.U.Sample(sp.Length, out float2 end, out _, out _);
                return NearestBase(end);
            }
            RunExit lift = g.First(gi, RunExitKind.LiftBase);
            if (lift.Kind == RunExitKind.None)
                lift = g.First(gi, RunExitKind.LiftRunOut);
            return lift.Kind != RunExitKind.None && lift.Target < m_GraphLiftBase.Count && Live(m_GraphLiftBase[lift.Target])
                ? m_GraphLiftBase[lift.Target] : Entity.Null;
        }

        /// <summary>A patroller's carrier on this candidate: the expert's line on skis, at the sweep pace (the run-start block of OnTopHandoff
        /// with the patrol line). False when the handoff seated nobody (the carrier is deleted empty).</summary>
        private bool StartPatrol(Entity creature, Entity topStation, Candidate cand)
        {
            EntityManager em = EntityManager;
            ReadSkill(creature, out uint hash, out _, out _, out _);
            int skill = SkiAbilityRules.SkillMax;
            SkiLine baseLine = SkiCarrierRules.LineFor(SkiAbilityRules.TierOf(skill), hash);
            baseLine.Board = SkiCarrierRules.BoardNone;   // patrollers ski (the gear: skis and poles)
            baseLine.SpeedMps = PatrolSweepRules.SweepSpeedMps;
            Spine sp = cand.Spine;
            Transform composed = SkiRiderSystem.Compose(em, creature);
            sp.U.Sample(cand.SEntry, out float2 entry, out float2 tangent, out _);
            var path = new SkiPath
            {
                SStart = cand.SEntry,
                SEnd = sp.Length,
                GlideFrom = composed.m_Position.xz,
                GlideLen = math.max(1f, math.distance(composed.m_Position.xz, entry)),
            };
            SkiLine line = SkiCarrierRules.FitToRun(baseLine, sp.UsableRef);
            float2 dir = math.normalizesafe(entry - composed.m_Position.xz, tangent);
            var pose = new Transform(composed.m_Position, quaternion.LookRotationSafe(new float3(dir.x, 0f, dir.y), math.up()));
            Entity carrier = CreateCarrier(sp.Run, pose, skill);
            if (!m_Riders.HandOff(creature, carrier, float3.zero, SkiStance.ActivityFor(line.Board)))
            {
                em.AddComponent<Game.Common.Deleted>(carrier);   // empty: HandOff seated nobody on it
                return false;
            }
            m_States.Add(new CarrierState
            {
                Carrier = carrier, Body = creature, Run = sp.Run, Gear = CreateGear(pose, line), Poles = CreatePoles(pose, line),
                Slice = sp.Slice, SpineId = sp.Id, Skill = skill,
                S = path.Begin, Path = path, Line = line, LastPos = composed.m_Position, LastUp = math.up(),
                Prev1 = composed.m_Position.xz, Prev2 = composed.m_Position.xz,
                StepOffM = m_Riders.StepOffM(topStation, composed.m_Position),
            });
            m_Started++;
            return true;
        }

        /// <summary>DecideOwn's patrol branch: true = another lap for this patroller (the sweep marked its trail and wants the trail at the
        /// top of the lift at <paramref name="bottom"/>). False for every other skier.</summary>
        private bool PatrolAtEnd(Entity body, Entity run, Entity bottom, bool accepts)
        {
            SkiPatrolSweepSystem patrol = SkiPatrolSweepSystem.Current;
            return patrol != null && patrol.IsOnPatrol(body) && patrol.NoteTrailEnd(body, run, bottom, accepts);
        }

        /// <summary>Bridge / log: sweep starts and plain descents this session.</summary>
        internal string PatrolCountsJson() => $"\"sweepStarts\":{m_PatrolStarts},\"descents\":{m_PatrolDescents}";
    }
}
