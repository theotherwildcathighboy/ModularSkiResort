// (L4, sightseeing tourists ski): the vanilla outing meetings as SkiRiderSystem's outing scan reads them, taken in a Burst job on the
// system's Dependency so the main thread never waits for MeetingSystem's jobs (a main-thread read of CoordinatedMeeting would complete
// them). Every SnapEvery sim frames one job reads every CoordinatedMeeting (vanilla MeetingSystem's own query, calendar
// events excluded) into the BACK buffers: citizen -> its meeting's row, and the rows of the attendees of meetings on their way (Waiting /
// Traveling with a target). A later frame harvests the job once it is complete (IsCompleted: no wait) and swaps the buffers, so the readers
// (SkiRiderSystem.Outings.cs) only ever touch the FRONT buffers, which no job writes. A snapshot is at most about two SnapEvery periods
// old.
// Not ready (Ready false) until the first harvest after a load: SkiRiderSystem then takes no outing and reads a meeting through the
// EntityManager (the load's adoption only). The layout guard switches this system off when a game patch resizes a struct it reads
// (GameLayoutGuardSystem): no snapshot, no outing taken; custody itself is not touched.
// each heading tourist row also carries its target's AttractivenessProvider value and its straight distance to the target and to our
// nearest written lodge, and each snapshot reads back the value on every lodge SkiResortAttractivenessSystem writes (the probe rows), all
// in the same job: the `Riders [outings] targets HH` line (SkiRiderSystem.Outings.cs, SkiOutingTargets) costs the main thread no sync. each
// heading tourist row also names why it heads there: its meeting phase's travel purpose (the prefab's HaveCoordinatedMeetingData), its
// party's lodging (TouristHousehold.m_Hotel: a hotel, a hotel company gone, none) and whether vanilla preset the target from the party's
// own household Target (AddMeetingSystem.cs:94-99, 1.7.0f1: a party with no hotel), and whether the target is a hotel; each probe row reads
// the lodge's road edge. The fresh-load pull to our merged hotel is decided by these (SkiOutingRules.PresetByVanilla). Phase:
// Modification4B, before SkiRiderSystem (Mod.cs). Memory only: nothing saved.

using Colossal.Serialization.Entities;
using Game;
using System.Collections.Generic;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Purpose = Colossal.Serialization.Entities.Purpose;

namespace SkiResortMod.Systems
{
    /// <summary>One attendee's view of its meeting (the snapshot row).</summary>
    public struct OutingMeetingRow
    {
        public Entity Citizen, Meeting, Target, Household;   // Household: the first attendee's (the party's), Null when unknown
        public int Status, Phase;                           // Status: MeetingStatus as a number (SkiOutingRules.Status*)
        public byte Tourist;                                // 1 = the party is a tourist household (the guest counter's partition)
        // heading tourist rows only (else -1): the target's AttractivenessProvider value, the attendee's straight xz distance (m) to the
        // target and to our nearest written lodge (its creature, the vehicle it rides, else its current building)
        public int TargetValue;
        public float TargetDistM, NearLodgeM;
        // heading tourist rows only: the meeting phase's travel purpose (SkiOutingRules.Purpose*, PurposeUnknown else), the party's lodging
        // (SkiOutingRules.Lodging*), 1 = vanilla preset the target from the party's household Target (SkiOutingRules.PresetByVanilla), 1 =
        // a lodging company rents the target
        public int Purpose;
        public byte Lodging, Preset, TargetHotel;
        // heading tourist rows only: the party's money and people, for the price check at the lodge door (0 people = not known)
        public int PartyMoney, PartySize;
    }

    /// <summary>One lodge SkiResortAttractivenessSystem writes, read back in the snapshot job (Read -1: no provider).</summary>
    public struct OutingProbeRow
    {
        public Entity Lodge;
        public int Written;     // the value our write puts there (a merged building: the share P)
        public byte Merged;
        public int Read;
        public int RoadEdge;    // 1 = Building.m_RoadEdge set, 0 = none, -1 = not a building (out)
    }

    public sealed partial class SkiOutingSnapSystem : GameSystemBase
    {
        private const uint SnapEvery = 32;   // sim frames between snapshots (the outing scan runs every 64 main loop frames)

        private EntityQuery m_Meetings;
        private NativeParallelHashMap<Entity, OutingMeetingRow> m_FrontByCitizen, m_BackByCitizen;
        private NativeList<OutingMeetingRow> m_FrontHeading, m_BackHeading;
        private NativeList<OutingProbeRow> m_FrontProbe, m_BackProbe;
        private SkiResortAttractivenessSystem m_Attract;
        private readonly List<Entity> m_ProbeLodges = new List<Entity>(8);
        private readonly List<int> m_ProbeValues = new List<int>(8);
        private readonly List<bool> m_ProbeMerged = new List<bool>(8);
        private JobHandle m_Handle;
        private bool m_InFlight, m_InGame;
        private long m_Snaps;

        /// <summary>A snapshot was harvested since the load.</summary>
        internal bool Ready { get; private set; }

        /// <summary>++ at every harvest (the probe rows are new).</summary>
        internal long Serial => m_Snaps;

        private Game.Simulation.SimulationSystem m_SnapSim;
        private uint m_SnapSimFrame;   // the sim frame of the last snapshot (PerfScaleRules.SimDue)

        protected override void OnCreate()
        {
            base.OnCreate();
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<HouseholdMember>(isReadOnly: true);
            GetComponentLookup<TouristHousehold>(isReadOnly: true);
            GetComponentLookup<AttractivenessProvider>(isReadOnly: true);
            GetComponentLookup<PrefabRef>(isReadOnly: true);
            GetBufferLookup<HaveCoordinatedMeetingData>(isReadOnly: true);
            GetComponentLookup<PropertyRenter>(isReadOnly: true);
            GetComponentLookup<Game.Common.Target>(isReadOnly: true);
            GetBufferLookup<Renter>(isReadOnly: true);
            GetComponentLookup<LodgingProvider>(isReadOnly: true);
            GetComponentLookup<Building>(isReadOnly: true);
            GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            GetComponentLookup<CurrentTransport>(isReadOnly: true);
            GetComponentLookup<CurrentBuilding>(isReadOnly: true);
            GetComponentLookup<Game.Creatures.CurrentVehicle>(isReadOnly: true);
            GetBufferLookup<HouseholdCitizen>(isReadOnly: true);
            GetBufferLookup<Game.Economy.Resources>(isReadOnly: true);
            m_SnapSim = World.GetOrCreateSystemManaged<Game.Simulation.SimulationSystem>();
            m_Meetings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<CoordinatedMeeting>(), ComponentType.ReadOnly<CoordinatedMeetingAttendee>() },
                // vanilla MeetingSystem's own query (MeetingSystem.cs:319, 1.7.0f1): calendar events run elsewhere
                None = new[] { ComponentType.ReadOnly<Game.Events.CalendarEvent>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_FrontByCitizen = new NativeParallelHashMap<Entity, OutingMeetingRow>(64, Allocator.Persistent);
            m_BackByCitizen = new NativeParallelHashMap<Entity, OutingMeetingRow>(64, Allocator.Persistent);
            m_FrontHeading = new NativeList<OutingMeetingRow>(16, Allocator.Persistent);
            m_BackHeading = new NativeList<OutingMeetingRow>(16, Allocator.Persistent);
            m_FrontProbe = new NativeList<OutingProbeRow>(8, Allocator.Persistent);
            m_BackProbe = new NativeList<OutingProbeRow>(8, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiOutingSnapSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Handle.Complete();
            m_FrontByCitizen.Dispose();
            m_BackByCitizen.Dispose();
            m_FrontHeading.Dispose();
            m_BackHeading.Dispose();
            m_FrontProbe.Dispose();
            m_BackProbe.Dispose();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Forget();
            m_InGame = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Forget();
            m_InGame = mode == GameMode.Game;
            m_SnapSimFrame = unchecked(m_SnapSim.frameIndex - SnapEvery);   // the load's first snapshot runs on the first frame
        }

        private void Forget()
        {
            m_Handle.Complete();   // a load: nothing runs, and the containers are cleared next
            m_InFlight = false;
            Ready = false;
            m_FrontByCitizen.Clear();
            m_BackByCitizen.Clear();
            m_FrontHeading.Clear();
            m_BackHeading.Clear();
            m_FrontProbe.Clear();
            m_BackProbe.Clear();
            m_Snaps = 0;   // the "first meeting snapshot of this load" line prints once per load (before, once per game run)
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiOutingSnapSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_InGame)
                return;
            if (m_InFlight)
            {
                if (!m_Handle.IsCompleted)
                    return;   // never wait: the next frame looks again
                m_Handle.Complete();   // done already: no wait
                m_InFlight = false;
                (m_FrontByCitizen, m_BackByCitizen) = (m_BackByCitizen, m_FrontByCitizen);
                (m_FrontHeading, m_BackHeading) = (m_BackHeading, m_FrontHeading);
                (m_FrontProbe, m_BackProbe) = (m_BackProbe, m_FrontProbe);
                Ready = true;
                if (++m_Snaps == 1)
                    Mod.Log.Info($"Riders [outings]: first meeting snapshot of this load ({m_FrontByCitizen.Count()} attendees, {m_FrontHeading.Length} on " +
                                 "their way), read in a job on the system's dependency");
            }
            // The cadence is on the sim frame, so it cannot phase-lock with a high frame rate. Paused, the city's meetings do not change:
            // no snapshot job over every meeting chunk.
            if (!PerfScaleRules.SimDue(m_SnapSim.frameIndex, ref m_SnapSimFrame, SnapEvery))
                return;
            FillProbe();
            NativeList<ArchetypeChunk> chunks = m_Meetings.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle chunksHandle);
            m_Handle = new SnapJob
            {
                Chunks = chunks,
                EntityType = GetEntityTypeHandle(),
                MeetingType = GetComponentTypeHandle<CoordinatedMeeting>(isReadOnly: true),
                AttendeeType = GetBufferTypeHandle<CoordinatedMeetingAttendee>(isReadOnly: true),
                HouseholdMembers = GetComponentLookup<HouseholdMember>(isReadOnly: true),
                TouristHouseholds = GetComponentLookup<TouristHousehold>(isReadOnly: true),
                Providers = GetComponentLookup<AttractivenessProvider>(isReadOnly: true),
                Prefabs = GetComponentLookup<PrefabRef>(isReadOnly: true),
                MeetingDatas = GetBufferLookup<HaveCoordinatedMeetingData>(isReadOnly: true),
                PropertyRenters = GetComponentLookup<PropertyRenter>(isReadOnly: true),
                HouseholdTargets = GetComponentLookup<Game.Common.Target>(isReadOnly: true),
                Renters = GetBufferLookup<Renter>(isReadOnly: true),
                LodgingProviders = GetComponentLookup<LodgingProvider>(isReadOnly: true),
                Buildings = GetComponentLookup<Building>(isReadOnly: true),
                Transforms = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true),
                CurrentTransports = GetComponentLookup<CurrentTransport>(isReadOnly: true),
                CurrentBuildings = GetComponentLookup<CurrentBuilding>(isReadOnly: true),
                CurrentVehicles = GetComponentLookup<Game.Creatures.CurrentVehicle>(isReadOnly: true),
                HouseholdCitizens = GetBufferLookup<HouseholdCitizen>(isReadOnly: true),
                HouseholdMoney = GetBufferLookup<Game.Economy.Resources>(isReadOnly: true),
                ByCitizen = m_BackByCitizen,
                Heading = m_BackHeading,
                Probe = m_BackProbe,
            }.Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));
            chunks.Dispose(m_Handle);
            Dependency = m_Handle;
            m_InFlight = true;
        }

        /// <summary>The citizen's meeting row in the front snapshot (false when it attends no meeting there, or before the first one).</summary>
        internal bool TryRow(Entity citizen, out OutingMeetingRow row)
        {
            row = default;
            return Ready && citizen != Entity.Null && m_FrontByCitizen.TryGetValue(citizen, out row);
        }

        /// <summary>The front snapshot's attendees of meetings on their way (Waiting / Traveling with a target). Read only, main thread;
        /// valid until this system's next harvest (the next frame at the earliest).</summary>
        internal NativeList<OutingMeetingRow> Heading => m_FrontHeading;

        /// <summary>The front snapshot's read back of every lodge SkiResortAttractivenessSystem writes. Read only, main thread; valid until
        /// this system's next harvest.</summary>
        internal NativeList<OutingProbeRow> Probe => m_FrontProbe;

        /// <summary>The back probe rows from the lodges SkiResortAttractivenessSystem writes now (no job holds the back lists here: a
        /// snapshot is scheduled only when none is in flight). A copy of a handful of entries every SnapEvery sim frames.</summary>
        private void FillProbe()
        {
            m_BackProbe.Clear();
            if (m_Attract == null)
                m_Attract = World.GetExistingSystemManaged<SkiResortAttractivenessSystem>();
            if (m_Attract == null)
                return;
            m_Attract.CopyWrites(m_ProbeLodges, m_ProbeValues, m_ProbeMerged);
            for (int i = 0; i < m_ProbeLodges.Count; i++)
                m_BackProbe.Add(new OutingProbeRow { Lodge = m_ProbeLodges[i], Written = m_ProbeValues[i], Merged = (byte)(m_ProbeMerged[i] ? 1 : 0), Read = -1, RoadEdge = -1 });
        }

        /// <summary>Every meeting into ByCitizen; the attendees of meetings on their way also into Heading. Clears both first. Writes only
        /// its own containers (the plain map grows as needed in a single-threaded job).</summary>
        [BurstCompile]
        private struct SnapJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> Chunks;
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<CoordinatedMeeting> MeetingType;
            [ReadOnly] public BufferTypeHandle<CoordinatedMeetingAttendee> AttendeeType;
            [ReadOnly] public ComponentLookup<HouseholdMember> HouseholdMembers;
            [ReadOnly] public ComponentLookup<TouristHousehold> TouristHouseholds;
            [ReadOnly] public ComponentLookup<AttractivenessProvider> Providers;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;                               // the meeting's prefab
            [ReadOnly] public BufferLookup<HaveCoordinatedMeetingData> MeetingDatas;            // its phases' travel purposes
            [ReadOnly] public ComponentLookup<PropertyRenter> PropertyRenters;                  // m_Hotel's property (a hotel still there)
            [ReadOnly] public ComponentLookup<Game.Common.Target> HouseholdTargets;             // the household's own Target (the preset)
            [ReadOnly] public BufferLookup<Renter> Renters;                                     // the target's renters ...
            [ReadOnly] public ComponentLookup<LodgingProvider> LodgingProviders;                // ... one a lodging company: a hotel
            [ReadOnly] public ComponentLookup<Building> Buildings;                              // a probe lodge's road edge
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<CurrentTransport> CurrentTransports;
            [ReadOnly] public ComponentLookup<CurrentBuilding> CurrentBuildings;
            [ReadOnly] public ComponentLookup<Game.Creatures.CurrentVehicle> CurrentVehicles;
            [ReadOnly] public BufferLookup<HouseholdCitizen> HouseholdCitizens;                 // the party's people ...
            [ReadOnly] public BufferLookup<Game.Economy.Resources> HouseholdMoney;              // ... and its money
            public NativeParallelHashMap<Entity, OutingMeetingRow> ByCitizen;
            public NativeList<OutingMeetingRow> Heading;
            public NativeList<OutingProbeRow> Probe;   // Lodge / Written / Merged in, Read out

            /// <summary>Where the citizen is: its creature (or the vehicle the creature rides), else its current building.</summary>
            private bool PlaceOf(Entity citizen, out float3 at)
            {
                at = default;
                if (CurrentTransports.TryGetComponent(citizen, out CurrentTransport ct) && ct.m_CurrentTransport != Entity.Null)
                {
                    if (CurrentVehicles.TryGetComponent(ct.m_CurrentTransport, out Game.Creatures.CurrentVehicle cv) &&
                        Transforms.TryGetComponent(cv.m_Vehicle, out Game.Objects.Transform vt))
                    {
                        at = vt.m_Position;
                        return true;
                    }
                    if (Transforms.TryGetComponent(ct.m_CurrentTransport, out Game.Objects.Transform t))
                    {
                        at = t.m_Position;
                        return true;
                    }
                }
                if (CurrentBuildings.TryGetComponent(citizen, out CurrentBuilding cb) && Transforms.TryGetComponent(cb.m_CurrentBuilding, out Game.Objects.Transform bt))
                {
                    at = bt.m_Position;
                    return true;
                }
                return false;
            }

            /// <summary>Why a heading tourist party heads to its target (once per meeting): the phase's purpose, the party's lodging, the
            /// vanilla preset, the target a hotel.</summary>
            private void Why(Entity meeting, CoordinatedMeeting m, Entity household, ref OutingMeetingRow row)
            {
                if (Prefabs.TryGetComponent(meeting, out PrefabRef mp) && MeetingDatas.TryGetBuffer(mp.m_Prefab, out DynamicBuffer<HaveCoordinatedMeetingData> phases) &&
                    m.m_Phase >= 0 && m.m_Phase < phases.Length)
                    row.Purpose = (int)phases[m.m_Phase].m_TravelPurpose.m_Purpose;
                bool tourist = TouristHouseholds.TryGetComponent(household, out TouristHousehold th);
                bool hotelSet = tourist && th.m_Hotel != Entity.Null;
                row.Lodging = SkiOutingRules.LodgingOf(tourist, hotelSet, hotelSet && PropertyRenters.HasComponent(th.m_Hotel));
                bool hasTarget = HouseholdTargets.TryGetComponent(household, out Game.Common.Target ht) && ht.m_Target != Entity.Null;
                row.Preset = (byte)(SkiOutingRules.PresetByVanilla(row.Lodging, hasTarget, hasTarget && ht.m_Target == m.m_Target) ? 1 : 0);
                if (Renters.TryGetBuffer(m.m_Target, out DynamicBuffer<Renter> renters))
                {
                    for (int r = 0; r < renters.Length; r++)
                    {
                        if (LodgingProviders.HasComponent(renters[r].m_Renter))
                        {
                            row.TargetHotel = 1;
                            break;
                        }
                    }
                }
            }

            public void Execute()
            {
                ByCitizen.Clear();
                Heading.Clear();
                // read back our written lodges, and their places for the nearest-lodge distance
                var lodgeXz = new NativeList<float2>(Probe.Length, Allocator.Temp);
                for (int p = 0; p < Probe.Length; p++)
                {
                    OutingProbeRow probe = Probe[p];
                    probe.Read = Providers.TryGetComponent(probe.Lodge, out AttractivenessProvider ap) ? ap.m_Attractiveness : -1;
                    probe.RoadEdge = Buildings.TryGetComponent(probe.Lodge, out Building lb) ? (lb.m_RoadEdge != Entity.Null ? 1 : 0) : -1;
                    Probe[p] = probe;
                    if (Transforms.TryGetComponent(probe.Lodge, out Game.Objects.Transform lt))
                        lodgeXz.Add(lt.m_Position.xz);
                }
                for (int c = 0; c < Chunks.Length; c++)
                {
                    ArchetypeChunk chunk = Chunks[c];
                    NativeArray<Entity> entities = chunk.GetNativeArray(EntityType);
                    NativeArray<CoordinatedMeeting> meetings = chunk.GetNativeArray(ref MeetingType);
                    BufferAccessor<CoordinatedMeetingAttendee> parties = chunk.GetBufferAccessor(ref AttendeeType);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        CoordinatedMeeting m = meetings[i];
                        DynamicBuffer<CoordinatedMeetingAttendee> party = parties[i];
                        if (party.Length == 0)
                            continue;
                        Entity household = HouseholdMembers.TryGetComponent(party[0].m_Attendee, out HouseholdMember hm) ? hm.m_Household : Entity.Null;
                        var row = new OutingMeetingRow
                        {
                            Meeting = entities[i],
                            Target = m.m_Target,
                            Household = household,
                            Status = (int)m.m_Status,
                            Phase = m.m_Phase,
                            Tourist = (byte)(household != Entity.Null && TouristHouseholds.HasComponent(household) ? 1 : 0),
                            TargetValue = -1,
                            TargetDistM = -1f,
                            NearLodgeM = -1f,
                            Purpose = SkiOutingRules.PurposeUnknown,
                        };
                        bool heading = m.m_Target != Entity.Null &&
                                       (row.Status == SkiOutingRules.StatusWaiting || row.Status == SkiOutingRules.StatusTraveling);
                        // a heading tourist party: its target's value and place (once per meeting)
                        bool probe = heading && row.Tourist != 0;
                        bool targetPlaced = false;
                        float2 targetXz = default;
                        if (probe)
                        {
                            row.TargetValue = Providers.TryGetComponent(m.m_Target, out AttractivenessProvider tp) ? tp.m_Attractiveness : -1;
                            if (Transforms.TryGetComponent(m.m_Target, out Game.Objects.Transform tt))
                            {
                                targetXz = tt.m_Position.xz;
                                targetPlaced = true;
                            }
                            Why(entities[i], m, household, ref row);
                            if (HouseholdCitizens.TryGetBuffer(household, out DynamicBuffer<HouseholdCitizen> people) &&
                                HouseholdMoney.TryGetBuffer(household, out DynamicBuffer<Game.Economy.Resources> purse))
                            {
                                row.PartyMoney = Game.Economy.EconomyUtils.GetResources(Game.Economy.Resource.Money, purse);
                                row.PartySize = people.Length;
                            }
                        }
                        for (int k = 0; k < party.Length; k++)
                        {
                            row.Citizen = party[k].m_Attendee;
                            row.TargetDistM = -1f;
                            row.NearLodgeM = -1f;
                            if (probe && PlaceOf(row.Citizen, out float3 at))
                            {
                                if (targetPlaced)
                                    row.TargetDistM = math.distance(at.xz, targetXz);
                                for (int l = 0; l < lodgeXz.Length; l++)
                                {
                                    float d = math.distance(at.xz, lodgeXz[l]);
                                    if (row.NearLodgeM < 0f || d < row.NearLodgeM)
                                        row.NearLodgeM = d;
                                }
                            }
                            ByCitizen.TryAdd(row.Citizen, row);
                            if (heading)
                                Heading.Add(row);
                        }
                    }
                }
                lodgeXz.Dispose();
            }
        }
    }
}
