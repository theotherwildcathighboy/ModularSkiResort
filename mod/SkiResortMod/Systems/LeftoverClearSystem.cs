// Leftover records: a saved component of ours on an entity that is no object (no PrefabRef) and no trail. The game saves such an entity
// (SerializerSystem.cs CreateQuery takes any entity with a serializable component), but its ClearSystem destroys only entities that carry
// one of its 20 types, so a load from inside a city kept the session's leftovers beside the file's. The next save wrote both: the count
// grew with every load until a save crashed (player report, 1.1.1: 3.9 million SkiResortMonthInProgress).
// LeftoverClearSystem runs before ClearSystem, LeftoverRepairSystem after the city is read. Trails have no PrefabRef by design:
// TrailClearSystem clears them, and both queries leave them out. The city entity has none either: both leave it out too.
// The list holds every SaveLayouts row but SkiTrail (gate SL-LR). A new saved type is one more line here.

using Game;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class LeftoverRecords
    {
        public static EntityQueryDesc Query()
        {
            return new EntityQueryDesc
            {
                Any = new[]
                {
                    ComponentType.ReadOnly<SkiRunBinding>(),
                    ComponentType.ReadOnly<SkiRunTreeMember>(),
                    ComponentType.ReadOnly<SkiSeasonPass>(),
                    ComponentType.ReadOnly<SkiResortHistoryMonth>(),
                    ComponentType.ReadOnly<SkiResortMonthInProgress>(),
                    ComponentType.ReadOnly<SkiRunPropMember>(),
                    ComponentType.ReadOnly<SkiRunPropSettings>(),
                    ComponentType.ReadOnly<SkiLodgeNumber>(),
                    ComponentType.ReadOnly<SkiTrackSnow>(),
                    ComponentType.ReadOnly<SkiRunName>(),
                    ComponentType.ReadOnly<SkiMergedLodge>(),
                    ComponentType.ReadOnly<SkiTrackPack>(),
                    ComponentType.ReadOnly<SkiRulesStamp>(),
                    ComponentType.ReadOnly<SkiPassPlan>(),
                    ComponentType.ReadOnly<SkiSeasonPassArea>(),
                    ComponentType.ReadOnly<SkiCustodyVehicle>(),
                    ComponentType.ReadOnly<SkiLiftService>(),
                    ComponentType.ReadOnly<SkiTrailPoint>(),
                    ComponentType.ReadOnly<SkiTrailSnow>(),
                    ComponentType.ReadOnly<SkiCoverageRow>(),
                    ComponentType.ReadOnly<SkiConverted>(),
                    ComponentType.ReadOnly<SkiAbility>(),
                    ComponentType.ReadOnly<SkiTrailHazard>(),
                    ComponentType.ReadOnly<SkiTrailNumber>(),
                    ComponentType.ReadOnly<SkiTrailFeature>(),
                    ComponentType.ReadOnly<SkiSeasonOpened>(),
                    ComponentType.ReadOnly<SkiLiftNumber>(),
                    ComponentType.ReadOnly<SkiMapArea>(),
                    ComponentType.ReadOnly<SkiMapLift>(),
                    ComponentType.ReadOnly<SkiGroomingShed>(),
                    ComponentType.ReadOnly<SkiPumpHouse>(),
                    ComponentType.ReadOnly<SkiTrailSlide>(),
                    ComponentType.ReadOnly<SkiSnowOrder>(),
                    ComponentType.ReadOnly<SkiMapSlide>(),
                    ComponentType.ReadOnly<SkiAvalancheCannon>(),
                    ComponentType.ReadOnly<SkiTrailLoad>(),
                    ComponentType.ReadOnly<SkiBusRoute>(),
                    ComponentType.ReadOnly<SkiSeasonMonth>(),
                    ComponentType.ReadOnly<SkiSetting>(),
                    ComponentType.ReadOnly<SkiNews>(),
                    ComponentType.ReadOnly<SkiRecord>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<PrefabData>(),
                    ComponentType.ReadOnly<SkiTrail>(),
                    ComponentType.ReadOnly<Game.City.City>(),   // SkiSetting, SkiMapSlide, SkiNews and SkiRecord stand on it, and it has no PrefabRef
                },
                Options = EntityQueryOptions.IncludeDisabledEntities,
            };
        }
    }

    /// <summary>Before a city is read: destroys the leftovers of the city that is still in memory.</summary>
    public sealed partial class LeftoverClearSystem : GameSystemBase
    {
        private EntityQuery m_Leftovers;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Leftovers = GetEntityQuery(LeftoverRecords.Query());
            Mod.Log.Info($"{nameof(LeftoverClearSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LeftoverClearSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Leftovers.IsEmptyIgnoreFilter)
                return;
            int n = m_Leftovers.CalculateEntityCount();
            EntityManager.DestroyEntity(m_Leftovers);   // TRAILDEL-OK: the query leaves out every trail
            Mod.Log.Info($"Leftovers [clear] load: {n} saved record(s) without an object destroyed with the previous city");
        }
    }

    /// <summary>After a city is read: destroys the leftovers that the save held, before any of our systems reads them.</summary>
    public sealed partial class LeftoverRepairSystem : GameSystemBase
    {
        private EntityQuery m_Leftovers;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Leftovers = GetEntityQuery(LeftoverRecords.Query());
            Mod.Log.Info($"{nameof(LeftoverRepairSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LeftoverRepairSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Leftovers.IsEmptyIgnoreFilter)
                return;
            int n = m_Leftovers.CalculateEntityCount();
            EntityManager.DestroyEntity(m_Leftovers);   // TRAILDEL-OK: the query leaves out every trail
            Mod.Log.Info($"Leftovers [repair] load: the save held {n} saved record(s) without an object; removed, the next save is written without them");
        }
    }
}
