// SkiResortHubUISystem, the building card (`buildingCard`, bindings.ts BuildingCardState): the one card beside the game's own panel for a
// building of a ski area. It follows the game's selection: a compare per frame until such a building is selected, then one read every
// CardFrames. ResortCardRules picks the lines, the hub the words. Kinds:
//   - a building of the mod, one used as a lodge (SkiMergedLodge), a hotel that belongs by its walk (SkiHotelSystem): always;
//   - a building that can be used as a lodge near the trails: while the hub is open or the outlines are on, else only a signature building or a
//     landmark (ResortCardRules.OfferUnasked). Its button is makeLodge, the one of a used building stopLodge;
//   - a building that cannot: only while the outlines are on, with the reason.
// `hotels` (bindings.ts HotelRow): every hotel of every ski area, for the Buildings view.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Buildings;
using Game.Common;
using Game.Companies;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private const int CardFrames = 30;

        private readonly ArrayPush m_HotelsPush = new ArrayPush("hotels");
        private RawValueBinding m_CardBinding, m_HotelsBinding;
        private SkiHotelSystem m_Hotels;
        private EntityQuery m_ServiceBudgetQuery;
        private ResortCard m_Card = ResortCard.Hidden;
        private bool m_CardWasActive, m_CardIsHotel;
        private OwnBuilding m_CardOwn;
        private Entity m_CardSelected, m_CardBuilding;
        private int m_CardTicks, m_CardAsked;

        /// <summary>What a building of the mod is: its catalog row's numbers. Kind Merged = none of ours.</summary>
        private struct OwnBuilding
        {
            public BuildingKind Kind;
            public string Item;
            public int Upkeep, Tier;
            public LodgeRoadRule Road;
            public bool Hq;
        }

        private struct HotelRow
        {
            public SkiHotel Hotel;
            public string Name;
        }

        private readonly List<Entity> m_CardTop = new List<Entity>(16), m_CardTopSigns = new List<Entity>(16);
        private readonly List<HotelRow> m_HotelRows = new List<HotelRow>(16);
        private int m_HotelRowsRevision = int.MinValue, m_HotelPushRevision;

        private void InitCard()
        {
            m_Hotels = World.GetOrCreateSystemManaged<SkiHotelSystem>();
            m_ServiceBudgetQuery = GetEntityQuery(ComponentType.ReadOnly<ServiceBudgetData>());
        }

        private void ResetCard()
        {
            m_Card = ResortCard.Hidden;
            m_CardWasActive = false;   // sent again
            m_CardSelected = m_CardBuilding = Entity.Null;
            m_CardIsHotel = false;
            m_CardOwn = default;
            m_CardTicks = 0;
            m_HotelRows.Clear();
            m_HotelRowsRevision = int.MinValue;
            m_HotelPushRevision++;
            m_HotelsPush.Reset();
        }

        private void WriteCard(IJsonWriter writer) => ResortCardRules.Write(writer, m_Card, s_WriteEntityRef);

        /// <summary>The card names its ski area from the stats rows.</summary>
        private bool CardNeedsStats => m_CardBuilding != Entity.Null && m_Card.Kind != CardKind.None;

        private void PushCard()
        {
            bool active = m_CardBinding.active;
            Entity selected = active ? m_SelectedInfo.selectedEntity : Entity.Null;
            if (selected != m_CardSelected)
            {
                m_CardSelected = selected;
                m_CardBuilding = CardBuildingOf(selected);
                bool own = m_CardBuilding != Entity.Null && TryOwn(PrefabNameOf(m_CardBuilding), out m_CardOwn);
                if (!own)
                    m_CardOwn = default;
                m_CardIsHotel = !own && m_CardBuilding != Entity.Null && HasHotelCompany(m_CardBuilding);
                m_CardTicks = 0;
            }
            if (m_CardIsHotel)
                m_Hotels.Watch();
            ResortCard next = m_Card;
            if (m_CardBuilding == Entity.Null || !EntityManager.Exists(m_CardBuilding) || EntityManager.HasComponent<Deleted>(m_CardBuilding))
                next = ResortCard.Hidden;
            else if (--m_CardTicks <= 0 || m_CardAsked != CardAsked)
            {
                m_CardTicks = CardFrames;
                m_CardAsked = CardAsked;
                m_CardIsHotel = m_CardOwn.Item == null && HasHotelCompany(m_CardBuilding);   // a company moves in or out while it is selected
                next = CardNow(m_CardBuilding);
            }
            bool changed = !next.SameAs(m_Card);
            m_Card = next;
            if (active && (changed || !m_CardWasActive))
                m_CardBinding.Update();
            m_CardWasActive = active;
        }

        /// <summary>What decides whether an offer shows: the hub is open, the outlines are on, the hotels are known. A change refreshes the card at once.</summary>
        private int CardAsked => (IsOpen ? 1 : 0) | (MergeOverlay.Armed ? 2 : 0) | (m_Hotels.Known ? 4 : 0);

        /// <summary>A selected building that is ours, used as a lodge, or in a city with a ski area. Null for anything else.</summary>
        private Entity CardBuildingOf(Entity selected)
        {
            if (selected == Entity.Null || !EntityManager.Exists(selected) || !EntityManager.HasComponent<Building>(selected))
                return Entity.Null;
            return ResortPresence.Signs > 0 || EntityManager.HasComponent<SkiMergedLodge>(selected) || TryOwn(PrefabNameOf(selected), out _) ? selected : Entity.Null;
        }

        private bool HasHotelCompany(Entity building)
        {
            if (!EntityManager.TryGetBuffer(building, isReadOnly: true, out DynamicBuffer<Renter> renters))
                return false;
            for (int i = 0; i < renters.Length; i++)
                if (EntityManager.HasComponent<LodgingProvider>(renters[i].m_Renter))
                    return true;
            return false;
        }

        private ResortCard CardNow(Entity b)
        {
            var card = new ResortCard { Building = LiftCensusSystem.Ref(b) };
            if (m_CardOwn.Item != null)
            {
                OwnCard(card, b);
                return card;
            }
            SkiHotel h = default;
            bool hotel = m_CardIsHotel && m_Hotels.TryGet(b, out h) && h.Sign != Entity.Null;
            if (EntityManager.TryGetComponent(b, out SkiMergedLodge tag))
                UsedCard(card, b, tag, hotel, h);
            else if (!m_CardIsHotel || !m_Hotels.Pending)   // else the offer would show until the hotel's own card replaces it
                CityCard(card, b, hotel, h);
            return card.Kind == CardKind.None ? ResortCard.Hidden : card;
        }

        private static bool TryOwn(string prefab, out OwnBuilding own)
        {
            own = default;
            foreach (LodgeDef d in SkiCatalog.Lodges)
                if (d.Prefab == prefab)
                    own = new OwnBuilding { Kind = BuildingKind.Lodge, Item = d.BuildItemId, Upkeep = d.Upkeep, Tier = d.Index, Road = d.RoadRule };
            foreach (SchoolDef d in SkiCatalog.Schools)
                if (d.Prefab == prefab)
                    own = new OwnBuilding { Kind = BuildingKind.School, Item = d.BuildItemId, Upkeep = d.Upkeep };
            foreach (PatrolDef d in SkiCatalog.Patrols)
                if (d.Prefab == prefab)
                    own = new OwnBuilding { Kind = BuildingKind.Patrol, Item = d.BuildItemId, Upkeep = d.Upkeep, Hq = prefab == SkiCatalog.Names.PatrolHQ };
            foreach (DepotDef d in SkiCatalog.Depots)
                if (d.Prefab == prefab)
                    own = new OwnBuilding { Kind = BuildingKind.Depot, Item = d.BuildItemId, Upkeep = d.Upkeep };
            foreach (OperationsDef d in SkiCatalog.Operations)
                if (d.Prefab == prefab)
                    own = new OwnBuilding { Kind = d.BuildItemId == "groomingShed" ? BuildingKind.GroomingShed : BuildingKind.PumpHouse, Item = d.BuildItemId, Upkeep = d.Upkeep };
            if (SkiCatalog.Cannon.Prefab == prefab)
                own = new OwnBuilding { Kind = BuildingKind.Cannon, Item = SkiCatalog.Cannon.BuildItemId };
            return own.Item != null;
        }

        /// <summary>A building of the mod. A closed, switched-off or destroyed one says so and names no work.</summary>
        private void OwnCard(ResortCard card, Entity b)
        {
            OwnBuilding own = m_CardOwn;
            card.Kind = CardKind.Own;
            card.Item = own.Item;
            bool hasData = EntityManager.TryGetComponent(b, out Building data);
            bool on = hasData && !BuildingUtils.CheckOption(data, BuildingOption.Inactive), destroyed = EntityManager.HasComponent<Destroyed>(b);
            BuildingState state = BuildingRowRules.OwnState(hasData, on, destroyed, hasData && !on && !destroyed && m_OffSeason.IsClosedByResort(b));
            Entity sign = Entity.Null;
            int units = 0;
            SkiAvalancheCannonSystem.Cannon cannon = default;
            bool operations = own.Kind == BuildingKind.GroomingShed || own.Kind == BuildingKind.PumpHouse;
            if (operations)
            {
                m_Operations.Units(m_OpsUnits);
                foreach (SkiOperationsSystem.UnitAnswer u in m_OpsUnits)
                    if (u.Building == b)
                    {
                        sign = u.Gate;
                        units = u.Count;
                    }
            }
            else if (own.Kind == BuildingKind.Cannon)
            {
                m_Cannons.Read();
                foreach (SkiAvalancheCannonSystem.Cannon c in m_Cannons.Cannons)
                    if (c.Building == b)
                        cannon = c;
                sign = cannon.Gate;
            }
            else
            {
                m_Attractiveness.CopyTopLevelLinks(m_CardTop, m_CardTopSigns);
                int at = m_CardTop.IndexOf(b);
                sign = at >= 0 ? m_CardTopSigns[at] : Entity.Null;
            }
            card.Area = AreaNameOf(sign);
            if (own.Kind != BuildingKind.Lodge)
                card.Add(CardSlot.Does, CardFact.Purpose);
            SkiBusCardRules.Row bus = default;
            bool busRow = own.Kind == BuildingKind.Depot && TryBusRow(b, sign, state, out bus);   // the row of a closed stop says why, in place of its state
            if (state != BuildingState.Open && !busRow)
                card.Add(CardSlot.Now, CardFact.OwnState, (int)state);
            switch (own.Kind)
            {
                case BuildingKind.Lodge:
                    LodgeLines(card, b, own, data, state == BuildingState.Open);
                    break;
                case BuildingKind.School when state == BuildingState.Open && m_Stats.TryGetResort(sign, out _, out int i) && i < m_Stats.ResortLiveCount:
                    int lessons = m_Stats.GetResortLive(i).LessonsThisMonth;
                    if (lessons >= 0)
                        card.Add(CardSlot.Now, CardFact.Lessons, lessons);
                    break;
                case BuildingKind.Patrol when state == BuildingState.Open && SkiHazardSystem.PatrolUse(b, sign, out double used, out int openSteep):
                    ResortCardRules.AddCapacity(card, used, own.Hq ? PatrolCoverageRules.HqHa : PatrolCoverageRules.HutHa, openSteep, openSteep > 0, CardFact.NeedsPatrol);
                    break;
                case BuildingKind.GroomingShed:
                case BuildingKind.PumpHouse:
                    if (state == BuildingState.Open && m_Operations.InForceFor(sign) && m_Operations.TryArea(sign, out SkiOperationsSystem.AreaAnswer a))
                    {
                        if (own.Kind == BuildingKind.GroomingShed)
                            ResortCardRules.AddCapacity(card, a.TonightHa, a.Groomers * GroomCapacityRules.NightHa, a.TonightMissed, a.TonightMissed > 0, CardFact.NeedsGroomer);
                        else if (a.PumpWantHa > 0f)
                            ResortCardRules.AddCapacity(card, a.PumpFedHa, a.PumpWantHa, 0, a.PumpWantHa > a.PumpCapacityHa + 0.05f, CardFact.NeedsPump);
                    }
                    break;
            }
            if (own.Kind == BuildingKind.Cannon && cannon.Building == b && state != BuildingState.Destroyed)
                ResortCardRules.AddCannon(card, state == BuildingState.Open, SkiHazardSystem.CannonUse(b, cannon.At, cannon.Turn, out CannonWork work) ? work.Own : -1, work.Idle,
                                          m_Cannons.ShotsOf(cannon), AvalancheCannonRules.GasPerTrail, (int)AvalancheCannonRules.ReachM);
            else if (own.Kind != BuildingKind.Cannon && state != BuildingState.Destroyed)
                card.Add(CardSlot.Costs, CardFact.Upkeep, busRow ? bus.StopMonthly : (int)Math.Round(AtServiceBudget(b, own.Upkeep) * (on ? 1f : OperationsPrices.OffShare) +
                                                                       (operations ? OperationsPrices.UnitUpkeep(own.Kind == BuildingKind.GroomingShed, units, on) : 0f)));
            if (busRow)
                card.Bus = new[] { bus };
            StarLine(card, sign, busRow ? StarPart.BusStop : own.Kind == BuildingKind.Lodge ? StarPart.Lodge : own.Kind == BuildingKind.School ? StarPart.School : own.Kind == BuildingKind.Patrol ? StarPart.Patrol : StarPart.None);
        }

        private void StarLine(ResortCard card, Entity sign, StarPart part)
        {
            m_StarSystem ??= World.GetOrCreateSystemManaged<ResortStarSystem>();
            if (part == StarPart.None || sign == Entity.Null || !m_StarSystem.View(sign, m_StarNeeds, out int stars, out _, out StarFacts facts))
                return;
            StarNeed n = ResortStarRules.UseOf(part, m_StarNeeds, facts);
            ResortCardRules.AddStarNeed(card, stars + 1, (int)n.Kind, n.Now, n.Goal);
        }

        /// <summary>The upkeep at the city's service budget, as the game's own panel counts it (UpkeepSection.cs CalculateServiceUpkeepDatas, 1.7.0f1). Its
        /// total has the wages too, so the card's line says "without wages".</summary>
        private int AtServiceBudget(Entity b, int upkeep) =>
            !m_ServiceBudgetQuery.IsEmptyIgnoreFilter && EntityManager.TryGetComponent(b, out PrefabRef prefab)
                ? CityServiceUpkeepSystem.CalculateUpkeep(upkeep, prefab.m_Prefab, m_ServiceBudgetQuery.GetSingletonEntity(), EntityManager) : upkeep;

        private void LodgeLines(ResortCard card, Entity b, in OwnBuilding own, in Building data, bool open)
        {
            bool road = LodgeSupplyRule.IsRoadLodge(own.Road, data.m_RoadEdge != Entity.Null);
            int inside = -1, seats = -1, cars = -1, carried = 0;
            var seat = new SkiDayLunchShareSystem.SeatStat { Skiers = -1, Fullest = -1 };
            if (open)
            {
                m_Lunch.FreshenWhilePaused(out _);
                if (m_Lunch.TryGetSeat(b, out seat))
                {
                    inside = seat.Inside;
                    seats = seat.Seats;
                }
                if (m_Parking.TryGetParking(b, out LodgeParking parking) && parking.Done)
                    cars = parking.CarSpaces;
                m_StaffProviderRO.Update(this);
                StaffNumbers(b, out _, out _, out carried);
            }
            ResortCardRules.AddLodge(card, own.Tier, CapacityOfTier(own.Tier), inside, seats, road, cars, carried);
            if (inside >= 0 && seats > 0)
                ResortCardRules.AddSeats(card, seat.Skiers, seat.Fullest, seat.FullestMin, seat.PerMonth);
            SkiRiderSystem riders = RiderSystem;
            if (open && !road && riders != null && riders.LunchSwitchOn && !riders.LunchLinked(b))
                ResortCardRules.AddNoLunchLink(card, (int)SkiLunchRules.LinkM);
        }

        /// <summary>A building used as a lodge. Stop and start again takes today's rule, so the card names that price and size before the click.</summary>
        private void UsedCard(ResortCard card, Entity b, in SkiMergedLodge tag, bool hotel, in SkiHotel h)
        {
            card.Kind = CardKind.UsedAsLodge;
            MergeRules.State state = MergeRules.State.Unknown;
            if (m_Attractiveness.TryGetMergedView(b, out SkiResortAttractivenessSystem.MergedView view))
            {
                state = view.State;
                card.Area = AreaNameOf(view.Sign);
            }
            int again = MergeSystem.CanUse(b, out _, out int lotTier, out _) ? lotTier : -1;
            ResortCardRules.AddUsed(card, m_CardIsHotel, tag.m_Tier, CapacityOfTier(tag.m_Tier), state, (tag.m_Flags & SkiMergedLodge.FlagTierLowered) != 0,
                                    MergeSystem.MonthlyFeeOf(b, tag.m_Tier), MergeSystem.ChargeFor(b, again), again);
            if (state == MergeRules.State.Counted)
                StarLine(card, view.Sign, StarPart.Lodge);
            if (hotel)
                ResortCardRules.AddHotel(card, h.WalkM, h.Rented, h.Rooms, h.Skiing, h.People, (int)HotelWalkRules.WalkM);
        }

        /// <summary>A city building: the offer, a hotel's own card, or why it cannot be a lodge.</summary>
        private void CityCard(ResortCard card, Entity b, bool hotel, in SkiHotel h)
        {
            bool armed = MergeOverlay.Armed;
            MergeRules.Facts facts = SkiMergeSystem.ReadFacts(EntityManager, m_PrefabCatalog, b, forTag: false);
            MergeRules.Kind kind = MergeRules.Classify(facts, out MergeRules.Refusal refusal);
            Entity sign = Entity.Null;
            bool near = EntityManager.TryGetComponent(b, out Game.Objects.Transform transform) && m_Attractiveness.WouldCountSlopeside(transform.m_Position.xz, out sign);
            bool fits = kind != MergeRules.Kind.None && near;
            bool offer = fits && (armed || (!hotel && (IsOpen ||
                         ResortCardRules.OfferUnasked(kind, EntityManager.HasComponent<AttractivenessProvider>(b), facts.LotCells))));
            if (offer)
            {
                card.Kind = CardKind.CanBeLodge;
                card.Area = AreaNameOf(sign);
                int tier = MergeRules.TierForLot(facts.LotCells), once = MergeSystem.ChargeFor(b, tier);
                bool preview = m_Attractiveness.TryPreviewLodge(sign, tier, out int now, out int then);
                ResortCardRules.AddOffer(card, m_CardIsHotel, tier, CapacityOfTier(tier), preview, now, then, once, MergeSystem.MonthlyFeeOf(b, tier),
                                         ResortCardRules.Payable(once, MergeSystem.CityMoney()));
                StarLine(card, sign, StarPart.Lodge);
                return;
            }
            if (hotel)
            {
                card.Kind = CardKind.Hotel;
                card.Area = AreaNameOf(h.Sign);
                ResortCardRules.AddHotel(card, h.WalkM, h.Rented, h.Rooms, h.Skiing, h.People, (int)HotelWalkRules.WalkM);
            }
            if (armed && ResortCardRules.TryWhy(refusal, m_Attractiveness.TryGetSlopesideBounds(out _, out _), near, out CardWhy why))
            {
                if (!hotel)
                    card.Kind = CardKind.CannotBeLodge;
                card.Add(CardSlot.Now, CardFact.CannotWhy, (int)why, (int)SkiDayRules.SlopesideMaxM);
            }
            if (hotel)
                ResortCardRules.AddHotelEnd(card, h.Rented, h.Rooms, (int)HotelWalkRules.WalkM);
        }

        private static int CapacityOfTier(int tier) => tier >= 0 && tier < SkiCatalog.Lodges.Count ? SkiCatalog.Lodges[tier].Capacity : 0;

        private string AreaNameOf(Entity sign) => sign != Entity.Null && m_Stats.TryGetResort(sign, out ResortStats row) ? row.Name : "";

        private void PushHotels()
        {
            bool active = m_HotelsBinding.active;
            if (active)
            {
                m_Hotels.Watch();
                RefreshHotelRows();
            }
            PushArray(m_HotelsPush, active, m_HotelPushRevision, m_HotelRows.Count);
        }

        private void RefreshHotelRows()
        {
            if (m_Hotels.Revision == m_HotelRowsRevision)
                return;
            m_HotelRowsRevision = m_Hotels.Revision;
            m_HotelRows.Clear();
            for (int i = 0; i < m_Hotels.Hotels.Count; i++)
            {
                SkiHotel h = m_Hotels.Hotels[i];
                if (h.Sign != Entity.Null && EntityManager.Exists(h.Building))
                    m_HotelRows.Add(new HotelRow { Hotel = h, Name = CityBuildingName(h.Building) });
            }
            m_HotelRows.Sort(s_HotelOrder);
            m_HotelPushRevision++;
        }

        private static readonly Comparison<HotelRow> s_HotelOrder = (a, b) =>
        {
            int n = string.CompareOrdinal(a.Name ?? "", b.Name ?? "");
            return n != 0 ? n : a.Hotel.Building.CompareTo(b.Hotel.Building);
        };

        /// <summary>`hotels` (bindings.ts HotelRow): every field on every row.</summary>
        private void WriteHotels(IJsonWriter writer)
        {
            writer.ArrayBegin((uint)m_HotelRows.Count);
            for (int i = 0; i < m_HotelRows.Count; i++)
            {
                HotelRow r = m_HotelRows[i];
                writer.TypeBegin("SkiResortMod.HotelRow");
                writer.PropertyName("sign");
                UnityWriters.Write(writer, r.Hotel.Sign);
                writer.PropertyName("building");
                UnityWriters.Write(writer, r.Hotel.Building);
                writer.PropertyName("name");
                writer.Write(r.Name ?? "");
                writer.PropertyName("rented");
                writer.Write(r.Hotel.Rented);
                writer.PropertyName("rooms");
                writer.Write(r.Hotel.Rooms);
                writer.PropertyName("people");
                writer.Write(r.Hotel.People);
                writer.PropertyName("skiing");
                writer.Write(r.Hotel.Skiing);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
