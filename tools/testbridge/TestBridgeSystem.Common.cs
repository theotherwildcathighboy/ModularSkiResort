// Small helpers that several ops share: names, owners, positions, spreads, and types found by name (reflection reaches a mod's types without
// a reference to it).

using System;
using System.Collections.Generic;
using System.Linq;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>A type of any loaded assembly by its full name, or null.</summary>
        private static Type FindTypeByName(string fullName)
        {
            foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = asm.GetType(fullName, false);
                if (t != null)
                    return t;
            }
            return null;
        }

        private static object Field(object o, string name)
        {
            System.Reflection.FieldInfo f = o.GetType().GetField(name);
            if (f == null)
                throw new InvalidOperationException("no field " + name + " on " + o.GetType().Name);
            return f.GetValue(o);
        }

        /// <summary>"Prefab name 12:3".</summary>
        private string NameAndId(Entity e)
            => (EntityManager.HasComponent<PrefabRef>(e) ? m_Prefabs.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab) : "?") + $" {e.Index}:{e.Version}";

        private float2 PositionXz(Entity e) => EntityManager.GetComponentData<Game.Objects.Transform>(e).m_Position.xz;

        /// <summary>count, mean and the 10 / 25 / 50 / 75 / 90 % points.</summary>
        private static JObject Spread(List<double> v)
        {
            v.Sort();
            double Q(double f) => Math.Round(v[Math.Min(v.Count - 1, (int)(f * v.Count))], 2);
            return v.Count == 0 ? new JObject { ["count"] = 0 } : new JObject
            {
                ["count"] = v.Count, ["mean"] = Math.Round(v.Average(), 2), ["p10"] = Q(0.1), ["p25"] = Q(0.25), ["p50"] = Q(0.5), ["p75"] = Q(0.75), ["p90"] = Q(0.9),
            };
        }

        /// <summary>The kind of owner, or null and the home when the car belongs to residents with one.</summary>
        private string CarOwnerKind(Entity car, out Entity home)
        {
            home = Entity.Null;
            if (!EntityManager.HasComponent<Game.Vehicles.PersonalCar>(car))
                return "company or city service";
            Entity household = EntityManager.HasComponent<Owner>(car) ? EntityManager.GetComponentData<Owner>(car).m_Owner : Entity.Null;
            if (household == Entity.Null || !EntityManager.Exists(household))
                return "nobody";
            if (EntityManager.HasComponent<TouristHousehold>(household))
                return "tourists";
            if (EntityManager.HasComponent<CommuterHousehold>(household))
                return "commuters from outside";
            home = EntityManager.HasComponent<PropertyRenter>(household) ? EntityManager.GetComponentData<PropertyRenter>(household).m_Property : Entity.Null;
            if (home == Entity.Null || !EntityManager.HasComponent<Game.Objects.Transform>(home))
                return "residents without a home";
            return null;
        }

        /// <summary>What the driver (the car's keeper) does now. No keeper = the car waits for its household, as at home.</summary>
        private string CarDriverDoing(Entity car)
        {
            Entity keeper = EntityManager.HasComponent<Game.Vehicles.PersonalCar>(car) ? EntityManager.GetComponentData<Game.Vehicles.PersonalCar>(car).m_Keeper : Entity.Null;
            if (keeper == Entity.Null || !EntityManager.Exists(keeper))
                return "no driver now";
            Entity building = EntityManager.HasComponent<CurrentBuilding>(keeper) ? EntityManager.GetComponentData<CurrentBuilding>(keeper).m_CurrentBuilding : Entity.Null;
            if (building == Entity.Null)
                return "on the way";
            string kind = null;
            PlaceKindExtra(building, ref kind);
            if (EntityManager.HasComponent<Worker>(keeper) && TopOwner(EntityManager.GetComponentData<Worker>(keeper).m_Workplace) == TopOwner(building))
                return kind != null ? "at work in " + kind : "at work elsewhere";
            return kind != null ? "guest in " + kind : "in another building";
        }

        private Entity TopOwner(Entity e)
        {
            for (int i = 0; i < 8 && e != Entity.Null && EntityManager.Exists(e) && EntityManager.HasComponent<Owner>(e); i++)
            {
                Entity up = EntityManager.GetComponentData<Owner>(e).m_Owner;
                if (up == Entity.Null)
                    break;
                e = up;
            }
            return e;
        }

        private string TopOwnerName(Entity lane)
        {
            Entity top = TopOwner(lane);
            return top == Entity.Null || !EntityManager.Exists(top) ? "?" : NameAndId(top);
        }
    }
}
