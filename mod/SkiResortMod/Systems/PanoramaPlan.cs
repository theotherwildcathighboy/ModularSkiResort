// PanoramaPlan.cs - the painting's stages in the job chain's order, as one table and two step functions (r9 export hitch, docs research
// 1.1 R9-EXPORT-HITCH-REPORT). PanoramaSystem.ScheduleChain schedules these stages as Unity jobs (the shown panorama). The picture export
// runs the same stages on its own threads (PanoramaSystem.Export): the single steps on one thread, the row passes split over a few
// threads, row i on thread i % n. A row pass writes only its own row (the parallel jobs' rule), so the split gives the same pixels.
// tests/PanoramaBatch runs this table over its arrays (PT-14: one thread and four threads give the same bytes).
// ReleaseAfter (r9 peak memory): the export threads give each large buffer back after the last stage that reads it. The host runs the same
// table (PT-14 paints with it, PT-15 measures the peak): a released host buffer is an empty array, so a stage that still reads it throws.
// Pure code: Unity.Mathematics only, no allocation, no exceptions (Burst and the host run it).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaPlan
    {
        /// <summary>A stage is one single step (StepOf) or one row pass (RowsOf).</summary>
        public const int Single = 0, Rows = 1;

        /// <summary>Single steps: prepare (SmoothTrails, Prepare: PrepareJob), then StepJob's 0..4.</summary>
        public const int StepPrepare = -1;
        /// <summary>Row passes: RowsJob's 0..6 (march columns, light, shade, swath edges, forest mass, foreground, paper), raster, suppress.</summary>
        public const int PassMarch = 0, PassLight = 1, PassShade = 2, PassSwath = 3, PassForest = 4, PassForeground = 5, PassPaper = 6,
            PassRaster = 7, PassSuppress = 8;

        /// <summary>The stages in ScheduleChain's order: kind, id, name (the [cost] line).</summary>
        public static readonly int[] Kind =
        {
            Single, Rows, Rows, Single, Rows, Rows, Single, Rows, Single, Rows, Rows, Single, Rows, Single, Rows,
        };
        public static readonly int[] Id =
        {
            StepPrepare, PassRaster, PassSuppress, 0, PassMarch, PassLight, 1, PassShade, 2, PassSwath, PassForest, 3, PassForeground, 4, PassPaper,
        };
        public static readonly string[] Name =
        {
            "prepare", "raster", "suppress", "frame", "march", "light", "skyline", "shade", "ridges", "swath", "forest", "strokes", "foreground",
            "lines", "paper",
        };

        /// <summary>Stage indexes (into Kind / Id / Name) after which ReleaseAfter gives buffers back.</summary>
        public const int StageRaster = 1, StageFrame = 3, StageSkyline = 6, StageShade = 7, StageRidges = 8, StageSwath = 9, StageForest = 10,
            StageStrokes = 11, StageLines = 13, StagePaper = 14;

        /// <summary>The rows (or columns, trees) of a row pass at the painting's size.</summary>
        public static int RowCount(int pass, int w, int h, int trees) =>
            pass == PassRaster ? PanoramaPasses.RasterMaxRows
            : pass == PassSuppress ? trees
            : pass == PassMarch ? w
            : pass == PassLight ? PanoramaPasses.LightMainMaxRows + PanoramaPasses.LightBackMaxRows
            : h;

        /// <summary>One single step (PrepareJob, StepJob).</summary>
        public static void StepOf<TF, TC, TTree, TItem, TCont, TTrail, TLift, TBld, TStn, TPt>(
            ref PanoramaWork<TF, TC, TTree, TItem, TCont, TTrail, TLift, TBld, TStn, TPt> w, ref PanoramaState st, int step)
            where TF : struct, PanoramaPasses.IFloats
            where TC : struct, PanoramaPasses.IColors
            where TTree : struct, PanoramaPasses.IItems<PanoTree>
            where TItem : struct, PanoramaPasses.IItems<PanoItem>
            where TCont : struct, PanoramaPasses.IItems<PanoContent>
            where TTrail : struct, PanoramaPasses.IItems<PanoTrail>
            where TLift : struct, PanoramaPasses.IItems<PanoLift>
            where TBld : struct, PanoramaPasses.IItems<PanoBuilding>
            where TStn : struct, PanoramaPasses.IItems<PanoStation>
            where TPt : struct, PanoramaPasses.IItems<float2>
        {
            switch (step)
            {
                case StepPrepare:
                    w.SmoothTrails();   // T344 (P3a)
                    w.Prepare(ref st);
                    break;
                case 0:
                    w.Prepare2(ref st);
                    w.ScanAzimuth(ref st);   // T352f step 1: AzAuto only (a new scene)
                    w.Frame(ref st);
                    break;
                case 1:
                    w.Skyline(ref st);
                    break;
                case 2:
                    w.SynthRidges(ref st);
                    w.FarBand(st);
                    break;
                case 3:
                    w.Roads(st);   // T344 (P3a): under the trees
                    w.Strokes(ref st);
                    break;
                case 4:
                    w.LiftLines(st);
                    w.BakeLines(st);
                    w.Overlay(st);
                    w.HiddenSet(ref st);   // T352f step 2: from the overlay just written
                    break;
            }
        }

        /// <summary>r9: the buffers no stage after <paramref name="stage"/> reads, given back (the export threads only; the shown panorama's
        /// job chain keeps its buffers for the next build). The last reader of each buffer, by stage (PanoramaPasses, helpers included):
        /// - raster: TrailBox. frame (Prepare2, Frame): InTrees, Keep, Content, RawConifers, TrailLenM, BlurE, BlurF.
        /// - skyline: ColSamples. shade: LBack, SkyS, ConShare, Valley. ridges (SynthRidges): Sky.
        /// - swath: LitPx. forest: GPx, CanopyPx, SparsePx. T352b: GPx comes back as the line mask of Roads and BakeLines (PanoramaRules.InkCover),
        ///   so it is given back again after lines.
        /// - strokes (Roads, Strokes): LMain (Canopy), Stand, the trail raster (RGroomed, RNatural, RBowl, RId), BlurA..D, Items, Trees,
        ///   T352c: the water grids (F.WM, F.WB, F.WS: the last readers are ShadeRow, ForestMassRow and
        ///   Strokes; BakeLines, LiftLines and the overlay read no water).
        /// - lines (LiftLines, BakeLines, Overlay): the heights, Depth, Wx, Wz, Wh, Cover, the tables, the trails, lifts, stations, towers,
        ///   the baked lines, Scratch; T352d: Buildings, BuildingK, RoadPts (OverlayRoads, OverlayBoxes; a few hundred KB). ForegroundRow and PaperRow read only Img; the overlay is copied out after paper.
        /// The host runs this table (PT-14, PT-15): a released host buffer is an empty array, so a stage that still reads one throws.</summary>
        public static void ReleaseAfter<TF, TC, TTree, TItem, TCont, TTrail, TLift, TBld, TStn, TPt>(
            ref PanoramaWork<TF, TC, TTree, TItem, TCont, TTrail, TLift, TBld, TStn, TPt> w, int stage)
            where TF : struct, PanoramaPasses.IFloats
            where TC : struct, PanoramaPasses.IColors
            where TTree : struct, PanoramaPasses.IItems<PanoTree>
            where TItem : struct, PanoramaPasses.IItems<PanoItem>
            where TCont : struct, PanoramaPasses.IItems<PanoContent>
            where TTrail : struct, PanoramaPasses.IItems<PanoTrail>
            where TLift : struct, PanoramaPasses.IItems<PanoLift>
            where TBld : struct, PanoramaPasses.IItems<PanoBuilding>
            where TStn : struct, PanoramaPasses.IItems<PanoStation>
            where TPt : struct, PanoramaPasses.IItems<float2>
        {
            switch (stage)
            {
                case StageRaster:
                    w.TrailBox.Release();
                    w.RoadAggs.Release();   // T352d: read on the main thread after the snapshot only (PanoramaSystem.RoadNamesOf)
                    break;
                case StageFrame:
                    w.InTrees.Release(); w.Keep.Release(); w.Content.Release(); w.RawConifers.Release(); w.TrailLenM.Release();
                    w.BlurE.Release(); w.BlurF.Release();
                    break;
                case StageSkyline:
                    w.ColSamples.Release();
                    break;
                case StageShade:
                    w.LBack.Release(); w.SkyS.Release(); w.ConShare.Release(); w.Valley.Release();
                    break;
                case StageRidges:
                    w.Sky.Release();
                    break;
                case StageSwath:
                    w.LitPx.Release();
                    break;
                case StageForest:
                    w.GPx.Release(); w.CanopyPx.Release(); w.SparsePx.Release();
                    break;
                case StageStrokes:
                    w.LMain.Release(); w.Stand.Release();
                    w.RGroomed.Release(); w.RNatural.Release(); w.RBowl.Release(); w.RId.Release();
                    w.BlurA.Release(); w.BlurB.Release(); w.BlurC.Release(); w.BlurD.Release();
                    w.Items.Release(); w.Trees.Release();
                    w.F.WM.Release(); w.F.WB.Release(); w.F.WS.Release(); w.F.HasW = 0;   // T352c
                    break;
                case StageLines:
                    w.F.M.Release(); w.F.B.Release();
                    w.Depth.Release(); w.Wx.Release(); w.Wz.Release(); w.Wh.Release(); w.Cover.Release();
                    w.FTab.Release(); w.CTab.Release();
                    w.Trails.Release(); w.Pts.Release(); w.Lifts.Release(); w.Stations.Release(); w.Towers.Release();
                    w.Line.Release(); w.Geo.Release(); w.GeoIdx.Release(); w.Cuts.Release(); w.Scratch.Release();
                    w.GPx.Release();   // T352b: the line mask
                    w.Buildings.Release(); w.BuildingK.Release(); w.RoadPts.Release();   // T352d: the overlay reads them (named roads, building boxes)
                    break;
            }
        }

        /// <summary>Index i of one row pass (RasterJob, SuppressJob, RowsJob). Paper only paints the row: the caller packs it into its
        /// pixels. The state is the job's copy: a pass's writes to it are dropped, as in the parallel jobs.</summary>
        public static void RowOf<TF, TC, TTree, TItem, TCont, TTrail, TLift, TBld, TStn, TPt>(
            ref PanoramaWork<TF, TC, TTree, TItem, TCont, TTrail, TLift, TBld, TStn, TPt> w, PanoramaState st, int pass, int i)
            where TF : struct, PanoramaPasses.IFloats
            where TC : struct, PanoramaPasses.IColors
            where TTree : struct, PanoramaPasses.IItems<PanoTree>
            where TItem : struct, PanoramaPasses.IItems<PanoItem>
            where TCont : struct, PanoramaPasses.IItems<PanoContent>
            where TTrail : struct, PanoramaPasses.IItems<PanoTrail>
            where TLift : struct, PanoramaPasses.IItems<PanoLift>
            where TBld : struct, PanoramaPasses.IItems<PanoBuilding>
            where TStn : struct, PanoramaPasses.IItems<PanoStation>
            where TPt : struct, PanoramaPasses.IItems<float2>
        {
            switch (pass)
            {
                case PassRaster:
                    w.RasterRow(ref st, i);
                    break;
                case PassSuppress:
                    w.SuppressTree(ref st, i);
                    break;
                case PassMarch:
                    w.MarchColumn(st, i);
                    break;
                case PassLight:
                    if (i < PanoramaPasses.LightMainMaxRows)
                        w.LightRow(st, true, i);
                    else
                        w.LightRow(st, false, i - PanoramaPasses.LightMainMaxRows);
                    break;
                case PassShade:
                    w.ShadeRow(st, i);
                    break;
                case PassSwath:
                    w.SwathEdgeRow(st, i);
                    break;
                case PassForest:
                    w.ForestMassRow(st, i);
                    break;
                case PassForeground:
                    w.ForegroundRow(st, i);
                    break;
                case PassPaper:
                    w.PaperRow(st, i);
                    break;
            }
        }
    }
}
