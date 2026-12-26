// OffSeasonRules: half staffing while a building's lifts have no open run. Test groups:
// - OS1-OS3: the Step state machine (first observation, 12-hour hold to off, 1-hour hold back on, wrap-safe frame clock)
// - OS4: HalfJobs / Target and the catalog rows
// - OS5: IsSeasonal; OS6: a 12-day calendar replay; OS7: sign jobs
// - OS8: no write before the first observation after a load, and no lodge write on the poll that takes it.
// - OS9: closing lodges off-season (CloseActionOf, the resort's marker).
// - OS12: waiting for snow in season; OS13: depot, sheds, pump houses, patrols (ServiceActionOf, RestDue; more: ResortBatch PatrolSeasonTests).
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
                  "OS5", "lodges and the school go to half staff; patrol (neither) does not");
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
            check(MountainJobsRules.SignJobsFor(2, false, false, true) == 2, "OS7b", "an open patrol keeps its 2 off-season");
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
            // OS9p: the job's bits give the same answer as reading the state again and asking the rule, for every case
            bool B(int bits, int i) => (bits >> i & 1) != 0;
            int differs = 0, sent = 0;
            for (int c = 0; c < 1 << 9; c++)
            {
                OffSeasonRules.CloseAction Lodge(bool inactive, bool ours) => OffSeasonRules.CloseActionOf(B(c, 0), B(c, 1), B(c, 2), B(c, 3), B(c, 4), inactive, ours, B(c, 5));
                OffSeasonRules.CloseAction Service(bool inactive, bool ours) =>
                    OffSeasonRules.ServiceActionOf(B(c, 0), B(c, 1), B(c, 2), B(c, 3), B(c, 6), B(c, 7), B(c, 4), inactive, ours, B(c, 5));
                Func<bool, bool, OffSeasonRules.CloseAction> actionOf = B(c, 8) ? Lodge : (Func<bool, bool, OffSeasonRules.CloseAction>)Service;
                for (int row = 0; row < 4; row++)
                {
                    OffSeasonRules.CloseAction action = actionOf(B(row, 0), B(row, 1));
                    byte states = OffSeasonRules.StatesFor(action, actionOf);
                    for (int now = 0; now < 4; now++)
                    {
                        bool want = OffSeasonRules.SameActionNow(action, actionOf(B(now, 0), B(now, 1)));
                        bool got = (states & OffSeasonRules.StateBit(B(now, 0), B(now, 1))) != 0;
                        differs += got == want ? 0 : 1;
                        sent += got ? 1 : 0;
                    }
                }
            }
            check(differs == 0 && sent > 0, "OS9p", $"the job's answer differs from the rule in {differs} cases ({sent} sent)");
            string jobSrc = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "StaffBurst.cs"));
            check(staffSrc.Contains("Allowed = OffSeasonRules.StatesFor(action, ActionOf)") && jobSrc.Contains("(ask.Allowed & OffSeasonRules.StateBit(inactive, ours != 0)) != 0"),
                  "OS9q", "the close job does not test the building's own state");
            // OS9r: the areas step on the poll's rows, before the closes that they make due
            int apply = staffSrc.IndexOf("private void Apply()", StringComparison.Ordinal), steps = staffSrc.IndexOf("StepAreas(m_Simulation.frameIndex, enabled);", StringComparison.Ordinal),
                closes = staffSrc.IndexOf("SyncClosing(m_PollCloseEnabled);", StringComparison.Ordinal);
            check(apply > 0 && steps > apply && closes > steps, "OS9r", "the areas do not step between the rows and the closes");
            // OS9m: a lodge's close waits for the tram lodges; the school's does not, and an open never waits
            check(OffSeasonRules.HoldsCloseForTram(Close, true, false, 0) && !OffSeasonRules.HoldsCloseForTram(Close, true, true, 0) &&
                  !OffSeasonRules.HoldsCloseForTram(Close, false, false, 0) && !OffSeasonRules.HoldsCloseForTram(Open, true, false, 0) &&
                  !OffSeasonRules.HoldsCloseForTram(None, true, false, 0), "OS9m",
                  "a lodge close waits until the tram lodges are known; the school and an open do not wait");
            check(staffSrc.Contains("OffSeasonRules.HoldsCloseForTram(action, mayServeTram, tramKnown, m_TramHoldPolls)") &&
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
            Waiting(check);
            Services(check);
        }

        /// <summary>OS12: an area in season with no open run. Half staff after 12 game hours, full one game hour after a run opens, no
        /// flapping in a short thaw, and the saved staff tells a load whether it waited already. The season state does not move.</summary>
        private static void Waiting(Func<bool, string, string, bool> check)
        {
            check(OffSeasonRules.ReadsHalf(2, 4) && !OffSeasonRules.ReadsHalf(4, 4) && !OffSeasonRules.ReadsHalf(0, 4) && !OffSeasonRules.ReadsHalf(9, 4), "OS12",
                  "half staff reads from the workplaces; none (jobs on the carrier) and more (a carrier) tell nothing");
            OffSeasonState w = OffSeasonRules.WaitingAtLoad(true, false, 0u);
            check(!w.Off && !OffSeasonRules.Step(ref w, true, OffSeasonRules.HoldToOffFrames - 1u) && OffSeasonRules.Step(ref w, true, OffSeasonRules.HoldToOffFrames),
                  "OS12b", "loaded in a thaw with all staff: the 12 hours start at the load");
            check(OffSeasonRules.WaitingAtLoad(true, true, 5u).Off && !OffSeasonRules.WaitingAtLoad(false, true, 5u).Off, "OS12c",
                  "loaded at half staff: still waiting; with an open run: not");

            // three winter days after the opening: a run closes for 6 of every 12 hours on the first, then for good, then opens again
            var season = new OffSeasonState { Known = true };
            w = OffSeasonRules.WaitingAtLoad(false, false, 0u);
            int changes = 0;
            bool was = false, seasonHeld = true;
            long halfFrom = -1, fullFrom = -1;
            for (uint f = 256u; f < 3u * Day; f += 256u)
            {
                bool noRun = f < Day ? f % (Day / 2u) < Day / 4u : f < 2u * Day;
                seasonHeld &= !OffSeasonRules.Step(ref season, noRun, f, true);
                bool half = OffSeasonRules.Step(ref w, noRun, f);
                if (half != was)
                {
                    changes++;
                    if (half)
                        halfFrom = f;
                    else
                        fullFrom = f;
                }
                was = half;
            }
            check(seasonHeld, "OS12d", "the lodges stay open: the area is in season all the while");
            check(changes == 2 && halfFrom >= Day + Day / 2u && halfFrom <= Day + Day / 2u + 512u && fullFrom >= 2L * Day + OffSeasonRules.HoldToOnFrames &&
                  fullFrom <= 2L * Day + OffSeasonRules.HoldToOnFrames + 512u, "OS12e", $"half staff once from frame {halfFrom}, all staff once from {fullFrom} ({changes} changes)");
        }

        /// <summary>OS13: the buildings that serve only skiing. A year of an area: closed at the end of the season, the pump house back when
        /// its guns want water, the shed and the patrol back when there is snow, the depot back in season; the player's own switch wins every time.</summary>
        private static void Services(Func<bool, string, string, bool> check)
        {
            const OffSeasonRules.CloseKind Depot = OffSeasonRules.CloseKind.Depot, Shed = OffSeasonRules.CloseKind.GroomingShed, Pump = OffSeasonRules.CloseKind.PumpHouse,
                Patrol = OffSeasonRules.CloseKind.Patrol;
            const OffSeasonRules.CloseAction None = OffSeasonRules.CloseAction.None, Close = OffSeasonRules.CloseAction.Close, Open = OffSeasonRules.CloseAction.Open;
            check(OffSeasonRules.WorkSeason(Pump, true, false) && !OffSeasonRules.WorkSeason(Pump, false, true) && OffSeasonRules.WorkSeason(Shed, true, false) &&
                  OffSeasonRules.WorkSeason(Shed, false, true) && !OffSeasonRules.WorkSeason(Shed, false, false) && OffSeasonRules.WorkSeason(Patrol, true, false) &&
                  OffSeasonRules.WorkSeason(Patrol, false, true) && !OffSeasonRules.WorkSeason(Patrol, false, false) && !OffSeasonRules.WorkSeason(Depot, true, true) &&
                  !OffSeasonRules.WorkSeason(OffSeasonRules.CloseKind.Lodge, true, true), "OS13", "the months with work: guns for a pump house, guns or the open season for a shed and a patrol");

            // Months from June on: the guns' season October to March, the open season November to May, the first trail open in December.
            // The area is off-season from June to November.
            foreach (OffSeasonRules.CloseKind kind in new[] { Depot, Shed, Pump, Patrol })
            {
                foreach (bool tram in new[] { false, true })
                {
                    bool inactive = false, ours = false;
                    var rest = new OffSeasonRules.RestState();
                    string log = "";
                    OffSeasonRules.RestDue(ref rest, false, false);   // May: in season
                    for (int k = 0; k < 12; k++)
                    {
                        int month = (5 + k) % 12;   // 0 = January
                        bool off = k < 6, guns = month >= 9 || month < 3, open = month >= 10 || month < 5;
                        bool season = OffSeasonRules.WorkSeason(kind, guns, open);
                        bool work = kind == Pump ? month >= 10 || month < 2 : month >= 10 || month < 4;   // the first cold nights and the first snow in November
                        bool due = OffSeasonRules.RestDue(ref rest, off && !season, false);
                        OffSeasonRules.CloseAction a = OffSeasonRules.ServiceActionOf(true, true, true, off, season, work && season, due, inactive, ours, tram && kind == Depot);
                        if (a == None)
                            continue;
                        inactive = ours = a == Close;
                        log += (a == Close ? "close " : "open ") + (month + 1) + ";";
                    }
                    string want = kind == Depot ? tram ? "" : "close 6;open 12;" : "close 6;open 11;";
                    check(log == want, "OS13b", $"{kind}, tram {tram}: {log} (want {want})");
                }
            }

            // the player's own switch: nothing opens what he closed, nothing closes again what he opened
            for (int m = 0; m < 64; m++)
            {
                bool off = (m & 1) != 0, season = (m & 2) != 0, work = (m & 4) != 0, due = (m & 8) != 0, tram = (m & 16) != 0, on = (m & 32) != 0;
                if (!check(OffSeasonRules.ServiceActionOf(on, true, true, off, season, work, due, true, false, tram) == None, "OS13c", "a building the player switched off was opened or marked, case " + m) ||
                    !check(OffSeasonRules.ServiceActionOf(on, true, true, off, season, work, false, false, false, tram) == None, "OS13d", "a building the player switched on was closed with no close due, case " + m) ||
                    !check(!season || OffSeasonRules.ServiceActionOf(on, true, true, off, true, work, due, false, false, tram) == None, "OS13e", "a building closed in its work season, case " + m))
                    break;
            }
            var saved = new OffSeasonRules.RestState();
            check(!OffSeasonRules.RestDue(ref saved, true, true) && !OffSeasonRules.RestDue(ref saved, true, true) && !OffSeasonRules.RestDue(ref saved, false, false) &&
                  OffSeasonRules.RestDue(ref saved, true, false), "OS13f", "a save with a building closed by the resort: the open ones were the player's, until the next rest begins");
            saved = default;
            check(OffSeasonRules.RestDue(ref saved, true, false) && !OffSeasonRules.RestDue(ref saved, true, false), "OS13g", "a save from before the rule, loaded in summer: closed once");
            check(OffSeasonRules.ServiceActionOf(false, true, true, true, false, false, false, true, true, false) == Open &&
                  OffSeasonRules.ServiceActionOf(true, false, false, false, false, false, false, true, true, false) == Open &&
                  OffSeasonRules.ServiceActionOf(true, true, false, false, true, true, false, true, true, false) == None, "OS13h",
                  "the resort's closed building opens with the setting off or without a ski area, and waits for its area after a load");
            check(OffSeasonRules.ServiceActionOf(true, true, true, true, false, false, true, false, false, true) == None &&
                  OffSeasonRules.ServiceActionOf(true, true, true, true, false, false, false, true, true, true) == Open, "OS13i",
                  "the coach of a summer tram's area stays on, and comes back when a tram is built in summer");
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "OffSeasonStaffSystem.cs"));
            check(src.Contains("OffSeasonRules.ServiceActionOf(enabled, linked, known, off, workSeason, work, due, isInactive, isOurs, tram)") &&
                  src.Contains("ActionOf(inactiveNow, oursNow)"), "OS13j", "SyncClosing asks ServiceActionOf, and again right before the write");
            SameFrame(check);
        }

        /// <summary>OS14: the policy events of one frame, applied in order as vanilla's ModifiedSystem does (the last one stays), after
        /// PlayerSwitchSystem. Up to four events: the resort's close and the player's switch of building 1 or 2.</summary>
        private static void SameFrame(Func<bool, string, string, bool> check)
        {
            int cases = 0, lost = 0;
            for (int count = 1; count <= 4; count++)
                for (int code = 0; code < 1 << (2 * count); code++)
                {
                    var events = new (int building, bool active, float adjustment)[count];
                    for (int i = 0; i < count; i++)
                        events[i] = (((code >> (2 * i)) & 1) + 1, true, ((code >> (2 * i)) & 2) != 0 ? OffSeasonRules.CloseMarker : 0f);
                    var sent = ((int building, bool active, float adjustment)[])events.Clone();
                    bool ByResort(int i) => OffSeasonRules.ClosedByResort(sent[i].active, sent[i].adjustment);
                    for (int i = 0; i < count; i++)
                    {
                        int player = ByResort(i) ? OffSeasonRules.PlayerSwitchOver(i, count, k => sent[k].building == sent[i].building, ByResort) : -1;
                        if (player >= 0)
                            events[i] = sent[player];
                    }
                    for (int building = 1; building <= 2; building++)
                    {
                        bool switched = false, any = false, marked = false, before = false;
                        for (int i = 0; i < count; i++)
                        {
                            if (sent[i].building != building)
                                continue;
                            any = true;
                            switched |= !ByResort(i);
                            before = ByResort(i);
                            marked = OffSeasonRules.ClosedByResort(events[i].active, events[i].adjustment);
                        }
                        cases++;
                        lost += switched && before ? 1 : 0;
                        if (!check(!any || marked == !switched, "OS14", $"{count} events, case {code}, building {building}: {(marked ? "closed by the resort" : "the player's")}"))
                            return;
                    }
                }
            check(cases > 0 && lost > 0, "OS14", "no case in which the resort's event is the last one");
            string mod = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Mod.cs"));
            string system = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "PlayerSwitchSystem.cs"));
            check(mod.Contains("UpdateBefore<PlayerSwitchSystem, Game.Policies.ModifiedSystem>(SystemUpdatePhase.Modification4)") &&
                  system.Contains("close.m_Policy != inactive || !ByResort(i)") && system.Contains("OffSeasonRules.PlayerSwitchOver("), "OS14",
                  "PlayerSwitchSystem does not run right before ModifiedSystem, or reads another policy");
        }
    }
}
