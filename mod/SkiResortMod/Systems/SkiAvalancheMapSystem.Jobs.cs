// SkiAvalancheMapSystem's Burst jobs: the copy of one strip of heights and water, the paths (AvalancheZoneRules.Find), what stands in them,
// the areas (AvalancheAreaRules) and the drawing. The rules are the pure files'; the structs here only hand them the native memory.

using Colossal.Collections;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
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

        private struct PathPoints : IZonePoints
        {
            [ReadOnly] public NativeArray<float3> A;
            public float3 this[int i] => A[i];
        }

        private struct SnowRows : ISlideRows
        {
            [ReadOnly] public NativeArray<SlideRow> A;
            public SlideRow this[int i] => A[i];
        }

        /// <summary>Marks the paths From..To with a building's footprint, a road or a rail line in the corridor, and the size that arrives there. A tunnel does not
        /// count, and a bridge only when the slide reaches its deck (HazardWorldRules.ClearanceM, as for a trail's slide).</summary>
        [BurstCompile]
        private struct ExposeJob : IJob
        {
            public NativeArray<AvalancheZone> Zones;
            public int From, To;
            [ReadOnly] public NativeArray<float3> Points;
            [ReadOnly] public NativeArray<SlideRow> Rows;             // the snow of asked slides; the map's own paths have none
            [ReadOnly] public NativeArray<float> Heights;
            public NativeArray<int> Exposed;
            [ReadOnly] public NativeList<OwnStretch> OwnGround;       // the ski areas
            [ReadOnly] public NativeHashSet<Entity> OwnBuildings;     // prefabs, and single merged buildings
            public NativeList<MapSlideHit> Hits;                      // for a slide (List): everything in its path, not only whether there is something
            public NativeHashSet<Entity> Hit;                         // and its buildings
            public bool List;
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
                    byte bits = 0, size = 0;
                    z.Own = OnOwnGround(z, lo - z.ApartM, hi + z.ApartM) ? (byte)1 : (byte)0;
                    found.Clear();
                    Objects.Iterate(ref search);
                    for (int i = 0; i < found.Length; i++)
                    {
                        Entity e = found[i];
                        byte arrives = AtBuilding(ref pts, z, e, out Entity prefab, out float force, out float along);
                        Add(AvalancheZone.Building, arrives, ref bits, ref size);
                        if (arrives == 0)
                            continue;
                        if (OwnBuildings.Contains(prefab) || OwnBuildings.Contains(e))
                            z.Own = 1;
                        if (!List)
                            continue;
                        Hits.Add(new MapSlideHit { Entity = e, Prefab = prefab, Slide = k, Kind = AvalancheZone.Building, Size = arrives, Force = force, AlongM = along });
                        Hit.Add(e);
                    }
                    found.Clear();
                    search.Only = 0;
                    Nets.Iterate(ref search);
                    for (int i = 0; i < found.Length; i++)
                    {
                        Entity e = found[i];
                        byte kind = Roads.HasComponent(e) ? AvalancheZone.Road : Trains.HasComponent(e) || Trams.HasComponent(e) ? AvalancheZone.Track : (byte)0;
                        if (kind == 0 && !List)
                            continue;
                        byte arrives = AtNet(ref pts, z, e);
                        Add(kind, arrives, ref bits, ref size);
                        if (List && arrives != 0)
                            Hits.Add(new MapSlideHit { Entity = e, Slide = k, Kind = kind, Size = arrives });   // kind 0: a path or another line
                    }
                    if (z.Own != 0)
                        bits = size = 0;   // the ski area's own avalanches run here
                    z.Exposed = bits;
                    z.Arrives = size;
                    Zones[k] = z;
                    Exposed[0] += (bits & AvalancheZone.Building) != 0 ? 1 : 0;
                    Exposed[1] += (bits & AvalancheZone.Road) != 0 ? 1 : 0;
                    Exposed[2] += (bits & AvalancheZone.Track) != 0 ? 1 : 0;
                    Exposed[2 + AvalancheAreaRules.ClassOf(size)] += bits != 0 ? 1 : 0;
                }
            }

            private static void Add(byte kind, byte arrives, ref byte bits, ref byte size)
            {
                if (arrives == 0 || kind == 0)
                    return;
                bits |= kind;
                size = (byte)math.max((int)size, arrives);
            }

            /// <summary>The path's corridor touches a trail or a lift line. <paramref name="lo"/>, <paramref name="hi"/>: its box.</summary>
            private bool OnOwnGround(in AvalancheZone z, float2 lo, float2 hi)
            {
                for (int s = 0; s < OwnGround.Length; s++)
                {
                    OwnStretch own = OwnGround[s];
                    if (math.any(math.max(own.A, own.B) + own.HalfM < lo) || math.any(math.min(own.A, own.B) - own.HalfM > hi))
                        continue;
                    for (int i = z.From; i + 1 < z.From + z.Count; i++)
                        if (MapSlideRules.OnStretch(Points[i].xz, Points[i + 1].xz, z.ApartM, own))
                            return true;
                }
                return false;
            }

            private byte AtBuilding(ref PathPoints pts, in AvalancheZone z, Entity e, out Entity prefab, out float force, out float along)
            {
                prefab = Entity.Null;
                force = along = 0f;
                if (!Buildings.HasComponent(e) || !Transforms.TryGetComponent(e, out Transform t) || !Prefabs.TryGetComponent(e, out PrefabRef p) ||
                    !Geometry.TryGetComponent(p.m_Prefab, out ObjectGeometryData g))
                    return 0;
                prefab = p.m_Prefab;
                HazardSlideRules.Footprint(t.m_Position, t.m_Rotation, g.m_Bounds.min.xz, g.m_Bounds.max.xz, out float2 c0, out float2 c1, out float2 c2, out float2 c3);
                if (z.RowCount == 0)
                    return AvalancheAreaRules.Arrives(ref pts, z, c0, c1, c2, c3, out force, out along);
                var rows = new SnowRows { A = Rows };
                return AvalancheAreaRules.Arrives(ref rows, z, SlideWidthRules.Toe(ref rows, z), c0, c1, c2, c3, out force, out along);
            }

            private byte AtNet(ref PathPoints pts, in AvalancheZone z, Entity e)
            {
                if (!Curves.TryGetComponent(e, out Curve c))
                    return 0;   // a node: its edges count
                bool raised = false;
                if (Compositions.TryGetComponent(e, out Composition comp) && CompositionData.TryGetComponent(comp.m_Edge, out NetCompositionData data))
                {
                    if ((data.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0)
                        return 0;
                    raised = (data.m_Flags.m_General & CompositionFlags.General.Elevated) != 0 || ((data.m_Flags.m_Left | data.m_Flags.m_Right) & CompositionFlags.Side.Raised) != 0;
                }
                const int last = HazardWorldRules.EdgeSamples - 1;
                var rows = new SnowRows { A = Rows };
                SlideToe toe = SlideWidthRules.Toe(ref rows, z);
                var tally = new HazardWorldRules.DeckTally();
                for (int i = 0; i <= last; i++)
                {
                    float3 p = MathUtils.Position(c.m_Bezier, i / (float)last);
                    byte arrives = z.RowCount == 0 ? AvalancheAreaRules.Arrives(ref pts, z, p.xz) : AvalancheAreaRules.Arrives(ref rows, z, toe, p.xz);
                    // the height only of a road on pillars or walls: the grid is too coarse for a road cut into a slope
                    tally.Add(i == 0 || i == last, z.Size, arrives, raised && arrives != 0 ? p.y - GroundAt(p.xz) : 0f);
                }
                return tally.Arrives;
            }

            private float GroundAt(float2 p)
            {
                var ground = new Grid { H = Heights };
                return AvalancheZoneRules.HeightAt(ref ground, p);
            }
        }

        /// <summary>The buildings of a slide's path with a person inside (vanilla's own test for the people a destroyed building traps:
        /// AddHealthProblemSystem.cs:416).</summary>
        [BurstCompile]
        private struct InsideJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<CurrentBuilding> At;
            [ReadOnly] public NativeHashSet<Entity> Hit;
            public NativeHashSet<Entity> Inside;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<CurrentBuilding> at = chunk.GetNativeArray(ref At);
                for (int i = 0; i < at.Length; i++)
                    if (Hit.Contains(at[i].m_CurrentBuilding))
                        Inside.Add(at[i].m_CurrentBuilding);
            }
        }

        private struct AreaGrid : IAreaGrid
        {
            [ReadOnly] public NativeArray<float> H;
            public NativeArray<byte> C, S;
            public NativeList<AreaLine> Lines;

            public float Height(int cell) => H[cell];
            public byte Class(int cell) => C[cell];
            public void SetClass(int cell, byte c) => C[cell] = c;
            public byte Spare(int cell) => S[cell];
            public void SetSpare(int cell, byte c) => S[cell] = c;
            public void AddLine(in AreaLine line) => Lines.Add(line);
        }

        private struct AreaRow : IAreaRow
        {
            public NativeArray<float> A;
            public float this[int x] { get => A[x]; set => A[x] = value; }
        }

        /// <summary>One piece of the areas' work: exposed paths From..To into the raster, or closing pass From, or the lines of the rows From..To.</summary>
        [BurstCompile]
        private struct AreaJob : IJob
        {
            public Step Do;
            public int From, To;
            [ReadOnly] public NativeArray<float> Heights;
            [ReadOnly] public NativeArray<AvalancheZone> Zones;
            [ReadOnly] public NativeArray<float3> Points;
            public NativeArray<byte> Classes, Spare;
            public NativeList<AreaLine> Lines;

            public void Execute()
            {
                var grid = new AreaGrid { H = Heights, C = Classes, S = Spare, Lines = Lines };
                switch (Do)
                {
                    case Step.Paint:
                        var pts = new PathPoints { A = Points };
                        for (int k = From; k < To; k++)
                            if (Zones[k].Arrives != 0)
                                AvalancheAreaRules.Paint(ref grid, ref pts, Zones[k]);
                        break;
                    case Step.Close:
                        AvalancheAreaRules.Close(ref grid, From);
                        break;
                    case Step.Shape:
                        var low = new AreaRow { A = new NativeArray<float>(AvalancheZoneRules.Cells, Allocator.Temp) };
                        var high = new AreaRow { A = new NativeArray<float>(AvalancheZoneRules.Cells, Allocator.Temp) };
                        AvalancheAreaRules.Shape(ref grid, From, To, ref low, ref high);
                        break;
                }
            }
        }

        /// <summary>Draws the areas. Each line gets a box as high as its ground (SkiSlopeOverlaySystem.BufferView): the vanilla boxes are as high
        /// as the whole terrain, and thousands of them cost many ms of GPU time.</summary>
        [BurstCompile]
        private struct DrawJob : IJob
        {
            [ReadOnly] public NativeArray<AreaLine> Lines;
            public float LineScale;
            public bool TightBoxes;
            public OverlayRenderSystem.Buffer Overlay;

            public void Execute()
            {
                SkiSlopeOverlaySystem.BufferView view = TightBoxes ? UnsafeUtility.As<OverlayRenderSystem.Buffer, SkiSlopeOverlaySystem.BufferView>(ref Overlay) : default;
                float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                for (int pass = 0; pass < 2; pass++)   // the edge over the fill
                    for (int i = 0; i < Lines.Length; i++)
                    {
                        AreaLine l = Lines[i];
                        if (l.Class == 0 != (pass == 1))
                            continue;
                        float4 c = AvalancheZoneColors.Of(l.Class);
                        var color = new Color(c.x, c.y, c.z, c.w);
                        float y = 0.5f * (l.YLo + l.YHi);
                        var line = new Line3.Segment(new float3(l.A.x, y, l.A.y), new float3(l.B.x, y, l.B.y));
                        float2 round = l.Class == 0 ? 1f : 0f;
                        OverlayRenderSystem.Buffer to = TightBoxes
                            ? new OverlayRenderSystem.Buffer(view.ProjectedCurves, view.AbsoluteCurves, view.CustomMeshes, view.TextMeshes, view.Bounds, l.YLo, l.YHi - l.YLo)
                            : Overlay;
                        to.DrawLine(color, color, 0f, OverlayRenderSystem.StyleFlags.Projected, line, AvalancheZoneColors.Width(l, LineScale), round);
                        lo = math.min(lo, l.YLo);
                        hi = math.max(hi, l.YHi);
                    }
                if (!TightBoxes || hi < lo)
                    return;
                OverlayRenderSystem.BoundsData bounds = view.Bounds.value;   // the buffer writes a box's height as its top: the real top
                bounds.m_CurveBounds.min.y = math.min(bounds.m_CurveBounds.min.y, lo);
                bounds.m_CurveBounds.max.y = math.max(bounds.m_CurveBounds.max.y, hi);
                view.Bounds.value = bounds;
            }
        }
    }
}
