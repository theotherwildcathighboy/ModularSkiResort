// The trail tool's area mode: paint a bowl with the brush. The partial of
// TrailStrokeToolSystem; the main file dispatches here while AreaMode is on. Same raycast, same Ctrl + wheel brush size, same Ctrl+Z undo,
// it never writes the terrain either (preflight TRAILTERRAIN).
//   * Entry: the toggle key cycles trail tool -> bowl brush -> closed (Toggle in the main file); the dev trigger opens it directly.
//   * Paint: a left drag paints a feathered stroke into a working copy of the mask (CoverageRules.Stroke). A press on a bowl, or with the
//     brush touching one, paints that bowl; anywhere else it starts a new bowl. Shift + drag erases (on a bowl only). On release the mask
//     goes to TrailSystem (RequestCreateBowl / RequestBowlMask), which judges, bills and builds it (TrailSystem.Bowls.cs).
//   * Readout (TrailTooltipSystem): while painting, every AreaLiveEveryFrames, the working mask's area, its fee or the edit's charge, the
//     rating on its outline, skiers a day, and why it would be refused (too small, too large, in pieces, no money, no sign).
//   * Overlay: every bowl's outline and holes with a hatch every AreaHatchM (the draped look in the tool; the in-world look waits for the
//     trail ribbon's material); the hovered bowl brighter with its fall lines in band colors; the working mask's outline
//     and hatch while painting. Other bowls' cells are clipped out of the working mask (TrailSystem.ClipOtherBowls), so the outline shows
//     what the build will keep.

using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Rendering;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private const int AreaLiveEveryFrames = 12;
        private const float AreaHatchM = 14f;
        private const float AreaDrapeStepM = 25f;

        /// <summary>The live readout of the bowl being painted.</summary>
        internal sealed class AreaLive
        {
            public float AreaM2;
            public int Fee;            // the build fee, or the edit's charge when Editing
            public bool CanPay, HasGate, Editing, Rated;
            public int SkiersPerDay, Holes;
            public SlopeBand Band;
            public string Refusal;
        }

        private sealed class DrawnBowl
        {
            public Entity Entity;
            public List<float3[]> Loops = new List<float3[]>();
            public List<float3[]> Hatch = new List<float3[]>();
        }

        /// <summary>True while the tool paints bowls (the area mode).</summary>
        internal bool AreaMode { get; private set; }

        /// <summary>The live readout while painting (null otherwise).</summary>
        internal AreaLive AreaCurrent { get; private set; }

        /// <summary>The bowl the brush paints (Null = a new bowl), and whether this stroke erases.</summary>
        internal Entity PaintTarget { get; private set; } = Entity.Null;
        internal bool PaintErase { get; private set; }

        /// <summary>Is the hovered trail a bowl (the trail mode shows no handles on it).</summary>
        internal bool HoverIsBowl { get; private set; }

        /// <summary>Bowl strokes finished this load (the dev report).</summary>
        internal int BowlStrokes;

        private CoverageMask m_Paint;
        private float2 m_PaintLast;
        private bool m_PaintHasLast;
        private int m_PaintChanged, m_PaintChangedAtLive = -1;
        private List<float2[]> m_PaintOutline;
        private List<float3[]> m_PaintHatch;
        private readonly List<DrawnBowl> m_DrawnBowls = new List<DrawnBowl>();

        /// <summary>Opens the tool in area mode (the bowl brush).</summary>
        internal string ActivateArea(float sizeM, string source)
        {
            string r = Activate(sizeM, source);
            if (Active)
                SetAreaMode(true, source);
            return r + (Active ? ", bowl brush" : "");
        }

        /// <summary>Opens the tool in trail mode (the hub's Trail tile and its Trail | Bowl row; leaves the bowl brush when it was on).</summary>
        internal string ActivateStroke(string source)
        {
            SetAreaMode(false, source);
            SetCatTrackMode(false, source);
            ParkClosed();   // the trail mode leaves the park mode
            return Activate(0f, source);
        }

        private void SetAreaMode(bool on, string source)
        {
            if (AreaMode == on)
                return;
            BuildReleasedNow("mode switch");
            Closed();
            AreaMode = on;
            if (on)
                CatTrackMode = false;
            Mod.Log.Info($"{Tag} [mode] {(on ? "bowl brush" : "trail")} ({source})");
        }

        private void AreaClosed()
        {
            m_Paint = null;
            m_PaintHasLast = false;
            m_PaintChanged = 0;
            m_PaintChangedAtLive = -1;
            m_PaintOutline = null;
            m_PaintHatch = null;
            AreaCurrent = null;
            PaintTarget = Entity.Null;
            PaintErase = false;
        }

        // ------------------------------------------------------------------------------------------------------------ input

        private void UpdateArea(bool shift, bool held, bool pressed, UnityEngine.InputSystem.Mouse mouse, bool overWorld)
        {
            if (Picked != Entity.Null && !m_Trails.IsLiveTrail(Picked))
                PickTrail(Entity.Null, "gone");   // the bowl of the hub's Edit
            switch (m_Mode)
            {
                case Mode.Idle:
                    if (pressed && m_HasCursor)
                        BeginPaint(shift);
                    break;
                case Mode.Drawing:
                    if (held)
                    {
                        if (m_HasCursor)
                        {
                            m_PaintChanged += CoverageRules.Stroke(m_Paint, m_PaintHasLast ? m_PaintLast : m_Cursor, m_Cursor, m_WidthM, PaintErase);
                            m_PaintLast = m_Cursor;
                            m_PaintHasLast = true;
                        }
                        if (m_PaintChanged != m_PaintChangedAtLive && m_Frame % AreaLiveEveryFrames == 0)
                            RecomputeArea();
                    }
                    else
                    {
                        FinishPaint();
                    }
                    break;
                default:
                    m_Mode = Mode.Idle;
                    break;
            }
            if (m_Mode == Mode.Idle)
                UpdateAreaHover();
            if (mouse == null)
                return;
            // a right click drops the paint stroke in progress; a built bowl goes by the hub's trash only
            if (RightClicked(mouse, overWorld) && m_Mode == Mode.Drawing)
            {
                m_Mode = Mode.Idle;
                AreaClosed();
                Mod.Log.Info($"{Tag} [bowl] the paint stroke is dropped, nothing changed (right click)");
            }
        }

        private void BeginPaint(bool erase)
        {
            Entity target = BowlAt(m_Cursor, m_WidthM * 0.5f);
            if (erase && target == Entity.Null)
                return;   // erasing needs a bowl under the brush
            TrailSystem.BowlInfo info = target != Entity.Null ? m_Trails.InfoOf(target) : null;
            m_Paint = info != null ? info.Mask.Clone() : new CoverageMask(CoverageRules.DefaultStepCm);
            PaintTarget = info != null ? target : Entity.Null;
            if (Picked != Entity.Null && Picked != PaintTarget)
                PickTrail(Entity.Null, "the brush works on another bowl");   // the dock's Delete must not mean a bowl the player has left
            PaintErase = erase;
            m_Mode = Mode.Drawing;
            ClearHover();
            m_PaintChanged = CoverageRules.Dab(m_Paint, m_Cursor, m_WidthM, erase);
            m_PaintLast = m_Cursor;
            m_PaintHasLast = true;
            m_PaintChangedAtLive = -1;
            RecomputeArea();
        }

        private void FinishPaint()
        {
            m_Mode = Mode.Idle;
            CoverageMask mask = m_Paint;
            Entity target = PaintTarget;
            bool erase = PaintErase;
            int changed = m_PaintChanged;
            AreaClosed();
            if (mask == null || changed == 0)
                return;   // a press that changed nothing
            BowlStrokes++;
            string src = $"bowl stroke {BowlStrokes}, {changed} cell change(s), brush {m_WidthM:F0} m";
            if (target != Entity.Null)
                m_Trails.RequestBowlMask(target, mask, erase ? "bowl erase" : "bowl paint", src);
            else
                m_Trails.RequestCreateBowl(mask, 0, src);
        }

        /// <summary>The bowl at <paramref name="p"/>, else one the brush (radius <paramref name="r"/>) touches (eight rim points), else Null.</summary>
        private Entity BowlAt(float2 p, float r)
        {
            IReadOnlyList<Entity> bowls = m_Trails.Bowls();
            for (int i = 0; i < bowls.Count; i++)
            {
                TrailSystem.BowlInfo info = m_Trails.InfoOf(bowls[i]);
                if (info != null && CoverageRules.Hits(info.Mask, p))
                    return bowls[i];
            }
            for (int i = 0; i < bowls.Count; i++)
            {
                TrailSystem.BowlInfo info = m_Trails.InfoOf(bowls[i]);
                if (info == null)
                    continue;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * math.PI / 4f;
                    if (CoverageRules.Hits(info.Mask, p + new float2(math.cos(a), math.sin(a)) * r * 0.9f))
                        return bowls[i];
                }
            }
            return Entity.Null;
        }

        /// <summary>The working mask's readout and outline (other bowls' cells clipped out first, as the build will).</summary>
        private void RecomputeArea()
        {
            m_PaintChangedAtLive = m_PaintChanged;
            if (m_Paint == null)
            {
                AreaCurrent = null;
                return;
            }
            m_Trails.ClipOtherBowls(m_Paint, PaintTarget);
            MaskFacts facts = CoverageRules.Facts(m_Paint);
            MaskGrid grid = CoverageRules.Grid(m_Paint);
            m_PaintOutline = CoverageRules.Outline(grid);
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            m_PaintHatch = Hatch(grid, ref hd);
            var live = new AreaLive
            {
                AreaM2 = facts.AreaM2,
                Holes = facts.Holes,
                Editing = PaintTarget != Entity.Null,
                Refusal = CoverageRules.Refusal(facts) ?? m_Trails.LandRefusalOf(m_Paint, PaintTarget),
                Band = SlopeBand.Flat,
            };
            int fee = TrailRules.Fee(TrailRules.TrailBowl, 0, facts.AreaM2);
            if (live.Editing && EntityManager.Exists(PaintTarget))
                fee = TrailRules.EditCharge(EntityManager.GetComponentData<SkiTrail>(PaintTarget).m_Paid, fee, out int _);
            live.Fee = fee;
            live.CanPay = TrailRules.CanPay(m_Trails.CityMoney, fee);
            if (m_PaintOutline.Count > 0 && m_Trails.RateRing(m_PaintOutline[0], out SlopeBand band, out float _))
            {
                live.Band = band;
                live.Rated = true;
            }
            live.SkiersPerDay = live.Rated ? TrailRules.Capacity(live.Band, TrailRules.TrailBowl, 0, facts.AreaM2) : 0;
            float2 mid = facts.InsideCells > 0 ? (facts.Min + facts.Max) * 0.5f : m_Cursor;
            live.HasGate = m_Ownership.TryNearestGateEntity(mid, out _, out float d) && d <= SkiRunOwnershipSystem.TetherMeters;
            AreaCurrent = live;
        }

        private void UpdateAreaHover()
        {
            if (!m_HasCursor)
            {
                ClearHover();
                return;
            }
            Entity best = Entity.Null;
            IReadOnlyList<Entity> bowls = m_Trails.Bowls();
            for (int i = 0; i < bowls.Count && best == Entity.Null; i++)
            {
                TrailSystem.BowlInfo info = m_Trails.InfoOf(bowls[i]);
                if (info != null && CoverageRules.Hits(info.Mask, m_Cursor))
                    best = bowls[i];
            }
            if (best == Entity.Null)
            {
                ClearHover();
                return;
            }
            HoverHandle = HandleKind.Body;
            HoverNode = -1;
            HoverIsBowl = true;
            SetHover(best, HoverShapeOf(best));
        }

        /// <summary>The trail mode's hit test for a bowl: the cursor inside its mask.</summary>
        private bool BowlHit(Entity bowl)
        {
            TrailSystem.BowlInfo info = m_Trails.InfoOf(bowl);
            return info != null && m_HasCursor && CoverageRules.Hits(info.Mask, m_Cursor);
        }

        // ------------------------------------------------------------------------------------------------------------ overlay

        /// <summary>Every bowl's outline loops and hatch on the terrain, rebuilt with the trails' drawing (BuildDrawn).</summary>
        private void BuildDrawnBowls(ref TerrainHeightData hd)
        {
            m_DrawnBowls.Clear();
            IReadOnlyList<Entity> bowls = m_Trails.Bowls();
            for (int i = 0; i < bowls.Count; i++)
            {
                TrailSystem.BowlInfo info = m_Trails.InfoOf(bowls[i]);
                if (info == null)
                    continue;
                var d = new DrawnBowl { Entity = bowls[i] };
                foreach (float2[] loop in info.Outline)
                    d.Loops.Add(Drape(ref hd, loop, true));
                d.Hatch = Hatch(info.Grid, ref hd);
                m_DrawnBowls.Add(d);
            }
        }

        private void DrawBowls(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            var rim = new UnityEngine.Color(0.75f, 0.9f, 1f, AreaMode ? 0.85f : 0.6f);
            var hatch = new UnityEngine.Color(0.85f, 0.95f, 1f, AreaMode ? 0.35f : 0.22f);
            var hot = new UnityEngine.Color(0.35f, 0.75f, 1f, 0.95f);
            for (int t = 0; t < m_DrawnBowls.Count; t++)
            {
                DrawnBowl d = m_DrawnBowls[t];
                bool hover = d.Entity == Hover;
                if (d.Entity == PaintTarget && m_Mode == Mode.Drawing)
                    continue;   // the working mask stands for it
                UnityEngine.Color c = hover ? hot : rim;
                for (int l = 0; l < d.Loops.Count; l++)
                    DrawLoop(buffer, d.Loops[l], c, l == 0 ? (hover ? 2.4f : 1.6f) : 1.1f, true);
                foreach (float3[] h in d.Hatch)
                    DrawLoop(buffer, h, hatch, 0.7f, false);
                if (hover && m_Mode == Mode.Idle)
                {
                    BowlLines lines = m_Trails.LinesOf(d.Entity);
                    if (lines != null)
                        for (int k = 0; k < lines.Lines.Count; k++)
                            DrawFallLine(buffer, ref hd, lines.Lines[k], k == 0 ? 3f : 2f);
                }
            }
            if (m_Mode != Mode.Drawing || !AreaMode || m_PaintOutline == null)
                return;
            var work = new UnityEngine.Color(1f, 1f, 1f, 0.95f);
            var workHatch = new UnityEngine.Color(1f, 1f, 1f, 0.35f);
            if (AreaCurrent?.Refusal == CityLand.RefuseBowl)
            {
                UnityEngine.Color err = PendingError();   // the pending trail's look while Create is off
                work = new UnityEngine.Color(err.r, err.g, err.b, 0.95f);
                workHatch = new UnityEngine.Color(err.r, err.g, err.b, 0.35f);
            }
            foreach (float2[] loop in m_PaintOutline)
                DrawLoop(buffer, Drape(ref hd, loop, true), work, 1.8f, true);
            if (m_PaintHatch != null)
                foreach (float3[] h in m_PaintHatch)
                    DrawLoop(buffer, h, workHatch, 0.7f, false);
        }

        private static void DrawLoop(TrailOverlayQueue buffer, float3[] pts, UnityEngine.Color c, float width, bool closed)
        {
            if (pts == null || pts.Length < 2)
                return;
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            int n = pts.Length;
            for (int i = 1; i < n; i++)
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(pts[i - 1], pts[i]), width, round);
            if (closed)
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(pts[n - 1], pts[0]), width, round);
        }

        /// <summary>A fall line colored by its local grade band (as the trail spines are), no walls.</summary>
        private static void DrawFallLine(TrailOverlayQueue buffer, ref TerrainHeightData hd, TrailShape s, float width)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            bool eu = SlopeBandColors.EuNow;   // the shown grading scheme
            for (int i = 1; i < s.Count; i++)
            {
                float3 a = RunAreaEmit.Ground(ref hd, s.Pos[i - 1]);
                float3 b = RunAreaEmit.Ground(ref hd, s.Pos[i]);
                float run = math.distance(a.xz, b.xz);
                float grade = run > 0.5f ? math.abs(a.y - b.y) / run : 0f;
                UnityEngine.Color c = SlopeBandColors.SchemeColor((byte)SkiSlopeClassifier.BandOf(grade), grade, eu);
                c.a = 0.95f;
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(a, b), width, round);
            }
        }

        /// <summary>A plan polyline on the terrain, subdivided every AreaDrapeStepM so the projected lines follow the ground.</summary>
        private static float3[] Drape(ref TerrainHeightData hd, float2[] pts, bool closed)
        {
            var list = new List<float3>();
            int n = pts.Length, segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                float2 a = pts[i], b = pts[(i + 1) % n];
                int k = math.max(1, (int)math.ceil(math.distance(a, b) / AreaDrapeStepM));
                for (int j = 0; j < k; j++)
                    list.Add(RunAreaEmit.Ground(ref hd, math.lerp(a, b, j / (float)k)));
            }
            if (!closed && n > 0)
                list.Add(RunAreaEmit.Ground(ref hd, pts[n - 1]));
            return list.ToArray();
        }

        /// <summary>The hatch: one draped line per run of inside cells on every row AreaHatchM apart (the mask's "covered" look).</summary>
        private static List<float3[]> Hatch(MaskGrid g, ref TerrainHeightData hd)
        {
            var list = new List<float3[]>();
            if (g == null || g.Largest == 0)
                return list;
            int every = math.max(1, (int)math.round(AreaHatchM / g.CellM));
            int first = ((g.Z0 % every) + every) % every;
            for (int j = (every - first) % every; j < g.H; j += every)
            {
                int i = 0;
                while (i < g.W)
                {
                    while (i < g.W && !g.InLargest(i, j))
                        i++;
                    if (i >= g.W)
                        break;
                    int s = i;
                    while (i < g.W && g.InLargest(i, j))
                        i++;
                    float z = (g.Z0 + j + 0.5f) * g.CellM;
                    var seg = new[] { new float2((g.X0 + s) * g.CellM, z), new float2((g.X0 + i) * g.CellM, z) };
                    list.Add(Drape(ref hd, seg, false));
                }
            }
            return list;
        }
    }
}
