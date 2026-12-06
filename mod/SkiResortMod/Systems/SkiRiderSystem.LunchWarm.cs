// SkiRiderSystem.LunchWarm (r12, test slot 6 finding 2): the lunch path's call tree is compiled on a worker thread once per game process,
// so the first lunch end does not pay Mono's first-use compile on a game frame.
// Why (slot 6 logs): one lunch pass took 4.01 ms at the first lunch end of session 1 (`Riders [cost] spike` 4.42 ms, day 4.03), and the
// first pass of session 2 took 4.31 ms (4 adopted lunches ended). The same save, the same 4 adopted ends, in a process that had already
// run lunch ends: 0.59 ms (the first OtherLine ends of that process), then 0.063 and 0.066 ms. 11 later ends of session 1 and the 7-end
// Off drain stayed at or under 0.74 ms. A cost that comes once per process and per code path, not per load or per end, is first-use
// cost: the T349 pattern (SkiWarmUp header). Structural changes per end are not it: every warm end makes the same ones.
// What: at the first Game-mode preload, SkiWarmUp walks the call tree from the lunch methods (LunchWarmMethods: every method of
// SkiRiderSystem.Lunch.cs that runs in play; ResortBatch LW-1 fails when one is added and not listed here or in LunchWarmSkip), from the
// pure lunch rules, and from the closed collections the lunch state keeps. Nothing runs, nothing is written: only code is compiled.
// One "Riders [lunch warm]" line after the first lunch pass of the process, with "ready at the first lunch pass" yes / no.
// lunchread: "lunchWarm" (pending / ready / late), "lunchFirstEndMs" (the game process's first end, this load only), "lunchEndMaxMs",
// "lunchPassFirstMs", "lunchPassMaxEnds" and "lunchPassOver1Ms" (the slot bar: 0).

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private static bool s_LunchWarmStarted, s_LunchWarmAsked, s_LunchEndSeen;
        private static volatile bool s_LunchWarmDone;
        private static volatile string s_LunchWarmText;
        private static string s_LunchWarmAtPass;

        /// <summary>The roots: every method of SkiRiderSystem.Lunch.cs that runs in play (ResortBatch LW-1 keeps this list whole). The walk
        /// follows their callees (Hand, Hide, ReleaseRider, AnchorAt, the EntityManager generics, the collections' internals).</summary>
        internal static readonly string[] LunchWarmMethods =
        {
            "AddLinkStation", "AdoptLunch", "AreaKeyOf", "AtLunch", "AtLunchAll", "CopyLunching", "CopyLunchSeatLodges", "EndLunch", "EndLunchSafe",
            "ForgetLunch", "HiddenFrames", "HiddenFramesOf", "HoldForLunchAsk", "JoinLunch", "LunchClock", "LunchesToday", "LunchesTodayAll", "LunchEvent", "LunchFail",
            "LunchAskOpen", "LunchGapFrames", "LunchHome", "LunchHostCheck", "LunchHostCheckCore", "LunchLinked", "LunchOption", "LunchPass", "LunchPassCore",
            "LunchReleaseBase", "LunchSeatPose", "LunchSplit", "LunchThrowAt", "LunchToLine", "LunchWatchdog", "NoteEndCost", "NoteLunchEnded",
            "PartyLunchFromLine", "PartyLunchSeats", "PlaceAtSkiOut", "PosOf", "PrunePending", "RefreshLunchLinks", "RefuseJoin",
            "ReleaseLunchRider", "ReservedAt", "RetireIdleLunchSeats", "SeatLunch", "SetArea", "SetPos", "TryLunch", "TryLunchCore",
            "get_LunchOn", "get_LunchSwitchOn", "get_LunchViewRevision",
        };

        /// <summary>Methods of SkiRiderSystem.Lunch.cs left cold on purpose: the bridge seams, the log texts and the reads of the hourly line
        /// (they run outside the lunch pass, or once an hour).</summary>
        internal static readonly string[] LunchWarmSkip =
        {
            "DevLunch", "DevLunchRead", "DevLunchThrow", "get_DevLunchMode", "FlushLunchLines", "LunchJson", "LunchPassMaxMs", "LunchPassMeanMs", "LunchText", "Ms4",
            "TicksMs",
        };

        /// <summary>The pure lunch rules (every method).</summary>
        private static readonly Type[] LunchWarmTypes = { typeof(SkiLunchRules), typeof(LunchBufferRule) };

        /// <summary>The closed collections the lunch state keeps (every method, private ones included: extra roots).</summary>
        private static readonly Type[] LunchWarmCollections =
        {
            typeof(Dictionary<Entity, Anchor>), typeof(Dictionary<Entity, List<LunchLinkTo>>), typeof(Dictionary<Entity, int>),
            typeof(Dictionary<int, LunchMemo>), typeof(Dictionary<Entity, LunchEndNote>), typeof(HashSet<Entity>), typeof(HashSet<int>),
            typeof(List<LunchLinkTo>), typeof(List<LunchCandidate>), typeof(List<LunchMemberIn>), typeof(List<Rider>), typeof(List<Anchor>),
            typeof(List<Entity>), typeof(List<int>), typeof(List<LunchGoneNote>),
        };

        /// <summary>Once per process, at the first Game-mode preload (the loading screen): the walk on a worker thread.</summary>
        private static void StartLunchWarm()
        {
            if (s_LunchWarmStarted)
                return;
            s_LunchWarmStarted = true;
            // r14/lunch3 (slot 8: +19 methods, from the diff only): with Measurement diagnostics on, the line also names our compiled
            // methods, so a round diffs two slots' lists. Read here: the Options are read on the main thread only.
            bool list = SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn;
            Task.Run(() =>
            {
                try
                {
                    SkiWarmUp.Result r = SkiWarmUp.Run(LunchWarmTypes, LunchWarmRoots(), null, null, list);
                    s_LunchWarmText = r.Text() + (list ? "; ours: " + OursNamed(r.Order) : "");
                }
                catch (Exception e)
                {
                    s_LunchWarmText = $"stopped: {e.GetType().Name}: {e.Message} (the first lunch end pays its first-use cost)";
                }
                s_LunchWarmDone = true;
            });
        }

        /// <summary>r14/lunch3: our assembly's compiled methods as "Type.Method", sorted (a diagnostics list, no order meaning).</summary>
        private static string OursNamed(List<MethodBase> order)
        {
            if (order == null)
                return "-";
            Assembly ours = typeof(SkiRiderSystem).Assembly;
            var names = new List<string>();
            foreach (MethodBase m in order)
                if (m.DeclaringType != null && m.DeclaringType.Assembly == ours)
                    names.Add(m.DeclaringType.Name + "." + m.Name);
            names.Sort(StringComparer.Ordinal);
            return string.Join(",", names);
        }

        private static IEnumerable<MethodBase> LunchWarmRoots()
        {
            var list = new List<MethodBase>();
            const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var wanted = new HashSet<string>(LunchWarmMethods);
            foreach (MethodInfo m in typeof(SkiRiderSystem).GetMethods(own))
                if (wanted.Contains(m.Name))
                    list.Add(m);
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (Type c in LunchWarmCollections)
            {
                foreach (MethodInfo m in c.GetMethods(all))
                    list.Add(m);
                foreach (ConstructorInfo k in c.GetConstructors(all))
                    list.Add(k);
            }
            return list;
        }

        /// <summary>At the first lunch pass of the process: was the walk done.</summary>
        private static void NoteLunchWarmAtFirstPass()
        {
            if (s_LunchWarmAsked)
                return;
            s_LunchWarmAsked = true;
            s_LunchWarmAtPass = s_LunchWarmDone ? "ready at the first lunch pass" : "NOT ready at the first lunch pass (it paid part of the first-use compile)";
        }

        /// <summary>For lunchread: pending (the walk runs), ready, or late (it finished after the first lunch pass).</summary>
        private static string LunchWarmState() =>
            !s_LunchWarmDone ? "pending" : s_LunchWarmAtPass != null && s_LunchWarmAtPass.StartsWith("NOT", StringComparison.Ordinal) ? "late" : "ready";

        /// <summary>After the frame's timer (FlushLunchLines): the [lunch warm] line once, when the walk finished and a lunch pass ran.</summary>
        private static void LogLunchWarm()
        {
            if (!s_LunchWarmAsked)
                return;
            string text = s_LunchWarmText;
            if (text == null)
                return;
            s_LunchWarmText = null;
            Mod.Log.Info($"Riders [lunch warm]: the lunch path's call tree: {text}; {s_LunchWarmAtPass}");
        }
    }
}
