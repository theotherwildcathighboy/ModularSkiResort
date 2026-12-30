// SkierCardRules: what the skier card beside the game's citizen panel says, from facts the systems already hold. A person changes tables
// during a ski day (the rider table, the ski carriers, the released), so one function (Of) reads all of them in one order and the card
// follows the person, not a table. SkierDayBook keeps each guest's rides, vertical and trails of the day.
// Users: SkiRiderSystem.Card.cs (facts, book), SkiResortHubUISystem.SkierCard.cs (the binding skierCard).
// Pure file: System only. Host tests: tests/LiftBatch SkierCardTests (SC-1..SC-11).

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>What the person does now (bindings.ts SKIER_DOING). The words are the hub's.</summary>
    public enum SkierDoing : byte
    {
        None = 0,
        ToLodge = 1,       // on the way to the ski area, not taken in yet
        AtLodge = 2,       // inside its lodge, before the first walk to a lift or after the last run
        WalkToLift = 3,
        InLine = 4,
        OnLift = 5,
        Skiing = 6,        // on a trail
        SkiToLift = 7,     // to a lift with no trail to name: a glide to another lift, or a run down that is not drawn
        LineDown = 8,      // in line at a top, for the ride down
        RideDown = 9,
        WalkToLunch = 10,
        Lunch = 11,
        BackToLodge = 12,  // the day on the snow is over, and it is not inside yet
        Home = 13,
        WaitFamily = 14,   // its day is over, it stands at a lift until its family is there
        Break = 15,        // it stands at the side of a trail for a moment
        Fell = 16,         // it fell there and gets up again
        ToStop = 17,       // on the way to a Ski Bus Stop
        WaitBus = 18,      // it waits for the ski bus, at the stop or at the hill for the way home
        BusUp = 19,        // on the ski bus to the hill
        BusHome = 20,      // on the ski bus home
    }

    /// <summary>What a guest came in on (bindings.ts SKIER_TICKET). None: not known, and the card has no such row.</summary>
    public enum SkierTicket : byte { None = 0, Ticket = 1, SeasonPass = 2, DestinationPass = 3, ParkEntry = 4 }

    /// <summary>What the named place of a doing is (bindings.ts SKIER_PLACE).</summary>
    public enum SkierPlace : byte { None = 0, Trail = 1, Lift = 2, Lodge = 3, Stop = 4 }

    /// <summary>One person as the systems see it now. A default value is a person none of them knows.</summary>
    public struct SkierFacts
    {
        // SkiRiderSystem.m_Riders: in line, on a lift, on a holding spot, at lunch, on a hidden way
        public bool InTable;
        public CustodyState State;
        public bool Ready;       // its hidden way is over (ReadyAt)
        public bool Inside;      // its walk to the line is planned and has not begun: still in the lodge
        public bool RunDown;     // its hidden way is a run down from the top
        public bool Leaving;     // on its way back to the lodge
        public bool Waits;       // in a lift's line for its family, to go home together
        public bool Down;        // on its way down by lift
        public bool AtTable;     // a lunch seat: the walk to lunch is over
        public bool BusRides;    // CustodyState.Bus: it sits in the bus, else it waits for it
        public bool BusHome;     // its day on the hill is over: that bus goes home, else to the hill
        // SkiCarrierSystem.m_States: on a ski carrier
        public bool OnSlope;
        public bool HasRun;      // a trail, else a glide to a lift
        public bool Break;       // it stands at the side of that trail
        public bool Fell;        // because it fell
        public bool Walks;       // a boot walk, to WalkGoal
        public BootWalkGoal WalkGoal;
        // the day book: released, and the citizen's own components from there
        public bool Booked;      // the book holds it
        public bool Released;
        public uint Since;       // frames since the release
        // the citizen's own components
        public bool Claimed;     // it holds a ski day of the ski-day system
        public bool Moving;      // it has a body outside a building
        public bool InBuilding;
        public bool InLodge;     // that building is its lodge
        public bool HeadsToLodge;
        public bool GoesHome;    // the trip's purpose
        public bool ByBus;       // the "lodge" of its claimed day is a Ski Bus Stop: it goes there first
    }

    public static class SkierCardRules
    {
        /// <summary>After the release the card stays this long at most in the lodge, and on the way home: after that nothing says any more
        /// that a trip home comes from the hill (262144 frames a day).</summary>
        public const uint AtLodgeFrames = 262144u / 24u * 6u, HomeFrames = 262144u / 24u * 3u;

        /// <summary>Refreshes the card keeps its last content while the person is between two tables (2 s at a refresh every 15 frames).</summary>
        public const int HoldRefreshes = 8;

        /// <summary>What the person does. <paramref name="over"/>: the ski day is over (or never was), so the card goes at once. None and not
        /// over: between two tables, the card holds (Holds).</summary>
        public static SkierDoing Of(in SkierFacts f, out bool over)
        {
            over = false;
            if (f.InTable)
                return OfRider(f);
            if (f.OnSlope)
                return OfSlope(f);
            if (f.Booked && f.Released)
                return OfReleased(f, out over);
            if (f.Claimed)
            {
                if (f.InLodge)
                    return f.ByBus ? SkierDoing.WaitBus : SkierDoing.AtLodge;
                if (f.Moving)
                    return f.ByBus ? SkierDoing.ToStop : SkierDoing.ToLodge;
                over = f.InBuilding;   // it has not left yet
                return SkierDoing.None;
            }
            over = !f.Booked;
            return SkierDoing.None;
        }

        private static SkierDoing OfRider(in SkierFacts f)
        {
            switch (f.State)
            {
                case CustodyState.Chair:
                    return f.Down ? SkierDoing.RideDown : SkierDoing.OnLift;
                case CustodyState.Holding:
                    return SkierDoing.InLine;   // off a rebuilt lift: the hub counts it in line too
                case CustodyState.DeckSeat:
                    return f.AtTable ? SkierDoing.Lunch : SkierDoing.WalkToLunch;
                case CustodyState.Bus:
                    return !f.BusRides ? SkierDoing.WaitBus : f.BusHome ? SkierDoing.BusHome : SkierDoing.BusUp;
                case CustodyState.Line:
                    if (f.Leaving)
                        return SkierDoing.BackToLodge;
                    if (f.Waits)
                        return SkierDoing.WaitFamily;
                    if (f.Down)
                        return SkierDoing.LineDown;
                    if (f.Ready)
                        return SkierDoing.InLine;
                    return f.RunDown ? SkierDoing.SkiToLift : f.Inside ? SkierDoing.AtLodge : SkierDoing.WalkToLift;
                default:
                    return SkierDoing.None;   // SkiCarrier: a table entry made for the release itself
            }
        }

        private static SkierDoing OfSlope(in SkierFacts f)
        {
            if (!f.Walks)
                return !f.HasRun ? SkierDoing.SkiToLift : f.Fell ? SkierDoing.Fell : f.Break ? SkierDoing.Break : SkierDoing.Skiing;
            return f.WalkGoal == BootWalkGoal.Home ? SkierDoing.BackToLodge
                 : f.WalkGoal == BootWalkGoal.Lunch ? SkierDoing.WalkToLunch : SkierDoing.WalkToLift;
        }

        private static SkierDoing OfReleased(in SkierFacts f, out bool over)
        {
            over = false;
            if (f.InLodge && f.Since <= AtLodgeFrames)
                return SkierDoing.AtLodge;
            if (f.Moving && f.HeadsToLodge && f.Since <= AtLodgeFrames)
                return SkierDoing.BackToLodge;
            if (f.Moving && f.GoesHome && f.Since <= HomeFrames)
                return SkierDoing.Home;
            over = f.Moving || f.InBuilding;   // home, or on another errand
            return SkierDoing.None;
        }

        /// <summary>What a party of <paramref name="people"/> came in on, from its booked result at the gate. None when it did not all come in
        /// the same way (part of it could not pay) or came in free.</summary>
        public static SkierTicket TicketOf(int people, int paid, int passHolders, int destinationPaid, int covered) =>
            people <= 0 ? SkierTicket.None
            : passHolders == people ? SkierTicket.SeasonPass
            : destinationPaid == people ? SkierTicket.DestinationPass
            : covered == people ? SkierTicket.ParkEntry
            : paid == people ? SkierTicket.Ticket : SkierTicket.None;

        /// <summary>The ticket row: from the lodge on. On the way there nothing is paid yet. At a bus stop it is not known which way the person goes.</summary>
        public static bool ShowsTicket(SkierDoing doing) =>
            doing != SkierDoing.None && doing != SkierDoing.ToLodge && doing != SkierDoing.ToStop && doing != SkierDoing.WaitBus && doing != SkierDoing.BusUp;

        /// <summary>A refresh found nothing: the last content stays while the day is not over and fewer than HoldRefreshes went by.</summary>
        public static bool Holds(SkierDoing now, bool over, int missed) => now == SkierDoing.None && !over && missed < HoldRefreshes;

        public static SkierPlace PlaceOf(SkierDoing doing)
        {
            switch (doing)
            {
                case SkierDoing.Skiing:
                case SkierDoing.Break:
                case SkierDoing.Fell:
                    return SkierPlace.Trail;
                case SkierDoing.WalkToLift:
                case SkierDoing.InLine:
                case SkierDoing.OnLift:
                case SkierDoing.SkiToLift:
                case SkierDoing.LineDown:
                case SkierDoing.RideDown:
                case SkierDoing.WaitFamily:
                    return SkierPlace.Lift;
                case SkierDoing.ToLodge:
                case SkierDoing.AtLodge:
                case SkierDoing.WalkToLunch:
                case SkierDoing.Lunch:
                case SkierDoing.BackToLodge:
                    return SkierPlace.Lodge;
                case SkierDoing.ToStop:
                case SkierDoing.WaitBus:
                    return SkierPlace.Stop;
                default:
                    return SkierPlace.None;
            }
        }
    }

    /// <summary>The ski day of every guest taken in at a lodge door, by person: the lift rides, their vertical, the trail skied most, and the
    /// release. A lap counts for one trail, the longest it skied, so a run-out that many trails share does not win. Written at events only (a
    /// door, a lift top, the end of a trail, a line, a release). Memory only: a load starts every person on the hill again, with Whole
    /// false. Another day's entries are never read, and the first guest of a new day clears them.</summary>
    public sealed class SkierDayBook<T> where T : struct, IEquatable<T>
    {
        public const int Cap = 50000;

        public struct Entry
        {
            public T Lodge;
            public int Rides;
            public float VerticalM;
            public bool Whole;       // booked at the door: the counts are the whole day
            public bool Released;
            public uint ReleasedAt;
            public T Favorite;
            public int FavoriteRuns;
            public bool Tied;        // another trail has as many runs
            internal T LapRun;       // the longest trail of the lap it skis now, 0 m = none yet
            internal float LapM;

            /// <summary>One trail was skied more than every other, and at least twice.</summary>
            public bool HasFavorite => FavoriteRuns >= 2 && !Tied;
        }

        private readonly Dictionary<T, Entry> m_Days = new Dictionary<T, Entry>();
        private readonly Dictionary<(T Who, T Run), int> m_Runs = new Dictionary<(T Who, T Run), int>();
        private uint m_Day = uint.MaxValue;

        public int Count => m_Days.Count;

        public void Clear()
        {
            m_Days.Clear();
            m_Runs.Clear();
            m_Day = uint.MaxValue;
        }

        /// <summary>Taken in at the door of <paramref name="lodge"/>. A second time on one day goes on with the same counts.</summary>
        public void Begin(uint day, T who, T lodge) => Open(day, who, lodge, true);

        /// <summary>Found on the hill after a load.</summary>
        public void Adopt(uint day, T who, T lodge) => Open(day, who, lodge, false);

        private void Open(uint day, T who, T lodge, bool whole)
        {
            if (day != m_Day)
            {
                Clear();
                m_Day = day;
            }
            if (!m_Days.TryGetValue(who, out Entry e))
            {
                if (m_Days.Count >= Cap)
                    return;   // no entry: the card shows no counts
                e = new Entry { Whole = whole };
            }
            e.Lodge = lodge;
            e.Released = false;
            m_Days[who] = e;
        }

        /// <summary>Off the top of a lift that rises <paramref name="riseM"/>. <paramref name="sameRide"/>: the second lift of a ride through a mid
        /// station, on the same seat. It adds the height, not a ride. Returns the vertical of its day, 0 without an entry.</summary>
        public float Ride(T who, float riseM, bool sameRide = false)
        {
            if (!m_Days.TryGetValue(who, out Entry e))
                return 0f;
            CloseLap(who, ref e);
            if (!sameRide)
                e.Rides++;
            if (riseM > 0f)
                e.VerticalM += riseM;
            m_Days[who] = e;
            return e.VerticalM;
        }

        /// <summary>Skied <paramref name="meters"/> of a trail, to its end or to where it left it.</summary>
        public void Run(T who, T run, float meters)
        {
            if (!(meters > 0f) || !m_Days.TryGetValue(who, out Entry e) || meters <= e.LapM)
                return;
            e.LapRun = run;
            e.LapM = meters;
            m_Days[who] = e;
        }

        /// <summary>The lap is over: in line, or out of our hands. Its longest trail counts once.</summary>
        public void EndLap(T who)
        {
            if (!m_Days.TryGetValue(who, out Entry e) || !(e.LapM > 0f))
                return;
            CloseLap(who, ref e);
            m_Days[who] = e;
        }

        private void CloseLap(T who, ref Entry e)
        {
            if (!(e.LapM > 0f))
                return;
            T run = e.LapRun;
            e.LapM = 0f;
            m_Runs.TryGetValue((who, run), out int n);
            m_Runs[(who, run)] = ++n;
            if (n > e.FavoriteRuns)
            {
                e.Favorite = run;
                e.FavoriteRuns = n;
                e.Tied = false;
            }
            else if (n == e.FavoriteRuns)
                e.Tied = true;
        }

        /// <summary>Out of our hands: it stands at its lodge or where its run ended.</summary>
        public void Release(T who, uint now)
        {
            if (!m_Days.TryGetValue(who, out Entry e))
                return;
            CloseLap(who, ref e);
            e.Released = true;
            e.ReleasedAt = now;
            m_Days[who] = e;
        }

        /// <summary>The ski day is over at once (hurt): the card goes.</summary>
        public void End(T who) => m_Days.Remove(who);

        /// <summary>This day's entry of a person. False: none, or the book still holds another day.</summary>
        public bool TryGet(uint day, T who, out Entry e)
        {
            e = default;
            return day == m_Day && m_Days.TryGetValue(who, out e);
        }
    }
}
