// A lift the player drew, built in one act by the lift build queue: base, top, line, all or nothing. The lift tool checked the whole lift
// before it asks (LiftLineToolSystem.Act.cs), so a refusal here is rare: the ground moved, the city's money went, the player closed a tool.
// Then the act takes back what it placed, with the whole price (LiftActUndoSystem), and the lift tool opens the plan again with the reason.
// The steps are the queue's own (ResortLiftBuildSystem.Queue.cs). One difference: no waiting line, any line that is not built ends the act.
// Engine notes: EngineNotes/StationPlaceToolSystem.md (Build queue, one act)

using System;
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

        private bool ActRuns => m_NextAct != null || m_Job?.Act != null;
        private const string ActBusy = "refused: a lift the player drew is being built";

        private bool ActRefuses(string why)
        {
            if (ActRuns)
                Mod.Log.Warn($"ResortLifts [queue]: build REFUSED ({why}) — a lift the player drew is being built");
            return ActRuns;
        }

        private bool MayTake(ActTake step)
        {
            var tools = World.GetExistingSystemManaged<Game.Tools.ToolSystem>();
            Game.Tools.ToolBaseSystem t = tools?.activeTool;
            ActTool inHand = t == null || t == World.GetExistingSystemManaged<Game.Tools.DefaultToolSystem>() ? ActTool.Free
                : t == m_Placer ? ActTool.Placer : t == m_LiftTool ? ActTool.LiftTool : ActTool.Other;
            return LiftActRules.MayTake(step, inHand);
        }

        /// <summary>The plan of a failed act opens again, unless the player has another tool now.</summary>
        private void TellPlayer(LiftAct act, ActFailure f)
        {
            if (f.ByPlayer || !MayTake(ActTake.Reopen))
                m_LiftTool.ActLeft(f.ByPlayer);
            else
                m_LiftTool.ActFailed(act, f.Key, f.Notice);
        }

        /// <summary>The build system stops on an error. The act must not stay half built: LiftActUndoSystem gets its stations.</summary>
        private void AbortAct(Exception cause, string where)
        {
            LiftJob job = m_Job;
            bool act = job?.Act != null || m_NextAct != null;
            m_NextAct = null;
            if (!act)
                return;
            m_Job = null;
            try
            {
                if (job != null)
                {
                    bool built = job.Ticket != null && (job.Ticket.Outcome == ScriptOutcome.Built || m_LiftTool.LineApplied(job.Ticket));
                    AbortStation(job.BaseHad, built, job.Step == JobStep.Undoing, job.Base, job.BaseSerial);
                    AbortStation(job.TopHad, built, job.Step == JobStep.Undoing, job.Top, job.TopSerial);
                    if (!built)
                        m_LiftTool.DropAct(job.Ticket);
                }
                m_LiftTool.ActLeft(false);
                Mod.Log.Warn($"ResortLifts [act]: ended by an error in {where} ({cause.GetType().Name}); its new stations go back");
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, "!!! ResortLifts [act]: the end of a lift act failed — a station can stay");
            }
        }

        private void AbortStation(bool stoodBefore, bool built, bool taken, Entity station, int serial)
        {
            Entity stands = Alive(station) != Entity.Null ? station
                : serial != 0 && m_Placer.TryGetOutcome(serial, out StationPlaceToolSystem.PlaceOutcome o) && o != null ? Alive(o.Placed) : Entity.Null;
            switch (LiftActRules.AfterError(stoodBefore, built, taken, stands != Entity.Null, serial != 0))
            {
                case ActStation.Take:
                    m_Undo.Take(stands, PaidOf(serial));
                    return;
                case ActStation.TakeWhenPlaced:
                    m_Undo.TakeWhenPlaced(serial);
                    return;
            }
        }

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
            if (!MayTake(ActTake.FirstStation))
            {
                Refuse(act.Order, new HandCaller(act), "STOPPED", "the player took another tool");
                return;
            }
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
            TellPlayer(act, f);
        }

        private long PaidOf(int serial) => serial != 0 && m_Placer.TryGetOutcome(serial, out StationPlaceToolSystem.PlaceOutcome o) && o != null ? o.Paid : 0L;
    }
}
