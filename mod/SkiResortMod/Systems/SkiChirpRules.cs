// The pure rules of the ski areas' vanilla chirps. SkiChirpSystem
// sends; SkiChirpCatalog makes the prefabs; the day ledger (SkiResortDaySystem) raises the events. Nothing here is saved: the chirp
// entities are vanilla's (CreateChirpSystem makes and saves them), and every "already said" memory below is memory or saved history.
//   Catalog   20 chirp kinds (SkiChirpKind) and 2 accounts (SkiChirpAccount). Their prefab names are SAVED (each chirp entity has a
//             PrefabRef): "SkiChirp<Kind>" and "SkiChirpAccount<Account>" never change (tools/shipped-prefabs.json at the 1.1 freeze).
//             Text: "SkiResort.Chirp[<Kind>]:0..n-1" with indexCounts n (IndexCounts derives n from the keys, ChirpLocaleEN).
//   Events    nine, in priority order (Rank): Slide, Star, NoPower, SeasonOpen, Record, Powder, NewLift, LocalUp, AllClear.
//             KindOf picks the prefab (the bucket) from facts read at the send: a rider of the stopped lift, made snow only, deep powder,
//             a second new lift, a child with a household adult, the slide's worst fact (hurt, cut off, road).
//   Slide     one chirp per slide (the trail's key), the most serious fact the slide offered before the send; SlidesPerDay. Star: once per area and day.
//   AllClear  once per area and day, only when every patroller came home and a trail was swept (the ledger's flag). "All clear" only when every open
//             trail was swept (flag 1); else PatrolSweepPartial says the sweep ended with trails left (flag 2, Detail AllClearPartial).
//   Book      the rate rules (SkiChirpBook): at most DayCap chirps per ledger day (05:00 to 05:00), SpacingHours apart; a queue ordered by
//             priority, then age; each event's own limit (per lift, per area, per day, per season); a queued candidate that waits longer
//             than its event's MaxWaitHours is dropped; when the day's cap is reached the rest of the queue is dropped. A roll drops the queue.
//   Season    SeasonOpenState: the area's history (saved) has no ski day this season and this month has none either. Unknown when the
//             ledger day is partial (a load after 05:15: the month's earlier ski days are not counted) or the history cannot tell.
//   Record    RecordBar / RecordCrossed: this month's ski days pass 1.1 x the best month in the history (at least RecordMonthsMin months
//             with ski days, at least RecordMin ski days), seen as a crossing in this session on a whole ledger day.
// Tests: tests/ResortBatch/ChirpRulesTests.cs (CH-*). System, System.Collections.Generic and SkiMoneyRules / SkiResortDayRules only.

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>The nine chirp events. The priority is SkiChirpRules.Rank (lower sends first when the daily cap bites): the
    /// value order for the first six, Slide and Star before all of them, AllClear after all of them.</summary>
    public enum SkiChirpEvent : byte
    {
        None = 0,
        NoPower = 1,
        SeasonOpen = 2,
        Record = 3,
        Powder = 4,
        NewLift = 5,
        LocalUp = 6,
        Slide = 7,      // a slide hurt skiers, cut the area off, was very large or left debris on a road (one chirp per slide)
        AllClear = 8,   // the evening sweep is over and every patroller is home
        Star = 9,       // the area got one more resort star
    }

    /// <summary>The 20 chirp prefabs. The name is saved ("SkiChirp" + the member name): never rename a member, append only.</summary>
    public enum SkiChirpKind : byte
    {
        NoPowerRider = 0,
        NoPowerPatrol = 1,
        SeasonOpen = 2,
        SeasonOpenGuns = 3,
        RecordDay = 4,
        PowderFresh = 5,
        PowderDeep = 6,
        NewLift = 7,
        NewLifts = 8,
        LocalUpKid = 9,
        LocalUp = 10,
        AvalancheHurt = 11,     // Ski Patrol; a slide injured skiers
        AvalancheCutOff = 12,   // Mountain Report; debris on the area's road, no new skiers
        AvalancheRoad = 13,     // Mountain Report; debris on a road, cars slowed
        PatrolAllClear = 14,    // Ski Patrol; the last patroller is home after the evening sweep and every open trail was swept
        PatrolSweepPartial = 15, // Ski Patrol; the patrol is home, but not every open trail was swept
        AvalancheLarge = 16,    // Ski Patrol; a very large slide (size 4 or 5) that hurt no skier and cut nothing off
        AvalancheBuildings = 17, // Mountain Report; a slide outside the ski areas destroyed or damaged buildings (link: the district or street)
        AvalancheStreet = 18,   // Mountain Report; a slide away from every ski area left debris on a road (link: the street)
        ResortStar = 19,        // Mountain Report; the area got one more resort star
        SeasonGoals = 20,       // Mountain Report; the area reached all three goals of the season that ended
    }

    /// <summary>The two Chirper accounts. The name is saved ("SkiChirpAccount" + the member name): never rename a member.</summary>
    public enum SkiChirpAccount : byte
    {
        None = 0,
        Mountain = 1,
        Patrol = 2,
    }

    public enum SkiSeasonOpenState : byte { Unknown = 0, NotYet = 1, Opened = 2 }

    /// <summary>What an offer did.</summary>
    public enum SkiChirpOffer : byte
    {
        Queued = 0,
        Merged = 1,      // a second new lift at the area: the queued NewLift became NewLifts
        Replaced = 2,    // more powder at another area: the queued powder chirp moved there
        Duplicate = 3,   // the event's own limit: already said (or queued) for this lift / area / day / season
        Limit = 4,       // a count limit: the day's cap, two power stops a day, two powder chirps a season
        Cancelled = 5,   // the power came back before the queued stop chirp went out
        Ignored = 6,     // no chirp for this event
    }

    /// <summary>One queued chirp. Sign / Subject are SkiResortDayRules.Key values (the subject: the lift's base station, the citizen or the
    /// sign). Detail: SeasonOpen 1 = made snow only; Powder = the powder in thousandths. A slide outside the ski areas has its place (a district,
    /// a street) in Sign and its own key in Subject.</summary>
    public struct SkiChirpCandidate
    {
        public SkiChirpEvent Event;
        public long Sign, Subject;
        public int Detail;
        public int Season;
        public long Frame;      // when it was offered
        public bool Merged;     // NewLift -> NewLifts
    }

    /// <summary>One closed month of the area's history (SkiResortHistoryMonth: key, ski days, the gap marker).</summary>
    public struct SkiMonthSkiDays
    {
        public int Key;
        public int SkiDays;   // -1 unknown
        public bool Gap;
    }

    public static class SkiChirpRules
    {
        /// <summary>At most this many of our chirps per ledger day, city-wide.</summary>
        public const int DayCap = 3;
        /// <summary>Two of our chirps are at least this many in-game hours apart.</summary>
        public const double SpacingHours = 2.0;
        /// <summary>Power-stop chirps per day, city-wide.</summary>
        public const int NoPowerPerDay = 2;
        /// <summary>Powder chirps per season, city-wide (one a day).</summary>
        public const int PowderPerSeason = 2;
        /// <summary>Powder at or over this (the powder of SkiDaySystem, 0..1) is "deep": the full powder of a big storm.</summary>
        public const double PowderDeepAt = 1.0;
        /// <summary>Record: at least this many history months with ski days, and at least RecordMin ski days this month.</summary>
        public const int RecordMonthsMin = 3;
        public const int RecordMin = 50;
        /// <summary>Queued candidates kept at most (memory bound; the lowest priority goes first).</summary>
        public const int QueueMax = 16;
        /// <summary>CitizenAge (Game.Citizens): Child 0, Teen 1, Adult 2, Elderly 3. A child or a teen is a "kid" (LocalUpKid).</summary>
        public const int AgeAdult = 2;

        public const string ChirpPrefix = "SkiChirp";
        public const string AccountPrefix = "SkiChirpAccount";
        public const string LocalePrefix = "SkiResort.Chirp[";
        public const string AccountLocalePrefix = "SkiResort.ChirpAccount[";

        /// <summary>Slide chirps per ledger day, city-wide (each slide says one thing at most).</summary>
        public const int SlidesPerDay = 2;
        /// <summary>A Slide candidate's Detail, the more serious wins when one slide offers twice: debris on a road (a street away from every
        /// ski area: that one's own text), a very
        /// large slide, debris on the area's own road (cut off), buildings outside the ski areas, skiers hurt.</summary>
        public const int SlideRoad = 1, SlideStreet = 2, SlideLarge = 3, SlideCutOff = 4, SlideBuildings = 5, SlideHurt = 6;
        /// <summary>A Star candidate's Detail for the season goals (else: the number of stars).</summary>
        public const int GoalsDetail = 100;
        /// <summary>The sweep's ledger flag (every patroller home): 1 = every open trail swept, 2 = some open trails were not. An AllClear
        /// candidate's Detail: AllClearPartial for the second.</summary>
        public const int SweepAll = 1, SweepPartial = 2, AllClearPartial = 1;

        /// <summary>The sweep flag from the facts: 0 when nothing was swept, SweepAll when every open trail was swept, else SweepPartial.
        /// The final count alone decides (5 of 6 swept with one patroller still out at the sweep's hard end still chirps); the
        /// sweep's summary comes once per area and day, so the chirp does too. A patroller still out at the hard end is a plain rider from
        /// then: the sweep is over.</summary>
        public static int SweepFlag(int swept, int open) => swept <= 0 || open <= 0 ? 0 : swept >= open ? SweepAll : SweepPartial;

        public static readonly SkiChirpKind[] Kinds =
        {
            SkiChirpKind.NoPowerRider, SkiChirpKind.NoPowerPatrol, SkiChirpKind.SeasonOpen, SkiChirpKind.SeasonOpenGuns, SkiChirpKind.RecordDay,
            SkiChirpKind.PowderFresh, SkiChirpKind.PowderDeep, SkiChirpKind.NewLift, SkiChirpKind.NewLifts, SkiChirpKind.LocalUpKid,
            SkiChirpKind.LocalUp, SkiChirpKind.AvalancheHurt, SkiChirpKind.AvalancheCutOff, SkiChirpKind.AvalancheRoad, SkiChirpKind.PatrolAllClear,
            SkiChirpKind.PatrolSweepPartial, SkiChirpKind.AvalancheLarge, SkiChirpKind.AvalancheBuildings, SkiChirpKind.AvalancheStreet,
            SkiChirpKind.ResortStar, SkiChirpKind.SeasonGoals,
        };

        /// <summary>The send order. Slide first (people hurt, an area cut off), then Star (at most five in the life of an area), NoPower .. LocalUp by
        /// value, AllClear last.</summary>
        public static int Rank(SkiChirpEvent e) => e == SkiChirpEvent.Slide ? 0 : e == SkiChirpEvent.Star ? 1 : e == SkiChirpEvent.AllClear ? 8 : (int)e + 1;

        public static readonly SkiChirpAccount[] Accounts = { SkiChirpAccount.Mountain, SkiChirpAccount.Patrol };

        /// <summary>The saved prefab name of a chirp kind.</summary>
        public static string PrefabName(SkiChirpKind k) => ChirpPrefix + k;

        /// <summary>The saved prefab name of an account.</summary>
        public static string AccountPrefabName(SkiChirpAccount a) => AccountPrefix + a;

        /// <summary>The RandomLocalization id: the variants are "{id}:0" .. "{id}:{n-1}".</summary>
        public static string LocaleId(SkiChirpKind k) => LocalePrefix + k + "]";

        /// <summary>The account's name (its Localization id).</summary>
        public static string AccountLocaleId(SkiChirpAccount a) => AccountLocalePrefix + a + "]";

        /// <summary>The variants each kind ships with (ChirpLocaleEN; tools/check-chirps.js checks the text against this).</summary>
        public static int Variants(SkiChirpKind k)
        {
            switch (k)
            {
                case SkiChirpKind.NoPowerPatrol:
                case SkiChirpKind.SeasonOpenGuns:
                case SkiChirpKind.NewLifts:
                case SkiChirpKind.AvalancheCutOff:
                case SkiChirpKind.AvalancheRoad:
                case SkiChirpKind.PatrolSweepPartial:
                case SkiChirpKind.AvalancheLarge:
                case SkiChirpKind.AvalancheBuildings:
                case SkiChirpKind.AvalancheStreet:
                    return 2;
                default:
                    return 3;
            }
        }

        /// <summary>The account a kind is sent from, None for a citizen-sent kind (a rider, a parent, the skier).</summary>
        public static SkiChirpAccount AccountOf(SkiChirpKind k)
        {
            switch (k)
            {
                case SkiChirpKind.NoPowerRider:
                case SkiChirpKind.LocalUpKid:
                case SkiChirpKind.LocalUp:
                    return SkiChirpAccount.None;
                case SkiChirpKind.NoPowerPatrol:
                case SkiChirpKind.AvalancheHurt:
                case SkiChirpKind.PatrolAllClear:
                case SkiChirpKind.PatrolSweepPartial:
                case SkiChirpKind.AvalancheLarge:
                    return SkiChirpAccount.Patrol;
                default:
                    return SkiChirpAccount.Mountain;
            }
        }

        /// <summary>The event a kind belongs to.</summary>
        public static SkiChirpEvent EventOfKind(SkiChirpKind k)
        {
            switch (k)
            {
                case SkiChirpKind.NoPowerRider:
                case SkiChirpKind.NoPowerPatrol: return SkiChirpEvent.NoPower;
                case SkiChirpKind.SeasonOpen:
                case SkiChirpKind.SeasonOpenGuns: return SkiChirpEvent.SeasonOpen;
                case SkiChirpKind.RecordDay: return SkiChirpEvent.Record;
                case SkiChirpKind.PowderFresh:
                case SkiChirpKind.PowderDeep: return SkiChirpEvent.Powder;
                case SkiChirpKind.NewLift:
                case SkiChirpKind.NewLifts: return SkiChirpEvent.NewLift;
                case SkiChirpKind.AvalancheHurt:
                case SkiChirpKind.AvalancheCutOff:
                case SkiChirpKind.AvalancheRoad:
                case SkiChirpKind.AvalancheBuildings:
                case SkiChirpKind.AvalancheStreet:
                case SkiChirpKind.AvalancheLarge: return SkiChirpEvent.Slide;
                case SkiChirpKind.PatrolAllClear:
                case SkiChirpKind.PatrolSweepPartial: return SkiChirpEvent.AllClear;
                case SkiChirpKind.SeasonGoals:
                case SkiChirpKind.ResortStar: return SkiChirpEvent.Star;
                default: return SkiChirpEvent.LocalUp;
            }
        }

        /// <summary>The ledger's event with its number -> the chirp event. An avalanche chirps when it hurt skiers
        /// (<paramref name="count"/> above 0) or was very large (<paramref name="flag"/>); debris on a road always (the book keeps one chirp per slide); the evening sweep only when
        /// <paramref name="flag"/> says every patroller is home. The other kinds as EventOf(kind).</summary>
        public static SkiChirpEvent EventOf(SkiDayEventKind k, int count, int flag)
        {
            switch (k)
            {
                case SkiDayEventKind.Avalanche: return count > 0 || flag != 0 ? SkiChirpEvent.Slide : SkiChirpEvent.None;
                case SkiDayEventKind.RoadDebris: return SkiChirpEvent.Slide;
                case SkiDayEventKind.PatrolSweep: return flag != 0 ? SkiChirpEvent.AllClear : SkiChirpEvent.None;
                default: return EventOf(k);
            }
        }

        /// <summary>A Slide candidate's Detail from the ledger event (SlideHurt, SlideCutOff, SlideLarge, SlideRoad); 0 for any other kind.</summary>
        public static int SlideDetailOf(SkiDayEventKind k, int count, int flag) =>
            k == SkiDayEventKind.Avalanche ? (count > 0 ? SlideHurt : SlideLarge) : k == SkiDayEventKind.RoadDebris ? (flag != 0 ? SlideCutOff : SlideRoad) : 0;

        /// <summary>The ledger's event -> the chirp event. PowerBack, TrailThin and TrailBack make no chirp (PowerBack cancels a queued stop).</summary>
        public static SkiChirpEvent EventOf(SkiDayEventKind k)
        {
            switch (k)
            {
                case SkiDayEventKind.NoPower: return SkiChirpEvent.NoPower;
                case SkiDayEventKind.SeasonOpen: return SkiChirpEvent.SeasonOpen;
                case SkiDayEventKind.Record: return SkiChirpEvent.Record;
                case SkiDayEventKind.Powder: return SkiChirpEvent.Powder;
                case SkiDayEventKind.NewLift: return SkiChirpEvent.NewLift;
                case SkiDayEventKind.LocalUp: return SkiChirpEvent.LocalUp;
                default: return SkiChirpEvent.None;
            }
        }

        /// <summary>The bucket: which of the event's prefabs to send. <paramref name="detail"/> as SkiChirpCandidate.Detail.</summary>
        public static SkiChirpKind KindOf(SkiChirpEvent e, bool merged, int detail, bool riderFound, bool kidWithAdult)
        {
            switch (e)
            {
                case SkiChirpEvent.NoPower: return riderFound ? SkiChirpKind.NoPowerRider : SkiChirpKind.NoPowerPatrol;
                case SkiChirpEvent.SeasonOpen: return detail == 1 ? SkiChirpKind.SeasonOpenGuns : SkiChirpKind.SeasonOpen;
                case SkiChirpEvent.Record: return SkiChirpKind.RecordDay;
                case SkiChirpEvent.Powder: return detail >= PowderDetail(PowderDeepAt) ? SkiChirpKind.PowderDeep : SkiChirpKind.PowderFresh;
                case SkiChirpEvent.NewLift: return merged ? SkiChirpKind.NewLifts : SkiChirpKind.NewLift;
                case SkiChirpEvent.Slide:
                    return detail >= SlideHurt ? SkiChirpKind.AvalancheHurt : detail == SlideBuildings ? SkiChirpKind.AvalancheBuildings :
                           detail == SlideCutOff ? SkiChirpKind.AvalancheCutOff : detail == SlideLarge ? SkiChirpKind.AvalancheLarge :
                           detail == SlideStreet ? SkiChirpKind.AvalancheStreet : SkiChirpKind.AvalancheRoad;
                case SkiChirpEvent.Star: return detail == GoalsDetail ? SkiChirpKind.SeasonGoals : SkiChirpKind.ResortStar;
                case SkiChirpEvent.AllClear: return detail == AllClearPartial ? SkiChirpKind.PatrolSweepPartial : SkiChirpKind.PatrolAllClear;
                default: return kidWithAdult ? SkiChirpKind.LocalUpKid : SkiChirpKind.LocalUp;
            }
        }

        /// <summary>A citizen age (CitizenAge as int) of a child or a teen.</summary>
        public static bool IsKid(int age) => age >= 0 && age < AgeAdult;

        /// <summary>Powder (0..1, NaN unknown) in thousandths, the candidate's Detail. NaN reads 0.</summary>
        public static int PowderDetail(double powder)
        {
            if (double.IsNaN(powder) || powder <= 0.0)
                return 0;
            return powder >= 10.0 ? 10000 : (int)Math.Round(powder * 1000.0);
        }

        /// <summary>The longest a candidate of the event waits in the queue (in-game hours). A stop is news only while it lasts; an opening
        /// day or a level-up still reads right in the afternoon.</summary>
        public static double MaxWaitHours(SkiChirpEvent e)
        {
            switch (e)
            {
                case SkiChirpEvent.NoPower:
                case SkiChirpEvent.Slide: return 3.0;
                case SkiChirpEvent.AllClear: return 2.0;
                case SkiChirpEvent.Powder: return 4.0;
                case SkiChirpEvent.Record:
                case SkiChirpEvent.NewLift: return 6.0;
                default: return 8.0;
            }
        }

        /// <summary>The ski season (SkiMoneyRules) of a month key, for a season that starts with calendar month <paramref name="firstMonth"/>.</summary>
        public static int SeasonOfKey(int monthKey, int firstMonth) =>
            SkiMoneyRules.SeasonKeyOf(SkiMoneyRules.YearOfKey(monthKey), SkiMoneyRules.MonthOfKey(monthKey), firstMonth);

        /// <summary>Opening day: has the area had a ski day this season? <paramref name="history"/> = the area's closed months (saved),
        /// <paramref name="thisSkiDays"/> / <paramref name="lastSkiDays"/> = SkiDaySystem's month in progress and last month (-1 unknown).
        /// Unknown when the ledger day is not whole, this month is unknown, a month of this season is unknown or a gap, or last month (in
        /// this season) is neither stored nor known while the history holds older months (its sample is still pending or was lost).</summary>
        public static SkiSeasonOpenState SeasonOpenState(IReadOnlyList<SkiMonthSkiDays> history, int thisKey, int thisSkiDays, int lastSkiDays,
                                                         int firstMonth, bool dayWhole)
        {
            if (!dayWhole || thisSkiDays < 0)
                return SkiSeasonOpenState.Unknown;
            if (thisSkiDays > 0)
                return SkiSeasonOpenState.Opened;
            int season = SeasonOfKey(thisKey, firstMonth);
            int prevKey = thisKey - 1;
            bool prevInSeason = SeasonOfKey(prevKey, firstMonth) == season;
            if (prevInSeason && lastSkiDays > 0)
                return SkiSeasonOpenState.Opened;
            bool prevSeen = lastSkiDays >= 0, earlier = false, unknown = false;
            if (history != null)
                for (int i = 0; i < history.Count; i++)
                {
                    SkiMonthSkiDays h = history[i];
                    if (h.Key >= thisKey)
                        continue;
                    if (h.Key < prevKey)
                        earlier = true;
                    if (SeasonOfKey(h.Key, firstMonth) != season)
                        continue;
                    if (h.Key == prevKey)
                        prevSeen = true;
                    if (!h.Gap && h.SkiDays > 0)
                        return SkiSeasonOpenState.Opened;
                    if (h.Gap || h.SkiDays < 0)
                        unknown = true;
                }
            if (unknown || (prevInSeason && !prevSeen && earlier))
                return SkiSeasonOpenState.Unknown;
            return SkiSeasonOpenState.NotYet;
        }

        /// <summary>The record bar: this month's ski days must reach it (strictly more than 1.1 x the best month, and at least RecordMin).
        /// False while the history holds fewer than RecordMonthsMin months with ski days.</summary>
        public static bool RecordBar(IReadOnlyList<SkiMonthSkiDays> history, out int bar)
        {
            bar = int.MaxValue;
            if (history == null)
                return false;
            int best = 0, months = 0;
            for (int i = 0; i < history.Count; i++)
            {
                SkiMonthSkiDays h = history[i];
                if (h.Gap || h.SkiDays <= 0)
                    continue;
                months++;
                if (h.SkiDays > best)
                    best = h.SkiDays;
            }
            if (months < RecordMonthsMin)
                return false;
            long over = (long)best * 11 / 10 + 1;   // the least whole count over 1.1 x best
            bar = (int)Math.Min(int.MaxValue, Math.Max(RecordMin, over));
            return true;
        }

        /// <summary>A record is a crossing seen in this session: the last pass was under the bar (and known), this pass is at or over it, on
        /// a whole ledger day (a count since a mid-day load could cross a second time the same day).</summary>
        public static bool RecordCrossed(int prev, int now, int bar, bool dayWhole) => dayWhole && prev >= 0 && prev < bar && now >= bar;

        /// <summary>indexCounts from the keys: every "{id}:{n}" key of a chirp id (LocalePrefix) counts, n = the highest index + 1. Keys
        /// without an index are left alone. Returns the number of ids written.</summary>
        public static int IndexCounts(IEnumerable<string> keys, IDictionary<string, int> into)
        {
            var found = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                if (key == null || !key.StartsWith(LocalePrefix, StringComparison.Ordinal))
                    continue;
                int colon = key.LastIndexOf(':');
                if (colon <= 0 || colon == key.Length - 1)
                    continue;
                if (!int.TryParse(key.Substring(colon + 1), System.Globalization.NumberStyles.None,
                                  System.Globalization.CultureInfo.InvariantCulture, out int index))
                    continue;
                string id = key.Substring(0, colon);
                found.TryGetValue(id, out int n);
                if (index + 1 > n)
                    found[id] = index + 1;
            }
            foreach (KeyValuePair<string, int> p in found)
                into[p.Key] = p.Value;
            return found.Count;
        }
    }

    /// <summary>The rate rules' memory (main thread, memory only). Frames are simulation frames.</summary>
    public sealed class SkiChirpBook
    {
        public readonly List<SkiChirpCandidate> Queue = new List<SkiChirpCandidate>(SkiChirpRules.QueueMax);
        public long DayStart = long.MinValue;
        public long LastSentFrame = long.MinValue;
        public int SentToday, NoPowerToday;
        public bool PowderToday, LocalUpToday;
        /// <summary>Dropped today: by the cap (or a full queue), by an event's limit, by age, and because a subject was gone at the send.</summary>
        public int DroppedCap, DroppedLimit, DroppedExpired, DroppedGone;
        public readonly List<SkiChirpKind> SentKinds = new List<SkiChirpKind>(SkiChirpRules.DayCap);
        private readonly HashSet<long> m_NoPowerLifts = new HashSet<long>(), m_RecordAreas = new HashSet<long>(), m_NewLiftAreas = new HashSet<long>();
        /// <summary>The slides (trail keys) and the areas (sign keys) that already had their Slide / AllClear chirp today.</summary>
        private readonly HashSet<long> m_Slides = new HashSet<long>(), m_AllClearAreas = new HashSet<long>(), m_StarAreas = new HashSet<long>();
        public int SlidesToday;
        private readonly HashSet<(long, int)> m_SeasonOpen = new HashSet<(long, int)>();
        private readonly Dictionary<int, int> m_PowderBySeason = new Dictionary<int, int>();

        public static long SpacingFrames => SkiResortDayRules.HoldFrames(SkiChirpRules.SpacingHours);

        /// <summary>A new load: nothing said yet (the season memory goes too: history guards opening days across loads).</summary>
        public void Reset()
        {
            Queue.Clear();
            DayStart = long.MinValue;
            LastSentFrame = long.MinValue;
            m_SeasonOpen.Clear();
            m_PowderBySeason.Clear();
            ClearDay();
        }

        private void ClearDay()
        {
            SentToday = NoPowerToday = SlidesToday = 0;
            PowderToday = LocalUpToday = false;
            DroppedCap = DroppedLimit = DroppedExpired = DroppedGone = 0;
            SentKinds.Clear();
            m_NoPowerLifts.Clear();
            m_RecordAreas.Clear();
            m_NewLiftAreas.Clear();
            m_Slides.Clear();
            m_AllClearAreas.Clear();
            m_StarAreas.Clear();
        }

        /// <summary>The ledger day changed (or is first known): the day's counters start at 0 and the queue is dropped. Returns the number
        /// of queued candidates dropped (0 at the first call).</summary>
        public int Roll(long dayStart)
        {
            if (DayStart == dayStart)
                return 0;
            bool first = DayStart == long.MinValue;
            int dropped = first ? 0 : Queue.Count;
            Queue.Clear();
            DayStart = dayStart;
            ClearDay();
            return dropped;
        }

        /// <summary>The chirps are switched off: the queue goes.</summary>
        public int ClearQueue()
        {
            int n = Queue.Count;
            Queue.Clear();
            return n;
        }

        private int FindQueued(SkiChirpEvent e)
        {
            for (int i = 0; i < Queue.Count; i++)
                if (Queue[i].Event == e)
                    return i;
            return -1;
        }

        private int FindQueued(SkiChirpEvent e, long key, bool bySign)
        {
            for (int i = 0; i < Queue.Count; i++)
                if (Queue[i].Event == e && (bySign ? Queue[i].Sign : Queue[i].Subject) == key)
                    return i;
            return -1;
        }

        private int CountQueued(SkiChirpEvent e)
        {
            int n = 0;
            for (int i = 0; i < Queue.Count; i++)
                if (Queue[i].Event == e)
                    n++;
            return n;
        }

        /// <summary>An event offers a chirp. Applies the cap and the event's own limits; queues, merges, replaces or drops it.</summary>
        public SkiChirpOffer Offer(SkiChirpCandidate c)
        {
            if (c.Event == SkiChirpEvent.None)
                return SkiChirpOffer.Ignored;
            if (SentToday >= SkiChirpRules.DayCap)
            {
                DroppedCap++;
                return SkiChirpOffer.Limit;
            }
            int q;
            switch (c.Event)
            {
                case SkiChirpEvent.NoPower:
                    if (m_NoPowerLifts.Contains(c.Subject) || FindQueued(c.Event, c.Subject, false) >= 0)
                        return Drop(SkiChirpOffer.Duplicate);
                    if (NoPowerToday + CountQueued(c.Event) >= SkiChirpRules.NoPowerPerDay)
                        return Drop(SkiChirpOffer.Limit);
                    break;
                case SkiChirpEvent.SeasonOpen:
                    if (m_SeasonOpen.Contains((c.Sign, c.Season)) || FindQueued(c.Event, c.Sign, true) >= 0)
                        return Drop(SkiChirpOffer.Duplicate);
                    break;
                case SkiChirpEvent.Record:
                    if (m_RecordAreas.Contains(c.Sign) || FindQueued(c.Event, c.Sign, true) >= 0)
                        return Drop(SkiChirpOffer.Duplicate);
                    break;
                case SkiChirpEvent.Powder:
                    if (PowderToday)
                        return Drop(SkiChirpOffer.Duplicate);
                    if (m_PowderBySeason.TryGetValue(c.Season, out int seasonPowder) && seasonPowder >= SkiChirpRules.PowderPerSeason)
                        return Drop(SkiChirpOffer.Limit);
                    q = FindQueued(c.Event);
                    if (q >= 0)
                    {
                        SkiChirpCandidate old = Queue[q];
                        if (c.Detail <= old.Detail)
                            return Drop(SkiChirpOffer.Duplicate);
                        old.Sign = c.Sign;
                        old.Subject = c.Subject;
                        old.Detail = c.Detail;
                        Queue[q] = old;
                        return SkiChirpOffer.Replaced;
                    }
                    break;
                case SkiChirpEvent.NewLift:
                    if (m_NewLiftAreas.Contains(c.Sign))
                        return Drop(SkiChirpOffer.Duplicate);
                    q = FindQueued(c.Event, c.Sign, true);
                    if (q >= 0)
                    {
                        SkiChirpCandidate old = Queue[q];
                        if (old.Merged || old.Subject == c.Subject)
                            return Drop(SkiChirpOffer.Duplicate);
                        old.Merged = true;
                        old.Subject = c.Sign;   // NewLifts links the area
                        Queue[q] = old;
                        return SkiChirpOffer.Merged;
                    }
                    break;
                case SkiChirpEvent.LocalUp:
                    if (LocalUpToday || FindQueued(c.Event) >= 0)
                        return Drop(SkiChirpOffer.Duplicate);
                    break;
                case SkiChirpEvent.Slide:
                    // one chirp per slide (Subject = the trail): a second offer of the same slide replaces a queued one only when
                    // it is more serious (Detail: road < cut off < hurt); a slide already said stays said
                    if (m_Slides.Contains(c.Subject))
                        return Drop(SkiChirpOffer.Duplicate);
                    q = FindQueued(c.Event, c.Subject, false);
                    if (q >= 0)
                    {
                        SkiChirpCandidate old = Queue[q];
                        if (c.Detail <= old.Detail)
                            return Drop(SkiChirpOffer.Duplicate);
                        old.Sign = c.Sign;   // the more serious fact may name another place
                        old.Detail = c.Detail;
                        Queue[q] = old;
                        return SkiChirpOffer.Replaced;
                    }
                    if (SlidesToday + CountQueued(c.Event) >= SkiChirpRules.SlidesPerDay)
                        return Drop(SkiChirpOffer.Limit);
                    break;
                case SkiChirpEvent.Star:
                    if (m_StarAreas.Contains(c.Sign) || FindQueued(c.Event, c.Sign, true) >= 0)
                        return Drop(SkiChirpOffer.Duplicate);
                    break;
                case SkiChirpEvent.AllClear:
                    if (m_AllClearAreas.Contains(c.Sign) || FindQueued(c.Event, c.Sign, true) >= 0)
                        return Drop(SkiChirpOffer.Duplicate);
                    break;
            }
            if (Queue.Count >= SkiChirpRules.QueueMax)
            {
                // the full queue sheds its lowest priority (the newest of the lowest); the newcomer goes when it is that one
                int worst = -1;
                for (int i = 0; i < Queue.Count; i++)
                    if (worst < 0 || SkiChirpRules.Rank(Queue[i].Event) > SkiChirpRules.Rank(Queue[worst].Event) ||
                        (Queue[i].Event == Queue[worst].Event && Queue[i].Frame >= Queue[worst].Frame))
                        worst = i;
                if (worst < 0 || SkiChirpRules.Rank(c.Event) >= SkiChirpRules.Rank(Queue[worst].Event))
                {
                    DroppedCap++;
                    return SkiChirpOffer.Limit;
                }
                Queue.RemoveAt(worst);
                DroppedCap++;
            }
            Queue.Add(c);
            return SkiChirpOffer.Queued;
        }

        private SkiChirpOffer Drop(SkiChirpOffer why)
        {
            DroppedLimit++;
            return why;
        }

        /// <summary>The power came back: a queued stop chirp of that lift goes unsent.</summary>
        public SkiChirpOffer Cancel(SkiChirpEvent e, long subject)
        {
            int q = FindQueued(e, subject, false);
            if (q < 0)
                return SkiChirpOffer.Ignored;
            Queue.RemoveAt(q);
            return SkiChirpOffer.Cancelled;
        }

        /// <summary>The next chirp to send now, removed from the queue: none while the day's cap is reached or the last one is less than
        /// SpacingHours old. Expired candidates are dropped first. Priority, then the oldest.</summary>
        public bool TryPick(long frame, out SkiChirpCandidate c)
        {
            c = default;
            for (int i = Queue.Count - 1; i >= 0; i--)
                if (frame - Queue[i].Frame > SkiResortDayRules.HoldFrames(SkiChirpRules.MaxWaitHours(Queue[i].Event)))
                {
                    Queue.RemoveAt(i);
                    DroppedExpired++;
                }
            if (Queue.Count == 0 || SentToday >= SkiChirpRules.DayCap)
                return false;
            if (LastSentFrame != long.MinValue && frame - LastSentFrame < SpacingFrames)
                return false;
            int best = 0;
            for (int i = 1; i < Queue.Count; i++)
                if (SkiChirpRules.Rank(Queue[i].Event) < SkiChirpRules.Rank(Queue[best].Event) ||
                    (Queue[i].Event == Queue[best].Event && Queue[i].Frame < Queue[best].Frame))
                    best = i;
            c = Queue[best];
            Queue.RemoveAt(best);
            return true;
        }

        /// <summary>The picked chirp went out as <paramref name="kind"/>. Counts it against every limit. When the day's cap is now reached
        /// the rest of the queue is dropped.</summary>
        public void Commit(in SkiChirpCandidate c, SkiChirpKind kind, long frame)
        {
            SentToday++;
            LastSentFrame = frame;
            SentKinds.Add(kind);
            switch (c.Event)
            {
                case SkiChirpEvent.NoPower:
                    NoPowerToday++;
                    m_NoPowerLifts.Add(c.Subject);
                    break;
                case SkiChirpEvent.SeasonOpen:
                    m_SeasonOpen.Add((c.Sign, c.Season));
                    break;
                case SkiChirpEvent.Record:
                    m_RecordAreas.Add(c.Sign);
                    break;
                case SkiChirpEvent.Powder:
                    PowderToday = true;
                    m_PowderBySeason.TryGetValue(c.Season, out int n);
                    m_PowderBySeason[c.Season] = n + 1;
                    break;
                case SkiChirpEvent.NewLift:
                    m_NewLiftAreas.Add(c.Sign);
                    break;
                case SkiChirpEvent.LocalUp:
                    LocalUpToday = true;
                    break;
                case SkiChirpEvent.Slide:
                    SlidesToday++;
                    m_Slides.Add(c.Subject);
                    break;
                case SkiChirpEvent.AllClear:
                    m_AllClearAreas.Add(c.Sign);
                    break;
                case SkiChirpEvent.Star:
                    m_StarAreas.Add(c.Sign);
                    break;
            }
            if (SentToday >= SkiChirpRules.DayCap && Queue.Count > 0)
            {
                DroppedCap += Queue.Count;
                Queue.Clear();
            }
        }

        /// <summary>The picked chirp could not go out (its subject, target or sender is gone).</summary>
        public void Discard() => DroppedGone++;
    }
}
