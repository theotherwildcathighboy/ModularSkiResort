// r17: glades keep their trees when trails fell (TrailTreeRules, linked from the mod). The glade tool counts the wild trees inside a
// glade trail toward its density and leaves them untagged, so a felling trail must not clear-cut a glade:
// - glade.trees.cross: a new trail drawn across a live glade trail fells no tree (wild or member) inside the glade's ring, and every wild
//   tree of its own ring outside the glade
// - glade.trees.member: a glade or tree-line member never falls, even inside the new trail and outside any glade ring
// - glade.trees.edit: an edit of a glade trail fells nothing (EditFells); an edit of a plain trail fells only outside its old ring

using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace GladeBatch
{
    internal static partial class Program
    {
        private static float2[] Rect(float x0, float z0, float x1, float z1) =>
            new[] { new float2(x0, z0), new float2(x1, z0), new float2(x1, z1), new float2(x0, z1) };

        private static void GladeTrailTreeTests()
        {
            float2[] trail = Rect(-15f, 0f, 15f, 400f);         // the new trail, north-south
            float2[] glade = Rect(-100f, 180f, 100f, 220f);     // a live glade trail crossing it east-west
            var glades = new List<float2[]> { glade };
            int inGlade = 0, felledOutside = 0, missed = 0;
            for (float x = -30f; x <= 30f; x += 1f)
                for (float z = -20f; z <= 420f; z += 1f)
                {
                    var p = new float2(x + 0.37f, z + 0.61f);
                    s_Checks++;
                    bool falls = TrailTreeRules.Fells(p, TrailTreeRules.Tag.None, trail, null, glades);
                    bool inTrail = math.abs(p.x) < 15f && p.y > 0f && p.y < 400f;
                    bool inG = p.y > 180f && p.y < 220f;
                    if (falls && inG)
                        inGlade++;
                    if (falls && !inTrail)
                        felledOutside++;
                    if (!falls && inTrail && !inG)
                        missed++;
                }
            if (inGlade != 0 || felledOutside != 0 || missed != 0)
                Fail("glade.trees.cross", $"{inGlade} felled inside the glade, {felledOutside} outside the trail, {missed} wild tree(s) left in the trail");

            var mid = new float2(0.3f, 50.3f);
            s_Checks++;
            if (TrailTreeRules.Fells(mid, TrailTreeRules.Tag.Member, trail, null, null) ||
                TrailTreeRules.Fells(new float2(0.3f, 200.3f), TrailTreeRules.Tag.Member, trail, null, glades))
                Fail("glade.trees.member", "a glade or tree-line member fell");

            s_Checks++;
            float2[] wider = Rect(-20f, 0f, 20f, 400f);
            bool oldGround = TrailTreeRules.Fells(new float2(10.3f, 50.3f), TrailTreeRules.Tag.None, wider, trail, null);
            bool newGround = TrailTreeRules.Fells(new float2(17.3f, 50.3f), TrailTreeRules.Tag.None, wider, trail, null);
            if (TrailTreeRules.EditFells(true) || !TrailTreeRules.EditFells(false) || oldGround || !newGround)
                Fail("glade.trees.edit", $"EditFells(glade) {TrailTreeRules.EditFells(true)}, old ground falls {oldGround}, new ground falls {newGround}");
        }
    }
}
