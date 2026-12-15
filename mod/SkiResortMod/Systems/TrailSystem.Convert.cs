// TrailSystem, the old-run conversion's entity side. TrailConvertSystem plans and decides; this file makes and
// removes the trails, because the trail life cycle (entity layout, names, sign link, Version, rider seam) lives here.
//   * CreateConverted: one trail of a plan, WITHOUT a charge and WITHOUT an undo step (the conversion has its own undo: "Undo
//     conversion"). m_Paid and SkiRunBinding.m_PaidAmount both hold the old run's paid share; the binding flags (paid steps, restored)
//     are the old run's; the first trail of a run takes the old name (index, form and the player's custom name), the others pick a free
//     name of the pool; m_Source = the old area; the band pin; the seeded snow. A bowl goes through the bowl rules
//     (JudgeBowl: other bowls clipped, the fall lines); a refusal there is returned and the run becomes lost.
//   * DeleteConverted: Undo conversion's delete. Riders first (the rider seam), then the Deleted tag only (preflight TRAILDEL). No
//     refund here: the caller books the money once for the whole run.
//   * The freeze: old runs that wait for the player's choice score and bill nothing (IsOutOfService) but keep their snow look
//     (TrailConvertRules.LookOnly), and stay in the catalog (their rating is the band the conversion pins).
// No terrain write anywhere (check-trail-terrain scans this file): a converted cat track keeps the ground its area graded.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The geometry edits' pin clear on a whole SkiTrail value (TrailEditRules.ClearPin: the bit, and m_Rating with it when the bit
    /// was set).</summary>
    internal static class TrailPin
    {
        internal static SkiTrail Unpinned(this SkiTrail t)
        {
            int flags = t.m_Flags;
            byte rating = t.m_Rating;
            TrailEditRules.ClearPin(ref flags, ref rating);
            SkiTrail v = t.WithFlags(~0, flags);
            v.m_Rating = rating;
            return v;
        }
    }

    public sealed partial class TrailSystem
    {
        private readonly HashSet<Entity> m_Frozen = new HashSet<Entity>();

        /// <summary>An old run that waits for the conversion choice: no score, no upkeep, its snow look only (TrailConvertSystem keeps the set).</summary>
        internal bool IsFrozenArea(Entity area) => area != Entity.Null && m_Frozen.Contains(area);

        /// <summary>Shadowed (converted) or frozen (waiting): the run consumers that earn or make snow skip it.</summary>
        internal bool IsOutOfService(Entity area) => IsShadowedArea(area) || IsFrozenArea(area);

        internal void SetFrozen(IEnumerable<Entity> areas)
        {
            var next = new HashSet<Entity>();
            if (areas != null)
                foreach (Entity a in areas)
                    next.Add(a);
            if (next.SetEquals(m_Frozen))
                return;
            m_Frozen.Clear();
            m_Frozen.UnionWith(next);
            FrozenVersion++;
        }

        /// <summary>Bumped when the frozen set changes: the skier graph re-reads its old-run rows (SkiCarrierSystem.SyncSpines,
        /// HazardRules.LegacyRoutesSkiers) without waiting for a catalog rebuild.</summary>
        internal int FrozenVersion { get; private set; }

        internal int FrozenCount => m_Frozen.Count;

        /// <summary>One planned trail as an entity (main thread). Null with <paramref name="refusal"/> when the trail or bowl rules refuse it.
        /// <paramref name="ringBand"/> is the band its own outline rates now ("the new shape reads X"), Flat when unknown.</summary>
        internal Entity CreateConverted(ConvertTrail t, Entity source, bool first, in SkiRunBinding oldBinding, bool hasBinding, int day,
            System.Func<float2, int> depthMmAt, bool open, out string refusal, out SlopeBand ringBand)
        {
            refusal = null;
            ringBand = SlopeBand.Flat;
            TrailShape spine = t.Shape;
            int stepCm = TrailRules.DefaultStepCm;
            MaskRow[] rows = null;
            if (t.Kind == TrailRules.TrailBowl)
            {
                CoverageMask mask = t.Mask;
                refusal = JudgeBowl(mask, Entity.Null, out MaskFacts _, out BowlLines lines, out int _);
                if (refusal != null)
                    return Entity.Null;
                spine = lines.Main;
                stepCm = mask.StepCm;
                rows = CoverageRules.ToRows(mask);
                float2[] outer = OuterOf(mask);
                if (outer != null && RateRing(outer, out SlopeBand rb, out float _))
                    ringBand = rb;
            }
            else
            {
                refusal = TrailRules.Refusal(spine);
                if (refusal != null)
                    return Entity.Null;
                if (RateRing(spine, out SlopeBand rb, out float _))
                    ringBand = rb;
            }

            Entity e = EntityManager.CreateEntity();
            SkiTrail trail = SkiTrail.New(t.Kind, t.Flags | (open ? TrailRules.FlagOpen : 0), stepCm, t.Paid, day).WithSource(source) // SPARE-OK: a new trail entity
                .WithPropSpacing(t.GunSpacingM, t.LightSpacingM);   // the old run's spacing (0 = the trail's default)
            trail.m_Rating = t.Rating;   // the old run's band (FlagBandPinned is in t.Flags when it had one)
            EntityManager.AddComponentData(e, trail);
            DynamicBuffer<SkiTrailPoint> buf = EntityManager.AddBuffer<SkiTrailPoint>(e);
            buf.ResizeUninitialized(spine.Count);
            for (int i = 0; i < spine.Count; i++)
                buf[i] = SkiTrailPoint.New(TrailRules.ToCm(spine.Pos[i].x), TrailRules.ToCm(spine.Pos[i].y), TrailRules.ToCm(spine.Width[i]), spine.Flags[i]); // SPARE-OK: points of a new trail entity
            if (rows != null)
                PutCoverage(e, rows);

            // The old binding: its sign while that is live (else the nearest in the tether, the sweep's rule), its flags, the paid share
            Entity gate = hasBinding && m_Ownership.IsLiveGate(oldBinding.m_Gate) ? oldBinding.m_Gate : NearestGate(spine);
            byte bindFlags = hasBinding
                ? oldBinding.m_Flags
                : (byte)(SkiRunBinding.FlagStepsKnown | TrailRules.PaidStepsOf(t.Kind, t.Flags));
            EntityManager.AddComponentData(e, new SkiRunBinding(gate, bindFlags, t.Paid));
            SkiRulesStamp stamp = EntityManager.TryGetComponent(source, out SkiRulesStamp oldStamp) ? oldStamp : new SkiRulesStamp(SkiRulesLevel.Current);
            EntityManager.AddComponentData(e, stamp);

            // The name: the first trail is the old run (pool index, form, the player's custom name); a branch picks a free pool name
            if (first && EntityManager.TryGetComponent(source, out SkiRunName oldName))
            {
                EntityManager.AddComponentData(e, oldName);
                if (m_Names.TryGetCustomName(source, out string custom) && !string.IsNullOrEmpty(custom))
                    QueueName(e, custom, "convert");   // written at UIUpdate (TrailNameSystem): SetCustomName throws at PostTool
            }
            else
            {
                int nameIndex = PickName(spine, ringBand, t.Kind, out byte form);
                EntityManager.AddComponentData(e, new SkiRunName(nameIndex, form));
            }

            // The seeded made pack, one element per 10 m segment (the trail snow model reads it as its saved state)
            SkiTrailSnow[] seed = TrailConvertRules.SnowSeed(spine, stepCm, depthMmAt);
            DynamicBuffer<SkiTrailSnow> snow = EntityManager.AddBuffer<SkiTrailSnow>(e);
            snow.ResizeUninitialized(seed.Length);
            for (int i = 0; i < seed.Length; i++)
                snow[i] = seed[i];

            LastCreated = e;
            Created++;
            Version++;
            return e;
        }

        /// <summary>Undo conversion's delete: riders first, then the Deleted tag. No refund (the caller books the run's money once).</summary>
        internal void DeleteConverted(NativeArray<Entity> trails, string source)
        {
            if (trails.Length == 0)
                return;
            ReleaseRidersOn(trails, source);
            EntityManager.AddComponent<Deleted>(trails);
            DeletedCount += trails.Length;
            Version++;
        }

        /// <summary>Keep trails: the trails are the player's now. m_Source is cleared (a hand-drawn trail), and the network group
        /// moves to m_Link (the reserved "trail group" link), so the score keeps counting the network as one run until a geometry edit.</summary>
        internal void ReleaseSource(Entity trail, Entity group)
        {
            if (!IsLiveTrail(trail))
                return;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(trail);
            EntityManager.SetComponentData(trail, t.WithSource(Entity.Null).WithLink(group));
            Version++;
        }

        /// <summary>A trail whose m_Source entity is gone: the link is cleared, the trail stays.</summary>
        internal void ClearSource(Entity trail)
        {
            if (!IsLiveTrail(trail))
                return;
            EntityManager.SetComponentData(trail, EntityManager.GetComponentData<SkiTrail>(trail).WithSource(Entity.Null));
            Version++;
        }

        /// <summary>Money for the conversion (the lost runs' refund at Keep trails, Undo's edit money). Positive = to the city.</summary>
        internal void BookConversion(int amount) => AddMoney(amount);

        /// <summary>The conversion changed trails outside the undo stack: an undo must not reach across it.</summary>
        internal void ClearUndoForConversion(string source) => ClearUndo(source);
    }
}
