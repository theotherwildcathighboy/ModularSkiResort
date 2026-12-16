// SL-TN (1.1 T355a): a piste's saved number on the trail entity and the spare rule (layout review P3). See the Program.cs header.
//   SL-TN1 the row is v1 (TrailNumber 13 bytes: m_Sign entity, m_Number i32, m_Spare i32), a component, appended after Ability (the merge
//          renumbers it behind the rows of the rounds in flight), and no dated release holds it (an older build skips it as unknown).
//   SL-TN2 a value with every field nonzero survives save + reload byte for byte, the version byte first; the self-alias attribute is the
//          stripped saved AQN.
//   SL-TN3 the spare rule: WithNumber changes only the sign and the number; the spare and the version stay as read, also across save + reload.
//   SL-TN4 the constructor writes a zero spare; a number written by a later build with a spare keeps it through a renumber.

using System;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class TrailNumberLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            s_Check = check;
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiTrailNumber");
            if (!C(row != null, "SL-TN1", "SkiTrailNumber row missing from SaveLayouts.All"))
                return;
            C(row.Short == "TrailNumber" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 13 &&
              row.Current.Appended == "m_Sign:entity m_Number:i32 m_Spare:i32", "SL-TN1",
              "TrailNumber is one component layout of 13 bytes: m_Sign:entity m_Number:i32 m_Spare:i32");
            int a = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiAbility"), n = Array.IndexOf(SaveLayouts.All, row);
            C(a >= 0 && n > a, "SL-TN1", "TrailNumber appends after Ability (and so after the 1.1 rows before it)");
            string path = System.IO.Path.Combine(root, "release", "CHANGELOG.md");
            if (System.IO.File.Exists(path))
            {
                string dated = null;
                foreach (string l in System.IO.File.ReadAllLines(path))
                {
                    if (l.StartsWith("## "))
                        dated = l.Contains("unreleased") || l.StartsWith("## 1.1.0 ") ? null : l; // 1.1.0 is the release that adds the row
                    else if (dated != null && l.Contains("Layout versions:"))
                        C(!l.Contains("TrailNumber"), "SL-TN1", "a dated release before 1.1.0 already names the trail number row: " + dated);
                }
            }
            C(LayoutTests.Dated(root, "1.1.0") || !LayoutTests.Shipped.Any(s => s.StartsWith("SkiTrailNumber")), "SL-TN1", "the trail number row is in LayoutTests.Shipped before 1.1.0 is dated in the changelog");

            var src = new SkiTrailNumber { m_Sign = new Entity { Index = 4242, Version = 1 }, m_Number = 17, m_Spare = 0x5A5A1234, m_Version = SkiTrailNumber.CurrentVersion };
            var w = new ByteWriter();
            src.Serialize(w);
            C(w.Bytes.Count == 13 && w.Bytes[0] == SkiTrailNumber.CurrentVersion, "SL-TN2", "SkiTrailNumber wrote " + w.Bytes.Count + " bytes (version byte first), want 13");
            SkiTrailNumber back = RoundTrip(src);
            C(back.m_Sign.Index == 4242 && back.m_Sign.Version == 1 && back.m_Number == 17 && back.m_Spare == 0x5A5A1234 &&
              back.m_Version == SkiTrailNumber.CurrentVersion, "SL-TN2", "sign, number or spare did not come back after save + reload");
            object[] alias = typeof(SkiTrailNumber).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            C(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiTrailNumber, SkiResortMod", "SL-TN2",
              "the self-alias is missing or not the stripped saved AQN");

            SkiTrailNumber moved = back.WithNumber(new Entity { Index = 9, Version = 1 }, 2);
            C(moved.m_Number == 2 && moved.m_Sign.Index == 9 && moved.m_Spare == src.m_Spare && moved.m_Version == src.m_Version, "SL-TN3",
              "WithNumber changed the spare or the version");
            SkiTrailNumber again = RoundTrip(moved);
            C(again.m_Number == 2 && again.m_Sign.Index == 9 && again.m_Spare == src.m_Spare, "SL-TN3", "the renumbered value lost its spare across save + reload");
            SkiTrailNumber fresh = new SkiTrailNumber(new Entity { Index = 5, Version = 1 }, 1);
            C(fresh.m_Spare == 0 && fresh.m_Number == 1 && fresh.m_Version == SkiTrailNumber.CurrentVersion, "SL-TN4", "a new value carries a nonzero spare");
            Program.Info("SL-TN TrailNumber v" + row.Current.Number + " = " + row.Current.Bytes + " B; sign, number and spare kept across reload");
        }

        private static SkiTrailNumber RoundTrip(SkiTrailNumber v)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            var r = new ByteReader(w.Bytes);
            var back = new SkiTrailNumber();
            back.Deserialize(r);
            return back;
        }
    }
}
