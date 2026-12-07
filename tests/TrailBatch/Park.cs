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
// Critique v1 (2026-12-06):
// - TB-PK9  H1 the stand pass reads the LIVE flags: a season flip with no edit changes StandKey, stands nothing (no upkeep, no size) and
//          back; ParkFeatureSystem reads a trail's flags only through FlagsOf (source scan)
// - TB-PK10 H2 / L1 the height check: on a sagging slope the fitted height differs from the terrain for good, yet anchors taken from the
//          terrain at stand time never drift over many passes; a real terrain edit under the far end does
// - TB-PK11 M1 / L4 Revalidate: an untouched layout keeps everything; a narrowed trail drops the halfpipe; a slope edit drops a kicker out of
//          its window; a join of two full parks keeps MaxPerTrail; a natural kind and snow guns off keep the layout (stand rules, not edits)
// - TB-PK12 M3 the halfpipe masts (f: the keep distance, owned by TrailPropRules, is half the pipe spacing plus 1 m): PipeMastPoints = PipeDress' masts; a lit park trail's wall masts keep ParkMastKeepM off them, so no two
//          masts stand under MinSpacingM apart, and the rest of the trail keeps its wall masts; guns keep MastClearM off pipe masts
// - TB-PK13 flags: the pole and its cloth (FlagPole01 + FlagPole01_Clt) at each of the four corners; both names in AllPrefabs; r17 d: each cloth flies out of its
//          corner, 45 degrees off the axis (edge-on from the ends before)
// - TB-PK14 fix check M3: the pipe's masts and flags keep the dressing's clear rules: none within StationKeepOutM of a station, LineClearM of
//          a lift line, or on another trail; a flag and its cloth go together; ClearPoints drops the same mast points; a new station changes
//          the blockers key; the park pass and the Placer both call the rule
// - TB-PK15 fix check: a dormant layout (Off, or a natural trail) stands nothing, so it bills 0 upkeep and scores size 0; the pass skips a
//          trail without FlagPark and drops its standing; upkeep and size come from what stands
// r17 (test slot 11: trees inside the halfpipe and among the features):
// - TB-PK16 trees: a 1 m grid of trees around a kicker and a lit halfpipe with flags; every tree inside a footprint falls, none outside the
//          footprint plus TreeMarginM except within TreeDressM of a mast or flag, the count matches the grown boxes' area; the park pass
//          fells through the rule with the lift corridor's filter and the bulldozer's end state (source scan)
// r17 (test slot 11 FAIL 3: the hub's "Edit features" opened the stroke mode; a second click opened the park tool):
// - TB-PK17 the activeTool setter only stores the tool, and OnStartRunning's Closed() cleared ParkTarget: ActivatePark keeps the target in
//          m_ParkOnStart, OnStartRunning restores it after Closed() on a live trail, ParkClosed clears it (source scan)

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
            PkLive();
            PkDrift();
            PkRevalidate();
            PkMasts();
            PkFlags();
            PkClear();
            PkDormant();
            PkTrees();
            PkToolStart();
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

private static void PkLive()
        {
            TrailShape s = PkLine(400f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature>
            {
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickKickerS, 50f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickRail, 150f)),
            };
            List<ParkItem> items = TerrainParkRules.Items(s, saved);
            var pipe = new List<bool> { false, false };
            int cached = TrailRules.FlagPark | TrailRules.FlagOpen;   // what the trail cache holds from the last edit
            int[] live = { cached, TrailRules.FlagPark, TrailRules.FlagPark, cached };   // the snow model closes, stays closed, opens again
            var stood = new List<ParkItem>();
            ulong k0 = TerrainParkRules.StandKey(live[0], s, saved, items, pipe, false, 9);
            TerrainParkRules.StandPlan(live[0], items, pipe, stood, out int w0, out _);
            Check(stood.Count == 2 && w0 == 0 && TerrainParkRules.UpkeepOf(stood) > 0 && TerrainParkRules.SizeOf(stood) == 1, "TB-PK9a",
                "open: both features stand, with upkeep and size S");
            ulong k1 = TerrainParkRules.StandKey(live[1], s, saved, items, pipe, false, 9);
            TerrainParkRules.StandPlan(live[1], items, pipe, stood, out int w1, out _);
            Check(k1 != k0 && stood.Count == 0 && w1 == 2 && TerrainParkRules.UpkeepOf(stood) == 0 && TerrainParkRules.SizeOf(stood) == 0, "TB-PK9b",
                "closed by snow (no edit): a new key, nothing stands, no upkeep, size 0 (the score term 0)");
            ulong k2 = TerrainParkRules.StandKey(live[2], s, saved, items, pipe, false, 9);
            Check(k2 == k1, "TB-PK9c", "still closed: the same key (no re-stand every pass)");
            ulong k3 = TerrainParkRules.StandKey(live[3], s, saved, items, pipe, false, 9);
            TerrainParkRules.StandPlan(live[3], items, pipe, stood, out _, out _);
            Check(k3 == k0 && stood.Count == 2, "TB-PK9d", "open again: the first key, both stand");
            string sys = FindUp(Path.Combine("mod", "SkiResortMod", "Systems", "ParkFeatureSystem.cs"));
            if (sys == null)
            {
                Check(false, "TB-PK9e", "ParkFeatureSystem.cs not found above the test folder");
                return;
            }
            string src = File.ReadAllText(sys);
            int cacheReads = System.Text.RegularExpressions.Regex.Matches(src, @"\.Trail\.m_Flags").Count;
            Check(cacheReads == 1 && src.Contains("int flags = FlagsOf(e);") && src.Contains("TerrainParkRules.StandKey(flags,") &&
                  src.Contains("TerrainParkRules.StandPlan(flags,"), "TB-PK9e",
                $"ParkFeatureSystem must read trail flags live through FlagsOf only ({cacheReads} cache read(s) of .Trail.m_Flags, want 1: FlagsOf's fallback)");
        }

        private static void PkDrift()
        {
            TrailShape s = PkLine(400f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            // 30 % with a sag: the slope eases by 0.4 % a meter around y = 100 (a hollow under the kicker)
            Func<float2, float> sag = p => -0.3f * p.y + 0.002f * (p.y - 100f) * (p.y - 100f);
            ParkItem it = PkItem(TerrainParkRules.PickKickerL, 80f);
            ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
            Check(TerrainParkRules.Pose(s, arc, it, sag, out ParkPose pose), "TB-PK10a", "no pose");
            float gap = math.abs(pose.Pos.y - sag(pose.Pos.xz));
            Check(gap > TerrainParkRules.HeightDriftM, "TB-PK10a", $"the fit differs from the terrain at the takeoff by {gap:F2} m (the case of the bug needs > {TerrainParkRules.HeightDriftM} m)");
            var xz = new List<float2>();
            TerrainParkRules.Anchors(pose, spec.LengthM, xz);
            var y = xz.Select(a => sag(a)).ToList();
            Check(xz.Count == 3 && Near(math.distance(xz[2], xz[0]), spec.LengthM, 0.01f), "TB-PK10b", "three anchors: takeoff, middle, end");
            bool any = false;
            for (int pass = 0; pass < 10; pass++)
                any |= TerrainParkRules.Drifted(xz, y, sag);
            Check(!any, "TB-PK10c", "terrain anchors drifted with no terrain change (the park would re-stand every 60 s)");
            Check(TerrainParkRules.Drifted(new List<float2> { xz[0] }, new List<float> { pose.Pos.y }, sag), "TB-PK10c",
                "the old rule (the fitted height as the anchor) must read as drift here, or the case proves nothing");
            float2 far = xz[2];
            Func<float2, float> dug = p => sag(p) - (math.distance(p, far) < 3f ? 0.4f : 0f);
            Check(TerrainParkRules.Drifted(xz, y, dug), "TB-PK10d", "a 0.4 m terrain edit under the far end (L1: not only the takeoff) is a drift");
        }

        private static void PkRevalidate()
        {
            TrailShape s = PkLine(500f, 40f);
            float[] arc = TrailRules.Arc(s.Pos);
            int flags = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            var layout = new List<SkiTrailFeature>
            {
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickKickerS, 40f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickRail, 130f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickPipe, 250f)),
            };
            var kept = new List<SkiTrailFeature>(layout);
            var dropped = new List<SkiTrailFeature>();
            TerrainParkRules.Revalidate(s, flags, PkPlane(30f), null, null, kept, dropped);
            Check(kept.Count == 3 && dropped.Count == 0, "TB-PK11a", $"an untouched layout lost {dropped.Count} feature(s) to the re-check");
            // narrowed to 12 m: Distribute keeps all three (on the lane), the re-check drops the halfpipe (35 m wide)
            TrailShape narrow = PkLine(500f, 12f);
            var k1 = new[] { new List<SkiTrailFeature>() };
            TerrainParkRules.Distribute(layout, new[] { narrow }, k1, dropped);
            int moved = dropped.Count;
            TerrainParkRules.Revalidate(narrow, flags, PkPlane(30f), null, null, k1[0], dropped);
            Check(moved == 0 && dropped.Count == 1 && dropped[0].m_Kind == TerrainParkRules.KindPipe && k1[0].Count == 2, "TB-PK11b",
                $"narrowed to 12 m: {moved} off the corridor, {dropped.Count - moved} failed the re-check (want 0 and the halfpipe)");
            // the slope eased to 9 %: the halfpipe (25 %) and nothing else drops; the S kicker (8 %) and the rail stay
            kept = new List<SkiTrailFeature>(layout);
            dropped.Clear();
            TerrainParkRules.Revalidate(s, flags, PkPlane(9f), null, null, kept, dropped);
            Check(dropped.Count == 1 && dropped[0].m_Kind == TerrainParkRules.KindPipe && kept.Count == 2, "TB-PK11c", "a slope edit to 9 % drops only the halfpipe");
            // a natural trail and snow guns off: the stand rules' business, the layout stays
            kept = new List<SkiTrailFeature>(layout);
            dropped.Clear();
            TerrainParkRules.Revalidate(s, 0, PkPlane(30f), null, null, kept, dropped);
            Check(kept.Count == 3 && dropped.Count == 0, "TB-PK11d", "no park flag and no guns dropped a feature (dormant layouts are kept)");
            // L4: two full parks joined: 40 rails along 2 km, the first 30 kept
            TrailShape longS = PkLine(2000f, 30f);
            float[] la = TrailRules.Arc(longS.Pos);
            ParkSpec rail = TerrainParkRules.Palette[TerrainParkRules.PickRail];
            var many = new List<SkiTrailFeature>();
            for (int i = 0; i < 40; i++)
                many.Add(TerrainParkRules.ToSaved(longS, la, PkItem(TerrainParkRules.PickRail, 10f + i * (rail.LengthM + rail.GapM + 2f))));
            dropped.Clear();
            TerrainParkRules.Revalidate(longS, flags, PkPlane(15f), null, null, many, dropped);
            Check(many.Count == TerrainParkRules.MaxPerTrail && dropped.Count == 40 - TerrainParkRules.MaxPerTrail, "TB-PK11e",
                $"a join of 40 features kept {many.Count}, want the cap {TerrainParkRules.MaxPerTrail}");
            // cm rounding never drops a feature placed at the exact width limit
            ParkSpec ks = TerrainParkRules.Palette[TerrainParkRules.PickKickerS];
            TrailShape tight = PkLine(300f, ks.MinTrailWidthM + 0.004f);
            var edge = new List<SkiTrailFeature> { TerrainParkRules.ToSaved(tight, TrailRules.Arc(tight.Pos), PkItem(TerrainParkRules.PickKickerS, 60f)) };
            dropped.Clear();
            TerrainParkRules.Revalidate(tight, flags, PkPlane(15f), null, null, edge, dropped);
            Check(edge.Count == 1, "TB-PK11f", "a kicker at the exact width limit was dropped by the re-check (KeptSlackM)");
        }

        private static void PkMasts()
        {
            TrailShape s = PkLine(900f, 40f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature> { TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickPipe, 300f)) };
            int lit = TrailRules.FlagPark | TrailRules.FlagLights | TrailRules.FlagSnowmaking | TrailRules.FlagOpen;
            var pipeMasts = new List<float2>();
            TerrainParkRules.PipeMastPoints(s, saved, lit, pipeMasts);
            ParkItem it = TerrainParkRules.Items(s, saved)[0];
            ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
            TerrainParkRules.Pose(s, arc, it, PkPlane(30f), out ParkPose pose);
            var dress = new List<ParkDress>();
            TerrainParkRules.PipeDress(pose, spec.LengthM, true, null, null, dress);
            Check(pipeMasts.Count == dress.Count && pipeMasts.Count >= 4 && pipeMasts.Zip(dress, (a, d) => math.distance(a, d.Pos) < 0.01f).All(x => x), "TB-PK12a",
                $"PipeMastPoints ({pipeMasts.Count}) differ from PipeDress' masts ({dress.Count})");
            var none = new List<float2>();
            TerrainParkRules.PipeMastPoints(s, saved, lit & ~TrailRules.FlagLights, none);
            Check(none.Count == 0, "TB-PK12a", "an unlit trail has no pipe masts");
            var plan = new List<PlacedProp>();
            TrailPropRules.Plan(s, null, TrailRules.TrailGroomed, lit, 0, 0, 200, null, null, pipeMasts, plan);
            var wall = plan.Where(x => x.Class == RunPropDensityRules.ClassMast).Select(x => new float2(x.X, x.Z)).ToList();
            var guns = plan.Where(x => x.Class == RunPropDensityRules.ClassGun).Select(x => new float2(x.X, x.Z)).ToList();
            float nearest = wall.Count == 0 ? float.MaxValue : wall.Min(w => pipeMasts.Min(m => math.distance(w, m)));
            Check(nearest >= TerrainParkRules.ParkMastKeepM - 0.01f && TerrainParkRules.ParkMastKeepM > TrailPropRules.MinSpacingM, "TB-PK12b",
                $"a wall mast stands {nearest:F1} m from a pipe mast (keep {TerrainParkRules.ParkMastKeepM} m, above MinSpacingM {TrailPropRules.MinSpacingM})");
            Check(Math.Abs(TrailPropRules.ParkMastKeepM - (TerrainParkRules.MastSpacingM * 0.5f + 1f)) < 1e-4f, "TB-PK12f",
                $"TrailPropRules.ParkMastKeepM {TrailPropRules.ParkMastKeepM} is half the pipe mast spacing plus 1 m");
            var all = wall.Concat(pipeMasts).ToList();
            float minPair = float.MaxValue;
            for (int i = 0; i < all.Count; i++)
                for (int j = i + 1; j < all.Count; j++)
                    minPair = math.min(minPair, math.distance(all[i], all[j]));
            Check(minPair >= TrailPropRules.MinSpacingM, "TB-PK12c", $"two masts stand {minPair:F1} m apart (under MinSpacingM {TrailPropRules.MinSpacingM})");
            var plain = new List<PlacedProp>();
            TrailPropRules.Plan(s, null, TrailRules.TrailGroomed, lit, 0, 0, 200, null, null, null, plain);
            int plainMasts = plain.Count(x => x.Class == RunPropDensityRules.ClassMast);
            Check(wall.Count > 0 && wall.Count < plainMasts, "TB-PK12d", $"wall masts {wall.Count} with the pipe, {plainMasts} without: the rest of the trail keeps its own");
            float gunNear = guns.Count == 0 ? float.MaxValue : guns.Min(g => pipeMasts.Min(m => math.distance(g, m)));
            Check(gunNear >= TrailPropRules.MastClearM - 0.01f, "TB-PK12e", $"a gun stands {gunNear:F1} m from a pipe mast (MastClearM {TrailPropRules.MastClearM})");
        }

        private static void PkFlags()
        {
            string[] all = TerrainParkRules.AllPrefabs();
            Check(TerrainParkRules.FlagPrefabs.All(f => all.Contains(f) && all.Contains(TerrainParkRules.FlagCloth(f))) &&
                  TerrainParkRules.FlagCloth("FlagPole01") == "FlagPole01_Clt", "TB-PK13a", "a flag pole or its cloth missing from AllPrefabs");
            var pose = new ParkPose { Pos = new float3(0f, 0f, 0f), Axis = new float2(0f, 1f), GradePct = 30f, Rot = quaternion.identity };
            var d = new List<ParkDress>();
            TerrainParkRules.PipeDress(pose, 120f, false, "FlagPole01", "FlagPole01_Clt", d);
            var poles = d.Where(x => x.Prefab == "FlagPole01").ToList();
            var cloths = d.Where(x => x.Prefab == "FlagPole01_Clt").ToList();
            Check(poles.Count == 4 && cloths.Count == 4 && poles.Zip(cloths, (a, b) => math.distance(a.Pos, b.Pos) < 1e-4f).All(x => x) && d.All(x => !x.Mast),
                "TB-PK13b", "four poles, each with its cloth at the same place, no masts unlit");
            // r17 (slot 11: the cloth stood edge-on from the pipe's ends): each cloth flies out of its corner, 45 degrees off the axis
            // (|cos| to the axis 0.707, so it shows from the ends and the sides), away from the pipe's middle and away from the pipe
            float2 mid = pose.Pos.xz + pose.Axis * 60f;
            Check(cloths.All(c => math.abs(math.abs(math.dot(c.Fwd, pose.Axis)) - 0.7071f) < 0.01f && math.dot(c.Fwd, c.Pos - mid) > 0f) &&
                  poles.Zip(cloths, (a, b) => math.distance(a.Fwd, b.Fwd) < 1e-4f).All(x => x),
                "TB-PK13d", "a cloth not 45 degrees off the pipe's axis, not flying away from the pipe, or turned unlike its pole: " +
                string.Join(" ", cloths.Select(c => $"({c.Fwd.x:F2},{c.Fwd.y:F2})")));
            TerrainParkRules.PipeDress(pose, 120f, false, "FlagPole01", null, d);
            Check(d.Count == 4, "TB-PK13c", "a pole without its cloth loaded stands alone");
        }

        private static void PkClear()
        {
            var pose = new ParkPose { Pos = new float3(0f, 0f, 0f), Axis = new float2(0f, 1f), GradePct = 30f, Rot = quaternion.identity };
            var d = new List<ParkDress>();
            TerrainParkRules.PipeDress(pose, 120f, true, "FlagPole01", "FlagPole01_Clt", d);
            int all = d.Count, mastsAll = d.Count(x => x.Mast);
            Check(TerrainParkRules.ClearDress(d, null, null, null) == 0 && d.Count == all && mastsAll >= 4, "TB-PK14a", "nothing near: all dressing stands");
            ParkDress m0 = d.First(x => x.Mast);
            var st = new List<float2> { m0.Pos + new float2(TrailPropRules.StationKeepOutM - 1f, 0f) };
            var d1 = new List<ParkDress>(d);
            int n1 = TerrainParkRules.ClearDress(d1, st, null, null);
            Check(n1 >= 1 && d1.All(x => math.distance(x.Pos, st[0]) >= TrailPropRules.StationKeepOutM), "TB-PK14b",
                $"a station {TrailPropRules.StationKeepOutM - 1f} m from a mast: dropped {n1}, none left inside the keep-out");
            var line = new List<float4> { new float4(m0.Pos.x - 100f, m0.Pos.y + TerrainParkRules.LineClearM - 1f, m0.Pos.x + 100f, m0.Pos.y + TerrainParkRules.LineClearM - 1f) };
            var d2 = new List<ParkDress>(d);
            int n2 = TerrainParkRules.ClearDress(d2, null, line, null);
            Check(n2 >= 1 && !d2.Any(x => math.distance(x.Pos, m0.Pos) < 0.01f && x.Mast), "TB-PK14c", $"a lift line {TerrainParkRules.LineClearM - 1f} m from a mast: dropped {n2}");
            ParkDress f0 = d.First(x => x.Prefab == "FlagPole01");
            Func<float2, bool> other = q => math.distance(q, f0.Pos) < 0.5f;
            var d3 = new List<ParkDress>(d);
            int n3 = TerrainParkRules.ClearDress(d3, null, null, other);
            Check(n3 == 2 && !d3.Any(x => math.distance(x.Pos, f0.Pos) < 0.01f), "TB-PK14d", $"a flag on another trail: pole and cloth go together (dropped {n3}, want 2)");
            var pts = d.Where(x => x.Mast).Select(x => x.Pos).ToList();
            TerrainParkRules.ClearPoints(pts, st, line, null);
            var kept = new List<ParkDress>(d);
            TerrainParkRules.ClearDress(kept, st, line, null);
            var keptMasts = kept.Where(x => x.Mast).Select(x => x.Pos).ToList();
            Check(pts.Count == keptMasts.Count && pts.Zip(keptMasts, (a, b) => math.distance(a, b) < 1e-4f).All(x => x), "TB-PK14e",
                $"ClearPoints keeps {pts.Count} mast points, ClearDress {keptMasts.Count} masts: the Placer and the pass must agree");
            ulong k0 = TerrainParkRules.BlockersKey(7UL, null, null, 3), k1 = TerrainParkRules.BlockersKey(7UL, st, null, 3),
                k2 = TerrainParkRules.BlockersKey(7UL, null, line, 3), k3 = TerrainParkRules.BlockersKey(7UL, null, null, 4);
            Check(k0 != k1 && k0 != k2 && k0 != k3 && k0 == TerrainParkRules.BlockersKey(7UL, null, null, 3), "TB-PK14f",
                "a new station, lift line or trail edit changes the pipe's stand key");
            string pfs = FindUp("mod/SkiResortMod/Systems/ParkFeatureSystem.cs"), plc = FindUp("mod/SkiResortMod/Systems/SkiRunPropSystem.Placer.cs");
            string a = pfs == null ? "" : File.ReadAllText(pfs), b = plc == null ? "" : File.ReadAllText(plc);
            Check(a.Contains("TerrainParkRules.ClearDress(m_Dress,") && a.Contains("TerrainParkRules.BlockersKey(key,") &&
                  b.Contains("TerrainParkRules.ClearPoints(m_ParkMasts,") && b.Contains("StationKeepOutM = TrailPropRules.StationKeepOutM"), "TB-PK14g",
                "the park pass clears its dressing and keys the blockers; the Placer clears the same mast points with the same station keep-out");
        }

        private static void PkDormant()
        {
            TrailShape s = PkLine(900f, 40f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature> { TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickPipe, 300f)) };
            List<ParkItem> items = TerrainParkRules.Items(s, saved);
            var ok = items.Select(it => it.Kind == TerrainParkRules.KindPipe).ToList();
            int on = TrailRules.FlagPark | TrailRules.FlagOpen | TrailRules.FlagSnowmaking | TrailRules.FlagLights;
            var stood = new List<ParkItem>();
            TerrainParkRules.StandPlan(on, items, ok, stood, out _, out _);
            int onSize = TerrainParkRules.SizeOf(stood), onUpkeep = TerrainParkRules.UpkeepOf(stood);
            Check(stood.Count == items.Count && onSize > 0 && onUpkeep > 0, "TB-PK15a", $"control: On stands {stood.Count}, size {onSize}, upkeep {onUpkeep}");
            foreach (int dormant in new[] { on & ~TrailRules.FlagPark, (on & ~TrailRules.FlagPark) & ~TrailRules.FlagSnowmaking })
            {
                TerrainParkRules.StandPlan(dormant, items, ok, stood, out _, out _);
                Check(stood.Count == 0 && TerrainParkRules.SizeOf(stood) == 0 && TerrainParkRules.UpkeepOf(stood) == 0, "TB-PK15b",
                    $"a dormant layout (flags {dormant}) stands {stood.Count}: it must bill 0 and score size 0");
            }
            string pfs = FindUp("mod/SkiResortMod/Systems/ParkFeatureSystem.cs");
            string a = pfs == null ? "" : File.ReadAllText(pfs);
            Check(a.Contains("if ((flags & TrailRules.FlagPark) == 0 || !EntityManager.HasBuffer<SkiTrailFeature>(e.Entity))") &&
                  a.Contains("st.Size = TerrainParkRules.SizeOf(stood);") && a.Contains("st.Upkeep = TerrainParkRules.UpkeepOf(stood);") &&
                  a.Contains("m_Gone.Add(kv.Key);"), "TB-PK15c",
                "the pass skips a trail without FlagPark, drops its standing (m_Gone), and takes size and upkeep from what stands");
        }

        private static void PkTrees()
        {
            TrailShape s = PkLine(900f, 45f);
            float[] arc = TrailRules.Arc(s.Pos);
            Func<float2, float> h = PkPlane(30f);
            var boxes = new List<float2[]>();
            var exact = new List<float2[]>();
            var dress = new List<float2>();
            foreach (ParkItem it in new[] { PkItem(TerrainParkRules.PickKickerL, 100f), PkItem(TerrainParkRules.PickPipe, 300f) })
            {
                ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
                TerrainParkRules.Pose(s, arc, it, h, out ParkPose pose);
                boxes.Add(TerrainParkRules.TreeBox(pose, spec));
                exact.Add(TerrainParkRules.Box(pose.Pos.xz, pose.Axis, spec.LengthM, spec.WidthM));
                if (it.Kind != TerrainParkRules.KindPipe)
                    continue;
                var d = new List<ParkDress>();
                TerrainParkRules.PipeDress(pose, spec.LengthM, true, "FlagPole01", "FlagPole01_Clt", d);
                dress.AddRange(d.Select(x => x.Pos));
            }
            int felled = 0, missed = 0, far = 0;
            float farthest = 0f;
            for (float x = -40f; x <= 40f; x += 1f)
                for (float y = 50f; y <= 460f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);   // off the grid lines: no trunk sits on a box edge
                    bool falls = TerrainParkRules.FellsTree(t, boxes, dress);
                    float toBox = exact.Min(b => TerrainParkRules.PointToBox(t, b));
                    float toDress = dress.Count == 0 ? float.MaxValue : dress.Min(q => math.distance(t, q));
                    if (falls)
                    {
                        felled++;
                        if (toBox > TerrainParkRules.TreeMarginM * 1.415f + 1e-3f && toDress > TerrainParkRules.TreeDressM + 1e-3f)
                            far++;
                        if (toDress > TerrainParkRules.TreeDressM)
                            farthest = math.max(farthest, toBox);
                    }
                    else if (toBox == 0f || toDress <= TerrainParkRules.TreeDressM - 1e-3f)
                        missed++;
                }
            Check(missed == 0, "TB-PK16a", $"{missed} tree(s) inside a footprint or by a mast / flag stand");
            Check(far == 0 && farthest <= TerrainParkRules.TreeMarginM * 1.415f, "TB-PK16b",
                $"{far} tree(s) felled outside the footprint plus {TerrainParkRules.TreeMarginM} m (farthest {farthest:F2} m; the corners reach margin x sqrt 2)");
            float grown = (45f + 4f) * (14.72f + 4f) + (120f + 4f) * (35.29f + 4f);
            Check(dress.Count == 18 && felled >= grown * 0.97f && felled <= grown * 1.03f + dress.Count * math.PI * 9f, "TB-PK16c",
                $"{felled} trees felled on a 1 m grid: the grown boxes hold {grown:F0} m2 (plan, at most a 3 % slope shortening), plus the {dress.Count} mast / flag spots");
            Check(!TerrainParkRules.FellsTree(new float2(0f, 30f), boxes, dress) && !TerrainParkRules.FellsTree(new float2(30f, 300f), null, null),
                "TB-PK16d", "a tree above the park and one with no zones stand");
            string pfs = FindUp("mod/SkiResortMod/Systems/ParkFeatureSystem.cs");
            string a = pfs == null ? "" : File.ReadAllText(pfs);
            Check(a.Contains("m_TreeBoxes.Add(TerrainParkRules.TreeBox(pose, spec));") && a.Contains("m_TreeDress.Add(d.Pos);") &&
                  a.Contains("TerrainParkRules.FellsTree(tr.m_Position.xz, m_TreeBoxes, m_TreeDress)") && a.Contains("RunAreaEmit.DeleteLikeBulldozer(EntityManager, t);") &&
                  a.Contains("EntityManager.HasComponent<Owner>(t)") && a.Contains("int felled = FellTrees(out int fellCapped);"), "TB-PK16e",
                "the park pass fells through TreeBox / FellsTree with the lift corridor's filter (no Owner) and the bulldozer's end state, on every stand");
        }

        private static void PkToolStart()
        {
            string main = FindUp("mod/SkiResortMod/Systems/TrailStrokeToolSystem.cs"), park = FindUp("mod/SkiResortMod/Systems/TrailStrokeToolSystem.Park.cs");
            string a = main == null ? "" : File.ReadAllText(main).Replace("\r\n", "\n"), b = park == null ? "" : File.ReadAllText(park).Replace("\r\n", "\n");
            int start = a.IndexOf("protected override void OnStartRunning()", StringComparison.Ordinal);
            string body = start < 0 ? "" : a.Substring(start, Math.Min(700, a.Length - start));
            int stash = body.IndexOf("Entity park = m_ParkOnStart;", StringComparison.Ordinal), closed = body.IndexOf("Closed();", StringComparison.Ordinal),
                restore = body.IndexOf("ParkTarget = park;", StringComparison.Ordinal);
            int act = b.IndexOf("ParkTarget = trail;", StringComparison.Ordinal), keep = b.IndexOf("m_ParkOnStart = trail;", StringComparison.Ordinal);
            int pc = b.IndexOf("private void ParkClosed()", StringComparison.Ordinal);
            string pcBody = pc < 0 ? "" : b.Substring(pc, Math.Min(300, b.Length - pc));
            Check(stash >= 0 && closed > stash && restore > closed && body.Contains("m_Trails.IsLiveTrail(park)") && act >= 0 && keep > act &&
                  pcBody.Contains("m_ParkOnStart = Entity.Null;"), "TB-PK17",
                "ActivatePark keeps its target through the tool's first OnStartRunning (stash before Closed(), restore after on a live trail; ParkClosed clears it)");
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
