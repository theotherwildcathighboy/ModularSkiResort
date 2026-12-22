// SL-LN: a lift's saved number on its two station buildings and the spare rule. See the Program.cs header.
//   SL-LN1 the row is v1 (LiftNumber 21 bytes), a component, appended after TrailFeature; no release before 1.1.1 names it, and it enters
//          LayoutTests.Shipped only with a dated 1.1.1.
//   SL-LN2 a value with every field nonzero survives save + reload, the version byte first; the self-alias is the stripped saved AQN.
//   SL-LN3 the spare rule: WithNumber changes only the sign, the number, the partner and bit 0 of the flags, also across save + reload.
//   SL-LN4 the constructor writes a zero spare and only the complete bit.

using System;
using System.IO;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class LiftNumberLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiLiftNumber");
            if (!check(row != null, "SL-LN1", "SkiLiftNumber row missing from SaveLayouts.All"))
                return;
            check(row.Short == "LiftNumber" && row.Kind == SaveLayouts.KindComponent && row.Versions[0].Bytes == 21 && row.Versions.Length == 1 &&
                  row.Current.Appended == "m_Sign:entity m_Number:i32 m_Partner:entity m_Flags:i32 m_Spare:i32", "SL-LN1", "LiftNumber is one component layout of 21 bytes");
            check(Array.IndexOf(SaveLayouts.All, row) > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailFeature"), "SL-LN1", "LiftNumber appends after TrailFeature");
            string path = Path.Combine(root, "release", "CHANGELOG.md");
            if (File.Exists(path))
            {
                bool earlier = false;
                foreach (string l in File.ReadAllLines(path))
                {
                    if (l.StartsWith("## 1.1.0 "))
                        earlier = true;
                    if (earlier && l.Contains("Layout versions:"))
                        check(!l.Contains("LiftNumber"), "SL-LN1", "a release before 1.1.1 names the lift number row: " + l);
                }
            }
            check(LayoutTests.Dated(root, "1.1.1") || !LayoutTests.Shipped.Any(s => s.StartsWith("SkiLiftNumber")), "SL-LN1", "the lift number row is in LayoutTests.Shipped before 1.1.1 is dated in the changelog");

            var src = new SkiLiftNumber
            {
                m_Sign = new Entity { Index = 4242, Version = 1 }, m_Number = 17, m_Partner = new Entity { Index = 77, Version = 1 },
                m_Flags = unchecked((int)0x80000100), m_Spare = 0x5A5A1234, m_Version = SkiLiftNumber.CurrentVersion,
            };
            SkiLiftNumber back = RoundTrip(src, out int bytes, out byte first);
            check(bytes == 21 && first == SkiLiftNumber.CurrentVersion, "SL-LN2", "SkiLiftNumber wrote " + bytes + " bytes (version byte first), want 21");
            check(back.Equals(src), "SL-LN2", "a field did not come back after save + reload");
            object[] alias = typeof(SkiLiftNumber).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiLiftNumber, SkiResortMod", "SL-LN2",
                  "the self-alias is missing or not the stripped saved AQN");

            SkiLiftNumber done = RoundTrip(back.WithNumber(new Entity { Index = 9, Version = 1 }, 2, Entity.Null, true), out _, out _);
            check(done.m_Sign.Index == 9 && done.m_Number == 2 && done.m_Partner.Index == 0 &&   // the shim writes Null as index 0
                  done.Complete && done.m_Flags == (src.m_Flags | SkiLiftNumber.FlagComplete) &&
                  done.m_Spare == src.m_Spare, "SL-LN3", "WithNumber changed a reserved flag bit or the spare, or lost a field");
            check(done.WithNumber(done.m_Sign, 2, Entity.Null, false).m_Flags == src.m_Flags, "SL-LN3", "clearing the complete bit changed another bit");

            var fresh = new SkiLiftNumber(new Entity { Index = 5, Version = 1 }, 1, Entity.Null, false);
            check(fresh.m_Spare == 0 && fresh.m_Flags == 0 && fresh.m_Number == 1 && fresh.m_Version == SkiLiftNumber.CurrentVersion &&
                  new SkiLiftNumber(Entity.Null, 1, Entity.Null, true).m_Flags == SkiLiftNumber.FlagComplete, "SL-LN4", "a new value carries a reserved bit or a spare");
            Program.Info("SL-LN LiftNumber v" + row.Current.Number + " = " + row.Current.Bytes + " B; every field kept across reload");
        }

        private static SkiLiftNumber RoundTrip(SkiLiftNumber v, out int bytes, out byte first)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            first = w.Bytes[0];
            var back = new SkiLiftNumber();
            back.Deserialize(new ByteReader(w.Bytes));
            return back;
        }
    }
}
