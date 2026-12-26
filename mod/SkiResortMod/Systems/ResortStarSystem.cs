// The resort stars of every ski area (ResortStarRules: what each star needs). One number per Welcome Sign, saved as a SkiSetting row
// (SkiSetting.Stars). It only goes up: a closed season, a bad day or a lift that is gone takes no star.
//   Check   GameSimulation, every CheckFrames (64 times a day) and when a month closes. It waits for the area's first score after a load.
//   Load    an area without the row (a save from before the stars, a new area) gets what its records are worth, with one log line and no chirp.
//   Sign    a bulldozed Welcome Sign leaves its stars on its lifts (SignsGone, also while paused). A sign without a row takes them (TakeKept).
//   Star    later each check that finds more stars saves them and offers one chirp (SkiChirpSystem.OfferStar), also for two at once.
//   Readers the hub (SkiResortHubUISystem.Stars.cs, View: also while paused) and the tourism bonus (StarsOf, Revision).
// Logs: "Stars [load]", "Stars [earned]", "Stars [kept]" and "Stars [taken]".

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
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
        private EntityQuery m_Settings;   // every live owner of a small setting: signs, the city, lifts that keep stars

        private struct RecordRow
        {
            public StarRecord Record;
            public int History, Month;   // the revision and the month it was made in
        }

        private bool m_Armed, m_Disabled, m_FrameKnown;
        private uint m_LastFrame;
        private int m_SeenHistory;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private readonly List<Entity> m_Signs = new List<Entity>(8);
        private readonly HashSet<Entity> m_Checked = new HashSet<Entity>();
        private readonly Dictionary<Entity, RecordRow> m_Records = new Dictionary<Entity, RecordRow>();
        private readonly List<StarMonth> m_Months = new List<StarMonth>(64);
        private readonly List<SkiSeasonMonthRow> m_Watched = new List<SkiSeasonMonthRow>(36);
        private readonly List<StarNeed> m_Needs = new List<StarNeed>(4);
        private readonly List<SkiLiftChargeSystem.LiftSeasonRow> m_Lifts = new List<SkiLiftChargeSystem.LiftSeasonRow>(32);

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
            if (!Facts(sign, out StarFacts facts))
                return false;
            bool has = EntityManager.TryGetSetting(sign, SkiSetting.Stars, out int saved) || TakeKept(sign, out saved);
            bool quiet = m_Checked.Add(sign) && !has;
            saved = ResortStarRules.Clamp(saved);
            int earned = ResortStarRules.Earned(facts, m_Needs);
            if (earned <= saved)
                return true;
            EntityManager.SetSetting(sign, SkiSetting.Stars, earned);   // perf-sync-ok: at most five times per sign
            Revision++;
            Mod.Log.Info($"Stars [{(quiet ? "load" : "earned")}] ski area {SkiLog.Ent(sign)}: {saved} -> {earned} of {ResortStarRules.MaxStars} (attraction with everything open " +
                         $"{facts.Attraction}, best month {Math.Max(facts.BestMonth, facts.Record.BestMonth)} guests, {facts.Record.YearMonths} month(s) in a row with a result of " +
                         $"{facts.Record.YearNet}, lifts open {facts.Record.LiftPct} % in {facts.Record.WatchMonths} month(s))");
            if (!quiet)
                SkiChirpSystem.Current?.OfferStar(sign, earned);
            return true;
        }

        /// <summary>These Welcome Signs are being deleted: their lifts keep their stars. Main thread, on the player's click, also while paused.</summary>
        internal void SignsGone(HashSet<Entity> signs)
        {
            if (!m_Armed)
                return;
            foreach (Entity sign in signs)
            {
                int stars = StarsOf(sign), lifts = 0;
                if (stars == 0)
                    continue;
                int row = ResortStarRules.KeptRow(stars, m_Simulation.frameIndex, sign.Index);
                m_LiftCharge.CopyLiftSeason(m_Lifts);
                foreach (SkiLiftChargeSystem.LiftSeasonRow lift in m_Lifts)
                {
                    if (lift.Sign != sign || !EntityManager.LiveObject(lift.Base))
                        continue;
                    lifts++;
                    if (!EntityManager.TryGetSetting(lift.Base, SkiSetting.StarsKept, out int old) || ResortStarRules.KeptStars(old) <= stars)
                        EntityManager.SetSetting(lift.Base, SkiSetting.StarsKept, row);   // perf-sync-ok: once per bulldozed sign
                }
                Mod.Log.Info($"Stars [kept] ski area {SkiLog.Ent(sign)} is deleted: {lifts} lift(s) keep its {stars} star(s) for the next Welcome Sign");
            }
        }

        /// <summary>The stars that this area's lifts keep from a sign that is gone. They move to this one, and no lift keeps them any more.</summary>
        private bool TakeKept(Entity sign, out int stars)
        {
            int best = 0;
            m_LiftCharge.CopyLiftSeason(m_Lifts);
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in m_Lifts)
                if (lift.Sign == sign && EntityManager.TryGetSetting(lift.Base, SkiSetting.StarsKept, out int row) && ResortStarRules.KeptStars(row) > ResortStarRules.KeptStars(best))
                    best = row;
            stars = ResortStarRules.KeptStars(best);
            if (stars == 0)
                return false;
            using (NativeArray<Entity> owners = m_Settings.ToEntityArray(Allocator.Temp))   // perf-sync-ok: once per new sign
                foreach (Entity e in owners)
                    if (EntityManager.TryGetSetting(e, SkiSetting.StarsKept, out int row) && ResortStarRules.SameKept(row, best))
                        EntityManager.DropSetting(e, SkiSetting.StarsKept);
            EntityManager.SetSetting(sign, SkiSetting.Stars, stars);   // perf-sync-ok: once per new sign
            Revision++;
            Mod.Log.Info($"Stars [taken] ski area {SkiLog.Ent(sign)}: its lifts kept {stars} star(s) of a Welcome Sign that is gone");
            return true;
        }

        /// <summary>The saved stars of an area, 0 to 5.</summary>
        internal int StarsOf(Entity sign) => EntityManager.TryGetSetting(sign, SkiSetting.Stars, out int stars) ? ResortStarRules.Clamp(stars) : 0;

        /// <summary>What the hub shows, also while the game is paused: the stars (with those the next check saves) and what the next one needs, none at
        /// five. False while the area has no score.</summary>
        internal bool View(Entity sign, List<StarNeed> needs, out int stars)
        {
            needs.Clear();
            stars = StarsOf(sign);
            if (!Facts(sign, out StarFacts facts))
                return false;
            stars = Math.Max(stars, ResortStarRules.Earned(facts, needs));
            ResortStarRules.Needs(stars + 1, facts, needs);
            return true;
        }

        /// <summary>Dev (bridge op stars): every area with a score, its saved stars and what the next one needs, as JSON.</summary>
        public string DevRead()
        {
            var sb = new StringBuilder("[");
            var needs = new List<StarNeed>();
            m_Attractiveness.CopySigns(m_Signs);
            foreach (Entity sign in m_Signs)
            {
                bool known = View(sign, needs, out int stars);
                sb.Append(sb.Length > 1 ? "," : "").Append("{\"sign\":\"").Append(sign.Index).Append(':').Append(sign.Version).Append("\",\"saved\":").Append(StarsOf(sign))
                  .Append(",\"stars\":").Append(stars).Append(",\"known\":").Append(known ? "true" : "false").Append(",\"needs\":[");
                for (int i = 0; known && i < needs.Count; i++)
                    sb.Append(i > 0 ? "," : "").Append("{\"kind\":\"").Append(needs[i].Kind).Append("\",\"now\":").Append(needs[i].Now).Append(",\"goal\":").Append(needs[i].Goal)
                      .Append(",\"months\":").Append(needs[i].Months).Append(",\"done\":").Append(needs[i].Done ? "true" : "false").Append('}');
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

        private bool Facts(Entity sign, out StarFacts f)
        {
            f = default;
            if (!m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) || v.WriteHeld)
                return false;
            SkiResortScore.Result r = v.PresaleResult;
            f.Lifts = r.LiftsCounted;
            f.Lodges = r.ActiveLodges;
            f.Trails = r.RunsCounted;
            f.Attraction = r.Attraction;
            f.Bands = r.VarietyBands;
            if (m_Counter.IsArmed && m_Counter.Ledger.TryGet(SkiResortStatsSystem.ToRef(sign), out SkiResortLedger.Entry e))
                f.BestMonth = e.This.Guests;
            f.Record = RecordOf(sign);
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
                    into.Add(new StarMonth { Key = months[i].m_MonthKey, Guests = months[i].m_Tourists + months[i].m_Residents, Net = net, Known = !unknown });
                }
        }

        private StarRecord RecordOf(Entity sign)
        {
            int month = m_Counter.Ledger.MonthKey;
            if (m_Records.TryGetValue(sign, out RecordRow row) && row.History == m_History.Revision && row.Month == month)
                return row.Record;
            StoredMonths(EntityManager, sign, m_Months);
            m_SeasonReport.CopyMonths(sign, Entity.Null, m_Watched);
            m_Watched.RemoveAll(m => m.Key == month);   // a part of its hours only: it counts when it is over
            for (int i = 0; i < m_Watched.Count; i++)
                m_Watched[i] = SeasonReportRules.InService(m_Watched[i]);
            StarRecord record = ResortStarRules.Record(m_Months, m_Watched);
            m_Records[sign] = new RecordRow { Record = record, History = m_History.Revision, Month = month };
            return record;
        }
    }
}
