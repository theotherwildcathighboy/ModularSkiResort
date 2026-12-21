// The ribbon of a piste closed for lack of snow (the snow model's state, which TrailSnowSystem writes to SkiTrail's
// TrailRules.FlagOpen) dissolves: its snow thins out into the thin-snow patches over TrailRibbonRules.DissolveGameHours of game time
// (TrailRibbonRules.NextShow) and is gone, so a spring thaw leaves no white blobs on the grass. A closed trail whose guns or groomer
// build its base moves the same way to TrailRibbonRules.BuildTarget (BuildShow on a thin base, the full sheet on a meter) and shows thin patches by depth (fringed toward the outline, grayer); an open trail is drawn at once (one truth with the
// ticket gate, an open run never stands on bare ground).
// The shown share is stepped (ShowSteps): each step is one look rebuild, not a per-frame mesh. First sight of a trail (a load, a new
// trail) takes the target at once: a fade there would show a thaw that never happened. The skiers stand on the same share
// (ShowOf, SkierVersion; SkiCarrierSystem.Ribbon). Runtime only: nothing here is saved.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        private struct ShowState
        {
            public float Value;
            public uint Frame;
        }

        private readonly Dictionary<Entity, ShowState> m_ShowState = new Dictionary<Entity, ShowState>();
        private static int s_SkierVersion;
        private int m_Dissolving;

        /// <summary>Moves when a trail's shown share steps or the join geometry changes: what the skiers' ribbon table reads besides the
        /// snow look (SkiCarrierSystem.RefreshRibbon).</summary>
        internal static int SkierVersion => s_SkierVersion;

        /// <summary>The shown share of a trail's ribbon now (stepped, 0..1): 1 for a trail not seen yet.</summary>
        internal float ShowOf(Entity e) =>
            m_ShowState.TryGetValue(e, out ShowState s) ? TrailRibbonRules.ShowStepped(s.Value) : 1f;

        /// <summary>The melt look of a trail's ribbon (TrailSnowRules.MeltStepped of its model; 0 without one), for the skiers' table.</summary>
        internal float MeltOf(Entity e) => TrailSnowRules.MeltStepped(m_Snow.ModelOf(e));

        /// <summary>The shown share for the run name on the hill (SkiRunLabelSystem): the ribbon's own while ribbons draw, else 1 (a
        /// player with "Snow on trails" off keeps every name).</summary>
        internal float LabelShowOf(Entity e) => NamesFollowSnow ? ShowOf(e) : 1f;

        /// <summary>Ribbons draw, so the names on the hill follow the snow (a bowl's too, which has no ribbon).</summary>
        internal bool NamesFollowSnow => m_Game && !m_Disabled && m_Visible;

        /// <summary>The joined ends of a trail as the ribbon lays them (default: none), for the skiers' table.</summary>
        internal void JoinedEndsOf(Entity e, float lenM, out RibbonEnd e0, out RibbonEnd e1) => EndsOf(e, lenM, out e0, out e1);

        /// <summary>A trail's first sight when its ribbon is laid before the next poll (a trail just drawn): its shown share from its
        /// model at once (FirstShow), so a new trail never shows a full sheet. No model: nothing kept (ShowOf reads 1).</summary>
        private void SeedShow(Entity e, TrailSnowModel m)
        {
            if (m == null || m_ShowState.ContainsKey(e))
                return;
            uint frame = m_Simulation != null ? m_Simulation.frameIndex : 0u;
            m_ShowState[e] = new ShowState
            {
                Value = TrailRibbonRules.FirstShow(m.State == RunSnowState.Open, TrailSnowRules.AnyMaking(m), m.MeanDepthM), Frame = frame,
            };
        }

        /// <summary>Advances every trail's shown share by the game time since its last poll and queues the ribbons whose step moved.
        /// A trail whose model does not exist yet keeps no state (its first sight comes with the model).</summary>
        private void PollShow()
        {
            uint frame = m_Simulation != null ? m_Simulation.frameIndex : 0u;
            int dissolving = 0;
            bool moved = false;
            foreach (KeyValuePair<Entity, Ribbon> kv in m_Ribbons)
            {
                TrailSnowModel m = m_Snow.ModelOf(kv.Key);
                if (m == null)
                    continue;
                bool open = m.State == RunSnowState.Open;   // Unknown (a new trail before its first read) shows no groomed sheet
                bool making = TrailSnowRules.AnyMaking(m);
                if (!m_ShowState.TryGetValue(kv.Key, out ShowState s))
                    s = new ShowState { Value = TrailRibbonRules.FirstShow(open, making, m.MeanDepthM), Frame = frame };   // first sight: no fade
                float hours = frame > s.Frame ? (frame - s.Frame) / RunSnowRules.FramesPerGameHour : 0f;
                int before = TrailRibbonRules.ShowKey(s.Value);
                s.Value = TrailRibbonRules.NextShow(s.Value, open, making, hours, m.MeanDepthM);   // a deep built base draws the full sheet (BuildTarget)
                s.Frame = frame;
                m_ShowState[kv.Key] = s;
                if (s.Value > 0f && s.Value < 1f)
                    dissolving++;
                int after = TrailRibbonRules.ShowKey(s.Value);
                if (after != before)
                    moved = true;
                if (after != kv.Value.ShowKey && Enqueue(kv.Key, kv.Value, false))
                    m_LookQueued++;
            }
            m_Dissolving = dissolving;
            if (moved)
                s_SkierVersion++;
            if (m_ShowState.Count > m_Ribbons.Count)
            {
                var gone = new List<Entity>();
                foreach (Entity e in m_ShowState.Keys)
                    if (!m_Ribbons.ContainsKey(e))
                        gone.Add(e);
                foreach (Entity e in gone)
                    m_ShowState.Remove(e);
            }
        }
    }
}
