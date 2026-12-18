// Avalanche injuries, the vanilla side (HazardWorldRules "Injure"). The custody core (SkiRiderSystem.
// ReleaseHurt) releases a skier caught by a daytime slide at the patrol building or the base station and hands the creature here. In a LATER
// frame, once the creature exists, sits in no vehicle, is in no custody table of ours and its citizen has no health problem yet
// (HazardWorldRules.Injure), this system makes vanilla's event: an Event entity with AddHealthProblem { m_Event = Null, m_Target = the
// citizen, m_Flags = Injured | RequireTransport } (SicknessCheckSystem's archetype, 1.7.0f1 :278, :169-175). Vanilla's AddHealthProblemSystem
// (Modification4) merges it and StopMoving's the walker (AddHealthProblemSystem.cs:206-222, :252-269), ResidentAISystem makes it wait
// (:1504-1507), HealthProblemSystem files the ambulance request (:582-593; never while in a vehicle, :578-581), the ambulance drives to the
// walker's road edge (PathfindTargetSeeker.cs:255-275) and a hospital cures it. An injured citizen can die (DeathCheckSystem: the vanilla
// death roll, no setting prevents it; research finding 2): the option text says so.
// Phase: GameSimulation, so the event entity exists before Modification4 of the same frame. An Event entity made at Modification4B is gone
// before the next Modification4 (PrepareCleanUpSystem collects every Event after the MainLoop; EndFrameBarrier throws at 4B). Interval 16.
// Memory only: a load drops the list (a released walker without its injury is a skier who went home). The option "Avalanches can injure
// people" off at the injure frame: no injury (logged). Gate INJUREORDER (tools/check-custody.js): AddHealthProblem is made only here.

using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Creatures;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHurtSystem : GameSystemBase
    {
        private struct Hurt
        {
            public Entity Creature, Citizen;
            public uint ReleasedAt;
        }

        internal static SkiHurtSystem Current { get; private set; }

        private SimulationSystem m_Simulation;
        private SkiRiderSystem m_Riders;
        private EntityArchetype m_AddProblem;
        private readonly List<Hurt> m_Pending = new List<Hurt>(4);
        private bool m_Armed;
        private int m_Injured, m_Dropped, m_OptionOff;
        private readonly List<Entity> m_Recent = new List<Entity>(8);   // the last injured citizens (the bridge read)

        /// <summary>The bridge read: the citizens injured last (at most 8, memory only).</summary>
        internal IReadOnlyList<Entity> RecentInjured => m_Recent;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 16;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_AddProblem = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(),
                ComponentType.ReadWrite<Game.Events.AddHealthProblem>());
            Current = this;
            Mod.Log.Info($"{nameof(SkiHurtSystem)} created — avalanche injuries: vanilla's injury a frame after the custody release");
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
            m_Armed = false;
            m_Pending.Clear();   // entity indices are reused across loads
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Pending.Clear();
            m_Recent.Clear();
            m_Injured = m_Dropped = m_OptionOff = 0;
            m_Armed = mode == GameMode.Game;
        }

        /// <summary>SkiRiderSystem.ReleaseHurt: <paramref name="creature"/> (citizen <paramref name="citizen"/>) was released by the custody
        /// core at <paramref name="frame"/>. The injury follows in a later frame (InjureStep).</summary>
        internal void NoteReleased(Entity creature, Entity citizen, uint frame)
        {
            if (!m_Armed || creature == Entity.Null || citizen == Entity.Null)
                return;
            m_Pending.Add(new Hurt { Creature = creature, Citizen = citizen, ReleasedAt = frame });
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiHurtSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Pending.Count == 0)
                return;
            EntityManager em = EntityManager;
            uint now = m_Simulation.frameIndex;
            for (int i = m_Pending.Count - 1; i >= 0; i--)
            {
                Hurt h = m_Pending[i];
                bool exists = em.Exists(h.Creature) && !em.HasComponent<Deleted>(h.Creature) && em.Exists(h.Citizen) && !em.HasComponent<Deleted>(h.Citizen);
                InjureStep step = HazardWorldRules.Injure(exists, exists && em.HasComponent<CurrentVehicle>(h.Creature),
                    exists && m_Riders.InCustodyTable(h.Creature), exists && em.HasComponent<Game.Citizens.HealthProblem>(h.Citizen), h.ReleasedAt, now);
                if (step == InjureStep.Wait)
                    continue;
                m_Pending.RemoveAt(i);
                if (step == InjureStep.Drop)
                {
                    m_Dropped++;
                    Mod.Log.Info($"Hazard [hurt] no injury for citizen {h.Citizen.Index}:{h.Citizen.Version}: gone, already hurt or not free " +
                                 $"within {HazardWorldRules.InjureWithinFrames} frames of the release");
                    continue;
                }
                if (!SkiResortSettings.AvalancheInjuriesOn)
                {
                    m_OptionOff++;
                    Mod.Log.Info($"Hazard [hurt] no injury for citizen {h.Citizen.Index}:{h.Citizen.Version}: \"Avalanches can injure people\" " +
                                 "was turned off (the skier went home)");
                    continue;
                }
                using (var created = new NativeArray<Entity>(1, Allocator.Temp))
                {
                    em.CreateEntity(m_AddProblem, created);   // the NativeArray overload: CreateEntity(archetype) needs ReadOnlySpan here
                    em.SetComponentData(created[0], new Game.Events.AddHealthProblem
                    {
                        m_Event = Entity.Null,
                        m_Target = h.Citizen,
                        m_Flags = (Game.Citizens.HealthProblemFlags)HazardWorldRules.InjuryFlags,
                    });
                }
                m_Injured++;
                if (m_Recent.Count == 8)
                    m_Recent.RemoveAt(0);
                m_Recent.Add(h.Citizen);
                Mod.Log.Info($"Hazard [hurt] citizen {h.Citizen.Index}:{h.Citizen.Version} injured by an avalanche ({now - h.ReleasedAt} frames " +
                             "after the custody release): vanilla Injured + RequireTransport, the ambulance comes to its road edge");
            }
        }

        /// <summary>The bridge read: pending, injured, dropped, option-off counts this load.</summary>
        internal string CountsJson() => $"\"hurtPending\":{m_Pending.Count},\"injured\":{m_Injured},\"injureDropped\":{m_Dropped},\"injureOptionOff\":{m_OptionOff}";
    }
}
