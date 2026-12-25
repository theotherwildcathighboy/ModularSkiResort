// The tram's riders, a lift that cannot run, a storm stop. Where-tags `season/TS125-*`.
// - TS125-CORRAL  the tram line stands behind its hall (SkiLiftDayRules.TramCorralLocal + CorralSlot with TramLineSideM): 300 slots
//                 outside the shipped hall's bounds (x -23.95..20.40, z -12..12), centered on the line axis, every rider facing the hall.
// - TS125-ENTRY   a lodge feeds a tram within SkiLiftSpreadRules.TramReachM whatever its nearest lift is (the Corwen replay: the tram
//                 267 m from its lodge, the lodge's chair 100 m); a chair at the same walk does not; the tram's weight falls with the walk.
// - TS125-SEASON  off-season a tram runs (and bills in full) only with a lodge in reach (its sightseers); without one it holds and bills
//                 the held share. Loop lifts are unchanged.
// - TS125-POWER   without power past the custody's debounce: NoPower (25 %); a shorter blip keeps the full rate.
// - TS125-CLOSE   a lift the player closed bills a tenth once its last rider is off, for the time it is closed.
// - TS125-STORM   a storm-held lift's line does not wait it out (it goes elsewhere or home); a timed top wait still does; the ski day
//                 still counts a storm-held lift.
// - TS125-SRC     the wiring: the line pass and the entry see no power, the entry asks FeedsEntry, the charge bills LiftChargeBillingOf
//                 with the tram intake, the off-season keeps the tram's lodge open.

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class TramLineTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Corral(check);
            Entry(check);
            Season(check);
            Power(check);
            PlayerClose(check);
            Storm(check);
            Sources(check);
        }

        private static void Corral(Func<bool, string, string, bool> check)
        {
            const string W = "season/TS125-CORRAL";
            float3 head = SkiLiftDayRules.TramCorralLocal;
            check(head.z > SkiLiftDayRules.TramBackZM && math.abs(head.x - SkiLiftDayRules.TramAxisXM) < 1e-4f, W,
                  "the tram line's head is not behind the hall on the axis: " + head);
            check(SkiLiftDayRules.LineSideM("tram") == SkiLiftDayRules.TramLineSideM, W, "LineSideM(tram) is not the centered tram side");
            // the anchor frame: prefab position head, turned 180 deg about y (its +z faces the hall, prefab -z)
            quaternion turn = quaternion.RotateY(math.PI);
            float minZ = float.MaxValue, minX = float.MaxValue, maxX = float.MinValue;
            bool facing = true;
            for (int slot = 0; slot < 300; slot++)
            {
                float2 s = SkiLiftDayRules.CorralSlot(slot, SkiLiftDayRules.LineSideM("tram"), out float2 face);
                float3 p = head + math.mul(turn, new float3(s.x, 0f, s.y));
                float3 f = math.mul(turn, new float3(face.x, 0f, face.y));
                minZ = math.min(minZ, p.z);
                if (slot < SkiLiftDayRules.LaneSlots)
                {
                    minX = math.min(minX, p.x);
                    maxX = math.max(maxX, p.x);
                }
                facing &= f.z < -0.99f;
            }
            // a rider's body and skis reach about 1 m around the slot point
            check(minZ - 1f > 12f, W, $"a line slot stands within 1 m of the hall's back face (z {minZ:F2})");
            check(maxX < 20.4f && minX > -23.95f, W, $"the first lane leaves the hall's width ({minX:F2}..{maxX:F2})");
            check(math.abs(0.5f * (minX + maxX) - SkiLiftDayRules.TramAxisXM) < 0.25f, W,
                  $"the first lane is not centered on the axis ({minX:F2}..{maxX:F2})");
            check(facing, W, "a rider in the tram line does not face the hall");
        }

        private static void Entry(Func<bool, string, string, bool> check)
        {
            const string W = "season/TS125-ENTRY";
            // the Corwen replay: the tram base 267 m from the nearest lodge, the lodge's own chair 100 m away
            check(SkiLiftSpreadRules.FeedsEntry(267f, 100f, true), W, "a tram 267 m from the lodge is not fed (chair at 100 m)");
            check(!SkiLiftSpreadRules.FeedsEntry(267f, 100f, false), W, "a chair 167 m farther than the nearest lift is fed (EntryExtraM 150)");
            check(SkiLiftSpreadRules.FeedsEntry(240f, 100f, false), W, "a chair 140 m farther is not fed any more");
            check(!SkiLiftSpreadRules.FeedsEntry(SkiLiftSpreadRules.TramReachM + 1f, 200f, true) &&
                  SkiLiftSpreadRules.FeedsEntry(SkiLiftSpreadRules.TramReachM + 1f, SkiLiftSpreadRules.TramReachM - 100f, true), W,
                  "past TramReachM a tram is fed only within EntryExtraM of the nearest lift");
            float w167 = SkiLiftSpreadRules.EntryWeight(167f, 0f, true), w0 = SkiLiftSpreadRules.EntryWeight(0f, 0f, true);
            check(SkiLiftSpreadRules.EntryWeight(167f, 0f, false) == 0f && w167 > SkiLiftSpreadRules.EntryFloor && w167 < w0, W,
                  $"weights at 167 m extra: chair 0, tram {w167:F3} (between the floor and {w0:F3})");
            check(SkiLiftSpreadRules.EntryWeight(100f, 30f, true) == SkiLiftSpreadRules.EntryWeight(100f, 30f), W,
                  "a tram inside EntryExtraM weighs like any lift");
            check(SkiLiftSpreadRules.SummerLodge(SkiLiftSpreadRules.TramReachM, false) && !SkiLiftSpreadRules.SummerLodge(SkiLiftSpreadRules.TramReachM + 1f, false) &&
                  SkiLiftSpreadRules.SummerLodge(SkiLiftSpreadRules.TramReachM + 1f, true), W, "a summer lodge stands within TramReachM or in the tram's base area");
            check(SkiLiftSpreadRules.EntryWeight(5000f, 0f, true) >= SkiLiftSpreadRules.EntryFloor, W, "a tram's weight goes below the floor");
        }

        private static void Season(Func<bool, string, string, bool> check)
        {
            const string W = "season/TS125-SEASON";
            LiftTypeDef tram = SkiCatalog.LiftById("tram"), chair = SkiCatalog.LiftByIndex(0);
            check(tram != null && tram.Mover == MoverKind.Shuttle, W, "no Shuttle tram in the catalog");
            if (tram == null)
                return;
            check(!LiftClosedRule.ClosedForLift(true, tram, true) && LiftClosedRule.ClosedForLift(true, tram, false), W,
                  "off-season the tram runs only with a lodge in reach");
            check(!LiftClosedRule.ClosedForLift(false, tram, false) && !LiftClosedRule.ClosedForLift(false, tram, true), W,
                  "in season a tram never holds for want of a lodge");
            foreach (bool closed in new[] { false, true })
                foreach (bool intake in new[] { false, true })
                    check(LiftClosedRule.ClosedForLift(closed, chair, intake) == LiftClosedRule.ClosedForLift(closed, chair), W,
                          $"a chair's hold depends on the intake (closed {closed}, intake {intake})");
            check(LiftClosedRule.ClosedForLift(true, tram, true) == LiftClosedRule.ClosedForLift(true, tram), W,
                  "the 2-argument rule no longer means a tram with intake");
            // the bills: a 2,233 m tram (5,500 + 2,250/km = 10,524.25 in full)
            float Bill(bool intake)
            {
                bool held = LiftClosedRule.ClosedForLift(true, tram, intake);
                SkiMoneyRules.LiftBilling b = SkiMoneyRules.LiftChargeBillingOf(true, false, LiftClosedRule.AreaOpenForBilling(false, held));
                return SkiMoneyRules.LiftRate(b, 2233f, tram.FixedPerMonth, tram.PerKmPerMonth, LiftClosedRule.NoOpenRunShare(tram));
            }
            float with = Bill(true), without = Bill(false);
            check(Math.Abs(with - 10524.25f) < 0.01f, W, "a summer tram with its lodge bills " + with + ", not in full");
            check(Math.Abs(without - 0.1f * 10524.25f) < 0.01f, W, "a summer tram with no lodge bills " + without + ", not 10 %");
            check(LiftServedRule.Carries(true, LiftPower.Powered, LiftClosedRule.ClosedForLift(true, tram, true)) &&
                  !LiftServedRule.Carries(true, LiftPower.Powered, LiftClosedRule.ClosedForLift(true, tram, false)), W,
                  "the summer tram's loop gate does not follow its intake");
        }

        private static void Power(Func<bool, string, string, bool> check)
        {
            const string W = "season/TS125-POWER";
            check(LiftClosedRule.NoPowerHoldFrames == SkiCustodyRules.PowerDebounceFrames, W,
                  "the billing's no-power debounce is not the custody's");
            uint d = LiftClosedRule.NoPowerHoldFrames;
            check(!LiftClosedRule.NoPowerHeld(true, false, d - 1) && LiftClosedRule.NoPowerHeld(true, false, d) &&
                  !LiftClosedRule.NoPowerHeld(true, true, 100000) && !LiftClosedRule.NoPowerHeld(false, false, 100000), W,
                  "NoPowerHeld: only a complete lift unpowered past the debounce");
            const SkiMoneyRules.LiftBilling Full = SkiMoneyRules.LiftBilling.Full, NoPower = SkiMoneyRules.LiftBilling.NoPower,
                NoOpenRun = SkiMoneyRules.LiftBilling.NoOpenRun, Unfinished = SkiMoneyRules.LiftBilling.Unfinished;
            check(SkiMoneyRules.LiftChargeBillingOf(true, false, true) == Full, W, "a running lift does not bill in full");
            check(SkiMoneyRules.LiftChargeBillingOf(true, true, true) == NoPower && SkiMoneyRules.LiftChargeBillingOf(true, true, false) == NoOpenRun, W,
                  "a lift without power does not bill NoPower, or pays more than its neighbors while the ski area is closed");
            check(SkiMoneyRules.LiftChargeBillingOf(true, false, false) == NoOpenRun, W, "a season-held lift does not bill NoOpenRun");
            check(SkiMoneyRules.LiftChargeBillingOf(false, true, true) == Unfinished && SkiMoneyRules.LiftChargeBillingOf(false, false, false) == Unfinished, W,
                  "an unfinished lift does not bill Unfinished");
            foreach (LiftTypeDef def in SkiCatalog.Lifts)
            {
                float full = SkiMoneyRules.LiftFullRate(1000f, def.FixedPerMonth, def.PerKmPerMonth);
                float off = SkiMoneyRules.LiftRate(SkiMoneyRules.LiftChargeBillingOf(true, true, true), 1000f, def.FixedPerMonth, def.PerKmPerMonth,
                                                   LiftClosedRule.NoOpenRunShare(def));
                check(Math.Abs(off - 0.25f * full) < 0.01f, W, def.Id + ": no power bills " + off + " of " + full + ", not 25 %");
            }
            // FG at Ash Flat without power, its area open: 25 % once past the debounce
            bool blip = LiftClosedRule.NoPowerHeld(true, false, 1024);
            check(SkiMoneyRules.LiftChargeBillingOf(true, blip, true) == Full, W, "a power blip of 1,024 frames already cut the bill");
        }

        /// <summary>The player's Close: a tenth from the moment the last rider is off, for every type and state, and only while it is closed.</summary>
        private static void PlayerClose(Func<bool, string, string, bool> check)
        {
            const string W = "season/TS125-CLOSE";
            const SkiMoneyRules.LiftBilling Closed = SkiMoneyRules.LiftBilling.ClosedByPlayer;
            check(LiftClosedRule.PlayerHeld(true, true, false, false) && !LiftClosedRule.PlayerHeld(true, true, true, false), W,
                  "the hold does not start when the last rider is off");
            check(LiftClosedRule.PlayerHeld(true, true, true, true), W, "a closed lift that stands without power waits for its riders");
            check(!LiftClosedRule.PlayerHeld(true, false, false, false) && !LiftClosedRule.PlayerHeld(true, false, false, true) &&
                  !LiftClosedRule.PlayerHeld(false, true, false, false), W, "an open or an unfinished lift is held by the player");
            foreach (bool noPower in new[] { false, true })
                foreach (bool areaOpen in new[] { false, true })
                {
                    check(SkiMoneyRules.LiftChargeBillingOf(true, noPower, areaOpen, true) == Closed, W, $"no power {noPower}, area open {areaOpen}: not billed as closed by the player");
                    check(SkiMoneyRules.LiftChargeBillingOf(true, noPower, areaOpen, false) == SkiMoneyRules.LiftChargeBillingOf(true, noPower, areaOpen), W,
                          $"no power {noPower}, area open {areaOpen}: a lift that is not closed bills otherwise than before");
                    check(SkiMoneyRules.LiftChargeBillingOf(false, noPower, areaOpen, true) == SkiMoneyRules.LiftBilling.Unfinished, W, "an unfinished lift pays a tenth");
                }
            foreach (LiftTypeDef def in SkiCatalog.Lifts)
            {
                float Rate(SkiMoneyRules.LiftBilling b) => SkiMoneyRules.LiftRate(b, 1500f, def.FixedPerMonth, def.PerKmPerMonth, LiftClosedRule.NoOpenRunShare(def));
                float full = Rate(SkiMoneyRules.LiftBilling.Full);
                check(Rate(Closed) == Rate(SkiMoneyRules.LiftBilling.NoOpenRun) && Math.Abs(Rate(Closed) - 0.1f * full) < 0.01f && Rate(Closed) < Rate(SkiMoneyRules.LiftBilling.NoPower), W,
                      def.Id + ": closed by the player bills " + Rate(Closed) + " of " + full + ", not the tenth of a lift without an open trail");
                // a month closed for its last quarter: three quarters in full and one at a tenth, whatever the state at the month's end
                double month = 0;
                for (int pass = 0; pass < 256; pass++)
                    month += SkiMoneyRules.AccruedShare(Rate(SkiMoneyRules.LiftChargeBillingOf(true, false, true, pass >= 192)), 1024, 12);
                check(Math.Abs(month - (0.75 + 0.25 * 0.1) * full) < 0.001 * full, W, def.Id + ": a month closed for a quarter of it costs " + month + " of " + full);
            }
        }

        private static void Storm(Func<bool, string, string, bool> check)
        {
            const string W = "season/TS125-STORM";
            check(!HazardRules.LineWaitsOut(true, true), W, "a storm-held lift's line still waits it out (r120 check: 10 at B2)");
            check(HazardRules.LineWaitsOut(true, false), W, "a timed top wait no longer keeps its line");
            check(!HazardRules.LineWaitsOut(false, false) && !HazardRules.LineWaitsOut(false, true), W, "the line of a real close waits");
            // the ski day still counts a storm-held lift (a timed wait): its capacity does not drop out of the day for a short stop
            bool waits = HazardRules.WaitsForOpening(false, false, false, false, false, false, true);
            check(waits && HazardRules.CountsForDay(true, waits), W, "the ski day no longer counts a storm-held lift");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "season/TS125-SRC";
            string day = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Day.cs"));
            string riders = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.cs"));
            string charge = File.ReadAllText(Path.Combine(Dir, "SkiLiftChargeSystem.cs"));
            string off = File.ReadAllText(Path.Combine(Dir, "OffSeasonStaffSystem.cs"));
            check(day.Contains("m_Charge.IsNoPowerHeld(baseStation, top)") && day.Contains("HazardRules.LineWaitsOut("), W,
                  "ClosedForRiders does not see no power, or WaitsAt still waits out a storm");
            check(day.Contains("SkiLiftSpreadRules.FeedsEntry(d, dn, IsTramBase(b))") && day.Contains("EntryWait"), W,
                  "the entry set does not reach a tram");
            check(riders.Contains("TramLinePose(station, out Transform tram)") && riders.Contains("RePoseTramLine(a)"), W,
                  "the tram line anchor is not posed behind the hall, or a saved one is not moved there");
            check(charge.Contains("SkiMoneyRules.LiftChargeBillingOf(complete, noPowerHeld, areaOpen, playerHeld)") &&
                  charge.Contains("LiftClosedRule.ClosedForLift(areaClosed, def, tramIntake)") && !charge.Contains("LiftUpkeepBillingOf(complete, areaOpen)"), W,
                  "the lift charge does not bill a lift that cannot run at the held share");
            check(off.Contains("CloseActionOf(enabled, linked, known, off, due, isInactive, isOurs, tram)"), W,
                  "the off-season closes the tram's lodge");
        }
    }
}
