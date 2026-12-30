// The pure prefab catalog: every prefab name that the lift, station, lodge, sign and hub-build code resolves has ONE home here, with its
// numbers (5 lift types, 10 stations, the lodge ladder, school, patrol huts, sign, runs). The catalog also holds the ONE build-item table
// the hub mirrors.
// Pure file (System, System.Collections.Generic, Unity.Mathematics, RunKind). It is linked into tests/LiftBatch and tests/ResortBatch. The
// pure rule files ALIAS its consts (compile-time only: Burst). The static constructor never throws. Findings go to Problems.
// Names are save identity (PrefabID = type + name). Never rename an entry. A new generation is a new name. Each NAME has an Expected flag
// ("pending" = designed, not imported yet). tools/preflight.ps1 and CatalogTests parse the NAMES and BUILD-ITEMS blocks as text.
// Engine notes: EngineNotes/SkiCatalog.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>APPEND ONLY. Mid is appended when mid-stations are designed.</summary>
    public enum StationRole : byte { Base = 0, Top = 1 }

    /// <summary>APPEND ONLY.
    /// Grip = a carrier's grip (the carrier grip round): a sub-object like the carriers, NOT a carrier (no roster, census or count).
    /// Shed = a snow shed net (FencePrefab, one per width class), placed from the hub only.
    /// Operations = the grooming shed and the pump house: buildings with no sign link, no score and no jobs.
    /// Cannon = the avalanche cannon, the same way.</summary>
    public enum CatalogKind : byte { Line = 0, Carrier = 1, Marker = 2, Station = 3, Lodge = 4, Sign = 5, Run = 6, School = 7, Patrol = 8, Fence = 9, Depot = 10, Grip = 11, Shed = 12, Operations = 13, Cannon = 14 }

    /// <summary>SkiPrefabCatalogSystem's next step for a query (NextAction; LiftBatch CT-10).</summary>
    public enum CatalogAction : byte { Serve = 0, Validate = 1, Resolve = 2 }

    /// <summary>How a lift type's carriers move. Loop = ChairPinSystem's endless loop. Shuttle = the tram.</summary>
    public enum MoverKind : byte { Loop = 0, Shuttle = 1 }

    /// <summary>LiftServedRule.Lift.Rule carries the byte. AlongLine = within the radius of the line's chords. TerminalsOnly = within the
    /// radius of the top station's stub tip (the tram).</summary>
    public enum ServeRuleKind : byte { AlongLine = 0, TerminalsOnly = 1 }

    /// <summary>LodgeRoadSystem's rule per building row. Base = needs a road (the school, the depot). Mountain = no road needed, never
    /// warned (NoRoadConnection cleared, RequireRoad off). None = not written at all (patrol huts). RoadOptional = a road, or off-road a
    /// cat track chain to a road lodge or depot, per building (LodgeSupplyRule: A-frame, Chalet, Grand).</summary>
    public enum LodgeRoadRule : byte { Base = 0, Mountain = 1, None = 2, RoadOptional = 3 }

    /// <summary>The build strip's item kinds (bindings.ts BuildItemMeta.kind, lower camel). APPEND ONLY.</summary>
    public enum BuildItemKind : byte { Sign = 0, Lodge = 1, School = 2, Patrol = 3, Station = 4, Line = 5, Run = 6, Fence = 7, Depot = 8, Shed = 9, Operations = 10, Cannon = 11 }

    /// <summary>One prefab name of the catalog: the PrefabID (type + name), its hub build item id and its Expected flag.</summary>
    public readonly struct CatalogName
    {
        public readonly string Name;         // prefab name (save identity)
        public readonly string TypeName;     // PrefabID type: SkiCatalog.TypeLine / TypeCarrier / TypeBuilding / TypeSurface
        public readonly CatalogKind Kind;
        public readonly string BuildItemId;  // hub build item id (bindings.ts BUILD_ITEM_IDS) or null
        public readonly bool Expected;       // false = pending (not imported yet): MISSING logs Info, not WARN

        public CatalogName(string name, string typeName, CatalogKind kind, string buildItemId, bool expected)
        {
            Name = name;
            TypeName = typeName;
            Kind = kind;
            BuildItemId = buildItemId;
            Expected = expected;
        }

        public override string ToString()
        {
            return Name + " (" + TypeName + (BuildItemId != null ? ", item " + BuildItemId : "") + (Expected ? "" : ", pending") + ")";
        }
    }

    /// <summary>A lift type's net envelope. INFORMATIONAL: the prefabs carry the real values. LiftBatch CT-12 compares an Expected row with
    /// gamedata-mirror. CT-15 compares the HeightRange bound.</summary>
    public readonly struct LiftEnvelope
    {
        public readonly float MaxPylonM;        // PowerLinePrefab m_MaxPylonDistance (= CourseSplit's max edge length)
        public readonly float SlopeMax;         // m_MaxSlopeSteepness
        public readonly float NetHanging;       // the line's m_Hanging
        public readonly float LaneHanging;      // the rope lanes' m_Hanging = mid-span sag / span (= NetHanging: the terrain cut follows the rope)
        public readonly float HeightRangeMinM;  // the piece's m_HeightRange.min (clearance formula)
        public readonly float ElevationMaxM;    // PlaceableNet m_ElevationRange.max

        public LiftEnvelope(float maxPylonM, float slopeMax, float netHanging, float laneHanging, float heightRangeMinM,
                            float elevationMaxM)
        {
            MaxPylonM = maxPylonM;
            SlopeMax = slopeMax;
            NetHanging = netHanging;
            LaneHanging = laneHanging;
            HeightRangeMinM = heightRangeMinM;
            ElevationMaxM = elevationMaxM;
        }
    }

    /// <summary>One carrier type's pivot offsets for the two-object carrier (grip + body: CarrierPose.cs), in meters. Each offset is from
    /// the base-pivot origin of its mesh (the lowest vertex). GripRope = the rope point in the grip mesh (the haul-rope center in the jaw,
    /// or for the tram the track-rope contact). GripPin = the pivot pin center in the grip mesh. BodyPin = the pin center in the body
    /// mesh.</summary>
    public readonly struct CarrierPivots
    {
        public readonly float3 GripRope;
        public readonly float3 GripPin;
        public readonly float3 BodyPin;

        public CarrierPivots(float3 gripRope, float3 gripPin, float3 bodyPin)
        {
            GripRope = gripRope;
            GripPin = gripPin;
            BodyPin = bodyPin;
        }

        /// <summary>The rope-point-to-body-origin offset at zero pitch and swing. It is (0, HangM - GripTopAboveRopeM, 0) for a valid set
        /// (LiftBatch CT-17). So the split carrier stands where the one-piece carrier stood.</summary>
        public float3 RigidOffset => BodyPin + GripRope - GripPin;

        /// <summary>The rigid drop (rope point to body origin) of a split carrier. It is the mover's drop once the grip prefab exists. The
        /// mesh bounds of the body no longer reach the grip top, so LiftMoverMath.CarrierDrop of its bounds would be wrong.</summary>
        public float RigidDrop => BodyPin.y + GripRope.y - GripPin.y;
    }

    /// <summary>Mutable builder for one lift row (public fields, with object-initializer syntax in the static ctor and the tests).
    /// LiftTypeDef copies it. Nothing keeps a reference.</summary>
    public sealed class LiftTypeSpec
    {
        public string Id, LinePrefab, PiecePrefab, LineItemId;
        public string[] CarrierPrefabs;
        /// <summary>The grip prefab (the carrier grip round). There is one grip per carrier, and a second NetSubObjects row per carrier row
        /// on the line. The base station hosts the tram's carriage, like its cabin. Null = the type has no split carrier.</summary>
        public string GripPrefab;
        /// <summary>The GRIP name's flag. False = ", pending": such a grip is designed, and prefab surgery makes it after the art
        /// import.</summary>
        public bool GripExpected;
        public CarrierPivots Pivots;
        /// <summary>The rider datum in the carrier body's frame (origin = the body's lowest point; carriers.json seat_top_m / seat_z_m,
        /// LiftBatch CT-11 and CT-18): a chair's cushion top (front edge, the sitting clip's datum) and the cushion center along travel;
        /// a cabin's standing floor and its floor center. SkiCustodyRules.SeatOffset turns them into the rider's Relative.</summary>
        public float SeatTopM, SeatZM;
        /// <summary>The room the riders have at the rider datum, half extents in the body frame (x across the line, z along travel): a
        /// bench's half length and half seat depth; a cabin's standing floor inside its walls. LiftBatch CT-19 holds every seat of
        /// SkiCustodyRules.SeatOffset, body included, inside it.</summary>
        public float RoomHalfXM, RoomHalfZM;
        public MoverKind Mover;
        public int SeatsPerCarrier;
        /// <summary>The staff one complete lift of this type needs while it runs for the season. The area's job carrier employs them
        /// (MountainJobsSystem), the stations have no workplaces of their own.</summary>
        public int Jobs;
        /// <summary>Half the carrier's width across the line, from its rope point (carriers.json: tr / dq bench_m / 2, gd8 max
        /// |bounds_lat_m|, tram bounds_lat_half_m. Test: LiftBatch carriers-json drift). The lift tree corridor (LiftTreeCorridor) adds it
        /// to GaugeHalfM.</summary>
        public float CarrierHalfWidthM;
        public float SpeedMps, GaugeHalfM, HangM, GripTopAboveRopeM, AxleM, RopeSeatM, AimHeightM, SpacingM, DesignSpacingM,
                     ServeRadiusM, TopMarginM, FixedPerMonth, PerKmPerMonth;
        public int LineBuildPer8m, ElevationCostPer10m, StationCostBase, StationCostTop;
        /// <summary>The shuttle profile's acceleration (m/s²) and station dwell (s). Both are 0 on Loop types (Sanity).</summary>
        public float AccelMps2, DwellS;
        public double ScoreValue, SummerShare;
        public ServeRuleKind ServeRule;
        public LiftEnvelope Envelope;
        public bool CloseElectricityView;
        /// <summary>The type adds SkiResortScore.ParkLiftBonus to a terrain park it serves.</summary>
        public bool ParkLift;
        /// <summary>Only developer builds (SKI_DEV) offer this type in the hub. A player build shows nothing of it, also with its prefabs
        /// installed. A lift of it that a save holds still works.</summary>
        public bool DevOnly;
        /// <summary>The LINE name's flag (its NAMES line has no ", pending").</summary>
        public bool LineExpected;
        /// <summary>Per CarrierPrefabs entry. Null (or a shorter array) = that carrier takes LineExpected.</summary>
        public bool[] CarrierExpected;
    }

    /// <summary>One carrier prefab of a lift type (the carriers.json row's numbers, copied from the owning row).</summary>
    public sealed class CarrierDef
    {
        public readonly string Prefab;          // StaticObjectPrefab name
        public readonly string LiftTypeId;
        public readonly int LiftTypeIndex;
        public readonly int Seats;
        public readonly float HangM;            // from the grip top to the lowest point (carriers.json hang_m)
        public readonly float GripTopAboveRopeM;
        public readonly bool Expected;          // this NAME's flag

        internal CarrierDef(string prefab, string liftTypeId, int liftTypeIndex, int seats, float hangM, float gripTopAboveRopeM,
                            bool expected)
        {
            Prefab = prefab;
            LiftTypeId = liftTypeId;
            LiftTypeIndex = liftTypeIndex;
            Seats = seats;
            HangM = hangM;
            GripTopAboveRopeM = gripTopAboveRopeM;
            Expected = expected;
        }
    }

    /// <summary>One lift type: its line, its carriers and its numbers. Built from a LiftTypeSpec.</summary>
    public sealed class LiftTypeDef
    {
        public readonly int Index;                             // position in SkiCatalog.Lifts. APPEND ONLY, Lifts[0] = fixedGrip forever
        public readonly string Id;                             // "fixedGrip", "detachable", "gondola", "tram", "tbar": stable (logs, hub ids)
        public readonly string LinePrefab;                     // PowerLinePrefab name
        public readonly string PiecePrefab;                    // NetPiecePrefab name: informational (not resolved, CT-12 reads its mirror)
        public readonly string BuildItemId;                    // the LINE item ("lift", "liftDetachable", …)
        public readonly IReadOnlyList<string> CarrierPrefabs;  // StaticObjectPrefab names. Grip height from mesh bounds
        public readonly IReadOnlyList<CarrierDef> Carriers;    // the same carriers with their numbers and flags
        public readonly MoverKind Mover;
        public readonly int SeatsPerCarrier;
        public readonly int Jobs;                              // staff of one running lift, on the area's job carrier (LiftTypeSpec)
        public readonly float SpeedMps;
        public readonly float GaugeHalfM;                      // rope lane |x|
        public readonly float CarrierHalfWidthM;               // half the carrier's width across the line (LiftTypeSpec)
        public readonly float HangM;                           // carrier contract (carriers.json hang_m)
        public readonly float GripTopAboveRopeM;               // from the grip top to the jaw's rope point. The pose drops by LiftMoverMath.CarrierDrop
        public readonly float AxleM;                           // sheave axle y on the shortest tower (carriers.json axle_m)
        /// <summary>Rope lane above the axle. The rope rests on the sheave crowns (lift alignment F2). With the vanilla LV cable on the v2 wheels (family Q / R)
        /// the values are: FG 0.2326, DQ 0.2589, GD 0.284. The tram rides its stubs (0). The
        /// rope lane y on the shortest tower = AxleM + RopeSeatM (the tower planner's rope height).</summary>
        public readonly float RopeSeatM;
        public readonly float AimHeightM;                      // CursorAim's line aim plane
        public readonly float SpacingM;                        // the line prefab's NetSubObjects m_Spacing. 0 = Shuttle
        /// <summary>The ride pitch the design wants (carriers.json spacing_m): what SpacingM realizes on a typical course
        /// (LiftPitchRules.CoursePitchM, LiftBatch RP-2). Every capacity and wait reads the live pitch (loop / carriers riding,
        /// LiftPitchRules.RidePitchM) and falls back to this only while the lift's loop is not known.</summary>
        public readonly float DesignSpacingM;
        public readonly float ServeRadiusM;
        public readonly float TopMarginM;
        public readonly float FixedPerMonth;
        public readonly float PerKmPerMonth;
        public readonly ServeRuleKind ServeRule;
        public readonly int LineBuildPer8m;                    // the piece's m_ConstructionCost per 8 m piece
        public readonly int ElevationCostPer10m;               // informational (the piece's m_ElevationCost)
        public readonly int StationCostBase;
        public readonly int StationCostTop;
        public readonly float AccelMps2;                       // shuttle acceleration / deceleration, m/s² (Loop 0)
        public readonly float DwellS;                          // shuttle dwell at each terminal, s (Loop 0)
        public readonly int LinePerKm;                         // computed: LineBuildPer8m × 125 (8 m pieces per km)
        public readonly float ApproachPinCeilingM;             // computed: max(ApproachPinCeilingFloorM, HangM + 1.5)
        public readonly double ScoreValue;                     // winter weight
        public readonly double SummerShare;                    // summer share (lambda)
        public readonly LiftEnvelope Envelope;
        public readonly bool CloseElectricityView;
        public readonly bool ParkLift;                         // adds to a terrain park it serves (LiftTypeSpec)
        public readonly bool DevOnly;                          // offered in developer builds only (LiftTypeSpec)
        public readonly bool LineExpected;                     // the line NAME's flag
        public readonly bool Expected;                         // derived: the line and every carrier expected (the grip is not part of it)
        public readonly string GripPrefab;                     // StaticObjectPrefab name of the grip (null = no split carrier)
        public readonly bool GripExpected;                     // the grip NAME's flag
        public readonly CarrierPivots Pivots;                  // the grip / body pivot offsets (CarrierPose, CT-17)
        public readonly float SeatTopM;                        // rider datum height over the body origin (carriers.json seat_top_m, CT-18)
        public readonly float SeatZM;                          // rider datum along travel in the body frame (carriers.json seat_z_m, CT-18)
        public readonly float RoomHalfXM, RoomHalfZM;          // the riders' room at the datum, half extents (LiftTypeSpec, CT-19)

        internal LiftTypeDef(int index, LiftTypeSpec s)
        {
            Index = index;
            Id = s.Id;
            GripPrefab = s.GripPrefab;
            GripExpected = s.GripExpected;
            Pivots = s.Pivots;
            SeatTopM = s.SeatTopM;
            SeatZM = s.SeatZM;
            RoomHalfXM = s.RoomHalfXM;
            RoomHalfZM = s.RoomHalfZM;
            LinePrefab = s.LinePrefab;
            PiecePrefab = s.PiecePrefab;
            BuildItemId = s.LineItemId;
            Mover = s.Mover;
            SeatsPerCarrier = s.SeatsPerCarrier;
            Jobs = s.Jobs;
            SpeedMps = s.SpeedMps;
            GaugeHalfM = s.GaugeHalfM;
            CarrierHalfWidthM = s.CarrierHalfWidthM;
            HangM = s.HangM;
            GripTopAboveRopeM = s.GripTopAboveRopeM;
            AxleM = s.AxleM;
            RopeSeatM = s.RopeSeatM;
            AimHeightM = s.AimHeightM;
            SpacingM = s.SpacingM;
            DesignSpacingM = s.DesignSpacingM;
            ServeRadiusM = s.ServeRadiusM;
            TopMarginM = s.TopMarginM;
            FixedPerMonth = s.FixedPerMonth;
            PerKmPerMonth = s.PerKmPerMonth;
            ServeRule = s.ServeRule;
            LineBuildPer8m = s.LineBuildPer8m;
            ElevationCostPer10m = s.ElevationCostPer10m;
            StationCostBase = s.StationCostBase;
            StationCostTop = s.StationCostTop;
            AccelMps2 = s.AccelMps2;
            DwellS = s.DwellS;
            LinePerKm = s.LineBuildPer8m * SkiCatalog.PiecesPerKm;
            ApproachPinCeilingM = math.max(SkiCatalog.ApproachPinCeilingFloorM, s.HangM + SkiCatalog.ApproachPinHangMarginM);
            ScoreValue = s.ScoreValue;
            SummerShare = s.SummerShare;
            Envelope = s.Envelope;
            CloseElectricityView = s.CloseElectricityView;
            ParkLift = s.ParkLift;
            DevOnly = s.DevOnly;
            LineExpected = s.LineExpected;

            // Copies: the caller's arrays are never shared (a later write to them cannot change the catalog).
            string[] carriers = s.CarrierPrefabs != null ? (string[])s.CarrierPrefabs.Clone() : new string[0];
            CarrierPrefabs = Array.AsReadOnly(carriers);
            var defs = new CarrierDef[carriers.Length];
            bool all = s.LineExpected;
            for (int c = 0; c < carriers.Length; c++)
            {
                bool expected = s.CarrierExpected != null && c < s.CarrierExpected.Length ? s.CarrierExpected[c] : s.LineExpected;
                defs[c] = new CarrierDef(carriers[c], s.Id, index, s.SeatsPerCarrier, s.HangM, s.GripTopAboveRopeM, expected);
                all &= expected;
            }
            Carriers = Array.AsReadOnly(defs);
            Expected = all;
        }
    }

    /// <summary>One terminal building. Base or top comes from Role, never from name equality.</summary>
    public sealed class StationDef
    {
        public readonly string Prefab;         // BuildingPrefab name
        public readonly StationRole Role;
        public readonly string LiftTypeId;     // the LiftTypeDef.Id this terminal belongs to
        public readonly int LiftTypeIndex;     // SkiCatalog.Lifts index. −1 = unknown (a Problems entry)
        public readonly float3 WheelLocal;     // bullwheel center at rope height, prefab-local. NaN = no bullwheel arc (Shuttle)
        public readonly float StubTipLocalZ;   // HV stub's outer node, prefab-local z, per row (−16 DQ / gondola)
        public readonly int BuildCost;         // informational mirror of PlaceableObject.m_ConstructionCost (the hub reads the prefab)
        public readonly string BuildItemId;    // "baseStation", "topStationDetachable", …
        public readonly bool Expected;         // this NAME's flag
        /// <summary>The track-rope point at the hosted-entry-0 bay, prefab-local. In the game frame, the tram base's A is the +X bay (9.50,
        /// 16.00, −5.50) and the tram top's A is the −X bay (−5.50, 16.00, −5.50). NaN = no dock (Loop stations).</summary>
        public readonly float3 DockLocalA;
        /// <summary>The other bay's track-rope point. The tram base's B is the −X bay (−1.50, 16.00, −5.50) and the top's B is the +X bay.
        /// NaN = no dock.</summary>
        public readonly float3 DockLocalB;
        /// <summary>The prefab's ObjectSubObjects host this type's carriers (the tram base).</summary>
        public readonly bool HostsCarriers;
        /// <summary>The lift LINE AXIS, prefab-local x. The HV stub tip is (StubTipLocalX, 0, StubTipLocalZ) and the docks sit around it.
        /// It is 0 on every station but the tram base. The lot of the tram base is 6 x 3. A CS2 lot is centered on the prefab origin, so
        /// the building sits 4 m off the origin (+4.00 in the game frame).</summary>
        public readonly float StubTipLocalX;
        /// <summary>The line rope's anchor, prefab-local y. It is the lowest end point of the station's HV rope sub-lanes (the point that
        /// LaneSystem.FindAnchor joins the line's rope lane to). The stub tip is at y 0, so on level ground the rope of the built line sits
        /// this high above the stub node. Values: FG base 5.84 / top 5.24, DQ 3.70, gondola 4.85, tram 16.00 (track rope). NaN = unknown.
        /// LiftBatch EI-48 compares it with the mirror.</summary>
        public readonly float RopeAnchorLocalY;
        /// <summary>The lot's front edge, prefab-local z (lot depth cells x 4). Vanilla stands every building on the terrain at the front
        /// edge (PlacementFlags.RoadSide on every BuildingData building, BuildingInitializeSystem.cs:1131-1133, and
        /// ObjectToolSystem.CalculateHeight :1621-1625 at BuildingUtils.CalculateFrontPosition :88-92). The front edge is FrontLocalZ -
        /// StubTipLocalZ from the stub tip (FG / tram 24 m, DQ / gondola 32 m). NaN = unknown.</summary>
        public readonly float FrontLocalZ;
        /// <summary>The back edge (prefab-local z, the line side) of the ground the station cuts down to its plane: its lot's cut window,
        /// the lot back edge + m_SmoothMinOffset.y of its BuildingTerraformOverride (BuildingUtils.cs:571-613; the flat zone stays inside
        /// it). A ground end plans with this pad (LiftLineInput.PadGround). Values: FG base -24, DQ / gondola base -28 (the 12 m runway),
        /// T-bar base -8 (its lot), T-bar top -20 (drawn to -16, StationAlign.DrawnBackZ, and used on steep hills only), DQ / gondola top -16, tram base -12 (no override: it levels its lot). NaN = the station
        /// keeps the slope (FG top, tram top). LiftBatch EI-48 compares it with the mirror.</summary>
        public readonly float PadBackLocalZ;
        /// <summary>A top station whose own rope and bank set its height (StationAlign.LevelPlane), not the ground at its lot front: the T-bar's.
        /// Its riders step off on the ground in front of it.</summary>
        public bool LevelsApproach => Role == StationRole.Top && LiftTypeId == "tbar";
        /// <summary>A station that stands half on built-up ground (TBarStationPadSystem opens the fill of its pad): the T-bar's base. On the ground
        /// at its lot front it would lie so deep in the hill that no rope could follow the bank on its line side.</summary>
        public bool FillsPad => Role == StationRole.Base && LiftTypeId == "tbar";
        /// <summary>StationAlign.LevelPlane sets the height of this station, not the ground at its lot front: both T-bar stations.</summary>
        public bool SetsOwnHeight => LevelsApproach || FillsPad;

        /// <summary>The LV stub (the station's own SkiLiftMarkerLV edge, the only way it takes power, PIPELINE §6), prefab-local, curve
        /// a and d. Base stations only: FG (5.7, 0, 4.5) -> (5.7, 0, 1.5) (1.1; 1.0.x shipped (6, 0, -7.5) -> (6, 0, -10.5), and
        /// LvStubMoveSystem moves old saves), DQ / gondola (-6, 0, -11.5) -> (-6, 0, -14.5), tram (-12, 0, -9)
        /// -> (-12, 0, -12). NaN on the tops (no LV stub, no Transformer). StationLvMarkerSystem marks it on a ghost. LiftBatch LV-6 compares
        /// it with the mirror: move the stub in the prefab and this row in the same commit.</summary>
        public float3 LvStubLocalA { get; private set; } = new float3(float.NaN);
        public float3 LvStubLocalB { get; private set; } = new float3(float.NaN);

        /// <summary>Sets the LV stub of a base row (the catalog's own rows only). Returns this.</summary>
        internal StationDef WithLvStub(float3 a, float3 b)
        {
            LvStubLocalA = a;
            LvStubLocalB = b;
            return this;
        }

        /// <summary>The line rope's anchor, prefab-local z: the z of the RopeAnchorLocalY point (the start of the station's HV rope
        /// sub-lanes, where LaneSystem.FindAnchor joins the line's rope lane). Values: FG base -7.025 / top -5.025, DQ and gondola base
        /// -11.125 / top -12.125, tram -12 (the track ropes at the docks). NaN = unknown. LiftBatch EI-48 compares it with the mirror.</summary>
        public float RopeAnchorLocalZ { get; private set; } = float.NaN;

        /// <summary>Sets RopeAnchorLocalZ (the catalog's own rows only). Returns this.</summary>
        internal StationDef WithRopeAnchorZ(float z)
        {
            RopeAnchorLocalZ = z;
            return this;
        }

        /// <summary>How far past the stub tip node, along the line axis into the station, the line's rope lane is anchored
        /// (RopeAnchorLocalZ - StubTipLocalZ; 0 when unknown): FG base 4.975 / top 6.975, DQ and gondola base 4.875 / top 3.875, tram 0.
        /// The engine hangs the end span from there (LiftTowerPlanner.EndAnchorRunA / B), so it is that much longer than the node chord
        /// and sags more.</summary>
        public float RopeAnchorRunM => math.isfinite(RopeAnchorLocalZ) ? RopeAnchorLocalZ - StubTipLocalZ : 0f;

        /// <summary>True when the row has an LV stub (the base stations).</summary>
        public bool HasLvStub => !float.IsNaN(LvStubLocalA.x) && !float.IsNaN(LvStubLocalB.x);

        /// <summary>LiftTypeIndex −1 (unknown). The catalog's own rows use the overload below. This one exists for hand-made rows
        /// (tests).</summary>
        public StationDef(string prefab, StationRole role, string liftTypeId, float3 wheelLocal, float stubTipLocalZ,
                          int buildCost, string buildItemId, bool expected)
            : this(prefab, role, liftTypeId, wheelLocal, stubTipLocalZ, buildCost, buildItemId, expected, -1)
        {
        }

        /// <summary>A station without docks (NaN) that hosts no carriers: every Loop station.</summary>
        public StationDef(string prefab, StationRole role, string liftTypeId, float3 wheelLocal, float stubTipLocalZ,
                          int buildCost, string buildItemId, bool expected, int liftTypeIndex)
            : this(prefab, role, liftTypeId, wheelLocal, stubTipLocalZ, buildCost, buildItemId, expected, liftTypeIndex,
                   new float3(float.NaN), new float3(float.NaN), false)
        {
        }

        /// <summary>The full row, with the two docks and the carrier-host flag (the line axis at prefab x 0).</summary>
        public StationDef(string prefab, StationRole role, string liftTypeId, float3 wheelLocal, float stubTipLocalZ,
                          int buildCost, string buildItemId, bool expected, int liftTypeIndex,
                          float3 dockLocalA, float3 dockLocalB, bool hostsCarriers)
            : this(prefab, role, liftTypeId, wheelLocal, stubTipLocalZ, buildCost, buildItemId, expected, liftTypeIndex,
                   dockLocalA, dockLocalB, hostsCarriers, 0f)
        {
        }

        /// <summary>The full row with the line axis off the prefab origin (StubTipLocalX, the tram base).</summary>
        public StationDef(string prefab, StationRole role, string liftTypeId, float3 wheelLocal, float stubTipLocalZ,
                          int buildCost, string buildItemId, bool expected, int liftTypeIndex,
                          float3 dockLocalA, float3 dockLocalB, bool hostsCarriers, float stubTipLocalX,
                          float ropeAnchorLocalY = float.NaN, float frontLocalZ = float.NaN, float padBackLocalZ = float.NaN)
        {
            Prefab = prefab;
            PadBackLocalZ = padBackLocalZ;
            Role = role;
            LiftTypeId = liftTypeId;
            LiftTypeIndex = liftTypeIndex;
            WheelLocal = wheelLocal;
            StubTipLocalZ = stubTipLocalZ;
            BuildCost = buildCost;
            BuildItemId = buildItemId;
            Expected = expected;
            DockLocalA = dockLocalA;
            DockLocalB = dockLocalB;
            HostsCarriers = hostsCarriers;
            StubTipLocalX = stubTipLocalX;
            RopeAnchorLocalY = ropeAnchorLocalY;
            FrontLocalZ = frontLocalZ;
        }
    }

    /// <summary>One lodge tier.</summary>
    public sealed class LodgeDef
    {
        public readonly int Index;               // position in SkiCatalog.Lodges. APPEND ONLY, Lodges[0] = the A-frame
        public readonly string Id;               // "aFrame", "hut", "mid", "summit", "grand"
        public readonly string Prefab;
        public readonly string BuildItemId;      // "lodge", "lodgeHut", …
        public readonly double B;                // lodge base when it is the best lodge
        public readonly double E;                // extra when it is not
        public readonly double Mu;               // summer share
        public readonly double MuSummit;         // summer share when summit-served (within Ladder.SummitServedRadiusM of a top station)
        public readonly int Capacity;            // skiers a day (ski-day capacity)
        public readonly int Seats;               // lunch seats = the lodge's VisitLocationData capacity: SeatsFor(Capacity)
        public readonly int PriceTolerance;      // ticket price added before the ski-day price factor falls
        public readonly int Jobs;                // running workplaces: ResortParkRulesSystem writes them to the prefab's WorkplaceData at every load
        public readonly int SignJobs;            // jobs the linked Welcome Sign carries for a roadless row (MountainJobsSystem)
        public readonly int BuildCost;           // informational: PlaceableObject.m_ConstructionCost
        public readonly int Upkeep;              // running upkeep a month: ResortParkRulesSystem writes it to the prefab's ServiceUpkeepData at every load
        public readonly int PrefabJobs;          // the shipped prefab file's Workplace.m_Workplaces (CT-12). Jobs replaces it in game
        public readonly int PrefabUpkeep;        // the shipped prefab file's ServiceConsumption.m_Upkeep (CT-12). Upkeep replaces it in game
        public readonly bool ForbidMultiple;     // ServiceUpgrade.m_ForbidMultiple (engine-validated per prefab per owner). False on every lodge tier
        public readonly bool Luxury;             // the luxury tiers (summit, grand): a LABEL for the tip's price-tolerance line and the logs. NO count limit
                                                 // (any number per ski area. The 24-point extras cap of the ladder is the only limiter)
        public readonly float SpendMultiplier;   // lodge spend per guest × this
        public readonly LodgeRoadRule RoadRule;
        public readonly bool Expected;           // this NAME's flag

        public LodgeDef(int index, string id, string prefab, string buildItemId, double b, double e, double mu, double muSummit,
                        int capacity, int priceTolerance, int jobs, int buildCost, int upkeep, bool forbidMultiple,
                        bool luxury, float spendMultiplier, LodgeRoadRule roadRule, bool expected, int signJobs = 0, int prefabJobs = -1,
                        int prefabUpkeep = -1)
        {
            Index = index;
            PrefabJobs = prefabJobs < 0 ? jobs : prefabJobs;
            PrefabUpkeep = prefabUpkeep < 0 ? upkeep : prefabUpkeep;
            SignJobs = signJobs;
            Id = id;
            Prefab = prefab;
            BuildItemId = buildItemId;
            B = b;
            E = e;
            Mu = mu;
            MuSummit = muSummit;
            Capacity = capacity;
            Seats = SeatsFor(capacity);
            PriceTolerance = priceTolerance;
            Jobs = jobs;
            BuildCost = buildCost;
            Upkeep = upkeep;
            ForbidMultiple = forbidMultiple;
            Luxury = luxury;
            SpendMultiplier = spendMultiplier;
            RoadRule = roadRule;
            Expected = expected;
        }

        /// <summary>Alias of Capacity (LodgeRoad / SkiDayRules callers).</summary>
        public double SkiersPerDay => Capacity;

        /// <summary>Lunch seats for a design day of <paramref name="skiersPerDay"/>: SkiCatalog.LunchSeatRatio × skiers, rounded to the nearest 5
        /// (half up). 360 → 100, 200 → 55, 720 → 200, 480 → 135, 1080 → 300 (ResortBatch). 0 or less gives 0.</summary>
        public static int SeatsFor(int skiersPerDay)
        {
            if (skiersPerDay <= 0)
                return 0;
            return (int)System.Math.Floor(SkiCatalog.LunchSeatRatio * skiersPerDay / 5.0 + 0.5) * 5;
        }
    }

    /// <summary>The ski school: +ScoreValue to S and locals × DemandFactor while a green run counts.</summary>
    public sealed class SchoolDef
    {
        public readonly string Prefab, BuildItemId;
        public readonly double ScoreValue, DemandFactor;
        public readonly int Jobs, BuildCost, Upkeep;
        public readonly int PrefabJobs;          // the shipped prefab file's Workplace.m_Workplaces (CT-12). Jobs replaces it in game
        public readonly bool ForbidMultiple;
        public readonly LodgeRoadRule RoadRule;
        public readonly bool Expected;

        public SchoolDef(string prefab, string buildItemId, double scoreValue, double demandFactor, int jobs, int buildCost,
                         int upkeep, bool forbidMultiple, LodgeRoadRule roadRule, bool expected, int prefabJobs = -1)
        {
            PrefabJobs = prefabJobs < 0 ? jobs : prefabJobs;
            Prefab = prefab;
            BuildItemId = buildItemId;
            ScoreValue = scoreValue;
            DemandFactor = demandFactor;
            Jobs = jobs;
            BuildCost = buildCost;
            Upkeep = upkeep;
            ForbidMultiple = forbidMultiple;
            RoadRule = roadRule;
            Expected = expected;
        }
    }

    /// <summary>The Ski Bus Stop: a stop in town for the coach to the hill (SkiCoachSystem) that adds no capacity, no score and no spend.
    /// Deliberately not a row of Lodges: every lodge count, score weight, capacity and problem line reads that list. Jobs 0 = no Workplace
    /// (the coach bill pays the drivers, SkiBusRules). Its road comes from power / water / garbage (BuildingInitializeSystem.cs:209-300).</summary>
    public sealed class DepotDef
    {
        public readonly string Prefab, BuildItemId;
        public readonly int BuildCost, Upkeep;
        public readonly LodgeRoadRule RoadRule;
        public readonly bool Expected;

        public DepotDef(string prefab, string buildItemId, int buildCost, int upkeep, LodgeRoadRule roadRule, bool expected)
        {
            Prefab = prefab;
            BuildItemId = buildItemId;
            BuildCost = buildCost;
            Upkeep = upkeep;
            RoadRule = roadRule;
            Expected = expected;
        }
    }

    /// <summary>The grooming shed or the snowmaking pump house: a roadless building with no sign link, no score, no jobs and no capacity.
    /// The upkeep is the prefab's.</summary>
    public sealed class OperationsDef
    {
        public readonly string Prefab, BuildItemId;
        public readonly int BuildCost, Upkeep;
        public readonly bool Expected;

        public OperationsDef(string prefab, string buildItemId, int buildCost, int upkeep, bool expected)
        {
            Prefab = prefab;
            BuildItemId = buildItemId;
            BuildCost = buildCost;
            Upkeep = upkeep;
            Expected = expected;
        }
    }

    /// <summary>A ski patrol hut (both huts share one row's numbers, and the HQ differs in look only).</summary>
    public sealed class PatrolDef
    {
        public readonly string Prefab, BuildItemId;
        public readonly float RadiusM;
        public readonly double ExpertFactor, BackcountryServedMin;
        public readonly int Jobs, BuildCost, Upkeep;
        public readonly int SignJobs;            // jobs the linked Welcome Sign carries (MountainJobsSystem)
        public readonly bool ForbidMultiple;
        public readonly LodgeRoadRule RoadRule;
        public readonly bool Expected;

        public PatrolDef(string prefab, string buildItemId, float radiusM, double expertFactor, double backcountryServedMin,
                         int jobs, int buildCost, int upkeep, bool forbidMultiple, LodgeRoadRule roadRule, bool expected,
                         int signJobs = 0)
        {
            SignJobs = signJobs;
            Prefab = prefab;
            BuildItemId = buildItemId;
            RadiusM = radiusM;
            ExpertFactor = expertFactor;
            BackcountryServedMin = backcountryServedMin;
            Jobs = jobs;
            BuildCost = buildCost;
            Upkeep = upkeep;
            ForbidMultiple = forbidMultiple;
            RoadRule = roadRule;
            Expected = expected;
        }
    }

    public sealed class SignDef
    {
        public readonly string Prefab;
        public readonly string BuildItemId;
        public readonly int BuildCost;          // informational mirror of PlaceableObject.m_ConstructionCost
        public readonly bool Expected;

        public SignDef(string prefab, string buildItemId, int buildCost, bool expected)
        {
            Prefab = prefab;
            BuildItemId = buildItemId;
            BuildCost = buildCost;
            Expected = expected;
        }
    }

    /// <summary>Names only. Kind = the append-only RunKind. Every run is expected.</summary>
    public sealed class RunDef
    {
        public readonly RunKind Kind;
        public readonly string Prefab;
        public readonly string BuildItemId;

        public RunDef(RunKind kind, string prefab, string buildItemId)
        {
            Kind = kind;
            Prefab = prefab;
            BuildItemId = buildItemId;
        }
    }

    /// <summary>One row of the ONE build-item table: the hub strip's item, in strip order.</summary>
    public readonly struct BuildItemDef
    {
        public readonly string Id;            // bindings.ts BuildItemId
        public readonly string Prefab;        // a NAMES entry
        public readonly BuildItemKind Kind;
        public readonly string LiftTypeId;    // "" unless Station / Line
        public readonly sbyte RunKind;        // (sbyte)RunKind for Run items, −1 otherwise

        public BuildItemDef(string id, string prefab, BuildItemKind kind, string liftTypeId, int runKind)
        {
            Id = id;
            Prefab = prefab;
            Kind = kind;
            LiftTypeId = liftTypeId ?? "";
            RunKind = (sbyte)runKind;
        }

        /// <summary>Lodges, school, patrol huts and the bus depot are launched through the upgrade path.</summary>
        public bool IsUpgrade => Kind == BuildItemKind.Lodge || Kind == BuildItemKind.School || Kind == BuildItemKind.Patrol || Kind == BuildItemKind.Depot;

        public override string ToString()
        {
            return Id + " = " + Prefab + " (" + Kind + (!string.IsNullOrEmpty(LiftTypeId) ? ", " + LiftTypeId : "") +
                   (RunKind >= 0 ? ", run kind " + RunKind : "") + ")";
        }
    }

    public static class SkiCatalog
    {
        /// <summary>Lunch seats per design-day skier: real lodges seat about 0.28 of a design day (lunch peak demand over
        /// a turnover of 3-4). LodgeDef.Seats derives from it; the lodge prefabs carry
        /// Seats as VisitLocationData (ResortParkRulesSystem), and SkiDaySystem keeps this share of the claimed skiers on site in the lodge's
        /// LocationVisitor buffer (the lunch crowd).</summary>
        public const double LunchSeatRatio = 0.28;

        // PrefabID type names. Pure file: no Game reference. SkiPrefabCatalogSystem.OnCreate asserts that each equals
        // nameof(PowerLinePrefab) / nameof(StaticObjectPrefab) / nameof(BuildingPrefab) / nameof(SurfacePrefab) / nameof(NetFencePrefab) /
        // nameof(FencePrefab).
        public const string TypeLine = "PowerLinePrefab";
        public const string TypeCarrier = "StaticObjectPrefab";
        public const string TypeBuilding = "BuildingPrefab";
        public const string TypeSurface = "SurfacePrefab";
        public const string TypeFence = "NetFencePrefab";
        public const string TypeShed = "FencePrefab";   // the snow shed nets (Game.Prefabs.FencePrefab, not NetFencePrefab)


        /// <summary>Every prefab name, once. tools/preflight.ps1 (NAMES) and tests/LiftBatch CatalogTests (CT-8, CT-13) parse the lines
        /// between NAMES-BEGIN and NAMES-END: exactly `public const string X = "Name"; // Type[, item id][, pending]`.</summary>
        public static class Names
        {
            // NAMES-BEGIN
            public const string LineFixedGrip = "SkiChairliftHV"; // PowerLinePrefab, item lift
            public const string CarrierFixedGrip = "SkiLiftChair4"; // StaticObjectPrefab
            public const string GripFixedGrip = "SkiLiftChair4Grip"; // StaticObjectPrefab
            public const string LineDetachable = "SkiDetachableHV"; // PowerLinePrefab, item liftDetachable
            public const string CarrierDetachable = "SkiLiftChairDQ4"; // StaticObjectPrefab
            public const string GripDetachable = "SkiLiftChairDQ4Grip"; // StaticObjectPrefab
            public const string LineGondola = "SkiGondolaHV"; // PowerLinePrefab, item liftGondola
            public const string CarrierGondola = "SkiGondolaCabin8"; // StaticObjectPrefab
            public const string GripGondola = "SkiGondolaCabin8Grip"; // StaticObjectPrefab
            public const string LineTram = "SkiTramHV"; // PowerLinePrefab, item liftTram
            public const string CarrierTram = "SkiTramCabin"; // StaticObjectPrefab
            public const string GripTram = "SkiTramCarriage"; // StaticObjectPrefab
            public const string LineTBar = "SkiTBarHV"; // PowerLinePrefab, item liftTbar
            public const string CarrierTBar = "SkiTBarStickA"; // StaticObjectPrefab
            public const string GripTBar = "SkiTBarHangerA"; // StaticObjectPrefab
            public const string Marker = "SkiLiftMarker"; // PowerLinePrefab
            public const string StationFixedGripBase = "SkiBaseStationBuilding"; // BuildingPrefab, item baseStation
            public const string StationFixedGripTop = "SkiTopStationBuilding"; // BuildingPrefab, item topStation
            public const string StationDetachableBase = "SkiDQBaseStationBuilding"; // BuildingPrefab, item baseStationDetachable
            public const string StationDetachableTop = "SkiDQTopStationBuilding"; // BuildingPrefab, item topStationDetachable
            public const string StationGondolaBase = "SkiGondolaBaseStationBuilding"; // BuildingPrefab, item baseStationGondola
            public const string StationGondolaTop = "SkiGondolaTopStationBuilding"; // BuildingPrefab, item topStationGondola
            public const string StationTramBase = "SkiTramBaseStationBuilding"; // BuildingPrefab, item baseStationTram
            public const string StationTramTop = "SkiTramTopStationBuilding"; // BuildingPrefab, item topStationTram
            public const string StationTBarBase = "SkiTBarBaseStationBuilding"; // BuildingPrefab, item baseStationTbar
            public const string StationTBarTop = "SkiTBarTopStationBuilding"; // BuildingPrefab, item topStationTbar
            public const string LodgeAFrame = "SkiAFrameDayLodge"; // BuildingPrefab, item lodge
            public const string LodgeHut = "SkiLodgeHut"; // BuildingPrefab, item lodgeHut
            public const string LodgeMid = "SkiLodgeMid"; // BuildingPrefab, item lodgeMid
            public const string LodgeSummit = "SkiLodgeSummit"; // BuildingPrefab, item lodgeSummit
            public const string LodgeGrand = "SkiLodgeGrand"; // BuildingPrefab, item lodgeGrand
            public const string BusDepot = "SkiBusDepot"; // BuildingPrefab, item busDepot
            public const string BusStation = "SkiBusStation"; // BuildingPrefab, item busStation, pending
            public const string School = "SkiSchool"; // BuildingPrefab, item school
            public const string PatrolHut = "SkiPatrolHut"; // BuildingPrefab, item patrolHut
            public const string PatrolHQ = "SkiPatrolHQ"; // BuildingPrefab, item patrolHQ
            public const string Sign = "SkiResortGate"; // BuildingPrefab, item sign
            public const string RunNatural = "SkiRunNaturalA"; // SurfacePrefab, item runNatural
            public const string RunGroomed = "SkiRunGroomedA"; // SurfacePrefab, item runGroomed
            public const string RunSnowmaking = "SkiRunSnowmakingA"; // SurfacePrefab, item runSnowmaking
            public const string RunNight = "SkiRunNightA"; // SurfacePrefab, item runNight
            public const string RunCatTrack = "SkiRunCatTrackA"; // SurfacePrefab, item runCatTrack
            public const string SafetyFence = "SkiSafetyFence"; // NetFencePrefab, item safetyFence
            public const string RopeLine = "SkiRopeLine"; // NetFencePrefab, item ropeLine
            public const string SnowShed08 = "SkiSnowShed08"; // FencePrefab, item snowShed08
            public const string SnowShed16 = "SkiSnowShed16"; // FencePrefab, item snowShed16
            public const string SnowShed24 = "SkiSnowShed24"; // FencePrefab, item snowShed24
            public const string GroomingShed = "SkiGroomingShed"; // BuildingPrefab, item groomingShed
            public const string PumpHouse = "SkiPumpHouse"; // BuildingPrefab, item pumpHouse
            public const string AvalancheCannon = "SkiAvalancheCannon"; // BuildingPrefab, item avalancheCannon
            // NAMES-END
        }

        /// <summary>The fixed-grip triple's numbers as consts. The Burst-callable rule files alias these, and Lifts[0] is built from them
        /// (ResortBatch CG-1: alias == row == const). Per-row numbers of the other types reach Burst jobs as struct fields filled on the
        /// main thread.</summary>
        public static class FixedGrip
        {
            public const string Id = "fixedGrip";
            public const int SeatsPerCarrier = 3;          // the triple (lift_chair.py --seats default 3)
            public const float SpeedMps = 2.5f;
            public const float AimHeightM = 8.0f;          // tower head: axle 7.04, comm 8.15
            public const float ServeRadiusM = 150f;
            public const float TopMarginM = 15f;
            // Lift running costs sit at vanilla transit scale (about 3,700 a month per bus, 5,200 per tram): a 1 km detachable bills 3,500.
            public const float FixedPerMonth = 1250f;
            public const float PerKmPerMonth = 500f;
            public const double ScoreValue = 6.0;
            public const string BuildItemId = "lift";
            public const bool CloseElectricityView = true;
            // HAND COPY: SkiChairliftPiece.Prefab:65 m_ConstructionCost 60 per 8 m piece × 125 pieces per km. The hub sends it as is. A
            // piece price change must change this line. It must equal LineBuildPer8m × PiecesPerKm (LiftBatch CT-5) and the piece's mirror
            // (CT-12).
            public const int LinePerKm = 7500;
            public const float ApproachPinCeilingM = 4.0f; // = max(4.0, HangM + 1.5) per row (CT-15)

            // The line prefab's NetSubObjects m_Spacing (SkiChairliftHV.Prefab:117, :147, :177, :207). EvenSpacing spawns one carrier
            // fewer per edge than edge / spacing (EvenSpacingCount), so 11 m on the course split's ~55-60 m edges rides at ~15 m
            // (LiftPitchRules.CoursePitchM, LiftBatch RP-2). It was 8 m until 1.1 (a ~9.5 m ride, 2,834/h: the hub said what the chairs
            // did, the day model and the waits used 15 m).
            public const float SpacingM = 11f;
            public const float DesignSpacingM = 15f;       // the ride pitch it realizes (carriers.json tr spacing_m): 1,800/h at 2.5 m/s
            public const float HangM = 2.4f;               // lift_chair.py:77 HEIGHT_CONTRACT = carriers.json tr hang_m 2.400
            public const float GripTopAboveRopeM = 0.08f;  // lift_chair.py:78 GRIP_TOP_Z = carriers.json tr grip_top_above_rope_m
            public const float GaugeHalfM = 1.8f;          // the haul-rope lanes at x ±1.8 (carriers.json tr lane_x_m)
            public const float AxleM = 7.04f;              // carriers.json tr axle_m
            public const float RopeSeatM = 0.2326f;        // SkiLiftTowerFG*Q manifests rope_on_crown.seat
            public const double SummerShare = 0.25;        // summer share (lambda)
            public const int LineBuildPer8m = 60;          // SkiChairliftPiece.Prefab:65 m_ConstructionCost
            // The rider datum (carriers.json tr seat_top_m / seat_z_m, LiftBatch CT-18 derives them from lift_chair.py). tr has no footrest:
            // the plank bottom is the lowest point (:180 LOWEST_Z = -(TR_HANGER_LEN :189 + TR_SEAT_THICK :190 / 2)), so the plank top is
            // TR_SEAT_THICK = 0.06 over it, and the Kagelok cushion on it is 0.09 thick at the front (:968): 0.15. Along travel the cushion
            // center is seat_cx + 0.03 = -0.45 + 0.52 / 2 + 0.03 = -0.16 (:861-862, :971; authoring +x = prefab +z, the DQ calibration).
            public const float SeatTopM = 0.15f;
            public const float SeatZM = -0.16f;
        }

        public static class AFrameLodge
        {
            public const double SkiersPerDay = 360.0;      // == Lodges[0].Capacity (ResortBatch CG-1)
        }

        /// <summary>The lodge ladder's area rules. There is NO per-area lodge count limit of any tier. ExtraCap is the only
        /// limiter.</summary>
        public static class Ladder
        {
            public const double ExtraCap = 24.0;           // LodgeBase = B(best) + min(Σ E(others), 24)
            public const float SummitServedRadiusM = 300f; // lodge xz within 300 m of a complete, powered lift's top stub tip
            public const float SummitRunRadiusM = 100f;    // or within 100 m of the outline of a run a lift serves
        }

        /// <summary>The ski school (SchoolRule aliases these; ResortBatch CG-1).</summary>
        public static class School
        {
            public const double ScoreValue = 12.0;         // +12 to S while a green run counts
            public const double DemandFactor = 1.2;        // locals' ski-day chance × 1.2
        }

        /// <summary>The ski patrol (PatrolRule aliases these; ResortBatch CG-1).</summary>
        public static class Patrol
        {
            public const float RadiusM = 1000f;            // expert runs within 1 km
            public const double ExpertFactor = 1.15;       // × 1.15
            public const double BackcountryServedMin = 0.70; // a patrolled unserved run's served factor ≥ 70 %
        }

        /// <summary>The "Lodge spend per guest" option (SkiMoneyRules aliases these).</summary>
        public static class LodgeSpend
        {
            // Default 80 / 100 / 140 per paying guest at the A-frame and hut / the chalet / the summit and grand lodges (x1 / x1.25 / x1.75).
            // 0 turns it off. It pays for the staff: with the lifts' and the larger lodges' jobs, a small and a mid-size resort run about
            // break-even at default prices (FinanceReferenceTests FR14). The slider leaves room above the default.
            public const int Default = 80, Max = 200, Step = 5;

            /// <summary>The share of a guest's lodge spend that is lunch, in percent. It books at the lodge where the guest sits down for
            /// lunch on the hill (that lodge's tier), the rest (rentals, shops, breakfast, coffee) at the arrival lodge. A guest who does not
            /// lunch on the hill eats at the arrival lodge: the lunch share books there when the lunch window closes. So a one-lodge
            /// resort earns what it did before; only the tier of the lodge that sells the lunch changes. 40: at real resorts dining is
            /// about as large as rentals and retail together, and lunch is the larger part of dining but not all of it (breakfast, coffee
            /// and apres stay at the base; unverified ratio, a design pick).</summary>
            public const int LunchPercent = 40;
        }

        /// <summary>The approach pin ceiling is max(this, HangM + ApproachPinHangMarginM).</summary>
        public const float ApproachPinCeilingFloorM = 4.0f;
        public const float ApproachPinHangMarginM = 1.5f;
        /// <summary>8 m pieces per km: LinePerKm = LineBuildPer8m × 125.</summary>
        public const int PiecesPerKm = 125;

        /// <summary>The fixed-grip stations' HV stub tip z (SkiBaseStationBuilding.Prefab:92, SkiTopStationBuilding.Prefab:86).
        /// StationAlign aliases it. Every reader that has a station uses StationDef.StubTipLocalZ (−16 on the DQ and gondola
        /// stations).</summary>
        public const float StubTipLocalZ = -12f;

        public const string MarkerPrefab = Names.Marker;

        /// <summary>5 rows, APPEND ONLY. Lifts[0] = fixedGrip forever.</summary>
        public static readonly IReadOnlyList<LiftTypeDef> Lifts;
        /// <summary>10 rows: one Base and one Top per lift type.</summary>
        public static readonly IReadOnlyList<StationDef> Stations;
        /// <summary>5 rows, APPEND ONLY. Lodges[0] = the A-frame forever.</summary>
        public static readonly IReadOnlyList<LodgeDef> Lodges;
        public static readonly IReadOnlyList<DepotDef> Depots;     // 2 rows
        public static readonly IReadOnlyList<SchoolDef> Schools;   // 1 row
        public static readonly IReadOnlyList<PatrolDef> Patrols;   // 2 rows
        public static readonly IReadOnlyList<OperationsDef> Operations;   // 2 rows: the grooming shed, the pump house
        /// <summary>The avalanche cannon. Its gas is AvalancheCannonRules.GasPerTrail, so the building has no monthly upkeep.</summary>
        public static readonly OperationsDef Cannon;
        public static readonly IReadOnlyList<SignDef> Signs;       // 2 rows: the straight sign and the angled one (both are the gate)
        /// <summary>Natural 3 "runNatural", Groomed 0, Snowmaking 1, Night 2 (the NAMES-block order).</summary>
        public static readonly IReadOnlyList<RunDef> Runs;
        /// <summary>The ONE build-item table (37 rows in strip order, in the BUILD-ITEMS block below).</summary>
        public static readonly IReadOnlyList<BuildItemDef> BuildItems;
        /// <summary>The static initializer's sanity findings. EMPTY when sane. The initializer NEVER throws.</summary>
        public static readonly IReadOnlyList<string> Problems;
        /// <summary>Names whose flag is Expected / pending (computed).</summary>
        public static readonly int ExpectedNameCount, PendingNameCount;

        // The ONE build-item table. The markers sit INSIDE the braces, so every line between them is a row. LiftBatch CT-9 / CT-14 and
        // check-bundle R16 parse it as text with
        // ^\s*new BuildItemDef\("(\w+)",\s*Names\.(\w+),\s*BuildItemKind\.(\w+),\s*"(\w*)",\s*(-?\d+)\),\s*$
        // Order = the strip order (the TS table mirrors it row by row). Run kinds = RunKind (EntityRef.cs:91-97: Groomed 0, Snowmaking 1,
        // Night 2, Natural 3).
        private static readonly BuildItemDef[] s_BuildItemTable =
        {
            // BUILD-ITEMS-BEGIN
            new BuildItemDef("sign", Names.Sign, BuildItemKind.Sign, "", -1),
            new BuildItemDef("lodge", Names.LodgeAFrame, BuildItemKind.Lodge, "", -1),
            new BuildItemDef("lodgeHut", Names.LodgeHut, BuildItemKind.Lodge, "", -1),
            new BuildItemDef("lodgeMid", Names.LodgeMid, BuildItemKind.Lodge, "", -1),
            new BuildItemDef("lodgeSummit", Names.LodgeSummit, BuildItemKind.Lodge, "", -1),
            new BuildItemDef("lodgeGrand", Names.LodgeGrand, BuildItemKind.Lodge, "", -1),
            new BuildItemDef("busDepot", Names.BusDepot, BuildItemKind.Depot, "", -1),
            new BuildItemDef("busStation", Names.BusStation, BuildItemKind.Depot, "", -1),
            new BuildItemDef("school", Names.School, BuildItemKind.School, "", -1),
            new BuildItemDef("patrolHut", Names.PatrolHut, BuildItemKind.Patrol, "", -1),
            new BuildItemDef("patrolHQ", Names.PatrolHQ, BuildItemKind.Patrol, "", -1),
            new BuildItemDef("baseStation", Names.StationFixedGripBase, BuildItemKind.Station, "fixedGrip", -1),
            new BuildItemDef("topStation", Names.StationFixedGripTop, BuildItemKind.Station, "fixedGrip", -1),
            new BuildItemDef("lift", Names.LineFixedGrip, BuildItemKind.Line, "fixedGrip", -1),
            new BuildItemDef("baseStationDetachable", Names.StationDetachableBase, BuildItemKind.Station, "detachable", -1),
            new BuildItemDef("topStationDetachable", Names.StationDetachableTop, BuildItemKind.Station, "detachable", -1),
            new BuildItemDef("liftDetachable", Names.LineDetachable, BuildItemKind.Line, "detachable", -1),
            new BuildItemDef("baseStationGondola", Names.StationGondolaBase, BuildItemKind.Station, "gondola", -1),
            new BuildItemDef("topStationGondola", Names.StationGondolaTop, BuildItemKind.Station, "gondola", -1),
            new BuildItemDef("liftGondola", Names.LineGondola, BuildItemKind.Line, "gondola", -1),
            new BuildItemDef("baseStationTram", Names.StationTramBase, BuildItemKind.Station, "tram", -1),
            new BuildItemDef("topStationTram", Names.StationTramTop, BuildItemKind.Station, "tram", -1),
            new BuildItemDef("liftTram", Names.LineTram, BuildItemKind.Line, "tram", -1),
            new BuildItemDef("baseStationTbar", Names.StationTBarBase, BuildItemKind.Station, "tbar", -1),
            new BuildItemDef("topStationTbar", Names.StationTBarTop, BuildItemKind.Station, "tbar", -1),
            new BuildItemDef("liftTbar", Names.LineTBar, BuildItemKind.Line, "tbar", -1),
            new BuildItemDef("runNatural", Names.RunNatural, BuildItemKind.Run, "", 3),
            new BuildItemDef("runGroomed", Names.RunGroomed, BuildItemKind.Run, "", 0),
            new BuildItemDef("runSnowmaking", Names.RunSnowmaking, BuildItemKind.Run, "", 1),
            new BuildItemDef("runNight", Names.RunNight, BuildItemKind.Run, "", 2),
            new BuildItemDef("runCatTrack", Names.RunCatTrack, BuildItemKind.Run, "", 4),
            new BuildItemDef("safetyFence", Names.SafetyFence, BuildItemKind.Fence, "", -1),
            new BuildItemDef("ropeLine", Names.RopeLine, BuildItemKind.Fence, "", -1),
            new BuildItemDef("snowShed08", Names.SnowShed08, BuildItemKind.Shed, "", -1),
            new BuildItemDef("snowShed16", Names.SnowShed16, BuildItemKind.Shed, "", -1),
            new BuildItemDef("snowShed24", Names.SnowShed24, BuildItemKind.Shed, "", -1),
            new BuildItemDef("groomingShed", Names.GroomingShed, BuildItemKind.Operations, "", -1),
            new BuildItemDef("pumpHouse", Names.PumpHouse, BuildItemKind.Operations, "", -1),
            new BuildItemDef("avalancheCannon", Names.AvalancheCannon, BuildItemKind.Cannon, "", -1),
            // BUILD-ITEMS-END
        };

        // Lookups (Ordinal). The static constructor fills them once. The first entry wins on a clash, and Sanity reports it.
        private static readonly Dictionary<string, LiftTypeDef> s_ByLine = new Dictionary<string, LiftTypeDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, LiftTypeDef> s_ByCarrier = new Dictionary<string, LiftTypeDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, LiftTypeDef> s_ByGrip = new Dictionary<string, LiftTypeDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, LiftTypeDef> s_ById = new Dictionary<string, LiftTypeDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, StationDef> s_Stations = new Dictionary<string, StationDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, LodgeDef> s_Lodges = new Dictionary<string, LodgeDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, DepotDef> s_Depots = new Dictionary<string, DepotDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, SchoolDef> s_Schools = new Dictionary<string, SchoolDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, PatrolDef> s_Patrols = new Dictionary<string, PatrolDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, OperationsDef> s_Operations = new Dictionary<string, OperationsDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, SignDef> s_Signs = new Dictionary<string, SignDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, RunDef> s_Runs = new Dictionary<string, RunDef>(StringComparer.Ordinal);
        private static readonly Dictionary<string, CatalogName> s_ByName = new Dictionary<string, CatalogName>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> s_ItemIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly IReadOnlyList<CatalogName> s_AllNames;
        private static readonly StationDef[] s_StationOf;   // [liftTypeIndex * 2 + (int)role]

        /// <summary>Rows first, then the name list, then the lookups and the sanity findings. Never throws.</summary>
        static SkiCatalog()
        {
            var problems = new List<string>();
            LiftTypeDef[] lifts = new LiftTypeDef[0];
            StationDef[] stations = new StationDef[0];
            LodgeDef[] lodges = new LodgeDef[0];
            DepotDef[] depots = new DepotDef[0];
            SchoolDef[] schools = new SchoolDef[0];
            PatrolDef[] patrols = new PatrolDef[0];
            OperationsDef[] operations = new OperationsDef[0];
            OperationsDef cannon = null;
            SignDef[] signs = new SignDef[0];
            RunDef[] runs = new RunDef[0];
            BuildItemDef[] items = s_BuildItemTable ?? new BuildItemDef[0];
            var all = new List<CatalogName>(32);
            var stationOf = new StationDef[0];
            int expectedNames = 0, pendingNames = 0;
            try
            {
                // Lift rows. Sources: rates, line cost, station costs, weights and summer share = the design numbers. The triple =
                // FixedGrip consts. MaxPylon / slope / hanging come from the line prefabs. HeightRange.min = the clearance formula.
                // Elevation max: FG SkiChairliftHV.Prefab:19 (16), DQ 10, gondola lattice-towers 40 − 12, tram lattice-towers 30.
                var specs = new[]
                {
                    new LiftTypeSpec
                    {
                        Id = FixedGrip.Id, LinePrefab = Names.LineFixedGrip, PiecePrefab = "SkiChairliftPiece",
                        LineItemId = FixedGrip.BuildItemId, CarrierPrefabs = new[] { Names.CarrierFixedGrip },
                        Jobs = 1,
                        Mover = MoverKind.Loop, SeatsPerCarrier = FixedGrip.SeatsPerCarrier, SpeedMps = FixedGrip.SpeedMps,
                        GaugeHalfM = FixedGrip.GaugeHalfM, HangM = FixedGrip.HangM, GripTopAboveRopeM = FixedGrip.GripTopAboveRopeM,
                        CarrierHalfWidthM = 0.9f,                                       // carriers.json tr bench_m 1.8 / 2
                        AxleM = FixedGrip.AxleM, RopeSeatM = FixedGrip.RopeSeatM, AimHeightM = FixedGrip.AimHeightM, SpacingM = FixedGrip.SpacingM,
                        DesignSpacingM = FixedGrip.DesignSpacingM, ServeRule = ServeRuleKind.AlongLine,
                        ServeRadiusM = FixedGrip.ServeRadiusM, TopMarginM = FixedGrip.TopMarginM,
                        FixedPerMonth = FixedGrip.FixedPerMonth, PerKmPerMonth = FixedGrip.PerKmPerMonth,
                        LineBuildPer8m = FixedGrip.LineBuildPer8m,
                        ElevationCostPer10m = 5,                       // SkiChairliftPiece.Prefab:66 m_ElevationCost
                        StationCostBase = 60000, StationCostTop = 30000,   // SkiBase/TopStationBuilding.Prefab PlaceableObject (CT-12)
                        ScoreValue = FixedGrip.ScoreValue, SummerShare = FixedGrip.SummerShare,
                        // SkiChairliftHV.Prefab:292 / :288 / :293, PlaceableNet :19. SkiLiftHaulRopeB 0.03. SkiChairliftPiece.Prefab:133.
                        // Elevation max 16 equals SkiChairliftHV.Prefab:19 m_ElevationRange.max (CT-12). The FG ladder grounds exactly to
                        // 16, so there are 0 m of margin. FG24 stays unneeded only while ≤ 16.
                        Envelope = new LiftEnvelope(60f, 0.8f, 0.02f, 0.02f, 4f, 16f),   // net + own rope lane 0.02 (rope sag round, docs research rope-sag)
                        CloseElectricityView = FixedGrip.CloseElectricityView, LineExpected = true,
                        // Pivots of the split meshes (lift_chair.py --split --envelope, SkiLiftChair6O + SkiLiftChair6GripO). Prefab frame:
                        // x lateral, y up, z travel. Grip passage envelope: the clamp block, clevis and pins 0.20 m outboard, the jaw
                        // plate on the rope. The pin is 0.1405 below the rope and 0.20 outboard. Rigid offset (-0.2, 2.1795) + (0, 0.1955)
                        // - (-0.2, 0.055) = (0, 2.32) = hang - grip top (CT-17).
                        GripPrefab = Names.GripFixedGrip, GripExpected = true,
                        Pivots = new CarrierPivots(new float3(0f, 0.1955f, 0f), new float3(-0.2f, 0.055f, 0f), new float3(-0.2f, 2.1795f, 0f)),
                        SeatTopM = FixedGrip.SeatTopM, SeatZM = FixedGrip.SeatZM,
                        // The bench: carriers.json tr bench_m 1.8 / 2; the cushion 0.52 deep (lift_chair.py seat_depth).
                        RoomHalfXM = 0.9f, RoomHalfZM = 0.26f,
                    },
                    new LiftTypeSpec
                    {
                        Id = "detachable", LinePrefab = Names.LineDetachable, PiecePrefab = "SkiDetachablePiece",
                        LineItemId = "liftDetachable", CarrierPrefabs = new[] { Names.CarrierDetachable },
                        Jobs = 2,
                        Mover = MoverKind.Loop, SeatsPerCarrier = 4, SpeedMps = 5.0f,     // carriers.json dq seats 4
                        GaugeHalfM = 2.6f, HangM = 3.3f, GripTopAboveRopeM = 0.22f,      // carriers.json dq
                        CarrierHalfWidthM = 1.2f,                                       // carriers.json dq bench_m 2.4 / 2
                        AxleM = 8.0f,                                                   // SkiLiftTowerDQ10O.manifest.json axle
                        RopeSeatM = 0.2589f,                                            // SkiLiftTowerDQ*Q manifests rope_on_crown.seat
                        AimHeightM = 9.0f,                                              // SkiLiftTowerDQ10O.manifest.json catalog_handoff.AimHeightM
                        SpacingM = 22.5f, DesignSpacingM = 30f,                         // rides 28-34 m (course model 31, in game 28): 2,400/h
                        ServeRule = ServeRuleKind.AlongLine, ServeRadiusM = FixedGrip.ServeRadiusM, TopMarginM = FixedGrip.TopMarginM,
                        FixedPerMonth = 2500f, PerKmPerMonth = 1000f, LineBuildPer8m = 120, ElevationCostPer10m = 10,
                        StationCostBase = 125000, StationCostTop = 65000, ScoreValue = 15.0, SummerShare = 0.25,
                        Envelope = new LiftEnvelope(90f, 0.9f, 0.025f, 0.025f, 3.8f, 11f),   // max 11: DQ20 Hold E 10.52 (art-601)
                        CloseElectricityView = true, LineExpected = true,
                        // SkiDetachableHV and SkiLiftChairDQ4 exist game-side: line and carrier Expected, the row derived-Expected.
                        CarrierExpected = new[] { true },
                        // Pivots of the split meshes (SkiLiftChairDQ4N + SkiLiftChairDQ4GripO: the O grip moves its carriage 0.25 m
                        // outboard, pins unchanged). The pin is 0.258 below the rope on the outboard C-hanger (x -0.2459, authoring -Y).
                        // Rigid offset 2.8225 + 0.3155 - 0.058 = 3.08 (CT-17).
                        GripPrefab = Names.GripDetachable, GripExpected = true,
                        Pivots = new CarrierPivots(new float3(0f, 0.3155f, 0f), new float3(-0.2459f, 0.058f, 0f), new float3(-0.2459f, 2.8225f, 0f)),
                        // The rider datum: lift_chair.py:340 DQ_SEAT_TOP 0.400 = the seat pan top 0.290 (:1113 pan z 0.262 + 0.056 / 2) + the
                        // cushion's 0.110 front (:1255-1257); the cushion center along travel = the pan center x 0.073 (:1113). CT-18.
                        SeatTopM = 0.4f, SeatZM = 0.073f,
                        // The bench: carriers.json dq bench_m 2.4 / 2; the cushion 0.50 deep (lift_chair.py:1255 cushion_profile).
                        RoomHalfXM = 1.2f, RoomHalfZM = 0.25f,
                    },
                    new LiftTypeSpec
                    {
                        Id = "gondola", LinePrefab = Names.LineGondola, PiecePrefab = "SkiGondolaPiece",
                        LineItemId = "liftGondola", CarrierPrefabs = new[] { Names.CarrierGondola },
                        Jobs = 2,
                        Mover = MoverKind.Loop, SeatsPerCarrier = 8, SpeedMps = 5.5f,     // carriers.json gd8
                        GaugeHalfM = 3.0f, HangM = 4.5f, GripTopAboveRopeM = 0.08f,      // carriers.json gd8 (cabin lens)
                        CarrierHalfWidthM = 1.28f,                                      // carriers.json gd8 bounds_lat_m [-1.05, 1.28]: the skis in the holders
                        AxleM = 10.0f,
                        RopeSeatM = 0.284f,                                             // SkiLiftTowerGD*Q manifests rope_on_crown.seat
                        AimHeightM = 11.0f,                                            // axle 10 / comm 11.2
                        SpacingM = 40f, DesignSpacingM = 60f,                           // rides 46-62 m (in game 61.5). Design 60 m: 2,640/h. SpacingM mirrors SkiGondolaHV m_Spacing (140 m edges spawn 3 cabins, not 2)
                        ServeRule = ServeRuleKind.AlongLine, ServeRadiusM = FixedGrip.ServeRadiusM, TopMarginM = FixedGrip.TopMarginM,
                        FixedPerMonth = 4000f, PerKmPerMonth = 1500f, LineBuildPer8m = 175, ElevationCostPer10m = 15,
                        StationCostBase = 190000, StationCostTop = 110000, ScoreValue = 25.0, SummerShare = 0.25,
                        Envelope = new LiftEnvelope(250f, 1.2f, 0.025f, 0.025f, 4f, 28f),
                        CloseElectricityView = true, LineExpected = true,
                        // SkiGondolaHV and SkiGondolaCabin8 exist game-side: line and carrier Expected, the row derived-Expected.
                        CarrierExpected = new[] { true },
                        // Pivots of the split meshes (lift_cabin.py --split, SkiGondolaCabin8B + SkiGondolaCabin8GripC: the C grip
                        // has its jaw bar inboard, pins unchanged). The pin is 0.504 below the rope on the outboard hanger (x -0.655).
                        // Rigid offset 3.9165 + 0.5735 - 0.07 = 4.42 (CT-17).
                        GripPrefab = Names.GripGondola, GripExpected = true,
                        Pivots = new CarrierPivots(new float3(0f, 0.5735f, 0f), new float3(-0.655f, 0.07f, 0f), new float3(-0.655f, 3.9165f, 0f)),
                        // The standing floor = the lowest point (lift_terminal_detach.py:312-313 gd8 seat_top_m 0.0: "cabin: floor = lowest
                        // point"; its boarding deck sits GONDOLA_STEP_IN under it), centered (symmetric cabin). CT-18.
                        SeatTopM = 0f, SeatZM = 0f,
                        // The room: carriers.json gd8 bounds (lateral -1.05..1.10, travel half 1.18) less the wall; the hull tapers
                        // toward the floor, so the floor plan is narrower (RoomHalfXM unmeasured at the floor; CT-19 reads the bounds).
                        RoomHalfXM = 0.95f, RoomHalfZM = 1.05f,
                    },
                    new LiftTypeSpec
                    {
                        Id = "tram", LinePrefab = Names.LineTram, PiecePrefab = "SkiTramPiece",
                        LineItemId = "liftTram", CarrierPrefabs = new[] { Names.CarrierTram },
                        Jobs = 3,
                        Mover = MoverKind.Shuttle, SeatsPerCarrier = 100, SpeedMps = 10.0f,  // cabins.md §8.1
                        GaugeHalfM = 5.5f,                                              // the track ropes = the HV lanes
                        CarrierHalfWidthM = 1.9f,                                       // carriers.json tram bounds_lat_half_m
                        HangM = 10.5f, GripTopAboveRopeM = 0.5f,                        // carriers.json tram (cabin lens)
                        AxleM = 26.25f,                                                 // SkiTramTower30A.manifest.json stubs y
                        AimHeightM = 26.25f,                                            // lattice-towers §15.1
                        SpacingM = 0f, DesignSpacingM = 0f,                             // 2 cabins hosted on the base station
                        ServeRule = ServeRuleKind.TerminalsOnly, ServeRadiusM = 300f, TopMarginM = 15f,
                        FixedPerMonth = 5500f, PerKmPerMonth = 2250f, LineBuildPer8m = 270, ElevationCostPer10m = 25,
                        StationCostBase = 300000, StationCostTop = 190000, ScoreValue = 30.0, SummerShare = 1.0,
                        Envelope = new LiftEnvelope(1000f, 2.5f, 0.04f, 0.04f, 11.75f, 30f),
                        CloseElectricityView = true, LineExpected = true,
                        // SkiTramCabin and SkiTramHV exist game-side: both names Expected, the row derived-Expected.
                        CarrierExpected = new[] { true },
                        // The shuttle profile. Accel 0.8 m/s² (real jig-back trams ≈ 0.5-1.0, unverified). Dwell 60 s (carriers.json tram
                        // dwell_s 60, CT-11).
                        AccelMps2 = 0.8f, DwellS = 60f,
                        // Pivots of the split meshes (lift_cabin.py --split, SkiTramCabinB + SkiTramCarriageB). The pin is at the lug
                        // center under the carriage head, K = 10.2565 above the cabin's lowest vertex (was hang - 0.12 = 10.38, and
                        // carriers.json pivot_k_m follows). The pin is 0.2565 ABOVE the track-rope contact. Rigid offset 10.2565 + 0.478 -
                        // 0.7345 = 10.0 (CT-17). The carriage is the grip. The base station hosts it, like the cabin.
                        GripPrefab = Names.GripTram, GripExpected = true,
                        Pivots = new CarrierPivots(new float3(0f, 0.478f, 0f), new float3(0f, 0.7345f, 0f), new float3(0f, 10.2565f, 0f)),
                        // The standing floor: the interior floor 0.30 over the pivot (floor underside) = lift_cabin.py:3053 TRAM_STATION
                        // deck_y 6.30 - (track_y 16.00 - (hang 10.50 - grip 0.50)) (:290), centered (symmetric cabin). CT-18.
                        SeatTopM = 0.3f, SeatZM = 0f,
                        // The standing floor inside the walls: the body profile at the floor (lift_cabin.py T profile knot (0.30, 3.85,
                        // 1.85)) has its glass plane at about 1.805 across (single-surface walls, corner radius 0.35, reveal 0.045) and
                        // the sliding doors at travel 0 on both long sides; the room keeps 0.25 clear of the glass and 0.30 of the ends.
                        // CT-19.
                        RoomHalfXM = 1.55f, RoomHalfZM = 3.55f,
                    },
                    new LiftTypeSpec
                    {
                        // The surface lift. The carrier body is the stick (cord, handle, crossbar), its grip the hanger (clamp, neck, box).
                        Id = "tbar", LinePrefab = Names.LineTBar, PiecePrefab = "SkiTBarPiece",
                        LineItemId = "liftTbar", CarrierPrefabs = new[] { Names.CarrierTBar },
                        Jobs = 1,
                        Mover = MoverKind.Loop, SeatsPerCarrier = 2, SpeedMps = 2.5f,
                        GaugeHalfM = 1.5f,
                        // The rope to the crossbar of a bar at rest (TBarRules.RestReachM), so nothing of it counts over the rope.
                        HangM = 2.60f, GripTopAboveRopeM = 0f,
                        CarrierHalfWidthM = 0.47f,                                      // the crossbar 0.94 / 2
                        AxleM = 3.8674f, RopeSeatM = 0.2326f,                           // the rope at 4.10 on the lowest tower
                        AimHeightM = 3.4f,                                              // the station rope
                        SpacingM = 10.9f, DesignSpacingM = 15f,                         // a bar every 15 m on average, 12.6 to 19.4 by line: 1,200/h, 930 to 1,430
                        ServeRule = ServeRuleKind.AlongLine, ServeRadiusM = FixedGrip.ServeRadiusM, TopMarginM = FixedGrip.TopMarginM,
                        FixedPerMonth = 650f, PerKmPerMonth = 250f, LineBuildPer8m = 30, ElevationCostPer10m = 3,
                        // Half a fixed-grip's price and score. Its riders ski up on the snow: no summer share.
                        StationCostBase = 30000, StationCostTop = 15000, ScoreValue = 3.0, SummerShare = 0.0,
                        // Height range min 1.0: up to there the game leaves the ground under the low rope alone.
                        Envelope = new LiftEnvelope(50f, 0.6f, 0.01f, 0.01f, 1.0f, 1f),
                        CloseElectricityView = true, LineExpected = true, ParkLift = true,
                        // Both parts hang from the rope point. The stick's crossbar is 0.028 over its lowest vertex: rope to lowest 2.628.
                        GripPrefab = Names.GripTBar, GripExpected = true,
                        Pivots = new CarrierPivots(new float3(0f, 2.58f, 0f), new float3(0f, 2.58f, 0f), new float3(0f, 2.628f, 0f)),
                        // The skis stand 0.80 under the crossbar and 0.18 ahead of it (TBarRules.CrossbarM, FeetAheadM), in the stick's frame.
                        SeatTopM = -0.772f, SeatZM = 0.18f,
                        // Two riders side by side, 0.6 m apart, one on each side of the stick. The stick leans, so they stand 0.2 m off SeatZM.
                        RoomHalfXM = 0.6f, RoomHalfZM = 0.36f,
                    },
                };
                lifts = new LiftTypeDef[specs.Length];
                for (int i = 0; i < specs.Length; i++)
                    lifts[i] = new LiftTypeDef(i, specs[i]);

                // Station rows. Wheel = bullwheel center at rope height, prefab-local (x, y = rope, z). NaN = no loop (Shuttle). Per-type
                // sources (station manifests, lift_terminal.py) and the tram base's game-frame mirror (axis +4.00, docks 9.50 / −1.50):
                // EngineNotes/SkiCatalog.md. BuildCost = the type's StationCost{Base,Top} (Sanity checks it).
                float nan = float.NaN;
                stations = new[]
                {
                    // Per-row stub tip. The DQ / gondola / tram rows are Expected (the prefabs are game-side and mirrored. CT-12 costs
                    // 125,000 / 65,000 / 190,000 / 110,000 / 300,000 / 190,000 equal the mirror).
                    // The last number: StationDef.PadBackLocalZ (the pad's back edge; NaN = keeps the slope).
                    Station(lifts, Names.StationFixedGripBase, StationRole.Base, FixedGrip.Id, new float3(0f, 3.55f, 0.2f), StubTipLocalZ, 60000, "baseStation", true, 5.84f, 12f, -24f).WithLvStub(new float3(5.7f, 0f, 4.5f), new float3(5.7f, 0f, 1.5f)).WithRopeAnchorZ(-7.025f),
                    Station(lifts, Names.StationFixedGripTop, StationRole.Top, FixedGrip.Id, new float3(0f, 3.75f, 0f), StubTipLocalZ, 30000, "topStation", true, 5.24f, 12f, nan).WithRopeAnchorZ(-5.025f),
                    Station(lifts, Names.StationDetachableBase, StationRole.Base, "detachable", new float3(0f, 3.70f, 9.60f), -16f, 125000, "baseStationDetachable", true, 3.70f, 16f, -28f).WithLvStub(new float3(-6f, 0f, -11.5f), new float3(-6f, 0f, -14.5f)).WithRopeAnchorZ(-11.125f),
                    Station(lifts, Names.StationDetachableTop, StationRole.Top, "detachable", new float3(0f, 3.70f, 5.60f), -16f, 65000, "topStationDetachable", true, 3.70f, 16f, -16f).WithRopeAnchorZ(-12.125f),
                    Station(lifts, Names.StationGondolaBase, StationRole.Base, "gondola", new float3(0f, 4.85f, 9.40f), -16f, 190000, "baseStationGondola", true, 4.85f, 16f, -28f).WithLvStub(new float3(-6f, 0f, -11.5f), new float3(-6f, 0f, -14.5f)).WithRopeAnchorZ(-11.125f),
                    Station(lifts, Names.StationGondolaTop, StationRole.Top, "gondola", new float3(0f, 4.85f, 5.40f), -16f, 110000, "topStationGondola", true, 4.85f, 16f, -16f).WithRopeAnchorZ(-12.125f),
                    // The tram's two docks at the track rope (SkiTram{Base,Top}StationA.manifest.json prefab_contract.docks[0..1].rope,
                    // levels identical on base and top). The base hosts the cabins. The lot of the base is 6 x 3 (the new cell on the
                    // clock-tower side), so its building sits 4 m off the origin. In the game frame the line axis is at prefab x +4.00. The
                    // docks A / B are (9.50 / -1.50) = hosted cabin entries 0 / 1 (A = the +X bay, B = the -X bay). The top is unchanged.
                    Station(lifts, Names.StationTramBase, StationRole.Base, "tram", new float3(nan, nan, nan), -12f, 300000, "baseStationTram", true,
                            new float3(9.50f, 16.00f, -5.50f), new float3(-1.50f, 16.00f, -5.50f), true, 4.00f, 16.00f, 12f, -12f).WithLvStub(new float3(-12f, 0f, -9f), new float3(-12f, 0f, -12f)).WithRopeAnchorZ(-12f),
                    Station(lifts, Names.StationTramTop, StationRole.Top, "tram", new float3(nan, nan, nan), -12f, 190000, "topStationTram", true,
                            new float3(-5.50f, 16.00f, -5.50f), new float3(5.50f, 16.00f, -5.50f), false, 0f, 16.00f, 12f, nan).WithRopeAnchorZ(-12f),
                    // The T-bar's lots are 16 x 16 m: the rope anchors lie close to the wheel, and the first tower must stand near them.
                    Station(lifts, Names.StationTBarBase, StationRole.Base, "tbar", new float3(0f, 3.40f, 0f), -8f, 30000, "baseStationTbar", true, 3.40f, 8f, -8f).WithLvStub(new float3(-5.7f, 0f, -4.5f), new float3(-5.7f, 0f, -7.5f)).WithRopeAnchorZ(-3.26f),
                    Station(lifts, Names.StationTBarTop, StationRole.Top, "tbar", new float3(0f, 3.40f, 0f), -8f, 15000, "topStationTbar", true, 3.40f, 8f, -20f).WithRopeAnchorZ(-2.28f),
                };

                // Lodge ladder. Jobs and Upkeep are the running numbers: ResortParkRulesSystem writes them over the prefab's at every load,
                // so a save keeps its lodges and bills these. prefabJobs / prefabUpkeep are the shipped files (CT-12). The upkeep of each lodge
                // is about what a vanilla leisure park of its pull costs (balance-pass anchors): A-frame and hut ~ CCP4_Park04 (3,500), the
                // chalet ~ CCP4_Park01 (6,000), the summit restaurant ~ ParkRestaurant02 (16.4k all in), the Grand = CCP4_Park03 (10,000,
                // attraction 40 = its base score). The jobs are above those parks: a lodge serves meals and rents skis, a park does not (r257).
                // Every row is top-level (BuildCost = PlaceableObject.m_ConstructionCost). The hut, the summit lodge and both patrol huts
                // demand nothing: jobs 0 = no Workplace. Their jobs (hut 2, summit 6, patrol 2 + 2) are signJobs, which the area's job carrier
                // holds, a road lodge or else the Welcome Sign (MountainJobsSystem, staff ride up). The lifts' jobs ride there too (LiftTypeSpec.Jobs).
                lodges = new[]
                {
                    // The A-frame = SkiAFrameDayLodge.Prefab (m_UpgradeCost 40000, m_Upkeep 3000, m_Workplaces 4, ForbidMultiple false).
                    new LodgeDef(0, "aFrame", Names.LodgeAFrame, "lodge", b: 20, e: 4, mu: 0.5, muSummit: 0.5, capacity: 360,
                                 priceTolerance: 0, jobs: 4, buildCost: 40000, upkeep: 1500, forbidMultiple: false,
                                 luxury: false, spendMultiplier: 1.0f, roadRule: LodgeRoadRule.RoadOptional, expected: true,
                                 prefabJobs: 4, prefabUpkeep: 3000),
                    new LodgeDef(1, "hut", Names.LodgeHut, "lodgeHut", b: 16, e: 4, mu: 0.5, muSummit: 0.75, capacity: 200,
                                 priceTolerance: 0, jobs: 0, buildCost: 50000, upkeep: 1500, forbidMultiple: false,
                                 luxury: false, spendMultiplier: 1.0f, roadRule: LodgeRoadRule.Mountain, expected: true, signJobs: 2,
                                 prefabUpkeep: 3000),
                    new LodgeDef(2, "mid", Names.LodgeMid, "lodgeMid", b: 30, e: 8, mu: 0.5, muSummit: 0.5, capacity: 720,
                                 priceTolerance: 20, jobs: 8, buildCost: 200000, upkeep: 4000, forbidMultiple: false,
                                 luxury: false, spendMultiplier: 1.25f, roadRule: LodgeRoadRule.RoadOptional, expected: true,
                                 prefabJobs: 12, prefabUpkeep: 8000),
                    new LodgeDef(3, "summit", Names.LodgeSummit, "lodgeSummit", b: 40, e: 12, mu: 0.5, muSummit: 1.0, capacity: 480,
                                 priceTolerance: 40, jobs: 0, buildCost: 1500000, upkeep: 8000, forbidMultiple: false,
                                 luxury: true, spendMultiplier: 1.75f, roadRule: LodgeRoadRule.Mountain, expected: true, signJobs: 6,
                                 prefabUpkeep: 18000),
                    new LodgeDef(4, "grand", Names.LodgeGrand, "lodgeGrand", b: 40, e: 12, mu: 0.6, muSummit: 0.6, capacity: 1080,
                                 priceTolerance: 40, jobs: 16, buildCost: 1200000, upkeep: 10000, forbidMultiple: false,
                                 luxury: true, spendMultiplier: 1.75f, roadRule: LodgeRoadRule.RoadOptional, expected: true,
                                 prefabJobs: 18, prefabUpkeep: 20000),
                };

                // The Ski Bus Stop = SkiBusDepot.Prefab: a Base road row, jobs 0, upkeep 2,000, a 2 x 1 lot on mesh SkiBusDepotA.
                // The Ski Bus Station: a 5 x 5 lot. Its upkeep pays its first bus (SkiBusStationPlan.Billed). Pending: no tile until the prefab is there.
                depots = new[]
                {
                    new DepotDef(Names.BusDepot, "busDepot", buildCost: 60000, upkeep: 2000, roadRule: LodgeRoadRule.Base, expected: true),
                    new DepotDef(Names.BusStation, "busStation", buildCost: 100000, upkeep: 6000, roadRule: LodgeRoadRule.Base, expected: false),
                };

                // School and patrol (the school is a Base road row, patrol huts stay roadless and are not written)
                schools = new[]
                {
                    // SkiSchool.Prefab: jobs 4 in the file, upkeep 3,000. The running jobs are written at load like a lodge's.
                    new SchoolDef(Names.School, "school", School.ScoreValue, School.DemandFactor, jobs: 6, buildCost: 80000,
                                  upkeep: 3000, forbidMultiple: true, roadRule: LodgeRoadRule.Base, expected: true, prefabJobs: 4),
                };
                patrols = new[]
                {
                    new PatrolDef(Names.PatrolHut, "patrolHut", Patrol.RadiusM, Patrol.ExpertFactor, Patrol.BackcountryServedMin,
                                  jobs: 0, buildCost: 15000, upkeep: 1500, forbidMultiple: false, roadRule: LodgeRoadRule.None,
                                  expected: true, signJobs: 2),
                    new PatrolDef(Names.PatrolHQ, "patrolHQ", Patrol.RadiusM, Patrol.ExpertFactor, Patrol.BackcountryServedMin,
                                  jobs: 0, buildCost: 15000, upkeep: 1500, forbidMultiple: false, roadRule: LodgeRoadRule.None,
                                  expected: true, signJobs: 2),
                };

                // The grooming shed and the pump house. PLACEHOLDER numbers, not balanced yet: build cost 60,000 / 45,000, upkeep 1,500 each
                // (the patrol hut's). The prefabs' m_ConstructionCost and m_Upkeep must equal them (LiftBatch CT-12).
                operations = new[]
                {
                    new OperationsDef(Names.GroomingShed, "groomingShed", buildCost: 60000, upkeep: 1500, expected: true),
                    new OperationsDef(Names.PumpHouse, "pumpHouse", buildCost: 45000, upkeep: 1500, expected: true),
                };
                cannon = new OperationsDef(Names.AvalancheCannon, "avalancheCannon", buildCost: AvalancheCannonRules.BuildCost, upkeep: 0, expected: true);

                // Sign: SkiResortGate.Prefab:25 PlaceableObject m_ConstructionCost must equal this 12000. LiftBatch CT-12 fails on any
                // difference. The hub writes one "[items] drift" WARN per load while the two disagree.
                signs = new[]
                {
                    new SignDef(Names.Sign, "sign", 12000, true),
                };

                runs = new[]
                {
                    new RunDef(RunKind.Natural, Names.RunNatural, "runNatural"),
                    new RunDef(RunKind.Groomed, Names.RunGroomed, "runGroomed"),
                    new RunDef(RunKind.Snowmaking, Names.RunSnowmaking, "runSnowmaking"),
                    new RunDef(RunKind.Night, Names.RunNight, "runNight"),
                    new RunDef(RunKind.CatTrack, Names.RunCatTrack, "runCatTrack"),
                };

                all = NameList(lifts, MarkerPrefab, stations, lodges, schools, patrols, signs, runs,
                               new[]
                               {
                                   new CatalogName(Names.SafetyFence, TypeFence, CatalogKind.Fence, "safetyFence", true),
                                   new CatalogName(Names.RopeLine, TypeFence, CatalogKind.Fence, "ropeLine", true),
                               }, depots,
                               new[]
                               {
                                   new KeyValuePair<string, string>(Names.SnowShed08, "snowShed08"),
                                   new KeyValuePair<string, string>(Names.SnowShed16, "snowShed16"),
                                   new KeyValuePair<string, string>(Names.SnowShed24, "snowShed24"),
                               }, operations, cannon);
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Expected)
                        expectedNames++;
                    else
                        pendingNames++;
                }

                for (int i = 0; i < all.Count; i++)
                    AddFirst(s_ByName, all[i].Name, all[i]);
                for (int i = 0; i < lifts.Length; i++)
                {
                    LiftTypeDef l = lifts[i];
                    AddFirst(s_ById, l.Id, l);
                    AddFirst(s_ByLine, l.LinePrefab, l);
                    for (int c = 0; c < l.CarrierPrefabs.Count; c++)
                        AddFirst(s_ByCarrier, l.CarrierPrefabs[c], l);
                    if (l.GripPrefab != null)
                        AddFirst(s_ByGrip, l.GripPrefab, l);
                }
                stationOf = new StationDef[lifts.Length * 2];
                for (int i = 0; i < stations.Length; i++)
                {
                    StationDef s = stations[i];
                    AddFirst(s_Stations, s.Prefab, s);
                    int slot = s.LiftTypeIndex * 2 + (int)s.Role;
                    if (s.LiftTypeIndex >= 0 && s.LiftTypeIndex < lifts.Length && (int)s.Role < 2 && stationOf[slot] == null)
                        stationOf[slot] = s;
                }
                for (int i = 0; i < lodges.Length; i++)
                    AddFirst(s_Lodges, lodges[i].Prefab, lodges[i]);
                for (int i = 0; i < depots.Length; i++)
                    AddFirst(s_Depots, depots[i].Prefab, depots[i]);
                for (int i = 0; i < schools.Length; i++)
                    AddFirst(s_Schools, schools[i].Prefab, schools[i]);
                for (int i = 0; i < patrols.Length; i++)
                    AddFirst(s_Patrols, patrols[i].Prefab, patrols[i]);
                for (int i = 0; i < operations.Length; i++)
                    AddFirst(s_Operations, operations[i].Prefab, operations[i]);
                for (int i = 0; i < signs.Length; i++)
                    AddFirst(s_Signs, signs[i].Prefab, signs[i]);
                for (int i = 0; i < runs.Length; i++)
                    AddFirst(s_Runs, runs[i].Prefab, runs[i]);
                for (int i = 0; i < items.Length; i++)
                {
                    if (!string.IsNullOrEmpty(items[i].Id) && !s_ItemIndex.ContainsKey(items[i].Id))
                        s_ItemIndex.Add(items[i].Id, i);
                }

                // Sanity: the generic rules (shared with LiftBatch CT-16's injected-fault twin)
                CheckRows(problems, lifts, stations, lodges, schools, patrols, signs, runs, items, all);

                // Sanity: this catalog's frozen facts (APPEND ONLY rows)
                if (lifts.Length == 0 || lifts[0].Id != FixedGrip.Id)
                    problems.Add("Lifts[0] is not '" + FixedGrip.Id + "' (APPEND ONLY: row 0 is the fixed-grip triple forever)");
                if (lodges.Length == 0 || lodges[0].Prefab != Names.LodgeAFrame)
                    problems.Add("Lodges[0] is not '" + Names.LodgeAFrame + "' (APPEND ONLY: row 0 is the A-frame forever)");
                if (lodges.Length > 0 && lodges[0].Capacity != (int)AFrameLodge.SkiersPerDay)
                    problems.Add("Lodges[0].Capacity " + lodges[0].Capacity + " != AFrameLodge.SkiersPerDay " + AFrameLodge.SkiersPerDay);
            }
            catch (Exception e)
            {
                problems.Add("the static initializer threw " + e.GetType().Name + ": " + e.Message + " — the catalog is incomplete");
            }

            Lifts = Array.AsReadOnly(lifts);
            Stations = Array.AsReadOnly(stations);
            Lodges = Array.AsReadOnly(lodges);
            Depots = Array.AsReadOnly(depots);
            Schools = Array.AsReadOnly(schools);
            Patrols = Array.AsReadOnly(patrols);
            Operations = Array.AsReadOnly(operations);
            Cannon = cannon;
            Signs = Array.AsReadOnly(signs);
            Runs = Array.AsReadOnly(runs);
            BuildItems = Array.AsReadOnly(items);
            s_AllNames = Array.AsReadOnly(all.ToArray());
            s_StationOf = stationOf;
            ExpectedNameCount = expectedNames;
            PendingNameCount = pendingNames;
            Problems = Array.AsReadOnly(problems.ToArray());
        }

        private static StationDef Station(LiftTypeDef[] lifts, string prefab, StationRole role, string liftTypeId, float3 wheel,
                                          float stubTipLocalZ, int buildCost, string item, bool expected, float ropeAnchorY, float frontZ,
                                          float padBackZ)
        {
            return Station(lifts, prefab, role, liftTypeId, wheel, stubTipLocalZ, buildCost, item, expected,
                           new float3(float.NaN), new float3(float.NaN), false, 0f, ropeAnchorY, frontZ, padBackZ);
        }

        /// <summary>A row with docks and the carrier-host flag, and the line axis x (StationDef.StubTipLocalX, 0 unless given).</summary>
        private static StationDef Station(LiftTypeDef[] lifts, string prefab, StationRole role, string liftTypeId, float3 wheel,
                                          float stubTipLocalZ, int buildCost, string item, bool expected,
                                          float3 dockLocalA, float3 dockLocalB, bool hostsCarriers, float stubTipLocalX = 0f,
                                          float ropeAnchorY = float.NaN, float frontZ = float.NaN, float padBackZ = float.NaN)
        {
            int index = -1;
            for (int i = 0; i < lifts.Length; i++)
            {
                if (lifts[i].Id == liftTypeId)
                {
                    index = i;
                    break;
                }
            }
            return new StationDef(prefab, role, liftTypeId, wheel, stubTipLocalZ, buildCost, item, expected, index,
                                  dockLocalA, dockLocalB, hostsCarriers, stubTipLocalX, ropeAnchorY, frontZ, padBackZ);
        }

        private static void AddFirst<T>(Dictionary<string, T> map, string key, T value)
        {
            if (!string.IsNullOrEmpty(key) && !map.ContainsKey(key))
                map.Add(key, value);
        }

        /// <summary>The name list in NAMES-block order. The order is: each lift type's line, then its carriers and its grip, the marker,
        /// the stations, the lodges, the bus depot, the school, the patrol huts (School and Patrol rows sit between the lodges and the
        /// sign), the sign, the runs, the fences, the snow sheds, the operations buildings, the avalanche cannon. Internal: LiftBatch CT-16 builds its twin's names
        /// with it.</summary>
        internal static List<CatalogName> NameList(IReadOnlyList<LiftTypeDef> lifts, string marker, IReadOnlyList<StationDef> stations,
                                                   IReadOnlyList<LodgeDef> lodges, IReadOnlyList<SchoolDef> schools,
                                                   IReadOnlyList<PatrolDef> patrols, IReadOnlyList<SignDef> signs,
                                                   IReadOnlyList<RunDef> runs, IReadOnlyList<CatalogName> fences = null,
                                                   IReadOnlyList<DepotDef> depots = null,
                                                   IReadOnlyList<KeyValuePair<string, string>> sheds = null,
                                                   IReadOnlyList<OperationsDef> operations = null, OperationsDef cannon = null)
        {
            var all = new List<CatalogName>(40);
            for (int i = 0; i < lifts.Count; i++)
            {
                LiftTypeDef l = lifts[i];
                all.Add(new CatalogName(l.LinePrefab, TypeLine, CatalogKind.Line, l.BuildItemId, l.LineExpected));
                for (int c = 0; c < l.Carriers.Count; c++)
                    all.Add(new CatalogName(l.Carriers[c].Prefab, TypeCarrier, CatalogKind.Carrier, null, l.Carriers[c].Expected));
                if (l.GripPrefab != null)
                    all.Add(new CatalogName(l.GripPrefab, TypeCarrier, CatalogKind.Grip, null, l.GripExpected));
            }
            if (marker != null)
                all.Add(new CatalogName(marker, TypeLine, CatalogKind.Marker, null, true));
            for (int i = 0; i < stations.Count; i++)
                all.Add(new CatalogName(stations[i].Prefab, TypeBuilding, CatalogKind.Station, stations[i].BuildItemId, stations[i].Expected));
            for (int i = 0; i < lodges.Count; i++)
                all.Add(new CatalogName(lodges[i].Prefab, TypeBuilding, CatalogKind.Lodge, lodges[i].BuildItemId, lodges[i].Expected));
            for (int i = 0; depots != null && i < depots.Count; i++)
                all.Add(new CatalogName(depots[i].Prefab, TypeBuilding, CatalogKind.Depot, depots[i].BuildItemId, depots[i].Expected));
            for (int i = 0; i < schools.Count; i++)
                all.Add(new CatalogName(schools[i].Prefab, TypeBuilding, CatalogKind.School, schools[i].BuildItemId, schools[i].Expected));
            for (int i = 0; i < patrols.Count; i++)
                all.Add(new CatalogName(patrols[i].Prefab, TypeBuilding, CatalogKind.Patrol, patrols[i].BuildItemId, patrols[i].Expected));
            for (int i = 0; i < signs.Count; i++)
                all.Add(new CatalogName(signs[i].Prefab, TypeBuilding, CatalogKind.Sign, signs[i].BuildItemId, signs[i].Expected));
            for (int i = 0; i < runs.Count; i++)
                all.Add(new CatalogName(runs[i].Prefab, TypeSurface, CatalogKind.Run, runs[i].BuildItemId, true));
            // Decor: the safety net and the rope line are net prefabs (drawn like a path), one hub tile for both
            for (int i = 0; fences != null && i < fences.Count; i++)
                all.Add(fences[i]);
            // Snow sheds: one net per width class (Key = prefab, Value = item id), placed from the hub only (no vanilla menu entry)
            for (int i = 0; sheds != null && i < sheds.Count; i++)
                all.Add(new CatalogName(sheds[i].Key, TypeShed, CatalogKind.Shed, sheds[i].Value, true));
            for (int i = 0; operations != null && i < operations.Count; i++)
                all.Add(new CatalogName(operations[i].Prefab, TypeBuilding, CatalogKind.Operations, operations[i].BuildItemId, operations[i].Expected));
            if (cannon != null)
                all.Add(new CatalogName(cannon.Prefab, TypeBuilding, CatalogKind.Cannon, cannon.BuildItemId, cannon.Expected));
            return all;
        }

        /// <summary>The generic sanity rules over any row set (the static constructor's, or LiftBatch CT-16's hand-made twin). Appends one
        /// finding per broken rule instance. It never throws on null entries it can skip.</summary>
        internal static void CheckRows(List<string> problems, IReadOnlyList<LiftTypeDef> lifts, IReadOnlyList<StationDef> stations,
                                       IReadOnlyList<LodgeDef> lodges, IReadOnlyList<SchoolDef> schools,
                                       IReadOnlyList<PatrolDef> patrols, IReadOnlyList<SignDef> signs, IReadOnlyList<RunDef> runs,
                                       IReadOnlyList<BuildItemDef> items, IReadOnlyList<CatalogName> names)
        {
            // Names: non-empty, unique. Name item ids: unique
            var byName = new Dictionary<string, CatalogName>(StringComparer.Ordinal);
            var nameItems = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                CatalogName n = names[i];
                if (string.IsNullOrEmpty(n.Name))
                {
                    problems.Add("entry " + i + " (" + n.Kind + ") has an empty prefab name");
                    continue;
                }
                if (byName.ContainsKey(n.Name))
                    problems.Add("duplicate prefab name '" + n.Name + "' (" + byName[n.Name].Kind + " and " + n.Kind + ")");
                else
                    byName.Add(n.Name, n);
                if (n.BuildItemId != null)
                {
                    if (nameItems.ContainsKey(n.BuildItemId))
                        problems.Add("build item id '" + n.BuildItemId + "' on two names ('" + nameItems[n.BuildItemId] + "' and '" + n.Name + "')");
                    else
                        nameItems.Add(n.BuildItemId, n.Name);
                }
            }

            var typeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            var lineOwner = new Dictionary<string, string>(StringComparer.Ordinal);
            var carrierOwner = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < lifts.Count; i++)
            {
                LiftTypeDef l = lifts[i];
                if (l == null)
                {
                    problems.Add("lift type " + i + " is null");
                    continue;
                }
                string at = "lift type '" + l.Id + "'";
                if (l.Index != i)
                    problems.Add(at + " has Index " + l.Index + " at position " + i + " (APPEND ONLY)");
                if (string.IsNullOrEmpty(l.Id))
                    problems.Add("lift type " + i + " has an empty Id");
                else if (typeIndex.ContainsKey(l.Id))
                    problems.Add("duplicate lift type Id '" + l.Id + "'");
                else
                    typeIndex.Add(l.Id, i);
                if (string.IsNullOrEmpty(l.LinePrefab))
                    problems.Add(at + " has no line prefab");
                else if (lineOwner.ContainsKey(l.LinePrefab))
                    problems.Add("line prefab '" + l.LinePrefab + "' in two lift types ('" + lineOwner[l.LinePrefab] + "' and '" + l.Id + "')");
                else
                    lineOwner.Add(l.LinePrefab, l.Id);
                if (string.IsNullOrEmpty(l.BuildItemId))
                    problems.Add(at + " has no line build item id");
                if (l.CarrierPrefabs.Count == 0)
                    problems.Add(at + " has no carrier prefab");
                for (int c = 0; c < l.CarrierPrefabs.Count; c++)
                {
                    string carrier = l.CarrierPrefabs[c];
                    if (string.IsNullOrEmpty(carrier))
                        continue;   // reported with the names as an empty prefab name
                    if (carrierOwner.ContainsKey(carrier))
                        problems.Add("carrier prefab '" + carrier + "' in two lift types ('" + carrierOwner[carrier] + "' and '" + l.Id + "')");
                    else
                        carrierOwner.Add(carrier, l.Id);
                }
                if (l.Mover == MoverKind.Loop)
                {
                    if (!(l.SpacingM > 0f))
                        problems.Add("Loop " + at + " has SpacingM " + l.SpacingM + " (the line prefab's m_Spacing must be > 0)");
                    if (!(l.SpeedMps > 0f))
                        problems.Add("Loop " + at + " has SpeedMps " + l.SpeedMps);
                }
                else if (l.SpacingM != 0f)
                {
                    problems.Add("Shuttle " + at + " has SpacingM " + l.SpacingM + " (its cabins are hosted, not spawned along the line: 0)");
                }
                // The shuttle profile's numbers (ShuttleProfile.Valid), and none on a Loop
                if (l.Mover == MoverKind.Shuttle)
                {
                    if (!(l.SpeedMps > 0f) || float.IsInfinity(l.SpeedMps))
                        problems.Add("Shuttle " + at + " has SpeedMps " + l.SpeedMps + " (want finite > 0)");
                    if (!(l.AccelMps2 > 0f) || float.IsInfinity(l.AccelMps2))
                        problems.Add("Shuttle " + at + " has AccelMps2 " + l.AccelMps2 + " (want finite > 0: the trapezoid's ramps)");
                    if (!(l.DwellS >= 0f) || float.IsInfinity(l.DwellS))
                        problems.Add("Shuttle " + at + " has DwellS " + l.DwellS + " (want finite ≥ 0)");
                }
                else if (l.AccelMps2 != 0f || l.DwellS != 0f)
                {
                    problems.Add("Loop " + at + " has AccelMps2 " + l.AccelMps2 + " / DwellS " + l.DwellS + " (want 0 / 0: a loop runs at constant speed)");
                }
                if (!(l.HangM > 0f))
                    problems.Add(at + " has HangM " + l.HangM);
                if (!(l.GaugeHalfM > 0f))
                    problems.Add(at + " has GaugeHalfM " + l.GaugeHalfM);
                if (!(l.CarrierHalfWidthM > 0f))
                    problems.Add(at + " has CarrierHalfWidthM " + l.CarrierHalfWidthM);
                if (l.SeatsPerCarrier <= 0)
                    problems.Add(at + " has SeatsPerCarrier " + l.SeatsPerCarrier);
                if (l.Jobs <= 0)
                    problems.Add(at + " has Jobs " + l.Jobs);
                if (!(l.SummerShare >= 0.0 && l.SummerShare <= 1.0))   // 0 = a surface lift
                    problems.Add(at + " has SummerShare " + l.SummerShare + " (want 0 ≤ λ ≤ 1)");
            }

            // Stations: a known type, the index matching it, one Base and one Top per type, wheels by mover, cost
            var bases = new int[lifts.Count];
            var tops = new int[lifts.Count];
            var hostBases = new int[lifts.Count];   // Base stations that host the type's carriers
            var stationNames = new Dictionary<string, StationDef>(StringComparer.Ordinal);
            for (int i = 0; i < stations.Count; i++)
            {
                StationDef s = stations[i];
                if (s == null)
                {
                    problems.Add("station " + i + " is null");
                    continue;
                }
                if (!string.IsNullOrEmpty(s.Prefab) && !stationNames.ContainsKey(s.Prefab))
                    stationNames.Add(s.Prefab, s);
                if (s.LiftTypeId == null || !typeIndex.TryGetValue(s.LiftTypeId, out int ti))
                {
                    problems.Add("station '" + s.Prefab + "' names an unknown lift type '" + s.LiftTypeId + "'");
                    continue;
                }
                if (s.LiftTypeIndex != ti)
                    problems.Add("station '" + s.Prefab + "' has LiftTypeIndex " + s.LiftTypeIndex + ", its type '" + s.LiftTypeId + "' is " + ti);
                if (s.Role == StationRole.Base)
                    bases[ti]++;
                else if (s.Role == StationRole.Top)
                    tops[ti]++;
                LiftTypeDef l = lifts[ti];
                bool finite = math.all(math.isfinite(s.WheelLocal));
                bool allNaN = float.IsNaN(s.WheelLocal.x) && float.IsNaN(s.WheelLocal.y) && float.IsNaN(s.WheelLocal.z);
                if (l.Mover == MoverKind.Loop && !finite)
                    problems.Add("station '" + s.Prefab + "' of Loop type '" + l.Id + "' has no finite WheelLocal");
                if (l.Mover == MoverKind.Shuttle && !allNaN)
                    problems.Add("station '" + s.Prefab + "' of Shuttle type '" + l.Id + "' has a WheelLocal (want NaN: no bullwheel arc)");
                // Docks and the carrier host by mover
                bool docksFinite = math.all(math.isfinite(s.DockLocalA)) && math.all(math.isfinite(s.DockLocalB));
                bool docksNaN = float.IsNaN(s.DockLocalA.x) && float.IsNaN(s.DockLocalA.y) && float.IsNaN(s.DockLocalA.z) &&
                                float.IsNaN(s.DockLocalB.x) && float.IsNaN(s.DockLocalB.y) && float.IsNaN(s.DockLocalB.z);
                if (l.Mover == MoverKind.Shuttle)
                {
                    if (!docksFinite)
                        problems.Add("station '" + s.Prefab + "' of Shuttle type '" + l.Id + "' has DockLocalA " + s.DockLocalA +
                                     " / DockLocalB " + s.DockLocalB + " (want both finite: the track-rope point at each bay)");
                    else if (!(math.abs((s.DockLocalA.x + s.DockLocalB.x) * 0.5f - s.StubTipLocalX) <= 1e-3f))
                        // the two bays sit on either side of the line axis (the tram base: 9.50 / -1.50 around +4.00)
                        problems.Add("station '" + s.Prefab + "' of Shuttle type '" + l.Id + "' has its docks centered on x " +
                                     ((s.DockLocalA.x + s.DockLocalB.x) * 0.5f) + ", not on its line axis StubTipLocalX " +
                                     s.StubTipLocalX);
                    if (s.HostsCarriers && s.Role == StationRole.Base)
                        hostBases[ti]++;
                    else if (s.HostsCarriers)
                        problems.Add("station '" + s.Prefab + "' of Shuttle type '" + l.Id + "' is a " + s.Role +
                                     " station that HostsCarriers (only the Base hosts the cabins, R29)");
                }
                else
                {
                    if (!docksNaN)
                        problems.Add("station '" + s.Prefab + "' of Loop type '" + l.Id + "' has a dock (want NaN: a loop has no docks)");
                    if (s.HostsCarriers)
                        problems.Add("station '" + s.Prefab + "' of Loop type '" + l.Id + "' HostsCarriers (a loop's carriers ride its line)");
                }
                int want = s.Role == StationRole.Base ? l.StationCostBase : l.StationCostTop;
                if (s.BuildCost != want)
                    problems.Add("station '" + s.Prefab + "' BuildCost " + s.BuildCost + " != its type's StationCost" + s.Role + " " + want);
            }
            for (int i = 0; i < lifts.Count; i++)
            {
                if (lifts[i] == null)
                    continue;
                if (bases[i] != 1 || tops[i] != 1)
                    problems.Add("lift type '" + lifts[i].Id + "' has " + bases[i] + " Base and " + tops[i] +
                                 " Top station(s); the two-terminal rule (LiftCensus.cs:44-47) wants exactly one each");
                if (lifts[i].Mover == MoverKind.Shuttle && hostBases[i] != 1)
                    problems.Add("Shuttle lift type '" + lifts[i].Id + "' has " + hostBases[i] +
                                 " Base station(s) that HostsCarriers (want exactly one: its cabins are hosted, R29)");
            }

            for (int i = 0; i < lodges.Count; i++)
            {
                LodgeDef d = lodges[i];
                if (d == null)
                {
                    problems.Add("lodge " + i + " is null");
                    continue;
                }
                string at = "lodge '" + d.Prefab + "'";
                if (d.Index != i)
                    problems.Add(at + " has Index " + d.Index + " at position " + i + " (APPEND ONLY)");
                if (!(d.B >= d.E && d.E > 0.0))
                    problems.Add(at + " has B " + d.B + " / E " + d.E + " (want B ≥ E > 0)");
                if (!(d.Mu > 0.0 && d.Mu <= 1.0 && d.MuSummit >= d.Mu && d.MuSummit <= 1.0))
                    problems.Add(at + " has μ " + d.Mu + " / μ summit " + d.MuSummit + " (want 0 < μ ≤ μ summit ≤ 1)");
                if (d.Capacity <= 0)
                    problems.Add(at + " has Capacity " + d.Capacity);
                if (d.ForbidMultiple)
                    problems.Add(at + " is ForbidMultiple: no lodge tier may be (lodges have no count limit; the engine would refuse a second one on the sign)");
                if (d.PriceTolerance < 0 || !(d.SpendMultiplier > 0f))
                    problems.Add(at + " has PriceTolerance " + d.PriceTolerance + " / SpendMultiplier " + d.SpendMultiplier);
            }

            if (items.Count == 0)
                problems.Add("the BUILD-ITEMS table is empty");
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            var lineItems = new int[lifts.Count];
            var baseItems = new int[lifts.Count];
            var topItems = new int[lifts.Count];
            for (int i = 0; i < items.Count; i++)
            {
                BuildItemDef it = items[i];
                string at = "build item '" + it.Id + "'";
                if (string.IsNullOrEmpty(it.Id))
                {
                    problems.Add("build item " + i + " has an empty id");
                    continue;
                }
                if (ids.ContainsKey(it.Id))
                {
                    problems.Add("duplicate build item id '" + it.Id + "' (rows " + ids[it.Id] + " and " + i + ")");
                    continue;
                }
                ids.Add(it.Id, i);
                if (it.Prefab == null || !byName.TryGetValue(it.Prefab, out CatalogName n))
                {
                    problems.Add(at + " names '" + it.Prefab + "', not a NAMES entry");
                    continue;
                }
                if (!KindMatches(it.Kind, n.Kind))
                    problems.Add(at + " is a " + it.Kind + " item but '" + it.Prefab + "' is a " + n.Kind);
                if (n.TypeName != TypeNameOf(it.Kind))
                    problems.Add(at + ": '" + it.Prefab + "' has type " + n.TypeName + ", a " + it.Kind + " item wants " + TypeNameOf(it.Kind));
                if (n.BuildItemId != it.Id)
                    problems.Add(at + ": '" + it.Prefab + "' carries item token '" + n.BuildItemId + "'");
                bool typed = it.Kind == BuildItemKind.Station || it.Kind == BuildItemKind.Line;
                string liftType = it.LiftTypeId ?? "";   // default(BuildItemDef) carries null
                if (!typed)
                {
                    if (liftType.Length != 0)
                        problems.Add(at + " is a " + it.Kind + " item with lift type '" + liftType + "' (want \"\")");
                }
                else if (!typeIndex.TryGetValue(liftType, out int ti))
                {
                    problems.Add(at + " names an unknown lift type '" + liftType + "'");
                }
                else if (it.Kind == BuildItemKind.Line)
                {
                    lineItems[ti]++;
                    if (lifts[ti].LinePrefab != it.Prefab)
                        problems.Add(at + " is lift type '" + liftType + "' but '" + it.Prefab + "' is not its line '" + lifts[ti].LinePrefab + "'");
                }
                else if (!stationNames.TryGetValue(it.Prefab, out StationDef st) || st.LiftTypeId != liftType)
                {
                    problems.Add(at + " is lift type '" + liftType + "' but '" + it.Prefab + "' is not a station of that type");
                }
                else if (st.Role == StationRole.Base)
                {
                    baseItems[ti]++;
                }
                else
                {
                    topItems[ti]++;
                }
                if (it.Kind == BuildItemKind.Run)
                {
                    RunDef run = null;
                    for (int r = 0; r < runs.Count && run == null; r++)
                    {
                        if (runs[r] != null && runs[r].Prefab == it.Prefab)
                            run = runs[r];
                    }
                    if (run == null || (int)run.Kind != it.RunKind)
                        problems.Add(at + " has run kind " + it.RunKind + ", its RunDef says " + (run != null ? ((int)run.Kind).ToString() : "none"));
                }
                else if (it.RunKind != -1)
                {
                    problems.Add(at + " is not a run item but has run kind " + it.RunKind + " (want -1)");
                }
            }
            foreach (KeyValuePair<string, string> kv in nameItems)
            {
                if (!ids.ContainsKey(kv.Key))
                    problems.Add("'" + kv.Value + "' carries item token '" + kv.Key + "' but no BUILD-ITEMS row has that id");
            }
            for (int i = 0; i < lifts.Count; i++)
            {
                if (lifts[i] == null)
                    continue;
                if (lineItems[i] != 1 || baseItems[i] != 1 || topItems[i] != 1)
                    problems.Add("lift type '" + lifts[i].Id + "' has " + baseItems[i] + " base station, " + topItems[i] +
                                 " top station and " + lineItems[i] + " line item(s) (want one each)");
            }
        }

        private static bool KindMatches(BuildItemKind item, CatalogKind name)
        {
            switch (item)
            {
                case BuildItemKind.Sign: return name == CatalogKind.Sign;
                case BuildItemKind.Lodge: return name == CatalogKind.Lodge;
                case BuildItemKind.School: return name == CatalogKind.School;
                case BuildItemKind.Patrol: return name == CatalogKind.Patrol;
                case BuildItemKind.Station: return name == CatalogKind.Station;
                case BuildItemKind.Line: return name == CatalogKind.Line;
                case BuildItemKind.Run: return name == CatalogKind.Run;
                case BuildItemKind.Fence: return name == CatalogKind.Fence;
                case BuildItemKind.Depot: return name == CatalogKind.Depot;
                case BuildItemKind.Shed: return name == CatalogKind.Shed;
                case BuildItemKind.Operations: return name == CatalogKind.Operations;
                case BuildItemKind.Cannon: return name == CatalogKind.Cannon;
                default: return false;
            }
        }

        // Lookups (Ordinal; null / "" never match)

        /// <summary>The lift type whose LINE this is. Null when not a lift line (the marker is NOT a line).</summary>
        public static LiftTypeDef ByLinePrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_ByLine.TryGetValue(name, out LiftTypeDef def) ? def : null;
        }

        /// <summary>The type owning the grip prefab (the carrier grip round), or null.</summary>
        public static LiftTypeDef ByGripPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_ByGrip.TryGetValue(name, out LiftTypeDef def) ? def : null;
        }

        /// <summary>The type owning the carrier, or null.</summary>
        public static LiftTypeDef ByCarrierPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_ByCarrier.TryGetValue(name, out LiftTypeDef def) ? def : null;
        }

        public static LiftTypeDef LiftById(string id)
        {
            return !string.IsNullOrEmpty(id) && s_ById.TryGetValue(id, out LiftTypeDef def) ? def : null;
        }

        /// <summary>Lifts[index]. Null when out of range (LiftCensus.NoType 255 included).</summary>
        public static LiftTypeDef LiftByIndex(int index)
        {
            return index >= 0 && index < Lifts.Count ? Lifts[index] : null;
        }

        public static StationDef StationByPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Stations.TryGetValue(name, out StationDef def) ? def : null;
        }

        /// <summary>The lift type's Base or Top station row. Null when out of range.</summary>
        public static StationDef StationOf(int liftTypeIndex, StationRole role)
        {
            int slot = liftTypeIndex * 2 + (int)role;
            return liftTypeIndex >= 0 && (int)role < 2 && slot < s_StationOf.Length ? s_StationOf[slot] : null;
        }

        public static LodgeDef LodgeByPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Lodges.TryGetValue(name, out LodgeDef def) ? def : null;
        }

        public static bool IsLodge(string name)
        {
            return LodgeByPrefab(name) != null;
        }

        /// <summary>Our buildings whose placement view SkiPlacementInfoviewSystem closes: they carry Park, so the game opens the Happiness view for
        /// them. BuildingBatch PV compares the list with the shipped prefabs.</summary>
        public static List<(string Prefab, bool Expected)> ParkViewBuildings()
        {
            var list = new List<(string, bool)>(12);
            foreach (LodgeDef d in Lodges)
                list.Add((d.Prefab, d.Expected));
            foreach (SchoolDef d in Schools)
                list.Add((d.Prefab, d.Expected));
            foreach (PatrolDef d in Patrols)
                list.Add((d.Prefab, d.Expected));
            foreach (DepotDef d in Depots)
                list.Add((d.Prefab, d.Expected));
            return list;
        }

        public static DepotDef DepotByPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Depots.TryGetValue(name, out DepotDef def) ? def : null;
        }

        public static SchoolDef SchoolByPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Schools.TryGetValue(name, out SchoolDef def) ? def : null;
        }

        public static PatrolDef PatrolByPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Patrols.TryGetValue(name, out PatrolDef def) ? def : null;
        }

        /// <summary>The grooming shed's or the pump house's row, or null. Not an upgrade building: it links to no sign.</summary>
        public static OperationsDef OperationsByPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Operations.TryGetValue(name, out OperationsDef def) ? def : null;
        }

        /// <summary>A lodge, the school, a patrol hut or the bus depot: every top-level building this catalog links to a sign.</summary>
        public static bool IsUpgradeBuilding(string name)
        {
            return IsLodge(name) || SchoolByPrefab(name) != null || PatrolByPrefab(name) != null || DepotByPrefab(name) != null;
        }

        public static bool IsSign(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Signs.ContainsKey(name);
        }

        public static RunDef RunByPrefab(string name)
        {
            return !string.IsNullOrEmpty(name) && s_Runs.TryGetValue(name, out RunDef def) ? def : null;
        }

        /// <summary>The run SurfacePrefab names a system works on: groomed, snowmaking, night, then the natural run and the cat track
        /// when asked. A new array per call.</summary>
        public static string[] RunSurfaces(bool natural, bool catTrack)
        {
            var names = new List<string> { Names.RunGroomed, Names.RunSnowmaking, Names.RunNight };
            if (natural)
                names.Add(Names.RunNatural);
            if (catTrack)
                names.Add(Names.RunCatTrack);
            return names.ToArray();
        }

        /// <summary>Any NAMES entry by prefab name (its type, kind, item and Expected flag).</summary>
        public static bool TryGetName(string name, out CatalogName entry)
        {
            if (!string.IsNullOrEmpty(name) && s_ByName.TryGetValue(name, out entry))
                return true;
            entry = default(CatalogName);
            return false;
        }

        /// <summary>The NAME's flag: false for a pending name AND for a name that is not in the catalog.</summary>
        public static bool IsExpected(string name)
        {
            return TryGetName(name, out CatalogName entry) && entry.Expected;
        }

        /// <summary>NAMES-block order. Returns the cached list (no allocation per call).</summary>
        public static IReadOnlyList<CatalogName> AllPrefabNames()
        {
            return s_AllNames;
        }

        /// <summary>The build item's prefab NAME entry; runKind = (int)RunKind for run items, −1 otherwise.</summary>
        public static bool TryGetBuildItem(string buildItemId, out CatalogName name, out int runKind)
        {
            if (TryGetBuildItemDef(buildItemId, out BuildItemDef item) && TryGetName(item.Prefab, out name))
            {
                runKind = item.RunKind;
                return true;
            }
            name = default(CatalogName);
            runKind = -1;
            return false;
        }

        public static bool TryGetBuildItemDef(string buildItemId, out BuildItemDef item)
        {
            if (!string.IsNullOrEmpty(buildItemId) && s_ItemIndex.TryGetValue(buildItemId, out int i) && i < BuildItems.Count)
            {
                item = BuildItems[i];
                return true;
            }
            item = default(BuildItemDef);
            return false;
        }

        /// <summary>"lift", "liftDetachable", … Null when out of range.</summary>
        public static string LineItemOf(int liftTypeIndex)
        {
            LiftTypeDef def = LiftByIndex(liftTypeIndex);
            return def != null ? def.BuildItemId : null;
        }

        /// <summary>"baseStation", "topStationGondola", … Null when out of range.</summary>
        public static string StationItemOf(int liftTypeIndex, StationRole role)
        {
            StationDef def = StationOf(liftTypeIndex, role);
            return def != null ? def.BuildItemId : null;
        }

        /// <summary>The PrefabID type of an item kind. Line gives TypeLine, Run gives TypeSurface, Fence gives TypeFence, Shed gives
        /// TypeShed, and every other kind gives TypeBuilding.</summary>
        public static string TypeNameOf(BuildItemKind kind)
        {
            switch (kind)
            {
                case BuildItemKind.Line: return TypeLine;
                case BuildItemKind.Run: return TypeSurface;
                case BuildItemKind.Fence: return TypeFence;
                case BuildItemKind.Shed: return TypeShed;
                default: return TypeBuilding;
            }
        }

        /// <summary>= SubObjectSystem.cs:1739-1748 (1.6.0f1; 1.6.2 :1746). An EvenSpacing NetSubObjects row spawns n = (int)(L_xz / max(1,
        /// m_Spacing) − 0.5f) objects per edge (:1743), in float, as the engine computes it. The objects sit at (m+1)·L/(n+1) (:1748). The
        /// result is 0 when either input is not finite and &gt; 0 (m_Spacing 0 = EvenSpacing off,
        /// NetInitializeSystem.cs:1048-1051).</summary>
        public static int EvenSpacingCount(float planLengthM, float spacingM)
        {
            if (!(planLengthM > 0f) || !(spacingM > 0f) || float.IsInfinity(planLengthM) || float.IsInfinity(spacingM))
                return 0;
            float q = planLengthM / math.max(1f, spacingM) - 0.5f;
            if (q >= 2.0e9f)
                return int.MaxValue;
            return q > 0f ? (int)q : 0;
        }

        /// <summary>If dirty, the action is Resolve. Otherwise, if failedThisLoad, the action is Serve (no retry storm after an exception).
        /// Otherwise, if validatedFrame == frame, the action is Serve. Otherwise the action is Validate.</summary>
        public static CatalogAction NextAction(bool dirty, bool failedThisLoad, int validatedFrame, int frame)
        {
            if (dirty)
                return CatalogAction.Resolve;
            if (failedThisLoad)
                return CatalogAction.Serve;
            if (validatedFrame == frame)
                return CatalogAction.Serve;
            return CatalogAction.Validate;
        }
    }
}
