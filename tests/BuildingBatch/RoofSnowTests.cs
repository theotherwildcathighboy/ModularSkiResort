// RoofSnowRules: the snow on our buildings' roofs (SkiRoofSnowSystem). Test groups:
// - RW1: the ground's depth to the cover. RW2: the step per pass. RW3: the game's own value wins when it is higher
// - RW4: a melt in a city below 0 degrees C. RW5: a warm city against deep snow on the mountain (the game's write rule, simulated)
// - RW6: the second value and the season dress. RW7: no prop rebuild from noise at the limit. RW8: summer writes nothing
// - RW9: the wiring in the source
// The game's write rule is a copy of WetnessSystem.cs:75-80 and :160-190 (1.7.0f1).

using System;
using System.IO;
using D = SkiResortMod.Systems.SeasonDressRules;
using R = SkiResortMod.Systems.RoofSnowRules;
using SkiResortMod.Systems;

namespace BuildingBatch
{
    internal static class RoofSnowTests
    {
        /// <summary>One building's two values, moved by the game's own rule.</summary>
        private struct Values
        {
            public int Snow, Accumulated;

            public void GameTick(float temperature, float precipitation, Random random)
            {
                bool warm = temperature > 0f;
                Snow = Step(Snow, warm ? 0f : 1f, warm ? 0f : precipitation * 0.05f, warm ? temperature * 0.01f : 0f, random);
                Accumulated = Step(Accumulated, warm ? 0f : 1f, warm ? 0f : precipitation * 0.005f, warm ? temperature * 0.001f : 0f, random);
            }

            private static int Step(int value, float target, float up, float down, Random random)
            {
                double d = Math.Max(-Math.Min(1f, down), Math.Min(Math.Min(1f, up), target - value / 255.0)) * (0.8 + 0.2 * random.NextDouble());
                return Math.Max(0, Math.Min(255, value + (int)Math.Floor(d * 255.0 + random.NextDouble())));
            }

            public void Write(int citySnow, int cityAccumulated, int roof, RoofDress dress)
            {
                Snow = R.Snow(Snow, citySnow, roof);
                Accumulated = R.Accumulated(Accumulated, cityAccumulated, roof, dress);
            }
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            // RW1
            check(R.Cover(float.NaN) == -1 && R.Cover(float.PositiveInfinity) == -1, "RW1", "an unknown depth is not a bare ground");
            check(R.Cover(0f) == 0 && R.Cover(0.01f) == 0 && R.Cover(0.03f) > 0, "RW1b", "bare under 2 cm, a first dusting above");
            check(R.Cover(0.5f) == 255 && R.Cover(8f) == 255, "RW1c", "fully white from 0.5 m");
            bool rises = true;
            for (int cm = 1; cm <= 60; cm++)
                rises &= R.Cover(cm / 100f) >= R.Cover((cm - 1) / 100f);
            check(rises && R.Cover(0.14f) == 128, "RW1d", "never less snow on deeper ground; half white at 0.14 m");

            // RW2
            check(R.Next(10, 200) == 11 && R.Next(200, 10) == 199 && R.Next(50, 50) == 50 && R.Next(50, -1) == 50, "RW2",
                  "one step up or down per pass; there or unknown: no move");
            int passes = 0;
            for (int v = 0; v < 255; v = R.Next(v, 255))
                passes++;
            check(passes * 256 / (262144 / 24.0) > 5.5 && passes * 256 / (262144 / 24.0) < 6.5, "RW2b", "bare to white takes about 6 hours of the game's day");

            // RW3
            check(R.Snow(200, 200, 60) == 200 && R.Snow(20, 20, 60) == 60 && R.Snow(3, 200, 60) == 60, "RW3",
                  "the higher of the game's value and ours; a new building does not jump to the city's value");

            // RW4: the city stays below 0, so the game never takes snow off; the ground under our building loses it
            var rnd = new Random(7);
            var roofValue = new Values();
            int roof = 0;
            for (int i = 0; i < 300; i++)
            {
                roof = R.Next(roof, 255);
                roofValue.GameTick(-5f, 0f, rnd);
                roofValue.Write(0, 0, roof, RoofDress.Free);
            }
            check(roofValue.Snow == 255 && roofValue.Accumulated == 255, "RW4", "deep ground snow: white after 300 passes in a dry, cold city");
            for (int i = 0; i < 300; i++)
            {
                roof = R.Next(roof, 0);
                roofValue.GameTick(-5f, 0f, rnd);
                roofValue.Write(0, 0, roof, RoofDress.Free);
            }
            check(roofValue.Snow == 0 && roofValue.Accumulated == 0, "RW4b", "the ground lost its snow: bare again, although the city never thaws");

            // RW5: +10 C in the city, deep snow at the building
            roofValue = new Values();
            roof = 0;
            bool steady = true;
            int last = 0;
            for (int i = 0; i < 400; i++)
            {
                roof = R.Next(roof, 255);
                roofValue.GameTick(10f, 0.5f, rnd);
                roofValue.Write(0, 0, roof, RoofDress.Free);
                steady &= roofValue.Snow >= last && roofValue.Snow == roof;
                last = roofValue.Snow;
            }
            check(steady && last == 255, "RW5", "a warm city takes nothing off that a write does not put back in the same tick");

            // RW6
            check(R.Accumulated(30, 0, 0, RoofDress.Held) == D.HoldSnow && R.Accumulated(30, 0, 5, RoofDress.Held) == D.HoldSnow &&
                  R.Accumulated(30, 0, 200, RoofDress.Held) == 200, "RW6", "in season: never under the held value, and more with more snow");
            check(R.Accumulated(30, 0, 5, RoofDress.Waiting) == 30 && R.Accumulated(0, 0, 200, RoofDress.Waiting) == 0, "RW6b",
                  "season not known yet: the value stays");
            bool agree = true;
            for (int current = 0; current < 256; current += 5)
                for (int city = 0; city < 256; city += 5)
                    for (int r = 0; r < 256; r += 5)
                    {
                        int v = R.Accumulated(current, city, r, RoofDress.Held);
                        agree &= D.Held(v, out bool turnsOn) == v && !turnsOn;
                    }
            check(agree, "RW6c", "in season the season dress finds nothing to raise after any write");

            // RW7: the cover swings between 16 and 28, around the game's limit, while the city snows or thaws: the Snow flag stays as it is
            foreach (float temperature in new[] { -3f, 12f })
            foreach (bool snowy in new[] { false, true })
            {
                roof = snowy ? 40 : 16;
                roofValue = new Values { Snow = roof, Accumulated = snowy ? 40 : R.BareMax };
                int changes = 0;
                bool flag = snowy;
                for (int i = 0; i < 2000; i++)
                {
                    roof = R.Next(roof, i / 12 % 2 == 0 ? 28 : 16);
                    roofValue.GameTick(temperature, temperature < 0f ? 1f : 0f, rnd);
                    if (D.SnowFlagOn(roofValue.Accumulated) != flag)
                        changes += 1000;   // the game itself crossed the limit: it would rebuild the props by its own event
                    roofValue.Write(0, 0, roof, RoofDress.Free);
                    if (D.SnowFlagOn(roofValue.Accumulated) != flag)
                    {
                        flag = !flag;
                        changes++;
                    }
                }
                check(changes == 0, "RW7", $"a {(snowy ? "snowy" : "bare")} roof swings around the limit at {temperature} C: no flag change, no rebuild ({changes})");
            }
            int on = 0, off = 0, acc = 0;
            for (int r = 0; r <= 60; r++)
            {
                acc = R.Accumulated(acc, 0, r, RoofDress.Free);
                if (on == 0 && D.SnowFlagOn(acc))
                    on = r;
            }
            for (int r = 60; r >= 0; r--)
            {
                acc = R.Accumulated(acc, 0, r, RoofDress.Free);
                if (off == 0 && !D.SnowFlagOn(acc))
                    off = r;
            }
            check(on == D.HoldSnow && off == D.GameSnowLimit - 1, "RW7b", $"snowy from {on}, bare again at {off}: a wide gap between the two");
            check(R.BareMax + 2 < D.GameSnowLimit, "RW7c", "one tick of the game's snowfall does not reach the limit from a bare roof");

            // RW8
            check(!R.Touch(false, false, 0, 0) && !R.Touch(false, false, 200, 0) && !R.Touch(false, true, 20, 0) && R.Touch(false, true, 200, 0) &&
                  R.Touch(true, false, 0, 0), "RW8", "no snow of ours: no write; once after a load, old snow of ours comes off");

            // RW9
            string sys = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiRoofSnowSystem.cs"));
            string mod = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Mod.cs"));
            check(mod.Contains("UpdateAfter<SkiRoofSnowSystem, Game.Simulation.WetnessSystem>(SystemUpdatePhase.GameSimulation)") &&
                  sys.Contains("WetnessInterval = 256;") && sys.Contains("=> WetnessInterval;"), "RW9", "it runs right after the game's write, at the same interval");
            foreach (string set in new[] { "Station", "Lodge", "Depot", "School", "Patrol", "Operations", "Sign" })
                check(sys.Contains("Add(m_Catalog." + set + "PrefabSet);"), "RW9b", set + " prefabs get roof snow");
        }
    }
}
