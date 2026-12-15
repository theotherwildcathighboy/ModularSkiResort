// The terrain parks' edits, the partial of TrailSystem that applies them at PostTool (same phase and
// rules as every trail edit: TrailSystem.cs header). A park is a groomed trail with TrailRules.FlagPark; its features are the saved
// SkiTrailFeature buffer (what and where). Rules: TerrainParkRules (pure, tests/TrailBatch TB-PK*). Props: ParkFeatureSystem (derived, never saved).
//   * Park on / off: the flag (groomed only). Off keeps the layout DORMANT: the buffer and its money stay, nothing stands or
//     bills (TerrainParkRules.Stands needs the flag), On brings it back. Going natural does the same (TrailSystem.Edit.cs). Only Clear (the
//     hub's Remove all) refunds every feature and empties the buffer; it keeps the flag.
//   * Place: TerrainParkRules.Check (refusal = a REFUSE_PARK_* notice), the price, one element (a pipe shapes its bed: PipeEarth.cs). Remove: m_Paid back.
//   * Auto line: TerrainParkRules.AutoLine on the trail's band (the ring rater), the sum of the prices, one undo step.
//   * MONEY: every feature's m_Paid is summed into SkiTrail.m_Paid too, so the trail's refund, the tool's hover refund, a delete and the
//     QuickRuns / conversion undo stay right with no change. A geometry edit charges its fee delta on the geometry share only
//     (TerrainParkRules.GeometryPaid) and re-projects the features onto the new shape (TerrainParkRules.Distribute): a feature off the new corridor is
//     dropped and refunded, and every kept one is checked again on its new shape (TerrainParkRules.Revalidate: narrowed,
//     reshaped, joined past the cap); those that no longer fit are dropped and refunded in the same step, with one PARK_EDIT_DROPPED notice
//     (SpreadFeatures below; the edit paths in TrailSystem.Edit.cs call it).
//   * Every action is one undo step; the snapshot carries the buffer (TrailSystem.Take / Restore / Recreate).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>The park request's action.</summary>
        public enum ParkAction : byte { Place, Remove, Auto, Clear, On, Off }

        /// <summary>A trail's park as the rules read it: shape, arc, the saved features and their float side, the terrain and the lifts.</summary>
        internal sealed class ParkContext
        {
            public Entity Trail;
            public SkiTrail Value;
            public TrailShape Shape;
            public float[] Arc;
            public SkiTrailFeature[] Saved;
            public List<ParkItem> Items;
            public Func<float2, float> Height;
            public List<float2> Stations;
            public List<float4> Lines;
            /// <summary>How a halfpipe's ground is judged (Earthworks when the heightmap can be written).</summary>
            public PipeMode PipeMode;
        }

        private readonly List<float2> m_ParkTops = new List<float2>(), m_ParkBottoms = new List<float2>();

        // ------------------------------------------------------------------------------------------------------------ requests

        /// <summary>Queues one feature at arc <paramref name="atM"/> (lateral offset + left; kept only when <paramref name="byHand"/>).</summary>
        public void RequestParkPlace(Entity trail, byte kind, byte size, float atM, float lateralM, bool byHand, string source) =>
            m_Requests.Add(new Request
            {
                Op = Op.Park, Park = ParkAction.Place, Target = trail, Kind = kind, Index = size, At = atM, Lateral = byHand ? lateralM : 0f,
                Flags = byHand ? TerrainParkRules.FeatureFlagLateral : 0, Source = source,
            });

        /// <summary>Queues the removal of feature <paramref name="index"/> (its m_Paid back).</summary>
        public void RequestParkRemove(Entity trail, int index, string source) =>
            m_Requests.Add(new Request { Op = Op.Park, Park = ParkAction.Remove, Target = trail, Index = index, Source = source });

        /// <summary>Queues Auto line, Clear, park on or park off.</summary>
        public void RequestPark(Entity trail, ParkAction action, string source) =>
            m_Requests.Add(new Request { Op = Op.Park, Park = action, Target = trail, Source = source });

        // ------------------------------------------------------------------------------------------------------------ reads

        /// <summary>The saved features of a trail (empty when it has no buffer).</summary>
        internal SkiTrailFeature[] FeaturesOf(Entity trail)
        {
            if (!EntityManager.HasBuffer<SkiTrailFeature>(trail))
                return Array.Empty<SkiTrailFeature>();
            DynamicBuffer<SkiTrailFeature> buf = EntityManager.GetBuffer<SkiTrailFeature>(trail, true);
            var a = new SkiTrailFeature[buf.Length];
            for (int i = 0; i < buf.Length; i++)
                a[i] = buf[i];
            return a;
        }

        /// <summary>What a trail's features paid (0 without a buffer). No allocation: the tool's drag preview reads it every frame.</summary>
        internal int FeaturesPaid(Entity trail)
        {
            if (!EntityManager.HasBuffer<SkiTrailFeature>(trail))
                return 0;
            DynamicBuffer<SkiTrailFeature> buf = EntityManager.GetBuffer<SkiTrailFeature>(trail, true);
            int sum = 0;
            for (int i = 0; i < buf.Length; i++)
                sum += math.max(0, buf[i].m_Paid);
            return sum;
        }

        /// <summary>A trail's park context (null when it is not a live trail or has under 2 points).</summary>
        internal ParkContext ParkOf(Entity trail)
        {
            if (!IsLiveTrail(trail))
                return null;
            TrailShape shape = ShapeOf(trail);
            if (shape.Count < 2)
                return null;
            var c = new ParkContext
            {
                Trail = trail,
                Value = EntityManager.GetComponentData<SkiTrail>(trail),
                Shape = shape,
                Arc = TrailRules.Arc(shape.Pos),
                Saved = FeaturesOf(trail),
                Height = HeightFunc(),
                Stations = new List<float2>(),
                Lines = new List<float4>(),
                PipeMode = PipeModeNow(),
            };
            c.Items = TerrainParkRules.Items(shape, c.Saved);
            LiftStations(m_ParkTops, m_ParkBottoms);
            c.Stations.AddRange(m_ParkTops);
            c.Stations.AddRange(m_ParkBottoms);
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            m_LiftCensus?.CopyLineChords(c.Lines);
            return c;
        }

        /// <summary>Why a candidate cannot stand on the context's trail (None = it can). <paramref name="skip"/>: an existing feature left out.</summary>
        internal static ParkRefusal CheckPark(ParkContext c, ParkItem cand, int skip) => CheckPark(c, cand, skip, out ParkMeasure _);

        /// <summary>CheckPark with what the rules measured (the tool's readout and refusal log).</summary>
        internal static ParkRefusal CheckPark(ParkContext c, ParkItem cand, int skip, out ParkMeasure m)
        {
            m = default;
            return c == null ? ParkRefusal.OffTrail
                             : TerrainParkRules.Check(c.Shape, c.Arc, c.Value.m_Kind, c.Value.m_Flags, c.Height, c.Items, skip, cand, c.Stations, c.Lines,
                                 false, c.PipeMode, out m);
        }

        /// <summary>The Auto line the trail would get now (the tool's preview equals the result: same inputs).</summary>
        internal List<ParkItem> AutoLineOf(ParkContext c)
        {
            var into = new List<ParkItem>();
            if (c == null)
                return into;
            SlopeBand band = RateRing(c.Shape, out SlopeBand b, out float _) ? b : ProfileOf(c.Shape).Band;
            TerrainParkRules.AutoLine(c.Shape, c.Arc, c.Value.m_Kind, c.Value.m_Flags, band, c.Height, c.Items, c.Stations, c.Lines, into);
            return into;
        }

        // ------------------------------------------------------------------------------------------------------------ apply

        private void ApplyPark(Request r)
        {
            Entity e = r.Target;
            string what = "park " + r.Park.ToString().ToLowerInvariant();
            ParkContext c = ParkOf(e);
            if (c == null)
            {
                Refuse("NOTHING", 0, $"[{what}] {SkiLog.Ent(e)} is not a live trail", r.Source);
                return;
            }
            SkiTrail t = c.Value;
            int paidNow = TerrainParkRules.PaidOf(c.Saved);
            switch (r.Park)
            {
                case ParkAction.On:
                {
                    if (!TerrainParkRules.ParkKind(t.m_Kind))
                    {
                        Refuse("REFUSE_PARK_NOT_GROOMED", 0, $"[{what}] {SkiLog.Ent(e)}: kind {t.m_Kind} is not groomed", r.Source);
                        return;
                    }
                    if ((t.m_Flags & TrailRules.FlagPark) != 0)
                    {
                        Notice("PARK_ON", 0);
                        return;
                    }
                    Snapshot snap = Take(e);
                    EntityManager.SetComponentData(e, t.WithFlags(TrailRules.FlagPark, TrailRules.FlagPark));
                    if (!EntityManager.HasBuffer<SkiTrailFeature>(e))
                        EntityManager.AddBuffer<SkiTrailFeature>(e);
                    ParkStep(what, e, snap, 0, 0, c.Saved.Length > 0 ? "PARK_ON_BACK" : "PARK_ON", $"flag on, {c.Saved.Length} kept feature(s) back ({r.Source})");
                    return;
                }
                case ParkAction.Off:
                {
                    // the layout stays (saved, paid, not stood, not billed) and comes back with On; only Clear wipes it
                    if ((t.m_Flags & TrailRules.FlagPark) == 0)
                    {
                        Notice("PARK_OFF", 0);
                        return;
                    }
                    Snapshot snap = Take(e);
                    EntityManager.SetComponentData(e, t.WithFlags(TrailRules.FlagPark, 0));
                    ParkStep(what, e, snap, 0, 0, c.Saved.Length > 0 ? "PARK_OFF_KEPT" : "PARK_OFF",
                        $"flag off, {c.Saved.Length} feature(s) kept dormant ({r.Source})");
                    return;
                }
                case ParkAction.Clear:
                {
                    if (c.Saved.Length == 0)
                    {
                        Notice("PARK_NONE", 0);
                        return;
                    }
                    int refund = TrailRules.Refund(paidNow);
                    Snapshot snap = Take(e);
                    WriteFeatures(e, null);
                    EntityManager.SetComponentData(e, t.WithPaid(math.max(0, t.m_Paid - paidNow)));
                    AddMoney(refund);
                    ParkStep(what, e, snap, 0, refund, "PARK_CLEARED", $"{c.Saved.Length} feature(s) removed, refunded {refund} ({r.Source})");
                    return;
                }
                case ParkAction.Place:
                {
                    var cand = new ParkItem
                    {
                        Kind = r.Kind, Size = (byte)r.Index, AtM = r.At, LateralM = r.Lateral, Flags = r.Flags, Index = -1,
                    };
                    ParkSpec spec = TerrainParkRules.SpecOf(cand.Kind, cand.Size);
                    ParkRefusal why = CheckPark(c, cand, -1, out ParkMeasure measure);
                    if (why != ParkRefusal.None)
                    {
                        Refuse("REFUSE_PARK_" + TerrainParkRules.RefusalKey(why), 0,
                            $"[{what}] {SkiLog.Ent(e)} {spec?.Key ?? "kind " + cand.Kind} at {cand.AtM:F0} m ({cand.LateralM:+0;-0;0} m): {why} ({measure.Describe()})", r.Source);
                        return;
                    }
                    cand.Paid = spec.Price;
                    // a halfpipe shapes its bed first (refusals are sent there); the earth cost is spent, never in m_Paid or the undo's Charged
                    int earth = 0;
                    if (cand.Kind == TerrainParkRules.KindPipe && c.PipeMode == PipeMode.Earthworks)
                    {
                        earth = BuyPipeEarth(c, cand, spec.Price, what, r.Source);
                        if (earth < 0)
                            return;
                    }
                    if (!TryPay(spec.Price + earth, out long money))
                    {
                        Refuse("REFUSE_MONEY", spec.Price + earth, $"[{what}] {SkiLog.Ent(e)} {spec.Key}: costs {spec.Price} + earthworks {earth}, the city has {money}" +
                            (earth > 0 ? " (the bed is already shaped: the ground stays)" : ""), r.Source);
                        return;
                    }
                    Snapshot snap = Take(e);
                    var list = new List<SkiTrailFeature>(c.Saved) { TerrainParkRules.ToSaved(c.Shape, c.Arc, cand) };
                    WriteFeatures(e, list);
                    EntityManager.SetComponentData(e, t.WithPaid(t.m_Paid + spec.Price).WithFlags(TrailRules.FlagPark, TrailRules.FlagPark));
                    ParkStep(what, e, snap, spec.Price, 0, "PARK_PLACED",
                        $"{spec.Key} at {cand.AtM:F0} m{(cand.LateralM != 0f ? $" ({cand.LateralM:+0;-0} m, by hand)" : "")}, paid {spec.Price}" +
                        (earth > 0 ? $" + earthworks {earth} (spent)" : "") + $", {list.Count} feature(s) ({r.Source})", earth);
                    return;
                }
                case ParkAction.Remove:
                {
                    if (r.Index < 0 || r.Index >= c.Saved.Length)
                    {
                        Refuse("NOTHING", 0, $"[{what}] {SkiLog.Ent(e)}: no feature {r.Index} of {c.Saved.Length}", r.Source);
                        return;
                    }
                    SkiTrailFeature f = c.Saved[r.Index];
                    int refund = TrailRules.Refund(f.m_Paid);
                    Snapshot snap = Take(e);
                    var list = new List<SkiTrailFeature>(c.Saved);
                    list.RemoveAt(r.Index);
                    WriteFeatures(e, list);
                    EntityManager.SetComponentData(e, t.WithPaid(math.max(0, t.m_Paid - math.max(0, f.m_Paid))));
                    AddMoney(refund);
                    ParkStep(what, e, snap, 0, refund, "PARK_REMOVED", $"feature {r.Index} (kind {f.m_Kind} size {f.m_Size}), refunded {refund} ({r.Source})");
                    return;
                }
                case ParkAction.Auto:
                {
                    if (!TerrainParkRules.ParkKind(t.m_Kind))
                    {
                        Refuse("REFUSE_PARK_NOT_GROOMED", 0, $"[{what}] {SkiLog.Ent(e)}: kind {t.m_Kind} is not groomed", r.Source);
                        return;
                    }
                    List<ParkItem> auto = AutoLineOf(c);
                    if (auto.Count == 0)
                    {
                        Refuse("REFUSE_PARK_AUTO_NONE", 0, $"[{what}] {SkiLog.Ent(e)}: no feature fits ({c.Saved.Length} there)", r.Source);
                        return;
                    }
                    int cost = 0;
                    foreach (ParkItem it in auto)
                        cost += it.Paid;
                    if (!TryPay(cost, out long money))
                    {
                        Refuse("REFUSE_MONEY", cost, $"[{what}] {SkiLog.Ent(e)}: {auto.Count} feature(s) cost {cost}, the city has {money}", r.Source);
                        return;
                    }
                    Snapshot snap = Take(e);
                    var list = new List<SkiTrailFeature>(c.Saved);
                    foreach (ParkItem it in auto)
                        list.Add(TerrainParkRules.ToSaved(c.Shape, c.Arc, it));
                    WriteFeatures(e, list);
                    EntityManager.SetComponentData(e, t.WithPaid(t.m_Paid + cost).WithFlags(TrailRules.FlagPark, TrailRules.FlagPark));
                    ParkStep(what, e, snap, cost, 0, "PARK_AUTO", $"{auto.Count} feature(s) for {cost}, {list.Count} in all ({r.Source})");
                    return;
                }
            }
        }

        /// <summary>One park undo step. <paramref name="spent"/>: money taken that the undo does not give back (a pipe's earthworks: the
        /// ground stays); the notice names it with the charge.</summary>
        private void ParkStep(string what, Entity e, Snapshot snap, int charge, int refund, string notice, string line, int spent = 0)
        {
            var step = new UndoStep { What = what, Charged = TrailRules.ChargedForCost(charge) + TrailRules.ChargedForRefund(refund) };
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            PushUndo(step);
            Version++;
            Notice(notice, charge > 0 ? charge + spent : refund);
            Mod.Log.Info($"{Tag} [{what}] {SkiLog.Ent(e)}: {line}");
        }

        /// <summary>Writes the feature buffer (null or empty: an empty buffer when the trail has one; none is added for nothing).</summary>
        private void WriteFeatures(Entity e, IList<SkiTrailFeature> fs)
        {
            int n = fs?.Count ?? 0;
            if (n == 0 && !EntityManager.HasBuffer<SkiTrailFeature>(e))
                return;
            DynamicBuffer<SkiTrailFeature> buf = EntityManager.HasBuffer<SkiTrailFeature>(e)
                ? EntityManager.GetBuffer<SkiTrailFeature>(e)
                : EntityManager.AddBuffer<SkiTrailFeature>(e);
            buf.ResizeUninitialized(n);
            for (int i = 0; i < n; i++)
                buf[i] = fs[i];
        }

        // ------------------------------------------------------------------------------------------------------------ geometry edits

        /// <summary>The features of an edited trail spread over its new shapes (TerrainParkRules.Distribute). Null when the trail has none (the
        /// edit's money is then exactly the plain trail rule).</summary>
        private sealed class FeatureSpread
        {
            public SkiTrailFeature[] Before;
            public List<SkiTrailFeature>[] Kept;
            public List<SkiTrailFeature> Dropped = new List<SkiTrailFeature>();
            public int BeforePaid, DroppedRefund;
            /// <summary>Dropped by Distribute (off the corridor); the rest of Dropped failed the re-check.</summary>
            public int Moved;
            public int KeptPaid(int k) => TerrainParkRules.PaidOf(Kept[k]);
        }

        /// <summary>Spreads <paramref name="before"/> over the edit's new <paramref name="shapes"/> (Distribute), then re-checks what each shape
        /// keeps (Revalidate) with the trail's flags, the terrain and the lifts. Every dropped feature is refunded by the caller.</summary>
        private FeatureSpread SpreadFeatures(SkiTrailFeature[] before, int trailFlags, params TrailShape[] shapes)
        {
            if (before == null || before.Length == 0)
                return null;
            var s = new FeatureSpread { Before = before, Kept = new List<SkiTrailFeature>[shapes.Length] };
            for (int k = 0; k < shapes.Length; k++)
                s.Kept[k] = new List<SkiTrailFeature>();
            TerrainParkRules.Distribute(before, shapes, s.Kept, s.Dropped);
            s.Moved = s.Dropped.Count;
            Func<float2, float> height = HeightFunc();
            var stations = new List<float2>();
            var lines = new List<float4>();
            LiftStations(m_ParkTops, m_ParkBottoms);
            stations.AddRange(m_ParkTops);
            stations.AddRange(m_ParkBottoms);
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            m_LiftCensus?.CopyLineChords(lines);
            for (int k = 0; k < shapes.Length; k++)
                TerrainParkRules.Revalidate(shapes[k], trailFlags, height, stations, lines, s.Kept[k], s.Dropped);
            s.BeforePaid = TerrainParkRules.PaidOf(before);
            s.DroppedRefund = TrailRules.Refund(TerrainParkRules.PaidOf(s.Dropped));
            return s;
        }

        /// <summary>The trail value of a piece after an edit: m_Paid = its geometry share + its features' paid; a piece without features
        /// that was not the kept entity loses FlagPark (a split's lower piece of a park with all features up top is a plain trail).</summary>
        private static SkiTrail PieceValue(SkiTrail v, int geometryPaid, FeatureSpread fs, int k, bool newPiece)
        {
            if (fs == null)   // a new piece of a park without features is a plain trail too
                return newPiece ? v.WithPaid(geometryPaid).WithFlags(TrailRules.FlagPark, 0) : v.WithPaid(geometryPaid);
            v = v.WithPaid(geometryPaid + fs.KeptPaid(k));
            if (newPiece && fs.Kept[k].Count == 0)
                v = v.WithFlags(TrailRules.FlagPark, 0);
            return v;
        }

        private static string SpreadLine(FeatureSpread fs) =>
            fs == null ? "" : $"; park: {fs.Before.Length} feature(s), {fs.Dropped.Count} dropped ({fs.Moved} off the corridor, " +
                              $"{fs.Dropped.Count - fs.Moved} no longer fit; refunded {fs.DroppedRefund})";

        /// <summary>After an edit's own notice: when features were dropped, one notice says so with the refund.</summary>
        private void DropNotice(FeatureSpread fs)
        {
            if (fs != null && fs.Dropped.Count > 0)
                Notice("PARK_EDIT_DROPPED", fs.DroppedRefund);
        }
    }
}
