// The trail tool's pending trail, the partial of TrailStrokeToolSystem. A released stroke becomes the pending trail (TrailPending, pure):
// nothing is charged, no tree falls, no sign or name, until Create.
// The pending trail has the built trail's handles and edit rules (TrailEditRules); each edit is one Ctrl+Z step. Create sends every piece
// to TrailSystem.RequestCreate with the dock's kind and flags and the built trails' loose ends it joins (PendingJoins, in the overlay); a
// refused Create keeps it. Any close (Esc, another tool, the hub tile, Bowl or Park, a load) drops it, never saved; Trail <-> Cat track and the
// map tile purchase keep it.
// Logs: "Trail tool [pending]" on every start, edit, undo, create, cancel and discard (player actions, never in a timed region).
// Engine notes: EngineNotes/TrailStrokeToolSystem.Pending.md

using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private readonly TrailPending m_Pending = new TrailPending();
        private int m_DragPiece = -1;          // the dragged pending piece (-1: a built trail or no drag)
        private int m_FocusPiece;              // the piece the readout shows (hovered, else the last edited)
        private ulong m_RefusedPieces;         // the pieces PendingBlock is about (TrailPending.Blocker), 0 = all of them
        private int m_PendingLiveRev = -1, m_PendingLiveFocus = -1, m_PendingLiveKind = -1, m_PendingLiveFlags, m_PendingLiveFrame;
        private TrailShape m_PendingLivePreview;
        private EntityQuery m_RenderingSettingsQuery;
        private List<TrailSystem.EndJoin> m_PendingJoins = new List<TrailSystem.EndJoin>();
        private int m_PendingJoinsRev = -1, m_PendingJoinsVersion = -1, m_PendingJoinsKind = -1;
        private bool m_PendingJoinsSnap;
        private int m_PendingJoinsLand = -1;
        private readonly LandVerdicts m_LandVerdicts = new LandVerdicts();
        private bool m_KeptForTiles;           // the map tile purchase closed the tool: the next start keeps the pending trail

        /// <summary>A trail is pending (drawn, not created).</summary>
        internal bool HasPending => m_Pending.Count > 0;
        internal TrailPending Pending => m_Pending;
        /// <summary>The pending piece under the cursor (-1: none; Hover is Null then).</summary>
        internal int HoverPiece { get; private set; } = -1;
        /// <summary>The drag in progress is on a pending piece (its readout is the pending one, no edit fee).</summary>
        internal bool DraggingPending => m_DragPiece >= 0;
        /// <summary>The readout of the pending trail (null when none): the focus piece's profile and rating, the total fee of all pieces.</summary>
        internal Live PendingLive { get; private set; }
        /// <summary>Why Create is off (a TrailRules refusal key, "REFUSE_MONEY"), null when it may go. Kept every frame.</summary>
        internal string PendingBlock { get; private set; }
        internal int PendingFee { get; private set; }
        /// <summary>The loose ends of the built trails the pending pieces join on Create (TrailSystem.JoinsOnto: each bends onto the
        /// nearest piece its corridor touches), refreshed when the pieces, the trails or the dock's kind changed. Cancel or Ctrl+Z on the
        /// pieces leaves those trails as they are: nothing is written before Create. None with Snapping off.</summary>
        internal IReadOnlyList<TrailSystem.EndJoin> PendingJoins
        {
            get
            {
                RefreshPendingJoins();
                return m_PendingJoins;
            }
        }

        private void RefreshPendingJoins()
        {
            if (!HasPending)
            {
                m_PendingJoins.Clear();
                m_PendingJoinsRev = -1;
                return;
            }
            if (m_PendingJoinsRev == m_Pending.Revision && m_PendingJoinsVersion == m_Trails.Version && m_PendingJoinsKind == BuildKind &&
                m_PendingJoinsSnap == Snapping && m_PendingJoinsLand == m_Trails.LandRevision)
                return;
            m_PendingJoinsRev = m_Pending.Revision;
            m_PendingJoinsVersion = m_Trails.Version;
            m_PendingJoinsKind = BuildKind;
            m_PendingJoinsSnap = Snapping;
            m_PendingJoinsLand = m_Trails.LandRevision;
            m_PendingJoins = Snapping ? m_Trails.JoinsOnto(m_Pending.Pieces, BuildKind) : new List<TrailSystem.EndJoin>();
        }

        /// <summary>The joins of pending piece <paramref name="piece"/> (null: none), handed to its create.</summary>
        private List<TrailSystem.EndJoin> JoinsOfPiece(int piece)
        {
            List<TrailSystem.EndJoin> r = null;
            foreach (TrailSystem.EndJoin j in PendingJoins)
                if (j.Host == piece)
                    (r ?? (r = new List<TrailSystem.EndJoin>())).Add(j);
            return r;
        }

        /// <summary>Pending trails created and discarded this load (the dev status line).</summary>
        internal int PendingCreated, PendingDiscarded;

        private void PendingCreate()
        {
            m_RenderingSettingsQuery = GetEntityQuery(ComponentType.ReadOnly<RenderingSettingsData>());
        }

        // ------------------------------------------------------------------------------------------------------------ start, create, cancel

        /// <summary>The released stroke (Finish): it joins the pending piece ends it meets (<paramref name="joinStart"/>,
        /// <paramref name="joinEnd"/>) or becomes one more piece; nothing when the stroke made no shape. One Ctrl+Z step takes it back.</summary>
        private void BeginPending(TrailShape shape, StrokeJoin joinStart, StrokeJoin joinEnd, string src)
        {
            bool had = HasPending;
            int before = m_Pending.Count;
            if (!m_Pending.AddStroke(shape, joinStart, joinEnd, out int focus))
            {
                Mod.Log.Info($"{Tag} [pending] {src}: no shape (a click), the pending trail stays");
                return;
            }
            m_StepsMade++;
            m_FocusPiece = math.max(0, focus);
            string how = joinStart.Joined || joinEnd.Joined
                ? $"joins piece {Joined(joinStart)}{(joinStart.Joined && joinEnd.Joined ? " and " : "")}{Joined(joinEnd)} " +
                  $"({TrailRules.LengthM(m_Pending[m_FocusPiece]):F0} m now)"
                : had ? $"one more piece ({before} before)" : "the first piece";
            Mod.Log.Info($"{Tag} [pending] {src}: {shape.Count} points, {TrailRules.LengthM(shape):F0} m; {how}; {m_Pending.Count} piece(s), " +
                         (BuildOnRelease ? "built on release" : "Ctrl+Z takes this stroke back; waits for Create"));
        }

        private static string Joined(StrokeJoin j) => j.Joined ? $"{j.Piece + 1} at its {(j.AtPieceEnd ? "end" : "start")} ({j.DistanceM:F0} m)" : "";

        /// <summary>The pending piece ends a finished shape joins (the dev trigger's scripted stroke): TrailStrokeJoinRules.Find on its ends.</summary>
        private void JoinsOf(TrailShape shape, out StrokeJoin atStart, out StrokeJoin atEnd)
        {
            atStart = atEnd = StrokeJoin.None;
            if (shape == null || shape.Count < 2 || !HasPending)
                return;
            TrailStrokeJoinRules.EndOf(shape, true, out float2 p, out float2 o, out float w);
            atStart = TrailStrokeJoinRules.Find(p, o, w, m_Pending.Pieces, -1);
            TrailStrokeJoinRules.EndOf(shape, false, out p, out o, out w);
            atEnd = TrailStrokeJoinRules.Find(p, o, w, m_Pending.Pieces, atStart.Piece);
        }

        /// <summary>Create: the dock cell or the Build key. Every piece goes to TrailSystem with the dock's kind and flags. A blocked
        /// Create says why and keeps the pending trail.</summary>
        internal string CreatePending(string source)
        {
            if (!HasPending)
                return "nothing pending";
            if (CatCreateInFlight)
            {
                // in any mode: a switch to Trail keeps the sent pieces, and a Trail Create of them before the report builds them twice
                Mod.Log.Info($"{Tag} [pending] create ignored: a graded create waits for its report ({source})");
                return "busy: a create is in flight";
            }
            if (m_Mode != Mode.Idle)
            {
                Mod.Log.Info($"{Tag} [pending] create ignored while {m_Mode} ({source})");
                return "busy: " + m_Mode;
            }
            if (CatTrackMode)
                UpdateGrade();   // the book holds every piece as it is now: the fee below prices each graded center line
            UpdateGuns();   // a piece that changed since the last update has its own answer before it is priced
            string block = TrailPending.Blocker(m_Pending.Pieces, BuildKind, 0, m_Trails.CityMoney, m_Trails.MajorRoads(), m_Trails.Land(), PricedFn, out int fee, m_LandVerdicts, PieceFlagsFn);
            if (block != null)
            {
                int cost = block == "REFUSE_MONEY" ? fee : 0;
                m_Trails.ToolNotice(block, cost);
                Mod.Log.Info($"{Tag} [pending] create refused: {block} (fee {fee}, city {m_Trails.CityMoney}; {m_Pending.Count} piece(s)) ({source})");
                return "refused: " + block;
            }
            if (CatTrackMode)
            {
                m_Trails.CatTrackFlags = PieceFlags(0);   // one answer for every cat track
                return CreateCatTracks(fee, source);   // graded first, then built (TrailStrokeToolSystem.Grade.cs)
            }
            int n = m_Pending.Count;
            int joins = PendingJoins.Count;
            for (int i = 0; i < n; i++)
                m_Trails.RequestCreate(m_Pending[i], Kind, PieceFlags(i), $"pending trail {i + 1}/{n}, stroke {Strokes} ({source})", JoinsOfPiece(i));
            PendingCreated++;
            Mod.Log.Info($"{Tag} [pending] create: {n} piece(s), kind {Kind} flags 0x{BuildFlags:X}, snow guns on {(Kind == TrailRules.TrailGroomed ? GunsPieces : 0)}, fee {fee}, {joins} loose end(s) of built trails join it ({source})");
            DropPending();
            return $"created {n} piece(s), fee {fee}";
        }

        /// <summary>Cancel: the dock cell, or a step back past the first stroke (PendingUndo). Nothing was charged, so nothing is refunded.</summary>
        internal string CancelPending(string source)
        {
            if (!HasPending)
                return "nothing pending";
            m_Trails.ToolNotice("DISCARDED");
            Mod.Log.Info($"{Tag} [pending] canceled: {m_Pending.Count} piece(s) discarded ({source})");
            PendingDiscarded++;
            EndDrag();
            DropPending();
            return "discarded";
        }

        /// <summary>Closed(true), the switch between Trail and Cat track: the pieces and their undo steps stay. The readout, the joins and the
        /// handles are worked out again for the new kind.</summary>
        private void KeepPendingOnSwitch()
        {
            HoverPiece = -1;
            m_DragPiece = -1;
            m_FocusPiece = math.min(m_FocusPiece, math.max(0, m_Pending.Count - 1));
            m_PendingJoinsRev = -1;
            m_PendingLiveRev = m_PendingLiveFocus = m_PendingLiveKind = -1;
            m_PendingLivePreview = null;
        }

        /// <summary>The tool stops for the map tile purchase (its button makes the selection tool the active one, MapTilePurchaseSystem.selecting).
        /// "Buy the map tile first" sends the player there, so the pending trail waits for the next start of this tool (TakeKeptForTiles). Any other
        /// tool drops it (OnToolChanged).</summary>
        private bool StopsForTiles() =>
            HasPending && !CatCreateInFlight && m_ToolSystem.activeTool is Game.Tools.SelectionToolSystem selection &&
            selection.selectionType == Game.Tools.SelectionType.MapTiles;

        /// <summary>OnStopRunning. The solves go, the pieces and their undo steps stay when the player went to buy a tile.</summary>
        private void ClosedByStop()
        {
            if (!StopsForTiles())
            {
                Closed();
                return;
            }
            Closed(true);
            GradeBookClear();   // the next start solves the pieces again
            m_KeptForTiles = true;
            Mod.Log.Info($"{Tag} [pending] kept while the player buys map tiles: {m_Pending.Count} piece(s), {m_Pending.UndoDepth} undo step(s)");
        }

        /// <summary>True once at the first start after ClosedByStop kept the pending trail.</summary>
        private bool TakeKeptForTiles()
        {
            bool kept = m_KeptForTiles && HasPending;
            m_KeptForTiles = false;
            if (kept)
                Mod.Log.Info($"{Tag} [pending] back after the map tile purchase: {m_Pending.Count} piece(s) wait for Create");
            return kept;
        }

        /// <summary>ToolSystem.EventToolChanged (the activeTool setter, only when the tool changes). The way back from the map tiles goes over the
        /// selection tool and the default tool; with any other tool the player went on to something else.</summary>
        private void OnToolChanged(Game.Tools.ToolBaseSystem tool)
        {
            if (m_KeptForTiles && tool != null && tool != this && tool != m_DefaultToolSystem && !(tool is Game.Tools.SelectionToolSystem))
                DropKeptForTiles("another tool opened");
        }

        /// <summary>Drops the pending trail that waits since the map tile purchase; nothing else. The hub calls it when a row's Edit opens the tool
        /// for a built trail.</summary>
        internal void DropKeptForTiles(string why)
        {
            if (!m_KeptForTiles)
                return;
            if (HasPending)
            {
                PendingDiscarded++;
                Mod.Log.Info($"{Tag} [pending] discarded: {why} after the map tile purchase ({m_Pending.Count} piece(s), never built)");
            }
            DropPending();
        }

        /// <summary>Closed(): a close, a tool switch, a bowl or park mode or a load drops the pending trail (one line when there was one).</summary>
        private void DiscardPendingOnClose()
        {
            if (HasPending)
            {
                PendingDiscarded++;
                Mod.Log.Info($"{Tag} [pending] discarded: the tool closed or changed mode ({m_Pending.Count} piece(s), never built)");
            }
            DropPending();
        }

        private void DropPending()
        {
            m_Pending.Clear();
            m_KeptForTiles = false;
            GradeClosed();   // every solve dropped, the job in flight canceled (TrailStrokeToolSystem.Grade.cs)
            m_PendingJoins = new List<TrailSystem.EndJoin>();   // a new list: a create already queued keeps its own
            m_PendingJoinsRev = -1;
            HoverPiece = -1;
            m_DragPiece = -1;
            m_FocusPiece = 0;
            PendingLive = null;
            PendingBlock = null;
            PendingFee = 0;
            m_PendingLiveRev = m_PendingLiveFocus = m_PendingLiveKind = -1;
            m_PendingLivePreview = null;
        }

        /// <summary>One step back on the pending trail (Ctrl+Z, a right click): one stroke or edit; with no step left the first stroke itself
        /// goes. Pieces whose steps are gone stay (TrailPending.StepsLost). False: nothing pending and no step (Ctrl+Z goes on to the
        /// built trails, a right click does nothing).</summary>
        private bool PendingUndo(string source)
        {
            if (m_Pending.Undo())
            {
                m_FocusPiece = math.min(m_FocusPiece, math.max(0, m_Pending.Count - 1));
                m_Trails.ToolNotice("UNDONE_FREE");
                Mod.Log.Info($"{Tag} [pending] undo: {m_Pending.Count} piece(s), {m_Pending.UndoDepth} step(s) left ({source})");
                return true;
            }
            if (!HasPending)
                return false;
            if (m_Pending.StepsLost)
            {
                m_Trails.ToolNotice("REFUSE_STEP_BACK");
                Mod.Log.Info($"{Tag} [pending] no step back: a partly built create took the steps, {m_Pending.Count} piece(s) stay ({source})");
                return true;
            }
            CancelPending(source + " past the first step");
            return true;
        }

        /// <summary>The dev trigger (bridge tests): a scripted shape as if a stroke had been released (the stroke's own path, Finish),
        /// joining the pending piece ends it meets.</summary>
        internal string InjectPending(TrailShape shape, string source)
        {
            if (!Active)
                return "tool closed";
            Strokes++;
            JoinsOf(shape, out StrokeJoin atStart, out StrokeJoin atEnd);
            BeginPending(shape, atStart, atEnd, $"stroke {Strokes}, scripted ({source})");
            return HasPending ? $"pending {m_Pending.Count} piece(s)" : "no shape";
        }

        /// <summary>The dev trigger: a node handle drag of a pending piece, released at once (one Ctrl+Z step).</summary>
        internal string MovePendingNode(int piece, int k, float2 to, string source)
        {
            if (piece < 0 || piece >= m_Pending.Count)
                return "no such pending piece";
            TrailShape n = TrailEditRules.MoveNode(m_Pending[piece], k, to, out int _);
            if (n == null)
                return "refused by TrailEditRules.MoveNode";
            FinishPendingDrag(piece, n, "node (" + source + ")");
            return $"moved; {TrailRules.LengthM(n):F0} m, {m_Pending.UndoDepth} step(s)";
        }

        /// <summary>The dev trigger's Ctrl+Z (the tool's own routing: pending steps, the stroke, then the built trails).</summary>
        internal string UndoFromDev()
        {
            if (PendingUndo("dev"))
                return HasPending ? $"pending undo: {m_Pending.UndoDepth} step(s) left" : "pending trail discarded";
            m_Trails.RequestUndo("dev (tool undo)");
            return "built-trail undo queued";
        }

        /// <summary>The dev trigger's right click at the present cursor (the tool's own routing, TrailRightClick.Decide).</summary>
        internal string RightClickFromDev(bool shift) =>
            !Active || CatCreateInFlight || ParkMode || AreaMode ? "not in a stroke mode" : RightClick(false, false, shift, "dev right click").ToString();

        internal string PendingStatus() =>
            HasPending
                ? $"pending {m_Pending.Count} piece(s), {m_Pending.UndoDepth} step(s), fee {PendingFee}, block {PendingBlock ?? "none"}, joins {PendingJoins.Count}" +
                  (PendingLive != null ? $", focus {PendingLive.Profile.LengthM:F0} m {PendingLive.Profile.Band}" : "")
                : $"nothing pending (created {PendingCreated}, discarded {PendingDiscarded} this load)";

        // ------------------------------------------------------------------------------------------------------------ input

        /// <summary>The hovered pending piece, nearest first, with the handle under the cursor (PickHandle). False: none.</summary>
        private bool UpdatePendingHover()
        {
            HoverPiece = -1;
            if (!m_HasCursor || !HasPending)
                return false;
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < m_Pending.Count; i++)
            {
                if (TrailRules.Hits(m_Pending[i], m_Cursor, math.max(HoverMarginM, TrailEditRules.HandleReachM(m_HandleScale)), out float d) && d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            if (best < 0)
                return false;
            PickHandle(m_Pending[best], !CatTrackMode);   // one width in Cat track mode: no edge handles
            if (HoverHandle == HandleKind.None)
                return false;
            Hover = Entity.Null;
            m_ProfiledHover = Entity.Null;
            HoverIsBowl = false;
            HoverPiece = best;
            m_FocusPiece = best;
            return true;
        }

        /// <summary>A left press on the hovered pending piece. False: the press starts a stroke (the body without a modifier).</summary>
        private bool PendingPress(bool shift, bool alt)
        {
            int p = HoverPiece;
            if (shift)
            {
                if (HoverHandle == HandleKind.Node)
                    SplitOrJoinPending(p, HoverNode);
                return true;   // a Shift click never starts a stroke
            }
            if (alt)
            {
                TrailShape s = m_Pending[p];
                TrailRules.DistanceToSpine(s, m_Cursor, out float at, out float _);
                TrailShape withNode = TrailEditRules.InsertNode(s, at, out int k);
                BeginPendingDrag(Mode.DragNode, p, k, false);
                m_DragBase = withNode;
                DragWidthM = withNode.Width[k];
                Grab();
                DragPreview = withNode;
                return true;
            }
            if (HoverPendingEnd)
                return false;   // a plain press on a pending end draws on from it: the stroke joins the piece (TrailStrokeJoinRules)
            if (HoverHandle == HandleKind.Node || HoverHandle == HandleKind.Edge)
            {
                BeginPendingDrag(HoverHandle == HandleKind.Node ? Mode.DragNode : Mode.DragEdge, p, HoverNode, HoverLeft);
                return true;
            }
            return false;
        }

        /// <summary>The cursor is on an end node of a pending piece (Shift+click joins there, a plain press draws on from it).</summary>
        internal bool HoverPendingEnd =>
            HoverPiece >= 0 && HoverPiece < m_Pending.Count && HoverHandle == HandleKind.Node && TrailEditRules.EndDrawsOn(HoverNode, m_Pending[HoverPiece].Count, false);

        private void BeginPendingDrag(Mode mode, int piece, int node, bool left)
        {
            m_DragTrail = Entity.Null;
            m_DragPiece = piece;
            m_DragBase = m_Pending[piece];
            m_DragNode = node;
            m_DragLeft = left;
            m_DragSelf = -1;   // the pending pieces are not in m_Shapes
            m_DragHeld = false;
            if (mode == Mode.DragEdge && (node == 0 || node == m_DragBase.Count - 1))
                m_DragHeld = TrailEndRules.OnHost(node == 0, m_DragBase.Pos[node], -1, EndKind(CatTrackMode), EndTargets(m_Shapes, m_ShapeBoxes));
            m_Mode = mode;
            DragPreview = null;
            DragWidthM = m_DragBase.Width[node];
            DragCharge = 0;
            Grab();
            m_FocusPiece = piece;
            ClearHover();
        }

        /// <summary>The release of a pending drag: the preview replaces the piece (one Ctrl+Z step).</summary>
        private void FinishPendingDrag(int piece, TrailShape preview, string what)
        {
            if (preview == null || piece < 0 || piece >= m_Pending.Count)
                return;
            m_Pending.Apply(piece, preview);
            m_StepsMade++;
            Mod.Log.Info($"{Tag} [pending] {what} of piece {piece + 1}: {TrailRules.LengthM(preview):F0} m ({m_Pending.UndoDepth} step(s) to undo)");
        }

        /// <summary>Shift+click on a pending node: an inner node splits the piece; an end that meets another pending piece's start (from
        /// its end) or end (from its start) joins the two. A built trail is joined only after Create.</summary>
        private void SplitOrJoinPending(int p, int k)
        {
            TrailShape s = m_Pending[p];
            if (k > 0 && k < s.Count - 1)
            {
                if (TrailEditRules.Split(s, k, out TrailShape head, out TrailShape tail))
                {
                    m_Pending.Apply(p, head, tail);
                    m_Trails.ToolNotice("SPLIT");
                    Mod.Log.Info($"{Tag} [pending] split piece {p + 1} at node {k}: {m_Pending.Count} piece(s)");
                }
                else
                    m_Trails.ToolNotice("REFUSE_SPLIT");
                return;
            }
            SnapPoint other = TrailEditRules.SnapToTrail(s.Pos[k], m_Pending.Pieces, p, false);
            bool chain = TrailEditRules.EndJoins(other, k);
            if (chain)
            {
                int first = k == 0 ? other.Target : p, second = k == 0 ? p : other.Target;
                TrailShape joined = TrailEditRules.Join(m_Pending[first], m_Pending[second]);
                if (joined != null && m_Pending.Join(first, second, joined))
                {
                    m_FocusPiece = math.min(first, second);
                    m_Trails.ToolNotice("JOINED_FREE");
                    Mod.Log.Info($"{Tag} [pending] joined pieces {first + 1} and {second + 1}: {m_Pending.Count} piece(s)");
                    return;
                }
            }
            bool built = TrailEditRules.SnapToTrail(s.Pos[k], m_Shapes, -1, false).Snapped;
            m_Trails.ToolNotice(built ? "REFUSE_JOIN_PENDING" : "REFUSE_JOIN");
        }

        /// <summary>Shift+right click on a pending piece: the section under the cursor goes (one step back brings it again).</summary>
        private void CutPendingSection()
        {
            int p = HoverPiece;
            if (p < 0 || p >= m_Pending.Count)
                return;
            TrailShape s = m_Pending[p];
            TrailRules.DistanceToSpine(s, m_Cursor, out float at, out float _);
            TrailEditRules.SectionAt(s, at, out int from, out int to);
            if (!TrailEditRules.Cut(s, from, to, out TrailShape head, out TrailShape tail))
                return;
            m_Pending.Apply(p, head, tail);
            m_FocusPiece = 0;
            m_Trails.ToolNotice("PENDING_CUT");
            Mod.Log.Info($"{Tag} [pending] section {from}-{to} of piece {p + 1} cut (Shift+right click): {m_Pending.Count} piece(s) left" +
                         (m_Pending.Count == 0 ? "; Ctrl+Z brings it back" : ""));
        }

        // ------------------------------------------------------------------------------------------------------------ readout

        private readonly List<TrailShape> m_PiecesShown = new List<TrailShape>();

        /// <summary>The pending pieces with the dragged one as previewed: the block and its red look follow the drag, not only its release.</summary>
        private IReadOnlyList<TrailShape> PiecesShown(TrailShape preview)
        {
            if (preview == null || m_DragPiece >= m_Pending.Count)
                return m_Pending.Pieces;
            m_PiecesShown.Clear();
            for (int i = 0; i < m_Pending.Count; i++)
                m_PiecesShown.Add(i == m_DragPiece ? preview : m_Pending[i]);
            return m_PiecesShown;
        }

        /// <summary>Every update: the block (money follows the city), and the readout when the pieces, the focus, the dock's kind / flags
        /// or a pending drag's preview changed.</summary>
        private void UpdatePendingReadout()
        {
            if (!HasPending)
            {
                PendingLive = null;
                PendingBlock = null;
                PendingFee = 0;
                return;
            }
            TrailShape preview = m_DragPiece >= 0 ? DragPreview : null;
            PendingBlock = TrailPending.Blocker(PiecesShown(preview), BuildKind, 0, m_Trails.CityMoney, m_Trails.MajorRoads(), m_Trails.Land(), PricedFn, out int fee, out m_RefusedPieces, m_LandVerdicts, PieceFlagsFn);
            PendingFee = fee;
            int focus = math.clamp(m_FocusPiece, 0, m_Pending.Count - 1);
            int flags = PieceFlags(focus);
            bool previewMoved = preview != m_PendingLivePreview;
            bool changed = m_PendingLiveRev != m_Pending.Revision || m_PendingLiveFocus != focus || m_PendingLiveKind != BuildKind ||
                           m_PendingLiveFlags != flags || (PendingLive != null && PendingLive.Target != TargetBand) || (previewMoved && m_Frame % LiveEveryFrames == 0);
            if (changed)
            {
                m_PendingLiveRev = m_Pending.Revision;
                m_PendingLiveFocus = focus;
                m_PendingLiveKind = BuildKind;
                m_PendingLiveFlags = flags;
                m_PendingLivePreview = preview;
                m_PendingLiveFrame = m_Frame;
                // a drag's preview moves at the readout cadence: the profile's estimate until it holds still (TrailRules.RingDue)
                PendingLive = Readout(preview ?? m_Pending[focus], flags, preview == null);
                if (m_Pending.Count > 1)
                    PendingLots(PendingLive, preview);   // the lot warning covers every piece Create builds, not the focus alone
            }
            else if (PendingLive != null && TrailRules.RingDue(PendingLive.Estimate, !previewMoved, m_Frame - m_PendingLiveFrame,
                                                                           PendingLive.Profile.LengthM))
            {
                PendingLive = Readout(preview ?? m_Pending[focus], flags, true);
                if (m_Pending.Count > 1)
                    PendingLots(PendingLive, preview);
            }
            if (PendingLive != null)
            {
                // the fee of everything Create builds; with a drag in progress, the dragged piece as previewed
                int total = PendingFee;
                if (preview != null || PendingBlock != null)
                {
                    long sum = 0;
                    for (int i = 0; i < m_Pending.Count; i++)
                    {
                        TrailShape s = i == m_DragPiece && preview != null ? preview : PricedPiece(i);
                        sum += math.max(0, TrailRules.Fee(BuildKind, PieceFlags(i), TrailRules.AreaM2(s)));
                    }
                    total = sum > int.MaxValue ? int.MaxValue : (int)sum;
                }
                PendingLive.Fee = total;
                PendingLive.Pieces = m_Pending.Count;
                PendingLive.GunsPieces = 0;
                for (int i = 0; i < m_Pending.Count; i++)
                    if (TrailRules.FeeHasGuns(BuildKind, PieceFlags(i)))
                        PendingLive.GunsPieces++;
                PendingLive.CanPay = TrailRules.CanPay(m_Trails.CityMoney, total);
                PendingLive.Refusal = PendingBlock == "REFUSE_MONEY" ? null : PendingBlock;
            }
        }

        // ------------------------------------------------------------------------------------------------------------ overlay

        /// <summary>The vanilla preview tint: the RenderingSettingsData singleton's hovered color (a Temp area's border), else
        /// AreaBorderRenderSystem's fallback.</summary>
        private UnityEngine.Color PendingTint() =>
            m_RenderingSettingsQuery.IsEmptyIgnoreFilter ? new UnityEngine.Color(0.5f, 0.5f, 1f, 0.5f)
                : m_RenderingSettingsQuery.GetSingleton<RenderingSettingsData>().m_HoveredColor;

        /// <summary>The vanilla error tint (the singleton's error color, else AreaBorderRenderSystem's fallback).</summary>
        private UnityEngine.Color PendingError() =>
            m_RenderingSettingsQuery.IsEmptyIgnoreFilter ? new UnityEngine.Color(1f, 0.25f, 0.25f, 0.5f)
                : m_RenderingSettingsQuery.GetSingleton<RenderingSettingsData>().m_ErrorColor;

        /// <summary>The pending pieces: the vanilla preview tint as a corridor with dashed walls (error tint for a refused piece), the
        /// band-colored spine, the steepest window of the focus piece, and the handles of the hovered piece.</summary>
        private void DrawPending(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            if (!HasPending)
                return;
            while (m_PendingLines.Count < m_Pending.Count)
                m_PendingLines.Add(null);
            for (int p = 0; p < m_Pending.Count; p++)
            {
                if (p == m_DragPiece && DragPreview != null)
                    continue;   // the drag preview stands for it (Draw)
                ShapeLines cache = m_PendingLines[p];   // per piece index, kept while the piece is the same object (Lines)
                DrawPendingPiece(buffer, Lines(ref cache, ref hd, m_Pending[p]), PieceTint(p));
                m_PendingLines[p] = cache;
            }
            // the built trails' loose ends Create joins (TrailJoinPreview), in the pieces' tint
            TrailJoinPreview.Draw(buffer, ref hd, PendingJoins, PieceTint(-1));
            if (CatTrackMode)
                DrawGrade(buffer, ref hd);   // each piece's grade (TrailStrokeToolSystem.Grade.cs)
            if (m_Mode == Mode.Idle && PendingLive != null && m_DragPiece < 0 && !CatTrackMode)
            {
                DrawSteepest(buffer, ref hd, m_Pending[math.clamp(m_FocusPiece, 0, m_Pending.Count - 1)], PendingLive.Profile);
                DrawClimb(buffer, ref hd, PendingLive);
            }
            if (m_Mode == Mode.Idle && HoverPiece >= 0 && HoverPiece < m_Pending.Count)
                DrawHandles(buffer, ref hd, m_Pending[HoverPiece], true, !CatTrackMode);
        }

        /// <summary>The error tint for a piece Create refuses, and for all of them while the block is about the whole (the money). -1 = no
        /// piece of its own.</summary>
        private UnityEngine.Color PieceTint(int piece)
        {
            bool bad = PendingBlock != null && (m_RefusedPieces == 0UL || (piece >= 0 && piece < 64 && (m_RefusedPieces >> piece & 1UL) != 0UL));
            return bad ? PendingError() : PendingTint();
        }

        /// <summary>One pending piece: a translucent corridor and dashed walls in its tint (PieceTint), the spine in band colors on top.</summary>
        private void DrawPendingPiece(TrailOverlayQueue buffer, ShapeLines g, UnityEngine.Color c)
        {
            var fill = new UnityEngine.Color(c.r, c.g, c.b, 0.22f);
            var wall = new UnityEngine.Color(c.r, c.g, c.b, 0.95f);
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            TrailShape s = g.Src;
            for (int i = 0; i < g.Seg.Length; i++)
            {
                // the corridor: square joints (round caps would stack the tint into beads at every point)
                buffer.DrawLine(fill, fill, 0f, projected, new Line3.Segment(g.Spine[i], g.Spine[i + 1]), 0.5f * (s.Width[i] + s.Width[i + 1]),
                                new float2(0f, 0f));
                UnityEngine.Color sc = g.Seg[i];
                sc.a = 0.95f;
                buffer.DrawLine(sc, sc, 0f, projected, new Line3.Segment(g.Spine[i], g.Spine[i + 1]), 2.5f, new float2(1f, 1f));
                // the walls, left then right (ShapeLines: on the line's own tangent); 10 m points: two dashes each
                buffer.DrawDashedLine(wall, wall, 0f, projected, new Line3.Segment(g.L0[i], g.L1[i]), 1.2f, 3f, 2f);
                buffer.DrawDashedLine(wall, wall, 0f, projected, new Line3.Segment(g.R0[i], g.R1[i]), 1.2f, 3f, 2f);
            }
            m_LinesShapes += 4 * g.Seg.Length;
        }
    }
}
