// SL-BR: whose buses serve a Ski Bus Stop (SkiBusRoute), on the stop.
//   SL-BR1 the row is one v1 component of 13 bytes, after TrailLoad; the self-alias is the stripped saved AQN.
//   SL-BR2 every value survives save + reload, the version byte first; With changes the home and the two flags of ours only.
//   SL-BR3 a stop without one, and one whose home did not come back, has its own buses.

using System;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class BusRouteLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiBusRoute");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailLoad"), "SL-BR1", "SkiBusRoute is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            object[] alias = typeof(SkiBusRoute).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(row.Short == "BusRoute" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 13 &&
                  row.Current.Appended == "m_Home:entity m_Flags:i32 m_Spare:i32" && alias.Length == 1 &&
                  ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiBusRoute, SkiResortMod", "SL-BR1",
                  "SkiBusRoute is not one component layout of 13 bytes with its self-alias");
            var home = new Entity { Index = 328913, Version = 1 };
            var other = new Entity { Index = 61092, Version = 1 };
            foreach (int flags in new[] { 0, SkiBusRoute.FlagChosen, SkiBusRoute.FlagUndecided, 0x50 | SkiBusRoute.FlagChosen })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    SkiBusRoute s = SkiBusRoute.New(home, flags);   // SPARE-OK: test
                    s.m_Flags = flags;
                    s.m_Spare = spare;
                    var w = new ByteWriter();
                    s.Serialize(w);
                    var back = new SkiBusRoute();   // SPARE-OK: test
                    back.Deserialize(new ByteReader(w.Bytes));
                    check(w.Bytes.Count == 13 && w.Bytes[0] == SkiBusRoute.CurrentVersion && back.m_Version == 1 && back.m_Home.Index == home.Index && back.m_Flags == flags &&
                          back.m_Spare == spare, "SL-BR2", "flags " + flags + " with spare " + spare + " did not come back");
                    SkiBusRoute next = back.With(other, SkiBusRoute.FlagChosen | 0x100);
                    check(next.m_Home.Equals(other) && next.m_Flags == ((flags & 0x50) | SkiBusRoute.FlagChosen) && next.m_Spare == spare && !next.IsUndecided, "SL-BR2",
                          "With lost a bit or the spare of a later build, or let a foreign bit in");
                    check(back.IsUndecided == ((flags & SkiBusRoute.FlagUndecided) != 0), "SL-BR2", "a stop that waits for its route does not say so");
                }
            check(default(SkiBusRoute).m_Home.Equals(Entity.Null) && !default(SkiBusRoute).IsUndecided && SkiBusRoute.New(Entity.Null, SkiBusRoute.FlagUndecided).m_Home.Equals(Entity.Null), "SL-BR3",
                  "no record means a home");   // SPARE-OK: test
            Program.Info("SL-BR BusRoute v1 = 13 B");
        }
    }
}
