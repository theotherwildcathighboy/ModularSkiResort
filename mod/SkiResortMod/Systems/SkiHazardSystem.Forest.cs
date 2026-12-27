// Mountain hazards, the forest anchor (dense trees in and around the start zone
// lower the danger; a trail cut through forest loses it). The rule is HazardWorldRules "Forest" (AnchorFactor); this partial counts the living
// trees with a trunk (SlideTreeRules.Holds). Main thread, never per frame: at every facts rebuild (a trail edit, a re-rating) and at the
// first pass of each game day (RefreshAnchors from OnUpdate), one static search tree query per trail that can slide (terrain T > 0 with a start zone). The result is
// the memo's Anchor (memory only, never saved: a load counts again at its first pass). The pass reads H from T x Anchor (SkiHazardSystem.cs);
// the patrol coverage keeps the bare T (an anchor that moves daily must not reshuffle the patrols).
// Cost: one GetStaticSearchTree + JobHandle.Complete per refresh (normally done: the update skips while the tree's writer runs,
// HazardRules.DeferForTree) and one box query per steep trail; the "Hazard [forest]" line gives the count and the wall time.

using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private Game.Objects.SearchSystem m_ObjectSearch;
        private int m_AnchorDay = int.MinValue;
        private int m_AnchorRefreshes, m_AnchorScans;
        private double m_AnchorMaxMs;
        // The tree wait without a block (HazardRules.DeferForTree): deferred updates in a row / this load, waits that the cap forced, the last Complete() time.
        private int m_TreeDeferred, m_TreeDefersTotal, m_TreeForcedWaits;
        private bool m_LastTreeReady;
        private double m_LastTreeWaitMs, m_TreeWaitMaxMs;

        private void ResetForest()
        {
            m_AnchorDay = int.MinValue;
            m_AnchorRefreshes = m_AnchorScans = 0;
            m_AnchorMaxMs = 0.0;
            m_TreeDeferred = m_TreeDefersTotal = m_TreeForcedWaits = 0;
            m_LastTreeReady = false;
            m_LastTreeWaitMs = m_TreeWaitMaxMs = 0.0;
        }

        private ComponentLookup<Game.Objects.Tree> m_TreeRO;
        private ComponentLookup<Game.Objects.Transform> m_TreeTransformRO;   // created in OnCreate: trees are static (no move job writes them)

        /// <summary>The static search tree's writer job is done (its handle IsCompleted): RefreshAnchors would not wait. No wait here.
        /// The glade tool's CensusTrees idiom reads the tree the same way (Game.Objects/SearchSystem.cs:421-425).</summary>
        private bool StaticTreeReady()
        {
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
            return deps.IsCompleted;
        }

        /// <summary>Counts the trees in every steep trail's start zone and sets its Anchor. Logs a line when an anchor moves by 0.05 or
        /// more.</summary>
        private void RefreshAnchors()
        {
            long t0 = Stopwatch.GetTimestamp();
            m_AnchorRefreshes++;
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
            m_LastTreeReady = deps.IsCompleted;
            long tw = Stopwatch.GetTimestamp();
            deps.Complete();   // perf-sync-ok: the static search tree's writer (Modification phase), once a game day or on a trail edit; normally done (DeferForTree)
            m_LastTreeWaitMs = SkiFrameCost.Ms(tw);
            if (m_LastTreeWaitMs > m_TreeWaitMaxMs)
                m_TreeWaitMaxMs = m_LastTreeWaitMs;
            if (!m_LastTreeReady)
                m_TreeForcedWaits++;
            m_TreeTransformRO.Update(this);
            m_TreeRO.Update(this);
            EntityManager.CompleteDependencyBeforeRO<Game.Objects.Tree>();   // perf-sync-ok: the tree growth job, once a game day or on a trail edit
            var results = new NativeList<Entity>(256, Allocator.Temp);
            int scanned = 0;
            try
            {
                foreach (KeyValuePair<Entity, TrailMemo> kv in new List<KeyValuePair<Entity, TrailMemo>>(m_Memo))
                {
                    TrailMemo m = kv.Value;
                    float anchor = 1f;
                    int trees = 0;
                    float perHa = 0f;
                    if (m.Terrain > 0f && m.HasRelease)
                    {
                        scanned++;
                        float hw = m.ZoneHalfWidthM;
                        results.Clear();
                        var it = new SkiGladeToolSystem.TreeBoundsIterator
                        {
                            m_Bounds = new Bounds2(math.min(m.Release, m.ZoneEnd) - hw, math.max(m.Release, m.ZoneEnd) + hw),
                            m_UseTriangle = false,
                            m_Results = results,
                        };
                        tree.Iterate(ref it);
                        for (int r = 0; r < results.Length; r++)
                        {
                            Entity e = results[r];
                            if (!m_TreeRO.TryGetComponent(e, out Game.Objects.Tree wood) || !SlideTreeRules.Holds((byte)wood.m_State) || EntityManager.HasComponent<Deleted>(e) ||
                                !m_TreeTransformRO.TryGetComponent(e, out Game.Objects.Transform t))
                                continue;
                            if (HazardWorldRules.InStartZone(m.Release, m.ZoneEnd, hw, t.m_Position.xz))
                                trees++;
                        }
                        perHa = HazardWorldRules.TreesPerHa(trees, HazardWorldRules.StartZoneAreaM2(math.distance(m.Release, m.ZoneEnd), hw));
                        anchor = HazardWorldRules.AnchorFactor(perHa);
                    }
                    if (math.abs(anchor - m.Anchor) >= 0.05f)
                        Mod.Log.Info($"Hazard [forest] \"{NameOf(kv.Key)}\": {trees} living tree(s) in the start zone ({perHa:F0} per ha), terrain x " +
                                     $"{anchor:F2} (was x {m.Anchor:F2})");
                    m.Anchor = anchor;
                    m_Memo[kv.Key] = m;
                }
            }
            finally
            {
                results.Dispose();
            }
            m_AnchorScans += scanned;
            double ms = SkiFrameCost.Ms(t0);
            if (ms > m_AnchorMaxMs)
                m_AnchorMaxMs = ms;
        }

        /// <summary>A slide came down, on a trail or outside the ski areas: its front breaks trees (SlideTreeSystem.cs).
        /// <paramref name="book"/>: whose record of broken trees it can be (SkiRecordSystem), Null = nobody's.</summary>
        private void BreakTrees(string name, SlideSnow snow, float2[] path, float lengthM, float halfM, byte size, uint start, float pace, Entity book, Entity trail)
        {
            if (SkiResortSettings.AvalanchesOn && NaturalDisastersOn)
                SlideTreeSystem.Current?.Fell(new TreeSlide
                {
                    Name = name, Snow = snow, Path = path, LengthM = lengthM, HalfM = halfM, Size = size, StartFrame = start, Pace = pace, Book = book, Trail = trail,
                });
        }

        /// <summary>The forest counters for the "Hazard [cost]" line.</summary>
        private string ForestCounters() =>
            $"forest: refreshes {m_AnchorRefreshes}, start zones scanned {m_AnchorScans}, max {m_AnchorMaxMs:F3} ms, tree deferred " +
            $"{m_TreeDefersTotal} update(s), waited {m_TreeForcedWaits} time(s) (max {m_TreeWaitMaxMs:F3} ms)";
    }
}
