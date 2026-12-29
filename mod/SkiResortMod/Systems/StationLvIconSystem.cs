// Removes the vanilla "low voltage not connected" icon from a lift station that has a supply, a wire or a road (StationLvRule.Supply;
// the why, with decompile citations: that file's header). One without keeps one icon, not two stacked (StationLvRule.IconsKept).
// Vanilla re-adds the icon only when it re-evaluates the station; the next poll (every PollFrames sim frames) removes it again.
// Stations: LiftCensusSystem.StationArrays (O(stations); the icon query only while the census is not current).
// Logs: "created", one line per station when its supply first clears an icon this load or changes, "!!!" once on a throw (then off).
// Phase GameSimulation, not load-bearing (IconCommandSystem consumes at ModificationEnd, SystemOrder.cs:271).
// Engine notes: EngineNotes/StationLvIconSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Notifications;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class StationLvIconSystem : GameSystemBase
    {
        internal const int PollFrames = 64;

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private LiftCensusSystem m_Census;            // the station list; resolved lazily, never created
        private BufferLookup<IconElement> m_IconsRO;  // the IconElement filter of the census path (an archetype test)
        private IconCommandSystem m_IconCommandSystem;
        private EntityQuery m_IconQuery;
        private EntityQuery m_ElectricityConfigQuery;

        private bool m_Armed, m_Disabled;
        private ErrorLatch m_Error;
        private int m_Frame, m_Removed;
        private readonly Dictionary<Entity, StationSupply> m_Logged = new Dictionary<Entity, StationSupply>();
        private readonly Dictionary<Entity, string> m_LastState = new Dictionary<Entity, string>();
        private const string NoIconState = "no low voltage icon";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_IconCommandSystem = World.GetOrCreateSystemManaged<IconCommandSystem>();
            m_IconQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<IconElement>(), ComponentType.ReadOnly<Game.Net.SubNet>(),
                },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            // ConnectionWarningSystem's own config query (:2706).
            m_ElectricityConfigQuery = GetEntityQuery(ComponentType.ReadOnly<ElectricityParameterData>());
            m_IconsRO = GetBufferLookup<IconElement>(isReadOnly: true);
            Mod.Log.Info($"{nameof(StationLvIconSystem)} created (clears the vanilla LV-not-connected icon on a station with a wire or a road that carries electricity)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Frame = m_Removed = 0;
            m_Logged.Clear();
            m_LastState.Clear();
            if (m_Armed)
                Mod.Log.Info(SkiLog.ArmedLine("StationPower [lv icon]", $"StationPower [lv icon]: ARMED — polls every {PollFrames} frames; the first clear of a station is logged"));
            else
                SkiLogLine.NotArmed("StationPower [lv icon]", mode);
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(StationLvIconSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            if (++m_Frame % PollFrames != 0)
                return;
            try
            {
                Poll();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(StationLvIconSystem), " - LV icon clean-up disabled until the next game load (vanilla icons stay as " +
                                                          "the game writes them). Please report this stack", e);
            }
        }

        private void Poll()
        {
            if (!m_PrefabCatalog.IsResolved || m_IconQuery.IsEmptyIgnoreFilter || m_ElectricityConfigQuery.IsEmptyIgnoreFilter)
                return;
            Entity lvIcon = m_ElectricityConfigQuery.GetSingleton<ElectricityParameterData>().m_LowVoltageNotConnectedPrefab;
            if (lvIcon == Entity.Null)
                return;
            IconCommandBuffer icb = default;
            bool haveBuffer = false;
            if (m_Census == null)
                m_Census = World.GetExistingSystemManaged<LiftCensusSystem>();
            // the census stations with a SubNet (the icon query's own filter), else the icon query itself; IconElement checked below
            LiftCensusSystem.StationArrays(m_Census, EntityManager, m_IconQuery, requireSubNet: true,
                                           out NativeArray<Entity> entities, out NativeArray<PrefabRef> prefabs);
            m_IconsRO.Update(this);
            using (entities)
            using (prefabs)
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!m_PrefabCatalog.TryGetStation(prefabs[i].m_Prefab, out StationDef _))
                        continue;
                    Entity station = entities[i];
                    if (!m_IconsRO.HasBuffer(station))
                        continue;   // no icon ever (the icon query's IconElement filter)
                    DynamicBuffer<IconElement> icons = EntityManager.GetBuffer<IconElement>(station, isReadOnly: true);
                    int lvIcons = 0;
                    for (int k = 0; k < icons.Length; k++)
                    {
                        if (EntityManager.TryGetComponent(icons[k].m_Icon, out PrefabRef ip) && ip.m_Prefab == lvIcon &&
                            !EntityManager.HasComponent<Deleted>(icons[k].m_Icon))
                            lvIcons++;
                    }
                    if (lvIcons == 0)   // nothing to remove (IconsKept(0) is 0): the supply is not read, that can wait for the game's jobs
                    {
                        m_LastState[station] = NoIconState;
                        continue;
                    }
                    StationLvStubProbe.TrySupply(EntityManager, station, out _, out StationSupply supply, out LvStubWire wire, out int atNode, out int mid);
                    m_LastState[station] = $"{StationLvRule.Describe(supply)}; {StationLvRule.Describe(wire)} (at node {atNode}, mid-stub {mid}), vanilla LV icon(s) {lvIcons}";
                    // a station with no supply keeps one icon (StationLvRule.IconsKept); one with a supply none
                    int kept = StationLvRule.IconsKept(lvIcons, supply);
                    if (lvIcons <= kept)
                        continue;
                    if (!haveBuffer)
                    {
                        icb = m_IconCommandSystem.CreateCommandBuffer();
                        haveBuffer = true;
                    }
                    // Copy the targets first: the buffer handle must not be held across other EntityManager reads.
                    var targets = new List<Entity>(lvIcons);
                    icons = EntityManager.GetBuffer<IconElement>(station, isReadOnly: true);
                    for (int k = 0; k < icons.Length; k++)
                    {
                        Entity icon = icons[k].m_Icon;
                        if (EntityManager.TryGetComponent(icon, out PrefabRef ip) && ip.m_Prefab == lvIcon && !EntityManager.HasComponent<Deleted>(icon))
                            targets.Add(EntityManager.TryGetComponent(icon, out Target t) ? t.m_Target : Entity.Null);
                    }
                    // the kept icon is the first; an extra with the kept icon's own target is left (a Remove matches prefab + target and
                    // would take the kept one too)
                    int dropped = 0;
                    for (int k = kept; k < targets.Count; k++)
                    {
                        if (kept > 0 && targets[k] == targets[0])
                            continue;
                        icb.Remove(station, lvIcon, targets[k]);
                        dropped++;
                    }
                    m_Removed += dropped;
                    if (dropped > 0 && (!m_Logged.TryGetValue(station, out StationSupply logged) || logged != supply))
                    {
                        m_Logged[station] = supply;
                        Mod.Log.Info(kept == 0
                            ? $"StationPower [lv icon] {PrefabName(prefabs[i].m_Prefab)} {SkiLog.Ent(station)}: removed {dropped} vanilla " +
                              $"'low voltage not connected' icon(s) — {StationLvRule.Describe(supply)}; {StationLvRule.Describe(wire)} (at node {atNode}, mid-stub {mid})"
                            : $"StationPower [lv icon] {PrefabName(prefabs[i].m_Prefab)} {SkiLog.Ent(station)}: no supply, kept 1 vanilla " +
                              $"'low voltage not connected' icon and removed {dropped} more (one per station, not one per LV target)");
                    }
                }
            }
        }

        /// <summary>DUMP: per station seen with icons this load, its last supply and wire. Also the removal count.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  station LV icon: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
              .Append(", vanilla LV icons removed ").Append(m_Removed).Append(';');
            if (m_LastState.Count == 0)
                sb.Append(" no station carried an icon at a poll");
            foreach (KeyValuePair<Entity, string> kv in m_LastState)
                sb.Append(' ').Append(SkiLog.Ent(kv.Key)).Append(": ").Append(kv.Value).Append(';');
            sb.Append('\n');
        }

        private string PrefabName(Entity prefab)
        {
            PrefabSystem ps = World.GetExistingSystemManaged<PrefabSystem>();
            return ps != null && ps.TryGetPrefab(prefab, out PrefabBase p) ? p.name : "station";
        }

    }
}
