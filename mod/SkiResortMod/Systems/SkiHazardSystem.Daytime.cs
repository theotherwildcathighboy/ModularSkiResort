// Mountain hazards, the daytime slides: rare, on uncovered open trails in lift hours; they hurt skiers (vanilla injury + ambulance). An option,
// default on. The pure
// rules are HazardWorldRules.cs; this partial applies them in the hourly pass (Pass -> DaySlideStep, after the morning SlideStep), main
// thread, no per-frame work.
//   Trigger    the chance is weighted by the skiers on or above the start zone (SkiCarrierSystem.SkiersAbove: their carriers stand
//              no lower than the zone's lower end less 2 m): x (1 + 0.5 n), n at most 4 (HazardWorldRules.SkierWeight).
//   The roll   per trail at each hourly pass in lift hours (09:00..16:00): HazardWorldRules.DayGate (switches, "Avalanches can injure
//              people", the city's Natural disasters, not covered, open, no debris, H >= 0.40), then the hour's dice (saved facts: the
//              trail's top, the day key, the hour; a reload rolls the same answer) against DayChance. Nothing is saved for it.
//   Custody    the day occupancy without the skiers on the trail (m_DayOccupancy): a rider of ours at a building in the path or on the
//              carriers of a lift it would close holds the slide back this hour. The slide itself is the morning slide (Slide: debris and
//              the trail closed, the lifts' debris close, the buildings, the roads), then the catch request goes to SkiCarrierSystem
//              (QueueSlideCatch: a list, never a custody call here, gate HAZARDCUSTODY). The custody core releases and SkiHurtSystem injures.
//   Patrol     an active patrol building in the trail's ski area: at most 1 hurt (else 2) and the hurt are brought to it (the nearest to
//              the runout's end), else to the bottom lift's base station.
// Logs: "Hazard [event] Daytime avalanche on ..." (with the ledger's kind 13 from Slide, Count = the skiers caught at most), "Hazard [slide]
// daytime slide on ... held back this hour" (custody first).

using System.Collections.Generic;
using Colossal.Entities;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private bool m_DayOccupancy;   // Occupancy: the skiers on the trail do not hold a daytime slide back (they are the ones it catches)
        private int m_PendingHurt;     // the ledger count of the slide in progress (Slide's kind 13 event): 0 for a morning slide
        private int m_DayRolls, m_DaySlides, m_DayHeldBack, m_DayHurtAsked, m_DayTriggered;

        private void ResetDay()
        {
            m_DayOccupancy = false;
            m_PendingHurt = 0;
            m_DayRolls = m_DaySlides = m_DayHeldBack = m_DayHurtAsked = m_DayTriggered = 0;
            ResetForest();   // the forest anchor (SkiHazardSystem.Forest.cs)
        }

        /// <summary>The daytime slide decision of one trail at this pass (after SlideStep). True when its reason changed (debris).</summary>
        private bool DaySlideStep(Entity trail, in TrailMemo m, uint now, double hourOfDay, int dayKey)
        {
            if (!EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
                return false;
            bool debrisNow = (hz.m_Flags & AvalancheRules.FlagDebris) != 0 && AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, now);
            HazardReason reason = m_Reason.TryGetValue(trail, out HazardReason r) ? r : HazardReason.None;
            int trailFlags = EntityManager.TryGetComponent(trail, out SkiTrail st) ? st.m_Flags : 0;
            DaySlideGate g = HazardWorldRules.DayGate(true, SkiResortSettings.AvalanchesOn, SkiResortSettings.AvalancheInjuriesOn, NaturalDisastersOn,
                CannonDayRules.SafeToday(m.Covered && !m.CannonOnly, m.CannonOnly, hz.State, dayKey), hourOfDay, HazardRules.TakesSkiers(trailFlags, true, reason), debrisNow, m.H);
            if (g != DaySlideGate.Roll || !m.HasRelease)
                return false;
            m_DayRolls++;
            int hour = (int)math.floor(hourOfDay);
            int above = m_Carriers.SkiersAbove(trail, m.ZoneBottomY);
            if (above > 0)
                m_DayTriggered++;
            double share = Uncontrolled(trail, m) ? SlopeLoadRules.ChanceFactor(m.LoadM) : 1.0;
            double chance = math.min(1.0, HazardWorldRules.DayChance(m.H, above) * share), dice = HazardWorldRules.DayDice(m.TopXCm, m.TopZCm, dayKey, hour);
            if (!(dice < chance))
                return false;   // the normal case: no line (one dice an hour per open trail)
            byte size = RolledSize(trail, m, dayKey, hour);
            TrailMemo aimed = size > 0 ? Aimed(trail, m, size) : m;
            return aimed.Runout != null && DaySlide(trail, aimed, hz, now, chance, dice, false, above);
        }

        /// <summary>The daytime slide on <paramref name="trail"/> (DaySlideStep, or the bridge's forced daytime slide with
        /// <paramref name="forced"/>): custody first (buildings and lift carriers), then Slide, then the catch request. True when the
        /// trail's reason changed.</summary>
        private bool DaySlide(Entity trail, in TrailMemo m, SkiTrailHazard hz, uint now, double chance, double dice, bool forced, int above)
        {
            var hits = new List<PathBuilding>();
            var lifts = new List<Entity>();
            bool occupied;
            string why;
            int capped;
            m_DayOccupancy = true;
            try
            {
                occupied = Occupancy(trail, m, hits, lifts, out why, out capped);
            }
            finally
            {
                m_DayOccupancy = false;
            }
            if (occupied)
            {
                m_DayHeldBack++;
                Mod.Log.Info($"Hazard [slide] daytime slide on \"{NameOf(trail)}\" held back this hour (custody first): {why}");
                return false;
            }
            Entity patrol = NearestPatrol(m.Gate, m.Runout[m.Runout.Length - 1], out int patrols);
            int cap = AvalancheSizeRules.Harms(m.Slide.m_Size) ? HazardWorldRules.CatchCap(patrols > 0) : 0;   // a sluff hurts nobody
            int onRunout = m_Carriers.SkiersInSnow(trail, m.Snow);
            Entity[] crossed = null;
            if (m.Crossed != null)
            {
                crossed = m.Crossed.ConvertAll(c => c.Trail).ToArray();
                foreach (Entity t in crossed)
                    onRunout += m_Carriers.SkiersInSnow(t, m.Snow);
            }
            int hurt = math.min(cap, onRunout);
            bool changed;
            m_PendingHurt = hurt;
            try
            {
                changed = Slide(trail, m, hz, now, hits, lifts, chance, dice, capped);
            }
            finally
            {
                m_PendingHurt = 0;
            }
            m_DaySlides++;
            m_DayHurtAsked += hurt;
            if (hurt > 0)
                m_Carriers.QueueSlideCatch(new SkiCarrierSystem.SlideCatch
                {
                    Trail = trail, Crossed = crossed, Patrol = patrol, Snow = m.Snow, Runout = m.Runout, HalfWidthM = m.HalfWidthM, Cap = cap, TrailName = NameOf(trail),
                });
            Mod.Log.Info($"Hazard [event] Daytime avalanche on \"{NameOf(trail)}\"{(forced ? " (forced)" : "")}: size {m.Slide.m_Size}, {onRunout} skier(s) in its snow, " +
                         $"up to {hurt} hurt (cap {cap}: {(patrols > 0 ? $"{patrols} patrol building(s) in the area, the hurt go to the nearest" : "no patrol building in the area, the hurt go to the base station")}); " +
                         $"danger {m.H:F2} (forest x {m.Anchor:F2}), {above} skier(s) on or above the start zone (chance x " +
                         $"{HazardWorldRules.SkierWeight(above):F1}), dice {dice:F4} < chance {chance:F4} (an hourly pass in lift hours)");
            return changed;
        }

        /// <summary>The active patrol building of the ski area nearest <paramref name="to"/> (the runout's end), Null without one.</summary>
        private Entity NearestPatrol(Entity gate, float2 to, out int count)
        {
            count = 0;
            if (gate == Entity.Null)
                return Entity.Null;
            m_Attraction.CopyActivePatrols(gate, m_PatrolScratch, m_PatrolXzScratch);
            count = m_PatrolScratch.Count;
            Entity best = Entity.Null;
            float bestD = float.PositiveInfinity;
            for (int i = 0; i < m_PatrolScratch.Count; i++)
            {
                float d = math.distancesq(m_PatrolXzScratch[i], to);
                if (d < bestD)
                {
                    bestD = d;
                    best = m_PatrolScratch[i];
                }
            }
            return best;
        }

        /// <summary>The daytime counters for the "Hazard [cost]" line.</summary>
        private string DayCounters() =>
            $"daytime: rolls {m_DayRolls} ({m_DayTriggered} with skiers on the start zone), slides {m_DaySlides}, held back {m_DayHeldBack}, " +
            $"hurt asked {m_DayHurtAsked}; {RoadCounters()}; {TrackCounters()}; {ForestCounters()}";
    }
}
