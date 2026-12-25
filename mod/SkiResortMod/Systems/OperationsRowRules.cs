// OperationsRowRules - the hub's `operations` binding (bindings.ts OperationsState): the prices, the season rule and, per ski area, what its
// grooming sheds and pump houses do and the order its trails make snow in. The buildings themselves are rows of `buildings`.
//   * Writer: one TypeBegin name per shape, every field every time (the Gameface one-shape rule, PIPELINE).
//   * A number that moves with every pass of the snow model is rounded to a tenth first, so a quiet resort pushes nothing (SameAs).
// Pure on purpose (System, IJsonWriter): tests/BindingBatch links this file.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    internal static class OperationsRowRules
    {
        /// <summary>One ski area (bindings.ts OperationsArea). Counts are of the working buildings; Off counts the switched-off ones.</summary>
        internal struct Area
        {
            public EntityRef Sign;
            public int Sheds, ShedsOff, Groomers, PumpHouses, PumpHousesOff, Pumps;
            public float GroomCanHa;      // what the groomers finish in a night on near trails
            public float GroomHa;         // what they do tonight
            public int Trails, Missed;    // tonight's trails groomed in full, and the others whose turn it is
            public float PumpCanHa, PumpWantHa, PumpHa;   // at once, at the last pass
            public float PumpEachHa;      // one pump in this air; 0 = the air is not known
            public float AirC;            // 0 while PumpEachHa is 0
            public EntityRef[] Order;     // the trails with snow guns in the player's order
            public int GuestLossPct;      // the guests missed grooming costs now, in percent (GroomDemandRules.LossPct); 0 = none
            public EntityRef[] Costing;   // the open trails it comes from, the dearest first
            public int GunsCost;          // a pump house stands and open groomed trails have no snow guns: what guns on them cost; else -1
            public bool CanBuyGuns;       // the city has that money
            public EntityRef[] Gunless;   // those trails
            public int GunlessClosed;     // trails without snow guns that the player has closed: not in the price
            public bool GunsSome;         // a trail of the area has snow guns
            public float GunsHa, FeedHa, FeedC;   // with an offer: the area with snow guns after it, what the pumps feed at that air
            public bool FeedOff;          // with an offer: every pump house is off

            public bool SameAs(in Area o)
            {
                if (!Sign.Equals(o.Sign) || Sheds != o.Sheds || ShedsOff != o.ShedsOff || Groomers != o.Groomers || PumpHouses != o.PumpHouses ||
                    PumpHousesOff != o.PumpHousesOff || Pumps != o.Pumps || GroomCanHa != o.GroomCanHa || GroomHa != o.GroomHa || Trails != o.Trails ||
                    Missed != o.Missed || PumpCanHa != o.PumpCanHa || PumpWantHa != o.PumpWantHa || PumpHa != o.PumpHa || PumpEachHa != o.PumpEachHa ||
                    AirC != o.AirC || GuestLossPct != o.GuestLossPct || GunsCost != o.GunsCost || CanBuyGuns != o.CanBuyGuns ||
                    GunlessClosed != o.GunlessClosed || GunsSome != o.GunsSome || GunsHa != o.GunsHa || FeedHa != o.FeedHa || FeedC != o.FeedC || FeedOff != o.FeedOff)
                    return false;
                return Same(Order, o.Order) && Same(Costing, o.Costing) && Same(Gunless, o.Gunless);
            }

            private static bool Same(EntityRef[] a, EntityRef[] b)
            {
                if (a.Length != b.Length)
                    return false;
                for (int i = 0; i < a.Length; i++)
                    if (!a[i].Equals(b[i]))
                        return false;
                return true;
            }
        }

        internal sealed class State
        {
            public bool Needed;           // the shown ski area's rule: grooming needs a shed and snowmaking a pump house now
            public bool Notice;           // the free season's notice shows
            public int StartMonth;        // 0..11: the month its free season ends in (SeasonWindowRules.FreeUntilMonth)
            public bool Open, GunSeason;  // its open season and its guns' season run now
            public bool CanBuyGroomer, CanBuyPump;   // the city has the money
            public readonly List<Area> Areas = new List<Area>(2);

            public bool SameAs(State o)
            {
                if (Needed != o.Needed || Notice != o.Notice || StartMonth != o.StartMonth || Open != o.Open || GunSeason != o.GunSeason ||
                    CanBuyGroomer != o.CanBuyGroomer || CanBuyPump != o.CanBuyPump || Areas.Count != o.Areas.Count)
                    return false;
                for (int i = 0; i < Areas.Count; i++)
                    if (!Areas[i].SameAs(o.Areas[i]))
                        return false;
                return true;
            }
        }

        /// <summary>A tenth; NaN and infinity read 0 (JSON has neither).</summary>
        public static float Tenth(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : (float)(Math.Round(v * 10.0) / 10.0);

        /// <summary>`operations` (bindings.ts OperationsState): every field every time.</summary>
        public static void Write(IJsonWriter writer, State s, Action<IJsonWriter, EntityRef> entity)
        {
            writer.TypeBegin("SkiResortMod.OperationsState");
            writer.PropertyName("needed");
            writer.Write(s.Needed);
            writer.PropertyName("notice");
            writer.Write(s.Notice);
            writer.PropertyName("startMonth");
            writer.Write(s.StartMonth);
            writer.PropertyName("open");
            writer.Write(s.Open);
            writer.PropertyName("gunSeason");
            writer.Write(s.GunSeason);
            writer.PropertyName("groomerBuy");
            writer.Write(OperationsPrices.Buy(true));
            writer.PropertyName("groomerSell");
            writer.Write(OperationsPrices.Sell(true));
            writer.PropertyName("groomerUpkeep");
            writer.Write(OperationsPrices.GroomerUpkeep);
            writer.PropertyName("pumpBuy");
            writer.Write(OperationsPrices.Buy(false));
            writer.PropertyName("pumpSell");
            writer.Write(OperationsPrices.Sell(false));
            writer.PropertyName("pumpUpkeep");
            writer.Write(OperationsPrices.PumpUpkeep);
            writer.PropertyName("canBuyGroomer");
            writer.Write(s.CanBuyGroomer);
            writer.PropertyName("canBuyPump");
            writer.Write(s.CanBuyPump);
            writer.PropertyName("areas");
            writer.ArrayBegin((uint)s.Areas.Count);
            foreach (Area a in s.Areas)
            {
                writer.TypeBegin("SkiResortMod.OperationsArea");
                writer.PropertyName("sign");
                entity(writer, a.Sign);
                writer.PropertyName("sheds");
                writer.Write(a.Sheds);
                writer.PropertyName("shedsOff");
                writer.Write(a.ShedsOff);
                writer.PropertyName("groomers");
                writer.Write(a.Groomers);
                writer.PropertyName("groomCanHa");
                writer.Write(Tenth(a.GroomCanHa));
                writer.PropertyName("groomHa");
                writer.Write(Tenth(a.GroomHa));
                writer.PropertyName("trails");
                writer.Write(a.Trails);
                writer.PropertyName("missed");
                writer.Write(a.Missed);
                writer.PropertyName("pumpHouses");
                writer.Write(a.PumpHouses);
                writer.PropertyName("pumpHousesOff");
                writer.Write(a.PumpHousesOff);
                writer.PropertyName("pumps");
                writer.Write(a.Pumps);
                writer.PropertyName("pumpCanHa");
                writer.Write(Tenth(a.PumpCanHa));
                writer.PropertyName("pumpWantHa");
                writer.Write(Tenth(a.PumpWantHa));
                writer.PropertyName("pumpHa");
                writer.Write(Tenth(a.PumpHa));
                writer.PropertyName("pumpEachHa");
                writer.Write(Tenth(a.PumpEachHa));
                writer.PropertyName("airC");
                writer.Write(Tenth(a.AirC));
                writer.PropertyName("order");
                writer.ArrayBegin((uint)a.Order.Length);
                foreach (EntityRef trail in a.Order)
                    entity(writer, trail);
                writer.ArrayEnd();
                writer.PropertyName("guestLossPct");
                writer.Write(a.GuestLossPct);
                writer.PropertyName("costing");
                writer.ArrayBegin((uint)a.Costing.Length);
                foreach (EntityRef trail in a.Costing)
                    entity(writer, trail);
                writer.ArrayEnd();
                writer.PropertyName("gunsCost");
                writer.Write(a.GunsCost);
                writer.PropertyName("canBuyGuns");
                writer.Write(a.CanBuyGuns);
                writer.PropertyName("gunless");
                writer.ArrayBegin((uint)a.Gunless.Length);
                foreach (EntityRef trail in a.Gunless)
                    entity(writer, trail);
                writer.ArrayEnd();
                writer.PropertyName("gunlessClosed");
                writer.Write(a.GunlessClosed);
                writer.PropertyName("gunsSome");
                writer.Write(a.GunsSome);
                writer.PropertyName("gunsHa");
                writer.Write(a.GunsHa);
                writer.PropertyName("feedHa");
                writer.Write(a.FeedHa);
                writer.PropertyName("feedC");
                writer.Write(a.FeedC);
                writer.PropertyName("feedOff");
                writer.Write(a.FeedOff);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.TypeEnd();
        }
    }
}
