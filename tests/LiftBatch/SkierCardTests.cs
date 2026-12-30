// The skier card: the pure SkierCardRules and SkierDayBook. Where-tags `card/SC-n`.
// Pinned:
// - SC-1  one person through every phase of a ski day, table by table, with the frames between two tables: the card never goes blank
//         before the day is over, says the right thing in each phase, and goes on the first refresh after it.
// - SC-2  the slope: a trail, a glide to another lift, the three boot walks. SC-3 after the release: lodge, home, another errand, too late.
// - SC-4  people with no ski day never get a card. SC-5 the hold ends. SC-6 the day book: rides, vertical, the favorite trail and its tie.
// - SC-7  the book over a load, a second door on one day, a new day, a full book. SC-8 the ticket of a party.
// - SC-9  every doing has a place kind, and only Home, None and a bus ride have none. SC-10 a shared run-out is no favorite. SC-11 the ski bus.

using System;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.SkierCardRules;

namespace LiftBatch
{
    internal static class SkierCardTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "card/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            WholeDay();
            Slope();
            Released();
            SkiBus();
            Strangers();
            Hold();
            Book();
            BookEdges();
            Laps();
            Tickets();
            Places();
        }

        private static SkierDoing Of(SkierFacts f, out bool over) => R.Of(f, out over);

        // ---- facts as SkiRiderSystem.CardFacts fills them, per table ---------------------------------------------------------------

        private static SkierFacts Rider(CustodyState state, bool ready = true) => new SkierFacts { InTable = true, State = state, Ready = ready, Booked = true };

        private static SkierFacts OnRun(bool run = true) => new SkierFacts { OnSlope = true, HasRun = run, Booked = true };

        private static SkierFacts Stopped() => new SkierFacts { OnSlope = true, HasRun = true, Break = true, Booked = true };

        private static SkierFacts Walk(BootWalkGoal goal) => new SkierFacts { OnSlope = true, Walks = true, WalkGoal = goal, Booked = true };

        /// <summary>A frame in which no table holds the person: the book does, and the body is there.</summary>
        private static SkierFacts Between() => new SkierFacts { Booked = true, Moving = true };

        private static SkierFacts After(uint since) => new SkierFacts { Booked = true, Released = true, Since = since };

        private struct Step
        {
            public string Name;
            public SkierFacts Facts;
            public SkierDoing Want;   // None: between two tables, the last one stays
        }

        private static void WholeDay()
        {
            SkierFacts inside = Rider(CustodyState.Line, false), hidden = Rider(CustodyState.Line, false), runDown = Rider(CustodyState.Line, false);
            inside.Inside = true;
            runDown.RunDown = true;
            SkierFacts lineTop = Rider(CustodyState.Line), rideDown = Rider(CustodyState.Chair), atTable = Rider(CustodyState.DeckSeat), leaving = Rider(CustodyState.Line, false), waits = Rider(CustodyState.Line);
            waits.Waits = true;
            lineTop.Down = rideDown.Down = atTable.AtTable = leaving.Leaving = true;
            SkierFacts lodge = After(20), home = After(4000), toLodge = After(1);
            lodge.InBuilding = lodge.InLodge = true;
            home.Moving = home.GoesHome = true;
            toLodge.Moving = toLodge.HeadsToLodge = true;
            Step S(string name, SkierFacts f, SkierDoing want) => new Step { Name = name, Facts = f, Want = want };
            var day = new[]
            {
                S("claimed, on the way", new SkierFacts { Claimed = true, Moving = true }, SkierDoing.ToLodge),
                S("claimed, in the lodge", new SkierFacts { Claimed = true, InBuilding = true, InLodge = true }, SkierDoing.AtLodge),
                S("taken in, not out yet", inside, SkierDoing.AtLodge),
                S("the hidden walk", hidden, SkierDoing.WalkToLift),
                S("to the walk's carrier", Between(), SkierDoing.None),
                S("the boot walk", Walk(BootWalkGoal.ToLine), SkierDoing.WalkToLift),
                S("from the walk's carrier", Between(), SkierDoing.None),
                S("in line", Rider(CustodyState.Line), SkierDoing.InLine),
                S("on the chair", Rider(CustodyState.Chair), SkierDoing.OnLift),
                S("handed off at the top", Between(), SkierDoing.None),
                S("on a trail", OnRun(), SkierDoing.Skiing),
                S("at the side of the trail", Stopped(), SkierDoing.Break),
                S("a glide to another lift", OnRun(false), SkierDoing.SkiToLift),
                S("into the line", Between(), SkierDoing.None),
                S("in line again", Rider(CustodyState.Line), SkierDoing.InLine),
                S("on the lift again", Rider(CustodyState.Chair), SkierDoing.OnLift),
                S("held off a rebuilt lift", Rider(CustodyState.Holding), SkierDoing.InLine),
                S("a run nobody draws", runDown, SkierDoing.SkiToLift),
                S("out of the line to lunch", Between(), SkierDoing.None),
                S("the walk to lunch", Walk(BootWalkGoal.Lunch), SkierDoing.WalkToLunch),
                S("to the seat", Between(), SkierDoing.None),
                S("the hidden walk to lunch", Rider(CustodyState.DeckSeat), SkierDoing.WalkToLunch),
                S("at lunch", atTable, SkierDoing.Lunch),
                S("back in line", Rider(CustodyState.Line), SkierDoing.InLine),
                S("the last chair", Rider(CustodyState.Chair), SkierDoing.OnLift),
                S("in line at the top", lineTop, SkierDoing.LineDown),
                S("the ride down", rideDown, SkierDoing.RideDown),
                S("waiting at the lift for its family", waits, SkierDoing.WaitFamily),
                S("the hidden way back", leaving, SkierDoing.BackToLodge),
                S("the walk back", Walk(BootWalkGoal.Home), SkierDoing.BackToLodge),
                S("the release itself", Rider(CustodyState.SkiCarrier), SkierDoing.None),
                S("released, to its lodge", toLodge, SkierDoing.BackToLodge),
                S("released, in its lodge", lodge, SkierDoing.AtLodge),
                S("out of the lodge, no trip yet", After(3990), SkierDoing.None),
                S("on the way home", home, SkierDoing.Home),
            };
            SkierDoing shown = SkierDoing.None;
            int missed = 0;
            foreach (Step s in day)
            {
                SkierDoing now = Of(s.Facts, out bool over);
                Check(now == s.Want, "SC-1", $"{s.Name}: {now}, want {s.Want}");
                Check(!over, "SC-1", $"{s.Name}: the day is not over");
                if (now != SkierDoing.None)
                {
                    shown = now;
                    missed = 0;
                }
                else if (!R.Holds(now, over, missed++))
                    shown = SkierDoing.None;
                Check(shown != SkierDoing.None, "SC-1", $"{s.Name}: the card went blank");
            }
            SkierFacts atHome = After(6000);
            atHome.InBuilding = true;
            Check(Of(atHome, out bool done) == SkierDoing.None && done && !R.Holds(SkierDoing.None, done, 0), "SC-1", "home: the card goes on that refresh");
        }

        private static void Slope()
        {
            Check(Of(OnRun(), out _) == SkierDoing.Skiing, "SC-2", "a trail");
            Check(Of(OnRun(false), out _) == SkierDoing.SkiToLift, "SC-2", "a glide");
            Check(Of(Stopped(), out _) == SkierDoing.Break && R.PlaceOf(SkierDoing.Break) == SkierPlace.Trail, "SC-2", "a break names its trail");
            SkierFacts fell = Stopped();
            fell.Fell = true;
            Check(Of(fell, out _) == SkierDoing.Fell && R.PlaceOf(SkierDoing.Fell) == SkierPlace.Trail, "SC-2", "a fall names its trail");
            Check(Of(Walk(BootWalkGoal.ToLine), out _) == SkierDoing.WalkToLift, "SC-2", "a walk to the line");
            Check(Of(Walk(BootWalkGoal.Lunch), out _) == SkierDoing.WalkToLunch, "SC-2", "a walk to lunch");
            Check(Of(Walk(BootWalkGoal.Home), out _) == SkierDoing.BackToLodge, "SC-2", "a walk back");
            // a skier adopted from a save whose day is not known is in no book, and still on its trail
            SkierFacts adopted = OnRun();
            adopted.Booked = false;
            Check(Of(adopted, out bool over) == SkierDoing.Skiing && !over, "SC-2", "a skier in no book");
            // the rider table answers before the slope, the slope before the book
            SkierFacts both = Rider(CustodyState.Chair);
            both.OnSlope = both.HasRun = both.Released = true;
            Check(Of(both, out _) == SkierDoing.OnLift, "SC-2", "the rider table first");
        }

        private static void SkiBus()
        {
            SkierFacts way = new SkierFacts { Claimed = true, Moving = true, ByBus = true }, inside = new SkierFacts { Claimed = true, InBuilding = true, InLodge = true, ByBus = true };
            Check(Of(way, out _) == SkierDoing.ToStop && Of(inside, out _) == SkierDoing.WaitBus, "SC-11", "its day starts at a Ski Bus Stop: not on the way to a lodge, not in one");
            SkierFacts bus = Rider(CustodyState.Bus);
            Check(Of(bus, out bool over) == SkierDoing.WaitBus && !over, "SC-11", "it waits");
            bus.BusRides = true;
            Check(Of(bus, out _) == SkierDoing.BusUp, "SC-11", "it rides to the hill");
            bus.BusHome = true;
            Check(Of(bus, out _) == SkierDoing.BusHome, "SC-11", "it rides home");
            Check(R.PlaceOf(SkierDoing.ToStop) == SkierPlace.Stop && R.PlaceOf(SkierDoing.WaitBus) == SkierPlace.Stop && R.PlaceOf(SkierDoing.BusUp) == SkierPlace.None &&
                  R.PlaceOf(SkierDoing.BusHome) == SkierPlace.None, "SC-11", "the stop has a name, a ride has none");
            Check(!R.ShowsTicket(SkierDoing.ToStop) && !R.ShowsTicket(SkierDoing.WaitBus) && !R.ShowsTicket(SkierDoing.BusUp) && R.ShowsTicket(SkierDoing.BusHome), "SC-11",
                  "nothing is paid before the hill");
        }

        private static void Released()
        {
            SkierFacts f = After(100);
            f.InBuilding = true;   // home, or a hospital
            Check(Of(f, out bool over) == SkierDoing.None && over, "SC-3", "in another building: over");
            f = After(100);
            f.Moving = true;       // a shopping trip
            Check(Of(f, out over) == SkierDoing.None && over, "SC-3", "another errand: over");
            f = After(R.AtLodgeFrames + 1);
            f.InBuilding = f.InLodge = true;
            Check(Of(f, out over) == SkierDoing.None && over, "SC-3", "too long in the lodge: over");
            f = After(R.AtLodgeFrames + 1);
            f.Moving = f.HeadsToLodge = true;
            Check(Of(f, out over) == SkierDoing.None && over, "SC-3", "a later trip to the lodge is not from the hill");
            f = After(R.HomeFrames + 1);
            f.Moving = f.GoesHome = true;
            Check(Of(f, out over) == SkierDoing.None && over, "SC-3", "a later trip home is not from the hill");
            f = After(100);
            Check(Of(f, out over) == SkierDoing.None && !over, "SC-3", "neither body nor building: between two of the game's own steps");
        }

        private static void Strangers()
        {
            Check(Of(default, out bool over) == SkierDoing.None && over, "SC-4", "nobody we know");
            Check(Of(new SkierFacts { InBuilding = true }, out over) == SkierDoing.None && over, "SC-4", "at home");
            Check(Of(new SkierFacts { Moving = true, GoesHome = true }, out over) == SkierDoing.None && over, "SC-4", "on the way home from work");
            Check(Of(new SkierFacts { Claimed = true, InBuilding = true }, out over) == SkierDoing.None && over, "SC-4", "a ski day that has not left yet");
        }

        private static void Hold()
        {
            int n = 0;
            while (R.Holds(SkierDoing.None, false, n))
                n++;
            Check(n == R.HoldRefreshes, "SC-5", $"holds {n} refreshes, want {R.HoldRefreshes}");
            Check(!R.Holds(SkierDoing.None, true, 0), "SC-5", "never past the end of the day");
            Check(!R.Holds(SkierDoing.InLine, false, 0), "SC-5", "never over a new state");
        }

        private static void Book()
        {
            var book = new SkierDayBook<int>();
            book.Begin(5u, 1, 90);
            book.Ride(1, 210.5f);
            Lap(book, 1, 31);
            Check(book.TryGet(5u, 1, out SkierDayBook<int>.Entry e) && e.Rides == 1 && e.Whole && !e.Released && e.Lodge == 90, "SC-6", "one ride");
            Check(!e.HasFavorite, "SC-6", "one run is no favorite");
            book.Ride(1, 210.5f);
            Lap(book, 1, 32);
            Lap(book, 1, 31);
            book.TryGet(5u, 1, out e);
            Check(e.HasFavorite && e.Favorite == 31 && e.FavoriteRuns == 2 && Math.Abs(e.VerticalM - 421f) < 0.01f, "SC-6", $"31 twice: {e.Favorite} x {e.FavoriteRuns}, {e.VerticalM} m");
            Lap(book, 1, 32);
            book.TryGet(5u, 1, out e);
            Check(!e.HasFavorite, "SC-6", "two trails with two runs each: none");
            Lap(book, 1, 32);
            book.TryGet(5u, 1, out e);
            Check(e.HasFavorite && e.Favorite == 32 && e.FavoriteRuns == 3, "SC-6", "the third run decides");
            book.Ride(1, 0f);
            book.TryGet(5u, 1, out e);
            Check(e.Rides == 3 && Math.Abs(e.VerticalM - 421f) < 0.01f, "SC-6", "a lift with no known rise counts as a ride");
            book.Ride(1, 150f, sameRide: true);
            book.TryGet(5u, 1, out e);
            Check(e.Rides == 3 && Math.Abs(e.VerticalM - 571f) < 0.01f, "SC-6", "the second half of a ride through a mid station adds its height only");
            Check(book.Ride(2, 100f) == 0f && Math.Abs(book.Ride(1, 0f, sameRide: true) - 571f) < 0.01f, "SC-6", "a ride answers with the vertical of the day so far");
            Lap(book, 2, 31);
            book.Release(2, 7u);
            Check(!book.TryGet(5u, 2, out _) && book.Count == 1, "SC-6", "a person not in the book stays out (a patroller)");
        }

        /// <summary>One lap: the trails in order, 900 m each unless the length is given, then the line.</summary>
        private static void Lap(SkierDayBook<int> book, int who, params int[] runs)
        {
            foreach (int run in runs)
                book.Run(who, run, run == RunOut ? 300f : 900f);
            book.EndLap(who);
        }

        private const int RunOut = 40;

        private static void Laps()
        {
            var book = new SkierDayBook<int>();
            book.Begin(5u, 1, 90);
            Lap(book, 1, 31, RunOut);
            Lap(book, 1, 32, RunOut);
            Lap(book, 1, 31, RunOut);
            Check(book.TryGet(5u, 1, out SkierDayBook<int>.Entry e) && e.HasFavorite && e.Favorite == 31 && e.FavoriteRuns == 2, "SC-10", $"A+Z, B+Z, A+Z: {e.Favorite} x {e.FavoriteRuns}");
            book.Begin(5u, 2, 90);
            for (int i = 0; i < 10; i++)
                Lap(book, 2, 31, RunOut);
            Check(book.TryGet(5u, 2, out e) && e.HasFavorite && e.Favorite == 31 && e.FavoriteRuns == 10, "SC-10", $"A+Z ten times: {e.Favorite} x {e.FavoriteRuns}");
            book.Begin(5u, 3, 90);
            for (int i = 0; i < 2; i++)
            {
                book.Run(3, RunOut, 300f);
                book.Run(3, 31, 900f);
                book.Ride(3, 100f);   // straight onto a chair: the ride ends the lap too
            }
            Check(book.TryGet(5u, 3, out e) && e.HasFavorite && e.Favorite == 31, "SC-10", $"the longest, not the first: {e.Favorite}");
            book.Begin(5u, 4, 90);
            Lap(book, 4, 31);
            book.Run(4, 31, 900f);
            Check(book.TryGet(5u, 4, out e) && !e.HasFavorite, "SC-10", "a lap counts when it is over");
            book.Release(4, 7u);
            Check(book.TryGet(5u, 4, out e) && e.HasFavorite && e.FavoriteRuns == 2, "SC-10", "the last lap ends at the release");
            book.EndLap(4);
            book.Run(4, 32, 0f);
            book.EndLap(4);
            Check(book.TryGet(5u, 4, out e) && e.FavoriteRuns == 2 && !e.Tied, "SC-10", "nothing skied counts nothing");
        }

        private static void BookEdges()
        {
            var book = new SkierDayBook<int>();
            book.Adopt(5u, 1, 90);
            book.Ride(1, 50f);
            Check(book.TryGet(5u, 1, out SkierDayBook<int>.Entry e) && !e.Whole && e.Rides == 1, "SC-7", "found on the hill after a load: not the whole day");
            book.Begin(5u, 2, 90);
            Check(book.TryGet(5u, 2, out e) && e.Whole, "SC-7", "taken in after the load: the whole day");
            Check(book.TryGet(5u, 1, out e) && e.Rides == 1 && !e.Whole, "SC-7", "a door on the day of the load keeps who was found on the hill");
            book.Ride(2, 50f);
            book.Release(2, 40u);
            Check(book.TryGet(5u, 2, out e) && e.Released && e.ReleasedAt == 40u, "SC-7", "released");
            book.Begin(5u, 2, 91);
            Check(!book.TryGet(6u, 2, out e) && !e.Released && e.Rides == 0, "SC-7", "the morning after: nothing of the last day");
            Check(book.TryGet(5u, 2, out e) && !e.Released && e.Rides == 1 && e.Lodge == 91, "SC-7", "a second door on one day goes on with the counts");
            book.End(2);
            Check(!book.TryGet(5u, 2, out _), "SC-7", "hurt: no ski day");
            for (int i = 0; i < SkierDayBook<int>.Cap + 10; i++)
                book.Begin(6u, 1000 + i, 90);
            Check(book.Count == SkierDayBook<int>.Cap, "SC-7", $"a full book: {book.Count}");
            book.Begin(7u, 3, 90);
            Check(book.Count == 1, "SC-7", "a new day starts it again");
            book.Clear();
            Check(book.Count == 0, "SC-7", "a load clears it");
        }

        private static void Tickets()
        {
            Check(R.TicketOf(1, 1, 0, 0, 0) == SkierTicket.Ticket, "SC-8", "a day ticket");
            Check(R.TicketOf(1, 0, 1, 0, 0) == SkierTicket.SeasonPass, "SC-8", "a season pass");
            Check(R.TicketOf(3, 0, 0, 3, 0) == SkierTicket.DestinationPass, "SC-8", "a party on a destination pass");
            Check(R.TicketOf(2, 0, 0, 0, 2) == SkierTicket.ParkEntry, "SC-8", "a park entry fee");
            Check(R.TicketOf(3, 2, 0, 0, 0) == SkierTicket.None, "SC-8", "part of the party could not pay: whose ticket is not known");
            Check(R.TicketOf(1, 0, 0, 0, 0) == SkierTicket.None, "SC-8", "let in free");
            Check(R.TicketOf(0, 0, 0, 0, 0) == SkierTicket.None, "SC-8", "nobody");
        }

        private static void Places()
        {
            foreach (SkierDoing d in (SkierDoing[])Enum.GetValues(typeof(SkierDoing)))
                Check(R.ShowsTicket(d) == (d != SkierDoing.None && d != SkierDoing.ToLodge && d != SkierDoing.ToStop && d != SkierDoing.WaitBus && d != SkierDoing.BusUp), "SC-9", $"{d}: the ticket row");
            foreach (SkierDoing d in (SkierDoing[])Enum.GetValues(typeof(SkierDoing)))
                Check((R.PlaceOf(d) == SkierPlace.None) == (d == SkierDoing.None || d == SkierDoing.Home || d == SkierDoing.BusUp || d == SkierDoing.BusHome), "SC-9", $"{d}: {R.PlaceOf(d)}");
            // the hub's words follow the enum's order (hubText.ts SKIER_DOING_TEXT, test-hub-rules T-r370.1)
            Check(string.Join(" ", Enum.GetNames(typeof(SkierDoing))) ==
                  "None ToLodge AtLodge WalkToLift InLine OnLift Skiing SkiToLift LineDown RideDown WalkToLunch Lunch BackToLodge Home WaitFamily Break Fell ToStop WaitBus BusUp BusHome", "SC-9", "the order of the words");
            Check(string.Join(" ", Enum.GetNames(typeof(SkierTicket))) == "None Ticket SeasonPass DestinationPass ParkEntry", "SC-9", "the order of the tickets");
            Check(R.PlaceOf(SkierDoing.Skiing) == SkierPlace.Trail && R.PlaceOf(SkierDoing.InLine) == SkierPlace.Lift && R.PlaceOf(SkierDoing.WaitFamily) == SkierPlace.Lift && R.PlaceOf(SkierDoing.Lunch) == SkierPlace.Lodge, "SC-9", "the three kinds");
        }
    }
}
