// SL-LS (1.1 L2): the lift service choice on a base station and the spare rule (layout review P3). See the Program.cs header.
//   SL-LS1 the row is the plan's v1 (13 bytes: m_Flags i32, m_Spare0 i32, m_Spare1 i32) appended after the 1.0.6 CustodyVehicle row.
//   SL-LS2 save + reload keeps every flag bit and both spares byte for byte (a later build's values survive this one).
//   SL-LS3 the spare rule: WithCloseRequested changes only bit 0; every other bit and both spares come back as read, also after a save +
//          reload of the touched value.

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class LiftServiceTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiLiftService");
            if (!C(row != null, "SL-LS1", "no SkiLiftService row in SaveLayouts.All"))
                return;
            C(row.Short == "LiftService" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 13 &&
              row.Current.Appended == "m_Flags:i32 m_Spare0:i32 m_Spare1:i32", "SL-LS1",
              "LiftService is one IComponentData layout of 13 bytes: m_Flags:i32 m_Spare0:i32 m_Spare1:i32 (PLAN-1.1 row 16)");
            C(Array.IndexOf(SaveLayouts.All, row) > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiCustodyVehicle"), "SL-LS1",
              "the 1.1 row appends after the 1.0.6 row");

            // SL-LS2: every bit of m_Flags set, both spares nonzero
            var src = new SkiLiftService(unchecked((int)0xFFFFFFFE)) { m_Spare0 = 0x5A5A1234, m_Spare1 = -7 };
            SkiLiftService back = RoundTrip(src, out int bytes);
            C(bytes == 13, "SL-LS2", "Serialize wrote " + bytes + " bytes, want 13");
            C(back.m_Flags == src.m_Flags && back.m_Spare0 == src.m_Spare0 && back.m_Spare1 == src.m_Spare1 &&
              back.m_Version == SkiLiftService.CurrentVersion && !back.CloseRequested, "SL-LS2", "flags or spares did not come back after save + reload");

            // SL-LS3: the touch helper keeps the spares
            SkiLiftService closed = back.WithCloseRequested(true);
            C(closed.CloseRequested && closed.m_Flags == unchecked((int)0xFFFFFFFF) && closed.m_Spare0 == back.m_Spare0 &&
              closed.m_Spare1 == back.m_Spare1, "SL-LS3", "WithCloseRequested(true) changed more than bit 0");
            SkiLiftService reopened = RoundTrip(closed, out _).WithCloseRequested(false);
            C(!reopened.CloseRequested && reopened.m_Flags == src.m_Flags && reopened.m_Spare0 == src.m_Spare0 && reopened.m_Spare1 == src.m_Spare1,
              "SL-LS3", "a touched value lost its spare bits across save + reload");
            C(new SkiLiftService(SkiLiftDayRules.FlagCloseRequested).CloseRequested && !new SkiLiftService(0).CloseRequested, "SL-LS3",
              "bit 0 is Close lift requested");
            Program.Info("SL-LS LiftService v" + row.Current.Number + " = " + row.Current.Bytes + " B; spares kept across touch + reload");
        }

        private static SkiLiftService RoundTrip(SkiLiftService v, out int bytes)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            var r = new ByteReader(w.Bytes);
            var back = new SkiLiftService();
            back.Deserialize(r);
            return back;
        }
    }
}
