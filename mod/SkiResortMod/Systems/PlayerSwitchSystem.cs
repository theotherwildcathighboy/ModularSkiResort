// The player's own Off switch wins over a close by the resort in the same frame.
// Both send vanilla's policy event through the EndFrameBarrier. The info panel does it in GameManager.UpdateUI, the simulation after it in
// LateUpdate, so the resort's event is always the later one, and OffSeasonStaffSystem cannot see the player's before it. ModifiedSystem
// applies the events in order and keeps the last: the building would carry the resort's marker and open again in season.
// Here the resort's event takes the values of the player's. Registered right before ModifiedSystem (load-bearing). Runs only in a frame
// with a policy event. Engine notes: EngineNotes/OffSeasonStaffSystem.md

using Game;
using Game.Common;
using Game.Policies;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class PlayerSwitchSystem : GameSystemBase
    {
        private OffSeasonStaffSystem m_Staff;
        private EntityQuery m_Events;   // ModifiedSystem's own query, so the same order

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Staff = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Events = GetEntityQuery(ComponentType.ReadOnly<Event>(), ComponentType.ReadOnly<Modify>());
            RequireForUpdate(m_Events);
            Mod.Log.Info($"{nameof(PlayerSwitchSystem)} created (the player's Off switch before a close by the resort)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(PlayerSwitchSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            Entity inactive = m_Staff.InactivePolicy;
            if (inactive == Entity.Null || m_Events.CalculateEntityCount() < 2)
                return;
            using NativeArray<Entity> entities = m_Events.ToEntityArray(Allocator.Temp);
            using NativeArray<Modify> events = m_Events.ToComponentDataArray<Modify>(Allocator.Temp);
            bool ByResort(int i) => OffSeasonRules.ClosedByResort((events[i].m_Flags & PolicyFlags.Active) != 0, events[i].m_Adjustment);
            for (int i = 0; i < events.Length; i++)
            {
                Modify close = events[i];
                if (close.m_Policy != inactive || !ByResort(i))
                    continue;
                int player = OffSeasonRules.PlayerSwitchOver(i, events.Length, k => events[k].m_Policy == inactive && events[k].m_Entity == close.m_Entity, ByResort);
                if (player < 0)
                    continue;
                EntityManager.SetComponentData(entities[i], events[player]);
                Mod.Log.Info($"OffSeason [close] {SkiLog.Ent(close.m_Entity)}: the player switched it in the same frame, the player's switch stands");
            }
        }
    }
}
