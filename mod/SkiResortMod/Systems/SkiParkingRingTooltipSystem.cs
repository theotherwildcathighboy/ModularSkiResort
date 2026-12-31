// Mouse tooltip of a lodge or bus depot being placed. At a road, SkiAreaRingOverlaySystem draws a bright blue ring around the ghost
// (SkiParkingRules.RadiusM) and the line says what it is: only the car spaces inside the ring count for the lodge. Off-road there is no
// ring, no guest arrives there. The line then says what the lodge needs, or that a cat track already supplies it. Same pattern as SkiSnowLineTooltipSystem: one StringTooltip widget as a field, the LocalizedString rebuilt only
// when the radius text changes (never per frame). Mod.cs: UpdateAfter TempCostTooltipSystem at UITooltip. A "!!!" ERROR disables it until the
// next load. A selected lodge shows its ring without the line (no cursor to hang it on). A bus depot and an
// avalanche cannon being placed get their own lines here.

using System;
using Game.UI.Localization;
using Game.UI.Tooltip;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiParkingRingTooltipSystem : TooltipSystemBase
    {
        public const string KeyRing = "SkiResort.Tooltip.PARKING_RING";
        public const string KeyOffRoad = "SkiResort.Tooltip.LODGE_OFF_ROAD";
        public const string KeySupplied = "SkiResort.Tooltip.LODGE_SUPPLIED";
        public const string KeyDepotNear = "SkiResort.Tooltip.DEPOT_NEAR_LODGE";
        public const string KeyDepotPeople = "SkiResort.Tooltip.DEPOT_PEOPLE";
        public const string KeyDepotOne = "SkiResort.Tooltip.DEPOT_PEOPLE_ONE";
        public const string KeyDepotNobody = "SkiResort.Tooltip.DEPOT_PEOPLE_NONE";
        public const string KeyDepotNoLodge = "SkiResort.Tooltip.DEPOT_NO_LODGE";
        public const string KeyDepotDropOff = "SkiResort.Tooltip.DEPOT_DROP_OFF";
        public const string KeyRideWaits = "SkiResort.Tooltip.DEPOT_RIDE_WAITS";
        public const string KeyRideMeasuring = "SkiResort.Tooltip.DEPOT_RIDE_MEASURING";
        public const string KeyRideShares = "SkiResort.Tooltip.DEPOT_RIDE_SHARES";
        public const string KeyRideOwn = "SkiResort.Tooltip.DEPOT_RIDE_OWN";
        public const string KeyRideOwnStation = "SkiResort.Tooltip.DEPOT_RIDE_OWN_STATION";
        public const string KeyRideTooLong = "SkiResort.Tooltip.DEPOT_RIDE_TOO_LONG";
        public const string KeyRideNoRoad = "SkiResort.Tooltip.DEPOT_RIDE_NO_ROAD";
        public const string KeyRuns = "SkiResort.Tooltip.DEPOT_RUNS";
        public const string KeyRunsOne = "SkiResort.Tooltip.DEPOT_RUNS_ONE";

        public const string KeyCannon = "SkiResort.Tooltip.CANNON_COVERS";
        public const string KeyCannonOne = "SkiResort.Tooltip.CANNON_COVERS_ONE";
        public const string KeyCannonNone = "SkiResort.Tooltip.CANNON_COVERS_NONE";
        public const string KeyCannonTaken = "SkiResort.Tooltip.CANNON_TAKEN";
        public const string KeyCannonPatrol = "SkiResort.Tooltip.CANNON_NO_PATROL";
        public const string KeyCannonLow = "SkiResort.Tooltip.CANNON_LOW";
        public const string KeyCannonBehind = "SkiResort.Tooltip.CANNON_BEHIND";

        private SkiAreaRingOverlaySystem m_Rings;
        private SkiCoverageOverlaySystem m_Coverage;
        private StringTooltip m_Cannon, m_CannonPatrol, m_CannonBehind, m_DropOff;
        private int m_CannonUnits = -1;
        private SkiCoverageOverlaySystem.CannonGhost m_CannonShown;
        private StringTooltip m_Line;
        private ErrorLatch m_Error;   // tripped = off until the next load
        private int m_ShownUnits = -1;   // the unit options can change in a session
        private SkiAreaRingOverlaySystem.ParkingRingMode m_ShownMode;
        private StringTooltip m_Depot;
        private int m_DepotUnits = -1, m_DepotShownM;
        private SkiDayRules.DepotSpot m_DepotShown;
        private SkiBusWalkOverlaySystem m_Walk;
        private StringTooltip m_DepotPeople;
        private int m_PeopleUnits = -1, m_PeopleShown = -1;
        private SkiCoachSystem m_Coaches;
        private StringTooltip m_DepotRide, m_DepotRuns;
        private SkiBusPreviewRules.Answer m_RideShown;
        private bool m_RideOfStation;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Rings = World.GetOrCreateSystemManaged<SkiAreaRingOverlaySystem>();
            m_Coverage = World.GetOrCreateSystemManaged<SkiCoverageOverlaySystem>();
            m_Cannon = new StringTooltip { path = "skiCannon" };
            m_CannonPatrol = new StringTooltip { path = "skiCannonPatrol", color = TooltipColor.Warning, value = LocalizedString.Id(KeyCannonPatrol) };
            m_CannonBehind = new StringTooltip { path = "skiCannonBehind", color = TooltipColor.Warning, value = LocalizedString.Id(KeyCannonBehind) };
            m_DropOff = new StringTooltip { path = "skiDepotDropOff", color = TooltipColor.Info, value = LocalizedString.Id(KeyDepotDropOff) };
            m_Line = new StringTooltip
            {
                path = "skiParkingRing",
                color = TooltipColor.Info,
            };
            m_Walk = World.GetOrCreateSystemManaged<SkiBusWalkOverlaySystem>();
            m_Depot = new StringTooltip { path = "skiDepot", color = TooltipColor.Warning };
            m_DepotPeople = new StringTooltip { path = "skiDepotPeople", color = TooltipColor.Info };
            m_Coaches = World.GetOrCreateSystemManaged<SkiCoachSystem>();
            m_DepotRide = new StringTooltip { path = "skiDepotRide" };
            m_DepotRuns = new StringTooltip { path = "skiDepotRuns", color = TooltipColor.Warning };
            Mod.Log.Info($"{nameof(SkiParkingRingTooltipSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiParkingRingTooltipSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            SkiAreaRingOverlaySystem.ParkingRingMode mode = m_Rings.ParkingMode;
            bool parkingLine = mode != SkiAreaRingOverlaySystem.ParkingRingMode.None && mode != SkiAreaRingOverlaySystem.ParkingRingMode.LodgeSelected;
            SkiDayRules.DepotSpot spot = m_Rings.DepotSpot;
            SkiCoverageOverlaySystem.CannonGhost cannon = m_Coverage.Ghost;
            if (m_Error.Tripped || !parkingLine && !cannon.Shown && spot == SkiDayRules.DepotSpot.None)
                return;
            try
            {
                if (cannon.Shown)
                {
                    ShowCannon(cannon);
                    return;
                }
                if (spot == SkiDayRules.DepotSpot.DropOff)
                {
                    AddMouseTooltip(m_DropOff);   // nobody gets on there in the morning: no line about the people nearby
                    return;
                }
                if (spot != SkiDayRules.DepotSpot.None)
                {
                    ShowDepot(spot, m_Rings.DepotLodgeM);
                    return;
                }
                int units = DisplayState.Packed;
                if (units != m_ShownUnits || mode != m_ShownMode)
                {
                    m_ShownUnits = units;
                    m_ShownMode = mode;
                    // m / yd by the game's unit setting, like the survey line's radius.
                    m_Line.value = mode == SkiAreaRingOverlaySystem.ParkingRingMode.PlacingOffRoad
                        ? LocalizedString.Id(KeyOffRoad, ("DIST", DisplayText.Length(BaseAreaRules.OutlineM)))
                        : mode == SkiAreaRingOverlaySystem.ParkingRingMode.PlacingSupplied
                            ? LocalizedString.Id(KeySupplied)
                            : LocalizedString.Id(KeyRing, ("RADIUS", DisplayText.Length(SkiParkingRules.RadiusM)));
                    m_Line.color = mode == SkiAreaRingOverlaySystem.ParkingRingMode.PlacingOffRoad ? TooltipColor.Warning : TooltipColor.Info;
                }
                AddMouseTooltip(m_Line);
            }
            catch (Exception e)
            {
                m_Error.Fail(nameof(SkiParkingRingTooltipSystem), " — the parking ring, bus depot and avalanche cannon tooltips are off until the next game load", e);
            }
        }

        /// <summary>How many trails the cannon in the hand would cover that no other one covers, and whether anybody runs it there.</summary>
        private void ShowCannon(in SkiCoverageOverlaySystem.CannonGhost ghost)
        {
            int units = DisplayState.Packed;
            if (units != m_CannonUnits || ghost.Gained != m_CannonShown.Gained || ghost.Work.Reached != m_CannonShown.Work.Reached || ghost.Work.Low != m_CannonShown.Work.Low || !m_CannonShown.Shown)
            {
                m_CannonUnits = units;
                m_Cannon.value = ghost.Work.Idle == CannonIdle.TooLow ? LocalizedString.Id(KeyCannonLow)
                    : ghost.Work.Reached == 0 ? LocalizedString.Id(KeyCannonNone, ("DIST", DisplayText.Length(AvalancheCannonRules.ReachM)))
                    : ghost.Gained == 0 ? LocalizedString.Id(KeyCannonTaken)
                    : ghost.Gained == 1 ? LocalizedString.Id(KeyCannonOne)
                    : LocalizedString.Id(KeyCannon, ("N", new LocalizedNumber<int>(ghost.Gained, "integer")));
                m_Cannon.color = ghost.Gained == 0 ? TooltipColor.Warning : TooltipColor.Info;
            }
            m_CannonShown = ghost;
            AddMouseTooltip(m_Cannon);
            if (ghost.Work.Idle == CannonIdle.NoPatrol)
                AddMouseTooltip(m_CannonPatrol);
            if (ghost.Work.Behind)
                AddMouseTooltip(m_CannonBehind);
        }

        /// <summary>The lines at a Ski Bus Stop: what is wrong with the place, who lives near it, and the ride to the hill.</summary>
        private void ShowDepot(SkiDayRules.DepotSpot spot, int nearM)
        {
            if (spot != SkiDayRules.DepotSpot.InTown)
                ShowDepotSpot(spot, nearM);
            ShowDepotPeople(SkiBusWalkRules.LineOf(spot, m_Walk.People), m_Walk.People);
            if (spot == SkiDayRules.DepotSpot.InTown && m_Rings.Depot.Road != Unity.Entities.Entity.Null)
                ShowRide(m_Coaches.PreviewAnswer);
        }

        /// <summary>Whose buses the stop would have, how long the ride takes, and what a longer route costs each bus.</summary>
        private void ShowRide(in SkiBusPreviewRules.Answer ride)
        {
            if (ride.Line == SkiBusPreviewRules.Line.None)
                return;
            bool station = m_Rings.Depot.Station;
            if (!ride.Same(m_RideShown) || station != m_RideOfStation)
            {
                m_RideShown = ride;
                m_RideOfStation = station;
                m_DepotRide.color = ride.Line == SkiBusPreviewRules.Line.TooLong || ride.Line == SkiBusPreviewRules.Line.NoRoad ? TooltipColor.Warning : TooltipColor.Info;
                m_DepotRide.value = LocalizedString.Id(KeyOf(ride.Line, station), ("N", new LocalizedNumber<int>(ride.Minutes, "integer")));
                if (ride.FewerRuns)
                    m_DepotRuns.value = LocalizedString.Id(ride.Runs == 1 ? KeyRunsOne : KeyRuns, ("N", new LocalizedNumber<int>(ride.Runs, "integer")), ("WAS", new LocalizedNumber<int>(ride.RunsBefore, "integer")));
            }
            AddMouseTooltip(m_DepotRide);
            if (ride.FewerRuns)
                AddMouseTooltip(m_DepotRuns);
        }

        private static string KeyOf(SkiBusPreviewRules.Line line, bool station)
        {
            switch (line)
            {
                case SkiBusPreviewRules.Line.Waits: return KeyRideWaits;
                case SkiBusPreviewRules.Line.Shares: return KeyRideShares;
                case SkiBusPreviewRules.Line.Own: return station ? KeyRideOwnStation : KeyRideOwn;
                case SkiBusPreviewRules.Line.TooLong: return KeyRideTooLong;
                case SkiBusPreviewRules.Line.NoRoad: return KeyRideNoRoad;
                default: return KeyRideMeasuring;
            }
        }

        private void ShowDepotPeople(SkiBusWalkRules.Line line, int people)
        {
            if (line == SkiBusWalkRules.Line.None)
                return;
            int units = DisplayState.Packed;
            if (units != m_PeopleUnits || people != m_PeopleShown)
            {
                m_PeopleUnits = units;
                m_PeopleShown = people;
                ILocElement dist = DisplayText.Length(SkiBusPlanRules.WalkM);
                m_DepotPeople.value = line == SkiBusWalkRules.Line.Nobody ? LocalizedString.Id(KeyDepotNobody, ("DIST", dist))
                    : line == SkiBusWalkRules.Line.One ? LocalizedString.Id(KeyDepotOne, ("DIST", dist))
                    : LocalizedString.Id(KeyDepotPeople, ("N", new LocalizedNumber<int>(people, "integer")), ("DIST", dist));
            }
            AddMouseTooltip(m_DepotPeople);
        }

        private void ShowDepotSpot(SkiDayRules.DepotSpot spot, int nearM)
        {
            int units = DisplayState.Packed;
            if (units != m_DepotUnits || spot != m_DepotShown || nearM != m_DepotShownM)
            {
                m_DepotUnits = units;
                m_DepotShown = spot;
                m_DepotShownM = nearM;
                m_Depot.value = spot == SkiDayRules.DepotSpot.NearLodge ? LocalizedString.Id(KeyDepotNear, ("DIST", DisplayText.Length(nearM)))
                    : LocalizedString.Id(KeyDepotNoLodge);
            }
            AddMouseTooltip(m_Depot);
        }
    }
}
