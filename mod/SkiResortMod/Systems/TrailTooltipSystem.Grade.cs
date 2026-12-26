// TrailTooltipSystem.Grade.cs - the Cat track mode's grade lines after the rating, two at most: the focus piece's plan (length, steepest
// part against the limit, earthwork; green when it may be graded), then the first of the guard, the last grade refusal of Create
// (TrailSystem.SayGrade), a climb on foot, "Checking the ground...", the steep-bank note and Dig only. Every line is a LocaleEN key SkiResort.CatTrack.*
// (GradeMsg) with its {ARG} values in display units (GradeMsg.UnitOf). The player text check is GradeBatch GR-23.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Grade.md

using Game.UI.Localization;
using Game.UI.Tooltip;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailTooltipSystem
    {
        private StringTooltip m_GradeMode, m_GradePlan, m_GradeCheck, m_GradeGuard, m_GradeBank, m_GradeClimb, m_GradeNotice, m_RateNote;

        private static StringTooltip GradeTip(string path, TooltipColor color) => new StringTooltip { path = path, color = color };

        /// <summary>A long stroke rated on release (TrailRules.RatesLive): one line under the estimate while it is held.</summary>
        private void RateOnReleaseLine(TrailStrokeToolSystem.Live live)
        {
            if (live == null || !live.RateOnRelease)
                return;
            m_RateNote = m_RateNote ?? GradeTip("skiTrailRateNote", TooltipColor.Info);
            m_RateNote.value = LocalizedString.Id(Prefix + "RATED_ON_RELEASE");
            AddMouseTooltip(m_RateNote);
        }

        /// <summary>The focus piece's plan line shows (Cat track mode, a quick solve, a plan): the readout then leaves out the rating line,
        /// whose steepest value is of today's ground, not of the graded track. <paramref name="noPlan"/>: a drag or a stroke being drawn.</summary>
        private bool PlanShows(bool noPlan)
        {
            if (noPlan || !m_Tool.CatTrackMode)
                return false;
            TrackPieceGrade g = m_Tool.FocusGrade;
            return g != null && !g.NoGrading && g.Quick && !GradeInput.PlanMsg(g.Path, g.Prof, g.Raster, g.PlanParams ?? g.Params, g.Guard).IsEmpty;
        }

        /// <summary>The Cat track mode's lines (nothing in another mode), two at most: the plan, then the first of the guard, the create
        /// notice, a climb on foot, "Checking the ground", the steep bank and Dig only. A drag or a stroke being drawn shows no plan: the plan
        /// is of the focus piece as it is, and the climb is then <paramref name="live"/>'s. <paramref name="refusal"/>: the readout's; it already says that the trail leaves the city.</summary>
        private void GradeLines(bool noPlan, string refusal, TrailStrokeToolSystem.Live live)
        {
            if (!m_Tool.CatTrackMode)
                return;
            GradeTips();
            TrackPieceGrade g = noPlan ? null : m_Tool.FocusGrade;
            if (g != null && g.NoGrading)
            {
                GradeLine(m_GradeGuard, GradeMsg.Of("NO_GRADING"));
                return;
            }
            bool solved = g != null && g.Quick;
            if (solved)
            {
                GradeMsg plan = GradeInput.PlanMsg(g.Path, g.Prof, g.Raster, g.PlanParams ?? g.Params, g.Guard);
                if (!plan.IsEmpty)
                {
                    m_GradePlan.color = g.Prof != null && g.Prof.Feasible && g.Guard == GradeGuardKind.None ? TooltipColor.Success : TooltipColor.Warning;
                    GradeLine(m_GradePlan, plan);
                }
            }
            GradeMsg guard = solved ? GradeGuards.Reason(g.Guard) : GradeMsg.Empty;
            GradeMsg climb = solved ? g.ClimbMsg : noPlan && live != null ? live.ClimbMsg : GradeMsg.Empty;
            GradeMsg notice = m_Trails.FreshGradeNotice;
            if (TrackClimbRules.IsClimb(notice))
                notice = GradeMsg.Empty;   // it is of the track just built, and these lines are of another one
            if (solved && g.Guard == GradeGuardKind.CityLimits && refusal == CityLand.RefuseTrail)
                return;
            if (!guard.IsEmpty)
                GradeLine(m_GradeGuard, guard);
            else if (!notice.IsEmpty)
                GradeLine(m_GradeNotice, notice);
            else if (!climb.IsEmpty)
                GradeLine(m_GradeClimb, climb);
            else if (solved && g.Checking)
                GradeLine(m_GradeCheck, GradeMsg.Of("CHECKING"));
            else if (solved && g.Raster != null && g.Raster.SteepBankTexels > 0)
                GradeLine(m_GradeBank, GradeMsg.Of("PLAN_BANK"));
            else if (m_Tool.SkiWay)
                GradeLine(m_GradeMode, GradeMsg.Of(GradeInput.ModeKey(GradeParams.SkiWay(new GradeParams()))));
        }

        private void GradeTips()
        {
            if (m_GradeMode != null)
                return;
            m_GradeMode = GradeTip("skiTrailGradeMode", TooltipColor.Info);
            m_GradePlan = GradeTip("skiTrailGradePlan", TooltipColor.Success);
            m_GradeCheck = GradeTip("skiTrailGradeCheck", TooltipColor.Info);
            m_GradeGuard = GradeTip("skiTrailGradeGuard", TooltipColor.Error);
            m_GradeBank = GradeTip("skiTrailGradeBank", TooltipColor.Warning);
            m_GradeClimb = GradeTip("skiTrailGradeClimb", TooltipColor.Warning);
            m_GradeNotice = GradeTip("skiTrailGradeNotice", TooltipColor.Warning);
        }

        /// <summary>Trail mode: the readout's climb on foot, after the other warnings (Cat track mode has it in GradeLines).</summary>
        private void ClimbLine(TrailStrokeToolSystem.Live live)
        {
            if (m_Tool.CatTrackMode || live.Refusal != null || live.ClimbMsg.IsEmpty)
                return;
            GradeTips();
            GradeLine(m_GradeClimb, live.ClimbMsg);
        }

        /// <summary>Why the released cat track was not built, or the climb on foot of the trail just built, while the notice is fresh: with
        /// "Build on release" the stroke goes at once.</summary>
        private void DroppedTrackLine()
        {
            GradeMsg notice = m_Trails.FreshGradeNotice;
            if (notice.IsEmpty || (!m_Tool.CatTrackMode && !TrackClimbRules.IsClimb(notice)))
                return;
            GradeTips();
            GradeLine(m_GradeNotice, notice);
        }

        private void GradeLine(StringTooltip tip, GradeMsg msg)
        {
            tip.value = GradeText(msg);
            AddMouseTooltip(tip);
        }

        /// <summary>The message as a LocalizedString: the key SkiResort.CatTrack.KEY with each {ARG} in its display unit.</summary>
        internal static LocalizedString GradeText(GradeMsg msg)
        {
            int n = msg.Args == null ? 0 : msg.Args.Length;
            var args = new (string, ILocElement)[msg.Remedy == null ? n : n + 1];
            for (int i = 0; i < n; i++)
                args[i] = (msg.Args[i].Name, GradeArg(msg.Args[i].Name, msg.Args[i].Value));
            if (msg.Remedy != null)
                args[n] = ("REMEDY", LocalizedString.Id(GradeMsg.Prefix + msg.Remedy));
            return LocalizedString.Id(GradeMsg.Prefix + msg.Key, args);
        }

        /// <summary>One {ARG} in its display unit (GradeMsg.UnitOf).</summary>
        private static ILocElement GradeArg(string name, float v)
        {
            switch (GradeMsg.UnitOf(name))
            {
                case GradeArgUnit.Length: return DisplayText.Length(v);
                case GradeArgUnit.Height: return DisplayText.Height(v);
                case GradeArgUnit.Degrees: return DisplayText.SlopeDeg(v);   // degrees or percent (Options > Slope)
                case GradeArgUnit.Volume: return DisplayText.Volume(v);
                default: return new LocalizedNumber<int>((int)math.round(v), "integer");
            }
        }
    }
}
