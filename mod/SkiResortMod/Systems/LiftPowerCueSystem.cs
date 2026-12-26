// Strips the vanilla electricity icons that lifts carry only because they are built as high-voltage lines (LiftLineIconRule.Strips).
// On every station it strips the transformer cues ElectricityStatusSystem writes (transformer bottleneck, not enough production,
// bottleneck: BuildingNotificationJob, ElectricityStatusSystem.cs:131-134). It also strips the consumer cues DispatchElectricitySystem
// writes (no electricity, building bottleneck: :141-142). On every lift line edge it strips the net bottleneck cue (NetEdgeNotificationJob,
// :66).
// Kept: the base station's low-voltage icon (ConnectionWarningSystem, not touched here), and on a base with a supply whose lift stands for lack of
// power the game's own no-electricity or bottleneck warning (LiftLineIconRule.NoPowerCue decides, once per dispatch).
// Both vanilla systems run once every 128 simulation frames: DispatchElectricitySystem at offset 126 and ElectricityStatusSystem at 127
// (DispatchElectricitySystem.cs:222-230, ElectricityStatusSystem.cs:195-203). They run in GameSimulation (SystemOrder.cs:444, :448). They
// queue their icons in IconCommandBuffers played back at ModificationEnd.
// This system runs every simulation frame right after ElectricityStatusSystem (Mod.cs: UpdateAfter, phase GameSimulation, load-bearing). It
// acts only on those two frames, plus once after each Game load (icons from a save). Its buffer is created after theirs, so its Remove
// commands win at playback and the vanilla icon never shows (IconCommandSystem.cs:106-160, the same mechanism as LiftLineIconSystem's
// header). Stations and lift edges come from the lift census scope, O(lifts); a periodic city walk audits it (EngineNotes "Which edges").
// Logs: "created", ARMED per Game load, the first scope audit per load ("LiftPowerCue [scope]"), "!!!" once on a throw (then off).
// DUMP: AppendDump. Engine notes: EngineNotes/LiftLineIconSystem.md (one note for both systems).

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Notifications;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftPowerCueSystem : GameSystemBase
    {
        internal const uint VanillaInterval = 128;
        internal const uint DispatchOffset = 126;     // DispatchElectricitySystem.GetUpdateOffset
        internal const uint StatusOffset = 127;       // ElectricityStatusSystem.GetUpdateOffset

        private SimulationSystem m_Simulation;
        private SkiPrefabCatalogSystem m_Catalog;
        private LiftCensusSystem m_Census;            // the station list; resolved lazily, never created
        private IconCommandSystem m_IconCommandSystem;
        private EntityQuery m_StationQuery;
        private EntityQuery m_EdgeQuery;
        private EntityQuery m_ElectricityConfigQuery;

        private ElectricityParameterData m_Icons;
        private bool m_Armed, m_Disabled, m_FullPass, m_AtLoad;
        private SkiLiftChargeSystem m_Charge;         // the lift's season hold; resolved lazily, never created
        private readonly Dictionary<Entity, LiftLineIconRule.PowerCueState> m_CueState = new Dictionary<Entity, LiftLineIconRule.PowerCueState>();
        private int m_CueShown;
        private ErrorLatch m_Error;
        private int m_DispatchPasses, m_StatusPasses, m_StationRemoves, m_EdgeRemoves;

        // The census scope of the edge pass (EngineNotes "Which edges"). Lookups: archetype tests and our own static stubs, no job wait.
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Edge> m_EdgeRO;
        private ComponentLookup<ElectricityNodeConnection> m_PoweredRO;
        private ComponentLookup<Temp> m_TempRO;
        private BufferLookup<Game.Net.SubNet> m_SubNetRO;
        private readonly List<Entity> m_ScopeLift = new List<Entity>(64);
        private readonly List<Entity> m_ScopeStations = new List<Entity>(16);
        private readonly List<Entity> m_Scope = new List<Entity>(128);
        private readonly List<Entity> m_Walk = new List<Entity>(128);
        private readonly List<Entity> m_SubScratch = new List<Entity>(16);
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();
        private Func<Entity, bool> m_IsCueEdge, m_IsGone;
        private Func<Entity, List<Entity>, int> m_SubNetsOf;
        private readonly List<Entity> m_AuditScope = new List<Entity>(128), m_AuditWalk = new List<Entity>(128);
        private Entity m_CueMarker;
        private HashSet<Entity> m_CueLines;
        private bool m_FirstEdgePass, m_MissSeen, m_AuditLogged;
        private int m_ScopePasses, m_WalkPasses;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_IconCommandSystem = World.GetOrCreateSystemManaged<IconCommandSystem>();
            m_StationQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            // ElectricityStatusSystem's own edge query (ElectricityStatusSystem.cs:211).
            m_EdgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<ElectricityNodeConnection>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            m_ElectricityConfigQuery = GetEntityQuery(ComponentType.ReadOnly<ElectricityParameterData>());
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_EdgeRO = GetComponentLookup<Edge>(isReadOnly: true);
            m_PoweredRO = GetComponentLookup<ElectricityNodeConnection>(isReadOnly: true);
            m_TempRO = GetComponentLookup<Temp>(isReadOnly: true);
            m_SubNetRO = GetBufferLookup<Game.Net.SubNet>(isReadOnly: true);
            m_IsCueEdge = IsCueEdge;
            m_IsGone = IsGone;
            m_SubNetsOf = SubNetsOf;
            Mod.Log.Info($"{nameof(LiftPowerCueSystem)} created (strips the vanilla transformer and high-voltage warnings from lifts)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Disabled = false;
            m_DispatchPasses = m_StatusPasses = m_StationRemoves = m_EdgeRemoves = 0;
            m_ScopePasses = m_WalkPasses = 0;
            m_FirstEdgePass = true;
            m_MissSeen = m_AuditLogged = false;
            m_Armed = mode == GameMode.Game && !m_ElectricityConfigQuery.IsEmptyIgnoreFilter;
            m_FullPass = m_AtLoad = m_Armed;
            m_CueState.Clear();
            m_CueShown = 0;
            if (!m_Armed)
            {
                if (mode == GameMode.Game)
                    Mod.Log.Error("!!! LiftPowerCue: NOT ARMED (no ElectricityParameterData) — vanilla electricity warnings stay on lifts");
                return;
            }
            m_Icons = m_ElectricityConfigQuery.GetSingleton<ElectricityParameterData>();
            SkiLog.Armed("LiftPowerCue", "LiftPowerCue: ARMED — strips from base and top stations the transformer, not-enough-production, bottleneck, " +
                         "no-electricity and building-bottleneck warnings, from lift lines the bottleneck warning, on the frames " +
                         $"DispatchElectricitySystem ({DispatchOffset}) and ElectricityStatusSystem ({StatusOffset}) of {VanillaInterval} " +
                         "write them; the base station keeps its low-voltage icon, and one with a supply its no-power warning while the lift stands for it");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftPowerCueSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                uint f = m_Simulation.frameIndex & (VanillaInterval - 1);
                bool dispatch = m_FullPass || f == DispatchOffset;
                bool status = m_FullPass || f == StatusOffset;
                if (!dispatch && !status)
                    return;
                if (!m_Catalog.IsResolved)
                    return;
                m_FullPass = false;
                // Created after the vanilla buffers of this frame: our commands sort after theirs (file header).
                IconCommandBuffer icb = m_IconCommandSystem.CreateCommandBuffer();
                if (dispatch)
                {
                    m_DispatchPasses++;
                    m_CueShown = 0;
                }
                if (status)
                    m_StatusPasses++;
                Stations(icb, dispatch, status);
                if (status)
                    Edges(icb);
                if (dispatch && m_Census != null && m_Census.IsArmed && m_Census.Builds > 0)
                    m_AtLoad = false;   // the first pass that could judge a lift
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(LiftPowerCueSystem), " — vanilla electricity warnings stay on lifts until the next game load. Please " +
                                                         "report this stack", e);
            }
        }

        private void Stations(IconCommandBuffer icb, bool dispatch, bool status)
        {
            var defs = m_Catalog.StationDefs;
            if (m_Census == null)
                m_Census = World.GetExistingSystemManaged<LiftCensusSystem>();
            LiftCensusSystem.StationArrays(m_Census, EntityManager, m_StationQuery, requireSubNet: false,
                                           out NativeArray<Entity> entities, out NativeArray<PrefabRef> prefabs);
            using (entities)
            using (prefabs)
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!defs.TryGetValue(prefabs[i].m_Prefab, out StationDef def))
                        continue;
                    LiftIconOwner owner = def.Role == StationRole.Base ? LiftIconOwner.BaseStation : LiftIconOwner.TopStation;
                    Entity station = entities[i];
                    if (status)
                    {
                        Strip(icb, station, owner, VanillaPowerIcon.Transformer, m_Icons.m_TransformerNotificationPrefab);
                        Strip(icb, station, owner, VanillaPowerIcon.NotEnoughProduction, m_Icons.m_NotEnoughProductionNotificationPrefab);
                        // The net and the building bottleneck icons may be one prefab: then a shown warning stays (NoPowerCue)
                        if (m_Icons.m_BottleneckNotificationPrefab != m_Icons.m_BuildingBottleneckNotificationPrefab ||
                            !m_CueState.TryGetValue(station, out LiftLineIconRule.PowerCueState cue) || cue.Last != VanillaPowerIcon.BuildingBottleneck)
                            Strip(icb, station, owner, VanillaPowerIcon.Bottleneck, m_Icons.m_BottleneckNotificationPrefab);
                    }
                    if (dispatch)
                    {
                        VanillaPowerIcon shown = owner == LiftIconOwner.BaseStation ? NoPowerCueOf(station) : VanillaPowerIcon.Other;
                        Strip(icb, station, owner, VanillaPowerIcon.NoElectricity, m_Icons.m_ElectricityNotificationPrefab, shown);
                        Strip(icb, station, owner, VanillaPowerIcon.BuildingBottleneck, m_Icons.m_BuildingBottleneckNotificationPrefab, shown);
                        // Added at every dispatch while it shows: the game removes its icon at the first good dispatch, but the lift stands until
                        // the flicker guard ends. An Add of an icon that is there changes nothing (IconCommandSystem.cs, FindIcon). The priority is
                        // the game's (SetWarning).
                        Entity prefab = shown == VanillaPowerIcon.NoElectricity ? m_Icons.m_ElectricityNotificationPrefab
                            : shown == VanillaPowerIcon.BuildingBottleneck ? m_Icons.m_BuildingBottleneckNotificationPrefab : Entity.Null;
                        if (prefab != Entity.Null)
                        {
                            icb.Add(station, prefab, IconPriority.Problem);
                            m_CueShown++;
                        }
                    }
                }
            }
        }

        /// <summary>The no-power warning this base station shows now (LiftLineIconRule.NoPowerCue). The supply is read only for a lift that reads
        /// NoPower.</summary>
        private VanillaPowerIcon NoPowerCueOf(Entity station)
        {
            m_CueState.TryGetValue(station, out LiftLineIconRule.PowerCueState state);
            var input = new LiftLineIconRule.PowerCueInput { Supply = StationSupply.Wire };
            if (m_Census != null && m_Census.TryGetRowOfStation(station, out LiftCensus.Row row) && row.State == LiftCensus.State.Complete)
            {
                input.Complete = true;
                input.Power = m_Census.ReadLiftPower(station);
                if (input.Power == LiftPower.NoPower)
                {
                    Entity top = LiftCensusSystem.Ent(row.Top);
                    input.Flags = m_Census.ReadLiftPowerFlags(station);
                    input.Destroyed = EntityManager.HasComponent<Destroyed>(station) || (EntityManager.Exists(top) && EntityManager.HasComponent<Destroyed>(top));
                    StationLvStubProbe.TrySupply(EntityManager, station, out input.Supply);
                    m_Charge ??= World.GetExistingSystemManaged<SkiLiftChargeSystem>();
                    input.Held = m_Charge == null || !m_Charge.TryGetLift(LiftCensusSystem.Ent(row.Id), top, out SkiLiftChargeSystem.LiftCharge charge) ||
                                 charge.Closed || !m_Charge.IsSeasonKnownStation(station) || PlayerClosed(station) || PlayerClosed(top);
                }
            }
            else
            {
                input.Supply = StationSupply.None;   // no whole lift: nothing to remember
            }
            VanillaPowerIcon shown = LiftLineIconRule.NoPowerCue(input, ref state, m_AtLoad);
            m_CueState[station] = state;
            return shown;
        }

        /// <summary>The player's Close lift at this station (SkiRiderSystem.IsPlayerClosed's read).</summary>
        private bool PlayerClosed(Entity station) =>
            EntityManager.Exists(station) && EntityManager.HasComponent<SkiLiftService>(station) && EntityManager.GetComponentData<SkiLiftService>(station).CloseRequested;

        private void Edges(IconCommandBuffer icb)
        {
            if (m_EdgeQuery.IsEmptyIgnoreFilter)
                return;
            m_CueLines = m_Catalog.LiftLinePrefabSet;
            m_CueMarker = m_Catalog.MarkerEntity;
            if (m_Census == null)
                m_Census = World.GetExistingSystemManaged<LiftCensusSystem>();
            bool scopeCurrent = ScopeEdges();
            bool walk = PerfScaleRules.PowerCueWalksCity(m_FirstEdgePass, scopeCurrent, m_MissSeen, m_StatusPasses);
            m_FirstEdgePass = false;
            List<Entity> targets = m_Scope;
            if (walk)
            {
                WalkEdges();
                targets = m_Walk;
                m_WalkPasses++;
                if (scopeCurrent)
                    Audit();
            }
            else
            {
                m_ScopePasses++;
            }
            for (int i = 0; i < targets.Count; i++)
            {
                if (Strip(icb, targets[i], LiftIconOwner.LiftEdge, VanillaPowerIcon.Bottleneck, m_Icons.m_BottleneckNotificationPrefab))
                    m_EdgeRemoves++;
            }
        }

        /// <summary>The census scope into m_Scope: the census lift edges and the census stations' marker stubs that the city walk would take
        /// (IsCueEdge). False (m_Scope empty) when the census build is not current: the caller walks the city.</summary>
        private bool ScopeEdges()
        {
            m_Scope.Clear();
            if (m_Census == null || !m_Census.CopyLiftEdges(m_ScopeLift) || !m_Census.CopyStations(m_ScopeStations))
                return false;
            m_PrefabRO.Update(this);
            m_EdgeRO.Update(this);
            m_PoweredRO.Update(this);
            m_TempRO.Update(this);
            m_SubNetRO.Update(this);
            PerfScaleRules.CueEdgeScope(m_ScopeLift, m_ScopeStations, m_SubNetsOf, m_IsCueEdge, m_SubScratch, m_Seen, m_Scope);
            return true;
        }

        /// <summary>The city walk's filter on one entity (ElectricityStatusSystem's edge query: Edge, ElectricityNodeConnection, PrefabRef,
        /// not Temp) plus ours (a lift line prefab or the marker).</summary>
        private bool IsCueEdge(Entity e)
        {
            if (e == Entity.Null || !EntityManager.Exists(e) || !m_EdgeRO.HasComponent(e) || !m_PoweredRO.HasComponent(e) || m_TempRO.HasComponent(e) ||
                !m_PrefabRO.TryGetComponent(e, out PrefabRef pr))
                return false;
            return m_CueLines.Contains(pr.m_Prefab) || (m_CueMarker != Entity.Null && pr.m_Prefab == m_CueMarker);
        }

        private int SubNetsOf(Entity station, List<Entity> into)
        {
            if (!EntityManager.Exists(station) || !m_SubNetRO.TryGetBuffer(station, out DynamicBuffer<Game.Net.SubNet> subs))
                return 0;
            for (int k = 0; k < subs.Length; k++)
                into.Add(subs[k].m_SubNet);
            return subs.Length;
        }

        /// <summary>The city walk into m_Walk: every powered net edge of the city with a lift line or marker prefab (the scope's fallback and audit).</summary>
        private void WalkEdges()
        {
            m_Walk.Clear();
            using (NativeArray<Entity> entities = m_EdgeQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> prefabs = m_EdgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity p = prefabs[i].m_Prefab;
                    if (!m_CueLines.Contains(p) && (m_CueMarker == Entity.Null || p != m_CueMarker))
                        continue;
                    m_Walk.Add(entities[i]);
                }
            }
        }

        /// <summary>A walk pass with a current scope: compare the two. A miss keeps the walk for the rest of the load. One line on the first
        /// audit of a load, one WARN on the first miss.</summary>
        private void Audit()
        {
            // An edge deleted this frame is still in the walk (its query has no Deleted filter) but not in a census built this frame
            // (Modification4B builds at once on a deleted section or station): not a miss (PerfScaleRules.CueAuditDifference).
            int diff = PerfScaleRules.CueAuditDifference(m_Scope, m_Walk, m_IsGone, m_AuditScope, m_AuditWalk, m_Seen);
            int scopeCount = m_AuditScope.Count, walkCount = m_AuditWalk.Count;
            m_Seen.Clear();
            m_AuditScope.Clear();
            m_AuditWalk.Clear();
            if (diff == 0 && m_AuditLogged)
                return;
            if (diff > 0 && !m_MissSeen)
            {
                m_MissSeen = true;
                Mod.Log.Warn($"LiftPowerCue [scope]: the census scope holds {scopeCount} lift edge(s), the city walk {walkCount}, differ " +
                             $"{diff} (status pass {m_StatusPasses}); the edge pass walks the city for the rest of this load");
            }
            else if (!m_AuditLogged)
            {
                Mod.Log.Info($"LiftPowerCue [scope]: census scope {scopeCount} lift edge(s) = city walk {walkCount} (status pass " +
                             $"{m_StatusPasses}); the walk repeats every {PerfScaleRules.PowerCueAuditEvery} status passes as an audit");
            }
            m_AuditLogged = true;
        }

        /// <summary>Gone or deleted this frame (an archetype test: no job wait).</summary>
        private bool IsGone(Entity e) => !EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e);

        private bool Strip(IconCommandBuffer icb, Entity owner, LiftIconOwner kind, VanillaPowerIcon icon, Entity prefab,
                           VanillaPowerIcon shown = VanillaPowerIcon.Other)
        {
            if (prefab == Entity.Null || !LiftLineIconRule.Strips(kind, icon, shown))
                return false;
            icb.Remove(owner, prefab);
            if (kind != LiftIconOwner.LiftEdge)
                m_StationRemoves++;
            return true;
        }

        /// <summary>DUMP (main thread).</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  lift power cues: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
              .Append("; no-power icons shown at the last dispatch ").Append(m_CueShown)
              .Append("; dispatch passes ").Append(m_DispatchPasses).Append(", status passes ").Append(m_StatusPasses)
              .Append(", station removes queued ").Append(m_StationRemoves).Append(", edge removes queued ").Append(m_EdgeRemoves)
              .Append("; edge passes from the census scope ").Append(m_ScopePasses).Append(", city walks ").Append(m_WalkPasses)
              .Append(m_MissSeen ? " (an audit found a miss: walking)" : string.Empty)
              .Append('\n');
        }
    }
}
