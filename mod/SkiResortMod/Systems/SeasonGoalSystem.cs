// The season goals of every ski area (SeasonGoalRules: which goals, when one is reached, the reward). Saved as SkiSetting rows on the Welcome Sign.
//   Check   GameSimulation, every CheckFrames (64 times a day) and when a month closes, once the area has its score and the last month is stored.
//   Season  the month of the ledger and the map's climate name it. The first check of a new one sets the goals. The player's season dates have no part.
//   Load    an area without the rows gets goals for the season that runs, with no reward.
//   Readers SkiDaySystem (WordOfMouth, the opening crowd) and the hub (SkiResortHubUISystem.Goals.cs, View: also while paused).
// It also keeps what each area is known for (SpecialtyRules), worked out at every check from the same facts.
// Logs: "Goals [new]", "Goals [reached]", "Goals [crowd]" and "Goals [known]".

using Colossal.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SeasonGoalSystem : GameSystemBase
    {
        private const int PassFrames = 512;
        private const uint CheckFrames = 4096;

        private SimulationSystem m_Simulation;
        private ClimateSystem m_Climate;
        private PrefabSystem m_Prefabs;
        private SkiGuestCounterSystem m_Counter;
        private SkiResortHistorySystem m_History;
        private SkiSeasonReportSystem m_SeasonReport;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiRunCatalogSystem m_Catalog;
        private SkiOperationsSystem m_Operations;

        private bool m_Armed, m_Disabled, m_FrameKnown;
        private uint m_LastFrame;
        private int m_SeenHistory;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private readonly List<Entity> m_Signs = new List<Entity>(8);
        private readonly Dictionary<Entity, SeasonGoals> m_Goals = new Dictionary<Entity, SeasonGoals>();   // the saved rows as read or written last
        private readonly List<StarMonth> m_Months = new List<StarMonth>(64);
        private readonly List<SkiSeasonMonthRow> m_Watched = new List<SkiSeasonMonthRow>(36);

        /// <summary>Moves at every check and every load: the hub sends the goals again.</summary>
        internal int CheckRevision { get; private set; }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => PassFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            m_History = World.GetOrCreateSystemManaged<SkiResortHistorySystem>();
            m_SeasonReport = World.GetOrCreateSystemManaged<SkiSeasonReportSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
            Mod.Log.Info($"{nameof(SeasonGoalSystem)} created ({SeasonGoalRules.Slots} goals per ski area and season, {SeasonGoalRules.PerGoalPct} % more skiers for each)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_FrameKnown = false;
            m_Goals.Clear();
            m_Specialties.Clear();
            CheckRevision++;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SeasonGoalSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            uint frame = m_Simulation.frameIndex;
            int history = m_History.Revision;
            if (m_FrameKnown && frame - m_LastFrame < CheckFrames && history == m_SeenHistory)
                return;
            try
            {
                m_FrameKnown = false;
                if (!m_Counter.IsArmed || !m_History.Settled)
                    return;   // the month that just ended is not stored yet: again at the next pass
                m_Attractiveness.CopySigns(m_Signs);
                bool waits = m_Signs.Count == 0;
                foreach (Entity sign in m_Signs)
                    waits |= !Check(sign);
                m_FrameKnown = !waits;
                m_LastFrame = frame;
                m_SeenHistory = history;
                CheckRevision++;
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SeasonGoalSystem), " — the season goals stand still until the next game load. Please report this stack", e);
            }
        }

        /// <summary>One area. False while its score is not there.</summary>
        private bool Check(Entity sign)
        {
            if (!EntityManager.LiveObject(sign) || EntityManager.HasComponent<Game.Tools.Temp>(sign))
                return true;
            if (!Facts(sign, out GoalFacts facts))
                return false;
            KnownFor(sign, SpecialtyRules.Of(facts));
            int season = SeasonNow(out int firstMonth);
            SeasonGoals old = GoalsOf(sign);
            ReadMonths(sign, out int bestMonth);
            GoalSeason now = SeasonAt(season, firstMonth);
            SeasonGoals next = old.Set && season <= old.Season
                ? old
                : SeasonGoalRules.Next(old, season, facts, old.Set ? SeasonAt(old.Season, firstMonth) : default, SeasonAt(season - 1, firstMonth), now, bestMonth);
            bool turned = next.Season != old.Season || !old.Set;
            if (season == next.Season)
                next = SeasonGoalRules.Step(next, facts, now);
            if (next.Equals(old))
                return true;
            Save(sign, old, next);
            if (turned)
                Mod.Log.Info($"Goals [new] ski area {SkiLog.Ent(sign)}, season {season}: {Text(next.Build)}, {Text(next.Guests)}, {Text(next.Run)}. " +
                             (old.Set ? $"Season {old.Season}: {Text(next.LastBuild)}, {Text(next.LastGuests)}, {Text(next.LastRun)}, {next.LastReached} reached" : "No season before"));
            else
                Mod.Log.Info($"Goals [reached] ski area {SkiLog.Ent(sign)}, season {season}: {Text(next.Build)}, {Text(next.Guests)}, {Text(next.Run)}");
            if (turned && next.LastReached == SeasonGoalRules.Slots)
                SkiChirpSystem.Current?.OfferGoals(sign);
            return true;
        }

        private static string Text(in SeasonGoal g) => $"{g.Kind} {g.Number.ToString(CultureInfo.InvariantCulture)}{(g.Reached ? " (reached)" : "")}";

        // ---- The saved rows

        /// <summary>The goals of an area. Set is false while it has none.</summary>
        internal SeasonGoals GoalsOf(Entity sign)
        {
            if (m_Goals.TryGetValue(sign, out SeasonGoals g))
                return g;
            if (EntityManager.TryGetSetting(sign, SkiSetting.GoalSeason, out int season))
                g = new SeasonGoals
                {
                    Set = true, Season = SeasonGoalRules.SeasonOf(season), CrowdDay = SeasonGoalRules.CrowdDayOf(season),
                    Build = Row(sign, SkiSetting.GoalBuild), Guests = Row(sign, SkiSetting.GoalGuests), Run = Row(sign, SkiSetting.GoalRun),
                    LastBuild = Row(sign, SkiSetting.LastGoalBuild), LastGuests = Row(sign, SkiSetting.LastGoalGuests), LastRun = Row(sign, SkiSetting.LastGoalRun),
                };
            m_Goals[sign] = g;
            return g;
        }

        private SeasonGoal Row(Entity sign, int key) => EntityManager.TryGetSetting(sign, key, out int row) ? SeasonGoalRules.Unpack(row) : default;

        private void Save(Entity sign, in SeasonGoals old, in SeasonGoals g)
        {
            m_Goals[sign] = g;
            Put(sign, SkiSetting.GoalSeason, SeasonGoalRules.PackSeason(g.Season, g.CrowdDay), !old.Set || old.Season != g.Season || old.CrowdDay != g.CrowdDay);
            Put(sign, SkiSetting.GoalBuild, old.Build, g.Build);
            Put(sign, SkiSetting.GoalGuests, old.Guests, g.Guests);
            Put(sign, SkiSetting.GoalRun, old.Run, g.Run);
            Put(sign, SkiSetting.LastGoalBuild, old.LastBuild, g.LastBuild);
            Put(sign, SkiSetting.LastGoalGuests, old.LastGuests, g.LastGuests);
            Put(sign, SkiSetting.LastGoalRun, old.LastRun, g.LastRun);
        }

        private void Put(Entity sign, int key, in SeasonGoal old, in SeasonGoal g) => Put(sign, key, SeasonGoalRules.Pack(g), !old.Equals(g));

        private void Put(Entity sign, int key, int row, bool changed)
        {
            if (changed)
                EntityManager.SetSetting(sign, key, row);   // perf-sync-ok: a few times per sign and season
        }

        // ---- What the area is known for (SpecialtyRules), not saved

        private readonly Dictionary<Entity, int> m_Specialties = new Dictionary<Entity, int>();

        private void KnownFor(Entity sign, int mask)
        {
            if (m_Specialties.TryGetValue(sign, out int old) && old == mask)
                return;
            m_Specialties[sign] = mask;
            Mod.Log.Info($"Goals [known] ski area {SkiLog.Ent(sign)} is known for: {(mask == 0 ? "nothing yet" : string.Join(", ", Names(mask)))}");
        }

        private static IEnumerable<string> Names(int mask)
        {
            for (Specialty s = Specialty.Families; s <= Specialty.BigMountain; s++)
                if (SpecialtyRules.Has(mask, s))
                    yield return s.ToString();
        }

        /// <summary>The area's specialties as bits, 0 before its first check after a load.</summary>
        internal int SpecialtiesOf(Entity sign) => m_Specialties.TryGetValue(sign, out int mask) ? mask : 0;

        // ---- The reward

        /// <summary>The factor on the chance of a ski day at this area today.</summary>
        internal double WordOfMouth(Entity sign) => !m_Armed ? 1.0 : SeasonGoalRules.WordOfMouth(GoalsOf(sign), SeasonNow(out _));

        /// <summary>This morning brings the opening crowd. <paramref name="opens"/>: the area takes skiers this morning in its season; the first such morning
        /// of the season takes the crowd that is due.</summary>
        internal bool Crowd(Entity sign, int dayKey, bool opens)
        {
            if (!m_Armed)
                return false;
            SeasonGoals g = GoalsOf(sign);
            if (!g.Set || g.LastReached < SeasonGoalRules.Slots)
                return false;
            int season = SeasonNow(out _);
            if (opens && SeasonGoalRules.CrowdDue(g, season))
            {
                SeasonGoals old = g;
                g.CrowdDay = SeasonGoalRules.DayMark(dayKey);
                Save(sign, old, g);
                Mod.Log.Info($"Goals [crowd] ski area {SkiLog.Ent(sign)}: the first morning of season {season} brings a crowd, all goals of the last one were reached");
            }
            return SeasonGoalRules.CrowdOn(g, season, dayKey);
        }

        // ---- What the rules read

        private int SeasonNow(out int firstMonth)
        {
            firstMonth = SkiClimateCalendar.SeasonFirstMonth(m_Climate, m_Prefabs);
            return m_Counter.IsArmed ? SeasonReportRules.SeasonOfKey(m_Counter.Ledger.MonthKey, firstMonth) : int.MinValue;
        }

        private GoalSeason SeasonAt(int season, int firstMonth) => SeasonGoalRules.Season(SeasonReportRules.FirstKey(season, firstMonth), m_Months, m_Watched);

        /// <summary>The stored months and the one in progress, its guests only. The most guests of one of them.</summary>
        private void ReadMonths(Entity sign, out int bestMonth)
        {
            ResortStarSystem.StoredMonths(EntityManager, sign, m_Months);
            if (m_Counter.Ledger.TryGet(SkiResortStatsSystem.ToRef(sign), out SkiResortLedger.Entry e))
                m_Months.Add(new StarMonth { Key = m_Counter.Ledger.MonthKey, Guests = (int)Math.Min(int.MaxValue, (long)e.This.Guests), Known = true });
            bestMonth = 0;
            foreach (StarMonth m in m_Months)
                bestMonth = Math.Max(bestMonth, m.Guests);
            m_SeasonReport.CopyMonths(sign, Entity.Null, m_Watched);
            for (int i = 0; i < m_Watched.Count; i++)
                m_Watched[i] = SeasonReportRules.InService(m_Watched[i]);
        }

        private bool Facts(Entity sign, out GoalFacts f)
        {
            f = default;
            if (!m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) || v.WriteHeld)
                return false;
            f.Lifts = v.PresaleResult.LiftsCounted;
            f.School = v.PresaleResult.SchoolActive;
            f.Lodges = v.PresaleResult.ActiveLodges;
            f.VerticalM = v.PresaleResult.VerticalM;
            f.Pump = m_Operations.HasPumpHouse(sign);
            for (int i = 0; i < m_Catalog.RowCount; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (!row.IsTrail || !row.Open || row.Gate != sign || !m_Attractiveness.TryGetRunScore(row.Entity, out SkiResortAttractivenessSystem.RunScoreView view) ||
                    view.Sign != sign || !view.Input.Served || !EntityManager.TryGetComponent(row.Entity, out SkiTrail trail) || trail.m_Kind == TrailRules.TrailCatTrack)
                    continue;
                f.Green += row.Band == (int)SlopeBand.Green ? 1 : 0;
                f.Blue += row.Band == (int)SlopeBand.Blue ? 1 : 0;
                f.Black += row.Band >= (int)SlopeBand.Black ? 1 : 0;
                if (trail.m_Kind != TrailRules.TrailGroomed)
                    continue;
                bool guns = (trail.m_Flags & TrailRules.FlagSnowmaking) != 0;
                f.WithGuns += guns ? 1 : 0;
                f.NoGuns += guns ? 0 : 1;
                f.Lit += (trail.m_Flags & TrailRules.FlagLights) != 0 ? 1 : 0;
                f.Parks += (trail.m_Flags & TrailRules.FlagPark) != 0 ? 1 : 0;
            }
            return true;
        }

        // ---- The hub

        /// <summary>One goal as it stands, for the hub.</summary>
        internal struct GoalView
        {
            public SeasonGoal Goal;
            public long Now;       // SeasonGoalRules.Now
            public bool Holds;     // reached, or true as things stand for a goal that counts at the end
        }

        /// <summary>What the hub shows, also while the game is paused. False while the area has no goals or no score.</summary>
        internal bool View(Entity sign, List<GoalView> now, out SeasonGoals goals)
        {
            now.Clear();
            goals = GoalsOf(sign);
            if (!goals.Set || !m_Counter.IsArmed || !Facts(sign, out GoalFacts facts))
                return false;
            SeasonNow(out int firstMonth);
            ReadMonths(sign, out _);
            GoalSeason season = SeasonAt(goals.Season, firstMonth);
            now.Add(ViewOf(goals.Build, facts, season));
            now.Add(ViewOf(goals.Guests, facts, season));
            now.Add(ViewOf(goals.Run, facts, season));
            return true;
        }

        private static GoalView ViewOf(in SeasonGoal g, in GoalFacts f, in GoalSeason s) =>
            new GoalView { Goal = g, Now = SeasonGoalRules.Now(g.Kind, f, s), Holds = g.Reached || SeasonGoalRules.Holds(g, f, s) };

        /// <summary>Dev (bridge op goals): every area's goals, as JSON.</summary>
        public string DevRead()
        {
            var sb = new StringBuilder("[");
            var now = new List<GoalView>();
            m_Attractiveness.CopySigns(m_Signs);
            foreach (Entity sign in m_Signs)
            {
                bool known = View(sign, now, out SeasonGoals g);
                sb.Append(sb.Length > 1 ? "," : "").Append("{\"sign\":\"").Append(sign.Index).Append(':').Append(sign.Version).Append("\",\"set\":").Append(g.Set ? "true" : "false")
                  .Append(",\"known\":").Append(known ? "true" : "false").Append(",\"season\":").Append(g.Season).Append(",\"crowdDay\":").Append(g.CrowdDay)
                  .Append(",\"wordOfMouth\":").Append(WordOfMouth(sign).ToString("0.##", CultureInfo.InvariantCulture)).Append(",\"knownFor\":\"").Append(string.Join(" ", Names(SpecialtiesOf(sign)))).Append("\",\"goals\":[");
                for (int i = 0; i < now.Count; i++)
                    sb.Append(i > 0 ? "," : "").Append("{\"kind\":\"").Append(now[i].Goal.Kind).Append("\",\"goal\":").Append(now[i].Goal.Number).Append(",\"now\":").Append(now[i].Now)
                      .Append(",\"holds\":").Append(now[i].Holds ? "true" : "false").Append(",\"reached\":").Append(now[i].Goal.Reached ? "true" : "false").Append('}');
                sb.Append("],\"last\":\"").Append(Text(g.LastBuild)).Append(", ").Append(Text(g.LastGuests)).Append(", ").Append(Text(g.LastRun)).Append("\"}");
            }
            return sb.Append(']').ToString();
        }

        /// <summary>Dev (bridge op goals): the next check makes a new set, as if the season had just turned. <paramref name="reached"/> of the goals that
        /// run now count as reached.</summary>
        public void DevTurn(int reached)
        {
            m_Attractiveness.CopySigns(m_Signs);
            foreach (Entity sign in m_Signs)
            {
                SeasonGoals old = GoalsOf(sign), g = old;
                if (!g.Set)
                    continue;
                g.Season = SeasonNow(out _) - 1;
                g.CrowdDay = 0;
                g.Build.Reached |= reached > 0;
                g.Guests.Reached |= reached > 1;
                g.Run.Reached |= reached > 2;
                Save(sign, old, g);
            }
            m_FrameKnown = false;
        }
    }
}
