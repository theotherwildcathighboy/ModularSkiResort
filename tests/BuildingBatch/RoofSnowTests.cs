// RoofSnowRules: the snow on our buildings' roofs (SkiRoofSnowSystem). Test groups:
// - RW1: the ground's depth to the cover. RW2: the step per pass. RW3: the game's own value wins when it is higher
// - RW4: a melt in a city below 0 degrees C. RW5: a warm city against deep snow on the mountain (the game's write rule, simulated)
// - RW6: the second value and the season dress. RW7: no prop rebuild from noise at the limit. RW8: summer writes nothing
// - RW9: the wiring in the source. RW10: a load without a measured ground or without another building. RW11: the lot. RW12: the plowed ground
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
            check(R.Next(10, 200, 0) == 11 && R.Next(200, 10, 0) == 199 && R.Next(50, 50, 0) == 50 && R.Next(50, -1, 1) == 50 &&
                  R.Next(50, -1, R.HoldPasses) == 50, "RW2", "one step up or down per pass; there, or unknown for a short time: no move");
            int passes = 0;
            for (int v = 0; v < 255; v = R.Next(v, 255, 0))
                passes++;
            check(passes * 256 / (262144 / 24.0) > 5.5 && passes * 256 / (262144 / 24.0) < 6.5, "RW2b", "bare to white takes about 6 hours of the game's day");
            // the player deletes all trails in winter: nothing measures the ground any more, and in summer the roof must not stay white
            var state = new RoofState { Snow = 200 };
            int kept = 0, gone = 0;
            RoofWrite kind = RoofWrite.None;
            for (int i = 1; i <= 400; i++)
            {
                RoofWrite now = state.Step(-1, true);
                kept += state.Snow == 200 ? 1 : 0;
                if (state.Snow == 0 && gone == 0)
                {
                    gone = i;
                    kind = now;
                }
            }
            check(kept == R.HoldPasses && gone == R.HoldPasses + 200 && kind == RoofWrite.Normal && state.Step(-1, true) == RoofWrite.None, "RW2c",
                  $"no measured ground: the cover holds {kept} passes, is gone after {gone}, and then the game's value stands alone");
            state = new RoofState { Snow = 100 };
            for (int i = 0; i < 200; i++)
                state.Step(i % 32 == 31 ? 100 : -1, true);
            check(state.Snow == 100, "RW2d", "short gaps between measurements never add up");

            // RW3
            check(R.Snow(200, 200, 60) == 200 && R.Snow(20, 20, 60) == 60 && R.Snow(3, 200, 60) == 60, "RW3",
                  "the higher of the game's value and ours; a new building does not jump to the city's value");

            // RW4: the city stays below 0, so the game never takes snow off; the ground under our building loses it
            var rnd = new Random(7);
            var roofValue = new Values();
            int roof = 0;
            for (int i = 0; i < 300; i++)
            {
                roof = R.Next(roof, 255, 0);
                roofValue.GameTick(-5f, 0f, rnd);
                roofValue.Write(0, 0, roof, RoofDress.Free);
            }
            check(roofValue.Snow == 255 && roofValue.Accumulated == 255, "RW4", "deep ground snow: white after 300 passes in a dry, cold city");
            for (int i = 0; i < 300; i++)
            {
                roof = R.Next(roof, 0, 0);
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
                roof = R.Next(roof, 255, 0);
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
                    roof = R.Next(roof, i / 12 % 2 == 0 ? 28 : 16, 0);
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
            check(!R.Touch(RoofWrite.None, 200, 0) && !R.Touch(RoofWrite.First, 20, 0) && R.Touch(RoofWrite.First, 200, 0) &&
                  R.Touch(RoofWrite.Normal, 0, 0), "RW8", "no snow of ours: no write; once after a load, old snow of ours comes off");
            state = new RoofState { Old = true };
            check(state.Step(0, true) == RoofWrite.First && state.Step(0, true) == RoofWrite.None, "RW8b", "bare ground after a load: one write, then none");
            state = new RoofState { Old = true };
            check(state.Step(180, true) == RoofWrite.Normal && state.Snow == 180, "RW8c", "snow on the ground after a load: the roof has it at once");

            // RW10: a load without a measured ground or without another building. The save's 200 sinks one step per pass and never jumps
            foreach (bool measured in new[] { false, true })
            {
                state = new RoofState { Old = true };
                int value = 200, jump = 0, writes = 0;
                for (int i = 0; i < 400; i++)
                {
                    RoofWrite w = state.Step(measured ? 0 : -1, !measured);
                    int city = measured ? -1 : 0, was = value;
                    if (R.Touch(w, value, city))
                    {
                        value = R.Snow(value, R.CityFor(value, city, w == RoofWrite.Slow), state.Snow);
                        writes++;
                    }
                    jump = Math.Max(jump, was - value);
                }
                check(value == 0 && jump == R.StepPerPass && writes == 255, "RW10",
                      (measured ? "no other building" : "no measured ground") + $" after a load: old snow of ours sinks to {value}, {jump} per pass, {writes} writes");
            }
            check(R.CityFor(200, -1, false) == 199 && R.CityFor(0, -1, false) == 0 && R.CityFor(200, 60, false) == 60 && R.CityFor(200, 60, true) == 199 &&
                  R.CityFor(40, 60, true) == 60, "RW10b", "no city value yet: at most one step down; a known one counts at once");
            check(R.Snow(200, R.CityFor(200, -1, false), 1) == 199, "RW10c", "the game whitened a lone building to 200: our first write does not take it to 1");

            // RW11: the lot, and nothing beside it
            var half = new Unity.Mathematics.float2(24f, 8f);
            var along = new Unity.Mathematics.float2(1f, 0f);
            var turned = new Unity.Mathematics.float2(0f, 1f);
            check(R.OnLot(new Unity.Mathematics.float2(20f, 5f), along, half) && !R.OnLot(new Unity.Mathematics.float2(5f, 20f), along, half) &&
                  R.OnLot(new Unity.Mathematics.float2(5f, 20f), turned, half) && !R.OnLot(new Unity.Mathematics.float2(20f, 5f), turned, half), "RW11",
                  "a texel beside the lot does not count, and the lot turns with the building");

            // RW12: a station with its ground among other sub-objects, and a building without one
            const int ground = 77;
            byte Left(int prefab, int plowed, byte value)
            {
                byte snow = value, accumulated = value;
                if (R.IsPlowed(prefab, plowed))
                    R.Plow(ref snow, ref accumulated);
                return Math.Max(snow, accumulated);
            }
            check(Left(ground, ground, 255) == 0 && Left(ground, ground, 0) == 0, "RW12", "both snow values of the ground object are cleared");
            check(Left(12, ground, 255) == 255 && Left(0, ground, 255) == 255, "RW12b", "the other sub-objects keep theirs");
            check(Left(ground, 0, 255) == 255 && Left(0, 0, 255) == 255, "RW12c", "without the ground prefab nothing is cleared");
            check(R.PlowedPrefab == SkiCatalog.Names.BusStation + "Ground", "RW12d", "the name of the station's ground object");

            // RW9
            string sys = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiRoofSnowSystem.cs"));
            string mod = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Mod.cs"));
            check(mod.Contains("UpdateAfter<SkiRoofSnowSystem, Game.Simulation.WetnessSystem>(SystemUpdatePhase.GameSimulation)") &&
                  sys.Contains("WetnessInterval = 256;") && sys.Contains("=> WetnessInterval;"), "RW9", "it runs right after the game's write, at the same interval");
            foreach (string set in new[] { "Station", "Lodge", "Depot", "School", "Patrol", "Operations", "Sign" })
                check(sys.Contains("Add(m_Catalog." + set + "PrefabSet);"), "RW9b", set + " prefabs get roof snow");
            check(sys.Contains("TrySampleLotDepthM(") && sys.Contains("m_City[0] = m_City[1] = -1;") && sys.Contains("if (snow.Length > 0)"), "RW9c",
                  "it reads the snow on the lot, and an empty sample keeps the last city value");
            check(sys.Contains("RoofSnowRules.Plow(ref s.m_SnowAmount, ref s.m_AccumulatedSnow);") && !sys.Contains("m_Wetness") &&
                  sys.IndexOf("m_Jobs = new PlowJob", StringComparison.Ordinal) > sys.IndexOf("m_Jobs = new ScanJob", StringComparison.Ordinal), "RW9d",
                  "the plowed ground is cleared with the list of the same pass, and its wetness stays the game's");
        }
    }
}
