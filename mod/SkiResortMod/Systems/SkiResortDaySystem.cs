// The resort day ledger: one memory-only day per ski area for the
// hub's "Skiers today" fold, the "Today on the mountain" card and the chirps. NOTHING IS SAVED: no component,
// no buffer, no saved type. A load starts a fresh ledger day; a day that began before the load is "since load" (SkiDayArea.SinceLoad), and
// "Yesterday" is unknown until the first roll. Pure rules and the per-area tally: SkiResortDayRules.cs (ResortBatch RD-*).
//   Day       rolls at 05:00 (SkiResortDayRules.RollOf on the day start from the frame and the time of day), checked at every hook and pass.
//   Hooks     one call each from the system that sees the event (main thread, O(1), never per frame; each wraps its own try so a ledger fault
//             never reaches the caller):
//               SkiCarrierSystem.OnTopHandoff  -> NoteSkier    (first top handoff of the day: level, board, origin, a trail at the level)
//               SkiCarrierSystem.Finish        -> NoteRunDone  (the first finished run note; "vertical skied" counts per lift ride in NoteBoarded)
//               SkiCarrierSystem.ApplyPractice -> NoteLevelUp  (a practice day moved a resident up a level)
//               SkiRiderSystem.BoardFrom       -> NoteBoarded  (boardings at a base station and the longest line)
//               SkiRiderSystem.SeatLunch       -> NoteLunch    (lunches per area and lodge, the lodge's most at once)
//               SkiLiftTicketSystem.ApplyResults / ApplyAbility -> NoteLessons / NoteLevelUp
//   Areas     a station -> sign map from SkiResortAttractivenessSystem's lift views (re-copied when its recompute count moves); a run's
//             area from its score view; a citizen's area today from its first handoff or lesson (level-ups land there).
//   Detectors every pass (GameSimulation, interval 512 = about 8.5 s at 1x): lift power (NoPower / PowerBack), lift completion (NewLift),
//             trail open state without the player's Close (TrailThin / TrailBack), powder (SkiDaySystem's area powder). Debounced
//             (SkiResortDayRules.Step). Hourly: "groomed last night" (SkiTrailSnow groom stamps) and the summit's new snow (snow report).
//   Hub       SkiResortHubUISystem.SkiDay.cs reads Revision / CopyAreaSigns / TryGetArea for the `skiDay` binding.
// Logs: "Day [ledger] armed" once per load, "Day [ledger] first ..." once per kind and load, one "Day [ledger] day ended" line per area at a
// roll, "Day [cost]" (pass max / p99, hook calls and time) at each roll, "!!!" once on an exception (the ledger is off until the next load).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Game;
using Game.Citizens;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortDaySystem : GameSystemBase
    {
        private const int CostRing = 512;
        /// <summary>The citizen -> area memory of the day is dropped whole past this many entries (memory bound; level-ups then go unplaced).</summary>
        private const int SkierAreaCap = 200000;

        /// <summary>The live instance for the hooks (SkiCarrierSystem, SkiRiderSystem, SkiLiftTicketSystem). Null before OnCreate and after
        /// OnDestroy.</summary>
        internal static SkiResortDaySystem Current { get; private set; }

        private struct LiftWatch
        {
            public Entity Sign;
            public bool Complete, CompleteKnown;
            public SkiDebounced Power;
            public int SeenPass;
        }

        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiDaySystem m_SkiDays;
        private SkiDaylightSystem m_Daylight;
        private SkiLiftChargeSystem m_LiftCharge;   // a lift closed with its ski area (StormEvent)
        private SkiSeasonSystem m_Seasons;     // the area's open season for TrailThin (SkiResortDayRules.ThinEvent)
        private SkiSnowReportSystem m_SnowReport;

        private bool m_Armed, m_Disabled, m_DayKnown, m_DaySinceLoad, m_MapBuilt;
        private ErrorLatch m_Error;
        private uint m_LoadFrame;
        private long m_DayStart;
        /// <summary>the calendar (TimeSystem year + normalizedDate) when the ledger day began; NaN before Arm. A date jump rolls the day.</summary>
        private double m_DayYears = double.NaN, m_JumpPending = double.NaN;
        private SkiCarrierSystem m_Carriers;   // the level of a skier counted at its first boarding (SkiCarrierSystem.LevelOf)
        private long m_LastHourly = long.MinValue;
        private int m_SeenRecomputes = int.MinValue, m_Pass;
        private readonly Dictionary<Entity, SkiDayArea> m_Areas = new Dictionary<Entity, SkiDayArea>();
        private readonly List<Entity> m_Signs = new List<Entity>(8), m_SignScratch = new List<Entity>(8);
        private readonly Dictionary<Entity, Entity> m_StationSign = new Dictionary<Entity, Entity>();
        // A base station's lift rise in meters (top station height minus base station height, the largest when lifts share a base):
        // the day's vertical per ride (NoteBoarded)
        private readonly Dictionary<Entity, float> m_BaseRise = new Dictionary<Entity, float>();
        private readonly HashSet<Entity> m_SeenStations = new HashSet<Entity>(), m_KnownSigns = new HashSet<Entity>();
        private readonly Dictionary<long, Entity> m_SkierArea = new Dictionary<long, Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_Views = new List<SkiResortAttractivenessSystem.LiftScoreView>(32);
        private readonly Dictionary<(Entity, Entity), LiftWatch> m_LiftWatch = new Dictionary<(Entity, Entity), LiftWatch>();
        private readonly List<(Entity, Entity)> m_LiftGone = new List<(Entity, Entity)>();
        private readonly Dictionary<Entity, List<Entity>> m_AreaTrails = new Dictionary<Entity, List<Entity>>();
        private readonly Dictionary<Entity, SkiDebounced> m_TrailWatch = new Dictionary<Entity, SkiDebounced>();
        private readonly List<Entity> m_RunScratch = new List<Entity>(64), m_StationScratch = new List<Entity>(16);
        private readonly HashSet<Entity> m_TrailGone = new HashSet<Entity>();

        // counters since the load (logs, DevRead)
        private long m_Unmapped, m_LevelUpsUnplaced, m_HookCalls;
        private double m_HookMs, m_HookMaxMs;
        private readonly double[] m_PassCost = new double[CostRing];
        private int m_PassCount;
        private bool m_FirstSkier, m_FirstRide, m_FirstRun, m_FirstLesson, m_FirstLevelUp, m_FirstEvent;

        /// <summary>Moves whenever a number the hub shows may have changed (the hub pushes `skiDay` on a move).</summary>
        internal int Revision { get; private set; }

        /// <summary>The ledger runs (a game, not the Editor; no exception this load; the day is known).</summary>
        internal bool Ready => m_Armed && !m_Disabled && m_DayKnown;

        /// <summary>The minute of the day now (0..1439), -1 while not ready.</summary>
        internal int MinuteNow => Ready ? SkiResortDayRules.MinuteOf(m_Time.normalizedTime) : -1;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 512;

        private ComponentLookup<Game.Objects.Transform> m_StationTransformRO;   // the base rise (no wait on the move jobs)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_StationTransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_SnowReport = World.GetOrCreateSystemManaged<SkiSnowReportSystem>();
            Current = this;
            Mod.Log.Info($"{nameof(SkiResortDaySystem)} created — the resort day ledger (memory only, rolls at 05:00, nothing saved)");
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;   // no hook counts into the old city's ledger while the new one loads
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Reset();
            m_Armed = mode == GameMode.Game;
            m_LoadFrame = m_Simulation.frameIndex;
        }

        private void Reset()
        {
            m_Armed = m_Disabled = m_DayKnown = m_DaySinceLoad = m_MapBuilt = false;
            m_DayStart = 0;
            m_DayYears = double.NaN;
            m_LastHourly = long.MinValue;
            m_SeenRecomputes = int.MinValue;
            m_Pass = 0;
            m_Areas.Clear();
            m_Signs.Clear();
            m_StationSign.Clear();
            m_BaseRise.Clear();
            m_RushMaxAt.Clear();
            m_SeenStations.Clear();
            m_KnownSigns.Clear();
            m_SkierArea.Clear();
            m_Views.Clear();
            m_LiftWatch.Clear();
            m_AreaTrails.Clear();
            m_TrailWatch.Clear();
            m_Unmapped = m_LevelUpsUnplaced = m_HookCalls = 0;
            m_HookMs = m_HookMaxMs = 0.0;
            m_PassCount = 0;
            m_FirstSkier = m_FirstRide = m_FirstRun = m_FirstLesson = m_FirstLevelUp = m_FirstEvent = false;
            ResetSeasonWatch();
            ResetNotes();
            Revision++;
        }

        // ================================================================ the hub's read side

        /// <summary>The areas of the ledger, in (Index, Version) order. Clears <paramref name="into"/>.</summary>
        internal void CopyAreaSigns(List<Entity> into)
        {
            into.Clear();
            if (Ready)
                into.AddRange(m_Signs);
        }

        internal bool TryGetArea(Entity sign, out SkiDayArea area)
        {
            area = null;
            return Ready && m_Areas.TryGetValue(sign, out area);
        }

        internal static Entity EntityOf(long key) => key == 0
            ? Entity.Null
            : new Entity { Index = SkiResortDayRules.IndexOfKey(key), Version = SkiResortDayRules.VersionOfKey(key) };

        private static long KeyOf(Entity e) => e == Entity.Null ? 0L : SkiResortDayRules.Key(e.Index, e.Version);

        // ================================================================ hooks

        /// <summary>SkiCarrierSystem.OnTopHandoff: a skier left the top of the lift whose top station this is, on a run or a transfer. Counted once
        /// per skier, area and day: level (0..3), board, origin (the citizen's Tourist flag), and whether a trail of its level started there.</summary>
        internal void NoteSkier(Entity creature, Entity topStation, int level, bool board, bool hasLevel)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                if (!m_StationSign.TryGetValue(topStation, out Entity sign) || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                long key = SkierKey(creature, out bool tourist);
                if (area.NoteSkier(key, level, board, tourist, hasLevel))
                {
                    if (!m_SkierArea.ContainsKey(key))
                    {
                        if (m_SkierArea.Count >= SkierAreaCap)
                            m_SkierArea.Clear();
                        m_SkierArea[key] = sign;
                    }
                    Revision++;
                    if (!m_FirstSkier)
                    {
                        m_FirstSkier = true;
                        m_NoteSkier = new FirstNote { Pending = true, Sign = sign, A = topStation, I = level, X = board, Y = tourist, Z = hasLevel };
                    }
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteSkier));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteSkier));
            }
        }

        /// <summary>SkiRiderSystem.BoardFrom, a rider from the line boarded at <paramref name="baseStation"/>: a skier of the day
        /// counts here, at its first boarding (its level and board by the handoff's rule, SkiCarrierSystem.LevelOf), so "Skiers today"
        /// never reads 0 beside the rides. Its first top handoff (NoteSkier) then adds only the no-level mark. A rider already seen today
        /// costs one set lookup.</summary>
        internal void NoteBoardedSkier(Entity creature, Entity baseStation)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || creature == Entity.Null)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                if (!m_StationSign.TryGetValue(baseStation, out Entity sign) || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                long key = SkierKey(creature, out bool tourist);
                if (area.Seen.Contains(key))
                    return;
                if (m_Carriers == null)
                    m_Carriers = World.GetExistingSystemManaged<SkiCarrierSystem>();
                int flags = 0;
                int level = m_Carriers != null ? m_Carriers.LevelOf(creature, out flags) : -1;
                if (level < 0)
                    return;   // no resident body (or no carrier system): its top handoff counts it
                if (area.NoteSkier(key, level, (flags & 1) != 0, tourist, true))
                {
                    if (!m_SkierArea.ContainsKey(key))
                    {
                        if (m_SkierArea.Count >= SkierAreaCap)
                            m_SkierArea.Clear();
                        m_SkierArea[key] = sign;
                    }
                    Revision++;
                    if (!m_FirstSkier)
                    {
                        m_FirstSkier = true;
                        m_NoteSkier = new FirstNote { Pending = true, Sign = sign, A = baseStation, I = level, J = 1, X = (flags & 1) != 0, Y = tourist, Z = true };
                    }
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteBoardedSkier));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteBoardedSkier));
            }
        }

        /// <summary>SkiCarrierSystem.Finish: a skier reached the end of a run (or a chain piece); <paramref name="dropM"/> is the run's drop
        /// between where it entered and where it ended. The area is the run's (score view), else the skier's area today.</summary>
        internal void NoteRunDone(Entity creature, Entity run, float dropM)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || !(dropM > 0f))
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                Entity sign = Entity.Null;
                if (m_Attractiveness.TryGetRunScore(run, out SkiResortAttractivenessSystem.RunScoreView view))
                    sign = view.Sign;
                if (sign == Entity.Null)
                    m_SkierArea.TryGetValue(SkierKey(creature, out _), out sign);
                if (sign == Entity.Null || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                // The day's vertical counts per lift ride (NoteBoarded: riders × the lift's rise); a visible ski-down does not add
                // its drop, or one day would count a visible lap twice and a hidden lap once
                if (!m_FirstRun)
                {
                    m_FirstRun = true;
                    m_NoteRun = new FirstNote { Pending = true, Sign = sign, A = run, F = dropM };
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteRunDone));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteRunDone));
            }
        }

        /// <summary>SkiRiderSystem.BoardFrom: <paramref name="count"/> riders boarded at this base station from the line (not a re-board after
        /// a hold); <paramref name="line"/> is the people in line there just before them (the hub's count, held riders included).</summary>
        internal void NoteBoarded(Entity baseStation, int count, int line)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || count <= 0)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                if (!m_StationSign.TryGetValue(baseStation, out Entity sign) || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                area.NoteRides(KeyOf(baseStation), count, line, MinuteNow);
                if (m_BaseRise.TryGetValue(baseStation, out float riseM))
                    area.NoteRideVertical(count, riseM);   // Vertical per lift ride (NoteRunDone does not add the ski-down drop)
                Revision++;
                if (!m_FirstRide)
                {
                    m_FirstRide = true;
                    m_NoteRide = new FirstNote { Pending = true, Sign = sign, A = baseStation, I = count, J = line };
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteBoarded));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteBoarded));
            }
        }

        /// <summary>SkiRiderSystem.CrossSeam: <paramref name="count"/> riders went on with the upper lift of a mid station without getting off. Their
        /// ride was counted where they boarded, so this adds the height of the upper lift, and to what that lift carried.</summary>
        internal void NoteRodeOn(Entity upperBase, int count)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || count <= 0)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                if (!m_StationSign.TryGetValue(upperBase, out Entity sign) || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                    return;
                area.NoteRodeOn(KeyOf(upperBase), count);
                if (m_BaseRise.TryGetValue(upperBase, out float riseM))
                    area.NoteRideVertical(count, riseM);
                Revision++;
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteRodeOn));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteRodeOn));
            }
        }

        /// <summary>The rise of the lift at this base station, as the day's vertical counts it. 0 = not known.</summary>
        internal float RiseOf(Entity baseStation) => m_BaseRise.TryGetValue(baseStation, out float m) ? m : 0f;

        /// <summary>SkiRiderSystem.CountRideUp: <paramref name="citizen"/>, off the lift of this base station, has <paramref name="dayM"/> of vertical
        /// today (the skier card's number). The most of one skier is a record of the area (SkiRecordSystem).</summary>
        internal void NoteSkierVertical(Entity baseStation, Entity citizen, float dayM)
        {
            if (m_StationSign.TryGetValue(baseStation, out Entity sign) && m_Areas.TryGetValue(sign, out SkiDayArea area))
                area.NoteMostVertical(KeyOf(citizen), dayM);
        }

        /// <summary>SkiRiderSystem.SeatLunch: one lunch skier started its lunch at <paramref name="lodge"/>, from <paramref name="station"/> (a lift
        /// station of the same ski area: the lodge is linked to it). <paramref name="atOnce"/> = the skiers eating at that lodge now, this one
        /// included. Fields only, no log line: the "day ended" line carries the total.</summary>
        internal void NoteLunch(Entity lodge, Entity station, int atOnce)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || lodge == Entity.Null)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                if (!m_StationSign.TryGetValue(station, out Entity sign) || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                area.NoteLunch(KeyOf(lodge), atOnce, MinuteNow);
                Revision++;
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteLunch));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteLunch));
            }
        }

        /// <summary>SkiHazardSystem.SetReason: a trail's hazard reason moved from <paramref name="was"/> to <paramref name="now"/>.
        /// A move to Danger is HazardClosed; a move from Danger or Debris to None is TrailBack ("open again"), only for a trail this day
        /// stopped through StoppedToday (the TrailThin rule). A control closure raises no event of its own: AvalancheControl counts the
        /// area's. A slide's Debris reason is announced by NoteHazardEvent(Avalanche), which also marks the trail stopped. Fields only.</summary>
        internal void NoteTrailHazard(Entity sign, Entity trail, HazardReason was, HazardReason now)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || trail == Entity.Null || sign == Entity.Null)
                return;
            bool closing = now == HazardReason.Danger && was != HazardReason.Danger;
            bool back = now == HazardReason.None && (was == HazardReason.Danger || was == HazardReason.Debris);
            if (!closing && !back)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;
            try
            {
                EnsureDay();
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                long subject = KeyOf(trail);
                m_SkiDays.TryNightRunOpen(sign, out bool night);
                if (!SkiResortDayRules.TrailHazardEvent(SkiResortDayRules.InLiftHours(SkiResortDayRules.HourOf(m_Time.normalizedTime), night, m_Daylight.DayClose), closing,
                                                        area.StoppedToday.Contains(subject)))
                    return;   // a closure or reopening outside the lift hours changes nothing a player sees
                if (closing)
                {
                    AddEvent(sign, area, SkiDayEventKind.HazardClosed, MinuteNow, subject);
                    area.StoppedToday.Add(subject);
                }
                else if (area.StoppedToday.Remove(subject))
                    AddEvent(sign, area, SkiDayEventKind.TrailBack, MinuteNow, subject);
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteTrailHazard));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteTrailHazard));
            }
        }

        /// <summary>SkiHazardSystem: one hazard or rush event of this area. <paramref name="subject"/> is the trail, the lift's base
        /// station or the sign by kind (SkiDayEventKind), <paramref name="count"/> the event's number. A slide on a trail also marks the trail
        /// stopped, so its reopening reads "open again". <paramref name="sign"/> Null on a lift reads the station's area. Fields only.
        /// <paramref name="slide"/> is the trail of a RoadDebris / RoadClear event and <paramref name="cutOff"/> whether that debris cut
        /// the area off (both for the chirp offer only: one chirp per slide, SkiChirpBook). A RoadDebris event without a slide makes no chirp.
        /// <paramref name="total"/> is the event's second number (MapSlide).</summary>
        internal void NoteHazardEvent(Entity sign, SkiDayEventKind kind, Entity subject, int count, Entity slide = default, bool cutOff = false, int total = 0)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || subject == Entity.Null)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;
            try
            {
                EnsureDay();
                if (sign == Entity.Null)
                    m_StationSign.TryGetValue(subject, out sign);
                if (sign == Entity.Null || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                long key = KeyOf(subject);
                if (kind == SkiDayEventKind.StormStop || kind == SkiDayEventKind.StormOver)
                {
                    // storm holds only in the lift hours (the lift is held at the opening minute by WatchLifts); an open again only after its closed
                    m_SkiDays.TryNightRunOpen(sign, out bool night);
                    bool held = kind == SkiDayEventKind.StormStop;
                    if (!SkiResortDayRules.StormEvent(SkiResortDayRules.InLiftHours(SkiResortDayRules.HourOf(m_Time.normalizedTime), night, m_Daylight.DayClose),
                                                      area.StoppedToday.Contains(key), held, LiftClosedAt(subject)))
                        return;
                    if (held)
                        area.StoppedToday.Add(key);
                    else
                        area.StoppedToday.Remove(key);
                }
                AddEvent(sign, area, kind, MinuteNow, key, count, total, KeyOf(slide), cutOff ? 1 : 0);
                if (kind == SkiDayEventKind.Avalanche)
                    area.StoppedToday.Add(key);
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteHazardEvent));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteHazardEvent));
            }
        }

        /// <summary>SkiPatrolSweepSystem.Summarize: the area's evening sweep ended with <paramref name="swept"/> of
        /// <paramref name="open"/> open trails swept (a chirp: "All clear" when every open trail was swept, else the partial sweep one when
        /// any was; the final count alone decides, also with a patroller still out at the hard end). No event without an open trail. Fields only.
        /// <paramref name="calledIn"/> = the patrol staff called in from home for it (the event's Extra, the hub tooltip).</summary>
        internal void NotePatrolSweep(Entity sign, int swept, int open, int calledIn = 0, int flag = -1)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || sign == Entity.Null || open <= 0)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;
            try
            {
                EnsureDay();
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                // the sweep's own flag (PatrolSweepRules.SweepFlagAfter: none when its hill closed since the call), else the count's
                AddEvent(sign, area, SkiDayEventKind.PatrolSweep, MinuteNow, KeyOf(sign), swept, open, 0L,
                         flag >= 0 ? flag : SkiChirpRules.SweepFlag(swept, open), Math.Max(0, calledIn));
            }
            catch (Exception e)
            {
                Fail(e, nameof(NotePatrolSweep));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NotePatrolSweep));
            }
        }

        /// <summary>SkiPatrolSweepSystem.Pass: the area's evening sweep began (its sweep start passed with the call done), with
        /// <paramref name="open"/> open trails to sweep. No event without an open trail. Fields only.</summary>
        internal void NotePatrolSweepStart(Entity sign, int open)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || sign == Entity.Null || open <= 0)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;
            try
            {
                EnsureDay();
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                AddEvent(sign, area, SkiDayEventKind.PatrolSweepStart, MinuteNow, KeyOf(sign), open);
            }
            catch (Exception e)
            {
                Fail(e, nameof(NotePatrolSweepStart));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NotePatrolSweepStart));
            }
        }

        /// <summary>SkiLiftTicketSystem.ApplyResults: a party at this sign took <paramref name="count"/> lessons; a resident lesson taker
        /// (<paramref name="residentCitizen"/>, else Null) is placed at this area for the day (its level-up lands here).</summary>
        internal void NoteLessons(Entity sign, int count, Entity residentCitizen)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || count <= 0 || sign == Entity.Null)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_Unmapped++;
                    return;
                }
                area.NoteLessons(count);
                if (residentCitizen != Entity.Null)
                {
                    long key = KeyOf(residentCitizen);
                    if (!m_SkierArea.ContainsKey(key))
                    {
                        if (m_SkierArea.Count >= SkierAreaCap)
                            m_SkierArea.Clear();
                        m_SkierArea[key] = sign;
                    }
                }
                Revision++;
                if (!m_FirstLesson)
                {
                    m_FirstLesson = true;
                    m_NoteLesson = new FirstNote { Pending = true, Sign = sign, I = count };
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteLessons));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteLessons));
            }
        }

        /// <summary>SkiLiftTicketSystem.ApplyAbility (a lesson) or SkiCarrierSystem.ApplyPractice (a ski day): a resident's level went from
        /// <paramref name="before"/> to <paramref name="after"/>. Counted at its area of the day; a local reaching Advanced is an event.</summary>
        internal void NoteLevelUp(Entity citizen, int before, int after, bool local)
        {
            if (!m_Armed || m_Disabled || !m_DayKnown || after <= before)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_InHook = true;   // no log line, no chirp offer inside a hook (SkiResortDaySystem.Notes.cs)
            try
            {
                EnsureDay();
                long key = KeyOf(citizen);
                if (!m_SkierArea.TryGetValue(key, out Entity sign) || !m_Areas.TryGetValue(sign, out SkiDayArea area))
                {
                    m_LevelUpsUnplaced++;
                    return;
                }
                area.NoteLevelsGained(after - before);
                if (SkiResortDayRules.LocalUpEvent(local, before, after))
                    AddEvent(sign, area, SkiDayEventKind.LocalUp, MinuteNow, key);
                Revision++;
                if (!m_FirstLevelUp)
                {
                    m_FirstLevelUp = true;
                    m_NoteLevelUp = new FirstNote { Pending = true, Sign = sign, A = citizen, I = before, J = after, X = local };
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(NoteLevelUp));
            }
            finally
            {
                m_InHook = false;
                Hook(t0, nameof(NoteLevelUp));
            }
        }

        // ================================================================ the pass

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiResortDaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                if (!m_DayKnown)
                {
                    if (m_Simulation.frameIndex == m_LoadFrame)
                        return;   // TimeSystem's first update of the load has not run: its time of day is not this city's yet
                    Arm();
                }
                EnsureDay();
                FlushNotes();   // the hooks' lines, chirp offers and a roll seen by a hook
                RefreshMap();
                uint frame = m_Simulation.frameIndex;
                float tod = m_Time.normalizedTime;
                double hour = SkiResortDayRules.HourOf(tod);
                int minute = SkiResortDayRules.MinuteOf(tod);
                m_Pass++;
                WatchLifts(frame, hour, minute);
                WatchTrails(frame, hour, minute);
                WatchSeason(hour, minute);   // H-D: SeasonOpen and Record (SkiResortDaySystem.Chirps.cs)
                WatchDanger(frame, minute);
                // the grooming row turns from last night to tonight at the area's close, not up to an hour later
                if (m_LastHourly == long.MinValue || frame - m_LastHourly >= (long)SkiResortDayRules.FramesPerHour || GroomPhaseMoved(tod))
                {
                    m_LastHourly = frame;
                    Hourly();
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(OnUpdate));
            }
            double ms = SkiFrameCost.Ms(t0);
            m_PassCost[m_PassCount % CostRing] = ms;
            m_PassCount++;
        }

        private void Arm()
        {
            float tod = m_Time.normalizedTime;
            m_DayStart = SkiResortDayRules.DayStartFrame(m_Simulation.frameIndex, tod);
            m_DayYears = YearsNow();
            m_DaySinceLoad = SkiResortDayRules.SinceLoad(SkiResortDayRules.HoursIntoDay(tod));
            m_DayKnown = true;
            foreach (SkiDayArea a in m_Areas.Values)
                a.Clear(m_DaySinceLoad);
            Revision++;
            Mod.Log.Info(FormattableString.Invariant(
                $"Day [ledger] armed at {SkiResortDayRules.HourOf(tod):F2} h: the ledger day began at 05:00, {(m_DaySinceLoad ? "before the load, so today's counters are since the load" : "at the load")}; yesterday unknown until the first roll; nothing saved"));
        }

        /// <summary>Rolls the day when the clock passed 05:00 (a hook or the pass, whichever comes first).</summary>
        private void EnsureDay()
        {
            long start = SkiResortDayRules.DayStartFrame(m_Simulation.frameIndex, m_Time.normalizedTime);
            SkiDayRoll roll = SkiResortDayRules.RollOf(m_DayStart, start);
            double years = YearsNow();
            // the calendar jumped (a date set by a mod or a test) while the frame day stayed: a new day, yesterday unknown
            if (roll == SkiDayRoll.Same && SkiResortDayRules.DateJumped(m_DayYears, years, m_Time.daysPerYear))
            {
                roll = SkiDayRoll.Jump;
                m_JumpPending = years - m_DayYears;   // logged by the pass (never a log line inside a hook)
            }
            if (roll == SkiDayRoll.Same)
                return;
            CaptureDayEnd(roll);   // copied now, written by the pass (at once when the pass rolls)
            if (!m_InHook)
            {
                m_EndPending = false;
                WriteDayEnd();
            }
            foreach (SkiDayArea a in m_Areas.Values)
                a.Roll(roll, false);
            m_DayStart = start;
            m_DayYears = years;
            m_DaySinceLoad = false;
            m_SkierArea.Clear();
            m_LastHourly = long.MinValue;   // the groom window moved: the next pass re-reads it
            Revision++;
        }

        /// <summary>Station -> sign map, the areas, and each area's trails, from the attraction model's last recompute.</summary>
        private void RefreshMap()
        {
            int recomputes = m_Attractiveness.RecomputeCount;
            if (recomputes == m_SeenRecomputes || !m_Attractiveness.HasSnapshot)
                return;
            m_SeenRecomputes = recomputes;
            m_Attractiveness.CopySigns(m_SignScratch);
            m_SignScratch.Sort((a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Version.CompareTo(b.Version));
            bool changed = m_SignScratch.Count != m_Signs.Count;
            for (int i = 0; !changed && i < m_Signs.Count; i++)
                changed = m_Signs[i] != m_SignScratch[i];
            if (changed)
            {
                foreach (Entity s in m_SignScratch)
                    if (!m_Areas.ContainsKey(s))
                    {
                        var a = new SkiDayArea();
                        a.Clear(m_DaySinceLoad);
                        m_Areas[s] = a;
                    }
                foreach (Entity s in m_Signs)
                    if (!m_SignScratch.Contains(s))
                    {
                        m_Areas.Remove(s);
                        m_AreaTrails.Remove(s);
                    }
                m_Signs.Clear();
                m_Signs.AddRange(m_SignScratch);
                Revision++;
            }
            m_StationSign.Clear();
            m_BaseRise.Clear();
            m_Attractiveness.CopyLiftViews(m_Views);
            m_StationTransformRO.Update(this);
            foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_Views)
            {
                if (v.Sign == Entity.Null)
                    continue;
                if (v.Base != Entity.Null)
                    m_StationSign[v.Base] = v.Sign;
                if (v.Top != Entity.Null)
                    m_StationSign[v.Top] = v.Sign;
                // the stations' Transforms through a read-only lookup (EntityManager would complete every vehicle and citizen move job; our
                // stations move only by tools on the main thread: the ReadTransform idiom).
                if (v.Base != Entity.Null && v.Top != Entity.Null && m_StationTransformRO.TryGetComponent(v.Base, out Game.Objects.Transform baseT)
                    && m_StationTransformRO.TryGetComponent(v.Top, out Game.Objects.Transform topT))
                {
                    float rise = topT.m_Position.y - baseT.m_Position.y;
                    if (rise > 0f && (!m_BaseRise.TryGetValue(v.Base, out float had) || rise > had))
                        m_BaseRise[v.Base] = rise;
                }
            }
            foreach (Entity s in m_Signs)
            {
                if (!m_AreaTrails.TryGetValue(s, out List<Entity> trails))
                    m_AreaTrails[s] = trails = new List<Entity>(16);
                trails.Clear();
                m_Attractiveness.CopySiteMembers(s, m_RunScratch, m_StationScratch);
                foreach (Entity run in m_RunScratch)
                    if (EntityManager.HasComponent<SkiTrail>(run))
                        trails.Add(run);
            }
            // trails that left every area: their watch goes (a trail that comes back starts a fresh watch, no event)
            m_TrailGone.Clear();
            foreach (Entity t in m_TrailWatch.Keys)
                m_TrailGone.Add(t);
            foreach (List<Entity> trails in m_AreaTrails.Values)
                foreach (Entity t in trails)
                    m_TrailGone.Remove(t);
            foreach (Entity t in m_TrailGone)
                m_TrailWatch.Remove(t);
            GrowEndNotes();   // a roll in a hook allocates nothing
        }

        /// <summary>Lift power (NoPower / PowerBack, debounced) and completion (NewLift).</summary>
        private void WatchLifts(uint frame, double hour, int minute)
        {
            long hold = SkiResortDayRules.HoldFrames(SkiResortDayRules.PowerHoldHours);
            foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_Views)
            {
                if (v.Sign == Entity.Null || v.Base == Entity.Null || !m_Areas.TryGetValue(v.Sign, out SkiDayArea area))
                    continue;
                (Entity, Entity) key = (v.Base, v.Top);
                bool had = m_LiftWatch.TryGetValue(key, out LiftWatch w);
                w.Sign = v.Sign;
                w.SeenPass = m_Pass;
                // NewLift: complete now, and before this session saw it incomplete, or (after the first map) it is a lift on a known area
                // whose base station was never seen. A sign moved over old lifts may read as new lifts (rare, accepted).
                bool fresh = !had && m_MapBuilt && m_KnownSigns.Contains(v.Sign) && !m_SeenStations.Contains(v.Base);
                if (v.Complete && ((w.CompleteKnown && !w.Complete) || fresh))
                    AddEvent(v.Sign, area, SkiDayEventKind.NewLift, minute, KeyOf(v.Base));
                w.Complete = v.Complete;
                w.CompleteKnown = true;
                bool running = v.Complete && v.Powered;
                bool firstLook = !w.Power.Known;
                long ranSince = w.Power.StateSince;
                bool flipped = SkiResortDayRules.Step(ref w.Power, running, frame, hold);
                if (firstLook)
                    w.Power.StateSince = SkiResortDayRules.FirstSeenSince(frame, !m_MapBuilt);   // a lift of the loaded save ran before the load
                if (flipped && v.Complete)
                {
                    int at = SkiResortDayRules.MinuteAt(minute, frame, w.Power.StateSince);
                    long subject = KeyOf(v.Base);
                    if (!running)
                    {
                        m_SkiDays.TryNightRunOpen(v.Sign, out bool night);
                        if (SkiResortDayRules.NoPowerEvent(SkiResortDayRules.InLiftHours(SkiResortDayRules.HourOf((float)(at / 1440.0)), night, m_Daylight.DayClose),
                                                           w.Power.StateSince - ranSince))
                        {
                            AddEvent(v.Sign, area, SkiDayEventKind.NoPower, at, subject);
                            area.StoppedToday.Add(subject);
                        }
                    }
                    else if (area.StoppedToday.Remove(subject))
                        AddEvent(v.Sign, area, SkiDayEventKind.PowerBack, at, subject);
                }
                // A lift the storm still holds when the lifts open gets one "closed: storm" at that minute (a hold at night was not recorded)
                if (v.Complete && SkiHazardSystem.StormHeld(v.Base))
                {
                    long held = KeyOf(v.Base);
                    m_SkiDays.TryNightRunOpen(v.Sign, out bool nightHold);
                    if (!area.StoppedToday.Contains(held) && SkiResortDayRules.StormEvent(SkiResortDayRules.InLiftHours(hour, nightHold, m_Daylight.DayClose), false, true,
                                                                                                  LiftClosed(v.Base, v.Top)))
                    {
                        AddEvent(v.Sign, area, SkiDayEventKind.StormStop, minute, held);
                        area.StoppedToday.Add(held);
                    }
                }
                m_LiftWatch[key] = w;
                m_SeenStations.Add(v.Base);
            }
            m_LiftGone.Clear();
            foreach (KeyValuePair<(Entity, Entity), LiftWatch> p in m_LiftWatch)
                if (p.Value.SeenPass != m_Pass)
                    m_LiftGone.Add(p.Key);
            foreach ((Entity, Entity) k in m_LiftGone)
                m_LiftWatch.Remove(k);
            foreach (Entity s in m_Signs)
                m_KnownSigns.Add(s);
            m_MapBuilt = m_Views.Count > 0 || m_Signs.Count > 0;
        }

        /// <summary>The lift's ski area has no open trail, so the lift is held anyway (SkiLiftChargeSystem.IsLiftClosed; a tram with sightseers never).</summary>
        private bool LiftClosed(Entity baseStation, Entity top)
        {
            if (m_LiftCharge == null)
                m_LiftCharge = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            return m_LiftCharge != null && m_LiftCharge.IsLiftClosed(baseStation, top);
        }

        /// <summary>LiftClosed of the lift with this base station.</summary>
        private bool LiftClosedAt(Entity baseStation)
        {
            foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_Views)
                if (v.Base == baseStation)
                    return LiftClosed(v.Base, v.Top);
            return false;
        }

        /// <summary>Trail open state (TrailThin / TrailBack, debounced; the player's Close resets the watch: no event), open trails per area,
        /// and the powder event.</summary>
        private void WatchTrails(uint frame, double hour, int minute)
        {
            long hold = SkiResortDayRules.HoldFrames(SkiResortDayRules.TrailHoldHours);
            foreach (Entity sign in m_Signs)
            {
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area) || !m_AreaTrails.TryGetValue(sign, out List<Entity> trails))
                    continue;
                m_SkiDays.TryNightRunOpen(sign, out bool night);
                int open = 0;
                foreach (Entity trail in trails)
                {
                    if (!EntityManager.Exists(trail) || !EntityManager.HasComponent<SkiTrail>(trail))
                    {
                        m_TrailWatch.Remove(trail);
                        continue;
                    }
                    int flags = EntityManager.GetComponentData<SkiTrail>(trail).m_Flags;
                    bool isOpen = (flags & TrailRules.FlagOpen) != 0;
                    if (isOpen)
                        open++;
                    if ((flags & TrailRules.FlagClosed) != 0)
                    {
                        m_TrailWatch.Remove(trail);   // the player's Close: never an event, and the next open starts a fresh watch
                        continue;
                    }
                    m_TrailWatch.TryGetValue(trail, out SkiDebounced w);
                    if (SkiResortDayRules.Step(ref w, isOpen, frame, hold))
                    {
                        int at = SkiResortDayRules.MinuteAt(minute, frame, w.StateSince);
                        long subject = KeyOf(trail);
                        if (m_Seasons == null)
                            m_Seasons = World.GetExistingSystemManaged<SkiSeasonSystem>();
                        if (!isOpen && SkiResortDayRules.ThinEvent(SkiResortDayRules.InLiftHours(SkiResortDayRules.HourOf((float)(at / 1440.0)), night, m_Daylight.DayClose),
                                                                   m_Seasons == null || m_Seasons.IsOpen(sign)))
                        {
                            AddEvent(sign, area, SkiDayEventKind.TrailThin, at, subject);
                            area.StoppedToday.Add(subject);
                        }
                        else if (isOpen && area.StoppedToday.Remove(subject))
                            AddEvent(sign, area, SkiDayEventKind.TrailBack, at, subject);
                    }
                    m_TrailWatch[trail] = w;
                }
                if (open != area.OpenTrails)
                {
                    area.OpenTrails = open;
                    Revision++;
                }
                if (!area.PowderToday && hour >= SkiResortDayRules.LiftsOpenHour && open > 0 &&
                    m_SkiDays.TryGetArea(sign, out SkiDayAreaView view) && SkiResortDayRules.PowderDay(view.Powder))
                {
                    area.PowderToday = true;
                    AddEvent(sign, area, SkiDayEventKind.Powder, minute, KeyOf(sign));
                }
                // The powder-day rush line, once a day (a log line and the ledger kind 10 PowderRush): the longest line at a base station of this
                // area over the claim window (every pass from the first chair at 09:00 to 09:30: SkiDayRules.RushWatchStep),
                // decided at the first pass from 09:30 on the max, when it holds RushLineMark.
                int watch = SkiDayRules.RushWatchStep(hour);
                if (!area.RushChecked && watch > 0)
                {
                    bool rushDay = hour < SkiDayRules.RushEndHour && SkiResortSettings.PowderRushOn &&
                                   m_SkiDays.TryGetArea(sign, out SkiDayAreaView rushView) && SkiResortDayRules.PowderDay(rushView.Powder);
                    if (rushDay)
                        SampleRushLine(sign, area, minute);
                    if (watch == 2)
                    {
                        area.RushChecked = true;
                        if (rushDay)
                            LogPowderRush(sign, area);
                    }
                }
            }
        }

        /// <summary>One sample of the rush watch: the longest line at one of the area's base stations now; the area keeps the max of
        /// the morning (SkiDayArea.RushMax, its station and minute). Main thread.</summary>
        private void SampleRushLine(Entity sign, SkiDayArea area, int minute)
        {
            SkiRiderSystem riders = World.GetExistingSystemManaged<SkiRiderSystem>();
            if (riders == null)
                return;
            foreach (KeyValuePair<Entity, Entity> kv in m_StationSign)
            {
                if (kv.Value != sign)
                    continue;
                int n = riders.LineCountAt(kv.Key);
                if (n > area.RushMax)
                {
                    area.RushMax = n;
                    area.RushMaxMinute = minute;
                    m_RushMaxAt[sign] = kv.Key;
                }
            }
            area.RushSamples++;
        }

        private readonly Dictionary<Entity, Entity> m_RushMaxAt = new Dictionary<Entity, Entity>();   // the station of the morning's max

        /// <summary>"Day [rush] Powder rush: N in line at ...": the longest line at one of the area's base stations: the max
        /// over the claim window (09:00 to the first pass from 09:30) on a powder day, when it holds SkiDayRules.RushLineMark or more. Main
        /// thread, once per area and day. The same line is the Today event PowderRush (ledger kind 10: Count = skiers in line,
        /// Subject = the base station). Under the mark: a Measurement diagnostics line with the max.</summary>
        private void LogPowderRush(Entity sign, SkiDayArea area)
        {
            int best = area.RushMax, minute = area.RushMaxMinute;
            m_RushMaxAt.TryGetValue(sign, out Entity at);
            if (best < SkiDayRules.RushLineMark && SkiResortSettings.DiagnosticsOn)
                Mod.Log.Info(FormattableString.Invariant(
                    $"Day [rush] no rush event at area {sign.Index}:{sign.Version}: the longest line from 09:00 to 09:30 was {best} (mark {SkiDayRules.RushLineMark}, {area.RushSamples} samples)"));
            if (best < SkiDayRules.RushLineMark)
                return;
            Mod.Log.Info(FormattableString.Invariant(
                $"Day [rush] Powder rush: {best} in line at base station {at.Index}:{at.Version} of area {sign.Index}:{sign.Version} ({minute / 60:D2}:{minute % 60:D2}; the longest line from 09:00 to 09:30, {area.RushSamples} samples)"));
            NoteHazardEvent(Entity.Null, SkiDayEventKind.PowderRush, at, best);   // the ledger kind 10 (Null: the station's area; queued like a hook event)
        }

        /// <summary>Each pass: the area's avalanche danger word moved (Today's row shows the live word, SkiHazardSystem.AreaHub; a held
        /// move is the day's event, dated to when the row first showed it: SkiResortDayRules.DangerStep).</summary>
        private void WatchDanger(uint frame, int minute)
        {
            if (SkiHazardSystem.Current == null)
                return;
            double hour = SkiResortDayRules.HourOf(m_Time.normalizedTime);
            foreach (Entity sign in m_Signs)
            {
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area))
                    continue;
                SkiHazardSystem.Current.AreaHub(sign, out int danger, out _, out _);
                m_SkiDays.TryNightRunOpen(sign, out bool nightRun);
                int was = area.DangerSeen;
                if (SkiResortDayRules.DangerStep(ref area.DangerSeen, ref area.DangerPending, ref area.DangerPendingSince, danger,
                                                 SkiResortDayRules.InLiftHours(hour, nightRun, m_Daylight.DayClose), frame))
                    AddEvent(sign, area, SkiDayEventKind.DangerChange, SkiResortDayRules.MinuteAt(minute, frame, area.DangerPendingSince),
                             KeyOf(sign), danger, was);
            }
        }

        /// <summary>Once per in-game hour and after a roll: "groomed last night" (groom stamps since yesterday's close, the groomed-kind trails)
        /// and the summit's snowfall over 24 hours (the snow report).</summary>
        private void Hourly()
        {
            long lastNight = SkiResortDayRules.GroomWindowStart(m_DayStart), tonightStart = SkiResortDayRules.GroomTonightStart(m_DayStart);
            double hoursIn = SkiResortDayRules.HoursIntoDay(m_Time.normalizedTime);
            foreach (Entity sign in m_Signs)
            {
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area))
                    continue;
                m_SkiDays.TryNightRunOpen(sign, out bool nightRun);
                bool tonight = SkiResortDayRules.GroomTonight(hoursIn, nightRun, area.Rides, m_Daylight.DayClose);
                // last night: [yesterday's close, today's close); tonight: from today's close
                long since = tonight ? tonightStart : lastNight, until = tonight ? 0L : tonightStart;
                int groomable = 0, groomed = 0;
                if (m_AreaTrails.TryGetValue(sign, out List<Entity> trails))
                    foreach (Entity trail in trails)
                    {
                        if (!EntityManager.Exists(trail) || !EntityManager.HasComponent<SkiTrail>(trail) ||
                            EntityManager.GetComponentData<SkiTrail>(trail).m_Kind != TrailRules.TrailGroomed || !EntityManager.HasBuffer<SkiTrailSnow>(trail))
                            continue;
                        groomable++;
                        DynamicBuffer<SkiTrailSnow> seg = EntityManager.GetBuffer<SkiTrailSnow>(trail, true);
                        int done = 0;
                        for (int i = 0; i < seg.Length; i++)
                            if (SkiResortDayRules.GroomedBetween(seg[i].m_GroomFrame, since, until))
                                done++;
                        if (SkiResortDayRules.TrailGroomed(done, seg.Length))
                            groomed++;
                    }
                SnowReport report = m_SnowReport.GetReport(sign);
                int snow = report.SummitNew24Cm;
                area.SummitDepthCm = report.SummitDepthCm;
                int groomedShown = groomable > 0 ? groomed : -1;
                if (groomedShown != area.Groomed || groomable != area.Groomable || snow != area.NewSnowCm || tonight != area.GroomTonight)
                {
                    area.GroomTonight = tonight;
                    area.Groomed = groomedShown;
                    area.Groomable = groomable;
                    area.NewSnowCm = snow;
                    Revision++;
                }
            }
        }

        /// <summary>An area's grooming row would change its night (SkiResortDayRules.GroomTonight differs from the last count): the
        /// pass recounts at once. A few dictionary reads per area and pass (every 512 frames).</summary>
        private bool GroomPhaseMoved(float tod)
        {
            double hoursIn = SkiResortDayRules.HoursIntoDay(tod);
            foreach (Entity sign in m_Signs)
            {
                if (!m_Areas.TryGetValue(sign, out SkiDayArea area))
                    continue;
                m_SkiDays.TryNightRunOpen(sign, out bool nightRun);
                if (SkiResortDayRules.GroomTonight(hoursIn, nightRun, area.Rides, m_Daylight.DayClose) != area.GroomTonight)
                    return true;
            }
            return false;
        }

        /// <summary>One ledger event. <paramref name="slide"/> / <paramref name="flag"/> go to the chirp offer only (SkiChirpRules.EventOf).</summary>
        private void AddEvent(Entity sign, SkiDayArea area, SkiDayEventKind kind, int minute, long subject, int count = 0, int total = 0,
                              long slide = 0L, int flag = 0, int extra = 0)
        {
            area.AddEvent(kind, minute, subject, count, total, extra);
            Revision++;
            if (!m_FirstEvent)
            {
                m_FirstEvent = true;
                m_NoteEvent = new FirstNote { Pending = true, Sign = sign, A = EntityOf(subject), I = minute, J = (int)kind };
            }
            if (m_InHook)
            {
                m_HookEvents.Add((sign, kind, subject, count, slide, flag));   // offered by the next pass (the offer writes a log line)
                return;
            }
            OfferChirp(sign, kind, subject, count, slide, flag);   // H-D: the chirps apply their own toggle and rate rules
            WriteFirstEvent();
        }

        // ================================================================ helpers, logs, cost

        /// <summary>The calendar now in years (TimeSystem year + normalizedDate), the DateJumped input.</summary>
        private double YearsNow() => m_Time.year + (double)m_Time.normalizedDate;

        /// <summary>The skier's key (its citizen, else the creature) and whether it is a tourist.</summary>
        private long SkierKey(Entity creature, out bool tourist)
        {
            tourist = false;
            EntityManager em = EntityManager;
            if (em.HasComponent<Game.Creatures.Resident>(creature))
            {
                Entity citizen = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen;
                if (citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<Citizen>(citizen))
                {
                    tourist = (em.GetComponentData<Citizen>(citizen).m_State & CitizenFlags.Tourist) != 0;
                    return KeyOf(citizen);
                }
            }
            return KeyOf(creature);
        }

        private void Hook(long t0, string where)
        {
            double ms = SkiFrameCost.Ms(t0);
            m_HookCalls++;
            m_HookMs += ms;
            if (ms > m_HookMaxMs)
            {
                m_HookMaxMs = ms;
                m_HookMaxWhere = where;   // the Day [cost] line names the slowest hook
            }
        }

        private void Fail(Exception e, string where)
        {
            if (m_Disabled)
                return;
            m_Disabled = true;
            Revision++;
            m_Error.Fail(nameof(SkiResortDaySystem), $" in {where} — the day ledger is off until the next load (the hub shows no day " +
                                                     "numbers; skiers, lifts and lessons are not affected; nothing is saved)", e);
        }

        private void PassPercentiles(out double p99, out double max)
        {
            int n = Math.Min(m_PassCount, CostRing);
            p99 = max = 0.0;
            if (n == 0)
                return;
            double[] s = m_PassSort;   // no allocation (a roll can happen in a hook)
            Array.Copy(m_PassCost, s, n);
            Array.Sort(s, 0, n);
            p99 = s[Math.Min(n - 1, (int)(n * 0.99))];
            max = s[n - 1];
        }

        /// <summary>Dev read (the test bridge's `dayLedger` op): the ledger's state as JSON. `rows` holds one object per
        /// area with the numbers the `skiDay` binding sends, so a test can check the binding's sums in one call.</summary>
        internal string DevRead()
        {
            PassPercentiles(out double p99, out double max);
            var sb = new StringBuilder(256 + 320 * m_Areas.Count);
            sb.Append("{\"ready\":").Append(Ready ? "true" : "false").Append(",\"sinceLoad\":").Append(m_DaySinceLoad ? "true" : "false")
              .Append(",\"areas\":").Append(m_Areas.Count).Append(",\"stations\":").Append(m_StationSign.Count).Append(",\"lifts\":").Append(m_LiftWatch.Count)
              .Append(",\"trails\":").Append(m_TrailWatch.Count).Append(",\"skierAreas\":").Append(m_SkierArea.Count)
              .Append(",\"unmapped\":").Append(m_Unmapped).Append(",\"levelUpsUnplaced\":").Append(m_LevelUpsUnplaced)
              .Append(",\"hookCalls\":").Append(m_HookCalls)
              .Append(FormattableString.Invariant($",\"hookMs\":{m_HookMs:F4},\"hookMaxMs\":{m_HookMaxMs:F4},\"passP99\":{p99:F4},\"passMax\":{max:F4}"))
              .Append(",\"hookMaxIn\":\"").Append(m_HookMaxWhere).Append('"')
              .Append(",\"revision\":").Append(Revision).Append(",\"rows\":[");
            bool first = true;
            foreach (var pair in m_Areas)
            {
                SkiDayArea a = pair.Value;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"sign\":\"").Append(pair.Key.Index).Append(':').Append(pair.Key.Version).Append('"')
                  .Append(",\"sinceLoad\":").Append(a.SinceLoad ? "true" : "false").Append(",\"capped\":").Append(a.Capped ? "true" : "false")
                  .Append(",\"skiers\":").Append(a.Skiers).Append(",\"levels\":");
                AppendInts(sb, a.Levels);
                sb.Append(",\"noLevel\":");
                AppendInts(sb, a.NoLevel);
                sb.Append(",\"missingLevel\":").Append(SkiResortDayRules.MissingLevel(a.Levels, a.NoLevel))
                  .Append(",\"boarders\":").Append(a.Boarders).Append(",\"residents\":").Append(a.Residents).Append(",\"tourists\":").Append(a.Tourists)
                  .Append(",\"rides\":").Append(a.Rides).Append(",\"liftsRidden\":").Append(a.Lifts.Count)
                  .Append(FormattableString.Invariant($",\"verticalM\":{a.VerticalM:F1}"))
                  .Append(",\"lessons\":").Append(a.Lessons).Append(",\"levelsGained\":").Append(a.LevelsGained)
                  .Append(",\"lastBoardMinute\":").Append(a.LastBoardMinute)
                  .Append(",\"groomed\":").Append(a.Groomed).Append(",\"groomable\":").Append(a.Groomable)
                  .Append(",\"newSnowCm\":").Append(a.NewSnowCm).Append(",\"openTrails\":").Append(a.OpenTrails)
                  .Append(",\"events\":").Append(a.Events.Count).Append(",\"moreEvents\":").Append(a.MoreEvents)
                  .Append(",\"eventList\":[");   // the Today card's events as the hub reads them (kind name, minute, N, M, subject)
                for (int i = 0; i < a.Events.Count; i++)
                {
                    SkiDayEvent ev = a.Events[i];
                    Entity subject = EntityOf(ev.Subject);
                    sb.Append(i > 0 ? "," : "").Append("{\"kind\":\"").Append(ev.Kind).Append("\",\"minute\":").Append(ev.Minute)
                      .Append(",\"count\":").Append(ev.Count).Append(",\"total\":").Append(ev.Total)
                      .Append(",\"subject\":\"").Append(subject.Index).Append(':').Append(subject.Version).Append("\"}");
                }
                sb.Append(']')
                  .Append(",\"yesterday\":{\"known\":").Append(a.Yesterday.Known ? "true" : "false")
                  .Append(",\"skiers\":").Append(a.Yesterday.Skiers).Append(",\"rides\":").Append(a.Yesterday.Rides).Append("}}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void AppendInts(StringBuilder sb, int[] values)
        {
            sb.Append('[');
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0)
                    sb.Append(',');
                sb.Append(values[i]);
            }
            sb.Append(']');
        }
    }
}
