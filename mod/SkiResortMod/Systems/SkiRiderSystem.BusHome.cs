// SkiRiderSystem.BusHome: the Ski Bus's guests on the way home. Way up: SkiRiderSystem.Bus.cs. Notes: EngineNotes/SkiRiderSystem.md.
//   up       m_BusUp knows who came by bus, from the hill to the end of his day (ski day, lunch, the lodge)
//   waits    his day ends in custody (EndDay), or the game leads him away, home or elsewhere (LookAtGuests): hidden, on a holding anchor at the lodge
//            a bus at the drop-off: he sets out from the lodge, hidden, and gets on when he has had the time to walk there
//   rides    as on the way up. At the stop he gets off, and the game walks him home
// No coach for him: out of custody at the lodge, home by the ways of the city. Nobody waits longer than MostHomeWait (EndsWait).
// Nothing new is saved: an anchor at a lodge is a guest who waits. Who still skis is found again by his home (SkiDaySystem.FindBusUp).

using System.Collections.Generic;
using Colossal.Entities;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using static System.FormattableString;
using BusView = SkiResortMod.Systems.SkiCoachSystem.BusView;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>A day in custody that ends this soon is over for a bus guest: he waits for the coach, not for his deadline.</summary>
        private const double DayEndsWithin = SkiBusRideRules.EndsWithin;

        /// <summary>The hour of the day line: the last ride home is over, the first guests are not up yet.</summary>
        private const double BusDaySaid = 6.0;

        /// <summary>One stop's day at the hill, for the log. Memory only.</summary>
        private sealed class BusDay
        {
            public int Up, Skied, Waited, ByCoach, OwnWay, Missed, Lost, TooLate;
            public int Cars, CarsTaken, CarsReturned, CarsGone, CarsLeft;                      // the cars that brought them to the stop (LookAtCars). CarsLeft: of CarsGone
            public readonly Dictionary<string, int> Ways = new Dictionary<string, int>();      // of OwnWay
            public readonly Dictionary<string, int> Errands = new Dictionary<string, int>();   // of Waited: what the game had planned instead of home
        }

        private static void CountOne(Dictionary<string, int> of, string what)
        {
            of.TryGetValue(what, out int n);
            of[what] = n + 1;
        }

        private static string Reasons(Dictionary<string, int> of)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> one in of)
                parts.Add($"{one.Key} {one.Value}");
            return parts.Count == 0 ? "" : $" ({string.Join(", ", parts)})";
        }

        private readonly Dictionary<Entity, BusWalker> m_BusUp = new Dictionary<Entity, BusWalker>();   // citizen -> he came by bus and is still at the hill
        private readonly List<BusWalker> m_BusUpScratch = new List<BusWalker>();
        private readonly Dictionary<Entity, uint> m_BusNoCoach = new Dictionary<Entity, uint>();   // stop -> no coach home since
        private readonly Dictionary<Entity, BusDay> m_BusDays = new Dictionary<Entity, BusDay>();
        private readonly List<GuestCar> m_BusCars = new List<GuestCar>();   // the parked cars of the guests who got to the hill
        private uint m_BusCarsAt;
        private uint m_BusSince;                 // the first step after the load
        private double m_BusLastHour = 24.0;
        private bool m_BusDaysSinceLoad = true;

        private void ForgetBusHome()
        {
            m_BusUp.Clear();
            m_BusNoCoach.Clear();
            m_BusDays.Clear();
            m_BusCars.Clear();
            m_BusCarsAt = 0;
            m_BusSince = 0;
            m_BusLastHour = 24.0;
            m_BusDaysSinceLoad = true;
        }

        private BusDay DayOfStop(Entity stop)
        {
            if (!m_BusDays.TryGetValue(stop, out BusDay day))
                m_BusDays[stop] = day = new BusDay();
            return day;
        }

        // ---------------------------------------------------------------- the cars at the stop

        /// <summary>A guest's car that stands near his stop. For the log only: the game itself takes every such car home (CitizenBehaviorSystem.ReleaseCar).</summary>
        private struct GuestCar
        {
            public Entity Citizen, Household, Car, Stop;
        }

        /// <summary>SkiDaySystem: he set out for the stop by car and is at the hill now. True: the car is parked near the stop.</summary>
        internal bool NoteCar(Entity citizen, Entity stop)
        {
            if (StopOfCar(citizen) != stop)
                return false;
            EntityManager.TryGetComponent(citizen, out HouseholdMember member);
            m_BusCars.Add(new GuestCar { Citizen = citizen, Household = member.m_Household, Car = EntityManager.GetComponentData<CarKeeper>(citizen).m_Car, Stop = stop });
            DayOfStop(stop).Cars++;
            return true;
        }

        /// <summary>What became of the cars: the keeper drives his, or he was home without it and the game took it to his home, or it is gone.
        /// The game deletes a parked car only together with its household.</summary>
        private void LookAtCars(uint now)
        {
            if (m_BusCars.Count == 0 || (int)(now - m_BusCarsAt) < 0)
                return;
            m_BusCarsAt = now + BusLookFrames;
            EntityManager em = EntityManager;
            for (int i = m_BusCars.Count - 1; i >= 0; i--)
            {
                GuestCar c = m_BusCars[i];
                Game.Vehicles.PersonalCar car = default;
                bool live = Live(c.Car) && em.TryGetComponent(c.Car, out car), his = live && car.m_Keeper == c.Citizen;
                if (his && em.HasComponent<Game.Vehicles.ParkedCar>(c.Car))
                    continue;
                BusDay day = DayOfStop(c.Stop);
                day.CarsTaken += his ? 1 : 0;
                day.CarsReturned += live && !his ? 1 : 0;
                day.CarsGone += live ? 0 : 1;
                day.CarsLeft += live || Live(c.Household) ? 0 : 1;
                m_BusCars.RemoveAt(i);
            }
        }

        // ---------------------------------------------------------------- the end of the ski day

        /// <summary>A ski day in custody ends in the ordinary way: a Ski Bus guest waits for his coach, everybody else is released.</summary>
        private void EndDay(Rider r, uint now, Entity spotStation = default, Entity spotHost = default, bool mayWait = true)
        {
            if (!mayWait || !WaitsForCoach(r, now))
                ReleaseRider(r, null, spotStation, spotHost, r.Day && SkiLiftDayRules.AtOrAfter(now, r.Deadline));
        }

        /// <summary>From his seat to a place at the lodge, without a walk in the open. False: his day is not over, he did not come by bus, or no coach
        /// comes for him.</summary>
        private bool WaitsForCoach(Rider r, uint now)
        {
            if (!r.Day || r.Outing || !m_BusUp.TryGetValue(r.Citizen, out BusWalker guest) ||
                !SkiLiftDayRules.AtOrAfter(now + (uint)(DayEndsWithin * SkiDayRules.FramesPerHour), r.Deadline) || !RiderLive(r))
                return false;
            BusView view = ViewOf(guest.Stop);
            Anchor a = view.Drives && Live(guest.Stop) && LodgeStands(view.Lodge) ? AnchorAt(view.Lodge, SkiCustodyRules.KindHoldingAnchor) : null;
            if (a == null)
                return false;
            EntityManager em = EntityManager;
            if (em.TryGetComponent(r.Citizen, out Leisure leisure) && leisure.m_TargetAgent == r.Lodge)
            {
                em.RemoveComponent<Leisure>(r.Citizen);   // perf-sync-ok: once per guest and day, at his change of seat, a structural change too
                m_VisitsEnded++;
            }
            m_CardBook.Release(r.Citizen, now);
            Forget(r);
            LeaveParty(r.Body);
            var home = new Rider
            {
                Body = r.Body, Citizen = r.Citizen, State = CustodyState.Bus, Home = true, Host = guest.Stop, Lodge = view.Lodge, HeldSince = now, ReadyAt = now,
            };
            Hand(home, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.Standing);
            m_BusRiders[home.Body] = home;
            m_BusAboard.Add(home.Citizen);
            EndsHisDay(home.Citizen, now);
            Hide(home);
            return true;
        }

        private void EndsHisDay(Entity citizen, uint now)
        {
            if (!m_BusUp.TryGetValue(citizen, out BusWalker guest))
                return;
            m_BusUp.Remove(citizen);
            BusDay day = DayOfStop(guest.Stop);
            day.Waited++;
            if (guest.Errand != null)
                CountOne(day.Errands, guest.Errand);
            if (guest.OffAt != 0 && now - guest.OffAt >= SkiDayRules.MinStayHours * SkiDayRules.FramesPerHour)
                day.Skied++;
        }

        /// <summary>The guests who are not in custody at the end of their day: the game leads them out of the lodge, and there they are taken.</summary>
        private void LookAtGuests(uint now)
        {
            if (m_BusUp.Count == 0)
                return;
            CallGuests(now);
            m_BusUpScratch.Clear();
            foreach (BusWalker w in m_BusUp.Values)
                if ((int)(now - w.LookAt) >= 0)
                    m_BusUpScratch.Add(w);
            foreach (BusWalker w in m_BusUpScratch)
            {
                bool done;
                try
                {
                    done = LookAtGuest(w, now);
                }
                catch (System.Exception e)
                {
                    if (!PutOut(w.Creature, "ski bus", e))
                        throw;
                    done = true;
                }
                if (done && m_BusUp.Remove(w.Citizen))
                {
                    BusDay day = DayOfStop(w.Stop);
                    day.OwnWay++;
                    if (day.OwnWay <= MostOwnWayLines)
                        Mod.Log.Info($"SkiBus [left] stop {SkiLog.Ent(w.Stop)}: guest {SkiLog.Ent(w.Citizen)} leaves the hill without the coach, {w.Way ?? "gone"}{WhereText(w)}; {HoursOr(w.OffAt, now)} h after he got off, {HoursOr(w.CalledAt, now)} h after the last call, {HoursOr(w.InsideSince, now)} h in a building next to the lodge");
                    CountOne(day.Ways, w.Way ?? "gone, or put out after an error");
                }
            }
        }

        private const int MostOwnWayLines = 5;   // per stop and day

        private static string HoursOr(uint since, uint now) => since == 0 ? "-" : Invariant($"{(now - since) / SkiDayRules.FramesPerHour:F1}");

        /// <summary>The coach goes home with everybody (SkiBusRideRules.CallsAll). Who has had his two hours skis his run to its end and comes. After a
        /// load nobody's arrival is known, so the two hours count from there.</summary>
        private void CallGuests(uint now)
        {
            int called = 0;
            foreach (BusWalker w in m_BusUp.Values)
            {
                if (w.CalledAt != 0 || now - (w.OffAt != 0 ? w.OffAt : m_BusSince) < SkiDayRules.MinStayHours * SkiDayRules.FramesPerHour || !ViewOf(w.Stop).Calls)
                    continue;
                w.CalledAt = math.max(1u, now);
                EndsNow(w.Citizen, now);
                called++;
            }
            if (called > 0)
                Mod.Log.Info($"SkiBus [last call] {called} guest(s) end their ski day for the coach home, at frame {now}");
        }

        /// <summary>No more leisure for him today: the game looks for a new one right after the last, at the lodge or in a bar, unless his cooldown runs
        /// (CitizenBehaviorSystem.DoLeisure). Then it sends him home.</summary>
        private void EndsNow(Entity citizen, uint now)
        {
            EntityManager em = EntityManager;
            uint pause = Game.Simulation.CitizenBehaviorSystem.kLeisureSeekerCooldownFrames;
            if (em.TryGetComponent(citizen, out LeisureSeekerCooldown cooldown) && !SkiLiftDayRules.AtOrAfter(cooldown.m_EndFrame, now + pause / 2u))
                em.SetComponentData(citizen, new LeisureSeekerCooldown { m_EndFrame = now + pause });
            if (em.TryGetComponent(citizen, out Leisure leisure) && !SkiLiftDayRules.AtOrAfter(now, leisure.m_LastPossibleFrame))
            {
                leisure.m_LastPossibleFrame = leisure.m_LastPossibleFrameSkippingWork = now;
                em.SetComponentData(citizen, leisure);
            }
            Entity body = em.TryGetComponent(citizen, out CurrentTransport transport) ? transport.m_CurrentTransport : Entity.Null;
            if (m_Riders.TryGetValue(body, out Rider r) && r.Day && !r.Outing && !SkiLiftDayRules.AtOrAfter(now, r.Deadline))
                r.Deadline = now;
            else if (m_OnCarrier.TryGetValue(body, out CarrierDay d) && d.Day && !d.Outing && !SkiLiftDayRules.AtOrAfter(now, d.Deadline))
            {
                d.Deadline = now;
                m_OnCarrier[body] = d;
            }
        }

        /// <summary>Somebody who came by bus is still at the hill.</summary>
        internal bool HasBusUp => m_InGame && !m_Disabled && m_BusUp.Count > 0;

        /// <summary>The guests whom a bus takes home once they are out of the lodge (SkiBusHomeTripSystem). Without a bus or a lodge the game's own
        /// way home stands.</summary>
        internal void CopyBusUp(NativeList<Entity> into)
        {
            if (m_Coaches == null)
                return;
            Entity stop = Entity.Null;
            bool comes = false;
            foreach (BusWalker w in m_BusUp.Values)
            {
                if (w.Stop != stop)
                {
                    stop = w.Stop;
                    BusView view = ViewOf(stop);
                    comes = view.Drives && Live(stop) && LodgeStands(view.Lodge);
                }
                if (comes)
                    into.Add(w.Citizen);
            }
        }

        /// <summary>True: he waits for the coach now (then EndsHisDay took him off the list), or he left the hill in another way (BusWalker.Way). He
        /// came without a car, so whatever the game has planned for him after his day waits until he is home: on foot it would be kilometers.</summary>
        private bool LookAtGuest(BusWalker w, uint now)
        {
            EntityManager em = EntityManager;
            if (m_BusAboard.Contains(w.Citizen) || !Live(w.Citizen) || !Live(w.Stop))
                return true;
            w.LookAt = now + BusLookFrames;
            if (em.HasComponent<EngagedInActivity>(w.Citizen))
                return false;   // on a lift, on a trail or at lunch
            if (w.CalledAt != 0)
                EndsNow(w.Citizen, now);
            bool free = em.TryGetComponent(w.Citizen, out Leisure leisure);
            if (free && IsOutingLodge(leisure.m_TargetAgent))
                w.Door = leisure.m_TargetAgent;
            if (free && (leisure.m_TargetAgent == Entity.Null || leisure.m_TargetAgent == w.Door))
            {
                w.InsideSince = 0;
                return false;
            }
            w.LookAt = now + BusLookFrames / 4u;   // his day is over: the game sends him away within its next looks
            if (em.TryGetComponent(w.Citizen, out CurrentBuilding inside) && inside.m_CurrentBuilding != Entity.Null)
            {
                w.SeenAt = 0;
                if (!IsOutingLodge(inside.m_CurrentBuilding))
                    return !ComesBack(w, inside.m_CurrentBuilding, now) && Left(w, "in another building", inside.m_CurrentBuilding);
                w.InsideSince = 0;
                w.Door = inside.m_CurrentBuilding;
                return false;
            }
            Entity c = em.TryGetComponent(w.Citizen, out CurrentTransport transport) ? transport.m_CurrentTransport : Entity.Null;
            if (!Live(c))
                return false;
            if (em.HasComponent<CurrentVehicle>(c))
                return Left(w, "in a car, a taxi or a bus of the city");
            if (!em.HasComponent<HumanCurrentLane>(c) || em.HasComponent<Unspawned>(c) || em.HasComponent<TripSource>(c) || em.HasComponent<Temp>(c) ||
                !em.HasComponent<Transform>(c) || !em.TryGetComponent(w.Citizen, out TravelPurpose purpose) || !free && purpose.m_Purpose == Purpose.Leisure)
                return false;
            if (!CanWait(purpose.m_Purpose))
                return Left(w, purpose.m_Purpose.ToString());
            float2 at = em.GetComponentData<Transform>(c).m_Position.xz;
            if (!em.TryGetComponent(w.Stop, out Transform stop) || !Live(w.Door) || !em.TryGetComponent(w.Door, out Transform door) ||
                math.distance(at, stop.m_Position.xz) < math.distance(at, door.m_Position.xz))
                return Left(w, "on foot, nearer the stop than the lodge");
            w.Creature = c;
            if (w.SeenAt == 0)
                w.SeenAt = math.max(1u, now);
            if (now - w.SeenAt >= SkiLiftDayRules.DoorWatchFrames)
                return Left(w, "on foot, no place could be given to him");
            w.Errand = purpose.m_Purpose == Purpose.GoingHome ? null : purpose.m_Purpose == SkiBusHomeTripSystem.LedOut ? "led out of the lodge" : purpose.m_Purpose.ToString();
            TakeAtDoor(w, now);
            return !m_BusUp.ContainsKey(w.Citizen);
        }

        /// <summary>He is in a building next to the lodge, a shop or a bar. His leisure there ends now, and when he comes out on foot he is taken like the
        /// others. The buses wait an hour for him (CountBuses). Later he waits for one at the lodge.</summary>
        private bool ComesBack(BusWalker w, Entity building, uint now)
        {
            EntityManager em = EntityManager;
            if (!Live(w.Door) || !em.TryGetComponent(building, out Transform at) || !em.TryGetComponent(w.Door, out Transform door) ||
                !em.TryGetComponent(w.Stop, out Transform stop) ||
                !SkiBusRideRules.IsAtLodge(math.distance(at.m_Position.xz, door.m_Position.xz), math.distance(at.m_Position.xz, stop.m_Position.xz)))
                return false;
            w.LookAt = now + BusLookFrames;
            if (w.InsideSince == 0)
            {
                w.InsideSince = math.max(1u, now);
                EndsNow(w.Citizen, now);
            }
            return HoursInside(w, now) < SkiBusRideRules.MostHomeWait;
        }

        private static double HoursInside(BusWalker w, uint now) => w.InsideSince == 0 ? 0.0 : (now - w.InsideSince) / SkiDayRules.FramesPerHour;

        /// <summary>Which building, how far from the lodge, and what the game has him do there.</summary>
        private string WhereText(BusWalker w)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetComponent(w.Where, out Transform at))
                return "";
            string far = em.TryGetComponent(w.Door, out Transform door) ? Invariant($"{math.distance(at.m_Position.xz, door.m_Position.xz):F0} m from the lodge") : "no lodge";
            string home = em.TryGetComponent(w.Citizen, out HouseholdMember family) && em.TryGetComponent(family.m_Household, out PropertyRenter rented) && rented.m_Property == w.Where ? ", his home" : "";
            string plan = em.TryGetComponent(w.Citizen, out TravelPurpose purpose) ? purpose.m_Purpose.ToString() : "no purpose";
            string leisure = em.TryGetComponent(w.Citizen, out Leisure free) ? $"leisure at {SkiLog.Ent(free.m_TargetAgent)}" : "no leisure";
            return $" ({SkiLog.Ent(w.Where)}, {far}{home}, {plan}, {leisure})";
        }

        private static bool Left(BusWalker w, string way, Entity where = default)
        {
            w.Way = way;
            w.Where = where;
            return true;
        }

        /// <summary>What a guest may put off until he is home. Not among them: a doctor, a shelter, the police, a move out of the city.</summary>
        private static bool CanWait(Purpose purpose)
        {
            switch (purpose)
            {
                case Purpose.GoingHome:
                case Purpose.Shopping:
                case Purpose.Leisure:
                case Purpose.Relaxing:
                case Purpose.Sightseeing:
                case Purpose.VisitAttractions:
                case Purpose.SendMail:
                case Purpose.GoingToWork:
                case Purpose.GoingToSchool:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>He came by this stop's coach, his day is over, and the game leads him home or to something that can wait.</summary>
        private bool GoesHome(Entity creature, Entity stop)
        {
            EntityManager em = EntityManager;
            return Live(creature) && em.TryGetComponent(creature, out Game.Creatures.Resident res) && res.m_Citizen != Entity.Null &&
                   m_BusUp.TryGetValue(res.m_Citizen, out BusWalker his) && his.Stop == stop && !em.HasComponent<EngagedInActivity>(res.m_Citizen) &&
                   em.TryGetComponent(res.m_Citizen, out TravelPurpose purpose) && CanWait(purpose.m_Purpose) &&
                   (em.TryGetComponent(res.m_Citizen, out Leisure leisure) ? leisure.m_TargetAgent != Entity.Null && !IsOutingLodge(leisure.m_TargetAgent) : purpose.m_Purpose != Purpose.Leisure);
        }

        // ---------------------------------------------------------------- waiting at the lodge

        private readonly Dictionary<Entity, int> m_BusHomeWalks = new Dictionary<Entity, int>();   // the stop that owns the buses -> the guests on the way from the lodge to its coach

        private void CountHomeWalks()
        {
            m_BusHomeWalks.Clear();
            foreach (Rider r in m_BusRiders.Values)
                if (r.WalksTo != Entity.Null)
                    CountHomeWalk(ViewOf(r.Host).Home, 1);
        }

        private void CountHomeWalk(Entity stop, int more)
        {
            m_BusHomeWalks.TryGetValue(stop, out int n);
            m_BusHomeWalks[stop] = n + more;
        }

        /// <summary>He is where the coach loads. A coach at the drop-off is a walk away: as many set out as it has seats, and only while it still waits for more
        /// (BusView.HomeBoards). They walk hidden, in custody at the lodge, so a coach that leaves or is gone leaves nobody on the road.</summary>
        private bool IsAtCoach(Rider r, in BusView view, uint now)
        {
            if (view.HomeStation == Entity.Null)
            {
                r.WalksTo = Entity.Null;
                return IsHisTurn(r, view.HomeCoach, view.Seats);
            }
            if (r.WalksTo == view.HomeStation)
            {
                if (!SkiLiftDayRules.AtOrAfter(now, r.ThereAt))
                    return false;
                CountHomeWalk(view.Home, -1);
                return true;
            }
            m_BusHomeWalks.TryGetValue(view.Home, out int walks);
            if (!view.HomeBoards || BusLoad(view.HomeCoach) + walks >= view.Seats || !IsHisTurn(r, view.HomeCoach, view.Seats - walks))
                return false;
            HasSeat(r, view.HomeCoach);
            r.WalksTo = view.HomeStation;
            r.ThereAt = now + (uint)(view.WalkH * SkiDayRules.FramesPerHour);
            CountHomeWalk(view.Home, 1);
            return false;
        }

        /// <summary>One guest who waits at the lodge. When no coach comes for him he goes home by the ways of the city. Not on his way to one that stands there.</summary>
        private void HomeStep(Rider r, in BusView view, uint now)
        {
            if (view.HomeCoach == Entity.Null)
                r.WalksTo = Entity.Null;   // it left without him: he is back at the lodge
            else if (IsAtCoach(r, view, now))
                GetOn(r, view.HomeCoach, view.Seats, now);
            if (r.Riding)
                return;
            bool over = IsOver(m_BusNoCoach, r.Host, view.Drives, now), walks = r.WalksTo != Entity.Null && !SkiLiftDayRules.AtOrAfter(now, r.ThereAt);
            if (!over && !SkiBusRideRules.EndsWait((now - r.ReadyAt) / SkiDayRules.FramesPerHour, walks, walks && m_Coaches.CanDrive(view.HomeCoach)))
            {
                Hide(r);
                return;
            }
            WalksOf(r.Host, now).FromHill++;
            DayOfStop(r.Host).Missed++;
            SendHome(r, AnchorHost(r));
        }

        private Entity AnchorHost(Rider r) => m_Anchors.TryGetValue(r.Vehicle, out Anchor a) ? a.Host : Entity.Null;

        /// <summary>The lodge where this stop's guests wait now.</summary>
        private bool LodgeOf(Entity stop, out Entity lodge)
        {
            lodge = m_Coaches != null ? ViewOf(stop).Lodge : Entity.Null;
            return LodgeStands(lodge);
        }

        // ---------------------------------------------------------------- after a load

        /// <summary>He waited at the lodge when the game was saved, or rode home in the coach of a route, and the stops are not known yet.</summary>
        private bool SeeksStop(Rider r) => r.Home && r.Host == Entity.Null && m_Simulation.frameIndex - r.HeldSince < 2u * BusOverFrames;

        /// <summary>He rides home and no stop of the route could be found for him: he gets off where the coach sleeps.</summary>
        private bool TakesOwner(Rider r)
        {
            if (r.Host != Entity.Null || !r.Home || !r.Riding || !EntityManager.TryGetComponent(AnchorHost(r), out Owner owner) || !IsUp(owner.m_Owner))
                return false;
            r.Host = owner.m_Owner;
            return true;
        }

        /// <summary>The stop near which his car is parked: he drove there and takes it home. Null: he has no car with him, or it stands elsewhere.</summary>
        internal Entity StopOfCar(Entity citizen)
        {
            EntityManager em = EntityManager;
            m_Coaches ??= World.GetExistingSystemManaged<SkiCoachSystem>();
            if (m_Coaches == null || !em.HasComponent<CarKeeper>(citizen) || !em.IsComponentEnabled<CarKeeper>(citizen))
                return Entity.Null;
            Entity car = em.GetComponentData<CarKeeper>(citizen).m_Car;
            if (!Live(car) || !em.HasComponent<Game.Vehicles.ParkedCar>(car) || !em.TryGetComponent(car, out Transform parked))
                return Entity.Null;
            Entity found = Entity.Null;
            float best = SkiBusParkRules.CarAtStopM;
            foreach (BusView view in m_Coaches.Views)
            {
                if (!Live(view.Stop) || !em.TryGetComponent(view.Stop, out Transform stop))
                    continue;
                float d = math.distance(parked.m_Position.xz, stop.m_Position.xz);
                if (d > best)
                    continue;
                best = d;
                found = view.Stop;
            }
            return found;
        }

        /// <summary>His stop is the one where his car stands, else the one nearest his home, when all of them are known. In a coach it is one of its route.</summary>
        private bool FindHisStop(Rider r)
        {
            EntityManager em = EntityManager;
            Entity home = m_Coaches.StopsKnown ? m_SkiDays.BusHomeOf(r.Citizen) : Entity.Null;
            if (home == Entity.Null || !em.TryGetComponent(home, out Transform at))
                return false;
            Entity byCar = StopOfCar(r.Citizen);
            float best = float.MaxValue;
            Entity route = r.Riding && em.TryGetComponent(AnchorHost(r), out Owner owner) ? owner.m_Owner : Entity.Null;
            foreach (BusView view in m_Coaches.Views)
            {
                if (route != Entity.Null && view.Home != route || !Live(view.Stop) || !em.TryGetComponent(view.Stop, out Transform stop))
                    continue;
                float d = view.Stop == byCar ? -1f : math.distance(at.m_Position.xz, stop.m_Position.xz);
                if (d >= best)
                    continue;
                best = d;
                r.Host = view.Stop;
            }
            return r.Host != Entity.Null;
        }

        /// <summary>SkiDaySystem, once per load: this guest is at the hill and lives at that stop, so he goes home by coach.</summary>
        internal void BusBack(Entity citizen, Entity stop, Entity lodge, uint until)
        {
            if (m_BusAboard.Contains(citizen) || m_BusUp.ContainsKey(citizen))
                return;
            m_BusUp[citizen] = new BusWalker { Citizen = citizen, Stop = stop, Door = lodge, Home = true, Until = until };
            DayOfStop(stop).Up++;
        }

        /// <summary>The citizens on a ski day in custody now: at a lift, on a trail, at lunch.</summary>
        internal void CopyDayGuests(List<Entity> into)
        {
            foreach (Rider r in m_Riders.Values)
                if (r.Day && !r.Outing)
                    into.Add(r.Citizen);
            foreach (CarrierDay d in m_OnCarrier.Values)
                if (d.Day && !d.Outing)
                    into.Add(d.Citizen);
        }

        // ---------------------------------------------------------------- the log

        /// <summary>A stop's people of this hour whom no coach takes, for the log.</summary>
        private sealed class BusWalks
        {
            public uint Since;
            public int FromStop, FromHill;
        }

        private readonly Dictionary<Entity, BusWalks> m_BusWalks = new Dictionary<Entity, BusWalks>();   // stop -> not said yet
        private readonly List<Entity> m_BusWalksSaid = new List<Entity>();

        private BusWalks WalksOf(Entity stop, uint now)
        {
            if (!m_BusWalks.TryGetValue(stop, out BusWalks walks))
                m_BusWalks[stop] = walks = new BusWalks { Since = now };
            return walks;
        }

        /// <summary>At most one line per stop and hour, an hour after the first of them.</summary>
        private void SayBusWalks(uint now, bool all)
        {
            if (m_BusWalks.Count == 0)
                return;
            m_BusWalksSaid.Clear();
            foreach (KeyValuePair<Entity, BusWalks> said in m_BusWalks)
            {
                BusWalks w = said.Value;
                if (!all && now - w.Since < SkiDayRules.FramesPerHour)
                    continue;
                Mod.Log.Info($"SkiBus [people] stop {SkiLog.Ent(said.Key)}, in one hour from frame {w.Since}: {w.FromStop} walked home from the stop (no coach, or none within {SkiBusPlanRules.MostStopWait:F0} h), " +
                             $"{w.FromHill} at the hill got no coach home and went by the ways of the city");
                m_BusWalksSaid.Add(said.Key);
            }
            foreach (Entity stop in m_BusWalksSaid)
                m_BusWalks.Remove(stop);
        }

        /// <summary>One line per stop and day: how its guests came home.</summary>
        private void SayBusDays()
        {
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            bool due = m_BusLastHour < BusDaySaid && hour >= BusDaySaid;
            m_BusLastHour = hour;
            if (!due)
                return;
            var counts = new Dictionary<Entity, BusCount>();
            CountBuses(counts);
            foreach (KeyValuePair<Entity, BusDay> said in m_BusDays)
            {
                BusDay d = said.Value;
                counts.TryGetValue(said.Key, out BusCount now);
                Mod.Log.Info(Invariant($"SkiBus [day] stop {SkiLog.Ent(said.Key)}{(m_BusDaysSinceLoad ? " since the load" : "")}: {d.Up} guests got off at the hill, {d.TooLate} came too late to ski and rode back, ") +
                             Invariant($"{d.Skied} were there for {SkiDayRules.MinStayHours:F0} hours or more, {d.Waited} waited for the coach home{Reasons(d.Errands)}, {d.ByCoach} got off at their stop. ") +
                             Invariant($"Without the coach: {d.OwnWay} left the lodge another way{Reasons(d.Ways)}, {d.Missed} got no coach, {d.Lost} lost their coach, stop or lodge. ") +
                             Invariant($"Still away: {now.Skiing + now.HomeWaiting + now.HomeLoaded + now.HomeRiding}"));
                int stand = m_BusCars.FindAll(c => c.Stop == said.Key).Count;
                if (d.Cars + d.CarsTaken + d.CarsReturned + d.CarsGone + stand > 0)
                    Mod.Log.Info($"SkiBus [cars] stop {SkiLog.Ent(said.Key)}, the evening: {d.Cars} guests at the hill came to the stop by car and parked near it. {d.CarsTaken} are back at their cars and drive, " +
                                 $"{d.CarsReturned} were home without the car and the game takes it to them, {d.CarsGone} cars are gone ({d.CarsLeft} of them with their whole household), {stand} still stand there");
            }
            m_BusDays.Clear();
            m_BusDaysSinceLoad = false;
        }
    }
}
