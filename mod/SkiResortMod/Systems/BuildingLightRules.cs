// BuildingLightRules - the pure rules of the resort buildings' lit night windows. Linked into tests/BuildingBatch.
// A `_Win` room lights when a hash of (room, saved random) is below y = (0.2 + presence x 0.8 / 255) x lightFactor
// (Game.Rendering/BatchDataHelpers.cs:59-66, decompile 1.7.0f1). Vanilla presence counts staff only; SkiBuildingLightsSystem writes
// CitizenPresence.m_Presence on our lodges, school, patrol buildings, lift stations, grooming shed and pump house from these rules instead.
// Presence feeds nothing but the renderer, so these rules change no gameplay.
// Engine notes: EngineNotes/BuildingLightRules.md

using System;

namespace SkiResortMod.Systems
{
    public enum BuildingLightKind : byte { None = 0, Lodge = 1, RoadlessLodge = 2, School = 3, Patrol = 4, Station = 5, Operations = 6 }

    public static class BuildingLightRules
    {
        public const double TailHours = 1.0;          // dining after the lifts close
        public const double RampHours = 1.0;          // then the lights go out over an hour
        public const int NightFloor = 16;             // y 0.25: a few rooms (staff, overnight guests)
        public const int OpenBase = 64;               // an open lodge with nobody inside: y 0.4
        public const int OpenSpan = 191;              // full lodge: 64 + 191 = 255, y 1.0
        public const int RoadlessCap = 160;           // hut and summit lodge: y 0.7 at most
        public const int SchoolOpen = 160;            // y 0.7 in lesson hours
        public const int Patrol = 255;                // y 1.0: on duty all night
        public const double UnknownOccupancy = 0.5;   // seats not read yet (a load, a lodge just built): half full
        public const int Operations = 255;            // y 1.0: the crews of the grooming shed and pump house work at night
        public const int StationOpen = 224;           // y 0.9: a running station hall (operators, the lit maze)
        public const double StationLeadHours = 0.5;   // the operators light the hall this long before the lifts open
        public const double StationTailHours = 0.5;   // and keep it lit this long after the close (the last chairs come in)

        /// <summary>The light kind of a building prefab by its name. None for every prefab that is not one of our lodges, the ski school,
        /// a patrol building, the grooming shed or the pump house (the depot, the gate, any vanilla building): the system never touches
        /// those. Lift stations are not named
        /// here: the system finds them through the lift census and lights them as Station.</summary>
        public static BuildingLightKind KindOf(string prefabName)
        {
            switch (prefabName)
            {
                case SkiCatalog.Names.LodgeAFrame:
                case SkiCatalog.Names.LodgeMid:
                case SkiCatalog.Names.LodgeGrand:
                    return BuildingLightKind.Lodge;
                case SkiCatalog.Names.LodgeHut:
                case SkiCatalog.Names.LodgeSummit:
                    return BuildingLightKind.RoadlessLodge;
                case SkiCatalog.Names.School:
                    return BuildingLightKind.School;
                case SkiCatalog.Names.PatrolHut:
                case SkiCatalog.Names.PatrolHQ:
                    return BuildingLightKind.Patrol;
                case SkiCatalog.Names.GroomingShed:
                case SkiCatalog.Names.PumpHouse:
                    return BuildingLightKind.Operations;
                default:
                    return BuildingLightKind.None;
            }
        }

        /// <summary>An open lodge's presence: OpenBase + OpenSpan x min(1, inside / seats). Unknown seats or inside (-1) read
        /// UnknownOccupancy.</summary>
        public static int Busy(int inside, int seats)
        {
            double occ = seats > 0 && inside >= 0 ? Math.Min(1.0, inside / (double)seats) : UnknownOccupancy;
            return (int)Math.Round(OpenBase + OpenSpan * occ);
        }

        /// <summary>The presence to write. <paramref name="hour"/> 0-24, <paramref name="openHour"/> the claim start (05:00),
        /// <paramref name="liftsOpenHour"/> the lifts' opening (09:00), <paramref name="closeHour"/> the area's lift close (sunset, 22:00
        /// with a night run). <paramref name="open"/> false = off-season or switched off (a station: its lift does not run).
        /// -1 for None (do not write).</summary>
        public static int TargetPresence(BuildingLightKind kind, double hour, double openHour, double liftsOpenHour, double closeHour,
                                         bool open, int inside, int seats)
        {
            if (kind == BuildingLightKind.None)
                return -1;
            if (double.IsNaN(hour))
                hour = 0.0;
            switch (kind)
            {
                case BuildingLightKind.Patrol:
                    return open ? Patrol : NightFloor;
                case BuildingLightKind.Operations:
                    return open ? Operations : NightFloor;
                case BuildingLightKind.School:
                    return open && hour >= liftsOpenHour && hour < closeHour ? SchoolOpen : 0;
                case BuildingLightKind.Station:
                    return open && hour >= liftsOpenHour - StationLeadHours && hour < closeHour + StationTailHours ? StationOpen : 0;
            }
            if (!open)
                return NightFloor;
            int busy = Busy(inside, seats);
            if (kind == BuildingLightKind.RoadlessLodge)
                busy = Math.Min(busy, RoadlessCap);
            double busyEnd = closeHour + TailHours;
            if (hour >= openHour && hour < busyEnd)
                return busy;
            if (hour >= busyEnd && hour < busyEnd + RampHours)
            {
                double f = (hour - busyEnd) / RampHours;
                return Math.Max(NightFloor, (int)Math.Round(busy + (NightFloor - busy) * f));
            }
            return NightFloor;
        }

        /// <summary>The lit share the renderer derives at night (lightFactor 1, powered): 0.2 + presence x 0.8 / 255.</summary>
        public static double LitShare(int presence) => 0.2 + Math.Max(0, Math.Min(255, presence)) * 0.0031372549;
    }
}
