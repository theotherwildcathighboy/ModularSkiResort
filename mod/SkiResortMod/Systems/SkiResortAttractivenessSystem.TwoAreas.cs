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

        /// <summary>The Welcome Signs <paramref name="gone"/> go: their runs that move with their lifts, per sign that takes them. The lifts are
        /// linked as in CollectLifts, to the nearest sign left within the tether. Nothing without another sign, or before the lifts are known.
        /// The runs stand as of the last recompute, their signs as saved now. Event time only (the bulldozer's dialog, the cascade).</summary>
        internal void RunsThatStay(HashSet<Entity> gone, Dictionary<Entity, List<Entity>> into)
        {
            into.Clear();
            if (m_Disabled || !m_WhatIfReady || !m_WhatIfCensusArmed)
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
            var liftArea = new List<int>(m_ServeLifts.Count);
            for (int l = 0; l < m_ServeLifts.Count; l++)
            {
                Entity station = LiftCensusSystem.Ent(m_ServeLifts[l].Base);
                int area = -1;
                if (IsLiveBuilding(station) && IsLiveBuilding(LiftCensusSystem.Ent(m_ServeLifts[l].Top)) && m_BaseXz.TryGetValue(station, out float2 xz))
                {
                    area = PerfScaleRules.NearestGate(signXz, xz, out float d);
                    if (d > SkiRunOwnershipSystem.TetherMeters)
                        area = -1;
                }
                liftArea.Add(area);
            }
            var areas = new List<int>(m_RunRefs.Count);
            LiftServedRule.AreasWithoutSign(m_RunTops, m_RunLinks, m_ServeLifts, liftArea, m_Chords, m_TrackRuns, areas);
            for (int i = 0; i < areas.Count; i++)
            {
                Entity run = m_Cur.Slots[m_RunRefs[i].Slot].RunEntities[m_RunRefs[i].Index];
                if (areas[i] < 0 || !EntityManager.Exists(run) || EntityManager.HasComponent<Deleted>(run) ||
                    !EntityManager.TryGetComponent(run, out SkiRunBinding b) || !gone.Contains(b.m_Gate))
                    continue;
                Entity sign = signs[areas[i]];
                if (!into.TryGetValue(sign, out List<Entity> runs))
                    into.Add(sign, runs = new List<Entity>());
                runs.Add(run);
            }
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
