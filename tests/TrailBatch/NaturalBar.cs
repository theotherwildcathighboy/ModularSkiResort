// The natural open bar: a trail without snow guns opens on 20 in (0.50 m) of settled snow and keeps 6 in (0.16 m); a gun trail keeps
// 3 ft / 1 ft (RunSnowRules.TrailOpenBarM / TrailKeepBarM, TrailSnowModel.OpenBarM / KeepBarM, the gun stop's TrailSnowModel.GunNatural).
//   TB-NB1a..f  the pure rules: the bar by trail kind and snowmaking (natural, bowl, groomed or cat track with the guns off: natural; with
//               snowmaking on: the gun bar, whatever the guns do now); keep under open in the gun bar's proportion; the gun stop of a
//               gun trail reads as before; a gun trail's share counts at 3 ft with its guns out of season; a natural trail opens on 0.6 m
//   TB-NB2a..d  a mild map (fixtures/climate/ContinentalMountainVillageClimate.csv, the season rules, two snow-map add rates): a natural
//               trail opens for part of the winter (at the flat add the 3 ft bar opens it too); never fewer open hours; every opening at a
//               morning check in the open season; no NaN
//   TB-NB3a..b  Corwen (CorwenMeasuredClimate.csv): a groomed snowmaking trail's state, share and gun stop are the old rules' at every
//               pass (the 3 ft / 1 ft bars, the stop on SkiableDepthM)
//   TB-NB4a..d  a natural trail open in a save stays open on the load (also through the build measure and a first pass without a read); Write is the same

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void NaturalBarTests()
        {
            R129Pure();
            R129MildMap();
            R129CorwenGun();
            R129OldSave();
        }

        // TB-NB1
        private static void R129Pure()
        {
            float Open(byte kind, int flags) => RunSnowRules.TrailOpenBarM(TrailRules.FeaturesOf(kind, flags));
            float Keep(byte kind, int flags) => RunSnowRules.TrailKeepBarM(TrailRules.FeaturesOf(kind, flags));
            float nat = RunSnowRules.NaturalSkiableDepthM, gun = RunSnowRules.SkiableDepthM;
            Check(Open(TrailRules.TrailNatural, 0) == nat && Open(TrailRules.TrailBowl, 0) == nat && Open(TrailRules.TrailGroomed, 0) == nat &&
                  Open(TrailRules.TrailCatTrack, 0) == nat && Open(TrailRules.TrailGroomed, TrailRules.FlagLights) == nat &&
                  Open(TrailRules.TrailNatural, TrailRules.FlagSnowmaking) == nat && RunSnowRules.TrailOpenBarM(RunFeatures.Unknown) == nat,
                "TB-NB1a", "no snow guns (natural, bowl, groomed, cat track, lit only, a natural trail's stale gun bit, an unknown kind): the 20 in bar");
            Check(Open(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking) == gun && Open(TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking) == gun &&
                  Open(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights) == gun &&
                  Keep(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking) == RunSnowRules.KeepDepthM && gun == 0.91f && RunSnowRules.KeepDepthM == 0.30f,
                "TB-NB1b", "snowmaking on (groomed, cat track, night): the 3 ft / 1 ft gun bars, unchanged");
            float ratioGun = RunSnowRules.KeepDepthM / gun, ratioNat = RunSnowRules.NaturalKeepDepthM / nat;
            Check(Near(nat, 0.508f, 0.01f) && RunSnowRules.NaturalKeepDepthM < nat && math.abs(ratioNat / ratioGun - 1f) < 0.05f &&
                  RunSnowRules.NaturalKeepDepthM > TrailSnowRules.BareDepthM, "TB-NB1c",
                $"the natural bars: open {nat:F2} m ({nat / 0.0254f:F0} in), keep {RunSnowRules.NaturalKeepDepthM:F2} m ({RunSnowRules.NaturalKeepDepthM / 0.0254f:F0} in); " +
                $"keep / open {ratioNat:F3} vs the gun bars' {ratioGun:F3}; over the bare depth");
            // the gun stop: a gun trail reads its natural snow as fallen only once the settled snow holds 3 ft (unchanged); a groomed trail
            // without guns once it holds 20 in (its groomer ramp stops where its natural snow opens it)
            TrailSnowModel g = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            TrailSnowModel r = SnowLine(400f, 30f, TrailRules.TrailGroomed, 0, 1000f, 100f);
            g.Natural[0] = r.Natural[0] = 0.6f;
            g.RawNatural[0] = r.RawNatural[0] = 1.9f;
            g.Natural[1] = r.Natural[1] = 0.95f;
            g.RawNatural[1] = r.RawNatural[1] = 3.3f;
            g.Natural[2] = r.Natural[2] = 0.4f;
            g.RawNatural[2] = r.RawNatural[2] = 1.2f;
            Check(g.GunNatural(0) == 0.6f && g.GunNatural(1) == 3.3f && g.GunNatural(2) == 0.4f && r.GunNatural(0) == 1.9f && r.GunNatural(2) == 0.4f &&
                  g.OpenBarM == gun && r.OpenBarM == nat, "TB-NB1d",
                "the gun stop: a gun trail on 0.6 m settled (1.9 m as fallen) runs its guns on, as before; a groomed trail without guns reads it as fallen");
            // a gun trail whose guns are out of season and too warm keeps the gun bar: 0.6 m of natural snow does not open it
            TrailSnowModel off = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            TrailSnowModel n = SnowLine(400f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            off.State = n.State = RunSnowState.Closed;
            uint fo = 1;
            float[] snow = Fill(off.Count, 1.9f);   // as fallen: about 0.63 m settled
            // a day on the snow settles it (the load holds 1 m as read, and a trail open then stays open on its keep bar), then both
            // trails stand closed and the next hours decide them on their open bars
            for (int k = 0; k < 104; k++)
            {
                if (k == 96)
                    off.State = n.State = RunSnowState.Closed;
                fo += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                TrailSnowEnv e = SnowEnv(-1f, 500f, true, false, fo);
                e.GunSeason = false;
                TrailSnowRules.Step(off, e, snow, null);
                TrailSnowRules.Step(n, e, snow, null);
            }
            Check(off.State == RunSnowState.Closed && off.MeanDepthM >= nat && off.MeanDepthM < gun && off.Made.Max() == 0f, "TB-NB1e",
                $"a gun trail with its guns out of season keeps the 3 ft bar: closed on {off.MeanDepthM:F2} m of settled snow ({off.State}, made {off.Made.Max():F2} m)");
            Check(n.State == RunSnowState.Open && Near(n.MeanDepthM, off.MeanDepthM, 1e-4f), "TB-NB1f",
                $"a natural trail on the same {n.MeanDepthM:F2} m opens (the 20 in bar)");
        }

        /// <summary>The share and state the trail would have on the pre-r129 bars (3 ft / 1 ft for every trail): Measure's walk on the
        /// same segments, the gated state carried in <paramref name="state"/> / <paramref name="held"/>.</summary>
        private static void OldBarsStep(TrailSnowModel m, ref RunSnowState state, ref float held, float dt, bool check, bool openSeason, bool day, out float share)
        {
            double foot = 0, open = 0, keep = 0;
            var footB = new double[RunSnowRules.ContinuityBands];
            var skiB = new double[RunSnowRules.ContinuityBands];
            for (int i = 0; i < m.Count; i++)
            {
                double w = m.AreaM2[i] / TrailSnowRules.TexelAreaM2;
                float d = m.Depth(i);
                foot += w;
                if (d >= RunSnowRules.SkiableDepthM)
                    open += w;
                if (d >= RunSnowRules.KeepDepthM)
                {
                    keep += w;
                    skiB[m.Band[i]] += w;
                }
                footB[m.Band[i]] += w;
            }
            float area = RunSnowRules.MeasuredShare(state, (float)(open / foot), (float)(keep / foot));
            float worst = m.Features.IsPiste ? RunSnowRules.WorstBandShare(footB, skiB, 0, out _) : float.NaN;
            share = RunSnowRules.OpenShare(area, worst);
            state = TrailSnowRules.GatedState(state, share, ref held, dt, check, openSeason, day);
        }

        private static bool LoadClimate(string file, List<float> temp, List<float> precip)
        {
            string path = Path.Combine(FindRepoRoot(), "tests", "ResortBatch", "fixtures", "climate", file);
            foreach (string line in File.ReadAllLines(path))
            {
                string[] c = line.Split(',');
                if (c.Length < 4 || !float.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float t))
                    continue;
                temp.Add(t);
                precip.Add(float.Parse(c[3], CultureInfo.InvariantCulture));
            }
            return temp.Count == 288;
        }

        /// <summary>One year (after one warm-up year) of a trail on a climate with the season rules, the map's add (m per snowing
        /// hour, flat) at or under freezing and the game's melt above it. Counts open hours on the trail's own bars and on the old bars.</summary>
        private sealed class YearRun
        {
            public float OpenH, OpenOldH, PeakM;
            public int Openings, BadOpenings, FirstOpen = -1;
            public bool Finite = true, SameAsOld = true, GunStopSame = true;
        }

        private static YearRun R129Year(List<float> temp, List<float> precip, byte kind, int flags, float top, float drop, bool checkGunStop = false,
            float addPerSnowHourM = RunSnowRules.MapAddPerPrecipHourM)
        {
            const float dt = 0.25f;
            float ws = 11f / 12f, we = 14f / 12f;
            TrailSnowModel m = SnowLine(1000f, 30f, kind, flags, top, drop);
            float[] raw = new float[m.Count];
            RunSnowRules.PackParams p = RunSnowRules.PackParams.Default;
            var y = new YearRun();
            uint frame = 1;
            double lastHour = double.NaN;
            RunSnowState oldState = RunSnowState.Unknown;
            float oldHeld = 0f;
            for (int year = 0; year < 2; year++)
                for (int h = 0; h < 288; h++)
                    for (int sub = 0; sub < 4; sub++)
                    {
                        float tBase = temp[h] + (temp[(h + 1) % 288] - temp[h]) * sub / 4f;
                        for (int i = 0; i < raw.Length; i++)
                        {
                            float air = tBase - 0.01f * m.Elev[i];
                            raw[i] = air <= RunSnowRules.MapAddFreezeSlackC
                                ? math.min(RunSnowRules.SnowHeightScaleM, raw[i] + (precip[h] >= RunSnowRules.MapAddPrecipMin ? addPerSnowHourM * dt : 0f))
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
                        e.Seasons = true;
                        e.MorningCheck = check;
                        e.OpenSeason = SnowGunPlumeRules.InOpenSeason("SeasonAutumn", date, ws, we);
                        e.Raining = precip[h] >= 0.1f;
                        RunSnowState before = m.State;
                        TrailSnowRules.Step(m, e, raw, null);
                        OldBarsStep(m, ref oldState, ref oldHeld, dt, check, e.OpenSeason, day, out float oldShare);
                        if (checkGunStop)
                            for (int i = 0; i < m.Count; i++)
                            {
                                float settled = m.Natural[i] > 0f ? m.Natural[i] : 0f;
                                float want = float.IsNaN(m.RawNatural[i]) || settled < RunSnowRules.SkiableDepthM ? settled : math.max(settled, m.RawNatural[i]);
                                y.GunStopSame &= m.GunNatural(i) == want;
                            }
                        if (year == 0)
                            continue;
                        y.PeakM = math.max(y.PeakM, m.MeanDepthM);
                        y.Finite &= !float.IsNaN(m.MeanDepthM) && !float.IsInfinity(m.MeanDepthM) && !float.IsNaN(m.OpenShare);
                        y.SameAsOld &= m.State == oldState && (m.OpenShare == oldShare || (float.IsNaN(m.OpenShare) && float.IsNaN(oldShare)));
                        if (m.State == RunSnowState.Open)
                            y.OpenH += dt;
                        if (oldState == RunSnowState.Open)
                            y.OpenOldH += dt;
                        if (m.State == RunSnowState.Open && before != RunSnowState.Open)
                        {
                            y.Openings++;
                            if (y.FirstOpen < 0)
                                y.FirstOpen = h;
                            if (!check || !e.OpenSeason)
                                y.BadOpenings++;
                        }
                    }
            return y;
        }

        // TB-NB2
        private static void R129MildMap()
        {
            var temp = new List<float>();
            var precip = new List<float>();
            if (!LoadClimate("ContinentalMountainVillageClimate.csv", temp, precip))
            {
                Check(false, "TB-NB2", $"the ContinentalMountainVillage year has 288 game hours ({temp.Count})");
                return;
            }
            string Mon(int h) => h < 0 ? "never" : $"h {h} (month {h / 24 + 1})";
            // natural trails 1 km long with 200 m of drop at heights over the climate's base, at two snow-map add rates: the measured one
            // (RunSnowRules.MapAddPerPrecipHourM, 0.333 m per snowing hour, flat in precipitation) and 0.6, a wetter map's sensitivity
            YearRun chosen = null;
            bool neverWorse = true, finite = true;
            int bad = 0;
            foreach (float add in new[] { RunSnowRules.MapAddPerPrecipHourM, 0.6f })
                foreach (float top in new[] { 300f, 500f, 700f, 900f })
                {
                    YearRun y = R129Year(temp, precip, TrailRules.TrailNatural, 0, top, 200f, false, add);
                    Console.WriteLine($"INFO  TB-NB2 ContinentalMountainVillage, add {add:F3} m per snowing hour, natural trail +{top - 200f:0}..+{top:0} m: " +
                                      $"peak {y.PeakM:F2} m settled, open {y.OpenH:F0} h on 20 in (3 ft: {y.OpenOldH:F0} h), first opening {Mon(y.FirstOpen)}");
                    if (add == RunSnowRules.MapAddPerPrecipHourM && top == 700f)
                        chosen = y;
                    neverWorse &= y.OpenH >= y.OpenOldH;
                    finite &= y.Finite;
                    bad += y.BadOpenings;
                }
            Check(chosen != null && chosen.OpenH >= chosen.OpenOldH && chosen.OpenH >= 24f, "TB-NB2a",
                $"the mild map's +500..+700 m natural trail (peak {chosen?.PeakM:F2} m settled): open {chosen?.OpenH:F0} h on 20 in, never fewer than on 3 ft " +
                $"({chosen?.OpenOldH:F0} h; the measured flat add lifts this map over 3 ft, so the 20 in bar opens no more here than 3 ft does)");
            Check(chosen != null && chosen.OpenH <= 0.5f * 288f, "TB-NB2b", $"open for part of the winter, not all year ({chosen?.OpenH:F0} of 288 h)");
            Check(bad == 0 && neverWorse, "TB-NB2c", $"every opening at a morning check in the open season ({bad} not); never fewer open hours than on 3 ft");
            Check(finite, "TB-NB2d", "no NaN or infinity through the mild years");
        }

        // TB-NB3
        private static void R129CorwenGun()
        {
            var temp = new List<float>();
            var precip = new List<float>();
            if (!LoadClimate("CorwenMeasuredClimate.csv", temp, precip))
            {
                Check(false, "TB-NB3", $"the Corwen year has 288 game hours ({temp.Count})");
                return;
            }
            YearRun gun = R129Year(temp, precip, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 300f, checkGunStop: true);
            YearRun nat = R129Year(temp, precip, TrailRules.TrailNatural, 0, 290f, 290f);
            Console.WriteLine($"INFO  TB-NB3 Corwen: groomed snowmaking trail open {gun.OpenH:F0} h (old bars {gun.OpenOldH:F0} h); natural trail " +
                              $"open {nat.OpenH:F0} h on 20 in (3 ft: {nat.OpenOldH:F0} h)");
            Check(gun.SameAsOld && gun.OpenH == gun.OpenOldH && gun.Finite, "TB-NB3a",
                "Corwen's gun trail: the state and the share equal the 3 ft / 1 ft rules at every pass of the year");
            Check(gun.GunStopSame, "TB-NB3b", "Corwen's gun trail: the gun stop reads the natural snow as before (as fallen from 3 ft settled)");
        }

        // TB-NB4
        private static void R129OldSave()
        {
            // a natural trail open in an old save on a thin pack (0.6 m as fallen): open on the load, and still open a day later on about
            // 0.22 m settled (between the new 6 in and the old 1 ft keep bar, which would have closed it)
            TrailSnowModel t = SnowLine(400f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            var saved = new SkiTrailSnow[t.Count];
            for (int i = 0; i < saved.Length; i++)
                saved[i] = SkiTrailSnow.New(0);
            TrailSnowRules.Seed(t, saved, TrailSnowRules.PackFor(t.Features, 0f, 3.3f, out _), out bool resampled);
            t.State = RunSnowState.Open;   // the saved open bit
            uint frame = 1;
            float[] thin = Fill(t.Count, 0.6f);
            SnowRun(t, SnowDt, -5f, 500f, thin, ref frame);
            RunSnowState onLoad = t.State;
            SnowRun(t, 24f, -5f, 500f, thin, ref frame);
            Check(!resampled && onLoad == RunSnowState.Open && t.State == RunSnowState.Open && !float.IsNaN(t.MeanDepthM) &&
                  t.MeanDepthM >= RunSnowRules.NaturalKeepDepthM && t.MeanDepthM < RunSnowRules.KeepDepthM, "TB-NB4a",
                $"a natural trail open in an old save stays open on the load and a day later ({t.MeanDepthM:F2} m settled, the 6 in keep bar)");
            var into = new SkiTrailSnow[t.Count];
            TrailSnowRules.Write(t, into, saved);
            bool same = true;
            for (int i = 0; i < into.Length; i++)
                same &= into[i].m_DepthMm == 0 && into[i].m_Version == saved[i].m_Version;
            Check(same, "TB-NB4b", "nothing saved holds a bar: a natural trail writes its made pack (none) as before");
            R129LoadSeason(2.0f, "TB-NB4c", "a natural trail open in a save stays open through the load measure, a daylight first pass with no snapshot and a 2.0 m read");
            R129LoadSeason(0f, "TB-NB4d", "the same load with a 0 m read ends closed: the hold ends at the first read");
        }

        // TB-NB4c..d: the season rules on a load (the natural snow is not saved, so the first share reads 0 m)
        private static void R129LoadSeason(float readM, string id, string what)
        {
            TrailSnowModel t = SnowLine(400f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            var saved = new SkiTrailSnow[t.Count];
            for (int i = 0; i < saved.Length; i++)
                saved[i] = SkiTrailSnow.New(0);
            TrailSnowRules.Seed(t, saved, TrailSnowRules.PackFor(t.Features, 0f, 3.3f, out _), out _);
            t.State = RunSnowState.Open;   // the saved open bit
            TrailSnowRules.LoadMeasure(t, true);   // TrailSnowSystem.Build's measure
            bool keptBuild = t.State == RunSnowState.Open;
            uint frame = 1;
            TrailSnowEnv e = SnowEnv(-5f, 500f, true, false, frame);
            e.Seasons = true;
            e.OpenSeason = true;
            e.GunSeason = true;
            frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
            e.Frame = frame;
            TrailSnowRules.Step(t, e, null, null);   // the first pass: daylight, no snapshot, no read
            bool keptFirst = t.State == RunSnowState.Open && !t.NaturalKnown;
            frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
            e.Frame = frame;
            e.SnapshotKnown = true;
            e.SnapshotFrame = frame;
            TrailSnowRules.Step(t, e, Fill(t.Count, readM), null);   // the first read
            RunSnowState want = readM > 1f ? RunSnowState.Open : RunSnowState.Closed;
            Check(keptBuild && keptFirst && t.NaturalKnown && t.State == want, id,
                $"{what} (build {keptBuild}, first pass {keptFirst}, state {t.State}, {t.MeanDepthM:F2} m settled)");
        }
    }
}
