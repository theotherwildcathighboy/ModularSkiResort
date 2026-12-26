// SL-AK: an avalanche cannon's shots in one season, on the building (SkiAvalancheCannon).
//   SL-AK1 the row is one v1 component of 13 bytes, after Setting.
//   SL-AK2 every value survives save + reload, the version byte first; a new season starts at zero shots; a shot keeps the spare; the self-alias is the
//          stripped saved AQN.

using System;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class CannonLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiAvalancheCannon");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiSetting"), "SL-AK1", "SkiAvalancheCannon is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "AvalancheCannon" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 13 &&
                  row.Current.Appended == "m_SeasonKey:i32 m_Shots:i32 m_Spare:i32", "SL-AK1", "SkiAvalancheCannon is not one component layout of 13 bytes");
            foreach (int shots in new[] { 0, 1, 250, int.MaxValue })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    var cannon = new SkiAvalancheCannon(20281, shots) { m_Spare = spare };   // SPARE-OK: test
                    var w = new ByteWriter();
                    cannon.Serialize(w);
                    var back = new SkiAvalancheCannon();   // SPARE-OK: test
                    back.Deserialize(new ByteReader(w.Bytes));
                    check(w.Bytes.Count == 13 && w.Bytes[0] == SkiAvalancheCannon.CurrentVersion && back.m_SeasonKey == 20281 && back.m_Shots == shots && back.m_Spare == spare,
                          "SL-AK2", shots + " shots with spare " + spare + " did not come back");
                    check(back.ShotsIn(20281) == shots && back.ShotsIn(20282) == 0, "SL-AK2", "the shots of another season count");
                    SkiAvalancheCannon next = back.WithShots(20282, 2);
                    check(next.m_SeasonKey == 20282 && next.m_Shots == 2 && next.m_Spare == spare && next.WithShots(20282, 1).m_Shots == 3, "SL-AK2",
                          "a new season does not start at zero, or a shot lost the spare");
                }
            object[] alias = typeof(SkiAvalancheCannon).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiAvalancheCannon, SkiResortMod", "SL-AK2",
                  "the self-alias is missing or not the stripped saved AQN");
            Program.Info("SL-AK AvalancheCannon v1 = 13 B");
        }
    }
}
