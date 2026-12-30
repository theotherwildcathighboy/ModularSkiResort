// The season rules of the trail snow (TrailSnowEnv.Seasons; TrailSnowRules.PackThawM / GroomedPackM / GunWeatherOk / GatedState /
// CrossedMorningCheck, SnowGunPlumeRules.InOpenSeason, HubRules.Status in the summer mode).
//   TB-R125-1a..f  the pure rules: the pack thaws by degree hours (the sun term), grooming packs the natural snow, the guns' weather,
//                  the morning check crossing (the midnight roll, no check on a first pass or a jump), the gated state (opens only at a
//                  check in the open season after the hold, closes at a check or in daylight with the snow gone), the open season around a
//                  December winter
//   TB-R125-2a..g  a Corwen year (fixtures/climate/CorwenMeasuredClimate.csv) on a groomed snowmaking trail, the season rules against the
//                  1.1.0 rules: no opening before November, every opening at a full hour from 07:00 to 12:00, every keep-bar close at the morning check, no close in the dark, no guns by day
//                  above freezing or in rain, the spring close no earlier, the thaw through a daylight window, the aspects closing apart
//   TB-R125-3      the header in the summer mode reads Closed (never "Open · Thawing" beside "Only trams are open in summer")

using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void SnowSeasonTests()
        {
            R125Pure();
            R125Year();
            R125Header();
            R254Season();
            R338LastNight();
            R349Openings();
            R349Edits();
        }

        // TB-R254: the area's season (OffSeasonRules.Step with StaysInSeason) on real dates, one game day per month, as OffSeasonStaffSystem runs
        // it: a resort that opens in early November and loses every trail stays in season to June; a save loaded in between too
        private static void R254Season()
        {
            const string W = "TB-R254";
            float ws = 11f / 12f, we = 14f / 12f;
            int Key(double t) => SnowGunPlumeRules.OpenSeasonKey((int)Math.Floor(t), (float)(t - Math.Floor(t)), ws);
            bool InSeason(double t) => SnowGunPlumeRules.InOpenSeason("SeasonAutumn", (float)(t - Math.Floor(t)), ws, we);
            // one key per window: the same from November 1 over the New Year to the next October 31, for every climate's winter start
            foreach (float start in new[] { 11f / 12f, 10.5f / 12f, 0.5f, 1f / 12f, 0f })
            {
                double open = 2026.0 + start - 1.0 / 12.0;
                int k = SnowGunPlumeRules.OpenSeasonKey((int)Math.Floor(open), (float)(open - Math.Floor(open)), start);
                for (int i = 1; i < 120; i++)
                {
                    double t = open + i / 120.0;
                    int now = SnowGunPlumeRules.OpenSeasonKey((int)Math.Floor(t), (float)(t - Math.Floor(t)), start);
                    Check(now == k, W, FormattableString.Invariant($"winter start {start:0.000}: key {now} at {t:0.000}, {k} at the opening {open:0.000}"));
                }
                double next = open + 1.0;
                Check(SnowGunPlumeRules.OpenSeasonKey((int)Math.Floor(next), (float)(next - Math.Floor(next)), start) == k + 1, W, "the next season has the same key");
            }
            // the replay: closed before, open November 3 to 9 (a cold week), closed from then on
            const double day = 262144.0;
            var s = default(OffSeasonState);
            int opened = OffSeasonRules.NeverOpened;
            double origin = 2026.0 + 9.0 / 12.0, onAt = -1, offAt = -1;
            double openFrom = 2026.0 + (10.0 + 2.0 / 30.0) / 12.0, openTo = 2026.0 + (10.0 + 9.0 / 30.0) / 12.0;
            int flips = 0;
            for (uint f = 0; f < 12u * 262144u; f += 256u)
            {
                double t = origin + f / day / 12.0;
                bool noRun = !(t >= openFrom && t < openTo), was = s.Off, known = s.Known;
                bool stays = OffSeasonRules.StaysInSeason(InSeason(t), opened, Key(t));
                OffSeasonRules.Step(ref s, noRun, f, stays);
                if (OffSeasonRules.MarksOpened(s, noRun, InSeason(t)))
                    opened = Key(t);
                if (known && was != s.Off)
                {
                    flips++;
                    if (!s.Off) onAt = t; else offAt = t;
                }
                // the November checkpoint and any later one: the first look after a load, from the saved key
                if (f % (262144u / 8u) == 0u && onAt > 0)
                {
                    var loaded = default(OffSeasonState);
                    OffSeasonRules.Step(ref loaded, noRun, f, OffSeasonRules.StaysInSeason(InSeason(t), opened, Key(t)));
                    Check(loaded.Off == s.Off, W, FormattableString.Invariant($"a save at {t:0.000} loads off-season {loaded.Off}, the running game says {s.Off}"));
                }
            }
            double june = 2027.0 + 5.0 / 12.0;
            Check(flips == 2 && onAt > openFrom && onAt < openTo && Math.Abs(offAt - june) < 0.002, W, FormattableString.Invariant(
                  $"opened early in November, bare since: in season at {onAt:0.000}, off at {offAt:0.000} (June 1 is {june:0.000}), {flips} changes"));
        }

        // TB-R125-1
        private static void R125Pure()
        {
            float d = TrailSnowRules.PackThawPerDegreeHourM;
            Check(Near(TrailSnowRules.PackThawM(2f, 4f, 0f, 1f), 4f * d, 1e-6f) && TrailSnowRules.PackThawM(2f, 0f, 0f, 5f) == 0f &&
                  TrailSnowRules.PackThawM(2f, -3f, 0f, 5f) == 0f && TrailSnowRules.PackThawM(0.01f, 20f, 0f, 6f) == 0.01f &&
                  TrailSnowRules.PackThawM(float.NaN, 5f, 0f, 1f) == 0f && TrailSnowRules.PackThawM(1f, float.NaN, 0f, 1f) == 0f, "TB-R125-1a",
                  "PackThawM: degree hours, nothing at or under freezing, at most the depth, NaN safe");
            float hours2m = 2f / (4f * d);
            Check(hours2m >= 36f && hours2m <= 72f, "TB-R125-1a", $"a 2 m pack at +4 C lasts {hours2m:F0} game hours (about two game days)");
            Check(TrailSnowRules.GroomedPackM(0.3f, 1.2f, 2f) == 1.2f && TrailSnowRules.GroomedPackM(1.5f, 0.4f, 2f) == 1.5f &&
                  TrailSnowRules.GroomedPackM(0.2f, 3.5f, 2f) == 2f && TrailSnowRules.GroomedPackM(2.4f, 3f, 2f) == 2.4f &&
                  TrailSnowRules.GroomedPackM(float.NaN, float.NaN, 2f) == 0f, "TB-R125-1b",
                  "GroomedPackM: the larger of the pack and the natural snow, the natural capped at the gun stop depth");
            Check(TrailSnowRules.GunWeatherOk(-5f, 0f, false, false) && TrailSnowRules.GunWeatherOk(2.5f, 0f, false, false) &&
                  !TrailSnowRules.GunWeatherOk(2.5f, 0f, true, false) && TrailSnowRules.GunWeatherOk(-1f, 0f, true, false) &&
                  !TrailSnowRules.GunWeatherOk(1f, 0f, false, true) && TrailSnowRules.GunWeatherOk(-1f, 0f, false, true), "TB-R125-1c",
                  "GunWeatherOk: night up to the margin, day only at freezing, never in rain above freezing (snowing is fine)");
            // the hub's reason: guns that the weather holds are not "deep enough"
            TrailSnowModel held0 = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 60f);
            TrailSnowEnv wet = SnowEnv(2f, 1000f, false, true, 1000u);
            wet.Seasons = wet.Raining = true;
            TrailSnowRules.Step(held0, wet, Fill(held0.Count, 0.1f), null);
            bool rainHolds = held0.ColdAreaM2 > 0f && !TrailSnowRules.AnyMaking(held0) && !TrailSnowRules.GunsFilled(held0);
            TrailSnowEnv cold = SnowEnv(-6f, 1000f, false, true, 2000u);
            cold.Seasons = true;
            TrailSnowModel full = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 60f);
            for (int i = 0; i < full.Count; i++)
                full.Made[i] = 2.2f;
            TrailSnowRules.Step(full, cold, Fill(full.Count, 2.2f), null);
            // a tall trail, its top in the frost under a full pack and its foot bare in mild air
            TrailSnowModel tall = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1900f, 900f);
            TrailSnowEnv split = SnowEnv(6f, 1000f, false, true, 3000u);
            split.Seasons = true;
            var foot = Fill(tall.Count, 0f);
            for (int i = 0; i < tall.Count; i++)
                if (TrailSnowRules.AirAt(tall, i, split) <= RunSnowRules.DefaultSnowmakingMarginC)
                    tall.Made[i] = foot[i] = 2.2f;
            TrailSnowRules.Step(tall, split, foot, null);
            bool footShort = tall.ColdAreaM2 > 0f && foot.Any(x => x == 0f) && !TrailSnowRules.AnyMaking(tall) && !TrailSnowRules.GunsFilled(tall);
            Check(footShort, "TB-R125-1f", $"a full top over a bare warm foot is not deep enough ({tall.ColdAreaM2:F0} m2 cold, short {tall.WarmShort})");
            bool warmNever = !TrailSnowRules.GunsFilled(new TrailSnowModel(1));
            Check(rainHolds && TrailSnowRules.GunsFilled(full) && !TrailSnowRules.AnyMaking(full) && warmNever, "TB-R125-1f",
                  $"GunsFilled: false on 10 cm in the rain at +2 C ({held0.ColdAreaM2:F0} m2 cold), true on a full pack in the frost");
            Check(TrailSnowRules.CrossedMorningCheck(6.9, 7.0, 0.1f) && TrailSnowRules.CrossedMorningCheck(23.5, 7.5, 8f) &&
                  !TrailSnowRules.CrossedMorningCheck(7.0, 7.4, 0.4f) && !TrailSnowRules.CrossedMorningCheck(6.0, 6.9, 0.9f) &&
                  !TrailSnowRules.CrossedMorningCheck(double.NaN, 7.5, 0f) && !TrailSnowRules.CrossedMorningCheck(6.0, 8.0, 26f) &&
                  TrailSnowRules.CrossedMorningCheck(8.0, 7.2, 23.2f) && !TrailSnowRules.CrossedMorningCheck(8.0, 6.5, 22.5f), "TB-R125-1d",
                  "CrossedMorningCheck: the 07:00 crossing, across midnight too; none on a first pass, a jump over a day, or no crossing");
            // the gated state
            float held = 0f;
            float early = TrailSnowRules.OpenHoldHours - 1f;
            RunSnowState s = TrailSnowRules.GatedState(RunSnowState.Closed, 0.9f, ref held, early, true, true);
            bool earlyHeld = s == RunSnowState.Closed && Near(held, early, 1e-4f);
            s = TrailSnowRules.GatedState(RunSnowState.Closed, 0.9f, ref held, 2f, false, true);
            bool noCheck = s == RunSnowState.Closed && Near(held, early + 2f, 1e-4f);
            RunSnowState offSeason = TrailSnowRules.GatedState(RunSnowState.Closed, 0.9f, ref held, 0.1f, true, false);
            held = TrailSnowRules.OpenHoldHours + 1f;
            s = TrailSnowRules.GatedState(RunSnowState.Closed, 0.9f, ref held, 0.1f, true, true);
            float held2 = 20f;
            RunSnowState dip = TrailSnowRules.GatedState(RunSnowState.Closed, 0.5f, ref held2, 0.1f, false, true);
            Check(earlyHeld && noCheck && offSeason == RunSnowState.Closed && s == RunSnowState.Open && dip == RunSnowState.Closed && held2 == 0f,
                  "TB-R125-1e", "a closed trail opens only at a morning check, in the open season, after OpenHoldHours at the bar; a dip resets the hold");
            float h0 = 0f;
            Check(TrailSnowRules.GatedState(RunSnowState.Open, 0.3f, ref h0, 0.1f, false, true) == RunSnowState.Open &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 0.3f, ref h0, 0.1f, true, true) == RunSnowState.Closed &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 0.1f, ref h0, 0.1f, false, true) == RunSnowState.Closed &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 0.3f, ref h0, 0.1f, true, false) == RunSnowState.Closed &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 0.5f, ref h0, 0.1f, true, false) == RunSnowState.Open &&
                  TrailSnowRules.GatedState(RunSnowState.Open, float.NaN, ref h0, 0.1f, false, true) == RunSnowState.Open &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 0.1f, ref h0, 0.1f, false, true, false) == RunSnowState.Open &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 0.1f, ref h0, 0.1f, true, true, false) == RunSnowState.Closed, "TB-R125-1e",
                  "an open trail closes at a morning check under the keep bar or under HardCloseShare at once in daylight (in the dark at the next check); out of season it stays open on snow");
            Check(TrailSnowRules.GatedState(RunSnowState.Unknown, 0.9f, ref h0, 0f, false, true) == RunSnowState.Open &&
                  TrailSnowRules.GatedState(RunSnowState.Unknown, 0.9f, ref h0, 0f, false, false) == RunSnowState.Closed &&
                  TrailSnowRules.GatedState(RunSnowState.Unknown, 0.2f, ref h0, 0f, false, true) == RunSnowState.Closed, "TB-R125-1e",
                  "Unknown: the share decides at once, never open out of the open season");
            // outside the player's own months: an open trail closes from midnight to the morning check, with any snow, and nothing opens
            float h1 = 9f;
            Check(TrailSnowRules.SeasonEnds(true, false, 0.0) && TrailSnowRules.SeasonEnds(true, false, 6.9) && TrailSnowRules.SeasonEnds(true, true, 7.1) &&
                  !TrailSnowRules.SeasonEnds(true, false, 7.1) && !TrailSnowRules.SeasonEnds(true, false, 23.9) && !TrailSnowRules.SeasonEnds(false, true, 3.0) &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 1f, ref h1, 0.1f, true, false, true) == RunSnowState.Open &&
                  TrailSnowRules.GatedState(RunSnowState.Open, 1f, ref h1, 0.1f, false, false, false, true) == RunSnowState.Closed && h1 == 0f &&
                  TrailSnowRules.GatedState(RunSnowState.Unknown, 1f, ref h1, 0f, false, false, true, true) == RunSnowState.Closed &&
                  TrailSnowRules.GatedState(RunSnowState.Closed, 1f, ref h1, 9f, true, false, true, true) == RunSnowState.Closed &&
                  RunSnowRules.SeasonGate(RunSnowState.Open, RunSnowState.Open, false, true) == RunSnowState.Closed &&
                  RunSnowRules.SeasonGate(RunSnowState.Open, RunSnowState.Open, false) == RunSnowState.Open &&
                  RunSnowRules.SeasonGate(RunSnowState.Closed, RunSnowState.Open, false) == RunSnowState.Closed, "TB-R330-1",
                  "a trail stays open after the player's last month, closes by day, or closes with the automatic dates while its snow holds");
            Check(TrailSnowRules.PassedMorningCheck(6.9, 7.1, 0.2) && !TrailSnowRules.PassedMorningCheck(7.1, 9.0, 1.9) && TrailSnowRules.PassedMorningCheck(20.0, 7.5, 11.5) &&
                  TrailSnowRules.PassedMorningCheck(9.0, 10.0, 25.0) && !TrailSnowRules.PassedMorningCheck(double.NaN, 7.5, 1.0), "TB-R330-1",
                  "a bowl or a 1.0 run misses a morning check between two reads, or sees one that was not there");
            // the open season around a December to February winter (normalized: winter 11/12 to 14/12)
            float ws = 11f / 12f, we = 14f / 12f;
            bool Open(float month) => SnowGunPlumeRules.InOpenSeason("SeasonAutumn", (month - 1f) / 12f + 0.01f, ws, we);
            Check(!Open(9) && !Open(10) && Open(11) && Open(12) && Open(1) && Open(3) && Open(5) && !Open(6) && !Open(8) &&
                  SnowGunPlumeRules.InOpenSeason("SeasonWinter", 0.95f, ws, we) && !SnowGunPlumeRules.InOpenSeason("SeasonWinter", 0.6f, ws, we) &&
                  !SnowGunPlumeRules.InOpenSeason("SeasonSummer", 0.95f, ws, we),
                  "TB-R125-1f", "the open season: November to May on a December winter; the winter name does not open out of the window (r132), a summer name never opens");
            Check(SnowGunPlumeRules.InGunSeason("SeasonAutumn", 9f / 12f + 0.01f, ws, we) && !Open(10), "TB-R125-1f",
                  "October: the guns build the base, no trail opens yet");
        }

        /// <summary>A closed natural trail at -5 C from <paramref name="from"/> (game hour), passes of a quarter hour, <paramref name="hours"/> long. The snow
        /// map holds <paramref name="before"/> m and from <paramref name="snowAt"/> on <paramref name="after"/> m, less what the air of
        /// <paramref name="airAt"/> melts. As after a load the first pass has no snow read. <paramref name="edit"/> may lay the trail again before each pass. The hours it opened
        /// and closed at, -1 = never.</summary>
        private static (double Open, double Close) R349Run(double from, double hours, bool loaded, float before, double snowAt, float after,
            Func<double, float> airAt = null, bool openSeason = true, float made = 0f,
            Func<double, TrailSnowModel, TrailSnowModel> edit = null)
        {
            const float dt = 0.25f;
            airAt = airAt ?? (h => -5f);
            TrailSnowModel m = SnowLine(500f, 30f, TrailRules.TrailNatural, 0, 300f, 100f);
            for (int i = 0; i < m.Count; i++)
                m.Made[i] = made;
            m.State = RunSnowState.Closed;
            TrailSnowRules.LoadMeasure(m, true, loaded);
            float[] raw = Fill(m.Count, before), ahead = new float[14];
            RunSnowRules.PackParams p = RunSnowRules.PackParams.Default;
            double last = double.NaN, open = -1, close = -1;
            uint frame = 1000;
            for (int k = 0; k * dt <= hours; k++)
            {
                double t = from + k * dt, hour = t % 24.0;
                float air = airAt(t);
                if (t >= snowAt && t - dt < snowAt)
                    raw = Fill(m.Count, after);
                for (int i = 0; i < raw.Length; i++)
                    raw[i] = math.max(0f, raw[i] - RunSnowRules.PackMeltM(p, raw[i], air, dt));
                frame += (uint)(dt * RunSnowRules.FramesPerGameHour);
                TrailSnowEnv e = SnowEnv(air, 0f, hour >= 7.0 && hour < 17.0, false, frame, k == 0 ? 0f : dt);
                e.LapsePerM = 0f;
                e.GunSeason = false;
                e.Seasons = true;
                e.OpenSeason = openSeason;
                e.SnapshotKnown = k > 0;
                e.SnapshotFrame = frame;
                e.MorningCheck = TrailSnowRules.CrossedMorningCheck(last, hour, e.DtHours);
                e.OpenCheck = TrailSnowRules.CrossedOpenCheck(last, hour, e.DtHours);
                e.AirAheadC = ahead;
                for (e.AirAhead = 0; e.AirAhead < ahead.Length && hour + e.AirAhead <= TrailSnowRules.DayEndHour; e.AirAhead++)
                    ahead[e.AirAhead] = airAt(t + e.AirAhead);
                last = hour;
                RunSnowState was = m.State;
                if (edit != null)
                {
                    m = edit(t, m);
                    raw = Fill(m.Count, raw[0]);
                }
                TrailSnowRules.Step(m, e, k > 0 ? raw : null, null);
                if (was == RunSnowState.Closed && m.State == RunSnowState.Open && open < 0)
                    open = t;
                if (was == RunSnowState.Open && m.State == RunSnowState.Closed && close < 0)
                    close = t;
            }
            return (open, close);
        }

        // TB-R349: a closed trail opens at 07:00 or a later full hour up to 12:00, and a load does not cost it the morning
        private static void R349Openings()
        {
            const string W = "TB-R349";
            string At(double h) => h < 0 ? "never" : FormattableString.Invariant($"{h:0.00} h");
            // a load with the bar met: the next opening hour, whatever the hour of the load
            foreach ((double load, double opens) in new[] { (2.0, 7.0), (6.0, 7.0), (8.0, 9.0), (11.5, 12.0), (13.0, 31.0), (23.0, 31.0) })
            {
                double open = R349Run(load, 40.0, true, 2.2f, -1, 0f).Open;
                Check(open == opens, W, $"loaded at {load} with the snow on it: opens at {At(open)}, expected {At(opens)}");
            }
            Check(R349Run(6.5, 40.0, false, 2.2f, -1, 0f).Open == 31.0, W, "a trail that was not loaded has to hold its bar 6 hours");
            Check(R349Run(6.0, 40.0, true, 0.1f, 8.0, 2.2f).Open == 31.0, W, "loaded with too little snow: snow that falls later holds its 6 hours");
            Check(R349Run(6.0, 40.0, true, 0.1f, -1, 0f).Open < 0, W, "loaded with too little snow: closed");
            // snow at every quarter hour of a day: the first full hour of the morning after 6 hours, never by night
            for (double at = 0.25; at < 24.0; at += 0.25)
            {
                double due = Math.Ceiling(Math.Max(7.0, at + TrailSnowRules.OpenHoldHours - 0.25)), expected = due <= TrailSnowRules.OpenLastHour ? due : 31.0;
                (double open, double close) = R349Run(0.0, 60.0, false, 0.1f, at, 2.2f);
                if (open != expected || close >= 0)
                    Check(false, W, $"snow at {at}: opens at {At(open)}, closes at {At(close)}, expected {At(expected)} and never");
            }
            Check(R349Run(0.0, 40.0, false, 0.1f, 3.0, 2.2f).Open == 9.0 && R349Run(0.0, 40.0, false, 0.1f, 8.0, 2.2f).Open == 31.0, W, "snow at 03:00 opens at 09:00, snow at 08:00 the next day");
            Check(R349Run(0.0, 60.0, false, 0.1f, 3.0, 2.2f, null, false).Open < 0 && R349Run(6.0, 60.0, true, 2.2f, -1, 0f, null, false).Open < 0, W, "out of the open season nothing opens");
            // no opening for a few hours: a warm afternoon melts loose snow, a deep pack holds it
            float Thaw(double h) => h % 24.0 >= 12.0 && h % 24.0 < 18.0 ? 4f : -5f;
            for (double at = 1.5; at <= 6.0; at += 0.25)
            {
                double open = R349Run(0.0, 24.0, false, 0.1f, at, 1.7f, Thaw).Open;
                Check(open < 0, W, $"snow at {at} that is gone by 18:00: opens at {At(open)}");
            }
            (double packOpen, double packClose) = R349Run(8.0, 16.0, true, 0f, -1, 0f, Thaw, true, 1.5f);
            Check(packOpen == 9.0 && packClose < 0, W, $"a 1.5 m pack on a warm afternoon: opens at {At(packOpen)}, closes at {At(packClose)}");
            // the hours themselves
            Check(TrailSnowRules.CrossedOpenCheck(6.9, 7.0, 0.1f) && TrailSnowRules.CrossedOpenCheck(9.95, 10.02, 0.07f) && TrailSnowRules.CrossedOpenCheck(11.9, 12.1, 0.2f) &&
                  TrailSnowRules.CrossedOpenCheck(23.0, 7.5, 8.5f) && !TrailSnowRules.CrossedOpenCheck(10.02, 10.5, 0.48f) && !TrailSnowRules.CrossedOpenCheck(12.0, 12.1, 0.1f) &&
                  !TrailSnowRules.CrossedOpenCheck(12.9, 13.0, 0.1f) && !TrailSnowRules.CrossedOpenCheck(11.9, 13.5, 1.6f) && !TrailSnowRules.CrossedOpenCheck(5.9, 6.1, 0.2f) &&
                  !TrailSnowRules.CrossedOpenCheck(23.9, 0.1, 0.2f) && !TrailSnowRules.CrossedOpenCheck(double.NaN, 9.0, 0f) && !TrailSnowRules.CrossedOpenCheck(9.0, 9.0, 24f), W,
                  "CrossedOpenCheck: each full hour from 07:00 to 12:00 once");
        }

        // TB-R349: an edit, a split or a join neither opens nor closes a trail, and it does not cost the hours at the open bar
        private static void R349Edits()
        {
            const string W = "TB-R349";
            string At(double h) => h < 0 ? "never" : FormattableString.Invariant($"{h:0.00} h");
            TrailSnowModel Edited(TrailSnowModel have, float lengthM = 520f)
            {
                TrailSnowModel m = SnowLine(lengthM, 30f, TrailRules.TrailNatural, 0, 300f, 100f);
                TrailSnowRules.EditMeasure(m, have, true);   // TrailSnowSystem.Build's edit
                return m;
            }
            Func<double, TrailSnowModel, TrailSnowModel> EditAt(double hour) => (t, m) => t == hour ? Edited(m) : m;
            (string What, bool Loaded, double From, double SnowAt, double Edit, bool Season, double Opens)[] cases =
            {
                ("edited at 02:00", false, 0.0, 0.25, 2.0, true, 7.0),
                ("edited at 08:00", false, 0.0, 3.0, 8.0, true, 9.0),
                ("edited at 10:00", false, 0.0, 5.0, 10.0, true, 11.0),
                ("edited at 14:00", false, 0.0, 8.0, 14.0, true, 31.0),
                ("edited after the season", false, 0.0, 0.25, 10.0, false, -1.0),
                ("edited at 02:00 after the season", false, 0.0, 0.25, 2.0, false, -1.0),
                ("edited right after a load", true, 6.0, 6.0, 6.0, true, 7.0),
            };
            foreach (var c in cases)
            {
                double open = R349Run(c.From, 40.0, c.Loaded, 0.1f, c.SnowAt, 2.2f, null, c.Season, 0f, EditAt(c.Edit)).Open;
                Check(open == c.Opens, W, $"{c.What}: opens at {At(open)}, expected {At(c.Opens)}");
            }
            Check(R349Run(0.0, 40.0, false, 0.1f, 3.0, 2.2f, null, true, 0f, (t, m) => Edited(m)).Open == 9.0, W, "an edit before every pass moves the opening");

            // an open trail with a third of its snow left, edited at noon: open until the morning check
            TrailSnowModel thin = SnowLine(1000f, 30f, TrailRules.TrailNatural, 0, 300f, 100f);
            thin.State = RunSnowState.Open;
            var patches = new float[thin.Count];
            for (int i = 0; i < patches.Length; i += 3)
                patches[i] = 1f;
            uint frame = 1000;
            RunSnowState Pass(double hour, bool check)
            {
                frame += (uint)(0.25f * RunSnowRules.FramesPerGameHour);
                TrailSnowEnv e = SnowEnv(-5f, 0f, hour >= 7.0 && hour < 17.0, false, frame, 0.25f);
                e.LapsePerM = 0f;
                e.GunSeason = false;
                e.Seasons = e.OpenSeason = e.SnapshotKnown = true;
                e.SnapshotFrame = frame;
                e.MorningCheck = check;
                TrailSnowRules.Step(thin, e, patches, null);
                return thin.State;
            }
            RunSnowState noon = Pass(12.0, false);
            thin = Edited(thin, 1000f);
            RunSnowState edited = thin.State, after = Pass(12.25, false), morning = Pass(7.0, true);
            Check(noon == RunSnowState.Open && edited == RunSnowState.Open && after == RunSnowState.Open && morning == RunSnowState.Closed, W,
                  $"an open thin trail edited at noon: {noon}, edited {edited}, then {after}, at the morning check {morning}");

            // the trail joined with a second one, which held the bar for its own hours; a piece of a split
            TrailSnowPart Part(TrailSnowModel live)
            {
                var snow = new SkiTrailSnow[live.Count];
                TrailSnowRules.Write(live, snow, null);
                return new TrailSnowPart { Snow = snow, LengthM = live.LengthM, Live = live };
            }
            TrailSnowModel Laid(TrailSnowPart[] parts, float lengthM) => TrailSnowRules.Rebuild(parts, 0f, lengthM,
                TrailRules.Line(float2.zero, new float2(0f, -lengthM), 30f), TrailRules.DefaultStepCm, TrailRules.TrailNatural, 0, p => 300f - 0.1f * math.length(p),
                0f, RunSnowRules.DefaultSnowmakingMarginC, out _);
            Func<double, TrailSnowModel, TrailSnowModel> JoinAt(double hour, float heldHours, bool unread) => (t, m) =>
            {
                if (t != hour)
                    return m;
                TrailSnowModel other = Edited(m, 500f);
                other.OpenHeldHours = heldHours;
                other.HoldAtFirstRead = unread;
                return Laid(new[] { Part(m), Part(other) }, m.LengthM + other.LengthM);
            };
            double both = R349Run(0.0, 40.0, false, 2.2f, -1, 0f, null, true, 0f, JoinAt(6.5, 9f, false)).Open;
            double shorter = R349Run(0.0, 40.0, false, 2.2f, -1, 0f, null, true, 0f, JoinAt(6.5, 2f, false)).Open;
            double none = R349Run(0.0, 40.0, false, 2.2f, -1, 0f, null, true, 0f, JoinAt(6.5, 0f, false)).Open;
            Check(both == 7.0 && shorter == 11.0 && none == 31.0, W,
                  $"joined at 06:30 with a trail that held the bar 9, 2 and 0 hours: opens at {At(both)}, {At(shorter)} and {At(none)}");
            double unreadBoth = R349Run(6.0, 40.0, true, 2.2f, -1, 0f, null, true, 0f, JoinAt(6.0, 0f, true)).Open;
            double unreadOne = R349Run(6.0, 40.0, true, 2.2f, -1, 0f, null, true, 0f, JoinAt(6.0, 0f, false)).Open;
            Check(unreadBoth == 7.0 && unreadOne == 12.0, W, $"joined before the first read of a load: opens at {At(unreadBoth)}, with a trail that was not loaded at {At(unreadOne)}");
            double piece = R349Run(0.0, 40.0, false, 2.2f, -1, 0f, null, true, 0f, (t, m) => t == 6.5 ? Laid(new[] { Part(m) }, 250f) : m).Open;
            Check(piece == 7.0, W, $"a piece split off at 06:30: opens at {At(piece)}");
        }

        // TB-R338: two ski areas around the end of B's months, deep snow on both, in steps of a tenth of an hour from March to May (one day a month)
        private static void R338LastNight()
        {
            const string W = "TB-R338";
            var c = new SeasonClimate { WinterStart = 11f / 12f, WinterEnd = 14f / 12f };
            SeasonWindow map = SeasonWindowRules.Automatic(c, 0);
            // A: the map's months (November to May). B: December to March. The third: the player's October to May.
            var windows = new[] { map, SeasonWindowRules.OwnMonths(c, 11, 2), SeasonWindowRules.OwnMonths(c, 9, 4) };
            var state = new[] { RunSnowState.Open, RunSnowState.Open, RunSnowState.Open };
            int[] closedAt = { -1, -1, -1 }, lastGroom = { -1, -1, -1 };
            float held = 0f;
            const int day = 240;   // steps a day
            for (int step = 0; step < 3 * day; step++)   // from March 1, 0:00
            {
                double hour = step % day / 10.0;
                float date = (float)((2.0 + step / (double)day) / 12.0);
                float night = SeasonWindowRules.NightDate(date, hour, 12);
                bool check = step % day == 70;
                for (int a = 0; a < windows.Length; a++)
                {
                    SeasonWindow w = windows[a];
                    bool open = SeasonWindowRules.Open(w, date, SnowGunPlumeRules.InOpenSeason("SeasonSpring", date, c.WinterStart, c.WinterEnd));
                    state[a] = TrailSnowRules.GatedState(state[a], 1f, ref held, 0.1f, check, open, hour > 7.0 && hour < 18.0,
                        TrailSnowRules.SeasonEnds(SeasonWindowRules.Over(w, date), check, hour));
                    if (state[a] == RunSnowState.Closed && closedAt[a] < 0)
                        closedAt[a] = step;
                    bool grooms = OffSeasonRules.GroomsTonight(
                        SeasonWindowRules.Guns(w, night, SnowGunPlumeRules.InGunSeason("SeasonSpring", night, c.WinterStart, c.WinterEnd)),
                        SeasonWindowRules.Open(w, night, SnowGunPlumeRules.InOpenSeason("SeasonSpring", night, c.WinterStart, c.WinterEnd)),
                        SeasonWindowRules.Over(w, night), state[a] == RunSnowState.Open);
                    if (grooms)
                        lastGroom[a] = step;
                }
            }
            Check(closedAt[1] == day, W, $"B closes {(closedAt[1] - day) / 10.0} h after midnight of the first day after its last month");
            Check(lastGroom[1] == day / 2 - 1, W, $"the groomers of B stop {(lastGroom[1] + 1 - day / 2) / 10.0} h after noon of its last day");
            Check(closedAt[0] < 0 && closedAt[2] < 0 && lastGroom[0] > 2 * day && lastGroom[2] > 2 * day, W, "an area whose season goes on closed or lost its groomers with B");
            // after the map's own months an open trail keeps its groomers, a closed one has none; in the player's months neither has
            Check(OffSeasonRules.GroomsTonight(false, false, false, true) && !OffSeasonRules.GroomsTonight(false, false, false, false) &&
                  !OffSeasonRules.GroomsTonight(false, false, true, true) && OffSeasonRules.GroomsTonight(true, false, true, false) &&
                  OffSeasonRules.GroomsTonight(false, true, false, false), W, "GroomsTonight");
            // an area with only the old runs of a 1.0.x city keeps its cat track machine beside an area with a trail, open or not
            Check(OffSeasonRules.TrailOpen(true, false, false) && OffSeasonRules.TrailOpen(true, true, true) && !OffSeasonRules.TrailOpen(true, true, false) &&
                  OffSeasonRules.TrailOpen(false, true, false), W, "TrailOpen");
            // the night before the opening month belongs to the season, over the New Year too
            float eve = SeasonWindowRules.NightDate((10f + 23f / 24f) / 12f, 23.0, 12), year = SeasonWindowRules.NightDate((11f + 0.75f) / 12f, 18.0, 12);
            Check(SeasonWindowRules.InDates(windows[1], eve) && (year < 0.001f || year > 0.999f) && SeasonWindowRules.NightDate(0.3f, 11.9, 12) == 0.3f, W,
                  FormattableString.Invariant($"NightDate: {eve:0.0000} before December 1, {year:0.0000} before January 1"));
        }

        // TB-R125-2
        private static void R125Year()
        {
            string path = Path.Combine(FindRepoRoot(), "tests", "ResortBatch", "fixtures", "climate", "CorwenMeasuredClimate.csv");
            var temp = new List<float>();
            var precip = new List<float>();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] c = line.Split(',');
                if (c.Length < 4 || !float.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float t))
                    continue;
                temp.Add(t);
                precip.Add(float.Parse(c[3], CultureInfo.InvariantCulture));
            }
            if (temp.Count != 288)
            {
                Check(false, "TB-R125-2", $"the Corwen year has 288 game hours ({temp.Count})");
                return;
            }
            const float dt = 0.25f;
            float ws = 11f / 12f, we = 14f / 12f;
            // a groomed snowmaking trail from the climate base up 300 m, 1 km, facing the sun; its twin facing north
            TrailSnowModel south = SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 300f);
            TrailSnowModel north = SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 300f, southward: false);
            TrailSnowModel old = SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 300f);
            float[] raw = new float[south.Count];
            RunSnowRules.PackParams p = RunSnowRules.PackParams.Default;
            uint frame = 1;
            double lastHour = double.NaN;
            int firstOpenNew = -1, firstOpenOld = -1, springCloseNew = -1, springCloseOld = -1, springCloseNorth = -1;
            var ahead = new float[14];
            int lateOpens = 0, lateFlips = 0, lateDay = -1;
            int changesNew = 0, changesOld = 0, badOpen = 0, badClose = 0, dayGuns = 0, rainGuns = 0;
            float thawStartH = float.NaN;
            bool finite = true;
            for (int year = 0; year < 2; year++)
                for (int h = 0; h < 288; h++)
                    for (int sub = 0; sub < 4; sub++)
                    {
                        float tBase = temp[h] + (temp[(h + 1) % 288] - temp[h]) * sub / 4f;
                        for (int i = 0; i < raw.Length; i++)
                        {
                            float air = tBase - 0.01f * south.Elev[i];
                            raw[i] = air <= 0f
                                ? math.min(RunSnowRules.SnowHeightScaleM, raw[i] + RunSnowRules.MapAddM(precip[h], dt))
                                : math.max(0f, raw[i] - RunSnowRules.PackMeltM(p, raw[i], air, dt));
                        }
                        frame += (uint)(dt * RunSnowRules.FramesPerGameHour);
                        double hour = (h % 24) + sub * dt;
                        float date = (h + sub * dt) / 288f;
                        bool day = h % 24 >= 8 && h % 24 < 18;
                        bool check = TrailSnowRules.CrossedMorningCheck(lastHour, hour, dt);
                        lastHour = hour;
                        TrailSnowEnv e = SnowEnv(tBase, 0f, day, !day, frame, dt);
                        e.SnapshotKnown = true;
                        e.SnapshotFrame = frame;
                        e.GunSeason = SnowGunPlumeRules.InGunSeason("SeasonAutumn", date, ws, we);
                        TrailSnowEnv eOld = e;
                        e.Seasons = true;
                        e.MorningCheck = check;
                        e.OpenCheck = TrailSnowRules.CrossedOpenCheck(sub == 0 ? (h + 23) % 24 + 0.75 : hour - dt, hour, dt);
                        e.AirAheadC = ahead;
                        for (e.AirAhead = 0; e.AirAhead < ahead.Length && hour + e.AirAhead <= TrailSnowRules.DayEndHour; e.AirAhead++)
                            ahead[e.AirAhead] = temp[(h + e.AirAhead) % 288] + (temp[(h + e.AirAhead + 1) % 288] - temp[(h + e.AirAhead) % 288]) * sub / 4f;
                        e.OpenSeason = SnowGunPlumeRules.InOpenSeason("SeasonAutumn", date, ws, we);
                        e.Raining = precip[h] >= 0.1f;   // SkiDayRules.SnowPrecipMin (not in this host)
                        RunSnowState sBefore = south.State, oBefore = old.State, nBefore = north.State;
                        TrailSnowRules.Step(south, e, raw, null);
                        TrailSnowRules.Step(north, e, raw, null);
                        TrailSnowRules.Step(old, eOld, raw, null);
                        finite &= !float.IsNaN(south.MeanDepthM) && !float.IsInfinity(south.MeanDepthM);
                        if (year == 0)
                            continue;
                        for (int i = 0; i < south.Count; i++)
                        {
                            if ((south.Flags[i] & TrailSnowRules.SegMaking) == 0)
                                continue;
                            float air = TrailSnowRules.AirAt(south, i, e);
                            if (day && air > TrailSnowRules.DayGunMarginC)
                                dayGuns++;
                            if (e.Raining && air > 0f)
                                rainGuns++;
                        }
                        if (south.State != sBefore)
                        {
                            changesNew++;
                            if (south.State == RunSnowState.Open)
                            {
                                if (!e.OpenCheck || !e.OpenSeason)
                                    badOpen++;
                                if (!check)
                                {
                                    lateOpens++;
                                    lateDay = h / 24;
                                }
                                if (h >= 200 && firstOpenNew < 0)
                                    firstOpenNew = h;
                            }
                            else if (lateDay == h / 24)
                                lateFlips++;
                            else if (!check && (!day || !(south.OpenShare < TrailSnowRules.HardCloseShare)))
                                badClose++;
                            else if (h < 200)
                                springCloseNew = h;
                        }
                        if (north.State != nBefore && north.State == RunSnowState.Closed && h < 200)
                            springCloseNorth = h;
                        if (old.State != oBefore)
                        {
                            changesOld++;
                            if (old.State == RunSnowState.Open && h >= 200 && firstOpenOld < 0)
                                firstOpenOld = h;
                            if (old.State == RunSnowState.Closed && h < 200)
                                springCloseOld = h;
                        }
                        // the thaw: the first spring hour the pack is under 90 % of the stop depth on the open south trail
                        if (h >= 72 && h < 200 && float.IsNaN(thawStartH) && south.State == RunSnowState.Open && south.MeanDepthM < 0.9f * p.StopDepthM)
                            thawStartH = h + sub * dt;
                    }
            string Mon(int h) => h < 0 ? "never" : $"h {h} (month {h / 24 + 1}, {h % 24:00}:00)";
            Console.WriteLine($"INFO  TB-R125-2 Corwen year, groomed snowmaking trail: first autumn open {Mon(firstOpenNew)} (1.1.0 rules {Mon(firstOpenOld)}); " +
                              $"spring close south {Mon(springCloseNew)}, north {Mon(springCloseNorth)} (1.1.0 {Mon(springCloseOld)}); thaw from h {thawStartH:F1}; " +
                              $"state changes {changesNew} (1.1.0 {changesOld})");
            Check(firstOpenNew < 0 || firstOpenNew >= 240, "TB-R125-2a", "no opening before November: " + Mon(firstOpenNew));
            Check(badOpen == 0, "TB-R125-2b", $"{badOpen} opening(s) not at an opening hour in the open season");
            Check(lateFlips == 0, "TB-R349", $"{lateFlips} of {lateOpens} opening(s) after 07:00 closed on the same day");
            Check(badClose == 0, "TB-R125-2c", $"{badClose} close(s) between morning checks with snow on the trail or in the dark");
            Check(dayGuns == 0 && rainGuns == 0, "TB-R125-2d", $"guns by day above freezing {dayGuns} pass-segment(s), in rain {rainGuns}");
            Check(springCloseNew < 0 || springCloseOld < 0 || springCloseNew >= springCloseOld, "TB-R125-2e",
                  $"the spring close is no earlier than with the game's melt ({Mon(springCloseNew)} vs {Mon(springCloseOld)})");
            Check(springCloseNew < 0 || float.IsNaN(thawStartH) || (springCloseNew - thawStartH >= 12f && springCloseNorth != springCloseNew), "TB-R125-2f",
                  $"the thaw runs through a daylight window (12 h or more, from h {thawStartH:F1} to the close at {Mon(springCloseNew)}) and the aspects close apart (north {Mon(springCloseNorth)})");
            Check(finite && changesNew <= math.max(4, changesOld), "TB-R125-2g", $"no NaN; state changes {changesNew} (1.1.0 {changesOld})");
        }

        // TB-R125-3
        private static void R125Header()
        {
            Check(HubRules.Status(12, 1, 0, true) == ResortStatus.Closed && HubRules.Status(12, 1, 0, false) == ResortStatus.Open &&
                  HubRules.Status(0, 0, 0, true) == ResortStatus.NoRuns, "TB-R125-3",
                  "the summer mode reads Closed even with a cat track open; no runs stays NoRuns");
        }
    }
}
