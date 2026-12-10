// r69 (travel-scope R-b, lever L4): sightseeing tourists ski. The pure rules are SkiOutingRules.cs; this partial applies them on top of
// the lift day (SkiRiderSystem.Day.cs).
//   scan       every intercept pass (InterceptEvery, 05:00-21:00), after the claimed ski days: each vanilla CoordinatedMeeting on its way
//              (Waiting / Traveling) to one of our lodges (a lodge prefab, not a depot) with a tourist household; each attendee whose
//              creature walks toward that lodge within InterceptRadiusM is "seen" (the day measure). With the option on it is taken like
//              a day skier (TakeSolo, or InterceptGroup for a walking family) with Rider.Outing and a stay (SkiOutingRules.Deadline).
//              With it off nobody is taken (exactly the ski day before r69) and the line still shows how many came by. A party the
//              ticket price turns away (T258: SkiLiftTicketSystem.OutingWalksAway, the gate's own rule and inputs) rides no lift; it visits
//              the lodge as vanilla and the gate turns it away again there (the same roll).
//   release    an outing skier leaves custody like a day skier (at its lodge past its deadline, or by the closing); its release never ends
//              a Leisure (SkiOutingRules.EndsLeisure). Its creature keeps its Target (the lodge) and walks in; the meeting then attends
//              and ends the vanilla way (MeetingSystem). The watch follows each released outing until its meeting moved on or ended,
//              and counts the overdue ones.
//   load       nothing is saved: Adopt / NoteAdoptedSkier read an outing rider back from its meeting (SkiOutingRules.AdoptsAsOuting).
//   log        `Riders [outings] DAY ...` once per game day at the day roll (SkiOutingDay.Line), with zeros and the option's state.
// Main thread only. Reads CoordinatedMeeting / CoordinatedMeetingAttendee / AttendingMeeting through the EntityManager (they complete
// MeetingSystem's writers; the scan runs only while such a meeting exists).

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

        private EntityQuery m_OutingMeetings;
        private bool m_OutingQueryMade;
        private bool m_OutingPassOn;                // SightseeingSkiOn, read once per intercept pass
        private readonly HashSet<Entity> m_GroupOuting = new HashSet<Entity>();             // ClassifyGroup: members taken as outing tourists
        private readonly Dictionary<Entity, bool> m_OutingLodgeMemo = new Dictionary<Entity, bool>();   // per scan: target -> our lodge
        private readonly Dictionary<Entity, bool> m_OutingPriceMemo = new Dictionary<Entity, bool>();   // per scan: household -> turned away
        private SkiLiftTicketSystem m_Tickets;
        private readonly HashSet<Entity> m_OutingSeen = new HashSet<Entity>();               // today's citizens seen at a lodge door
        private readonly HashSet<Entity> m_OutingTaken = new HashSet<Entity>();              // today's citizens taken in
        private readonly Dictionary<Entity, OutingSkip> m_OutingSkip = new Dictionary<Entity, OutingSkip>();   // today's never taken: last reason
        private readonly Dictionary<Entity, OutingWatch> m_OutingWatch = new Dictionary<Entity, OutingWatch>(); // citizen -> its release
        private readonly List<Entity> m_OutingScratch = new List<Entity>();
        private readonly HashSet<Entity> m_OutingInCustody = new HashSet<Entity>();          // watch pass: outing citizens still in custody
        private SkiOutingDay m_OutingDay = new SkiOutingDay();
        private int m_OutingIntercepted, m_OutingReleased;   // this load (the Riders [day] split)
        private int m_OutingOverdueLogged;

        private struct OutingWatch
        {
            public Entity Meeting, Lodge;
            public int Phase;
            public uint ReleasedAt;
        }

        private void ForgetOutings()
        {
            m_GroupOuting.Clear();
            m_OutingLodgeMemo.Clear();
            m_OutingPriceMemo.Clear();
            m_OutingSeen.Clear();
            m_OutingTaken.Clear();
            m_OutingSkip.Clear();
            m_OutingWatch.Clear();
            m_OutingInCustody.Clear();
            m_OutingDay = new SkiOutingDay();
            m_OutingIntercepted = m_OutingReleased = m_OutingOverdueLogged = 0;
        }

        // ================================================================ the scan

        /// <summary>Whether a meeting may be on its way anywhere (the query is not empty): the scan's cheap gate.</summary>
        private bool OutingScanDue()
        {
            if (!m_OutingQueryMade)
            {
                m_OutingMeetings = GetEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<CoordinatedMeeting>(), ComponentType.ReadOnly<CoordinatedMeetingAttendee>() },
                    // vanilla MeetingSystem's own query (MeetingSystem.cs:319, 1.7.0f1): calendar events run elsewhere
                    None = new[] { ComponentType.ReadOnly<Game.Events.CalendarEvent>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
                });
                m_OutingQueryMade = true;
            }
            return !m_OutingMeetings.IsEmptyIgnoreFilter;
        }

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

        /// <summary>The intercept pass's outing part: every meeting on its way to one of our lodges, every attendee walking at its door.</summary>
        private void OutingScan(uint now, ref int taken)
        {
            EntityManager em = EntityManager;
            int band = SkiOutingRules.HourBand(SkiDayRules.HourOf(m_Time.normalizedTime));
            int takenBefore = m_OutingIntercepted;
            using (NativeArray<Entity> meetings = m_OutingMeetings.ToEntityArray(Allocator.Temp))
            using (NativeArray<CoordinatedMeeting> data = m_OutingMeetings.ToComponentDataArray<CoordinatedMeeting>(Allocator.Temp))
            {
                for (int i = 0; i < meetings.Length; i++)
                {
                    CoordinatedMeeting m = data[i];
                    if (!SkiOutingRules.HeadsTo((int)m.m_Status, IsOutingLodge(m.m_Target)))
                        continue;
                    Entity lodge = m.m_Target;
                    DynamicBuffer<CoordinatedMeetingAttendee> party = em.GetBuffer<CoordinatedMeetingAttendee>(meetings[i], true);
                    if (party.Length == 0 || !TouristAttendee(party[0].m_Attendee))
                        continue;   // the tourist / resident partition of SkiGuestCounterSystem's outing count
                    float3 lodgePos = em.GetComponentData<Transform>(lodge).m_Position;
                    for (int k = 0; k < party.Length; k++)
                    {
                        Entity citizen = party[k].m_Attendee;
                        if (!AtLodgeDoor(citizen, lodge, lodgePos, out Entity creature, out float3 at, out float toLodge))
                            continue;
                        if (m_OutingSeen.Add(citizen) && band >= 0)
                            m_OutingDay.Seen[band]++;
                        // off: the scan only counts. The price (T258): the party visits the lodge as vanilla, the gate turns it away there
                        OutingSkip why = SkiOutingRules.FirstSkip(m_OutingPassOn, m_OutingPassOn && OutingTurnedAway(citizen, lodge));
                        if (why == OutingSkip.None)
                        {
                            if (taken >= InterceptCap)
                                continue;   // the next pass (a burst of arrivals spreads over passes)
                            if (m_GroupGuard && InWalkingGroup(em, creature))
                            {
                                InterceptGroup(creature, lodge, now, ref taken);   // a family: taken whole or it walks on (ClassifyGroup)
                                why = m_Riders.ContainsKey(creature) ? OutingSkip.None : OutingSkip.Group;
                            }
                            else
                            {
                                why = TakeSolo(creature, citizen, lodge, at, toLodge, OutingDeadline(citizen, lodge), true, now);
                                if (why == OutingSkip.None)
                                    taken++;
                            }
                        }
                        if (why == OutingSkip.None)
                            m_OutingSkip.Remove(citizen);
                        else if (!m_OutingTaken.Contains(citizen))
                            m_OutingSkip[citizen] = why;
                    }
                }
            }
            if (takenBefore == 0 && m_OutingIntercepted > 0)
                Mod.Log.Info($"Riders [outings]: first sightseeing tourists taken into the lift lines ({m_OutingIntercepted} this pass) at frame {now}");
        }

        /// <summary>T258 at the lodge door (SkiLiftTicketSystem.OutingWalksAway, the gate's own rule and inputs): the household walks away at
        /// the area's ticket price. Memoized per pass by household (one roll per party and day).</summary>
        private bool OutingTurnedAway(Entity citizen, Entity lodge)
        {
            EntityManager em = EntityManager;
            if (citizen == Entity.Null || !em.Exists(citizen) || !em.TryGetComponent(citizen, out HouseholdMember hm) || hm.m_Household == Entity.Null)
                return false;
            if (m_OutingPriceMemo.TryGetValue(hm.m_Household, out bool turned))
                return turned;
            if (m_Tickets == null)
                m_Tickets = World.GetExistingSystemManaged<SkiLiftTicketSystem>();
            Entity sign = m_SkiDays != null ? m_SkiDays.SignOfLodge(lodge) : Entity.Null;
            turned = m_Tickets != null && sign != Entity.Null && m_Tickets.OutingWalksAway(sign, hm.m_Household);
            m_OutingPriceMemo[hm.m_Household] = turned;
            return turned;
        }

        /// <summary>The citizen's household is a tourist household.</summary>
        private bool TouristAttendee(Entity citizen)
        {
            EntityManager em = EntityManager;
            return citizen != Entity.Null && em.Exists(citizen) && em.TryGetComponent(citizen, out HouseholdMember hm) &&
                   hm.m_Household != Entity.Null && em.HasComponent<TouristHousehold>(hm.m_Household);
        }

        /// <summary>The intercept's walker test for an outing attendee: its creature walks (on a lane, no vehicle, not hidden, not ours)
        /// toward <paramref name="lodge"/> (its Target) within InterceptRadiusM.</summary>
        private bool AtLodgeDoor(Entity citizen, Entity lodge, float3 lodgePos, out Entity creature, out float3 at, out float toLodge)
        {
            EntityManager em = EntityManager;
            creature = Entity.Null;
            at = default;
            toLodge = float.MaxValue;
            if (citizen == Entity.Null || !em.Exists(citizen) || !em.TryGetComponent(citizen, out CurrentTransport ct))
                return false;
            creature = ct.m_CurrentTransport;
            if (!Live(creature) || !em.HasComponent<Game.Creatures.Resident>(creature) || !em.HasComponent<HumanCurrentLane>(creature) ||
                em.HasComponent<CurrentVehicle>(creature) || em.HasComponent<Unspawned>(creature) || em.HasComponent<Temp>(creature) ||
                !em.TryGetComponent(creature, out Target target) || target.m_Target != lodge || m_Riders.ContainsKey(creature))
                return false;
            at = em.GetComponentData<Transform>(creature).m_Position;
            toLodge = math.distance(at.xz, lodgePos.xz);
            return toLodge <= SkiLiftDayRules.InterceptRadiusM;
        }

        /// <summary>The citizen's meeting heads to <paramref name="lodge"/> (Waiting / Traveling, its target), whatever the option.</summary>
        private bool OutingHeadsTo(Entity citizen, Entity lodge)
        {
            return MeetingOf(citizen, out _, out CoordinatedMeeting m) && m.m_Target == lodge &&
                   SkiOutingRules.HeadsTo((int)m.m_Status, IsOutingLodge(lodge));
        }

        /// <summary>The live meeting the citizen attends (AttendingMeeting, MeetingInitializeSystem).</summary>
        private bool MeetingOf(Entity citizen, out Entity meeting, out CoordinatedMeeting data)
        {
            EntityManager em = EntityManager;
            meeting = Entity.Null;
            data = default;
            if (citizen == Entity.Null || !em.Exists(citizen) || !em.TryGetComponent(citizen, out AttendingMeeting am))
                return false;
            meeting = am.m_Meeting;
            return meeting != Entity.Null && em.Exists(meeting) && !em.HasComponent<Deleted>(meeting) && em.TryGetComponent(meeting, out data);
        }

        /// <summary>At a load: a rider whose Leisure is not at its lodge is an outing skier when its meeting still heads to that lodge.</summary>
        private bool AdoptsOuting(Entity citizen, Entity lodge)
        {
            bool has = MeetingOf(citizen, out _, out CoordinatedMeeting m);
            return SkiOutingRules.AdoptsAsOuting(false, has, has ? (int)m.m_Status : -1, has && m.m_Target == lodge && IsOutingLodge(lodge));
        }

        /// <summary>An outing skier's deadline from now: its stay (one draw per citizen and day), never past its area's closing (16:30, 21:00
        /// with the area's night run open; a lodge in no armed area closes at 16:30).</summary>
        private uint OutingDeadline(Entity citizen, Entity lodge)
        {
            uint now = m_Simulation.frameIndex;
            if (m_Time == null)
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            if (m_SkiDays == null)
                m_SkiDays = World.GetExistingSystemManaged<SkiDaySystem>();
            bool night = m_SkiDays != null && m_SkiDays.TryLodgeNightRun(lodge, out bool open) && open;
            bool inHours = SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, night, out uint closing);
            return SkiOutingRules.Deadline(now, SkiOutingRules.StayFrames(CitizenHash(citizen), EntryDayNow()), inHours, closing);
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

        private void NoteOutingAdopted() => m_OutingDay.Adopted++;

        /// <summary>ReleaseRider of an outing skier: counted by band and place, then watched until its meeting moves on.</summary>
        private void NoteOutingRelease(Rider r, Entity spotHost)
        {
            m_OutingReleased++;
            int band = m_Time != null ? SkiOutingRules.HourBand(SkiDayRules.HourOf(m_Time.normalizedTime)) : -1;
            m_OutingDay.Released[band >= 0 ? band : SkiOutingRules.Bands - 1]++;   // a release after 21:00 counts in the last band
            if (r.Lodge != Entity.Null && spotHost == r.Lodge)
                m_OutingDay.ReleasedAtLodge++;
            else
                m_OutingDay.ReleasedElsewhere++;
            if (MeetingOf(r.Citizen, out Entity meeting, out CoordinatedMeeting m))
                m_OutingWatch[r.Citizen] = new OutingWatch { Meeting = meeting, Lodge = r.Lodge, Phase = m.m_Phase, ReleasedAt = m_Simulation.frameIndex };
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

        /// <summary>The claimed ski days taken in this load (the lunch window tally's input: outing skiers never lunch).</summary>
        private int ClaimedIntercepted => m_Intercepted - m_OutingIntercepted;

        /// <summary>r69: an outing skier on a ski carrier: its day note's deadline (stay / closing) stands in for the citizen's Leisure (a
        /// sightseeing tourist's Leisure, if any, runs until sleep). False for every other skier: SkiCarrierSystem reads the Leisure as before.</summary>
        internal bool OutingSkierDeadline(Entity creature, out uint deadline)
        {
            if (m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day && d.Outing)
            {
                deadline = d.Deadline;
                return true;
            }
            deadline = 0u;
            return false;
        }

        // ================================================================ the day roll and the watch

        /// <summary>Every intercept tick, at any hour: the day roll (one `Riders [outings]` line per game day, also with zeros) and the watch.</summary>
        private void OutingTick(uint now)
        {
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
                int inCustody = CountOuting() + OutingSkiing();
                Mod.Log.Info($"Riders [outings] {m_OutingDay.Day}: {m_OutingDay.Line(SkiResortSettings.SightseeingSkiOn, inCustody, m_OutingWatch.Count)} at frame {now}");
                m_OutingDay.Reset(day, false);
                m_OutingSeen.Clear();
                m_OutingTaken.Clear();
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
                CoordinatedMeeting m = default;
                bool live = w.Meeting != Entity.Null && em.Exists(w.Meeting) && !em.HasComponent<Deleted>(w.Meeting) &&
                            em.TryGetComponent(w.Meeting, out m);
                bool attendee = live && em.Exists(citizen) && em.TryGetComponent(citizen, out AttendingMeeting am) && am.m_Meeting == w.Meeting;
                if (SkiOutingRules.Finished(live, attendee, (int)m.m_Status, m.m_Phase, w.Phase, m.m_Target == w.Lodge))
                {
                    m_OutingDay.Finished++;
                    m_OutingWatch.Remove(citizen);
                    continue;
                }
                if (m_OutingInCustody.Contains(citizen) || !SkiOutingRules.Overdue(now, w.ReleasedAt) || PartyInCustody(w.Meeting))
                    continue;
                m_OutingDay.Overdue++;
                m_OutingWatch.Remove(citizen);
                if (m_OutingOverdueLogged++ < OutingOverdueLogs)
                    Mod.Log.Info($"Riders [outings]: WARN an outing released at frame {w.ReleasedAt} is still on its way to its lodge {w.Lodge.Index}:{w.Lodge.Version} " +
                                 $"(citizen {citizen.Index}:{citizen.Version}, meeting {m.m_Status}, phase {m.m_Phase}, target {m.m_Target.Index}:{m.m_Target.Version}, " +
                                 $"{CreatureText(citizen)}) at frame {now}");
            }
        }

        /// <summary>Another attendee of the meeting is in custody (the meeting waits for it: not overdue).</summary>
        private bool PartyInCustody(Entity meeting)
        {
            EntityManager em = EntityManager;
            if (!em.Exists(meeting) || !em.HasBuffer<CoordinatedMeetingAttendee>(meeting))
                return false;
            DynamicBuffer<CoordinatedMeetingAttendee> party = em.GetBuffer<CoordinatedMeetingAttendee>(meeting, true);
            for (int k = 0; k < party.Length; k++)
                if (m_OutingInCustody.Contains(party[k].m_Attendee))
                    return true;
            return false;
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
