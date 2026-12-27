// The resort day ledger's pure rules. SkiResortDaySystem keeps one
// SkiDayArea per ski area (per Welcome Sign) in memory and feeds it from event hooks; the hub's `skiDay` binding reads it.
// NOTHING HERE IS SAVED. A load starts a fresh ledger day: counters of the day in progress are "since load" (SinceLoad) and yesterday is
// unknown until the first roll.
//   Day       one ledger day runs from 05:00 to 05:00 (SkiDayRules.ClaimStartHour): a player at 22:00 or 03:00 sees the
//             ski day that just ended. CS2 runs 12 days a year, so one game day is one calendar month.
//             DayStartFrame = the simulation frame of the last 05:00, from the frame and the time of day (TimeSystem.normalizedTime).
//             RollOf compares two day starts: the same day, the next day, or a jump (a time-skip or a backward step: yesterday unknown).
//   Counters  per area, ticked at the event (SkiDayArea): a skier at the first top handoff of the day (level, board, origin, "a trail at
//             their level from that top"), boardings and the observed wait per lift, the vertical of every lift ride (riders x rise), lessons, levels
//             gained. The skier set is capped (SkierSetCap): past it the count is a lower bound (Capped).
//   Events    a ring of the newest EventsMax per area plus the count of the rest (SkiDayEventKind). Detectors debounce state flips
//             (Debounced: a new state must hold HoldFrames before it counts), so a grid flicker is no event.
// Tests: tests/ResortBatch/ResortDayTests.cs (RD-*: day key, roll, since-load, wait, groom window, counting, caps, ring, debounce, missing
// line, the constants against SkiDayRules). The resident facts half is SkiResortDayRules.Residents.cs (tests/LiftBatch, it needs
// SkiAbilityRules). System + Unity.Mathematics only.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts SKI_DAY_EVENT (gate R17). Never renumber: the hub draws a string per kind. SeasonOpen and Record come from
    /// SkiResortDaySystem.Chirps.cs (they read the saved history with SkiChirpRules).</summary>
    public enum SkiDayEventKind : byte
    {
        None = 0,
        NoPower = 1,      // a complete lift stopped: no power (debounced, in lift hours, after it ran PowerRanHours)
        PowerBack = 2,    // that lift runs again (only after a NoPower event the same day)
        TrailThin = 3,    // a trail closed by itself (snow), not by the player (debounced, in lift hours)
        TrailBack = 4,    // that trail open again (only after a TrailThin event the same day)
        Powder = 5,       // powder day: SkiDaySystem's powder at or over PowderMarkAt after the lifts open, an open trail
        SeasonOpen = 6,   // opening day: the area opens with no ski day yet this season (H-D, SkiChirpRules.SeasonOpenState)
        Record = 7,       // record day: this month passed the bar over the busiest day on record (SkiRecordRules.Bar)
        NewLift = 8,      // a lift became complete in this session
        LocalUp = 9,      // a resident who grew up here reached the Advanced level (lesson or practice)
        // The mountain-hazard and powder-rush events. SkiDayEvent.Count is the event's number N.
        PowderRush = 10,        // powder-day rush: Count skiers stand in the longest line, at this base station (Subject)
        AvalancheControl = 11,  // morning avalanche control: Count trails open late in this area (Subject = the sign)
        HazardClosed = 12,      // an uncovered trail closed for avalanche danger (Subject = the trail; its reopening is a TrailBack)
        Avalanche = 13,         // a slide buried a stretch of this trail (Subject = the trail)
        LiftDebris = 14,        // a slide closed this lift (Subject = the lift's base station)
        BuildingsLost = 15,     // a slide destroyed Count buildings below this trail (Subject = the trail)
        StormStop = 16,         // a storm held this lift (Subject = the lift's base station)
        StormOver = 17,         // the storm eased below this lift's level, it opens again (Subject = the lift's base station; Count = the storm
                                // level left, 0 = the storm is over)
        // The slide's roads and the evening sweep.
        RoadDebris = 18,        // a slide left debris on Count streets (Subject = the first street: its Aggregated street, else the edge)
        RoadClear = 19,         // the last debris edge of that slide is clear again (Subject and Count as the RoadDebris event)
        PatrolSweep = 20,       // the evening sweep ended: Count trails swept of Total open trails (Subject = the sign)
        DangerChange = 21,      // the area's avalanche danger word moved in lift hours: Count = the new level 0..4, Total = the old (Subject = the sign)
        // The stopped lift's riders and the start of the evening sweep.
        RidersReleased = 22,    // a lift held (no power or closed) past the custody hold let Count riders off its carriers (Subject = the lift's base station)
        PatrolSweepStart = 23,  // the evening sweep began: Count open trails to sweep (Subject = the sign)
        MapSlide = 24,          // an avalanche outside the ski areas destroyed Count buildings and damaged Total (Subject = the district, the
                                // street or the building; in the nearest ski area's ledger)
        AvalancheBlast = 25,    // the player had Count waiting trails of this area blasted (Subject = the sign)
        AvalancheCannon = 26,   // the cannons of this area fired for Count trails (Subject = the sign)
    }

    /// <summary>The roll between two day starts.</summary>
    public enum SkiDayRoll : byte { Same = 0, Next = 1, Jump = 2 }

    /// <summary>One event of the ring. Subject: the lift's base station, the trail, the citizen or the sign, as a packed key.</summary>
    public struct SkiDayEvent
    {
        public SkiDayEventKind Kind;
        public int Minute;     // minute of the day, 0..1439
        public long Subject;   // SkiResortDayRules.Key of the entity
        /// <summary>The event's number N (trails open late, skiers in line, buildings destroyed). 0 for the older kinds.</summary>
        public int Count;
        /// <summary>The event's second number M (PatrolSweep: the open trails). 0 for the other kinds.</summary>
        public int Total;
        /// <summary>The event's third number (PatrolSweep: the patrol staff called in from home for tonight's sweep). 0 for
        /// the other kinds. Memory only, like the whole ledger.</summary>
        public int Extra;
    }

    /// <summary>One lift's day (per base station).</summary>
    public struct SkiDayLift
    {
        public int Rides;           // boardings
        public int Carried;         // boardings, and the riders who came on their seat from the lift below (a mid station)
        public int MaxLine;         // the most people in this lift's line at one boarding today (the line before those riders boarded)
        public int MaxLineMinute;   // when that line stood (its boarding), -1 none
    }

    /// <summary>One lodge's lunch day (per lodge): lunches started, the most skiers eating there at once and the minute that was first reached.</summary>
    public struct SkiDayLodge
    {
        public int Lunches, Peak, PeakMinute;
    }

    /// <summary>The totals a roll keeps for "Yesterday".</summary>
    public struct SkiDayTotals
    {
        public bool Known, SinceLoad;
        public int Skiers, Rides, Lessons, LevelsGained, Lunches;
        public double VerticalM;
    }

    /// <summary>A state with a debounce: a flip counts once the new state held HoldFrames.</summary>
    public struct SkiDebounced
    {
        public bool Known, State, Pending;
        public long Since;         // frame the pending state was first seen
        public long StateSince;    // frame the current State began (first seen at Known)
    }

    /// <summary>One ski area's ledger day (memory only). Main thread.</summary>
    public sealed class SkiDayArea
    {
        public readonly int[] Levels = new int[SkiResortDayRules.LevelCount];
        public readonly int[] NoLevel = new int[SkiResortDayRules.LevelCount];
        public int Skiers, Boarders, Residents, Tourists, Rides, Lessons, LevelsGained;
        /// <summary>Lunches started today in this area's lodges (a party member counts one each), and per lodge.</summary>
        public int Lunches;
        public readonly Dictionary<long, SkiDayLodge> LodgeLunches = new Dictionary<long, SkiDayLodge>();
        public double VerticalM;
        public int LastBoardMinute = -1;
        public bool Capped, SinceLoad;
        public SkiDayTotals Yesterday;
        public readonly HashSet<long> Seen = new HashSet<long>();
        /// <summary>the skiers of Seen already counted in NoLevel today (a skier counted at boarding gets its no-level mark at the top).</summary>
        public readonly HashSet<long> NoLevelSeen = new HashSet<long>();
        public readonly Dictionary<long, SkiDayLift> Lifts = new Dictionary<long, SkiDayLift>();
        public readonly List<SkiDayEvent> Events = new List<SkiDayEvent>(SkiResortDayRules.EventsMax);
        public int MoreEvents;
        /// <summary>Per-day memory of the detectors: lifts and trails that had a stop event today (so "running again" follows a stop only),
        /// and whether the powder event fired.</summary>
        public readonly HashSet<long> StoppedToday = new HashSet<long>();
        public bool PowderToday;
        /// <summary>The powder-rush check ran today (once, at the first pass from 09:30; log line only, no ledger kind).</summary>
        public bool RushChecked;
        /// <summary>The longest line seen at a base station from 09:00 to the check (SkiDayRules.RushWatchStep), its minute, and the
        /// samples taken. Memory only, cleared with the day.</summary>
        public int RushMax, RushMaxMinute = -1, RushSamples;
        /// <summary>Snapshots, not counters (Clear keeps them): trails groomed since yesterday's close of the groomed-kind trails (-1 unknown),
        /// the summit's snowfall over the last 24 hours (whole cm, -1 unknown), trails open at the last detector pass.</summary>
        public int Groomed = -1, Groomable, NewSnowCm = -1, OpenTrails;
        /// <summary>The snow depth at the summit at the same read as NewSnowCm, whole cm, -1 unknown. For the records.</summary>
        public int SummitDepthCm = -1;
        /// <summary>The most lift rise one skier has skied down today, m, and that citizen's key (0 = none). For the records.</summary>
        public float MostVerticalM;
        public long MostVerticalBy;
        /// <summary>Groomed counts tonight's shift (SkiResortDayRules.GroomTonight), not last night's. Memory only.</summary>
        public bool GroomTonight;
        /// <summary>The area's avalanche danger level of the last event or the first read (0..4, -1 = not read yet), and a new level that
        /// waits for its hold since that frame (SkiResortDayRules.DangerStep, -1 none). Memory only.</summary>
        public int DangerSeen = -1, DangerPending = -1;
        public long DangerPendingSince;

        /// <summary>A skier at its first boarding of the day here, or
        /// at a top handoff when it was never seen boarding. False when it was already counted today (or the set is full).</summary>
        public bool NoteSkier(long key, int level, bool board, bool tourist, bool hasLevel)
        {
            if (Seen.Contains(key))
            {
                // counted at its first boarding (SkiResortDaySystem.NoteBoardedSkier, hasLevel true); its first top handoff then
                // adds only "no trail of its level from this top", once a day
                if (!hasLevel && NoLevelSeen.Add(key))
                    NoLevel[math.clamp(level, 0, SkiResortDayRules.LevelCount - 1)]++;
                return false;
            }
            if (Seen.Count >= SkiResortDayRules.SkierSetCap)
            {
                Capped = true;
                return false;
            }
            Seen.Add(key);
            int l = math.clamp(level, 0, SkiResortDayRules.LevelCount - 1);
            Skiers++;
            Levels[l]++;
            if (!hasLevel && NoLevelSeen.Add(key))
                NoLevel[l]++;
            if (board)
                Boarders++;
            if (tourist)
                Tourists++;
            else
                Residents++;
            return true;
        }

        /// <summary><paramref name="count"/> boardings at one lift; <paramref name="line"/> = the people in its line just before them (the longest line of the day is kept).</summary>
        public void NoteRides(long lift, int count, int line, int minute)
        {
            if (count <= 0)
                return;
            Rides += count;
            LastBoardMinute = minute;
            Lifts.TryGetValue(lift, out SkiDayLift t);
            if (t.Rides == 0)
                t.MaxLineMinute = -1;
            t.Rides += count;
            t.Carried += count;
            if (line > t.MaxLine)
            {
                t.MaxLine = line;
                t.MaxLineMinute = minute;
            }
            Lifts[lift] = t;
        }

        /// <summary><paramref name="count"/> riders went on with this lift on their seats, over a mid station. Their boarding counted at the lift below, so the
        /// day's rides stay.</summary>
        public void NoteRodeOn(long lift, int count)
        {
            if (count <= 0)
                return;
            if (!Lifts.TryGetValue(lift, out SkiDayLift t))
                t.MaxLineMinute = -1;
            t.Carried += count;
            Lifts[lift] = t;
        }

        public void NoteVertical(double dropM)
        {
            if (dropM > 0.0 && !double.IsInfinity(dropM))
                VerticalM += dropM;
        }

        /// <summary><paramref name="riders"/> boarded a lift that rises <paramref name="riseM"/> (top station minus base station
        /// height): the day's vertical grows by riders × rise, the way a resort counts its vertical (per lift ride). Before, only the
        /// visible ski-downs added their drop, so a day of hidden laps read 7 mi over 358 rides beside 33 mi over 252. A falling or
        /// unknown rise adds nothing.</summary>
        public void NoteRideVertical(int riders, double riseM)
        {
            if (riders > 0 && riseM > 0.0 && !double.IsInfinity(riseM) && !double.IsNaN(riseM))
                VerticalM += riders * riseM;
        }

        public void NoteLessons(int count)
        {
            if (count > 0)
                Lessons += count;
        }

        /// <summary>One lunch started at <paramref name="lodge"/> (a packed entity key); <paramref name="atOnce"/> = the skiers eating there now,
        /// this one included. The lodge's peak is the highest value and the minute it was first reached (the "fullest today" rule).</summary>
        public void NoteLunch(long lodge, int atOnce, int minute)
        {
            if (lodge == 0L)
                return;
            Lunches++;
            LodgeLunches.TryGetValue(lodge, out SkiDayLodge t);
            t.Lunches++;
            if (atOnce > t.Peak)
            {
                t.Peak = atOnce;
                t.PeakMinute = minute;
            }
            LodgeLunches[lodge] = t;
        }

        /// <summary>The lodge with the most lunches today (ties: the lower key). False when nobody lunched.</summary>
        public bool BusiestLodge(out long lodge, out SkiDayLodge day)
        {
            lodge = 0;
            day = default;
            foreach (KeyValuePair<long, SkiDayLodge> p in LodgeLunches)
                if (p.Value.Lunches > day.Lunches || (p.Value.Lunches == day.Lunches && day.Lunches > 0 && p.Key < lodge))
                {
                    lodge = p.Key;
                    day = p.Value;
                }
            return day.Lunches > 0;
        }

        public void NoteLevelsGained(int steps)
        {
            if (steps > 0)
                LevelsGained += steps;
        }

        /// <summary>Newest first; the ring keeps EventsMax and counts the rest.</summary>
        public void AddEvent(SkiDayEventKind kind, int minute, long subject, int count = 0, int total = 0, int extra = 0)
        {
            Events.Insert(0, new SkiDayEvent { Kind = kind, Minute = minute, Subject = subject, Count = count, Total = total, Extra = extra });
            if (Events.Count > SkiResortDayRules.EventsMax)
            {
                Events.RemoveAt(Events.Count - 1);
                MoreEvents++;
            }
        }

        /// <summary>The lift that carried the most riders today (ties: the lower key). False when nobody rode.</summary>
        public bool Busiest(out long lift, out int rides)
        {
            lift = 0;
            rides = 0;
            foreach (KeyValuePair<long, SkiDayLift> p in Lifts)
                if (p.Value.Carried > rides || (p.Value.Carried == rides && rides > 0 && p.Key < lift))
                {
                    lift = p.Key;
                    rides = p.Value.Carried;
                }
            return rides > 0;
        }

        /// <summary>The lift with the longest line today, in people (ties: the lower key). False when no line held anyone.</summary>
        public bool LongestLine(out long lift, out int line, out int minute)
        {
            lift = 0;
            line = 0;
            minute = -1;
            foreach (KeyValuePair<long, SkiDayLift> p in Lifts)
                if (p.Value.MaxLine > line || (p.Value.MaxLine == line && line > 0 && p.Key < lift))
                {
                    lift = p.Key;
                    line = p.Value.MaxLine;
                    minute = p.Value.MaxLineMinute;
                }
            return line > 0;
        }

        /// <summary>The totals of today, as Yesterday would keep them.</summary>
        public SkiDayTotals Totals() => new SkiDayTotals
        {
            Known = true, SinceLoad = SinceLoad, Skiers = Skiers, Rides = Rides, Lessons = Lessons, LevelsGained = LevelsGained, Lunches = Lunches, VerticalM = VerticalM,
        };

        /// <summary>The day rolls: today becomes yesterday (Next), or yesterday is unknown (a Jump); every counter of the new day starts at 0.
        /// <paramref name="sinceLoad"/> marks the new day as partial (only the first day after a load is).</summary>
        public void Roll(SkiDayRoll roll, bool sinceLoad)
        {
            Yesterday = roll == SkiDayRoll.Next ? Totals() : default;
            Clear(sinceLoad);
        }

        /// <summary>One skier has <paramref name="dayM"/> of lift rise today. The first one at a height keeps it.</summary>
        public void NoteMostVertical(long citizen, float dayM)
        {
            if (!(dayM > MostVerticalM))
                return;
            MostVerticalM = dayM;
            MostVerticalBy = citizen;
        }

        /// <summary>Every counter of the day at 0. Yesterday is kept.</summary>
        public void Clear(bool sinceLoad)
        {
            Array.Clear(Levels, 0, Levels.Length);
            Array.Clear(NoLevel, 0, NoLevel.Length);
            Skiers = Boarders = Residents = Tourists = Rides = Lessons = LevelsGained = Lunches = 0;
            LodgeLunches.Clear();
            VerticalM = 0.0;
            MostVerticalM = 0f;
            MostVerticalBy = 0;
            LastBoardMinute = -1;
            Capped = false;
            SinceLoad = sinceLoad;
            Seen.Clear();
            NoLevelSeen.Clear();
            Lifts.Clear();
            Events.Clear();
            MoreEvents = 0;
            StoppedToday.Clear();
            PowderToday = false;
            RushChecked = false;
            RushMax = RushSamples = 0;
            RushMaxMinute = -1;
        }
    }

    public static partial class SkiResortDayRules
    {
        /// <summary>TimeSystem.kTicksPerDay (TimeSystem.cs:18, 1.7.0f1) = SkiDayRules.TicksPerDay.</summary>
        public const int DayFrames = 262144;
        public const double FramesPerHour = DayFrames / 24.0;
        /// <summary>The ledger day rolls here (SkiDayRules.ClaimStartHour, ResortBatch RD-K checks the copy).</summary>
        public const double RollHour = 5.0;
        /// <summary>SkiDayRules.LiftsOpenHour / CloseHour / NightCloseHour (copies, RD-K).</summary>
        public const double LiftsOpenHour = 9.0, CloseHour = 16.5, NightCloseHour = 22.0;
        /// <summary>SkiDayRules.PowderMarkAt (copy, RD-K): the hub's "Powder day" hint.</summary>
        public const double PowderMarkAt = 0.5;
        /// <summary>A load later than this into the ledger day makes the day "since load" (a load at 05:00 sharp misses nothing).</summary>
        public const double SinceLoadGraceHours = 0.25;
        /// <summary>Levels Beginner / Intermediate / Advanced / Expert (SkiCarrierRules.TierCount).</summary>
        public const int LevelCount = 4;
        /// <summary>The Advanced level (LocalUp).</summary>
        public const int LevelAdvanced = 2;
        /// <summary>Events kept per area and day: the card lists them all (the ledger is memory only, one day).</summary>
        public const int EventsMax = 12;
        /// <summary>Different skiers remembered per area and day (memory bound; past it the count is a lower bound).</summary>
        public const int SkierSetCap = 50000;
        /// <summary>The missing line: a level whose skiers found no trail at their level from the lift top (design 1.4, estimates).</summary>
        public const float MissingShare = 0.5f;
        public const int MissingMin = 10;
        /// <summary>A lift's power flip must hold this long: about 3 in-game minutes, just over the lift's own 512-frame guard against grid
        /// flicker (LiftServedRule.PowerBackHoldFrames). So a stop with riders on the chairs is listed while the hub's band shows it.</summary>
        public const double PowerHoldHours = 0.05;
        /// <summary>A lift must have run this long before a stop is an event (design 3.3 event 1).</summary>
        public const double PowerRanHours = 1.0;
        /// <summary>A trail's open flip must hold this long.</summary>
        public const double TrailHoldHours = 0.5;

        public static long HoldFrames(double hours) => (long)math.round(hours * FramesPerHour);

        /// <summary>An entity as a pure key (Index, Version). 0 is Entity.Null.</summary>
        public static long Key(int index, int version) => ((long)index << 32) | (uint)version;

        public static int IndexOfKey(long key) => (int)(key >> 32);
        public static int VersionOfKey(long key) => (int)(key & 0xFFFFFFFFL);

        /// <summary>Hours since the last 05:00, 0..24, from the time of day (0..1). NaN reads as 0. The float time of day for 05:00 sits a
        /// hair below it (5/24 has no exact float), so a value within RollSnapHours below 24 snaps to 0: 05:00 is hour 0, not hour 23.99999
        /// of the day before (RD-1).</summary>
        public static double HoursIntoDay(float timeOfDay)
        {
            double h = double.IsNaN(timeOfDay) ? 0.0 : timeOfDay * 24.0 - RollHour;
            h %= 24.0;
            if (h < 0.0)
                h += 24.0;
            return h >= 24.0 - RollSnapHours ? 0.0 : h;
        }

        /// <summary>The float slack of HoursIntoDay at the roll: 1e-5 h is 0.1 frame (the float step of a time of day near 0.2 is ~4e-7 h).</summary>
        public const double RollSnapHours = 1e-5;

        /// <summary>The hour of the day, 0..24.</summary>
        public static double HourOf(float timeOfDay)
        {
            double h = double.IsNaN(timeOfDay) ? 0.0 : (timeOfDay * 24.0) % 24.0;
            return h < 0.0 ? h + 24.0 : h;
        }

        /// <summary>The minute of the day, 0..1439.</summary>
        public static int MinuteOf(float timeOfDay) => math.clamp((int)math.floor(HourOf(timeOfDay) * 60.0), 0, 1439);

        /// <summary>The minute of the day at an earlier frame (a debounced flip is dated when it began, not when it was confirmed).</summary>
        public static int MinuteAt(int nowMinute, long nowFrame, long thenFrame)
        {
            long back = (long)math.round(math.max(0L, nowFrame - thenFrame) * 60.0 / FramesPerHour);
            return (int)(((nowMinute - back) % 1440 + 1440) % 1440);
        }

        /// <summary>The simulation frame of the last 05:00.</summary>
        public static long DayStartFrame(uint frame, float timeOfDay) => frame - (long)math.round(HoursIntoDay(timeOfDay) * FramesPerHour);

        /// <summary>Two day starts: the same ledger day (closer than half a day), the next one (half a day to a day and a half later), or a
        /// jump (further, or backward).</summary>
        public static SkiDayRoll RollOf(long dayStart, long nowStart)
        {
            long d = nowStart - dayStart;
            if (Math.Abs(d) < DayFrames / 2)
                return SkiDayRoll.Same;
            return d > 0 && d < DayFrames + DayFrames / 2 ? SkiDayRoll.Next : SkiDayRoll.Jump;
        }

        /// <summary>A ledger day that began before the load is partial (its counters are "since load").</summary>
        public static bool SinceLoad(double hoursIntoDayAtLoad) => hoursIntoDayAtLoad > SinceLoadGraceHours;

        /// <summary>The day event when the area's avalanche danger word moves: both levels known (0..4), different, and in lift hours
        /// (a night move is read at the next pass in lift hours, against the level the last event or the morning saw).</summary>
        public static bool DangerEvent(int seen, int now, bool inLiftHours) => inLiftHours && seen >= 0 && now >= 0 && seen != now;

        /// <summary>A trail that closes in lift hours is the day's "closed: thin snow" event only in the open season. Out of it a
        /// close is the season's end, not news (a July "thin snow" line on a summit cat track read as absurd).</summary>
        public static bool ThinEvent(bool inLiftHours, bool openSeason) => inLiftHours && openSeason;

        /// <summary>The lift hours: LiftsOpenHour to the close (the night run's later close when it is open, else <paramref name="dayClose"/>,
        /// SkiDaylightSystem.DayClose).</summary>
        public static bool InLiftHours(double hour, bool nightRunOpen, double dayClose = CloseHour) =>
            hour >= LiftsOpenHour && hour < (nightRunOpen ? NightCloseHour : dayClose);

        /// <summary>the nights split at midday. The snow model grooms only in the dark (TrailSnowRules, the first dark step
        /// after its plan gap), and in early winter the dark comes before the close: a window from the close read "0 of 4" while
        /// the groomers drove. Midday lies between any two nights, so a stamp belongs to the night it was made in.</summary>
        public const double GroomSplitHour = 12.0;

        /// <summary>"Groomed last night" counts grooming from yesterday's midday to today's (GroomSplitHour): the night before this day.</summary>
        public static long GroomWindowStart(long dayStart) => dayStart - HoldFrames(RollHour + 24.0 - GroomSplitHour);

        /// <summary>"Grooming tonight" counts grooming since today's midday (GroomSplitHour): this evening's and tonight's passes.</summary>
        public static long GroomTonightStart(long dayStart) => dayStart + HoldFrames(GroomSplitHour - RollHour);

        /// <summary>a calendar jump of more than this many game days (TimeSystem year + normalizedDate, in days of the year's
        /// daysPerYear) inside one frame day is a new day. A ledger day moves the calendar by one game day at most (a month under the
        /// vanilla TimeSettingsPrefab m_DaysPerYear 12); a date set by a mod or a test (July to October) moved the calendar but not the
        /// frame, and July's events stood in October's card.</summary>
        public const double DateJumpDays = 1.5;

        /// <summary>The calendar moved more than DateJumpDays game days since the ledger day began (either way). Unknown (not finite) or
        /// no days per year: false.</summary>
        public static bool DateJumped(double yearsAtDayStart, double yearsNow, int daysPerYear)
        {
            if (daysPerYear <= 0 || double.IsNaN(yearsAtDayStart) || double.IsInfinity(yearsAtDayStart) || double.IsNaN(yearsNow) || double.IsInfinity(yearsNow))
                return false;
            return Math.Abs(yearsNow - yearsAtDayStart) * daysPerYear > DateJumpDays;
        }

        /// <summary>The Today card's grooming row reads tonight's shift once the area's lifts closed after a day with rides (the hour past the
        /// area's close: <paramref name="nightRunOpen"/> picks NightCloseHour, else <paramref name="dayClose"/>), else last night's. The hub's twin: TodayCard groomTonight
        /// (lifts closed for the night and rides today). A day without rides keeps "last night" (there was no day to groom after).</summary>
        public static bool GroomTonight(double hoursIntoDay, bool nightRunOpen, int rides, double dayClose = CloseHour) =>
            rides > 0 && hoursIntoDay >= (nightRunOpen ? NightCloseHour : dayClose) - RollHour;

        /// <summary>A grooming stamp in [<paramref name="since"/>, <paramref name="until"/>) (until &lt;= 0: no upper end). Last night's window
        /// ends where tonight's starts, so tonight's passes never read as last night's.</summary>
        public static bool GroomedBetween(int groomFrame, long since, long until) =>
            GroomedSince(groomFrame, since) && (until <= 0 || (long)unchecked((uint)groomFrame) < until);

        /// <summary>A grooming stamp (SkiTrailSnow.m_GroomFrame, a frame cast to int; 0 = never) at or after <paramref name="since"/>.</summary>
        public static bool GroomedSince(int groomFrame, long since) =>
            groomFrame != 0 && (since <= 0 || (long)unchecked((uint)groomFrame) >= since);

        /// <summary>A trail counts as groomed when at least half its segments were.</summary>
        public static bool TrailGroomed(int groomedSegments, int segments) => segments > 0 && groomedSegments * 2 >= segments;

        /// <summary>The powder event's test (SkiDayRules.PowderMark): NaN (unknown) is no powder.</summary>
        public static bool PowderDay(double powder) => !double.IsNaN(powder) && powder >= PowderMarkAt;

        /// <summary>One of the top's candidate trails has the skier's band (level + 1: Beginner green ... Expert double black).</summary>
        public static bool HasLevelTrail(IReadOnlyList<sbyte> bands, int level)
        {
            if (bands == null)
                return false;
            int want = level + 1;
            for (int i = 0; i < bands.Count; i++)
                if (bands[i] == want)
                    return true;
            return false;
        }

        /// <summary>The missing line: the level with the largest share of skiers who found no trail at their level, when that share is at
        /// least MissingShare and the level had at least MissingMin skiers (ties: the lower level). -1 none.</summary>
        public static int MissingLevel(int[] levels, int[] noLevel)
        {
            int best = -1;
            float bestShare = 0f;
            if (levels == null || noLevel == null)
                return -1;
            for (int l = 0; l < math.min(levels.Length, noLevel.Length); l++)
            {
                if (levels[l] < MissingMin)
                    continue;
                float share = noLevel[l] / (float)levels[l];
                if (share >= MissingShare && share > bestShare)
                {
                    best = l;
                    bestShare = share;
                }
            }
            return best;
        }

        /// <summary>One detector step. The first observation sets the state (no flip). A new state counts once it held
        /// <paramref name="holdFrames"/>: then State flips and true returns.</summary>
        public static bool Step(ref SkiDebounced d, bool now, long frame, long holdFrames)
        {
            if (!d.Known)
            {
                d.Known = true;
                d.State = now;
                d.Pending = false;
                d.StateSince = frame;
                return false;
            }
            if (now == d.State)
            {
                d.Pending = false;
                return false;
            }
            if (!d.Pending)
            {
                d.Pending = true;
                d.Since = frame;
            }
            if (frame - d.Since < holdFrames)
                return false;
            d.State = now;
            d.Pending = false;
            d.StateSince = d.Since;
            return true;
        }

        /// <summary>The StateSince a lift's power watch starts with. A lift seen at the ledger's first map after a load ran before the load
        /// (for how long is not saved), so it counts as having run PowerRanHours: a stop soon after the load is the day's event. A lift seen
        /// later (built in this session) runs from now.</summary>
        public static long FirstSeenSince(long frame, bool atLoad) => atLoad ? frame - HoldFrames(PowerRanHours) : frame;

        /// <summary>The danger word's own debounce: a new level counts once it held this long, so a value on a word boundary does not
        /// list two moves. The event is dated to when the new level was first seen, the time the hub's row first showed it.</summary>
        public const double DangerHoldHours = 0.25;

        /// <summary>One pass of the danger watch. <paramref name="seen"/> = the level of the last event or the first read (-1 not read
        /// yet), <paramref name="pending"/> and <paramref name="pendingSince"/> = a new level waiting for its hold (-1 none). True when a
        /// held move is the day's event: then <paramref name="seen"/> has the new level and <paramref name="pendingSince"/> the frame it
        /// began. Outside lift hours a move waits for the next pass in lift hours (DangerEvent). A level not known changes nothing.</summary>
        public static bool DangerStep(ref int seen, ref int pending, ref long pendingSince, int now, bool inLiftHours, long frame)
        {
            if (now < 0)
                return false;
            if (seen < 0)
            {
                seen = now;
                pending = -1;
                return false;
            }
            if (!DangerEvent(seen, now, inLiftHours))
            {
                pending = -1;
                return false;
            }
            if (pending != now)
            {
                pending = now;
                pendingSince = frame;
            }
            if (frame - pendingSince < HoldFrames(DangerHoldHours))
                return false;
            seen = now;
            pending = -1;
            return true;
        }

        /// <summary>A lift's flip to "not running" is a NoPower event in lift hours after it ran at least PowerRanHours.</summary>
        public static bool NoPowerEvent(bool inLiftHours, long ranFrames) => inLiftHours && ranFrames >= HoldFrames(PowerRanHours);

        /// <summary>A storm hold (StormStop, held) or its release (StormOver) reaches the ledger only in the area's lift hours: a hold at night
        /// changes nothing a player sees (the lifts are shut anyway). The release only for a lift whose hold was recorded today (StoppedToday),
        /// so an "open again" never shows without its "closed". A lift that is closed anyway (<paramref name="closed"/>: its ski area has no
        /// open trail) is not stopped by a storm.</summary>
        public static bool StormEvent(bool inLiftHours, bool stoppedToday, bool held, bool closed) => inLiftHours && (held ? !closed : stoppedToday);

        /// <summary>A trail's danger closure (closing) or its reopening reaches the ledger only in the area's lift hours (the NoPower and TrailThin
        /// rule); a reopening also only for a trail stopped today.</summary>
        public static bool TrailHazardEvent(bool inLiftHours, bool closing, bool stoppedToday) => inLiftHours && (closing || stoppedToday);

        /// <summary>A level step is LocalUp when a resident who grew up here crosses into Advanced.</summary>
        public static bool LocalUpEvent(bool local, int levelBefore, int levelAfter) =>
            local && levelBefore < LevelAdvanced && levelAfter >= LevelAdvanced;
    }
}
