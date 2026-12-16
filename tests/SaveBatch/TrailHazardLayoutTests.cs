// SL-HZ (1.1 T354a): the trail hazard row and its spare rule (layout review P3). See the Program.cs header.
//   SL-HZ1 the row is T354a's v1 (TrailHazard 37 bytes, exact fields and order: two spare i32 for T354b, critique L1), a component, appended right after Ability, and no dated
//          release holds it (an older build skips it as unknown: trails load open).
//   SL-HZ2 a value with every field nonzero survives save + reload byte for byte, the version byte first.
//   SL-HZ3 the spare rule: WithState writes only AvalancheRules.OwnMask bits (risk, control, rise today), m_UntilFrame and m_DayKey;
//          the debris fields, m_Spare, m_Spare2,
//          m_ArmFrame and every other flag bit stay as read, also across save + reload.
//   SL-HZ4 New: armed at the frame, nothing closed, no morning decision yet (DayKey int.MinValue).
//   SL-HZ6 (1.1 T354b, critique M3) TrailHazardEditRules: piece offsets along the spine; split then join gives the debris back exactly;
//          two spans merge (union, later until); an expired lower debris does not join; a reshape clips or clears with a reason; an undo
//          restores the snapshot's debris (set or cleared) unless a slide came after the snapshot.
//   SL-HZ5 (1.1 T354b) the slide writers keep the spare rule: WithSlideDecision writes only bit 4 and m_Spare; WithDebris only bit 1 and
//          the three debris fields; WithoutDebris clears exactly those; ForPiece (a split's or a cut's piece, fix-check L2) shifts and
//          clips the span and keeps every other field, a piece the debris does not reach has none. Also across save + reload.

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class TrailHazardLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            s_Check = check;
            Row(root);
            Fields();
            Spare();
            Fresh();
            SlideWriters();
            EditRules();
        }

        private static TrailShape Line(params float[] z)
        {
            var s = new TrailShape(z.Length);
            for (int i = 0; i < z.Length; i++)
            {
                s.Pos[i] = new Unity.Mathematics.float2(0f, z[i]);
                s.Width[i] = 20f;
            }
            return s;
        }

        private static void EditRules()
        {
            TrailShape whole = Line(0f, 100f, 200f), head = Line(0f, 100f), tail = Line(100f, 200f);
            C(TrailHazardEditRules.LengthCm(whole) == 20000 && TrailHazardEditRules.OffsetCm(whole, 1) == 10000 &&
              TrailHazardEditRules.OffsetCm(whole, 9) == 20000 && TrailHazardEditRules.OffsetCm(null, 1) == 0, "SL-HZ6", "spine offsets in cm");
            SkiTrailHazard src = Full();
            src.m_Flags &= ~AvalancheRules.FlagDebris;
            SkiTrailHazard buried = src.WithDebris(15000, 19000, 5000);
            const uint now = 1000;
            // split above the debris: the head has none, the tail carries it
            SkiTrailHazard h = TrailHazardEditRules.Piece(buried, 0, head), t = TrailHazardEditRules.Piece(buried, TrailHazardEditRules.OffsetCm(whole, 1), tail);
            C(!TrailHazardEditRules.Lies(h, now) && TrailHazardEditRules.Lies(t, now) && t.m_DebrisFromCm == 5000 && t.m_DebrisToCm == 9000,
              "SL-HZ6", "the split pieces' debris");
            // join them back: the debris is where it was (critique M3 hole 1)
            TrailShape j = TrailEditRules.Join(head, tail);
            C(j != null, "SL-HZ6", "setup: the pieces do not join");
            if (j != null)
            {
                SkiTrailHazard back = TrailHazardEditRules.Joined(h, true, t, TrailHazardEditRules.JoinOffsetCm(j, head.Count), now);
                C(TrailHazardEditRules.Lies(back, now) && back.m_DebrisFromCm == 15000 && back.m_DebrisToCm == 19000 && back.m_DebrisUntilFrame == 5000 &&
                  back.m_ArmFrame == h.m_ArmFrame && back.m_Spare == h.m_Spare, "SL-HZ6", "split then join lost or moved the debris (hole 1)");
            }
            // two spans: union, the later until
            SkiTrailHazard a = src.WithDebris(1000, 3000, 4000), b = src.WithDebris(0, 2000, 6000);
            SkiTrailHazard u = TrailHazardEditRules.Joined(a, true, b, 10000, now);
            C(u.m_DebrisFromCm == 1000 && u.m_DebrisToCm == 12000 && u.m_DebrisUntilFrame == 6000, "SL-HZ6", "two spans do not merge to the union");
            C(Same(TrailHazardEditRules.Joined(a, true, src.WithDebris(0, 2000, 900), 10000, now), a) &&
              Same(TrailHazardEditRules.Joined(a, false, b, 10000, now), a), "SL-HZ6", "an expired or absent lower debris changed the join");
            // reshape (critique M3 hole 2)
            SkiTrailHazard r = TrailHazardEditRules.Reshaped(buried, Line(0f, 170f), out string what);
            C(r.m_DebrisToCm == 17000 && what != null && what.Contains("clipped"), "SL-HZ6", "a shorter reshape does not clip with a reason");
            r = TrailHazardEditRules.Reshaped(buried, Line(0f, 120f), out what);
            C(!TrailHazardEditRules.Lies(r, now) && what != null && what.Contains("cleared"), "SL-HZ6", "a reshape above the debris does not clear it");
            r = TrailHazardEditRules.Reshaped(buried, Line(0f, 250f), out what);
            C(Same(r, buried) && what == null, "SL-HZ6", "a longer reshape changed the debris");
            TrailHazardEditRules.Reshaped(src, Line(0f, 50f), out what);
            C(what == null, "SL-HZ6", "a reshape without debris logs a change");
            // undo
            SkiTrailHazard undone = TrailHazardEditRules.Restored(h, buried, false, now);
            C(TrailHazardEditRules.Lies(undone, now) && undone.m_DebrisFromCm == 15000 && undone.m_DebrisToCm == 19000 && undone.m_DebrisUntilFrame == 5000 &&
              undone.m_ArmFrame == h.m_ArmFrame, "SL-HZ6", "an undone split does not give the head its debris back");
            SkiTrailHazard joinedA = TrailHazardEditRules.Joined(src, true, t, 10000, now);
            C(!TrailHazardEditRules.Lies(TrailHazardEditRules.Restored(joinedA, src, false, now), now), "SL-HZ6",
              "an undone join keeps the lower trail's debris on the upper one");
            SkiTrailHazard newer = src.WithDebris(0, 100, 9000);
            C(Same(TrailHazardEditRules.Restored(newer, src, true, now), newer), "SL-HZ6", "an undo removed the debris of a slide after the edit");
            C(!TrailHazardEditRules.Lies(TrailHazardEditRules.Restored(src, src.WithDebris(0, 100, 900), false, now), now), "SL-HZ6",
              "an undo restored an expired debris");
            // fix check N2: an undo keeps a slide that hit any piece after the snapshot
            C(TrailHazardEditRules.OffsetOfCm(whole, new Unity.Mathematics.float2(0f, 100f)) == 10000 &&
              TrailHazardEditRules.OffsetOfCm(whole, new Unity.Mathematics.float2(5f, 150f)) == 15000 &&
              TrailHazardEditRules.OffsetOfCm(whole, new Unity.Mathematics.float2(0f, -50f)) == 0 &&
              TrailHazardEditRules.OffsetOfCm(null, default) == 0, "SL-HZ6", "a point's place along the spine");
            SkiTrailHazard tailSlid = TrailHazardEditRules.Piece(src, 10000, tail).WithDebris(2000, 6000, 9000);
            SkiTrailHazard w1 = TrailHazardEditRules.UndoneWhole(h, src, now, 20000, new[] { h, tailSlid }, new[] { 0, 10000 });
            C(TrailHazardEditRules.Lies(w1, now) && w1.m_DebrisFromCm == 12000 && w1.m_DebrisToCm == 16000 && w1.m_DebrisUntilFrame == 9000 &&
              w1.m_ArmFrame == h.m_ArmFrame, "SL-HZ6", "an undone split dropped a slide on the lower piece");
            SkiTrailHazard headSlid = h.WithDebris(1000, 3000, 9000);
            SkiTrailHazard w2 = TrailHazardEditRules.UndoneWhole(headSlid, buried, now, 20000, new[] { headSlid, t }, new[] { 0, 10000 });
            C(TrailHazardEditRules.Lies(w2, now) && w2.m_DebrisFromCm == 1000 && w2.m_DebrisToCm == 19000 && w2.m_DebrisUntilFrame == 9000,
              "SL-HZ6", "an undone split lost the old debris or the new slide on the head (hull, later until)");
            SkiTrailHazard keptTail = src.WithDebris(0, 2000, 9000);   // a cut that kept the lower part: it starts 100 m down the old spine
            SkiTrailHazard w3 = TrailHazardEditRules.UndoneWhole(keptTail, src, now, 20000, new[] { keptTail },
                new[] { TrailHazardEditRules.OffsetOfCm(whole, new Unity.Mathematics.float2(0f, 100f)) });
            C(TrailHazardEditRules.Lies(w3, now) && w3.m_DebrisFromCm == 10000 && w3.m_DebrisToCm == 12000, "SL-HZ6",
              "an undone cut did not move the kept lower part's debris into the old spine");
            SkiTrailHazard joinedSlid = src.WithDebris(8000, 16000, 9000);   // the joined trail (0-200 m) slid across the joint
            SkiTrailHazard up = TrailHazardEditRules.UndoneWhole(joinedSlid, src, now, 10000, new[] { joinedSlid }, new[] { 0 });
            SkiTrailHazard low = TrailHazardEditRules.UndonePiece(src, joinedSlid,
                TrailHazardEditRules.OffsetOfCm(j, new Unity.Mathematics.float2(0f, 100f)), 10000, now);
            C(TrailHazardEditRules.Lies(up, now) && up.m_DebrisFromCm == 8000 && up.m_DebrisToCm == 10000 &&
              TrailHazardEditRules.Lies(low, now) && low.m_DebrisFromCm == 0 && low.m_DebrisToCm == 6000 && low.m_DebrisUntilFrame == 9000,
              "SL-HZ6", "an undone join did not split the joined slide's debris between the two trails");
            C(Same(TrailHazardEditRules.UndonePiece(src, src.WithDebris(8000, 16000, 900), 10000, 10000, now), src) &&
              Same(TrailHazardEditRules.UndonePiece(src, src.WithDebris(0, 5000, 9000), 10000, 10000, now), src), "SL-HZ6",
              "an expired or out-of-reach joined debris reached the re-created lower trail");
            Program.Info("SL-HZ6 trail edits: split, join, reshape and undo keep or clip the debris span; an undo keeps a later slide on any piece");
        }

        private static void SlideWriters()
        {
            SkiTrailHazard src = Full();
            src.m_Flags = unchecked((int)0xFFFFFFFF) & ~(AvalancheRules.FlagDebris | AvalancheRules.FlagSlideRolled);
            SkiTrailHazard d = src.WithSlideDecision(4711);
            C(d.SlideDecidedOn(4711) && !d.SlideDecidedOn(4712) && !src.SlideDecidedOn(src.m_Spare) &&
              d.m_Flags == (src.m_Flags | AvalancheRules.FlagSlideRolled) && Same(Without(d, spare: true), Without(src, spare: true)), "SL-HZ5",
              "WithSlideDecision wrote more than bit 4 and m_Spare (or the decision does not read)");
            SkiTrailHazard b = RoundTrip(d, out _, out _);
            C(Same(b, d) && b.SlideDecidedOn(4711), "SL-HZ5", "the day's slide decision did not come back after save + reload");
            SkiTrailHazard w = d.WithDebris(1000, 25000, 777);
            C((w.m_Flags & AvalancheRules.FlagDebris) != 0 && w.m_DebrisFromCm == 1000 && w.m_DebrisToCm == 25000 && w.m_DebrisUntilFrame == 777 &&
              w.m_Flags == (d.m_Flags | AvalancheRules.FlagDebris) && w.m_ArmFrame == d.m_ArmFrame && w.m_UntilFrame == d.m_UntilFrame &&
              w.m_DayKey == d.m_DayKey && w.m_Spare == d.m_Spare && w.m_Spare2 == d.m_Spare2, "SL-HZ5", "WithDebris wrote more than its fields");
            SkiTrailHazard c = RoundTrip(w, out _, out _).WithoutDebris();
            C((c.m_Flags & AvalancheRules.FlagDebris) == 0 && c.m_DebrisFromCm == 0 && c.m_DebrisToCm == 0 && c.m_DebrisUntilFrame == 0 &&
              c.m_Flags == d.m_Flags && c.m_ArmFrame == d.m_ArmFrame && c.m_Spare == d.m_Spare && c.m_Spare2 == d.m_Spare2 && c.SlideDecidedOn(4711),
              "SL-HZ5", "WithoutDebris cleared more or less than the debris");
            // ForPiece: debris 10..250 m on a 300 m trail
            SkiTrailHazard lower = w.ForPiece(20000, 10000);   // the piece 200..300 m: debris 0..50 m of it
            C(lower.m_DebrisFromCm == 0 && lower.m_DebrisToCm == 5000 && lower.m_DebrisUntilFrame == 777 && lower.m_ArmFrame == w.m_ArmFrame &&
              lower.m_UntilFrame == w.m_UntilFrame && lower.m_Flags == w.m_Flags && lower.m_Spare == w.m_Spare, "SL-HZ5",
              "ForPiece did not shift and clip the span into the lower piece (or changed another field)");
            SkiTrailHazard head = w.ForPiece(0, 5000);           // the piece 0..50 m: debris 10..50 m
            C(head.m_DebrisFromCm == 1000 && head.m_DebrisToCm == 5000 && (head.m_Flags & AvalancheRules.FlagDebris) != 0, "SL-HZ5",
              "ForPiece did not clip the span at the upper piece's end");
            SkiTrailHazard clear = w.ForPiece(26000, 4000);      // the piece 260..300 m: the debris ends at 250 m
            C((clear.m_Flags & AvalancheRules.FlagDebris) == 0 && clear.m_DebrisUntilFrame == 0 && clear.m_ArmFrame == w.m_ArmFrame &&
              clear.SlideDecidedOn(4711), "SL-HZ5", "a piece below the debris kept debris (or lost its other state)");
            C(Same(d.ForPiece(12345, 100), d), "SL-HZ5", "ForPiece changed a trail without debris");
            Program.Info("SL-HZ5 slide writers: decision, debris, clear and ForPiece keep every other field");
        }

        private static SkiTrailHazard Without(SkiTrailHazard v, bool spare)
        {
            v.m_Flags &= ~AvalancheRules.FlagSlideRolled;
            if (spare)
                v.m_Spare = 0;
            return v;
        }

        private static void Row(string root)
        {
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiTrailHazard");
            if (!C(row != null, "SL-HZ1", "SkiTrailHazard row missing from SaveLayouts.All"))
                return;
            C(row.Short == "TrailHazard" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 37 &&
              row.Current.Appended == "m_Flags:i32 m_ArmFrame:i32 m_UntilFrame:i32 m_DayKey:i32 m_DebrisFromCm:i32 m_DebrisToCm:i32 m_DebrisUntilFrame:i32 m_Spare:i32 m_Spare2:i32",
              "SL-HZ1", "TrailHazard is one component layout of 37 bytes with T354a's fields in order");
            int a = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiAbility"), h = Array.IndexOf(SaveLayouts.All, row);
            C(a >= 0 && h == a + 1, "SL-HZ1", "TrailHazard appends right after Ability");
            string path = System.IO.Path.Combine(root, "release", "CHANGELOG.md");
            if (System.IO.File.Exists(path))
            {
                string dated = null;
                foreach (string l in System.IO.File.ReadAllLines(path))
                {
                    if (l.StartsWith("## "))
                        dated = l.Contains("unreleased") || l.StartsWith("## 1.1.0 ") ? null : l; // 1.1.0 is the release that adds the row
                    else if (dated != null && l.Contains("Layout versions:"))
                        C(!l.Contains("TrailHazard"), "SL-HZ1", "a dated release before 1.1.0 already names the trail hazard row: " + dated);
                }
            }
            C(LayoutTests.Dated(root, "1.1.0") || !LayoutTests.Shipped.Any(x => x == "SkiTrailHazard"), "SL-HZ1", "SkiTrailHazard is in LayoutTests.Shipped before 1.1.0 is dated in the changelog");
        }

        private static SkiTrailHazard Full() => new SkiTrailHazard
        {
            m_Flags = unchecked((int)0xFFFFFFFF), m_ArmFrame = -123456789, m_UntilFrame = 987654321, m_DayKey = 2026 * 12 + 7,
            m_DebrisFromCm = 1234, m_DebrisToCm = 56789, m_DebrisUntilFrame = int.MaxValue - 3, m_Spare = 0x5A5A5A5A,
            m_Spare2 = unchecked((int)0xA5A5A5A5),
            m_Version = SkiTrailHazard.CurrentVersion,
        };

        private static void Fields()
        {
            SkiTrailHazard src = Full();
            SkiTrailHazard back = RoundTrip(src, out int bytes, out byte first);
            C(bytes == 37 && first == SkiTrailHazard.CurrentVersion, "SL-HZ2",
              "SkiTrailHazard wrote " + bytes + " bytes (version " + first + "), want 37 (1)");
            C(Same(back, src) && back.m_Version == SkiTrailHazard.CurrentVersion, "SL-HZ2", "a SkiTrailHazard field did not come back after save + reload");
        }

        private static void Spare()
        {
            SkiTrailHazard src = Full();
            // Step's view: risk off, control off (the own bits cleared), a new until and day; it also carries other values in its
            // non-own fields, which WithState must ignore
            var s = new HazardState { Flags = 0, ArmFrame = 1, UntilFrame = 4242, DayKey = 99, DebrisUntilFrame = 7 };
            SkiTrailHazard w = src.WithState(s);
            C(w.m_Flags == (src.m_Flags & ~AvalancheRules.OwnMask) && w.m_UntilFrame == 4242 && w.m_DayKey == 99, "SL-HZ3",
              "WithState did not write its own bits, until and day");
            C(w.m_ArmFrame == src.m_ArmFrame && w.m_DebrisFromCm == src.m_DebrisFromCm && w.m_DebrisToCm == src.m_DebrisToCm &&
              w.m_DebrisUntilFrame == src.m_DebrisUntilFrame && w.m_Spare == src.m_Spare && w.m_Spare2 == src.m_Spare2 && (w.m_Flags & AvalancheRules.FlagDebris) != 0,
              "SL-HZ3", "WithState changed a field it does not own (arm, debris, spare, a foreign flag bit)");
            SkiTrailHazard touched = RoundTrip(w, out _, out _);
            C(Same(touched, w), "SL-HZ3", "a touched value lost a field or an unknown flag bit across save + reload");
            SkiTrailHazard again = touched.WithState(new HazardState { Flags = AvalancheRules.OwnMask, UntilFrame = src.m_UntilFrame, DayKey = src.m_DayKey });
            C(Same(again, src), "SL-HZ3", "WithState back to the own values does not restore the original");
            C(AvalancheRules.OwnMask == (AvalancheRules.FlagRiskClosed | AvalancheRules.FlagControlToday | AvalancheRules.FlagRiseToday) &&
              (AvalancheRules.OwnMask & AvalancheRules.FlagDebris) == 0,
              "SL-HZ3", "OwnMask must be risk + control + rise today only (debris is T354b's)");
            HazardState view = src.State;
            C(view.Flags == src.m_Flags && view.ArmFrame == src.m_ArmFrame && view.UntilFrame == src.m_UntilFrame && view.DayKey == src.m_DayKey &&
              view.DebrisUntilFrame == src.m_DebrisUntilFrame, "SL-HZ3", "State does not mirror the saved fields");
            Program.Info("SL-HZ TrailHazard v1 = 37 B; WithState keeps arm, debris, both spares and foreign bits across touch + reload");
        }

        private static void Fresh()
        {
            SkiTrailHazard n = SkiTrailHazard.New(555);
            C(n.m_ArmFrame == 555 && n.m_Flags == 0 && n.m_UntilFrame == 0 && n.m_DayKey == int.MinValue && n.m_Spare == 0 && n.m_Spare2 == 0 &&
              n.m_DebrisUntilFrame == 0 && n.m_Version == SkiTrailHazard.CurrentVersion, "SL-HZ4", "New is not armed-only");
        }

        private static bool Same(SkiTrailHazard a, SkiTrailHazard b) =>
            a.m_Flags == b.m_Flags && a.m_ArmFrame == b.m_ArmFrame && a.m_UntilFrame == b.m_UntilFrame && a.m_DayKey == b.m_DayKey &&
            a.m_DebrisFromCm == b.m_DebrisFromCm && a.m_DebrisToCm == b.m_DebrisToCm && a.m_DebrisUntilFrame == b.m_DebrisUntilFrame &&
            a.m_Spare == b.m_Spare && a.m_Spare2 == b.m_Spare2;

        private static SkiTrailHazard RoundTrip(SkiTrailHazard v, out int bytes, out byte first)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            first = bytes > 0 ? w.Bytes[0] : (byte)0;
            var back = new SkiTrailHazard();
            back.Deserialize(new ByteReader(w.Bytes));
            return back;
        }
    }
}
