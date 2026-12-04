// SL-CN (1.1 T5): the conversion mark on an old run area and the spare rule (layout review P3). See the Program.cs header.
//   SL-CN1 the row is v1 (13 bytes: m_Flags i32, m_Trail entity, m_Spare i32) appended after the T4 CoverageRow row.
//   SL-CN2 save + reload keeps every flag bit, the trail link and the spare byte for byte (a later build's values survive this one).
//   SL-CN3 the low byte of m_Flags is the ConvertClass; New writes only that byte.

using System;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class ConvertedLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiConverted");
            if (!C(row != null, "SL-CN1", "no SkiConverted row in SaveLayouts.All"))
                return;
            C(row.Short == "Converted" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 13 &&
              row.Current.Appended == "m_Flags:i32 m_Trail:entity m_Spare:i32", "SL-CN1",
              "Converted is one IComponentData layout of 13 bytes: m_Flags:i32 m_Trail:entity m_Spare:i32 (PLAN-1.1 T5)");
            // S2 appended SkiAbility (row 22) after it: the T5 row stays right after the T4 CoverageRow row
            C(Array.IndexOf(SaveLayouts.All, row) == Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiCoverageRow") + 1, "SL-CN1",
              "the T5 row appends after the T4 CoverageRow row");

            // SL-CN2: every bit of m_Flags set, a trail link, a nonzero spare
            var src = new SkiConverted { m_Flags = unchecked((int)0xFFFFFF03), m_Trail = new Entity { Index = 4711, Version = 1 }, m_Spare = -99 };
            SkiConverted back = RoundTrip(src, out int bytes);
            C(bytes == 13, "SL-CN2", "Serialize wrote " + bytes + " bytes, want 13");
            C(back.m_Flags == src.m_Flags && back.m_Trail.Index == 4711 && back.m_Spare == -99 && back.m_Version == SkiConverted.CurrentVersion,
              "SL-CN2", "flags, trail or spare did not come back after save + reload");
            C(back.Class == ConvertClass.Bowl, "SL-CN2", "the class reads the low byte only (0x03 = Bowl), got " + back.Class);

            // SL-CN3: New writes only the class byte
            foreach (ConvertClass c in new[] { ConvertClass.Corridor, ConvertClass.Network, ConvertClass.Bowl, ConvertClass.Lost })
            {
                SkiConverted v = SkiConverted.New(c, Entity.Null);
                C(v.m_Flags == (int)c && v.Class == c && v.m_Spare == 0 && v.m_Version == SkiConverted.CurrentVersion, "SL-CN3",
                  "New(" + c + ") wrote more than the class byte");
            }
            Program.Info("SL-CN Converted v" + row.Current.Number + " = " + row.Current.Bytes + " B; flags, link and spare kept across reload");
        }

        private static SkiConverted RoundTrip(SkiConverted v, out int bytes)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            var r = new ByteReader(w.Bytes);
            var back = new SkiConverted();
            back.Deserialize(r);
            return back;
        }
    }
}
