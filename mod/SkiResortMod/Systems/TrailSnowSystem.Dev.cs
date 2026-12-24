// Dev seam of TrailSnowSystem: the test bridge's `summer` op (tools/testbridge/Ski/TestBridgeSystem.Summer.cs) calls DevClearSnow by reflection
// after the game's "Remove snow" (SnowSystem.DebugReset). No player path calls it. Without it the trails kept their made pack (150-190 cm)
// and read open in July after the op, while the legacy runs and cat track packs went to 0.

using System.Text;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSnowSystem
    {
        /// <summary>The sim frame of the last DevClearSnow this load (0 = none): snapshots from it or before do not feed the trails
        /// (TrailSnowRules.ReadAfterClear).</summary>
        private uint m_ClearedAtFrame;

        /// <summary>Dev (bridge op summer): every modeled trail's snow cleared (TrailSnowRules.ClearSnow), written through (the saved buffer and
        /// the open bit), the readers told (RunSnowGeneration, the ribbon's LookVersion). Then the self-check reads every trail back on the
        /// paths the game reads: the injection's GetRunSnow (score, hub, groomers): Closed, mean depth 0, multiplier 0; the saved buffer:
        /// made depth 0 on every segment; SkiTrail's open bit: off. Returns the trails cleared (-1 outside a game or with the system
        /// disabled), the deepest segment before in cm, and the self-check failures (0 = pass) with the first few named in
        /// <paramref name="detail"/>. Main thread.</summary>
        internal int DevClearSnow(out int deepestCm, out int failures, out string detail)
        {
            deepestCm = 0;
            failures = 0;
            detail = "";
            if (!m_Game || m_Disabled)
            {
                detail = m_Game ? "trail snow is disabled this load" : "not a game";
                return -1;
            }
            Sync();
            uint frame = m_Simulation.frameIndex;
            m_ClearedAtFrame = frame == 0 ? 1u : frame;
            float deepest = 0f;
            int cleared = 0;
            foreach (System.Collections.Generic.KeyValuePair<Entity, TrailSnowModel> kv in m_Models)
            {
                if (!EntityManager.Exists(kv.Key) || !EntityManager.HasComponent<SkiTrail>(kv.Key))
                    continue;
                deepest = System.Math.Max(deepest, TrailSnowRules.ClearSnow(kv.Value, m_ClearedAtFrame));
                WriteThrough(kv.Key, kv.Value);
                cleared++;
            }
            m_LookVersion++;
            m_Injection.NoteTrailSnowChanged();
            deepestCm = (int)System.Math.Round(deepest * 100f);

            var sb = new StringBuilder();
            foreach (Entity e in m_Models.Keys)
            {
                if (!EntityManager.Exists(e) || !EntityManager.HasComponent<SkiTrail>(e))
                    continue;
                string fault = null;
                RunSnow s = m_Injection.GetRunSnow(e, default, 0f, 0f);   // a trail reads its own model: the kind is not read
                if (s.State != RunSnowState.Closed || s.Multiplier != 0f || !(s.MeanDepthM == 0f))
                    fault = $"reads {s.State}, mean {s.MeanDepthM:F2} m, multiplier {s.Multiplier:F2}";
                else if ((EntityManager.GetComponentData<SkiTrail>(e).m_Flags & TrailRules.FlagOpen) != 0)
                    fault = "open bit still set";
                else
                {
                    SkiTrailSnow[] saved = ReadBuffer(e);
                    if (saved == null)
                        fault = "no saved buffer";
                    else
                        foreach (SkiTrailSnow seg in saved)
                            if (seg.m_DepthMm != 0)
                            {
                                fault = $"saved made depth {seg.m_DepthMm} mm";
                                break;
                            }
                }
                if (fault == null)
                    continue;
                if (failures++ < 4)
                    sb.Append(failures > 1 ? "; " : "").Append(SkiLog.Ent(e)).Append(": ").Append(fault);
            }
            detail = sb.ToString();
            Mod.Log.Info($"{Tag} [dev clear] {cleared} trail(s) cleared at frame {frame} (deepest {deepestCm} cm before), self-check " +
                         (failures == 0 ? "pass" : $"FAIL on {failures}: {detail}") + ". Never save after this.");
            return cleared;
        }
    }
}
