// What two ski areas in one city share, on the lists of a recompute (LiftServedRule holds the rules):
//   * a lift that serves an open run of another area is not held with its own (SkiLiftChargeSystem reads ServesOpenRunElsewhere)
//   * the runs that hang on the lifts a new Welcome Sign took move to it, once, at the first recompute that knows the sign
// The placed signs are memory only: a load moves nothing.

using System.Collections.Generic;
using Unity.Entities;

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

        /// <summary>The lift (census Row.Id and Row.Top) serves a run that counts in another ski area, open for skiing. Always false in a city
        /// with one area.</summary>
        internal bool ServesOpenRunElsewhere(Entity id, Entity top) => m_Cur.OpenElsewhere.Contains(new LiftKey(id, top));

        private void FindOpenElsewhere(Snapshot next, bool censusArmed)
        {
            if (!censusArmed || next.SlotCount < 2)
                return;
            m_RunOpen.Clear();
            bool any = false;
            for (int i = 0; i < m_RunRefs.Count; i++)
            {
                AreaSlot slot = next.Slots[m_RunRefs[i].Slot];
                bool open = !slot.Held && slot.Result.SeasonRuns > 0 && slot.Parts[m_RunRefs[i].Index].Counted;
                m_RunOpen.Add(open);
                any |= open;
            }
            if (!any)
                return;
            for (int s = 0; s < next.SlotCount; s++)
            {
                List<int> own = next.Slots[s].ServeLifts;
                for (int i = 0; i < own.Count; i++)
                {
                    LiftServedRule.Lift lift = m_ServeLifts[own[i]];
                    if (LiftServedRule.ServesOpenElsewhere(in lift, s, m_Chords, m_RunTops, m_RunAreas, m_RunOpen, m_ServedRoot))
                        next.OpenElsewhere.Add(new LiftKey(LiftCensusSystem.Ent(lift.Id), LiftCensusSystem.Ent(lift.Top)));
                }
            }
        }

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
                    m_RunsComing[sign] = m_Tick;
                Mod.Log.Info($"Attractiveness [new sign]: {SkiLog.Ent(sign)} took {m_Cur.Slots[area].ServeLifts.Count} lift(s); " +
                             $"{moved} trail(s) moved to it with them");
            }
        }
    }
}
