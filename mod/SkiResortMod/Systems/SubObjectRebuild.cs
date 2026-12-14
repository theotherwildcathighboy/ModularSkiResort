// SubObjectRebuild: asks the game to rebuild one owner's sub-objects from its prefab rows with one {Event, SubObjectsUpdated(owner)}
// entity, vanilla's own idiom (WetnessSystem.cs:91-95). SubObjectSystem consumes it at the next Modification2B (query :3944-3951) and the
// event cleanup removes the entity. The season dress, the sub-object retrofit, the lift park and respace passes and the sync steps use it.

using Game.Objects;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class SubObjectRebuild
    {
        /// <summary>The event archetype; each caller makes it once in OnCreate.</summary>
        public static EntityArchetype Archetype(EntityManager em) =>
            em.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<SubObjectsUpdated>());

        /// <summary>The event, made now.</summary>
        public static void Ask(EntityManager em, EntityArchetype archetype, Entity owner)
        {
            using (var created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                em.CreateEntity(archetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                em.SetComponentData(created[0], new SubObjectsUpdated(owner));
            }
        }

        /// <summary>The event, made when <paramref name="ecb"/> plays back.</summary>
        public static void Ask(EntityCommandBuffer ecb, EntityArchetype archetype, Entity owner)
        {
            Entity ev = ecb.CreateEntity(archetype);
            ecb.SetComponent(ev, new SubObjectsUpdated(owner));
        }
    }
}
