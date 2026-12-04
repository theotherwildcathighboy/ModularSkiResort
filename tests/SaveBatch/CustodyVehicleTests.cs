// SL-CV (R1, 1.0.6): the custody vehicle marker and the spare rule (layout review P3). See the Program.cs header.
//   SL-CV1 the row is the layout review's v1 (14 bytes, kind u8, flags i32, host entity, aux i32) at the end of the table, and no
//          released save holds it (an older build skips it as unknown).
//   SL-CV2 save + reload keeps nonzero m_Flags, m_Host and m_Aux byte for byte (a later build's values survive this one).
//   SL-CV3 the spare rule: the pure touch helpers (WithKind, WithHost) change only their own field; every flag bit, the host and aux
//          come back as read, also after a save + reload of the touched value.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class CustodyVehicleTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            s_Check = check;
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiCustodyVehicle");
            if (!C(row != null, "SL-CV1", "no SkiCustodyVehicle row in SaveLayouts.All"))
                return;
            C(row.Short == "CustodyVehicle" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 14 &&
              row.Current.Appended == "m_Kind:u8 m_Flags:i32 m_Host:entity m_Aux:i32", "SL-CV1",
              "CustodyVehicle is one IComponentData layout of 14 bytes: m_Kind:u8 m_Flags:i32 m_Host:entity m_Aux:i32 (LAYOUT-REVIEW row 15)");
            C(SaveLayouts.All[SaveLayouts.All.Length - 1] == row || IndexOf(row) > IndexOf("SkiSeasonPassArea"), "SL-CV1",
              "the 1.0.6 row appends after the 1.0.4 rows");

            // SL-CV2: every field nonzero, all bits of m_Flags set, a host
            var src = new SkiCustodyVehicle(SkiCustodyVehicle.KindSkiCarrier, new Entity { Index = 4242, Version = 1 })
            {
                m_Flags = unchecked((int)0xFFFFFFFF),
                m_Aux = 0x5A5A1234,
            };
            SkiCustodyVehicle back = RoundTrip(src, out int bytes);
            C(bytes == 14, "SL-CV2", "Serialize wrote " + bytes + " bytes, want 14");
            C(back.m_Kind == SkiCustodyVehicle.KindSkiCarrier && back.m_Flags == src.m_Flags && back.m_Host.Index == 4242 && back.m_Aux == src.m_Aux
              && back.m_Version == SkiCustodyVehicle.CurrentVersion, "SL-CV2", "kind, flags, host or aux did not come back after save + reload");

            // SL-CV3: the touch helpers keep the spares (a later build's bits and fields survive a write by this one)
            SkiCustodyVehicle k = back.WithKind(SkiCustodyVehicle.KindHoldingAnchor);
            C(k.m_Kind == SkiCustodyVehicle.KindHoldingAnchor && k.m_Flags == back.m_Flags && k.m_Host.Equals(back.m_Host) && k.m_Aux == back.m_Aux,
              "SL-CV3", "WithKind changed a field other than m_Kind");
            SkiCustodyVehicle h = back.WithHost(new Entity { Index = 77, Version = 1 });
            C(h.m_Host.Index == 77 && h.m_Kind == back.m_Kind && h.m_Flags == back.m_Flags && h.m_Aux == back.m_Aux,
              "SL-CV3", "WithHost changed a field other than m_Host");
            SkiCustodyVehicle kb = RoundTrip(k.WithHost(Entity.Null), out _);
            C(kb.m_Flags == src.m_Flags && kb.m_Aux == src.m_Aux && kb.m_Kind == SkiCustodyVehicle.KindHoldingAnchor && kb.m_Host.Index <= 0,
              "SL-CV3", "a touched value lost its spare bits across save + reload");
            // SL-CV3 (1.1 S2): WithAux writes only m_Aux (a ski carrier's frozen skill + 1) and survives a reload
            SkiCustodyVehicle a = RoundTrip(back.WithAux(2501), out _);
            C(a.m_Aux == 2501 && a.m_Kind == back.m_Kind && a.m_Flags == back.m_Flags && a.m_Host.Equals(back.m_Host),
              "SL-CV3", "WithAux changed a field other than m_Aux, or m_Aux did not come back after save + reload");
            // SL-CV4: the pure rules' kind mirror (SkiCustodyRules, linked into LiftBatch without Entities) matches the component's kinds
            C(SkiCustodyRules.KindChair == SkiCustodyVehicle.KindChair && SkiCustodyRules.KindCabin == SkiCustodyVehicle.KindCabin
              && SkiCustodyRules.KindCarriage == SkiCustodyVehicle.KindCarriage && SkiCustodyRules.KindLineAnchor == SkiCustodyVehicle.KindLineAnchor
              && SkiCustodyRules.KindHoldingAnchor == SkiCustodyVehicle.KindHoldingAnchor && SkiCustodyRules.KindSkiCarrier == SkiCustodyVehicle.KindSkiCarrier
              && SkiCustodyRules.KindDeckSeat == SkiCustodyVehicle.KindDeckSeat, "SL-CV4", "SkiCustodyRules kind constants drifted from SkiCustodyVehicle");
            Program.Info("SL-CV CustodyVehicle v" + row.Current.Number + " = " + row.Current.Bytes + " B; spares kept across touch + reload");
        }

        private static int IndexOf(SaveLayouts.Layout row) => Array.IndexOf(SaveLayouts.All, row);
        private static int IndexOf(string type) => Array.FindIndex(SaveLayouts.All, r => r.TypeName == type);

        private static SkiCustodyVehicle RoundTrip(SkiCustodyVehicle v, out int bytes)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            var r = new ByteReader(w.Bytes);
            var back = new SkiCustodyVehicle();
            back.Deserialize(r);
            return back;
        }
    }
}
