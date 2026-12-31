// ResortCardRules: the one card beside the game's own panel for a building of a ski area: what it does, now, what it costs, what would help.
// A card is a kind, its ski area, up to one button and a list of facts. A fact is a number and up to three values; the words and units are the
// hub's (hub/BuildingCard.tsx CARD_FACT). The same writer sends every kind, so the payload has one shape (the one-shape rule, PIPELINE).
// Pure on purpose (IJsonWriter and System only): tests/BindingBatch ResortCardTests builds and writes every card.
// The numbers are read in SkiResortHubUISystem.Card.cs.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts CARD_KIND. APPEND ONLY.</summary>
    public enum CardKind : byte
    {
        None = 0,
        Hotel = 1,         // belongs to a ski area by its walk
        CanBeLodge = 2,    // a city building that can be used as a lodge
        UsedAsLodge = 3,   // one that is (SkiMergedLodge)
        CannotBeLodge = 4, // the outlines are on and the clicked building does not qualify
        Own = 5,           // a building of the mod: a lodge, the school, a patrol building, a shed, a pump house, a cannon, a depot
    }

    /// <summary>bindings.ts CARD_SLOT: the four headings. APPEND ONLY.</summary>
    public enum CardSlot : byte { Does = 0, Now = 1, Costs = 2, Helps = 3 }

    /// <summary>bindings.ts CARD_ACTION: the card's button. APPEND ONLY.</summary>
    public enum CardAction : byte { None = 0, Use = 1, Stop = 2 }

    /// <summary>bindings.ts CARD_FACT: one line. A, B, C in this order. APPEND ONLY.</summary>
    public enum CardFact : byte
    {
        HotelWalk = 0,       // A: meters to the lodge
        HotelNoWalk = 1,     // A: the walk in meters; a hotel used as a lodge, without a road lodge within it
        HotelRooms = 2,      // A of B rooms taken
        HotelSkiing = 3,     // A of B guests at the ski area now
        HotelFree = 4,       // the ski area pays nothing for it
        HotelFull = 5,       // A: the walk in meters; every room is taken
        HotelRoomsFree = 6,  // rooms are free: more attraction brings more tourists
        LodgeSize = 7,       // A: tier, B: skiers a day
        GuestsElsewhere = 8, // guests still arrive at the road lodges
        AttractionThen = 9,  // from A to B
        LodgeState = 10,     // A: MergeRules.State
        SizeLowered = 11,    // the lot got smaller, so the size did
        OncePrice = 12,      // A: money
        MonthlyFee = 13,     // A: money a month, all year
        NoFeeNow = 14,       // it does not count, so no fee runs
        NoMoney = 15,        // the city cannot pay the price now
        Restart = 16,        // A: money to start again after Stop, B: the tier it gets then
        CannotWhy = 17,      // A: CardWhy, B: a distance in meters
        Purpose = 18,        // the building's own line, the one of its build tile
        OwnState = 19,       // A: BuildingState, never Open
        Upkeep = 20,         // A: money a month without the wages, at the city's service budget
        Seats = 21,          // A of B seats taken now
        CarSpaces = 22,      // A: car spaces near a road lodge
        AreaJobs = 23,       // A: jobs of the ski area that this lodge carries
        NeedsParking = 24,   // a road lodge without a car space
        NeedsSeats = 25,     // every seat is taken
        Lessons = 26,        // A: lessons in the ski area this month
        HaInUse = 27,        // A of B in tenths of a hectare: patrolled, groomed tonight, fed with water
        NeedsPatrol = 28,    // trails with a start zone have no patrol
        NeedsGroomer = 29,   // no groomer gets to some of tonight's trails
        NeedsPump = 30,      // the guns want more water than the pumps give
        BusLodges = 31,      // reserved, with NeedsBusLine: the bus depot's lines. Nothing makes them any more
        NeedsBusLine = 32,
        TrailsMissed = 33,   // A: trails no patrol covers, or that no groomer gets to tonight
        NoRestart = 34,      // after Stop this building cannot be used as a lodge again
        CannonTrails = 35,   // A: trails that this avalanche cannon covers
        CannonShots = 36,    // A: its shots this season
        CannonGas = 37,      // A: money for one trail on one morning
        CannonNoZone = 38,   // A: its reach in meters; no start zone lies within it
        CannonTooLow = 39,   // it stands below the start zone
        CannonTaken = 40,    // another cannon covers its trails
        BusCount = 41,       // A of B buses of a Ski Bus Stop
        BusNext = 42,        // A: minutes since midnight, B: BusDay; the next bus to the hill
        BusLastHome = 43,    // A: minutes since midnight
        BusOnBoard = 44,     // A people on its buses, B seats of all of them
        BusBrought = 45,     // A: people it took to the hill since midnight
        BusNoSeat = 46,      // A: people who found no seat today, above 0
        BusMonthly = 47,     // A: money a month for all its buses
        NeedsBus = 48,       // people found no seat, and the stop has room for a bus
        NoBusWhy = 49,       // A: BusWhyNot, B: the month (0..11) the ski area opens in, -1 = not known
        BusShared = 50,      // another stop's buses serve this one
        BusRouteStops = 51,  // A: stops that ride along with its buses
        BusFree = 52,        // A free seats on the next bus
        BusCars = 53,        // A: of BusBrought, those who drove to the station
        BusSpaces = 54,      // A free parking spaces near the station
        NeedsBusParking = 55, // no space is free near the station: a parking lot helps
        BusOneTrip = 56,      // the way is so long that the stop's only bus makes one trip a day
        BusNextHome = 57,    // as BusNext, at a drop-off: the next bus home
        BusFromStops = 58,   // A: the stops that send their buses to this drop-off
        BusStuck = 59,       // A of its B buses are in a traffic jam. B -1: another stop's buses, all of them
        BusSlowHome = 60,    // A: the hours of the ride home, so long that few people come
        StarNeed = 61,       // A: 100 x the next star + StarNeedKind, B of C; what this kind of building does for that star
    }

    /// <summary>bindings.ts CARD_WHY: why a building cannot be a lodge. APPEND ONLY.</summary>
    public enum CardWhy : byte { Zoned = 0, TooSmall = 1, TooFar = 2, NoTrails = 3, Industry = 4, Service = 5, PartOfOther = 6, Damaged = 7 }

    public struct CardLine : IEquatable<CardLine>
    {
        public CardSlot Slot;
        public CardFact Fact;
        public int A, B, C;

        public CardLine(CardSlot slot, CardFact fact, int a = 0, int b = 0, int c = 0)
        {
            Slot = slot;
            Fact = fact;
            A = a;
            B = b;
            C = c;
        }

        public bool Equals(CardLine o) => Slot == o.Slot && Fact == o.Fact && A == o.A && B == o.B && C == o.C;
        public override bool Equals(object obj) => obj is CardLine o && Equals(o);
        public override int GetHashCode() => ((int)Fact * 397) ^ A ^ (B << 8) ^ (C << 16);
    }

    /// <summary>One card.</summary>
    internal sealed class ResortCard
    {
        public CardKind Kind;
        public EntityRef Building;
        public string Area = "";
        /// <summary>The build item of one of our buildings (SkiCatalog), "" for a city building.</summary>
        public string Item = "";
        public CardAction Action;
        /// <summary>The city can pay the button's price now.</summary>
        public bool Payable = true;
        public readonly List<CardLine> Lines = new List<CardLine>(10);

        public static readonly ResortCard Hidden = new ResortCard();

        public void Add(CardSlot slot, CardFact fact, int a = 0, int b = 0, int c = 0) => Lines.Add(new CardLine(slot, fact, a, b, c));

        public bool SameAs(ResortCard o)
        {
            if (o == null || Kind != o.Kind || !Building.Equals(o.Building) || Action != o.Action || Payable != o.Payable || Lines.Count != o.Lines.Count ||
                !string.Equals(Area, o.Area, StringComparison.Ordinal) || !string.Equals(Item, o.Item, StringComparison.Ordinal))
                return false;
            for (int i = 0; i < Lines.Count; i++)
                if (!Lines[i].Equals(o.Lines[i]))
                    return false;
            return true;
        }
    }

    internal static class ResortCardRules
    {
        /// <summary>A hotel's lines. walkM below 0: no road lodge within the walk (then it is a hotel used as a lodge).</summary>
        public static void AddHotel(ResortCard card, float walkM, int rented, int rooms, int skiing, int people, int reachM)
        {
            if (walkM >= 0f)
                card.Add(CardSlot.Does, CardFact.HotelWalk, (int)Math.Round(walkM));
            else
                card.Add(CardSlot.Does, CardFact.HotelNoWalk, reachM);
            if (rooms > 0)   // a new hotel has none until the game counts them
                card.Add(CardSlot.Now, CardFact.HotelRooms, rented, rooms);
            if (people > 0)
                card.Add(CardSlot.Now, CardFact.HotelSkiing, skiing, people);
        }

        /// <summary>The rest of the card of a hotel that is no lodge.</summary>
        public static void AddHotelEnd(ResortCard card, int rented, int rooms, int reachM)
        {
            card.Add(CardSlot.Costs, CardFact.HotelFree);
            if (rooms <= 0)
                return;
            if (rented >= rooms)
                card.Add(CardSlot.Helps, CardFact.HotelFull, reachM);
            else
                card.Add(CardSlot.Helps, CardFact.HotelRoomsFree);
        }

        /// <summary>A building that can be used as a lodge: the offer. hotel: it has guests of its own.</summary>
        public static void AddOffer(ResortCard card, bool hotel, int tier, int capacity, bool preview, int now, int then, int once, int monthly, bool payable)
        {
            card.Add(CardSlot.Does, CardFact.LodgeSize, tier, capacity);
            if (!hotel)
                card.Add(CardSlot.Does, CardFact.GuestsElsewhere);
            if (preview)
                card.Add(CardSlot.Does, CardFact.AttractionThen, now, then);
            card.Add(CardSlot.Costs, CardFact.OncePrice, once);
            card.Add(CardSlot.Costs, CardFact.MonthlyFee, monthly);
            if (!payable)
                card.Add(CardSlot.Costs, CardFact.NoMoney);
            card.Action = CardAction.Use;
            card.Payable = payable;
        }

        /// <summary>A building used as a lodge. restartTier -1: after Stop it could not be used again (SkiMergeSystem.CanUse).</summary>
        public static void AddUsed(ResortCard card, bool hotel, int tier, int capacity, MergeRules.State state, bool lowered, int monthly, int restart, int restartTier)
        {
            card.Add(CardSlot.Does, CardFact.LodgeSize, tier, capacity);
            if (!hotel)
                card.Add(CardSlot.Does, CardFact.GuestsElsewhere);
            card.Add(CardSlot.Now, CardFact.LodgeState, (int)state);
            if (lowered)
                card.Add(CardSlot.Now, CardFact.SizeLowered);
            if (MergeRules.Billed(state))
                card.Add(CardSlot.Costs, CardFact.MonthlyFee, monthly);
            else
                card.Add(CardSlot.Costs, CardFact.NoFeeNow);
            if (restartTier >= 0)
                card.Add(CardSlot.Costs, CardFact.Restart, restart, restartTier);
            else
                card.Add(CardSlot.Costs, CardFact.NoRestart);
            card.Action = CardAction.Stop;
        }

        /// <summary>Our lodge. seats, cars -1 = not known; cars counts for a road lodge only.</summary>
        public static void AddLodge(ResortCard card, int tier, int capacity, int inside, int seats, bool road, int cars, int areaJobs)
        {
            card.Add(CardSlot.Does, CardFact.LodgeSize, tier, capacity);
            if (inside >= 0 && seats > 0)
                card.Add(CardSlot.Now, CardFact.Seats, inside, seats);
            if (road && cars >= 0)
                card.Add(CardSlot.Now, CardFact.CarSpaces, cars);
            if (areaJobs > 0)
                card.Add(CardSlot.Now, CardFact.AreaJobs, areaJobs);
            if (road && cars == 0)
                card.Add(CardSlot.Helps, CardFact.NeedsParking);
            else if (seats > 0 && inside >= seats)
                card.Add(CardSlot.Helps, CardFact.NeedsSeats);
        }

        /// <summary>A patrol building, the sheds or the pump houses of a ski area: hectares in use of what they can, and the one thing that helps.
        /// missed = the trails left out, 0 for the pump houses (they count area, not trails).</summary>
        public static void AddCapacity(ResortCard card, double useHa, double canHa, int missed, bool help, CardFact needs)
        {
            card.Add(CardSlot.Now, CardFact.HaInUse, Tenths(useHa), Tenths(Math.Max(useHa, canHa)));
            if (missed > 0)
                card.Add(CardSlot.Now, CardFact.TrailsMissed, missed);
            if (help)
                card.Add(CardSlot.Helps, needs);
        }

        /// <summary>An avalanche cannon. trails: the ones it fires for, -1 = not known; idle: why it fires for none.</summary>
        public static void AddCannon(ResortCard card, bool on, int trails, CannonIdle idle, int shots, int gas, int reachM)
        {
            if (on && trails >= 0)
                card.Add(CardSlot.Now, CardFact.CannonTrails, trails);
            card.Add(CardSlot.Now, CardFact.CannonShots, shots);
            card.Add(CardSlot.Costs, CardFact.CannonGas, gas);
            if (trails < 0 || idle == CannonIdle.None)
                return;
            if (idle == CannonIdle.NoZone)
                card.Add(CardSlot.Helps, CardFact.CannonNoZone, reachM);
            else
                card.Add(CardSlot.Helps, idle == CannonIdle.NoPatrol ? CardFact.NeedsPatrol : idle == CannonIdle.TooLow ? CardFact.CannonTooLow : CardFact.CannonTaken);
        }

        /// <summary>What one more building of this kind does for the next star: <paramref name="need"/> = the StarNeedKind of ResortStarRules.UseOf, 0 = nothing,
        /// so no line.</summary>
        public static void AddStarNeed(ResortCard card, int star, int need, int now, int goal)
        {
            if (need > 0)
                card.Add(CardSlot.Helps, CardFact.StarNeed, 100 * star + need, now, goal);
        }

        private static int Tenths(double ha) => (int)Math.Round(10.0 * Math.Max(0.0, ha));

        /// <summary>Why a building cannot be a lodge. False: the card says nothing (no building, or one of ours).</summary>
        public static bool TryWhy(MergeRules.Refusal refusal, bool geometry, bool near, out CardWhy why)
        {
            why = CardWhy.Zoned;
            switch (refusal)
            {
                case MergeRules.Refusal.None:
                    why = geometry ? CardWhy.TooFar : CardWhy.NoTrails;
                    return !near;
                case MergeRules.Refusal.Growable:
                    return true;
                case MergeRules.Refusal.TooSmall:
                    why = CardWhy.TooSmall;
                    return true;
                case MergeRules.Refusal.Industrial:
                case MergeRules.Refusal.Company:
                    why = CardWhy.Industry;
                    return true;
                case MergeRules.Refusal.Service:
                    why = CardWhy.Service;
                    return true;
                case MergeRules.Refusal.SubBuilding:
                    why = CardWhy.PartOfOther;
                    return true;
                case MergeRules.Refusal.Transient:
                    why = CardWhy.Damaged;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The city can pay the price. A price of 0 is payable in debt too: SkiMergeSystem.MergeCore charges nothing then.</summary>
        public static bool Payable(int once, long money) => once <= 0 || money >= once;

        /// <summary>With the hub closed the offer shows only on a building a player may think of as a lodge: a signature building, or a landmark
        /// that draws tourists on a lot of a base lodge. Never on a pocket park.</summary>
        public static bool OfferUnasked(MergeRules.Kind kind, bool drawsTourists, int lotCells) =>
            kind == MergeRules.Kind.Signature || (drawsTourists && lotCells >= MergeRules.MinCells(2));

        /// <summary>`buildingCard` (bindings.ts BuildingCardState): every field on every card.</summary>
        public static void Write(IJsonWriter writer, ResortCard card, Action<IJsonWriter, EntityRef> entity)
        {
            writer.TypeBegin("SkiResortMod.BuildingCardState");
            writer.PropertyName("kind");
            writer.Write((int)card.Kind);
            writer.PropertyName("building");
            entity(writer, card.Building);
            writer.PropertyName("area");
            writer.Write(card.Area ?? "");
            writer.PropertyName("item");
            writer.Write(card.Item ?? "");
            writer.PropertyName("action");
            writer.Write((int)card.Action);
            writer.PropertyName("payable");
            writer.Write(card.Payable);
            writer.PropertyName("lines");
            writer.ArrayBegin((uint)card.Lines.Count);
            for (int i = 0; i < card.Lines.Count; i++)
            {
                CardLine line = card.Lines[i];
                writer.TypeBegin("SkiResortMod.BuildingCardLine");
                writer.PropertyName("slot");
                writer.Write((int)line.Slot);
                writer.PropertyName("fact");
                writer.Write((int)line.Fact);
                writer.PropertyName("a");
                writer.Write(line.A);
                writer.PropertyName("b");
                writer.Write(line.B);
                writer.PropertyName("c");
                writer.Write(line.C);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.TypeEnd();
        }
    }
}
