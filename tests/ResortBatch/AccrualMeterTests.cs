// AccrualMeter: the one accrual of the lift running charge, the run upkeep and the coach bill (AM-*).
// The golden (AM-GOLD) drives six meters through the same scripted year, pass by pass: the three legacy accruals as they stood in
// SkiLiftChargeSystem.cs and SkiRunUpkeepSystem.cs (main 833dcb11) and SkiBusChargeSystem.cs (main 5d67feca) before the meter (the
// OnUpdate gate, Charge, SetIdle and the exception path, with the ECS reads replaced by the script's inputs), and the three systems'
// Charge on AccrualMeter (the same glue as AccrualMeter's game part). After every tick the debit, the carry (bit for bit), the rate, the
// idle reason, the pass count, the balance and the log decisions must match (the bus: debit, carry, per-sign rates and ledger shares bit
// for bit; its log decisions changed on purpose, BusLines). The year: a lift under construction, the season hold, a summer tram with
// and without a lodge, no power past the debounce, the night, all lifts deleted, the census off, depots placed, gated and not working,
// no PlayerMoney, a load of an earlier save mid-month, an exception and a reload, and a frame-index wrap. The year totals are pinned
// below (literal values), so a change to SkiMoneyRules.Accrue that moves every side still fails here.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class AccrualMeterTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Rules();
            Gate();
            Logs();
            NoMoney();
            NotFinite();
            Golden(12, 1, PinLift12, PinUpkeep12, PinBus12);
            Golden(4, 7, PinLift4, PinUpkeep4, PinBus4);
        }

        // The year totals of the golden (credits debited from the City), first measured on the legacy code paths.
        private const long PinLift12 = 204920, PinUpkeep12 = 63203, PinLift4 = 204738, PinUpkeep4 = 62372;
        private const long PinBus12 = 98992, PinBus4 = 98968;

        // ── pure rules ────────────────────────────────────────────────────────────────────────────────────────────────────────

        private static void Rules()
        {
            const string w = "AM-1 rules";
            s_Check(AccrualMeter.IdleFor(1f, "zero") == null, w, "a positive rate bills");
            s_Check(AccrualMeter.IdleFor(0f, "zero") == "zero" && AccrualMeter.IdleFor(-3f, "zero") == "zero", w, "0 or less: the caller's reason");
            s_Check(AccrualMeter.IdleFor(float.NaN, "zero") == AccrualMeter.IdleNotFinite &&
                    AccrualMeter.IdleFor(float.PositiveInfinity, "zero") == AccrualMeter.IdleNotFinite &&
                    AccrualMeter.IdleFor(float.NegativeInfinity, "zero") == AccrualMeter.IdleNotFinite, w, "NaN and infinity: not finite");

            var m = new AccrualMeter("T");
            s_Check(!m.Armed && m.IdleReason == AccrualMeter.IdleNotArmed, w, "a new meter is not armed");
            m.Load(true);
            s_Check(m.Armed && m.IdleReason == AccrualMeter.IdleFirstPass && m.LastMonthlyRate == 0f, w, "a Game load arms, first pass pending");
            int d1 = m.Accrue(3500f, 1024, 12);
            s_Check(d1 == 13 && m.Carry == 0.671875f && m.LastMonthlyRate == 3500f, w, $"accrue 3500 over 1024 frames: 13 + carry 0.671875 ({d1}, {m.Carry:R})");
            m.Paid(d1);
            s_Check(m.DebitedThisLoad == 13, w, "paid: debited this load");
            s_Check(m.Idle("x") && !m.Idle("x") && m.Idle("y") && m.LastMonthlyRate == 0f && m.IdleReason == "y", w,
                    "idle: true on a reason transition only, rate 0");
            m.Disable();
            s_Check(m.IdleReason == AccrualMeter.IdleDisabled && m.LastMonthlyRate == 0f, w, "disabled");
            m.Load(false);
            s_Check(!m.Armed && m.IdleReason == AccrualMeter.IdleNotArmed && m.Carry == 0f && m.DebitedThisLoad == 0 && m.Passes == 0, w,
                    "a menu / Editor load disarms and forgets");
        }

        private static void Gate()
        {
            const string w = "AM-2 gate";
            var m = new AccrualMeter("T");
            m.Load(true);
            uint start = uint.MaxValue - 1000;
            s_Check(m.Advance(start, out uint e0) == AccrualMeter.Step.Anchor && e0 == 0, w, "the first tick anchors");
            s_Check(m.Advance(start + 1020, out _) == AccrualMeter.Step.Wait, w, "1020 frames: wait");
            s_Check(m.Advance(unchecked(start + 1028), out uint e1) == AccrualMeter.Step.Pass && e1 == 1028, w, $"across the wrap: a pass over 1028 ({e1})");
            s_Check(m.Advance(unchecked(start + 1028 + 1023), out _) == AccrualMeter.Step.Wait, w, "1023 after the pass: wait");
            m.Load(true);
            s_Check(m.Advance(5, out _) == AccrualMeter.Step.Anchor, w, "a load (an earlier save: the frame went back) anchors again");
            s_Check(m.Advance(5 + 1024, out uint e2) == AccrualMeter.Step.Pass && e2 == 1024, w, "then a pass after 1024");
        }

        private static void Logs()
        {
            const string w = "AM-3 logs";
            var m = new AccrualMeter("T");
            m.Load(true);
            s_Check(m.Billed(100.4f, out int b, out bool f) && b == 100 && f, w, "the first billed pass of a load logs, forced");
            s_Check(!m.Billed(100.2f, out _, out _), w, "same bucket: no line");
            s_Check(m.Billed(101f, out b, out f) && b == 101 && !f, w, "a new bucket logs, not forced");
            for (int i = 4; i <= 32; i++)
                m.Billed(101f, out _, out _);
            s_Check(m.Passes == 32 && m.Billed(101f, out _, out f) && !f, w, "the 33rd pass: the heartbeat");
            s_Check(m.Idle("idle") && m.Billed(101f, out _, out f) && f, w, "after an idle spell the first billed pass is forced at the same bucket");
            s_Check(m.IdleReason == "" && m.Idle("idle"), w, "billing clears the idle reason; the same reason logs again after a billed pass");
        }

        private static void NoMoney()
        {
            const string w = "AM-4 no PlayerMoney";
            var m = new AccrualMeter("T");
            m.Load(true);
            int d = m.Accrue(3500f, 1024, 12);
            float before = m.Carry;
            s_Check(m.Unpaid(d) && m.Carry == before + d && m.IdleReason == AccrualMeter.IdleNoMoney, w, "the debit goes back into the carry, warned");
            s_Check(!m.Unpaid(0), w, "warned once per load");
            m.Load(true);
            s_Check(m.Unpaid(0), w, "a new load warns again");
        }

        // Hidden bug of the legacy upkeep: its idle check was `monthlyRate <= 0f`, so a NaN rate passed, the carry became NaN and the
        // upkeep billed nothing for the rest of the load (no line said so). The lift charge's `!(total > 0f)` idled. The meter idles
        // with IdleNotFinite and bills again on the next finite rate.
        private static void NotFinite()
        {
            const string w = "AM-5 not finite";
            var legacy = new LegacyUpkeep();
            var meter = new NewUpkeep();
            var input = new Inputs { HasMask = true, UpkeepRate = 900f, HasMoney = true, Dpy = 12 };
            legacy.Load(true);
            meter.Load(true);
            uint frame = 0;
            legacy.Update(frame, input);
            meter.Update(frame, input);
            long legacyBefore = 0, meterBefore = 0;
            for (int pass = 1; pass <= 600; pass++)
            {
                frame += 1024;
                input.UpkeepRate = pass == 300 ? float.NaN : 900f;
                legacy.Update(frame, input);
                meter.Update(frame, input);
                if (pass == 299)
                {
                    legacyBefore = legacy.Money;
                    meterBefore = meter.Money;
                }
            }
            s_Check(legacyBefore == meterBefore && legacyBefore < -1000, w, $"identical before the NaN pass ({legacyBefore}, {meterBefore})");
            s_Check(legacy.Money == legacyBefore && float.IsNaN(legacy.Carry), w,
                    $"legacy (the bug): one NaN pass poisons the carry, nothing billed after it ({legacy.Money - legacyBefore})");
            s_Check(meter.Money - meterBefore <= -1050 && meter.Money - meterBefore >= -1056 && !float.IsNaN(meter.Meter.Carry), w,
                    $"meter: the NaN pass idles, the 300 passes after it bill 300/256 of a month of 900 ({meter.Money - meterBefore})");
            s_Check(meter.Events.Contains("idle:" + AccrualMeter.IdleNotFinite), w, "the NaN pass writes the idle line");
        }

        // ── the golden year ───────────────────────────────────────────────────────────────────────────────────────────────────

        private struct Inputs
        {
            public bool CensusArmed;
            public int LiftCount;
            public float LiftRate;
            public bool HasMask;
            public float UpkeepRate;
            public bool HasMoney;
            public int Dpy;
            public Depot[] Depots;   // SkiDaySystem.CopyDepots: empty while ski days are off
        }

        private struct Depot
        {
            public int Sign;
            public float DistanceM;
            public SkiDayRules.LodgeReject Verdict;
        }

        private static readonly float[] s_LiftLengthM = { 1200f, 2100.5f, 1789.3f, 3010.7f };

        /// <summary>The script at <paramref name="t"/> (share of the year 0..1, <paramref name="hour"/> of the game day).</summary>
        private static Inputs At(double t, double hour, int dpy)
        {
            int month = (int)math.floor(t * 12.0) % 12;
            bool winter = month <= 2 || month >= 10 || (month == 3 && t * 12.0 - 3.0 < 0.5);
            bool night = hour >= 21.0 || hour < 8.0;
            var x = new Inputs { Dpy = dpy, HasMoney = !(t >= 0.10 && t < 0.11) };

            // Lifts: fixed-grip, detachable, gondola, tram (built until 2 % of the year). The night hold changes no bill.
            x.CensusArmed = !(t >= 0.50 && t < 0.505);
            bool deleted = t >= 0.70 && t < 0.71;
            float total = 0f;
            for (int i = 0; i < 4 && !deleted; i++)
            {
                LiftTypeDef def = SkiCatalog.LiftByIndex(i);
                bool complete = !(i == 3 && t < 0.02);
                bool tram = def.Mover == MoverKind.Shuttle;
                bool lodgeNearTram = month >= 5;   // a lodge built near the tram's base in June: its sightseers
                bool held = !winter && !(tram && lodgeNearTram);
                bool areaOpen = LiftClosedRule.AreaOpenForBilling(winter, held);
                bool noPowerHeld = complete && i == 1 && t >= 0.30 && t < 0.31;
                SkiMoneyRules.LiftBilling billing = SkiMoneyRules.LiftChargeBillingOf(complete, noPowerHeld, areaOpen);
                total += SkiMoneyRules.LiftRate(billing, s_LiftLengthM[i], def.FixedPerMonth, def.PerKmPerMonth, LiftClosedRule.NoOpenRunShare(def));
                x.LiftCount++;
            }
            x.LiftRate = total;

            // Runs: no mask until the injection's first measure; snow builds through the early season; the lit run's cold hectares grow
            // at night; summer bills nothing (idle).
            x.HasMask = !(t < 0.002);
            double season = winter ? (month >= 10 ? (t * 12.0 - 10.0) / 2.0 : 1.0) : 0.0;
            float snowHa = (float)(12.37 * math.min(1.0, 0.15 + season));
            float coldLitHa = winter ? (float)(7.913 * (night ? 1.0 : 0.62)) : 0f;
            RunUpkeep gun = SkiRunUpkeepRates.PisteUpkeep(RunFeatures.FromKind((int)RunKind.Snowmaking), winter ? snowHa : 0f, winter ? 12.37f : 0f);
            RunUpkeep lit = SkiRunUpkeepRates.PisteUpkeep(RunFeatures.FromKind((int)RunKind.Night), coldLitHa * 0.8f, coldLitHa);
            RunUpkeep track = SkiRunUpkeepRates.TrackUpkeep(RunFeatures.FromKind((int)RunKind.CatTrack, true, true), 8123.4f, winter, true,
                                                            (float)math.frac(t * 97.0));
            RunUpkeep groomed = SkiRunUpkeepRates.PisteUpkeep(RunFeatures.FromKind((int)RunKind.Groomed), winter ? 4.4f : 0f, winter ? 4.4f : 0f);
            x.UpkeepRate = gun.Total + lit.Total + groomed.Total + track.Total;

            // Depots: none until 3 %; area 1 gets a depot 3.2 km out and one whose distance is not finite (the fixed part only), area 2
            // one 12.7 km out. The second is gated by the leisure tag for a while (still billed), then loses its hill lodge; area 2's
            // loses its road; ski days off for a spell (the list is empty); all three without a hill lodge late in the year.
            var depots = new List<Depot>(3);
            bool daysOff = t >= 0.55 && t < 0.555;
            bool noHill = t >= 0.90 && t < 0.91;
            if (!daysOff && t >= 0.03)
                depots.Add(new Depot { Sign = 1, DistanceM = 3214.7f, Verdict = noHill ? SkiDayRules.LodgeReject.NoHillLodge : SkiDayRules.LodgeReject.None });
            if (!daysOff && t >= 0.15)
                depots.Add(new Depot
                {
                    Sign = 1, DistanceM = float.NaN,
                    Verdict = noHill || (t >= 0.40 && t < 0.45) ? SkiDayRules.LodgeReject.NoHillLodge
                            : t >= 0.20 && t < 0.22 ? SkiDayRules.LodgeReject.NoLeisureTag : SkiDayRules.LodgeReject.None,
                });
            if (!daysOff && t >= 0.05)
                depots.Add(new Depot
                {
                    Sign = 2, DistanceM = 12706.3f,
                    Verdict = noHill ? SkiDayRules.LodgeReject.NoHillLodge : t >= 0.60 && t < 0.62 ? SkiDayRules.LodgeReject.NoRoad : SkiDayRules.LodgeReject.None,
                });
            x.Depots = depots.ToArray();
            return x;
        }

        private static void Golden(int dpy, int seed, long pinLift, long pinUpkeep, long pinBus)
        {
            string w = $"AM-GOLD dpy {dpy}";
            var oldLift = new LegacyLift();
            var newLift = new NewLift();
            var oldUpkeep = new LegacyUpkeep();
            var newUpkeep = new NewUpkeep();
            var oldBus = new LegacyBus();
            var newBus = new NewBus();
            void LoadAll(bool game)
            {
                oldLift.Load(game);
                newLift.Load(game);
                oldUpkeep.Load(game);
                newUpkeep.Load(game);
                oldBus.Load(game);
                newBus.Load(game);
            }

            double framesPerDay = SkiMoneyRules.TicksPerDay;
            long yearFrames = (long)(framesPerDay * dpy);
            uint start = uint.MaxValue - 300000u;   // the frame index wraps early in the year
            long sim = 0;
            long saveSim = -1;
            bool reloaded = false, crashed = false, rearmed = false, menu = false, staleSeen = false;
            int ticks = 0, mismatches = 0;
            var rnd = new System.Random(seed);
            LoadAll(true);

            while (sim < yearFrames)
            {
                double t = sim / (double)yearFrames;
                double hour = math.frac(sim / framesPerDay) * 24.0;
                Inputs x = At(t, hour, dpy);

                // A save at 25 % of the year, a load of it at 25.5 % (mid-month at 12 days a year): the frame index goes back.
                if (saveSim < 0 && t >= 0.25)
                    saveSim = sim;
                if (!reloaded && t >= 0.255)
                {
                    reloaded = true;
                    sim = saveSim;
                    LoadAll(true);
                    continue;
                }
                // An exception in both systems at 80 %, a trip to the menu and back at 82 %.
                if (!crashed && t >= 0.80)
                {
                    crashed = true;
                    oldLift.Crash();
                    newLift.Crash();
                    oldUpkeep.Crash();
                    newUpkeep.Crash();
                    oldBus.Crash();
                    newBus.Crash();
                }
                if (!menu && t >= 0.82)
                {
                    menu = true;
                    LoadAll(false);
                }
                if (menu && !rearmed && t >= 0.8201)
                {
                    rearmed = true;
                    LoadAll(true);
                }

                uint frame = unchecked(start + (uint)sim);
                oldLift.Update(frame, x);
                newLift.Update(frame, x);
                oldUpkeep.Update(frame, x);
                newUpkeep.Update(frame, x);
                oldBus.Update(frame, x);
                newBus.Update(frame, x);
                ticks++;

                string diff = Diff(oldLift, newLift, oldUpkeep, newUpkeep) ?? DiffBus(oldBus, newBus);
                if (diff != null && mismatches++ < 3)
                    s_Check(false, w, $"tick {ticks} frame {frame} (year {t:F5}): {diff}");
                if (oldBus.Disabled && !staleSeen)
                {
                    // The legacy kept the last pass's per-sign rates after an exception, so the hub showed a coach bill nothing charged.
                    staleSeen = true;
                    s_Check(oldBus.RateBySign.Count > 0 && newBus.RateBySign.Count == 0, w,
                            $"after the exception: legacy shows {oldBus.RateBySign.Count} stale sign rate(s), the meter path {newBus.RateBySign.Count}");
                }

                // The system's 4-frame slot; a slow frame now and then skips a slot or two.
                int r = rnd.Next(1000);
                sim += r < 3 ? 12 : r < 13 ? 8 : 4;
            }

            s_Check(mismatches == 0, w, $"{mismatches} tick(s) differ between the legacy accruals and AccrualMeter over {ticks} ticks");
            s_Check(oldLift.Events.Count == newLift.Events.Count && oldUpkeep.Events.Count == newUpkeep.Events.Count, w,
                    $"log decisions: lift {oldLift.Events.Count} vs {newLift.Events.Count}, upkeep {oldUpkeep.Events.Count} vs {newUpkeep.Events.Count}");
            for (int i = 0; i < Math.Min(oldLift.Events.Count, newLift.Events.Count); i++)
                if (!s_Check(oldLift.Events[i] == newLift.Events[i], w, $"lift log decision {i}: '{oldLift.Events[i]}' vs '{newLift.Events[i]}'"))
                    break;
            for (int i = 0; i < Math.Min(oldUpkeep.Events.Count, newUpkeep.Events.Count); i++)
                if (!s_Check(oldUpkeep.Events[i] == newUpkeep.Events[i], w, $"upkeep log decision {i}: '{oldUpkeep.Events[i]}' vs '{newUpkeep.Events[i]}'"))
                    break;

            long liftDebited = -newLift.Money, upkeepDebited = -newUpkeep.Money;
            double liftShare = newLift.Share, upkeepShare = newUpkeep.Share;
            Console.WriteLine($"INFO  {w}: {ticks} ticks, lift {newLift.Passes} passes (this load) debited {liftDebited} (exact {liftShare:F3}), " +
                              $"upkeep debited {upkeepDebited} (exact {upkeepShare:F3}); lift events {newLift.Events.Count}, upkeep events {newUpkeep.Events.Count}");
            s_Check(liftDebited == pinLift, w, $"the lift year total {liftDebited}, pinned {pinLift}");
            s_Check(upkeepDebited == pinUpkeep, w, $"the upkeep year total {upkeepDebited}, pinned {pinUpkeep}");
            // Independent oracle: the debits are the rate integral over the billed passes, less a carry under 1 credit lost at each of the
            // three loads and the one still held at the end (4 credits at most), plus float rounding.
            s_Check(liftDebited <= liftShare + 0.05 && liftDebited >= liftShare - 4.05, w, $"lift {liftDebited} vs the integral {liftShare:F3}");
            s_Check(upkeepDebited <= upkeepShare + 0.05 && upkeepDebited >= upkeepShare - 4.05, w, $"upkeep {upkeepDebited} vs the integral {upkeepShare:F3}");
            foreach (string e in new[] { "idle:lift census not running", "idle:no lifts", "warn" })
                s_Check(newLift.Events.Contains(e), w, "the script never reached the lift event " + e);
            foreach (string e in new[] { "idle:no active operations — all run gates off (too warm) or no runs placed",
                                         "idle:no injection mask measured yet (injection idle or disabled)", "warn" })
                s_Check(newUpkeep.Events.Contains(e), w, "the script never reached the upkeep event " + e);

            long busDebited = -newBus.Money;
            Console.WriteLine($"INFO  {w}: bus {newBus.Passes} passes (this load) debited {busDebited} (exact {newBus.Share:F3}); " +
                              $"legacy lines {oldBus.Events.Count}, meter lines {newBus.Events.Count}");
            s_Check(busDebited == pinBus, w, $"the bus year total {busDebited}, pinned {pinBus}");
            s_Check(busDebited <= newBus.Share + 0.05 && busDebited >= newBus.Share - 4.05, w, $"bus {busDebited} vs the integral {newBus.Share:F3}");
            s_Check(staleSeen, w, "the script never reached the bus exception");
            BusLines(w, oldBus, newBus);
        }

        // The bus's log decisions changed on purpose: the legacy wrote a line whenever the exact monthly total changed (before the debit,
        // also on an unpaid pass) and was silent with no depot; the meter writes the lift's [charge] grammar (a rounded-rate change, the
        // first billed pass after a load or an idle spell, a heartbeat every 32nd pass, a folded burst) and an [idle] line on a reason
        // transition. Every rate the legacy announced must still be announced, in the same order; zeros and repeats aside.
        private static void BusLines(string w, LegacyBus oldBus, NewBus newBus)
        {
            List<int> Announced(List<string> events, string prefix, int field)
            {
                var rates = new List<int>();
                foreach (string e in events)
                {
                    if (!e.StartsWith(prefix, StringComparison.Ordinal))
                        continue;
                    int rate = int.Parse(e.Split(':')[field]);
                    if (rate > 0 && (rates.Count == 0 || rates[rates.Count - 1] != rate))
                        rates.Add(rate);
                }
                return rates;
            }
            List<int> legacy = Announced(oldBus.Events, "line:", 2), meter = Announced(newBus.Events, "offer:", 3);
            s_Check(legacy.Count > 3 && string.Join(",", legacy) == string.Join(",", meter), w,
                    $"bus rates announced: legacy {string.Join(",", legacy)} vs meter {string.Join(",", meter)}");
            int legacyWarn = oldBus.Events.FindAll(e => e == "warn").Count, meterWarn = newBus.Events.FindAll(e => e == "warn").Count;
            s_Check(legacyWarn == meterWarn && legacyWarn > 0, w, $"bus no-PlayerMoney warnings: legacy {legacyWarn}, meter {meterWarn}");
            s_Check(newBus.Events.Contains("idle:" + NewBus.IdleNoDepot), w, "the script never reached the bus idle line");
            s_Check(oldBus.Events.Exists(e => e.StartsWith("line:0:", StringComparison.Ordinal)), w,
                    "the script never reached the legacy's all-depots-gone line");
        }

        private static string DiffBus(LegacyBus ob, NewBus nb)
        {
            if (Bits(ob.Carry) != Bits(nb.Meter.Carry)) return $"bus carry {ob.Carry:R} vs {nb.Meter.Carry:R}";
            if (ob.Money != nb.Money) return $"bus money {ob.Money} vs {nb.Money}";
            if (ob.Ledger.Count != nb.Ledger.Count) return $"bus ledger signs {ob.Ledger.Count} vs {nb.Ledger.Count}";
            foreach (KeyValuePair<int, double> kv in ob.Ledger)
                if (!nb.Ledger.TryGetValue(kv.Key, out double share) || BitConverter.DoubleToInt64Bits(share) != BitConverter.DoubleToInt64Bits(kv.Value))
                    return $"bus ledger sign {kv.Key}: {kv.Value:R} vs {share:R}";
            if (ob.Disabled)
                return null;   // the stale rates after an exception: checked once in Golden
            if (ob.RateBySign.Count != nb.RateBySign.Count) return $"bus signs {ob.RateBySign.Count} vs {nb.RateBySign.Count}";
            foreach (KeyValuePair<int, float> kv in ob.RateBySign)
                if (!nb.RateBySign.TryGetValue(kv.Key, out float rate) || Bits(rate) != Bits(kv.Value))
                    return $"bus sign {kv.Key} rate {kv.Value:R} vs {rate:R}";
            return null;
        }

        private static string Diff(LegacyLift ol, NewLift nl, LegacyUpkeep ou, NewUpkeep nu)
        {
            if (Bits(ol.CarryFraction) != Bits(nl.Meter.Carry)) return $"lift carry {ol.CarryFraction:R} vs {nl.Meter.Carry:R}";
            if (Bits(ol.LastMonthlyRate) != Bits(nl.Meter.LastMonthlyRate)) return $"lift rate {ol.LastMonthlyRate:R} vs {nl.Meter.LastMonthlyRate:R}";
            if (ol.IdleReason != nl.Meter.IdleReason) return $"lift idle '{ol.IdleReason}' vs '{nl.Meter.IdleReason}'";
            if (ol.ChargeCounter != nl.Meter.Passes) return $"lift passes {ol.ChargeCounter} vs {nl.Meter.Passes}";
            if (ol.Money != nl.Money) return $"lift money {ol.Money} vs {nl.Money}";
            if (ol.Events.Count != nl.Events.Count) return $"lift log decisions {ol.Events.Count} vs {nl.Events.Count}";
            if (Bits(ou.CarryFraction) != Bits(nu.Meter.Carry)) return $"upkeep carry {ou.CarryFraction:R} vs {nu.Meter.Carry:R}";
            if (Bits(ou.LastMonthlyRate) != Bits(nu.Meter.LastMonthlyRate)) return $"upkeep rate {ou.LastMonthlyRate:R} vs {nu.Meter.LastMonthlyRate:R}";
            if (ou.IdleReason != nu.Meter.IdleReason) return $"upkeep idle '{ou.IdleReason}' vs '{nu.Meter.IdleReason}'";
            if (ou.ChargeCounter != nu.Meter.Passes) return $"upkeep passes {ou.ChargeCounter} vs {nu.Meter.Passes}";
            if (ou.DebitedThisLoad != nu.Meter.DebitedThisLoad) return $"upkeep debited {ou.DebitedThisLoad} vs {nu.Meter.DebitedThisLoad}";
            if (ou.Money != nu.Money) return $"upkeep money {ou.Money} vs {nu.Money}";
            if (ou.Events.Count != nu.Events.Count) return $"upkeep log decisions {ou.Events.Count} vs {nu.Events.Count}";
            return null;
        }

        private static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

        // ── the legacy accruals (main 833dcb11), ECS reads replaced by Inputs; PlayerMoney is Money ──────────────────────────────

        /// <summary>SkiLiftChargeSystem before the meter: OnUpdate's gate (:388-409), Charge (:969-1037), SetIdle (:1120-1130), the
        /// exception path (:446-448), OnGameLoadingComplete's accrual fields (:338-370).</summary>
        private sealed class LegacyLift
        {
            public bool Armed, Disabled, CityWarned, ChargeFrameValid;
            public uint LastChargeFrame;
            public float CarryFraction;
            public long ChargeCounter;
            public int LastLoggedMonthlyRate;
            public string LastIdleReason;
            public float LastMonthlyRate;
            public string IdleReason = "not armed (not in a city)";
            public long Money;
            public readonly List<string> Events = new List<string>();

            public void Load(bool game)
            {
                Armed = false;
                Disabled = false;
                CityWarned = false;
                ChargeFrameValid = false;
                LastChargeFrame = 0;
                CarryFraction = 0f;
                ChargeCounter = 0;
                LastLoggedMonthlyRate = -1;
                LastIdleReason = null;
                LastMonthlyRate = 0f;
                IdleReason = "not armed (not in a city)";
                if (!game)
                    return;
                Armed = true;
                IdleReason = "first charge pass pending";
            }

            public void Crash()
            {
                Disabled = true;
                LastMonthlyRate = 0f;
                IdleReason = "disabled after an exception (see the !!! line)";
            }

            public void Update(uint frame, Inputs x)
            {
                if (Disabled || !Armed)
                    return;
                if (!ChargeFrameValid)
                {
                    ChargeFrameValid = true;
                    LastChargeFrame = frame;
                    return;
                }
                uint elapsed = frame - LastChargeFrame;
                if (elapsed >= 1024u)
                {
                    LastChargeFrame = frame;
                    Charge(elapsed, x);
                }
            }

            private void Charge(uint elapsedFrames, Inputs x)
            {
                if (!x.CensusArmed)
                {
                    SetIdle("lift census not running");
                    return;
                }
                float total = x.LiftRate;
                if (x.LiftCount == 0 || !(total > 0f))
                {
                    SetIdle("no lifts");
                    return;
                }
                int dpy = x.Dpy;
                LastMonthlyRate = total;
                int debit = SkiMoneyRules.Accrue(ref CarryFraction, total, elapsedFrames, dpy);
                if (debit > 0)
                {
                    if (!x.HasMoney)
                    {
                        CarryFraction += debit;
                        IdleReason = "the City entity has no PlayerMoney (charges accrue but are not billed)";
                        if (!CityWarned)
                        {
                            CityWarned = true;
                            Events.Add("warn");
                        }
                        return;
                    }
                    Money -= debit;
                }
                ChargeCounter++;
                LastIdleReason = null;
                IdleReason = "";
                int rateBucket = (int)math.round(total);
                bool log = rateBucket != LastLoggedMonthlyRate || ChargeCounter % 32 == 1;
                if (!log)
                    return;
                bool force = LastLoggedMonthlyRate < 0;
                LastLoggedMonthlyRate = rateBucket;
                Events.Add($"offer:{force}:{debit}:{rateBucket}");
            }

            private void SetIdle(string reason)
            {
                LastMonthlyRate = 0f;
                IdleReason = reason;
                if (LastIdleReason == reason)
                    return;
                LastIdleReason = reason;
                LastLoggedMonthlyRate = -1;
                Events.Add("idle:" + reason);
            }
        }

        /// <summary>SkiRunUpkeepSystem before the meter: OnUpdate's gate (:204-220), Charge's accrual and log decision (:237-313; the
        /// rate sums are Inputs.UpkeepRate), SetIdle (:455-467), the exception path (:224-226), OnGameLoadingComplete (:164-186).</summary>
        private sealed class LegacyUpkeep
        {
            private const float TicksPerDay = 262144;   // TimeSystem.kTicksPerDay
            public bool Armed, Disabled, CityWarned, ChargeFrameValid;
            public uint LastChargeFrame;
            public float CarryFraction;
            public long ChargeCounter;
            public int LastLoggedMonthlyRate;
            public string LastIdleReason;
            public float LastMonthlyRate;
            public long DebitedThisLoad;
            public string IdleReason = "not armed (not in a city)";
            public long Money;
            public float Carry => CarryFraction;
            public readonly List<string> Events = new List<string>();

            public void Load(bool game)
            {
                Armed = false;
                Disabled = false;
                CityWarned = false;
                ChargeFrameValid = false;
                CarryFraction = 0f;
                ChargeCounter = 0;
                LastLoggedMonthlyRate = -1;
                LastIdleReason = null;
                LastMonthlyRate = 0f;
                DebitedThisLoad = 0;
                IdleReason = "not armed (not in a city)";
                if (!game)
                    return;
                Armed = true;
                IdleReason = "first charge pass pending";
            }

            public void Crash()
            {
                Disabled = true;
                LastMonthlyRate = 0f;
                IdleReason = "disabled after an exception (see the !!! line)";
            }

            public void Update(uint frame, Inputs x)
            {
                if (Disabled || !Armed)
                    return;
                if (!ChargeFrameValid)
                {
                    ChargeFrameValid = true;
                    LastChargeFrame = frame;
                    return;
                }
                uint elapsed = frame - LastChargeFrame;
                if (elapsed < 1024u)
                    return;
                LastChargeFrame = frame;
                Charge(elapsed, x);
            }

            private void Charge(uint elapsedFrames, Inputs x)
            {
                if (!x.HasMask)
                {
                    SetIdle("no injection mask measured yet (injection idle or disabled)");
                    return;
                }
                float monthlyRate = x.UpkeepRate;
                if (monthlyRate <= 0f)
                {
                    SetIdle("no active operations — all run gates off (too warm) or no runs placed");
                    return;
                }
                LastMonthlyRate = monthlyRate;
                float monthFrames = TicksPerDay * math.max(1, x.Dpy) / 12f;
                CarryFraction += monthlyRate * (elapsedFrames / monthFrames);
                int debit = (int)CarryFraction;
                if (debit > 0)
                {
                    if (!x.HasMoney)
                    {
                        IdleReason = "the City entity has no PlayerMoney (charges accrue but are not billed)";
                        if (!CityWarned)
                        {
                            CityWarned = true;
                            Events.Add("warn");
                        }
                        return;
                    }
                    CarryFraction -= debit;
                    Money -= debit;
                    DebitedThisLoad += debit;
                }
                ChargeCounter++;
                LastIdleReason = null;
                IdleReason = "";
                int rateBucket = (int)math.round(monthlyRate);
                bool log = rateBucket != LastLoggedMonthlyRate || ChargeCounter % 32 == 1;
                if (log)
                {
                    bool force = LastLoggedMonthlyRate < 0;
                    LastLoggedMonthlyRate = rateBucket;
                    Events.Add($"offer:{force}:{debit}:{rateBucket}");
                }
            }

            private void SetIdle(string reason)
            {
                LastMonthlyRate = 0f;
                IdleReason = reason;
                if (LastIdleReason == reason)
                    return;
                LastIdleReason = reason;
                LastLoggedMonthlyRate = -1;
                Events.Add("idle:" + reason);
            }
        }

        // ── the systems' Charge on AccrualMeter; Begin / SetIdle / Debit mirror AccrualMeter's game part ──────────────────────────

        private abstract class MeterHost
        {
            public readonly AccrualMeter Meter;
            public bool Disabled;
            public long Money;
            public double Share;   // the exact amount of every accrued pass (the golden's independent oracle)
            public readonly List<string> Events = new List<string>();

            protected MeterHost(string tag)
            {
                Meter = new AccrualMeter(tag);
            }

            public long Passes => Meter.Passes;

            public virtual void Load(bool game)
            {
                Disabled = false;
                Meter.Load(game);
            }

            public virtual void Crash()
            {
                Disabled = true;
                Meter.Disable();
            }

            public void Update(uint frame, Inputs x)
            {
                if (Disabled || !Meter.Armed)
                    return;
                if (Meter.Advance(frame, out uint elapsed) != AccrualMeter.Step.Pass)
                    return;
                Charge(elapsed, x);
            }

            protected abstract void Charge(uint elapsed, Inputs x);

            protected bool Begin(float rate, string zeroReason)
            {
                string why = AccrualMeter.IdleFor(rate, zeroReason);
                if (why == null)
                    return true;
                SetIdle(why);
                return false;
            }

            protected void SetIdle(string reason)
            {
                if (Meter.Idle(reason))
                    Events.Add("idle:" + reason);
            }

            protected bool Debit(bool hasMoney, int debit)
            {
                if (debit <= 0)
                    return true;
                if (!hasMoney)
                {
                    if (Meter.Unpaid(debit))
                        Events.Add("warn");
                    return false;
                }
                Money -= debit;
                Meter.Paid(debit);
                return true;
            }

            protected void Offer(float rate, int debit)
            {
                if (Meter.Billed(rate, out int bucket, out bool force))
                    Events.Add($"offer:{force}:{debit}:{bucket}");
            }
        }

        /// <summary>SkiLiftChargeSystem.Charge on the meter (the ledger booking between Accrue and Debit is not the meter's).</summary>
        private sealed class NewLift : MeterHost
        {
            public NewLift() : base("Lifts") { }

            protected override void Charge(uint elapsed, Inputs x)
            {
                if (!x.CensusArmed)
                {
                    SetIdle("lift census not running");
                    return;
                }
                float total = x.LiftCount > 0 ? x.LiftRate : 0f;
                if (!Begin(total, "no lifts"))
                    return;
                int debit = Meter.Accrue(total, elapsed, x.Dpy);
                Share += SkiMoneyRules.AccruedShare(total, elapsed, x.Dpy);
                if (!Debit(x.HasMoney, debit))
                    return;
                Offer(total, debit);
            }
        }

        /// <summary>SkiRunUpkeepSystem.Charge on the meter (BookPerArea after a paid debit is not the meter's).</summary>
        private sealed class NewUpkeep : MeterHost
        {
            public NewUpkeep() : base("Upkeep") { }

            protected override void Charge(uint elapsed, Inputs x)
            {
                if (!x.HasMask)
                {
                    SetIdle("no injection mask measured yet (injection idle or disabled)");
                    return;
                }
                float monthlyRate = x.UpkeepRate;
                if (!Begin(monthlyRate, "no active operations — all run gates off (too warm) or no runs placed"))
                    return;
                int debit = Meter.Accrue(monthlyRate, elapsed, x.Dpy);
                Share += SkiMoneyRules.AccruedShare(monthlyRate, elapsed, x.Dpy);
                if (!Debit(x.HasMoney, debit))
                    return;
                Offer(monthlyRate, debit);
            }
        }

        /// <summary>SkiBusChargeSystem.Charge on the meter; the ledger is a per-sign sum of the booked shares.</summary>
        private sealed class NewBus : MeterHost
        {
            public const string IdleNoDepot = "no working depot (none placed, none passes its claim check, or ski days off)";
            public readonly Dictionary<int, float> RateBySign = new Dictionary<int, float>();
            public readonly Dictionary<int, double> Ledger = new Dictionary<int, double>();

            public NewBus() : base("Bus") { }

            private float MonthlyRateOf(int sign) => RateBySign.TryGetValue(sign, out float rate) ? rate : 0f;

            public override void Crash()
            {
                base.Crash();
                RateBySign.Clear();
            }

            public override void Load(bool game)
            {
                base.Load(game);
                RateBySign.Clear();
            }

            protected override void Charge(uint elapsed, Inputs x)
            {
                RateBySign.Clear();
                float total = 0f;
                int dpy = x.Dpy;
                for (int i = 0; i < x.Depots.Length; i++)
                {
                    Depot depot = x.Depots[i];
                    if (!SkiBusRules.IsBilled(depot.Verdict))
                        continue;
                    float rate = SkiBusRules.MonthlyBill(depot.DistanceM);
                    total += rate;
                    RateBySign[depot.Sign] = MonthlyRateOf(depot.Sign) + rate;
                    Ledger.TryGetValue(depot.Sign, out double booked);
                    Ledger[depot.Sign] = booked + SkiMoneyRules.AccruedShare(rate, elapsed, dpy);
                }
                if (!Begin(total, IdleNoDepot))
                    return;
                int debit = Meter.Accrue(total, elapsed, dpy);
                Share += SkiMoneyRules.AccruedShare(total, elapsed, dpy);
                if (!Debit(x.HasMoney, debit))
                    return;
                Offer(total, debit);
            }
        }

        /// <summary>SkiBusChargeSystem before the meter (main 5d67feca): OnGameLoadingComplete (:57-68), OnUpdate's gate and the exception
        /// path (:70-95), Charge (:97-138); the ledger is a per-sign sum of the booked shares, a line is "line:billed:rate:not working".</summary>
        private sealed class LegacyBus
        {
            public bool Armed, Disabled, FrameValid, CityWarned;
            public uint LastFrame;
            public float Carry;
            public float LastLoggedRate = -1f;
            public long Money;
            public readonly Dictionary<int, float> RateBySign = new Dictionary<int, float>();
            public readonly Dictionary<int, double> Ledger = new Dictionary<int, double>();
            public readonly List<string> Events = new List<string>();

            private float MonthlyRateOf(int sign) => RateBySign.TryGetValue(sign, out float rate) ? rate : 0f;

            public void Load(bool game)
            {
                Armed = game;
                Disabled = false;
                FrameValid = false;
                CityWarned = false;
                Carry = 0f;
                LastLoggedRate = -1f;
                LastFrame = 0;
                RateBySign.Clear();
            }

            public void Crash()
            {
                Disabled = true;
                Events.Add("error");
            }

            public void Update(uint frame, Inputs x)
            {
                if (Disabled || !Armed)
                    return;
                if (!FrameValid)
                {
                    FrameValid = true;
                    LastFrame = frame;
                    return;
                }
                uint elapsed = frame - LastFrame;
                if (elapsed < 1024u)
                    return;
                LastFrame = frame;
                Charge(elapsed, x);
            }

            private void Charge(uint elapsedFrames, Inputs x)
            {
                RateBySign.Clear();
                float total = 0f;
                int billed = 0;
                int dpy = x.Dpy;
                for (int i = 0; i < x.Depots.Length; i++)
                {
                    Depot depot = x.Depots[i];
                    if (!SkiBusRules.IsBilled(depot.Verdict))
                        continue;
                    float rate = SkiBusRules.MonthlyBill(depot.DistanceM);
                    total += rate;
                    billed++;
                    RateBySign[depot.Sign] = MonthlyRateOf(depot.Sign) + rate;
                    Ledger.TryGetValue(depot.Sign, out double booked);
                    Ledger[depot.Sign] = booked + SkiMoneyRules.AccruedShare(rate, elapsedFrames, dpy);
                }
                if (total != LastLoggedRate && (LastLoggedRate >= 0f || billed > 0))
                {
                    LastLoggedRate = total;
                    Events.Add($"line:{billed}:{(int)math.round(total)}:{x.Depots.Length - billed}");
                }
                int debit = SkiMoneyRules.Accrue(ref Carry, total, elapsedFrames, dpy);
                if (debit <= 0)
                    return;
                if (!x.HasMoney)
                {
                    Carry += debit;
                    if (!CityWarned)
                    {
                        CityWarned = true;
                        Events.Add("warn");
                    }
                    return;
                }
                Money -= debit;
            }
        }
    }
}
