// The Ski Bus Depot as a bus depot of the city. It holds buses for the city's bus lines. Guests start no ski day there and ride no coach.
// - DepotTakesGuests: the one switch. While it is off, the depot is no ski-day target, has no coach and no coach bill, and never closes.
// - The numbers of its depot part, and which parts a building still lacks (SkiDepotPartsSystem writes them).
// - The hub's row for a depot while no line serves a lodge of any ski area, and what that row is worked out from.
// Pure file: System only (tests/ResortBatch links it).
// Engine notes: EngineNotes/SkiDepotPartsSystem.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class SkiDepotRules
    {
        /// <summary>Whether ski days start at a depot. A property and not a const: the code behind it still compiles as reachable code.</summary>
        public static bool DepotTakesGuests => false;

        /// <summary>The buses a depot holds at full efficiency (Bus Depot of the base game: 25).</summary>
        public const int Vehicles = 6;
        /// <summary>TransportDepotData.m_MaintenanceDuration of the base game's BusDepot01.</summary>
        public const float MaintenanceDuration = 0.01f;
        /// <summary>The base game's requirement "a bus depot stands" (ObjectBuiltRequirementPrefab). It opens the bus stops and the bus line tool.</summary>
        public const string RequirementName = "Bus Depot Built Req";

        /// <summary>What a standing building needs so that TransportDepotAISystem runs it as a depot.</summary>
        [Flags]
        public enum Parts : byte { None = 0, Depot = 1, Dispatch = 2, Vehicles = 4, Efficiency = 8, All = 15 }

        /// <summary>The parts a building lacks. A complete one gives None, so a second load adds nothing.</summary>
        public static Parts Missing(bool depot, bool dispatch, bool vehicles, bool efficiency)
            => (depot ? Parts.None : Parts.Depot) | (dispatch ? Parts.None : Parts.Dispatch) |
               (vehicles ? Parts.None : Parts.Vehicles) | (efficiency ? Parts.None : Parts.Efficiency);

        /// <summary>The depot stays open off-season: always while it only supplies bus lines, because without it every line loses its buses.
        /// While it takes guests, only in an area whose tram takes summer sightseers.</summary>
        public static bool StaysOpen(bool takesGuests, bool areaHasTramLodge) => !takesGuests || areaHasTramLodge;

        /// <summary>The ski-day passes in a row without a line stop before the hub says so: 40 passes of 64 sim frames, about 15 game minutes.
        /// The stops are looked at every 16 passes, so that is two looks. A load or a redrawn line shows no row for a moment.</summary>
        public const int NoLinePasses = 40;

        /// <summary>One pass's answer: true resets the count, false raises it (it stops at NoLinePasses).</summary>
        public static int NextNoLine(int passes, bool anyLine) => anyLine ? 0 : Math.Min(NoLinePasses, Math.Max(0, passes) + 1);

        /// <summary>The lodges of the whole city, open and closed, as the depot row sees them. A depot belongs to the nearest sign at any distance, but
        /// its buses run the lines of every ski area. So the lodges are counted over all areas.</summary>
        public struct CityLodges
        {
            public int AtRoad;     // lodges that need a road, so a bus can come
            public int Served;     // ... of them those with a passenger line
            public bool AnyLine;   // a passenger line serves one of all lodges (SkiDayRules.LineServes)

            public void Add(bool needsRoad, bool served)
            {
                AtRoad += needsRoad ? 1 : 0;
                Served += needsRoad && served ? 1 : 0;
                AnyLine |= served;
            }
        }

        /// <summary>The working depots of one ski area, with a road and without. First* = the index of the first one, -1 without one.</summary>
        public struct AreaDepots
        {
            public int WithRoad, NoRoad, FirstWithRoad, FirstNoRoad;
        }

        /// <summary>The depots of an area by their road (one entry per working depot). Without a road no bus leaves, so such a depot has its own
        /// hub row and counts for no other.</summary>
        public static AreaDepots DepotsOf(IReadOnlyList<bool> hasRoad)
        {
            var d = new AreaDepots { FirstWithRoad = -1, FirstNoRoad = -1 };
            for (int i = 0; i < hasRoad.Count; i++)
            {
                if (hasRoad[i])
                {
                    if (d.WithRoad++ == 0)
                        d.FirstWithRoad = i;
                }
                else if (d.NoRoad++ == 0)
                {
                    d.FirstNoRoad = i;
                }
            }
            return d;
        }

        /// <summary>The hub row "no bus line serves a lodge": the area has a depot with a road, the city has a lodge at a road, and no line has
        /// served any lodge of any area for NoLinePasses passes. A line is any passenger line: with a tram at a lodge the guests have their line, and the
        /// depot supplies the bus lines of the city, so there is nothing to report.</summary>
        public static bool NoLineRow(in AreaDepots depots, in CityLodges lodges, int noLinePasses)
            => depots.WithRoad > 0 && lodges.AtRoad > 0 && noLinePasses >= NoLinePasses;
    }
}
