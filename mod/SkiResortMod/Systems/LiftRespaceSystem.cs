// LiftRespaceSystem - a saved lift keeps the carriers its sections got when they were placed. A load does not re-place net
// sub-objects: Game.Serialization.SubObjectSystem.cs:36-60 (1.7.0f1) only refills each owner's SubObject buffer from the saved Owner
// components, and Game.Objects.SubObjectSystem re-places an owner's sub-objects only for Updated / Deleted owners or a
// {Event, SubObjectsUpdated} entity (query :4116-4131). So after the fixed-grip spacing went from 8 m to 11 m (1.1), every section of an
// older save would keep its 7-per-60 m chairs until the player redid that section, and a half-redone line would ride dense and sparse
// stretches around its loop.
// Once per load (Game mode) this system compares each lift section's carriers with what its line prefab places now: the sum over
// the prefab's EvenSpacing rows of SkiCatalog.EvenSpacingCount(plan length, row spacing) (SubObjectSystem.cs:1798-1812: n =
// (int)(L_xz / max(1, s) - 0.5) per row; NetInitializeSystem.cs:1110-1119 puts m_Spacing into the row's m_Position.z). A section that
// differs (LiftPitchRules.NeedsRespace) gets one {Event, SubObjectsUpdated} entity, the LiftParkSystem path: SubObjectSystem collects
// its old sub-objects by prefab (FillOldSubObjectsBuffer :1224-1246), re-places the rows and re-uses old ones by align index
// (FindOldSubObject :3478-3520), and deletes the ones left over (RemoveUnusedOldSubObjects :1282-1300). No doubled and no orphan
// carrier: the engine's own reconcile. Riders on a deleted carrier take the CarrierDeleted custody row (as at a section edit); the
// chair mover rebuilds and spaces every loop evenly. The next load finds every section matching and tags nothing: one-time without a
// saved field. The census (LiftCensusSystem) asks Explains so the deleted carriers do not read as "removed by another tool".
// Scheduling (load-bearing, as LiftParkSystem): UpdateAt UIUpdate, so EndFrameBarrier.CreateCommandBuffer is allowed
// (SafeCommandBufferSystem.cs:16-23); SubObjectSystem consumes the events at the next Modification2B. No anchor to a vanilla system.
// Logs: one line per load (what it re-placed, or that nothing needed it); one "!!!" line on an exception, then off until the next load.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftRespaceSystem : GameSystemBase
    {
        /// <summary>Update frames after the emission during which the census reads a carrier deleted from a re-placed section as
        /// this re-place (Explains). SubObjectSystem acts on the next frame; the margin covers a slow load frame.</summary>
        internal const int ExplainFrames = 600;
        /// <summary>At most this many sections re-placed per load (a guard; a big resort has a few hundred lift sections).</summary>
        internal const int MaxSectionsPerLoad = 8192;

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private EndFrameBarrier m_EndFrameBarrier;
        private EntityArchetype m_EventArchetype;
        private EntityQuery m_EdgeQuery;
        private bool m_Pending, m_Disabled, m_ErrorLogged;
        private bool m_Checked;   // this load's comparison ran (or gave up); false from the preload on
        private int m_WaitFrames, m_SinceEmit = int.MaxValue;
        private readonly HashSet<Entity> m_Respaced = new HashSet<Entity>();
        private readonly Dictionary<Entity, EvenRows> m_RowsOf = new Dictionary<Entity, EvenRows>();

        /// <summary>One line prefab's EvenSpacing rows: their prefabs and spacings (m_Position.z).</summary>
        private sealed class EvenRows
        {
            public readonly HashSet<Entity> Prefabs = new HashSet<Entity>();
            public readonly List<float> Spacings = new List<float>();
        }

        /// <summary>Sections re-placed this load (dev / log).</summary>
        internal int SectionsRespaced => m_Respaced.Count;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_EventArchetype = EntityManager.CreateArchetype(
                ComponentType.ReadWrite<Game.Common.Event>(),
                ComponentType.ReadWrite<SubObjectsUpdated>());
            m_EdgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Net.Edge>(),
                    ComponentType.ReadOnly<Curve>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Game.Objects.SubObject>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            Mod.Log.Info($"{nameof(LiftRespaceSystem)} created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Checked = false;   // the chair mover's spacing check waits for this load's comparison (Settling)
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Pending = mode == GameMode.Game;
            m_Checked = !m_Pending;
            m_Disabled = false;
            m_WaitFrames = 0;
            m_SinceEmit = int.MaxValue;
            m_Respaced.Clear();
            m_RowsOf.Clear();
        }

        /// <summary>True until this load's comparison ran and the engine had ExplainFrames to delete what it re-placed: a loop's carrier count
        /// read now may still be the save's (LiftPitchRules.SpacingWarnDue). A disabled system has settled (nothing more comes).</summary>
        internal bool Settling => !m_Disabled && (!m_Checked || m_SinceEmit <= ExplainFrames);

        /// <summary>True while a carrier of <paramref name="edge"/> deleted now is this system's re-place (ExplainFrames after it).</summary>
        internal bool Explains(Entity edge) => m_SinceEmit <= ExplainFrames && m_Respaced.Contains(edge);

        /// <summary>The sections re-placed this load while Explains holds (empty otherwise).</summary>
        internal IEnumerable<Entity> ExplainedEdges => m_SinceEmit <= ExplainFrames ? m_Respaced : (IEnumerable<Entity>)Array.Empty<Entity>();

        protected override void OnUpdate()
        {
            if (m_SinceEmit < int.MaxValue)
                m_SinceEmit++;
            if (!m_Pending || m_Disabled)
                return;
            try
            {
                // The line prefabs resolve with the prefab catalog; a load where they never do (the mod's assets missing) gives up.
                List<(Entity Prefab, LiftTypeDef Def)> lines = LoopLines();
                if (lines.Count == 0)
                {
                    if (++m_WaitFrames < ExplainFrames)
                        return;
                    m_Pending = false;
                    m_Checked = true;
                    Mod.Log.Info("Lift [respace]: no lift line prefab with spaced carriers found this load; nothing to check");
                    return;
                }
                m_Pending = false;
                Respace(lines);
                m_Checked = true;
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Pending = false;
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(LiftRespaceSystem)} EXCEPTION - saved lift sections keep their carriers as saved until " +
                                  $"they are redrawn. Please report this stack:\n{e}");
                }
            }
        }

        /// <summary>The found line prefabs of Loop types with spaced carriers (SpacingM > 0).</summary>
        private List<(Entity, LiftTypeDef)> LoopLines()
        {
            var lines = new List<(Entity, LiftTypeDef)>(4);
            foreach (LiftTypeDef def in SkiCatalog.Lifts)
            {
                if (def.Mover != MoverKind.Loop || !(def.SpacingM > 0f))
                    continue;
                Entity prefab = m_PrefabCatalog.LineEntity(def);
                if (prefab != Entity.Null && EvenRowsOf(prefab).Spacings.Count > 0)
                    lines.Add((prefab, def));
            }
            return lines;
        }

        /// <summary>The prefab's EvenSpacing sub-object rows (cached per load).</summary>
        private EvenRows EvenRowsOf(Entity linePrefab)
        {
            if (m_RowsOf.TryGetValue(linePrefab, out EvenRows rows))
                return rows;
            rows = new EvenRows();
            if (EntityManager.TryGetBuffer(linePrefab, isReadOnly: true, out DynamicBuffer<Game.Prefabs.SubObject> buffer))
            {
                for (int i = 0; i < buffer.Length; i++)
                {
                    Game.Prefabs.SubObject row = buffer[i];
                    if ((row.m_Flags & Game.Prefabs.SubObjectFlags.EvenSpacing) == 0 || row.m_Prefab == Entity.Null)
                        continue;
                    rows.Prefabs.Add(row.m_Prefab);
                    rows.Spacings.Add(row.m_Position.z);
                }
            }
            m_RowsOf[linePrefab] = rows;
            return rows;
        }

        private void Respace(List<(Entity Prefab, LiftTypeDef Def)> lines)
        {
            var byPrefab = new Dictionary<Entity, LiftTypeDef>(lines.Count);
            foreach (var l in lines)
                byPrefab[l.Prefab] = l.Def;
            int checkedSections = 0, before = 0, after = 0;
            var perType = new Dictionary<string, int>();
            EntityCommandBuffer ecb = default;
            bool any = false;
            using (NativeArray<Entity> edges = m_EdgeQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> prefabs = m_EdgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity edge = edges[i];
                    Entity prefab = prefabs[i].m_Prefab;
                    if (!byPrefab.TryGetValue(prefab, out LiftTypeDef def))
                        continue;
                    checkedSections++;
                    EvenRows rows = EvenRowsOf(prefab);
                    Curve curve = EntityManager.GetComponentData<Curve>(edge);
                    float planM = MathUtils.Length(curve.m_Bezier.xz);
                    int expected = 0;
                    for (int r = 0; r < rows.Spacings.Count; r++)
                        expected += SkiCatalog.EvenSpacingCount(planM, rows.Spacings[r]);
                    int have = CountRowObjects(edge, rows.Prefabs);
                    if (!LiftPitchRules.NeedsRespace(have, expected) || m_Respaced.Count >= MaxSectionsPerLoad)
                        continue;
                    if (!any)
                    {
                        ecb = m_EndFrameBarrier.CreateCommandBuffer();
                        any = true;
                    }
                    Entity ev = ecb.CreateEntity(m_EventArchetype);
                    ecb.SetComponent(ev, new SubObjectsUpdated(edge));
                    m_Respaced.Add(edge);
                    before += have;
                    after += expected;
                    perType.TryGetValue(def.Id, out int n);
                    perType[def.Id] = n + 1;
                }
            }
            if (!any)
            {
                Mod.Log.Info($"Lift [respace]: all {checkedSections} lift section(s) carry what their line places now; nothing to re-place");
                return;
            }
            m_SinceEmit = 0;
            var types = new System.Text.StringBuilder();
            foreach (var kv in perType)
                types.Append(types.Length > 0 ? ", " : string.Empty).Append(kv.Value).Append(' ').Append(kv.Key);
            Mod.Log.Info($"Lift [respace]: {m_Respaced.Count} of {checkedSections} lift section(s) ({types}) were placed at an older " +
                         $"carrier spacing; re-placing them now ({before} carriers and grips -> {after}), once: the next load finds them " +
                         "matching");
        }

        /// <summary>The live objects of the section (Owner = the section) whose prefab is one of its line's EvenSpacing rows.</summary>
        private int CountRowObjects(Entity edge, HashSet<Entity> rowPrefabs)
        {
            if (!EntityManager.TryGetBuffer(edge, isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                return 0;
            int n = 0;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity sub = subs[i].m_SubObject;
                if (EntityManager.HasComponent<Deleted>(sub) ||
                    !EntityManager.TryGetComponent<PrefabRef>(sub, out var prefab) || !rowPrefabs.Contains(prefab.m_Prefab) ||
                    !EntityManager.TryGetComponent<Owner>(sub, out var owner) || owner.m_Owner != edge)
                    continue;
                n++;
            }
            return n;
        }
    }
}
