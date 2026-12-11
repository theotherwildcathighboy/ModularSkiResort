// Mouse tooltip for the two refusal systems. While a preview holds a refusal, one error line says why: PowerJoinRefusalSystem (a vanilla
// HV line joining a lift, SkiResort.PowerJoin.REFUSED) and StationFacingRefusalSystem (a station snapped onto a lift line end facing away
// from it, SkiResort.StationFacing.REFUSED). The vanilla tooltips show no text for our Error. It carries no ErrorType icon. The pattern is
// the same as CatTrackGradeTooltipSystem.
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

        private PowerJoinRefusalSystem m_PowerJoin;
        private StationFacingRefusalSystem m_StationFacing;
        private StringTooltip m_PowerJoinLine;
        private StringTooltip m_StationFacingLine;
        private bool m_PowerJoinDisabled, m_StationFacingDisabled;   // one latch per row: a throw in one row never silences the other

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PowerJoin = World.GetOrCreateSystemManaged<PowerJoinRefusalSystem>();
            m_StationFacing = World.GetOrCreateSystemManaged<StationFacingRefusalSystem>();
            m_PowerJoinLine = Line("skiPowerJoinRefused", KeyPowerJoinRefused);
            m_StationFacingLine = Line("skiStationFacingRefused", KeyStationFacingRefused);
            Mod.Log.Info($"{nameof(RefusalTooltipSystem)} created");
        }

        private static StringTooltip Line(string path, string key) =>
            new StringTooltip { path = path, value = LocalizedString.Id(key), color = TooltipColor.Error };

        protected override void OnUpdate()
        {
            if (!m_PowerJoinDisabled)
            {
                try
                {
                    if (m_PowerJoin.RefusingNow)
                        AddMouseTooltip(m_PowerJoinLine);
                }
                catch (Exception ex)
                {
                    m_PowerJoinDisabled = true;
                    Fail("power-line refusal tooltip", ex);
                }
            }
            if (!m_StationFacingDisabled)
            {
                try
                {
                    if (m_StationFacing.RefusingNow)
                        AddMouseTooltip(m_StationFacingLine);
                }
                catch (Exception ex)
                {
                    m_StationFacingDisabled = true;
                    Fail("reversed-station tooltip", ex);
                }
            }
        }

        private static void Fail(string what, Exception ex) =>
            Mod.Log.Error($"!!! {nameof(RefusalTooltipSystem)} EXCEPTION — {what} disabled until the next game load (the refusal itself still " +
                          $"works):\n{ex}");
    }
}
