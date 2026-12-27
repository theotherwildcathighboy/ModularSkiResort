// When a sign is deleted, its runs (run areas and trails) whose lifts join another sign move there with them. Our own code deletes the
// rest. Runs carry no Owner and the sign has no SubArea buffer, so vanilla's delete cascades ignore the relation: SkiRunBinding.m_Gate is the link.
// The system runs at Modification2, anchored BEFORE SkiGladeCleanupSystem so the glade cleanup sees the deleted runs the same frame (Mod.cs).
// Only Deleted triggers it, not Destroyed: a disaster keeps the sign, so its runs stay bound.
// An exception must not switch the cascade off (degraded mode stays "runs go with their sign"). The ownership sweep reports runs
// orphaned while the cascade is disabled. It never deletes them on an inferred event. One log line per deleted sign, so silence is impossible.
// Engine notes: EngineNotes/SkiRunGateCascadeSystem.md

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRunGateCascadeSystem : GameSystemBase
    {
        private static class Tuning
        {
            /// <summary>Deleted runs named individually per sign line. Beyond this only the count is written.</summary>
            public const int LogRunLabelsMax = 4;
        }

        private SkiRunOwnershipSystem m_Ownership;
        private TrailSystem m_Trails;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private ResortStarSystem m_Stars;
        private SkiRunBindTriggerSystem m_BindTrigger;   // the names of the signs
        private PrefabSystem m_PrefabSystem;

        private EntityQuery m_DeletedGates;
        private EntityQuery m_BoundRuns;

        // Scratch, reused every use
        private readonly HashSet<Entity> m_DeletedSigns = new HashSet<Entity>();
        private readonly List<Entity> m_RunsAtStake = new List<Entity>();
        private readonly Dictionary<Entity, List<Entity>> m_Staying = new Dictionary<Entity, List<Entity>>();   // sign left -> the runs it takes

        // Per-load state, reset at OnGameLoadingComplete
        private bool m_Armed;
        private bool m_Disabled;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Stars = World.GetOrCreateSystemManaged<ResortStarSystem>();
            m_BindTrigger = World.GetOrCreateSystemManaged<SkiRunBindTriggerSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();

            m_DeletedGates = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            m_BoundRuns = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<SkiRunBinding>(),
                },
                // A run area or a trail. A 1.0.6 husk (SkiRunBinding and neither) is TrailConvertSystem.RemoveHusks's to remove, never a cascade's.
                Any = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    ComponentType.ReadOnly<SkiTrail>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            CreateConfirm();

            Mod.Log.Info($"{nameof(SkiRunGateCascadeSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Armed = false;
            m_Disabled = false;
            m_DeletedSigns.Clear();

            // Game mode only: runs are bound only by the Game-mode ownership system
            if (mode != GameMode.Game)
                return;

            m_Armed = true;
            WrapBulldozeConfirm();
            SkiLog.Armed("RunCascade", "RunCascade: ARMED — Modification2 before glade cleanup: a Deleted " +
                         "(non-Temp) Ski Area Welcome Sign deletes every run whose SkiRunBinding " +
                         "points at it, but for the runs whose lifts join another sign and move there (plain Deleted, the vanilla owner-cascade shape, no refund), " +
                         "so its member trees go in the same frame and its border props at " +
                         "Modification4B; not on Destroyed (a disaster keeps the sign, D5); gated " +
                         "per frame on the ownership prefab sets (not on the sweep's state); idle " +
                         "cost one IsEmptyIgnoreFilter per frame; one line per deleted sign; " +
                         $"LogRunLabelsMax={Tuning.LogRunLabelsMax}");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRunGateCascadeSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;
                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;
                if (!m_Ownership.PrefabSetsReady)
                    return;                      // pre-import: no sign prefab, nothing bound

                if (m_DeletedGates.IsEmptyIgnoreFilter)
                    return;

                CollectDeletedSigns();
                if (m_DeletedSigns.Count == 0)
                    return;                      // some other building was deleted

                foreach (Entity sign in m_DeletedSigns)
                    m_BindTrigger.SignGone(sign);
                m_Stars.SignsGone(m_DeletedSigns);
                MoveWithLifts();
                Cascade();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiRunGateCascadeSystem), " — run cascade disabled until the next game load: a sign deleted meanwhile " +
                                                              "leaves its runs as paid orphans (kept, re-link free), never deleted", e);
            }
        }

        /// <summary>Fills m_DeletedSigns with this frame's Deleted, non-Temp buildings whose prefab is the sign. ToEntityArray and
        /// ToComponentDataArray of the same unfiltered query walk the same chunks in the same order, so index i matches.</summary>
        private void CollectDeletedSigns()
        {
            m_DeletedSigns.Clear();
            using (var entities = m_DeletedGates.ToEntityArray(Allocator.Temp))
            using (var prefabRefs = m_DeletedGates.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                int n = Math.Min(entities.Length, prefabRefs.Length);
                for (int i = 0; i < n; i++)
                {
                    if (m_Ownership.IsGatePrefab(prefabRefs[i].m_Prefab))
                        m_DeletedSigns.Add(entities[i]);
                }
            }
        }

        /// <summary>The runs bound to <paramref name="signs"/> that a player sees. A hidden old area (converted: its trails stand for it) is left
        /// out: it goes with its trails.</summary>
        private void CollectRunsAtStake(HashSet<Entity> signs)
        {
            m_RunsAtStake.Clear();
            if (m_BoundRuns.IsEmptyIgnoreFilter)
                return;
            using (var entities = m_BoundRuns.ToEntityArray(Allocator.Temp))
            using (var bindings = m_BoundRuns.ToComponentDataArray<SkiRunBinding>(Allocator.Temp))
            {
                int n = Math.Min(entities.Length, bindings.Length);
                for (int i = 0; i < n; i++)
                {
                    if (signs.Contains(bindings[i].m_Gate) && !m_Trails.IsShadowedArea(entities[i]))
                        m_RunsAtStake.Add(entities[i]);
                }
            }
        }

        /// <summary>Before the delete: the runs whose lifts join a remaining sign are bound to it, so the cascade no longer finds them. The lifts
        /// need no write, they link live to the nearest sign. Nothing with Delete all: its runs carry Deleted and no sign is left.</summary>
        private void MoveWithLifts()
        {
            CollectRunsAtStake(m_DeletedSigns);
            m_Attractiveness.RunsThatStay(m_DeletedSigns, m_RunsAtStake, m_Staying);
            foreach (KeyValuePair<Entity, List<Entity>> pair in m_Staying)
            {
                int moved = m_Trails.MoveToSign(pair.Value, pair.Key);
                if (moved == 0)
                    continue;
                m_Attractiveness.NoteRunsMoved(pair.Key);
                Mod.Log.Info($"RunCascade: {moved} run(s) of a deleted sign moved with their lifts to sign {Label(pair.Key)}");
            }
            m_Staying.Clear();
        }

        /// <summary>Collect the bound runs first, mutate after (structural changes invalidate chunks), then one line per sign.</summary>
        private void Cascade()
        {
            var runs = new NativeList<Entity>(16, Allocator.Temp);
            var runSigns = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                if (!m_BoundRuns.IsEmptyIgnoreFilter)
                {
                    using (var entities = m_BoundRuns.ToEntityArray(Allocator.Temp))
                    using (var bindings = m_BoundRuns.ToComponentDataArray<SkiRunBinding>(Allocator.Temp))
                    {
                        int n = Math.Min(entities.Length, bindings.Length);
                        for (int i = 0; i < n; i++)
                        {
                            Entity gate = bindings[i].m_Gate;
                            if (gate != Entity.Null && m_DeletedSigns.Contains(gate))
                            {
                                runs.Add(entities[i]);
                                runSigns.Add(gate);
                            }
                        }
                    }
                }

                var lines = new List<string>(m_DeletedSigns.Count);
                foreach (Entity sign in m_DeletedSigns)
                    lines.Add(SignLine(sign, runs, runSigns));

                // Trails: the riders seam first (TrailSystem.ReleaseRidersOn, the removal policy), then the same plain Deleted tag (the
                // NameSystem drops a typed name on Deleted; never DestroyEntity, gate TRAILDEL), then TrailSystem's caches move on.
                var trails = new NativeList<Entity>(4, Allocator.Temp);
                try
                {
                    for (int i = 0; i < runs.Length; i++)
                    {
                        if (EntityManager.HasComponent<SkiTrail>(runs[i]))
                            trails.Add(runs[i]);
                    }
                    if (trails.Length > 0)
                        m_Trails.ReleaseRidersOn(trails.AsArray(), "sign deleted");
                    RunAreaEmit.DeleteLikeOwnerCascade(EntityManager, runs);
                    m_Trails.NoteDeletedElsewhere(trails.Length, "the sign cascade");
                }
                finally
                {
                    trails.Dispose();
                }

                for (int i = 0; i < lines.Count; i++)
                    Mod.Log.Info($"RunCascade: {lines[i]}");
            }
            finally
            {
                runs.Dispose();
                runSigns.Dispose();
                m_DeletedSigns.Clear();
            }
        }

        private string SignLine(Entity sign, NativeList<Entity> runs, NativeList<Entity> runSigns)
        {
            int count = 0;
            for (int i = 0; i < runSigns.Length; i++)
            {
                if (runSigns[i] == sign)
                    count++;
            }
            var sb = new StringBuilder(160);
            sb.Append("sign ").Append(Label(sign)).Append(" deleted — ")
              .Append(count).Append(" bound run(s) deleted");
            if (count > 0 && count <= Tuning.LogRunLabelsMax)
            {
                sb.Append(" [");
                bool first = true;
                for (int i = 0; i < runs.Length; i++)
                {
                    if (runSigns[i] != sign)
                        continue;
                    if (!first)
                        sb.Append(", ");
                    first = false;
                    sb.Append(Label(runs[i]));
                }
                sb.Append(']');
            }
            sb.Append(" (plain Deleted, no refund)");
            return sb.ToString();
        }

        private string Label(Entity e)
        {
            string name = "?";
            if (EntityManager.HasComponent<PrefabRef>(e))
                name = m_PrefabSystem.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab);
            else if (EntityManager.HasComponent<SkiTrail>(e))
                name = "trail";
            return $"{name} {e.Index}:{e.Version}";
        }
    }
}
