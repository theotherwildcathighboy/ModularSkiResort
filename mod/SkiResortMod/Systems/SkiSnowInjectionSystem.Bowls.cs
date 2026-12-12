// Bowl snow, the partial of SkiSnowInjectionSystem that measures a bowl. A bowl is natural
// (no guns, no grooming: TrailRules.FeaturesOf), so its snow is the vanilla snow the game lays and melts: the newest snapshot of the snow
// map (TrySampleDepthM, a 3 x 3 texel mean) at one sample per 14 m texel over the mask (TrailSystem.SnowSamplesOf), each weighted by its
// coverage; the share at or above the no-gun trail bar (RunSnowRules.TrailOpenBarM, 20 in) is the bowl's share, with the usual open / close
// hysteresis (RunSnowRules.NextState) kept per bowl for this load. No snapshot (no readback yet, all stale): the estimate GetRunSnow gives
// every unmeasured run. The measure is re-read every BowlRefreshFrames sim frames, not per call.
// The snapshot itself: a bowl counts as a natural run for the measure-only readback (BowlsToMeasure in Topup), so a city whose only runs
// are bowls is measured too. The per-segment trail model (TrailSnowRules) takes over corridor trails; a bowl stays on this grid measure.
// The map's depth is snow as fallen: each sample's snow is settled like a trail segment's (RunSnowRules.SettleStepM, runtime only, the
// first read of a load or of a reshaped bowl at SettleStartM), and the share and the shown mean read the settled depth.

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
            public int Version;
            public float Share, DepthM;
            public RunSnowState State;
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
            // out of the open season a bowl does not open (one truth with the trails, RunSnowRules.SeasonGate)
            state = float.IsNaN(share) ? RunSnowState.Unknown
                : RunSnowRules.SeasonGate(prevBowl, RunSnowRules.NextState(prevBowl, share), OpenSeasonForTrails);
            m_BowlSnow[run] = new BowlSnow { Frame = frame, Version = m_Trails.Version, Share = share, DepthM = depthM, State = state, Raw = raw, Settled = settled };
            return !float.IsNaN(share);
        }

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
