// Mouse tooltip of a lodge or bus depot being placed. At a road, SkiAreaRingOverlaySystem draws a bright blue ring around the ghost
// (SkiParkingRules.RadiusM) and the line says what it is: only the car spaces inside the ring count for the lodge. Off-road there is no
// ring, no guest arrives there. The line then says what the lodge needs, or that a cat track already supplies it. Same pattern as SkiSnowLineTooltipSystem: one StringTooltip widget as a field, the LocalizedString rebuilt only
// when the radius text changes (never per frame). Mod.cs: UpdateAfter TempCostTooltipSystem at UITooltip. A "!!!" ERROR disables it until the
// next load. A selected lodge shows its ring without the line (no cursor to hang it on). A bus depot being placed gets its own line here.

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
        public const string KeyDepotTown = "SkiResort.Tooltip.DEPOT_IN_TOWN";
        public const string KeyDepotNoLodge = "SkiResort.Tooltip.DEPOT_NO_LODGE";

        private SkiAreaRingOverlaySystem m_Rings;
        private StringTooltip m_Line;
        private ErrorLatch m_Error;   // tripped = off until the next load
        private int m_ShownUnits = -1;   // the unit options can change in a session
        private SkiAreaRingOverlaySystem.ParkingRingMode m_ShownMode;
        private StringTooltip m_Depot;
        private int m_DepotUnits = -1, m_DepotShownM;
        private SkiDayRules.DepotSpot m_DepotShown;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Rings = World.GetOrCreateSystemManaged<SkiAreaRingOverlaySystem>();
            m_Line = new StringTooltip
            {
                path = "skiParkingRing",
                color = TooltipColor.Info,
            };
            m_Depot = new StringTooltip { path = "skiDepot" };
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
            if (m_Error.Tripped || !parkingLine && spot == SkiDayRules.DepotSpot.None)
                return;
            try
            {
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
                m_Error.Fail(nameof(SkiParkingRingTooltipSystem), " — the parking ring and bus depot tooltips are off until the next game load", e);
            }
        }

        private void ShowDepot(SkiDayRules.DepotSpot spot, int nearM)
        {
            int units = DisplayState.Packed;
            if (units != m_DepotUnits || spot != m_DepotShown || nearM != m_DepotShownM)
            {
                m_DepotUnits = units;
                m_DepotShown = spot;
                m_DepotShownM = nearM;
                m_Depot.value = spot == SkiDayRules.DepotSpot.NearLodge
                    ? LocalizedString.Id(KeyDepotNear, ("DIST", DisplayText.Length(nearM)))
                    : LocalizedString.Id(spot == SkiDayRules.DepotSpot.InTown ? KeyDepotTown : KeyDepotNoLodge);
                m_Depot.color = spot == SkiDayRules.DepotSpot.InTown ? TooltipColor.Info : TooltipColor.Warning;
            }
            AddMouseTooltip(m_Depot);
        }
    }
}
