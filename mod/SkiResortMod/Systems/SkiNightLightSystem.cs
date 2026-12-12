// The floods follow SkiDarkSignalSystem.FloodsOn (the lift hours, DarkSignalRules.FloodSession); a flip of either value re-stamps.
// Makes Night-gated lights on our run props follow the day/night cycle: SkiDarkSignalSystem.LightsOn (real dusk and dawn; the
// game's fixed 18:00-06:00 Night flag where the signal falls back).
// Why: nothing in the engine re-evaluates EffectConditionFlags.Night on a static prop. A light loaded at night therefore stays ON next day
// until a tool hover. This system stamps the re-evaluation tags at each flip (our StreetLightSystem). SkiDarkSignalSystem moves the
// effects' conditions; this system makes the props re-read them. A flip is seen up to 2048 sim frames late (about 11 game minutes).
// Registration is load-bearing: UpdateAfter<EffectFlagSystem>(GameSimulation). GetUpdateInterval must equal EffectFlagSystem's
// 2048 (UpdateSystem inherits an anchor's runtime offset only for EQUAL intervals, UpdateSystem.cs:406/:431).
// Scope: the props the placer tagged with SkiRunPropMember, and (r124) the floodlights a building owns as sub-objects (the lift stations'
// SkiPisteFloodlightLow rows): they share the masts' effect and gate, but nothing stamped them, so a station's load floods kept the state
// they loaded with (dark at 19:04 while the lift ran). The stations come from LiftCensusSystem.StationArrays (its last build; a building
// query when it is not current), a building's prefab is checked once for floodlight rows (cached per prefab). A city with no resort
// returns before the system reads any query result.
// A mast's aim is set once, at placement (RunPropPlacerRules, MastAimRules): nothing rewrites a free-standing prop's rotation.
// Engine notes: EngineNotes/SkiNightLightSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Effects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiNightLightSystem : GameSystemBase
    {
        private static class Tuning
        {
            /// <summary>Passes to keep re-stamping after a day/night flip: 8 x 2048 = 16384 sim frames, covering EffectFlagSystem's
            /// 15000-tick stagger should a patch revive it.</summary>
            public const int SettlePasses = 8;
        }

        // Must equal EffectFlagSystem.GetUpdateInterval (2048) or the anchored offset is not inherited
        private const int FlagInterval = 2048;

        private EffectFlagSystem m_EffectFlagSystem;
        private SkiDarkSignalSystem m_Dark;
        private EntityQuery m_MemberQuery;
        private EntityQuery m_HostQuery;
        private PrefabSystem m_PrefabSystem;
        private LiftCensusSystem m_Census;
        private readonly Dictionary<Entity, bool> m_IsFlood = new Dictionary<Entity, bool>(), m_HostsFlood = new Dictionary<Entity, bool>();

        private bool m_Armed;
        private bool m_Disabled;
        private bool m_ErrorLogged;
        private bool m_HaveFlag;
        private bool m_LastNight, m_LastFloods;
        private int m_SettleRemaining;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_EffectFlagSystem = World.GetOrCreateSystemManaged<EffectFlagSystem>();
            m_Dark = World.GetOrCreateSystemManaged<SkiDarkSignalSystem>();

            m_MemberQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunPropMember>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });

            m_HostQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Game.Objects.SubObject>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();

            Mod.Log.Info($"{nameof(SkiNightLightSystem)} created");
        }

        /// <summary>Must match EffectFlagSystem's 2048 (see engine notes).</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return FlagInterval;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Armed = false;
            m_Disabled = false;
            m_ErrorLogged = false;
            m_HaveFlag = false;
            m_SettleRemaining = 0;
            m_IsFlood.Clear();
            m_HostsFlood.Clear();

            if (mode != GameMode.Game)
                return;

            try
            {
                // One line per load for the three run-visual features
                SkiLog.Armed("RunVisuals", $"RunVisuals: ARMED - (T22) masts are placed facing into the run with up to " +
                             $"{MastAimRules.BiasMaxDeg:0} deg downhill lean (lamp pitch stays the prefab's 25 deg); (T30) glade " +
                             $"tool outlines {HexOf(RunOutlineRules.GladeOutlineColour)} {RunOutlineRules.GladeLineWidthM:0.0#} m, " +
                             $"dashed {RunOutlineRules.GladeDashM:0}/{RunOutlineRules.GladeGapM:0} m on bound runs, solid when " +
                             $"hovered; (T36) run corner dots opaque white with a dark rim at Options 'run outline size' (0 = the " +
                             "game's own dots)");
                m_Armed = true;
                SkiLog.Armed("NightLight", "NightLight: ARMED — stamping EffectsUpdated on placed run props and the stations' floodlights " +
                             "at every dusk and dawn of the dark signal (+ settle x" +
                             $"{Tuning.SettlePasses}), anchored after EffectFlagSystem @ " +
                             $"{FlagInterval} frames; nothing else re-evaluates Night-gated " +
                             "lights on static props (light-refresh-mechanism.md)");
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiNightLightSystem)} EXCEPTION during load " +
                                  "setup — night-light refresh disabled until the next game " +
                                  $"load. Please report this stack:\n{e}");
                }
            }
        }

        protected override void OnUpdate()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;
                // No sign, run or lift of ours (ResortPresence): nothing to stamp. m_HaveFlag stays false, so the first pass after the resort
                // appears is the hygiene pass. (A resort with stations but no run prop still stamps the station floods.)
                if (!ResortPresence.Present)
                    return;

                // The dark signal once known; until then the game's Night flag (the effects still carry their own conditions)
                bool night = m_Dark.Known ? m_Dark.LightsOn : m_EffectFlagSystem.GetData().m_IsNightTime;
                // The floods have their own gate (the lift hours): a flip of it re-stamps too
                bool floods = m_Dark.Known ? m_Dark.FloodsOn : night;

                bool floodFlip = m_HaveFlag && floods != m_LastFloods;
                bool flip = m_HaveFlag && night != m_LastNight || floodFlip;
                bool firstPass = !m_HaveFlag;
                m_HaveFlag = true;
                m_LastNight = night;
                m_LastFloods = floods;

                if (flip)
                    m_SettleRemaining = Tuning.SettlePasses;

                // First pass after load stamps once as hygiene: the fly-by hazard means a save can carry a wrongly-enabled light.
                if (!flip && !firstPass && m_SettleRemaining <= 0)
                    return;
                if (m_SettleRemaining > 0)
                    m_SettleRemaining--;

                int stamped = StampRunProps();
                int stations = StampStationFloods(out int hosts);
                if (flip || firstPass)
                {
                    Mod.Log.Info($"NightLight: {(night ? "-> NIGHT" : "-> DAY")}, floods {(floods ? "on" : "off")}" +
                                 (firstPass ? " (initial hygiene pass)" : "") +
                                 $" — EffectsUpdated stamped on {stamped} run prop(s) and {stations} station floodlight(s) of {hosts} building(s)" +
                                 (stamped + stations == 0 ? " (none present — nothing to refresh)" : ""));
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiNightLightSystem)} EXCEPTION — night-light " +
                                  "refresh disabled until the next game load. Please report " +
                                  $"this stack:\n{e}");
                }
            }
        }

        private int StampRunProps()
        {
            using (var toStamp = m_MemberQuery.ToEntityArray(Allocator.Temp))
            {
                if (toStamp.Length > 0)
                    EntityManager.AddComponent<EffectsUpdated>(toStamp);   // one structural change, not one per prop
                return toStamp.Length;
            }
        }

        /// <summary>Stamps the floodlights the lift stations own as sub-objects. Returns the floodlights stamped; <paramref name="hosts"/> =
        /// the buildings that own one.</summary>
        private int StampStationFloods(out int hosts)
        {
            hosts = 0;
            LiftCensusSystem.StationArrays(m_Census, EntityManager, m_HostQuery, requireSubNet: false,
                                           out NativeArray<Entity> entities, out NativeArray<PrefabRef> prefabs);
            var floods = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!HostsFlood(prefabs[i].m_Prefab) ||
                        !EntityManager.TryGetBuffer(entities[i], isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                        continue;
                    int before = floods.Length;
                    for (int j = 0; j < subs.Length; j++)
                    {
                        Entity sub = subs[j].m_SubObject;
                        if (EntityManager.TryGetComponent(sub, out PrefabRef sp) && IsFlood(sp.m_Prefab) && !EntityManager.HasComponent<Deleted>(sub))
                            floods.Add(sub);
                    }
                    if (floods.Length > before)
                        hosts++;
                }
                if (floods.Length > 0)
                    EntityManager.AddComponent<EffectsUpdated>(floods.AsArray());   // one structural change
                return floods.Length;
            }
            finally
            {
                floods.Dispose();
                entities.Dispose();
                prefabs.Dispose();
            }
        }

        /// <summary>The object prefab is one of our three masts (by name, cached per prefab entity).</summary>
        private bool IsFlood(Entity prefab)
        {
            if (m_IsFlood.TryGetValue(prefab, out bool yes))
                return yes;
            string name = m_PrefabSystem.GetPrefabName(prefab);
            yes = Array.IndexOf(TrailLightLookSystem.MastNames, name) >= 0;
            m_IsFlood[prefab] = yes;
            return yes;
        }

        /// <summary>The building prefab carries a floodlight among its own sub-object rows (cached per prefab entity).</summary>
        private bool HostsFlood(Entity prefab)
        {
            if (m_HostsFlood.TryGetValue(prefab, out bool yes))
                return yes;
            yes = false;
            if (EntityManager.TryGetBuffer(prefab, isReadOnly: true, out DynamicBuffer<Game.Prefabs.SubObject> rows))
            {
                for (int i = 0; i < rows.Length && !yes; i++)
                    yes = IsFlood(rows[i].m_Prefab);
            }
            m_HostsFlood[prefab] = yes;
            return yes;
        }

        private static string HexOf(float4 c)
        {
            return "#" + ((int)(c.x * 255f + 0.5f)).ToString("X2") + ((int)(c.y * 255f + 0.5f)).ToString("X2") +
                   ((int)(c.z * 255f + 0.5f)).ToString("X2") + " a" + c.w.ToString("0.##");
        }
    }
}
