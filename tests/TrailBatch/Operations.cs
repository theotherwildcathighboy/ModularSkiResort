// TB-OP: when the grooming shed and the pump house are needed, and the number of a night (OperationsRules.cs).
//   TB-OP1 an older city is free in the season it is loaded in, loaded on any date, and needs the buildings from the next open season on,
//          for good; saved and loaded again in between changes nothing. TB-OP2 a new city needs them from its first day.
//   TB-OP3 one night has one number from noon to noon, over midnight and the New Year, and the next night the next number.
//   TB-OP5 a trail the player closed asks for no groomer; opened again it does. A natural trail and a cat track never do.
//   TB-OP4 a trail is under its bar while it is closed and too little of it is covered; an unknown share counts as not covered.

using System;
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
        }
    }
}
