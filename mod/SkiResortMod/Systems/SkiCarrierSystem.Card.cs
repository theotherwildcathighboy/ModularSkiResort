// SkiCarrierSystem, the skier card's read: the person on a ski carrier. SkiRiderSystem forgets it at the lift top (HandOff), so only m_States
// knows its trail, and a boot walker's way. Main thread, for the selected citizen's body only, a few times a second.

using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        /// <summary>The slope side of the card's facts (SkierFacts.OnSlope and below). <paramref name="run"/>: the trail it skis.
        /// <paramref name="baseStation"/>: the lift a glide or a walk goes to or comes from. <paramref name="lodge"/>: the lodge a walk goes to.
        /// False: this body is on no carrier.</summary>
        internal bool CardState(Entity body, ref SkierFacts f, out Entity run, out Entity baseStation, out Entity lodge)
        {
            run = baseStation = lodge = Entity.Null;
            if (!m_States.IsCreated)
                return false;
            m_Job.Complete();
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Body != body)
                    continue;
                f.OnSlope = true;
                f.Walks = c.Phase == PhaseWalk;
                f.WalkGoal = f.Walks ? (BootWalkGoal)c.WalkKind : default;
                f.Break = c.Rest.Stands(c.S);
                f.Fell = f.Break && c.Rest.Kind == RestFall && m_ClockS - c.Rest.Arrived < SkiStopRules.FallS(SkiPoseRules.Own(c.Body.Index, c.Body.Version));
                f.HasRun = !f.Walks && c.Phase != PhaseTransfer && c.Run != Entity.Null;
                run = f.HasRun ? c.Run : Entity.Null;
                baseStation = c.Base;
                if (f.Walks && c.WalkKind != WalkToLine)
                    lodge = c.From;
                return true;
            }
            return false;
        }

        /// <summary>A citizen's own level (0..3) by the handoff's rule, body or not, and its flags as LevelOf. -1: no citizen.</summary>
        internal int LevelOfCitizen(Entity citizen, out int flags)
        {
            flags = 0;
            if (citizen == Entity.Null || !EntityManager.Exists(citizen) || !EntityManager.HasComponent<Game.Citizens.Citizen>(citizen))
                return -1;
            int skill = ReadCitizenSkill(citizen, out uint hash, out _, out bool tourist, out bool local);
            if (SkiAbilityRules.LineOf(skill, hash).Board != SkiCarrierRules.BoardNone)
                flags |= 1;
            if (local && !tourist)
                flags |= 2;
            return SkiAbilityRules.TierOf(skill);
        }
    }
}
