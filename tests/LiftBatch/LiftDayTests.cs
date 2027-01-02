// LiftDayTests - the pure rules of the lift day, 1.1 L2 (SkiLiftDayRules.cs). Where-tags `lift-day/...`, LD-1..LD-16.
// - LD-1 line order: holding riders first, then FIFO by the frame each reached the line (wrap-safe), then entity index.
// - LD-2 the arrival intercept: radius, a lift in reach, lift hours, enough of the day left.
// - LD-3 closing in line: stay until the deadline, then leave (wave 3, DECISIONS 745 call 3: no boarding after it); a late arrival leaves at once.
// - LD-4 at the top: a lap while the run down ends before the deadline, else leave.
// - LD-5 boarding: only a running, open, player-open lift inside the lift hours.
// - LD-6 the Close lift request: read-modify-write of bit 0 only, last request wins; the service state Open / Closing / Closed.
// - LD-7 the corral: slots 0.8 m apart, the head behind the load point, single file through the terminal, serpentine lanes beside it,
//        no two slots on one spot, each rider facing the slot ahead.
// - LD-8 hidden walk and run-down frames.
// - LD-9 the top hand-off against the laps (DECISIONS 722, the wave-1 merge): the lap bookkeeping runs before any ski carrier. Before
//        the deadline with the lodge standing: a lap (a carrier when S1a takes it, and the lap counts), on a closing or Closed lift too
//        (no carrier: the hidden lap, then L2's reroute; never home). After the deadline or with the lodge gone: the way home, no
//        carrier. At the run's end a day rider takes even a closed lift's line (rerouted there). A lodge removed while the rider skis:
//        no line at the run's end, released at the bottom station through the release ladder (CR-7).
// - LD-10 the day deadline (wave-1 T-L2): the Leisure deadline capped at the day's latest closing (21:00), now outside the claim hours;
//        custody drains within the grace after closing.
// - LD-11 the last boarding on a long lift (wave-1 round 5, WAVE1-MERGE 5.10): a day rider boards only when its ride ends within its
//        deadline + grace, and never after its deadline (wave 3, MayBoard); on Gully (1,284 m fixed grip one way, a 2.8-hour ride) the
//        line empties at about 19:10 and no carrier holds a rider past closing + grace.
// - LD-12 the hub's "Last ride HH:MM" (1.1 T6, DECISIONS 736): LD-11's last boarding as a clock time, floored to the minute, never
//        after the closing (wave 3, DECISIONS 745 call 3: the slot showed "Last ride 21:16" at a 21:00 closing).
// - LD-12b the posted time: the hub and the trail sign post LD-12's minute floored to the quarter hour (Gully 19:10 -> 19:00),
//        never later than the minute a rider still boards; a closing on the quarter hour stays; -1 (no time) stays.
// - LD-13 day custody on a run (critic 2026-12-04 item 3): a day skier counts on site at its lodge through the whole lap, the ski
//        carrier included, so its claim never resolves Left mid-day and the counter books ONE arrival (one ticket) per day; a lodge
//        gone or a creature off its carrier stops the count.
// - LD-14 the line pass budget (critic 2026-12-04 item 7): an 831-rider closing drains with at most LinePassReleases releases and
//        LinePassVisibility hide changes per frame, every rider hidden and released exactly once, within ceil(831 / budget) + 1 frames.
// - LD-15 Close lift drains within one ride (T339 item 2; test slot 1: Gully with 53 riders took 4 h 20 min): the 2,630 m Gully loop
//        at 2.5 m/s, 53 riders at random places on both sides (adopted at a load, boarded before the close, one boarded on a chair
//        still coming into the base). Unloading at the top only, the last rider is off after up to a loop plus a ride; with the base
//        unload (OffAtBase) every rider gets off at the next station, the lift is empty within one ride, every rider gets off exactly
//        once, and nobody who just boarded gets off at the base.
// - LD-16 the way home after closing (T339 item 2; slot 1: day riders in custody until 23:29 and 01:38 after the 21:00 closing): the
//        hidden run down and walk end at most AfterCloseHomeFrames past the later of the deadline and the start home, never later than
//        the uncapped walk; with the last rides off by closing + grace, custody is empty by closing + grace + AfterCloseHomeFrames.
// - LD-18 off at the top: a fixed-grip chair keeps its riders to the crest at the unload line at every sim speed, a late pass still gets
//        them off behind the bullwheel, and the skier comes down from the crest to the snow without a step.

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LiftDayTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Ld1Order();
            Ld2Intercept();
            Ld3InLine();
            Ld4AtTop();
            Ld5Boarding();
            Ld6CloseLift();
            Ld7Corral();
            Ld8Frames();
            Ld9TopHandoff();
            Ld10DayDeadline();
            Ld11LastBoarding();
            Ld12LastRideTime();
            Ld12bPostedMinute();
            Ld13DayCustody();
            Ld14LinePassBudget();
            Ld15CloseDrain();
            Ld16HomeAfterClose();
            Ld17LoadGate();
            Ld18OffAtTheTop();
            s_Check = null;
        }

        /// <summary>LD-14 (critic 2026-12-04 item 7). A closing as the perf log saw it: 831 day riders leave at once (each a hide) and are
        /// released after their walk home (each a release), with the line pass's budget (SkiLiftDayRules.Take) and the backlog rerun the
        /// next frame. Every rider is hidden and released exactly once, no pass does more than its budget, and the drain ends within
        /// ceil(831 / budget) frames of the due time.</summary>
        /// <summary>LD-15 (T339 item 2). A 1-D model of the Gully loop: a chair at loop distance s is at plan position x = s on the up side
        /// (0 .. one way) and loopLen - s on the down side. The base is x = 0, the top x = one way; a station unloads within
        /// StationRadiusM. The proximity pass runs every 64 frames (ProximityEvery 8 render frames at sim speed 8). "Coming down" is the
        /// game's test: closer to the base than at the last pass.</summary>
        private static void Ld15CloseDrain()
        {
            const string W = "lift-day/LD-15";
            const float oneWay = 1284f, bullwheel = 31f, speed = 2.5f, radius = SkiRiderSystemRadius;
            const float loopLen = 2f * oneWay + 2f * bullwheel;   // 2,630 m
            const uint pass = 64, hour = 10923;
            uint ride = SkiLiftDayRules.RideFrames(oneWay, speed);
            float perFrame = speed / SkiLiftDayRules.FramesPerSecond;
            uint close = 1000000;
            var rng = new System.Random(339);
            const int n = 53;
            var s0 = new float[n];
            var boarded = new uint[n];
            for (int i = 0; i < n; i++)
            {
                s0[i] = (float)(rng.NextDouble() * loopLen);
                // up side: boarded at the base s / speed ago (a third adopted at a load: boarding unknown); down side: adopted (OD-7)
                bool up = s0[i] < oneWay;
                boarded[i] = up && i % 3 != 0 ? close - (uint)(s0[i] / perFrame) : 0u;
            }
            // rider 0: boarded on a chair still coming into the base (within the radius, x = 10 m on the down side)
            s0[0] = loopLen - 10f;
            boarded[0] = close;
            for (int variant = 0; variant < 2; variant++)
            {
                bool baseUnload = variant == 1;
                var s = (float[])s0.Clone();
                var lastX = new float[n];
                var off = new int[n];          // times off (custody: exactly once)
                var offAt = new uint[n];
                bool earlyBase = false;
                int left = n;
                for (int i = 0; i < n; i++)
                    lastX[i] = float.NaN;
                uint now = close;
                while (left > 0 && now - close < 3 * ride + 4 * hour)
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (off[i] > 0)
                            continue;
                        float x = s[i] <= oneWay + bullwheel ? math.min(s[i], oneWay) : math.max(0f, loopLen - s[i] - bullwheel);
                        bool comingDown = !float.IsNaN(lastX[i]) && x < lastX[i] - 0.1f;
                        lastX[i] = x;
                        bool atBase = x < radius, atTop = SkiCustodyRules.UnloadsAtTop("fixedGrip", (x - oneWay) * (x - oneWay), comingDown);
                        if (atTop || (baseUnload && atBase && SkiLiftDayRules.OffAtBase(comingDown, boarded[i], now, ride)))
                        {
                            if (atBase && boarded[i] != 0u && now - boarded[i] < ride / 2)
                                earlyBase = true;
                            off[i]++;
                            offAt[i] = now;
                            left--;
                        }
                    }
                    now += pass;
                    for (int i = 0; i < n; i++)
                        s[i] = (s[i] + perFrame * pass) % loopLen;
                }
                uint drain = 0;
                bool once = true;
                for (int i = 0; i < n; i++)
                {
                    once &= off[i] == 1;
                    drain = math.max(drain, offAt[i] - close);
                }
                double hours = drain / (double)hour;
                Console.WriteLine($"  LD-15 Gully, {n} riders, {(baseUnload ? "top + base unload" : "top unload only")}: empty {hours:F2} game hours after Close lift " +
                                  $"(one ride {ride / (double)hour:F2} h, a loop {loopLen / speed * SkiLiftDayRules.FramesPerSecond / hour:F2} h)");
                s_Check(left == 0 && once, W, $"{(baseUnload ? "base" : "top")} variant: {left} rider(s) still aboard, or one got off twice");
                if (baseUnload)
                {
                    // one ride plus the bullwheels: a rider just past the top radius rides the whole way down
                    uint bound = SkiLiftDayRules.RideFrames(oneWay + 2f * bullwheel, speed) + 2 * pass;
                    s_Check(drain <= bound, W, $"with the base unload the lift empties within one ride: {hours:F2} h > {bound / (double)hour:F2} h");
                    s_Check(!earlyBase, W, "a rider who just boarded got off at the base");
                }
                else
                    s_Check(drain > ride + ride / 2, W, $"the old rule (top only) should take longer than 1.5 rides (the slot's 4 h 20 min): {hours:F2} h");
            }
            s_Check(!SkiLiftDayRules.OffAtBase(false, 0u, 5000u, ride), W, "a carrier going up never unloads at the base");
            s_Check(SkiLiftDayRules.OffAtBase(true, 0u, 5000u, ride), W, "an adopted rider (no boarding frame) coming down gets off");
            s_Check(!SkiLiftDayRules.OffAtBase(true, 4000u, 5000u, ride) && SkiLiftDayRules.OffAtBase(true, 4000u, 4000u + ride / 2 + 1, ride), W,
                    "a rider who boarded within half a ride stays on; past it, it gets off");
            s_Check(!SkiLiftDayRules.OffAtBase(true, 4000u, 4000u + SkiLiftDayRules.BaseWindowFrames, 0u) &&
                    SkiLiftDayRules.OffAtBase(true, 4000u, 4000u + SkiLiftDayRules.BaseWindowFrames + 1, 0u), W,
                    "no ride known: the BaseWindowFrames window");
            s_Check(!SkiLiftDayRules.OffAtBase(true, uint.MaxValue - 10, 20u, ride), W, "wrap-safe");
        }

        /// <summary>SkiRiderSystem.StationRadiusM (the system is not linked into the host): the station radius the model unloads within.</summary>
        private const float SkiRiderSystemRadius = 14f;

        /// <summary>LD-18. The top of a fixed grip in plan, prefab-local: the up lane at x 1.8 from z -inf, the bullwheel (1.8 m, its center
        /// 0.2 m behind the origin), the down lane back. The base lies 1 km down the line.</summary>
        private static void Ld18OffAtTheTop()
        {
            const string W = "lift-day/LD-18", Lift = "fixedGrip";
            const float lane = 1.8f, wheelZ = 0.2f, start = 60f;
            float half = math.PI * lane;
            float2 At(float s)   // s = 0 at the wheel's tangent point
            {
                if (s < 0f)
                    return new float2(lane, wheelZ + s);
                if (s > half)
                    return new float2(-lane, wheelZ - (s - half));
                return new float2(lane * math.cos(s / lane), wheelZ + lane * math.sin(s / lane));
            }
            var baseAt = new float2(0f, -1000f);
            foreach (float step in new[] { 0.333f, 0.667f, 1.333f, 2.667f, 6f, 10f })
            {
                float first = float.MaxValue, last = float.MinValue, low = float.MaxValue;
                int missed = 0;
                for (int k = 0; k < 200; k++)
                {
                    float s = -start + step * k / 200f, d2 = float.NaN;
                    bool off = false;
                    for (; s < start && !off; s += step)
                    {
                        float2 p = At(s);
                        float b2 = math.distancesq(p, baseAt);
                        bool down = !float.IsNaN(d2) && b2 < d2 - 0.01f;
                        d2 = b2;
                        if (!SkiCustodyRules.UnloadsAtTop(Lift, math.lengthsq(p), down))
                            continue;
                        off = true;
                        first = math.min(first, s);
                        last = math.max(last, s);
                        low = math.min(low, StationDeckRules.UnloadDeckM(Lift, p.y));
                    }
                    missed += off ? 0 : 1;
                }
                s_Check(missed == 0, W, step + " m a pass: " + missed + " of 200 chairs take their riders down again");
                s_Check(first > -2f, W, step + " m a pass: a rider gets off " + (-first).ToString("F1") + " m before the wheel");
                if (step < 2.7f)   // the game's passes, 1x to 8x
                    s_Check(low >= 0.85f && last < half, W, step + " m a pass: off at a deck of " + low.ToString("F2") + " m, " + last.ToString("F1") + " m around the wheel");
            }
            s_Check(!SkiCustodyRules.UnloadsAtTop(Lift, 13f * 13f, false) && SkiCustodyRules.UnloadsAtTop(Lift, 13f * 13f, true), W, "13 m before the top: still on, behind it: off");
            foreach (string id in new[] { "detachable", "gondola", "tram", "tbar", null })
                s_Check(SkiCustodyRules.UnloadsAtTop(id, 8f * 8f, false) && StationDeckRules.UnloadDeckM(id, 0f) == 0f, W, (id ?? "unknown") + ": off in the station, as before");
            // the step off: level over the crest, then down the run-out, never steeper than it
            float prev = StationDeckRules.StepOffLift(1f, 0f);
            s_Check(prev == 1f && StationDeckRules.StepOffLift(1f, StationDeckRules.CrestToZ + 1.4f) == 1f, W, "a skier sinks into the crest");
            bool smooth = true;
            for (float m = 0.1f; m < 8f; m += 0.1f)
            {
                float y = StationDeckRules.StepOffLift(1f, m);
                smooth &= y <= prev && prev - y <= 0.1f / StationDeckRules.StepOffFallM + 1e-4f;
                prev = y;
            }
            s_Check(smooth && prev == 0f, W, "the way down from the crest jumps, or ends " + prev + " m over the snow");
        }

        /// <summary>LD-16 (T339 item 2).</summary>
        private static void Ld16HomeAfterClose()
        {
            const string W = "lift-day/LD-16";
            const uint hour = 10923, grace = SkiLiftDayRules.LastRideGraceFrames, cap = SkiLiftDayRules.AfterCloseHomeFrames;
            uint close = 2000000;   // 21:00
            uint run = SkiLiftDayRules.RunDownFrames(1284f), walk = SkiLiftDayRules.WalkFrames(500f);
            // the slot's case: a Gully rider off at the top at closing + grace (22:00), 500 m from its lodge
            uint top = close + grace;
            uint home = SkiLiftDayRules.HomeReadyAt(top, run + walk, close);
            Console.WriteLine($"  LD-16 Gully rider off at 22:00, lodge 500 m: home {(top + run + walk - close) / (double)hour + 21:F2} h uncapped, " +
                              $"{(home - close) / (double)hour + 21:F2} h capped");
            s_Check(home == top + cap, W, $"off at closing + grace: home at + {cap} frames, got + {home - top}");
            // the latest custody end: no rider is aboard past closing + grace (LD-11), so none is in custody past closing + grace + cap
            bool bounded = true, neverLater = true, early = true;
            for (uint t = close - 6 * hour; t <= close + grace; t += 101)
                foreach (uint hidden in new[] { 0u, 600u, run, run + walk, 5 * hour })
                {
                    uint h = SkiLiftDayRules.HomeReadyAt(t, hidden, close);
                    bounded &= !SkiLiftDayRules.AtOrAfter(h, close + grace + cap + 1);
                    neverLater &= !SkiLiftDayRules.AtOrAfter(h, t + hidden + 1);
                    // a skier who leaves early and is home before the deadline + cap keeps its walk
                    if (SkiLiftDayRules.AtOrAfter(close + cap, t + hidden))
                        early &= h == t + hidden;
                }
            s_Check(bounded, W, "a day skier starting home by closing + grace is home by closing + grace + AfterCloseHomeFrames");
            s_Check(neverLater, W, "the cap never makes the way home longer");
            s_Check(early, W, "a short way home is unchanged");
            s_Check(SkiLiftDayRules.HomeReadyAt(close + 5 * hour, 2 * hour, close) == close + 5 * hour + cap, W,
                    "starting home late (a rider adopted after closing): at most AfterCloseHomeFrames from now");
            s_Check(SkiLiftDayRules.HomeReadyAt(uint.MaxValue - 100, 50, uint.MaxValue - 200) == uint.MaxValue - 50, W, "wrap-safe");
        }

        private static void Ld14LinePassBudget()
        {
            const string W = "lift-day/LD-14";
            const int n = 831;
            var hidden = new bool[n];
            var released = new bool[n];
            var leaving = new bool[n];
            int hides = 0, releases = 0, maxRel = 0, maxVis = 0, frames = 0;
            bool backlog = true;
            // frame 0: all due to leave; the walk home is 0 frames (worst case: every release due at once)
            while (backlog && frames < 10000)
            {
                backlog = false;
                int rel = SkiLiftDayRules.LinePassReleases, vis = SkiLiftDayRules.LinePassVisibility;
                int usedRel = 0, usedVis = 0;
                for (int i = 0; i < n; i++)
                {
                    if (released[i])
                        continue;
                    if (leaving[i])
                    {
                        if (!SkiLiftDayRules.Take(ref rel)) { backlog = true; continue; }
                        released[i] = true;
                        releases++;
                        usedRel++;
                        continue;
                    }
                    if (vis <= 0) { backlog = true; continue; }
                    leaving[i] = true;
                    if (!hidden[i] && SkiLiftDayRules.Take(ref vis))
                    {
                        hidden[i] = true;
                        hides++;
                        usedVis++;
                    }
                }
                maxRel = System.Math.Max(maxRel, usedRel);
                maxVis = System.Math.Max(maxVis, usedVis);
                frames++;
            }
            bool all = true;
            for (int i = 0; i < n; i++)
                all &= hidden[i] && released[i];
            s_Check(all && hides == n && releases == n, W, $"every rider hidden once and released once ({hides} hides, {releases} releases of {n})");
            s_Check(maxRel <= SkiLiftDayRules.LinePassReleases && maxVis <= SkiLiftDayRules.LinePassVisibility, W,
                    $"no pass over budget (most releases {maxRel}, most hide changes {maxVis})");
            int bound = (n + SkiLiftDayRules.LinePassReleases - 1) / SkiLiftDayRules.LinePassReleases + 1;
            s_Check(frames <= bound, W, $"the closing drains in {frames} frames (bound {bound}: about {bound / 60.0:F1} s at 60 fps)");
            int b = 1;
            s_Check(SkiLiftDayRules.Take(ref b) && b == 0 && !SkiLiftDayRules.Take(ref b) && b == 0, W, "Take: one unit, then none");
        }

        /// <summary>LD-13. A day of three laps, step by step as SkiRiderSystem holds the skier: the intercept and the line (table), the chair
        /// (table), the top handoff (a ski carrier, m_OnCarrier), the bottom (TakeIntoLine: the table again). On site = CountsOnSite, as
        /// CopyDayCustody emits it. The counter books an arrival at every off-to-on step (SkiGuestCounterSystem's set difference); ResolveJob
        /// resolves an on-site claim to Left at the first off step.</summary>
        private static void Ld13DayCustody()
        {
            const string W = "lift-day/LD-13";
            // (in the table, on a carrier) per step: line, chair, carrier x 3 laps, then the way home in the table, then released
            var steps = new System.Collections.Generic.List<(bool table, bool carrier)>();
            for (int lap = 0; lap < 3; lap++)
            {
                steps.Add((true, false));    // line
                steps.Add((true, false));    // chair
                steps.Add((false, true));    // skiing down on a ski carrier
                steps.Add((false, true));
            }
            steps.Add((true, false));        // the way home (hidden, on the line anchor)
            steps.Add((false, false));       // released at the lodge: the day is over
            int arrivalsNew = 0, arrivalsOld = 0, leftNew = 0, leftOld = 0;
            bool wasNew = false, wasOld = false;
            for (int i = 0; i < steps.Count; i++)
            {
                (bool table, bool carrier) = steps[i];
                bool onNew = table ? SkiLiftDayRules.CountsOnSite(true, true, true, false, true, true)
                    : carrier && SkiLiftDayRules.CountsOnSite(true, true, true, true, true, true);
                bool onOld = table;   // 1.1 before the fix: the table only
                if (onNew && !wasNew) arrivalsNew++;
                if (!onNew && wasNew && i < steps.Count - 1) leftNew++;
                if (onOld && !wasOld) arrivalsOld++;
                if (!onOld && wasOld && i < steps.Count - 1) leftOld++;
                wasNew = onNew;
                wasOld = onOld;
            }
            s_Check(arrivalsNew == 1 && leftNew == 0, W, $"three laps on ski carriers: one arrival (one ticket), never Left mid-day (got {arrivalsNew} / {leftNew})");
            s_Check(arrivalsOld == 4 && leftOld == 3, W, $"the table alone (the bug) dropped out at every ski-down ({arrivalsOld} on-site starts, {leftOld} mid-day Left)");
            s_Check(!SkiLiftDayRules.CountsOnSite(true, true, true, true, true, false), W, "on a carrier with its lodge gone: not on site (it goes home at the bottom)");
            s_Check(!SkiLiftDayRules.CountsOnSite(true, true, true, true, false, true), W, "off its carrier (released, gone): not on site");
            s_Check(!SkiLiftDayRules.CountsOnSite(false, true, true, true, true, true) && !SkiLiftDayRules.CountsOnSite(false, true, true, false, true, true),
                    W, "a rider that is no day skier is never in the day books");
            s_Check(!SkiLiftDayRules.CountsOnSite(true, false, true, false, true, true) && !SkiLiftDayRules.CountsOnSite(true, true, false, true, true, true),
                    W, "no citizen or no lodge: not counted");
        }

        /// <summary>LD-12 (1.1 T6, DECISIONS 736): the hub's "Last ride HH:MM" is LD-11's last boarding as a clock time: closing + grace -
        /// the ride, floored to the minute. A boarding at that minute's first frame ends in time; one a minute later does not.</summary>
        private static void Ld12LastRideTime()
        {
            const string W = "lift-day/LD-12";
            uint gully = SkiLiftDayRules.RideFrames(1284f, 2.5f);
            int last = SkiLiftDayRules.LastRideMinute(21.0, gully);
            s_Check(last == 19 * 60 + 10, W, $"Gully at a 21:00 closing: last ride 19:10 (LD-11's line empties then), got {last / 60}:{last % 60:00}");
            int none = SkiLiftDayRules.LastRideMinute(16.5, 0u);
            s_Check(none == 16 * 60 + 30, W, $"no ride known at a 16:30 closing: the closing, 16:30 ({none})");
            int shortLift = SkiLiftDayRules.LastRideMinute(16.5, SkiLiftDayRules.RideFrames(400f, 5f));
            s_Check(shortLift == 16 * 60 + 30, W, $"a 400 m detachable (4,800 frames, about 26 game minutes): the closing, 16:30 ({shortLift})");
            // the wave-2 slot case: Lift 2 (ride 148 s = 8,880 frames, 49 game minutes) at a 21:00 closing showed 21:16; now 21:00
            int lift2 = SkiLiftDayRules.LastRideMinute(21.0, 148u * 60u);
            s_Check(lift2 == 21 * 60, W, $"a 49-minute ride at a 21:00 closing: 21:00, not 21:16 ({lift2 / 60}:{lift2 % 60:00})");
            // never after the closing, for any ride and either closing
            bool capped = true;
            foreach (double closeHour in new[] { 16.5, 21.0 })
                for (uint r = 0; r <= 40000u; r += 250u)
                    if (SkiLiftDayRules.LastRideMinute(closeHour, r) > (int)System.Math.Round(closeHour * 60.0))
                        capped = false;
            s_Check(capped, W, "the last ride minute is never after the closing minute");
            s_Check(SkiLiftDayRules.LastRideMinute(1.0, 100000u) == 0, W, "a ride longer than the day so far: never before midnight");
            // the minute agrees with MayBoard (the boarding gate): the frame at the start of the minute boards, the start of the next one does not
            const double framesPerMin = SkiLiftDayRules.FramesPerDay / 1440.0;
            uint dayStart = 1000000, close = dayStart + (uint)System.Math.Round(21.0 * 60.0 * framesPerMin);
            foreach (uint ride in new[] { 0u, 4800u, 9600u, gully })
            {
                int m = SkiLiftDayRules.LastRideMinute(21.0, ride);
                uint at = dayStart + (uint)System.Math.Ceiling(m * framesPerMin), next = dayStart + (uint)System.Math.Ceiling((m + 1) * framesPerMin);
                s_Check(SkiLiftDayRules.MayBoard(at, close, ride) && !SkiLiftDayRules.MayBoard(next, close, ride), W,
                        $"ride {ride}: minute {m} boards, minute {m + 1} does not");
            }
        }

        /// <summary>LD-12b: PostedMinute floors LastRideMinute to the quarter hour; never later than it, so the posted time always boards.</summary>
        private static void Ld12bPostedMinute()
        {
            const string W = "lift-day/LD-12b";
            int gully = SkiLiftDayRules.LastRideMinute(21.0, SkiLiftDayRules.RideFrames(1284f, 2.5f));
            s_Check(SkiLiftDayRules.PostedMinute(gully) == 19 * 60, W, $"Gully: 19:10 posts 19:00 ({SkiLiftDayRules.PostedMinute(gully)})");
            s_Check(SkiLiftDayRules.PostedMinute(16 * 60 + 30) == 16 * 60 + 30, W, "16:30 stays 16:30");
            s_Check(SkiLiftDayRules.PostedMinute(16 * 60 + 29) == 16 * 60 + 15, W, "16:29 posts 16:15");
            s_Check(SkiLiftDayRules.PostedMinute(21 * 60) == 21 * 60, W, "21:00 stays 21:00");
            s_Check(SkiLiftDayRules.PostedMinute(-1) == -1 && SkiLiftDayRules.PostedMinute(0) == 0, W, "-1 (no time) and midnight stay");
            bool safe = true;
            foreach (double closeHour in new[] { 16.5, 21.0 })
                for (uint r = 0; r <= 40000u; r += 250u)
                {
                    int m = SkiLiftDayRules.LastRideMinute(closeHour, r), p = SkiLiftDayRules.PostedMinute(m);
                    if (p > m || m - p >= SkiLiftDayRules.PostedStepMinutes || p % SkiLiftDayRules.PostedStepMinutes != 0)
                        safe = false;
                }
            s_Check(safe, W, "posted <= the last ride minute, within one step, on the quarter hour, for every ride and both closings");
        }

        /// <summary>LD-10 (wave 1, WAVE1-MERGE 5.8, T-L2 closing): a day rider's deadline is its Leisure deadline, never past the day's latest
        /// closing (21:00), and "now" outside the claim hours. With that, InLine sends every rider home within the grace after closing.</summary>
        private static void Ld10DayDeadline()
        {
            const string W = "lift-day/LD-10";
            uint now = 1000000, close = now + 4 * 10923;
            s_Check(SkiLiftDayRules.DayDeadline(now + 10923, true, close, now) == now + 10923, W, "a claim's deadline before closing is kept");
            s_Check(SkiLiftDayRules.DayDeadline(close, true, close, now) == close, W, "a deadline at closing is kept");
            s_Check(SkiLiftDayRules.DayDeadline(close + 13000, true, close, now) == close, W, "a Leisure past closing is capped (the 22:14 rider)");
            s_Check(SkiLiftDayRules.DayDeadline(close + 13000, false, 0u, now) == now, W, "outside the claim hours: now");
            s_Check(SkiLiftDayRules.DayDeadline(5, true, uint.MaxValue - 10, uint.MaxValue - 100) == uint.MaxValue - 10, W, "wrap-safe cap");
            // drain: a capped rider in line at closing + grace + 1 leaves; none taken in with less than MinDayLeftFrames before closing
            uint d = SkiLiftDayRules.DayDeadline(close + 13000, true, close, now);
            s_Check(SkiLiftDayRules.InLine(close + SkiLiftDayRules.LastRideGraceFrames + 1, d, close - 100) == LineExit.Leave, W, "drained within the grace");
            s_Check(!SkiLiftDayRules.Intercept(30f, true, true, close - SkiLiftDayRules.MinDayLeftFrames + 1, d), W, "no intake in the last half hour");
        }

        /// <summary>LD-11 (wave 1 round 5, T-L2 on long lifts). The system mirror: SkiRiderSystem.BoardFrom skips a day rider whose
        /// RideEndsInTime is false, the line pass sends it home (InLine with the ride), and the intercept takes no one in whose ride could
        /// not end in time. The ride is RideFrames (length / rope speed x 60), or the observed ride when longer.</summary>
        private static void Ld11LastBoarding()
        {
            const string W = "lift-day/LD-11";
            const uint hour = 10923, grace = SkiLiftDayRules.LastRideGraceFrames;
            s_Check(SkiLiftDayRules.RideFrames(1284f, 2.5f) == 30816u, W, "Gully: 1,284 m at 2.5 m/s = 30,816 frames (2.8 game hours)");
            s_Check(SkiLiftDayRules.RideFrames(800f, 5f) == 9600u && SkiLiftDayRules.RideFrames(800f, 0f) == 0u, W,
                    "800 m detachable 9,600 frames; unknown speed 0");
            uint close = 2000000;   // 21:00 (a night run open)
            uint ride = SkiLiftDayRules.RideFrames(1284f, 2.5f);
            uint last = close + grace - ride;   // the last frame a Gully rider may board
            s_Check(SkiLiftDayRules.RideEndsInTime(last, close, ride), W, "boards at the last frame: off at closing + grace exactly");
            s_Check(!SkiLiftDayRules.RideEndsInTime(last + 1, close, ride), W, "one frame later: refused");
            s_Check(SkiLiftDayRules.InLine(last + 1, close, last - 5000, ride) == LineExit.Leave, W, "in line past the last boarding: home");
            s_Check(SkiLiftDayRules.InLine(last, close, last - 5000, ride) == LineExit.Stay, W, "in line at the last boarding: stays");
            s_Check(SkiLiftDayRules.MayBoard(last, close, ride) && !SkiLiftDayRules.MayBoard(last + 1, close, ride), W, "MayBoard = the long-lift gate before the closing");
            // every boarding the rule allows ends by closing + grace: sweep the boarding frame across the evening
            bool allEnd = true;
            for (uint t = close - 8 * hour; t <= close + 2 * hour; t += 97)
                if (SkiLiftDayRules.RideEndsInTime(t, close, ride) && SkiLiftDayRules.AtOrAfter(t + ride, close + grace + 1))
                    allEnd = false;
            s_Check(allEnd, W, "no allowed boarding ends past closing + grace (the T-L2 bound)");
            // wave 3 (DECISIONS 745 call 3): no allowed boarding after the deadline, for any ride
            bool noneLate = true;
            foreach (uint r in new[] { 0u, 4800u, 8880u, 10923u, ride })
                for (uint t = close - 3 * hour; t <= close + 2 * hour; t += 37)
                    if (SkiLiftDayRules.MayBoard(t, close, r) && SkiLiftDayRules.AtOrAfter(t, close + 1))
                        noneLate = false;
            s_Check(noneLate, W, "no allowed boarding after the closing (wave 3)");
            // a short lift boards until the closing, not into the grace (before wave 3: until closing + grace - its ride)
            uint shortRide = SkiLiftDayRules.RideFrames(400f, 5f);
            s_Check(SkiLiftDayRules.InLine(close, close, close - 100, shortRide) == LineExit.Stay &&
                    SkiLiftDayRules.InLine(close + 1, close, close - 100, shortRide) == LineExit.Leave, W,
                    "a short lift boards until the closing");
            s_Check(SkiLiftDayRules.MayBoard(close, close, shortRide) && !SkiLiftDayRules.MayBoard(close + 1, close, shortRide), W,
                    "MayBoard: the closing frame boards, the next does not");
            // the 3-argument InLine is the 0-ride case (LD-3)
            s_Check(SkiLiftDayRules.InLine(close, close, close - 100) == LineExit.Stay &&
                    SkiLiftDayRules.InLine(close + grace, close, close - 100) == LineExit.Leave, W, "no ride known: boards until the closing");
            s_Check(SkiLiftDayRules.RideEndsInTime(5, uint.MaxValue - 100, 50), W, "wrap-safe");
        }

        private static void Ld1Order()
        {
            const string W = "lift-day/LD-1";
            s_Check(SkiLiftDayRules.LineOrder(true, 900, 5, false, 100, 1) < 0, W, "holding before line");
            s_Check(SkiLiftDayRules.LineOrder(false, 100, 9, true, 50, 1) > 0, W, "line after holding");
            s_Check(SkiLiftDayRules.LineOrder(false, 100, 9, false, 200, 1) < 0, W, "earlier first (FIFO)");
            s_Check(SkiLiftDayRules.LineOrder(false, 300, 1, false, 200, 9) > 0, W, "later second");
            s_Check(SkiLiftDayRules.LineOrder(false, 200, 1, false, 200, 9) < 0, W, "tie by index");
            s_Check(SkiLiftDayRules.LineOrder(false, uint.MaxValue - 5, 1, false, 10, 2) < 0, W, "wrap: the frame before the wrap is earlier");
            var list = new System.Collections.Generic.List<(bool h, uint r, int i)> { (false, 30, 3), (true, 99, 7), (false, 10, 4), (false, 30, 1) };
            list.Sort((a, b) => SkiLiftDayRules.LineOrder(a.h, a.r, a.i, b.h, b.r, b.i));
            s_Check(list[0].i == 7 && list[1].i == 4 && list[2].i == 1 && list[3].i == 3, W, "sorted order " + string.Join(",", list));
        }

        private static void Ld2Intercept()
        {
            const string W = "lift-day/LD-2";
            uint now = 100000, deadline = now + 3 * 10923;
            s_Check(SkiLiftDayRules.Intercept(30f, true, true, now, deadline), W, "near, lift, hours, day left");
            s_Check(!SkiLiftDayRules.Intercept(SkiLiftDayRules.InterceptRadiusM + 1f, true, true, now, deadline), W, "too far from the lodge");
            s_Check(!SkiLiftDayRules.Intercept(30f, false, true, now, deadline), W, "no lift in reach");
            s_Check(!SkiLiftDayRules.Intercept(30f, true, false, now, deadline), W, "outside the lift hours");
            s_Check(!SkiLiftDayRules.Intercept(30f, true, true, now, now + SkiLiftDayRules.MinDayLeftFrames - 1), W, "too little day left");
            s_Check(SkiLiftDayRules.Intercept(30f, true, true, now, now + SkiLiftDayRules.MinDayLeftFrames + 1), W, "just enough day left");
            s_Check(!SkiLiftDayRules.Intercept(30f, true, true, now, now - 5), W, "deadline passed");
        }

        private static void Ld3InLine()
        {
            const string W = "lift-day/LD-3";
            uint d = 500000;
            s_Check(SkiLiftDayRules.InLine(d - 100, d, d - 2000) == LineExit.Stay, W, "before the deadline");
            s_Check(SkiLiftDayRules.InLine(d, d, d - 2000) == LineExit.Stay, W, "at the deadline");
            s_Check(SkiLiftDayRules.InLine(d + 1, d, d - 2000) == LineExit.Leave, W, "one frame after the deadline: no boarding, home (wave 3)");
            s_Check(SkiLiftDayRules.InLine(d + 100, d, d - 2000) == LineExit.Leave, W, "no last ride in the grace any more (wave 3)");
            s_Check(SkiLiftDayRules.InLine(d + SkiLiftDayRules.LastRideGraceFrames + 1, d, d - 2000) == LineExit.Leave, W, "grace over");
            s_Check(SkiLiftDayRules.InLine(d + 10, d, d + 5) == LineExit.Leave, W, "reached the line after the deadline");
            s_Check(SkiLiftDayRules.InLine(3, 5, uint.MaxValue - 2) == LineExit.Stay, W, "wrap-safe: before the deadline across the wrap");
            s_Check(SkiLiftDayRules.InLine(5, 3, uint.MaxValue - 2) == LineExit.Leave, W, "wrap-safe: after the deadline across the wrap");
        }

        /// <summary>LD-9 (DECISIONS 722). The system mirror: SkiRiderSystem.UnloadAtTop asks DayTop first and calls TopHandoff only on a Lap;
        /// a Lap counts once whether a carrier took the rider (m_SkiLaps) or it ran down hidden. SkiCarrierSystem.Decide and TakeIntoLine
        /// ask CarrierLapAtBottom with the noted lodge.</summary>
        private static void Ld9TopHandoff()
        {
            const string W = "lift-day/LD-9";
            uint d = 500000, run = 2000;
            // the top before the deadline, open lift, lodge standing: a lap; a carrier takes it and the lap counts (and without a carrier too)
            s_Check(SkiLiftDayRules.DayTop(d - 10000, d, run, true) == TopExit.Lap, W, "before the deadline: a lap");
            int laps = 0, carriers = 0;
            foreach (bool carrierTakes in new[] { true, false })
            {
                TopExit e = SkiLiftDayRules.DayTop(d - 10000, d, run, true);
                bool onCarrier = e == TopExit.Lap && carrierTakes;   // only a lap may ask TopHandoff
                if (e == TopExit.Lap)
                    laps++;
                if (onCarrier)
                    carriers++;
            }
            s_Check(laps == 2 && carriers == 1, W, $"a lap counts with and without a carrier: {laps} laps, {carriers} on a carrier");
            // after the deadline (or a run down that would end past it): home, never a carrier
            s_Check(SkiLiftDayRules.DayTop(d - 500, d, run, true) == TopExit.Leave, W, "the run down ends past the deadline: home");
            s_Check(SkiLiftDayRules.DayTop(d + 1, d, run, true) == TopExit.Leave, W, "after the deadline: home");
            // the lodge gone: home (released at the station's walk lanes, L2's lodge-removed rule)
            s_Check(SkiLiftDayRules.DayTop(d - 10000, d, run, false) == TopExit.Leave, W, "lodge gone: home");
            // DayTop is AtTop while the lodge stands: the lift's service (open, closing, Closed) is no input, so a closed lift with day left
            // is a lap and never home
            for (uint now = d - 12000; now != d + 6000; now += 250)
                s_Check(SkiLiftDayRules.DayTop(now, d, run, true) == SkiLiftDayRules.AtTop(now, d, run), W, $"DayTop = AtTop at {now}");
            // a closing or Closed lift with day left: a carrier when S1a takes the rider; else the hidden lap, and that rider in the
            // closed lift's line is rerouted (L2), not sent home
            foreach (bool carrierTakes in new[] { true, false })
            {
                TopExit e = SkiLiftDayRules.DayTop(d - 10000, d, run, true);
                string route = e == TopExit.Leave ? "home" : carrierTakes ? "carrier" : "hidden lap";
                if (route == "hidden lap")
                    route = SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute ? "reroute" : "?";
                s_Check(route == (carrierTakes ? "carrier" : "reroute"), W, $"closed lift with day left, carrier {carrierTakes}: {route}");
            }
            // at the run's end: a day rider takes a known lift's line while its lodge stands, a closed lift's too (rerouted there)
            s_Check(SkiLiftDayRules.CarrierLapAtBottom(true, true, true, true), W, "day rider, lodge standing, lift open: the line");
            s_Check(SkiLiftDayRules.CarrierLapAtBottom(true, false, true, true), W, "day rider, lift closed: the line (L2 reroutes)");
            s_Check(!SkiLiftDayRules.CarrierLapAtBottom(true, true, true, false), W, "day rider, lodge gone: no line");
            s_Check(!SkiLiftDayRules.CarrierLapAtBottom(false, false, true, true), W, "no known lift at the bottom: no line");
            s_Check(!SkiLiftDayRules.CarrierLapAtBottom(true, false, false, false), W, "not a day rider, lift takes no riders: no line");
            s_Check(SkiLiftDayRules.CarrierLapAtBottom(true, true, false, false), W, "not a day rider: the lift decides");
            // ... and the release goes through the ladder at the bottom station: its station lane first, else a near lane, else the
            // widened base rings (W14), never the bare pose while a lane is in reach
            var bottom = new float3(0f, 100f, 0f);
            SkiCustodyRules.WalkLane Lane(float3 a, float3 b, bool station) =>
                new SkiCustodyRules.WalkLane(a, math.lerp(a, b, 1f / 3f), math.lerp(a, b, 2f / 3f), b, station);
            var lanes = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>
            {
                Lane(new float3(-5f, 100f, 8f), new float3(5f, 100f, 8f), true),
                Lane(new float3(-40f, 100f, 30f), new float3(40f, 100f, 30f), false),
            };
            s_Check(SkiCustodyRules.PickReleaseSpot(bottom, lanes, out float3 p) == SkiCustodyRules.ReleaseSpot.StationLane &&
                    math.abs(p.z - 8f) < 0.01f, W, "lodge gone on a carrier: released on the bottom station's walk lane " + p);
            lanes.RemoveAt(0);
            s_Check(SkiCustodyRules.PickReleaseSpot(bottom, lanes, out p) == SkiCustodyRules.ReleaseSpot.NearLane, W, "no station lane: the near lane");
        }

        private static void Ld4AtTop()
        {
            const string W = "lift-day/LD-4";
            uint d = 500000;
            s_Check(SkiLiftDayRules.AtTop(d - 5000, d, 1000) == TopExit.Lap, W, "a lap fits");
            s_Check(SkiLiftDayRules.AtTop(d - 500, d, 1000) == TopExit.Leave, W, "the run down ends after the deadline");
            s_Check(SkiLiftDayRules.AtTop(d + 1, d, 0) == TopExit.Leave, W, "after the deadline");
        }

        private static void Ld5Boarding()
        {
            const string W = "lift-day/LD-5";
            s_Check(SkiLiftDayRules.BoardingOpen(false, false, false, true), W, "open");
            s_Check(!SkiLiftDayRules.BoardingOpen(true, false, false, true), W, "held");
            s_Check(!SkiLiftDayRules.BoardingOpen(false, true, false, true), W, "Close lift");
            s_Check(!SkiLiftDayRules.BoardingOpen(false, false, true, true), W, "area closed");
            s_Check(!SkiLiftDayRules.BoardingOpen(false, false, false, false), W, "before the lift hours");
        }

        private static void Ld6CloseLift()
        {
            const string W = "lift-day/LD-6";
            int f = 0x40;   // a later round's bit survives
            f = SkiLiftDayRules.ApplyRequest(f, true);
            s_Check(f == 0x41 && SkiLiftDayRules.CloseRequested(f), W, "close sets bit 0 only: " + f);
            f = SkiLiftDayRules.ApplyRequest(f, true);
            s_Check(f == 0x41, W, "close twice is idempotent");
            f = SkiLiftDayRules.ApplyRequest(f, false);
            s_Check(f == 0x40 && !SkiLiftDayRules.CloseRequested(f), W, "open clears bit 0 only: " + f);
            int q = 0;   // a queue of requests: the last one wins
            foreach (bool close in new[] { true, false, true })
                q = SkiLiftDayRules.ApplyRequest(q, close);
            s_Check(SkiLiftDayRules.CloseRequested(q), W, "last request wins");
            s_Check(SkiLiftDayRules.ServiceOf(false, 12) == LiftServiceState.Open, W, "open with riders");
            s_Check(SkiLiftDayRules.ServiceOf(true, 3) == LiftServiceState.Closing, W, "closing: riders on the carriers");
            s_Check(SkiLiftDayRules.ServiceOf(true, 0) == LiftServiceState.Closed, W, "closed: empty");
        }

        private static void Ld7Corral()
        {
            const string W = "lift-day/LD-7";
            foreach (string lift in new[] { "fixedGrip", "detachable", "gondola", null })
            {
                float side = SkiLiftDayRules.LineSideM(lift);
                float2 head = SkiLiftDayRules.CorralSlot(0, side, out float2 f0);
                s_Check(math.abs(head.x - side) < 1e-5f && math.abs(head.y) < 1e-5f && f0.y == 1f, W, "head abreast of the load point, " + side + " m out (" + lift + ")");
                var seen = new System.Collections.Generic.HashSet<(int, int)>();
                float2 prev = head;
                for (int s = 1; s < 200; s++)
                {
                    float2 p = SkiLiftDayRules.CorralSlot(s, side, out float2 face);
                    s_Check(seen.Add(((int)math.round(p.x * 100f), (int)math.round(p.y * 100f))), W, "slot " + s + " repeats a spot (" + lift + ")");
                    s_Check(p.y <= 1e-5f && p.x >= side - 1e-4f, W, "slot " + s + " ahead of the load point or inside the clear side: " + p);
                    float gap = math.distance(p, prev);
                    s_Check(gap >= SkiCustodyRules.SlotSpacingM - 1e-3f && gap <= SkiLiftDayRules.LaneGapM + SkiLiftDayRules.LaneStaggerM + 1e-3f, W,
                            "slot " + s + " gap " + gap.ToString("F3"));
                    s_Check(face.x == 0f && face.y == 1f, W, "slot " + s + " faces the lift (" + lift + ")");
                    prev = p;
                }
            }
            float2 deep = SkiLiftDayRules.CorralSlot(-3, 2f, out _);
            s_Check(math.abs(deep.x - 2f) < 1e-5f && math.abs(deep.y) < 1e-5f, W, "a negative slot clamps to the head");
            // the clear side: the building's widest side minus the loading lane plus LineClearM (GR115-LINE reads the manifests)
            s_Check(SkiLiftDayRules.LineSideM("fixedGrip") > SkiLiftDayRules.FixedGripHalfXM - SkiLiftDayRules.FixedGripLaneXM &&
                    SkiLiftDayRules.LineSideM("detachable") > SkiLiftDayRules.DetachableHalfXM - SkiLiftDayRules.DetachableLaneXM &&
                    SkiLiftDayRules.LineSideM("gondola") > SkiLiftDayRules.GondolaHalfXM - SkiLiftDayRules.GondolaLaneXM, W, "line sides");
        }

        /// <summary>LD-17: the load gate. A line rider is seen in its corral slot LineStandFrames before it skates to the gate at the
        /// load point; only a rider at the gate boards (the fallback after LineFallbackFrames); the gate's two rows stand in the loading
        /// lane, clear of the corral, and the back row steps up faster than the next carrier comes.</summary>
        private static void Ld17LoadGate()
        {
            const string W = "lift-day/LD-17";
            const uint now = 100000u;
            s_Check(!SkiLiftDayRules.ToGate(0u, now, 0, 4), W, "a rider never drawn in a slot does not move up");
            s_Check(!SkiLiftDayRules.ToGate(now - SkiLiftDayRules.LineStandFrames + 1u, now, 0, 4), W, "the stand is not over");
            s_Check(SkiLiftDayRules.ToGate(now - SkiLiftDayRules.LineStandFrames, now, 0, 4), W, "the head moves up after its stand");
            s_Check(SkiLiftDayRules.ToGate(now - 9000u, now, 3, 4) && !SkiLiftDayRules.ToGate(now - 9000u, now, 4, 4), W, "as many as the gate has free places");
            s_Check(!SkiLiftDayRules.ToGate(now - 9000u, now, 0, 0), W, "a full gate takes nobody");
            s_Check(SkiLiftDayRules.LineStandFrames >= 180u && SkiLiftDayRules.LineStandFrames <= 600u, W, "a stand of 3-10 s: " + SkiLiftDayRules.LineStandFrames);
            s_Check(!SkiLiftDayRules.MayBoardFromLine(0u, now - 10u, now), W, "a ready rider not at the gate does not board");
            s_Check(!SkiLiftDayRules.MayBoardFromLine(now + 5u, now - 10u, now), W, "a rider still skating does not board");
            s_Check(SkiLiftDayRules.MayBoardFromLine(now, now - 10u, now), W, "a rider at the gate boards");
            s_Check(SkiLiftDayRules.MayBoardFromLine(0u, now - SkiLiftDayRules.LineFallbackFrames, now), W, "the fallback: a lift never stops on a stuck layout");
            s_Check(SkiLiftDayRules.MayBoardFromLine(10u, 4294967000u, 20u), W, "the frame counter wraps");
            s_Check(SkiLiftDayRules.ShuffleFrames(0f) == 1u && SkiLiftDayRules.ShuffleFrames(0.9f) == 60u, W, "skate frames: " + SkiLiftDayRules.ShuffleFrames(0.9f));
            s_Check(SkiLiftDayRules.GatePlaces(4) == 8 && SkiLiftDayRules.GatePlaces(8) == 16 && SkiLiftDayRules.GatePlaces(0) == 0 &&
                    SkiLiftDayRules.GatePlaces(12) == SkiLiftDayRules.GateMaxPlaces, W, "gate places: two rows, at most " + SkiLiftDayRules.GateMaxPlaces);
            s_Check(SkiLiftDayRules.GateStepUp(5, 4) == 1 && SkiLiftDayRules.GateStepUp(3, 4) == -1, W, "the back row steps up to its column");
            foreach (LiftTypeDef t in SkiCatalog.Lifts)
            {
                if (t.Mover == MoverKind.Shuttle)
                    continue;   // a tram boards in its hall
                int seats = t.SeatsPerCarrier, places = SkiLiftDayRules.GatePlaces(seats);
                float side = SkiLiftDayRules.LineSideM(t.Id);
                var seen = new System.Collections.Generic.HashSet<(int, int)>();
                for (int p = 0; p < places; p++)
                {
                    float2 g = SkiLiftDayRules.GateSpot(p, seats);
                    s_Check(seen.Add(((int)math.round(g.x * 100f), (int)math.round(g.y * 100f))), W, t.Id + ": gate place " + p + " repeats a spot");
                    s_Check(math.abs(g.x) <= side - SkiCustodyRules.SlotSpacingM * 0.5f, W, t.Id + ": gate place " + p + " reaches into the corral: " + g);
                    s_Check(math.abs(g.x) <= SkiLiftDayRules.LoadLateralM && g.y <= SkiLiftDayRules.GateAheadM + 1e-4f && g.y > -5f, W,
                            t.Id + ": gate place " + p + " outside the loading lane: " + g);
                    int up = SkiLiftDayRules.GateStepUp(p, seats);
                    if (up >= 0)
                        s_Check(SkiLiftDayRules.GateSpot(up, seats).y > g.y && math.abs(SkiLiftDayRules.GateSpot(up, seats).x - g.x) < 1e-4f, W, t.Id + ": step-up " + p + " -> " + up);
                }
                // the back row is at the front before the next carrier comes (spacing / speed), or every other carrier leaves half empty
                // At the closest pitch a loop can ride (SpacingM: CT-15's bound, carriers <= loop / SpacingM - 1), not the design
                float headwayS = t.SpacingM / math.max(0.1f, t.SpeedMps);
                float stepS = SkiLiftDayRules.ShuffleFrames(SkiLiftDayRules.GateRowM) / (float)SkiLiftDayRules.FramesPerSecond;
                s_Check(stepS + 16f / SkiLiftDayRules.FramesPerSecond < headwayS, W, t.Id + ": step-up " + stepS.ToString("F2") + " s + a line pass vs headway " + headwayS.ToString("F2") + " s");
                // One carrier at a time in the load window (-LoadBackM .. +LoadAheadM along the travel)
                s_Check(t.SpacingM > SkiLiftDayRules.LoadBackM + SkiLiftDayRules.LoadAheadM, W, t.Id + ": SpacingM " + t.SpacingM +
                        " m vs the load window " + (SkiLiftDayRules.LoadBackM + SkiLiftDayRules.LoadAheadM) + " m");
            }
            // the load point: the up side only (the down side runs a bullwheel apart), from just behind the load line to a few meters on
            s_Check(SkiLiftDayRules.AtLoadPoint(new float2(0f, 0f)) && SkiLiftDayRules.AtLoadPoint(new float2(0f, 5f)), W, "at the load point");
            s_Check(!SkiLiftDayRules.AtLoadPoint(new float2(3.5f, 0f)) && !SkiLiftDayRules.AtLoadPoint(new float2(-3.5f, 0f)), W, "the down side is no load point");
            s_Check(!SkiLiftDayRules.AtLoadPoint(new float2(0f, -3f)) && !SkiLiftDayRules.AtLoadPoint(new float2(0f, 9f)), W, "behind or past the load point");
        }

        private static void Ld8Frames()
        {
            const string W = "lift-day/LD-8";
            s_Check(SkiLiftDayRules.WalkFrames(167f) == 6000, W, "167 m walk = 100 s = 6000 frames: " + SkiLiftDayRules.WalkFrames(167f));
            s_Check(SkiLiftDayRules.WalkFrames(-5f) == 0, W, "negative distance");
            uint run = SkiLiftDayRules.RunDownFrames(900f);
            s_Check(run == 7800, W, "900 m lift: 1170 m run at 9 m/s = 130 s = 7800 frames: " + run);
        }
    }
}
