// r69 (travel-scope R-b, lever L4): sightseeing tourists ski (SkiOutingRules, SkiOutingDay; the system side SkiRiderSystem.Outings.cs).
// - OT-1 HeadsTo and the load's adoption (save / reload: an outing rider comes back from its meeting; a claimed ski day wins)
// - OT-2 StayFrames: inside the stay band, one draw per citizen and day (a reload the same day draws the same stay)
// - OT-3 Deadline: the stay, never past the closing; out of hours = now; wrapping frames
// - OT-4 the release never ends an outing's Leisure (the outing ends the vanilla way); no lunch for outings
// - OT-5 SoloSkip: the reasons in order
// - OT-6 the outing ends: the release watch (Finished) and its overdue test
// - OT-7 hour bands
// - OT-8 the day line (format, partial, reset)
// - OT-9 a day in steps: taken, saved and reloaded mid-day, released, the meeting attends and ends
// - OT-10 the ticket price at the lodge door (T258's gate rule reused: SkiDayRules.PartyWalksAway)
// - OT-SRC the option, its text, the lock line, the system's use of the rules (off = no outing taken)

using System;
using System.IO;
using SkiResortMod.Systems;
using O = SkiResortMod.Systems.SkiOutingRules;

namespace ResortBatch
{
    public static class OutingTests
    {
        private const string Tag = "outing/";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private const string SettingsFile = "mod/SkiResortMod/Settings/SkiResortSettings.cs";
        private const string SettingsLocale = "mod/SkiResortMod/Settings/LocaleEN.cs";
        private const string LockFile = "tools/game-surface.lock";
        private static Func<bool, string, string, bool> s_Check;
        private static readonly uint Hour = (uint)Math.Floor(SkiDayRules.FramesPerHour);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Adoption();
            Stay();
            Deadline();
            Release();
            Skips();
            Ends();
            Bands();
            DayLine();
            DayInSteps();
            Price();
            Sources();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static int Count(string s, string what)
        {
            int n = 0;
            for (int i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + what.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        // OT-1
        private static void Adoption()
        {
            Check(O.HeadsTo(O.StatusWaiting, true) && O.HeadsTo(O.StatusTraveling, true), "OT-1", "a meeting waiting or traveling to our lodge heads there");
            Check(!O.HeadsTo(O.StatusAttending, true) && !O.HeadsTo(O.StatusDone, true) && !O.HeadsTo(O.StatusTraveling, false) && !O.HeadsTo(7, true),
                  "OT-1", "attending, done, another target or an unknown status: no outing on the way");
            Check(O.AdoptsAsOuting(false, true, O.StatusTraveling, true) && O.AdoptsAsOuting(false, true, O.StatusWaiting, true), "OT-1",
                  "reload: a rider whose meeting still heads to its lodge is an outing skier again");
            Check(!O.AdoptsAsOuting(true, true, O.StatusTraveling, true), "OT-1", "reload: a claimed ski day (Leisure at the lodge) wins, never an outing");
            Check(!O.AdoptsAsOuting(false, false, O.StatusTraveling, true) && !O.AdoptsAsOuting(false, true, O.StatusAttending, true) &&
                  !O.AdoptsAsOuting(false, true, O.StatusDone, true) && !O.AdoptsAsOuting(false, true, O.StatusTraveling, false), "OT-1",
                  "reload: no meeting, a meeting that attends or is done, or another target: no outing (the rider is released the plain way)");
        }

        // OT-2
        private static void Stay()
        {
            uint lo = (uint)Math.Floor(O.StayMinHours * SkiDayRules.FramesPerHour), hi = (uint)Math.Floor(O.StayMaxHours * SkiDayRules.FramesPerHour);
            bool inBand = true, sameDraw = true;
            int differs = 0, low = 0, high = 0;
            double mid = (lo + hi) / 2.0;
            for (uint c = 1; c <= 2000; c++)
            {
                uint s = O.StayFrames(c * 2654435761u, 740000u);
                inBand &= s >= lo && s <= hi;
                sameDraw &= s == O.StayFrames(c * 2654435761u, 740000u);
                if (s != O.StayFrames(c * 2654435761u, 740001u))
                    differs++;
                if (s < mid) low++; else high++;
            }
            Check(inBand, "OT-2", $"every stay lies in {O.StayMinHours}-{O.StayMaxHours} game hours");
            Check(sameDraw, "OT-2", "the same citizen and day draws the same stay (a reload the same day)");
            Check(differs > 1900, "OT-2", $"another day draws another stay ({differs} of 2000 differ)");
            Check(low > 800 && high > 800, "OT-2", $"the draws spread over the band ({low} short, {high} long)");
        }

        // OT-3
        private static void Deadline()
        {
            uint now = 1_000_000u, closing = now + 7 * Hour;
            Check(O.Deadline(now, 3 * Hour, true, closing) == now + 3 * Hour, "OT-3", "the stay ends before the closing: now + stay");
            Check(O.Deadline(now, 9 * Hour, true, closing) == closing, "OT-3", "a stay past the closing ends at the closing");
            Check(O.Deadline(now, 7 * Hour, true, closing) == closing, "OT-3", "a stay ending at the closing: the closing");
            Check(O.Deadline(now, 3 * Hour, false, 0u) == now, "OT-3", "out of hours: now (the intercept refuses it, an adopted rider leaves)");
            uint w = uint.MaxValue - 500u;
            Check(O.Deadline(w, 3 * Hour, true, w + 2 * Hour) == unchecked(w + 2 * Hour), "OT-3", "wrapping frames: the closing caps");
            Check(O.Deadline(w, 3 * Hour, true, w + 5 * Hour) == unchecked(w + 3 * Hour), "OT-3", "wrapping frames: the stay");
        }

        // OT-4
        private static void Release()
        {
            Check(O.EndsLeisure(true, false) && !O.EndsLeisure(false, false), "OT-4", "a claimed ski day: the release past its deadline ends the visit (as before)");
            Check(!O.EndsLeisure(true, true) && !O.EndsLeisure(false, true), "OT-4", "an outing's release never ends a Leisure: the outing ends the vanilla way");
            Check(O.MayLunch(true, false) && !O.MayLunch(true, true) && !O.MayLunch(false, false), "OT-4", "only claimed day skiers lunch");
        }

        // OT-5
        private static void Skips()
        {
            Check(O.SoloSkip(false, true, true, true, true) == OutingSkip.Off, "OT-5", "option off: Off first");
            Check(O.SoloSkip(true, false, false, false, false) == OutingSkip.NoLift, "OT-5", "no open lift in reach");
            Check(O.SoloSkip(true, true, false, true, true) == OutingSkip.Late && O.SoloSkip(true, true, true, false, true) == OutingSkip.Late, "OT-5",
                  "too late (the intercept's day left or MayBoard)");
            Check(O.SoloSkip(true, true, true, true, false) == OutingSkip.Other, "OT-5", "no seat: other");
            Check(O.SoloSkip(true, true, true, true, true) == OutingSkip.None, "OT-5", "taken");
            Check((int)OutingSkip.None == 0 && (int)OutingSkip.Off == 1 && (int)OutingSkip.Group == 2 && (int)OutingSkip.NoLift == 3 &&
                  (int)OutingSkip.Late == 4 && (int)OutingSkip.Other == 5 && (int)OutingSkip.Price == 6 && (int)OutingSkip.Count == 7, "OT-5",
                  "the reasons' values (append only)");
        }

        // OT-10
        private static void Price()
        {
            const int day = 740300;
            Check(O.FirstSkip(false, true) == OutingSkip.Off && O.FirstSkip(true, true) == OutingSkip.Price && O.FirstSkip(true, false) == OutingSkip.None,
                  "OT-10", "the option off first, then the price, then the lift rules");
            int defaultPrice = SkiMoneyRules.TicketPriceDefault;
            bool atDefault = false, gateClosed = false, dest = false, same = true;
            int turned200 = 0, n = 4000;
            for (int h = 1; h <= n; h++)
            {
                atDefault |= O.TurnedAwayByPrice(true, false, defaultPrice, 0, h, 1, day);
                gateClosed |= O.TurnedAwayByPrice(false, false, 200, 0, h, 1, day);
                dest |= O.TurnedAwayByPrice(true, true, 200, 0, h, 1, day);
                bool t = O.TurnedAwayByPrice(true, false, 200, 0, h, 1, day);
                same &= t == SkiDayRules.PartyWalksAway(true, false, 200, 0, h, 1, day) && t == O.TurnedAwayByPrice(true, false, 200, 0, h, 1, day);
                if (t)
                    turned200++;
            }
            Check(!atDefault, "OT-10", $"at the default ticket ({defaultPrice}) no party walks away (factor 1, no roll)");
            Check(!gateClosed, "OT-10", "a gate that charges nothing turns nobody away (the job books it Free first)");
            Check(!dest, "OT-10", "a party on a destination pass never walks away");
            Check(same, "OT-10", "the gate's own rule (PartyWalksAway, outing): one answer per household and day, the same at the door and the gate");
            double share = turned200 / (double)n, want = 1.0 - SkiDayRules.PartyPriceFactor(200, 0);
            Check(Math.Abs(share - want) < 0.03, "OT-10", $"at 200 about {want:0.00} walk away ({share:0.000})");
            bool tolerant = false;
            for (int h = 1; h <= n; h++)
                tolerant |= O.TurnedAwayByPrice(true, false, 200, 100, h, 1, day);
            Check(!tolerant, "OT-10", "the area's price tolerance raises the threshold (tolerance 100: nobody walks away at 200)");
        }

        // OT-6
        private static void Ends()
        {
            Check(!O.Finished(true, true, O.StatusTraveling, 0, 0, true) && !O.Finished(true, true, O.StatusWaiting, 0, 0, true), "OT-6",
                  "still on its way, same phase and target: watched on");
            Check(O.Finished(true, true, O.StatusAttending, 0, 0, true), "OT-6", "the outing ends: everyone inside, the meeting attends");
            Check(O.Finished(true, true, O.StatusDone, 0, 0, true) && O.Finished(false, false, 0, 0, 0, true), "OT-6", "done or deleted: ended");
            Check(O.Finished(true, false, O.StatusTraveling, 0, 0, true), "OT-6", "the citizen left the meeting: ended for it");
            Check(O.Finished(true, true, O.StatusWaiting, 1, 0, false) && O.Finished(true, true, O.StatusTraveling, 0, 0, false), "OT-6",
                  "the next phase or another target: the lodge part is over");
            uint at = 5_000_000u, two = (uint)Math.Floor(O.OverdueHours * SkiDayRules.FramesPerHour);
            Check(!O.Overdue(at + two - 1u, at) && O.Overdue(at + two, at), "OT-6", "overdue from OverdueHours after the release");
            Check(O.Overdue(unchecked(uint.MaxValue - 10u + two), uint.MaxValue - 10u) && !O.Overdue(uint.MaxValue - 10u + 5u, uint.MaxValue - 10u), "OT-6",
                  "wrapping frames");
        }

        // OT-7
        private static void Bands()
        {
            Check(O.HourBand(4.99) == -1 && O.HourBand(5.0) == 0 && O.HourBand(7.99) == 0 && O.HourBand(8.0) == 1 && O.HourBand(11.0) == 2 &&
                  O.HourBand(14.0) == 3 && O.HourBand(16.99) == 3 && O.HourBand(17.0) == 4 && O.HourBand(20.99) == 4 && O.HourBand(21.0) == -1 &&
                  O.HourBand(double.NaN) == -1, "OT-7", "05-08, 08-11, 11-14, 14-17, 17-21, else none");
            Check(O.BandName(0) == "05-08" && O.BandName(4) == "17-21" && O.BandName(-1) == "--" && O.Bands == 5, "OT-7", "band names");
        }

        // OT-8
        private static void DayLine()
        {
            var d = new SkiOutingDay();
            d.Reset(740123u, false);
            d.Seen[1] = 10; d.Seen[2] = 5;
            d.Taken[1] = 6; d.Taken[2] = 3;
            d.Released[3] = 7; d.Released[4] = 2;
            d.Skips[(int)OutingSkip.Group] = 2; d.Skips[(int)OutingSkip.Late] = 1; d.Skips[(int)OutingSkip.Price] = 1;
            d.TakenParties = 2; d.ReleasedAtLodge = 8; d.ReleasedElsewhere = 1; d.Finished = 8; d.Overdue = 0; d.Adopted = 1;
            string line = d.Line(true, 0, 1);
            const string want = "sightseeing tourists ski on: tourists on an outing at a lodge door in lift hours 15 (05-08 0, 08-11 10, 11-14 5, 14-17 0, " +
                                "17-21 0), taken into custody 9 (2 families; 05-08 0, 08-11 6, 11-14 3, 14-17 0, 17-21 0), not taken 4 (option off 0, " +
                                "ticket price 1, group could not ride 2, no open lift in reach 0, too late in the day 1, other 0); released 9 (05-08 0, 08-11 0, 11-14 0, 14-17 7, " +
                                "17-21 2: 8 at their lodge, 1 elsewhere); after a release 8 outings finished, 0 overdue (on the way 2 game hours after the " +
                                "release), 1 still watched; 1 adopted at a load; 0 outing skiers in custody now";
            Check(line == want, "OT-8", "the day line's exact text: " + line);
            Check(!line.Contains("—"), "OT-8", "no em dash");
            d.Partial = true;
            Check(d.Line(false, 2, 0).StartsWith("(partial day) sightseeing tourists ski off:", StringComparison.Ordinal), "OT-8", "partial day and option off");
            d.Reset(740124u, false);
            Check(d.Day == 740124u && !d.Partial && SkiOutingDay.Sum(d.Seen) == 0 && SkiOutingDay.Sum(d.Taken) == 0 && SkiOutingDay.Sum(d.Released) == 0 &&
                  SkiOutingDay.Sum(d.Skips) == 0 && d.TakenParties + d.ReleasedAtLodge + d.ReleasedElsewhere + d.Finished + d.Overdue + d.Adopted == 0,
                  "OT-8", "Reset starts the next day at zero");
            Check(new SkiOutingDay().Day == uint.MaxValue, "OT-8", "a fresh measure has no day yet (the first tick of a load sets it)");
        }

        // OT-9
        private static void DayInSteps()
        {
            const uint hash = 0x5eed1234u, day = 740200u;
            uint ten = 10 * Hour, closing = (uint)Math.Floor(16.5 * SkiDayRules.FramesPerHour);
            // taken at 10:00 at the lodge door
            uint stay = O.StayFrames(hash, day);
            uint dl = O.Deadline(ten, stay, true, closing);
            Check(dl == ten + stay && dl < closing, "OT-9", "10:00: taken, its stay ends by " + dl / (double)Hour);
            // saved at 12:00 and reloaded: nothing saved, the meeting is still Traveling to the lodge -> an outing again, a fresh stay from
            // now (the same draw), never past the closing
            uint noon = 12 * Hour;
            Check(O.AdoptsAsOuting(false, true, O.StatusTraveling, true), "OT-9", "12:00 reload: adopted as an outing skier from its meeting");
            uint dl2 = O.Deadline(noon, O.StayFrames(hash, day), true, closing);
            Check(dl2 <= closing && dl2 >= dl, "OT-9", "12:00 reload: the new deadline never passes the closing (it may extend the stay)");
            // reloaded after the closing: the deadline is now, the rider leaves at the next line pass
            Check(O.Deadline(17 * Hour, stay, false, 0u) == 17 * Hour, "OT-9", "17:00 reload: the deadline is now (it goes home)");
            // released at its lodge past the deadline: its Leisure stays, the meeting still travels (it walks in), then attends: ended
            Check(!O.EndsLeisure(true, true), "OT-9", "the release keeps the Leisure");
            Check(!O.Finished(true, true, O.StatusTraveling, 0, 0, true), "OT-9", "just released: the meeting still travels (it walks into the lodge)");
            Check(O.Finished(true, true, O.StatusAttending, 0, 0, true) && !O.Overdue(dl + Hour, dl), "OT-9",
                  "an hour later the meeting attends: the outing finishes, not overdue");
        }

        // OT-SRC
        private static void Sources()
        {
            string day = Path.Combine(SystemsDir, "SkiRiderSystem.Day.cs"), outs = Path.Combine(SystemsDir, "SkiRiderSystem.Outings.cs");
            string core = Path.Combine(SystemsDir, "SkiRiderSystem.cs"), party = Path.Combine(SystemsDir, "SkiRiderSystem.Party.cs");
            string lunch = Path.Combine(SystemsDir, "SkiRiderSystem.Lunch.cs"), graph = Path.Combine(SystemsDir, "SkiCarrierSystem.Graph.cs");
            string[] all = { day, outs, core, party, lunch, graph, SettingsFile, SettingsLocale, LockFile };
            foreach (string f in all)
                if (!Check(File.Exists(f), "OT-SRC", f + " missing (run from the repo root)"))
                    return;
            string d = File.ReadAllText(day), o = File.ReadAllText(outs), c = File.ReadAllText(core), p = File.ReadAllText(party);
            string lu = File.ReadAllText(lunch), g = File.ReadAllText(graph), st = File.ReadAllText(SettingsFile), lo = File.ReadAllText(SettingsLocale);
            string lk = File.ReadAllText(LockFile);
            Check(st.Contains("DefaultSightseeingSki = true") && st.Contains("SightseeingSki = DefaultSightseeingSki;") &&
                  st.Contains("public bool SightseeingSki { get; set; }"), "OT-SRC", "the option is on by default and reset to it");
            int tilt = st.IndexOf("public bool MorningTilt { get; set; }", StringComparison.Ordinal);
            int ss = st.IndexOf("public bool SightseeingSki { get; set; }", StringComparison.Ordinal);
            Check(tilt > 0 && ss > tilt && st.IndexOf("[SettingsUISection(SectionMain, GroupSkiDays)]", tilt, StringComparison.Ordinal) < ss, "OT-SRC",
                  "the option sits in the Ski days group right after Early skiers");
            Check(lo.Contains("GetOptionLabelLocaleID(nameof(SkiResortSettings.SightseeingSki))") && lo.Contains("\"Sightseeing tourists ski\"") &&
                  lo.Contains("GetOptionDescLocaleID(nameof(SkiResortSettings.SightseeingSki))"), "OT-SRC", "the option has its label and a description");
            Check(lk.Contains("MeetingStatus enum") && lk.Contains("Waiting=0 Traveling=1 Attending=2 Done=3") && O.StatusWaiting == 0 &&
                  O.StatusTraveling == 1 && O.StatusAttending == 2 && O.StatusDone == 3, "OT-SRC", "the status numbers match the lock line");
            Check(d.Contains("m_OutingPassOn = SkiResortMod.Settings.SkiResortSettings.SightseeingSkiOn;") && Count(o, "SkiResortSettings.SightseeingSkiOn") == 2 &&
                  o.Contains("SkiOutingRules.FirstSkip(m_OutingPassOn,"), "OT-SRC",
                  "the pass reads the option once; off, the scan only counts (the day line and the dev read also show the option)");
            Check(p.Contains("bool outingHere = !claimedHere && m_OutingPassOn") && p.Contains("!OutingTurnedAway(citizen, lodge)"), "OT-SRC",
                  "a family takes outing members only with the option on and the price paid");
            string tk = Path.Combine(SystemsDir, "SkiLiftTicketSystem.cs");
            if (Check(File.Exists(tk), "OT-SRC", tk + " missing"))
            {
                string t = File.ReadAllText(tk);
                Check(t.Contains("SkiOutingRules.TurnedAwayByPrice(open, onDest, ap.R.Ticket, tolerance, household.Index, household.Version, JobDayKeyNow())") &&
                      t.Contains("int seasonKey = JobSeasonKeyNow();") && t.Contains("LessonDay = JobDayKeyNow(),") &&
                      t.Contains("SkiDayRules.PartyWalksAway(q.Outing != 0, onDest, price, ds.PriceTolerance"), "OT-SRC",
                      "the door check reuses the gate's rule and the job's season and day keys");
                Check(o.Contains("m_Tickets.OutingWalksAway(sign,") && o.Contains("SkiOutingRules.FirstSkip(m_OutingPassOn, m_OutingPassOn && OutingTurnedAway(citizen, lodge))"),
                      "OT-SRC", "the scan asks the ticket system at the door");
            }
            Check(c.Contains("SkiOutingRules.EndsLeisure(endVisit, r.Outing)") && lu.Contains("SkiOutingRules.MayLunch(r.Day, r.Outing)"), "OT-SRC",
                  "the release and the lunch use the rules");
            Check(Count(g, "m_Riders.OutingSkierDeadline(") == 2, "OT-SRC", "both carrier deadline reads take the outing stay");
            Check(d.Contains("SkiOutingRules.AdoptsAsOuting") == false && o.Contains("SkiOutingRules.AdoptsAsOuting(false, has,") &&
                  d.Contains("if (!AdoptsOuting(r.Citizen, r.Lodge))"), "OT-SRC", "AdoptDay falls back to the outing adoption");
            Check(d.Contains("OutingTick(now);") && d.IndexOf("OutingTick(now);", StringComparison.Ordinal) < d.IndexOf("if (!hours)", StringComparison.Ordinal),
                  "OT-SRC", "the day roll runs before the hours gate (the line is logged at midnight; silence is impossible)");
            Check(o.Contains("Mod.Log.Info($\"Riders [outings] {m_OutingDay.Day}:"), "OT-SRC", "the day line");
            // the follow-up's risk 1: no main-thread wait on MeetingSystem's jobs (the snapshot is read in a job on the Dependency)
            string snap = Path.Combine(SystemsDir, "SkiOutingSnapSystem.cs");
            if (Check(File.Exists(snap), "OT-SRC", snap + " missing"))
            {
                string sn = File.ReadAllText(snap);
                Check(sn.Contains(".Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));") && sn.Contains("Dependency = m_Handle;") &&
                      sn.Contains("if (!m_Handle.IsCompleted)") && sn.Contains("[BurstCompile]"), "OT-SRC",
                      "the snapshot job runs on the system's Dependency and is harvested only once complete (no wait)");
                int now0 = o.IndexOf("private bool MeetingOfNow(", StringComparison.Ordinal), now1 = o.IndexOf("private bool AdoptsOuting(", StringComparison.Ordinal);
                bool inside = now0 > 0 && now1 > now0;
                foreach (string read in new[] { "out CoordinatedMeeting ", "GetBuffer<CoordinatedMeetingAttendee>", "out AttendingMeeting " })
                {
                    int at = o.IndexOf(read, StringComparison.Ordinal);
                    inside &= Count(o, read) == 1 && at > now0 && at < now1;
                }
                Check(inside && Count(o, "MeetingOfNow(") == 2 && o.Contains("return OutingSnap.TryRow(citizen, out row);") && !o.Contains("ToComponentDataArray"),
                      "OT-SRC", "the rider side reads a meeting through the EntityManager only in MeetingOfNow (no snapshot yet)");
                Check(o.Contains("private bool OutingScanDue() => OutingSnap.Ready && OutingSnap.Heading.Length > 0;") &&
                      o.Contains("return OutingSnap.TryRow(citizen, out OutingMeetingRow row) && row.Tourist != 0"), "OT-SRC",
                      "no outing is taken without a snapshot (scan and families)");
            }
            string[] notes = Directory.GetFiles(SystemsDir, "SkiRiderSystem*.cs");
            int copies = 0;
            foreach (string f in notes)
                copies += Count(File.ReadAllText(f), "r.Deadline = d.Deadline;");
            Check(copies == 1, "OT-SRC", $"day notes come back through TakeDayNote only ({copies} copies of the deadline)");
        }
    }
}
