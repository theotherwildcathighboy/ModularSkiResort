// The trails' edits, the partial of TrailSystem that applies them at PostTool (same phase and rules as create and
// delete: TrailSystem.cs header). Section by section, like lifts: a handle reshapes the two sections next to one node, a split, a join or a
// section cut leaves the rest of the trail as it was. Shape rules: TrailEditRules (pure, tests/TrailBatch TB-18..TB-24, SaveBatch SL-TR6).
//   * Edit: the handles' new shape (node move, one-sided width, inserted node). The fee of the new shape minus m_Paid is charged (never a
//     refund: TrailRules.EditCharge); the pinned band bit is cleared. The trees on the ground the edit gained fall
//     (TrailSystem.Trees.cs, TrailTreeRules); a glade trail keeps its trees.
//   * Split at a node: the trail keeps the upper piece, a new trail gets the lower one (binding, rules stamp, kind and flags copied, a name
//     pick of its own); m_Paid splits by plan area (TrailEditRules.SplitPaid), so nothing is charged or refunded; glade trees in the lower
//     piece follow it.
//   * Join: two trails of the same kind, features and m_Source whose end and start meet (TrailEditRules.JoinM) become the upper one; the
//     lower one is tagged Deleted (no refund: its m_Paid moves over); its glade trees move first, or the cleanup would take them.
//   * Cut: the section between two nodes goes: its share of m_Paid (by area) is refunded, its glade trees go with it, the pieces left
//     keep theirs (a piece under TrailRules.MinLengthM goes with the section).
//   * Features: the kind (groomed / natural; a cat track or a bowl keeps its kind) and the feature flags; a richer trail pays the fee
//     delta and its binding gets the paid steps. The pinned band stays (no geometry changed). A request that leaves the fee's inputs
//     (Closed, Signs, TrailRules.FeeNeutral) charges 0 and keeps m_Paid, even when m_Paid lags today's fee (TrailRules.FeaturesCharge).
//     So does a request whose new fee is at most the old flags' fee at today's rates (guns Off, lights Off, Groomed -> natural,
//     TrailRules.FeeNotRaised). m_Paid is kept, never lowered (Off never refunds; the delete refunds m_Paid); On pays the catch-up.
//     So does a request that turns on only steps the trail paid once (SkiRunBinding paid steps, TrailRules.OnAgainPaid); an unpaid
//     step On pays the catch-up.
//   * Every edit is one undo step (TrailSystem.Undo) and bumps Version (catalog, consumers, the tool's cache).
// Riders: the cut and the join release riders on the trail that loses ground first (ReleaseRidersOn), as a delete does.
// Never DestroyEntity (preflight TRAILDEL); never a terrain write (preflight TRAILTERRAIN).

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>RequestFeatures: keep the trail's kind.</summary>
        public const byte KeepKind = 255;

        private EntityQuery m_TreeMembers;
        private bool m_EditQueries;
        private readonly List<TrailJunction> m_Junctions = new List<TrailJunction>();
        private readonly List<TrailShape> m_JunctionShapes = new List<TrailShape>();
        private int m_JunctionVersion = -1;
        private SlopeGrid m_RateGrid = new SlopeGrid();
        private SlopeResult m_RateResult = new SlopeResult();
        private LiftCensusSystem m_LiftCensus;

        /// <summary>Distinct junction points of the last Junctions() build.</summary>
        public int JunctionPointCount { get; private set; }

        // ------------------------------------------------------------------------------------------------------------ requests

        /// <summary>Queues a new shape for a trail (the tool's node and edge handles, an inserted node). <paramref name="what"/> names the
        /// edit in the log and the undo step.</summary>
        public void RequestEdit(Entity trail, TrailShape shape, string what, string source) =>
            m_Requests.Add(new Request { Op = Op.Edit, Target = trail, Shape = shape, Text = what, Source = source });

        /// <summary>Queues a split at control node <paramref name="node"/> (an index into the trail's points).</summary>
        public void RequestSplit(Entity trail, int node, string source) =>
            m_Requests.Add(new Request { Op = Op.Split, Target = trail, Index = node, Source = source });

        /// <summary>Queues a split at the place <paramref name="atM"/> m along the trail (the bar's Split): a control node is set there.</summary>
        internal void RequestSplitAt(Entity trail, float atM, string source) =>
            m_Requests.Add(new Request { Op = Op.Split, Target = trail, Index = -1, At = atM, Source = source });

        /// <summary>Queues a join of two trails whose end and start meet (either order).</summary>
        public void RequestJoin(Entity a, Entity b, string source) =>
            m_Requests.Add(new Request { Op = Op.Join, Target = a, Other = b, Source = source });

        /// <summary>Queues the cut of the section between control nodes <paramref name="fromNode"/> and <paramref name="toNode"/>.</summary>
        public void RequestCut(Entity trail, int fromNode, int toNode, string source) =>
            m_Requests.Add(new Request { Op = Op.Cut, Target = trail, Index = fromNode, Index2 = toNode, Source = source });

        /// <summary>Queues a kind and flag change (KeepKind keeps the kind; only the bits in <paramref name="mask"/> change).</summary>
        public void RequestFeatures(Entity trail, byte kind, int mask, int bits, string source) =>
            m_Requests.Add(new Request { Op = Op.Features, Target = trail, Kind = kind, Mask = mask, Flags = bits, Source = source });

        /// <summary>Queues snow guns for every trail of the list that can have them and has none: one price, one undo step.</summary>
        internal void RequestSnowGuns(List<Entity> trails, string source) =>
            m_Requests.Add(new Request { Op = Op.SnowGuns, Targets = new List<Entity>(trails), Source = source });

        /// <summary>The hub's Closed check. FlagClosed set or clear through the features edit (KeepKind, mask
        /// FlagClosed alone: free, one undo step, Version bumps so the catalog's Open and the routing follow). Any trail kind. Free also
        /// when m_Paid lags the fee (TrailRules.FeaturesCharge: charge 0, m_Paid as it was).</summary>
        public void RequestClosed(Entity trail, bool closed, string source) =>
            RequestFeatures(trail, KeepKind, TrailRules.FlagClosed, TrailRules.ClosedBits(closed), source);

        /// <summary>The hub's Groomed toggle on a trail (SkiRunReemitSystem routes trails here): checks now, applies at the next PostTool.
        /// Returns what happens (the trigger's log line).</summary>
        internal string RequestGroomed(Entity trail, bool groomed, string source)
        {
            if (!m_Game)
                return "refused: not in a game";
            if (!IsLiveTrail(trail))
                return "refused: not a live trail";
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(trail);
            if (t.m_Kind == TrailRules.TrailCatTrack)
                return "refused: a cat track is always groomed";
            if (t.m_Kind != TrailRules.TrailGroomed && t.m_Kind != TrailRules.TrailNatural)
                return "refused: this trail kind has no Groomed toggle";
            if ((t.m_Kind == TrailRules.TrailGroomed) == groomed)
                return groomed ? "nothing to do: already groomed" : "nothing to do: already natural";
            RequestFeatures(trail, groomed ? TrailRules.TrailGroomed : TrailRules.TrailNatural, 0, 0, source);
            return "queued (trail kind)";
        }

        // ------------------------------------------------------------------------------------------------------------ edits

        private void Edit(Entity e, TrailShape shape, string what, string source)
        {
            what = what ?? "edit";
            if (!IsLiveTrail(e))
            {
                Refuse("NOTHING", 0, $"[{what}] {SkiLog.Ent(e)} is not a live trail", source);
                return;
            }
            if (RefuseBowl(e, what, source))
                return;
            // An edit may not add a major road crossing, nor ground outside the city; what a save holds stays (the old shape's count)
            TrailShape old = ShapeOf(e);
            string refusal = TrailRules.Refusal(shape, MajorRoads(true), old) ?? CityLand.Refusal(Land(), shape, old);
            if (refusal != null)
            {
                Refuse(refusal, 0, $"[{what}] {SkiLog.Ent(e)}: {refusal}", source);
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            int fee = TrailRules.Fee(t.m_Kind, t.m_Flags, TrailRules.AreaM2(shape));
            if (fee < 0)
            {
                Refuse("REFUSE_SHAPE", 0, $"[{what}] {SkiLog.Ent(e)}: unknown kind {t.m_Kind}", source);
                return;
            }
            // the fee delta on the geometry share only; the park features follow the new shape (dropped ones refunded)
            FeatureSpread fs = SpreadFeatures(FeaturesOf(e), t.m_Flags, shape);
            int charge = TrailRules.EditCharge(TerrainParkRules.GeometryPaid(t.m_Paid, fs?.BeforePaid ?? 0), fee, out int newPaid);
            if (!TryPay(charge, out long money))
            {
                Refuse("REFUSE_MONEY", charge, $"[{what}] {SkiLog.Ent(e)}: costs {charge}, the city has {money}", source);
                return;
            }
            Snapshot snap = Take(e, true);   // with its snow: the undo lays it back as it was
            t = snap.Trail;                  // its open bit as Take read it
            WritePoints(e, shape, snap.Points);
            EntityManager.SetComponentData(e, PieceValue(t, newPaid, fs, 0, false).Unpinned());
            int dropRefund = fs?.DroppedRefund ?? 0;
            if (fs != null)
                WriteFeatures(e, fs.Kept[0]);
            AddMoney(dropRefund);
            newPaid += fs?.KeptPaid(0) ?? 0;
            ReshapeHazard(e, snap, shape);
            var step = new UndoStep { What = what, Charged = TrailRules.ChargedForCost(charge) + TrailRules.ChargedForRefund(dropRefund) };
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            PushUndo(step);
            Version++;
            // the new ground the edit gave the trail loses its trees (TrailTreeRules; a glade trail keeps its trees, the glade tool
            // sets them). This step's undo stands them up again.
            if (TrailTreeRules.EditFells(IsGladeTrail(e)))
                FellTreesIn(e, shape, RunSourceRules.TrailRing(ShapeOf(snap.Points)), what + " " + source, step);
            SlopeBand band = RateRing(shape, out SlopeBand b, out float g) ? b : SlopeBand.Flat;
            Notice(charge > 0 ? "EDITED" : "EDITED_FREE", charge, band, band == SlopeBand.Flat ? float.NaN : g);
            DropNotice(fs);
            Mod.Log.Info($"{Tag} [{what}] {SkiLog.Ent(e)}: {snap.Points.Length} -> {shape.Count} points, fee now {fee}, charged {charge}, m_Paid " +
                         $"{t.m_Paid} -> {newPaid}, rated {band} (ring){((t.m_Flags & TrailRules.FlagBandPinned) != 0 ? ", band pin cleared" : "")}" +
                         $"{SpreadLine(fs)} ({source})");
        }

        private void SplitAt(Entity e, int k, float atM, string source)
        {
            if (!IsLiveTrail(e))
            {
                Refuse("NOTHING", 0, $"[split] {SkiLog.Ent(e)} is not a live trail", source);
                return;
            }
            if (RefuseBowl(e, "split", source))
                return;
            TrailShape shape = ShapeOf(e);
            if (k < 0)
                shape = TrailEditRules.InsertNode(shape, atM, out k);   // the snapshot below keeps the points as they were
            if (!TrailEditRules.Split(shape, k, out TrailShape head, out TrailShape tail))
            {
                Refuse("REFUSE_SPLIT", 0, $"[split] {SkiLog.Ent(e)} at point {k} of {shape.Count}: not an inner node, or a piece under " +
                                           $"{TrailRules.MinLengthM:F0} m", source);
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            FeatureSpread fs = SpreadFeatures(FeaturesOf(e), t.m_Flags, head, tail);   // features go with their piece
            int[] paid = TrailEditRules.SplitPaid(TerrainParkRules.GeometryPaid(t.m_Paid, fs?.BeforePaid ?? 0),
                new[] { TrailRules.AreaM2(head), TrailRules.AreaM2(tail) });
            Snapshot snap = Take(e, true);
            t = snap.Trail;
            WritePoints(e, head, snap.Points);
            EntityManager.SetComponentData(e, PieceValue(t, paid[0], fs, 0, false).Unpinned());
            ClipKeptHazard(e, snap, head, 0);
            Entity f = NewPiece(snap, tail, PieceValue(t, paid[1], fs, 1, true).Unpinned(), TrailHazardEditRules.OffsetCm(shape, k));
            int dropRefund = fs?.DroppedRefund ?? 0;
            if (fs != null)
            {
                WriteFeatures(e, fs.Kept[0]);
                WriteFeatures(f, fs.Kept[1]);
                paid[0] += fs.KeptPaid(0);
                paid[1] += fs.KeptPaid(1);
            }
            float splitM = TrailRules.Arc(shape.Pos)[k];
            SnowSystem?.Relay(e, 0f, splitM, snap.Snow);   // each piece keeps the snow of its place
            SnowSystem?.Relay(f, splitM, TrailRules.LengthM(shape), snap.Snow);
            AddMoney(dropRefund);
            int trees = MoveTrees(e, f, RunSourceRules.TrailRing(tail), RunSourceRules.TrailRing(head));
            var step = new UndoStep { What = "split", Charged = TrailRules.ChargedForRefund(dropRefund) };
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            step.Created.Add(f);
            PushUndo(step);
            Version++;
            Notice("SPLIT", 0);
            DropNotice(fs);
            Mod.Log.Info($"{Tag} [split] {SkiLog.Ent(e)} at point {k}: upper {head.Count} points (m_Paid {paid[0]}), lower {SkiLog.Ent(f)} {tail.Count} points " +
                         $"(m_Paid {paid[1]}), {trees} glade tree(s) moved to the lower piece{SpreadLine(fs)} ({source})");
        }

        private void JoinTrails(Entity a, Entity b, string source)
        {
            if (!IsLiveTrail(a) || !IsLiveTrail(b) || a == b)
            {
                Refuse("NOTHING", 0, $"[join] {SkiLog.Ent(a)} + {SkiLog.Ent(b)}: not two live trails", source);
                return;
            }
            if (RefuseBowl(a, "join", source) || RefuseBowl(b, "join", source))
                return;
            TrailShape sa = ShapeOf(a), sb = ShapeOf(b);
            TrailShape j = TrailEditRules.Join(sa, sb);
            if (j == null && TrailEditRules.Join(sb, sa) != null)
            {
                Entity x = a; a = b; b = x;
                TrailShape xs = sa; sa = sb; sb = xs;
                j = TrailEditRules.Join(sa, sb);
            }
            if (j == null)
            {
                Refuse("REFUSE_JOIN", 0, $"[join] {SkiLog.Ent(a)} + {SkiLog.Ent(b)}: no end meets a start within {TrailEditRules.JoinM:F0} m", source);
                return;
            }
            SkiTrail ta = EntityManager.GetComponentData<SkiTrail>(a), tb = EntityManager.GetComponentData<SkiTrail>(b);
            // The effective feature bits (a natural trail's stale bits from an older save never refuse a join)
            int bitsA = TrailRules.JoinFeatureBits(ta.m_Kind, ta.m_Flags), bitsB = TrailRules.JoinFeatureBits(tb.m_Kind, tb.m_Flags);
            if (ta.m_Kind != tb.m_Kind || bitsA != bitsB || ta.m_Source != tb.m_Source)
            {
                Refuse("REFUSE_JOIN_KIND", 0, $"[join] {SkiLog.Ent(a)} + {SkiLog.Ent(b)}: kind {ta.m_Kind}/{tb.m_Kind}, features 0x{bitsA:X}/" +
                                               $"0x{bitsB:X} or source {SkiLog.Ent(ta.m_Source)}/{SkiLog.Ent(tb.m_Source)} differ", source);
                return;
            }
            string refusal = TrailRules.Refusal(j) ?? CityLand.JoinRefusal(Land(), j, sa, sb);
            if (refusal != null)
            {
                Refuse(refusal, 0, $"[join] {SkiLog.Ent(a)} + {SkiLog.Ent(b)}: {refusal}", source);
                return;
            }
            int fee = TrailRules.Fee(ta.m_Kind, ta.m_Flags, TrailRules.AreaM2(j));
            // both trails' features re-projected onto the joined spine; the fee delta on the geometry share only
            SkiTrailFeature[] fa = FeaturesOf(a), fb = FeaturesOf(b);
            var both = new SkiTrailFeature[fa.Length + fb.Length];
            fa.CopyTo(both, 0);
            fb.CopyTo(both, fa.Length);
            FeatureSpread fs = SpreadFeatures(both, ta.m_Flags | (tb.m_Flags & TrailRules.FlagPark), j);
            int charge = TrailRules.EditCharge(TerrainParkRules.GeometryPaid(ta.m_Paid + tb.m_Paid, fs?.BeforePaid ?? 0), fee, out int newPaid);
            if (!TryPay(charge, out long money))
            {
                Refuse("REFUSE_MONEY", charge, $"[join] {SkiLog.Ent(a)} + {SkiLog.Ent(b)}: costs {charge}, the city has {money}", source);
                return;
            }
            Snapshot snapA = Take(a, true), snapB = Take(b, true);
            ta = snapA.Trail;
            ReleaseOne(b, "join, " + source);
            int trees = MoveTrees(b, a, null, null);
            var old = new SkiTrailPoint[snapA.Points.Length + snapB.Points.Length];
            snapA.Points.CopyTo(old, 0);
            snapB.Points.CopyTo(old, snapA.Points.Length);
            WritePoints(a, j, old);
            SkiTrail joined = PieceValue(ta, newPaid, fs, 0, false).Unpinned();
            int dropRefund = fs?.DroppedRefund ?? 0;
            if (fs != null)
            {
                WriteFeatures(a, fs.Kept[0]);
                if (fs.Kept[0].Count > 0 && (tb.m_Flags & TrailRules.FlagPark) != 0)
                    joined = joined.WithFlags(TrailRules.FlagPark, TrailRules.FlagPark);   // the lower trail's park joins it (a dormant one stays dormant)
                newPaid += fs.KeptPaid(0);
            }
            EntityManager.SetComponentData(a, joined);
            float[] arc = TrailRules.Arc(j.Pos);
            float jointM = arc[sa.Count - 1], joinedM = arc[j.Count - 1];
            SnowSystem?.Relay(a, 0f, joinedM, snapA.Snow?.Over(jointM), snapB.Snow?.Over(joinedM - jointM));   // both trails' snow by place
            AddMoney(dropRefund);
            JoinHazard(a, snapB, j, sa.Count);
            EntityManager.AddComponent<Deleted>(b);
            var step = new UndoStep { What = "join", Charged = TrailRules.ChargedForCost(charge) + TrailRules.ChargedForRefund(dropRefund) };
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(a, snapA));
            step.Deleted.Add(snapB);
            PushUndo(step);
            Version++;
            Notice(charge > 0 ? "JOINED" : "JOINED_FREE", charge);
            DropNotice(fs);
            Mod.Log.Info($"{Tag} [join] {SkiLog.Ent(a)} + {SkiLog.Ent(b)} -> {SkiLog.Ent(a)}: {j.Count} points, m_Paid {ta.m_Paid} + {tb.m_Paid} -> {newPaid} (charged " +
                         $"{charge}), {trees} glade tree(s) moved, {SkiLog.Ent(b)} tagged Deleted{SpreadLine(fs)} ({source})");
        }

        private void CutSection(Entity e, int fromK, int toK, string source)
        {
            if (!IsLiveTrail(e))
            {
                Refuse("NOTHING", 0, $"[cut] {SkiLog.Ent(e)} is not a live trail", source);
                return;
            }
            if (RefuseBowl(e, "cut", source))
                return;
            TrailShape shape = ShapeOf(e);
            if (!TrailEditRules.Cut(shape, fromK, toK, out TrailShape head, out TrailShape tail))
            {
                Refuse("REFUSE_SHAPE", 0, $"[cut] {SkiLog.Ent(e)} points {fromK}-{toK} of {shape.Count}: not two nodes in order", source);
                return;
            }
            if (head == null && tail == null)
            {
                Delete(e, "cut of its only section, " + source, true);   // the whole trail: a plain delete (refund of m_Paid, undoable)
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            float aH = head != null ? TrailRules.AreaM2(head) : 0f, aT = tail != null ? TrailRules.AreaM2(tail) : 0f;
            float rest = math.max(0f, TrailRules.AreaM2(shape) - aH - aT);
            // the features go with the piece they lie on; those in the cut section are refunded with it
            FeatureSpread fs = SpreadFeatures(FeaturesOf(e), t.m_Flags, head, tail);
            int geo = TerrainParkRules.GeometryPaid(t.m_Paid, fs?.BeforePaid ?? 0);
            int[] paid = TrailEditRules.SplitPaid(geo, new[] { aH, aT, rest });
            int refund = TrailRules.Refund(geo - (head != null ? paid[0] : 0) - (tail != null ? paid[1] : 0)) + (fs?.DroppedRefund ?? 0);
            Snapshot snap = Take(e, true);
            t = snap.Trail;
            var felledTrees = new List<FelledTree>();
            float2[] ringHead = head != null ? RunSourceRules.TrailRing(head) : null;
            float2[] ringTail = tail != null ? RunSourceRules.TrailRing(tail) : null;
            ReleaseOne(e, "cut, " + source);
            int felled = DeleteTreesIn(e, RunSourceRules.TrailRing(TrailEditRules.Slice(shape, fromK, toK)), ringHead, ringTail, felledTrees);
            WritePoints(e, head ?? tail, snap.Points);
            int keptK = head != null ? 0 : 1;
            EntityManager.SetComponentData(e, PieceValue(t, paid[keptK], fs, keptK, false).Unpinned());
            if (fs != null)
                WriteFeatures(e, fs.Kept[keptK]);
            ClipKeptHazard(e, snap, head ?? tail, head != null ? 0 : TrailHazardEditRules.OffsetCm(shape, toK));
            Entity f = Entity.Null;
            int moved = 0;
            if (head != null && tail != null)
            {
                f = NewPiece(snap, tail, PieceValue(t, paid[1], fs, 1, true).Unpinned(), TrailHazardEditRules.OffsetCm(shape, toK));
                if (fs != null)
                    WriteFeatures(f, fs.Kept[1]);
                moved = MoveTrees(e, f, ringTail, ringHead);
            }
            float[] arc = TrailRules.Arc(shape.Pos);
            if (head != null)
                SnowSystem?.Relay(e, 0f, arc[fromK], snap.Snow);
            if (tail != null)
                SnowSystem?.Relay(head != null ? f : e, arc[toK], arc[shape.Count - 1], snap.Snow);
            AddMoney(refund);
            var step = new UndoStep { What = "cut", Charged = TrailRules.ChargedForRefund(refund) };
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            if (f != Entity.Null)
                step.Created.Add(f);
            step.Felled.AddRange(felledTrees);
            PushUndo(step);
            Version++;
            Notice("CUT", refund);
            DropNotice(fs);
            Mod.Log.Info($"{Tag} [cut] {SkiLog.Ent(e)} points {fromK}-{toK}: upper {(head != null ? head.Count + " points" : "gone")}, lower " +
                         $"{(tail != null ? (f != Entity.Null ? SkiLog.Ent(f) + " " : "") + tail.Count + " points" : "gone")}; refunded {refund} of m_Paid " +
                         $"{t.m_Paid}; {felled} glade tree(s) of the section deleted, {moved} moved{SpreadLine(fs)} ({source})");
        }

        private void SetFeatures(Entity e, byte kind, int mask, int bits, string source)
        {
            if (!IsLiveTrail(e))
            {
                Refuse("NOTHING", 0, $"[features] {SkiLog.Ent(e)} is not a live trail", source);
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            byte k2 = kind == KeepKind ? t.m_Kind : kind;
            if (k2 != t.m_Kind && !Switchable(t.m_Kind, k2))
            {
                Refuse("REFUSE_KIND", 0, $"[features] {SkiLog.Ent(e)}: kind {t.m_Kind} -> {k2} is no kind switch", source);
                return;
            }
            if ((mask & TrailRules.FeatureMask) != 0 && RefuseBowl(e, "features", source))
                return;   // a bowl is natural: no snowmaking, no lights; closing it and its sign bit stay open
            // The pin is a conversion's and a geometry edit's, never a feature toggle's; the park flag is the park actions'
            // (TrailSystem.Park.cs)
            // The switch to natural clears the guns and lights bits (still free; the paid steps stay paid)
            if (TrailRules.NaturalClearsMask(t.m_Kind, k2, 0) != 0)
            {
                mask |= TrailRules.FeatureMask;
                bits &= ~TrailRules.FeatureMask;
            }
            mask = TrailRules.FeatureRequestMask(mask);
            int f2 = (t.m_Flags & ~mask) | (bits & mask);
            // a park that becomes natural is no park: the flag goes. Its layout stays dormant (saved, paid,
            // not stood, not billed); groomed again and Terrain park On bring it back. Only the hub's Remove all refunds it.
            SkiTrailFeature[] feats = FeaturesOf(e);
            int featPaid = TerrainParkRules.PaidOf(feats);
            bool unpark = !TerrainParkRules.ParkKind(k2) && (t.m_Flags & TrailRules.FlagPark) != 0;
            if (unpark)
                f2 &= ~TrailRules.FlagPark;
            float area = TrailRules.AreaM2(ShapeOf(e));
            int fee = TrailRules.Fee(k2, f2, area);
            if (fee < 0)
            {
                Refuse("REFUSE_SHAPE", 0, $"[features] {SkiLog.Ent(e)}: unknown kind {k2}", source);
                return;
            }
            // a fee-neutral request (Closed, Signs) is free and keeps m_Paid, even when it lags the fee. So is a request that does
            // not raise the fee at today's rates (guns Off, lights Off, Groomed -> natural). And one that turns on only steps paid once
            // already (the hub's "on again costs nothing", RunRow.paidSteps = these bits): TrailRules.FeaturesCharge
            int oldFee = TrailRules.Fee(t.m_Kind, t.m_Flags, area);
            byte paidSteps = EntityManager.TryGetComponent(e, out SkiRunBinding pb) ? (byte)(pb.m_Flags & SkiRunFees.PaidSteps) : (byte)0;
            bool free = TrailRules.FeaturesFree(t.m_Kind, t.m_Flags, k2, f2, oldFee, fee, paidSteps);
            int charge = TrailRules.FeaturesCharge(t.m_Kind, t.m_Flags, k2, f2, t.m_Paid, TerrainParkRules.GeometryPaid(t.m_Paid, featPaid), featPaid,
                                                   oldFee, fee, paidSteps, out int newPaid);
            if (!TryPay(charge, out long money))
            {
                Refuse("REFUSE_MONEY", charge, $"[features] {SkiLog.Ent(e)}: costs {charge}, the city has {money}", source);
                return;
            }
            Snapshot snap = Take(e, k2 != t.m_Kind);   // another kind: with its snow
            t = snap.Trail;
            const int unparkRefund = 0;
            if (unpark)
                Mod.Log.Info($"{Tag} [features] {SkiLog.Ent(e)}: no longer groomed, so no terrain park: {feats.Length} feature(s) kept dormant (saved and paid)");
            EntityManager.SetComponentData(e, t.WithKind(k2).WithFlags(mask | (unpark ? TrailRules.FlagPark : 0), bits & ~TrailRules.FlagPark).WithPaid(newPaid));
            if (!free && EntityManager.TryGetComponent(e, out SkiRunBinding b))   // nothing paid: no paid step to note
            {
                b.m_Flags = (byte)(b.m_Flags | TrailRules.PaidStepsOf(k2, f2));   // a step paid once stays paid (spare rule: only these bits)
                EntityManager.SetComponentData(e, b);
            }
            var step = new UndoStep { What = "features", Charged = TrailRules.ChargedForCost(charge) + TrailRules.ChargedForRefund(unparkRefund) };
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            PushUndo(step);
            Version++;
            if (!TrailRules.ClearsRocks(t.m_Kind) && TrailRules.ClearsRocks(k2))
                FellTreesIn(e, ShapeOf(e), null, "groomed " + source, step.Felled, trees: false);
            Notice(charge > 0 ? "FEATURES" : "FEATURES_FREE", charge);
            Mod.Log.Info($"{Tag} [features] {SkiLog.Ent(e)}: kind {t.m_Kind} -> {k2}, flags 0x{t.m_Flags:X} -> 0x{f2:X}, fee {oldFee} -> {fee}" +
                         $"{(free ? " (not raised or paid before: free)" : "")}, charged {charge} " +
                         $"(m_Paid {t.m_Paid} -> {newPaid}){((f2 & TrailRules.FlagBandPinned) != 0 ? ", band pin kept" : "")} ({source})");
        }

        /// <summary>What snow guns on this trail cost now, as SetFeatures charges it. False for a trail that has them or cannot have them: a
        /// natural trail and a bowl. A cat track gets them for nothing.</summary>
        internal bool TrySnowGunsPrice(Entity e, out int charge)
        {
            charge = 0;
            return IsLiveTrail(e) && TryGunsCharge(e, out _, out charge, out _, out _);
        }

        private bool TryGunsCharge(Entity e, out SkiTrail t, out int charge, out int newPaid, out bool free)
        {
            t = EntityManager.GetComponentData<SkiTrail>(e);
            charge = newPaid = 0;
            free = true;
            if (!TrailRules.TakesGuns(t.m_Kind, t.m_Flags))
                return false;
            int flags = t.m_Flags | TrailRules.FlagSnowmaking;
            float area = TrailRules.AreaM2(ShapeOf(e));
            int oldFee = TrailRules.Fee(t.m_Kind, t.m_Flags, area), fee = TrailRules.Fee(t.m_Kind, flags, area);
            int featPaid = TerrainParkRules.PaidOf(FeaturesOf(e));
            byte steps = EntityManager.TryGetComponent(e, out SkiRunBinding b) ? (byte)(b.m_Flags & SkiRunFees.PaidSteps) : (byte)0;
            free = TrailRules.FeaturesFree(t.m_Kind, t.m_Flags, t.m_Kind, flags, oldFee, fee, steps);
            charge = TrailRules.FeaturesCharge(t.m_Kind, t.m_Flags, t.m_Kind, flags, t.m_Paid, TerrainParkRules.GeometryPaid(t.m_Paid, featPaid), featPaid,
                                               oldFee, fee, steps, out newPaid);
            return true;
        }

        /// <summary>Snow guns for all of them, or for none when the city cannot pay the sum.</summary>
        private void AddSnowGuns(List<Entity> trails, string source)
        {
            var on = new List<Entity>();
            int sum = 0;
            foreach (Entity e in trails)
                if (!on.Contains(e) && TrySnowGunsPrice(e, out int one))
                {
                    on.Add(e);
                    sum += one;
                }
            if (on.Count == 0)
            {
                Refuse("NOTHING", 0, "[guns] no trail here can get snow guns", source);
                return;
            }
            if (!TryPay(sum, out long money))
            {
                Refuse("REFUSE_MONEY", sum, $"[guns] {on.Count} trail(s) cost {sum}, the city has {money}", source);
                return;
            }
            var step = new UndoStep { What = "snow guns", Charged = TrailRules.ChargedForCost(sum) };
            foreach (Entity e in on)
            {
                step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, Take(e)));
                TryGunsCharge(e, out SkiTrail t, out int cost, out int newPaid, out bool free);
                step.Costs.Add(cost);
                EntityManager.SetComponentData(e, t.WithFlags(TrailRules.FlagSnowmaking, TrailRules.FlagSnowmaking).WithPaid(newPaid));
                if (!free && EntityManager.TryGetComponent(e, out SkiRunBinding b))
                {
                    b.m_Flags = (byte)(b.m_Flags | TrailRules.PaidStepsOf(t.m_Kind, t.m_Flags | TrailRules.FlagSnowmaking));
                    EntityManager.SetComponentData(e, b);   // spare rule: only the paid steps
                }
            }
            PushUndo(step);
            Version++;
            Notice(sum > 0 ? "FEATURES" : "FEATURES_FREE", sum);
            Mod.Log.Info($"{Tag} [guns] snow guns on {on.Count} trail(s), charged {sum} ({source})");
        }

        /// <summary>Groomed and natural into each other, and a graded road back to one of them (TrailSystem.Ground.cs grades the way there).</summary>
        private static bool Switchable(byte from, byte to) =>
            (to == TrailRules.TrailGroomed || to == TrailRules.TrailNatural) &&
            (from == TrailRules.TrailGroomed || from == TrailRules.TrailNatural || from == TrailRules.TrailCatTrack);

        /// <summary>The corridor edits refuse a bowl (a bowl changes by its brush, TrailSystem.Bowls.cs). True when refused.</summary>
        private bool RefuseBowl(Entity e, string what, string source)
        {
            if (EntityManager.GetComponentData<SkiTrail>(e).m_Kind != TrailRules.TrailBowl)
                return false;
            Refuse("REFUSE_BOWL_EDIT", 0, $"[{what}] {SkiLog.Ent(e)} is a bowl: its brush changes it", source);
            return true;
        }

        /// <summary>Dev / bridge only: pins a band on a trail (as the conversion does: m_Rating + FlagBandPinned) or clears the pin (band
        /// 0). Immediate, no undo, no money.</summary>
        internal string DevPin(Entity e, byte band)
        {
            if (!IsLiveTrail(e))
                return "not a live trail";
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            SkiTrail v = band == 0 ? t.Unpinned()
                                   : t.WithFlags(TrailRules.FlagBandPinned, TrailRules.FlagBandPinned);
            v.m_Rating = band;   // m_Rating is the pin's band; only this field and the bit change
            EntityManager.SetComponentData(e, v);
            Version++;
            return $"{SkiLog.Ent(e)} pin {(band == 0 ? "cleared" : "band " + (SlopeBand)band)}, flags 0x{v.m_Flags:X}";
        }

        // ------------------------------------------------------------------------------------------------------------ helpers

        /// <summary>A notice from the tool (a Shift click with nothing to join).</summary>
        internal void ToolNotice(string key) => Notice(key, 0);
        /// <summary>The pending trail's notices with a sum (a Create refused for money names the fee).</summary>
        internal void ToolNotice(string key, int money) => Notice(key, money);

        private void Refuse(string key, int money, string line, string source)
        {
            Notice(key, money);
            Mod.Log.Info($"{Tag} {line} ({source})");
        }

        /// <summary>Writes a shape into a trail's point buffer. A point at the same cm position as an old one keeps that one's m_Aux
        /// (the spare rule); the flags come from the shape (ShapeOf keeps every bit as read).</summary>
        private void WritePoints(Entity e, TrailShape shape, SkiTrailPoint[] old)
        {
            var aux = new Dictionary<long, int>();
            if (old != null)
                foreach (SkiTrailPoint p in old)
                    if (p.m_Aux != 0)
                        aux[Key(p.m_X, p.m_Z)] = p.m_Aux;
            DynamicBuffer<SkiTrailPoint> buf = EntityManager.GetBuffer<SkiTrailPoint>(e);
            buf.ResizeUninitialized(shape.Count);
            for (int i = 0; i < shape.Count; i++)
            {
                SkiTrailPoint p = SkiTrailPoint.New(TrailRules.ToCm(shape.Pos[i].x), TrailRules.ToCm(shape.Pos[i].y), TrailRules.ToCm(shape.Width[i]), shape.Flags[i]); // SPARE-OK: WritePoints carries m_Aux of a point at the same cm position
                if (aux.TryGetValue(Key(p.m_X, p.m_Z), out int a))
                    p.m_Aux = a;
                buf[i] = p;
            }
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>The kept entity of a split or a cut keeps its hazard state; its debris span is clipped to its new shape
        /// (shifted by <paramref name="offsetCm"/> when the kept piece is a cut's tail). A head above the debris opens at the next hazard
        /// pass. An undo puts the span back (TrailSystem.Restore).</summary>
        private void ClipKeptHazard(Entity e, Snapshot snap, TrailShape kept, int offsetCm)
        {
            if (snap.HasHazard && kept != null && EntityManager.TryGetComponent(e, out SkiTrailHazard hz))
            {
                EntityManager.SetComponentData(e, TrailHazardEditRules.Piece(hz, offsetCm, kept));
                SkiHazardSystem.Current?.RefreshReason(e);
            }
        }

        /// <summary>The joined trail keeps the lower trail's debris (shifted into the joined spine, merged
        /// with its own: TrailHazardEditRules.Joined). A split and a join never clear debris. The undo restores both (Restore, Recreate).</summary>
        private void JoinHazard(Entity a, Snapshot snapB, TrailShape joined, int upperCount)
        {
            if (!snapB.HasHazard || !EntityManager.TryGetComponent(a, out SkiTrailHazard hz))
                return;
            uint now = World.GetOrCreateSystemManaged<SimulationSystem>().frameIndex;
            SkiTrailHazard r = TrailHazardEditRules.Joined(hz, true, snapB.Hazard, TrailHazardEditRules.JoinOffsetCm(joined, upperCount), now);
            if (r.m_DebrisFromCm == hz.m_DebrisFromCm && r.m_DebrisToCm == hz.m_DebrisToCm && r.m_DebrisUntilFrame == hz.m_DebrisUntilFrame &&
                r.m_Flags == hz.m_Flags)
                return;
            EntityManager.SetComponentData(a, r);
            SkiHazardSystem.Current?.RefreshReason(a);
            Mod.Log.Info($"{Tag} [join] {SkiLog.Ent(a)}: the lower trail's avalanche debris joins it ({r.m_DebrisFromCm / 100f:F0}-{r.m_DebrisToCm / 100f:F0} m)");
        }

        /// <summary>A reshape clips the debris span to the new length (TrailHazardEditRules.Reshaped), with
        /// a log line when it changes.</summary>
        private void ReshapeHazard(Entity e, Snapshot snap, TrailShape shape)
        {
            if (!snap.HasHazard || !EntityManager.TryGetComponent(e, out SkiTrailHazard hz))
                return;
            SkiTrailHazard r = TrailHazardEditRules.Reshaped(hz, shape, out string what);
            if (what == null)
                return;
            EntityManager.SetComponentData(e, r);
            SkiHazardSystem.Current?.RefreshReason(e);
            Mod.Log.Info($"{Tag} [edit] {SkiLog.Ent(e)}: {what}");
        }

        /// <summary>A new trail for a piece of <paramref name="from"/> (split, cut): the given SkiTrail value, the shape, the binding (its bind
        /// fee stays with the original), the rules stamp, a name pick of its own, and the hazard state as read with
        /// the debris span moved into the piece (SkiTrailHazard.ForPiece): a split never re-arms the lower piece at danger 0 or opens a risk
        /// closure. The upper piece keeps its entity and its state (debris included: it holds the start zone).</summary>
        private Entity NewPiece(Snapshot from, TrailShape shape, SkiTrail value, int offsetCm)
        {
            Entity f = EntityManager.CreateEntity();
            EntityManager.AddComponentData(f, value);
            EntityManager.AddBuffer<SkiTrailPoint>(f);
            WritePoints(f, shape, from.Points);
            if (from.HasBinding)
            {
                SkiRunBinding b = from.Binding;
                b.m_PaidAmount = 0;   // the bind fee is the original's (SkiRunBinding.m_PaidAmount); m_Paid carries the trail money
                if (!m_Ownership.IsLiveGate(b.m_Gate))
                    b.m_Gate = NearestGate(shape);
                EntityManager.AddComponentData(f, b);
            }
            if (from.HasStamp)
                EntityManager.AddComponentData(f, from.Stamp);
            if (from.HasSnowOrder)
                EntityManager.AddComponentData(f, from.SnowOrder);   // beside the trail it was cut from; the default order parts the two
            if (from.HasLoad)
                EntityManager.AddComponentData(f, from.Load);
            if (from.HasHazard)
            {
                EntityManager.AddComponentData(f, TrailHazardEditRules.Piece(from.Hazard, offsetCm, shape));
                SkiHazardSystem.Current?.RefreshReason(f);   // a piece with debris reads closed now, not at the next pass
            }
            SlopeBand band = RateRing(shape, out SlopeBand rb, out float _) ? rb : ProfileOf(shape).Band;
            int index = PickName(shape, band, value.m_Kind, out byte form);
            EntityManager.AddComponentData(f, new SkiRunName(index, form));
            LastCreated = f;
            Created++;
            return f;
        }

        private void ReleaseOne(Entity e, string source)
        {
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                var arr = one;
                arr[0] = e;
                ReleaseRidersOn(arr, source);
            }
        }

        private void EnsureEditQueries()
        {
            if (m_EditQueries)
                return;
            m_EditQueries = true;
            m_TreeMembers = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunTreeMember>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        /// <summary>Glade trees of <paramref name="from"/> now belong to <paramref name="to"/>: all of them (null rings), or those inside
        /// <paramref name="inside"/> and not inside <paramref name="except"/>. Returns how many moved.</summary>
        private int MoveTrees(Entity from, Entity to, float2[] inside, float2[] except)
        {
            EnsureEditQueries();
            if (m_TreeMembers.IsEmptyIgnoreFilter)
                return 0;
            int moved = 0;
            using (NativeArray<Entity> trees = m_TreeMembers.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiRunTreeMember> tags = m_TreeMembers.ToComponentDataArray<SkiRunTreeMember>(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> xf = m_TreeMembers.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
            {
                for (int i = 0; i < trees.Length; i++)
                {
                    if (tags[i].m_Run != from)
                        continue;
                    float2 p = xf[i].m_Position.xz;
                    if (inside != null && (!RunSourceRules.Inside(inside, p) || (except != null && RunSourceRules.Inside(except, p))))
                        continue;
                    SkiRunTreeMember tag = tags[i];
                    tag.m_Run = to;   // spare rule: the tag as read, only the run changed
                    EntityManager.SetComponentData(trees[i], tag);
                    moved++;
                }
            }
            return moved;
        }

        /// <summary>Deletes the glade trees of <paramref name="run"/> inside <paramref name="ring"/> and outside the keep rings (a cut
        /// section's trees: as a deleted trail's). Plain Deleted (the bulldozer's end state). <paramref name="felled"/> notes them for the undo.</summary>
        private int DeleteTreesIn(Entity run, float2[] ring, float2[] keepA, float2[] keepB, List<FelledTree> felled)
        {
            EnsureEditQueries();
            if (ring == null || m_TreeMembers.IsEmptyIgnoreFilter)
                return 0;
            var doomed = new List<Entity>();
            using (NativeArray<Entity> trees = m_TreeMembers.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiRunTreeMember> tags = m_TreeMembers.ToComponentDataArray<SkiRunTreeMember>(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> xf = m_TreeMembers.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
            {
                for (int i = 0; i < trees.Length; i++)
                {
                    if (tags[i].m_Run != run)
                        continue;
                    float2 p = xf[i].m_Position.xz;
                    if (RunSourceRules.Inside(ring, p) && (keepA == null || !RunSourceRules.Inside(keepA, p)) &&
                        (keepB == null || !RunSourceRules.Inside(keepB, p)))
                        doomed.Add(trees[i]);
                }
            }
            foreach (Entity t in doomed)
            {
                if (EntityManager.HasComponent<Game.Objects.Tree>(t))
                    felled.Add(FelledOf(t));
                RunAreaEmit.DeleteLikeBulldozer(EntityManager, t);
            }
            return doomed.Count;
        }

        // ------------------------------------------------------------------------------------------------------------ reads

        /// <summary>Every junction between the live trails (TrailEditRules.FindJunctions; From / To index Trails()), rebuilt when Version
        /// changed. Never saved: a load rebuilds them from the end points.</summary>
        public IReadOnlyList<TrailJunction> Junctions()
        {
            if (m_JunctionVersion == Version)
                return m_Junctions;
            m_JunctionVersion = Version;
            IReadOnlyList<Entry> trails = Trails();
            m_JunctionShapes.Clear();
            for (int i = 0; i < trails.Count; i++)
                m_JunctionShapes.Add(trails[i].Shape);
            TrailEditRules.FindJunctions(m_JunctionShapes, m_Junctions);
            JunctionPointCount = TrailEditRules.JunctionPoints(m_Junctions);
            return m_Junctions;
        }

        /// <summary>The index of a trail in Trails(), -1 when it is not a live trail.</summary>
        internal int IndexOf(Entity e)
        {
            IReadOnlyList<Entry> trails = Trails();
            for (int i = 0; i < trails.Count; i++)
                if (trails[i].Entity == e)
                    return i;
            return -1;
        }

        /// <summary>The lift stations' plan positions (LiftCensusSystem, its last build): tops and bottoms, the snap targets of a stroke.
        /// Empty when the census is not armed.</summary>
        internal void LiftStations(List<float2> tops, List<float2> bottoms)
        {
            tops.Clear();
            bottoms.Clear();
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (m_LiftCensus == null || !m_LiftCensus.IsArmed)
                return;
            for (int i = 0; i < m_LiftCensus.StationCount; i++)
            {
                LiftCensus.Station st = m_LiftCensus.StationAt(i);
                if (!math.all(math.isfinite(st.Position)))
                    continue;
                (st.IsBase ? bottoms : tops).Add(st.Position.xz);
            }
        }

        /// <summary>The same stations with their heights (the skiers' reach, SkiLinkRules).</summary>
        internal void LiftStations(List<float3> tops, List<float3> bottoms)
        {
            tops.Clear();
            bottoms.Clear();
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (m_LiftCensus == null || !m_LiftCensus.IsArmed)
                return;
            for (int i = 0; i < m_LiftCensus.StationCount; i++)
            {
                LiftCensus.Station st = m_LiftCensus.StationAt(i);
                if (math.all(math.isfinite(st.Position)))
                    (st.IsBase ? bottoms : tops).Add(st.Position);
            }
        }

        /// <summary>The terrain height at a plan point, for a pure rule that asks for a few (0 without height data).</summary>
        internal System.Func<float2, float> GroundY()
        {
            TerrainHeightData hd = m_Terrain.GetHeightData();
            return p =>
            {
                TerrainHeightData h = hd;
                return h.isCreated ? TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y)) : 0f;
            };
        }

        /// <summary>The lift stations' solid ground (StationGroundRules), from the census. Empty when it is not armed.</summary>
        internal void LiftStationGrounds(List<StationGround> into)
        {
            into.Clear();
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (m_LiftCensus == null || !m_LiftCensus.IsArmed)
                return;
            for (int i = 0; i < m_LiftCensus.StationCount; i++)
            {
                LiftCensus.Station st = m_LiftCensus.StationAt(i);
                if (math.all(math.isfinite(st.Position)))
                    into.Add(StationGroundRules.Of(st.Type == LiftCensus.NoType ? -1 : st.Type, st.IsBase, st.Position.xz, st.Position.y, st.Axis));
            }
        }

        /// <summary>The area rater on the trail's outline ring (RunSourceRules.TrailRing at today's terrain) and its center line: the catalog's
        /// and the hub's band. About a frame for a long trail. False without terrain heights or when the rater refuses.</summary>
        internal bool RateRing(TrailShape shape, out SlopeBand band, out float ratingGrade) =>
            RateRing(RunSourceRules.TrailRing(shape), out band, out ratingGrade, TrailRules.SpineOf(shape?.Pos));

        /// <summary>The area rater on any plan ring (a bowl's outline: no <paramref name="spine"/>, its fall line is not its only way).</summary>
        internal bool RateRing(float2[] ring, out SlopeBand band, out float ratingGrade, SpineLine spine = null)
        {
            band = SlopeBand.Flat;
            ratingGrade = 0f;
            if (ring == null || ring.Length < 3)
                return false;
            TerrainHeightData hd = m_Terrain.GetHeightData(true);
            if (!hd.isCreated)
                return false;
            var nodes = new float3[ring.Length];
            for (int k = 0; k < ring.Length; k++)
                nodes[k] = new float3(ring[k].x, TerrainUtils.SampleHeight(ref hd, new float3(ring[k].x, 0f, ring[k].y)), ring[k].y);
            float texel = 1f / hd.scale.x;                            // the catalog's RateOne (TerrainSystem.cs:2619-2620)
            var origin = new double2(-hd.offset.x, -hd.offset.z);
            var sampler = new TerrainHeightSampler(hd);
            RateStatus status = SkiRunRater.Rate(nodes, nodes.Length, origin, ref sampler, texel, 0, m_RateGrid, null, m_RateResult,
                out int _, out float _, out float _);
            if (status != RateStatus.Rated)
                return false;
            SkiSlopeClassifier.AddSpine(m_RateResult, spine, p => { TerrainHeightData h = hd; return TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y)); });
            band = m_RateResult.Band;
            ratingGrade = m_RateResult.RatingGrade;
            return true;
        }

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeEditTypes()
        {
            GetComponentLookup<SkiRunTreeMember>(isReadOnly: true);
            GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
        }
    }
}
