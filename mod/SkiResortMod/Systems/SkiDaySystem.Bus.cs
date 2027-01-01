// SkiDaySystem.Bus - who takes the Ski Bus this morning (rules: SkiBusPlanRules, notes: EngineNotes/SkiCoachSystem.md).
// BusHomesJob finds the homes and hotels within the walk of each stop. ClaimJob step D looks at one slice of them per pass and asks each
// household once a day. From farther away, one person of a household drives to a Ski Bus Station (park and ride, SkiBusParkRules): out of the homes
// that cannot drive to the hill or choose the bus (step D), and out of the drivers whom steps B and C send to the hill (ParksAtStation).
// Who goes becomes a plan like a pass holder's (HandPlans): the game's own Leisure and trip, aimed at the stop.
// The claim is on the way to the stop (Bus 1) until SkiRiderSystem lets the guest off at the hill. Then it aims at the lodge (Bus 2), and from
// there it is a ski day like any other: counted, paid and in the room of the day at the lodge, once.
// Nothing here is saved.

using System.Collections.Generic;
using System.Text;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using static System.FormattableString;
using Offer = SkiResortMod.Systems.SkiBusPlanRules.Offer;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDaySystem
    {
        /// <summary>A stop and its next run, from SkiCoachSystem every tick.</summary>
        internal struct BusStop
        {
            public Entity Stop, Sign;
            public Entity Home;        // the stop whose buses serve it, itself with its own. Their seats are one pool
            public float2 Xz, EndXz;   // EndXz: where the coach stops at the hill
            public Offer Offer;        // the next run
            public Offer Passing;      // a bus that left the home before and still comes by. Runs false: none
            public double Closes;      // the lifts, hours on the clock
            public bool DayRuns;       // its bus has runs on this day, at any hour. Runs is false at night and after the last run
            public BusLook Look;       // out: the people of this pass
            public int Walkers;        // the Wanting of all stops of this bus at the last look at each home. Below 0: not all homes were looked at yet
            public int First;          // the same with those who cannot drive to the hill
            public int Kept;           // First and everybody who may want a seat later today. Below 0: not known yet, and nobody may choose the bus
            public int AnyTime;        // as Kept, with those who can reach only a later run
            public int Guests, BusSeats;   // SkiBusParkRules.Open
            public int CanTake;        // at the home: how many people its buses may still take today
            public int PlacesKept;     // places at the hill for everybody who may still come by a bus of this ski area (SkiBusParkRules.Places). Below 0: not known yet
            public int Chose;          // seats of the people who chose the bus
            public byte Parks;         // a Ski Bus Station in town with parking spaces near it, on a day with a bus
            public double Slow;        // of a station, for how slow a way there by car people set out (SkiBusParkRules.LearnDrive)
            public byte Full;          // for cars (SkiBusParkRules.IsFull)
            public byte KeepsSeats;    // a stop of this ski area has Parks: who may want a seat later counts
            public int Cars;           // people who may still set out by car (SkiBusParkRules.Room)
            public int CarsFirst, CarsKept, CarsChose;   // as First, Kept and Chose, for the parking spaces of this station
            public float OnM;          // at a station: from the street on to its farthest bay (SkiBusStationPlan.OnM). Nobody knows yet in which one his bus will be

            public readonly bool Runs => Offer.Runs || Passing.Runs;

            /// <summary>The run for this many people who walk so long: the bus that comes by when they can catch it, else the next one. <paramref name="spare"/>: SkiBusPlanRules.Offer.Spare.</summary>
            public readonly Offer For(int people, double hour, double walk, double spare)
            {
                Offer run = Passing.Runs && Passing.Seats >= people && hour + walk + spare <= Passing.Latest ? Passing : Offer;
                run.Spare = spare;
                return run;
            }
        }

        /// <summary>The people of one stop who want a ride, in one slice of homes at its last look.</summary>
        internal struct BusLook
        {
            public bool Known;         // a bus was still to come
            public bool Blind;         // the wish of somebody could not be told
            public int Asking;         // want to go, but later
            public int Wanting, NoWay;            // want to go and have no seat yet: they walk, or cannot drive to the hill
            public int WantingLater, NoWayLater;  // not free now, and may still want to take this run
            public int AnyTime, NoWayAnyTime;     // all who are not free now and may want to go later today. Of them, who cannot drive to the hill
        }

        /// <summary>A building with people within the walk of its nearest working stop, or within the drive of a station with parking.</summary>
        private struct BusHome
        {
            public Entity Building, Stop;
            public float2 Xz;
            public float WalkM;
            public float DriveM;   // above 0: they do not walk, one of them drives
        }

        private struct BusSeen
        {
            public Entity Stop;
            public BusAnswer Answer;
            public byte Drives;    // the log has them in its line for the station
        }

        /// <summary>How far a person got who would have to drive to a station. For the log only.</summary>
        private struct CarSeen
        {
            public Entity Station;
            public CarAnswer Answer;
            public byte Chooses;   // the household could drive to the hill and chose the bus today
        }

        /// <summary>A driver whom step B sent to a station itself.</summary>
        private struct NewDriver
        {
            public Entity Citizen, Station;
        }

        /// <summary>A driver to the hill, and what came of the look at the station nearest his home. Parks also keeps the others of his household away.</summary>
        private struct DriverSeen
        {
            public Entity Station;
            public DriverAnswer Answer;
        }

        /// <summary>The homes around a station with parking, at the last search. For the log only.</summary>
        private struct CarHomes
        {
            public Entity Station;
            public int Walkers;         // people within SkiBusParkRules.DriveM who live within the walk of a stop
            public int Found, Asked;    // buildings from where one would have to drive, and those of them that are asked today
            public int People;          // in the asked ones
            public int SentOn;          // buildings that are nearest to this station and go to another one, because it is full
        }

        /// <summary>A guest who got off at the hill: his claim now aims at the lodge.</summary>
        internal struct BusArrival
        {
            public Entity Citizen, Stop, Lodge, Sign;
            public float2 LodgeXz;
            public uint Deadline, RideFrom;
        }

        private struct DriveOut
        {
            public Entity Stop;
            public uint Since;   // the decision at home
            public float Meters;
        }

        /// <summary>One stop's morning, for the log, and what the next day learns from it. Memory only.</summary>
        private sealed class BusMorning
        {
            public int SetOut, AtStop, Boarded, Left, Arrived;   // Left: waited at the stop and walked home
            public int NoSeat;                                   // wanted to go, no bus has had a seat until now
            public int NoSeatWalk;                               // of those, who walks to the stop
            public int Drives;                                   // came to the stop by car, also too late
            public int DrivesLate;                               // of these, who came too late for the bus (SkiBusParkRules.IsLate)
            public double LongestDrive;                          // of these, from the decision to the stop, h
            public bool Ran;                                     // a run looked for people
            public readonly int[] CarsOut = new int[(int)CarGuest.Count];   // of SetOut: with a car, by CarGuest
            public readonly int[] CarsUp = new int[(int)CarGuest.Count];    // of those, who is at the hill with the car parked near the station
            public readonly HashSet<Entity> Missed = new HashSet<Entity>();   // came to the stop when no bus was left for them
            public double CarsFrom = -1.0;                       // the hour from which on the homes around the station were known. -1: not today
            public readonly BusLook[] Looks = new BusLook[SkiBusPlanRules.Turns];   // per slice of homes, at its last look
            public bool Said;
        }

        /// <summary>Passes between two searches for homes (about three hours on the clock).</summary>
        private const int BusHomePasses = 64;

        private readonly List<BusStop> m_BusOffers = new List<BusStop>(2);
        private uint m_BusOffersFrame;
        private readonly NewBusGuests<Entity> m_BusNew = new NewBusGuests<Entity>();
        private readonly HashSet<Entity> m_BusFound = new HashSet<Entity>();   // the stops whose guests of the save have their claims back
        private readonly List<BusArrival> m_BusArrivals = new List<BusArrival>(16);
        private readonly Dictionary<Entity, BusMorning> m_BusMornings = new Dictionary<Entity, BusMorning>(2);
        private readonly List<KeyValuePair<Entity, Entity>> m_BusGuests = new List<KeyValuePair<Entity, Entity>>(64);
        private int m_BusDay = SkiDayRules.NoMonth, m_BusHomesAge = BusHomePasses, m_BusClaims, m_BusTurn;
        private bool m_BusSinceLoad, m_BusUpDue, m_BusStopsKnown;
        private readonly List<Entity> m_BusUpScratch = new List<Entity>();
        private Game.Objects.SearchSystem m_BusObjects;
        private NativeList<BusStop> m_BusStops;
        private NativeList<BusHome> m_BusHomes;
        private NativeParallelHashMap<Entity, Entity> m_BusHomeStop;   // building -> stop
        private NativeParallelHashMap<Entity, BusSeen> m_BusSeen;      // everybody within the walk, at his answer of the day (SkiBusPlanRules.Replaces)
        private NativeParallelHashMap<Entity, CarSeen> m_CarSeen;      // everybody in the homes that are asked by car
        private NativeParallelHashMap<Entity, DriverSeen> m_DriverSeen;   // the drivers of the day
        private NativeParallelHashSet<Entity> m_SkiHomes;              // households that steps B and C, or the save, gave a ski day today: they do not choose the bus
        private readonly Dictionary<Entity, bool> m_FullForCars = new Dictionary<Entity, bool>(2);   // the stations with a day behind them, or full already today
        private readonly Dictionary<Entity, double> m_SlowDrive = new Dictionary<Entity, double>(2);   // per station, SkiBusParkRules.LearnDrive
        private readonly Dictionary<Entity, DriveOut> m_DriveOut = new Dictionary<Entity, DriveOut>(16);   // guests on the way to a station by car
        private readonly ChoseBus<Entity> m_ChoseBus = new ChoseBus<Entity>();
        private readonly Dictionary<Entity, bool> m_CarsToday = new Dictionary<Entity, bool>(2);   // NoteCarsToday
        private NativeList<CarHomes> m_CarHomes;
        private NativeList<NewDriver> m_NewDrivers;                    // out of ClaimJob
        private BufferLookup<Renter> m_RenterLookup;

        /// <summary>Raised when BusGuests changed.</summary>
        internal int BusGuestsRevision { get; private set; }

        /// <summary>The people on the way to a stop, waiting there or in the coach: citizen, stop.</summary>
        internal List<KeyValuePair<Entity, Entity>> BusGuests => m_BusGuests;

        private void CreateBus()
        {
            m_BusObjects = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_BusStops = new NativeList<BusStop>(2, Allocator.Persistent);
            m_BusHomes = new NativeList<BusHome>(64, Allocator.Persistent);
            m_BusHomeStop = new NativeParallelHashMap<Entity, Entity>(64, Allocator.Persistent);
            m_BusSeen = new NativeParallelHashMap<Entity, BusSeen>(256, Allocator.Persistent);
            m_CarSeen = new NativeParallelHashMap<Entity, CarSeen>(256, Allocator.Persistent);
            m_DriverSeen = new NativeParallelHashMap<Entity, DriverSeen>(256, Allocator.Persistent);
            m_SkiHomes = new NativeParallelHashSet<Entity>(256, Allocator.Persistent);
            m_CarHomes = new NativeList<CarHomes>(2, Allocator.Persistent);
            m_NewDrivers = new NativeList<NewDriver>(16, Allocator.Persistent);
            m_RenterLookup = GetBufferLookup<Renter>(isReadOnly: true);
        }

        private void DestroyBus()
        {
            if (m_BusStops.IsCreated) m_BusStops.Dispose();
            if (m_BusHomes.IsCreated) m_BusHomes.Dispose();
            if (m_BusHomeStop.IsCreated) m_BusHomeStop.Dispose();
            if (m_BusSeen.IsCreated) m_BusSeen.Dispose();
            if (m_CarSeen.IsCreated) m_CarSeen.Dispose();
            if (m_DriverSeen.IsCreated) m_DriverSeen.Dispose();
            if (m_SkiHomes.IsCreated) m_SkiHomes.Dispose();
            if (m_CarHomes.IsCreated) m_CarHomes.Dispose();
            if (m_NewDrivers.IsCreated) m_NewDrivers.Dispose();
        }

        private void ResetBus()
        {
            m_BusOffers.Clear();
            m_BusNew.Clear();
            m_BusFound.Clear();
            m_BusArrivals.Clear();
            m_BusMornings.Clear();
            m_BusGuests.Clear();
            m_BusStops.Clear();
            m_BusHomes.Clear();
            m_BusHomeStop.Clear();
            m_BusSeen.Clear();
            m_CarSeen.Clear();
            m_DriverSeen.Clear();
            m_SkiHomes.Clear();
            m_ChoseBus.Clear();
            m_FullForCars.Clear();
            m_CarsToday.Clear();
            m_SlowDrive.Clear();
            m_DriveOut.Clear();
            m_CarHomes.Clear();
            m_NewDrivers.Clear();
            m_BusDay = SkiDayRules.NoMonth;
            m_BusHomesAge = BusHomePasses;
            m_BusClaims = 0;
            m_BusSinceLoad = m_BusUpDue = true;
            m_BusStopsKnown = false;
            BusGuestsRevision++;
        }

        /// <summary>SkiCoachSystem, every tick with a working stop. <paramref name="counted"/>: the BusGuestsRevision that the free seats know.
        /// <paramref name="allKnown"/>: SkiCoachSystem.StopsKnown.</summary>
        internal void SetBusOffers(List<BusStop> offers, int counted, bool allKnown)
        {
            m_BusNew.Counted(counted);
            m_BusStopsKnown = allKnown;
            bool same = offers.Count == m_BusOffers.Count;
            for (int i = 0; same && i < offers.Count; i++)
                same = offers[i].Stop == m_BusOffers[i].Stop && offers[i].DayRuns == m_BusOffers[i].DayRuns;
            if (!same)
                m_BusHomesAge = BusHomePasses;   // a new stop, or its ski area opened or closed: the homes at the next pass
            m_BusOffers.Clear();
            m_BusOffers.AddRange(offers);
            m_BusOffersFrame = m_Simulation.frameIndex;
        }

        /// <summary>People at home who want a run later than now, at the last looks.</summary>
        internal int BusAsking(Entity stop)
        {
            int people = 0;
            if (m_BusMornings.TryGetValue(stop, out BusMorning m))
                foreach (BusLook slice in m.Looks)
                    people += slice.Asking;
            return people;
        }

        /// <summary>For the hub: people brought to the hill today, those of them who drove to the station, and people who wanted to go and found no seat.</summary>
        internal void BusToday(Entity stop, out int arrived, out int byCar, out int noSeat)
        {
            arrived = byCar = noSeat = 0;
            if (!m_BusMornings.TryGetValue(stop, out BusMorning m))
                return;
            arrived = m.Arrived;
            foreach (int people in m.CarsUp)
                byCar += people;
            noSeat = m.NoSeat;
        }

        /// <summary>For the hub: the free parking spaces near a Ski Bus Station in town. -1: no such station, or not counted yet.</summary>
        internal int BusSpaces(Entity stop) => m_Parking != null && m_Parking.TryGetStation(stop, out LodgeParking near) ? math.max(0, near.CarSpaces - near.Parked) : -1;

        /// <summary>Do people come to this station by car today? One answer for the whole day, so the hours on its board do not jump (NoteCarsToday). False: not known yet, or no station.</summary>
        internal bool TryCarsToday(Entity stop, out bool come) => m_CarsToday.TryGetValue(stop, out come);

        /// <summary>After FromHour, with the homes of the last search: yes when the station has parking spaces, is not full for cars, and a home that is asked has to drive here.
        /// Main thread, no job of ours runs.</summary>
        private void NoteCarsToday(in BusStop station)
        {
            if (!station.DayRuns || m_CarsToday.ContainsKey(station.Stop) || m_Parking == null || !m_Parking.TryGetStation(station.Stop, out LodgeParking near))
                return;
            CarHomes homes = CarHomesOf(station.Stop);
            if (near.CarSpaces <= 0)
                m_CarsToday[station.Stop] = false;
            else if (homes.Station != Entity.Null)
                m_CarsToday[station.Stop] = station.Full == 0 && homes.Asked > 0;
        }

        /// <summary>He could have driven to the hill and came by bus: he gets on after the others (SkiBusParkRules.GetsOn).</summary>
        internal bool ChoseBus(Entity citizen) => m_ChoseBus.Has(citizen);

        internal bool AnyChoseBus => m_ChoseBus.Any;

        /// <summary>A guest of the save: his household does not choose the bus today. Everything else is open to it.</summary>
        private void NoteSkiHome(Entity citizen)
        {
            if (EntityManager.TryGetComponent(citizen, out HouseholdMember member))   // perf-sync-ok: once per guest of the save and load
                m_SkiHomes.Add(member.m_Household);
        }

        private void CountNoSeat()
        {
            foreach (BusMorning m in m_BusMornings.Values)
                m.NoSeat = m.NoSeatWalk = 0;
            foreach (var seen in m_BusSeen)
                if (seen.Value.Answer == BusAnswer.NoSeat && m_BusMornings.TryGetValue(seen.Value.Stop, out BusMorning m))
                {
                    m.NoSeat++;
                    m.NoSeatWalk += seen.Value.Drives == 0 ? 1 : 0;
                }
        }

        /// <summary>Which stations are full for people who drive (SkiBusParkRules.IsFull). Decided when a day is over, for the next one. A station without a day behind it, as after a load, is
        /// full as soon as people who walk find no seat on any run that is left. So a home changes its station at most once within a day, and only then.</summary>
        private void JudgeStations(bool dayOver)
        {
            var changed = new List<(BusStop Station, bool Full, int NoSeat, int ByCar)>();
            foreach (BusStop station in m_BusStops)
            {
                bool known = m_FullForCars.TryGetValue(station.Stop, out bool was);
                if (station.Parks == 0 || known && !dayOver)
                    continue;
                int noSeat = 0, byCar = 0, canTake = 0;
                bool ran = false;
                foreach (BusStop stop in m_BusStops)
                {
                    if (stop.Home != station.Home)
                        continue;
                    BusMorning m = MorningOf(stop.Stop);
                    noSeat += m.NoSeatWalk;
                    ran |= m.Ran;
                    canTake += stop.Stop == stop.Home && !dayOver ? stop.CanTake : 0;
                    foreach (int people in m.CarsOut)
                        byCar += people;
                }
                bool full = SkiBusParkRules.IsFull(was, noSeat, byCar, canTake);
                if (!ran || !full && !dayOver)
                    continue;
                m_FullForCars[station.Stop] = full;
                if (full == was)
                    continue;
                m_BusHomesAge = BusHomePasses;
                changed.Add((station, full, noSeat, byCar));
            }
            foreach ((BusStop station, bool full, int noSeat, int byCar) in changed)   // after all of them: two can become full at once
            {
                bool other = false;   // one that homes here can reach too, also of another ski area (BusHomesJob)
                foreach (BusStop its in m_BusStops)
                    other |= its.Stop != station.Stop && its.Parks != 0 && math.distance(its.Xz, station.Xz) < 2f * SkiBusParkRules.DriveM && !(m_FullForCars.TryGetValue(its.Stop, out bool itsFull) && itsFull);
                Mod.Log.Info($"SkiBus [cars] station {SkiLog.Ent(station.Stop)}: {noSeat} people who walk to its bus found no seat, {byCar} set out by car. It is {(full ? "full" : "not full any more")}. " +
                             (!other ? "No other station in reach with room has a bus and parking spaces, so people who drive stay with the nearest"
                                     : full ? "People who drive go to the nearest station that is not full from now on" : "People who drive come here again"));
            }
        }

        internal void BusAtStop(Entity stop, Entity citizen)
        {
            MorningOf(stop).AtStop++;
            LearnDrive(stop, citizen, missed: false);
        }

        /// <summary>He is at the stop. When he came by car, the next ones know how long that takes. The rider system calls this while a pass may run, so not from the claims.</summary>
        private void LearnDrive(Entity stop, Entity citizen, bool missed)
        {
            if (!m_DriveOut.TryGetValue(citizen, out DriveOut trip) || trip.Stop != stop)
                return;
            m_DriveOut.Remove(citizen);
            double hours = (m_Simulation.frameIndex - trip.Since) / SkiDayRules.FramesPerHour;
            double slow = SlowOf(stop);
            BusMorning m = MorningOf(stop);
            m.Drives++;
            bool late = SkiBusParkRules.IsLate(slow, trip.Meters, hours, missed);
            m.DrivesLate += late ? 1 : 0;
            m_SlowDrive[stop] = SkiBusParkRules.LearnDrive(slow, late);
            m.LongestDrive = math.max(m.LongestDrive, hours);
        }

        private double SlowOf(Entity stop) => m_SlowDrive.TryGetValue(stop, out double slow) ? slow : 1.0;
        internal void BusBoarded(Entity stop) => MorningOf(stop).Boarded++;
        internal void BusLeft(Entity stop) => MorningOf(stop).Left++;

        /// <summary>A guest is at the door of the stop and no bus takes people there any more. The game leads him on, and in the end home.</summary>
        internal void BusMissed(Entity stop, Entity citizen)
        {
            if (MorningOf(stop).Missed.Add(citizen))
                LearnDrive(stop, citizen, missed: true);
        }

        /// <summary>A guest is on the ground at the hill, on his way to the lodge's door.</summary>
        internal void BusArrived(in BusArrival arrival)
        {
            m_BusArrivals.Add(arrival);
            BusMorning m = MorningOf(arrival.Stop);
            m.Arrived++;
        }

        private BusMorning MorningOf(Entity stop)
        {
            if (!m_BusMornings.TryGetValue(stop, out BusMorning m))
                m_BusMornings[stop] = m = new BusMorning();
            return m;
        }

        /// <summary>Main thread, the pass is complete and the plans are handed over: the guests who got off, the list of those on the way, the
        /// day's change and its log line.</summary>
        private void TendBus()
        {
            for (int i = 0; !m_BeforeLoadDue && i < m_BusOffers.Count; i++)
                if (m_BusFound.Add(m_BusOffers[i].Stop))
                    FindBusGuests(m_BusOffers[i]);
            if (m_BusUpDue && m_BusStopsKnown && !m_BeforeLoadDue && m_BusHomesAge < BusHomePasses && m_RiderSys != null && !m_RiderSys.IsAdopting)
                FindBusUp();
            for (int i = 0; i < m_NewDrivers.Length; i++)
            {
                m_BusClaims++;
                m_BusNew.Add(m_NewDrivers[i].Station, BusGuestsRevision + 1);   // as in HandPlans
                m_ChoseBus.Goes(m_NewDrivers[i].Citizen, CarGuest.Driver, m_PassDay);
            }
            m_NewDrivers.Clear();
            if (m_BusClaims > 0 || m_BusArrivals.Count > 0 || m_BusGuests.Count > 0)
                ReadBusClaims();
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            int day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            if (m_BusDay != day)
            {
                JudgeStations(dayOver: true);
                foreach (BusStop stop in m_BusStops)
                    if (m_SlowDrive.TryGetValue(stop.Stop, out double slow) && MorningOf(stop.Stop).DrivesLate == 0)
                        m_SlowDrive[stop.Stop] = SkiBusParkRules.ForgetDrive(slow);
                foreach (KeyValuePair<Entity, BusMorning> m in m_BusMornings)
                    if (!m.Value.Said)
                        SayMorning(m.Key, m.Value);
                m_BusMornings.Clear();
                m_CarsToday.Clear();
                m_DriveOut.Clear();
                m_BusSeen.Clear();
                m_CarSeen.Clear();
                m_DriverSeen.Clear();
                m_ChoseBus.EndDay(m_BusDay);
                m_BusSinceLoad = m_BusDay == SkiDayRules.NoMonth;
                m_BusDay = day;
            }
            for (int i = 0; i < m_BusStops.Length; i++)
            {
                BusMorning its = MorningOf(m_BusStops[i].Stop);
                BusLook look = m_BusStops[i].Look;
                look.Known = m_BusStops[i].Runs && m_PassClock * 24.0 >= SkiBusPlanRules.FromHour;   // step D asks nobody before
                look.Blind |= m_BusStops[i].KeepsSeats == 0;   // nobody counted who may come later
                its.Looks[m_BusTurn] = look;
                its.Ran |= look.Known;
                if (its.CarsFrom < 0.0 && CarHomesOf(m_BusStops[i].Stop).Station != Entity.Null)
                    its.CarsFrom = hour;
                if (hour >= SkiBusPlanRules.FromHour)
                    NoteCarsToday(m_BusStops[i]);
            }
            if (m_BusTurn == 0)
            {
                CountNoSeat();
                JudgeStations(dayOver: false);
            }
            for (int i = 0; i < m_BusOffers.Count; i++)
            {
                BusMorning m = MorningOf(m_BusOffers[i].Stop);
                if (m.Said || m_BusOffers[i].Runs || hour < SkiBusRideRules.MorningEnds || IsBusy(m_BusOffers[i].Stop))
                    continue;
                m.Said = true;
                SayMorning(m_BusOffers[i].Stop, m);
            }
        }

        private bool IsBusy(Entity stop)
        {
            for (int i = 0; i < m_BusGuests.Count; i++)
                if (m_BusGuests[i].Value == stop)
                    return true;
            return false;
        }

        private void ReadBusClaims()
        {
            m_BusGuests.Clear();
            m_BusClaims = 0;
            for (int i = 0; i < m_Claims.Length; i++)
            {
                SkiDayClaim c = m_Claims[i];
                if (c.Bus == 0)
                    continue;
                m_BusClaims++;
                bool changed = false;
                if (c.Bus == BusLeg.ToStop && TakeArrival(c.Citizen, out BusArrival at))
                {
                    MoveToLodge(ref c, at);
                    changed = true;
                    // Only who set out by car. Who lives near the stop and walked there can have a parked car near it too.
                    if (c.BusOut != 0 && c.BusCar != 0 && m_RiderSys != null && m_RiderSys.NoteCar(c.Citizen, at.Stop))
                        MorningOf(at.Stop).CarsUp[c.BusCar]++;
                }
                if (c.BusOut == 0 && (c.Flags & ClaimFlag.Departed) != 0)
                {
                    c.BusOut = 1;
                    // The household's car was gone: he comes another way and needs no space. Or his car stands near the stop already, at his home: he may walk.
                    if (c.BusCar != 0 && (!KeepsCar(c.Citizen) || m_RiderSys != null && m_RiderSys.StopOfCar(c.Citizen) == c.Lodge))
                        c.BusCar = (byte)CarGuest.None;
                    BusMorning m = MorningOf(c.Bus == BusLeg.ToStop ? c.Lodge : c.BusStop);
                    m.SetOut++;
                    m.CarsOut[c.BusCar] += c.BusCar != 0 ? 1 : 0;
                    if (c.BusCar != 0 && c.Bus == BusLeg.ToStop && EntityManager.TryGetComponent(c.Origin, out Game.Objects.Transform home))   // perf-sync-ok: once per guest who comes by car
                        m_DriveOut[c.Citizen] = new DriveOut { Stop = c.Lodge, Since = c.ClaimFrame, Meters = SkiDayRules.DistanceXZ(home.m_Position.xz, c.LodgeXz) };
                    changed = true;
                }
                if (changed)
                    m_Claims[i] = c;
                if (c.Bus == BusLeg.ToStop && c.State == 0)
                    m_BusGuests.Add(new KeyValuePair<Entity, Entity>(c.Citizen, c.Lodge));
            }
            // A load forgot the claims. The rest of these guests is a ski day from here on.
            for (int i = 0; i < m_BusArrivals.Count; i++)
            {
                BusArrival at = m_BusArrivals[i];
                if (m_Claims.Length >= Tuning.ClaimsCap || !EntityManager.Exists(at.Citizen) || HasClaim(at.Citizen))
                    continue;
                bool tourist = EntityManager.HasComponent<HouseholdMember>(at.Citizen) &&
                               EntityManager.HasComponent<TouristHousehold>(EntityManager.GetComponentData<HouseholdMember>(at.Citizen).m_Household);
                SkiDayClaim c = BusClaim(at.Citizen, at.Stop, at.Sign, Entity.Null, at.RideFrom, at.Deadline, at.LodgeXz, float.NaN, m_Time.normalizedTime,
                                         tourist ? SkiDayRules.GuestKind.Tourist : SkiDayRules.GuestKind.Resident);
                c.BusOut = 1;
                c.Flags |= ClaimFlag.Departed;
                MoveToLodge(ref c, at);
                m_Claims.Add(c);
                m_BusClaims++;
            }
            m_BusArrivals.Clear();
            BusGuestsRevision++;
        }

        /// <summary>Once per stop and load, with its first offer: the residents on the way to it, waiting there or in its coach get their claims
        /// back.</summary>
        private void FindBusGuests(in BusStop stop)
        {
            for (int g = m_BeforeLoadGuests.Length - 1; g >= 0; g--)
            {
                Entity citizen = m_BeforeLoadGuests[g];
                if (m_Claims.Length >= Tuning.ClaimsCap || !EntityManager.TryGetComponent(citizen, out Leisure leisure) || leisure.m_TargetAgent != stop.Stop ||
                    HasClaim(citizen))
                    continue;
                SkiDayClaim c = BusClaim(citizen, stop.Stop, stop.Sign, Entity.Null, m_Simulation.frameIndex, leisure.m_LastPossibleFrame, stop.Xz, float.NaN,
                                         m_Time.normalizedTime, SkiDayRules.GuestKind.Resident);
                c.BusOut = 1;
                c.BusCar = (byte)(DrivesNow(citizen) ? CarGuest.Loaded : CarGuest.None);
                MorningOf(stop.Stop).CarsOut[c.BusCar] += c.BusCar != 0 ? 1 : 0;
                NoteSkiHome(citizen);
                m_HolderSent.Add(citizen);   // as at the hand-over of his plan
                c.Flags |= ClaimFlag.Departed;
                m_Claims.Add(c);
                m_BusClaims++;
                m_BeforeLoadGuests.RemoveAtSwapBack(g);   // a claim counts him from here on
            }
        }

        /// <summary>Once per load, when all stops and their homes are known: who is at the hill, lives within the walk of a stop and has no car with him goes home by coach.
        /// So does the person whose car stands at a stop, because that person drove there.
        /// Not all of them came by coach. A wrong guess costs one ride to the stop next to their home. Tourists inside the lodge are not found.</summary>
        private void FindBusUp()
        {
            m_BusUpDue = false;
            m_BusUpScratch.Clear();
            for (int i = 0; i < m_BeforeLoadGuests.Length; i++)
                m_BusUpScratch.Add(m_BeforeLoadGuests[i]);
            m_RiderSys.CopyDayGuests(m_BusUpScratch);
            foreach (Entity citizen in m_BusUpScratch)
                NoteSkiHome(citizen);
            int found = 0;
            foreach (Entity citizen in m_BusUpScratch)
            {
                Entity stop = m_RiderSys.StopOfCar(citizen), from = stop;   // from: where his day began, his car or his home
                if (stop != Entity.Null)
                    m_HolderSent.Add(citizen);   // he drove there: nobody else of his household does today
                if (stop == Entity.Null && ((from = BusHomeOf(citizen)) == Entity.Null || !m_BusHomeStop.TryGetValue(from, out stop) || HasCarWithHim(citizen)))
                    continue;
                int s = m_BusOffers.FindIndex(o => o.Stop == stop);
                if (s < 0 || !EntityManager.TryGetComponent(citizen, out Leisure leisure) || leisure.m_TargetAgent == stop || !EntityManager.TryGetComponent(from, out Game.Objects.Transform at) ||
                    SkiDayRules.DistanceXZ(at.m_Position.xz, m_BusOffers[s].EndXz) <= SkiDayRules.WalkMaxM)
                    continue;
                m_RiderSys.BusBack(citizen, stop, leisure.m_TargetAgent, leisure.m_LastPossibleFrame);
                found++;
            }
            if (found > 0)
                Mod.Log.Info($"SkiBus [load] {found} guests of the save are at the hill and go home by coach");
        }

        /// <summary>The building he goes home to: his home, or his hotel.</summary>
        internal Entity BusHomeOf(Entity citizen)
        {
            if (!EntityManager.TryGetComponent(citizen, out HouseholdMember member))
                return Entity.Null;
            if (EntityManager.TryGetComponent(member.m_Household, out PropertyRenter rent))
                return rent.m_Property;
            return EntityManager.TryGetComponent(member.m_Household, out TouristHousehold tourist) && EntityManager.TryGetComponent(tourist.m_Hotel, out PropertyRenter hotel)
                ? hotel.m_Property : Entity.Null;
        }

        /// <summary>Someone of his household drives a car now: it must come home too.</summary>
        private bool HasCarWithHim(Entity citizen)
        {
            if (!EntityManager.TryGetBuffer(EntityManager.GetComponentData<HouseholdMember>(citizen).m_Household, true, out DynamicBuffer<HouseholdCitizen> people))
                return false;
            for (int i = 0; i < people.Length; i++)
                if (KeepsCar(people[i].m_Citizen))
                    return true;
            return false;
        }

        /// <summary>The game gave him a car of his household for this trip, or he has kept one since an earlier trip.</summary>
        private bool KeepsCar(Entity citizen) =>
            EntityManager.HasComponent<CarKeeper>(citizen) && EntityManager.IsComponentEnabled<CarKeeper>(citizen);   // perf-sync-ok: once per bus guest and day, and per load

        /// <summary>He is in his car. After a load a parked car says nothing: it can stand at the station or at his home next to it.</summary>
        private bool DrivesNow(Entity citizen)
        {
            if (!KeepsCar(citizen))
                return false;
            Entity car = EntityManager.GetComponentData<CarKeeper>(citizen).m_Car;   // perf-sync-ok: once per bus guest and load
            return EntityManager.Live(car) && !EntityManager.HasComponent<Game.Vehicles.ParkedCar>(car);
        }

        private bool TakeArrival(Entity citizen, out BusArrival at)
        {
            for (int i = 0; i < m_BusArrivals.Count; i++)
            {
                if (m_BusArrivals[i].Citizen != citizen)
                    continue;
                at = m_BusArrivals[i];
                m_BusArrivals.RemoveAt(i);
                return true;
            }
            at = default;
            return false;
        }

        private bool HasClaim(Entity citizen)
        {
            for (int i = 0; i < m_Claims.Length; i++)
                if (m_Claims[i].Citizen == citizen && m_Claims[i].State <= 1)
                    return true;
            return false;
        }

        /// <summary>SkiDayClaim.Bus.</summary>
        private static class BusLeg
        {
            public const byte None = 0, ToStop = 1, AtHill = 2;
        }

        private void MoveToLodge(ref SkiDayClaim c, in BusArrival at)
        {
            uint now = m_Simulation.frameIndex;
            c.Bus = BusLeg.AtHill;
            c.BusStop = at.Stop;
            c.Lodge = at.Lodge;
            c.LodgeXz = at.LodgeXz;
            c.Deadline = at.Deadline;
            c.State = 0;
            // One leg by public transport, for the hub's way of travel and the trip measure.
            c.Flags = (byte)((c.Flags | ClaimFlag.Rode) & ~ClaimFlag.DeadlineIsClosing);
            c.Legs |= SkiDayRules.LegTransit;
            c.Kinds |= SkiDayRules.KindBitOf((int)Game.Prefabs.TransportType.Bus);
            c.RideFirstFrame = at.RideFrom;
            c.RideLastFrame = now;
        }

        private static SkiDayClaim BusClaim(Entity citizen, Entity stop, Entity sign, Entity origin, uint frame, uint deadline, float2 stopXz, float distanceM,
                                            float timeOfDay, SkiDayRules.GuestKind kind) => new SkiDayClaim
        {
            Citizen = citizen, Lodge = stop, Sign = sign, Origin = origin, ClaimFrame = frame, Deadline = deadline,
            DistanceM = distanceM, Class = (byte)SkiDayRules.TravelClass.NoCarFar, Kind = (byte)kind,
            ClaimMinute = (ushort)SkiDayTiming.MinuteOfDay(timeOfDay), ClosestM = float.PositiveInfinity, LodgeXz = stopXz,
            RemoveWhy = 255, MoveReason = 255, ExitAt = 255, FirstStopM = float.NaN, Fare = -1,
            Bus = BusLeg.ToStop, BusStop = stop,
        };

        /// <summary>A plan that found its person busy at the hand-over: he is asked again.</summary>
        private void BusPlanDropped(Entity citizen)
        {
            if (m_BusSeen.TryGetValue(citizen, out BusSeen seen))
            {
                seen.Answer = BusAnswer.Early;
                m_BusSeen[citizen] = seen;
            }
            if (m_CarSeen.TryGetValue(citizen, out CarSeen car))
            {
                car.Answer = CarAnswer.Early;
                m_CarSeen[citizen] = car;
            }
            m_DriverSeen.Remove(citizen);
        }

        private static readonly string[] s_BusWhy =
        {
            "not at home", "a lodge is nearer", "asleep all morning", "work or school", "busy", "no wish to ski today", "too late for the coach",
            "not home in time for bed or work", "no seat up or home", "no room at the ski area", "a child without an adult", "wanted a later run", "planned",
        };

        /// <summary>One line per stop and morning that says what limits the number. Each person counts once, at how far he got.</summary>
        private void SayMorning(Entity stop, BusMorning m)
        {
            var count = new int[(int)BusAnswer.Count];
            int people = 0;
            foreach (var seen in m_BusSeen)
            {
                if (seen.Value.Stop != stop || seen.Value.Drives != 0)
                    continue;
                people++;
                count[(int)seen.Value.Answer]++;
            }
            SayCars(stop, m);
            if (people == 0 && m.SetOut == 0 && m.Boarded == 0)
            {
                Mod.Log.Info($"SkiBus [morning] stop {SkiLog.Ent(stop)}: no run looked for people today, or nobody lives within {SkiBusPlanRules.WalkM:F0} m");
                return;
            }
            int planned = count[(int)BusAnswer.Planned], free = 0;
            for (int i = (int)BusAnswer.NotToday; i < count.Length; i++)
                free += count[i];
            var why = new StringBuilder();
            for (int i = 0; i < (int)BusAnswer.Planned; i++)
                if (count[i] > 0)
                    why.Append(why.Length > 0 ? ", " : "").Append(count[i]).Append(' ').Append(s_BusWhy[i]);
            Mod.Log.Info(Invariant($"SkiBus [morning] stop {SkiLog.Ent(stop)}{(m_BusSinceLoad ? " since the load" : "")}: {people} people live within {SkiBusPlanRules.WalkM:F0} m, {free} free and awake at some time, ") +
                         Invariant($"{planned} planned, {m.SetOut} set out, {m.AtStop} came to the stop, {m.Boarded} boarded, {m.Arrived} arrived at the hill. ") +
                         Invariant($"No ride: {m.Missed.Count} came when no bus was left, {math.max(0, m.SetOut - m.AtStop - m.Missed.Count)} did something else on the way, {m.Left} waited at the stop and walked home. The others: {why}"));
        }

        /// <summary>The park and ride of a station that morning, and what stopped the others. Each person counts once, at the last test that he reached.</summary>
        private void SayCars(Entity station, BusMorning m)
        {
            if (m_Parking == null || !m_Parking.TryGetStation(station, out LodgeParking near))
                return;
            var drivers = new int[(int)DriverAnswer.Count];
            foreach (var seen in m_DriverSeen)
                if (seen.Value.Station == station)
                    drivers[(int)seen.Value.Answer]++;
            string who = "no home was asked: at the searches for homes today there was no parking space here, or no bus on this day";
            if (m.CarsFrom >= 0.0)
            {
                CarHomes homes = CarHomesOf(station);
                string sentOn = homes.SentOn > 0 ? Invariant($"{homes.SentOn} buildings are nearest to this station, which is full, and their people drive to another one. ") : "";
                int[] count = new int[(int)CarAnswer.Count], chose = new int[(int)CarAnswer.Count];
                int choosers = 0, asked = 0;
                foreach (var seen in m_CarSeen)
                {
                    if (seen.Value.Station != station)
                        continue;
                    (seen.Value.Chooses != 0 ? chose : count)[(int)seen.Value.Answer]++;
                    choosers += seen.Value.Chooses;
                    asked++;
                }
                who = Invariant($"{homes.Walkers} people live within {SkiBusPlanRules.WalkM:F0} m of a stop and walk. {sentOn}") +
                      (homes.Found + asked == 0 ? "No home sends people here by car today" : (homes.Found == 0
                          ? Invariant($"Of the others, {asked} were asked from {SkiBusRideRules.Clock(m.CarsFrom)} on, before people who drive went to another station. ")
                          : Invariant($"Of the others, {homes.Asked} of {homes.Found} buildings are asked today, from {SkiBusRideRules.Clock(m.CarsFrom)} on, {homes.People} people live there. ")) +
                      Invariant($"{choosers} could drive to the hill and their household would rather take the bus today: {SkiBusParkRules.Why(chose, choosers)}. ") +
                      Invariant($"The rest: {SkiBusParkRules.Why(count, homes.People - choosers)}"));
            }
            Mod.Log.Info(Invariant($"SkiBus [cars] station {SkiLog.Ent(station)}: {SkiBusParkRules.Guests(m.CarsOut, m.CarsUp)}. ") +
                         Invariant($"{m.Drives} came to the stop by car, in up to {m.LongestDrive:F1} h from their decision at home, {m.DrivesLate} of them too late for the bus. The next ones set out for a way of {SlowOf(station):F2} times {SkiBusParkRules.SetOutHours} h and {SkiBusParkRules.HoursPerKm} h a km. ") +
                         Invariant($"Within {SkiBusParkRules.SpacesM:F0} m there are {near.CarSpaces} parking spaces, {near.Parked} taken at the last count. Later buses {(TryCarsToday(station, out bool come) && come ? "wait" : "do not wait")} for people who come by car. ") +
                         Invariant($"Homes within {SkiBusParkRules.DriveM:F0} m: {who}. {SkiBusParkRules.Drivers(drivers)}"));
        }

        private CarHomes CarHomesOf(Entity station)
        {
            for (int i = 0; i < m_CarHomes.Length; i++)
                if (m_CarHomes[i].Station == station)
                    return m_CarHomes[i];
            return default;
        }

        /// <summary>The offers into the job's list, and the search for homes when it is due. Main thread, no job of ours runs.</summary>
        private JobHandle ScheduleBus(JobHandle h)
        {
            m_RenterLookup.Update(this);
            m_BusTurn = (m_BusTurn + 1) % SkiBusPlanRules.Turns;
            m_BusStops.Clear();
            if (m_Simulation.frameIndex - m_BusOffersFrame <= 2u * (uint)m_LeisureInterval)
                for (int i = 0; i < m_BusOffers.Count; i++)
                {
                    BusStop stop = m_BusOffers[i];
                    int planned = 0;
                    foreach (BusStop other in m_BusOffers)
                        planned += other.Home == stop.Home ? m_BusNew.At(other.Stop) : 0;
                    stop.Offer.Seats = math.max(0, stop.Offer.Seats - planned);
                    stop.Passing.Seats = math.max(0, stop.Passing.Seats - planned);
                    stop.Guests += planned;
                    stop.CanTake -= planned;
                    LodgeParking near = default;
                    bool parks = stop.DayRuns && m_Parking != null && m_Parking.TryGetStation(stop.Stop, out near) && near.CarSpaces > 0;
                    stop.Parks = (byte)(parks ? 1 : 0);
                    stop.Slow = SlowOf(stop.Stop);
                    stop.Full = (byte)(m_FullForCars.TryGetValue(stop.Stop, out bool full) && full ? 1 : 0);
                    stop.Cars = parks ? SkiBusParkRules.Room(near.CarSpaces, near.Parked, CarsComing(stop.Stop, out stop.CarsChose)) : 0;
                    m_BusStops.Add(stop);
                }
            for (int i = 0; i < m_BusStops.Length; i++)
                if (m_BusStops[i].Parks != 0)
                {
                    KeepSeats(m_BusStops[i].Home);
                    KeepPlaces(m_BusStops[i].Sign);
                }
            if (m_BusStops.Length == 0)
            {
                m_BusHomesAge = BusHomePasses;
                return h;
            }
            if (++m_BusHomesAge < BusHomePasses)
                return h;
            m_BusHomesAge = 0;
            var job = new BusHomesJob
            {
                Objects = m_BusObjects.GetStaticSearchTree(readOnly: true, out JobHandle objects),
                Buildings = m_BuildingLookup, Transforms = m_TransformLookup, Renters = m_RenterLookup,
                HouseholdCitizens = m_HouseholdCitizenLookup, LodgingProviders = m_LodgingProviderLookup,
                Stops = m_BusStops, Homes = m_BusHomes, HomeStop = m_BusHomeStop, AroundStations = m_CarHomes, Day = m_BusDay,
            };
            h = job.Schedule(JobHandle.CombineDependencies(h, objects));
            m_BusObjects.AddStaticSearchTreeReader(h);
            return h;
        }

        /// <summary>Who goes first at the stops whose bus is <paramref name="home"/>'s: the seats and the parking spaces that they want now or may want later today.</summary>
        private void KeepSeats(Entity home)
        {
            int walkers = 0, noWay = 0, later = 0, anyTime = 0, chose = 0;
            int guests = 0, busSeats = 0;
            bool known = true, blind = m_BusUpDue;   // m_BusUpDue: after a load, nobody knows yet whose household is at the hill
            for (int i = 0; i < m_BusStops.Length; i++)
            {
                BusStop stop = m_BusStops[i];
                if (stop.Home != home)
                    continue;
                if (stop.Stop == home)
                {
                    guests = stop.Guests;
                    busSeats = stop.BusSeats;
                }
                int cars = 0, carsLater = 0;
                if (stop.Runs)
                    foreach (BusLook slice in MorningOf(stop.Stop).Looks)
                    {
                        known &= slice.Known;
                        blind |= slice.Blind;
                        walkers += slice.Wanting;
                        cars += slice.NoWay;
                        carsLater += slice.NoWayAnyTime;
                        later += slice.WantingLater + slice.NoWayLater;
                        anyTime += slice.AnyTime;
                    }
                noWay += cars;
                stop.CarsFirst = cars;
                stop.CarsKept = cars + carsLater;
                m_BusStops[i] = stop;
            }
            for (int i = 0; i < m_Claims.Length; i++)
                if (m_Claims[i].Bus == BusLeg.ToStop && m_Claims[i].State == 0 && ChoseBus(m_Claims[i].Citizen) && HomeOfStop(m_Claims[i].Lodge) == home)
                    chose++;
            for (int i = 0; i < m_BusStops.Length; i++)
            {
                BusStop stop = m_BusStops[i];
                if (stop.Home != home)
                    continue;
                stop.Walkers = known ? walkers : -1;
                stop.First = known ? walkers + noWay : -1;
                stop.Kept = known && !blind ? walkers + noWay + later : -1;
                stop.AnyTime = known && !blind ? walkers + noWay + anyTime : -1;
                stop.Guests = guests;
                stop.BusSeats = busSeats;
                stop.Chose = chose;
                m_BusStops[i] = stop;
            }
        }

        /// <summary>The places at the hill of <paramref name="sign"/>, over all buses that go there.</summary>
        private void KeepPlaces(Entity sign)
        {
            int places = 0;
            bool known = !m_BusUpDue;
            foreach (BusStop home in m_BusStops)
            {
                if (home.Sign != sign || home.Stop != home.Home)
                    continue;
                int want = 0;
                foreach (BusStop stop in m_BusStops)
                    if (stop.Home == home.Stop && stop.Runs)
                        foreach (BusLook slice in MorningOf(stop.Stop).Looks)
                        {
                            known &= slice.Known && !slice.Blind;
                            want += slice.Wanting + slice.NoWay + slice.AnyTime;
                        }
                places += SkiBusParkRules.Places(want, home.CanTake);
            }
            for (int i = 0; i < m_BusStops.Length; i++)
            {
                BusStop stop = m_BusStops[i];
                if (stop.Sign != sign)
                    continue;
                stop.PlacesKept = known ? places : -1;
                stop.KeepsSeats = 1;
                m_BusStops[i] = stop;
            }
        }

        private Entity HomeOfStop(Entity stop)
        {
            for (int i = 0; i < m_BusStops.Length; i++)
                if (m_BusStops[i].Stop == stop)
                    return m_BusStops[i].Home;
            return Entity.Null;
        }

        /// <summary>The guests of this station who come by car and are not at the hill yet. <paramref name="chose"/>: all of the day who chose the bus. Their cars stand until the evening.</summary>
        private int CarsComing(Entity station, out int chose)
        {
            int cars = 0;
            chose = MorningOf(station).CarsOut[(int)CarGuest.Chooses];
            for (int i = 0; i < m_Claims.Length; i++)
            {
                SkiDayClaim c = m_Claims[i];
                if (c.BusCar == 0 || c.Bus != BusLeg.ToStop || c.State != 0 || c.Lodge != station)
                    continue;
                cars++;
                chose += c.BusCar == (byte)CarGuest.Chooses && c.BusOut == 0 ? 1 : 0;
            }
            return cars;
        }

        /// <summary>The buildings with renters within the walk of a stop, each at its nearest stop. Then a part of those from where one can drive to a
        /// station with parking, each at one station (SkiBusParkRules.IsBetter). The homes that are nearest to a station come before those sent on to it.</summary>
        [BurstCompile]
        private struct BusHomesJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Objects;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public BufferLookup<Renter> Renters;
            [ReadOnly] public BufferLookup<HouseholdCitizen> HouseholdCitizens;
            [ReadOnly] public ComponentLookup<LodgingProvider> LodgingProviders;
            [ReadOnly] public NativeList<BusStop> Stops;
            public NativeList<BusHome> Homes;
            public NativeParallelHashMap<Entity, Entity> HomeStop;
            public NativeList<CarHomes> AroundStations;
            public int Day;

            public void Execute()
            {
                Homes.Clear();
                HomeStop.Clear();
                AroundStations.Clear();
                var found = new NativeList<Entity>(256, Allocator.Temp);
                for (int s = 0; s < Stops.Length; s++)
                {
                    SkiBusHomes.Around(Objects, Stops[s].Xz, found);
                    for (int i = 0; i < found.Length; i++)
                    {
                        Entity e = found[i];
                        if (HomeStop.ContainsKey(e) || !SkiBusHomes.TryRented(e, Buildings, Transforms, Renters, out _, out float2 home))
                            continue;
                        int nearest = -1;
                        float best = SkiBusPlanRules.WalkM;
                        for (int k = 0; k < Stops.Length; k++)
                            SkiBusWalkRules.TakeStop(home, Stops[k].Xz, k, ref nearest, ref best);
                        if (nearest < 0)
                            continue;
                        Homes.Add(new BusHome { Building = e, Stop = Stops[nearest].Stop, Xz = home, WalkM = best });
                        HomeStop.Add(e, Stops[nearest].Stop);
                    }
                }
                NativeList<BusHome> far = new NativeList<BusHome>(256, Allocator.Temp), sent = new NativeList<BusHome>(16, Allocator.Temp);
                var sentOn = new NativeArray<int>(Stops.Length, Allocator.Temp);
                for (int s = 0; s < Stops.Length; s++)
                {
                    if (Stops[s].Parks == 0)
                        continue;
                    far.Clear();
                    sent.Clear();
                    var around = new CarHomes { Station = Stops[s].Stop };
                    SkiBusHomes.Around(Objects, Stops[s].Xz, found, SkiBusParkRules.DriveM);
                    for (int i = 0; i < found.Length; i++)
                    {
                        Entity e = found[i];
                        if (!SkiBusHomes.TryRented(e, Buildings, Transforms, Renters, out DynamicBuffer<Renter> renters, out float2 home))
                            continue;
                        int nearest = -1, its = -1;   // its: the one that its people drive to
                        float nearestM = SkiBusParkRules.DriveM, itsM = float.PositiveInfinity;
                        for (int k = 0; k < Stops.Length; k++)
                        {
                            if (Stops[k].Parks == 0)
                                continue;
                            SkiBusWalkRules.TakeStop(home, Stops[k].Xz, k, ref nearest, ref nearestM);
                            float m = math.distance(home, Stops[k].Xz);
                            if (!(m <= SkiBusParkRules.DriveM) || !SkiBusParkRules.IsBetter(m, Stops[k].Full != 0, itsM, its < 0 || Stops[its].Full != 0))
                                continue;
                            its = k;
                            itsM = m;
                        }
                        if (HomeStop.ContainsKey(e))
                            around.Walkers += nearest == s ? PeopleIn(renters) : 0;
                        else if (its == s)
                        {
                            var drives = new BusHome { Building = e, Stop = Stops[s].Stop, Xz = home, DriveM = itsM };
                            if (nearest == s)
                                far.Add(drives);
                            else
                            {
                                sent.Add(drives);
                                sentOn[nearest]++;
                            }
                        }
                    }
                    Ask(far, ref around);
                    Ask(sent, ref around);
                    AroundStations.Add(around);
                }
                for (int i = 0; i < AroundStations.Length; i++)
                    for (int s = 0; s < Stops.Length; s++)
                        if (Stops[s].Stop == AroundStations[i].Station)
                            AroundStations.ElementAt(i).SentOn = sentOn[s];
                sentOn.Dispose();
                sent.Dispose();
                far.Dispose();
                found.Dispose();
            }

            /// <summary>As many of these homes as the ones before them leave of the station's MostHomes.</summary>
            private void Ask(NativeList<BusHome> homes, ref CarHomes around)
            {
                int most = SkiBusParkRules.MostHomes - around.Asked;
                around.Found += homes.Length;
                for (int i = 0; i < homes.Length; i++)
                {
                    if (!SkiBusParkRules.IsAsked(i, homes.Length, Day, most))
                        continue;
                    Homes.Add(homes[i]);
                    around.Asked++;
                    around.People += PeopleIn(Renters[homes[i].Building]);
                }
            }

            /// <summary>The members of the households and the guests of a hotel, as StepD asks them.</summary>
            private int PeopleIn(DynamicBuffer<Renter> renters)
            {
                int people = 0;
                for (int k = 0; k < renters.Length; k++)
                {
                    Entity r = renters[k].m_Renter;
                    if (HouseholdCitizens.TryGetBuffer(r, out DynamicBuffer<HouseholdCitizen> members))
                        people += members.Length;
                    else if (LodgingProviders.HasComponent(r) && Renters.TryGetBuffer(r, out DynamicBuffer<Renter> guests))
                        for (int g = 0; g < guests.Length; g++)
                            people += HouseholdCitizens.TryGetBuffer(guests[g].m_Renter, out DynamicBuffer<HouseholdCitizen> party) ? party.Length : 0;
                }
                return people;
            }
        }

        private partial struct ClaimJob
        {
            private struct BusPerson
            {
                public Entity Citizen;
                public double Until, Arrives;
                public BusAnswer Answer;
                public byte Child, NeedsCar;
            }

            /// <summary>A season pass that is good at one of the areas: step C plans the days of this household.</summary>
            private bool HasPass(Entity hh)
            {
                if (!SeasonPasses.TryGetComponent(hh, out SkiSeasonPass pass) || SkiMoneyRules.PassStandingOf(true, pass.m_SeasonKey, pass.m_Flags, SeasonKey) != SkiMoneyRules.PassStanding.Holder)
                    return false;
                HeldPass held = PassOf(hh, pass);
                for (int a = 0; a < Areas.Length; a++)
                    if (ValidAt(Areas[a], held))
                        return true;
                return false;
            }

            private bool IsChild(Entity e)
            {
                if (!EntityLookup.Exists(e))
                    return false;
                EntityStorageInfo at = EntityLookup[e];
                return at.Chunk.Has(ref CitizenType) && at.Chunk.GetNativeArray(ref CitizenType)[at.IndexInChunk].GetAge() == CitizenAge.Child;
            }

            /// <summary>The home has a stop with a run to come and free seats: its people plan with the bus.</summary>
            private bool TakesBus(Entity hh)
            {
                if (BusStops.Length == 0 || !PropertyRenters.TryGetComponent(hh, out PropertyRenter rent) || !BusHomeStop.TryGetValue(rent.m_Property, out Entity stop))
                    return false;
                int s = BusStopOf(stop);
                if (s < 0 || !Transforms.TryGetComponent(rent.m_Property, out Game.Objects.Transform home))
                    return false;
                bool nearLodge = NearLodge(home.m_Position.xz);
                return SkiBusPlanRules.AsksHome(BusStops[s].Offer, nearLodge) || SkiBusPlanRules.AsksHome(BusStops[s].Passing, nearLodge);
            }

            private int BusStopOf(Entity stop)
            {
                for (int s = 0; s < BusStops.Length; s++)
                    if (BusStops[s].Stop == stop)
                        return s;
                return -1;
            }

            /// <summary>Step D: one slice of the homes within the walk of a stop that still has a run today, and of those from where one drives to a station.</summary>
            private void StepD(int areaCount, NativeArray<int> active, NativeParallelHashMap<Entity, int> promised)
            {
                if (LiveKnown == 0 || TimeOfDay * 24.0 < SkiBusPlanRules.FromHour)
                    return;
                var chose = new NativeArray<int>(areaCount, Allocator.Temp);   // who chose the bus and is at the hill or on the way there
                for (int i = 0; i < Claims.Length; i++)
                    for (int k = 0; k < areaCount && Claims[i].BusCar == (byte)CarGuest.Chooses && Claims[i].State < 2; k++)
                        chose[k] += Areas[k].Sign == Claims[i].Sign ? 1 : 0;
                for (int i = BusTurn; i < BusHomes.Length; i += SkiBusPlanRules.Turns)
                {
                    BusHome home = BusHomes[i];
                    int s = BusStopOf(home.Stop);
                    if (s < 0 || !BusStops[s].Runs || !Renters.TryGetBuffer(home.Building, out DynamicBuffer<Renter> renters))
                        continue;
                    int a = -1;
                    for (int k = 0; k < areaCount && a < 0; k++)
                        a = Areas[k].Sign == BusStops[s].Sign ? k : -1;
                    if (a < 0)
                        continue;
                    float lodgeM = home.DriveM > 0f ? DriveToHill(home.Xz) : float.PositiveInfinity;
                    bool nearLodge = NearLodge(home.Xz);
                    CarGuest who = !(home.DriveM > 0f) ? CarGuest.None : float.IsPositiveInfinity(lodgeM) ? CarGuest.NoWay : CarGuest.Chooses;
                    double way = home.DriveM > 0f ? SkiBusParkRules.DriveHours(home.DriveM) : SkiBusPlanRules.WalkHours(home.WalkM);
                    for (int k = 0; k < renters.Length; k++)
                    {
                        Entity r = renters[k].m_Renter;
                        if (HouseholdCitizens.HasBuffer(r))
                            AskHome(a, s, home, r, who, lodgeM, way, nearLodge, active, chose, promised);
                        else if (LodgingProviders.HasComponent(r) && Renters.TryGetBuffer(r, out DynamicBuffer<Renter> guests))
                            for (int g = 0; g < guests.Length; g++)
                                AskHome(a, s, home, guests[g].m_Renter, who, lodgeM, way, nearLodge, active, chose, promised);
                    }
                }
                chose.Dispose();
            }

            /// <summary>Who would come by car is asked only when SkiBusParkRules.MayAsk says so, and who could drive to the hill when the household would rather take the bus today
            /// (Chooses).</summary>
            private void AskHome(int a, int s, in BusHome home, Entity hh, CarGuest who, float lodgeM, double way, bool nearLodge, NativeArray<int> active, NativeArray<int> chose, NativeParallelHashMap<Entity, int> promised)
            {
                if (who != CarGuest.None && HouseholdCitizens.TryGetBuffer(hh, out DynamicBuffer<HouseholdCitizen> people) && people.Length > 0)
                {
                    bool chooses = who == CarGuest.Chooses, oneSent = false, children = false;   // oneSent: by a station today, or as a pass holder
                    for (int k = 0; k < people.Length; k++)
                    {
                        oneSent |= HolderSent.Contains(people[k].m_Citizen);
                        children |= chooses && IsChild(people[k].m_Citizen);
                    }
                    CarAnswer answer = !OwnsCar(hh) ? CarAnswer.NoneOwned : chooses ? SkiBusParkRules.Chooses(lodgeM, home.DriveM, SkiBusParkRules.ChooseRoll(FirstKey(people, 0UL), DayKey), people.Length, children) : CarAnswer.Planned;
                    if (answer == CarAnswer.Planned)
                        answer = SkiBusParkRules.MayAsk(who, oneSent, chooses && SkiHomes.Contains(hh), chooses && (TouristHouseholds.HasComponent(hh) || HasPass(hh)));
                    if (answer != CarAnswer.Planned)
                    {
                        SeeCars(hh, home.Stop, answer, who);
                        return;
                    }
                }
                AskBusParty(a, s, home, hh, who, way, nearLodge, active, chose, promised);
            }

            /// <summary>In use or not. A bicycle is a PersonalCar too.</summary>
            private bool OwnsCar(Entity hh)
            {
                if (OwnedVehicles.TryGetBuffer(hh, out DynamicBuffer<Game.Vehicles.OwnedVehicle> owned))
                    for (int j = 0; j < owned.Length; j++)
                        if (PersonalCars.HasComponent(owned[j].m_Vehicle) && !Bicycles.HasComponent(owned[j].m_Vehicle))
                            return true;
                return false;
            }

            /// <summary>For the log: how far this person got today. At another station than before he starts again, unless he has a seat already.</summary>
            private void SeeCar(Entity citizen, Entity station, CarAnswer answer, CarGuest who)
            {
                if (!CarSeen.TryGetValue(citizen, out CarSeen seen) || SkiBusParkRules.Replaces(answer, seen.Answer) || seen.Station != station && seen.Answer != CarAnswer.Planned)
                    CarSeen[citizen] = new CarSeen { Station = station, Answer = answer, Chooses = (byte)(who == CarGuest.Chooses && answer > CarAnswer.NotOnWay ? 1 : 0) };
            }

            /// <summary>The same for a household.</summary>
            private void SeeCars(Entity hh, Entity station, CarAnswer answer, CarGuest who)
            {
                if (HouseholdCitizens.TryGetBuffer(hh, out DynamicBuffer<HouseholdCitizen> people))
                    for (int k = 0; k < people.Length; k++)
                        SeeCar(people[k].m_Citizen, station, answer, who);
            }

            /// <summary>For the log: one of a household whom another one was preferred to.</summary>
            private void SeeOther(in BusPerson p, Entity station, CarGuest who) =>
                SeeCar(p.Citizen, station, p.Answer > BusAnswer.NotToday ? CarAnswer.OneGoes : SkiBusParkRules.Of(p.Answer), who);

            /// <summary>A lodge with a road within a walk: these people need no bus.</summary>
            private bool NearLodge(float2 xz)
            {
                for (int li = 0; li < math.min(Lodges.Length, math.min(Sites.Length, LodgeReject.Length)); li++)
                    if (Lodges[li].IsDepot == 0 && Lodges[li].NoRoadNeeded == 0 && LodgeReject[li] == (byte)SkiDayRules.LodgeReject.None && Sites[li].HasPosition != 0 &&
                        SkiDayRules.DistanceXZ(xz, Sites[li].Xz) <= SkiDayRules.WalkMaxM)
                        return true;
                return false;
            }

            /// <summary>The nearest road lodge within the longest trip set in Options that has a parking space, m. Infinite: nobody can drive to the hill from here.</summary>
            private float DriveToHill(float2 xz)
            {
                float nearest = float.PositiveInfinity;
                for (int li = 0; li < math.min(Lodges.Length, math.min(Sites.Length, LodgeReject.Length)); li++)
                    if (Lodges[li].IsDepot == 0 && Lodges[li].NoRoadNeeded == 0 && LodgeReject[li] == (byte)SkiDayRules.LodgeReject.None && Sites[li].HasPosition != 0 &&
                        SkiDayRules.WithinReach(SkiDayRules.DistanceXZ(xz, Sites[li].Xz), Knobs.ReachKm) && CarFits(li))
                        nearest = math.min(nearest, SkiDayRules.DistanceXZ(xz, Sites[li].Xz));
                return nearest;
            }

            /// <summary>The run with only the seats that the people who go before this one leave free.</summary>
            private static Offer OfferTo(in BusStop stop, CarGuest who, double hour, double way, double spare, int people)
            {
                Offer offer = stop.For(people, hour, way, spare);
                if (who == CarGuest.None)
                    return offer;
                if (who == CarGuest.Chooses)
                {
                    offer = stop.Offer;   // he takes no bus that already passes by: its seats are for the stops ahead of it
                    offer.Spare = spare;
                }
                int all = offer.Seats + offer.MoreSeats;
                if (who == CarGuest.Chooses)
                {
                    offer.Seats = SkiBusParkRules.Left(SkiBusParkRules.Open(offer.Seats, stop.Guests, stop.BusSeats, stop.AnyTime), stop.Kept, stop.Chose);
                    offer.MoreSeats = stop.AnyTime == 0 ? math.max(0, SkiBusParkRules.Left(all, stop.Kept, stop.Chose) - offer.Seats) : 0;
                    return offer;
                }
                offer.Seats = SkiBusParkRules.SeatsLeft(offer.Seats, stop.Walkers);
                offer.MoreSeats = SkiBusParkRules.SeatsLeft(all, stop.Walkers) - offer.Seats;
                return offer;
            }

            /// <summary>Somebody who is not free now may still take a run today. <paramref name="thisRun"/>: this one. <paramref name="until"/> and <paramref name="arrives"/>: his day then.</summary>
            private bool MayComeLater(Entity e, Citizen citizen, BusAnswer answer, in BusStop stop, in Offer offer, double way, double on, out bool thisRun, out double until, out double arrives)
            {
                thisRun = false;
                until = arrives = 0.0;
                if (answer != BusAnswer.Away && answer != BusAnswer.Asleep && answer != BusAnswer.Duty && answer != BusAnswer.Busy)
                    return false;
                bool isWorker = Workers.TryGetComponent(e, out Worker worker);
                bool isStudent = Students.TryGetComponent(e, out Game.Citizens.Student student);
                float2 sleep = CitizenBehaviorSystem.GetSleepTime(e, citizen, ref Economy, isWorker, worker, isStudent, student);
                float2 duty = isWorker ? WorkerSystem.GetTimeToWork(citizen, worker, ref Economy, true)
                    : isStudent ? StudentSystem.GetTimeToStudy(citizen, student, ref Economy) : new float2(float.NaN, float.NaN);
                float wait = answer == BusAnswer.Asleep ? SkiPassDayRules.LeftUntil(TimeOfDay, sleep.y)
                    : answer == BusAnswer.Duty && !math.isnan(duty.y) ? SkiPassDayRules.LeftUntil(TimeOfDay, duty.y) : 0f;
                float then = math.frac(TimeOfDay + wait);
                int population = Populations.TryGetComponent(PopulationEntity, out Game.City.Population p) ? p.m_Population : 0;
                bool free = !isWorker && !isStudent || WorkerSystem.IsTodayOffDay(citizen, ref Economy, Now, TimeData, population);
                uint day = SkiPassDayRules.LeisureDeadline(0u, then, sleep.x, free ? float.NaN : duty.x);
                double from = (TimeOfDay + wait) * 24.0, homeBy = from + day / SkiDayRules.FramesPerHour;
                arrives = SkiBusPlanRules.Arrives(offer, from, way);
                until = math.min(stop.Closes, SkiBusPlanRules.SkiUntil(offer, way, homeBy));
                thisRun = SkiBusPlanRules.MayCome(offer, from, way, homeBy, stop.Closes, on);
                return thisRun || SkiBusPlanRules.MayComeAnyTime(offer, from, way, homeBy, stop.Closes);
            }

            /// <summary>One household or tourist party. One roll a day decides for all of it, and who is free then goes together. A child goes with
            /// an adult of the household only, and a sleeping child is waited for while the coach can still be reached.
            /// Who has to drive goes alone, one adult of a household a day (SkiBusParkRules). <paramref name="way"/>: hours to the stop, on foot or by
            /// car.</summary>
            private void AskBusParty(int a, int s, in BusHome home, Entity hh, CarGuest who, double way, bool nearLodge, NativeArray<int> active, NativeArray<int> chose, NativeParallelHashMap<Entity, int> promised)
            {
                if (!HouseholdCitizens.TryGetBuffer(hh, out DynamicBuffer<HouseholdCitizen> people) || people.Length == 0)
                    return;
                bool drives = who != CarGuest.None;
                BusStop stop = BusStops[s];
                if (who == CarGuest.NoWay && stop.Walkers < 0 || who == CarGuest.Chooses && (stop.Kept < 0 || stop.PlacesKept < 0))
                    return;   // who goes before them is not known yet
                AreaJob aj = Areas[a];
                ClaimOut co = Out[a];
                double hour = TimeOfDay * 24.0, toStop = way, on = drives ? 0.0 : SkiBusPlanRules.WalkHours(stop.OnM);
                way += on;
                Offer offer = OfferTo(stop, who, hour, way, drives ? SkiBusParkRules.Spare(home.DriveM, stop.Slow) : 0.0, drives ? 1 : people.Length);
                bool tourist = TouristHouseholds.TryGetComponent(hh, out TouristHousehold th);
                var party = new FixedList512Bytes<BusPerson>();
                double most = 0.0;   // the longest day of the party's free people, in hours of skiing
                int later = 0, thisRun = 0;   // who is not free now, and could come later today. Of them, by this run
                double mostLater = 0.0;
                ulong key = 0UL;
                for (int k = 0; k < people.Length && party.Length < party.Capacity; k++)
                {
                    Entity e = people[k].m_Citizen;
                    if (HolderSent.Contains(e) || !EntityLookup.Exists(e))
                        continue;
                    EntityStorageInfo at = EntityLookup[e];
                    if (!at.Chunk.Has(ref CitizenType) || !at.Chunk.Has(ref TripType))
                        continue;
                    Citizen citizen = at.Chunk.GetNativeArray(ref CitizenType)[at.IndexInChunk];
                    if (key == 0UL)
                        key = SkiPassDayRules.PersonKey(citizen.m_PseudoRandom, citizen.m_BirthDay) + 1UL;
                    var p = new BusPerson { Citizen = e, Child = (byte)(citizen.GetAge() == CitizenAge.Child ? 1 : 0) };
                    if (drives)
                    {
                        CarFacts(e, hh, p.Child != 0, promised, out bool holdsParkedCar, out bool freeCar);
                        if (p.Child != 0 || !freeCar && !(holdsParkedCar && CarNear(e, home.Xz)))
                        {
                            SeeCar(e, stop.Stop, p.Child != 0 ? CarAnswer.Child : CarAnswer.NoCar, who);
                            continue;
                        }
                        p.NeedsCar = (byte)(holdsParkedCar ? 0 : 1);
                    }
                    double homeBy = 0.0;
                    p.Answer = nearLodge ? BusAnswer.NearLodge : BusFree(hh, e, citizen, at, home.Building, tourist, th, out homeBy);
                    if (p.Answer == BusAnswer.Planned)
                    {
                        p.Answer = SkiBusPlanRules.Judge(offer, hour, way, homeBy, stop.Closes, on);
                        p.Arrives = SkiBusPlanRules.Arrives(offer, hour, way);
                        p.Until = math.min(stop.Closes, SkiBusPlanRules.SkiUntil(offer, way, homeBy));
                        if (tourist && th.m_LeavingTime != 0 && th.m_LeavingTime <= Now + (uint)((homeBy - hour) * SkiDayRules.FramesPerHour))
                            p.Answer = BusAnswer.NoTimeHome;   // a Tourism Overhaul stay that ends today
                    }
                    if (stop.KeepsSeats != 0 && who != CarGuest.Chooses && MayComeLater(e, citizen, p.Answer, stop, offer, way, on, out bool inTime, out double until, out double arrives))
                    {
                        later++;
                        thisRun += inTime ? 1 : 0;
                        mostLater = math.max(mostLater, until - arrives);
                    }
                    if (drives && party.Length > 0)
                    {
                        bool better = p.Answer > party[0].Answer;
                        SeeOther(better ? party[0] : p, stop.Stop, who);
                        if (!better)
                            continue;
                        party.Clear();
                    }
                    party.Add(p);
                }
                if (party.Length == 0)
                    return;
                for (int i = 0; i < party.Length; i++)
                    most = math.max(most, party[i].Until - party[i].Arrives);
                // The key is the first member's who is still at home. A member who went before (HolderSent) had the same roll of the household, so
                // the roll takes the household's first member in every case.
                key = FirstKey(people, key);
                bool open = aj.ScoreKnown != 0 && aj.WriteHeld == 0 && aj.RunsCounted > 0 && aj.CutOff == 0 && co.TargetLodges > 0 && co.LiftPeople != 0;
                bool wants = false;
                for (int i = 0; i < party.Length && !wants; i++)
                    wants = party[i].Answer > BusAnswer.NotToday;
                double roll = SkiBusPlanRules.DayRoll(key, DayKey);
                bool withTime = false;   // they would go if the day were long enough
                if (wants)
                {
                    wants = open && roll < BusChance(aj, co, hh, tourist, most, toStop, offer);
                    withTime = open && !wants && roll < BusChance(aj, co, hh, tourist, SkiBusPlanRules.EnoughSki, toStop, offer);
                }
                stop.Look.Blind |= !open;
                if (later > 0 && (drives && wants || !wants && !(roll < BusChance(aj, co, hh, tourist, math.max(most, mostLater), toStop, offer))))
                    later = thisRun = 0;
                if (drives)
                {
                    later = math.min(later, 1);
                    stop.Look.NoWayLater += math.min(thisRun, 1);
                    stop.Look.NoWayAnyTime += later;
                }
                else
                    stop.Look.WantingLater += thisRun;
                stop.Look.AnyTime += later;
                int spaces = who == CarGuest.Chooses ? SkiBusParkRules.Left(stop.Cars, stop.CarsKept, stop.CarsChose) : stop.Cars;
                if (drives && spaces <= 0)
                {
                    if (wants)
                        SeeCar(party[0].Citizen, stop.Stop, CarAnswer.NoSpace, who);
                    else
                        SeeCar(party[0].Citizen, stop.Stop, SkiBusParkRules.Of(SkiBusPlanRules.StaysHome(party[0].Answer, withTime)), who);
                    stop.Look.NoWay += wants && who == CarGuest.NoWay ? 1 : 0;
                    BusStops[s] = stop;
                    return;
                }
                int going = 0, adults = 0, planned = 0;
                bool sleepingChild = false;
                for (int i = 0; i < party.Length; i++)
                {
                    BusPerson p = party[i];
                    if (!wants)
                        p.Answer = SkiBusPlanRules.StaysHome(p.Answer, withTime);
                    going += p.Answer == BusAnswer.Planned ? 1 : 0;
                    adults += p.Answer == BusAnswer.Planned && p.Child == 0 ? 1 : 0;
                    sleepingChild |= p.Child != 0 && p.Answer == BusAnswer.Asleep;
                    party[i] = p;
                }
                double next = hour + 2.0 * SkiBusPlanRules.Turns * LeisureInterval / SkiDayRules.FramesPerHour;
                bool waits = sleepingChild && adults > 0 && next + way <= offer.Latest;
                int here = active[a] + aj.BeforeLoad;
                bool room = who == CarGuest.Chooses ? SkiBusParkRules.Left(co.CapacityCarless - here, stop.PlacesKept, chose[a]) > 0 : SkiDayRules.HasRoom(here + going - 1, co.CapacityCarless);
                BusAnswer all = going == 0 ? BusAnswer.Planned : waits ? BusAnswer.Early : offer.Seats < going ? offer.MoreSeats >= going ? BusAnswer.Early : BusAnswer.NoSeat
                    : !room || Claims.Length + Plans.Length + going > Tuning.ClaimsCap ? BusAnswer.NoRoom : BusAnswer.Planned;
                for (int i = 0; i < party.Length; i++)
                {
                    BusPerson p = party[i];
                    if (p.Answer == BusAnswer.Planned)
                        p.Answer = p.Child != 0 && adults == 0 ? BusAnswer.ChildAlone : all;
                    if (p.Answer == BusAnswer.Early)
                        stop.Look.Asking++;
                    bool noSeat = p.Answer == BusAnswer.Early || p.Answer == BusAnswer.NoSeat;
                    stop.Look.Wanting += !drives && noSeat ? 1 : 0;
                    stop.Look.NoWay += who == CarGuest.NoWay && noSeat ? 1 : 0;
                    stop.Look.WantingLater += !drives && p.Answer == BusAnswer.NoRoom ? 1 : 0;   // when somebody leaves the hill, he goes
                    if (who == CarGuest.NoWay && p.Answer == BusAnswer.NoRoom)
                    {
                        stop.Look.NoWayLater++;
                        stop.Look.NoWayAnyTime++;
                    }
                    stop.Look.AnyTime += who != CarGuest.Chooses && p.Answer == BusAnswer.NoRoom ? 1 : 0;
                    if (p.Answer == BusAnswer.Planned)
                    {
                        uint until = Now + (uint)(math.max(0.0, p.Until - hour) * SkiDayRules.FramesPerHour);
                        SkiDayClaim claim = BusClaim(p.Citizen, stop.Stop, stop.Sign, home.Building, Now, until, stop.Xz, SkiDayRules.DistanceXZ(home.Xz, stop.EndXz), TimeOfDay,
                                                     tourist ? SkiDayRules.GuestKind.Tourist : SkiDayRules.GuestKind.Resident);
                        claim.BusCar = (byte)who;
                        Plans.Add(new HolderPlan { Household = hh, SkippingWork = until, Claim = claim, BusCar = p.NeedsCar });
                        if (p.NeedsCar != 0)
                            Promise(promised, hh);
                        if (drives)
                        {
                            stop.Cars--;
                            stop.CarsChose += who == CarGuest.Chooses ? 1 : 0;
                            chose[a] += who == CarGuest.Chooses ? 1 : 0;
                        }
                        HolderSent.Add(p.Citizen);
                        active[a]++;
                        planned++;
                    }
                    if (drives)
                        SeeCar(p.Citizen, stop.Stop, SkiBusParkRules.Of(p.Answer), who);
                    if (who == CarGuest.Chooses || drives && p.Answer <= BusAnswer.NotToday)
                        continue;   // who could drive is not among the people without a seat
                    if (!BusSeen.TryGetValue(p.Citizen, out BusSeen seen) || SkiBusPlanRules.Replaces(p.Answer, seen.Answer))
                        BusSeen[p.Citizen] = new BusSeen { Stop = stop.Stop, Answer = p.Answer, Drives = (byte)(drives ? 1 : 0) };
                }
                BusStops[s] = stop;
                TakeSeats(stop.Home, planned, who == CarGuest.Chooses);
            }

            /// <summary>He found no seat on a bus and goes by other ways today: "No seat today" counts those who stayed at home.</summary>
            private void FoundAWay(Entity citizen)
            {
                if (BusSeen.TryGetValue(citizen, out BusSeen seen) && seen.Answer == BusAnswer.NoSeat)
                    BusSeen.Remove(citizen);
            }

            private void TakeSeats(Entity home, int people, bool chose)
            {
                for (int k = 0; k < BusStops.Length && people > 0; k++)
                    if (BusStops[k].Home == home)
                    {
                        BusStop its = BusStops[k];
                        its.Offer.Seats = math.max(0, its.Offer.Seats - people);
                        its.Passing.Seats = math.max(0, its.Passing.Seats - people);
                        its.Chose += chose ? people : 0;
                        its.Guests += people;
                        BusStops[k] = its;
                    }
            }

            /// <summary>Steps B and C, for a driver who goes skiing today at area <paramref name="a"/>: he parks at the nearest station that is not full and on his way, and takes the bus,
            /// when SkiBusParkRules.Judge says so. Then his seat and his space are taken and <paramref name="claim"/> replaces the one for the lodge. The caller
            /// sends him, and counts him as it would have. False: he travels as if there were no station. <paramref name="lotsFull"/>: no lot in his reach has
            /// room.</summary>
            private bool ParksAtStation(int a, Entity hh, Entity e, Entity home, float2 origin, float lodgeM, bool holdsParkedCar, bool lotsFull, uint ownDeadline, bool tourist, in TouristHousehold th,
                                        out SkiDayClaim claim)
            {
                claim = default;
                int s = -1;
                float stationM = float.PositiveInfinity;
                bool lastChoice = true;
                for (int k = 0; k < BusStops.Length; k++)
                {
                    float m = SkiDayRules.DistanceXZ(origin, BusStops[k].Xz);
                    bool full = BusStops[k].Full != 0 || !(m < lodgeM * SkiBusParkRules.OnWayShare);   // one that is not on his way is no better than a full one
                    if (BusStops[k].Parks == 0 || BusStops[k].Sign != Areas[a].Sign || !SkiBusParkRules.IsBetter(m, full, stationM, lastChoice))
                        continue;
                    s = k;
                    stationM = m;
                    lastChoice = full;
                }
                if (s < 0 || !HouseholdCitizens.TryGetBuffer(hh, out DynamicBuffer<HouseholdCitizen> people) || people.Length == 0)
                    return false;
                BusStop stop = BusStops[s];
                double hour = TimeOfDay * 24.0, way = SkiBusParkRules.DriveHours(stationM);
                double homeBy = hour + math.max(0, (int)(ownDeadline - Now)) / SkiDayRules.FramesPerHour;
                Offer offer = stop.For(1, hour, way, SkiBusParkRules.Spare(stationM, stop.Slow));
                BusAnswer bus = SkiBusPlanRules.Judge(offer, hour, way, homeBy, stop.Closes);
                if (tourist && th.m_LeavingTime != 0 && th.m_LeavingTime <= Now + (uint)((homeBy - hour) * SkiDayRules.FramesPerHour))
                    bus = BusAnswer.NoTimeHome;
                bool oneGoes = false, children = false;
                for (int k = 0; k < people.Length; k++)
                {
                    children |= IsChild(people[k].m_Citizen);
                    oneGoes |= DriverSeen.TryGetValue(people[k].m_Citizen, out DriverSeen other) && other.Answer == DriverAnswer.Parks ||
                              CarSeen.TryGetValue(people[k].m_Citizen, out CarSeen asked) && asked.Answer == CarAnswer.Planned;
                }
                DriverAnswer answer = SkiBusParkRules.Judge(new SkiBusParkRules.Driver
                {
                    LodgeM = lodgeM, StationM = stationM, Walks = BusHomeStop.ContainsKey(home), OneGoes = oneGoes, CarAway = holdsParkedCar && !CarNear(e, origin), LotsFull = lotsFull, Bus = bus,
                    Spaces = stop.Cars - stop.CarsFirst, Seats = SkiBusParkRules.SeatsLeft(offer.Seats, stop.First), Roll = SkiBusParkRules.DayRoll(FirstKey(people, 0UL), DayKey),
                    People = people.Length, Children = children,
                });
                if (!DriverSeen.TryGetValue(e, out DriverSeen seen) || seen.Answer != DriverAnswer.Parks)
                    DriverSeen[e] = new DriverSeen { Station = stop.Stop, Answer = answer };
                if (answer != DriverAnswer.Parks)
                    return false;
                uint until = Now + (uint)(math.max(0.0, math.min(stop.Closes, SkiBusPlanRules.SkiUntil(offer, way, homeBy)) - hour) * SkiDayRules.FramesPerHour);
                claim = BusClaim(e, stop.Stop, stop.Sign, home, Now, until, stop.Xz, SkiDayRules.DistanceXZ(origin, stop.EndXz), TimeOfDay,
                                 tourist ? SkiDayRules.GuestKind.Tourist : SkiDayRules.GuestKind.Resident);
                claim.BusCar = (byte)CarGuest.Driver;
                stop.Cars--;
                BusStops[s] = stop;
                TakeSeats(stop.Home, 1, chose: false);
                HolderSent.Add(e);   // step D asks nobody else of his household to drive
                return true;
            }

            /// <summary>The car that he keeps stands within a walk of here. A car farther away stays there, and he would come to the station without it.</summary>
            private bool CarNear(Entity e, float2 xz)
                => CarKeepers.TryGetEnabledComponent(e, out CarKeeper k) && Transforms.TryGetComponent(k.m_Car, out Game.Objects.Transform car) &&
                   SkiDayRules.DistanceXZ(car.m_Position.xz, xz) <= SkiBusPlanRules.WalkM;

            private ulong FirstKey(DynamicBuffer<HouseholdCitizen> people, ulong otherwise)
            {
                Entity e = people[0].m_Citizen;
                if (!EntityLookup.Exists(e))
                    return otherwise;
                EntityStorageInfo at = EntityLookup[e];
                if (!at.Chunk.Has(ref CitizenType))
                    return otherwise;
                Citizen citizen = at.Chunk.GetNativeArray(ref CitizenType)[at.IndexInChunk];
                return SkiPassDayRules.PersonKey(citizen.m_PseudoRandom, citizen.m_BirthDay) + 1UL;
            }

            /// <summary>The household's chance today: that of a leisure decision (Candidate's factors, no distance), with the way it has to travel.</summary>
            private double BusChance(in AreaJob aj, in ClaimOut co, Entity hh, bool tourist, double skiHours, double way, in Offer offer)
            {
                SkiDayRules.GuestKind who = tourist ? SkiDayRules.GuestKind.Tourist : SkiDayRules.GuestKind.Resident;
                bool holder = false;
                double share = 0.0;
                if (!tourist && SeasonPasses.TryGetComponent(hh, out SkiSeasonPass pass) &&
                    SkiMoneyRules.PassStandingOf(true, pass.m_SeasonKey, pass.m_Flags, SeasonKey) == SkiMoneyRules.PassStanding.Holder && ValidAt(aj, PassOf(hh, pass)))
                {
                    holder = true;
                    share = aj.HolderShare;
                }
                bool onPass = holder || tourist && DestPassAt(hh, aj, co.PriceTolerance);
                double p = SkiDayRules.Chance(who, aj.Attraction, 0.0, aj.OpenShare, aj.Powder, aj.Ticket, co.PriceTolerance, aj.SchoolFactor, 1.0, Knobs, onPass, aj.GroomFactor, aj.Worth,
                                              SkiBudgetRules.GuestWorth(aj.Worth, BudgetOf(hh, tourist)));
                // Of the specialties only the bus's own counts here: the others look at one skier, and here a whole household decides
                double word = aj.WordOfMouth * aj.StarDraw * SpecialtyRules.BusFactor(aj.Specialties, FreeCars(hh) == 0);
                p = SkiDayRules.WithRush(SkiDayRules.WithWordOfMouth(p, word), RushOf(who, aj));
                double worth = SkiBusPlanRules.TripWorth(skiHours, 2.0 * (way + offer.Walk) + offer.Up + math.min(offer.Home, offer.NightRide ? offer.Night : offer.Home));
                return tourist ? p * worth : SkiBusPlanRules.DayChance(p, share, worth);   // a tourist party decides once a day
            }

            /// <summary>At home, awake and with nothing to do gives Planned, and <paramref name="homeBy"/> = the hour by which he is home again (bedtime,
            /// or work or school).</summary>
            private BusAnswer BusFree(Entity hh, Entity e, Citizen citizen, in EntityStorageInfo at, Entity home, bool tourist, in TouristHousehold th, out double homeBy)
            {
                homeBy = 0.0;
                ArchetypeChunk chunk = at.Chunk;
                bool isWorker = Workers.TryGetComponent(e, out Worker worker);
                bool isStudent = Students.TryGetComponent(e, out Game.Citizens.Student student);
                if (!chunk.Has(ref CurrentBuildingType) || chunk.GetNativeArray(ref CurrentBuildingType)[at.IndexInChunk].m_CurrentBuilding != home)
                    return OnDuty(citizen, isWorker, worker, isStudent, student) ? BusAnswer.Duty : BusAnswer.Away;
                BusAnswer why = WhyNotFree(hh, e, citizen, home, chunk.GetBufferAccessor(ref TripType)[at.IndexInChunk].Length, isWorker, worker, isStudent, student, tourist, th);
                if (why != BusAnswer.Planned)
                    return why;
                if (!FreeMask.MatchesIgnoreFilter(chunk) ||
                    !SkiPassDayRules.ClearOfBehavior(chunk.GetSharedComponent(UpdateFrameType).m_Index, Now + (uint)LeisureInterval, BehaviorInterval, BehaviorOffset))
                    return BusAnswer.Busy;
                float duty = isWorker ? WorkerSystem.GetTimeToWork(citizen, worker, ref Economy, true).x
                    : isStudent ? StudentSystem.GetTimeToStudy(citizen, student, ref Economy).x : float.NaN;
                float2 sleep = CitizenBehaviorSystem.GetSleepTime(e, citizen, ref Economy, isWorker, worker, isStudent, student);
                uint own = OwnDeadline(e, citizen, SkiPassDayRules.LeisureDeadline(Now, TimeOfDay, sleep.x, duty));
                homeBy = TimeOfDay * 24.0 + math.max(0, (int)(own - Now)) / SkiDayRules.FramesPerHour;
                return BusAnswer.Planned;
            }
        }
    }
}
