// Mouse tooltip for refusals no vanilla tooltip explains. While a preview holds a refusal, one error line says why: PowerJoinRefusalSystem (a vanilla
// HV line joining a lift, SkiResort.PowerJoin.REFUSED) and StationFacingRefusalSystem (a station snapped onto a lift line end facing away
// from it, SkiResort.StationFacing.REFUSED). The vanilla tooltips show no text for our Error. It carries no ErrorType icon. The pattern is
// the same as TrailTooltipSystem.
// A third row says why the hub's Connect left a cat track as it was (TrailSystem.JoinRefusal). The click is on the panel, where the game draws
// no mouse tooltip, so the two lines wait for the pointer to come back over the map and then stay JoinShownFrames.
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
        private TrailSystem m_Trails;
        private StringTooltip m_JoinHead, m_JoinWhy;
        private int m_JoinSeq, m_JoinFrames;

        /// <summary>The frames the Connect refusal is on screen, and how long it waits for the pointer (seconds).</summary>
        private const int JoinShownFrames = 360;
        private const float JoinWaitS = 30f;
        // One latch per row (tripped = that row is off until the next load): a throw in one row never silences the other
        private ErrorLatch m_PowerJoinError, m_StationFacingError, m_JoinError;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PowerJoin = World.GetOrCreateSystemManaged<PowerJoinRefusalSystem>();
            m_StationFacing = World.GetOrCreateSystemManaged<StationFacingRefusalSystem>();
            m_PowerJoinLine = Line("skiPowerJoinRefused", KeyPowerJoinRefused);
            m_StationFacingLine = Line("skiStationFacingRefused", KeyStationFacingRefused);
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_JoinHead = new StringTooltip { path = "skiTrackJoinRefused", color = TooltipColor.Warning };
            m_JoinWhy = new StringTooltip { path = "skiTrackJoinWhy", color = TooltipColor.Warning };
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
                }
                catch (Exception ex)
                {
                    Fail(ref m_StationFacingError, "reversed-station tooltip", ex);
                }
            }
            if (!m_JoinError.Tripped)
            {
                try
                {
                    JoinRefusalLines();
                }
                catch (Exception ex)
                {
                    Fail(ref m_JoinError, "cat track Connect tooltip", ex);
                }
            }
        }

        private void JoinRefusalLines()
        {
            TrailSystem.TrackJoinRefusal r = m_Trails.JoinRefusal;
            if (r.Seq == 0)
            {
                m_JoinFrames = 0;
                return;
            }
            if (r.Seq != m_JoinSeq)
            {
                m_JoinSeq = r.Seq;
                // an old one is not news: the pointer stayed on the panel too long
                m_JoinFrames = UnityEngine.Time.realtimeSinceStartup - r.At <= JoinWaitS ? JoinShownFrames : 0;
                m_JoinHead.value = TrailTooltipSystem.GradeText(r.Head);
                m_JoinWhy.value = TrailTooltipSystem.GradeText(r.Why);
            }
            if (m_JoinFrames <= 0)
                return;
            m_JoinFrames--;
            AddMouseTooltip(m_JoinHead);
            AddMouseTooltip(m_JoinWhy);
        }

        private static void Fail(ref ErrorLatch latch, string what, Exception ex) =>
            latch.Fail(nameof(RefusalTooltipSystem), $" — {what} disabled until the next game load (the refusal itself still works)", ex);
    }
}
