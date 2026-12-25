// PitchTests - the ride pitch and the capacity truth (LiftPitchRules.cs, SkiDayRules.LiftPeoplePerHour, SkiCatalog SpacingM).
// Where-tags `pitch/RP-n`.
// - RP-1 RidePitchM: loop / carriers riding when the loop is known; the design pitch otherwise; 0 for no type and for the tram.
// - RP-2 the design pitch is what SpacingM realizes: the mean straight-course pitch (CoursePitchM over every course length of the
//        CT-15 ranges, 1 m steps) within 3 % of DesignSpacingM for the fixed grip and 5 % for the detachable. The gondola's straight
//        course over-counts cabins (the planner sets its towers closer than MaxPylon 250): pinned to a playtest field datum instead
//        (56 cabins on a 3,445 m loop = 61.5 m, within 5 % of 60), its course range only bounded.
// - RP-3 the fixed grip: SpacingM 11 (was 8: a ~9.5 m ride, 2,834/h on the hub against 1,800/h in the day model and the waits).
//        Its mean course capacity is 1,800/h within 3 %; every course of 120-1,500 m rides 1,400-2,100/h.
// - RP-4 capacity per type inside its real band over the course range (Leitner-Poma, Doppelmayr, SAM, skiresort.info):
//        fixed-grip triple 1,200-2,000 (+5 % for the shortest courses), detachable quad 1,500-2,700, 8-seat gondola 2,000-3,600;
//        the tram's model equals the mover's own profile (ShuttleProfile, the hub's number) and falls with length, 600-1,300 at 2.5-4 km.
// - RP-5 hub = day model = wait: the hub's riding x seats x speed x 3600 / loop (SkiResortStatsSystem.cs, the Loop capacity) equals
//        SkiDayRules.LiftPeoplePerHour at RidePitchM, and LineWaitS(n) = n x 3600 / that capacity.
// - RP-6 the tram's line waits on its people per hour (it read a pitch of 0, clamped to 1 m: 1,000 riders a second); an unknown lift
//        keeps the old defaults.
// - RP-7 the load-time respace (LiftRespaceSystem): an old fixed-grip section (8 m) differs from the new prefab, a re-placed one
//        matches, so the next load tags nothing.
using System;
using SkiResortMod.Systems;
using static LiftBatch.Tolerance;

namespace LiftBatch
{
    public static class PitchTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Rp1RidePitch();
            Rp2DesignPitch();
            Rp3FixedGrip();
            Rp4Bands();
            Rp5HubModelWait();
            Rp6TramWait();
            Rp7Respace();
            Rp8Rated();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, where, msg);

        private static LiftTypeDef Type(string id) => SkiCatalog.LiftById(id);

        /// <summary>The CT-15 course ranges (CatalogTests.Arithmetic).</summary>
        private static void Range(string id, out int lo, out int hi)
        {
            switch (id)
            {
                case "fixedGrip": lo = 120; hi = 1500; break;
                case "detachable": lo = 180; hi = 2500; break;
                case "tbar": lo = (int)TBarRules.MinLengthM; hi = (int)TBarRules.MaxLengthM; break;
                default: lo = 500; hi = 3500; break;
            }
        }

        private static void Course(LiftTypeDef t, out double meanPitch, out double minPitch, out double maxPitch)
        {
            Range(t.Id, out int lo, out int hi);
            double sum = 0.0;
            int n = 0;
            minPitch = double.MaxValue;
            maxPitch = 0.0;
            for (int L = lo; L <= hi; L++)
            {
                double p = LiftPitchRules.CoursePitchM(t, L);
                if (!(p > 0.0))
                {
                    Check(false, "pitch/RP-2", t.Id + " course " + L + " m spawns no carrier");
                    continue;
                }
                sum += p;
                n++;
                minPitch = Math.Min(minPitch, p);
                maxPitch = Math.Max(maxPitch, p);
            }
            meanPitch = n > 0 ? sum / n : 0.0;
        }

        private static double PerHour(LiftTypeDef t, double pitch) => t.SeatsPerCarrier * t.SpeedMps * 3600.0 / pitch;

        private static void Rp1RidePitch()
        {
            const string W = "pitch/RP-1";
            LiftTypeDef fg = Type("fixedGrip"), tram = Type("tram");
            CheckNear(Check, 2630.0 / 276.0, LiftPitchRules.RidePitchM(276, 2630.0, fg), 1e-4, W, "the 12-11 playtest's 2,630 m loop with 276 chairs");
            CheckNear(Check, fg.DesignSpacingM, LiftPitchRules.RidePitchM(0, 2630.0, fg), 0.0, W, "no carrier riding: the design pitch");
            CheckNear(Check, fg.DesignSpacingM, LiftPitchRules.RidePitchM(10, 0.0, fg), 0.0, W, "no loop: the design pitch");
            CheckNear(Check, fg.DesignSpacingM, LiftPitchRules.RidePitchM(10, double.PositiveInfinity, fg), 0.0, W, "an infinite loop: the design pitch");
            CheckNear(Check, fg.DesignSpacingM, LiftPitchRules.RidePitchM(10, double.NaN, fg), 0.0, W, "a NaN loop: the design pitch");
            CheckNear(Check, 0.0, LiftPitchRules.RidePitchM(0, 0.0, null), 0.0, W, "no type: 0");
            CheckNear(Check, 0.0, LiftPitchRules.RidePitchM(0, 0.0, tram), 0.0, W, "the tram has no pitch");
        }

        private static void Rp2DesignPitch()
        {
            const string W = "pitch/RP-2";
            foreach (LiftTypeDef t in SkiCatalog.Lifts)
            {
                if (t.Mover != MoverKind.Loop)
                    continue;
                Check(t.SpacingM > 0f && t.DesignSpacingM >= t.SpacingM, W, t.Id + ": a Loop type spawns (SpacingM " + t.SpacingM +
                      ") and rides at least that apart (design " + t.DesignSpacingM + ")");
                Course(t, out double mean, out double min, out double max);
                Check(min > t.SpacingM, W, t.Id + ": no course rides closer than SpacingM (min " + min.ToString("F2") + ")");
                switch (t.Id)
                {
                    case "fixedGrip":
                        CheckNear(Check, t.DesignSpacingM, mean, 0.03 * t.DesignSpacingM, W, "fixedGrip mean course pitch");
                        break;
                    case "detachable":
                        CheckNear(Check, t.DesignSpacingM, mean, 0.05 * t.DesignSpacingM, W, "detachable mean course pitch");
                        break;
                    case "tbar":
                        CheckNear(Check, t.DesignSpacingM, mean, 0.05 * t.DesignSpacingM, W, "tbar mean course pitch");
                        break;
                    case "gondola":
                        // The field datum (a playtest log, ChairPinSystem OD-7 line): 56 cabins, 3,445 m.
                        CheckNear(Check, t.DesignSpacingM, 3445.0 / 56.0, 0.05 * t.DesignSpacingM, W, "gondola field pitch (12-11 playtest)");
                        Check(min >= 0.7 * t.DesignSpacingM && max <= 1.15 * t.DesignSpacingM, W,
                              "gondola course pitch " + min.ToString("F1") + "-" + max.ToString("F1") + " m outside 0.7-1.15 x design");
                        break;
                    default:
                        Check(false, W, "no RP-2 rule for Loop type '" + t.Id + "'");
                        break;
                }
            }
        }

        private static void Rp3FixedGrip()
        {
            const string W = "pitch/RP-3";
            LiftTypeDef fg = Type("fixedGrip");
            CheckNear(Check, 11.0, fg.SpacingM, 0.0, W, "FG SpacingM (the line prefab's m_Spacing, CT-12 reads the mirror)");
            CheckNear(Check, 15.0, fg.DesignSpacingM, 0.0, W, "FG design pitch");
            CheckNear(Check, 1800.0, SkiDayRules.LiftPeoplePerHour(fg, 800.0), 1e-6, W, "FG design capacity 3 x 2.5 x 3600 / 15");
            Course(fg, out double mean, out double min, out double max);
            CheckNear(Check, 1800.0, PerHour(fg, mean), 0.03 * 1800.0, W, "FG mean course capacity");
            Check(PerHour(fg, max) >= 1400.0 && PerHour(fg, min) <= 2100.0, W,
                  "FG course capacity " + PerHour(fg, max).ToString("F0") + "-" + PerHour(fg, min).ToString("F0") + "/h outside 1,400-2,100");
            // The old 8 m: the 12-11 playtest's 2,630 m loop carried 276 chairs = 9.53 m, 2,834/h on the hub.
            CheckNear(Check, 2834.0, PerHour(fg, 2630.0 / 276.0), 1.0, W, "the old ride: 2,834/h (r133 item 6)");
            // A full 60 m edge: 7 chairs per row at 8 m, 4 at 11 m (8.6 m and 15 m apart within the edge).
            Check(SkiCatalog.EvenSpacingCount(60f, 8f) == 7 && SkiCatalog.EvenSpacingCount(60f, fg.SpacingM) == 4, W, "60 m edge: 7 -> 4 per row");
        }

        private static void Rp4Bands()
        {
            const string W = "pitch/RP-4";
            foreach (LiftTypeDef t in SkiCatalog.Lifts)
            {
                if (t.Mover == MoverKind.Shuttle)
                {
                    double last = double.MaxValue;
                    for (int L = 200; L <= 4000; L += 50)
                    {
                        double model = SkiDayRules.LiftPeoplePerHour(t, L);
                        double hub = ShuttleProfile.CapacityPerHour(2, t.SeatsPerCarrier, L, t.SpeedMps, t.AccelMps2, t.DwellS);
                        CheckNear(Check, hub, model, 1e-6 * hub, W, "tram " + L + " m: day model == the mover's profile (the hub)");
                        Check(model < last, W, "tram capacity falls with length at " + L + " m");
                        last = model;
                        if (L >= 2500)
                            Check(model >= 600.0 && model <= 1300.0, W, "tram " + L + " m: " + model.ToString("F0") + "/h outside 600-1,300");
                    }
                    continue;
                }
                double lo, hi;
                switch (t.Id)
                {
                    case "fixedGrip": lo = 1200.0; hi = 2100.0; break;
                    case "detachable": lo = 1500.0; hi = 2700.0; break;
                    case "gondola": lo = 2000.0; hi = 3600.0; break;
                    case "tbar": lo = 850.0; hi = 1500.0; break;   // two riders a bar, 1,200 by design; a short line has few bars
                    default: Check(false, W, "no band for '" + t.Id + "'"); continue;
                }
                Course(t, out double mean, out double min, out double max);
                Check(PerHour(t, max) >= lo && PerHour(t, min) <= hi, W, t.Id + " course capacity " + PerHour(t, max).ToString("F0") + "-" +
                      PerHour(t, min).ToString("F0") + "/h outside " + lo + "-" + hi);
                double design = SkiDayRules.LiftPeoplePerHour(t, 1000.0);
                Check(design >= lo && design <= hi, W, t.Id + " design capacity " + design.ToString("F0") + "/h outside " + lo + "-" + hi);
            }
        }

        private static void Rp5HubModelWait()
        {
            const string W = "pitch/RP-5";
            var cases = new[] { (276, 2630.0), (92, 876.0), (86, 2418.0), (56, 3445.0), (1, 40.0), (500, 7700.0) };
            foreach (LiftTypeDef t in SkiCatalog.Lifts)
            {
                if (t.Mover != MoverKind.Loop)
                    continue;
                foreach (var (riding, loopM) in cases)
                {
                    // SkiResortStatsSystem: riding x seats x speed x 3600 / loop (the Loop row's capacity)
                    double hub = (float)(riding * t.SeatsPerCarrier * (double)t.SpeedMps * 3600.0 / loopM);
                    float pitch = LiftPitchRules.RidePitchM(riding, loopM, t);
                    double model = SkiDayRules.LiftPeoplePerHour(t, loopM / 2.0, pitch);
                    CheckNear(Check, hub, model, 1e-4 * hub, W, t.Id + " " + riding + " on " + loopM + " m: hub == day model");
                    float wait = LiftPitchRules.LineWaitS(120, t, loopM / 2.0, pitch);
                    CheckNear(Check, 120.0 * 3600.0 / model, wait, 1e-3 * wait + 1e-3, W, t.Id + " " + riding + " on " + loopM + " m: wait == 120 / capacity");
                }
                CheckNear(Check, SkiDayRules.LiftPeoplePerHour(t, 1000.0), SkiDayRules.LiftPeoplePerHour(t, 1000.0, 0.0), 0.0, W, t.Id + ": no pitch = the design");
                CheckNear(Check, LiftPitchRules.LineWaitS(60, t, 1000.0, 0.0), LiftPitchRules.LineWaitS(60, t, 1000.0, t.DesignSpacingM), 1e-5, W,
                     t.Id + ": a wait with no pitch = at the design pitch");
            }
        }

        private static void Rp6TramWait()
        {
            const string W = "pitch/RP-6";
            LiftTypeDef tram = Type("tram");
            double perHour = SkiDayRules.LiftPeoplePerHour(tram, 1000.0);
            CheckNear(Check, 2086.96, perHour, 0.01, W, "the tram at 1 km: 100 x 3600 / (100 + 12.5 + 60) s");
            float wait = LiftPitchRules.LineWaitS(100, tram, 1000.0, 0.0);
            CheckNear(Check, 100.0 * 3600.0 / perHour, wait, 1e-3, W, "100 in a tram line at 1 km wait one trip and dwell (172.5 s)");
            Check(wait > 60f, W, "the tram line waits (was 0.1 s at a 1 m pitch): " + wait);
            Check(LiftPitchRules.LineWaitS(0, tram, 1000.0, 0.0) == 0f && LiftPitchRules.LineWaitS(-5, tram, 1000.0, 0.0) == 0f, W, "no rider, no wait");
            Check(LiftPitchRules.LineWaitS(100, tram, 0.0, 0.0) > 0f, W, "an unknown tram length still waits (ramp + dwell)");
            CheckNear(Check, SkiCarrierRules.LineWaitS(50, 4, 5f, 12f), LiftPitchRules.LineWaitS(50, null, 0.0, 0.0), 0.0, W, "an unknown lift: the old defaults");
        }

        /// <summary>RP-8: the rated capacity is the carriers' own number, else the design pitch, never closed or unpowered.</summary>
        private static void Rp8Rated()
        {
            const string W = "pitch/RP-8";
            foreach (string id in new[] { "fixedGrip", "detachable", "gondola", "tram" })
            {
                LiftTypeDef t = Type(id);
                float rated = LiftPitchRules.RatedPerHour(t, -1f, 1000.0);
                CheckNear(Check, SkiDayRules.LiftPeoplePerHour(t, 1000.0), rated, 0.01, W, id + " with no known carriers has its design capacity");
                CheckNear(Check, 1234.5, LiftPitchRules.RatedPerHour(t, 1234.5f, 1000.0), 0.0, W, id + ": the carriers' own number wins");
            }
            CheckNear(Check, -1.0, LiftPitchRules.RatedPerHour(null, -1f, 1000.0), 0.0, W, "no type: none");
        }

        private static void Rp7Respace()
        {
            const string W = "pitch/RP-7";
            LiftTypeDef fg = Type("fixedGrip");
            // A 58 m section of the fixed-grip line: 4 EvenSpacing rows (2 chairs, 2 grips; SkiChairliftHV.Prefab).
            int old = 4 * SkiCatalog.EvenSpacingCount(58f, 8f), now = 4 * SkiCatalog.EvenSpacingCount(58f, fg.SpacingM);
            Check(old == 24 && now == 16, W, "58 m section: 24 objects at 8 m, 16 at 11 m (got " + old + ", " + now + ")");
            Check(LiftPitchRules.NeedsRespace(old, now), W, "an old section is re-placed");
            Check(!LiftPitchRules.NeedsRespace(now, now), W, "a re-placed section matches: the next load tags nothing");
            Check(LiftPitchRules.NeedsRespace(now - 1, now), W, "a section short of one carrier is re-placed (healed)");
            Check(!LiftPitchRules.NeedsRespace(-1, now) && !LiftPitchRules.NeedsRespace(now, -1), W, "bad counts tag nothing");
            // The detachable and the gondola keep their spacing: their sections match today and are left alone.
            Check(!LiftPitchRules.NeedsRespace(4 * SkiCatalog.EvenSpacingCount(88f, 22.5f), 4 * SkiCatalog.EvenSpacingCount(88f, Type("detachable").SpacingM)), W,
                  "a detachable section is untouched");

            // RP-7b: the chair mover's spacing WARN waits for the re-space (a 1.0.5 save: 92 carriers on an 876 m loop that holds 79 at
            // 11 m, logged twice at the load, then the re-space trimmed 736 -> 508)
            long holds = (long)Math.Floor(876.0 / fg.SpacingM);
            Check(holds == 79, W, "an 876 m fixed-grip loop holds 79 at 11 m (got " + holds + ")");
            Check(!LiftPitchRules.SpacingWarnDue(true, 92, holds), W, "no WARN while the load's re-space settles");
            Check(LiftPitchRules.SpacingWarnDue(false, 92, holds), W, "still over after the re-space: WARN (the prefab drifted)");
            Check(!LiftPitchRules.SpacingWarnDue(false, 79, holds) && !LiftPitchRules.SpacingWarnDue(false, 60, holds), W, "at or under: no WARN");
            string pin = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/ChairPinSystem.cs"));
            string rsp = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/LiftRespaceSystem.cs"));
            Check(pin.Contains("LiftPitchRules.SpacingWarnDue(m_Respace.Settling, loop.m_Chairs.Count, holds)"), W, "ChairPinSystem gates its WARN on the re-space");
            Check(rsp.Contains("internal bool Settling => !m_Disabled && (!m_Checked || m_SinceEmit <= ExplainFrames);") &&
                  rsp.Contains("m_Checked = false;   // the chair mover") && rsp.Contains("Respace(lines);\n                m_Checked = true;"), W,
                  "LiftRespaceSystem settles from the preload until its comparison ran and the engine deleted what it re-placed");
        }
    }
}
