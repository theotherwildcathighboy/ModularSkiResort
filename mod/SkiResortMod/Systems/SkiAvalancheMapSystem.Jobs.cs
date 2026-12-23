// SkiAvalancheMapSystem's Burst jobs: the copy of one strip of heights and water, the paths (AvalancheZoneRules.Find), what stands in them,
// and the drawing (AvalancheZoneColors.Draw). The rules are the pure files'; the structs here only hand them the native memory.

using Colossal.Collections;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiAvalancheMapSystem
    {
        /// <summary>The grid rows FromZ..ToZ: each cell's height and whether water covers it.</summary>
        [BurstCompile]
        private struct CopyJob : IJob
        {
            [ReadOnly] public TerrainHeightData Terrain;
            [ReadOnly] public WaterSurfaceData<SurfaceWater> Water;
            public int FromZ, ToZ;
            public NativeArray<float> Heights;
            public NativeArray<byte> Flags;

            public void Execute()
            {
                NativeArray<ushort> h = Terrain.heights;
                int row = Terrain.resolution.x;
                for (int z = FromZ; z < ToZ; z++)
                    for (int x = 0; x < AvalancheZoneRules.Cells; x++)
                    {
                        int cell = z * AvalancheZoneRules.Cells + x;
                        int texel = (z * AvalancheZoneRules.TexelsPerCell + AvalancheZoneRules.Texel) * row + x * AvalancheZoneRules.TexelsPerCell + AvalancheZoneRules.Texel;
                        float y = h[texel] / Terrain.scale.y - Terrain.offset.y;
                        float2 p = AvalancheZoneRules.CellAt(cell);
                        Heights[cell] = y;
                        Flags[cell] = WaterUtils.SampleDepth(ref Water, new float3(p.x, y, p.y)) > AvalancheZoneRules.WetM ? AvalancheZoneRules.Wet : (byte)0;
                    }
            }
        }

        private struct Grid : IZoneGrid
        {
            [ReadOnly] public NativeArray<float> H;
            public NativeArray<byte> F;
            public NativeArray<int> O;
            public NativeList<AvalancheZone> Zones;
            public NativeList<float3> Points;

            public float Height(int cell) => H[cell];
            public byte Flags(int cell) => F[cell];
            public void SetFlags(int cell, byte flags) => F[cell] = flags;
            public int Order(int i) => O[i];
            public void SetOrder(int i, int cell) => O[i] = cell;
            public void AddZone(in AvalancheZone zone) => Zones.Add(zone);
            public void AddPoint(float3 p) => Points.Add(p);
        }

        private struct Buckets : IZoneBuckets
        {
            public NativeArray<int> A;
            public int this[int i] { get => A[i]; set => A[i] = value; }
        }

        private struct SlidePoints : ISlidePoints
        {
            public NativeArray<float2> A;
            public float2 this[int i] { get => A[i]; set => A[i] = value; }
        }

        /// <summary>Marks the start cells of the rows FromZ..ToZ; the last strip also sorts them.</summary>
        [BurstCompile]
        private struct MarkJob : IJob
        {
            [ReadOnly] public NativeArray<float> Heights;
            public NativeArray<byte> Flags;
            public NativeArray<int> Order;
            public NativeArray<ZoneCounts> Counts;
            public int FromZ, ToZ;

            public void Execute()
            {
                var grid = new Grid { H = Heights, F = Flags, O = Order };
                AvalancheZoneRules.Mark(ref grid, FromZ, ToZ);
                if (ToZ < AvalancheZoneRules.Cells)
                    return;
                var buckets = new Buckets { A = new NativeArray<int>(AvalancheZoneRules.HeightBuckets, Allocator.Temp) };
                Counts[0] = new ZoneCounts { StartCells = AvalancheZoneRules.Sort(ref grid, ref buckets) };
            }
        }

        /// <summary>The next paths, at most Walks tried.</summary>
        [BurstCompile]
        private struct FindJob : IJob
        {
            [ReadOnly] public NativeArray<float> Heights;
            public NativeArray<byte> Flags;
            [ReadOnly] public NativeArray<int> Order;
            public NativeList<AvalancheZone> Zones;
            public NativeList<float3> Points;
            public NativeArray<ZoneCounts> Counts;
            public int Walks;

            public void Execute()
            {
                var grid = new Grid { H = Heights, F = Flags, O = Order, Zones = Zones, Points = Points };
                int n = SlidePathRules.WalkPoints(AvalancheSizeRules.PathM(AvalancheSizeRules.Max));
                var raw = new SlidePoints { A = new NativeArray<float2>(n, Allocator.Temp) };
                var path = new SlidePoints { A = new NativeArray<float2>(n, Allocator.Temp) };
                var line = new SlidePoints { A = new NativeArray<float2>(n, Allocator.Temp) };
                ZoneCounts c = Counts[0];
                AvalancheZoneRules.Find(ref grid, ref c, Walks, ref raw, ref path, ref line);
                Counts[0] = c;
            }
        }

        /// <summary>What a path's box holds: buildings, or roads and rails. The tree skips every branch without them.</summary>
        private struct BoxSearch : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 Box;
            public BoundsMask Only;   // 0: everything
            public NativeList<Entity> Found;

            public bool Intersect(QuadTreeBoundsXZ b) => (Only == 0 || (b.m_Mask & Only) != 0) && MathUtils.Intersect(b.m_Bounds.xz, Box);

            public void Iterate(QuadTreeBoundsXZ b, Entity e)
            {
                if (Intersect(b))
                    Found.Add(e);
            }
        }

        private struct PathPoints : ISlidePoints
        {
            [ReadOnly] public NativeArray<float3> A;
            public float2 this[int i] { get => A[i].xz; set { } }
        }

        /// <summary>Marks the paths From..To with a building's footprint, a road or a rail line in the corridor. A tunnel and a bridge on pillars do not
        /// count: a slide passes over or under them.</summary>
        [BurstCompile]
        private struct ExposeJob : IJob
        {
            public NativeArray<AvalancheZone> Zones;
            public int From, To;
            [ReadOnly] public NativeArray<float3> Points;
            public NativeArray<int> Exposed;
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Objects, Nets;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometry;
            [ReadOnly] public ComponentLookup<Curve> Curves;
            [ReadOnly] public ComponentLookup<Road> Roads;
            [ReadOnly] public ComponentLookup<TrainTrack> Trains;
            [ReadOnly] public ComponentLookup<TramTrack> Trams;
            [ReadOnly] public ComponentLookup<Composition> Compositions;
            [ReadOnly] public ComponentLookup<NetCompositionData> CompositionData;

            public void Create(SkiAvalancheMapSystem s)
            {
                Buildings = s.GetComponentLookup<Building>(true);
                Transforms = s.GetComponentLookup<Transform>(true);
                Prefabs = s.GetComponentLookup<PrefabRef>(true);
                Geometry = s.GetComponentLookup<ObjectGeometryData>(true);
                Curves = s.GetComponentLookup<Curve>(true);
                Roads = s.GetComponentLookup<Road>(true);
                Trains = s.GetComponentLookup<TrainTrack>(true);
                Trams = s.GetComponentLookup<TramTrack>(true);
                Compositions = s.GetComponentLookup<Composition>(true);
                CompositionData = s.GetComponentLookup<NetCompositionData>(true);
            }

            public void Update(SkiAvalancheMapSystem s)
            {
                Buildings.Update(s);
                Transforms.Update(s);
                Prefabs.Update(s);
                Geometry.Update(s);
                Curves.Update(s);
                Roads.Update(s);
                Trains.Update(s);
                Trams.Update(s);
                Compositions.Update(s);
                CompositionData.Update(s);
            }

            public void Execute()
            {
                var found = new NativeList<Entity>(256, Allocator.Temp);
                var pts = new PathPoints { A = Points };
                for (int k = From; k < To; k++)
                {
                    AvalancheZone z = Zones[k];
                    float2 lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                    for (int i = z.From; i < z.From + z.Count; i++)
                    {
                        lo = math.min(lo, Points[i].xz);
                        hi = math.max(hi, Points[i].xz);
                    }
                    var search = new BoxSearch { Box = new Bounds2(lo - z.ReachM, hi + z.ReachM), Only = BoundsMask.HasLot, Found = found };
                    byte bits = 0;
                    found.Clear();
                    Objects.Iterate(ref search);
                    for (int i = 0; i < found.Length && bits == 0; i++)
                        if (BuildingIn(ref pts, z, found[i]))
                            bits = AvalancheZone.Building;
                    found.Clear();
                    search.Only = 0;
                    Nets.Iterate(ref search);
                    for (int i = 0; i < found.Length; i++)
                    {
                        Entity e = found[i];
                        byte kind = Roads.HasComponent(e) ? AvalancheZone.Road : Trains.HasComponent(e) || Trams.HasComponent(e) ? AvalancheZone.Track : (byte)0;
                        if (kind != 0 && (bits & kind) == 0 && NetIn(ref pts, z, e))
                            bits |= kind;
                    }
                    z.Exposed = bits;
                    Zones[k] = z;
                    Exposed[0] += (bits & AvalancheZone.Building) != 0 ? 1 : 0;
                    Exposed[1] += (bits & AvalancheZone.Road) != 0 ? 1 : 0;
                    Exposed[2] += (bits & AvalancheZone.Track) != 0 ? 1 : 0;
                    Exposed[3] += bits != 0 ? 1 : 0;
                }
            }

            private bool BuildingIn(ref PathPoints pts, in AvalancheZone z, Entity e)
            {
                if (!Buildings.HasComponent(e) || !Transforms.TryGetComponent(e, out Transform t) || !Prefabs.TryGetComponent(e, out PrefabRef p) ||
                    !Geometry.TryGetComponent(p.m_Prefab, out ObjectGeometryData g))
                    return false;
                HazardSlideRules.Footprint(t.m_Position, t.m_Rotation, g.m_Bounds.min.xz, g.m_Bounds.max.xz, out float2 c0, out float2 c1, out float2 c2, out float2 c3);
                return AvalancheZoneRules.Reaches(ref pts, z, c0, c1, c2, c3);
            }

            private bool NetIn(ref PathPoints pts, in AvalancheZone z, Entity e)
            {
                if (!Curves.TryGetComponent(e, out Curve c))
                    return false;   // a node: its edges count
                if (Compositions.TryGetComponent(e, out Composition comp) && CompositionData.TryGetComponent(comp.m_Edge, out NetCompositionData data) &&
                    (data.m_Flags.m_General & (CompositionFlags.General.Tunnel | CompositionFlags.General.Elevated)) != 0)
                    return false;
                float r2 = z.ReachM * z.ReachM;
                for (int i = 0; i < HazardWorldRules.EdgeSamples; i++)
                    if (AvalancheZoneRules.Dist2(ref pts, z, MathUtils.Position(c.m_Bezier, i / (float)(HazardWorldRules.EdgeSamples - 1)).xz) <= r2)
                        return true;
                return false;
            }
        }

        private struct ShownZones : IZoneList
        {
            [ReadOnly] public NativeArray<AvalancheZone> Zones;
            [ReadOnly] public NativeArray<float3> Points;
            public int Count => Zones.Length;
            public AvalancheZone Zone(int i) => Zones[i];
            public float3 Point(int i) => Points[i];
        }

        private struct Sink : ITrailOverlaySink
        {
            public OverlayRenderSystem.Buffer Overlay;

            public void Draw(in TrailOverlayCmd c)
            {
                var color = new Color(c.Fill.x, c.Fill.y, c.Fill.z, c.Fill.w);
                Overlay.DrawLine(color, color, 0f, (OverlayRenderSystem.StyleFlags)c.Style, new Line3.Segment(c.A, c.B), c.Width, c.Round);
            }
        }

        [BurstCompile]
        private struct DrawJob : IJob
        {
            [ReadOnly] public NativeArray<AvalancheZone> Zones;
            [ReadOnly] public NativeArray<float3> Points;
            public float LineScale;
            public OverlayRenderSystem.Buffer Overlay;

            public void Execute()
            {
                var zones = new ShownZones { Zones = Zones, Points = Points };
                var sink = new Sink { Overlay = Overlay };
                AvalancheZoneColors.Draw(ref zones, LineScale, ref sink);
            }
        }
    }
}
