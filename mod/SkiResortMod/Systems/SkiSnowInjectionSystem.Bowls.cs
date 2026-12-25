// Bowl snow, the partial of SkiSnowInjectionSystem that measures a bowl. A bowl is natural (no guns, no grooming), so its snow is the
// vanilla snow the game lays and melts, measured on the snow map's newest snapshot over the bowl's mask.
// The share at or above the no-gun trail bar (RunSnowRules.TrailOpenBarM) is the bowl's share, with open / close hysteresis per bowl.
// The measure is re-read every BowlRefreshFrames sim frames, not per call. The settle state is runtime only, never saved.
// Engine notes: EngineNotes/SkiSnowInjectionSystem.Bowls.md

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiSnowInjectionSystem
    {
        private const uint BowlRefreshFrames = 256;

        private struct BowlSnow
        {
            public uint Frame;
            public double Hour;            // the hour of the day of that frame (the morning check)
            public int Version;
            public float Share, DepthM;
            public RunSnowState State;
            public AreaClosedState Route;  // State for the skier graph, with the lifts' one-hour hold (LiftClosedRule.Step)
            public float[] Raw, Settled;   // per sample: the as-fallen read and its settled depth (runtime only)
        }

        private readonly Dictionary<Entity, BowlSnow> m_BowlSnow = new Dictionary<Entity, BowlSnow>();
        private float[] m_BowlDepths = new float[64];

        /// <summary>Live bowls, for the measure-only readback's run count (Topup).</summary>
        private int BowlsToMeasure() => m_Trails != null ? m_Trails.Bowls().Count : 0;

        /// <summary>A bowl's measured snow (share, mean depth, the hysteresis state). False for a non-bowl or when no sample has a usable
        /// snapshot (the caller keeps its estimate).</summary>
        private bool TryBowlSnow(Entity run, out float share, out float depthM, out RunSnowState state)
        {
            share = depthM = float.NaN;
            state = RunSnowState.Unknown;
            if (m_Trails == null || m_SimulationSystem == null)
                return false;
            List<float3> samples = m_Trails.SnowSamplesOf(run);
            if (samples == null || samples.Count == 0)
                return false;
            uint frame = m_SimulationSystem.frameIndex;
            bool had = m_BowlSnow.TryGetValue(run, out BowlSnow b);
            if (had && b.Version == m_Trails.Version && frame - b.Frame < BowlRefreshFrames)
            {
                share = b.Share;
                depthM = b.DepthM;
                state = b.State;
                return !float.IsNaN(share);
            }
            if (m_BowlDepths.Length < samples.Count)
                m_BowlDepths = new float[math.ceilpow2(samples.Count)];
            // the settle state carries over while the samples stay the same (same version, same count); else it starts again
            bool carry = had && b.Version == m_Trails.Version && b.Raw != null && b.Raw.Length == samples.Count;
            float[] raw = carry ? b.Raw : new float[samples.Count], settled = carry ? b.Settled : new float[samples.Count];
            if (!carry)
                for (int i = 0; i < samples.Count; i++)
                    raw[i] = settled[i] = float.NaN;
            float dtHours = carry ? RunSnowRules.FramesToHours(frame - b.Frame) : 0f;
            for (int i = 0; i < samples.Count; i++)
            {
                float rawNow = TrySampleDepthM(samples[i].xy, out float d) ? d : float.NaN;
                if (!float.IsNaN(rawNow))
                {
                    settled[i] = RunSnowRules.SettleStepM(settled[i], raw[i], rawNow, dtHours);
                    raw[i] = RunSnowRules.SettleRawRef(raw[i], rawNow);
                }
                m_BowlDepths[i] = float.IsNaN(rawNow) ? float.NaN : settled[i];
            }
            RunFeatures f = TrailRules.FeaturesOf(TrailRules.TrailBowl, 0);
            float bar = RunSnowRules.TrailOpenBarM(f);   // a bowl has no guns: the natural bar (20 in settled)
            share = CoverageRules.SnowShare(samples, m_BowlDepths, bar, out depthM);
            RunSnowState prevBowl = had ? b.State : RunSnowState.Unknown;
            Entity sign = m_Seasons.AreaOf(run);
            double hour = SkiDayRules.HourOf(m_TimeSystem.normalizedTime);
            bool morning = had && TrailSnowRules.PassedMorningCheck(b.Hour, hour, (frame - b.Frame) / RunSnowRules.FramesPerGameHour);
            // out of the open season a bowl does not open (one truth with the trails, RunSnowRules.SeasonGate)
            state = float.IsNaN(share) ? RunSnowState.Unknown
                : RunSnowRules.SeasonGate(prevBowl, RunSnowRules.NextState(prevBowl, share), m_Seasons.IsOpen(sign), TrailSnowRules.SeasonEnds(m_Seasons.IsOver(sign), morning, hour));
            AreaClosedState route = had ? b.Route : default;
            if (state != RunSnowState.Unknown)
            {
                bool was = LiftClosedRule.ClosedFor(true, route);
                if (LiftClosedRule.Step(ref route, state == RunSnowState.Open, frame) != was)
                    BowlRouteVersion++;
            }
            m_BowlSnow[run] = new BowlSnow { Route = route, Frame = frame, Hour = hour, Version = m_Trails.Version, Share = share, DepthM = depthM, State = state, Raw = raw, Settled = settled };
            return !float.IsNaN(share);
        }

        /// <summary>Moves each time a bowl's snow opens or closes it for the skiers (BowlRoutes), any bowl, any load.</summary>
        internal static int BowlRouteVersion { get; private set; }

        /// <summary>The bowl's snow lets skiers in: its measured state, held one game hour (LiftClosedRule), so snow that hovers at the bar
        /// does not start and stop the lift that serves it. True until a load's first measure.</summary>
        internal bool BowlRoutes(Entity run) => !m_BowlSnow.TryGetValue(run, out BowlSnow b) || !LiftClosedRule.ClosedFor(true, b.Route);

        /// <summary>GetRunSnow's bowl branch: a bowl not in the table reads its grid measure instead of the estimate when it has one.</summary>
        private void BowlSnowInto(Entity run, ref RunSnow s)
        {
            if (!TryBowlSnow(run, out float share, out float depthM, out RunSnowState state))
                return;
            s.Source = RunSnowSource.Measured;
            s.Share = share;
            s.OpenShare = share;
            s.State = state;
            s.Multiplier = RunSnowRules.OpenFactor(s.State, share);   // 0 unless Open
            s.MeanDepthM = depthM;
        }

    }
}
