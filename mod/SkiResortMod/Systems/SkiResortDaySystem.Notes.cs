// SkiResortDaySystem.Notes (T349, TEST-SLOT-2-REPORT FAIL 4): no log line is written inside a hook.
// Cause (proven from the slot's own numbers): the slowest hook was the one that wrote a log line. Each load's "Day [ledger] first ..."
// lines (first skier / boarding / run done / lessons / level up) were written inside the hook's timer, and every later call of the same
// hook is cheap. Session 2, load at 22:58: 30 calls, 1.61 ms in all, max 0.532 ms, 3 first lines in hooks (3 x 0.53 = 1.59 ms: the other
// 27 calls ~0.001 ms each). Load at 23:20: 329 calls, 3.20 ms, max 0.537 ms, 5 first lines (2.7 ms; the other 324 calls ~0.002 ms each);
// by 23:33, 963 calls, 4.72 ms, the max unchanged. The max came back on every load of the same process, so it is no first-use compile.
// The same holds for a LocalUp event raised from a hook: its chirp offer writes a "Chirp [offer]" line, and for a day roll seen first by a
// hook: LogDayEnd writes one line per area plus the Day [cost] line.
// Fix: a hook only records the facts (fields, no string, no allocation). The pass (every 512 frames) writes the lines and makes the chirp
// offers, in the same words. A roll seen by a hook copies each area's day into a note kept per area (made in the pass), then rolls; the
// pass writes the notes. Only the log time and the chirp offer frame move (at most one pass later).
// The Day [cost] line names the slowest hook (the next slot's check: max under 0.05 ms).

using System;
using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortDaySystem
    {
        /// <summary>A "Day [ledger] first ..." line's facts, written by the next pass.</summary>
        private struct FirstNote
        {
            public bool Pending;
            public Entity Sign, A;
            public int I, J;
            public float F;
            public bool X, Y, Z;
        }

        /// <summary>One area's ended day for the "day ended" line (filled at the roll, written by the pass).</summary>
        private sealed class DayEndNote
        {
            public Entity Sign;
            public bool SinceLoad, Capped;
            public int Skiers, Boarders, Residents, Tourists, Rides, Lessons, LevelsGained, Lunches, BusiestRides, Groomed, Groomable, NewSnowCm, Events;
            public readonly int[] Levels = new int[SkiResortDayRules.LevelCount];
            public readonly int[] NoLevel = new int[SkiResortDayRules.LevelCount];
            public double VerticalM;
            public long Busiest, WaitLift;
            public uint WaitFrames;

            public void Fill(Entity sign, SkiDayArea a)
            {
                Sign = sign;
                SinceLoad = a.SinceLoad;
                Capped = a.Capped;
                Skiers = a.Skiers;
                Array.Copy(a.Levels, Levels, Levels.Length);
                Array.Copy(a.NoLevel, NoLevel, NoLevel.Length);
                Boarders = a.Boarders;
                Residents = a.Residents;
                Tourists = a.Tourists;
                Rides = a.Rides;
                VerticalM = a.VerticalM;
                Lessons = a.Lessons;
                LevelsGained = a.LevelsGained;
                Lunches = a.Lunches;
                a.Busiest(out Busiest, out BusiestRides);
                a.LongestWait(out WaitLift, out WaitFrames, out _);
                Groomed = a.Groomed;
                Groomable = a.Groomable;
                NewSnowCm = a.NewSnowCm;
                Events = a.Events.Count + a.MoreEvents;
            }
        }

        private FirstNote m_NoteSkier, m_NoteRide, m_NoteRun, m_NoteLesson, m_NoteLevelUp, m_NoteEvent;
        private bool m_InHook;
        // the roll's notes: one per area (grown in the pass, RefreshMap), the count filled, the roll kind and the cost snapshot
        private readonly List<DayEndNote> m_EndNotes = new List<DayEndNote>(8);
        private int m_EndCount;
        private bool m_EndPending;
        private SkiDayRoll m_EndRoll;
        private double m_EndP99, m_EndMax, m_EndHookMs, m_EndHookMaxMs;
        private long m_EndHookCalls, m_EndUnmapped, m_EndLevelUpsUnplaced;
        private int m_EndPasses;
        private string m_EndHookMaxWhere;
        private readonly double[] m_PassSort = new double[CostRing];
        // a hook's events: the chirp offers and the "first event" line wait for the pass
        private readonly List<(Entity Sign, SkiDayEventKind Kind, long Subject, int Count, long Slide, int Flag)> m_HookEvents =
            new List<(Entity, SkiDayEventKind, long, int, long, int)>(8);
        private string m_HookMaxWhere = "none";

        private void ResetNotes()
        {
            m_NoteSkier = m_NoteRide = m_NoteRun = m_NoteLesson = m_NoteLevelUp = m_NoteEvent = default;
            m_InHook = false;
            m_EndCount = 0;
            m_EndPending = false;
            m_HookEvents.Clear();
            m_HookMaxWhere = "none";
        }

        /// <summary>The pass (RefreshMap): one note per area, so a roll in a hook allocates nothing.</summary>
        private void GrowEndNotes()
        {
            while (m_EndNotes.Count < m_Signs.Count)
                m_EndNotes.Add(new DayEndNote());
        }

        /// <summary>The ended day of every area and the cost numbers, copied before the roll clears them (hook or pass).</summary>
        private void CaptureDayEnd(SkiDayRoll roll)
        {
            m_EndCount = 0;
            foreach (Entity sign in m_Signs)
            {
                if (!m_Areas.TryGetValue(sign, out SkiDayArea a))
                    continue;
                if (m_EndCount == m_EndNotes.Count)
                    break;   // an area the pass has not seen yet (no note): its line is skipped, the roll is not
                m_EndNotes[m_EndCount++].Fill(sign, a);
            }
            PassPercentiles(out m_EndP99, out m_EndMax);
            m_EndPasses = Math.Min(m_PassCount, CostRing);
            m_EndHookCalls = m_HookCalls;
            m_EndHookMs = m_HookMs;
            m_EndHookMaxMs = m_HookMaxMs;
            m_EndHookMaxWhere = m_HookMaxWhere;
            m_EndUnmapped = m_Unmapped;
            m_EndLevelUpsUnplaced = m_LevelUpsUnplaced;
            m_EndRoll = roll;
            m_EndPending = true;
        }

        /// <summary>The pass: the deferred lines and chirp offers, in the words the hooks used to write.</summary>
        private void FlushNotes()
        {
            if (m_EndPending)
            {
                m_EndPending = false;
                WriteDayEnd();
            }
            if (m_NoteSkier.Pending)
            {
                FirstNote n = m_NoteSkier;
                m_NoteSkier.Pending = false;
                Mod.Log.Info($"Day [ledger] first skier: ski area {SkiLog.Ent(n.Sign)}, level {n.I}{(n.X ? ", snowboard" : "")}, " +
                             $"{(n.Y ? "tourist" : "resident")}, {(n.Z ? "a trail at its level" : "no trail at its level")} from top {SkiLog.Ent(n.A)}");
            }
            if (m_NoteRun.Pending)
            {
                FirstNote n = m_NoteRun;
                m_NoteRun.Pending = false;
                Mod.Log.Info(FormattableString.Invariant($"Day [ledger] first run done: ski area {SkiLog.Ent(n.Sign)}, run {SkiLog.Ent(n.A)}, drop {n.F:F0} m"));
            }
            if (m_NoteRide.Pending)
            {
                FirstNote n = m_NoteRide;
                m_NoteRide.Pending = false;
                Mod.Log.Info(FormattableString.Invariant($"Day [ledger] first boarding: ski area {SkiLog.Ent(n.Sign)}, lift {SkiLog.Ent(n.A)}, {n.I} rider(s), longest wait {SkiResortDayRules.WaitSeconds((uint)n.J):F0} s at 1x"));
            }
            if (m_NoteLesson.Pending)
            {
                FirstNote n = m_NoteLesson;
                m_NoteLesson.Pending = false;
                Mod.Log.Info($"Day [ledger] first lessons: ski area {SkiLog.Ent(n.Sign)}, {n.I} lesson(s)");
            }
            if (m_NoteLevelUp.Pending)
            {
                FirstNote n = m_NoteLevelUp;
                m_NoteLevelUp.Pending = false;
                Mod.Log.Info($"Day [ledger] first level up: ski area {SkiLog.Ent(n.Sign)}, resident {SkiLog.Ent(n.A)} level {n.I} -> {n.J}{(n.X ? " (grew up here)" : "")}");
            }
            for (int i = 0; i < m_HookEvents.Count; i++)
                OfferChirp(m_HookEvents[i].Sign, m_HookEvents[i].Kind, m_HookEvents[i].Subject, m_HookEvents[i].Count, m_HookEvents[i].Slide,
                           m_HookEvents[i].Flag);
            m_HookEvents.Clear();
            WriteFirstEvent();
        }

        private void WriteFirstEvent()
        {
            if (!m_NoteEvent.Pending)
                return;
            FirstNote n = m_NoteEvent;
            m_NoteEvent.Pending = false;
            Mod.Log.Info($"Day [ledger] first event: ski area {SkiLog.Ent(n.Sign)}, {(SkiDayEventKind)n.J} at {n.I / 60:D2}:{n.I % 60:D2}, subject {SkiLog.Ent(n.A)}");
        }

        /// <summary>One line per area with the day that ended, and the Day [cost] line (from the notes).</summary>
        private void WriteDayEnd()
        {
            for (int i = 0; i < m_EndCount; i++)
            {
                DayEndNote a = m_EndNotes[i];
                Mod.Log.Info(FormattableString.Invariant(
                    $"Day [ledger] day ended{(m_EndRoll == SkiDayRoll.Jump ? " (the clock jumped: yesterday unknown)" : "")}: ski area {SkiLog.Ent(a.Sign)}{(a.SinceLoad ? " (since the load)" : "")}: ") +
                    FormattableString.Invariant($"skiers {a.Skiers}{(a.Capped ? "+ (capped)" : "")} (levels {a.Levels[0]}/{a.Levels[1]}/{a.Levels[2]}/{a.Levels[3]}, no trail at their level {a.NoLevel[0]}/{a.NoLevel[1]}/{a.NoLevel[2]}/{a.NoLevel[3]}, ") +
                    FormattableString.Invariant($"boarders {a.Boarders}, residents {a.Residents}, tourists {a.Tourists}), rides {a.Rides}, vertical {a.VerticalM:F0} m, lessons {a.Lessons}, ") +
                    FormattableString.Invariant($"levels gained {a.LevelsGained}, lunches {a.Lunches}, busiest {SkiLog.Ent(EntityOf(a.Busiest))} ({a.BusiestRides}), longest wait {SkiResortDayRules.WaitSeconds(a.WaitFrames):F0} s at {SkiLog.Ent(EntityOf(a.WaitLift))}, ") +
                    FormattableString.Invariant($"groomed {a.Groomed} of {a.Groomable}, new snow {a.NewSnowCm} cm, events {a.Events}"));
            }
            Mod.Log.Info(FormattableString.Invariant(
                $"Day [cost] pass max {m_EndMax:F3} ms, p99 {m_EndP99:F3} ms over {m_EndPasses} passes (every 512 frames); hooks {m_EndHookCalls} calls, ") +
                FormattableString.Invariant($"{m_EndHookMs:F2} ms in all, max {m_EndHookMaxMs:F3} ms in {m_EndHookMaxWhere} (since the load); unmapped {m_EndUnmapped}, level-ups unplaced {m_EndLevelUpsUnplaced}"));
        }
    }
}
