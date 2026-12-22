// Mouse tooltip of a lodge being placed. At a road, SkiAreaRingOverlaySystem draws a bright blue ring around the ghost
// (SkiParkingRules.RadiusM) and the line says what it is: only the car spaces inside the ring count for the lodge. Off-road there is no
// ring, no guest arrives there. The line then says what the lodge needs, or that a cat track already supplies it. Same pattern as SkiSnowLineTooltipSystem: one StringTooltip widget as a field, the LocalizedString rebuilt only
// when the radius text changes (never per frame). Mod.cs: UpdateAfter TempCostTooltipSystem at UITooltip. A "!!!" ERROR disables it until the
// next load. A selected lodge shows its ring without the line (no cursor to hang it on).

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

        private SkiAreaRingOverlaySystem m_Rings;
        private StringTooltip m_Line;
        private ErrorLatch m_Error;   // tripped = off until the next load
        private int m_ShownUnits = -1;   // the unit options can change in a session
        private SkiAreaRingOverlaySystem.ParkingRingMode m_ShownMode;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Rings = World.GetOrCreateSystemManaged<SkiAreaRingOverlaySystem>();
            m_Line = new StringTooltip
            {
                path = "skiParkingRing",
                color = TooltipColor.Info,
            };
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
            if (m_Error.Tripped || mode == SkiAreaRingOverlaySystem.ParkingRingMode.None || mode == SkiAreaRingOverlaySystem.ParkingRingMode.LodgeSelected)
                return;
            try
            {
                int units = DisplayState.Packed;
                if (units != m_ShownUnits || mode != m_ShownMode)
                {
                    m_ShownUnits = units;
                    m_ShownMode = mode;
                    // m / yd by the game's unit setting, like the survey line's radius.
                    m_Line.value = mode == SkiAreaRingOverlaySystem.ParkingRingMode.PlacingOffRoad
                        ? LocalizedString.Id(KeyOffRoad, ("DIST", DisplayText.Length(LiftServedRule.LinkMeters)))
                        : mode == SkiAreaRingOverlaySystem.ParkingRingMode.PlacingSupplied
                            ? LocalizedString.Id(KeySupplied)
                            : LocalizedString.Id(KeyRing, ("RADIUS", DisplayText.Length(SkiParkingRules.RadiusM)));
                    m_Line.color = mode == SkiAreaRingOverlaySystem.ParkingRingMode.PlacingOffRoad ? TooltipColor.Warning : TooltipColor.Info;
                }
                AddMouseTooltip(m_Line);
            }
            catch (Exception e)
            {
                m_Error.Fail(nameof(SkiParkingRingTooltipSystem), " — the parking ring tooltip is off until the next game load", e);
            }
        }
    }
}
