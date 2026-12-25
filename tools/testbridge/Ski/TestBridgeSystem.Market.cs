// Op "market": who the ski areas' guests are and what they can pay, in one read. Actions and arguments: ref/ops-ski.md. It writes no
// component, no setting and nothing into the save; the watch (`start`) is bridge memory. The mod's numbers come by reflection, and a field
// that a build does not have reads null, so the same op compares two builds. A snapshot is a sync point: one slow frame. A game month is
// one day, so the *LastMonth numbers of the hub rows right after midnight are the whole day before.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Economy;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const BindingFlags MarketAny = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly int[] MarketPrices = { 0, 40, 80, 100, 130, 160, 200, 220, 250, 300, 350, 400 };
        private static readonly double[] MarketBandsKm = { 1, 3, 7 };

        /// <summary>The hub row's fields a price test compares (ResortLiveStats). A field the build does not have is left out.</summary>
        private static readonly string[] MarketHubFields =
        {
            "Attraction", "AttractionFull", "OpenSharePct", "EfficiencyPct", "DayWorthPct", "AreaTicket", "PriceTolerance", "TicketGate",
            "GuestsThisMonth", "ResidentsThisMonth", "TouristsThisMonth", "TouristGroupsThisMonth", "GuestsLastMonth", "ResidentsLastMonth", "TouristsLastMonth",
            "TouristGroupsLastMonth", "PaidLastMonth", "TicketsLastMonth", "TicketIncomeMonth", "PriceTurnedThisMonth", "PriceTurnedLastMonth",
            "SkiDaysState", "SkiDaysSent", "SkiDaysThisMonth", "SkiDaysLastMonth", "IncomeMonth", "CostsMonth", "NetMonth", "LodgeIncomeMonth",
            "LessonIncomeMonth", "PassIncomeMonth", "PassIncomeSeason", "PassesSoldSeason", "PassesSoldMonth", "PassHoldersThisMonth", "PassHoldersLastMonth",
            "PassNow", "PassDemandPct", "PassEarly", "PassLimit", "PassesInForce", "Budgets",
        };

        private bool m_MarketOn;
        private int m_MarketEvery = 1024, m_MarketSamples;
        private uint m_MarketLastFrame;
        private JToken m_MarketStart;
        private readonly HashSet<string> m_MarketSeen = new HashSet<string>();
        private readonly List<MarketGuest> m_MarketGuests = new List<MarketGuest>();
        private readonly Dictionary<string, int[]> m_MarketOutings = new Dictionary<string, int[]>();   // target -> { outings, people, its attraction }

        private struct MarketGuest
        {
            public bool Tourist, OnPass;   // OnPass: the household holds a pass of this season
            public double Km;
            public int Income, Money;
        }

        private JObject MarketCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            double km = Math.Max(0.5, (double?)args["km"] ?? 7.0);
            switch ((string)args["action"] ?? "snapshot")
            {
                case "snapshot":
                    return MarketSnapshot(km);
                case "start":
                    m_MarketEvery = Math.Max(256, (int?)args["every"] ?? 1024);
                    m_MarketSeen.Clear();
                    m_MarketGuests.Clear();
                    m_MarketOutings.Clear();
                    m_MarketSamples = 0;
                    m_MarketDecisionPasses = 0;
                    m_MarketDecisions = null;
                    m_MarketStart = TimeState();
                    m_MarketOn = true;
                    MarketSample();
                    return new JObject { ["started"] = m_MarketStart, ["every"] = m_MarketEvery };
                case "read":
                {
                    JObject o = MarketSnapshot(km);
                    o["watch"] = MarketWatch();
                    return o;
                }
                case "stop":
                    m_MarketOn = false;
                    return new JObject { ["stopped"] = true, ["guests"] = m_MarketGuests.Count, ["samples"] = m_MarketSamples };
                case "lineTrust":
                    return MarketLineTrust((bool?)args["on"]);
                default:
                    throw new ArgumentException("action: snapshot, start, read, stop, lineTrust");
            }
        }

        /// <summary>The mod's switch for a comparison in one build (SkiDaySystem.m_LineTrustOn). It holds for the session, a load keeps it.</summary>
        private JObject MarketLineTrust(bool? on)
        {
            object days = MarketSystem("SkiDaySystem");
            FieldInfo f = days.GetType().GetField("m_LineTrustOn", MarketAny) ?? throw new InvalidOperationException("this build has no m_LineTrustOn");
            if (on != null)
                f.SetValue(days, on.Value);
            return new JObject { ["lineTrust"] = (bool)f.GetValue(days) };
        }

        private void TickMarket()
        {
            if (!m_MarketOn || m_City.City == Entity.Null || m_Simulation.frameIndex - m_MarketLastFrame < (uint)m_MarketEvery)
                return;
            try
            {
                MarketSample();
            }
            catch (Exception e)
            {
                Mod.Log.Warn("[market] sample failed, the watch is off: " + e);
                m_MarketOn = false;
            }
        }

        // ---- Snapshot ----

        private JObject MarketSnapshot(double km)
        {
            object days = MarketSystem("SkiDaySystem"), tickets = MarketSystem("SkiLiftTicketSystem"), score = MarketSystem("SkiResortAttractivenessSystem");
            var o = new JObject { ["frame"] = m_Simulation.frameIndex, ["time"] = TimeState(), ["city"] = MarketCity(), ["money"] = MarketEconomy() };
            o["daysToMidnight"] = Math.Round(1.0 - m_Time.normalizedTime + 0.01, 4);   // plus 14 minutes: the month has then rolled over
            JObject hub = MarketHubRows();
            var areas = new JArray();
            var signs = new List<Entity>();
            days.GetType().GetMethod("CopyAreaSigns", MarketAny).Invoke(days, new object[] { signs });
            signs.Sort((a, b) => a.Index - b.Index);
            var targets = new List<float2>();
            foreach (Entity sign in signs)
                areas.Add(MarketArea(days, tickets, score, sign, km, targets, hub));
            o["areas"] = areas;
            if (signs.Count == 0)
                o["note"] = "the ski days know no area yet: let the simulation run for a game hour";
            ((JObject)o["city"])["traffic"] = MarketTraffic(targets);
            o["touristParties"] = MarketTourists();
            o["attractions"] = MarketAttractions(targets);
            o["outingsNow"] = MarketOutingsNow();
            o["parkedCars"] = MarketParkedCars();
            return o;
        }

        private JObject MarketEconomy()
        {
            var o = new JObject();
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
            if (q.CalculateEntityCount() > 0)
            {
                EconomyParameterData e = q.GetSingleton<EconomyParameterData>();
                o["wages"] = new JArray(e.m_Wage0, e.m_Wage1, e.m_Wage2, e.m_Wage3, e.m_Wage4);
                o["unemploymentBenefit"] = e.m_UnemploymentBenefit;
                o["pension"] = e.m_Pension;
                o["familyAllowance"] = e.m_FamilyAllowance;
                o["touristPurseOffset"] = e.m_TouristInitialWealthOffset;
                o["touristPurseRange"] = e.m_TouristInitialWealthRange;
            }
            q.Dispose();
            return o;
        }

        private JObject MarketArea(object days, object tickets, object score, Entity sign, double km, List<float2> allTargets, JObject hub)
        {
            var o = new JObject { ["sign"] = $"{sign.Index}:{sign.Version}" };
            object price = tickets.GetType().GetMethod("AreaPriceOf", MarketAny).Invoke(tickets, new object[] { sign });
            object resolved = MarketField(price, "R");
            int ticket = Convert.ToInt32(MarketField(resolved, "Ticket"));
            object worthField = MarketField(price, "Worth");   // null on a build without the worth of a day
            double worth = worthField == null ? 1.0 : Convert.ToDouble(worthField);

            object[] scoreArgs = { sign, null };
            bool scored = (bool)score.GetType().GetMethod("TryGetAreaScore", MarketAny).Invoke(score, scoreArgs);
            object live = scored ? MarketField(scoreArgs[1], "Result") : null, full = scored ? MarketField(scoreArgs[1], "PresaleResult") : null;

            var xz = new NativeList<float2>(8, Allocator.TempJob);
            object inputs;
            string state;
            var targets = new List<float2>();
            try
            {
                object[] a = { sign, xz, null };
                state = days.GetType().GetMethod("TryCopyPresaleInputs", MarketAny).Invoke(days, a).ToString();
                inputs = a[2];
                for (int i = 0; i < xz.Length; i++)
                    targets.Add(xz[i]);
            }
            finally
            {
                xz.Dispose();
            }
            allTargets.AddRange(targets);
            int tolerance = state == "Ready" ? Convert.ToInt32(MarketField(inputs, "PriceTolerance")) : 0;
            object knobs = MarketField(inputs, "Knobs");

            o["prices"] = new JObject
            {
                ["ticket"] = ticket,
                ["passNow"] = MarketToken(MarketField(price, "SalePrice")),
                ["passDemand"] = MarketToken(MarketField(price, "Demand")),
                ["phase"] = MarketField(price, "Phase")?.ToString(),
                ["destinationFee"] = MarketToken(MarketField(price, "DestFee")),
                ["lesson"] = MarketToken(MarketField(price, "LessonPrice")),
                ["judgedTicket"] = MarketToken(MarketField(price, "Judged")),
                ["passTicket"] = MarketToken(MarketField(price, "PassTicket")),
                ["worth"] = MarketToken(worthField),
                ["tolerance"] = tolerance,
            };
            o["attraction"] = new JObject { ["now"] = MarketToken(MarketField(live, "Attraction")), ["fullyOpen"] = MarketToken(MarketField(full, "Attraction")) };
            o["room"] = new JObject
            {
                ["targets"] = state + ", " + targets.Count,
                ["fullDay"] = MarketToken(MarketField(inputs, "Room")),   // the least of trails, lodges and lifts: what the pass limit starts from
                ["trails"] = MarketToken(MarketField(full, "RunsCapacity")),
                ["lifts"] = MarketLifts(days, sign),
            };
            o["acceptPct"] = MarketAccept(tolerance, worth);
            o["passes"] = MarketPasses(tickets, price, sign);
            o["households"] = MarketHouseholds(targets, km, Convert.ToInt32(MarketField(full, "Attraction") ?? 0), knobs, worth);
            o["skiDays"] = MarketSkiDays(days, sign);
            o["hub"] = hub[$"{sign.Index}:{sign.Version}"];
            return o;
        }

        /// <summary>What every lift of the area carries in a day, also the closed ones. Null on a build without the pass limit.</summary>
        private static JToken MarketLifts(object days, Entity sign)
        {
            MethodInfo people = days.GetType().GetMethods(MarketAny).FirstOrDefault(m => m.Name == "LiftPeopleOf" && m.GetParameters().Length == 3);
            object map = MarketField(days, "m_AreaOfSign");   // a NativeParallelHashMap<Entity, int>
            object[] find = { sign, 0 };
            if (people == null || !(bool)map.GetType().GetMethod("TryGetValue").Invoke(map, find))
                return null;
            object area = MarketItem(MarketField(days, "m_Areas"), (int)find[1]);
            int start = Convert.ToInt32(MarketField(area, "StationStart")), count = Convert.ToInt32(MarketField(area, "StationCount"));
            return MarketToken(people.Invoke(people.IsStatic ? null : days, new object[] { start, start + count, true }));
        }

        /// <summary>The share of guests with an average budget who accept each ticket price at this area: ski days and tourist groups, percent.</summary>
        private static JObject MarketAccept(int tolerance, double worth)
        {
            Type rules = FindTypeByName("SkiResortMod.Systems.SkiDayRules");
            JObject Row(string name)
            {
                MethodInfo now = rules.GetMethod(name, MarketAny, null, new[] { typeof(int), typeof(int), typeof(double) }, null);
                MethodInfo old = rules.GetMethod(name, MarketAny, null, new[] { typeof(int), typeof(int) }, null);
                var row = new JObject();
                foreach (int p in MarketPrices)
                    row[p.ToString()] = Math.Round(100.0 * (double)(now != null ? now.Invoke(null, new object[] { p, tolerance, worth }) : old.Invoke(null, new object[] { p, tolerance })), 1);
                return row;
            }
            return new JObject { ["skiDays"] = Row("PriceFactor"), ["touristGroups"] = Row("PartyPriceFactor") };
        }

        /// <summary>This season's passes, counted from the households' own records.</summary>
        private JObject MarketPasses(object tickets, object price, Entity sign)
        {
            Type pass = FindTypeByName("SkiResortMod.Systems.SkiSeasonPass"), area = FindTypeByName("SkiResortMod.Systems.SkiSeasonPassArea");
            int season = Convert.ToInt32(MarketField(price, "Season")), here = 0, people = 0, elsewhere = 0, goodHere = 0, declined = 0;
            object prices = MarketField(price, "R");
            bool onDefault = Convert.ToInt32(MarketField(prices, "OnDefault")) != 0;
            int early = Convert.ToInt32(MarketField(MarketField(prices, "Plan"), "Early"));
            MethodInfo valid = FindTypeByName("SkiResortMod.Systems.SkiPassPlanRules")?.GetMethod("PassValidAt", MarketAny);
            bool priced = valid != null && valid.GetParameters().Length == 8;   // 4 before the price of a pass counted
            bool locked = Convert.ToInt32(MarketField(prices, "Locked")) != 0;
            var paid = new List<double>();
            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly(pass) },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            MethodInfo getPass = s_GetComponent.MakeGenericMethod(pass), getArea = s_GetComponent.MakeGenericMethod(area);
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in es)
                {
                    object p = getPass.Invoke(EntityManager, new object[] { e });
                    if (Convert.ToInt32(MarketField(p, "m_SeasonKey")) != season)
                        continue;
                    object sold = EntityManager.HasComponent(e, ComponentType.ReadOnly(area)) ? getArea.Invoke(EntityManager, new object[] { e }) : null;
                    bool ours = sold != null && (Entity)MarketField(sold, "m_Sign") == sign;
                    if (Convert.ToInt32(MarketField(p, "m_Flags")) != 0)
                        declined += ours ? 1 : 0;
                    else if (!ours)
                    {
                        elsewhere++;
                        byte flags = sold == null ? (byte)0 : Convert.ToByte(MarketField(sold, "m_Flags"));
                        object[] ask = priced ? new object[] { sold != null, flags, false, sold != null && !EntityManager.Exists((Entity)MarketField(sold, "m_Sign")), onDefault, locked, Convert.ToInt32(MarketField(p, "m_PricePaid")), early }
                                              : new object[] { sold != null, flags, false, onDefault };
                        goodHere += valid != null && (bool)valid.Invoke(null, ask) ? 1 : 0;
                    }
                    else
                    {
                        here++;
                        people += EntityManager.HasBuffer<HouseholdCitizen>(e) ? EntityManager.GetBuffer<HouseholdCitizen>(e, true).Length : 0;
                        paid.Add(Convert.ToInt32(MarketField(p, "m_PricePaid")));
                    }
                }
            }
            q.Dispose();
            var o = new JObject { ["season"] = season, ["inForce"] = here, ["people"] = people, ["ofOtherAreas"] = elsewhere, ["ofOtherAreasGoodHere"] = goodHere, ["early"] = early, ["declinedHouseholds"] = declined, ["paid"] = Spread(paid) };
            MethodInfo limit = tickets.GetType().GetMethod("PassLimitOf", MarketAny);
            if (limit != null)
            {
                var a = new object[limit.GetParameters().Length];   // 4 before the limit said what sets it, 5 since
                a[0] = sign;
                a[1] = price;
                limit.Invoke(tickets, a);
                o["limit"] = (int)a[2];              // -1 = no sale run since the load, or no limit known
                o["countedBySale"] = (int)a[3];
                if (a.Length > 4)
                    o["limitBy"] = a[4].ToString();
            }
            return o;
        }

        /// <summary>The resident households within <paramref name="km"/> of the area's nearest target lodge, and how many of them hit the
        /// residents' cap on a normal day (fully open, no powder, before the price).</summary>
        private JObject MarketHouseholds(List<float2> targets, double km, int attraction, object knobs, double worth)
        {
            var o = new JObject { ["km"] = km };
            if (targets.Count == 0)
            {
                o["note"] = "no lodge takes arrivals";
                return o;
            }
            Type rules = FindTypeByName("SkiResortMod.Systems.SkiDayRules");
            MethodInfo distance = rules.GetMethods(MarketAny).First(m => m.Name == "DistanceFactor" && m.GetParameters().Length == 2);
            double cap = Convert.ToDouble(rules.GetField("ResidentCap", MarketAny).GetValue(null)) * worth;
            int locals = Convert.ToInt32(MarketField(knobs, "LocalsPct")), reach = Convert.ToInt32(MarketField(knobs, "ReachKm"));
            var income = new List<double>();
            var rent = new List<double>();
            var size = new List<double>();
            var money = new List<double>();
            var left = new List<double>();
            int bands = MarketBandsKm.Length;
            int[] households = new int[bands + 1], people = new int[bands + 1], capped = new int[bands + 1];
            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Household>(), ComponentType.ReadOnly<PropertyRenter>(), ComponentType.ReadOnly<HouseholdCitizen>(), ComponentType.ReadOnly<Resources>() },
                None = new[] { ComponentType.ReadOnly<TouristHousehold>(), ComponentType.ReadOnly<CommuterHousehold>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in es)
                {
                    PropertyRenter home = EntityManager.GetComponentData<PropertyRenter>(e);
                    if (home.m_Property == Entity.Null || !EntityManager.HasComponent<Transform>(home.m_Property))
                        continue;
                    float2 at = EntityManager.GetComponentData<Transform>(home.m_Property).m_Position.xz;
                    double d = targets.Min(t => (double)math.distance(t, at)) / 1000.0;
                    if (d > km)
                        continue;
                    int n = EntityManager.GetBuffer<HouseholdCitizen>(e, true).Length;
                    int inc = EntityManager.GetComponentData<Household>(e).m_Income;
                    income.Add(inc);
                    rent.Add(home.m_Rent);
                    left.Add(inc - home.m_Rent);
                    size.Add(n);
                    money.Add(EconomyUtils.GetResources(Resource.Money, EntityManager.GetBuffer<Resources>(e, true)));
                    int band = 0;
                    while (band < bands && d > MarketBandsKm[band])
                        band++;
                    households[band]++;
                    people[band] += n;
                    if (locals / 100.0 * attraction / 100.0 * (double)distance.Invoke(null, new object[] { d, reach }) > cap)
                        capped[band] += n;
                }
            }
            q.Dispose();
            o["income"] = Spread(income);
            o["rent"] = Spread(rent);
            o["incomeAfterRent"] = Spread(left);
            o["size"] = Spread(size);
            o["money"] = Spread(money);
            o["capPct"] = Math.Round(100.0 * cap, 1);
            var byKm = new JArray();
            for (int i = 0; i <= bands; i++)
            {
                if (households[i] > 0)
                    byKm.Add(new JObject { ["km"] = MarketBand(i), ["households"] = households[i], ["people"] = people[i], ["peopleAtCap"] = capped[i] });
            }
            o["byDistance"] = byKm;
            return o;
        }

        private JObject MarketTourists()
        {
            var money = new List<double>();
            var size = new List<double>();
            var each = new List<double>();
            int hotel = 0, leaving = 0;
            foreach (Entity e in TourHouseholds(out hotel, out Dictionary<Entity, int> sizes))
            {
                if (sizes[e] == 0 || !EntityManager.HasBuffer<Resources>(e))
                    continue;
                double m = EconomyUtils.GetResources(Resource.Money, EntityManager.GetBuffer<Resources>(e, true));
                money.Add(m);
                size.Add(sizes[e]);
                each.Add(m / sizes[e]);
                if (EntityManager.HasComponent<Game.Agents.MovingAway>(e))
                    leaving++;
            }
            return new JObject { ["withHotel"] = hotel, ["leaving"] = leaving, ["size"] = Spread(size), ["money"] = Spread(money), ["moneyPerPerson"] = Spread(each) };
        }

        /// <summary>The attractions a tourist on an outing can choose, best first, with the distance to our nearest lodge.</summary>
        private JArray MarketAttractions(List<float2> targets)
        {
            var rows = new List<KeyValuePair<int, string>>();
            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<AttractivenessProvider>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Destroyed>() },
            });
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in es)
                {
                    int a = EntityManager.GetComponentData<AttractivenessProvider>(e).m_Attractiveness;
                    string away = "";
                    if (targets.Count > 0 && EntityManager.HasComponent<Transform>(e))
                    {
                        float2 at = EntityManager.GetComponentData<Transform>(e).m_Position.xz;
                        away = $", {targets.Min(t => math.distance(t, at)) / 1000.0:0.0} km from our lodges";
                    }
                    rows.Add(new KeyValuePair<int, string>(a, $"{a} {NameAndId(e)}{away}"));
                }
            }
            q.Dispose();
            var o = new JArray { $"{rows.Count} in the city, {rows.Count(r => r.Key > 0)} above 0" };
            foreach (KeyValuePair<int, string> r in rows.OrderByDescending(r => r.Key).Take(20))
                o.Add(r.Value);
            return o;
        }

        // ---- Tourist outings and ski-day guests ----

        /// <summary>Every tourist outing that has a target now: meeting, target and people.</summary>
        private List<(Entity Meeting, Entity Target, int People)> MarketMeetings()
        {
            var list = new List<(Entity, Entity, int)>();
            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<CoordinatedMeeting>(), ComponentType.ReadOnly<CoordinatedMeetingAttendee>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in es)
                {
                    CoordinatedMeeting m = EntityManager.GetComponentData<CoordinatedMeeting>(e);
                    if (m.m_Target == Entity.Null || m.m_Status == MeetingStatus.Done || !EntityManager.Exists(m.m_Target))
                        continue;
                    DynamicBuffer<CoordinatedMeetingAttendee> party = EntityManager.GetBuffer<CoordinatedMeetingAttendee>(e, true);
                    int tourists = 0;
                    for (int i = 0; i < party.Length; i++)
                    {
                        Entity c = party[i].m_Attendee;
                        if (EntityManager.HasComponent<Citizen>(c))
                            tourists += (EntityManager.GetComponentData<Citizen>(c).m_State & CitizenFlags.Tourist) != 0 ? 1 : 0;
                        else if (EntityManager.HasComponent<TouristHousehold>(c) && EntityManager.HasBuffer<HouseholdCitizen>(c))
                            tourists += EntityManager.GetBuffer<HouseholdCitizen>(c, true).Length;
                    }
                    if (tourists > 0)
                        list.Add((e, m.m_Target, tourists));
                }
            }
            q.Dispose();
            return list;
        }

        private JArray MarketOutingsNow()
        {
            var map = new Dictionary<string, int[]>();
            foreach ((Entity Meeting, Entity Target, int People) m in MarketMeetings())
                MarketCount(map, m.Target, m.People);
            return MarketOutingRows(map);
        }

        private void MarketCount(Dictionary<string, int[]> map, Entity target, int people)
        {
            string key = NameAndId(target);
            if (!map.TryGetValue(key, out int[] n))
                map[key] = n = new int[3];
            n[0]++;
            n[1] += people;
            n[2] = EntityManager.HasComponent<AttractivenessProvider>(target) ? EntityManager.GetComponentData<AttractivenessProvider>(target).m_Attractiveness : -1;
        }

        private static JArray MarketOutingRows(Dictionary<string, int[]> map)
            => new JArray(map.OrderByDescending(kv => kv.Value[1]).Select(kv => new JObject
            {
                ["target"] = kv.Key, ["outings"] = kv.Value[0], ["people"] = kv.Value[1], ["attraction"] = kv.Value[2],
            }).ToArray());

        /// <summary>One look of the watch: the ski-day guests and the outings it has not counted yet.</summary>
        private void MarketSample()
        {
            m_MarketLastFrame = m_Simulation.frameIndex;
            m_MarketSamples++;
            foreach ((Entity Meeting, Entity Target, int People) m in MarketMeetings())
            {
                if (m_MarketSeen.Add($"m{m.Meeting.Index}:{m.Meeting.Version}>{m.Target.Index}:{m.Target.Version}"))
                    MarketCount(m_MarketOutings, m.Target, m.People);
            }
            object days = MarketSystem("SkiDaySystem");
            ((JobHandle)MarketField(days, "m_PassHandle")).Complete();   // the mod's own readers of the list do the same
            MarketSampleDecisions(days);
            object claims = MarketField(days, "m_Claims");
            int count = Convert.ToInt32(claims.GetType().GetProperty("Length").GetValue(claims));
            object tickets = MarketSystem("SkiLiftTicketSystem");
            for (int i = 0; i < count; i++)
            {
                object c = MarketItem(claims, i);
                Entity citizen = (Entity)MarketField(c, "Citizen");
                if (!m_MarketSeen.Add($"c{citizen.Index}:{citizen.Version}@{MarketField(c, "ClaimFrame")}"))
                    continue;
                var g = new MarketGuest { Tourist = MarketField(c, "Kind").ToString() != "0", Km = Convert.ToDouble(MarketField(c, "DistanceM")) / 1000.0 };
                if (EntityManager.Exists(citizen) && EntityManager.HasComponent<HouseholdMember>(citizen))
                {
                    Entity h = EntityManager.GetComponentData<HouseholdMember>(citizen).m_Household;
                    if (EntityManager.HasComponent<Household>(h) && EntityManager.HasBuffer<Resources>(h))
                    {
                        g.Income = EntityManager.GetComponentData<Household>(h).m_Income;
                        g.Money = EconomyUtils.GetResources(Resource.Money, EntityManager.GetBuffer<Resources>(h, true));
                        g.OnPass = !g.Tourist && MarketHoldsPass(tickets, (Entity)MarketField(c, "Sign"), h);
                    }
                }
                m_MarketGuests.Add(g);
            }
        }

        /// <summary>The household holds a pass of the season this ski area is in.</summary>
        private bool MarketHoldsPass(object tickets, Entity sign, Entity household)
        {
            Type pass = FindTypeByName("SkiResortMod.Systems.SkiSeasonPass");
            if (!EntityManager.HasComponent(household, ComponentType.ReadOnly(pass)))
                return false;
            object p = s_GetComponent.MakeGenericMethod(pass).Invoke(EntityManager, new object[] { household });
            object price = tickets.GetType().GetMethod("AreaPriceOf", MarketAny).Invoke(tickets, new object[] { sign });
            return Convert.ToInt32(MarketField(p, "m_Flags")) == 0 && Convert.ToInt32(MarketField(p, "m_SeasonKey")) == Convert.ToInt32(MarketField(price, "Season"));
        }

        private JObject MarketWatch()
        {
            JObject Side(bool tourist)
            {
                List<MarketGuest> side = m_MarketGuests.Where(g => g.Tourist == tourist).ToList();
                var byKm = new JObject();
                for (int i = 0; i <= MarketBandsKm.Length; i++)
                    byKm[MarketBand(i)] = side.Count(g => g.Km <= (i < MarketBandsKm.Length ? MarketBandsKm[i] : double.MaxValue) && (i == 0 || g.Km > MarketBandsKm[i - 1]));
                return new JObject
                {
                    ["sent"] = side.Count, ["onPass"] = side.Count(g => g.OnPass), ["byDistance"] = byKm, ["km"] = Spread(side.Select(g => g.Km).ToList()),
                    ["income"] = tourist ? null : Spread(side.Select(g => (double)g.Income).ToList()), ["money"] = Spread(side.Select(g => (double)g.Money).ToList()),
                };
            }
            return new JObject
            {
                ["on"] = m_MarketOn, ["from"] = m_MarketStart, ["samples"] = m_MarketSamples, ["decisions"] = m_MarketDecisions, ["residents"] = Side(false), ["tourists"] = Side(true),
                ["outings"] = MarketOutingRows(m_MarketOutings),
            };
        }

        // ---- Helpers ----

        private JObject MarketHubRows()
        {
            var o = new JObject();
            object stats = MarketSystem("SkiResortStatsSystem");
            if (!(MarketField(stats, "m_ResortLive") is IEnumerable rows))
                return o;
            foreach (object row in rows)
            {
                Entity sign = (Entity)MarketField(row, "Sign");
                var r = new JObject();
                foreach (string f in MarketHubFields)
                {
                    object v = MarketField(row, f);
                    if (v != null)
                        r[f] = MarketToken(v);
                }
                o[$"{sign.Index}:{sign.Version}"] = r;
            }
            return o;
        }

        private object MarketSystem(string name)
        {
            Type t = FindTypeByName("SkiResortMod.Systems." + name) ?? throw new InvalidOperationException(name + " not found (is the ski mod loaded?)");
            return World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException(name + " is not registered");
        }

        private static object MarketField(object of, string name) => of?.GetType().GetField(name, MarketAny)?.GetValue(of);

        private static object MarketItem(object list, int index) => list.GetType().GetProperty("Item").GetValue(list, new object[] { index });

        private static JToken MarketToken(object v)
            => v == null ? null : v is Enum ? v.ToString() : v is double d ? new JValue(double.IsNaN(d) || double.IsInfinity(d) ? -1.0 : Math.Round(d, 3)) : JToken.FromObject(v);

        private static string MarketBand(int i)
            => i == 0 ? $"0-{MarketBandsKm[0]}" : i < MarketBandsKm.Length ? $"{MarketBandsKm[i - 1]}-{MarketBandsKm[i]}" : $">{MarketBandsKm[i - 1]}";
    }
}
