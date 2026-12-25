// The skiers stand on the drawn trail ribbon (SkierRibbonRules), not on the terrain under it.
//   SR-1  the surface: on laid ribbons (TrailRibbonRules.Lay: straight, S bend, a narrow trail, a widening trail, snow depths 0.35 to
//         1.5 m, a natural end yielding into a groomed neighbor and a groomed end winning over it), SkierRibbonRules.SurfaceLift equals
//         the plan's lift at every grid vertex of the lane (both call TrailRibbonRules.LiftAt; within 2 mm), and MeshLift at every
//         skier position (the usable lane, every 0.5 m across and 1.5 m along) matches the mesh's bilinear lift within 0.01 m on whole
//         cells, the frayed free ends and the square joined ends included; bare ground gives 0.
//   SR-2  thin snow (patches): the skier stands on the drawn patches (LiftAt's thin-snow term) and on the terrain between them; the
//         error against the drawn patches is reported, the mean gated.
//   SR-3  the ramps: PathShare is 1 on the spine part and 0 ExitRampM before the entry and after the end; a skier crossing from full
//         snow onto bare ground, the "Snow on trails" toggle and a load never move the lift more than MaxRateMps x dt in a frame, at 1x
//         and 8x; Approach reaches the target.
//   SR-4  SC-12R / SC-16R: the inside ski edge (SC-12's boot point) and the board's base edges (SC-16's stations) measured against the
//         RIBBON at their own plan point, for fall lines 0..35 deg, travel 0..90 deg off them, leans -25..25 deg, at skier positions over
//         a laid ribbon: in the flat middle within SC-12's 0.04 m and SC-16's 0.035 m; at the lane edges, where the mesh rises across
//         the wall feather under gear that lies on the terrain normal, 0.01 m more. The same pose on the terrain (the older
//         placement) is reported and must sink: it is the playtest's sunk gear.
//   SR-5  a joined end: the skier on a natural trail's end that yields under a groomed neighbor stands on the higher of the two drawn
//         ribbons (VisibleJoin), not on its own sunk ribbon; the error against max(both plans) is reported and gated.
//   SR-6  the glide in from a top unload crosses the ribbon from the side: the skier on the drawn surface (GlideLift at its own
//         point), on the terrain inside the station keep-clear hole; PlaceNear both ways round.

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void SkierRibbonTests()
        {
            SrSurface();
            SrThinSnow();
            SrRamps();
            SrGearOnRibbon();
            SrVisibleJoin();
            SrGlide();
        }

        /// <summary>The plan's lift at (at, off) in its own parameters: rows evenly spaced along the trail, columns evenly across each row
        /// (no slide: no jitter), bilinear in the cell (the mesh's two triangles differ from it by far under the gate).</summary>
        private static float PlanLift(RibbonPlan p, float at, float off, out bool whole, out float half)
        {
            float fk = math.clamp(at / p.LengthM * (p.Rows - 1), 0f, p.Rows - 1);
            int k = math.min((int)fk, p.Rows - 2);
            float v = fk - k;
            float l0 = RowLift(p, k, off, out int c0, out float h0), l1 = RowLift(p, k + 1, off, out int c1, out float h1);
            whole = p.Part[p.CellIndex(k, c0)] == 2 && p.Part[p.CellIndex(k, math.min(c1, p.Cols - 2))] == 2;
            half = math.lerp(h0, h1, v);
            return math.lerp(l0, l1, v);
        }

        private static float RowLift(RibbonPlan p, int k, float off, out int c, out float half)
        {
            float2 a = p.Xz[k * p.Cols], b = p.Xz[k * p.Cols + p.Cols - 1];
            half = 0.5f * math.distance(a, b);
            float fc = math.clamp((off + half) / math.max(2f * half, 1e-3f) * (p.Cols - 1), 0f, p.Cols - 1);
            c = math.min((int)fc, p.Cols - 2);
            float u = fc - c;
            return math.lerp(p.Lift[k * p.Cols + c], p.Lift[k * p.Cols + c + 1], u);
        }

        private static TrailShape SBend()
        {
            var s = new TrailShape(31);
            for (int i = 0; i < s.Count; i++)
            {
                float d = i * 10f;
                s.Pos[i] = new float2(25f * math.sin(d / 60f), d);
                s.Width[i] = 34f;
            }
            return s;
        }

        private static TrailShape Widening()
        {
            var s = new TrailShape(21);
            for (int i = 0; i < s.Count; i++)
            {
                s.Pos[i] = new float2(0f, i * 10f);
                s.Width[i] = math.lerp(14f, 44f, i / 20f);
            }
            return s;
        }

        private static void SrSurface()
        {
            TrailShape nb = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            TrailShape jb = TrailRules.Line(new float2(200f, 150f), new float2(10f, 150f), 20f);   // ends inside nb's corridor
            TrailRibbonRules.JoinOf(jb, 1, nb, out float jExt, out _);
            float nbTop = TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBias(29u);
            RibbonEnd yieldEnd = TrailRibbonRules.JoinEnd(jb, 1, nb, jExt, true, false, nbTop), winEnd = TrailRibbonRules.JoinEnd(jb, 1, nb, jExt, false, true, nbTop);
            var cases = new (string Name, TrailShape Shape, Func<float, float> Depth, uint Seed, RibbonEnd End1)[]
            {
                ("straight 30 m, 1.0 m snow", TrailRules.Line(float2.zero, new float2(0f, 200f), 30f), _ => 1.0f, 7u, default),
                ("S bend 34 m, 0.35-1.5 m", SBend(), at => 0.35f + 1.15f * math.saturate(at / 300f), 41u, default),
                ("narrow 12 m, 0.6 m", TrailRules.Line(float2.zero, new float2(0f, 160f), 12f), _ => 0.6f, 1234u, default),
                ("widening 14-44 m, 0.8 m", Widening(), _ => 0.8f, 99u, default),
                ("joined, yielding 20 m, 1.0 m", jb, _ => 1.0f, 23u, yieldEnd),
                ("joined, winning 20 m, 1.0 m", jb, _ => 1.0f, 23u, winEnd),
            };
            float worstAll = 0f;
            string report = "";
            foreach (var cs in cases)
            {
                RibbonPlan p = TrailRibbonRules.Lay(cs.Shape, at => Seg(cs.Depth(at)), null, cs.Seed, true, default(SlideLook), default(RibbonEnd), cs.End1);
                float len = p.LengthM, worst = 0f, worstEnd = 0f, sumAbs = 0f, worstVertex = 0f, ext0 = p.ExtendStartM;
                float2 ends = 0.5f * new float2(cs.Shape.Width[0], cs.Shape.Width[cs.Shape.Count - 1]);
                RibbonFrame frame = TrailRibbonRules.FrameOf(len - p.ExtendStartM - p.ExtendEndM, ends.x, ends.y, cs.Seed, default, cs.End1);
                int n = 0;
                string worstAt = "", worstEndAt = "";
                // the formula at the plan's own vertices (rows evenly along, columns evenly across): the copy, without the mesh's
                // interpolation (the widening trail's round ends read the end row's half width there, the skier's the local one)
                for (int k = 0; k < p.Rows; k++)
                {
                    float at = len * k / (p.Rows - 1), half = 0.5f * math.distance(p.Xz[k * p.Cols], p.Xz[k * p.Cols + p.Cols - 1]);
                    for (int c = 0; c < p.Cols; c++)
                    {
                        float off = math.lerp(-half, half, (float)c / (p.Cols - 1));
                        if (p.Field[k * p.Cols + c] <= 0f || half - math.abs(off) < SkiCarrierRules.EdgeMarginM)
                            continue;
                        float mine = SkierRibbonRules.SurfaceLift(cs.Depth(at - ext0), half, off, at - ext0, frame, false);
                        float d = mine - p.Lift[k * p.Cols + c];
                        if (math.abs(d) > math.abs(worstVertex))
                            worstVertex = d;
                    }
                }
                Check(math.abs(worstVertex) <= 0.002f, "SR-1e",
                      $"{cs.Name}: the formula {worstVertex:0.000} m off the plan at a grid vertex");
                for (float at = 0.5f; at < len - p.ExtendEndM - 0.5f; at += 1.5f)   // the skier's lane: the trail, not the extension
                {
                    PlanLift(p, at, 0f, out _, out float halfC);
                    float usable = math.max(0f, halfC - SkiCarrierRules.EdgeMarginM);
                    // the round ends and the end taper: the lift curves within a grid cell there, the mesh draws it in straight pieces
                    bool nearEnd = math.min(at, len - at) < halfC + TrailRibbonRules.EndTaperM + TrailRibbonRules.EndInsetMaxM;
                    for (float off = -usable; off <= usable + 1e-3f; off += 0.5f)
                    {
                        float plan = PlanLift(p, at, off, out bool whole, out float half);
                        if (!whole)
                            continue;
                        float mine = SkierRibbonRules.MeshLift(cs.Depth(at - ext0), half, off, at - ext0, frame, p.Cols, false);
                        float d = mine - plan;
                        sumAbs += math.abs(d);
                        n++;
                        string here = $"at {at:0.0} off {off:0.0} (plan {plan:0.000}, skier {mine:0.000})";
                        if (nearEnd)
                        {
                            if (math.abs(d) > math.abs(worstEnd))
                            {
                                worstEnd = d;
                                worstEndAt = here;
                            }
                        }
                        else if (math.abs(d) > math.abs(worst))
                        {
                            worst = d;
                            worstAt = here;
                        }
                    }
                }
                Check(n > 200, "SR-1a", $"{cs.Name}: {n} skier positions on whole cells");
                Check(math.abs(worst) <= 0.01f, "SR-1b", $"{cs.Name}: the skier {worst:0.000} m off the ribbon at {worstAt}");
                Check(math.abs(worstEnd) <= 0.01f, "SR-1b", $"{cs.Name}: near an end the skier {worstEnd:0.000} m off the ribbon at {worstEndAt}");
                worstAll = math.max(worstAll, math.abs(worst));
                report += $"{cs.Name}: worst {worst:0.000} m (near the ends {worstEnd:0.000}, at a vertex {worstVertex:0.000}), " +
                          $"mean |d| {sumAbs / math.max(1, n):0.0000} m over {n}; ";
            }
            // bare ground draws nothing: the skier stands on the terrain
            Check(SkierRibbonRules.CenterLift(0f, 7u) == 0f && SkierRibbonRules.CenterLift(TrailRibbonRules.PatchyNoneM * 0.5f, 7u) == 0f, "SR-1c",
                  "bare ground: no lift");
            RibbonFrame f200 = TrailRibbonRules.FrameOf(200f, 15f, 15f, 7u, default, default);
            Check(SkierRibbonRules.SurfaceLift(0f, 15f, 0f, 100f, f200) == 0f && SkierRibbonRules.MeshLift(0f, 15f, 0f, 100f, f200, 13) == 0f &&
                  SkierRibbonRules.MeshLift(TrailRibbonRules.PatchyNoneM * 0.5f, 15f, 0f, 100f, f200, 13) == 0f, "SR-1c", "no snow drawn: none at the lane");
            // the interior: base + depth lift + bias, the cap on deep snow
            float deep = SkierRibbonRules.CenterLift(5f, 7u);
            Check(math.abs(deep - (TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBias(7u))) < 1e-6f, "SR-1d",
                  $"deep snow lift {deep}");
            Console.WriteLine($"SR-1  surface: {report}worst of all {worstAll:0.000} m");
        }

        private static void SrThinSnow()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 240f), 30f);
            foreach (float depth in new[] { 0.08f, 0.15f, 0.24f })
            {
                RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(depth), null, 5u);
                RibbonFrame frame = TrailRibbonRules.FrameOf(p.LengthM, 15f, 15f, 5u, default, default);
                float center = SkierRibbonRules.CenterLift(depth, 5u), top = SkierRibbonRules.TopLift(depth, 5u);
                float worstSink = 0f, worstFloat = 0f, sum = 0f;
                int n = 0;
                for (float at = 10f; at < p.LengthM - 10f; at += 1.5f)
                    for (float off = -12f; off <= 12f; off += 0.5f)
                    {
                        float plan = PlanLift(p, at, off, out bool whole, out float half);
                        float mine = SkierRibbonRules.MeshLift(depth, half, off, at, frame, p.Cols);
                        float ground = whole ? plan : 0f;   // a patch's whole cell draws the plan; elsewhere the skier sees the terrain (or a patch edge)
                        if (!whole && mine > 0f && mine < TrailRibbonRules.EdgeLiftM + 0.02f)
                            continue;   // a clipped cell: the patch edge (the mesh draws part of it at about the edge lift)
                        float d = mine - ground;
                        worstSink = math.min(worstSink, d);
                        worstFloat = math.max(worstFloat, d);
                        sum += math.abs(d);
                        n++;
                    }
                float mean = sum / math.max(1, n);
                Check(mean <= 0.1f * top, "SR-2", $"thin snow {depth} m: mean error {mean:0.000} m (top {top:0.000})");
                Console.WriteLine($"SR-2  thin snow {depth:0.00} m (cover {TrailRibbonRules.Cover(depth):0.00}): mean lift {center:0.000} m, on the patches; " +
                                  $"worst sink {worstSink:0.000} m in a patch, worst float {worstFloat:0.000} m over bare, mean |d| {mean:0.000} m");
            }
        }

        private static void SrRamps()
        {
            Check(SkierRibbonRules.PathShare(50f, 40f, 300f) == 1f && SkierRibbonRules.PathShare(40f - SkierRibbonRules.ExitRampM, 40f, 300f) == 0f &&
                  SkierRibbonRules.PathShare(300f + SkierRibbonRules.ExitRampM, 40f, 300f) == 0f && SkierRibbonRules.PathShare(37f, 40f, 300f) == 0.5f,
                  "SR-3a", "the glide-in and lead-out ramps");
            Check(TBarRules.WinterLiftM == TrailRibbonRules.MaxDepthLiftM && TBarRules.TrackMidLiftM == TrailRibbonRules.BaseLiftM,
                  "SR-3g", "the T-bar's planner counts another snow lift than the ribbon draws");
            float worstStep = 0f;
            foreach (float simSpeed in new[] { 1f, 8f })
            {
                float dt = simSpeed / 60f, maxStep = SkierRibbonRules.MaxRateMps * dt;
                // a skier at 15 m/s crosses full snow (0.27 m) onto bare ground and back; the ribbons are hidden mid-run and shown again
                float lift = 0f, x = 0f;
                int frames = 0, settle = -1;
                for (int f = 0; f < 4000; f++)
                {
                    x += 15f * dt;
                    bool bare = x > 300f && x < 330f, hidden = x > 600f && x < 700f;
                    float target = hidden || bare ? 0f : SkierRibbonRules.CenterLift(1.2f, 3u);
                    float next = SkierRibbonRules.Approach(lift, target, maxStep);
                    worstStep = math.max(worstStep, math.abs(next - lift));
                    Check(math.abs(next - lift) <= maxStep + 1e-6f, "SR-3b", $"{simSpeed}x: a {math.abs(next - lift):0.000} m step at x {x:0.0}");
                    lift = next;
                    frames++;
                    if (settle < 0 && x > 330f && math.abs(lift - target) < 1e-4f)
                        settle = f;
                }
                Check(settle >= 0, "SR-3c", $"{simSpeed}x: the lift reaches the target");
                Console.WriteLine($"SR-3  {simSpeed}x: largest step {worstStep:0.0000} m a frame (cap {maxStep:0.0000}); back on the snow " +
                                  $"{(settle >= 0 ? (settle * dt * 15f - 330f).ToString("0.0") : "never")} m after the bare patch");
            }
            Check(SkierRibbonRules.Approach(0.2f, 0f, -1f) == 0.2f, "SR-3d", "a negative step moves nothing");
        }

        /// <summary>SC-12R / SC-16R: the gear edges against the ribbon at their own plan point.</summary>
        private static void SrGearOnRibbon()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 200f), 30f);
            const uint seed = 17u;
            float depth = 1.2f;
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(depth), null, seed);
            RibbonFrame frame = TrailRibbonRules.FrameOf(p.LengthM, 15f, 15f, seed, default, default);
            float[] slopes = { 0f, 10f, 20f, 35f }, travs = { -90f, -30f, 0f, 30f, 90f };
            // SC-16's board base stations (along, half width), the tips left out (SC-16 gates them apart)
            float2[] board = { new float2(-0.6045f, 0.146f), new float2(0f, 0.124f), new float2(0.6045f, 0.146f), new float2(-0.721f, 0.128f), new float2(0.721f, 0.128f) };
            // [0] the flat middle, [1] the wall feather and the grid cell inside it (the mesh rises across them; the gear lies on the terrain normal)
            float[] worstSki = { float.MaxValue, float.MaxValue }, worstBoard = { float.MaxValue, float.MaxValue };
            float worstSkiOld = float.MaxValue, worstBoardOld = float.MaxValue;
            string[] skiAt = { "", "" }, boardAt = { "", "" };
            int poses = 0;
            for (float at = 20f; at <= 180f; at += 8f)
                for (float off = -13.5f; off <= 13.5f; off += 1.5f)
                {
                    float plan = PlanLift(p, at, off, out bool whole, out float half);
                    if (!whole)
                        continue;
                    float foot = SkierRibbonRules.MeshLift(depth, half, off, at, frame, p.Cols);
                    int band = half - math.abs(off) >= TrailRibbonRules.WallInsetMaxM + TrailRibbonRules.FeatherM + TrailRibbonRules.MaxColumnSpacingM ? 0 : 1;
                    foreach (float slope in slopes)
                        foreach (float trav in travs)
                            for (float lean = -25f; lean <= 25.01f; lean += 12.5f)
                                foreach (bool isBoard in new[] { false, true })
                                {
                                    GearPose(slope, trav, lean, out float3 sf, out float3 su, out float3 n, out float relRoll);
                                    float3 side = math.cross(su, sf);
                                    float lift = SkiCarrierRules.BoardLift(relRoll);
                                    poses++;
                                    if (!isBoard)
                                        foreach (float x in new[] { -0.164f, 0.164f })
                                            Edge(side * x, n, lift, foot, at, off, p, ref worstSki[band], ref worstSkiOld, ref skiAt[band], slope, trav, lean);
                                    else
                                        foreach (float2 st in board)
                                            foreach (float sg in new[] { -1f, 1f })
                                                Edge(sf * st.x + side * (sg * st.y), n, lift, foot, at, off, p, ref worstBoard[band], ref worstBoardOld, ref boardAt[band], slope, trav, lean);
                                }
                }
            // the middle: SC-12's and SC-16's own gates; the feather: 0.01 m more (the ribbon's cross rise, up to about 4 deg, under a
            // 0.164 m ski edge or a 0.146 m board edge)
            Check(worstSki[0] >= -0.04f, "SC-12R", $"a ski edge {-worstSki[0]:0.000} m into the ribbon at {skiAt[0]}");
            Check(worstBoard[0] >= -0.035f, "SC-16R", $"a board edge {-worstBoard[0]:0.000} m into the ribbon at {boardAt[0]}");
            Check(worstSki[1] >= -0.05f, "SC-12R", $"in the wall feather a ski edge {-worstSki[1]:0.000} m into the ribbon at {skiAt[1]}");
            Check(worstBoard[1] >= -0.045f, "SC-16R", $"in the wall feather a board edge {-worstBoard[1]:0.000} m into the ribbon at {boardAt[1]}");
            Check(worstSkiOld < -0.05f && worstBoardOld < -0.05f, "SC-12R", "the terrain placement (the older build) sinks the gear: the test sees the sunk gear");
            Console.WriteLine($"SR-4  SC-12R ski edge vs the ribbon: middle {worstSki[0]:0.000} m ({skiAt[0]}), feather {worstSki[1]:0.000} m ({skiAt[1]}); " +
                              $"SC-16R board edge: middle {worstBoard[0]:0.000} m ({boardAt[0]}), feather {worstBoard[1]:0.000} m ({boardAt[1]}); " +
                              $"on the terrain (the older build): ski {worstSkiOld:0.000} m, board {worstBoardOld:0.000} m; {poses} poses");
        }

        /// <summary>One gear point <paramref name="local"/> (from the foot, before the board lift) against the ribbon under it: height along
        /// the terrain normal over the ribbon's surface at the point's own plan position. The ribbon is lifted vertically, so a vertical
        /// lift difference counts n.y along the normal.</summary>
        private static void Edge(float3 local, float3 n, float boardLift, float foot, float at, float off, RibbonPlan p, ref float worst, ref float worstOld,
            ref string where, float slope, float trav, float lean)
        {
            float3 w = local + n * boardLift;                          // the foot at the origin, x = right of travel = the trail's right
            float under = PlanLift(p, at + w.z, off + w.x, out _, out _);
            float h = math.dot(w, n) + (foot - under) * n.y;
            float hOld = math.dot(w, n) + (0f - under) * n.y;
            if (h < worst)
            {
                worst = h;
                where = $"at {at} off {off} slope {slope} traverse {trav} lean {lean}";
            }
            worstOld = math.min(worstOld, hOld);
        }

        /// <summary>LiftBatch SC-12's PoseOn: the skier travels +z over a plane whose fall line is <paramref name="slopeDeg"/> steep and
        /// <paramref name="traverseDeg"/> off the travel; the gear axes, the plane normal and the roll the board lift reads.</summary>
        private static void GearPose(float slopeDeg, float traverseDeg, float leanDeg, out float3 sf, out float3 su, out float3 n, out float relRoll)
        {
            float t = math.tan(math.radians(slopeDeg)), a = math.radians(traverseDeg);
            float tz = t * math.cos(a), tx = t * math.sin(a);
            float P = SkiCarrierRules.SlopeProbeM;
            float3 behind = new float3(0f, P * tz, -P), ahead = new float3(0f, -P * tz, P), left = new float3(-P, P * tx, 0f), right = new float3(P, -P * tx, 0f);
            float3 fwdH = new float3(0f, 0f, 1f);
            n = SkiCarrierRules.TerrainNormal(behind, ahead, left, right);
            float cross = SkiCarrierRules.CrossSlope(n, fwdH);
            float roll = SkiCarrierRules.StackRoll(math.radians(leanDeg), cross);
            relRoll = roll - cross;
            SkiCarrierRules.GearAxes(behind, ahead, n, relRoll, out sf, out su);
        }

        /// <summary>The plan's outline field at (at, off), bilinear like PlanLift: positive where the ribbon draws.</summary>
        private static float PlanField(RibbonPlan p, float at, float off)
        {
            float fk = math.clamp(at / p.LengthM * (p.Rows - 1), 0f, p.Rows - 1);
            int k = math.min((int)fk, p.Rows - 2);
            float v = fk - k;
            float RowField(int row)
            {
                float2 a = p.Xz[row * p.Cols], b = p.Xz[row * p.Cols + p.Cols - 1];
                float half = 0.5f * math.distance(a, b);
                float fc = math.clamp((off + half) / math.max(2f * half, 1e-3f) * (p.Cols - 1), 0f, p.Cols - 1);
                int c = math.min((int)fc, p.Cols - 2);
                return math.lerp(p.Field[row * p.Cols + c], p.Field[row * p.Cols + c + 1], fc - c);
            }
            return math.lerp(RowField(k), RowField(k + 1), v);
        }

        /// <summary>SR-5: the skier at a joined end against the higher of the two drawn ribbons.</summary>
        private static void SrVisibleJoin()
        {
            TrailShape a = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);        // groomed; its right is +x
            TrailShape b = TrailRules.Line(new float2(200f, 150f), new float2(10f, 150f), 20f);   // natural, ends 5 m inside a's corridor; its right is +z
            const uint seedA = 29u, seedB = 23u;
            TrailRibbonRules.JoinOf(b, 1, a, out float ext, out float nAt);
            float aTop = TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBias(seedA);
            RibbonEnd e1 = TrailRibbonRules.JoinEnd(b, 1, a, ext, true, false, aTop);
            e1.NeighborNowM = SkierRibbonRules.TopLift(1f, seedA);
            RibbonPlan pa = TrailRibbonRules.Lay(a, _ => Seg(1f), null, seedA);
            RibbonPlan pb = TrailRibbonRules.Lay(b, _ => Seg(1f, groomed: false), null, seedB, true, default(SlideLook), default(RibbonEnd), e1);
            float lenB = pb.LengthM - pb.ExtendEndM;
            RibbonFrame fb = TrailRibbonRules.FrameOf(lenB, 10f, 10f, seedB, default, e1);
            float worst = 0f, worstOwn = 0f, sum = 0f;
            int n = 0;
            string at0 = "";
            for (float at = lenB - 25f; at < lenB - 0.5f; at += 0.5f)
                for (float off = -7f; off <= 7f; off += 0.5f)
                {
                    float2 q = new float2(200f - at, 150f + off);
                    float la = PlanLift(pa, q.y, q.x, out _, out _), lb = PlanLift(pb, at, off, out _, out float hb);
                    bool wa = PlanField(pa, q.y, q.x) > 0f, wb = PlanField(pb, at, off) > 0f;   // drawn there (the outline field)
                    if (!wa && !wb)
                        continue;
                    float seen = math.max(wa ? la : 0f, wb ? lb : 0f);
                    float mine = SkierRibbonRules.MeshLift(1f, hb, off, at, fb, pb.Cols);
                    float own = SkierRibbonRules.MeshLift(1f, hb, off, at, fb, pb.Cols, false);
                    float d = mine - seen;
                    sum += math.abs(d);
                    n++;
                    if (math.abs(d) > math.abs(worst))
                    {
                        worst = d;
                        at0 = $"at {at:0.0} off {off:0.0} (seen {seen:0.000}, skier {mine:0.000})";
                    }
                    if (math.abs(own - seen) > math.abs(worstOwn))
                        worstOwn = own - seen;
                }
            float mean = sum / math.max(1, n);
            Console.WriteLine($"SR-5  a natural end yielding into a groomed trail: the skier vs the higher ribbon worst {worst:0.000} m at {at0}, mean |d| " +
                              $"{mean:0.0000} m over {n}; on its own sunk ribbon it would be {worstOwn:0.000} m off");
            Check(n > 200 && math.abs(worst) <= 0.06f && mean <= 0.01f, "SR-5a", $"at a yielding join the skier stands on the higher ribbon (worst {worst:0.000} m, mean {mean:0.000} m)");
            Check(worstOwn < -0.1f, "SR-5b", $"the test sees the sunk end (own ribbon {worstOwn:0.000} m under the neighbor)");
        }

        /// <summary>SR-6: the glide in from a top unload crosses the drawn ribbon from the side. GlideLift at the skier's own point
        /// (RibbonSlice.PlaceNear) against the laid plan with the station's keep-clear hole: on the drawn surface (not under it, the old
        /// ramp's sunk board), on the terrain inside the hole; and PlaceNear's frame both ways round.</summary>
        private static void SrGlide()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 200f), 30f);   // its right is +x
            const uint seed = 41u;
            const float depth = 1f, r = 14f;
            float2 station = new float2(-28f, 40f);   // the top station beside the trail: its keep-clear circle bites the left edge
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(depth), new[] { new float3(station, r) }, seed);
            RibbonFrame frame = TrailRibbonRules.FrameOf(p.LengthM, 15f, 15f, seed, default, default);
            var rs = new RibbonSlice { Frame = frame, TrailLenM = p.LengthM, Cols = p.Cols, Drawn = true, Reversed = false };
            // the glide: from the unload point at the station to the lane point at the entry arc 70, 3 m right of the spine
            float2 from = station + new float2(4f, 2f), to = new float2(3f, 70f);
            float sStart = 70f, glideLen = math.distance(from, to);
            float lane = SkierRibbonRules.MeshLift(depth, 15f, 3f, sStart, frame, p.Cols);
            float worstNew = 0f, worstOld = 0f, worstFloat = 0f;
            int drawn = 0, hole = 0;
            string at0 = "";
            for (float u = 0f; u <= 1f; u += 0.005f)
            {
                float2 q = math.lerp(from, to, u);
                float sArc = sStart - (1f - u) * glideLen;
                float2 place = rs.PlaceNear(q, new float2(0f, sStart), new float2(0f, 1f), sStart, p.LengthM);
                float keep = math.distance(q, station) - r;
                float mine = math.max(SkierRibbonRules.PathShare(sArc, sStart, 199f) * lane,
                                      SkierRibbonRules.GlideLift(depth, 15f, place.x, place.y, frame, p.Cols, keep));
                float old = SkierRibbonRules.PathShare(sArc, sStart, 199f) * lane;
                bool isDrawn = PlanField(p, q.y, q.x) > 0f && math.abs(q.x) < 15f;
                if (isDrawn)
                {
                    float seen = PlanLift(p, q.y, q.x, out _, out _);
                    drawn++;
                    if (mine - seen < worstNew)
                    {
                        worstNew = mine - seen;
                        at0 = $"x {q.x:0.0} z {q.y:0.0} (seen {seen:0.000}, skier {mine:0.000})";
                    }
                    worstOld = math.min(worstOld, old - seen);
                }
                else if (keep < 0f)
                {
                    hole++;
                    worstFloat = math.max(worstFloat, mine);
                }
            }
            Console.WriteLine($"SR-6  a glide across the ribbon from a top unload: {drawn} points on the drawn ribbon, the skier worst {worstNew:0.000} m " +
                              $"under it{(at0.Length > 0 ? " at " + at0 : "")} (the old ramp {worstOld:0.000} m); {hole} in the station's hole, worst float " +
                              $"{worstFloat:0.000} m");
            Check(drawn > 20 && hole > 5, "SR-6a", $"the glide crosses the ribbon ({drawn}) and the station's hole ({hole})");
            Check(worstNew >= -0.03f, "SR-6b", $"the glide's skis {worstNew:0.000} m under the drawn ribbon at {at0}");
            Check(worstOld < -0.05f, "SR-6c", $"the test sees the old ramp's sunk board ({worstOld:0.000} m)");
            Check(worstFloat <= 1e-6f, "SR-6d", $"inside the station's keep-clear hole the skier floats {worstFloat:0.000} m over the terrain");
            Check(SkierRibbonRules.GlideLift(depth, 15f, 0f, 100f, frame, p.Cols, 1e6f) >= TrailRibbonRules.EdgeLiftM &&
                  SkierRibbonRules.GlideLift(depth, 15f, 0f, 100f, frame, p.Cols, 0f) == TrailRibbonRules.EdgeLiftM &&
                  SkierRibbonRules.GlideLift(depth, 15f, 0f, 100f, frame, p.Cols, -0.1f) == 0f &&
                  SkierRibbonRules.GlideLift(depth, 15f, 0f, -40f, frame, p.Cols, 1e6f) == 0f &&
                  SkierRibbonRules.GlideLift(0f, 15f, 0f, 100f, frame, p.Cols, 1e6f) == 0f, "SR-6e",
                  "inside the outline at least the edge lift, the edge lift on the keep-clear rim, 0 inside it, past the end and on bare ground");
            var fwd = new RibbonSlice { TrailLenM = 100f, Reversed = false };
            var rev = new RibbonSlice { TrailLenM = 100f, Reversed = true };
            float2 a = fwd.PlaceNear(new float2(2f, -3f), float2.zero, new float2(0f, 1f), 0f, 200f);
            float2 b = rev.PlaceNear(new float2(2f, -3f), float2.zero, new float2(0f, 1f), 0f, 200f);
            Check(math.all(math.abs(a - new float2(2f, -1.5f)) < 1e-5f) && math.all(math.abs(b - new float2(-2f, 101.5f)) < 1e-5f), "SR-6f",
                  $"PlaceNear: 2 m right, 3 m before the entry on a spine twice the trail: ({a.x}, {a.y}) and reversed ({b.x}, {b.y})");
        }
    }
}
