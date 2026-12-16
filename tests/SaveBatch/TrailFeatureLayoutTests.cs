// SL-TF (1.1 T355c): a park trail's saved features, a buffer on the trail entity, and the spare rule (layout review P3). See the Program.cs header.
//   SL-TF1 the row is v1 (TrailFeature 23 bytes: m_X i32, m_Z i32, m_Kind u8, m_Size u8, m_Flags i32, m_Paid i32, m_Aux i32), a buffer,
//          appended after TrailNumber, and no dated release holds it (an older build skips it as unknown).
//   SL-TF2 a value with every field nonzero survives save + reload byte for byte, the version byte first; the self-alias attribute is the
//          stripped saved AQN.
//   SL-TF3 the spare rule: WithPlace changes only the position; kind, size, flags (unknown bits too), paid, aux and version stay as read,
//          also across save + reload. An unknown kind survives as read.
//   SL-TF4 New writes a zero aux and the current version.
//   SL-TF5 a DORMANT layout (critique v1 M4: Terrain park Off, or the trail gone natural) round-trips: the trail without FlagPark, its
//          m_Paid still holding the features' money, and the feature list as written, so On brings back exactly what was built.

using System;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class TrailFeatureLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            s_Check = check;
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiTrailFeature");
            if (!C(row != null, "SL-TF1", "SkiTrailFeature row missing from SaveLayouts.All"))
                return;
            C(row.Short == "TrailFeature" && row.Kind == SaveLayouts.KindBuffer && row.Versions.Length == 1 && row.Current.Bytes == 23 &&
              row.Current.Appended == "m_X:i32 m_Z:i32 m_Kind:u8 m_Size:u8 m_Flags:i32 m_Paid:i32 m_Aux:i32", "SL-TF1",
              "TrailFeature is one buffer layout of 23 bytes: m_X:i32 m_Z:i32 m_Kind:u8 m_Size:u8 m_Flags:i32 m_Paid:i32 m_Aux:i32");
            int n = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailNumber"), f = Array.IndexOf(SaveLayouts.All, row);
            C(n >= 0 && f > n, "SL-TF1", "TrailFeature appends after TrailNumber");
            string path = System.IO.Path.Combine(root, "release", "CHANGELOG.md");
            if (System.IO.File.Exists(path))
            {
                string dated = null;
                foreach (string l in System.IO.File.ReadAllLines(path))
                {
                    if (l.StartsWith("## "))
                        dated = l.Contains("unreleased") || l.StartsWith("## 1.1.0 ") ? null : l; // 1.1.0 is the release that adds the row
                    else if (dated != null && l.Contains("Layout versions:"))
                        C(!l.Contains("TrailFeature"), "SL-TF1", "a dated release before 1.1.0 already names the trail feature row: " + dated);
                }
            }
            C(LayoutTests.Dated(root, "1.1.0") || !LayoutTests.Shipped.Any(s => s.StartsWith("SkiTrailFeature")), "SL-TF1", "the trail feature row is in LayoutTests.Shipped before 1.1.0 is dated in the changelog");

            var src = new SkiTrailFeature
            {
                m_X = -123456, m_Z = 7654321, m_Kind = 7, m_Size = 2, m_Flags = 0x40000003, m_Paid = 40000, m_Aux = 0x5A5A1234,
                m_Version = SkiTrailFeature.CurrentVersion,
            };
            var w = new ByteWriter();
            src.Serialize(w);
            C(w.Bytes.Count == 23 && w.Bytes[0] == SkiTrailFeature.CurrentVersion, "SL-TF2",
              "SkiTrailFeature wrote " + w.Bytes.Count + " bytes (version byte first), want 23");
            SkiTrailFeature back = RoundTrip(src);
            C(Same(back, src), "SL-TF2", "a field did not come back after save + reload");
            object[] alias = typeof(SkiTrailFeature).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            C(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiTrailFeature, SkiResortMod", "SL-TF2",
              "the self-alias is missing or not the stripped saved AQN");

            SkiTrailFeature moved = back.WithPlace(500, -600);
            C(moved.m_X == 500 && moved.m_Z == -600 && moved.m_Kind == src.m_Kind && moved.m_Size == src.m_Size && moved.m_Flags == src.m_Flags &&
              moved.m_Paid == src.m_Paid && moved.m_Aux == src.m_Aux && moved.m_Version == src.m_Version, "SL-TF3",
              "WithPlace changed more than the position");
            SkiTrailFeature again = RoundTrip(moved);
            C(again.m_X == 500 && again.m_Z == -600 && again.m_Aux == src.m_Aux && again.m_Flags == src.m_Flags, "SL-TF3",
              "the moved feature lost its aux or flags across save + reload");
            SkiTrailFeature unknown = RoundTrip(SkiTrailFeature.New(1, 2, 200, 9, 0, 0));
            C(unknown.m_Kind == 200 && unknown.m_Size == 9, "SL-TF3", "an unknown kind or size did not survive save + reload as read");

            SkiTrailFeature fresh = SkiTrailFeature.New(10, 20, 1, 0, 1, 2500);
            C(fresh.m_Aux == 0 && fresh.m_Version == SkiTrailFeature.CurrentVersion && fresh.m_Paid == 2500 && fresh.m_Flags == 1, "SL-TF4",
              "New wrote a nonzero aux or not the current version");
            // SL-TF5: a dormant layout (flag off, features kept, money kept)
            SkiTrailFeature[] layout = { SkiTrailFeature.New(1000, -2000, 1, 1, 0, 6000), SkiTrailFeature.New(1500, -9000, 2, 0, 1, 3500),
                SkiTrailFeature.New(2000, -16000, 6, 0, 0, 40000) };
            int featPaid = layout.Sum(x => x.m_Paid);
            foreach (byte kind in new[] { TrailRules.TrailGroomed, TrailRules.TrailNatural })
            {
                var dormant = new SkiTrail
                {
                    m_Kind = kind, m_Flags = TrailRules.FlagOpen | TrailRules.FlagSnowmaking, m_StepCm = 1000, m_Paid = 90000 + featPaid,
                    m_Version = SkiTrail.CurrentVersion,
                };
                var tw = new ByteWriter();
                dormant.Serialize(tw);
                var tb = new SkiTrail();
                tb.Deserialize(new ByteReader(tw.Bytes));
                SkiTrailFeature[] lb = layout.Select(RoundTrip).ToArray();
                C(tb.m_Kind == kind && (tb.m_Flags & TrailRules.FlagPark) == 0 && tb.m_Paid == 90000 + featPaid, "SL-TF5",
                  $"a dormant trail (kind {kind}) did not come back without FlagPark and with the features' money in m_Paid");
                C(lb.Length == layout.Length && lb.Zip(layout, Same).All(x => x), "SL-TF5", $"a dormant layout (kind {kind}) changed across save + reload");
                C(lb.Sum(x => x.m_Paid) == featPaid, "SL-TF5", "the dormant features' paid sum changed across save + reload");
            }
            Program.Info("SL-TF TrailFeature v" + row.Current.Number + " = " + row.Current.Bytes + " B; every field and the spare kept across reload");
        }

        private static bool Same(SkiTrailFeature a, SkiTrailFeature b) =>
            a.m_X == b.m_X && a.m_Z == b.m_Z && a.m_Kind == b.m_Kind && a.m_Size == b.m_Size && a.m_Flags == b.m_Flags && a.m_Paid == b.m_Paid &&
            a.m_Aux == b.m_Aux && a.m_Version == b.m_Version;

        private static SkiTrailFeature RoundTrip(SkiTrailFeature v)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            var r = new ByteReader(w.Bytes);
            var back = new SkiTrailFeature();
            back.Deserialize(r);
            return back;
        }
    }
}
