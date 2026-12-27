// Binds a ski run on the frame the player draws it. Also binds waiting runs (unbound runs and paid orphans) on the frame the player
// places a Ski Area Welcome Sign, paused or not. The system has no binding logic of its own: on a qualifying frame it calls
// SkiRunOwnershipSystem.SweepNow, the same idempotent sweep (SkiRunBindingRules table) the 64-sim-frame cadence runs. Runs at ModificationEnd
// (Mod.cs registration), after every vanilla ModificationEnd system, so Geometry.m_CenterPosition
// (the sweep's tether test) is final. SkiRunBinding raises no tag, so vanilla sees nothing. SweepNow runs on
// the main thread. There is no double charge: the system adds the binding right before the one Charge call. Both queries also match
// vanilla entities, so the system filters results in managed code. It also names new signs "Ski area N" (queued here, written at
// UIUpdate by SkiSignNameSystem). A one-shot "!!!" catch disables the trigger until the next load. Game mode only.
// Engine notes: EngineNotes/SkiRunBindTriggerSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRunBindTriggerSystem : GameSystemBase
    {
        private const string ReasonRun = "run drawn";
        private const string ReasonGate = "sign placed";
        private const string ReasonBoth = "run drawn + sign placed";
        private const string ReasonLoadPassRetry = "load-pass retry";

        // Sign auto-name (engine notes "Sign auto-name").
        private const string ResortDefaultKey = "SkiResort.Hub.RESORT_DEFAULT";
        private const string ResortDefaultEnglish = "Ski area {N}";
        private const string OrdinalPlaceholder = "{N}";
        /// <summary>Updates after a completed load in which a Created sign is not auto-named (load
        /// guard, engine notes). Tunable. A player cannot place a sign this fast.</summary>
        private const int AutoNameLoadGuardFrames = 2;
        /// <summary>Upper bound of the N search (a city never holds this many signs).</summary>
        private const int AutoNameMaxN = 10000;

        private SkiRunOwnershipSystem m_Ownership;
        private NameSystem m_NameSystem;
        private ToolSystem m_ToolSystem;
        private AreaToolSystem m_AreaTool;
        private PrefabSystem m_PrefabSystem;
        private AreaPrefab m_CachedToolPrefab;   // the area tool's prefab, looked up once per change
        private int m_CachedToolKind = -1;       // its run kind (SkiRunOwnershipSystem.KindOf), -1 = not a run
        private TrailStrokeToolSystem m_TrailTool;
        private int m_ToolSwitches;
        private EntityQuery m_NewRuns;
        private EntityQuery m_ChangedGates;
        private readonly HashSet<string> m_TakenNames = new HashSet<string>(StringComparer.Ordinal);

        // Per-load state, reset at OnGameLoadingComplete.
        private bool m_Armed;
        private bool m_Disabled;
        private ErrorLatch m_Error;
        private bool m_FirstTriggerLogged;
        private int m_UpdatesSinceLoad;
        private bool m_GuardLogged;
        private bool m_NameDisabled;      // the auto-name's own one-shot (binding keeps working)
        private ErrorLatch m_NameError;
        private ErrorLatch m_NameStall;   // the UIUpdate writer did not drain the queue
        private ErrorLatch m_PickError;   // PickSignName's own one-shot line

        // The "Ski area N" template of the current pick and its cached formatter (the shared SkiResortAggregate.SmallestFreeOrdinal takes a
        // Func. OnCreate creates the one delegate).
        private string m_Template = ResortDefaultEnglish;
        private Func<int, string> m_FormatOrdinal;

        // Auto-name queue (engine notes "Written at UIUpdate"). The system fills it at ModificationEnd. SkiSignNameSystem drains it at
        // UIUpdate the same frame. Event-time only. The system never shrinks it.
        private readonly List<Entity> m_PendingNameSigns = new List<Entity>(2);
        private readonly List<string> m_PendingNames = new List<string>(2);
        private readonly List<SkiResortAggregate.KeptName> m_KeptNames = new List<SkiResortAggregate.KeptName>(2);   // of bulldozed signs (SignGone)
        private readonly List<string> m_PendingOld = new List<string>(2);   // the default name it replaces, null = the sign has none
        private bool m_RepeatsChecked;                                       // RenameRepeatedDefaults ran this load

        /// <summary>Reason of the last SweepNow call ("none" until one fires this load). Plain
        /// field for the "Ski Runs" developer tab.</summary>
        public string LastReason = "none";

        /// <summary>SweepNow calls made this load. Plain field for the developer tab.</summary>
        public int Triggers;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<NameSystem>();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_AreaTool = World.GetOrCreateSystemManaged<AreaToolSystem>();
            m_TrailTool = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_FormatOrdinal = n => FormatOrdinal(m_Template, n);
            // Auto-name: the live signs' names come from the ownership system's sign cache (CollectSignNames), no building query.
            m_NewRuns = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    ComponentType.ReadOnly<Geometry>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Created>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Owner>(),
                    ComponentType.ReadOnly<SkiRunBinding>(),
                },
            });
            // Created only (engine notes "Queries").
            m_ChangedGates = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Created>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });

            Mod.Log.Info($"{nameof(SkiRunBindTriggerSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Armed = false;
            m_Disabled = false;
            m_FirstTriggerLogged = false;
            m_UpdatesSinceLoad = 0;
            m_GuardLogged = false;
            m_NameDisabled = false;
            m_PendingNameSigns.Clear();
            m_PendingNames.Clear();
            m_PendingOld.Clear();
            m_KeptNames.Clear();
            m_RepeatsChecked = false;
            LastReason = "none";
            Triggers = 0;
            m_CachedToolPrefab = null;
            m_CachedToolKind = -1;
            m_ToolSwitches = 0;

            // This system is the sign watch of SkiRunOwnershipSystem's sign cache (Game mode only; off = every gate read walks).
            m_Ownership.SetGateWatch(mode == GameMode.Game);
            if (mode != GameMode.Game)
                return;

            m_Armed = true;
            // Ownership's own ARMED line follows or precedes this one (OnGameLoadingComplete
            // order between systems is not ours to rely on). The system re-reads IsArmed every frame.
            SkiLog.Armed("Ownership bind-on-draw", "Ownership: bind-on-draw trigger ARMED — SweepNow on a created run of ours or a placed " +
                         $"Welcome Sign; reasons '{ReasonRun}' / '{ReasonGate}' / '{ReasonBoth}' / '{ReasonLoadPassRetry}'; " +
                         "new signs named " +
                         $"'{ResortDefaultEnglish}' N (key {ResortDefaultKey}), AutoNameLoadGuardFrames={AutoNameLoadGuardFrames} " +
                         $"AutoNameMaxN={AutoNameMaxN}");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRunBindTriggerSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;

                SwitchToTrailTool();

                // The sign watch, before every other gate: a placed sign invalidates the ownership's sign cache (the next gate read walks
                // the city once), a moved one (Updated) marks the cached positions stale. Created / Updated live only until Cleanup.
                bool gatesCreated = !m_ChangedGates.IsEmptyIgnoreFilter && m_Ownership.HasGatePrefabs && AnyGatePrefab(m_ChangedGates);
                if (gatesCreated)
                    m_Ownership.NoteGatePlaced();
                m_Ownership.PollGateEvents();

                // Auto-name (engine notes "Sign auto-name") runs before the binding gates. Naming needs only the prefab sets. It does not need binding
                // to be armed, and it does not need the bind-on-draw setting.
                GameManager gmName = GameManager.instance;
                if (gmName != null && !gmName.isGameLoading)
                {
                    if (m_UpdatesSinceLoad < int.MaxValue)
                        m_UpdatesSinceLoad++;
                    // Engine notes "Written at UIUpdate": a name queued last frame and still here means the writer is not running.
                    if (m_PendingNameSigns.Count > 0 && m_NameStall.Take())
                    {
                        Mod.Log.Error($"!!! Resort [name] {m_PendingNameSigns.Count} queued sign name(s) were not written by " +
                                      "SkiSignNameSystem (UIUpdate) — it is not running (not registered, or disabled by an " +
                                      "exception): new Welcome Signs stay unnamed this load (the hub shows its fallback label); " +
                                      "logged once per load");
                    }
                    if (!m_NameDisabled && gatesCreated && m_Ownership.PrefabSetsReady)
                        AutoNameNewSigns();
                    if (!m_NameDisabled && !m_RepeatsChecked && m_UpdatesSinceLoad > AutoNameLoadGuardFrames && m_Ownership.PrefabSetsReady)
                        RenameRepeatedDefaults();
                    if (gatesCreated && m_UpdatesSinceLoad > AutoNameLoadGuardFrames)
                        NotePlacedSigns();
                }

                if (!m_Ownership.IsArmed)
                    return;

                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;

                // Engine notes "Load-pass retry": this runs before the setting gate, because migration is not bind-on-draw.
                if (m_Ownership.LoadPassRetryPending)
                {
                    LastReason = ReasonLoadPassRetry;
                    Triggers++;
                    Mod.Log.Info("Ownership: bind-on-draw trigger — this load's load pass FAILED: immediate " +
                                 $"'{ReasonLoadPassRetry}' sweep (migrate / re-link only, no charge)");
                    m_Ownership.SweepNow(ReasonLoadPassRetry);   // clears the request (or disables binding on a throw)
                    return;
                }

                // Cheapest first: IsEmptyIgnoreFilter syncs nothing. m_NewRuns is rarely non-empty: only new areas with neither Owner nor
                // SkiRunBinding match, and building lots carry Owner. m_ChangedGates is non-empty on frames where any building is created, because
                // every building is born with Created (BuildingPrefab.cs:73, RefreshArchetype). So a growing city still hits it. It is not hit by the
                // Updated stamps of BuildingConstructionSystem.cs:225, BuildingUpkeepSystem.cs:485, ParkAISystem.cs:100 and others. On frames where
                // a building is created, the managed PrefabRef scan runs, and its only sync is PrefabRef's writers (see AnyRunPrefab).
                bool runs = !m_NewRuns.IsEmptyIgnoreFilter && AnyRunPrefab(m_NewRuns);
                bool gates = gatesCreated;
                if (!runs && !gates)
                    return;

                string reason = runs ? (gates ? ReasonBoth : ReasonRun) : ReasonGate;
                LastReason = reason;
                Triggers++;
                if (!m_FirstTriggerLogged)
                {
                    // Once per load. This proves the trigger is live. The sweep logs every bind itself ("Ownership [bind] (<reason>)").
                    m_FirstTriggerLogged = true;
                    Mod.Log.Info($"Ownership: bind-on-draw trigger fired ({reason}) — first " +
                                 "this load; later triggers are counted on the 'Ski Runs' tab");
                }
                m_Ownership.SweepNow(reason);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Ownership.SetGateWatch(false);   // no more sign events: the ownership walks on every gate read (always correct, city-scale)
                if (m_Error.Fail(nameof(SkiRunBindTriggerSystem), " — bind on draw disabled until the next game load (the 64-frame sweep " +
                                                                  "still binds)", e))
                    LastReason = "DISABLED by exception (see mod log)";
            }
        }


        /// <summary>Tells the score of every sign placed this frame: at its next recompute the trails of the lifts it took follow them, once
        /// (SkiResortAttractivenessSystem.NotePlacedSign). Never for a sign of the load.</summary>
        private void NotePlacedSigns()
        {
            m_Attractiveness ??= World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            using (var entities = m_ChangedGates.ToEntityArray(Allocator.Temp))
            using (var prefabRefs = m_ChangedGates.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (m_Ownership.IsGatePrefab(prefabRefs[i].m_Prefab))
                        m_Attractiveness.NotePlacedSign(entities[i]);
                }
            }
        }

        private SkiResortAttractivenessSystem m_Attractiveness;

        /// <summary>This Welcome Sign is being bulldozed: a name the player gave it waits for the next sign near it, until the next load.</summary>
        internal void SignGone(Entity sign)
        {
            m_Template = ResortTemplate();
            if (m_NameSystem.TryGetCustomName(sign, out string name) && !string.IsNullOrEmpty(name) && !SkiResortAggregate.IsDefaultName(name, m_FormatOrdinal, AutoNameMaxN) &&
                EntityManager.TryGetComponent(sign, out Game.Objects.Transform t))
                m_KeptNames.Add(new SkiResortAggregate.KeptName { Name = name, Xz = t.m_Position.xz });
        }

        /// <summary>Names every Created Welcome Sign of this frame that has no custom name. It has its own
        /// try/catch and one-shot "!!!". A naming failure never stops bind-on-draw.</summary>
        private void AutoNameNewSigns()
        {
            try
            {
                // Same sync contract as AnyGatePrefab: entities + PrefabRef only.
                using (var entities = m_ChangedGates.ToEntityArray(Allocator.Temp))
                using (var prefabRefs = m_ChangedGates.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                {
                    bool collected = false;
                    string template = null;
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (!m_Ownership.IsGatePrefab(prefabRefs[i].m_Prefab))
                            continue;
                        Entity sign = entities[i];
                        if (m_NameSystem.TryGetCustomName(sign, out string existing) && !string.IsNullOrEmpty(existing))
                            continue;   // already named (a copy of a named sign, or named elsewhere)
                        if (m_UpdatesSinceLoad <= AutoNameLoadGuardFrames)
                        {
                            if (!m_GuardLogged)
                            {
                                m_GuardLogged = true;
                                Mod.Log.Info($"Resort [name] Welcome Sign {sign.Index}:{sign.Version} carries Created within " +
                                             $"{AutoNameLoadGuardFrames} update(s) of the load — treated as loaded, not auto-named " +
                                             "(the hub shows its fallback label; rename it in the hub or the sign's panel); " +
                                             "logged once per load");
                            }
                            continue;
                        }
                        if (!collected)
                        {
                            collected = true;
                            template = ResortTemplate();
                            m_Template = template;
                            CollectSignNames(Entity.Null);
                        }
                        // The pick (SkiResortAggregate.SmallestFreeOrdinal, shared with the hub's empty rename).
                        // The name of a sign bulldozed here comes first.
                        string name = m_KeptNames.Count > 0 && EntityManager.TryGetComponent(sign, out Game.Objects.Transform at)
                            ? SkiResortAggregate.TakeKeptName(m_KeptNames, at.m_Position.xz, m_TakenNames) : null;
                        int free = name != null ? 0 : SkiResortAggregate.SmallestFreeOrdinal(m_TakenNames, m_FormatOrdinal, AutoNameMaxN);
                        if (free > 0)
                            name = FormatOrdinal(template, free);
                        if (name == null)
                        {
                            Mod.Log.Warn($"Resort [name] new Welcome Sign {sign.Index}:{sign.Version}: every '{template}' up to " +
                                         $"N={AutoNameMaxN} is taken — left unnamed");
                            continue;
                        }
                        // Engine notes "Written at UIUpdate": SetCustomName would throw here, because EndFrameBarrier is not allowed at ModificationEnd.
                        // SkiSignNameSystem writes and logs it this frame.
                        if (m_PendingNameSigns.Contains(sign))
                            continue;
                        m_PendingNameSigns.Add(sign);
                        m_PendingNames.Add(name);
                        m_PendingOld.Add(null);
                        m_TakenNames.Add(name);
                    }
                }
            }
            catch (Exception e)
            {
                m_NameDisabled = true;
                m_NameError.Fail(nameof(SkiRunBindTriggerSystem), " in the sign auto-name — new Welcome Signs stay unnamed until the next " +
                                                                  "game load (the hub shows its fallback label; bind on draw keeps " +
                                                                  "working)", e);
            }
        }

        /// <summary>Once per load: two signs of a save with the same default name. The first in entity order keeps it, the other gets the next free
        /// one. That order is the save's, not the age: a save does not say which sign is older. A name the player wrote stays, also when two signs have it.</summary>
        private void RenameRepeatedDefaults()
        {
            m_RepeatsChecked = true;
            try
            {
                m_Ownership.CopyGates(m_NameSigns, m_NameSignPos);
                m_NameSigns.Sort((a, b) => a.Index.CompareTo(b.Index));
                m_NameTexts.Clear();
                foreach (Entity sign in m_NameSigns)
                    m_NameTexts.Add(m_NameSystem.TryGetCustomName(sign, out string name) ? name : null);
                m_Template = ResortTemplate();
                SkiResortAggregate.RepeatedDefaults(m_NameTexts, m_FormatOrdinal, AutoNameMaxN, m_NameOrdinals);
                if (m_NameOrdinals.Count == 0)
                    return;
                var signs = new List<KeyValuePair<Entity, string>>();
                foreach (int i in m_NameOrdinals)
                    signs.Add(new KeyValuePair<Entity, string>(m_NameSigns[i], m_NameTexts[i]));
                foreach (KeyValuePair<Entity, string> s in signs)
                {
                    string free = PickSignName(s.Key);   // counts the names queued here too
                    if (free == null || m_PendingNameSigns.Contains(s.Key))
                        continue;
                    m_PendingNameSigns.Add(s.Key);
                    m_PendingNames.Add(free);
                    m_PendingOld.Add(s.Value);
                }
            }
            catch (Exception e)
            {
                m_NameError.Fail(nameof(SkiRunBindTriggerSystem), " looking for two ski areas with one default name — they keep it this load", e);
            }
        }

        /// <summary>The names the hub shows now for every live Welcome Sign except <paramref name="except"/>, the label of an unnamed one
        /// included. Event time only: a frame where the player placed a new unnamed sign, or a hub rename to "". The signs come from the
        /// ownership system's sign cache (O(signs)): a placed sign invalidated it this frame (NoteGatePlaced), so that read walks the city once, the same walk the
        /// bind sweep of this frame then reuses. While the cache is not trusted (no live sign watch) every read walks, as before.</summary>
        private void CollectSignNames(Entity except)
        {
            m_NameTexts.Clear();
            m_NameTextXz.Clear();
            for (int i = 0; i < m_PendingNames.Count; i++)
            {
                if (m_PendingNameSigns[i] != except)
                {
                    m_NameTexts.Add(m_PendingNames[i]);   // queued, not yet in NameSystem
                    m_NameTextXz.Add(default);
                }
            }

            m_Ownership.CopyGates(m_NameSigns, m_NameSignPos);
            for (int i = 0; i < m_NameSigns.Count; i++)
            {
                Entity sign = m_NameSigns[i];
                if (sign == except)
                    continue;
                bool named = m_NameSystem.TryGetCustomName(sign, out string name) && !string.IsNullOrEmpty(name);
                if (!named && (EntityManager.HasComponent<Created>(sign) || m_PendingNameSigns.Contains(sign)))
                    continue;   // placed now: it has no label yet
                m_NameTexts.Add(named ? name : null);
                m_NameTextXz.Add(m_NameSignPos[i]);
            }
            // A sign without a name shows "Ski area N" in the hub: that N is taken too, so the label stays where it is
            SkiResortAggregate.FallbackOrdinals(m_NameTexts, m_NameTextXz, m_FormatOrdinal, m_TakenNames, m_NameOrdinals, AutoNameMaxN);
            m_NameSigns.Clear();
            m_NameSignPos.Clear();
        }

        private readonly List<Entity> m_NameSigns = new List<Entity>(8);      // CollectSignNames scratch (the sign cache's copy)
        private readonly List<float2> m_NameSignPos = new List<float2>(8);
        private readonly List<string> m_NameTexts = new List<string>(8);     // and their names, null = unnamed, for FallbackOrdinals
        private readonly List<float2> m_NameTextXz = new List<float2>(8);
        private readonly List<int> m_NameOrdinals = new List<int>(8);

        /// <summary>The fresh auto-name a hub rename to "" writes on <paramref name="sign"/>: the smallest "Ski area N" that no other
        /// live sign's custom name uses. This is the auto-name's own rule, so the vanilla panel and the hub keep showing one name instead of
        /// the vanilla default vs. a hub fallback label. Null when none is free or on an exception (then the caller removes the name, the
        /// vanilla behavior). An exception gives one "!!!" line per load. Event time only, main thread (the hub's UIUpdate).</summary>
        internal string PickSignName(Entity sign)
        {
            try
            {
                if (!m_Ownership.PrefabSetsReady)
                    return null;
                m_Template = ResortTemplate();
                CollectSignNames(sign);
                int free = SkiResortAggregate.SmallestFreeOrdinal(m_TakenNames, m_FormatOrdinal, AutoNameMaxN);
                return free > 0 ? FormatOrdinal(m_Template, free) : null;
            }
            catch (Exception e)
            {
                m_PickError.Fail(nameof(SkiRunBindTriggerSystem), " picking a sign name for a hub rename — the rename removes the name " +
                                                                  "instead (the vanilla default shows)", e);
                return null;
            }
        }

        /// <summary>A name typed in the hub for <paramref name="sign"/>: a default name that another area shows becomes the next free one. Null =
        /// the typed name is fine.</summary>
        internal string FreeForTyped(Entity sign, string typed)
        {
            string free = PickSignName(sign);   // fills m_TakenNames and m_Template
            return free != null && m_TakenNames.Contains(typed) && SkiResortAggregate.IsDefaultName(typed, m_FormatOrdinal, AutoNameMaxN) ? free : null;
        }

        /// <summary>SkiResort.Hub.RESORT_DEFAULT from the ACTIVE dictionary (NameSystem.cs:250
        /// precedent), else the English text.</summary>
        private static string ResortTemplate()
        {
            var dictionary = GameManager.instance?.localizationManager?.activeDictionary;
            return dictionary != null && dictionary.TryGetValue(ResortDefaultKey, out string value) && !string.IsNullOrEmpty(value)
                ? value
                : ResortDefaultEnglish;
        }

        private static string FormatOrdinal(string template, int n)
        {
            string number = n.ToString(CultureInfo.InvariantCulture);
            return template.IndexOf(OrdinalPlaceholder, StringComparison.Ordinal) >= 0
                ? template.Replace(OrdinalPlaceholder, number)
                : template + " " + number;
        }

        /// <summary>Queued names not yet written (SkiSignNameSystem reads it every UIUpdate).</summary>
        internal int PendingNameCount => m_PendingNameSigns.Count;

        /// <summary>Engine notes WRITTEN AT UIUpdate: writes every queued name through NameSystem.SetCustomName and logs one line per name.
        /// UIUpdate allows this call: AllowBarrier&lt;EndFrameBarrier&gt; ran at SystemOrder.cs:62, before UIUpdateSystem :67. Only
        /// SkiSignNameSystem calls it. It uses the auto-name's own one-shot: a failure here never stops bind-on-draw.</summary>
        internal void FlushPendingNames()
        {
            if (m_PendingNameSigns.Count == 0)
                return;
            try
            {
                if (!m_NameDisabled)
                {
                    for (int i = 0; i < m_PendingNameSigns.Count; i++)
                    {
                        Entity sign = m_PendingNameSigns[i];
                        string name = m_PendingNames[i];
                        if (!EntityManager.Exists(sign) || EntityManager.HasComponent<Deleted>(sign))
                        {
                            Mod.Log.Info($"Resort [name] Welcome Sign {sign.Index}:{sign.Version} was removed before its name " +
                                         $"'{name}' was written — skipped");
                            continue;
                        }
                        if (m_NameSystem.TryGetCustomName(sign, out string existing) && !string.IsNullOrEmpty(existing) && existing != m_PendingOld[i])
                            continue;   // named meanwhile (same frame): keep the player's name
                        m_NameSystem.SetCustomName(sign, name);   // NameSystem.cs:214-241 (EndFrameBarrier inside)
                        Mod.Log.Info($"Resort [name] {(m_PendingOld[i] == null ? "new " : "")}Welcome Sign {sign.Index}:{sign.Version} named '{name}'" +
                                     (m_PendingOld[i] == null ? "" : $": another one is '{m_PendingOld[i]}' too"));
                    }
                }
            }
            catch (Exception e)
            {
                m_NameDisabled = true;
                m_NameError.Fail(nameof(SkiRunBindTriggerSystem), " writing a sign auto-name — new Welcome Signs stay unnamed until the " +
                                                                  "next game load (the hub shows its fallback label; bind on draw keeps " +
                                                                  "working)", e);
            }
            finally
            {
                m_PendingNameSigns.Clear();
                m_PendingNames.Clear();
                m_PendingOld.Clear();
            }
        }

        /// <summary>A 1.0 run prefab in the area tool (Find It lists it and its picker takes it off the map) opens our trail tool instead: a run
        /// area drawn there would charge a fee that no text shows (engine notes "A run prefab in the area tool"). Should the trail tool not
        /// open, Replace mode goes back to Edit, or the hovered run would become a new entity without its binding, name and paid fee.</summary>
        private void SwitchToTrailTool()
        {
            if (m_ToolSystem.activeTool != m_AreaTool || !m_Ownership.PrefabSetsReady)
                return;
            AreaPrefab prefab = m_AreaTool.prefab;
            if (!ReferenceEquals(prefab, m_CachedToolPrefab))
            {
                m_CachedToolPrefab = prefab;
                m_CachedToolKind = prefab != null && m_PrefabSystem.TryGetEntity(prefab, out Entity e) ? m_Ownership.KindOf(e) : -1;
            }
            if (m_CachedToolKind < 0)
                return;
            string source = "run prefab in the area tool";
            string r = RunKindRules.IsCatTrackLink(m_CachedToolKind) ? m_TrailTool.ActivateCatTrack(source) : m_TrailTool.ActivateStroke(source);
            if (++m_ToolSwitches <= 3)
                Mod.Log.Info($"Ownership: run prefab {prefab.name} in the area tool -> {r} (#{m_ToolSwitches})");
            if (m_ToolSystem.activeTool != m_AreaTool || m_AreaTool.mode != AreaToolSystem.Mode.Replace)
                return;
            m_AreaTool.mode = AreaToolSystem.Mode.Edit;
            // The mode buttons re-read the mode only on this event (ToolUISystem.cs:446-481, :515-529).
            m_ToolSystem.EventPrefabChanged?.Invoke(prefab);
        }

        /// <summary>Managed PrefabRef scan of a small result. ToComponentDataArray&lt;PrefabRef&gt;
        /// completes PrefabRef's write dependency itself (Unity.Entities
        /// EntityQueryImpl.ToComponentDataArray → DependencyManager.CompleteWriteDependency(typeIndex)).
        /// This comes from the Entities package source, which is not in Game.dll. Unverified against the shipped build.
        /// EntityQuery.CompleteDependency would also wait on every in-flight writer of
        /// Building/Transform/Area/Geometry/Created/Updated
        /// (CompleteDependenciesNoChecks(ReaderTypes, WriterTypes)). Do not add it.</summary>
        private bool AnyRunPrefab(EntityQuery query)
        {
            using (var prefabRefs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < prefabRefs.Length; i++)
                {
                    if (m_Ownership.IsRunPrefab(prefabRefs[i].m_Prefab))
                        return true;
                }
            }
            return false;
        }

        private bool AnyGatePrefab(EntityQuery query)
        {
            // Same sync contract as AnyRunPrefab: no query-wide CompleteDependency.
            using (var prefabRefs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < prefabRefs.Length; i++)
                {
                    if (m_Ownership.IsGatePrefab(prefabRefs[i].m_Prefab))
                        return true;
                }
            }
            return false;
        }
    }

    // SkiSignNameSystem: writes the sign auto-names SkiRunBindTriggerSystem queues (see EngineNotes/SkiRunBindTriggerSystem.md,
    // "Written at UIUpdate", for why it exists). The LiftParkSystem pattern.
    // REGISTRATION (Mod.cs): updateSystem.UpdateAt<SkiSignNameSystem>(SystemUpdatePhase.UIUpdate), added BEFORE SkiRunCatalogSystem /
    // SkiResortStatsSystem. Load-bearing twice:
    // 1. UIUpdateSystem drives UIUpdate in MainLoop (Game.Common/SystemOrder.cs:67), AFTER AllowBarrier<EndFrameBarrier> (:62). So
    // NameSystem.SetCustomName's EndFrameBarrier.CreateCommandBuffer is allowed here (Game/SafeCommandBufferSystem.cs:16-23, same in 1.6.2).
    // 2. A plain UpdateAt runs in add order (UpdateSystem.cs:158-161). So the stats rebuild of the same frame already reads the new name
    // (the dictionary is written at once, NameSystem.cs:236).
    // House rules: "created" line, one ARM line per load, Game mode only, and a one-shot "!!!" catch that disables the writer until the
    // next load.
    public sealed partial class SkiSignNameSystem : GameSystemBase
    {
        private SkiRunBindTriggerSystem m_BindTrigger;
        private bool m_Armed, m_Disabled;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_BindTrigger = World.GetOrCreateSystemManaged<SkiRunBindTriggerSystem>();
            Mod.Log.Info($"{nameof(SkiSignNameSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            if (m_Armed)
                SkiLog.Armed("SignName", "SignName: ARMED — writes the Welcome Sign auto-names queued by SkiRunBindTriggerSystem " +
                             "(ModificationEnd) through NameSystem.SetCustomName at UIUpdate, where EndFrameBarrier is allowed");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSignNameSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (!m_Armed || m_Disabled || m_BindTrigger.PendingNameCount == 0)
                    return;
                m_BindTrigger.FlushPendingNames();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiSignNameSystem), " — new Welcome Signs are no longer auto-named until the next game load. Please " +
                                                        "report this stack", e);
            }
        }
    }
}
