// LW-1..LW-3 (r12, test slot 6 finding 2): the lunch warm-up (mod/SkiResortMod/Systems/SkiRiderSystem.LunchWarm.cs) names its roots by
// method name, because SkiRiderSystem needs the game and cannot load here. So this test reads the source text: every member declared in
// SkiRiderSystem.Lunch.cs must be in LunchWarmMethods (warmed) or LunchWarmSkip (cold on purpose), and no listed name may be stale.
// A new lunch method that is in neither list would pay its first-use compile on a game frame (slot 6: 4.01 ms and 4.31 ms passes).
// LW-4 (r12/lunch2, test slot 7): BoardFrom holds a ready taker for its lunch ask (HoldForLunchAsk) before it boards a line rider.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ResortBatch
{
    public static class LunchWarmListTests
    {
        private const string LunchFile = "mod/SkiResortMod/Systems/SkiRiderSystem.Lunch.cs";
        private const string WarmFile = "mod/SkiResortMod/Systems/SkiRiderSystem.LunchWarm.cs";
        private const string RiderFile = "mod/SkiResortMod/Systems/SkiRiderSystem.cs";

        /// <summary>The lunch path itself: these must be warmed, never skipped.</summary>
        private static readonly string[] HotPath =
        {
            "LunchPass", "LunchPassCore", "EndLunchSafe", "EndLunch", "LunchHome", "LunchToLine", "TryLunch", "TryLunchCore", "SeatLunch",
            "AdoptLunch", "LunchHostCheck", "LunchHostCheckCore", "LunchFail", "ReleaseLunchRider", "NoteEndCost",
            "LunchAskOpen", "HoldForLunchAsk",   // r12/lunch2: the board pass calls them every 8 render frames in 11:15-13:45
        };

        public static void Run(Func<bool, string, string, bool> check)
        {
            if (!check(File.Exists(LunchFile) && File.Exists(WarmFile) && File.Exists(RiderFile), "LW-1",
                       "the lunch sources are found from " + Directory.GetCurrentDirectory()))
                return;
            HashSet<string> declared = Declared(File.ReadAllText(LunchFile));
            string warm = File.ReadAllText(WarmFile);
            HashSet<string> methods = Listed(warm, "LunchWarmMethods");
            HashSet<string> skip = Listed(warm, "LunchWarmSkip");

            check(declared.Count > 40, "LW-1", $"the declaration scan finds the lunch members ({declared.Count})");
            check(methods.Count > 30 && skip.Count > 3, "LW-1", $"both lists are read ({methods.Count} warmed, {skip.Count} skipped)");
            var missing = declared.Where(n => !methods.Contains(n) && !skip.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            check(missing.Count == 0, "LW-1", "every lunch member is warmed or skipped on purpose; missing: " + string.Join(", ", missing));
            var stale = methods.Concat(skip).Where(n => !declared.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            check(stale.Count == 0, "LW-1", "no listed name is stale: " + string.Join(", ", stale));
            var both = methods.Intersect(skip).ToList();
            check(both.Count == 0, "LW-1", "no name is in both lists: " + string.Join(", ", both));

            var cold = HotPath.Where(n => !methods.Contains(n)).ToList();
            check(cold.Count == 0, "LW-2", "the lunch pass, the ends, the decision and the host check are warmed; cold: " + string.Join(", ", cold));

            string rider = File.ReadAllText(RiderFile);
            check(Regex.IsMatch(rider, @"mode\s*==\s*GameMode\.Game\)\s*\{?\s*StartLunchWarm\(\)"), "LW-3",
                  "OnGamePreload starts the lunch warm-up in Game mode only");
            string lunch = File.ReadAllText(LunchFile);
            check(lunch.Contains("NoteLunchWarmAtFirstPass();"), "LW-3", "the lunch pass notes whether the warm-up was ready");
            check(rider.Contains("FlushLunchLines();"), "LW-3", "the lunch log lines are written after the frame's timer");
            // r12/lunch2 (test slot 7): the board pass holds a ready taker until the line pass asked its lunch decision
            check(rider.Contains("if (lunchAsk && HoldForLunchAsk(r, lunchDay, lunchMinute, now))") &&
                  rider.Contains("bool lunchAsk = dayOpen && LunchAskOpen(out lunchDay, out lunchMinute);"), "LW-4",
                  "BoardFrom asks HoldForLunchAsk before it boards a line rider (a base arrival is a lunch decision point)");
        }

        /// <summary>Members declared at class level (8 spaces) with an access modifier: methods by name, expression properties as get_Name.</summary>
        private static HashSet<string> Declared(string text)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var rx = new Regex(@"^        (?:private|internal|public|protected)\b[^=;(\r\n]*?\b([A-Za-z_][A-Za-z0-9_]*)\s*(\(|=>|\{)", RegexOptions.Multiline);
            foreach (Match m in rx.Matches(text))
            {
                string line = m.Value;
                if (Regex.IsMatch(line, @"\b(class|struct|enum|delegate)\b"))
                    continue;
                string name = m.Groups[1].Value;
                names.Add(m.Groups[2].Value == "(" ? name : "get_" + name);
            }
            return names;
        }

        /// <summary>The quoted names of one string[] initializer in the warm file.</summary>
        private static HashSet<string> Listed(string text, string field)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            Match block = Regex.Match(text, field + @"\s*=\s*\{(.*?)\};", RegexOptions.Singleline);
            if (block.Success)
                foreach (Match q in Regex.Matches(block.Groups[1].Value, "\"([A-Za-z_][A-Za-z0-9_]*)\""))
                    names.Add(q.Groups[1].Value);
            return names;
        }
    }
}
