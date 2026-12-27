// The avalanche moment : when a slide releases (SkiHazardSystem.Slide: the dice path and the
// bridge's forced slide), a powder cloud bursts along the slide path, from the start zone down to the runout, staggered so it runs
// downhill, then fades. The debris strip appears as before. The plan is AvalancheCloudRules (pure); the prefabs are AvalancheCloudAsset.
//   Owner      one entity per cloud point: PrefabRef (a cloud carrier: a code-made TransformPrefab whose EffectSource row is our
//              EffectPrefab on a vanilla VFX graph), Game.Objects.Transform, the EnabledEffect buffer, Game.Effects.EffectInstance and the
//              EffectsUpdated tag. No Object, no Static, no CullingInfo, no EditorContainer, no Owner: EffectControlSystem treats it as a
//              static effect owner that is not an object (EffectControlSystem.cs:121, :193-240) and the effect search tree keeps it
//              (Effects/SearchSystem.cs:295-311). EffectInstance keeps it out of every save (SerializerSystem.cs:203-211 excludes it), so
//              nothing of the cloud is ever saved. EditorContainer is not used: EditorGizmoSystem reads CullingInfo unguarded for every
//              EditorContainer entity without Owner (EditorGizmoSystem.cs:526-534, :350-353).
//   Life       created in GameSimulation with EffectsUpdated: the next frame's MainLoop (RenderingSystem's PreCulling: EffectControlSystem,
//              ModificationEnd: the effect SearchSystem) turns it on before the Cleanup strips the tag (SimulationSystem runs in
//              LateUpdate, SystemOrder.cs:74; the plume pattern, EngineNotes/SkiSnowGunPlumeSystem.md). Deleted the same way: the
//              EffectControlSystem sees Deleted and drops the VFX instance, then the Cleanup destroys the entity.
//   Clock      simulation frames; paused = nothing spawns or ends and the VFX freezes too (playRate 0, VFXSystem.cs:268).
//   Options    "Mountain hazards" and "Avalanches": off = no new cloud, and the burning ones end at the next update.
//   Caps       one set per slide and per trail at a time, MaxSetsPerFrame new sets a simulation frame, MaxLiveSets at once (AvalancheCloudRules).
// Logs: one line per load (ARMED / inert, with the registration report), one Measurement-diagnostics line per slide ("Hazard [cloud]
// N points, effect <name>" or why there is none), "!!!" once on a throw (then off until the next load: the burning points are deleted).
// Engine notes: EngineNotes/SkiAvalancheCloudSystem.md

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiAvalancheCloudSystem : GameSystemBase
    {
        internal const int UpdateFrames = 4;

        internal static SkiAvalancheCloudSystem Current { get; private set; }

        // Bridge look-test knob (memory only; play never changes it). RumbleOn: the one sound per slide. One graph (AvalancheCloudRules
        // .Graph), so there is no graph A/B knob.
        internal static bool RumbleOn = true;
        internal static string LastSummary = "none this session";

        internal struct Puff
        {
            public float3 At;
            public quaternion Turn;
        }

        /// <summary>Set by SkiHazardSystem around one release: the mouth of the cannon that fires for it. The cloud gets one more point there.</summary>
        internal Puff? Mouth;

        private struct Burn
        {
            public Entity Carrier, Owner;
            public float3 Position;
            public quaternion Rotation;
            public uint Due, End;
            public bool Done, Rumble;
        }

        private sealed class CloudSet
        {
            public Entity Trail;
            public string Name;
            public int Points;
            public float3[] Path;   // the cloud's own wind blows down it (SkiAvalancheCloudWindSystem)
            public float ReachM;    // AvalancheCloudRules.BigReachM for a large slide, else 0
            public float Pitch;     // of its rumble
            public readonly List<Burn> Burns = new List<Burn>(8);
        }

        private PrefabSystem m_Prefabs;
        private SimulationSystem m_Simulation;
        private EntityQuery m_EffectPrefabQuery;
        private EntityArchetype m_OwnerArchetype;
        private readonly List<CloudSet> m_Sets = new List<CloudSet>(AvalancheCloudRules.MaxLiveSets);
        private bool m_Armed, m_Disabled, m_RegisterTried;
        private string m_RegisterReport = "not tried";
        private uint m_SetsFrame;
        private int m_SetsThisFrame, m_Clouds, m_Refused, m_PointsSpawned;
        private int m_ReachFrame = -1;   // the drawn frame m_ReachM belongs to
        private float m_ReachM;

        /// <summary>Changes whenever a cloud set starts or ends (SkiAvalancheCloudWindSystem rebuilds its field on a change).</summary>
        internal int Revision { get; private set; }

        /// <summary>The pace of the burning clouds, kept after the last one so its puffs fade evenly (SkiAvalancheCloudWindSystem gives it to
        /// the graph). Memory only.</summary>
        internal float GraphPace { get; private set; } = 1f;

        /// <summary>The pace of a slide that releases now (AvalancheCloudRules.Pace). While a cloud burns, a new slide takes that cloud's
        /// pace: all clouds share one graph, and its rate never changes in the middle of a cloud. A look only.</summary>
        internal float SlidePace() =>
            m_Sets.Count > 0 ? GraphPace : AvalancheCloudRules.Pace(m_Simulation.smoothSpeed, m_Simulation.selectedSpeed);

        /// <summary>One more slide would get its cloud now.</summary>
        internal bool HasRoom => m_Sets.Count < AvalancheCloudRules.MaxLiveSets;

        /// <summary>The paths of the burning cloud sets (main thread).</summary>
        internal void LivePaths(List<float3[]> into)
        {
            into.Clear();
            foreach (CloudSet set in m_Sets)
                if (set.Path != null)
                    into.Add(set.Path);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_EffectPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<EffectData>(), ComponentType.ReadOnly<PrefabData>());
            m_OwnerArchetype = EntityManager.CreateArchetype(
                ComponentType.ReadWrite<PrefabRef>(),
                ComponentType.ReadWrite<Game.Objects.Transform>(),
                ComponentType.ReadWrite<Game.Effects.EnabledEffect>(),
                ComponentType.ReadWrite<Game.Effects.EffectInstance>(),   // never saved (SerializerSystem.cs:203-211)
                ComponentType.ReadWrite<EffectsUpdated>());
            Current = this;
            Mod.Log.Info($"{nameof(SkiAvalancheCloudSystem)} created");
        }

        protected override void OnDestroy()
        {
            if (Current == this)
                Current = null;
            base.OnDestroy();
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => UpdateFrames;

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (m_RegisterTried && AvalancheCloudAsset.Carrier(m_Prefabs) != Entity.Null)
                return;
            m_RegisterTried = true;
            try
            {
                bool ok = AvalancheCloudAsset.Register(m_Prefabs, m_EffectPrefabQuery, out m_RegisterReport);
                Mod.Log.Info($"Hazard [cloud] prefabs: {m_RegisterReport}{(ok ? "" : " (no default cloud: slides stay without one)")}");
            }
            catch (Exception e)
            {
                m_RegisterReport = "threw: " + e.Message;
                Mod.Log.Error($"!!! Hazard [cloud] prefab registration threw; slides stay without a cloud this session:\n{e}");
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Sets.Clear();   // the load cleared every entity (ClearSystem); nothing of ours was saved
            GraphPace = 1f;
            Revision++;
            m_Disabled = false;
            m_SetsThisFrame = m_Clouds = m_Refused = m_PointsSpawned = 0;
            m_Armed = mode == GameMode.Game;
            if (!m_Armed)
                return;
            bool cloud = AvalancheCloudAsset.Carrier(m_Prefabs) != Entity.Null;
            bool rumble = AvalancheCloudAsset.RumbleCarrier(m_Prefabs) != Entity.Null;
            SkiLog.Armed("Hazard [cloud]", cloud
                ? $"Hazard [cloud] ARMED: cloud {AvalancheCloudRules.Graph} (scale {AvalancheCloudRules.BaseScale:F2}) registered, rumble " +
                  $"{(rumble ? "on" : "missing")}; a slide shows {AvalancheCloudRules.MinPoints}-" +
                  $"{AvalancheCloudRules.MaxPoints} points (up to {AvalancheCloudRules.MaxBigPoints} from size {AvalancheSizeRules.Large} on) over {AvalancheCloudRules.StaggerMinS:F0}-{AvalancheCloudRules.StaggerMaxS:F0} s, " +
                  $"each {AvalancheCloudRules.LifeTopS:F0}-{AvalancheCloudRules.LifeMaxS:F0} s; at most {AvalancheCloudRules.MaxLiveSets} " +
                  $"clouds at once, {AvalancheCloudRules.MaxSetsPerFrame} new a frame; never saved"
                : $"Hazard [cloud] inert: no cloud prefab registered ({m_RegisterReport})");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiAvalancheCloudSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Armed || m_Sets.Count == 0)
                return;
            try
            {
                if (!SkiResortSettings.MountainHazardsOn || !SkiResortSettings.AvalanchesOn)
                {
                    EndAll("an option was switched off");
                    return;
                }
                Step(m_Simulation.frameIndex);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! Hazard [cloud] threw; clouds are off until the next load:\n{e}");
                try
                {
                    EndAll("the system stopped");
                }
                catch (Exception)
                {
                    // the load clears the entities anyway
                }
            }
        }

        /// <summary>Spawns the points whose start came, ends the points whose life ran out, drops finished sets.</summary>
        private void Step(uint now)
        {
            for (int s = m_Sets.Count - 1; s >= 0; s--)
            {
                CloudSet set = m_Sets[s];
                bool open = false;
                for (int i = 0; i < set.Burns.Count; i++)
                {
                    Burn b = set.Burns[i];
                    if (b.Done)
                        continue;
                    if (b.Owner == Entity.Null && (int)(now - b.Due) >= 0)
                    {
                        Reach(set.ReachM);
                        if (b.Rumble)
                            AvalancheCloudAsset.TuneRumble(set.Pitch);
                        b.Owner = Spawn(b.Carrier, b.Position, b.Rotation);
                        m_PointsSpawned++;
                    }
                    if (b.Owner != Entity.Null && (int)(now - b.End) >= 0)
                    {
                        End(b.Owner);
                        b.Done = true;
                    }
                    set.Burns[i] = b;
                    open |= !b.Done;
                }
                if (!open)
                {
                    m_Sets.RemoveAt(s);
                    Revision++;
                }
            }
        }

        /// <summary>Sets how far away the points of this drawn frame show, before one is made. The game reads it at the next drawn frame, so
        /// among the points of one frame the farthest wins: a small slide's point then shows from farther away once.</summary>
        private void Reach(float reachM)
        {
            int frame = UnityEngine.Time.frameCount;
            if (m_ReachFrame == frame && reachM <= m_ReachM)
                return;
            m_ReachFrame = frame;
            m_ReachM = reachM;
            AvalancheCloudAsset.SetReach(m_Prefabs, EntityManager, reachM);
        }

        /// <summary>Whether a set with more than MaxPoints burns: a second large slide then takes the plain count, so the live points stay
        /// within CloudMaxCount.</summary>
        private bool BigLive()
        {
            foreach (CloudSet set in m_Sets)
                if (set.Points > AvalancheCloudRules.MaxPoints)
                    return true;
            return false;
        }

        private Entity Spawn(Entity carrier, float3 pos, quaternion rot)
        {
            using (var created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_OwnerArchetype, created);
                Entity e = created[0];
                EntityManager.SetComponentData(e, new PrefabRef(carrier));
                EntityManager.SetComponentData(e, new Game.Objects.Transform(pos, rot));
                return e;
            }
        }

        private void End(Entity owner)
        {
            if (owner != Entity.Null && EntityManager.Exists(owner) && !EntityManager.HasComponent<Deleted>(owner))
                EntityManager.AddComponent<Deleted>(owner);
        }

        private void EndAll(string why)
        {
            int n = 0;
            foreach (CloudSet set in m_Sets)
            {
                foreach (Burn b in set.Burns)
                {
                    if (!b.Done && b.Owner != Entity.Null)
                    {
                        End(b.Owner);
                        n++;
                    }
                }
            }
            if (m_Sets.Count > 0 && SkiResortSettings.DiagnosticsOn)
                Mod.Log.Info($"Hazard [cloud] {m_Sets.Count} cloud(s) ended early ({n} point(s)): {why}");
            m_Sets.Clear();
            Revision++;
        }

        private bool TrailLive(Entity trail)
        {
            foreach (CloudSet set in m_Sets)
                if (set.Trail == trail)
                    return true;
            return false;
        }

        /// <summary>A slide released on <paramref name="trail"/> (SkiHazardSystem.Slide, main thread, simulation phase). <paramref name="path"/>:
        /// the start zone, then the runout polyline, with terrain heights. Plans and queues the cloud (or says why not); the first point
        /// starts at the next update. <paramref name="slide"/> gives the size and the width (a large slide takes more points and shows
        /// from farther away), <paramref name="pace"/> is the slide's (SlidePace). Returns the summary (also the diagnostics line and the bridge's reply).</summary>
        internal string Request(Entity trail, string name, float3[] path, in SkiTrailSlide slide, float pace)
        {
            uint now = m_Simulation.frameIndex;
            if (m_SetsFrame != now)
            {
                m_SetsFrame = now;
                m_SetsThisFrame = 0;
            }
            float pathM = AvalancheCloudRules.PathLength(path);
            string notReady = m_Disabled || !m_Armed ? (m_Disabled ? "the cloud system stopped this load" : "not in a game")
                : AvalancheCloudAsset.NotReady(m_Prefabs, EntityManager);
            CloudAdmit admit = AvalancheCloudRules.Admit(SkiResortSettings.MountainHazardsOn, SkiResortSettings.AvalanchesOn, notReady == null,
                                                         pathM, TrailLive(trail), m_SetsThisFrame, m_Sets.Count);
            string summary;
            if (admit != CloudAdmit.Yes)
            {
                m_Refused++;
                summary = $"\"{name}\": no cloud ({Why(admit, notReady)})";
            }
            else
            {
                float bigM = AvalancheCloudRules.BigWidthM(slide.m_Size, slide.HalfWidthM);
                CloudPoint[] pts = AvalancheCloudRules.Plan(path, BigLive() ? 0f : bigM, m_Sets.Count > 0 ? GraphPace : pace);
                if (m_Sets.Count == 0)
                    GraphPace = pace;
                Entity carrier = AvalancheCloudAsset.Carrier(m_Prefabs);
                Entity rumble = RumbleOn ? AvalancheCloudAsset.RumbleCarrier(m_Prefabs) : Entity.Null;
                var set = new CloudSet
                {
                    Trail = trail, Name = name, Points = pts.Length, Path = (float3[])path.Clone(), ReachM = bigM > 0f ? AvalancheCloudRules.BigReachM : 0f,
                    Pitch = AvalancheCloudRules.RumblePitch(slide.m_Size),
                };
                uint start = now + 1;
                if (Mouth.HasValue)
                {
                    set.Burns.Add(new Burn
                    {
                        Carrier = carrier, Position = Mouth.Value.At, Rotation = Mouth.Value.Turn, Due = start,
                        End = start + (uint)math.round(AvalancheCloudRules.LifeTopS * AvalancheCloudRules.FramesPerSecond * GraphPace),
                    });
                    start += (uint)AvalancheCloudRules.MouthLead(GraphPace);
                }
                foreach (CloudPoint p in pts)
                {
                    var b = new Burn
                    {
                        Carrier = carrier, Position = p.Position, Rotation = quaternion.RotateY(p.YawRad),
                        Due = start + (uint)p.DelayFrames, End = start + (uint)(p.DelayFrames + p.LifeFrames),
                    };
                    set.Burns.Add(b);
                    if (p.Rumble && rumble != Entity.Null)
                    {
                        b.Carrier = rumble;
                        b.Rumble = true;
                        set.Burns.Add(b);
                    }
                }
                m_Sets.Add(set);
                Revision++;
                m_SetsThisFrame++;
                m_Clouds++;
                float staggerS = AvalancheCloudRules.StaggerS(pathM), lifeS = AvalancheCloudRules.LifeS(pathM);
                summary = $"\"{name}\": size {slide.m_Size}, {pts.Length} points, effect {AvalancheCloudRules.Graph} (scale " +
                          $"{AvalancheCloudRules.BaseScale:F2}), stagger {staggerS:F1} s, life {AvalancheCloudRules.LifeTopS:F0}-{lifeS:F1} s (start zone to runout), path {pathM:F0} m, pace {GraphPace:F2}, " +
                          $"rumble {(rumble != Entity.Null ? "on" : "off")}; {m_Sets.Count} cloud(s) burning";
                if (SkiResortSettings.DiagnosticsOn)
                {
                    // where the points stand and which way the cloud's own wind blows (AvalancheCloudRules.WindField)
                    float2 down = AvalancheCloudRules.DownhillDir(path);
                    var sb = new System.Text.StringBuilder();
                    foreach (CloudPoint p in pts)
                        sb.Append(sb.Length > 0 ? " " : "").Append($"({p.Position.x:F0}, {p.Position.y:F0}, {p.Position.z:F0}) yaw {math.degrees(p.YawRad):F0}");
                    Mod.Log.Info($"Hazard [cloud] \"{name}\" points {sb}; drift ({down.x:F2}, {down.y:F2}) x {AvalancheCloudRules.DriftWind:F1}");
                }
            }
            LastSummary = summary;
            if (SkiResortSettings.DiagnosticsOn)
                Mod.Log.Info("Hazard [cloud] " + summary);
            return summary;
        }

        private static string Why(CloudAdmit a, string notReady)
        {
            switch (a)
            {
                case CloudAdmit.OptionsOff: return "\"Mountain hazards\" or \"Avalanches\" is off";
                case CloudAdmit.NotReady: return notReady ?? "not ready";
                case CloudAdmit.NoPath: return $"a slide path under {AvalancheCloudRules.MinCloudM:F0} m";
                case CloudAdmit.TrailLive: return "this trail's cloud still burns";
                case CloudAdmit.FrameCap: return $"{AvalancheCloudRules.MaxSetsPerFrame} clouds started this frame already";
                case CloudAdmit.LiveCap: return $"{AvalancheCloudRules.MaxLiveSets} clouds burn already";
                default: return a.ToString();
            }
        }

        /// <summary>Bridge read: the burning sets and the counters.</summary>
        internal string Census()
        {
            int pending = 0, live = 0;
            foreach (CloudSet set in m_Sets)
                foreach (Burn b in set.Burns)
                {
                    if (b.Done)
                        continue;
                    if (b.Owner == Entity.Null)
                        pending++;
                    else
                        live++;
                }
            return $"armed {m_Armed}, disabled {m_Disabled}, sets {m_Sets.Count}, points live {live} pending {pending}; clouds {m_Clouds}, " +
                   $"refused {m_Refused}, points spawned {m_PointsSpawned}; graph {AvalancheCloudRules.Graph}, rumble {RumbleOn}; " +
                   $"prefabs: {m_RegisterReport}";
        }
    }
}
