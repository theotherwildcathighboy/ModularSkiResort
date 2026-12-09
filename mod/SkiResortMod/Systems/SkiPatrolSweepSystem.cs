// The ski patrol sweep at closing (1.1 T319, DECISIONS 751 / 757, docs/research/1.1/R18-PATROL-REPORT.md, r20: R20-PATROL-REPORT.md). At
// each ski area's closing the citizens who work the area's patrol jobs ride up behind the last skier and ski the last run down each open
// trail. Pure rules: PatrolSweepRules.cs (tests/LiftBatch PS-*). Custody: SkiRiderSystem.Patrol.cs (the line), SkiCarrierSystem.Patrol.cs
// (the trail).
//   call     in the Call phase (PatrolSweepRules.CallHourOf: CallLeadHours before the area's first patrol boarding, set by its longest
//            ride), once per area and day, SLICED (r20, slot 13 FAIL 2): one unit of work per pass (the plan, one lift top's open runs,
//            the staff pick, one clock-out). The patrol jobs P (SignJobs of the area's live, active patrol buildings), the lifts of the
//            area whose tops offer open trails (SkiLiftChargeSystem's sign of the lift, SkiRiderSystem.PatrolLiftOpen,
//            SkiCarrierSystem.CopyOpenRunsAt), the carrier's staff on duty (PatrolSweepRules.OnDuty), the P lowest ranks, spread over the
//            lifts (Spread). Each patroller gets the vanilla clock-out and one vanilla trip: TravelPurpose Working removed (WorkerSystem's
//            shift-end write, WorkerSystem.cs:245-248 1.7.0f1) and one TripNeeded (Leisure, priority 128) to the road lodge or the Welcome
//            Sign nearest the lift's base (never the carrier itself). The spike's proof that job, home and pay stay is the r18 report's
//            section 2; the bridge op `patrol read` counts the Worker rows kept.
//   take     a patroller's creature walking within InterceptRadiusM of that target goes into its lift's line (TakePatroller), hidden until
//            its BoardAt (PatrolSweepRules: the sweep start less its shortest ride), then it boards ahead of the public line. One take
//            per pass.
//   sweep    at a top the carrier asks PickTrail (the hardest unswept open trail there); near the trail's end NoteTrailEnd marks it swept
//            and answers the lap question (the lap must end by the closing + LapEndHours). The trail reads as swept for the rest of the day.
//   watch    a patroller not taken by its LastBoard (the lap cap less its ride up) is let go (its vanilla trip goes on); one taken gets
//            its BoardEnd at the take (from the later of its BoardAt and the end of its hidden walk, r47) and, still in line then, leaves
//            through the line pass (ReleasePatroller marks it; the custody core releases it within its budget). A patroller off every
//            vehicle is done.
//   roster   (r47) the staff on duty first, then patrol staff called in from home (PatrolSweepRules.CalledIn): a night close calls after
//            every day shift's end. A called-in patroller gets the same one trip; it has no TravelPurpose to remove.
//   reach    (r54, r49 check: 0 of 6 swept on nights 1-2, a hidden walk of 5.2 game hours from the Welcome Sign to Lift 4's line) the call
//            also comes early enough for the longest walk from a planned lift's target to its loading point (PatrolSweepRules.CallHourFor,
//            planned from MaxWalkCallLeadHours before the closing; each lift's picks go at its own call, read again then); called-in staff nearest home first (HomeRank) and vanilla's car
//            reservation queued for them before their trips (AskCar: CitizenBehaviorSystem.GetCarReserveQueue, the WorkerSystem /
//            SkiDaySystem handshake; vanilla's job writes the CarKeeper). The watch samples each called trip (SampleTrip: home, walk, car,
//            taxi, transit) and drops a trip vanilla removed at home; a take that would stand in line only after LastBoard is refused.
//   day      the summary when nobody is out any more or at the closing + HardEndHours (the rest finish as plain riders); the Before
//            phase (ResetHour, 04:00) resets the area. r18 reset at midnight and summarized at the closing + 2 h: on Corwen (21:00
//            closing, Gully Express a 2.82 h ride) the patroller reached the top at 23:5x and was dropped mid-descent (slot 13 FAIL 1).
// Phase: Modification4B, BEFORE SkiRiderSystem (Mod.cs): the line seat (Board) is the custody core's structural write and lands in the
// phase of the arrival intercept. Main thread, EntityManager, one pass per PassFrames simulation frames, at most ONE structural write
// per pass (a clock-out or a take). The pass cost is measured; passes over PassBudgetMs are counted ([sweep] line, `patrol read`).
// Nothing is saved: a load forgets the day (an adopted patroller is a plain non-day rider).
// LOG DISCIPLINE: "Patrol" lines: armed per load, one [call] line per area and day (or the reason there is none), one [patroller] line per
// patroller and day (r54: called at, home distance, car asked, left, modes, at the target, walk, readyAt, boardEnd, LastBoard, the end),
// one [sweep] summary per area and day, an EXCEPTION line that stops the system for the load.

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
        /// <summary>The pass budget (ms): a pass above it is counted (r20: slot 13 measured 20.6-23.1 ms in one pass).</summary>
        internal const double PassBudgetMs = 1.0;

        /// <summary>The live instance for the carrier hooks. Null before OnCreate and after OnDestroy.</summary>
        internal static SkiPatrolSweepSystem Current { get; private set; }

        private enum Stage : byte { Called = 0, Taken = 1, Done = 2, Lost = 3 }

        /// <summary>r20: the call's slices, one per pass (Plan, then one lift top per pass, the staff pick, one clock-out per pass).</summary>
        private enum CallStep : byte { None = 0, Runs = 1, Staff = 2, Send = 3, Done = 4 }

        private sealed class Patroller
        {
            public Entity Citizen, Body, Sign, Carrier, Base, Target, Trail, Home;
            public uint BoardAt, BoardEnd, LastBoard, ReadyAt;   // BoardEnd: LastBoard while Called, set at the take (r47)
            public Stage Stage;
            public int Swept;
            public bool HadHome;   // the household rented a home at the call (the bridge's "home kept")
            public bool CalledIn;  // (r47) called in from home, not clocked out
            public string Why;     // Lost / Done reason (the bridge)
            // r54: the trip, for the per-patroller line ("Patrol [patroller]") and `patrol read`
            public uint SentAt, LeftAt, TakenAt;   // 0 = not yet
            public float HomeM, WalkM;             // home (or carrier) to the target; the target to the loading point (m)
            public PatrolSweepRules.TripMode Modes;
            public bool CarAsked;                  // vanilla's car reservation was queued before the trip (called in only)
            public int PassesSinceSend;
            public int DropSeen;                   // passes in a row the trip read as dropped (Lost at 2)
        }

        private struct Send
        {
            public Entity Citizen, Base, Target;
            public uint BoardAt, LastBoard;
            public bool CalledIn, CarAsked, Done;
            public float HomeM, WalkM;
            public double DueHour;   // r54: the lift's own call hour (CallHourFor with its walk); the send waits for it
        }

        private sealed class Area
        {
            public Entity Sign, Carrier;
            public bool Called, Summarized;
            public int Jobs, OnDuty, AtHome, Sent, Lifts, OpenTrails, Staff;
            public int NoLongerFree;   // r54: picks that were neither on duty nor free at home when their lift's call came
            public uint Closing, CallFrame, SweepStart, LapEnd, HardEnd;
            public double CloseHour, CallHour = double.NaN, PlanClose = double.NaN;
            public double NeedHour = double.NaN;   // r54: the earliest NeedHourOf of the planned lifts (NaN: none)
            public double BaseCallHour = double.NaN;   // r54: the r47 call (CallHourOf) for the [call] line
            public double LongestRideHours;        // r54: the planned longest ride (h), for each lift's own call
            public Entity NeedLift;                // r54: the lift that set it
            public float NeedWalkM;                // r54: its walk from the target to the loading point (m)
            public string Skip;
            // the sliced call (r20)
            public CallStep Step;
            public int NextLift, NextSend;
            public readonly List<Entity> Bases = new List<Entity>(8), Tops = new List<Entity>(8);
            public readonly List<int> Plan = new List<int>(8);                 // indices into Bases / Tops: the lifts that take riders
            public readonly List<List<Entity>> RunsAt = new List<List<Entity>>(8);
            public readonly List<Send> Sends = new List<Send>(4);
            public readonly StringBuilder Log = new StringBuilder();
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
        private CitizenBehaviorSystem m_Behavior;   // r54: vanilla's car reservation queue (GetCarReserveQueue, as SkiDaySystem uses it)

        private bool m_Armed, m_Disabled;
        private uint m_LastPass;
        private double m_CostMaxMs, m_CallMaxMs;
        private readonly double[] m_StepMaxMs = new double[5];   // r22: the slowest call slice by CallStep (None = the plan)
        private int m_PassesSinceLoad, m_CallsHeld;
        private int m_Calls, m_Sent, m_TakenTotal, m_SweptTotal, m_Lost, m_Passes, m_OverBudget;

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
        private readonly List<float> m_LenScratch = new List<float>(16);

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
            m_Behavior = World.GetOrCreateSystemManaged<CitizenBehaviorSystem>();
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
            Array.Clear(m_StepMaxMs, 0, m_StepMaxMs.Length);
            m_PassesSinceLoad = m_CallsHeld = 0;
            m_Calls = m_Sent = m_TakenTotal = m_SweptTotal = m_Lost = m_Passes = m_OverBudget = 0;
            if (m_Armed)
                Mod.Log.Info("Patrol [armed]: the sweep calls the on-duty patrol staff " +
                             $"{PatrolSweepRules.CallLeadHours:0.##} h before each area's first patrol boarding (at most " +
                             $"{PatrolSweepRules.MaxCallLeadHours:0.##} h before its closing), earlier when a line lies far from its walk target " +
                             $"(in line {PatrolSweepRules.ReadySlackHours:0.##} h before the last useful boarding after a {PatrolSweepRules.TripAllowanceHours:0.##} h " +
                             $"trip and the move at {PatrolSweepRules.PatrolMoveMps * 3.6f:0} km/h, at most {PatrolSweepRules.MaxWalkCallLeadHours:0.##} h before the closing); staff called in from home: " +
                             $"nearest home first, vanilla's car reservation before the trip; patrollers board ahead of the line; one [patroller] line " +
                             $"each; the day state is memory only and resets at {PatrolSweepRules.ResetHour:00}:00");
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
            m_Passes++;
            if (ms > PassBudgetMs)
                m_OverBudget++;
            if (ms > m_CostMaxMs)
                m_CostMaxMs = ms;
        }

        // ================================================================ the pass

        private void Pass(uint now)
        {
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            m_SkiDays.CopyAreaSigns(m_Signs);
            // one call slice per pass over all areas; r22: none in the first passes after a load (PatrolSweepRules.CallHeld)
            bool held = PatrolSweepRules.CallHeld(m_PassesSinceLoad++, s_PatrolWarmDone);
            bool heavy = held;
            foreach (Entity sign in m_Signs)
            {
                if (!m_Areas.TryGetValue(sign, out Area area))
                    m_Areas[sign] = area = new Area { Sign = sign };
                bool night = m_SkiDays.TryNightRunOpen(sign, out bool n) && n;
                double close = area.Called ? area.CloseHour : SkiDayRules.CloseHourOf(night);
                double callHour = area.Called ? area.CallHour : PlanCallHour(area, sign, hour, close);
                PatrolPhase phase = PatrolSweepRules.PhaseOf(hour, close, callHour);
                if (phase == PatrolPhase.Before)
                {
                    if (area.Called || area.Skip != null)
                    {
                        if (area.Called && !area.Summarized)
                            EndSweep(area, now, "the day's reset");
                        ResetArea(area);
                    }
                    continue;
                }
                bool waiting = area.Step == CallStep.Send && !SendDue(area, hour);   // r54: no lift's call due yet: no slice
                if (area.Skip == null && area.Step != CallStep.Done && (area.Called || phase == PatrolPhase.Call) && !heavy && !waiting)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    area.CallHour = callHour;
                    int step = (int)area.Step;
                    CallSlice(area, close, night, now, hour);
                    heavy = true;
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    if (ms > m_CallMaxMs)
                        m_CallMaxMs = ms;
                    if (step < m_StepMaxMs.Length && ms > m_StepMaxMs[step])
                        m_StepMaxMs[step] = ms;
                }
                else if (held && area.Skip == null && area.Step != CallStep.Done && (area.Called || phase == PatrolPhase.Call))
                    m_CallsHeld++;
                if (phase == PatrolPhase.Sweep && area.Called && area.Step == CallStep.Done && !area.Summarized &&
                    PatrolSweepRules.SweepOver(now, area.HardEnd, OutOf(area.Sign)))
                    EndSweep(area, now, "the sweep's hard end");
            }
            Watch(now);
        }

        /// <summary>The area's call hour (PatrolSweepRules.CallHourOf), planned once a day from MaxCallLeadHours before the closing (again
        /// when the closing moves: a night run opened or closed). Before that: the latest call hour (the phase reads Before anyway).</summary>
        private double PlanCallHour(Area area, Entity sign, double hour, double close)
        {
            if (!double.IsNaN(area.CallHour) && area.PlanClose == close)
                return area.CallHour;
            if (!(hour >= close - PatrolSweepRules.MaxWalkCallLeadHours) || hour >= close)
                return close - PatrolSweepRules.CallLeadHours;
            m_Riders.CopyLiftPairs(m_Bases, m_Tops);
            uint longest = 0;
            double need = double.NaN;
            Entity carrier = m_Attraction.CarrierOf(sign);
            area.NeedLift = Entity.Null;
            area.NeedWalkM = 0f;
            for (int i = 0; i < m_Bases.Count; i++)
            {
                if (!m_Charge.TryGetLift(m_Bases[i], m_Tops[i], out SkiLiftChargeSystem.LiftCharge charge) || charge.Sign != sign ||
                    !m_Riders.PatrolLiftOpen(m_Bases[i]))
                    continue;
                uint ride = m_Riders.RideFramesAtBase(m_Bases[i]);
                if (ride > longest)
                    longest = ride;
                // r54: the walk from this lift's trip target to its loading point, against its LastBoard (the closing + LapEndHours less
                // the shortest ride)
                float walk = WalkToLineM(sign, carrier, m_Bases[i], out _);
                if (float.IsNaN(walk))
                    continue;
                double lastBoard = close + PatrolSweepRules.LapEndHours - m_Riders.ShortestRideFramesAt(m_Bases[i]) / SkiDayRules.FramesPerHour;
                double n = PatrolSweepRules.NeedHourOf(lastBoard, walk);
                if (!double.IsNaN(n) && (double.IsNaN(need) || n < need))
                {
                    need = n;
                    area.NeedLift = m_Bases[i];
                    area.NeedWalkM = walk;
                }
            }
            area.PlanClose = close;
            area.NeedHour = need;
            area.BaseCallHour = PatrolSweepRules.CallHourOf(close, longest / SkiDayRules.FramesPerHour);
            area.LongestRideHours = longest / SkiDayRules.FramesPerHour;
            area.CallHour = PatrolSweepRules.CallHourFor(close, longest / SkiDayRules.FramesPerHour, need);
            return area.CallHour;
        }

        /// <summary>(r54) The hidden walk (m) from the trip target of the lift at <paramref name="baseStation"/> (TargetNear) to its loading
        /// point; NaN when there is no target.</summary>
        private float WalkToLineM(Entity sign, Entity carrier, Entity baseStation, out Entity target)
        {
            target = TargetNear(sign, carrier, baseStation);
            if (target == Entity.Null || !EntityManager.TryGetComponent(target, out Transform tt))
                return float.NaN;
            return math.distance(tt.m_Position.xz, m_Riders.PatrolLoadPoint(baseStation).xz);
        }

        /// <summary>The area's patrollers still out (called or taken).</summary>
        private int OutOf(Entity sign)
        {
            int n = 0;
            foreach (Patroller p in m_ByCitizen.Values)
                if (p.Sign == sign && (p.Stage == Stage.Called || p.Stage == Stage.Taken))
                    n++;
            return n;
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

        /// <summary>The sweep ends for the area: every patroller still out finishes (one in line leaves through the line pass, one on a
        /// chair or a ski carrier rides on as a plain rider, one not taken goes on with its vanilla trip), then the summary.</summary>
        private void EndSweep(Area area, uint now, string why)
        {
            m_Scratch.Clear();
            foreach (Patroller p in m_ByCitizen.Values)
                if (p.Sign == area.Sign && (p.Stage == Stage.Called || p.Stage == Stage.Taken))
                    m_Scratch.Add(p);
            foreach (Patroller p in m_Scratch)
            {
                if (p.Stage == Stage.Called)
                {
                    Finish(p, Stage.Lost, "not at the lift by " + why);
                    continue;
                }
                if (!(m_Riders.PatrolInLine(p.Body) && m_Riders.ReleasePatroller(p.Body)))
                    m_Riders.EndPatrol(p.Body);
                Finish(p, Stage.Done, "still out at " + why + " (a plain rider from then)");
            }
            Summarize(area, now, m_Scratch.Count == 0);
        }

        // ================================================================ the call (sliced, r20)

        /// <summary>One slice of the area's call (CallStep): the plan, one lift top's open runs, the staff pick, one clock-out.</summary>
        private void CallSlice(Area area, double closeHour, bool night, uint now, double hour)
        {
            switch (area.Step)
            {
                case CallStep.None: CallPlan(area, closeHour, night, now); break;
                case CallStep.Runs: CallRuns(area); break;
                case CallStep.Staff: CallStaff(area, now, hour); break;
                case CallStep.Send: CallSend(area, now, hour); break;
            }
        }

        private void CallPlan(Area area, double closeHour, bool night, uint now)
        {
            area.Called = true;
            area.CloseHour = closeHour;
            area.CallFrame = now;
            area.Step = CallStep.Runs;
            EntityManager em = EntityManager;
            Entity sign = area.Sign;
            if (!SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, night, out uint closing))
            {
                SkipArea(area, "outside the claim hours");
                return;
            }
            area.Closing = closing;
            area.LapEnd = closing + PatrolSweepRules.Frames(PatrolSweepRules.LapEndHours);
            area.HardEnd = closing + PatrolSweepRules.Frames(PatrolSweepRules.HardEndHours);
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
            // The lifts of this area that take riders now; their tops' open runs come one per pass (CallRuns).
            m_Riders.CopyLiftPairs(area.Bases, area.Tops);
            for (int i = 0; i < area.Bases.Count; i++)
            {
                m_TopOfBase[area.Bases[i]] = area.Tops[i];
                if (m_Charge.TryGetLift(area.Bases[i], area.Tops[i], out SkiLiftChargeSystem.LiftCharge charge) && charge.Sign == sign &&
                    m_Riders.PatrolLiftOpen(area.Bases[i]))
                    area.Plan.Add(i);
            }
            if (area.Plan.Count == 0)
                SkipArea(area, "no lift takes riders");
        }

        private void CallRuns(Area area)
        {
            if (area.NextLift < area.Plan.Count)
            {
                int i = area.Plan[area.NextLift++];
                var runs = new List<Entity>();
                m_Carriers.CopyOpenRunsAt(area.Tops[i], runs);
                area.RunsAt.Add(runs);
                foreach (Entity run in runs)
                    if (!m_Trails.ContainsKey(run))
                        m_Trails[run] = new TrailDay { Sign = area.Sign, Top = area.Tops[i], State = PatrolTrailState.Unswept };
            }
            if (area.NextLift < area.Plan.Count)
                return;
            int withTrails = 0;
            foreach (List<Entity> r in area.RunsAt)
                if (r.Count > 0)
                    withTrails++;
            area.Lifts = withTrails;
            area.OpenTrails = CountTrails(area.Sign);
            if (area.OpenTrails == 0)
            {
                SkipArea(area, "no open trail at a lift top");
                return;
            }
            area.Step = CallStep.Staff;
        }

        private void CallStaff(Area area, uint now, double hour)
        {
            EntityManager em = EntityManager;
            // The carrier's staff on duty, then (r47) the ones at home who can be called in, ranked (reads only).
            var staff = new List<Entity>();
            var ranks = new List<uint>();
            var ids = new List<int>();
            var home = new List<Entity>();
            var homeRanks = new List<uint>();
            var homeIds = new List<int>();
            var homeAt = new List<Entity>();   // r54: each called-in candidate's home building
            DynamicBuffer<Employee> employees = em.GetBuffer<Employee>(area.Carrier, true);
            area.Staff = employees.Length;
            var workers = new List<Entity>(area.Staff);
            for (int i = 0; i < area.Staff; i++)
                workers.Add(employees[i].m_Worker);
            float3 carrierAt = em.TryGetComponent(area.Carrier, out Transform carrierT) ? carrierT.m_Position : float3.zero;
            foreach (Entity c in workers)
            {
                switch (Availability(c, area.Carrier, out ushort seed, out Entity homeBuilding))
                {
                    case 1:
                        staff.Add(c);
                        ranks.Add(PatrolSweepRules.RankOf(seed));
                        ids.Add(c.Index);
                        break;
                    case 2:
                        // r54: nearest home first (the straight distance to the carrier), not the seed
                        home.Add(c);
                        homeAt.Add(homeBuilding);
                        homeRanks.Add(PatrolSweepRules.HomeRank(em.TryGetComponent(homeBuilding, out Transform ht)
                            ? math.distance(ht.m_Position.xz, carrierAt.xz) : float.NaN));
                        homeIds.Add(c.Index);
                        break;
                }
            }
            area.OnDuty = staff.Count;
            area.AtHome = home.Count;
            var picked = new List<int>();
            PatrolSweepRules.Roster(ranks, ids, homeRanks, homeIds, area.Jobs, picked, new List<int>());
            if (picked.Count == 0)
            {
                SkipArea(area, $"none of the {area.Staff} staff is on duty or free at home");
                return;
            }
            var homeOf = new List<Entity>(staff.Count + home.Count);
            for (int i = 0; i < staff.Count; i++)
                homeOf.Add(Entity.Null);   // on duty: the trip starts at the carrier
            foreach (Entity c in home)
                staff.Add(c);   // Roster's indices run on into the called-in list
            homeOf.AddRange(homeAt);
            var trailsAt = new List<int>(area.Plan.Count);
            var trailIds = new List<IReadOnlyList<int>>(area.Plan.Count);
            foreach (List<Entity> r in area.RunsAt)
            {
                trailsAt.Add(r.Count);
                var idsAt = new List<int>(r.Count);
                foreach (Entity run in r)
                    idsAt.Add(run.Index);
                trailIds.Add(idsAt);
            }
            int[] perLift = new int[area.Plan.Count];
            PatrolSweepRules.Spread(trailIds, picked.Count, perLift);
            int next = 0;
            for (int k = 0; k < area.Plan.Count; k++)
            {
                if (perLift[k] == 0)
                    continue;
                Entity b = area.Bases[area.Plan[k]];
                float walkM = WalkToLineM(area.Sign, area.Carrier, b, out Entity target);
                if (target == Entity.Null || float.IsNaN(walkM))
                {
                    area.Log.Append($" lift {b.Index}: no road lodge or sign to walk to;");
                    continue;
                }
                float3 targetAt = em.GetComponentData<Transform>(target).m_Position;
                uint sweepStart = PatrolSweepRules.SweepStartAt(area.Closing, LongestRideToSameTrails(area, k));
                uint ride = m_Riders.ShortestRideFramesAt(b);
                uint boardAt = PatrolSweepRules.BoardAt(sweepStart, ride);
                uint lastBoard = PatrolSweepRules.LastBoard(area.LapEnd, ride);
                if (area.SweepStart == 0 || SkiLiftDayRules.AtOrAfter(sweepStart, area.SweepStart))
                    area.SweepStart = sweepStart;
                // r54: this lift's own call: the r47 call, or earlier for its walk to the line (never before the area's call)
                double lastBoardHour = area.CloseHour + PatrolSweepRules.LapEndHours - ride / SkiDayRules.FramesPerHour;
                double due = Math.Max(area.CallHour, PatrolSweepRules.CallHourFor(area.CloseHour, area.LongestRideHours,
                    PatrolSweepRules.NeedHourOf(lastBoardHour, walkM)));
                int planned = 0, calledIn = 0;
                for (int j = 0; j < perLift[k] && next < picked.Count; j++)
                {
                    int idx = picked[next++];
                    bool fromHome = idx >= area.OnDuty;
                    Entity from = fromHome ? homeOf[idx] : area.Carrier;
                    float homeM = from != Entity.Null && em.TryGetComponent(from, out Transform ft) ? math.distance(ft.m_Position.xz, targetAt.xz) : float.NaN;
                    area.Sends.Add(new Send
                    {
                        Citizen = staff[idx], Base = b, Target = target, BoardAt = boardAt, LastBoard = lastBoard, CalledIn = fromHome,
                        HomeM = homeM, WalkM = walkM, DueHour = due,
                    });
                    planned++;
                    if (fromHome)
                        calledIn++;
                }
                area.Log.Append($" lift {b.Index} ({trailsAt[k]} open trails): {planned} to {Name(target)} ({calledIn} called in from home), " +
                                $"move to the line {walkM:F0} m ({PatrolSweepRules.MoveHours(walkM):0.0} h at the patrol pace), its call {HourText(due)}, " +
                                $"boarding from {ClockOf(now, boardAt)} ahead of the line, by {ClockOf(now, lastBoard)} at the latest, sweep from " +
                                $"{ClockOf(now, sweepStart)};");
            }
            area.Step = CallStep.Send;
            if (area.Sends.Count == 0)
                CallSend(area, now, hour);   // nothing to clock out: the [call] line now
        }

        /// <summary>(r54) A send is due: the next one's lift call hour has come (the sends are in the roster's order; SendDue looks at all).</summary>
        private static bool SendDue(Area area, double hour)
        {
            for (int i = area.NextSend; i < area.Sends.Count; i++)
                if (!area.Sends[i].Done && hour >= area.Sends[i].DueHour)
                    return true;
            return area.NextSend >= area.Sends.Count;
        }

        /// <summary>One clock-out per pass (the structural write), each at its lift's call hour (r54); the [call] line after the last. r54:
        /// the pick is read again at its send (on duty or free at home: an on-duty pick may have gone home since the area's call, and the
        /// other way round), and a called-in one first gets vanilla's car reservation, its trip one pass later.</summary>
        private void CallSend(Area area, uint now, double hour)
        {
            int at = -1;
            for (int i = area.NextSend; i < area.Sends.Count; i++)
                if (!area.Sends[i].Done && hour >= area.Sends[i].DueHour)
                {
                    at = i;
                    break;
                }
            if (at >= 0)
            {
                Send s = area.Sends[at];
                int now2 = Availability(s.Citizen, area.Carrier, out _, out _);
                if (now2 == 0)
                {
                    s.Done = true;
                    area.NoLongerFree++;
                }
                else if (now2 == 2 && !s.CarAsked)
                {
                    s.CalledIn = true;
                    AskCar(s.Citizen);   // the trip next pass, after vanilla's reserve job ran
                    s.CarAsked = true;
                }
                else
                {
                    s.CalledIn = now2 == 2;
                    s.Done = true;
                    SendTo(area, s, now);
                }
                area.Sends[at] = s;
                while (area.NextSend < area.Sends.Count && area.Sends[area.NextSend].Done)
                    area.NextSend++;
            }
            FinishCall(area, now);
        }

        private void SendTo(Area area, Send s, uint now)
        {
            if (SendOut(s.Citizen, s.Target, s.CalledIn))
            {
                m_ByCitizen[s.Citizen] = new Patroller
                {
                    Citizen = s.Citizen, Sign = area.Sign, Carrier = area.Carrier, Base = s.Base, Target = s.Target, BoardAt = s.BoardAt,
                    LastBoard = s.LastBoard, BoardEnd = s.LastBoard, Stage = Stage.Called, HadHome = HasHome(s.Citizen), CalledIn = s.CalledIn,
                    Home = HomeOf(s.Citizen), SentAt = now == 0 ? 1u : now, HomeM = s.HomeM, WalkM = s.WalkM, CarAsked = s.CarAsked,
                };
                area.Sent++;
            }
        }

        private void FinishCall(Area area, uint now)
        {
            if (area.NextSend < area.Sends.Count)
                return;
            area.Step = CallStep.Done;
            m_Calls++;
            m_Sent += area.Sent;
            string when = double.IsNaN(area.NeedHour) ? "" :
                $" called at {ClockOf(now, area.CallFrame)}: the move to the line of lift {Name(area.NeedLift)} ({area.NeedWalkM:F0} m, {PatrolSweepRules.MoveHours(area.NeedWalkM):0.0} h) needs a call by " +
                $"{HourText(area.NeedHour)} (the r47 lead alone: {HourText(area.BaseCallHour)}: " +
                (area.NeedHour < area.BaseCallHour ? "the move sets the call" : "the r47 lead sets the call") + ");";
            Mod.Log.Info($"Patrol [call] area {Name(area.Sign)}: {area.Jobs} patrol jobs on {Name(area.Carrier)}, {area.OnDuty} of " +
                         $"{area.Staff} staff on duty, {area.AtHome} free at home, {area.Sent} called of {area.Sends.Count} picked" +
                         (area.NoLongerFree > 0 ? $" ({area.NoLongerFree} no longer free at their lift's call)" : "") +
                         $"; {area.OpenTrails} open trails at {area.Lifts} " +
                         $"lift tops; closing {ClockOf(now, area.Closing)}, laps end by {ClockOf(now, area.LapEnd)}, hard end " +
                         $"{ClockOf(now, area.HardEnd)};{when}{area.Log}; slowest slices (ms) {StepMaxText()} at frame {now}");
        }

        /// <summary>(r54) Vanilla's car reservation for a called-in pick, before its trip (the send follows one pass, 64 frames, later; CitizenBehaviorSystem's reserve job drains the queue every 16 frames). The WorkerSystem / SkiDaySystem handshake:
        /// GetCarReserveQueue's writers completed, then one Enqueue each; vanilla's job skips a child, a citizen that already keeps a car and
        /// one whose bicycle is away, and reserves only a free household car (CitizenBehaviorSystem.cs:84-118 1.7.0f1). Writes nothing
        /// itself.</summary>
        private void AskCar(Entity citizen)
        {
            Unity.Collections.NativeQueue<Entity>.ParallelWriter q = m_Behavior.GetCarReserveQueue(out Unity.Jobs.JobHandle deps);
            deps.Complete();
            q.Enqueue(citizen);
        }

        /// <summary>The rented home of the citizen's household (Entity.Null: none).</summary>
        private Entity HomeOf(Entity citizen)
        {
            EntityManager em = EntityManager;
            return em.TryGetComponent(citizen, out HouseholdMember hm) && hm.m_Household != Entity.Null &&
                   em.TryGetComponent(hm.m_Household, out PropertyRenter pr) ? pr.m_Property : Entity.Null;
        }

        private static string HourText(double hour)
        {
            if (double.IsNaN(hour))
                return "-";
            hour = ((hour % 24.0) + 24.0) % 24.0;
            return string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}", (int)hour, (int)((hour - (int)hour) * 60.0));
        }

        /// <summary>The longest ride (as the boarding rule reads it: RideFramesAtBase) of the planned lifts whose tops offer any trail lift
        /// <paramref name="k"/>'s top offers, lift k included: the last public skier on those trails arrives by its LastPublicArrival.</summary>
        private uint LongestRideToSameTrails(Area area, int k)
        {
            uint longest = m_Riders.RideFramesAtBase(area.Bases[area.Plan[k]]);
            for (int o = 0; o < area.Plan.Count; o++)
            {
                if (o == k)
                    continue;
                bool shares = false;
                foreach (Entity run in area.RunsAt[o])
                    if (area.RunsAt[k].Contains(run))
                    {
                        shares = true;
                        break;
                    }
                if (!shares)
                    continue;
                uint ride = m_Riders.RideFramesAtBase(area.Bases[area.Plan[o]]);
                if (ride > longest)
                    longest = ride;
            }
            return longest;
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

        /// <summary>1 = PatrolSweepRules.OnDuty, 2 = PatrolSweepRules.CalledIn (r47), 0 = neither, from the citizen's components;
        /// <paramref name="seed"/> = Citizen.m_PseudoRandom; <paramref name="home"/> (r54) = the household's rented home (Entity.Null: none).</summary>
        private int Availability(Entity c, Entity carrier, out ushort seed, out Entity home)
        {
            seed = 0;
            home = Entity.Null;
            EntityManager em = EntityManager;
            if (c == Entity.Null || !em.Exists(c) || em.HasComponent<Deleted>(c) || !em.TryGetComponent(c, out Citizen citizen) ||
                m_ByCitizen.ContainsKey(c))
                return 0;
            seed = citizen.m_PseudoRandom;
            Entity household = em.TryGetComponent(c, out HouseholdMember hm) ? hm.m_Household : Entity.Null;
            Entity at = em.TryGetComponent(c, out CurrentBuilding cb) ? cb.m_CurrentBuilding : Entity.Null;
            bool hasPurpose = em.TryGetComponent(c, out TravelPurpose tp);
            if (household != Entity.Null && em.TryGetComponent(household, out PropertyRenter rented))
                home = rented.m_Property;
            var s = new PatrolSweepRules.Staff
            {
                WorksHere = em.TryGetComponent(c, out Worker w) && w.m_Workplace == carrier,
                AtWorkplace = at != Entity.Null && at == carrier,
                Working = hasPurpose && tp.m_Purpose == Purpose.Working,
                AtHome = at != Entity.Null && home != Entity.Null && home == at,
                Idle = !hasPurpose,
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
            if (s.TripsQueued < 0)
                return 0;
            return PatrolSweepRules.OnDuty(s) ? 1 : PatrolSweepRules.CalledIn(s) ? 2 : 0;
        }

        /// <summary>The clock-out and the trip (the only writes on the citizen): TravelPurpose Working removed, one TripNeeded (Leisure)
        /// to <paramref name="target"/>. (r47) A patroller called in from home has no TravelPurpose: the trip only. False when the citizen
        /// changed since the roster read.</summary>
        private bool SendOut(Entity citizen, Entity target, bool calledIn)
        {
            EntityManager em = EntityManager;
            bool hasPurpose = em.TryGetComponent(citizen, out TravelPurpose tp);
            if ((calledIn ? hasPurpose : !hasPurpose || tp.m_Purpose != Purpose.Working) ||
                !em.TryGetBuffer(citizen, false, out DynamicBuffer<TripNeeded> trips) || trips.Length != 0)
                return false;
            trips.Add(new TripNeeded { m_TargetAgent = target, m_Purpose = Purpose.Leisure, m_Priority = PatrolSweepRules.TripPriority });
            if (!calledIn)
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
            bool took = false;   // one take (a structural seat) per pass
            foreach (Patroller p in m_Scratch)
            {
                if (p.Stage == Stage.Done || p.Stage == Stage.Lost)
                    continue;
                if (p.Stage == Stage.Called)
                {
                    if (SampleTrip(p, now))
                        continue;   // r54: the trip was dropped at home (Lost)
                    if (!took && TryTake(p, now))
                    {
                        took = true;
                        continue;
                    }
                    if (p.Stage == Stage.Called && SkiLiftDayRules.AtOrAfter(now, p.BoardEnd))   // LastBoard while Called (r47)
                        Finish(p, Stage.Lost, "not at the lift by its last useful boarding (its trip goes on as vanilla's)");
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
                if (SkiLiftDayRules.AtOrAfter(now, p.BoardEnd) && m_Riders.PatrolInLine(c) && m_Riders.ReleasePatroller(c))
                    Finish(p, Stage.Done, "still in line at its board window (lift held or closed): it leaves through the line pass");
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
            if (!m_Riders.TakePatroller(c, p.Base, p.BoardAt, p.LastBoard, out uint readyAt, out bool late))
            {
                if (late)
                {
                    // r54: in line only after its last useful boarding: not seated (no hours hidden in a line), its trip goes on
                    p.ReadyAt = readyAt;
                    p.TakenAt = now == 0 ? 1u : now;
                    Finish(p, Stage.Lost, $"at its target {ClockOf(now, now)}, but the move to the line ({p.WalkM:F0} m) ends {ClockOf(now, readyAt)}, " +
                                          $"after its last useful boarding {ClockOf(now, p.LastBoard)} (not seated; its trip goes on as vanilla's)");
                }
                return false;
            }
            p.ReadyAt = readyAt;
            p.TakenAt = now == 0 ? 1u : now;
            p.BoardEnd = PatrolSweepRules.BoardEnd(p.BoardAt, readyAt, p.LastBoard);   // r47: from its own walk's end, not the call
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
            LogPatroller(p);
        }

        /// <summary>(r54) The trip as the watch sees it, once per pass while Called: where the citizen is (home, on foot, in a car, a taxi,
        /// transit), when it left. True when the trip was dropped at home (PatrolSweepRules.TripDropped: vanilla removes a trip whose path
        /// failed); the patroller is Lost then.</summary>
        private bool SampleTrip(Patroller p, uint now)
        {
            EntityManager em = EntityManager;
            p.PassesSinceSend++;
            if (!em.Exists(p.Citizen) || em.HasComponent<Deleted>(p.Citizen))
                return false;
            Entity at = em.TryGetComponent(p.Citizen, out CurrentBuilding cb) ? cb.m_CurrentBuilding : Entity.Null;
            if (at != Entity.Null)
            {
                bool atHome = p.Home != Entity.Null && at == p.Home;
                if (atHome)
                    p.Modes |= PatrolSweepRules.TripMode.Home;
                int queued = em.TryGetBuffer(p.Citizen, true, out DynamicBuffer<TripNeeded> trips) ? trips.Length : -1;
                p.DropSeen = p.CalledIn && PatrolSweepRules.TripDropped(atHome, p.LeftAt != 0, queued, p.PassesSinceSend) ? p.DropSeen + 1 : 0;
                if (p.DropSeen >= 2)   // two passes in a row: never a read between vanilla's trip write and its barrier
                {
                    Finish(p, Stage.Lost, "its trip was dropped at home (vanilla removes a trip it finds no path for within its cost)");
                    return true;
                }
                return false;
            }
            if (p.LeftAt == 0)
                p.LeftAt = now == 0 ? 1u : now;
            Entity body = em.TryGetComponent(p.Citizen, out CurrentTransport ct) ? ct.m_CurrentTransport : Entity.Null;
            if (body == Entity.Null || !em.Exists(body))
                return false;
            if (em.TryGetComponent(body, out CurrentVehicle cv) && cv.m_Vehicle != Entity.Null && em.Exists(cv.m_Vehicle))
            {
                Entity v = em.TryGetComponent(cv.m_Vehicle, out Game.Vehicles.Controller ctl) && ctl.m_Controller != Entity.Null ? ctl.m_Controller : cv.m_Vehicle;
                if (em.HasComponent<Game.Vehicles.Bicycle>(v))
                    p.Modes |= PatrolSweepRules.TripMode.Bike;
                else if (em.HasComponent<Game.Vehicles.PersonalCar>(v))
                    p.Modes |= PatrolSweepRules.TripMode.Car;
                else if (em.HasComponent<Game.Vehicles.Taxi>(v))
                    p.Modes |= PatrolSweepRules.TripMode.Taxi;
                else if (em.HasComponent<Game.Vehicles.PublicTransport>(v))
                    p.Modes |= PatrolSweepRules.TripMode.Transit;
                else
                    p.Modes |= PatrolSweepRules.TripMode.Other;
            }
            else if (em.HasComponent<HumanCurrentLane>(body))
                p.Modes |= PatrolSweepRules.TripMode.Walk;
            return false;
        }

        /// <summary>(r54) LOG: one "Patrol [patroller]" line per patroller when it finishes (Done or Lost): who (on duty or called in), the
        /// distance from home (or the carrier) to its target, the car reservation, the clock of the call, the departure and the take, the
        /// modes seen, the walk to the line, readyAt, boardEnd, LastBoard, trails swept and why it ended.</summary>
        private void LogPatroller(Patroller p)
        {
            uint now = m_Simulation.frameIndex;
            string Clock(uint f) => f == 0 ? "-" : ClockOf(now, f);
            Mod.Log.Info($"Patrol [patroller] area {Name(p.Sign)} lift {Name(p.Base)}: citizen {Name(p.Citizen)} " +
                         (p.CalledIn ? $"called in from home {(float.IsNaN(p.HomeM) ? "-" : p.HomeM.ToString("F0", CultureInfo.InvariantCulture))} m from the target"
                                     : $"on duty, the carrier {(float.IsNaN(p.HomeM) ? "-" : p.HomeM.ToString("F0", CultureInfo.InvariantCulture))} m from the target") +
                         $" {Name(p.Target)}{(p.CalledIn ? (p.CarAsked ? ", car asked" : ", no car asked") : "")}; called {Clock(p.SentAt)}, left " +
                         $"{Clock(p.LeftAt)}, mode {PatrolSweepRules.ModeText(p.Modes)}, at the target {Clock(p.TakenAt)}; move to the line " +
                         $"{p.WalkM:F0} m ({(float.IsNaN(p.WalkM) ? 0.0 : PatrolSweepRules.MoveHours(p.WalkM)):0.0} h); readyAt {Clock(p.ReadyAt)}, boardAt {Clock(p.BoardAt)}, boardEnd {Clock(p.BoardEnd)}, last boarding " +
                         $"{Clock(p.LastBoard)}; {p.Stage}, swept {p.Swept}: {p.Why}");
        }

        /// <summary>The [sweep] line and, r23/hub, the ledger's PatrolSweep event ("N of M trails swept"; the "All clear" chirp when
        /// <paramref name="allHome"/>: nobody was still out, a patroller went and a trail was swept).</summary>
        private void Summarize(Area area, uint now, bool allHome)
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
                         $"not swept) by {patrollers} patrollers ({done} done, {lost} never reached the lift); sweep from " +
                         $"{ClockOf(now, area.SweepStart)}, over at {ClockOf(now, now)}" +
                         (area.SweepStart != 0 && !SkiLiftDayRules.AtOrAfter(now, area.SweepStart) ? " (before the sweep start: nobody rode up)" : "") +
                         $"; pass cost max {m_CostMaxMs:0.###} ms, " +
                         $"{m_OverBudget} of {m_Passes} passes over {PassBudgetMs:0.#} ms, call slice max {m_CallMaxMs:0.###} ms at frame {now}");
            SkiResortDaySystem.Current?.NotePatrolSweep(area.Sign, swept, swept + unswept, allHome && patrollers > 0 && swept > 0);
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
        /// (PatrolSweepRules.AnotherLap: an unswept open trail at that lift's top, the lap (the ride up and the longest such trail at the
        /// sweep pace) ending by the closing + LapEndHours, its share not used up).</summary>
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
            float longest = 0f;
            m_Carriers.CopyOpenRunsAt(top, m_Runs, null, m_LenScratch);
            for (int i = 0; i < m_Runs.Count; i++)
            {
                Entity r = m_Runs[i];
                if (m_Trails.TryGetValue(r, out TrailDay td) && td.State != PatrolTrailState.Unswept && td.State != PatrolTrailState.Closed)
                    continue;
                unswept = true;
                if (i < m_LenScratch.Count && m_LenScratch[i] > longest)
                    longest = m_LenScratch[i];
            }
            uint lap = m_Riders.RideFramesAtBase(bottom) + PatrolSweepRules.DescentFrames(longest);
            bool again = PatrolSweepRules.AnotherLap(p.Swept, now, lap, area.LapEnd, unswept, accepts);
            if (!again)
                m_Riders.EndPatrol(creature);   // home at the bottom: no priority left
            return again;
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
                  .Append(",\"step\":\"").Append(a.Step).Append('"')
                  .Append(",\"skip\":").Append(a.Skip == null ? "null" : "\"" + a.Skip + "\"")
                  .Append(",\"closeHour\":").Append(a.CloseHour.ToString("0.##", CultureInfo.InvariantCulture))
                  .Append(",\"callHour\":").Append(double.IsNaN(a.CallHour) ? "null" : a.CallHour.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(",\"needHour\":").Append(double.IsNaN(a.NeedHour) ? "null" : a.NeedHour.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(",\"needLift\":\"").Append(Name(a.NeedLift)).Append("\",\"needWalkM\":").Append(a.NeedWalkM.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(",\"jobs\":").Append(a.Jobs).Append(",\"onDuty\":").Append(a.OnDuty).Append(",\"atHome\":").Append(a.AtHome)
                  .Append(",\"sent\":").Append(a.Sent)
                  .Append(",\"lifts\":").Append(a.Lifts).Append(",\"openTrailsAtCall\":").Append(a.OpenTrails)
                  .Append(",\"closing\":").Append(a.Closing).Append(",\"sweepStart\":").Append(a.SweepStart)
                  .Append(",\"lapEnd\":").Append(a.LapEnd).Append(",\"hardEnd\":").Append(a.HardEnd)
                  .Append(",\"summarized\":").Append(a.Summarized ? "true" : "false").Append('}');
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
                  .Append("\",\"swept\":").Append(p.Swept).Append(",\"boardAt\":").Append(p.BoardAt).Append(",\"boardEnd\":").Append(p.BoardEnd)
                  .Append(",\"lastBoard\":").Append(p.LastBoard).Append(",\"readyAt\":").Append(p.ReadyAt)
                  .Append(",\"calledIn\":").Append(p.CalledIn ? "true" : "false")
                  .Append(",\"sentAt\":").Append(p.SentAt).Append(",\"leftAt\":").Append(p.LeftAt).Append(",\"takenAt\":").Append(p.TakenAt)
                  .Append(",\"homeM\":").Append(float.IsNaN(p.HomeM) ? "null" : p.HomeM.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(",\"walkM\":").Append(float.IsNaN(p.WalkM) ? "null" : p.WalkM.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(",\"modes\":\"").Append(PatrolSweepRules.ModeText(p.Modes)).Append("\",\"carAsked\":").Append(p.CarAsked ? "true" : "false")
                  .Append(",\"inLine\":").Append(p.Body != Entity.Null && m_Riders.PatrolInLine(p.Body) ? "true" : "false")
                  .Append(LiveJson(p.Body))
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
              .Append(",\"passes\":").Append(m_Passes).Append(",\"passesOverBudget\":").Append(m_OverBudget)
              .Append(",\"callMaxMs\":").Append(m_CallMaxMs.ToString("0.####", CultureInfo.InvariantCulture))
              .Append(",\"callStepMaxMs\":{").Append(StepMaxJson()).Append('}')
              .Append(",\"passesSinceLoad\":").Append(m_PassesSinceLoad).Append(",\"callsHeld\":").Append(m_CallsHeld)
              .Append(",\"warm\":\"").Append(PatrolWarmState()).Append('"')
              .Append(",\"riders\":{").Append(m_Riders.PatrolCountsJson()).Append("},\"carriers\":{").Append(m_Carriers.PatrolCountsJson())
              .Append("},\"frame\":").Append(now).Append('}');
            return sb.ToString();
        }
    }
}
