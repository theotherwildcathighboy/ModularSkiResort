// SL-1..SL-5: SkiLog (mod/SkiResortMod/Systems/SkiLog.cs), the shared log helpers. Armed writes the full text once per process and a
// neutral short line at a later load with the same text, except for a text that names a problem state (always in full); OnChange writes
// a key's text only when it changed this load; Ent renders null as "-".

using System;

namespace ResortBatch
{
    public static class SkiLogTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            SkiResortMod.Systems.SkiLog.ResetForTests();
            try
            {
                Armed(check);
                Problems(check);
                OnChange(check);
                Ent(check);
            }
            finally
            {
                SkiResortMod.Systems.SkiLog.ResetForTests();
            }
        }

        private static void Armed(Func<bool, string, string, bool> check)
        {
            SkiResortMod.Systems.SkiLog.NewLoad();
            string a1 = SkiResortMod.Systems.SkiLog.ArmedLine("Hub", "Hub: ARMED - contract 97");
            string b1 = SkiResortMod.Systems.SkiLog.ArmedLine("Tickets", "Tickets: ARMED - price 135");
            check(a1 == "Hub: ARMED - contract 97" && b1 == "Tickets: ARMED - price 135", "SL-1",
                  "load 1 writes the full text per tag: " + a1 + " | " + b1);

            SkiResortMod.Systems.SkiLog.NewLoad();
            string a2 = SkiResortMod.Systems.SkiLog.ArmedLine("Hub", "Hub: ARMED - contract 97");
            string b2 = SkiResortMod.Systems.SkiLog.ArmedLine("Tickets", "Tickets: ARMED - price 150");
            check(a2 == "Hub: same as at load 1", "SL-2a", "load 2, same text: the short line, got " + a2);
            check(b2 == "Tickets: ARMED - price 150", "SL-2b", "load 2, changed text: the full text, got " + b2);

            SkiResortMod.Systems.SkiLog.NewLoad();
            string b3 = SkiResortMod.Systems.SkiLog.ArmedLine("Tickets", "Tickets: ARMED - price 150");
            string a3 = SkiResortMod.Systems.SkiLog.ArmedLine("Hub", "Hub: ARMED - contract 97");
            check(b3 == "Tickets: same as at load 2" && a3 == "Hub: same as at load 1", "SL-2c",
                  "load 3 names the load of the last full text: " + b3 + " | " + a3);
        }

        private static void Problems(Func<bool, string, string, bool> check)
        {
            SkiResortMod.Systems.SkiLog.ResetForTests();
            string[] problems =
            {
                "Hazard [cloud]: inert: no cloud prefab", "TramShuttle [arm]: Editor - inactive", "CatTrack [grade]: hotkey MISSING: Enter refuses",
                "LiftCensus [arm]: line 'SkiTramHV' NOT FOUND", "Stats [arm]: tram mover NOT registered", "Trail [keys]: NOT REGISTERED",
                "Glade: refused", "Patrol: !!! stopped",
            };
            for (int load = 1; load <= 3; load++)
            {
                SkiResortMod.Systems.SkiLog.NewLoad();
                for (int i = 0; i < problems.Length; i++)
                {
                    string line = SkiResortMod.Systems.SkiLog.ArmedLine("P" + i, problems[i]);
                    check(line == problems[i], "SL-5a", $"load {load}: a problem state is always written in full, got '{line}'");
                }
            }
            SkiResortMod.Systems.SkiLog.ArmedLine("PrefabCatalog [arm]", "40/40 FOUND; MISSING: none; pending: none");
            string none = SkiResortMod.Systems.SkiLog.ArmedLine("PrefabCatalog [arm]", "40/40 FOUND; MISSING: none; pending: none");
            check(none == "PrefabCatalog [arm]: same as at load 3", "SL-5b", "\"MISSING: none\" is no problem state, got " + none);
            string both = "MISSING: none; MISSING: 'SkiTramHV'";
            check(SkiResortMod.Systems.SkiLog.NamesProblem(both) && !SkiResortMod.Systems.SkiLog.NamesProblem("Hub: ARMED - contract 97"),
                  "SL-5c", "NamesProblem: a real MISSING after an empty one counts; a plain ARMED text does not");
            // r101 (the r100 check: three descriptive texts printed in full at every load)
            string[] described =
            {
                "QuickRuns [tool]: ARMED — 'SkiResort Quick Runs Tool' (experimental, DECISIONS 404; setting ON): click the corners of a region, " +
                "Enter builds the enabled runs in one batch (as spine trails, 1.1 T7; refused when the city cannot pay the total), the hub's Undo removes the batch",
                "QuickRuns [keys]: ARMED — ToggleQuickRunsTool toggles the Quick runs tool (inert while the option is off), BuildLiftLine scans",
                "Trail tool: ARMED; width 6-400 m (Ctrl + wheel), trails under 30 m refused, undo 16 steps (this session); snaps: lift stations within 25 m",
            };
            foreach (string d in described)
                check(!SkiResortMod.Systems.SkiLog.NamesProblem(d), "SL-5d", "a problem word in a description is no problem state: " + d.Substring(0, 40));
            string[] states =
            {
                "Hazard [cloud] inert: no cloud prefab registered", "TramShuttle [arm]: Editor — inactive, cabins keep their hosted pose",
                "Props: placer inert — no prop prefab found", "Snow: injection inert until a run prefab is imported", "Glade: run cascade inert (expected pre-import)",
                "LiftCensus [arm]: the hub's lift rows are inactive this load", "Glade: activation refused",
                "Glade: hotkeys ARMED — G; glade keys INERT, dump key armed",
            };
            foreach (string s in states)
                check(SkiResortMod.Systems.SkiLog.NamesProblem(s), "SL-5d", "a state token counts: " + s);
            SkiResortMod.Systems.SkiLog.ResetForTests();
        }

        private static void OnChange(Func<bool, string, string, bool> check)
        {
            bool first = SkiResortMod.Systems.SkiLog.Changed("Groomers [state]", "Groomers [state]: 2 groomers, 0 out");
            bool same = SkiResortMod.Systems.SkiLog.Changed("Groomers [state]", "Groomers [state]: 2 groomers, 0 out");
            bool other = SkiResortMod.Systems.SkiLog.Changed("Skiers [spread]", "Groomers [state]: 2 groomers, 0 out");
            bool changed = SkiResortMod.Systems.SkiLog.Changed("Groomers [state]", "Groomers [state]: 2 groomers, 1 out");
            bool back = SkiResortMod.Systems.SkiLog.Changed("Groomers [state]", "Groomers [state]: 2 groomers, 0 out");
            check(first && !same && other && changed && back, "SL-3a",
                  $"OnChange per key: first {first}, same {same}, other key {other}, changed {changed}, back {back}");

            SkiResortMod.Systems.SkiLog.NewLoad();
            bool afterLoad = SkiResortMod.Systems.SkiLog.Changed("Groomers [state]", "Groomers [state]: 2 groomers, 0 out");
            check(afterLoad, "SL-3b", "a new load writes each OnChange line again");
        }

        private static void Ent(Func<bool, string, string, bool> check)
        {
            string n = SkiResortMod.Systems.SkiLog.Ent(SkiResortMod.Systems.EntityRef.Null);
            string e = SkiResortMod.Systems.SkiLog.Ent(new SkiResortMod.Systems.EntityRef(1234, 5));
            string z = SkiResortMod.Systems.SkiLog.Ent(new SkiResortMod.Systems.EntityRef(0, 1));
            check(n == "-" && e == "1234:5" && z == "0:1", "SL-4", $"Ent: null '{n}', 1234:5 '{e}', 0:1 '{z}'");
        }
    }
}
