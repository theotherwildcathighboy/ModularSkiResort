// StaffWriter: the WorkProvider write that MountainJobsSystem (a carrier sign) and OffSeasonStaffSystem (a seasonal building back at a
// road) share. A new WorkProvider starts with vanilla's service-building grace as a negative cooldown, and gets an Employee buffer when it
// has none, as ServiceUpgradeSystem and CityServiceWorkplaceInitializeSystem do. Main thread.

using Game.Companies;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class StaffWriter
    {
        /// <summary>BuildingEfficiencyParameterData.m_ServiceBuildingEfficiencyGracePeriod, 0 without the singleton.</summary>
        public static short GracePeriod(EntityQuery efficiencyParams)
        {
            if (efficiencyParams.IsEmptyIgnoreFilter)
                return 0;
            return efficiencyParams.GetSingleton<BuildingEfficiencyParameterData>().m_ServiceBuildingEfficiencyGracePeriod;
        }

        /// <summary>Adds WorkProvider (target workplaces, cooldown -grace) and an Employee buffer when there is none.</summary>
        public static void AddProvider(EntityManager em, Entity building, int target, short grace)
        {
            em.AddComponentData(building, new WorkProvider { m_MaxWorkers = target, m_EfficiencyCooldown = (short)(-grace) });
            if (!em.HasBuffer<Employee>(building))
                em.AddBuffer<Employee>(building);
        }
    }
}
