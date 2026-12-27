// What the slide of a high snow load reaches, for the hub's row and for the blast (rules: SlicedCount.cs; the loads: SkiHazardSystem.Load.cs).
//   CountTick   counts one trail that needs it after the other, in small slices (SkiLoadCountSystem). Its row changes only when a count is
//               complete. The ones that wait for a blast come first. A trail edit or terraforming under a count starts it again.
//   CountReach  the same count at once: the player's order and the last look before a blast.
// The tests are the ones of the slide itself. EngineNotes/SlopeLoadRules.md, "The cost of a count".

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        /// <summary>One count.</summary>
        private sealed class ReachRun
        {
            public Entity Trail;
            public TrailMemo M;                  // the trail's facts, at the end aimed for the slide
            public byte Size;
            public Func<float2, float> H;
            public SkiLoadCountSystem Lists;     // makes the lists of the city in a job; null: they are copied at once
            public readonly List<SlideReachBurst.Spot> Spots = new List<SlideReachBurst.Spot>();
            public readonly List<SlideReachBurst.Line> Lines = new List<SlideReachBurst.Line>();
            public Reach Path;                   // the answer

            // a count over several frames
            public SlicedCount Work;
            public int Version, TerrainKey, Day;
            public float2 Release, ZoneEnd;
        }

        /// <summary>The largest slide of a start zone, kept because the hourly pass asks for it for every trail with deep snow.</summary>
        private struct SizeMemo
        {
            public float2 Release, ZoneEnd;
            public int TerrainKey, Day;
            public byte Size;

            public bool Of(in TrailMemo m) => Release.Equals(m.Release) && ZoneEnd.Equals(m.ZoneEnd);
        }

        private const float WarmFromM = SlopeLoadRules.HighM - 3f;   // nine hours of snow before the pass asks

        private readonly Dictionary<Entity, SizeMemo> m_SizeOf = new Dictionary<Entity, SizeMemo>();
        private readonly System.Diagnostics.Stopwatch m_CountClock = System.Diagnostics.Stopwatch.StartNew();
        private ReachRun m_Run;                  // the count in progress
        private TerrainHeightData m_SliceHeights;   // of this frame
        private int m_LoadCounts, m_SlicedCounts, m_LastSlices, m_CityBuildings, m_CityEdges;
        private double m_CountMs, m_CountMaxMs, m_LastSlicedMs, m_SliceMaxMs;
        private string m_LastParts = "";

        /// <summary>The queries of the lists, for SkiLoadCountSystem.</summary>
        internal EntityQuery CityBuildings => m_BuildingQuery;
        internal EntityQuery CityRoads => m_RoadQuery;
        internal EntityQuery CityTracks => m_TrackQuery;

        private void ResetCounts()
        {
            m_Run = null;
            m_SizeOf.Clear();
            m_LoadCounts = m_SlicedCounts = m_LastSlices = m_CityBuildings = m_CityEdges = 0;
            m_CountMs = m_CountMaxMs = m_LastSlicedMs = m_SliceMaxMs = 0.0;
            m_LastParts = "";
        }

        // ------------------------------------------------------------------------------------------------ the largest slide

        /// <summary>MaxSizeOn for the hourly pass. After terraforming the old answer holds until WarmSize comes to this trail.</summary>
        private byte LoadSize(Entity trail, in TrailMemo m) => m_SizeOf.TryGetValue(trail, out SizeMemo s) && s.Of(m) ? s.Size : TakeSize(trail, m);

        private byte TakeSize(Entity trail, in TrailMemo m)
        {
            byte size = MaxSizeOn(trail, m);
            m_SizeOf[trail] = new SizeMemo { Release = m.Release, ZoneEnd = m.ZoneEnd, TerrainKey = m_Trails.TerrainKey, Day = MorningDay, Size = size };
            return size;
        }

        /// <summary>Reads the largest slide of one trail with much snow that has none yet, or one from before today or before the last terraforming. False:
        /// there is no such trail.</summary>
        private bool WarmSize()
        {
            int terrain = m_Trails.TerrainKey, day = MorningDay;
            foreach (KeyValuePair<Entity, TrailMemo> kv in m_Memo)
            {
                if (!CanSlide(kv.Value) || (m_SizeOf.TryGetValue(kv.Key, out SizeMemo s) && s.Of(kv.Value) && s.TerrainKey == terrain && s.Day == day) ||
                    !EntityManager.TryGetComponent(kv.Key, out SkiTrailLoad had) || had.LoadM < WarmFromM)
                    continue;
                TakeSize(kv.Key, kv.Value);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------------ in slices

        /// <summary>The trail to count now: the one in progress, but not before one with a higher rank (SlopeLoadRules.CountRank).</summary>
        private Entity NextCount()
        {
            Entity next = Entity.Null;
            int rank = -1;
            if (m_Run != null && m_High.TryGetValue(m_Run.Trail, out HighLoad f) && f.Due)
            {
                next = m_Run.Trail;
                rank = SlopeLoadRules.CountRank(f.State);
            }
            foreach (KeyValuePair<Entity, HighLoad> kv in m_High)
                if (kv.Value.Due && SlopeLoadRules.CountRank(kv.Value.State) > rank)
                {
                    next = kv.Key;
                    rank = SlopeLoadRules.CountRank(kv.Value.State);
                }
            return next;
        }

        private int CountsDue()
        {
            int n = 0;
            foreach (HighLoad l in m_High.Values)
                n += l.Due ? 1 : 0;
            return n;
        }

        /// <summary>One slice of the counts that are due (SkiLoadCountSystem).</summary>
        internal void CountTick(SkiLoadCountSystem lists)
        {
            if (m_High.Count == 0 || !m_Armed || m_Disabled || !m_SeenOn)
            {
                m_Run = null;
                return;
            }
            try
            {
                EndLoadsWhenOff();
                if (m_FactsVersion != m_Trails.Version)
                    return;   // the start zones are still the ones from before the trail edit; the next hazard update reads them
                Entity next = NextCount();
                if (next == Entity.Null || !m_Memo.TryGetValue(next, out TrailMemo m) || !EntityManager.Exists(next))
                {
                    m_Run = null;
                    return;
                }
                m_SliceHeights = m_Terrain.GetHeightData(false);
                if (!m_SliceHeights.isCreated)
                    return;
                byte size = m_High[next].Want;
                int terrain = m_Trails.TerrainKey;
                ReachRun run = m_Run;
                if (run == null || run.Trail != next || run.Size != size || run.Version != m_Trails.Version || run.TerrainKey != terrain || !run.Release.Equals(m.Release) || !run.ZoneEnd.Equals(m.ZoneEnd))
                {
                    m_Run = run = new ReachRun
                    {
                        Trail = next, M = m, Size = size, H = SliceHeight, Lists = GameLayoutGuardSystem.BurstOk(nameof(SlideReachBurst)) ? lists : null,
                        Version = m_Trails.Version, TerrainKey = terrain, Day = MorningDay, Release = m.Release, ZoneEnd = m.ZoneEnd,
                    };
                    run.Work = new SlicedCount(ReachSteps(run));
                }
                if (run.Work.Run(SlicedCount.BudgetMs, () => m_CountClock.Elapsed.TotalMilliseconds))
                {
                    m_Run = null;
                    TakeCount(run, m);
                }
            }
            catch (Exception e)
            {
                TurnOff(e);
            }
            m_SliceHeights = default;
        }

        private float SliceHeight(float2 p) => TerrainUtils.SampleHeight(ref m_SliceHeights, new float3(p.x, 0f, p.y));

        /// <summary>A complete count: the row and, where the slide needs a question or none any more, the state.</summary>
        private void TakeCount(ReachRun run, in TrailMemo m)
        {
            Entity trail = run.Trail;
            HighLoad l = m_High[trail], seen = l;
            l.Size = run.Size;
            l.Path = run.Path;
            l.Due = false;
            l.SeenDay = run.Day;
            l.SeenTrails = run.Version;
            l.SeenTerrain = run.TerrainKey;
            l.SeenZone = new float4(run.Release, run.ZoneEnd);
            if (l.State == LoadHold.Ordered && l.Order.Exceeded(l.Path.HasNew, l.Size, CostOf(m)))
                AskAgain(trail, ref l);   // more than the player approved, or not known after a load
            else if (l.State == LoadHold.Auto || l.State == LoadHold.Asks)
                l.State = StateOf(0, l.Clear);
            m_High[trail] = l;
            m_LoadCounts++;
            m_SlicedCounts++;
            m_LastSlices = run.Work.Slices;
            m_LastSlicedMs = run.Work.SumMs;
            m_LastParts = run.Work.PartsText();
            m_SliceMaxMs = Math.Max(m_SliceMaxMs, run.Work.SliceMaxMs);
            if (seen.Path == null || l.State != seen.State)
                Mod.Log.Info(FormattableString.Invariant($"Hazard [load] \"{NameOf(trail)}\": {m.LoadM:F1} m of snow lies in its start zone, an avalanche of size {l.Size} reaches {l.Path.Buildings.Count} building(s), ") +
                             FormattableString.Invariant($"{l.Path.Streets.Count} road(s) or track(s), {l.Path.Lifts.Count} lift(s), {l.Path.Crossed.Count} other trail(s): {l.State} (the longest slice {run.Work.SliceMaxMs:F2} ms, ") +
                             FormattableString.Invariant($"{run.Work.SumMs:F1} ms in {run.Work.Slices} slice(s): {m_LastParts})"));
            RefreshLoads();
        }

        // ------------------------------------------------------------------------------------------------ at once

        /// <summary>What the slide of <paramref name="l"/>'s size reaches, counted now. The answer is the slide's memo.</summary>
        private TrailMemo CountReach(Entity trail, in TrailMemo m, ref HighLoad l)
        {
            if (m_Run != null && m_Run.Trail == trail)
                m_Run = null;   // its lists are older than this count
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var run = new ReachRun { Trail = trail, M = m, Size = l.Size, H = m_Trails.HeightFunc(waitForPending: false) };
            SlicedCount.All(ReachSteps(run));
            l.Path = run.Path;
            m_LoadCounts++;
            m_CountMs = SkiFrameCost.Ms(t0);
            m_CountMaxMs = Math.Max(m_CountMaxMs, m_CountMs);
            return run.M;
        }

        // ------------------------------------------------------------------------------------------------ the count

        /// <summary>The work of a count in parts, by the tests that the slide itself uses.</summary>
        private IEnumerator<CountPart> ReachSteps(ReachRun run)
        {
            Reach path = run.Path = new Reach();
            var aim = new Aim { Trail = run.Trail, M = run.M, Size = run.Size, MaxM = AvalancheSizeRules.PathM(run.Size), Snow = true, H = run.H };
            for (IEnumerator<CountPart> steps = AimSteps(aim); steps.MoveNext(); )
                yield return steps.Current;
            TrailMemo m = run.M = aim.M;
            if (m.Runout == null)
                yield break;
            yield return CountPart.City;
            BuildingBox(m, out float2 lo, out float2 hi);
            HazardSlideRules.CorridorBounds(m.Runout, m.HalfWidthM + 5f, out float2 edgeLo, out float2 edgeHi);
            if (run.Lists != null)
            {
                run.Lists.Ask(lo, hi, edgeLo, edgeHi);
                do
                    yield return CountPart.Wait;
                while (!run.Lists.Take(run.Spots, run.Lines));
                m_CityBuildings = run.Lists.CityBuildings;
                m_CityEdges = run.Lists.CityEdges;
            }
            else
                CopyCity(run, lo, hi, edgeLo, edgeHi);
            var found = new List<PathBuilding>();
            for (int i = 0; i < run.Spots.Count && AvalancheSizeRules.Buildings(run.Size) > 0; i++)
            {
                yield return CountPart.Buildings;
                ReadBuilding(m, run.Spots[i].Building, run.Spots[i].At, run.Spots[i].Turn, found);
            }
            yield return CountPart.Lifts;
            var hits = new List<PathBuilding>();
            string why = null;
            BuildingTargets(m, found, hits, ref why, out _, count: true);
            if (AvalancheSizeRules.Harms(run.Size))
            {
                var bases = new List<Entity>();   // of this count: a slide in between fills the ones of PathTargets
                var tops = new List<Entity>();
                var lines = new List<float4>();
                m_Census.CopyLiftChords(bases, tops, lines);
                for (int i = 0; i < lines.Count; i++)
                {
                    if (path.Lifts.Contains(bases[i]))
                        continue;
                    yield return CountPart.Lifts;
                    if (LiftHit(m, bases[i], tops[i], lines[i], hits))
                        path.Lifts.Add(bases[i]);
                }
            }
            path.Named = new Entity[math.min(hits.Count, MostNamed)];
            for (int i = 0; i < hits.Count; i++)
            {
                path.Buildings.Add(hits[i].Entity);
                if (i < path.Named.Length)
                    path.Named[i] = hits[i].Entity;
            }
            // the streets and tracks on which the slide would leave debris
            var samples = new float3[HazardWorldRules.EdgeSamples];
            var ground = new float[HazardWorldRules.EdgeSamples];
            var inSnow = new bool[HazardWorldRules.EdgeSamples];
            var sheds = new List<ShedBand>();
            var onGround = new List<int>(HazardWorldRules.EdgeSamples);
            var decks = new DeckReach(m);
            var streets = new HashSet<Entity>();
            for (int i = 0; i < run.Lines.Count; i++)
            {
                yield return CountPart.Streets;
                Entity edge = run.Lines[i].Edge;
                if (EntityManager.Exists(edge) && FateOf(edge, run.Lines[i].Curve, m, edgeLo, edgeHi, samples, inSnow, ground, sheds, onGround, decks, out _, out _) == RoadEdgeFate.Debris &&
                    streets.Add(StreetOf(edge)))
                    path.Streets.Add(StreetOf(edge));
            }
            if (m.Crossed != null)
                foreach (CrossedTrail c in m.Crossed)
                {
                    path.Crossed.Add(c.Trail);
                    if (run.Size >= SlopeLoadRules.TrailsFromSize && !PlayerClosedTrail(c.Trail) && !(m_Reason.TryGetValue(c.Trail, out HazardReason r) && r == HazardReason.Debris))
                        path.Trails.Add(c.Trail);
                }
        }

        /// <summary>The same lists as the ones of SlideReachBurst, in the same order, copied on the main thread.</summary>
        private void CopyCity(ReachRun run, float2 lo, float2 hi, float2 edgeLo, float2 edgeHi)
        {
            CopyBuildings();
            m_CityBuildings = m_AllBuildings.Count;
            for (int i = 0; i < m_AllBuildings.Count; i++)
                if (HazardSlideRules.InBox(m_AllTransforms[i].m_Position.xz, lo, hi))
                    run.Spots.Add(new SlideReachBurst.Spot { Building = m_AllBuildings[i], At = m_AllTransforms[i].m_Position, Turn = m_AllTransforms[i].m_Rotation });
            m_CityEdges = 0;
            foreach (EntityQuery query in new[] { m_RoadQuery, m_TrackQuery })
                using (NativeArray<Entity> edges = EdgesIn(query, out NativeArray<Game.Net.Curve> curves))
                using (curves)
                {
                    m_CityEdges += edges.Length;
                    for (int i = 0; i < edges.Length; i++)
                    {
                        Bezier4x3 b = curves[i].m_Bezier;
                        if (HazardSlideRules.CurveInBox(b.a.xz, b.b.xz, b.c.xz, b.d.xz, edgeLo, edgeHi))
                            run.Lines.Add(new SlideReachBurst.Line { Edge = edges[i], Curve = b });
                    }
                }
        }

        /// <summary>The counters for the "Hazard [cost]" line.</summary>
        private string CountCounters() => FormattableString.Invariant($"paths counted {m_LoadCounts} over {m_CityEdges} road and track edges and {m_CityBuildings} buildings: {m_SlicedCounts} in slices, ") +
            FormattableString.Invariant($"the longest slice {m_SliceMaxMs:F2} ms, the last count {m_LastSlicedMs:F1} ms in {m_LastSlices} slice(s) ({m_LastParts}); the others at once, max {m_CountMaxMs:F1} ms");
    }
}
