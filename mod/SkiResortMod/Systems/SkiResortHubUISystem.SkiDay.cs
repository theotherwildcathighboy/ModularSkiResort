// SkiResortHubUISystem, the day ledger's bindings (contract 76, 1.1 T342 = round H-A of docs/research/1.1/DESIGN-HUB-LIFE.md). Data only: the
// UI rounds H-B ("Skiers today" + "Residents on skis" folds, the rider level mark) and H-C ("Today on the mountain") draw them.
//   `skiDay` (bindings.ts SkiDayState): every ski area's ledger day from SkiResortDaySystem (memory only): skiers by level, snowboarders,
//            residents / tourists, "no trail at their level", the missing line's level, lift rides, vertical skied, lessons, levels
//            gained, busiest lift, longest observed wait, last boarding, groomed last night, new snow, yesterday's totals, the newest 3
//            events (+ the count of the rest). Panel binding, no Demand: built only while observed, pushed when the ledger's Revision moved,
//            at most once per SkiDayRefreshFrames.
//   `residentSkiers` (ResidentSkiersState): the city-wide resident facts, one job over Citizen + SkiAbility (save row 22), scheduled at the
//            first observe and then once per in-game hour while observed, completed and pushed the next UI frame (no sync stall). Not Burst:
//            SkiAbilityRules reads managed static arrays (MixOf), so the job runs as plain C# on a worker; its own time is in the result
//            (`Day [cost] resident scan` line, once per load and on a 2x slower scan).
// One shape per TypeBegin: every element writes every field ("one-shape crash", PIPELINE).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.UI.Binding;
using Game.Citizens;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>`skiDay` is pushed at most this often while its numbers move (UI frames, about once a second).</summary>
        private const int SkiDayRefreshFrames = 60;

        private RawValueBinding m_SkiDayBinding, m_ResidentSkiersBinding;
        private SkiResortDaySystem m_DaySystem;
        private SkiLiftTicketSystem m_TicketSystem;
        private SimulationSystem m_SimForDay;
        private bool m_SkiDayWasActive, m_ResidentsWasActive, m_ResidentsKnown, m_ResidentScanInFlight, m_ResidentCostLogged;
        private int m_SkiDaySeenRev = int.MinValue, m_SkiDayFrames, m_ResidentsSeason, m_ScanSeason;
        private uint m_ResidentsFrame;
        private double m_ResidentJobMs, m_ResidentJobMaxMs;
        private SkiResidentTally m_Residents;
        private EntityQuery m_ResidentQuery;
        private NativeArray<int> m_ResidentResult;
        private JobHandle m_ResidentScan;
        private readonly List<Entity> m_DaySigns = new List<Entity>(8);

        private SkiResortDaySystem DaySystem => m_DaySystem ?? (m_DaySystem = World.GetExistingSystemManaged<SkiResortDaySystem>());

        /// <summary>OnCreate: the resident query and the scan's result slots.</summary>
        private void InitSkiDay()
        {
            m_SimForDay = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_ResidentQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<SkiAbility>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_ResidentResult = new NativeArray<int>(SkiResortDayRules.SlotCount, Allocator.Persistent);
        }

        private void DisposeSkiDay()
        {
            m_ResidentScan.Complete();
            if (m_ResidentResult.IsCreated)
                m_ResidentResult.Dispose();
        }

        /// <summary>A load: nothing known, fresh pushes.</summary>
        private void ResetSkiDay()
        {
            m_ResidentScan.Complete();
            m_ResidentScanInFlight = false;
            m_SkiDayWasActive = m_ResidentsWasActive = m_ResidentsKnown = m_ResidentCostLogged = false;
            m_SkiDaySeenRev = int.MinValue;
            m_SkiDayFrames = 0;
            m_Residents = default;
            m_ResidentsSeason = 0;
            m_ResidentJobMs = m_ResidentJobMaxMs = 0.0;
        }

        /// <summary>OnUpdate: both day bindings.</summary>
        private void PushSkiDay()
        {
            PushSkiDayLedger();
            PushResidentSkiers();
        }

        private void PushSkiDayLedger()
        {
            if (!m_SkiDayBinding.active)
            {
                m_SkiDayWasActive = false;
                return;
            }
            bool first = !m_SkiDayWasActive;
            m_SkiDayWasActive = true;
            SkiResortDaySystem day = DaySystem;
            int rev = day == null ? int.MinValue + 1 : day.Ready ? day.Revision : -day.Revision - 1;
            m_SkiDayFrames++;
            if (!first && (rev == m_SkiDaySeenRev || m_SkiDayFrames < SkiDayRefreshFrames))
                return;
            m_SkiDayFrames = 0;
            m_SkiDaySeenRev = rev;
            m_SkiDayBinding.Update();
        }

        // ================================================================ residentSkiers: the city scan

        private void PushResidentSkiers()
        {
            if (m_ResidentScanInFlight)
                HarvestResidentScan();
            if (!m_ResidentSkiersBinding.active)
            {
                m_ResidentsWasActive = false;
                return;
            }
            bool first = !m_ResidentsWasActive;
            m_ResidentsWasActive = true;
            if (m_TicketSystem == null)
                m_TicketSystem = World.GetExistingSystemManaged<SkiLiftTicketSystem>();
            int season = m_TicketSystem != null ? m_TicketSystem.SeasonKeyNow : 0;
            uint frame = m_SimForDay.frameIndex;
            bool due = !m_ResidentsKnown || season != m_ResidentsSeason ||
                       unchecked(frame - m_ResidentsFrame) >= (uint)SkiResortDayRules.FramesPerHour;
            if (due && !m_ResidentScanInFlight)
                ScheduleResidentScan(season, frame);
            if (first)
                m_ResidentSkiersBinding.Update();   // what is known now; the scan pushes its result the next frame
        }

        private void ScheduleResidentScan(int season, uint frame)
        {
            NativeList<ArchetypeChunk> chunks = m_ResidentQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle chunksHandle);
            m_ResidentScan = new ResidentScanJob
            {
                Chunks = chunks,
                CitizenType = GetComponentTypeHandle<Citizen>(isReadOnly: true),
                AbilityType = GetComponentTypeHandle<SkiAbility>(isReadOnly: true),
                Season = season,
                Output = m_ResidentResult,
            }.Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));
            chunks.Dispose(m_ResidentScan);
            Dependency = m_ResidentScan;
            m_ResidentScanInFlight = true;
            m_ScanSeason = season;
            m_ResidentsFrame = frame;
        }

        private void HarvestResidentScan()
        {
            m_ResidentScan.Complete();
            m_ResidentScanInFlight = false;
            NativeArray<int> o = m_ResidentResult;
            m_Residents = new SkiResidentTally
            {
                Rows = o[SkiResortDayRules.SlotRows], OnSkis = o[SkiResortDayRules.SlotOnSkis], SkiedThisSeason = o[SkiResortDayRules.SlotSkied],
                LessonThisSeason = o[SkiResortDayRules.SlotLesson], MovedUp = o[SkiResortDayRules.SlotMovedUp], GrewUp = o[SkiResortDayRules.SlotGrewUp],
                AdvancedPlus = o[SkiResortDayRules.SlotAdvanced], LocalAdvanced = o[SkiResortDayRules.SlotLocalAdvanced],
            };
            m_ResidentsSeason = m_ScanSeason;
            m_ResidentsKnown = true;
            double ms = o[SkiResortDayRules.SlotTicks] / 1000.0;   // the job writes microseconds
            m_ResidentJobMs = ms;
            bool slower = ms > 2.0 * Math.Max(m_ResidentJobMaxMs, 0.5);
            if (ms > m_ResidentJobMaxMs)
                m_ResidentJobMaxMs = ms;
            if (!m_ResidentCostLogged || slower)
            {
                m_ResidentCostLogged = true;
                Mod.Log.Info(FormattableString.Invariant(
                    $"Day [cost] resident scan: {m_Residents.Rows} residents with a SkiAbility row, {m_Residents.OnSkis} on skis, {ms:F2} ms on a worker ") +
                    FormattableString.Invariant($"(max {m_ResidentJobMaxMs:F2} ms this load; once per in-game hour while the fold is shown; season {m_ResidentsSeason})"));
            }
            m_ResidentSkiersBinding.Update();
        }

        /// <summary>Not Burst (see the file header). Sums every Citizen + SkiAbility row into the result slots.</summary>
        private struct ResidentScanJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> Chunks;
            [ReadOnly] public ComponentTypeHandle<Citizen> CitizenType;
            [ReadOnly] public ComponentTypeHandle<SkiAbility> AbilityType;
            public int Season;
            public NativeArray<int> Output;

            public void Execute()
            {
                long t0 = Stopwatch.GetTimestamp();
                var t = new SkiResidentTally();
                for (int c = 0; c < Chunks.Length; c++)
                {
                    ArchetypeChunk chunk = Chunks[c];
                    NativeArray<Citizen> citizens = chunk.GetNativeArray(ref CitizenType);
                    NativeArray<SkiAbility> abilities = chunk.GetNativeArray(ref AbilityType);
                    for (int i = 0; i < citizens.Length; i++)
                    {
                        Citizen z = citizens[i];
                        SkiAbility a = abilities[i];
                        bool visitor = (z.m_State & (CitizenFlags.Tourist | CitizenFlags.Commuter)) != 0;
                        SkiResortDayRules.AddResident(ref t, SkiCarrierRules.SkierHash(z.m_PseudoRandom, z.m_BirthDay), (byte)z.GetAge(), visitor,
                                                      a.Local, a.m_Skill, a.m_SeasonKey, a.m_Spare, Season);
                    }
                }
                Output[SkiResortDayRules.SlotRows] = t.Rows;
                Output[SkiResortDayRules.SlotOnSkis] = t.OnSkis;
                Output[SkiResortDayRules.SlotSkied] = t.SkiedThisSeason;
                Output[SkiResortDayRules.SlotLesson] = t.LessonThisSeason;
                Output[SkiResortDayRules.SlotMovedUp] = t.MovedUp;
                Output[SkiResortDayRules.SlotGrewUp] = t.GrewUp;
                Output[SkiResortDayRules.SlotAdvanced] = t.AdvancedPlus;
                Output[SkiResortDayRules.SlotLocalAdvanced] = t.LocalAdvanced;
                long us = (Stopwatch.GetTimestamp() - t0) * 1000000L / Stopwatch.Frequency;
                Output[SkiResortDayRules.SlotTicks] = (int)Math.Min(us, int.MaxValue);
            }
        }

        // ================================================================ writers


        /// <summary>bindings.ts SkiDayState (one shape: every field, every time).</summary>
        private void WriteSkiDayState(IJsonWriter writer)
        {
            SkiResortDaySystem day = DaySystem;
            bool ready = day != null && day.Ready;
            m_DaySigns.Clear();
            if (ready)
                day.CopyAreaSigns(m_DaySigns);
            int n = 0;
            foreach (Entity s in m_DaySigns)
                if (EntityManager.Exists(s) && day.TryGetArea(s, out _))
                    n++;
            writer.TypeBegin("SkiResortMod.SkiDayState");
            writer.PropertyName("ready");
            writer.Write(ready);
            writer.PropertyName("areas");
            writer.ArrayBegin(n);
            foreach (Entity s in m_DaySigns)
                if (EntityManager.Exists(s) && day.TryGetArea(s, out SkiDayArea a))
                    WriteSkiDayArea(writer, s, a);
            writer.ArrayEnd();
            writer.TypeEnd();
        }

        private void WriteSkiDayArea(IJsonWriter writer, Entity sign, SkiDayArea a)
        {
            a.Busiest(out long busiest, out int busiestRides);
            bool waited = a.LongestWait(out long waitLift, out uint waitFrames, out int waitMinute);
            writer.TypeBegin("SkiResortMod.SkiDayArea");
            writer.PropertyName("sign");
            UnityWriters.Write(writer, sign);
            writer.PropertyName("sinceLoad");
            writer.Write(a.SinceLoad);
            writer.PropertyName("skiers");
            writer.Write(a.Skiers);
            writer.PropertyName("skiersCapped");
            writer.Write(a.Capped);
            writer.PropertyName("levels");
            WriteInts(writer, a.Levels);
            writer.PropertyName("noLevel");
            WriteInts(writer, a.NoLevel);
            writer.PropertyName("missingLevel");
            writer.Write(SkiResortDayRules.MissingLevel(a.Levels, a.NoLevel));
            writer.PropertyName("boarders");
            writer.Write(a.Boarders);
            writer.PropertyName("residents");
            writer.Write(a.Residents);
            writer.PropertyName("tourists");
            writer.Write(a.Tourists);
            writer.PropertyName("rides");
            writer.Write(a.Rides);
            writer.PropertyName("verticalM");
            writer.Write(Fin((float)a.VerticalM));
            writer.PropertyName("lessons");
            writer.Write(a.Lessons);
            writer.PropertyName("levelsGained");
            writer.Write(a.LevelsGained);
            writer.PropertyName("lunches");
            writer.Write(a.Lunches);
            bool lunched = a.BusiestLodge(out long busiestLodge, out SkiDayLodge lodgeDay);
            writer.PropertyName("busiestLodge");
            UnityWriters.Write(writer, lunched ? SkiResortDaySystem.EntityOf(busiestLodge) : Entity.Null);
            writer.PropertyName("busiestLodgeLunches");
            writer.Write(lunched ? lodgeDay.Lunches : 0);
            writer.PropertyName("busiestLodgePeak");
            writer.Write(lunched ? lodgeDay.Peak : 0);
            writer.PropertyName("busiestLodgeMin");
            writer.Write(lunched ? lodgeDay.PeakMinute : -1);
            writer.PropertyName("busiestLift");
            UnityWriters.Write(writer, SkiResortDaySystem.EntityOf(busiest));
            writer.PropertyName("busiestRides");
            writer.Write(busiestRides);
            writer.PropertyName("waitLift");
            UnityWriters.Write(writer, waited ? SkiResortDaySystem.EntityOf(waitLift) : Entity.Null);
            writer.PropertyName("waitS");
            writer.Write(waited ? Fin(SkiResortDayRules.WaitSeconds(waitFrames)) : -1f);
            writer.PropertyName("waitMinute");
            writer.Write(waited ? waitMinute : -1);
            writer.PropertyName("lastBoardMinute");
            writer.Write(a.LastBoardMinute);
            writer.PropertyName("groomed");
            writer.Write(a.Groomed);
            writer.PropertyName("groomable");
            writer.Write(a.Groomable);
            writer.PropertyName("openTrails");
            writer.Write(a.OpenTrails);
            writer.PropertyName("newSnowCm");
            writer.Write(a.NewSnowCm);
            writer.PropertyName("yesterday");
            SkiDayTotals y = a.Yesterday;
            writer.TypeBegin("SkiResortMod.SkiDayTotals");
            writer.PropertyName("known");
            writer.Write(y.Known);
            writer.PropertyName("sinceLoad");
            writer.Write(y.SinceLoad);
            writer.PropertyName("skiers");
            writer.Write(y.Skiers);
            writer.PropertyName("rides");
            writer.Write(y.Rides);
            writer.PropertyName("verticalM");
            writer.Write(Fin((float)y.VerticalM));
            writer.PropertyName("lessons");
            writer.Write(y.Lessons);
            writer.PropertyName("levelsGained");
            writer.Write(y.LevelsGained);
            writer.PropertyName("lunches");
            writer.Write(y.Lunches);
            writer.TypeEnd();
            writer.PropertyName("events");
            writer.ArrayBegin(a.Events.Count);
            foreach (SkiDayEvent ev in a.Events)
            {
                Entity subject = SkiResortDaySystem.EntityOf(ev.Subject);
                // r23/hub: a street that is gone writes a null subject, so the UI says "a road" (never the sign's name as a street's)
                bool road = ev.Kind == SkiDayEventKind.RoadDebris || ev.Kind == SkiDayEventKind.RoadClear;
                if (road && (subject == Entity.Null || !EntityManager.Exists(subject)))
                    subject = Entity.Null;
                writer.TypeBegin("SkiResortMod.SkiDayEvent");
                writer.PropertyName("kind");
                writer.Write((int)ev.Kind);
                writer.PropertyName("minute");
                writer.Write(ev.Minute);
                writer.PropertyName("count");   // contract 88 (T354c): the event's number N, 0 for the older kinds
                writer.Write(ev.Count);
                writer.PropertyName("total");   // contract 92 (r23/hub): the second number M (PatrolSweep: open trails), 0 for the other kinds
                writer.Write(ev.Total);
                writer.PropertyName("extra");   // contract 97 (r70): the third number (PatrolSweep: patrol staff called in from home), 0 for the other kinds
                writer.Write(ev.Extra);
                writer.PropertyName("subject");
                UnityWriters.Write(writer, subject);
                writer.PropertyName("name");
                // The vanilla Name shape of the subject (a citizen's name for LocalUp; a lift's or trail's vanilla name otherwise: the UI prefers
                // its own lift / trail row names by `subject`). A subject that is gone writes the area's sign name.
                m_NameSystem.BindName(writer, subject != Entity.Null && EntityManager.Exists(subject) ? subject : sign);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("moreEvents");
            writer.Write(a.MoreEvents);
            writer.TypeEnd();
        }

        /// <summary>Contract 92 (r23/hub): ResortLive.cutOffRoad, the street's label (a custom name or the vanilla street name), "" for none.</summary>
        private string CutOffRoadName(Entity road) =>
            road != Entity.Null && EntityManager.Exists(road) ? m_NameSystem.GetRenderedLabelName(road) ?? "" : "";

        private static void WriteInts(IJsonWriter writer, int[] values)
        {
            writer.ArrayBegin(values.Length);
            foreach (int v in values)
                writer.Write(v);
            writer.ArrayEnd();
        }


        /// <summary>bindings.ts ResidentSkiersState: -1 in every count until the first scan; -1 in the season counts while the season is unknown
        /// (no ticket batch since the load).</summary>
        private void WriteResidentSkiersState(IJsonWriter writer)
        {
            bool known = m_ResidentsKnown;
            bool season = known && m_ResidentsSeason > 0;
            SkiResidentTally t = m_Residents;
            writer.TypeBegin("SkiResortMod.ResidentSkiersState");
            writer.PropertyName("known");
            writer.Write(known);
            writer.PropertyName("seasonKnown");
            writer.Write(season);
            writer.PropertyName("rows");
            writer.Write(known ? t.Rows : -1);
            writer.PropertyName("onSkis");
            writer.Write(known ? t.OnSkis : -1);
            writer.PropertyName("skiedThisSeason");
            writer.Write(season ? t.SkiedThisSeason : -1);
            writer.PropertyName("lessonThisSeason");
            writer.Write(season ? t.LessonThisSeason : -1);
            writer.PropertyName("movedUp");
            writer.Write(known ? t.MovedUp : -1);
            writer.PropertyName("grewUp");
            writer.Write(known ? t.GrewUp : -1);
            writer.PropertyName("advancedPlus");
            writer.Write(known ? t.AdvancedPlus : -1);
            writer.PropertyName("localAdvanced");
            writer.Write(known ? t.LocalAdvanced : -1);
            writer.TypeEnd();
        }
    }
}
