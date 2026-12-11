// Wall-clock folding for flood-prone log lines: at most one line per WindowS of wall clock, and the first event of a burst is never
// delayed. Pure (no Unity or Entities types). The caller passes UnityEngine.Time.realtimeSinceStartup.
//   * Offer(event): the verdict is Plain (the caller writes its usual line) when nothing is folded and no line was written for
//     WindowS or the caller forces it. Otherwise the event is folded (count, min / max / sum / last of up to Slots numbers, its text)
//     until the window passes. Then the verdict is Summary: the caller writes one line and calls Wrote.
//   * TrailingDue: callers ask on every pass that offered nothing, so a burst's end is written within WindowS. A paused sim holds
//     the fold until the next pass. Callers also flush in OnGamePreload and OnDestroy (quit to desktop raises no onGamePreload:
//     the world's OnDestroy runs while the logger is alive, GameManager.cs:792-793 vs LogManager.ReleaseResources :805; 1.6.2 :802-815).
// FoldedLog (below, not pure) writes one stream through a window: Offer, Tick (a due summary), Flush (OnGamePreload, OnDestroy), Reset.
// A summary names the count and the totals, or for a state stream the last state.

using System;
using System.Globalization;

namespace SkiResortMod.Systems
{
    internal sealed class LogWindow
    {
        internal enum Verdict : byte
        {
            /// <summary>Folded; write nothing now.</summary>
            Fold,
            /// <summary>Write the plain line now (first event after a quiet window, or forced).</summary>
            Plain,
            /// <summary>Write one summary line now (Count, the slots, LastText), then call Wrote.</summary>
            Summary,
        }

        /// <summary>Numbers tracked per folded event (min / max / sum / last each).</summary>
        public const int Slots = 3;

        public readonly float WindowS;

        private float m_LastLineAt = float.NegativeInfinity;
        private float m_FirstFoldAt;
        private int m_Count;
        private string m_LastText;
        private readonly double[] m_Min = new double[Slots];
        private readonly double[] m_Max = new double[Slots];
        private readonly double[] m_Sum = new double[Slots];
        private readonly double[] m_Last = new double[Slots];

        public LogWindow(float windowS)
        {
            WindowS = windowS;
        }

        /// <summary>Events folded since the last written line (0 = nothing waiting).</summary>
        public int Count => m_Count;

        /// <summary>The full text of the last folded event (null when nothing is folded).</summary>
        public string LastText => m_LastText;

        public double Min(int slot) => m_Min[slot];
        public double Max(int slot) => m_Max[slot];
        public double Sum(int slot) => m_Sum[slot];
        public double Last(int slot) => m_Last[slot];

        /// <summary>Seconds from the first folded event to <paramref name="now"/> (0 when nothing is folded).</summary>
        public float SpanS(float now)
        {
            return m_Count > 0 ? Math.Max(0f, now - m_FirstFoldAt) : 0f;
        }

        /// <summary>"a" when min = max, else "a-b", in <paramref name="format"/> (invariant culture).</summary>
        public string Range(int slot, string format)
        {
            string lo = m_Min[slot].ToString(format, CultureInfo.InvariantCulture);
            string hi = m_Max[slot].ToString(format, CultureInfo.InvariantCulture);
            return lo == hi ? lo : lo + "-" + hi;
        }

        /// <summary>Forget everything (a new load): the next event is written plain.</summary>
        public void Reset()
        {
            m_LastLineAt = float.NegativeInfinity;
            m_Count = 0;
            m_LastText = null;
        }

        /// <summary>One would-log event. <paramref name="text"/> is the event's full line body, kept only when the event is folded.</summary>
        public Verdict Offer(float now, bool force, string text, double v0 = 0.0, double v1 = 0.0, double v2 = 0.0)
        {
            bool windowPassed = !(now - m_LastLineAt < WindowS);
            if (m_Count == 0 && (force || windowPassed))
            {
                m_LastLineAt = now;
                return Verdict.Plain;
            }
            Fold(0, v0);
            Fold(1, v1);
            Fold(2, v2);
            if (m_Count == 0)
                m_FirstFoldAt = now;
            m_Count++;
            m_LastText = text;
            return force || windowPassed ? Verdict.Summary : Verdict.Fold;
        }

        /// <summary>True when no plain or summary line was written for <paramref name="seconds"/> of wall clock (always true before the
        /// first line).</summary>
        public bool QuietFor(float now, float seconds)
        {
            return !(now - m_LastLineAt < seconds);
        }

        /// <summary>True when folded events wait and the window since the last line has passed: write one summary line, then call Wrote.</summary>
        public bool TrailingDue(float now)
        {
            return m_Count > 0 && !(now - m_LastLineAt < WindowS);
        }

        /// <summary>A plain or summary line was written at <paramref name="now"/>: clears the fold and restarts the window.</summary>
        public void Wrote(float now)
        {
            m_LastLineAt = now;
            m_Count = 0;
            m_LastText = null;
        }

        private void Fold(int slot, double v)
        {
            if (m_Count == 0)
            {
                m_Min[slot] = v;
                m_Max[slot] = v;
                m_Sum[slot] = v;
            }
            else
            {
                if (v < m_Min[slot])
                    m_Min[slot] = v;
                if (v > m_Max[slot])
                    m_Max[slot] = v;
                m_Sum[slot] += v;
            }
            m_Last[slot] = v;
        }
    }

    /// <summary>One folded log stream: a LogWindow plus its writer. Main thread (Mod.Log, UnityEngine.Time).</summary>
    internal sealed class FoldedLog
    {
        public readonly LogWindow Window;
        private readonly string m_Prefix;
        private readonly string m_What;
        private readonly Func<LogWindow, string> m_Totals;

        /// <param name="prefix">The line's start with its trailing space ("Tickets [gate] "): a plain line is prefix + body, a summary
        /// starts with the prefix without its trailing ": ".</param>
        /// <param name="what">What a summary counts ("gate change(s)").</param>
        /// <param name="totals">The summary's totals from the window's slots. Null for a state stream: the summary names the last state.</param>
        public FoldedLog(string prefix, string what, float windowS, Func<LogWindow, string> totals = null)
        {
            Window = new LogWindow(windowS);
            m_Prefix = prefix;
            m_What = what;
            m_Totals = totals;
        }

        /// <summary>Events folded since the last line.</summary>
        public int Count => Window.Count;

        /// <summary>One event: the plain line now, nothing (folded), or the summary once the window passed.</summary>
        public LogWindow.Verdict Offer(string body, bool force = false, double v0 = 0.0, double v1 = 0.0, double v2 = 0.0, bool warn = false)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            LogWindow.Verdict verdict = Window.Offer(now, force, body, v0, v1, v2);
            if (verdict == LogWindow.Verdict.Plain)
            {
                if (warn)
                    Mod.Log.Warn(m_Prefix + body);
                else
                    Mod.Log.Info(m_Prefix + body);
            }
            else if (verdict == LogWindow.Verdict.Summary)
            {
                WriteSummary(now);
            }
            return verdict;
        }

        /// <summary>The summary of a burst whose window has passed (call it on every pass).</summary>
        public void Tick()
        {
            if (Window.Count == 0)
                return;   // per frame: one int compare while nothing is folded
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (Window.TrailingDue(now))
                WriteSummary(now);
        }

        /// <summary>The summary of anything folded, now (OnGamePreload, OnDestroy).</summary>
        public void Flush()
        {
            if (Window.Count > 0)
                WriteSummary(UnityEngine.Time.realtimeSinceStartup);
        }

        /// <summary>A new load: the next event is written plain.</summary>
        public void Reset()
        {
            Window.Reset();
        }

        public static void TickAll(FoldedLog[] logs)
        {
            for (int i = 0; logs != null && i < logs.Length; i++)
                logs[i].Tick();
        }

        public static void FlushAll(FoldedLog[] logs)
        {
            for (int i = 0; logs != null && i < logs.Length; i++)
                logs[i].Flush();
        }

        public static void ResetAll(FoldedLog[] logs)
        {
            for (int i = 0; logs != null && i < logs.Length; i++)
                logs[i].Reset();
        }

        private void WriteSummary(float now)
        {
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture, "{0} {1} more {2} in {3:F0} s, folded", m_Prefix.TrimEnd(' ', ':'), Window.Count, m_What,
                                       Window.SpanS(now)) +
                         (m_Totals != null ? ": " + m_Totals(Window) : " — last: " + Window.LastText));
            Window.Wrote(now);
        }
    }
}
