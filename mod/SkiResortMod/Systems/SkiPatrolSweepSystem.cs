// The ski patrol sweep at closing: at each ski area's closing, the citizens who work its patrol jobs ride up behind the last skier and
// ski the last run down each open trail. Pure rules: PatrolSweepRules.cs. Custody: SkiRiderSystem.Patrol.cs (the line),
// SkiCarrierSystem.Patrol.cs (the trail). Nothing is saved: a load forgets the day (an adopted patroller is a plain non-day rider).
// Phase: Modification4B, BEFORE SkiRiderSystem (Mod.cs): the line seat (Board) is the custody core's structural write and lands in the
// phase of the arrival intercept. Main thread, one pass per PassFrames, at most ONE structural write per pass, slow passes counted.
// LOG DISCIPLINE: "Patrol" lines per area and day, armed per load, an EXCEPTION line that stops the system for the load; lines written
// before the day's [call] are held and follow it (AreaLog), and held lines are never lost.
// Engine notes: EngineNotes/SkiPatrolSweepSystem.md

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
        /// <summary>The pass budget (ms): a pass above it is counted.</summary>
        internal const double PassBudgetMs = 1.0;

        /// <summary>The live instance for the carrier hooks. Null before OnCreate and after OnDestroy.</summary>
        internal static SkiPatrolSweepSystem Current { get; private set; }

        private enum Stage : byte { Called = 0, Taken = 1, Done = 2, Lost = 3, StoodDown = 4 }   // StoodDown, a called-in pick not needed

        /// <summary>The call's slices, one per pass (Plan, then one lift top per pass, the staff pick, one clock-out per pass).</summary>
        private enum CallStep : byte { None = 0, Runs = 1, Staff = 2, Send = 3, Done = 4 }

        private sealed class Patroller
        {
            public Entity Citizen, Body, Sign, Carrier, Base, Target, Trail, Home;
            public uint BoardAt, BoardEnd, LastBoard, ReadyAt;   // BoardEnd: LastBoard while Called, set at the take
            public Stage Stage;
            public int Swept;
            public bool HadHome;   // the household rented a home at the call (the bridge's "home kept")
            public bool CalledIn;  // called in from home, not clocked out
            public string Why;     // Lost / Done reason (the bridge)
            // the trip, for the per-patroller line ("Patrol [patroller]") and `patrol read`
            public uint SentAt, LeftAt, TakenAt;   // 0 = not yet
            public float HomeM, WalkM;             // home (or carrier) to the target; the target to the loading point (m)
            public PatrolSweepRules.TripMode Modes;
            public bool CarAsked;                  // vanilla's car reservation was queued before the trip (called in only)
            public int PassesSinceSend;
            public int DropSeen;                   // passes in a row the trip read as dropped (Lost at 2)
            // the trip allowance, the one check on the way, the replacement
            public double TripH = double.NaN;      // the allowance this pick was sent with (h)
            public double ShiftEndH = double.NaN;  // an on-duty pick's own shift end (h) at the roster
            public bool Checked, Replaced;         // the check on the way ran; a replacement was asked for it
            public Entity Replaces;                // the pick this one replaces (Entity.Null: none)
            // the over-call and the late roster
            public bool Standby;                   // called in on top of the roster (PatrolSweepRules.StandbyCount)
            public Entity InsteadOf;               // an on-duty pick sent instead of this pick from home (Entity.Null: none)
            public Entity PlannedBase;             // the lift it was sent for, when it took another at its target (Entity.Null: its own)
            public string Trace = "";              // the trail handouts and ends it saw (the [patroller] line names them)
            public int Handouts;                   // tops where it asked for a trail (0: still coming, the others' handout counts it)
            public bool OnFoot;                    // planned on foot (no car, a walk longer than the allowance): not an allowance sample
            public bool CarPlanned, CarKept;       // a household car at the pick; vanilla's reservation gave it one (CarKeeper at the send)
            public float CarM = float.NaN;         // at the send, its car (CarFor) from its home (m; NaN: no car)
            public bool CarParked;                 // at the send, that car is parked (ParkedCar)
            public bool? PathDrives;               // its own path at the departure drives (PatrolSweepRules.PathDrives; null: not read yet)
            public int PathElems, PathCarLanes;    // that path's elements and its car / parking lane elements
            public bool Replanned;                 // planned with a car, its path did not drive: planned again on foot
            // the car at the send and the driver on its way (CarAtSend, NoteDrive, CheckDriver)
            public bool CarGoneAtSend;             // planned with its car, none kept and parked at its send: sent on foot
            public bool DriverChecked;             // the driver check ran (PatrolSweepRules.DriverLate)
            public uint InCarAt, OutOfCarAt;       // first pass seen in its car or taxi; first pass seen out of it after that (0: not yet)
            public int CarPasses, BlockedPasses;   // passes seen in its car; of them, held by a blocker (Game.Vehicles.Blocker)
            public int ParkTargets;                // the parking space its car heads for, changed this many times (a new path each)
            public Entity ParkTarget;              // that parking space (the last parking or garage lane of the car path ahead)
            public float CarNowM = float.NaN, CarNearestM = float.NaN;   // its car (or itself after the drive) to the target (m, straight)
            public uint CarNearestAt;
            public double WalkRatio = double.NaN;  // its trip against the walk forecast, a WalkMemory sample (NaN: none)
            public bool WalkLost;                  // that sample is a lower bound (lost on its way)
        }

        private struct Send
        {
            public Entity Citizen, Base, Target;
            public uint BoardAt, LastBoard;
            public bool CalledIn, CarAsked, Done;
            public float HomeM, WalkM;
            public double DueHour;   // the lift's own call hour (CallHourFor with its walk); the send waits for it
            public double ShiftEndH; // an on-duty pick's own shift end (h, NaN: unknown or called in)
            public Entity Replaces;  // a replacement (Citizen picked at its send) for this pick; Entity.Null: a roster pick
            public string Why;       // why the replacement
            public bool Standby;     // an over-call pick (the first arrivals take the lifts)
            public bool SwapTried;   // the late roster looked for an on-duty pick instead of this one from home
            public Entity InsteadOf; // the pick from home this on-duty pick goes instead of
            public double TripH;     // a called-in pick's own trip (PatrolSweepRules.CallerTripHours; 0: the day's allowance)
            public bool OnFoot, Car; // planned on foot (PlannedOnFoot); a household car for vanilla's reservation at the pick
            public bool Open;        // a slot nobody at home could make at the roster; on-duty staff first (DutyTry), then its call (PickReplacement)
            public bool DutyTry;     // an open slot's next try takes on-duty staff only (PatrolSweepRules.OpenSlotFirstTryOnDuty)
            public double OpenCall;  // an open slot's own call (the full search); DueHour is its first try while DutyTry
            public bool CarGone;     // planned with its car, none kept and parked at its send: planned on foot then (CarAtSend)
        }

        /// <summary>One planned lift of the area: what a called-in arrival at its target needs to take it (ChooseLift).</summary>
        private struct LiftPlan
        {
            public Entity Base, Target;
            public uint BoardAt, LastBoard;
            public float WalkM;
            public int Planned;
        }

        private sealed class Area
        {
            public Entity Sign, Carrier;
            public bool Called, Summarized;
            public int Jobs, OnDuty, AtHome, Sent, Lifts, OpenTrails, Staff;
            public int NoLongerFree;   // picks that were neither on duty nor free at home when their lift's call came
            public uint Closing, CallFrame, SweepStart, LapEnd, HardEnd;
            public double CloseHour, CallHour = double.NaN, PlanClose = double.NaN;
            public double NeedHour = double.NaN;   // the earliest NeedHourOf of the planned lifts (NaN: none)
            public double BaseCallHour = double.NaN;   // the call (CallHourOf) for the [call] line
            public double LongestRideHours;        // the planned longest ride (h), for each lift's own call
            public Entity NeedLift;                // the lift that set it
            public float NeedWalkM;                // its walk from the target to the loading point (m)
            public double TripHours = PatrolSweepRules.TripCapHours;   // the called-in trip allowance of the day (TripMemory at the plan)
            public string TripText = "";           // the allowance and its source, for the [call] line
            public double WalkFactor = PatrolSweepRules.WalkFactorDefault;   // the walk forecast's scale for the call (WalkMemory at the plan)
            public string WalkText = "";           // that factor and its source, for the [call] line
            public int Replacements;               // replacements asked today (at most Jobs)
            public int ReplacedSent;               // replacements that went (the [sweep] count; not the asked ones)
            public int Standbys, Swaps;            // standby picks planned; picks from home swapped for on-duty staff at their send
            public readonly List<LiftPlan> LiftPlans = new List<LiftPlan>(8);   // the planned lifts (CallStaff)
            public double TripCallHour = double.NaN;     // the call the trips need (CallHourFor with the allowance)
            public double DayShiftEndHour = double.NaN;  // the day shift's earliest end (RosterCallHour)
            public double ShiftRosterHour = double.NaN;  // the roster (RosterCallHour): the pick rules; CallHour (RosterHour): the calls
            public bool CallLogged;                // the [call] line is written; a later send is a replacement
            public bool StartNoted;                // the day ledger has the sweep's start (SkiDayEventKind.PatrolSweepStart)
            public bool ClosedAtCall;              // the hill read closed at the call (a tram-only area): no "closed since the call"
            public uint HillClosedAt;              // the frame the hill was first read closed since the call (0: open)
            public int SnowClosedAtCall;           // trail listings at the lift tops left out at the call: their snow closed them
            public int CatTracksAtCall;            // cat track listings at the lift tops left out at the call (PatrolSweepRules.SweepTrail)
            public string Skip;
            // the waits after a load that delayed the call (the [call] line names them; cleared at the day's reset: ClearWait)
            public readonly List<double> NightWaitHours = new List<double>(4);   // the hour of each pass held without the night-run state
            public readonly List<uint> NightWaitFrames = new List<uint>(4);      // and its frame
            public uint NightWaitFrom, NightWaitEnd;   // the first held pass that delayed the call, the first pass with the state (0: none)
            public int NightWaitPasses, SettlePasses;  // held passes that delayed the call; settle passes while the call was due
            public bool NightWaitJudged;               // the wait was weighed against the plan's call (JudgeWait)
            // the sliced call
            public CallStep Step;
            public int NextLift, NextSend;
            public readonly List<Entity> Bases = new List<Entity>(8), Tops = new List<Entity>(8);
            public readonly List<int> Plan = new List<int>(8);                 // indices into Bases / Tops: the lifts that take riders
            public readonly List<List<Entity>> RunsAt = new List<List<Entity>>(8);
            public readonly List<Send> Sends = new List<Send>(4);
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Held = new List<string>(4);   // the day's Patrol lines written before its [call] line (AreaLog)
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
        private SkiDaylightSystem m_Daylight;
        private SkiResortAttractivenessSystem m_Attraction;
        private SkiPrefabCatalogSystem m_Catalog;
        private SkiLiftChargeSystem m_Charge;
        private SkiRiderSystem m_Riders;
        private SkiCarrierSystem m_Carriers;
        private SkiLodgeParkingSystem m_Parking;    // the lodge lots census for the driver lines (LotsText)
        private CitizenBehaviorSystem m_Behavior;   // vanilla's car reservation queue (GetCarReserveQueue, as SkiDaySystem uses it)
        private EntityQuery m_EconomyQuery;         // EconomyParameterData for an on-duty pick's own shift end (WorkerSystem.GetTimeToWork)
        private PatrolSweepRules.TripMemory m_TripMemory = new PatrolSweepRules.TripMemory();   // this city's trip times (memory only)
        private PatrolSweepRules.WalkMemory m_WalkMemory = new PatrolSweepRules.WalkMemory();   // this city's on-foot trips (memory only)

        private ErrorLatch m_Error;
        private bool m_Armed, m_Disabled;
        private uint m_LastPass;
        private double m_CostMaxMs, m_CallMaxMs;
        private readonly double[] m_StepMaxMs = new double[5];   // the slowest call slice by CallStep (None = the plan)
        private int m_PassesSinceLoad, m_CallsHeld, m_NightHeld;   // m_NightHeld: passes an area waited for its night-run state
        private double m_PlanTripHours = double.NaN;   // the allowance of the last plan since the load (the bridge's tripMemory)
        private const int MaxWaitPasses = 256;          // held passes kept per area for JudgeWait (a hold is minutes, at most about 1.5 h)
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
        private readonly List<int> m_OthersScratch = new List<int>(16), m_TopKeys = new List<int>(8), m_TopComing = new List<int>(8);
        private readonly List<IReadOnlyList<int>> m_TopTrails = new List<IReadOnlyList<int>>(8);
        private readonly List<int> m_SpareScratch = new List<int>(8);

        protected override void OnCreate()
        {
            base.OnCreate();
            Current = this;
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_Attraction = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Charge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Carriers = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_Behavior = World.GetOrCreateSystemManaged<CitizenBehaviorSystem>();
            m_Parking = World.GetOrCreateSystemManaged<SkiLodgeParkingSystem>();
            m_EconomyQuery = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
        }

        protected override void OnDestroy()
        {
            if (Current == this)
                Current = null;
            base.OnDestroy();
        }

        /// <summary>A load starts here, before the deserialize (GameManager.LoadSimulationData, 1.7.0f1 GameManager.cs:1073-1080). Until
        /// OnGameLoadingComplete the system's passes would run on with the old day's state: the new save's clock puts the area in its Before phase
        /// (EndSweep "the day's reset") and the old city's trails are gone (TrailClearSystem destroys them before the deserialize), so the
        /// summary would read them as closed since the call. An area whose sweep had not ended writes one "[sweep] skipped" line instead
        /// (PatrolSweepRules.UnloadSkipText; no summary, no chirp, no [patroller] lines), and no pass runs until the next load completes.
        /// Called first in OnGamePreload (SkiPatrolSweepSystem.Warm.cs), at every load whatever its mode.</summary>
        private void SkipUnloadedSweep()
        {
            if (m_Armed && !m_Disabled)
            {
                try
                {
                    foreach (Area area in m_Areas.Values)
                    {
                        if (!area.Called || area.Summarized || area.Skip != null)
                            continue;
                        int swept = 0, trails = 0;
                        foreach (TrailDay t in m_Trails.Values)
                        {
                            if (t.Sign != area.Sign)
                                continue;
                            trails++;
                            if (t.State == PatrolTrailState.Swept)
                                swept++;
                        }
                        FlushHeld(area, " (held for the day's [call] line; the save was unloaded)");
                        Mod.Log.Info($"Patrol [sweep] area {Name(area.Sign)}: {PatrolSweepRules.UnloadSkipText(swept, trails, OutOf(area.Sign))}");
                    }
                }
                catch (Exception e)
                {
                    Mod.Log.Error($"!!! {nameof(SkiPatrolSweepSystem)} EXCEPTION at the unload (no summary written):\n{e}");
                }
            }
            m_Armed = false;   // no pass between the unload and the next OnGameLoadingComplete (the next save's clock, the old day's state)
            Forget();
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
            m_PassesSinceLoad = m_CallsHeld = m_NightHeld = 0;
            m_PlanTripHours = double.NaN;
            m_Calls = m_Sent = m_TakenTotal = m_SweptTotal = m_Lost = m_Passes = m_OverBudget = 0;
            m_TripMemory = new PatrolSweepRules.TripMemory();   // another city's trips say nothing about this one
            m_WalkMemory = new PatrolSweepRules.WalkMemory();   // nor do its walks
            if (m_Armed)
                SkiLog.Armed("Patrol [armed]", "Patrol [armed]: call lead " +
                             $"{PatrolSweepRules.CallLeadHours:0.##} h (max {PatrolSweepRules.MaxCallLeadHours:0.##} h, walk max " +
                             $"{PatrolSweepRules.MaxWalkCallLeadHours:0.##} h), ready slack {PatrolSweepRules.ReadySlackHours:0.##} h, move " +
                             $"{PatrolSweepRules.PatrolMoveMps * 3.6f:0} km/h; trip allowance {PatrolSweepRules.TripMargin:0.##} x the measured mean, " +
                             $"{PatrolSweepRules.TripFloorHours:0.##}-{PatrolSweepRules.TripCapHours:0.##} h; shift end margin " +
                             $"{PatrolSweepRules.ShiftEndMarginHours:0.##} h; walk detour {PatrolSweepRules.WalkDetour:0.0} x, walk factor " +
                             $"{PatrolSweepRules.WalkFactorDefault:0.00} before {PatrolSweepRules.WalkMinSamples} samples, " +
                             $"{PatrolSweepRules.WalkFactorMin:0.0}-{PatrolSweepRules.WalkFactorCap:0.0}; walker roster " +
                             $"{PatrolSweepRules.WalkerRosterHour:00}:00 (the roster runs no later; callers from home are called for their walk from " +
                             "it, the pick and the on-duty sends keep the roster before the day shift's end); day state resets at " +
                             $"{PatrolSweepRules.ResetHour:00}:00");
        }

        private void Forget()
        {
            m_Areas.Clear();
            m_ByCitizen.Clear();
            m_ByCreature.Clear();
            m_Trails.Clear();
            m_TopOfBase.Clear();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiPatrolSweepSystem), perfT0);
        }

        private void OnUpdateBody()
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
                m_Error.Fail(nameof(SkiPatrolSweepSystem), " — the patrol sweep is off until the next load; patrollers in custody finish " +
                                                           "as plain riders", e);
                Forget();
            }
            double ms = SkiFrameCost.Ms(t0);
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
            // this city's ski-day trips so far today (a new day files the day before)
            m_SkiDays.TryTripSample(out int tripDay, out int trips, out double tripHours);
            if (tripDay != SkiDayTripDay.NoDay)
                m_TripMemory.NoteGuests(tripDay, trips, tripHours);
            m_SkiDays.CopyAreaSigns(m_Signs);
            // one call slice per pass over all areas; none in the first passes after a load (PatrolSweepRules.CallHeld)
            bool held = PatrolSweepRules.CallHeld(m_PassesSinceLoad++, s_Warm.Done);
            bool heavy = held;
            foreach (Entity sign in m_Signs)
            {
                if (!m_Areas.TryGetValue(sign, out Area area))
                    m_Areas[sign] = area = new Area { Sign = sign };
                // no plan and no call before the area's night-run state is known since the load (a ski-day pass on a known, released score); a called area keeps its closing
                bool nightKnown = m_SkiDays.TryNightRunKnown(sign, out bool n);
                bool night = nightKnown && n;
                if (PatrolSweepRules.PlanHeld(area.Called, nightKnown))
                {
                    if (hour >= SkiDayRules.CloseHourOf(false, m_Daylight.DayClose) - PatrolSweepRules.MaxWalkCallLeadHours)   // from the earliest plan hour on
                    {
                        if (area.NightWaitHours.Count < MaxWaitPasses)
                        {
                            area.NightWaitHours.Add(hour);
                            area.NightWaitFrames.Add(now == 0 ? 1u : now);
                        }
                        m_NightHeld++;
                    }
                    continue;
                }
                // the hold ended: the plan and, when its call hour is past (a load before the closing), the call at once
                double close = area.Called ? area.CloseHour : SkiDayRules.CloseHourOf(night, m_Daylight.DayClose);
                double callHour = area.Called ? area.CallHour : PlanCallHour(area, sign, hour, close);
                if (area.NightWaitHours.Count > 0 && !area.NightWaitJudged)
                    JudgeWait(area, callHour, now);
                PatrolPhase phase = PatrolSweepRules.PhaseOf(hour, close, callHour);
                if (phase == PatrolPhase.Before)
                {
                    if (area.Called || area.Skip != null)
                    {
                        if (area.Called && !area.Summarized)
                            EndSweep(area, now, "the day's reset");
                        ResetArea(area);
                    }
                    else if (area.NightWaitJudged || area.SettlePasses > 0)
                        ClearWait(area);   // the day's reset: a wait of the day before (a load after the closing) is not today's
                    continue;
                }
                if (phase == PatrolPhase.Sweep && !area.Called && area.Skip == null)
                {
                    // the area's first look is past its call time (a load after the call, a sign built after the closing): no call can follow
                    SkipArea(area, $"first seen at {HourText(hour)}, after the closing at {HourText(close)}: the call time had passed; the patrol day is not saved");
                    continue;
                }
                bool waiting = area.Step == CallStep.Send && !SendDue(area, hour);   // no lift's call due yet: no slice
                if (area.Skip == null && area.Step != CallStep.Done && (area.Called || phase == PatrolPhase.Call) && !heavy && !waiting)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    area.CallHour = callHour;
                    int step = (int)area.Step;
                    CallSlice(area, close, night, now, hour);
                    heavy = true;
                    double ms = SkiFrameCost.Ms(t0);
                    if (ms > m_CallMaxMs)
                        m_CallMaxMs = ms;
                    if (step < m_StepMaxMs.Length && ms > m_StepMaxMs[step])
                        m_StepMaxMs[step] = ms;
                }
                else if (held && area.Skip == null && area.Step != CallStep.Done && (area.Called || phase == PatrolPhase.Call))
                {
                    m_CallsHeld++;
                    area.SettlePasses++;   // the [call] line names the wait
                }
                // the hill closed since the call (snow gone, the season's end): the day's sweep stops here
                if (area.Called && !area.Summarized && area.Skip == null && area.HillClosedAt == 0 && !area.ClosedAtCall &&
                    m_Charge.IsAreaClosed(sign))
                    HillClosed(area, now);
                // the sweep began (its start passed, the call done, someone sent): Today lists it while it runs ("Evening sweep under way")
                if (!area.StartNoted && area.Called && area.Step == CallStep.Done && !area.Summarized && area.Skip == null && area.Sent > 0 &&
                    area.HillClosedAt == 0 && area.SweepStart != 0 && SkiLiftDayRules.AtOrAfter(now, area.SweepStart))
                {
                    area.StartNoted = true;
                    SkiResortDaySystem.Current?.NotePatrolSweepStart(area.Sign, area.OpenTrails);
                }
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
            double need0 = double.NaN;   // the earliest NeedHourOf with a zero allowance (NeedHourOf is linear in it)
            area.WalkFactor = m_WalkMemory.Factor;   // the call plans each walk with this city's slowest measured ratio
            area.WalkText = m_WalkMemory.Text();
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
                // the walk from this lift's trip target to its loading point, against its LastBoard (the closing + LapEndHours less the
                // shortest ride)
                float walk = WalkToLineM(sign, carrier, m_Bases[i], out _);
                if (float.IsNaN(walk))
                    continue;
                double lastBoard = close + PatrolSweepRules.LapEndHours - m_Riders.ShortestRideFramesAt(m_Bases[i]) / SkiDayRules.FramesPerHour;
                double n = PatrolSweepRules.NeedHourOf(lastBoard, walk, 0.0);
                if (!double.IsNaN(n) && (double.IsNaN(need0) || n < need0))
                {
                    need0 = n;
                    area.NeedLift = m_Bases[i];
                    area.NeedWalkM = walk;
                }
            }
            area.PlanClose = close;
            area.BaseCallHour = PatrolSweepRules.CallHourOf(close, longest / SkiDayRules.FramesPerHour);
            area.LongestRideHours = longest / SkiDayRules.FramesPerHour;
            // a night close's roster while today's whole day shift is on duty (the on-duty picks stay for the sweep)
            area.DayShiftEndHour = m_EconomyQuery.CalculateEntityCount() == 1
                ? PatrolSweepRules.EarliestDayShiftEndHour(m_EconomyQuery.GetSingleton<EconomyParameterData>().m_WorkDayEnd) : double.NaN;
            // one allowance for every called-in pick of the day, this city's own (the worst case: the call is planned as if every pick came
            // from home); while nothing is measured since the load, the largest whose call is still ahead (PatrolSweepRules.UnmeasuredAllowance)
            double unmeasured = PatrolSweepRules.UnmeasuredAllowance(hour, close, area.LongestRideHours, need0, area.DayShiftEndHour);
            area.TripHours = m_TripMemory.AllowanceFor(unmeasured);
            area.TripText = m_TripMemory.Text(unmeasured);
            m_PlanTripHours = area.TripHours;
            area.NeedHour = double.IsNaN(need0) ? double.NaN : need0 - area.TripHours;
            area.TripCallHour = PatrolSweepRules.CallHourFor(close, area.LongestRideHours, area.NeedHour);
            area.ShiftRosterHour = PatrolSweepRules.RosterCallHour(close, area.TripCallHour, area.DayShiftEndHour);
            // the roster runs no later than the walker roster (13:00), so a caller from home can walk from then; the pick rules keep the
            // roster (CallStaff)
            area.CallHour = PatrolSweepRules.RosterHour(close, area.ShiftRosterHour);
            return area.CallHour;
        }

        /// <summary>Keeps the part of the night-run wait that delayed the call: the held passes at or after the plan's call hour
        /// (PatrolSweepRules.DelayedWaitFrom). A wait before the call hour (a morning load before a 13:00 call) is not named.</summary>
        private static void JudgeWait(Area area, double callHour, uint now)
        {
            area.NightWaitJudged = true;
            int first = PatrolSweepRules.DelayedWaitFrom(area.NightWaitHours, callHour);
            if (first >= 0)
            {
                area.NightWaitPasses = area.NightWaitHours.Count - first;
                area.NightWaitFrom = area.NightWaitFrames[first];
                area.NightWaitEnd = now == 0 ? 1u : now;
            }
            area.NightWaitHours.Clear();
            area.NightWaitFrames.Clear();
        }

        /// <summary>The day's reset of the waits after a load (an area not called that day keeps its Area).</summary>
        private static void ClearWait(Area area)
        {
            area.NightWaitHours.Clear();
            area.NightWaitFrames.Clear();
            area.NightWaitFrom = area.NightWaitEnd = 0;
            area.NightWaitPasses = area.SettlePasses = 0;
            area.NightWaitJudged = false;
        }

        /// <summary>The hidden walk (m) from the trip target of the lift at <paramref name="baseStation"/> (TargetNear) to its loading
        /// point; NaN when there is no target.</summary>
        private float WalkToLineM(Entity sign, Entity carrier, Entity baseStation, out Entity target)
        {
            target = TargetNear(sign, carrier, baseStation);
            if (target == Entity.Null || !EntityManager.TryGetComponent(target, out Transform tt))
                return float.NaN;
            return math.distance(tt.m_Position.xz, m_Riders.PatrolLoadPoint(baseStation).xz);
        }

        /// <summary>AnyOut for one area: its groomers stay parked (GroomerRules.WorkNow).</summary>
        internal bool AnyOutOf(Entity sign) => m_Armed && !m_Disabled && OutOf(sign) > 0;

        /// <summary>Some patroller of any area is still out (called or taken): the floods stay lit (DarkSignalRules.FloodsWanted).
        /// EndSweep finishes every one by the hard end. Main thread, no allocation.</summary>
        internal bool AnyOut()
        {
            if (!m_Armed || m_Disabled)
                return false;
            foreach (Patroller p in m_ByCitizen.Values)
                if (p.Stage == Stage.Called || p.Stage == Stage.Taken)
                    return true;
            return false;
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
            FlushHeld(area, " (held for the day's [call] line, which never came)");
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

        /// <summary>The area's hill closed since the call (SkiLiftChargeSystem.IsAreaClosed: no counted run for one game hour, the lifts
        /// hold). A call still in its plan stops (no sweep today). Otherwise every patroller in line leaves through the line pass, every
        /// one on its way stands down (its vanilla trip goes on), no further send is made; one on a chair or a trail ends by its own rules.
        /// The summary then counts the trails not swept as closed since the call and asks no chirp. One [closed] line.</summary>
        private void HillClosed(Area area, uint now)
        {
            area.HillClosedAt = now == 0 ? 1u : now;
            string at = ClockOf(now, now);
            if (area.Step != CallStep.Send && area.Step != CallStep.Done)
            {
                SkipArea(area, $"its hill closed at {at} during the call (no counted run for one game hour)");
                return;
            }
            int released = 0, riding = 0, stoodDown = 0, notSent = 0;
            m_Scratch.Clear();
            foreach (Patroller p in m_ByCitizen.Values)
                if (p.Sign == area.Sign && (p.Stage == Stage.Called || p.Stage == Stage.Taken))
                    m_Scratch.Add(p);
            foreach (Patroller p in m_Scratch)
            {
                if (p.Stage == Stage.Called)
                {
                    Finish(p, Stage.StoodDown, $"stood down on its way: its hill closed at {at} (its trip goes on as vanilla's)");
                    stoodDown++;
                }
                else if (m_Riders.PatrolInLine(p.Body) && m_Riders.ReleasePatroller(p.Body))
                {
                    Finish(p, Stage.Done, $"in line when its hill closed at {at}: it leaves through the line pass");
                    released++;
                }
                else
                    riding++;
            }
            for (int i = area.NextSend; i < area.Sends.Count; i++)
            {
                Send s = area.Sends[i];
                if (s.Done)
                    continue;
                s.Done = true;
                area.Sends[i] = s;
                notSent++;
            }
            area.NextSend = area.Sends.Count;
            AreaLog(area, $"Patrol [closed] area {Name(area.Sign)}: the hill closed at {at}, after the call at {ClockOf(now, area.CallFrame)} " +
                          $"(no counted run for one game hour, the lifts hold): {released} patroller(s) in line released, {stoodDown} on their way " +
                          $"stood down, {riding} riding or skiing left to finish, {notSent} send(s) not made; the trails not swept count as closed " +
                          "since the call and no chirp follows");
            if (area.Step == CallStep.Send)
                FinishCall(area, now);
        }

        // ================================================================ the call (sliced)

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
            area.ClosedAtCall = m_Charge.IsAreaClosed(sign);   // only a closing after the call stops the sweep (HillClosed)
            if (!SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, night, out uint closing, m_Daylight.DayClose))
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
                area.CatTracksAtCall += runs.RemoveAll(r => !PatrolSweepRules.SweepTrail(IsCatTrack(r), true));   // a cat track is no sweep trail (PatrolSweepRules.SweepTrail)
                int listed = runs.Count;
                runs.RemoveAll(r => !SnowOpen(r));   // a trail its snow closed is no open trail (the signs show it closed)
                area.SnowClosedAtCall += listed - runs.Count;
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
                SkipArea(area, $"no open trail at a lift top ({area.SnowClosedAtCall} listing(s) closed by their snow, {area.CatTracksAtCall} cat track(s) left out)");
                return;
            }
            area.Step = CallStep.Staff;
        }

        private void CallStaff(Area area, uint now, double hour)
        {
            EntityManager em = EntityManager;
            // The carrier's staff on duty, then the ones at home who can be called in, ranked (reads only).
            var staff = new List<Entity>();
            var ranks = new List<uint>();
            var ids = new List<int>();
            var home = new List<Entity>();
            var homeRanks = new List<uint>();
            var homeIds = new List<int>();
            var homeAt = new List<Entity>();   // each called-in candidate's home building
            var homeCar = new List<bool>();    // vanilla's car reservation would give it a car (HasCarFor)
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
                        // nearest home first (the straight distance to the carrier), not the seed. by the caller's own trip first
                        // (CallerRank: with a car or a walk within the allowance, nearest first; a long walk after them)
                        home.Add(c);
                        homeAt.Add(homeBuilding);
                        bool car = HasCarFor(c, homeBuilding);   // a parked car near home
                        homeCar.Add(car);
                        float toCarrier = em.TryGetComponent(homeBuilding, out Transform ht) ? math.distance(ht.m_Position.xz, carrierAt.xz) : float.NaN;
                        homeRanks.Add(PatrolSweepRules.CallerRank(PatrolSweepRules.CallerTripHours(car, toCarrier, area.TripHours), toCarrier));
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
            // one standby from home per pick from home (the next homes in rank order), sent with it to the same target; the first arrivals
            // take the lifts (TryTake, PatrolSweepRules.ChooseLift). Each pick from home and each standby is drawn per lift from the
            // candidates at home in CallerRank order, the first not predicted late for that lift with its own trip (CallerTripHours: the
            // allowance with a car, else the walk), sent at the roster at the earliest; a caller on foot is called that much earlier. A
            // slot nobody at home can make stays open: on-duty staff only at the shift roster (OpenSlotFirstTryOnDuty), then the full search at
            // its lift's call (PickReplacement: on-duty staff, or a caller who can make it).
            int calledInPicks = 0;
            foreach (int idx in picked)
                if (idx >= area.OnDuty)
                    calledInPicks++;
            int standbyLeft = PatrolSweepRules.StandbyCount(calledInPicks, home.Count - calledInPicks);
            var homePool = new List<int>();   // indices into the called-in lists, CallerRank order
            PatrolSweepRules.Pick(homeRanks, homeIds, home.Count, homePool);
            var used = new bool[home.Count];
            // the pick reads from the roster (the same callers, standbys and open slots as before); only the calls move
            double pickRoster = double.IsNaN(area.ShiftRosterHour) ? area.CallHour : area.ShiftRosterHour;
            double earliest = Math.Max(hour, pickRoster);
            // the next candidate at home who can still stand in line for this lift (-1: none); its distance and trip
            int DrawCaller(float3 targetAt, double lastBoardHour, float walkM, out float homeM, out double trip, out bool car)
            {
                homeM = float.NaN;
                trip = area.TripHours;
                car = false;
                foreach (int i in homePool)
                {
                    if (used[i])
                        continue;
                    float m = em.TryGetComponent(homeAt[i], out Transform hb) ? math.distance(hb.m_Position.xz, targetAt.xz) : float.NaN;
                    double t = PatrolSweepRules.CallerTripHours(homeCar[i], m, area.TripHours);
                    if (PatrolSweepRules.PredictedLate(earliest, lastBoardHour, walkM, t))
                        continue;
                    used[i] = true;
                    homeM = m;
                    trip = t;
                    car = homeCar[i];
                    return i;
                }
                return -1;
            }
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
                // this lift's own call: the plain call, or earlier for its walk to the line (never before the area's call). a called-in
                // pick's trip at the day's allowance (this city's own); an on-duty pick's at the plain allowance (TripAllowanceHours) from the carrier, but it
                // leaves before its own shift ends (DutyDueHour: it never goes home first)
                double lastBoardHour = area.CloseHour + PatrolSweepRules.LapEndHours - ride / SkiDayRules.FramesPerHour;
                double due = Math.Max(pickRoster, PatrolSweepRules.CallHourFor(area.CloseHour, area.LongestRideHours,
                    PatrolSweepRules.NeedHourOf(lastBoardHour, walkM, area.TripHours)));
                double dutyNeed = PatrolSweepRules.CallHourFor(area.CloseHour, area.LongestRideHours,
                    PatrolSweepRules.NeedHourOf(lastBoardHour, walkM, PatrolSweepRules.TripAllowanceHours));
                int planned = 0, calledIn = 0, standbyHere = 0, withCar = 0, onFoot = 0, open = 0;
                double footMin = double.NaN, footMax = double.NaN, footDue = double.NaN, carDue = double.NaN, openTry = double.NaN;
                bool openDuty = false;
                var dutyAt = new StringBuilder();
                // a pick from home (or its standby) for this lift, with its own trip and call. called for its slowest plausible mode, on
                // foot (PatrolSweepRules.CallerCallHour), whatever its car promises: a car at the roster is no promise
                void AddCaller(int h, float homeM, double trip, bool car, bool isStandby)
                {
                    bool foot = PatrolSweepRules.PlannedOnFoot(car, homeM, area.TripHours);
                    // from the roster (the walker roster), not the shift roster: the one hour that moves
                    double callerDue = PatrolSweepRules.CallerCallHour(area.CallHour, area.CloseHour, area.LongestRideHours, lastBoardHour, walkM,
                        homeM, area.TripHours, area.WalkFactor);   // the walk scaled for the call (WalkMemory)
                    if (car)
                        carDue = double.IsNaN(carDue) ? callerDue : Math.Min(carDue, callerDue);
                    area.Sends.Add(new Send
                    {
                        Citizen = home[h], Base = b, Target = target, BoardAt = boardAt, LastBoard = lastBoard, CalledIn = true,
                        HomeM = homeM, WalkM = walkM, DueHour = callerDue, ShiftEndH = double.NaN, Standby = isStandby,
                        TripH = trip, OnFoot = foot, Car = car,
                    });
                    if (car)
                        withCar++;
                    if (foot)
                    {
                        onFoot++;
                        footMin = double.IsNaN(footMin) ? trip : Math.Min(footMin, trip);
                        footMax = double.IsNaN(footMax) ? trip : Math.Max(footMax, trip);
                        footDue = double.IsNaN(footDue) ? callerDue : Math.Min(footDue, callerDue);
                    }
                }
                for (int j = 0; j < perLift[k] && next < picked.Count; j++)
                {
                    int idx = picked[next++];
                    bool fromHome = idx >= area.OnDuty;
                    planned++;
                    if (fromHome)
                    {
                        int h = DrawCaller(targetAt, lastBoardHour, walkM, out float homeM, out double trip, out bool car);
                        if (h < 0)
                        {
                            // nobody at home is predicted in time: the slot stays open. Its first try at the shift roster takes on-duty
                            // staff only (OpenSlotFirstTryOnDuty: only when that comes after this roster); its lift's call then runs the
                            // full search (PickReplacement)
                            double tryAt = PatrolSweepRules.OpenSlotTryHour(earliest, due);
                            bool dutyTry = PatrolSweepRules.OpenSlotFirstTryOnDuty(tryAt, due, hour);
                            openTry = double.IsNaN(openTry) ? tryAt : Math.Min(openTry, tryAt);
                            openDuty |= dutyTry;
                            area.Sends.Add(new Send
                            {
                                Citizen = Entity.Null, Base = b, Target = target, BoardAt = boardAt, LastBoard = lastBoard, WalkM = walkM,
                                HomeM = float.NaN, DueHour = dutyTry ? tryAt : due, OpenCall = due, DutyTry = dutyTry,
                                ShiftEndH = double.NaN, Open = true, Why = "nobody at home predicted in line in time at the roster",
                            });
                            open++;
                            continue;
                        }
                        AddCaller(h, homeM, trip, car, false);
                        calledIn++;
                        if (standbyLeft > 0)
                        {
                            // its standby, to the same target
                            int sh = DrawCaller(targetAt, lastBoardHour, walkM, out float sHomeM, out double sTrip, out bool sCar);
                            if (sh >= 0)
                            {
                                AddCaller(sh, sHomeM, sTrip, sCar, true);
                                standbyLeft--;
                                area.Standbys++;
                                standbyHere++;
                            }
                        }
                        continue;
                    }
                    float dutyM = em.TryGetComponent(area.Carrier, out Transform ft) ? math.distance(ft.m_Position.xz, targetAt.xz) : float.NaN;
                    double shiftEnd = ShiftEndHourOf(staff[idx], hour);
                    double pickDue = PatrolSweepRules.DutyDueHour(pickRoster, dutyNeed, shiftEnd);
                    area.Sends.Add(new Send
                    {
                        Citizen = staff[idx], Base = b, Target = target, BoardAt = boardAt, LastBoard = lastBoard, CalledIn = false,
                        HomeM = dutyM, WalkM = walkM, DueHour = pickDue, ShiftEndH = shiftEnd,
                    });
                    dutyAt.Append(dutyAt.Length == 0 ? "" : ", ").Append(HourText(pickDue))
                          .Append(double.IsNaN(shiftEnd) ? " (shift end unknown)" : $" (shift ends {HourText(shiftEnd)})");
                }
                if (planned > 0)
                    area.LiftPlans.Add(new LiftPlan { Base = b, Target = target, BoardAt = boardAt, LastBoard = lastBoard, WalkM = walkM, Planned = planned });
                area.Log.Append($" lift {b.Index} ({trailsAt[k]} open trails): {planned} to {Name(target)} ({calledIn} called in from home" +
                                (standbyHere > 0 ? $" + {standbyHere} standby" : "") + ", " +
                                $"{planned - calledIn - open} on duty{(dutyAt.Length > 0 ? " leaving at " + dutyAt : "")}" +
                                (calledIn + standbyHere > 0 ? $"; from home {withCar} with a household car" +
                                    (withCar > 0 ? $" (called from {HourText(carDue)} for the walk without it)" : "") + $", {onFoot} on foot" +
                                    (onFoot > 0 ? $" ({footMin:0.0}-{footMax:0.0} h, called from {HourText(footDue)})" : "") : "") +
                                (open > 0 ? $"; {open} left open: nobody at home predicted in line in time, " +
                                    (openDuty ? $"first tried with on-duty staff at {HourText(openTry)}, else filled at its call" : "filled at its call") : "") + "), " +
                                $"move to the line {walkM:F0} m ({PatrolSweepRules.MoveHours(walkM):0.0} h at the patrol pace), its call from home at the allowance {HourText(due)}, " +
                                $"boarding from {ClockOf(now, boardAt)} ahead of the line, by {ClockOf(now, lastBoard)} at the latest, sweep from " +
                                $"{ClockOf(now, sweepStart)};");
            }
            area.Step = CallStep.Send;
            if (area.Sends.Count == 0)
                CallSend(area, now, hour);   // nothing to clock out: the [call] line now
            else
                Mod.Log.Info(PlanLine(area, hour));   // the [call] line waits for the last send: this line says what comes and when
        }

        /// <summary>The `Patrol [plan]` line at the roster (PatrolSweepRules.PlanLineText): the sends of the roster by kind and the hours
        /// of the first and the last send.</summary>
        private string PlanLine(Area area, double hour)
        {
            int onDuty = 0, fromHome = 0, standby = 0, open = 0;
            double first = double.NaN, last = double.NaN;
            foreach (Send s in area.Sends)
            {
                if (s.Open)
                    open++;
                else if (s.Standby)
                    standby++;
                else if (s.CalledIn)
                    fromHome++;
                else
                    onDuty++;
                double due = Math.Max(hour, s.DueHour);
                double end = s.Open && !double.IsNaN(s.OpenCall) ? Math.Max(due, s.OpenCall) : due;   // an open slot's own call comes last
                first = double.IsNaN(first) ? due : Math.Min(first, due);
                last = double.IsNaN(last) ? end : Math.Max(last, end);
            }
            return PatrolSweepRules.PlanLineText(Name(area.Sign), HourText(hour), area.Sends.Count, onDuty, fromHome, standby, open,
                                                 HourText(first), HourText(last));
        }

        /// <summary>A send is due: the next one's lift call hour has come (the sends are in the roster's order; SendDue looks at
        /// all).</summary>
        private static bool SendDue(Area area, double hour)
        {
            for (int i = area.NextSend; i < area.Sends.Count; i++)
                if (!area.Sends[i].Done && hour >= area.Sends[i].DueHour)
                    return true;
            return area.NextSend >= area.Sends.Count;
        }

        /// <summary>One clock-out per pass (the structural write), each at its lift's call hour; the [call] line after the last. the pick
        /// is read again at its send (on duty or free at home: an on-duty pick may have gone home since the area's call, and the other way
        /// round), and a called-in one first gets vanilla's car reservation, its trip one pass later.</summary>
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
                if (s.Citizen == Entity.Null && s.DutyTry && LiftNeeds(area, s.Base) && !OpenSlotDutyTry(area, ref s, now, hour))
                {
                    area.Sends[at] = s;   // nobody free on duty: the slot waits for its own call (s.DueHour) and the full search then
                    FinishCall(area, now);
                    return;
                }
                if (s.Citizen == Entity.Null && !PickReplacement(area, ref s, now))
                {
                    area.Sends[at] = s;   // no free staff member can still reach the line (PickReplacement logged it; s.Done)
                    while (area.NextSend < area.Sends.Count && area.Sends[area.NextSend].Done)
                        area.NextSend++;
                    FinishCall(area, now);
                    return;
                }
                int now2 = Availability(s.Citizen, area.Carrier, out _, out _);
                if (now2 == 2 && !s.SwapTried)
                {
                    // the late roster: a staff member on duty now (an evening shift that came in since the roster) goes instead
                    s.SwapTried = true;
                    if (OnDutyInstead(area, ref s, now, hour))
                        now2 = 1;
                }
                if (now2 == 0 && s.Open && !double.IsNaN(s.OpenCall) && hour < s.OpenCall - 1e-9)
                {
                    // an open slot filled before its own call whose staff member is no longer free: the slot keeps its own call
                    // and the full search then (not a replacement now)
                    area.NoLongerFree++;
                    s.Why += $"; citizen {Name(s.Citizen)} no longer free at {ClockOf(now, now)}";
                    s.Citizen = Entity.Null;
                    s.CalledIn = s.CarAsked = s.Car = s.OnFoot = s.CarGone = false;
                    s.DutyTry = false;
                    s.DueHour = s.OpenCall;
                    s.TripH = 0.0;
                    s.ShiftEndH = double.NaN;
                    s.HomeM = float.NaN;
                }
                else if (now2 == 0)
                {
                    area.NoLongerFree++;
                    // neither on duty nor free at home at its lift's call: the next free staff member, once (within the day's bound)
                    if (s.Replaces == Entity.Null && area.Replacements < area.Jobs)
                    {
                        area.Replacements++;
                        s.Replaces = s.Citizen;
                        s.Citizen = Entity.Null;
                        s.CarAsked = false;
                        s.Why = "no longer free at its lift's call";
                    }
                    else
                        s.Done = true;
                }
                else if (now2 == 2 && !s.CarAsked)
                {
                    s.CalledIn = true;
                    AskCar(s.Citizen);   // the trip next pass, after vanilla's reserve job ran
                    s.CarAsked = true;
                }
                else if (now2 == 2 && s.Car && !CarAtSend(area, ref s, now))
                {
                    // its car is gone at the send and its walk comes too late: a stand-in goes instead (its own send follows)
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
            // a called-in pick's own trip (CallerTripHours at its pick; 0: the day's allowance)
            double tripH = s.CalledIn ? (s.TripH > 0.0 ? s.TripH : area.TripHours) : PatrolSweepRules.TripAllowanceHours;
            if (SendOut(s.Citizen, s.Target, s.CalledIn))
            {
                m_ByCitizen[s.Citizen] = new Patroller
                {
                    Citizen = s.Citizen, Sign = area.Sign, Carrier = area.Carrier, Base = s.Base, Target = s.Target, BoardAt = s.BoardAt,
                    LastBoard = s.LastBoard, BoardEnd = s.LastBoard, Stage = Stage.Called, HadHome = HasHome(s.Citizen), CalledIn = s.CalledIn,
                    Home = HomeOf(s.Citizen), SentAt = now == 0 ? 1u : now, HomeM = s.HomeM, WalkM = s.WalkM, CarAsked = s.CarAsked,
                    TripH = tripH, ShiftEndH = s.ShiftEndH, Replaces = s.Replaces,
                    Standby = s.Standby, InsteadOf = s.InsteadOf,
                    OnFoot = s.CalledIn && s.OnFoot, CarPlanned = s.CalledIn && s.Car, CarKept = s.CalledIn && KeepsCar(s.Citizen),
                    CarM = s.CalledIn ? CarFromHomeM(CarFor(s.Citizen), HomeOf(s.Citizen)) : float.NaN,
                    CarParked = s.CalledIn && EntityManager.HasComponent<Game.Vehicles.ParkedCar>(CarFor(s.Citizen)),
                    CarGoneAtSend = s.CalledIn && s.CarGone,
                };
                area.Sent++;
                if (area.CallLogged)
                    m_Sent++;   // a replacement after the [call] line
                if (s.Replaces != Entity.Null)
                    area.ReplacedSent++;   // the [sweep] line counts the replacements that went
                if (s.Replaces != Entity.Null || s.Open)
                    AreaLog(area, $"Patrol [replace] area {Name(area.Sign)} lift {Name(s.Base)}: " +
                                 (s.Open ? $"open slot ({s.Why}) filled by " : $"citizen {Name(s.Replaces)} ({s.Why}) replaced by ") +
                                 $"citizen {Name(s.Citizen)} " + (s.CalledIn ? $"called in from home {s.HomeM:F0} m from the target" : $"on duty, the carrier {s.HomeM:F0} m from the target") +
                                 $", trip allowance {tripH:0.00} h{(s.CalledIn && s.OnFoot ? " (on foot)" : "")}, sent {ClockOf(now, now)}, " +
                                 $"in line by {ClockOf(now, s.LastBoard)} at the latest ({area.Replacements} of {area.Jobs} replacements asked today)");
            }
        }

        /// <summary>The late roster: a free staff member on duty at the carrier now (not picked or sent today, the lowest rank), at the
        /// send of the pick from home in <paramref name="s"/> (PatrolSweepRules.LateRosterOf). An open slot of the area waits: the staff
        /// member fills it when it can still stand in line there with an on-duty trip (OpenSlotFor), and the pick from home still goes
        /// (false). No open slot waits: it goes instead of the pick from home when it can still stand in line there (true); that one is
        /// not sent now. The roster (13:00) finds the day shift; an evening-shift worker comes in about 15:00-17:00, when most picks
        /// from home with a short walk are due (a long walk goes from 13:00). False (nothing changed) when nobody is on duty and free.
        /// One [late roster] line.</summary>
        private bool OnDutyInstead(Area area, ref Send s, uint now, double hour)
        {
            EntityManager em = EntityManager;
            if (!em.Exists(area.Carrier) || !em.HasBuffer<Employee>(area.Carrier))
                return false;
            // the open slots that still wait for a staff member (none sent to them yet, the lift still short)
            var openAt = new List<int>(4);
            var openLastBoard = new List<uint>(4);
            var openMove = new List<uint>(4);
            for (int i = 0; i < area.Sends.Count; i++)
            {
                Send o = area.Sends[i];
                if (o.Open && !o.Done && o.Citizen == Entity.Null && LiftNeeds(area, o.Base))
                {
                    openAt.Add(i);
                    openLastBoard.Add(o.LastBoard);
                    openMove.Add(PatrolSweepRules.MoveFrames(o.WalkM));
                }
            }
            int slot = PatrolSweepRules.OpenSlotFor(openLastBoard, openMove, now);
            PatrolSweepRules.LateRoster plan = PatrolSweepRules.LateRosterOf(openAt.Count > 0, slot >= 0,
                PatrolSweepRules.CanStillReach(now, PatrolSweepRules.TripAllowanceHours, PatrolSweepRules.MoveFrames(s.WalkM), s.LastBoard));
            if (plan == PatrolSweepRules.LateRoster.None)
                return false;
            var taken = new HashSet<Entity>();
            foreach (Send o in area.Sends)
            {
                if (o.Citizen != Entity.Null)
                    taken.Add(o.Citizen);
                if (o.InsteadOf != Entity.Null)
                    taken.Add(o.InsteadOf);
            }
            DynamicBuffer<Employee> employees = em.GetBuffer<Employee>(area.Carrier, true);
            var workers = new List<Entity>(employees.Length);
            for (int i = 0; i < employees.Length; i++)
                workers.Add(employees[i].m_Worker);
            Entity best = Entity.Null;
            uint bestRank = uint.MaxValue;
            foreach (Entity c in workers)
            {
                if (taken.Contains(c) || Availability(c, area.Carrier, out ushort seed, out _) != 1)
                    continue;
                uint rank = PatrolSweepRules.RankOf(seed);
                if (best == Entity.Null || rank < bestRank || (rank == bestRank && c.Index < best.Index))
                {
                    best = c;
                    bestRank = rank;
                }
            }
            if (best == Entity.Null)
                return false;
            if (plan == PatrolSweepRules.LateRoster.FillOpen)
            {
                FillOpenSlot(area, openAt[slot], best, s, now, hour);
                return false;   // s is unchanged: the pick from home goes
            }
            Entity fromHome = s.Citizen;
            s.InsteadOf = fromHome;
            s.Citizen = best;
            s.CalledIn = false;
            s.CarAsked = false;
            s.ShiftEndH = ShiftEndHourOf(best, hour);
            s.HomeM = em.TryGetComponent(area.Carrier, out Transform ct) && em.TryGetComponent(s.Target, out Transform tt)
                ? math.distance(ct.m_Position.xz, tt.m_Position.xz) : float.NaN;
            area.Swaps++;
            AreaLog(area, $"Patrol [late roster] area {Name(area.Sign)} lift {Name(s.Base)}: citizen {Name(best)} on duty now goes instead of " +
                         $"citizen {Name(fromHome)} {(s.Standby ? "(standby) " : "")}from home (not sent now; it stays free for a replacement), the carrier {s.HomeM:F0} m from the target, " +
                         $"sent {ClockOf(now, now)}, in line by {ClockOf(now, s.LastBoard)} at the latest" +
                         (double.IsNaN(s.ShiftEndH) ? "" : $", its shift ends {HourText(s.ShiftEndH)}"));
            return true;
        }

        /// <summary>The late roster fills the open slot at <paramref name="at"/> with <paramref name="onDuty"/>, a staff member on duty
        /// since the roster. Its send follows at once (CallSend), as for any stand-in. <paramref name="fromHome"/> is the pick from home
        /// whose send found it; that pick still goes. One [late roster] line.</summary>
        private void FillOpenSlot(Area area, int at, Entity onDuty, in Send fromHome, uint now, double hour)
        {
            Send o = area.Sends[at];
            ApplyStandIn(area, ref o, new StandIn { Best = onDuty, Kind = 1 });   // on duty: from the carrier, sent at once
            o.DutyTry = false;
            o.ShiftEndH = ShiftEndHourOf(onDuty, hour);
            o.Why += $"; on duty since the roster, found at the send of citizen {Name(fromHome.Citizen)} from home {ClockOf(now, now)}";
            area.Sends[at] = o;
            AreaLog(area, $"Patrol [late roster] area {Name(area.Sign)} lift {Name(o.Base)}: citizen {Name(onDuty)} on duty now fills an open slot " +
                         $"of the lift (no swap: citizen {Name(fromHome.Citizen)} {(fromHome.Standby ? "(standby) " : "")}from home still goes to lift " +
                         $"{Name(fromHome.Base)}), the carrier {o.HomeM:F0} m from the target, sent next, in line by {ClockOf(now, o.LastBoard)} at the latest" +
                         (double.IsNaN(o.ShiftEndH) ? "" : $", its shift ends {HourText(o.ShiftEndH)}"));
        }

        /// <summary>The first try of an open slot (Send.DutyTry), at the shift roster: a free staff member on duty now who can still
        /// stand in line (FindStandIn, on-duty staff only). True: <paramref name="s"/> goes to that staff member now. False: nobody free
        /// on duty; the slot keeps its own call and the full search then (PickReplacement).</summary>
        private bool OpenSlotDutyTry(Area area, ref Send s, uint now, double hour)
        {
            s.DutyTry = false;
            if (FindStandIn(area, s, now, out StandIn r) && r.Kind == 1)
            {
                ApplyStandIn(area, ref s, r);
                s.ShiftEndH = ShiftEndHourOf(r.Best, hour);
                s.Why += $"; its first try, on-duty staff only, at {HourText(hour)}";
                return true;
            }
            s.DueHour = s.OpenCall;
            s.Why += $"; nobody free on duty at its first try {HourText(hour)}";
            return false;
        }

        /// <summary>The replacement for <paramref name="s"/>.Replaces: the next free staff member of the carrier who can still stand in
        /// line before the lift's LastBoard (PatrolSweepRules.CanStillReach with its own trip: an on-duty one at TripAllowanceHours from
        /// the carrier, one at home at the day's allowance), on duty first (lowest rank), then the nearest home. None picked or sent
        /// already today. False (and <paramref name="s"/> Done, one `Patrol [replace]` line) when nobody can make it. the search is
        /// FindStandIn (the send's car check uses it too).</summary>
        private bool PickReplacement(Area area, ref Send s, uint now)
        {
            string who = s.Open ? $"open slot ({s.Why})" : $"citizen {Name(s.Replaces)} ({s.Why})";   // a slot left open at the roster
            string notDone = s.Open ? "not filled" : "not replaced";
            if (!LiftNeeds(area, s.Base))
            {
                // a standby (or an on-duty pick) took the place since the replacement was asked; the cover named
                s.Done = true;
                int planned = 0;
                foreach (LiftPlan l in area.LiftPlans)
                    if (l.Base == s.Base)
                        planned = l.Planned;
                AreaLog(area, $"Patrol [replace] area {Name(area.Sign)} lift {Name(s.Base)}: {who} {notDone}: not needed, the lift " +
                             $"covered by {planned - ShortAtBase(area, s.Base)} of {planned} planned ({area.Replacements} of {area.Jobs} replacements asked today)");
                return false;
            }
            if (!FindStandIn(area, s, now, out StandIn r))
            {
                s.Done = true;
                AreaLog(area, $"Patrol [replace] area {Name(area.Sign)} lift {Name(s.Base)}: {who} {notDone}: {NoStandInText(area, s, now, r)}; " +
                             $"{area.Replacements} of {area.Jobs} replacements asked today)");
                return false;
            }
            ApplyStandIn(area, ref s, r);
            return true;
        }

        /// <summary>A free staff member FindStandIn found, and what the search saw.</summary>
        private struct StandIn
        {
            public Entity Best, Home;
            public int Kind, HomeLate;   // Kind 1: on duty, 2: at home
            public int DutyFree, AtHome; // the carrier's staff on duty and at home, not in the day's sends (counted when searched)
            public bool Searched;        // the staff were read (on duty or from home could still make it)
            public double Trip;
            public bool Car, DutyOk, HomeOk;
        }

        /// <summary>The search of PickReplacement: the next free staff member of the carrier (not in the day's sends) who can still stand
        /// in line for <paramref name="s"/> before its LastBoard, on duty first (lowest rank), then at home by CallerRank with its own trip
        /// (one predicted late is counted in HomeLate). Reads only.</summary>
        private bool FindStandIn(Area area, in Send s, uint now, out StandIn r)
        {
            EntityManager em = EntityManager;
            r = default;
            r.Trip = area.TripHours;
            uint move = PatrolSweepRules.MoveFrames(s.WalkM);
            r.DutyOk = PatrolSweepRules.CanStillReach(now, PatrolSweepRules.TripAllowanceHours, move, s.LastBoard);
            r.HomeOk = PatrolSweepRules.CanStillReach(now, area.TripHours, move, s.LastBoard);
            var taken = new HashSet<Entity>();
            foreach (Send o in area.Sends)
                if (o.Citizen != Entity.Null)
                    taken.Add(o.Citizen);
            uint bestRank = uint.MaxValue;
            float3 targetAt = em.TryGetComponent(s.Target, out Transform targetT) ? targetT.m_Position : new float3(float.NaN);
            if ((r.DutyOk || r.HomeOk) && em.Exists(area.Carrier) && em.HasBuffer<Employee>(area.Carrier))
            {
                DynamicBuffer<Employee> employees = em.GetBuffer<Employee>(area.Carrier, true);
                var workers = new List<Entity>(employees.Length);
                for (int i = 0; i < employees.Length; i++)
                    workers.Add(employees[i].m_Worker);
                r.Searched = true;
                foreach (Entity c in workers)
                {
                    if (taken.Contains(c))
                        continue;
                    int kind = Availability(c, area.Carrier, out ushort seed, out Entity home);
                    if (kind == 1)
                        r.DutyFree++;   // the [replace] line names them
                    else if (kind == 2)
                        r.AtHome++;
                    if (kind == 1 && r.DutyOk)
                    {
                        uint rank = PatrolSweepRules.RankOf(seed);
                        if (r.Kind != 1 || rank < bestRank || (rank == bestRank && c.Index < r.Best.Index))
                        {
                            r.Best = c;
                            r.Kind = 1;
                            bestRank = rank;
                            r.Home = Entity.Null;
                        }
                    }
                    else if (kind == 2 && r.HomeOk && r.Kind != 1)
                    {
                        // with its own trip (CallerTripHours: the allowance with a car, else the walk); one predicted late is skipped
                        bool car = HasCarFor(c, home);   // a parked car near home
                        float m = em.TryGetComponent(home, out Transform ht) ? math.distance(ht.m_Position.xz, targetAt.xz) : float.NaN;
                        double trip = PatrolSweepRules.CallerTripHours(car, m, area.TripHours);
                        if (!PatrolSweepRules.CanStillReach(now, trip, move, s.LastBoard))
                        {
                            r.HomeLate++;
                            continue;
                        }
                        uint rank = PatrolSweepRules.CallerRank(trip, m);
                        if (r.Kind != 2 || rank < bestRank || (rank == bestRank && c.Index < r.Best.Index))
                        {
                            r.Best = c;
                            r.Kind = 2;
                            bestRank = rank;
                            r.Home = home;
                            r.Trip = trip;
                            r.Car = car;
                        }
                    }
                }
            }
            return r.Best != Entity.Null;
        }

        /// <summary>The [replace] / [mode] text when FindStandIn found nobody (without the closing replacements count).</summary>
        private string NoStandInText(Area area, in Send s, uint now, in StandIn r) =>
            PatrolSweepRules.NoStandInText(ClockOf(now, s.LastBoard), r.DutyOk, r.HomeOk, area.TripHours, r.HomeLate, r.Searched, r.DutyFree, r.AtHome);

        /// <summary><paramref name="s"/> goes to the stand-in FindStandIn found, at once (its car reservation first when it is called in
        /// from home).</summary>
        private void ApplyStandIn(Area area, ref Send s, in StandIn r)
        {
            EntityManager em = EntityManager;
            Entity from = r.Kind == 2 ? r.Home : area.Carrier;
            s.Citizen = r.Best;
            s.CalledIn = r.Kind == 2;
            s.CarAsked = false;
            s.DueHour = -1.0;
            s.ShiftEndH = double.NaN;
            s.TripH = r.Kind == 2 ? r.Trip : 0.0;
            s.Car = r.Kind == 2 && r.Car;
            s.OnFoot = r.Kind == 2 && !r.Car && r.Trip > area.TripHours;
            s.CarGone = false;
            s.HomeM = from != Entity.Null && em.TryGetComponent(from, out Transform ft) && em.TryGetComponent(s.Target, out Transform tt)
                ? math.distance(ft.m_Position.xz, tt.m_Position.xz) : float.NaN;
        }

        /// <summary>A caller planned with its car, read again at its send after vanilla's reservation ran (AskCar one pass earlier): its
        /// trip drives only with a kept, parked car (TripNeededSystem.cs:1169-1188 1.7.0f1). Without one it is planned on foot now
        /// (PatrolSweepRules.SendCarOf): sent on foot when it still stands in line by its last useful boarding; else a free staff member
        /// who can still make it goes instead (FindStandIn, within the day's replacements; the [replace] line follows at its send), and
        /// with none it goes on foot anyway (transit may still bring it: 879635:1 took 3.09 h of its 5.77 h walk). One [mode] line. True:
        /// send <paramref name="s"/> now; false: a stand-in's send follows (s changed).</summary>
        private bool CarAtSend(Area area, ref Send s, uint now)
        {
            EntityManager em = EntityManager;
            bool keeps = KeepsCar(s.Citizen);
            Entity car = CarFor(s.Citizen);
            bool parked = car != Entity.Null && em.HasComponent<Game.Vehicles.ParkedCar>(car);
            double foot = PatrolSweepRules.CallerCallTripHours(s.HomeM, area.TripHours, area.WalkFactor);   // the scaled walk
            bool footOk = PatrolSweepRules.CanStillReach(now, foot, PatrolSweepRules.MoveFrames(s.WalkM), s.LastBoard);
            PatrolSweepRules.SendCar plan = PatrolSweepRules.SendCarOf(s.Car, keeps, parked, footOk, s.Replaces != Entity.Null);
            if (plan == PatrolSweepRules.SendCar.Drive)
                return true;
            float carM = CarFromHomeM(car, HomeOf(s.Citizen));
            string carNow = car == Entity.Null ? "none free in its household" :
                keeps ? $"kept but not parked ({MetersText(carM)} m from home)" :
                $"not kept by vanilla's reservation ({(parked ? "parked" : "not parked")} {MetersText(carM)} m from home)";
            string head = $"Patrol [mode] area {Name(area.Sign)} lift {Name(s.Base)}: citizen {Name(s.Citizen)} called in from home {s.HomeM:F0} m " +
                          $"from the target, planned with its car at {s.TripH:0.00} h; at its send {ClockOf(now, now)} its car is {carNow}: planned on foot, " +
                          $"{foot:0.00} h, in line " + (footOk ? $"by its last useful boarding {ClockOf(now, s.LastBoard)}" : $"only after its last useful boarding {ClockOf(now, s.LastBoard)}");
            Entity original = s.Citizen;
            s.Car = false;
            s.CarGone = true;
            s.TripH = foot;
            s.OnFoot = PatrolSweepRules.PlannedOnFoot(false, s.HomeM, area.TripHours);
            if (plan == PatrolSweepRules.SendCar.OnFoot)
            {
                AreaLog(area, head + (footOk ? ": sent on foot" : ": it is itself a replacement, sent on foot"));
                return true;
            }
            StandIn r = default;
            if (area.Replacements < area.Jobs && FindStandIn(area, s, now, out r))
            {
                area.Replacements++;
                ApplyStandIn(area, ref s, r);
                s.Replaces = original;
                s.Why = $"its car gone at its send {ClockOf(now, now)}: {foot:0.00} h on foot, in line after {ClockOf(now, s.LastBoard)}";
                AreaLog(area, head + $": citizen {Name(r.Best)} {(r.Kind == 1 ? "on duty" : "at home")} goes instead (its [replace] line follows; " +
                              $"{area.Replacements} of {area.Jobs} replacements asked today)");
                return false;
            }
            AreaLog(area, head + (area.Replacements >= area.Jobs
                ? $": sent on foot anyway ({area.Replacements} of {area.Jobs} replacements asked today)"
                : $": sent on foot anyway ({NoStandInText(area, s, now, r)})"));
            return true;
        }

        private static string MetersText(float m) => float.IsNaN(m) ? "-" : m.ToString("F0", CultureInfo.InvariantCulture);

        /// <summary>A called-in pick needs a replacement (its trip dropped, still at home, clearly behind): the next free staff member,
        /// once per pick, at most the area's patrol jobs a day. The send goes through CallSend (one structural write per pass). every ask
        /// writes one [replace] line: a skipped ask here
        /// (PatrolSweepRules.ReplaceSkipOf, the lift's cover named), a queued one at its send (PickReplacement).</summary>
        private void RequestReplacement(Patroller p, string why)
        {
            bool hasArea = m_Areas.TryGetValue(p.Sign, out Area area);
            int asked = hasArea ? area.Replacements : 0, jobs = hasArea ? area.Jobs : 0;
            PatrolSweepRules.ReplaceSkip skip = PatrolSweepRules.ReplaceSkipOf(hasArea, hasArea && (area.Summarized || area.Skip != null), p.Replaced,
                                                                               p.Replaces != Entity.Null, p.Standby, asked, jobs);
            if (skip != PatrolSweepRules.ReplaceSkip.None)
            {
                if (skip == PatrolSweepRules.ReplaceSkip.AlreadyAsked)
                    return;   // the first ask's line stands
                p.Replaced = true;   // one line per patroller
                int planned = 0;
                int covered = hasArea ? CoveredByOthers(area, p, out planned) : 0;
                AreaLog(hasArea ? area : null, $"Patrol [replace] area {Name(p.Sign)} lift {Name(p.Base)}: citizen {Name(p.Citizen)} ({why}) " +
                                               PatrolSweepRules.ReplaceSkipText(skip, covered, planned, asked, jobs));
                return;
            }
            p.Replaced = true;
            area.Replacements++;
            area.Sends.Add(new Send
            {
                Citizen = Entity.Null, Replaces = p.Citizen, Base = p.Base, Target = p.Target, BoardAt = p.BoardAt, LastBoard = p.LastBoard,
                WalkM = p.WalkM, HomeM = float.NaN, DueHour = -1.0, ShiftEndH = double.NaN, Why = why,
            });
            area.Step = CallStep.Send;
        }

        private void FinishCall(Area area, uint now)
        {
            if (area.NextSend < area.Sends.Count)
                return;
            area.Step = CallStep.Done;
            if (area.CallLogged)
                return;   // a replacement's send; its own [replace] line
            area.CallLogged = true;
            m_Calls++;
            m_Sent += area.Sent;
            // why the call waited after the load (the night-run state, the load settle): only a wait that delayed it
            string waited = PatrolSweepRules.CallWaitText(area.SettlePasses, area.NightWaitPasses,
                area.NightWaitFrom != 0 ? ClockOf(now, area.NightWaitFrom) : "", ClockOf(now, area.NightWaitEnd != 0 ? area.NightWaitEnd : area.CallFrame));
            string when = $" called at {ClockOf(now, area.CallFrame)}:{waited} {area.TripText}; {area.WalkText}; " +
                (double.IsNaN(area.NeedHour) ? "no lift needs an earlier call for a called-in patroller" :
                    $"a called-in patroller of lift {Name(area.NeedLift)} (move to the line {area.NeedWalkM:F0} m, {PatrolSweepRules.MoveHours(area.NeedWalkM):0.0} h) " +
                    $"needs a call by {HourText(area.NeedHour)}") +
                $" (the lead alone: {HourText(area.BaseCallHour)}); the trips call at {HourText(area.TripCallHour)}" +
                (area.CallHour < area.ShiftRosterHour - 1e-6
                    ? $", the roster at {HourText(area.CallHour)}: the walker roster: callers from home are called for their walk from then (the pick and the on-duty sends keep the shift roster " +
                      $"{HourText(area.ShiftRosterHour)}, the day shift's earliest end {HourText(area.DayShiftEndHour)}; its on-duty staff stay for the sweep);"
                    : area.CallHour < area.TripCallHour - 1e-6
                    ? $", the roster at {HourText(area.CallHour)}: before the day shift's earliest end {HourText(area.DayShiftEndHour)} (its on-duty staff stay for the sweep);"
                    : $", the roster then (the day shift's earliest end {HourText(area.DayShiftEndHour)});");
            Mod.Log.Info($"Patrol [call] area {Name(area.Sign)}: {area.Jobs} patrol jobs on {Name(area.Carrier)}, {area.OnDuty} of " +
                         $"{area.Staff} staff on duty, {area.AtHome} free at home, {area.Sent} called of {area.Sends.Count} picked" +
                         (area.Standbys > 0 ? $" ({area.Standbys} of them standby from home: the first arrivals take the lifts)" : "") +
                         (area.NoLongerFree > 0 ? $" ({area.NoLongerFree} no longer free at their lift's call)" : "") +
                         $"; {area.OpenTrails} open trails at {area.Lifts} lift tops" + (area.SnowClosedAtCall > 0 ? $" ({area.SnowClosedAtCall} listing(s) left out: closed by their snow)" : "") +
                         $"; closing {ClockOf(now, area.Closing)}, laps end by {ClockOf(now, area.LapEnd)}, hard end " +
                         $"{ClockOf(now, area.HardEnd)};{when}{area.Log}; slowest slices (ms) {StepMaxText()} at frame {now}");
            FlushHeld(area, null);   // the day's [replace] / [late roster] / [patroller] lines written before this one
        }

        /// <summary>A Patrol line of the area's day: held until the day's [call] line is written, then in order. After the [call] line:
        /// written at once.</summary>
        private void AreaLog(Area area, string line)
        {
            if (area == null || area.CallLogged || area.Skip != null)
                Mod.Log.Info(line);
            else
                area.Held.Add(line);
        }

        /// <summary>Writes the held lines of the area's day (<paramref name="note"/>: appended to each when the [call] line never came, so
        /// a held line is never lost).</summary>
        private void FlushHeld(Area area, string note)
        {
            if (area == null || area.Held.Count == 0)
                return;
            foreach (string line in area.Held)
                Mod.Log.Info(note == null ? line : line + note);
            area.Held.Clear();
        }

        /// <summary>An on-duty citizen's own shift end (game hour from <paramref name="hour"/>, may pass 24): vanilla's end of its shift
        /// (WorkerSystem.GetTimeToWork without the commute, 1.7.0f1 WorkerSystem.cs:400-424: m_WorkDayEnd plus the citizen's offset,
        /// rounded to the hour; the evening and night shifts later). NaN when the citizen, its Worker or the economy parameters are
        /// missing.</summary>
        private double ShiftEndHourOf(Entity citizen, double hour)
        {
            EntityManager em = EntityManager;
            if (m_EconomyQuery.CalculateEntityCount() != 1 || !em.TryGetComponent(citizen, out Citizen z) || !em.TryGetComponent(citizen, out Worker w))
                return double.NaN;
            EconomyParameterData economy = m_EconomyQuery.GetSingleton<EconomyParameterData>();
            float2 t = WorkerSystem.GetTimeToWork(z, w, ref economy, false);
            double d = PatrolSweepRules.HoursToShiftEnd(t.y, hour);
            return double.IsNaN(d) ? double.NaN : hour + d;
        }

        /// <summary>Vanilla's car reservation for a called-in pick, before its trip (the send follows one pass, 64 frames, later;
        /// CitizenBehaviorSystem's reserve job drains the queue every 16 frames). The WorkerSystem / SkiDaySystem handshake:
        /// GetCarReserveQueue's writers completed, then one Enqueue each; vanilla's job skips a child, a citizen that already keeps a car
        /// and one whose bicycle is away, and reserves only a free household car (CitizenBehaviorSystem.cs:84-118 1.7.0f1). Writes nothing
        /// itself.</summary>
        private void AskCar(Entity citizen)
        {
            Unity.Collections.NativeQueue<Entity>.ParallelWriter q = m_Behavior.GetCarReserveQueue(out Unity.Jobs.JobHandle deps);
            deps.Complete();
            q.Enqueue(citizen);
        }

        /// <summary>A called-in caller would travel by car: the car its trip would use (CarFor) is parked (TripNeededSystem.cs:1169-1188
        /// 1.7.0f1: only a ParkedCar adds the car's path methods, from its parked lane) and stands near its home
        /// (PatrolSweepRules.CarCounts, CarNearHomeM). Not read: the district's
        /// CarReserveProbability modifier (100 % unless a policy lowers it). Without a car the trip's methods are pedestrian, taxi and
        /// transit only (TripNeededSystem.cs:1128). Reads only.</summary>
        private bool HasCarFor(Entity citizen, Entity home)
        {
            Entity car = CarFor(citizen);
            return car != Entity.Null && PatrolSweepRules.CarCounts(EntityManager.HasComponent<Game.Vehicles.ParkedCar>(car), CarFromHomeM(car, home));
        }

        /// <summary>The car a called-in caller's trip would use: the car it keeps (CarKeeper enabled), or the one vanilla's reservation
        /// (AskCar) would give it: not a child, its bicycle not away, the household's first car without a keeper
        /// (CitizenBehaviorSystem.cs:89-110, HouseholdBehaviorSystem.GetFreeCar:490-506 1.7.0f1). Entity.Null: none. Reads only.</summary>
        private Entity CarFor(Entity citizen)
        {
            EntityManager em = EntityManager;
            if (KeepsCar(citizen))
                return em.GetComponentData<CarKeeper>(citizen).m_Car;
            if (!em.TryGetComponent(citizen, out Citizen z) || z.GetAge() == CitizenAge.Child ||
                !em.TryGetComponent(citizen, out HouseholdMember hm) || hm.m_Household == Entity.Null)
                return Entity.Null;
            if (em.HasComponent<BicycleOwner>(citizen) && em.IsComponentEnabled<BicycleOwner>(citizen) &&
                em.TryGetComponent(em.GetComponentData<BicycleOwner>(citizen).m_Bicycle, out Game.Vehicles.PersonalCar bike) &&
                (bike.m_State & Game.Vehicles.PersonalCarFlags.HomeTarget) == 0)
                return Entity.Null;   // its bicycle is away: vanilla's reservation skips it
            if (!em.TryGetBuffer(hm.m_Household, true, out DynamicBuffer<Game.Vehicles.OwnedVehicle> owned))
                return Entity.Null;
            for (int i = 0; i < owned.Length; i++)
                if (em.TryGetComponent(owned[i].m_Vehicle, out Game.Vehicles.PersonalCar car) && car.m_Keeper == Entity.Null)
                    return owned[i].m_Vehicle;
            return Entity.Null;
        }

        /// <summary>The straight distance (m) from a car to a home building (NaN: either is missing or has no Transform).</summary>
        private float CarFromHomeM(Entity car, Entity home)
        {
            EntityManager em = EntityManager;
            return car != Entity.Null && home != Entity.Null && em.TryGetComponent(car, out Transform ct) && em.TryGetComponent(home, out Transform ht)
                ? math.distance(ct.m_Position.xz, ht.m_Position.xz) : float.NaN;
        }

        /// <summary>The citizen keeps a car now (CarKeeper enabled with a car): vanilla's reservation took, or it held one
        /// already.</summary>
        private bool KeepsCar(Entity citizen)
        {
            EntityManager em = EntityManager;
            return em.HasComponent<CarKeeper>(citizen) && em.IsComponentEnabled<CarKeeper>(citizen) &&
                   em.GetComponentData<CarKeeper>(citizen).m_Car != Entity.Null;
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
            FlushHeld(area, null);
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

        /// <summary>1 = PatrolSweepRules.OnDuty, 2 = PatrolSweepRules.CalledIn, 0 = neither, from the citizen's components;
        /// <paramref name="seed"/> = Citizen.m_PseudoRandom; <paramref name="home"/> = the household's rented home (Entity.Null:
        /// none).</summary>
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

        /// <summary>The clock-out and the trip (the only writes on the citizen): TravelPurpose Working removed, one TripNeeded (Leisure) to
        /// <paramref name="target"/>. A patroller called in from home has no TravelPurpose: the trip only. False when the citizen changed
        /// since the roster read.</summary>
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
                if (p.Stage == Stage.Done || p.Stage == Stage.Lost || p.Stage == Stage.StoodDown)   // StoodDown is final too (no body: it was logged twice, "creature gone")
                    continue;
                if (p.Stage == Stage.Called)
                {
                    if (SampleTrip(p, now))
                    {
                        RequestReplacement(p, p.Why);   // the trip was dropped at home or still at home (Lost): the next free one
                        continue;
                    }
                    CheckOnTheWay(p, now);   // one check on the way; clearly behind: a replacement, this one goes on
                    CheckDriver(p, now);     // a driver late against its plan: one [mode] line, a replacement, this one goes on
                    if ((p.CalledIn || p.Standby) && p.Stage == Stage.Called && !AnyLiftNeeds(p))
                    {
                        // every lift at its target has its patrollers (in line, swept, or on duty on their way): not needed
                        Finish(p, Stage.StoodDown, "stood down on its way: every lift at its target has its patrollers (its trip goes on as vanilla's)");
                        continue;
                    }
                    if (!took && TryTake(p, now))
                    {
                        took = true;
                        continue;
                    }
                    if (p.Stage == Stage.Called && SkiLiftDayRules.AtOrAfter(now, p.BoardEnd))   // LastBoard while Called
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
            if ((p.CalledIn || p.Standby) && !TakeNeededLift(p, ct2.m_Position, now))
                return false;   // stood down (no lift at its target needs one)
            if (!m_Riders.TakePatroller(c, p.Base, p.BoardAt, p.LastBoard, out uint readyAt, out bool late))
            {
                if (late)
                {
                    // in line only after its last useful boarding: not seated (no hours hidden in a line), its trip goes on
                    p.ReadyAt = readyAt;
                    p.TakenAt = now == 0 ? 1u : now;
                    Finish(p, Stage.Lost, $"at its target {ClockOf(now, now)}, but the move to the line ({p.WalkM:F0} m) ends {ClockOf(now, readyAt)}, " +
                                          $"after its last useful boarding {ClockOf(now, p.LastBoard)} (not seated; its trip goes on as vanilla's)");
                }
                return false;
            }
            p.ReadyAt = readyAt;
            p.TakenAt = now == 0 ? 1u : now;
            p.BoardEnd = PatrolSweepRules.BoardEnd(p.BoardAt, readyAt, p.LastBoard);   // from its own walk's end, not the call
            p.Body = c;
            p.Stage = Stage.Taken;
            m_ByCreature[c] = p;
            m_TakenTotal++;
            return true;
        }

        /// <summary>Patrollers the planned lift at <paramref name="baseStation"/> still needs: planned less the ones that cover it (in line
        /// or riding, done with a trail swept, an on-duty roster pick on its way, an on-duty roster pick not sent yet). A called-in pick on
        /// its way does not cover: about half of those trips came too late.</summary>
        private int ShortAt(Area area, in LiftPlan lift)
        {
            int covered = 0;
            foreach (Patroller q in m_ByCitizen.Values)
                if (q.Sign == area.Sign && q.Base == lift.Base &&
                    (q.Stage == Stage.Taken || (q.Stage == Stage.Done && q.Swept > 0) || (q.Stage == Stage.Called && !q.CalledIn && !q.Standby)))
                    covered++;
            foreach (Send o in area.Sends)
                if (!o.Done && !o.CalledIn && !o.Standby && o.Citizen != Entity.Null && o.Base == lift.Base)
                    covered++;
            return lift.Planned - covered;
        }

        /// <summary>Patrollers other than <paramref name="p"/> that cover its lift now (ShortAt's count: in line, swept, on duty on their
        /// way, or a send not done), and the lift's planned count (<paramref name="planned"/>, 0 for a lift with no plan).</summary>
        private int CoveredByOthers(Area area, Patroller p, out int planned)
        {
            planned = 0;
            foreach (LiftPlan l in area.LiftPlans)
                if (l.Base == p.Base)
                {
                    planned = l.Planned;
                    break;
                }
            int covered = 0;
            foreach (Patroller q in m_ByCitizen.Values)
                if (q != p && q.Sign == area.Sign && q.Base == p.Base &&
                    (q.Stage == Stage.Taken || (q.Stage == Stage.Done && q.Swept > 0) || (q.Stage == Stage.Called && !q.CalledIn && !q.Standby)))
                    covered++;
            foreach (Send o in area.Sends)
                if (!o.Done && !o.CalledIn && !o.Standby && o.Citizen != Entity.Null && o.Citizen != p.Citizen && o.Base == p.Base)
                    covered++;
            return covered;
        }

        /// <summary>ShortAt of the planned lift at <paramref name="baseStation"/> (0 for a lift with no plan).</summary>
        private int ShortAtBase(Area area, Entity baseStation)
        {
            foreach (LiftPlan l in area.LiftPlans)
                if (l.Base == baseStation)
                    return ShortAt(area, l);
            return 0;
        }

        /// <summary>The planned lift at <paramref name="baseStation"/> still needs a patroller (true for a lift with no plan).</summary>
        private bool LiftNeeds(Area area, Entity baseStation)
        {
            foreach (LiftPlan l in area.LiftPlans)
                if (l.Base == baseStation)
                    return ShortAt(area, l) > 0;
            return true;
        }

        /// <summary>A planned lift at the patroller's target still needs a patroller.</summary>
        private bool AnyLiftNeeds(Patroller p)
        {
            if (!m_Areas.TryGetValue(p.Sign, out Area area) || area.LiftPlans.Count == 0)
                return true;   // no plan to read: keep it
            foreach (LiftPlan l in area.LiftPlans)
                if (l.Target == p.Target && ShortAt(area, l) > 0)
                    return true;
            return false;
        }

        /// <summary>A called-in (or standby) patroller at its target takes the lift there that needs one (PatrolSweepRules.ChooseLift: its
        /// own first, else the one with the earliest LastBoard it can still reach); the patroller's lift, BoardAt, LastBoard and move
        /// follow. False when it stood down (no lift at its target needs one).</summary>
        private bool TakeNeededLift(Patroller p, float3 at, uint now)
        {
            if (!m_Areas.TryGetValue(p.Sign, out Area area) || area.LiftPlans.Count == 0)
                return true;
            var idx = new List<int>(4);
            var shortBy = new List<int>(4);
            var lastBoard = new List<uint>(4);
            var move = new List<uint>(4);
            int own = -1;
            for (int i = 0; i < area.LiftPlans.Count; i++)
            {
                LiftPlan l = area.LiftPlans[i];
                if (l.Target != p.Target)
                    continue;
                if (l.Base == p.Base)
                    own = idx.Count;
                idx.Add(i);
                shortBy.Add(ShortAt(area, l));
                lastBoard.Add(l.LastBoard);
                float3 load = m_Riders.PatrolLoadPoint(l.Base);
                move.Add(math.isfinite(load.x) ? PatrolSweepRules.MoveFrames(math.distance(at.xz, load.xz)) : uint.MaxValue / 2u);
            }
            if (idx.Count == 0)
                return true;
            int pick = PatrolSweepRules.ChooseLift(shortBy, lastBoard, move, own, now);
            if (pick == PatrolSweepRules.StandDown)
            {
                Finish(p, Stage.StoodDown, $"stood down at its target {ClockOf(now, now)}: every lift at its target has its patrollers (its trip goes on as vanilla's)");
                return false;
            }
            if (pick != own)
            {
                LiftPlan l = area.LiftPlans[idx[pick]];
                p.PlannedBase = p.Base;
                p.Base = l.Base;
                p.BoardAt = l.BoardAt;
                p.LastBoard = l.LastBoard;
                p.BoardEnd = l.LastBoard;
                p.WalkM = l.WalkM;
            }
            return true;
        }

        private void Finish(Patroller p, Stage stage, string why)
        {
            if (p.Trail != Entity.Null && m_Trails.TryGetValue(p.Trail, out TrailDay t) && t.State == PatrolTrailState.Claimed)
            {
                Trace(p, $"left custody ({why}) with trail {Name(p.Trail)} claimed, not swept: back to the pool");
                t.State = PatrolTrailState.Unswept;   // it never reached the trail's end: back to the pool
                t.By = Entity.Null;
            }
            p.Trail = Entity.Null;
            p.Stage = stage;
            p.Why = why;
            if (stage == Stage.Lost)
                m_Lost++;
            // a called-in trip for this city's allowance: an arrival as it took; a lost one is never measured
            if (p.CalledIn && p.SentAt != 0)
            {
                if (p.TakenAt != 0)
                {
                    // only a trip whose patroller stood in line by the plan's ready time is a sample; a late one is counted for the log
                    bool inTime = PatrolSweepRules.InTime(p.ReadyAt, p.LastBoard);
                    // a trip planned on foot (its own walk, longer than the allowance) is no allowance sample: the allowance plans the
                    // callers with a car, and a walk sample would call them all hours early
                    if (!p.OnFoot)
                        m_TripMemory.NotePatrol(PatrolSweepRules.PatrolTripSample((int)(p.TakenAt - p.SentAt) / SkiDayRules.FramesPerHour, inTime));
                    if (!inTime)
                        m_TripMemory.NotePatrolLate();
                }
                else if (stage == Stage.Lost && p.LeftAt != 0)
                    m_TripMemory.NotePatrolLost();   // counted for the log, never measured
                // a trip planned on foot is a walk sample (WalkMemory): an arrival as it took, a lost one as out at least this long
                if (p.OnFoot && (p.TakenAt != 0 || (stage == Stage.Lost && p.LeftAt != 0)))
                {
                    uint end = p.TakenAt != 0 ? p.TakenAt : m_Simulation.frameIndex;
                    double outH = unchecked(end - p.SentAt) / SkiDayRules.FramesPerHour;
                    p.WalkLost = p.TakenAt == 0;
                    if (m_WalkMemory.Note(outH, p.HomeM, p.WalkLost))
                        p.WalkRatio = PatrolSweepRules.WalkRatio(outH, p.HomeM);
                }
            }
            if (p.Body != Entity.Null)
                m_ByCreature.Remove(p.Body);
            LogPatroller(p);
        }

        /// <summary>The trip as the watch sees it, once per pass while Called: where the citizen is (home, on foot, in a car, a taxi,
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
                if (p.CalledIn && PatrolSweepRules.StuckAtHome(atHome, p.LeftAt != 0, p.SentAt, now))
                {
                    Finish(p, Stage.Lost, $"still at home {PatrolSweepRules.StuckHomeHours:0.#} h after its call (its trip goes on as vanilla's)");
                    return true;
                }
                return false;
            }
            if (p.LeftAt == 0)
                p.LeftAt = now == 0 ? 1u : now;
            Entity body = em.TryGetComponent(p.Citizen, out CurrentTransport ct) ? ct.m_CurrentTransport : Entity.Null;
            if (body == Entity.Null || !em.Exists(body))
                return false;
            if (p.CalledIn && p.PathDrives == null)
                ReadPath(p, body, now);   // the mode vanilla chose, at the departure
            else if (p.CalledIn && p.PathDrives == true && p.CarPlanned && !p.OnFoot && !p.Replanned && !p.Replaced)
                RecheckMode(p, body, now);   // the mode on the way, each pass until it is seen in its car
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
            if (p.CalledIn)
                NoteDrive(p, body, now);   // what a driver does on its way (CheckDriver, the [patroller] line)
            return false;
        }

        /// <summary>The mode vanilla chose for a called-in trip, read once at the departure from the creature's own path (the PathElement
        /// buffer TripNeededSystem.SpawnResident copies from the citizen, 1.7.0f1 TripNeededSystem.cs:737-800): it drives when an element
        /// is a car lane or a parking lane (PatrolSweepRules.PathDrives). A kept car only adds the car's methods
        /// (TripNeededSystem.cs:1169-1188); the pathfinder then takes the cheapest path by the citizen's own weights
        /// (CitizenUtils.cs:81-89: money weighs 2,500 x members / the household's daily consumption) and parks only where a lot has room
        /// (PathUtils.cs:1204, m_FreeSpace), so the car's place alone cannot predict the mode. Already on a vehicle: its kind says it. A
        /// caller planned with its car whose path does not drive is planned again on foot (CallerTripHours without the car; no allowance
        /// sample) and, when that plan stands in line only after its last useful boarding, replaced at once. One [mode] line for a re-plan.
        /// Reads only.</summary>
        private void ReadPath(Patroller p, Entity body, uint now)
        {
            EntityManager em = EntityManager;
            if (em.TryGetComponent(body, out CurrentVehicle cv) && cv.m_Vehicle != Entity.Null && em.Exists(cv.m_Vehicle))
            {
                Entity v = em.TryGetComponent(cv.m_Vehicle, out Game.Vehicles.Controller ctl) && ctl.m_Controller != Entity.Null ? ctl.m_Controller : cv.m_Vehicle;
                p.PathElems = -1;   // read on its vehicle, not from a path
                p.PathCarLanes = em.HasComponent<Game.Vehicles.PersonalCar>(v) || em.HasComponent<Game.Vehicles.Taxi>(v) ? 1 : 0;
                p.PathDrives = p.PathCarLanes > 0;
            }
            else
            {
                if (!em.TryGetBuffer(body, true, out DynamicBuffer<Game.Pathfind.PathElement> path))
                    return;
                int car = 0;
                for (int i = 0; i < path.Length; i++)
                {
                    Entity lane = path[i].m_Target;
                    if (em.HasComponent<Game.Net.CarLane>(lane) || em.HasComponent<Game.Net.ParkingLane>(lane))
                        car++;
                }
                p.PathDrives = PatrolSweepRules.PathDrives(path.Length, car);
                if (p.PathDrives == null)
                    return;   // no path yet (a path still pending): the next pass
                p.PathElems = path.Length;
                p.PathCarLanes = car;
            }
            if (!PatrolSweepRules.ReplanOnFoot(p.CarPlanned && !p.OnFoot, p.PathDrives))
                return;
            double planned = p.TripH;
            double foot = PatrolSweepRules.CallerCallTripHours(p.HomeM, planned, WalkFactorOf(p));   // the scaled walk (WalkMemory)
            p.Replanned = true;
            p.OnFoot = true;   // a walk or transit trip is no allowance sample
            p.TripH = foot;
            bool late = !PatrolSweepRules.CanStillReach(p.SentAt, foot, PatrolSweepRules.MoveFrames(p.WalkM), p.LastBoard);
            AreaLog(m_Areas.TryGetValue(p.Sign, out Area area) ? area : null,
                    $"Patrol [mode] area {Name(p.Sign)} lift {Name(p.Base)}: citizen {Name(p.Citizen)} called in from home {p.HomeM:F0} m from the " +
                    $"target, planned with its car ({(p.CarKept ? "kept" : "not kept")} at the send, {(float.IsNaN(p.CarM) ? "-" : p.CarM.ToString("F0", CultureInfo.InvariantCulture))} m from home) at {planned:0.00} h, left {ClockOf(now, p.LeftAt)} on a path with no car " +
                    $"({PathText(p)}): planned again on foot, {foot:0.00} h from its call {ClockOf(now, p.SentAt)}, " +
                    (late ? $"in line only after its last useful boarding {ClockOf(now, p.LastBoard)}: a replacement is asked"
                          : $"still in line by its last useful boarding {ClockOf(now, p.LastBoard)}"));
            if (late)
                RequestReplacement(p, $"its path at {ClockOf(now, now)} has no car: {foot:0.00} h on foot, in line after {ClockOf(now, p.LastBoard)}");
        }

        /// <summary>A departure path that drives is no promise: vanilla 1.7.0f1 plans the resident again from where it stands when the path
        /// turns obsolete (its car's parking space reached with the car no longer parked, ResidentAISystem.cs:3061-3081; a lane of its path
        /// gone, HumanNavigationSystem.cs:621-660; a stop's wait run out, ResidentAISystem.cs:1630-1646), and FindNewPath adds the car's
        /// methods only while the car stands parked (ResidentAISystem.cs:3303-3313); the new path may walk or ride transit. Each pass
        /// (PassFrames), for a car-planned caller not yet seen in a car or taxi: on a vehicle that is no car or taxi, or walking on a path
        /// whose elements ahead (PathOwner.m_ElementIndex on) hold no car or parking lane, it is planned again on foot and a replacement is
        /// asked at once (PatrolSweepRules.ModeOnTheWay, ReplanOnTheWay). One [mode] line. Reads only (one PathElement scan of the elements
        /// ahead).</summary>
        private void RecheckMode(Patroller p, Entity body, uint now)
        {
            const PatrolSweepRules.TripMode inCar = PatrolSweepRules.TripMode.Car | PatrolSweepRules.TripMode.Taxi;
            EntityManager em = EntityManager;
            bool onVehicle = false, carOrTaxi = false, pending = false;
            int ahead = 0, carAhead = 0;
            if (em.TryGetComponent(body, out CurrentVehicle cv) && cv.m_Vehicle != Entity.Null && em.Exists(cv.m_Vehicle))
            {
                Entity v = em.TryGetComponent(cv.m_Vehicle, out Game.Vehicles.Controller ctl) && ctl.m_Controller != Entity.Null ? ctl.m_Controller : cv.m_Vehicle;
                onVehicle = true;
                carOrTaxi = em.HasComponent<Game.Vehicles.PersonalCar>(v) || em.HasComponent<Game.Vehicles.Taxi>(v);
            }
            else if (em.TryGetComponent(body, out Game.Pathfind.PathOwner owner) &&
                     em.TryGetBuffer(body, true, out DynamicBuffer<Game.Pathfind.PathElement> path))
            {
                pending = (owner.m_State & (Game.Pathfind.PathFlags.Pending | Game.Pathfind.PathFlags.Obsolete)) != 0;
                for (int i = math.max(0, owner.m_ElementIndex); i < path.Length; i++)
                {
                    ahead++;
                    Entity lane = path[i].m_Target;
                    if (em.HasComponent<Game.Net.CarLane>(lane) || em.HasComponent<Game.Net.ParkingLane>(lane))
                        carAhead++;
                }
            }
            else
                pending = true;
            PatrolSweepRules.ModeNow mode = PatrolSweepRules.ModeOnTheWay((p.Modes & inCar) != 0, onVehicle, carOrTaxi, pending, ahead, carAhead);
            if (!PatrolSweepRules.ReplanOnTheWay(p.CarPlanned && !p.OnFoot, p.Replanned, mode))
                return;
            double planned = p.TripH;
            double foot = PatrolSweepRules.CallerCallTripHours(p.HomeM, planned, WalkFactorOf(p));   // the scaled walk (WalkMemory)
            p.Replanned = true;
            p.OnFoot = true;   // a walk or transit trip is no allowance sample
            p.TripH = foot;
            bool late = !PatrolSweepRules.CanStillReach(p.SentAt, foot, PatrolSweepRules.MoveFrames(p.WalkM), p.LastBoard);
            string seen = mode == PatrolSweepRules.ModeNow.Transit ? "rides a vehicle that is no car or taxi"
                : $"walks on a path with 0 of {ahead} elements ahead on car or parking lanes";
            AreaLog(m_Areas.TryGetValue(p.Sign, out Area area) ? area : null,
                    $"Patrol [mode] area {Name(p.Sign)} lift {Name(p.Base)}: citizen {Name(p.Citizen)} called in from home {p.HomeM:F0} m from the " +
                    $"target, planned with its car ({(p.CarKept ? "kept" : "not kept")} at the send, {(float.IsNaN(p.CarM) ? "-" : p.CarM.ToString("F0", CultureInfo.InvariantCulture))} m from home) at {planned:0.00} h, " +
                    $"left {ClockOf(now, p.LeftAt)} on a path that drove ({PathText(p)}); on its way at {ClockOf(now, now)} it {seen}, never in its car: " +
                    $"planned again on foot, {foot:0.00} h from its call {ClockOf(now, p.SentAt)}, " +
                    (late ? $"in line only after its last useful boarding {ClockOf(now, p.LastBoard)}" : $"still in line by its last useful boarding {ClockOf(now, p.LastBoard)}") +
                    ": a replacement is asked (its [replace] line)");
            RequestReplacement(p, $"not in its car on its way at {ClockOf(now, now)}: {foot:0.00} h on foot" + (late ? $", in line after {ClockOf(now, p.LastBoard)}" : ""));
        }

        /// <summary>The walk factor of the patroller's area at its plan (WalkMemory), the default when the area is gone.</summary>
        private double WalkFactorOf(Patroller p) =>
            m_Areas.TryGetValue(p.Sign, out Area a) ? a.WalkFactor : PatrolSweepRules.WalkFactorDefault;

        /// <summary>The path part of the [patroller] and [mode] lines.</summary>
        private static string PathText(Patroller p) =>
            p.PathDrives == null ? "path not read" :
            p.PathElems < 0 ? (p.PathDrives.Value ? "read on its car or taxi" : "read on a vehicle that is no car or taxi") :
            p.PathDrives.Value ? $"{p.PathCarLanes} of {p.PathElems} path elements on car or parking lanes"
                               : $"0 of {p.PathElems} path elements on car or parking lanes";

        /// <summary>A called-in patroller on its way is checked once, BehindCheckShare of its allowance after its call: where it is now
        /// (its creature, or the vehicle it rides), the straight distance to its target, and PatrolSweepRules.ClearlyBehind at the
        /// allowance's mean pace. Clearly behind: a replacement is asked (RequestReplacement); this one goes on and may still make
        /// it.</summary>
        private void CheckOnTheWay(Patroller p, uint now)
        {
            if (!p.CalledIn || p.Checked || p.Replaced || p.LeftAt == 0 || double.IsNaN(p.TripH) ||
                !SkiLiftDayRules.AtOrAfter(now, PatrolSweepRules.BehindCheckAt(p.SentAt, p.TripH)))
                return;
            p.Checked = true;
            EntityManager em = EntityManager;
            Entity body = em.TryGetComponent(p.Citizen, out CurrentTransport ct) ? ct.m_CurrentTransport : Entity.Null;
            if (body == Entity.Null || !em.Exists(body) || !em.TryGetComponent(p.Target, out Transform tt))
                return;
            Entity at = em.TryGetComponent(body, out CurrentVehicle cv) && cv.m_Vehicle != Entity.Null && em.Exists(cv.m_Vehicle) ? cv.m_Vehicle : body;
            if (at != body && em.TryGetComponent(at, out Game.Vehicles.Controller ctl) && ctl.m_Controller != Entity.Null && em.Exists(ctl.m_Controller))
                at = ctl.m_Controller;
            if (!em.TryGetComponent(at, out Transform bt))
                return;
            float leftM = math.distance(bt.m_Position.xz, tt.m_Position.xz);
            if (PatrolSweepRules.ClearlyBehind(now, p.LastBoard, PatrolSweepRules.MoveFrames(p.WalkM), p.TripH, leftM, p.HomeM))
                RequestReplacement(p, PatrolSweepRules.BehindText(ClockOf(now, now), leftM, p.HomeM, p.TripH));
        }

        /// <summary>The driver's state, each pass while a called-in caller is out: the first pass in its car or a taxi and the first out of
        /// it after that, the passes in it and those held by a blocker (Game.Vehicles.Blocker: a jam or a gridlock,
        /// StuckMovingObjectSystem.cs:158 1.7.0f1), the parking space its car heads for (the last parking or garage lane of its path ahead)
        /// and how often that changed (a taken space makes the path obsolete and the car plans again, PersonalCarAISystem.cs:397-453
        /// and:384-388), its straight distance to the target now and the nearest so far. Reads only; one scan of the car path from its end
        /// to the parking element.</summary>
        private void NoteDrive(Patroller p, Entity body, uint now)
        {
            EntityManager em = EntityManager;
            uint at = now == 0 ? 1u : now;
            Entity v = Entity.Null;
            bool inCar = false;
            if (em.TryGetComponent(body, out CurrentVehicle cv) && cv.m_Vehicle != Entity.Null && em.Exists(cv.m_Vehicle))
            {
                v = em.TryGetComponent(cv.m_Vehicle, out Game.Vehicles.Controller ctl) && ctl.m_Controller != Entity.Null && em.Exists(ctl.m_Controller)
                    ? ctl.m_Controller : cv.m_Vehicle;
                inCar = em.HasComponent<Game.Vehicles.PersonalCar>(v) || em.HasComponent<Game.Vehicles.Taxi>(v);
            }
            if (!inCar)
            {
                if (p.InCarAt == 0)
                    return;   // never in a car: the walk checks (CheckOnTheWay, RecheckMode) read it
                if (p.OutOfCarAt == 0)
                    p.OutOfCarAt = at;
                NoteDriveDistance(p, v != Entity.Null ? v : body, at);
                return;
            }
            if (p.InCarAt == 0)
                p.InCarAt = at;
            p.OutOfCarAt = 0;
            p.CarPasses++;
            if (em.TryGetComponent(v, out Game.Vehicles.Blocker blocker) && blocker.m_Blocker != Entity.Null)
                p.BlockedPasses++;
            if (em.TryGetComponent(v, out Game.Pathfind.PathOwner owner) && em.TryGetBuffer(v, true, out DynamicBuffer<Game.Pathfind.PathElement> path))
            {
                Entity park = Entity.Null;
                for (int i = path.Length - 1; i >= math.max(0, owner.m_ElementIndex); i--)
                {
                    Entity lane = path[i].m_Target;
                    if (em.HasComponent<Game.Net.ParkingLane>(lane) || em.HasComponent<Game.Net.GarageLane>(lane))
                    {
                        park = lane;
                        break;
                    }
                }
                if (park != Entity.Null)
                {
                    if (p.ParkTarget != Entity.Null && park != p.ParkTarget)
                        p.ParkTargets++;
                    p.ParkTarget = park;
                }
            }
            NoteDriveDistance(p, v, at);
        }

        private void NoteDriveDistance(Patroller p, Entity e, uint at)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetComponent(e, out Transform t) || !em.TryGetComponent(p.Target, out Transform tt))
                return;
            p.CarNowM = math.distance(t.m_Position.xz, tt.m_Position.xz);
            if (float.IsNaN(p.CarNearestM) || p.CarNowM < p.CarNearestM)
            {
                p.CarNearestM = p.CarNowM;
                p.CarNearestAt = at;
            }
        }

        /// <summary>The drive in words for the [mode] and [patroller] lines (empty when it never sat in a car or taxi).</summary>
        private string DriveText(Patroller p, uint now)
        {
            if (p.InCarAt == 0)
                return "";
            PatrolSweepRules.DriveNow d = PatrolSweepRules.DriveNowOf(true, p.OutOfCarAt == 0, p.OutOfCarAt == 0 && p.BlockedPasses > 0 &&
                                                                       EntityManager.Exists(p.Citizen) && BlockedNow(p));
            string where = d == PatrolSweepRules.DriveNow.WalkFromCar
                ? $"out of its car since {ClockOf(now, p.OutOfCarAt)}, on foot {MetersText(p.CarNowM)} m from the target"
                : $"in its car{(d == PatrolSweepRules.DriveNow.InCarBlocked ? " held by a blocker now" : "")}, {MetersText(p.CarNowM)} m from the target";
            return $"in a car from {ClockOf(now, p.InCarAt)}, {where} (nearest {MetersText(p.CarNearestM)} m at {(p.CarNearestAt == 0 ? "-" : ClockOf(now, p.CarNearestAt))}), " +
                   $"its parking space changed {p.ParkTargets} time(s), held by a blocker in {p.BlockedPasses} of {p.CarPasses} pass(es) in the car; " +
                   $"the area's lodge lots {LotsText(p.Sign)}";
        }

        /// <summary>The caller's car is held by a blocker now (Game.Vehicles.Blocker with a blocker).</summary>
        private bool BlockedNow(Patroller p)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetComponent(p.Citizen, out CurrentTransport ct) || ct.m_CurrentTransport == Entity.Null ||
                !em.TryGetComponent(ct.m_CurrentTransport, out CurrentVehicle cv) || cv.m_Vehicle == Entity.Null || !em.Exists(cv.m_Vehicle))
                return false;
            Entity v = em.TryGetComponent(cv.m_Vehicle, out Game.Vehicles.Controller ctl) && ctl.m_Controller != Entity.Null ? ctl.m_Controller : cv.m_Vehicle;
            return em.TryGetComponent(v, out Game.Vehicles.Blocker b) && b.m_Blocker != Entity.Null;
        }

        /// <summary>The area's road lodges' car spaces taken now (SkiLodgeParkingSystem's last census, within its radius): "P of S spaces
        /// taken at N lodge(s)", or "not counted".</summary>
        private string LotsText(Entity sign)
        {
            m_Attraction.CopyActiveLodgeInfo(sign, m_Lodges);
            int lodges = 0, spaces = 0, parked = 0;
            foreach (SkiResortAttractivenessSystem.LodgeInfo info in m_Lodges)
                if (m_Parking != null && m_Parking.TryGetParking(info.Lodge, out LodgeParking lp) && lp.Done)
                {
                    lodges++;
                    spaces += lp.CarSpaces;
                    parked += lp.Parked;
                }
            return lodges == 0 ? "not counted" : $"{parked} of {spaces} car spaces taken at {lodges} lodge(s)";
        }

        /// <summary>A caller seen in its car (or a taxi) is checked once, PatrolSweepRules.DriverLate: out DriverLateShare x its allowance
        /// and still not at its target. One [mode] line with what its car does (DriveText) and a replacement ask (a standby's or a covered
        /// lift's ask writes its own [replace] answer). This one goes on.</summary>
        private void CheckDriver(Patroller p, uint now)
        {
            if (!p.CalledIn || p.DriverChecked || p.Stage != Stage.Called || p.InCarAt == 0 || double.IsNaN(p.TripH) ||
                !PatrolSweepRules.DriverLate(true, p.SentAt, p.TripH, now))
                return;
            p.DriverChecked = true;
            double outH = (int)(now - p.SentAt) / SkiDayRules.FramesPerHour;
            bool asked = p.Replaced;
            AreaLog(m_Areas.TryGetValue(p.Sign, out Area area) ? area : null,
                    $"Patrol [mode] area {Name(p.Sign)} lift {Name(p.Base)}: citizen {Name(p.Citizen)} called in from home {p.HomeM:F0} m from the target, " +
                    $"drives ({PathText(p)}), called {ClockOf(now, p.SentAt)}, out {outH:0.00} h of {p.TripH:0.00} h allowed " +
                    $"(the check at {PatrolSweepRules.DriverLateShare:0.##} x), not at its target: {DriveText(p, now)}: " +
                    (asked ? "a replacement was asked already" : "a replacement is asked (the [replace] line answers)"));
            if (!asked)
                RequestReplacement(p, $"late in its car at {ClockOf(now, now)}: out {outH:0.00} h of {p.TripH:0.00} h allowed");
        }

        /// <summary>LOG: one "Patrol [patroller]" line per patroller when it finishes (Done or Lost): who (on duty or called in), the
        /// distance from home (or the carrier) to its target, the car reservation, the clock of the call, the departure and the take, the
        /// modes seen, the walk to the line, readyAt, boardEnd, LastBoard, trails swept and why it ended.</summary>
        private void LogPatroller(Patroller p)
        {
            uint now = m_Simulation.frameIndex;
            string Clock(uint f) => f == 0 ? "-" : ClockOf(now, f);
            AreaLog(m_Areas.TryGetValue(p.Sign, out Area area) ? area : null, $"Patrol [patroller] area {Name(p.Sign)} lift {Name(p.Base)}: citizen {Name(p.Citizen)} " +
                         (p.CalledIn ? $"called in from home {(float.IsNaN(p.HomeM) ? "-" : p.HomeM.ToString("F0", CultureInfo.InvariantCulture))} m from the target"
                                     : $"on duty, the carrier {(float.IsNaN(p.HomeM) ? "-" : p.HomeM.ToString("F0", CultureInfo.InvariantCulture))} m from the target") +
                         $" {Name(p.Target)}{(p.CalledIn ? (p.CarAsked ? ", car asked" : ", no car asked") + CarText(p) : "")}; called {Clock(p.SentAt)}, left " +
                         $"{Clock(p.LeftAt)}, mode {PatrolSweepRules.ModeText(p.Modes)}, at the target {Clock(p.TakenAt)}; move to the line " +
                         $"{p.WalkM:F0} m ({(float.IsNaN(p.WalkM) ? 0.0 : PatrolSweepRules.MoveHours(p.WalkM)):0.0} h); readyAt {Clock(p.ReadyAt)}, boardAt {Clock(p.BoardAt)}, boardEnd {Clock(p.BoardEnd)}, last boarding " +
                         $"{Clock(p.LastBoard)}; {TripText(p, now)}{p.Stage}, swept {p.Swept}: {p.Why}{(p.Trace.Length > 0 ? $"; trails: {p.Trace}" : "")}" +
                         (p.InCarAt != 0 ? $"; drive: {DriveText(p, now)}" : ""));
        }

        /// <summary>The [patroller] line's car part of a called-in pick: whether its household had a car for vanilla's reservation at the
        /// pick, whether it kept one at the send (CarKeeper), and a pick planned on foot. where that car stood at the send (parked or not,
        /// m from home; PatrolSweepRules.CarNearHomeM is the plan's limit).</summary>
        private static string CarText(Patroller p) =>
            (p.CarKept ? ", car kept" : p.CarPlanned ? ", car planned, none kept at the send" :
             p.CarGoneAtSend ? ", car planned, none kept and parked at the send (planned on foot then)" : ", no free household car near home") +
            (float.IsNaN(p.CarM) ? "" : string.Format(CultureInfo.InvariantCulture, " (the car {0} {1:F0} m from home, {2:F0} m allowed)",
                p.CarParked ? "parked" : "not parked", p.CarM, PatrolSweepRules.CarNearHomeM)) +
            (p.OnFoot ? (p.Replanned ? ", planned again on foot (its own path)" : ", planned on foot") : "") +
            (p.PathDrives == null ? "" : ", " + PathText(p));

        /// <summary>The [patroller] line's trip part: the call to the target (h) against the allowance it was sent with, an on-duty pick's
        /// own shift end, the pick it replaced and whether it got a replacement.</summary>
        private static string TripText(Patroller p, uint now)
        {
            var sb = new StringBuilder(96);
            if (p.SentAt != 0)
            {
                double h = (int)((p.TakenAt != 0 ? p.TakenAt : now) - p.SentAt) / SkiDayRules.FramesPerHour;
                sb.Append(p.TakenAt != 0 ? "trip " : "out ").Append(h.ToString("0.00", CultureInfo.InvariantCulture)).Append(" h of ")
                  .Append(double.IsNaN(p.TripH) ? "-" : p.TripH.ToString("0.00", CultureInfo.InvariantCulture)).Append(" h allowed");
            }
            if (!double.IsNaN(p.ShiftEndH))
                sb.Append(sb.Length > 0 ? ", " : "").Append("shift ends ").Append(HourText(p.ShiftEndH));
            if (p.Replaces != Entity.Null)
                sb.Append(sb.Length > 0 ? ", " : "").Append("replaces ").Append(p.Replaces.Index).Append(':').Append(p.Replaces.Version);
            if (p.Replaced)
                sb.Append(sb.Length > 0 ? ", " : "").Append("replacement asked");
            if (p.Standby)
                sb.Append(sb.Length > 0 ? ", " : "").Append("standby");
            if (p.InsteadOf != Entity.Null)
                sb.Append(sb.Length > 0 ? ", " : "").Append("instead of ").Append(p.InsteadOf.Index).Append(':').Append(p.InsteadOf.Version).Append(" from home");
            if (p.PlannedBase != Entity.Null)
                sb.Append(sb.Length > 0 ? ", " : "").Append("sent for lift ").Append(p.PlannedBase.Index).Append(':').Append(p.PlannedBase.Version);
            if (p.CalledIn && p.TakenAt != 0)
                sb.Append(sb.Length > 0 ? ", " : "").Append(PatrolSweepRules.InTime(p.ReadyAt, p.LastBoard)
                    ? (p.OnFoot ? "in time (planned on foot: no trip sample)" : "in time (a trip sample)") : "late (no trip sample)");
            if (!double.IsNaN(p.WalkRatio))
                sb.Append(sb.Length > 0 ? ", " : "").Append("a walk sample: ").Append(p.WalkRatio.ToString("0.00", CultureInfo.InvariantCulture))
                  .Append(p.WalkLost ? " x its walk forecast or more (lost)" : " x its walk forecast");
            return sb.Length > 0 ? sb.Append("; ").ToString() : "";
        }

        /// <summary>The [sweep] line and the ledger's PatrolSweep event ("N of M trails swept"; the "All clear" chirp when
        /// <paramref name="allHome"/>: nobody was still out, a patroller went and a trail was swept).</summary>
        private void Summarize(Area area, uint now, bool allHome)
        {
            area.Summarized = true;
            FlushHeld(area, " (held for the day's [call] line, which never came)");   // never lost, never after the [sweep] line
            int swept = 0, unswept = 0, closed = 0, patrollers = 0, doneSwept = 0, doneNone = 0, noneReleased = 0, noneOut = 0, lost = 0;
            int stoodDown = 0, standbyTook = 0, otherLift = 0;
            int calledIn = 0;   // every pick sent from home, standbys and stood-down ones included (they all came in): the hub's sweep tooltip
            // a trail not swept that is not open now closed since the call (its snow, the player or a hazard, its hill)
            bool hillClosed = area.HillClosedAt != 0;
            int byHill = 0, bySnow = 0, byList = 0, atTop = 0;
            var listedAt = new Dictionary<Entity, List<Entity>>();
            foreach (KeyValuePair<Entity, TrailDay> kv in m_Trails)
            {
                TrailDay t = kv.Value;
                if (t.Sign != area.Sign)
                    continue;
                if (t.State == PatrolTrailState.Closed)
                    atTop++;   // found closed at its top during the sweep (PickTrail)
                else if (t.State != PatrolTrailState.Swept)
                {
                    Entity run = kv.Key;
                    bool listed = true, snow = true;
                    if (!hillClosed && run != Entity.Null)
                    {
                        if (!listedAt.TryGetValue(t.Top, out List<Entity> runs))
                        {
                            listedAt[t.Top] = runs = new List<Entity>();
                            m_Carriers.CopyOpenRunsAt(t.Top, runs);
                        }
                        listed = runs.Contains(run);
                        snow = SnowOpen(run);
                    }
                    t.State = PatrolSweepRules.SummaryState(t.State, PatrolSweepRules.TrailOpenNow(listed, snow, !hillClosed));
                    if (t.State == PatrolTrailState.Closed)
                    {
                        if (hillClosed)
                            byHill++;
                        else if (!snow)
                            bySnow++;
                        else
                            byList++;
                    }
                }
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
                if (p.CalledIn)
                    calledIn++;
                if (p.Stage == Stage.StoodDown)
                {
                    stoodDown++;   // called in but not needed; not a patroller of the sweep
                    continue;
                }
                patrollers++;
                if (p.Standby && p.Stage == Stage.Done)
                    standbyTook++;
                if (p.PlannedBase != Entity.Null && p.Stage == Stage.Done)
                    otherLift++;
                if (p.Stage == Stage.Done)
                {
                    // a patroller done with nothing swept is not a success
                    if (p.Swept > 0)
                        doneSwept++;
                    else
                    {
                        doneNone++;
                        if (p.Why != null && p.Why.StartsWith("still out", StringComparison.Ordinal))
                            noneOut++;
                        else if (p.Why != null && p.Why.StartsWith("released", StringComparison.Ordinal))
                            noneReleased++;
                    }
                }
                else if (p.Stage == Stage.Lost)
                    lost++;
            }
            Mod.Log.Info($"Patrol [sweep] area {Name(area.Sign)}: {swept} of {swept + unswept} open trails swept ({closed} closed since the call, " +
                         $"not swept: {atTop} found closed at a top, {bySnow} by their snow, {byList} by the player, a hazard or a lift gone, {byHill} with the hill closed{(hillClosed ? $" at {ClockOf(now, area.HillClosedAt)}" : "")}) by {patrollers} patrollers, {calledIn} called in from home ({doneSwept} swept a trail, {doneNone} done with none swept{(doneNone > 0 ? $" ({noneReleased} released, {noneOut} still out at the end{(doneNone - noneReleased - noneOut > 0 ? $", {doneNone - noneReleased - noneOut} other" : "")})" : "")}, {lost} never reached the lift){(area.Standbys > 0 || stoodDown > 0 || area.Swaps > 0 ? $"; standby: {standbyTook} of {area.Standbys} took a lift, {otherLift} patroller(s) took another lift at their target, {stoodDown} stood down (not needed), {area.Swaps} pick(s) from home swapped for on-duty staff at their send" : "")}; sweep from " +
                         $"{ClockOf(now, area.SweepStart)}, over at {ClockOf(now, now)}" +
                         (area.SweepStart != 0 && !SkiLiftDayRules.AtOrAfter(now, area.SweepStart) ? " (before the sweep start: nobody rode up)" : "") +
                         $"; {(allHome ? "every patroller home" : "some still out at the end (plain riders from then)")}, " +
                         $"{PatrolSweepRules.ReplacementText(area.ReplacedSent, area.Replacements)}, trip allowance {area.TripHours:0.00} h; chirp: {ChirpText(swept, swept + unswept, hillClosed)}" +
                         $"; pass cost max {m_CostMaxMs:0.###} ms, " +
                         $"{m_OverBudget} of {m_Passes} passes over {PassBudgetMs:0.#} ms, call slice max {m_CallMaxMs:0.###} ms at frame {now}");
            // the chirp follows the final count: no chirp when the hill closed since the call (PatrolSweepRules.SweepFlagAfter)
            SkiResortDaySystem.Current?.NotePatrolSweep(area.Sign, swept, swept + unswept, calledIn,
                                                        PatrolSweepRules.SweepFlagAfter(swept, swept + unswept, hillClosed));
        }

        /// <summary>The chirp the final count asks for (SkiChirpRules.SweepFlag): the [sweep] line names it, so the chirp lines that follow
        /// can be read against it. none when the hill closed since the call (PatrolSweepRules.SweepFlagAfter).</summary>
        private static string ChirpText(int swept, int open, bool hillClosed)
        {
            int flag = PatrolSweepRules.SweepFlagAfter(swept, open, hillClosed);
            return flag == SkiChirpRules.SweepAll ? $"PatrolAllClear ({swept} of {open} swept)" :
                   flag == SkiChirpRules.SweepPartial ? $"PatrolSweepPartial ({swept} of {open} swept)" :
                   hillClosed ? $"none, the hill closed since the call ({swept} of {open} swept)" : $"none ({swept} of {open} swept)";
        }

        /// <summary>The run's snow holds it open: a trail's SkiTrail TrailRules.FlagOpen (TrailSnowSystem writes it every pass; the trail
        /// signs read the same bit, TrailSignRules.ShowsClosed). A run that is no trail (an area run of 1.0.x): open unless the conversion
        /// keeps it out of service (TrailSystem.IsOutOfService: frozen until the player chooses, or converted). The hub says those old runs
        /// stay closed, so the sweep neither counts nor sweeps them ("Evening sweep: the open trail not swept" beside 0 open trails).</summary>
        private bool SnowOpen(Entity run)
        {
            if (EntityManager.TryGetComponent(run, out SkiTrail trail))
                return (trail.m_Flags & TrailRules.FlagOpen) != 0;
            m_TrailsForService ??= World.GetOrCreateSystemManaged<TrailSystem>();
            return !m_TrailsForService.IsOutOfService(run);
        }

        private TrailSystem m_TrailsForService;

        /// <summary>The run is a cat track: a 1.1 SkiTrail of the cat track kind, or a 1.0.x cat track area (its catalog row's features).
        /// Never a sweep trail (PatrolSweepRules.SweepTrail).</summary>
        private bool IsCatTrack(Entity run)
        {
            if (EntityManager.TryGetComponent(run, out SkiTrail trail))
                return trail.m_Kind == TrailRules.TrailCatTrack;
            m_RunsForSweep ??= World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            return m_RunsForSweep.TryGetRow(run, out SkiRunCatalogSystem.RunRow row) && row.Features.IsCatTrack;
        }

        private SkiRunCatalogSystem m_RunsForSweep;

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
            int cats = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                if (!PatrolSweepRules.SweepTrail(IsCatTrack(runs[i]), true))
                {
                    // a cat track is no sweep trail (PatrolSweepRules.SweepTrail): never registered, never handed out (a plain descent may use it)
                    cats++;
                    m_StateScratch.Add(PatrolTrailState.Swept);
                    m_IdScratch.Add(runs[i].Index);
                    continue;
                }
                if (!m_Trails.TryGetValue(runs[i], out TrailDay t))
                    m_Trails[runs[i]] = t = new TrailDay { Sign = p.Sign, Top = top, State = PatrolTrailState.Unswept };   // opened since the call
                else if (t.State == PatrolTrailState.Closed)
                    t.State = PatrolTrailState.Unswept;
                m_StateScratch.Add(t.State);
                m_IdScratch.Add(runs[i].Index);
            }
            p.Handouts++;   // at a top now, no longer "still coming" for the others' handouts
            if (p.Swept >= PatrolSweepRules.MaxTrailsPerPatroller)
            {
                Trace(p, $"top {Name(top)}: share used up");
                return -1;
            }
            // first a trail no other top with patrollers still coming can reach, then the shared one the fewest of them can
            FillOthersComing(p, top, m_OthersScratch);
            int pick = PatrolSweepRules.HandOutTrail(bands, lengths, m_IdScratch, m_StateScratch, m_OthersScratch);
            if (pick < 0)
            {
                int free = 0, claimed = 0, swept = 0;
                for (int i = 0; i < m_StateScratch.Count; i++)
                {
                    if (m_StateScratch[i] == PatrolTrailState.Claimed)
                        claimed++;
                    else if (m_StateScratch[i] == PatrolTrailState.Swept)
                        swept++;
                    else
                        free++;
                }
                Trace(p, $"top {Name(top)}: no trail given, plain descent ({runs.Count} open: {swept - cats} swept, {claimed} claimed, {free} other, {cats} cat track(s))");
                return -1;
            }
            TrailDay chosen = m_Trails[runs[pick]];
            chosen.State = PatrolTrailState.Claimed;
            chosen.By = p.Citizen;
            p.Trail = runs[pick];
            int others = pick < m_OthersScratch.Count ? m_OthersScratch[pick] : 0;
            Trace(p, $"top {Name(top)}: given trail {Name(runs[pick])} ({runs.Count} open; " +
                     (others == 0 ? "no other top with patrollers coming offers it)" : $"shared: {others} still coming to other tops that offer it)"));
            return pick;
        }

        /// <summary>The patrollers of <paramref name="area"/> still coming to <paramref name="top"/> (its lift's top), the asker left out:
        /// in line or riding up with no trail handed out yet, or called, not a standby (a standby takes a lift only when one needs it) and
        /// not past its last useful boarding.</summary>
        private int ComingTo(Area area, Entity top, Patroller asker)
        {
            uint now = m_Simulation.frameIndex;
            int n = 0;
            foreach (Patroller q in m_ByCitizen.Values)
            {
                if (q == asker || q.Sign != area.Sign || q.Handouts > 0 || !m_TopOfBase.TryGetValue(q.Base, out Entity t) || t != top)
                    continue;
                if (q.Stage == Stage.Taken || (q.Stage == Stage.Called && !q.Standby && !SkiLiftDayRules.AtOrAfter(now, q.BoardEnd)))
                    n++;
            }
            return n;
        }

        /// <summary>PatrolSweepRules.OthersComing for the runs in m_IdScratch at <paramref name="top"/>: the area's planned tops and their
        /// open trails at the call, each with its patrollers still coming.</summary>
        private void FillOthersComing(Patroller asker, Entity top, List<int> result)
        {
            m_TopKeys.Clear();
            m_TopComing.Clear();
            m_TopTrails.Clear();
            if (m_Areas.TryGetValue(asker.Sign, out Area area))
                for (int k = 0; k < area.Plan.Count && k < area.RunsAt.Count; k++)
                {
                    Entity t = area.Tops[area.Plan[k]];
                    var ids = new List<int>(area.RunsAt[k].Count);
                    foreach (Entity run in area.RunsAt[k])
                        ids.Add(run.Index);
                    m_TopKeys.Add(t.Index);
                    m_TopTrails.Add(ids);
                    m_TopComing.Add(t == top ? 0 : ComingTo(area, t, asker));
                }
            PatrolSweepRules.OthersComing(m_IdScratch, top.Index, m_TopKeys, m_TopTrails, m_TopComing, result);
        }

        /// <summary>A plain descent (every open trail at the top swept or claimed): the run to ski, an index into
        /// <paramref name="bottoms"/> (the lift base each open run at the top leads to, Entity.Null: none), toward the lift whose top has a
        /// trail left for nobody (PatrolSweepRules.DescentToward); at that run's end AnotherLap sends it up there. 0 when none has one.</summary>
        internal int PlainDescent(Entity creature, List<Entity> bottoms)
        {
            if (!m_ByCreature.TryGetValue(creature, out Patroller p) || p.Stage != Stage.Taken || !m_Areas.TryGetValue(p.Sign, out Area area) ||
                p.Swept >= PatrolSweepRules.MaxTrailsPerPatroller)
                return 0;
            m_SpareScratch.Clear();
            for (int i = 0; i < bottoms.Count; i++)
            {
                int spare = 0;
                if (bottoms[i] != Entity.Null && m_TopOfBase.TryGetValue(bottoms[i], out Entity top) && m_Riders.LapAtBottom(creature, bottoms[i]))
                {
                    m_Carriers.CopyOpenRunsAt(top, m_Runs);
                    foreach (Entity r in m_Runs)
                        if (!m_Trails.TryGetValue(r, out TrailDay td) || td.State == PatrolTrailState.Unswept || td.State == PatrolTrailState.Closed)
                            spare++;
                    spare -= ComingTo(area, top, p);
                }
                m_SpareScratch.Add(spare);
            }
            int pick = PatrolSweepRules.DescentToward(m_SpareScratch);
            if (pick < m_SpareScratch.Count && m_SpareScratch[pick] > 0)
                Trace(p, $"toward lift {Name(bottoms[pick])} ({m_SpareScratch[pick]} trail(s) at its top left for nobody)");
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
            Trace(p, $"the carrier did not take trail {Name(p.Trail)}");
            p.Trail = Entity.Null;
        }

        /// <summary>One handout or end note on the patroller, kept short for its [patroller] line.</summary>
        private static void Trace(Patroller p, string note)
        {
            if (p.Trace.Length < 400)
                p.Trace += (p.Trace.Length > 0 ? " | " : "") + note;
        }

        /// <summary>Near a run's end: a patroller's claimed trail is swept now. True = another lap at <paramref name="bottom"/>
        /// (PatrolSweepRules.AnotherLap: an unswept open trail at that lift's top, the lap (the ride up and the longest such trail at the
        /// sweep pace) ending by the closing + LapEndHours, its share not used up).</summary>
        internal bool NoteTrailEnd(Entity creature, Entity run, Entity bottom, bool accepts)
        {
            if (!m_ByCreature.TryGetValue(creature, out Patroller p) || p.Stage != Stage.Taken)
                return false;
            uint now = m_Simulation.frameIndex;
            if (p.Trail != Entity.Null && run != p.Trail)
                Trace(p, $"trail end on run {Name(run)}, not its claimed trail {Name(p.Trail)}");
            if (run != Entity.Null && run == p.Trail && m_Trails.TryGetValue(run, out TrailDay t) && t.State == PatrolTrailState.Claimed)
            {
                Trace(p, $"swept {Name(run)} at {ClockOf(now, now)}");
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
                  .Append(",\"tripHours\":").Append(a.TripHours.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(",\"replacements\":").Append(a.ReplacedSent).Append(",\"replacementsAsked\":").Append(a.Replacements)
                  .Append(",\"standbys\":").Append(a.Standbys).Append(",\"swaps\":").Append(a.Swaps)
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
                  .Append(",\"calledIn\":").Append(p.CalledIn ? "true" : "false").Append(",\"standby\":").Append(p.Standby ? "true" : "false")
                  .Append(",\"insteadOf\":\"").Append(Name(p.InsteadOf)).Append("\",\"plannedBase\":\"").Append(Name(p.PlannedBase)).Append('"')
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
            sb.Append("],\"tripMemory\":{\"allowanceHours\":").Append(double.IsNaN(m_PlanTripHours) ? "null" : m_PlanTripHours.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(",\"memoryAllowanceHours\":").Append(m_TripMemory.AllowanceHours.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(",\"guestTrips\":").Append(m_TripMemory.GuestTrips)
              .Append(",\"guestMeanHours\":").Append(double.IsNaN(m_TripMemory.GuestMeanHours) ? "null" : m_TripMemory.GuestMeanHours.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(",\"patrolTrips\":").Append(m_TripMemory.PatrolTrips).Append(",\"patrolLost\":").Append(m_TripMemory.PatrolLost).Append(",\"patrolLate\":").Append(m_TripMemory.PatrolLate)
              .Append(",\"patrolSlowestHours\":").Append(double.IsNaN(m_TripMemory.PatrolSlowestHours) ? "null" : m_TripMemory.PatrolSlowestHours.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(",\"walkFactor\":").Append(m_WalkMemory.Factor.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(",\"walkSamples\":").Append(m_WalkMemory.Samples).Append(",\"walkLostSamples\":").Append(m_WalkMemory.LostSamples)
              .Append("},\"workersKept\":").Append(kept).Append(",\"homesKept\":").Append(homes).Append(",\"called\":").Append(m_ByCitizen.Count)
              .Append(",\"calls\":").Append(m_Calls).Append(",\"sent\":").Append(m_Sent).Append(",\"taken\":").Append(m_TakenTotal)
              .Append(",\"swept\":").Append(m_SweptTotal).Append(",\"lost\":").Append(m_Lost)
              .Append(",\"costMaxMs\":").Append(m_CostMaxMs.ToString("0.####", CultureInfo.InvariantCulture))
              .Append(",\"passes\":").Append(m_Passes).Append(",\"passesOverBudget\":").Append(m_OverBudget)
              .Append(",\"callMaxMs\":").Append(m_CallMaxMs.ToString("0.####", CultureInfo.InvariantCulture))
              .Append(",\"callStepMaxMs\":{").Append(StepMaxJson()).Append('}')
              .Append(",\"passesSinceLoad\":").Append(m_PassesSinceLoad).Append(",\"callsHeld\":").Append(m_CallsHeld).Append(",\"nightHeld\":").Append(m_NightHeld)
              .Append(",\"warm\":\"").Append(PatrolWarmState()).Append('"')
              .Append(",\"riders\":{").Append(m_Riders.PatrolCountsJson()).Append("},\"carriers\":{").Append(m_Carriers.PatrolCountsJson())
              .Append("},\"frame\":").Append(now).Append('}');
            return sb.ToString();
        }
    }
}
