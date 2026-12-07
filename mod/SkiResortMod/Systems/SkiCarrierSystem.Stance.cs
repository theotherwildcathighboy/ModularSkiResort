// SkiCarrierSystem, the stance's dev override (DECISIONS 718): the bridge op `skier pose` changes the stance values until the next load.
// The rules and the decompile citations are in SkiStance.cs; the pin runs in SkiRiderComposeSystem, the body frame in the MoveJob.
// Player code never calls DevStance; a load puts the production values back (OnGamePreload -> SkiStance.ResetForLoad).

using System;
using System.Globalization;
using System.Text;
using Game.Creatures;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private EntityQuery m_HumanStyles;
        private bool m_HumanStylesMade;

        private EntityQuery HumanStylesQuery()
        {
            if (!m_HumanStylesMade)
            {
                m_HumanStylesMade = true;
                m_HumanStyles = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<HumanData>(), ComponentType.ReadOnly<CharacterElement>());
            }
            return m_HumanStyles;
        }

        /// <summary>Dev (bridge op skier "pose"). reset: the production values first. on = false: everyone Standing (the e-scooter stance,
        /// for a comparison). activity: the skiers' ActivityType name ("Squats", "JumpingLunges", ...) or "relabel" (the boarders' clip),
        /// null = keep. pinT / boardT: the held frame as a fraction of the clip (&lt; 0 = the clip loops). mixClip / mixW: the Body0I blend
        /// (w 0 = none). relabelClip: another carrier clip name token for the boarders, null = keep; reset relabels the production clip
        /// again, so a dev relabel is undone. boardMix / boardW: the boarders' blend clip and weight (null / NaN = keep). tiltDeg,
        /// slopeShare, boardYawDeg: the body frame. boardFlip: 0 / 1, -1 = keep. NaN = keep. Every current rider gets its activity at
        /// once. Returns a JSON report.</summary>
        public string DevStance(bool on, bool reset, string activity, float pinT, string mixClip, float mixW, string relabelClip, float boardT,
            float tiltDeg, float slopeShare, float boardYawDeg, int boardFlip, string boardMix, float boardW)
        {
            m_Job.Complete();
            EntityManager em = EntityManager;
            var styles = SkiStance.HumanStyles(em, HumanStylesQuery());
            var sb = new StringBuilder("{");
            if (reset)
                SkiStance.SetProduction();
            if (!string.IsNullOrEmpty(relabelClip) || reset)
            {
                SkiStance.Relabel(em, m_Prefabs, styles, string.IsNullOrEmpty(relabelClip) ? SkiStance.GlideClip : relabelClip, sb);
                sb.Append(',');
            }
            SkiStance.On = on;
            if (!string.IsNullOrEmpty(activity))
            {
                if (string.Equals(activity, "relabel", StringComparison.OrdinalIgnoreCase))
                    SkiStance.Activity = SkiStance.BoardActivity != (byte)ActivityType.None ? SkiStance.BoardActivity : (byte)ActivityType.Squats;
                else if (Enum.TryParse(activity, true, out ActivityType act))
                    SkiStance.Activity = (byte)act;
                else
                    throw new ArgumentException($"skier pose: unknown activity '{activity}'");
            }
            if (!float.IsNaN(pinT))
                SkiStance.PinT = pinT;
            if (!float.IsNaN(mixW))
                SkiStance.MixW = Math.Max(0f, Math.Min(1f, mixW));
            if (!string.IsNullOrEmpty(mixClip))
                SkiStance.MixToken = mixClip;
            if (!float.IsNaN(boardT))
                SkiStance.BoardPinT = boardT;
            if (!float.IsNaN(boardW))
                SkiStance.BoardMixW = Math.Max(0f, Math.Min(1f, boardW));
            if (!string.IsNullOrEmpty(boardMix))
                SkiStance.BoardMixToken = boardMix;
            if (!float.IsNaN(tiltDeg))
                SkiStance.TiltDeg = tiltDeg;
            if (!float.IsNaN(slopeShare))
                SkiStance.SlopeShare = slopeShare;
            if (!float.IsNaN(boardYawDeg))
                SkiStance.BoardYawDeg = boardYawDeg;
            if (boardFlip >= 0)
                SkiStance.BoardFlip = boardFlip > 0;
            SkiStance.Version++;
            int moved = 0, boarders = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Phase == PhaseWalk || c.Body == Entity.Null || !em.Exists(c.Body) || !em.HasComponent<RidePassengerAnimation>(c.Body))   // r18: a walker stands
                    continue;
                em.SetComponentData(c.Body, new RidePassengerAnimation { m_Activity = (byte)SkiStance.ActivityFor(c.Line.Board) });
                moved++;
                if (c.Line.Board != SkiCarrierRules.BoardNone)
                    boarders++;
            }
            using (var report = new Unity.Collections.NativeParallelHashMap<Entity, SkiStance.StyleClips>(8, Unity.Collections.Allocator.Temp))
                SkiStance.BuildStyleMap(em, m_Prefabs, styles, report, sb);
            sb.Append(",\"on\":").Append(SkiStance.On ? "true" : "false")
              .Append(",\"activity\":\"").Append((ActivityType)SkiStance.Activity).Append('"')
              .Append(",\"boardActivity\":\"").Append((ActivityType)SkiStance.BoardActivity).Append('"')
              .Append(",\"pinT\":").Append(SkiStance.PinT.ToString("F3", CultureInfo.InvariantCulture))
              .Append(",\"mixW\":").Append(SkiStance.MixW.ToString("F3", CultureInfo.InvariantCulture))
              .Append(",\"mixClip\":\"").Append(SkiStance.MixToken).Append('"')
              .Append(",\"boardT\":").Append(SkiStance.BoardPinT.ToString("F3", CultureInfo.InvariantCulture))
              .Append(",\"boardW\":").Append(SkiStance.BoardMixW.ToString("F3", CultureInfo.InvariantCulture))
              .Append(",\"boardMix\":\"").Append(SkiStance.BoardMixToken).Append('"')
              .Append(",\"tiltDeg\":").Append(SkiStance.TiltDeg.ToString("F2", CultureInfo.InvariantCulture))
              .Append(",\"slopeShare\":").Append(SkiStance.SlopeShare.ToString("F2", CultureInfo.InvariantCulture))
              .Append(",\"boardYawDeg\":").Append(SkiStance.BoardYawDeg.ToString("F1", CultureInfo.InvariantCulture))
              .Append(",\"boardFlip\":").Append(SkiStance.BoardFlip ? "true" : "false")
              .Append(",\"ridersSet\":").Append(moved).Append(",\"boarders\":").Append(boarders).Append('}');
            Mod.Log.Info($"Skiers [stance dev]: {SkiStance.Describe()}; {moved} rider(s) set, {boarders} boarder(s)");
            return sb.ToString();
        }

        /// <summary>Dev (bridge op skier "riders"): the first n states of a role (board -1 = any, 0 skis, 1 regular, 2 goofy): body, carrier,
        /// gear, poles, role, tier.</summary>
        public string DevRiders(int n, int board)
        {
            m_Job.Complete();
            var sb = new StringBuilder("{\"rows\":[");
            int shown = 0, boarders = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Line.Board != SkiCarrierRules.BoardNone)
                    boarders++;
                if (shown >= n || (board >= 0 && c.Line.Board != board))
                    continue;
                sb.Append(shown > 0 ? "," : "").Append("{\"body\":\"").Append(c.Body.Index).Append(':').Append(c.Body.Version)
                  .Append("\",\"carrier\":\"").Append(c.Carrier.Index).Append(':').Append(c.Carrier.Version)
                  .Append("\",\"gear\":\"").Append(c.Gear.Index).Append(':').Append(c.Gear.Version)
                  .Append("\",\"poles\":\"").Append(c.Poles.Index).Append(':').Append(c.Poles.Version)
                  .Append("\",\"board\":").Append(c.Line.Board).Append(",\"tier\":").Append(c.Line.Tier).Append('}');
                shown++;
            }
            sb.Append("],\"riders\":").Append(m_States.Length).Append(",\"boarders\":").Append(boarders).Append('}');
            return sb.ToString();
        }
    }
}
