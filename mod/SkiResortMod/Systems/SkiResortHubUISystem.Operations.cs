// SkiResortHubUISystem, the grooming sheds and pump houses.
// Binding `operations` (bindings.ts OperationsState): the season rule and its notice, the prices, and per ski area what its sheds and pump
// houses do now and the snowmaking order. The buildings are rows of `buildings` (.Buildings.cs); why a trail is not groomed or its guns
// stand still is in `runLive`. SkiOperationsSystem decides everything; rules and writer: OperationsRowRules (BindingBatch tests it).
// Rebuilt every OpsRefreshFrames while observed, at once after a click, and pushed only when it changed.
// Triggers: operationsUnits (buy or sell a groomer or a pump), snowOrderMove, addAreaGuns, operationsNoticeClose.

using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private const int OpsRefreshFrames = 30;

        private SkiOperationsSystem m_Operations;
        private SkiAvalancheCannonSystem m_Cannons;
        private RawValueBinding m_OpsBinding;
        private OperationsRowRules.State m_OpsState = new OperationsRowRules.State(), m_OpsScratch = new OperationsRowRules.State();
        private readonly List<Entity> m_OpsSigns = new List<Entity>(4), m_OpsOrder = new List<Entity>(16);
        private readonly List<Entity> m_OpsRuns = new List<Entity>(32), m_OpsStations = new List<Entity>(16), m_OpsCosting = new List<Entity>(16);
        private readonly List<Entity> m_OpsGunless = new List<Entity>(16);
        private readonly List<SkiOperationsSystem.UnitAnswer> m_OpsUnits = new List<SkiOperationsSystem.UnitAnswer>(4);
        private int m_OpsTicks;
        private Entity m_OpsShown;   // the ski area the last push was for
        private SkiSeasonSystem m_Seasons;
        private bool m_OpsWasActive;

        private void OnOperationsUnits(Entity building, bool buy) =>
            Trigger("operationsUnits", new Request { Kind = RequestKind.OperationsUnits, Entity = building, Bool = buy });

        private void OnSnowOrderMove(Entity trail, bool up) => Trigger("snowOrderMove", new Request { Kind = RequestKind.SnowOrderMove, Entity = trail, Bool = up });

        private void OnAddAreaGuns(Entity sign) => Trigger("addAreaGuns", new Request { Kind = RequestKind.AddAreaGuns, Entity = sign });

        private void OnOperationsNoticeClose() => Trigger("operationsNoticeClose", new Request { Kind = RequestKind.OperationsNoticeClose });

        private void ApplyOperations(Request r)
        {
            string source = "hub" + SourceSuffix(r.Source);
            switch (r.Kind)
            {
                case RequestKind.OperationsUnits:
                    LastTriggerText = $"operationsUnits {SkiLog.Ent(r.Entity)} {(r.Bool ? "buy" : "sell")}: " +
                                      (m_Operations.ChangeUnits(r.Entity, r.Bool, source) ? "done" : "refused");
                    m_BuildingFrames = SkiDayRefreshFrames;   // the row's count at once
                    break;
                case RequestKind.SnowOrderMove:
                    LastTriggerText = $"snowOrderMove {SkiLog.Ent(r.Entity)} {(r.Bool ? "up" : "down")}: " +
                                      (m_Operations.MoveSnow(r.Entity, r.Bool, source) ? "done" : "refused");
                    break;
                case RequestKind.AddAreaGuns:
                {
                    bool any = m_Operations.TryGunless(r.Entity, m_OpsGunless, out SkiOperationsSystem.GunlessAnswer offer);
                    if (any)
                        Trails?.RequestSnowGuns(m_OpsGunless, source);
                    LastTriggerText = $"addAreaGuns {SkiLog.Ent(r.Entity)}: " + (any ? $"{m_OpsGunless.Count} trail(s), {offer.Cost}" : "refused");
                    break;
                }
                case RequestKind.OperationsNoticeClose:
                    m_Operations.CloseGraceNotice(source);
                    SkiNewsSystem.Current?.NoteBuildingsNeeded(HiddenHintRules.NextOpening(NowMonthKey, SeasonWindowRules.FreeUntilMonth(m_Seasons.SavedOf(m_SelectedResort))));
                    LastTriggerText = "operationsNoticeClose";
                    break;
            }
            m_OpsTicks = 0;
        }

        private void PushOperations()
        {
            if (!m_OpsBinding.active)
            {
                m_OpsWasActive = false;
                return;
            }
            if (m_OpsWasActive && --m_OpsTicks > 0 && m_OpsShown == m_SelectedResort)
                return;
            m_OpsTicks = OpsRefreshFrames;
            FillOperations(m_OpsScratch);
            if (m_OpsWasActive && m_OpsScratch.SameAs(m_OpsState))
                return;
            m_OpsWasActive = true;
            OperationsRowRules.State last = m_OpsState;
            m_OpsState = m_OpsScratch;
            m_OpsScratch = last;
            m_OpsBinding.Update();
        }

        private void FillOperations(OperationsRowRules.State s)
        {
            long money = MergeSystem.CityMoney();
            Entity shown = m_SelectedResort;      // the season's rules of the ski area the hub shows
            s.Needed = m_Operations.InForceFor(shown);
            s.Notice = m_Operations.GraceNotice(shown);
            s.Open = m_Seasons.IsOpen(shown);
            s.StartMonth = SeasonWindowRules.FreeUntilMonth(m_Seasons.SavedOf(shown));
            s.GunSeason = m_Seasons.GunsMayRun(shown);
            m_OpsShown = shown;
            s.CanBuyGroomer = money >= OperationsPrices.Buy(true);
            s.CanBuyPump = money >= OperationsPrices.Buy(false);
            s.Areas.Clear();
            m_Attractiveness.CopySigns(m_OpsSigns);
            m_OpsSigns.Add(Entity.Null);          // the trails and buildings of no ski area
            foreach (Entity sign in m_OpsSigns)
            {
                if (!m_Operations.TryArea(sign, out SkiOperationsSystem.AreaAnswer a))
                    continue;
                m_Operations.SnowOrder(sign, m_OpsOrder);
                EntityRef[] order = RefsOf(m_OpsOrder);
                m_OpsCosting.Clear();
                double demand = 1.0;
                if (sign != Entity.Null)
                {
                    m_Attractiveness.CopySiteMembers(sign, m_OpsRuns, m_OpsStations);
                    demand = m_Operations.GroomDemandOf(sign, m_OpsRuns, m_OpsCosting);
                }
                bool gunless = m_Operations.TryGunless(sign, m_OpsGunless, out SkiOperationsSystem.GunlessAnswer guns);
                SkiOperationsSystem.PumpFeed feed = default;
                if (gunless)
                    m_Operations.TryPumpFeed(sign, out feed);
                bool air = !float.IsNaN(a.PumpAirC) && m_Operations.InForceFor(sign) && order.Length > 0;
                s.Areas.Add(new OperationsRowRules.Area
                {
                    Sign = LiftCensusSystem.Ref(sign), Sheds = a.Sheds, ShedsOff = a.ShedsOff, Groomers = a.Groomers, PumpHouses = a.PumpHouses,
                    PumpHousesOff = a.PumpHousesOff, Pumps = a.Pumps, GroomCanHa = a.Groomers * GroomCapacityRules.NightHa,
                    GroomHa = OperationsRowRules.Tenth(a.TonightHa), Trails = a.TonightTrails, Missed = a.TonightMissed,
                    PumpCanHa = OperationsRowRules.Tenth(a.PumpCapacityHa), PumpWantHa = OperationsRowRules.Tenth(a.PumpWantHa),
                    PumpHa = OperationsRowRules.Tenth(a.PumpFedHa),
                    PumpEachHa = air ? OperationsRowRules.Tenth(SnowCapacityRules.CapacityM2(1, a.PumpAirC) / 10000f) : 0f,
                    AirC = air ? OperationsRowRules.Tenth(a.PumpAirC) : 0f, Order = order,
                    GuestLossPct = GroomDemandRules.LossPct(demand), Costing = RefsOf(m_OpsCosting),
                    GunsCost = gunless ? guns.Cost : -1, CanBuyGuns = gunless && money >= guns.Cost, Gunless = RefsOf(m_OpsGunless),
                    GunlessClosed = guns.Closed, GunsSome = guns.SomeHave, GunsHa = OperationsRowRules.Tenth(feed.GunsHa + guns.AreaM2 / 10000f),
                    FeedHa = OperationsRowRules.Tenth(feed.CanHa), FeedC = OperationsRowRules.Tenth(feed.AirC), FeedOff = feed.Off,
                });
            }
        }

        private static EntityRef[] RefsOf(List<Entity> list)
        {
            var refs = new EntityRef[list.Count];
            for (int i = 0; i < refs.Length; i++)
                refs[i] = LiftCensusSystem.Ref(list[i]);
            return refs;
        }

        private void WriteOperations(IJsonWriter writer) => OperationsRowRules.Write(writer, m_OpsState, s_WriteEntityRef);

        /// <summary>The placed sheds and pump houses as rows of `buildings`. They stand near a Welcome Sign and hold no link of their own.</summary>
        private void AddOperationsRows(List<BuildingRowRules.Row> rows)
        {
            m_Operations.Units(m_OpsUnits);
            foreach (SkiOperationsSystem.UnitAnswer u in m_OpsUnits)
            {
                string raw = m_NameSystem.TryGetCustomName(u.Building, out string custom) ? custom : null;
                string item = u.Shed ? "groomingShed" : "pumpHouse";
                int upkeep = 0;
                foreach (OperationsDef def in SkiCatalog.Operations)
                    if (def.BuildItemId == item)
                        upkeep = def.Upkeep;
                rows.Add(new BuildingRowRules.Row
                {
                    Sign = LiftCensusSystem.Ref(u.Gate),
                    Building = LiftCensusSystem.Ref(u.Building),
                    Kind = u.Shed ? BuildingKind.GroomingShed : BuildingKind.PumpHouse,
                    Item = item,
                    RawName = raw,
                    Name = LodgeNumberRule.DisplayName(raw),
                    State = BuildingRowRules.OwnState(true, u.On, u.Destroyed, u.Resting),
                    Tier = -1,
                    Merge = -1,
                    Monthly = u.Destroyed ? 0 : (int)System.Math.Round(upkeep * (u.On ? 1f : OperationsPrices.OffShare) + OperationsPrices.UnitUpkeep(u.Shed, u.Count, u.On)),
                    Jobs = -1,
                    Staff = -1,
                    Units = u.Count,
                    Rank = RankOf(u.Gate),
                });
            }
        }

        /// <summary>The avalanche cannons as rows of `buildings`.</summary>
        private void AddCannonRows(List<BuildingRowRules.Row> rows)
        {
            m_Cannons.Read();
            foreach (SkiAvalancheCannonSystem.Cannon c in m_Cannons.Cannons)
            {
                string raw = m_NameSystem.TryGetCustomName(c.Building, out string custom) ? custom : null;
                bool known = SkiHazardSystem.CannonUse(c.Building, c.At, c.Turn, out CannonWork work);
                rows.Add(new BuildingRowRules.Row
                {
                    Sign = LiftCensusSystem.Ref(c.Gate),
                    Building = LiftCensusSystem.Ref(c.Building),
                    Kind = BuildingKind.Cannon,
                    Item = SkiCatalog.Cannon.BuildItemId,
                    RawName = raw,
                    Name = LodgeNumberRule.DisplayName(raw),
                    State = BuildingRowRules.OwnState(true, c.On, c.Destroyed, false),
                    Tier = -1,
                    Merge = -1,
                    Jobs = -1,
                    Staff = -1,
                    Units = known ? work.Own : -1,
                    Idle = known ? work.Idle : CannonIdle.None,
                    Rank = RankOf(c.Gate),
                });
            }
        }
    }
}
