// ErrorLatch: the one "!!!" exception line of a system per load. A system keeps one ErrorLatch field (never readonly: it is a mutable
// struct) and calls Fail in its catch; the first call of a load writes "!!! <Tag> EXCEPTION<consequence>:\n<exception>", later calls of
// the same load write nothing. The reset is free: the latch remembers the load it wrote in (SkiLog.Loads, counted at every Game or Editor
// preload), so a throw on a later load always writes its own line. tools/check-error-latch.js refuses a hand-rolled bool latch around a
// "!!!" line. The decision part is pure (tests/ResortBatch links this file).

using System;

namespace SkiResortMod.Systems
{
    internal struct ErrorLatch
    {
        private int m_Load;   // SkiLog.Loads + 1 of the load whose line this latch wrote; 0 = none yet (load 0 is the main menu at startup)

        /// <summary>True when this latch wrote its line in the current load.</summary>
        public bool Tripped => m_Load == SkiLog.Loads + 1;

        /// <summary>True (and remembered) when this latch has not written in the current load: the caller writes its own line now.</summary>
        public bool Take()
        {
            int now = SkiLog.Loads + 1;
            if (m_Load == now)
                return false;
            m_Load = now;
            return true;
        }

        /// <summary>The exception line: "!!! <paramref name="tag"/> EXCEPTION<paramref name="consequence"/>:\n<paramref name="e"/>".
        /// The consequence carries its own lead (" — x is off until the next load", ", y", " in z — w").</summary>
        public static string Line(string tag, string consequence, Exception e)
        {
            return "!!! " + tag + " EXCEPTION" + consequence + ":\n" + e;
        }

#if !NETCOREAPP
        /// <summary>Writes Line (ERROR) when this latch has not written in the current load. Returns whether it wrote.</summary>
        public bool Fail(string tag, string consequence, Exception e)
        {
            if (!Take())
                return false;
            Mod.Log.Error(Line(tag, consequence, e));
            return true;
        }
#endif
    }
}
