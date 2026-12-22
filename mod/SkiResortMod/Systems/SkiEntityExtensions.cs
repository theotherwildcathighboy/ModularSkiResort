// SkiEntityExtensions: the EntityManager reads and writes the two custody systems (SkiRiderSystem, SkiCarrierSystem) each carried as
// private copies. Main thread.

using Game.Common;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class SkiEntityExtensions
    {
        /// <summary>Not Null, exists and not Deleted.</summary>
        public static bool Live(this EntityManager em, Entity e) => e != Entity.Null && em.Exists(e) && !em.HasComponent<Deleted>(e);

        /// <summary>Live, and still an object. A destroyed entity that carries another mod's cleanup component stays behind as a shell: it
        /// exists and is not Deleted, but has no PrefabRef. A component added to it is saved for good (LeftoverClearSystem).</summary>
        public static bool LiveObject(this EntityManager em, Entity e) => em.Live(e) && em.HasComponent<PrefabRef>(e);

        /// <summary>No PrefabRef, or a prefab without an enabled PrefabData (a placeholder or a prefab that is gone).</summary>
        public static bool IsPlaceholder(this EntityManager em, Entity v)
        {
            if (!em.HasComponent<PrefabRef>(v))
                return true;
            Entity p = em.GetComponentData<PrefabRef>(v).m_Prefab;
            return !em.HasComponent<PrefabData>(p) || !em.IsComponentEnabled<PrefabData>(p);
        }

        /// <summary>Set the component when the entity has it, else add it.</summary>
        public static void Set<T>(this EntityManager em, Entity e, T value) where T : unmanaged, IComponentData
        {
            if (em.HasComponent<T>(e))
                em.SetComponentData(e, value);
            else
                em.AddComponentData(e, value);
        }
    }
}
