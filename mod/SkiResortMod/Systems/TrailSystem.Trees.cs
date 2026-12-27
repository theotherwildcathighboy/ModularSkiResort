// TrailSystem, the trees a trail fells. The rule is TrailTreeRules (pure, one rule for every tool path); this partial does the ECS half
// for every caller: Create (at PostTool, right after the entity is made), Edit (the new ring minus the old) and the Resort Planner's build.
// The search reads Game.Objects.SearchSystem's static tree synchronously (SearchSystem.cs:421-425); the filter is the planner's.
// The end state is the bulldozer's (RunAreaEmit.DeleteLikeBulldozer: plain Deleted, structural changes after the read).
// The undo of the step that felled them stands the trees up again: FellTreesIn and KeepOwnTrees note each one in a list, StandTreesUp takes the
// list. Any undo may use the three. Nothing is billed, no terrain write.
// The map's own rocks go the same way on a groomed trail and a cat track (TrailRules.ClearsRocks).
// Engine notes: EngineNotes/TrailSystem.Trees.md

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

        /// <summary>A tree or a rock that went for something the player can undo, as it stood: what the save holds of it.</summary>
        internal struct FelledTree
        {
            public Entity Prefab;
            public Game.Objects.Transform At;
            public Game.Objects.Tree Tree;
            public bool Rock, HasSeed, HasMember, HasElevation;
            public PseudoRandomSeed Seed;
            public SkiRunTreeMember Member;
            public Game.Objects.Elevation Elevation;
        }

        /// <summary>A rock of the map: the map maker's (Native), not part of something else, and the game too would clear it for a road
        /// (Overridable). One that the player placed is no Native.</summary>
        private bool IsMapRock(Entity e) =>
            EntityManager.HasComponent<Native>(e) && EntityManager.HasComponent<Game.Objects.Static>(e) && !EntityManager.HasComponent<Game.Objects.Tree>(e) &&
            EntityManager.TryGetComponent(e, out Game.Prefabs.PrefabRef pr) && EntityManager.TryGetComponent(pr.m_Prefab, out Game.Prefabs.ObjectGeometryData geo) &&
            (geo.m_Flags & Game.Objects.GeometryFlags.Overridable) != 0;

        private FelledTree FelledOf(Entity e)
        {
            var f = new FelledTree
            {
                Prefab = EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab,
                At = EntityManager.GetComponentData<Game.Objects.Transform>(e),
            };
            f.Rock = !EntityManager.TryGetComponent(e, out f.Tree);
            f.HasSeed = EntityManager.TryGetComponent(e, out f.Seed);
            f.HasMember = EntityManager.TryGetComponent(e, out f.Member);
            f.HasElevation = EntityManager.TryGetComponent(e, out f.Elevation);
            return f;
        }

        /// <summary>Notes the trees planted for <paramref name="trail"/> in <paramref name="into"/>. Returns them.</summary>
        internal List<Entity> KeepOwnTrees(Entity trail, List<FelledTree> into)
        {
            EnsureEditQueries();
            var own = new List<Entity>();
            if (m_TreeMembers.IsEmptyIgnoreFilter)
                return own;
            using (NativeArray<Entity> trees = m_TreeMembers.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiRunTreeMember> tags = m_TreeMembers.ToComponentDataArray<SkiRunTreeMember>(Allocator.Temp))
                for (int i = 0; i < trees.Length; i++)
                    if (tags[i].m_Run == trail && EntityManager.HasComponent<Game.Objects.Tree>(trees[i]))
                        own.Add(trees[i]);
            foreach (Entity tree in own)
                into.Add(FelledOf(tree));
            return own;
        }

        /// <summary>The noted glade trees of <paramref name="from"/> belong to <paramref name="to"/>, the same trail re-created by an undo.</summary>
        private static void Follow(List<FelledTree> felled, Entity from, Entity to)
        {
            for (int i = 0; i < felled.Count; i++)
                if (felled[i].HasMember && felled[i].Member.m_Run == from)
                {
                    FelledTree f = felled[i];
                    f.Member.m_Run = to;
                    felled[i] = f;
                }
        }

        /// <summary>The trees an undone step had felled stand again, as the game creates a planted tree (the prefab's archetype brings Created and
        /// Updated). One whose place a trail, a road, a building or another object took since stays away. Call it after the undone trails are
        /// tagged Deleted and Version moved, else they still hold their ground. Returns how many stand.</summary>
        internal int StandTreesUp(List<FelledTree> felled)
        {
            if (felled.Count == 0)
                return 0;
            List<float2[]> rings = new List<float2[]>(), cleared = new List<float2[]>();   // no tree, no rock stands up inside
            foreach (Entry t in Trails())
            {
                float2[] ring = t.Trail.m_Kind == TrailRules.TrailBowl ? null : RunSourceRules.TrailRing(t.Shape);
                rings.Add(ring);
                if (TrailRules.ClearsRocks(t.Trail.m_Kind))
                    cleared.Add(ring);
            }
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> nets = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>().GetNetSearchTree(readOnly: true, out deps);
            deps.Complete();
            var free = new List<FelledTree>(felled.Count);
            var found = new NativeList<Entity>(16, Allocator.Temp);
            float4[] boxes = TrailTreeRules.Boxes(rings), clearedBoxes = TrailTreeRules.Boxes(cleared);
            try
            {
                foreach (FelledTree f in felled)
                {
                    float2 p = f.At.m_Position.xz;
                    bool own = f.HasMember && IsLiveTrail(f.Member.m_Run);   // a glade tree stands inside its own trail
                    if (!EntityManager.Exists(f.Prefab) || (f.Rock ? TrailTreeRules.Taken(p, cleared, clearedBoxes) : !own && TrailTreeRules.Taken(p, rings, boxes)))
                        continue;
                    found.Clear();
                    var it = new PointIterator { Point = p, Results = found };
                    tree.Iterate(ref it);
                    nets.Iterate(ref it);
                    if (!Occupied(found, p))
                        free.Add(f);
                }
            }
            finally
            {
                found.Dispose();
            }
            int n = 0;
            foreach (FelledTree f in free)   // structural changes after the search tree read
                if (StandUp(f))
                    n++;
            return n;
        }

        /// <summary>Every search tree entry whose plan bounds hold the point.</summary>
        private struct PointIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public float2 Point;
            public NativeList<Entity> Results;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, Point);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (Intersect(bounds))
                    Results.Add(entity);
            }
        }

        /// <summary>A road, or an object other than a tree, lies on the point (its real footprint: the search trees give bounds only).</summary>
        private bool Occupied(NativeList<Entity> found, float2 p)
        {
            for (int i = 0; i < found.Length; i++)
            {
                Entity e = found[i];
                if (!EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Temp>(e))
                    continue;
                if (EntityManager.TryGetComponent(e, out Game.Net.Curve curve))
                {
                    float half = EntityManager.TryGetComponent(e, out Game.Net.Composition c) &&
                                 EntityManager.TryGetComponent(c.m_Edge, out Game.Prefabs.NetCompositionData net) ? 0.5f * net.m_Width : 0f;
                    if (half > 0f && !EntityManager.HasComponent<Owner>(e) && MathUtils.Distance(curve.m_Bezier.xz, p, out float _) < half)
                        return true;
                    continue;
                }
                if (EntityManager.HasComponent<Game.Objects.Tree>(e) || !EntityManager.TryGetComponent(e, out Game.Objects.Transform tr) ||
                    !EntityManager.TryGetComponent(e, out Game.Prefabs.PrefabRef pr) || !EntityManager.TryGetComponent(pr.m_Prefab, out Game.Prefabs.ObjectGeometryData geo))
                    continue;
                float2 local = math.mul(math.inverse(tr.m_Rotation), new float3(p.x - tr.m_Position.x, 0f, p.y - tr.m_Position.z)).xz;
                if (math.all(local >= geo.m_Bounds.min.xz) && math.all(local <= geo.m_Bounds.max.xz))
                    return true;
            }
            return false;
        }

        private bool StandUp(FelledTree f)
        {
            if (!EntityManager.TryGetComponent(f.Prefab, out Game.Prefabs.ObjectData data) || !data.m_Archetype.Valid)
                return false;
            Entity e;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(data.m_Archetype, one);
                e = one[0];
            }
            EntityManager.SetComponentData(e, new Game.Prefabs.PrefabRef(f.Prefab));
            EntityManager.SetComponentData(e, f.At);
            if (EntityManager.HasComponent<Game.Objects.Tree>(e))
                EntityManager.SetComponentData(e, f.Tree);   // its age and state as they were
            if (f.HasSeed && EntityManager.HasComponent<PseudoRandomSeed>(e))
                EntityManager.SetComponentData(e, f.Seed);
            if (f.HasElevation)
                EntityManager.AddComponentData(e, f.Elevation);
            if (f.HasMember)
                EntityManager.AddComponentData(e, f.Member);
            if (f.Rock)
                EntityManager.AddComponent<Native>(e);   // the map's again
            return true;
        }

        private int FellTreesIn(Entity self, TrailShape shape, float2[] before, string source, UndoStep step) =>
            FellTreesIn(self, shape, before, source, step.Felled);

        /// <summary>True when <paramref name="trail"/> has glade or tree-line members of its own (TrailTreeRules: a glade trail).</summary>
        internal bool IsGladeTrail(Entity trail)
        {
            RefreshGlades();
            return m_GladeTrails.Contains(trail);
        }

        /// <summary>Fells the trees TrailTreeRules.Fells picks for the trail <paramref name="self"/> with the shape <paramref name="shape"/>:
        /// <paramref name="before"/> = its ring before an edit (null on a create). Returns the count. One log line when any fell.
        /// <paramref name="felled"/>: takes a note of each for StandTreesUp (null: they stay felled). Where the snowcat works the map's rocks go by
        /// the same rule; <paramref name="trees"/> false = only they do (the trail stood, and its grooming is new).</summary>
        internal int FellTreesIn(Entity self, TrailShape shape, float2[] before, string source, List<FelledTree> felled = null, bool trees = true)
        {
            LastFelled = 0;
            bool rocks = EntityManager.TryGetComponent(self, out SkiTrail kind) && TrailRules.ClearsRocks(kind.m_Kind);
            if (!trees && !rocks)
                return 0;
            float2[] ring = RunSourceRules.TrailRing(shape);
            if (!TrailTreeRules.Bounds(ring, out float2 min, out float2 max))
                return 0;
            float reach = math.max(0f, TrailTreeRules.CrownReachM(TrailTreeRules.MaxCrownM));
            min -= reach;
            max += reach;
            List<float2[]> glades = GladeRingsBut(self);
            CityLand land = Land();   // a tree outside the city beside the trail stays, its crown over the trail or not
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(256, Allocator.Temp);
            var doomed = new List<Entity>();
            int members = 0, crowns = 0, rockCount = 0;
            try
            {
                var it = new SkiGladeToolSystem.TreeBoundsIterator { m_Bounds = new Bounds2(min, max), m_UseTriangle = false, m_AnyObject = rocks, m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (!EntityManager.Exists(e) || EntityManager.HasComponent<Owner>(e) || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Temp>(e) ||
                        !EntityManager.TryGetComponent(e, out Game.Objects.Transform tr))
                        continue;
                    bool rock = rocks && IsMapRock(e);
                    if (!rock && (!trees || !EntityManager.HasComponent<Game.Objects.Tree>(e)))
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
                        bool inside = TrailTreeRules.Inside(ring, tr.m_Position.xz);
                        if (!inside && land != null && land.Outside(tr.m_Position.xz))
                            continue;
                        doomed.Add(e);
                        if (rock)
                            rockCount++;
                        else if (!inside)
                            crowns++;
                    }
                }
            }
            finally
            {
                found.Dispose();
            }
            foreach (Entity e in doomed)   // structural changes after the search tree read
            {
                felled?.Add(FelledOf(e));
                RunAreaEmit.DeleteLikeBulldozer(EntityManager, e);
            }
            LastFelled = doomed.Count - rockCount;
            TreesFelled += LastFelled;
            if (doomed.Count > 0 || members > 0)
                Mod.Log.Info($"{Tag} [trees] {SkiLog.Ent(self)}: {LastFelled} tree(s) felled inside the trail{(before != null ? " (new ground only)" : "")} ({crowns} of them by a crown over it), {rockCount} rock(s) cleared, " +
                             $"{members} glade member(s) kept, {TrailTreeRules.Crossed(ring, glades)} crossed glade trail(s) kept whole ({source})");
            return LastFelled;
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
