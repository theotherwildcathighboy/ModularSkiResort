// When a trail is groomed (SnowcatWindow.TrailNow, TrailSnowRules.GroomDue), stepped over whole nights at the system's own step.
//   TB-GW1  never in the trail's own hours or in the last hour before the lifts open: the oracle is the hour of each stamp
//   TB-GW2  exactly one pass a night, lit and unlit, on maps from the equator to the polar circle and beyond, in every month
//   TB-GW3  the plan: every second and every fourth night still means that
//   TB-GW4  with the limits of the grooming sheds: one pass a night over the window, in a night longer than half a day too
//   TB-GW5  a saved stamp from the old rule (the first dark step) counts as tonight's: no second pass after a load

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const uint GwDay = 262144, GwStep = 512;

        private static List<double> GroomHours(TrailSnowModel m, bool lit, Daylight sun, int days, double fromHour = 0.0)
        {
            // hours since the first midnight of each pass over segment 20
            var hours = new List<double>();
            float[] deep = Fill(m.Count, 1.8f);
            uint midnight = 4 * GwDay;
            int last = m.GroomFrame[20];
            for (uint t = (uint)(fromHour / 24.0 * GwDay); t < days * GwDay; t += GwStep)
            {
                double hour = t % GwDay * 24.0 / GwDay;
                TrailSnowEnv e = SnowEnv(-6f, 500f, false, false, midnight + t, 512f / RunSnowRules.FramesPerGameHour);
                e.Night = SnowcatWindow.TrailNow(lit, hour, sun);
                e.NoonKnown = true;
                e.NoonFrame = SnowcatWindow.NoonFrame(e.Frame, hour);
                TrailSnowRules.Step(m, e, deep, null);
                if (m.GroomFrame[20] != last)
                    hours.Add(t * 24.0 / GwDay);
                last = m.GroomFrame[20];
            }
            return hours;
        }

        private static TrailSnowModel GroomLine(int flags = 0) => SnowLine(400f, 30f, TrailRules.TrailGroomed, flags, 1000f, 60f);

        private static int NightOfStamp(double h) => (int)Math.Floor((h - 12.0) / 24.0);

        private static void GroomNightTests()
        {
            int inHours = 0, wrongCount = 0, cases = 0;
            string first = "";
            foreach (double latitude in new[] { 0.0, 41.0, 47.0, 61.0, 66.0, 70.0, -45.0 })
                for (int month = 0; month < 12; month++)
                    foreach (bool lit in new[] { false, true })
                    {
                        Daylight sun = DaylightRules.OfGameDay(2026, month / 12.0, 12, latitude, 0.0);
                        List<double> at = GroomHours(GroomLine(lit ? TrailRules.FlagLights : 0), lit, sun, 4, 12.0);
                        // the trail's last guest hour, by hand: 22:00 with lights, else sunset, 22:00 at the latest; no day at all: noon
                        double close = lit ? 22.0 : sun.Sunset > Math.Max(sun.Sunrise, 9.0) ? Math.Max(12.0, Math.Min(22.0, sun.Sunset)) : 12.0;
                        foreach (double h in at)
                        {
                            double hour = h % 24.0;
                            if (hour >= 8.0 && hour < close + 0.5)
                                inHours++;
                        }
                        // four days from noon to midnight: the nights that begin on days 0 to 3
                        bool one = at.Count == 4 && at.Select(NightOfStamp).SequenceEqual(new[] { 0, 1, 2, 3 });
                        if (!one)
                        {
                            wrongCount++;
                            if (first == "")
                                first = $"latitude {latitude}, month {month + 1}, lit {lit}: {string.Join(" ", at.Select(h => h.ToString("F1")))}";
                        }
                        cases++;
                    }
            Check(inHours == 0, "TB-GW1", $"no trail is groomed while it is open or in the hour before the lifts open ({inHours} passes)");
            Check(cases == 168 && wrongCount == 0, "TB-GW2", $"one pass a night, every night ({wrongCount} of {cases} wrong; {first})");

            // December at 61 degrees north: the sun is down from about 15:00 to 9:00, 18 hours
            Daylight dec = DaylightRules.OfGameDay(2026, 11.0 / 12.0, 12, 61.0, 0.0);
            double unlit = GroomHours(GroomLine(), false, dec, 1, 12.0)[0], withLights = GroomHours(GroomLine(TrailRules.FlagLights), true, dec, 1, 12.0)[0];
            Check(Math.Abs(unlit - dec.Sunset - 0.5) < 0.06 && Math.Abs(withLights - 22.5) < 0.06, "TB-GW1",
                $"an unlit trail is groomed half an hour after sunset ({unlit:F2}, sunset {dec.Sunset:F2}), a lit one at 22:30 ({withLights:F2})");

            foreach ((int plan, int nights) in new[] { (1, 2), (2, 4) })
            {
                List<double> at = GroomHours(GroomLine(plan << 4), false, dec, 9, 12.0);
                Check(at.Count == (9 + nights - 1) / nights && at.Zip(at.Skip(1), (a, b) => b - a).All(d => Math.Abs(d - 24.0 * nights) < 0.1), "TB-GW3",
                    $"a plan of every {nights} nights holds ({string.Join(" ", at.Select(h => h.ToString("F1")))})");
            }
            Check(GroomHours(GroomLine(3 << 4), false, dec, 3, 12.0).Count == 0, "TB-GW3", "a plan of never grooms never");

            TrailSnowModel shed = GroomLine();
            shed.FreeTopUp = false;
            shed.GroomLimited = true;
            shed.GroomFromM = 100f;
            shed.GroomToM = 300f;
            List<double> passes = GroomHours(shed, false, dec, 4, 12.0);
            Check(passes.Count == 4 && passes.Select(NightOfStamp).Distinct().Count() == 4 && shed.GroomFrame[5] == 0, "TB-GW4",
                $"the sheds' window gets one pass in an 18 hour night ({string.Join(" ", passes.Select(h => h.ToString("F1")))})");

            TrailSnowModel old = GroomLine(TrailRules.FlagLights);
            for (int i = 0; i < old.Count; i++)
                old.GroomFrame[i] = (int)(4 * GwDay + GwDay * 16 / 24);   // 16:00, the first dark step of 1.1
            List<double> after = GroomHours(old, true, dec, 2, 17.0);
            Check(after.Count == 1 && Math.Abs(after[0] - 46.5) < 0.06, "TB-GW5", $"loaded at 17:00 it waits for the next night ({string.Join(" ", after.Select(h => h.ToString("F1")))})");
        }
    }
}
