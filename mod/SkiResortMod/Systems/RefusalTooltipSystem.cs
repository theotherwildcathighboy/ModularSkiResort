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

        public const string KeyMidStationRefused = "SkiResort.MidStation.REFUSED";
        public const string KeyMidStationSnapped = "SkiResort.MidStation.SNAPPED";

        private MidStationSnapSystem m_MidSnap;
        private StringTooltip m_MidRefusedLine, m_MidSnappedLine;
        private PowerJoinRefusalSystem m_PowerJoin;
        private StationFacingRefusalSystem m_StationFacing;
        private StringTooltip m_PowerJoinLine;
        private StringTooltip m_StationFacingLine;
        private StringTooltip m_StationBankLine;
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
            m_MidSnap = World.GetOrCreateSystemManaged<MidStationSnapSystem>();
            m_MidRefusedLine = Line("skiMidStationRefused", KeyMidStationRefused);
            m_MidSnappedLine = new StringTooltip { path = "skiMidStationSnapped", value = LocalizedString.Id(KeyMidStationSnapped), color = TooltipColor.Success };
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
                    if (m_StationFacing.RefusingBankNow)
                        AddMouseTooltip(m_StationBankLine);
                    if (m_StationFacing.RefusingMidNow)
                        AddMouseTooltip(m_MidRefusedLine);
                    else if (m_MidSnap.Snapped && !m_StationFacing.RefusingNow)
                        AddMouseTooltip(m_MidSnappedLine);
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
