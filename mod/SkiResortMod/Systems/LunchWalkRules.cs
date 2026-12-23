// LunchWalkRules: the pure rules of the visible walk to lunch. A guest that goes from its lift's line to a lunch at a base lodge walks the
// boot route (BootWalkRules) from the corral to the lodge door and sits down there. Gate decides the start, AtDoor the end, LunchWalkBook
// holds the walkers' seats and counts the walks for the log. Any refusal is the hidden walk: the same lunch, not drawn.
// Users: SkiRiderSystem.LunchWalk.cs (custody), SkiCarrierSystem.BootWalk.cs (the walk).
// Pure file: System only. Host tests: tests/LiftBatch LunchWalkTests (LK-1..LK-5).

using System;
using System.Collections.Generic;
using System.Text;

namespace SkiResortMod.Systems
{
    /// <summary>What happens to a guest whose walk to lunch is over (LunchWalkRules.AtDoor).</summary>
    public enum LunchDoor : byte
    {
        Seat = 0,     // it sits down: today's lunch from here on
        GiveUp = 1,   // no lunch: its seat is free, it goes on as after a lunch (the line, another line or home)
    }

    public static class LunchWalkRules
    {
        /// <summary>The routes between the lift bases and their lunch lodges are asked for from this minute (30 minutes before the first
        /// lunch), one pair per line pass, so they are built when the first guest goes.</summary>
        public const int WarmFromMinute = SkiLunchRules.HungryFromMinute - 30;

        public static bool WarmsRoutes(int minuteOfDay) => minuteOfDay >= WarmFromMinute && minuteOfDay <= SkiLunchRules.LastStartMinute;

        /// <summary>The start gate: the way home's gate (BootWalkRules.HomeGate) with the walk to lunch as the hidden walk. The budget is the
        /// straight walk's frames, or the route's when that is longer (BootWalkRules.HiddenFor). The lunch keeps its end, so a walk that
        /// leaves less than MinJoinFrames of <paramref name="lunchFrames"/> (from now to the end) at the table is Late.</summary>
        public static HomeRefuse Gate(bool hooks, bool lodgeStands, bool inLine, bool hidden, float routeM, uint straight, uint lunchFrames,
                                      out uint budget)
        {
            budget = BootWalkRules.HiddenFor(straight, routeM);
            HomeRefuse why = BootWalkRules.HomeGate(hooks, true, lodgeStands, inLine, hidden, routeM, budget);
            if (why != HomeRefuse.None)
                return why;
            return BootWalkRules.LatestFrame(0u, budget) + SkiLunchRules.MinJoinFrames > lunchFrames ? HomeRefuse.Late : HomeRefuse.None;
        }

        /// <summary>The walk is over (at the door, or its lodge or lift base is gone): the guest sits down while the lunch break is on, the
        /// lodge stands, and neither its lunch nor its day is over.</summary>
        public static LunchDoor AtDoor(bool lunchOn, bool lodgeStands, uint now, uint end, uint deadline) =>
            lunchOn && lodgeStands && !SkiLunchRules.AtOrAfter(now, end) && !SkiLunchRules.AtOrAfter(now, deadline) ? LunchDoor.Seat : LunchDoor.GiveUp;
    }

    /// <summary>The guests walking to lunch now, each with the seat it holds at its lodge, and the load's walk counters. The seats taken at a
    /// lodge are a kept count (At), never a scan. Memory only.</summary>
    public sealed class LunchWalkBook<TBody, TLodge> where TBody : struct, IEquatable<TBody> where TLodge : struct, IEquatable<TLodge>
    {
        private struct Walk
        {
            public TBody Citizen;
            public TLodge Lodge;
        }

        private readonly Dictionary<TBody, Walk> m_Walks = new Dictionary<TBody, Walk>();
        private readonly Dictionary<TLodge, int> m_Seats = new Dictionary<TLodge, int>();

        /// <summary>Base lunches that asked for a walk = Seen + the refusals. Seen = Arrived + GivenUp + Count.</summary>
        public int Asked { get; private set; }
        public int Seen { get; private set; }
        public int Arrived { get; private set; }
        public int GivenUp { get; private set; }
        public int Far { get; private set; }
        public int Capped { get; private set; }
        public int NoRoute { get; private set; }
        public int TooLong { get; private set; }
        public int InLongLine { get; private set; }
        public int Other { get; private set; }

        public int Count => m_Walks.Count;

        public void Clear()
        {
            m_Walks.Clear();
            m_Seats.Clear();
            Asked = Seen = Arrived = GivenUp = Far = Capped = NoRoute = TooLong = InLongLine = Other = 0;
        }

        /// <summary>The seats the walkers to this lodge hold.</summary>
        public int At(TLodge lodge) => m_Seats.TryGetValue(lodge, out int n) ? n : 0;

        public void Ask() => Asked++;

        /// <summary>The start gate refused (LunchWalkRules.Gate).</summary>
        public void Refuse(HomeRefuse why)
        {
            if (why == HomeRefuse.NoRoute) NoRoute++;
            else if (why == HomeRefuse.Late) TooLong++;
            else if (why == HomeRefuse.Hidden) InLongLine++;
            else Other++;
        }

        /// <summary>The carrier side refused the start (its caps, the camera, the route, the time).</summary>
        public void Refuse(WalkRefuse why)
        {
            if (why == WalkRefuse.Far) Far++;
            else if (why == WalkRefuse.Cap || why == WalkRefuse.PassCap) Capped++;
            else if (why == WalkRefuse.NoRoute) NoRoute++;
            else if (why == WalkRefuse.Timing) TooLong++;
            else Other++;
        }

        /// <summary>A guest walks: it holds one seat at its lodge until End.</summary>
        public void Start(TBody body, TBody citizen, TLodge lodge)
        {
            if (m_Walks.ContainsKey(body))
                return;
            m_Walks[body] = new Walk { Citizen = citizen, Lodge = lodge };
            m_Seats[lodge] = At(lodge) + 1;
            Seen++;
        }

        /// <summary>The walk is over, the held seat is free (an arrived guest now sits on it). False when it was no walker.</summary>
        public bool End(TBody body, bool arrived, out TBody citizen)
        {
            bool walked = m_Walks.TryGetValue(body, out Walk w);
            citizen = w.Citizen;
            if (!walked)
                return false;
            m_Walks.Remove(body);
            int left = At(w.Lodge) - 1;
            if (left > 0)
                m_Seats[w.Lodge] = left;
            else
                m_Seats.Remove(w.Lodge);
            if (arrived)
                Arrived++;
            else
                GivenUp++;
            return true;
        }

        /// <summary>The walkers that <paramref name="walks"/> no longer knows (released or gone on the way).</summary>
        public void CopyLost(Func<TBody, bool> walks, List<TBody> into)
        {
            into.Clear();
            foreach (TBody b in m_Walks.Keys)
                if (!walks(b))
                    into.Add(b);
        }

        /// <summary>The log phrase, "" before the first ask. Asked, seen and arrived always, the rest when nonzero.</summary>
        public string Text()
        {
            if (Asked == 0)
                return string.Empty;
            var sb = new StringBuilder(160);
            sb.Append("lunch walks: ").Append(Asked).Append(" asked, ").Append(Seen).Append(" seen, ").Append(Arrived).Append(" arrived");
            Part(sb, GivenUp, "given up");
            Part(sb, Count, "on the way");
            Part(sb, Far, "too far from the camera");
            Part(sb, Capped, "past a cap");
            Part(sb, NoRoute, "without a route");
            Part(sb, TooLong, "too long");
            Part(sb, InLongLine, "hidden in a long line");
            Part(sb, Other, "not in a line or walks off");
            return sb.ToString();
        }

        private static void Part(StringBuilder sb, int n, string what)
        {
            if (n > 0)
                sb.Append(", ").Append(n).Append(' ').Append(what);
        }

        public string Json() =>
            $"\"lunchWalkAsked\":{Asked},\"lunchWalkSeen\":{Seen},\"lunchWalkArrived\":{Arrived},\"lunchWalkGivenUp\":{GivenUp},\"lunchWalkNow\":{Count}," +
            $"\"lunchWalkFar\":{Far},\"lunchWalkCap\":{Capped},\"lunchWalkNoRoute\":{NoRoute},\"lunchWalkTooLong\":{TooLong}," +
            $"\"lunchWalkLongLine\":{InLongLine},\"lunchWalkOther\":{Other},";
    }
}
