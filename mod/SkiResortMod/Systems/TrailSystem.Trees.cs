// TrailSystem, the trees a trail fells. The rule is TrailTreeRules (pure, one rule for
// every tool path); this partial does the ECS half for every caller:
//   * Create (the trail tool's stroke, the dev command skiResortDev.trail): the new trail's ring, applied at PostTool right after the
//     entity is made (TrailSystem.Create, fell = true). The cat track tool queues its trails with fell = false: its grade already
//     cleared its flat top (CatTrackGradeToolSystem.ClearTrees, top width + its margin, crossed runs kept).
//   * Edit (a handle: node move, width, inserted node): the new ring minus the ring before the edit; nothing on a glade trail.
//     A split, a join, a cut and a kind / feature change move no ground: they fell nothing.
//   * The Resort Planner's build (QuickRunsToolSystem.Trails) calls FellTreesIn for each trail it made, the frame after.
// The search: Game.Objects.SearchSystem's static tree, read synchronously (the glade tool's CensusTrees idiom, SearchSystem.cs:421-425),
// TreeBoundsIterator over the ring's bounds grown by the widest crown reach (TrailTreeRules.CrownReachM of MaxCrownM: a trunk outside the
// ring falls when its grown crown hangs over the skied width; the crown is the lift corridor's GrowthScaleData radius). The filter is the planner's: a Tree, no Owner (sub-objects stay), not Deleted, not
// Temp, with a Transform. The end state is the bulldozer's (RunAreaEmit.DeleteLikeBulldozer: plain Deleted, structural changes after the
// read). Felled trees stay on Undo and on a delete; nothing is billed. Never a terrain write.

using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        private Game.Objects.SearchSystem m_ObjectSearch;
        private readonly List<float2[]> m_GladeRings = new List<float2[]>();
        private readonly HashSet<Entity> m_GladeTrails = new HashSet<Entity>();
        private int m_GladeVersion = -1, m_GladeFrame = -1;

        /// <summary>Trees felled by trails this load (the dev report and bridge tests read it).</summary>
        public int TreesFelled { get; private set; }

        /// <summary>The trees the last FellTreesIn call felled (the bridge's per-step check).</summary>
        public int LastFelled { get; private set; }

        /// <summary>True when <paramref name="trail"/> has glade or tree-line members of its own (TrailTreeRules: a glade trail).</summary>
        internal bool IsGladeTrail(Entity trail)
        {
            RefreshGlades();
            return m_GladeTrails.Contains(trail);
        }

        /// <summary>Fells the trees TrailTreeRules.Fells picks for the trail <paramref name="self"/> with the shape <paramref name="shape"/>:
        /// <paramref name="before"/> = its ring before an edit (null on a create). Returns the count. One log line when any fell.</summary>
        internal int FellTreesIn(Entity self, TrailShape shape, float2[] before, string source)
        {
            LastFelled = 0;
            float2[] ring = RunSourceRules.TrailRing(shape);
            if (!TrailTreeRules.Bounds(ring, out float2 min, out float2 max))
                return 0;
            float reach = math.max(0f, TrailTreeRules.CrownReachM(TrailTreeRules.MaxCrownM));
            min -= reach;
            max += reach;
            List<float2[]> glades = GladeRingsBut(self);
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(256, Allocator.Temp);
            var doomed = new List<Entity>();
            int members = 0, crowns = 0;
            try
            {
                var it = new SkiGladeToolSystem.TreeBoundsIterator { m_Bounds = new Bounds2(min, max), m_UseTriangle = false, m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (!EntityManager.Exists(e) || !EntityManager.HasComponent<Game.Objects.Tree>(e) || EntityManager.HasComponent<Owner>(e) ||
                        EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Temp>(e) ||
                        !EntityManager.TryGetComponent(e, out Game.Objects.Transform tr))
                        continue;
                    bool tagged = EntityManager.TryGetComponent(e, out SkiRunTreeMember m);
                    TrailTreeRules.Tag tag = TrailTreeRules.TagOf(tagged, tagged && m.m_Layer == SkiRunTreeMember.LayerFiller, tagged && m.m_Run == Entity.Null);
                    if (tag == TrailTreeRules.Tag.Member)
                    {
                        if (TrailTreeRules.Inside(ring, tr.m_Position.xz))
                            members++;
                        continue;
                    }
                    float crown = CrownOf(e);
                    if (TrailTreeRules.Fells(tr.m_Position.xz, crown, tag, ring, before, glades))
                    {
                        doomed.Add(e);
                        if (!TrailTreeRules.Inside(ring, tr.m_Position.xz))
                            crowns++;
                    }
                }
            }
            finally
            {
                found.Dispose();
            }
            foreach (Entity e in doomed)   // structural changes after the search tree read
                RunAreaEmit.DeleteLikeBulldozer(EntityManager, e);
            LastFelled = doomed.Count;
            TreesFelled += doomed.Count;
            if (doomed.Count > 0 || members > 0)
                Mod.Log.Info($"{Tag} [trees] {SkiLog.Ent(self)}: {doomed.Count} tree(s) felled inside the trail{(before != null ? " (new ground only)" : "")} ({crowns} of them by a crown over it), " +
                             $"{members} glade member(s) kept, {TrailTreeRules.Crossed(ring, glades)} crossed glade trail(s) kept whole ({source})");
            return doomed.Count;
        }

        /// <summary>The grown crown radius of tree <paramref name="tree"/> (m): its prefab's GrowthScaleData sizes
        /// (LiftTreeCorridor.CrownFromSizes, the lift corridor's rule), else the geometry bounds, else 0 (the trunk rule only).</summary>
        private float CrownOf(Entity tree)
        {
            if (!EntityManager.TryGetComponent(tree, out Game.Prefabs.PrefabRef pr))
                return 0f;
            if (EntityManager.TryGetComponent(pr.m_Prefab, out Game.Prefabs.GrowthScaleData gs))
                return LiftTreeCorridor.CrownFromSizes(gs.m_AdultSize, gs.m_ElderlySize);
            if (EntityManager.TryGetComponent(pr.m_Prefab, out Game.Prefabs.ObjectGeometryData geo))
                return math.cmax(math.max(math.abs(geo.m_Bounds.min.xz), math.abs(geo.m_Bounds.max.xz)));
            return 0f;
        }

        /// <summary>The rings of the live glade trails other than <paramref name="self"/>.</summary>
        private List<float2[]> GladeRingsBut(Entity self)
        {
            RefreshGlades();
            if (self == Entity.Null || !m_GladeTrails.Contains(self))
                return m_GladeRings;
            var list = new List<float2[]>(m_GladeRings.Count);
            IReadOnlyList<Entry> trails = Trails();
            for (int i = 0; i < trails.Count; i++)
                if (trails[i].Entity != self && m_GladeTrails.Contains(trails[i].Entity))
                {
                    float2[] r = RunSourceRules.TrailRing(trails[i].Shape);
                    if (r != null && r.Length >= 3)
                        list.Add(r);
                }
            return list;
        }

        /// <summary>The glade trails and their rings, rebuilt once per frame and trail Version (a planner build fells for many trails in
        /// one frame).</summary>
        private void RefreshGlades()
        {
            int frame = UnityEngine.Time.frameCount;
            if (m_GladeVersion == Version && m_GladeFrame == frame)
                return;
            m_GladeVersion = Version;
            m_GladeFrame = frame;
            m_GladeTrails.Clear();
            m_GladeRings.Clear();
            EnsureEditQueries();
            if (m_TreeMembers.IsEmptyIgnoreFilter)
                return;
            var runs = new HashSet<Entity>();
            using (NativeArray<SkiRunTreeMember> tags = m_TreeMembers.ToComponentDataArray<SkiRunTreeMember>(Allocator.Temp))
            {
                for (int i = 0; i < tags.Length; i++)
                    if (tags[i].m_Run != Entity.Null && TrailTreeRules.IsGladeLayer(tags[i].m_Layer == SkiRunTreeMember.LayerFiller))
                        runs.Add(tags[i].m_Run);
            }
            IReadOnlyList<Entry> trails = Trails();
            for (int i = 0; i < trails.Count; i++)
            {
                if (!runs.Contains(trails[i].Entity))
                    continue;
                m_GladeTrails.Add(trails[i].Entity);
                float2[] r = RunSourceRules.TrailRing(trails[i].Shape);
                if (r != null && r.Length >= 3)
                    m_GladeRings.Add(r);
            }
        }
    }
}
