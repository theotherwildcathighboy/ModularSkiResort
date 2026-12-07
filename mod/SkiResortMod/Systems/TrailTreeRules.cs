// Which trees a trail fells (r17, test slot 11 "trees stand inside the trails"). ONE rule for every tool path that makes or moves a
// trail: the Resort Planner's build (T150, DECISIONS 743), the trail tool's stroke and handle edits, and the dev command
// skiResortDev.trail. The ECS side is TrailSystem.Trees.cs (the search, the filter, the bulldozer's end state).
//   * Footprint: the trunk stands inside the trail's ring (RunSourceRules.TrailRing: the left wall forward, the right wall back, no
//     margin), even-odd point in polygon (the planner's GradeRaster.Inside, same formula).
//   * Tags (SkiRunTreeMember): a glade or tree-line member of any run stays (it belongs to that glade); a Quick runs filler tree with no
//     run falls like a wild tree (the planner's rule). Owned trees (sub-objects) never reach the rule (the ECS filter drops them).
//   * Glades keep their trees: a trail with glade members of its own is a glade trail. The glade tool counts the wild trees inside a
//     glade trail toward its density (SkiGladeCompose: "now N (wild W, ...)") and keeps them untagged, so its wild trees are part of the
//     glade. Inside the ring of ANOTHER live glade trail nothing falls (a trail drawn across a glade); an edit of a glade trail fells
//     nothing at all (the glade tool sets that trail's density: re-apply it after a widen).
//   * An edit fells only on new ground: a trunk inside the ring the trail had before the edit stays (a tree the player planted there,
//     a glade's wild tree, an older trail's stand). A widen or a moved node fells in the swath the trail gained.
//   * No fee: felling is never billed (the planner's fee is TrailRules.Fee by plan area; the bulldozer bills nothing for a tree).
//   * Felled trees stay felled on Undo and on a delete (the bulldozer's rule, DECISIONS 743).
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
        public static bool Fells(float2 trunk, Tag tag, float2[] ring, float2[] before, IReadOnlyList<float2[]> glades)
        {
            if (tag == Tag.Member)
                return false;
            if (!Inside(ring, trunk))
                return false;
            if (Inside(before, trunk))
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

        /// <summary>True when rings <paramref name="a"/> and <paramref name="b"/> share ground (r19, the glade log counts the glades a trail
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

        /// <summary>Even-odd point in polygon (GradeRaster.Inside and RunSourceRules.Inside, the same formula). False for a ring under
        /// 3 points or null.</summary>
        public static bool Inside(float2[] ring, float2 p)
        {
            int n = ring == null ? 0 : ring.Length;
            if (n < 3)
                return false;
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float2 a = ring[i], b = ring[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }
    }
}
