// SkiMergeOverlaySystem - the outlines of the tile "Use as lodge" (MergeRules "merge overlay" rules). While armed, it outlines every building near
// a ski area that can be used as a lodge (green) or whose lot is too small (gray), and every hotel that belongs to a ski area by its walk
// (blue, SkiHotelSystem). The system does not draw buildings that can never be used, or those used already.
// A click selects a building the vanilla way, and the building card follows the selection (SkiResortHubUISystem.Card.cs). This system selects nothing.
// "Near" is the rule the count uses: within SkiDayRules.SlopesideMaxM of a lift station or a run outline of the area the building joins
// (SkiResortAttractivenessSystem.WouldCountSlopeside, the published geometry of the last recompute).
// Tint: OverlayRenderSystem.Buffer projected lines along the lot (BuildingUtils.CalculateCorners, BuildingUtils.cs:72-86).
// It uses the SkiSnowLineOverlaySystem main-thread pattern: GetBuffer(out deps), deps.Complete() (OverlayRenderSystem.cs:603-634).
// The system writes no game component (vanilla Highlighted has one color and is a structural change per building).
// The system builds the candidate list when:
// - the mode arms,
// - the slopeside geometry moved,
// - the building count changed (polled every CountPollFrames), or a hotel joined or left a ski area (at most every HotelRebuildFrames),
// - an unmerge happened (MergeRules.OverlayRebuild),
// - a building moved (a Transform changed-version check on the building query, set and reset per call, chunk versions only, at most every MergeRules.MoveRebuildFrames).
// Drawing reads the cached corners only. One `Merge [cost] overlay` line when it arms or a count changed. Armed while paused right after a load, the first build would scan
// "0 building(s)" until the sim ran, so a build with no published slopeside geometry asks SkiResortAttractivenessSystem for it
// (AskSlopesideForOverlay); its watcher recomputes while paused at ModificationEnd, and the new revision rebuilds the list ("areas changed").
// It disarms on the hub button, Escape, a right click in the world, a merge, a load, and when the city has no Welcome Sign
// (MergeRules.NextArmed). The right click is a click (MergeRules.RightClickDisarms): a right drag turns the camera and keeps the overlay.
// Phase: Rendering, anchored UpdateBefore<SkiMergeOverlaySystem, OverlayRenderSystem> (Mod.cs). The order is load-bearing like the snow line's:
// the renderer uploads and clears its lists in the same frame.
// Engine notes: EngineNotes/SkiMergeSystem.md (Overlay)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiMergeOverlaySystem : GameSystemBase
    {
        private const int CountPollFrames = 60;
        private const int HotelRebuildFrames = 120;
        private const float LineWidthM = 2f;
        private const float SlowBuildWarnMs = 20f;
        private const string WhyArmed = "armed";

        // sRGB / 255 (OverlayRenderSystem converts with Color.linear).
        private static readonly UnityEngine.Color s_Allowed = new UnityEngine.Color(110f / 255f, 220f / 255f, 120f / 255f, 0.95f);
        private static readonly UnityEngine.Color s_Hotel = new UnityEngine.Color(96f / 255f, 178f / 255f, 1f, 0.95f);
        private static readonly UnityEngine.Color s_TooSmall = new UnityEngine.Color(170f / 255f, 170f / 255f, 170f / 255f, 0.85f);

        private struct Candidate
        {
            public Entity Building;
            public Quad3 Corners;
            public MergeRules.OverlayTint Tint;
        }

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private PrefabSystem m_Prefabs;   // the gray lots' names in the [cost] line
        private readonly List<string> m_GrayNames = new List<string>(MergeRules.GrayNamesLogged);
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiHotelSystem m_Hotels;
        private int m_BuiltHotels;            // SkiHotelSystem.BelongRevision of the last build
        private OverlayRenderSystem m_Overlay;
        private EntityQuery m_BuildingQuery;
        private readonly List<Candidate> m_Candidates = new List<Candidate>(64);

        private bool m_Game, m_Disabled;
        private ErrorLatch m_Error;
        private bool m_Armed;
        private int m_Request = -1;           // the hub button this frame: 1 arm, 0 disarm, -1 none
        private bool m_MergedPending, m_RebuildPending, m_LoadPending;
        private int m_BuiltGeometry = int.MinValue, m_BuiltCount = -1, m_Count = -1;
        private int m_PollTicks;
        private bool m_MovePending;           // 609: a Transform write was seen since the last build
        private int m_FramesSinceBuild;
        private string m_RebuildWhy;
        private bool m_SlowWarned;            // one warning per arming
        private bool m_RightDown;             // a right press over the world while armed, not released yet
        private UnityEngine.Vector2 m_RightDownAt;

        /// <summary>The armed state (the hub's mergeOverlay binding).</summary>
        internal bool Armed => m_Armed;

        /// <summary>Candidates of the last build: green (a tier fits) and gray (lot too small).</summary>
        internal int AllowedCount { get; private set; }
        internal int TooSmallCount { get; private set; }
        /// <summary>Hotels near a ski area that belong to one by their walk, blue.</summary>
        internal int HotelCount { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Hotels = World.GetOrCreateSystemManaged<SkiHotelSystem>();
            m_BuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            });
            Mod.Log.Info($"{nameof(SkiMergeOverlaySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Disabled = false;
            m_LoadPending = true;   // MergeRules.NextArmed: a load always disarms
            m_Request = -1;
            m_MergedPending = m_RebuildPending = m_MovePending = false;
            m_RebuildWhy = null;
            ClearList();
        }

        // Main-thread calls (the hub's trigger, SkiMergeSystem)

        /// <summary>The hub button: arm (true) or disarm (false), applied on the next frame.</summary>
        internal void RequestArmed(bool on) => m_Request = on ? 1 : 0;

        /// <summary>SkiMergeSystem after a merge: disarm.</summary>
        internal void OnMerged() => m_MergedPending = true;

        /// <summary>SkiMergeSystem after an unmerge: the building may be a candidate again.</summary>
        internal void RequestRebuild()
        {
            m_RebuildPending = true;
            m_RebuildWhy = "unmerged";
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiMergeOverlaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Game)
                    return;
                bool escape = m_Armed && EscapePressed();
                bool rightClick = m_Armed && RightClickInWorld();
                bool hasSign = ResortPresence.Signs > 0;
                bool was = m_Armed;
                m_Armed = MergeRules.NextArmed(m_Armed, m_Request, escape || rightClick, m_MergedPending, m_LoadPending, hasSign);
                if (!m_Armed)
                    m_RightDown = false;
                if (was != m_Armed || m_Request >= 0)
                    LogArmed(was, escape, rightClick, hasSign);
                m_Request = -1;
                m_MergedPending = m_LoadPending = false;
                if (!m_Armed)
                {
                    if (was)
                        ClearList();
                    return;
                }
                if (--m_PollTicks <= 0 || !was)
                {
                    m_PollTicks = CountPollFrames;
                    m_Count = m_BuildingQuery.CalculateEntityCount();
                }
                // 609: a moved building gets its new outline (only while armed: arming builds the list anyway)
                if (was && !m_MovePending && BuildingMoved())
                    m_MovePending = true;
                m_Hotels.Watch();
                m_FramesSinceBuild++;
                if (was && !m_RebuildPending && m_Hotels.BelongRevision != m_BuiltHotels && m_FramesSinceBuild >= HotelRebuildFrames)
                {
                    m_RebuildPending = true;
                    m_RebuildWhy = "hotels changed";
                }
                if (!m_RebuildPending && MergeRules.MoveRebuildDue(m_MovePending, m_FramesSinceBuild))
                {
                    m_RebuildPending = true;
                    m_RebuildWhy = "moved";
                }
                if (MergeRules.OverlayRebuild(m_Armed, !was, m_Attractiveness.SlopesideRevision, m_BuiltGeometry, m_Count, m_BuiltCount, m_RebuildPending))
                    Build(!was ? WhyArmed : m_RebuildPending ? m_RebuildWhy ?? "requested" : m_Attractiveness.SlopesideRevision != m_BuiltGeometry ? "areas changed" : "buildings changed");
                Draw();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Armed = false;
                ClearList();
                m_Error.Fail(nameof(SkiMergeOverlaySystem), " - the merge overlay is off until the next game load. Please report this " +
                                                            "stack", e);
            }
        }

        /// <summary>609: true when a Transform changed on a building chunk since this system's last update (chunk versions only, no entity scan).
        /// m_BuildingQuery is the only query with these components on purpose. GetEntityQuery returns the system's existing query for an
        /// identical description (SystemState.GetEntityQueryInternal in Unity.Entities.dll loops the system's EntityQueries and returns the first
        /// CompareQuery match), so a second query built from the same description is the SAME object. A filter set on it then filters the
        /// counting and scanning calls too (it made the scan report "0 building(s) scanned"). So the filter is set, read and reset in one call,
        /// the vanilla idiom (TerrainMaterialSystem.cs:1767-1769, 1.7.0f1).</summary>
        private bool BuildingMoved()
        {
            m_BuildingQuery.SetChangedVersionFilter(ComponentType.ReadOnly<Game.Objects.Transform>());
            bool moved = !m_BuildingQuery.IsEmpty;
            m_BuildingQuery.ResetFilter();
            return moved;
        }

        private static bool EscapePressed()
        {
            // The default tool overrides its cancel action with the right mouse button (DefaultToolSystem.cs:741), so the system reads Escape from
            // the keyboard. Escape also does its vanilla job (deselect, then the pause menu). A gamepad's B disarms the same way (buttonEast, its back button).
            // Vanilla's binding lives in the input asset, not the decompile.
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            var gamepad = UnityEngine.InputSystem.Gamepad.current;
            return (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) || (gamepad != null && gamepad.buttonEast.wasPressedThisFrame);
        }

        /// <summary>A right click in the world disarms, as it ends our tools. The overlay is no tool: the default tool runs and owns the
        /// right button (its cancel action, DefaultToolSystem.cs:743, 1.7.0f1), so the system reads the mouse like TrailStrokeToolSystem.Area does.
        /// The press must start over the world (InputManager.controlOverWorld: not on the hub or any panel), and the release must come within
        /// MergeRules.RightClickPixels of it. A right drag turns the camera and keeps the overlay.</summary>
        private bool RightClickInWorld()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null)
            {
                m_RightDown = false;
                return false;
            }
            if (mouse.rightButton.wasPressedThisFrame)
            {
                m_RightDown = Game.Input.InputManager.instance != null && Game.Input.InputManager.instance.controlOverWorld;
                m_RightDownAt = mouse.position.ReadValue();
                return false;
            }
            if (!m_RightDown || !mouse.rightButton.wasReleasedThisFrame)
                return false;
            m_RightDown = false;
            return MergeRules.RightClickDisarms(true, (mouse.position.ReadValue() - m_RightDownAt).magnitude);
        }

        private void LogArmed(bool was, bool escape, bool rightClick, bool hasSign)
        {
            if (m_Armed && !was)
                Mod.Log.Info("Merge [overlay] armed: green = can be used as a lodge, blue = a hotel that belongs to a ski area, gray = the lot is too small");
            else if (!m_Armed && was)
                Mod.Log.Info($"Merge [overlay] disarmed ({(m_LoadPending ? "load" : escape ? "Escape" : rightClick ? "right click" : m_MergedPending ? "merged" : !hasSign ? "no Welcome Sign" : "hub button")})");
            else if (m_Request == 1 && !m_Armed)
                Mod.Log.Info("Merge [overlay] not armed: the city has no Welcome Sign");
        }

        private void ClearList()
        {
            m_Candidates.Clear();
            AllowedCount = TooSmallCount = HotelCount = 0;
            m_BuiltGeometry = int.MinValue;
            m_BuiltCount = -1;
            m_PollTicks = 0;
        }

        /// <summary>The candidate list: every top-level building near a ski area (bounds first, then the slopeside rule), classified like the
        /// merge card does (SkiMergeSystem.ReadFacts, MergeRules.Classify / TintOf).</summary>
        private void Build(string reason)
        {
            var sw = Stopwatch.StartNew();
            m_RebuildPending = m_MovePending = false;
            m_RebuildWhy = null;
            m_FramesSinceBuild = 0;
            m_BuiltGeometry = m_Attractiveness.SlopesideRevision;
            m_BuiltCount = m_Count;
            m_Candidates.Clear();
            m_GrayNames.Clear();
            int allowed = 0, tooSmall = 0, near = 0, scanned = 0;
            int hotels = AddHotels();
            bool geometry = m_Attractiveness.TryGetSlopesideBounds(out float2 min, out float2 max);
            if (!geometry)
                m_Attractiveness.AskSlopesideForOverlay();   // published at once while paused (the watcher), else on the next tick
            if (geometry)
            {
                using (var entities = m_BuildingQuery.ToEntityArray(Allocator.Temp))
                using (var transforms = m_BuildingQuery.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
                {
                    scanned = entities.Length;
                    for (int i = 0; i < entities.Length; i++)
                    {
                        float2 xz = transforms[i].m_Position.xz;
                        if (math.any(xz < min) || math.any(xz > max) || !m_Attractiveness.WouldCountSlopeside(xz, out _))
                            continue;
                        near++;
                        Entity b = entities[i];
                        MergeRules.Facts facts = SkiMergeSystem.ReadFacts(EntityManager, m_PrefabCatalog, b, forTag: false);
                        MergeRules.Kind kind = MergeRules.Classify(facts, out MergeRules.Refusal refusal);
                        bool belongs = m_Hotels.TryGet(b, out SkiHotel hotel) && hotel.Sign != Entity.Null;
                        MergeRules.OverlayTint tint = MergeRules.TintOf(kind, refusal, EntityManager.HasComponent<SkiMergedLodge>(b), belongs);
                        if (tint == MergeRules.OverlayTint.None || tint == MergeRules.OverlayTint.Hotel ||   // the hotels: AddHotels
                            !EntityManager.TryGetComponent(b, out PrefabRef pr) || !EntityManager.TryGetComponent(pr.m_Prefab, out BuildingData data))
                            continue;
                        m_Candidates.Add(new Candidate { Building = b, Corners = BuildingUtils.CalculateCorners(transforms[i], data.m_LotSize), Tint = tint });
                        if (tint == MergeRules.OverlayTint.Allowed)
                            allowed++;
                        else
                        {
                            tooSmall++;
                            if (m_GrayNames.Count < MergeRules.GrayNamesLogged)   // prefab, entity, lot (cells wide x deep)
                                m_GrayNames.Add($"{m_Prefabs.GetPrefabName(pr.m_Prefab) ?? "?"} {b.Index}:{b.Version} ({data.m_LotSize.x}x{data.m_LotSize.y} cells)");
                        }
                    }
                }
            }
            bool counts = allowed != AllowedCount || hotels != HotelCount || tooSmall != TooSmallCount;
            AllowedCount = allowed;
            HotelCount = hotels;
            TooSmallCount = tooSmall;
            double ms = sw.Elapsed.TotalMilliseconds;
            bool armed = reason == WhyArmed, slow = ms > SlowBuildWarnMs && (armed || !m_SlowWarned);
            m_SlowWarned = slow || (m_SlowWarned && !armed);
            if (!armed && !counts && !slow)
                return;   // the same outlines again: no line
            var ci = CultureInfo.InvariantCulture;
            string line = $"Merge [cost] overlay ({reason}): {ms.ToString("F2", ci)} ms; {scanned} building(s) scanned, {near} near a ski area, " +
                          $"{allowed} green (can be a lodge), {hotels} blue (hotels of a ski area), {tooSmall} gray (lot too small)" + MergeRules.GrayNamesText(m_GrayNames, tooSmall) +
                          (geometry ? "" : $"; no slopeside geometry published yet (revision {m_Attractiveness.SlopesideRevision}, no ski area recompute since the load, or no lift station or run): asked for it, the list follows when it comes");
            if (slow)
                Mod.Log.Warn(line + $" - over {SlowBuildWarnMs.ToString("F0", ci)} ms");
            else
                Mod.Log.Info(line);
        }

        /// <summary>The hotels that belong to a ski area, wherever they stand. One that can be used as a lodge near a ski area is green instead.</summary>
        private int AddHotels()
        {
            m_BuiltHotels = m_Hotels.BelongRevision;
            int n = 0;
            for (int i = 0; i < m_Hotels.Hotels.Count; i++)
            {
                SkiHotel hotel = m_Hotels.Hotels[i];
                Entity b = hotel.Building;
                if (hotel.Sign == Entity.Null || !EntityManager.Exists(b) || !EntityManager.TryGetComponent(b, out Game.Objects.Transform transform) ||
                    !EntityManager.TryGetComponent(b, out PrefabRef pr) || !EntityManager.TryGetComponent(pr.m_Prefab, out BuildingData data))
                    continue;
                MergeRules.Kind kind = MergeRules.Classify(SkiMergeSystem.ReadFacts(EntityManager, m_PrefabCatalog, b, forTag: false), out MergeRules.Refusal refusal);
                if (!m_Attractiveness.WouldCountSlopeside(transform.m_Position.xz, out _))
                    kind = MergeRules.Kind.None;
                if (MergeRules.TintOf(kind, refusal, EntityManager.HasComponent<SkiMergedLodge>(b), true) != MergeRules.OverlayTint.Hotel)
                    continue;
                m_Candidates.Add(new Candidate { Building = b, Corners = BuildingUtils.CalculateCorners(transform, data.m_LotSize), Tint = MergeRules.OverlayTint.Hotel });
                n++;
            }
            return n;
        }

        private void Draw()
        {
            if (m_Candidates.Count == 0)
                return;
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);   // OverlayRenderSystem.cs:603-634
            deps.Complete();                                                               // main-thread write, no AddBufferWriter
            var flags = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            for (int i = 0; i < m_Candidates.Count; i++)
            {
                Candidate c = m_Candidates[i];
                UnityEngine.Color color = c.Tint == MergeRules.OverlayTint.Allowed ? s_Allowed : c.Tint == MergeRules.OverlayTint.Hotel ? s_Hotel : s_TooSmall;
                Quad3 q = c.Corners;
                buffer.DrawLine(color, color, 0f, flags, new Line3.Segment(q.a, q.b), LineWidthM, round);
                buffer.DrawLine(color, color, 0f, flags, new Line3.Segment(q.b, q.c), LineWidthM, round);
                buffer.DrawLine(color, color, 0f, flags, new Line3.Segment(q.c, q.d), LineWidthM, round);
                buffer.DrawLine(color, color, 0f, flags, new Line3.Segment(q.d, q.a), LineWidthM, round);
            }
        }
    }
}
