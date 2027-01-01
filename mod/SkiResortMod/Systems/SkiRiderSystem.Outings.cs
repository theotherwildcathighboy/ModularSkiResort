// (travel-scope R-b, lever L4): sightseeing tourists ski. The pure rules are SkiOutingRules.cs; this partial applies them on top of the
// lift day (SkiRiderSystem.Day.cs).
//   scan       every intercept pass (InterceptEvery, 05:00-22:00), after the claimed ski days: each vanilla CoordinatedMeeting on its way
//              (Waiting / Traveling) to one of our lodges (a lodge prefab, not a depot) with a tourist household; each attendee whose
//              creature walks toward that lodge within InterceptRadiusM is "seen" (the day measure). With the option on it is taken at the
//              door like a day skier (SkiRiderSystem.Door.cs; TakeSolo, or InterceptGroup for a walking family) with Rider.Outing and a stay (SkiOutingRules.Deadline). With it
//              off nobody is taken (exactly the ski day without outings) and the line still shows how many came by. A party the ticket price
//              turns away rides no lift; it visits the lodge as vanilla and the gate turns it away again there (the same roll).
//   release    an outing skier leaves custody like a day skier (at its lodge past its deadline, or by the closing); its release never ends
//              a Leisure (SkiOutingRules.EndsLeisure). Its creature keeps its Target (the lodge) and walks in; the meeting then attends and
//              ends the vanilla way (MeetingSystem). The watch follows each released outing until its meeting moved on or ended, and counts
//              the overdue ones. An arrival by vanilla's rule while the creature stands outside (a hangaround spot) ends the watch
//              (OutingPlace.AtLodge), and the overdue allowance adds the walk from the release spot (SkiOutingRules.OverdueFrames).
//   load       nothing is saved: Adopt / NoteAdoptedSkier read an outing rider back from its meeting or its arrival (AdoptsAsOuting).
//   log        `Riders [outings] DAY ...` once per game day at the day roll (SkiOutingDay.Line), with zeros and the option's state.
//   targets    `Riders [outings] targets HH ...` once per hour band at the band's end (SkiOutingTargets.Line): our written lodges' values
//              read back (the snapshot's probe rows, folded at every intercept tick) and the band's top targets of the outing tourists
//              heading out (value, tourists, mean straight distance), all from the snapshot job's rows: no main-thread component read but
//              the PrefabRef of the 8 named targets once per band. each target's tourists split by why they head there (vanilla's preset
//              from the party's own target, the party's lodging, the meeting's purpose), our merged building named "(our merged)", each
//              lodge's road edge; the day line's attraction-choice share counts only the outings that chose their target.
// Main thread only. The meetings come from SkiOutingSnapSystem's snapshot (a Burst job on its Dependency): nothing here reads
// CoordinatedMeeting, its attendees or AttendingMeeting through the EntityManager (that would complete MeetingSystem's jobs), except the
// load's adoption before the first snapshot (MeetingOfNow) and the snapshot system switched off by the layout guard.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private const int OutingOverdueLogs = 5;   // overdue outings logged per game day (each one is a finding)

        private SkiOutingSnapSystem m_OutingSnap;
        private bool m_OutingPassOn;                // SightseeingSkiOn, read once per intercept pass
        private readonly HashSet<Entity> m_GroupOuting = new HashSet<Entity>();             // ClassifyGroup: members taken as outing tourists
        private readonly Dictionary<Entity, bool> m_OutingLodgeMemo = new Dictionary<Entity, bool>();   // per scan: target -> our lodge
        private readonly Dictionary<Entity, bool> m_OutingPriceMemo = new Dictionary<Entity, bool>();   // per scan: household -> turned away
        private SkiLiftTicketSystem m_Tickets;
        private readonly HashSet<Entity> m_OutingSeen = new HashSet<Entity>();               // today's citizens seen at a lodge door
        private readonly Dictionary<Entity, DoorMiss> m_OutingHeading = new Dictionary<Entity, DoorMiss>();   // today's tourists heading to
                                                                                                             // our lodges, their last door miss
        private readonly HashSet<Entity> m_OutingTaken = new HashSet<Entity>();              // today's citizens taken in
        private readonly HashSet<Entity> m_OutingAnyHeading = new HashSet<Entity>();         // today's tourists on an outing on their way anywhere
        private readonly HashSet<Entity> m_OutingAttractionHeading = new HashSet<Entity>();  // ... to a building with an attraction value
        private readonly Dictionary<Entity, bool> m_OutingAttractionMemo = new Dictionary<Entity, bool>();   // per pass: target -> attraction
        private readonly HashSet<Entity> m_OutingPresetHeading = new HashSet<Entity>();      // today's tourists sent to their party's own target
        private readonly HashSet<Entity> m_OutingChosenHeading = new HashSet<Entity>();      // ... to an attraction building they chose
        private readonly HashSet<Entity> m_OutingAdoptedToday = new HashSet<Entity>();      // today's outing riders adopted from a save
        private readonly HashSet<Entity> m_OutingAgain = new HashSet<Entity>();             // today's taken citizens back at a door, refused
        private readonly Dictionary<Entity, OutingSkip> m_OutingSkip = new Dictionary<Entity, OutingSkip>();   // today's never taken: last reason
        private readonly Dictionary<Entity, OutingWatch> m_OutingWatch = new Dictionary<Entity, OutingWatch>(); // citizen -> its release
        private readonly List<Entity> m_OutingScratch = new List<Entity>();
        private readonly HashSet<Entity> m_OutingInCustody = new HashSet<Entity>();          // watch pass: outing citizens still in custody
        private SkiOutingDay m_OutingDay = new SkiOutingDay();
        private SkiOutingTargets m_OutingTargets = new SkiOutingTargets();                   // this band's targets (the targets line)
        private readonly HashSet<Entity> m_OutingBandHeading = new HashSet<Entity>();        // this band's tourists counted there
        private long m_OutingProbeSerial = -1;                                               // the last snapshot whose probe rows were folded
        private System.Func<long, string> m_OutingTargetName;
        private int m_OutingIntercepted, m_OutingReleased;   // this load (the Riders [day] split)
        private int m_OutingOverdueLogged;

        private struct OutingWatch
        {
            public Entity Meeting, Lodge;
            public int Phase;
            public uint ReleasedAt;
            public float DistM;   // the release spot's straight distance (xz, m) to the lodge (-1 unknown): the overdue walk allowance
            public float3 From;   // the release spot (the WARN's distance now)
        }

        private void ForgetOutings()
        {
            m_GroupOuting.Clear();
            m_OutingLodgeMemo.Clear();
            m_OutingPriceMemo.Clear();
            m_OutingSeen.Clear();
            m_OutingHeading.Clear();
            m_OutingAnyHeading.Clear();
            m_OutingAttractionHeading.Clear();
            m_OutingAttractionMemo.Clear();
            m_OutingPresetHeading.Clear();
            m_OutingChosenHeading.Clear();
            m_OutingTaken.Clear();
            m_OutingAdoptedToday.Clear();
            m_OutingAgain.Clear();
            m_OutingSkip.Clear();
            m_OutingWatch.Clear();
            m_OutingInCustody.Clear();
            m_OutingDay = new SkiOutingDay();
            m_OutingTargets = new SkiOutingTargets();   // a load starts no band (a band started mid-band is partial)
            m_OutingBandHeading.Clear();
            m_OutingProbeSerial = -1;
            m_OutingIntercepted = m_OutingReleased = m_OutingOverdueLogged = 0;
        }

        // ================================================================ the scan

        private SkiOutingSnapSystem OutingSnap => m_OutingSnap ?? (m_OutingSnap = World.GetOrCreateSystemManaged<SkiOutingSnapSystem>());

        /// <summary>The scan's gate: a snapshot is there and some meeting in it is on its way (no outing is taken without a snapshot).</summary>
        private bool OutingScanDue() => OutingSnap.Ready && OutingSnap.Heading.Length > 0;

        /// <summary>Whether <paramref name="target"/> is one of our lodges (a live building of a lodge prefab, never a bus depot). Memoized
        /// per scan.</summary>
        private bool IsOutingLodge(Entity target)
        {
            if (target == Entity.Null)
                return false;
            if (m_OutingLodgeMemo.TryGetValue(target, out bool yes))
                return yes;
            EntityManager em = EntityManager;
            yes = Live(target) && em.HasComponent<Transform>(target) && em.TryGetComponent(target, out PrefabRef pr) &&
                  m_Catalog != null && m_Catalog.LodgePrefabSet.Contains(pr.m_Prefab) && !m_Catalog.DepotPrefabSet.Contains(pr.m_Prefab);
            m_OutingLodgeMemo[target] = yes;
            return yes;
        }

        /// <summary>Whether a meeting's target is a building vanilla's attraction choice ranks (it has an AttractivenessProvider:
        /// CitizenPathfindSetup.SetupAttractionJob, 1.7.0f1 CitizenPathfindSetup.cs:912). A structural test (no job sync). Memoized per
        /// pass.</summary>
        private bool IsAttractionTarget(Entity target)
        {
            if (target == Entity.Null)
                return false;
            if (m_OutingAttractionMemo.TryGetValue(target, out bool yes))
                return yes;
            yes = EntityManager.Exists(target) && EntityManager.HasComponent<Game.Buildings.AttractivenessProvider>(target);
            m_OutingAttractionMemo[target] = yes;
            return yes;
        }

        /// <summary>The intercept pass's outing part: every attendee of a meeting on its way to one of our lodges (the snapshot's Heading
        /// rows), walking at its door. the rows are the pass's snapshot (SkiRiderSystem.Day.cs BeginInterceptPass), worked from the pass's
        /// cursor under the frame's budget (SkiLiftDayRules.InterceptGoesOn, <paramref name="t0"/> the frame's start of the pass,
        /// <paramref name="moved"/> a step already ran in this frame). False when the budget stopped it (the rest goes on in the next
        /// frame from the same row); true at the end of the rows.</summary>
        private bool OutingScan(uint now, ref int taken, long t0, ref bool moved)
        {
            EntityManager em = EntityManager;
            int band = SkiOutingRules.HourBand(SkiDayRules.HourOf(m_Time.normalizedTime));
            for (; m_PassNextRow < m_PassRows.Count; m_PassNextRow++)
            {
                if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiFrameCost.Ms(t0), 0.0))
                    return false;
                OutingMeetingRow row = m_PassRows[m_PassNextRow];
                SkiWaitProbe.InterceptCandidates++;
                bool first = !moved;   // the frame's first step runs whatever it costs
                moved = true;
                // every tourist on an outing on its way, by target (the day line's 'any target' and 'attraction value' counts)
                if (row.Tourist != 0 && band >= 0 && SkiOutingRules.HeadsTo(row.Status, row.Target != Entity.Null))
                {
                    if (m_OutingAnyHeading.Add(row.Citizen))
                        m_OutingDay.HeadingAny[band]++;
                    bool attraction = IsAttractionTarget(row.Target);
                    if (attraction && m_OutingAttractionHeading.Add(row.Citizen))
                        m_OutingDay.HeadingAttraction[band]++;
                    // the metric fix: a target vanilla preset from the party's own household Target is no attraction choice
                    bool preset = row.Preset != 0;
                    if (preset && m_OutingPresetHeading.Add(row.Citizen))
                        m_OutingDay.HeadingPreset[band]++;
                    if (SkiOutingRules.ChoseAttraction(attraction, preset) && m_OutingChosenHeading.Add(row.Citizen))
                    {
                        m_OutingDay.HeadingChosen[band]++;
                        if (IsOutingLodge(row.Target))
                            m_OutingDay.HeadingOursChosen[band]++;
                    }
                    // the band's targets (distinct tourists per band; a pass that runs over the band's end counts in the next band only)
                    if (band == m_OutingTargets.Band && m_OutingBandHeading.Add(row.Citizen))
                        m_OutingTargets.NoteTourist(SkiOutingTargets.KeyOf(row.Target.Index, row.Target.Version), row.TargetValue, row.TargetDistM,
                                                    row.NearLodgeM, IsOutingLodge(row.Target), row.Purpose, row.Lodging, preset, row.TargetHotel != 0);
                }
                if (row.Tourist == 0 || !SkiOutingRules.HeadsTo(row.Status, IsOutingLodge(row.Target)))
                    continue;   // the tourist / resident partition of SkiGuestCounterSystem's outing count
                Entity lodge = row.Target, citizen = row.Citizen;
                if (!Live(lodge) || !em.HasComponent<Transform>(lodge))
                    continue;   // a carried pass may meet a lodge gone since its start
                float3 lodgePos = em.GetComponentData<Transform>(lodge).m_Position;
                bool atDoor = AtLodgeDoor(citizen, lodge, lodgePos, out Entity creature, out float3 at, out float toLodge, out DoorMiss miss);
                if (band >= 0)
                {
                    // every tourist heading here in lift hours, with its last door miss (the day line's split of who never reached a door)
                    if (!m_OutingHeading.ContainsKey(citizen))
                        m_OutingDay.Heading[band]++;
                    m_OutingHeading[citizen] = miss;
                }
                if (!atDoor)
                    continue;
                if (m_OutingSeen.Add(citizen) && band >= 0)
                    m_OutingDay.Seen[band]++;
                // off: the scan only counts. a citizen taken once today (or adopted from a save today) walks in: never a second ride (the
                // re-take loop). The price: the party visits the lodge as vanilla, the gate turns it away there
                bool takenToday = m_OutingTaken.Contains(citizen);
                OutingSkip why = SkiOutingRules.DoorSkip(m_OutingPassOn, takenToday, m_OutingPassOn && !takenToday && OutingTurnedAway(citizen, lodge));
                if (why == OutingSkip.Again)
                {
                    if (m_OutingAgain.Add(citizen))
                        m_OutingDay.Again++;
                    continue;   // taken today: counted in taken, never in "not taken"
                }
                if (why == OutingSkip.None)
                {
                    if (taken >= InterceptCap)
                        continue;   // the next pass (a burst of arrivals spreads over passes)
                    bool group = m_GroupGuard && InWalkingGroup(em, creature);
                    // a solo walks on to the door under watch (a family: InterceptGroup), its reason open until it is taken
                    if (!group && WatchToDoor(creature, citizen, lodge, at, toLodge, OutingDeadline(citizen, lodge), true, false, now))
                    {
                        m_OutingSkip[citizen] = OutingSkip.Other;
                        continue;
                    }
                    // a take only when it still fits the frame's budget; else this row again in the next frame (Seen and Again are sets: a
                    // row read twice counts once)
                    if (!SkiLiftDayRules.InterceptGoesOn(!first, SkiFrameCost.Ms(t0), TakeEstimate(group)))
                        return false;
                    long u0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (group)
                    {
                        int before = taken;
                        InterceptGroup(creature, lodge, now, ref taken);   // a family: taken whole or it walks on (ClassifyGroup)
                        why = m_Riders.ContainsKey(creature) ? OutingSkip.None :
                              m_DoorWatched.Contains(GroupLeaderOf(em, creature)) ? OutingSkip.Other : OutingSkip.Group;
                        if (taken > before)
                            NoteTake(true, SkiFrameCost.Ms(u0));
                    }
                    else
                    {
                        why = TakeSolo(creature, citizen, lodge, at, toLodge, OutingDeadline(citizen, lodge), true, now);
                        if (why == OutingSkip.None)
                        {
                            taken++;
                            NoteTake(false, SkiFrameCost.Ms(u0));
                        }
                    }
                }
                if (why == OutingSkip.None)
                    m_OutingSkip.Remove(citizen);
                else if (!m_OutingTaken.Contains(citizen))
                    m_OutingSkip[citizen] = why;
            }
            return true;
        }

        /// <summary>At the lodge door (SkiLiftTicketSystem.OutingWalksAway, the gate's own rule and inputs): the party walks away at
        /// the area's ticket price. The household is the snapshot's (the meeting's first attendee's, as the guest counter's arrival).
        /// Memoized per pass by household (one roll per party and day).</summary>
        private bool OutingTurnedAway(Entity citizen, Entity lodge)
        {
            if (!MeetingOf(citizen, out OutingMeetingRow row) || row.Household == Entity.Null)
                return false;
            if (m_OutingPriceMemo.TryGetValue(row.Household, out bool turned))
                return turned;
            if (m_Tickets == null)
                m_Tickets = World.GetExistingSystemManaged<SkiLiftTicketSystem>();
            Entity sign = m_SkiDays != null ? m_SkiDays.SignOfLodge(lodge) : Entity.Null;
            turned = m_Tickets != null && sign != Entity.Null && m_Tickets.OutingWalksAway(sign, row.Household, row.PartyMoney, row.PartySize);
            m_OutingPriceMemo[row.Household] = turned;
            return turned;
        }

        /// <summary>The intercept's walker test for an outing attendee: its creature walks (on a lane, no vehicle, not hidden, not ours)
        /// toward <paramref name="lodge"/> (its Target) within InterceptRadiusM.</summary>
        private bool AtLodgeDoor(Entity citizen, Entity lodge, float3 lodgePos, out Entity creature, out float3 at, out float toLodge,
                                 out DoorMiss miss)
        {
            EntityManager em = EntityManager;
            creature = Entity.Null;
            at = default;
            toLodge = float.MaxValue;
            miss = DoorMiss.NoWalker;
            if (citizen == Entity.Null || !em.Exists(citizen) || !em.TryGetComponent(citizen, out CurrentTransport ct))
                return false;
            creature = ct.m_CurrentTransport;
            bool walker = Live(creature) && em.HasComponent<Game.Creatures.Resident>(creature) && em.HasComponent<HumanCurrentLane>(creature) &&
                          !em.HasComponent<Temp>(creature);
            bool inVehicle = walker && em.HasComponent<CurrentVehicle>(creature);
            bool hidden = walker && em.HasComponent<Unspawned>(creature);
            bool targetHere = walker && em.TryGetComponent(creature, out Target target) && target.m_Target == lodge;
            bool ours = walker && m_Riders.ContainsKey(creature);
            if (walker && !inVehicle && !hidden && targetHere && !ours)
            {
                at = em.GetComponentData<Transform>(creature).m_Position;
                toLodge = math.distance(at.xz, lodgePos.xz);
            }
            // the same test as before, its outcome named (SkiOutingRules.DoorMissOf, OT-16)
            miss = SkiOutingRules.DoorMissOf(walker, inVehicle, hidden, targetHere, ours, toLodge, SkiLiftDayRules.InterceptRadiusM);
            return miss == DoorMiss.None;
        }

        /// <summary>The citizen's meeting heads to <paramref name="lodge"/> (Waiting / Traveling, its target, a tourist party), whatever the
        /// option. Only from a snapshot: no outing is taken without one.</summary>
        private bool OutingHeadsTo(Entity citizen, Entity lodge)
        {
            return OutingSnap.TryRow(citizen, out OutingMeetingRow row) && row.Tourist != 0 && row.Target == lodge &&
                   SkiOutingRules.HeadsTo(row.Status, IsOutingLodge(lodge));
        }

        /// <summary>The citizen's meeting: the snapshot's row, else (before the first snapshot of a load, or the snapshot system switched
        /// off) read now (MeetingOfNow).</summary>
        private bool MeetingOf(Entity citizen, out OutingMeetingRow row)
        {
            if (OutingSnap.Ready)
                return OutingSnap.TryRow(citizen, out row);
            return MeetingOfNow(citizen, out row);
        }

        /// <summary>The meeting read through the EntityManager (it completes MeetingSystem's jobs): only while there is no snapshot, which
        /// is the load's adoption (Adopt runs at the first frames of a load) and a layout-guarded game. Main thread.</summary>
        private bool MeetingOfNow(Entity citizen, out OutingMeetingRow row)
        {
            EntityManager em = EntityManager;
            row = default;
            if (citizen == Entity.Null || !em.Exists(citizen) || !em.TryGetComponent(citizen, out AttendingMeeting am))
                return false;
            Entity meeting = am.m_Meeting;
            if (meeting == Entity.Null || !em.Exists(meeting) || em.HasComponent<Deleted>(meeting) || !em.TryGetComponent(meeting, out CoordinatedMeeting m))
                return false;
            Entity household = Entity.Null;
            if (em.HasBuffer<CoordinatedMeetingAttendee>(meeting))
            {
                DynamicBuffer<CoordinatedMeetingAttendee> party = em.GetBuffer<CoordinatedMeetingAttendee>(meeting, true);
                if (party.Length > 0 && em.TryGetComponent(party[0].m_Attendee, out HouseholdMember hm))
                    household = hm.m_Household;
            }
            row = new OutingMeetingRow
            {
                Citizen = citizen, Meeting = meeting, Target = m.m_Target, Household = household, Status = (int)m.m_Status, Phase = m.m_Phase,
                Tourist = (byte)(household != Entity.Null && em.HasComponent<TouristHousehold>(household) ? 1 : 0),
                TargetValue = -1, TargetDistM = -1f, NearLodgeM = -1f,   // the snapshot job's fields, unknown here
                Purpose = SkiOutingRules.PurposeUnknown,                 // likewise
            };
            return true;
        }

        /// <summary>At a load: a rider whose Leisure is not at its lodge is an outing skier when its meeting still heads to that lodge.</summary>
        private bool AdoptsOuting(Entity citizen, Entity lodge)
        {
            bool has = MeetingOf(citizen, out OutingMeetingRow row);
            bool ours = IsOutingLodge(lodge);
            bool inLodge = ours && EntityManager.TryGetComponent(citizen, out Citizen c) && (c.m_State & CitizenFlags.Tourist) != 0 && ArrivedAt(citizen, lodge);
            return SkiOutingRules.AdoptsAsOuting(false, has, has ? row.Status : -1, has && row.Target == lodge && ours, inLodge);
        }

        /// <summary>An outing skier's deadline from now: its stay (one draw per citizen and day), never past its area's closing (sunset, 22:00
        /// with the area's night run open; a lodge in no armed area closes at sunset).</summary>
        private uint OutingDeadline(Entity citizen, Entity lodge) => OutingDeadline(citizen, lodge, m_Simulation.frameIndex);

        /// <summary>An outing skier's deadline from <paramref name="start"/> (its staggered start, OutingStartAt): its stay from then, never
        /// past its area's closing.</summary>
        private uint OutingDeadline(Entity citizen, Entity lodge, uint start)
        {
            bool inHours = OutingClosing(lodge, out uint closing);
            return SkiOutingRules.Deadline(start, SkiOutingRules.StayFrames(CitizenHash(citizen), EntryDayNow(), TierOfCitizen(citizen)), inHours, closing);
        }

        /// <summary>Today's closing frame of the lodge's area (sunset, 22:00 with its night run open); false outside the claim hours.</summary>
        private bool OutingClosing(Entity lodge, out uint closing)
        {
            if (m_Time == null)
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            if (m_SkiDays == null)
                m_SkiDays = World.GetExistingSystemManaged<SkiDaySystem>();
            bool night = m_SkiDays != null && m_SkiDays.TryLodgeNightRun(lodge, out bool open) && open;
            return SkiDayRules.TryClosingFrame(m_Simulation.frameIndex, m_Time.normalizedTime, night, out closing, DaylightSystem.DayClose);
        }

        /// <summary>The frame an outing skier (or party: the leader's <paramref name="citizen"/>) taken in now stands in its line: its walk's
        /// end <paramref name="ready"/>, or before the first chair a start spread over the morning (SkiOutingRules.StartAt).</summary>
        private uint OutingStartAt(Entity citizen, uint ready)
        {
            if (m_Time == null)
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            return SkiOutingRules.StartAt(m_Simulation.frameIndex, ready, SkiDayRules.HourOf(m_Time.normalizedTime), SkiDayRules.LiftsOpenHour,
                SkiLiftDayRules.IntakeStartHour, CitizenHash(citizen), EntryDayNow());
        }

        // ================================================================ counting

        /// <summary>An outing tourist taken into custody (solo or a party member; <paramref name="newParty"/>: the first outing member of a
        /// family counts the party).</summary>
        private void NoteOutingTaken(Entity citizen, bool newParty)
        {
            m_OutingIntercepted++;
            int band = m_Time != null ? SkiOutingRules.HourBand(SkiDayRules.HourOf(m_Time.normalizedTime)) : -1;
            if (citizen != Entity.Null && m_OutingSeen.Add(citizen) && band >= 0)
                m_OutingDay.Seen[band]++;   // a family member taken with its leader (never at the door in this pass's scan): seen too
            if (citizen != Entity.Null && m_OutingTaken.Add(citizen) && band >= 0)
                m_OutingDay.Taken[band]++;
            if (newParty)
                m_OutingDay.TakenParties++;
            m_OutingSkip.Remove(citizen);
        }

        /// <summary>An outing rider adopted from a save (AdoptDay, NoteAdoptedSkier). it counts as taken today (the door never takes it
        /// again that day), and the guest counter only joins its party to the day sets (its arrival was counted at the intake before the
        /// save: CopyOutingAdopted, SkiOutingRules.PartyArrival).</summary>
        private void NoteOutingAdopted(Entity citizen)
        {
            m_OutingDay.Adopted++;
            if (citizen == Entity.Null)
                return;
            m_OutingTaken.Add(citizen);
            m_OutingAdoptedToday.Add(citizen);
        }

        /// <summary>Today's outing riders adopted from a save (SkiGuestCounterSystem's meeting scan: no second arrival). Main
        /// thread.</summary>
        internal void CopyOutingAdopted(NativeParallelHashSet<Entity> into)
        {
            into.Clear();
            foreach (Entity c in m_OutingAdoptedToday)
                into.Add(c);
        }

        /// <summary>ReleaseRider of an outing skier: counted by band and place, then watched until its meeting moves on. <paramref
        /// name="at"/>: the release spot (its distance to the lodge sets the overdue walk allowance, SkiOutingRules.OverdueFrames).</summary>
        private void NoteOutingRelease(Rider r, Entity spotHost, float3 at)
        {
            m_OutingReleased++;
            int band = m_Time != null ? SkiOutingRules.HourBand(SkiDayRules.HourOf(m_Time.normalizedTime)) : -1;
            m_OutingDay.Released[band >= 0 ? band : SkiOutingRules.Bands - 1]++;   // a release after 22:00 counts in the last band
            if (r.Lodge != Entity.Null && spotHost == r.Lodge)
                m_OutingDay.ReleasedAtLodge++;
            else
                m_OutingDay.ReleasedElsewhere++;
            if (MeetingOf(r.Citizen, out OutingMeetingRow m))
                m_OutingWatch[r.Citizen] = new OutingWatch
                {
                    Meeting = m.Meeting, Lodge = r.Lodge, Phase = m.Phase, ReleasedAt = m_Simulation.frameIndex, DistM = LodgeDistance(r.Lodge, at), From = at,
                };
            else
                m_OutingDay.Finished++;   // its meeting already ended (the vanilla outing is over)
        }

        /// <summary>Outing skiers in custody now (riders, not counting the ones on a ski carrier).</summary>
        private int CountOuting()
        {
            int n = 0;
            foreach (Rider r in m_Riders.Values)
                if (r.Day && r.Outing)
                    n++;
            return n;
        }

        /// <summary>Outing skiers on a ski carrier now (their day notes).</summary>
        private int OutingSkiing()
        {
            int n = 0;
            foreach (CarrierDay d in m_OnCarrier.Values)
                if (d.Day && d.Outing)
                    n++;
            return n;
        }

        /// <summary>Riders on a boot walk carrier now (to a line or home) and how many of them are on an outing: the Riders [day] line's
        /// "walking", never "skiing" (a summer tram's sightseers walk to its line; nobody skis the grass).</summary>
        private int WalkingOnCarrier(out int outing)
        {
            int n = 0;
            outing = 0;
            foreach (CarrierDay d in m_OnCarrier.Values)
            {
                if (!d.Walk)
                    continue;
                n++;
                if (d.Day && d.Outing)
                    outing++;
            }
            return n;
        }

        /// <summary>The claimed ski days taken in this load (the lunch window tally's input: outing skiers never lunch).</summary>
        private int ClaimedIntercepted => m_Intercepted - m_OutingIntercepted;

        /// <summary>An outing skier, on its skis (the day note) or still on the lift (its rider: the choice at a lift's top comes before the
        /// note): the deadline of its stay stands in for the citizen's Leisure. A sightseeing tourist has none, or one that runs until sleep.
        /// False for every other skier: SkiCarrierSystem reads the Leisure.</summary>
        internal bool OutingSkierDeadline(Entity creature, out uint deadline)
        {
            if (m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day && d.Outing)
            {
                deadline = d.Deadline;
                return true;
            }
            if (m_Riders.TryGetValue(creature, out Rider r) && r.Day && r.Outing)
            {
                deadline = r.Deadline;
                return true;
            }
            deadline = 0u;
            return false;
        }

        // ================================================================ the targets line

        /// <summary>Every intercept tick: folds the snapshot's newest probe rows (our written lodges read back) into the band, and at a
        /// band change writes the finished band's `Riders [outings] targets HH` line and starts the next band. A band started late (a load
        /// mid-band) is partial. Main thread: a handful of probe rows, one line per band.</summary>
        private void OutingTargetsTick()
        {
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            int band = SkiOutingRules.HourBand(hour);
            if (band != m_OutingTargets.Band)
            {
                if (m_OutingTargets.Band >= 0 && SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)   // the band line: Measurement diagnostics only
                {
                    if (m_OutingTargetName == null)
                        m_OutingTargetName = OutingTargetName;
                    LogAfterFrame($"Riders [outings] targets {SkiOutingTargets.HourOf(m_OutingTargets.Band)}: {m_OutingTargets.Line(m_OutingTargetName)}");
                }
                m_OutingTargets.Reset(band, SkiOutingTargets.StartsPartial(band, hour));
                m_OutingBandHeading.Clear();
            }
            if (band < 0 || !OutingSnap.Ready || OutingSnap.Serial == m_OutingProbeSerial)
                return;
            m_OutingProbeSerial = OutingSnap.Serial;
            NativeList<OutingProbeRow> probe = OutingSnap.Probe;
            for (int i = 0; i < probe.Length; i++)
            {
                OutingProbeRow p = probe[i];
                m_OutingTargets.NoteRead(SkiOutingTargets.KeyOf(p.Lodge.Index, p.Lodge.Version), p.Merged != 0, p.Written, p.Read, p.RoadEdge);
            }
        }

        /// <summary>A target's prefab name for the targets line ("?" when it is gone). Main thread, once per named target and
        /// band.</summary>
        private string OutingTargetName(long key)
        {
            var e = new Entity { Index = SkiOutingTargets.IndexOf(key), Version = SkiOutingTargets.VersionOf(key) };
            if (m_Prefabs == null || !EntityManager.Exists(e) || !EntityManager.TryGetComponent(e, out PrefabRef pr) || pr.m_Prefab == Entity.Null)
                return "?";
            return m_Prefabs.GetPrefabName(pr.m_Prefab);
        }

        // ================================================================ the day roll and the watch

        /// <summary>Every intercept tick, at any hour: the day roll (one `Riders [outings]` line per game day, also with zeros) and the watch.</summary>
        private void OutingTick(uint now)
        {
            OutingTargetsTick();   // the band roll first (22:00 ends the last band before the midnight day roll)
            uint day = EntryDayNow();
            if (m_OutingDay.Day == uint.MaxValue)
            {
                m_OutingDay.Day = day;   // the first tick of this load: a partial day unless it starts before the intercept opens
                m_OutingDay.Partial = SkiDayRules.HourOf(m_Time.normalizedTime) >= SkiDayRules.ClaimStartHour;
            }
            else if (day != m_OutingDay.Day)
            {
                OutingWatchPass(now);
                foreach (KeyValuePair<Entity, OutingSkip> kv in m_OutingSkip)
                    m_OutingDay.Skips[(int)kv.Value]++;
                foreach (KeyValuePair<Entity, DoorMiss> kv in m_OutingHeading)
                    if (!m_OutingSeen.Contains(kv.Key))
                        m_OutingDay.NeverAtDoor[(int)kv.Value]++;   // heading here, never at a door today (its last miss)
                int inCustody = CountOuting() + OutingSkiing();
                // every outings line of the intercept waits for the frame's timer (LogAfterFrame)
                LogAfterFrame($"Riders [outings] {m_OutingDay.Day}: {m_OutingDay.Line(SkiResortSettings.SightseeingSkiOn, inCustody, m_OutingWatch.Count)} at frame {now}");
                if (inCustody > 0)
                    LogOutingsAtMidnight(now, inCustody);   // the next check names each one
                m_OutingDay.Reset(day, false);
                m_OutingSeen.Clear();
                m_OutingHeading.Clear();
                m_OutingAnyHeading.Clear();
                m_OutingAttractionHeading.Clear();
                m_OutingPresetHeading.Clear();
                m_OutingChosenHeading.Clear();
                m_OutingTaken.Clear();
                m_OutingAdoptedToday.Clear();
                m_OutingAgain.Clear();
                m_OutingSkip.Clear();
                m_OutingOverdueLogged = 0;
                return;
            }
            if (m_OutingWatch.Count > 0)
                OutingWatchPass(now);
        }

        /// <summary>Each released outing: finished when its meeting moved on (SkiOutingRules.Finished); overdue (counted, logged, dropped)
        /// when it is still on its way OverdueHours after the release and nobody of its meeting is in custody.</summary>
        private void OutingWatchPass(uint now)
        {
            if (m_OutingWatch.Count == 0)
                return;
            EntityManager em = EntityManager;
            m_OutingInCustody.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.Day && r.Outing && r.Citizen != Entity.Null)
                    m_OutingInCustody.Add(r.Citizen);
            foreach (CarrierDay d in m_OnCarrier.Values)
                if (d.Day && d.Outing && d.Citizen != Entity.Null)
                    m_OutingInCustody.Add(d.Citizen);
            m_OutingScratch.Clear();
            m_OutingScratch.AddRange(m_OutingWatch.Keys);
            foreach (Entity citizen in m_OutingScratch)
            {
                OutingWatch w = m_OutingWatch[citizen];
                // the citizen's row names the meeting it attends now: gone or another one = this outing is over for it
                bool live = MeetingOf(citizen, out OutingMeetingRow m) && m.Meeting == w.Meeting && !em.HasComponent<Deleted>(w.Meeting);
                if (SkiOutingRules.Finished(live, live, m.Status, m.Phase, w.Phase, m.Target == w.Lodge))
                {
                    m_OutingDay.Finished++;
                    m_OutingWatch.Remove(citizen);
                    continue;
                }
                if (m_OutingInCustody.Contains(citizen))
                    continue;
                // the citizen's own place. Inside its lodge, on a new vanilla trip or gone from the city: its lodge part is over (the
                // meeting waits for the others or for MeetingSystem); never overdue
                OutingPlace place = OutingPlaceOf(citizen, w.Lodge);
                if (SkiOutingRules.PlaceEnds(place))
                {
                    m_OutingDay.Finished++;
                    if (place == OutingPlace.InLodge) m_OutingDay.FinishedInLodge++;
                    else if (place == OutingPlace.AtLodge) m_OutingDay.FinishedAtLodge++;
                    else if (place == OutingPlace.MovedOn) m_OutingDay.FinishedMovedOn++;
                    else m_OutingDay.FinishedGone++;
                    m_OutingWatch.Remove(citizen);
                    continue;
                }
                // the allowance grows with the walk from the release spot (a run's end or a far base is hours away at vanilla's pace)
                if (!SkiOutingRules.Overdue(now, w.ReleasedAt, w.DistM) || PartyInCustody(w.Meeting))
                    continue;
                m_OutingDay.Overdue++;
                m_OutingWatch.Remove(citizen);
                if (m_OutingOverdueLogged++ < OutingOverdueLogs)
                    LogAfterFrame($"Riders [outings]: WARN an outing released at frame {w.ReleasedAt} " +
                                 $"{(place == OutingPlace.Limbo ? "has no creature and is in no building" : "is still on its way to its lodge")} " +
                                 $"{w.Lodge.Index}:{w.Lodge.Version} (citizen {citizen.Index}:{citizen.Version}, meeting status {m.Status}, phase {m.Phase}, " +
                                 $"target {m.Target.Index}:{m.Target.Version}, {CreatureText(citizen)}; " +
                                 System.FormattableString.Invariant($"released {w.DistM:F0} m from the lodge, allowed {SkiOutingRules.OverdueHoursFor(w.DistM):F1} game hours, ") +
                                 $"{WalkText(citizen, w)}; {PartyText(citizen, w)}) at frame {now}");
            }
        }

        /// <summary>At the day roll, the outing skiers still in custody, up to 5 with their state, deadline and vehicle, so a leftover has a name in the log. The closing sends everyone
        /// home. Who took the last cabin down, or is on the hidden way back to the lodge, is released at ReadyAt. That is no fault.</summary>
        private void LogOutingsAtMidnight(uint now, int inCustody)
        {
            int n = 0;
            foreach (Rider r in m_Riders.Values)
            {
                if (!r.Day || !r.Outing || n >= 5)
                    continue;
                n++;
                int ready = (int)(r.ReadyAt - now);
                string what = r.Leaving && ready > 0 ? "is on the way back to the lodge and leaves the hill there" : r.Down ? "is on the way down from the top" : "WARN is still at the hill";
                LogAfterFrame($"Riders [outings]: at the day roll outing rider {r.Body.Index}:{r.Body.Version} (citizen {r.Citizen.Index}:{r.Citizen.Version}) " +
                             $"{what}: state {r.State}, leaving {r.Leaving}, down {r.Down}, ready {ready} frames from now, vehicle {r.Vehicle.Index}:{r.Vehicle.Version}, " +
                             $"lodge {r.Lodge.Index}:{r.Lodge.Version}, deadline {(int)(r.Deadline - now)} frames from now; {inCustody} outing skier(s) in custody at frame {now}");
            }
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
            {
                CarrierDay d = kv.Value;
                if (!d.Day || !d.Outing || n >= 5)
                    continue;
                n++;
                LogAfterFrame($"Riders [outings]: WARN at the day roll outing skier {kv.Key.Index}:{kv.Key.Version} (citizen {d.Citizen.Index}:{d.Citizen.Version}) " +
                             $"is still on a ski carrier: on a vehicle {StillOnCarrier(kv.Key)}, in the rider table {m_Riders.ContainsKey(kv.Key)}, lodge " +
                             $"{d.Lodge.Index}:{d.Lodge.Version}, deadline {(int)(d.Deadline - now)} frames from now; {inCustody} outing skier(s) in custody at frame {now}");
            }
        }

        /// <summary>Where a released outing's citizen is now (SkiOutingRules.PlaceOf): its creature first (a citizen on its way can still
        /// carry the building it left), else its building. Main thread.</summary>
        private OutingPlace OutingPlaceOf(Entity citizen, Entity lodge)
        {
            EntityManager em = EntityManager;
            bool live = citizen != Entity.Null && em.Exists(citizen) && !em.HasComponent<Deleted>(citizen);
            if (!live)
                return SkiOutingRules.PlaceOf(false, false, false, false, false);
            if (em.TryGetComponent(citizen, out CurrentTransport ct) && Live(ct.m_CurrentTransport))
            {
                bool toLodge = em.TryGetComponent(ct.m_CurrentTransport, out Target t) && t.m_Target == lodge;
                // arrived by vanilla's rule (ReachTarget set Arrived, TripResetSystem added CurrentBuilding) and standing outside
                bool arrived = toLodge && em.TryGetComponent(ct.m_CurrentTransport, out Game.Creatures.Resident res) &&
                    (res.m_Flags & ResidentFlags.Arrived) != 0 && em.TryGetComponent(citizen, out CurrentBuilding at) && at.m_CurrentBuilding == lodge;
                return SkiOutingRules.PlaceOf(true, false, false, true, toLodge, arrived);
            }
            bool inside = em.TryGetComponent(citizen, out CurrentBuilding cb) && cb.m_CurrentBuilding != Entity.Null;
            return SkiOutingRules.PlaceOf(true, inside, inside && cb.m_CurrentBuilding == lodge, false, false);
        }

        /// <summary>Another attendee of the meeting is in custody (the meeting waits for it: not overdue).</summary>
        private bool PartyInCustody(Entity meeting)
        {
            foreach (Entity c in m_OutingInCustody)
                if (MeetingOf(c, out OutingMeetingRow row) && row.Meeting == meeting)
                    return true;
            return false;
        }

        /// <summary>The straight distance (xz, m) from <paramref name="at"/> to the lodge; -1 when the lodge has no position.</summary>
        private float LodgeDistance(Entity lodge, float3 at)
        {
            if (!Live(lodge) || !EntityManager.TryGetComponent(lodge, out Transform t))
                return -1f;
            return math.distance(t.m_Position.xz, at.xz);
        }

        /// <summary>The overdue WARN's view of the walk: the creature's resident flags (arrived, hanging around, waiting for transport, in
        /// a vehicle), its path state (pending, failed, stuck, obsolete), the citizen's building and the distance to the lodge
        /// now.</summary>
        private string WalkText(Entity citizen, OutingWatch w)
        {
            EntityManager em = EntityManager;
            string building = em.Exists(citizen) && em.TryGetComponent(citizen, out CurrentBuilding cb) && cb.m_CurrentBuilding != Entity.Null
                ? $"citizen's building {cb.m_CurrentBuilding.Index}:{cb.m_CurrentBuilding.Version}{(cb.m_CurrentBuilding == w.Lodge ? " (the lodge)" : "")}"
                : "citizen in no building";
            if (!em.Exists(citizen) || !em.TryGetComponent(citizen, out CurrentTransport ct) || !Live(ct.m_CurrentTransport))
                return building;
            Entity c = ct.m_CurrentTransport;
            string flags = "no resident flags";
            if (em.TryGetComponent(c, out Game.Creatures.Resident res))
                flags = $"arrived {(res.m_Flags & ResidentFlags.Arrived) != 0}, hanging around {(res.m_Flags & ResidentFlags.Hangaround) != 0}, " +
                        $"waiting for transport {(res.m_Flags & ResidentFlags.WaitingTransport) != 0}, in a vehicle {(res.m_Flags & ResidentFlags.InVehicle) != 0}";
            string path = em.TryGetComponent(c, out Game.Pathfind.PathOwner po)
                ? $"path pending {(po.m_State & Game.Pathfind.PathFlags.Pending) != 0}, failed {(po.m_State & Game.Pathfind.PathFlags.Failed) != 0}, " +
                  $"stuck {(po.m_State & Game.Pathfind.PathFlags.Stuck) != 0}, obsolete {(po.m_State & Game.Pathfind.PathFlags.Obsolete) != 0}"
                : "no path owner";
            string now = "distance now unknown";
            if (em.TryGetComponent(c, out Transform ctf))
            {
                float d = LodgeDistance(w.Lodge, ctf.m_Position);
                now = System.FormattableString.Invariant($"{d:F0} m from the lodge now, {math.distance(ctf.m_Position.xz, w.From.xz):F0} m from the release spot");
            }
            return $"{flags}, {path}, {building}, {now}";
        }

        /// <summary>The overdue WARN's view of the party: the citizen's household members in the same meeting, how many of them vanilla
        /// counts at the lodge (CurrentBuilding, MeetingSystem.cs:139-160: the meeting attends when every one is), and how many are
        /// ours.</summary>
        private string PartyText(Entity citizen, OutingWatch w)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetComponent(citizen, out HouseholdMember hm) || !em.TryGetBuffer(hm.m_Household, true, out DynamicBuffer<HouseholdCitizen> members))
                return "party unknown";
            int inMeeting = 0, atLodge = 0, custody = 0, watched = 0;
            for (int i = 0; i < members.Length; i++)
            {
                Entity m = members[i].m_Citizen;
                if (!MeetingOf(m, out OutingMeetingRow row) || row.Meeting != w.Meeting)
                    continue;
                inMeeting++;
                if (em.TryGetComponent(m, out CurrentBuilding cb) && cb.m_CurrentBuilding == w.Lodge)
                    atLodge++;
                if (m_OutingInCustody.Contains(m))
                    custody++;
                if (m_OutingWatch.ContainsKey(m))
                    watched++;
            }
            return $"party: {inMeeting} household member(s) in the meeting, {atLodge} at the lodge by vanilla's rule, {custody} in custody, {watched} others released and watched";
        }

        /// <summary>The overdue WARN's view of the citizen's creature: where it is and what it aims at.</summary>
        private string CreatureText(Entity citizen)
        {
            EntityManager em = EntityManager;
            if (!em.Exists(citizen) || !em.TryGetComponent(citizen, out CurrentTransport ct) || !Live(ct.m_CurrentTransport))
                return em.Exists(citizen) && em.TryGetComponent(citizen, out CurrentBuilding cb) ? $"inside building {cb.m_CurrentBuilding.Index}" : "no creature";
            Entity c = ct.m_CurrentTransport;
            string target = em.TryGetComponent(c, out Target t) ? $"{t.m_Target.Index}:{t.m_Target.Version}" : "none";
            return $"creature {c.Index}:{c.Version} targets {target}{(em.HasComponent<CurrentVehicle>(c) ? ", in a vehicle" : "")}{(m_Riders.ContainsKey(c) ? ", in custody" : "")}";
        }

        private string OutingJson() =>
            $"\"outingOn\":{(SkiResortSettings.SightseeingSkiOn ? "true" : "false")},\"outingIntercepted\":{m_OutingIntercepted},\"outingReleased\":{m_OutingReleased}," +
            $"\"outingRiders\":{CountOuting()},\"outingSkiing\":{OutingSkiing()},\"outingWatched\":{m_OutingWatch.Count}," +
            $"\"outingSeenToday\":{SkiOutingDay.Sum(m_OutingDay.Seen)},\"outingTakenToday\":{SkiOutingDay.Sum(m_OutingDay.Taken)}," +
            $"\"outingFinishedToday\":{m_OutingDay.Finished},\"outingOverdueToday\":{m_OutingDay.Overdue},";
    }
}
