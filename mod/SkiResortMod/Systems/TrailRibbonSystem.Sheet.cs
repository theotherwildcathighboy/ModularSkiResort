// What a T-bar's track needs of a trail's ribbon (TBarTrackSystem): whether the trail draws snow at a point, and how high over the terrain.
// The answers come from the same functions as the ribbon's mesh and the skiers (TrailRibbonRules.LiftAt, SkierRibbonRules.MeshLift).
// Main thread. Read only.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        /// <summary>One trail's drawn snow as it is now.</summary>
        internal struct SheetView
        {
            public RibbonFrame Frame;
            public TrailSnowModel Model;   // null: full snow, as the ribbon draws it
            public int Cols;

            /// <summary>The point <paramref name="atM"/> along the trail and <paramref name="offM"/> right of its spine shows snow.</summary>
            public bool Drawn(float atM, float offM, float halfM) => SkierRibbonRules.Drawn(TrailRibbonRules.SegmentAt(Model, atM).DepthM, halfM, offM, atM, Frame);

            /// <summary>The drawn snow over the terrain at that point, m.</summary>
            public float Lift(float atM, float offM, float halfM) =>
                SkierRibbonRules.MeshLift(TrailRibbonRules.SegmentAt(Model, atM).DepthM, halfM, offM, atM, Frame, Cols);
        }

        /// <summary>False when this trail draws no snow of its own now (hidden, a bowl, a natural trail, melted away).</summary>
        internal bool TrySheet(TrailSystem.Entry e, out SheetView view)
        {
            view = default;
            float show = ShowOf(e.Entity), len = e.Shape.Count > 1 ? LengthOf(e.Shape) : 0f;
            if (!m_Visible || !(show > 0f) || !(len > 0f) || TrailRibbonRules.NoRibbon(e.Trail.m_Kind) || BareOf(e.Entity))
                return false;
            JoinedEndsOf(e.Entity, len, out RibbonEnd e0, out RibbonEnd e1);
            float widest = 0f;
            foreach (float w in e.Shape.Width)
                widest = math.max(widest, w);
            view.Frame = TrailRibbonRules.FrameOf(len, 0.5f * e.Shape.Width[0], 0.5f * e.Shape.Width[e.Shape.Count - 1], (uint)e.Entity.Index, e0, e1, show, MeltOf(e.Entity));
            view.Model = m_Snow.ModelOf(e.Entity);
            view.Cols = TrailRibbonRules.Columns(widest);
            return true;
        }
    }
}
