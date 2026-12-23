// The snowcat's work at lift stations (StationGroundRules).
//   TB-SG1 the ground: a turned rectangle from the station's axis; the hall is inside, beside it is not (the old 14 m ring took both)
//   TB-SG2 the hole: a ribbon over a station draws nothing on its solid ground and draws right beside it
//   TB-SG3 the link: a top takes a passing trail within the glide with room below; a base takes a downhill end within reach or a run-out;
//          a cat track either end beside a station; nothing else links
//   TB-SG4 the patch: from under the trail past the station, wide enough to wrap it; a trail that holds the station needs none
//   TB-SG6 the bank: nothing draws on a leveled pad's steep bank beside a station; the pad and the ground beyond stay groomed
//   TB-SG5 the grade and the obstacle: a steep way is not groomed; a building across the way cuts the patch

using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void StationGroundTests()
        {
            const string w = "station ground";
            // gondola base at the origin, line toward +x: local -z = +x
            StationGround g = StationGroundRules.Of(2, true, float2.zero, 100f, new float2(1f, 0f));
            Check(g.Distance(new float2(-10f, 0f)) < 0f && g.Distance(new float2(9f, 0f)) < 0f, w, "TB-SG1 the hall and apron are solid");
            Check(g.Distance(new float2(0f, 8f)) > 1f && g.Distance(new float2(13f, 0f)) > 1f && g.Distance(new float2(-16f, 0f)) > 1f, w,
                  "TB-SG1 beside and beyond the building is groomable");

            TrailShape over = TrailRules.Line(new float2(0f, 120f), new float2(0f, -120f), 40f);
            RibbonPlan plan = TrailRibbonRules.Lay(over, _ => BaSeg(), null, 7u, true, default(SlideLook), default, default, clip: g.Distance);
            Check(!BaCovered(new float2(0f, 0f), plan), w, "TB-SG2 the floor stays free");
            Check(BaCovered(new float2(0f, 10f), plan) && BaCovered(new float2(17f, 0f), plan), w, "TB-SG2 the snow runs up to the walls");

            // a top station 60 m beside a trail that runs downhill to +z
            TrailShape run = TrailRules.Line(new float2(60f, -40f), new float2(60f, 200f), 24f);
            StationGround top = StationGroundRules.Of(0, false, float2.zero, 100f, new float2(0f, 1f));
            bool Link(StationGround st, TrailShape s, byte kind, int bottom, float y, bool noNearer, out float arc, out float d) =>
                StationGroundRules.Links(st, s, kind, bottom, y, noNearer, _ => 100f, out arc, out d);
            Check(Link(top, run, TrailRules.TrailGroomed, 1, 50f, true, out float at, out float dist) && math.abs(at - 40f) < 0.5f && math.abs(dist - 60f) < 0.5f, w,
                  "TB-SG3 a top takes the passing trail at its nearest point");
            Check(!StationGroundRules.Links(top, run, TrailRules.TrailGroomed, 1, 50f, true, _ => 130f, out _, out _), w, "TB-SG3 not uphill of the unload");
            Check(!Link(top, TrailRules.Line(new float2(60f, -200f), new float2(60f, 20f), 24f), TrailRules.TrailGroomed, 1, 50f, true, out _, out _), w,
                  "TB-SG3 no run left below");
            StationGround low = StationGroundRules.Of(0, true, new float2(0f, 320f), 50f, new float2(0f, -1f));
            Check(Link(low, run, TrailRules.TrailGroomed, 1, 50f, false, out at, out dist) && math.abs(at - 240f) < 0.5f, w, "TB-SG3 a base takes the downhill end");
            StationGround far = StationGroundRules.Of(0, true, new float2(60f, 440f), 52f, new float2(0f, -1f));
            Check(Link(far, run, TrailRules.TrailGroomed, 1, 50f, true, out _, out _) && !Link(far, run, TrailRules.TrailGroomed, 1, 50f, false, out _, out _)
                  && !Link(far, run, TrailRules.TrailGroomed, 1, 40f, true, out _, out _), w, "TB-SG3 a run-out: no nearer base and no climb");
            StationGround side = StationGroundRules.Of(1, false, new float2(80f, 205f), 500f, new float2(0f, 1f));
            Check(Link(side, run, TrailRules.TrailCatTrack, 1, 50f, true, out at, out _) && math.abs(at - 240f) < 0.5f, w, "TB-SG3 a cat track beside a station");

            TrailShape patch = StationGroundRules.Patch(run, 40f, top);
            Check(patch.Pos[0].x > 60f && patch.Pos[patch.Count - 1].x < -10f && patch.Width[patch.Count - 1] >= 2f * top.Radius, w,
                  "TB-SG4 from under the trail, past the station, wrapping it");
            var clip = new ApronClip();
            clip.AddBox(top.Center, top.AxisX, top.Half, 0f, false);
            RibbonPlan lay = TrailRibbonRules.Lay(patch, _ => BaSeg(), null, 9u, true, default, BaseApronRules.StartEnd(), default, 1f, 0f,
                                                  BaseApronRules.FlatLiftM, clip.Distance);
            Check(BaCovered(new float2(30f, 0f), lay) && BaCovered(new float2(0f, 10f), lay) && !BaCovered(top.Center, lay), w, "TB-SG4 groomed to and around it");
            Check(StationGroundRules.Covered(top, TrailRules.Line(new float2(0f, -50f), new float2(0f, 100f), 60f), 50f, 0f)
                  && !StationGroundRules.Covered(top, run, 40f, 60f), w, "TB-SG4 a trail that holds the station needs no patch");

            // a station on a pad at 932 m; the ground drops to 926 m between x = 16 and x = 22 (grade 1.0)
            System.Func<float2[], float[]> pad = pts =>
            {
                var y = new float[pts.Length];
                for (int i = 0; i < y.Length; i++)
                    y[i] = 932f - 6f * math.saturate((pts[i].x - 16f) / 6f);
                return y;
            };
            StationGround st = StationGroundRules.Of(0, true, float2.zero, 932f, new float2(0f, 1f));
            RibbonPlan bank = TrailRibbonRules.Lay(over, _ => BaSeg(), null, 7u, true, default(SlideLook), default, default,
                                                   clip: StationGroundRules.Clip(new[] { st }, pad));
            bool bare = true;
            for (float z = -12f; z <= 12f; z += 1f)
                for (float x = 16.5f; x <= 19.5f; x += 0.5f)
                    bare &= !BaCovered(new float2(x, z), bank);
            Check(bare, w, "TB-SG6 no snow on the bank");
            Check(BaCovered(new float2(8f, 0f), bank) && BaCovered(new float2(-12f, 0f), bank) && BaCovered(new float2(0f, 60f), bank)
                  && BaCovered(new float2(19f, 60f), bank), w, "TB-SG6 the pad and the trail away from the station stay groomed");

            var flat = new float[patch.Count];
            var cliff = new float[patch.Count];
            cliff[patch.Count / 2] = 30f;
            Check(StationGroundRules.GentleEnough(patch, flat) && !StationGroundRules.GentleEnough(patch, cliff), w, "TB-SG5 no grooming up a cliff");
            var lodge = new ApronClip();
            lodge.AddBox(new float2(30f, 0f), new float2(1f, 0f), new float2(5f, 40f), 0f, true);
            TrailShape stopped = StationGroundRules.PlanPatch(run, 40f, top, lodge, out bool cut);
            Check(cut && stopped != null && stopped.Pos[stopped.Count - 1].x > 34f, w, "TB-SG5 the patch stops at a building");
        }

    }
}
