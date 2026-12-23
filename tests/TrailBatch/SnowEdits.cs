// Undo of trail edits and the snow of the pieces (TrailSnowRules.Carve / Rebuild), on the shapes the edits make (TrailEditRules). The
// ECS half (TrailSystem, TrailSnowSystem.SnowPartOf / Relay) needs a Unity world and cannot run here.
//   TB-S13a  equal grids: every field comes back as it was, unknown bits too
//   TB-S13b  split at a quarter: each piece keeps the snow of its place, the volume stays; undo gives the trail back
//   TB-S13c  cut out of the middle: the two ends keep their own snow; undo gives the whole trail back
//   TB-S13d  join of two trails with different snow: nothing stretched; undo gives each its own back
//   TB-S13e  join with a trail that has no buffer: that part is bare
//   TB-S13f  join picked the other way round: the parts follow the joined order

using System;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>A straight trail along +z from <paramref name="z0"/>, a control node every 50 m.</summary>
        private static TrailShape EditShape(float z0, float lengthM)
        {
            int n = (int)math.round(lengthM / 50f) + 1;
            var s = new TrailShape(n);
            for (int i = 0; i < n; i++)
            {
                s.Pos[i] = new float2(0f, z0 + i * 50f);
                s.Width[i] = 30f;
                s.Flags[i] = TrailRules.PointControl;
            }
            return s;
        }

        /// <summary>The snow of a trail with its own values per segment: depth <paramref name="mm"/> + <paramref name="step"/> each.</summary>
        private static TrailSnowPart EditPart(TrailShape s, int mm, int step, int stamp)
        {
            float len = TrailRules.LengthM(s);
            int n = TrailSnowRules.SegmentCount(len, TrailRules.DefaultStepCm);
            var live = new TrailSnowModel(n) { NaturalKnown = true };
            var snow = new SkiTrailSnow[n];
            for (int i = 0; i < n; i++)
            {
                live.Natural[i] = live.RawNatural[i] = 0.001f * (mm + step * i);
                snow[i] = new SkiTrailSnow
                {
                    m_DepthMm = mm + step * i, m_Wear = i, m_GroomFrame = stamp + i, m_IceFrame = i % 4, m_Flags = 1 << 20, m_Aux = i,
                    m_Version = SkiTrailSnow.CurrentVersion,
                };
            }
            return new TrailSnowPart { Snow = snow, LengthM = len, Live = live };
        }

        private static TrailSnowModel EditModel(TrailShape s, float fromM, float toM, out SkiTrailSnow[] snow, params TrailSnowPart[] parts) =>
            TrailSnowRules.Rebuild(parts, fromM, toM, s, TrailRules.DefaultStepCm, TrailRules.TrailGroomed, TrailRules.FlagOpen, null, 0f,
                                   RunSnowRules.DefaultSnowmakingMarginC, out snow);

        private static bool SameSnow(SkiTrailSnow[] a, SkiTrailSnow[] b) => a.Length == b.Length && a.Zip(b, (x, y) => x.Equals(y)).All(x => x);

        /// <summary>Depth x length (mm m): the snow volume of a trail of one width.</summary>
        private static double Volume(SkiTrailSnow[] snow, float lengthM) => snow.Average(x => (double)x.m_DepthMm) * lengthM;

        private static void SnowEditTests()
        {
            TrailShape whole = EditShape(0f, 400f);
            TrailSnowPart was = EditPart(whole, 500, 10, 1000);
            float len = was.LengthM;
            TrailSnowModel same = EditModel(whole, 0f, len, out SkiTrailSnow[] again, was);
            Check(SameSnow(again, was.Snow) && same.State == RunSnowState.Open && same.NaturalKnown &&
                  same.Natural.SequenceEqual(was.Live.Natural), "TB-S13a", "equal grids give equal values, unknown bits and natural snow too");

            // split at a quarter (node 2 = 100 m)
            bool split = TrailEditRules.Split(whole, 2, out TrailShape head, out TrailShape tail);
            float at = TrailRules.Arc(whole.Pos)[2];
            EditModel(head, 0f, at, out SkiTrailSnow[] top, was);
            TrailSnowModel low = EditModel(tail, at, len, out SkiTrailSnow[] rest, was);
            double kept = Volume(top, at) + Volume(rest, len - at), before = Volume(was.Snow, len);
            Check(split && SameSnow(top, was.Snow.Take(10).ToArray()) && SameSnow(rest, was.Snow.Skip(10).ToArray()) &&
                  Math.Abs(kept - before) <= before * 0.001 && Near(low.Natural[0], was.Live.Natural[10], 1e-6f), "TB-S13b",
                  $"split at a quarter: {top.Length} + {rest.Length} segments from their own places, volume {before:F0} -> {kept:F0}");
            EditModel(whole, 0f, len, out SkiTrailSnow[] undone, was);
            Check(SameSnow(undone, was.Snow), "TB-S13b", "undo of the split gives the trail its snow back");

            // cut 150 m to 250 m out
            bool cut = TrailEditRules.Cut(whole, 3, 5, out TrailShape upper, out TrailShape lower);
            float c0 = TrailRules.Arc(whole.Pos)[3], c1 = TrailRules.Arc(whole.Pos)[5];
            EditModel(upper, 0f, c0, out SkiTrailSnow[] u, was);
            EditModel(lower, c1, len, out SkiTrailSnow[] l, was);
            EditModel(whole, 0f, len, out SkiTrailSnow[] uncut, was);
            Check(cut && SameSnow(u, was.Snow.Take(15).ToArray()) && SameSnow(l, was.Snow.Skip(25).ToArray()) && SameSnow(uncut, was.Snow),
                  "TB-S13c", $"cut out of the middle: {u.Length} + {l.Length} segments from their own places, undo gives all {uncut.Length} back");

            // join: 200 m of deep snow above 300 m of thin snow, 6 m apart
            TrailShape a = EditShape(0f, 200f), b = EditShape(206f, 300f);
            TrailSnowPart pa = EditPart(a, 1000, 0, 2000), pb = EditPart(b, 300, 0, 3000);
            TrailShape j = TrailEditRules.Join(a, b);
            float[] arc = TrailRules.Arc(j.Pos);
            float joint = arc[a.Count - 1], all = arc[j.Count - 1];
            EditModel(j, 0f, all, out SkiTrailSnow[] joined, pa.Over(joint), pb.Over(all - joint));
            float d = all / joined.Length;
            bool placed = true;
            for (int i = 0; i < joined.Length; i++)
            {
                if ((i + 1) * d <= joint)
                    placed &= joined[i].m_DepthMm == 1000 && joined[i].m_GroomFrame >= 2000 && joined[i].m_GroomFrame < 3000;
                else if (i * d >= joint)
                    placed &= joined[i].m_DepthMm == 300 && joined[i].m_GroomFrame >= 3000;
                else
                    placed &= joined[i].m_DepthMm > 300 && joined[i].m_DepthMm < 1000;
            }
            double sum = Volume(pa.Snow, pa.LengthM) + Volume(pb.Snow, pb.LengthM), got = Volume(joined, all);
            Check(placed && Math.Abs(got - sum) <= sum * 0.02, "TB-S13d",
                  $"joined: deep above the joint, thin below, volume {sum:F0} -> {got:F0} (the 6 m gap closes)");
            EditModel(a, 0f, pa.LengthM, out SkiTrailSnow[] backA, pa);
            EditModel(b, 0f, pb.LengthM, out SkiTrailSnow[] backB, pb);
            Check(SameSnow(backA, pa.Snow) && SameSnow(backB, pb.Snow), "TB-S13d", "undo of the join gives each trail its own snow back");

            // the lower trail has no buffer and no model
            var none = new TrailSnowPart { LengthM = all - joint };
            TrailSnowModel half = EditModel(j, 0f, all, out SkiTrailSnow[] one, pa.Over(joint), none);
            d = all / one.Length;
            Check(one.Where((x, i) => (i + 1) * d <= joint).All(x => x.m_DepthMm == 1000) &&
                  one.Where((x, i) => i * d >= joint).All(x => x.m_DepthMm == 0 && x.m_GroomFrame == 0) && !half.NaturalKnown,
                  "TB-S13e", "a trail without a buffer joins as bare ground, the other keeps its snow in place");

            // the player picks the lower trail first: no end of b meets a start of a, so the tool swaps them
            bool swapped = TrailEditRules.Join(b, a) == null && TrailEditRules.Join(a, b) != null;
            Check(swapped && joined[0].m_DepthMm == 1000 && joined[joined.Length - 1].m_DepthMm == 300, "TB-S13f",
                  "a join picked the other way round is turned, never reversed: the upper trail's snow stays on top");
        }
    }
}
