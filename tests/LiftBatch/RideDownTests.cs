// The ride down from a gondola or tram top (RideDownRules, SkiRiderSystem.Down.cs). Where-tags `down/RD-*`.
// - RD-1  who rides down, and what stops the lift; RD-2 boarding ignores the hours, and the base exit holds on a very short ride
// - RD-3  the lift runs while its top line waits, also closed, dark, at night and with every trail closed; RD-4 the wait's end
// - RD-5  the boarding place: the mirror of the base's load point; the lines stand clear of the shipped top halls
// - RD-6  a day in a model: every stop, a load in the middle and a top nobody serves end every rider's custody
// - RD-7  a line left at a top when its own lift goes, who leaves a blocked cabin, custody switched off
// - RD-8  two lifts with one top: only the one whose line stands there boards it; RD-9 the last ride up; RD-10 a dark trail; RD-11 after closing
// - RD-SRC the wiring of the custody core, the movers and the graph

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class RideDownTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";
        private const uint Hour = SkiCustodyRules.HoldWindowFrames;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Trigger(check);
            BoardAndLeave(check);
            Runs(check);
            Waits(check);
            Place(check);
            Model(check);
            Review(check);
            SharedTop(check);
            LastRideUp(check);
            AfterClosing(check);
            DarkTop(check);
            Sources(check);
        }

        // The area closes at sunset, 16:13, and one tram trip with its dwell takes 2 h 10.
        private static void LastRideUp(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-9";
            const double Close = 16.0 + 13.0 / 60.0;
            const uint midnight = 9000000u, ride = 23667u;
            uint At(double hour) => midnight + (uint)Math.Floor(hour / 24.0 * SkiDayRules.TicksPerDay);
            uint closing = At(Close), late = At(21.98);
            bool Boards(double hour, uint own) => SkiLiftDayRules.MayBoard(At(hour), SkiLiftDayRules.LiftDeadline(own, closing), ride);
            check(SkiLiftDayRules.MayBoard(At(17.08), late, ride), W, "the case: a deadline of 21:59 alone still boards at 17:05");
            check(!Boards(17.08, late) && SkiLiftDayRules.InLine(At(15.2), SkiLiftDayRules.LiftDeadline(late, closing), At(14.0), ride) == LineExit.Leave, W,
                  "no ride up at 17:05, and the line goes home right after the last ride");
            int posted = SkiLiftDayRules.LastRideMinute(Close, ride);
            for (int m = 9 * 60; m < 22 * 60; m++)
                check(Boards((m + 0.5) / 60.0, late) == (m < posted) || m == posted, W, "the tram boards a guest at minute " + m + " against its posted last ride " + posted);
            uint own = At(12.0);
            check(SkiLiftDayRules.LiftDeadline(own, closing) == own && Boards(10.0, late) && Boards(9.5, own), W, "an earlier deadline of its own stays, and the day boards as before");
            // August: sunset at 19:50, the ride at 17:10 ends in time
            check(SkiLiftDayRules.MayBoard(At(17.17), SkiLiftDayRules.LiftDeadline(late, At(19.83)), ride), W, "a summer tram still boards at 17:10");
            check(SkiLiftDayRules.LiftDeadline(5u, uint.MaxValue - 10u) == uint.MaxValue - 10u, W, "wrap-safe");
        }

        // The area closed at 16:13. A guest with a deadline of 21:59 and a lodge 3 km away goes home; another is rerouted 1 km to a tram.
        private static void AfterClosing(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-11";
            const uint closing = 9000000u, late = closing + 6u * Hour, ride = 23667u;
            uint walk = SkiLiftDayRules.WalkFrames(3000f), now = closing + Hour;
            uint cap = SkiLiftDayRules.AfterCloseHomeFrames;
            check(SkiLiftDayRules.HomeReadyAt(now, walk, late) > now + 5u * Hour, W, "the case: its own deadline keeps it hidden for hours");
            check(SkiLiftDayRules.HomeReadyAt(now, walk, SkiLiftDayRules.LiftDeadline(late, closing)) == now + cap, W, "home half an hour after it left the closed lift");
            uint noon = closing - 4u * Hour;
            check(SkiLiftDayRules.HomeReadyAt(noon, 5000u, SkiLiftDayRules.LiftDeadline(late, closing)) == noon + 5000u, W, "a way home in the day is as long as it is");
            bool Reaches(uint at, float meters) => SkiLiftDayRules.MayBoard(at + SkiLiftDayRules.WalkFrames(meters), SkiLiftDayRules.LiftDeadline(late, closing), ride);
            check(!Reaches(closing + Hour / 2u, 1000f) && !Reaches(closing - 2u * Hour, 1000f), W, "no walk to a lift whose last ride is gone on arrival");
            check(Reaches(closing - 6u * Hour, 1000f) && Reaches(closing - 2u * Hour, 100f), W, "a reroute that arrives in time stays");
        }

        private static void DarkTop(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-10";
            bool Down(bool open, bool lit, DarkPhase phase, bool night = false) =>
                !RideDownRules.SkisLastRun(true, true, true, RideDownRules.OpenWay(open, lit, phase, night));
            check(RideDownRules.SkisLastRun(true, true, false, false), W, "from a chairlift it skis down in the dark too: nothing else brings it down");
            check(!RideDownRules.SkisLastRun(false, true, false, true) && !RideDownRules.SkisLastRun(true, false, false, true), W, "no last run that takes too long, none for a family");
            const uint dl = 2000000u;
            check(SkiPaceRules.LastRunDownFrames == 2u * SkiLiftDayRules.LastRideGraceFrames, W, "an hour for the ride, an hour for the run");
            check(SkiPaceRules.LastRunFits(dl + Hour, dl, Hour, true) && !SkiPaceRules.LastRunFits(dl + Hour + 1u, dl, Hour, true) &&
                  !SkiPaceRules.LastRunFits(dl, dl, 0u, false), W, "the last run ends two hours after the deadline at the latest, and needs a lodge");
            // The OG, 614 m at 2.5 m/s, and Second Time, 718 m at 5 m/s: the last guest up after closing, by level
            foreach ((float len, float speed) in new[] { (614f, 2.5f), (718f, 5f) })
                for (byte tier = 0; tier < SkiCarrierRules.TierCount; tier++)
                {
                    uint up = dl + Math.Min(SkiLiftDayRules.RideFrames(len, speed), SkiLiftDayRules.LastRideGraceFrames);
                    check(SkiPaceRules.LastRunFits(up, dl, SkiPaceRules.VisibleRunFrames(len, tier), true) == (tier > 0), W, "the last guest of a " + len + " m chair, level " + tier);
                    check(SkiPaceRules.LastRunFits(up - Hour / 6u, dl, SkiPaceRules.VisibleRunFrames(len, tier), true), W, "ten game minutes earlier every level skis, " + len + " m, level " + tier);
                }
            uint tram = SkiPaceRules.VisibleRunFrames(3227f, 0);
            check(!SkiPaceRules.LastRunFits(dl - 2u * Hour, dl, tram, true) && SkiPaceRules.LastRunFits(dl - 2u * Hour, dl, SkiPaceRules.VisibleRunFrames(3227f, 3), true), W,
                  "a tram top two hours before closing: the beginner rides down, the expert skis");
            check(Down(true, false, DarkPhase.Evening), W, "open trails without lights after sunset: the guest rides down");
            check(!Down(true, false, DarkPhase.Day) && !Down(true, true, DarkPhase.Day), W, "in daylight an open trail is a way to ski");
            check(!Down(true, true, DarkPhase.Evening) && Down(true, true, DarkPhase.Evening, true), W, "a lit trail is a way to ski until its area closes");
            check(Down(false, false, DarkPhase.Day) && Down(false, false, DarkPhase.Evening), W, "no open trail: down at every hour (summer)");
        }

        private static void Trigger(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-1";
            check(RideDownRules.Carries(SkiCustodyRules.KindCabin) && RideDownRules.Carries(SkiCustodyRules.KindCarriage) &&
                  !RideDownRules.Carries(SkiCustodyRules.KindChair), W, "gondola and tram cabins carry riders down, chairs never");
            bool R(bool carries = true, bool place = true, DownStop stop = DownStop.None, bool alone = true) =>
                RideDownRules.Rides(carries, place, stop, alone);
            check(R(), W, "no carrier took it: it rides down, for another lap or for home");
            check(!R(carries: false) && !R(place: false) && !R(alone: false), W, "no chair, no unknown boarding place, no family");
            foreach (DownStop s in (DownStop[])Enum.GetValues(typeof(DownStop)))
                check(R(stop: s) == (s == DownStop.None), W, "the lift stopped (" + s + ") and riders still join its top line");
            DownStop S(bool b = true, bool t = true, bool lift = true, bool ruin = false, bool debris = false, bool storm = false, bool power = false) =>
                RideDownRules.StopOf(b, t, lift, ruin, debris, storm, power);
            check(S() == DownStop.None && S(b: false) == DownStop.StationGone && S(t: false) == DownStop.StationGone && S(lift: false) == DownStop.NoLift &&
                  S(ruin: true) == DownStop.Ruin && S(debris: true) == DownStop.Debris && S(storm: true) == DownStop.Storm && S(power: true) == DownStop.NoPower, W,
                  "every stop of the lift has its reason");
            check(RideDownRules.FallbackExit(true, TopExit.Lap) == TopExit.Leave && RideDownRules.FallbackExit(false, TopExit.Lap) == TopExit.Lap &&
                  RideDownRules.FallbackExit(false, TopExit.Leave) == TopExit.Leave, W, "the hidden trip keeps the decision of the top, or goes home when the day ended");
        }

        private static void BoardAndLeave(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-2";
            uint now = 500000u, stood = now - 1u;
            // a day rider long past its deadline: the base refuses it, the top takes it
            check(!SkiLiftDayRules.MayBoard(now, now - 5u * Hour, 0u) && RideDownRules.MayBoard(false, stood, now - 400u, now), W, "the ride down has no hours");
            check(!RideDownRules.MayBoard(true, stood, now - 400u, now) && !RideDownRules.MayBoard(false, 0u, now - 400u, now) &&
                  !RideDownRules.MayBoard(false, stood, now + 10u, now), W, "not at a held lift, not before it stood in the line");
            check(RideDownRules.MayBoard(false, 0u, now - SkiLiftDayRules.LineFallbackFrames, now), W, "a line that was never laid out boards after the fallback time");
            const uint shortRide = 200u;
            check(!SkiLiftDayRules.OffAtBase(true, now - shortRide, now, shortRide) && RideDownRules.OffAtBase(true, true, now - shortRide, now, shortRide), W,
                  "off at the base after a very short ride down");
            check(RideDownRules.OffAtBase(true, false, now - shortRide, now, shortRide), W, "off at the base when no pass saw the cabin come closer");
            check(!RideDownRules.OffAtBase(false, true, now - shortRide, now, shortRide) && !RideDownRules.OffAtBase(false, false, 0u, now, shortRide), W,
                  "a rider on its way up stays in the cabin");
        }

        private static bool Holds(bool area, bool player, int aboard, int atTop, bool night, bool blocked, bool dark, LiftPower power = LiftPower.Powered) =>
            LiftLoopHold.GateOf(true, true, power, LiftLoopHold.ClosedForGate(area, player, RideDownRules.Occupied(aboard, atTop),
                LiftLoopHold.IdleForGate(night, false, blocked, false, dark))) == LoopGate.Hold;

        private static void Runs(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-3";
            for (int i = 1; i < 32; i++)
            {
                bool area = (i & 1) != 0, player = (i & 2) != 0, night = (i & 4) != 0, blocked = (i & 8) != 0, dark = (i & 16) != 0;
                check(!Holds(area, player, 0, 1, night, blocked, dark), W, "the lift stops under its top line (case " + i + ")");
                check(!Holds(area, player, 1, 0, night, blocked, dark), W, "the lift stops under its last cabin (case " + i + ")");
                check(Holds(area, player, 0, 0, night, blocked, dark), W, "an empty closed lift goes on (case " + i + ")");
            }
            check(Holds(false, false, 3, 3, false, false, false, LiftPower.NoPower), W, "a lift without power moves");
            check(DaylightRules.ClosesLift(true, DarkPhase.Evening) && !Holds(false, false, 0, 4, false, false, true), W, "a dark top takes nobody up and still brings four down");
            check(SkiLiftDayRules.ServiceOf(true, 0 + 2) == LiftServiceState.Closing, W, "closed with two at the top reads Closing");
        }

        private static void Waits(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-4";
            uint g = RideDownRules.WaitFrames(false, 20000u);
            check(g == Hour && RideDownRules.WaitFrames(true, 9000u) == Hour + 18000u, W, "one game hour, and at a tram one trip up and down more");
            uint since = 1000u;
            check(!RideDownRules.TimedOut(since, 0u, g, since + g - 1u) && RideDownRules.TimedOut(since, 0u, g, since + g), W, "nobody boarded for the window");
            check(!RideDownRules.TimedOut(since, since + 500u, g, since + g) && RideDownRules.TimedOut(since, since + 500u, g, since + 500u + g), W, "a line that moves waits on");
            check(!RideDownRules.TimedOut(since, since - 900u, g, since + g - 1u), W, "a boarding before it came does not shorten its wait");
            check(!RideDownRules.TimedOut(uint.MaxValue - 10u, 0u, g, 50u), W, "wrap-safe");
            // a tram of the catalog on 3.5 km: a cabin comes to the top within the wait
            double trip = ShuttleProfile.TripTimeS(3500.0, SkiCatalog.LiftById("tram").SpeedMps, 0.8);
            uint ride = SkiLiftDayRules.RideFrames(3500f, SkiCatalog.LiftById("tram").SpeedMps);
            check((trip + 2 * 60.0) * 60.0 < RideDownRules.WaitFrames(true, ride), W, "a long tram's next cabin comes after the wait ended");
        }

        /// <summary>A gondola loop in plan: lanes 3 m off the axis, half circles at the ends; up at +x (travel +z), down at -x.</summary>
        private static void Loop(double s, double len, out float3 p, out float3 t)
        {
            const double r = 3.0;
            double arc = Math.PI * r;
            if (s < len)
            {
                p = new float3(3f, 0f, (float)s);
                t = new float3(0f, 0f, 1f);
            }
            else if (s < len + arc)
            {
                double a = (s - len) / r;
                p = new float3((float)(r * Math.Cos(a)), 0f, (float)(len + r * Math.Sin(a)));
                t = new float3((float)-Math.Sin(a), 0f, (float)Math.Cos(a));
            }
            else if (s < 2 * len + arc)
            {
                p = new float3(-3f, 0f, (float)(2 * len + arc - s));
                t = new float3(0f, 0f, -1f);
            }
            else
            {
                double a = (s - 2 * len - arc) / r;
                p = new float3((float)(-r * Math.Cos(a)), 0f, (float)(-r * Math.Sin(a)));
                t = new float3((float)Math.Sin(a), 0f, (float)-Math.Cos(a));
            }
        }

        private static void Place(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-5";
            const double len = 900.0;
            double whole = 2 * len + 2 * Math.PI * 3.0;
            float2 b = new float2(0f, 4f), top = new float2(0f, (float)len - 6f);
            void S(double s, out float3 p, out float3 t) => Loop(s, len, out p, out t);
            bool up = SkiLiftDayRules.FindLoadPoint(whole, 256, b, new float2(0f, 1f), S, out double su);
            bool down = SkiLiftDayRules.FindLoadPoint(whole, 256, top, new float2(0f, -1f), S, out double sd);
            S(su, out float3 pu, out float3 tu);
            S(sd, out float3 pd, out float3 td);
            check(up && down && pu.x > 0f && tu.z > 0.99f && pd.x < 0f && td.z < -0.99f && math.abs(pd.z - top.y) < 0.1f, W,
                  $"the top's boarding place is on the down lane beside the top station, facing down ({pd}, {td})");
            // the gondola's line at the top: on the outer side of the down lane, clear of every shipped top hall
            float side = SkiLiftDayRules.LineSideM("gondola");
            int halls = 0;
            foreach (string f in Directory.GetFiles(CatalogDir("assets/import/stations/gondola"), "SkiGondolaTopStation*.manifest.json", SearchOption.AllDirectories))
            {
                Box(f, out float3 lo, out float3 hi);
                halls++;
                check(math.max(-lo.x, hi.x) <= SkiLiftDayRules.GondolaHalfXM + 1e-3f, W, Path.GetFileName(f) + " is wider than the base hall: the top line stands in it");
            }
            check(halls > 0, W, "no gondola top manifest found");
            for (int slot = 0; slot < SkiLiftDayRules.VisibleSlots; slot++)
            {
                float2 s = SkiLiftDayRules.CorralSlot(slot, side, out _);
                float3 right = math.cross(math.up(), new float3(0f, 0f, td.z));   // the pose faces the travel
                float x = pd.x + right.x * s.x;
                check(x < -(SkiLiftDayRules.GondolaHalfXM + 0.5f), W, "slot " + slot + " stands in the hall or between the lanes (x " + x + ")");
            }
            // the tram's line at the top: behind its hall
            halls = 0;
            foreach (string f in Directory.GetFiles(CatalogDir("assets/import/stations/tram"), "SkiTramTopStation*.manifest.json", SearchOption.AllDirectories))
            {
                Box(f, out float3 lo, out float3 hi);
                halls++;
                check(math.max(-lo.z, hi.z) + 1f <= SkiLiftDayRules.TramTopCorralLocal.z, W, Path.GetFileName(f) + ": the top line stands in the hall (z " + hi.z + ")");
            }
            check(halls > 0 && SkiLiftDayRules.TramTopCorralLocal.x == 0f, W, "no tram top manifest found, or the line is off the axis");
        }

        private static string CatalogDir(string repoDir)
        {
            for (string d = Directory.GetCurrentDirectory(); d != null; d = Path.GetDirectoryName(d))
                if (Directory.Exists(Path.Combine(d, repoDir)))
                    return Path.Combine(d, repoDir);
            return repoDir;
        }

        private static void Box(string file, out float3 lo, out float3 hi)
        {
            Match m = Regex.Match(File.ReadAllText(file),
                "\"bounds_prefab(?:_m)?\"\\s*:\\s*\\{\\s*\"min\"\\s*:\\s*\\[([^\\]]*)\\]\\s*,\\s*\"max\"\\s*:\\s*\\[([^\\]]*)\\]");
            if (!m.Success)
                m = Regex.Match(File.ReadAllText(file), "\"min\"\\s*:\\s*\\[([^\\]]*)\\]\\s*,\\s*\"max\"\\s*:\\s*\\[([^\\]]*)\\]");
            float3 V(string s)
            {
                string[] p = s.Split(',');
                return new float3(F(p[0]), F(p[1]), F(p[2]));
            }
            lo = m.Success ? V(m.Groups[1].Value) : new float3(float.NaN);
            hi = m.Success ? V(m.Groups[2].Value) : new float3(float.NaN);
        }

        private static float F(string s) => float.Parse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture);

        // ================================================================ the model

        private enum Ev { None, Close, Dark, Night, AllClosed, PowerCut, Storm, Debris, TopDestroyed, TopRemoved, DeleteAll, NoCabin }

        private sealed class Guest
        {
            public uint Since, Ready, StoodAt, Boarded;
            public bool Down = true, Aboard, Rode, Hidden, Gone;
        }

        /// <summary>One gondola with its top line, stepped every 16 frames by the rules SkiRiderSystem.Down.cs applies: a cabin of 8 stands at
        /// the top every 900 frames while the loop runs, a ride takes 9,000. True when every guest's custody ended by the bound.</summary>
        private static bool Day(Ev ev, uint evAt, uint loadAt, int guests, uint start, out int rode, out int hidden, out bool holdsAfter)
        {
            const uint Step = 16u, Cabin = 900u, Ride = 9000u;
            var line = new List<Guest>();
            for (int i = 0; i < guests; i++)
                line.Add(new Guest { Since = start + (uint)(i * 40), Ready = start + (uint)(i * 40) });
            uint moved = 0u, lastBoard = 0u, holdSince = 0u;
            bool held = false;
            for (uint f = 0u; f < 12u * Hour; f += Step)
            {
                uint now = unchecked(start + f);
                bool on = ev != Ev.None && f >= evAt;
                if (loadAt != 0u && f >= loadAt && f < loadAt + Step)
                {
                    // a save and load: only the seats survive. Down is read back from the anchor's host; in a cabin it is an ordinary rider
                    foreach (Guest g in line)
                        if (!g.Gone)
                        {
                            g.Since = g.Ready = now;
                            g.StoodAt = g.Boarded = 0u;
                            g.Down = !g.Aboard;
                        }
                    lastBoard = 0u;
                }
                int aboard = 0, atTop = 0;
                foreach (Guest g in line)
                    if (!g.Gone && SkiLiftDayRules.AtOrAfter(now, g.Since))
                    {
                        if (g.Aboard) aboard++; else atTop++;
                    }
                bool cut = on && ev == Ev.PowerCut;
                held = LiftLoopHold.GateOf(true, true, cut || (on && ev == Ev.TopDestroyed) ? LiftPower.NoPower : LiftPower.Powered,
                    LiftLoopHold.ClosedForGate(false, on && (ev == Ev.Close || ev == Ev.Storm || ev == Ev.Debris), RideDownRules.Occupied(aboard, atTop),
                        LiftLoopHold.IdleForGate(on && ev == Ev.Night, false, on && ev == Ev.AllClosed, false, on && ev == Ev.Dark))) == LoopGate.Hold;
                holdSince = held ? (holdSince == 0u ? now : holdSince) : 0u;
                if (!held)
                    moved += Step;
                DownStop stop = RideDownRules.StopOf(true, !(on && (ev == Ev.TopRemoved || ev == Ev.DeleteAll)), true, on && ev == Ev.TopDestroyed, on && ev == Ev.Debris,
                    on && ev == Ev.Storm, cut && f >= evAt + SkiCustodyRules.PowerDebounceFrames);
                bool cabin = !held && moved % Cabin < Step && !(on && ev == Ev.NoCabin);
                int seats = 8;
                foreach (Guest g in line)
                {
                    if (g.Gone || !SkiLiftDayRules.AtOrAfter(now, g.Since))
                        continue;
                    if (g.StoodAt == 0u)
                        g.StoodAt = now + SkiLiftDayRules.LineStandFrames;
                    if (on && ev == Ev.DeleteAll)
                    {
                        g.Gone = SkiCustodyRules.Decide(g.Aboard ? CustodyState.Chair : CustodyState.Line, CustodyEvent.CarrierDeleted, true, true) == CustodyOutcome.Release;
                        g.Hidden = g.Gone;
                    }
                    else if (g.Aboard)
                    {
                        if (!held)
                            g.Boarded += Step;   // the way it has gone
                        bool atBase = g.Boarded >= Ride;
                        if (atBase && RideDownRules.OffAtBase(g.Down, true, 0u, now, Ride))
                            g.Gone = g.Rode = true;
                        else if (held && SkiCustodyRules.HoldExpired(holdSince, now))
                            g.Gone = g.Hidden = true;   // PowerPass: a cabin held for an hour
                    }
                    else if (stop != DownStop.None || RideDownRules.TimedOut(g.Since, lastBoard, RideDownRules.WaitFrames(false, Ride), now))
                        g.Gone = g.Hidden = true;       // EndRideDown
                    else if (cabin && seats > 0 && RideDownRules.MayBoard(held, g.StoodAt, g.Ready, now))
                    {
                        g.Aboard = true;
                        g.Boarded = 0u;
                        seats--;
                        lastBoard = now;
                    }
                }
            }
            rode = hidden = 0;
            bool all = true;
            foreach (Guest g in line)
            {
                all &= g.Gone;
                rode += g.Rode ? 1 : 0;
                hidden += g.Hidden ? 1 : 0;
            }
            holdsAfter = held;
            return all;
        }

        private static void Model(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-6";
            var rng = new System.Random(281);
            foreach (Ev ev in (Ev[])Enum.GetValues(typeof(Ev)))
                for (int i = 0; i < 40; i++)
                {
                    int n = 1 + rng.Next(60);
                    uint at = (uint)rng.Next(0, 12000), load = i % 2 == 0 ? 0u : (uint)rng.Next(16, 15000);
                    uint start = i % 5 == 0 ? uint.MaxValue - 6000u : 100000u;
                    bool all = Day(ev, at, load, n, start, out int rode, out int hidden, out bool holds);
                    string who = $"{ev} at {at}, load at {load}, {n} guests: {rode} rode down, {hidden} hidden";
                    check(all && rode + hidden == n, W, "a guest is left in custody: " + who);
                    if (ev == Ev.None || ev == Ev.Close || ev == Ev.Dark || ev == Ev.Night || ev == Ev.AllClosed)
                        check(rode == n && holds == (ev != Ev.None), W, "everybody rides down, then a closed lift holds: " + who);
                }
            Day(Ev.Storm, 0u, 0u, 20, 100000u, out int r0, out int h0, out _);
            check(r0 == 0 && h0 == 20, W, "a storm hold from the start sends the whole line the hidden way");
            Day(Ev.NoCabin, 0u, 0u, 20, 100000u, out int r1, out int h1, out _);
            check(r1 == 0 && h1 == 20, W, "a top that boards nobody sends the line the hidden way after the wait");
        }

        // ================================================================ the review of the ride down

        private static void Review(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-7";
            check(RideDownRules.WaitsForRide(false, false, true), W, "a single rider in the line at a top waits for the ride down");
            check(!RideDownRules.WaitsForRide(true, false, true) && !RideDownRules.WaitsForRide(false, true, true) && !RideDownRules.WaitsForRide(false, false, false), W,
                  "a rider on its way home, one waiting for its family and a family member do not");
            check(RideDownRules.Fits(true, true) && !RideDownRules.Fits(false, true) && !RideDownRules.Fits(true, false), W,
                  "a day rider alone stays in the cabin of a blocked top; a family and any other rider get off at the base");
            // the wait of the old lift's line does not count: with it, the line would time out at once
            uint now = 900000u, wait = RideDownRules.WaitFrames(false, 0u);
            check(RideDownRules.TimedOut(now - wait - 1u, 0u, wait, now) && !RideDownRules.TimedOut(now, 0u, wait, now), W, "the wait starts when the ride down starts");

            string core = Read("SkiRiderSystem.cs"), down = Read("SkiRiderSystem.Down.cs"), party = Read("SkiRiderSystem.PartyLine.cs"), day = Read("SkiRiderSystem.Day.cs");
            string note = Body(down, "private void NoteTopLine(");
            check(Order(note, "RideDownRules.WaitsForRide(r.Leaving, r.HomeWait, PartyOfRider(r.Body) == null)", "return;", "r.Down = true;", "r.HeldSince = m_Simulation.frameIndex;"), W,
                  "the mark asks the rule and starts the wait");
            check(party.Contains("bool here = mr.Host == baseStation && !mr.Down &&") && party.Contains("mr.Host == p.HomeBase && !mr.Down &&"), W,
                  "a rider at a top does not stand at the base for its family");
            check(Body(core, "private void Sweep()").Contains("(!m_Bases.Contains(r.Host) || m_TopLoop.ContainsKey(r.Host))"), W,
                  "a family left in line at a top ends at its lodge, not at a top without a road");
            string off = Body(core, "private void ReleaseAllOnDisable()"), forget = Body(down, "private void ForgetOccupied()");
            check(Order(off, "ReleaseRider(r, null);", "ForgetOccupied();") && forget.Contains("m_CarrierCount.Clear();") && forget.Contains("m_TopWaiting.Clear();") &&
                  forget.Contains("m_DownCabins.Clear();"), W, "custody off: no count keeps a lift running");
            check(!down.Contains("private bool DownAboard(Entity v)\n        {") && down.Contains("private bool DownAboard(Entity v) => m_DownCabins.Contains(v);") &&
                  Body(down, "private void CountDown(").Contains("m_DownCabins.Add(r.Vehicle);") && Body(day, "private void CountCarrierRiders()").Contains("m_DownCabins.Clear();"), W,
                  "a carrier near a base asks a set, never the whole table");
            check(Order(Body(core, "private bool BoardFrom("), "r.Vehicle == line.Entity", "if (r.Down)", "lineSeen++;"), W, "nobody who waits for the ride down is seated going up");
        }

        private static void SharedTop(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-8";
            string down = Read("SkiRiderSystem.Down.cs");
            check(down.Contains("private bool BringsDown(in RideLoop loop) => m_TopLoop.TryGetValue(loop.Top, out int l) && m_Loops[l].Base == loop.Base;"), W,
                  "a lift brings the riders of its top down only when that line is its own");
            check(Body(down, "private bool TopLineOf(").Contains("&& BringsDown(loop) &&"), W, "the other lift at the same top does not board the line (it would go to the wrong base)");
            check(down.Contains("            BringsDown(loop) && (loop.Shuttle || loop.TopLoadKnown)") &&
                  Body(down, "private bool RideDown(").Contains("!TakesDown(loop, r.Body)") && Body(down, "private bool TakesDown(").Contains("BringsDown(loop) && "), W,
                  "its own guests are not kept in the cabins of a blocked top and do not join that line");
            check(Regex.Matches(down, @"m_TopLoop\.ContainsKey\(loop\.Top\)").Count == 1, W, "the station alone is asked only where the tops are mapped");
            check(RideDownRules.StopOf(true, true, false, false, false, false, false) == DownStop.NoLift, W, "a lift that is not the mapped one never carries down");
        }

        // ================================================================ the wiring

        private static string Read(string f) => File.ReadAllText(Path.Combine(Dir, f)).Replace("\r\n", "\n");

        /// <summary>A method's text, from its signature to the closing brace at the member indent.</summary>
        private static string Body(string text, string signature)
        {
            int i = text.IndexOf(signature, StringComparison.Ordinal);
            int e = i < 0 ? -1 : text.IndexOf("\n        }", i, StringComparison.Ordinal);
            return e < 0 ? "" : text.Substring(i, e - i);
        }

        private static bool Order(string text, params string[] parts)
        {
            int at = -1;
            foreach (string p in parts)
            {
                at = text.IndexOf(p, at + 1, StringComparison.Ordinal);
                if (at < 0)
                    return false;
            }
            return true;
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "down/RD-SRC";
            string core = Read("SkiRiderSystem.cs"), day = Read("SkiRiderSystem.Day.cs"), down = Read("SkiRiderSystem.Down.cs"), lunch = Read("SkiRiderSystem.Lunch.cs");
            string prox = Body(core, "private void Proximity()"), top = Body(core, "private void UnloadAtTop("), off = Body(core, "private void OffAtBase(");
            check(Order(prox, "TopLineOf(loop, out Anchor downLine)", "UnloadAtTop(loop, v);", "AtTopLoadPoint(loop, p, now))", "BoardDown(loop, v, seats, downLine, h, now);") &&
                  prox.Contains("bool h = TryGate(loop, out bool gateHeld, out _) && gateHeld;"), W, "the top boards after the unload and asks the raw gate");
            check(!Regex.IsMatch(Body(down, "private void BoardDown("), @"Deadline|DayBoardingOpen|IsLiftClosed|DarkNow|ClosedBy"), W, "the ride down asks no hour, deadline, close or light");
            check(prox.Contains("(comingDown || DownAboard(v))") && Body(core, "private void UnloadAtBase(").Contains("RideDownRules.OffAtBase(r.Down, comingDown,"), W,
                  "a rider on its way down leaves at the base in every case");
            check(top.Contains("&& !r.RideOn && !r.Down && !r.Through)") && Order(top, "TryLunch(", "handoff(r.Body, loop.Top)", "RideDown(loop, r, exit)", "DayAtTop(loop, r, exit)"), W,
                  "the top: lunch, skiing, the ride down, then the hidden trip");
            check(lunch.Contains("if (RideDown(loop, r, TopExit.Lap) || DayAtTop(loop, r, TopExit.Lap))"), W, "a lunch at the top ends the same way");
            check(Order(off, "r.Down = r.DownHome = false;", "Hide(r);", "HomeAfterRide(r, now);") && !Body(down, "private bool RideDown(").Contains("r.Host = loop.Top"), W,
                  "off at the base; the host stays the base all the way");
            string adopt = Body(core, "private bool Adopt()"), map = Body(down, "private void MapTops()"), note = Body(down, "private void NoteTopLine(");
            check(Order(adopt, "AdoptDay(r);", "NoteTopLine(r);", "RebuildParties();") && map.Contains("NoteTopLine(r);") &&
                  Order(Body(core, "private bool RefreshLoops()"), "MapTops();", "ReposeLineAnchors();") &&
                  note.Contains("m_TopLoop.TryGetValue(a.Host, out int l)") && note.Contains("r.Host = m_Loops[l].Base;"), W, "a load reads the ride down back from the anchor's host");
            check(map.Contains("m_BaseLoop.ContainsKey(loop.Top)"), W, "a station that is also a base keeps its line anchor for its own line");
            check(Order(Body(core, "private void UpdateAfterLoops()"), "OnCarriersDeleted();", "DownHostCheck();", "Sweep();"), W, "a station gone ends its top line before the sweep");
            check(Body(core, "private void OnCarriersDeleted()").Contains("if (r.Down && !deleteAll)"), W, "a deleted cabin or line on the way down: the hidden trip, never a hold at the base");
            string end = Body(down, "private void EndRideDown(");
            check(end.Contains("DayAtTop(loop, r,") && end.Contains("LeaveNow(r, now);") && !end.Contains("ReleaseRider(r, null, top"), W, "the fallback is the hidden trip or the lodge, never the top");
            string line = Body(day, "private void LinePassBudgeted(");
            check(Order(line, "DownPass();", "r.State == CustodyState.Holding) && !r.Down)", "LayOutLine(b, now);"), W, "the line pass leaves the top line to DownPass and lays it out");
            check(Body(day, "internal bool LineWaitingAt(").Contains("!r.Down"), W, "the top line is no line of the base");
            check(Read("ChairPinSystem.cs").Contains("m_HoldRiders.OccupiedLift(hold.Base)") && Read("TramShuttleSystem.cs").Contains("m_Riders.OccupiedLift(run.Base)") &&
                  day.Contains("CarrierRiders(baseStation) + TopWaiting(baseStation)"), W, "both movers and the service word count the top line");
            check(Order(Body(core, "private void TopBlockPass("), "HazardRules.DownloadsRiders(", "bool ridesDown = RidesDown(loop);", "!(ridesDown && (r.Down || RideDownRules.Fits(r.Day, PartyOfRider(r.Body) == null)))"), W,
                  "a gondola's riders who can ride down are not taken out of their cabins");
            check(Order(Body(core, "private void Sweep()"), "!m_Bases.Contains(r.Host)", "LeaveNow(r, now);"), W, "a line at a station of no known lift ends at the lodge");
            check(Body(down, "private bool RideDown(").Contains("!TakesDown(loop, r.Body)") && Body(down, "private bool TakesDown(").Contains("PartyOfRider(body) == null") && Read("SkiRiderSystem.PartyLine.cs").Contains("|| o.Down)") &&
                  Read("SkiRiderSystem.PartyLine.cs").Contains("if (!r.Day || r.Down || PartyOf(r.Body) != 0)"), W, "nobody on its way down is in a family's line");
            string on = Body(down, "private bool RideOnDown("), up = Body(down, "private bool RideOnUp("), leave = Body(day, "private void StartLeaving(");
            check(Order(off, "rodeDown = r.Down;", "r.Down = r.DownHome = false;", "if (rodeDown && RideOnDown(r, loop.Base, goesHome))", "Hand(r, line.Entity") &&
                  Order(leave, "if (standing && RideOnDown(r, from, true))", "r.Leaving = true;") && on.Contains("RideDown(lower, r, leaving ? TopExit.Leave : TopExit.Lap)"), W,
                  "at a mid station the ride down goes on with the lower lift, also from the line");
            check(Order(top, "RideOnUp(loop, r, exit)", "RideDown(loop, r, exit)") && Order(up, "SeasonClosedAt(loop)", "TakesTransfer(upper)", "r.Host = upper;"), W,
                  "off-season a sightseer changes up at a mid station before it would ride down");
            check(day.Contains("ForgetDown();") && Body(down, "private void ForgetDown()").Contains("m_TopLoop.Clear();"), W, "a load forgets the tops");
            string publish = Body(Read("SkiCarrierSystem.Graph.cs"), "private void PublishTopBlocked()");
            check(Order(publish, "if (reach.Open > reach.Unlit)", "m_TopLitScratch.Add(m_GraphLiftBase[l]);", "m_Riders.SetTopOpen(m_TopOpenScratch, m_TopLitScratch);"), W,
                  "the graph names the tops with an open way and with a lit one, trams too");
            check(Order(Body(down, "private bool OpenWayAt("), "RideDownRules.OpenWay(m_TopOpen.Contains(loop.Base)", "m_TopLit.Contains(loop.Base), m_DarkPhase,",
                        "m_Charge.IsOutOfHours(loop.Base, loop.Top)") && Order(top, "(exit == TopExit.Lap || LastRun(loop, r)) && handoff(r.Body, loop.Top)", "m_LastRuns++;", "RideDown(loop, r, exit)") &&
                  Order(Body(day, "private bool LastRun("), "SkiPaceRules.LastRunFits(", "RidesDown(loop), OpenWayAt(loop))"), W, "a leaving guest asks for a trail it can ski now");
            check(Body(core, "private bool BoardFrom(").Contains("SkiLiftDayRules.MayBoard(now, LiftDeadlineOf(r), RideFramesOf(loop))") &&
                  line.Contains("SkiLiftDayRules.InLine(now, LiftDeadlineOf(r), r.ReadyAt, RideFramesAt(r.Host)) == LineExit.Leave"), W,
                  "the cabin and the line ask the lift's closing, not the guest's deadline alone");
            string closing = Body(day, "private uint? LiftClosingAt(");
            string party = Read("SkiRiderSystem.PartyLine.cs"), walks = Read("SkiRiderSystem.BootWalk.cs");
            check(!Regex.IsMatch(day + down + walks, @"HomeReadyAt\([^;]*\)\), [rd]\.Deadline\)"), W, "no way home from a lift is capped by the guest's own deadline alone");
            check(Body(day, "internal bool LineWaitingAt(").Contains("(!r.Day || SkiLiftDayRules.MayBoard(now, LiftDeadlineOf(r), RideFramesAt(r.Host)))"), W,
                  "a resting lift does not start for a guest who may not board");
            string target = Body(party, "private Entity RerouteTarget(");
            check(Order(target, "!ClosedForRiders(p.RerouteTo) &&", "ReachesInTime(r, from, p.RerouteTo))", "NearestOpenLift(near, from);", "!ReachesInTime(r, from, to))", "m_RerouteMemo[(p.Id, from)] = to;"), W,
                  "a reroute asks for the last ride at the arrival");
            check(Order(closing, "TryNightRunKnown(lift.Sign, out bool night)", "return null;", "SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, night, out uint closing, DaylightSystem.DayClose)") &&
                  Body(day, "private uint LiftDeadlineAt(").Contains("SkiLiftDayRules.LiftDeadline(deadline, closing.Value)"), W, "the closing is the area's, and unknown is no closing");
            check(!Regex.IsMatch(down, @"AddComponentData|SkiCustodyVehicle\("), W, "the ride down saves nothing of its own");
        }
    }
}
