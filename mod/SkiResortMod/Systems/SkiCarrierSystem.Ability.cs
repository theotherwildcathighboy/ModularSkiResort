// SkiCarrierSystem, the ability side (1.1 S2, PLAN-1.1 "S2 Ability, lines, snowboarders, Ski School"). The pure rules are SkiAbilityRules.cs
// (tests/LiftBatch SA-1..SA-12).
//   Skill     SkillOf: the citizen hash (SkiCarrierRules.SkierHash, as S1a) -> SkiAbilityRules.StartSkill with the age group
//             (Citizen.GetAge(), saved by vanilla) and the origin (T331: CitizenFlags.Tourist, or SkiAbility.FlagLocal for a resident who
//             grew up here), plus the lesson progress SkiAbility.m_Skill when the resident has one (row 22, written by SkiLiftTicketSystem).
//             A creature without a citizen reads as an adult who moved here, with its entity hash (S1a's fallback).
//   Frozen    the skill is read once per carrier, at the top handoff, and kept in CarrierState.Skill and in the carrier's
//             SkiCustodyVehicle.m_Aux (skill + 1, P3 spare use). Junction picks, a replan and a recreated carrier use it, and a load
//             adopts the skier with it (FrozenSkill), so a lesson or a birthday between the handoff and a save never changes a line mid-run.
//             The next top handoff reads the skill again.
//   Picks     RouteWeights: SkiAbilityRules.RouteWeight per candidate = ceiling (the band against the skill) x crowd (LoadOf: skiers on the
//             spine now / its comfortable capacity) x novelty (the run this skier skied last, memory only). PickTop / PickRoute keep their
//             classes, so a weight never refuses a route. The seed is SkiAbilityRules.PickSeed (skier hash, frame window, site): no RNG is
//             saved, and each lap draws again.
//   Counters  picks by band, the tiers and boarders on the hill, skiers with lessons: DevRead "ability" (bridge `skier read`) and the
//             "Skiers [ability]" line with the summary.
// Main thread only (the callers completed m_Job).

using System.Collections.Generic;
using System.Text;
using Game.Citizens;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private const uint SaltTop = 1u, SaltReplan = 2u, SaltExit = 16u;
        /// <summary>The novelty memory is dropped whole past this many skiers (memory only; a skier then may repeat one run).</summary>
        private const int LastRunCap = 50000;

        private readonly List<float> m_RouteWeights = new List<float>();
        private readonly List<float> m_XferWeights = new List<float>();
        private readonly Dictionary<Entity, Entity> m_LastRun = new Dictionary<Entity, Entity>();   // creature -> the run it skied last
        private readonly Dictionary<int, int> m_OnSpine = new Dictionary<int, int>();             // SpineId -> skiers on it now
        private int m_OnSpineFrame = -1;
        // counters (since the load)
        private readonly long[] m_PicksByBand = new long[5];   // SlopeBand 0 flat .. 4 double black
        private long m_PicksUnrated, m_PicksTransfer, m_LessonHandoffs, m_LocalHandoffs, m_FrozenAdopt, m_FrozenSet;

        /// <summary>The skier's hash and its skill now: the start from the hash and the age group, plus a resident's lesson progress.</summary>
        private int SkillOf(Entity creature, out uint hash)
        {
            EntityManager em = EntityManager;
            hash = HashOf(creature);
            byte age = SkiAbilityRules.AgeAdult;
            int progress = 0;
            bool tourist = false, local = false;
            Entity citizen = em.HasComponent<Game.Creatures.Resident>(creature) ? em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen : Entity.Null;
            if (citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<Citizen>(citizen))
            {
                Citizen c = em.GetComponentData<Citizen>(citizen);
                age = (byte)c.GetAge();
                tourist = (c.m_State & CitizenFlags.Tourist) != 0;
                if (em.HasComponent<SkiAbility>(citizen))
                {
                    SkiAbility ability = em.GetComponentData<SkiAbility>(citizen);
                    progress = ability.m_Skill;
                    local = ability.Local;
                    if (progress > 0)
                        m_LessonHandoffs++;
                }
            }
            if (local && !tourist)
                m_LocalHandoffs++;
            return SkiAbilityRules.SkillOf(hash, age, SkiAbilityRules.OriginOf(tourist, local), progress);
        }

        /// <summary>The skill frozen on a carrier (m_Aux - 1), or -1 when the carrier carries none (a carrier from an older 1.1 build).</summary>
        private static int FrozenSkill(SkiCustodyVehicle mark) => mark.m_Aux > 0 ? math.min(mark.m_Aux - 1, SkiAbilityRules.SkillMax) : -1;

        /// <summary>Writes the frozen skill on a carrier that has none (an adoption of an older carrier), keeping every other field.</summary>
        private void FreezeSkill(Entity carrier, int skill)
        {
            EntityManager em = EntityManager;
            if (!Live(carrier) || !em.HasComponent<SkiCustodyVehicle>(carrier))
                return;
            SkiCustodyVehicle mark = em.GetComponentData<SkiCustodyVehicle>(carrier);
            if (mark.m_Aux == skill + 1)
                return;
            em.SetComponentData(carrier, mark.WithAux(skill + 1));
            m_FrozenSet++;
        }

        /// <summary>The skill of a skier adopted at load: the one frozen on its carrier (FrozenSkill), else read now and frozen on it.</summary>
        private int AdoptSkill(Entity carrier, SkiCustodyVehicle mark, Entity body, out uint hash)
        {
            int frozen = FrozenSkill(mark);
            if (frozen >= 0)
            {
                hash = HashOf(body);
                m_FrozenAdopt++;
                return frozen;
            }
            int skill = SkillOf(body, out hash);
            FreezeSkill(carrier, skill);
            return skill;
        }

        /// <summary>The run's load now: skiers on this spine / its comfortable capacity (the trail's segment capacities, else the plan area
        /// by band and kind). 0 when the capacity is unknown.</summary>
        private float LoadOf(Spine sp)
        {
            if (m_OnSpineFrame != m_Frame)
            {
                m_OnSpineFrame = m_Frame;
                m_OnSpine.Clear();
                for (int i = 0; i < m_States.Length; i++)
                {
                    CarrierState c = m_States[i];
                    if (c.Slice < 0 || c.SpineId == 0)
                        continue;
                    m_OnSpine.TryGetValue(c.SpineId, out int n);
                    m_OnSpine[c.SpineId] = n + 1;
                }
            }
            m_OnSpine.TryGetValue(sp.Id, out int on);
            if (on == 0)
                return 0f;
            float cap = 0f;
            if (sp.SegCapacity != null)
                foreach (float f in sp.SegCapacity)
                    cap += f;
            if (!(cap > 0f))
                cap = SkiRunGraphRules.SegmentCapacity(sp.Band, sp.Owner.Features,
                                                       sp.Length * 2f * (sp.UsableRef + SkiCarrierRules.EdgeMarginM));
            return cap > 0f ? on / cap : 0f;
        }

        /// <summary>m_RouteWeights for these spines (a top's candidates or a junction's exits), parallel to the list.</summary>
        private void RouteWeights(IReadOnlyList<Spine> spines, int skill, Entity body)
        {
            m_RouteWeights.Clear();
            m_LastRun.TryGetValue(body, out Entity last);
            foreach (Spine sp in spines)
                m_RouteWeights.Add(SkiAbilityRules.RouteWeight(skill, sp.Band, LoadOf(sp), last != Entity.Null && sp.Run == last));
        }

        private readonly List<Spine> m_WeightSpines = new List<Spine>();

        private void RouteWeights(List<Candidate> list, int skill, Entity body)
        {
            m_WeightSpines.Clear();
            foreach (Candidate k in list)
                m_WeightSpines.Add(k.Spine);
            RouteWeights(m_WeightSpines, skill, body);
        }

        /// <summary>m_XferWeights for the top transfers GatherTransfers found (m_XferBand: the home band from the target's top).</summary>
        private void TransferWeights(int skill)
        {
            m_XferWeights.Clear();
            foreach (sbyte band in m_XferBand)
                m_XferWeights.Add(SkiAbilityRules.TransferWeight(skill, band));
        }

        /// <summary>The skier starts a run: counted by band; a top pick (<paramref name="remember"/>) is remembered for novelty, so the
        /// next lap from that top prefers another run (a chain's lower run would never be a candidate there).</summary>
        private void NoteRun(Entity body, Spine sp, bool remember = true)
        {
            sbyte band = sp.Band;
            if (band < 0)
                m_PicksUnrated++;
            else
                m_PicksByBand[math.min((int)band, m_PicksByBand.Length - 1)]++;
            if (!remember)
                return;
            if (m_LastRun.Count >= LastRunCap)
                m_LastRun.Clear();
            m_LastRun[body] = sp.Run;
        }

        private void ForgetAbility()
        {
            m_LastRun.Clear();
            m_OnSpine.Clear();
            m_OnSpineFrame = -1;
            System.Array.Clear(m_PicksByBand, 0, m_PicksByBand.Length);
            m_PicksUnrated = m_PicksTransfer = m_LessonHandoffs = m_LocalHandoffs = m_FrozenAdopt = m_FrozenSet = 0;
        }

        /// <summary>DevRead's "ability" object: tiers and boarders on the hill now, picks by band since the load (the merge pass compares
        /// their shares with the mix), handoffs of skiers with lesson progress, frozen-skill adoptions.</summary>
        private string AbilityJson()
        {
            int[] tiers = new int[SkiCarrierRules.TierCount];
            int boarders = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                tiers[math.min((int)c.Line.Tier, tiers.Length - 1)]++;
                if (c.Line.Board != SkiCarrierRules.BoardNone)
                    boarders++;
            }
            var sb = new StringBuilder();
            sb.Append(",\"ability\":{\"tiers\":[").Append(tiers[0]).Append(',').Append(tiers[1]).Append(',').Append(tiers[2]).Append(',').Append(tiers[3])
              .Append("],\"boarders\":").Append(boarders).Append(",\"picks\":[");
            for (int b = 0; b < m_PicksByBand.Length; b++)
                sb.Append(b == 0 ? "" : ",").Append(m_PicksByBand[b]);
            sb.Append("],\"picksUnrated\":").Append(m_PicksUnrated).Append(",\"picksTransfer\":").Append(m_PicksTransfer)
              .Append(",\"lessonHandoffs\":").Append(m_LessonHandoffs).Append(",\"localHandoffs\":").Append(m_LocalHandoffs)
              .Append(",\"frozenAdopt\":").Append(m_FrozenAdopt)
              .Append(",\"frozenSet\":").Append(m_FrozenSet).Append('}');
            return sb.ToString();
        }

        /// <summary>The "Skiers [ability]" tail of the summary line: picks by band (green / blue / black / double black, flat and unrated
        /// apart), as shares.</summary>
        private string AbilitySummary()
        {
            long g = m_PicksByBand[1], b = m_PicksByBand[2], k = m_PicksByBand[3], d = m_PicksByBand[4];
            long all = g + b + k + d;
            if (all == 0)
                return "picks by band: none yet";
            return System.FormattableString.Invariant(
                $"picks by band {100.0 * g / all:0}/{100.0 * b / all:0}/{100.0 * k / all:0}/{100.0 * d / all:0} % (mix 20/60/15/5) of {all}, flat {m_PicksByBand[0]}, unrated {m_PicksUnrated}, transfers {m_PicksTransfer}, handoffs with lessons {m_LessonHandoffs}, grew up here {m_LocalHandoffs}");
        }
    }
}
