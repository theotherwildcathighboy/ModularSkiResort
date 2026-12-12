// T355b (T355-DESIGN section 3.2-3.4, section 8 "TB-S new kinds"): the derived sign kinds of TrailSignRules.Derived.cs through
// JunctionSignRules.PlanAll, and the lodge rows and sashes of JunctionSignRules.cs. Cases:
// - TB-SD1  off: Derived None (no A2 art) plans what the plan planned before T355b: no derived kind, no disc number, two blade color
//           rows, the same gantry keys; the live-only Sash flag changes no spot
// - TB-SD2  KindsLoaded: a kind is on only with all its prefabs (three rope classes, ten T4 tiles, both sashes)
// - TB-SD3  trailhead: at the top of a rated piste, on the right wall DifficultyInM in, facing uphill, the trail's number; it replaces the
//           T7 marker there; none on an unrated or signs-off trail, none on a branch (its first marker stays)
// - TB-SD4  closure ropes: one set ClosureInM inside the top, across the piste (its width), one inside a branch's entrance; the poles in no
//           other trail; ShowsClosed: the player's Close, no snow, a hazard; never off-season. TB-SD4f (r13 batch 4, the T354 seam): in
//           season the ropes stand exactly when a trail open by snow takes no skiers (HazardRules.TakesSkiers / ClosesTrail), every flag,
//           switch and hazard reason
// - TB-SD5  rope spans: the class and count by width; PartsOf rolls each span to the cross slope (at most RopeRollMax) and adds the plate
// - TB-SD6  merge: on the main trail MergeAboveM above the merge point, on the side the joining trail comes from, facing uphill
// - TB-SD7  caution: above a cat-track crossing on the piste's right wall; above a tower inside a piste on its center line
// - TB-SD8  slow: three trails ending at one lift base: at most SlowPerBase banners, the longest trails first
// - TB-SD9  density cap and priority: one derived sign per DensityPerM of an area's trail, Closure first; each area its own budget
// - TB-SD10 digits: European discs carry the trail's number (T4 tiles, no Blank), North American markers none; the trailhead takes the
//           T5 digits (no Blank), the Write Everywhere name strip only with names; text runs toward the reader's right
// - TB-SD11 the TB-JS21 layout with every kind on: no derived wall sign inside another trail's outline or by a lift tower, every decision
//           point signed, the same plan from 8 shuffled input orders
// - TB-SD12 park gate slots (T355c fills them): a gate on the right wall at the slot; its size letter picks SkiParkGateS / M / L; TB-SD12d (r17)
//           two parks in both input orders: each gate follows its own trail through the canonical reorder
// - TB-SD13 (r111, playtest P11) a trail drawn uphill plans as the same trail drawn downhill (OrientDownhill: the shape reversed,
//           a park gate slot at len - at); no height or flat ground keeps the drawn order; TrailRules.DrawnUphill reads NaN as false
// - TB-JS25 lodge rows: a lodge door within LodgeReachM of an exit's end gets a Lodge blade after the lifts, before the trails, three
//           color rows, the lodge plate; lodge art off = none and two rows
// - TB-JS26 sashes: Parts adds a sash over each closed trail blade (not lifts, lodges or stub blades); none without the predicate

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;
using Random = System.Random;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void DerivedTests()
        {
            SdOff();
            SdKindsLoaded();
            SdTrailhead();
            SdClosure();
            SdRopes();
            SdMerge();
            SdCaution();
            SdSlow();
            SdDensity();
            SdDigits();
            SdLayout();
            SdParkGate();
            SdUphill();
            JsLodgeRows();
            JsSashes();
        }

        /// <summary>A PlanAll input over <paramref name="trails"/> (names off unless given).</summary>
        private static SignPlanInput DIn(List<SignTrail> trails, DerivedKinds on, GradeScheme scheme = GradeScheme.NorthAmerican)
        {
            var input = new SignPlanInput { Scheme = scheme, Derived = on };
            input.Trails.AddRange(trails);
            return input;
        }

        private static SignPlanResult DPlan(SignPlanInput input)
        {
            var r = new SignPlanResult();
            JunctionSignRules.PlanAll(input, r);
            return r;
        }

        /// <summary>Fingerprint plus the T355b fields (spot numbers and widths, gantry color rows and keys).</summary>
        private static string DFingerprint(SignPlanResult r)
        {
            var sb = new StringBuilder(Fingerprint(r));
            CultureInfo ic = CultureInfo.InvariantCulture;
            foreach (SignSpot s in r.Spots)
                sb.Append(string.Format(ic, "N{0}/{1:F2};", s.Number, s.Width));
            foreach (GantryPlan g in r.Junctions.Gantries)
                sb.Append(string.Format(ic, "R{0}/{1};", g.BladeRows, JunctionSignRules.Key(g)));
            return sb.ToString();
        }

        private static SignTrail Num(SignTrail t, int n)
        {
            t.SignNumber = n;
            return t;
        }

        private static SignTrail InArea(SignTrail t, int a)
        {
            t.Area = a;
            return t;
        }

        /// <summary>A trail's index after PlanAll (it sorts input.Trails in place: the canonical order).</summary>
        private static int Idx(SignPlanInput input, TrailShape shape) => input.Trails.FindIndex(x => ReferenceEquals(x.Shape, shape));

        private static string Start(SignTrail t) =>
            string.Format(CultureInfo.InvariantCulture, "{0:F2},{1:F2}", t.Shape.Pos[0].x, t.Shape.Pos[0].y);

        private static bool IsDerivedKind(SignKind k) => TrailSignRules.IsDerived(k);

        private static void SdOff()
        {
            SignPlanResult off = DPlan(ShuffleLayout(null, out _));
            Check(!off.Spots.Any(s => IsDerivedKind(s.Kind)) && off.Spots.All(s => s.Number == 0 && s.Width == 0f) &&
                  off.Junctions.Gantries.All(g => g.BladeRows == 2) && off.Junctions.LodgeRows == 0 && off.Report.Derived.All(x => x == 0),
                "TB-SD1a", "Derived None: no derived kind, no number, two blade color rows");
            SignPlanInput sashOnly = ShuffleLayout(null, out _);
            sashOnly.Derived = DerivedKinds.Sash;
            Check(DFingerprint(DPlan(sashOnly)) == DFingerprint(off), "TB-SD1b", "the live-only Sash flag changes no spot, gantry or key");
            // a gantry of before T355b keeps its key: BladeRows 2 hashes nothing new
            var g = new GantryPlan { Kind = GantryKind.G18, Width = 16, Pos = new float2(3f, 4f), Yaw = 0.5f };
            g.Front.Add(new BladeRow { Kind = RowKind.Trail, Target = 1, Side = BladeSide.L, Name = "A" });
            ulong k2 = JunctionSignRules.Key(g);
            g.BladeRows = 3;
            Check(JunctionSignRules.Key(g) != k2, "TB-SD1c", "three color rows give a new gantry key (the blades stand again with the A2 art)");
            var spot = new SignSpot { Kind = SignKind.Difficulty, Style = SignStyle.NaBlue, Pos = new float2(1f, 2f), Yaw = 0.3f, Trail = 0 };
            ulong ks = TrailSignRules.Key(new List<SignSpot> { spot }, 0);
            spot.Number = 12;
            Check(TrailSignRules.Key(new List<SignSpot> { spot }, 0) != ks, "TB-SD1d", "a disc number is part of the trail's key (a renumber re-stands)");
        }

        private static void SdKindsLoaded()
        {
            var all = new HashSet<string>(TrailSignRules.DerivedPrefabs);
            Check(TrailSignRules.KindsLoaded(n => false) == DerivedKinds.None && TrailSignRules.KindsLoaded(null) == DerivedKinds.None, "TB-SD2a",
                "nothing loaded: None");
            Check(TrailSignRules.KindsLoaded(all.Contains) == DerivedKinds.All, "TB-SD2b", $"every A2 prefab: All ({TrailSignRules.KindsLoaded(all.Contains)})");
            Check((TrailSignRules.KindsLoaded(n => all.Contains(n) && n != TrailSignRules.Rope20) & DerivedKinds.Closure) == 0, "TB-SD2c",
                "a rope class missing: no closures");
            Check((TrailSignRules.KindsLoaded(n => all.Contains(n) && n != TrailSignRules.TileName("T4", 7)) & DerivedKinds.DiscDigits) == 0, "TB-SD2d",
                "a T4 digit missing: no disc digits");
            Check((TrailSignRules.KindsLoaded(n => all.Contains(n) && n != JunctionSignRules.Sash20) & DerivedKinds.Sash) == 0, "TB-SD2e",
                "a sash width missing: no sashes");
            Check((TrailSignRules.KindsLoaded(n => all.Contains(n) && n != JunctionSignRules.TrailheadPlateDisc) & DerivedKinds.Trailhead) == 0 &&
                  (TrailSignRules.KindsLoaded(n => all.Contains(n) && n != TrailSignRules.TileName("T5", 3)) & DerivedKinds.Trailhead) == 0 &&
                  (TrailSignRules.KindsLoaded(n => all.Contains(n) && n != TrailSignRules.TrailheadPrefab) & DerivedKinds.Trailhead) == 0 &&
                  (TrailSignRules.KindsLoaded(n => all.Contains(n) && n != TrailSignRules.TrailheadNameStrip) & DerivedKinds.Trailhead) != 0,
                "TB-SD2g", "a trailhead needs the header, all five plates and ten T5 tiles; the name strip is optional");
            Check(!all.Contains("SkiSignAnchorPost") && !TrailSignRules.DerivedPrefabs.Contains(TrailSignRules.SignAnchorTrail) &&
                  TrailSignRules.SignAnchorTrail == "SkiSignAnchorTrail", "TB-SD2h", "the anchor prefab is SkiSignAnchorTrail (placed by T355e, not by the sign system)");
            Check(TrailSignRules.DerivedPrefabs.Distinct().Count() == TrailSignRules.DerivedPrefabs.Length &&
                  !TrailSignRules.DerivedPrefabs.Intersect(TrailSignRules.AllPrefabs).Any() &&
                  !TrailSignRules.DerivedPrefabs.Intersect(JunctionSignRules.AllPrefabs).Any(), "TB-SD2f",
                "the derived set: no duplicate, none of the T7 or junction sets");
        }

        private static void SdTrailhead()
        {
            var t = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f)) };
            t[0] = Num(t[0], 7);
            SignPlanResult before = DPlan(DIn(t, DerivedKinds.None));
            SignPlanResult r = DPlan(DIn(t, DerivedKinds.Trailhead));
            SignSpot[] th = Of(r.Spots, SignKind.Trailhead).ToArray();
            Check(th.Length == 1 && Near(th[0].Pos.y, TrailSignRules.DifficultyInM, 0.01f) && Near(th[0].Pos.x, 15f + TrailSignRules.WallOffsetM, 0.01f) &&
                  Near(math.abs(th[0].Yaw), math.PI, 1e-3f) && th[0].Number == 7 && th[0].Style == SignStyle.NaBlue, "TB-SD3a",
                $"one trailhead DifficultyInM in on the right wall facing uphill, number 7: {(th.Length > 0 ? th[0].Pos : float2.zero)}");
            int marksBefore = Of(before.Spots, SignKind.Difficulty).Count(), marksAfter = Of(r.Spots, SignKind.Difficulty).Count();
            Check(marksAfter == marksBefore - 1 && r.Report.MarkersReplaced == 1 &&
                  !Of(r.Spots, SignKind.Difficulty).Any(m => math.distance(m.Pos, th[0].Pos) < 2f), "TB-SD3b",
                $"it replaces the top marker: {marksBefore} -> {marksAfter}");
            var unrated = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f), band: -1) };
            var off = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f), flags: TrailRules.FlagSignsOff) };
            Check(!Of(DPlan(DIn(unrated, DerivedKinds.All)).Spots, SignKind.Trailhead).Any() && !DPlan(DIn(off, DerivedKinds.All)).Spots.Any(),
                "TB-SD3c", "an unrated trail no trailhead; signs off: nothing at all");
            List<SignTrail> br = Branch();
            SignPlanInput bIn = DIn(br, DerivedKinds.Trailhead);
            SignPlanResult b = DPlan(bIn);
            Check(Of(b.Spots, SignKind.Trailhead).Count() == 1 && Of(b.Spots, SignKind.Trailhead).First().Trail == Idx(bIn, br[0].Shape) &&
                  Of(b.Spots, SignKind.Difficulty, Idx(bIn, br[1].Shape)).Count() == 1, "TB-SD3d", "a branch is no top: one trailhead (A), B keeps its marker");
        }

        private static void SdClosure()
        {
            var t = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f)) };
            SignSpot[] ropes = Of(DPlan(DIn(t, DerivedKinds.Closure)).Spots, SignKind.Closure).ToArray();
            Check(ropes.Length == 1 && Near(ropes[0].Pos.y, TrailSignRules.ClosureInM, 0.01f) && Near(ropes[0].Pos.x, 0f, 0.01f) && Near(ropes[0].Width, 30f, 0.01f),
                "TB-SD4a", $"one rope set ClosureInM inside the top, centered, the piste's width: {ropes.Length}");
            List<SignTrail> br = Branch();
            SignPlanInput bIn = DIn(br, DerivedKinds.Closure);
            SignPlanResult b = DPlan(bIn);
            int ia = Idx(bIn, br[0].Shape), ib = Idx(bIn, br[1].Shape);
            SignSpot[] bRopes = Of(b.Spots, SignKind.Closure, ib).ToArray();
            Check(Of(b.Spots, SignKind.Closure, ia).Count() == 1 && bRopes.Length == 1 && math.distance(bRopes[0].Pos, new float2(0f, 300f)) < 60f, "TB-SD4b",
                $"A at its top, B inside its entrance from A: A {Of(b.Spots, SignKind.Closure, ia).Count()}, B {bRopes.Length} {(bRopes.Length > 0 ? bRopes[0].Pos : float2.zero)}");
            bool clear = true;
            foreach (SignSpot s in Of(b.Spots, SignKind.Closure))
            {
                float2 lat = JunctionSignRules.LateralOf(s.Yaw) * (0.5f * s.Width + TrailSignRules.RopePoleOutM);
                foreach (float2 p in new[] { s.Pos, s.Pos + lat, s.Pos - lat })
                    clear &= !TrailRules.Hits(bIn.Trails[s.Trail == ia ? ib : ia].Shape, p, 0f, out _);
            }
            Check(clear, "TB-SD4c", "no rope pole or center inside the other trail");
            int closed = TrailRules.FlagClosed, open = TrailRules.FlagOpen;
            Check(TrailSignRules.ShowsClosed(open | closed, false, true) && TrailSignRules.ShowsClosed(0, false, true) && TrailSignRules.ShowsClosed(open, true, true) &&
                  !TrailSignRules.ShowsClosed(open, false, true) && !TrailSignRules.ShowsClosed(closed, true, false) && !TrailSignRules.ShowsClosed(0, false, false),
                "TB-SD4d", "closed: the player's Close, no snow, a hazard; open by snow shows open; off-season never");
            // TB-SD4f (r13 batch 4): the seam TrailSignSystem.HazardClosed = HazardRules.ClosesTrail; the closed layer and skier entry agree
            Check(HazardRules.FlagPlayerClosed == closed, "TB-SD4f", "HazardRules' Close bit mirrors TrailRules.FlagClosed");
            int sdCases = 0, sdBad = 0;
            foreach (int f in new[] { 0, open, closed, open | closed })
                foreach (bool on in new[] { false, true })
                    foreach (HazardReason r in (HazardReason[])Enum.GetValues(typeof(HazardReason)))
                    {
                        bool rope = TrailSignRules.ShowsClosed(f, HazardRules.ClosesTrail(on, r), true);
                        bool shut = !HazardRules.TakesSkiers(f, on, r) || (f & open) == 0;
                        sdCases++;
                        if (rope != shut || TrailSignRules.ShowsClosed(f, HazardRules.ClosesTrail(on, r), false) || (!on && HazardRules.ClosesTrail(on, r)))
                            sdBad++;
                    }
            Check(sdBad == 0, "TB-SD4f", $"in season the ropes stand exactly when skiers may not enter (player Close, no snow, a hazard with the switch on); off-season none; switch off: no hazard closes ({sdCases} cases, {sdBad} wrong)");
            var cat = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 600f), 10f), kind: TrailRules.TrailCatTrack) };
            Check(!Of(DPlan(DIn(cat, DerivedKinds.All)).Spots, SignKind.Closure).Any(), "TB-SD4e", "a cat track gets no rope");
        }

        private static void SdRopes()
        {
            var cases = new[] { (10f, 1, 12f), (19f, 1, 20f), (25f, 1, 30f), (45f, 2, 30f), (35f, 2, 20f), (70f, 3, 30f), (200f, 4, 30f) };
            bool ok = true;
            var got = new List<string>();
            foreach ((float w, int spans, float cls) in cases)
            {
                TrailSignRules.RopeLayout(w, out int s, out float c);
                ok &= s == spans && c == cls;
                got.Add($"{w}:{s}x{c}");
            }
            Check(ok, "TB-SD5a", $"spans and class by width: {string.Join(" ", got)}");
            var rope = new SignSpot { Kind = SignKind.Closure, Pos = new float2(0f, 100f), Yaw = math.PI, Trail = 0, Width = 45f };
            var parts = new List<SignPart>();
            TrailSignRules.PartsOf(rope, GradeScheme.NorthAmerican, p => 0.2f * p.x, parts);   // a 20 % cross slope
            float maxRoll = 0f;
            for (int k = 0; k < 2 && k < parts.Count; k++)
            {
                float3 up = math.mul(parts[k].Rot, new float3(0f, 1f, 0f));
                maxRoll = math.max(maxRoll, math.acos(math.clamp(up.y, -1f, 1f)));
            }
            Check(parts.Count == 3 && parts[0].Prefab == TrailSignRules.Rope30 && parts[1].Prefab == TrailSignRules.Rope30 &&
                  parts[2].Prefab == TrailSignRules.ClosedPlateNa && maxRoll > 0.15f && maxRoll <= TrailSignRules.RopeRollMax + 1e-3f, "TB-SD5b",
                $"45 m: two 30 m spans rolled to the slope ({maxRoll:F3} rad) and the CLOSED plate: {string.Join(", ", parts.Select(p => p.Prefab))}");
            parts.Clear();
            TrailSignRules.PartsOf(rope, GradeScheme.European, null, parts);
            Check(parts.Count == 3 && parts[2].Prefab == TrailSignRules.ClosedPlateEu, "TB-SD5c", "the European set: the orange X plate");
            // T355b2 (A2 call 4): the plate takes the middle span's roll and height. One span on a 20 deg cross slope; two spans (the joint)
            float slope = math.tan(math.radians(20f));
            var one = new SignSpot { Kind = SignKind.Closure, Pos = new float2(0f, 100f), Yaw = math.PI, Trail = 0, Width = 10f };
            parts.Clear();
            TrailSignRules.PartsOf(one, GradeScheme.NorthAmerican, p => 5f + slope * p.x, parts);
            float rollOf(quaternion q) => math.acos(math.clamp(math.mul(q, new float3(0f, 1f, 0f)).y, -1f, 1f));
            Check(parts.Count == 2 && Near(rollOf(parts[1].Rot), rollOf(parts[0].Rot), 1e-4f) && rollOf(parts[1].Rot) > 0.3f &&
                  Near(parts[1].Pos.y, parts[0].Pos.y, 1e-4f) && Near(parts[1].Pos.y, 5f, 0.05f), "TB-SD5d",
                $"one span on 20 deg: the plate has the rope's roll ({rollOf(parts[1].Rot):F3} rad) and origin (y {parts[1].Pos.y:F3})");
            parts.Clear();
            TrailSignRules.PartsOf(rope, GradeScheme.NorthAmerican, p => 5f + slope * p.x, parts);
            Check(parts.Count == 3 && Near(rollOf(parts[2].Rot), 0.5f * (rollOf(parts[0].Rot) + rollOf(parts[1].Rot)), 1e-4f) &&
                  Near(parts[2].Pos.y, 0.5f * (parts[0].Pos.y + parts[1].Pos.y), 1e-4f), "TB-SD5e",
                "two spans: the plate at their joint takes the mean roll and height");
            // T355b2 (A2 M7): span class by terrain fit. A plane (any slope) fits its chord: the nominal layout. A hump 0.6 m high mid-span
            // misses the 30 m chord by more than 0.25 m at the inner poles: 12 m spans (the 12 m prefab, more of them)
            var wide = new SignSpot { Kind = SignKind.Closure, Pos = new float2(0f, 100f), Yaw = math.PI, Trail = 0, Width = 25f };
            TrailSignRules.RopeSpansFor(wide, p => 0.3f * p.x, out int ps, out float pc);
            TrailSignRules.RopeSpansFor(wide, p => 0.6f * math.exp(-p.x * p.x / 20f), out int hs, out float hc);
            TrailSignRules.RopeSpansFor(wide, null, out int ns, out float nc);
            Check(ps == 1 && pc == 30f && ns == 1 && nc == 30f && hc == 12f && hs == 3, "TB-SD5f",
                $"a plane keeps the 30 m span, a hump falls back to 12 m spans ({ps}x{pc} plane, {hs}x{hc} hump, {ns}x{nc} flat plan)");
            parts.Clear();
            TrailSignRules.PartsOf(wide, GradeScheme.NorthAmerican, p => 0.6f * math.exp(-p.x * p.x / 20f), parts);
            Check(parts.Count == 4 && parts.Take(3).All(p => p.Prefab == TrailSignRules.Rope12) && parts[3].Prefab == TrailSignRules.ClosedPlateNa, "TB-SD5g",
                $"the hump's parts: three Rope12 and the plate ({string.Join(", ", parts.Select(p => p.Prefab))})");
            // a 12 m class is already the finest: no fallback
            var small = new SignSpot { Kind = SignKind.Closure, Pos = new float2(0f, 100f), Yaw = math.PI, Trail = 0, Width = 9f };
            TrailSignRules.RopeSpansFor(small, p => 3f * math.exp(-p.x * p.x / 4f), out int ss, out float sc);
            Check(ss == 1 && sc == 12f, "TB-SD5h", "a 12 m span has no finer class to fall back to");
        }

        private static void SdMerge()
        {
            var merge = new List<SignTrail>
            {
                ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f)),
                ST(SL(new float2(200f, 0f), new float2(0f, 300f), 20f)),
            };
            SignPlanInput mIn = DIn(merge, DerivedKinds.Merge);
            SignSpot[] m = Of(DPlan(mIn).Spots, SignKind.Merge).ToArray();
            // the wall spot 30 m above lies in B's corridor (B comes in there): the nudge moves it out, on B's side
            Check(m.Length == 1 && m[0].Trail == Idx(mIn, merge[0].Shape) && math.distance(m[0].Pos, new float2(16.5f, 300f - TrailSignRules.MergeAboveM)) < 20f &&
                  m[0].Pos.x > 15f && !TrailRules.Hits(merge[1].Shape, m[0].Pos, 0f, out _) &&
                  Near(math.abs(m[0].Yaw), math.PI, 1e-3f), "TB-SD6a",
                $"one merge sign on A, about MergeAboveM above, on B's side (+x), out of B, facing uphill: {(m.Length > 0 ? m[0].Pos : float2.zero)}");
            SignSpot[] none = Of(DPlan(DIn(Branch(), DerivedKinds.Merge)).Spots, SignKind.Merge).ToArray();
            Check(none.Length == 0, "TB-SD6b", "a branch is no merge");
        }

        private static void SdCaution()
        {
            var t = new List<SignTrail>
            {
                ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f)),
                ST(SL(new float2(-200f, 300f), new float2(200f, 320f), 8f), kind: TrailRules.TrailCatTrack),
            };
            SignPlanInput cIn = DIn(t, DerivedKinds.Caution);
            SignSpot[] c = Of(DPlan(cIn).Spots, SignKind.Caution).ToArray();
            Check(c.Length == 1 && c[0].Trail == Idx(cIn, t[0].Shape) && Near(c[0].Pos.y, 310f - TrailSignRules.CautionCrossAboveM, 1.5f) && c[0].Pos.x > 15f, "TB-SD7a",
                $"one caution CautionCrossAboveM above the crossing, right wall: {(c.Length > 0 ? c[0].Pos : float2.zero)}");
            var one = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 600f), 30f)) };
            SignPlanInput input = DIn(one, DerivedKinds.Caution);
            input.Lines.Add(new float4(5f, 400f, 300f, 400f));   // a lift line; its west end a tower inside the piste
            input.Stations.Add(new float2(300f, 400f));
            SignSpot[] tw = Of(DPlan(input).Spots, SignKind.Caution).ToArray();
            Check(tw.Length == 1 && Near(tw[0].Pos.x, 0f, 0.01f) && Near(tw[0].Pos.y, 400f - TrailSignRules.CautionTowerAboveM, 0.5f), "TB-SD7b",
                $"a tower inside the piste: one caution on the center line above it: {(tw.Length > 0 ? tw[0].Pos : float2.zero)}");
        }

        private static void SdSlow()
        {
            var t = new List<SignTrail>
            {
                ST(SL(new float2(-300f, -900f), new float2(-20f, 0f), 25f)),
                ST(SL(new float2(0f, -500f), new float2(0f, 0f), 25f)),
                ST(SL(new float2(300f, -700f), new float2(20f, 0f), 25f)),
            };
            SignPlanInput input = DIn(t, DerivedKinds.Slow);
            input.Lifts.Add(new SignLift { Base = new float2(0f, 60f), Axis = new float2(0f, 1f), HasBase = true, Complete = true });
            input.Stations.Add(new float2(0f, 60f));
            SignSpot[] s = Of(DPlan(input).Spots, SignKind.Slow).ToArray();
            int[] want = { Idx(input, t[0].Shape), Idx(input, t[2].Shape) };   // the two longest
            Check(s.Length == TrailSignRules.SlowPerBase && s.Select(x => x.Trail).OrderBy(x => x).SequenceEqual(want.OrderBy(x => x)), "TB-SD8a",
                $"three trails at one base: {TrailSignRules.SlowPerBase} banners on the longest: {string.Join(",", s.Select(x => x.Trail))}");
            SignPlanInput few = DIn(t.Take(2).ToList(), DerivedKinds.Slow);
            few.Lifts.Add(new SignLift { Base = new float2(0f, 60f), Axis = new float2(0f, 1f), HasBase = true, Complete = true });
            Check(!Of(DPlan(few).Spots, SignKind.Slow).Any(), "TB-SD8b", "two separate trails at a base: no slow zone");
        }

        private static void SdDensity()
        {
            // a 150 m trail: budget 1; a trailhead and a closure want it: the closure wins
            var t = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 150f), 30f)) };
            SignPlanResult r = DPlan(DIn(t, DerivedKinds.Trailhead | DerivedKinds.Closure));
            Check(Of(r.Spots, SignKind.Closure).Count() == 1 && !Of(r.Spots, SignKind.Trailhead).Any() && r.Report.DerivedCapped == 1 &&
                  Of(r.Spots, SignKind.Difficulty).Any(), "TB-SD9a", "budget 1: the closure first; the trailhead capped, its marker stays");
            // two such trails in one area: budget 3 for 2 x 2 candidates; in two areas: 1 each
            var two = new List<SignTrail>
            {
                ST(SL(new float2(0f, 0f), new float2(0f, 150f), 30f)),
                ST(SL(new float2(500f, 0f), new float2(500f, 150f), 30f)),
            };
            SignPlanResult same = DPlan(DIn(two, DerivedKinds.Trailhead | DerivedKinds.Closure));
            int sameN = same.Spots.Count(s => IsDerivedKind(s.Kind));
            two[1] = InArea(two[1], 2);
            two[0] = InArea(two[0], 1);
            SignPlanResult split = DPlan(DIn(two, DerivedKinds.Trailhead | DerivedKinds.Closure));
            int splitN = split.Spots.Count(s => IsDerivedKind(s.Kind));
            Check(sameN == 3 && splitN == 2 && Of(split.Spots, SignKind.Closure).Count() == 2, "TB-SD9b",
                $"one area 300 m: 3 signs ({sameN}); two areas of 150 m: one each, the ropes ({splitN})");
            // a long trail: no cap
            var longT = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 1200f), 30f)) };
            SignPlanResult lr = DPlan(DIn(longT, DerivedKinds.All));
            Check(lr.Report.DerivedCapped == 0 && Of(lr.Spots, SignKind.Trailhead).Count() == 1 && Of(lr.Spots, SignKind.Closure).Count() == 1, "TB-SD9c",
                "1.2 km: the trailhead and the rope, nothing capped");
        }

        private static void SdDigits()
        {
            var t = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 1200f), 30f)) };
            t[0] = Num(t[0], 12);
            SignPlanResult eu = DPlan(DIn(t, DerivedKinds.DiscDigits, GradeScheme.European));
            SignSpot[] discs = Of(eu.Spots, SignKind.Difficulty).ToArray();
            Check(discs.Length >= 2 && discs.All(d => d.Number == 12) && eu.Report.DiscNumbers == discs.Length, "TB-SD10a",
                $"European: every disc carries 12 ({discs.Length} discs)");
            SignPlanResult na = DPlan(DIn(t, DerivedKinds.DiscDigits, GradeScheme.NorthAmerican));
            Check(na.Spots.All(s => s.Number == 0) && na.Report.DiscNumbers == 0, "TB-SD10b", "North American: no digits");
            var parts = new List<SignPart>();
            TrailSignRules.PartsOf(discs[0], GradeScheme.European, null, parts);
            Check(parts.Count == 3 && parts[0].Prefab == TrailSignRules.MarkerDisc && parts[1].Prefab == "SkiNumTileT4N1" && parts[2].Prefab == "SkiNumTileT4N2",
                "TB-SD10c", $"the disc, then T4 1 and 2 (no Blank): {string.Join(", ", parts.Select(p => p.Prefab))}");
            // facing +Z (yaw 0): the first digit sits at +X (the reader's left), the second at -X
            var face = new SignSpot { Kind = SignKind.Difficulty, Style = SignStyle.EuBlue, Pos = float2.zero, Yaw = 0f, Number = 12 };
            parts.Clear();
            TrailSignRules.PartsOf(face, GradeScheme.European, null, parts);
            Check(parts.Count == 3 && parts[1].Pos.x > parts[2].Pos.x && Near(parts[1].Pos.y, 2.0f, 1e-3f) && parts[1].Pos.z > 0.05f, "TB-SD10d",
                "text toward the reader's right, on the disc's front face");
            var th = new SignSpot { Kind = SignKind.Trailhead, Style = SignStyle.EuRed, Pos = float2.zero, Yaw = 0f, Number = 7 };
            parts.Clear();
            TrailSignRules.PartsOf(th, GradeScheme.European, p => 100f, parts);
            Check(parts.Count == 3 && parts[0].Prefab == TrailSignRules.TrailheadPrefab && parts[1].Prefab == JunctionSignRules.TrailheadPlateDisc &&
                  parts[1].Variation == Array.IndexOf(TrailSignRules.EuDiscColors, SignStyle.EuRed) && parts[1].Variations == 5 &&
                  parts[2].Prefab == "SkiNumTileT5N7" && Near(parts[0].Pos.y, 100f, 1e-3f) && !parts.Any(p => p.Prefab.Contains("T3")),
                "TB-SD10e", $"trailhead: header, the trailhead disc (EU red row), T5 7, no Blank: {string.Join(", ", parts.Select(p => p.Prefab))}");
            // T355b2 (A2 items 1-3): the socket and window of the 2.50 m header, 0.14 m cells, the trailhead's own plate per style
            var th12 = new SignSpot { Kind = SignKind.Trailhead, Style = SignStyle.NaBlue, Pos = float2.zero, Yaw = 0f, Number = 12 };
            parts.Clear();
            TrailSignRules.PartsOf(th12, GradeScheme.NorthAmerican, null, parts);
            Check(parts.Count == 4 && parts[1].Prefab == JunctionSignRules.TrailheadPlateSquare && Near(parts[1].Pos.x, 0.29f, 1e-4f) && Near(parts[1].Pos.y, 2.5f, 1e-4f) &&
                  parts[2].Prefab == "SkiNumTileT5N1" && parts[3].Prefab == "SkiNumTileT5N2" && Near(parts[2].Pos.x - parts[3].Pos.x, 0.14f, 1e-4f) &&
                  Near(0.5f * (parts[2].Pos.x + parts[3].Pos.x), -0.27f, 1e-4f) && Near(parts[2].Pos.y, 2.5f, 1e-4f), "TB-SD10f",
                "NA: Square plate at (0.29, 2.50), two T5 digits 0.14 apart centered on the window (-0.27, 2.50)");
            var styles = new[] { SignStyle.NaGreen, SignStyle.NaBlue, SignStyle.NaBlack, SignStyle.NaDouble, SignStyle.EuGreen, SignStyle.EuBlue, SignStyle.EuRed, SignStyle.EuBlack, SignStyle.EuRoute };
            string[] wantPlate =
            {
                JunctionSignRules.TrailheadPlateCircle, JunctionSignRules.TrailheadPlateSquare, JunctionSignRules.TrailheadPlateDiamond, JunctionSignRules.TrailheadPlateDouble,
                JunctionSignRules.TrailheadPlateDisc, JunctionSignRules.TrailheadPlateDisc, JunctionSignRules.TrailheadPlateDisc, JunctionSignRules.TrailheadPlateDisc, JunctionSignRules.TrailheadPlateDisc,
            };
            bool plates = true;
            for (int i = 0; i < styles.Length; i++)
                plates &= JunctionSignRules.TrailheadPlateOf(styles[i], out int v, out int vs) == wantPlate[i] && (i < 4 ? v == -1 : v == i - 4 && vs == 5);
            Check(plates && JunctionSignRules.TrailheadPlateOf(SignStyle.None, out _, out _) == null &&
                  JunctionSignRules.TrailheadPlates.All(TrailSignRules.DerivedPrefabs.Contains), "TB-SD10g",
                "NaGreen / Blue / Black / Double: Circle / Square / Diamond / Double; the five EU styles: the Disc with its row; unrated none");
            // T355b2 (A2 H1): the name strip only when asked (Write Everywhere names and a named trail), never in front of the plate or digits
            parts.Clear();
            TrailSignRules.PartsOf(th12, GradeScheme.NorthAmerican, null, parts, true);
            SignPart strip = parts.FirstOrDefault(p => p.Role == SignPartRole.NameStrip);
            Check(parts.Count == 5 && strip.Prefab == TrailSignRules.TrailheadNameStrip && parts.Count(p => p.Prefab == TrailSignRules.TrailheadNameStrip) == 1 &&
                  math.all(strip.Pos == parts[0].Pos), "TB-SD10h", "with names: the strip at the header's origin (one extra part); without: none (TB-SD10f)");
        }

        private static void SdLayout()
        {
            SignPlanInput all = ShuffleLayout(null, out _);
            all.Derived = DerivedKinds.All;
            all.Lodges.Add(new SignLodge { Door = new float2(945f, 720f), Name = "Summit Lodge" });
            for (int i = 0; i < all.Trails.Count; i++)
                all.Trails[i] = Num(all.Trails[i], i + 1);
            SignPlanResult r = DPlan(all);
            int[] d = r.Report.Derived;
            Console.WriteLine($"REPORT TB-SD11: {d[(int)SignKind.Trailhead]} trailhead(s), {d[(int)SignKind.Closure]} rope set(s), {d[(int)SignKind.Slow]} slow, " +
                              $"{d[(int)SignKind.Merge]} merge, {d[(int)SignKind.Caution]} caution; capped {r.Report.DerivedCapped}, blocked {r.Report.DerivedBlocked}, " +
                              $"relaxed {r.Report.DerivedRelaxed}, poles dropped {r.Report.PolesDropped}, markers replaced {r.Report.MarkersReplaced}; " +
                              $"lodge rows {r.Junctions.LodgeRows}");
            List<SignTrail> trails = all.Trails;
            var bad = new List<string>();
            foreach (SignSpot s in r.Spots)
            {
                if (!IsDerivedKind(s.Kind) || s.Kind == SignKind.Closure)
                    continue;
                for (int o = 0; o < trails.Count; o++)
                    if (o != s.Trail && TrailRules.Hits(trails[o].Shape, s.Pos, 0f, out _))
                        bad.Add($"{s.Kind} in trail {o}");
                foreach (float4 l in all.Lines)
                    if (math.distance(s.Pos, l.xy) < TrailSignRules.PoleTowerClearM || math.distance(s.Pos, l.zw) < TrailSignRules.PoleTowerClearM)
                        bad.Add($"{s.Kind} by a tower");
            }
            Check(bad.Count == 0 && d[(int)SignKind.Trailhead] >= 2 && d[(int)SignKind.Closure] >= 3, "TB-SD11a",
                $"every kind on: trailheads and ropes stand, no wall sign inside a trail or by a tower: {string.Join("; ", bad)}");
            Check(r.Junctions.Unsigned.Count == 0, "TB-SD11b", $"every decision point signed: {string.Join(" | ", r.Junctions.UnsignedWhy)}");
            string want = DFingerprint(r);
            // the numbers follow the trails (by start point), not the input order; PlanAll sorted all.Trails in place
            var numbers = new Dictionary<string, int>();
            foreach (SignTrail st in all.Trails)
                numbers[Start(st)] = st.SignNumber;
            int same = 0;
            var rng = new Random(355);
            for (int k = 0; k < 8; k++)
            {
                SignPlanInput x = ShuffleLayout(rng, out _);
                x.Derived = DerivedKinds.All;
                x.Lodges.Add(new SignLodge { Door = new float2(945f, 720f), Name = "Summit Lodge" });
                // the numbers follow the trails, not the shuffled order
                for (int i = 0; i < x.Trails.Count; i++)
                {
                    SignTrail st = x.Trails[i];
                    x.Trails[i] = Num(st, numbers[Start(st)]);
                }
                if (DFingerprint(DPlan(x)) == want)
                    same++;
            }
            Check(same == 8, "TB-SD11c", $"8 shuffled input orders plan the identical derived result: {same} of 8");
        }

        private static void SdUphill()
        {
            Func<float2, float> fall = p => 2000f - p.y;   // the top at y 0, the fall line +y
            SignPlanInput Make(bool uphill, Func<float2, float> h)
            {
                SignTrail tr = Num(ST(uphill ? SL(new float2(0f, 1200f), new float2(0f, 0f), 30f) : SL(new float2(0f, 0f), new float2(0f, 1200f), 30f)), 7);
                SignPlanInput pin = DIn(new List<SignTrail> { tr }, DerivedKinds.All);
                pin.ParkGates.Add(new ParkGateSlot { Trail = 0, AtM = uphill ? 1000f : 200f, Size = 2 });
                pin.Height = h;
                return pin;
            }
            SignPlanResult down = DPlan(Make(false, fall)), up = DPlan(Make(true, fall));
            string fd = DFingerprint(down), fu = DFingerprint(up);
            Check(fd == fu && down.Spots.Count > 0, "TB-SD13a", $"an uphill-drawn trail plans as drawn downhill ({down.Spots.Count} spots{(fd == fu ? "" : ": differs")})");
            SignSpot[] th = Of(up.Spots, SignKind.Trailhead).ToArray();
            SignSpot[] gate = Of(up.Spots, SignKind.ParkGate).ToArray();
            Check(th.Length == 1 && Near(th[0].Pos.y, TrailSignRules.DifficultyInM, 0.01f) && Near(math.abs(th[0].Yaw), math.PI, 1e-3f) &&
                  gate.Length == 1 && Near(gate[0].Pos.y, 200f, 0.01f), "TB-SD13b",
                $"the uphill-drawn trail's trailhead at the top facing uphill, its park gate at the drawn slot's spot (y 200): {(th.Length > 0 ? th[0].Pos : float2.zero)} / {(gate.Length > 0 ? gate[0].Pos : float2.zero)}");
            // the drawn order stays without a height (null: flat) and on flat ground: the old plan (its trailhead at the drawn first point)
            SignPlanResult noH = DPlan(Make(true, null)), flat = DPlan(Make(true, p => 100f));
            SignSpot[] th0 = Of(noH.Spots, SignKind.Trailhead).ToArray();
            Check(DFingerprint(noH) == DFingerprint(flat) && th0.Length == 1 && th0[0].Pos.y > 1100f, "TB-SD13c",
                "no height and flat ground keep the drawn order (the trailhead at the drawn first point)");
            // the plan reverses a copy: the input shape (the saved one) keeps the drawn order
            SignPlanInput keep = Make(true, fall);
            TrailShape drawn = keep.Trails[0].Shape;
            DPlan(keep);
            Check(drawn.Pos[0].y > 1100f && !ReferenceEquals(keep.Trails[0].Shape, drawn), "TB-SD13d", "the plan reverses a copy: the drawn shape keeps its order");
            Check(TrailRules.DrawnUphill(1f, 2f) && !TrailRules.DrawnUphill(2f, 1f) && !TrailRules.DrawnUphill(1f, 1f) &&
                  !TrailRules.DrawnUphill(float.NaN, 2f) && !TrailRules.DrawnUphill(1f, float.NaN), "TB-SD13e", "DrawnUphill: first lower than last; NaN keeps the order");
        }

        private static void SdParkGate()
        {
            var t = new List<SignTrail> { ST(SL(new float2(0f, 0f), new float2(0f, 1200f), 30f)) };
            SignPlanInput input = DIn(t, DerivedKinds.ParkGate);
            input.ParkGates.Add(new ParkGateSlot { Trail = 0, AtM = 200f });
            SignSpot[] g = Of(DPlan(input).Spots, SignKind.ParkGate).ToArray();
            Check(g.Length == 1 && Near(g[0].Pos.y, 200f, 0.01f) && g[0].Pos.x > 15f, "TB-SD12a", "one gate on the right wall at the slot");
            Check(!Of(DPlan(DIn(t, DerivedKinds.All)).Spots, SignKind.ParkGate).Any(), "TB-SD12b", "no slot, no gate");
            // T355c: the size letter rides in SignSpot.Number and picks the gate prefab (no size reads S)
            SignPlanInput large = DIn(t, DerivedKinds.ParkGate);
            large.ParkGates.Add(new ParkGateSlot { Trail = 0, AtM = 200f, Size = 3 });
            SignSpot[] gl = Of(DPlan(large).Spots, SignKind.ParkGate).ToArray();
            var gp = new List<SignPart>();
            if (gl.Length == 1)
                TrailSignRules.PartsOf(gl[0], GradeScheme.NorthAmerican, null, gp);
            Check(gl.Length == 1 && gl[0].Number == 3 && gp.Count == 1 && gp[0].Prefab == TrailSignRules.ParkGateL && g.Length == 1 && g[0].Number == 1,
                "TB-SD12c", "a large park's gate is SkiParkGateL; a slot without a size reads S");
            // r17 (test slot 11 FAIL 1): PlanAll reorders the trails into the canonical order; each gate must follow its own trail. Two parks
            // (S on the trail at x 0, L on the trail at x 500) in both input orders: one of them is the reverse of the canonical order.
            var west = ST(SL(new float2(0f, 0f), new float2(0f, 1200f), 30f));
            var east = ST(SL(new float2(500f, 0f), new float2(500f, 1200f), 30f));
            bool follow = true;
            bool reordered = false;
            var why = new List<string>();
            foreach (bool westFirst in new[] { true, false })
            {
                var two = westFirst ? new List<SignTrail> { west, east } : new List<SignTrail> { east, west };
                SignPlanInput pin = DIn(two, DerivedKinds.ParkGate);
                pin.ParkGates.Add(new ParkGateSlot { Trail = westFirst ? 0 : 1, AtM = 200f, Size = 1 });
                pin.ParkGates.Add(new ParkGateSlot { Trail = westFirst ? 1 : 0, AtM = 300f, Size = 3 });
                SignPlanResult pr = DPlan(pin);
                if (pr.TrailOrder.Length == 2 && pr.TrailOrder[0] == 1)
                    reordered = true;
                SignSpot[] gs = Of(pr.Spots, SignKind.ParkGate).ToArray();
                SignSpot s1 = gs.FirstOrDefault(x => x.Number == 1), s3 = gs.FirstOrDefault(x => x.Number == 3);
                bool ok = gs.Length == 2 && s1.Pos.x > 0f && s1.Pos.x < 100f && Near(s1.Pos.y, 200f, 0.01f) &&
                          s3.Pos.x > 500f && s3.Pos.x < 600f && Near(s3.Pos.y, 300f, 0.01f);
                if (!ok)
                    why.Add(string.Format(CultureInfo.InvariantCulture, "{0} first: {1}", westFirst ? "west" : "east",
                        string.Join(", ", gs.Select(x => $"size {x.Number} at ({x.Pos.x:F0}, {x.Pos.y:F0})"))));
                follow &= ok;
            }
            Check(follow && reordered, "TB-SD12d",
                $"two parks in both input orders (one the reverse of the canonical order): each gate on its own trail {string.Join("; ", why)}");
        }

        private static void JsLodgeRows()
        {
            SignPlanInput on = ShuffleLayout(null, out _);
            on.Derived = DerivedKinds.Lodge;
            on.Lodges.Add(new SignLodge { Door = new float2(945f, 720f), Name = "Summit Lodge" });
            on.Lodges.Add(new SignLodge { Door = new float2(5000f, 5000f), Name = "Far Lodge" });
            SignPlanResult r = DPlan(on);
            var withLodge = r.Junctions.Gantries.Where(g => g.Front.Concat(g.Back).Any(x => x.Kind == RowKind.Lodge)).ToArray();
            bool order = withLodge.All(g =>
            {
                foreach (List<BladeRow> face in new[] { g.Front, g.Back })
                {
                    int last = -1;
                    foreach (BladeRow x in face)
                    {
                        int rank = x.Kind == RowKind.Lift ? 0 : x.Kind == RowKind.Lodge ? 1 : 2;
                        if (rank < last)
                            return false;
                        last = rank;
                    }
                }
                return true;
            });
            BladeRow lr = withLodge.Length > 0 ? withLodge[0].Front.Concat(withLodge[0].Back).First(x => x.Kind == RowKind.Lodge) : default;
            Check(withLodge.Length >= 1 && order && r.Junctions.LodgeRows >= 1 && lr.Name == "Summit Lodge" && r.Junctions.Gantries.All(g => g.BladeRows == 3) &&
                  on.Lodges[lr.Target].Name == "Summit Lodge", "TB-JS25a",
                $"a lodge row on {withLodge.Length} gantr(ies), lifts then lodges then trails, three color rows, the far lodge none");
            var parts = new List<SignPart>();
            if (withLodge.Length > 0)
                JunctionSignRules.Parts(withLodge[0], 0f, parts);
            SignPart blade = parts.FirstOrDefault(p => p.Role == SignPartRole.Blade && p.Variation == (int)RowKind.Lodge);
            Check(blade.Prefab != null && blade.Variations == 3 && parts.Any(p => p.Prefab == JunctionSignRules.PlateLodge) &&
                  blade.Prefab.Contains("Lift") && !blade.Prefab.Contains("Trail"), "TB-JS25b",
                "the lodge blade is the Lift object prefab at color row 2 of 3 and carries the lodge plate (T355b2)");
            SignPlanInput off = ShuffleLayout(null, out _);
            off.Lodges.Add(new SignLodge { Door = new float2(945f, 720f), Name = "Summit Lodge" });
            SignPlanResult ro = DPlan(off);
            Check(ro.Junctions.LodgeRows == 0 && ro.Junctions.Gantries.All(g => g.BladeRows == 2 && !g.Front.Concat(g.Back).Any(x => x.Kind == RowKind.Lodge)),
                "TB-JS25c", "lodge art off: no lodge row, two color rows");
            var rows = new List<BladeRow>
            {
                new BladeRow { Kind = RowKind.Trail, Band = 0, Name = "B" }, new BladeRow { Kind = RowKind.Lodge, Name = "L" },
                new BladeRow { Kind = RowKind.Lift, Name = "C" },
            };
            rows.Sort(JunctionSignRules.Compare);
            Check(rows[0].Kind == RowKind.Lift && rows[1].Kind == RowKind.Lodge && rows[2].Kind == RowKind.Trail, "TB-JS25d", "Compare: lift, lodge, trail");
        }

        private static void JsSashes()
        {
            var g = new GantryPlan { Kind = GantryKind.G18, Width = 16, Pos = float2.zero, Yaw = 0f, BladeRows = 3 };
            g.Front.Add(new BladeRow { Kind = RowKind.Lift, Target = 0, Side = BladeSide.L });
            g.Front.Add(new BladeRow { Kind = RowKind.Lodge, Target = 0, Side = BladeSide.L });
            g.Front.Add(new BladeRow { Kind = RowKind.Trail, Target = 3, Side = BladeSide.R, Style = SignStyle.NaBlue });
            g.Front.Add(new BladeRow { Kind = RowKind.Trail, Target = 4, Side = BladeSide.C, Style = SignStyle.NaGreen });
            var parts = new List<SignPart>();
            JunctionSignRules.Parts(g, 0f, parts, r => true);
            SignPart[] sashes = parts.Where(p => p.Role == SignPartRole.Sash).ToArray();
            SignPart blade2 = parts.First(p => p.Role == SignPartRole.Blade && p.Row == 2);
            Check(sashes.Length == 2 && sashes.All(s => s.Prefab == JunctionSignRules.Sash16) && sashes.Select(s => s.Row).SequenceEqual(new[] { 2, 3 }) &&
                  Near(sashes[0].Pos.z - blade2.Pos.z, JunctionSignRules.SashZ, 1e-4f), "TB-JS26a",
                $"every closed trail blade a sash in front of it, no lift or lodge blade: {sashes.Length}");
            parts.Clear();
            JunctionSignRules.Parts(g, 0f, parts, r => r.Target == 4);
            Check(parts.Count(p => p.Role == SignPartRole.Sash) == 1, "TB-JS26b", "only the closed trail's blade");
            parts.Clear();
            JunctionSignRules.Parts(g, 0f, parts);
            Check(!parts.Any(p => p.Role == SignPartRole.Sash), "TB-JS26c", "no predicate: no sash (the parts of before T355b)");
            g.Width = 20;
            parts.Clear();
            JunctionSignRules.Parts(g, 0f, parts, r => true);
            Check(parts.Where(p => p.Role == SignPartRole.Sash).All(p => p.Prefab == JunctionSignRules.Sash20), "TB-JS26d", "a 20 m gantry: the wide sash");
        }
    }
}
