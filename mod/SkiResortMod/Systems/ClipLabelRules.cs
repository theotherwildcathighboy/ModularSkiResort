// ClipLabelRules: the label of a vanilla AnimationClip buffer element, the part SkiStance's boarder relabel changes. Pure (no Game types:
// the enums as ints), host-tested (tests/LiftBatch PeopleTests, people/ST-LABEL).
// The label is m_Type, m_Activity, m_VariationIndex / Count, m_PropVariationIndex / Count and m_Playback: what the passenger path's
// FindAnimationClip matches (ObjectInterpolateSystem.cs:4711-4748, decompile 1.7.0f1). The rest is live: m_InfoIndex (the renderer's
// slot of the loaded clip, AnimatedSystem.LoadAnimation :1490, never unloaded in a game session :1620-1680), m_ClipState, the numbers.
// A relabel and its restore write the label on the live element and nothing else: a whole element written back puts a stale
// m_InfoIndex (-1) over a clip the renderer counts as loaded, and boarders show a T-pose (EngineNotes/SkiStance.md).

namespace SkiResortMod.Systems
{
    /// <summary>The label fields of a clip element, as ints (AnimationType, ActivityType, AnimationPlayback; the variation bytes).</summary>
    public struct ClipLabel
    {
        public int Type, Activity, Variation, VariationCount, PropVariation, PropVariationCount, Playback;

        public bool Same(in ClipLabel o) =>
            Type == o.Type && Activity == o.Activity && Variation == o.Variation && VariationCount == o.VariationCount &&
            PropVariation == o.PropVariation && PropVariationCount == o.PropVariationCount && Playback == o.Playback;
    }

    public static class ClipLabelRules
    {
        /// <summary>The boarders' label from the clip's own: <paramref name="idleType"/> + <paramref name="freeActivity"/>, variation 0 of
        /// 1 (also for a prop), <paramref name="loopPlayback"/>. Nothing of <paramref name="original"/> is kept: the label is the whole
        /// change.</summary>
        public static ClipLabel Boarder(in ClipLabel original, int idleType, int freeActivity, int loopPlayback) => new ClipLabel
        {
            Type = idleType, Activity = freeActivity, Variation = 0, VariationCount = 1, PropVariation = 0, PropVariationCount = 1,
            Playback = loopPlayback,
        };
    }
}
