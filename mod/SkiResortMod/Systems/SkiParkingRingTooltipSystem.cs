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

        /// <summary>The lines at a Ski Bus Stop: what is wrong with the place, and who lives near it. The time of the ride belongs below them,
        /// as a tooltip of its own.</summary>
        private void ShowDepot(SkiDayRules.DepotSpot spot, int nearM)
        {
            if (spot != SkiDayRules.DepotSpot.InTown)
                ShowDepotSpot(spot, nearM);
            ShowDepotPeople(SkiBusWalkRules.LineOf(spot, m_Walk.People), m_Walk.People);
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
