// SL-AS (1.2): the slide whose debris lies on a trail (SkiTrailSlide: its size, release point, length and width).
//   SL-AS1 the row is one v1 component of 27 bytes behind OperationsGrace; the self-alias is the stripped saved AQN.
//   SL-AS2 every value survives save + reload byte for byte, with flag bits and a spare a later build wrote; Until and As change only
//          their own field.
//   SL-AS3 the record belongs to one debris: another until frame is another slide (debris of 1.0.0 to 1.1.3 has no record).

using System;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace SaveBatch
{
    public static class TrailSlideLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailSlide");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiOperationsGrace"), "SL-AS1", "SkiTrailSlide is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            object[] alias = typeof(SkiTrailSlide).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(row.Short == "TrailSlide" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 27 && alias.Length == 1 &&
                  ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiTrailSlide, SkiResortMod", "SL-AS1",
                  "SkiTrailSlide is not one component layout of 27 bytes with its self-alias");
            foreach (byte size in new byte[] { 1, 3, 5 })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    SkiTrailSlide s = SkiTrailSlide.New(size, new float2(-1234.56f, 2345.67f), 330.25f, 20.5f).Until(4711);
                    s.m_Flags = 0x54;
                    s.m_Spare = spare;
                    var w = new ByteWriter();
                    s.Serialize(w);
                    var back = new SkiTrailSlide();
                    back.Deserialize(new ByteReader(w.Bytes));
                    check(w.Bytes.Count == 27 && w.Bytes[0] == SkiTrailSlide.CurrentVersion && back.Equals(s) && back.m_ReleaseXCm == -123456 && back.m_LengthCm == 33025,
                          "SL-AS2", "a size " + size + " slide with spare " + spare + " did not come back");
                    SkiTrailSlide crossed = back.As(crossed: true), later = back.Until(9999);
                    check(crossed.Crossed && crossed.m_Flags == 0x55 && crossed.m_Spare == spare && crossed.As(crossed: false).Equals(back) && later.m_UntilFrame == 9999 &&
                          later.Until(4711).Equals(back) && crossed.Same(back) && !later.Same(back), "SL-AS2", "Until or As changed another field, or Same reads the flags");
                }
            check(!new SkiTrailSlide().Same(SkiTrailSlide.New(3, float2.zero, 60f, 8f).Until(5)), "SL-AS3", "a trail without a record matches a slide");
            Program.Info("SL-AS TrailSlide 27 B");
        }
    }
}
