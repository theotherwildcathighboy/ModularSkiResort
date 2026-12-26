// SL-TL: the snow load of a trail's start zone (SkiTrailLoad).
//   SL-TL1 the row is one v1 component of 17 bytes, after AvalancheCannon; the self-alias is the stripped saved AQN.
//   SL-TL2 every value survives save + reload, the version byte first; With changes the load, the hour and the two choice bits only.
//   SL-TL3 a trail without one starts with no load, so an older save does not start with a wave of slides.

using System;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class TrailLoadLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailLoad");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiAvalancheCannon"), "SL-TL1", "SkiTrailLoad is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            object[] alias = typeof(SkiTrailLoad).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(row.Short == "TrailLoad" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 17 &&
                  row.Current.Appended == "m_LoadMm:i32 m_Hour:i32 m_Flags:i32 m_Spare:i32" && alias.Length == 1 &&
                  ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiTrailLoad, SkiResortMod", "SL-TL1",
                  "SkiTrailLoad is not one component layout of 17 bytes with its self-alias");
            foreach (int load in new[] { 0, 333, 9000, 16000 })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    SkiTrailLoad s = SkiTrailLoad.New(287);   // SPARE-OK: test
                    s.m_LoadMm = load;
                    s.m_Flags = 0x50 | SkiTrailLoad.FlagKept;
                    s.m_Spare = spare;
                    var w = new ByteWriter();
                    s.Serialize(w);
                    var back = new SkiTrailLoad();
                    back.Deserialize(new ByteReader(w.Bytes));
                    check(w.Bytes.Count == 17 && w.Bytes[0] == SkiTrailLoad.CurrentVersion && back.Equals(s) && back.LoadM == load / 1000f, "SL-TL2",
                          load + " mm with spare " + spare + " did not come back");
                    SkiTrailLoad next = back.With(1.25f, 3, SkiTrailLoad.FlagOrdered);
                    check(next.m_LoadMm == 1250 && next.m_Hour == 3 && next.m_Flags == (0x50 | SkiTrailLoad.FlagOrdered) && next.m_Spare == spare &&
                          next.With(-1f, 3, 0).m_LoadMm == 0 && next.With(float.NaN, 3, 0).m_LoadMm == 0, "SL-TL2", "With changed another field, or wrote a load below zero");
                    SkiTrailLoad skipped = back.With(1f, 3, SkiTrailLoad.FlagSkipped | 0x100);
                    check(skipped.m_Flags == (0x50 | SkiTrailLoad.FlagSkipped) && skipped.With(1f, 3, 0).m_Flags == 0x50, "SL-TL2", "the morning that the player let go by is not kept, or a foreign bit came in");
                }
            check(SkiTrailLoad.New(5).m_LoadMm == 0 && SkiTrailLoad.New(5).m_Hour == 5, "SL-TL3", "a trail without a record starts with snow");   // SPARE-OK: test
            Program.Info("SL-TL TrailLoad v1 = 17 B");
        }
    }
}
