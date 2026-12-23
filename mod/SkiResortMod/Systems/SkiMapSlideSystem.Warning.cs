// The warning before a slide outside the ski areas, with the game's own parts: a city with an early disaster warning system gets the lead
// time the game gives its storms (CityModifierType.DisasterWarningTime), its siren sounds, and the people in the slide's way go to a
// shelter (Endanger -> InDanger -> evacuation). The game drops a danger whose event has no Duration that still runs. An event of its own
// would need a prefab of its own and would stay in the save, so the city entity carries one Duration for all slides that are due or run.
// The game ends the danger by itself once that is over, with or without this mod. A city without the building has no warning, as with
// a storm.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Events;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiMapSlideSystem
    {
        private const float FramesPerSecond = 60f;
        private const uint AfterFrames = 30 * 60;   // the people stay away this long after the slide's start, as with a storm

        private EntityArchetype m_EndangerEvent;
        private EntityQuery m_SirenQuery;

        private void CreateWarning()
        {
            m_EndangerEvent = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Endanger>());
            m_SirenQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Buildings.EarlyDisasterWarningSystem>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Destroyed>(), ComponentType.Exclude<Temp>());
        }

        private uint WarningFrames(Entity city)
        {
            float s = 0f;
            if (EntityManager.TryGetBuffer(city, true, out DynamicBuffer<CityModifier> mods))
                CityUtils.ApplyModifier(ref s, mods, CityModifierType.DisasterWarningTime);
            return s > 0f ? (uint)(math.min(s, 600f) * FramesPerSecond) : 0u;
        }

        /// <summary><paramref name="k"/>: the asked slide.</summary>
        private void Warn(Entity city, IMapSlideHost host, int k, byte size, uint now, uint start)
        {
            uint end = start + AfterFrames;
            var run = new Duration { m_StartFrame = start, m_EndFrame = end };
            // another slide is due or runs: its people stay away too
            if (EntityManager.TryGetComponent(city, out Duration other))   // perf-sync-ok: once per slide with a warning (rare)
            {
                run.m_StartFrame = math.min(run.m_StartFrame, other.m_StartFrame);
                run.m_EndFrame = math.max(run.m_EndFrame, other.m_EndFrame);
                EntityManager.SetComponentData(city, run);
            }
            else
                EntityManager.AddComponentData(city, run);
            using (NativeArray<Entity> sirens = m_SirenQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in sirens)
                {
                    EntityManager.AddComponentData(e, new EarlyDisasterWarningDuration { m_EndFrame = start });
                    if (!EntityManager.HasComponent<EffectsUpdated>(e))
                        EntityManager.AddComponent<EffectsUpdated>(e);
                }
            var warned = new List<Entity>();
            foreach (MapSlideHit h in m_Hits)
                if (h.Slide == k && h.Kind == AvalancheZone.Building && Hit(h, size, null, city, host, false, out _, out _) is MapSlideFate f && (f == MapSlideFate.Damage || f == MapSlideFate.Destroy || f == MapSlideFate.People))
                    warned.Add(h.Entity);
            if (warned.Count > 0)
                using (var events = new NativeArray<Entity>(warned.Count, Allocator.Temp))
                {
                    EntityManager.CreateEntity(m_EndangerEvent, events);
                    for (int i = 0; i < events.Length; i++)
                        EntityManager.SetComponentData(events[i], new Endanger
                        {
                            m_Event = city, m_Target = warned[i], m_EndFrame = end,
                            m_Flags = EntityManager.HasComponent<Game.Buildings.EmergencyShelter>(warned[i]) ? DangerFlags.StayIndoors : DangerFlags.Evacuate,
                        });
                }
            Mod.Log.Info($"Map slide warning: {(start - now) / FramesPerSecond:F0} s ahead, {warned.Count} building(s) told to evacuate");
        }

        /// <summary>After the last slide that is due or runs the people come back. Nothing while there is another.</summary>
        private void EndWarning(Entity city)
        {
            if (!AllLying(city) || !EntityManager.HasComponent<Duration>(city))
                return;
            EntityManager.RemoveComponent<Duration>(city);
        }
    }
}
