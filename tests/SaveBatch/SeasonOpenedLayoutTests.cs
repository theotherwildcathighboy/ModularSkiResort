// SL-SO (1.1.1): the open season a ski area last opened in, on its Welcome Sign (SkiSeasonOpened).
//   SL-SO1 the row is v1 (SeasonOpened 5 bytes: m_OpenKey i32), a component, appended after TrailFeature.
//   SL-SO2 a value survives save + reload byte for byte, the version byte first; so does OffSeasonRules.NeverOpened's int.MinValue; the
//          self-alias attribute is the stripped saved AQN.

using System;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class SeasonOpenedLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiSeasonOpened");
            if (!check(row != null, "SL-SO1", "SkiSeasonOpened row missing from SaveLayouts.All"))
                return;
            check(row.Short == "SeasonOpened" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 5 &&
                  row.Current.Appended == "m_OpenKey:i32", "SL-SO1", "SeasonOpened is one component layout of 5 bytes: m_OpenKey:i32");
            check(Array.IndexOf(SaveLayouts.All, row) > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailFeature"), "SL-SO1",
                  "SeasonOpened is not appended after TrailFeature");
            foreach (int key in new[] { 2026, 0, -3, int.MinValue })
            {
                var w = new ByteWriter();
                new SkiSeasonOpened(key).Serialize(w);
                var back = new SkiSeasonOpened();
                back.Deserialize(new ByteReader(w.Bytes));
                check(w.Bytes.Count == 5 && w.Bytes[0] == SkiSeasonOpened.CurrentVersion && back.m_OpenKey == key && back.m_Version == SkiSeasonOpened.CurrentVersion,
                      "SL-SO2", "the key " + key + " came back as " + back.m_OpenKey + " from " + w.Bytes.Count + " bytes");
            }
            object[] alias = typeof(SkiSeasonOpened).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiSeasonOpened, SkiResortMod", "SL-SO2",
                  "the self-alias is missing or not the stripped saved AQN");
            Program.Info("SL-SO SeasonOpened v" + row.Current.Number + " = " + row.Current.Bytes + " B");
        }
    }
}
