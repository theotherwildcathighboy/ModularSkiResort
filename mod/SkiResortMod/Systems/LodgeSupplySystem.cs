// The road-optional lodges' city utilities (A-frame, Chalet, Grand: LodgeSupplyRule). Every frame, Game mode only, the system handles each
// lodge of the attractiveness system's watch list. At a road: vanilla's consumers plus mail and crime. Off-road with a cat track chain (the
// cached answer, SkiResortAttractivenessSystem.IsSupplied): the road-only consumers off (water, garbage, mail, crime; power too unless the
// prefab has OptionalElectricity), with their icons and efficiency factors cleaned. Off-road with no chain: vanilla's consumers, and our one "not connected" icon in place of theirs (Icons below).
// A missing consumer comes back through vanilla's own path: an Updated tag that Game.Buildings.InitializeSystem reads in
// Modification2. InitializeSystem.cs:178-208 re-adds power, water and garbage when the
// prefab's archetype has them. It re-adds mail and crime only with RequireRoad (:143-153), which LodgeRoadSystem clears, so the road branch adds those
// two itself.
// Phase Modification1 is load-bearing (see Mod.cs). The component check runs every frame because vanilla re-adds a consumer on any Updated
// of the lodge (a Move It drag). The supply answer is cached and walked only when its inputs change.
// Skips Temp, Deleted, Destroyed and Abandoned lodges (InitializeSystem.cs:132-135, :173: vanilla owns those).
// Logs: "created", ARMED once per load, one "LodgeSupply [switch]" per mode change, "!!!" once on a throw. DUMP: per lodge.
// Engine notes: EngineNotes/LodgeSupplySystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Companies;
using Game.Common;
using Game.Notifications;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class LodgeSupplySystem : GameSystemBase
    {
        // Their writers run only for entities with the consumer, so a removal leaves the last value behind unless it is reset here.
        private static readonly EfficiencyFactor[] kOffGridFactors =
        {
            EfficiencyFactor.ElectricitySupply,
            EfficiencyFactor.ElectricityFee,
            EfficiencyFactor.WaterSupply,
            EfficiencyFactor.DirtyWater,
            EfficiencyFactor.SewageHandling,
            EfficiencyFactor.WaterFee,
            EfficiencyFactor.Garbage,
            EfficiencyFactor.Mail,
        };

        /// <summary>One watched lodge: the mode last applied, updates since the last Updated tag (-1 = none in this streak), and the counts
        /// the DUMP shows.</summary>
        private struct Watched
        {
            public bool Known;
            public LodgeSupplyMode Mode;
            public int SinceTag;
            public int Tags;
            public int ReAdds;   // consumers vanilla re-added while off-grid (an Updated of the lodge), removed again without a log line
        }

        private SkiResortAttractivenessSystem m_Attractiveness;
        private IconCommandSystem m_IconCommands;
        private EntityQuery m_ElectricityParamQuery;
        private EntityQuery m_WaterParamQuery;
        private EntityQuery m_GarbageParamQuery;
        private EntityQuery m_WorkParamQuery;
        private EntityQuery m_TrafficParamQuery;

        // The "not connected" icon.
        private PrefabSystem m_PrefabSystem;
        private SimulationSystem m_Simulation;
        private Entity m_IconPrefab;               // Entity.Null when not registered: vanilla's icons then stay
        private bool m_RegisterFailed;
        private uint m_IconFrame;                  // the sim frame of the last look
        private int m_IconPoll, m_IconsShown, m_IconsCleared, m_IconsRestored;

        private bool m_Armed, m_Disabled;
        private ErrorLatch m_Error;
        private int m_Revision = -1, m_Switches;

        private readonly List<Entity> m_Watch = new List<Entity>(4);
        private readonly Dictionary<Entity, Watched> m_State = new Dictionary<Entity, Watched>();
        private readonly List<Entity> m_Gone = new List<Entity>(2);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_IconCommands = World.GetOrCreateSystemManaged<IconCommandSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_ElectricityParamQuery = GetEntityQuery(ComponentType.ReadOnly<ElectricityParameterData>());
            m_WaterParamQuery = GetEntityQuery(ComponentType.ReadOnly<WaterPipeParameterData>());
            m_GarbageParamQuery = GetEntityQuery(ComponentType.ReadOnly<GarbageParameterData>());
            m_WorkParamQuery = GetEntityQuery(ComponentType.ReadOnly<WorkProviderParameterData>());
            m_TrafficParamQuery = GetEntityQuery(ComponentType.ReadOnly<TrafficConfigurationData>());
            Mod.Log.Info($"{nameof(LodgeSupplySystem)} created (road-optional lodges: off-road on a cat track chain, city utilities off)");
        }

        /// <summary>Before the save's prefab list is resolved, so a saved icon finds its prefab (LiftLineIconSystem does the same).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (m_RegisterFailed || LiftLineIconAsset.Find(m_PrefabSystem, LiftLineIconAsset.LodgeNotConnected) != Entity.Null)
                return;
            string report;
            try
            {
                Entity reference = m_ElectricityParamQuery.IsEmptyIgnoreFilter
                    ? Entity.Null
                    : m_ElectricityParamQuery.GetSingleton<ElectricityParameterData>().m_ElectricityNotificationPrefab;
                m_RegisterFailed = !LiftLineIconAsset.Register(m_PrefabSystem, EntityManager, reference, LiftLineIconAsset.LodgeNotConnected, out report);
            }
            catch (Exception e)
            {
                m_RegisterFailed = true;
                report = "registration threw: " + e;
            }
            if (m_RegisterFailed)
                Mod.Log.Error($"!!! LodgeSupply [icon]: {report} — a lodge that is not connected keeps the game's utility icons this session");
            else
                Mod.Log.Info($"LodgeSupply [icon]: {report}");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_IconPrefab = LiftLineIconAsset.Find(m_PrefabSystem, LiftLineIconAsset.LodgeNotConnected);
            m_IconFrame = m_Simulation.frameIndex;
            m_IconPoll = m_IconsShown = m_IconsCleared = m_IconsRestored = 0;
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Revision = -1;   // ids remap at a load: the watch list is rebuilt from the attractiveness system's (limit 8)
            m_Switches = 0;
            m_Watch.Clear();
            m_State.Clear();
            if (m_Armed)
                SkiLog.Armed("LodgeSupply", "LodgeSupply: ARMED — A-frame, chalet and grand lodge: at a road, the city's utilities (plus mail and crime); " +
                             $"off-road with a cat track within {LiftServedRule.LinkMeters:0} m of the lot or in the lodge's base area, whose chain reaches a road lodge or a bus depot the same way, " +
                             "power, water, garbage, mail and crime off (no warnings, no fee); with neither, " +
                             (m_IconPrefab != Entity.Null ? "the \"not connected\" icon in place of the game's" : "the game's warnings") + ". A lost chain " +
                             $"holds for {LodgeSupplyRule.HoldFrames} sim frames (one game hour)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LodgeSupplySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(LodgeSupplySystem), " - lodge utilities frozen in their last shape until the next game load. Please " +
                                                        "report this stack", e);
            }
        }

        private void Tick()
        {
            int revision = m_Attractiveness.SupplyWatchRevision;
            if (revision != m_Revision)
            {
                m_Revision = revision;
                m_Attractiveness.CopySupplyWatch(m_Watch);
                m_Gone.Clear();
                foreach (KeyValuePair<Entity, Watched> pair in m_State)
                {
                    if (!m_Watch.Contains(pair.Key))
                        m_Gone.Add(pair.Key);
                }
                for (int i = 0; i < m_Gone.Count; i++)
                    m_State.Remove(m_Gone[i]);
            }
            if (m_Watch.Count == 0)
                return;
            uint simFrame = m_Simulation.frameIndex;
            bool iconLook = ++m_IconPoll % LodgeSupplyRule.IconPollUpdates == 0 || LodgeSupplyRule.DispatchRan(m_IconFrame, simFrame);
            m_IconFrame = simFrame;
            for (int i = 0; i < m_Watch.Count; i++)
            {
                Entity lodge = m_Watch[i];
                if (!EntityManager.Exists(lodge) || EntityManager.HasComponent<Temp>(lodge) || EntityManager.HasComponent<Deleted>(lodge) ||
                    EntityManager.HasComponent<Destroyed>(lodge) || EntityManager.HasComponent<Abandoned>(lodge) ||
                    !EntityManager.TryGetComponent(lodge, out Building data))
                    continue;
                bool road = data.m_RoadEdge != Entity.Null;
                LodgeSupplyMode mode = LodgeSupplyRule.ModeOf(road, m_Attractiveness.IsSupplied(lodge));
                m_State.TryGetValue(lodge, out Watched w);
                bool changed = !w.Known || w.Mode != mode;
                if (changed)
                    w.SinceTag = -1;
                string did;
                if (mode == LodgeSupplyMode.OffGrid)
                {
                    // Off by LodgeSupplyRule.OffGridKeepsElectricity: all five consumers go. On, a prefab with the game's OptionalElectricity
                    // keeps its power consumer, and one Updated tag brings it back to a lodge that lost it.
                    bool keepsPower = LodgeSupplyRule.KeepsElectricity(PrefabHasOptionalElectricity(lodge));
                    did = RemoveConsumers(lodge, keepsPower);
                    if (did != null && !changed)
                        w.ReAdds++;
                    if (keepsPower)
                    {
                        bool noPower = !EntityManager.HasComponent<ElectricityConsumer>(lodge);
                        if (!noPower)
                            w.SinceTag = -1;
                        else if (w.SinceTag >= 0)
                            w.SinceTag++;
                        if (LodgeSupplyRule.ShouldTagUpdated(mode, noPower, false, w.SinceTag, true) && !EntityManager.HasComponent<Updated>(lodge))
                        {
                            EntityManager.AddComponent<Updated>(lodge);
                            w.SinceTag = 0;
                            w.Tags++;
                            did = (did == null ? string.Empty : did + ", ") + "Updated tag (the game re-adds the optional power consumer)";
                        }
                    }
                }
                else
                {
                    did = null;
                    bool missing = !EntityManager.HasComponent<ElectricityConsumer>(lodge) || !EntityManager.HasComponent<WaterConsumer>(lodge) ||
                                   !EntityManager.HasComponent<GarbageProducer>(lodge);
                    if (!missing)
                        w.SinceTag = -1;
                    else if (w.SinceTag >= 0)
                        w.SinceTag++;
                    if (LodgeSupplyRule.ShouldTagUpdated(mode, missing, false, w.SinceTag) && !EntityManager.HasComponent<Updated>(lodge))
                    {
                        EntityManager.AddComponent<Updated>(lodge);
                        w.SinceTag = 0;
                        w.Tags++;
                        did = "Updated tag (the game re-adds power, water and garbage)";
                    }
                    if (LodgeSupplyRule.AddsMailAndCrime(mode))
                    {
                        bool mail = !EntityManager.HasComponent<MailProducer>(lodge);
                        bool crime = !EntityManager.HasComponent<CrimeProducer>(lodge);
                        if (mail)
                            EntityManager.AddComponent<MailProducer>(lodge);
                        if (crime)
                            EntityManager.AddComponent<CrimeProducer>(lodge);
                        if (mail || crime)
                            did = (did == null ? string.Empty : did + ", ") + (mail && crime ? "mail and crime added" : mail ? "mail added" : "crime added");
                    }
                }
                if (m_IconPrefab != Entity.Null && (changed || (iconLook && LodgeSupplyRule.ReplacesUtilityIcons(mode))))
                {
                    string icons = Icons(lodge, mode);
                    if (icons != null)
                        did = did == null ? icons : did + ", " + icons;
                }
                if (changed)
                {
                    m_Switches++;
                    Mod.Log.Info($"LodgeSupply [switch] {NameOf(lodge)} {SkiLog.Ent(lodge)}: {(w.Known ? Word(w.Mode) : "first seen")} -> {Word(mode)}" +
                                 $" ({did ?? "nothing to change"}; {m_Attractiveness.SupplyDumpOf(lodge)})");
                }
                w.Known = true;
                w.Mode = mode;
                m_State[lodge] = w;
            }
        }

        /// <summary>The lodge's prefab carries the game's OptionalElectricity (BuildingFlags.OptionalElectricity, set from the prefab component
        /// by BuildingInitializeSystem.cs:866-868). Read from the prefab entity, so a prefab set without it keeps the 1.0.x shape.</summary>
        private bool PrefabHasOptionalElectricity(Entity lodge)
        {
            return EntityManager.TryGetComponent(lodge, out PrefabRef pr) &&
                   EntityManager.TryGetComponent(pr.m_Prefab, out BuildingData data) &&
                   (data.m_Flags & Game.Prefabs.BuildingFlags.OptionalElectricity) != 0;
        }

        /// <summary>Off-grid: removes whichever of the consumers is present (the power one stays when <paramref name="keepsPower"/>), then the
        /// seven icons and the factors (their writers skip a building without the consumer). Null when nothing was present.</summary>
        private string RemoveConsumers(Entity lodge, bool keepsPower)
        {
            int removed = 0;
            if (!keepsPower)
                removed += Remove<ElectricityConsumer>(lodge);
            removed += Remove<WaterConsumer>(lodge);
            removed += Remove<GarbageProducer>(lodge);
            removed += Remove<MailProducer>(lodge);
            removed += Remove<CrimeProducer>(lodge);
            if (removed == 0)
                return null;
            ClearIcons(lodge);
            if (EntityManager.TryGetBuffer(lodge, isReadOnly: false, out DynamicBuffer<Efficiency> factors))
            {
                for (int i = 0; i < kOffGridFactors.Length; i++)
                {
                    // The kept power consumer still writes its two factors every update.
                    if (keepsPower && (kOffGridFactors[i] == EfficiencyFactor.ElectricitySupply || kOffGridFactors[i] == EfficiencyFactor.ElectricityFee))
                        continue;
                    BuildingUtils.SetEfficiencyFactor(factors, kOffGridFactors[i], 1f);
                }
            }
            return removed.ToString(CultureInfo.InvariantCulture) + " consumer(s) removed, icons and factors cleaned";
        }

        private int Remove<T>(Entity lodge) where T : unmanaged, IComponentData
        {
            if (!EntityManager.HasComponent<T>(lodge))
                return 0;
            EntityManager.RemoveComponent<T>(lodge);
            return 1;
        }

        /// <summary>The icons vanilla raised for the removed consumers and the road connection (the prototype's order). IconCommandSystem
        /// applies the queued removes at ModificationEnd (SystemOrder.cs:271), later in this frame.</summary>
        private void ClearIcons(Entity lodge)
        {
            IconCommandBuffer icons = m_IconCommands.CreateCommandBuffer();
            if (!m_ElectricityParamQuery.IsEmptyIgnoreFilter)
            {
                ElectricityParameterData electricity = m_ElectricityParamQuery.GetSingleton<ElectricityParameterData>();
                icons.Remove(lodge, electricity.m_ElectricityNotificationPrefab);
                icons.Remove(lodge, electricity.m_BuildingBottleneckNotificationPrefab);
            }
            if (!m_WaterParamQuery.IsEmptyIgnoreFilter)
            {
                WaterPipeParameterData water = m_WaterParamQuery.GetSingleton<WaterPipeParameterData>();
                icons.Remove(lodge, water.m_WaterNotification);
                icons.Remove(lodge, water.m_DirtyWaterNotification);
                icons.Remove(lodge, water.m_SewageNotification);
            }
            if (!m_GarbageParamQuery.IsEmptyIgnoreFilter)
                icons.Remove(lodge, m_GarbageParamQuery.GetSingleton<GarbageParameterData>().m_GarbageNotificationPrefab);
            if (!m_TrafficParamQuery.IsEmptyIgnoreFilter)
                icons.Remove(lodge, m_TrafficParamQuery.GetSingleton<TrafficConfigurationData>().m_RoadConnectionNotification);
        }

        /// <summary>Not connected: our icon on, the game's utility icons off. Any other mode: our icon off, and at a road the game's icons
        /// whose warning still stands on again (LodgeSupplyRule.IconsToRestore). Our icon on the lodge is the record that the game's were
        /// taken, and the save holds it. The game queues its icons in GameSimulation, which runs in LateUpdate (SystemOrder.cs:74), and
        /// IconCommandSystem plays them back at the next ModificationEnd. This runs in Modification1 between the two, so its buffer comes later
        /// and its command wins (IconCommandSystem.cs:106-160). Returns the log words for a change, else null.</summary>
        private string Icons(Entity lodge, LodgeSupplyMode mode)
        {
            bool ours = HasOurIcon(lodge);
            if (LodgeSupplyRule.ReplacesUtilityIcons(mode))
            {
                ClearIcons(lodge);
                ClearWorkerIcons(lodge);
                if (ours)
                    return null;
                m_IconCommands.CreateCommandBuffer().Add(lodge, m_IconPrefab, IconPriority.Warning);
                m_IconsShown++;
                return "\"not connected\" icon on";
            }
            if (!ours)
                return null;
            IconCommandBuffer icons = m_IconCommands.CreateCommandBuffer();
            icons.Remove(lodge, m_IconPrefab);
            m_IconsCleared++;
            LodgeUtilityIcons back = Restore(lodge, mode, icons);
            return "\"not connected\" icon off" + (back != LodgeUtilityIcons.None ? $", the game's icons back: {back}" : string.Empty);
        }

        /// <summary>The two missing-worker icons. WorkProvider keeps its own record of them (UpdateNotification), so Restore can read it.</summary>
        private void ClearWorkerIcons(Entity lodge)
        {
            if (m_WorkParamQuery.IsEmptyIgnoreFilter)
                return;
            WorkProviderParameterData work = m_WorkParamQuery.GetSingleton<WorkProviderParameterData>();
            IconCommandBuffer icons = m_IconCommands.CreateCommandBuffer();
            icons.Remove(lodge, work.m_UneducatedNotificationPrefab);
            icons.Remove(lodge, work.m_EducatedNotificationPrefab);
        }

        private bool HasOurIcon(Entity lodge)
        {
            if (!EntityManager.TryGetBuffer(lodge, isReadOnly: true, out DynamicBuffer<IconElement> icons))
                return false;
            for (int i = 0; i < icons.Length; i++)
            {
                Entity icon = icons[i].m_Icon;
                if (!EntityManager.HasComponent<Deleted>(icon) && EntityManager.TryGetComponent(icon, out PrefabRef pr) && pr.m_Prefab == m_IconPrefab)
                    return true;
            }
            return false;
        }

        private LodgeUtilityIcons Restore(Entity lodge, LodgeSupplyMode mode, IconCommandBuffer icons)
        {
            if (m_ElectricityParamQuery.IsEmptyIgnoreFilter || m_WaterParamQuery.IsEmptyIgnoreFilter || m_GarbageParamQuery.IsEmptyIgnoreFilter ||
                m_WorkParamQuery.IsEmptyIgnoreFilter)
                return LodgeUtilityIcons.None;
            var state = new LodgeUtilityState();
            if (EntityManager.TryGetComponent(lodge, out ElectricityConsumer power))
            {
                state.NoElectricity = (power.m_Flags & ElectricityConsumerFlags.NoElectricityWarning) != 0;
                state.BuildingBottleneck = (power.m_Flags & ElectricityConsumerFlags.BottleneckWarning) != 0;
            }
            if (EntityManager.TryGetComponent(lodge, out WaterConsumer water))
            {
                state.FreshCooldown = water.m_FreshCooldownCounter;
                state.SewageCooldown = water.m_SewageCooldownCounter;
                state.Pollution = water.m_Pollution;
            }
            if (EntityManager.TryGetComponent(lodge, out GarbageProducer garbage))
                state.GarbagePiledUp = (garbage.m_Flags & GarbageProducerFlags.GarbagePilingUpWarning) != 0;
            if (EntityManager.TryGetComponent(lodge, out WorkProvider work))
            {
                state.Workers = work.m_UneducatedNotificationEntity != Entity.Null;
                state.EducatedWorkers = work.m_EducatedNotificationEntity != Entity.Null;
            }
            WorkProviderParameterData workIcons = m_WorkParamQuery.GetSingleton<WorkProviderParameterData>();
            ElectricityParameterData electricityIcons = m_ElectricityParamQuery.GetSingleton<ElectricityParameterData>();
            WaterPipeParameterData waterIcons = m_WaterParamQuery.GetSingleton<WaterPipeParameterData>();
            LodgeUtilityIcons back = LodgeSupplyRule.IconsToRestore(mode, true, state, DispatchWaterSystem.kAlertCooldown, waterIcons.m_MaxToleratedPollution);
            void Raise(LodgeUtilityIcons icon, Entity prefab)
            {
                if ((back & icon) == 0)
                    return;
                icons.Add(lodge, prefab, IconPriority.Problem);   // the priority the game's own writers use
                m_IconsRestored++;
            }
            Raise(LodgeUtilityIcons.NoElectricity, electricityIcons.m_ElectricityNotificationPrefab);
            Raise(LodgeUtilityIcons.BuildingBottleneck, electricityIcons.m_BuildingBottleneckNotificationPrefab);
            Raise(LodgeUtilityIcons.Water, waterIcons.m_WaterNotification);
            Raise(LodgeUtilityIcons.Sewage, waterIcons.m_SewageNotification);
            Raise(LodgeUtilityIcons.DirtyWater, waterIcons.m_DirtyWaterNotification);
            Raise(LodgeUtilityIcons.Garbage, m_GarbageParamQuery.GetSingleton<GarbageParameterData>().m_GarbageNotificationPrefab);
            Raise(LodgeUtilityIcons.Workers, workIcons.m_UneducatedNotificationPrefab);
            Raise(LodgeUtilityIcons.EducatedWorkers, workIcons.m_EducatedNotificationPrefab);
            return back;
        }

        private static string Word(LodgeSupplyMode mode)
        {
            switch (mode)
            {
                case LodgeSupplyMode.Road: return "road";
                case LodgeSupplyMode.OffGrid: return "off-grid (cat track chain)";
                default: return "off-road, no chain (not connected)";
            }
        }

        private string NameOf(Entity lodge)
        {
            return EntityManager.TryGetComponent(lodge, out PrefabRef pr) &&
                   World.GetExistingSystemManaged<SkiPrefabCatalogSystem>()?.LodgeDefs.TryGetValue(pr.m_Prefab, out LodgeDef def) == true
                ? def.Id
                : "lodge";
        }

        /// <summary>DUMP: per watched lodge the mode, the five consumers, the supply answer and the counts.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  lodge supply: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled).Append(", switches ").Append(m_Switches)
              .Append(", chain walks ").Append(m_Attractiveness.SupplyWalks)
              .Append(", icon ").Append(m_IconPrefab != Entity.Null ? "ready" : "missing").Append(" (shown ").Append(m_IconsShown).Append(", cleared ")
              .Append(m_IconsCleared).Append(", the game's icons put back ").Append(m_IconsRestored).Append(");");
            if (m_Watch.Count == 0)
                sb.Append(" no road-optional lodge");
            for (int i = 0; i < m_Watch.Count; i++)
            {
                Entity lodge = m_Watch[i];
                if (!EntityManager.Exists(lodge))
                    continue;
                m_State.TryGetValue(lodge, out Watched w);
                sb.Append(' ').Append(NameOf(lodge)).Append(' ').Append(SkiLog.Ent(lodge)).Append(": ").Append(w.Known ? Word(w.Mode) : "not seen")
                  .Append(", consumers ")
                  .Append(EntityManager.HasComponent<ElectricityConsumer>(lodge) ? "E" : "-")
                  .Append(EntityManager.HasComponent<WaterConsumer>(lodge) ? "W" : "-")
                  .Append(EntityManager.HasComponent<GarbageProducer>(lodge) ? "G" : "-")
                  .Append(EntityManager.HasComponent<MailProducer>(lodge) ? "M" : "-")
                  .Append(EntityManager.HasComponent<CrimeProducer>(lodge) ? "C" : "-")
                  .Append(", ").Append(m_Attractiveness.SupplyDumpOf(lodge))
                  .Append(", tags ").Append(w.Tags).Append(", re-adds ").Append(w.ReAdds).Append(';');
            }
            sb.Append('\n');
        }

    }
}
