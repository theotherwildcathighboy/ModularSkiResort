// Op "leftovers": saved ski records on an entity that is no object and no trail (LeftoverClearSystem.cs, 1.1.2).
//   {op:"leftovers"}            read: the count per saved type, and the total of entities
//   {op:"leftovers", plant:N}   makes N entities that hold only SkiResortMonthInProgress, as in the player report. For throwaway copies only.
// Types by reflection, so the op also runs against a build older than the fix.

using System;
using System.Linq;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private static readonly string[] s_LeftoverTypes =
        {
            "SkiResortMonthInProgress", "SkiPassPlan", "SkiResortHistoryMonth", "SkiSeasonOpened", "SkiLodgeNumber", "SkiLiftNumber", "SkiMergedLodge",
            "SkiRunBinding", "SkiRunName", "SkiRulesStamp", "SkiSeasonPass", "SkiAbility", "SkiCustodyVehicle", "SkiLiftService",
        };

        private JObject LeftoversCommand(JObject args)
        {
            int plant = (int?)args["plant"] ?? 0;
            if (plant < 0 || plant > 5000000)
                throw new ArgumentException("plant must be 0 to 5000000");
            if (plant > 0)
            {
                EntityArchetype a = EntityManager.CreateArchetype(
                    ComponentType.ReadWrite(FindType("SkiResortMod.Systems.SkiResortMonthInProgress")), ComponentType.ReadWrite<Simulate>());
                using (var made = new Unity.Collections.NativeArray<Entity>(plant, Unity.Collections.Allocator.Temp))
                    EntityManager.CreateEntity(a, made);
            }
            ComponentType trail = ComponentType.ReadOnly(FindType("SkiResortMod.Systems.SkiTrail"));
            var none = new[] { ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<PrefabData>(), trail, ComponentType.ReadOnly<Game.City.City>() };
            ComponentType[] types = s_LeftoverTypes.Select(n => ComponentType.ReadOnly(FindType("SkiResortMod.Systems." + n))).ToArray();
            var result = new JObject { ["planted"] = plant, ["total"] = LeftoverCount(types, none) };
            var by = new JObject();
            for (int i = 0; i < types.Length; i++)
            {
                int n = LeftoverCount(new[] { types[i] }, none);
                if (n > 0)
                    by[s_LeftoverTypes[i]] = n;
            }
            result["byType"] = by;
            result["trails"] = LeftoverCount(new[] { trail }, new ComponentType[0]);
            result["signsWithMonth"] = LeftoverCount(new[] { types[0] }, new ComponentType[0]) - ((int?)by["SkiResortMonthInProgress"] ?? 0);
            return result;
        }

        private int LeftoverCount(ComponentType[] any, ComponentType[] none)
        {
            using (EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
                   { Any = any, None = none, Options = EntityQueryOptions.IncludeDisabledEntities }))
                return q.CalculateEntityCount();
        }
    }
}
