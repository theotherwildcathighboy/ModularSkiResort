// Headless tests for the pure rules of the 1.1 spine trails (PLAN-1.1 T2a): TrailRules.cs and ISpineSource.cs. Cases TB-1..TB-17:
// - the cm encoding (round trip, non-finite values)
// - the stroke smoothing (ends kept, spacing, control nodes, width clamp, determinism, a zig-zag calmed, too short)
// - Line (scripted trails), Refusal (short, long, non-finite, width out of range)
// - geometry (length, plan area, arc, segment search, distance to the spine, hit test)
// - the profile (an even slope, a short steep pitch: where the steepest window lies; the band)
// - money (fee = the 1.0.x run fee by plan area, unknown kinds, edit charge = delta only, refund = m_Paid, can pay)
// - capacity (skiers a day by band and kind) and the winter snow shares
// - PolylineSpine (ends, middle, clamping, tangent, half-width)
// - the stroke sampling of the trail tool's own cursor (AddSegment: density, end point, width, a jump capped)
// - T2c (Parity.cs): the run seam's pure rules (TB-P1) and the host parity of a resort as polygons and as fitted trails (TB-P2, TB-P3)
// - T2b (Edit.cs, TB-18..TB-24): handles, snapping, junctions, split / join / cut, the pinned band, the cat-track center line
// - T3 (TrailSnow.cs, TB-S1..TB-S9): the per-segment snow model, its buffer, ice, continuity, the bill, G-P6 and G-B
// - T355a (TrailNumbers.cs, TN-1..TN-7): the trail numbers per ski area (TrailNumberRule.cs)
// - r10 (SummerMelt.cs, TB-S11): a trail melts out in summer, the area goes off-season; a stale snow-map read falls to the estimate
// - T3 look (TrailLook.cs, TB-R1..R8, TB-E1..E7, TB-G1..G4, TB-S10): the ribbon, props along the walls, the groomer spine, T154
// - r19 (TrailEdgeFix.cs, TB-R14, TB-R15, TB-R12h, TB-TF5): the drape on the terrain, round ends, the debris outline, the glade log
// - RibbonSurface.cs (TB-X1..X8): natural snow, the vanilla snow color, joins without a gap, patchy wear and ice
// - NightWash.cs (TB-L1..L2): the night wash of the trail masts (40 m, alternating walls, fanned spots), the brighter corduroy
// - BaseApron.cs (TB-BA1..BA11, TB-GP1, TB-SN1): the base apron (a trail end near a lift station runs out to it as a flat groomed
//   ribbon), the snow guns' reach, the seasonal signs
// - NaturalBar.cs (TB-NB1..NB4): the open bar (20 in for every trail; keep 6 in without snow guns, 1 ft with them), a mild-map year, Corwen
// - T4 (Bowl.cs, TB-B1..TB-B12): the bowl mask rules (CoverageRules.cs): brush, area, pieces, holes, outline, rows, fall lines, money
// - T6 (TrailMap.cs, TB-M1..TB-M6): the hub's trail map (box, map units, simplify, hillshade) and the snow marks (thin, icy stretches)
// - T328 (Relief.cs, TB-M8, TB-M9): the map relief texture per pixel (relief, snow tint, forest, water) and the harness picture
// - T7 (Planner.cs, TB-PL1..TB-PL8): the Resort Planner's trails (PlannerTrailRules.cs): centered spine, widths, points, kinds, fee, snapped ends
// - T7 (Signs.cs, TB-SG1..TB-SG12): the trail signs (TrailSignRules.cs): looks by grading, prefabs, placement, signs off, junctions, keys
// - T324 (Junctions.cs, TB-JS1..TB-JS14): junction sign gantries and lift-base boards (JunctionSignRules.cs), the T7 lift-line rule
// - T338 (Determinism.cs, TB-JS21..TB-JS24): one plan per city (shuffled inputs), the whole footprint clear, stations, unsigned reasons
// - T355c (Park.cs, TB-PK1..TB-PK8): terrain park features (TerrainParkRules.cs): placement, the halfpipe, Auto line, re-projection, money, season
// - r29 (Closed.cs, TB-CL1..TB-CL5): the hub's Closed check: FlagClosed set and clear, no other bit, the save round trip, the readers' bit
// - SkierRibbon.cs (SR-1..SR-4): the skiers stand on the drawn ribbon (SkierRibbonRules vs TrailRibbonRules.Lay), the ramps, and
//   SC-12R / SC-16R: the ski and board edges measured against the ribbon (LiftBatch SC-12 / SC-16 measure them against the terrain)
// - Regrade.cs, TB-RG1..8; Pending.cs, TB-PD1..8 + StrokeJoin.cs, TB-SJ1..10 + StepBack.cs, TB-RC1..7 + Press.cs, TB-PR1..6: pending trail, joins, undo, blocker, both buttons
// Run from the repo root: dotnet run --project tests/TrailBatch/TrailBatch.csproj -c Release
// Prints `FAIL  where: msg` lines and one SUMMARY line. Environment.ExitCode = failures (the LiftBatch convention).

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static int s_Failures;
        private static int s_Checks;

        private static int Main()
        {
            if (Environment.GetEnvironmentVariable("TB_ONLY") == "KC")   // the skiers alone, while working on them
            {
                SkierClearTests();
                SkiRestTests();
                return 0;
            }
            if (Environment.GetEnvironmentVariable("TB_ONLY") == "RG")   // the regrade alone, with its table
            {
                RegradeTests();
                return s_Failures;
            }
            if (Environment.GetEnvironmentVariable("TB_ONLY") == "RS")   // the breaks alone
            {
                SkiRestTests();
                return s_Failures;
            }
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            if (AvaLookPreview())   // r21: the slide look's preview export (TB_AVALOOK_DIR; TB_AVALOOK_ONLY=1 ends the run here)
                return 0;
            if (Environment.GetEnvironmentVariable("TB_BOWLSLIDE_DIR") != null)   // the slides in a city's bowls, for the pictures (BowlSlide.cs)
            {
                BowlSlidePreview();
                return 0;
            }
            if (SlideWidthPreview())   // the outlines of slides from above (SlideWidthPreview.cs)
                return 0;
            if (Environment.GetEnvironmentVariable("TB_DECKSNOW_DIR") != null)   // a slide over a bridge, for the pictures (DeckSnow.cs)
            {
                DeckSnowPreview();
                return 0;
            }
            Encoding();
            SmoothStraight();
            SmoothZigZag();
            SmoothEdges();
            LineAndRefusal();
            Geometry();
            ProfileEven();
            ProfilePitch();
            RealTrailTests();
            GuideTests();
            RegradeTests();
            Money();
            Capacity();
            Snow();
            Spine();
            Stroke();
            RunSourcePure();
            ParityCorpus();
            EditControls();
            EditWidth();
            EditLocality();
            HandleSizes();
            EditSnap();
            EditJunctions();
            EditSections();
            EditPin();
            TrailSnowTests();
            TrailSummerTests();
            TrailNumberTests();   // T355a
            TrailLookTests();
            BowlTests();
            EditUndoMoney();
            TrailMapTests();
            ReliefTests();
            PlannerTests();
            SignTests();
            PlacedSignTests();   // P14: the hand-placed signs (PlacedSigns.cs, PS-1..PS-8)
            JunctionTests();
            DeterminismTests();
            DerivedTests();   // T355b
            ParkTests();   // T355c
            PipeEarthTests();
            ClosedTests();   // r29 objectactions: the Closed check's writer (Closed.cs)
            PendingTests();   // the trail tool's pending trail (Pending.cs)
            PressTests();      // TB-PR: the left button, the picked trail, build on release (Press.cs)
            UndoStepTests();   // TB-UN: what an undo gives back (UndoSteps.cs)
            StepBackTests();   // TB-RC: the right click, Snapping, a cat track's stations and guns (StepBack.cs)
            StrokeJoinTests();   // a trail drawn in several strokes joins into one; corridor-touch snaps (StrokeJoin.cs)
            SchemeColorTests();   // r37: the trail tool paints in the shown grading scheme (SchemeColors.cs)
            RatingNameTests();    // r39: the trail tool names ratings in the shown grading scheme (RatingNames.cs)
            TrailTreeTests();   // r17: trails fell trees like the planner
            EdgeFixTests();   // r19: the drape, round ends, the debris outline, the glade log (TrailEdgeFix.cs)
            SlidePathTests();   // the slide's path down the slope (SlidePath.cs, AV-P1..P6)
            SlideStoryTests();   // the slide's stages in a slow city (SlideStory.cs, AV-PC1)
            BowlSlideTests();   // a slide in a bowl draws itself (BowlSlide.cs, AV-BS1..BS4)
            DeckSnowTests();    // the snow on a hit bridge deck (DeckSnow.cs, AV-K1..K6)
            MapSlideTests();       // the slides outside the ski areas (MapSlide.cs, AV-W*)
            SlicedCountTests();    // what a slide reaches, counted in small parts (SlicedCount.cs, AV-LC*)
            SlideWidthTests();     // the outline of a slide and what it hits (SlideWidth.cs, AV-SW*)
            AvalancheMapTests();   // the avalanche paths of a whole map (AvalancheMap.cs, AV-M*)
            AvaLookTests();   // r21: the slide look and the mesh frame (AvaLook.cs)
            SkierRibbonTests();   // the skiers stand on the drawn ribbon (SkierRibbon.cs, SR-1..SR-4)
            RibbonSurfaceTests();   // natural snow, vanilla color, joins, patchy wear and ice (RibbonSurface.cs)
            NaturalSwitchTests();   // the switch to natural clears guns + lights; billing; the join bits (NaturalRoads.cs)
            MajorRoadTests();   // no new trail across a highway or a major road (NaturalRoads.cs)
            CityLandTests();   // TB-LA: no new trail, bowl or grading outside the city limits (CityLand.cs)
            ChopMeltTests();   // TB-Y: chop, shown share, settled depth, sag at the outline, melt edge, light pools (ChopMelt.cs)
            SnowSettleTests();   // TB-ST: the natural snow settles in the model (SnowSettle.cs)
            NightWashTests();   // TB-L: the night wash and the corduroy (NightWash.cs)
            SnowToneTests();   // TB-S: the snow look in every light and season (SnowTones.cs)
            SnowSeasonTests();   // TB-R125: the season rules (the thaw, the morning check, the open season, the guns by day) (SnowSeasons.cs)
            JuneToMayTests();   // TB-JM: a ski area open from June to May (JuneToMay.cs)
            BaseApronTests();   // TB-BA: the base apron (BaseApron.cs)
            StationGroundTests();   // TB-SG: the groomed ground at lift stations (StationGround.cs)
            NaturalBarTests();   // TB-NB: the natural open bar, 20 in without snow guns (NaturalBar.cs)
            TooltipFlipTests();   // TB-R126: the draw tooltip flips above the cursor near the bottom, warnings first, five lines (TooltipFlip.cs)
            OpenTruthTests();   // TB-R132: one open truth, the gun rate, the spring thaw, a new trail's first look (OpenTruth.cs)
            ProbeGateTests();   // TB-R146: one lightProbeUsage write, in SetupSnowRenderer (ProbeGate.cs)
            TrailSideTests();   // TB-SIDE: the side view in the hub's small card (TrailSide.cs)
            RatingShownTests();   // TB-R151: the draw tooltip and the built trail show one rating (RatingShown.cs)
            SummerClearTests();   // TB-R155: the bridge summer op clears the trails' snow (SummerClear.cs)
            GroomCapacityTests();   // TB-GN, TB-GC: the grooming sheds' night, the tours, the coverage colors (GroomCapacity.cs)
            PumpCapacityTests();   // TB-PU: the pump houses' queue (PumpCapacity.cs)
            OperationsTests();
            SnowcatDriveTests();   // TB-OP: when the buildings are needed (Operations.cs)
            GroomNightTests();   // TB-GW: each trail's own grooming window, one pass a night (GroomNight.cs)
            CapacitySnowTests();   // TB-CS: the limits of the grooming sheds and pump houses on one trail's snow (CapacitySnow.cs)
            GroomerTopUpTests();   // TB-GT: a groomed trail without guns has no gun state (GroomerTopUp.cs)
            RingCostTests();   // TB-R155e-g: the draw readout rates the ring on a settled stroke (SummerClear.cs)
            PlannedOutlineTests();   // TB-R155h: an old run with a plan draws as its trails on the piste map (SummerClear.cs)
            TrailLotTests();   // TB-LOT: the trail tool warns when a stroke crosses a resort building lot (TrailLot.cs)
            NaturalSnowTests();   // TB-NS, TB-NL8: natural trails show the game's snow, the first build after a load (NaturalSnow.cs)
            LooseJoinTests();   // TB-JL: loose trail ends join a new trail and the hub's Connect button (LooseJoin.cs)
            LooseSkierTests();   // TB-LS: only the ends where skiers do not get through are loose, and the planner joins them (LooseSkiers.cs)
            SnapBoxTests();   // TB-SB: the trail tool snap with TrailBox, the spine point without an arc table (SnapBox.cs)
            PropPlanCostTests();   // TB-PP: the prop plan's slot test, the same plans for less work (PropPlanCost.cs)
            OverlayThinTests();   // TB-OV: the trail tool overlay, fewer lines for the same picture (OverlayThin.cs)
            CatTrackModeTests();   // TB-CT: the trail tool's Cat track mode (CatTrackMode.cs)
            BaseAreaTests();   // TB-BS: the base areas of two real cities (BaseAreas.cs)
            BaseLinkTests();   // TB-BL: what they link (BaseLinks.cs)
            Console.WriteLine($"SUMMARY TrailBatch: {s_Checks} checks, {s_Failures} failure(s)");
            Environment.ExitCode = s_Failures;
            return s_Failures;
        }

        private static void Check(bool ok, string where, string msg)
        {
            s_Checks++;
            if (ok)
                return;
            s_Failures++;
            Console.WriteLine($"FAIL  {where}: {msg}");
        }

        private static bool Near(float a, float b, float eps) => math.abs(a - b) <= eps;

        private static List<float3> Raw(Func<float, float2> at, float lengthM, float size, float stepM = 0.7f)
        {
            var raw = new List<float3>();
            for (float d = 0f; d <= lengthM + 1e-3f; d += stepM)
            {
                float2 p = at(d);
                TrailRules.AddRaw(raw, p.x, p.y, size);
            }
            return raw;
        }

        // TB-1: the cm encoding
        private static void Encoding()
        {
            Check(TrailRules.ToCm(12.345f) == 1235 && TrailRules.ToCm(-0.004f) == 0 && TrailRules.ToCm(-7.5f) == -750, "TB-1a", "ToCm rounds to cm");
            Check(TrailRules.ToCm(float.NaN) == 0 && TrailRules.ToCm(float.PositiveInfinity) == 0, "TB-1b", "non-finite -> 0");
            Check(TrailRules.ToCm(3e7f) == int.MaxValue, "TB-1c", "clamped to int");
            bool trip = true;
            for (float m = -5000f; m <= 5000f; m += 37.31f)
                trip &= math.abs(TrailRules.FromCm(TrailRules.ToCm(m)) - m) <= 0.0051f;
            Check(trip, "TB-1d", "m -> cm -> m within half a cm");
        }

        // TB-2: a straight stroke
        private static void SmoothStraight()
        {
            List<float3> raw = Raw(d => new float2(100f, 200f + d), 200f, 30f);
            TrailShape s = TrailRules.Smooth(raw);
            Check(s != null, "TB-2a", "a 200 m stroke smooths");
            if (s == null)
                return;
            Check(Near(s.Pos[0].x, raw[0].x, 0.01f) && Near(s.Pos[0].y, raw[0].y, 0.01f), "TB-2b", "the first point is the first sample");
            Check(Near(s.Pos[s.Count - 1].y, raw[raw.Count - 1].y, 0.01f), "TB-2c", "the last point is the last sample");
            float len = TrailRules.LengthM(s);
            Check(Near(len, raw[raw.Count - 1].y - raw[0].y, 0.05f), "TB-2d", $"length kept on a straight stroke: {len}");
            float maxGap = 0f;
            for (int i = 1; i < s.Count; i++)
                maxGap = math.max(maxGap, math.distance(s.Pos[i - 1], s.Pos[i]));
            Check(maxGap <= TrailRules.PointStepM + 0.01f && s.Count == (int)math.ceil(len / TrailRules.PointStepM) + 1, "TB-2e",
                  $"points every <= {TrailRules.PointStepM} m: {s.Count} points, max gap {maxGap}");
            bool widths = true;
            for (int i = 0; i < s.Count; i++)
                widths &= Near(s.Width[i], 30f, 0.01f);
            Check(widths, "TB-2f", "the brush size is the full width");
            int controls = 0;
            for (int i = 0; i < s.Count; i++)
                if ((s.Flags[i] & TrailRules.PointControl) != 0)
                    controls++;
            Check((s.Flags[0] & TrailRules.PointControl) != 0 && (s.Flags[s.Count - 1] & TrailRules.PointControl) != 0 && controls >= 5 && controls <= 6,
                  "TB-2g", $"control nodes at both ends and about every {TrailRules.ControlEveryM} m: {controls}");
            TrailShape again = TrailRules.Smooth(raw);
            bool same = again.Count == s.Count;
            for (int i = 0; same && i < s.Count; i++)
                same = again.Pos[i].Equals(s.Pos[i]) && again.Width[i] == s.Width[i] && again.Flags[i] == s.Flags[i];
            Check(same, "TB-2h", "deterministic");
            Check(TrailRules.Refusal(s) == null, "TB-2i", "a 200 m stroke is a valid trail");
        }

        // TB-3: a hand-shaky zig-zag calms down
        private static void SmoothZigZag()
        {
            List<float3> raw = Raw(d => new float2(3f * math.sin(d * 0.8f), d), 300f, 40f, 0.6f);
            TrailShape s = TrailRules.Smooth(raw);
            float worst = 0f;
            for (int i = 1; i < s.Count - 1; i++)
                worst = math.max(worst, math.abs(s.Pos[i].x));
            Check(worst < 1.5f, "TB-3a", $"a 3 m wobble at 8 m pitch is under 1.5 m after smoothing: {worst}");
        }

        // TB-4: edges of the smoothing
        private static void SmoothEdges()
        {
            Check(TrailRules.Smooth(null) == null && TrailRules.Smooth(new List<float3> { new float3(0f, 0f, 20f) }) == null, "TB-4a", "under 2 samples -> null");
            Check(TrailRules.Smooth(Raw(d => new float2(0f, d), 3f, 20f)) == null, "TB-4b", "under two smoothing steps -> null");
            var raw = new List<float3>();
            Check(TrailRules.AddRaw(raw, 0f, 0f, 10f) && !TrailRules.AddRaw(raw, 0.2f, 0f, 10f) && TrailRules.AddRaw(raw, 0.6f, 0f, 10f) && raw.Count == 2,
                  "TB-4c", "samples closer than RawMinStepM are dropped");
            TrailShape thin = TrailRules.Smooth(Raw(d => new float2(0f, d), 100f, 1f));
            TrailShape wide = TrailRules.Smooth(Raw(d => new float2(0f, d), 100f, 900f));
            Check(thin.Width[3] == TrailRules.MinWidthM && wide.Width[3] == TrailRules.MaxWidthM, "TB-4d", "widths clamped to the tool range");
            TrailShape short40 = TrailRules.Smooth(Raw(d => new float2(0f, d), 20f, 20f));
            Check(short40 != null && TrailRules.Refusal(short40) == "REFUSE_SHORT", "TB-4e", "a 20 m stroke smooths but is refused as short");
        }

        // TB-5: Line and Refusal
        private static void LineAndRefusal()
        {
            TrailShape l = TrailRules.Line(new float2(0f, 0f), new float2(0f, 95f), 25f);
            Check(l.Count == 11 && Near(TrailRules.LengthM(l), 95f, 0.01f) && l.Width[5] == 25f, "TB-5a", $"Line: {l.Count} points over 95 m");
            Check((l.Flags[0] & TrailRules.PointControl) != 0 && (l.Flags[10] & TrailRules.PointControl) != 0 && (l.Flags[5] & TrailRules.PointControl) != 0 &&
                  (l.Flags[3] & TrailRules.PointControl) == 0, "TB-5b", "Line: control nodes at the ends and every 50 m");
            Check(TrailRules.Refusal(null) == "REFUSE_SHORT" && TrailRules.Refusal(new TrailShape(1)) == "REFUSE_SHORT", "TB-5c", "no shape / one point");
            Check(TrailRules.Refusal(TrailRules.Line(float2.zero, new float2(0f, 29f), 20f)) == "REFUSE_SHORT" &&
                  TrailRules.Refusal(TrailRules.Line(float2.zero, new float2(0f, 30f), 20f)) == null, "TB-5d", "MinLengthM is the limit");
            Check(!TrailRules.ReadoutPrices(TrailRules.Refusal(TrailRules.Line(float2.zero, new float2(0f, 29f), 20f))) &&
                  TrailRules.ReadoutPrices(null) && TrailRules.ReadoutPrices("REFUSE_LONG") && TrailRules.ReadoutPrices("REFUSE_SHAPE"), "TB-5d2",
                  "a too-short stroke's readout shows no fee and no skiers line; a trail, or another refusal, keeps both");
            TrailShape nan = TrailRules.Line(float2.zero, new float2(0f, 60f), 20f);
            nan.Pos[2] = new float2(float.NaN, 0f);
            TrailShape narrow = TrailRules.Line(float2.zero, new float2(0f, 60f), 20f);
            narrow.Width[1] = 5f;
            Check(TrailRules.Refusal(nan) == "REFUSE_SHAPE" && TrailRules.Refusal(narrow) == "REFUSE_SHAPE", "TB-5e", "non-finite / width out of range");
            Check(TrailRules.Refusal(new TrailShape(TrailRules.MaxPoints + 1)) == "REFUSE_LONG", "TB-5f", "over MaxPoints");
        }

        // TB-6: geometry
        private static void Geometry()
        {
            var s = new TrailShape(3);
            s.Pos[0] = new float2(0f, 0f);
            s.Pos[1] = new float2(0f, 100f);
            s.Pos[2] = new float2(100f, 100f);
            s.Width[0] = 20f;
            s.Width[1] = 40f;
            s.Width[2] = 40f;
            Check(Near(TrailRules.LengthM(s), 200f, 1e-3f), "TB-6a", "length");
            Check(Near(TrailRules.AreaM2(s), 100f * 30f + 100f * 40f, 0.5f), "TB-6b", "plan area = sum of segment x mean width");
            float[] arc = TrailRules.Arc(s.Pos);
            Check(arc[2] == 200f && TrailRules.SegmentAt(arc, -5f) == 0 && TrailRules.SegmentAt(arc, 150f) == 1 && TrailRules.SegmentAt(arc, 999f) == 1,
                  "TB-6c", "segment search clamps");
            float d = TrailRules.DistanceToSpine(s, new float2(12f, 50f), out float at, out float w);
            Check(Near(d, 12f, 1e-3f) && Near(at, 50f, 1e-3f) && Near(w, 30f, 1e-3f), "TB-6d", $"distance {d} at {at} width {w}");
            Check(TrailRules.Hits(s, new float2(14f, 50f), 2f, out _) && !TrailRules.Hits(s, new float2(18f, 50f), 2f, out _), "TB-6e",
                  "a hit within half the width plus the margin");
            Check(TrailRules.DistanceToSpine(new TrailShape(1), float2.zero, out _, out _) == float.MaxValue, "TB-6f", "no segment -> MaxValue");
            float2 mid = TrailRules.PointAt(s.Pos, arc, 150f);
            Check(Near(mid.x, 50f, 1e-3f) && Near(mid.y, 100f, 1e-3f), "TB-6g", "PointAt");
        }

        // TB-7: an even slope
        private static void ProfileEven()
        {
            TrailShape s = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 30f);
            TrailProfile p = TrailRules.Profile(s, q => 1000f - 0.3f * q.y);
            Check(Near(p.MaxGrade, 0.3f, 1e-3f) && Near(p.MeanGrade, 0.3f, 1e-3f) && Near(p.DropM, 120f, 0.01f), "TB-7a",
                  $"an even 30 % slope: max {p.MaxGrade}, mean {p.MeanGrade}, drop {p.DropM}");
            Check(p.Band == SlopeBand.Blue && Near(p.DropGrade, 0.3f, 1e-3f) && Near(p.TopM, 1000f, 0.01f) && Near(p.BottomM, 880f, 0.01f), "TB-7b", "band and heights");
            Check(Near(p.AreaM2, 12000f, 0.5f) && p.MinWidthM == 30f && p.MaxWidthM == 30f && Near(p.LengthM, 400f, 0.01f), "TB-7c", "area, widths, length");
            Check(Near(p.SteepToM - p.SteepFromM, TrailRules.GradeWindowM, 0.01f), "TB-7d", "the window is GradeWindowM long");
            TrailProfile none = TrailRules.Profile(s, null);
            Check(none.MaxGrade == 0f && none.Band == SkiSlopeClassifier.BandOf(0f), "TB-7e", "no terrain: flat");
        }

        // TB-8: a short steep pitch rates the trail and the window marks it
        private static void ProfilePitch()
        {
            TrailShape s = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 30f);
            // 10 % everywhere, 60 % between 200 and 240 m
            Func<float2, float> h = q =>
            {
                float z = q.y;
                float drop = 0.1f * z + (z > 200f ? 0.5f * math.min(40f, z - 200f) : 0f);
                return 2000f - drop;
            };
            TrailProfile p = TrailRules.Profile(s, h);
            Check(Near(p.MaxGrade, 0.6f, 0.01f), "TB-8a", $"the steepest 30 m is the pitch: {p.MaxGrade}");
            Check(p.SteepFromM >= 199f && p.SteepToM <= 241f, "TB-8b", $"the window lies on the pitch: {p.SteepFromM}-{p.SteepToM}");
            // the bar on the pitch has the color of its ground: double black on a trail that rates black
            Check(p.SteepBand == SlopeBand.DoubleBlack && p.Band == SlopeBand.Black, "TB-8d", $"the bar reads {p.SteepBand}, the trail {p.Band}");
            // the pitch drops 24 m; 60 m more at 10 % make the 30 m: S = 30 / 100. P = 60 % alone makes it black.
            Check(Near(p.DropGrade, 0.3f, 0.01f) && p.Band == RatingBandRules.BandOf(p.DropGrade, p.MaxGrade) && p.Band > SkiSlopeClassifier.BandOf(p.MeanGrade), "TB-8c",
                  $"the pitch rates the trail ({p.Band}, S {p.DropGrade}) above its mean ({SkiSlopeClassifier.BandOf(p.MeanGrade)})");

            // the drop that is left: 40 m at 50 % after a gentle way, blue so far. With x m more the steepest 30 m are
            // 20 + x of the pitch and 10 - x of the 10 % above it: 45 % at x = 9.2
            h = q => 2000f - 0.1f * q.y - 0.4f * math.max(0f, q.y - 360f);
            p = TrailRules.Profile(s, h, true);
            Check(p.Band == SlopeBand.Blue && p.LeftBand == SlopeBand.Blue && Near(p.LeftM, 9.17f, 0.1f), "TB-8e", $"{p.LeftM} m left before {p.LeftBand + 1}, want 9.2 before Black");
            p = TrailRules.Profile(s, h, true, SlopeBand.Black);
            Check(p.LeftM == 0f && p.LeftBand == SlopeBand.Black, "TB-8f", $"kept to black: {p.LeftM} m left, want no count");
            p = TrailRules.Profile(s, h, true, SlopeBand.Green);
            Check(p.LeftM == 0f && TrailRules.Profile(s, h).LeftM == 0f, "TB-8g", "a trail past its rating, and a caller that does not ask, get no count");
        }

        // TB-9..12: money
        private static void Money()
        {
            float area = 25000f;
            Check(TrailRules.Fee(TrailRules.TrailGroomed, 0, area) == SkiRunFees.Fee(RunFeatures.Of(RunBase.Piste, true, false, false), area), "TB-9a",
                  "groomed = the 1.0.x groomed piste fee by plan area");
            Check(TrailRules.Fee(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights, area) ==
                  SkiRunFees.Fee(RunFeatures.Of(RunBase.Piste, true, true, true), area), "TB-9b", "features add their steps");
            Check(TrailRules.Fee(TrailRules.TrailNatural, TrailRules.FlagSnowmaking, area) == SkiRunFees.Fee(RunFeatures.Of(RunBase.Piste, false, false, false), area),
                  "TB-9c", "a natural trail ignores feature flags");
            Check(TrailRules.Fee(TrailRules.TrailCatTrack, 0, area) == SkiRunFees.Fee(RunFeatures.Of(RunBase.CatTrack, true, false, false), area), "TB-9d", "cat track");
            Check(TrailRules.Fee(TrailRules.TrailUnknown, 0, area) < 0 && TrailRules.Fee(99, 0, area) < 0, "TB-9e", "unknown kinds have no fee (refused)");
            Check(TrailRules.Fee(TrailRules.TrailGroomed, 0, 2f * area) > TrailRules.Fee(TrailRules.TrailGroomed, 0, area), "TB-9f", "wider or longer costs more");
            Check(TrailRules.PaidStepsOf(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking) == SkiRunFees.StepsOf(RunFeatures.Of(RunBase.Piste, true, true, false)),
                  "TB-9g", "paid steps of a new trail");

            Check(TrailRules.EditCharge(100, 170, out int p1) == 70 && p1 == 170, "TB-10a", "a bigger trail pays the delta");
            Check(TrailRules.EditCharge(170, 80, out int p2) == 0 && p2 == 170, "TB-10b", "a smaller trail pays nothing and keeps m_Paid");
            Check(TrailRules.EditCharge(-5, 30, out int p3) == 30 && p3 == 30, "TB-10c", "a negative m_Paid counts as 0");
            int paid = 0, total = 0;
            foreach (int fee in new[] { 500, 800, 650, 900, 300 })
            {
                total += TrailRules.EditCharge(paid, fee, out int np);
                paid = np;
            }
            Check(total == 900 && paid == 900, "TB-10d", "any edit sequence pays the fee of the largest version");

            Check(TrailRules.Refund(1234) == 1234 && TrailRules.Refund(0) == 0 && TrailRules.Refund(-9) == 0, "TB-11a", "refund = m_Paid, never negative");

            Check(TrailRules.CanPay(100, 100) && !TrailRules.CanPay(99, 100) && TrailRules.CanPay(-50, 0) && TrailRules.CanPay(-50, -1), "TB-12a", "can pay");
        }

        // TB-13: capacity
        private static void Capacity()
        {
            float ha = 10000f;
            Check(TrailRules.Capacity(SlopeBand.Blue, TrailRules.TrailGroomed, 0, ha) == (int)Math.Round(SkiResortScore.SkiersPerHaBlue), "TB-13a", "1 ha blue groomed");
            Check(TrailRules.Capacity(SlopeBand.Blue, TrailRules.TrailNatural, 0, ha) == (int)Math.Floor(SkiResortScore.SkiersPerHaBlue * SkiResortScore.NaturalSkiersFactor + 0.5),
                  "TB-13b", "natural factor (12.5 rounds half up to 13)");
            Check(TrailRules.Capacity(SlopeBand.Green, TrailRules.TrailCatTrack, 0, 4f * ha) ==
                  (int)Math.Round(4 * SkiResortScore.SkiersPerHaGreen * SkiResortScore.CatTrackSkiersFactor), "TB-13c", "cat track factor");
            Check(TrailRules.Capacity(SlopeBand.Flat, TrailRules.TrailGroomed, 0, ha) == 0 && TrailRules.Capacity(SlopeBand.Blue, 99, 0, ha) == 0 &&
                  TrailRules.Capacity(SlopeBand.Blue, TrailRules.TrailGroomed, 0, 0f) == 0, "TB-13d", "flat, unknown, no area: 0");
        }

        // TB-14: winter snow shares
        private static void Snow()
        {
            TrailShape s = TrailRules.Line(new float2(0f, 0f), new float2(0f, 200f), 30f);
            Func<float2, float> h = q => 1000f - q.y;   // 1000 m at the top, 800 m at the bottom
            TrailRules.SnowShares(s, h, 900f, 850f, out float nat, out float guns);
            Check(Near(nat, 0.5f, 0.02f) && Near(guns, 0.75f, 0.02f), "TB-14a", $"natural {nat}, guns {guns}");
            TrailRules.SnowShares(s, h, float.NaN, 850f, out float n2, out float g2);
            Check(float.IsNaN(n2) && float.IsNaN(g2), "TB-14b", "no climate -> NaN");
            TrailRules.SnowShares(s, h, 500f, 400f, out float n3, out float g3);
            Check(n3 == 1f && g3 == 1f, "TB-14c", "all above");
            TrailRules.SnowShares(null, h, 900f, 850f, out float n4, out _);
            Check(n4 == 0f, "TB-14d", "no shape -> 0");

            // TB-14e r37 (in game: "snowmaking on 100 %" with the dock's Snow guns box unchecked): the tooltip's snow line names the guns share
            // only for a trail built with snowmaking (the box sets FlagSnowmaking on a groomed trail, SkiResortHubUISystem.ApplyDrawToTool)
            byte g = TrailRules.TrailGroomed;
            Check(TrailRules.SnowLineKey(g, TrailRules.FlagSnowmaking) == "SNOW" && TrailRules.SnowLineKey(g, TrailRules.FlagSnowmaking | TrailRules.FlagLights) == "SNOW" &&
                  TrailRules.SnowLineKey(g, 0) == "SNOW_NO_GUNS" && TrailRules.SnowLineKey(g, TrailRules.FlagLights) == "SNOW_NO_GUNS" &&
                  TrailRules.SnowLineKey(TrailRules.TrailNatural, TrailRules.FlagSnowmaking) == "SNOW_NO_GUNS", "TB-14e",
                  "the snow line names snowmaking for a trail built without it, or drops it for one built with it");
            // TB-r363 a new trail's snow guns: the switch alone decides, and only a groomed trail or a cat track carries them. The fee line says
            // "with snow guns" exactly where the guns raise the fee.
            byte cat = TrailRules.TrailCatTrack, bare = TrailRules.TrailNatural;
            const int Snow = TrailRules.FlagSnowmaking, Lit = TrailRules.FlagLights, Two = TrailRules.FlagTwoWay;
            Check(TrailRules.NewFlags(g, Lit, true) == (Lit | Snow) && TrailRules.NewFlags(g, Lit | Snow, false) == Lit &&
                  TrailRules.NewFlags(cat, Two, true) == (Two | Snow) && TrailRules.NewFlags(cat, Two, false) == Two &&
                  TrailRules.NewFlags(bare, Snow | Lit, true) == 0 && TrailRules.NewFlags(TrailRules.TrailBowl, 0, true) == 0, "TB-r363", "the flags of a new trail");
            Check(TrailRules.FeeHasGuns(g, Snow) && !TrailRules.FeeHasGuns(g, Lit) && !TrailRules.FeeHasGuns(bare, Snow) && !TrailRules.FeeHasGuns(cat, Two | Snow),
                  "TB-r363", "the fee line names the guns");
            Check(TrailRules.Fee(g, Snow, 20000f) - TrailRules.Fee(g, 0, 20000f) == SkiRunFees.SnowmakingStepBase + 2 * SkiRunFees.SnowmakingStepPerHa &&
                  TrailRules.Fee(cat, Two | Snow, 20000f) == TrailRules.Fee(cat, Two, 20000f), "TB-r363", "what guns add to the fee of 2 ha");
            // TB-r363u the Resort Planner's Undo refunds a trail with all it paid and leaves the trail tool's steps: Ctrl+Z after it pays nothing twice.
            // Three trails got snow guns in one step (a toggle: one trail in one step), the planner then deleted some of them.
            int[] paid = { 4000, 5000, 0 };
            foreach (bool[] alive in new[] { new[] { true, true, true }, new[] { false, true, true }, new[] { true, false, false }, new[] { false, false, false } })
            {
                int city = -9000, live = 0;
                for (int i = 0; i < paid.Length; i++)
                {
                    city += alive[i] ? 0 : TrailRules.Refund(paid[i]);
                    live += alive[i] ? 1 : 0;
                }
                if (!TrailRules.UndoIsVoid(false, 0, 0, paid.Length, live))
                    city += TrailRules.UndoMoney(TrailRules.LiveCharged(9000, paid, i => alive[i]));
                Check(city == 0, "TB-r363u", $"guns on three trails, {live} left at the undo: the city ends at {city}, not 0");
            }
            Check(TrailRules.LiveCharged(700, null, i => false) == 700 && TrailRules.LiveCharged(-300, new int[0], i => false) == -300, "TB-r363u", "a step of one trail keeps its sum");
            // TB-r363p two pending trails, a pump house at one: the fee is the sum of what each is built with
            var two = new List<TrailShape> { TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 30f), TrailRules.Line(new float2(900f, 0f), new float2(900f, 300f), 30f) };
            TrailPending.Blocker(two, g, 0, long.MaxValue, null, null, null, out int mixed, null, i => i == 1 ? Snow : 0);
            Check(mixed == TrailRules.Fee(g, 0, TrailRules.AreaM2(two[0])) + TrailRules.Fee(g, Snow, TrailRules.AreaM2(two[1])), "TB-r363p", "the fee of a mixed create");
            // TB-14f both keys exist, the guns share only in SNOW, and the tooltip picks the key by SnowLineKey with the readout's kind and flags
            string root = FindRepoRoot();
            string loc = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "mod", "SkiResortMod", "LocaleEN.cs"));
            string tip = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "mod", "SkiResortMod", "Systems", "TrailTooltipSystem.cs"));
            System.Text.RegularExpressions.Match withGuns = System.Text.RegularExpressions.Regex.Match(loc, @"""SkiResort\.Trail\.SKIERS_SNOW"", ""([^""]*)""");
            System.Text.RegularExpressions.Match noGuns = System.Text.RegularExpressions.Regex.Match(loc, @"""SkiResort\.Trail\.SKIERS_SNOW_NO_GUNS"", ""([^""]*)""");
            Check(withGuns.Success && withGuns.Groups[1].Value.Contains("{GUNS}") && noGuns.Success && !noGuns.Groups[1].Value.Contains("{GUNS}") &&
                  noGuns.Groups[1].Value.Contains("{NAT}"), "TB-14f", "LocaleEN lacks SkiResort.Trail.SKIERS_SNOW with {GUNS} or SKIERS_SNOW_NO_GUNS without it");
            // the readout joins the skiers and the snow on one line, "SKIERS_" + the same key
            Check(tip.Contains("Prefix + \"SKIERS_\" + TrailRules.SnowLineKey(live.Kind, live.Flags)") && !tip.Contains("Prefix + \"SNOW\""), "TB-14f",
                  "TrailTooltipSystem does not pick the snow line by TrailRules.SnowLineKey(live.Kind, live.Flags)");
            // TB-14h (never "Room for 1 skiers a day"): exactly one skier reads the _ONE form, every skiers key has one, singular
            Check(TrailRules.SkiersCountSuffix(1) == "_ONE" && TrailRules.SkiersCountSuffix(0) == "" && TrailRules.SkiersCountSuffix(2) == "" &&
                  TrailRules.SkiersCountSuffix(1234) == "", "TB-14h", "SkiersCountSuffix: _ONE for 1 only");
            string bowls = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "mod", "SkiResortMod", "Systems", "TrailTooltipSystem.Bowls.cs"));
            bool ones = true;
            foreach (string key in new[] { "SKIERS", "SKIERS_SNOW", "SKIERS_SNOW_NO_GUNS" })
            {
                System.Text.RegularExpressions.Match one = System.Text.RegularExpressions.Regex.Match(loc,
                    @"""SkiResort\.Trail\." + key + @"_ONE"", ""([^""]*)""");
                ones &= one.Success && one.Groups[1].Value.Contains("1 skier a day") && !one.Groups[1].Value.Contains("skiers");
            }
            int suffixUses = System.Text.RegularExpressions.Regex.Matches(tip + bowls, @"SkiersCountSuffix\(live\.SkiersPerDay\)").Count;
            Check(ones && suffixUses == 3, "TB-14h",
                  $"every SkiResort.Trail.SKIERS* key has a singular _ONE form and the three skiers lines pick it ({suffixUses} of 3)");
            // TB-14g r47 (r45 check: an uphill stroke read "Length 475 m · drop -232 m"): the carriers ski a trail downhill whatever way it
            // was drawn, so the tooltip shows the drop skied (SkiedDropM, the absolute value); no player line prints the signed DropM
            TrailShape up = TrailRules.Line(new float2(0f, 0f), new float2(0f, 200f), 30f);
            TrailProfile drawnUp = TrailRules.Profile(up, q => 800f + q.y);      // drawn from 800 m up to 1000 m
            TrailProfile drawnDown = TrailRules.Profile(up, q => 1000f - q.y);   // the same line drawn down
            Check(drawnUp.DropM < -199f && Near(drawnUp.SkiedDropM, 200f, 0.5f) && Near(drawnDown.SkiedDropM, drawnDown.DropM, 0.001f) &&
                  new TrailProfile { DropM = float.NaN }.SkiedDropM == 0f, "TB-14g",
                  $"an uphill stroke shows the drop skied: DropM {drawnUp.DropM}, shown {drawnUp.SkiedDropM}");
            Check(tip.Contains("(\"D\", DisplayText.Height(p.SkiedDropM))") && !System.Text.RegularExpressions.Regex.IsMatch(tip, @"DisplayText\.\w+\([^)]*\.DropM\)"),
                  "TB-14g", "the trail tooltip prints the signed DropM");
            string carrier = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "mod", "SkiResortMod", "Systems", "SkiCarrierSystem.cs"));
            Check(carrier.Contains("bool reversed = TrailRules.DrawnUphill(HeightAt(pts[0]), HeightAt(pts[pts.Length - 1]));   // ski downhill, whatever way it was drawn"),
                  "TB-14g", "the carriers no longer ski a trail downhill whatever way it was drawn: the drop line must say so again");
        }

        // TB-15/16: PolylineSpine
        private static void Spine()
        {
            var s = new TrailShape(3);
            s.Pos[0] = new float2(0f, 0f);
            s.Pos[1] = new float2(0f, 100f);
            s.Pos[2] = new float2(100f, 100f);
            s.Width[0] = 20f;
            s.Width[1] = 40f;
            s.Width[2] = 40f;
            ISpineSource sp = new PolylineSpine(s);
            Check(Near(sp.LengthM, 200f, 1e-3f), "TB-15a", "length");
            sp.Sample(50f, out float2 p, out float2 t, out float hw);
            Check(Near(p.y, 50f, 1e-3f) && Near(t.y, 1f, 1e-5f) && Near(hw, 15f, 1e-3f), "TB-15b", $"middle of the first segment: {p} {t} {hw}");
            sp.Sample(-10f, out float2 p0, out _, out float hw0);
            sp.Sample(999f, out float2 p1, out float2 t1, out float hw1);
            Check(p0.Equals(s.Pos[0]) && hw0 == 10f && p1.Equals(s.Pos[2]) && Near(t1.x, 1f, 1e-5f) && hw1 == 20f, "TB-15c", "clamped to the ends");
            float2 right = SpineMath.Offset(new float2(0f, 0f), new float2(0f, 1f), 5f);
            Check(right.Equals(new float2(5f, 0f)), "TB-16a", "positive offset = right of the skiing direction (+z -> +x)");
            Check(SpineMath.Tangent(new float2(1f, 1f), new float2(1f, 1f)).Equals(new float2(0f, 1f)), "TB-16b", "zero segment -> (0, 1)");
            ISpineSource one = new PolylineSpine(new[] { new float2(3f, 4f) }, new[] { 12f });
            one.Sample(5f, out float2 op, out _, out float ohw);
            Check(one.LengthM == 0f && op.Equals(new float2(3f, 4f)) && ohw == 6f, "TB-16c", "one point");
        }

        // TB-17: the trail tool samples its own raycast cursor (AddSegment), no vanilla brush entities
        private static void Stroke()
        {
            var raw = new List<float3>();
            int k0 = TrailRules.AddSegment(raw, new float2(10f, 20f), new float2(10f, 20f), 30f);
            Check(k0 == 1 && raw.Count == 1 && raw[0].Equals(new float3(10f, 20f, 30f)), "TB-17a", "the press frame keeps the cursor with the width");
            int k1 = TrailRules.AddSegment(raw, new float2(0f, 0f), new float2(10f, 50f), 30f);   // 30 m at 7.5 m steps
            Check(k1 == 4 && raw.Count == 5 && raw[4].Equals(new float3(10f, 50f, 30f)), "TB-17b", $"a 30 m move at width 30: 4 samples, end kept ({k1}, {raw.Count})");
            bool even = true;
            for (int i = 1; i < raw.Count; i++)
                even &= Near(math.distance(raw[i - 1].xy, raw[i].xy), 7.5f, 1e-3f);
            Check(even, "TB-17c", "samples every width x 0.25 (the vanilla brush drag density)");
            TrailRules.AddSegment(raw, default, new float2(10f, 51f), 45f);
            Check(raw[raw.Count - 1].z == 45f, "TB-17d", "a width change mid-drag goes with the next sample");
            int k2 = TrailRules.AddSegment(raw, default, new float2(10.2f, 51f), 45f);
            Check(k2 == 0, "TB-17e", "a move under RawMinStepM adds nothing");
            var jump = new List<float3> { new float3(0f, 0f, 6f) };
            int k3 = TrailRules.AddSegment(jump, default, new float2(100000f, 0f), 6f);
            Check(k3 == TrailRules.MaxStrokeSamplesPerFrame && jump[jump.Count - 1].x == 100000f, "TB-17f", "a cursor jump is capped and still ends at the cursor");
        }
    }
}
