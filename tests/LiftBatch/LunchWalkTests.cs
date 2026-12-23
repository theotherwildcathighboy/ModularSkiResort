// LunchWalkTests: the visible walk to lunch (LunchWalkRules.cs). Where-tags `lunchwalk/...`.
// - LK-1 the start gate, every refusal by its reason; LK-2 the door: a seat only while the lunch, the lodge and the day last.
// - LK-3 the book: one seat per walker from the start to the end, free when it gives up or is lost; the counters add up; the log phrase.
// - LK-4 a full lunch hour with more guests than seats: walkers plus seated guests never exceed the seats, a seat given back is used again.
// - LK-5 the systems (source): reserved, seated, given back, never released on the way, and saved as a walk to the line.
// - LK-6 a walk in a save goes on along the route the guest stands on, never across to its home lodge's route through a building.
// - LK-7 a start that fails after the handover (source): the guest is released, and no caller goes on with it.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LunchWalkTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Lk1Gate();
            Lk2Door();
            Lk3Book();
            Lk4FullHour();
            Lk5Systems();
            Lk6Resume();
            Lk7FailedStart();
        }

        private const uint Stay = 9000u;

        private static HomeRefuse Gate(float routeM, float straightM, uint stay = Stay, bool hooks = true, bool lodge = true, bool line = true, bool hidden = false)
        {
            uint walk = SkiLunchRules.WalkFrames(straightM);
            return LunchWalkRules.Gate(hooks, lodge, line, hidden, routeM, walk, walk + stay, out _);
        }

        private static void Lk1Gate()
        {
            const string W = "lunchwalk/LK-1";
            s_Check(Gate(90f, 100f) == HomeRefuse.None, W, "a straight walk starts");
            s_Check(Gate(90f, 100f, hooks: false) == HomeRefuse.Off, W, "walks off");
            s_Check(Gate(90f, 100f, lodge: false) == HomeRefuse.NoLodge, W, "the lodge is gone");
            s_Check(Gate(90f, 100f, line: false) == HomeRefuse.NotInLine, W, "not in the line");
            s_Check(Gate(90f, 100f, hidden: true) == HomeRefuse.Hidden, W, "hidden past the drawn slots");
            s_Check(Gate(-1f, 100f) == HomeRefuse.NoRoute, W, "no route");
            uint walk = SkiLunchRules.WalkFrames(100f);
            s_Check(BootWalkRules.HomeGate(true, true, true, true, false, 135f, walk) == HomeRefuse.Late && Gate(135f, 100f) == HomeRefuse.None, W,
                    "around a corner: the route is the budget");
            LunchWalkRules.Gate(true, true, true, false, 135f, walk, walk + Stay, out uint budget);
            s_Check(budget == BootWalkRules.WalkFrames(135f), W, "the budget is the route's frames");
            s_Check(Gate(BootWalkRules.MaxVisibleWalkM + BootWalkRules.DetourAllowanceM + 1f, 100f, 60000u) == HomeRefuse.Late, W, "past the longest route");
            uint need = BootWalkRules.LatestFrame(0u, budget) + SkiLunchRules.MinJoinFrames;
            s_Check(LunchWalkRules.Gate(true, true, true, false, 135f, walk, need, out _) == HomeRefuse.None &&
                    LunchWalkRules.Gate(true, true, true, false, 135f, walk, need - 1u, out _) == HomeRefuse.Late, W, "MinJoinFrames at the table are left");
            s_Check(!LunchWalkRules.WarmsRoutes(SkiLunchRules.HungryFromMinute - 31) && LunchWalkRules.WarmsRoutes(SkiLunchRules.HungryFromMinute - 30) &&
                    LunchWalkRules.WarmsRoutes(SkiLunchRules.LastStartMinute) && !LunchWalkRules.WarmsRoutes(SkiLunchRules.LastStartMinute + 1), W,
                    "routes are asked for from 30 minutes before the first lunch to the last start");
        }

        private static void Lk2Door()
        {
            const string W = "lunchwalk/LK-2";
            foreach (uint now in new[] { 100000u, uint.MaxValue - 50u })
            {
                uint end = unchecked(now + 5000u), day = unchecked(now + 90000u);
                s_Check(LunchWalkRules.AtDoor(true, true, now, end, day) == LunchDoor.Seat, W, "sits down");
                s_Check(LunchWalkRules.AtDoor(false, true, now, end, day) == LunchDoor.GiveUp, W, "the lunch break is off");
                s_Check(LunchWalkRules.AtDoor(true, false, now, end, day) == LunchDoor.GiveUp, W, "the lodge is gone");
                s_Check(LunchWalkRules.AtDoor(true, true, now, now, day) == LunchDoor.GiveUp, W, "the lunch is over");
                s_Check(LunchWalkRules.AtDoor(true, true, now, end, now) == LunchDoor.GiveUp, W, "the day is over");
            }
        }

        private static void Lk3Book()
        {
            const string W = "lunchwalk/LK-3";
            var b = new LunchWalkBook<int, int>();
            s_Check(b.Text() == "" && b.At(7) == 0, W, "empty: no phrase, no seat");
            for (int i = 0; i < 9; i++)
                b.Ask();
            b.Start(1, 101, 7);
            b.Start(2, 102, 7);
            b.Start(3, 103, 8);
            b.Start(1, 101, 7);   // twice: one seat
            s_Check(b.At(7) == 2 && b.At(8) == 1 && b.Count == 3 && b.Seen == 3, W, "one seat per walker");
            b.Refuse(WalkRefuse.Far);
            b.Refuse(WalkRefuse.Far);
            b.Refuse(WalkRefuse.PassCap);
            b.Refuse(WalkRefuse.NoRoute);
            b.Refuse(HomeRefuse.NoRoute);
            b.Refuse(HomeRefuse.Late);
            s_Check(b.Far == 2 && b.Capped == 1 && b.NoRoute == 2 && b.TooLong == 1 && b.InLongLine + b.Other == 0, W, "refusals by reason");
            s_Check(b.Asked == b.Seen + b.Far + b.Capped + b.NoRoute + b.TooLong + b.InLongLine + b.Other, W, "asked = seen + refused");
            s_Check(b.End(1, true, out int citizen) && citizen == 101 && b.At(7) == 1, W, "arrived: the held seat becomes the seated guest's");
            s_Check(b.End(2, false, out citizen) && citizen == 102 && b.At(7) == 0, W, "given up: the seat is free");
            s_Check(!b.End(2, false, out _) && b.GivenUp == 1, W, "ended once");
            s_Check(b.Text() == "lunch walks: 9 asked, 3 seen, 1 arrived, 1 given up, 1 on the way, 2 too far from the camera, 1 past a cap, " +
                                "2 without a route, 1 too long", W, "the log phrase: " + b.Text());
            var lost = new List<int>();
            b.CopyLost(x => x != 3, lost);
            s_Check(lost.Count == 1 && lost[0] == 3, W, "a walker nobody carries any more is lost");
            b.Clear();
            s_Check(b.Count == 0 && b.At(8) == 0 && b.Text() == "", W, "cleared at a load");
        }

        private sealed class Hour
        {
            public int Lunched, NoSeat, Walked, GivenUp, MaxOver = int.MinValue, FullMinutes, ReusedAfterGiveUp, Unaccounted;
            public LunchWalkBook<int, int> Book;
        }

        private struct Guest
        {
            public int Place;   // 0 line, 1 walking, 2 at lunch, 3 back in the line
            public int Lodge;
            public uint At, End;
            public bool Quits;
        }

        /// <summary>12:00 to 13:00 at one base with two lodges (12 and 20 seats, 60 m and 95 m away): 160 guests come in from the run, one
        /// every 60 frames or so. Each decides as TryLunchCore does. Every 9th walker gives up at the door. <paramref name="reserve"/> false =
        /// the control: the walkers' seats are not counted.</summary>
        private static Hour RunHour(bool reserve)
        {
            var h = new Hour { Book = new LunchWalkBook<int, int>() };
            int[] seats = { 12, 20 };
            float[] straight = { 60f, 95f }, route = { 55f, 120f };
            const int guests = 160;
            const uint hour = 10923u, step = 16u;
            var g = new Guest[guests];
            var seated = new int[2];
            var freed = new int[2];   // seats given back at a full lodge, until a guest takes one or a lunch ends there
            var c = new List<LunchCandidate>();
            int starts = 0, quits = 0, next = 0;
            for (uint now = 0; now < hour * 3u; now += step)
            {
                int passStarts = 0;
                for (int i = 0; i < next; i++)
                {
                    ref Guest x = ref g[i];
                    if (x.Place == 1 && now >= x.At)
                    {
                        bool wasFull = seated[x.Lodge] + h.Book.At(x.Lodge) == seats[x.Lodge];
                        LunchDoor door = LunchWalkRules.AtDoor(true, !x.Quits, now, x.End, hour * 9u);
                        h.Book.End(i, door == LunchDoor.Seat, out _);
                        x.Place = door == LunchDoor.Seat ? 2 : 3;
                        if (x.Place == 2)
                            seated[x.Lodge]++;
                        else
                            freed[x.Lodge] += wasFull ? 1 : 0;
                    }
                    else if (x.Place == 2 && now >= x.End)
                    {
                        seated[x.Lodge]--;
                        freed[x.Lodge] = 0;
                        x.Place = 3;
                    }
                }
                while (next < guests && now >= (uint)next * (hour / guests))
                {
                    int i = next++;
                    c.Clear();
                    for (int l = 0; l < 2; l++)
                        c.Add(new LunchCandidate(l, straight[l], seats[l], 0, seated[l] + (reserve ? h.Book.At(l) : 0), 0));
                    int pick = SkiLunchRules.PickLodgeBySeats(c, 1, SkiLunchRules.PickDraw(i, 1, 7));
                    if (pick < 0)
                    {
                        h.NoSeat++;
                        continue;   // stays in the line and rides on
                    }
                    if (freed[pick] > 0)
                    {
                        freed[pick]--;
                        h.ReusedAfterGiveUp++;
                    }
                    uint walk = SkiLunchRules.WalkFrames(straight[pick]), end = now + walk + (uint)(SkiLunchRules.StayMinutes(i, 1, 7) * hour / 60);
                    h.Lunched++;
                    h.Book.Ask();
                    g[i].Lodge = pick;
                    g[i].End = end;
                    HomeRefuse why = LunchWalkRules.Gate(true, true, true, false, route[pick], walk, end - now, out uint budget);
                    WalkRefuse refuse = why != HomeRefuse.None ? WalkRefuse.None : BootWalkRules.MayStart(h.Book.Count, passStarts, true, i % 5 == 0 ? 900f : 200f);
                    if (why != HomeRefuse.None)
                        h.Book.Refuse(why);
                    else if (refuse != WalkRefuse.None)
                        h.Book.Refuse(refuse);
                    if (why != HomeRefuse.None || refuse != WalkRefuse.None)
                    {
                        g[i].Place = 2;   // the hidden walk: on the lunch seat at once
                        seated[pick]++;
                        continue;
                    }
                    passStarts++;
                    h.Book.Start(i, 1000 + i, pick);
                    g[i].Place = 1;
                    g[i].At = now + Math.Max(walk, budget);
                    g[i].Quits = ++starts % 9 == 0;
                    quits += g[i].Quits ? 1 : 0;
                }
                bool full = true;
                for (int l = 0; l < 2; l++)
                {
                    int walking = 0, sitting = 0;
                    for (int i = 0; i < next; i++)
                    {
                        walking += g[i].Place == 1 && g[i].Lodge == l ? 1 : 0;
                        sitting += g[i].Place == 2 && g[i].Lodge == l ? 1 : 0;
                    }
                    if (walking != h.Book.At(l) || sitting != seated[l])
                        h.Unaccounted++;
                    h.MaxOver = Math.Max(h.MaxOver, walking + sitting - seats[l]);
                    full &= walking + sitting >= seats[l];
                }
                h.FullMinutes += full ? 1 : 0;
            }
            h.Walked = h.Book.Seen;
            h.GivenUp = quits;
            for (int l = 0; l < 2; l++)
                if (seated[l] != 0 || h.Book.At(l) != 0)
                    h.Unaccounted++;
            return h;
        }

        private static void Lk4FullHour()
        {
            const string W = "lunchwalk/LK-4";
            Hour h = RunHour(true), control = RunHour(false);
            LunchWalkBook<int, int> b = h.Book;
            s_Check(h.NoSeat > 0 && h.FullMinutes > 0, W, $"more guests than seats: {h.NoSeat} found no seat, both lodges full in {h.FullMinutes} passes");
            s_Check(h.MaxOver == 0, W, $"walkers and seated guests fill the seats and never exceed them (most over: {h.MaxOver})");
            s_Check(control.MaxOver > 0, W, $"the control without the held seats is overbooked (by {control.MaxOver})");
            s_Check(h.Unaccounted == 0, W, $"every guest is in the line, walking or at lunch, and all seats are free at the end ({h.Unaccounted} off)");
            s_Check(h.GivenUp > 0 && b.GivenUp == h.GivenUp && b.Arrived == b.Seen - b.GivenUp && b.Count == 0, W, "every walk ends once: " + b.Text());
            s_Check(h.ReusedAfterGiveUp > 0, W, "a seat given back at a full lodge goes to the next guest");
            s_Check(b.Far > 0 && b.Asked == h.Lunched && b.Asked == b.Seen + b.Far + b.Capped + b.NoRoute + b.TooLong, W, "every lunch asked for a walk once");
            Report.Add($"LK-4 160 guests, 32 seats, one hour: {h.Lunched} lunches, {h.NoSeat} without a seat; {b.Text()}; control overbooked by {control.MaxOver}");
        }

        private static void Lk6Resume()
        {
            const string W = "lunchwalk/LK-6";
            // the lift base at (0, 0) with its tail at (0, 4); home lodge to the north, lunch lodge to the east, a building between the routes
            var tail = new float2(0f, 4f);
            float2[] home = { new float2(0f, 100f), new float2(0f, 10f) };
            float2[] lunch = { new float2(90f, 40f), new float2(60f, 34f), new float2(6f, 34f), new float2(0f, 10f) };
            var hall = new WalkBox(new float2(32f, 21f), new float2(1f, 0f), new float2(0f, 1f), new float2(14f, 8f));
            var guest = new float2(62f, 35f);
            s_Check(BootWalkRules.SegmentHitsBox(guest, home[1], hall), W, "the straight way to the home route's next point goes through the building");
            s_Check(BootWalkRules.ResumeLeg(home, 2, tail, guest) == -1, W, "the home route is refused");
            int leg = BootWalkRules.ResumeLeg(lunch, 4, tail, guest);
            s_Check(leg == 1, W, $"the lunch route is taken, on to its next point ({leg})");
            float2 at = guest;
            bool clear = leg > 0;
            for (int i = Math.Max(leg, 0); i <= 4; i++)
            {
                float2 to = i < 4 ? lunch[i] : tail;
                clear &= !BootWalkRules.SegmentHitsBox(at, to, hall);
                at = to;
            }
            s_Check(clear, W, "the rest of the way is clear");
            foreach (float lane in BootWalkRules.LaneOffsetsM)
                s_Check(BootWalkRules.ResumeLeg(home, 2, tail, new float2(lane, 55f)) == 1, W, $"a walker in lane {lane} is on its route");
            s_Check(BootWalkRules.ResumeLeg(home, 2, tail, new float2(1f, 7f)) == 2, W, "past the last route point: on to the tail");
            s_Check(BootWalkRules.ResumeLeg(home, 2, tail, new float2(2.9f, 50f)) == 1 && BootWalkRules.ResumeLeg(home, 2, tail, new float2(3.1f, 50f)) == -1, W, "the limit is 3 m");
            string adopt = Method(Read("SkiCarrierSystem.BootWalk.cs"), "private bool AdoptWalker(");
            s_Check(Order(adopt, "m_AdoptLodges.Add(lodge);", "BootWalkRules.ResumeLeg(", "m_Riders.CopyLunchLodgesOf(host, m_AdoptLodges)", "if (leg < 0)", "m_Riders.WalkIntoLine(body, carrier, host)"), W,
                    "a load tries the home lodge, then the lunch lodges, else the line at once");
        }

        private static void Lk7FailedStart()
        {
            const string W = "lunchwalk/LK-7";
            string carrier = Read("SkiCarrierSystem.BootWalk.cs"), boot = Read("SkiRiderSystem.BootWalk.cs"), walk = Read("SkiRiderSystem.LunchWalk.cs"),
                   lunch = Read("SkiRiderSystem.Lunch.cs");
            string start = Method(carrier, "private WalkRefuse StartBootWalk(");
            s_Check(Order(start, "m_Riders.HandOff(", "handed = true;", "CreateWalkGear(", "m_States.Add(", "catch (Exception e)", "if (!handed)", "return WalkRefuse.Off;",
                          "ReleaseHanded(creature, carrier, gear, baseStation);", "return WalkRefuse.Lost;"), W, "after the handover a failure releases the guest and says so");
            string release = Method(carrier, "private void ReleaseHanded(");
            s_Check(Order(release, "m_Retire.Add((carrier, creature, gear,", "try", "m_Riders.ReleaseFromCarrier(creature, carrier, baseStation)", "catch"), W, "the empty carrier goes, also when the release fails");
            foreach (string m in new[] { "private bool TryBootWalk(", "private bool TryHomeWalk(" })
                s_Check(Order(Method(boot, m), "WalkRefuse refuse = start(", "if (refuse == WalkRefuse.Lost)", "return true;", "if (refuse != WalkRefuse.None)", "m_OnCarrier[body] = day;"), W,
                        "no hidden walk for a guest that is gone: " + m);
            s_Check(Method(walk, "private bool WalkToLunch(").Contains("return refuse == WalkRefuse.Lost;"), W, "no lunch seat for a guest that is gone");
            s_Check(Order(Method(lunch, "private bool SitAtLunch("), "!m_Riders.ContainsKey(r.Body)", "return false;", "Hand(r, seat.Entity"), W, "only a rider in the table sits down");
        }

        private static string Read(string f) => File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/" + f)).Replace("\r\n", "\n");

        private static string Method(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            if (at < 0)
                return "";
            int open = text.IndexOf('{', at), depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                depth += text[i] == '{' ? 1 : text[i] == '}' ? -1 : 0;
                if (depth == 0)
                    return text.Substring(at, i - at + 1);
            }
            return "";
        }

        private static bool Order(string text, params string[] parts)
        {
            int at = 0;
            foreach (string p in parts)
            {
                at = text.IndexOf(p, at, StringComparison.Ordinal);
                if (at < 0)
                    return false;
                at += p.Length;
            }
            return true;
        }

        private static void Lk5Systems()
        {
            const string W = "lunchwalk/LK-5";
            string lunch = Read("SkiRiderSystem.Lunch.cs"), walk = Read("SkiRiderSystem.LunchWalk.cs"), carrier = Read("SkiCarrierSystem.BootWalk.cs"),
                   party = Read("SkiRiderSystem.PartyLine.cs"), boot = Read("SkiRiderSystem.BootWalk.cs"), day = Read("SkiRiderSystem.Day.cs");
            s_Check(Order(lunch, "private bool SeatLunch(", "!top && WalkToLunch(", "SitAtLunch(", "private bool SitAtLunch("), W, "the walk first, else the hidden walk");
            s_Check(lunch.Contains("others, LunchSeatsTaken(k.Lodge), ReservedAt(") &&
                    walk.Contains("LoadOf(seat.Entity) : 0) + m_LunchWalks.At(lodge)"), W, "the decision counts the walkers' seats");
            string done = Method(walk, "internal bool LunchWalkDone(");
            s_Check(Order(done, "LunchWalkRules.AtDoor(", "SitAtLunch(", "m_LunchWalks.End(creature, true", "LunchWalkLost(creature)", "EndLunchSafe(r, now, false)"), W,
                    "at the door: seated, else the seat is given back and the lunch ends");
            s_Check(done.Length > 0 && !done.Contains("ReleaseRider(") && !done.Contains("ReleaseFromCarrier("), W, "no release on the way");
            string lost = Method(walk, "private void LunchWalkLost(");
            s_Check(lost.Contains("m_LunchedToday.Remove(citizen)") && lost.Contains("m_LunchedBodies.Remove(body)"), W, "a guest that gave up may lunch later");
            s_Check(lunch.Contains("PruneLunchWalks();") && lunch.Contains("ForgetLunchWalks();") && day.Contains("m_LunchWalks.Text()") && lunch.Contains("m_LunchWalks.Text()"), W,
                    "pruned in the lunch pass, forgotten at a load, named in both log lines");
            string events = Method(carrier, "private bool WalkEvents(");
            s_Check(Order(events, "c.WalkKind == WalkLunch", "Live(c.From) && Live(c.Base)", "m_Riders.LunchWalkDone(", "bool toLine"), W, "the carrier hands the guest over at the end");
            s_Check(carrier.Contains("CreateCarrier(goal == BootWalkGoal.Home ? lodge : baseStation, pose, skill)"), W,
                    "a save on the way loads as a walk to the line (the mark's host is the lift base)");
            s_Check(Order(party, "if (walk.Lunch)", "atLunch: true", "if (walk.Home)") && party.Contains("out CarrierDay at) && at.Lunch)"), W, "its family sees it at lunch");
            s_Check(boot.Contains("!kv.Value.Home && !kv.Value.Lunch && kv.Value.Base == baseStation"), W, "it is not on the way to the line");
            s_Check(day.Contains("kv.Value.Lunch && kv.Value.LunchLodge == building"), W, "a slide sees the guests on their way to a lodge");
        }
    }
}
