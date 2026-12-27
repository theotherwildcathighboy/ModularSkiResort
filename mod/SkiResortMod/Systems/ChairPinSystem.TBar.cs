// The T-bar in the chair mover: loaded bars lean and slide so that their riders' feet stay on the snow (TBarRules.PoseOnLane). The mover job
// reads no terrain. The reach is baked every ReachStepM along the up lane: at once when the arrays are rebuilt (riders must not jump), and
// again by a Burst job every RebakeFrames per line, so a changed terrain shows within seconds. New snow under the riders bakes at once.
// Which bars are loaded comes from SkiRiderSystem at every pass and is not saved. A city without a T-bar pays one int test per carrier.
// Threading: every array here is written on the main thread after MoverCompleteJob, which completes the bake job too. The bake reads the
// terrain heights as a registered CPU reader and never waits for them.
// Engine notes: EngineNotes/ChairPinSystem.Mover.md ("The T-bar")

using System;
using System.Collections.Generic;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        /// <summary>Render frames between two bakes of one line.</summary>
        private const int RebakeFrames = 300;
        /// <summary>Feet farther than this from the snow are logged, m.</summary>
        private const float FeetOffLogM = 0.05f;
        private const int ReachLogStepCm = 10;

        /// <summary>One T-bar loop: its lane and where its bars lie in the mover's chair list and in the bar list.</summary>
        private struct TBarLoop
        {
            public TBarLane Lane;
            public int Loop, ChairFirst, BarFirst, BarCount;
            public int LiftFirst, LiftCount;   // the snow under the riders, one value per row of the track (m_TBarLift)
            public uint LiftStamp;             // TBarTrackSystem.LiftStampOf of those values
            public double ClockS;   // this pass's clock (the release ease)
        }

        private struct TBarBar
        {
            public byte Loaded;
            public double ReleasedAt;   // clock seconds, -1 = not lately
            public float EmptyYaw;
        }

        private struct ReachList : ITBarReach
        {
            public NativeArray<float> Array;
            public float Get(int index) => Array[index];
        }

        /// <summary>The terrain under the riders, plus the drawn snow there. AtM = the rope point's meters past the track's first row.</summary>
        private struct SnowGround : ITBarGround
        {
            public TerrainHeightData Heights;
            public ReachList Lifts;
            public int LiftFirst, LiftCount;
            public float2 Rope, Dir;
            public float AtM;

            public float HeightAt(float2 xz) =>
                TerrainUtils.SampleHeight(ref Heights, new float3(xz.x, 0f, xz.y)) +
                TBarTrackRules.LiftAlong(ref Lifts, LiftFirst, LiftCount, AtM + math.dot(xz - Rope, Dir));
        }

        /// <summary>The raw reach of a pulling bar every ReachStepM along one up lane, then the least and the most until the riders step off, and
        /// where on the lane they are.</summary>
        [BurstCompile]
        private struct BakeReachJob : IJob
        {
            [ReadOnly] public NativeArray<FlatSegment> Segments;
            [ReadOnly] public TerrainHeightData Heights;
            public int SegFirst, SegCount;
            public double Length;
            public TBarLane Lane;
            [ReadOnly] public NativeArray<float> Lifts;
            public int LiftFirst, LiftCount;
            public int OutFirst;
            public NativeArray<float> Out;   // the mover's array (rebuild) or the job's own
            public NativeArray<float> Range;

            public void Execute()
            {
                var segments = new NativeSegments { Array = Segments };
                var ground = new SnowGround { Heights = Heights, Lifts = new ReachList { Array = Lifts }, LiftFirst = LiftFirst, LiftCount = LiftCount };
                float min = float.MaxValue, max = float.MinValue, minAt = 0f, maxAt = 0f;
                for (int i = 0; i < Lane.Count; i++)
                {
                    float u = i * TBarRules.ReachStepM;
                    LiftLoopSampler.Sample(ref segments, SegFirst, SegCount, (Lane.StartS + u) % Length, out float3 rope, out float3 tangent);
                    ground.Rope = rope.xz;
                    ground.Dir = math.normalizesafe(tangent.xz, new float2(0f, 1f));
                    ground.AtM = u - TBarTrackRules.PathFromM;
                    float reach = TBarRules.RawReach(ref ground, rope, ground.Dir);
                    Out[OutFirst + i] = reach;
                    if (u < TBarRules.LoadEaseFromM || u > Lane.TopM - TBarRules.UnloadFromM)
                        continue;
                    if (reach < min)
                    {
                        min = reach;
                        minAt = u;
                    }
                    if (reach > max)
                    {
                        max = reach;
                        maxAt = u;
                    }
                }
                Range[0] = min;
                Range[1] = max;
                Range[2] = minAt;
                Range[3] = maxAt;
            }
        }

        private NativeList<TBarLoop> m_TBars;
        private NativeList<TBarBar> m_TBarBars;
        private NativeList<float> m_TBarReach, m_TBarLift;
        private NativeArray<float> m_TBarBake, m_TBarRange;
        private JobHandle m_TBarHandle;
        private int m_TBarBaking = -1, m_TBarNext, m_TBarFrames;   // the T-bar loop in the job, the next one, frames since the last
        private bool m_TBarUnbaked;                                // no heights yet at the rebuild
        private TerrainSystem m_TBarTerrain;
        private readonly HashSet<Entity> m_TBarLoaded = new HashSet<Entity>();
        private readonly Dictionary<Entity, double> m_TBarReleased = new Dictionary<Entity, double>();
        private readonly Dictionary<Entity, int> m_TBarLogged = new Dictionary<Entity, int>();   // base station -> the last logged miss, cm

        private void TBarOnCreate()
        {
            m_TBars = new NativeList<TBarLoop>(4, Allocator.Persistent);
            m_TBarBars = new NativeList<TBarBar>(64, Allocator.Persistent);
            m_TBarReach = new NativeList<float>(512, Allocator.Persistent);
            m_TBarLift = new NativeList<float>(512, Allocator.Persistent);
            m_TBarRange = new NativeArray<float>(4, Allocator.Persistent);
            m_TBarTerrain = World.GetOrCreateSystemManaged<TerrainSystem>();
        }

        private void TBarDispose()
        {
            m_TBarHandle.Complete();
            m_TBarBaking = -1;
            m_TBars.Dispose();
            m_TBarBars.Dispose();
            m_TBarReach.Dispose();
            m_TBarLift.Dispose();
            m_TBarRange.Dispose();
            if (m_TBarBake.IsCreated)
                m_TBarBake.Dispose();
        }

        /// <summary>Per load (MoverReset, after MoverCompleteJob).</summary>
        private void TBarReset()
        {
            m_TBarLoaded.Clear();
            m_TBarReleased.Clear();
            m_TBarLogged.Clear();
            m_TBarNext = m_TBarFrames = 0;
            m_TBarUnbaked = false;
        }

        /// <summary>The bake of the last frame: its reaches become the mover's. The mover job is complete.</summary>
        private void TBarCompleteBake()
        {
            if (m_TBarBaking < 0)
                return;
            m_TBarHandle.Complete();
            int at = m_TBarBaking;
            m_TBarBaking = -1;
            if (at >= m_TBars.Length)
                return;
            TBarLoop t = m_TBars[at];
            NativeArray<float>.Copy(m_TBarBake, 0, m_TBarReach.AsArray(), t.Lane.First, t.Lane.Count);
            LogReach(t);
        }

        /// <summary>The T-bar loops of a fresh flat copy (EnsureMoverArrays): each one's lane, its bars, and its reaches at once.</summary>
        private void TBarArrays()
        {
            TBarVersion++;
            m_TBars.Clear();
            m_TBarBars.Clear();
            m_TBarReach.Clear();
            m_TBarLift.Clear();
            m_TBarUnbaked = false;
            int chairFirst = 0;
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                int count = math.min(loop.m_Chairs.Count, math.min(loop.m_Offsets.Count, loop.m_Drops.Count));
                loop.m_TBar = -1;
                if (loop.m_TypeIndex >= 0 && SkiCatalog.LiftByIndex(loop.m_TypeIndex)?.Id == "tbar")
                {
                    loop.m_TBar = m_TBars.Length;
                    TBarLane lane = LaneOf(loop);
                    var line = new TBarLoop
                    {
                        Lane = lane, Loop = l, ChairFirst = chairFirst, BarFirst = m_TBarBars.Length, BarCount = count,
                        LiftFirst = m_TBarLift.Length, LiftCount = TBarTrackRules.RowsOf(lane.TopM),
                    };
                    for (int i = 0; i < line.LiftCount; i++)
                        m_TBarLift.Add(0f);
                    TakeLifts(ref line);
                    m_TBars.Add(line);
                    for (int i = 0; i < count; i++)
                        m_TBarBars.Add(new TBarBar { ReleasedAt = -1.0, EmptyYaw = TBarRules.EmptyYaw(i) });
                    JobLoop jl = m_JobLoops[l];
                    jl.TBar = loop.m_TBar + 1;
                    m_JobLoops[l] = jl;
                }
                chairFirst += count;
            }
            for (int t = 0; t < m_TBars.Length; t++)
                Bake(t, now: true);
        }

        /// <summary>Where riders are pulled on this loop: from the loading ease before the load point to the top wheel. TopM 0 while a station is
        /// missing (then every bar hangs at rest).</summary>
        private TBarLane LaneOf(LiftLoopCache.Loop loop)
        {
            var lane = new TBarLane { First = m_TBarReach.Length };
            if (!TryLoadPoint(loop, false, out _, out _, out double load))
                return lane;
            double top = double.MaxValue;
            foreach (LiftLoopCache.Segment s in loop.m_Segments)
            {
                double ahead = s.m_CumStart - load;
                ahead -= math.floor(ahead / loop.m_Length) * loop.m_Length;
                if (s.m_IsArc && ahead < top)
                    top = ahead;
            }
            if (top == double.MaxValue)
                return lane;
            lane.StartS = load - TBarRules.LoadEaseFromM;
            if (lane.StartS < 0.0)
                lane.StartS += loop.m_Length;
            lane.TopM = TBarRules.LoadEaseFromM + (float)top;
            lane.Count = (int)math.ceil(lane.TopM / TBarRules.ReachStepM) + 1;
            for (int i = 0; i < lane.Count; i++)
                m_TBarReach.Add(TBarRules.FlatReachM);
            return lane;
        }

        /// <summary>Bakes line <paramref name="t"/>: here and now, or on a worker (the mover takes it at the next frame).</summary>
        private void Bake(int t, bool now)
        {
            TBarLoop line = m_TBars[t];
            if (line.Lane.Count == 0)
                return;
            TerrainHeightData heights = m_TBarTerrain.GetHeightData();   // never waits for a pending readback
            if (!heights.isCreated)
            {
                m_TBarUnbaked = true;
                return;
            }
            if (!now && (!m_TBarBake.IsCreated || m_TBarBake.Length < line.Lane.Count))
            {
                if (m_TBarBake.IsCreated)
                    m_TBarBake.Dispose();
                m_TBarBake = new NativeArray<float>(math.max(line.Lane.Count, 512), Allocator.Persistent);
            }
            JobLoop jl = m_JobLoops[line.Loop];
            var job = new BakeReachJob
            {
                Segments = m_JobSegments.AsArray(), Heights = heights, SegFirst = jl.SegFirst, SegCount = jl.SegCount, Length = jl.Length, Lane = line.Lane,
                Lifts = m_TBarLift.AsArray(), LiftFirst = line.LiftFirst, LiftCount = line.LiftCount, OutFirst = now ? line.Lane.First : 0, Out = now ? m_TBarReach.AsArray() : m_TBarBake,
                Range = m_TBarRange,
            };
            if (now)
            {
                job.Run();
                LogReach(line);
                return;
            }
            m_TBarHandle = job.Schedule();
            m_TBarTerrain.AddCPUHeightReader(m_TBarHandle);
            m_TBarBaking = t;
        }

        private uint LiftStampOf(in TBarLoop line)
        {
            if (m_TBarTracks == null)
                m_TBarTracks = World.GetExistingSystemManaged<TBarTrackSystem>();
            return m_TBarTracks != null ? m_TBarTracks.LiftStampOf(m_LoopCache.m_Loops[line.Loop].m_BaseStation) : 0u;
        }

        /// <summary>The drawn snow under the riders of this line as it is now.</summary>
        private void TakeLifts(ref TBarLoop line)
        {
            line.LiftStamp = LiftStampOf(line);
            List<float> lifts = line.LiftStamp != 0u ? m_TBarTracks.LiftsOf(m_LoopCache.m_Loops[line.Loop].m_BaseStation) : null;
            for (int i = 0; i < line.LiftCount; i++)
                m_TBarLift[line.LiftFirst + i] = lifts != null && i < lifts.Count ? lifts[i] : 0f;
        }

        /// <summary>The drawn snow under a line's riders changed since its last bake. The next pass runs then, also while the game is paused:
        /// it bakes that line at once and writes the poses.</summary>
        private bool TBarSnowMoved()
        {
            if (m_MoverArraysDirty || !m_MoverAllocated)
                return false;
            for (int t = 0; t < m_TBars.Length; t++)
                if (LiftStampOf(m_TBars[t]) != m_TBars[t].LiftStamp)
                    return true;
            return false;
        }

        private TBarTrackSystem m_TBarTracks;   // resolved lazily (GetExistingSystemManaged, never created here)

        // ---- what the track is drawn from (TBarTrackSystem, PreCulling, main thread)

        /// <summary>The T-bar lines now. -1 while the loops changed and the arrays did not follow yet.</summary>
        internal int TBarLines => m_MoverArraysDirty || !m_MoverAllocated ? -1 : m_TBars.Length;

        /// <summary>Moves when the lines or their ropes change.</summary>
        internal int TBarVersion { get; private set; }

        internal void TBarStations(int line, out Entity bottom, out Entity top)
        {
            LiftLoopCache.Loop loop = m_LoopCache.m_Loops[m_TBars[line].Loop];
            bottom = loop.m_BaseStation;
            top = loop.m_TopStation;
        }

        /// <summary>The up rope over the track in plan, every TBarTrackRules.RowStepM from before the load point to the end of the flare, with
        /// the level travel directions. False when the line has no load point.</summary>
        internal bool TBarPath(int line, List<float2> at, List<float2> dir)
        {
            at.Clear();
            dir.Clear();
            TBarLoop t = m_TBars[line];
            LiftLoopCache.Loop loop = m_LoopCache.m_Loops[t.Loop];
            int rows = TBarTrackRules.RowsOf(t.Lane.TopM);
            for (int r = 0; r < rows; r++)
            {
                float u = TBarTrackRules.PathFromM + r * TBarTrackRules.RowStepM;
                LiftLoopCache.Sample(loop, (t.Lane.StartS + u) % loop.m_Length, out float3 rope, out float3 tangent);
                at.Add(rope.xz);
                dir.Add(math.normalizesafe(tangent.xz, new float2(0f, 1f)));
            }
            return at.Count > 1;
        }

        /// <summary>A line whose bars cannot keep the feet on the snow says so: when it starts, when it ends, and per ReachLogStepCm between (growing
        /// snow moves it by a centimeter every few seconds).</summary>
        private void LogReach(in TBarLoop t)
        {
            float low = math.min(0f, TBarRules.ReachError(m_TBarRange[0])), high = math.max(0f, TBarRules.ReachError(m_TBarRange[1]));
            float worst = high > -low ? high : low;
            int cm = math.abs(worst) < FeetOffLogM ? 0 : (int)math.round(worst * 100f);
            if (t.Loop >= m_LoopCache.m_Loops.Count)
                return;
            Entity station = m_LoopCache.m_Loops[t.Loop].m_BaseStation;
            int last = m_TBarLogged.TryGetValue(station, out int said) ? said : 0;
            if (cm == last || (cm != 0 && last != 0 && math.abs(cm - last) < ReachLogStepCm))
                return;
            m_TBarLogged[station] = cm;
            // the place in the meters of the lift tool's tower list: from the bottom station's stub tip
            float at = m_TBarRange[worst > 0f ? 3 : 2] - TBarRules.LoadEaseFromM - TBarRules.LoadPointM + SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base).StubTipLocalZ;
            Mod.Log.Info($"{nameof(ChairPinSystem)} [tbar]: line at station {station.Index}:{station.Version}: the bars want a reach of {m_TBarRange[0]:F2} to " +
                         $"{m_TBarRange[1]:F2} m and have {TBarRules.RestReachM:F2} to {TBarRules.MaxReachM:F2}" +
                         (cm == 0 ? ": the riders stand on the snow" : $": the feet are up to {math.abs(cm)} cm {(cm > 0 ? "over" : "in")} the snow at {at:F0} m"));
        }

        /// <summary>Before each pass: which bars are loaded now, which were left a moment ago, and the next bake.</summary>
        private void TBarPass(double timeS)
        {
            if (m_TBars.Length == 0)
                return;
            SkiRiderSystem riders = HoldRiders();
            for (int t = 0; t < m_TBars.Length; t++)
            {
                TBarLoop line = m_TBars[t];
                line.ClockS = timeS;
                bool snow = LiftStampOf(line) != line.LiftStamp;
                if (snow)
                    TakeLifts(ref line);
                m_TBars[t] = line;
                if (snow)
                {
                    Bake(t, now: true);
                    LiftLoopCache.Loop loop = m_LoopCache.m_Loops[line.Loop];
                    if (m_Holds.TryGetValue(HoldKey(loop.m_BaseStation, loop.m_TopStation), out LoopHold hold))
                        hold.PoseDirty = true;   // a stopped lift writes its bars once
                }
                List<Entity> chairs = m_LoopCache.m_Loops[line.Loop].m_Chairs;
                for (int i = 0; i < line.BarCount; i++)
                {
                    Entity chair = chairs[i];
                    bool loaded = riders != null && riders.RidersOn(chair) > 0;
                    if (loaded ? m_TBarLoaded.Add(chair) : m_TBarLoaded.Remove(chair))
                    {
                        if (loaded)
                            m_TBarReleased.Remove(chair);
                        else
                            m_TBarReleased[chair] = timeS;
                    }
                    TBarBar bar = m_TBarBars[line.BarFirst + i];
                    double released = -1.0;
                    if (!loaded && m_TBarReleased.Count > 0 && m_TBarReleased.TryGetValue(chair, out released) && !(timeS - released <= TBarRules.ReleaseS))
                    {
                        m_TBarReleased.Remove(chair);
                        released = -1.0;
                    }
                    bar.Loaded = (byte)(loaded ? 1 : 0);
                    bar.ReleasedAt = released;
                    m_TBarBars[line.BarFirst + i] = bar;
                }
            }
            if (m_TBarBaking >= 0 || (++m_TBarFrames < math.max(1, RebakeFrames / m_TBars.Length) && !m_TBarUnbaked))
                return;
            m_TBarFrames = 0;
            m_TBarUnbaked = false;
            m_TBarNext = (m_TBarNext + 1) % m_TBars.Length;
            Bake(m_TBarNext, now: false);
        }

        /// <summary>The pose of bar <paramref name="i"/> of T-bar loop <paramref name="t"/> (the job and its managed twin).</summary>
        private static TBarRules.Pose TBarPose(in TBarLoop t, in TBarBar bar, ref ReachList reach, double s, double length, float3 rope, quaternion yaw, float2 swing) =>
            TBarRules.PoseOnLane(ref reach, t.Lane, s, length, bar.Loaded != 0, bar.ReleasedAt < 0.0 ? -1f : (float)(t.ClockS - bar.ReleasedAt), rope, yaw, bar.EmptyYaw, swing);
    }
}
