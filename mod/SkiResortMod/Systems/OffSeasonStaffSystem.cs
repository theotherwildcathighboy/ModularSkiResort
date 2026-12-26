// Lodges and the ski school run at half staff while their ski area is off-season or waits for snow. Pure rules: OffSeasonRules.cs. Phase
// GameSimulation, not load-bearing (WorkProviderSystem's tick reads the value whenever it runs).
// Every PollFrames sim frames (Game mode, setting SkiResortSettings.OffSeasonHalfStaff), this system does two things. Per Welcome Sign, it
// runs OffSeasonRules.Step on its released score (none: not stepped, reads in season) and keeps the season it opened in (SkiSeasonOpened).
// Per top-level lodge / school with its own WorkProvider, it sets m_MaxWorkers = OffSeasonRules.Target. The hut's and summit lodge's jobs
// ride on the carrier (MountainJobsSystem asks IsHalf).
// Nothing vanilla rewrites m_MaxWorkers after the Created frame, so this re-asserts on every poll. With the setting off, it restores all.
// The one writer of a lodge's m_MaxWorkers: its own target plus what it carries as its area's job carrier (MountainJobsSystem.CarriedBy,
// MountainJobsRules.CarrierTarget). An off-road lodge on a cat track chain hands its own jobs to the carrier. Its target goes to 0, and the
// game's tick lays the staff off. Once no staff is listed, its WorkProvider and FreeWorkplaces are removed (the shape the utility-switch
// prototype measured: no worker icons, no staffing factor). Back at a road, or off the chain, the WorkProvider returns.
// Closing (setting SkiResortSettings.OffSeasonCloseLodges): when an area turns off-season, its seasonal buildings get vanilla's Inactive option
// through the info panel's own policy event, marked as the mod's (OffSeasonRules.CloseMarker). In season, or with the setting off, the
// marked ones are activated again. The player's own choices are never touched (OffSeasonRules.CloseActionOf).
// The grooming sheds, the pump houses and the patrol buildings close the same way (ServiceActionOf, HasWork, PatrolWork); the bus depot stays open.
// Logs: "created", ARMED once per load, "OffSeason [area]", "[staff]", "[close]" per change, "!!!" once on a throw.
// Engine notes: EngineNotes/OffSeasonStaffSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Companies;
using Game.Notifications;
using Game.Policies;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class OffSeasonStaffSystem : GameSystemBase
    {
        internal const int PollFrames = 256;
        /// <summary>The update interval: the poll is every PollFrames / UpdateFrames updates, the read job's rows are taken one update later.</summary>
        internal const int UpdateFrames = 16;
        private const int PollTicks = PollFrames / UpdateFrames;

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private MountainJobsSystem m_MountainJobs;  // what a carrier lodge carries
        private SimulationSystem m_Simulation;
        private IconCommandSystem m_IconCommands;
        private SkiSnowInjectionSystem m_Injection;    // a trail's snow (the patrol's work)
        private SkiSeasonSystem m_Seasons;             // each area's open season, its key and its gun season
        private SkiLiftChargeSystem m_Charge;          // lazily: the tram lodges (ServesTram)
        private SkiOperationsSystem m_Operations;      // the grooming sheds and pump houses, and whether they have work
        private SkiRunCatalogSystem m_Catalog;         // the trails of an area (SnowOnTrails)
        private EntityQuery m_EfficiencyParamQuery;
        private EntityQuery m_WorkProviderParamQuery;

        private EntityQuery m_BuildingConfigQuery;      // the vanilla turned-off icon (BuildingConfigurationData.m_TurnedOffNotification)
        private readonly HashSet<Entity> m_IconCleared = new HashSet<Entity>();   // resort-closed buildings whose turned-off icon we removed (runtime)
        private EntityQuery m_SavedSignQuery;           // the Welcome Signs of the save (each carries its month in progress)
        private readonly HashSet<Entity> m_SavedSigns = new HashSet<Entity>();   // ... at this load: a sign placed later has not opened yet
        private EntityQuery m_PolicyQuery;              // building policies (PoliciesUISystem's m_BuildingPoliciesQuery, options half)
        private EntityArchetype m_PolicyEventArchetype; // Event + Modify, as PoliciesUISystem.OnCreate builds it

        private bool m_Armed, m_Disabled, m_LastEnabled, m_LastCloseEnabled, m_PolicyLogged;
        private ErrorLatch m_Error;
        private int m_Frame, m_Writes, m_Polls, m_Closes, m_Opens;
        private Entity m_InactivePolicy;
        private readonly HashSet<Entity> m_CloseDue = new HashSet<Entity>();   // areas whose off-season edge this poll closes
        private readonly HashSet<Entity> m_CloseHeld = new HashSet<Entity>();  // areas with a lodge close held for the tram lodges (next poll)
        private int m_TramHolds;   // lodge closes held this load until the tram lodges were known (OffSeasonRules.HoldsCloseForTram)
        private int m_TramHoldPolls;   // polls of this load that held a close (the hold ends at OffSeasonRules.TramHoldMaxPolls)
        private bool m_TramHoldReleased;   // the hold ran out this load (logged once)
        private int m_DangerWaitPolls;   // polls of this load that held a patrol's close until the danger is known (OffSeasonRules.AwaitsDanger)

        private readonly Dictionary<Entity, OffSeasonState> m_Areas = new Dictionary<Entity, OffSeasonState>();
        private readonly Dictionary<Entity, OffSeasonState> m_Waiting = new Dictionary<Entity, OffSeasonState>();   // Off = no open run for 12 game hours, in season too
        // the depot, the sheds, the pump houses and the patrols (s_ServiceKinds): whether they rest, and the closes due on this poll
        private readonly Dictionary<(Entity sign, OffSeasonRules.CloseKind kind), OffSeasonRules.RestState> m_Rests =
            new Dictionary<(Entity, OffSeasonRules.CloseKind), OffSeasonRules.RestState>();
        private readonly HashSet<(Entity sign, OffSeasonRules.CloseKind kind)> m_ServiceDue = new HashSet<(Entity, OffSeasonRules.CloseKind)>();
        private readonly HashSet<Entity> m_DepotHeld = new HashSet<Entity>();   // ... whose depot close is held for the tram lodges
        private readonly HashSet<Entity> m_DangerHeld = new HashSet<Entity>();   // patrols that close when the avalanche danger is over
        private readonly HashSet<Entity> m_TramAreas = new HashSet<Entity>();   // areas with a lodge that serves a tram (each SyncClosing)
        private static readonly OffSeasonRules.CloseKind[] s_ServiceKinds =
            { OffSeasonRules.CloseKind.Depot, OffSeasonRules.CloseKind.GroomingShed, OffSeasonRules.CloseKind.PumpHouse, OffSeasonRules.CloseKind.Patrol };
        private readonly List<OffSeasonRules.CloseKind> m_UnitKinds = new List<OffSeasonRules.CloseKind>(8);
        private int m_FirstUnit;   // the sheds and pump houses follow the linked buildings in m_Buildings from here
        private readonly List<Entity> m_Buildings = new List<Entity>(16);
        private readonly List<Entity> m_Signs = new List<Entity>(16);
        private readonly HashSet<Entity> m_SeenSigns = new HashSet<Entity>();
        private readonly List<Entity> m_AllSigns = new List<Entity>(4);
        private readonly Dictionary<Entity, int> m_StaffOf = new Dictionary<Entity, int>();   // the last read's Employee counts
        private readonly List<Entity> m_GoneSigns = new List<Entity>(4);
        private readonly HashSet<Entity> m_ObservedThisPoll = new HashSet<Entity>();   // areas whose first observation this poll took

        // The read job (StaffBurst) and the state of its poll, kept until the rows are taken at the next update.
        private StaffRows m_Rows;
        private ComponentLookup<WorkProvider> m_ProviderRO, m_ProviderRW;
        private BufferLookup<Employee> m_EmployeeRO;
        private ComponentLookup<Building> m_BuildingRO;
        private BufferLookup<Policy> m_PolicyRO;
        private BufferLookup<Efficiency> m_FactorsRW;    // DropProvider
        private ComponentLookup<PrefabRef> m_PrefabRO;   // our own lodges and the school: no job changes their prefab
        private EndFrameBarrier m_EndFrameBarrier;
        private bool m_ApplyDue, m_PollEnabled, m_PollCloseEnabled;
        private int m_Tick;
        private readonly List<StaffBurst.Write> m_StaffWrites = new List<StaffBurst.Write>(8);
        // The closes and opens of the last apply (StaffBurst.CloseJob): what was asked, and what to note when the event was sent.
        private struct AskedClose
        {
            public Entity Building;
            public bool Close, HoldDanger;
            public string Line;
        }
        private StaffCloses m_ClosesInFlight;
        private readonly List<StaffBurst.CloseAsk> m_CloseAsks = new List<StaffBurst.CloseAsk>(8);
        private readonly List<StaffBurst.CloseAnswer> m_CloseAnswers = new List<StaffBurst.CloseAnswer>(8);
        private readonly List<AskedClose> m_AskedCloses = new List<AskedClose>(8);
        // IsClosedByResort: the buildings whose Inactive entry carries the mod's marker, as of the last rows plus our own close / open since.
        // Until the first rows of a load land, IsClosedByResort reads the Policy buffer itself.
        private readonly HashSet<Entity> m_ResortClosed = new HashSet<Entity>();
        private bool m_ResortClosedKnown;

        /// <summary>The setting, read live (on when settings are not loaded).</summary>
        internal static bool EnabledSetting => Mod.Settings?.OffSeasonHalfStaff ?? OffSeasonRules.DefaultEnabled;

        /// <summary>The closing setting, read live (on when settings are not loaded).</summary>
        internal static bool CloseSetting => Mod.Settings?.OffSeasonCloseLodges ?? OffSeasonRules.DefaultCloseLodges;

        /// <summary>True while <paramref name="sign"/>'s area is off-season, or has had no open run for 12 game hours in season, and the
        /// setting is on (MountainJobsSystem halves the hut's and the summit lodge's sign jobs then). False for Entity.Null, an unknown
        /// area, or before the first poll.</summary>
        internal bool IsHalf(Entity sign) => m_Armed && !m_Disabled && EnabledSetting && IsQuiet(sign);

        /// <summary>Off-season, or in season and waiting for snow (no open run for 12 game hours).</summary>
        private bool IsQuiet(Entity sign) =>
            sign != Entity.Null && m_Areas.TryGetValue(sign, out OffSeasonState s) && s.Known &&
            (s.Off || (m_Waiting.TryGetValue(sign, out OffSeasonState w) && w.Off));

        /// <summary>The people employed at <paramref name="building"/> at the last poll (every PollFrames), -1 = no workplaces or not read
        /// yet. The hub's staff lines read it, so they wait for no hiring job.</summary>
        internal int StaffOf(Entity building) => m_StaffOf.TryGetValue(building, out int staff) ? staff : -1;

        /// <summary>True while <paramref name="sign"/>'s area is off-season (OffSeasonRules.Step), whatever the staff setting says.
        /// The hub's season hint reads it ("Closed for the summer"). False for Entity.Null, an unknown area, or before the first poll.</summary>
        internal bool IsOffSeason(Entity sign)
        {
            return m_Armed && !m_Disabled && sign != Entity.Null && m_Areas.TryGetValue(sign, out OffSeasonState s) && s.Known && s.Off;
        }

        /// <summary>True while <paramref name="sign"/>'s area is known to be in season (observed, not off-season). False for Entity.Null, an
        /// unknown area, or before the first poll (the summer furniture waits for a known season).</summary>
        internal bool IsInSeason(Entity sign)
        {
            return m_Armed && !m_Disabled && sign != Entity.Null && m_Areas.TryGetValue(sign, out OffSeasonState s) && s.Known && !s.Off;
        }

        /// <summary>A write to a building of <paramref name="sign"/>'s area waits for this load's first observation of the area
        /// (OffSeasonRules.AwaitsFirstObservation). False while not armed or once disabled, so a failed system never freezes staff.</summary>
        internal bool AwaitsFirstObservation(Entity sign)
        {
            if (!m_Armed || m_Disabled || sign == Entity.Null)
                return false;
            bool observed = m_Areas.TryGetValue(sign, out OffSeasonState s) && s.Known;
            return OffSeasonRules.AwaitsFirstObservation(true, m_Attractiveness.TryGetAreaScore(sign, out _), observed);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_MountainJobs = World.GetOrCreateSystemManaged<MountainJobsSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_IconCommands = World.GetOrCreateSystemManaged<IconCommandSystem>();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            // Vanilla singleton query (CityServiceWorkplaceInitializeSystem.__AssignQueries: IncludeSystems), as MountainJobsSystem
            m_EfficiencyParamQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<BuildingEfficiencyParameterData>() },
                Options = EntityQueryOptions.IncludeSystems,
            });
            m_WorkProviderParamQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<WorkProviderParameterData>() },
                Options = EntityQueryOptions.IncludeSystems,
            });
            m_PolicyQuery = GetEntityQuery(ComponentType.ReadOnly<PolicyData>(), ComponentType.ReadOnly<BuildingOptionData>());
            m_SavedSignQuery = GetEntityQuery(ComponentType.ReadOnly<SkiResortMonthInProgress>());
            m_BuildingConfigQuery = GetEntityQuery(ComponentType.ReadOnly<BuildingConfigurationData>());
            m_PolicyEventArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Modify>());
            m_Rows = new StaffRows();
            m_ClosesInFlight = new StaffCloses();
            m_ProviderRO = GetComponentLookup<WorkProvider>(isReadOnly: true);
            m_ProviderRW = GetComponentLookup<WorkProvider>(isReadOnly: false);
            m_EmployeeRO = GetBufferLookup<Employee>(isReadOnly: true);
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_PolicyRO = GetBufferLookup<Policy>(isReadOnly: true);
            m_FactorsRW = GetBufferLookup<Efficiency>(isReadOnly: false);
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            Mod.Log.Info($"{nameof(OffSeasonStaffSystem)} created (lodges and the ski school at half staff off-season, closed off-season)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Frame = m_Writes = m_Polls = m_Closes = m_Opens = 0;
            m_Rows.Drop();
            m_ClosesInFlight.Drop();
            m_AskedCloses.Clear();
            m_ApplyDue = false;
            m_Tick = 0;
            m_ResortClosed.Clear();
            m_ResortClosedKnown = false;
            m_Areas.Clear();
            m_Waiting.Clear();
            m_Rests.Clear();
            m_ServiceDue.Clear();
            m_DepotHeld.Clear();
            m_DangerHeld.Clear();
            m_StaffOf.Clear();
            m_CloseDue.Clear();
            m_CloseHeld.Clear();
            m_TramHolds = 0;
            m_TramHoldPolls = 0;
            m_TramHoldReleased = false;
            m_DangerWaitPolls = 0;
            m_IconCleared.Clear();
            m_InactivePolicy = Entity.Null;
            m_PolicyLogged = false;
            m_LastEnabled = EnabledSetting;
            m_LastCloseEnabled = CloseSetting;
            m_SavedSigns.Clear();
            if (m_Armed)
            {
                using (NativeArray<Entity> saved = m_SavedSignQuery.ToEntityArray(Allocator.Temp))
                    foreach (Entity e in saved)
                        m_SavedSigns.Add(e);
            }
            if (m_Armed)
                SkiLog.Armed("OffSeason", $"OffSeason: ARMED — setting {(m_LastEnabled ? "on" : "off")}; an area is off-season after " +
                             $"{OffSeasonRules.HoldToOffFrames} sim frames (12 game hours) with no open run, never while the open season runs once it has opened, in season after " +
                             $"{OffSeasonRules.HoldToOnFrames} (one game hour) with one; off-season, and in season after 12 game hours with no open run, the A-frame, chalet, grand lodge and " +
                             "school keep half their workplaces (rounded up) and the hut / summit jobs on the carrier halve; an open patrol stays full; the lifts need no " +
                             "staff, but for a tram that takes sightseers; " +
                             "upkeep is not halved (vanilla's budget formula has no honest half for it; Inactive = upkeep x0.1, no wages); " +
                             "a carrier lodge's workplaces = its own plus what it carries; an off-road lodge on a cat track chain hands its own on; " +
                             $"closing {(m_LastCloseEnabled ? "on" : "off")}: lodges, school, grooming sheds, pump houses and patrols deactivated when the area " +
                             "turns off-season (a pump house, a shed and a patrol not while they may have work), the bus depot never, the ones the mod deactivated activated in " +
                             "season or when there is work, the player's own choices left alone");
        }

        protected override void OnDestroy()
        {
            m_Rows?.Dispose();
            m_ClosesInFlight?.Dispose();
            base.OnDestroy();
        }

        /// <summary>Every UpdateFrames sim frames: the poll's read job has finished by the next update (SystemBase completes the last
        /// Dependency before it), long after the jobs it waited for.</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase) => UpdateFrames;

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(OffSeasonStaffSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                if (m_ClosesInFlight.Count > 0)
                    TakeCloses();
                if (m_ApplyDue)
                {
                    // the last poll's rows: its job finished before this update
                    m_ApplyDue = false;
                    m_Rows.Settle();
                    Apply();
                }
                m_Frame += UpdateFrames;
                if (++m_Tick % PollTicks != 0)
                    return;
                Sync();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(OffSeasonStaffSystem), " - lodge staff frozen at their last value until the next game load " +
                                                           "(MountainJobs reads full). Please report this stack", e);
            }
        }

        private void Sync()
        {
            if (!m_PrefabCatalog.IsResolved)
                return;
            m_Polls++;
            bool enabled = EnabledSetting;
            if (enabled != m_LastEnabled)
            {
                m_LastEnabled = enabled;
                Mod.Log.Info($"OffSeason: setting turned {(enabled ? "on" : "off")} — staff follow on this poll");
            }

            m_Attractiveness.CopyTopLevelLinks(m_Buildings, m_Signs);
            m_FirstUnit = m_Buildings.Count;
            if (m_Operations == null)
                m_Operations = World.GetExistingSystemManaged<SkiOperationsSystem>();
            m_UnitKinds.Clear();
            m_Operations?.AppendUnits(m_Buildings, m_Signs, m_UnitKinds);   // the list of its own last poll
            ResolveInactivePolicy();
            m_PollEnabled = enabled;
            m_PollCloseEnabled = CloseSetting;

            // The rows of the seasonal buildings: a Burst job on Dependency, taken at the next update (no wait for the hiring and efficiency
            // jobs). After a game patch that resized one of its structs, read through EntityManager now.
            if (GameLayoutGuardSystem.BurstOk(nameof(StaffBurst)))
            {
                m_ProviderRO.Update(this);
                m_EmployeeRO.Update(this);
                m_BuildingRO.Update(this);
                m_PolicyRO.Update(this);
                Dependency = m_Rows.Schedule(m_Buildings, m_InactivePolicy, m_ProviderRO, m_EmployeeRO, m_BuildingRO, m_PolicyRO, Dependency);
                m_ApplyDue = true;
            }
            else
            {
                m_Rows.ReadManaged(EntityManager, m_Buildings, m_InactivePolicy);
                Apply();
            }
        }

        /// <summary>Steps every area of the poll. After the rows, because the first look at an area reads the buildings as the save left them.</summary>
        private void StepAreas(uint now, bool enabled)
        {
            m_SeenSigns.Clear();
            m_ObservedThisPoll.Clear();
            for (int i = 0; i < m_Signs.Count; i++)
            {
                Entity sign = m_Signs[i];
                if (sign == Entity.Null || !m_SeenSigns.Add(sign))
                    continue;
                StepArea(sign, now, enabled);
            }
            // An area with no building yet has a season too: its sign carries the lifts' jobs, and its first observation releases them.
            m_Attractiveness.CopySigns(m_AllSigns);
            for (int i = 0; i < m_AllSigns.Count; i++)
            {
                if (m_AllSigns[i] != Entity.Null && m_SeenSigns.Add(m_AllSigns[i]))
                    StepArea(m_AllSigns[i], now, enabled);
            }
            m_GoneSigns.Clear();
            foreach (KeyValuePair<Entity, OffSeasonState> kv in m_Areas)
            {
                if (!m_SeenSigns.Contains(kv.Key))
                    m_GoneSigns.Add(kv.Key);
            }
            for (int i = 0; i < m_GoneSigns.Count; i++)
            {
                m_Areas.Remove(m_GoneSigns[i]);
                m_Waiting.Remove(m_GoneSigns[i]);
                foreach (OffSeasonRules.CloseKind kind in s_ServiceKinds)
                    m_Rests.Remove((m_GoneSigns[i], kind));
            }

            bool closeEnabled = m_PollCloseEnabled;
            if (closeEnabled != m_LastCloseEnabled)
            {
                m_LastCloseEnabled = closeEnabled;
                Mod.Log.Info($"OffSeason: closing turned {(closeEnabled ? "on — off-season areas close now" : "off — the buildings it closed open now")}");
                if (closeEnabled)
                {
                    foreach (KeyValuePair<Entity, OffSeasonState> kv in m_Areas)
                    {
                        if (kv.Value.Known && kv.Value.Off)
                            m_CloseDue.Add(kv.Key);
                    }
                    foreach (KeyValuePair<(Entity, OffSeasonRules.CloseKind), OffSeasonRules.RestState> kv in m_Rests)
                    {
                        if (kv.Value.Rests)
                            m_ServiceDue.Add(kv.Key);
                    }
                }
            }
        }

        /// <summary>The second half of a poll, on the rows of its read: the areas, the closed set, closing and opening, then the workplace targets.
        /// m_Buildings and m_Signs are the poll's (only Sync changes them).</summary>
        private void Apply()
        {
            bool enabled = m_PollEnabled;
            m_PrefabRO.Update(this);
            bool policyKnown = m_InactivePolicy != Entity.Null && EntityManager.Exists(m_InactivePolicy);
            m_ResortClosed.Clear();
            m_StaffOf.Clear();
            for (int i = 0; i < m_Buildings.Count && i < m_Rows.Count; i++)
            {
                if (m_Rows[i].HasProvider != 0)
                    m_StaffOf[m_Buildings[i]] = m_Rows[i].Staff;
                if (m_Rows[i].ClosedByResort != 0)
                    m_ResortClosed.Add(m_Buildings[i]);
            }
            m_ResortClosedKnown = true;
            StepAreas(m_Simulation.frameIndex, enabled);
            if (policyKnown)
                SyncClosing(m_PollCloseEnabled);
            m_CloseDue.Clear();
            m_ServiceDue.Clear();
            // A close held for the tram lodges stays due for the next poll (the area's off-season edge is not taken twice)
            foreach (Entity held in m_CloseHeld)
                m_CloseDue.Add(held);
            foreach (Entity held in m_DepotHeld)
                m_ServiceDue.Add((held, OffSeasonRules.CloseKind.Depot));
            m_DepotHeld.Clear();
            m_CloseHeld.Clear();

            if (!m_MountainJobs.TargetsReady)
                return;   // a carrier's sum is not known yet this load: writing its own target alone would lay the carried staff off
            m_StaffWrites.Clear();
            for (int i = 0; i < m_Buildings.Count && i < m_Rows.Count; i++)
            {
                Entity b = m_Buildings[i];
                if (!EntityManager.LiveObject(b) || EntityManager.HasComponent<Temp>(b))
                    continue;
                if (!DestroyedRules.Stands(true, EntityManager.HasComponent<Destroyed>(b)))
                    continue;   // no staff target on a ruin (vanilla owns a destroyed building)
                if (OffSeasonRules.HoldsLodgeWrite(AwaitsFirstObservation(m_Signs[i]), m_ObservedThisPoll.Contains(m_Signs[i])))
                    continue;   // its area's state after this load is not known yet, or this poll took it (the carried sums predate it): keep the saved staff
                if (!m_PrefabRO.TryGetComponent(b, out PrefabRef pr) || !IsSeasonal(pr.m_Prefab, out string name))
                    continue;
                if (!EntityManager.TryGetComponent(pr.m_Prefab, out WorkplaceData wd))
                    continue;   // no Workplace of its own: its jobs ride on the carrier (MountainJobsSystem)
                bool quiet = IsQuiet(m_Signs[i]);
                bool moved = m_Attractiveness.IsOffRoadSupplied(b);   // its own jobs ride on the carrier (LodgeSupplyRule.JobsLeave)
                int carried = m_MountainJobs.CarriedBy(b);
                int target = MountainJobsRules.CarrierTarget(moved ? 0 : OffSeasonRules.Target(wd.m_MaxWorkers, quiet, enabled), carried);
                StaffBurst.Row row = m_Rows[i];
                if (row.HasProvider == 0 || !EntityManager.HasComponent<WorkProvider>(b))
                {
                    if (!moved && target > 0 && IsRoadOptional(pr.m_Prefab) && !EntityManager.HasComponent<Destroyed>(b) &&
                        !EntityManager.HasComponent<Abandoned>(b) && !EntityManager.HasComponent<WorkProvider>(b))
                        AddProvider(b, name, target, wd.m_MaxWorkers, carried);
                    continue;
                }
                int staff = row.Staff;
                WorkProvider wp = row.Provider;
                bool drop = MountainJobsRules.CanDropProvider(moved, target, staff, wp.m_MaxWorkers);   // rows are one poll old: write 0 first
                if (wp.m_MaxWorkers != target)
                {
                    int before = wp.m_MaxWorkers;
                    bool raise = target > before;
                    short grace = raise ? StaffWriter.GracePeriod(m_EfficiencyParamQuery) : (short)0;
                    if (!drop)
                        m_StaffWrites.Add(new StaffBurst.Write
                        {
                            Building = b, Target = target, Cooldown = (short)(-grace), SetCooldown = (byte)(raise && grace > 0 ? 1 : 0),
                        });
                    m_Writes++;
                    Mod.Log.Info($"OffSeason [staff] {name} {SkiLog.Ent(b)} workplaces {before} -> {target} (prefab {wd.m_MaxWorkers}, staff now {staff}; " +
                                 (raise ? $"hiring, vanilla grace {grace}" : "the game's tick lays the surplus off") +
                                 (moved ? "; own jobs moved to the carrier (off-road on a cat track chain)" : string.Empty) +
                                 (carried > 0 ? $"; carries {carried} for its ski area" : string.Empty) +
                                 $"; ski area {(m_Signs[i] == Entity.Null ? "not linked" : SkiLog.Ent(m_Signs[i]))} {(quiet ? IsOffSeason(m_Signs[i]) ? "off-season" : "in season, no open run" : "in season")}" +
                                 (enabled ? string.Empty : ", setting off") + ")");
                }
                if (drop)
                    DropProvider(b, name);
            }
            if (m_StaffWrites.Count > 0)
            {
                m_ProviderRW.Update(this);
                Dependency = StaffRows.ScheduleWrites(m_StaffWrites, GameLayoutGuardSystem.BurstOk(nameof(StaffBurst)), EntityManager,
                    m_ProviderRW, Dependency);
            }
        }

        /// <summary>Closes and opens the resort's buildings by OffSeasonRules.CloseActionOf (lodges, school) and ServiceActionOf (depot,
        /// sheds, pump houses, patrols). The lever is the info panel's own event
        /// (PoliciesUISystem.ModifyPolicy: an Event + Modify entity). ModifiedSystem (Modification4) writes the Policy buffer and
        /// Building.m_OptionMask on the next frame, BuildingPoliciesSystem the turned-off icon, and the cleanup destroys the event.</summary>
        private void SyncClosing(bool enabled)
        {
            EntityCommandBuffer commands = default;
            bool haveCommands = false;
            bool inJob = GameLayoutGuardSystem.BurstOk(nameof(StaffBurst));
            m_CloseAsks.Clear();
            m_AskedCloses.Clear();
            bool awaitsDanger = false;
            bool heldThisPoll = false;   // the loop below only continues: the count after it sees every hold of this poll
            m_TramAreas.Clear();
            for (int i = 0; i < m_FirstUnit && i < m_Buildings.Count; i++)
                if (m_Signs[i] != Entity.Null && TramLodge(m_Buildings[i]))
                    m_TramAreas.Add(m_Signs[i]);   // the coach of these areas brings the tram's summer guests
            for (int i = 0; i < m_Buildings.Count && i < m_Rows.Count; i++)
            {
                Entity b = m_Buildings[i];
                if (!EntityManager.LiveObject(b) || EntityManager.HasComponent<Temp>(b) ||
                    EntityManager.HasComponent<Destroyed>(b))
                    continue;
                OffSeasonRules.CloseKind kind = CloseKindOf(i, out string name);
                if (kind == OffSeasonRules.CloseKind.None)
                    continue;
                Entity sign = m_Signs[i];
                bool linked = sign != Entity.Null;
                if (linked && AwaitsFirstObservation(sign))
                    continue;   // its area's state after this load is not known yet: keep what the save holds
                bool known = linked && m_Areas.TryGetValue(sign, out OffSeasonState st) && st.Known;
                bool off = known && m_Areas[sign].Off;
                bool service = kind != OffSeasonRules.CloseKind.Lodge && kind != OffSeasonRules.CloseKind.School;
                bool due = linked && (service ? m_ServiceDue.Contains((sign, kind)) : m_CloseDue.Contains(sign));
                bool workSeason = OffSeasonRules.WorkSeason(kind, m_Seasons.GunsMayRun(sign), m_Seasons.IsOpen(sign));
                StaffBurst.Row row = m_Rows[i];
                bool inactive = row.Inactive != 0;
                bool ours = row.ClosedByResort != 0;
                bool work, restMonth = !workSeason;
                if (kind == OffSeasonRules.CloseKind.Patrol)
                {
                    bool held = m_DangerHeld.Contains(b) && !inactive;
                    int danger = off && (ours || due || held) ? DangerWordOf(sign) : -1;
                    bool openTrail = off && m_Areas[sign].Pending;   // off-season and changing: a trail is open now
                    work = ours && OffSeasonRules.PatrolWork(workSeason, danger, openTrail, workSeason && !openTrail && SnowOnTrails(sign));
                    bool awaits = OffSeasonRules.AwaitsDanger(off, !inactive && (due || held), SkiHazardSystem.DangerKnown, m_DangerWaitPolls);
                    awaitsDanger |= awaits;
                    bool urgent = OffSeasonRules.PatrolDanger(danger) || openTrail || awaits;
                    due = OffSeasonRules.PatrolCloseDue(due, urgent, ref held);
                    if (held)
                        m_DangerHeld.Add(b);
                    else
                        m_DangerHeld.Remove(b);
                    workSeason |= urgent;
                }
                else
                    work = workSeason && m_Operations != null && m_Operations.HasWork(sign, kind);
                // a lodge in reach of a tram base stays open for the summer sightseers (SkiLiftChargeSystem.ServesTram), and a bus depot always
                // (SkiDepotRules.StaysOpen: its buses run the city's lines all year). One that the resort closed in an older save opens again.
                bool tram = kind == OffSeasonRules.CloseKind.Lodge ? TramLodge(b)
                    : kind == OffSeasonRules.CloseKind.Depot && SkiDepotRules.StaysOpen(SkiDepotRules.DepotTakesGuests, m_TramAreas.Contains(sign));
                OffSeasonRules.CloseAction ActionOf(bool isInactive, bool isOurs) => service
                    ? OffSeasonRules.ServiceActionOf(enabled, linked, known, off, workSeason, work, due, isInactive, isOurs, tram)
                    : OffSeasonRules.CloseActionOf(enabled, linked, known, off, due, isInactive, isOurs, tram);
                OffSeasonRules.CloseAction action = ActionOf(inactive, ours);
                // A lodge's close, and the depot's, waits for the lift charge's tram lodges: before them every lodge reads "no tram", and the tram's own
                // lodges would close at load and open again seconds later
                bool tramKnown = TramLodgesKnown();
                bool mayServeTram = kind == OffSeasonRules.CloseKind.Lodge || kind == OffSeasonRules.CloseKind.Depot;
                if (OffSeasonRules.HoldsCloseForTram(action, mayServeTram, tramKnown, m_TramHoldPolls))
                {
                    heldThisPoll = true;
                    if ((kind == OffSeasonRules.CloseKind.Depot ? m_DepotHeld : m_CloseHeld).Add(sign) && m_TramHolds++ == 0)
                        Mod.Log.Info($"OffSeason [close] ski area {SkiLog.Ent(sign)}: lodge closes held, the lodges a tram serves are not " +
                                     "known yet this load (the lift charge's first snapshot with the lift census and the resort links); a " +
                                     $"later poll closes them (at most {OffSeasonRules.TramHoldMaxPolls} polls)");
                    continue;
                }
                if (action == OffSeasonRules.CloseAction.Close && mayServeTram && !tramKnown && !m_TramHoldReleased)
                {
                    m_TramHoldReleased = true;
                    Mod.Log.Warn($"OffSeason [close] ski area {SkiLog.Ent(sign)}: the tram lodges are still not known after " +
                                 $"{m_TramHoldPolls} held polls; the lodge closes go ahead (a tram's lodge opens again at a later snapshot)");
                }
                if (action == OffSeasonRules.CloseAction.None)
                {
                    if (ours && inactive)
                        ClearTurnedOffIcon(b);
                    continue;
                }
                bool close = action == OffSeasonRules.CloseAction.Close;
                bool holdDanger = !close && kind == OffSeasonRules.CloseKind.Patrol && off && restMonth;
                string line = $"OffSeason [close] {name} {SkiLog.Ent(b)} " +
                             (close
                                 ? $"deactivated: ski area {SkiLog.Ent(sign)} off-season (vanilla Inactive: upkeep x0.1, no wages)"
                                 : "activated again: " + (service && tram ? SkiDepotRules.DepotTakesGuests ? "its ski area's tram takes summer sightseers" : "its buses run the city's lines all year" : tram ? $"within {SkiLiftSpreadRules.TramReachM:F0} m of a tram's base station or in its base area (its summer sightseers)"
                                     : !enabled ? "closing turned off" : !linked ? "not linked to a ski area" : !off ? $"ski area {SkiLog.Ent(sign)} in season"
                                     : $"ski area {SkiLog.Ent(sign)} has work for it before its season" + (kind == OffSeasonRules.CloseKind.Patrol
                                         ? $" (avalanche danger word {DangerWordOf(sign)}, open trail {(m_Areas[sign].Pending ? "yes" : "no")})" : string.Empty)));
                // The rows are one poll old. A player's own switch in that window must win, so the two flags are read again (a close or
                // an open: a few per season). The resort acts only when the fresh state asks for the same action. The job reads them, because a read
                // here waits for every job that writes a building.
                if (inJob)
                {
                    m_CloseAsks.Add(new StaffBurst.CloseAsk { Building = b, Allowed = OffSeasonRules.StatesFor(action, ActionOf), Close = (byte)(close ? 1 : 0) });
                    m_AskedCloses.Add(new AskedClose { Building = b, Close = close, HoldDanger = holdDanger, Line = line });
                    if (close)
                        m_ResortClosed.Add(b);   // at once, as the event is sent; TakeCloses puts a refused one right
                    else
                        m_ResortClosed.Remove(b);
                    continue;
                }
                bool inactiveNow = InactiveNow(b), oursNow = ClosedByResortNow(b);
                if (!OffSeasonRules.SameActionNow(action, ActionOf(inactiveNow, oursNow)))
                {
                    if (oursNow)
                        m_ResortClosed.Add(b);
                    else
                        m_ResortClosed.Remove(b);
                    continue;
                }
                // The panel's event through an EndFrameBarrier buffer: it plays back at the start of the next frame, and ModifiedSystem
                // (Modification4) applies it in that frame, as it did for the EntityManager event (no structural change here).
                if (!haveCommands)
                {
                    commands = m_EndFrameBarrier.CreateCommandBuffer();
                    haveCommands = true;
                }
                Entity e = commands.CreateEntity(m_PolicyEventArchetype);
                commands.SetComponent(e, new Modify(b, m_InactivePolicy, close, close ? OffSeasonRules.CloseMarker : 0f));
                NoteClose(new AskedClose { Building = b, Close = close, HoldDanger = holdDanger, Line = line });
            }
            if (heldThisPoll)
                m_TramHoldPolls++;
            if (awaitsDanger)
                m_DangerWaitPolls++;
            if (m_CloseAsks.Count == 0)
                return;
            m_BuildingRO.Update(this);
            m_PolicyRO.Update(this);
            Dependency = m_ClosesInFlight.Schedule(m_CloseAsks, m_InactivePolicy, m_PolicyEventArchetype, m_EndFrameBarrier.CreateCommandBuffer(),
                m_BuildingRO, m_PolicyRO, Dependency);
            m_EndFrameBarrier.AddJobHandleForProducer(Dependency);
        }

        /// <summary>The answers of the last closes and opens: a sent event is counted and logged, a refused one (the player switched the building in
        /// the poll window) takes the state that the job read.</summary>
        private void TakeCloses()
        {
            m_ClosesInFlight.Take(m_CloseAnswers);
            for (int i = 0; i < m_CloseAnswers.Count && i < m_AskedCloses.Count; i++)
            {
                if (m_CloseAnswers[i].Sent != 0)
                    NoteClose(m_AskedCloses[i]);
                else if (m_CloseAnswers[i].ClosedByResort != 0)
                    m_ResortClosed.Add(m_AskedCloses[i].Building);
                else
                    m_ResortClosed.Remove(m_AskedCloses[i].Building);
            }
            m_AskedCloses.Clear();
        }

        private void NoteClose(in AskedClose asked)
        {
            m_IconCleared.Remove(asked.Building);
            if (asked.Close)
            {
                m_Closes++;
                m_ResortClosed.Add(asked.Building);
            }
            else
            {
                m_Opens++;
                m_ResortClosed.Remove(asked.Building);
                if (asked.HoldDanger)
                    m_DangerHeld.Add(asked.Building);
            }
            Mod.Log.Info(asked.Line);
        }

        /// <summary>The area's avalanche danger word (DangerLevel) at the last hourly pass, -1 with the hazards off.</summary>
        private static int DangerWordOf(Entity sign) => SkiHazardSystem.DangerWordOf(sign);

        /// <summary>A trail of the area has snow enough for a groomer, whatever its kind (a cat track does not count). Asked only for a
        /// patrol that the resort closed, in the months with work.</summary>
        private bool SnowOnTrails(Entity sign)
        {
            IRunSource runs = m_Catalog;
            for (int i = 0; i < runs.Count; i++)
            {
                RunSourceView v = runs.Get(i);
                if (v.Bound && v.Gate == sign && v.Kind >= 0 && !RunFeatures.FromKind(v.Kind).IsCatTrack &&
                    m_Injection.GetRunSnow(v.Run, (RunKind)v.Kind, v.BottomM, v.TopM).MeanDepthM >= TrailSnowRules.GroomMinDepthM)
                    return true;
            }
            return false;
        }

        /// <summary>A building the resort closed for the season shows no orange turned-off icon over it all summer (lodges and the
        /// school would wear one). BuildingPoliciesSystem adds the icon once, at the policy's Modify event
        /// (BuildingPoliciesSystem.cs:85-89), and removes it when the policy goes; this removes it once after our close (the Inactive bit set:
        /// the event is processed). The player's own switch-off keeps its icon (not ours).</summary>
        private void ClearTurnedOffIcon(Entity b)
        {
            if (m_IconCleared.Contains(b) || m_BuildingConfigQuery.IsEmptyIgnoreFilter)
                return;
            Entity icon = m_BuildingConfigQuery.GetSingleton<BuildingConfigurationData>().m_TurnedOffNotification;
            if (icon != Entity.Null)
                m_IconCommands.CreateCommandBuffer().Remove(b, icon);
            m_IconCleared.Add(b);
        }

        /// <summary>The lift charge knows this load's tram lodges (SkiLiftChargeSystem.TramLodgesKnown). True without the system.</summary>
        private bool TramLodgesKnown()
        {
            if (m_Charge == null)
                m_Charge = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            return m_Charge == null || m_Charge.TramLodgesKnown;
        }

        /// <summary>The lodge is a complete tram's summer lodge (SkiLiftSpreadRules.SummerLodge, the lift charge snapshot).</summary>
        private bool TramLodge(Entity b)
        {
            if (m_Charge == null)
                m_Charge = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            return m_Charge != null && m_Charge.ServesTram(b);
        }

        /// <summary>Vanilla's Inactive option (PlayerSwitchSystem), Null before the first poll of a load.</summary>
        internal Entity InactivePolicy => m_InactivePolicy;

        /// <summary>True when the resort itself closed <paramref name="b"/> (the Inactive policy entry carrying OffSeasonRules.CloseMarker).
        /// A lodge the player switched off reads false. False while not armed or once disabled.</summary>
        internal bool IsClosedByResort(Entity b) =>
            m_Armed && !m_Disabled && m_InactivePolicy != Entity.Null && (m_ResortClosedKnown ? m_ResortClosed.Contains(b) : ClosedByResortNow(b));

        /// <summary>Building.m_OptionMask has BuildingOption.Inactive now. Read right before a close or an open, with Burst off (SyncClosing).</summary>
        private bool InactiveNow(Entity b) =>
            EntityManager.TryGetComponent(b, out Building building) && (building.m_OptionMask & (1u << (int)BuildingOption.Inactive)) != 0;

        /// <summary>The Inactive policy entry this mod wrote (OffSeasonRules.ClosedByResort on the building's Policy buffer). Before the
        /// first rows of a load (a few seconds), and with Burst off right before a close or an open (SyncClosing): other reads come from the rows.</summary>
        private bool ClosedByResortNow(Entity b)
        {
            if (!EntityManager.TryGetBuffer(b, isReadOnly: true, out DynamicBuffer<Policy> policies))
                return false;
            for (int i = 0; i < policies.Length; i++)
            {
                Policy p = policies[i];
                if (p.m_Policy == m_InactivePolicy)
                    return OffSeasonRules.ClosedByResort((p.m_Flags & PolicyFlags.Active) != 0, p.m_Adjustment);
            }
            return false;
        }

        /// <summary>The building policy whose option is Inactive (the panel's on / off toggle), found once per load. Logs once if missing:
        /// then nothing closes.</summary>
        private bool ResolveInactivePolicy()
        {
            if (m_InactivePolicy != Entity.Null && EntityManager.Exists(m_InactivePolicy))
                return true;
            m_InactivePolicy = Entity.Null;
            using (var entities = m_PolicyQuery.ToEntityArray(Unity.Collections.Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    BuildingOptionData d = EntityManager.GetComponentData<BuildingOptionData>(entities[i]);
                    if (BuildingUtils.HasOption(d, BuildingOption.Inactive))
                    {
                        m_InactivePolicy = entities[i];
                        break;
                    }
                }
            }
            if (!m_PolicyLogged)
            {
                m_PolicyLogged = true;
                Mod.Log.Info(m_InactivePolicy != Entity.Null
                    ? $"OffSeason: closing uses the building policy {SkiLog.Ent(m_InactivePolicy)} (option Inactive)"
                    : "OffSeason: no building policy with the Inactive option found — closing lodges off-season does nothing this load");
            }
            return m_InactivePolicy != Entity.Null;
        }

        private bool IsRoadOptional(Entity prefab)
        {
            return m_PrefabCatalog.LodgeDefs.TryGetValue(prefab, out LodgeDef lodge) && lodge.RoadRule == LodgeRoadRule.RoadOptional;
        }

        /// <summary>Back at a road or off the chain: the WorkProvider and Employee buffer the Created frame gave it
        /// (CityServiceWorkplaceInitializeSystem.cs:103-121 adds them only then), with vanilla's grace, as MountainJobsSystem does for a sign.</summary>
        private void AddProvider(Entity b, string name, int target, int prefabMax, int carried)
        {
            short grace = StaffWriter.GracePeriod(m_EfficiencyParamQuery);
            StaffWriter.AddProvider(EntityManager, b, target, grace);
            m_Writes++;
            Mod.Log.Info($"OffSeason [staff] {name} {SkiLog.Ent(b)} WorkProvider back, workplaces {target} (prefab {prefabMax}" +
                         (carried > 0 ? $", carries {carried}" : string.Empty) + $"; at a road or off the cat track chain; vanilla grace {grace})");
        }

        /// <summary>0 workplaces and no staff listed: WorkProvider and FreeWorkplaces are removed. The staffing factors read 1, and the two
        /// worker icons are removed (WorkProviderSystem's writers of all four skip a building without WorkProvider, :232-312).</summary>
        private void DropProvider(Entity b, string name)
        {
            if (!m_WorkProviderParamQuery.IsEmptyIgnoreFilter)
            {
                WorkProviderParameterData p = m_WorkProviderParamQuery.GetSingleton<WorkProviderParameterData>();
                IconCommandBuffer icons = m_IconCommands.CreateCommandBuffer();
                icons.Remove(b, p.m_UneducatedNotificationPrefab);
                icons.Remove(b, p.m_EducatedNotificationPrefab);
            }
            // In a job and a command buffer: a buffer write and two removals here waited for every job of the city. A vanilla tick in between
            // changes nothing: with 0 workplaces it writes the same factors and adds no icon (WorkProviderSystem.UpdateNotificationAndEfficiency).
            if (GameLayoutGuardSystem.BurstOk(nameof(StaffBurst)))
            {
                m_FactorsRW.Update(this);
                Dependency = new StaffBurst.FactorJob { Building = b, Factors = m_FactorsRW }.Schedule(Dependency);
            }
            else if (EntityManager.TryGetBuffer(b, isReadOnly: false, out DynamicBuffer<Efficiency> factors))
            {
                StaffBurst.ClearStaffFactors(factors);
            }
            EntityCommandBuffer commands = m_EndFrameBarrier.CreateCommandBuffer();
            commands.RemoveComponent<WorkProvider>(b);
            commands.RemoveComponent<FreeWorkplaces>(b);
            m_Writes++;
            Mod.Log.Info($"OffSeason [staff] {name} {SkiLog.Ent(b)} WorkProvider removed (0 workplaces, no staff listed; its jobs ride on the carrier)");
        }

        private void StepArea(Entity sign, uint now, bool enabled)
        {
            if (!EntityManager.LiveObject(sign) ||
                !m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) || v.WriteHeld)
                return;   // no released score: not stepped, reads in season
            m_Areas.TryGetValue(sign, out OffSeasonState st);
            bool wasKnown = st.Known, wasOff = st.Off;
            bool noRun = v.Result.SeasonRuns == 0;   // The area-season state
            bool inOpenSeason = m_Seasons.IsOpen(sign);
            int seasonKey = m_Seasons.KeyOf(sign);
            bool marked = EntityManager.HasComponent<SkiSeasonOpened>(sign);
            int openedKey = marked ? EntityManager.GetComponentData<SkiSeasonOpened>(sign).m_OpenKey
                : noRun && inOpenSeason && SavedOpened(sign) ? seasonKey : OffSeasonRules.NeverOpened;
            bool stays = OffSeasonRules.StaysInSeason(inOpenSeason, openedKey, seasonKey);
            OffSeasonRules.Step(ref st, noRun, now, stays);
            m_Areas[sign] = st;
            int mark = OffSeasonRules.MarksOpened(st, noRun, inOpenSeason) ? seasonKey : openedKey;
            if (!marked)
                m_EndFrameBarrier.CreateCommandBuffer().AddComponent(sign, new SkiSeasonOpened(mark));   // once per sign (a second poll before it plays back adds the same)
            else if (mark != openedKey)
                EntityManager.SetComponentData(sign, new SkiSeasonOpened(mark));   // our own component: once per season
            if (!marked || mark != openedKey)
                Mod.Log.Info($"OffSeason [opened] Welcome Sign {SkiLog.Ent(sign)}: " + (mark == seasonKey
                    ? $"opened in season {seasonKey}{(noRun ? " (read from the saved buildings)" : string.Empty)}: in season until the open season ends"
                    : $"not opened yet in season {seasonKey}") + $" (open season now: {(inOpenSeason ? "yes" : "no")})");
            if (!wasKnown && st.Known)
                m_ObservedThisPoll.Add(sign);
            if (st.Known && st.Off && (!wasKnown || !wasOff))
                m_CloseDue.Add(sign);   // the off-season edge (or the first observation after a load reads off-season)
            StepWaiting(sign, noRun, now, st.Off);
            StepRests(sign, st.Off, inOpenSeason, wasKnown);
            if (wasKnown && wasOff == st.Off)
                return;
            Mod.Log.Info($"OffSeason [area] Welcome Sign {SkiLog.Ent(sign)}: " +
                         (st.Off
                             ? $"off-season (no open run{(wasKnown ? " for 12 game hours" : " at load")}) — " +
                               (enabled ? "lodges and the school at half staff" : "setting off: staff stay full")
                             : noRun ? "in season (no open run at load, but it has opened this season) — full staff"
                             : $"in season (an open run{(wasKnown ? " for one game hour" : " at load")}) — full staff"));
        }

        /// <summary>The area's waiting state (OffSeasonRules.WaitingAtLoad, then Step without the season): half staff in season too.</summary>
        private void StepWaiting(Entity sign, bool noRun, uint now, bool offSeason)
        {
            if (!m_Waiting.TryGetValue(sign, out OffSeasonState w) || !w.Known)
            {
                m_Waiting[sign] = OffSeasonRules.WaitingAtLoad(noRun, noRun && SavedHalf(sign), now);
                return;
            }
            bool was = w.Off;
            OffSeasonRules.Step(ref w, noRun, now);
            m_Waiting[sign] = w;
            if (was != w.Off && !offSeason)
                Mod.Log.Info($"OffSeason [area] Welcome Sign {SkiLog.Ent(sign)}: in season, " +
                             (w.Off ? "no open run for 12 game hours: lodges open at half staff" : "an open run for one game hour: full staff") +
                             (EnabledSetting ? string.Empty : " (setting off: staff stay full)"));
        }

        /// <summary>A lodge or the school of the area was saved on part of its workplaces (OffSeasonRules.ReadsHalf). Once per area and load.</summary>
        private bool SavedHalf(Entity sign)
        {
            m_PrefabRO.Update(this);
            for (int i = 0; i < m_FirstUnit && i < m_Buildings.Count; i++)
            {
                if (m_Signs[i] == sign && i < m_Rows.Count && m_Rows[i].HasProvider != 0 && m_PrefabRO.TryGetComponent(m_Buildings[i], out PrefabRef pr) &&
                    IsSeasonal(pr.m_Prefab, out _) && EntityManager.TryGetComponent(pr.m_Prefab, out WorkplaceData wd) &&
                    OffSeasonRules.ReadsHalf(m_Rows[i].Provider.m_MaxWorkers, wd.m_MaxWorkers))
                    return true;
            }
            return false;
        }

        /// <summary>Whether the area's depot, sheds, pump houses and patrols rest, and the closes that just became due (OffSeasonRules.RestDue).</summary>
        private void StepRests(Entity sign, bool offSeason, bool openSeason, bool wasKnown)
        {
            bool closedInSave = !wasKnown && offSeason && AnyClosedInSave(sign);
            bool gunSeason = m_Seasons.GunsMayRun(sign);
            foreach (OffSeasonRules.CloseKind kind in s_ServiceKinds)
            {
                m_Rests.TryGetValue((sign, kind), out OffSeasonRules.RestState rest);
                if (OffSeasonRules.RestDue(ref rest, offSeason && !OffSeasonRules.WorkSeason(kind, gunSeason, openSeason), closedInSave))
                    m_ServiceDue.Add((sign, kind));
                m_Rests[(sign, kind)] = rest;
            }
        }

        /// <summary>The save holds a building of the area that the resort closed. Once per area and load.</summary>
        private bool AnyClosedInSave(Entity sign)
        {
            for (int i = 0; i < m_Buildings.Count && i < m_Rows.Count; i++)
                if (m_Signs[i] == sign && m_Rows[i].ClosedByResort != 0)
                    return true;
            return false;
        }

        /// <summary>OffSeasonRules.OpenedBySavedBuildings on the area's lodges and school as the save left them: at the first look nothing
        /// of ours has written them yet (AwaitsFirstObservation).</summary>
        private bool SavedOpened(Entity sign)
        {
            int closed = 0, on = 0;
            m_PrefabRO.Update(this);
            for (int i = 0; i < m_Buildings.Count && i < m_Rows.Count; i++)
            {
                Entity b = m_Buildings[i];
                if (m_Signs[i] != sign || !m_PrefabRO.TryGetComponent(b, out PrefabRef pr) || !IsSeasonal(pr.m_Prefab, out _))
                    continue;
                if (m_Rows[i].ClosedByResort != 0)
                    closed++;
                else if (m_Rows[i].Inactive == 0)
                    on++;
            }
            return OffSeasonRules.OpenedBySavedBuildings(m_SavedSigns.Contains(sign), CloseSetting && m_InactivePolicy != Entity.Null, closed, on);
        }

        /// <summary>The close kind of m_Buildings[<paramref name="i"/>]. None: anything the resort does not close.</summary>
        private OffSeasonRules.CloseKind CloseKindOf(int i, out string name)
        {
            name = null;
            if (i >= m_FirstUnit)
            {
                OffSeasonRules.CloseKind unit = i - m_FirstUnit < m_UnitKinds.Count ? m_UnitKinds[i - m_FirstUnit] : OffSeasonRules.CloseKind.None;
                name = unit == OffSeasonRules.CloseKind.PumpHouse ? "pump house" : "grooming shed";
                return unit;
            }
            if (!m_PrefabRO.TryGetComponent(m_Buildings[i], out PrefabRef pr))
                return OffSeasonRules.CloseKind.None;
            if (m_PrefabCatalog.DepotPrefabSet.Contains(pr.m_Prefab))
            {
                name = "bus depot";
                return OffSeasonRules.CloseKind.Depot;
            }
            if (m_PrefabCatalog.PatrolDefs.TryGetValue(pr.m_Prefab, out PatrolDef patrol))
            {
                name = patrol.BuildItemId == "patrolHQ" ? "patrol HQ" : "patrol hut";
                return OffSeasonRules.CloseKind.Patrol;
            }
            return !IsSeasonal(pr.m_Prefab, out name) ? OffSeasonRules.CloseKind.None
                 : name == "school" ? OffSeasonRules.CloseKind.School : OffSeasonRules.CloseKind.Lodge;
        }

        private bool IsSeasonal(Entity prefab, out string name)
        {
            name = null;
            if (m_PrefabCatalog.LodgeDefs.TryGetValue(prefab, out LodgeDef lodge))
            {
                name = lodge.Id;
                return OffSeasonRules.IsSeasonal(true, false);
            }
            if (m_PrefabCatalog.TryGetSchool(prefab, out SchoolDef _))
            {
                name = "school";
                return OffSeasonRules.IsSeasonal(false, true);
            }
            return false;
        }

        /// <summary>The setting, each area's state and every seasonal building's workplaces vs its prefab.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  off-season staff: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
              .Append(", setting ").Append(EnabledSetting ? "on" : "off").Append(", polls ").Append(m_Polls)
              .Append(", writes ").Append(m_Writes).Append("; closing ").Append(CloseSetting ? "on" : "off")
              .Append(", closed ").Append(m_Closes).Append(", opened ").Append(m_Opens).Append(';');
            if (m_Areas.Count == 0)
                sb.Append(" no area observed");
            foreach (KeyValuePair<Entity, OffSeasonState> kv in m_Areas)
                sb.Append(" sign ").Append(SkiLog.Ent(kv.Key)).Append(kv.Value.Off ? " off-season" : " in season")
                  .Append(kv.Value.Pending ? " (changing)" : string.Empty)
                  .Append(!kv.Value.Off && IsQuiet(kv.Key) ? ", no open run for 12 h (half staff)" : string.Empty).Append(';');
            for (int i = m_FirstUnit; i < m_Buildings.Count; i++)
                sb.Append(' ').Append(CloseKindOf(i, out string unit) == OffSeasonRules.CloseKind.None ? "?" : unit).Append(' ').Append(SkiLog.Ent(m_Buildings[i]))
                  .Append(m_ResortClosed.Contains(m_Buildings[i]) ? " closed by the resort;" : " not closed by the resort;");
            for (int i = 0; i < m_Buildings.Count; i++)
            {
                Entity b = m_Buildings[i];
                if (!EntityManager.Exists(b) || !EntityManager.TryGetComponent(b, out PrefabRef pr) || !IsSeasonal(pr.m_Prefab, out string name))
                    continue;
                int full = EntityManager.TryGetComponent(pr.m_Prefab, out WorkplaceData wd) ? wd.m_MaxWorkers : -1;
                bool moved = m_Attractiveness.IsOffRoadSupplied(b);
                int carried = m_MountainJobs.CarriedBy(b);
                if (!EntityManager.TryGetComponent(b, out WorkProvider wp))
                {
                    if (moved)
                        sb.Append(' ').Append(name).Append(' ').Append(SkiLog.Ent(b)).Append(": no WorkProvider, own jobs on the carrier;");
                    continue;
                }
                int staff = EntityManager.HasBuffer<Employee>(b) ? EntityManager.GetBuffer<Employee>(b, isReadOnly: true).Length : 0;
                sb.Append(' ').Append(name).Append(' ').Append(SkiLog.Ent(b)).Append(": workplaces ").Append(wp.m_MaxWorkers)
                  .Append(" of ").Append(full).Append(", staff ").Append(staff)
                  .Append(carried > 0 ? ", carries " + carried.ToString(CultureInfo.InvariantCulture) : string.Empty)
                  .Append(moved ? ", own jobs on the carrier" : string.Empty).Append(';');
            }
            sb.Append('\n');
        }

    }
}
