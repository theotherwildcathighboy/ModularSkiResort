// SkiAbilityTests - a skier's ability, lessons, run choice and boarders (1.1 S2, SkiAbilityRules.cs). Where-tags `ability/SA-n`.
// - SA-1  S1a compatibility: an adult with no lessons has exactly SkiCarrierRules.TierOf's tier (196,608 hashes), its skill inside the tier.
// - SA-2  the mix by who the skier is (T331), each within 1 point: adults (residents and tourists) green 20 / blue 60 / black 15 / double 5;
//         resident children and teens who moved here 45 / 50 / 5 / 0; tourist children and teens 35 / 45 / 19 / 1; grew up here (any age)
//         85 / 15 / 0 / 0. Children, teens and the elderly who moved here start lower than adults on average.
// - SA-3  the line: LineOf's tier is the skill's; |lane| + amplitude <= 1 for every skier and boarder; boarders turn wider and longer;
//         the speed rises with the place inside the tier.
// - SA-4  lean caps 15 / 19 / 23 / 25 deg by tier, never past 32.
// - SA-5  run choice: at a top that offers one run of every band, the picks by band land within 5 points of the mix (100,000 skiers).
// - SA-6  soft, never a refusal: a weighted pick stays inside the class the uniform pick uses (reach first, then the ability's ceiling);
//         no fitting run still gives the easiest route home; PickTop with weights keeps T317's classes; with no weights it is T317.
// - SA-7  boarders: 25 % (within 1 point), the same flag at every skill and age: a skier never comes back as a snowboarder.
// - SA-8  crowd and novelty: two runs of the skier's level, one at load 2: its share drops to about 0.2 / 1.2; the run skied last gets
//         NoveltyRepeat of the weight.
// - SA-9  the multi-season simulation: 20,000 residents over 12 seasons, ski days by hash, lessons at the default share (30 %): progress
//         never falls, nobody passes the lesson ceiling by lessons, lesson takers move up (greens become blue over the seasons), the gain
//         per season shrinks, non-takers stay where they are, aging changes the start but keeps the progress; a mid-green adult with one
//         lesson a season turns blue in exactly 2 seasons (400 points per first lesson, DECISIONS 763).
// - SA-10 the pick seed: one skier at a top with two equal runs uses both over 200 laps (no saved RNG; the frame window draws again).
// - SA-11 lesson points: falling with skill, 0 at the ceiling, half for a second lesson in a season, AfterLesson never lowers the progress.
// - SA-12 the transfer weight is TransferShare of a run's; above the ceiling 0; WeightedPick follows the weights (chi-square-ish bound).
// - SA-13 the life simulation (T331): a resident who grew up here, 12 days a year, teen at day 21, adult at 36, elderly at 84, one lesson
//         in the middle of each season it takes one (children and teens at YouthLessonScale). Mid-green with a lesson every season: blue as
//         a teen, high blue (>= 1600) as an adult, black within two seasons of adulthood; every other season: still blue two seasons into
//         old age; no lessons: green for life. The table and a cohort by lesson chance per season go to the report.
// - SA-14 who the skier is (T331): OriginOf (a tourist wins over a Local bit), IsNewborn (only BirthSystem's m_BirthDay 0, a child, no
//         tourist or commuter flag; an immigrant's age-group code 1-4 is not), youth lessons give YouthLessonScale and never pass the ceiling.
// - SA-15 aging never undoes lessons (T331 review): for every hash and progress, the skill never falls from child to teen to adult, and with
//         lesson progress never from adult to elderly (the elderly nudge applies only without progress); a resident blue through lessons
//         stays blue when it turns elderly.
// - SA-16 practice (T332): a ski day adds PracticePoints (falling to 0 at the middle of black, youth x1.5), at most PracticeSeasonCap a
//         season (a new season resets it); a season of daily skiing adds less than one lesson at the same skill; practice alone never
//         passes the practice ceiling; the life table with daily skiing: practice moves a mid-green adult to blue within 5 seasons, stays
//         below lessons, and never slows lessons down.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class SkiAbilityTests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();
        private static readonly float[] Mix = { 0.20f, 0.60f, 0.15f, 0.05f };

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Sa1Compat();
            Sa2Mix();
            Sa3Line();
            Sa4Lean();
            Sa5RunChoice();
            Sa6Soft();
            Sa7Boarders();
            Sa8CrowdNovelty();
            Sa9Seasons();
            Sa10Seed();
            Sa11LessonPoints();
            Sa12Weights();
            Sa13Life();
            Sa14Origin();
            Sa15AgingKeepsLessons();
            Sa16Practice();
            s_Check = null;
        }

        private static IEnumerable<uint> Hashes()
        {
            foreach (short birth in new short[] { 0, 731, 5000 })
                for (int pr = 0; pr < 65536; pr++)
                    yield return SkiCarrierRules.SkierHash((ushort)pr, birth);
        }

        // ---------------------------------------------------------------- SA-1

        private static void Sa1Compat()
        {
            const string W = "ability/SA-1";
            int n = 0, same = 0, inside = 0, touristSame = 0;
            foreach (uint h in Hashes())
            {
                n++;
                int s = SkiAbilityRules.StartSkill(h, SkiAbilityRules.AgeAdult);
                byte t = SkiCarrierRules.TierOf(h);
                if (SkiAbilityRules.TierOf(s) == t && s == SkiAbilityRules.StartSkill(h, SkiAbilityRules.AgeAdult, SkiAbilityRules.OriginMovedIn))
                    same++;
                if (s == SkiAbilityRules.Effective(SkiAbilityRules.BaseSkill(h), 0) && s >= t * 1000 && s <= t * 1000 + 999)
                    inside++;
                // T331: an adult tourist keeps it too (only children, teens and residents who grew up here have other mixes)
                if (SkiAbilityRules.StartSkill(h, SkiAbilityRules.AgeAdult, SkiAbilityRules.OriginTourist) == s)
                    touristSame++;
            }
            s_Check(same == n, W, $"{n - same} of {n} adults with no lessons changed tier against S1a's TierOf");
            s_Check(inside == n, W, $"{n - inside} of {n} adult start skills outside their tier");
            s_Check(touristSame == n, W, $"{n - touristSame} of {n} adult tourists start elsewhere than a resident adult (T331 keeps adults unchanged)");
            Report.Add($"SA-1 {same}/{n} adults keep S1a's tier (tourist adults {touristSame}/{n})");
        }

        // ---------------------------------------------------------------- SA-2

        // T331: the mix by who the skier is, each within 1 point of its table over 196,608 hashes.
        private static readonly float[] MixYouthResident = { 0.45f, 0.50f, 0.05f, 0.00f };
        private static readonly float[] MixYouthTourist = { 0.35f, 0.45f, 0.19f, 0.01f };
        private static readonly float[] MixLocal = { 0.85f, 0.15f, 0.00f, 0.00f };

        private static void Sa2Mix()
        {
            const string W = "ability/SA-2";
            var groups = new (string Name, byte Age, byte Origin, float[] Want)[]
            {
                ("adult moved here", SkiAbilityRules.AgeAdult, SkiAbilityRules.OriginMovedIn, Mix),
                ("adult tourist", SkiAbilityRules.AgeAdult, SkiAbilityRules.OriginTourist, Mix),
                ("resident child moved here", SkiAbilityRules.AgeChild, SkiAbilityRules.OriginMovedIn, MixYouthResident),
                ("resident teen moved here", SkiAbilityRules.AgeTeen, SkiAbilityRules.OriginMovedIn, MixYouthResident),
                ("tourist child", SkiAbilityRules.AgeChild, SkiAbilityRules.OriginTourist, MixYouthTourist),
                ("tourist teen", SkiAbilityRules.AgeTeen, SkiAbilityRules.OriginTourist, MixYouthTourist),
                ("grew up here, child", SkiAbilityRules.AgeChild, SkiAbilityRules.OriginLocal, MixLocal),
                ("grew up here, adult", SkiAbilityRules.AgeAdult, SkiAbilityRules.OriginLocal, MixLocal),
                ("grew up here, elderly", SkiAbilityRules.AgeElderly, SkiAbilityRules.OriginLocal, MixLocal),
            };
            var sum = new double[4];
            int n = 0;
            var counts = new int[groups.Length, 4];
            foreach (uint h in Hashes())
            {
                n++;
                for (int g = 0; g < groups.Length; g++)
                    counts[g, SkiAbilityRules.TierOf(SkiAbilityRules.StartSkill(h, groups[g].Age, groups[g].Origin))]++;
                for (byte a = 0; a < 4; a++)
                    sum[a] += SkiAbilityRules.StartSkill(h, a);
            }
            for (int g = 0; g < groups.Length; g++)
            {
                var share = new float[4];
                for (int t = 0; t < 4; t++)
                {
                    share[t] = counts[g, t] / (float)n;
                    s_Check(math.abs(share[t] - groups[g].Want[t]) < 0.01f, W, $"{groups[g].Name}: tier {t} share {share[t]:0.000}, want {groups[g].Want[t]} +- 0.01");
                }
                Report.Add($"SA-2 {groups[g].Name}: {share[0]:0.000} / {share[1]:0.000} / {share[2]:0.000} / {share[3]:0.000}");
            }
            s_Check(sum[0] < sum[2] && sum[1] < sum[2] && sum[3] < sum[2], W, "start order: children, teens and the elderly who moved here below adults on average");
        }

        // ---------------------------------------------------------------- SA-3

        private static void Sa3Line()
        {
            const string W = "ability/SA-3";
            int bad = 0, tierBad = 0, n = 0;
            double ampSki = 0, ampBoard = 0, waveSki = 0, waveBoard = 0;
            int nSki = 0, nBoard = 0;
            for (int i = 0; i < 40000; i++)
            {
                uint h = math.hash(new uint2((uint)i, 0xAB11u));
                int skill = (int)(math.hash(new uint2(h, 3u)) % 4000u);
                SkiLine l = SkiAbilityRules.LineOf(skill, h);
                n++;
                if (math.abs(l.LaneFrac) + l.AmpFrac > 1f + 1e-5f)
                    bad++;
                if (l.Tier != SkiAbilityRules.TierOf(skill))
                    tierBad++;
                SkiLine plain = SkiCarrierRules.LineFor(SkiAbilityRules.TierOf(skill), h);
                if (l.Board == SkiCarrierRules.BoardNone) { ampSki += l.AmpFrac / plain.AmpFrac; waveSki += l.WaveM / plain.WaveM; nSki++; }
                else { ampBoard += l.AmpFrac / plain.AmpFrac; waveBoard += l.WaveM / plain.WaveM; nBoard++; }
            }
            s_Check(bad == 0, W, $"{bad} of {n} lines leave the usable width (|lane| + amplitude > 1)");
            s_Check(tierBad == 0, W, $"{tierBad} lines with another tier than the skill's");
            s_Check(math.abs(ampSki / nSki - 1.0) < 1e-6 && ampBoard / nBoard > 1.05 && waveBoard / nBoard > 1.05, W,
                    $"boarders should turn wider and longer (amp x{ampBoard / nBoard:0.000}, wave x{waveBoard / nBoard:0.000}; skiers x{ampSki / nSki:0.000})");
            uint hs = SkiCarrierRules.SkierHash(4242, 100);
            float lo = SkiAbilityRules.LineOf(1000, hs).SpeedMps, hi = SkiAbilityRules.LineOf(1999, hs).SpeedMps;
            s_Check(hi > lo && math.abs(hi / lo - 1.05f / 0.95f) < 0.01f, W, $"speed inside blue: {lo:0.00} -> {hi:0.00} m/s, want x{1.05f / 0.95f:0.000}");
            Report.Add($"SA-3 boarders amp x{ampBoard / nBoard:0.000}, wave x{waveBoard / nBoard:0.000}; speed in blue {lo:0.00}-{hi:0.00} m/s for one hash");
        }

        // ---------------------------------------------------------------- SA-4

        private static void Sa4Lean()
        {
            const string W = "ability/SA-4";
            float[] want = { 15f, 19f, 23f, 25f };
            for (int t = 0; t < 4; t++)
                for (int k = 0; k < 2000; k++)
                {
                    SkiLine l = SkiAbilityRules.LineOf(t * 1000 + k % 1000, math.hash(new uint2((uint)k, (uint)t)));
                    float deg = math.degrees(l.LeanCapRad);
                    if (!s_Check(math.abs(deg - want[t]) < 1e-3f && deg <= SkiCarrierRules.MaxLeanDeg, W, $"tier {t} lean cap {deg:0.00}, want {want[t]}"))
                        return;
                }
        }

        // ---------------------------------------------------------------- SA-5

        private static void Sa5RunChoice()
        {
            const string W = "ability/SA-5";
            var bands = new List<sbyte> { 1, 2, 3, 4 };
            var reach = new List<bool> { true, true, true, true };
            var weights = new List<float>();
            var picks = new int[4];
            int n = 0;
            foreach (uint h in Hashes())
            {
                if (n >= 100000)
                    break;
                int skill = SkiAbilityRules.StartSkill(h, SkiAbilityRules.AgeAdult);
                weights.Clear();
                foreach (sbyte b in bands)
                    weights.Add(SkiAbilityRules.RouteWeight(skill, b, 0f, false));
                int k = SkiRunGraphRules.PickRoute(SkiAbilityRules.TierOf(skill), bands, reach, SkiAbilityRules.PickSeed(h, 123456u, 1u), weights);
                picks[k]++;
                n++;
            }
            for (int t = 0; t < 4; t++)
                s_Check(math.abs(picks[t] / (float)n - Mix[t]) < 0.05f, W, $"band {t + 1} picked {picks[t] / (float)n:0.000}, want {Mix[t]} +- 0.05");
            // S1b's uniform pick for comparison (the reason for the weights)
            var uni = new int[4];
            int m = 0;
            foreach (uint h in Hashes())
            {
                if (m >= 100000)
                    break;
                uni[SkiRunGraphRules.PickRoute(SkiCarrierRules.TierOf(h), bands, reach, h)]++;
                m++;
            }
            Report.Add($"SA-5 picks by band (one run each) {picks[0] / (float)n:0.000} / {picks[1] / (float)n:0.000} / {picks[2] / (float)n:0.000} / {picks[3] / (float)n:0.000}" +
                       $" vs mix 0.20 / 0.60 / 0.15 / 0.05; S1b uniform {uni[0] / (float)m:0.000} / {uni[1] / (float)m:0.000} / {uni[2] / (float)m:0.000} / {uni[3] / (float)m:0.000}");
        }

        // ---------------------------------------------------------------- SA-6

        private static void Sa6Soft()
        {
            const string W = "ability/SA-6";
            var rnd = new Unity.Mathematics.Random(0x5A6u);
            var bands = new List<sbyte>();
            var reach = new List<bool>();
            var weights = new List<float>();
            int outside = 0, none = 0, cases = 0;
            for (int c = 0; c < 20000; c++)
            {
                bands.Clear(); reach.Clear(); weights.Clear();
                int n = rnd.NextInt(1, 6);
                int skill = rnd.NextInt(0, 4000);
                for (int i = 0; i < n; i++)
                {
                    sbyte b = (sbyte)rnd.NextInt(-1, 5);
                    bands.Add(b);
                    reach.Add(rnd.NextFloat() < 0.7f);
                    weights.Add(SkiAbilityRules.RouteWeight(skill, b, rnd.NextFloat(0f, 3f), rnd.NextFloat() < 0.2f));
                }
                byte tier = SkiAbilityRules.TierOf(skill);
                uint seed = rnd.NextUInt();
                int u = SkiRunGraphRules.PickRoute(tier, bands, reach, seed);
                int w = SkiRunGraphRules.PickRoute(tier, bands, reach, seed, weights);
                cases++;
                if (w < 0)
                {
                    none++;
                    continue;
                }
                bool uClass1 = reach[u] && SkiCarrierRules.BandFits(tier, bands[u]);
                bool wClass1 = reach[w] && SkiCarrierRules.BandFits(tier, bands[w]);
                if (uClass1 != wClass1 || (!uClass1 && u != w))
                    outside++;
            }
            s_Check(none == 0, W, $"{none} of {cases} weighted picks refused (a soft preference never refuses)");
            s_Check(outside == 0, W, $"{outside} of {cases} weighted picks left the uniform pick's class");
            // a green skier at a top with only a black that leads home: the black (class 3, the easiest route home)
            int k = SkiRunGraphRules.PickRoute(0, new List<sbyte> { 3 }, new List<bool> { true }, 1u,
                                               new List<float> { SkiAbilityRules.RouteWeight(300, 3, 0f, false) });
            s_Check(k == 0, W, "a green skier with only a black home must still take it (plausibility over rules)");
            // PickTop: a weighted top choice stays in step 1 when step 1 has members; with null weights it is T317 exactly
            int topOut = 0, topSame = 0;
            for (int c = 0; c < 5000; c++)
            {
                int nr = rnd.NextInt(0, 4), nx = rnd.NextInt(1, 3);
                int skill = rnd.NextInt(0, 4000);
                byte tier = SkiAbilityRules.TierOf(skill);
                var rb = new List<sbyte>(); var rr = new List<bool>(); var rw = new List<float>();
                var xb = new List<sbyte>(); var xh = new List<bool>(); var xbusy = new List<bool>(); var xw = new List<float>();
                for (int i = 0; i < nr; i++) { sbyte b = (sbyte)rnd.NextInt(1, 5); rb.Add(b); rr.Add(rnd.NextFloat() < 0.8f); rw.Add(SkiAbilityRules.RouteWeight(skill, b, 0f, false)); }
                for (int i = 0; i < nx; i++) { sbyte b = (sbyte)rnd.NextInt(1, 5); xb.Add(b); xh.Add(rnd.NextFloat() < 0.8f); xbusy.Add(rnd.NextFloat() < 0.3f); xw.Add(SkiAbilityRules.TransferWeight(skill, b)); }
                uint seed = rnd.NextUInt();
                TopPick a = SkiRunGraphRules.PickTop(tier, rb, rr, xb, xh, xbusy, seed);
                TopPick b2 = SkiRunGraphRules.PickTop(tier, rb, rr, xb, xh, xbusy, seed, null, null);
                if (a.Kind == b2.Kind && a.Index == b2.Index)
                    topSame++;
                TopPick wt = SkiRunGraphRules.PickTop(tier, rb, rr, xb, xh, xbusy, seed, rw, xw);
                bool step1 = false;
                for (int i = 0; i < nr; i++) step1 |= rr[i] && SkiCarrierRules.BandFits(tier, rb[i]);
                for (int i = 0; i < nx; i++) step1 |= xh[i] && !xbusy[i] && SkiCarrierRules.BandFits(tier, xb[i]);
                if (step1)
                {
                    bool ok = wt.Kind == TopPickKind.Run ? rr[wt.Index] && SkiCarrierRules.BandFits(tier, rb[wt.Index])
                            : wt.Kind == TopPickKind.Transfer && xh[wt.Index] && !xbusy[wt.Index] && SkiCarrierRules.BandFits(tier, xb[wt.Index]);
                    if (!ok)
                        topOut++;
                }
                else if (wt.Kind != a.Kind || wt.Index != a.Index)
                    topOut++;   // outside step 1 the weights change nothing
            }
            s_Check(topOut == 0, W, $"{topOut} of 5000 weighted top picks left T317's step");
            s_Check(topSame == 5000, W, $"PickTop with null weights differs from T317's in {5000 - topSame} cases");
            Report.Add($"SA-6 {cases} weighted route picks, 0 refusals, 0 outside the class; 5000 top picks keep T317's steps");
        }

        // ---------------------------------------------------------------- SA-7

        private static void Sa7Boarders()
        {
            const string W = "ability/SA-7";
            int n = 0, boards = 0, flips = 0;
            foreach (uint h in Hashes())
            {
                n++;
                byte b0 = SkiAbilityRules.LineOf(SkiAbilityRules.StartSkill(h, SkiAbilityRules.AgeChild), h).Board;
                if (b0 != SkiCarrierRules.BoardNone)
                    boards++;
                // older, more lessons: the flag must not move
                foreach (int progress in new[] { 0, 500, 2500 })
                    for (byte a = 0; a < 4; a++)
                        if (SkiAbilityRules.LineOf(SkiAbilityRules.Effective(SkiAbilityRules.StartSkill(h, a), progress), h).Board != b0)
                            flips++;
            }
            s_Check(math.abs(boards / (float)n - SkiCarrierRules.BoarderShare) < 0.01f, W, $"boarder share {boards / (float)n:0.000}, want {SkiCarrierRules.BoarderShare}");
            s_Check(flips == 0, W, $"{flips} board flags changed with age or lessons (a skier came back as a snowboarder)");
            Report.Add($"SA-7 boarders {boards / (float)n:0.000}, 0 flips over ages x lessons");
        }

        // ---------------------------------------------------------------- SA-8

        private static void Sa8CrowdNovelty()
        {
            const string W = "ability/SA-8";
            var bands = new List<sbyte> { 2, 2 };
            var reach = new List<bool> { true, true };
            int skill = 1500;
            var w = new List<float> { SkiAbilityRules.RouteWeight(skill, 2, 0f, false), SkiAbilityRules.RouteWeight(skill, 2, 2f, false) };
            int first = 0, n = 50000;
            for (int i = 0; i < n; i++)
                if (SkiRunGraphRules.PickRoute(1, bands, reach, math.hash(new uint2((uint)i, 9u)), w) == 0)
                    first++;
            float want = 1f / (1f + SkiAbilityRules.CrowdFactor(2f));
            s_Check(math.abs(first / (float)n - want) < 0.01f, W, $"empty run share {first / (float)n:0.000}, want {want:0.000} (crowded run at load 2)");
            s_Check(math.abs(SkiAbilityRules.CrowdFactor(1f) - 0.5f) < 1e-5f && SkiAbilityRules.CrowdFactor(100f) >= SkiAbilityRules.CrowdFloor, W, "crowd factor 0.5 at the knee, floor");
            float fresh = SkiAbilityRules.RouteWeight(skill, 2, 0f, false), repeat = SkiAbilityRules.RouteWeight(skill, 2, 0f, true);
            s_Check(math.abs(repeat / fresh - SkiAbilityRules.NoveltyRepeat) < 1e-5f, W, "novelty: the run skied last weighs NoveltyRepeat");
            Report.Add($"SA-8 crowd: empty run {first / (float)n:0.000} vs one at load 2; novelty x{SkiAbilityRules.NoveltyRepeat}");
        }

        // ---------------------------------------------------------------- SA-9 the multi-season simulation

        private static void Sa9Seasons()
        {
            const string W = "ability/SA-9";
            const int residents = 20000, seasons = 12, share = SkiMoneyRules.LessonShareDefault;
            var start = new int[residents];
            var age = new byte[residents];
            var progress = new int[residents];
            var lastSeason = new int[residents];
            var days = new int[residents];
            var hash = new uint[residents];
            var took = new bool[residents];
            for (int i = 0; i < residents; i++)
            {
                hash[i] = SkiCarrierRules.SkierHash((ushort)(i * 7 + 13), (short)(i % 3000));
                uint u = math.hash(new uint2(hash[i], 77u)) % 100u;
                age[i] = u < 10 ? SkiAbilityRules.AgeChild : u < 20 ? SkiAbilityRules.AgeTeen : u < 85 ? SkiAbilityRules.AgeAdult : SkiAbilityRules.AgeElderly;
                days[i] = (int)(math.hash(new uint2(hash[i], 5u)) % 7u);   // 0..6 ski days a season (est)
            }
            int falls = 0, overCeiling = 0, nonTakerMoved = 0;
            var gainBySeason = new double[seasons];
            var takersBySeason = new int[seasons];
            var mixLog = new List<string>();
            // the cohort that starts green and takes lessons: its tier shares per season
            for (int s = 0; s < seasons; s++)
            {
                int seasonKey = SkiMoneyRules.SeasonKeyOf(2030 + s, 1);
                for (int i = 0; i < residents; i++)
                {
                    // aging every 4 seasons: a child becomes a teen, a teen an adult; adults past season 8 elderly for 1 in 10
                    if (s > 0 && s % 4 == 0)
                    {
                        if (age[i] == SkiAbilityRules.AgeChild) age[i] = SkiAbilityRules.AgeTeen;
                        else if (age[i] == SkiAbilityRules.AgeTeen) age[i] = SkiAbilityRules.AgeAdult;
                        else if (age[i] == SkiAbilityRules.AgeAdult && s >= 8 && hash[i] % 10u == 0u) age[i] = SkiAbilityRules.AgeElderly;
                    }
                    start[i] = SkiAbilityRules.StartSkill(hash[i], age[i]);
                    int before = progress[i];
                    for (int d = 0; d < days[i]; d++)
                    {
                        int dayKey = (2030 + s) * 1000 + d * 3 + 1;
                        if (!SkiMoneyRules.LessonRoll(i, dayKey, 0, share))
                            continue;
                        int was = progress[i];
                        int effWas = SkiAbilityRules.Effective(start[i], was);
                        progress[i] = SkiAbilityRules.AfterLesson(start[i], progress[i], lastSeason[i], seasonKey, age[i]);
                        lastSeason[i] = seasonKey;
                        took[i] = true;
                        if (progress[i] < was)
                            falls++;
                        // a lesson never lifts a skier past the ceiling (growing up may: a teen's nudge is the age's, not the school's)
                        int eff = SkiAbilityRules.Effective(start[i], progress[i]);
                        if (eff > math.max(SkiAbilityRules.LessonCeiling, effWas))
                            overCeiling++;
                    }
                    if (progress[i] > before)
                    {
                        gainBySeason[s] += progress[i] - before;
                        takersBySeason[s]++;
                    }
                    if (!took[i] && progress[i] != 0)
                        nonTakerMoved++;
                }
                if (s == 0 || s == 3 || s == 7 || s == seasons - 1)
                {
                    var tiers = new int[4];
                    int cohort = 0;
                    for (int i = 0; i < residents; i++)
                    {
                        if (!took[i] || SkiAbilityRules.TierOf(SkiAbilityRules.BaseSkill(hash[i])) != 0)
                            continue;
                        cohort++;
                        tiers[SkiAbilityRules.TierOf(SkiAbilityRules.Effective(start[i], progress[i]))]++;
                    }
                    mixLog.Add($"s{s + 1}: {cohort} green-born takers {tiers[0] * 100 / math.max(1, cohort)}/{tiers[1] * 100 / math.max(1, cohort)}/{tiers[2] * 100 / math.max(1, cohort)}/{tiers[3] * 100 / math.max(1, cohort)} %");
                }
            }
            s_Check(falls == 0, W, $"{falls} lessons lowered a progress");
            s_Check(overCeiling == 0, W, $"{overCeiling} skiers passed the lesson ceiling by lessons");
            s_Check(nonTakerMoved == 0, W, $"{nonTakerMoved} residents without a lesson moved");
            // greens who take lessons move up over the seasons: after 12 seasons most green-born lesson takers ski blue
            int greenBorn = 0, nowBlueUp = 0;
            for (int i = 0; i < residents; i++)
                if (took[i] && SkiAbilityRules.TierOf(SkiAbilityRules.BaseSkill(hash[i])) == 0 && age[i] == SkiAbilityRules.AgeAdult)
                {
                    greenBorn++;
                    if (SkiAbilityRules.TierOf(SkiAbilityRules.Effective(start[i], progress[i])) >= 1)
                        nowBlueUp++;
                }
            s_Check(greenBorn > 100 && nowBlueUp / (float)greenBorn > 0.5f, W, $"green-born adult lesson takers skiing blue or harder after {seasons} seasons: {nowBlueUp}/{greenBorn}");
            double g1 = gainBySeason[0] / math.max(1, takersBySeason[0]), gL = gainBySeason[seasons - 1] / math.max(1, takersBySeason[seasons - 1]);
            s_Check(g1 > gL && gL > 0, W, $"the gain per learning resident should shrink over the seasons: season 1 {g1:0.0}, season {seasons} {gL:0.0}");
            // one lesson a season from the middle of green: blue after about two seasons, not in one (400 points per first lesson, DECISIONS 763)
            int p = 0, seasonsToBlue = 0, mid = 500;
            for (int s = 1; s <= 20 && SkiAbilityRules.TierOf(SkiAbilityRules.Effective(mid, p)) == 0; s++)
            {
                p = SkiAbilityRules.AfterLesson(mid, p, s - 1, s);
                seasonsToBlue = s;
            }
            s_Check(seasonsToBlue == 2, W, $"a mid-green adult with one lesson a season turns blue after {seasonsToBlue} seasons, want 2 (DECISIONS 763)");
            Report.Add($"SA-9 {residents} residents x {seasons} seasons (lesson share {share} %): {string.Join("; ", mixLog)}; mean gain s1 {g1:0} pts, s{seasons} {gL:0} pts; " +
                       $"mid-green to blue in {seasonsToBlue} seasons at one lesson each; green-born adult takers now blue+ {nowBlueUp}/{greenBorn}");
        }

        // ---------------------------------------------------------------- SA-10

        private static void Sa10Seed()
        {
            const string W = "ability/SA-10";
            var bands = new List<sbyte> { 2, 2 };
            var reach = new List<bool> { true, true };
            uint h = SkiCarrierRules.SkierHash(999, 42);
            int skill = 1500, first = 0, last = -1, laps = 200;
            for (int lap = 0; lap < laps; lap++)
            {
                uint frame = (uint)(lap * 23400);   // a lap of S1a's SC-6
                var w = new List<float> { SkiAbilityRules.RouteWeight(skill, 2, 0f, last == 0), SkiAbilityRules.RouteWeight(skill, 2, 0f, last == 1) };
                int k = SkiRunGraphRules.PickRoute(1, bands, reach, SkiAbilityRules.PickSeed(h, frame, 1u), w);
                if (k == 0)
                    first++;
                last = k;
            }
            float share = first / (float)laps;
            s_Check(share > 0.3f && share < 0.7f, W, $"one skier, two equal runs, {laps} laps: first run {share:0.00} of the laps (S1b's hash pick: always the same)");
            s_Check(SkiAbilityRules.PickSeed(h, 5000u, 1u) == SkiAbilityRules.PickSeed(h, 5001u, 1u), W, "the seed must hold inside a frame window");
            Report.Add($"SA-10 one skier, two equal runs, {laps} laps: {share:0.00} / {1f - share:0.00}");
        }

        // ---------------------------------------------------------------- SA-11

        private static void Sa11LessonPoints()
        {
            const string W = "ability/SA-11";
            int prev = int.MaxValue;
            bool falling = true;
            for (int e = 0; e <= 4000; e += 50)
            {
                int pts = SkiAbilityRules.LessonPoints(e, false);
                falling &= pts <= prev;
                prev = pts;
            }
            s_Check(falling, W, "lesson points must not rise with the skill");
            s_Check(SkiAbilityRules.LessonPoints(0, false) == SkiAbilityRules.LessonGain, W, "a beginner's first lesson gives LessonGain");
            s_Check(SkiAbilityRules.LessonPoints(SkiAbilityRules.LessonCeiling, false) == 0 && SkiAbilityRules.LessonPoints(3900, false) == 0, W, "no points at or above the ceiling");
            s_Check(SkiAbilityRules.LessonPoints(600, true) == (int)math.round(SkiAbilityRules.LessonPoints(600, false) * SkiAbilityRules.RepeatShare) ||
                    math.abs(SkiAbilityRules.LessonPoints(600, true) - SkiAbilityRules.LessonPoints(600, false) * SkiAbilityRules.RepeatShare) <= 1f, W, "a second lesson in a season gives RepeatShare");
            s_Check(SkiAbilityRules.AfterLesson(500, -50, 0, 7) >= 0 && SkiAbilityRules.AfterLesson(500, 99999, 0, 7) == SkiAbilityRules.ProgressMax, W, "progress clamps");
            int a = SkiAbilityRules.AfterLesson(500, 0, 0, 7), b = SkiAbilityRules.AfterLesson(500, a, 7, 7), c = SkiAbilityRules.AfterLesson(500, a, 7, 8);
            s_Check(b - a < c - a && b > a, W, $"same season {b - a} pts < new season {c - a} pts");
        }

        // ---------------------------------------------------------------- SA-12

        private static void Sa12Weights()
        {
            const string W = "ability/SA-12";
            s_Check(math.abs(SkiAbilityRules.TransferWeight(1500, 2) - SkiAbilityRules.RouteWeight(1500, 2, 0f, false) * SkiAbilityRules.TransferShare) < 1e-6f, W,
                    "a transfer weighs TransferShare of a run of its band");
            s_Check(SkiAbilityRules.CeilingWeight(500, 3) == 0f && SkiAbilityRules.RouteWeight(500, 4, 0f, false) == 0f, W, "above the ceiling: weight 0");
            s_Check(SkiAbilityRules.CeilingWeight(1999, 3) > SkiAbilityRules.CeilingWeight(1000, 3), W, "the ceiling weight rises inside the tier");
            var w = new List<float> { 1f, 3f, 0f, 6f };
            var count = new int[4];
            int n = 100000;
            for (int i = 0; i < n; i++)
                count[SkiAbilityRules.WeightedPick(w, j => true, 4, (uint)i * 2654435761u)]++;
            s_Check(count[2] == 0, W, "a zero weight is never picked");
            s_Check(math.abs(count[0] / (float)n - 0.1f) < 0.01f && math.abs(count[1] / (float)n - 0.3f) < 0.01f && math.abs(count[3] / (float)n - 0.6f) < 0.01f, W,
                    $"weighted pick shares {count[0] / (float)n:0.000} / {count[1] / (float)n:0.000} / {count[3] / (float)n:0.000}, want 0.1 / 0.3 / 0.6");
            s_Check(SkiAbilityRules.WeightedPick(w, j => false, 4, 1u) == -1, W, "no eligible index: -1");
        }

        // ---------------------------------------------------------------- SA-13 the life simulation (T331)

        private const int DaysPerYear = 12, TeenDay = 21, AdultDay = 36, ElderDay = 84, LessonPhase = 6, LastDay = 132;

        private static byte AgeAt(int day) =>
            day < TeenDay ? SkiAbilityRules.AgeChild : day < AdultDay ? SkiAbilityRules.AgeTeen : day < ElderDay ? SkiAbilityRules.AgeAdult : SkiAbilityRules.AgeElderly;

        /// <summary>One life of a resident who grew up here: skill at each day (index = day), lessons in the middle of season s (day 12 s + 6)
        /// when <paramref name="takes"/> says so and the citizen is at least <paramref name="firstDay"/> days old.</summary>
        private static int[] Life(int start, Func<int, bool> takes, int firstDay)
        {
            var skill = new int[LastDay + 1];
            int progress = 0, last = 0;
            for (int day = 0; day <= LastDay; day++)
            {
                int s = day / DaysPerYear;
                if (day % DaysPerYear == LessonPhase && day >= firstDay && takes(s))
                {
                    progress = SkiAbilityRules.AfterLesson(start, progress, last, s + 1, AgeAt(day));
                    last = s + 1;
                }
                skill[day] = SkiAbilityRules.Effective(start, progress);
            }
            return skill;
        }

        private static int FirstBlack(int[] skill)
        {
            for (int d = 0; d < skill.Length; d++)
                if (SkiAbilityRules.TierOf(skill[d]) >= SkiCarrierRules.TierBlack)
                    return d;
            return -1;
        }

        private static readonly string[] TierName = { "green", "blue", "black", "double black" };

        private static string At(int[] skill, int day) => $"{TierName[SkiAbilityRules.TierOf(skill[day])]} {skill[day]}";

        private static void Sa13Life()
        {
            const string W = "ability/SA-13";
            // the skill just before each birthday (lessons taken before it count)
            var starts = new (string Name, int Skill)[] { ("low green", 150), ("mid green", 500), ("high green", 850), ("blue (15 %)", 1300) };
            var plans = new (string Name, Func<int, bool> Takes, int From)[]
            {
                ("every season from birth", s => true, 0),
                ("every other season from birth", s => s % 2 == 0, 0),
                ("every season from teen (children ski only within 900 m on foot)", s => true, TeenDay),
                ("none", s => false, 0),
            };
            Report.Add($"SA-13 life simulation, grew up here: {DaysPerYear} days a year, teen day {TeenDay}, adult {AdultDay}, elderly {ElderDay}, " +
                       $"lesson at day 12 s + {LessonPhase}, youth x{SkiAbilityRules.YouthLessonScale}, lesson gain {SkiAbilityRules.LessonGain}");
            Report.Add("SA-13 | start | lessons | teen (day 21) | adult (day 36) | elderly (day 84) | first black |");
            foreach (var st in starts)
                foreach (var pl in plans)
                {
                    int[] life = Life(st.Skill, pl.Takes, pl.From);
                    int black = FirstBlack(life);
                    Report.Add($"SA-13 | {st.Name} {st.Skill} | {pl.Name} | {At(life, TeenDay)} | {At(life, AdultDay)} | {At(life, ElderDay)} | " +
                               (black < 0 ? $"never by day {LastDay}" : $"day {black} ({AgeName(black)})") + " |");
                }

            // the owner's targets, mid green
            int[] every = Life(500, s => true, 0), other = Life(500, s => s % 2 == 0, 0), none = Life(500, s => false, 0);
            s_Check(SkiAbilityRules.TierOf(every[TeenDay]) == SkiCarrierRules.TierBlue, W, $"mid green, a lesson every season: {At(every, TeenDay)} as a teen, want blue");
            s_Check(SkiAbilityRules.TierOf(every[AdultDay]) == SkiCarrierRules.TierBlue && every[AdultDay] >= 1600, W,
                    $"mid green, a lesson every season: {At(every, AdultDay)} as an adult, want high blue (>= 1600)");
            int b = FirstBlack(every);
            s_Check(b > AdultDay && b <= AdultDay + 2 * DaysPerYear, W, $"mid green, a lesson every season: black on day {b}, want within two seasons of adulthood (day {AdultDay}..{AdultDay + 2 * DaysPerYear})");
            s_Check(SkiAbilityRules.TierOf(other[ElderDay + 2 * DaysPerYear]) == SkiCarrierRules.TierBlue, W,
                    $"mid green, a lesson every other season: {At(other, ElderDay + 2 * DaysPerYear)} two seasons into old age, want blue (blue for life)");
            s_Check(SkiAbilityRules.TierOf(none[LastDay]) == SkiCarrierRules.TierGreen, W, $"mid green, no lessons: {At(none, LastDay)} on day {LastDay}, want green");
            bool rising = true;
            for (int d = 1; d <= LastDay; d++)
                rising &= every[d] >= every[d - 1];
            s_Check(rising && every[LastDay] <= SkiAbilityRules.LessonCeiling, W, "a life's skill never falls and lessons never pass the top of black");

            // a cohort: 20,000 residents who grew up here, starts from MixLocal, a lesson in a season with chance p (by hash)
            foreach (int from in new[] { 0, TeenDay })
                foreach (int pct in new[] { 100, 60, 30 })
                {
                    var tiers = new int[4];
                    int n = 20000;
                    for (int i = 0; i < n; i++)
                    {
                        uint h = SkiCarrierRules.SkierHash((ushort)(i * 13 + 7), (short)(i % 2000));
                        int start = SkiAbilityRules.StartSkill(h, SkiAbilityRules.AgeChild, SkiAbilityRules.OriginLocal);
                        int[] life = Life(start, s => math.hash(new uint3(h, (uint)s, 0x7E550u)) % 100u < (uint)pct, from);
                        tiers[SkiAbilityRules.TierOf(life[ElderDay])]++;
                    }
                    Report.Add($"SA-13 cohort {n}, lesson chance {pct} % a season from {(from == 0 ? "birth" : "teen")}: at day {ElderDay} " +
                               $"{tiers[0] * 100.0 / n:0.0} / {tiers[1] * 100.0 / n:0.0} / {tiers[2] * 100.0 / n:0.0} / {tiers[3] * 100.0 / n:0.0} % green / blue / black / double black");
                    if (from == 0 && pct == 100)
                        s_Check(tiers[2] > 0 && tiers[3] == 0, W, "a lesson every season from birth takes some locals to black, none to double black");
                }
        }

        private static string AgeName(int day) =>
            day < TeenDay ? "child" : day < AdultDay ? "teen" : day < ElderDay ? $"adult, {(day - AdultDay) / (float)DaysPerYear:0.0} seasons in" : $"elderly, {(day - ElderDay) / (float)DaysPerYear:0.0} seasons in";

        // ---------------------------------------------------------------- SA-14 who the skier is (T331)

        private static void Sa14Origin()
        {
            const string W = "ability/SA-14";
            s_Check(SkiAbilityRules.OriginOf(true, true) == SkiAbilityRules.OriginTourist && SkiAbilityRules.OriginOf(false, true) == SkiAbilityRules.OriginLocal &&
                    SkiAbilityRules.OriginOf(false, false) == SkiAbilityRules.OriginMovedIn, W, "OriginOf: tourist first, then the Local bit, else moved here");
            // BirthSystem writes m_BirthDay 0; HouseholdInitializeSystem writes the age-group code 1-4 (adult, child or teen, elderly, adult)
            s_Check(SkiAbilityRules.IsNewborn(0, SkiAbilityRules.AgeChild, false), W, "a baby (m_BirthDay 0, child) is a newborn");
            bool immigrant = false;
            for (short code = 1; code <= 4; code++)
                immigrant |= SkiAbilityRules.IsNewborn(code, SkiAbilityRules.AgeChild, false);
            s_Check(!immigrant, W, "an immigrant's age-group code 1-4 must not read as a newborn");
            s_Check(!SkiAbilityRules.IsNewborn(0, SkiAbilityRules.AgeChild, true) && !SkiAbilityRules.IsNewborn(0, SkiAbilityRules.AgeAdult, false), W,
                    "a tourist or commuter, or an adult, is never a newborn");
            // youth lessons: YouthLessonScale of an adult's, and never past the ceiling from anywhere below it
            int adult = SkiAbilityRules.LessonPoints(600, false), youth = SkiAbilityRules.LessonPoints(600, false, SkiAbilityRules.AgeTeen);
            s_Check(math.abs(youth - adult * SkiAbilityRules.YouthLessonScale) <= 1f && SkiAbilityRules.LessonPoints(600, false, SkiAbilityRules.AgeElderly) == adult, W,
                    $"a teen's lesson {youth} pts vs an adult's {adult}: want x{SkiAbilityRules.YouthLessonScale}; the elderly learn like adults");
            int over = 0;
            for (int e = 0; e < SkiAbilityRules.LessonCeiling; e += 7)
                if (e + SkiAbilityRules.LessonPoints(e, false, SkiAbilityRules.AgeChild) > SkiAbilityRules.LessonCeiling)
                    over++;
            s_Check(over == 0, W, $"{over} youth lessons passed the lesson ceiling");
            Report.Add($"SA-14 origins, newborn test, youth lesson {youth} vs adult {adult} pts at skill 600");
        }

        // ---------------------------------------------------------------- SA-15 aging never undoes lessons (T331 review)

        private static void Sa15AgingKeepsLessons()
        {
            const string W = "ability/SA-15";
            int youthDrops = 0, elderDrops = 0, cases = 0, elderNoProgressLower = 0;
            foreach (uint h in Hashes())
                foreach (byte origin in new[] { SkiAbilityRules.OriginMovedIn, SkiAbilityRules.OriginTourist, SkiAbilityRules.OriginLocal })
                    foreach (int p in new[] { 0, 1, 250, 900, 2000 })
                    {
                        cases++;
                        int child = SkiAbilityRules.SkillOf(h, SkiAbilityRules.AgeChild, origin, p);
                        int teen = SkiAbilityRules.SkillOf(h, SkiAbilityRules.AgeTeen, origin, p);
                        int adult = SkiAbilityRules.SkillOf(h, SkiAbilityRules.AgeAdult, origin, p);
                        int elder = SkiAbilityRules.SkillOf(h, SkiAbilityRules.AgeElderly, origin, p);
                        if (teen < child || adult < teen)
                            youthDrops++;
                        if (p > 0 && elder < adult)
                            elderDrops++;
                        if (p == 0 && elder < adult)
                            elderNoProgressLower++;
                    }
            s_Check(youthDrops == 0, W, $"{youthDrops} of {cases} cases fell growing up (child to teen to adult)");
            s_Check(elderDrops == 0, W, $"{elderDrops} of {cases} cases with lesson progress fell on turning elderly");
            // the owner's case: a mid-green adult who moved here, blue through two lessons, turns elderly
            uint hb = 0;
            foreach (uint h in Hashes())
                if (SkiAbilityRules.StartSkill(h, SkiAbilityRules.AgeAdult) is int s0 && s0 >= 400 && s0 <= 600) { hb = h; break; }
            int start = SkiAbilityRules.StartSkill(hb, SkiAbilityRules.AgeAdult);
            int prog = SkiAbilityRules.AfterLesson(start, 0, 0, 1);
            prog = SkiAbilityRules.AfterLesson(start, prog, 1, 2);
            int asAdult = SkiAbilityRules.SkillOf(hb, SkiAbilityRules.AgeAdult, SkiAbilityRules.OriginMovedIn, prog);
            int asElder = SkiAbilityRules.SkillOf(hb, SkiAbilityRules.AgeElderly, SkiAbilityRules.OriginMovedIn, prog);
            s_Check(SkiAbilityRules.TierOf(asAdult) == SkiCarrierRules.TierBlue && SkiAbilityRules.TierOf(asElder) == SkiCarrierRules.TierBlue && asElder >= asAdult, W,
                    $"a resident blue through lessons ({asAdult}) is {asElder} after turning elderly, want blue and not lower");
            Report.Add($"SA-15 {cases} hash x origin x progress cases: 0 falls growing up, 0 falls on turning elderly with progress; " +
                       $"without progress the elderly nudge still lowers {elderNoProgressLower} (no lesson to undo); blue through lessons {asAdult} -> elderly {asElder}");
        }

        // ---------------------------------------------------------------- SA-16 practice (T332, DECISIONS 770)

        /// <summary>Ski days of a season in this model: the winter's days 12 s + 4 .. 12 s + 7 (12 days a year: one game day per month, a
        /// four-month winter); "daily skiing" skis all of them.</summary>
        private const int WinterFirst = 4, WinterDays = 4;

        /// <summary>One life with lessons (as Life) and practice: on each ski day (from <paramref name="firstDay"/>) the lesson of the day
        /// first (day 12 s + 6, when <paramref name="takes"/>), then the day's practice.</summary>
        private static int[] LifePractice(int start, Func<int, bool> takes, int firstDay, bool skis)
        {
            var skill = new int[LastDay + 1];
            int progress = 0, last = 0, spare = 0;
            for (int day = 0; day <= LastDay; day++)
            {
                int s = day / DaysPerYear, inYear = day % DaysPerYear;
                bool winter = inYear >= WinterFirst && inYear < WinterFirst + WinterDays && day >= firstDay;
                if (winter && inYear == LessonPhase && takes(s))
                {
                    progress = SkiAbilityRules.AfterLesson(start, progress, last, s + 2030, AgeAt(day));
                    last = s + 2030;
                }
                if (winter && skis)
                    progress = SkiAbilityRules.AfterPractice(start, progress, spare, s + 2030, AgeAt(day), out spare);
                skill[day] = SkiAbilityRules.Effective(start, progress);
            }
            return skill;
        }

        private static void Sa16Practice()
        {
            const string W = "ability/SA-16";
            // the rule
            int prev = int.MaxValue;
            bool falling = true;
            for (int e = 0; e <= 4000; e += 25)
            {
                int pts = SkiAbilityRules.PracticePoints(e, SkiAbilityRules.AgeAdult);
                falling &= pts <= prev;
                prev = pts;
            }
            s_Check(falling && SkiAbilityRules.PracticePoints(0, SkiAbilityRules.AgeAdult) == SkiAbilityRules.PracticeGain &&
                    SkiAbilityRules.PracticePoints(SkiAbilityRules.PracticeCeiling, SkiAbilityRules.AgeAdult) == 0, W,
                    "practice points fall with the skill: PracticeGain at 0, nothing at the practice ceiling");
            s_Check(SkiAbilityRules.PracticePoints(0, SkiAbilityRules.AgeTeen) == (int)math.round(SkiAbilityRules.PracticeGain * SkiAbilityRules.YouthLessonScale), W,
                    "children and teens practice at YouthLessonScale");
            // the season cap, a new season, an unknown season, another build's spare
            int p = 0, spare = 0, days = 0;
            for (int d = 0; d < 50; d++, days++)
                p = SkiAbilityRules.AfterPractice(500, p, spare, 2031, SkiAbilityRules.AgeAdult, out spare);
            s_Check(p == SkiAbilityRules.PracticeSeasonCap && SkiAbilityRules.PracticeThisSeason(spare, 2031) == SkiAbilityRules.PracticeSeasonCap, W,
                    $"50 ski days in one season added {p} pts, want the season cap {SkiAbilityRules.PracticeSeasonCap}");
            int p2 = SkiAbilityRules.AfterPractice(500, p, spare, 2032, SkiAbilityRules.AgeAdult, out int spare2);
            s_Check(p2 > p && SkiAbilityRules.PracticeThisSeason(spare2, 2032) == p2 - p && SkiAbilityRules.PracticeThisSeason(spare2, 2031) == 0, W,
                    "a new season starts a new cap");
            s_Check(SkiAbilityRules.AfterPractice(500, 300, 77, 0, SkiAbilityRules.AgeAdult, out int keep) == 300 && keep == 77, W,
                    "an unknown season adds nothing and keeps the spare");
            s_Check(SkiAbilityRules.PracticeThisSeason(-77, 2031) == 0 && SkiAbilityRules.PracticeThisSeason(2031 * SkiAbilityRules.PracticePack + 900, 2031) == SkiAbilityRules.PracticeSeasonCap, W,
                    "a negative or over-cap spare reads as nothing / the cap");
            // practice alone never passes the practice ceiling, and a season of practice adds less than one lesson at the same skill
            int over = 0, outrun = 0;
            for (int e = 0; e < SkillMax(); e += 37)
                foreach (byte age in new[] { SkiAbilityRules.AgeChild, SkiAbilityRules.AgeAdult })
                {
                    int sp = 0, pr = 0;
                    for (int d = 0; d < WinterDays; d++)
                        pr = SkiAbilityRules.AfterPractice(e, pr, sp, 2040, age, out sp);
                    if (e < SkiAbilityRules.PracticeCeiling && e + pr > SkiAbilityRules.PracticeCeiling)
                        over++;
                    if (pr > 0 && pr > SkiAbilityRules.LessonPoints(e, false, age))
                        outrun++;
                }
            s_Check(over == 0, W, $"{over} practice seasons passed the practice ceiling");
            s_Check(outrun == 0, W, $"{outrun} practice seasons ({WinterDays} ski days) added more than one lesson at the same skill");

            // the life table with daily skiing (every winter day), grew up here
            var starts = new (string Name, int Skill)[] { ("low green", 150), ("mid green", 500), ("high green", 850), ("blue (15 %)", 1300) };
            var plans = new (string Name, Func<int, bool> Takes)[] { ("lessons every season", s => true), ("lessons every other season", s => s % 2 == 0), ("no lessons", s => false) };
            Report.Add($"SA-16 life with daily skiing ({WinterDays} winter days a season, practice {SkiAbilityRules.PracticeGain} pts a day slowing to 0 at " +
                       $"{SkiAbilityRules.PracticeCeiling}, cap {SkiAbilityRules.PracticeSeasonCap} a season, youth x{SkiAbilityRules.YouthLessonScale})");
            Report.Add("SA-16 | start | lessons | skis from | teen (day 21) | adult (day 36) | elderly (day 84) | first black |");
            foreach (var st in starts)
                foreach (int from in new[] { 0, TeenDay })
                    foreach (var pl in plans)
                    {
                        int[] life = LifePractice(st.Skill, pl.Takes, from, true);
                        int black = FirstBlack(life);
                        Report.Add($"SA-16 | {st.Name} {st.Skill} | {pl.Name} | {(from == 0 ? "birth" : "teen")} | {At(life, TeenDay)} | {At(life, AdultDay)} | {At(life, ElderDay)} | " +
                                   (black < 0 ? $"never by day {LastDay}" : $"day {black} ({AgeName(black)})") + " |");
                    }
            // targets, mid green: practice alone moves a skier (green to blue within a few seasons) but stays below lessons at every age
            int[] practiceOnly = LifePractice(500, s => false, 0, true), lessonsOnly = LifePractice(500, s => true, 0, false),
                  both = LifePractice(500, s => true, 0, true), adultPractice = LifePractice(500, s => false, AdultDay, true);
            s_Check(practiceOnly[AdultDay] > 500 && practiceOnly[ElderDay] < lessonsOnly[ElderDay] && practiceOnly[AdultDay] < lessonsOnly[AdultDay], W,
                    $"practice alone {practiceOnly[AdultDay]} / {practiceOnly[ElderDay]} at 36 / 84 should move but stay below lessons alone {lessonsOnly[AdultDay]} / {lessonsOnly[ElderDay]}");
            s_Check(practiceOnly[LastDay] <= SkiAbilityRules.PracticeCeiling, W, $"practice alone reached {practiceOnly[LastDay]}, past the practice ceiling");
            int bothBlack = FirstBlack(both), lessonBlack = FirstBlack(lessonsOnly);
            s_Check(bothBlack > 0 && bothBlack <= lessonBlack, W, $"lessons + daily skiing turn black on day {bothBlack}, lessons alone on day {lessonBlack}: practice must not slow it");
            int seasonsToBlue = -1;
            for (int d = AdultDay; d <= LastDay; d++)
                if (SkiAbilityRules.TierOf(adultPractice[d]) >= SkiCarrierRules.TierBlue) { seasonsToBlue = (d - AdultDay + DaysPerYear - 1) / DaysPerYear; break; }
            s_Check(seasonsToBlue > 0 && seasonsToBlue <= 5, W, $"a mid-green adult who only skis turns blue after {seasonsToBlue} seasons, want within 5 (visible in a play session)");
            Report.Add($"SA-16 mid green: practice alone {At(practiceOnly, AdultDay)} at 36, {At(practiceOnly, ElderDay)} at 84; lessons alone black day {lessonBlack}, " +
                       $"with daily skiing day {bothBlack}; a mid-green adult who only skis is blue after {seasonsToBlue} season(s)");
        }

        private static int SkillMax() => SkiAbilityRules.SkillMax;
    }
}
