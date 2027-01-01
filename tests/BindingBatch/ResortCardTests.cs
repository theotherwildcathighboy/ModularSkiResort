// ResortCardTests: ResortCardRules, the building card (`buildingCard`).
//   * Shape: every kind of card, the hidden one too, writes the same properties in the same order (the one-shape rule), and so does every line.
//   * Lines: a hotel, an offer, a used building, our own buildings and every refusal against literal tables.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using SkiResortMod.Systems;

namespace BindingBatch
{
    internal static class ResortCardTests
    {
        private static void WriteEntity(IJsonWriter w, EntityRef e)
        {
            w.TypeBegin("Unity.Entities.Entity");
            w.PropertyName("index");
            w.Write(e.Index);
            w.PropertyName("version");
            w.Write(e.Version);
            w.TypeEnd();
        }

        private static ResortCard Card(CardKind kind) => new ResortCard { Kind = kind, Building = new EntityRef(7, 1), Area = "Corwen" };

        private static string Facts(ResortCard card)
        {
            var parts = new List<string>();
            foreach (CardLine l in card.Lines)
                parts.Add(l.Slot + ":" + l.Fact + "(" + l.A + "," + l.B + ")");
            return string.Join(" ", parts);
        }

        internal static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "building card";
            ResortCard hotel = Card(CardKind.Hotel);
            ResortCardRules.AddHotel(hotel, 412.6f, 30, 40, 12, 71, 900);
            ResortCardRules.AddHotelEnd(hotel, 30, 40, 900);
            check(Facts(hotel) == "Does:HotelWalk(413,0) Now:HotelRooms(30,40) Now:HotelSkiing(12,71) Costs:HotelFree(0,0) Helps:HotelRoomsFree(0,0)", W, "a hotel: " + Facts(hotel));
            ResortCard full = Card(CardKind.Hotel);
            ResortCardRules.AddHotel(full, 0f, 40, 40, 0, 0, 900);
            ResortCardRules.AddHotelEnd(full, 40, 40, 900);
            check(Facts(full) == "Does:HotelWalk(0,0) Now:HotelRooms(40,40) Costs:HotelFree(0,0) Helps:HotelFull(900,0)", W, "a full hotel: " + Facts(full));

            ResortCard empty = Card(CardKind.Hotel);
            ResortCardRules.AddHotel(empty, 120f, 0, 0, 0, 0, 900);
            ResortCardRules.AddHotelEnd(empty, 0, 0, 900);
            check(Facts(empty) == "Does:HotelWalk(120,0) Costs:HotelFree(0,0)", W, "a new hotel without rooms yet: no count and no advice: " + Facts(empty));

            ResortCard offer = Card(CardKind.CanBeLodge);
            ResortCardRules.AddOffer(offer, false, 2, 720, true, 61, 68, 150000, 4000, true);
            check(Facts(offer) == "Does:LodgeSize(2,720) Does:GuestsElsewhere(0,0) Does:AttractionThen(61,68) Costs:OncePrice(150000,0) Costs:MonthlyFee(4000,0)" &&
                  offer.Action == CardAction.Use && offer.Payable, W, "an offer: " + Facts(offer));
            ResortCard poor = Card(CardKind.CanBeLodge);
            ResortCardRules.AddOffer(poor, false, 1, 200, false, 0, 0, 50000, 1500, false);
            check(Facts(poor) == "Does:LodgeSize(1,200) Does:GuestsElsewhere(0,0) Costs:OncePrice(50000,0) Costs:MonthlyFee(1500,0) Costs:NoMoney(0,0)" &&
                  poor.Action == CardAction.Use && !poor.Payable, W, "an offer the city cannot pay: " + Facts(poor));

            ResortCard inn = Card(CardKind.CanBeLodge), usedInn = Card(CardKind.UsedAsLodge);
            ResortCardRules.AddOffer(inn, true, 1, 200, true, 0, 41, 0, 1500, true);
            ResortCardRules.AddUsed(usedInn, true, 1, 200, MergeRules.State.Counted, false, 1500, 50000, 1);
            check(Facts(inn) == "Does:LodgeSize(1,200) Does:AttractionThen(0,41) Costs:OncePrice(0,0) Costs:MonthlyFee(1500,0)" &&
                  Facts(usedInn) == "Does:LodgeSize(1,200) Now:LodgeState(0,0) Costs:MonthlyFee(1500,0) Costs:Restart(50000,1)", W,
                  "a hotel has guests of its own, so no card of one says that none arrive: " + Facts(inn) + " | " + Facts(usedInn));
            check(ResortCardRules.Payable(0, -5000) && !ResortCardRules.Payable(1, 0) && ResortCardRules.Payable(1, 1) && !ResortCardRules.Payable(1, -1), W, "a price of 0 is payable in debt");

            ResortCard used = Card(CardKind.UsedAsLodge);
            ResortCardRules.AddUsed(used, false, 3, 480, MergeRules.State.Counted, false, 8000, 1200000, 4);
            check(Facts(used) == "Does:LodgeSize(3,480) Does:GuestsElsewhere(0,0) Now:LodgeState(0,0) Costs:MonthlyFee(8000,0) Costs:Restart(1200000,4)" &&
                  used.Action == CardAction.Stop, W, "an older save's Summit Lodge keeps its size; Stop and start gives the lot's: " + Facts(used));
            ResortCard far = Card(CardKind.UsedAsLodge);
            ResortCardRules.AddUsed(far, false, 1, 200, MergeRules.State.TooFar, true, 1500, 0, -1);
            check(Facts(far) == "Does:LodgeSize(1,200) Does:GuestsElsewhere(0,0) Now:LodgeState(2,0) Now:SizeLowered(0,0) Costs:NoFeeNow(0,0) Costs:NoRestart(0,0)", W,
                  "too far and lowered, so it cannot be used again after Stop: " + Facts(far));

            // our own buildings
            ResortCard lodge = Card(CardKind.Own), full2 = Card(CardKind.Own), hut = Card(CardKind.Own), fresh = Card(CardKind.Own);
            lodge.Item = "lodge";
            ResortCardRules.AddLodge(lodge, 0, 200, 14, 60, true, 0, 9);
            check(Facts(lodge) == "Does:LodgeSize(0,200) Now:Seats(14,60) Now:CarSpaces(0,0) Now:AreaJobs(9,0) Helps:NeedsParking(0,0)", W, "a road lodge without parking: " + Facts(lodge));
            ResortCardRules.AddLodge(full2, 4, 1080, 420, 420, true, 1240, 0);
            check(Facts(full2) == "Does:LodgeSize(4,1080) Now:Seats(420,420) Now:CarSpaces(1240,0) Helps:NeedsSeats(0,0)", W, "a full lodge: " + Facts(full2));
            ResortCardRules.AddLodge(hut, 1, 200, 3, 40, false, 0, 0);
            check(Facts(hut) == "Does:LodgeSize(1,200) Now:Seats(3,40)", W, "a lodge without a road names no parking: " + Facts(hut));
            ResortCardRules.AddLodge(fresh, 1, 200, -1, -1, true, -1, 0);
            check(Facts(fresh) == "Does:LodgeSize(1,200)", W, "nothing counted yet: no line guesses: " + Facts(fresh));
            ResortCard seats = Card(CardKind.Own);
            ResortCardRules.AddSeats(seats, 14, 62, 735, 900);
            ResortCardRules.AddSeats(seats, -1, -1, -1, -1);
            check(Facts(seats) == "Now:SeatSplit(14,0) Now:SeatPeak(62,735)" && seats.Lines[1].C == 900, W, "who sits there, the most of today and the guests a month; no line for what is not known: " + Facts(seats));
            ResortCard farLodge = Card(CardKind.Own);
            ResortCardRules.AddNoLunchLink(farLodge, 200);
            check(Facts(farLodge) == "Helps:NoLunchLink(200,0)" && (int)CardFact.NoLunchLink == 64, W, "a lodge without a road and a lift station near it, with the reach: " + Facts(farLodge));
            ResortCard patrol = Card(CardKind.Own), pump = Card(CardKind.Own), shed = Card(CardKind.Own);
            ResortCardRules.AddCapacity(patrol, 11.96, 12, 3, true, CardFact.NeedsPatrol);
            check(Facts(patrol) == "Now:HaInUse(120,120) Now:TrailsMissed(3,0) Helps:NeedsPatrol(0,0)", W, "a patrol at its limit: " + Facts(patrol));
            ResortCardRules.AddCapacity(pump, 30, 41.2, 0, true, CardFact.NeedsPump);
            check(Facts(pump) == "Now:HaInUse(300,412) Helps:NeedsPump(0,0)", W, "pumps that give less than the guns want: " + Facts(pump));
            ResortCardRules.AddCapacity(shed, 24.3, 24, 0, false, CardFact.NeedsGroomer);
            check(Facts(shed) == "Now:HaInUse(243,243)", W, "never more in use than there is: " + Facts(shed));

            // what the building does for the next star
            ResortCard starLodge = Card(CardKind.Own), starNone = Card(CardKind.Own);
            ResortCardRules.AddStarNeed(starLodge, 3, 2, 1, 2);
            ResortCardRules.AddStarNeed(starNone, 6, 0, 0, 0);
            check(Facts(starLodge) == "Helps:StarNeed(302,1)" && starLodge.Lines[0].C == 2 && Facts(starNone) == "" && (int)CardFact.StarNeed == 61, W, "one of the two lodges for star 3; no line when the star asks for none: " + Facts(starLodge) + " | " + Facts(starNone));

            // an avalanche cannon
            ResortCard works = Card(CardKind.Own), off = Card(CardKind.Own), bare = Card(CardKind.Own), alone = Card(CardKind.Own), unknown = Card(CardKind.Own), low = Card(CardKind.Own), taken = Card(CardKind.Own);
            ResortCardRules.AddCannon(works, true, 2, CannonIdle.None, 6, 150, 150);
            ResortCardRules.AddCannon(off, false, 2, CannonIdle.None, 6, 150, 150);
            ResortCardRules.AddCannon(bare, true, 0, CannonIdle.NoZone, 0, 150, 150);
            ResortCardRules.AddCannon(alone, true, 0, CannonIdle.NoPatrol, 0, 150, 150);
            ResortCardRules.AddCannon(unknown, true, -1, CannonIdle.NoZone, 0, 150, 150);
            ResortCardRules.AddCannon(low, true, 0, CannonIdle.TooLow, 0, 150, 150);
            ResortCardRules.AddCannon(taken, true, 0, CannonIdle.Taken, 0, 150, 150);
            check(Facts(low).EndsWith(" Helps:CannonTooLow(0,0)") && Facts(taken).EndsWith(" Helps:CannonTaken(0,0)"), W, "a cannon below the zone, and one whose trails another covers: " + Facts(low) + " | " + Facts(taken));
            check(Facts(works) == "Now:CannonTrails(2,0) Now:CannonShots(6,0) Costs:CannonGas(150,0)", W, "a cannon that covers two trails: " + Facts(works));
            check(Facts(off) == "Now:CannonShots(6,0) Costs:CannonGas(150,0)", W, "a cannon that is off names no covered trail: " + Facts(off));
            check(Facts(bare) == "Now:CannonTrails(0,0) Now:CannonShots(0,0) Costs:CannonGas(150,0) Helps:CannonNoZone(150,0)", W, "a cannon far from every start zone: " + Facts(bare));
            check(Facts(alone) == "Now:CannonTrails(0,0) Now:CannonShots(0,0) Costs:CannonGas(150,0) Helps:NeedsPatrol(0,0)", W, "a cannon nobody runs: " + Facts(alone));
            check(Facts(unknown) == "Now:CannonShots(0,0) Costs:CannonGas(150,0)", W, "the trails are not known yet: " + Facts(unknown));

            // why not
            var whys = new Dictionary<MergeRules.Refusal, CardWhy?>
            {
                { MergeRules.Refusal.NotBuilding, null }, { MergeRules.Refusal.Ours, null }, { MergeRules.Refusal.SubBuilding, CardWhy.PartOfOther },
                { MergeRules.Refusal.Transient, CardWhy.Damaged }, { MergeRules.Refusal.Growable, CardWhy.Zoned }, { MergeRules.Refusal.Industrial, CardWhy.Industry },
                { MergeRules.Refusal.Company, CardWhy.Industry }, { MergeRules.Refusal.Service, CardWhy.Service }, { MergeRules.Refusal.TooSmall, CardWhy.TooSmall },
            };
            foreach (KeyValuePair<MergeRules.Refusal, CardWhy?> pair in whys)
            {
                bool says = ResortCardRules.TryWhy(pair.Key, true, true, out CardWhy why);
                check(says == pair.Value.HasValue && (!says || why == pair.Value.Value), W, "refusal " + pair.Key + ": " + (says ? why.ToString() : "says nothing"));
            }
            check(whys.Count + 1 == Enum.GetValues(typeof(MergeRules.Refusal)).Length, W, "every refusal has its answer");
            check(!ResortCardRules.TryWhy(MergeRules.Refusal.None, true, true, out _) &&
                  ResortCardRules.TryWhy(MergeRules.Refusal.None, true, false, out CardWhy w1) && w1 == CardWhy.TooFar &&
                  ResortCardRules.TryWhy(MergeRules.Refusal.None, false, false, out CardWhy w2) && w2 == CardWhy.NoTrails, W, "a building that fits: too far, or no trails yet");

            // hub closed
            check(ResortCardRules.OfferUnasked(MergeRules.Kind.Signature, false, 4) && ResortCardRules.OfferUnasked(MergeRules.Kind.Park, true, 16) &&
                  !ResortCardRules.OfferUnasked(MergeRules.Kind.Park, true, 15) && !ResortCardRules.OfferUnasked(MergeRules.Kind.Park, false, 600) &&
                  !ResortCardRules.OfferUnasked(MergeRules.Kind.Decor, false, 600), W, "with the hub closed only signature buildings and landmarks get the offer");

            // one shape
            var cards = new List<ResortCard> { ResortCard.Hidden, hotel, full, empty, inn, usedInn, offer, poor, used, far, lodge, full2, hut, patrol, pump, works, bare };
            var shapes = new Dictionary<string, ulong>();
            var slot = new HubWriterSlot();
            foreach (ResortCard card in cards)
            {
                check(slot.Write(new WireWriter(), w => ResortCardRules.Write(w, card, WriteEntity), shapes, out string problem, out Exception error), W,
                      card.Kind + " passes the shape guard (" + problem + error?.Message + ")");
            }
            ResortCard renamed = Card(CardKind.Own);
            ResortCardRules.AddLodge(renamed, 0, 200, 14, 60, true, 0, 9);
            check(!renamed.SameAs(lodge), W, "another build item is another card");
            check(shapes.Count == 3, W, "three shapes on the wire: the card, its line, the entity (" + string.Join(", ", shapes.Keys) + ")");
            check(offer.SameAs(offer) && !offer.SameAs(poor) && !hotel.SameAs(full) && !hotel.SameAs(null) && ResortCard.Hidden.Kind == CardKind.None, W, "SameAs per card");
        }
    }
}
