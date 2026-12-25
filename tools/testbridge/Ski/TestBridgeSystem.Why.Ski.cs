// The ski mod's side of op "why": the citizen's ski day (the open one, and the ended ones among the last 40 of the city), the household's season
// pass and budget, and what lessons and practice taught. By reflection and read only; the names are those of SkiDaySystem.Jobs.cs (SkiDayClaim,
// ClaimRecord), SkiSeasonPass.cs, SkiBudgetRules.cs and SkiAbility.cs. A number that a build does not have reads null, and without the mod
// the whole part does. The mod keeps no count of the days a citizen decided against, so `ended` is the record of the tries.

using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Game.Buildings;
using Game.Citizens;
using Game.Economy;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private static readonly string[] s_WhyClaimStates = { "on the way", "at the resort", "visit over, still inside", "out of time, watched for a late arrival", "on the way home" };
        private static readonly string[] s_WhyClaimClasses = { "walks", "car", "no car" };
        private static readonly string[] s_WhyOutcomes = { "arrived", "gave up", "went somewhere else", "out of time" };

        private object WhyModSystem(string name)
        {
            Type type = FindTypeByName("SkiResortMod.Systems." + name);
            return type == null ? null : World.GetExistingSystemManaged(type);
        }

        /// <summary>The mod's list of ski days, once its own jobs are done with it. Null when there is none.</summary>
        private static object WhyClaims(object days)
        {
            object claims = MarketField(days, "m_Claims");
            if (claims == null || !(bool)claims.GetType().GetProperty("IsCreated").GetValue(claims))
                return null;
            if (MarketField(days, "m_PassHandle") is JobHandle pass)
                pass.Complete();   // the mod's own readers of the list do the same
            return claims;
        }

        /// <summary>One field of every row. The row type is the mod's, so the column is read by its offset: no row is boxed.</summary>
        private static F[] WhyColumn<F>(object claims, string field) where F : unmanaged
        {
            Type row = claims.GetType().GetGenericArguments()[0];
            int offset = UnsafeUtility.GetFieldOffset(row.GetField(field, MarketAny));
            return (F[])typeof(TestBridgeSystem).GetMethod(nameof(WhyColumnOf), MarketAny).MakeGenericMethod(row, typeof(F)).Invoke(null, new[] { claims, offset });
        }

        private static F[] WhyColumnOf<T, F>(NativeList<T> rows, int offset) where T : unmanaged where F : unmanaged
            => new NativeSlice<T>(rows.AsArray()).SliceWithStride<F>(offset).ToArray();

        /// <summary>Every citizen on a ski day of the mod with the state of the claim (0 on the way, 1 at the resort). Null without the mod.</summary>
        private Dictionary<Entity, byte> WhySkiDays()
        {
            object claims = WhyClaims(WhyModSystem("SkiDaySystem"));
            if (claims == null)
                return null;
            Entity[] citizens = WhyColumn<Entity>(claims, "Citizen");
            byte[] states = WhyColumn<byte>(claims, "State");
            var map = new Dictionary<Entity, byte>();
            for (int i = 0; i < citizens.Length; i++)
            {
                if (!map.TryGetValue(citizens[i], out byte state) || states[i] < state)   // an old day may still be watched beside a new one
                    map[citizens[i]] = states[i];
            }
            return map;
        }

        private JObject WhySki(Entity citizen, Entity household, bool tourist, List<string> words)
        {
            object days = WhyModSystem("SkiDaySystem");
            if (days == null)
                return null;
            object claims = WhyClaims(days);
            var o = new JObject { ["day"] = claims == null ? null : WhySkiDay(days, claims, citizen, words), ["ended"] = WhySkiEnded(days, citizen, words) };
            o["pass"] = tourist ? "tourists buy no season pass" : WhySkiPass(household);
            o["budget"] = WhySkiBudget(days, household, tourist);
            words.Add($"season pass: {o["pass"]}" + (o["budget"].Type == JTokenType.Null ? "" : $", budget {o["budget"]}"));
            Type ability = FindTypeByName("SkiResortMod.Systems.SkiAbility");
            object skill = ability == null ? null : WhyComponent(citizen, ability);
            o["learned"] = MarketToken(MarketField(skill, "m_Skill"));   // skill points, 1000 = one tier. null = never skied here
            return o;
        }

        private JToken WhySkiDay(object days, object claims, Entity citizen, List<string> words)
        {
            Entity[] citizens = WhyColumn<Entity>(claims, "Citizen");
            byte[] states = WhyColumn<byte>(claims, "State");
            int row = -1;
            for (int i = 0; i < citizens.Length; i++)
            {
                if (citizens[i] == citizen && (row < 0 || states[i] <= states[row]))
                    row = i;
            }
            if (row < 0)
                return null;
            object claim = MarketItem(claims, row);
            Entity lodge = (Entity)MarketField(claim, "Lodge");
            uint sent = Convert.ToUInt32(MarketField(claim, "ClaimFrame")), deadline = Convert.ToUInt32(MarketField(claim, "Deadline"));
            uint arrived = Convert.ToUInt32(MarketField(claim, "ArrivalFrame"));
            double hoursOut = (m_Simulation.frameIndex - (double)sent) / WhyFramesPerDay * 24.0;
            double closest = Convert.ToDouble(MarketField(claim, "ClosestM"));
            string state = WhyName(s_WhyClaimStates, states[row]), way = WhyName(s_WhyClaimClasses, Convert.ToInt32(MarketField(claim, "Class")));
            var o = new JObject
            {
                ["state"] = state, ["lodge"] = PlaceRow(lodge), ["sentAt"] = WhyClockAt(sent), ["hoursSince"] = Math.Round(hoursOut, 1), ["sentAs"] = way,
                ["arrivedAt"] = arrived == 0 ? null : WhyClockAt(arrived), ["mustArriveBy"] = WhyClockAt(deadline), ["km"] = Math.Round(Convert.ToDouble(MarketField(claim, "DistanceM")) / 1000.0, 2),
                ["closestM"] = double.IsInfinity(closest) || double.IsNaN(closest) ? null : (JToken)Math.Round(closest),
                ["onALift"] = MarketField(days, "m_Custody") is NativeParallelHashMap<Entity, Entity> custody && custody.IsCreated && custody.ContainsKey(citizen),
            };
            words.Add($"ski day: {state}, sent {o["sentAt"]} ({way}, {o["km"]} km)" + (arrived == 0 ? $", must arrive by {o["mustArriveBy"]}" : $", arrived {o["arrivedAt"]}"));
            return o;
        }

        /// <summary>The ended ski days of this citizen among the last 40 of the city.</summary>
        private JArray WhySkiEnded(object days, Entity citizen, List<string> words)
        {
            var ended = new JArray();
            object ring = MarketField(days, "m_Ring");
            if (ring == null || !(bool)ring.GetType().GetProperty("IsCreated").GetValue(ring))
                return ended;
            Type timing = FindTypeByName("SkiResortMod.Systems.SkiDayTiming");
            string NameOf(string type, object value) => Enum.ToObject(timing.GetNestedType(type, MarketAny), value).ToString();
            int length = Convert.ToInt32(ring.GetType().GetProperty("Length").GetValue(ring));
            for (int i = 0; i < length; i++)
            {
                object record = MarketItem(ring, i);
                uint sent = Convert.ToUInt32(MarketField(record, "ClaimFrame"));
                if (sent == 0 || (Entity)MarketField(record, "Citizen") != citizen)
                    continue;
                int outcome = Convert.ToInt32(MarketField(record, "Outcome"));
                var row = new JObject { ["outcome"] = WhyName(s_WhyOutcomes, outcome), ["sentAt"] = WhyClockAt(sent), ["hoursSince"] = Math.Round((m_Simulation.frameIndex - (double)sent) / WhyFramesPerDay * 24.0, 1) };
                if (outcome == 1 || outcome == 2)
                    row["why"] = NameOf("GoneWhy", MarketField(record, "GoneWhy"));
                if (outcome != 0)
                    row["where"] = NameOf("Place", MarketField(record, "Place"));
                ended.Add(row);
            }
            if (ended.Count > 0)
                words.Add($"{ended.Count} ended ski day(s) lately: {string.Join(", ", ended.Select(r => (string)r["outcome"]))}");
            return ended;
        }

        private static string WhyName(string[] names, int index) => index >= 0 && index < names.Length ? names[index] : index.ToString();

        private object WhyComponent(Entity e, Type type)
            => EntityManager.Exists(e) && EntityManager.HasComponent(e, ComponentType.ReadOnly(type)) ? s_GetComponent.MakeGenericMethod(type).Invoke(EntityManager, new object[] { e }) : null;

        private string WhySkiPass(Entity household)
        {
            Type type = FindTypeByName("SkiResortMod.Systems.SkiSeasonPass"), areaType = FindTypeByName("SkiResortMod.Systems.SkiSeasonPassArea");
            object tickets = WhyModSystem("SkiLiftTicketSystem");
            object pass = type == null ? null : WhyComponent(household, type);
            if (pass == null)
                return "never asked";
            int season = Convert.ToInt32(MarketField(pass, "m_SeasonKey"));
            int now = Convert.ToInt32(tickets?.GetType().GetProperty("SeasonKeyNow", MarketAny)?.GetValue(tickets) ?? 0);
            if (now != 0 && season != now)
                return $"an old one of season {season}, not asked this season";
            if (Convert.ToInt32(MarketField(pass, "m_Flags")) != 0)
                return $"said no this season ({season})";
            object area = areaType == null ? null : WhyComponent(household, areaType);
            int pool = area == null ? 0 : Convert.ToInt32(MarketField(area, "m_Flags"));
            string where = area == null ? "every area" : pool == 0 ? NameAndId((Entity)MarketField(area, "m_Sign"))
                : pool == 1 ? "every area on the default plan" : $"{NameAndId((Entity)MarketField(area, "m_Sign"))} and every area on the default plan with an early price up to 25 % above that";
            return $"has one for {MarketField(pass, "m_PricePaid")}, season {season}, good at {where}";
        }

        /// <summary>The household's budget by the mod's own rule, 0.7 to 1.4: 1 accepts the prices of the plain curve.</summary>
        private JToken WhySkiBudget(object days, Entity household, bool tourist)
        {
            Type rules = FindTypeByName("SkiResortMod.Systems.SkiBudgetRules");
            object known = days.GetType().GetProperty("BudgetRefs", MarketAny)?.GetValue(days);
            if (rules == null || known == null || !EntityManager.TryGetBuffer(household, true, out DynamicBuffer<HouseholdCitizen> people) || !EntityManager.TryGetComponent(household, out Household data))
                return JValue.CreateNull();
            int rent = EntityManager.TryGetComponent(household, out PropertyRenter home) ? home.m_Rent : 0;
            int money = EntityManager.TryGetBuffer(household, true, out DynamicBuffer<Resources> purse) ? EconomyUtils.GetResources(Resource.Money, purse) : 0;
            object budget = tourist ? rules.GetMethod("Tourist", MarketAny).Invoke(null, new[] { money, people.Length, known })
                : rules.GetMethod("Resident", MarketAny).Invoke(null, new[] { data.m_Income, rent, people.Length, known });
            return Math.Round((double)budget, 2);
        }
    }
}
