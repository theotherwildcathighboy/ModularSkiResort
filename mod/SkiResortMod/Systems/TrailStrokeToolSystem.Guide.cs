// The suggested line of the trail tool (partial): with "Keep to" set, a dashed line in the rating's color from the end of the stroke (before
// the press: from the cursor) to the rim of the Slope colors circle. TrailGuideRules finds it on a worker, one search at a time.
//   * The main thread copies the terrain rows and the water around the start, at most every GuideFrames and after GuideMoveM of way.
//   * The last line stays until the next one is ready. A new "Keep to" drops it at once: its color would be wrong.
//   * It is an offer: it changes no stroke. Not for cat tracks, bowls, terrain parks, a picked trail and a handle in the hand.
// Nothing is saved. Log: one "[cost] suggested line" line per open of the tool. A failure turns the line off until the next load.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Guide.md

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
        private const float GuideDashM = 8f, GuideGapM = 6f, GuideWidthM = 2.5f;
        private const int GuideFrames = 6, GuideWaterFrames = 20;
        private const float GuideLotsM = 1000f;
        private const int GuideLotsFrames = 600;

        private sealed class GuideJob
        {
            public TrailGuideInput Input;
            public Task<TrailGuideLine> Task;
            public double Ms;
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
        private readonly List<Line3.Segment> m_GuideDashes = new List<Line3.Segment>();
        private readonly List<TrailLot> m_GuideLots = new List<TrailLot>();
        private float2 m_GuideLotsAt;
        private int m_GuideLotsFrame = int.MinValue, m_GuideFrame = -GuideFrames, m_GuideWaits;
        private bool m_GuideOff;
        private int m_GuideRuns, m_GuideFound;
        private double m_GuideMs, m_GuideMaxMs, m_GuideMainMs, m_GuideMainMaxMs;

        /// <summary>No line of the wanted rating leads down from here (TrailTooltipSystem says so).</summary>
        internal bool GuideNoWay => GuideWanted && m_Guide != null && m_Guide.NoWay && m_GuideOf.Target == TargetBand;

        private bool GuideWanted => TargetBand != SlopeBand.Flat && !m_GuideOff && !CatTrackMode && !AreaMode && !ParkMode && m_HasCursor &&
            (m_Mode == Mode.Drawing ? m_Raw.Count > 0
                : m_Mode == Mode.Idle && Picked == Entity.Null && HoverHandle == HandleKind.None && !HoverIsBowl);

        /// <summary>Every update: a finished search is taken, a due one starts.</summary>
        private void UpdateGuide()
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
            GuideStart(out float2 start, out float2 ahead, out bool up);
            if (m_GuideOf != null && m_GuideOf.Target == TargetBand && m_GuideOf.Up == up && m_GuideOf.WidthM == WidthM &&
                math.distancesq(m_GuideOf.Start, start) < GuideMoveM * GuideMoveM)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            LaunchGuide(start, ahead, up);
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

        private void LaunchGuide(float2 start, float2 ahead, bool up)
        {
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            if (!hd.isCreated)
                return;
            m_GuideWater ??= World.GetOrCreateSystemManaged<WaterSystem>();
            WaterSurfaceData<SurfaceWater> water = m_GuideWater.GetSurfaceData(out JobHandle deps);
            if (!deps.IsCompleted && m_GuideWaits++ < GuideWaterFrames)
                return;   // the water is being written: the next frame asks again
            m_GuideWaits = 0;
            deps.Complete();
            m_GuideFrame = m_Frame;
            bool same = m_GuideOf != null && m_GuideOf.Target == TargetBand && m_GuideOf.Up == up && m_Guide?.Pos != null;
            var q = new TrailGuideInput
            {
                Start = start, Ahead = ahead, Up = up, WidthM = WidthM, Target = TargetBand,
                Shown = same ? math.normalizesafe(m_Guide.Pos[m_Guide.Pos.Length - 1] - start) : float2.zero,
            };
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
            GuideLotsNear(start);
            var lots = m_GuideLots.ToArray();
            var roads = new List<float2[]>(m_Trails.MajorRoads());
            CityLand land = m_Trails.Land();   // immutable
            q.Ground = p => snap.Sample(new float3(p.x, 0f, p.y));
            var job = new GuideJob { Input = q };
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

        /// <summary>The terrain texels under the lattice, copied row by row.</summary>
        private HeightSnapshot GuideSnapshot(ref TerrainHeightData hd, TrailGuideInput q)
        {
            int2 res = hd.resolution.xz;
            float2 lo = (q.Origin + hd.offset.xz) * hd.scale.xz, hi = (q.Origin + new float2(q.Nx, q.Nz) * TrailGuideRules.StepM + hd.offset.xz) * hd.scale.xz;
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

        /// <summary>The building lots around the start, read again after a long way or some seconds.</summary>
        private void GuideLotsNear(float2 start)
        {
            if (m_GuideLotsFrame != int.MinValue && m_Frame - m_GuideLotsFrame < GuideLotsFrames &&
                math.distance(m_GuideLotsAt, start) < GuideLotsM - TrailGuideRules.RadiusM - 100f)
                return;
            m_GuideLotsFrame = m_Frame;
            m_GuideLotsAt = start;
            m_GuideLots.Clear();
            EntityManager em = EntityManager;
            EntityQuery query = GetEntityQuery(ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.Exclude<Owner>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using (NativeArray<PrefabRef> prefabs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> places = query.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
                for (int i = 0; i < places.Length; i++)
                {
                    Game.Objects.Transform t = places[i];
                    if (!(math.distancesq(t.m_Position.xz, start) < GuideLotsM * GuideLotsM) || !em.TryGetComponent(prefabs[i].m_Prefab, out BuildingData bd))
                        continue;
                    m_GuideLots.Add(TrailLot.Of(t.m_Position.xz, math.mul(t.m_Rotation, new float3(1f, 0f, 0f)).xz,
                                                math.mul(t.m_Rotation, new float3(0f, 0f, 1f)).xz, bd.m_LotSize, false));
                }
        }

        private void TakeGuide()
        {
            GuideJob job = m_GuideJob;
            if (job == null || !job.Task.IsCompleted)
                return;
            m_GuideJob = null;
            if (job.Task.IsFaulted)
            {
                m_GuideOff = true;
                ForgetGuide();
                Mod.Log.Warn($"{Tag} [guide] the search failed, no suggested line until the next load: {job.Task.Exception?.GetBaseException()}");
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
            m_GuideOf = job.Input;
            m_Guide = job.Task.Result;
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
            ForgetGuide();
            m_GuideOff = false;
            m_GuideLots.Clear();
            m_GuideLotsFrame = int.MinValue;
        }

        private void ForgetGuide()
        {
            m_Guide = null;
            m_GuideOf = null;
            m_GuideDashes.Clear();
        }

        /// <summary>The dashes from the one nearest to the present start on: the line stays while the stroke moves along it.</summary>
        private void DrawGuide(TrailOverlayQueue buffer)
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
            for (int i = first; i < m_GuideDashes.Count; i++)
                buffer.DrawLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected, m_GuideDashes[i], GuideWidthM, new float2(1f, 1f));
        }

        /// <summary>The tool closes: the line goes, its cost is logged. A running search ends on its own and is dropped.</summary>
        private void GuideClosed()
        {
            ForgetGuide();
            if (m_GuideRuns > 0)
                Mod.Log.Info($"{Tag} [cost] suggested line: {m_GuideRuns} search(es), {m_GuideFound} with a line; worker mean {m_GuideMs / m_GuideRuns:F1} ms, " +
                             $"max {m_GuideMaxMs:F1} ms; main thread per search mean {m_GuideMainMs / m_GuideRuns:F2} ms, max {m_GuideMainMaxMs:F2} ms");
            m_GuideRuns = m_GuideFound = 0;
            m_GuideMs = m_GuideMaxMs = m_GuideMainMs = m_GuideMainMaxMs = 0.0;
        }
    }
}
