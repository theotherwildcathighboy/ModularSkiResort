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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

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
                Lodges = 2, LodgesActive = 2, EfficiencyPct = 100, LiftRows = 2, Runs = 3, AttractionFull = -1, IfOneLodge = -1, IfLodgesOn = -1,
                Lifts = new List<HubProblemLift>
                {
                    new HubProblemLift { State = 0, Powered = false, HasBase = true, HasTop = true, IfPowered = 51 },
                    new HubProblemLift { State = 1, Powered = false, HasBase = true, HasTop = true },   // IfPowered left at its default
                },
                SummitLodgesNotServed = 1, IfSummitServed = 38,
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
                else if (p.Code == HubProblemCode.SummitLodgeNotLiftServed)
                {
                    summit++;
                    Eq(p.IfFixed, 38, "HG-5 SummitLodgeNotLiftServed carries IfSummitServed");
                }
            }
            Eq(noPower, 2, "HG-5 two LiftNoPower rows");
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
