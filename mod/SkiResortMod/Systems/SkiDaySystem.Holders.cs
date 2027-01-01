// SkiDaySystem.Holders - season pass holders plan their own ski days (rules: SkiPassDayRules, notes: EngineNotes/SkiDaySystem.Jobs.md).
// ClaimJob step C looks at the pass households, one slice per pass, from 05:00 to 11:00. Who is free and in time becomes a row in m_Plans.
// HandPlans, one pass later on the main thread, checks once more, gives the person the game's own Leisure and TripNeeded through
// EndFrameBarrier, and adds the claim. From there a plan is a ski day like any other: one list, one room, one gate.
// Nothing here is saved. The pick is a function of the person and the day, and a person on the way or at the hill is not free.

using System.Diagnostics;
using Colossal.Entities;   // ComponentLookup.TryGetEnabledComponent
using Game;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Events;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using static System.FormattableString;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDaySystem
    {
        /// <summary>One plan on its way from ClaimJob to HandPlans: the claim as it will be, and the game's second leisure deadline.</summary>
        private struct HolderPlan
        {
            public SkiDayClaim Claim;
            public Entity Household;
            public uint SkippingWork;   // Leisure.m_LastPossibleFrameSkippingWork: bedtime
            public byte Redirected, LeavesCar;   // SkiDayPick's, for the counts (BookPlan)
            public byte BusCar;                  // he drives to the Ski Bus and needs a car of the household
        }

        /// <summary>A holder who needs a car of the household. ClaimJob puts it in the game's reserve queue in the pass that adds the Leisure: earlier,
        /// and CitizenBehaviorSystem would give the car back to a person without one (ReleaseCar).</summary>
        private struct HolderCar
        {
            public Entity Citizen, Household;
        }

        /// <summary>One area's plans of one day (05:00 to 05:00). Picked = NotFree + NoTrip + NoRoom + Sent.</summary>
        private struct HolderDay
        {
            public int Picked, NotFree, NoTrip, NoRoom, Sent, Dropped, Arrived;
            public int GateHolders, GateDestination;   // people the gate let in on a season pass, and tourists on a destination pass
            public double Share;   // the share at the last pass with plans, after the room
        }

        /// <summary>An area's holders and their plans, memory only. The counts since a load say so in the line.</summary>
        private sealed class HolderDays
        {
            public int Day = SkiDayRules.NoMonth;
            public bool SinceLoad = true;
            public HolderDay Today, Last;
            public double People = -1.0, Homes = -1.0;   // counted over one round of slices, -1 = not yet
            public double RoundPeople, RoundHomes;
            public int RoundTurns, SeenHolders, SeenDestination;   // the gate's counts at the last pass (SkiLiftTicketSystem.PassVisitsOf)
        }

        private EndFrameBarrier m_EndFrameBarrier;
        private EntityQuery m_HolderQuery, m_FreeQuery;
        private EntityQueryMask m_FreeMask;   // a citizen the game leaves free: no leisure, no trip, no errand, not ill
        private ComponentTypeHandle<SkiSeasonPass> m_HolderPassType;
        private ComponentLookup<Game.Events.InDanger> m_DangerLookup;
        private NativeList<HolderPlan> m_Plans;
        private NativeList<HolderCar> m_PlanCars;
        private NativeParallelHashSet<Entity> m_HolderSent;   // the holders sent today, by their plan or their own leisure time. Memory only
        private int m_HolderSentDay = SkiDayRules.NoMonth;
        private int m_HolderLookedMax, m_HolderHanded;   // the [cost] line: most people looked at in one pass, plans handed over since the load
        private double m_HolderHandMaxMs;

        private void CreateHolders()
        {
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_HolderQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiSeasonPass>(), ComponentType.ReadOnly<HouseholdCitizen>(), ComponentType.ReadOnly<UpdateFrame>() },
                None = new[]
                {
                    ComponentType.ReadOnly<TouristHousehold>(), ComponentType.ReadOnly<MovingAway>(),
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                },
            });
            // m_CandidateQuery without the Leisure, plus the riders of a lift or a park ride (CitizenBehaviorSystem leaves those alone too)
            m_FreeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<TripNeeded>(), ComponentType.ReadOnly<CurrentBuilding>(),
                    ComponentType.ReadOnly<HouseholdMember>(), ComponentType.ReadOnly<UpdateFrame>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Leisure>(), ComponentType.ReadOnly<TravelPurpose>(), ComponentType.ReadOnly<Game.Pathfind.PathInformation>(),
                    ComponentType.ReadOnly<Game.Common.Target>(), ComponentType.ReadOnly<Game.Companies.ResourceBuyer>(), ComponentType.ReadOnly<AttendingMeeting>(),
                    ComponentType.ReadOnly<HealthProblem>(), ComponentType.ReadOnly<EngagedInActivity>(), ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            m_FreeMask = m_FreeQuery.GetEntityQueryMask();
            m_HolderPassType = GetComponentTypeHandle<SkiSeasonPass>(isReadOnly: true);
            m_DangerLookup = GetComponentLookup<Game.Events.InDanger>(isReadOnly: true);
            m_Plans = new NativeList<HolderPlan>(16, Allocator.Persistent);
            m_PlanCars = new NativeList<HolderCar>(16, Allocator.Persistent);
            m_HolderSent = new NativeParallelHashSet<Entity>(256, Allocator.Persistent);
        }

        private void DestroyHolders()
        {
            if (m_Plans.IsCreated) m_Plans.Dispose();
            if (m_PlanCars.IsCreated) m_PlanCars.Dispose();
            if (m_HolderSent.IsCreated) m_HolderSent.Dispose();
        }

        /// <summary>A load: a plan not handed over yet is dropped. Its person is still picked and is asked again.</summary>
        private void ResetHolders()
        {
            m_Plans.Clear();
            m_PlanCars.Clear();
            m_HolderSent.Clear();
            m_HolderSentDay = SkiDayRules.NoMonth;
            m_HolderLookedMax = m_HolderHanded = 0;
            m_HolderHandMaxMs = 0.0;
        }

        /// <summary>The slice of the pass households the pass at <paramref name="frame"/> looks at, -1 = none (the hour, or the idle turn).</summary>
        private int HolderTurn(uint frame)
        {
            if (!SkiPassDayRules.CountHours(m_PassClock * 24.0))
                return -1;
            int turn = SkiPassDayRules.TurnOf(frame, m_LeisureInterval);
            return turn < SkiPassDayRules.Slices ? turn : -1;
        }

        /// <summary>Main thread, the pass is complete, before ApplyPass books it. Each plan of that pass: is the person still free (a component test,
        /// no wait for a job)? Then the Leisure and the trip through EndFrameBarrier, as CitizenBehaviorSystem gives them, and the claim. The
        /// pass's counts get what was handed over, so the month books it like any other guest.</summary>
        private void HandPlans()
        {
            m_PlanCars.Clear();
            if (m_Plans.Length == 0)
                return;
            long t0 = Stopwatch.GetTimestamp();
            uint now = m_Simulation.frameIndex;
            bool late = !m_PassInFlight || now - m_PassFrame > 2u * (uint)m_LeisureInterval;   // the system stood still: the plans are old
            EntityCommandBuffer commands = default;
            bool open = false;
            for (int i = 0; i < m_Plans.Length; i++)
            {
                HolderPlan plan = m_Plans[i];
                SkiDayClaim c = plan.Claim;
                bool known = m_AreaOfSign.TryGetValue(c.Sign, out int a) && a < m_ClaimOut.Length;
                ClaimOut co = known ? m_ClaimOut[a] : default;
                if (late || !known || !EntityManager.Exists(c.Lodge) || EntityManager.HasComponent<Deleted>(c.Lodge) ||
                    !EntityManager.Exists(c.Citizen) || !m_FreeMask.MatchesIgnoreFilter(c.Citizen) || !EntityManager.Exists(plan.Household) ||
                    EntityManager.HasComponent<Deleted>(plan.Household) || EntityManager.HasComponent<MovingAway>(plan.Household))
                {
                    m_HolderSent.Remove(c.Citizen);   // asked again until the end of the plans
                    if (c.Bus != 0)
                        BusPlanDropped(c.Citizen, plan.Household);
                    if (known && c.Planned != 0)
                    {
                        co.HolderDropped++;
                        m_ClaimOut[a] = co;
                    }
                    continue;
                }
                if (!open)
                {
                    commands = m_EndFrameBarrier.CreateCommandBuffer();
                    open = true;
                }
                commands.AddComponent(c.Citizen, new Leisure
                {
                    m_TargetAgent = c.Lodge, m_LastPossibleFrame = c.Deadline, m_LastPossibleFrameSkippingWork = plan.SkippingWork,
                });
                commands.AppendToBuffer(c.Citizen, new TripNeeded { m_TargetAgent = c.Lodge, m_Purpose = Game.Citizens.Purpose.Leisure, m_Priority = 128 });
                if (c.Bus != 0)
                {
                    m_BusClaims++;
                    m_BusNew.Add(c.Lodge, BusGuestsRevision + 1);   // the revision that ReadBusClaims raises after this
                    if (c.BusCar == (byte)CarGuest.Chooses)
                        m_ChoseBus[c.Citizen] = m_PassDay;
                }
                c.ClaimFrame = now;   // ResolveJob leaves a claim of its own frame alone: the buffer has not played back yet
                m_Claims.Add(c);
                if (c.CarEnqueued != 0 || plan.BusCar != 0)
                    m_PlanCars.Add(new HolderCar { Citizen = c.Citizen, Household = plan.Household });
                BookPlan(ref co, a, plan);
                m_ClaimOut[a] = co;
                m_HolderHanded++;
            }
            m_Plans.Clear();
            m_HolderHandMaxMs = System.Math.Max(m_HolderHandMaxMs, SkiFrameCost.Ms(t0));
        }

        /// <summary>The counts ClaimJob keeps for a guest it sends itself (Candidate's end), for a plan that was handed over. Not the pool: that one
        /// is the game's leisure decisions.</summary>
        private void BookPlan(ref ClaimOut co, int a, in HolderPlan plan)
        {
            SkiDayClaim c = plan.Claim;
            if (c.Planned != 0)
            {
                co.HolderPicked++;
                co.HolderSent++;
            }
            co.Sent++;
            co.SentTourists += c.Kind == (byte)SkiDayRules.GuestKind.Tourist ? 1 : 0;
            if (c.Class == (byte)SkiDayRules.TravelClass.Walk)
                co.SentWalk++;
            else if (c.Class == (byte)SkiDayRules.TravelClass.Car)
                co.SentCar++;
            else
                co.SentNoCar++;
            if (c.Line != 0)
                co.SentLine++;
            if (c.Bus != BusLeg.None)
                co.SentBus++;
            co.ParkingRedirected += plan.Redirected;
            co.ParkingRides += plan.LeavesCar;
            if (c.CarEnqueued != 0)
                co.CarsEnqueued++;
            int band = a * CM.Count + CM.SentBand + c.Class * SkiDayRules.DistanceBands + SkiDayRules.DistanceBand(c.DistanceM);
            if (band >= 0 && band < m_ClaimMeasure.Length)
                m_ClaimMeasure[band]++;
            if (co.HasFirst != 0)
                return;
            co.HasFirst = 1;
            co.FirstClass = c.Class;
            co.FirstKind = c.Kind;
            co.FirstChance = 1.0;
            co.FirstDistM = c.DistanceM;
            co.FirstLodge = c.Lodge;
        }

        /// <summary>ApplyPass, once per area: the holders counted over one round of slices, today's plans, and the `SkiDays [holders]` line of a day
        /// that ended (05:00, as the learned trip times).</summary>
        private void HolderPass(AreaMemory mem, int a, Entity sign, in ClaimOut co, in ResolveOut ro)
        {
            HolderDays h = mem.Holders;
            double hour = m_PassClock * 24.0;
            int day = SkiDayRules.LearnDayKey(m_PassDay, hour);
            if (h.Day == SkiDayRules.NoMonth)
                h.Day = day;
            else if (day > h.Day)
            {
                HolderLine(h, sign);
                h.Last = h.Today;
                h.Today = default;
                h.SinceLoad = false;
                h.Day = day;
            }
            if (SkiPassDayRules.CountHours(hour))
            {
                int turn = SkiPassDayRules.TurnOf(m_PassFrame, m_LeisureInterval);
                if (turn == 0)
                {
                    h.RoundPeople = h.RoundHomes = 0.0;
                    h.RoundTurns = 0;
                }
                h.RoundPeople += co.HolderPeople;
                h.RoundHomes += co.HolderHomes;
                h.RoundTurns++;
                if (turn == SkiPassDayRules.Turns - 1 && h.RoundTurns == SkiPassDayRules.Turns)
                {
                    h.People = h.RoundPeople;
                    h.Homes = h.RoundHomes;
                }
            }
            AreaJob aj = m_Areas[a];
            if (SkiPassDayRules.PlanHours(hour) && co.State == (byte)SkiDayRules.AreaState.Open)
                h.Today.Share = SkiPassDayRules.Capped(aj.HolderShare, h.People, co.CapacityCarless);
            aj.HolderPeople = h.People;
            m_Areas[a] = aj;

            h.Today.Picked += co.HolderPicked;
            h.Today.NotFree += co.HolderNotFree;
            h.Today.NoTrip += co.HolderNoTrip;
            h.Today.NoRoom += co.HolderNoRoom;
            h.Today.Sent += co.HolderSent;
            h.Today.Dropped += co.HolderDropped;
            h.Today.Arrived += ro.ArrivedPlanned;
            (int holders, int destination) = m_Ticket.PassVisitsOf(sign);
            h.Today.GateHolders += holders - h.SeenHolders;
            h.Today.GateDestination += destination - h.SeenDestination;
            h.SeenHolders = holders;
            h.SeenDestination = destination;
        }

        private void HolderLine(HolderDays h, Entity sign)
        {
            HolderDay d = h.Today;
            if (h.People <= 0.0 && d.Picked == 0 && d.GateHolders == 0 && d.GateDestination == 0)
                return;
            Mod.Log.Info(Invariant($"SkiDays [holders] ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                         Invariant($": yesterday{(h.SinceLoad ? " since the load" : "")}, {System.Math.Max(0.0, h.People):F0} people in {System.Math.Max(0.0, h.Homes):F0} ") +
                         Invariant($"households with a pass, {d.Share:P0} of them a day at the last look; picked {d.Picked}: not free {d.NotFree}, ") +
                         Invariant($"no trip in time {d.NoTrip}, no room {d.NoRoom}, sent {d.Sent} (arrived {d.Arrived}, {d.Dropped} asked again after ") +
                         Invariant($"the hand-over found them busy); at the gate {d.GateHolders} season pass holders and {d.GateDestination} tourists on a destination pass"));
        }

        /// <summary>The [cost] line's part.</summary>
        private string HolderCostText() =>
            Invariant($"pass holders: at most {m_HolderLookedMax} people looked at in one pass, {m_HolderHanded} plans handed over since the load, ") +
            Invariant($"the hand-over at most {m_HolderHandMaxMs:F3} ms; ");

        private partial struct ClaimJob
        {
            /// <summary>A household's pass: its price and, unless it is a 1.0.3 one, the area that sold it.</summary>
            private struct HeldPass
            {
                public bool HasArea, SellerGone;
                public SkiSeasonPassArea Area;
                public int Price;
            }

            private HeldPass PassOf(Entity household, in SkiSeasonPass pass)
            {
                var held = new HeldPass { Price = pass.m_PricePaid };
                held.HasArea = SeasonPassAreas.TryGetComponent(household, out held.Area);
                held.SellerGone = held.HasArea && !Exists.Exists(held.Area.m_Sign);
                return held;
            }

            /// <summary>Where the household's pass is good (SkiPassPlanRules.PassValidAt).</summary>
            private static bool ValidAt(in AreaJob aj, in HeldPass held)
                => SkiPassPlanRules.PassValidAt(held.HasArea, held.Area.m_Flags, held.HasArea && held.Area.m_Sign == aj.Sign, held.SellerGone,
                                                aj.OnDefault != 0, aj.PriceLocked != 0, held.Price, aj.PassEarly);

            /// <summary>The person plans a day at area <paramref name="a"/> today (SkiPassDayRules.Plans).</summary>
            private bool PlansAt(int a, double roll, in HeldPass held)
            {
                AreaJob aj = Areas[a];
                return Knobs.LocalsPct > 0 &&
                       SkiPassDayRules.Plans(ValidAt(aj, held), (SkiDayRules.AreaState)Out[a].State, aj.LiftPeople, roll,
                                             SkiPassDayRules.Capped(aj.HolderShare, aj.HolderPeople, Out[a].CapacityCarless));
            }

            /// <summary>The holders have not taken their part of the area's room yet (SkiPassDayRules.HolderRoom). The plans of this pass count from
            /// the next one on.</summary>
            private bool HolderRoom(int a) => SkiPassDayRules.HolderRoom(Areas[a].HoldersSent, Out[a].CapacityCarless);

            /// <summary>The first area this person plans a day at, -1 = no plan today.</summary>
            private int FirstPlan(int areaCount, double roll, in HeldPass held)
            {
                for (int a = 0; a < areaCount; a++)
                {
                    if (PlansAt(a, roll, held))
                        return a;
                }
                return -1;
            }

            /// <summary>Step C: one slice of the pass households (HolderTurn). It counts the holders per area, and from 05:00 on it asks the picked ones
            /// whose hour has come. A pass that is good at two areas counts its people in full at each: they all may prefer the same one, and the room of
            /// each must hold them (SkiPassDayRules.Capped). Its household counts half at each, for the log.</summary>
            private void StepC(int areaCount, NativeArray<int> active, NativeArray<SkiDayWays> ways, NativeParallelHashMap<Entity, int> promised)
            {
                double hour = TimeOfDay * 24.0;
                bool asks = SkiPassDayRules.PlanHours(hour) && LiveKnown != 0;
                for (int c = 0; c < HolderChunks.Length; c++)
                {
                    ArchetypeChunk chunk = HolderChunks[c];
                    if (chunk.GetSharedComponent(UpdateFrameType).m_Index != (uint)Turn)
                        continue;
                    NativeArray<Entity> homes = chunk.GetNativeArray(EntityType);
                    NativeArray<SkiSeasonPass> passes = chunk.GetNativeArray(ref HolderPassType);
                    for (int i = 0; i < homes.Length; i++)
                    {
                        Entity hh = homes[i];
                        if (SkiMoneyRules.PassStandingOf(true, passes[i].m_SeasonKey, passes[i].m_Flags, SeasonKey) != SkiMoneyRules.PassStanding.Holder ||
                            !HouseholdCitizens.TryGetBuffer(hh, out DynamicBuffer<HouseholdCitizen> people))
                            continue;
                        bool byBus = asks && TakesBus(hh);   // step D asks them, but for those whom the bus cannot take
                        HeldPass held = PassOf(hh, passes[i]);
                        int good = 0;
                        for (int a = 0; a < areaCount; a++)
                            good += ValidAt(Areas[a], held) ? 1 : 0;
                        if (good == 0)
                            continue;
                        for (int a = 0; a < areaCount; a++)
                        {
                            if (!ValidAt(Areas[a], held))
                                continue;
                            ClaimOut co = Out[a];
                            co.HolderHomes += 1.0 / good;
                            co.HolderPeople += people.Length;
                            Out[a] = co;
                        }
                        PassStats[Stat.HoldersLooked] += people.Length;
                        for (int k = 0; asks && k < people.Length; k++)
                        {
                            if (byBus && !(BusSeen.TryGetValue(people[k].m_Citizen, out BusSeen seen) && SkiBusPlanRules.CannotRide(seen.Answer)))
                                continue;
                            if (Claims.Length + Plans.Length >= Tuning.ClaimsCap)
                            {
                                PassStats[Stat.CapReached] = 1;
                                return;
                            }
                            Ask(areaCount, hour, active, ways, promised, hh, people[k].m_Citizen, held);
                        }
                    }
                }
            }

            /// <summary>One person of a pass household. Picked today, not sent yet, and past the hour of the plan: free, in time and with room gives a
            /// plan. Whoever is not free yet is asked again. The last look before EndHour books the reason why not.</summary>
            private void Ask(int areaCount, double hour, NativeArray<int> active, NativeArray<SkiDayWays> ways, NativeParallelHashMap<Entity, int> promised,
                             Entity hh, Entity e, in HeldPass held)
            {
                if (!EntityLookup.Exists(e))
                    return;
                EntityStorageInfo at = EntityLookup[e];
                ArchetypeChunk chunk = at.Chunk;
                if (!chunk.Has(ref CitizenType) || !chunk.Has(ref TripType))
                    return;
                Citizen citizen = chunk.GetNativeArray(ref CitizenType)[at.IndexInChunk];
                ulong person = SkiPassDayRules.PersonKey(citizen.m_PseudoRandom, citizen.m_BirthDay);
                double roll = SkiPassDayRules.DayRoll(person, DayKey);
                int first = FirstPlan(areaCount, roll, held);
                if (first < 0 || HolderSent.Contains(e) || HomeGoesByStation(hh))
                    return;
                bool isWorker = Workers.TryGetComponent(e, out Worker worker);
                bool isStudent = Students.TryGetComponent(e, out Game.Citizens.Student student);
                float2 sleep = CitizenBehaviorSystem.GetSleepTime(e, citizen, ref Economy, isWorker, worker, isStudent, student);
                double depart = SkiPassDayRules.DepartHour(SkiPassDayRules.HourRoll(person, DayKey), sleep.y * 24.0);
                if (!SkiPassDayRules.Due(hour, depart))
                    return;
                HolderAnswer answer = HolderAnswer.NotFree;
                Entity home = chunk.Has(ref CurrentBuildingType) ? chunk.GetNativeArray(ref CurrentBuildingType)[at.IndexInChunk].m_CurrentBuilding : Entity.Null;
                int trips = chunk.GetBufferAccessor(ref TripType)[at.IndexInChunk].Length;
                // CitizenBehaviorSystem must not handle this person around the frame of the hand-over. Until another look he counts as not free.
                if (FreeMask.MatchesIgnoreFilter(chunk) &&
                    SkiPassDayRules.ClearOfBehavior(chunk.GetSharedComponent(UpdateFrameType).m_Index, Now + (uint)LeisureInterval, BehaviorInterval, BehaviorOffset) &&
                    WhyNotFree(hh, e, citizen, home, trips, isWorker, worker, isStudent, student, false, default) == BusAnswer.Planned)
                {
                    float duty = isWorker ? WorkerSystem.GetTimeToWork(citizen, worker, ref Economy, true).x
                        : isStudent ? StudentSystem.GetTimeToStudy(citizen, student, ref Economy).x : float.NaN;
                    uint deadline = OwnDeadline(e, citizen, SkiPassDayRules.LeisureDeadline(Now, TimeOfDay, sleep.x, duty));
                    uint bedtime = SkiPassDayRules.LeisureDeadline(Now, TimeOfDay, sleep.x, float.NaN);
                    answer = PlanTrip(areaCount, active, ways, promised, hh, e, citizen, home, roll, deadline, bedtime, held);
                }
                if (answer == HolderAnswer.Sent || !SkiPassDayRules.LastLook(hour, SkiPassDayRules.StepHours(LeisureInterval)))
                    return;   // HandPlans books a plan
                ClaimOut co = Out[first];
                co.HolderPicked++;
                if (answer == HolderAnswer.NotFree)
                    co.HolderNotFree++;
                else if (answer == HolderAnswer.NoTrip)
                    co.HolderNoTrip++;
                else
                    co.HolderNoRoom++;
                Out[first] = co;
            }

            /// <summary>The person is at home with nothing to do. These are the tests by which CitizenBehaviorSystem takes a Leisure away again (moving
            /// away, ill, a meeting, work or school, sleep, shopping: 1.7.0f1 :751-934), so a plan given here stands at its next visit. Planned = he
            /// is free. A tourist's home is his hotel, as in Candidate.</summary>
            private BusAnswer WhyNotFree(Entity hh, Entity e, Citizen citizen, Entity home, int trips, bool isWorker, Worker worker, bool isStudent,
                                         Game.Citizens.Student student, bool tourist, in TouristHousehold th)
            {
                var facts = new SkiDayRules.CitizenFacts
                {
                    HasLeisure = true, LeisureTargetNull = true,   // the plan gives it (FreeMask: the person has none)
                    TripCount = trips,
                    HasCurrentBuilding = home != Entity.Null,
                    HouseholdTourist = tourist,
                    HouseholdLodgingSeeker = tourist && LodgingSeekers.HasComponent(hh),
                    HouseholdOnOuting = tourist && AttendingEvents.TryGetComponent(hh, out AttendingEvent ev) && ev.IsActive(EntityLookup, Deleteds),
                    HouseholdCommuter = CommuterHouseholds.HasComponent(hh) || (citizen.m_State & CitizenFlags.Commuter) != 0 ||
                                        (Households.TryGetComponent(hh, out Household household) && (household.m_Flags & HouseholdFlags.Commuter) != 0),
                    HouseholdHomeless = HomelessHouseholds.HasComponent(hh),
                    HouseholdMovingAway = MovingAways.HasComponent(hh),
                    AtHome = tourist ? th.m_Hotel != Entity.Null && LodgingProviders.HasComponent(th.m_Hotel) && PropertyRenters.TryGetComponent(th.m_Hotel, out PropertyRenter hotel) && hotel.m_Property == home
                        : PropertyRenters.TryGetComponent(hh, out PropertyRenter rent) && rent.m_Property == home,
                };
                if (CitizenBehaviorSystem.IsSleepTime(e, citizen, ref Economy, TimeOfDay, isWorker, worker, isStudent, student))
                    return BusAnswer.Asleep;
                SkiDayRules.Reject reject = SkiDayRules.CheckCitizen(facts, out _);
                if (reject != SkiDayRules.Reject.None)
                    return trips > 0 || facts.HouseholdOnOuting ? BusAnswer.Busy : BusAnswer.Away;
                if (Dangers.TryGetComponent(home, out Game.Events.InDanger danger) && danger.m_Flags != 0)
                    return BusAnswer.Busy;   // told to stay inside or to leave the house
                CitizenAge age = citizen.GetAge();
                if ((age == CitizenAge.Adult || age == CitizenAge.Elderly) && HouseholdNeeds.TryGetComponent(hh, out HouseholdNeed need) &&
                    need.m_Resource != Resource.NoResource)
                    return BusAnswer.Busy;   // shops first
                return OnDuty(citizen, isWorker, worker, isStudent, student) ? BusAnswer.Duty : BusAnswer.Planned;
            }

            /// <summary>Work or school now.</summary>
            private bool OnDuty(Citizen citizen, bool isWorker, Worker worker, bool isStudent, Game.Citizens.Student student)
            {
                int population = Populations.TryGetComponent(PopulationEntity, out Game.City.Population p) ? p.m_Population : 0;
                return isWorker && !WorkerSystem.IsTodayOffDay(citizen, ref Economy, Now, TimeData, population) && WorkerSystem.IsTimeToWork(citizen, worker, ref Economy, TimeOfDay) ||
                       isStudent && StudentSystem.IsTimeToStudy(citizen, student, ref Economy, TimeOfDay, Now, TimeData, population);
            }

            /// <summary>The trip of a free holder: the same target, parking, room and time checks as for a guest who decides by himself
            /// (SkiDayTargets.Pick), at the areas he plans for. With two the better one wins (SkiDayRules.Chance).</summary>
            private HolderAnswer PlanTrip(int areaCount, NativeArray<int> active, NativeArray<SkiDayWays> ways, NativeParallelHashMap<Entity, int> promised,
                                          Entity hh, Entity e, Citizen citizen, Entity home, double roll, uint ownDeadline, uint bedtime,
                                          in HeldPass held)
            {
                if (!Transforms.TryGetComponent(home, out Game.Objects.Transform originT))
                    return HolderAnswer.NoTrip;
                float2 origin = originT.m_Position.xz;
                bool child = citizen.GetAge() == CitizenAge.Child;
                CarFacts(e, hh, child, promised, out bool holdsParkedCar, out bool householdFreeCar);

                HolderAnswer answer = HolderAnswer.NoTrip;
                int bestA = -1, bestAttraction = 0;
                double bestP = 0.0;
                EntityRef bestSign = default;
                SkiDayPick best = default;
                for (int a = 0; a < areaCount; a++)
                {
                    if (!PlansAt(a, roll, held))
                        continue;
                    ClaimOut co = Out[a];
                    if (co.State != (byte)SkiDayRules.AreaState.Open || !HolderRoom(a))
                    {
                        answer = HolderAnswer.NoRoom;   // PlansAt lets only Full through besides Open
                        continue;
                    }
                    AreaJob aj = Areas[a];
                    int here = active[a] + aj.BeforeLoad;   // the residents from before a load take room too
                    bool room = SkiDayRules.HasRoom(here, co.CapacityCarless);
                    SkiDayPick pick = TargetsOf(aj, origin, holdsParkedCar || householdFreeCar).Pick(new SkiDayGuest
                    {
                        Child = child, HoldsCar = holdsParkedCar, FreeCar = householdFreeCar, LineRule = LineTrustOn != 0, ReachKm = Knobs.ReachKm,
                        Room = room, RoomByCar = SkiDayRules.HasRoom(here, co.CapacityPeople),
                        Now = Now, OwnDeadline = ownDeadline, ClosingFrame = co.ClosingFrame, StayHours = TripKnobs.StayHours,
                    }, ways[a]);
                    if (pick.Target < 0 || !pick.Fits)
                    {
                        if (!room || pick.NoSpace)
                            answer = HolderAnswer.NoRoom;
                        continue;
                    }
                    double p = SkiDayRules.Chance(SkiDayRules.GuestKind.Resident, aj.Attraction, pick.DistanceM / 1000.0, aj.OpenShare, aj.Powder, aj.Ticket,
                                                  co.PriceTolerance, aj.SchoolFactor, pick.Trust, Knobs, true, aj.GroomFactor, aj.Worth, aj.Worth);
                    if (!SkiDayRules.IsBetter(p, pick.DistanceM, aj.SignRef, aj.Attraction, bestP, best.DistanceM, bestSign, bestAttraction))
                        continue;
                    bestA = a;
                    bestP = p;
                    bestSign = aj.SignRef;
                    bestAttraction = aj.Attraction;
                    best = pick;
                }
                if (bestA < 0 || best.Target >= Lodges.Length)
                    return answer;

                int li = best.Target;
                bool car = best.Class == SkiDayRules.TravelClass.Car;
                SkiDayClaim byBus = default;
                bool parks = (car || best.LeavesCar) && ParksAtStation(bestA, hh, e, home, origin, best.DistanceM, holdsParkedCar, best.LeavesCar, ownDeadline, false, default, out byBus);
                if (car && !parks && li < LodgePool.Length && LodgePool[li] >= 0 && LodgePool[li] < PoolRoom.Length)
                    PoolRoom[LodgePool[li]] = PoolRoom[LodgePool[li]] - 1;
                bool enqueue = car && !holdsParkedCar;
                if (enqueue || parks && !holdsParkedCar)
                    Promise(promised, hh);
                active[bestA]++;
                HolderSent.Add(e);
                FoundAWay(e);
                GoesOwnWay(hh);
                if (parks)
                {
                    byBus.Planned = 1;
                    Plans.Add(new HolderPlan { Household = hh, SkippingWork = byBus.Deadline, Claim = byBus, BusCar = (byte)(holdsParkedCar ? 0 : 1) });
                    return HolderAnswer.Sent;
                }
                ClaimOut won = Out[bestA];
                uint deadline = SkiDayRules.ClaimDeadline(ownDeadline, won.ClosingFrame);
                Plans.Add(new HolderPlan
                {
                    Household = hh,
                    SkippingWork = bedtime,
                    Redirected = (byte)(best.Redirected ? 1 : 0),
                    LeavesCar = (byte)(best.LeavesCar ? 1 : 0),
                    Claim = new SkiDayClaim
                    {
                        Citizen = e,
                        Lodge = Lodges[li].Lodge,
                        Sign = Areas[bestA].Sign,
                        Origin = home,
                        ClaimFrame = Now,
                        Deadline = deadline,
                        DistanceM = best.DistanceM,
                        Class = (byte)best.Class,
                        Kind = (byte)SkiDayRules.GuestKind.Resident,
                        CarEnqueued = (byte)(enqueue ? 1 : 0),
                        ClaimMinute = (ushort)SkiDayTiming.MinuteOfDay(TimeOfDay),
                        ClosestM = float.PositiveInfinity,
                        LodgeXz = li < Sites.Length && Sites[li].HasPosition != 0 ? Sites[li].Xz : new float2(float.NaN, float.NaN),
                        Flags = deadline == won.ClosingFrame ? ClaimFlag.DeadlineIsClosing : (byte)0,
                        RemoveWhy = 255,
                        MoveReason = 255,
                        ExitAt = 255,
                        Line = (byte)(best.Line ? 1 : 0),
                        FirstStopM = float.NaN,
                        Fare = -1,
                        Planned = 1,
                    },
                });
                return HolderAnswer.Sent;
            }

            /// <summary>One more car of this household is spoken for in this pass.</summary>
            private static void Promise(NativeParallelHashMap<Entity, int> promised, Entity hh)
            {
                promised.TryGetValue(hh, out int n);
                promised[hh] = n + 1;
            }

            /// <summary>The car a person can use: one parked and kept by him, or a free one of the household (HouseholdBehaviorSystem.GetFreeCar's test).
            /// The skip rules are the reserve job's (CitizenBehaviorSystem.cs:67, 1.6.2 :68): no child, nobody whose bicycle is away.</summary>
            private void CarFacts(Entity e, Entity hh, bool child, NativeParallelHashMap<Entity, int> promised, out bool holdsParkedCar, out bool householdFreeCar)
            {
                bool keeper = CarKeepers.TryGetEnabledComponent(e, out CarKeeper k);
                holdsParkedCar = keeper && k.m_Car != Entity.Null && ParkedCars.HasComponent(k.m_Car);
                bool bikeAway = BicycleOwners.TryGetEnabledComponent(e, out BicycleOwner bo) &&
                                PersonalCars.TryGetComponent(bo.m_Bicycle, out Game.Vehicles.PersonalCar bike) &&
                                (bike.m_State & Game.Vehicles.PersonalCarFlags.HomeTarget) == 0;
                householdFreeCar = false;
                if (!keeper && !child && !bikeAway)
                {
                    promised.TryGetValue(hh, out int already);
                    householdFreeCar = FreeCars(hh) - already > 0;
                }
            }
        }
    }
}
