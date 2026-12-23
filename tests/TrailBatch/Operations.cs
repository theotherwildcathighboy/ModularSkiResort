// TB-OP: when the grooming shed and the pump house are needed, and the number of a night (OperationsRules.cs).
//   TB-OP1 an older city is free in the season it is loaded in, loaded on any date, and needs the buildings from the next open season on,
//          for good; saved and loaded again in between changes nothing. TB-OP2 a new city needs them from its first day.
//   TB-OP3 one night has one number from noon to noon, over midnight and the New Year, and the next night the next number.
//   TB-OP5 a trail the player closed asks for no groomer; opened again it does. A natural trail and a cat track never do.
//   TB-OP4 a trail is under its bar while it is closed and too little of it is covered; an unknown share counts as not covered.

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void OperationsTests()
        {
            const float winter = 11f / 12f;   // a December winter: the open season starts in November
            int bad = 0, turned = 0;
            for (int loadMonth = 0; loadMonth < 12; loadMonth++)
            {
                int first = SnowGunPlumeRules.OpenSeasonKey(2030, loadMonth / 12f, winter);
                int stored = OperationsRules.FirstValue(false, first);
                bool was = false;
                int from = -1;
                for (int m = loadMonth; m < loadMonth + 40; m++)
                {
                    int key = SnowGunPlumeRules.OpenSeasonKey(2030 + m / 12, m % 12 / 12f, winter);
                    bool force = OperationsRules.InForce(stored, key);
                    if (was && !force)
                        bad++;
                    if (force && !was)
                        from = m;
                    was = force;
                }
                // the first November after the load month (a load in November is in that season already)
                int next = loadMonth < 10 ? 10 : 22;
                if (from != next)
                    turned++;
            }
            Check(bad == 0, "TB-OP1", "the buildings were needed and then not again");
            Check(turned == 0, "TB-OP1", turned + " of 12 load months did not end the free season with the next November");
            Check(!OperationsRules.InForce(7, 7) && !OperationsRules.InForce(7, 6) && OperationsRules.InForce(7, 8), "TB-OP1", "the last free season itself is not free");
            int fresh = OperationsRules.FirstValue(true, 2030);
            Check(fresh == OperationsRules.NeverFree && OperationsRules.InForce(fresh, 0) && OperationsRules.InForce(fresh, -5) && OperationsRules.InForce(fresh, 2030),
                  "TB-OP2", "a new city has a free season");

            int nights = 0, last = OperationsRules.NightOf(2030 * 12 + 10, 12.0);
            bool steps = true;
            for (int h = 13; h < 13 + 24 * 5; h++)   // the last two days of a year and the first of the next
            {
                int night = OperationsRules.NightOf(2030 * 12 + 10 + h / 24, h % 24);
                if (night != last)
                {
                    nights++;
                    steps &= night == last + 1 && h % 24 == 12;
                }
                last = night;
            }
            Check(steps && nights == 5, "TB-OP3", "the night's number turned " + nights + " times in five days, or not at noon by one");
            Check(OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, 0) && OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking) &&
                  !OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, TrailRules.FlagClosed) &&
                  !OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, TrailRules.FlagClosed | TrailRules.FlagSnowmaking) &&
                  !OperationsRules.AsksForGroomer(TrailRules.TrailNatural, 0) && !OperationsRules.AsksForGroomer(TrailRules.TrailCatTrack, 0),
                  "TB-OP5", "a closed trail takes a groomer's time, or an open groomed one does not");
            Check(OperationsRules.NightOf(100, 23.9) == OperationsRules.NightOf(101, 0.1), "TB-OP3", "midnight splits a night");

            Check(OperationsRules.UnderBar(false, 0.2f, 0.95f) && OperationsRules.UnderBar(false, float.NaN, 0.95f) && !OperationsRules.UnderBar(true, 0.2f, 0.95f) &&
                  !OperationsRules.UnderBar(false, 0.95f, 0.95f), "TB-OP4", "under the bar = closed and not covered");
            OperationsBill();
        }

        /// <summary>TB-OP6, the trail's bill: during the free season as in 1.1. With the buildings needed, grooming follows the part really
        /// groomed and snowmaking the part really fed, both at PerHaShare. Lights and a cat track's grooming stay whole.
        /// TB-OP7, the bought units: none for the first, a tenth while switched off. A sale brings back less than the price.</summary>
        private static void OperationsBill()
        {
            TrailSnowModel Line(byte kind, int flags, float gunShare)
            {
                uint frame = 1;
                TrailSnowModel m = SnowLine(800f, 20f, kind, flags, 1000f, 400f);
                m.GunShare = gunShare;
                SnowRun(m, 0.25f, 0f, 500f, Fill(80, 0f), ref frame);
                return m;
            }

            TrailSnowModel full = Line(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights, 1f);
            RunUpkeep free = TrailSnowRules.Upkeep(full, true);
            full.BilledAtBuildings = true;
            RunUpkeep all = TrailSnowRules.Upkeep(full, true);
            full.GroomShare = 0.5f;
            RunUpkeep half = TrailSnowRules.Upkeep(full, true);
            full.GroomShare = 0f;
            RunUpkeep none = TrailSnowRules.Upkeep(full, true);
            full.GroomShare = float.NaN;
            RunUpkeep nan = TrailSnowRules.Upkeep(full, true);
            const float s = OperationsPrices.PerHaShare;
            Check(free.Grooming > 0f && free.Snowmaking > 0f && free.Lights > 0f && Near(all.Grooming, free.Grooming * s, 0.01f) && Near(all.Snowmaking, free.Snowmaking * s, 0.01f) &&
                  all.Lights == free.Lights && all.GroomedHa == free.GroomedHa, "TB-OP6", $"with the buildings a trail pays {all.Grooming:F0} + {all.Snowmaking:F0}, before {free.Grooming:F0} + {free.Snowmaking:F0}");
            Check(Near(half.Grooming, all.Grooming * 0.5f, 0.01f) && Near(half.GroomedHa, all.GroomedHa * 0.5f, 0.001f) && half.Snowmaking == all.Snowmaking && none.Grooming == 0f &&
                  none.GroomedHa == 0f && nan.Grooming == 0f && none.Lights == all.Lights, "TB-OP6", "the grooming bill does not follow the part really groomed");
            TrailSnowModel part = Line(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 0.5f), dry = Line(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 0f);
            part.BilledAtBuildings = dry.BilledAtBuildings = true;
            Check(Near(TrailSnowRules.Upkeep(part, true).Snowmaking, all.Snowmaking * 0.5f, all.Snowmaking * 0.02f) && TrailSnowRules.Upkeep(dry, true).Snowmaking == 0f, "TB-OP6",
                "the snowmaking bill does not follow the part really fed");
            TrailSnowModel track = Line(TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking, 1f);
            RunUpkeep before = TrailSnowRules.Upkeep(track, true);
            track.BilledAtBuildings = true;
            RunUpkeep after = TrailSnowRules.Upkeep(track, true);
            Check(before.Snowmaking > 0f && after.Grooming == before.Grooming && Near(after.Snowmaking, before.Snowmaking * s, 0.01f), "TB-OP6",
                "a cat track pays its grooming in full (it needs no shed) and the share of its snowmaking");

            foreach (bool shed in new[] { true, false })
            {
                float unit = shed ? OperationsPrices.GroomerUpkeep : OperationsPrices.PumpUpkeep;
                Check(OperationsPrices.UnitUpkeep(shed, 1, true) == 0f && OperationsPrices.UnitUpkeep(shed, 0, true) == 0f && OperationsPrices.UnitUpkeep(shed, 4, true) == 3f * unit &&
                      Near(OperationsPrices.UnitUpkeep(shed, 4, false), 0.3f * unit, 0.01f) && OperationsPrices.Sell(shed) > 0 && OperationsPrices.Sell(shed) < OperationsPrices.Buy(shed),
                      "TB-OP7", (shed ? "groomers" : "pumps") + ": the first is free, three more pay three, off a tenth");
            }
        }
    }
}
