// The cat track grade's engine half: the obstacles, the solve inputs and the base heightmap write. Only TrailSystem.TrackEarth.cs may
// name this class (gate TRAILTERRAIN). The pure solve is CatTrackGrade.cs + CatTrackGradeSolve.cs (GradeBatch).
//   * Obstacles of a rect: building lots, lift lines, and the outlines of every other run and trail but cat tracks. Solve inputs: the
//     heights and water of the rect copied now (HeightSnapshot, for the worker), or the engine's samplers (main thread).
//   * Plan: the base pre-image of the rect, the earlier pieces' after-images laid over it (the map after their writes), the re-raster,
//     the guards (water, lots, lift lines, the crossing grade, the crossed runs' bands), the after-image; a GradeHold's ground stays.
//   * Write: write, verify, pre-image back on a mismatch. TakeBack: the undo of a write (GroundPatch).
// Main thread only. Engine notes: EngineNotes/TrackBed.md

using System;
using System.Collections.Generic;
using System.Globalization;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class TrackBed
    {
        /// <summary>A lift tower's foot, center to the outer corner. A chairlift's single post stands on a 1.8 m pad (lift_tower.py pad_size).
        /// The gondola's lattice tower: base 5.2 m, 0.9 m pedestals (tram_tower.py). A tram tower: LiftAlignMath.TramBaseHalfM of its
        /// tallest member and its piers. A T-bar's round post stands on a 0.9 m footing.</summary>
        public const float ChairFootM = 1.3f, GondolaFootM = 4.4f, TBarFootM = 0.7f;
        private const float TramTopM = 60f;
        private const float LotMarginM = 24f;     // lots this far outside the rect still shape the banks inside it (GradeLots)
        private const int MaxRopeSamples = LiftClearanceSystem.MaxSamples;
        public const float WetDepthM = 0.1f;      // water deeper than this on a changed texel refuses
        private const int MaxSnapshotTexels = 4 * 1024 * 1024;   // 8 MB of heights. A bigger rect solves inline on the engine sampler

        private readonly World m_World;
        private readonly EntityManager m_Em;
        private readonly TerrainSystem m_Terrain;
        private readonly WaterSystem m_Water;
        private readonly Game.Objects.SearchSystem m_Search;
        private readonly Game.Net.SearchSystem m_NetSearch;
        private readonly SkiPrefabCatalogSystem m_Catalog;
        private readonly SkiRunOwnershipSystem m_Ownership;
        private readonly LiftCensusSystem m_Census;
        private readonly HeightmapWriter m_Writer;
        private readonly EntityQuery m_NetEdgeQuery, m_RunAreaQuery;
        private readonly WetMask m_WetMask = new WetMask();

        public TrackBed(World world, TerrainSystem terrain)
        {
            m_World = world;
            m_Em = world.EntityManager;
            m_Terrain = terrain;
            m_Water = world.GetOrCreateSystemManaged<WaterSystem>();
            m_Search = world.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_NetSearch = world.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_Catalog = world.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Ownership = world.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Census = world.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Writer = new HeightmapWriter(terrain, m_Water);
            m_NetEdgeQuery = m_Em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Net.Edge>(), ComponentType.ReadOnly<Game.Net.Curve>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_RunAreaQuery = m_Em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Areas.Area>(), ComponentType.ReadOnly<Game.Areas.Node>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        public string LastWriteLine => m_Writer.LastLine;

        public void ResetGate() => m_Writer.ResetGate();

        /// <summary>The terrain epoch after the writes of one apply: the ratings and the trail views read the ground again.</summary>
        public void NoteChanged(string why) => m_World.GetExistingSystemManaged<SkiRunCatalogSystem>()?.NoteTerrainChanged(why);

        /// <summary>The base map's texel frame, when the heightmap gate passes (logged once per distinct result by HeightmapWriter).</summary>
        public bool TryMap(out GradeMap map, out string gate) => m_Writer.TryMap(out map, out gate);

        // ------------------------------------------------------------------------------------------------------------ obstacles

        private struct BoundsIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 m_Bounds;
            public NativeList<Entity> m_Results;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (Intersect(bounds))
                    m_Results.Add(entity);
            }
        }

        /// <summary>The obstacles of the rect, before the raster: building lots, lift lines, the land outside the city, and the outlines of the other
        /// runs a cat track may cross (the raster keeps their ground, GradeRaster.Build keep, GradeParams.CrossBlendM). A new object: a worker job
        /// may hold the last. <paramref name="self"/>: a built trail being graded, left out of them.</summary>
        public GradeObstacles Obstacles(GradeMap map, int4 rect, TrailSystem trails, Entity self = default)
        {
            var obs = new GradeObstacles();
            Bounds2 area = HeightmapWriter.WorldBounds(map, rect);
            CityLand land = trails.Land();
            if (land != null && land.Touches(area.min, area.max))
                obs.Outside = land.Outside;   // immutable: the worker may ask
            var found = new NativeList<Entity>(64, Allocator.Temp);
            try
            {
                // Synchronous read (the glade tool's CensusTrees idiom, SearchSystem.cs:421-425)
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_Search.GetStaticSearchTree(readOnly: true, out JobHandle deps);
                deps.Complete();
                var it = new BoundsIterator { m_Bounds = new Bounds2(area.min - LotMarginM, area.max + LotMarginM), m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (m_Em.HasComponent<Deleted>(e) || m_Em.HasComponent<Temp>(e))
                        continue;
                    if (!m_Em.HasComponent<Game.Buildings.Building>(e) && !m_Em.HasComponent<Game.Buildings.Extension>(e))
                        continue;
                    if (!m_Em.TryGetComponent(e, out PrefabRef pr) || !m_Em.TryGetComponent(pr.m_Prefab, out BuildingData bd) ||
                        !m_Em.TryGetComponent(e, out Game.Objects.Transform tr))
                        continue;
                    float3 right = math.mul(tr.m_Rotation, new float3(1f, 0f, 0f));
                    float3 fwd = math.mul(tr.m_Rotation, new float3(0f, 0f, 1f));
                    var lot = new GradeObstacles.Lot
                    {
                        Center = tr.m_Position.xz,
                        Right = math.normalizesafe(right.xz, new float2(1f, 0f)),
                        Forward = math.normalizesafe(fwd.xz, new float2(0f, 1f)),
                        Half = (float2)bd.m_LotSize * 4f,   // BuildingUtils.CalculateCorners: lot cells of 8 m, centered
                        PlaneY = tr.m_Position.y,
                    };
                    // The ground the lot holds past its rectangle: a pad-cutting base station's runway (12 m on the line side) is the
                    // station's terrain, so a track graded there is cut away by the lot.
                    if (m_Em.TryGetComponent(pr.m_Prefab, out BuildingTerraformData td))
                    {
                        lot.HasWindow = GradeObstacles.LotWindow(td.m_Smooth, td.m_FlatX0.y, td.m_FlatZ0.y, td.m_FlatX1.y, td.m_FlatZ1.y,
                                                                 td.m_DontRaise, td.m_DontLower, out lot.WinMin, out lot.WinMax);
                        lot.PlaneY += td.m_HeightOffset;
                        lot.Cuts = !td.m_DontLower;
                        // a building raised off the ground fills nothing (BuildingUtils.CalculateLotInfo)
                        lot.Fills = !td.m_DontRaise && !(m_Em.TryGetComponent(e, out Game.Objects.Elevation up) && up.m_Elevation > 0f);
                    }
                    obs.Lots.Add(lot);
                }
            }
            finally
            {
                found.Dispose();
            }

            using (var edges = m_NetEdgeQuery.ToEntityArray(Allocator.Temp))
            using (var prefabs = m_NetEdgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int k = 0; k < edges.Length; k++)
                    if (m_Catalog.LiftLineTypes.TryGetValue(prefabs[k].m_Prefab, out LiftTypeDef def))
                        LiftEdge(edges[k], def, area, math.length(map.Cell), obs);
            }

            // Every run of ours but cat tracks: the area runs and the trails (a trail has no area entity)
            AreaOutlines(false, area, trails, obs.Runs);
            TrailOutlines(false, self, area, trails, obs.Runs, obs.Spines);
            return obs;
        }

        /// <summary>The outlines of the cat tracks whose box meets the rect, without <paramref name="self"/>: trails, and run areas of the 1.0
        /// releases that no trail stands for.</summary>
        public List<float2[]> CatTracks(GradeMap map, int4 rect, TrailSystem trails, Entity self)
        {
            var into = new List<float2[]>();
            Bounds2 area = HeightmapWriter.WorldBounds(map, rect);
            AreaOutlines(true, area, trails, into);
            TrailOutlines(true, self, area, trails, into);
            return into;
        }

        /// <summary>The run areas of the 1.0 releases whose box meets <paramref name="area"/>: the cat tracks or all the others. A shadowed
        /// area is skipped: its trails stand for it, one crossed run, not two.</summary>
        private void AreaOutlines(bool catTracks, Bounds2 area, TrailSystem trails, List<float2[]> into)
        {
            using (var runs = m_RunAreaQuery.ToEntityArray(Allocator.Temp))
            using (var prefabs = m_RunAreaQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int k = 0; k < runs.Length; k++)
                {
                    int kind = m_Ownership.KindOf(prefabs[k].m_Prefab);
                    if (kind < 0 || (kind == (int)RunKind.CatTrack) != catTracks || trails.IsShadowedArea(runs[k]))
                        continue;
                    float2[] outline = RunAreaEmit.ReadRing(m_Em, runs[k], out Bounds2 b);
                    if (outline != null && MathUtils.Intersect(b, area))
                        into.Add(outline);
                }
            }
        }

        /// <summary>The same for the trails, by their outline rings, without <paramref name="self"/>. Copies: a worker job holds them past the
        /// next trail change.</summary>
        private static void TrailOutlines(bool catTracks, Entity self, Bounds2 area, TrailSystem trails, List<float2[]> into,
                                          Dictionary<float2[], SpineLine> spines = null)
        {
            TrailRunSource source = trails.RunSource;
            int count = source.Count;
            for (int i = 0; i < count; i++)
            {
                RunSourceView v = source.Get(i);
                if (v.Run != self && v.Outline != null && v.Outline.Length >= 3 && v.Features.Known && v.Features.IsCatTrack == catTracks &&
                    MathUtils.Intersect(BoxOf(v.Outline), area))
                {
                    var ring = (float2[])v.Outline.Clone();
                    into.Add(ring);
                    if (spines != null && v.Spine != null)
                        spines[ring] = v.Spine;   // never written after it is built
                }
            }
        }

        private static Bounds2 BoxOf(float2[] ring)
        {
            float2 lo = ring[0], hi = ring[0];
            for (int k = 1; k < ring.Length; k++)
            {
                lo = math.min(lo, ring[k]);
                hi = math.max(hi, ring[k]);
            }
            return new Bounds2(lo, hi);
        }

        /// <summary>One lift edge as obstacles: each rope lane with the highest ground its carriers allow, and the towers at its ends.
        /// The clearance is the hub's low-span rule, measured the same way (LiftClearanceSystem.MeasureEdge): the carrier's lowest point
        /// over the ground at least FloorM less LowSpanTol. Near a station the floor ramps to 0 as the planner's does (ApproachFloor).
        /// <paramref name="reachM"/> = a texel's diagonal: a changed texel moves the ground that far around it.</summary>
        private void LiftEdge(Entity edge, LiftTypeDef def, Bounds2 area, float reachM, GradeObstacles obs)
        {
            if (!m_Em.TryGetComponent(edge, out Game.Net.Edge ends))
                return;
            Bezier4x3 chord = m_Em.GetComponentData<Game.Net.Curve>(edge).m_Bezier;
            float foot = reachM + (def.Id == "tram" ? math.SQRT2 * (LiftAlignMath.TramBaseHalfM(TramTopM) + LiftAlignMath.TramPierHalfM)
                                 : def.Id == "gondola" ? GondolaFootM : def.Id == "tbar" ? TBarFootM : ChairFootM);
            float margin = math.max(foot, def.GaugeHalfM + def.CarrierHalfWidthM + reachM);
            float2 lo = math.min(chord.a.xz, chord.d.xz) - margin, hi = math.max(chord.a.xz, chord.d.xz) + margin;
            if (!MathUtils.Intersect(new Bounds2(lo, hi), area))
                return;
            bool stationA = m_Census.IsStationNode(ends.m_Start), stationB = m_Census.IsStationNode(ends.m_End);
            if (!stationA)
                obs.Towers.Add(new GradeObstacles.Tower { At = chord.a.xz, Radius = foot });
            if (!stationB)
                obs.Towers.Add(new GradeObstacles.Tower { At = chord.d.xz, Radius = foot });
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(def);
            if (c == null || !m_Em.TryGetBuffer(edge, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                return;
            for (int l = 0; l < lanes.Length; l++)
            {
                Entity lane = lanes[l].m_SubLane;
                if (m_Em.HasComponent<Deleted>(lane) || !m_Em.TryGetComponent(lane, out Game.Net.Curve curve) ||
                    !m_Em.TryGetComponent(lane, out PrefabRef lanePrefab) || !CableLanePrefabs.IsHighVoltage(m_Em, lanePrefab.m_Prefab))
                    continue;
                int n = math.clamp((int)math.ceil(curve.m_Length / c.StepM), 4, MaxRopeSamples);
                var caps = new float3[n + 1];
                float2 cmin = new float2(float.MaxValue), cmax = new float2(float.MinValue);
                for (int q = 0; q <= n; q++)
                {
                    float3 rope = MathUtils.Position(curve.m_Bezier, q / (float)n);
                    float floor = c.FloorM;
                    if (stationA)
                        floor = math.min(floor, c.ApproachFloor(math.distance(rope.xz, chord.a.xz)));
                    if (stationB)
                        floor = math.min(floor, c.ApproachFloor(math.distance(rope.xz, chord.d.xz)));
                    caps[q] = new float3(rope.x, rope.y - c.CarrierDropM - math.max(0f, floor - LiftTowerPlanner.LowSpanTol(c)), rope.z);
                    cmin = math.min(cmin, rope.xz);
                    cmax = math.max(cmax, rope.xz);
                }
                obs.Lines.Add(new GradeObstacles.Line { A = cmin, B = cmax, Clearance = def.CarrierHalfWidthM + reachM, Caps = caps });
            }
        }

        // ------------------------------------------------------------------------------------------------------------ solve inputs

        /// <summary>The inputs of the full solve. <paramref name="snapshot"/>: heights and water of the rect copied now (false = the rect plus
        /// the crossed runs is over MaxSnapshotTexels). Otherwise the engine's own samplers, to be used on the main thread only.</summary>
        public bool TryInput(GradeMap map, GradePath path, float[] ground, GradeParams p, int4 rect, float reach, GradeObstacles obs, bool snapshot,
                             out GradeSolveInput input, out GradeSnapshotProbe probe)
        {
            probe = null;
            input = new GradeSolveInput { Map = map, Path = path, Ground = ground, Params = p, Rect = rect, Reach = reach, Obstacles = obs };
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return false;
            if (!snapshot)
            {
                TerrainHeightData cpu = hd;
                input.Height = w => TerrainUtils.SampleHeight(ref cpu, w);
                input.RateOrigin = new double2(-hd.offset.x, -hd.offset.z);   // as SkiRunCatalogSystem rates (TerrainSystem.cs:2619-2620)
                input.RateTexel = 1f / hd.scale.x;
                WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle wdeps);
                wdeps.Complete();
                if (water.depths.IsCreated)
                    input.IsWet = (i, j) =>
                    {
                        float2 c = map.TexelCenter(i, j);
                        return WaterUtils.SampleDepth(ref water, new float3(c.x, 0f, c.y)) > WetDepthM;
                    };
                return true;
            }
            // The region: the rect, and the entered crossed runs (the rater reads their terrain). SnapshotRect pads the lattice margin.
            var corners = new List<float2>(8);
            Bounds2 wb = HeightmapWriter.WorldBounds(map, rect);
            corners.Add(wb.min);
            corners.Add(wb.max);
            bool[] entered = GradeRaster.EnteredOutlines(path, obs.Runs);
            for (int k = 0; entered != null && k < entered.Length; k++)
                if (entered[k])
                    foreach (float2 v in obs.Runs[k])
                        corners.Add(v);
            int resX = hd.resolution.x, resZ = hd.resolution.z;
            if (!PlanGeometry.SnapshotRect(corners.ToArray(), resX, resZ, hd.scale, hd.offset, out int x0, out int z0, out int w, out int d) ||
                (long)w * d > MaxSnapshotTexels)
                return false;
            HeightSnapshot s = HeightSnapshot.Allocate(x0, z0, w, d, resX, resZ, hd.scale, hd.offset, wet: false);
            NativeArray<ushort> heights = hd.heights;
            for (int l = 0; l < d; l++)
                NativeArray<ushort>.Copy(heights, (z0 + l) * resX + x0, s.Heights, l * w, w);
            probe = new GradeSnapshotProbe { Snap = s };
            for (int k = 0; k < 8; k++)   // parity against the engine's sampler at a few path points (the [cost] line)
            {
                float2 xz = path.Xz[(int)((long)k * (path.Count - 1) / 7)];
                var wp = new float3(xz.x, 0f, xz.y);
                float a = s.Sample(wp);
                if (!float.IsNaN(a))
                    probe.ParityM = math.max(probe.ParityM, math.abs(a - TerrainUtils.SampleHeight(ref hd, wp)));
            }
            input.Height = probe.Sample;
            input.RateOrigin = s.Origin;
            input.RateTexel = s.TexelM;
            input.IsWet = FillWet(map, rect, out byte[] wet) ? (Func<int, int, bool>)((i, j) => wet[(j - rect.y) * rect.z + (i - rect.x)] != 0) : null;
            return true;
        }

        /// <summary>The wet layer of the rect (WetMask over WetDepthM at each texel center). False when there is no water layer.</summary>
        private bool FillWet(GradeMap map, int4 rect, out byte[] wet)
        {
            wet = null;
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle wdeps);
            wdeps.Complete();
            if (!water.depths.IsCreated)
                return false;
            wet = new byte[rect.z * rect.w];
            m_WetMask.Fill(ref water, rect.z, rect.w, k => map.TexelCenter(rect.x + k, rect.y).x, l => map.TexelCenter(rect.x, rect.y + l).y,
                WetDepthM, wet);
            return true;
        }

        // ------------------------------------------------------------------------------------------------------------ regrade

        /// <summary>What the regrade of a built trail reads (TrailRegrade.Solve, for a worker): the snapshot of TryInput, the other runs, and the
        /// held ground (HeldGround). False: off the map, too large, or no terrain heights.</summary>
        public bool TryRegrade(GradeMap map, TrailShape shape, SlopeBand target, TrailSystem trails, Entity self, out RegradeInput input, out GradeSnapshotProbe probe)
        {
            input = null;
            probe = null;
            SpineLine spine = TrailRules.SpineOf(shape.Pos);
            if (spine == null || !TrailRegrade.Bounds(map, shape, out int4 rect))
                return false;
            float length = spine.D[spine.D.Length - 1];
            var path = new GradePath { Xz = spine.At, S = spine.D, LengthM = length, StepM = length / (spine.D.Length - 1) };
            GradeObstacles obs = Obstacles(map, rect, trails, self);
            if (!TryInput(map, path, null, null, rect, 0f, obs, true, out GradeSolveInput g, out probe))
                return false;
            HeightSnapshot snap = probe.Snap;
            input = new RegradeInput
            {
                Map = map, Shape = shape, Ring = RunSourceRules.TrailRing(shape), Target = target, Height = g.Height, Obstacles = obs, IsWet = g.IsWet,
                RateOrigin = g.RateOrigin, RateTexel = g.RateTexel, Held = HeldGround(map, rect, trails, self), Covers = ring => InSnapshot(snap, ring),
            };
            return true;
        }

        /// <summary>The snapshot holds the heights the rater reads for this outline (its box and a margin).</summary>
        private static bool InSnapshot(HeightSnapshot snap, float2[] ring)
        {
            Bounds2 b = BoxOf(ring);
            float m = RateMarginTexels * snap.TexelM;
            return !float.IsNaN(snap.Sample(new float3(b.min.x - m, 0f, b.min.y - m))) && !float.IsNaN(snap.Sample(new float3(b.max.x + m, 0f, b.max.y + m)));
        }

        private const float RateMarginTexels = 8f, RoadSampleM = 12f, RoadEdgeM = 2f;

        /// <summary>The ground no regrade moves, as outlines: cat tracks, trails with park features (a halfpipe is shaped ground), and the ways of WayOutlines.</summary>
        private List<float2[]> HeldGround(GradeMap map, int4 rect, TrailSystem trails, Entity self)
        {
            List<float2[]> into = CatTracks(map, rect, trails, self);
            Bounds2 area = HeightmapWriter.WorldBounds(map, rect);
            TrailRunSource source = trails.RunSource;
            for (int i = 0; i < source.Count; i++)
            {
                RunSourceView v = source.Get(i);
                if (v.IsTrail && v.Run != self && v.Outline != null && v.Outline.Length >= 3 && MathUtils.Intersect(BoxOf(v.Outline), area) &&
                    trails.FeaturesOf(v.Run).Length > 0)
                    into.Add((float2[])v.Outline.Clone());
            }
            WayOutlines(area, into);
            return into;
        }

        /// <summary>The ground under every road, railway, path and snow shed at grade and under a T-bar's track whose box meets
        /// <paramref name="area"/>, as outlines. The other lifts are GradeGuards' (the rope, the towers).</summary>
        private void WayOutlines(Bounds2 area, List<float2[]> into)
        {
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(64, Allocator.Temp);
            try
            {
                var it = new BoundsIterator { m_Bounds = area, m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                    WayOutline(found[k], area, into);
            }
            finally
            {
                found.Dispose();
            }
        }

        private void WayOutline(Entity edge, Bounds2 area, List<float2[]> into)
        {
            if (!m_Em.HasComponent<Game.Net.Edge>(edge) || m_Em.HasComponent<Deleted>(edge) || m_Em.HasComponent<Temp>(edge) ||
                !m_Em.TryGetComponent(edge, out Game.Net.Curve curve) || !m_Em.TryGetComponent(edge, out PrefabRef pr))
                return;
            Bezier4x3 c = curve.m_Bezier;
            Entity prefab = pr.m_Prefab;
            float half;
            if (m_Catalog.LiftLineTypes.TryGetValue(prefab, out LiftTypeDef lift))
            {
                if (lift.Id != "tbar")
                    return;
                half = TBarRules.TrackOuterM;   // its riders stand on the ground
            }
            else
            {
                if (!m_Em.HasComponent<RoadData>(prefab) && !m_Em.HasComponent<TrackData>(prefab) && !m_Em.HasComponent<PathwayData>(prefab) &&
                    !SnowShedSystem.IsShedPrefab(m_Em, prefab))
                    return;
                bool raised = m_Em.TryGetComponent(edge, out Game.Net.Elevation el);
                bool tunnel = m_Em.TryGetComponent(edge, out Game.Net.Composition comp) && comp.m_Edge != Entity.Null &&
                              m_Em.TryGetComponent(comp.m_Edge, out NetCompositionData data) && (data.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;
                if (!PlanGeometry.RailAtGrade(raised, raised ? el.m_Elevation : float2.zero, tunnel))
                    return;
                half = (m_Em.TryGetComponent(prefab, out NetGeometryData geo) ? 0.5f * geo.m_DefaultWidth : 4f) + RoadEdgeM;
            }
            if (!MathUtils.Intersect(MathUtils.Expand(MathUtils.Bounds(c).xz, half), area))
                return;
            int n = math.clamp((int)math.ceil(curve.m_Length / RoadSampleM), 1, 64);
            var ring = new float2[2 * n + 2];
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float2 at = MathUtils.Position(c, t).xz, dir = math.normalizesafe(MathUtils.Tangent(c, t).xz, new float2(1f, 0f));
                float2 side = new float2(-dir.y, dir.x) * half;
                ring[i] = at + side;
                ring[2 * n + 1 - i] = at - side;
            }
            into.Add(ring);
        }

        /// <summary>A solved regrade on the base map, ready to write: each cell of the raster moves by what the solve moved it. Refused when the
        /// map is not the ground that was solved, or when something was built there since. Some cells differ in any case: the solve saw the
        /// ground that roads and lots lay over the map.</summary>
        public Plan PlanOf(GradeMap map, GradeRaster r, TrailSystem trails, Entity self, string label)
        {
            var plan = new Plan { Rect = new int4(r.X0, r.Z0, r.W, r.H), CutM3 = r.CutM3, FillM3 = r.FillM3 };
            GradeObstacles now = Obstacles(map, plan.Rect, trails, self);
            bool free = TrailRegrade.StillFree(map, r, now.Lots, HeldGround(map, plan.Rect, trails, self), out plan.At, out bool way);
            plan.Guard = free ? CheckGuards(map, r, now, out plan.At) : GradeGuardKind.Lot;
            if (plan.Guard != GradeGuardKind.None)
                return Refused(plan, GradeMsg.Of("WRITE_FAILED"), $"{label}: {(way ? "a way or a trail" : plan.Guard.ToString())} at ({plan.At.x:F0}, {plan.At.y:F0}) since the solve");
            plan.Pre = m_Writer.Read(plan.Rect, label + " pre-image");
            if (plan.Pre == null)
                return Refused(plan, GradeMsg.Of("TERRAIN_UNREAD"), $"{label}: the base heightmap could not be read");
            plan.After = (ushort[])plan.Pre.Clone();
            int off = 0;
            for (int t = 0; t < plan.After.Length; t++)
            {
                if (r.Zone[t] == 0)
                    continue;
                float height = map.ToHeight(plan.Pre[t]);
                if (math.abs(height - r.Before[t]) > SameGroundM)
                    off++;
                plan.After[t] = map.ToU16(height + (r.After[t] - r.Before[t]));
                if (plan.After[t] != plan.Pre[t])
                    plan.Changed++;
            }
            if (off * 4 > plan.Changed)
                return Refused(plan, GradeMsg.Of("TERRAIN_UNREAD"), $"{label}: {off} of {plan.Changed} cells are not at the height that was solved");
            plan.Line = string.Format(CultureInfo.InvariantCulture, "{0}: {1} cells to write, cut {2:F0} m3 (deepest {3:F1} m), fill {4:F0} m3 (highest {5:F1} m), {6} cell(s) off the solved height",
                label, plan.Changed, r.CutM3, r.MaxCutM, r.FillM3, r.MaxFillM, off);
            return plan;
        }

        private const float SameGroundM = 0.5f;

        // ------------------------------------------------------------------------------------------------------------ plan and write

        /// <summary>One piece's grade on the base map, ready to write (Pre = the map before this write, After = with the grade).</summary>
        public sealed class Plan
        {
            public int4 Rect;
            public ushort[] Pre, After;
            public int Changed;
            public GradeGuardKind Guard;
            public float2 At;
            public GradeMsg Refusal;   // empty when the plan may be written
            public string Line;        // the log detail
            public float CutM3, FillM3;
        }

        /// <summary>Re-rasters one piece on the base map as it will be when the earlier plans are written (their after-images laid over this
        /// rect's pre-image) and runs every guard. Writes nothing. <paramref name="hold"/> (null = none): the path is the end stretch of a
        /// built track, and this ground stays. <paramref name="self"/>: as Obstacles.</summary>
        public Plan PlanOn(GradeMap map, GradePath path, GradeProfile prof, GradeParams p, IReadOnlyList<Plan> earlier, TrailSystem trails, string label,
                           GradeHold hold = null, Entity self = default)
        {
            var plan = new Plan();
            if (!GradeRaster.Bounds(map, path, prof, p, out int4 rect, out float reach))
                return Refused(plan, GradeGuards.Reason(GradeGuardKind.OffMap), $"{label}: off the map");
            if (GradeRaster.TooLarge(rect))
                return Refused(plan, GradeGuards.Reason(GradeGuardKind.TooLarge), $"{label}: the rect is {rect.z} x {rect.w} texels, over {GradeRaster.MaxTexels}");
            var sw = System.Diagnostics.Stopwatch.StartNew();   // the stage times go to the log line (a Create's frame, check b10)
            ushort[] pre = m_Writer.Read(rect, label + " pre-image");
            if (pre == null)
                return Refused(plan, GradeMsg.Of("TERRAIN_UNREAD"), $"{label}: the base heightmap could not be read");
            for (int k = 0; earlier != null && k < earlier.Count; k++)
                Overlay(pre, rect, earlier[k].After, earlier[k].Rect);
            plan.Rect = rect;
            plan.Pre = pre;
            double readMs = sw.Elapsed.TotalMilliseconds;   // the pre-image readback and the earlier after-images laid over it
            GradeObstacles obs = Obstacles(map, rect, trails, self);
            if (hold != null)
                obs.Runs.AddRange(hold.Corridors);
            double obsMs = sw.Elapsed.TotalMilliseconds;
            GradeLots lots = GradeLots.Of(map, obs.Lots);
            GradeRaster raster = GradeRaster.Build(map, rect, path, prof, p, reach, (i, j) => map.ToHeight(pre[(j - rect.y) * rect.z + (i - rect.x)]), obs.Runs,
                                                   lots);
            hold?.Apply(map, raster);
            double rasterMs = sw.Elapsed.TotalMilliseconds;
            GradeGuardKind guard = CheckGuards(map, raster, obs, out float2 at);
            double guardsMs = sw.Elapsed.TotalMilliseconds;
            // the base map holds no building overlay, so the ground on a lot and its apron is judged in the preview only (skip = the lots)
            if (guard == GradeGuardKind.None && lots != null)
                guard = GradeSolver.LotGuard(map, path, prof, raster, p.MaxGrade, lots, out at);
            if (guard == GradeGuardKind.None && obs.Runs.Count > 0)
            {
                int steep = raster.AlongTrackSteepSample(map, path, obs.Runs, p.CrossBlendM, p.MaxGrade, lots);
                if (steep >= 0)
                {
                    guard = GradeGuardKind.CrossingSteep;
                    at = path.Xz[steep];
                }
                bool[] entered = GradeRaster.EnteredOutlines(path, obs.Runs);
                if (guard == GradeGuardKind.None && entered != null && Array.IndexOf(entered, true) >= 0 &&
                    !GradeSolver.SameBands(RateCrossed(map, raster, obs, entered, false), RateCrossed(map, raster, obs, entered, true), out string bands))
                {
                    guard = GradeGuardKind.CrossedRunBand;
                    at = path.Xz[path.Count / 2];
                    Mod.Log.Info($"Grade [apply:{label}]: {bands}");
                }
            }
            if (guard != GradeGuardKind.None)
            {
                plan.Guard = guard;
                plan.At = at;
                return Refused(plan, GradeGuards.Reason(guard), $"{label}: guard {guard} at ({at.x:F0}, {at.y:F0})");
            }
            var after = new ushort[pre.Length];
            for (int t = 0; t < after.Length; t++)
            {
                after[t] = raster.Zone[t] != 0 && raster.After[t] != raster.Before[t] ? map.ToU16(raster.After[t]) : pre[t];
                if (after[t] != pre[t])
                    plan.Changed++;
            }
            plan.After = after;
            plan.CutM3 = raster.CutM3;
            plan.FillM3 = raster.FillM3;
            double bandsMs = sw.Elapsed.TotalMilliseconds;
            plan.Line = string.Format(CultureInfo.InvariantCulture,
                "{0}: {1:F0} m track, {2}; {3} texel(s) to write; {4}; ms pre-image {5:F1}, obstacles {6:F1}, raster {7:F1}, guards {8:F1}, " +
                "bands and after-image {9:F1}, total {10:F1}",
                label, path.LengthM, raster.Describe(), plan.Changed, p.Describe(), readMs, obsMs - readMs, rasterMs - obsMs, guardsMs - rasterMs,
                bandsMs - guardsMs, sw.Elapsed.TotalMilliseconds);
            return plan;
        }

        private static Plan Refused(Plan plan, GradeMsg why, string line)
        {
            plan.Refusal = why;
            plan.Line = line;
            return plan;
        }

        /// <summary>Lays <paramref name="src"/> (rect <paramref name="srcRect"/>) over <paramref name="dst"/> (rect <paramref name="dstRect"/>)
        /// where the two rects overlap.</summary>
        internal static void Overlay(ushort[] dst, int4 dstRect, ushort[] src, int4 srcRect)
        {
            if (dst == null || src == null)
                return;
            int x0 = math.max(dstRect.x, srcRect.x), x1 = math.min(dstRect.x + dstRect.z, srcRect.x + srcRect.z);
            int z0 = math.max(dstRect.y, srcRect.y), z1 = math.min(dstRect.y + dstRect.w, srcRect.y + srcRect.w);
            for (int j = z0; j < z1; j++)
                for (int i = x0; i < x1; i++)
                    dst[(j - dstRect.y) * dstRect.z + (i - dstRect.x)] = src[(j - srcRect.y) * srcRect.z + (i - srcRect.x)];
        }

        /// <summary>Writes a plan and verifies it. On a mismatch the pre-image goes back and the result is false. A failed readback of the
        /// verify is assumed landed (logged).</summary>
        public bool Write(GradeMap map, Plan plan, string label)
        {
            if (plan.Changed == 0)
                return true;
            if (m_Writer.Write(map, plan.Rect, plan.After, label, out int mismatches))
                return true;
            if (mismatches > 0)
            {
                m_Writer.Write(map, plan.Rect, plan.Pre, label + " restore after a failed write", out int _);
                Mod.Log.Warn($"Grade [apply:{label}]: the write did not land ({mismatches} texel(s)); the pre-image was written back");
                return false;
            }
            Mod.Log.Warn($"Grade [apply:{label}]: the verify readback failed; the write is assumed to have landed");
            return true;
        }

        /// <summary>Takes the writes of <paramref name="patches"/> back, the last one first (GroundPatch.TakeBack: ground changed since stays).
        /// False when the map could not be read or written: then the patches not taken back are left in the list.</summary>
        public bool TakeBack(List<GroundPatch> patches, string label)
        {
            if (!TryMap(out GradeMap map, out string gate))
            {
                Mod.Log.Warn($"Grade [undo:{label}]: heightmap gate: {gate}; the ground stays as graded");
                return false;
            }
            int restored = 0, foreign = 0;
            bool ok = true;
            while (ok && patches.Count > 0)
            {
                GroundPatch g = patches[patches.Count - 1];
                ushort[] now = m_Writer.Read(g.Rect, label + " undo");
                if (now == null)
                {
                    ok = false;
                    break;
                }
                ushort[] back = g.TakeBack(now, out int r, out int f);
                ok = Write(map, new Plan { Rect = g.Rect, Pre = now, After = back, Changed = r }, label + " undo");
                if (!ok)
                    break;
                restored += r;
                foreign += f;
                patches.RemoveAt(patches.Count - 1);
            }
            if (restored > 0)
                NoteChanged("undo of " + label);
            Mod.Log.Info($"Grade [undo:{label}]: {restored} texel(s) back to the ground before, {foreign} changed since and kept" +
                         (ok ? "" : $"; FAILED with {patches.Count} rect(s) left"));
            return ok;
        }

        // ------------------------------------------------------------------------------------------------------------ guards

        /// <summary>Water on the changed texels, then GradeGuards.Check over every obstacle.</summary>
        private GradeGuardKind CheckGuards(GradeMap map, GradeRaster r, GradeObstacles obs, out float2 where)
        {
            obs.WetTexels.Clear();
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle wdeps);
            wdeps.Complete();
            if (water.depths.IsCreated)
            {
                for (int j = 0; j < r.H; j++)
                    for (int i = 0; i < r.W; i++)
                    {
                        if (r.Zone[j * r.W + i] == 0)
                            continue;
                        float2 c = map.TexelCenter(r.X0 + i, r.Z0 + j);
                        if (WaterUtils.SampleDepth(ref water, new float3(c.x, 0f, c.y)) > WetDepthM)
                            obs.WetTexels.Add(new int2(r.X0 + i, r.Z0 + j));
                    }
            }
            return GradeGuards.Check(map, r, obs, out where);
        }

        /// <summary>The rated band of each entered crossed run on the raster's Before (or After) terrain, the catalog's own rater.</summary>
        private sbyte[] RateCrossed(GradeMap map, GradeRaster r, GradeObstacles obs, bool[] entered, bool after)
        {
            TerrainHeightData hd = m_Terrain.GetHeightData();
            TerrainHeightData cpu = hd;
            var inp = new GradeSolveInput
            {
                Map = map, Obstacles = obs, Height = w => TerrainUtils.SampleHeight(ref cpu, w),
                RateOrigin = new double2(-hd.offset.x, -hd.offset.z), RateTexel = 1f / hd.scale.x,   // as SkiRunCatalogSystem rates (TerrainSystem.cs:2619-2620)
            };
            return GradeSolver.RateCrossed(inp, r, entered, after);
        }
    }

    /// <summary>The worker's view of the terrain: the snapshot, counting reads outside it (the result is then dropped and the solve runs
    /// again on the engine's sampler).</summary>
    internal sealed class GradeSnapshotProbe
    {
        public HeightSnapshot Snap;
        public int Misses;
        public float ParityM;   // largest |snapshot - TerrainUtils.SampleHeight| over a few path points, taken on the main thread

        public float Sample(float3 world)
        {
            float h = Snap.Sample(world);
            if (float.IsNaN(h))
            {
                Misses++;
                return 0f;
            }
            return h;
        }
    }
}
