// SL-MS (1.2): the avalanches outside the ski areas that are due, run or lie, a buffer on the city entity (SkiMapSlide).
//   SL-MS1 one v1 buffer row of 39 bytes after NoticesClosed.
//   SL-MS2 every field survives save + reload, the version byte first, a spare and unknown flag bits that a later build wrote too; New
//          rounds to centimeters; the self-alias is the stripped saved AQN.

using System;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace SaveBatch
{
    public static class MapSlideLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiMapSlide"), after = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiNoticesClosed");
            if (!check(at > after, "SL-MS1", "SkiMapSlide is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "MapSlide" && row.Kind == SaveLayouts.KindBuffer && row.Versions.Length == 1 && row.Current.Bytes == 39, "SL-MS1", "SkiMapSlide is not one buffer layout of 39 bytes");

            SkiMapSlide a = SkiMapSlide.New(4, new float2(-6123.456f, 512.344f), 431.27f, 38.5f, true, -5);   // SPARE-OK: test
            check(a.m_State == SkiMapSlide.Due && a.m_Size == 4 && a.Small && math.distance(a.Release, new float2(-6123.456f, 512.344f)) < 0.01f && math.abs(a.LengthM - 431.27f) < 0.01f &&
                  math.abs(a.HalfWidthM - 38.5f) < 0.01f && a.m_StartFrame == -5, "SL-MS2", "a new row does not hold its slide");
            a.m_State = 9;
            a.m_Flags |= 0x40000000;
            a.m_UntilFrame = int.MinValue;
            a.m_FrontCm = 12345;
            a.m_Spare = 0x5A5A1234;
            var w = new ByteWriter();
            a.Serialize(w);
            var back = new SkiMapSlide();
            back.Deserialize(new ByteReader(w.Bytes));
            check(w.Bytes.Count == 39 && w.Bytes[0] == SkiMapSlide.CurrentVersion && back.Equals(a), "SL-MS2", "SkiMapSlide wrote " + w.Bytes.Count + " bytes or a field did not come back");
            object[] alias = typeof(SkiMapSlide).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiMapSlide, SkiResortMod", "SL-MS2", "the self-alias is missing or not the stripped saved AQN");
            Program.Info("SL-MS MapSlide v1 = 39 B");
        }
    }
}
