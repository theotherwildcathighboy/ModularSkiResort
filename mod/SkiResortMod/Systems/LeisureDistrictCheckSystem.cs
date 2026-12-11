// Park district "do no harm" check (B5, OPPORTUNITIES 2 / R9). Every 256 sim frames, Game mode only, it counts the city's vanilla
// LeisureDistrict entities (the Park District of the Park Adventures DLC, or another mod's). Behavior keys on that PRESENCE alone, never
// on DLC ownership (no PlatformManager read: the code that runs is base game, DLC is content only, DECISIONS 701). With none, the system
// does one empty-query test per interval and nothing else changes. With one or more it counts our resort buildings (sign, lodge, station,
// depot, school, patrol) whose CurrentOverlayDistrict is a LeisureDistrict, writes one log line per change, and answers the ticket system:
// CitizenOnDistrictVisit (the guest is on the game's district visit, so the district's entry fee is already booked: DistrictCoverRule).
// The count feeds the hub note (CityStats.ParkDistrictBuildings). Read-only: it never writes a component. Never creates a district prefab
// (that would hand out paid content).
// Phase: GameSimulation, interval 256, not load-bearing. Logs: ARMED once per load, one first-scan line, one line per change (cap 8).
// Engine notes: EngineNotes/LeisureDistrictCheckSystem.md

using System;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class LeisureDistrictCheckSystem : GameSystemBase
    {
        private const int ChangeLinesMax = 8;
        private const int UpdateIntervalFrames = 256;

        private SkiPrefabCatalogSystem m_Catalog;
        private EntityQuery m_DistrictQuery;
        private EntityQuery m_InsideQuery;

        private bool m_Armed, m_FirstLogged, m_ErrorLogged;
        private int m_Districts, m_Inside, m_Signs, m_Lodges, m_Others, m_Lines, m_Scans;
        private int m_LastDistricts, m_LastInside;
        private int m_CoveredGuests;

        /// <summary>At least one LeisureDistrict exists now (the last scan).</summary>
        internal bool DistrictInCity => m_Armed && m_Districts > 0;

        /// <summary>Our resort buildings inside a LeisureDistrict at the last scan (0 = none, or no district).</summary>
        internal int BuildingsInDistrict => m_Armed ? m_Inside : 0;

        /// <summary>Guests the ticket system skipped for a paid district entry since the load (DUMP).</summary>
        internal int CoveredGuests => m_CoveredGuests;

        internal void AddCovered(int people)
        {
            m_CoveredGuests += Math.Max(0, people);
        }

        /// <summary>The counted citizen is on the game's district visit: an enabled AreaVisitor (LeisureSystem.cs:1506-1523 sets it when the
        /// visit starts, the game's area visitor event system clears it at the end, :210-211). Main thread, one lookup per leisure arrival, only asked
        /// while a district exists.</summary>
        internal bool CitizenOnDistrictVisit(Entity citizen)
        {
            return citizen != Entity.Null && EntityManager.Exists(citizen) && EntityManager.HasComponent<Game.Citizens.AreaVisitor>(citizen) &&
                   EntityManager.IsComponentEnabled<Game.Citizens.AreaVisitor>(citizen) &&
                   EntityManager.GetComponentData<Game.Citizens.AreaVisitor>(citizen).m_VisitorEntity != Entity.Null;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_DistrictQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Areas.LeisureDistrict>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_InsideQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Areas.CurrentOverlayDistrict>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            Mod.Log.Info($"{nameof(LeisureDistrictCheckSystem)} created (a vanilla LeisureDistrict in the city, never DLC ownership)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_FirstLogged = m_ErrorLogged = false;
            m_Districts = m_Inside = m_Signs = m_Lodges = m_Others = m_Lines = m_Scans = 0;
            m_LastDistricts = m_LastInside = 0;
            m_CoveredGuests = 0;
            if (m_Armed)
                SkiLog.Armed("LeisureDistrictCheck", "LeisureDistrictCheck: ARMED — keyed on a LeisureDistrict existing in the city, never on owning the DLC. With one, our ski " +
                             "buildings inside it are counted and a guest already on the district's visit (its entry fee booked by the game) skips the " +
                             "lift ticket: nobody pays twice. Our ski-day claims bypass the district and pay our ticket. With none, nothing changes");
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return UpdateIntervalFrames;
        }

        protected override void OnUpdate()
        {
            if (!m_Armed)
                return;
            try
            {
                Scan();
            }
            catch (Exception e)
            {
                m_Armed = false;
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(LeisureDistrictCheckSystem)} EXCEPTION - the park district check stops until the next game load " +
                                  $"(tickets run as before, no district cover). Please report this stack:\n{e}");
                }
            }
        }

        private void Scan()
        {
            m_Scans++;
            m_LastDistricts = m_Districts;
            m_LastInside = m_Inside;
            m_Districts = m_DistrictQuery.CalculateEntityCount();
            m_Inside = m_Signs = m_Lodges = m_Others = 0;
            if (m_Districts > 0)
                CountInside();
            if (!m_FirstLogged)
            {
                m_FirstLogged = true;
                Mod.Log.Info(m_Districts == 0
                    ? "LeisureDistrictCheck [first scan]: no park district in the city. Nothing to do"
                    : $"LeisureDistrictCheck [first scan]: {m_Districts} park district(s) in the city; {Describe()}");
                return;
            }
            if (DistrictCoverRule.LogsChange(m_LastDistricts, m_Districts, m_LastInside, m_Inside, m_Lines, ChangeLinesMax))
            {
                m_Lines++;
                Mod.Log.Info($"LeisureDistrictCheck [change]: {m_Districts} park district(s); {Describe()}" +
                             (m_Lines == ChangeLinesMax ? " (last change line this load)" : string.Empty));
            }
        }

        private void CountInside()
        {
            NativeArray<Entity> entities = m_InsideQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity e = entities[i];
                    Entity district = EntityManager.GetComponentData<Game.Areas.CurrentOverlayDistrict>(e).m_District;
                    if (district == Entity.Null || !EntityManager.Exists(district) || !EntityManager.HasComponent<Game.Areas.LeisureDistrict>(district))
                        continue;
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (m_Catalog.IsSign(prefab))
                        m_Signs++;
                    else if (m_Catalog.IsLodge(prefab))
                        m_Lodges++;
                    else if (m_Catalog.IsStation(prefab) || m_Catalog.DepotPrefabSet.Contains(prefab) || m_Catalog.SchoolPrefabSet.Contains(prefab) ||
                             m_Catalog.PatrolPrefabSet.Contains(prefab))
                        m_Others++;
                    else
                        continue;
                    m_Inside++;
                }
            }
            finally
            {
                entities.Dispose();
            }
        }

        private string Describe()
        {
            return m_Inside == 0
                ? "none of our resort buildings stands inside one"
                : $"{m_Inside} of our resort buildings stand inside ({m_Signs} Welcome Sign(s), {m_Lodges} lodge(s), {m_Others} other); " +
                  "guests already on the district's visit skip the lift ticket";
        }

        /// <summary>DUMP: the last scan and the covered guests.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  park district check: armed ").Append(m_Armed).Append(", scans ").Append(m_Scans).Append(", districts ").Append(m_Districts)
              .Append(", our buildings inside ").Append(m_Inside).Append(" (signs ").Append(m_Signs).Append(", lodges ").Append(m_Lodges)
              .Append(", other ").Append(m_Others).Append("), guests covered by a paid entry ").Append(m_CoveredGuests).Append('\n');
        }
    }
}
