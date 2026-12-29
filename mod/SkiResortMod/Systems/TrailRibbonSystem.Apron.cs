// The base aprons (BaseApronRules): an unjoined trail end near a lift station runs out to it as a flat groomed ribbon, so the base reads
// as one groomed area around the lift instead of round tongues short of it. One mesh per trail end, laid by TrailRibbonRules.Lay.
// Nothing is saved and nothing is charged: the runout follows the trail, the station and the obstacles at every check.
// The work runs only on a frame the trails' own build left idle, one stage per frame (gather, key, lay).
// Log: [apron] when the number of runouts changes (at most once per TerrainLogS), and the slowest stage.
// Engine notes: EngineNotes/TrailRibbonSystem.Apron.md

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        private const float ApronStepS = 1f;        // real seconds between two obstacle checks of unchanged runouts
        private const float ApronRefreshS = 3f;     // real seconds between two looks for new or gone runouts (a lift built or moved)
        private const float RoadPieceM = 8f;        // a road's curve in straight pieces this long
        private const int MaxGatherFrames = 3;      // TempJob arrays live at most 4 frames

        /// <summary>The obstacles and the terrain under one runout: buildings and extensions as lot boxes, at-grade road pieces as strips,
        /// trees and wet water probes as circles. Main-thread state is never read: every component through a read-only lookup.</summary>
        [BurstCompile]
        private struct ApronGatherJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Objects;
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Nets;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Game.Buildings.Building> Buildings;
            [ReadOnly] public ComponentLookup<Game.Buildings.Extension> Extensions;
            [ReadOnly] public ComponentLookup<BuildingData> BuildingPrefabs;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometry;
            [ReadOnly] public ComponentLookup<Game.Objects.Tree> Trees;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public ComponentLookup<Game.Net.Road> Roads;
            [ReadOnly] public ComponentLookup<Game.Net.Curve> Curves;
            [ReadOnly] public ComponentLookup<Game.Net.Composition> Compositions;
            [ReadOnly] public ComponentLookup<NetCompositionData> CompositionData;
            [ReadOnly] public WaterSurfaceData<SurfaceWater> Water;
            public int HasWater;
            [ReadOnly] public TerrainHeightData Height;
            [ReadOnly] public NativeArray<float2> SigXz;
            public Bounds2 Area;
            public NativeList<float4> Boxes;      // center xy, half extents zw
            public NativeList<float2> Axes;       // each box's local x axis
            public NativeList<float4> Circles;    // center xy, radius z, w 1 = cuts the spine
            public NativeArray<float> SigY;

            public void Execute()
            {
                for (int i = 0; i < SigXz.Length; i++)
                    SigY[i] = TerrainUtils.SampleHeight(ref Height, new float3(SigXz[i].x, 0f, SigXz[i].y));
                var found = new NativeList<Entity>(256, Allocator.Temp);
                var it = new XzBoxCollector(Area, found);
                Objects.Iterate(ref it);
                int count = 0, trees = 0;
                for (int k = 0; k < found.Length && count < BaseApronRules.MaxObstacles; k++)
                {
                    Entity e = found[k];
                    if (Deleteds.HasComponent(e) || !Transforms.TryGetComponent(e, out Game.Objects.Transform t) || !Prefabs.TryGetComponent(e, out PrefabRef pr))
                        continue;
                    if (Trees.TryGetComponent(e, out Game.Objects.Tree tree))
                    {
                        if (((int)tree.m_State & 0x30) != 0 || trees >= BaseApronRules.MaxTrees)
                            continue;   // a stump or a collected tree; a forest past the cap (its own: buildings and roads still count)
                        Circles.Add(new float4(t.m_Position.xz, BaseApronRules.TreeClearM, 0f));
                        trees++;
                        continue;
                    }
                    if (!Buildings.HasComponent(e) && !Extensions.HasComponent(e))
                        continue;
                    float2 right = math.normalizesafe(math.mul(t.m_Rotation, new float3(1f, 0f, 0f)).xz, new float2(1f, 0f));
                    float2 fwd = new float2(-right.y, right.x);
                    if (BuildingPrefabs.TryGetComponent(pr.m_Prefab, out BuildingData bd))
                    {
                        Boxes.Add(new float4(t.m_Position.xz, (float2)bd.m_LotSize * 4f + BaseApronRules.BuildingMarginM));
                        Axes.Add(right);
                        count++;
                    }
                    else if (Geometry.TryGetComponent(pr.m_Prefab, out ObjectGeometryData g))
                    {
                        float2 c = (g.m_Bounds.min.xz + g.m_Bounds.max.xz) * 0.5f;
                        float2 half = math.max(new float2(0.5f), (g.m_Bounds.max.xz - g.m_Bounds.min.xz) * 0.5f);
                        // the local z axis is the box's y: the plan's (-right.y, right.x) is the rotation's forward (a yaw only)
                        float2 fwdT = math.normalizesafe(math.mul(t.m_Rotation, new float3(0f, 0f, 1f)).xz, fwd);
                        Boxes.Add(new float4(t.m_Position.xz + right * c.x + fwdT * c.y, half + BaseApronRules.BuildingMarginM));
                        Axes.Add(right);
                        count++;
                    }
                }
                found.Clear();
                Nets.Iterate(ref it);
                for (int k = 0; k < found.Length && count < BaseApronRules.MaxObstacles; k++)
                {
                    Entity e = found[k];
                    if (Deleteds.HasComponent(e) || !Roads.HasComponent(e) || !Curves.TryGetComponent(e, out Game.Net.Curve curve) ||
                        !Compositions.TryGetComponent(e, out Game.Net.Composition comp) || !CompositionData.TryGetComponent(comp.m_Edge, out NetCompositionData ncd))
                        continue;   // a node, a path, a track
                    if ((ncd.m_Flags.m_General & (CompositionFlags.General.Tunnel | CompositionFlags.General.Elevated)) != 0)
                        continue;   // under or over the ground: the snow runs on
                    float half = ncd.m_Width * 0.5f + BaseApronRules.RoadMarginM;
                    int n = math.clamp((int)math.ceil(curve.m_Length / RoadPieceM) + 1, 2, 64);
                    float2 a = MathUtils.Position(curve.m_Bezier, 0f).xz;
                    for (int i = 1; i < n && count < BaseApronRules.MaxObstacles; i++)
                    {
                        float2 b = MathUtils.Position(curve.m_Bezier, i / (float)(n - 1)).xz;
                        float2 d = b - a;
                        float l = math.length(d);
                        if (l > 1e-3f)
                        {
                            Boxes.Add(new float4(0.5f * (a + b), 0.5f * l + half, half));   // the pieces overlap by a half width: no seam
                            Axes.Add(d / l);
                            count++;
                        }
                        a = b;
                    }
                }
                found.Dispose();
                if (HasWater == 0)
                    return;
                float step = BaseApronRules.WaterCellM;
                for (float x = Area.min.x; x <= Area.max.x && count < BaseApronRules.MaxObstacles; x += step)
                    for (float z = Area.min.y; z <= Area.max.y && count < BaseApronRules.MaxObstacles; z += step)
                    {
                        if (WaterUtils.SampleDepth(ref Water, new float3(x, 0f, z)) > 0.05f)
                        {
                            Circles.Add(new float4(x, z, BaseApronRules.WaterRadiusM, 1f));
                            count++;
                        }
                    }
            }
        }

        private sealed class Apron
        {
            public Entity Trail;
            public long Id;
            public int End;
            public GameObject Go;
            public Mesh Mesh;
            public int BaseKey, Key;        // of the state last built (or being built)
            public float Melt;
            public int ShowKey;
            public int Triangles;
        }

        /// <summary>A groomed sheet from a trail to a station: a trail end that runs out (End 0 or 1), or a station's patch from the
        /// trail's spine at Arc (End PatchEnd).</summary>
        private struct ApronCand
        {
            public Entity Trail;
            public long Id;
            public int End;
            public float2 Station;
            public float Arc;
            public StationGround Ground;
        }

        /// <summary>An apron check in flight: the gather job, then (the key moved) the layout and the drape.</summary>
        private sealed class ApronWork
        {
            public ApronCand Cand;
            public Apron A;
            public int BaseKey, Generation, Frames;
            public TrailShape Runout;       // uncut: the gather's area and the terrain signature
            public float2[] SigXz;
            public RibbonSegment Seg;
            public float Show, Melt;
            public JobHandle Gather;
            public NativeArray<float2> GXz;
            public NativeArray<float> GY;
            public NativeList<float4> Boxes, Circles;
            public NativeList<float2> Axes;
            public PendingBuild Build;      // the layout and the drape (null while the gather runs)
            public long T0;
            public double GatherMs, KeyMs, ScheduleMs;

            public void DisposeGather()
            {
                Gather.Complete();
                if (GXz.IsCreated) GXz.Dispose();
                if (GY.IsCreated) GY.Dispose();
                if (Boxes.IsCreated) Boxes.Dispose();
                if (Circles.IsCreated) Circles.Dispose();
                if (Axes.IsCreated) Axes.Dispose();
            }
        }

        private readonly Dictionary<long, Apron> m_Aprons = new Dictionary<long, Apron>();
        private readonly List<ApronCand> m_ApronCands = new List<ApronCand>();
        private ApronWork m_ApronWork;
        private Game.Objects.SearchSystem m_ApronObjects;
        private Game.Net.SearchSystem m_ApronNets;
        private WaterSystem m_ApronWater;
        private int m_ApronSeenTrails = -1, m_ApronTurn, m_ApronsLogged = -1, m_ApronBuilt, m_ApronSkipped, m_ApronStations;
        private float m_LastApronStep = -1e9f, m_LastApronRefresh = -1e9f, m_LastApronLog = -1e9f;
        private double m_ApronStageMax;
        private readonly List<float2> m_ApronTops = new List<float2>(), m_ApronBottoms = new List<float2>();

        private string ApronStatus => $"{m_Aprons.Count} base runout(s) of {m_ApronCands.Count} trail end(s) near a station, {m_ApronBuilt} build(s), " +
                                      $"{m_ApronSkipped} check(s) unchanged, slowest runout stage {m_ApronStageMax:F1} ms";

        private const int PatchEnd = 2;
        private static long ApronId(Entity e, int end) => (long)e.Index * 2 + end;
        private static long PatchId(float2 station) => -1L - (((long)math.round(station.x * 2f) << 32) + (uint)(int)math.round(station.y * 2f) & long.MaxValue);
        private readonly List<StationGround> m_ApronGrounds = new List<StationGround>(32);

        private bool m_ApronsOff;

        /// <summary>AdvanceAprons behind its own catch: a runout failure turns the runouts off until the next load (one "!!!" line) and
        /// leaves the trails' ribbons drawing.</summary>
        private void AdvanceApronsSafe()
        {
            if (m_ApronsOff)
                return;
            try
            {
                AdvanceAprons();
            }
            catch (Exception ex)
            {
                m_ApronsOff = true;
                ClearAprons();
                Mod.Log.Error($"{Tag} !!! base runout update failed, runouts off until the next load (the trails still draw): {ex}");
            }
        }

        /// <summary>One apron stage this frame (the trails' own build left it idle).</summary>
        private void AdvanceAprons()
        {
            if (m_Materials == null)
                return;   // the first trail build sets them up
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (m_ApronWork == null)
            {
                if (m_ApronSeenTrails != m_Trails.Version || now - m_LastApronRefresh >= ApronRefreshS)
                {
                    RefreshApronCands();
                    m_LastApronRefresh = now;
                    return;
                }
                StartApronCheck(now);
                return;
            }
            ApronWork w = m_ApronWork;
            if (w.Build == null)
            {
                if (!w.Gather.IsCompleted && ++w.Frames < MaxGatherFrames)
                    return;
                ApronKey(w);
                return;
            }
            if (!w.Build.Heights)
            {
                if (w.Build.Work.IsCompleted)
                    ScheduleApronDrape(w);
                return;
            }
            if (!w.Build.Job.IsCompleted && ++w.Build.WaitFrames < MaxJobWaitFrames)
                return;
            AttachApron(w);
        }

        /// <summary>The trail ends that run out now (BaseApronRules.PickStation): drops the aprons of the others.</summary>
        private void RefreshApronCands()
        {
            m_ApronSeenTrails = m_Trails.Version;
            m_ApronCands.Clear();
            m_Trails.LiftStations(m_ApronTops, m_ApronBottoms);
            m_ApronStations = m_ApronTops.Count + m_ApronBottoms.Count;
            var keep = new Dictionary<long, Entity>();
            if (m_ApronStations > 0)
            {
                IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
                var ends = new float2[2];
                foreach (TrailSystem.Entry t in trails)
                {
                    if (t.Trail.m_Kind == TrailRules.TrailBowl || t.Shape == null || t.Shape.Count < 2 || !m_Ribbons.TryGetValue(t.Entity, out Ribbon r) || r.Mesh == null)
                        continue;   // a bowl drapes its own mask; a trail without its ribbon yet waits for it
                    if (NaturalLook(t.Entity, t.Trail.m_Kind) != TrailRibbonRules.NaturalSheet)
                        continue;   // a natural trail shows the game's snow down to the station (a slide's bed is no runout)
                    ends[0] = t.Shape.Pos[0];
                    ends[1] = t.Shape.Pos[t.Shape.Count - 1];
                    float[] h = m_Trails.HeightsAt(ends);
                    BaseApronRules.Ends(h[0], h[1], out int bottom, out int top);
                    m_JoinGeo.TryGetValue(t.Entity, out JoinGeo g);
                    for (int end = 0; end < 2; end++)
                    {
                        Entity n = end == 0 ? g.N0 : g.N1;
                        if (n != Entity.Null && !BareOf(n))
                            continue;   // joined to another trail: the join carries the snow on (a natural one draws none)
                        bool isBottom = end == bottom;
                        List<float2> st = isBottom ? m_ApronBottoms : m_ApronTops;
                        float2 outward = -TrailRibbonRules.EndDirection(t.Shape, end);
                        int pick = BaseApronRules.PickStation(ends[end], outward, st, isBottom ? BaseApronRules.BaseReachM : BaseApronRules.TopReachM, StationClearM);
                        if (pick < 0)
                            continue;
                        long id = ApronId(t.Entity, end);
                        m_ApronCands.Add(new ApronCand { Trail = t.Entity, Id = id, End = end, Station = st[pick] });
                        keep[id] = t.Entity;
                    }
                }
                AddStationPatches(trails, keep);
            }
            var gone = new List<long>();
            foreach (KeyValuePair<long, Apron> kv in m_Aprons)
                if (!keep.TryGetValue(kv.Key, out Entity owner) || owner != kv.Value.Trail)
                    gone.Add(kv.Key);   // gone, or its index now names another trail
            foreach (long id in gone)
            {
                DestroyApron(m_Aprons[id]);
                m_Aprons.Remove(id);
            }
            LogAprons();
        }

        /// <summary>Each station with no runout of its own that a groomed trail connects to (StationGroundRules.Links, the riders'
        /// reach) takes one patch from the nearest such trail. A station with no groomed trail stays as the game shows it.</summary>
        private void AddStationPatches(IReadOnlyList<TrailSystem.Entry> trails, Dictionary<long, Entity> keep)
        {
            m_Trails.LiftStationGrounds(m_ApronGrounds);
            var shapes = new List<(TrailSystem.Entry t, int bottom, float bottomY)>();
            var ends = new float2[2];
            foreach (TrailSystem.Entry t in trails)
            {
                if (t.Trail.m_Kind == TrailRules.TrailBowl || t.Shape == null || t.Shape.Count < 2 || !m_Ribbons.TryGetValue(t.Entity, out Ribbon r) || r.Mesh == null
                    || NaturalLook(t.Entity, t.Trail.m_Kind) != TrailRibbonRules.NaturalSheet)
                    continue;
                ends[0] = t.Shape.Pos[0];
                ends[1] = t.Shape.Pos[t.Shape.Count - 1];
                float[] h = m_Trails.HeightsAt(ends);
                BaseApronRules.Ends(h[0], h[1], out int bottom, out _);
                shapes.Add((t, bottom, h[bottom]));
            }
            var one = new float2[1];
            Func<float2, float> heightAt = q =>
            {
                one[0] = q;
                return m_Trails.HeightsAt(one)[0];
            };
            foreach (StationGround st in m_ApronGrounds)
            {
                bool served = false;
                foreach (ApronCand c in m_ApronCands)
                    served |= math.distancesq(c.Station, st.Origin) < 1f;
                if (served)
                    continue;
                float best = float.MaxValue, bestArc = 0f;
                TrailSystem.Entry trail = null;
                foreach (var s in shapes)
                {
                    bool noNearerBase = true;
                    float2 low = s.t.Shape.Pos[s.bottom == 1 ? s.t.Shape.Count - 1 : 0];
                    foreach (float2 b in m_ApronBottoms)
                        noNearerBase &= math.distance(low, b) > SkiCarrierRules.BottomReachM;
                    if (StationGroundRules.Links(st, s.t.Shape, s.t.Trail.m_Kind, s.bottom, s.bottomY, noNearerBase, heightAt, out float arc, out float d) && d < best)
                    {
                        best = d;
                        bestArc = arc;
                        trail = s.t;
                    }
                }
                if (trail == null || StationGroundRules.Covered(st, trail.Shape, bestArc, best))
                    continue;
                TrailShape way = StationGroundRules.Patch(trail.Shape, bestArc, st);
                if (!StationGroundRules.GentleEnough(way, m_Trails.HeightsAt(way.Pos)))
                    continue;
                long id = PatchId(st.Origin);
                m_ApronCands.Add(new ApronCand { Trail = trail.Entity, Id = id, End = PatchEnd, Station = st.Origin, Arc = bestArc, Ground = st });
                keep[id] = trail.Entity;
            }
        }

        /// <summary>The base key of a runout: what it is laid from besides the obstacles (its trail's shape, look, shown share, melt and
        /// terrain as its ribbon last built them; the end; the station).</summary>
        private int ApronBaseKey(ApronCand c, Ribbon r)
        {
            unchecked
            {
                int h = r.ShapeKey;
                h = h * 31 + r.LookKey;
                h = h * 31 + r.ShowKey;
                h = h * 31 + (int)math.round(r.Melt * 1000f);
                h = h * 31 + (int)r.TerrainSig;
                h = h * 31 + c.End;
                h = h * 31 + (int)math.round(c.Arc);
                h = h * 31 + (int)math.round(c.Station.x * 4f);
                h = h * 31 + (int)math.round(c.Station.y * 4f);
                return h;
            }
        }

        /// <summary>The next runout to check: the first whose base key moved, else the next in turn once per ApronStepS. Schedules its
        /// gather job.</summary>
        private void StartApronCheck(float now)
        {
            if (m_ApronCands.Count == 0)
                return;
            int pick = -1, baseKey = 0;
            for (int i = 0; i < m_ApronCands.Count; i++)
            {
                ApronCand c = m_ApronCands[i];
                if (!m_Ribbons.TryGetValue(c.Trail, out Ribbon r) || r.Mesh == null)
                    continue;
                int k = ApronBaseKey(c, r);
                if (!m_Aprons.TryGetValue(c.Id, out Apron a) || a.BaseKey != k)
                {
                    pick = i;
                    baseKey = k;
                    break;
                }
            }
            if (pick < 0)
            {
                if (now - m_LastApronStep < ApronStepS)
                    return;
                m_ApronTurn = (m_ApronTurn + 1) % m_ApronCands.Count;
                pick = m_ApronTurn;
                if (!m_Ribbons.TryGetValue(m_ApronCands[pick].Trail, out Ribbon r0) || r0.Mesh == null)
                    return;
                baseKey = ApronBaseKey(m_ApronCands[pick], r0);
            }
            m_LastApronStep = now;
            ApronCand cand = m_ApronCands[pick];
            if (!m_Trails.IsLiveTrail(cand.Trail))
                return;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            TrailShape shape = m_Trails.ShapeOf(cand.Trail);
            TrailShape runout = cand.End == PatchEnd ? StationGroundRules.Patch(shape, cand.Arc, cand.Ground)
                : BaseApronRules.Runout(shape, cand.End, cand.Station, StationClearM, out _);
            if (runout == null)
                return;
            Ribbon rib = m_Ribbons[cand.Trail];
            TrailSnowModel model = m_Snow.ModelOf(cand.Trail);
            SkiTrail trail = EntityManager.GetComponentData<SkiTrail>(cand.Trail);
            float len = LengthOf(shape);
            RibbonSegment seg = TrailRibbonRules.SegmentAt(TrailRibbonRules.SegmentTable(model), model != null ? model.StepM : 0f,
                                                           cand.End == PatchEnd ? cand.Arc : cand.End == 1 ? len : 0f, GroomedDefault(trail.m_Kind));
            m_SigScratch.Clear();
            TrailRibbonRules.SignaturePoints(runout, m_SigScratch);
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            float wide = 0f;
            for (int i = 0; i < runout.Count; i++)
            {
                lo = math.min(lo, runout.Pos[i]);
                hi = math.max(hi, runout.Pos[i]);
                wide = math.max(wide, runout.Width[i]);
            }
            float pad = 0.5f * wide + TrailRibbonRules.FeatherM + BaseApronRules.WaterRadiusM;
            m_ApronObjects = m_ApronObjects ?? World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_ApronNets = m_ApronNets ?? World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_ApronWater = m_ApronWater ?? World.GetOrCreateSystemManaged<WaterSystem>();
            var w = new ApronWork
            {
                Cand = cand, BaseKey = baseKey, Generation = m_Generation, Runout = runout, SigXz = m_SigScratch.ToArray(),
                Seg = BaseApronRules.SegmentOf(seg), Show = ShowOf(cand.Trail), Melt = rib.Melt, T0 = t0,
            };
            m_Aprons.TryGetValue(cand.Id, out w.A);
            // Persistent: an apron waits several frames for its turn, longer than TempJob memory may live
            w.GXz = new NativeArray<float2>(w.SigXz, Allocator.Persistent);
            w.GY = new NativeArray<float>(w.SigXz.Length, Allocator.Persistent);
            w.Boxes = new NativeList<float4>(64, Allocator.Persistent);
            w.Axes = new NativeList<float2>(64, Allocator.Persistent);
            w.Circles = new NativeList<float4>(256, Allocator.Persistent);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> objects = m_ApronObjects.GetStaticSearchTree(readOnly: true, out JobHandle objDeps);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> nets = m_ApronNets.GetNetSearchTree(readOnly: true, out JobHandle netDeps);
            WaterSurfaceData<SurfaceWater> water = m_ApronWater.GetSurfaceData(out JobHandle waterDeps);
            bool hasWater = water.isCreated;
            JobHandle deps = JobHandle.CombineDependencies(objDeps, netDeps, Dependency);
            if (hasWater)
                deps = JobHandle.CombineDependencies(deps, waterDeps);
            w.Gather = new ApronGatherJob
            {
                Objects = objects, Nets = nets,
                Transforms = GetComponentLookup<Game.Objects.Transform>(true),
                Prefabs = GetComponentLookup<PrefabRef>(true),
                Buildings = GetComponentLookup<Game.Buildings.Building>(true),
                Extensions = GetComponentLookup<Game.Buildings.Extension>(true),
                BuildingPrefabs = GetComponentLookup<BuildingData>(true),
                Geometry = GetComponentLookup<ObjectGeometryData>(true),
                Trees = GetComponentLookup<Game.Objects.Tree>(true),
                Deleteds = GetComponentLookup<Deleted>(true),
                Roads = GetComponentLookup<Game.Net.Road>(true),
                Curves = GetComponentLookup<Game.Net.Curve>(true),
                Compositions = GetComponentLookup<Game.Net.Composition>(true),
                CompositionData = GetComponentLookup<NetCompositionData>(true),
                Water = water, HasWater = hasWater ? 1 : 0,
                Height = hd, SigXz = w.GXz, SigY = w.GY,
                Area = new Bounds2(lo - pad, hi + pad),
                Boxes = w.Boxes, Axes = w.Axes, Circles = w.Circles,
            }.Schedule(deps);
            m_ApronObjects.AddStaticSearchTreeReader(w.Gather);
            m_ApronNets.AddNetSearchTreeReader(w.Gather);
            if (hasWater)
                m_ApronWater.AddSurfaceReader(w.Gather);
            m_Terrain.AddCPUHeightReader(w.Gather);
            Dependency = JobHandle.CombineDependencies(Dependency, w.Gather);   // the systems writing those types wait for it
            m_ApronWork = w;
            w.GatherMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>The gather is in: the clip, the key; the layout starts on a worker thread when the key moved.</summary>
        private void ApronKey(ApronWork w)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var clip = new ApronClip();
            int sigCount;
            uint sig;
            try
            {
                w.Gather.Complete();
                for (int i = 0; i < w.Boxes.Length; i++)
                {
                    float4 b = w.Boxes[i];
                    if (!ApronClip.HoldsAny(b.xy, w.Axes[i], b.zw, m_ApronTops) && !ApronClip.HoldsAny(b.xy, w.Axes[i], b.zw, m_ApronBottoms))
                        clip.AddBox(b.xy, w.Axes[i], b.zw, 0f, true);   // a box that holds a station is its own lot: its ring stands for it
                }
                for (int i = 0; i < w.Circles.Length; i++)
                    clip.AddCircle(w.Circles[i].xy, w.Circles[i].z, w.Circles[i].w > 0.5f);
                m_Trails.LiftStationGrounds(m_ApronGrounds);
                foreach (StationGround g in m_ApronGrounds)
                    clip.AddBox(g.Center, g.AxisX, g.Half, 0f, false);   // floors, pads and walls stay free
                sigCount = w.GY.Length;
                sig = TrailRibbonRules.TerrainSignature(w.GY.ToArray(), 0, sigCount);
            }
            finally
            {
                w.DisposeGather();
            }
            int key;
            unchecked { key = (w.BaseKey * 31 + (int)clip.Hash()) * 31 + (int)sig; }
            if (w.Generation != m_Generation || !m_Trails.IsLiveTrail(w.Cand.Trail))
            {
                m_ApronWork = null;
                return;
            }
            Apron a = w.A;
            if (a != null && a.Key == key)
            {
                a.BaseKey = w.BaseKey;   // nothing it draws moved
                m_ApronSkipped++;
                m_ApronWork = null;
                return;
            }
            TrailShape shape = m_Trails.ShapeOf(w.Cand.Trail);
            bool cut;
            TrailShape runout = w.Cand.End == PatchEnd ? StationGroundRules.PlanPatch(shape, w.Cand.Arc, w.Cand.Ground, clip, out cut)
                : BaseApronRules.Plan(shape, w.Cand.End, w.Cand.Station, StationClearM, clip, out _, out cut);
            if (a == null)
            {
                a = new Apron { Trail = w.Cand.Trail, Id = w.Cand.Id, End = w.Cand.End };
                m_Aprons[w.Cand.Id] = a;
                w.A = a;
            }
            a.BaseKey = w.BaseKey;
            a.Key = key;
            a.Melt = w.Melt;
            a.ShowKey = TrailRibbonRules.ShowKey(w.Show);
            if (runout == null)
            {
                DestroyApronMesh(a);   // an obstacle right at the trail's end: no runout
                m_ApronWork = null;
                return;
            }
            float3[] keep = Array.Empty<float3>();
            RibbonSegment seg = w.Seg;
            float show = w.Show, melt = w.Melt;
            uint seed = BaseApronRules.SeedOf(w.Cand.Trail.Index, w.Cand.End);
            RibbonEnd far = BaseApronRules.FarEnd(cut);
            var near = new List<StationGround>(4);
            foreach (StationGround g in m_ApronGrounds)
                if (TrailRules.Hits(runout, g.Center, g.Radius + StationBank.BankReachM, out _))
                    near.Add(g);
            Func<float2, float> banks = StationGroundRules.Clip(near.ToArray(), runout, at => m_Trails.HeightsAt(at, false));
            Func<float2, float> clipAt = clip.Count == 0 ? banks : banks == null ? (Func<float2, float>)clip.Distance : q => math.min(clip.Distance(q), banks(q));
            w.Build = new PendingBuild
            {
                Trail = w.Cand.Trail, Generation = w.Generation, KeepCount = keep.Length, SigCount = 0,
                Work = Task.Run(() =>
                {
                    long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    RibbonPlan plan = TrailRibbonRules.Lay(runout, _ => seg, keep, seed, true, default(SlideLook), BaseApronRules.StartEnd(), far, show, melt,
                                                           BaseApronRules.FlatLiftM, clipAt);
                    int[][] tris = null;
                    int[] top = null;
                    if (plan.Rows >= 2)
                    {
                        float2 fwd = plan.Xz[plan.Cols] - plan.Xz[0], right = plan.Xz[plan.Cols - 1] - plan.Xz[0];
                        tris = TrailRibbonRules.Triangles(plan, !TrailRibbonRules.UpWinding(fwd, right));
                        top = TrailRibbonRules.TopTriangles(plan);
                    }
                    return new LaidOut { Plan = plan, Tris = tris, Top = top, All = Flat(tris), Ms = SkiFrameCost.Ms(w0) };
                }),
            };
            w.KeyMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>The layout is done: the drape jobs, registered as a CPU height reader.</summary>
        private void ScheduleApronDrape(ApronWork w)
        {
            PendingBuild p = w.Build;
            if (p.Work.IsFaulted)
            {
                m_ApronWork = null;
                Exception inner = p.Work.Exception?.GetBaseException() ?? new InvalidOperationException("runout layout failed");
                throw new InvalidOperationException($"base runout layout of {SkiLog.Ent(p.Trail)} failed on the worker thread", inner);
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            LaidOut lo = p.Work.Result;
            p.LayMs = lo.Ms;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (lo.Plan == null || lo.Plan.Rows < 2 || lo.Tris == null || lo.Plan.TopTriangles == 0 || !hd.isCreated || p.Generation != m_Generation)
            {
                if (w.A != null && p.Generation == m_Generation)
                    DestroyApronMesh(w.A);   // nothing to draw (the trail's snow is gone)
                m_ApronWork = null;
                return;
            }
            ScheduleDrape(p, lo, hd);
            m_Terrain.AddCPUHeightReader(p.Job);
            p.Heights = true;
            w.ScheduleMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>The drape is in: the mesh, attached at once.</summary>
        private void AttachApron(ApronWork w)
        {
            m_ApronWork = null;
            PendingBuild p = w.Build;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                p.Job.Complete();
                Apron a = w.A;
                if (p.Generation != m_Generation || a == null || !m_Trails.IsLiveTrail(a.Trail) || !m_Aprons.TryGetValue(a.Id, out Apron now) || now != a)
                    return;
                Mesh mesh = UploadMesh(p, "SkiTrailApron " + SkiLog.Ent(a.Trail) + " end " + a.End, out int triCount);
                EnsureMaterials();
                if (a.Go == null)
                {
                    a.Go = new GameObject("SkiTrailApron " + SkiLog.Ent(a.Trail) + " end " + a.End);
                    UnityEngine.Object.DontDestroyOnLoad(a.Go);
                    a.Go.AddComponent<MeshFilter>();
                    MeshRenderer mr = a.Go.AddComponent<MeshRenderer>();
                    SetupSnowRenderer(mr, ShadowCastingMode.Off);   // vanilla lighting inputs (TrailRibbonSystem.Render.cs)
                }
                a.Go.GetComponent<MeshFilter>().sharedMesh = mesh;
                a.Go.GetComponent<MeshRenderer>().sharedMaterials = m_Materials;
                WetTint(a.Go.GetComponent<MeshRenderer>(), a.Melt, a.ShowKey / (float)TrailRibbonRules.ShowSteps);
                a.Go.SetActive(m_Visible);
                if (a.Mesh != null && a.Mesh != mesh)
                    UnityEngine.Object.Destroy(a.Mesh);
                a.Mesh = mesh;
                a.Triangles = triCount;
                m_ApronBuilt++;
                double ms = SkiFrameCost.Ms(t0);
                double stage = Math.Max(Math.Max(ms, w.GatherMs), Math.Max(w.KeyMs, w.ScheduleMs));
                if (stage > m_ApronStageMax)
                {
                    m_ApronStageMax = stage;
                    Mod.Log.Info($"{Tag} [apron] {SkiLog.Ent(a.Trail)} end {a.End}: {p.Plan.LengthM:F0} m runout, {p.Plan.Rows} x {p.Plan.Cols} vertices, " +
                                 $"{triCount} triangles, {p.Plan.Holes} hole cell(s); main thread: gather {w.GatherMs:F1} ms, key {w.KeyMs:F1} ms, " +
                                 $"height job {w.ScheduleMs:F1} ms, mesh {ms:F1} ms (one stage per frame); layout {p.LayMs:F1} ms on a worker thread " +
                                 "(slowest runout stage so far)");
                }
                LogAprons();
            }
            finally
            {
                Dispose(p);
            }
        }

        private void LogAprons()
        {
            int drawn = 0;
            foreach (Apron a in m_Aprons.Values)
                if (a.Mesh != null)
                    drawn++;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (drawn == m_ApronsLogged || (m_ApronsLogged >= 0 && now - m_LastApronLog < TerrainLogS))
                return;
            m_ApronsLogged = drawn;
            m_LastApronLog = now;
            Mod.Log.Info($"{Tag} [apron] {drawn} base runout(s) and station patch(es) drawn, {m_ApronCands.Count} within reach of {m_ApronStations} lift station(s) " +
                         $"(base {BaseApronRules.BaseReachM:F0} m, top {BaseApronRules.TopReachM:F0} m); runtime meshes, never saved");
        }

        private static void DestroyApronMesh(Apron a)
        {
            if (a.Go != null)
                UnityEngine.Object.Destroy(a.Go);
            if (a.Mesh != null)
                UnityEngine.Object.Destroy(a.Mesh);
            a.Go = null;
            a.Mesh = null;
            a.Triangles = 0;
        }

        private static void DestroyApron(Apron a) => DestroyApronMesh(a);

        /// <summary>Drops the apron check in flight (ribbons hidden, a clear).</summary>
        private void DropApronWork()
        {
            if (m_ApronWork == null)
                return;
            ApronWork w = m_ApronWork;
            m_ApronWork = null;
            w.DisposeGather();
            if (w.Build != null)
                Dispose(w.Build);
            if (w.A != null)
                w.A.BaseKey = w.A.Key = 0;   // checked again
        }

        private void ShowAprons(bool show)
        {
            foreach (Apron a in m_Aprons.Values)
                if (a.Go != null)
                    a.Go.SetActive(show);
        }

        private void ClearAprons()
        {
            DropApronWork();
            foreach (Apron a in m_Aprons.Values)
                DestroyApron(a);
            m_Aprons.Clear();
            m_ApronCands.Clear();
            m_ApronSeenTrails = -1;
            m_ApronsLogged = -1;
        }

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeApronTypes()
        {
            GetComponentLookup<PrefabRef>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.Building>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.Extension>(isReadOnly: true);
            GetComponentLookup<BuildingData>(isReadOnly: true);
            GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            GetComponentLookup<Game.Objects.Tree>(isReadOnly: true);
            GetComponentLookup<Game.Net.Road>(isReadOnly: true);
            GetComponentLookup<Game.Net.Curve>(isReadOnly: true);
            GetComponentLookup<Game.Net.Composition>(isReadOnly: true);
            GetComponentLookup<NetCompositionData>(isReadOnly: true);
        }
    }
}
