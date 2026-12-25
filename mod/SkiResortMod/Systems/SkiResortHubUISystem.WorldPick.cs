// SkiResortHubUISystem, the world pick of a trail. SkiWorldPickSystem (PostTool) queues a trail
// that a plain click in the world landed on; this applies it at UIUpdate the same frame: the trail's ski area becomes the shown one (a
// user selection, rule 7's guard), the hub opens, and the `worldPick` value {seq, kind, entity} moves on. HubRoot (always mounted) turns
// a new seq into the Trails view with that trail picked (hubState.ts applyWorldPick). The camera stays where the player put it.
// The world hover (SetWorldHover) is the trail under the cursor while the piste map draws; HoveredRun gives a hub row hover first.
// The skier card's name buttons take the same way, for a trail and for a lift (.SkierCard.cs).
// Binding `worldPick` (bindings.ts WorldPick): not a panel binding (HubRoot reads it with the hub closed). Seq counts picks this load,
// 0 = none (reset at every load, so a UI reload never replays an old pick).

using System;
using Colossal.UI.Binding;
using Game.Common;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>bindings.ts WORLD_PICK_KIND.Trail.</summary>
        public const int WorldPickTrail = 1;
        /// <summary>bindings.ts WORLD_PICK_KIND.Lift (Entity = its base station, Top = its top station).</summary>
        public const int WorldPickLift = 2;

        /// <summary>The last world pick (bindings.ts WorldPick).</summary>
        public struct HubWorldPick : IJsonWritable, IEquatable<HubWorldPick>
        {
            public int Seq;
            public int Kind;
            public Entity Entity, Top;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.WorldPick");
                writer.PropertyName("seq");
                writer.Write(Seq);
                writer.PropertyName("kind");
                writer.Write(Kind);
                writer.PropertyName("entity");
                UnityWriters.Write(writer, Entity);
                writer.PropertyName("top");
                UnityWriters.Write(writer, Top);
                writer.TypeEnd();
            }

            public bool Equals(HubWorldPick other) => Seq == other.Seq && Kind == other.Kind && Entity == other.Entity && Top == other.Top;
            public override bool Equals(object obj) => obj is HubWorldPick o && Equals(o);
            public override int GetHashCode() => Seq;
        }

        private ValueBinding<HubWorldPick> m_WorldPickBinding;
        private int m_WorldPickSeq;
        private bool m_WorldPickPending;
        private Entity m_WorldPickRun, m_WorldPickSign;
        private string m_WorldPickWhy;
        private Entity m_WorldHoverRun;

        /// <summary>Counter for the DUMP: world picks applied.</summary>
        public int WorldPicks;

        /// <summary>SkiWorldPickSystem: a click landed on this run (sign = its catalog gate, Null = not linked). Applied at UIUpdate.</summary>
        internal void QueueWorldPick(Entity run, Entity sign, string why)
        {
            m_WorldPickRun = run;
            m_WorldPickSign = sign;
            m_WorldPickWhy = why;
            m_WorldPickPending = true;
        }

        /// <summary>SkiWorldPickSystem: the trail under the cursor while the piste map draws (Null = none).</summary>
        internal void SetWorldHover(Entity run) => m_WorldHoverRun = run;

        private void ResetWorldPick()
        {
            m_WorldPickSeq = 0;
            m_WorldPickPending = false;
            m_WorldPickRun = m_WorldPickSign = Entity.Null;
            m_WorldPickWhy = null;
            m_WorldHoverRun = Entity.Null;
            WorldPicks = 0;
            m_WorldPickBinding?.Update(default);
        }

        /// <summary>OnUpdate: the queued world pick, if any. A run gone or no longer in the catalog since the click is refused (one line).</summary>
        private void ApplyWorldPick()
        {
            if (!m_WorldPickPending)
                return;
            m_WorldPickPending = false;
            Entity run = m_WorldPickRun;
            if (!EntityManager.Exists(run) || EntityManager.HasComponent<Deleted>(run) || !m_Catalog.TryGetRow(run, out SkiRunCatalogSystem.RunRow row))
            {
                Mod.Log.Info($"Hub [pick] refused: {SkiLog.Ent(run)} left the catalog since the click ({m_WorldPickWhy})");
                LastTriggerText = $"worldPick {SkiLog.Ent(run)}: refused, gone";
                return;
            }
            Entity sign = row.Gate != Entity.Null && m_Ownership.IsLiveGate(row.Gate) ? row.Gate : Entity.Null;
            string what = $"world pick of {(row.IsTrail ? "trail" : "run")} {SkiLog.Ent(run)} \"{RunName(run)}\"";
            PickInHub(new HubWorldPick { Kind = WorldPickTrail, Entity = run }, sign, $"{what} ({m_WorldPickWhy})");
        }

        /// <summary>Shows the pick's ski area, opens the hub and moves the seq on.</summary>
        private void PickInHub(HubWorldPick pick, Entity sign, string what)
        {
            Select(sign, what, true);
            m_LastUserSelectAt = UnityEngine.Time.realtimeSinceStartup;   // a user action (rule 7's quiet guard)
            if (!m_HubOpen.value)
                SetOpen(true, what);
            pick.Seq = ++m_WorldPickSeq;
            m_WorldPickBinding.Update(pick);
            WorldPicks++;
            LastTriggerText = what;
            Mod.Log.Info($"Hub [pick] {what} in {ResortLabel(sign)}");
        }
    }
}
