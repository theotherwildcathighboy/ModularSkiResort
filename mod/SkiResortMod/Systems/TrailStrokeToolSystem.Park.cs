// The trail tool's park mode: places terrain park features on ONE groomed trail (ParkTarget; the hub's "Edit
// features" opens it). The picked feature (ParkPick: the hub's palette, or the keys 1-8) follows the cursor as its footprint, snapped to the
// trail's feature lane (its center line); Alt keeps the cursor's lateral offset (placed by hand). The footprint draws green when it fits and
// red when it does not; the tooltip names the reason (TerrainParkRules.Check through TrailSystem.CheckPark, the same check the request runs).
// Left click buys it (TrailSystem.RequestParkPlace), right click on a feature removes it (its m_Paid back), Ctrl+Z undoes (the trail tool's
// undo stack: every park action is one step). Nothing here writes an entity: TrailSystem applies every request at PostTool.

using Colossal.Mathematics;
using Game.Input;
using Game.Rendering;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        /// <summary>What the park mode shows this frame: the candidate under the cursor and why it does or does not fit.</summary>
        internal sealed class ParkLive
        {
            public ParkItem Cand;
            public ParkRefusal Refusal;
            public ParkMeasure Measure;      // what the check measured (the readout's numbers, ParkLog)
            public TrailSystem.PipeEarthPlan Earth;   // a halfpipe's planned bed (TrailStrokeToolSystem.PipeEarth.cs), null for none
            public int Price;
            public bool CanPay, HasCursor;
            public float2[] Box;
            public int HoverFeature = -1;    // an existing feature under the cursor (right click removes it)
            public int Count;                // features on the trail now
        }

        /// <summary>The trail the park mode edits (Null: not in park mode).</summary>
        internal Entity ParkTarget { get; private set; } = Entity.Null;
        internal bool ParkMode => ParkTarget != Entity.Null;

        /// <summary>The picked feature: a TerrainParkRules.Palette index.</summary>
        internal int ParkPick { get; private set; } = TerrainParkRules.PickKickerS;

        internal ParkLive ParkCurrent { get; private set; }

        /// <summary>Feature requests sent this load (dev / bridge).</summary>
        internal int ParkPlaced, ParkRemoved;

        /// <summary>The park target ActivatePark set before the tool ran; OnStartRunning restores it after its Closed().</summary>
        private Entity m_ParkOnStart = Entity.Null;

        private TrailSystem.ParkContext m_ParkCtx;
        private int m_ParkCtxVersion = -1, m_ParkCtxFrame;
        private const int ParkCtxEveryFrames = 60;   // the terrain and the lifts may change without a trail Version bump

        /// <summary>Opens the tool in park mode on <paramref name="trail"/> (a groomed trail; the hub's "Edit features").</summary>
        internal string ActivatePark(Entity trail, string source)
        {
            SetAreaMode(false, source);
            string r = Activate(0f, source);
            if (!Active)
                return r;
            BuildReleasedNow("park mode");
            Closed();
            ParkTarget = trail;
            // The activeTool setter only stores the tool; ToolSystem.ToolUpdate enables it on the next tool
            // update (decompile 1.6.0f1 Game.Tools/ToolSystem.cs:84-98, 308-325), and OnStartRunning then runs Closed(), which cleared the
            // park target: the first "Edit features" opened the stroke mode. OnStartRunning keeps this target (m_ParkOnStart).
            // A tool already running never starts again: the target stays until ParkClosed (every exit, OnStopRunning included) clears it.
            m_ParkOnStart = trail;
            m_ParkCtxVersion = -1;
            Mod.Log.Info($"{Tag} [mode] terrain park features on {SkiLog.Ent(trail)}, pick {TerrainParkRules.Palette[ParkPick].Key} ({source})");
            return r + ", terrain park features";
        }

        /// <summary>The palette pick (the hub's setDrawRun "parkPick", the keys 1-8).</summary>
        internal void SetParkPick(int pick, string source)
        {
            if (pick < 0 || pick >= TerrainParkRules.Palette.Length || pick == ParkPick)
                return;
            ParkPick = pick;
            Mod.Log.Info($"{Tag} [park] pick {TerrainParkRules.Palette[pick].Key} ({source})");
        }

        private void ParkClosed()
        {
            ParkPickClosed();
            ParkTarget = Entity.Null;
            m_ParkOnStart = Entity.Null;
            ParkCurrent = null;
            m_ParkCtx = null;
            m_ParkCtxVersion = -1;
        }

        // ------------------------------------------------------------------------------------------------------------ input

        private void UpdatePark(bool alt, bool pressed, UnityEngine.InputSystem.Keyboard keyboard, UnityEngine.InputSystem.Mouse mouse, bool overWorld)
        {
            if (!m_Trails.IsLiveTrail(ParkTarget))
            {
                Mod.Log.Info($"{Tag} [park] {SkiLog.Ent(ParkTarget)} is gone: park mode closed");
                ParkClosed();
                return;
            }
            if (keyboard != null && !InputManager.instance.hasInputFieldFocus)
            {
                UnityEngine.InputSystem.Controls.KeyControl[] digits =
                {
                    keyboard.digit1Key, keyboard.digit2Key, keyboard.digit3Key, keyboard.digit4Key,
                    keyboard.digit5Key, keyboard.digit6Key, keyboard.digit7Key, keyboard.digit8Key,
                };
                for (int i = 0; i < digits.Length && i < TerrainParkRules.Palette.Length; i++)
                    if (digits[i].wasPressedThisFrame)
                        SetParkPick(i, "key " + (i + 1));
            }
            if (m_ParkCtx == null || m_ParkCtxVersion != m_Trails.Version || m_Frame - m_ParkCtxFrame >= ParkCtxEveryFrames)
            {
                m_ParkCtx = m_Trails.ParkOf(ParkTarget);
                m_ParkCtxVersion = m_Trails.Version;
                m_ParkCtxFrame = m_Frame;
            }
            TrailSystem.ParkContext c = m_ParkCtx;
            var live = new ParkLive { Count = c?.Saved.Length ?? 0, HasCursor = m_HasCursor && c != null };
            ParkSpec spec = TerrainParkRules.Palette[ParkPick];
            if (live.HasCursor)
            {
                TerrainParkRules.Project(c.Shape, m_Cursor, out float at, out float lat, out float _);
                // the cursor is the footprint's middle: the takeoff lies half a length above it
                float take = math.max(0f, at - spec.LengthM * 0.5f);
                live.Cand = new ParkItem
                {
                    Kind = spec.Kind, Size = spec.Size, AtM = take, LateralM = alt ? lat : 0f, Flags = alt ? TerrainParkRules.FeatureFlagLateral : 0,
                    Paid = spec.Price, Index = -1,
                };
                live.Refusal = TrailSystem.CheckPark(c, live.Cand, -1, out live.Measure);
                live.Price = spec.Price;
                live.CanPay = TrailRules.CanPay(m_Trails.CityMoney, spec.Price);
                TerrainParkRules.Frame(c.Shape, c.Arc, live.Cand.AtM, live.Cand.LateralM, spec.LengthM, out float2 o, out float2 axis);
                live.Box = TerrainParkRules.Box(o, axis, spec.LengthM, spec.WidthM);
                for (int i = 0; i < c.Items.Count; i++)
                {
                    ParkSpec s = TerrainParkRules.SpecOf(c.Items[i].Kind, c.Items[i].Size);
                    if (s == null)
                        continue;
                    TerrainParkRules.Frame(c.Shape, c.Arc, c.Items[i].AtM, c.Items[i].LateralM, s.LengthM, out float2 fo, out float2 fa);
                    if (TerrainParkRules.PointToBox(m_Cursor, TerrainParkRules.Box(fo, fa, s.LengthM, s.WidthM)) <= 0f)
                    {
                        live.HoverFeature = i;
                        break;
                    }
                }
            }
            ParkEarthHover(c, live, spec);
            ParkCurrent = live;
            ParkLogHover(c, live, spec);

            if (pressed && live.HasCursor && live.HoverFeature < 0)   // a click on a feature places nothing (right click removes it)
            {
                if (live.Refusal != ParkRefusal.None)
                {
                    ParkLogClick(c, live, spec);
                    m_Trails.ToolNotice("REFUSE_PARK_" + TerrainParkRules.RefusalKey(live.Refusal));
                }
                else if (!live.CanPay)
                    m_Trails.ToolNotice("REFUSE_MONEY");
                else
                {
                    m_Trails.RequestParkPlace(ParkTarget, live.Cand.Kind, live.Cand.Size, live.Cand.AtM, live.Cand.LateralM, alt, "park click");
                    ParkPlaced++;
                }
            }
            if (mouse == null)
                return;
            if (mouse.rightButton.wasPressedThisFrame && overWorld)
            {
                m_RightDown = true;
                m_RightDownAt = mouse.position.ReadValue();
            }
            else if (m_RightDown && mouse.rightButton.wasReleasedThisFrame)
            {
                m_RightDown = false;
                bool click = (mouse.position.ReadValue() - m_RightDownAt).magnitude <= ClickPixels;   // a drag turns the camera
                if (click && live.HoverFeature >= 0)
                {
                    m_Trails.RequestParkRemove(ParkTarget, c.Items[live.HoverFeature].Index, "park right click");
                    ParkRemoved++;
                }
            }
        }

        // ------------------------------------------------------------------------------------------------------------ draw

        /// <summary>The park trail's features (white boxes, the hovered one orange) and the candidate (green fits, red does not).</summary>
        private void DrawPark(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            TrailSystem.ParkContext c = m_ParkCtx;
            if (c == null)
                return;
            DrawShape(buffer, Lines(ref m_ParkLines, ref hd, c.Shape), 0.5f);
            ParkLive live = ParkCurrent;
            for (int i = 0; i < c.Items.Count; i++)
            {
                ParkSpec s = TerrainParkRules.SpecOf(c.Items[i].Kind, c.Items[i].Size);
                if (s == null)
                    continue;
                TerrainParkRules.Frame(c.Shape, c.Arc, c.Items[i].AtM, c.Items[i].LateralM, s.LengthM, out float2 o, out float2 a);
                bool hover = live != null && live.HoverFeature == i;
                DrawBox(buffer, ref hd, TerrainParkRules.Box(o, a, s.LengthM, s.WidthM),
                    hover ? new UnityEngine.Color(1f, 0.55f, 0.1f, 0.95f) : new UnityEngine.Color(1f, 1f, 1f, 0.8f), hover ? 1.6f : 1f);
            }
            if (live == null || !live.HasCursor || live.Box == null || live.HoverFeature >= 0)
                return;
            DrawParkEarth(buffer, ref hd, live);
            bool ok = live.Refusal == ParkRefusal.None && live.CanPay;
            DrawBox(buffer, ref hd, live.Box, ok ? new UnityEngine.Color(0.3f, 0.95f, 0.4f, 0.95f) : new UnityEngine.Color(1f, 0.3f, 0.25f, 0.95f), 1.4f);
        }

        private static void DrawBox(TrailOverlayQueue buffer, ref TerrainHeightData hd, float2[] box, UnityEngine.Color c, float width)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            for (int k = 0; k < 4; k++)
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(RunAreaEmit.Ground(ref hd, box[k]), RunAreaEmit.Ground(ref hd, box[(k + 1) & 3])),
                    width, round);
            // the takeoff edge thicker: the direction reads at a glance
            buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(RunAreaEmit.Ground(ref hd, box[0]), RunAreaEmit.Ground(ref hd, box[1])), width * 2f, round);
        }
    }
}
