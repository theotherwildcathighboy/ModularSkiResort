// SkiCarrierSystem, stance spike (dev only, OFF by default): the bridge op `skier pose` switches the skiers' ride activity, the clip
// relabel and the frame pin. The rules and the decompile citations are in SkiStance.cs; the pin itself runs in SkiRiderComposeSystem.
// Player code never calls DevStance; a load turns it off (OnGamePreload -> SkiStance.ResetForLoad).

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

        /// <summary>Dev (bridge op skier "pose"). on = false: back to Standing (the e-scooter stance), relabels restored, no pin.
        /// activity: an ActivityType name ("Squats", "JumpingLunges", ...) or "relabel" (the activity the relabel picked).
        /// pinT: the held frame as a fraction of the clip (&lt; 0 = the clip loops). mixClip / mixW: the Body0I blend (w 0 = none).
        /// relabelClip: a clip name token ("Skateboarding_Gliding") to relabel as Idle + a free activity, null = none.
        /// Every current skier gets the new activity at once. Returns a JSON report (styles, clip indices, lengths, the relabel).</summary>
        public string DevStance(bool on, string activity, float pinT, string mixClip, float mixW, string relabelClip)
        {
            m_Job.Complete();
            EntityManager em = EntityManager;
            if (!m_HumanStylesMade)
            {
                m_HumanStylesMade = true;
                m_HumanStyles = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<HumanData>(), ComponentType.ReadOnly<CharacterElement>());
            }
            var styles = SkiStance.HumanStyles(em, m_HumanStyles);
            var sb = new StringBuilder("{");
            SkiStance.RestoreRelabels(em);
            ActivityType act = ActivityType.Standing;
            if (on)
            {
                ActivityType relabeled = ActivityType.None;
                if (!string.IsNullOrEmpty(relabelClip))
                {
                    relabeled = SkiStance.Relabel(em, m_Prefabs, styles, relabelClip, sb);
                    sb.Append(',');
                }
                if (string.Equals(activity, "relabel", StringComparison.OrdinalIgnoreCase))
                    act = relabeled == ActivityType.None ? ActivityType.Standing : relabeled;
                else if (!Enum.TryParse(activity ?? "Squats", true, out act))
                    throw new ArgumentException($"skier pose: unknown activity '{activity}'");
            }
            SkiStance.On = on;
            SkiStance.Activity = (byte)act;
            SkiStance.PinT = on ? pinT : -1f;
            SkiStance.MixW = on ? Math.Max(0f, Math.Min(1f, mixW)) : 0f;
            SkiStance.MixToken = string.IsNullOrEmpty(mixClip) ? "ElectricScooterStopped" : mixClip;
            SkiStance.Version++;
            int moved = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                Entity body = m_States[i].Body;
                if (body == Entity.Null || !em.Exists(body) || !em.HasComponent<RidePassengerAnimation>(body))
                    continue;
                em.SetComponentData(body, new RidePassengerAnimation { m_Activity = (byte)act });
                moved++;
            }
            using (var report = new Unity.Collections.NativeParallelHashMap<Entity, SkiStance.StyleClips>(8, Unity.Collections.Allocator.Temp))
                SkiStance.BuildStyleMap(em, m_Prefabs, styles, report, sb);
            sb.Append(FormattableString.Invariant($",\"on\":{(on ? "true" : "false")},\"activity\":\"{act}\",\"pinT\":{SkiStance.PinT:F3},\"mixW\":{SkiStance.MixW:F3}"))
              .Append(",\"mixClip\":\"").Append(SkiStance.MixToken).Append("\",\"skiersSet\":").Append(moved).Append('}');
            Mod.Log.Info($"Skiers [stance dev]: {(on ? "ON" : "off")} activity {act}, pin {SkiStance.PinT.ToString("F3", CultureInfo.InvariantCulture)}, " +
                         $"mix {SkiStance.MixToken} {SkiStance.MixW.ToString("F2", CultureInfo.InvariantCulture)}, {moved} skier(s) set");
            return sb.ToString();
        }
    }
}
