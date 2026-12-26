// A lift the player drew, built in one act by the lift build queue: base, top, line, all or nothing. The lift tool checked the whole lift
// before it asks (LiftLineToolSystem.Act.cs), so a refusal here is rare: the ground moved, the city's money went, the player closed a tool.
// Then the act takes back what it placed, with the whole price (LiftActUndoSystem), and the lift tool opens the plan again with the reason.
// The steps are the queue's own (ResortLiftBuildSystem.Queue.cs). One difference: no waiting line, any line that is not built ends the act.
// Engine notes: EngineNotes/StationPlaceToolSystem.md (Build queue, one act)

using Game.Common;
using Game.UI.Localization;
using Unity.Entities;
using LiftAct = SkiResortMod.Systems.LiftLineToolSystem.LiftAct;
using ScriptOutcome = SkiResortMod.Systems.LiftLineToolSystem.ScriptOutcome;
using ScriptTicket = SkiResortMod.Systems.LiftLineToolSystem.ScriptTicket;

namespace SkiResortMod.Systems
{
    public sealed partial class ResortLiftBuildSystem
    {
        /// <summary>The player's own lift: the lift tool shows its result, no row does.</summary>
        private sealed class HandCaller : ILiftCaller
        {
            public readonly LiftAct Act;
            public HandCaller(LiftAct act) => Act = act;
            public bool Live => true;
            public void Stations(Entity baseStation, Entity topStation) { }
            public void State(SheetLiftState state, string reasonKey) { }
            public void OverLimit(ScriptTicket t) { }
        }

        /// <summary>Why an act ends without its lift, kept until its stations are gone.</summary>
        private sealed class ActFailure
        {
            public string Key;
            public LocalizedString? Notice;
            /// <summary>The player closed the tool himself: he gets his money, not the tool again.</summary>
            public bool ByPlayer;
        }

        private LiftAct m_NextAct;
#if SKI_DEV
        /// <summary>The dev trigger "failact": the next act ends at its line, once.</summary>
        internal bool FailNextLine;
#endif
        private LiftActUndoSystem m_Undo;

        /// <summary>The type of the lift the player's act is building, null without one.</summary>
        internal LiftTypeDef ActType => m_NextAct?.Order.Type ?? (m_Job?.Act != null ? m_Job.Order.Type : null);

        /// <summary>Takes a lift from the lift tool. The first step runs in the next tick. False while a lift is in flight.</summary>
        internal bool BuildAct(LiftAct act)
        {
            if (!IsArmed || QueueBusy || m_Running)
                return false;
            m_NextAct = act;
            return true;
        }

        private void BeginAct()
        {
            LiftAct act = m_NextAct;
            m_NextAct = null;
            LiftAct.End b = act.Base, t = act.Top;
            if ((b.Station != Entity.Null && Alive(b.Station) == Entity.Null) || (t.Station != Entity.Null && Alive(t.Station) == Entity.Null))
            {
                Refuse(act.Order, new HandCaller(act), "GONE", "a station of the line is gone");
                return;
            }
            BeginJob(act.Order, new HandCaller(act), 0u, b.Station, t.Station);
        }

        /// <summary>The act's line stands or the act has failed (StepLine's outcomes).</summary>
        private void StepActLine(LiftJob job, ScriptTicket t)
        {
#if SKI_DEV
            if (FailNextLine)
            {
                FailNextLine = false;
                FailAct(job, new ActFailure { Key = "LINE[TEST]" }, "asked for by the dev trigger");
                return;
            }
#endif
            if (t.Outcome == ScriptOutcome.Pending)
            {
                if (!t.Picked && m_Frame - job.StepFrame > LinePickMaxFrames)
                    FailAct(job, new ActFailure { Key = "LINE[OPEN]" }, "the lift tool did not open");
                return;
            }
            if (t.Outcome == ScriptOutcome.Built)
            {
                EndJob(job, SheetLiftState.Built, null, $"BUILT in one act — {t.LengthM:F0} m, {t.Towers} tower(s){OverLimitText(t)}");
                return;
            }
            bool closed = t.Outcome == ScriptOutcome.Abandoned;
            FailAct(job, new ActFailure { Key = "LINE[" + t.Outcome.ToString().ToUpperInvariant() + "]", Notice = closed ? null : m_LiftTool.Notice, ByPlayer = closed },
                    t.Reason);
        }

        /// <summary>All or nothing: the line leaves the lift tool, then the stations this act placed go, never one that stood before.</summary>
        private void FailAct(LiftJob job, ActFailure failure, string why)
        {
            m_LiftTool.DropAct(job.Ticket);
            LiftActRules.Leftovers(true, false, !job.BaseHad && Alive(job.Base) != Entity.Null, !job.TopHad && Alive(job.Top) != Entity.Null,
                                   out bool removeBase, out bool removeTop);
            if (removeBase)
                m_Undo.Take(job.Base, PaidOf(job.BaseSerial));
            if (removeTop)
                m_Undo.Take(job.Top, PaidOf(job.TopSerial));
            Mod.Log.Warn($"ResortLifts [act]: {job.Name} NOT BUILT ({failure.Key}) — {why}; taken back: " +
                         $"{(removeBase ? "base " + SkiLog.Ent(job.Base) : "no base")}, {(removeTop ? "top " + SkiLog.Ent(job.Top) : "no top")}");
            job.Failure = failure;
            job.Step = JobStep.Undoing;
            job.StepFrame = m_Frame;
            // The ground comes back a few frames after the stations: the plan must not stand on their pads.
            job.NextSample = m_Frame + (removeBase || removeTop ? SettleMinFrames : 1);
        }

        private void StepUndoing(LiftJob job)
        {
            if (m_Frame < job.NextSample)
                return;
            LiftAct act = job.Act;
            ActFailure f = job.Failure;
            EndJob(job, SheetLiftState.Refused, f.Key, "the city has its money back" + (f.ByPlayer ? "; the player closed the tool" : string.Empty));
            if (!f.ByPlayer)
                m_LiftTool.ActFailed(act, f.Key, f.Notice);
        }

        private long PaidOf(int serial) => serial != 0 && m_Placer.TryGetOutcome(serial, out StationPlaceToolSystem.PlaceOutcome o) && o != null ? o.Paid : 0L;
    }
}
