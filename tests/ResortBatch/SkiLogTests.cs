// SL-1..SL-4: SkiLog (mod/SkiResortMod/Systems/SkiLog.cs), the shared log helpers. Armed writes the full text once per process and a
// short line at a later load with the same text; OnChange writes a key's text only when it changed this load; Ent renders null as "-".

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
            check(a2 == "Hub: ARMED (as at load 1)", "SL-2a", "load 2, same text: the short line, got " + a2);
            check(b2 == "Tickets: ARMED - price 150", "SL-2b", "load 2, changed text: the full text, got " + b2);

            SkiResortMod.Systems.SkiLog.NewLoad();
            string b3 = SkiResortMod.Systems.SkiLog.ArmedLine("Tickets", "Tickets: ARMED - price 150");
            string a3 = SkiResortMod.Systems.SkiLog.ArmedLine("Hub", "Hub: ARMED - contract 97");
            check(b3 == "Tickets: ARMED (as at load 2)" && a3 == "Hub: ARMED (as at load 1)", "SL-2c",
                  "load 3 names the load of the last full text: " + b3 + " | " + a3);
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
