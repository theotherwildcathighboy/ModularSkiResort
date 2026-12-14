// EL-1..EL-6: ErrorLatch (mod/SkiResortMod/Systems/ErrorLatch.cs), the one "!!!" exception line of a system per load. Take is true once
// per load and false after; a new load (SkiLog.NewLoad) opens the latch again without any reset by the owner; latches are independent;
// Line keeps the "!!! <Tag> EXCEPTION<consequence>:\n<exception>" text the log parsers read. EL-SRC: the load count that resets every
// latch advances first in the prefab catalog's Game / Editor preload.

using System;
using System.IO;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class ErrorLatchTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            SkiLog.ResetForTests();
            try
            {
                OncePerLoad(check);
                Independent(check);
                LineText(check);
                Source(check);
            }
            finally
            {
                SkiLog.ResetForTests();
            }
        }

        private static void OncePerLoad(Func<bool, string, string, bool> check)
        {
            // load 0 = the main menu at startup: a throw there still writes (the latch's "none yet" is not load 0)
            var latch = new ErrorLatch();
            check(!latch.Tripped, "EL-1a", "a new latch is not tripped");
            bool first = latch.Take(), second = latch.Take();
            check(first && !second && latch.Tripped, "EL-1b", $"main menu: Take true once ({first}), then false ({second}), Tripped {latch.Tripped}");

            SkiLog.NewLoad();
            check(!latch.Tripped, "EL-2a", "a new load opens a latch that wrote in the last one (no reset by the owner)");
            bool l1a = latch.Take(), l1b = latch.Take(), l1c = latch.Take();
            check(l1a && !l1b && !l1c, "EL-2b", $"load 1: Take true once then false: {l1a} {l1b} {l1c}");

            SkiLog.NewLoad();
            SkiLog.NewLoad();
            check(!latch.Tripped && latch.Take() && latch.Tripped, "EL-2c", "two loads later the latch writes again and is tripped after");

            // A latch that wrote in load N and saw no throw in load N+1 is open: a system that is off while Tripped runs again
            SkiLog.NewLoad();
            check(!latch.Tripped, "EL-3", "a tripped latch is untripped at the next load without a call");
        }

        private static void Independent(Func<bool, string, string, bool> check)
        {
            SkiLog.NewLoad();
            var a = new ErrorLatch();
            var b = new ErrorLatch();
            bool ta = a.Take();
            check(ta && !b.Tripped && b.Take() && !a.Take(), "EL-4", "two latches of one load are independent");
        }

        private static void LineText(Func<bool, string, string, bool> check)
        {
            Exception e;
            try
            {
                throw new InvalidOperationException("boom");
            }
            catch (InvalidOperationException ex)
            {
                e = ex;
            }
            string line = ErrorLatch.Line("SkiMergeSystem", " - merge billing disabled until the next game load. Please report this stack", e);
            string want = $"!!! SkiMergeSystem EXCEPTION - merge billing disabled until the next game load. Please report this stack:\n{e}";
            check(line == want, "EL-5a", "Line is the interpolated text the systems wrote before: " + line.Split('\n')[0]);
            check(line.StartsWith("!!! SkiMergeSystem EXCEPTION", StringComparison.Ordinal) && line.Contains("InvalidOperationException: boom") &&
                  line.Contains(" at ResortBatch.ErrorLatchTests"), "EL-5b", "the line carries the !!! head, the exception and its stack");
            check(ErrorLatch.Line("X", "", e).StartsWith("!!! X EXCEPTION:\n", StringComparison.Ordinal), "EL-5c", "an empty consequence: \"!!! X EXCEPTION:\"");
        }

        private static void Source(Func<bool, string, string, bool> check)
        {
            const string path = "mod/SkiResortMod/Systems/SkiPrefabCatalogSystem.cs";
            if (!File.Exists(path))
            {
                check(false, "EL-SRC", path + " not found (run from the repo root)");
                return;
            }
            string src = File.ReadAllText(path);
            int pre = src.IndexOf("protected override void OnGamePreload(", StringComparison.Ordinal);
            int mode = pre < 0 ? -1 : src.IndexOf("mode != GameMode.Editor)", pre, StringComparison.Ordinal);
            int next = mode < 0 ? -1 : src.IndexOf(';', src.IndexOf("return", mode, StringComparison.Ordinal));
            int load = mode < 0 ? -1 : src.IndexOf("SkiLog.NewLoad();", mode, StringComparison.Ordinal);
            int firstWrite = next < 0 ? -1 : src.IndexOf(" = ", next, StringComparison.Ordinal);
            check(pre > 0 && mode > 0 && load > 0 && (firstWrite < 0 || load < firstWrite), "EL-SRC",
                  "SkiPrefabCatalogSystem.OnGamePreload counts the load (SkiLog.NewLoad) right after the Game / Editor check, before any " +
                  "other bookkeeping that could throw");
        }
    }
}
