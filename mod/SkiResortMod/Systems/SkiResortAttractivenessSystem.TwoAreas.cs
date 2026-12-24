// What two ski areas in one city share, on the lists of a recompute (LiftServedRule holds the rules):
//   * a lift that serves an open run of another area is not held with its own and has that run's night session (RunsElsewhere)
//   * the runs that hang on the lifts a new Welcome Sign took move to it, once, at the first recompute that knows the sign
//   * the runs of a sign that goes move with its lifts to the sign those join (SkiRunGateCascadeSystem asks, and deletes the rest)
// The placed signs are memory only: a load moves nothing.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortAttractivenessSystem
    {
        private readonly List<Entity> m_PlacedSigns = new List<Entity>(1);   // placed since the last recompute that knew the lifts

        private readonly Dictionary<Entity, int> m_RunsComing = new Dictionary<Entity, int>();   // sign -> the tick its runs moved to it

        /// <summary>Runs moved to this new sign and its score does not hold them yet: it is not "an area without an open run"
        /// (SkiLiftChargeSystem would hold its lifts for a game hour). At most RatingHoldMaxTicks.</summary>
        internal bool RunsComing(Entity sign) =>
            m_RunsComing.Count > 0 && m_RunsComing.TryGetValue(sign, out int at) && m_Tick - at < Tuning.RatingHoldMaxTicks &&
            m_Cur.TryGetSlot(sign, out AreaSlot slot) && slot.Runs.Count == 0;

        /// <summary>SkiRunBindTriggerSystem: the player placed this Welcome Sign now.</summary>
        internal void NotePlacedSign(Entity sign)
        {
            if (!m_PlacedSigns.Contains(sign))
                m_PlacedSigns.Add(sign);
        }

        /// <summary>What the lift (census Row.Id and Row.Top) serves of the other ski areas: runs that count in an area open for skiing. Unknown
        /// while such an area is held for its ratings. Always None in a city with one area.</summary>
        internal ElsewhereRuns RunsElsewhere(Entity id, Entity top) =>
            m_Cur.Elsewhere.TryGetValue(new LiftKey(id, top), out ElsewhereRuns runs) ? runs : ElsewhereRuns.None;

        private void FindRunsElsewhere(Snapshot next, bool censusArmed)
        {
            if (!censusArmed || next.SlotCount < 2)
                return;
            m_RunsElsewhere.Clear();
            bool any = false;
            for (int i = 0; i < m_RunRefs.Count; i++)
            {
                AreaSlot slot = next.Slots[m_RunRefs[i].Slot];
                int run = m_RunRefs[i].Index;
                ElsewhereRuns state = slot.Held ? ElsewhereRuns.Unknown
                    : slot.Result.SeasonRuns <= 0 || !slot.Parts[run].Counted ? ElsewhereRuns.None
                    : SkiResortScore.CountsAsNight(RunFeatures.FromKind(slot.Runs[run].Kind)) ? ElsewhereRuns.OpenLit : ElsewhereRuns.Open;
                m_RunsElsewhere.Add(state);
                any |= state != ElsewhereRuns.None;
            }
            if (!any)
                return;
            for (int s = 0; s < next.SlotCount; s++)
            {
                List<int> own = next.Slots[s].ServeLifts;
                for (int i = 0; i < own.Count; i++)
                {
                    LiftServedRule.Lift lift = m_ServeLifts[own[i]];
                    ElsewhereRuns runs = LiftServedRule.ServesElsewhere(in lift, s, m_Chords, m_RunTops, m_RunAreas, m_RunsElsewhere, m_ServedRoot);
                    if (runs != ElsewhereRuns.None)
                        next.Elsewhere[new LiftKey(LiftCensusSystem.Ent(lift.Id), LiftCensusSystem.Ent(lift.Top))] = runs;
                }
            }
        }

        private static bool SameElsewhere(Snapshot a, Snapshot b)
        {
            if (a.Elsewhere.Count != b.Elsewhere.Count)
                return false;
            foreach (KeyValuePair<LiftKey, ElsewhereRuns> pair in a.Elsewhere)
            {
                if (!b.Elsewhere.TryGetValue(pair.Key, out ElsewhereRuns runs) || runs != pair.Value)
                    return false;
            }
            return true;
        }

        /// <summary>The Welcome Signs <paramref name="gone"/> go: which of <paramref name="bound"/>, their runs, stay, per sign that takes them. The
        /// lifts are linked as in CollectLifts, to the nearest sign left within the tether. A run goes with the lift that serves it; one that
        /// cannot be judged yet (just drawn, or the lifts are not known after a load) goes to the nearest sign left within the tether. The runs
        /// and lifts are read now, not from the last recompute. Event time only (the bulldozer's dialog, the cascade).</summary>
        internal void RunsThatStay(HashSet<Entity> gone, List<Entity> bound, Dictionary<Entity, List<Entity>> into)
        {
            into.Clear();
            if (bound.Count == 0)
                return;
            var signs = new List<Entity>();
            var signXz = new List<float2>();
            m_Ownership.CopyGates(signs, signXz);
            for (int i = signs.Count - 1; i >= 0; i--)
            {
                if (!gone.Contains(signs[i]))
                    continue;
                signs.RemoveAt(i);
                signXz.RemoveAt(i);
            }
            if (signs.Count == 0)
                return;
            var lifts = new List<LiftServedRule.Lift>();
            var chords = new List<LiftServedRule.Chord>();
            bool liftsKnown = !m_Disabled && m_Census.IsArmed && m_Census.Builds > 0;
            if (liftsKnown)
                m_Census.CopyServeLifts(lifts, chords);
            var liftArea = new List<int>(lifts.Count);
            for (int l = 0; l < lifts.Count; l++)
            {
                Entity station = LiftCensusSystem.Ent(lifts[l].Base);
                liftArea.Add(IsLiveBuilding(station) && IsLiveBuilding(LiftCensusSystem.Ent(lifts[l].Top)) &&
                             ReadTransform(station, out Game.Objects.Transform at) ? NearestInTether(signXz, at.m_Position.xz) : -1);
            }

            var tops = new List<float3>(bound.Count);
            var outlines = new List<float2[]>(bound.Count);
            var heights = new List<float[]>(bound.Count);
            var ofSign = new List<int>(bound.Count);
            var tracks = new List<bool>(bound.Count);
            var groups = new List<int>(bound.Count);
            var signIds = new Dictionary<Entity, int>();
            var groupIds = new Dictionary<Entity, int>();
            for (int i = 0; i < bound.Count; i++)
            {
                EntityManager.TryGetComponent(bound[i], out SkiRunBinding b);
                ofSign.Add(IdOf(signIds, b.m_Gate));
                Entity network = m_Trails.NetworkOf(bound[i]);
                groups.Add(network != Entity.Null ? IdOf(groupIds, network) : -1);
                bool judged = m_Catalog.TryGetRunFacts(bound[i], out SkiRunCatalogSystem.RunFacts facts) && liftsKnown &&
                              facts.OutlineXZ != null && facts.OutlineXZ.Length > 0;
                tops.Add(judged ? facts.TopNode : new float3(float.NaN));
                outlines.Add(judged ? facts.OutlineXZ : null);
                heights.Add(judged ? facts.OutlineY : null);
                tracks.Add(judged && RunKindRules.IsCatTrackLink(facts.Features));
            }
            var links = new LiftServedRule.RunLinks { Peer = m_RunLinks };
            links.Build(outlines, heights, ofSign);
            var areas = new List<int>(bound.Count);
            LiftServedRule.AreasWithoutSign(tops, links, lifts, liftArea, chords, tracks, groups, areas);

            var groupArea = new Dictionary<int, int>();   // a converted network that is not judged stays together
            for (int i = 0; i < areas.Count; i++)
            {
                int area = areas[i];
                if (area == LiftServedRule.NotJudged && (groups[i] < 0 || !groupArea.TryGetValue(groups[i], out area)))
                {
                    area = m_Trails.TryTetherPoint(bound[i], out float2 at) ? NearestInTether(signXz, at) : -1;
                    if (groups[i] >= 0)
                        groupArea.Add(groups[i], area);
                }
                if (area < 0)
                    continue;
                if (!into.TryGetValue(signs[area], out List<Entity> runs))
                    into.Add(signs[area], runs = new List<Entity>());
                runs.Add(bound[i]);
            }
        }

        private static int NearestInTether(List<float2> signXz, float2 at)
        {
            int nearest = PerfScaleRules.NearestGate(signXz, at, out float d);
            return d <= SkiRunOwnershipSystem.TetherMeters ? nearest : -1;
        }

        private static int IdOf(Dictionary<Entity, int> ids, Entity e)
        {
            if (!ids.TryGetValue(e, out int id))
                ids.Add(e, id = ids.Count);
            return id;
        }

        /// <summary>TrailSystem.MoveToSign moved runs to this sign: RunsComing until its score holds them.</summary>
        internal void NoteRunsMoved(Entity sign) => m_RunsComing[sign] = m_Tick;

        /// <summary>After the publish: the lists describe m_Cur. A sign without a slot yet waits; one that is gone is dropped.</summary>
        private void MoveRunsToPlacedSigns()
        {
            var ofNewSign = new List<bool>(m_ServeLifts.Count);
            var follow = new List<int>();
            var runs = new List<Entity>();
            for (int p = m_PlacedSigns.Count - 1; p >= 0; p--)
            {
                Entity sign = m_PlacedSigns[p];
                if (!m_Cur.SlotOfSign.TryGetValue(sign, out int area))
                {
                    if (!m_Ownership.IsLiveGate(sign))
                        m_PlacedSigns.RemoveAt(p);
                    continue;
                }
                m_PlacedSigns.RemoveAt(p);
                ofNewSign.Clear();
                for (int l = 0; l < m_ServeLifts.Count; l++)
                    ofNewSign.Add(m_Cur.Slots[area].ServeLifts.Contains(l));
                LiftServedRule.FollowNewSign(m_RunTops, m_RunLinks, m_RunAreas, area, m_ServeLifts, ofNewSign, m_Chords, m_TrackRuns, follow);
                runs.Clear();
                for (int i = 0; i < follow.Count; i++)
                    runs.Add(m_Cur.Slots[m_RunRefs[follow[i]].Slot].RunEntities[m_RunRefs[follow[i]].Index]);
                int moved = m_Trails.MoveToSign(runs, sign);
                if (moved > 0)
                    NoteRunsMoved(sign);
                Mod.Log.Info($"Attractiveness [new sign]: {SkiLog.Ent(sign)} took {m_Cur.Slots[area].ServeLifts.Count} lift(s); " +
                             $"{moved} trail(s) moved to it with them");
            }
        }
    }
}
