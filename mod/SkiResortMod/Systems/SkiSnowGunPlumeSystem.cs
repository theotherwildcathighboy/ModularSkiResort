// Snow guns show a vapor plume while their run's guns are running (EffectSource entry on the gun prefabs, driven by a lease).
// A gun is leased while its run's guns ran in the injection's last pass (a cat track: its guns can run) and its elevation is cold (one
// predicate with the injection); it drives the plume (Options: PlumeRequired) and a tower gun's beacon. A trail gun follows its segment.
// At most PlumeMaxCount plumes show; the guns nearest the camera keep theirs (re-chosen every pass), so the cap never drops guns in view.
// Only guns tagged SkiRunPropMember; FanIdle, hydrants and the folded lance carry no plume entry and are never touched. Game mode only.
// Cadence: every PlumeIntervalFrames (64) sim frames, after the injection (Mod.cs). Not load-bearing: it reads per-run flags.
// Sync points (r238): the guns' PrefabRef, Transform and lease are read through read-only lookups (our own static objects: no vanilla job
// moves them; GroundHeightSystem's Modification2 job is complete at ModificationBarrier2). The lease writes and the EffectsUpdated tags go
// through an EndFrameBarrier command buffer. Before, GetComponentData<Transform> completed every vehicle and citizen move job and
// SetComponentData on the lease completed the effect jobs: 0.6-1.5 ms per frame and 56-110 ms single passes on a 4-core huge city.
// Logs: ARMED / inert and the look line per load, per-run start / stop, a census on change, a [cap] line once per load, a one-shot "!!!".
// Engine notes: EngineNotes/SkiSnowGunPlumeSystem.md

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiSnowGunPlumeSystem : GameSystemBase
    {
        // The run surfaces whose placed props can be guns (every groomed run with its guns on).
        private static readonly string[] RunSurfaceNames = SkiCatalog.RunSurfaces(natural: false, catTrack: true);

        // The gun object prefabs that carry the plume entry (FanIdle, hydrants and SkiSnowGunLanceDown do not).
        private static readonly string[] GunNames =
        {
            "SkiSnowGunTower", "SkiSnowGunTowerLow", "SkiSnowGunTowerTall",
            "SkiSnowGunFan", "SkiSnowGunLance", "SkiSnowGunLanceTall",
        };

        // Our plume EffectPrefab (ImportedData/SkiSnowGunPlume).
        private const string PlumeEffectName = "SkiSnowGunPlume";

        private const float CensusWindowS = 10f;

        private SkiSnowInjectionSystem m_Injection;
        private SnowLineSystem m_SnowLine;
        private SimulationSystem m_Simulation;
        private PrefabSystem m_PrefabSystem;
        private SkiRunCatalogSystem m_Catalog;
        private EntityQuery m_MemberQuery;
        private EntityQuery m_PrefabScanQuery;
        private ComponentLookup<PrefabRef> m_PrefabRO;                                         // r238: no wait (see the header)
        private ComponentLookup<Game.Objects.Transform> m_TransformRO;
        private ComponentLookup<Game.Buildings.EarlyDisasterWarningDuration> m_LeaseRO;
        private EndFrameBarrier m_EndFrameBarrier;

        private readonly HashSet<Entity> m_RunPrefabs = new HashSet<Entity>();
        private Entity m_CatTrackPrefab;
        private readonly HashSet<Entity> m_GunPrefabs = new HashSet<Entity>();
        private Entity m_PlumeEffect;
        private int m_PlumeOriginal;          // the plume effect's authored required flags
        private int m_PlumeSettingApplied = -1;   // -1 = not written this load; else 0 / 1
        private bool m_Resolved;

        // Per load.
        private bool m_Armed;
        private bool m_Disabled;
        private ErrorLatch m_Error;
        private bool m_CapWarned;
        private readonly Dictionary<Entity, int> m_RunPlumes = new Dictionary<Entity, int>();   // last logged count per run
        private int m_LastTotal = -1;
        private int m_PendingTotal = -1;
        private float m_LastCensusAt = -1000f;

        // Scratch (main thread, reused).
        private readonly List<Entity> m_Write = new List<Entity>(64);
        private readonly List<uint> m_WriteEnd = new List<uint>(64);
        private readonly List<bool> m_WriteFlip = new List<bool>(64);
        private struct RunTally
        {
            public int On, Guns;
            public bool Running;
            public bool Trail;
        }

        private struct Candidate
        {
            public Entity Gun, Run;
            public bool Want, Has;
            public uint End;
            public float DistSq;
        }

        private readonly List<Candidate> m_Candidates = new List<Candidate>(256);
        private readonly List<float> m_WantDist = new List<float>(256);
        private TrailSnowSystem m_TrailSnow;
        private Game.Rendering.CameraUpdateSystem m_Camera;
        private int m_CapHeld;
        private readonly Dictionary<Entity, RunTally> m_Tally = new Dictionary<Entity, RunTally>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_TrailSnow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_Camera = World.GetOrCreateSystemManaged<Game.Rendering.CameraUpdateSystem>();
            m_MemberQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<SkiRunPropMember>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            m_PrefabScanQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>());
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_LeaseRO = GetComponentLookup<Game.Buildings.EarlyDisasterWarningDuration>(isReadOnly: true);
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            Mod.Log.Info($"{nameof(SkiSnowGunPlumeSystem)} created");
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return SnowGunPlumeRules.PlumeIntervalFrames;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = false;
            m_Disabled = false;
            m_CapWarned = false;
            m_RunPlumes.Clear();
            m_LastTotal = -1;
            m_PendingTotal = -1;
            m_LastCensusAt = -1000f;
            m_PlumeSettingApplied = -1;
            if (mode != GameMode.Game)
                return;

            try
            {
                Resolve();
                WriteLook();
                int withEntry = 0;
                foreach (Entity gun in m_GunPrefabs)
                {
                    if (HasPlumeEntry(gun))
                        withEntry++;
                }
                if (m_PlumeEffect == Entity.Null || m_RunPrefabs.Count == 0 || withEntry == 0)
                {
                    Mod.Log.Info("Plume: inert — " +
                                 (m_PlumeEffect == Entity.Null ? $"effect prefab '{PlumeEffectName}' not found (prefab JSON not deployed?)"
                                  : m_RunPrefabs.Count == 0 ? "no groomed, snowmaking, night or cat track run prefab"
                                  : "no gun prefab carries the plume entry (prefab JSON not deployed?)") +
                                 $"; {m_GunPrefabs.Count} of {GunNames.Length} gun prefab(s) found");
                    return;
                }
                m_Armed = true;
                SkiLog.Armed("Plume", $"Plume: ARMED — {withEntry} of {GunNames.Length} gun prefab(s) carry '{PlumeEffectName}' " +
                             $"({m_GunPrefabs.Count} found), {m_RunPrefabs.Count} run prefab(s) watched; a gun plumes while its " +
                             $"run's guns run (cold, pack below {RunSnowRules.GunStopDepthM:F2} m, restart below " +
                             $"{SnowGunPlumeRules.RestartBelowM:F2} m, natural snow counts) and the gun's own elevation is at or " +
                             $"below freezing + the snowmaking margin; a cat track's guns run while it is the gun season and part of the track is cold; checked every {SnowGunPlumeRules.PlumeIntervalFrames} sim " +
                             $"frames, lease {SnowGunPlumeRules.PlumeLeaseFrames} frames; Options 'Snow-gun plumes' " +
                             $"{(ReadSetting() ? "on" : "off")}; effect cap {SnowGunPlumeRules.PlumeMaxCount} on screen");
            }
            catch (Exception e)
            {
                Fail(e, "during load setup");
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSnowGunPlumeSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Armed || !ResortPresence.Present)
                return;
            try
            {
                Pass();
            }
            catch (Exception e)
            {
                Fail(e, "");
            }
        }

        private static bool ReadSetting()
        {
            return Mod.Settings?.SnowGunPlumes ?? SkiResortMod.Settings.SkiResortSettings.DefaultSnowGunPlumes;
        }

        private void Pass()
        {
            bool setting = ReadSetting();
            uint frame = m_Simulation.frameIndex;
            float thresholdC = m_SnowLine.GetFreezingTemperature() + m_SnowLine.GetSnowmakingMarginC();
            // The system reads the lapse ONCE per pass (SnowLineSystem.GetLocalTemperature = ambient - (y - base) * scale). The expression below is
            // the same, so each gun's value is bit-identical to the per-gun call.
            m_SnowLine.GetLocalTemperatureCoefficients(out float lapseAmbient, out float lapseBase, out float lapseScale);
            m_Write.Clear();
            m_WriteEnd.Clear();
            m_WriteFlip.Clear();
            int total = 0;

            m_Tally.Clear();
            m_Candidates.Clear();
            bool haveCamera = m_Camera != null && m_Camera.TryGetViewer(out _);
            Unity.Mathematics.float3 camera = haveCamera ? m_Camera.position : default;
            m_PrefabRO.Update(this);
            m_TransformRO.Update(this);
            m_LeaseRO.Update(this);
            using (var members = m_MemberQuery.ToEntityArray(Allocator.Temp))
            using (var tags = m_MemberQuery.ToComponentDataArray<SkiRunPropMember>(Allocator.Temp))
            {
                for (int i = 0; i < members.Length; i++)
                {
                    if (tags[i].m_Class != RunPropDensityRules.ClassGun)
                        continue;
                    Entity gun = members[i];
                    if (!m_PrefabRO.TryGetComponent(gun, out PrefabRef gunRef) || !m_GunPrefabs.Contains(gunRef.m_Prefab))
                        continue;
                    Entity run = tags[i].m_Run;
                    if (!m_Tally.TryGetValue(run, out RunTally tally))
                    {
                        bool trail = run != Entity.Null && EntityManager.Exists(run) && EntityManager.HasComponent<SkiTrail>(run);
                        tally = new RunTally { Trail = trail, Running = trail ? m_TrailSnow.GunsMaking(run) : RunGunsRunning(run) };
                    }
                    tally.Guns++;
                    Unity.Mathematics.float3 at = m_TransformRO[gun].m_Position;
                    float gunC = lapseAmbient - (at.y - lapseBase) * lapseScale;
                    // a trail gun runs with its own segment; a run area's with the run
                    bool running = tally.Running && (!tally.Trail || m_TrailSnow.GunsMakingAt(run, at.xz));
                    bool want = SnowGunPlumeRules.LeaseOn(running, gunC, thresholdC);
                    bool has = m_LeaseRO.TryGetComponent(gun, out Game.Buildings.EarlyDisasterWarningDuration lease);
                    uint end = has ? lease.m_EndFrame : 0u;
                    m_Tally[run] = tally;
                    m_Candidates.Add(new Candidate
                    {
                        Gun = gun, Run = run, Want = want, Has = has, End = end,
                        DistSq = haveCamera ? Unity.Mathematics.math.distancesq(at, camera) : 0f,
                    });
                }
            }

            // Over the cap, only the nearest PlumeMaxCount keep their plume this pass.
            int wanted = 0;
            m_WantDist.Clear();
            for (int i = 0; i < m_Candidates.Count; i++)
            {
                if (!m_Candidates[i].Want)
                    continue;
                wanted++;
                m_WantDist.Add(m_Candidates[i].DistSq);
            }
            float cutSq = float.MaxValue;
            m_CapHeld = 0;
            if (wanted > SnowGunPlumeRules.PlumeMaxCount && haveCamera)
            {
                m_WantDist.Sort();
                cutSq = m_WantDist[SnowGunPlumeRules.PlumeMaxCount - 1];
            }
            int kept = 0;
            for (int i = 0; i < m_Candidates.Count; i++)
            {
                Candidate c = m_Candidates[i];
                bool want = c.Want;
                if (want && (c.DistSq > cutSq || kept >= SnowGunPlumeRules.PlumeMaxCount && cutSq < float.MaxValue))
                {
                    want = false;
                    m_CapHeld++;
                }
                if (want)
                    kept++;
                if (want && setting)
                {
                    RunTally tally = m_Tally[c.Run];
                    tally.On++;
                    m_Tally[c.Run] = tally;
                }
                if (!SnowGunPlumeRules.NeedsWrite(want, c.Has, c.End, frame))
                    continue;
                m_Write.Add(c.Gun);
                m_WriteEnd.Add(want ? SnowGunPlumeRules.LeaseEnd(frame) : 0u);
                m_WriteFlip.Add(SnowGunPlumeRules.Flips(want, c.Has, c.End, frame));
            }
            foreach (KeyValuePair<Entity, RunTally> pair in m_Tally)
            {
                total += pair.Value.On;
                NoteRun(pair.Key, pair.Value.On, pair.Value.Guns, pair.Value.Running);
            }

            // Mutate after collecting (structural changes invalidate the chunks).
            // Through an EndFrameBarrier command buffer (r238): applied at the end of this frame, no wait on the effect jobs.
            int flips = 0;
            EntityCommandBuffer ecb = default;
            bool haveEcb = false;
            for (int i = 0; i < m_Write.Count; i++)
            {
                if (!haveEcb)
                {
                    ecb = m_EndFrameBarrier.CreateCommandBuffer();
                    haveEcb = true;
                }
                Entity gun = m_Write[i];
                var lease = new Game.Buildings.EarlyDisasterWarningDuration { m_EndFrame = m_WriteEnd[i] };
                if (EntityManager.HasComponent<Game.Buildings.EarlyDisasterWarningDuration>(gun))
                    ecb.SetComponent(gun, lease);
                else
                    ecb.AddComponent(gun, lease);
                if (m_WriteFlip[i])
                {
                    flips++;
                    if (!EntityManager.HasComponent<EffectsUpdated>(gun))
                        ecb.AddComponent<EffectsUpdated>(gun);
                }
            }

            if (ApplySetting(setting))
            {
                // The plume effect's conditions changed: every gun re-reads them (a leased gun shows or drops its plume)
                if (!haveEcb && m_Candidates.Count > 0)
                {
                    ecb = m_EndFrameBarrier.CreateCommandBuffer();
                    haveEcb = true;
                }
                for (int i = 0; i < m_Candidates.Count; i++)
                {
                    if (!EntityManager.HasComponent<EffectsUpdated>(m_Candidates[i].Gun))
                        ecb.AddComponent<EffectsUpdated>(m_Candidates[i].Gun);
                }
            }

            if (wanted > SnowGunPlumeRules.PlumeMaxCount && !m_CapWarned)
            {
                m_CapWarned = true;
                Mod.Log.Info($"Plume: [cap] {wanted} gun(s) want a plume, more than the effect's cap of {SnowGunPlumeRules.PlumeMaxCount}: " +
                             (haveCamera
                                 ? $"the {SnowGunPlumeRules.PlumeMaxCount} nearest the camera keep it, {m_CapHeld} wait (re-chosen every pass; once per load)"
                                 : $"no camera this pass, so the game shows the first {SnowGunPlumeRules.PlumeMaxCount} it meets (once per load)"));
            }
            Census(total, flips);
        }

        /// <summary>The Options toggle onto the plume effect's required flags (SnowGunPlumeRules.PlumeRequired), on the first pass of a load and
        /// on a flip. True when it wrote.</summary>
        private bool ApplySetting(bool setting)
        {
            int on = setting ? 1 : 0;
            if (m_PlumeSettingApplied == on || m_PlumeEffect == Entity.Null || !EntityManager.HasComponent<EffectData>(m_PlumeEffect))
                return false;
            bool load = m_PlumeSettingApplied < 0;
            m_PlumeSettingApplied = on;
            EffectData data = EntityManager.GetComponentData<EffectData>(m_PlumeEffect);   // perf-sync-ok: once per load and on an Options flip, a prefab entity
            data.m_Flags.m_RequiredFlags = (EffectConditionFlags)SnowGunPlumeRules.PlumeRequired(m_PlumeOriginal, setting);
            EntityManager.SetComponentData(m_PlumeEffect, data);   // perf-sync-ok: once per load and on an Options flip
            if (!load)
                Mod.Log.Info($"Plume: Options 'Snow-gun plumes' {(setting ? "on" : "off")}: the plumes {(setting ? "show again on running guns" : "are hidden")}; the gun beacons keep following the lease");
            return true;
        }

        /// <summary>Whether this run's guns run now: the injection's flag, or on a cat track (no injection, no texels) its made-snow model
        /// (CatTrackGunsMakingSnow: building by the air at the track now), the day-mean can-run rule while the injection is off.</summary>
        private bool RunGunsRunning(Entity run)
        {
            if (run == Entity.Null || !m_PrefabRO.TryGetComponent(run, out PrefabRef runRef))
                return false;
            if (runRef.m_Prefab == m_CatTrackPrefab && m_CatTrackPrefab != Entity.Null)
                return m_Catalog.TryGetRow(run, out SkiRunCatalogSystem.RunRow row) && m_Injection.CatTrackGunsMakingSnow(run, row.NodeBottomM, row.NodeTopM);
            m_Injection.TryGetRunGunsRunning(run, out bool running);
            return running;
        }

        /// <summary>One line when a run's plumes go from none to some or back. A run first seen without a plume writes nothing (the census
        /// line counts it).</summary>
        private void NoteRun(Entity run, int on, int guns, bool running)
        {
            bool known = m_RunPlumes.TryGetValue(run, out int before);
            m_RunPlumes[run] = on;
            if (known && (before > 0) == (on > 0))
                return;
            if (!known && on == 0)
                return;
            Mod.Log.Info($"Plume: run {run.Index}:{run.Version} " + (on > 0
                ? $"ON — {on} of {guns} gun(s) plume (guns running; the rest are above the snowmaking temperature)"
                : $"OFF — 0 of {guns} gun(s) plume (" + (running ? "too warm at every gun" : "guns not running: warm, pack at " +
                  $"the stop depth, unbound or no measurement yet") + (ReadSetting() ? "" : "; Options 'Snow-gun plumes' off") + ")"));
        }

        /// <summary>The plume count, when it changed, at most once per CensusWindowS wall-clock seconds (the last value wins).</summary>
        private void Census(int total, int flips)
        {
            if (total != m_LastTotal)
                m_PendingTotal = total;
            if (m_PendingTotal < 0)
                return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - m_LastCensusAt < CensusWindowS)
                return;
            m_LastCensusAt = now;
            Mod.Log.Info($"Plume: census — {m_PendingTotal} gun(s) plume over {m_RunPlumes.Count} run(s) " +
                         $"(was {(m_LastTotal < 0 ? "none counted" : m_LastTotal.ToString())}; {flips} flip(s) this pass)");
            m_LastTotal = m_PendingTotal;
            m_PendingTotal = -1;
        }

        private bool HasPlumeEntry(Entity gunPrefab)
        {
            if (m_PlumeEffect == Entity.Null || !EntityManager.HasBuffer<Effect>(gunPrefab))
                return false;
            var effects = EntityManager.GetBuffer<Effect>(gunPrefab, isReadOnly: true);
            for (int i = 0; i < effects.Length; i++)
            {
                if (effects[i].m_Effect == m_PlumeEffect)
                    return true;
            }
            return false;
        }

        /// <summary>The plume's look (SnowGunPlumeRules.Plume*) onto the plume rows of every gun prefab: scale, intensity and the pitch toward
        /// the aim. Absolute values at every load. One INFO line with what was written.</summary>
        private void WriteLook()
        {
            if (m_PlumeEffect == Entity.Null)
                return;
            Entity[] guns = PrefabLookup.Resolve(m_PrefabSystem, m_PrefabScanQuery, "StaticObjectPrefab", GunNames);
            quaternion pitch = quaternion.RotateX(math.radians(SnowGunPlumeRules.PlumePitchDeg));
            int rows = 0, prefabs = 0;
            for (int g = 0; g < GunNames.Length; g++)
            {
                if (guns[g] == Entity.Null || !EntityManager.HasBuffer<Effect>(guns[g]))
                    continue;
                float b = SnowGunPlumeRules.PlumeBaseScale(GunNames[g]);
                var scale = new float3(b * SnowGunPlumeRules.PlumeWidthShare, b * SnowGunPlumeRules.PlumeHeightShare, b * SnowGunPlumeRules.PlumeWidthShare);
                DynamicBuffer<Effect> buf = EntityManager.GetBuffer<Effect>(guns[g]);   // main-thread ok: once per load, a prefab's buffer
                bool any = false;
                for (int i = 0; i < buf.Length; i++)
                {
                    Effect row = buf[i];
                    if (row.m_Effect != m_PlumeEffect)
                        continue;
                    row.m_Scale = scale;
                    row.m_Intensity = SnowGunPlumeRules.PlumeIntensity;
                    row.m_Rotation = pitch;
                    buf[i] = row;
                    rows++;
                    any = true;
                }
                if (any)
                    prefabs++;
            }
            Mod.Log.Info($"Plume: look written on {rows} plume row(s) of {prefabs} gun prefab(s): scale x/z {SnowGunPlumeRules.PlumeWidthShare:F2}, " +
                         $"y {SnowGunPlumeRules.PlumeHeightShare:F2} of the gun's base (towers and fan 0.6, lances 0.35), intensity " +
                         $"{SnowGunPlumeRules.PlumeIntensity:F2}, pitched {SnowGunPlumeRules.PlumePitchDeg:F0} deg toward the aim");
        }

        // House pattern: a fast PrefabID path with a name-scan fallback. The code tolerates a missing prefab. It caches the result for the session.
        private void Resolve()
        {
            if (m_Resolved)
                return;
            m_Resolved = true;
            Entity[] runs = PrefabLookup.Resolve(m_PrefabSystem, m_PrefabScanQuery, "SurfacePrefab", RunSurfaceNames);
            for (int n = 0; n < RunSurfaceNames.Length; n++)
            {
                string name = RunSurfaceNames[n];
                Entity e = runs[n];
                if (e == Entity.Null)
                {
                    Mod.Log.Info($"Plume: run surface prefab '{name}' not found (tolerated)");
                    continue;
                }
                m_RunPrefabs.Add(e);
                if (name == SkiCatalog.Names.RunCatTrack)
                    m_CatTrackPrefab = e;
            }
            PrefabLookup.ResolveInto(m_PrefabSystem, m_PrefabScanQuery, "StaticObjectPrefab", GunNames, m_GunPrefabs, "Plume: gun prefab");
            m_PlumeEffect = PrefabLookup.Resolve(m_PrefabSystem, m_PrefabScanQuery, "EffectPrefab", PlumeEffectName);
            // Read before this system ever writes it (once per session): the authored conditions, Disaster
            if (m_PlumeEffect != Entity.Null && EntityManager.HasComponent<EffectData>(m_PlumeEffect))
                m_PlumeOriginal = (int)EntityManager.GetComponentData<EffectData>(m_PlumeEffect).m_Flags.m_RequiredFlags;
        }

        private void Fail(Exception e, string where)
        {
            m_Disabled = true;
            m_Error.Fail(nameof(SkiSnowGunPlumeSystem), $" {where} — snow-gun plumes frozen until the next game load (a plume's lease ends " +
                                                         $"{SnowGunPlumeRules.PlumeLeaseFrames} sim frames after its last renewal; the game drops " +
                                                         "it at its next re-check). Please report this stack", e);
        }
    }
}
