// Which trees a trail fells. ONE rule for every tool path that makes or moves a
// trail: the Resort Planner's build, the trail tool's stroke and handle edits, and the dev command
// skiResortDev.trail. The ECS side is TrailSystem.Trees.cs (the search, the filter, the bulldozer's end state).
//   * Footprint: the trunk stands inside the trail's ring (RunSourceRules.TrailRing: the left wall forward, the right wall back, no
//     margin), even-odd point in polygon (the planner's GradeRaster.Inside, same formula).
//   * Crowns (r121): a tree outside the ring falls too when its grown crown (LiftTreeCorridor.CrownFromSizes, the lift corridor's
//     GrowthScaleData radius, capped at MaxCrownM) reaches more than CrownOverhangM over the skied width: its trunk
//     stands closer to the ring's edge than crown - CrownOverhangM. Branch tips over the edge stay (a cut trail's natural edge); a crown
//     over the skiers falls. The tags, the glade and the new-ground rules below apply to crowns as to trunks (a crown that already hung
//     over the ring before an edit stays). New trails and edits only: a trail already built fells nothing more.
//   * Tags (SkiRunTreeMember): a glade or tree-line member of any run stays (it belongs to that glade); a Quick runs filler tree with no
//     run falls like a wild tree (the planner's rule). Owned trees (sub-objects) never reach the rule (the ECS filter drops them).
//   * Glades keep their trees: a trail with glade members of its own is a glade trail. The glade tool counts the wild trees inside a
//     glade trail toward its density (SkiGladeCompose: "now N (wild W, ...)") and keeps them untagged, so its wild trees are part of the
//     glade. Inside the ring of ANOTHER live glade trail nothing falls (a trail drawn across a glade); an edit of a glade trail fells
//     nothing at all (the glade tool sets that trail's density: re-apply it after a widen).
//   * An edit fells only on new ground: a trunk inside the ring the trail had before the edit stays (a tree the player planted there,
//     a glade's wild tree, an older trail's stand). A widen or a moved node fells in the swath the trail gained.
//   * No fee: felling is never billed (the planner's fee is TrailRules.Fee by plan area; the bulldozer bills nothing for a tree).
//   * Felled trees stay felled on Undo and on a delete (the bulldozer's rule).
// Pure on purpose: System, System.Collections.Generic and Unity.Mathematics only. tests/TrailBatch (TB-TF*) and tests/GladeBatch link it.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class TrailTreeRules
    {
        /// <summary>A tree's SkiRunTreeMember tag as the rule reads it.</summary>
        public enum Tag : byte
        {
            /// <summary>No tag: a wild tree (the map's or the player's).</summary>
            None = 0,
            /// <summary>A Quick runs filler tree with no run (LayerFiller, m_Run Null): falls like a wild tree.</summary>
            Filler = 1,
            /// <summary>A glade or tree-line member of a run (or a filler bound to a run): stays.</summary>
            Member = 2,
        }

        /// <summary>The tag class of a tree: <paramref name="tagged"/> = it carries SkiRunTreeMember, <paramref name="filler"/> = its
        /// m_Layer is LayerFiller, <paramref name="runNull"/> = its m_Run is Entity.Null.</summary>
        public static Tag TagOf(bool tagged, bool filler, bool runNull) =>
            !tagged ? Tag.None : filler && runNull ? Tag.Filler : Tag.Member;

        /// <summary>A glade member of a run: the layers the glade tool plants (interior and tree line), not the filler.</summary>
        public static bool IsGladeLayer(bool filler) => !filler;

        /// <summary>True when the tree at <paramref name="trunk"/> falls for a trail whose ring is <paramref name="ring"/>.
        /// <paramref name="before"/> = the trail's ring before an edit (null on a create); <paramref name="glades"/> = the rings of the
        /// OTHER live glade trails (null or empty: none).</summary>
        public static bool Fells(float2 trunk, Tag tag, float2[] ring, float2[] before, IReadOnlyList<float2[]> glades) =>
            Fells(trunk, 0f, tag, ring, before, glades);

        /// <summary>A crown may hang this far over the skied width (m) and the tree stands: the tips of the branches at a cut edge.</summary>
        public const float CrownOverhangM = 1f;

        /// <summary>The crown radius the rule believes at most (m) = LiftTreeCorridor.MaxCrownM (kept here so the glade host links no lift file).</summary>
        public const float MaxCrownM = 8f;

        /// <summary>How far outside a ring a trunk with a crown of <paramref name="crownM"/> (radius, m) still falls: the crown, capped at
        /// MaxCrownM, less CrownOverhangM; 0 or less = the trunk rule only. NaN reads as 0.</summary>
        public static float CrownReachM(float crownM) =>
            (crownM > 0f ? math.min(crownM, MaxCrownM) : 0f) - CrownOverhangM;

        /// <summary>True when the trunk at <paramref name="trunk"/> stands outside <paramref name="ring"/> and its crown of
        /// <paramref name="crownM"/> reaches more than CrownOverhangM over it (the trunk closer to the ring's edge than CrownReachM).</summary>
        public static bool CrownOver(float2[] ring, float2 trunk, float crownM)
        {
            float reach = CrownReachM(crownM);
            if (!(reach > 0f) || ring == null || ring.Length < 3 || Inside(ring, trunk))
                return false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if (RingMath.SegDistance(trunk, ring[j], ring[i]) < reach)
                    return true;
            return false;
        }

        /// <summary>As Fells above, with the tree's grown crown radius <paramref name="crownM"/> (m): the trunk inside the ring, or the crown
        /// over it (CrownOver). On an edit a tree that was inside or over the ring <paramref name="before"/> stands; a trunk inside another
        /// glade trail stands.</summary>
        public static bool Fells(float2 trunk, float crownM, Tag tag, float2[] ring, float2[] before, IReadOnlyList<float2[]> glades)
        {
            if (tag == Tag.Member)
                return false;
            if (!Inside(ring, trunk) && !CrownOver(ring, trunk, crownM))
                return false;
            if (Inside(before, trunk) || CrownOver(before, trunk, crownM))
                return false;
            if (glades != null)
                for (int i = 0; i < glades.Count; i++)
                    if (Inside(glades[i], trunk))
                        return false;
            return true;
        }

        /// <summary>An edit of a trail fells (on its new ground) unless the trail is a glade trail.</summary>
        public static bool EditFells(bool gladeTrail) => !gladeTrail;

        /// <summary>The plan bounds of a ring (false for a ring under 3 points).</summary>
        public static bool Bounds(float2[] ring, out float2 min, out float2 max)
        {
            min = max = float2.zero;
            if (ring == null || ring.Length < 3)
                return false;
            min = max = ring[0];
            for (int i = 1; i < ring.Length; i++)
            {
                min = math.min(min, ring[i]);
                max = math.max(max, ring[i]);
            }
            return true;
        }

        /// <summary>True when rings <paramref name="a"/> and <paramref name="b"/> share ground (the glade log counts the glades a trail
        /// crosses): their bounds meet and a corner of one lies inside the other or two edges cross. False for a ring under 3 points.</summary>
        public static bool Overlaps(float2[] a, float2[] b)
        {
            if (!Bounds(a, out float2 amin, out float2 amax) || !Bounds(b, out float2 bmin, out float2 bmax))
                return false;
            if (math.any(amax < bmin) || math.any(bmax < amin))
                return false;
            if (Inside(b, a[0]) || Inside(a, b[0]))
                return true;
            for (int i = 0, j = a.Length - 1; i < a.Length; j = i++)
                for (int k = 0, l = b.Length - 1; k < b.Length; l = k++)
                    if (Cross(a[j], a[i], b[l], b[k]))
                        return true;
            return false;
        }

        private static bool Cross(float2 p, float2 q, float2 r, float2 s)
        {
            float2 d1 = q - p, d2 = s - r;
            float den = d1.x * d2.y - d1.y * d2.x;
            if (math.abs(den) < 1e-12f)
                return false;
            float2 w = r - p;
            float t = (w.x * d2.y - w.y * d2.x) / den, u = (w.x * d1.y - w.y * d1.x) / den;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        /// <summary>The glade rings of <paramref name="glades"/> that <paramref name="ring"/> crosses (Overlaps).</summary>
        public static int Crossed(float2[] ring, IReadOnlyList<float2[]> glades)
        {
            int n = 0;
            if (glades != null)
                for (int i = 0; i < glades.Count; i++)
                    if (Overlaps(ring, glades[i]))
                        n++;
            return n;
        }

        /// <summary>Even-odd point in polygon (RingMath.Inside). False for a ring under 3 points or null.</summary>
        public static bool Inside(float2[] ring, float2 p) => RingMath.Inside(ring, p);
    }
}
