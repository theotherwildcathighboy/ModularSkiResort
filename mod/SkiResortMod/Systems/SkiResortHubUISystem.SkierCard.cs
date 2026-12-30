// The skier card beside the game's selected-info panel for a citizen on a ski day, the Ski Bus card's box: what the person does now, its
// rides, its ticket and its favorite trail. The game's panel keeps the citizen selected when its body changes or goes, and
// SkiRiderSystem.CardFacts finds the citizen in whatever table holds it, so the card follows the person all day (SkierCardRules).
// Always observed: a compare per frame, one read every SkierCardFrames while a citizen is selected. Trail and lift names come
// from the stats rows, as they are while the hub is closed: only a name they do not hold asks for new rows (Demand).
// Triggers openTrail (trail) and openLift (base station, top station): the name buttons, through the world pick's path.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Citizens;
using Game.Common;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private const int SkierCardFrames = 15;
        /// <summary>A trail or lift name the stats rows do not hold (none were built yet, a new trail): the card waits SkierNameFrames for it,
        /// then goes up without it. The rows are asked for SkierNameAskFrames at most, once per name and person.</summary>
        private const int SkierNameFrames = 60, SkierNameAskFrames = 600;

        /// <summary>bindings.ts SkierCardState. Level -1, Rides -1 and Ticket 0: not known.</summary>
        public struct HubSkierCardState : IJsonWritable, IEquatable<HubSkierCardState>
        {
            public bool Shown;
            public int Level, Flags;   // SkiCarrierSystem.LevelOfCitizen
            public int Doing, PlaceKind;   // SkierDoing, SkierPlace
            public Entity Place, PlaceTop;
            public string PlaceName;
            public int Rides, VerticalM;
            public bool Whole;
            public int Ticket;   // SkierTicket
            public bool Lesson;
            public Entity Favorite;
            public string FavoriteName;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.SkierCardState");
                writer.PropertyName("shown");
                writer.Write(Shown);
                writer.PropertyName("level");
                writer.Write(Level);
                writer.PropertyName("flags");
                writer.Write(Flags);
                writer.PropertyName("doing");
                writer.Write(Doing);
                writer.PropertyName("placeKind");
                writer.Write(PlaceKind);
                writer.PropertyName("place");
                UnityWriters.Write(writer, Place);
                writer.PropertyName("placeTop");
                UnityWriters.Write(writer, PlaceTop);
                writer.PropertyName("placeName");
                writer.Write(PlaceName ?? "");
                writer.PropertyName("rides");
                writer.Write(Rides);
                writer.PropertyName("verticalM");
                writer.Write(VerticalM);
                writer.PropertyName("whole");
                writer.Write(Whole);
                writer.PropertyName("ticket");
                writer.Write(Ticket);
                writer.PropertyName("lesson");
                writer.Write(Lesson);
                writer.PropertyName("favorite");
                UnityWriters.Write(writer, Favorite);
                writer.PropertyName("favoriteName");
                writer.Write(FavoriteName ?? "");
                writer.TypeEnd();
            }

            public bool Equals(HubSkierCardState o) =>
                Shown == o.Shown && Level == o.Level && Flags == o.Flags && Doing == o.Doing && PlaceKind == o.PlaceKind && Place == o.Place &&
                PlaceTop == o.PlaceTop && (PlaceName ?? "") == (o.PlaceName ?? "") && Rides == o.Rides && VerticalM == o.VerticalM &&
                Whole == o.Whole && Ticket == o.Ticket && Lesson == o.Lesson && Favorite == o.Favorite &&
                (FavoriteName ?? "") == (o.FavoriteName ?? "");
            public override bool Equals(object obj) => obj is HubSkierCardState o && Equals(o);
            public override int GetHashCode() => Doing ^ Place.GetHashCode() ^ (Rides << 8);
        }

        private ValueBinding<HubSkierCardState> m_SkierCard;
        private Entity m_SkierCardCitizen;   // the selected citizen, Null for any other selection
        private Entity m_SkierCardSelected;
        private int m_SkierCardTicks, m_SkierCardMissed;
        private int m_SkierNameSince;        // UnityEngine.Time.frameCount when the rows were first asked for a name, 0 = not asked
        private bool m_SkierNameWanted;      // the stats rows do not hold a name of the card
        private readonly HashSet<Entity> m_SkierNameless = new HashSet<Entity>();   // asked for in vain while this person is selected

        /// <summary>The skier card misses a trail or lift name (PushPanelData's Demand).</summary>
        private bool SkierCardNeedsStats => m_SkierNameWanted;

        private void ResetSkierCard()
        {
            m_SkierCardSelected = m_SkierCardCitizen = Entity.Null;
            m_SkierCardTicks = m_SkierCardMissed = m_SkierNameSince = 0;
            m_SkierNameWanted = false;
            m_SkierNameless.Clear();
        }

        private void PushSkierCard()
        {
            Entity selected = m_SkierCard.active ? m_SelectedInfo.selectedEntity : Entity.Null;
            if (selected != m_SkierCardSelected)
            {
                ResetSkierCard();
                m_SkierCardSelected = selected;
                if (selected != Entity.Null && EntityManager.HasComponent<Citizen>(selected))
                    m_SkierCardCitizen = selected;
                m_SkierCard.Update(default);   // never one person's card beside another's panel
            }
            if (m_SkierCardCitizen == Entity.Null)
                return;
            if (!EntityManager.Exists(m_SkierCardCitizen) || EntityManager.HasComponent<Deleted>(m_SkierCardCitizen))
            {
                m_SkierNameWanted = false;
                m_SkierCard.Update(default);
                return;
            }
            if (--m_SkierCardTicks > 0)
                return;
            m_SkierCardTicks = SkierCardFrames;
            m_SkierNameWanted = false;
            SkiRiderSystem riders = RiderSystem;
            if (riders == null)
                return;
            if (m_CarrierSystem == null)
                m_CarrierSystem = World.GetExistingSystemManaged<SkiCarrierSystem>();
            bool over = true;
            SkierDoing doing = SkierDoing.None;
            if (riders.CardFacts(m_SkierCardCitizen, m_CarrierSystem, out SkierFacts facts, out Entity place, out Entity lodge))
            {
                facts.ByBus = facts.Claimed && EntityManager.TryGetComponent(lodge, out PrefabRef its) && m_PrefabCatalog.DepotPrefabSet.Contains(its.m_Prefab);
                if (facts.ByBus)
                    place = lodge;   // the stop
                doing = SkierCardRules.Of(facts, out over);
            }
            if (doing == SkierDoing.None)
            {
                if (SkierCardRules.Holds(doing, over, m_SkierCardMissed))
                {
                    m_SkierCardMissed++;   // between two tables: the last content stays
                    return;
                }
                m_SkierNameSince = 0;
                m_SkierCard.Update(default);
                return;
            }
            m_SkierCardMissed = 0;
            var card = new HubSkierCardState { Shown = true, Doing = (int)doing, Rides = -1 };
            SkierPlace kind = SkierCardRules.PlaceOf(doing);
            if (!SkierPlaceNames(ref card, kind, kind == SkierPlace.Lodge ? lodge : place) && AskSkierName(place))
                return;   // the rows are on their way: the last content stays
            card.Level = m_CarrierSystem != null ? m_CarrierSystem.LevelOfCitizen(m_SkierCardCitizen, out card.Flags) : -1;
            if (riders.TryCardDay(m_SkierCardCitizen, out SkierDayBook<Entity>.Entry day))
            {
                card.Rides = day.Rides;
                card.VerticalM = (int)math.round(day.VerticalM);
                card.Whole = day.Whole;
                if (day.HasFavorite && EntityManager.Exists(day.Favorite))
                {
                    if (TryRunName(day.Favorite, out card.FavoriteName))
                        card.Favorite = day.Favorite;
                    else
                        AskSkierName(day.Favorite);   // the card goes up without that row
                }
            }
            if (!m_SkierNameWanted)
                m_SkierNameSince = 0;
            if (m_TicketSystem == null)
                m_TicketSystem = World.GetExistingSystemManaged<SkiLiftTicketSystem>();
            if (m_TicketSystem != null && SkierCardRules.ShowsTicket(doing))
                card.Ticket = (int)m_TicketSystem.TicketOf(m_SkierCardCitizen, m_SkiDays.SignOfLodge(lodge), out card.Lesson);
            m_SkierCard.Update(card);
        }

        /// <summary>The stats rows do not hold this trail or lift: asks for new ones until the next refresh. True: the card waits for
        /// them and tries again next frame.</summary>
        private bool AskSkierName(Entity e)
        {
            if (m_SkierNameless.Contains(e))
                return false;
            int now = UnityEngine.Time.frameCount;
            if (m_SkierNameSince == 0)
                m_SkierNameSince = now;
            int waited = now - m_SkierNameSince;
            if (waited >= SkierNameAskFrames)
            {
                m_SkierNameSince = 0;
                m_SkierNameless.Add(e);
                return false;
            }
            m_SkierNameWanted = true;
            if (waited >= SkierNameFrames)
                return false;
            m_SkierCardTicks = 1;
            return true;
        }

        /// <summary>The place of the card and its name. False: a trail or a lift the stats rows do not hold (yet).</summary>
        private bool SkierPlaceNames(ref HubSkierCardState card, SkierPlace kind, Entity place)
        {
            if (kind == SkierPlace.None || place == Entity.Null || !EntityManager.Exists(place))
                return true;
            string name = null;
            if (kind == SkierPlace.Lodge || kind == SkierPlace.Stop)
                name = m_NameSystem.GetRenderedLabelName(place);
            else if (kind == SkierPlace.Trail)
            {
                if (!TryRunName(place, out name))
                    return false;
            }
            else
            {
                if (!TryLiftOfBase(place, out LiftStats lift))
                    return false;
                name = lift.Name;
                card.PlaceTop = lift.Top;
            }
            if (string.IsNullOrEmpty(name))
                return true;
            card.PlaceKind = (int)kind;
            card.Place = place;
            card.PlaceName = name;
            return true;
        }

        private bool TryRunName(Entity run, out string name)
        {
            if (m_NameSystem.TryGetCustomName(run, out name) && !string.IsNullOrEmpty(name))
                return true;   // the catalog's own rule: the player's name first, also when the rows are old
            int n = m_Stats.RunCount;
            for (int i = 0; i < n; i++)
            {
                RunStats r = m_Stats.GetRun(i);
                if (r.Entity != run)
                    continue;
                name = r.Name ?? "";
                return true;
            }
            name = "";
            return false;
        }

        private bool TryLiftOfBase(Entity baseStation, out LiftStats lift)
        {
            int n = m_Stats.LiftCount;
            for (int i = 0; i < n; i++)
            {
                lift = m_Stats.GetLift(i);
                if (lift.HasBase && lift.Entity == baseStation)
                    return true;
            }
            lift = default;
            return false;
        }

        private void OnOpenTrail(Entity trail) =>
            Trigger("openTrail", new Request { Kind = RequestKind.OpenTrail, Entity = trail });

        private void OnOpenLift(Entity baseStation, Entity top) =>
            Trigger("openLift", new Request { Kind = RequestKind.OpenLift, Entity = baseStation, Entity2 = top });

        /// <summary>A name button of the skier card: the hub on that trail or lift. The camera stays with the skier.</summary>
        private void ApplyOpenPlace(Request r)
        {
            if (r.Kind == RequestKind.OpenTrail)
            {
                QueueWorldPick(r.Entity, Entity.Null, "a trail name" + SourceSuffix(r.Source));   // ApplyWorldPick, this frame
                return;
            }
            if (!TryLiftOfBase(r.Entity, out LiftStats lift))
            {
                LastTriggerText = $"openLift {SkiLog.Ent(r.Entity)}: refused, no such lift";
                Mod.Log.Info($"Hub [pick] refused: {SkiLog.Ent(r.Entity)} is no lift's base station{SourceSuffix(r.Source)}");
                return;
            }
            PickInHub(new HubWorldPick { Kind = WorldPickLift, Entity = lift.Entity, Top = lift.Top }, lift.Sign,
                      $"skier card's lift {SkiLog.Ent(lift.Entity)} \"{lift.Name}\"" + SourceSuffix(r.Source));
        }
    }
}
