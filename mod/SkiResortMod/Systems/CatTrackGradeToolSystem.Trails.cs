// The cat track tool builds a spine trail of kind TrailCatTrack instead of a Space area.
// The grade itself is unchanged: ApplyCore writes the base heightmap once, through HeightmapWriter, at build time (the released cat
// track behavior). The trail is built from the graded center line (TrailEditRules.FromLine, one width = the top width). Trail code never
// grades: a later handle edit of the trail moves the spine only, the ground stays as graded (no re-grade of existing terrain).
// The delete mode picks trail cat tracks too; a trail goes through TrailSystem (refund of its fee, undoable), an area track as before.
// The old area output stays behind the dev toggle TrailOutput (SKI_DEV tab), for comparison.

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class CatTrackGradeToolSystem
    {
        private TrailSystem m_TrailSys;
        private bool m_AlreadyFits;   // set by ApplyCore when the ground already fits (nothing written)

        /// <summary>True (default): a built cat track is a spine trail. False: the released Space area (dev comparison only).</summary>
        internal bool TrailOutput { get; set; } = true;

        private TrailSystem Trails => m_TrailSys ?? (m_TrailSys = World.GetOrCreateSystemManaged<TrailSystem>());

        /// <summary>The cat-track trail for the current plan: the graded center line, the plan's top width, two-way. Null (reason in
        /// <paramref name="why"/>) when the trail rules refuse it.</summary>
        private TrailShape TrailOfPlan(out string why)
        {
            GradeParams p = m_PlanParams ?? m_Params;
            TrailShape shape = TrailEditRules.FromLine(m_Path.Xz, p.TopWidthM);
            // The same major road rule as a trail (TrailSystem.Create would refuse it after the grade): checked before any grade
            why = shape == null ? "no center line" : TrailRules.Refusal(shape, Trails.MajorRoads(true));
            return why == null ? shape : null;
        }

        /// <summary>BuildFromTool's trail branch (all plan checks passed). Pre-checks the trail and the money, grades (ApplyCore), then
        /// queues the trail. A ground that already fits builds the trail without a write.</summary>
        private void BuildTrail()
        {
            TrailShape shape = TrailOfPlan(out string why);
            if (shape == null)
            {
                Say($"Grade [apply]: REFUSED — the trail rules refuse the track ({why})", why == "REFUSE_SHORT"
                    ? GradeMsg.Of("TRAIL_SHORT", ("SHORT", TrailRules.MinLengthM))
                    : why == "REFUSE_LONG" ? GradeMsg.Of("TRAIL_LONG") : why == "REFUSE_HIGHWAY" ? GradeMsg.Of("TRAIL_HIGHWAY") : GradeMsg.Of("TRAIL_SHAPE"));
                return;
            }
            int fee = TrailRules.Fee(TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, TrailRules.AreaM2(shape));
            if (!TrailRules.CanPay(Trails.CityMoney, fee))
            {
                Say($"Grade [apply]: REFUSED — the track costs {fee}, the city has {Trails.CityMoney}", GradeMsg.Of("TRAIL_MONEY", ("MONEY", fee)));
                return;
            }
            m_AlreadyFits = false;
            if (!ApplyCore("tool", m_Path, m_Prof, m_PlanParams ?? m_Params, Entity.Null) && !m_AlreadyFits)
            {
                Mod.Log.Info("Grade [run]: the grade was refused (see the line above) — the trail is not built");
                return;
            }
            Trails.RequestCreate(shape, TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, "cat track tool", fellTrees: false);   // ApplyCore's ClearTrees cleared the top
            int points = m_Edit.Count;
            m_Edit.Clear();
            ClearPlan(null);
            Say($"Grade [apply]: done — cat-track trail queued ({shape.Count} spine points, {shape.Width[0]:F0} m wide, fee {fee}" +
                (m_AlreadyFits ? ", the ground already fit: nothing graded" : "") + $"); {points} point(s) cleared", GradeMsg.Of("BUILT"));
        }

        /// <summary>Adds the trail cat tracks to the delete mode's pick list (after the area tracks).</summary>
        private void AddTrailCatTrackRings()
        {
            IReadOnlyList<TrailSystem.Entry> trails = Trails.Trails();
            for (int i = 0; i < trails.Count; i++)
            {
                if (trails[i].Trail.m_Kind != TrailRules.TrailCatTrack)
                    continue;
                float2[] ring = RunSourceRules.TrailRing(trails[i].Shape);
                if (ring == null || ring.Length < 3)
                    continue;
                m_DelTracks.Add(trails[i].Entity);
                m_DelRings.Add(ring);
            }
        }

        /// <summary>A live trail of kind TrailCatTrack.</summary>
        private bool IsTrailCatTrack(Entity e) =>
            e != Entity.Null && Trails.IsLiveTrail(e) && EntityManager.GetComponentData<SkiTrail>(e).m_Kind == TrailRules.TrailCatTrack;
    }
}
