// T355c (T355-DESIGN section 2): the terrain park rules (TerrainParkRules.cs) and the saved feature (SkiTrailFeature.cs). Cases:
// - TB-PK1 placement: the grade window per size (S 8 %, M 14 %, L 20 % minimum, 45 % maximum), groomed only, on the trail, the width rule
//          (footprint W + 2 x WallClearM), the gap between features, the cap, the lift station and lift line clearances
// - TB-PK2 the halfpipe: 25-40 %, snow guns on the trail, a straight section, even ground
// - TB-PK3 Auto line: deterministic, only the band's picks, never a halfpipe, every pick passes Check against the rest, kept features kept
// - TB-PK4 Distribute (an edit's re-projection): an unchanged shape keeps every cm; a split sends each feature to its piece; a feature
//          whose footprint no longer ends on the trail or lies far from it is dropped; one placed by hand keeps its plan place
// - TB-PK5 money: PaidOf (negatives count 0), GeometryPaid, a removed feature's refund = what it paid
// - TB-PK6 the season rule (Stands): a park flag and an open trail; a halfpipe also needs snow guns and its snow; unknown kinds never stand
// - TB-PK7 park size, upkeep and the entrance gate's arc
// - TB-PK8 the tables: palette keys unique, PickOf round trip, a refusal key per reason, the gate prefabs equal TrailSignRules', the hub's
//          PARK_PICKS (bindings.ts) in palette order

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void ParkTests()
        {
            PkPlacement();
            PkPipe();
            PkAuto();
            PkDistribute();
            PkMoney();
            PkStands();
            PkSize();
            PkTables();
        }

        // a straight trail from (0, 0) down +y: the top is the first point
        private static TrailShape PkLine(float lengthM, float widthM) => TrailRules.Line(new float2(0f, 0f), new float2(0f, lengthM), widthM);

        // a plane falling along +y at pct percent
        private static Func<float2, float> PkPlane(float pct) => p => -p.y * pct / 100f;

        private static ParkItem PkItem(int pick, float atM, float lateralM = 0f)
        {
            ParkSpec s = TerrainParkRules.Palette[pick];
            return new ParkItem { Kind = s.Kind, Size = s.Size, AtM = atM, LateralM = lateralM, Paid = s.Price, Index = -1 };
        }

        private static ParkRefusal PkCheck(TrailShape s, int pick, float atM, Func<float2, float> h, IList<ParkItem> others = null,
            byte kind = TrailRules.TrailGroomed, int flags = TrailRules.FlagPark, IList<float2> stations = null, IList<float4> lines = null) =>
            TerrainParkRules.Check(s, TrailRules.Arc(s.Pos), kind, flags, h, others, -1, PkItem(pick, atM), stations, lines);

        private static void PkPlacement()
        {
            TrailShape s = PkLine(400f, 30f);
            // the grade window by size
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f)) == ParkRefusal.None, "TB-PK1a", "a small kicker fits at 10 %");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(5f)) == ParkRefusal.Flat, "TB-PK1a", "a small kicker at 5 % is too flat (8 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(50f)) == ParkRefusal.Steep, "TB-PK1a", "a small kicker at 50 % is too steep (45 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerM, 100f, PkPlane(12f)) == ParkRefusal.Flat, "TB-PK1b", "a medium kicker at 12 % is too flat (14 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerM, 100f, PkPlane(16f)) == ParkRefusal.None, "TB-PK1b", "a medium kicker fits at 16 %");
            Check(PkCheck(s, TerrainParkRules.PickKickerL, 100f, PkPlane(18f)) == ParkRefusal.Flat, "TB-PK1b", "a large kicker at 18 % is too flat (20 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerL, 100f, PkPlane(22f)) == ParkRefusal.None, "TB-PK1b", "a large kicker fits at 22 %");
            Check(PkCheck(s, TerrainParkRules.PickRail, 100f, null) == ParkRefusal.None, "TB-PK1b", "no terrain: the grade checks are skipped");
            // groomed only, on the trail
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), kind: TrailRules.TrailNatural) == ParkRefusal.NotGroomed, "TB-PK1c",
                "a natural trail is no terrain park");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 390f, PkPlane(10f)) == ParkRefusal.OffTrail, "TB-PK1c", "a footprint past the trail's end");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, -1f, PkPlane(10f)) == ParkRefusal.OffTrail, "TB-PK1c", "a takeoff above the trail's top");
            // the width rule: W + 2 x 1.5 m
            ParkSpec ks = TerrainParkRules.Palette[TerrainParkRules.PickKickerS];
            Check(Near(ks.MinTrailWidthM, ks.WidthM + 3f, 1e-4f), "TB-PK1d", $"min trail width {ks.MinTrailWidthM} != W + 3");
            Check(PkCheck(PkLine(400f, ks.MinTrailWidthM - 0.3f), TerrainParkRules.PickKickerS, 100f, PkPlane(10f)) == ParkRefusal.Narrow, "TB-PK1d",
                "a trail narrower than W + 2 x 1.5 m refuses the kicker");
            Check(PkCheck(PkLine(400f, ks.MinTrailWidthM + 0.3f), TerrainParkRules.PickKickerS, 100f, PkPlane(10f)) == ParkRefusal.None, "TB-PK1d",
                "a trail just wider than W + 2 x 1.5 m takes the kicker");
            // the gap: GapM of snow between a landing and the next takeoff
            var one = new List<ParkItem> { PkItem(TerrainParkRules.PickKickerS, 100f) };
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f + ks.LengthM + 5f, PkPlane(10f), one) == ParkRefusal.Gap, "TB-PK1e", "5 m after a landing is too close");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f + ks.LengthM + TerrainParkRules.GapM, PkPlane(10f), one) == ParkRefusal.None, "TB-PK1e",
                "GapM after a landing fits");
            TrailShape wide = PkLine(400f, 40f);
            var rail = new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 100f, 9f) };
            Check(TerrainParkRules.Check(wide, TrailRules.Arc(wide.Pos), TrailRules.TrailGroomed, TrailRules.FlagPark, PkPlane(10f), rail, -1,
                    PkItem(TerrainParkRules.PickBox, 100f, -9f), null, null) == ParkRefusal.None, "TB-PK1e", "a side-by-side line clear of the other fits");
            // the cap
            var many = Enumerable.Range(0, TerrainParkRules.MaxPerTrail).Select(i => PkItem(TerrainParkRules.PickRail, 5000f + i)).ToList();
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), many) == ParkRefusal.Cap, "TB-PK1f", $"{TerrainParkRules.MaxPerTrail} features is the cap");
            // lift stations and lift lines
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), stations: new List<float2> { new float2(15f, 110f) }) == ParkRefusal.Station,
                "TB-PK1g", "a lift station 11 m from the footprint");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), stations: new List<float2> { new float2(40f, 110f) }) == ParkRefusal.None,
                "TB-PK1g", "a lift station 36 m away is clear");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), lines: new List<float4> { new float4(-100f, 108f, 100f, 108f) }) == ParkRefusal.LiftLine,
                "TB-PK1g", "a lift line across the footprint");
        }

        private static void PkPipe()
        {
            TrailShape s = PkLine(500f, 40f);
            int guns = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(30f), flags: guns) == ParkRefusal.None, "TB-PK2a", "a halfpipe fits at 30 % with snow guns");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(30f)) == ParkRefusal.PipeGuns, "TB-PK2a", "a halfpipe needs snow guns on the trail");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(20f), flags: guns) == ParkRefusal.Flat, "TB-PK2b", "a halfpipe at 20 % is too flat (25 %)");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(42f), flags: guns) == ParkRefusal.Steep, "TB-PK2b", "a halfpipe at 42 % is too steep (40 %)");
            Check(PkCheck(PkLine(500f, 36f), TerrainParkRules.PickPipe, 100f, PkPlane(30f), flags: guns) == ParkRefusal.Narrow, "TB-PK2c",
                "a 36 m trail is too narrow for the 35.3 m halfpipe plus walls");
            // a bend: two legs 30 degrees apart, the pipe across the corner
            float2 corner = new float2(0f, 200f);
            float2 end = corner + 200f * new float2(math.sin(math.radians(30f)), math.cos(math.radians(30f)));
            TrailShape bent = Join(TrailRules.Line(new float2(0f, 0f), corner, 80f), TrailRules.Line(corner, end, 80f));
            Check(PkCheck(bent, TerrainParkRules.PickPipe, 150f, PkPlane(30f), flags: guns) == ParkRefusal.PipeBend, "TB-PK2d", "a halfpipe across a 30 degree bend");
            // uneven ground: a 2 m bump across the middle
            Func<float2, float> bumpy = p => -p.y * 0.3f + (math.abs(p.x) < 6f ? 2f : 0f);
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, bumpy, flags: guns) == ParkRefusal.PipeUneven, "TB-PK2e", "a 2 m ridge under the halfpipe");
        }

        private static TrailShape Join(TrailShape a, TrailShape b)
        {
            var j = new TrailShape(a.Count + b.Count - 1);
            for (int i = 0; i < a.Count; i++)
            {
                j.Pos[i] = a.Pos[i];
                j.Width[i] = a.Width[i];
            }
            for (int i = 1; i < b.Count; i++)
            {
                j.Pos[a.Count - 1 + i] = b.Pos[i];
                j.Width[a.Count - 1 + i] = b.Width[i];
            }
            return j;
        }

        private static void PkAuto()
        {
            TrailShape s = PkLine(600f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            var first = new List<ParkItem>();
            var second = new List<ParkItem>();
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Blue, PkPlane(18f), null, null, null, first);
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Blue, PkPlane(18f), null, null, null, second);
            Check(first.Count >= 5, "TB-PK3a", $"Auto line placed {first.Count} features on a 600 m blue trail, want 5 or more");
            Check(first.Count == second.Count && first.Zip(second, (x, y) => x.Kind == y.Kind && x.Size == y.Size && x.AtM == y.AtM).All(b => b),
                "TB-PK3a", "two runs of Auto line differ");
            int[] picks = TerrainParkRules.AutoPicks(SlopeBand.Blue);
            Check(first.All(it => picks.Contains(TerrainParkRules.PickOf(it.Kind, it.Size))) && first.All(it => it.Kind != TerrainParkRules.KindPipe), "TB-PK3b",
                "a pick outside the band's list, or a halfpipe");
            bool allFit = true;
            for (int i = 0; i < first.Count; i++)
                allFit &= TerrainParkRules.Check(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, PkPlane(18f), first, i, first[i], null, null) == ParkRefusal.None;
            Check(allFit, "TB-PK3c", "an Auto line feature fails Check against the others");
            Check(first.Count > 0 && Near(first[0].AtM, TerrainParkRules.AutoFirstM, 0.01f), "TB-PK3c", "the first feature starts AutoFirstM down");
            // kept features stay; the new ones go around them
            var kept = new List<ParkItem> { PkItem(TerrainParkRules.PickBox, 200f) };
            var around = new List<ParkItem>();
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Blue, PkPlane(18f), kept, null, null, around);
            var all = kept.Concat(around).ToList();
            bool clear = true;
            for (int i = 0; i < all.Count; i++)
                clear &= TerrainParkRules.Check(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, PkPlane(18f), all, i, all[i], null, null) == ParkRefusal.None;
            Check(clear && around.All(it => it.Index == -1), "TB-PK3d", "Auto line overlapped a kept feature");
            var flat = new List<ParkItem>();
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Green, PkPlane(3f), null, null, null, flat);
            Check(flat.Count == 0, "TB-PK3e", $"Auto line on a 3 % slope placed {flat.Count}, want none (nothing fits)");
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailNatural, 0, SlopeBand.Blue, PkPlane(18f), null, null, null, flat);
            Check(flat.Count == 0, "TB-PK3e", "Auto line on a natural trail");
        }

        private static void PkDistribute()
        {
            TrailShape s = PkLine(400f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature>
            {
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickKickerS, 50f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickRail, 150f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickBox, 300f)),
            };
            SkiTrailFeature byHand = TerrainParkRules.ToSaved(s, arc, new ParkItem { Kind = TerrainParkRules.KindBoxWide, AtM = 240f, LateralM = 6f, Flags = TerrainParkRules.FeatureFlagLateral, Paid = 2000 });
            saved.Add(byHand);
            var kept = new[] { new List<SkiTrailFeature>(), new List<SkiTrailFeature>() };
            var dropped = new List<SkiTrailFeature>();
            TerrainParkRules.Distribute(saved, new[] { s }, new[] { kept[0] }, dropped);
            Check(dropped.Count == 0 && kept[0].Count == 4 && kept[0].Zip(saved, (a, b) => a.m_X == b.m_X && a.m_Z == b.m_Z && a.m_Paid == b.m_Paid).All(x => x),
                "TB-PK4a", "an unchanged shape moved or dropped a feature");
            // a split at 200 m: the kicker and the rail go to the top piece, the box and the hand-placed box to the bottom
            TrailShape top = TrailRules.Line(new float2(0f, 0f), new float2(0f, 200f), 30f), bottom = TrailRules.Line(new float2(0f, 200f), new float2(0f, 400f), 30f);
            TerrainParkRules.Distribute(saved, new[] { top, bottom }, kept, dropped);
            Check(kept[0].Count == 2 && kept[1].Count == 2 && dropped.Count == 0, "TB-PK4b",
                $"split: top {kept[0].Count}, bottom {kept[1].Count}, dropped {dropped.Count}; want 2, 2, 0");
            Check(kept[1].Any(f => f.m_X == byHand.m_X && f.m_Z == byHand.m_Z), "TB-PK4b", "the hand-placed feature lost its plan place");
            // a cut at 160 m: the rail's footprint (150 + 10 m) no longer ends on the top piece
            TrailShape shortTop = TrailRules.Line(new float2(0f, 0f), new float2(0f, 155f), 30f);
            TerrainParkRules.Distribute(saved, new[] { shortTop, null }, kept, dropped);
            Check(dropped.Count == 3 && kept[0].Count == 1, "TB-PK4c", $"cut at 155 m: kept {kept[0].Count}, dropped {dropped.Count}; want 1 and 3");
            // a moved trail: 100 m to the side, every feature dropped (refunded by the caller)
            TerrainParkRules.Distribute(saved, new[] { TrailRules.Line(new float2(100f, 0f), new float2(100f, 400f), 30f) }, new[] { kept[0] }, dropped);
            Check(dropped.Count == 4 && kept[0].Count == 0, "TB-PK4d", $"a trail 100 m away kept {kept[0].Count}");
            // a slight reshape (5 m sideways): on-lane features snap to the new spine and keep kind, paid and flags
            TerrainParkRules.Distribute(saved, new[] { TrailRules.Line(new float2(5f, 0f), new float2(5f, 400f), 30f) }, new[] { kept[0] }, dropped);
            Check(kept[0].Count == 4 && kept[0].Where(f => (f.m_Flags & TerrainParkRules.FeatureFlagLateral) == 0).All(f => f.m_X == 500), "TB-PK4e",
                "a 5 m shift: an on-lane feature did not move onto the new center line");
        }

        private static void PkMoney()
        {
            var fs = new List<SkiTrailFeature> { SkiTrailFeature.New(0, 0, 1, 0, 0, 1500), SkiTrailFeature.New(0, 0, 2, 0, 0, 2500), SkiTrailFeature.New(0, 0, 4, 0, 0, -7) };
            Check(TerrainParkRules.PaidOf(fs) == 4000 && TerrainParkRules.PaidOf(null) == 0, "TB-PK5a", $"PaidOf {TerrainParkRules.PaidOf(fs)}, want 4000");
            Check(TerrainParkRules.GeometryPaid(10000, 4000) == 6000 && TerrainParkRules.GeometryPaid(3000, 4000) == 0 && TerrainParkRules.GeometryPaid(5000, -10) == 5000,
                "TB-PK5b", "GeometryPaid");
            Check(TrailRules.Refund(fs[1].m_Paid) == 2500, "TB-PK5c", "a removed feature refunds what it paid");
            Check(TerrainParkRules.Palette.All(p => p.Price > 0 && p.Upkeep > 0), "TB-PK5d", "every feature has a price and an upkeep");
        }

        private static void PkStands()
        {
            int open = TrailRules.FlagPark | TrailRules.FlagOpen;
            Check(TerrainParkRules.Stands(open, TerrainParkRules.KindKicker, 0, false), "TB-PK6a", "a kicker on an open park trail stands");
            Check(!TerrainParkRules.Stands(TrailRules.FlagPark, TerrainParkRules.KindKicker, 0, true), "TB-PK6a", "a closed-by-snow trail stands nothing");
            Check(!TerrainParkRules.Stands(TrailRules.FlagOpen, TerrainParkRules.KindKicker, 0, true), "TB-PK6a", "no park flag, no feature");
            Check(TerrainParkRules.Stands(open | TrailRules.FlagClosed, TerrainParkRules.KindRailFlat, 0, false), "TB-PK6b", "the player's Close keeps the features");
            Check(!TerrainParkRules.Stands(open, TerrainParkRules.KindPipe, 0, true), "TB-PK6c", "a halfpipe without snow guns");
            Check(!TerrainParkRules.Stands(open | TrailRules.FlagSnowmaking, TerrainParkRules.KindPipe, 0, false), "TB-PK6c", "a halfpipe without its snow");
            Check(TerrainParkRules.Stands(open | TrailRules.FlagSnowmaking, TerrainParkRules.KindPipe, 0, true), "TB-PK6c", "a halfpipe with guns and snow");
            Check(!TerrainParkRules.Stands(open, 200, 0, true) && !TerrainParkRules.Stands(open, TerrainParkRules.KindKicker, 7, true), "TB-PK6d", "an unknown kind or size");
        }

        private static void PkSize()
        {
            Check(TerrainParkRules.SizeOf(new List<ParkItem>()) == 0, "TB-PK7a", "no features, size 0");
            Check(TerrainParkRules.SizeOf(new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 0f), PkItem(TerrainParkRules.PickBox, 50f) }) == 1, "TB-PK7a", "rails and boxes: S");
            Check(TerrainParkRules.SizeOf(new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 0f), PkItem(TerrainParkRules.PickKickerM, 50f) }) == 2, "TB-PK7a", "a medium kicker: M");
            Check(TerrainParkRules.SizeOf(new List<ParkItem> { PkItem(TerrainParkRules.PickPipe, 0f) }) == 3, "TB-PK7a", "a halfpipe: L");
            var items = new List<ParkItem> { PkItem(TerrainParkRules.PickKickerS, 60f), PkItem(TerrainParkRules.PickRail, 120f), new ParkItem { Kind = 200, AtM = 5f } };
            Check(TerrainParkRules.UpkeepOf(items) == TerrainParkRules.Palette[TerrainParkRules.PickKickerS].Upkeep + TerrainParkRules.Palette[TerrainParkRules.PickRail].Upkeep, "TB-PK7b",
                "upkeep sums the known features");
            Check(Near(TerrainParkRules.GateAtM(items), 60f - TerrainParkRules.GateAboveM, 1e-4f), "TB-PK7c", "the gate stands GateAboveM above the first known feature");
            Check(TerrainParkRules.GateAtM(new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 4f) }) == 0f && TerrainParkRules.GateAtM(null) < 0f, "TB-PK7c",
                "the gate never above the top; none without features");
        }

        private static void PkTables()
        {
            ParkSpec[] p = TerrainParkRules.Palette;
            Check(p.Select(x => x.Key).Distinct().Count() == p.Length && p.Select(x => x.Prefab).Distinct().Count() == p.Length, "TB-PK8a", "duplicate key or prefab");
            bool round = true;
            for (int i = 0; i < p.Length; i++)
                round &= TerrainParkRules.PickOf(p[i].Kind, p[i].Size) == i;
            Check(round && TerrainParkRules.PickOf(0, 0) == -1, "TB-PK8a", "PickOf does not round-trip the palette");
            bool keys = true;
            foreach (ParkRefusal r in Enum.GetValues(typeof(ParkRefusal)))
                keys &= r == ParkRefusal.None ? TerrainParkRules.RefusalKey(r) == null : !string.IsNullOrEmpty(TerrainParkRules.RefusalKey(r));
            Check(keys, "TB-PK8b", "a refusal without a key");
            Check(TerrainParkRules.GatePrefab(1) == TrailSignRules.ParkGateOf(1) && TerrainParkRules.GatePrefab(2) == TrailSignRules.ParkGateOf(2) &&
                  TerrainParkRules.GatePrefab(3) == TrailSignRules.ParkGateOf(3) && TerrainParkRules.GatePrefab(0) == null, "TB-PK8c", "the gate prefabs differ from TrailSignRules'");
            Check(p[TerrainParkRules.PickKickerS].GradeMinPct == 8f && p[TerrainParkRules.PickKickerM].GradeMinPct == 14f && p[TerrainParkRules.PickKickerL].GradeMinPct == 20f &&
                  p.Where(x => x.Kind != TerrainParkRules.KindPipe).All(x => x.GradeMaxPct == 45f) &&
                  p[TerrainParkRules.PickPipe].GradeMinPct == 25f && p[TerrainParkRules.PickPipe].GradeMaxPct == 40f, "TB-PK8d", "the grade windows (S 8, M 14, L 20, max 45; pipe 25-40)");
            string bindings = FindUp(Path.Combine("mod", "SkiResortUI", "src", "bindings.ts"));
            if (bindings == null)
            {
                Check(false, "TB-PK8e", "mod/SkiResortUI/src/bindings.ts not found above the test folder");
                return;
            }
            string line = File.ReadAllLines(bindings).FirstOrDefault(l => l.StartsWith("export const PARK_PICKS"));
            string want = "[" + string.Join(", ", p.Select(x => "\"" + x.Key + "\"")) + "]";
            Check(line != null && line.Contains(want), "TB-PK8e", $"bindings.ts PARK_PICKS is not {want}: {line}");
        }

        private static string FindUp(string rel)
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, rel);
                if (File.Exists(p))
                    return p;
            }
            for (DirectoryInfo d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, rel);
                if (File.Exists(p))
                    return p;
            }
            return null;
        }
    }
}
