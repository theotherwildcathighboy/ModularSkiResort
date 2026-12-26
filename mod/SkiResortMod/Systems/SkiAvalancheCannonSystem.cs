// The avalanche cannons of the city: which ones stand, and what the player pays for a shot. Which trails they protect and when they fire is
// SkiHazardSystem.Cannon.cs; the rules are AvalancheCannonRules.cs.
// It has no update of its own: the hazards read the list with every update of theirs, the hub and the colors when they show it. Reading
// costs one pass over the city's service buildings, and nothing while the cannon's prefab is not in the game.
// Main thread only. Engine notes: EngineNotes/SkiAvalancheCannonSystem.md

using System.Collections.Generic;
using Colossal.Entities;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiAvalancheCannonSystem : GameSystemBase
    {
        internal struct Cannon
        {
            public Entity Building, Gate;   // Gate: the nearest Welcome Sign, for the hub's row and the season
            public float3 At;
            public quaternion Turn;
            public bool On, Destroyed;
        }

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiSeasonSystem m_Seasons;
        private SkiGuestCounterSystem m_Counter;
        private CitySystem m_City;
        private EntityQuery m_ServiceBuildings;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<Game.Objects.Transform> m_TransformRO;   // no wait on the move jobs: a building's pose is not theirs
        private readonly List<Cannon> m_Cannons = new List<Cannon>();
        private ulong m_Sig;

        /// <summary>The cannons at the last Read, destroyed ones too.</summary>
        internal IReadOnlyList<Cannon> Cannons => m_Cannons;

        /// <summary>++ when a cannon came, went, moved, turned, or was switched on or off.</summary>
        internal int Revision { get; private set; }

        /// <summary>++ with every shot.</summary>
        internal int ShotRevision { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_ServiceBuildings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<CityServiceUpkeep>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Owner>() },
            });
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            Mod.Log.Info($"{nameof(SkiAvalancheCannonSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiAvalancheCannonSystem), perfT0);
        }

        private static void OnUpdateBody()
        {
        }

        /// <summary>Brings the list up to date and returns Revision.</summary>
        internal int Read()
        {
            HashSet<Entity> prefabs = m_PrefabCatalog.CannonPrefabSet;
            if (prefabs.Count == 0 && m_Cannons.Count == 0)
                return Revision;
            m_PrefabRO.Update(this);
            m_BuildingRO.Update(this);
            m_TransformRO.Update(this);
            var found = new List<Cannon>();
            ulong sig = SkiRunRatingRules.FnvOffset;
            if (prefabs.Count > 0 && !m_ServiceBuildings.IsEmptyIgnoreFilter)
                using (NativeArray<Entity> all = m_ServiceBuildings.ToEntityArray(Allocator.Temp))   // perf-sync-ok: no enableable type, no change filter: no wait
                    for (int i = 0; i < all.Length; i++)
                    {
                        Entity b = all[i];
                        if (!m_PrefabRO.TryGetComponent(b, out PrefabRef pr) || !prefabs.Contains(pr.m_Prefab) ||
                            !m_TransformRO.TryGetComponent(b, out Game.Objects.Transform t) || !math.all(math.isfinite(t.m_Position)))
                            continue;
                        if (!m_Ownership.TryNearestGateEntity(t.m_Position.xz, out Entity gate, out _))
                            gate = Entity.Null;
                        var c = new Cannon
                        {
                            Building = b, Gate = gate, At = t.m_Position, Turn = t.m_Rotation, Destroyed = EntityManager.HasComponent<Destroyed>(b),
                            On = m_BuildingRO.TryGetComponent(b, out Building data) && !BuildingUtils.CheckOption(data, BuildingOption.Inactive),
                        };
                        found.Add(c);
                        sig = Mix(Mix(sig, b), gate);
                        sig = SkiRunRatingRules.Mix(sig, math.hash(new float4(c.At, (c.On ? 1f : 0f) + (c.Destroyed ? 2f : 0f))));
                        sig = SkiRunRatingRules.Mix(sig, math.hash(c.Turn.value));
                    }
            sig = SkiRunRatingRules.Mix(sig, (uint)found.Count);
            if (sig == m_Sig)
                return Revision;
            m_Sig = sig;
            m_Cannons.Clear();
            m_Cannons.AddRange(found);
            return ++Revision;
        }

        private static ulong Mix(ulong h, Entity e) => SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(h, (uint)e.Index), (uint)e.Version);

        /// <summary>The shots of <paramref name="cannon"/> in the season that is or was last open there.</summary>
        internal int ShotsOf(in Cannon cannon) =>
            EntityManager.TryGetComponent(cannon.Building, out SkiAvalancheCannon had) ? had.ShotsIn(m_Seasons.KeyOf(cannon.Gate)) : 0;

        /// <summary><paramref name="cannon"/> fired for one trail of <paramref name="area"/>: it counts the shot, and the gas is upkeep of the
        /// trails there.</summary>
        internal void Shot(Entity cannon, Entity area)
        {
            int at = m_Cannons.FindIndex(c => c.Building == cannon);
            if (at < 0)
                return;
            int season = m_Seasons.KeyOf(m_Cannons[at].Gate);
            if (EntityManager.TryGetComponent(cannon, out SkiAvalancheCannon had))
                EntityManager.SetComponentData(cannon, had.WithShots(season, 1));   // perf-sync-ok: a few shots on a storm morning, only the main thread writes this type
            else
                EntityManager.AddComponentData(cannon, new SkiAvalancheCannon(season, 1));   // SPARE-OK: only in the else of TryGetComponent
            ShotRevision++;
            Entity city = m_City.City;
            if (city == Entity.Null || !EntityManager.TryGetComponent(city, out PlayerMoney money))   // perf-sync-ok: as above
                return;
            money.Subtract(AvalancheCannonRules.GasPerTrail);
            EntityManager.SetComponentData(city, money);   // perf-sync-ok: as above
            m_Counter ??= World.GetExistingSystemManaged<SkiGuestCounterSystem>();
            m_Counter?.Ledger.AddRunUpkeep(new EntityRef(area.Index, area.Version), AvalancheCannonRules.GasPerTrail);
        }
    }
}
