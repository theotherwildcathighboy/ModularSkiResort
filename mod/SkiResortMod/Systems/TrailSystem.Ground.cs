// The Ground option of a built trail (the hub's row): as it is, a graded road, or a graded road that only digs. A graded road is the cat track
// kind (TrailRules.TrailCatTrack): no saved type is new. To a road: the trail's own line at one width is solved and graded, with the
// checks a drawn cat track has, and paid as one. A refusal leaves everything as it was and says why in the row (JoinRefusal).
// Back to "as it is" changes the kind only: the graded ground stays. One undo step each way, the ground, trees and snow included.
// The terrain write is behind TrailSystem.TrackEarth.cs. Engine notes: EngineNotes/TrailSystem.TrackEarth.md

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The Ground option of a trail (the hub's setTrailGround value). A built road does not remember DigOnly: it is Graded.</summary>
    public enum TrailGround : byte { AsIs, Graded, DigOnly }

    public sealed partial class TrailSystem
    {
        /// <summary>Queues a change of the trail's Ground option for the next PostTool. Returns what happens (the trigger's log line).</summary>
        internal string RequestGround(Entity trail, TrailGround ground, string source)
        {
            if (!m_Game || !IsLiveTrail(trail))
                return "refused: not a live trail";
            byte kind = EntityManager.GetComponentData<SkiTrail>(trail).m_Kind;
            if (kind == TrailRules.TrailBowl)
                return "refused: a bowl has no Ground option";
            if ((kind == TrailRules.TrailCatTrack) == (ground != TrailGround.AsIs))
                return "nothing to do: already so";
            m_Requests.Add(new Request { Op = Op.Ground, Target = trail, Kind = (byte)ground, Source = source });
            return "queued";
        }

        /// <summary>What making <paramref name="e"/> a road costs now, as ApplyGround charges it. False for a road and a bowl.</summary>
        internal bool TryRoadPrice(Entity e, bool digOnly, out int charge)
        {
            charge = 0;
            if (!IsLiveTrail(e))
                return false;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            if (t.m_Kind == TrailRules.TrailCatTrack || t.m_Kind == TrailRules.TrailBowl)
                return false;
            TrailShape shape = ShapeOf(e);
            if (shape.Count < 2)
                return false;
            charge = RoadCharge(t, shape, CatTrackModeRules.RoadWidth(shape, digOnly), FeaturesPaid(e), out _);
            return true;
        }

        private static int RoadCharge(SkiTrail t, TrailShape shape, float widthM, int featPaid, out int newPaid)
        {
            int fee = TrailRules.Fee(TrailRules.TrailCatTrack, t.m_Flags, TrailRules.LengthM(shape) * widthM);
            int charge = TrailRules.EditCharge(TerrainParkRules.GeometryPaid(t.m_Paid, featPaid), fee, out int geo);
            newPaid = geo + featPaid;   // the park's layout stays with the trail, dormant and paid (as Groomed off does)
            return charge;
        }

        private void ApplyGround(Entity e, TrailGround ground, string source)
        {
            if (!IsLiveTrail(e))
            {
                Refuse("NOTHING", 0, $"[ground] {SkiLog.Ent(e)} is not a live trail", source);
                return;
            }
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            if (t.m_Kind == TrailRules.TrailBowl || (t.m_Kind == TrailRules.TrailCatTrack) == (ground != TrailGround.AsIs))
                return;   // changed since the request
            if (ground == TrailGround.AsIs)
            {
                byte steps = EntityManager.TryGetComponent(e, out SkiRunBinding b) ? (byte)(b.m_Flags & SkiRunFees.PaidSteps) : (byte)0;
                SetFeatures(e, TrailRules.TrailGroomed, TrailRules.FeatureMask | TrailRules.FlagTwoWay, TrailRules.OffRoadBits(t.m_Flags, steps), source);
                return;
            }
            GradeToRoad(e, t, ground == TrailGround.DigOnly, source);
        }

        private void GradeToRoad(Entity e, SkiTrail t, bool digOnly, string source)
        {
            TrailShape old = ShapeOf(e);
            float width = CatTrackModeRules.RoadWidth(old, digOnly);
            TrailShape drawn = CatTrackModeRules.ToCatTrack(old, width);
            string key = TrailRules.Refusal(drawn, MajorRoads(true), old) ?? CityLand.Refusal(Land(), drawn, old);
            if (key != null)
            {
                RefuseRoad(e, key == "REFUSE_HIGHWAY" ? GradeMsg.Of("JOIN_HIGHWAY")
                    : key == CityLand.RefuseTrail ? GradeGuards.Reason(GradeGuardKind.CityLimits) : GradeGuards.Reason(GradeGuardKind.RunShape), key, source);
                return;
            }
            int charge = RoadCharge(t, old, width, FeaturesPaid(e), out int newPaid);
            if (!TrailRules.CanPay(CityMoney, charge))
            {
                Refuse("REFUSE_MONEY", charge, $"[ground] {SkiLog.Ent(e)}: the road costs {charge}, the city has {CityMoney}", source);
                return;
            }
            Snapshot snap = Take(e, true);   // with its snow: the undo lays it back as it was
            var step = new UndoStep { What = "graded road", Charged = TrailRules.ChargedForCost(charge) };
            GradeMsg why = WriteRoad(e, drawn, width, digOnly, step, out TrailShape shape, out string line);
            if (!why.IsEmpty)
            {
                RefuseRoad(e, why, line, source);
                return;
            }
            TryPay(charge, out _);   // CanPay passed above
            WritePoints(e, shape, snap.Points);
            const int clear = TrailRules.FlagPark | TrailRules.FlagTwoWay;
            EntityManager.SetComponentData(e, t.WithKind(TrailRules.TrailCatTrack).WithFlags(clear, TrailRules.FlagTwoWay).WithPaid(newPaid).Unpinned());
            ReshapeHazard(e, snap, shape);
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            PushUndo(step);
            Version++;
            m_JoinRefusal = default;
            int felled = FellMembers(e, step) + FellTreesIn(e, shape, null, "graded road " + source, step);
            Notice(charge > 0 ? "EDITED" : "EDITED_FREE", charge, SlopeBand.Flat, float.NaN);
            Mod.Log.Info($"{Tag} [ground] {SkiLog.Ent(e)}: kind {t.m_Kind} -> a graded road{(digOnly ? ", dig only" : "")}, {width:F1} m wide, charged {charge} " +
                         $"(m_Paid {t.m_Paid} -> {newPaid}), {felled} tree(s) felled; {line} ({source})");
        }

        /// <summary>The trail's own glade trees go too: a road has none. The undo step stands them up again.</summary>
        private int FellMembers(Entity e, UndoStep step)
        {
            if (!IsGladeTrail(e))
                return 0;
            var own = new List<Entity>();
            using (NativeArray<Entity> trees = m_TreeMembers.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiRunTreeMember> tags = m_TreeMembers.ToComponentDataArray<SkiRunTreeMember>(Allocator.Temp))
                for (int i = 0; i < trees.Length; i++)
                    if (tags[i].m_Run == e && EntityManager.HasComponent<Game.Objects.Tree>(trees[i]))
                        own.Add(trees[i]);
            foreach (Entity tree in own)
            {
                step.Felled.Add(FelledOf(tree));
                RunAreaEmit.DeleteLikeBulldozer(EntityManager, tree);
            }
            return own.Count;
        }

        private void RefuseRoad(Entity e, GradeMsg why, string line, string source)
        {
            SetJoinRefusal(e, why, false, true);   // TrailSystem.Joins.cs: the row shows it
            SayGrade(why);
            TrackLine($"NOT GRADED {SkiLog.Ent(e)}: {line}", source);
        }

        /// <summary>The last undo step changed this trail alone: the row's Undo takes it back.</summary>
        internal bool UndoIsOf(Entity e)
        {
            if (m_Undo.Count == 0)
                return false;
            UndoStep s = m_Undo[m_Undo.Count - 1];
            return s.Created.Count == 0 && s.Deleted.Count == 0 && s.Changed.Count == 1 && s.Changed[0].Key == e;
        }
    }
}
