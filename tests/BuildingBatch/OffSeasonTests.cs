// OffSeasonRules: half staffing while a building's lifts have no open run. Test groups:
// - OS1-OS3: the Step state machine (first observation, 12-hour hold to off, 1-hour hold back on, wrap-safe frame clock)
// - OS4: HalfJobs / Target and the catalog rows
// - OS5: IsSeasonal; OS6: a 12-day calendar replay; OS7: sign jobs
// - OS8: no write before the first observation after a load, and no lodge write on the poll that takes it.
// - OS9: closing lodges off-season (CloseActionOf, the resort's marker).
// - OS10: an area that has opened stays in season to the season's end; OS11: the first look at an older save. Real dates: TrailBatch.

using System;
using SkiResortMod.Systems;

namespace BuildingBatch
{
    internal static class OffSeasonTests
    {
        private const uint Day = 262144u;

        public static void Run(Func<bool, string, string, bool> check)
        {
            var s = default(OffSeasonState);
            check(OffSeasonRules.Step(ref s, true, 1000u) && s.Known && !s.Pending, "OS1", "closed at the first observation -> off at once");
            s = default;
            check(!OffSeasonRules.Step(ref s, false, 1000u) && s.Known, "OS1b", "open at the first observation -> in season");

            s = default;
            OffSeasonRules.Step(ref s, false, 0u);
            bool offEarly = OffSeasonRules.Step(ref s, true, 100u) || OffSeasonRules.Step(ref s, true, 100u + OffSeasonRules.HoldToOffFrames - 1u);
            check(!offEarly && s.Pending, "OS2", "closed for HoldToOffFrames - 1 frames: still in season (pending)");
            check(OffSeasonRules.Step(ref s, true, 100u + OffSeasonRules.HoldToOffFrames) && !s.Pending, "OS2b",
                  "closed for exactly HoldToOffFrames (131,072 = 12 game hours): off-season");
            s = default;
            OffSeasonRules.Step(ref s, false, 0u);
            OffSeasonRules.Step(ref s, true, 10u);
            OffSeasonRules.Step(ref s, false, 50000u);                       // a run reopens: the clock resets
            bool afterFlicker = OffSeasonRules.Step(ref s, true, 60000u) || OffSeasonRules.Step(ref s, true, 10u + OffSeasonRules.HoldToOffFrames);
            check(!afterFlicker, "OS2c", "a thaw interrupted by an open run restarts the 12-hour clock");
            check(OffSeasonRules.HoldToOffFrames == Day / 2u && OffSeasonRules.HoldToOnFrames == 10923u, "OS2d",
                  "holds: 12 game hours to off, one game hour (LiftClosedRule.HoldFrames) back on");

            s = default;
            OffSeasonRules.Step(ref s, true, uint.MaxValue - 100u);          // off at load, near the wrap
            bool onEarly = !OffSeasonRules.Step(ref s, false, uint.MaxValue - 50u) ||
                           !OffSeasonRules.Step(ref s, false, unchecked(uint.MaxValue - 50u + OffSeasonRules.HoldToOnFrames - 1u));
            check(!onEarly, "OS3", "open for less than one game hour: still off-season (across the uint wrap)");
            check(!OffSeasonRules.Step(ref s, false, unchecked(uint.MaxValue - 50u + OffSeasonRules.HoldToOnFrames)), "OS3b",
                  "open for one game hour: in season (wrap-safe)");

            check(OffSeasonRules.HalfJobs(4) == 2 && OffSeasonRules.HalfJobs(12) == 6 && OffSeasonRules.HalfJobs(18) == 9 &&
                  OffSeasonRules.HalfJobs(8) == 4 && OffSeasonRules.HalfJobs(1) == 1 && OffSeasonRules.HalfJobs(5) == 3 &&
                  OffSeasonRules.HalfJobs(0) == 0 && OffSeasonRules.HalfJobs(-3) == 0, "OS4",
                  "HalfJobs rounds up: 4->2, 12->6, 18->9, 8->4, 1->1, 5->3, 0->0, -3->0");
            check(OffSeasonRules.Target(18, true, true) == 9 && OffSeasonRules.Target(18, true, false) == 18 &&
                  OffSeasonRules.Target(18, false, true) == 18 && OffSeasonRules.Target(-1, false, true) == 0, "OS4b",
                  "Target: half only off-season with the setting on; else full");
            LodgeDef aFrame = SkiCatalog.LodgeByPrefab(SkiCatalog.Names.LodgeAFrame), mid = SkiCatalog.LodgeByPrefab(SkiCatalog.Names.LodgeMid),
                     grand = SkiCatalog.LodgeByPrefab(SkiCatalog.Names.LodgeGrand), hut = SkiCatalog.LodgeByPrefab(SkiCatalog.Names.LodgeHut),
                     summit = SkiCatalog.LodgeByPrefab(SkiCatalog.Names.LodgeSummit);
            SchoolDef school = SkiCatalog.SchoolByPrefab(SkiCatalog.Names.School);
            check(OffSeasonRules.HalfJobs(aFrame.Jobs) == 2 && OffSeasonRules.HalfJobs(mid.Jobs) == 4 && OffSeasonRules.HalfJobs(grand.Jobs) == 8 &&
                  OffSeasonRules.HalfJobs(school.Jobs) == 3 && OffSeasonRules.HalfJobs(hut.SignJobs) == 1 && OffSeasonRules.HalfJobs(summit.SignJobs) == 3,
                  "OS4c", "off-season workplaces: A-frame 1, chalet 3, grand 5, school 2, hut (sign) 1, summit (sign) 2");

            check(OffSeasonRules.IsSeasonal(true, false) && OffSeasonRules.IsSeasonal(false, true) && !OffSeasonRules.IsSeasonal(false, false),
                  "OS5", "lodges and the school are seasonal; patrol (neither) is not");
            check(aFrame.Jobs == 4 && school.Jobs == 6 && school.PrefabJobs == 4 && school.Upkeep == 3000 && aFrame.Upkeep == 1500, "OS5b",
                  $"catalog: A-frame jobs {aFrame.Jobs} (4) upkeep {aFrame.Upkeep} (1,500), school jobs {school.Jobs} (6; the file {school.PrefabJobs}) upkeep {school.Upkeep} (3,000)");
            check(OffSeasonRules.DefaultEnabled, "OS5c", "the setting defaults to on");

            // OS6: one game day per month, polled every 256 frames: days 0-5 closed, 6-11 open, 12 closed again
            s = default;
            bool offAtLoad = false;
            long firstOn = -1, secondOff = -1;
            for (uint f = 0; f < 13u * Day; f += 256u)
            {
                bool closed = f < 6u * Day || f >= 12u * Day;
                bool off = OffSeasonRules.Step(ref s, closed, f);
                if (f == 0u)
                    offAtLoad = off;
                if (!off && firstOn < 0)
                    firstOn = f;
                if (off && f >= 12u * Day && secondOff < 0)
                    secondOff = f;
            }
            check(offAtLoad, "OS6", "loaded in May (no open run): off-season at the first poll");
            check(firstOn >= 6L * Day + OffSeasonRules.HoldToOnFrames && firstOn < 6L * Day + OffSeasonRules.HoldToOnFrames + 256, "OS6b",
                  $"November's first open run: full staff one game hour later (frame {firstOn})");
            check(secondOff >= 12L * Day + OffSeasonRules.HoldToOffFrames && secondOff < 12L * Day + OffSeasonRules.HoldToOffFrames + 256, "OS6c",
                  $"the next May: half staff 12 game hours after the last run closed (frame {secondOff})");

            // OS10: opened this season: no open run for days, in season all the while; the calendar's end turns it off at once (closed > 12 h)
            s = default;
            check(!OffSeasonRules.Step(ref s, true, 500u, true) && s.Known, "OS10", "a save made with everything closed after the opening: in season at load");
            bool held = true;
            for (uint f = 500u; f < 3u * Day; f += 256u)
                held &= !OffSeasonRules.Step(ref s, true, f, true);
            check(held && s.Pending, "OS10b", "three game days (a quarter) with no open run: still in season");
            check(OffSeasonRules.Step(ref s, true, 3u * Day + 256u, false), "OS10c", "the calendar season ends: off-season at once");
            check(OffSeasonRules.Step(ref s, true, 3u * Day + 512u, true), "OS10d", "the hold never brings an off-season area back without an open run");
            check(OffSeasonRules.StaysInSeason(true, 7, 7) && !OffSeasonRules.StaysInSeason(false, 7, 7) && !OffSeasonRules.StaysInSeason(true, 6, 7) &&
                  !OffSeasonRules.StaysInSeason(true, OffSeasonRules.NeverOpened, 7), "OS10e", "only the season it opened in, only while that season runs");
            var on = new OffSeasonState { Known = true };
            var offNow = new OffSeasonState { Known = true, Off = true };
            check(OffSeasonRules.MarksOpened(on, false, true) && !OffSeasonRules.MarksOpened(on, true, true) && !OffSeasonRules.MarksOpened(on, false, false) &&
                  !OffSeasonRules.MarksOpened(offNow, false, true) && !OffSeasonRules.MarksOpened(default, false, true), "OS10f",
                  "opened: in season with an open run in the open season (a trail open for less than an hour does not count)");

            // OS11: a save that holds no SkiSeasonOpened
            check(OffSeasonRules.OpenedBySavedBuildings(true, true, 0, 3), "OS11", "the November checkpoint: lodges on, none closed by the resort -> it was in season");
            check(!OffSeasonRules.OpenedBySavedBuildings(true, true, 2, 1), "OS11b", "lodges closed by the resort (one kept for the tram) -> it was off-season");
            check(!OffSeasonRules.OpenedBySavedBuildings(true, false, 0, 3) && !OffSeasonRules.OpenedBySavedBuildings(true, true, 0, 0), "OS11c",
                  "closing turned off, or every lodge off by the player: no evidence -> the 12-hour rule's first look");
            check(!OffSeasonRules.OpenedBySavedBuildings(false, true, 0, 3), "OS11d", "a resort built this session has not opened");

            // OS7: sign jobs of the roadless buildings
            check(MountainJobsRules.SignJobsFor(summit.SignJobs, false, true, false) == 6 && MountainJobsRules.SignJobsFor(summit.SignJobs, false, true, true) == 3 &&
                  MountainJobsRules.SignJobsFor(hut.SignJobs, false, true, true) == 1, "OS7",
                  "summit 6 in season, 3 off-season; hut 1 off-season");
            check(MountainJobsRules.SignJobsFor(2, false, false, true) == 2, "OS7b", "a patrol row keeps its 2 off-season");
            check(MountainJobsRules.SignJobsFor(summit.SignJobs, true, true, false) == 0 && MountainJobsRules.SignJobsFor(2, true, false, false) == 0 &&
                  MountainJobsRules.SignJobsFor(0, false, true, true) == 0 && MountainJobsRules.SignJobsFor(-4, false, true, false) == 0, "OS7c",
                  "an Inactive building puts 0 on the sign (vanilla bills an Inactive building no wages, CityServiceUpkeepSystem.cs:630-633); 0 / negative = 0");
            var sums = new System.Collections.Generic.Dictionary<EntityRef, int>();
            var sign = new EntityRef(10, 1);
            MountainJobsRules.SumBySign(new[] { sign, sign, sign },
                new[] { MountainJobsRules.SignJobsFor(8, false, true, true), MountainJobsRules.SignJobsFor(4, true, true, true), MountainJobsRules.SignJobsFor(2, false, false, true) },
                new[] { true, true, true }, sums);
            check(sums.TryGetValue(sign, out int sum) && sum == 6, "OS7d",
                  $"off-season sign: summit 4 + an Inactive hut 0 + patrol hut 2 = {sum} (6)");

            // OS8: no write before the load's first observation of the area (field pass 2026-11-02: a carrier went 18 -> 32 -> 26 -> 18 at a load)
            check(OffSeasonRules.AwaitsFirstObservation(true, true, false), "OS8", "linked, area in the snapshot, not observed yet: wait");
            check(!OffSeasonRules.AwaitsFirstObservation(true, true, true) && !OffSeasonRules.AwaitsFirstObservation(false, true, false) &&
                  !OffSeasonRules.AwaitsFirstObservation(true, false, false), "OS8b",
                  "observed, not linked, or an area the snapshot does not hold: write (in season as before)");
            check(OffSeasonRules.HoldsLodgeWrite(false, true) && OffSeasonRules.HoldsLodgeWrite(true, false) && !OffSeasonRules.HoldsLodgeWrite(false, false), "OS8c",
                  "a lodge write also waits on the poll that takes the first observation: the carried sums predate it (field pass: 18 -> 26 -> 18)");

            // OS9: closing lodges off-season (vanilla Inactive, marked as the resort's)
            const OffSeasonRules.CloseAction None = OffSeasonRules.CloseAction.None, Close = OffSeasonRules.CloseAction.Close,
                Open = OffSeasonRules.CloseAction.Open;
            check(OffSeasonRules.DefaultCloseLodges && OffSeasonRules.CloseMarker != 0f, "OS9",
                  "closing is on by default; the marker is not the 0 the info panel writes");
            check(OffSeasonRules.ClosedByResort(true, OffSeasonRules.CloseMarker) && !OffSeasonRules.ClosedByResort(true, 0f) &&
                  !OffSeasonRules.ClosedByResort(false, OffSeasonRules.CloseMarker), "OS9b",
                  "only an active Inactive entry with the marker is the resort's; the player's (0) and an inactive entry are not");
            // OS9h: a close decided on rows one poll old, the player switched the lodge off in that window: the fresh state asks for
            // nothing, so the resort's marker is never written (and the lodge is never opened in season)
            OffSeasonRules.CloseAction rowClose = OffSeasonRules.CloseActionOf(true, true, true, true, true, false, false);
            OffSeasonRules.CloseAction freshClose = OffSeasonRules.CloseActionOf(true, true, true, true, true, true, false);
            check(rowClose == Close && !OffSeasonRules.SameActionNow(rowClose, freshClose), "OS9h",
                  "the player's own close in the poll window is not stamped as the resort's");
            OffSeasonRules.CloseAction rowOpen = OffSeasonRules.CloseActionOf(true, true, true, false, false, true, true);
            OffSeasonRules.CloseAction freshOpen = OffSeasonRules.CloseActionOf(true, true, true, false, false, true, false);
            check(rowOpen == Open && !OffSeasonRules.SameActionNow(rowOpen, freshOpen), "OS9i",
                  "the player's own close replaced the resort's in the window: the in-season open leaves it closed");
            check(OffSeasonRules.SameActionNow(Close, Close) && OffSeasonRules.SameActionNow(Open, Open) &&
                  !OffSeasonRules.SameActionNow(None, None), "OS9j", "an unchanged state acts as decided; nothing to do stays nothing");
            string staffSrc = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "OffSeasonStaffSystem.cs"));
            check(staffSrc.Contains("OffSeasonRules.SameActionNow(action,") && staffSrc.Contains("InactiveNow(b), oursNow = ClosedByResortNow(b)"),
                  "OS9k", "SyncClosing re-reads the flags right before a close or an open");
            // OS9m: a lodge's close waits for the tram lodges; the school's does not, and an open never waits
            check(OffSeasonRules.HoldsCloseForTram(Close, true, false, 0) && !OffSeasonRules.HoldsCloseForTram(Close, true, true, 0) &&
                  !OffSeasonRules.HoldsCloseForTram(Close, false, false, 0) && !OffSeasonRules.HoldsCloseForTram(Open, true, false, 0) &&
                  !OffSeasonRules.HoldsCloseForTram(None, true, false, 0), "OS9m",
                  "a lodge close waits until the tram lodges are known; the school and an open do not wait");
            check(staffSrc.Contains("OffSeasonRules.HoldsCloseForTram(action, name != \"school\", tramKnown, m_TramHoldPolls)") &&
                  staffSrc.Contains("m_CloseDue.Add(held)") && staffSrc.Contains("m_TramHoldPolls++"), "OS9n",
                  "SyncClosing holds the close, keeps it due for the next poll and counts the held polls");
            // OS9o: the hold always ends (a census that never builds, links that never come)
            int lastHeld = OffSeasonRules.TramHoldMaxPolls - 1;
            check(OffSeasonRules.HoldsCloseForTram(Close, true, false, lastHeld) &&
                  !OffSeasonRules.HoldsCloseForTram(Close, true, false, OffSeasonRules.TramHoldMaxPolls) &&
                  OffSeasonRules.TramHoldMaxPolls > 0 && OffSeasonRules.TramHoldMaxPolls <= 64, "OS9o",
                  "a held lodge close goes ahead after TramHoldMaxPolls polls");
            check(OffSeasonRules.CloseActionOf(true, true, true, true, true, false, false) == Close, "OS9c",
                  "on, linked, off-season edge, active building: close");
            check(OffSeasonRules.CloseActionOf(true, true, true, true, false, false, false) == None, "OS9d",
                  "off-season without the edge (the player opened it, or it was built off-season): leave it open");
            check(OffSeasonRules.CloseActionOf(true, true, true, true, true, true, false) == None &&
                  OffSeasonRules.CloseActionOf(true, true, true, false, false, true, false) == None &&
                  OffSeasonRules.CloseActionOf(false, true, true, false, false, true, false) == None &&
                  OffSeasonRules.CloseActionOf(true, false, false, false, false, true, false) == None, "OS9e",
                  "a building the player deactivated is never opened: off-season, in season, closing off, not linked");
            check(OffSeasonRules.CloseActionOf(true, true, true, false, false, true, true) == Open &&
                  OffSeasonRules.CloseActionOf(false, true, true, true, false, true, true) == Open &&
                  OffSeasonRules.CloseActionOf(true, false, false, false, false, true, true) == Open, "OS9f",
                  "the resort's closed building opens in season, with closing turned off, or unlinked");
            check(OffSeasonRules.CloseActionOf(true, true, true, true, true, true, true) == None &&
                  OffSeasonRules.CloseActionOf(true, true, false, false, false, true, true) == None, "OS9g",
                  "the resort's closed building stays closed off-season, and while its area is not observed yet after a load");
            check(OffSeasonRules.CloseActionOf(false, true, true, true, true, false, false) == None &&
                  OffSeasonRules.CloseActionOf(true, false, false, false, true, false, false) == None &&
                  OffSeasonRules.CloseActionOf(true, true, false, false, true, false, false) == None, "OS9h",
                  "no close with closing off, unlinked, or an area not observed yet");
            // A season replay: off edge closes, the off months hold, the first open run opens, a player-opened lodge stays open.
            bool closedByUs = false, inactive = false;
            OffSeasonRules.CloseAction a1 = OffSeasonRules.CloseActionOf(true, true, true, true, true, inactive, closedByUs);
            closedByUs = inactive = a1 == Close;
            OffSeasonRules.CloseAction a2 = OffSeasonRules.CloseActionOf(true, true, true, true, false, inactive, closedByUs);
            OffSeasonRules.CloseAction a3 = OffSeasonRules.CloseActionOf(true, true, true, false, false, inactive, closedByUs);
            check(a1 == Close && a2 == None && a3 == Open, "OS9i", $"replay: May edge {a1}, June {a2}, November in season {a3}");

            // OS125: the summer lodge. A lodge within SkiLiftSpreadRules.TramReachM of a tram base is the tram's sightseers' lodge: never
            // closed off-season, and one the resort closed before opens again (else the tram's line runs dry on June 1)
            check(OffSeasonRules.CloseActionOf(true, true, true, true, true, false, false, true) == None, "OS125a",
                  "the tram's lodge on the off-season edge: stays open");
            check(OffSeasonRules.CloseActionOf(true, true, true, true, false, true, true, true) == Open &&
                  OffSeasonRules.CloseActionOf(true, true, true, true, true, true, true, true) == Open, "OS125b",
                  "the tram's lodge the resort closed (an older save, or a tram built in summer): opens again off-season");
            check(OffSeasonRules.CloseActionOf(true, true, true, true, false, true, false, true) == None, "OS125c",
                  "the tram's lodge the player switched off: never opened");
            for (int m = 0; m < 128; m++)
            {
                bool en = (m & 1) != 0, li = (m & 2) != 0, kn = (m & 4) != 0, of = (m & 8) != 0, du = (m & 16) != 0, ina = (m & 32) != 0, ours = (m & 64) != 0;
                if (!check(OffSeasonRules.CloseActionOf(en, li, kn, of, du, ina, ours, false) == OffSeasonRules.CloseActionOf(en, li, kn, of, du, ina, ours),
                           "OS125d", "a lodge with no tram in reach: the old rule, case " + m))
                    break;
            }
        }
    }
}
