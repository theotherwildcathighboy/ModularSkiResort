// RR-1 to RR-5: the movers' rider revision (r14 hazperf, mod/SkiResortMod/Systems/RideRevisionRules.cs).
// Cause: ChairPinSystem and TramShuttleSystem rebuild on a watchdog every 4096 render frames, and RiderRebuilds was the rebuild count, so
// every watchdog pass moved SkiRiderSystem.LiftsRevision and each of its readers redid its work (the carrier copies, the skier lift list
// and run graph, the lunch links). Now the revision moves only when the ride view (CopyRideLoops) changed.
// - RR-1 a watchdog pass with nothing to repair leaves the revision as it was (1000 identical passes, sub-centimeter float noise).
// - RR-2 a pass that repairs something moves it once: a respawned chair (same index, new version), a lost chair, a moved station, a new
//   loop length, a moved load point, another type; the next identical pass moves nothing (r15: carriers in another order are RR-6).
// - RR-3 load: the first build after a load always moves it (Unbuilt), an empty city too.
// - RR-4 source pins: both movers hand out m_RiderRevision through NoteRideView after their rebuild, ResetRideView at load, and the mod's
//   RideLoopSignature mixes what this host mixes.
// - RR-5 the lunch-link rule's cost on a Corwen-size input (host only: the ECS reads around it are not here).
// - RR-6 r15 (test slot 9 FAIL 1: +31 per watchdog period, the chair mover's step): the signature is order-free. A rebuild that hands
//   out the same carriers and loops in another order (the chunk walk after the bounds refresh's Updated tags moved the chairs between
//   chunks) moves nothing, 1000 random reorders over the Corwen view; a reorder together with a real repair still moves it once.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class RideRevisionTests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();

        private sealed class Loop
        {
            public int BaseIndex, BaseVersion = 1, TopIndex, TopVersion = 1, Type;
            public bool Shuttle, LoadKnown = true;
            public double LengthM, SpeedMps = 5.5;
            public double3 Load, Dir;
            public List<(int index, int version)> Carriers = new List<(int, int)>();

            public Loop Clone()
            {
                var c = (Loop)MemberwiseClone();
                c.Carriers = new List<(int, int)>(Carriers);
                return c;
            }
        }

        /// <summary>The mod's RideLoopSignature.Of on the host's loops (the same pure calls, pinned in RR-4): LoopSignature per loop over its
        /// carrier keys, then Combine (r15: both order-free).</summary>
        private static ulong Signature(List<Loop> loops)
        {
            var sigs = new ulong[loops.Count];
            for (int l = 0; l < loops.Count; l++)
            {
                Loop r = loops[l];
                var keys = new long[r.Carriers.Count];
                for (int v = 0; v < keys.Length; v++)
                    keys[v] = RideRevisionRules.CarrierKey(r.Carriers[v].index, r.Carriers[v].version);
                sigs[l] = RideRevisionRules.LoopSignature(r.BaseIndex, r.BaseVersion, r.TopIndex, r.TopVersion, r.Type, r.Shuttle, r.LengthM,
                                                          r.LoadKnown, r.Load.x, r.Load.y, r.Load.z, r.Dir.x, r.Dir.y, r.Dir.z, keys, keys.Length);
                sigs[l] = RideRevisionRules.MixSpeed(sigs[l], r.SpeedMps);
            }
            return RideRevisionRules.Combine(sigs, loops.Count);
        }

        /// <summary>Slot 6's Corwen: four loops (one way 1315 m fixed grip, 438 m fixed grip, 1722 m gondola, 1209 m detachable) plus a tram.</summary>
        private static List<Loop> Corwen()
        {
            var list = new List<Loop>();
            double[] len = { 1315.0, 438.0, 1722.0, 1209.0 };
            int[] type = { 0, 0, 2, 1 };
            int next = 5000;
            for (int l = 0; l < len.Length; l++)
            {
                var loop = new Loop
                {
                    BaseIndex = 100 + 2 * l, TopIndex = 101 + 2 * l, Type = type[l], LengthM = len[l],
                    Load = new double3(120.0 * l + 3.21, 530.4, -40.0 * l + 7.77), Dir = new double3(0.6, 0.12, 0.79),
                };
                int n = (int)(len[l] * 2 / 24.0);
                for (int c = 0; c < n; c++)
                    loop.Carriers.Add((next++, 1));
                list.Add(loop);
            }
            var tram = new Loop { BaseIndex = 200, TopIndex = 201, Type = 3, Shuttle = true, LoadKnown = false };
            tram.Carriers.Add((next++, 1));
            tram.Carriers.Add((next++, 1));
            list.Add(tram);
            return list;
        }

        private static List<Loop> Copy(List<Loop> a)
        {
            var b = new List<Loop>(a.Count);
            foreach (Loop l in a)
                b.Add(l.Clone());
            return b;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Rr1Watchdog();
            Rr2Repairs();
            Rr3Load();
            Rr4Source();
            Rr5LunchLinks();
            Rr6Reorder();
        }

        private static void Shuffle<T>(List<T> list, System.Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private static void Rr6Reorder()
        {
            const string W = "ride/RR-6";
            List<Loop> city = Corwen();
            ulong last = RideRevisionRules.Unbuilt;
            int rev = RideRevisionRules.Next(0, ref last, Signature(city));
            var rng = new System.Random(15);
            int moved = 0, orderMoves = 0;
            ulong lastOrder = OrderOf(city);
            for (int pass = 0; pass < 1000; pass++)
            {
                List<Loop> again = Copy(city);
                foreach (Loop l in again)
                    Shuffle(l.Carriers, rng);   // the chair chunk walk after the bounds refresh's Updated tags
                Shuffle(again, rng);            // the station chunk walk
                int before = rev;
                rev = RideRevisionRules.Next(rev, ref last, Signature(again));
                if (rev != before)
                    moved++;
                ulong order = OrderOf(again);
                if (order != lastOrder)
                    orderMoves++;
                lastOrder = order;
            }
            s_Check(moved == 0, W, $"1000 rebuilds with the same carriers and loops in another order moved the revision {moved} time(s)");
            s_Check(orderMoves > 900, W, $"the list-order hash (the dev dump's reorderedRideView) saw {orderMoves} of 1000 reorders");
            // a reorder with a real repair still moves it once, and only once
            List<Loop> fixedUp = Copy(city);
            fixedUp[1].Carriers[0] = (fixedUp[1].Carriers[0].index, 9);
            Shuffle(fixedUp[1].Carriers, rng);
            Shuffle(fixedUp, rng);
            int after = RideRevisionRules.Next(rev, ref last, Signature(fixedUp));
            s_Check(after == rev + 1, W, "a respawned chair in a reordered list moves the revision once");
            List<Loop> again2 = Copy(fixedUp);
            Shuffle(again2, rng);
            s_Check(RideRevisionRules.Next(after, ref last, Signature(again2)) == after, W, "the next reorder of the repaired view moves nothing");
            // a carrier moved to another loop is a change (the set per loop, not the city's set)
            List<Loop> swap = Copy(city);
            (int, int) moving = swap[0].Carriers[0];
            swap[0].Carriers.RemoveAt(0);
            swap[1].Carriers.Add(moving);
            s_Check(Signature(swap) != Signature(city), W, "a carrier moved to another loop changes the signature");
            // two loops trading their carrier lists is a change too
            List<Loop> trade = Copy(city);
            (trade[0].Carriers, trade[1].Carriers) = (trade[1].Carriers, trade[0].Carriers);
            s_Check(Signature(trade) != Signature(city), W, "two loops trading carriers changes the signature");
        }

        /// <summary>The mod's RideLoopSignature.OrderOf on the host's loops: the list order (diagnostics only).</summary>
        private static ulong OrderOf(List<Loop> loops)
        {
            ulong h = RideRevisionRules.Seed;
            foreach (Loop r in loops)
            {
                h = RideRevisionRules.OrderMix(h, r.BaseIndex, r.BaseVersion);
                foreach ((int index, int version) v in r.Carriers)
                    h = RideRevisionRules.OrderMix(h, v.index, v.version);
            }
            return h;
        }

        private static void Rr1Watchdog()
        {
            const string W = "ride/RR-1";
            List<Loop> city = Corwen();
            ulong last = RideRevisionRules.Unbuilt;
            int rev = RideRevisionRules.Next(7, ref last, Signature(city));
            s_Check(rev == 8, W, "the first build moves the revision");
            int moved = 0;
            var rng = new System.Random(14);
            for (int pass = 0; pass < 1000; pass++)
            {
                List<Loop> again = Copy(city);
                foreach (Loop l in again)   // float noise of a rebuild: under 1 mm, never across a centimeter step here
                {
                    l.LengthM += (rng.NextDouble() - 0.5) * 0.001;
                    l.Load += new double3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * 0.001;
                    l.Dir += new double3(rng.NextDouble() - 0.5, 0, rng.NextDouble() - 0.5) * 0.0001;
                }
                int before = rev;
                rev = RideRevisionRules.Next(rev, ref last, Signature(again));
                if (rev != before)
                    moved++;
            }
            s_Check(moved == 0, W, $"1000 watchdog passes with nothing to repair moved the revision {moved} time(s)");
            s_Check(rev == 8, W, $"the revision is still 8 after the watchdog passes, got {rev}");
        }

        private static void Rr2Repairs()
        {
            const string W = "ride/RR-2";
            var repairs = new List<(string why, Action<List<Loop>> fix)>
            {
                ("a respawned chair (same index, new version)", c => c[0].Carriers[3] = (c[0].Carriers[3].index, 2)),
                ("a chair lost", c => c[1].Carriers.RemoveAt(0)),
                ("a chair added", c => c[2].Carriers.Add((9999, 1))),
                ("a fleet respawned with the same count", c => { for (int i = 0; i < c[3].Carriers.Count; i++) c[3].Carriers[i] = (20000 + i, 1); }),
                ("a new base station version", c => c[0].BaseVersion = 2),
                ("another top station", c => c[1].TopIndex = 777),
                ("a loop 5 cm longer", c => c[2].LengthM += 0.05),
                ("a mid station that slows a loop from 5.5 to 5.41 m/s", c => c[2].SpeedMps = 5.41),
                ("the load point 2 cm away", c => c[3].Load.x += 0.02),
                ("another lift type", c => c[1].Type = 1),
                ("the load point lost", c => c[0].LoadKnown = false),
                ("a tram cabin respawned", c => c[4].Carriers[1] = (c[4].Carriers[1].index, 5)),
                ("a lift removed", c => c.RemoveAt(2)),
            };
            foreach ((string why, Action<List<Loop>> fix) in repairs)
            {
                List<Loop> city = Corwen();
                ulong last = RideRevisionRules.Unbuilt;
                int rev = RideRevisionRules.Next(0, ref last, Signature(city));
                List<Loop> repaired = Copy(city);
                fix(repaired);
                int after = RideRevisionRules.Next(rev, ref last, Signature(repaired));
                s_Check(after == rev + 1, W, $"{why}: the revision moves once ({rev} -> {after})");
                int again = RideRevisionRules.Next(after, ref last, Signature(Copy(repaired)));
                s_Check(again == after, W, $"{why}: the next identical pass moves nothing");
            }
        }

        private static void Rr3Load()
        {
            const string W = "ride/RR-3";
            ulong last = RideRevisionRules.Unbuilt;
            ulong empty = Signature(new List<Loop>());
            s_Check(empty != RideRevisionRules.Unbuilt, W, "an empty city's signature is not Unbuilt");
            s_Check(RideRevisionRules.Next(3, ref last, empty) == 4, W, "the first build after a load moves the revision, also with no lift");
            s_Check(RideRevisionRules.Next(4, ref last, empty) == 4, W, "an empty city stays");
            s_Check(RideRevisionRules.Finish(RideRevisionRules.Seed, 0) != RideRevisionRules.Unbuilt, W, "Finish never returns Unbuilt");
            ulong l2 = 5;
            s_Check(RideRevisionRules.Next(int.MaxValue, ref l2, 6) == int.MinValue, W, "the revision wraps without an overflow exception");
        }

        private static void Rr4Source()
        {
            const string W = "ride/RR-4";
            string chair = CatalogTests.RepoFile("mod/SkiResortMod/Systems/ChairPinSystem.cs");
            string chairRiders = CatalogTests.RepoFile("mod/SkiResortMod/Systems/ChairPinSystem.Riders.cs");
            string tram = CatalogTests.RepoFile("mod/SkiResortMod/Systems/TramShuttleSystem.cs");
            string tramRiders = CatalogTests.RepoFile("mod/SkiResortMod/Systems/TramShuttleSystem.Riders.cs");
            string rider = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.cs");
            if (!s_Check(chair != null && chairRiders != null && tram != null && tramRiders != null && rider != null, W, "mover sources not found"))
                return;
            string c = System.IO.File.ReadAllText(chair), cr = System.IO.File.ReadAllText(chairRiders);
            string t = System.IO.File.ReadAllText(tram), tr = System.IO.File.ReadAllText(tramRiders), r = System.IO.File.ReadAllText(rider);
            foreach ((string name, string riders) in new[] { ("ChairPinSystem", cr), ("TramShuttleSystem", tr) })
            {
                s_Check(riders.Contains("internal int RiderRebuilds => m_RiderRevision;"), W, $"{name}.RiderRebuilds is the revision, not the rebuild count");
                string note = Body(riders, "private void NoteRideView()");
                s_Check(note != null && note.Contains("CopyRideLoops(") && note.Contains("RideRevisionRules.Next(") && note.Contains("RideLoopSignature.Of("),
                        W, $"{name}.NoteRideView hashes CopyRideLoops and steps through RideRevisionRules.Next");
                string reset = Body(riders, "private void ResetRideView()");
                s_Check(reset != null && reset.Contains("RideRevisionRules.Unbuilt") && reset.Contains("m_RiderRevision + 1"), W,
                        $"{name}.ResetRideView moves the revision and forgets the signature");
                s_Check(System.Text.RegularExpressions.Regex.Matches(riders, "m_RiderRevision = ").Count == 2, W,
                        $"{name}: only NoteRideView and ResetRideView write the revision");
            }
            int build = c.IndexOf("BuildLoopCache();", StringComparison.Ordinal);
            s_Check(build > 0 && c.IndexOf("NoteRideView();", build, StringComparison.Ordinal) - build < 80, W,
                    "ChairPinSystem: NoteRideView right after the one BuildLoopCache call");
            s_Check(c.Contains("m_LoopCache.Clear();") && c.IndexOf("ResetRideView();", c.IndexOf("m_LoopCache.Clear();", StringComparison.Ordinal), StringComparison.Ordinal) > 0,
                    W, "ChairPinSystem: ResetRideView where a load clears the loops");
            string rebuild = Body(t, "private void Rebuild(double timeS)");
            s_Check(rebuild != null && rebuild.IndexOf("NoteRideView();", StringComparison.Ordinal) > rebuild.IndexOf("ParkTheRest();", StringComparison.Ordinal),
                    W, "TramShuttleSystem.Rebuild: NoteRideView after the runs and the parking");
            s_Check(t.Contains("ResetRideView();"), W, "TramShuttleSystem: ResetRideView at load");
            string sig = Body(r, "internal static ulong Of(List<RideLoop> loops)");
            s_Check(sig != null && sig.Contains("RideRevisionRules.LoopSignature(r.Base.Index, r.Base.Version, r.Top.Index, r.Top.Version, r.TypeIndex, r.Shuttle, r.LengthM,") &&
                    sig.Contains("r.LoadKnown, r.LoadPoint.x, r.LoadPoint.y, r.LoadPoint.z, r.LoadDir.x, r.LoadDir.y, r.LoadDir.z, keys, n)") &&
                    sig.Contains("RideRevisionRules.CarrierKey(r.Vehicles[v].Index, r.Vehicles[v].Version)") &&
                    sig.Contains("RideRevisionRules.Combine(sigs, loops.Count)") && !sig.Contains("MixCarrier("), W,
                    "RideLoopSignature.Of mixes every RideLoop field in this host's order (a new RideLoop field must join the signature)");
            // every RideLoop field is in the signature: the struct's public fields, counted
            int at = r.IndexOf("internal struct RideLoop", StringComparison.Ordinal);
            string body = at >= 0 ? Body(r, "internal struct RideLoop") : null;
            s_Check(body != null && body.Contains("public Entity Base, Top;") && body.Contains("public int TypeIndex;") && body.Contains("public bool Shuttle;") &&
                    body.Contains("public Entity[] Vehicles;") && body.Contains("public float3 LoadPoint, LoadDir;") && body.Contains("public bool LoadKnown;") &&
                    body.Contains("public float LengthM;") && System.Text.RegularExpressions.Regex.Matches(body, "public ").Count == 10 &&
                    body.Contains("public float SpeedMps;") && sig.Contains("RideRevisionRules.MixSpeed(sigs[l], r.SpeedMps)") &&
                    body.Contains("public float3 TopLoadPoint, TopLoadDir;") && body.Contains("public bool TopLoadKnown;") &&
                    sig.Contains("RideRevisionRules.MixTopLoad(sigs[l], r.TopLoadPoint.x, r.TopLoadPoint.y, r.TopLoadPoint.z, r.TopLoadDir.x, r.TopLoadDir.y, r.TopLoadDir.z)") &&
                    RideRevisionRules.MixTopLoad(7UL, 1, 2, 3, 0, 0, -1) != RideRevisionRules.MixTopLoad(7UL, 1, 2.1, 3, 0, 0, -1) &&
                    RideRevisionRules.MixTopLoad(7UL, 1, 2, 3, 0, 0, -1) != RideRevisionRules.MixTopLoad(7UL, 1, 2, 3, 0, 1, 0), W,
                    "RideLoop has exactly the fields the signature mixes (add a field: add it to RideLoopSignature.Of and RR-4)");
        }

        private static void Rr5LunchLinks()
        {
            const string W = "ride/RR-5";
            // Corwen-size: 4 loops = 8 stations in one area, 3 lodges (base lodge, mid deck, summit), plus a second area of the same size.
            var lodges = new List<LunchLodgeIn>();
            var stations = new List<LunchStationIn>();
            for (int area = 0; area < 2; area++)
            {
                float ox = area * 5000f;
                for (int s = 0; s < 8; s++)
                    stations.Add(new LunchStationIn(new float3(ox + 150f * s, 530f + 60f * s, 90f * (s % 3)), area));
                lodges.Add(new LunchLodgeIn(new float3(ox + 20f, 532f, 30f), area, true, 10 + area * 3));
                lodges.Add(new LunchLodgeIn(new float3(ox + 460f, 700f, 120f), area, true, 11 + area * 3));
                lodges.Add(new LunchLodgeIn(new float3(ox + 1040f, 950f, 20f), area, true, 12 + area * 3));
            }
            var links = new List<LunchLink>();
            for (int i = 0; i < 2000; i++)
                SkiLunchRules.Links(lodges, stations, links);
            var times = new List<double>();
            for (int i = 0; i < 2001; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                SkiLunchRules.Links(lodges, stations, links);
                times.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
            }
            times.Sort();
            double median = times[times.Count / 2], max = times[times.Count - 1];
            Report.Add(FormattableString.Invariant(
                $"RR-5 lunch links (SkiLunchRules.Links, host only): {stations.Count} stations, {lodges.Count} lodges, {links.Count} links: median {median * 1000.0:F1} us, max {max * 1000.0:F1} us over {times.Count} runs"));
            s_Check(links.Count > 0, W, "the Corwen-size input links");
            s_Check(median < 0.1, W, $"the link rule stays under 0.1 ms on a Corwen-size input, median {median:F4} ms");
        }

        private static string Body(string text, string head)
        {
            int i = text.IndexOf(head, StringComparison.Ordinal);
            if (i < 0)
                return null;
            int open = text.IndexOf('{', i);
            int depth = 0;
            for (int k = open; k < text.Length; k++)
            {
                if (text[k] == '{')
                    depth++;
                else if (text[k] == '}' && --depth == 0)
                    return text.Substring(open, k - open + 1);
            }
            return null;
        }
    }
}
