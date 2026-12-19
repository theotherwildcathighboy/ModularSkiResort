// Marks citizens who grow up here: a baby born in the city while a resort of ours exists gets SkiAbility with FlagLocal and no
// progress, and starts at SkiAbilityRules.MixLocal (mostly green) at every age. The Ski School carries it up over its life.
// Why a mark at birth: nothing vanilla saves tells a newborn from a young immigrant. CitizenInitializeSystem sets every new citizen's
// m_BirthDay to today minus its rolled age (Game.Citizens/CitizenInitializeSystem.cs:168-235, 1.7.0f1), immigrants included, so a rule
// "born after the resort opened" (m_BirthDay >= a saved founding day) would count every immigrant younger than the resort as a local: an
// adult immigrant is 36-84 days old (AgingSystem.cs:244-257), so after 3 game years most new adults would. The one moment vanilla itself
// tells them apart is the frame of creation: BirthSystem creates a baby with m_BirthDay = 0 (BirthSystem.cs:90-93), immigrants carry an
// age-group code 1-4 there (HouseholdInitializeSystem.cs:89-119, :169-182), and CitizenInitializeSystem reads exactly that (birthDay == 0,
// its baby trigger, :178) before it overwrites the field. Both run before this frame's Modification5.
// So this system runs in Modification5 right BEFORE CitizenInitializeSystem (anchor in Mod.cs): it sees each new citizen (Created, removed
// at Cleanup) with the creator's m_BirthDay, and marks those with 0 and no tourist / commuter flag.
// Only while ResortPresence.Counted (born after the resort opened; a fail-open guess never writes a saved fact), Game mode only.
// Cost: an empty-query test per frame. The mark is a ModificationBarrier5 command (Mark: why it adds no wait).
// Saved: SkiAbility (row 22, 14 B) on each marked citizen. A 1.0.x or mod-less load drops it (G-U); a citizen that loses it starts at the
// mix of someone who moved here. Existing citizens of an older save are never marked: their children count as moved here.
// Log discipline: one ARMED line per load, one "Newborn [local] first" line per load; the counts are properties (no per-frame log).

using System;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiNewbornSystem : GameSystemBase
    {
        /// <summary>The vanilla systems this one stands on (named here so the game-surface lock tracks their files).</summary>
        private static readonly string Upstream = nameof(Game.Simulation.BirthSystem) + " -> " + nameof(Game.Citizens.CitizenInitializeSystem);

        private EntityQuery m_NewCitizens;
        private ModificationBarrier5 m_Barrier;
        private bool m_Armed, m_Disabled, m_FirstLogged;
        private ErrorLatch m_Error;

        /// <summary>Since the load: newborns marked, newborns seen while no resort was counted, new citizens that were not newborns.</summary>
        public long Marked { get; private set; }
        public long SkippedNoResort { get; private set; }
        public long NotNewborn { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Barrier = World.GetOrCreateSystemManaged<ModificationBarrier5>();
            m_NewCitizens = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<HouseholdMember>(), ComponentType.ReadOnly<Created>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            RequireForUpdate(m_NewCitizens);
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_FirstLogged = false;
            Marked = SkippedNoResort = NotNewborn = 0;
            if (m_Armed)
                SkiLog.Armed("Newborn [local]", $"Newborn [local]: ARMED. A baby born while a resort exists grows up here (SkiAbility Local bit, start mix " +
                             $"{SkiAbilityRules.MixLocal[0]:0.00}/{SkiAbilityRules.MixLocal[1]:0.00}/1 cumulative); read at creation ({Upstream})");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiNewbornSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                Mark();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiNewbornSystem), ": babies are not marked as growing up here until the next load (they start at the " +
                                                       "moved-here mix). Please report this stack", e);
            }
        }

        /// <summary>A newborn's SkiAbility is a ModificationBarrier5 command: the barrier plays back at the end of this Modification5 anyway
        /// in every frame that holds a new citizen (CitizenInitializeSystem adds each new citizen's PrefabRef through it,
        /// CitizenInitializeSystem.cs:159, :330, :372), so the mark adds no wait of its own. The readers of SkiAbility run after it (the
        /// ski day, the school and the coach in the simulation phases); nothing in Modification5 reads it.</summary>
        private void Mark()
        {
            EntityManager em = EntityManager;
            using (NativeArray<Entity> entities = m_NewCitizens.ToEntityArray(Allocator.Temp))
            using (NativeArray<Citizen> citizens = m_NewCitizens.ToComponentDataArray<Citizen>(Allocator.Temp))
            {
                bool resort = ResortPresence.Counted;
                EntityCommandBuffer commands = default;
                bool haveCommands = false;
                for (int i = 0; i < entities.Length; i++)
                {
                    Citizen c = citizens[i];
                    if (!SkiAbilityRules.IsNewborn(c.m_BirthDay, (byte)c.GetAge(), (c.m_State & (CitizenFlags.Tourist | CitizenFlags.Commuter)) != 0))
                    {
                        NotNewborn++;
                        continue;
                    }
                    if (!resort)
                    {
                        SkippedNoResort++;
                        continue;
                    }
                    Entity baby = entities[i];
                    bool has = em.HasComponent<SkiAbility>(baby);
                    SkiAbility v = (has ? em.GetComponentData<SkiAbility>(baby) : SkiAbility.New()).WithLocal(); // SPARE-OK: New() only when the baby has no SkiAbility yet
                    if (has)
                        em.SetComponentData(baby, v);
                    else
                    {
                        if (!haveCommands)
                        {
                            commands = m_Barrier.CreateCommandBuffer();
                            haveCommands = true;
                        }
                        commands.AddComponent(baby, v);   // ModificationBarrier5, this frame
                    }
                    Marked++;
                    if (!m_FirstLogged)
                    {
                        m_FirstLogged = true;
                        Mod.Log.Info($"Newborn [local] first: citizen {baby.Index}:{baby.Version} born here (m_BirthDay 0 at creation), " +
                                     "SkiAbility Local bit saved; it starts mostly green and learns at the ski school");
                    }
                }
            }
        }
    }
}
