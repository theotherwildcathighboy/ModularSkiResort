// r103 hub rules: B5b problem gains (DECISIONS 397) and T147 planner band counts. A `public static class HubGainTests` with `Run(check)`,
// called from Program.Main. Checks:
// HG-1 GainOrNone: a what-if is a gain only above the attraction now.
// HG-2 SummitLodgeNotLiftServed: AttractionWithLadder in summer = the hand ladder (27 -> 47) and = a direct Compute with the lodge served;
//      winter gives the same A back (no gain).
// HG-3 LiftNoPower: AttractionIfLiftPowered = a direct Compute on the edited inputs; a lift whose power adds a served run gains more than
//      the lift alone; refusals (-1) for bad input.
// HG-4 the chain the attraction system runs: LiftServedRule.AssignLinked with the lift powered, then the what-if.
// HG-5 HubProblems.Build carries the gains on the two rows, and 0 / the struct default reads none.
// HG-6 cost: the what-if as the attraction system runs it (AssignLinked on the newly powered lifts alone, the union with the runs served
//      now, Compute) on a 64-run, 16-lift linked city (report-only INFO line, budget 0.1 ms, guard 0.3 ms). HG-4b there: that union = a full re-run.
// HG-7 T147 PlanCountBand: a cat track counts as a green trail, a piste keeps its band.
// HG-8 fuzz (fixed seed): on random linked cities (node heights and caps, climbing cat tracks, several chords, shared tops, trams, a
//      second area, unfinished lifts, several bases) the union (served now, or by the newly powered lifts alone) = a full re-run, for
//      one base powered and for every no-power base at once (the folded rows' "all powered").
// HG-9 the rows' rules: ShowsNoPower, PowerFixes (a destroyed station reads NoPower; power does not fix it), IsSavedLastMonth.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;
using Random = System.Random;

namespace ResortBatch
{
    public static class HubGainTests
    {
        private const string W = "hub gains";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Gains();
            Summit();
            NoPowerGain();
            Chain();
            Rows();
            Cost();
            PlanBands();
            UnionFuzz();
            RowRules();
            s_Check = null;
        }

        private static void Check(bool ok, string msg) => s_Check(ok, W, msg);

        private static void Eq(int got, int want, string what) => Check(got == want, $"{what} = {got}, want {want}");

        private static void Gains()
        {
            Eq(HubRules.GainOrNone(50, 44), 50, "HG-1 GainOrNone(50, 44)");
            Eq(HubRules.GainOrNone(44, 44), -1, "HG-1 GainOrNone(44, 44) (no change is no gain)");
            Eq(HubRules.GainOrNone(40, 44), -1, "HG-1 GainOrNone(40, 44)");
            Eq(HubRules.GainOrNone(0, 0), -1, "HG-1 GainOrNone(0, 0)");
            Eq(HubRules.GainOrNone(-1, 10), -1, "HG-1 GainOrNone(-1, 10)");
        }

        private static SkiResortScore.RunInput Run(byte band, double areaM2, double top, double bottom, double open, bool served) =>
            new SkiResortScore.RunInput
            {
                Kind = SkiResortScore.KindGroomed, State = SkiResortScore.BandState.Rated, Band = band, AreaM2 = areaM2, Served = served,
                OpenFactor = open, TopM = top, BottomM = bottom,
            };

        /// <summary>Groomed Green 2 ha 1150/1000, Groomed Blue 2.5 ha 1250/1000, Groomed Blue 2 ha 1250/1050 (HubRulesTests' Small).</summary>
        private static List<SkiResortScore.RunInput> Small(double open, bool served) => new List<SkiResortScore.RunInput>
        {
            Run(SkiResortScore.BandGreen, 20000, 1150, 1000, open, served),
            Run(SkiResortScore.BandBlue, 25000, 1250, 1000, open, served),
            Run(SkiResortScore.BandBlue, 20000, 1250, 1050, open, served),
        };

        private static SkiResortScore.AreaInput Area(List<SkiResortScore.LodgeInput> lodges) => new SkiResortScore.AreaInput
        {
            ActiveLodges = lodges != null ? lodges.Count : 1, InactiveLodges = 0, Efficiency = 1.0, Lodges = lodges,
            Settings = new SkiResortScore.ScoreSettings { K = 4, BackcountryPercent = 40, SnowGating = true },
        };

        private static List<SkiResortScore.LiftInput> OneLift(bool powered) => new List<SkiResortScore.LiftInput>
        {
            new SkiResortScore.LiftInput { Complete = true, Powered = powered, TypeIndex = 0 },
        };

        private static List<SkiResortScore.LodgeInput> Lodges(bool summitServed) => new List<SkiResortScore.LodgeInput>
        {
            new SkiResortScore.LodgeInput { LodgeIndex = 0, SummitServed = false },          // A-frame: mu 0.5 either way
            new SkiResortScore.LodgeInput { LodgeIndex = 3, SummitServed = summitServed },   // summit lodge: mu 0.5, 1.0 summit-served
        };

        private static void Summit()
        {
            Check(SkiCatalog.Lodges.Count > 3 && SkiCatalog.Lodges[3].MuSummit > SkiCatalog.Lodges[3].Mu,
                  "HG-2 catalog row 3 (summit) counts more summit-served");
            // Summer (every run closed: no counted run). S = 1.5 (one fixed-grip lift x 0.25), K sqrt(S) = 4.898979.
            // Ladder unserved: best summit 40 x 0.5 = 20, extra A-frame 4 x 0.5 = 2: 22 -> A 27. Served: 40 x 1.0 + 2 = 42 -> A 47.
            var area = Area(Lodges(false));
            SkiResortScore.Result r = SkiResortScore.Compute(in area, Small(0.0, true), OneLift(true), null);
            Check((r.Flags & SkiResortScore.ScoreFlags.SummerMode) != 0, "HG-2 summer fixture is in summer mode");
            Eq(r.Attraction, 27, "HG-2 summer attraction, summit lodge not served");
            int ifServed = HubRules.AttractionWithLadder(in r, Lodges(true));
            Eq(ifServed, 47, "HG-2 AttractionWithLadder(summit lodge served)");
            var areaServed = Area(Lodges(true));
            Eq(ifServed, SkiResortScore.Compute(in areaServed, Small(0.0, true), OneLift(true), null).Attraction,
               "HG-2 what-if = Compute with the lodge served");
            Eq(HubRules.GainOrNone(ifServed, r.Attraction), 47, "HG-2 the summer gain");
            Eq(HubRules.AttractionWithLadder(in r, Lodges(false)), r.Attraction, "HG-2 the unchanged ladder gives A back");
            // Winter (runs open): mu is 1 for every lodge, so summit service changes nothing.
            var winter = Area(Lodges(false));
            SkiResortScore.Result w = SkiResortScore.Compute(in winter, Small(1.0, true), OneLift(true), null);
            Check((w.Flags & SkiResortScore.ScoreFlags.SummerMode) == 0, "HG-2 winter fixture is not in summer mode");
            Eq(HubRules.AttractionWithLadder(in w, Lodges(true)), w.Attraction, "HG-2 winter: served or not, the same A");
            Eq(HubRules.GainOrNone(HubRules.AttractionWithLadder(in w, Lodges(true)), w.Attraction), -1, "HG-2 winter: no gain line");
        }

        private static void NoPowerGain()
        {
            var area = Area(null);
            var runScratch = new List<SkiResortScore.RunInput>();
            var liftScratch = new List<SkiResortScore.LiftInput>();
            // Now: the lift has no power and no run is served.
            List<SkiResortScore.RunInput> runs = Small(1.0, false);
            SkiResortScore.Result now = SkiResortScore.Compute(in area, runs, OneLift(false), null);
            // Powered, the lift serves run 0 only.
            var served = new List<bool> { true, false, false };
            int whatIf = HubRules.AttractionIfLiftPowered(in area, runs, served, OneLift(false), new List<bool> { true }, runScratch, liftScratch);
            List<SkiResortScore.RunInput> edited = Small(1.0, false);
            SkiResortScore.RunInput e0 = edited[0];
            e0.Served = true;
            edited[0] = e0;
            int direct = SkiResortScore.Compute(in area, edited, OneLift(true), null).Attraction;
            Eq(whatIf, direct, "HG-3 what-if = Compute on the edited inputs (lift powered, run 0 served)");
            // The lift alone (power, no new served run).
            int liftOnly = HubRules.AttractionIfLiftPowered(in area, runs, new List<bool> { false, false, false }, OneLift(false),
                                                            new List<bool> { true }, runScratch, liftScratch);
            Eq(liftOnly, SkiResortScore.Compute(in area, runs, OneLift(true), null).Attraction, "HG-3 lift only = Compute with the lift powered");
            Check(liftOnly > now.Attraction, $"HG-3 the lift value alone is a gain ({liftOnly} > {now.Attraction})");
            Check(whatIf > liftOnly, $"HG-3 a lift whose power adds a served run gains more than its lift value ({whatIf} > {liftOnly})");
            // The inputs are not touched.
            Check(!runs[0].Served, "HG-3 the run list is left as it was");
            // Refusals.
            Eq(HubRules.AttractionIfLiftPowered(in area, runs, served, OneLift(false), new List<bool> { false }, runScratch, liftScratch), -1,
               "HG-3 no lift flagged");
            var open = new List<SkiResortScore.LiftInput> { new SkiResortScore.LiftInput { Complete = false, Powered = false } };
            Eq(HubRules.AttractionIfLiftPowered(in area, runs, served, open, new List<bool> { true }, runScratch, liftScratch), -1,
               "HG-3 an unfinished lift has no honest number");
            Eq(HubRules.AttractionIfLiftPowered(in area, runs, new List<bool> { true }, OneLift(false), new List<bool> { true }, runScratch,
                                                liftScratch), -1, "HG-3 a served list of another length");
            Eq(HubRules.AttractionIfLiftPowered(in area, null, served, OneLift(false), new List<bool> { true }, runScratch, liftScratch), -1,
               "HG-3 null runs");
        }

        private static float2[] Rect(float x0, float z0, float x1, float z1) =>
            new[] { new float2(x0, z0), new float2(x1, z0), new float2(x1, z1), new float2(x0, z1) };

        /// <summary>One lift along x = 0 from z 0 to 1000, its top at y 1500.</summary>
        private static LiftServedRule.Lift Lift(LiftPower power, int firstChord, EntityRef id, EntityRef baseRef) => new LiftServedRule.Lift
        {
            Id = id, Base = baseRef, Top = id, Complete = true, Power = power, TopY = 1500f, FirstChord = firstChord, ChordCount = 1,
            TopXZ = new float2(0f, 1000f),
        };

        private static void Chain()
        {
            // Run 0's top sits on the line (served when powered); runs 1 and 2 are far away.
            var tops = new List<float3> { new float3(10f, 1300f, 500f), new float3(5000f, 1300f, 500f), new float3(6000f, 1300f, 500f) };
            var chords = new List<LiftServedRule.Chord> { new LiftServedRule.Chord { A = new float2(0f, 0f), B = new float2(0f, 1000f) } };
            var a = new EntityRef(10, 1);
            var lifts = new List<LiftServedRule.Lift> { Lift(LiftPower.NoPower, 0, a, a) };
            var links = new LiftServedRule.RunLinks();   // not built: no downhill links
            var serving = new List<int>();
            var count = new List<int>();
            var root = new List<int>();
            var via = new List<int>();
            var dist = new List<float>();
            LiftServedRule.AssignLinked(tops, links, lifts, chords, serving, dist, count, root, via);
            Check(root.Count == 3 && root[0] < 0, "HG-4 unpowered: run 0 not served");
            LiftServedRule.Lift p = lifts[0];
            p.Power = LiftPower.Powered;
            lifts[0] = p;
            LiftServedRule.AssignLinked(tops, links, lifts, chords, serving, dist, count, root, via);
            Check(root.Count == 3 && root[0] == 0 && root[1] < 0 && root[2] < 0, "HG-4 powered: run 0 served directly, 1 and 2 not");
            var servedIf = new List<bool>();
            for (int i = 0; i < root.Count; i++)
                servedIf.Add(root[i] >= 0);
            var area = Area(null);
            int whatIf = HubRules.AttractionIfLiftPowered(in area, Small(1.0, false), servedIf, OneLift(false), new List<bool> { true },
                                                          new List<SkiResortScore.RunInput>(), new List<SkiResortScore.LiftInput>());
            List<SkiResortScore.RunInput> edited = Small(1.0, false);
            SkiResortScore.RunInput e0 = edited[0];
            e0.Served = true;
            edited[0] = e0;
            Eq(whatIf, SkiResortScore.Compute(in area, edited, OneLift(true), null).Attraction, "HG-4 chain what-if = Compute on the edited inputs");
        }

        private static void Rows()
        {
            var o = new List<HubProblem>();
            var input = new HubProblemInput
            {
                Lodges = 2, LodgesActive = 2, EfficiencyPct = 100, LiftRows = 3, Runs = 3, AttractionFull = -1, IfOneLodge = -1, IfLodgesOn = -1,
                Attraction = 44,
                Lifts = new List<HubProblemLift>
                {
                    new HubProblemLift { State = 0, Powered = false, HasBase = true, HasTop = true, IfPowered = 51 },
                    new HubProblemLift { State = 1, Powered = false, HasBase = true, HasTop = true },   // IfPowered left at its default
                    new HubProblemLift { State = 0, Powered = false, HasBase = true, HasTop = true, IfPowered = 44 },   // not above A
                },
                SummitLodgesNotServed = 1, IfSummitServed = 50,
            };
            HubProblems.Build(in input, o);
            int noPower = 0, summit = 0;
            foreach (HubProblem p in o)
            {
                if (p.Code == HubProblemCode.LiftNoPower && p.LiftIndex == 0)
                {
                    noPower++;
                    Eq(p.IfFixed, 51, "HG-5 LiftNoPower row 0 carries IfPowered");
                }
                else if (p.Code == HubProblemCode.LiftNoPower && p.LiftIndex == 1)
                {
                    noPower++;
                    Eq(p.IfFixed, -1, "HG-5 LiftNoPower row 1: the struct default reads no gain");
                }
                else if (p.Code == HubProblemCode.LiftNoPower && p.LiftIndex == 2)
                {
                    noPower++;
                    Eq(p.IfFixed, -1, "HG-5 LiftNoPower row 2: a what-if equal to the attraction is no gain (Build's one GainOrNone)");
                }
                else if (p.Code == HubProblemCode.SummitLodgeNotLiftServed)
                {
                    summit++;
                    Eq(p.IfFixed, 50, "HG-5 SummitLodgeNotLiftServed carries IfSummitServed");
                }
            }
            Eq(noPower, 3, "HG-5 three LiftNoPower rows");
            Eq(summit, 1, "HG-5 one SummitLodgeNotLiftServed row");
            input.IfSummitServed = 0;
            HubProblems.Build(in input, o);
            foreach (HubProblem p in o)
            {
                if (p.Code == HubProblemCode.SummitLodgeNotLiftServed)
                    Eq(p.IfFixed, -1, "HG-5 IfSummitServed 0 reads no gain");
            }
        }

        private static void Cost()
        {
            // A large ski city: 64 runs in 16 linked columns of 4 (each 40 x 250 m, touching the next one down), 16 lifts with 8 chords each.
            const int lifts = 16, perColumn = 4;
            var tops = new List<float3>();
            var outlines = new List<float2[]>();
            var areas = new List<int>();
            for (int c = 0; c < lifts; c++)
            {
                float x = c * 300f;
                for (int k = 0; k < perColumn; k++)
                {
                    float z0 = k * 250f;
                    tops.Add(new float3(x + 20f, 1500f - 50f * k, z0 + 5f));
                    outlines.Add(Rect(x, z0, x + 40f, z0 + 250f));
                    areas.Add(0);
                }
            }
            var links = new LiftServedRule.RunLinks();
            links.Build(outlines, areas);
            var chords = new List<LiftServedRule.Chord>();
            var serve = new List<LiftServedRule.Lift>();
            for (int c = 0; c < lifts; c++)
            {
                float x = c * 300f - 120f;   // 140 m from the column; a short line (z 0-100) reaches only the top run, links the rest
                int first = chords.Count;
                for (int s = 0; s < 8; s++)
                    chords.Add(new LiftServedRule.Chord { A = new float2(x, s * 12.5f), B = new float2(x, (s + 1) * 12.5f) });
                var id = new EntityRef(100 + c, 1);
                LiftServedRule.Lift l = Lift(c == 3 ? LiftPower.NoPower : LiftPower.Powered, first, id, id);
                l.ChordCount = 8;
                serve.Add(l);
            }
            // The area's run and lift lists (every run in one area).
            var runs = new List<SkiResortScore.RunInput>();
            for (int i = 0; i < tops.Count; i++)
                runs.Add(Run((byte)(1 + i % 3), 25000, tops[i].y, tops[i].y - 200, 1.0, true));
            var slotLifts = new List<SkiResortScore.LiftInput>();
            var powerLift = new List<bool>();
            for (int c = 0; c < lifts; c++)
            {
                slotLifts.Add(new SkiResortScore.LiftInput { Complete = true, Powered = c != 3 });
                powerLift.Add(c == 3);
            }
            var area = Area(null);
            var whatIfLifts = new List<LiftServedRule.Lift>();
            var serving = new List<int>();
            var count = new List<int>();
            var root = new List<int>();
            var via = new List<int>();
            var dist = new List<float>();
            var served = new List<bool>();
            var runScratch = new List<SkiResortScore.RunInput>();
            var liftScratch = new List<SkiResortScore.LiftInput>();
            // Served now (lift 3 without power): the runs' Served flags.
            LiftServedRule.AssignLinked(tops, links, serve, chords, serving, dist, count, root, via);
            var servedNow = new List<bool>();
            for (int i = 0; i < root.Count; i++)
                servedNow.Add(root[i] >= 0);
            for (int i = 0; i < runs.Count; i++)
            {
                SkiResortScore.RunInput ri = runs[i];
                ri.Served = servedNow[i];
                runs[i] = ri;
            }
            // HG-4b: the full re-run with lift 3 powered.
            var all = new List<LiftServedRule.Lift>(serve);
            LiftServedRule.Lift p3 = all[3];
            p3.Power = LiftPower.Powered;
            all[3] = p3;
            LiftServedRule.AssignLinked(tops, links, all, chords, serving, dist, count, root, via);
            var servedFull = new List<bool>();
            int gained = 0;
            for (int i = 0; i < root.Count; i++)
            {
                servedFull.Add(root[i] >= 0);
                if (root[i] >= 0 && !servedNow[i])
                    gained++;
            }
            int result = -1;
            void Once()
            {
                whatIfLifts.Clear();
                for (int k = 0; k < serve.Count; k++)
                {
                    if (serve[k].Power != LiftPower.NoPower)
                        continue;
                    LiftServedRule.Lift l = serve[k];
                    l.Power = LiftPower.Powered;
                    whatIfLifts.Add(l);
                }
                LiftServedRule.AssignLinked(tops, links, whatIfLifts, chords, serving, dist, count, root, via);
                served.Clear();
                for (int i = 0; i < runs.Count; i++)
                    served.Add(runs[i].Served || root[i] >= 0);
                result = HubRules.AttractionIfLiftPowered(in area, runs, served, slotLifts, powerLift, runScratch, liftScratch);
            }
            Once();
            bool same = served.Count == servedFull.Count;
            for (int i = 0; same && i < served.Count; i++)
                same = served[i] == servedFull[i];
            Check(gained >= 4, $"HG-4b powering lift 3 serves its column (4 runs, 3 of them through links): {gained} more");
            Check(same, "HG-4b the union (served now, or by the powered lift alone) = the full re-run with every lift");
            var fullRuns = new List<SkiResortScore.RunInput>(runs);
            for (int i = 0; i < fullRuns.Count; i++)
            {
                SkiResortScore.RunInput ri = fullRuns[i];
                ri.Served = servedFull[i];
                fullRuns[i] = ri;
            }
            var fullLifts = new List<SkiResortScore.LiftInput>(slotLifts);
            fullLifts[3] = new SkiResortScore.LiftInput { Complete = true, Powered = true };
            Eq(result, SkiResortScore.Compute(in area, fullRuns, fullLifts, null).Attraction, "HG-4b the what-if = Compute after the full re-run");
            for (int i = 0; i < 50; i++)
                Once();   // warm-up (JIT, list growth)
            const int n = 500;
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++)
                Once();
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency / n;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  hub gains HG-6: one no-power what-if (AssignLinked on 1 powered lift over {0} runs / {2} links, {1} lifts in the area, + Compute) = {3:F4} ms (mean of {4})",
                tops.Count, lifts, links.LinkCount, ms, n));
            Check(result > 0, "HG-6 the cost fixture gives a number");
            Check(links.LinkCount > 0, "HG-6 the cost fixture has run links");
            Check(ms < 0.3, $"HG-6 one what-if costs {ms:F4} ms (budget 0.1 ms; the guard is 3x so a busy machine does not fail it)");
        }

        private static float SlopeY(float z, Random rng, float noise) => 1500f - 0.35f * z + (float)(rng.NextDouble() * 2 - 1) * noise;

        /// <summary>HG-8: ported from the r103 review's scratch fuzz (480k cities, 0 mismatches), at a size that runs in about a second.</summary>
        private static void UnionFuzz()
        {
            const int iterations = 3000;
            var rng = new Random(103);
            int mismatches = 0, withGain = 0, linkGain = 0, trackCities = 0, allBases = 0;
            string first = null;
            var serving = new List<int>();
            var dist = new List<float>();
            var count = new List<int>();
            var root = new List<int>();
            var via = new List<int>();
            for (int it = 0; it < iterations; it++)
            {
                int nRuns = 4 + rng.Next(14);
                var outlines = new List<float2[]>();
                var heights = new List<float[]>();
                var areas = new List<int>();
                var tracks = new List<bool>();
                var tops = new List<float3>();
                bool anyTrack = false, flat = rng.Next(12) == 0;
                for (int r = 0; r < nRuns; r++)
                {
                    bool track = rng.Next(3) == 0;
                    float2[] o;
                    float[] h;
                    if (!track)
                    {
                        float x0 = rng.Next(0, 500), z0 = rng.Next(0, 900), w = 30 + rng.Next(50), len = 100 + rng.Next(350), skew = rng.Next(-80, 80);
                        o = new[] { new float2(x0, z0), new float2(x0 + w, z0), new float2(x0 + w + skew, z0 + len), new float2(x0 + skew, z0 + len) };
                        h = new float[4];
                        for (int k = 0; k < 4; k++)
                            h[k] = SlopeY(o[k].y, rng, 6f);
                    }
                    else
                    {
                        // A traverse: a thin strip along x, several nodes per side, a profile that climbs and drops (the cap matters)
                        int seg = 2 + rng.Next(6);
                        float x0 = rng.Next(0, 300), z0 = rng.Next(0, 1100), step = 40 + rng.Next(80), dz = rng.Next(-30, 30);
                        o = new float2[2 * (seg + 1)];
                        h = new float[o.Length];
                        float y = SlopeY(z0, rng, 4f);
                        for (int k = 0; k <= seg; k++)
                        {
                            float x = x0 + k * step, z = z0 + k * dz;
                            o[k] = new float2(x, z);
                            o[o.Length - 1 - k] = new float2(x, z + 10f);
                            h[k] = y;
                            h[o.Length - 1 - k] = y + (float)(rng.NextDouble() - 0.5);
                            y += rng.Next(-14, 15);
                        }
                        anyTrack = true;
                    }
                    outlines.Add(o);
                    heights.Add(flat ? null : h);
                    areas.Add(rng.Next(10) == 0 ? 1 : 0);
                    tracks.Add(track);
                    int top = 0;
                    for (int k = 1; k < o.Length; k++)
                    {
                        if (h[k] > h[top])
                            top = k;
                    }
                    tops.Add(new float3(o[top].x, flat ? 0f : h[top], o[top].y));
                }
                if (anyTrack)
                    trackCities++;
                var links = new LiftServedRule.RunLinks();
                links.Build(outlines, heights, areas);
                // Bases 0..2, every lift on a base has its power. Base 0 has none; base 1 may have none too.
                int nLifts = 1 + rng.Next(5);
                var basePower = new[] { LiftPower.NoPower, rng.Next(2) == 0 ? LiftPower.Powered : LiftPower.NoPower,
                                        rng.Next(3) == 0 ? LiftPower.Pending : (rng.Next(2) == 0 ? LiftPower.Unknown : LiftPower.Powered) };
                var lifts = new List<LiftServedRule.Lift>();
                var chords = new List<LiftServedRule.Chord>();
                float sharedX = rng.Next(0, 600), sharedZ = rng.Next(0, 300);
                for (int l = 0; l < nLifts; l++)
                {
                    int b = l == 0 ? 0 : rng.Next(3);
                    bool shareTop = rng.Next(3) == 0;
                    float tx = shareTop ? sharedX : rng.Next(0, 600), tz = shareTop ? sharedZ : rng.Next(0, 600);
                    float bx = tx + rng.Next(-150, 150), bz = tz + 200 + rng.Next(700);
                    int nc = 1 + rng.Next(3), firstChord = chords.Count;
                    for (int c = 0; c < nc; c++)
                    {
                        float a0 = c / (float)nc, a1 = (c + 1) / (float)nc;
                        chords.Add(new LiftServedRule.Chord
                        {
                            A = math.lerp(new float2(bx, bz), new float2(tx, tz), a0), B = math.lerp(new float2(bx, bz), new float2(tx, tz), a1),
                        });
                    }
                    bool tram = rng.Next(6) == 0;
                    lifts.Add(new LiftServedRule.Lift
                    {
                        Id = new EntityRef(100 + l, 1), Base = new EntityRef(10 + b, 1), Top = new EntityRef(200 + l, 1),
                        Complete = rng.Next(12) != 0, Power = basePower[b],
                        TopY = flat ? 10f : SlopeY(tz, rng, 30f) + rng.Next(-20, 40), FirstChord = firstChord, ChordCount = nc,
                        Rule = (byte)(tram ? 1 : 0), RadiusM = tram ? 150f : 0f, TopXZ = new float2(tx, tz),
                    });
                }
                List<bool> mask = anyTrack ? tracks : null;
                LiftServedRule.AssignLinked(tops, links, lifts, chords, serving, dist, count, root, via, mask);
                var now = new bool[nRuns];
                for (int r = 0; r < nRuns; r++)
                    now[r] = root[r] >= 0;
                // One base (the single row), then every no-power base (the folded rows)
                for (int pass = 0; pass < 2; pass++)
                {
                    var alone = new List<LiftServedRule.Lift>();
                    var full = new List<LiftServedRule.Lift>();
                    for (int l = 0; l < lifts.Count; l++)
                    {
                        LiftServedRule.Lift x = lifts[l];
                        if (x.Power == LiftPower.NoPower && (pass == 1 || x.Base == new EntityRef(10, 1)))
                        {
                            x.Power = LiftPower.Powered;
                            alone.Add(x);
                        }
                        full.Add(x);
                    }
                    if (pass == 1 && basePower[1] == LiftPower.NoPower)
                        allBases++;
                    LiftServedRule.AssignLinked(tops, links, alone, chords, serving, dist, count, root, via, tracks);   // as WhatIf.cs: the mask always
                    var byNew = new bool[nRuns];
                    var direct = new bool[nRuns];
                    for (int r = 0; r < nRuns; r++)
                    {
                        byNew[r] = root[r] >= 0;
                        direct[r] = serving[r] >= 0;
                    }
                    LiftServedRule.AssignLinked(tops, links, full, chords, serving, dist, count, root, via, mask);
                    bool gain = false, viaLink = false, bad = false;
                    for (int r = 0; r < nRuns; r++)
                    {
                        bool fullServed = root[r] >= 0;
                        if (fullServed != (now[r] || byNew[r]))
                            bad = true;
                        if (fullServed && !now[r])
                        {
                            gain = true;
                            if (!direct[r])
                                viaLink = true;
                        }
                    }
                    if (pass == 0 && gain)
                        withGain++;
                    if (pass == 0 && viaLink)
                        linkGain++;
                    if (bad)
                    {
                        mismatches++;
                        first = first ?? $"iteration {it} pass {pass}: runs {nRuns}, lifts {nLifts}, links {links.LinkCount}, flat {flat}";
                    }
                }
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  hub gains HG-8: {0} cities x 2 passes, mismatches {1}; power serves more in {2}, through a link in {3}; cat tracks in {4}; two no-power bases in {5}",
                iterations, mismatches, withGain, linkGain, trackCities, allBases));
            Check(mismatches == 0, "HG-8 the union = the full re-run in every city" + (first != null ? " (first mismatch: " + first + ")" : ""));
            Check(withGain > iterations / 10 && linkGain > 0 && trackCities > iterations / 4 && allBases > iterations / 10,
                  $"HG-8 the fuzz covers gains ({withGain}), gains through links ({linkGain}), cat tracks ({trackCities}) and two bases ({allBases})");
        }

        private static void RowRules()
        {
            Check(HubRules.ShowsNoPower(0, false) && HubRules.ShowsNoPower(1, false), "HG-9 a complete lift without power shows LiftNoPower");
            Check(!HubRules.ShowsNoPower(0, true) && !HubRules.ShowsNoPower(2, false) && !HubRules.ShowsNoPower(3, false),
                  "HG-9 a powered lift, or one with a missing section or unfinished, does not");
            Check(HubRules.PowerFixes(LiftPower.NoPower, false, false), "HG-9 a power cut: power fixes it");
            // T354a: a destroyed station reads NoPower (DestroyedRules.LiftPowerOf), but power is no fix: no number, left off in "all powered"
            Check(DestroyedRules.LiftPowerOf(LiftPower.Powered, true, false) == LiftPower.NoPower, "HG-9 a destroyed base station reads NoPower");
            Check(!HubRules.PowerFixes(DestroyedRules.LiftPowerOf(LiftPower.Powered, true, false), true, false),
                  "HG-9 a destroyed base station: power does not fix it");
            Check(!HubRules.PowerFixes(DestroyedRules.LiftPowerOf(LiftPower.NoPower, false, true), false, true),
                  "HG-9 a destroyed top station on a cut base: power does not fix it");
            Check(!HubRules.PowerFixes(LiftPower.Powered, false, false) && !HubRules.PowerFixes(LiftPower.Pending, false, false) &&
                  !HubRules.PowerFixes(LiftPower.Unknown, false, false), "HG-9 only NoPower is a power cut");
            // after a load the saved month before the month in progress fills the Guests view's last month
            Check(HubRules.IsSavedLastMonth(24349, false, 24350) && !HubRules.IsSavedLastMonth(24349, true, 24350) &&
                  !HubRules.IsSavedLastMonth(24348, false, 24350) && !HubRules.IsSavedLastMonth(24350, false, 24350),
                  "HG-9 r191: the saved last month is the key before now and not a gap");
        }

        private static void PlanBands()
        {
            Eq(HubRules.PlanCountBand(true, 3), 1, "HG-7 a cat track rated black counts green");
            Eq(HubRules.PlanCountBand(true, 0), 1, "HG-7 a flat cat track counts green");
            Eq(HubRules.PlanCountBand(true, 1), 1, "HG-7 a green cat track counts green");
            Eq(HubRules.PlanCountBand(true, -1), -1, "HG-7 an unrated cat track passes through");
            Eq(HubRules.PlanCountBand(false, 3), 3, "HG-7 a black piste stays black");
            Eq(HubRules.PlanCountBand(false, 0), 0, "HG-7 a flat piste stays flat");
            // The built list's band of a cat track (SkiRunRatingRules.CatTrackBand) is the plan's count band.
            for (sbyte b = -1; b <= 4; b++)
                Eq(HubRules.PlanCountBand(true, b), SkiRunRatingRules.CatTrackBand(b), "HG-7 PlanCountBand(track, " + b + ") = CatTrackBand");
        }
    }
}
