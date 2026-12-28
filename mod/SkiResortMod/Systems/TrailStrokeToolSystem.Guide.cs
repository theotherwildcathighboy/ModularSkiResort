// The suggested line of the trail tool (partial): with "Keep to" set, a dashed line in the rating's color from the end of the stroke (before
// the press: from the cursor) to the rim of the Slope colors circle. TrailGuideRules finds it on a worker, one search at a time.
//   * The main thread copies the terrain rows and the water around the start, at most every GuideFrames and after GuideMoveM of way.
//   * The last line stays until the next one is ready. A new "Keep to" drops it at once: its color would be wrong.
//   * With Snapping, a stroke that runs along it lies on it (TrailGuideFollow). The line then stays and grows at its far end.
//   * Not for cat tracks, bowls, terrain parks, a picked trail and a handle in the hand.
// Nothing is saved. Log: one "[cost] suggested line" line per open of the tool. A failure turns the line off until the next load.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Guide.md

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private const float GuideMoveM = 10f, GuideAheadM = 12f, GuideUphillM = 10f, GuideFarM = 60f;
        private const float GuideWetDepthM = 0.1f;   // the cat track tool's threshold
        private const float GuideDashM = 8f, GuideGapM = 6f, GuideWidthM = 3f, GuideCasingM = 1.2f, GuideLiftM = 2f;
        private const float GuideOnwardM = 150f;     // a line that is followed grows when this much of it is left
        private const int GuideFrames = 6, GuideWaterFrames = 20;
        private const float GuideLotsM = 100f;       // the lots are read again after this much way, or after some seconds
        private const int GuideLotsFrames = 600;

        private sealed class GuideJob
        {
            public TrailGuideInput Input;
            public Task<TrailGuideLine> Task;
            public double Ms;
            /// <summary>The line this search continues, or null.</summary>
            public TrailGuideLine After;
            /// <summary>m_GuideKey at its start: a search from before a load or a close is dropped.</summary>
            public int Key;
        }

        private readonly TrailGuideSolver m_GuideSolver = new TrailGuideSolver();   // the one running search holds it
        private readonly WetMask m_GuideWet = new WetMask();
        private HeightSnapshot m_GuideSnap;
        private float[] m_GuideH = new float[0];
        private byte[] m_GuideFlags = new byte[0];
        private WaterSystem m_GuideWater;
        private GuideJob m_GuideJob;
        private TrailGuideInput m_GuideOf;            // what the shown answer was found for (null: no answer)
        private TrailGuideLine m_Guide;
        private readonly TrailGuideFollow m_GuideFollow = new TrailGuideFollow();
        private bool m_GuideEnded;                    // the shown line has no way on
        private int m_GuideKey;
        private Game.Objects.SearchSystem m_GuideObjects;
        private readonly List<Line3.Segment> m_GuideDashes = new List<Line3.Segment>();
        private readonly List<TrailLot> m_GuideLots = new List<TrailLot>();
        private float2 m_GuideLotsAt, m_GuideLotsAskAt;
        private NativeList<GuideLot> m_GuideLotsFound;
        private JobHandle m_GuideLotsJob;
        private bool m_GuideLotsAsked, m_GuideLotsKnown;
        private int m_GuideLotsFrame, m_GuideFrame = -GuideFrames, m_GuideWaits;
        private bool m_GuideOff;
        private int m_GuideRuns, m_GuideFound;
        private double m_GuideMs, m_GuideMaxMs, m_GuideMainMs, m_GuideMainMaxMs;

        /// <summary>No line of the wanted rating leads down from here (TrailTooltipSystem says so).</summary>
        internal bool GuideNoWay => GuideWanted && m_Guide != null && m_Guide.NoWay && m_GuideOf.Target == TargetBand;

        private bool GuideWanted => TargetBand != SlopeBand.Flat && !m_GuideOff && !CatTrackMode && !AreaMode && !ParkMode && m_HasCursor &&
            (m_Mode == Mode.Drawing ? m_Raw.Count > 0
                : m_Mode == Mode.Idle && Picked == Entity.Null && HoverHandle == HandleKind.None && !HoverIsBowl);

        /// <summary>Every update: a finished search is taken, a due one starts. A failure costs the line, not the tool.</summary>
        private void UpdateGuide()
        {
            try
            {
                StepGuide();
            }
            catch (Exception e)
            {
                GuideFailed(e);
            }
        }

        private void GuideFailed(Exception e)
        {
            m_GuideOff = true;
            ForgetGuide();
            Mod.Log.Warn($"{Tag} [guide] the suggested line is off until the next load: {e}");
        }

        private void StepGuide()
        {
            TakeGuide();
            if (!GuideWanted)
            {
                if (m_Guide != null && m_GuideJob == null)
                    ForgetGuide();
                return;
            }
            if (m_GuideJob != null || m_Frame - m_GuideFrame < GuideFrames)
                return;
            if (m_Mode == Mode.Drawing && Current != null && Current.Profile.LengthM >= RatingBandRules.PitchM && Current.Profile.Band > TargetBand)
            {
                ForgetGuide();   // the stroke is past the rating: no line can keep it
                return;
            }
            float2[] pos = m_Guide?.Pos;
            if (m_Mode == Mode.Drawing && pos != null && m_GuideOf.Target == TargetBand && m_GuideOf.WidthM == WidthM && m_GuideFollow.Near)
            {
                if (!m_GuideEnded && TrailGuideFollow.Length(pos) - m_GuideFollow.AtM < GuideOnwardM)
                    TimedGuide(pos[pos.Length - 1], math.normalizesafe(pos[pos.Length - 1] - pos[math.max(0, pos.Length - 3)]), m_GuideOf.Up, m_Guide);
                return;
            }
            GuideStart(out float2 start, out float2 ahead, out bool up);
            if (m_GuideOf != null && m_GuideOf.Target == TargetBand && m_GuideOf.Up == up && m_GuideOf.WidthM == WidthM &&
                math.distancesq(m_GuideOf.Start, start) < GuideMoveM * GuideMoveM)
                return;
            TimedGuide(start, ahead, up, null);
        }

        private void TimedGuide(float2 start, float2 ahead, bool up, TrailGuideLine after)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            LaunchGuide(start, ahead, up, after);
            double ms = SkiFrameCost.Ms(t0);
            m_GuideMainMs += ms;
            m_GuideMainMaxMs = math.max(m_GuideMainMaxMs, ms);
        }

        /// <summary>The end of the stroke and its direction, or the cursor. A stroke that climbed goes on uphill.</summary>
        private void GuideStart(out float2 start, out float2 ahead, out bool up)
        {
            start = m_Cursor;
            ahead = float2.zero;
            up = false;
            if (m_Mode != Mode.Drawing)
                return;
            TrailStrokeJoinRules.RawEnd(m_Raw, false, out start, out float2 outward, out float _);
            float2 first = m_Raw[0].xy;
            if (math.distancesq(first, start) < GuideAheadM * GuideAheadM)
                return;
            ahead = outward;
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            up = hd.isCreated && TerrainUtils.SampleHeight(ref hd, new float3(start.x, 0f, start.y)) >
                 TerrainUtils.SampleHeight(ref hd, new float3(first.x, 0f, first.y)) + GuideUphillM;
        }

        /// <summary>The cursor's move in a stroke: true when the stroke lies on the line (the samples are set). A station, a trail or a pending
        /// piece at the end wins.</summary>
        private bool FollowGuide()
        {
            try
            {
                if (m_Raw.Count <= 1)
                    m_GuideFollow.Begin();
                bool was = m_GuideFollow.On;
                bool may = Snapping && GuideWanted && m_Guide?.Pos != null && m_GuideOf.Target == TargetBand && !m_EndJoin.Joined && !EndTaken();
                if (!may)
                    m_GuideFollow.Reset();
                bool gave = !m_GuideFollow.On && m_GuideFollow.Slant(m_Raw);
                bool on = may && m_GuideFollow.Move(m_Raw, m_Guide.Pos, m_Cursor, WidthM);
                if (gave || was != on)
                    m_RawAtLive = -1;   // samples were replaced: their number says nothing
                return on;
            }
            catch (Exception e)
            {
                GuideFailed(e);
                return false;
            }
        }

        private bool EndTaken()
        {
            if (!m_EndPin.Snapped)
                return false;
            TrailStrokeJoinRules.RawEnd(m_Raw, false, out float2 end, out float2 outward, out float _);
            return TrailEditRules.Ahead(m_EndPin, end, outward).Snapped;
        }

        /// <summary><paramref name="after"/>: the line this one continues from its end, or null.</summary>
        private void LaunchGuide(float2 start, float2 ahead, bool up, TrailGuideLine after)
        {
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            if (!hd.isCreated)
                return;
            m_GuideWater ??= World.GetOrCreateSystemManaged<WaterSystem>();
            WaterSurfaceData<SurfaceWater> water = m_GuideWater.GetSurfaceData(out JobHandle waterDeps);
            if (!waterDeps.IsCompleted && m_GuideWaits++ < GuideWaterFrames)
                return;
            m_GuideWaits = 0;
            waterDeps.Complete();   // game 1.7.0f1 writes the depths on the main thread: this handle is always done
            if (!GuideLotsNear(start))
                return;   // their search runs: a later frame goes on
            m_GuideFrame = m_Frame;
            bool same = after == null && m_GuideOf != null && m_GuideOf.Target == TargetBand && m_GuideOf.Up == up && m_Guide?.Pos != null;
            var q = new TrailGuideInput
            {
                Start = start, Ahead = ahead, Up = up, WidthM = WidthM, Target = TargetBand, Onward = after != null,
                Shown = same ? math.normalizesafe(m_Guide.Pos[m_Guide.Pos.Length - 1] - start) : float2.zero,
            };
            if (m_Mode == Mode.Drawing)
            {
                TerrainHeightData at = hd;
                q.Stroke = TrailGuideRules.Tail(TrailGuideFollow.WithRest(m_Raw, after?.Pos ?? new float2[0], m_GuideFollow.AtM),
                                                p => TerrainUtils.SampleHeight(ref at, new float3(p.x, 0f, p.y)), up);
            }
            TrailGuideRules.Window(q);
            int nodes = q.Nx * q.Nz;
            if (m_GuideH.Length != nodes)
            {
                m_GuideH = new float[nodes];
                m_GuideFlags = new byte[nodes];
            }
            Array.Clear(m_GuideFlags, 0, nodes);
            q.H = m_GuideH;
            q.Flags = m_GuideFlags;
            if (water.depths.IsCreated)
                m_GuideWet.Fill(ref water, q.Nx, q.Nz, i => q.Origin.x + i * TrailGuideRules.StepM, j => q.Origin.y + j * TrailGuideRules.StepM,
                                GuideWetDepthM, m_GuideFlags);   // 1 = TrailGuideRules.Closed
            HeightSnapshot snap = GuideSnapshot(ref hd, q);
            var lots = m_GuideLots.ToArray();
            var roads = new List<float2[]>(m_Trails.MajorRoads());
            CityLand land = m_Trails.Land();   // immutable
            q.Ground = p => snap.Sample(new float3(p.x, 0f, p.y));
            var job = new GuideJob { Input = q, After = after, Key = m_GuideKey };
            job.Task = Task.Run(() =>
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int j = 0; j < q.Nz; j++)
                    for (int i = 0; i < q.Nx; i++)
                        q.H[j * q.Nx + i] = q.Ground(q.Origin + new float2(i, j) * TrailGuideRules.StepM);
                TrailGuideRules.Mark(q, lots, roads, land);
                TrailGuideLine line = m_GuideSolver.Solve(q);
                job.Ms = SkiFrameCost.Ms(t0);
                return line;
            });
            m_GuideJob = job;
        }

        /// <summary>The terrain texels under the lattice and the stroke's tail, copied row by row.</summary>
        private HeightSnapshot GuideSnapshot(ref TerrainHeightData hd, TrailGuideInput q)
        {
            int2 res = hd.resolution.xz;
            float2 min = q.Origin, max = q.Origin + new float2(q.Nx, q.Nz) * TrailGuideRules.StepM;
            foreach (float2 p in q.Stroke ?? new float2[0])
            {
                min = math.min(min, p);
                max = math.max(max, p);
            }
            float2 lo = (min + hd.offset.xz) * hd.scale.xz, hi = (max + hd.offset.xz) * hd.scale.xz;
            int2 a = math.clamp((int2)math.floor(lo) - 1, 0, res - 1), b = math.clamp((int2)math.ceil(hi) + 1, 0, res - 1), size = b - a + 1;
            if (m_GuideSnap == null || m_GuideSnap.Heights.Length < size.x * size.y)
                m_GuideSnap = HeightSnapshot.Allocate(a.x, a.y, size.x + 2, size.y + 2, res.x, res.y, hd.scale, hd.offset, wet: false);
            HeightSnapshot s = m_GuideSnap;
            s.X0 = a.x;
            s.Z0 = a.y;
            s.Width = size.x;
            s.Depth = size.y;
            s.ResX = res.x;
            s.ResZ = res.y;
            s.Scale = hd.scale;
            s.Offset = hd.offset;
            NativeArray<ushort> heights = hd.heights;
            for (int l = 0; l < size.y; l++)
                NativeArray<ushort>.Copy(heights, (a.y + l) * res.x + a.x, s.Heights, l * size.x, size.x);
            return s;
        }

        private struct GuideLot
        {
            public Entity Prefab;
            public float2 Center, Right, Forward;
            public int2 Size;
        }

        /// <summary>The building lots in a box, from the object search tree: only objects with a lot. No Burst: after a game patch the layout
        /// guard would switch the whole trail tool off for it.</summary>
        private struct GuideLotsJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Objects;
            [ReadOnly] public ComponentLookup<Game.Buildings.Building> Buildings;
            [ReadOnly] public ComponentLookup<Game.Buildings.Extension> Extensions;
            [ReadOnly] public ComponentLookup<Deleted> Gone;
            [ReadOnly] public ComponentLookup<Temp> Temps;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<BuildingData> Data;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            public Bounds2 Box;
            public NativeList<GuideLot> Lots;

            public void Execute()
            {
                var found = new NativeList<Entity>(256, Allocator.Temp);
                var near = new XzBoxCollector(Box, found) { Only = BoundsMask.HasLot };
                Objects.Iterate(ref near);
                Lots.Clear();
                for (int i = 0; i < found.Length; i++)
                {
                    Entity e = found[i];
                    if ((!Buildings.HasComponent(e) && !Extensions.HasComponent(e)) || Gone.HasComponent(e) || Temps.HasComponent(e) ||
                        !Prefabs.TryGetComponent(e, out PrefabRef prefab) || !Data.TryGetComponent(prefab.m_Prefab, out BuildingData bd) ||
                        !Transforms.TryGetComponent(e, out Game.Objects.Transform t))
                        continue;
                    Lots.Add(new GuideLot
                    {
                        Prefab = prefab.m_Prefab, Center = t.m_Position.xz, Size = bd.m_LotSize,
                        Right = math.mul(t.m_Rotation, new float3(1f, 0f, 0f)).xz, Forward = math.mul(t.m_Rotation, new float3(0f, 0f, 1f)).xz,
                    });
                }
                found.Dispose();
            }
        }

        /// <summary>The building lots around the start are known. Else a job reads them, and a later frame asks again: the main thread never
        /// waits, and the job waits only for the writers that run when it starts. Old lots near the start serve until the new ones are
        /// there.</summary>
        private bool GuideLotsNear(float2 start)
        {
            if (m_GuideLotsAsked && m_GuideLotsJob.IsCompleted)
            {
                m_GuideLotsJob.Complete();
                m_GuideLotsAsked = false;
                m_GuideLotsAt = m_GuideLotsAskAt;
                m_GuideLotsKnown = true;
                ResolveLotPrefabs();   // our lift stations (TrailStrokeToolSystem.Lots.cs)
                m_GuideLots.Clear();
                for (int i = 0; i < m_GuideLotsFound.Length; i++)
                {
                    GuideLot l = m_GuideLotsFound[i];
                    m_GuideLots.Add(TrailLot.Of(l.Center, l.Right, l.Forward, l.Size, m_LotPrefabs.TryGetValue(l.Prefab, out LotPrefab ours) && ours.Station));
                }
            }
            bool near = m_GuideLotsKnown && math.distance(m_GuideLotsAt, start) < GuideLotsM;
            if (!m_GuideLotsAsked && (!near || m_Frame - m_GuideLotsFrame >= GuideLotsFrames))
            {
                if (!m_GuideLotsFound.IsCreated)
                    m_GuideLotsFound = new NativeList<GuideLot>(256, Allocator.Persistent);
                m_GuideObjects ??= World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
                const float reach = TrailGuideRules.RadiusM + GuideLotsM + 60f;
                m_GuideLotsJob = new GuideLotsJob
                {
                    Objects = m_GuideObjects.GetStaticSearchTree(readOnly: true, out JobHandle treeDeps),
                    Buildings = GetComponentLookup<Game.Buildings.Building>(true),
                    Extensions = GetComponentLookup<Game.Buildings.Extension>(true),
                    Gone = GetComponentLookup<Deleted>(true),
                    Temps = GetComponentLookup<Temp>(true),
                    Prefabs = GetComponentLookup<PrefabRef>(true),
                    Data = GetComponentLookup<BuildingData>(true),
                    Transforms = GetComponentLookup<Game.Objects.Transform>(true),
                    Box = new Bounds2(start - reach, start + reach),
                    Lots = m_GuideLotsFound,
                }.Schedule(JobHandle.CombineDependencies(Dependency, treeDeps));
                m_GuideObjects.AddStaticSearchTreeReader(m_GuideLotsJob);
                m_GuideLotsAsked = true;
                m_GuideLotsAskAt = start;
                m_GuideLotsFrame = m_Frame;
            }
            return near;
        }

        /// <summary>The tool's handle with the lots job: a writer of a component it reads waits for it.</summary>
        private JobHandle GuideDeps(JobHandle inputDeps) =>
            m_GuideLotsAsked ? JobHandle.CombineDependencies(inputDeps, m_GuideLotsJob) : inputDeps;

        private void GuideDestroy()
        {
            m_GuideLotsJob.Complete();
            if (m_GuideLotsFound.IsCreated)
                m_GuideLotsFound.Dispose();
        }

        private void TakeGuide()
        {
            GuideJob job = m_GuideJob;
            if (job == null || !job.Task.IsCompleted)
                return;
            m_GuideJob = null;
            if (job.Key != m_GuideKey)
                return;
            if (job.Task.IsFaulted)
            {
                GuideFailed(job.Task.Exception?.GetBaseException());
                return;
            }
            m_GuideRuns++;
            m_GuideMs += job.Ms;
            m_GuideMaxMs = math.max(m_GuideMaxMs, job.Ms);
            if (!GuideWanted || job.Input.Target != TargetBand)
            {
                ForgetGuide();
                return;
            }
            TrailGuideLine found = job.Task.Result;
            if (job.After != null)
            {
                if (m_Guide != job.After)
                    return;   // the stroke has left that line meanwhile
                m_GuideEnded = found.Pos == null;
                if (m_GuideEnded)
                    return;
                var longer = new float2[m_Guide.Pos.Length + found.Pos.Length - 1];
                Array.Copy(m_Guide.Pos, longer, m_Guide.Pos.Length);
                Array.Copy(found.Pos, 1, longer, m_Guide.Pos.Length, found.Pos.Length - 1);
                m_Guide.Pos = longer;
            }
            else if (m_GuideFollow.Near && m_GuideOf.WidthM == job.Input.WidthM && !found.Past)
            {
                return;   // the stroke came near the shown line while this search ran
            }
            else
            {
                m_GuideOf = job.Input;
                m_Guide = found;
                m_GuideEnded = false;
                m_GuideFollow.Reset();
            }
            m_GuideDashes.Clear();
            if (m_Guide.Pos == null)
                return;
            m_GuideFound++;
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            float2[] pos = m_Guide.Pos;
            float next = 0f, at = 0f;   // the dashes lie on the arc, whatever the spacing of the points
            bool dash = true;
            float3 from = default;
            for (int i = 1; i < pos.Length; i++)
            {
                float len = math.distance(pos[i - 1], pos[i]);
                while (len > 0f && next <= at + len)
                {
                    float3 p = RunAreaEmit.Ground(ref hd, math.lerp(pos[i - 1], pos[i], (next - at) / len));
                    if (!dash)
                        m_GuideDashes.Add(new Line3.Segment(from, p));
                    from = p;
                    next += dash ? GuideDashM : GuideGapM;
                    dash = !dash;
                }
                at += len;
            }
        }

        /// <summary>A load: another terrain and other lots, and a failed search may be tried again.</summary>
        private void GuideLoaded()
        {
            m_GuideKey++;
            ForgetGuide();
            m_GuideOff = false;
            m_GuideLotsJob.Complete();   // of the old city
            m_GuideLotsAsked = m_GuideLotsKnown = false;
            m_GuideLots.Clear();
        }

        private void ForgetGuide()
        {
            m_Guide = null;
            m_GuideOf = null;
            m_GuideFollow.Reset();
            m_GuideDashes.Clear();
        }

        /// <summary>The dashes from the one nearest to the present start on: the line stays while the stroke moves along it.</summary>
        private void DrawGuide(TrailOverlayQueue buffer)
        {
            try
            {
                DrawDashes(buffer);
            }
            catch (Exception e)
            {
                GuideFailed(e);
            }
        }

        private void DrawDashes(TrailOverlayQueue buffer)
        {
            if (m_GuideDashes.Count == 0 || !GuideWanted || m_GuideOf.Target != TargetBand)
                return;
            GuideStart(out float2 start, out float2 _, out bool _);
            int first = 0;
            float best = float.PositiveInfinity;
            for (int i = 0; i < m_GuideDashes.Count; i++)
            {
                float d = math.distancesq(m_GuideDashes[i].a.xz, start);
                if (d < best)
                {
                    best = d;
                    first = i;
                }
            }
            if (best > GuideFarM * GuideFarM)
                return;
            // a slope inside the rating: the European table splits the Green band at 15 %
            float grade = TargetBand == SlopeBand.Green ? 0.2f : TargetBand == SlopeBand.Blue ? 0.35f : 0.55f;
            UnityEngine.Color c = SlopeBandColors.SchemeColor((byte)TargetBand, grade, SlopeBandColors.EuNow);
            c.a = 0.95f;
            var casing = new UnityEngine.Color(1f, 1f, 1f, 0.95f);
            var absolute = (OverlayRenderSystem.StyleFlags)0;   // a line painted on the ground is lost under a forest
            for (int i = first; i < m_GuideDashes.Count; i++)
            {
                Line3.Segment dash = m_GuideDashes[i];
                dash.a.y += GuideLiftM;
                dash.b.y += GuideLiftM;
                buffer.DrawLine(casing, c, GuideCasingM / 2f, absolute, dash, GuideWidthM + GuideCasingM, new float2(1f, 1f));
            }
        }

        /// <summary>The tool closes: the line goes, its cost is logged. A running search ends on its own and is dropped.</summary>
        private void GuideClosed()
        {
            m_GuideKey++;
            ForgetGuide();
            if (m_GuideRuns > 0)
                Mod.Log.Info($"{Tag} [cost] suggested line: {m_GuideRuns} search(es), {m_GuideFound} with a line; worker mean {m_GuideMs / m_GuideRuns:F1} ms, " +
                             $"max {m_GuideMaxMs:F1} ms; main thread per search mean {m_GuideMainMs / m_GuideRuns:F2} ms, max {m_GuideMainMaxMs:F2} ms");
            m_GuideRuns = m_GuideFound = 0;
            m_GuideMs = m_GuideMaxMs = m_GuideMainMs = m_GuideMainMaxMs = 0.0;
        }
    }
}
