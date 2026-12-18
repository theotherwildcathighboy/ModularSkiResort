// Ski day stays on game 1.7: the lodges' leisure points (1.0.5).
// 1.7's LeisureSystem ends an ordinary stay early by a leave roll per 30 s round (LeisureUtils.GetLeaveChancePerRound, 1.7.0f1
// LeisureUtils.cs:551-554): lerp(base, 1, shortfall x counter / 15). Base follows the venue value / m_ReferenceLeisurePoints (30) on
// LeisureConfigPrefab m_LeaveChancePerRoundCurve (0.5: 0.3, 1: 0.1, 1.5: 0.05, 2: 0.03). Shortfall = (the citizen's leisure quality - the
// venue's visit grade) / quality, grade = 10 x points / 34 (m_LeisureQualityCurve, m_LeisureQualityReferencePoints), quality 0-15. Our
// lodge prefabs carry no LeisureProfile, so they score m_DefaultLeisurePoints. The field initializers say 30 / 34; the shipped
// LeisureConfig asset differs: the running game logs default 17 and needs 160 points for grade 15 (1.7.0f1). With those defaults a 1.7 stay
// ends far earlier than a 1.0.4 stay by car. 1.0.4 behavior needs a lodge that no visitor finds below their own
// standard. Lodges have a real capacity (their lunch seats, ResortParkRulesSystem), and the venue value falls
// with occupancy (m_OccupancyValueCurve, LeisureSystem.cs:754-763). So at each game load this system gives each lodge prefab a
// LeisureProfileData of the smallest points whose visit grade reaches the top quality (15) at a FULL lodge (occupancy 1.0):
// SkiDayRules.LodgePointsForFullGrade. The prefab-script defaults give 85 (the spec's value); the shipped asset needs more and may pass the
// byte cap (255), then 255 is used and the line says how far grade 15 holds. Read from the running config, never hard-coded; the load line
// prints the config values it used.
// Runtime only: the prefab entity's component, no .Prefab file edit (the shipped-prefab freeze), nothing saved (prefab data is rebuilt each
// session). A prefab that already carries LeisureProfileData (another mod's) is raised to that value, never lowered.
// Other readers of the points (1.7.0f1): the venue's leisure info view color (ObjectColorSystem.cs:1957), reviews and leisure grade
// (AreaVisitorEventSystem), a pathfind bonus inside a leisure district only (CitizenPathfindSetup.cs:386), district stats and the
// building's description (UI), and AttractionSystem only through a district's attractiveness/appeal transfer modifiers. Vanilla leisure
// seekers outside a leisure district pick by type, not points: the guest counter logs the ones at our lodges ("not counted as guests").
// The bus depot is a LeisureProvider too but a transit stop for skiers, not a venue: left at the default.

using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Citizens;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDayVenuePointsSystem : GameSystemBase
    {
        /// <summary>Citizen.GetLeisureQuality's top value (Citizen.cs, 4 bits: 0-15). Repeated literally (no constant in the game).</summary>
        public const int TopQuality = 15;

        private static readonly string[] s_Lodges =
        {
            SkiCatalog.Names.LodgeAFrame, SkiCatalog.Names.LodgeHut, SkiCatalog.Names.LodgeMid,
            SkiCatalog.Names.LodgeSummit, SkiCatalog.Names.LodgeGrand,
        };

        private SkiPrefabCatalogSystem m_Catalog;   // the mod's own name resolver (the lodges are not found as PrefabID(BuildingPrefab, name))
        private EntityQuery m_ConfigQuery;

        /// <summary>The points given at the last load (0 = none yet). Read by the ski day status lines.</summary>
        internal int Points { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_ConfigQuery = GetEntityQuery(ComponentType.ReadOnly<LeisureConfigData>());
            Enabled = false;   // no per-frame work: the load hook does it all
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode != GameMode.Game)
                return;
            try
            {
                if (m_ConfigQuery.IsEmptyIgnoreFilter)
                {
                    Mod.Log.Warn("SkiDays [venue]: no LeisureConfigData; lodge leisure points left at the game's default");
                    return;
                }
                LeisureConfigData config = m_ConfigQuery.GetSingleton<LeisureConfigData>();
                LeisureConfigData cfg = config;   // the lambda cannot capture an in-parameter copy otherwise
                float valueAtFull = config.m_OccupancyValueCurve.Evaluate(1f);
                int points = SkiDayRules.LodgePointsForFullGrade(v => LeisureUtils.GetVisitGrade(in cfg, (float)v), valueAtFull, TopQuality, 255,
                                                                 out bool capped);
                int emptyPoints = PointsForTopGrade(config);   // grade 15 at an empty lodge (the no-capacity rule before 1.0.5's seats)
                // How far grade 15 holds: the highest occupancy (0.05 steps up to 2) whose venue value still grades 15 at these points.
                float holdsTo = 0f;
                for (int k = 0; k <= 40; k++)
                {
                    float x = k * 0.05f;
                    if (LeisureUtils.GetVisitGrade(in config, points * config.m_OccupancyValueCurve.Evaluate(x)) >= TopQuality - 0.001f)
                        holdsTo = x;
                    else
                        break;
                }
                var line = new StringBuilder();
                int set = 0;
                foreach (string name in s_Lodges)
                {
                    Entity e = m_Catalog.EntityOf(name);
                    if (e == Entity.Null)
                    {
                        line.Append(' ').Append(name).Append(" missing;");
                        continue;
                    }
                    if (!EntityManager.HasComponent<LeisureProviderData>(e))
                    {
                        line.Append(' ').Append(name).Append(" no LeisureProviderData (left);");   // Tourism Overhaul gates our lodges off leisure
                        continue;
                    }
                    int before = config.m_DefaultLeisurePoints;
                    if (EntityManager.TryGetComponent(e, out LeisureProfileData had))
                    {
                        before = had.m_LeisurePoints;
                        if (had.m_LeisurePoints < points)
                            EntityManager.SetComponentData(e, new LeisureProfileData { m_LeisurePoints = (byte)points });
                    }
                    else
                        EntityManager.AddComponentData(e, new LeisureProfileData { m_LeisurePoints = (byte)points });
                    set++;
                    line.Append(' ').Append(name).Append(' ').Append(before).Append(" -> ").Append(System.Math.Max(before, points)).Append(';');
                }
                Points = points;
                float grade = LeisureUtils.GetVisitGrade(in config, points);
                float baseChance = LeisureUtils.GetBaseLeaveChancePerRound(in config, points);
                Mod.Log.Info($"SkiDays [venue]: {set} lodge prefab(s) at {points} leisure points, " +
                             (capped ? $"the byte cap (no value up to 255 grades {TopQuality} at a full lodge; grade {TopQuality} holds up to occupancy {holdsTo:0.00}) "
                                     : $"the smallest whose visit grade reaches the top quality {TopQuality} at a full lodge (holds up to occupancy {holdsTo:0.00}) ") +
                             $"(occupancy value at full {valueAtFull:0.00}; {emptyPoints} would do at an empty lodge; empty-lodge grade {grade:0.0}, " +
                             $"base leave chance {baseChance:0.000} per round at full efficiency; config: default {config.m_DefaultLeisurePoints}, reference {config.m_ReferenceLeisurePoints}, " +
                             $"quality reference {config.m_LeisureQualityReferencePoints}, tiers {config.m_TinyLeisurePoints}/{config.m_SmallLeisurePoints}/" +
                             $"{config.m_MediumLeisurePoints}/{config.m_LargeLeisurePoints}, default grade " +
                             $"{LeisureUtils.GetVisitGrade(in config, config.m_DefaultLeisurePoints):0.0} base " +
                             $"{LeisureUtils.GetBaseLeaveChancePerRound(in config, config.m_DefaultLeisurePoints):0.000}; grade/base by points:{Curve(in config)});{line} runtime only, not saved");
            }
            catch (System.Exception ex)
            {
                Mod.Log.Error($"SkiDays [venue]: lodge leisure points not set: {ex}");
            }
        }

        /// <summary>The visit grade and base leave chance at sample points, for sizing a smaller value (the curve lives in the shipped asset).</summary>
        private static string Curve(in LeisureConfigData config)
        {
            var sb = new StringBuilder();
            foreach (int p in new[] { 17, 25, 35, 50, 75, 100, 130, 160, 200 })
                sb.Append(' ').Append(p).Append(' ').Append(LeisureUtils.GetVisitGrade(in config, p).ToString("0.0")).Append('/')
                  .Append(LeisureUtils.GetBaseLeaveChancePerRound(in config, p).ToString("0.000"));
            return sb.ToString();
        }

        /// <summary>The smallest points (1-255) whose visit grade reaches TopQuality, or 0.</summary>
        private static int PointsForTopGrade(in LeisureConfigData config)
        {
            for (int p = 1; p <= 255; p++)
                if (LeisureUtils.GetVisitGrade(in config, p) >= TopQuality - 0.001f)
                    return p;
            return 0;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiDayVenuePointsSystem), perfT0);
        }

        private void OnUpdateBody()
        {
        }
    }
}
