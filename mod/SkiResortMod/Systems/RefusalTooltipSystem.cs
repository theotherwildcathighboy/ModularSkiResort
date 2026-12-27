// Mouse tooltip for refusals no vanilla tooltip explains. While a preview holds a refusal, one error line says why: PowerJoinRefusalSystem (a vanilla
// HV line joining a lift, SkiResort.PowerJoin.REFUSED) and StationFacingRefusalSystem (a station snapped onto a lift line end facing away
// from it, SkiResort.StationFacing.REFUSED, a T-bar bottom station on too steep ground, the lift tool's TBAR_BASE, or the upper base of a mid
// station under too steep a hill, SkiResort.MidStation.REFUSED). A station that snaps to a mid station gets one plain line (MidStationSnapSystem). The vanilla tooltips show no text for our Error. It carries no ErrorType icon. The pattern is
// the same as TrailTooltipSystem.
// In Mod.cs, the system runs UpdateAfter TempCostTooltipSystem at UITooltip. A "!!!" ERROR disables that row only, for the rest of the
// session (the refusals themselves still work; the other row keeps working).

using System;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Game.UI.Widgets;

namespace SkiResortMod.Systems
{
    public sealed partial class RefusalTooltipSystem : TooltipSystemBase
    {
        public const string KeyPowerJoinRefused = "SkiResort.PowerJoin.REFUSED";
        public const string KeyStationFacingRefused = "SkiResort.StationFacing.REFUSED";
        public const string KeyStationBankRefused = "SkiResort.LiftTool.TBAR_BASE";
        public const string KeyStationSteepRefused = "SkiResort.LiftTool.TBAR_GRADE";
        public const string KeyStationTiltRefused = "SkiResort.LiftTool.TBAR_TILT";

        public const string KeyMidStationRefused = "SkiResort.MidStation.REFUSED";
        public const string KeyMidStationSnapped = "SkiResort.MidStation.SNAPPED";
        public const string KeyMidStationLeft = "SkiResort.MidStation.SNAPPED_LEFT";
        public const string KeyMidStationRight = "SkiResort.MidStation.SNAPPED_RIGHT";

        public const string KeyCannonSteep = "SkiResort.Tooltip.CANNON_STEEP";
        public const string KeyCannonFlat = "SkiResort.Tooltip.CANNON_FLAT";
        public const string KeyCannonTurned = "SkiResort.Tooltip.CANNON_TURNED";

        private CannonAimSystem m_CannonAim;
        private StringTooltip m_CannonSteepLine, m_CannonFlatLine, m_CannonTurnedLine;
        private MidStationSnapSystem m_MidSnap;
        private StringTooltip m_MidRefusedLine, m_MidSnappedLine, m_MidLeftLine, m_MidRightLine;
        private PowerJoinRefusalSystem m_PowerJoin;
        private StationFacingRefusalSystem m_StationFacing;
        private StringTooltip m_PowerJoinLine;
        private StringTooltip m_StationFacingLine;
        private StringTooltip m_StationBankLine, m_StationSteepLine, m_StationTiltLine;
        // One latch per row (tripped = that row is off until the next load): a throw in one row never silences the other
        private ErrorLatch m_PowerJoinError, m_StationFacingError;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PowerJoin = World.GetOrCreateSystemManaged<PowerJoinRefusalSystem>();
            m_StationFacing = World.GetOrCreateSystemManaged<StationFacingRefusalSystem>();
            m_PowerJoinLine = Line("skiPowerJoinRefused", KeyPowerJoinRefused);
            m_StationFacingLine = Line("skiStationFacingRefused", KeyStationFacingRefused);
            m_StationBankLine = Line("skiStationBankRefused", KeyStationBankRefused);
            m_StationSteepLine = Line("skiStationBankRefused", KeyStationSteepRefused);
            m_StationTiltLine = Line("skiStationBankRefused", KeyStationTiltRefused);
            m_MidSnap = World.GetOrCreateSystemManaged<MidStationSnapSystem>();
            m_MidRefusedLine = Line("skiMidStationRefused", KeyMidStationRefused);
            m_MidSnappedLine = new StringTooltip { path = "skiMidStationSnapped", value = LocalizedString.Id(KeyMidStationSnapped), color = TooltipColor.Success };
            m_MidLeftLine = new StringTooltip { path = "skiMidStationSnapped", value = LocalizedString.Id(KeyMidStationLeft), color = TooltipColor.Success };
            m_MidRightLine = new StringTooltip { path = "skiMidStationSnapped", value = LocalizedString.Id(KeyMidStationRight), color = TooltipColor.Success };
            m_CannonAim = World.GetOrCreateSystemManaged<CannonAimSystem>();
            m_CannonSteepLine = Line("skiCannonSteep", KeyCannonSteep);
            m_CannonFlatLine = new StringTooltip { path = "skiCannonFlat", value = LocalizedString.Id(KeyCannonFlat), color = TooltipColor.Warning };
            m_CannonTurnedLine = new StringTooltip { path = "skiCannonTurned", value = LocalizedString.Id(KeyCannonTurned), color = TooltipColor.Warning };
            Mod.Log.Info($"{nameof(RefusalTooltipSystem)} created");
        }

        private static StringTooltip Line(string path, string key) =>
            new StringTooltip { path = path, value = LocalizedString.Id(key), color = TooltipColor.Error };

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(RefusalTooltipSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_PowerJoinError.Tripped)
            {
                try
                {
                    if (m_PowerJoin.RefusingNow)
                        AddMouseTooltip(m_PowerJoinLine);
                }
                catch (Exception ex)
                {
                    Fail(ref m_PowerJoinError, "power-line refusal tooltip", ex);
                }
            }
            if (!m_StationFacingError.Tripped)
            {
                try
                {
                    if (m_StationFacing.RefusingNow)
                        AddMouseTooltip(m_StationFacingLine);
                    TBarRefusal ground = m_StationFacing.RefusingBankNow;
                    if (ground != TBarRefusal.None)
                        AddMouseTooltip(ground == TBarRefusal.Grade ? m_StationSteepLine : ground == TBarRefusal.Tilt ? m_StationTiltLine : m_StationBankLine);
                    if (m_StationFacing.RefusingMidNow)
                        AddMouseTooltip(m_MidRefusedLine);
                    else if (m_MidSnap.Snapped && !m_StationFacing.RefusingNow)
                        AddMouseTooltip(m_MidSnap.Bend == MidBend.Left ? m_MidLeftLine : m_MidSnap.Bend == MidBend.Right ? m_MidRightLine : m_MidSnappedLine);
                    CannonSpot spot = m_CannonAim.Spot;
                    if (spot == CannonSpot.Steep || spot == CannonSpot.Flat || spot == CannonSpot.Turned)
                        AddMouseTooltip(spot == CannonSpot.Steep ? m_CannonSteepLine : spot == CannonSpot.Flat ? m_CannonFlatLine : m_CannonTurnedLine);
                }
                catch (Exception ex)
                {
                    Fail(ref m_StationFacingError, "reversed-station tooltip", ex);
                }
            }
        }

        private static void Fail(ref ErrorLatch latch, string what, Exception ex) =>
            latch.Fail(nameof(RefusalTooltipSystem), $" — {what} disabled until the next game load (the refusal itself still works)", ex);
    }
}
