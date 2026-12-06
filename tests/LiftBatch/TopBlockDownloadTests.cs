// LD-H-10 / LD-H-11 (1.1 r15, test slot 9 FAIL 6): a lift whose top is blocked downloads its chair riders. Where-tags `hazard-lift/LD-H-n`.
//   LD-H-10  HazardRules.DownloadsRiders: a real top block (not a timed Control wait) that stood TopBlockDownloadFrames (= the power-cut
//            debounce) takes the chair riders off at the base; earlier, a wait, or no block moves nobody; uint-wrap safe. Source pins:
//            SetTopBlocked records the block start, ForgetDay clears it, Sweep runs TopBlockPass, TopBlockPass uses the rule and the
//            T339 base exit (OffAtBase), never a release at the blocked top.
//   LD-H-11  The custody soak model (the coordinator's stale-entry check for the slot 9 exit): 48 game hours of a Gully-length chair (a
//            2.8-hour ride, 70 carriers) under random lift edits (carrier deletes and respawns, a broken loop), top blocks, timed waits,
//            the player's Close and citizens the game removes, with the pure rules the ECS side applies (SkiCustodyRules.Decide /
//            HoldExpired, HazardRules.IsClosedForRiders / DownloadsRiders, the 64-frame sweep). Asserts after every step: no chair rider on
//            a deleted carrier (the Deleted frame moves it, OnCarriersDeleted), no carrier over its seats, no table entry for a removed
//            body after the sweep, no hold past the hold window, and no chair rider on a lift whose top has been blocked longer than the
//            download window plus one sweep. The r14 control (no download) must fail the last check, so the check can see FAIL 6.
//            A MODEL of the rule chain, not the ECS writes: the native stale-entry class is slot 10's (R15-HAZFIX-REPORT).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class TopBlockDownloadTests
    {
        private const string Tag = "hazard-lift/";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Rule();
            Pins();
            Soak();
            s_Check = null;
        }

        private static void Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        // ------------------------------------------------------------------------------------------------------------------------ LD-H-10

        private static void Rule()
        {
            const uint w = HazardRules.TopBlockDownloadFrames;
            Check(w == SkiCustodyRules.PowerDebounceFrames, "LD-H-10", "the download window is not the power-cut debounce (" + w + ")");
            Check(w * 60 <= 10923u * 15, "LD-H-10", "the download window is longer than 15 game minutes");
            Check(!HazardRules.DownloadsRiders(true, false, 1000, 1000 + w - 1), "LD-H-10", "a block one frame short of the window downloads");
            Check(HazardRules.DownloadsRiders(true, false, 1000, 1000 + w), "LD-H-10", "a block of exactly the window does not download");
            Check(!HazardRules.DownloadsRiders(true, true, 1000, 1000 + 10 * w), "LD-H-10", "a timed Control wait downloads (it waits for the opening)");
            Check(!HazardRules.DownloadsRiders(false, false, 1000, 1000 + 10 * w), "LD-H-10", "no block downloads");
            uint since = uint.MaxValue - 100;
            Check(!HazardRules.DownloadsRiders(true, false, since, unchecked(since + 50)) &&
                  HazardRules.DownloadsRiders(true, false, since, unchecked(since + w)), "LD-H-10", "across the uint wrap the window is wrong");
        }

        private static void Pins()
        {
            string rider = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.cs"));
            string day = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.Day.cs"));
            string pass = Body(rider, "private void TopBlockPass(uint now)");
            string sweep = Body(rider, "private void Sweep()");
            string set = Body(day, "internal void SetTopBlocked(HashSet<Entity> bases, HashSet<Entity> waits)");
            string forget = Body(day, "private void ForgetDay()");
            Check(sweep.Contains("TopBlockPass(now);"), "LD-H-10", "Sweep does not run TopBlockPass");
            Check(pass.Contains("HazardRules.DownloadsRiders(m_TopBlocked.Contains(loop.Base), m_TopWaits.Contains(loop.Base), since, now)"),
                  "LD-H-10", "TopBlockPass does not read HazardRules.DownloadsRiders with the block and the wait");
            Check(pass.Contains("RiderLive(r)") && pass.Contains("OffAtBase(loop, r, line, now);"), "LD-H-10",
                  "TopBlockPass does not check RiderLive and take the T339 base exit (OffAtBase)");
            Check(!pass.Contains("loop.Top") && !pass.Contains("DayAtTop("), "LD-H-10", "TopBlockPass releases at the blocked top");
            Check(set.Contains("m_TopBlockedSince[b] = now;") && set.Contains("m_TopBlockedSince.Remove(b);"), "LD-H-10",
                  "SetTopBlocked does not record or drop the block start");
            Check(forget.Contains("m_TopBlockedSince.Clear();"), "LD-H-10", "ForgetDay keeps block starts across a load (entity indices are reused)");
        }

        /// <summary>The text from <paramref name="signature"/> to the next member at the same indent (a method body); empty when missing.</summary>
        private static string Body(string text, string signature)
        {
            int i = text.IndexOf(signature, StringComparison.Ordinal);
            if (i < 0)
                return "";
            int end = text.IndexOf("\n        }", i, StringComparison.Ordinal);
            return end < 0 ? text.Substring(i) : text.Substring(i, end - i);
        }

        // ------------------------------------------------------------------------------------------------------------------------ LD-H-11

        private const uint Sweep = 512;              // 64 render frames at up to 8 simulation frames each
        private const uint Hour = 10923;
        private const uint RideFrames = 30816;       // Gully: 1,284 m at 2.5 m/s
        private const int Seats = 4, Carriers = 70;

        private enum S : byte { Line, Chair, Holding }

        private sealed class R
        {
            public S State;
            public int Vehicle = -1;
            public uint BoardedAt, HeldSince;
            public bool BodyGone;
        }

        private sealed class Result
        {
            public int StaleCarrier, OverSeats, StaleBody, LongHold, Downloaded, Boarded, Edits, Blocks;
            public uint MaxBlockedSeat;   // longest time a chair rider sat on a lift past the start of a real top block
        }

        private static void Soak()
        {
            uint bound = HazardRules.TopBlockDownloadFrames + Sweep;
            int boarded = 0, downloaded = 0, edits = 0, blocks = 0;
            for (int seed = 1; seed <= 8; seed++)
            {
                Result r = Model(seed, true);
                Check(r.StaleCarrier == 0, "LD-H-11", $"seed {seed}: {r.StaleCarrier} chair riders on a deleted carrier after its Deleted frame");
                Check(r.OverSeats == 0, "LD-H-11", $"seed {seed}: {r.OverSeats} carriers over their seats");
                Check(r.StaleBody == 0, "LD-H-11", $"seed {seed}: {r.StaleBody} table entries of a removed body after the sweep");
                Check(r.LongHold == 0, "LD-H-11", $"seed {seed}: {r.LongHold} holds past the hold window plus one sweep");
                Check(r.MaxBlockedSeat <= bound, "LD-H-11", $"seed {seed}: a chair rider sat {r.MaxBlockedSeat} frames past a top block (bound {bound})");
                boarded += r.Boarded;
                downloaded += r.Downloaded;
                edits += r.Edits;
                blocks += r.Blocks;
            }
            Check(boarded > 1000 && downloaded > 50 && edits > 20 && blocks > 20, "LD-H-11",
                  $"the soak did not exercise the events (boarded {boarded}, downloaded {downloaded}, edits {edits}, blocks {blocks})");
            Result old = Model(3, false);
            Check(old.MaxBlockedSeat > bound && old.Downloaded == 0, "LD-H-11",
                  $"the r14 control (no download) passes the seat bound ({old.MaxBlockedSeat} <= {bound}): the check cannot see FAIL 6");
            Console.WriteLine($"  INFO LD-H-11: 8 seeds x 48 game hours: {boarded} boardings, {edits} lift edits, {blocks} top blocks, {downloaded} downloaded; " +
                              $"r14 control: a rider sat {old.MaxBlockedSeat / (double)Hour:F2} game hours past the block (r15 bound {bound / (double)Hour:F2})");
        }

        private static Result Model(int seed, bool download)
        {
            var rnd = new Random(seed);
            var res = new Result();
            var live = new HashSet<int>();
            int nextCarrier = 0;
            for (int i = 0; i < Carriers; i++)
                live.Add(nextCarrier++);
            var riders = new List<R>();
            bool player = false, blocked = false, waits = false, broken = false;
            uint since = 0, brokenSince = 0;
            var load = new Dictionary<int, int>();
            for (uint now = Sweep; now < 48 * Hour; now += Sweep)
            {
                // events (the frame they land in)
                if (rnd.NextDouble() < 0.01)
                {
                    // a lift edit: a section's carriers Deleted; the riders on them move in that frame (OnCarriersDeleted)
                    res.Edits++;
                    var gone = new List<int>();
                    foreach (int c in live)
                        if (rnd.NextDouble() < 0.2)
                            gone.Add(c);
                    foreach (int c in gone)
                        live.Remove(c);
                    foreach (R r in riders)
                        if (r.State == S.Chair && gone.Contains(r.Vehicle))
                        {
                            CustodyOutcome o = SkiCustodyRules.Decide(CustodyState.Chair, CustodyEvent.CarrierDeleted, true, false);
                            if (o == CustodyOutcome.Hold)
                            {
                                r.State = S.Holding;
                                r.Vehicle = -1;
                                r.HeldSince = now;
                            }
                            else
                                r.Vehicle = -2;   // released
                        }
                    riders.RemoveAll(r => r.Vehicle == -2);
                    broken = rnd.NextDouble() < 0.3;   // the section left standing (no running loop) until the next edit
                    if (broken)
                        brokenSince = now;
                    else
                        while (live.Count < Carriers)
                            live.Add(nextCarrier++);   // the redo respawns the line
                }
                if (rnd.NextDouble() < 0.02)
                {
                    blocked = !blocked;
                    waits = blocked && rnd.NextDouble() < 0.3;
                    if (blocked)
                    {
                        since = now;
                        res.Blocks++;
                    }
                }
                if (rnd.NextDouble() < 0.01)
                    player = !player;
                if (rnd.NextDouble() < 0.05 && riders.Count > 0)
                    riders[rnd.Next(riders.Count)].BodyGone = true;   // the game removes a citizen (died, moved out)

                // invariant: the Deleted frame moved every rider off a deleted carrier
                foreach (R r in riders)
                    if (r.State == S.Chair && !live.Contains(r.Vehicle))
                        res.StaleCarrier++;

                // the sweep: vanished, hold window, broken loop, then the top-block download
                riders.RemoveAll(r => r.BodyGone);
                foreach (R r in riders)
                    if (r.State == S.Holding && SkiCustodyRules.HoldExpired(r.HeldSince, now))
                        r.Vehicle = -2;
                    else if (r.State == S.Chair && broken && SkiCustodyRules.HoldExpired(brokenSince, now))
                        r.Vehicle = -2;
                riders.RemoveAll(r => r.Vehicle == -2);
                if (download && HazardRules.DownloadsRiders(blocked, waits, since, now))
                    foreach (R r in riders)
                        if (r.State == S.Chair)
                        {
                            r.State = S.Line;
                            r.Vehicle = -1;
                            res.Downloaded++;
                        }

                // the ride: a rider at the top takes its lap (back to the line); its seat time past a real block is measured
                foreach (R r in riders)
                    if (r.State == S.Chair)
                    {
                        if (blocked && !waits && now - since > Sweep)
                        {
                            uint sat = now - Math.Max(since, r.BoardedAt);
                            if (sat > res.MaxBlockedSeat)
                                res.MaxBlockedSeat = sat;
                        }
                        if (!broken && now - r.BoardedAt >= RideFrames)
                        {
                            r.State = S.Line;
                            r.Vehicle = -1;
                        }
                    }

                // the line: a closed lift reroutes it (Decide Line x CloseLift), a timed wait keeps it; else boarding
                bool closed = HazardRules.IsClosedForRiders(player, blocked, false, false, false);
                if (closed && !(blocked && waits && !player))
                    riders.RemoveAll(r => r.State != S.Chair &&
                                          SkiCustodyRules.Decide(r.State == S.Line ? CustodyState.Line : CustodyState.Holding, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute);
                load.Clear();
                foreach (R r in riders)
                    if (r.State == S.Chair)
                        load[r.Vehicle] = (load.TryGetValue(r.Vehicle, out int n) ? n : 0) + 1;
                if (!closed && !broken && live.Count > 0)
                {
                    var free = new List<int>(live);
                    int pick = rnd.Next(free.Count);
                    foreach (R r in riders)
                    {
                        if (r.State == S.Chair)
                            continue;
                        int c = free[pick];
                        int used = load.TryGetValue(c, out int u) ? u : 0;
                        if (used >= Seats)
                            break;   // one carrier at the station per step
                        load[c] = used + 1;
                        r.State = S.Chair;
                        r.Vehicle = c;
                        r.BoardedAt = now;
                        res.Boarded++;
                    }
                }
                foreach (KeyValuePair<int, int> kv in load)
                    if (kv.Value > Seats)
                        res.OverSeats++;
                foreach (R r in riders)
                {
                    if (r.BodyGone)
                        res.StaleBody++;   // a body the game removed before this step must be out of the table
                    if (r.State == S.Holding && now - r.HeldSince > SkiCustodyRules.HoldWindowFrames + Sweep)
                        res.LongHold++;
                }

                // arrivals: the intercept keeps a line of about 40 while the lift takes riders
                if (!closed)
                    while (riders.Count < 40 + Carriers)
                        riders.Add(new R());
            }
            return res;
        }
    }
}
