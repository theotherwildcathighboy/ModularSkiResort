// SL-OP (1.2): the counts of a grooming shed and a pump house on the building and a trail's place in
// the snowmaking order (SkiSnowOrder).
//   SL-OP1 the rows are v1 components in this order after LiftNumber: GroomingShed 6 bytes, PumpHouse 6, SnowOrder 9.
//   SL-OP2 every value survives save + reload byte for byte, the version byte first; a spare that a later build wrote survives the save
//          and a change of the count (With...); the self-alias is the stripped saved AQN.

using System;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class OperationsLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int last = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiLiftNumber");
            foreach ((string type, string shortName, int bytes, string fields) in new[]
                     {
                         ("SkiGroomingShed", "GroomingShed", 6, "m_Groomers:u8 m_Spare:i32"),
                         ("SkiPumpHouse", "PumpHouse", 6, "m_Pumps:u8 m_Spare:i32"),
                         ("SkiSnowOrder", "SnowOrder", 9, "m_Rank:i32 m_Spare:i32"),
                     })
            {
                int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == type);
                if (!check(at > last, "SL-OP1", type + " is missing from SaveLayouts.All or out of order"))
                    return;
                last = at;
                SaveLayouts.Layout row = SaveLayouts.All[at];
                check(row.Short == shortName && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == bytes &&
                      row.Current.Appended == fields, "SL-OP1", type + " is not one component layout of " + bytes + " bytes: " + fields);
            }
            foreach (byte n in new byte[] { 0, 1, 4, 255 })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    var shed = new SkiGroomingShed(n) { m_Spare = spare };
                    var w = new ByteWriter();
                    shed.Serialize(w);
                    var shedBack = new SkiGroomingShed();
                    shedBack.Deserialize(new ByteReader(w.Bytes));
                    SkiGroomingShed more = shedBack.WithGroomers(3);
                    check(w.Bytes.Count == 6 && w.Bytes[0] == SkiGroomingShed.CurrentVersion && shedBack.m_Groomers == n && shedBack.m_Spare == spare &&
                          more.m_Groomers == 3 && more.m_Spare == spare, "SL-OP2", "a shed with " + n + " groomers and spare " + spare + " did not come back");
                    var house = new SkiPumpHouse(n) { m_Spare = spare };
                    w = new ByteWriter();
                    house.Serialize(w);
                    var houseBack = new SkiPumpHouse();
                    houseBack.Deserialize(new ByteReader(w.Bytes));
                    SkiPumpHouse pumps = houseBack.WithPumps(3);
                    check(w.Bytes.Count == 6 && w.Bytes[0] == SkiPumpHouse.CurrentVersion && houseBack.m_Pumps == n && houseBack.m_Spare == spare &&
                          pumps.m_Pumps == 3 && pumps.m_Spare == spare, "SL-OP2", "a pump house with " + n + " pumps and spare " + spare + " did not come back");
                }
            foreach (int n in new[] { 0, 1, 250, int.MaxValue, -1 })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    var order = new SkiSnowOrder(n) { m_Spare = spare };
                    var w = new ByteWriter();
                    order.Serialize(w);
                    var orderBack = new SkiSnowOrder();
                    orderBack.Deserialize(new ByteReader(w.Bytes));
                    SkiSnowOrder moved = orderBack.WithRank(3);
                    check(w.Bytes.Count == 9 && w.Bytes[0] == SkiSnowOrder.CurrentVersion && orderBack.m_Rank == n && orderBack.m_Spare == spare &&
                          moved.m_Rank == 3 && moved.m_Spare == spare, "SL-OP2", "a trail at place " + n + " with spare " + spare + " did not come back");
                }
            foreach (Type t in new[] { typeof(SkiGroomingShed), typeof(SkiPumpHouse), typeof(SkiSnowOrder) })
            {
                object[] alias = t.GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
                check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == t.FullName + ", SkiResortMod", "SL-OP2",
                      t.Name + ": the self-alias is missing or not the stripped saved AQN");
            }
            Program.Info("SL-OP GroomingShed 6 B, PumpHouse 6 B, SnowOrder 9 B");
        }
    }
}
