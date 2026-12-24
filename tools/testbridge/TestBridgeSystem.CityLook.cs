// Op "city": what a player reads from the panels, in one read-only look: date, money with its monthly change by item, people, work, homes, demand
// with its reasons, power and water, the next milestone, the problem icons on the map, the land. All numbers are the game's own (the systems behind
// the panels); a month is one game day. The demand reasons are those of CityInfoUISystem.cs:238-274. Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Linq;
using Game.Areas;
using Game.City;
using Game.Common;
using Game.Notifications;
using Game.Prefabs;
using Game.Simulation;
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
        private JObject CityCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("city: no city is loaded");
            int top = (int?)args["top"] ?? 4;
            var text = new List<string>();
            var o = new JObject
            {
                ["time"] = TimeState(),
                ["money"] = CityMoney(top, text),
                ["people"] = CityPeople(text),
                ["demand"] = CityDemand(top, text),
                ["utilities"] = CityUtilities(text),
                ["milestone"] = CityMilestone(text),
                ["icons"] = CityIcons(top, text),
                ["land"] = CityLand(text),
            };
            o["text"] = new JArray(text);
            return o;
        }

        private T CitySystemOf<T>() where T : ComponentSystemBase => World.GetOrCreateSystemManaged<T>();

        private static string CitySigned(int n) => n > 0 ? $"+{n}" : n.ToString();

        /// <summary>The parts that are not 0, the largest first.</summary>
        private static List<KeyValuePair<string, int>> CityParts(IEnumerable<KeyValuePair<string, int>> all)
            => all.Where(p => p.Value != 0).OrderByDescending(p => Math.Abs(p.Value)).ToList();

        private static JObject CityRow(List<KeyValuePair<string, int>> parts) => new JObject(parts.Select(p => new JProperty(p.Key, p.Value)));

        private static string CityWords(List<KeyValuePair<string, int>> parts, int top)
            => parts.Count == 0 ? "none" : string.Join(", ", parts.Take(top).Select(p => $"{p.Key} {p.Value}")) + (parts.Count > top ? $", {parts.Count - top} more" : "");

        // ---- Money ----

        private JObject CityMoney(int top, List<string> text)
        {
            CityServiceBudgetSystem budget = CitySystemOf<CityServiceBudgetSystem>();
            PlayerMoney money = EntityManager.GetComponentData<PlayerMoney>(m_City.City);
            var income = CityParts(Enumerable.Range(0, (int)IncomeSource.Count).Select(i => new KeyValuePair<string, int>(((IncomeSource)i).ToString(), budget.GetIncome((IncomeSource)i))));
            var expenses = CityParts(Enumerable.Range(0, (int)ExpenseSource.Count).Select(i => new KeyValuePair<string, int>(((ExpenseSource)i).ToString(), budget.GetExpense((ExpenseSource)i))));
            var services = new List<KeyValuePair<string, int>>();
            using (EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ServiceData>()))
            using (NativeArray<Entity> all = query.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in all)
                {
                    budget.GetEstimatedServiceBudget(e, out int upkeep);
                    services.Add(new KeyValuePair<string, int>(m_Prefabs.GetPrefabName(e), upkeep));
                }
            }
            services = CityParts(services);
            int plus = income.Sum(p => p.Value), minus = expenses.Sum(p => p.Value);
            LoanSystem loans = CitySystemOf<LoanSystem>();
            LoanInfo loan = loans.CurrentLoan;
            DateTime t = m_Time.GetCurrentDateTime();
            // The game writes the month as a day of January
            text.Add($"{t.Year}-{t.DayOfYear:00} {t:HH:mm}: money {(money.m_Unlimited ? "unlimited" : money.money.ToString())}, {CitySigned(plus - minus)} a month" +
                (loan.m_Amount > 0 ? $", loan {loan.m_Amount} of {loans.Creditworthiness} at {100f * loan.m_DailyInterestRate:0.#} % a month" : ""));
            text.Add($"  in {plus}: {CityWords(income, top)}");
            text.Add($"  out {minus}: {CityWords(expenses, top)}");
            if (services.Count > 0)
                text.Add($"  upkeep by service, wages in it: {CityWords(services, top + 2)}");
            if (!money.m_Unlimited && plus < minus && money.money > 0)
                text.Add($"  the money lasts {(double)money.money / (minus - plus):0.#} months at this rate");
            return new JObject
            {
                ["balance"] = money.money, ["unlimited"] = money.m_Unlimited, ["perMonth"] = plus - minus, ["incomeTotal"] = plus, ["expensesTotal"] = minus,
                ["income"] = CityRow(income), ["expenses"] = CityRow(expenses), ["upkeepByService"] = CityRow(services), ["loan"] = loan.m_Amount, ["creditLine"] = loans.Creditworthiness,
            };
        }

        // ---- People, work and homes ----

        private JObject CityPeople(List<string> text)
        {
            Population people = EntityManager.GetComponentData<Population>(m_City.City);
            CountHouseholdDataSystem count = CitySystemOf<CountHouseholdDataSystem>();
            CountHouseholdDataSystem.HouseholdData homes = count.GetHouseholdCountData();
            CountWorkplacesSystem jobs = CitySystemOf<CountWorkplacesSystem>();
            int places = jobs.GetTotalWorkplaces().TotalCount, freeSimple = jobs.GetFreeWorkplaces().SimpleWorkplacesCount, freeSkilled = jobs.GetFreeWorkplaces().ComplexWorkplacesCount;
            CountResidentialPropertySystem.ResidentialPropertyData property = CitySystemOf<CountResidentialPropertySystem>().GetResidentialPropertyData();
            int3 total = property.m_TotalProperties, free = property.m_FreeProperties;
            float idle = count.UnemploymentRate;
            text.Add($"people {people.m_Population} (+{people.m_PopulationWithMoveIn - people.m_Population} moving in), happiness {people.m_AverageHappiness}, health {people.m_AverageHealth}, " +
                $"households {homes.m_MovedInHouseholdCount}, homeless {homes.m_HomelessHouseholdCount}");
            text.Add($"jobs {places}, free {freeSimple} simple and {freeSkilled} skilled, unemployment {idle:0.#} %; homes {math.csum(total)}, free {free.x} low, {free.y} medium, {free.z} high");
            return new JObject
            {
                ["population"] = people.m_Population, ["withMoveIn"] = people.m_PopulationWithMoveIn, ["happiness"] = people.m_AverageHappiness, ["health"] = people.m_AverageHealth,
                ["households"] = homes.m_MovedInHouseholdCount, ["homelessHouseholds"] = homes.m_HomelessHouseholdCount, ["movingAway"] = homes.m_MovingAwayHouseholdCount,
                ["workplaces"] = places, ["freeSimple"] = freeSimple, ["freeSkilled"] = freeSkilled, ["unemploymentPct"] = Math.Round(idle, 1),
                ["homes"] = new JArray(total.x, total.y, total.z), ["freeHomes"] = new JArray(free.x, free.y, free.z),
            };
        }

        // ---- Demand ----

        private JObject CityDemand(int top, List<string> text)
        {
            ResidentialDemandSystem homes = CitySystemOf<ResidentialDemandSystem>();
            CommercialDemandSystem shops = CitySystemOf<CommercialDemandSystem>();
            IndustrialDemandSystem industry = CitySystemOf<IndustrialDemandSystem>();
            int3 bar = homes.buildingDemand;
            var o = new JObject { ["householdWish"] = homes.householdDemand, ["storage"] = industry.storageBuildingDemand };
            void Add(string name, int value, NativeArray<int> factors, JobHandle deps)
            {
                deps.Complete();
                var parts = CityParts(factors.ToArray().Take((int)DemandFactor.Count).Select((v, i) => new KeyValuePair<string, int>(((DemandFactor)i).ToString(), v)));
                o[name] = new JObject { ["bar"] = value, ["reasons"] = CityRow(parts) };
                text.Add($"demand {name} {value}: " + (parts.Count == 0 ? "no reasons" : string.Join(", ", parts.Take(top).Select(p => $"{p.Key} {CitySigned(p.Value)}"))));
            }
            Add("lowHomes", bar.x, homes.GetLowDensityDemandFactors(out JobHandle low), low);
            Add("mediumHomes", bar.y, homes.GetMediumDensityDemandFactors(out JobHandle medium), medium);
            Add("highHomes", bar.z, homes.GetHighDensityDemandFactors(out JobHandle high), high);
            Add("shops", shops.buildingDemand, shops.GetDemandFactors(out JobHandle shop), shop);
            Add("industry", industry.industrialBuildingDemand, industry.GetIndustrialDemandFactors(out JobHandle plant), plant);
            Add("offices", industry.officeBuildingDemand, industry.GetOfficeDemandFactors(out JobHandle office), office);
            return o;
        }

        // ---- Power and water ----

        private JObject CityUtilities(List<string> text)
        {
            ElectricityStatisticsSystem power = CitySystemOf<ElectricityStatisticsSystem>();
            WaterStatisticsSystem water = CitySystemOf<WaterStatisticsSystem>();
            string Short(int wanted, int got) => got < wanted ? $" ({wanted - got} NOT served)" : "";
            text.Add($"power makes {power.production}, used {power.consumption}{Short(power.consumption, power.fulfilledConsumption)}; " +
                $"water makes {water.freshCapacity}, used {water.freshConsumption}{Short(water.freshConsumption, water.fulfilledFreshConsumption)}; " +
                $"sewer takes {water.sewageCapacity}, used {water.sewageConsumption}{Short(water.sewageConsumption, water.fulfilledSewageConsumption)}");
            return new JObject
            {
                ["power"] = new JArray(power.production, power.consumption, power.fulfilledConsumption),
                ["water"] = new JArray(water.freshCapacity, water.freshConsumption, water.fulfilledFreshConsumption),
                ["sewer"] = new JArray(water.sewageCapacity, water.sewageConsumption, water.fulfilledSewageConsumption),
            };
        }

        // ---- The next milestone ----

        private JObject CityMilestone(List<string> text)
        {
            int xp = m_City.XP, points = EntityManager.GetComponentData<DevTreePoints>(m_City.City).m_Points;
            using EntityQuery level = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<MilestoneLevel>());
            int reached = level.GetSingleton<MilestoneLevel>().m_AchievedMilestone;
            var o = new JObject { ["reached"] = reached, ["xp"] = xp, ["devPoints"] = points };
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<MilestoneData>());
            using NativeArray<MilestoneData> all = query.ToComponentDataArray<MilestoneData>(Allocator.Temp);
            string line = $"milestone {reached}, {points} development points, {xp} XP";
            foreach (MilestoneData next in all.ToArray().Where(m => m.m_Index == reached + 1).Take(1))
            {
                o["next"] = new JObject
                {
                    ["xp"] = next.m_XpRequried, ["missing"] = next.m_XpRequried - xp, ["reward"] = next.m_Reward, ["credit"] = next.m_LoanLimit, ["devPoints"] = next.m_DevTreePoints, ["mapTiles"] = next.m_MapTiles,
                };
                line += $"; {next.m_XpRequried - xp} XP missing for milestone {next.m_Index}, which gives {next.m_Reward} money, {next.m_DevTreePoints} points and {next.m_MapTiles} tiles";
            }
            text.Add(line);
            return o;
        }

        // ---- Problem icons ----

        private JArray CityIcons(int top, List<string> text)
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Icon>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            Entity[] entities;
            Icon[] icons;
            PrefabRef[] prefabs;
            using (NativeArray<Entity> a = query.ToEntityArray(Allocator.Temp))
                entities = a.ToArray();
            using (NativeArray<Icon> a = query.ToComponentDataArray<Icon>(Allocator.Temp))
                icons = a.ToArray();
            using (NativeArray<PrefabRef> a = query.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                prefabs = a.ToArray();
            var rows = new JArray();
            foreach (var group in Enumerable.Range(0, icons.Length).Where(i => icons[i].m_Priority >= IconPriority.Problem).GroupBy(i => prefabs[i].m_Prefab)
                .OrderByDescending(g => g.Max(i => (int)icons[i].m_Priority)).ThenByDescending(g => g.Count()))
            {
                int one = group.OrderByDescending(i => (int)icons[i].m_Priority).First();
                Entity on = EntityManager.HasComponent<Owner>(entities[one]) ? EntityManager.GetComponentData<Owner>(entities[one]).m_Owner : Entity.Null;
                rows.Add(new JObject
                {
                    ["icon"] = m_Prefabs.GetPrefabName(group.Key), ["count"] = group.Count(), ["priority"] = icons[one].m_Priority.ToString(),
                    ["at"] = new JArray(Math.Round(icons[one].m_Location.x), Math.Round(icons[one].m_Location.z)), ["on"] = on == Entity.Null ? null : PrefabNameOf(on), ["entity"] = EntityId(on),
                });
            }
            int show = Math.Max(top, 8);
            text.Add(rows.Count == 0 ? "no problem icons" : "problem icons, most serious first" + (rows.Count > show ? $" ({show} of {rows.Count} kinds)" : "") + ":");
            foreach (JToken r in rows.Take(show))
                text.Add($"  {r["count"]} x {r["icon"]} ({r["priority"]}), one at {r["at"][0]},{r["at"][1]} on {r["on"]}");
            return rows;
        }

        // ---- The land the city owns ----

        private JObject CityLand(List<string> text)
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<MapTile>(), ComponentType.ReadOnly<Geometry>(), ComponentType.ReadOnly<MapFeatureElement>(), ComponentType.Exclude<Native>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> tiles = query.ToEntityArray(Allocator.Temp);
            if (tiles.Length == 0)
                return new JObject { ["tiles"] = 0 };
            float2 min = float.MaxValue, max = float.MinValue, middle = 0f;
            var amounts = new double[(int)MapFeature.Fish + 1];
            foreach (Entity e in tiles)
            {
                Geometry g = EntityManager.GetComponentData<Geometry>(e);
                min = math.min(min, g.m_Bounds.min.xz);
                max = math.max(max, g.m_Bounds.max.xz);
                middle += g.m_CenterPosition.xz / tiles.Length;
                DynamicBuffer<MapFeatureElement> features = EntityManager.GetBuffer<MapFeatureElement>(e, true);
                for (int i = 0; i < math.min(features.Length, amounts.Length); i++)
                    amounts[i] += features[i].m_Amount;
            }
            text.Add($"land {tiles.Length} tiles around {middle.x:0},{middle.y:0} (x {min.x:0} to {max.x:0}, z {min.y:0} to {max.y:0}), in millions: " +
                string.Join(", ", amounts.Select((v, i) => $"{(MapFeature)i} {v / 1e6:0.0}")));
            return new JObject
            {
                ["tiles"] = tiles.Length, ["middle"] = new JArray(Math.Round(middle.x), Math.Round(middle.y)),
                ["box"] = new JArray(Math.Round(min.x), Math.Round(min.y), Math.Round(max.x), Math.Round(max.y)),
                ["holds"] = new JObject(amounts.Select((v, i) => new JProperty(((MapFeature)i).ToString(), Math.Round(v)))),
            };
        }
    }
}
