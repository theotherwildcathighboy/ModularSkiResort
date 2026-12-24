// Op "why": why does this citizen do what it does. `citizen=<id>` reads one person: purpose, home, work or school hours, car, time left, target,
// way of travel, cost and time. `near=x,z,radius` counts everybody on the way to a place; buildings and lines: Why.Building.cs. Read only.
// The hours come from the game's own rules (CitizenBehaviorSystem.DoLeisure and GetSleepTime, WorkerSystem, StudentSystem,
// decompile 1.7.0f1). A trip's cost exists only until the person leaves: TripNeededSystem.cs:1584 drops it, and `why` then reads the rest of
// the path instead. A mod's part adds its own numbers (WhyPersonExtra, WhyCrowdExtra). Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Creatures;
using Game.Economy;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const double WhyFramesPerDay = 262144.0;
        private const int WhyPathsRead = 300;   // paths read per `near` call: more people are counted, but their time left is a sample

        /// <summary>A person outside a building: what they do, where, and the path that is left.</summary>
        private struct WhyMove
        {
            public string Doing;
            public float3 At;
            public Entity Creature, PathOf;   // PathOf: the creature, or the car that carries its path
            public bool PathFailed;
        }

        private JObject WhyCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            if (args["citizen"] != null)
                return WhyCitizen(WhyPerson(ParseEntity((string)args["citizen"])));
            if (args["building"] != null)
                return WhyBuilding(args["building"] is JArray at ? string.Join(",", at.Select(v => Convert.ToString(((JValue)v).Value, System.Globalization.CultureInfo.InvariantCulture))) : (string)args["building"]);
            if (args["line"] != null)
                return WhyLine((string)args["line"]);
            float3? near = TransitNear(args["near"]);
            return near != null ? WhyNear(near.Value)
                : throw new ArgumentException("why: citizen=index:version, building=(an id, a prefab name or x,z), line=(a name), or near=x,z,radius (or an id or prefab name)");
        }

        /// <summary>The citizen behind a creature on the street or behind a car, so the id of what one sees works too.</summary>
        private Entity WhyPerson(Entity e)
        {
            if (EntityManager.HasComponent<Citizen>(e))
                return e;
            if (EntityManager.TryGetComponent(e, out Game.Creatures.Resident walker) && EntityManager.HasComponent<Citizen>(walker.m_Citizen))
                return walker.m_Citizen;
            if (EntityManager.TryGetComponent(e, out Game.Vehicles.PersonalCar car) && EntityManager.HasComponent<Citizen>(car.m_Keeper))
                return car.m_Keeper;
            throw new ArgumentException($"{NameAndId(e)} is no citizen, no person on the street and no car with a driver");
        }

        // ---- One citizen ----

        private JObject WhyCitizen(Entity citizen)
        {
            Citizen data = EntityManager.GetComponentData<Citizen>(citizen);
            Entity household = EntityManager.TryGetComponent(citizen, out HouseholdMember member) ? member.m_Household : Entity.Null;
            var words = new List<string>();
            var o = new JObject { ["text"] = null, ["citizen"] = EntityId(citizen), ["time"] = TimeState()["dateTime"] };

            string kind = (data.m_State & CitizenFlags.Tourist) != 0 ? "tourist" : (data.m_State & CitizenFlags.Commuter) != 0 ? "commuter" : "resident";
            o["kind"] = kind;
            o["age"] = data.GetAge().ToString();
            o["leisureCounter"] = data.GetLeisureCounter();   // 15 = had enough, 0 = in great need
            o["household"] = WhyHousehold(household);
            if (EntityManager.TryGetComponent(citizen, out HealthProblem ill))
                o["health"] = ill.m_Flags.ToString();

            string purpose = WhyPurpose(citizen, out string stage);
            o["purpose"] = purpose;
            o["stage"] = stage;
            words.Add($"{kind} {EntityId(citizen)} ({data.GetAge()}): {purpose}, {stage}");

            // Where now, where to
            bool outside = WhyOutside(citizen, out Entity creature);
            WhyMove move = outside ? WhyMoveOf(creature) : default;
            Entity building = EntityManager.TryGetComponent(citizen, out CurrentBuilding inside) ? inside.m_CurrentBuilding : Entity.Null;
            bool placed = outside || PlaceOf(building, out move.At);
            o["now"] = outside ? new JObject { ["doing"] = move.Doing, ["x"] = Math.Round(move.At.x), ["z"] = Math.Round(move.At.z), ["pathFailed"] = move.PathFailed } : PlaceRow(building);
            words.Add(outside ? move.Doing + (move.PathFailed ? ", PATH FAILED" : "") : building != Entity.Null ? "in " + NameAndId(building) : "in no building and not on the street");
            Entity target = WhyTarget(citizen, creature);
            JObject to = PlaceRow(target);
            if (to != null)
            {
                bool there = !outside && TopOwner(PlaceBuilding(target)) == TopOwner(building);
                string far = "";
                if (placed && PlaceOf(target, out float3 goal))
                {
                    to["kmAway"] = Math.Round(math.distance(goal.xz, move.At.xz) / 1000.0, 2);
                    far = there ? "" : $", {to["kmAway"]} km away";
                }
                words.Add((there ? "is there: " : "to ") + (string)to["name"] + far);
            }
            o["target"] = to;
            o["trip"] = WhyTrip(citizen, data, move, outside, words);

            Entity home = WhyHome(household, kind == "tourist", kind == "commuter");
            o["home"] = PlaceRow(home);
            if (home == Entity.Null)
                words.Add("no home");
            o["hours"] = WhyHours(citizen, data, words);
            o["car"] = WhyCar(citizen, household, words);
            WhyPersonExtra(citizen, household, kind == "tourist", words, o);
            o["text"] = string.Join("; ", words);
            return o;
        }

        /// <summary>The purpose, and how far it got: on it, next in the list, or still looking.</summary>
        private string WhyPurpose(Entity citizen, out string stage)
        {
            if (EntityManager.TryGetComponent(citizen, out TravelPurpose travel) && travel.m_Purpose != Purpose.None)
            {
                stage = EntityManager.HasComponent<CurrentTransport>(citizen) ? "on the way" : "at it";
                return travel.m_Purpose.ToString();
            }
            if (EntityManager.TryGetBuffer(citizen, true, out DynamicBuffer<TripNeeded> trips) && trips.Length > 0)
            {
                bool asked = EntityManager.TryGetComponent(citizen, out PathInformation path);
                stage = !asked ? "wants to leave" : (path.m_State & PathFlags.Pending) != 0 ? "waits for a path" : "has a path, about to leave";
                return trips[0].m_Purpose.ToString();
            }
            if (EntityManager.TryGetComponent(citizen, out Leisure leisure))
            {
                stage = leisure.m_TargetAgent == Entity.Null ? "looks for a place" : "has a place";
                return Purpose.Leisure.ToString();
            }
            if (EntityManager.HasComponent<AttendingMeeting>(citizen))
            {
                stage = "goes out with the household";
                return "Meeting";
            }
            stage = "nothing planned";
            return Purpose.None.ToString();
        }

        /// <summary>The street body's target, else the planned trip's, else the leisure target.</summary>
        private Entity WhyTarget(Entity citizen, Entity creature)
        {
            if (creature != Entity.Null && EntityManager.TryGetComponent(creature, out Target target) && target.m_Target != Entity.Null)
                return target.m_Target;
            if (EntityManager.TryGetComponent(citizen, out target) && target.m_Target != Entity.Null)
                return target.m_Target;
            if (EntityManager.TryGetBuffer(citizen, true, out DynamicBuffer<TripNeeded> trips) && trips.Length > 0 && trips[0].m_TargetAgent != Entity.Null)
                return trips[0].m_TargetAgent;
            return EntityManager.TryGetComponent(citizen, out Leisure leisure) ? leisure.m_TargetAgent : Entity.Null;
        }

        /// <summary>Is the citizen outside, with a body on the street or in a vehicle?</summary>
        private bool WhyOutside(Entity citizen, out Entity creature)
        {
            creature = EntityManager.TryGetComponent(citizen, out CurrentTransport transport) ? transport.m_CurrentTransport : Entity.Null;
            if (EntityManager.HasComponent<Game.Creatures.Resident>(creature) && !EntityManager.HasComponent<Deleted>(creature) && !EntityManager.HasComponent<CurrentBuilding>(citizen))
                return true;
            creature = Entity.Null;
            return false;
        }

        private WhyMove WhyMoveOf(Entity creature)
        {
            var move = new WhyMove { Doing = "walks", Creature = creature, PathOf = creature };
            PlaceOf(creature, out move.At);
            if (EntityManager.TryGetComponent(creature, out CurrentVehicle ride) && EntityManager.Exists(ride.m_Vehicle))
            {
                Entity lead = EntityManager.TryGetComponent(ride.m_Vehicle, out Controller controller) && controller.m_Controller != Entity.Null ? controller.m_Controller : ride.m_Vehicle;
                PlaceOf(ride.m_Vehicle, out move.At);
                bool ready = (ride.m_Flags & CreatureVehicleFlags.Ready) != 0;
                bool carries = false;   // a car or a taxi takes over the path of its passenger while it drives (PersonalCarAISystem.cs:589, TaxiAISystem.cs:1190)
                if (EntityManager.HasComponent<Bicycle>(lead))
                {
                    move.Doing = "cycles";
                    carries = true;
                }
                else if (EntityManager.HasComponent<Game.Vehicles.PersonalCar>(lead))
                {
                    move.Doing = ready ? "in a car" : "gets into a car";
                    carries = true;
                }
                else if (EntityManager.HasComponent<Game.Vehicles.Taxi>(lead))
                {
                    move.Doing = ready ? "in a taxi" : "gets into a taxi";
                    carries = true;
                }
                else
                {
                    move.Doing = (ready ? "rides " : "boards ") + (EntityManager.TryGetComponent(lead, out CurrentRoute route) && EntityManager.Exists(route.m_Route) ? TransitName(route.m_Route) : NameAndId(lead));
                }
                if (carries && EntityManager.TryGetBuffer(lead, true, out DynamicBuffer<PathElement> left) && left.Length > 0)
                    move.PathOf = lead;
            }
            else if ((EntityManager.GetComponentData<Game.Creatures.Resident>(creature).m_Flags & ResidentFlags.WaitingTransport) != 0)
            {
                string line = ReadPath(creature).Lines.FirstOrDefault();
                move.Doing = line == null ? "waits at a stop" : "waits for " + line;
            }
            const PathFlags bad = PathFlags.Failed | PathFlags.Stuck;
            move.PathFailed = (EntityManager.TryGetComponent(creature, out PathOwner own) && (own.m_State & bad) != 0) ||
                              (EntityManager.TryGetComponent(move.PathOf, out PathOwner carried) && (carried.m_State & bad) != 0);
            return move;
        }

        /// <summary>The trip. Before the start: the game's own answer with its cost, and the most this person pays for it. After the start: what is left.</summary>
        private JObject WhyTrip(Entity citizen, Citizen data, WhyMove move, bool outside, List<string> words)
        {
            if (outside)
            {
                PathReading path = ReadPath(move.PathOf, WhyWalkSpeed(move.Creature));
                JObject left = path.Row();
                left["what"] = "left";
                left["note"] = "the game drops the cost of a trip when it starts: `trip citizen=...` asks for it again from here";
                words.Add("left: " + path.Words());
                return left;
            }
            if (!EntityManager.TryGetComponent(citizen, out PathInformation info))
                return null;
            if ((info.m_State & PathFlags.Pending) != 0)
                return new JObject { ["what"] = "asked, no answer yet" };
            PathReading planned = ReadPath(citizen);
            JObject row = planned.Row();
            row["what"] = info.m_Destination == Entity.Null ? "no route" : "planned";
            row["cost"] = Math.Round(info.m_TotalCost);
            row["gameS"] = Math.Round(info.m_Duration);   // the game's time, without the waits at stops
            row["methods"] = info.m_Methods.ToString();
            Purpose purpose = EntityManager.TryGetBuffer(citizen, true, out DynamicBuffer<TripNeeded> trips) && trips.Length > 0 ? trips[0].m_Purpose
                : EntityManager.HasComponent<Leisure>(citizen) ? Purpose.Leisure : Purpose.None;
            TripPriorityParametersData priorities = One<TripPriorityParametersData>();
            double most = priorities.GetMaxCost(priorities.GetPriority(purpose, data));
            row["mostCost"] = Math.Round(most);
            words.Add(info.m_Destination == Entity.Null ? $"NO ROUTE for a cost of {most:0} or less" : $"plan: {planned.Words()}, cost {info.m_TotalCost:0} of at most {most:0}");
            return row;
        }

        private float WhyWalkSpeed(Entity creature)
        {
            return EntityManager.TryGetComponent(creature, out PrefabRef prefab) && EntityManager.TryGetComponent(prefab.m_Prefab, out HumanData human) && human.m_WalkSpeed > 0f
                ? human.m_WalkSpeed : PeopleWalkSpeed();
        }

        private JObject WhyHousehold(Entity household)
        {
            if (!EntityManager.TryGetComponent(household, out Household data))
                return null;
            return new JObject
            {
                ["id"] = EntityId(household),
                ["people"] = EntityManager.TryGetBuffer(household, true, out DynamicBuffer<HouseholdCitizen> people) ? people.Length : 0,
                ["money"] = EntityManager.TryGetBuffer(household, true, out DynamicBuffer<Resources> purse) ? EconomyUtils.GetResources(Resource.Money, purse) : 0,
                ["income"] = data.m_Income,
                ["rent"] = EntityManager.TryGetComponent(household, out PropertyRenter home) ? home.m_Rent : 0,
            };
        }

        /// <summary>The building the game sends the person home to (CitizenBehaviorSystem.cs:801-838): rented home, hotel, map edge, shelter.</summary>
        private Entity WhyHome(Entity household, bool tourist, bool commuter)
        {
            if (EntityManager.TryGetComponent(household, out PropertyRenter home))
                return home.m_Property;
            if (tourist)
                return EntityManager.TryGetComponent(household, out TouristHousehold guests) && EntityManager.TryGetComponent(guests.m_Hotel, out PropertyRenter hotel) ? hotel.m_Property : Entity.Null;
            if (commuter)
                return EntityManager.TryGetComponent(household, out CommuterHousehold from) ? from.m_OriginalFrom : Entity.Null;
            return EntityManager.TryGetComponent(household, out HomelessHousehold homeless) ? homeless.m_TempHome : Entity.Null;
        }

        /// <summary>Work or school, sleep, today off or not, and the time left before the next of them. A leisure trip carries its own limit.</summary>
        private JObject WhyHours(Entity citizen, Citizen data, List<string> words)
        {
            EconomyParameterData economy = One<EconomyParameterData>();
            bool isWorker = EntityManager.TryGetComponent(citizen, out Worker worker);
            bool isStudent = EntityManager.TryGetComponent(citizen, out Game.Citizens.Student student);
            uint frame = m_Simulation.frameIndex;
            float now = m_Time.normalizedTime;
            var o = new JObject();
            float2 busy = default;
            if (isWorker || isStudent)
            {
                busy = isWorker ? WorkerSystem.GetTimeToWork(data, worker, ref economy, true) : StudentSystem.GetTimeToStudy(data, student, ref economy);
                int people = EntityManager.TryGetComponent(m_City.City, out Population population) ? population.m_Population : 0;
                bool off = WorkerSystem.IsTodayOffDay(data, ref economy, frame, One<TimeData>(), people);   // the students' rule is the same roll
                Entity place = isWorker ? worker.m_Workplace : student.m_School;
                JObject row = PlaceRow(place) ?? new JObject();
                row["what"] = isWorker ? "work" : "school";
                if (isWorker)
                    row["shift"] = worker.m_Shift.ToString();
                row["leavesAt"] = WhyClock(busy.x);   // with the way there: the start less the last commute
                row["until"] = WhyClock(busy.y);
                row["offToday"] = off;
                o["work"] = row;
                words.Add($"{row["what"]} {row["leavesAt"]} to {row["until"]}" + (off ? ", off today" : ""));
            }
            float2 sleep = CitizenBehaviorSystem.GetSleepTime(citizen, data, ref economy, isWorker, worker, isStudent, student);
            o["sleep"] = $"{WhyClock(sleep.x)} to {WhyClock(sleep.y)}";
            double left = WhyUntil(now, sleep.x);
            string before = "sleep";
            if ((isWorker || isStudent) && WhyUntil(now, busy.x) < left)   // the game counts the hours of a day off too (CitizenBehaviorSystem.cs:535-548)
            {
                left = WhyUntil(now, busy.x);
                before = isWorker ? "work" : "school";
            }
            o["hoursLeft"] = Math.Round(left * 24.0, 1);
            o["before"] = before;
            if (EntityManager.TryGetComponent(citizen, out Leisure leisure))
            {
                double trip = ((double)leisure.m_LastPossibleFrame - frame) / WhyFramesPerDay * 24.0;
                o["leisureHoursLeft"] = Math.Round(trip, 1);
                words.Add($"{trip:0.0} h left for leisure (until {WhyClockAt(leisure.m_LastPossibleFrame)})");
            }
            else
            {
                words.Add($"{left * 24.0:0.0} h until {before}");
            }
            return o;
        }

        private static double WhyUntil(double now, double at) => at > now ? at - now : at - now + 1.0;

        private static string WhyClock(double day)
        {
            int minutes = (int)Math.Round((day - Math.Floor(day)) * 1440.0) % 1440;
            return $"{minutes / 60:00}:{minutes % 60:00}";
        }

        private string WhyClockAt(uint frame) => WhyClock(m_Time.normalizedTime + ((double)frame - m_Simulation.frameIndex) / WhyFramesPerDay);

        /// <summary>The car this person holds and where it is, else the household's cars: a free one stands without a keeper.</summary>
        private JObject WhyCar(Entity citizen, Entity household, List<string> words)
        {
            int cars = 0, free = 0;
            if (EntityManager.TryGetBuffer(household, true, out DynamicBuffer<OwnedVehicle> owned))
            {
                for (int i = 0; i < owned.Length; i++)
                {
                    if (!EntityManager.TryGetComponent(owned[i].m_Vehicle, out Game.Vehicles.PersonalCar car) || EntityManager.HasComponent<Bicycle>(owned[i].m_Vehicle))
                        continue;
                    cars++;
                    free += car.m_Keeper == Entity.Null ? 1 : 0;
                }
            }
            var o = new JObject { ["ofHousehold"] = cars, ["freeOfHousehold"] = free, ["holds"] = null };
            Entity held = EntityManager.HasComponent<CarKeeper>(citizen) && EntityManager.IsComponentEnabled<CarKeeper>(citizen)
                ? EntityManager.GetComponentData<CarKeeper>(citizen).m_Car : Entity.Null;
            if (!EntityManager.Exists(held))
            {
                words.Add(cars == 0 ? "no car" : $"holds no car ({free} of {cars} in the household free)");
                return o;
            }
            JObject row = PlaceRow(held);
            bool parked = EntityManager.TryGetComponent(held, out ParkedCar stands);
            row["parked"] = parked;
            if (parked)
                row["parkedAt"] = TopOwnerName(stands.m_Lane);
            o["holds"] = row;
            words.Add(parked ? $"car parked at {row["parkedAt"]} ({row["x"]}, {row["z"]})" : "car on the road");
            return o;
        }

        // ---- Everybody on the way to a place ----

        private JObject WhyNear(float3 near)
        {
            var purposes = new Dictionary<string, int>();
            var doing = new Dictionary<string, int>();
            var kinds = new Dictionary<string, int>();
            var targets = new Dictionary<string, int>();
            var km = new List<double>();
            var minutes = new List<double>();
            var slowest = new List<(double Minutes, string Text)>();
            var isNear = new Dictionary<Entity, bool>();   // many people share a target
            void Add(Dictionary<string, int> map, string key) => map[key] = (map.TryGetValue(key, out int n) ? n : 0) + 1;
            bool Near(Entity target)
            {
                if (target == Entity.Null)
                    return false;
                if (!isNear.TryGetValue(target, out bool yes))
                    isNear[target] = yes = PlaceOf(target, out float3 at) && math.distance(at.xz, near.xy) <= near.z;
                return yes;
            }

            // Outside: only citizens with a body on the street have a CurrentTransport
            var moving = new List<(Entity Citizen, Entity Creature, Entity Target)>();
            int there = 0;
            foreach (Entity citizen in WhyCitizens(new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<CurrentTransport>() }, null, ComponentType.ReadOnly<CurrentBuilding>()))
            {
                if (!WhyOutside(citizen, out Entity creature))
                    continue;
                Entity target = WhyTarget(citizen, creature);
                if (!Near(target))
                    continue;
                ResidentFlags flags = EntityManager.GetComponentData<Game.Creatures.Resident>(creature).m_Flags;
                if ((flags & (ResidentFlags.Arrived | ResidentFlags.Hangaround)) != 0)
                    there++;   // strolls on the grounds
                else
                    moving.Add((citizen, creature, target));
            }
            // Still inside another building: planned, or a leisure target set
            int planned = 0, insideThere = 0;
            foreach (Entity citizen in WhyCitizens(new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<CurrentBuilding>() },
                                                   new[] { ComponentType.ReadOnly<Leisure>(), ComponentType.ReadOnly<Target>() }))
            {
                Entity target = WhyTarget(citizen, Entity.Null);
                if (!Near(target))
                    continue;
                if (TopOwner(EntityManager.GetComponentData<CurrentBuilding>(citizen).m_CurrentBuilding) == TopOwner(PlaceBuilding(target)))
                    insideThere++;
                else
                    planned++;
            }

            int failed = 0, read = 0, step = math.max(1, (moving.Count + WhyPathsRead - 1) / WhyPathsRead);
            for (int i = 0; i < moving.Count; i++)
            {
                (Entity citizen, Entity creature, Entity target) = moving[i];
                CitizenFlags state = EntityManager.GetComponentData<Citizen>(citizen).m_State;
                Add(kinds, (state & CitizenFlags.Tourist) != 0 ? "tourist" : (state & CitizenFlags.Commuter) != 0 ? "commuter" : "resident");
                string purpose = WhyPurpose(citizen, out _);
                WhyMove move = WhyMoveOf(creature);
                Add(purposes, purpose);
                Add(doing, move.Doing);
                Add(targets, NameAndId(target));
                failed += move.PathFailed ? 1 : 0;
                double away = math.distance(move.At.xz, near.xy) / 1000.0;
                km.Add(away);
                if (i % step != 0)
                    continue;
                read++;
                PathReading path = ReadPath(move.PathOf, WhyWalkSpeed(creature));
                double left = path.Seconds * TransitClockMinutesPerSecond;
                minutes.Add(left);
                slowest.Add((left, $"{EntityId(citizen)} {purpose}: {move.Doing}, {away:0.0} km away, {path.Words()}"));
            }

            JObject Rows(Dictionary<string, int> map, int top = 12) =>
                new JObject(map.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal).Take(top).Select(r => new JProperty(r.Key, r.Value)));
            string Top(Dictionary<string, int> map) => string.Join(", ", map.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal).Take(5).Select(r => $"{r.Value} {r.Key}"));
            JObject spread = Spread(minutes);
            var extra = new JObject();
            string extraWords = "";
            WhyCrowdExtra(moving.Select(m => m.Citizen).ToList(), ref extraWords, extra);
            string text = $"{moving.Count} people on the way to within {near.z:0} m of {near.x:0},{near.y:0}" +
                (moving.Count == 0 ? "" : $" ({Top(kinds)}): {Top(doing)}; for {Top(purposes)}; {spread["p50"]} min on the clock left at the median, {spread["p90"]} for the slowest tenth") +
                extraWords + (failed > 0 ? $"; {failed} with a FAILED PATH" : "") +
                $"; {planned} more plan to come, {insideThere + there} are there";
            var reply = new JObject
            {
                ["text"] = text, ["time"] = TimeState()["dateTime"], ["onTheWay"] = moving.Count, ["planned"] = planned, ["there"] = insideThere + there,
                ["kind"] = Rows(kinds), ["purpose"] = Rows(purposes), ["doing"] = Rows(doing), ["target"] = Rows(targets),
                ["pathFailed"] = failed, ["kmAway"] = Spread(km), ["clockMinLeft"] = spread, ["pathsRead"] = read,
                ["slowest"] = new JArray(slowest.OrderByDescending(s => s.Minutes).Take(5).Select(s => s.Text)),
            };
            foreach (JProperty p in extra.Properties())
                reply[p.Name] = p.Value;
            return reply;
        }

        private Entity PlaceBuilding(Entity target) => EntityManager.TryGetComponent(target, out PropertyRenter renter) ? renter.m_Property : target;

        private List<Entity> WhyCitizens(ComponentType[] all, ComponentType[] any, params ComponentType[] none)
        {
            EntityQuery query = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = all, Any = any ?? Array.Empty<ComponentType>(),
                None = none.Concat(new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }).ToArray(),
            });
            try
            {
                using NativeArray<Entity> found = query.ToEntityArray(Allocator.Temp);
                return found.ToList();
            }
            finally
            {
                query.Dispose();
            }
        }
    }
}
