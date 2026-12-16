// SL-TR (1.1, T2a): the trail rows and the spare rule (layout review P3). See the Program.cs header.
//   SL-TR1 the two rows are the layout review's v1 (Trail 31 bytes, TrailPoint 21 bytes per point, exact fields and order), they append
//          after the 1.0.4 rows (Trail right before TrailPoint), and no dated release holds them (an older build skips both as unknown).
//   SL-TR2 a value with every field nonzero, every flag bit set and both entities set survives save + reload byte for byte; so does a point.
//   SL-TR3 the spare rule: the touch helpers (WithFlags, WithPaid, WithKind, WithSource, WithPropSpacing (T339); point WithFlags, WithPlace, WithWidth) change only
//          their own field or bits; everything else comes back as read, also after a save + reload of the touched value.
//   SL-TR4 ten scripted trails (TrailRules.Line, 3-400 m wide) written as a save would write them: block sizes = 31 + 21 x points, a reload
//          gives the same shapes, m_Paid and fees; deleting three refunds exactly their m_Paid, and an undo of one charges that m_Paid back.
//   SL-TR5 the refund is m_Paid, never a fee recomputed from the shape (a rules sync or a balance change between draw and delete).
//   SL-TR6 (T2b) the merge-pass network: 6 trails, 3 junction points, one cat track (two-way), one pinned band. Saved and reloaded, the
//          junction census is the same, every snapped end still holds (HoldM), the kinds, flags and pin come back; a terraform brush (a
//          height bump under the junctions) changes the profiles only, never a saved byte or a junction; a node edit clears the pin.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Entities;
using Unity.Mathematics;

namespace SaveBatch
{
    public static class TrailLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            s_Check = check;
            Rows(root);
            Spares();
            TenTrails();
            Network();
        }

        private static void Rows(string root)
        {
            SaveLayouts.Layout trail = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiTrail");
            SaveLayouts.Layout point = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiTrailPoint");
            if (!C(trail != null && point != null, "SL-TR1", "SkiTrail and SkiTrailPoint rows missing from SaveLayouts.All"))
                return;
            C(trail.Short == "Trail" && trail.Kind == SaveLayouts.KindComponent && trail.Versions.Length == 1 && trail.Current.Bytes == 31 &&
              trail.Current.Appended == "m_Kind:u8 m_Rating:u8 m_Flags:i32 m_StepCm:i32 m_Source:entity m_Link:entity m_Paid:i32 m_Created:i32 m_Spare:i32",
              "SL-TR1", "Trail is one IComponentData layout of 31 bytes with the layout review's row 17 fields in order");
            C(point.Short == "TrailPoint" && point.Kind == SaveLayouts.KindBuffer && point.Versions.Length == 1 && point.Current.Bytes == 21 &&
              point.Current.Appended == "m_X:i32 m_Z:i32 m_Width:i32 m_Flags:i32 m_Aux:i32",
              "SL-TR1", "TrailPoint is one IBufferElementData layout of 21 bytes with row 18's fields in order (one width, W16)");
            int t = Array.IndexOf(SaveLayouts.All, trail), p = Array.IndexOf(SaveLayouts.All, point);
            int area = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiSeasonPassArea");
            C(area >= 0 && t > area && p == t + 1, "SL-TR1", "Trail appends after the 1.0.4 rows and TrailPoint follows it directly");
            string path = System.IO.Path.Combine(root, "release", "CHANGELOG.md");
            if (System.IO.File.Exists(path))
            {
                string dated = null;
                foreach (string l in System.IO.File.ReadAllLines(path))
                {
                    if (l.StartsWith("## "))
                        dated = l.Contains("unreleased") || l.StartsWith("## 1.1.0 ") ? null : l; // 1.1.0 is the release that adds the row
                    else if (dated != null && l.Contains("Layout versions:"))
                        C(!l.Contains(" Trail ") && !l.Contains("Trail 1"), "SL-TR1", "a dated release before 1.1.0 already names the trail rows: " + dated);
                }
            }
            C(LayoutTests.Dated(root, "1.1.0") || !LayoutTests.Shipped.Any(s => s.StartsWith("SkiTrail")), "SL-TR1", "the trail rows are in LayoutTests.Shipped before 1.1.0 is dated in the changelog");
        }

        private static void Spares()
        {
            var src = new SkiTrail
            {
                m_Kind = TrailRules.TrailGroomed,
                m_Rating = 3,
                m_Flags = unchecked((int)0xFFFFFFFF),
                m_StepCm = 1000,
                m_Source = new Entity { Index = 4242, Version = 1 },
                m_Link = new Entity { Index = 77, Version = 1 },
                m_Paid = 123450,
                m_Created = 4567,
                m_Spare = 0x5A5A1234,
                m_Version = SkiTrail.CurrentVersion,
            };
            SkiTrail back = RoundTrip(src, out int bytes);
            C(bytes == 31, "SL-TR2", "SkiTrail wrote " + bytes + " bytes, want 31");
            C(Same(back, src), "SL-TR2", "a SkiTrail field did not come back after save + reload");

            SkiTrail f = back.WithFlags(TrailRules.FlagClosed, 0);
            C(f.m_Flags == (src.m_Flags & ~TrailRules.FlagClosed) && Same(f.WithFlags(TrailRules.FlagClosed, TrailRules.FlagClosed), src), "SL-TR3",
              "WithFlags changed bits outside its mask or another field");
            SkiTrail paid = back.WithPaid(9);
            C(paid.m_Paid == 9 && Same(paid.WithPaid(src.m_Paid), src), "SL-TR3", "WithPaid changed another field");
            SkiTrail kind = back.WithKind(TrailRules.TrailNatural);
            C(kind.m_Kind == TrailRules.TrailNatural && Same(kind.WithKind(src.m_Kind), src), "SL-TR3", "WithKind changed another field");
            SkiTrail srcd = back.WithSource(Entity.Null);
            C(srcd.m_Source.Equals(Entity.Null) && Same(srcd.WithSource(src.m_Source), src), "SL-TR3", "WithSource changed another field");
            // T339: m_Spare bits 0-19 = the carried prop spacing (guns, lights); WithPropSpacing keeps bits 20-31 and every other field
            SkiTrail spaced = back.WithPropSpacing(80, 40);
            C(spaced.PropGunM == 80 && spaced.PropLightM == 40 && (spaced.m_Spare & ~0xFFFFF) == (src.m_Spare & ~0xFFFFF), "SL-TR3",
              $"WithPropSpacing(80, 40) read back {spaced.PropGunM} / {spaced.PropLightM} or touched the reserved bits 20-31");
            C(Same(spaced.WithPropSpacing(src.m_Spare & 0x3FF, (src.m_Spare >> 10) & 0x3FF), src), "SL-TR3", "WithPropSpacing changed another field");
            SkiTrail spacedBack = RoundTrip(spaced, out _);
            C(spacedBack.PropGunM == 80 && spacedBack.PropLightM == 40 && spacedBack.m_Spare == spaced.m_Spare, "SL-TR3",
              "the carried spacing did not survive save + reload");
            SkiTrail fresh = SkiTrail.New(TrailRules.TrailGroomed, 0, 1000, 0, 0);
            C(fresh.PropGunM == 0 && fresh.PropLightM == 0 && fresh.WithPropSpacing(5000, -3).PropGunM == SkiTrail.PropSpacingMaxM &&
              fresh.WithPropSpacing(5000, -3).PropLightM == 0, "SL-TR3", "a new trail carries no spacing, or WithPropSpacing does not clamp");
            SkiTrail touched = RoundTrip(f.WithPaid(5), out _);
            C(touched.m_Spare == src.m_Spare && touched.m_Link.Index == 77 && touched.m_Rating == 3 && touched.m_Created == 4567 &&
              (touched.m_Flags | TrailRules.FlagClosed) == src.m_Flags, "SL-TR3", "a touched trail lost a spare across save + reload");

            var pt = new SkiTrailPoint { m_X = -123456, m_Z = 987654, m_Width = 4000, m_Flags = unchecked((int)0xFFFFFFFF), m_Aux = 0x1234567, m_Version = 1 };
            SkiTrailPoint pb = RoundTrip(pt, out int pbytes);
            C(pbytes == 21, "SL-TR2", "SkiTrailPoint wrote " + pbytes + " bytes, want 21");
            C(Same(pb, pt), "SL-TR2", "a SkiTrailPoint field did not come back");
            SkiTrailPoint moved = RoundTrip(pb.WithPlace(1, 2).WithWidth(600).WithFlags(TrailRules.PointControl, 0), out _);
            C(moved.m_X == 1 && moved.m_Z == 2 && moved.m_Width == 600 && moved.m_Aux == pt.m_Aux &&
              moved.m_Flags == (pt.m_Flags & ~TrailRules.PointControl), "SL-TR3", "a point touch lost the spare or the unknown flag bits");
            Program.Info("SL-TR Trail v1 = 31 B, TrailPoint v1 = 21 B per point; spares kept across touch + reload");
        }

        private static void TenTrails()
        {
            // a deterministic resort of ten trails: lengths 60-1,500 m, widths 6-400 m, groomed / natural / snowmaking / lights
            var shapes = new List<TrailShape>();
            var trails = new List<SkiTrail>();
            long money = 1000000;
            for (int i = 0; i < 10; i++)
            {
                float len = 60f + i * 160f;
                float width = i == 0 ? 6f : i == 9 ? 400f : 12f + i * 9f;
                var a = new float2(100f * i, 50f * i);
                TrailShape s = TrailRules.Line(a, a + new float2(len * 0.6f, -len * 0.8f), width);
                byte kind = i % 3 == 2 ? TrailRules.TrailNatural : TrailRules.TrailGroomed;
                int flags = (i % 4 == 1 ? TrailRules.FlagSnowmaking : 0) | (i % 5 == 3 ? TrailRules.FlagLights : 0);
                int fee = TrailRules.Fee(kind, flags, TrailRules.AreaM2(s));
                C(fee > 0 && TrailRules.Refusal(s) == null, "SL-TR4", "trail " + i + " refused or free (fee " + fee + ")");
                money -= fee;
                shapes.Add(s);
                trails.Add(SkiTrail.New(kind, flags, TrailRules.DefaultStepCm, fee, 1000 + i));
            }
            // "save": every trail's component block and its point buffer
            var blocks = new List<List<byte>>();
            var pointBlocks = new List<List<byte>>();
            for (int i = 0; i < 10; i++)
            {
                var w = new ByteWriter();
                trails[i].Serialize(w);
                blocks.Add(w.Bytes);
                var pw = new ByteWriter();
                for (int k = 0; k < shapes[i].Count; k++)
                    SkiTrailPoint.New(TrailRules.ToCm(shapes[i].Pos[k].x), TrailRules.ToCm(shapes[i].Pos[k].y), TrailRules.ToCm(shapes[i].Width[k]),
                        shapes[i].Flags[k]).Serialize(pw);
                pointBlocks.Add(pw.Bytes);
                C(w.Bytes.Count == 31 && pw.Bytes.Count == 21 * shapes[i].Count, "SL-TR4", "trail " + i + " blocks " + w.Bytes.Count + " / " +
                  pw.Bytes.Count + " bytes, want 31 / " + 21 * shapes[i].Count);
            }
            // "load": read back, rebuild the shapes in meters, compare
            var loaded = new List<SkiTrail>();
            for (int i = 0; i < 10; i++)
            {
                var t = new SkiTrail();
                var r = new ByteReader(blocks[i]);
                t.Deserialize(r);
                loaded.Add(t);
                var pr = new ByteReader(pointBlocks[i]);
                var s = new TrailShape(shapes[i].Count);
                for (int k = 0; k < s.Count; k++)
                {
                    var p = new SkiTrailPoint();
                    p.Deserialize(pr);
                    s.Pos[k] = new float2(TrailRules.FromCm(p.m_X), TrailRules.FromCm(p.m_Z));
                    s.Width[k] = TrailRules.FromCm(p.m_Width);
                    s.Flags[k] = p.m_Flags;
                }
                C(pr.Pos == pointBlocks[i].Count, "SL-TR4", "trail " + i + " points read " + pr.Pos + " of " + pointBlocks[i].Count + " bytes");
                C(Same(t, trails[i]), "SL-TR4", "trail " + i + " SkiTrail differs after the reload");
                float da = Math.Abs(TrailRules.AreaM2(s) - TrailRules.AreaM2(shapes[i])) / Math.Max(1f, TrailRules.AreaM2(shapes[i]));
                C(da < 1e-4f && TrailRules.Fee(t.m_Kind, t.m_Flags, TrailRules.AreaM2(s)) == t.m_Paid, "SL-TR4",
                  "trail " + i + " reloaded shape changes its area (" + da + ") or its fee");
            }
            // delete 3 (refund m_Paid), undo 1 (charge it back)
            long before = money;
            int[] del = { 2, 5, 9 };
            long refunded = 0;
            foreach (int i in del)
                refunded += TrailRules.Refund(loaded[i].m_Paid);
            money += refunded;
            C(refunded == loaded[2].m_Paid + loaded[5].m_Paid + loaded[9].m_Paid && money == before + refunded, "SL-TR4", "the three refunds are not their m_Paid");
            int undo = loaded[5].m_Paid;
            C(TrailRules.CanPay(money, undo), "SL-TR4", "the undo of a delete cannot pay its refund back");
            money -= undo;
            long expected = 1000000;
            for (int i = 0; i < 10; i++)
                if (i != 2 && i != 9)
                    expected -= loaded[i].m_Paid;
            C(money == expected, "SL-TR4", "money after 10 builds, 3 deletes and 1 undo = " + money + ", want " + expected);
            Program.Info("SL-TR 10 trails saved and reloaded (" + shapes.Sum(x => x.Count) + " points), 3 deleted, 1 undone; money " + money);

            // SL-TR5: a rules sync between draw and delete changes the computed fee, not the refund
            SkiTrail old = loaded[4].WithPaid(loaded[4].m_Paid - 70);   // paid under an older fee table
            C(TrailRules.Refund(old.m_Paid) == loaded[4].m_Paid - 70, "SL-TR5", "the refund follows today's fee, not m_Paid");
            int charge = TrailRules.EditCharge(old.m_Paid, loaded[4].m_Paid, out int nowPaid);
            C(charge == 70 && nowPaid == loaded[4].m_Paid, "SL-TR5", "an edit after a fee change charges " + charge + ", want the delta 70");
        }

        /// <summary>The TrailBatch TB-22 network (kept in step by hand): 0 trunk, 1 chains from its end, 2 splits off at 200 m, 3 merges
        /// at 200 m, 4 ends at the trunk's end, 5 a cat track sharing 3's start.</summary>
        private static List<TrailShape> NetworkShapes() => new List<TrailShape>
        {
            TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 40f),
            TrailRules.Line(new float2(0f, 400f), new float2(0f, 700f), 40f),
            TrailRules.Line(new float2(0f, 200f), new float2(250f, 450f), 30f),
            TrailRules.Line(new float2(-300f, 100f), new float2(0f, 200f), 30f),
            TrailRules.Line(new float2(250f, 150f), new float2(0f, 400f), 30f),
            TrailRules.Line(new float2(-300f, 100f), new float2(-300f, 600f), 10f),
        };

        private static void Network()
        {
            List<TrailShape> shapes = NetworkShapes();
            var trails = new List<SkiTrail>();
            for (int i = 0; i < shapes.Count; i++)
            {
                byte kind = i == 5 ? TrailRules.TrailCatTrack : i == 2 ? TrailRules.TrailNatural : TrailRules.TrailGroomed;
                int flags = i == 5 ? TrailRules.FlagTwoWay : i == 1 ? TrailRules.FlagBandPinned | TrailRules.FlagLights : 0;
                SkiTrail t = SkiTrail.New(kind, flags, TrailRules.DefaultStepCm, TrailRules.Fee(kind, flags, TrailRules.AreaM2(shapes[i])), 2000 + i);
                if (i == 1)
                    t.m_Rating = (byte)SlopeBand.Black;   // the pinned band (W21): rating + bit 8
                trails.Add(t);
            }
            var before = new List<TrailJunction>();
            TrailEditRules.FindJunctions(shapes, before);
            C(TrailEditRules.JunctionPoints(before) == 3 && before.Count == 7, "SL-TR6",
              "the network has " + TrailEditRules.JunctionPoints(before) + " junction point(s) / " + before.Count + " junction(s), want 3 / 7");

            // save + reload (the SL-TR4 path)
            var loaded = new List<SkiTrail>();
            var back = new List<TrailShape>();
            for (int i = 0; i < shapes.Count; i++)
            {
                var w = new ByteWriter();
                trails[i].Serialize(w);
                var pw = new ByteWriter();
                for (int k = 0; k < shapes[i].Count; k++)
                    SkiTrailPoint.New(TrailRules.ToCm(shapes[i].Pos[k].x), TrailRules.ToCm(shapes[i].Pos[k].y), TrailRules.ToCm(shapes[i].Width[k]),
                        shapes[i].Flags[k]).Serialize(pw);
                var t = new SkiTrail();
                t.Deserialize(new ByteReader(w.Bytes));
                loaded.Add(t);
                var pr = new ByteReader(pw.Bytes);
                var s = new TrailShape(shapes[i].Count);
                for (int k = 0; k < s.Count; k++)
                {
                    var p = new SkiTrailPoint();
                    p.Deserialize(pr);
                    s.Pos[k] = new float2(TrailRules.FromCm(p.m_X), TrailRules.FromCm(p.m_Z));
                    s.Width[k] = TrailRules.FromCm(p.m_Width);
                    s.Flags[k] = p.m_Flags;
                }
                back.Add(s);
                C(Same(t, trails[i]), "SL-TR6", "trail " + i + " SkiTrail differs after the reload");
            }
            var after = new List<TrailJunction>();
            TrailEditRules.FindJunctions(back, after);
            bool same = after.Count == before.Count;
            for (int i = 0; same && i < after.Count; i++)
                same = after[i].Kind == before[i].Kind && after[i].From == before[i].From && after[i].To == before[i].To &&
                       math.distance(after[i].Pos, before[i].Pos) < 0.01f;
            C(same, "SL-TR6", "the junction census differs after save + reload (" + after.Count + " vs " + before.Count + ")");
            int held = 0;
            foreach (TrailJunction j in after)
            {
                TrailShape s = back[j.From];
                float2 end = j.FromStart ? s.Pos[0] : s.Pos[s.Count - 1];
                if (TrailEditRules.SnapToTrail(end, back, j.From, true).Snapped)
                    held++;
            }
            C(held == after.Count, "SL-TR6", held + " of " + after.Count + " junction ends still held (HoldM) after the reload");
            C(loaded[5].m_Kind == TrailRules.TrailCatTrack && (loaded[5].m_Flags & TrailRules.FlagTwoWay) != 0, "SL-TR6", "the cat track lost its kind or two-way bit");
            C(TrailEditRules.PinnedBand(loaded[1].m_Flags, loaded[1].m_Rating, out SlopeBand band) && band == SlopeBand.Black &&
              (loaded[1].m_Flags & TrailRules.FlagLights) != 0, "SL-TR6", "the pinned band or a neighbor bit did not come back");

            // a terraform brush: a 40 m bump under the 200 m junction. Trails save plan only, so nothing saved or junctioned moves.
            Func<float2, float> flat = p => 1000f - 0.3f * p.y;
            Func<float2, float> brushed = p => flat(p) + 40f * math.exp(-math.lengthsq(p - new float2(0f, 200f)) / (60f * 60f));
            TrailProfile p0 = TrailRules.Profile(back[0], flat), p1 = TrailRules.Profile(back[0], brushed);
            C(Math.Abs(p0.MaxGrade - p1.MaxGrade) > 0.05f, "SL-TR6", "the brush did not change the trunk profile (test fixture)");
            var afterBrush = new List<TrailJunction>();
            TrailEditRules.FindJunctions(back, afterBrush);
            C(afterBrush.Count == before.Count && TrailEditRules.JunctionPoints(afterBrush) == 3, "SL-TR6", "a height change moved a junction");

            // a node edit clears the pin (W21), and only the pin
            int k1 = TrailEditRules.Controls(back[1])[1];
            TrailShape moved = TrailEditRules.MoveNode(back[1], k1, back[1].Pos[k1] + new float2(15f, 0f), out _);
            SkiTrail edited = loaded[1].WithFlags(TrailRules.FlagBandPinned, 0);
            C(moved != null && TrailEditRules.ClearPin(loaded[1].m_Flags) == edited.m_Flags && !TrailEditRules.PinnedBand(edited.m_Flags, edited.m_Rating, out _) &&
              (edited.m_Flags & TrailRules.FlagLights) != 0, "SL-TR6", "a geometry edit kept the pin or lost another bit");
            Program.Info("SL-TR6 network of 6 trails: " + before.Count + " junctions at 3 points survive save + reload and a terraform brush; " +
                         "trunk steepest " + p0.MaxGrade.ToString("P0") + " -> " + p1.MaxGrade.ToString("P0") + " under the brush");
        }

        private static bool Same(SkiTrail a, SkiTrail b) =>
            a.m_Kind == b.m_Kind && a.m_Rating == b.m_Rating && a.m_Flags == b.m_Flags && a.m_StepCm == b.m_StepCm && a.m_Source.Index == b.m_Source.Index &&
            a.m_Link.Index == b.m_Link.Index && a.m_Paid == b.m_Paid && a.m_Created == b.m_Created && a.m_Spare == b.m_Spare;

        private static bool Same(SkiTrailPoint a, SkiTrailPoint b) =>
            a.m_X == b.m_X && a.m_Z == b.m_Z && a.m_Width == b.m_Width && a.m_Flags == b.m_Flags && a.m_Aux == b.m_Aux;

        private static SkiTrail RoundTrip(SkiTrail v, out int bytes)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            var back = new SkiTrail();
            back.Deserialize(new ByteReader(w.Bytes));
            return back;
        }

        private static SkiTrailPoint RoundTrip(SkiTrailPoint v, out int bytes)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            var back = new SkiTrailPoint();
            back.Deserialize(new ByteReader(w.Bytes));
            return back;
        }
    }
}
