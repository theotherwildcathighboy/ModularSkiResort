// The derived piste sign kinds. Like every base sign they are
// planned from the trails on each re-plan and never saved; TrailSignSystem stands them as LivePath props (TrailSignSystem.Closures.cs
// keeps the live closed layer). PlanDerived runs in JunctionSignRules.PlanAll after the base plan, the gantries and DropReplaced.
//   * PREFABS FIRST. input.Derived (KindsLoaded) holds the kinds whose prefabs are loaded, and a kind
//     that is not loaded plans nothing. With none loaded the plan has no derived spots at all (TB-SD1, MB-JS derived off).
//     One [prefab] line names what is missing (TrailSignSystem.Resolve), as for the base kinds.
//   * TRAILHEAD (DerivedKinds.Trailhead): at each piste top (SignPlanOut.TopTrails: no branch or chain start; a shared start or a lift top is
//     a top), DifficultyInM in on the right wall facing uphill, with the difficulty plate (JunctionSignRules.PlateOf) and the trail's number
//     in a digit window (TrailheadWindow, T5 tiles, black glyphs, no Blank). With Write Everywhere loaded and the trail named, the header also
//     carries the code-placed name strip (TrailheadNameStrip); without WE the header stands alone. It REPLACES the base marker there (MarkersReplaced);
//     when it cannot stand (the cap, no clear spot) the marker stays.
//   * CLOSURE rope set (DerivedKinds.Closure): across every entrance of a piste (its top, each decision exit into it), ClosureInM inside,
//     slid down in ClosureStepM steps (to ClosureSearchM) until its poles and center stand in no other trail, by no station and no tower.
//     A trail running on through a fork (its own approach) takes no rope there: its top rope closes it.
//     Planned for every piste, open or not; the system stands it only while the trail shows closed (ShowsClosed, the live layer). Spans:
//     ceil(width / RopeSpanMaxM) ropes of the smallest class (RopeSpans) that covers width / spans, rolled to the cross slope; the CLOSED
//     plate (North American) or the orange X (European) at the middle.
//   * SLOW banner (DerivedKinds.Slow): at a lift base where SlowMinTrails or more trails end within SlowBaseM (a base area), and on any trail
//     ending there whose last SlowIntoM run into another trail's corridor: SlowAboveM above its end on the right wall, the longest trails
//     first, at most SlowPerBase per base, one per trail.
//   * MERGE sign (DerivedKinds.Merge): at every merge (exact or loose: a trail joining another's middle), on the main trail MergeAboveM above
//     the merge point, on the wall the joining trail comes from.
//   * CAUTION cross (DerivedKinds.Caution): (a) a cat track crossing a piste's spine: CautionCrossAboveM above the crossing on the piste's
//     right wall; (b) a lift tower (a chord end, not a station) inside a piste: CautionTowerAboveM above it on the piste's center line.
//   * PARK GATE (DerivedKinds.ParkGate): the slots ParkFeatureSystem fills (SignPlanInput.ParkGates): on the right wall at the slot, facing uphill;
//     the size letter S / M / L picks the prefab (ParkGateOf, carried in SignSpot.Number); the kind is on with all three gates loaded.
//   * DENSITY CAP: per ski area (SignTrail.Area) at most one derived sign per DensityPerM of trail (at least one), in priority order:
//     Closure, Trailhead, ParkGate, Caution, Merge, Slow (DerivedCapped). The base kinds keep their own rules.
//   * PLACEMENT: a wall sign takes the base keep-clear rules (SpotClear: lift lines, towers, stations, every trail, obstacles), keeps
//     DerivedSpacingM from every other derived sign, gantry and board and DerivedPostClearM from the base signposts, boards and markers; a
//     blocked one is nudged (RelocateDerived: along its facing, sideways, rings), then once more with the relaxed clearances, else dropped
//     (DerivedBlocked). The in-trail kinds (the rope, the tower cross) keep only their own rules. A base edge pole within DerivedPoleClearM of a
//     derived wall sign (RopePoleClearM of a rope pole) goes.
//   * EUROPEAN DISCS (DerivedKinds.DiscDigits): under the European grading every disc marker of a numbered trail carries the number (T4
//     tiles, white, no Blank; DiscWindow on the disc's front face). North American markers carry none.
//   * WORDS: "SLOW" and "CLOSED" are baked in English on the plates; merge, caution and park gate are pictograms.
// Determinism: trails in the canonical order (PlanAll), candidates by priority then generation order; the same input gives the same spots.
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/TrailBatch (TB-SD*) and tests/MigrationBatch (MB-JS).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>the derived kinds whose art is loaded (a kind that is not loaded plans nothing). Never saved.</summary>
    [Flags]
    public enum DerivedKinds : int
    {
        None = 0,
        Trailhead = 1 << 0,
        Closure = 1 << 1,
        Slow = 1 << 2,
        Merge = 1 << 3,
        Caution = 1 << 4,
        ParkGate = 1 << 5,
        /// <summary>The lodge blade rows (the lodge plate and the blades' third color row).</summary>
        Lodge = 1 << 6,
        /// <summary>The European disc digits (T4 tiles).</summary>
        DiscDigits = 1 << 7,
        /// <summary>The closed sashes on gantry blades (the live layer only; the plan never reads it).</summary>
        Sash = 1 << 8,
        All = (1 << 9) - 1,
    }

    /// <summary>a merge as the base plan found it: From joins To's spine at To's arc AtM.</summary>
    public struct SignMerge
    {
        public int From, To;
        public float AtM;
        public float2 Pos;
    }

    /// <summary>a terrain park's entrance gate slot (SignPlanInput.ParkGates is filled by the park feature system): the trail and the arc.</summary>
    public struct ParkGateSlot
    {
        public int Trail;
        public float AtM;
        /// <summary>the park size (1 S, 2 M, 3 L): the gate's letter plate (carried in SignSpot.Number, part of the key).</summary>
        public int Size;
    }

    public static partial class TrailSignRules
    {
        // ---- density and priority
        public const float DensityPerM = 100f;          // per area: one derived sign per this much trail (at least one)

        // ---- trailhead
        public const float SameSpotM = 2f;              // the base marker a trailhead replaces lies this close to its first spot

        // ---- closure ropes
        public const float ClosureInM = 8f;             // the rope this far inside the entrance
        public const float ClosureStepM = 4f;           // slid down in these steps
        public const float ClosureSearchM = 40f;        // ... at most this far past ClosureInM
        public const float ClosureMergeM = 20f;         // two entrances of one trail this close along it share one rope set
        public const float ClosureEndM = 10f;           // never this close to the trail's end
        public const float RopePoleOutM = 0.5f;         // the rope poles this far outside the walls
        public const float RopeSpanMaxM = 30f;          // the widest rope class
        public const int RopeMaxSpans = 4;
        public const float RopeRollMax = 0.35f;         // radians: a rope rolls at most 20 degrees to the cross slope
        public const float RopeFitM = 0.25f;            // a longer span whose chord misses the ground this much at its inner poles gives way to 12 m spans
        public const float RopeFitSampleM = 6f;         // ... sampled every this much along the span (the inner poles of a 12 m layout)
        public const int RopeMaxSpans12 = 10;           // the 12 m fallback may use more spans than the wide classes (RopeMaxSpans)
        public static readonly float[] RopeSpans = { 12f, 20f, 30f };

        // ---- slow, merge, caution
        public const float SlowBaseM = 120f;            // trails ending this close to a lift base form its base area
        public const int SlowMinTrails = 3;             // ... a slow zone from this many
        public const float SlowIntoM = 150f;            // a trail whose last stretch this long runs into another trail's corridor
        public const float SlowAboveM = 60f;            // the banner this far above the trail's end
        public const int SlowPerBase = 2;
        public const float MergeAboveM = 30f;           // the merge sign this far above the merge point on the main trail
        public const float MergeDedupeM = 20f;          // one merge sign per main trail within this arc
        public const float CautionCrossAboveM = 25f;    // above a cat-track crossing
        public const float CautionTowerAboveM = 15f;    // above a tower inside a piste
        public const float CautionDedupeM = 20f;

        // ---- placement
        public const float DerivedSpacingM = 6f;        // from another derived sign, a gantry or a board
        public const float DerivedPostClearM = 3f;      // from a base signpost, board or marker
        public const float DerivedPoleClearM = 6f;      // a base edge pole this close to a derived wall sign goes
        public const float RopePoleClearM = 3f;         // ... this close to a rope pole

        // ---- the art contract (prefab frame: origin at the post foot or the rope's middle on the ground, +Z readable, y up)
        public const string TrailheadPrefab = "SkiTrailheadSign";   // post + header: a plate socket, a white number window
        public const string TrailheadNameStrip = "SkiTrailheadNameStrip";   // the WE name strip, at the header's origin; stands only with WE names
        public const string SignAnchorTrail = "SkiSignAnchorTrail";         // the placeable object prefab on SkiTrailheadSignC (not placed here)
        public const string Rope12 = "SkiClosureRope12";             // two bamboo poles at x = -6 / +6 and a sagging rope
        public const string Rope20 = "SkiClosureRope20";
        public const string Rope30 = "SkiClosureRope30";

        /// <summary>The poles of a rope stand this far beside its middle; 0 = not a rope.</summary>
        internal static float RopeHalfM(string prefab) => prefab == Rope12 ? 6f : prefab == Rope20 ? 10f : prefab == Rope30 ? 15f : 0f;
        public const string ClosedPlateNa = "SkiClosedPlate";        // "CLOSED" (English), hung at the rope's middle
        public const string ClosedPlateEu = "SkiClosedPlateEu";      // the orange X plate
        public const string SlowPrefab = "SkiSlowBanner";            // orange A-frame banner "SLOW"
        public const string MergePrefab = "SkiMergeSign";            // yellow diamond, merging-lines pictogram
        public const string CautionPrefab = "SkiCautionCross";       // two SkiTrailPole meshes crossed in an X
        // timber posts, orange oval plate with the size letter (TerrainParkRules.GatePrefab)
        public const string ParkGateS = "SkiParkGateS", ParkGateM = "SkiParkGateM", ParkGateL = "SkiParkGateL";   // = TerrainParkRules.GatePrefab* (TB-PK)
        /// <summary>The trailhead's symbol plate (JunctionSignRules.TrailheadPlateOf, 0.40 m) and number window centers, prefab frame (header
        /// 1.20 x 0.50 at 2.50 m). The window takes the T5 tiles (SkiNumTileT5*, black glyphs, cell 0.14, no Blank).</summary>
        public static readonly float3 TrailheadPlate = new float3(0.29f, 2.50f, 0.035f);
        public static readonly float3 TrailheadWindow = new float3(-0.27f, 2.50f, 0.035f);
        public const float T5CellM = 0.14f;
        /// <summary>The European disc's digit window center (trail_signs.py: disc center 2.0 m, front face at z 0.053; T4 cell 0.09 m).</summary>
        public static readonly float3 DiscWindow = new float3(0f, 2.0f, 0.057f);
        public const float T4CellM = 0.09f;
        public const float TileLayerM = 0.003f;          // = TowerNumberTiles.LayerM: digits in front of the Blank

        /// <summary>The digit tile prefab: SkiNumTile&lt;cls&gt;N&lt;d&gt; or SkiNumTile&lt;cls&gt;Blank (glyph -1).</summary>
        public static string TileName(string cls, int glyph) =>
            "SkiNumTile" + cls + (glyph < 0 ? "Blank" : "N" + glyph.ToString(System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>Every prefab the derived kinds, the lodge rows, the sashes, the trailhead plates and the digits can use (resolved with the
        /// base and junction sets).</summary>
        public static readonly string[] DerivedPrefabs = BuildDerived();

        private static string[] BuildDerived()
        {
            var all = new List<string>
            {
                TrailheadPrefab, Rope12, Rope20, Rope30, ClosedPlateNa, ClosedPlateEu, SlowPrefab, MergePrefab, CautionPrefab, ParkGateS, ParkGateM, ParkGateL,
                JunctionSignRules.PlateLodge, JunctionSignRules.Sash16, JunctionSignRules.Sash20, TrailheadNameStrip,
            };
            all.AddRange(JunctionSignRules.TrailheadPlates);
            for (int d = 0; d <= 9; d++)
                all.Add(TileName("T5", d));
            for (int d = 0; d <= 9; d++)
                all.Add(TileName("T4", d));
            return all.ToArray();
        }

        /// <summary>The kinds whose prefabs <paramref name="loaded"/> says are loaded (a trailhead needs the header, the five trailhead plates
        /// and the ten T5 tiles: the name strip is optional, WE only; a rope set needs all three widths, the disc digits all ten T4 tiles, the
        /// sashes both widths).</summary>
        public static DerivedKinds KindsLoaded(Func<string, bool> loaded)
        {
            if (loaded == null)
                return DerivedKinds.None;
            DerivedKinds k = DerivedKinds.None;
            bool head = loaded(TrailheadPrefab);
            foreach (string plate in JunctionSignRules.TrailheadPlates)
                head &= loaded(plate);
            for (int d = 0; d <= 9; d++)
                head &= loaded(TileName("T5", d));
            if (head)
                k |= DerivedKinds.Trailhead;
            if (loaded(Rope12) && loaded(Rope20) && loaded(Rope30))
                k |= DerivedKinds.Closure;
            if (loaded(SlowPrefab))
                k |= DerivedKinds.Slow;
            if (loaded(MergePrefab))
                k |= DerivedKinds.Merge;
            if (loaded(CautionPrefab))
                k |= DerivedKinds.Caution;
            if (loaded(ParkGateS) && loaded(ParkGateM) && loaded(ParkGateL))
                k |= DerivedKinds.ParkGate;
            if (loaded(JunctionSignRules.PlateLodge))
                k |= DerivedKinds.Lodge;
            if (loaded(JunctionSignRules.Sash16) && loaded(JunctionSignRules.Sash20))
                k |= DerivedKinds.Sash;
            bool digits = true;
            for (int d = 0; d <= 9; d++)
                digits &= loaded(TileName("T4", d));
            if (digits)
                k |= DerivedKinds.DiscDigits;
            return k;
        }

        /// <summary>the gate of a park size (1 S, 2 M, 3 L; anything else reads M).</summary>
        public static string ParkGateOf(int size) => size == 1 ? ParkGateS : size == 3 ? ParkGateL : ParkGateM;

        /// <summary>The single prefab of a derived kind (a rope set: by its width in PartsOf); null for a base kind.</summary>
        private static string DerivedPrefabOf(SignKind kind)
        {
            switch (kind)
            {
                case SignKind.Trailhead: return TrailheadPrefab;
                case SignKind.Closure: return Rope30;
                case SignKind.Slow: return SlowPrefab;
                case SignKind.Merge: return MergePrefab;
                case SignKind.Caution: return CautionPrefab;
                case SignKind.ParkGate: return ParkGateM;   // PartsOf picks the size (SignSpot.Number)
            }
            return null;
        }

        /// <summary>A derived kind (Trailhead and up).</summary>
        public static bool IsDerived(SignKind kind) => kind >= SignKind.Trailhead;

        /// <summary>The closed layer: the trail shows closed (ropes, sashes, the "(Closed)" blade text) when the player closed
        /// it, it is not open by its snow, or a hazard closes it (<paramref name="hazardClosed"/>), but only during the ski season while
        /// its area has at least one trail open by snow (<paramref name="areaInSeason"/>): a summer resort grows no ropes.</summary>
        public static bool ShowsClosed(int flags, bool hazardClosed, bool areaInSeason) =>
            areaInSeason && ((flags & TrailRules.FlagClosed) != 0 || (flags & TrailRules.FlagOpen) == 0 || hazardClosed);

        /// <summary>The seasonal layer: the SLOW, merge and caution signs speak to skiers, so they stand only while the trail's area is in
        /// season (as the closed layer: an area with at least one trail open by snow). A July hill shows no slow zone. Trailheads (the
        /// name and grading), park gates and the plain signs stand all year.</summary>
        public static bool IsSeasonal(SignKind kind) => kind == SignKind.Slow || kind == SignKind.Merge || kind == SignKind.Caution;

        /// <summary>Whether a sign of <paramref name="kind"/> stands now (the seasonal layer).</summary>
        public static bool StandsNow(SignKind kind, bool areaInSeason) => !IsSeasonal(kind) || areaInSeason;

        /// <summary>The ropes of a span: how many and the class (RopeSpans) of each.</summary>
        public static void RopeLayout(float widthM, out int spans, out float classM)
        {
            float w = math.max(1f, widthM + 2f * RopePoleOutM);
            spans = math.clamp((int)math.ceil(w / RopeSpanMaxM - 1e-4f), 1, RopeMaxSpans);
            float each = w / spans;
            classM = RopeSpans[RopeSpans.Length - 1];
            foreach (float c in RopeSpans)
                if (c >= each - 1e-3f)
                {
                    classM = c;
                    break;
                }
        }

        /// <summary>The spans of a rope set on the real ground: the width's own layout (RopeLayout), unless a span longer than
        /// 12 m has a chord that misses the ground by more than RopeFitM at its inner poles (sampled every RopeFitSampleM); then 12 m spans.
        /// <paramref name="height"/> null = the nominal layout (a flat plan).</summary>
        public static void RopeSpansFor(SignSpot s, Func<float2, float> height, out int spans, out float classM)
        {
            RopeLayout(s.Width, out spans, out classM);
            if (height == null || classM <= RopeSpans[0] + 1e-3f)
                return;
            float2 lat = JunctionSignRules.LateralOf(s.Yaw);
            float total = s.Width + 2f * RopePoleOutM;
            float each = total / spans;
            int inner = Math.Max(1, (int)math.ceil(classM / RopeFitSampleM - 1e-4f) - 1);
            for (int k = 0; k < spans; k++)
            {
                float2 c = s.Pos + lat * (-0.5f * total + each * (k + 0.5f));
                float ha = height(c - lat * (0.5f * classM)), hb = height(c + lat * (0.5f * classM));
                for (int j = 1; j <= inner; j++)
                {
                    float t = j / (float)(inner + 1);
                    float miss = math.abs(height(c + lat * ((t - 0.5f) * classM)) - math.lerp(ha, hb, t));
                    if (miss <= RopeFitM)
                        continue;
                    classM = RopeSpans[0];
                    spans = math.clamp((int)math.ceil(total / classM - 1e-4f), 1, RopeMaxSpans12);
                    return;
                }
            }
        }

        public static string RopePrefab(float classM) => classM <= 12f ? Rope12 : classM <= 20f ? Rope20 : Rope30;

        private static bool Piste(byte kind) => kind == TrailRules.TrailGroomed || kind == TrailRules.TrailNatural;

        private struct Cand
        {
            public SignSpot Spot;
            public int Prio;
            public int Order;
            /// <summary>An in-trail kind (the rope, the tower cross): placed as planned or not at all.</summary>
            public bool Fixed;
            /// <summary>A trailhead's first spot (the base marker it replaces lies there).</summary>
            public float2 Replace;
        }

        private static int PrioOf(SignKind k)
        {
            switch (k)
            {
                case SignKind.Closure: return 0;
                case SignKind.Trailhead: return 1;
                case SignKind.ParkGate: return 2;
                case SignKind.Caution: return 3;
                case SignKind.Merge: return 4;
                default: return 5;   // Slow
            }
        }

        /// <summary>The derived kinds (file header) into <paramref name="spots"/>, after the base plan, the gantries and DropReplaced. Counts go
        /// to <paramref name="report"/> (Derived, DerivedCapped, DerivedBlocked, MarkersReplaced, PolesDropped, DiscNumbers). Nothing when
        /// input.Derived is None.</summary>
        public static void PlanDerived(SignPlanInput input, List<SignSpot> spots, SignPlanOut report, JunctionPlanOut junctions)
        {
            DerivedKinds on = input.Derived;
            if (on == DerivedKinds.None || report == null || spots == null)
                return;
            List<SignTrail> trails = input.Trails;
            int n = trails.Count;
            var shapes = new TrailShape[n];
            var arcs = new float[n][];
            var lens = new float[n];
            var signsOn = new bool[n];
            var boxes = new float4[n];
            for (int i = 0; i < n; i++)
            {
                TrailShape s = trails[i].Shape;
                boxes[i] = BoxOf(null);
                if (s == null || s.Count < 2 || !Signed(trails[i].Kind))
                    continue;
                shapes[i] = s;
                arcs[i] = TrailRules.Arc(s.Pos);
                lens[i] = arcs[i][s.Count - 1];
                signsOn[i] = (trails[i].Flags & TrailRules.FlagSignsOff) == 0;
                boxes[i] = BoxOf(s);
            }
            var keep = new Keep { Lines = input.Lines, Stations = input.Stations, Shapes = shapes, Arcs = arcs, Lens = lens, Boxes = boxes, Obstacles = input.Obstacles };
            var cands = new List<Cand>();
            GradeScheme scheme = input.Scheme;
            void Add(SignSpot s, bool fix = false, float2 replace = default) =>
                cands.Add(new Cand { Spot = s, Prio = PrioOf(s.Kind), Order = cands.Count, Fixed = fix, Replace = replace });
            float2 RightWall(int t, float at, out float yaw)
            {
                Frame(shapes[t], arcs[t], at, out float2 p, out float2 d, out float w);
                yaw = YawOf(-d);
                return p - Left(d) * (0.5f * w + WallOffsetM);
            }

            // ---- trailheads (the tops of the pistes)
            if ((on & DerivedKinds.Trailhead) != 0)
                foreach (int i in report.TopTrails)
                {
                    if (i < 0 || i >= n || shapes[i] == null || !signsOn[i] || !Piste(trails[i].Kind))
                        continue;
                    SignStyle style = DifficultyStyle(scheme, trails[i].Band, trails[i].GradePct);
                    if (style == SignStyle.None)
                        continue;   // unrated: no plate yet (as the base marker)
                    float2 p = RightWall(i, Math.Min(lens[i], DifficultyInM), out float yaw);
                    int number = trails[i].SignNumber >= 1 && trails[i].SignNumber <= 999 ? trails[i].SignNumber : 0;
                    Add(new SignSpot { Kind = SignKind.Trailhead, Style = style, Pos = p, Yaw = yaw, Trail = i, Number = number }, false, p);
                }

            // ---- closure ropes (every entrance of every piste; the live layer stands them while closed)
            if ((on & DerivedKinds.Closure) != 0)
            {
                var tops = new HashSet<int>(report.TopTrails);
                var entries = new List<float>();
                for (int i = 0; i < n; i++)
                {
                    if (shapes[i] == null || !signsOn[i] || !Piste(trails[i].Kind) || lens[i] < ClosureInM + ClosureEndM)
                        continue;
                    entries.Clear();
                    if (tops.Contains(i))
                        entries.Add(0f);
                    foreach (SignDecision d in report.Decisions)
                        for (int k = 0; k < d.Exits.Count; k++)
                            if (d.Exits[k] == i && d.Approach != i && d.Approach2 != i)   // a trail running on through its own fork: its top rope closes it
                                entries.Add(d.ExitArcs[k]);
                    entries.Sort();
                    float last = float.MinValue;
                    foreach (float a0 in entries)
                    {
                        if (a0 - last < ClosureMergeM)
                            continue;
                        last = a0;
                        if (TryRope(i, a0, shapes, arcs, lens, boxes, keep, out SignSpot rope))
                            Add(rope, true);
                        else
                            report.DerivedBlocked++;
                    }
                }
            }

            // ---- park gates
            if ((on & DerivedKinds.ParkGate) != 0)
                foreach (ParkGateSlot g in input.ParkGates)
                {
                    if (g.Trail < 0 || g.Trail >= n || shapes[g.Trail] == null || !signsOn[g.Trail])
                        continue;
                    float2 p = RightWall(g.Trail, math.clamp(g.AtM, 0f, lens[g.Trail]), out float yaw);
                    Add(new SignSpot { Kind = SignKind.ParkGate, Pos = p, Yaw = yaw, Trail = g.Trail, Number = math.clamp(g.Size, 1, 3) });
                }

            // ---- caution: (a) a cat track crossing a piste, (b) a tower inside a piste
            if ((on & DerivedKinds.Caution) != 0)
            {
                var done = new List<float>[n];
                for (int p = 0; p < n; p++)
                {
                    if (shapes[p] == null || !signsOn[p] || !Piste(trails[p].Kind))
                        continue;
                    done[p] = new List<float>();
                    for (int c = 0; c < n; c++)
                    {
                        if (c == p || shapes[c] == null || trails[c].Kind != TrailRules.TrailCatTrack || !BoxesMeet(boxes[c], boxes[p]))
                            continue;
                        foreach (float at in Crossings(shapes[p], arcs[p], shapes[c]))
                        {
                            if (Near(done[p], at, CautionDedupeM))
                                continue;
                            done[p].Add(at);
                            float2 q = RightWall(p, Math.Max(0f, at - CautionCrossAboveM), out float yaw);
                            Add(new SignSpot { Kind = SignKind.Caution, Pos = q, Yaw = yaw, Trail = p });
                        }
                    }
                }
                if (input.Lines != null)
                {
                    var towers = new List<float2>();
                    foreach (float4 l in input.Lines)
                        foreach (float2 e in new[] { l.xy, l.zw })
                        {
                            if (!math.all(math.isfinite(e)) || NearStation(e, input.Stations, StationClearM))
                                continue;
                            bool seen = false;
                            foreach (float2 t in towers)
                                if (math.distancesq(t, e) < 1f)
                                {
                                    seen = true;
                                    break;
                                }
                            if (!seen)
                                towers.Add(e);
                        }
                    towers.Sort(ComparePoints);
                    foreach (float2 tw in towers)
                        for (int p = 0; p < n; p++)
                        {
                            if (shapes[p] == null || !signsOn[p] || !Piste(trails[p].Kind))
                                continue;
                            float4 b = boxes[p];
                            if (tw.x < b.x || tw.y < b.y || tw.x > b.z || tw.y > b.w || !TrailRules.Hits(shapes[p], tw, 0f, out float _))
                                continue;
                            TrailRules.DistanceToSpine(shapes[p], tw, out float at, out float _);
                            if (Near(done[p], at, CautionDedupeM))
                                continue;
                            done[p].Add(at);
                            // the spine CautionTowerAboveM above the tower (then 5 and 10 m farther up), clear of the tower and the stations
                            for (int k = 0; k < 3; k++)
                            {
                                float up = Math.Max(0f, at - CautionTowerAboveM - 5f * k);
                                Frame(shapes[p], arcs[p], up, out float2 c, out float2 d, out float _);
                                if (FixedClear(c, p, keep, input.Obstacles))
                                {
                                    Add(new SignSpot { Kind = SignKind.Caution, Pos = c, Yaw = YawOf(-d), Trail = p }, true);
                                    break;
                                }
                                if (k == 2)
                                    report.DerivedBlocked++;
                            }
                        }
                }
            }

            // ---- merge signs
            if ((on & DerivedKinds.Merge) != 0)
            {
                var done = new Dictionary<int, List<float>>();
                foreach (SignMerge m in report.Merges)
                {
                    int t = m.To;
                    if (t < 0 || t >= n || shapes[t] == null || !signsOn[t] || m.From < 0 || m.From >= n || shapes[m.From] == null)
                        continue;
                    if (!done.TryGetValue(t, out List<float> list))
                        done[t] = list = new List<float>();
                    if (Near(list, m.AtM, MergeDedupeM))
                        continue;
                    list.Add(m.AtM);
                    Frame(shapes[t], arcs[t], Math.Max(0f, m.AtM - MergeAboveM), out float2 p, out float2 d, out float w);
                    float2 probe = TrailRules.PointAt(shapes[m.From].Pos, arcs[m.From], Math.Max(0f, lens[m.From] - MergeAboveM));
                    float side = math.dot(Left(d), probe - p) >= 0f ? 1f : -1f;
                    Add(new SignSpot { Kind = SignKind.Merge, Pos = p + Left(d) * side * (0.5f * w + WallOffsetM), Yaw = YawOf(-d), Trail = t });
                }
            }

            // ---- slow banners at the busy lift bases
            if ((on & DerivedKinds.Slow) != 0 && input.Lifts != null)
            {
                var bases = new List<float2>();
                foreach (SignLift l in input.Lifts)
                {
                    if (!l.HasBase || !math.all(math.isfinite(l.Base)))
                        continue;
                    bool seen = false;
                    foreach (float2 b in bases)
                        if (math.distance(b, l.Base) <= ClusterM)
                        {
                            seen = true;
                            break;
                        }
                    if (!seen)
                        bases.Add(l.Base);
                }
                var slowed = new HashSet<int>();
                var ending = new List<int>();
                foreach (float2 b in bases)
                {
                    ending.Clear();
                    for (int i = 0; i < n; i++)
                        if (shapes[i] != null && signsOn[i] && math.distance(shapes[i].Pos[shapes[i].Count - 1], b) <= SlowBaseM)
                            ending.Add(i);
                    bool zone = ending.Count >= SlowMinTrails;
                    ending.Sort((x, y) => lens[x] != lens[y] ? lens[y].CompareTo(lens[x]) : x.CompareTo(y));
                    int taken = 0;
                    foreach (int i in ending)
                    {
                        if (taken >= SlowPerBase)
                            break;
                        if (slowed.Contains(i) || !(zone || RunsIntoOther(i, shapes, arcs, lens, boxes)))
                            continue;
                        slowed.Add(i);
                        taken++;
                        float2 p = RightWall(i, Math.Max(0f, lens[i] - SlowAboveM), out float yaw);
                        Add(new SignSpot { Kind = SignKind.Slow, Pos = p, Yaw = yaw, Trail = i });
                    }
                }
            }

            // ---- the density cap, in priority order, and the keep-clear rules
            cands.Sort((a, b) => a.Prio != b.Prio ? a.Prio.CompareTo(b.Prio) : a.Order.CompareTo(b.Order));
            var areaLen = new Dictionary<int, float>();
            for (int i = 0; i < n; i++)
                if (shapes[i] != null)
                    areaLen[trails[i].Area] = (areaLen.TryGetValue(trails[i].Area, out float v) ? v : 0f) + lens[i];
            var used = new Dictionary<int, int>();
            var placed = new List<float2>();
            var blockers = new List<float2>();   // base signposts, boards, markers
            foreach (SignSpot s in spots)
                if (s.Kind == SignKind.Signpost || s.Kind == SignKind.Board || s.Kind == SignKind.Difficulty)
                    blockers.Add(s.Pos);
            var fixedSigns = new List<float2>();
            if (junctions != null)
            {
                foreach (GantryPlan g in junctions.Gantries)
                    fixedSigns.Add(g.Pos);
                foreach (BoardPlan b in junctions.Boards)
                    fixedSigns.Add(b.Pos);
            }
            var derived = new List<SignSpot>();
            var ropePoles = new List<float2>();
            foreach (Cand c in cands)
            {
                int area = trails[c.Spot.Trail].Area;
                int budget = Math.Max(1, (int)Math.Floor((areaLen.TryGetValue(area, out float al) ? al : 0f) / DensityPerM));
                int u0 = used.TryGetValue(area, out int u) ? u : 0;
                if (u0 >= budget)
                {
                    report.DerivedCapped++;
                    continue;
                }
                SignSpot s = c.Spot;
                bool ok;
                if (s.Kind == SignKind.Closure)
                    ok = true;   // cleared in TryRope; ropes stand in their own trail, apart from the wall signs
                else if (c.Fixed)
                    ok = Spaced(s.Pos, placed, fixedSigns, blockers, null);
                else
                {
                    float2? ignore = s.Kind == SignKind.Trailhead ? c.Replace : (float2?)null;
                    keep.Relax = false;
                    ok = DerivedClear(s.Pos, keep, placed, fixedSigns, blockers, ignore);
                    if (!ok)
                        ok = RelocateDerived(ref s, keep, placed, fixedSigns, blockers, ignore);
                    if (!ok)
                    {
                        keep.Relax = true;
                        ok = DerivedClear(s.Pos, keep, placed, fixedSigns, blockers, ignore) || RelocateDerived(ref s, keep, placed, fixedSigns, blockers, ignore);
                        keep.Relax = false;
                        if (ok)
                            report.DerivedRelaxed++;
                    }
                }
                if (!ok)
                {
                    report.DerivedBlocked++;
                    continue;
                }
                used[area] = u0 + 1;
                report.Derived[(int)s.Kind]++;
                derived.Add(s);
                if (s.Kind == SignKind.Closure)
                {
                    RopeLayout(s.Width, out int spans, out float cls);   // the nominal layout: the 12 m fallback (RopeSpansFor) needs the ground and moves the poles by a few meters at most
                    float2 lat = JunctionSignRules.LateralOf(s.Yaw);
                    float half = 0.5f * math.max(spans * cls, s.Width + 2f * RopePoleOutM);
                    ropePoles.Add(s.Pos + lat * half);
                    ropePoles.Add(s.Pos - lat * half);
                    continue;
                }
                placed.Add(s.Pos);
                if (s.Kind == SignKind.Trailhead)
                {
                    // the base marker at the trailhead's first spot goes (the trailhead carries the plate)
                    int removed = spots.RemoveAll(x => x.Kind == SignKind.Difficulty && x.Trail == s.Trail && math.distance(x.Pos, c.Replace) <= SameSpotM);
                    report.MarkersReplaced += removed;
                }
            }
            // base edge poles by a derived sign go
            float pr2 = DerivedPoleClearM * DerivedPoleClearM, rr2 = RopePoleClearM * RopePoleClearM;
            report.PolesDropped += spots.RemoveAll(x =>
            {
                if (x.Kind != SignKind.Pole)
                    return false;
                foreach (float2 p in placed)
                    if (math.distancesq(x.Pos, p) < pr2)
                        return true;
                foreach (float2 p in ropePoles)
                    if (math.distancesq(x.Pos, p) < rr2)
                        return true;
                return false;
            });
            // the European discs carry the trail's number
            if ((on & DerivedKinds.DiscDigits) != 0 && scheme == GradeScheme.European)
                for (int k = 0; k < spots.Count; k++)
                {
                    SignSpot s = spots[k];
                    if (s.Kind != SignKind.Difficulty || s.Trail < 0 || s.Trail >= n || Array.IndexOf(EuDiscColors, s.Style) < 0)
                        continue;
                    int number = trails[s.Trail].SignNumber;
                    if (number < 1 || number > 999)
                        continue;
                    s.Number = number;
                    spots[k] = s;
                    report.DiscNumbers++;
                }
            spots.AddRange(derived);
        }

        /// <summary>A rope set across trail <paramref name="t"/> from ClosureInM past the entrance at <paramref name="a0"/>, slid down until
        /// its poles and center lie in no other trail, by no station and no tower, its poles clear of the obstacles. False = no clear spot.</summary>
        private static bool TryRope(int t, float a0, TrailShape[] shapes, float[][] arcs, float[] lens, float4[] boxes, Keep keep, out SignSpot rope)
        {
            rope = default;
            for (float at = a0 + ClosureInM; at <= a0 + ClosureInM + ClosureSearchM + 1e-3f; at += ClosureStepM)
            {
                if (at > lens[t] - ClosureEndM)
                    return false;
                Frame(shapes[t], arcs[t], at, out float2 c, out float2 d, out float w);
                float2 l = Left(d) * (0.5f * w + RopePoleOutM);
                float2 a = c + l, b = c - l;
                bool clear = true;
                foreach (float2 p in new[] { c, a, b, c + 0.5f * l, c - 0.5f * l })
                    if (InsideOther(p, shapes, boxes, t, 0f) || NearStation(p, keep.Stations, StationClearM))
                    {
                        clear = false;
                        break;
                    }
                if (clear && (NearLineEnd(a, keep.Lines, PoleTowerClearM) || NearLineEnd(b, keep.Lines, PoleTowerClearM) ||
                              (keep.Obstacles != null && (keep.Obstacles.Blocked(a, SmallClearM, SmallClearM, SmallClearM, SmallClearM) ||
                                                          keep.Obstacles.Blocked(b, SmallClearM, SmallClearM, SmallClearM, SmallClearM)))))
                    clear = false;
                if (!clear)
                    continue;
                rope = new SignSpot { Kind = SignKind.Closure, Pos = c, Yaw = YawOf(-d), Trail = t, Width = w };
                return true;
            }
            return false;
        }

        /// <summary>The tower cross's spot on a piste's center line: no station, no tower within PoleTowerClearM, in no other trail, clear of the
        /// obstacles' footprints.</summary>
        private static bool FixedClear(float2 p, int own, Keep k, SignObstacles obstacles) =>
            math.all(math.isfinite(p)) && !NearStation(p, k.Stations, StationClearM) && !NearLineEnd(p, k.Lines, PoleTowerClearM) &&
            !InsideOther(p, k.Shapes, k.Boxes, own, 0.5f) && (obstacles == null || !obstacles.Blocked(p, SmallClearM, SmallClearM, SmallClearM, SmallClearM));

        private static bool Spaced(float2 p, List<float2> placed, List<float2> fixedSigns, List<float2> blockers, float2? ignore)
        {
            float s2 = DerivedSpacingM * DerivedSpacingM, b2 = DerivedPostClearM * DerivedPostClearM;
            foreach (float2 q in placed)
                if (math.distancesq(p, q) < s2)
                    return false;
            foreach (float2 q in fixedSigns)
                if (math.distancesq(p, q) < s2)
                    return false;
            foreach (float2 q in blockers)
                if (math.distancesq(p, q) < b2 && !(ignore.HasValue && math.distancesq(q, ignore.Value) <= SameSpotM * SameSpotM))
                    return false;
            return true;
        }

        private static bool DerivedClear(float2 p, Keep k, List<float2> placed, List<float2> fixedSigns, List<float2> blockers, float2? ignore) =>
            SpotClear(p, k) && Spaced(p, placed, fixedSigns, blockers, ignore);

        /// <summary>A blocked derived wall sign: LiftNudgeM steps along its facing (+-12 m), sideways (+-8 m), then rings of 6, 10 and 14 m
        /// (the nudges of Relocate, without the signpost's approach and exit walks).</summary>
        private static bool RelocateDerived(ref SignSpot s, Keep k, List<float2> placed, List<float2> fixedSigns, List<float2> blockers, float2? ignore)
        {
            float2 face = new float2(math.sin(s.Yaw), math.cos(s.Yaw));
            float2 lat = Left(face);
            float2 from = s.Pos;
            for (int j = 1; j <= 6; j++)
                if (TryDerived(ref s, from + face * (LiftNudgeM * Seq(j)), k, placed, fixedSigns, blockers, ignore))
                    return true;
            for (int j = 1; j <= 4; j++)
                if (TryDerived(ref s, from + lat * (LiftNudgeM * Seq(j)), k, placed, fixedSigns, blockers, ignore))
                    return true;
            foreach (float r in new[] { 6f, 10f, 14f })
                for (int j = 0; j < 8; j++)
                {
                    float ang = j * (math.PI / 4f);
                    if (TryDerived(ref s, from + r * new float2(math.cos(ang), math.sin(ang)), k, placed, fixedSigns, blockers, ignore))
                        return true;
                }
            return false;
        }

        private static bool TryDerived(ref SignSpot s, float2 p, Keep k, List<float2> placed, List<float2> fixedSigns, List<float2> blockers, float2? ignore)
        {
            if (!DerivedClear(p, k, placed, fixedSigns, blockers, ignore))
                return false;
            s.Pos = p;
            return true;
        }

        private static bool Near(List<float> arcsSeen, float at, float r)
        {
            if (arcsSeen == null)
                return false;
            foreach (float a in arcsSeen)
                if (Math.Abs(a - at) < r)
                    return true;
            return false;
        }

        private static bool BoxesMeet(float4 a, float4 b) => a.x <= b.z && b.x <= a.z && a.y <= b.w && b.y <= a.w;

        /// <summary>The arcs along <paramref name="piste"/> where the spine of <paramref name="other"/> crosses its spine, in order.</summary>
        public static List<float> Crossings(TrailShape piste, float[] arc, TrailShape other)
        {
            var at = new List<float>();
            for (int i = 0; i + 1 < piste.Count; i++)
            {
                float2 a = piste.Pos[i], b = piste.Pos[i + 1];
                for (int j = 0; j + 1 < other.Count; j++)
                {
                    if (!SegmentsCross(a, b, other.Pos[j], other.Pos[j + 1], out float f))
                        continue;
                    at.Add(arc[i] + f * (arc[i + 1] - arc[i]));
                }
            }
            at.Sort();
            return at;
        }

        /// <summary>Segment a-b crosses segment c-d (proper or touching); <paramref name="f"/> = the share along a-b.</summary>
        public static bool SegmentsCross(float2 a, float2 b, float2 c, float2 d, out float f)
        {
            f = 0f;
            float2 r = b - a, s = d - c;
            float den = r.x * s.y - r.y * s.x;
            if (math.abs(den) < 1e-9f)
                return false;
            float2 q = c - a;
            float t = (q.x * s.y - q.y * s.x) / den, u = (q.x * r.y - q.y * r.x) / den;
            if (t < 0f || t > 1f || u < 0f || u > 1f)
                return false;
            f = t;
            return true;
        }

        /// <summary>The last SlowIntoM of trail <paramref name="t"/> runs into another trail's corridor (a merge at a base).</summary>
        private static bool RunsIntoOther(int t, TrailShape[] shapes, float[][] arcs, float[] lens, float4[] boxes)
        {
            for (float at = Math.Max(0f, lens[t] - SlowIntoM); at <= lens[t]; at += 10f)
            {
                float2 p = TrailRules.PointAt(shapes[t].Pos, arcs[t], at);
                if (InsideOther(p, shapes, boxes, t, 0f))
                    return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- parts

        /// <summary>Every prop of one spot (world space; y from <paramref name="height"/>, null = 0): the base kinds their one prefab (an EU disc
        /// with a number adds its T4 digits), a trailhead its header, plate and T5 digits (and the Write Everywhere name strip when
        /// <paramref name="nameStrip"/>), a rope set its spans (rolled to the cross slope, 12 m where the ground needs it: RopeSpansFor) and its
        /// plate (the middle span's roll and height), the other derived kinds their one prefab. Part 0 is the spot's main prop.
        /// <paramref name="into"/> is appended to.</summary>
        public static void PartsOf(SignSpot s, GradeScheme scheme, Func<float2, float> height, List<SignPart> into, bool nameStrip = false)
        {
            float y0 = height != null ? height(s.Pos) : 0f;
            var origin = new float3(s.Pos.x, y0, s.Pos.y);
            quaternion rot = quaternion.RotateY(s.Yaw);
            switch (s.Kind)
            {
                case SignKind.Closure:
                {
                    RopeSpansFor(s, height, out int spans, out float cls);
                    float2 lat = JunctionSignRules.LateralOf(s.Yaw);
                    float total = s.Width + 2f * RopePoleOutM;
                    float each = total / spans;
                    var rolls = new float[spans];
                    var ys = new float[spans];
                    for (int k = 0; k < spans; k++)
                    {
                        float2 c = s.Pos + lat * (-0.5f * total + each * (k + 0.5f));
                        float ha = height != null ? height(c - lat * (0.5f * cls)) : 0f, hb = height != null ? height(c + lat * (0.5f * cls)) : 0f;
                        float roll = math.clamp(math.atan2(hb - ha, cls), -RopeRollMax, RopeRollMax);
                        rolls[k] = roll;
                        ys[k] = 0.5f * (ha + hb);
                        into.Add(new SignPart
                        {
                            Prefab = RopePrefab(cls), Variation = -1, Pos = new float3(c.x, ys[k], c.y),
                            Rot = math.mul(rot, quaternion.RotateZ(roll)), Role = SignPartRole.Sign, Row = k,
                        });
                    }
                    // the plate hangs at the rope's middle with the middle span's roll and height; an even count: the mean of the two
                    // spans that meet there (the middle is their joint)
                    int mid = spans / 2;
                    bool joint = (spans & 1) == 0;
                    float plateRoll = joint ? 0.5f * (rolls[mid - 1] + rolls[mid]) : rolls[mid];
                    float plateY = joint ? 0.5f * (ys[mid - 1] + ys[mid]) : ys[mid];
                    into.Add(new SignPart
                    {
                        Prefab = scheme == GradeScheme.European ? ClosedPlateEu : ClosedPlateNa, Variation = -1, Pos = new float3(s.Pos.x, plateY, s.Pos.y),
                        Rot = math.mul(rot, quaternion.RotateZ(plateRoll)), Role = SignPartRole.Plate, Row = -1,
                    });
                    return;
                }
                case SignKind.Trailhead:
                {
                    into.Add(new SignPart { Prefab = TrailheadPrefab, Variation = -1, Pos = origin, Rot = rot, Role = SignPartRole.Sign, Row = -1 });
                    // the name strip (Write Everywhere text) only with names: the header alone is a finished sign
                    if (nameStrip)
                        into.Add(new SignPart { Prefab = TrailheadNameStrip, Variation = -1, Pos = origin, Rot = rot, Role = SignPartRole.NameStrip, Row = -1 });
                    string plate = JunctionSignRules.TrailheadPlateOf(s.Style, out int v, out int vs);
                    if (plate != null)
                        into.Add(new SignPart { Prefab = plate, Variation = v, Variations = vs, Pos = origin + math.mul(rot, TrailheadPlate), Rot = rot, Role = SignPartRole.Plate, Row = -1 });
                    Digits(s.Number, "T5", false, TrailheadWindow, T5CellM, origin, rot, into);
                    return;
                }
                case SignKind.Difficulty:
                case SignKind.Pole:
                case SignKind.Signpost:
                case SignKind.Board:
                {
                    string name = PrefabOf(s.Kind, s.Style, out int v, out int vs);
                    if (name == null)
                        return;
                    into.Add(new SignPart { Prefab = name, Variation = v, Variations = vs, Pos = origin, Rot = rot, Role = SignPartRole.Sign, Row = -1 });
                    if (s.Kind == SignKind.Difficulty && name == MarkerDisc)
                        Digits(s.Number, "T4", false, DiscWindow, T4CellM, origin, rot, into);
                    return;
                }
                default:
                {
                    string name = s.Kind == SignKind.ParkGate ? ParkGateOf(s.Number) : DerivedPrefabOf(s.Kind);
                    if (name != null)
                        into.Add(new SignPart { Prefab = name, Variation = -1, Pos = origin, Rot = rot, Role = SignPartRole.Sign, Row = -1 });
                    return;
                }
            }
        }

        /// <summary>The digit tiles of <paramref name="number"/> (1-999; none otherwise) centered in a window (prefab frame), text toward the
        /// reader's right (-X on a +Z face, the tile frame of TowerNumberTiles); <paramref name="blank"/>: the class's Blank behind 1-2 digits.</summary>
        public static void Digits(int number, string cls, bool blank, float3 window, float cell, float3 origin, quaternion rot, List<SignPart> into)
        {
            if (number < 1 || number > 999)
                return;
            string t = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int k = t.Length;
            bool back = blank && k < 3;
            if (back)
                into.Add(new SignPart { Prefab = TileName(cls, -1), Variation = -1, Pos = origin + math.mul(rot, window), Rot = rot, Role = SignPartRole.Digit, Row = -1 });
            for (int i = 0; i < k; i++)
            {
                float u = (i - (k - 1) * 0.5f) * cell;
                float3 local = window + new float3(-u, 0f, back ? TileLayerM : 0f);
                into.Add(new SignPart { Prefab = TileName(cls, t[i] - '0'), Variation = -1, Pos = origin + math.mul(rot, local), Rot = rot, Role = SignPartRole.Digit, Row = i });
            }
        }
    }
}
