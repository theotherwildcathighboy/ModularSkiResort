// The spine trails' life cycle: create, delete, undo, money, the sign link, the load census.
// A trail is a prefab-less entity: SkiTrail (row 17) + SkiTrailPoint[] (row 18) + the reused shipped SkiRunBinding, SkiRunName and
// SkiRulesStamp (same layouts). Shape and money rules: TrailRules (pure, tests/TrailBatch + SaveBatch SL-TR).
// Requests come from the trail tool (TrailStrokeToolSystem, ToolUpdate) and the dev trigger (UIUpdate); this system applies them at
// PostTool BEFORE SubElementDeleteSystem (Mod.cs; load-bearing: a Deleted tag must stand before ModificationSystem, gate LATEDELETE, so
// SkiGladeCleanupSystem at Modification2 sees it the same frame; PostTool runs paused or not, ToolSystem.cs:251-257).
//   * Create: TrailRules.Refusal, the fee by plan area (TrailRules.Fee), PlayerMoney (refused when the city cannot pay), the entity, the
//     binding to the nearest Welcome Sign within the tether (SkiRunOwnershipSystem.TetherMeters; Null = a paid orphan, re-linked free by
//     the sweep below), a trail name of the shared pool (SkiRunNameRules.Pick, traits by the rating band), the rules stamp. The fee goes to
//     SkiTrail.m_Paid. SkiRunBinding.m_PaidAmount stays the bind fee: 0 for a drawn trail (FlagPaid: settled at draw), the old run's for a
//     converted one.
//   * Delete: riders first (ReleaseRidersOn, the skier custody seam and its removal policy), the refund of m_Paid, a snapshot for undo, then the
//     Deleted tag. NEVER DestroyEntity: the NameSystem drops a custom name only on Deleted (NameSystem.cs:176-197, 1.7.0f1); CleanUpSystem
//     destroys the entity at the end of the frame (PrepareCleanUpSystem.cs:21-51). Preflight TRAILDEL.
//   * Undo (this session, TrailRules.UndoDepth deep, cleared at load): one step per action; it books the step's money back, deletes what
//     the step created, restores what it changed in place and re-creates what it deleted (every saved field as it was, spares included).
//   * Edits (TrailSystem.Edit.cs): the handles' new shape, split at a node, join two chained trails, cut one section out, the kind and
//     feature flags. Section by section, like lifts: never a delete and redraw. Money through m_Paid; a geometry edit clears the pinned
//     band. Junctions are rebuilt from the end points (TrailEditRules.FindJunctions), never saved.
//   * Bowls (TrailSystem.Bowls.cs): a trail of kind TrailBowl that owns its coverage mask (SkiCoverageRow); create and brush edits.
//   * Trees (TrailSystem.Trees.cs, rule TrailTreeRules): a created trail (the stroke, the dev command) fells the trees inside its
//     ring as the planner's build does; a handle edit fells on the ground it gained; a glade trail keeps its trees. Bowls fell nothing.
//   * Sweep (every SweepFrames): a trail whose sign is Null or gone re-links free to the nearest sign in the tether (the 1.0.x paid-orphan
//     rule). A deleted sign takes its trails with it (SkiRunGateCascadeSystem calls ReleaseRidersOn, then tags them Deleted).
//   * Load: one census line (trails, points, paid, kinds, orphans, malformed buffers) and the 1.0.6 husk count (SkiRunBinding without Area
//     and without SkiTrail: a 1.1 trail that went through 1.0.6). Never deletes on an inferred event.
//   * Names: a typed rename and an undone delete's custom name are queued here and written at UIUpdate (TrailNameSystem): NameSystem's
//     SetCustomName makes an EndFrameBarrier command buffer, refused at PostTool ("Trying to create EntityCommandBuffer when it's not
//     allowed"), allowed at UIUpdate (SkiSignNameSystem's rule).
// Game mode only. An exception is caught per request and per pass: logged ("!!!" with the stack the first time, one line after that),
// the request is dropped and the system keeps running, so trails can still be built (an exception never switches the system off).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.City;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem : GameSystemBase
    {
        private const string Tag = "Trail";

        /// <summary>Frames between two sign sweeps.</summary>
        private const int SweepFrames = 256;

        /// <summary>One trail of the cache: the entity, its shape in meters and its component as read.</summary>
        public sealed class Entry
        {
            public Entity Entity;
            public SkiTrail Trail;
            public TrailShape Shape;
            public Entity Gate;
        }

        /// <summary>What a deleted trail was, for undo: every saved component as read (spare rule), its custom name and its refund.</summary>
        private sealed class Snapshot
        {
            public Entity Entity;
            public SkiTrail Trail;
            public SkiTrailPoint[] Points;
            public bool HasBinding, HasName, HasStamp, HasNumber;
            public SkiTrailNumber Number;   // the piste number, so an undone delete brings it back
            public bool HasSnowOrder;
            public bool HasLoad;
            public SkiTrailLoad Load;       // the snow in its start zone: an undone delete and a piece keep it
            public SkiSnowOrder SnowOrder;  // its place in the player's snowmaking order: an undone delete and a piece keep it
            public SkiRunBinding Binding;
            public SkiRunName Name;
            public SkiRulesStamp Stamp;
            public string CustomName;
            public int Refunded;
            public MaskRow[] Coverage;   // a bowl's SkiCoverageRow buffer as read; null for a corridor trail
            public bool HasHazard;       // the hazard state as read, carried by an undo's re-create and a piece
            public SkiTrailHazard Hazard;
            public uint Frame;           // when it was taken (an undo keeps a slide that came later)
            public SkiTrailFeature[] Features;   // the park features as read (null: no buffer)
            public TrailSnowPart Snow;   // made snow, wear, grooming, ice; taken for a delete, split, cut or join only
        }

        /// <summary>One undo step: what it created, changed in place and deleted, and the money it took (Charged: > 0 a cost, < 0 a
        /// refund). Undo books +Charged (TrailRules.UndoMoney: a cost comes back, a refund is charged back; refused, and kept on the
        /// stack, when the city cannot pay), then deletes what it created, restores what it changed and re-creates what it deleted (one step per create,
        /// delete, edit, split, join, cut or feature change).</summary>
        private sealed class UndoStep
        {
            public string What;
            public int Serial;   // PushUndo: steps in order over the session (UndoSerial, UndoTop)
            public bool ByTool;  // drawn or edited with the trail tool: only such a step goes with a right click
            public readonly List<Entity> Created = new List<Entity>();
            public readonly List<KeyValuePair<Entity, Snapshot>> Changed = new List<KeyValuePair<Entity, Snapshot>>();
            public readonly List<Snapshot> Deleted = new List<Snapshot>();
            public int Charged;
            public int CreatedFee;   // the part of Charged the created trail paid
            /// <summary>What each trail of Changed paid, in its order, when the step charged several (Charged is their sum and CreatedFee); else empty.</summary>
            public readonly List<int> Costs = new List<int>();
            /// <summary>Changed holds trails whose ends joined the created trail (TrailSystem.Joins.cs), not the trail a piece was cut from.</summary>
            public bool Joins;
            /// <summary>The ground a cat track's create or Connect wrote (TrailSystem.TrackEarth.cs): the undo takes it back too.</summary>
            public readonly List<GroundPatch> Ground = new List<GroundPatch>();
            /// <summary>The trees that fell for the step: the undo stands them up again (TrailSystem.Trees.cs).</summary>
            public readonly List<FelledTree> Felled = new List<FelledTree>();
        }

        private enum Op : byte { Create, Delete, Undo, Rename, Edit, Split, Join, Cut, Features, Bowl, BowlMask, Planned, Park, JoinEnds, CatTracks, SnowGuns, Ground, StandTrees, Regrade }

        private sealed class Request
        {
            public Op Op;
            public TrailShape Shape;
            public byte Kind;
            public int Flags;
            public int Mask;
            public int Index, Index2;
            public Entity Target, Other;
            public string Text;
            public string Source;
            public CoverageMask Coverage;   // Op.Bowl / Op.BowlMask (TrailSystem.Bowls.cs)
            public bool NoUndo;             // Op.Delete from the planner's batch Undo: no trail-tool undo step
            public bool ToolOnly;           // Op.Undo: only a step of the trail tool (its right click)
            public ParkAction Park;         // Op.Park (TrailSystem.Park.cs): the action, At / Lateral the place (m)
            public float At, Lateral;       // Op.Split with Index -1: the place on the trail (m)
            public List<EndJoin> Joins;     // Op.Create: the loose ends its preview joined (TrailSystem.Joins.cs)
            public List<Entity> Targets;    // Op.SnowGuns
            public List<FelledTree> Trees;  // Op.StandTrees
            public RegradeResult Regrade;   // Op.Regrade: the solved ground, Index = its price (TrailSystem.Regrade.cs)
            public List<TrackPiece> Tracks; // Op.CatTracks: the graded pieces in join order, Index = its sequence (TrailSystem.TrackEarth.cs)
        }

        private CitySystem m_City;
        private TimeSystem m_Time;
        private TerrainSystem m_Terrain;
        private NameSystem m_Names;
        private SkiRunOwnershipSystem m_Ownership;
        private EntityQuery m_Trails;
        private EntityQuery m_Husks;
        private EntityQuery m_Named;

        private readonly List<Request> m_Requests = new List<Request>();
        private readonly List<UndoStep> m_Undo = new List<UndoStep>();
        private readonly List<Entry> m_Cache = new List<Entry>();
        private readonly bool[] m_Used = new bool[SkiRunNameRules.Count];
        private int m_CacheVersion = -1;
        private bool m_Game, m_CensusDone;
        private int m_Errors;
        private readonly List<PendingName> m_PendingNames = new List<PendingName>();

        private struct PendingName
        {
            public Entity Trail;
            public string Name;
            public string Source;
        }
        private int m_Frames;

        /// <summary>Changes whenever a trail is created, deleted, re-linked or renamed (the tool's cache and the run consumers watch it).</summary>
        public int Version { get; private set; }

        /// <summary>The last result for the tool's notice line: a LocaleEN key SkiResort.Trail.* and its money value, and when (UnityEngine.Time.unscaledTime).</summary>
        public string NoticeKey { get; private set; }
        public int NoticeMoney { get; private set; }
        /// <summary>The ring band of a built or edited trail, Flat when the notice has none.</summary>
        public SlopeBand NoticeBand { get; private set; }
        /// <summary>The crux grade (a fraction) behind NoticeBand, NaN when unknown (the European class name needs it).</summary>
        public float NoticeGrade { get; private set; } = float.NaN;
        public float NoticeAt { get; private set; } = float.NegativeInfinity;

        /// <summary>Created / deleted / undone this load (the dev report).</summary>
        public int Created, DeletedCount, Undone;

        /// <summary>The last entity this system created (the dev trigger and bridge tests read it).</summary>
        public Entity LastCreated { get; private set; }

        public int UndoCount => m_Undo.Count;
        /// <summary>The serial of the last step pushed this session (0: none).</summary>
        public int UndoSerial { get; private set; }
        /// <summary>The serial of the step the next undo takes back (0: none).</summary>
        public int UndoTop => m_Undo.Count > 0 ? m_Undo[m_Undo.Count - 1].Serial : 0;
        /// <summary>UndoTop when the trail tool made that step, else 0: a change made in the hub is not taken back by a right click on the map.</summary>
        internal int UndoTopByTool => m_Undo.Count > 0 && m_Undo[m_Undo.Count - 1].ByTool ? UndoTop : 0;
        private bool m_ToolStep;   // the request being applied is the trail tool's (PushUndo)

        protected override void OnCreate()
        {
            base.OnCreate();
            TakeEditTypes();   // FIRSTSYNC: TrailSystem.Edit.cs
            TakeRoadsTypes();   // FIRSTSYNC: TrailSystem.Roads.cs
            TakeLandTypes();    // FIRSTSYNC: TrailSystem.Land.cs
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Names = World.GetOrCreateSystemManaged<NameSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Trails = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiTrail>(), ComponentType.ReadOnly<SkiTrailPoint>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_Husks = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunBinding>() },
                None = new[] { ComponentType.ReadOnly<Area>(), ComponentType.ReadOnly<SkiTrail>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_Named = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunName>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            Mod.Log.Info($"{nameof(TrailSystem)} created (spine trails: create, delete, undo, money, sign link)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Errors = 0;
            m_Requests.Clear();
            m_PendingNames.Clear();
            m_PlannedOut.Clear();   // a planner build never spans a load
            ForgetMajorRoads();      // The road cache is the city's (TrailSystem.Roads.cs)
            ForgetLand();            // so are the city limits (TrailSystem.Land.cs)
            m_Undo.Clear();   // undo never crosses a load
            PipeEarthOnLoad();      // pending beds never cross a load; the heightmap gate logs again (TrailSystem.PipeEarth.cs)
            TrackEarthOnLoad();     // the cat track grade gate logs again, no grade notice (TrailSystem.TrackEarth.cs)
            m_Cache.Clear();
            m_CacheVersion = -1;
            m_CensusDone = false;
            Created = DeletedCount = Undone = 0;
            LastCreated = Entity.Null;
            NoticeKey = null;
            m_Loads++;
            Version++;
        }

        // ------------------------------------------------------------------------------------------------------------ requests

        /// <summary>Queues a new trail (applied at the next PostTool). The trees inside it fall as in the planner's build (TrailTreeRules,
        /// TrailSystem.Trees.cs).</summary>
        public void RequestCreate(TrailShape shape, byte kind, int flags, string source)
        {
            m_Requests.Add(new Request { Op = Op.Create, Shape = shape, Kind = kind, Flags = flags, Source = source });
        }

        /// <summary>Queues the delete of one trail (refund of m_Paid; undoable).</summary>
        public void RequestDelete(Entity trail, string source)
        {
            m_Requests.Add(new Request { Op = Op.Delete, Target = trail, Source = source });
        }

        /// <summary>The Resort Planner's batch Undo. The trail is deleted and refunded (m_Paid) like any delete, but without a trail-tool
        /// undo step (the planner's Undo is the batch's undo; 170 steps would flood the tool's UndoDepth).</summary>
        public void RequestDeleteNoUndo(Entity trail, string source)
        {
            m_Requests.Add(new Request { Op = Op.Delete, Target = trail, Source = source, NoUndo = true });
        }

        /// <summary>Queues one undo step. Steps up to the serial <paramref name="floor"/> stay, and with <paramref name="toolOnly"/> a step made in
        /// the hub (both: the tool's right click).</summary>
        public void RequestUndo(string source, int floor = 0, bool toolOnly = false)
        {
            m_Requests.Add(new Request { Op = Op.Undo, Index = floor, ToolOnly = toolOnly, Source = source });
        }

        /// <summary>Queues a typed custom name (the vanilla NameSystem: it survives save, load and the entity remap).</summary>
        public void RequestRename(Entity trail, string name, string source)
        {
            m_Requests.Add(new Request { Op = Op.Rename, Target = trail, Text = name, Source = source });
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game)
                return;
            if (!m_CensusDone)
            {
                m_CensusDone = true;
                Guard("the load census", Census);
            }
            if (m_Requests.Count > 0)
            {
                Request[] reqs = m_Requests.ToArray();
                m_Requests.Clear();
                foreach (Request r in reqs)
                    Guard($"the {r.Op} request ({r.Source})", () => Apply(r));   // one failing request never drops the others
            }
            if (++m_Frames >= SweepFrames)
            {
                m_Frames = 0;
                Guard("the sign sweep", () =>
                {
                    SweepGates();
                    ResortPresence.SetTrails(Trails().Count);   // the resort bit counts trails (a trails-only resort is a resort)
                });
            }
        }

        /// <summary>Runs one step and catches what it throws: the first exception of a load is logged with its stack, later ones as one
        /// line each (the first 20, then every 100th). The step is lost; the system keeps running.</summary>
        private void Guard(string what, Action step)
        {
            try
            {
                step();
            }
            catch (Exception e)
            {
                m_Errors++;
                if (m_Errors == 1)
                    Mod.Log.Error($"!!! {nameof(TrailSystem)} EXCEPTION in {what}: that step is dropped, trails keep working (the saved " +
                                  $"trails are untouched). Please report this stack:\n{e}");
                else if (m_Errors <= 20 || m_Errors % 100 == 0)
                    Mod.Log.Error($"!!! {nameof(TrailSystem)} exception #{m_Errors} in {what}: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Names queued for TrailNameSystem (UIUpdate).</summary>
        internal int PendingNameCount => m_PendingNames.Count;

        /// <summary>WRITTEN AT UIUpdate (TrailNameSystem): every queued name through NameSystem.SetCustomName, where its EndFrameBarrier
        /// command buffer is allowed (SkiRunBindTriggerSystem.FlushPendingNames' rule). A trail gone meanwhile is skipped. One name that
        /// throws is logged and dropped; the rest are still written.</summary>
        internal void FlushPendingNames()
        {
            PendingName[] names = m_PendingNames.ToArray();
            m_PendingNames.Clear();
            foreach (PendingName n in names)
                Guard($"the name of {SkiLog.Ent(n.Trail)} ({n.Source})", () =>
                {
                    if (!IsLiveTrail(n.Trail))
                    {
                        Mod.Log.Info($"{Tag} [rename] {SkiLog.Ent(n.Trail)} is gone before its name \"{n.Name}\" was written: skipped ({n.Source})");
                        return;
                    }
                    m_Names.SetCustomName(n.Trail, n.Name ?? string.Empty);
                    Version++;
                    Mod.Log.Info($"{Tag} [rename] {SkiLog.Ent(n.Trail)} \"{n.Name}\" ({n.Source})");
                });
        }

        private void QueueName(Entity trail, string name, string source) =>
            m_PendingNames.Add(new PendingName { Trail = trail, Name = name, Source = source });

        /// <summary>The ops only the trail tool asks for. The others come from the hub, or from both (a delete, a park feature).</summary>
        private static bool IsToolOp(Op op) =>
            op == Op.Create || op == Op.Edit || op == Op.Split || op == Op.Join || op == Op.Cut || op == Op.Bowl || op == Op.BowlMask || op == Op.CatTracks ||
            op == Op.Regrade;

        private void Apply(Request r)
        {
            m_ToolStep = IsToolOp(r.Op);
            switch (r.Op)
            {
                case Op.Create:
                {
                    Entity made = Create(r.Shape, r.Kind, r.Flags, r.Source, true);
                    if (made != Entity.Null)
                        FellTreesIn(made, r.Shape, null, "create " + r.Source, m_Undo[m_Undo.Count - 1]);   // as the planner's build (TrailSystem.Trees.cs)
                    if (made != Entity.Null)
                    {
                        ClimbOnGround(r.Shape, r.Kind, ClimbHelpNow(), out GradeMsg climb);
                        SayClimb(TrackClimbRules.Built(climb));   // a stroke built on release shows its readout no longer
                    }
                    ApplyCreateJoins(made, r.Joins, r.Source);
                    break;
                }
                case Op.Delete:
                    Delete(r.Target, r.Source, !r.NoUndo);
                    break;
                case Op.Undo:
                    Undo(r.Index, r.ToolOnly, r.Source);
                    break;
                case Op.Rename:
                    if (IsLiveTrail(r.Target))
                        QueueName(r.Target, r.Text, r.Source);   // written at UIUpdate (header, Names)
                    break;
                case Op.Edit:
                    Edit(r.Target, r.Shape, r.Text, r.Source);
                    break;
                case Op.Split:
                    SplitAt(r.Target, r.Index, r.At, r.Source);
                    break;
                case Op.Join:
                    JoinTrails(r.Target, r.Other, r.Source);
                    break;
                case Op.Cut:
                    CutSection(r.Target, r.Index, r.Index2, r.Source);
                    break;
                case Op.Features:
                    SetFeatures(r.Target, r.Kind, r.Mask, r.Flags, r.Source);
                    break;
                case Op.Bowl:
                    CreateBowl(r.Coverage, r.Flags, r.Source);
                    break;
                case Op.BowlMask:
                    EditBowl(r.Target, r.Coverage, r.Text, r.Source);
                    break;
                case Op.Planned:
                    CreatePlanned(r);
                    break;
                case Op.Park:
                    ApplyPark(r);   // TrailSystem.Park.cs
                    break;
                case Op.JoinEnds:
                    JoinLooseEnds(r.Target, r.Source);   // TrailSystem.Joins.cs
                    break;
                case Op.SnowGuns:
                    AddSnowGuns(r.Targets, r.Source);   // TrailSystem.Edit.cs
                    break;
                case Op.Ground:
                    ApplyGround(r.Target, (TrailGround)r.Kind, r.Source);   // TrailSystem.Ground.cs
                    break;
                case Op.Regrade:
                    ApplyRegrade(r.Target, r.Regrade, r.Index, r.Source);   // TrailSystem.Regrade.cs
                    break;
                case Op.StandTrees:
                {
                    int stand = StandTreesUp(r.Trees);
                    Mod.Log.Info($"{Tag} [trees] {stand} of {r.Trees.Count} felled tree(s) stand again ({r.Source})");
                    break;
                }
                case Op.CatTracks:
                    ApplyCatTracks(r.Tracks, r.Index, r.Flags, r.Source);   // TrailSystem.TrackEarth.cs
                    break;
            }
        }

        // ------------------------------------------------------------------------------------------------------------ create

        private Entity Create(TrailShape shape, byte kind, int flags, string source, bool pushUndo)
        {
            // No new trail across a major road, none outside the city
            string refusal = TrailRules.Refusal(shape, MajorRoads(true)) ?? CityLand.Refusal(Land(), shape);
            if (refusal != null)
            {
                Notice(refusal, 0);
                Mod.Log.Info($"{Tag} [refused] {refusal}: {shape?.Count ?? 0} points, {(shape != null ? TrailRules.LengthM(shape) : 0f):F0} m ({source})");
                return Entity.Null;
            }
            float area = TrailRules.AreaM2(shape);
            int fee = TrailRules.Fee(kind, flags, area);
            if (fee < 0)
            {
                Notice("REFUSE_SHAPE", 0);
                Mod.Log.Warn($"{Tag} [refused] unknown kind {kind} ({source})");
                return Entity.Null;
            }
            if (!TryPay(fee, out long money))
            {
                Notice("REFUSE_MONEY", fee);
                Mod.Log.Info($"{Tag} [refused] the trail costs {fee}, the city has {money} ({source})");
                return Entity.Null;
            }
            TrailProfile profile = ProfileOf(shape);
            // The band of a new trail is the area rater's on its outline ring (the catalog's and the hub's), rated once per stroke
            // end; the steepest window stays the live readout while drawing. Without terrain heights the window band stands in.
            bool ringRated = RateRing(shape, out SlopeBand ringBand, out float ringGrade);
            TrailRules.RatingShown(profile, ringRated, ringBand, ringGrade, out SlopeBand band, out float bandGrade);   // the grade behind the band: the European class name
            int day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            Entity e = EntityManager.CreateEntity();
            EntityManager.AddComponentData(e, SkiTrail.New(kind, flags, TrailRules.DefaultStepCm, fee, day)); // SPARE-OK: a new trail entity
            DynamicBuffer<SkiTrailPoint> buf = EntityManager.AddBuffer<SkiTrailPoint>(e);
            buf.ResizeUninitialized(shape.Count);
            for (int i = 0; i < shape.Count; i++)
                buf[i] = SkiTrailPoint.New(TrailRules.ToCm(shape.Pos[i].x), TrailRules.ToCm(shape.Pos[i].y), TrailRules.ToCm(shape.Width[i]), shape.Flags[i]); // SPARE-OK: points of a new trail entity
            Entity gate = NearestGate(shape);
            byte bindFlags = (byte)(SkiRunBinding.FlagPaid | SkiRunBinding.FlagStepsKnown | TrailRules.PaidStepsOf(kind, flags));
            EntityManager.AddComponentData(e, new SkiRunBinding(gate, bindFlags, 0));
            EntityManager.AddComponentData(e, new SkiRulesStamp(SkiRulesLevel.Current));
            int nameIndex = PickName(shape, band, kind, out byte form);
            EntityManager.AddComponentData(e, new SkiRunName(nameIndex, form));
            if (pushUndo)
            {
                var step = new UndoStep { What = "create", Charged = TrailRules.ChargedForCost(fee), CreatedFee = TrailRules.ChargedForCost(fee) };
                step.Created.Add(e);
                PushUndo(step);
            }
            LastCreated = e;
            Created++;
            Version++;
            Notice("BUILT", fee, band, bandGrade);
            Mod.Log.Info($"{Tag} [create] {SkiLog.Ent(e)} kind {kind} flags 0x{flags:X}: {shape.Count} points, {profile.LengthM:F0} m, width " +
                         $"{profile.MinWidthM:F0}-{profile.MaxWidthM:F0} m, {area / 10000f:F2} ha, drop {profile.DropM:F0} m, steepest " +
                         $"{TrailRules.GradeWindowM:F0} m {profile.MaxGrade:P0} = {profile.Band} (window), rated {band} (ring); fee {fee} " +
                         $"(m_Paid), sign {SkiLog.Ent(gate)}, name {nameIndex}; day {day} ({source})");
            return e;
        }

        private int PickName(TrailShape shape, SlopeBand band, byte kind, out byte form)
        {
            Array.Clear(m_Used, 0, m_Used.Length);
            using (NativeArray<SkiRunName> names = m_Named.ToComponentDataArray<SkiRunName>(Allocator.Temp))
            {
                for (int i = 0; i < names.Length; i++)
                    if (names[i].m_Index >= 0 && names[i].m_Index < m_Used.Length)
                        m_Used[names[i].m_Index] = true;
            }
            byte traits = SkiRunNameRules.RunTraits(kind == TrailRules.TrailCatTrack, (int)band, false);
            uint seed = SkiRunNameRules.Seed(shape.Pos[0].x, shape.Pos[0].y);
            return SkiRunNameRules.Pick(m_Used, seed, traits, SkiRunNameRules.FormNone, out form);
        }

        // ------------------------------------------------------------------------------------------------------------ delete

        private bool Delete(Entity trail, string source, bool pushUndo)
        {
            if (!IsLiveTrail(trail))
            {
                Notice("NOTHING", 0);
                Mod.Log.Info($"{Tag} [delete] {SkiLog.Ent(trail)} is not a live trail ({source})");
                return false;
            }
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                var arr = one;
                arr[0] = trail;
                ReleaseRidersOn(arr, source);
            }
            Snapshot snap = Take(trail, pushUndo);   // without an undo step the snow is not needed
            snap.Refunded = TrailRules.Refund(snap.Trail.m_Paid);
            AddMoney(snap.Refunded);
            EntityManager.AddComponent<Deleted>(trail);
            if (pushUndo)
            {
                var step = new UndoStep { What = "delete", Charged = TrailRules.ChargedForRefund(snap.Refunded) };
                step.Deleted.Add(snap);
                KeepOwnTrees(trail, step.Felled);   // SkiGladeCleanupSystem deletes them with the trail, later this frame
                PushUndo(step);
            }
            DeletedCount++;
            Version++;
            Notice("DELETED", snap.Refunded);
            Mod.Log.Info($"{Tag} [delete] {SkiLog.Ent(trail)}: refunded {snap.Refunded} (m_Paid), {snap.Points.Length} points, name " +
                         $"{(snap.HasName ? snap.Name.m_Index : -1)}{(snap.CustomName != null ? " \"" + snap.CustomName + "\"" : "")} ({source})");
            return true;
        }

        /// <summary>The seam for riders on a trail (the skier carriers and their removal policy), called BEFORE the trails' Deleted tag (delete, Delete
        /// all, the sign cascade, Undo conversion, a cut or join). SkiCarrierSystem.NoteTrailsLeaving logs the skiers on them. A deleted
        /// trail's skiers move to the run they stand on, else into the bottom lift's line or home; a cut trail re-projects its skiers
        /// (SkiCustodyRules, SkiCarrier row, TrailEdit / HostRemoved). The carriers keep their riders: a trail's Deleted tag never touches a
        /// carrier.</summary>
        internal void ReleaseRidersOn(NativeArray<Entity> trails, string source)
        {
            World.GetExistingSystemManaged<SkiCarrierSystem>()?.NoteTrailsLeaving(trails, source);
        }

        /// <summary>Empties the undo stack (Delete all: an undo must not bring back what the button removed). Bumps Version: the caller
        /// tags trails Deleted in this frame.</summary>
        internal void ClearUndo(string source)
        {
            int n = m_Undo.Count;
            m_Undo.Clear();
            Version++;
            Mod.Log.Info($"{Tag} [undo] stack cleared, {n} step(s) dropped ({source})");
        }

        private TrailSnowSystem SnowSystem => World.GetExistingSystemManaged<TrailSnowSystem>();

        private Snapshot Take(Entity trail, bool keepSnow = false)
        {
            // Before SkiTrail is read: the write-through also sets its open bit
            TrailSnowPart snow = keepSnow ? SnowSystem?.SnowPartOf(trail) : null;
            var s = new Snapshot
            {
                Entity = trail,
                Trail = EntityManager.GetComponentData<SkiTrail>(trail),
                HasBinding = EntityManager.TryGetComponent(trail, out SkiRunBinding b),
                HasName = EntityManager.TryGetComponent(trail, out SkiRunName n),
                HasStamp = EntityManager.TryGetComponent(trail, out SkiRulesStamp st),
                HasNumber = EntityManager.TryGetComponent(trail, out SkiTrailNumber num),
                HasHazard = EntityManager.TryGetComponent(trail, out SkiTrailHazard hz),
                HasSnowOrder = EntityManager.TryGetComponent(trail, out SkiSnowOrder order),
                HasLoad = EntityManager.TryGetComponent(trail, out SkiTrailLoad load),
            };
            s.Snow = snow;
            s.Number = num;
            s.SnowOrder = order;
            s.Load = load;
            s.Hazard = hz;
            s.Frame = World.GetOrCreateSystemManaged<SimulationSystem>().frameIndex;
            s.Binding = b;
            s.Name = n;
            s.Stamp = st;
            DynamicBuffer<SkiTrailPoint> pts = EntityManager.GetBuffer<SkiTrailPoint>(trail, true);
            s.Points = new SkiTrailPoint[pts.Length];
            for (int i = 0; i < pts.Length; i++)
                s.Points[i] = pts[i];
            if (m_Names.TryGetCustomName(trail, out string custom))
                s.CustomName = custom;
            s.Coverage = TakeCoverage(trail);
            s.Features = EntityManager.HasBuffer<SkiTrailFeature>(trail) ? FeaturesOf(trail) : null;
            return s;
        }

        // ------------------------------------------------------------------------------------------------------------ undo

        private void Undo(int floor, bool toolOnly, string source)
        {
            while (m_Undo.Count > 0 && IsVoid(m_Undo[m_Undo.Count - 1]))
            {
                Mod.Log.Info($"{Tag} [undo] the {m_Undo[m_Undo.Count - 1].What} is dropped: its trail is gone ({source})");
                m_Undo.RemoveAt(m_Undo.Count - 1);
            }
            if (m_Undo.Count == 0 || UndoTop <= floor || (toolOnly && UndoTopByTool == 0))
            {
                Notice("UNDO_NONE", 0);
                Mod.Log.Info($"{Tag} [undo] nothing to undo ({source})");
                return;
            }
            UndoStep step = m_Undo[m_Undo.Count - 1];
            m_Undo.RemoveAt(m_Undo.Count - 1);
            int charged = TrailRules.LiveCharged(step.Charged, step.CreatedFee, LiveOf(step.Created) > 0, step.Costs, i => IsLiveTrail(step.Changed[i].Key));
            int back = TrailRules.UndoMoney(charged);   // > 0: the city gets it back; < 0: the undo charges it back
            if (back < 0 && !TryPay(-back, out long money))
            {
                m_Undo.Add(step);   // keep it: the player may undo once the money is there
                Notice("REFUSE_UNDO_MONEY", -back);
                Mod.Log.Info($"{Tag} [undo] refused: undoing the {step.What} charges back {-back}, the city has {money} ({source})");
                return;
            }
            if (!TakeGroundBack(step, source))
            {
                if (back < 0)
                    AddMoney(-back);
                m_Undo.Add(step);   // keep it: the trail and its ground come back together or not at all
                return;
            }
            if (back > 0)
                AddMoney(back);
            Entity keeper = step.Changed.Count > 0 && !step.Joins ? step.Changed[0].Key : Entity.Null;
            SlideCarry carry = TakeSlideCarry(step, keeper);   // read before the pieces go and the kept trail changes shape
            uint frame = World.GetOrCreateSystemManaged<SimulationSystem>().frameIndex;
            TrailSnowPart[] today = TodaySnowOf(step, keeper, frame);
            bool snowKept = false;
            // 1. What the step created goes (its glade trees back to the trail it was cut from first: the cleanup deletes a deleted trail's trees)
            int removed = 0;
            foreach (Entity c in step.Created)
            {
                if (!IsLiveTrail(c))
                    continue;
                if (keeper != Entity.Null && IsLiveTrail(keeper))
                    MoveTrees(c, keeper, null, null);
                ReleaseOne(c, "undo of a " + step.What);
                EntityManager.AddComponent<Deleted>(c);
                removed++;
            }
            // 2. What it changed comes back in place (every saved field as it was, spares included)
            foreach (KeyValuePair<Entity, Snapshot> ch in step.Changed)
                if (IsLiveTrail(ch.Key))
                {
                    Restore(ch.Key, ch.Value, TrailRules.SnowComesBack(frame, ch.Value.Frame));
                    snowKept |= !TrailRules.SnowComesBack(frame, ch.Value.Frame);
                }
            CarryToKept(carry);
            // 3. What it deleted is re-created (a new entity: later steps of the stack follow it)
            int recreated = 0;
            Entity again = Entity.Null;
            foreach (Snapshot s in step.Deleted)
            {
                Entity old = s.Entity;
                Entity e = again = Recreate(s, TrailRules.SnowComesBack(frame, s.Frame));
                snowKept |= !TrailRules.SnowComesBack(frame, s.Frame);
                CarryToRecreated(carry, e, s);
                Remap(old, e);
                Follow(step.Felled, old, e);
                if (keeper != Entity.Null && IsLiveTrail(keeper))
                    MoveTrees(keeper, e, RunSourceRules.TrailRing(ShapeOf(s.Points)), RunSourceRules.TrailRing(ShapeOf(keeper)));
                recreated++;
            }
            LayToday(today, keeper, again);
            Undone++;
            Version++;
            int trees = StandTreesUp(step.Felled);   // after Version: the trails that stand now keep their ground (TrailSystem.Trees.cs)
            Notice(back < 0 ? "UNDONE" : back > 0 ? "UNDONE_REFUND" : "UNDONE_FREE", math.abs(back));
            Mod.Log.Info($"{Tag} [undo] the {step.What}: {removed} removed, {step.Changed.Count} restored, {recreated} re-created, " +
                         $"{trees} of {step.Felled.Count} felled tree(s) stand again{(snowKept ? ", the snow of today stays" : "")}, money {(back >= 0 ? "+" : "")}{back} ({source})");
        }

        private bool IsVoid(UndoStep step)
        {
            int live = 0;
            foreach (KeyValuePair<Entity, Snapshot> ch in step.Changed)
                if (IsLiveTrail(ch.Key))
                    live++;
            return TrailRules.UndoIsVoid(step.Joins, step.Created.Count, LiveOf(step.Created), step.Changed.Count, live);
        }

        private int LiveOf(List<Entity> trails)
        {
            int live = 0;
            foreach (Entity e in trails)
                if (IsLiveTrail(e))
                    live++;
            return live;
        }

        /// <summary>For the undo of an older split, cut or join (TrailRules.SnowComesBack): the snow that lies now on the kept trail and on its piece,
        /// read before either changes. Null: the step's own snow comes back, or the trail kept its place.</summary>
        private TrailSnowPart[] TodaySnowOf(UndoStep step, Entity keeper, uint frame)
        {
            if (keeper == Entity.Null || !IsLiveTrail(keeper) || step.Created.Count + step.Deleted.Count == 0 ||
                TrailRules.SnowComesBack(frame, step.Changed[0].Value.Frame))
                return null;
            var parts = new List<TrailSnowPart> { SnowSystem?.SnowPartOf(keeper) };
            foreach (Entity c in step.Created)
                if (IsLiveTrail(c))
                    parts.Add(SnowSystem?.SnowPartOf(c));
            return parts.ToArray();
        }

        /// <summary>That snow by place on the kept trail as it is again, and after a join on the trail below it that came back.</summary>
        private void LayToday(TrailSnowPart[] today, Entity keeper, Entity again)
        {
            if (today == null)
                return;
            float own = TrailRules.LengthM(ShapeOf(keeper)), all = own + (again != Entity.Null ? TrailRules.LengthM(ShapeOf(again)) : 0f);
            today = TrailSnowRules.Fit(today, all);
            if (today == null)
                return;
            SnowSystem?.Relay(keeper, 0f, own, today);
            if (again != Entity.Null)
                SnowSystem?.Relay(again, own, all, today);
        }

        /// <summary>A deleted trail from its snapshot: every saved field as it was, the sign re-linked when it is gone, a name pick when the
        /// index was taken meanwhile, the custom name. No money (the undo step books it). <paramref name="snowBack"/>: with its snow, else as a new
        /// trail (the natural snow of today).</summary>
        private Entity Recreate(Snapshot s, bool snowBack)
        {
            Entity e = EntityManager.CreateEntity();
            bool bare = !snowBack && s.Snow?.Snow != null;
            EntityManager.AddComponentData(e, bare ? s.Trail.WithFlags(TrailRules.FlagOpen, 0) : s.Trail);   // the whole saved value as it was (spares and unknown bits included)
            DynamicBuffer<SkiTrailPoint> buf = EntityManager.AddBuffer<SkiTrailPoint>(e);
            buf.ResizeUninitialized(s.Points.Length);
            for (int i = 0; i < s.Points.Length; i++)
                buf[i] = s.Points[i];
            PutCoverage(e, s.Coverage);
            if (s.Features != null)
                WriteFeatures(e, s.Features.Length > 0 ? s.Features : null);   // an empty buffer stays a buffer (AddBuffer below)
            if (s.Features != null && !EntityManager.HasBuffer<SkiTrailFeature>(e))
                EntityManager.AddBuffer<SkiTrailFeature>(e);
            if (s.HasBinding)
            {
                SkiRunBinding b = s.Binding;
                if (!m_Ownership.IsLiveGate(b.m_Gate))
                    b.m_Gate = NearestGate(ShapeOf(s.Points));
                EntityManager.AddComponentData(e, b);
            }
            if (s.HasStamp)
                EntityManager.AddComponentData(e, s.Stamp);
            if (s.Snow != null && snowBack)
                SnowSystem?.Relay(e, 0f, s.Snow.LengthM, s.Snow);   // snow does not melt while deleted; stamps age by frame
            if (s.HasNumber)
                EntityManager.AddComponentData(e, s.Number);   // the number as it was (TrailNumberSystem renumbers it if it is taken)
            if (s.HasSnowOrder)
                EntityManager.AddComponentData(e, s.SnowOrder);
            if (s.HasLoad)
                EntityManager.AddComponentData(e, s.Load);
            if (s.HasHazard)
            {
                EntityManager.AddComponentData(e, s.Hazard);   // as read; an undo never re-arms a trail at danger 0
                SkiHazardSystem.Current?.RefreshReason(e);
            }
            if (s.HasName)
            {
                SkiRunName n = s.Name;
                if (n.m_Index >= 0 && NameInUse(n.m_Index))
                    n.m_Index = PickName(ShapeOf(s.Points), SlopeBand.Blue, s.Trail.m_Kind, out n.m_Form);   // taken meanwhile: a new pick
                EntityManager.AddComponentData(e, n);
            }
            if (!string.IsNullOrEmpty(s.CustomName))
                QueueName(e, s.CustomName, "undo");   // written at UIUpdate (header, Names)
            LastCreated = e;
            Mod.Log.Info($"{Tag} [undo] re-created {SkiLog.Ent(e)} (was {SkiLog.Ent(s.Entity)}) from its snapshot: {s.Points.Length} points");
            return e;
        }

        /// <summary>A changed trail back as its snapshot (SkiTrail, the points, the binding with today's gate). In place: same entity.
        /// <paramref name="snowBack"/>: with the snow the step kept, else today's snow and its open state stay (TrailSnowSystem fits it to the shape).</summary>
        private void Restore(Entity e, Snapshot s, bool snowBack)
        {
            snowBack &= s.Snow?.Snow != null;
            int open = EntityManager.GetComponentData<SkiTrail>(e).m_Flags;
            EntityManager.SetComponentData(e, snowBack ? s.Trail : s.Trail.WithFlags(TrailRules.FlagOpen, open));
            DynamicBuffer<SkiTrailPoint> buf = EntityManager.GetBuffer<SkiTrailPoint>(e);
            buf.ResizeUninitialized(s.Points.Length);
            for (int i = 0; i < s.Points.Length; i++)
                buf[i] = s.Points[i];
            PutCoverage(e, s.Coverage);
            if (s.Features != null)
            {
                WriteFeatures(e, s.Features);   // the park features as they were
                if (!EntityManager.HasBuffer<SkiTrailFeature>(e))
                    EntityManager.AddBuffer<SkiTrailFeature>(e);
            }
            else if (EntityManager.HasBuffer<SkiTrailFeature>(e))
                EntityManager.RemoveComponent<SkiTrailFeature>(e);   // it had none: the save stays as it was
            if (s.HasBinding && EntityManager.TryGetComponent(e, out SkiRunBinding now))
            {
                SkiRunBinding b = s.Binding;
                b.m_Gate = now.m_Gate;   // the sign link is the sweep's, not the snapshot's
                EntityManager.SetComponentData(e, b);
            }
            if (snowBack)
                SnowSystem?.Relay(e, 0f, s.Snow.LengthM, s.Snow);   // a split, cut or join: the snow as it lay before
            RestoreDebris(e, s);
        }

        /// <summary>An undone edit gives the entity its snapshot's debris back exactly (a split's clip,
        /// a join's merge, a reshape's clip are undone), unless a slide hit the trail after the snapshot (TrailHazardEditRules.Restored).
        /// Every other hazard field stays live. The reason follows at once (SkiHazardSystem.RefreshReason).</summary>
        private void RestoreDebris(Entity e, Snapshot s)
        {
            if (!s.HasHazard || !EntityManager.TryGetComponent(e, out SkiTrailHazard now))
                return;
            SkiHazardSystem hazards = SkiHazardSystem.Current;
            uint frame = World.GetOrCreateSystemManaged<SimulationSystem>().frameIndex;
            SkiTrailHazard r = TrailHazardEditRules.Restored(now, s.Hazard, hazards != null && hazards.SlidSince(e, s.Frame), frame);
            EntityManager.SetComponentData(e, r);
            hazards?.RefreshReason(e);
        }

        /// <summary>A slide that hit the kept trail or a piece of an undo step after its snapshot. Read before the
        /// undo deletes the pieces and gives the kept trail its old shape.</summary>
        private sealed class SlideCarry
        {
            public Entity Kept;
            public Snapshot Snap;
            public bool KeptSlid;
            public SkiTrailHazard KeptNow;
            public TrailShape KeptShape;
            public SkiTrailHazard[] Parts;
            public int[] PartOffsetCm;
        }

        private SlideCarry TakeSlideCarry(UndoStep step, Entity keeper)
        {
            SkiHazardSystem hazards = SkiHazardSystem.Current;
            if (hazards == null || keeper == Entity.Null || !IsLiveTrail(keeper) || !step.Changed[0].Value.HasHazard ||
                !EntityManager.TryGetComponent(keeper, out SkiTrailHazard keptNow))
                return null;
            Snapshot snap = step.Changed[0].Value;
            bool keptSlid = hazards.SlidSince(keeper, snap.Frame), any = keptSlid;
            foreach (Entity c in step.Created)
                any |= IsLiveTrail(c) && hazards.SlidSince(c, snap.Frame);
            if (!any)
                return null;
            TrailShape snapShape = ShapeOf(snap.Points), keptShape = ShapeOf(keeper);
            var parts = new List<SkiTrailHazard> { keptNow };
            var offs = new List<int> { TrailHazardEditRules.OffsetOfCm(snapShape, keptShape.Pos[0]) };
            foreach (Entity c in step.Created)
            {
                if (!IsLiveTrail(c) || !EntityManager.TryGetComponent(c, out SkiTrailHazard ch))
                    continue;
                parts.Add(ch);
                offs.Add(TrailHazardEditRules.OffsetOfCm(snapShape, ShapeOf(c).Pos[0]));
            }
            return new SlideCarry
            {
                Kept = keeper, Snap = snap, KeptSlid = keptSlid, KeptNow = keptNow, KeptShape = keptShape,
                Parts = parts.ToArray(), PartOffsetCm = offs.ToArray(),
            };
        }

        /// <summary>The kept trail, back in its old shape: the snapshot's debris united with every part's (TrailHazardEditRules.UndoneWhole).</summary>
        private void CarryToKept(SlideCarry carry)
        {
            if (carry == null || !IsLiveTrail(carry.Kept) || !EntityManager.TryGetComponent(carry.Kept, out SkiTrailHazard now))
                return;
            uint frame = World.GetOrCreateSystemManaged<SimulationSystem>().frameIndex;
            SkiTrailHazard r = TrailHazardEditRules.UndoneWhole(now, carry.Snap.Hazard, frame,
                TrailHazardEditRules.LengthCm(ShapeOf(carry.Snap.Points)), carry.Parts, carry.PartOffsetCm);
            EntityManager.SetComponentData(carry.Kept, r);
            SkiHazardSystem.Current?.RefreshReason(carry.Kept);
            Mod.Log.Info($"{Tag} [undo] {SkiLog.Ent(carry.Kept)}: a slide came after the edit; its debris stays on the restored trail " +
                         $"({(TrailHazardEditRules.Lies(r, frame) ? $"{r.m_DebrisFromCm / 100.0:F0}-{r.m_DebrisToCm / 100.0:F0} m" : "none left")})");
        }

        /// <summary>A join's re-created lower trail: the joined trail's debris that falls on it (TrailHazardEditRules.UndonePiece).</summary>
        private void CarryToRecreated(SlideCarry carry, Entity e, Snapshot s)
        {
            if (carry == null || !carry.KeptSlid || !s.HasHazard || !EntityManager.TryGetComponent(e, out SkiTrailHazard hz))
                return;
            TrailShape shape = ShapeOf(s.Points);
            if (shape.Count < 2)
                return;
            uint frame = World.GetOrCreateSystemManaged<SimulationSystem>().frameIndex;
            SkiTrailHazard r = TrailHazardEditRules.UndonePiece(hz, carry.KeptNow, TrailHazardEditRules.OffsetOfCm(carry.KeptShape, shape.Pos[0]),
                TrailHazardEditRules.LengthCm(shape), frame);
            EntityManager.SetComponentData(e, r);
            SkiHazardSystem.Current?.RefreshReason(e);
        }

        /// <summary>Older undo steps that name <paramref name="from"/> follow its re-created entity, their felled glade trees too.</summary>
        private void Remap(Entity from, Entity to)
        {
            if (from == Entity.Null)
                return;
            foreach (UndoStep st in m_Undo)
            {
                for (int i = 0; i < st.Created.Count; i++)
                    if (st.Created[i] == from)
                        st.Created[i] = to;
                for (int i = 0; i < st.Changed.Count; i++)
                    if (st.Changed[i].Key == from)
                        st.Changed[i] = new KeyValuePair<Entity, Snapshot>(to, st.Changed[i].Value);
                Follow(st.Felled, from, to);
            }
        }

        private void PushUndo(UndoStep step)
        {
            step.Serial = ++UndoSerial;
            step.ByTool = m_ToolStep;
            m_Undo.Add(step);
            if (m_Undo.Count > TrailRules.UndoDepth)
                m_Undo.RemoveAt(0);
        }

        private bool NameInUse(int index)
        {
            using (NativeArray<SkiRunName> names = m_Named.ToComponentDataArray<SkiRunName>(Allocator.Temp))
            {
                for (int i = 0; i < names.Length; i++)
                    if (names[i].m_Index == index)
                        return true;
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------------------------ money

        private long Money()
        {
            Entity city = m_City.City;
            return city != Entity.Null && EntityManager.TryGetComponent(city, out PlayerMoney pm) ? pm.money : long.MaxValue;
        }

        /// <summary>Charges <paramref name="cost"/> when the city can pay it (PlayerMoney.money; unlimited reads kMaxMoney). A city without
        /// PlayerMoney builds free (warned in the log, the ownership system's rule).</summary>
        private bool TryPay(int cost, out long money)
        {
            money = Money();
            if (!TrailRules.CanPay(money, cost))
                return false;
            AddMoney(-cost);
            return true;
        }

        private void AddMoney(int amount)
        {
            if (amount == 0)
                return;
            Entity city = m_City.City;
            if (city == Entity.Null || !EntityManager.TryGetComponent(city, out PlayerMoney pm))
            {
                Mod.Log.Warn($"{Tag}: the City entity has no PlayerMoney; {amount} not booked");
                return;
            }
            pm.Add(amount);
            EntityManager.SetComponentData(city, pm);
        }

        // ------------------------------------------------------------------------------------------------------------ signs

        internal static bool TryMiddle(TrailShape shape, out float2 mid)
        {
            mid = default;
            if (shape == null || shape.Count < 2)
                return false;
            float[] arc = TrailRules.Arc(shape.Pos);
            mid = TrailRules.PointAt(shape.Pos, arc, arc[arc.Length - 1] * 0.5f);
            return true;
        }

        private Entity NearestGate(TrailShape shape)
        {
            return TryMiddle(shape, out float2 mid) && m_Ownership.TryNearestGateEntity(mid, out Entity gate, out float d) && d <= SkiRunOwnershipSystem.TetherMeters ? gate : Entity.Null;
        }

        private void SweepGates()
        {
            if (m_Trails.IsEmptyIgnoreFilter || !m_Ownership.PrefabSetsReady)
                return;
            int relinked = 0;
            using (NativeArray<Entity> es = m_Trails.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    if (!EntityManager.TryGetComponent(es[i], out SkiRunBinding b) || m_Ownership.IsLiveGate(b.m_Gate))
                        continue;
                    Entity gate = NearestGate(ShapeOf(es[i]));
                    if (gate == Entity.Null || gate == b.m_Gate)
                        continue;
                    b.m_Gate = gate;   // spare rule: the binding as read, only the gate changed
                    EntityManager.SetComponentData(es[i], b);
                    relinked++;
                }
            }
            if (relinked > 0)
            {
                Version++;
                Mod.Log.Info($"{Tag} [relink] {relinked} trail(s) without a live sign linked free to the nearest sign in the tether");
            }
        }

        // ------------------------------------------------------------------------------------------------------------ census

        private void Census()
        {
            int trails = 0, points = 0, orphans = 0, malformed = 0, parks = 0, features = 0;
            long paid = 0;
            var kinds = new int[5];
            string bowls;
            using (NativeArray<Entity> es = m_Trails.ToEntityArray(Allocator.Temp))
            {
                trails = es.Length;
                bowls = BowlCensus(es.ToArray());
                for (int i = 0; i < es.Length; i++)
                {
                    SkiTrail t = EntityManager.GetComponentData<SkiTrail>(es[i]);
                    int n = EntityManager.GetBuffer<SkiTrailPoint>(es[i], true).Length;
                    points += n;
                    paid += t.m_Paid;
                    kinds[t.m_Kind < kinds.Length ? t.m_Kind : 0]++;
                    if ((t.m_Flags & TrailRules.FlagPark) != 0)
                        parks++;
                    if (EntityManager.HasBuffer<SkiTrailFeature>(es[i]))
                        features += EntityManager.GetBuffer<SkiTrailFeature>(es[i], true).Length;
                    if (n < 2)
                        malformed++;
                    if (!EntityManager.TryGetComponent(es[i], out SkiRunBinding b) || !m_Ownership.IsLiveGate(b.m_Gate))
                        orphans++;
                }
            }
            int husks = m_Husks.CalculateEntityCount();
            IReadOnlyList<TrailJunction> js = Junctions();
            Mod.Log.Info($"{Tag} [census] load: {trails} trail(s), {points} points, paid {paid}; {js.Count} junction(s) at " +
                         $"{JunctionPointCount} point(s) (rebuilt from the end points, never saved); kinds groomed {kinds[1]}, natural {kinds[2]}, " +
                         $"cat track {kinds[3]}, bowl {kinds[4]}, unknown {kinds[0]}; {orphans} without a live sign (re-linked by the sweep), " +
                         $"{malformed} with under 2 points (kept, never deleted on load), {husks} husk(s) with SkiRunBinding and neither Area " +
                         $"nor SkiTrail (a 1.1 trail through 1.0.6; the trail conversion removes them); {parks} terrain park(s), {features} park feature(s){bowls}");
        }

        // ------------------------------------------------------------------------------------------------------------ reads

        internal bool IsLiveTrail(Entity e) =>
            e != Entity.Null && EntityManager.Exists(e) && EntityManager.HasComponent<SkiTrail>(e) && EntityManager.HasBuffer<SkiTrailPoint>(e) &&
            !EntityManager.HasComponent<Deleted>(e);

        /// <summary>Every live trail with its shape, rebuilt when Version changed (main thread).</summary>
        public IReadOnlyList<Entry> Trails()
        {
            if (m_CacheVersion == Version)
                return m_Cache;
            m_Cache.Clear();
            m_CacheVersion = Version;
            if (m_Trails.IsEmptyIgnoreFilter)
                return m_Cache;
            using (NativeArray<Entity> es = m_Trails.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    TrailShape shape = ShapeOf(es[i]);
                    if (shape.Count < 2)
                        continue;
                    m_Cache.Add(new Entry
                    {
                        Entity = es[i],
                        Trail = EntityManager.GetComponentData<SkiTrail>(es[i]),
                        Shape = shape,
                        Gate = EntityManager.TryGetComponent(es[i], out SkiRunBinding b) ? b.m_Gate : Entity.Null,
                    });
                }
            }
            return m_Cache;
        }

        /// <summary>A trail's shape in meters from its point buffer.</summary>
        internal TrailShape ShapeOf(Entity trail) => ShapeOf(EntityManager.GetBuffer<SkiTrailPoint>(trail, true));

        internal static TrailShape ShapeOf(DynamicBuffer<SkiTrailPoint> pts)
        {
            var s = new TrailShape(pts.Length);
            for (int i = 0; i < pts.Length; i++)
            {
                s.Pos[i] = new float2(TrailRules.FromCm(pts[i].m_X), TrailRules.FromCm(pts[i].m_Z));
                s.Width[i] = TrailRules.FromCm(pts[i].m_Width);
                s.Flags[i] = pts[i].m_Flags;
            }
            return s;
        }

        private static TrailShape ShapeOf(SkiTrailPoint[] pts)
        {
            var s = new TrailShape(pts.Length);
            for (int i = 0; i < pts.Length; i++)
            {
                s.Pos[i] = new float2(TrailRules.FromCm(pts[i].m_X), TrailRules.FromCm(pts[i].m_Z));
                s.Width[i] = TrailRules.FromCm(pts[i].m_Width);
                s.Flags[i] = pts[i].m_Flags;
            }
            return s;
        }

        /// <summary>The profile on today's terrain. <paramref name="waitForPending"/> false: the CPU heights as they stand, the read every
        /// vanilla simulation job makes (no wait for a pending GPU readback and the jobs that read the heights; SkiHazardSystem).</summary>
        internal TrailProfile ProfileOf(TrailShape shape, bool waitForPending = true)
        {
            TerrainHeightData hd = m_Terrain.GetHeightData(waitForPending);
            if (!hd.isCreated)
                return TrailRules.Profile(shape, null);
            return TrailRules.Profile(shape, p =>
            {
                TerrainHeightData h = hd;
                return TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y));
            });
        }

        /// <summary>The terrain height at each plan point (0 without height data: the catalog re-rates on its terrain epoch). Null for null.
        /// <paramref name="waitForPending"/>: as in ProfileOf.</summary>
        internal float[] HeightsAt(float2[] pts, bool waitForPending = true)
        {
            if (pts == null)
                return null;
            var y = new float[pts.Length];
            TerrainHeightData hd = m_Terrain.GetHeightData(waitForPending);
            if (!hd.isCreated)
                return y;
            for (int i = 0; i < pts.Length; i++)
                y[i] = TerrainUtils.SampleHeight(ref hd, new float3(pts[i].x, 0f, pts[i].y));
            return y;
        }

        /// <summary>The ground was changed and the CPU heights may still be the old ones: TerrainKey moves on soon.</summary>
        internal bool TerrainKeyPending => World.GetExistingSystemManaged<SkiRunCatalogSystem>()?.TerrainEpochPending ?? false;

        /// <summary>The terrain key of the trail views (TrailRunSource's TrailGeomCache): it moves with each load, with the catalog's
        /// terrain epoch (after the player leaves a terrain tool or grades a cat track) and when the height data comes up. A value of
        /// one load and epoch means the same ground, except for a terraform outside those tools (a building's lot).</summary>
        internal int TerrainKey
        {
            get
            {
                if (m_Catalog == null)
                    m_Catalog = World.GetExistingSystemManaged<SkiRunCatalogSystem>();
                int epoch = m_Catalog != null ? m_Catalog.TerrainEpoch : 0;
                bool ready = m_Terrain.GetHeightData(false).isCreated;
                unchecked { return ((m_Loads * 397) ^ epoch) * 2 + (ready ? 1 : 0); }
            }
        }
        private SkiRunCatalogSystem m_Catalog;
        private int m_Loads;

        /// <summary>The ownership bound test (a live sign in SkiRunBinding.m_Gate).</summary>
        internal bool IsBound(Entity trail) => m_Ownership.IsBound(trail);

        /// <summary>The trails as runs (the run seam), one instance per system.</summary>
        public TrailRunSource RunSource => m_RunSource ?? (m_RunSource = new TrailRunSource(this));
        private TrailRunSource m_RunSource;

        /// <summary>Is this old run area invisible to the run consumers (RunSourceRules.Shadowed): it carries SkiConverted (saved) or it
        /// is the m_Source of a live trail. Never Game.Tools.Hidden: vanilla tools add and strip that tag on any hover (GenerateAreasSystem.cs:176-178,
        /// ToolClearSystem.cs:93-106). Main thread.</summary>
        internal bool IsShadowedArea(Entity area) =>
            area != Entity.Null && RunSourceRules.Shadowed(EntityManager.HasComponent<SkiConverted>(area), RunSource.IsSourceOfLiveTrail(area));

        /// <summary>Another system tagged trails Deleted (the gate cascade): the caches and the run consumers rebuild.</summary>
        internal void NoteDeletedElsewhere(int count, string source)
        {
            if (count <= 0)
                return;
            DeletedCount += count;
            Version++;
            Mod.Log.Info($"{Tag} [delete] {count} trail(s) deleted by {source} (no refund, no undo)");
        }

        /// <summary>The money the city has now (long.MaxValue without a city or PlayerMoney): the tool's cost color.</summary>
        internal long CityMoney => Money();

        private void Notice(string key, int money, SlopeBand band = SlopeBand.Flat, float grade = float.NaN)
        {
            if (m_QuietNotices)
                return;   // a planner build sets no trail-tool notice per trail (the planner says what it built)
            NoticeKey = key;
            NoticeMoney = money;
            NoticeBand = band;
            NoticeGrade = grade;
            NoticeAt = UnityEngine.Time.unscaledTime;
        }

    }
}
