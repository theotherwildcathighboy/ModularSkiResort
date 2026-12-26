// SkiResortHubUISystem, the building card (`buildingCard`, bindings.ts BuildingCardState): the one card beside the game's own panel for a
// building of a ski area. It follows the game's selection: a compare per frame until such a building is selected, then one read every
// CardFrames. ResortCardRules picks the lines, the hub the words. Kinds:
//   - a building used as a lodge (SkiMergedLodge): always;
//   - a hotel that belongs to a ski area by its walk (SkiHotelSystem): always;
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
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private const int CardFrames = 30;

        private readonly ArrayPush m_HotelsPush = new ArrayPush("hotels");
        private RawValueBinding m_CardBinding, m_HotelsBinding;
        private SkiHotelSystem m_Hotels;
        private ResortCard m_Card = ResortCard.Hidden;
        private bool m_CardWasActive, m_CardIsHotel;
        private Entity m_CardSelected, m_CardBuilding;
        private int m_CardTicks, m_CardAsked;

        private struct HotelRow
        {
            public SkiHotel Hotel;
            public string Name;
        }

        private readonly List<HotelRow> m_HotelRows = new List<HotelRow>(16);
        private int m_HotelRowsRevision = int.MinValue, m_HotelPushRevision;

        private void InitCard()
        {
            m_Hotels = World.GetOrCreateSystemManaged<SkiHotelSystem>();
        }

        private void ResetCard()
        {
            m_Card = ResortCard.Hidden;
            m_CardWasActive = false;   // sent again
            m_CardSelected = m_CardBuilding = Entity.Null;
            m_CardIsHotel = false;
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
                m_CardIsHotel = m_CardBuilding != Entity.Null && HasHotelCompany(m_CardBuilding);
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
                next = CardNow(m_CardBuilding);
            }
            bool changed = !next.SameAs(m_Card);
            m_Card = next;
            if (active && (changed || !m_CardWasActive))
                m_CardBinding.Update();
            m_CardWasActive = active;
        }

        /// <summary>What decides whether an offer shows: the hub is open, the outlines are on. A change refreshes the card at once.</summary>
        private int CardAsked => (IsOpen ? 1 : 0) | (MergeOverlay.Armed ? 2 : 0);

        /// <summary>A selected building while the city has a ski area. Null for anything else.</summary>
        private Entity CardBuildingOf(Entity selected)
        {
            if (selected == Entity.Null || !EntityManager.Exists(selected) || !EntityManager.HasComponent<Building>(selected))
                return Entity.Null;
            return ResortPresence.Signs > 0 || EntityManager.HasComponent<SkiMergedLodge>(selected) ? selected : Entity.Null;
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
            SkiHotel h = default;
            bool hotel = m_CardIsHotel && m_Hotels.TryGet(b, out h) && h.Sign != Entity.Null;
            if (EntityManager.TryGetComponent(b, out SkiMergedLodge tag))
                UsedCard(card, b, tag, hotel, h);
            else
                CityCard(card, b, hotel, h);
            return card.Kind == CardKind.None ? ResortCard.Hidden : card;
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
            int again = MergeRules.TierForLot(SkiMergeSystem.ReadFacts(EntityManager, m_PrefabCatalog, b, forTag: true).LotCells);
            ResortCardRules.AddUsed(card, tag.m_Tier, CapacityOfTier(tag.m_Tier), state, (tag.m_Flags & SkiMergedLodge.FlagTierLowered) != 0,
                                    MergeSystem.MonthlyFeeOf(b, tag.m_Tier), MergeSystem.ChargeFor(b, again), again);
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
                ResortCardRules.AddOffer(card, tier, CapacityOfTier(tier), preview, now, then, once, MergeSystem.MonthlyFeeOf(b, tier), MergeSystem.CityMoney() >= once);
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
