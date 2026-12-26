// The opening guide of a city without a skier so far (hub binding `guide`): it stays until the first skier boards a lift.
// Saved as one bit of SkiSetting.NoticesClosed on the city entity. A save without the bit is over when its months hold skiers.
// The first ride comes from SkiRiderSystem.BoardFrom. The bit is written in this system's own pass, never inside the boarding.
// Engine notes: EngineNotes/OverviewPage.tsx.md (The opening guide)

using System;
using Colossal.Entities;   // EntityManager.TryGetComponent
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class OpeningGuideSystem : GameSystemBase
    {
        private const string Tag = "Opening guide";
        private const int PassFrames = 1024;

        internal static OpeningGuideSystem Current { get; private set; }

        private SimulationSystem m_Simulation;
        private CitySystem m_City;
        private EntityQuery m_Signs;
        private OpeningGuide m_Guide;
        private bool m_Armed, m_Saved;   // m_Saved: the city entity has the bit
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        /// <summary>The hub shows the steps to the first ski day.</summary>
        internal bool Steps => m_Armed && m_Guide.Now == OpeningGuide.Phase.Steps;
        /// <summary>The base station of the first ride while it is news, else Null.</summary>
        internal Entity RodeLift => m_Armed && m_Guide.Now == OpeningGuide.Phase.Rode ? m_Lift : Entity.Null;
        private Entity m_Lift;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => PassFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Signs = GetEntityQuery(new EntityQueryDesc
            {
                Any = new[] { ComponentType.ReadOnly<SkiResortHistoryMonth>(), ComponentType.ReadOnly<SkiResortMonthInProgress>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            Current = this;
            Mod.Log.Info($"{nameof(OpeningGuideSystem)} created");
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Lift = Entity.Null;
            if (!mode.IsGame())
                return;
            try
            {
                m_Saved = EntityManager.TryGetSetting(m_City.City, SkiSetting.NoticesClosed, out int closed) && (closed & SkiSetting.NoticeOpeningGuide) != 0;
                bool had = !m_Saved && HadSkiers();
                m_Guide.Load(m_Saved, had);
                m_Armed = true;
                SkiLog.Armed(Tag, $"{Tag}: ARMED, " + (m_Guide.Now == OpeningGuide.Phase.Steps ? "no skier so far: the hub shows the steps to the first ski day"
                                                       : m_Saved ? "over in this city" : "this city had skiers: no guide"));
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>SkiRiderSystem.BoardFrom: a day skier boarded from the line. No structural change here.</summary>
        internal void NoteSkier(Entity baseStation)
        {
            if (!m_Armed || !m_Guide.Ride(m_Simulation.frameIndex))
                return;
            m_Lift = baseStation;
            Mod.Log.Info($"{Tag}: the first skier rides lift {SkiLog.Ent(baseStation)}, the guide is over");
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(OpeningGuideSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || (m_Saved && m_Guide.Now == OpeningGuide.Phase.Off))
                return;
            try
            {
                m_Guide.Tick(m_Simulation.frameIndex, m_Guide.Now == OpeningGuide.Phase.Steps && HadSkiers());
                if (!m_Saved && m_Guide.Now != OpeningGuide.Phase.Steps)
                    Save();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Save()
        {
            Entity city = m_City.City;
            if (city == Entity.Null)
                return;
            EntityManager.TryGetSetting(city, SkiSetting.NoticesClosed, out int closed);
            EntityManager.SetSetting(city, SkiSetting.NoticesClosed, closed | SkiSetting.NoticeOpeningGuide);   // perf-sync-ok: once per city
            m_Saved = true;
            if (m_Guide.Now == OpeningGuide.Phase.Rode && m_Lift != Entity.Null)
                SkiNewsSystem.Current?.NoteFirstRide(m_Lift);
        }

        /// <summary>A month on a Welcome Sign, stored or in progress, had skiers.</summary>
        private bool HadSkiers()
        {
            if (m_Signs.IsEmptyIgnoreFilter)
                return false;
            using NativeArray<Entity> signs = m_Signs.ToEntityArray(Allocator.Temp);   // perf-sync-ok: a few signs every 1,024 frames, only until the first skier
            foreach (Entity sign in signs)
            {
                if (EntityManager.TryGetComponent(sign, out SkiResortMonthInProgress now) && OpeningGuide.MonthHadSkiers(-1, now.m_Month.TicketsPaid, now.m_Month.PassHolderGuests))
                    return true;
                if (!EntityManager.HasBuffer<SkiResortHistoryMonth>(sign))
                    continue;
                DynamicBuffer<SkiResortHistoryMonth> months = EntityManager.GetBuffer<SkiResortHistoryMonth>(sign, true);
                for (int i = 0; i < months.Length; i++)
                    if (OpeningGuide.MonthHadSkiers(months[i].m_SkiDays, months[i].m_TicketsPaid, 0))
                        return true;
            }
            return false;
        }

        private void Fail(Exception e)
        {
            m_Armed = false;
            m_Error.Fail(nameof(OpeningGuideSystem), " (the hub shows no opening guide until the next game load). Please report this stack", e);
        }
    }
}
