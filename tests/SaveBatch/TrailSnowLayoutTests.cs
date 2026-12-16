// SL-TS (1.1, T3): the per-segment trail snow row (row 19) and its spare rule (layout review P3). See the Program.cs header.
//   SL-TS1 the row is PLAN-1.1's v1 (TrailSnow 25 bytes per segment, exact fields and order), a buffer, right after TrailPoint, and no
//          dated release holds it (an older build skips it as unknown; it never sits in LayoutTests.Shipped before 1.1 ships).
//   SL-TS2 a segment with every field nonzero and every flag bit set survives save + reload byte for byte, the version byte first.
//   SL-TS3 the spare rule: WithFlags changes only its own bits; a touched segment keeps every other field across save + reload.
//   SL-TS4 a trail's buffer (120 segments, 1.2 km at 10 m) written as a save writes it: block size = 25 x segments, the reload gives the
//          same elements in the same order (the index is the arc position).

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class TrailSnowLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            s_Check = check;
            Row(root);
            Fields();
            Buffer();
        }

        private static void Row(string root)
        {
            SaveLayouts.Layout snow = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiTrailSnow");
            if (!C(snow != null, "SL-TS1", "SkiTrailSnow row missing from SaveLayouts.All"))
                return;
            C(snow.Short == "TrailSnow" && snow.Kind == SaveLayouts.KindBuffer && snow.Versions.Length == 1 && snow.Current.Bytes == 25 &&
              snow.Current.Appended == "m_DepthMm:i32 m_Wear:i32 m_GroomFrame:i32 m_IceFrame:i32 m_Flags:i32 m_Aux:i32",
              "SL-TS1", "TrailSnow is one IBufferElementData layout of 25 bytes with PLAN-1.1 row 19's fields in order");
            int p = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailPoint"), s = Array.IndexOf(SaveLayouts.All, snow);
            C(p >= 0 && s == p + 1, "SL-TS1", "TrailSnow appends right after TrailPoint");
            string path = System.IO.Path.Combine(root, "release", "CHANGELOG.md");
            if (System.IO.File.Exists(path))
            {
                string dated = null;
                foreach (string l in System.IO.File.ReadAllLines(path))
                {
                    if (l.StartsWith("## "))
                        dated = l.Contains("unreleased") || l.StartsWith("## 1.1.0 ") ? null : l; // 1.1.0 is the release that adds the row
                    else if (dated != null && l.Contains("Layout versions:"))
                        C(!l.Contains("TrailSnow"), "SL-TS1", "a dated release before 1.1.0 already names the trail snow row: " + dated);
                }
            }
            C(LayoutTests.Dated(root, "1.1.0") || !LayoutTests.Shipped.Any(x => x == "SkiTrailSnow"), "SL-TS1", "SkiTrailSnow is in LayoutTests.Shipped before 1.1.0 is dated in the changelog");
        }

        private static void Fields()
        {
            var src = new SkiTrailSnow
            {
                m_DepthMm = 1955, m_Wear = 731, m_GroomFrame = 123456789, m_IceFrame = -5, m_Flags = unchecked((int)0xFFFFFFFF), m_Aux = 0x12345,
                m_Version = SkiTrailSnow.CurrentVersion,
            };
            SkiTrailSnow back = RoundTrip(src, out int bytes, out byte first);
            C(bytes == 25 && first == SkiTrailSnow.CurrentVersion, "SL-TS2", "SkiTrailSnow wrote " + bytes + " bytes (version " + first + "), want 25 (1)");
            C(Same(back, src) && back.m_Version == SkiTrailSnow.CurrentVersion, "SL-TS2", "a SkiTrailSnow field did not come back after save + reload");
            SkiTrailSnow f = back.WithFlags(TrailSnowBits.Icy, 0);
            C(f.m_Flags == (src.m_Flags & ~TrailSnowBits.Icy) && Same(f.WithFlags(TrailSnowBits.Icy, TrailSnowBits.Icy), src), "SL-TS3",
              "WithFlags changed bits outside its mask or another field");
            SkiTrailSnow touched = RoundTrip(f, out _, out _);
            C(touched.m_DepthMm == src.m_DepthMm && touched.m_Wear == src.m_Wear && touched.m_GroomFrame == src.m_GroomFrame &&
              touched.m_IceFrame == src.m_IceFrame && touched.m_Aux == src.m_Aux && (touched.m_Flags | TrailSnowBits.Icy) == src.m_Flags,
              "SL-TS3", "a touched segment lost a field or an unknown flag bit across save + reload");
            SkiTrailSnow fresh = SkiTrailSnow.New(800);
            C(fresh.m_DepthMm == 800 && fresh.m_Flags == 0 && fresh.m_Wear == 0 && fresh.m_Version == SkiTrailSnow.CurrentVersion, "SL-TS3",
              "New makes a fresh segment with only the depth set");
            Program.Info("SL-TS TrailSnow v1 = 25 B per segment; spare bits kept across touch + reload");
        }

        private static void Buffer()
        {
            const int n = 120;
            var w = new ByteWriter();
            var src = new SkiTrailSnow[n];
            for (int i = 0; i < n; i++)
            {
                src[i] = new SkiTrailSnow { m_DepthMm = 10 * i, m_Wear = i, m_GroomFrame = 1000 + i, m_IceFrame = i % 3 == 0 ? 77 : 0, m_Flags = i & 15, m_Aux = -i, m_Version = 1 };
                src[i].Serialize(w);
            }
            C(w.Bytes.Count == 25 * n, "SL-TS4", "a 120-segment buffer wrote " + w.Bytes.Count + " bytes, want " + (25 * n));
            var r = new ByteReader(w.Bytes);
            bool same = true;
            for (int i = 0; i < n; i++)
            {
                var b = new SkiTrailSnow();
                b.Deserialize(r);
                same &= Same(b, src[i]);
            }
            C(same, "SL-TS4", "the reloaded buffer differs from the saved one (order or a field)");
        }

        /// <summary>TrailSnowRules.SegIcy, restated: SaveBatch links the saved type only, not the model.</summary>
        private static class TrailSnowBits
        {
            public const int Icy = 1 << 3;
        }

        private static bool Same(SkiTrailSnow a, SkiTrailSnow b) =>
            a.m_DepthMm == b.m_DepthMm && a.m_Wear == b.m_Wear && a.m_GroomFrame == b.m_GroomFrame && a.m_IceFrame == b.m_IceFrame &&
            a.m_Flags == b.m_Flags && a.m_Aux == b.m_Aux;

        private static SkiTrailSnow RoundTrip(SkiTrailSnow v, out int bytes, out byte first)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            first = bytes > 0 ? w.Bytes[0] : (byte)0;
            var back = new SkiTrailSnow();
            back.Deserialize(new ByteReader(w.Bytes));
            return back;
        }
    }
}
