// The trail tool's park mode lines: the prompt with the picked feature, its price (red when the city cannot pay), why it does
// not fit (the same REFUSE_PARK_* text as the click's notice), and the season rule. The notice line
// carries the picked feature's numbers (W, MIN, MAX, N): a REFUSE_PARK_* notice names the same limit as the live warning. Both carry
// what the rule measured (PCT, DEG, D: TerrainParkRules.ParkMeasure; the notice the tool's measure of its click).

using System;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailTooltipSystem
    {
        private IntTooltip m_ParkFee;
        private StringTooltip m_ParkEarth;

        private void ParkLines()
        {
            TrailStrokeToolSystem.ParkLive live = m_Tool.ParkCurrent;
            ParkSpec spec = TerrainParkRules.Palette[m_Tool.ParkPick];
            LocalizedString feature = LocalizedString.Id("SkiResort.Park." + spec.Key);
            m_Prompt.value = LocalizedString.Id(Prefix + "PROMPT_PARK", ("FEATURE", feature));
            AddMouseTooltip(m_Prompt);
            if (live == null || !live.HasCursor)
                return;
            // A feature under the cursor gets no price line (right click to go back is standard); one that waits says why
            if (live.HoverFeature >= 0)
            {
                ParkWaitLine(live.HoverFeature);
                return;
            }
            if (m_ParkFee == null)
                m_ParkFee = new IntTooltip
                {
                    path = "skiParkFee",
                    icon = "Media/Game/Icons/Money.svg",
                    label = LocalizedString.Id(Prefix + "PARK_FEE"),
                    unit = "money",
                };
            m_ParkFee.value = live.Price;
            m_ParkFee.color = live.CanPay ? TooltipColor.Info : TooltipColor.Error;
            AddMouseTooltip(m_ParkFee);
            if (live.Earth?.Raster != null && live.Earth.Cost > 0)
            {
                // the halfpipe's bed (TrailStrokeToolSystem.PipeEarth.cs): the earth cost is in the fee above
                if (m_ParkEarth == null)
                    m_ParkEarth = new StringTooltip { path = "skiParkEarth", color = TooltipColor.Info };
                PipeEarthRaster r = live.Earth.Raster;
                m_ParkEarth.value = LocalizedString.Id(Prefix + "PARK_EARTH", ("MONEY", new LocalizedNumber<int>(live.Earth.Cost, "money")),
                    ("VOL", DisplayText.Volume(r.CutM3 + r.FillM3)), ("DEPTH", DisplayText.Length(math.ceil(math.max(r.MaxCutM, r.MaxFillM) * 10f) / 10f)));
                AddMouseTooltip(m_ParkEarth);
            }
            if (live.Refusal != ParkRefusal.None)
            {
                m_Warn.value = ParkText("NOTICE_REFUSE_PARK_" + TerrainParkRules.RefusalKey(live.Refusal), spec, 0, live.Measure);
                AddMouseTooltip(m_Warn);
            }
            else if (!live.CanPay)
            {
                m_Warn.value = LocalizedString.Id(Prefix + "NO_MONEY");
                AddMouseTooltip(m_Warn);
            }
            else
            {
                m_Snow.value = LocalizedString.Id(Prefix + (spec.Kind == TerrainParkRules.KindPipe ? "PARK_SEASON_PIPE" : "PARK_SEASON"));
                m_Snow.color = TooltipColor.Info;
                AddMouseTooltip(m_Snow);
            }
        }

        /// <summary>The line over a placed feature that does not stand: why, with the snow under it now and the depth it waits for in the
        /// player's depth unit (ParkFeatureSystem.WaitOf).</summary>
        private void ParkWaitLine(int item)
        {
            ParkWaitInfo w = ParkFeatureSystem.Current?.WaitOf(m_Tool.ParkTarget, item) ?? default;
            if (w.Why == ParkWait.None)
                return;
            if (w.Why == ParkWait.NoGuns)
                m_Snow.value = LocalizedString.Id(Prefix + "PARK_WAIT_GUNS");
            else if (w.NowM < 0f)
                m_Snow.value = LocalizedString.Id(Prefix + "PARK_WAIT_SNOW_NEW", ("NEED", DisplayText.SnowDepth(w.NeedM)));
            else
                m_Snow.value = LocalizedString.Id(Prefix + "PARK_WAIT_SNOW", ("NOW", DisplayText.SnowDepth(w.NowM)), ("NEED", DisplayText.SnowDepth(w.NeedM)));
            m_Snow.color = TooltipColor.Warning;
            AddMouseTooltip(m_Snow);
        }

        /// <summary>NoticeLine for the park mode: the same notice with the picked feature's limits as arguments.</summary>
        private void ParkNoticeLine()
        {
            string notice = m_Trails.NoticeKey;
            if (notice == null || UnityEngine.Time.frameCount - m_Trails.NoticeFrame > NoticeFrames)
                return;
            bool bad = notice.StartsWith("REFUSE", StringComparison.Ordinal) || notice == "UNDO_NONE" || notice == "NOTHING";
            m_Notice.color = bad ? TooltipColor.Warning : TooltipColor.Success;
            m_Notice.value = ParkText("NOTICE_" + notice, TerrainParkRules.Palette[m_Tool.ParkPick], m_Trails.NoticeMoney, m_Tool.ParkClickMeasure);
            AddMouseTooltip(m_Notice);
        }

        private static LocalizedString ParkText(string key, ParkSpec spec, int money, ParkMeasure m) =>
            LocalizedString.Id(Prefix + key,
                // the measure rounded away from the limit, so a refused value never reads as the limit itself (17.6 % reads 17 %, not 18 %)
                ("PCT", DisplayText.Percent((int)(m.GradePct < spec.GradeMinPct ? math.floor(m.GradePct) : math.ceil(m.GradePct)))),
                ("DEG", DisplayText.Angle(math.ceil(m.BendDeg * 10f) / 10f)),
                ("MAXDEG", DisplayText.Angle(TerrainParkRules.PipeBendDeg)),
                ("D", DisplayText.Length(math.ceil(m.UnevenM * 10f) / 10f)),
                ("MAXD", DisplayText.Length(TerrainParkRules.PipeEvenM)),
                ("DEPTH", DisplayText.Length(math.ceil(m.DepthM * 10f) / 10f)),
                ("MAXDEPTH", DisplayText.Length(PipeEarthworks.EarthMaxM)),
                ("MONEY", new LocalizedNumber<int>(money, "money")),
                ("W", DisplayText.Length(math.ceil(spec.MinTrailWidthM * 10f) / 10f)),   // rounded up (10.23 m reads 10.3 m, not 10.2)
                ("MIN", DisplayText.Percent((int)spec.GradeMinPct)),
                ("MAX", DisplayText.Percent((int)spec.GradeMaxPct)),
                ("N", new LocalizedNumber<int>(TerrainParkRules.MaxPerTrail, "integer")));
    }
}
