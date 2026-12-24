// The halfpipe's earthworks, the engine half (pure solve: PipeEarthworks.cs). A pipe bought in PipeMode.Earthworks (the heightmap gate
// passes) shapes its bed through PipeBedWriter the cat track tool's way: pre-image, write, verify, pre-image back on a mismatch. Guards
// on the changed texels: building lots, lift lines, water, other trails. The earth cost is spent (not in m_Paid nor the undo: the ground stays). After the
// write: the terrain epoch (NoteTerrainChanged) and a pending bed that holds ParkFeatureSystem's stand until the CPU heights read it.
// Logs: one "[earth]" line per buy or refusal, one "[bed]" line when the stand stops waiting.
// Engine notes: EngineNotes/TrailSystem.PipeEarth.md

using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        private const float EarthLiftClearanceM = 6f;   // the cat track's LiftClearanceM: a changed texel this close to a lift line refuses
        private const float EarthWetDepthM = 0.1f;      // the cat track's WetDepthM: water deeper than this on a changed texel refuses
        private const float BedCaughtUpM = 0.1f;        // the CPU heights at the bed's anchors within this of the plane: the stand goes on
        private const int BedWaitFrames = 600;          // ... or after this many frames (logged as timed out)

        /// <summary>A pipe's earthworks as planned: the bed, the raster, the guard, the cost.</summary>
        internal sealed class PipeEarthPlan
        {
            public PipeBed Bed;
            public PipeEarthRaster Raster;
            public GradeMap Map;
            public int4 Rect;
            public int Cost;
            public ParkRefusal Guard;
            public float2 GuardAt;
            public bool WaterChecked;
            public string Why;   // why no plan (gate, off the map); null when planned
            public double Ms;
        }

        private sealed class PendingBed
        {
            public float2[] Xz;
            public float[] Y;
            public int Frame;
        }

        private PipeBedWriter m_EarthWriter;
        private readonly Dictionary<Entity, PendingBed> m_PendingBeds = new Dictionary<Entity, PendingBed>();

        /// <summary>Pipe beds written this load (dev / bridge) and the last buy's line.</summary>
        internal int PipeBedsWritten;
        internal string LastEarthLine = "-";

        private PipeBedWriter EarthWriter => m_EarthWriter ?? (m_EarthWriter = new PipeBedWriter(World, m_Terrain));

        private void PipeEarthOnLoad()
        {
            m_PendingBeds.Clear();
            m_EarthWriter?.ResetGate();
        }

        /// <summary>Earthworks when the heightmap gate passes (logged once per distinct result by HeightmapWriter), else Natural.</summary>
        internal PipeMode PipeModeNow() => EarthWriter.TryMap(out GradeMap _, out string _) ? PipeMode.Earthworks : PipeMode.Natural;

        /// <summary>The earthworks a pipe at <paramref name="cand"/> would make. <paramref name="baseRect"/> null: the raster runs on the CPU
        /// heights (the hover); else on that base pre-image of the plan's rect (the buy: PlanPipeEarth is called twice, the second time
        /// with the rect read). <paramref name="water"/>: check the water too.</summary>
        internal PipeEarthPlan PlanPipeEarth(ParkContext c, ParkItem cand, bool water, Func<int4, ushort[]> readBase = null)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var plan = new PipeEarthPlan();
            ParkSpec spec = TerrainParkRules.SpecOf(cand.Kind, cand.Size);
            if (c == null || spec == null || c.Height == null)
            {
                plan.Why = "no trail, feature or terrain";
                return plan;
            }
            if (!EarthWriter.TryMap(out GradeMap map, out string gate))
            {
                plan.Why = "heightmap gate: " + gate;
                return plan;
            }
            plan.Map = map;
            TerrainParkRules.Frame(c.Shape, c.Arc, cand.AtM, cand.LateralM, spec.LengthM, out float2 origin, out float2 axis);
            plan.Bed = PipeEarthworks.Solve(origin, axis, spec.LengthM, spec.WidthM, spec.GradeMinPct, spec.GradeMaxPct, c.Height);
            if (!PipeEarthworks.Rect(plan.Bed, map.Offset, map.Cell, map.Res, out plan.Rect))
            {
                plan.Why = "off the map";
                return plan;
            }
            int4 rect = plan.Rect;
            if (readBase != null)
            {
                ushort[] pre = readBase(rect);
                if (pre == null)
                {
                    plan.Why = "the base heightmap could not be read";
                    return plan;
                }
                plan.Raster = PipeEarthworks.Raster(plan.Bed, map.Offset, map.Cell, rect, (i, j) => map.ToHeight(pre[(j - rect.y) * rect.z + (i - rect.x)]));
            }
            else
            {
                Func<float2, float> h = c.Height;
                plan.Raster = PipeEarthworks.Raster(plan.Bed, map.Offset, map.Cell, rect, (i, j) => h(map.TexelCenter(i, j)));
            }
            plan.Cost = PipeEarthworks.Cost(plan.Raster.CutM3, plan.Raster.FillM3);
            plan.Guard = EarthGuards(c, map, plan.Raster, water, out plan.GuardAt);
            if (plan.Guard == ParkRefusal.None && OtherTrailIn(c.Trail, map, plan.Raster, out plan.GuardAt))
                plan.Guard = ParkRefusal.PipeTrail;
            plan.WaterChecked = water;
            plan.Ms = SkiFrameCost.Ms(t0);
            return plan;
        }

        /// <summary>The cat track's guards over the changed texels: water (when <paramref name="water"/>), building lots and their windows,
        /// lift line chords (EarthLiftClearanceM), and the land outside the city. A trail a save holds partly outside the city keeps its
        /// features there, so its bed may reach there too. The first one tripped as a park refusal.</summary>
        private ParkRefusal EarthGuards(ParkContext c, GradeMap map, PipeEarthRaster r, bool water, out float2 at)
        {
            var obs = new GradeObstacles();
            CityLand land = Land();
            if (land != null && land.Touches(map.TexelCenter(r.X0, r.Z0), map.TexelCenter(r.X0 + r.W - 1, r.Z0 + r.H - 1)) && !land.AnyOutside(c.Shape))
                obs.Outside = land.Outside;
            if (c.Lines != null)
                foreach (float4 l in c.Lines)
                    obs.Lines.Add(new GradeObstacles.Line { A = l.xy, B = l.zw, Clearance = EarthLiftClearanceM });
            int4 rect = new int4(r.X0, r.Z0, r.W, r.H);
            EarthWriter.CollectLots(PipeBedWriter.WorldBounds(map, rect), obs.Lots);
            if (water)
                EarthWriter.WetTexels(map, r, EarthWetDepthM, obs.WetTexels);
            // GradeGuards reads the zone of a GradeRaster: a shell over the same rect and zones
            var shell = new GradeRaster { X0 = r.X0, Z0 = r.Z0, W = r.W, H = r.H, Zone = r.Zone };
            switch (GradeGuards.Check(map, shell, obs, out at))
            {
                case GradeGuardKind.Water: return ParkRefusal.PipeWater;
                case GradeGuardKind.Lot: return ParkRefusal.PipeBuilding;
                case GradeGuardKind.LiftLine: return ParkRefusal.LiftLine;
                case GradeGuardKind.CityLimits: return ParkRefusal.PipeLand;
                default: return ParkRefusal.None;
            }
        }

        /// <summary>True when a changed texel lies on a trail other than <paramref name="self"/> (bowls by their mask, cat tracks included):
        /// the grade rule of every terrain write, another run keeps its ground (PIPELINE "A terrain grade never changes the band of another run").</summary>
        private bool OtherTrailIn(Entity self, GradeMap map, PipeEarthRaster r, out float2 at)
        {
            at = default;
            float2 lo = map.TexelCenter(r.X0, r.Z0), hi = map.TexelCenter(r.X0 + r.W - 1, r.Z0 + r.H - 1);
            IReadOnlyList<Entry> all = Trails();
            for (int k = 0; k < all.Count; k++)
            {
                Entry e = all[k];
                if (e.Entity == self || e.Shape == null || e.Shape.Count < 2)
                    continue;
                bool bowl = e.Trail.m_Kind == TrailRules.TrailBowl;
                CoverageMask mask = bowl ? InfoOf(e.Entity)?.Mask : null;
                if (bowl && mask == null)
                    continue;
                float2 bmin = e.Shape.Pos[0], bmax = bmin;
                float reach = 0f;
                for (int n = 0; n < e.Shape.Count; n++)
                {
                    bmin = math.min(bmin, e.Shape.Pos[n]);
                    bmax = math.max(bmax, e.Shape.Pos[n]);
                    reach = math.max(reach, e.Shape.Width[n]);
                }
                if (!bowl && (math.any(bmin - reach > hi) || math.any(bmax + reach < lo)))
                    continue;
                for (int j = 0; j < r.H; j++)
                    for (int i = 0; i < r.W; i++)
                    {
                        if (r.Zone[j * r.W + i] == 0)
                            continue;
                        float2 p = map.TexelCenter(r.X0 + i, r.Z0 + j);
                        if (bowl ? CoverageRules.Hits(mask, p) : TrailRules.Hits(e.Shape, p, 0f, out _))
                        {
                            at = p;
                            return true;
                        }
                    }
            }
            return false;
        }

        /// <summary>The buy's earthworks (ApplyPark Place, a pipe in PipeMode.Earthworks): plan on the base pre-image, guards, money check
        /// (the pipe's <paramref name="price"/> plus the earth cost), write and verify. Returns the earth cost, or -1 when refused (the
        /// refusal is sent and logged here).</summary>
        private int BuyPipeEarth(ParkContext c, ParkItem cand, int price, string what, string source)
        {
            Entity e = c.Trail;
            PipeBedWriter writer = EarthWriter;
            ushort[] pre = null;
            int4 preRect = default;
            PipeEarthPlan plan = PlanPipeEarth(c, cand, true, rect =>
            {
                preRect = rect;
                return pre = writer.Read(rect, "pipe bed pre-image");
            });
            if (plan.Why != null || plan.Raster == null)
            {
                Refuse("REFUSE_PARK_PIPE_GROUND", 0, $"[{what}] {SkiLog.Ent(e)}: the ground cannot be shaped ({plan.Why ?? "no raster"})", source);
                return -1;
            }
            PipeEarthRaster r = plan.Raster;
            if (plan.Guard != ParkRefusal.None)
            {
                Refuse("REFUSE_PARK_" + TerrainParkRules.RefusalKey(plan.Guard), 0,
                    $"[{what}] {SkiLog.Ent(e)}: earthworks refused, {plan.Guard} at ({plan.GuardAt.x:F0}, {plan.GuardAt.y:F0}); {plan.Bed.Describe()}; {r.Describe()}", source);
                return -1;
            }
            if (!TrailRules.CanPay(CityMoney, price + plan.Cost))
            {
                Refuse("REFUSE_MONEY", price + plan.Cost,
                    $"[{what}] {SkiLog.Ent(e)}: the pipe costs {price} + earthworks {plan.Cost}, the city has {CityMoney}", source);
                return -1;
            }
            // the CPU heights the hover planned on against the base map the write starts from, over the bed
            float parity = 0f;
            GradeMap map = plan.Map;
            for (int k = 0; k < r.Before.Length; k++)
                if (r.Zone[k] == 2)
                {
                    int i = r.X0 + k % r.W, j = r.Z0 + k / r.W;
                    parity = math.max(parity, math.abs(c.Height(map.TexelCenter(i, j)) - r.Before[k]));
                }
            var after = new ushort[pre.Length];
            int changed = 0;
            for (int k = 0; k < after.Length; k++)
            {
                after[k] = r.Zone[k] != 0 ? map.ToU16(r.After[k]) : pre[k];
                if (after[k] != pre[k])
                    changed++;
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (changed > 0 && !writer.Write(map, preRect, after, "pipe bed", out int mismatches))
            {
                if (mismatches > 0)
                {
                    writer.Write(map, preRect, pre, "pipe bed restore after a failed write", out int _);
                    Refuse("REFUSE_PARK_PIPE_GROUND", 0,
                        $"[{what}] {SkiLog.Ent(e)}: the bed write did not land ({mismatches} texel(s)); the pre-image was written back", source);
                    return -1;
                }
                Mod.Log.Warn($"{Tag} [earth] the verify readback failed; the bed write is assumed to have landed");
            }
            if (changed > 0)
            {
                if (m_Catalog == null)
                    m_Catalog = World.GetExistingSystemManaged<SkiRunCatalogSystem>();
                m_Catalog?.NoteTerrainChanged("halfpipe bed");
                ParkSpec spec = TerrainParkRules.SpecOf(cand.Kind, cand.Size);
                float2[] xz = PipeEarthworks.Anchors(plan.Bed, spec.LengthM);
                var y = new float[xz.Length];
                for (int k = 0; k < xz.Length; k++)
                    y[k] = plan.Bed.Height(xz[k]);
                m_PendingBeds[e] = new PendingBed { Xz = xz, Y = y, Frame = UnityEngine.Time.frameCount };
                PipeBedsWritten++;
            }
            LastEarthLine = string.Format(CultureInfo.InvariantCulture,
                "{0} at {1:F0} m: {2}; {3}; {4} texel(s) written (16-bit), cost {5} (pipe {6}); CPU vs base max {7:F2} m over the bed; plan {8:F1} ms, write {9:F1} ms",
                SkiLog.Ent(e), cand.AtM, plan.Bed.Describe(), r.Describe(), changed, plan.Cost, price, parity, plan.Ms, SkiFrameCost.Ms(t0));
            Mod.Log.Info($"{Tag} [earth] BED SHAPED {LastEarthLine} ({source})");
            return plan.Cost;
        }

        /// <summary>ParkFeatureSystem asks before it stands <paramref name="trail"/>'s features: true while a bed we wrote is not yet in the
        /// CPU heights (the anchors off the plane by more than BedCaughtUpM) and BedWaitFrames have not passed. One [bed] line when it stops waiting.</summary>
        internal bool BedWaits(Entity trail, Func<float2, float> height)
        {
            if (height == null || !m_PendingBeds.TryGetValue(trail, out PendingBed b))
                return false;
            float worst = 0f;
            for (int k = 0; k < b.Xz.Length; k++)
                worst = math.max(worst, math.abs(height(b.Xz[k]) - b.Y[k]));
            int frames = UnityEngine.Time.frameCount - b.Frame;
            if (worst > BedCaughtUpM && frames < BedWaitFrames)
                return true;
            m_PendingBeds.Remove(trail);
            Mod.Log.Info(worst <= BedCaughtUpM
                ? $"{Tag} [bed] {SkiLog.Ent(trail)}: the CPU heights read the new bed after {frames} frame(s) (anchors within {worst:F2} m): the park stands on it"
                : $"{Tag} [bed] {SkiLog.Ent(trail)}: TIMED OUT after {frames} frames, the anchors are still {worst:F2} m off the bed: the park stands on the ground as read");
            return false;
        }
    }
}
