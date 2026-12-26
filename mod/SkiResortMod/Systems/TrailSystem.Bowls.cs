// The bowls, the partial of TrailSystem that applies bowl requests at PostTool (same phase and rules as create and
// delete: TrailSystem.cs header). A bowl is a trail of kind TrailBowl that owns its coverage mask as one SkiCoverageRow buffer.
// The coverage tiles go on the trail entity. Mask rules: CoverageRules (pure, tests/TrailBatch TB-B*, SaveBatch
// SL-CR). Everything else is the trail's: SkiRunBinding (the sign), SkiRunName, SkiRulesStamp, m_Paid, undo, the Deleted tag.
//   * The mask is the truth. The SkiTrailPoint buffer holds the generated main fall line (CoverageRules.FallLines: the highest point to the
//     lowest, through the mask), rewritten on every mask edit, so the spine readers (the sign link, the profile, the name, the census, the
//     spine seam for skiers) work on a bowl unchanged. The other fall lines (more entries over the top band) are rebuilt, never saved.
//   * Create: the mask is clipped by every other bowl (two bowls never share a cell), judged (CoverageRules.Refusal: too small, too large,
//     in pieces), its main fall line built (none: REFUSE_BOWL_FLAT), the fee by the mask's area (TrailRules.Fee with TrailBowl, the natural
//     piste row), PlayerMoney, then the entity as TrailSystem.Create does it, with the buffer. One undo step.
//   * Edit (the brush on an existing bowl): the same checks, the fee of the new mask minus m_Paid (TrailRules.EditCharge: never a refund,
//     the delete refunds m_Paid), the points regenerated, the pinned band cleared. One undo step (the snapshot holds the rows).
//   * The corridor edits (handles, split, join, cut, kind and feature changes) refuse a bowl: REFUSE_BOWL_EDIT (TrailSystem.Edit.cs).
// Never DestroyEntity (preflight TRAILDEL); never a terrain write (preflight TRAILTERRAIN): a bowl is drawn by our overlay only.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>What the system knows about one bowl, rebuilt when Version changed (main thread): the mask, its dense grid, its
        /// outline loops (outer first) and facts; the fall lines and the snow samples on first use.</summary>
        internal sealed class BowlInfo
        {
            public Entity Entity;
            public CoverageMask Mask;
            public MaskGrid Grid;
            public MaskFacts Facts;
            public List<float2[]> Outline;
            public BowlLines Lines;
            public bool LinesBuilt;
            public List<float3> SnowSamples;
        }

        /// <summary>The snow samples' pitch (m): one per 14 m vanilla snow texel.</summary>
        internal const float BowlSnowPitchM = 14f;

        private readonly Dictionary<Entity, BowlInfo> m_BowlInfo = new Dictionary<Entity, BowlInfo>();
        private readonly List<Entity> m_BowlList = new List<Entity>();
        private int m_BowlVersion = -1;

        // ------------------------------------------------------------------------------------------------------------ requests

        /// <summary>Queues a new bowl of the mask (applied at the next PostTool). The mask is the caller's no more.</summary>
        public void RequestCreateBowl(CoverageMask mask, int flags, string source) =>
            m_Requests.Add(new Request { Op = Op.Bowl, Coverage = mask, Kind = TrailRules.TrailBowl, Flags = flags, Source = source });

        /// <summary>Queues a bowl's new mask (the brush: paint or erase). <paramref name="what"/> names the edit in the log and the undo.</summary>
        public void RequestBowlMask(Entity bowl, CoverageMask mask, string what, string source) =>
            m_Requests.Add(new Request { Op = Op.BowlMask, Target = bowl, Coverage = mask, Text = what, Source = source });

        // ------------------------------------------------------------------------------------------------------------ create and edit

        private Entity CreateBowl(CoverageMask mask, int flags, string source)
        {
            string refusal = JudgeBowl(mask, Entity.Null, out MaskFacts facts, out BowlLines lines, out int clipped);
            if (refusal != null)
            {
                Notice(refusal, 0);
                Mod.Log.Info($"{Tag} [bowl] refused {refusal}: {facts.AreaM2 / 10000f:F2} ha, {facts.Pieces} piece(s), span {facts.SpanM:F0} m, " +
                             $"{clipped} cell(s) of other bowls left out ({source})");
                return Entity.Null;
            }
            TrailShape spine = lines.Main;
            int fee = TrailRules.Fee(TrailRules.TrailBowl, flags, facts.AreaM2);
            if (!TryPay(fee, out long money))
            {
                Notice("REFUSE_MONEY", fee);
                Mod.Log.Info($"{Tag} [bowl] refused: the bowl costs {fee}, the city has {money} ({source})");
                return Entity.Null;
            }
            float2[] outer = OuterOf(mask);
            TrailProfile profile = ProfileOf(spine);
            SlopeBand band = outer != null && RateRing(outer, out SlopeBand rb, out float _) ? rb : profile.Band;
            int day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            Entity e = EntityManager.CreateEntity();
            EntityManager.AddComponentData(e, SkiTrail.New(TrailRules.TrailBowl, flags, mask.StepCm, fee, day)); // SPARE-OK: a new trail entity
            DynamicBuffer<SkiTrailPoint> buf = EntityManager.AddBuffer<SkiTrailPoint>(e);
            buf.ResizeUninitialized(spine.Count);
            for (int i = 0; i < spine.Count; i++)
                buf[i] = SkiTrailPoint.New(TrailRules.ToCm(spine.Pos[i].x), TrailRules.ToCm(spine.Pos[i].y), TrailRules.ToCm(spine.Width[i]), spine.Flags[i]); // SPARE-OK: points of a new trail entity
            MaskRow[] rows = CoverageRules.ToRows(mask);
            PutCoverage(e, rows);
            Entity gate = NearestGate(spine);
            byte bindFlags = (byte)(SkiRunBinding.FlagPaid | SkiRunBinding.FlagStepsKnown | TrailRules.PaidStepsOf(TrailRules.TrailBowl, flags));
            EntityManager.AddComponentData(e, new SkiRunBinding(gate, bindFlags, 0));
            EntityManager.AddComponentData(e, new SkiRulesStamp(SkiRulesLevel.Current));
            int nameIndex = PickName(spine, band, TrailRules.TrailBowl, out byte form);
            EntityManager.AddComponentData(e, new SkiRunName(nameIndex, form));
            var step = new UndoStep { What = "bowl", Charged = TrailRules.ChargedForCost(fee), CreatedFee = TrailRules.ChargedForCost(fee) };   // undo gives the fee back (TrailRules.UndoMoney)
            step.Created.Add(e);
            PushUndo(step);
            LastCreated = e;
            Created++;
            Version++;
            Notice("BOWL_BUILT", fee, band);
            Mod.Log.Info($"{Tag} [bowl] {SkiLog.Ent(e)}: {facts.AreaM2 / 10000f:F2} ha in {rows.Length} row(s) of {mask.StepCm} cm cells " +
                         $"({CoverageRules.SavedBytes(rows.Length)} bytes saved), {facts.Holes} hole(s), span {facts.SpanM:F0} m, {clipped} cell(s) of " +
                         $"other bowls left out; {lines.Lines.Count} fall line(s), main {spine.Count} points {profile.LengthM:F0} m, drop " +
                         $"{lines.TopM - lines.BottomM:F0} m; rated {band} (outline); fee {fee} (m_Paid), sign {SkiLog.Ent(gate)}, name {nameIndex}; day {day} ({source})");
            return e;
        }

        private void EditBowl(Entity e, CoverageMask mask, string what, string source)
        {
            what = what ?? "bowl edit";
            if (!IsBowl(e))
            {
                Refuse("NOTHING", 0, $"[{what}] {SkiLog.Ent(e)} is not a live bowl", source);
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            if (mask == null || mask.StepCm != t.m_StepCm)
            {
                Refuse("REFUSE_SHAPE", 0, $"[{what}] {SkiLog.Ent(e)}: the mask's cell ({mask?.StepCm ?? 0} cm) is not the bowl's ({t.m_StepCm} cm)", source);
                return;
            }
            string refusal = JudgeBowl(mask, e, out MaskFacts facts, out BowlLines lines, out int clipped);
            if (refusal != null)
            {
                Refuse(refusal, 0, $"[{what}] {SkiLog.Ent(e)}: {refusal}, {facts.AreaM2 / 10000f:F2} ha, {facts.Pieces} piece(s)", source);
                return;
            }
            int fee = TrailRules.Fee(t.m_Kind, t.m_Flags, facts.AreaM2);
            int charge = TrailRules.EditCharge(t.m_Paid, fee, out int newPaid);
            if (!TryPay(charge, out long money))
            {
                Refuse("REFUSE_MONEY", charge, $"[{what}] {SkiLog.Ent(e)}: costs {charge}, the city has {money}", source);
                return;
            }
            Snapshot snap = Take(e);
            WritePoints(e, lines.Main, snap.Points);
            MaskRow[] rows = CoverageRules.ToRows(mask);
            PutCoverage(e, rows);
            EntityManager.SetComponentData(e, t.WithPaid(newPaid).Unpinned());
            var step = new UndoStep { What = what, Charged = TrailRules.ChargedForCost(charge) };   // a grow pays the delta, a cut-out pays 0 (never a refund)
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            PushUndo(step);
            Version++;
            float2[] outer = OuterOf(mask);
            SlopeBand band = outer != null && RateRing(outer, out SlopeBand rb, out float _) ? rb : SlopeBand.Flat;
            Notice(charge > 0 ? "BOWL_EDITED" : "BOWL_EDITED_FREE", charge, band);
            Mod.Log.Info($"{Tag} [{what}] {SkiLog.Ent(e)}: {(snap.Coverage?.Length ?? 0)} -> {rows.Length} row(s), {facts.AreaM2 / 10000f:F2} ha, " +
                         $"{facts.Holes} hole(s), {clipped} cell(s) of other bowls left out; fee now {fee}, charged {charge}, m_Paid {t.m_Paid} -> " +
                         $"{newPaid}; rated {band} (outline) ({source})");
        }

        /// <summary>The checks of a new or edited mask: the cells other bowls hold are taken out of it (in place), then the facts, the
        /// refusal and the fall lines (no line: REFUSE_BOWL_FLAT). Null when the mask can be the bowl.</summary>
        private string JudgeBowl(CoverageMask mask, Entity except, out MaskFacts facts, out BowlLines lines, out int clipped)
        {
            lines = null;
            clipped = ClipOtherBowls(mask, except);
            mask?.Compact();
            facts = CoverageRules.Facts(mask);
            string refusal = mask == null ? "REFUSE_BOWL_SMALL" : CoverageRules.Refusal(facts);
            if (refusal != null)
                return refusal;
            refusal = LandRefusalOf(mask, except);
            if (refusal != null)
                return refusal;
            lines = CoverageRules.FallLines(CoverageRules.Grid(mask), HeightFunc());
            if (lines == null || TrailRules.Refusal(lines.Main) != null)
                return "REFUSE_BOWL_FLAT";
            return null;
        }

        /// <summary>"REFUSE_BOWL_LAND" when <paramref name="mask"/> has cells outside the city, for the bowl <paramref name="edited"/> more than
        /// it has now (Entity.Null: a new bowl). The brush's readout and the build ask the same.</summary>
        internal string LandRefusalOf(CoverageMask mask, Entity edited)
        {
            CityLand land = Land();
            return land == null ? null : CityLand.BowlRefusal(land, mask, edited != Entity.Null ? InfoOf(edited)?.Mask : null);
        }

        /// <summary>Takes the cells other live bowls hold (at or above CoverageRules.InsideValue) out of <paramref name="mask"/>. Returns
        /// how many cells it cleared. The tool calls it on its working mask too, so the readout matches what the build will do.</summary>
        internal int ClipOtherBowls(CoverageMask mask, Entity except)
        {
            if (mask == null)
                return 0;
            IReadOnlyList<Entity> bowls = Bowls();
            if (bowls.Count == 0)
                return 0;
            var others = new List<BowlInfo>();
            mask.Bounds(out int x0, out int z0, out int x1, out int z1);
            float c = mask.CellM;
            float2 lo = new float2(x0 * c, z0 * c), hi = new float2((x1 + 1) * c, (z1 + 1) * c);
            foreach (Entity b in bowls)
            {
                if (b == except)
                    continue;
                BowlInfo info = InfoOf(b);
                if (info == null || info.Facts.InsideCells == 0)
                    continue;
                if (info.Facts.Max.x < lo.x || info.Facts.Min.x > hi.x || info.Facts.Max.y < lo.y || info.Facts.Min.y > hi.y)
                    continue;
                others.Add(info);
            }
            if (others.Count == 0)
                return 0;
            int cleared = 0;
            var doomed = new List<int2>();
            foreach (KeyValuePair<int, byte[]> kv in mask.Chunks)
            {
                int row = CoverageMask.RowOf(kv.Key), baseX = CoverageMask.ChunkOf(kv.Key) * CoverageMask.ChunkCells;
                for (int k = 0; k < CoverageMask.ChunkCells; k++)
                {
                    if (kv.Value[k] == 0)
                        continue;
                    float2 p = mask.CenterOf(baseX + k, row);
                    foreach (BowlInfo o in others)
                    {
                        if (CoverageRules.Hits(o.Mask, p))
                        {
                            doomed.Add(new int2(baseX + k, row));
                            break;
                        }
                    }
                }
            }
            foreach (int2 d in doomed)
            {
                mask.Set(d.x, d.y, 0);
                cleared++;
            }
            return cleared;
        }

        // ------------------------------------------------------------------------------------------------------------ undo support

        /// <summary>The coverage rows of a trail as read (null when it has no SkiCoverageRow buffer): the undo snapshot's copy.</summary>
        private MaskRow[] TakeCoverage(Entity e)
        {
            if (!EntityManager.HasBuffer<SkiCoverageRow>(e))
                return null;
            DynamicBuffer<SkiCoverageRow> buf = EntityManager.GetBuffer<SkiCoverageRow>(e, true);
            var rows = new MaskRow[buf.Length];
            for (int i = 0; i < buf.Length; i++)
                rows[i] = buf[i].ToMaskRow();
            return rows;
        }

        /// <summary>Writes the rows into the trail's SkiCoverageRow buffer (added when missing). Null rows: nothing (a corridor trail).</summary>
        private void PutCoverage(Entity e, MaskRow[] rows)
        {
            if (rows == null)
                return;
            DynamicBuffer<SkiCoverageRow> buf = EntityManager.HasBuffer<SkiCoverageRow>(e)
                ? EntityManager.GetBuffer<SkiCoverageRow>(e)
                : EntityManager.AddBuffer<SkiCoverageRow>(e);
            buf.ResizeUninitialized(rows.Length);
            for (int i = 0; i < rows.Length; i++)
                buf[i] = SkiCoverageRow.Of(rows[i]);
        }

        // ------------------------------------------------------------------------------------------------------------ reads

        /// <summary>A live trail of kind TrailBowl with its coverage buffer.</summary>
        internal bool IsBowl(Entity e) =>
            IsLiveTrail(e) && EntityManager.HasBuffer<SkiCoverageRow>(e) && EntityManager.GetComponentData<SkiTrail>(e).m_Kind == TrailRules.TrailBowl;

        /// <summary>Every live bowl (a subset of Trails()), rebuilt when Version changed.</summary>
        internal IReadOnlyList<Entity> Bowls()
        {
            RefreshBowls();
            return m_BowlList;
        }

        /// <summary>A bowl's facts, mask, grid and outline (null when it is not a live bowl). Do not change the mask: Clone it.</summary>
        internal BowlInfo InfoOf(Entity e)
        {
            RefreshBowls();
            return m_BowlInfo.TryGetValue(e, out BowlInfo info) ? info : null;
        }

        /// <summary>A bowl's fall lines over today's terrain (built on first use per Version). Null when none fits.</summary>
        internal BowlLines LinesOf(Entity e)
        {
            BowlInfo info = InfoOf(e);
            if (info == null)
                return null;
            if (!info.LinesBuilt)
            {
                info.LinesBuilt = true;
                info.Lines = CoverageRules.FallLines(info.Grid, HeightFunc());
            }
            return info.Lines;
        }

        /// <summary>A bowl's snow sample points (x, z, coverage weight), every BowlSnowPitchM. Empty for a non-bowl.</summary>
        internal List<float3> SnowSamplesOf(Entity e)
        {
            BowlInfo info = InfoOf(e);
            if (info == null)
                return null;
            return info.SnowSamples ?? (info.SnowSamples = CoverageRules.SamplePoints(info.Mask, BowlSnowPitchM));
        }

        /// <summary>The outer outline of a bowl (null for a non-bowl or an empty mask).</summary>
        internal float2[] OuterOf(Entity e)
        {
            BowlInfo info = InfoOf(e);
            return info != null && info.Outline.Count > 0 ? info.Outline[0] : null;
        }

        private static float2[] OuterOf(CoverageMask mask)
        {
            List<float2[]> loops = CoverageRules.Outline(CoverageRules.Grid(mask));
            return loops.Count > 0 ? loops[0] : null;
        }

        /// <summary>The area rater on a bowl's outer outline (the catalog's and the hub's band).</summary>
        internal bool RateBowl(Entity e, out SlopeBand band, out float ratingGrade)
        {
            float2[] outer = OuterOf(e);
            if (outer != null)
                return RateRing(outer, out band, out ratingGrade);
            band = SlopeBand.Flat;
            ratingGrade = 0f;
            return false;
        }

        private void RefreshBowls()
        {
            if (m_BowlVersion == Version)
                return;
            m_BowlVersion = Version;
            m_BowlList.Clear();
            var keep = new Dictionary<Entity, BowlInfo>();
            IReadOnlyList<Entry> trails = Trails();
            for (int i = 0; i < trails.Count; i++)
            {
                Entry en = trails[i];
                if (en.Trail.m_Kind != TrailRules.TrailBowl || !EntityManager.HasBuffer<SkiCoverageRow>(en.Entity))
                    continue;
                MaskRow[] rows = TakeCoverage(en.Entity);
                CoverageMask mask = CoverageRules.FromRows(rows, en.Trail.m_StepCm, out int dups);
                if (dups > 0)
                    Mod.Log.Warn($"{Tag} [bowl] {SkiLog.Ent(en.Entity)}: {dups} duplicate coverage row key(s), the later row kept");
                MaskGrid grid = CoverageRules.Grid(mask);
                var info = new BowlInfo
                {
                    Entity = en.Entity,
                    Mask = mask,
                    Grid = grid,
                    Facts = CoverageRules.Facts(mask),
                    Outline = CoverageRules.Outline(grid),
                };
                keep[en.Entity] = info;
                m_BowlList.Add(en.Entity);
            }
            m_BowlInfo.Clear();
            foreach (KeyValuePair<Entity, BowlInfo> kv in keep)
                m_BowlInfo[kv.Key] = kv.Value;
        }

        /// <summary>The terrain height at a plan point (null without height data).</summary>
        internal Func<float2, float> HeightFunc(bool waitForPending = true)   // ParkFeatureSystem and the park mode read it too
        {
            TerrainHeightData hd = m_Terrain.GetHeightData(waitForPending);
            if (!hd.isCreated)
                return null;
            return p =>
            {
                TerrainHeightData h = hd;
                return TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y));
            };
        }

        /// <summary>The census's bowl part: bowls, coverage rows (and their saved bytes), malformed bowls (no rows, or rows on a corridor).</summary>
        private string BowlCensus(Entity[] trails)
        {
            int bowls = 0, rows = 0, empty = 0, stray = 0;
            foreach (Entity e in trails)
            {
                bool hasRows = EntityManager.HasBuffer<SkiCoverageRow>(e);
                bool bowl = EntityManager.GetComponentData<SkiTrail>(e).m_Kind == TrailRules.TrailBowl;
                int n = hasRows ? EntityManager.GetBuffer<SkiCoverageRow>(e, true).Length : 0;
                if (bowl)
                {
                    bowls++;
                    rows += n;
                    if (n == 0)
                        empty++;
                }
                else if (hasRows)
                {
                    stray++;
                }
            }
            return $"; bowls {bowls} with {rows} coverage row(s) ({rows * 69} bytes), {empty} bowl(s) " +
                   $"without rows (kept, drawn as their fall line), {stray} non-bowl trail(s) with rows (ignored)";
        }
    }
}
