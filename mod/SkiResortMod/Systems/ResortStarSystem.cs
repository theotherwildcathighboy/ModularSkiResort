// The resort stars of every ski area (ResortStarRules: what each star needs). One number per Welcome Sign, saved as a SkiSetting row
// (SkiSetting.Stars). It only goes up: a closed season, a bad day or a lift that is gone takes no star.
//   Check   GameSimulation, every CheckFrames (64 times a day) and when a month closes. It waits for the area's first score after a load.
//   Load    an area without the row (a save from before the stars, a new area) gets what its records are worth, with one log line and no chirp;
//           one with old runs that wait for their conversion (Waits) gets it at the first check after that.
//   Sign    a bulldozed Welcome Sign leaves its stars and records on its lifts (SignsGone, also while paused). A sign without a row takes them (TakeKept).
//   Star    later each check that finds more stars saves them and offers one chirp (SkiChirpSystem.OfferStar), also for two at once.
//   Readers the hub (View), the tourism bonus (StarsOf), the season goals (Stock, View), the ski day (SpecialtiesOf: what the area is known for).

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class ResortStarSystem : GameSystemBase
    {
        private const int PassFrames = 512;
        private const uint CheckFrames = 4096;

        private SimulationSystem m_Simulation;
        private SkiGuestCounterSystem m_Counter;
        private SkiResortHistorySystem m_History;
        private SkiSeasonReportSystem m_SeasonReport;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiLiftChargeSystem m_LiftCharge;
        private SkiRunCatalogSystem m_Catalog;
        private SkiOperationsSystem m_Operations;
        private TrailSystem m_Trails;
        private TrailConvertSystem m_Convert;
        private SkiHotelSystem m_Hotels;
        private ClimateSystem m_Climate;
        private PrefabSystem m_Prefabs;
        private OffSeasonStaffSystem m_OffSeason;
        private EntityQuery m_Settings;   // every live owner of a small setting: signs, the city, lifts that keep stars

        private struct RecordRow
        {
            public StarRecord Record;
            public List<StarMonthLook> Newest;   // MonthsShown of them, oldest first
            public int BusGuests, BusPct;   // SpecialtyRules.BusMonth
            public int History, Month;   // the revision and the month it was made in
        }

        /// <summary>The months whose numbers the hub names beside the good ones.</summary>
        private const int MonthsShown = 4;

        private bool m_Armed, m_Disabled, m_FrameKnown;
        private uint m_LastFrame;
        private int m_SeenHistory, m_SeenFrozen;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private readonly List<Entity> m_Signs = new List<Entity>(8);
        private readonly HashSet<Entity> m_Checked = new HashSet<Entity>();
        private readonly Dictionary<Entity, RecordRow> m_Records = new Dictionary<Entity, RecordRow>();
        private readonly List<StarMonth> m_Months = new List<StarMonth>(64);
        private readonly List<SkiSeasonMonthRow> m_Watched = new List<SkiSeasonMonthRow>(36);
        private readonly List<StarNeed> m_Needs = new List<StarNeed>(4);
        private readonly List<SkiLiftChargeSystem.LiftSeasonRow> m_Lifts = new List<SkiLiftChargeSystem.LiftSeasonRow>(32);
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_LiftViews = new List<SkiResortAttractivenessSystem.LiftScoreView>(32);
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_Lodges = new List<SkiResortAttractivenessSystem.LodgeInfo>(16);
        private readonly HashSet<Entity> m_ServedNets = new HashSet<Entity>();   // the converted runs that a lift can serve (their first trail stands for all)
        private readonly Dictionary<Entity, int> m_LoggedMonth = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, SpecialtyRules.Known> m_Known = new Dictionary<Entity, SpecialtyRules.Known>();

        /// <summary>Moves when an area got a star and at every load.</summary>
        internal int Revision { get; private set; }

        /// <summary>Moves at every check: the hub sends the numbers of the next star again.</summary>
        internal int CheckRevision { get; private set; }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => PassFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            m_History = World.GetOrCreateSystemManaged<SkiResortHistorySystem>();
            m_SeasonReport = World.GetOrCreateSystemManaged<SkiSeasonReportSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_LiftCharge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Convert = World.GetOrCreateSystemManaged<TrailConvertSystem>();
            m_Hotels = World.GetOrCreateSystemManaged<SkiHotelSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Settings = GetEntityQuery(ComponentType.ReadWrite<SkiSetting>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            Mod.Log.Info($"{nameof(ResortStarSystem)} created (1 to {ResortStarRules.MaxStars} stars per ski area)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_FrameKnown = false;
            m_Checked.Clear();
            m_Records.Clear();
            m_LoggedMonth.Clear();
            m_Known.Clear();
            Revision++;
            CheckRevision++;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(ResortStarSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            if (!RunsSettled(ref m_SeenFrozen))
            {
                m_FrameKnown = false;
                return;
            }
            uint frame = m_Simulation.frameIndex;
            int history = m_History.Revision;
            if (m_FrameKnown && frame - m_LastFrame < CheckFrames && history == m_SeenHistory)
                return;
            try
            {
                m_Attractiveness.CopySigns(m_Signs);
                bool waits = m_Signs.Count == 0;
                foreach (Entity sign in m_Signs)
                    waits |= !Check(sign);
                m_FrameKnown = !waits;   // no score yet: again at the next pass
                m_LastFrame = frame;
                m_SeenHistory = history;
                CheckRevision++;
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(ResortStarSystem), " — no new stars until the next game load. Please report this stack", e);
            }
        }

        /// <summary>One area. False while its score is not there.</summary>
        private bool Check(Entity sign)
        {
            if (!EntityManager.LiveObject(sign) || EntityManager.HasComponent<Game.Tools.Temp>(sign))
                return true;
            if (Waits(sign))
                return true;   // m_Checked stays without it: its first check comes after the conversion, and quietly
            bool has = EntityManager.TryGetSetting(sign, SkiSetting.Stars, out int saved) || TakeKept(sign, out saved);   // first: the facts read what it takes
            if (!Facts(sign, true, out StarFacts facts))
                return false;
            LogMonth(sign);
            bool quiet = m_Checked.Add(sign) && !has;
            saved = ResortStarRules.Clamp(saved);
            int earned = ResortStarRules.Earned(facts, m_Needs);
            if (Math.Max(earned, saved) == ResortStarRules.MaxStars - 1)
                m_Hotels.Watch();   // the last star asks for a hotel: the next check knows
            if (earned <= saved)
                return true;
            EntityManager.SetSetting(sign, SkiSetting.Stars, earned);   // perf-sync-ok: at most five times per sign
            Revision++;
            Mod.Log.Info($"Stars [{(quiet ? "load" : "earned")}] ski area {SkiLog.Ent(sign)}: {saved} -> {earned} of {ResortStarRules.MaxStars} (attraction with everything open " +
                         $"{facts.Attraction}, best month {Math.Max(facts.BestMonth, facts.Record.BestMonth)} guests, {facts.Record.YearMonths} month(s) in a row with a result of " +
                         $"{facts.Record.YearNet}; {StockText(facts)})");
            if (!quiet)
            {
                SkiChirpSystem.Current?.OfferStar(sign, earned);
                SkiNewsSystem.Current?.NoteStar(sign, earned);
            }
            return true;
        }

        private static string StockText(in StarFacts f) =>
            $"{f.Trails} trail(s) from {ResortStarRules.CountFromM:F0} m on, colors {f.Bands}, {f.Lifts} lift(s), {f.Lodges} lodge(s), {f.MountainLodges} of them without a road, " +
            $"{ResortStarRules.Extras(f)} extra(s), {f.Hotels} hotel(s), good months {f.Record.GoodMonths} and {f.Record.GreatMonths}";

        /// <summary>One line per closed month with what the good months look at.</summary>
        private void LogMonth(Entity sign)
        {
            List<StarMonthLook> newest = m_Records.TryGetValue(sign, out RecordRow row) ? row.Newest : null;
            if (newest == null || newest.Count == 0)
                return;
            StarMonthLook m = newest[newest.Count - 1];
            if (m_LoggedMonth.TryGetValue(sign, out int key) && key == m.Key)
                return;
            m_LoggedMonth[sign] = m.Key;
            Mod.Log.Info($"Stars [month] ski area {SkiLog.Ent(sign)}, {SkiMoneyRules.YearOfKey(m.Key)}-{SkiMoneyRules.MonthOfKey(m.Key):00}: {m.Guests} guests, lifts open " +
                         $"{(m.OpenPct < 0 ? "not watched" : m.OpenPct + " %")}, no room in {m.FullPct} % of the lift hours; good for star 4: {ResortStarRules.GoodMonth(4, m)}, " +
                         $"for star 5: {ResortStarRules.GoodMonth(5, m)}. So far {row.Record.GoodMonths} and {row.Record.GreatMonths} good month(s)");
        }

        // ---- Old runs that wait for their conversion (TrailConvertSystem)

        /// <summary>The runs are the ones the player has: the load pass looked for old ones, and a pass went by since a conversion, so the score knows its
        /// trails. <paramref name="seen"/> = the caller's own mark.</summary>
        internal bool RunsSettled(ref int seen)
        {
            if (!m_Convert.Looked)
                return false;
            bool same = seen == m_Trails.FrozenVersion;
            seen = m_Trails.FrozenVersion;
            return same;
        }

        /// <summary>An old run of this area waits for its conversion: it scores nothing, so the area has no stars and no goals to count yet.</summary>
        internal bool Waits(Entity sign)
        {
            if (m_Trails.FrozenCount == 0)
                return false;
            for (int i = 0; i < m_Catalog.RowCount; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (!row.IsTrail && row.Gate == sign && m_Trails.IsFrozenArea(row.Entity))
                    return true;
            }
            return false;
        }

        /// <summary>These Welcome Signs are being deleted: their lifts keep their stars and the records behind them. Main thread, on the player's click, also while paused.</summary>
        internal void SignsGone(HashSet<Entity> signs)
        {
            if (!m_Armed)
                return;
            m_LiftCharge.CopyLiftSeason(m_Lifts);
            foreach (Entity sign in signs)
            {
                SkiNewsSystem.Current?.AreaGone(sign, m_Lifts);
                SkiRecordSystem.Current?.AreaGone(sign, m_Lifts);
                int stars = StarsOf(sign), lifts = 0;
                if (stars == 0)
                    continue;
                int row = ResortStarRules.KeptRow(stars, m_Simulation.frameIndex, sign.Index);
                StarRecord record = RecordOf(sign);
                record.BestMonth = Math.Max(record.BestMonth, GuestsNow(sign));
                foreach (SkiLiftChargeSystem.LiftSeasonRow lift in m_Lifts)
                {
                    if (lift.Sign != sign || !EntityManager.LiveObject(lift.Base))
                        continue;
                    lifts++;
                    if (EntityManager.TryGetSetting(lift.Base, SkiSetting.StarsKept, out int old) && ResortStarRules.KeptStars(old) > stars)
                        continue;
                    EntityManager.SetSetting(lift.Base, SkiSetting.StarsKept, row);   // perf-sync-ok: once per bulldozed sign
                    EntityManager.SetSetting(lift.Base, SkiSetting.StarsGood, ResortStarRules.PackGood(record));   // perf-sync-ok: once per bulldozed sign
                    EntityManager.SetSetting(lift.Base, SkiSetting.StarsBest, ResortStarRules.PackBest(record));   // perf-sync-ok: once per bulldozed sign
                }
                Mod.Log.Info($"Stars [kept] ski area {SkiLog.Ent(sign)} is deleted: {lifts} lift(s) keep its {stars} star(s) and {record.GoodMonths} and {record.GreatMonths} good month(s) for the next Welcome Sign");
            }
        }

        /// <summary>The stars that this area's lifts keep from a sign that is gone, with its records. They move to this one, and no lift keeps them any more.</summary>
        private bool TakeKept(Entity sign, out int stars)
        {
            int best = 0, good = 0, top = 0;
            m_LiftCharge.CopyLiftSeason(m_Lifts);
            SkiNewsSystem.Current?.AreaBuilt(sign, m_Lifts);
            SkiRecordSystem.Current?.AreaBuilt(sign, m_Lifts);
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in m_Lifts)
                if (lift.Sign == sign && EntityManager.TryGetSetting(lift.Base, SkiSetting.StarsKept, out int row) && ResortStarRules.KeptStars(row) > ResortStarRules.KeptStars(best))
                {
                    best = row;
                    good = EntityManager.TryGetSetting(lift.Base, SkiSetting.StarsGood, out int g) ? g : 0;
                    top = EntityManager.TryGetSetting(lift.Base, SkiSetting.StarsBest, out int b) ? b : 0;
                }
            stars = ResortStarRules.KeptStars(best);
            if (stars == 0)
                return false;
            using (NativeArray<Entity> owners = m_Settings.ToEntityArray(Allocator.Temp))   // perf-sync-ok: once per new sign
                foreach (Entity e in owners)
                    if (EntityManager.TryGetSetting(e, SkiSetting.StarsKept, out int row) && ResortStarRules.SameKept(row, best))
                    {
                        EntityManager.DropSetting(e, SkiSetting.StarsKept);
                        EntityManager.DropSetting(e, SkiSetting.StarsGood);
                        EntityManager.DropSetting(e, SkiSetting.StarsBest);
                    }
            EntityManager.SetSetting(sign, SkiSetting.Stars, stars);   // perf-sync-ok: once per new sign
            EntityManager.SetSetting(sign, SkiSetting.StarsGood, good);   // perf-sync-ok: once per new sign
            EntityManager.SetSetting(sign, SkiSetting.StarsBest, top);   // perf-sync-ok: once per new sign
            m_Records.Remove(sign);
            Revision++;
            Mod.Log.Info($"Stars [taken] ski area {SkiLog.Ent(sign)}: its lifts kept {stars} star(s) of a Welcome Sign that is gone");
            return true;
        }

        /// <summary>The saved stars of an area, 0 to 5.</summary>
        internal int StarsOf(Entity sign) => EntityManager.TryGetSetting(sign, SkiSetting.Stars, out int stars) ? ResortStarRules.Clamp(stars) : 0;

        /// <summary>What the hub shows, also while the game is paused: the stars (with those the next check saves) and what the next one needs, none at
        /// five and none while old runs wait (<paramref name="waits"/>). False while the area has no score.</summary>
        internal bool View(Entity sign, List<StarNeed> needs, out int stars, out bool waits) => View(sign, needs, out stars, out waits, out _);

        internal bool View(Entity sign, List<StarNeed> needs, out int stars, out bool waits, out StarFacts facts)
        {
            facts = default;
            needs.Clear();
            stars = StarsOf(sign);
            waits = Waits(sign);
            if (waits)
                return true;
            if (!Facts(sign, false, out facts))
                return false;
            stars = Math.Max(stars, ResortStarRules.Earned(facts, needs));
            ResortStarRules.Needs(stars + 1, facts, needs);
            if (stars == ResortStarRules.MaxStars - 1)
                m_Hotels.Watch();
            return true;
        }

        /// <summary>The newest months with guests and their numbers, oldest first. Null before the area's first record.</summary>
        internal List<StarMonthLook> MonthsOf(Entity sign) => m_Records.TryGetValue(sign, out RecordRow row) ? row.Newest : null;

        /// <summary>Moves when the hotels of a ski area do: the hub sends the last star's needs again.</summary>
        internal int HotelRevision => m_Hotels.BelongRevision;

        /// <summary>Dev (bridge op stars): every area with a score, its saved stars and what the next one needs, as JSON.</summary>
        public string DevRead()
        {
            var sb = new StringBuilder("[");
            var needs = new List<StarNeed>();
            m_Attractiveness.CopySigns(m_Signs);
            foreach (Entity sign in m_Signs)
            {
                bool known = View(sign, needs, out int stars, out bool waits);
                sb.Append(sb.Length > 1 ? "," : "").Append("{\"sign\":\"").Append(sign.Index).Append(':').Append(sign.Version).Append("\",\"saved\":").Append(StarsOf(sign))
                  .Append(",\"stars\":").Append(stars).Append(",\"known\":").Append(known ? "true" : "false").Append(",\"waits\":").Append(waits ? "true" : "false").Append(",\"needs\":[");
                for (int i = 0; known && i < needs.Count; i++)
                    sb.Append(i > 0 ? "," : "").Append("{\"kind\":\"").Append(needs[i].Kind).Append("\",\"now\":").Append(needs[i].Now).Append(",\"goal\":").Append(needs[i].Goal)
                      .Append(",\"months\":").Append(needs[i].Months).Append(",\"done\":").Append(needs[i].Done ? "true" : "false").Append('}');
                sb.Append("],\"months\":[");
                List<StarMonthLook> months = MonthsOf(sign);
                for (int i = 0; months != null && i < months.Count; i++)
                    sb.Append(i > 0 ? "," : "").Append("{\"key\":").Append(months[i].Key).Append(",\"guests\":").Append(months[i].Guests).Append(",\"open\":").Append(months[i].OpenPct)
                      .Append(",\"full\":").Append(months[i].FullPct).Append('}');
                sb.Append("]}");
            }
            return sb.Append(']').ToString();
        }

        /// <summary>Dev (bridge op stars): saves this many stars on every area; the next check gives back what it has earned, with its chirp.</summary>
        public void DevSet(int stars)
        {
            m_Attractiveness.CopySigns(m_Signs);
            foreach (Entity sign in m_Signs)
                EntityManager.SetSetting(sign, SkiSetting.Stars, ResortStarRules.Clamp(stars));
            m_FrameKnown = false;
            Revision++;
        }

        private SkiSeasonSystem m_Seasons;   // lazily: the areas' season dates

        /// <summary>The months in which the area's season opens and closes, 0..11, -1 = never. No part of Stock: dates say nothing about what stands there.</summary>
        internal void DatesOf(Entity sign, out int openMonth, out int closeMonth)
        {
            m_Seasons ??= World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            SeasonWindow dates = m_Seasons.WindowOf(sign);
            openMonth = SeasonWindowRules.OpenMonth(dates);
            closeMonth = SeasonWindowRules.CloseMonth(dates);
        }

        /// <summary>What stands in the area, open or closed: a season, a night, avalanche danger, control work, debris, no snow, no power and a Close by the
        /// player change nothing. False while the area has no score.</summary>
        // One walk over the catalog's rows, a few hundred at most, at a check and at a hub push.
        internal bool Stock(Entity sign, out GoalFacts f)
        {
            f = default;
            if (!m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) || v.WriteHeld)
                return false;
            f.School = v.BuiltResult.SchoolActive;
            f.Lodges = v.BuiltResult.ActiveLodges;
            f.VerticalM = v.BuiltResult.VerticalM;
            f.Attraction = v.BuiltResult.Attraction;
            f.Pump = m_Operations.HasPumpHouse(sign);
            f.Patrols = m_Attractiveness.PatrolsBuilt(sign);
            f.Shed = m_Operations.HasShed(sign);
            f.GroomCounts = m_Operations.InForceFor(sign);
            f.BusStops = m_Attractiveness.BusStopsThatRun(sign, m_OffSeason, RowOf(sign).BusGuests > 0);
            f.AvalancheTrails = SkiHazardSystem.TrailsWithZone(sign);
            m_Attractiveness.CopyLiftViews(m_LiftViews);
            foreach (SkiResortAttractivenessSystem.LiftScoreView lift in m_LiftViews)
            {
                bool stands = lift.Sign == sign && lift.Complete, counts = stands && lift.LengthM >= ResortStarRules.CountFromM;
                f.Lifts += counts ? 1 : 0;
                f.ShortLifts += stands && !counts ? 1 : 0;
            }
            m_Attractiveness.CopyActiveLodgeInfo(sign, m_Lodges);
            foreach (SkiResortAttractivenessSystem.LodgeInfo lodge in m_Lodges)
                f.MountainLodges += NoRoad(lodge, lodge.Supplied) ? 1 : 0;
            m_Attractiveness.CopyInactiveLodgeInfo(sign, m_Lodges);
            foreach (SkiResortAttractivenessSystem.LodgeInfo lodge in m_Lodges)
                f.MountainLodges += NoRoad(lodge, m_OffSeason.IsClosedByResort(lodge.Lodge)) ? 1 : 0;   // closed for the season: nobody supplies it now
            m_ServedNets.Clear();
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < m_Catalog.RowCount; i++)
                {
                    SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                    if (!row.IsTrail || row.Gate != sign || !EntityManager.TryGetComponent(row.Entity, out SkiTrail trail) || trail.m_Kind == TrailRules.TrailCatTrack)
                        continue;
                    // The trails of one converted run score as one: the first has the score, the others are served with it
                    Entity net = (trail.m_Flags & TrailRules.FlagBandPinned) == 0 ? Entity.Null : trail.m_Source != Entity.Null ? trail.m_Source : trail.m_Link;
                    bool scored = m_Attractiveness.TryGetRunScore(row.Entity, out SkiResortAttractivenessSystem.RunScoreView view) && view.Sign == sign, served = scored && view.ServedBuilt;
                    if (pass == 0)
                    {
                        if (served && net != Entity.Null)
                            m_ServedNets.Add(net);
                        continue;
                    }
                    if (!served && (scored || net == Entity.Null || !m_ServedNets.Contains(net)))
                        continue;
                    ResortStarRules.AddTrail(ref f, row.Band, row.LengthM, trail.m_Kind == TrailRules.TrailGroomed, (trail.m_Flags & TrailRules.FlagSnowmaking) != 0,
                                             (trail.m_Flags & TrailRules.FlagLights) != 0, (trail.m_Flags & TrailRules.FlagPark) != 0);
                }
            return true;
        }

        private static bool NoRoad(in SkiResortAttractivenessSystem.LodgeInfo lodge, bool supplied) =>
            !lodge.Merged && !lodge.HasRoad && lodge.LodgeIndex >= 0 && lodge.LodgeIndex < SkiCatalog.Lodges.Count &&
            LodgeSupplyRule.NoRoadNeeded(SkiCatalog.Lodges[lodge.LodgeIndex].RoadRule, false, supplied);

        /// <summary>What the area is known for, one name or two as bits, 0 before its first facts after a load.</summary>
        internal int SpecialtiesOf(Entity sign) => m_Known.TryGetValue(sign, out SpecialtyRules.Known known) ? known.Mask : 0;

        /// <summary>The same after a look at what stands there now. Only a check (<paramref name="check"/>) and the first look after a load move it.</summary>
        private int KnownFor(Entity sign, in GoalFacts g, bool check)
        {
            m_Known.TryGetValue(sign, out SpecialtyRules.Known known);
            if (known.Set && !check)
                return known.Mask;
            bool turned = SpecialtyRules.Hold(ref known, SpecialtyRules.Of(g), m_Simulation.frameIndex);
            m_Known[sign] = known;
            if (turned)
                Mod.Log.Info($"Stars [known] ski area {SkiLog.Ent(sign)} is known for: {(known.Mask == 0 ? "nothing yet" : SpecialtyRules.Text(known.Mask, ", "))}");
            return known.Mask;
        }

        private int GuestsNow(Entity sign) =>
            m_Counter.IsArmed && m_Counter.Ledger.TryGet(SkiResortStatsSystem.ToRef(sign), out SkiResortLedger.Entry e) ? (int)e.This.Guests : 0;

        private bool Facts(Entity sign, bool check, out StarFacts f)
        {
            f = default;
            if (!Stock(sign, out GoalFacts g))
                return false;
            RecordRow row = RowOf(sign);
            g.BusGuests = row.BusGuests;
            g.BusPct = row.BusPct;
            f.Lifts = g.Lifts;
            f.Lodges = g.Lodges;
            f.Trails = g.Trails;
            f.ShortLifts = g.ShortLifts;
            f.ShortTrails = g.ShortTrails;
            f.Attraction = g.Attraction;
            f.MountainLodges = g.MountainLodges;
            f.School = g.School;
            f.Patrol = g.Patrols > 0;
            f.Parks = g.Parks;
            f.Lit = g.Lit;
            f.Specialties = KnownFor(sign, g, check);
            f.Bands = (g.Green > 0 ? SkiResortScore.VarietyGreen : 0) | (g.Blue > 0 ? SkiResortScore.VarietyBlue : 0) | (g.Black > 0 ? SkiResortScore.VarietyBlack : 0);
            f.Hotels = m_Hotels.Totals(sign, out int hotels, out _, out _, out _) ? hotels : 0;
            f.BestMonth = GuestsNow(sign);
            f.Record = row.Record;
            return true;
        }

        /// <summary>The closed months on the sign's record, oldest first. A month nobody counted is left out.</summary>
        internal static void StoredMonths(EntityManager em, Entity sign, List<StarMonth> into)
        {
            into.Clear();
            if (!em.HasBuffer<SkiResortHistoryMonth>(sign))
                return;
            DynamicBuffer<SkiResortHistoryMonth> months = em.GetBuffer<SkiResortHistoryMonth>(sign, isReadOnly: true);
            for (int i = 0; i < months.Length; i++)
                if (!months[i].IsGap)
                {
                    int net = HubRules.NetMonth(months[i].Money, out bool unknown);
                    // A count that began in the middle of the month can miss its ski days: no 0 then
                    bool missed = months[i].m_SkiDays == 0 && (months[i].m_Flags & (HistoryFlags.Partial | HistoryFlags.SkiDaysPartial)) != 0;
                    into.Add(new StarMonth
                    {
                        Key = months[i].m_MonthKey, Guests = months[i].m_Tourists + months[i].m_Residents, Net = net, Known = !unknown, SkiDays = missed ? -1 : months[i].m_SkiDays,
                    });
                }
        }

        private StarRecord RecordOf(Entity sign) => RowOf(sign).Record;

        private RecordRow RowOf(Entity sign)
        {
            int month = m_Counter.Ledger.MonthKey;
            if (m_Records.TryGetValue(sign, out RecordRow row) && row.History == m_History.Revision && row.Month == month)
                return row;
            StoredMonths(EntityManager, sign, m_Months);
            m_SeasonReport.CopyMonths(sign, Entity.Null, m_Watched);
            m_Watched.RemoveAll(m => m.Key == month);   // a part of its hours only: it counts when it is over
            for (int i = 0; i < m_Watched.Count; i++)
                m_Watched[i] = SeasonReportRules.InService(m_Watched[i]);
            StarRecord before = ResortStarRules.Unpack(EntityManager.TryGetSetting(sign, SkiSetting.StarsGood, out int good) ? good : 0,
                                                       EntityManager.TryGetSetting(sign, SkiSetting.StarsBest, out int best) ? best : 0);
            StarRecord record = ResortStarRules.Record(m_Months, m_Watched, SkiClimateCalendar.SeasonFirstMonth(m_Climate, m_Prefabs), before);
            SpecialtyRules.BusMonth(m_Months, m_Watched, month, out int busGuests, out int busPct);
            row = new RecordRow
            {
                Record = record, Newest = ResortStarRules.Newest(m_Months, m_Watched, MonthsShown), BusGuests = busGuests, BusPct = busPct, History = m_History.Revision, Month = month,
            };
            m_Records[sign] = row;
            return row;
        }
    }
}
