// A Ski Bus guest inside the lodge goes home by bus and is never put into his home by the game. For a trip home without a route (kilometers on
// foot, no car, no line) TripNeededSystem moves the citizen into his home at once (1.7.0f1, the empty path of GoingHome). With another purpose
// the same trip brings him out of the door, and there SkiRiderSystem.LookAtGuest takes him into the wait for the bus.
// Phase: GameSimulation, UpdateBefore<SkiBusHomeTripSystem, TripNeededSystem> (Mod.cs). Anchor AND interval (16) are load-bearing: the game asks
// for the route on one of its passes and acts on it on a later one, so every trip is seen in between. Engine notes: EngineNotes/SkiRiderSystem.md

using Game;
using Game.Citizens;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBusHomeTripSystem : GameSystemBase
    {
        /// <summary>The game uses it for a detour on the way, never for a trip, and drops it on arrival. So in the log it means: led out for the bus.</summary>
        internal const Purpose LedOut = Purpose.SendMail;

        private SkiRiderSystem m_Riders;
        private BufferLookup<TripNeeded> m_Trips;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Trips = GetBufferLookup<TripNeeded>(isReadOnly: false);
        }

        /// <summary>TripNeededSystem's interval.</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 16;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBusHomeTripSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Riders.HasBusUp)
                return;
            var guests = new NativeList<Entity>(64, Allocator.TempJob);
            m_Riders.CopyBusUp(guests);
            m_Trips.Update(this);
            Dependency = new LeadOutJob { Guests = guests, Trips = m_Trips }.Schedule(Dependency);
            guests.Dispose(Dependency);
        }

        [BurstCompile]
        private struct LeadOutJob : IJob
        {
            [ReadOnly] public NativeList<Entity> Guests;
            public BufferLookup<TripNeeded> Trips;

            public void Execute()
            {
                for (int i = 0; i < Guests.Length; i++)
                {
                    if (!Trips.TryGetBuffer(Guests[i], out DynamicBuffer<TripNeeded> trips))
                        continue;
                    for (int t = 0; t < trips.Length; t++)
                    {
                        TripNeeded trip = trips[t];
                        if (trip.m_Purpose != Purpose.GoingHome)
                            continue;
                        trip.m_Purpose = LedOut;
                        trips[t] = trip;
                    }
                }
            }
        }
    }
}
