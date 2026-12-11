// Pure rules of the skier lunch break (1.1 T351a, docs/research/1.1/T351-DESIGN.md, owner calls 1-8 of DECISIONS 797).
// Around midday a day skier in custody that reaches a lift station (a top unload, or its arrival in a base's line) may go to a lodge
// linked to that station. It sits hidden on the lodge's lunch seat (SkiCustodyVehicle kind 7, the DeckSeat row of the custody matrix),
// and SkiDayLunchShareSystem lists its citizen in the lodge's LocationVisitor buffer while it eats. After the stay it skis off the top or
// walks back into the base's line. SkiRiderSystem.Lunch.cs applies these rules; SkiDayLunchShareSystem applies LunchBufferRule.
//   link     Links: an own lodge (known tier, not a depot, not merged) within LinkM (xz) of a lift station of the same ski area, at most
//            ClimbM above it (skiers do not climb in boots; a lodge below is fine).
//   timing   IsTaker (775 permille of the custody day skiers, r14; 600 for the clock outside custody; stable per citizen or party and day), HungryMinute (a triangular draw 11:15-13:15,
//            mode 12:15), LastStartMinute 13:45, StayFrames (30-50 game minutes; r14: shorter when late), MayLunch (the day guard: the lunch and one ride
//            end by the deadline), once a day. r12: HungryAt / LeadMinutes start a lunch at the decision point nearest the hungry
//            minute (half the gap to the rider's next decision point early at most), not the first one after it (LiftBatch LT-1..LT-4).
//            r12/lunch2: HoldForAsk: a ready rider in a base's line boards only after its decision ran (LU-14, LT-6).
//            r14/lunch3: NotTooLate / LateStayMinutes: a lunch starts at most LateMinutes after the hungry minute, and a late lunch ends
//            when its own slot (the hungry minute + the stay) ends, at least LateStayMinMinutes (LU-15, LT-7). TakerPermille 600 -> 775
//            brings the lunches a day back to main's count (LT-7).
//   seats    HasRoom: a lunch starts only when the lodge has a seat for the whole party (the others inside at the last job pass + our
//            lunchers + the seats a party memo still holds). PickLodge: the nearest linked lodge with room, ties by entity index. r12:
//            PickLodgeBySeats: among the lodges with room in reach (at most ReachExtraM farther than the nearest), the nearest on half
//            the draws, else one weighted by free seats; stable per skier or party and day (PickDraw); one in reach = PickLodge (LU-13, LT-5).
//   party    one decision per party (its key's hash); the memo holds MemoFrames; a member joins with the same end (JoinMemo).
//   end      EndRoute: ski off the top, back into the base's line, another lift's line, home, or a release (not a day rider).
//   off      Gate: off (the Options switch, or an exception) ends every lunch, holds no memo and decides nothing (T350-OFF pattern).
//   buffer   LunchBufferRule.Classify: one rule per LocationVisitor entry of our lodges (design section 5.1).
//   tally    r52 LunchWindowTally (diagnostics only): the day skiers in custody while lunch could start, the lunch rate's denominator
//            in the hourly "Riders [day]" line and the rider read (LiftBatch LU-16). r102: CustodyDaySkiers counts the day skiers on runs
//            too; MissKindAfterWindow splits "missed" (asked inside the window) from "arrived after lunch" and "too late" (LU-18).
//   deck     r102 PickDeckSeat / DeckHolds / SitPoseOf: a luncher sits visibly on a free seat of the lodge's own seat props, a family at
//            one table where its seats allow, seats no vanilla visitor can reach first; a full deck leaves it inside (LU-17).
//            r106 ReseatPick: a luncher whose seat prop vanilla replaced takes the successor prop's nearest open seat (LiftBatch LU106).
// Pure file: System and Unity.Mathematics only (LiftBatch LunchTests LU-1..LU-8 and ResortBatch LunchBufferTests link it).
// r102 (the r101 warm review): the list parameters are List<>, not IReadOnlyList<>: the warm walk follows direct call tokens only, so
// get_Count / get_Item reached through the interface compiled at the first lunch decision (~0.5 ms); on List<> they are warmed.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Where a lunch ends (EndRoute).</summary>
    public enum LunchEndRoute : byte
    {
        SkiOff = 0,     // a top lodge: to the ski-out point, then the top handoff (a ski carrier), else the hidden lap
        BaseLine = 1,   // a base lodge: into that base's line after the walk back
        OtherLine = 2,  // the linked lift is gone, closed or out of its hours: the line of the nearest open lift after the walk
        Home = 3,       // past the deadline, the party leaves, or no lift takes riders: the way home (released at the home lodge)
        Release = 4,    // not a day rider (an adopted stray): released at the lift's base walk lanes
    }

    /// <summary>What the lunch job does with one LocationVisitor entry of our lodges (LunchBufferRule.Classify).</summary>
    public enum LunchBufferAct : byte
    {
        KeepLunch = 0,      // a skier at lunch here (in custody, on the lunch seat)
        KeepSkier = 1,      // a claimed skier really inside (outside custody): its lunch clock (on) or the 1.0.5 flat share (off) keeps it
        KeepTown = 2,       // a town visitor: vanilla's
        RemoveSkier = 3,    // a claimed skier inside that is not at lunch (on) or not in the 1.0.5 share (off)
        RemoveStale = 4,    // (on only) a foreign entry by vanilla's own rule: the citizen is gone, or inside another building
        RemoveEnded = 5,    // (critique M2/M3) an entry the mod made whose lunch is over (both modes): the mod removes its own entries
    }

    /// <summary>One member of a party at a lunch decision (SkiLunchRules.PartySeats, critique H1).</summary>
    public struct LunchMemberIn
    {
        public bool InCustody;   // in the custody table or on a ski carrier of ours
        public bool Lunched;     // lunched today, or at lunch now
        public bool GoingHome;   // Leaving or HomeWait
        public bool CanCome;     // can reach this decision's lodge with the party: at this station, on this lift's carriers, or near

        public LunchMemberIn(bool inCustody, bool lunched, bool goingHome, bool canCome)
        {
            InCustody = inCustody;
            Lunched = lunched;
            GoingHome = goingHome;
            CanCome = canCome;
        }
    }

    /// <summary>One lodge as the link rule sees it.</summary>
    public struct LunchLodgeIn
    {
        public float3 Pos;
        public int Area;       // the ski area (its sign's index); < 0 = not known
        public bool Eligible;  // a known tier, not a depot, not merged
        public int Key;        // its entity index (ties)

        public LunchLodgeIn(float3 pos, int area, bool eligible, int key)
        {
            Pos = pos;
            Area = area;
            Eligible = eligible;
            Key = key;
        }
    }

    /// <summary>One lift station (base or top) as the link rule sees it.</summary>
    public struct LunchStationIn
    {
        public float3 Pos;
        public int Area;       // < 0 = not known

        public LunchStationIn(float3 pos, int area)
        {
            Pos = pos;
            Area = area;
        }
    }

    /// <summary>One link: lodge index, station index, the flat distance.</summary>
    public struct LunchLink
    {
        public int Lodge, Station;
        public float DistM;

        public LunchLink(int lodge, int station, float distM)
        {
            Lodge = lodge;
            Station = station;
            DistM = distM;
        }
    }

    /// <summary>A linked lodge seen from one station at a decision (PickLodge).</summary>
    public struct LunchCandidate
    {
        public int Key;        // the lodge's entity index (ties)
        public float DistM;
        public int Seats;      // the lodge's seats (vanilla capacity); <= 0 = not known: no lunch there
        public int Others;     // people inside at the last job pass that are not our lunch skiers (town visitors, clock skiers)
        public int Ours;       // our lunch skiers there now (walking in or eating)
        public int Reserved;   // seats a party memo still holds there

        public LunchCandidate(int key, float distM, int seats, int others, int ours, int reserved)
        {
            Key = key;
            DistM = distM;
            Seats = seats;
            Others = others;
            Ours = ours;
            Reserved = reserved;
        }
    }

    public static class SkiLunchRules
    {
        /// <summary>A lodge links to a lift station within this flat distance (meters; about 2 minutes on foot; owner call 2).</summary>
        public const float LinkM = 200f;

        /// <summary>A lodge links only when it stands at most this much above the station (meters; owner call 2).</summary>
        public const float ClimbM = 25f;

        /// <summary>The share of custody day skiers that want lunch (permille; owner call 3: 600). r14/lunch3: 775. NotTooLate makes
        /// about a quarter of the takers skip lunch on a big mountain; the larger share brings the lunches a day back to main's count
        /// (LiftBatch LT-7: the real Corwen table at 400 skiers, at least 95 %). ClockAtLunch keeps ClockTakerPermille.</summary>
        public const int TakerPermille = 775;

        /// <summary>r14/lunch3: the taker share of the lunch clock of a claimed skier outside custody (ClockAtLunch): owner call 3's 600.
        /// The clock has no late start, so it loses no lunch to NotTooLate and keeps main's share. Its takers are a subset of the
        /// custody takers (the same hash, a lower bound).</summary>
        public const int ClockTakerPermille = 600;

        /// <summary>The hungry window: a triangular draw from HungryFromMinute to HungryToMinute, mode in the middle (11:15, 13:15, 12:15).</summary>
        public const int HungryFromMinute = 11 * 60 + 15, HungryToMinute = 13 * 60 + 15;

        /// <summary>No lunch starts after 13:45: a skier that found no seat by then skips lunch.</summary>
        public const int LastStartMinute = 13 * 60 + 45;

        /// <summary>r44 lunch spend: a lunch on the hill can still start today (minute of the day at most LastStartMinute). While it is open an
        /// arriving guest owes the lunch part of the lodge spend; once it closes the owed lunches book at the arrival lodge.</summary>
        public static bool LunchWindowOpen(int minuteOfDay) => minuteOfDay <= LastStartMinute;

        /// <summary>The stay: 30 to 50 game minutes (stable per hash).</summary>
        public const int StayMinMinutes = 30, StayMaxMinutes = 50;

        /// <summary>Simulation frames per game minute (262,144 a day, TimeSystem.kTicksPerDay).</summary>
        public const double FramesPerMinute = 262144.0 / 1440.0;

        /// <summary>Every custody state needs an end: a lunch rider still seated after this long (two game hours) takes the end path.</summary>
        public const uint LunchMaxFrames = 21846u;

        /// <summary>A party's lunch decision holds for its other members this long (= SkiPartyRules.CacheFrames; LiftBatch LU-7 pins it).</summary>
        public const uint MemoFrames = 4096u;

        /// <summary>A member that would sit less than this before the party's end frame does not join (ten game minutes).</summary>
        public const uint MinJoinFrames = 1820u;

        /// <summary>A top lunch ends at a ski-out point this far from the top station toward the lodge (meters), so the glide onto the run
        /// stays short (design risk R4).</summary>
        public const float SkiOutM = 15f;

        /// <summary>Walking pace (m/s, SkiLiftDayRules.WalkMps) and simulation frames per second, mirrored so this file stays pure.</summary>
        public const float WalkMps = 1.67f;
        public const int FramesPerSecond = 60;

        private const uint SaltTaker = 0x51A7u, SaltHungry1 = 0x4B1Du, SaltHungry2 = 0x77E3u, SaltStay = 0x2C91u, SaltPick = 0x6E35u;

        /// <summary>Wrap-safe a >= b (uint simulation frames).</summary>
        public static bool AtOrAfter(uint a, uint b) => (int)(a - b) >= 0;

        /// <summary>The hidden walk of <paramref name="distanceM"/> meters in simulation frames (SkiLiftDayRules.WalkFrames).</summary>
        public static uint WalkFrames(float distanceM) =>
            distanceM <= 0f || float.IsNaN(distanceM) ? 0u : (uint)math.ceil(distanceM / WalkMps * FramesPerSecond);

        // ------------------------------------------------------------ timing

        /// <summary>The stable hash of one skier (citizen index and version) or one party (its key, version -1) on one day. math.hash of an
        /// int4 is a linear sum (no avalanche), so two salts of one skier differed by a constant and the two hungry draws moved together
        /// (LiftBatch LU-1 caught a flat "triangle"); the murmur3 finalizer mixes it.</summary>
        public static uint Hash(int index, int version, int day, uint salt)
        {
            uint h = math.hash(new int4(index, version, day, (int)salt));
            h ^= h >> 16;
            h = unchecked(h * 0x85EBCA6Bu);
            h ^= h >> 13;
            h = unchecked(h * 0xC2B2AE35u);
            h ^= h >> 16;
            return h;
        }

        /// <summary>This skier (or party) takes lunch today: hash mod 1000 below TakerPermille.</summary>
        public static bool IsTaker(int index, int version, int day) => IsTaker(index, version, day, TakerPermille);

        /// <summary>IsTaker with another share (the sim compares shares, LiftBatch LT-7).</summary>
        public static bool IsTaker(int index, int version, int day, int permille) =>
            Hash(index, version, day, SaltTaker) % 1000u < (uint)math.clamp(permille, 0, 1000);

        /// <summary>The minute of the day this skier (or party) gets hungry: the sum of two uniform draws over the window, so a triangle
        /// from HungryFromMinute to HungryToMinute with its mode in the middle.</summary>
        public static int HungryMinute(int index, int version, int day)
        {
            int half = (HungryToMinute - HungryFromMinute) / 2;   // 60
            uint a = Hash(index, version, day, SaltHungry1) % (uint)(half + 1);
            uint b = Hash(index, version, day, SaltHungry2) % (uint)(half + 1);
            return HungryFromMinute + (int)a + (int)b;
        }

        /// <summary>The stay in game minutes (StayMinMinutes..StayMaxMinutes), stable per hash.</summary>
        public static int StayMinutes(int index, int version, int day) =>
            StayMinMinutes + (int)(Hash(index, version, day, SaltStay) % (uint)(StayMaxMinutes - StayMinMinutes + 1));

        /// <summary>A stay in simulation frames (30 min = 5,461, 50 min = 9,102).</summary>
        public static uint StayFrames(int stayMinutes) => (uint)math.round(stayMinutes * FramesPerMinute);

        /// <summary>r12 (test slot 6 finding 1): the most a lunch may start before the hungry minute (game minutes). Half of a 3-hour ride.</summary>
        public const int MaxLeadMinutes = 90;

        /// <summary>r12: how early a decision point may start a lunch: half the time until this rider's next decision point
        /// (<paramref name="gapFrames"/>: at a base line arrival the ride up, at a top unload the run down), at most MaxLeadMinutes.
        /// Why: a lift ride takes game hours on a big mountain (Gully, 1,284 m of fixed grip: 2.8 game hours), so the next decision point
        /// can be hours away. "The first decision point after the hungry minute" then starts lunches late and skips takers whose next point
        /// falls after LastStartMinute (LiftBatch LT-1). The point nearest the hungry minute keeps the draw's peak (LT-2). A short lift
        /// gives a lead of a few minutes, so a compact resort is unchanged (LT-3).</summary>
        public static int LeadMinutes(uint gapFrames) =>
            (int)math.min(MaxLeadMinutes, math.floor(gapFrames / FramesPerMinute / 2.0));

        /// <summary>The lunch window at a decision point: not before HungryFromMinute, not after LastStartMinute, and the hungry minute at
        /// most <paramref name="leadMinutes"/> ahead (r12: the decision point nearest the hungry minute; lead 0 = the hungry minute passed).</summary>
        public static bool HungryAt(int minuteOfDay, int hungryMinute, int leadMinutes) =>
            minuteOfDay >= HungryFromMinute && minuteOfDay <= LastStartMinute && minuteOfDay + math.max(0, leadMinutes) >= hungryMinute;

        /// <summary>r14/lunch3: the most a lunch may start after the hungry minute (game minutes). See NotTooLate.</summary>
        public const int LateMinutes = 45;

        /// <summary>r14/lunch3: the shortest stay of a late lunch (game minutes). See LateStayMinutes.</summary>
        public const int LateStayMinMinutes = 15;

        /// <summary>r14/lunch3 (test slot 8: the busiest lunch hour was 13:30-14:30, the bar 11:45-13:15): a lunch starts at most
        /// <paramref name="lateMinutes"/> after the hungry minute; a taker that reaches no lodge by then skips lunch (it had a snack on the
        /// chair). Why: on a big lift most riders are on a chair or a long run at their hungry minute (the Gully ride is 2.9 game hours, the
        /// runs off its top 1-2 game hours), so the first point they reach can be hours late: after a load the chairs' riders come off at
        /// the top or ride down to the base at any time up to 13:45, and new arrivals reach a base line in the afternoon. Those late
        /// starts, each with a 30-50 minute stay, moved the busiest hour past 13:00 (LiftBatch LT-7). The lead rule (HungryAt) cannot help:
        /// no earlier point exists for these riders.</summary>
        public static bool NotTooLate(int minuteOfDay, int hungryMinute, int lateMinutes = LateMinutes) =>
            minuteOfDay <= hungryMinute + math.max(0, lateMinutes);

        /// <summary>r14/lunch3: the stay of a lunch that starts at <paramref name="minuteOfDay"/>. On time or early: the skier's own stay.
        /// Late: the lunch ends when it would have ended had the skier sat down at its hungry minute (its own lunch slot), at least
        /// LateStayMinMinutes. Why: the late lunches that still start overlap the next skiers' lunches for their whole stay; ending them
        /// with their slot keeps the busiest hour on the hungry draw's peak and keeps every lunch (LiftBatch LT-7).</summary>
        public static int LateStayMinutes(int minuteOfDay, int hungryMinute, int stayMinutes) =>
            minuteOfDay <= hungryMinute ? stayMinutes : math.max(LateStayMinMinutes, math.min(stayMinutes, hungryMinute + stayMinutes - minuteOfDay));

        /// <summary>r12/lunch2: the most a ready rider waits in a base's line for its lunch decision (simulation frames, 5.6 game minutes,
        /// 17 s at 1x). The line pass runs every 16 render frames, so the wait is one pass; the cap only bounds a pass that ran out of budget.</summary>
        public const uint AskHoldFrames = 1024u;

        /// <summary>r12/lunch2 (test slot 7: all 9 lunches at the Mid lodge, none at the base lodges in reach of every base station): a day
        /// rider ready in a base's line boards only after the line pass asked its lunch decision for this arrival. Why: the board pass
        /// (every 8 render frames, first in the frame) boards a ready rider whenever a carrier with a free seat is in the 14 m station
        /// circle, and the line pass that asks (every 16 render frames, after it) then finds the rider on the chair. A fixed grip (9.5 m
        /// chair spacing) always has one there, so a base arrival was almost never a decision point and every lunch went to a top's lodge
        /// (LiftBatch LT-6). Held: <paramref name="mayAsk"/> (the lunch break on and the line pass running), the lunch window (11:15-13:45),
        /// a taker that has not lunched today and was not asked at this arrival, for at most AskHoldFrames after it was ready.</summary>
        public static bool HoldForAsk(bool mayAsk, int minuteOfDay, bool askedThisArrival, bool lunchedToday, bool taker, uint now, uint readyAt) =>
            mayAsk && taker && !askedThisArrival && !lunchedToday && minuteOfDay >= HungryFromMinute && minuteOfDay <= LastStartMinute &&
            (int)(now - readyAt) >= 0 && (int)(now - readyAt) < (int)AskHoldFrames;

        /// <summary>The day guard and the window: HungryAt (lead <paramref name="leadMinutes"/>), not lunched today, and the walk there, the
        /// stay, the walk back and one ride end at or before <paramref name="deadline"/>.</summary>
        public static bool MayLunch(uint now, int minuteOfDay, int hungryMinute, bool lunchedToday, uint walkFrames, uint stayFrames,
                                    uint rideFrames, uint deadline, int leadMinutes = 0)
        {
            if (lunchedToday || !HungryAt(minuteOfDay, hungryMinute, leadMinutes))
                return false;
            uint done = now + walkFrames + stayFrames + walkFrames + rideFrames;
            return AtOrAfter(deadline, done);
        }

        /// <summary>A claimed skier outside custody (sitting in a road lodge) is at lunch now by the same clock as a custody skier: a taker,
        /// from its hungry minute for its stay (design section 5.1, owner call 6).</summary>
        public static bool ClockAtLunch(int index, int version, int day, int minuteOfDay)
        {
            if (!IsTaker(index, version, day, ClockTakerPermille))
                return false;
            int from = HungryMinute(index, version, day);
            return minuteOfDay >= from && minuteOfDay < from + StayMinutes(index, version, day);
        }

        // ------------------------------------------------------------ links and seats

        /// <summary>Every (lodge, station) pair that links: an eligible lodge and a station of the same known area, within LinkM flat, the
        /// lodge at most ClimbM above the station. A lodge may link to several stations and a station to several lodges. Into
        /// <paramref name="links"/> (cleared first), lodge-major order.</summary>
        public static void Links(List<LunchLodgeIn> lodges, List<LunchStationIn> stations, List<LunchLink> links)
        {
            links.Clear();
            for (int l = 0; l < lodges.Count; l++)
            {
                LunchLodgeIn lo = lodges[l];
                if (!lo.Eligible || lo.Area < 0)
                    continue;
                for (int s = 0; s < stations.Count; s++)
                {
                    LunchStationIn st = stations[s];
                    if (st.Area != lo.Area)
                        continue;
                    float d = math.distance(lo.Pos.xz, st.Pos.xz);
                    if (!(d <= LinkM) || lo.Pos.y - st.Pos.y > ClimbM)
                        continue;
                    links.Add(new LunchLink(l, s, d));
                }
            }
        }

        /// <summary>The lodge has a seat for a party of <paramref name="party"/>: known seats, and the others inside + our lunchers + the
        /// seats a memo holds + the party fit.</summary>
        public static bool HasRoom(int seats, int others, int ours, int reserved, int party) =>
            seats > 0 && math.max(0, others) + math.max(0, ours) + math.max(0, reserved) + math.max(1, party) <= seats;

        /// <summary>The nearest candidate with room for the party (HasRoom), ties by the lower entity index; -1 when none.</summary>
        public static int PickLodge(List<LunchCandidate> candidates, int party)
        {
            int best = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                LunchCandidate c = candidates[i];
                if (!HasRoom(c.Seats, c.Others, c.Ours, c.Reserved, party))
                    continue;
                if (best < 0 || c.DistM < candidates[best].DistM || (c.DistM == candidates[best].DistM && c.Key < candidates[best].Key))
                    best = i;
            }
            return best;
        }

        /// <summary>r12: a lodge is in reach when it is at most this much farther from the station than the nearest lodge with room (meters).
        /// The link (LinkM, 200 m from the station) already keeps every candidate near the lift, so this cap binds only when the nearest
        /// lodge stands at the lift (under 50 m): there a lodge at the link's edge would cost a skier 4x the walk. 150 m is 90 s on foot.</summary>
        public const float ReachExtraM = 150f;

        /// <summary>r12: the stable draw of one skier (citizen index and version) or one party (its key, version -1) on one day for
        /// PickLodgeBySeats.</summary>
        public static uint PickDraw(int index, int version, int day) => Hash(index, version, day, SaltPick);

        /// <summary>The seats a candidate has free: its seats less the others inside, our lunchers and the seats a memo holds.</summary>
        public static int FreeSeats(in LunchCandidate c) =>
            c.Seats - math.max(0, c.Others) - math.max(0, c.Ours) - math.max(0, c.Reserved);

        /// <summary>r12 (slot 6: a 300-seat lodge that is no station's nearest never got a luncher): among the candidates with room for the
        /// party within ReachExtraM of the nearest one with room (PickLodge), one drawn by <paramref name="draw"/>: the nearest on half the
        /// draws, else weighted by free seats (so the nearest takes at least half, and a big lodge in reach its share). The draw walks the
        /// candidates in entity-index order (the link list's order is not stable across loads), so one skier on one day with the same
        /// seats picks the same lodge. One lodge in reach: PickLodge's pick. -1 when no lodge has room.</summary>
        public static int PickLodgeBySeats(List<LunchCandidate> candidates, int party, uint draw)
        {
            int nearest = PickLodge(candidates, party);
            if (nearest < 0)
                return -1;
            float reach = candidates[nearest].DistM + ReachExtraM;
            long total = 0;
            int inReach = 0;
            for (int i = 0; i < candidates.Count; i++)
                if (InReach(candidates[i], party, reach))
                {
                    total += FreeSeats(candidates[i]);
                    inReach++;
                }
            if (inReach <= 1 || total <= 0)
                return nearest;
            // half the draws keep the nearest (the design's spread by geography: pure seat weights starved a small lodge by the lift that
            // town visitors fill, LT-5), the other half go by free seats
            long left = draw % (2 * total);
            if (left < total)
                return nearest;
            left -= total;
            int lastKey = int.MinValue;
            for (int n = 0; n < inReach; n++)
            {
                int next = -1;
                for (int i = 0; i < candidates.Count; i++)
                    if (InReach(candidates[i], party, reach) && candidates[i].Key > lastKey && (next < 0 || candidates[i].Key < candidates[next].Key))
                        next = i;
                if (next < 0)
                    break;
                left -= FreeSeats(candidates[next]);
                if (left < 0)
                    return next;
                lastKey = candidates[next].Key;
            }
            return nearest;
        }

        private static bool InReach(in LunchCandidate c, int party, float reach) =>
            c.DistM <= reach && HasRoom(c.Seats, c.Others, c.Ours, c.Reserved, party);

        // ------------------------------------------------------------ party memo

        /// <summary>A party's lunch decision made at <paramref name="decidedAt"/> still holds (wrap-safe, MemoFrames).</summary>
        public static bool MemoHolds(uint decidedAt, uint now) => (int)(now - decidedAt) >= 0 && (int)(now - decidedAt) < (int)MemoFrames;

        /// <summary>The seats a party lunch needs (critique H1): the members that still need lunch (in custody, not lunched today, not going
        /// home) and can come. <paramref name="together"/>: every member that needs lunch can come. The caller decides only when together
        /// (critique M1: a family lunches as one or not at all, so lunch splits no family). At least 1 (the decider).</summary>
        public static int PartySeats(List<LunchMemberIn> members, out bool together)
        {
            int n = 0;
            together = true;
            for (int i = 0; i < members.Count; i++)
            {
                LunchMemberIn m = members[i];
                if (!m.InCustody || m.Lunched || m.GoingHome)
                    continue;
                if (m.CanCome)
                    n++;
                else
                    together = false;
            }
            return math.max(1, n);
        }

        /// <summary>A member may join its party's lunch only when the party's end, its walk back and one ride end at or before its own
        /// deadline (critique M4: the day guard of a joiner).</summary>
        public static bool JoinGuard(uint end, uint walkBackFrames, uint rideFrames, uint deadline) =>
            AtOrAfter(deadline, end + walkBackFrames + rideFrames);

        /// <summary>A member arriving at the lodge at <paramref name="arriveAt"/> joins its party's lunch that ends at <paramref name="end"/>
        /// only when it sits at least MinJoinFrames.</summary>
        public static bool JoinMemo(uint arriveAt, uint end) => AtOrAfter(end, arriveAt + MinJoinFrames);

        // ------------------------------------------------------------ the end

        /// <summary>Where a lunch ends. <paramref name="day"/>: a day rider. <paramref name="top"/>: it came from a top station (and the end
        /// is not forced: the seat or lodge gone, an adopted lunch). <paramref name="stationUsable"/>: that station stands and its lift
        /// takes riders (a top: its lift is known; a base: it accepts riders and is not closed). <paramref name="pastDeadline"/>: the day's
        /// deadline passed or the party leaves. <paramref name="otherLift"/>: another lift in reach takes riders.</summary>
        public static LunchEndRoute EndRoute(bool day, bool top, bool stationUsable, bool pastDeadline, bool otherLift)
        {
            if (!day)
                return LunchEndRoute.Release;
            if (pastDeadline)
                return LunchEndRoute.Home;
            if (stationUsable)
                return top ? LunchEndRoute.SkiOff : LunchEndRoute.BaseLine;
            return otherLift ? LunchEndRoute.OtherLine : LunchEndRoute.Home;
        }

        /// <summary>The ski-out point: <paramref name="skiOutM"/> from the top station toward the lodge (the lodge itself when nearer), on
        /// the station's height (the caller drops it on the terrain).</summary>
        public static float3 SkiOutPoint(float3 top, float3 lodge, float skiOutM = SkiOutM)
        {
            float2 d = lodge.xz - top.xz;
            float len = math.length(d);
            if (len <= skiOutM || len < 1e-3f)
                return new float3(lodge.x, top.y, lodge.z);
            float2 p = top.xz + d / len * skiOutM;
            return new float3(p.x, top.y, p.y);
        }

        // ------------------------------------------------------------ the gate (Options switch, exception)

        /// <summary>A new lunch may start: the feature is on and has not failed this load.</summary>
        public static bool MayDecide(bool on, bool failed) => on && !failed;

        /// <summary>A lunch in custody ends now: the feature is off or failed (the drain), it was adopted from a save (lunch over at a load),
        /// its end frame passed, the watchdog (LunchMaxFrames since it sat down), or (critique M4) its own deadline passed.</summary>
        public static bool MustEnd(bool on, bool failed, bool adopted, uint now, uint end, uint seatedAt, bool pastDeadline = false) =>
            !MayDecide(on, failed) || adopted || pastDeadline || AtOrAfter(now, end) || (int)(now - seatedAt) >= (int)LunchMaxFrames;

        /// <summary>A party memo is kept only while the feature is on.</summary>
        public static bool KeepMemo(bool on, bool failed) => MayDecide(on, failed);

        /// <summary>r52: a lunch decision can be asked at this minute of the day (HungryFromMinute to LastStartMinute, 11:15-13:45).</summary>
        public static bool InAskWindow(int minuteOfDay) => minuteOfDay >= HungryFromMinute && minuteOfDay <= LastStartMinute;

        // ------------------------------------------------------------ the lunch counters (r102, diagnostics only)

        /// <summary>r102: a taker that is not lunched at a decision point after 13:45. Too late (counted in the late set) stays late;
        /// a taker that was asked inside the window missed lunch; a taker never asked inside the window arrived after lunch (it pays
        /// lunch at its arrival lodge by design, r44). Before r102 all three counted as "missed".</summary>
        public static LunchMissKind MissKindAfterWindow(bool askedInWindow, bool tooLate) =>
            tooLate ? LunchMissKind.Late : askedInWindow ? LunchMissKind.Missed : LunchMissKind.AfterLunch;

        // ------------------------------------------------------------ deck seats (r102, visible lunch on the lodge's own seats)

        /// <summary>The bit of BenchSitting (Game.Prefabs.ActivityType 4) and JoyRideSitting (27) in an ActivityMask
        /// (ActivityMask(type) = 1 &lt;&lt; (type - 1), Game.Prefabs/ActivityMask.cs, 1.7.0f1). Mirrored so this file stays pure; LiftBatch
        /// LU-17 pins them to the enum values in the game-surface lock.</summary>
        public const int BenchSittingType = 4, JoyRideSittingType = 27;

        public const uint BenchSittingBit = 1u << (BenchSittingType - 1), JoyRideSittingBit = 1u << (JoyRideSittingType - 1);

        /// <summary>The most seats a family's first member holds at its table for the members still to sit.</summary>
        public const int DeckHoldMax = 7;

        /// <summary>How a luncher sits on a deck seat, from the activity mask of its character styles (every style of the creature ANDed):
        /// BenchSitting when every style has that clip (vanilla's bench pose); else JoyRideSitting (the chair rider's pose) when every
        /// style has that one; else none: it stays inside (no clip would fall back to clips[0], ObjectInterpolateSystem.cs:4713-4715).</summary>
        public static LunchSitPose SitPoseOf(uint styleMask)
        {
            if ((styleMask & BenchSittingBit) != 0)
                return LunchSitPose.Bench;
            if ((styleMask & JoyRideSittingBit) != 0)
                return LunchSitPose.JoyRide;
            return LunchSitPose.Inside;
        }

        /// <summary>A seat a rider may take now: nobody of ours on it, not held for another family, no vanilla visitor on it, and a seat
        /// vanilla visitors can reach only when <paramref name="allowReachable"/> (the caller read the moving objects on them).</summary>
        public static bool DeckSeatOpen(in LunchDeckSeatIn s, bool allowReachable) =>
            !s.Taken && !s.HeldOther && !s.VanillaBusy && (!s.Reachable || allowReachable);

        /// <summary>r102: the deck seat for one luncher (-1 = the deck is full: it stays inside). <paramref name="seats"/> lists the lodge's
        /// seats with the seats of one group (one prop: a table set or a bench) next to each other, in a fixed order. In this order:
        /// 1. a seat held for its family; 2. a free seat at the table where a member of its family sits (<paramref name="partyGroup"/>);
        /// 3. a table: one with room for the whole family (<paramref name="want"/> seats) first, then one no vanilla visitor can reach,
        /// then the tightest fit (a solo fills a started table and leaves the empty ones to families); with no room for the whole family,
        /// the table with the most free seats. Ties: the lower index. The first open seat of that table. <paramref name="together"/>: the
        /// family sits at one table (steps 1 and 2, or a table with room for all when no member sits yet).</summary>
        public static int PickDeckSeat(List<LunchDeckSeatIn> seats, int partyGroup, int want, bool allowReachable, out bool together)
        {
            together = false;
            if (seats == null || seats.Count == 0)
                return -1;
            want = math.max(1, want);
            for (int i = 0; i < seats.Count; i++)
            {
                LunchDeckSeatIn s = seats[i];
                if (s.HeldMine && !s.Taken && !s.VanillaBusy && (!s.Reachable || allowReachable))
                {
                    together = true;
                    return i;
                }
            }
            if (partyGroup >= 0)
                for (int i = 0; i < seats.Count; i++)
                    if (seats[i].Group == partyGroup && DeckSeatOpen(seats[i], allowReachable))
                    {
                        together = true;
                        return i;
                    }
            int best = -1, bestFirst = -1;
            bool bestFits = false, bestReach = true;
            int bestFree = 0;
            for (int i = 0; i < seats.Count;)
            {
                int g = seats[i].Group, first = -1, free = 0;
                bool reach = false;
                int j = i;
                for (; j < seats.Count && seats[j].Group == g; j++)
                {
                    reach |= seats[j].Reachable;
                    if (!DeckSeatOpen(seats[j], allowReachable))
                        continue;
                    free++;
                    if (first < 0)
                        first = j;
                }
                i = j;
                if (free == 0)
                    continue;
                bool fits = free >= want;
                if (best < 0 || DeckGroupBetter(fits, reach, free, bestFits, bestReach, bestFree))
                {
                    best = g;
                    bestFirst = first;
                    bestFits = fits;
                    bestReach = reach;
                    bestFree = free;
                }
            }
            together = best >= 0 && bestFits && partyGroup < 0;   // a seated member's table full: this member sits apart
            return bestFirst;
        }

        /// <summary>The table order of PickDeckSeat step 3 (strictly better; equal keeps the earlier table).</summary>
        private static bool DeckGroupBetter(bool fits, bool reach, int free, bool bestFits, bool bestReach, int bestFree)
        {
            if (fits != bestFits)
                return fits;
            if (reach != bestReach)
                return !reach;
            return fits ? free < bestFree : free > bestFree;
        }

        /// <summary>r102: the seats the family's first member holds at its table after it sat at <paramref name="picked"/>: the open seats of
        /// that table in order, at most <paramref name="want"/> - 1 and DeckHoldMax. Appended to <paramref name="into"/>.</summary>
        public static void DeckHolds(List<LunchDeckSeatIn> seats, int picked, int want, bool allowReachable, List<int> into)
        {
            if (seats == null || picked < 0 || picked >= seats.Count)
                return;
            int n = math.min(want - 1, DeckHoldMax);
            int g = seats[picked].Group;
            for (int i = 0; i < seats.Count && n > 0; i++)
            {
                if (i == picked || seats[i].Group != g || seats[i].HeldMine || !DeckSeatOpen(seats[i], allowReachable))
                    continue;
                into.Add(i);
                n--;
            }
        }

        /// <summary>r106: a replaced seat prop's successor stands within this of the old prop (m, xz and height). Vanilla re-creates a
        /// placeholder's variant at the same sub-object pose (the r105 deck props: the lodge's sub-objects made again when its snow flag
        /// flipped), so a few centimeters would do; 1 m allows a variant with another pivot.</summary>
        public const float ReseatPropM = 1f;

        /// <summary>r106: the seat a luncher whose seat prop vanilla replaced moves to: among the open seats (<paramref name="seats"/>, the
        /// lodge's new cache) whose prop stands within ReseatPropM of the old prop (<paramref name="oldPropPos"/>), the one nearest the old
        /// seat (<paramref name="oldSeatPos"/>), ties the lower index. -1: none (it stands up hidden, as before r106).</summary>
        public static int ReseatPick(List<LunchReseatIn> seats, float3 oldPropPos, float3 oldSeatPos)
        {
            if (seats == null)
                return -1;
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < seats.Count; i++)
            {
                LunchReseatIn s = seats[i];
                if (!s.Open || !(math.distance(s.PropPos, oldPropPos) <= ReseatPropM))
                    continue;
                float d = math.distance(s.SeatPos, oldSeatPos);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }
    }

    /// <summary>r106: one seat of a lodge's new deck cache as ReseatPick sees it.</summary>
    public struct LunchReseatIn
    {
        public float3 PropPos;   // its prop's position
        public float3 SeatPos;   // the seat's world position
        public bool Open;        // nobody of ours on it, not held for another family, no vanilla visitor read on it

        public LunchReseatIn(float3 propPos, float3 seatPos, bool open)
        {
            PropPos = propPos;
            SeatPos = seatPos;
            Open = open;
        }
    }

    /// <summary>r102: a taker not lunched at a decision point after 13:45 (SkiLunchRules.MissKindAfterWindow).</summary>
    public enum LunchMissKind : byte
    {
        Missed = 0,       // asked inside the window and not too late: a real loss (no seat, no link, the day's end, a family apart)
        Late = 1,         // skipped as too late (LateMinutes after its hungry minute), already counted there
        AfterLunch = 2,   // never asked inside the window: it came after 13:45 (it pays lunch at its arrival lodge, r44)
    }

    /// <summary>r102: how a luncher sits on a deck seat (SkiLunchRules.SitPoseOf).</summary>
    public enum LunchSitPose : byte
    {
        Inside = 0,    // no sitting clip for its styles: it stays hidden inside
        Bench = 1,     // BenchSitting (vanilla's bench and table pose)
        JoyRide = 2,   // JoyRideSitting (the chair rider's pose), when a style lacks BenchSitting
    }

    /// <summary>r102: one deck seat of a lodge as the seat picker sees it.</summary>
    public struct LunchDeckSeatIn
    {
        public int Group;          // the prop (a table set or a bench): its seats sit together
        public bool Taken;         // one of our lunchers sits on it
        public bool HeldOther;     // held for another family's members still to sit
        public bool HeldMine;      // held for this rider's family
        public bool Reachable;     // its prop links to a walk lane: vanilla visitors can come
        public bool VanillaBusy;   // a moving object (a vanilla visitor) is on it (read only for reachable seats)

        public LunchDeckSeatIn(int group, bool taken, bool heldOther, bool heldMine, bool reachable, bool vanillaBusy)
        {
            Group = group;
            Taken = taken;
            HeldOther = heldOther;
            HeldMine = heldMine;
            Reachable = reachable;
            VanillaBusy = vanillaBusy;
        }
    }

    /// <summary>r52 (diagnostics only): the day skiers that were in custody while lunch could start today, the denominator of the lunch
    /// rate. The r45 check read 28 lunches on the hill against 737 lodge spenders (3.8 %), but most of those guests were tourist outings
    /// that never ski in custody, and two thirds of the custody skiers came after 13:45 (night skiing). The skiers in custody at the
    /// first pass inside the window (11:15-13:45) plus the skiers taken in until the window closes are the skiers that could lunch.
    /// The caller passes its load's intercept counter (it starts at 0 at a load, and so does a new tally).</summary>
    public struct LunchWindowTally
    {
        public int Day;         // the hash day of the tally
        public bool Seen;       // the window was open at one pass today
        public int AtOpen;      // day skiers in custody at the first pass inside the window
        public int TakenBase;   // the intercept counter at that pass
        public int Taken;       // day skiers taken in from that pass to the window's close

        /// <summary>A tally that has seen no day yet (also after a load).</summary>
        public static LunchWindowTally None => new LunchWindowTally { Day = int.MinValue };

        /// <summary>The day skiers in custody while lunch could start today.</summary>
        public int Skiers => AtOpen + Taken;

        /// <summary>r102: the claimed day skiers in custody at the open: the rider table's day riders and the day skiers on runs and boot
        /// walks (on a ski carrier, in no table), sightseeing outings left out (they never lunch, r69). Before r102 the runs were left
        /// out, so lunches + misses could exceed the denominator (r100: 75 + 21 + 7 = 103 of 91).</summary>
        public static int CustodyDaySkiers(int tableDay, int tableOuting, int runsDay, int runsOuting) =>
            math.max(0, tableDay - tableOuting) + math.max(0, runsDay - runsOuting);

        /// <summary>One pass at <paramref name="minuteOfDay"/> of hash day <paramref name="day"/>, the intercept counter at
        /// <paramref name="intercepted"/>. A new day starts an empty tally. True when this pass is the first inside the window today: the
        /// caller then calls Open with the day skiers in custody now (one count a day, not one each pass).</summary>
        public bool Tick(int day, int minuteOfDay, int intercepted)
        {
            if (day != Day)
            {
                Day = day;
                Seen = false;
                AtOpen = TakenBase = Taken = 0;
            }
            if (!SkiLunchRules.InAskWindow(minuteOfDay))
                return false;
            if (!Seen)
                return true;
            Taken = math.max(0, intercepted - TakenBase);
            return false;
        }

        /// <summary>The first pass inside the window today: <paramref name="custody"/> day skiers in custody, the intercept counter at
        /// <paramref name="intercepted"/>.</summary>
        public void Open(int custody, int intercepted)
        {
            Seen = true;
            AtOpen = math.max(0, custody);
            TakenBase = intercepted;
            Taken = 0;
        }
    }

    /// <summary>The lunch job's rule per LocationVisitor entry of our lodges (design section 5.1). SkiDayLunchShareSystem is the only writer of
    /// these buffers (gate LUNCHWRITE in tools/check-custody.js).</summary>
    public static class LunchBufferRule
    {
        /// <summary>One entry. <paramref name="on"/>: the lunch break is on. <paramref name="lunchingHere"/>: its citizen is at lunch at this
        /// lodge (in custody). <paramref name="ours"/>: the mod made this entry (LunchBufferRule.Ours: a lunch added this load, one just ended or adopted, or a custody rider swept).
        /// <paramref name="citizenExists"/>: the citizen still has its Citizen component. <paramref name="hasBuilding"/>: it has a
        /// CurrentBuilding, <paramref name="inside"/>: that is this lodge. <paramref name="claimed"/>: a claimed day skier.
        /// <paramref name="clockAtLunch"/>: its lunch clock says "at lunch" (SkiLunchRules.ClockAtLunch). <paramref name="flatKeep"/>: the
        /// 1.0.5 flat share keeps it (SkiDayRules.LunchKeep).
        /// Critique M2: the mod removes its own entries in both modes. A foreign entry goes only by vanilla's own rule (citizen gone, or
        /// inside another building), only while on. An entry with no CurrentBuilding stays (vanilla's load cleanup keeps it too). Off, a
        /// foreign entry gets exactly the 1.0.5 rule (ResortBatch LB-3, LB-8).</summary>
        public static LunchBufferAct Classify(bool on, bool lunchingHere, bool ours, bool citizenExists, bool hasBuilding, bool inside,
                                              bool claimed, bool clockAtLunch, bool flatKeep)
        {
            if (on && lunchingHere && citizenExists)
                return LunchBufferAct.KeepLunch;
            if (ours)
                return LunchBufferAct.RemoveEnded;
            if (on && (!citizenExists || (hasBuilding && !inside)))
                return LunchBufferAct.RemoveStale;
            if (claimed)
                return (on ? clockAtLunch : flatKeep) ? LunchBufferAct.KeepSkier : LunchBufferAct.RemoveSkier;
            return LunchBufferAct.KeepTown;
        }

        /// <summary>Whether an act removes the entry.</summary>
        public static bool Removes(LunchBufferAct act) =>
            act == LunchBufferAct.RemoveSkier || act == LunchBufferAct.RemoveStale || act == LunchBufferAct.RemoveEnded;

        /// <summary>A lunch skier not in the buffer is added once per stay: <paramref name="addedStay"/> is the stay it was last added for
        /// (0 = never), <paramref name="stay"/> this stay. An entry vanilla removed during the stay is not added again (R9 SIM report H).</summary>
        public static bool AddLunch(bool on, bool present, uint addedStay, uint stay) => on && !present && addedStay != stay;

        /// <summary>A claimed skier inside a lodge that its rule keeps (<paramref name="keep"/>: its lunch clock when the lunch break is on,
        /// the 1.0.5 flat share in the restore pass) and that is not listed is listed again (no counter bump: vanilla counted its arrival),
        /// only while the lodge has a free seat. The job asks this while on, and once in the first off pass after an on pass (RestorePass):
        /// that brings the 1.0.5 share back after the switch. Off all along, it is never asked: off is the 1.0.5 job (LB-7).</summary>
        public static bool AddBack(bool inside, bool present, bool lunchingAnywhere, bool keep, int listed, int seats) =>
            inside && !present && !lunchingAnywhere && keep && seats > 0 && listed < seats;

        /// <summary>The job adds back this pass: while on, and in the first off pass after an on pass (the 1.0.5 share restored once).</summary>
        public static bool AddsBack(bool on, bool lastPassOn) => on || lastPassOn;

        /// <summary>Fix check item 3: how long after a load the custody sweep runs while the lunch break is off (from the first frame the
        /// rider table holds riders again). On, it runs always.</summary>
        public const uint LoadSweepFrames = 4096u;

        /// <summary>The custody sweep runs: while on, or (off) inside LoadSweepFrames after the riders came back at a load.</summary>
        public static bool Sweeps(bool on, bool armed, uint since, uint now) => on || (armed && (int)(now - since) < (int)LoadSweepFrames);

        /// <summary>The entry is the mod's own (Classify's <paramref name="lunchingHere"/> wins): added here this load
        /// (<paramref name="addedHere"/>), handed over as ended or adopted here (<paramref name="endedHere"/>), or (fix check item 3) its
        /// citizen is a custody rider off every lunch seat with no CurrentBuilding (<paramref name="custodyOutside"/>, the sweep). Vanilla
        /// lists a citizen only at its arrival in a building, and a custody rider is in no building. So such an entry can only be a lunch
        /// entry whose end the job did not see: a lunch that ended within one job interval (64 frames) before a save. The save keeps the
        /// entry, the load forgets the maps.</summary>
        public static bool Ours(bool lunchingHere, bool addedHere, bool endedHere, bool custodyOutside) =>
            !lunchingHere && (addedHere || endedHere || custodyOutside);
    }
}
