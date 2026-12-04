// Orphan rule of the glade cleanup (SkiGladeCompose.IsOrphanRun, used by SkiGladeCleanupSystem.IsOrphan). 1.0.6 downgrade insurance
// (T1 LQ4): a 1.1 trail is a run with SkiRunBinding and no Area; its member trees must keep their tag in 1.0.6.

using SkiResortMod.Systems;

namespace GladeBatch
{
    internal static partial class Program
    {
        private static void OrphanRuleTests()
        {
            // isNull, exists, hasArea, hasRunBinding -> orphan
            var cases = new (string name, bool isNull, bool exists, bool area, bool binding, bool orphan)[]
            {
                ("null run", true, false, false, false, true),
                ("run gone", false, false, false, false, true),
                ("area run (1.0.x run)", false, true, true, true, false),
                ("area without binding", false, true, true, false, false),
                ("1.1 trail: binding, no area", false, true, false, true, false),
                ("neither area nor binding", false, true, false, false, true),
            };
            foreach (var c in cases)
            {
                s_Checks++;
                bool got = SkiGladeCompose.IsOrphanRun(c.isNull, c.exists, c.area, c.binding);
                if (got != c.orphan)
                    Fail("orphan." + c.name, $"IsOrphanRun = {got}, expected {c.orphan}");
            }
        }
    }
}
