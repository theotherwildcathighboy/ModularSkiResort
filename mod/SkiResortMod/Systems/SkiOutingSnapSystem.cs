// r69 (L4, sightseeing tourists ski): the vanilla outing meetings as SkiRiderSystem's outing scan reads them, taken in a Burst job on the
// system's Dependency so the main thread never waits for MeetingSystem's jobs (a main-thread read of CoordinatedMeeting would complete
// them). Every SnapEvery frames (main loop frames) one job reads every CoordinatedMeeting (vanilla MeetingSystem's own query, calendar
// events excluded) into the BACK buffers: citizen -> its meeting's row, and the rows of the attendees of meetings on their way (Waiting /
// Traveling with a target). A later frame harvests the job once it is complete (IsCompleted: no wait) and swaps the buffers, so the
// readers (SkiRiderSystem.Outings.cs) only ever touch the FRONT buffers, which no job writes. A snapshot is at most about two
// SnapEvery periods old.
// Not ready (Ready false) until the first harvest after a load: SkiRiderSystem then takes no outing and reads a meeting through the
// EntityManager (the load's adoption only). The layout guard switches this system off when a game patch resizes a struct it reads
// (GameLayoutGuardSystem): no snapshot, no outing taken; custody itself is not touched.
// Phase: Modification4B, before SkiRiderSystem (Mod.cs). Memory only: nothing saved.

using Colossal.Serialization.Entities;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Purpose = Colossal.Serialization.Entities.Purpose;

namespace SkiResortMod.Systems
{
    /// <summary>One attendee's view of its meeting (the snapshot row).</summary>
    public struct OutingMeetingRow
    {
        public Entity Citizen, Meeting, Target, Household;   // Household: the first attendee's (the party's), Null when unknown
        public int Status, Phase;                           // Status: MeetingStatus as a number (SkiOutingRules.Status*)
        public byte Tourist;                                // 1 = the party is a tourist household (the guest counter's partition)
    }

    public sealed partial class SkiOutingSnapSystem : GameSystemBase
    {
        private const int SnapEvery = 32;   // main loop frames between snapshots (the outing scan runs every 64)

        private EntityQuery m_Meetings;
        private NativeParallelHashMap<Entity, OutingMeetingRow> m_FrontByCitizen, m_BackByCitizen;
        private NativeList<OutingMeetingRow> m_FrontHeading, m_BackHeading;
        private JobHandle m_Handle;
        private bool m_InFlight, m_InGame;
        private int m_Frame;
        private long m_Snaps;

        /// <summary>A snapshot was harvested since the load.</summary>
        internal bool Ready { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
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
            Mod.Log.Info($"{nameof(SkiOutingSnapSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Handle.Complete();
            m_FrontByCitizen.Dispose();
            m_BackByCitizen.Dispose();
            m_FrontHeading.Dispose();
            m_BackHeading.Dispose();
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
            m_Frame = 0;
            m_Snaps = 0;   // r75: the "first meeting snapshot of this load" line prints once per load (before, once per game run)
        }

        protected override void OnUpdate()
        {
            if (!m_InGame)
                return;
            m_Frame++;
            if (m_InFlight)
            {
                if (!m_Handle.IsCompleted)
                    return;   // never wait: the next frame looks again
                m_Handle.Complete();   // done already: no wait
                m_InFlight = false;
                (m_FrontByCitizen, m_BackByCitizen) = (m_BackByCitizen, m_FrontByCitizen);
                (m_FrontHeading, m_BackHeading) = (m_BackHeading, m_FrontHeading);
                Ready = true;
                if (++m_Snaps == 1)
                    Mod.Log.Info($"Riders [outings]: first meeting snapshot of this load ({m_FrontByCitizen.Count()} attendees, {m_FrontHeading.Length} on " +
                                 "their way), read in a job on the system's dependency");
            }
            if (m_Frame % SnapEvery != 0)
                return;
            NativeList<ArchetypeChunk> chunks = m_Meetings.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle chunksHandle);
            m_Handle = new SnapJob
            {
                Chunks = chunks,
                EntityType = GetEntityTypeHandle(),
                MeetingType = GetComponentTypeHandle<CoordinatedMeeting>(isReadOnly: true),
                AttendeeType = GetBufferTypeHandle<CoordinatedMeetingAttendee>(isReadOnly: true),
                HouseholdMembers = GetComponentLookup<HouseholdMember>(isReadOnly: true),
                TouristHouseholds = GetComponentLookup<TouristHousehold>(isReadOnly: true),
                ByCitizen = m_BackByCitizen,
                Heading = m_BackHeading,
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
            public NativeParallelHashMap<Entity, OutingMeetingRow> ByCitizen;
            public NativeList<OutingMeetingRow> Heading;

            public void Execute()
            {
                ByCitizen.Clear();
                Heading.Clear();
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
                        };
                        bool heading = m.m_Target != Entity.Null &&
                                       (row.Status == SkiOutingRules.StatusWaiting || row.Status == SkiOutingRules.StatusTraveling);
                        for (int k = 0; k < party.Length; k++)
                        {
                            row.Citizen = party[k].m_Attendee;
                            ByCitizen.TryAdd(row.Citizen, row);
                            if (heading)
                                Heading.Add(row);
                        }
                    }
                }
            }
        }
    }
}
