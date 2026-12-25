// The ski-day part of op "market": what became of every guest the mod sent, and what became of the decisions it did not take. It copies the
// mod's own month counters (AreaMemory in SkiDaySystem.cs, rows RM and CM in SkiDaySystem.Jobs.cs) by reflection and writes nothing. The
// mod keeps these counters with the diagnostics option off as well, it only does not print them then. A number a build does not have reads null.

using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private static readonly string[] MarketClasses = { "walk", "car", "noCar" };
        private static readonly string[] MarketOutcomes = { "gone", "retargeted", "expired" };

        /// <summary>One area: last month, this month and what the mod has learned about its trips.</summary>
        private static JToken MarketSkiDays(object days, Entity sign)
        {
            object mem = (MarketField(days, "m_State") as IDictionary)?[sign];
            if (mem == null)
                return null;
            var trips = new JObject();
            if (MarketField(mem, "Tracks") is Array tracks)
            {
                Type rules = FindTypeByName("SkiResortMod.Systems.SkiDayRules");
                MethodInfo confidence = rules.GetMethod("Confidence", MarketAny);
                Type cls = rules.GetNestedType("TravelClass", MarketAny);
                for (int c = 0; c < MarketClasses.Length && c < tracks.Length; c++)
                {
                    object t = tracks.GetValue(c);
                    trips[MarketClasses[c]] = new JObject
                    {
                        ["confidence"] = MarketToken(confidence?.Invoke(null, new[] { Enum.ToObject(cls, c), t })),
                        // The trip time the fit check expects: fixedHours + km x 1.3 / rideKmPerHour. null on a build without it
                        ["fixedHours"] = MarketToken(MarketField(t, "FixedHours")),
                        // The same for a guest without a car and a lodge with a line stop near it
                        ["lineConfidence"] = c == 2 ? MarketToken(rules.GetMethod("LineConfidence", MarketAny)?.Invoke(null, new[] { t })) : null,
                        ["lineFixedHours"] = c == 2 ? MarketToken(MarketField(t, "LineFixedHours")) : null,
                        ["lineKmPerHour"] = c == 2 ? MarketToken(MarketField(t, "LineKmPerHour")) : null,
                        ["lineLessonsToday"] = c == 2 ? MarketToken(MarketField(MarketField(t, "LineTripsToday"), "Guests")) : null,
                        ["rideKmPerHour"] = MarketToken(MarketField(t, "RideKmPerHour")),
                        ["lessonsToday"] = MarketToken(MarketField(MarketField(t, "TripsToday"), "Guests")),
                        // The one speed of the builds before: arrivals only (what their check reads, or a log value), and every outcome
                        ["kmPerHour"] = MarketToken(MarketField(t, "SpeedKmPerHour")),
                        ["kmPerHourAllOutcomes"] = MarketToken(MarketField(t, "SpeedAllKmPerHour")),
                    };
                }
            }
            object holders = MarketField(mem, "Holders");
            JObject Plans(string which)   // the pass holders' own plans of one day, 05:00 to 05:00
            {
                object day = MarketField(holders, which);
                if (day == null)
                    return null;
                var row = new JObject();
                foreach (string field in new[] { "Picked", "NotFree", "NoTrip", "NoRoom", "Sent", "Dropped", "Arrived", "GateHolders", "GateDestination", "Share" })
                    row[char.ToLowerInvariant(field[0]) + field.Substring(1)] = MarketToken(MarketField(day, field));
                return row;
            }
            return new JObject
            {
                // null on a build without them. people, households: with a pass that is good here, -1 = not counted since the load
                ["holders"] = holders == null ? null : new JObject
                {
                    ["people"] = MarketToken(MarketField(holders, "People")), ["households"] = MarketToken(MarketField(holders, "Homes")),
                    ["today"] = Plans("Today"), ["lastDay"] = Plans("Last"),
                },
                ["lastMonth"] = MarketDay(days, mem, "Last"),
                ["thisMonth"] = MarketDay(days, mem, "This"),
                ["trips"] = trips,
                ["lineLodges"] = MarketToken(MarketField(mem, "LineLodges")),   // target lodges with a served line stop near them, null on a build without it
                ["lineTrust"] = MarketToken(MarketField(days, "m_LineTrustOn")),   // the switch, action `lineTrust`
                ["draw"] = MarketToken(MarketField(mem, "Draw")),           // the factor on the residents' chance, null on a build without it
                ["drawPart"] = MarketToken(MarketField(mem, "DrawPart")),   // the part of the extra draw: 0.5 until 20 ski days have ended or two days had guests, then 1
                ["dayArrived"] = MarketToken(MarketField(mem, "DayArrived")),     // the ski days that ended since 05:00: arrived, failed
                ["dayFailed"] = MarketToken(MarketField(mem, "DayFailed")),
                ["dayOutOfTime"] = MarketToken(MarketField(mem, "DayOutOfTime")), // of dayFailed, still on the way when the time ran out
                ["dayTooLong"] = MarketToken(MarketField(mem, "DayTooLong")),     // the decisions since 05:00 whose trip was too long, and those that fitted
                ["dayFit"] = MarketToken(MarketField(mem, "DayFit")),
                ["manyTooLate"] = MarketToken(MarketField(mem, "ManyTooLate")),
                ["freeRoom"] = MarketToken(MarketField(mem, "FreeRoom")),
                ["drawPlaces"] = MarketToken(MarketField(mem, "DrawPlaces")),     // residents who may still come with the draw, 2147483647 = no top
                ["beforeLoad"] = MarketToken(MarketField(mem, "BeforeLoad")),     // residents from before the load who are not home yet
                ["ledgerCheck"] = MarketToken(MarketField(days, "m_LastLedgerCheck")),   // arrivals against counted guests, about 15 minutes after the roll
            };
        }

        /// <summary>One month of one area. sent = arrived + gone + retargeted + expired + openAtTheRoll, and the parts under notArrived add up to
        /// gone, retargeted and expired. "seen" overlaps them: one guest can show several marks.</summary>
        private static JObject MarketDay(object days, object mem, string which)
        {
            object month = MarketField(mem, which);
            var m = MarketField(mem, "M" + which) as int[];
            var claims = MarketField(mem, "C" + which) as int[];
            int N(string field) => Convert.ToInt32(MarketField(month, field) ?? 0);
            Type system = days.GetType(), timing = FindTypeByName("SkiResortMod.Systems.SkiDayTiming");
            int At(string block, string name) => Convert.ToInt32(system.GetNestedType(block, MarketAny).GetField(name, MarketAny).GetRawConstantValue());
            int Sum(int[] row, int start, int count) => row.Skip(start).Take(count).Sum();
            string[] Names(string e) => Enum.GetNames(timing.GetNestedType(e, MarketAny));
            JObject ByClass(string a, string b, string c) => new JObject { ["walk"] = N(a), ["car"] = N(b), ["noCar"] = N(c) };

            int sent = N("Sent"), arrived = N("Arrived"), gone = N("Gone"), retargeted = N("Retargeted"), expired = N("Expired"), pool = N("Pool");
            var o = new JObject
            {
                ["decisions"] = new JObject
                {
                    ["usable"] = pool,
                    ["meanChance"] = pool == 0 ? 0.0 : Math.Round(Convert.ToDouble(MarketField(month, "PoolChanceSum")) / pool, 3),
                    ["parkingFull"] = N("ParkingRefused"),
                    ["sentWithoutTheirCar"] = N("ParkingRides"),
                },
                ["sent"] = new JObject { ["all"] = sent, ["tourists"] = N("SentTourists"), ["byClass"] = ByClass("SentWalk", "SentCar", "SentNoCar"), ["toLineLodge"] = N("SentLine"), ["toDepot"] = N("SentDepot") },
                ["arrived"] = new JObject { ["all"] = arrived, ["tourists"] = N("ArrivedTourists"), ["byClass"] = ByClass("ArrivedWalk", "ArrivedCar", "ArrivedNoCar"), ["toLineLodge"] = N("ArrivedLine"), ["toDepot"] = N("ArrivedDepot") },
                ["openAtTheRoll"] = sent - arrived - gone - retargeted - expired,
                ["mostAtOnce"] = N("PeakActive"),
                ["roomMost"] = N("CapacityMax"),
                ["roomMostBy"] = N("LimitAtMax"),   // SkiDayLimit
            };
            if (m == null || claims == null)
                return o;

            JObject decisions = (JObject)o["decisions"];
            decisions["tooLateForClosing"] = Sum(claims, At("CM", "TooLateClosing"), 3);
            decisions["tooLateForSleepOrWork"] = Sum(claims, At("CM", "TooLateOwn"), 3);
            decisions["skiDaysLostTooLate"] = MarketToken(MarketField(month, "TooLateChanceSum"));

            string[] why = Names("GoneWhy"), places = Names("Place");
            int goneWhy = At("RM", "GoneWhy"), fail = At("RM", "Fail"), bound = At("RM", "ExpiredBound"), clock = At("RM", "FailClock");
            var parts = new JObject();
            for (int k = 0; k < MarketOutcomes.Length; k++)
            {
                var part = new JObject { ["all"] = new[] { gone, retargeted, expired }[k] };
                if (k < 2)
                {
                    var reasons = new JObject();
                    for (int y = 0; y < why.Length; y++)
                    {
                        int n = Sum(m, goneWhy + (k * why.Length + y) * 3, 3);
                        if (n > 0)
                            reasons[why[y]] = n;
                    }
                    part["why"] = reasons;
                }
                else
                {
                    part["sleepOrWork"] = m[bound] + m[bound + 2] + m[bound + 4];
                    part["liftsClosed"] = m[bound + 1] + m[bound + 3] + m[bound + 5];
                }
                var spots = new JObject();
                for (int p = 0; p < places.Length; p++)
                {
                    int n = Sum(m, fail + (k * places.Length + p) * 6, 6);
                    if (n > 0)
                        spots[places[p]] = n;
                }
                part["where"] = spots;
                part["byTwoHours"] = new JArray(m.Skip(clock + k * 12).Take(12).ToArray());
                parts[MarketOutcomes[k]] = part;
            }
            int marker = At("RM", "FailMarker"), band = At("RM", "ArrivedBand"), failedBand = At("RM", "FailedBand"), sentBand = At("CM", "SentBand"), scan = At("RM", "Scan");
            parts["seen"] = new JObject
            {
                ["noRouteAtStart"] = Sum(m, marker, 3),
                ["walkerLostPath"] = Sum(m, marker + 3, 3),
                ["vehicleLostPath"] = Sum(m, marker + 6, 3),
                ["walkerLost"] = Sum(m, marker + 9, 3),
                ["turnedBack"] = Sum(m, marker + 12, 3),
                ["neverLeftHome"] = Sum(m, At("RM", "NeverLeftFailed"), 3),
                ["neverMovedOff"] = Sum(m, At("RM", "NeverMovedFailed"), 3),
            };
            o["notArrived"] = parts;
            JArray Bands(int[] row, int start) => new JArray(Enumerable.Range(0, 5).Select(b => row[start + b] + row[start + 5 + b] + row[start + 10 + b]).ToArray());
            o["byKm"] = new JObject
            {
                ["bands"] = "0-1, 1-3, 3-5, 5-7, 7+", ["sent"] = Bands(claims, sentBand), ["arrived"] = Bands(m, band), ["failed"] = Bands(m, failedBand),
            };
            o["guestCounterScan"] = new JObject { ["saw"] = m[scan] + m[scan + 3], ["missed"] = m[scan + 1] + m[scan + 4], ["unsure"] = m[scan + 2] + m[scan + 5] };

            // The mod's own full text of the same counters (trip phases, waits, modes), as its diagnostics option prints it.
            MethodInfo text = system.GetMethod("MeasureParts", MarketAny);
            if (text != null && text.GetParameters().Length == 7)
            {
                object said = text.Invoke(null, new[] { mem, month, m, MarketField(mem, "H" + which), claims, MarketField(days, "m_LeisureInterval"), MarketField(days, "m_TripKnobs") });
                o["text"] = said is string[] lines ? new JArray(lines) : null;
            }
            return o;
        }

        /// <summary>The size of the city and the share of leisure tries the game lets through in it (CitizenBehaviorSystem.DoLeisure): at most
        /// 80 %, and less with the root of the population from about 15,600 people on.</summary>
        private JObject MarketCity()
        {
            int people = EntityManager.HasComponent<Game.City.Population>(m_City.City) ? EntityManager.GetComponentData<Game.City.Population>(m_City.City).m_Population : 0;
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
            double reduction = q.CalculateEntityCount() > 0 ? q.GetSingleton<EconomyParameterData>().m_TrafficReduction : 0.0;
            q.Dispose();
            return new JObject
            {
                ["population"] = people,
                ["leisureLetThroughPct"] = Math.Min(80.0, Math.Round(200.0 / Math.Max(1.0, Math.Sqrt(reduction * people)))),
            };
        }

        /// <summary>The city's leisure decisions of today so far. The mod clears them at midnight, so the watch keeps the fullest look.</summary>
        private void MarketSampleDecisions(object days)
        {
            object city = MarketField(days, "m_CityThis");
            int passes = Convert.ToInt32(MarketField(city, "WalkPasses") ?? 0);
            if (passes < m_MarketDecisionPasses)
                return;
            m_MarketDecisionPasses = passes;
            m_MarketDecisions = new JObject
            {
                ["residents"] = MarketToken(MarketField(city, "FreshLocals")),
                ["tourists"] = MarketToken(MarketField(city, "FreshTourists")),
                ["withCar"] = MarketToken(MarketField(city, "FreshWithCar")),
                ["shoppingFirst"] = MarketToken(MarketField(city, "ShoppingNeed")),
            };
        }

        private int m_MarketDecisionPasses;
        private JObject m_MarketDecisions;
    }
}
