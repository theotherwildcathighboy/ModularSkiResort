// Resort city tourism bonus. The rules are TourismBonusRules (pure, ResortBatch TB-*). This system:
//   1. reads each ski area's last score (SkiResortAttractivenessSystem: Result and active lodges) and its stars (ResortStarSystem) when that
//      system's Generation, a star or the "Resort tourism bonus" option changes, and sums the areas into the city bonus (0 = off);
//   2. writes it into the city's CityModifier buffer as ONE more Relative Attractiveness modifier (the vanilla airport pattern);
//   3. samples the city's tourist count for the hub's day mean (TouristDayMean);
//   4. counts the open areas and lowers vanilla's cold threshold for tourist arrivals while one is open
//      (ResortTourismBonusSystem.Cold.cs, ColdTourismRules).
//
// Engine facts (decompile 1.6.0f1 / 1.6.2f1, unchanged between them):
//   - CityModifierUpdateSystem (GameSimulation, interval 256) clears the city's CityModifier buffer and rebuilds it from policies and
//     CityEffectProvider buildings (CityModifierUpdateSystem.cs:119-121, 269-272). Relative modifiers stack y' = y (1 + d) + d (:229).
//   - TourismSystem (every 32,768 frames) applies it after the logistic: A += A * y (TourismSystem.cs:104-106). Tourism Overhaul reads
//     that A (tourism-lab REPORT 2.1).
//   - CityModifierType.Attractiveness is 0. The buffer may be shorter than that when nothing has a modifier: we grow it as vanilla does.
//
// Idempotent re-apply: this system runs every simulation frame right after CityModifierUpdateSystem and writes only when the buffer no
// longer holds the value it wrote last (vanilla rebuilt it) or the bonus changed. A rebuild is followed within the same frame, so
// TourismSystem never reads the buffer without the bonus (bridge A/B: 8 game days, no drift, tourism-lab 2.3).
// Nothing is saved: the buffer is serialized with the city, but vanilla rebuilds it 256 frames after a load, and this system writes
// nothing for the first SettleFrames after a load (so a save's stacked value is never stacked again). An uninstall is clean.
// The write is a Burst job on Dependency (EngineNotes/SkiResortTourism.md, Sync points). Off (option 0, no ski area): a setting read.
// Log: one line per load with the option, then a line only when the applied bonus moved TourismBonusRules.LogStepPct or turned on / off.

using System;
using System.Collections.Generic;
using System.Globalization;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class ResortTourismBonusSystem : GameSystemBase
    {
        /// <summary>Frames after a load before the first write: vanilla's first rebuild (interval 256) has replaced the saved buffer by then.</summary>
        private const uint SettleFrames = 512;

        /// <summary>One ski area's part of the last sum (the hub's tip).</summary>
        internal struct AreaView
        {
            public Entity Sign;
            public int LiftLines, TierPoints;
            public int Stars;   // those that count now
            public float SizePct, BonusPct;
            public int OpenSharePct;
        }

        private CitySystem m_CitySystem;
        private SimulationSystem m_Simulation;
        private SkiResortAttractivenessSystem m_Attract;
        private ResortStarSystem m_Stars;
        private CountHouseholdDataSystem m_Households;
        private CityModifierUpdateSystem m_ModifierUpdate;   // LastSystemVersion moves when vanilla rebuilt the buffer (every 256 frames)
        private uint m_ModifierVersionSeen;
        // LastSystemVersion moves when a policy event rebuilt the buffer (ModifiedSystem.cs:369-375 and RequireForUpdate :506, 1.7.0f1)
        private Game.Policies.ModifiedSystem m_PolicyModified;
        private uint m_PolicyVersionSeen;

        /// <summary>The write's state, owned by ApplyJob between schedules.</summary>
        private struct ApplyState
        {
            public float2 Vanilla, Written;
            public double AppliedPct;
            public byte HaveWritten;
        }

        [BurstCompile]
        private struct ApplyJob : IJob
        {
            public Entity CityEntity;   // not "City": the lock tool would read the name as Game.City.City
            public double TargetPct;
            public BufferLookup<CityModifier> Modifiers;
            public NativeArray<ApplyState> State;

            public void Execute()
            {
                if (!Modifiers.TryGetBuffer(CityEntity, out DynamicBuffer<CityModifier> mods))
                    return;
                const int type = (int)CityModifierType.Attractiveness;
                ApplyState s = State[0];
                float2 now = mods.Length > type ? mods[type].m_Delta : float2.zero;
                bool rebuilt = s.HaveWritten == 0 || math.any(now != s.Written);
                if (!rebuilt && TargetPct == s.AppliedPct)
                    return;
                if (rebuilt)
                    s.Vanilla = now;
                float2 value = s.Vanilla;
                if (TargetPct > 0.0)
                    value.y = TourismBonusRules.StackRelative(s.Vanilla.y, (float)(TargetPct / 100.0));
                while (mods.Length <= type)
                    mods.Add(default);
                mods[type] = new CityModifier { m_Delta = value };
                s.Written = value;
                s.AppliedPct = TargetPct;
                s.HaveWritten = TargetPct > 0.0 ? (byte)1 : (byte)0;
                State[0] = s;
            }
        }

        private BufferLookup<CityModifier> m_ModifierLookup;
        private NativeArray<ApplyState> m_ApplyState;
        private JobHandle m_ApplyJob;
        private bool m_ApplyLive;
        private double m_ScheduledPct = double.NaN;

        private readonly List<Entity> m_Signs = new List<Entity>(4);
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_Lodges = new List<SkiResortAttractivenessSystem.LodgeInfo>(8);
        private readonly Dictionary<Entity, AreaView> m_Areas = new Dictionary<Entity, AreaView>();
        private readonly TouristDayMean m_DayMean = new TouristDayMean();

        private bool m_InGame;
        private uint m_LoadFrame, m_LastSample;
        private int m_LastGeneration = int.MinValue, m_StarsSeen, m_CapPct = -1;
        private double m_SumPct, m_TargetPct, m_LoggedPct;
        private bool m_LoggedOnce;

        // The write's last state read back from ApplyJob: the bonus it carried, and whether it wrote.
        private double m_AppliedPct;
        private bool m_HaveWritten;

        /// <summary>The bonus in the city's modifier now, percent (0 = none).</summary>
        internal float AppliedPct => m_HaveWritten ? (float)m_AppliedPct : 0f;

        /// <summary>The option's cap, percent (0 = off).</summary>
        internal int CapPct => m_CapPct < 0 ? SkiResortSettings.CapPctOf(Mod.Settings) : m_CapPct;

        /// <summary>The areas' sum before the cap, percent.</summary>
        internal float SumPct => (float)m_SumPct;

        /// <summary>The city's tourist count averaged over the last game day (-1 until 3 game hours are sampled after a load).</summary>
        internal int TouristsDayMean => m_DayMean.Mean;

        internal bool TryGetArea(Entity sign, out AreaView view) => m_Areas.TryGetValue(sign, out view);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Attract = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Stars = World.GetOrCreateSystemManaged<ResortStarSystem>();
            m_Households = World.GetOrCreateSystemManaged<CountHouseholdDataSystem>();
            m_ModifierUpdate = World.GetOrCreateSystemManaged<CityModifierUpdateSystem>();
            m_PolicyModified = World.GetOrCreateSystemManaged<Game.Policies.ModifiedSystem>();
            m_ModifierLookup = GetBufferLookup<CityModifier>();
            m_ApplyState = new NativeArray<ApplyState>(1, Allocator.Persistent);
            CreateCold();
            Mod.Log.Info($"{nameof(ResortTourismBonusSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_InGame = mode.IsGame();
            m_LoadFrame = m_LastSample = m_Simulation.frameIndex;
            m_LastGeneration = int.MinValue;
            m_CapPct = -1;
            m_SumPct = m_TargetPct = m_LoggedPct = 0.0;
            m_LoggedOnce = false;
            m_ApplyJob.Complete();
            m_ApplyLive = false;
            m_ApplyState[0] = default;
            m_ScheduledPct = double.NaN;
            m_ModifierVersionSeen = m_ModifierUpdate.LastSystemVersion;
            m_PolicyVersionSeen = m_PolicyModified.LastSystemVersion;
            m_AppliedPct = 0.0;
            m_HaveWritten = false;
            m_Areas.Clear();
            m_DayMean.Clear();
            ResetColdForLoad();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(ResortTourismBonusSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_InGame)
                return;
            Entity city = m_CitySystem.City;
            if (city == Entity.Null)
                return;
            uint frame = m_Simulation.frameIndex;
            if (frame - m_LoadFrame < SettleFrames)
                return;

            if (frame - m_LastSample >= (uint)TouristDayMean.SampleFrames)
            {
                m_LastSample = frame;
                m_DayMean.Add(m_Households.TouristCitizenCount);
            }

            int cap = SkiResortSettings.CapPctOf(Mod.Settings);
            if (cap != m_CapPct || m_Attract.Generation != m_LastGeneration || m_Stars.Revision != m_StarsSeen)
                Recompute(cap);
            StepCold();

            SettleApply();
            // Vanilla rebuilt the buffer: the 256-frame update, or a city policy toggle (ModifiedSystem, Modification4)
            bool rebuilt = m_ModifierUpdate.LastSystemVersion != m_ModifierVersionSeen || m_PolicyModified.LastSystemVersion != m_PolicyVersionSeen;
            m_ModifierVersionSeen = m_ModifierUpdate.LastSystemVersion;
            m_PolicyVersionSeen = m_PolicyModified.LastSystemVersion;
            if (m_TargetPct <= 0.0 && !m_HaveWritten && !m_ApplyLive)
                return;
            if (!EntityManager.HasBuffer<CityModifier>(city))
                return;
            if (rebuilt || m_TargetPct != m_ScheduledPct)
                ScheduleApply(city);
        }

        protected override void OnDestroy()
        {
            m_ApplyJob.Complete();
            if (m_ApplyState.IsCreated)
                m_ApplyState.Dispose();
            base.OnDestroy();
        }

        /// <summary>A finished ApplyJob's state into the fields the hub reads (AppliedPct). A job still running is left alone.</summary>
        private void SettleApply()
        {
            if (!m_ApplyLive || !m_ApplyJob.IsCompleted)
                return;
            m_ApplyJob.Complete();   // perf-sync-ok: the job is finished (IsCompleted), this only releases the handle
            m_ApplyLive = false;
            ApplyState s = m_ApplyState[0];
            m_AppliedPct = s.AppliedPct;
            m_HaveWritten = s.HaveWritten != 0;
        }

        /// <summary>The areas' parts and the city target from the attractiveness system's last recompute.</summary>
        private void Recompute(int cap)
        {
            bool capChanged = cap != m_CapPct;
            m_CapPct = cap;
            m_LastGeneration = m_Attract.Generation;
            m_StarsSeen = m_Stars.Revision;
            m_Areas.Clear();
            double sum = 0.0, sumStars = 0.0;
            int open = 0;
            m_Attract.CopySigns(m_Signs);
            for (int s = 0; s < m_Signs.Count; s++)
            {
                Entity sign = m_Signs[s];
                if (!m_Attract.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v))
                    continue;
                SkiResortScore.Result r = v.Result;
                if (ColdTourismRules.IsOpenArea(r.Efficiency, r.SeasonRuns))   // The area-season state
                    open++;
                int points = 0;
                m_Attract.CopyActiveLodgeInfo(sign, m_Lodges);
                for (int i = 0; i < m_Lodges.Count; i++)
                {
                    int at = m_Lodges[i].LodgeIndex;
                    string id = at >= 0 && at < SkiCatalog.Lodges.Count ? SkiCatalog.Lodges[at].Id : null;
                    points += TourismBonusRules.TierPointsOf(id, m_Lodges[i].Merged);
                }
                int liftLines = r.LiftsCounted - r.LiftsClosedForDay;   // a lift the player keeps closed is no lift line
                double size = TourismBonusRules.AreaSizePct(liftLines, points);
                double share = TourismBonusRules.OpenShare(r.RunsValue, r.LiftsApplied, r.RunsValueFull, r.LiftsValue);
                // A sign with no efficiency (destroyed, disabled) scores 0, and so gives no bonus.
                double bonus = r.Efficiency > 0.0 ? TourismBonusRules.AreaBonusPct(size, share) : 0.0;
                int stars = size > 0.0 ? ResortStarRules.Holding(m_Stars.StarsOf(sign), v.PresaleResult.Attraction) : 0;
                double starBonus = r.Efficiency > 0.0 ? TourismBonusRules.AreaStarsPct(stars, share) : 0.0;
                sum += bonus;
                sumStars += starBonus;
                m_Areas[sign] = new AreaView
                {
                    Sign = sign, LiftLines = liftLines, TierPoints = points, Stars = stars, SizePct = (float)size, BonusPct = (float)(bonus + starBonus),
                    OpenSharePct = (int)Math.Round(100.0 * share, MidpointRounding.AwayFromZero),
                };
            }
            m_SumPct = sum;
            m_OpenAreas = open;
            m_TargetPct = TourismBonusRules.CityBonusPct(sum, sumStars, cap);

            if (!m_LoggedOnce || capChanged || TourismBonusRules.LogWorthy(m_LoggedPct, m_TargetPct))
            {
                Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "Resort tourism bonus: {0:0.##} % city-wide (areas {1}, sum {2:0.##} %, option cap {3} %{4}, stars {5:0.##} %)",
                    m_TargetPct, m_Areas.Count, sum, cap, cap == 0 ? ", off" : "", sumStars));
                m_LoggedPct = m_TargetPct;
                m_LoggedOnce = true;
            }
        }

        /// <summary>The write (see the header): ApplyJob on the system's Dependency, chained after the last one (same lookup).</summary>
        private void ScheduleApply(Entity city)
        {
            m_ModifierLookup.Update(this);
            m_ApplyJob = new ApplyJob
            {
                CityEntity = city,
                TargetPct = m_TargetPct,
                Modifiers = m_ModifierLookup,
                State = m_ApplyState,
            }.Schedule(Dependency);
            Dependency = m_ApplyJob;
            m_ApplyLive = true;
            m_ScheduledPct = m_TargetPct;
        }
    }
}
