// The ski patrol sweep at closing (1.1 T319, DECISIONS 751 / 757, docs/research/1.1/R18-PATROL-REPORT.md). At each ski area's closing the
// citizens who work the area's patrol jobs ride up after the last skier and ski the last run down each open trail. Pure rules:
// PatrolSweepRules.cs (tests/LiftBatch PS-*). Custody: SkiRiderSystem.Patrol.cs (the line), SkiCarrierSystem.Patrol.cs (the trail).
//   call     in the Call phase (CallLeadHours before the closing), once per area and day: the patrol jobs P (SignJobs of the area's live,
//            active patrol buildings), the lifts of the area whose tops offer open trails (SkiLiftChargeSystem's sign of the lift,
//            SkiRiderSystem.PatrolLiftOpen, SkiCarrierSystem.CopyOpenRunsAt), the carrier's staff on duty (PatrolSweepRules.OnDuty), the P
//            lowest ranks, spread over the lifts (Spread). Each patroller gets the vanilla clock-out and one vanilla trip: TravelPurpose
//            Working removed (WorkerSystem's shift-end write, WorkerSystem.cs:245-248 1.7.0f1) and one TripNeeded (Leisure, priority 128) to
//            the road lodge or the Welcome Sign nearest the lift's base (never the carrier itself). The spike's proof that job, home and pay
//            stay is the report's section 2; the bridge op `patrol read` counts the Worker rows kept.
//   take     a patroller's creature walking within InterceptRadiusM of that target goes into its lift's line (TakePatroller), hidden until
//            BoardAt (past the closing, later by the longest other ride to the same trails).
//   sweep    at a top the carrier asks PickTrail (the hardest unswept open trail there); near the trail's end NoteTrailEnd marks it swept
//            and answers the lap question. The trail reads as swept for the rest of the day (IsSwept, the bridge, the log).
//   watch    a patroller not taken by the closing + BoardWindowHours is let go (its vanilla trip goes on: it reaches the building and vanilla
//            sends it back to work or home); one still in line then is released at its station. A patroller off every vehicle is done.
//   day      the Before phase (the morning) resets the area. One summary line per area and day when its sweep ends.
// Phase: Modification4B, BEFORE SkiRiderSystem (Mod.cs): the line seat (Board) is the custody core's structural write and lands in the
// phase of the arrival intercept. Main thread, EntityManager, one pass per PassFrames simulation frames; the call (a structural change per
// patroller) runs once per area and day. Nothing is saved: a load forgets the day (an adopted patroller is a plain non-day rider).
// LOG DISCIPLINE: "Patrol" lines: armed per load, one [call] line per area and day (or the reason there is none), one [sweep] summary per
// area and day, an EXCEPTION line that stops the system for the load.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Game;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiPatrolSweepSystem : GameSystemBase
    {
        private const int PassFrames = 64;

        /// <summary>The live instance for the carrier hooks. Null before OnCreate and after OnDestroy.</summary>
        internal static SkiPatrolSweepSystem Current { get; private set; }

        private enum Stage : byte { Called = 0, Taken = 1, Done = 2, Lost = 3 }

        private sealed class Patroller
        {
            public Entity Citizen, Body, Sign, Carrier, Base, Target, Trail;
            public uint BoardAt;
            public Stage Stage;
            public int Swept;
            public bool HadHome;   // the household rented a home at the call (the bridge's "home kept")
            public string Why;     // Lost / Done reason (the bridge)
        }

        private sealed class Area
        {
            public Entity Sign, Carrier;
            public bool Called, Summarized;
            public int Jobs, OnDuty, Sent, Lifts, OpenTrails;
            public uint Closing, BoardEnd, SweepEnd;
            public double CloseHour;
            public string Skip;
        }

        private sealed class TrailDay
        {
            public Entity Sign, Top;
            public PatrolTrailState State;
            public Entity By;          // the citizen who swept or holds it
            public uint SweptAt;
        }

        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private SkiDaySystem m_SkiDays;
        private SkiResortAttractivenessSystem m_Attraction;
        private SkiPrefabCatalogSystem m_Catalog;
        private SkiLiftChargeSystem m_Charge;
        private SkiRiderSystem m_Riders;
        private SkiCarrierSystem m_Carriers;

        private bool m_Armed, m_Disabled;
        private uint m_LastPass;
        private double m_CostMaxMs, m_CallMaxMs;
        private int m_Calls, m_Sent, m_TakenTotal, m_SweptTotal, m_Lost;

        private readonly Dictionary<Entity, Area> m_Areas = new Dictionary<Entity, Area>();
        private readonly Dictionary<Entity, Patroller> m_ByCitizen = new Dictionary<Entity, Patroller>();
        private readonly Dictionary<Entity, Patroller> m_ByCreature = new Dictionary<Entity, Patroller>();
        private readonly Dictionary<Entity, TrailDay> m_Trails = new Dictionary<Entity, TrailDay>();
        private readonly Dictionary<Entity, Entity> m_TopOfBase = new Dictionary<Entity, Entity>();
        private readonly List<Entity> m_Signs = new List<Entity>(8), m_Bases = new List<Entity>(16), m_Tops = new List<Entity>(16);
        private readonly List<Entity> m_Buildings = new List<Entity>(32), m_LinkSigns = new List<Entity>(32), m_Runs = new List<Entity>(16);
        private readonly List<Patroller> m_Scratch = new List<Patroller>(16);
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_Lodges = new List<SkiResortAttractivenessSystem.LodgeInfo>(8);
        private readonly List<PatrolTrailState> m_StateScratch = new List<PatrolTrailState>(16);
        private readonly List<int> m_IdScratch = new List<int>(16);

        protected override void OnCreate()
        {
            base.OnCreate();
            Current = this;
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Attraction = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Charge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Carriers = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
        }

        protected override void OnDestroy()
        {
            if (Current == this)
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Forget();
            m_Disabled = false;
            m_Armed = mode == GameMode.Game;
            m_LastPass = 0;
            m_CostMaxMs = m_CallMaxMs = 0.0;
            m_Calls = m_Sent = m_TakenTotal = m_SweptTotal = m_Lost = 0;
            if (m_Armed)
                Mod.Log.Info("Patrol [armed]: the sweep calls the on-duty patrol staff " +
                             $"{PatrolSweepRules.CallLeadHours:0.##} h before each area's closing; the day state is memory only");
        }

        private void Forget()
        {
            m_Areas.Clear();
            m_ByCitizen.Clear();
            m_ByCreature.Clear();
            m_Trails.Clear();
            m_TopOfBase.Clear();
        }

        protected override void OnUpdate()
        {
            if (!m_Armed || m_Disabled)
                return;
            uint now = m_Simulation.frameIndex;
            if (m_LastPass != 0 && unchecked(now - m_LastPass) < PassFrames)
                return;
            m_LastPass = now == 0 ? 1u : now;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                Pass(now);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! {nameof(SkiPatrolSweepSystem)} EXCEPTION — the patrol sweep is off until the next load; patrollers in custody " +
                              $"finish as plain riders:\n{e}");
                Forget();
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            if (ms > m_CostMaxMs)
                m_CostMaxMs = ms;
        }

        // ================================================================ the pass

        private void Pass(uint now)
        {
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            m_SkiDays.CopyAreaSigns(m_Signs);
            foreach (Entity sign in m_Signs)
            {
                bool night = m_SkiDays.TryNightRunOpen(sign, out bool n) && n;
                double close = SkiDayRules.CloseHourOf(night);
                PatrolPhase phase = PatrolSweepRules.PhaseOf(hour, close);
                if (!m_Areas.TryGetValue(sign, out Area area))
                    m_Areas[sign] = area = new Area { Sign = sign };
                if (phase == PatrolPhase.Before)
                {
                    if (area.Called || area.Skip != null)
                        ResetArea(area);
                    continue;
                }
                if (phase == PatrolPhase.Call && !area.Called && area.Skip == null)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    Call(area, close, night, now);
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    if (ms > m_CallMaxMs)
                        m_CallMaxMs = ms;
                }
                if (phase == PatrolPhase.Done && area.Called && !area.Summarized)
                    Summarize(area, now);
            }
            Watch(now);
        }

        private void ResetArea(Area area)
        {
            m_Scratch.Clear();
            foreach (Patroller p in m_ByCitizen.Values)
                if (p.Sign == area.Sign)
                    m_Scratch.Add(p);
            foreach (Patroller p in m_Scratch)
            {
                m_ByCitizen.Remove(p.Citizen);
                if (p.Body != Entity.Null)
                    m_ByCreature.Remove(p.Body);
            }
            var gone = new List<Entity>();
            foreach (KeyValuePair<Entity, TrailDay> kv in m_Trails)
                if (kv.Value.Sign == area.Sign)
                    gone.Add(kv.Key);
            foreach (Entity e in gone)
                m_Trails.Remove(e);
            m_Areas[area.Sign] = new Area { Sign = area.Sign };
        }

        // ================================================================ the call

        private void Call(Area area, double closeHour, bool night, uint now)
        {
            area.Called = true;
            area.CloseHour = closeHour;
            EntityManager em = EntityManager;
            Entity sign = area.Sign;
            if (!SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, night, out uint closing))
            {
                SkipArea(area, "outside the claim hours");
                return;
            }
            area.Closing = closing;
            area.BoardEnd = closing + PatrolSweepRules.Frames(PatrolSweepRules.BoardWindowHours);
            area.SweepEnd = closing + PatrolSweepRules.Frames(PatrolSweepRules.SweepWindowHours);
            area.Jobs = PatrolJobsOf(sign);
            if (area.Jobs <= 0)
            {
                SkipArea(area, "no active patrol building");
                return;
            }
            area.Carrier = m_Attraction.CarrierOf(sign);
            if (area.Carrier == Entity.Null || !em.Exists(area.Carrier) || !em.HasBuffer<Employee>(area.Carrier))
            {
                SkipArea(area, "no staff carrier");
                return;
            }
            // The lifts of this area that take riders now, and the open trails at their tops.
            m_Riders.CopyLiftPairs(m_Bases, m_Tops);
            var lifts = new List<int>();
            var trailsAt = new List<int>();
            var runsAt = new List<List<Entity>>();
            for (int i = 0; i < m_Bases.Count; i++)
            {
                m_TopOfBase[m_Bases[i]] = m_Tops[i];
                if (!m_Charge.TryGetLift(m_Bases[i], m_Tops[i], out SkiLiftChargeSystem.LiftCharge charge) || charge.Sign != sign ||
                    !m_Riders.PatrolLiftOpen(m_Bases[i]))
                    continue;
                var runs = new List<Entity>();
                m_Carriers.CopyOpenRunsAt(m_Tops[i], runs);
                lifts.Add(i);
                trailsAt.Add(runs.Count);
                runsAt.Add(runs);
                foreach (Entity run in runs)
                    if (!m_Trails.ContainsKey(run))
                        m_Trails[run] = new TrailDay { Sign = sign, Top = m_Tops[i], State = PatrolTrailState.Unswept };
            }
            area.Lifts = lifts.Count;
            area.OpenTrails = CountTrails(sign);
            if (area.OpenTrails == 0)
            {
                SkipArea(area, lifts.Count == 0 ? "no lift takes riders" : "no open trail at a lift top");
                return;
            }
            // The carrier's staff on duty, ranked.
            var staff = new List<Entity>();
            var ranks = new List<uint>();
            var ids = new List<int>();
            // copied first: SendOut's structural changes below invalidate the buffer
            DynamicBuffer<Employee> employees = em.GetBuffer<Employee>(area.Carrier, true);
            int staffCount = employees.Length;
            var workers = new List<Entity>(staffCount);
            for (int i = 0; i < staffCount; i++)
                workers.Add(employees[i].m_Worker);
            foreach (Entity c in workers)
            {
                if (!OnDuty(c, area.Carrier, out ushort seed))
                    continue;
                staff.Add(c);
                ranks.Add(PatrolSweepRules.RankOf(seed));
                ids.Add(c.Index);
            }
            area.OnDuty = staff.Count;
            var picked = new List<int>();
            PatrolSweepRules.Pick(ranks, ids, area.Jobs, picked);
            if (picked.Count == 0)
            {
                SkipArea(area, $"none of the {staffCount} staff is on duty");
                return;
            }
            int[] perLift = new int[lifts.Count];
            PatrolSweepRules.Spread(trailsAt, picked.Count, perLift);
            int next = 0;
            var log = new StringBuilder();
            for (int k = 0; k < lifts.Count; k++)
            {
                if (perLift[k] == 0)
                    continue;
                Entity b = m_Bases[lifts[k]];
                Entity target = TargetNear(sign, area.Carrier, b);
                if (target == Entity.Null)
                {
                    log.Append($" lift {b.Index}: no road lodge or sign to walk to;");
                    continue;
                }
                uint boardAt = PatrolSweepRules.BoardAt(closing, m_Riders.RideFramesAtBase(b), LongestOtherRide(k, lifts, runsAt));
                int sent = 0;
                for (int j = 0; j < perLift[k] && next < picked.Count; j++)
                {
                    Entity citizen = staff[picked[next++]];
                    if (!SendOut(citizen, target))
                        continue;
                    m_ByCitizen[citizen] = new Patroller
                    {
                        Citizen = citizen, Sign = sign, Carrier = area.Carrier, Base = b, Target = target, BoardAt = boardAt,
                        Stage = Stage.Called, HadHome = HasHome(citizen),
                    };
                    sent++;
                }
                area.Sent += sent;
                log.Append($" lift {b.Index} ({trailsAt[k]} open trails): {sent} to {Name(target)}, boarding from " +
                           $"{ClockOf(now, boardAt)};");
            }
            m_Calls++;
            m_Sent += area.Sent;
            Mod.Log.Info($"Patrol [call] area {Name(sign)}: {area.Jobs} patrol jobs on {Name(area.Carrier)}, {area.OnDuty} of " +
                         $"{staffCount} staff on duty, {area.Sent} called; {area.OpenTrails} open trails at {area.Lifts} lift tops; closing " +
                         $"{ClockOf(now, closing)};{log} at frame {now}");
        }

        private void SkipArea(Area area, string why)
        {
            area.Skip = why;
            area.Summarized = true;
            Mod.Log.Info($"Patrol [call] area {Name(area.Sign)}: no sweep today ({why})");
        }

        /// <summary>The SignJobs of the area's live, active patrol buildings (a destroyed or Inactive one carries no jobs, MountainJobsSystem).</summary>
        private int PatrolJobsOf(Entity sign)
        {
            EntityManager em = EntityManager;
            m_Attraction.CopyTopLevelLinks(m_Buildings, m_LinkSigns);
            IReadOnlyDictionary<Entity, PatrolDef> defs = m_Catalog.PatrolDefs;
            int jobs = 0;
            for (int i = 0; i < m_Buildings.Count; i++)
            {
                Entity b = m_Buildings[i];
                if (m_LinkSigns[i] != sign || !em.Exists(b) || em.HasComponent<Deleted>(b) || em.HasComponent<Temp>(b) ||
                    em.HasComponent<Destroyed>(b) || !em.TryGetComponent(b, out PrefabRef pr) || !defs.TryGetValue(pr.m_Prefab, out PatrolDef def))
                    continue;
                if (em.TryGetComponent(b, out Building bld) && BuildingUtils.CheckOption(bld, BuildingOption.Inactive))
                    continue;
                jobs += Math.Max(0, def.SignJobs);
            }
            return jobs;
        }

        /// <summary>PatrolSweepRules.OnDuty from the citizen's components; <paramref name="seed"/> = Citizen.m_PseudoRandom.</summary>
        private bool OnDuty(Entity c, Entity carrier, out ushort seed)
        {
            seed = 0;
            EntityManager em = EntityManager;
            if (c == Entity.Null || !em.Exists(c) || em.HasComponent<Deleted>(c) || !em.TryGetComponent(c, out Citizen citizen) ||
                m_ByCitizen.ContainsKey(c))
                return false;
            seed = citizen.m_PseudoRandom;
            Entity household = em.TryGetComponent(c, out HouseholdMember hm) ? hm.m_Household : Entity.Null;
            var s = new PatrolSweepRules.Staff
            {
                WorksHere = em.TryGetComponent(c, out Worker w) && w.m_Workplace == carrier,
                AtWorkplace = em.TryGetComponent(c, out CurrentBuilding cb) && cb.m_CurrentBuilding == carrier,
                Working = em.TryGetComponent(c, out TravelPurpose tp) && tp.m_Purpose == Purpose.Working,
                Engaged = em.HasComponent<EngagedInActivity>(c),
                Sick = em.HasComponent<HealthProblem>(c),
                HasLeisure = em.HasComponent<Leisure>(c),
                InMeeting = em.HasComponent<AttendingMeeting>(c),
                MovingAway = (citizen.m_State & CitizenFlags.MovingAwayReachOC) != 0 ||
                             (household != Entity.Null && em.HasComponent<Game.Agents.MovingAway>(household)),
                HasHousehold = household != Entity.Null,
                BuysResource = em.HasComponent<ResourceBuyer>(c),
                TripsQueued = em.TryGetBuffer(c, true, out DynamicBuffer<TripNeeded> trips) ? trips.Length : -1,
            };
            return s.TripsQueued >= 0 && PatrolSweepRules.OnDuty(s);
        }

        /// <summary>The clock-out and the trip (the only writes on the citizen): TravelPurpose Working removed, one TripNeeded (Leisure)
        /// to <paramref name="target"/>. False when the citizen changed since OnDuty.</summary>
        private bool SendOut(Entity citizen, Entity target)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetComponent(citizen, out TravelPurpose tp) || tp.m_Purpose != Purpose.Working ||
                !em.TryGetBuffer(citizen, false, out DynamicBuffer<TripNeeded> trips) || trips.Length != 0)
                return false;
            trips.Add(new TripNeeded { m_TargetAgent = target, m_Purpose = Purpose.Leisure, m_Priority = PatrolSweepRules.TripPriority });
            em.RemoveComponent<TravelPurpose>(citizen);
            return true;
        }

        /// <summary>The household rents a home (the bridge's "home kept" compares it with the call).</summary>
        private bool HasHome(Entity citizen)
        {
            EntityManager em = EntityManager;
            return em.TryGetComponent(citizen, out HouseholdMember hm) && hm.m_Household != Entity.Null &&
                   em.HasComponent<PropertyRenter>(hm.m_Household);
        }

        /// <summary>The walk target at a lift's base: the nearest active road lodge of the area or its Welcome Sign, never the carrier the
        /// staff is inside (a trip to its own building goes nowhere). Null when neither exists.</summary>
        private Entity TargetNear(Entity sign, Entity carrier, Entity baseStation)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetComponent(baseStation, out Transform bt))
                return Entity.Null;
            Entity best = Entity.Null;
            float bestD = float.MaxValue;
            void Consider(Entity e)
            {
                if (e == Entity.Null || e == carrier || !em.Exists(e) || em.HasComponent<Deleted>(e) || em.HasComponent<Destroyed>(e) ||
                    !em.TryGetComponent(e, out Transform t))
                    return;
                float d = math.distance(t.m_Position.xz, bt.m_Position.xz);
                if (d < bestD)
                {
                    bestD = d;
                    best = e;
                }
            }
            m_Attraction.CopyActiveLodgeInfo(sign, m_Lodges);
            foreach (SkiResortAttractivenessSystem.LodgeInfo info in m_Lodges)
                if (info.HasRoad && !info.Merged)
                    Consider(info.Lodge);
            Consider(sign);
            return best;
        }

        /// <summary>The longest ride of the other planned lifts whose tops offer any trail lift <paramref name="k"/>'s top offers.</summary>
        private uint LongestOtherRide(int k, List<int> lifts, List<List<Entity>> runsAt)
        {
            uint longest = 0;
            for (int o = 0; o < lifts.Count; o++)
            {
                if (o == k)
                    continue;
                bool shares = false;
                foreach (Entity run in runsAt[o])
                    if (runsAt[k].Contains(run))
                    {
                        shares = true;
                        break;
                    }
                if (!shares)
                    continue;
                uint ride = m_Riders.RideFramesAtBase(m_Bases[lifts[o]]);
                if (ride > longest)
                    longest = ride;
            }
            return longest;
        }

        private int CountTrails(Entity sign)
        {
            int n = 0;
            foreach (TrailDay t in m_Trails.Values)
                if (t.Sign == sign && t.State != PatrolTrailState.Closed)
                    n++;
            return n;
        }

        // ================================================================ the watch

        private void Watch(uint now)
        {
            if (m_ByCitizen.Count == 0)
                return;
            EntityManager em = EntityManager;
            m_Scratch.Clear();
            m_Scratch.AddRange(m_ByCitizen.Values);
            foreach (Patroller p in m_Scratch)
            {
                if (p.Stage == Stage.Done || p.Stage == Stage.Lost)
                    continue;
                m_Areas.TryGetValue(p.Sign, out Area area);
                uint boardEnd = area != null ? area.BoardEnd : now;
                if (p.Stage == Stage.Called)
                {
                    if (TryTake(p, now))
                        continue;
                    if (SkiLiftDayRules.AtOrAfter(now, boardEnd))
                        Finish(p, Stage.Lost, "not at the lift by the board window (its trip goes on as vanilla's)");
                    continue;
                }
                // Taken: in custody until it is off every vehicle
                Entity c = p.Body;
                if (c == Entity.Null || !em.Exists(c) || em.HasComponent<Deleted>(c))
                {
                    Finish(p, Stage.Lost, "creature gone");
                    continue;
                }
                if (!em.HasComponent<CurrentVehicle>(c))
                {
                    Finish(p, Stage.Done, p.Swept > 0 ? "released after the sweep" : "released");
                    continue;
                }
                if (SkiLiftDayRules.AtOrAfter(now, boardEnd) && m_Riders.PatrolInLine(c) && m_Riders.ReleasePatroller(c))
                    Finish(p, Stage.Done, "still in line at the board window (lift held or closed)");
            }
        }

        /// <summary>The arrival: the patroller's creature walks, spawned and on no vehicle, toward its target and is within the intercept
        /// radius of it.</summary>
        private bool TryTake(Patroller p, uint now)
        {
            EntityManager em = EntityManager;
            if (!em.Exists(p.Citizen) || !em.TryGetComponent(p.Citizen, out CurrentTransport ct))
                return false;
            Entity c = ct.m_CurrentTransport;
            if (c == Entity.Null || !em.Exists(c) || em.HasComponent<Deleted>(c) || !em.HasComponent<Game.Creatures.Resident>(c) ||
                !em.HasComponent<HumanCurrentLane>(c) || em.HasComponent<CurrentVehicle>(c) || em.HasComponent<Unspawned>(c) ||
                !em.TryGetComponent(c, out Target target) || target.m_Target != p.Target ||
                !em.TryGetComponent(c, out Transform ct2) || !em.TryGetComponent(p.Target, out Transform tt))
                return false;
            if (math.distance(ct2.m_Position.xz, tt.m_Position.xz) > SkiLiftDayRules.InterceptRadiusM)
                return false;
            if (!m_Riders.TakePatroller(c, p.Base, p.BoardAt))
                return false;
            p.Body = c;
            p.Stage = Stage.Taken;
            m_ByCreature[c] = p;
            m_TakenTotal++;
            return true;
        }

        private void Finish(Patroller p, Stage stage, string why)
        {
            if (p.Trail != Entity.Null && m_Trails.TryGetValue(p.Trail, out TrailDay t) && t.State == PatrolTrailState.Claimed)
            {
                t.State = PatrolTrailState.Unswept;   // it never reached the trail's end: back to the pool
                t.By = Entity.Null;
            }
            p.Trail = Entity.Null;
            p.Stage = stage;
            p.Why = why;
            if (stage == Stage.Lost)
                m_Lost++;
            if (p.Body != Entity.Null)
                m_ByCreature.Remove(p.Body);
        }

        private void Summarize(Area area, uint now)
        {
            area.Summarized = true;
            int swept = 0, unswept = 0, closed = 0, patrollers = 0, done = 0, lost = 0;
            foreach (TrailDay t in m_Trails.Values)
            {
                if (t.Sign != area.Sign)
                    continue;
                if (t.State == PatrolTrailState.Swept)
                    swept++;
                else if (t.State == PatrolTrailState.Closed)
                    closed++;
                else
                    unswept++;
            }
            foreach (Patroller p in m_ByCitizen.Values)
            {
                if (p.Sign != area.Sign)
                    continue;
                patrollers++;
                if (p.Stage == Stage.Done)
                    done++;
                else if (p.Stage == Stage.Lost)
                    lost++;
            }
            Mod.Log.Info($"Patrol [sweep] area {Name(area.Sign)}: {swept} of {swept + unswept} open trails swept ({closed} closed since the call, " +
                         $"not swept) by {patrollers} patrollers ({done} done, {lost} never reached the lift); pass cost max {m_CostMaxMs:0.###} ms, " +
                         $"call max {m_CallMaxMs:0.###} ms at frame {now}");
        }

        // ================================================================ the carrier's questions (main thread)

        /// <summary>The creature is a patroller in custody (taken, not done).</summary>
        internal bool IsOnPatrol(Entity creature) =>
            !m_Disabled && m_ByCreature.TryGetValue(creature, out Patroller p) && p.Stage == Stage.Taken;

        /// <summary>The trail a patroller takes at <paramref name="top"/> (an index into the open runs there, the carrier's list): the hardest
        /// unswept one (NextTrail); claimed for it. Registered trails of this top that are not in the list are marked Closed. -1: none left
        /// (or the patroller swept its share).</summary>
        internal int PickTrail(Entity creature, Entity top, List<Entity> runs, List<sbyte> bands, List<float> lengths)
        {
            if (!m_ByCreature.TryGetValue(creature, out Patroller p) || p.Stage != Stage.Taken)
                return -1;
            foreach (TrailDay t in m_Trails.Values)
                if (t.Top == top && t.State == PatrolTrailState.Unswept && t.Sign == p.Sign)
                    t.State = PatrolTrailState.Closed;   // re-opened below when still in the open list
            m_StateScratch.Clear();
            m_IdScratch.Clear();
            for (int i = 0; i < runs.Count; i++)
            {
                if (!m_Trails.TryGetValue(runs[i], out TrailDay t))
                    m_Trails[runs[i]] = t = new TrailDay { Sign = p.Sign, Top = top, State = PatrolTrailState.Unswept };   // opened since the call
                else if (t.State == PatrolTrailState.Closed)
                    t.State = PatrolTrailState.Unswept;
                m_StateScratch.Add(t.State);
                m_IdScratch.Add(runs[i].Index);
            }
            if (p.Swept >= PatrolSweepRules.MaxTrailsPerPatroller)
                return -1;
            int pick = PatrolSweepRules.NextTrail(bands, lengths, m_IdScratch, m_StateScratch);
            if (pick < 0)
                return -1;
            TrailDay chosen = m_Trails[runs[pick]];
            chosen.State = PatrolTrailState.Claimed;
            chosen.By = p.Citizen;
            p.Trail = runs[pick];
            return pick;
        }

        /// <summary>The carrier could not take the patroller onto the picked trail: the claim is dropped.</summary>
        internal void DropClaim(Entity creature)
        {
            if (!m_ByCreature.TryGetValue(creature, out Patroller p) || p.Trail == Entity.Null)
                return;
            if (m_Trails.TryGetValue(p.Trail, out TrailDay t) && t.State == PatrolTrailState.Claimed)
            {
                t.State = PatrolTrailState.Unswept;
                t.By = Entity.Null;
            }
            p.Trail = Entity.Null;
        }

        /// <summary>Near a run's end: a patroller's claimed trail is swept now. True = another lap at <paramref name="bottom"/>
        /// (PatrolSweepRules.AnotherLap: an unswept open trail at that lift's top, the window open, its share not used up).</summary>
        internal bool NoteTrailEnd(Entity creature, Entity run, Entity bottom, bool accepts)
        {
            if (!m_ByCreature.TryGetValue(creature, out Patroller p) || p.Stage != Stage.Taken)
                return false;
            uint now = m_Simulation.frameIndex;
            if (run != Entity.Null && run == p.Trail && m_Trails.TryGetValue(run, out TrailDay t) && t.State == PatrolTrailState.Claimed)
            {
                t.State = PatrolTrailState.Swept;
                t.SweptAt = now;
                t.By = p.Citizen;
                p.Swept++;
                p.Trail = Entity.Null;
                m_SweptTotal++;
            }
            if (bottom == Entity.Null || !m_Areas.TryGetValue(p.Sign, out Area area) || !m_TopOfBase.TryGetValue(bottom, out Entity top))
                return false;
            bool unswept = false;
            m_Carriers.CopyOpenRunsAt(top, m_Runs);
            foreach (Entity r in m_Runs)
                if (!m_Trails.TryGetValue(r, out TrailDay td) || td.State == PatrolTrailState.Unswept || td.State == PatrolTrailState.Closed)
                {
                    unswept = true;
                    break;
                }
            return PatrolSweepRules.AnotherLap(p.Swept, now, area.SweepEnd, unswept, accepts);
        }

        /// <summary>The trail was swept today (memory only; false after a load or for an unknown trail).</summary>
        internal bool IsSwept(Entity run) => m_Trails.TryGetValue(run, out TrailDay t) && t.State == PatrolTrailState.Swept;

        // ================================================================ text

        private string Name(Entity e)
        {
            if (e == Entity.Null)
                return "none";
            return $"{e.Index}:{e.Version}";
        }

        /// <summary>The clock time of <paramref name="frame"/> (HH:mm), from now and the time of day.</summary>
        private string ClockOf(uint now, uint frame)
        {
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime) + (int)(frame - now) / SkiDayRules.FramesPerHour;
            hour = ((hour % 24.0) + 24.0) % 24.0;
            return string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}", (int)hour, (int)((hour - (int)hour) * 60.0));
        }

        // ================================================================ bridge (dev only)

        /// <summary>Bridge op `patrol read`: the day's areas, patrollers (with the job / home check) and trails, and the counters.</summary>
        public string DevRead()
        {
            EntityManager em = EntityManager;
            uint now = m_Simulation.frameIndex;
            var sb = new StringBuilder(1024);
            sb.Append("{\"armed\":").Append(m_Armed ? "true" : "false").Append(",\"disabled\":").Append(m_Disabled ? "true" : "false");
            sb.Append(",\"hour\":").Append(SkiDayRules.HourOf(m_Time.normalizedTime).ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(",\"areas\":[");
            bool first = true;
            foreach (Area a in m_Areas.Values)
            {
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"sign\":\"").Append(Name(a.Sign)).Append("\",\"carrier\":\"").Append(Name(a.Carrier)).Append('"')
                  .Append(",\"called\":").Append(a.Called ? "true" : "false")
                  .Append(",\"skip\":").Append(a.Skip == null ? "null" : "\"" + a.Skip + "\"")
                  .Append(",\"closeHour\":").Append(a.CloseHour.ToString("0.##", CultureInfo.InvariantCulture))
                  .Append(",\"jobs\":").Append(a.Jobs).Append(",\"onDuty\":").Append(a.OnDuty).Append(",\"sent\":").Append(a.Sent)
                  .Append(",\"lifts\":").Append(a.Lifts).Append(",\"openTrailsAtCall\":").Append(a.OpenTrails)
                  .Append(",\"closing\":").Append(a.Closing).Append(",\"sweepEnd\":").Append(a.SweepEnd).Append('}');
            }
            sb.Append("],\"patrollers\":[");
            first = true;
            int kept = 0, homes = 0;
            foreach (Patroller p in m_ByCitizen.Values)
            {
                bool worker = em.Exists(p.Citizen) && em.TryGetComponent(p.Citizen, out Worker w) && w.m_Workplace == p.Carrier;
                bool home = HasHome(p.Citizen);
                if (worker)
                    kept++;
                if (home || !p.HadHome)
                    homes++;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"citizen\":\"").Append(Name(p.Citizen)).Append("\",\"creature\":\"").Append(Name(p.Body))
                  .Append("\",\"stage\":\"").Append(p.Stage).Append("\",\"base\":\"").Append(Name(p.Base))
                  .Append("\",\"target\":\"").Append(Name(p.Target)).Append("\",\"trail\":\"").Append(Name(p.Trail))
                  .Append("\",\"swept\":").Append(p.Swept).Append(",\"boardAt\":").Append(p.BoardAt)
                  .Append(",\"workerKept\":").Append(worker ? "true" : "false")
                  .Append(",\"hadHome\":").Append(p.HadHome ? "true" : "false").Append(",\"home\":").Append(home ? "true" : "false")
                  .Append(",\"why\":").Append(p.Why == null ? "null" : "\"" + p.Why + "\"").Append('}');
            }
            sb.Append("],\"trails\":[");
            first = true;
            foreach (KeyValuePair<Entity, TrailDay> kv in m_Trails)
            {
                if (!first)
                    sb.Append(',');
                first = false;
                TrailDay t = kv.Value;
                sb.Append("{\"run\":\"").Append(Name(kv.Key)).Append("\",\"sign\":\"").Append(Name(t.Sign)).Append("\",\"top\":\"").Append(Name(t.Top))
                  .Append("\",\"state\":\"").Append(t.State).Append("\",\"by\":\"").Append(Name(t.By)).Append("\",\"sweptAt\":").Append(t.SweptAt)
                  .Append('}');
            }
            sb.Append("],\"workersKept\":").Append(kept).Append(",\"homesKept\":").Append(homes).Append(",\"called\":").Append(m_ByCitizen.Count)
              .Append(",\"calls\":").Append(m_Calls).Append(",\"sent\":").Append(m_Sent).Append(",\"taken\":").Append(m_TakenTotal)
              .Append(",\"swept\":").Append(m_SweptTotal).Append(",\"lost\":").Append(m_Lost)
              .Append(",\"costMaxMs\":").Append(m_CostMaxMs.ToString("0.####", CultureInfo.InvariantCulture))
              .Append(",\"callMaxMs\":").Append(m_CallMaxMs.ToString("0.####", CultureInfo.InvariantCulture))
              .Append(",\"riders\":{").Append(m_Riders.PatrolCountsJson()).Append("},\"carriers\":{").Append(m_Carriers.PatrolCountsJson())
              .Append("},\"frame\":").Append(now).Append('}');
            return sb.ToString();
        }
    }
}
