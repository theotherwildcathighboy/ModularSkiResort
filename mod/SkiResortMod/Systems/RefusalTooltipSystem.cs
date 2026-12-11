// Mouse tooltip for the two refusal systems. While a preview holds a refusal, one error line says why: PowerJoinRefusalSystem (a vanilla
// HV line joining a lift, SkiResort.PowerJoin.REFUSED) and StationFacingRefusalSystem (a station snapped onto a lift line end facing away
// from it, SkiResort.StationFacing.REFUSED). The vanilla tooltips show no text for our Error. It carries no ErrorType icon. The pattern is
// the same as CatTrackGradeTooltipSystem.
// In Mod.cs, the system runs UpdateAfter TempCostTooltipSystem at UITooltip. A "!!!" ERROR disables it until the next load (the refusals
// themselves still work).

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
        private bool m_Disabled;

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
            if (m_Disabled)
                return;
            try
            {
                if (m_PowerJoin.RefusingNow)
                    AddMouseTooltip(m_PowerJoinLine);
                if (m_StationFacing.RefusingNow)
                    AddMouseTooltip(m_StationFacingLine);
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! {nameof(RefusalTooltipSystem)} EXCEPTION — the power-line and reversed-station refusal tooltips are " +
                              $"disabled until the next game load (the refusals themselves still work):\n{ex}");
            }
        }
    }
}
