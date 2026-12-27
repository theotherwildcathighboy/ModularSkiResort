// The trees in the snow of a large slide (rules: SlideTreeRules.cs). A slide asks once (Fell); this system finds the wild trees in its snow from
// the static search tree and breaks them as the front passes.
// Wild: no Owner (a building, a road or a park has its trees as sub-objects), not burning, not hidden, and one that the game lets grow.
// Bounded: one box of the search tree per slide, TestsPerFrame and FellsPerFrame a frame, nothing at all without a slide.
// Saved: nothing. The trees' own states are vanilla's. A slide that a save cuts off leaves the rest of the trees.
// Scheduling: GameSimulation, after SkiHazardSystem. The write is a job in the simulation's dependency chain, never a wait for TreeGrowthSystem.

using System;
using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One slide as the trees see it.</summary>
    internal struct TreeSlide
    {
        public string Name;
        public SlideSnow Snow;
        public float2[] Path;
        public float LengthM, HalfM, Pace;
        public byte Size;
        public uint StartFrame;
        public Entity Book, Trail;   // SkiRecordSystem.NoteTrees; Book Null = no record
    }

    public sealed partial class SlideTreeSystem : GameSystemBase
    {
        private const int TestsPerFrame = 256, FellsPerFrame = 48;

        private struct Hit : IComparable<Hit>
        {
            public Entity Tree;
            public float AlongM;
            public TreeFate Fate;

            public int CompareTo(Hit o) => AlongM.CompareTo(o.AlongM);
        }

        private sealed class Work
        {
            public TreeSlide Slide;
            public float[] Arc;
            public uint Seed;
            public List<Entity> Near;       // null until the search tree is read
            public int Next, Done, Deferred;
            public bool Sorted;
            public readonly List<Hit> Hits = new List<Hit>();
            public NativeArray<int> Down;   // the trees that the jobs broke: a stump or a tree with a kept age is a hit too
            public JobHandle Last;

            public void Free()
            {
                if (!Down.IsCreated)
                    return;
                Last.Complete();   // perf-sync-ok: at a load or when the last job has ended
                Down.Dispose();
            }
        }

        private struct Felled
        {
            public Entity Tree;
            public TreeFate Fate;
        }

        private struct FellJob : IJob
        {
            [ReadOnly] public NativeArray<Felled> Trees;
            [ReadOnly] public ComponentLookup<Decoration> Kept;   // on: the player keeps the tree's age, so it would never grow again
            public ComponentLookup<Tree> Data;
            public NativeArray<int> Down;
            public EntityCommandBuffer Buffer;

            public void Execute()
            {
                for (int i = 0; i < Trees.Length; i++)
                {
                    Entity e = Trees[i].Tree;
                    if (!Data.TryGetComponent(e, out Tree t) || !SlideTreeRules.Holds((byte)t.m_State) || (Kept.HasComponent(e) && Kept.IsComponentEnabled(e)))
                        continue;
                    t.m_State = (TreeState)SlideTreeRules.After((byte)t.m_State, Trees[i].Fate);
                    t.m_Growth = 0;
                    Data[e] = t;
                    Down[0]++;
                    Buffer.AddComponent(e, default(BatchesUpdated));   // the mesh of the new state, as TreeGrowthSystem does it
                }
            }
        }

        internal static SlideTreeSystem Current { get; private set; }

        private SimulationSystem m_Simulation;
        private Game.Objects.SearchSystem m_Search;
        private EndFrameBarrier m_Barrier;
        private ComponentLookup<Transform> m_TransformRO;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Decoration> m_DecorationRO;
        private ComponentLookup<Tree> m_TreeRW;
        private readonly List<Work> m_Work = new List<Work>();
        private ErrorLatch m_Error;
        private bool m_Disabled;

        /// <summary>Trees broken since the load (the dev bridge).</summary>
        internal int Broken { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Search = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_Barrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_TransformRO = GetComponentLookup<Transform>(true);
            m_PrefabRO = GetComponentLookup<PrefabRef>(true);
            m_DecorationRO = GetComponentLookup<Decoration>(true);
            m_TreeRW = GetComponentLookup<Tree>(false);
            Current = this;
        }

        protected override void OnDestroy()
        {
            Clear();
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Clear();
            m_Disabled = false;
            Broken = 0;
        }

        private void Clear()
        {
            foreach (Work w in m_Work)
                w.Free();
            m_Work.Clear();
        }

        /// <summary>A slide came down: its front breaks the trees in its snow from now on. A small one breaks none.</summary>
        internal void Fell(in TreeSlide slide)
        {
            if (m_Disabled || slide.Snow == null || slide.Path == null || slide.Path.Length < 2 || SlideTreeRules.Share(slide.Size) <= 0f)
                return;
            m_Work.Add(new Work { Slide = slide, Arc = TrailRules.Arc(slide.Path), Seed = SlideWidthRules.SeedOf(slide.Path[0]) ^ HazardSlideRules.Fmix32(slide.StartFrame) });
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SlideTreeSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Work.Count == 0)
                return;
            try
            {
                Work w = m_Work[0];   // one slide after the other
                if (Step(w))
                {
                    m_Work.RemoveAt(0);
                    int fell = 0;
                    if (w.Down.IsCreated)
                    {
                        w.Last.Complete();   // perf-sync-ok: it has ended (Step)
                        fell = w.Down[0];
                        SkiRecordSystem.Current?.NoteTrees(w.Slide.Book, w.Slide.Trail, fell);
                        w.Free();
                    }
                    Broken += fell;
                    Mod.Log.Info($"Hazard [trees] avalanche of size {w.Slide.Size} on \"{w.Slide.Name}\": {fell} tree(s) fell, {w.Done - fell} hit that were down before or keep their age, {w.Near.Count} in the box around it");
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Clear();
                m_Error.Fail(nameof(SlideTreeSystem), " - avalanches break no trees until the next load. Please report this stack", e);
            }
        }

        /// <summary>One frame of work on a slide. True: done.</summary>
        private bool Step(Work w)
        {
            if (w.Near == null)
            {
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_Search.GetStaticSearchTree(readOnly: true, out JobHandle deps);
                if (HazardRules.DeferForTree(deps.IsCompleted, w.Deferred))
                {
                    w.Deferred++;
                    return false;
                }
                deps.Complete();   // perf-sync-ok: once a large slide, after the tree's writer has ended (DeferForTree)
                HazardSlideRules.CorridorBounds(w.Slide.Path, w.Slide.HalfM + 5f, out float2 lo, out float2 hi);
                using (var near = new NativeList<Entity>(1024, Allocator.Temp))
                {
                    var it = new SkiGladeToolSystem.TreeBoundsIterator { m_Bounds = new Bounds2(lo, hi), m_UseTriangle = false, m_Results = near };
                    tree.Iterate(ref it);
                    w.Near = new List<Entity>(near.Length);
                    for (int i = 0; i < near.Length; i++)
                        w.Near.Add(near[i]);
                }
                return w.Near.Count == 0;
            }
            if (w.Next < w.Near.Count)
            {
                m_TransformRO.Update(this);
                m_PrefabRO.Update(this);
                for (int end = math.min(w.Near.Count, w.Next + TestsPerFrame); w.Next < end; w.Next++)
                    Test(w, w.Near[w.Next]);
                return false;
            }
            if (!w.Sorted)
            {
                w.Hits.Sort();
                w.Sorted = true;
            }
            float t = AvalancheCloudRules.StoryS((int)(m_Simulation.frameIndex - w.Slide.StartFrame), w.Slide.Pace), all = AvalancheCloudRules.StaggerS(w.Slide.LengthM);
            int to = w.Done;
            while (to < w.Hits.Count && to - w.Done < FellsPerFrame && t >= all * math.saturate(w.Hits[to].AlongM / math.max(1f, w.Slide.LengthM)))
                to++;
            if (to > w.Done)
                Break(w, to);
            return w.Done >= w.Hits.Count && w.Last.IsCompleted;
        }

        private void Test(Work w, Entity e)
        {
            if (!EntityManager.HasComponent<Tree>(e) || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Owner>(e) ||
                EntityManager.HasComponent<Overridden>(e) || EntityManager.HasComponent<Game.Events.OnFire>(e) || !m_TransformRO.TryGetComponent(e, out Transform at) ||
                !m_PrefabRO.TryGetComponent(e, out PrefabRef prefab) || !EntityManager.HasComponent<TreeData>(prefab.m_Prefab))
                return;
            float2 p = at.m_Position.xz;
            if (!w.Slide.Snow.Hits(p))
                return;
            float along = 0f, best = float.PositiveInfinity;
            float2[] path = w.Slide.Path;
            for (int i = 0; i + 1 < path.Length; i++)
            {
                float2 ab = path[i + 1] - path[i];
                float k = math.saturate(math.dot(p - path[i], ab) / math.max(1e-6f, math.lengthsq(ab))), d2 = math.distancesq(p, path[i] + k * ab);
                if (d2 < best)
                {
                    best = d2;
                    along = math.lerp(w.Arc[i], w.Arc[i + 1], k);
                }
            }
            TreeFate fate = SlideTreeRules.Of(w.Slide.Size, p, math.sqrt(best) / math.max(1f, w.Slide.HalfM), w.Seed);
            if (fate != TreeFate.Stands)
                w.Hits.Add(new Hit { Tree = e, AlongM = along, Fate = fate });
        }

        private void Break(Work w, int to)
        {
            var trees = new NativeArray<Felled>(to - w.Done, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < trees.Length; i++)
                trees[i] = new Felled { Tree = w.Hits[w.Done + i].Tree, Fate = w.Hits[w.Done + i].Fate };
            w.Done = to;
            if (!w.Down.IsCreated)
                w.Down = new NativeArray<int>(1, Allocator.Persistent);
            m_TreeRW.Update(this);
            m_DecorationRO.Update(this);
            Dependency = new FellJob { Trees = trees, Kept = m_DecorationRO, Data = m_TreeRW, Down = w.Down, Buffer = m_Barrier.CreateCommandBuffer() }.Schedule(Dependency);
            m_Barrier.AddJobHandleForProducer(Dependency);
            trees.Dispose(Dependency);
            w.Last = Dependency;
        }
    }
}
