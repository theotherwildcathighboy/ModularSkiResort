// SkierClearSystem: finds what stands on the runs and gives the ski carriers the way past it (SkierClear). It works only after a change:
// a run, a park feature, a sign, or something the player placed or removed. One 512 m square a frame is read in a scheduled Burst job
// (SkiGroomerSystem.ThingsJob, the snowcats' reader), then a worker makes the sections. No skier is touched here, nothing is saved.
// Phase: Modification4B. Log: one "Skiers [clear]" line when the picture changed; a one-shot "!!!", then the skiers ski as without it.
// Engine notes: EngineNotes/SkierClear.md

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkierClearSystem : GameSystemBase
    {
        /// <summary>One spine and its new sections.</summary>
        internal struct SpineClear
        {
            public int Id;
            public ClearTable Table;
        }

        private struct SpineIn
        {
            public int Id;
            public UniformSpine Spine;
            public ClearTable Was;
        }

        /// <summary>The worker's answer.</summary>
        private sealed class Baked
        {
            public readonly List<SpineClear> Changed = new List<SpineClear>();
            public int Things, Sections, Narrow, Shut, Rests;
            public double Ms;
        }

        private const float TileM = 512f;

        /// <summary>Things this far beside a run still reach into its usable width (m).</summary>
        private const float BesideM = 4f;

        /// <summary>Frames: quiet after the last change; at most between two readings while things keep changing; a reading in any case (a
        /// game hour, for things that move without a player's tool).</summary>
        private const int QuietFrames = 45, AgainFrames = 600, HourFrames = 10920;

        /// <summary>After a load it waits this long at most for the park features (frames). The signs come later and are a change.</summary>
        private const int LoadWaitFrames = 2400;

        /// <summary>A tree on a run is its trunk for a skier (m).</summary>
        private const float TrunkHalfM = 0.4f;

        private SkiCarrierSystem m_Carrier;
        private SkiGroomerSystem m_Groomers;
        private TrailSignSystem m_Signs;
        private ParkFeatureSystem m_Parks;
        private TerrainSystem m_Terrain;
        private PrefabSystem m_PrefabSystem;
        private Game.Objects.SearchSystem m_ObjectSearch;
        private Game.Net.SearchSystem m_NetSearch;
        private EntityQuery m_Placed;
        private ComponentLookup<ObjectGeometryData> m_Geometry;
        private SkiGroomerSystem.ThingsJob m_Lookups, m_Reading;
        private JobHandle m_Handle;
        private bool m_Pending;                  // m_Reading is scheduled

        private bool m_Armed, m_Dirty, m_SignsSettled;
        private int m_Frame, m_DirtyAt, m_ReadAt, m_SpinesSeen, m_ParksSeen;
        private readonly List<SpineIn> m_Spines = new List<SpineIn>();
        private readonly List<float3> m_Marks = new List<float3>(), m_Scratch = new List<float3>();
        private readonly List<int2> m_Tiles = new List<int2>();
        private readonly List<Entity> m_Props = new List<Entity>();
        private readonly List<ParkFeatureSystem.Stood> m_Features = new List<ParkFeatureSystem.Stood>();
        private readonly List<SkiGroomerSystem.FoundThing> m_Found = new List<SkiGroomerSystem.FoundThing>();
        private readonly List<float3> m_Trees = new List<float3>();
        private readonly List<float4> m_Fences = new List<float4>();
        private readonly List<float> m_FenceHalf = new List<float>();
        private readonly List<SnowcatBox> m_Ways = new List<SnowcatBox>();   // roads, paths, tracks, roofs: no place to stand
        private readonly Dictionary<Entity, SkiGroomerSystem.ThingShape> m_Shapes = new Dictionary<Entity, SkiGroomerSystem.ThingShape>();
        private readonly Dictionary<int, ClearTable> m_Given = new Dictionary<int, ClearTable>();   // what the carriers have, by spine
        private bool m_PropsOwed;
        private Task<Baked> m_Worker;
        private string m_LastLine;
        private ErrorLatch m_Error;
        private int m_PerfSlot;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Carrier = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_Groomers = World.GetOrCreateSystemManaged<SkiGroomerSystem>();
            m_Signs = World.GetOrCreateSystemManaged<TrailSignSystem>();
            m_Parks = World.GetOrCreateSystemManaged<ParkFeatureSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_Placed = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<Static>() },
                Any = new[] { ComponentType.ReadOnly<Applied>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<LivePath>(), ComponentType.ReadOnly<Owner>() },
            });
            m_Geometry = GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            m_Lookups = SkiGroomerSystem.ThingsJob.Of(ref CheckedStateRef);
            Mod.Log.Info($"{nameof(SkierClearSystem)} created");
        }

        protected override void OnDestroy()
        {
            Forget();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
            Forget();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Forget();
            m_Armed = mode == GameMode.Game;
            if (m_Armed)
                SkiLog.Armed("Skiers [clear]", "Skiers [clear]: ARMED: skiers keep clear of park features, halfpipe walls and whatever stands on a run");
        }

        private void Forget()
        {
            DropReading();
            m_Worker = null;       // it works on its own lists: its answer is dropped
            m_Dirty = m_SignsSettled = m_PropsOwed = false;
            m_Frame = m_DirtyAt = m_ReadAt = 0;
            m_SpinesSeen = m_ParksSeen = -1;
            m_Spines.Clear();
            m_Tiles.Clear();
            m_Given.Clear();
            m_Shapes.Clear();
            m_LastLine = null;
        }

        private void DropReading()
        {
            if (!m_Pending)
                return;
            m_Handle.Complete();
            m_Reading.Close();
            m_Pending = false;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkierClearSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Error.Tripped || !m_Groomers.Enabled)   // the layout guard switches the reader's owner off
                return;
            try
            {
                m_Frame++;
                Watch();
                if (m_Worker != null)
                    TakeAnswer();
                else if (m_Pending)
                    TakeSquare();
                else if (m_Tiles.Count > 0)
                    ReadSquare();
                else if (m_Spines.Count > 0)
                    StartWorker();
                else if (Due())
                    Begin();
            }
            catch (Exception e)
            {
                DropReading();
                m_Carrier.GiveClear(null);
                m_Error.Fail(nameof(SkierClearSystem), "; skiers ski their plain lines until the next load", e);
            }
        }

        /// <summary>Notes a change: a few compares and one empty query a frame.</summary>
        private void Watch()
        {
            bool signs = m_Signs.Settled;
            if (m_Carrier.SpineRevision == m_SpinesSeen && m_Parks.Revision == m_ParksSeen && signs == m_SignsSettled && m_Placed.IsEmptyIgnoreFilter)
                return;
            m_SpinesSeen = m_Carrier.SpineRevision;
            m_ParksSeen = m_Parks.Revision;
            m_SignsSettled = signs;
            m_Dirty = true;
            m_DirtyAt = m_Frame;
        }

        private bool Due()
        {
            if (!m_Carrier.SpinesReady || (!m_Parks.Settled && m_Frame < LoadWaitFrames))
                return false;
            return m_Dirty ? m_Frame - m_DirtyAt >= QuietFrames || m_Frame - m_ReadAt >= AgainFrames : m_Frame - m_ReadAt >= HourFrames;
        }

        private void Begin()
        {
            m_Dirty = false;
            m_ReadAt = m_Frame;
            m_Found.Clear();
            m_Trees.Clear();
            m_Fences.Clear();
            m_FenceHalf.Clear();
            m_Ways.Clear();
            m_Features.Clear();
            m_Props.Clear();
            m_Marks.Clear();
            m_Parks.StandingFeatures(m_Features);
            m_Parks.StandingProps(m_Props);
            m_Signs.StandingProps(m_Props);
            m_PropsOwed = m_Props.Count > 0;
            m_Carrier.EachSpine((id, spine) =>
            {
                m_Given.TryGetValue(id, out ClearTable was);
                m_Spines.Add(new SpineIn { Id = id, Spine = spine, Was = was });
            });
            foreach (SpineIn s in m_Spines)
                for (int k = 0; k < s.Spine.Pos.Length; k += 4)
                    m_Marks.Add(new float3(s.Spine.Pos[k], s.Spine.Half[k] + BesideM + 2f * s.Spine.Step));
            var tiles = new HashSet<int2>();
            foreach (float3 m in m_Marks)
            {
                int2 lo = (int2)math.floor((m.xy - m.z) / TileM), hi = (int2)math.floor((m.xy + m.z) / TileM);
                for (int x = lo.x; x <= hi.x; x++)
                    for (int y = lo.y; y <= hi.y; y++)
                        tiles.Add(new int2(x, y));
            }
            m_Tiles.AddRange(tiles);
        }

        // ---- the squares ------------------------------------------------------------------------------------------------------------

        private void ReadSquare()
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;
            int2 tile = m_Tiles[m_Tiles.Count - 1];
            m_Tiles.RemoveAt(m_Tiles.Count - 1);
            SkiGroomerSystem.ThingsJob job = m_Lookups;
            if (!job.Open(tile, m_Marks, m_Scratch, m_PropsOwed ? m_Props : null))
                return;
            m_PropsOwed = false;
            job.Update(this);
            job.WantWays = SkiStopRules.NeedPlaces;
            job.Heights = heights;
            job.Objects = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle objects);
            job.Nets = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle nets);
            m_Handle = job.Schedule(JobHandle.CombineDependencies(Dependency, objects, nets));
            m_ObjectSearch.AddStaticSearchTreeReader(m_Handle);
            m_NetSearch.AddNetSearchTreeReader(m_Handle);
            m_Terrain.AddCPUHeightReader(m_Handle);
            Dependency = m_Handle;
            m_Reading = job;
            m_Pending = true;
        }

        private void TakeSquare()
        {
            if (!m_Handle.IsCompleted)
                return;
            m_Handle.Complete();
            m_Pending = false;
            try
            {
                m_Geometry.Update(this);
                foreach (SkiGroomerSystem.FoundThing t in m_Reading.Things.AsArray())
                {
                    m_Found.Add(t);
                    if (!m_Shapes.ContainsKey(t.Prefab))
                        m_Shapes[t.Prefab] = SkiGroomerSystem.ShapeOf(t.Prefab, ref m_Geometry, m_PrefabSystem);
                }
                foreach (float3 t in m_Reading.Trees.AsArray())
                    m_Trees.Add(t);
                foreach (float4 f in m_Reading.Fence.AsArray())
                    m_Fences.Add(f);
                foreach (float h in m_Reading.FenceHalf.AsArray())
                    m_FenceHalf.Add(h);
                for (int i = 0; i < m_Reading.Ways.Length; i++)
                    SkiGroomerSystem.ThingsJob.AddFence(m_Reading.Ways[i], m_Reading.WayHalf[i], m_Ways);
            }
            finally
            {
                m_Reading.Close();
            }
        }

        // ---- the worker -------------------------------------------------------------------------------------------------------------

        private void StartWorker()
        {
            var spines = new List<SpineIn>(m_Spines);
            m_Spines.Clear();
            var found = m_Found.ToArray();
            var trees = m_Trees.ToArray();
            var fences = m_Fences.ToArray();
            var halves = m_FenceHalf.ToArray();
            var features = m_Features.ToArray();
            var ways = new List<SnowcatBox>(m_Ways);
            var shapes = new Dictionary<Entity, SkiGroomerSystem.ThingShape>(m_Shapes);
            m_Worker = Task.Run(() => Bake(spines, found, trees, fences, halves, ways, features, shapes));
        }

        private static Baked Bake(List<SpineIn> spines, SkiGroomerSystem.FoundThing[] found, float3[] trees, float4[] fences, float[] halves,
            List<SnowcatBox> ways, ParkFeatureSystem.Stood[] features, Dictionary<Entity, SkiGroomerSystem.ThingShape> shapes)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var baked = new Baked();
            var boxes = new List<SnowcatBox>();
            var pipes = new List<SnowcatPipe>();
            foreach (ParkFeatureSystem.Stood f in features)
                f.AddTo(boxes, pipes);
            foreach (SkiGroomerSystem.FoundThing t in found)
                SkiGroomerSystem.BoxesOf(shapes[t.Prefab], t, boxes, ropes: true);
            foreach (float3 t in trees)
                boxes.Add(new SnowcatBox { Center = t.xy, Axis = new float2(1f, 0f), Half = TrunkHalfM });
            for (int i = 0; i < fences.Length; i++)
                SkiGroomerSystem.ThingsJob.AddFence(fences[i], halves[i], boxes);
            var grid = new ClearGrid(boxes);
            var wayGrid = new ClearGrid(ways);
            var runs = new SpineCells();
            if (SkiStopRules.NeedPlaces)
                foreach (SpineIn s in spines)
                    runs.Add(s.Id, s.Spine, SkiRestSpots.OtherM);
            foreach (SpineIn s in spines)
            {
                List<SnowcatBox> near = grid.Near(s.Spine);
                ClearTable table = SkierClearBake.Of(s.Spine, near, pipes);
                if (SkiStopRules.NeedPlaces)
                    table.Rests = SkiRestSpots.Of(s.Id, s.Spine, table, near, wayGrid.Near(s.Spine, SkiRestSpots.WayM), runs);
                baked.Rests += table.Rests.Length;
                baked.Sections += table.Sections.Length;
                baked.Narrow += table.Narrow;
                baked.Shut += table.Shut;
                if (!table.Same(s.Was ?? new ClearTable()))
                    baked.Changed.Add(new SpineClear { Id = s.Id, Table = table });
            }
            baked.Things = boxes.Count + pipes.Count;
            baked.Ms = SkiFrameCost.Ms(t0);
            return baked;
        }

        private void TakeAnswer()
        {
            if (!m_Worker.IsCompleted)
                return;
            Task<Baked> task = m_Worker;
            m_Worker = null;
            if (task.IsFaulted && task.Exception != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(task.Exception.GetBaseException()).Throw();
            Baked b = task.Result;
            if (b.Changed.Count == 0)
                return;
            foreach (SpineClear c in b.Changed)
                m_Given[c.Id] = c.Table;
            m_Carrier.GiveClear(b.Changed);
            string line = $"Skiers [clear]: {b.Sections} place(s) on the runs where skiers keep clear of things, {b.Narrow} along the edge, {b.Shut} with no way past; {b.Rests} place(s) for a break";
            if (line != m_LastLine)
                Mod.Log.Info($"{line}; {b.Things} thing(s) known, made in {b.Ms:F1} ms on a worker");
            m_LastLine = line;
        }
    }
}
