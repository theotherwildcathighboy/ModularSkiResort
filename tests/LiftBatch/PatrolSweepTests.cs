// PS-1 to PS-9, PS-SPEED, PS-SRC, PS-WALK: the ski patrol sweep at closing (1.1 T319, mod/SkiResortMod/Systems/PatrolSweepRules.cs,
// docs/research/1.1/R18-PATROL-REPORT.md). Oracles are literal hand values; PS-8 is a seeded simulation of whole sweeps.
// - PS-1 who: OnDuty only for staff inside the carrier, TravelPurpose Working, nothing queued or going on (each disqualifier alone).
// - PS-2 the pick: the P lowest (rank, id), stable under reordering; RankOf depends on the saved seed only.
// - PS-3 the spread: one patroller per lift with open trails first (most trails first), then D'Hondt, never above a lift's trails.
// - PS-4 the order: BoardAt is past the closing and late enough that no skier of another lift to the same trails reaches the top after
//   the patroller (seeded rides).
// - PS-5 the trail at a top: the hardest unswept one; a claimed, swept or closed trail is never given.
// - PS-6 the lap at a trail's end: each condition alone stops it.
// - PS-7 the day's phases at the day and night closings.
// - PS-8 whole sweeps (seeded): every open trail is swept when the sweep's laps cover them; else the share sweeps the hardest first, each
//   patroller at most MaxTrailsPerPatroller; a trail closed mid-sweep is never taken; no trail is swept twice.
// - PS-SPEED the sweep pace is not above the slowest skier's line speed (every skill and seeded hashes).
// - PS-SRC source pins: the call writes only the clock-out and one trip (no Worker, household or home write), the two carrier hooks,
//   the phase registration.
// - PS-WALK (batch 9 merge with r18/bootwalk): patrollers stay hidden on the way to the line; the boot walk is for day riders only.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class PatrolSweepTests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "patrol/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            OnDuty();
            Pick();
            Spread();
            BoardAt();
            NextTrail();
            AnotherLap();
            Phases();
            Sweeps();
            Speed();
            Source();
        }

        // ---------------------------------------------------------------- PS-1
        private static R.Staff Free() => new R.Staff
        {
            WorksHere = true, AtWorkplace = true, Working = true, HasHousehold = true,
        };

        private static void OnDuty()
        {
            Check(R.OnDuty(Free()), "PS-1", "a free worker inside its workplace is on duty");
            var cases = new List<(string, R.Staff)>();
            R.Staff s;
            s = Free(); s.WorksHere = false; cases.Add(("works elsewhere", s));
            s = Free(); s.AtWorkplace = false; cases.Add(("not inside", s));
            s = Free(); s.Working = false; cases.Add(("not Working", s));
            s = Free(); s.Engaged = true; cases.Add(("engaged", s));
            s = Free(); s.Sick = true; cases.Add(("sick", s));
            s = Free(); s.HasLeisure = true; cases.Add(("leisure", s));
            s = Free(); s.InMeeting = true; cases.Add(("meeting", s));
            s = Free(); s.MovingAway = true; cases.Add(("moving away", s));
            s = Free(); s.HasHousehold = false; cases.Add(("no household", s));
            s = Free(); s.BuysResource = true; cases.Add(("buying", s));
            s = Free(); s.TripsQueued = 1; cases.Add(("trip queued", s));
            foreach ((string why, R.Staff st) in cases)
                Check(!R.OnDuty(st), "PS-1", why + " must not be on duty");
        }

        // ---------------------------------------------------------------- PS-2
        private static void Pick()
        {
            var ranks = new List<uint> { 50, 10, 30, 10, 99 };
            var ids = new List<int> { 1, 7, 3, 4, 5 };
            var picked = new List<int>();
            R.Pick(ranks, ids, 3, picked);
            Check(picked.Count == 3 && picked[0] == 3 && picked[1] == 1 && picked[2] == 2, "PS-2",
                  $"lowest (rank, id) first: want [3,1,2], got [{string.Join(",", picked)}]");
            R.Pick(ranks, ids, 9, picked);
            Check(picked.Count == 5, "PS-2", "more jobs than staff picks every one");
            R.Pick(ranks, ids, 0, picked);
            Check(picked.Count == 0, "PS-2", "no jobs, no patroller");
            R.Pick(new List<uint>(), new List<int>(), 2, picked);
            Check(picked.Count == 0, "PS-2", "no staff on duty, no patroller");
            // stable: the same citizens in another order pick the same citizens
            var rnd = new Random(31);
            for (int t = 0; t < 200; t++)
            {
                int n = rnd.Next(1, 12);
                var r = new List<uint>();
                var id = new List<int>();
                for (int i = 0; i < n; i++)
                {
                    r.Add(R.RankOf((ushort)rnd.Next(0, 65536)));
                    id.Add(1000 + i);
                }
                int jobs = rnd.Next(0, 6);
                R.Pick(r, id, jobs, picked);
                var a = new HashSet<int>();
                foreach (int i in picked)
                    a.Add(id[i]);
                var perm = new List<int>();
                for (int i = 0; i < n; i++)
                    perm.Add(i);
                for (int i = n - 1; i > 0; i--)
                {
                    int j = rnd.Next(i + 1);
                    (perm[i], perm[j]) = (perm[j], perm[i]);
                }
                var r2 = new List<uint>();
                var id2 = new List<int>();
                foreach (int i in perm)
                {
                    r2.Add(r[i]);
                    id2.Add(id[i]);
                }
                R.Pick(r2, id2, jobs, picked);
                var b = new HashSet<int>();
                foreach (int i in picked)
                    b.Add(id2[i]);
                if (!Check(a.SetEquals(b) && a.Count == Math.Min(jobs, n), "PS-2", $"trial {t}: the pick changed with the order"))
                    break;
            }
            Check(R.RankOf(1234) == R.RankOf(1234) && R.RankOf(1234) != R.RankOf(1235), "PS-2", "RankOf: the seed alone");
        }

        // ---------------------------------------------------------------- PS-3
        private static void Spread()
        {
            int[] per = new int[4];
            int placed = R.Spread(new[] { 3, 0, 1, 2 }, 2, per);
            Check(placed == 2 && per[0] == 1 && per[1] == 0 && per[2] == 0 && per[3] == 1, "PS-3",
                  $"2 patrollers go to the two lifts with most trails: got [{string.Join(",", per)}]");
            placed = R.Spread(new[] { 3, 0, 1, 2 }, 5, per);
            Check(placed == 5 && per[0] == 3 && per[1] == 0 && per[2] == 1 && per[3] == 1, "PS-3",
                  $"5: one each, then 3/2 > 2/2 > 1/2, then the tie to the lift with most trails: want [3,0,1,1], got [{string.Join(",", per)}]");
            placed = R.Spread(new[] { 3, 0, 1, 2 }, 10, per);
            Check(placed == 6 && per[0] == 3 && per[2] == 1 && per[3] == 2, "PS-3",
                  $"never more patrollers than trails at a lift: placed {placed} [{string.Join(",", per)}]");
            placed = R.Spread(new[] { 0, 0 }, 3, per);
            Check(placed == 0 && per[0] == 0 && per[1] == 0, "PS-3", "no open trail, nobody sent");
            var rnd = new Random(77);
            for (int t = 0; t < 500; t++)
            {
                int n = rnd.Next(1, 7);
                var trails = new int[n];
                int withTrails = 0, total = 0;
                for (int i = 0; i < n; i++)
                {
                    trails[i] = rnd.Next(0, 5);
                    if (trails[i] > 0)
                        withTrails++;
                    total += trails[i];
                }
                int p = rnd.Next(0, 12);
                int[] q = new int[n];
                placed = R.Spread(trails, p, q);
                int sum = 0, covered = 0;
                bool cap = true;
                for (int i = 0; i < n; i++)
                {
                    sum += q[i];
                    if (q[i] > 0)
                        covered++;
                    cap &= q[i] <= trails[i];
                }
                bool ok = sum == placed && placed == Math.Min(p, total) && cap && covered == Math.Min(p, withTrails);
                if (!Check(ok, "PS-3", $"trial {t}: trails [{string.Join(",", trails)}] p {p} -> [{string.Join(",", q)}] placed {placed}"))
                    break;
            }
        }

        // ---------------------------------------------------------------- PS-4
        private static void BoardAt()
        {
            Check(R.BoardAt(1000u, 500u, 0u) == 1001u, "PS-4", "no other lift: one frame past the closing");
            Check(R.BoardAt(1000u, 500u, 800u) == 1301u, "PS-4", "a longer other ride delays by the difference");
            Check(R.BoardAt(1000u, 800u, 500u) == 1001u, "PS-4", "a shorter other ride never moves it earlier");
            Check(R.BoardAt(uint.MaxValue - 10u, 5u, 50u) == unchecked(uint.MaxValue - 10u + 1u + 45u), "PS-4", "wraps like vanilla frames");
            // the order: every skier boards by the closing (DayDeadline, MayBoard); one that boards at the closing on another lift with the
            // same trails reaches the top at closing + its ride; the patroller reaches it at BoardAt + its own ride, later.
            var rnd = new Random(5);
            for (int t = 0; t < 1000; t++)
            {
                uint closing = (uint)rnd.Next(0, int.MaxValue);
                int lifts = rnd.Next(1, 5);
                var rides = new uint[lifts];
                for (int i = 0; i < lifts; i++)
                    rides[i] = (uint)rnd.Next(600, 40000);
                int own = rnd.Next(lifts);
                uint longest = 0;
                for (int i = 0; i < lifts; i++)
                    if (i != own && rides[i] > longest)
                        longest = rides[i];
                uint at = R.BoardAt(closing, rides[own], longest);
                bool ok = SkiLiftDayRules.MayBoard(closing, closing, 0u) && !SkiLiftDayRules.MayBoard(at, closing, 0u);
                for (int i = 0; i < lifts; i++)
                    ok &= (int)(at + rides[own] - (closing + rides[i])) > 0;
                if (!Check(ok, "PS-4", $"trial {t}: a skier reaches the top after the patroller (own {rides[own]}, longest {longest})"))
                    break;
            }
        }

        // ---------------------------------------------------------------- PS-5
        private static void NextTrail()
        {
            var bands = new List<sbyte> { 1, 3, 3, -1, 4 };
            var lengths = new List<float> { 900f, 400f, 700f, 1200f, 300f };
            var ids = new List<int> { 10, 11, 12, 13, 14 };
            var st = new List<PatrolTrailState>
                { PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept };
            Check(R.NextTrail(bands, lengths, ids, st) == 4, "PS-5", "the hardest band first (double black)");
            st[4] = PatrolTrailState.Claimed;
            Check(R.NextTrail(bands, lengths, ids, st) == 2, "PS-5", "a claimed trail is never given; same band: the longer");
            st[2] = PatrolTrailState.Swept;
            Check(R.NextTrail(bands, lengths, ids, st) == 1, "PS-5", "a swept trail is never given");
            st[1] = PatrolTrailState.Closed;
            Check(R.NextTrail(bands, lengths, ids, st) == 3, "PS-5", "a closed trail is never given; unrated reads as blue (above green)");
            st[3] = PatrolTrailState.Swept;
            Check(R.NextTrail(bands, lengths, ids, st) == 0, "PS-5", "the last unswept one");
            st[0] = PatrolTrailState.Closed;
            Check(R.NextTrail(bands, lengths, ids, st) == -1, "PS-5", "none left: -1");
            Check(R.NextTrail(new List<sbyte> { 2, 2 }, new List<float> { 500f, 500f }, new List<int> { 9, 8 },
                                new List<PatrolTrailState> { PatrolTrailState.Unswept, PatrolTrailState.Unswept }) == 1, "PS-5", "full tie: the lower id");
            Check(R.NextTrail(new List<sbyte> { 2, 2 }, new List<float> { float.NaN, 10f }, new List<int> { 1, 2 },
                                new List<PatrolTrailState> { PatrolTrailState.Unswept, PatrolTrailState.Unswept }) == 1, "PS-5", "NaN length reads 0");
        }

        // ---------------------------------------------------------------- PS-6
        private static void AnotherLap()
        {
            Check(R.AnotherLap(1, 100u, 200u, true, true), "PS-6", "the base case laps");
            Check(!R.AnotherLap(R.MaxTrailsPerPatroller, 100u, 200u, true, true), "PS-6", "the share is used up");
            Check(!R.AnotherLap(1, 200u, 200u, true, true), "PS-6", "the window ended");
            Check(!R.AnotherLap(1, 100u, 200u, false, true), "PS-6", "nothing unswept at that top");
            Check(!R.AnotherLap(1, 100u, 200u, true, false), "PS-6", "the lift takes no riders");
            Check(R.AnotherLap(0, uint.MaxValue - 5u, 10u, true, true), "PS-6", "wrap-safe window");
        }

        // ---------------------------------------------------------------- PS-7
        private static void Phases()
        {
            double day = 16.5, night = 21.0;   // SkiDayRules.CloseHour, NightCloseHour (not linked here)
            Check(R.PhaseOf(15.99, day) == PatrolPhase.Before && R.PhaseOf(16.0, day) == PatrolPhase.Call && R.PhaseOf(16.49, day) == PatrolPhase.Call,
                  "PS-7", "the call opens 30 minutes before the 16:30 closing");
            Check(R.PhaseOf(16.5, day) == PatrolPhase.Sweep && R.PhaseOf(18.49, day) == PatrolPhase.Sweep && R.PhaseOf(18.5, day) == PatrolPhase.Done,
                  "PS-7", "the sweep runs from the closing for two hours");
            Check(R.PhaseOf(20.5, night) == PatrolPhase.Call && R.PhaseOf(22.0, night) == PatrolPhase.Sweep && R.PhaseOf(23.5, night) == PatrolPhase.Done,
                  "PS-7", "a night-run area: the 21:00 closing");
            Check(R.PhaseOf(5.0, day) == PatrolPhase.Before && R.PhaseOf(double.NaN, day) == PatrolPhase.Before && R.PhaseOf(12.0, 0.0) == PatrolPhase.Before,
                  "PS-7", "the morning and bad input read Before");
            Check(R.Frames(1.0) == 10922u && R.Frames(0.0) == 0u && R.Frames(-1.0) == 0u, "PS-7", "a game hour is 262,144 / 24 frames");
        }

        // ---------------------------------------------------------------- PS-8
        private sealed class SimTrail
        {
            public int Id, Top;
            public sbyte Band;
            public float Len;
            public bool Closed;
            public PatrolTrailState State;
            public int SweptBy = -1, Times;
        }

        private static void Sweeps()
        {
            var rnd = new Random(2026);
            int full = 0, share = 0;
            for (int t = 0; t < 400; t++)
            {
                int lifts = rnd.Next(1, 5);
                var trails = new List<SimTrail>();
                var atTop = new int[lifts];
                for (int l = 0; l < lifts; l++)
                {
                    int k = rnd.Next(0, 5);
                    for (int i = 0; i < k; i++)
                    {
                        trails.Add(new SimTrail { Id = trails.Count, Top = l, Band = (sbyte)rnd.Next(-1, 5), Len = rnd.Next(200, 2000) });
                        atTop[l]++;
                    }
                }
                int p = rnd.Next(1, 6);
                int[] per = new int[lifts];
                int placed = R.Spread(atTop, p, per);
                // a trail closes mid-sweep (a hazard) in a third of the trials
                int closeAfterLaps = rnd.Next(3) == 0 && trails.Count > 0 ? rnd.Next(0, 4) : -1;
                int closeId = closeAfterLaps >= 0 ? rnd.Next(trails.Count) : -1;
                // each patroller laps its own lift (each trail ends at the base it started from in this model) until AnotherLap says no
                int lapsDone = 0;
                bool ok = true;
                var patrollerLift = new List<int>();
                for (int l = 0; l < lifts; l++)
                    for (int j = 0; j < per[l]; j++)
                        patrollerLift.Add(l);
                var swept = new int[patrollerLift.Count];
                bool[] active = new bool[patrollerLift.Count];
                for (int i = 0; i < active.Length; i++)
                    active[i] = true;
                uint now = 0, sweepEnd = 1000;
                bool any = true;
                while (any)
                {
                    any = false;
                    for (int i = 0; i < patrollerLift.Count; i++)
                    {
                        if (!active[i])
                            continue;
                        if (lapsDone == closeAfterLaps && closeId >= 0)
                            trails[closeId].Closed = true;
                        int l = patrollerLift[i];
                        var bands = new List<sbyte>();
                        var lens = new List<float>();
                        var ids = new List<int>();
                        var st = new List<PatrolTrailState>();
                        var at = new List<SimTrail>();
                        foreach (SimTrail tr in trails)
                            if (tr.Top == l && !tr.Closed)   // the carrier offers open runs only (CandidatesAt)
                            {
                                bands.Add(tr.Band);
                                lens.Add(tr.Len);
                                ids.Add(tr.Id);
                                st.Add(tr.State);
                                at.Add(tr);
                            }
                        int pick = swept[i] < R.MaxTrailsPerPatroller ? R.NextTrail(bands, lens, ids, st) : -1;
                        if (pick < 0)
                        {
                            active[i] = false;
                            continue;
                        }
                        SimTrail chosen = at[pick];
                        ok &= !chosen.Closed && chosen.State == PatrolTrailState.Unswept;
                        // no harder unswept open trail was left at this top
                        foreach (SimTrail o in at)
                            if (o.State == PatrolTrailState.Unswept && (o.Band < 0 ? 2 : o.Band) > (chosen.Band < 0 ? 2 : chosen.Band))
                                ok = false;
                        chosen.State = PatrolTrailState.Swept;
                        chosen.SweptBy = i;
                        chosen.Times++;
                        swept[i]++;
                        lapsDone++;
                        now += 10;
                        bool unswept = false;
                        foreach (SimTrail o in trails)
                            if (o.Top == l && !o.Closed && o.State == PatrolTrailState.Unswept)
                                unswept = true;
                        active[i] = R.AnotherLap(swept[i], now, sweepEnd, unswept, true);
                        any = true;
                    }
                }
                int open = 0, sweptN = 0, cap = 0;
                foreach (SimTrail tr in trails)
                {
                    ok &= tr.Times <= 1;
                    if (tr.Closed && tr.State != PatrolTrailState.Swept)
                        continue;
                    open++;
                    if (tr.State == PatrolTrailState.Swept)
                        sweptN++;
                }
                for (int l = 0; l < lifts; l++)
                {
                    int openAt = 0;
                    foreach (SimTrail tr in trails)
                        if (tr.Top == l && (!tr.Closed || tr.State == PatrolTrailState.Swept))
                            openAt++;
                    cap += Math.Min(openAt, per[l] * R.MaxTrailsPerPatroller);
                }
                foreach (int s in swept)
                    ok &= s <= R.MaxTrailsPerPatroller;
                ok &= sweptN == cap;   // every open trail swept, or exactly the laps the share allows
                if (sweptN == open)
                    full++;
                else
                    share++;
                if (!Check(ok, "PS-8", $"trial {t}: lifts {lifts}, patrollers {p} (placed {placed}), swept {sweptN} of {open}, capacity {cap}"))
                    break;
            }
            Report.Add($"PS-8 400 seeded sweeps: {full} swept every open trail, {share} swept the share (fewer patrollers than lifts with trails or laps)");
        }

        // ---------------------------------------------------------------- PS-SPEED
        private static void Speed()
        {
            float slowest = float.MaxValue;
            var rnd = new Random(11);
            for (int skill = 0; skill <= SkiAbilityRules.SkillMax; skill += 37)
                for (int h = 0; h < 40; h++)
                {
                    SkiLine line = SkiAbilityRules.LineOf(skill, (uint)rnd.Next());
                    if (line.SpeedMps < slowest)
                        slowest = line.SpeedMps;
                }
            float analytic = SkiCarrierRules.SpeedMps[0] * 0.9f * (1f - SkiAbilityRules.SpeedSpan);
            Check(R.SweepSpeedMps <= analytic && R.SweepSpeedMps <= slowest, "PS-SPEED",
                  $"the sweep pace {R.SweepSpeedMps} must not pass the slowest skier ({analytic:0.###} bound, {slowest:0.###} seen)");
            Check(R.SweepSpeedMps >= SkiCarrierRules.GlideSpeedMps, "PS-SPEED", "the sweep is a ski, not a glide");
            Report.Add($"PS-SPEED sweep {R.SweepSpeedMps} m/s; slowest skier bound {analytic:0.###}, slowest seen {slowest:0.###}");
        }

        // ---------------------------------------------------------------- PS-SRC
        private static void Source()
        {
            string sys = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs");
            string car = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.cs");
            string graph = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Graph.cs");
            string mod = CatalogTests.RepoFile("mod/SkiResortMod/Mod.cs");
            if (!Check(sys != null && car != null && graph != null && mod != null, "PS-SRC", "source files not found"))
                return;
            string s = File.ReadAllText(sys);
            Check(Regex.Matches(s, @"\.RemoveComponent<").Count == 1 && s.Contains("em.RemoveComponent<TravelPurpose>(citizen)"), "PS-SRC",
                  "the call's only component removal is the clock-out (TravelPurpose)");
            Check(Regex.Matches(s, @"trips\.Add\(").Count == 1 && Regex.Matches(s, @"\.AddComponent").Count == 0 &&
                  Regex.Matches(s, @"\.SetComponentData").Count == 0, "PS-SRC", "one trip added, no other component written");
            foreach (string never in new[] { "<Worker>(", "<HouseholdMember>(", "<PropertyRenter>(", "<Household>(" })
                Check(!Regex.IsMatch(s, @"(Remove|Add|Set)Component(Data)?" + Regex.Escape(never)), "PS-SRC", "never writes " + never);
            Check(File.ReadAllText(car).Contains("if (TryPatrolHandoff(creature, topStation, list, out bool patrolTaken))"), "PS-SRC",
                  "OnTopHandoff asks the sweep first");
            Check(File.ReadAllText(graph).Contains("bool patrolLap = PatrolAtEnd(c.Body, c.Run, bottom, accepts);") &&
                  File.ReadAllText(graph).Contains("(m_DevEndless || patrolLap) && accepts"), "PS-SRC", "DecideOwn marks the sweep and asks for the lap");
            Check(File.ReadAllText(mod).Contains("updateSystem.UpdateBefore<SkiPatrolSweepSystem, SkiRiderSystem>(SystemUpdatePhase.Modification4B);"),
                  "PS-SRC", "the sweep runs at Modification4B before the custody core");
            BootWalkSeam();
        }

        // ---------------------------------------------------------------- PS-WALK (r18 batch 9 merge: patrol x boot walk)
        // Patrollers stay hidden on the way to the line: the boot walk (r18/bootwalk) is for day riders only. TakePatroller seats a non-day
        // rider (Day false) and plans no walk; PlanBootWalk and TryHomeWalk refuse a non-day rider; WalkPlanned is set in PlanBootWalk only;
        // a patroller's ski carrier is hosted on its run, so a load never adopts it as a walker (AdoptWalker skips a run host).
        private static string Body(string src, string start, string end)
        {
            int a = src.IndexOf(start, StringComparison.Ordinal);
            if (a < 0)
                return null;
            int b = end == null ? -1 : src.IndexOf(end, a + start.Length, StringComparison.Ordinal);
            return b < 0 ? src.Substring(a) : src.Substring(a, b - a);
        }

        private static void BootWalkSeam()
        {
            string patrolRider = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.Patrol.cs");
            string walkRider = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.BootWalk.cs");
            string patrolCar = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Patrol.cs");
            string walkCar = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.BootWalk.cs");
            if (!Check(patrolRider != null && walkRider != null && patrolCar != null && walkCar != null, "PS-WALK",
                       "source files not found"))
                return;
            string take = Body(File.ReadAllText(patrolRider), "internal bool TakePatroller(", "internal bool PatrolInLine(");
            Check(take != null && take.Contains("Day = false") && !take.Contains("PlanBootWalk") && !take.Contains("WalkPlanned"), "PS-WALK",
                  "TakePatroller seats a non-day rider and plans no boot walk");
            string walk = File.ReadAllText(walkRider);
            string plan = Body(walk, "private void PlanBootWalk(", "private bool TryBootWalk(");
            Check(plan != null && Regex.IsMatch(plan, @"if \([^\n]*!r\.Day[^\n]*\)\s*return;") &&
                  plan.IndexOf("!r.Day", StringComparison.Ordinal) < plan.IndexOf("r.WalkPlanned = true", StringComparison.Ordinal), "PS-WALK",
                  "PlanBootWalk refuses a non-day rider before it plans");
            string home = Body(walk, "private bool TryHomeWalk(", "private int PartyIndexOf(");
            Check(home != null && Regex.IsMatch(home, @"if \([^)]*!r\.Day[^;]*return false;"), "PS-WALK", "TryHomeWalk refuses a non-day rider");
            int setters = 0;
            string sysDir = Path.GetDirectoryName(walkRider);
            foreach (string f in Directory.GetFiles(sysDir, "*.cs", SearchOption.TopDirectoryOnly))
                setters += Regex.Matches(File.ReadAllText(f), @"\.WalkPlanned\s*=\s*true").Count;
            Check(setters == 1, "PS-WALK", $"WalkPlanned is set true in PlanBootWalk only ({setters} setter(s))");
            string start = Body(File.ReadAllText(patrolCar), "private bool StartPatrol(", "private bool PatrolAtEnd(");
            Check(start != null && start.Contains("CreateCarrier(sp.Run, pose, skill)") && start.Contains("baseLine.Board = SkiCarrierRules.BoardNone"),
                  "PS-WALK", "a patroller's ski carrier is hosted on its run (on skis)");
            string adopt = Body(File.ReadAllText(walkCar), "private bool AdoptWalker(", "RefreshLifts();");
            Check(adopt != null && adopt.Contains("m_Runs.ContainsKey(mark.m_Host)") && adopt.Contains("return false;"), "PS-WALK",
                  "AdoptWalker skips a carrier hosted on a run (a patroller's carrier is never read as a walker at a load)");
            Report.Add("PS-WALK patrollers stay hidden on the way to the line (no boot walk); 1 WalkPlanned setter");
        }
    }
}
