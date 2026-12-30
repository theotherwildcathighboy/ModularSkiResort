// TrailSnowRules: the per-segment snow model of a spine trail. Pure (Unity.Mathematics only): tests/TrailBatch runs it headless, and
// TrailSnowSystem only feeds it the air, the natural snow and the clock.
// A segment is SkiTrail.m_StepCm (10 m) of arc in skiing direction. Effective depth = max(natural, made), never the sum, so a grid read
// that already holds injected snow is never counted twice. Natural snow lives in the vanilla grid and is never saved here.
// The open state reads depth only (bars with hysteresis, continuity over bands of arc, not elevation); ice, bare and melt are look and
// stats only.
// Engine notes: EngineNotes/TrailSnowRules.md

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The per-pass inputs of TrailSnowRules.Step: the air, the clock, the season and the traffic.</summary>
    internal struct TrailSnowEnv
    {
        public float AirAtBaseC;       // the air at BaseHeight now (SnowLineSystem's coefficients)
        public float BaseHeight;
        public float LapsePerM;        // degrees per meter of height
        public float FreezingC;        // ClimateSystem.freezingTemperature
        public float MarginC;          // the gun margin above freezing (ClampMargin of the setting)
        public bool GunSeason;         // the gun season of the trail's ski area (SeasonWindowRules.Guns)
        public float DtHours;          // game hours since the last pass (0 on the first pass of a load)
        public uint Frame;             // the simulation frame (stamps)
        public bool SnapshotKnown;     // this pass has a usable snow-map snapshot (the natural read below is from it)
        public uint SnapshotFrame;     // its sim frame (the natural read's age)
        public bool Night;             // the trail's grooming window (SnowcatWindow.TrailNow)
        public bool NoonKnown;         // NoonFrame is set (else a night is half a day without a pass)
        public uint NoonFrame;         // the frame of the last midday, which parts the nights: a later stamp is tonight's
        public bool Day;               // the traffic and sun window
        public float TrafficLoad;      // skiers on the trail per hour over its capacity per hour (the CCC estimate; the carriers' per-segment load replaces it when given)
        public bool Continuity;        // Options "Runs need snow top to bottom"
        // the season rules (below; the system sets them, a host sim that leaves Seasons off runs the plain pass rules).
        public bool Seasons;           // the season rules on
        public bool MorningCheck;      // this pass crossed MorningCheckHour (the patrol's daily open / close decision)
        public bool OpenCheck;         // this pass crossed one of the hours a closed trail may open at (CrossedOpenCheck)
        public float[] AirAheadC;      // the air at BaseHeight now and at each full hour from now to DayEndHour (AirAhead of them), for an opening after the morning check
        public int AirAhead;
        public bool OpenSeason;        // the date lets a closed trail of the ski area open (SeasonWindowRules.Open)
        public bool SeasonEnds;        // the area's own months are over and its lifts are closed for the night (SeasonEnds): an open trail closes now
        public bool Raining;           // it rains: the live precipitation at or over SkiDayRules.SnowPrecipMin (no gun where the air is above freezing)
        public bool NoPisteOpen;       // no piste of the ski area is open (the cat tracks step after the pistes; CatTrackCloses; false = no effect)
    }

    /// <summary>One trail's live snow: the segment arrays and the trail's state. Runtime only; SkiTrailSnow saves the segment fields.</summary>
    internal sealed class TrailSnowModel
    {
        public int Count;
        public float LengthM, PlanAreaM2, StepM;
        public byte Kind;
        public int TrailFlags;
        public RunFeatures Features;
        // geometry (rebuilt on a shape change, never saved)
        public float[] AtM, AreaM2, WidthM, Elev, Grade, Sun;
        public float2[] Pos;
        public int[] Band;
        public float BottomY, TopY;
        // the saved fields, live
        public float[] Made, Natural, Wear;
        public float[] RawNatural;     // runtime only: the grid's as-fallen depth at the last read (NaN = none this load); Natural is it settled
        public int[] GroomFrame, IceFrame, Flags, Aux;
        public RunSnowRules.PackGun[] Gun;               // per segment: Running = the trail's guns run AND this segment is under the stop depth
        public RunSnowRules.PackGun TrailGun;            // the trail's one gun state (hysteresis on its mean pack), rebuilt at load; Stopped without guns
        public bool NaturalKnown;      // at least one grid read since the load
        public uint NaturalFrame;      // the snapshot frame of the last grid read (runtime only, never saved)
        // the trail
        public RunSnowState State = RunSnowState.Unknown;
        public float Share, OpenShare = float.NaN, WorstBand = float.NaN, MeanDepthM, Published = float.NaN;
        public bool WorstIsBottom;
        public float MakingAreaM2, ColdAreaM2, IcyShare, BareShare;

        /// <summary>Some segment is too warm for its guns and has less snow than they start at (the hub's reason, GunsFilled).</summary>
        public bool WarmShort;
        public bool MadeShows;         // runtime only: made snow lies where the game's own snow is gone (TrailSnowRules.MadeShowsNext)
        public int LookVersion;        // ++ when the ribbon would draw something else (depth quantum, ice, bare, groom, melt step)
        public float Warmth = float.NaN;   // runtime only: the air above freezing (C), area weighted, smoothed (TrailSnowRules.WarmthTauHours)
        public float OpenHeldHours;        // runtime only: game hours a closed trail has held the open bar (TrailSnowRules.GatedState)
        public bool HoldAtFirstRead;       // runtime only: loaded closed; its first natural read counts as having held the open bar (LoadMeasure)
        public float ThinBandDepthM = float.NaN;   // runtime only: the mean depth of the thinnest arc band (the melt look reads it)
        public float UnknownHours;         // runtime only: game hours a trail has held its state, new or loaded, for its first natural read
        // the limits of the grooming sheds and pump houses (SkiOperationsSystem sets them before each pass; the defaults limit nothing)
        public bool FreeTopUp = true;      // the groomer still makes snow up to GroomedTargetDepthM on a groomed trail without guns (the grace)
        public bool GroomLimited;          // only the part [GroomFromM, GroomToM) of the arc gets tonight's pass; false = the whole trail
        public float GroomFromM, GroomToM;
        public float GroomShare = 1f;      // the part a groomer gets to on each of its nights (0..1): the grooming bill follows it
        public bool BilledAtBuildings;     // the shed and the pump house carry most of the cost: OperationsPrices.PerHaShare of the charge per hectare is left
        public float GunShare = 1f;        // the share of its guns the pump houses feed (0..1): scales the build and the making area
        public float WantAreaM2;           // the area the guns would have made snow on in the last pass with full pumps (the pump queue reads it)

        public TrailSnowModel(int n)
        {
            Count = n;
            AtM = new float[n]; AreaM2 = new float[n]; WidthM = new float[n]; Elev = new float[n]; Grade = new float[n]; Sun = new float[n];
            Pos = new float2[n]; Band = new int[n];
            Made = new float[n]; Natural = new float[n]; Wear = new float[n];
            RawNatural = new float[n];
            for (int i = 0; i < n; i++)
                RawNatural[i] = float.NaN;
            GroomFrame = new int[n]; IceFrame = new int[n]; Flags = new int[n]; Aux = new int[n];
            Gun = new RunSnowRules.PackGun[n];
        }

        /// <summary>The effective depth of segment i: the larger of the settled natural snow and the made pack. The rules and the hub
        /// read it (one depth).</summary>
        public float Depth(int i) => math.max(Natural[i] > 0f ? Natural[i] : 0f, Made[i] > 0f ? Made[i] : 0f);

        /// <summary>The natural snow of segment i as the gun stop reads it: as fallen (the grid's depth, the 1.0.x stop) once the settled
        /// natural snow alone holds the trail's open bar (OpenBarM), else the settled depth. So the guns stop on natural snow where they did
        /// before (2.0 m as fallen, 0.66 m settled) only when that snow also opens the trail: a trail with a thin made pack never sits
        /// closed with its guns off. The settled depth when never read.</summary>
        public float GunNatural(int i)
        {
            float settled = Natural[i] > 0f ? Natural[i] : 0f;
            if (float.IsNaN(RawNatural[i]) || settled < OpenBarM)
                return settled;
            return math.max(settled, RawNatural[i]);
        }

        /// <summary>The trail's open bar (m): RunSnowRules.TrailOpenBarM (20 in, snow guns or not).</summary>
        public float OpenBarM => RunSnowRules.TrailOpenBarM(Features);

        /// <summary>The trail's keep bar (m): RunSnowRules.TrailKeepBarM of its features (6 in for every trail).</summary>
        public float KeepBarM => RunSnowRules.TrailKeepBarM(Features);

        /// <summary>The snow on segment i there is to work with: the made pack or the natural snow as the gun stop reads it (GunNatural).
        /// The gun stop and the halfpipe's snow test read it.</summary>
        public float WorkableDepth(int i) => math.max(Made[i] > 0f ? Made[i] : 0f, GunNatural(i));
    }

    /// <summary>A trail's snow as it lay before an edit: what an undo puts back and what the pieces of a split, cut or join take.</summary>
    internal sealed class TrailSnowPart
    {
        public SkiTrailSnow[] Snow;   // the buffer (null: the trail had none)
        public float LengthM;         // the arc it covers
        public TrailSnowModel Live;   // the model then, for the unsaved natural snow (null: none)

        /// <summary>The same snow over another arc length (a join moves the joint within its gap).</summary>
        public TrailSnowPart Over(float lengthM) => new TrailSnowPart { Snow = Snow, Live = Live, LengthM = lengthM };
    }

    internal static class TrailSnowRules
    {
        /// <summary>The parts scaled to cover <paramref name="lengthM"/> together (an undone cut gives the gap to its neighbors). Null without a part
        /// or a length.</summary>
        public static TrailSnowPart[] Fit(TrailSnowPart[] parts, float lengthM)
        {
            float sum = 0f;
            foreach (TrailSnowPart p in parts)
            {
                if (p == null)
                    return null;
                sum += p.LengthM;
            }
            if (!(sum > 0f))
                return null;
            var fit = new TrailSnowPart[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                fit[i] = parts[i].Over(parts[i].LengthM * lengthM / sum);
            return fit;
        }

        /// <summary>Overlaps under this are float noise, so equal segment grids give back equal values.</summary>
        private const float CarveMinM = 0.01f;

        /// <summary><paramref name="n"/> segments over [fromM, toM] of the parts laid end to end. Depth and wear are the length-weighted
        /// mean of what each new segment covers, so the snow volume is kept; stamps, flags and aux come from the largest share. A part
        /// without a buffer counts as bare.</summary>
        public static SkiTrailSnow[] Carve(TrailSnowPart[] parts, float fromM, float toM, int n)
        {
            var r = new SkiTrailSnow[math.max(0, n)];
            float d = n > 0 ? (toM - fromM) / n : 0f;
            for (int i = 0; i < r.Length; i++)
            {
                float a = fromM + i * d, b = fromM + (i + 1) * d, start = 0f, best = 0f;
                double depth = 0.0, wear = 0.0, w = 0.0;
                SkiTrailSnow pick = SkiTrailSnow.New(0); // SPARE-OK: a segment of a new piece, replaced by the one it covers most
                foreach (TrailSnowPart part in parts)
                {
                    int count = part.Snow != null ? part.Snow.Length : 0;
                    float seg = part.LengthM / math.max(1, count);
                    for (int k = 0; k < math.max(1, count); k++)
                    {
                        float over = math.min(b, start + (k + 1) * seg) - math.max(a, start + k * seg);
                        if (over <= CarveMinM)
                            continue;
                        SkiTrailSnow v = count > 0 ? part.Snow[k] : SkiTrailSnow.New(0); // SPARE-OK: stands for a trail without a buffer
                        depth += (double)over * v.m_DepthMm;
                        wear += (double)over * v.m_Wear;
                        w += over;
                        if (over > best + CarveMinM)
                        {
                            best = over;
                            pick = v;
                        }
                    }
                    start += part.LengthM;
                }
                if (w > 0.0)
                {
                    pick.m_DepthMm = (int)math.round(depth / w);
                    pick.m_Wear = (int)math.round(wear / w);
                }
                r[i] = pick;
            }
            return r;
        }

        /// <summary>The model of a piece, a joined trail or a restored one: laid on <paramref name="shape"/>, its saved fields carved from
        /// the parts (<paramref name="snow"/>, the buffer to write) and the natural snow taken from their models by place. The open state
        /// is the trail's saved bit until the next morning check. A closed trail has held the open bar as long as the part that held it the
        /// shortest.</summary>
        public static TrailSnowModel Rebuild(TrailSnowPart[] parts, float fromM, float toM, TrailShape shape, int stepCm, byte kind,
                                             int trailFlags, Func<float2, float> heightAt, float freezingC, float marginC,
                                             out SkiTrailSnow[] snow)
        {
            TrailSnowModel m = Layout(shape, stepCm, kind, trailFlags, heightAt);
            snow = Carve(parts, fromM, toM, m.Count);
            Seed(m, snow, PackFor(m.Features, freezingC, marginC, out _), out _);
            float d = (toM - fromM) / m.Count;
            bool known = true, any = false, loaded = true;
            float held = float.MaxValue;
            for (int i = 0; i < m.Count; i++)
            {
                float x = fromM + (i + 0.5f) * d, start = 0f;
                int p = 0;
                while (p < parts.Length - 1 && x >= start + parts[p].LengthM)
                    start += parts[p++].LengthM;
                TrailSnowModel from = parts[p].Live;
                if (from == null || from.Count == 0 || !(parts[p].LengthM > 0f))
                {
                    known = loaded = false;
                    held = 0f;
                    continue;
                }
                int k = math.clamp((int)((x - start) / parts[p].LengthM * from.Count), 0, from.Count - 1);
                m.Natural[i] = from.Natural[k];
                m.RawNatural[i] = from.RawNatural[k];
                known &= from.NaturalKnown;
                held = math.min(held, from.OpenHeldHours);
                loaded &= from.HoldAtFirstRead;
                m.MadeShows |= from.MadeShows;
                if (!any)
                    m.NaturalFrame = from.NaturalFrame;
                any = true;
            }
            m.NaturalKnown = known && any;
            m.OpenHeldHours = any ? held : 0f;
            m.HoldAtFirstRead = any && loaded;
            RunSnowState state = (trailFlags & TrailRules.FlagOpen) != 0 ? RunSnowState.Open : RunSnowState.Closed;
            m.State = state;
            m.MadeShows = MadeShowsNext(m);
            Measure(m, true);
            m.State = state;
            return m;
        }

        // ---- SkiTrailSnow.m_Flags (saved: never renumber)
        public const int SegMaking = 1 << 0;   // the guns made snow on it in the last pass
        public const int SegBare = 1 << 1;     // effective depth under BareDepthM
        public const int SegThawed = 1 << 2;   // the surface thawed since the last grooming (the first half of an ice cycle)
        public const int SegIcy = 1 << 3;      // iced over (m_IceFrame holds when)
        public const int SegOwnMask = SegMaking | SegBare | SegThawed | SegIcy;   // the bits this build writes; others are kept as read

        // ---- tuning
        public const float TexelAreaM2 = (14336f / 1024f) * (14336f / 1024f);   // one snow-map texel (196 m2): the weight unit of the band rules
        public const float BareDepthM = 0.10f;           // under this the ground shows (the ribbon draws it bare)
        public const float MadeShowsOffM = 0.25f;        // MadeShows ends once the natural snow covers every made segment this deep (it starts under BareDepthM)
        public const float IceUngroomedHours = 12f;      // a groomed surface does not ice within this
        public const float IceSteepGrade = 0.40f;        // steeper scrapes off to ice (40 %: a red pitch)
        public const float IceWearPermille = 400f;       // or this worn
        public const float SunWarmC = 4f;                // the sun warms a fully sun-facing steep surface by this in the day window
        public const float SunFullGrade = 0.30f;         // the sun term grows with the grade up to this
        public const float RefreezeBelowC = 1f;          // it refreezes this far under freezing
        public const float IceFreshSnowM = 0.05f;        // fresh natural snow over the ice clears it
        public const float WearPerHourAtLoad1 = 1000f / 6f;   // permille: a trail at its capacity is chopped up in 6 open hours
        public const float WearSteepGain = 1.5f;         // wear x (1 + gain x grade): skidding on the steeps
        public const float GroomMinDepthM = 0.15f;       // a groomer needs this much snow
        public const float EstimatedTrafficLoad = 0.6f;   // the CCC estimate when no per-segment load is given (0.6 of capacity, an average day)
        /// <summary>The share of a piste trail's making area the snowmaking step bills (the balance lever). 1.0.x billed
        /// only the texels its guns raised, never a fringe texel, so on narrow runs the plan area bills more for the same snow.
        /// A faster build does not help: the bill is area x the time a segment sits under the stop depth while the guns run, not the meters built.</summary>
        public const float SnowmakingBilledShare = 0.75f;

        /// <summary>The direction a sun-facing slope falls toward, in plan (x, z). UNVERIFIED: CS2's map north is taken as +z, so the sun
        /// at noon stands in -z (northern hemisphere). The bridge's sun direction check confirms or flips it.</summary>
        public static readonly float2 SunFacing = new float2(0f, -1f);

        /// <summary>Frames that part two nights: half a game day (a pass of last night never blocks tonight's).</summary>
        public const uint NightGap = (uint)(RunSnowRules.TicksPerDay / 2f);

        /// <summary>A segment last groomed at <paramref name="stamp"/> (0 = never) is due again: no pass tonight, or in the
        /// <paramref name="nights"/> last nights of its plan. A winter night is longer than half a day, so noon parts two nights, not a gap.</summary>
        private static bool GroomDue(uint stamp, in TrailSnowEnv e, int nights)
        {
            uint since = e.NoonKnown ? unchecked(e.Frame - e.NoonFrame) : NightGap;
            return stamp == 0u || unchecked(e.Frame - stamp) >= since + (uint)(nights - 1) * (uint)RunSnowRules.TicksPerDay;
        }

        /// <summary>Grooming interval in game days by plan (TrailRules.GroomingPlanMask >> 4): 0 nightly, 1 every second night, 2 every
        /// fourth night, 3 never. 0 = never.</summary>
        public static int GroomIntervalDays(int plan)
        {
            switch (plan & 3)
            {
                case 0: return 1;
                case 1: return 2;
                case 2: return 4;
                default: return 0;
            }
        }

        /// <summary>The grooming bill factor of a plan: one night in N bills 1/N (never: 0).</summary>
        public static float GroomBillFactor(int plan)
        {
            int n = GroomIntervalDays(plan);
            return n > 0 ? 1f / n : 0f;
        }

        public static int PlanOf(int trailFlags) => (trailFlags & TrailRules.GroomingPlanMask) >> 4;

        // ---- layout

        /// <summary>The segment count of a trail: its length over the step, rounded, at least 1.</summary>
        public static int SegmentCount(float lengthM, int stepCm)
        {
            float step = stepCm > 0 ? stepCm / 100f : TrailRules.DefaultStepCm / 100f;
            if (!(lengthM > 0f))
                return 1;
            return math.max(1, (int)math.round(lengthM / step));
        }

        /// <summary>A model laid on <paramref name="s"/>: n = SegmentCount segments of equal arc, each at its arc midpoint with the width
        /// there, its plan area (width x step), height, grade (fall over 10 m around it) and sun factor (aspect x grade).</summary>
        public static TrailSnowModel Layout(TrailShape s, int stepCm, byte kind, int trailFlags, Func<float2, float> heightAt)
        {
            float len = s != null && s.Count >= 2 ? TrailRules.LengthM(s) : 0f;
            int n = SegmentCount(len, stepCm);
            var m = new TrailSnowModel(n) { LengthM = len, StepM = len > 0f ? len / n : 0f, Kind = kind, TrailFlags = trailFlags };
            m.Features = TrailRules.FeaturesOf(kind, trailFlags);
            if (len <= 0f)
                return m;
            float[] arc = TrailRules.Arc(s.Pos);
            m.BottomY = float.MaxValue;
            m.TopY = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                float mid = (i + 0.5f) * m.StepM;
                int k = TrailRules.SegmentAt(arc, mid);
                float seg = arc[k + 1] - arc[k];
                float f = seg > 1e-6f ? math.saturate((mid - arc[k]) / seg) : 0f;
                float2 p = math.lerp(s.Pos[k], s.Pos[k + 1], f);
                float w = math.lerp(s.Width[k], s.Width[k + 1], f);
                m.AtM[i] = mid;
                m.Pos[i] = p;
                m.WidthM[i] = w;
                m.AreaM2[i] = w * m.StepM;
                m.PlanAreaM2 += m.AreaM2[i];
                float h = heightAt != null ? heightAt(p) : 0f;
                m.Elev[i] = h;
                m.BottomY = math.min(m.BottomY, h);
                m.TopY = math.max(m.TopY, h);
                // the fall line: 5 m back and ahead along the spine
                float2 a = TrailRules.PointAt(s.Pos, arc, math.max(0f, mid - 5f)), b = TrailRules.PointAt(s.Pos, arc, math.min(len, mid + 5f));
                float run = math.distance(a, b);
                float ha = heightAt != null ? heightAt(a) : 0f, hb = heightAt != null ? heightAt(b) : 0f;
                m.Grade[i] = run > 0.5f ? math.abs(ha - hb) / run : 0f;
                float2 down = run > 0.5f ? (ha >= hb ? (b - a) : (a - b)) / run : float2.zero;
                m.Sun[i] = SunFactor(down, m.Grade[i]);
                m.Band[i] = math.min(RunSnowRules.ContinuityBands - 1, (int)(mid / len * RunSnowRules.ContinuityBands));
            }
            return m;
        }

        /// <summary>Passes between two re-layouts of a trail on today's terrain (about 1.5 game hours).</summary>
        public const int RelayoutPasses = 32;

        /// <summary>Whether a trail is laid again in this pass: each trail once in RelayoutPasses, in the pass its entity index gives it. The
        /// indices of a build follow each other, so a big ski area spreads over all passes and no single pass measures every trail.</summary>
        public static bool RelayoutDue(long pass, int index) => (pass + (uint)index) % RelayoutPasses == RelayoutPasses - 1;

        /// <summary>Takes the terrain of a new layout of the same trail (heights, grades, sun). The snow stays. False when the trail has another
        /// shape by now.</summary>
        public static bool TakeGround(TrailSnowModel m, TrailSnowModel fresh)
        {
            if (fresh.Count != m.Count)
                return false;
            Array.Copy(fresh.Elev, m.Elev, m.Count);
            Array.Copy(fresh.Grade, m.Grade, m.Count);
            Array.Copy(fresh.Sun, m.Sun, m.Count);
            m.BottomY = fresh.BottomY;
            m.TopY = fresh.TopY;
            return true;
        }

        /// <summary>How much the sun warms a slope falling toward <paramref name="downXZ"/> (unit, plan) at <paramref name="grade"/>:
        /// the aspect toward SunFacing (0..1) times the grade share up to SunFullGrade. Flat or shady: 0.</summary>
        public static float SunFactor(float2 downXZ, float grade)
        {
            float aspect = math.saturate(math.dot(downXZ, SunFacing));
            return aspect * math.saturate(grade / SunFullGrade);
        }

        /// <summary>Seeds the live fields from the saved buffer (index-aligned when the counts agree; resampled by arc length otherwise,
        /// <paramref name="resampled"/> true). The gun state starts as PackGunAfterLoad; natural snow is unknown until the first grid read.</summary>
        public static void Seed(TrailSnowModel m, SkiTrailSnow[] saved, in RunSnowRules.PackParams p, out bool resampled)
        {
            resampled = false;
            if (saved == null || saved.Length == 0)
            {
                for (int i = 0; i < m.Count; i++)
                    m.Gun[i] = RunSnowRules.PackGunAfterLoad(p, 0f);
                return;
            }
            SkiTrailSnow[] src = saved;
            double sum = 0.0, w = 0.0;
            if (saved.Length != m.Count)
            {
                src = Resample(saved, m.Count);
                resampled = true;
            }
            for (int i = 0; i < m.Count; i++)
            {
                m.Made[i] = RunSnowRules.PackDepthFromMm(src[i].m_DepthMm);
                m.Wear[i] = math.clamp(src[i].m_Wear, 0, 1000);
                m.GroomFrame[i] = src[i].m_GroomFrame;
                m.IceFrame[i] = src[i].m_IceFrame;
                m.Flags[i] = src[i].m_Flags;
                m.Aux[i] = src[i].m_Aux;
                m.Gun[i] = RunSnowRules.PackGunAfterLoad(p, m.Made[i]);
                sum += m.AreaM2[i] * math.min(m.Made[i], p.StopDepthM);
                w += m.AreaM2[i];
            }
            m.TrailGun = m.Features.Snowmaking ? RunSnowRules.PackGunAfterLoad(p, w > 0.0 ? (float)(sum / w) : 0f) : RunSnowRules.PackGun.Stopped;
        }

        /// <summary>The buffer resampled to <paramref name="n"/> segments by arc length: each new segment reads the old ones at its own
        /// arc fraction; the made depth and the wear are interpolated linearly, the stamps, flags and aux come from the nearest old segment.
        /// An empty source gives n fresh segments. Never throws.</summary>
        public static SkiTrailSnow[] Resample(SkiTrailSnow[] old, int n)
        {
            var r = new SkiTrailSnow[math.max(0, n)];
            if (n <= 0)
                return r;
            if (old == null || old.Length == 0)
            {
                for (int i = 0; i < n; i++)
                    r[i] = SkiTrailSnow.New(0); // SPARE-OK: a fresh segment of a new model
                return r;
            }
            int m = old.Length;
            for (int i = 0; i < n; i++)
            {
                float x = (i + 0.5f) / n * m - 0.5f;   // the position in old segment centers
                int a = math.clamp((int)math.floor(x), 0, m - 1), b = math.min(m - 1, a + 1);
                float f = math.saturate(x - a);
                int near = f < 0.5f ? a : b;
                SkiTrailSnow v = old[near];
                v.m_DepthMm = (int)math.round(math.lerp(old[a].m_DepthMm, old[b].m_DepthMm, f));
                v.m_Wear = (int)math.round(math.lerp(old[a].m_Wear, old[b].m_Wear, f));
                v.m_Version = SkiTrailSnow.CurrentVersion;
                r[i] = v;
            }
            return r;
        }

        /// <summary>The live fields as the buffer saves them, keeping each element's unknown flag bits (the spare rule: <paramref name="prev"/>
        /// holds the elements as read, index-aligned, or null).</summary>
        public static void Write(TrailSnowModel m, SkiTrailSnow[] into, SkiTrailSnow[] prev)
        {
            for (int i = 0; i < m.Count && i < into.Length; i++)
            {
                SkiTrailSnow v = prev != null && i < prev.Length ? prev[i] : SkiTrailSnow.New(0); // SPARE-OK: starts from the element as read when there is one
                v.m_DepthMm = RunSnowRules.PackDepthToMm(m.Made[i]);
                v.m_Wear = (int)math.round(math.clamp(m.Wear[i], 0f, 1000f));
                v.m_GroomFrame = m.GroomFrame[i];
                v.m_IceFrame = m.IceFrame[i];
                v.m_Aux = m.Aux[i];
                into[i] = v.WithFlags(SegOwnMask, m.Flags[i]);
            }
        }

        /// <summary>The pack parameters of a trail's features: snowmaking (a piste or a cat track with guns) builds to the 2.0 m base at
        /// the gun margin; a groomed piste without guns ramps to GroomedTargetDepthM at freezing (the 1.0.x groomed gate) while
        /// <paramref name="freeTopUp"/> is on, else its groomer only packs what fell. Others build nothing (<paramref name="builds"/>
        /// false). The parameters are the same with and without the top-up: only the build goes.</summary>
        public static RunSnowRules.PackParams PackFor(RunFeatures f, float freezingC, float marginC, out bool builds, bool freeTopUp = true)
        {
            if (f.Snowmaking)
            {
                builds = true;
                return RunSnowRules.PackParams.For(freezingC, RunSnowRules.ClampMargin(marginC));
            }
            if (f.IsPiste && f.Groomed)
            {
                builds = freeTopUp;
                RunSnowRules.PackParams p = RunSnowRules.PackParams.With(RunSnowRules.GroomedTargetDepthM, RunSnowRules.GroomedMarginC);
                p.FreezingC = float.IsNaN(freezingC) ? 0f : freezingC;
                return p;
            }
            builds = false;
            RunSnowRules.PackParams q = RunSnowRules.PackParams.For(freezingC, RunSnowRules.ClampMargin(marginC));
            return q;
        }

        /// <summary>The air at segment i now.</summary>
        public static float AirAt(TrailSnowModel m, int i, in TrailSnowEnv e) => e.AirAtBaseC - (m.Elev[i] - e.BaseHeight) * e.LapsePerM;

        /// <summary>ONE pass of the model (see the file header). <paramref name="natural"/>: the grid's depth per segment (m), NaN keeps
        /// the last read; null = no read this pass. <paramref name="traffic"/>: the carriers' per-segment load (skiers per hour over capacity),
        /// null = e.TrafficLoad everywhere. Order per segment: the made pack melts at its air, the natural read lands, the gun state steps
        /// on max(made, natural) (cold segments only), the guns build, then grooming, wear and ice; then the trail's open state.</summary>
        public static void Step(TrailSnowModel m, in TrailSnowEnv e, float[] natural, float[] traffic)
        {
            RunFeatures f = m.Features;
            RunSnowRules.PackParams p = PackFor(f, e.FreezingC, e.MarginC, out bool builds, m.FreeTopUp);
            float dt = e.DtHours > 0f ? math.min(e.DtHours, RunSnowRules.MaxPackStepHours) : 0f;
            float threshold = p.FreezingC + p.MarginC;
            bool gunKind = f.Snowmaking;
            bool available = builds && e.GunSeason;
            bool coldSeason = (builds || (f.IsPiste && f.Groomed)) && e.GunSeason;   // ColdAreaM2 feeds the bill: the lost top-up leaves it alone
            float gunShare = gunKind ? math.saturate(m.GunShare) : 1f;   // NaN reads 0
            bool groomed = f.Groomed;
            int interval = groomed ? GroomIntervalDays(PlanOf(m.TrailFlags)) : 0;
            uint iceGap = (uint)(IceUngroomedHours * RunSnowRules.FramesPerGameHour);
            int lookBefore = LookKey(m);
            m.MakingAreaM2 = 0f;
            m.ColdAreaM2 = 0f;
            m.WarmShort = false;
            m.WantAreaM2 = 0f;
            // Pass 1: the made pack melts at each segment's air, the natural read lands; the trail's gun state steps on the mean pack of
            // its cold segments (min(max(made, natural), stop), area weighted), as a 1.0.x run's does (one state per run). Per-segment restarts kept
            // the guns running on every segment that dipped under the restart line and billed 19-34 % more per open run-hour; one state per trail
            // bills like 1.0.x.
            double packSum = 0.0, coldW = 0.0, warmSum = 0.0, warmW = 0.0;
            float settleKeep = RunSnowRules.SettleKeep(dt);   // the natural snow's settle, one exp per pass
            bool stale = !NaturalFresh(m, e.Frame);   // before this pass's read lands
            bool landed = false;
            for (int i = 0; i < m.Count; i++)
            {
                float air = AirAt(m, i, e);
                warmSum += m.AreaM2[i] * math.max(0f, air - p.FreezingC);
                warmW += m.AreaM2[i];
                float made = m.Made[i] >= 0f ? m.Made[i] : 0f;   // NaN from a hand-edited save
                // the made / groomed pack melts by its own law (degree hours, the sun on a sunny aspect in the day window), not the
                // game's 0.333 m per hour of loose snow: a spring thaw over days, edges and sunny pitches first
                float packMelt = e.Seasons ? PackThawM(made, air + (e.Day ? SunWarmC * m.Sun[i] : 0f), p.FreezingC, dt)
                                           : RunSnowRules.PackMeltM(p, made, air, dt);
                m.Made[i] = math.max(0f, made - packMelt);
                // The natural snow: the grid's as-fallen depth (this pass's read, or the last one), settled (RunSnowRules.SettleStepM:
                // the first read of a load starts at SettleStartM; fresh snow lands as fallen and settles over SettleTauHours).
                float rawBefore = m.RawNatural[i], rawNow = rawBefore;
                bool read = false;
                if (natural != null && i < natural.Length && !float.IsNaN(natural[i]))
                {
                    rawNow = math.max(0f, natural[i]);
                    landed = read = true;
                }
                else if (stale && !float.IsNaN(rawBefore))
                {
                    // No snow-map read newer than MaxSnapshotAgeFrames (a failing readback, a disabled injection): the last natural
                    // snow is an estimate now and melts at the segment's air like the made pack (the game's law, on the as-fallen depth).
                    // Never kept at full depth through a summer. A NaN segment of a fresh trail (off the playable area: trails are built
                    // inside it) keeps its value.
                    rawNow = math.max(0f, rawBefore - RunSnowRules.PackMeltM(p, rawBefore, air, dt));
                }
                if (!float.IsNaN(rawNow))
                {
                    m.Natural[i] = RunSnowRules.SettleStepByM(float.IsNaN(rawBefore) ? float.NaN : m.Natural[i], rawBefore, rawNow, settleKeep);
                    m.RawNatural[i] = read ? RunSnowRules.SettleRawRef(rawBefore, rawNow) : rawNow;   // the estimate's melt is no read noise
                }
                else if (stale)
                {
                    // never read this load (an edit carried the settled depth over without its read): melt it as is
                    float nat = m.Natural[i] >= 0f ? m.Natural[i] : 0f;
                    m.Natural[i] = math.max(0f, nat - RunSnowRules.PackMeltM(p, nat, air, dt));
                }
                if (builds && air <= threshold)
                {
                    // the gun stop reads the natural snow through GunNatural (as fallen once it holds the open bar settled)
                    packSum += m.AreaM2[i] * math.min(math.max(m.Made[i], m.GunNatural(i)), p.StopDepthM);
                    coldW += m.AreaM2[i];
                }
            }
            if (warmW > 0.0)
                m.Warmth = NextWarmth(m.Warmth, (float)(warmSum / warmW), dt);
            if (landed)
            {
                if (!m.NaturalKnown)
                    m.MadeShows = false;   // only a guess until now: the first read decides alone
                m.NaturalKnown = true;
                m.NaturalFrame = e.SnapshotKnown ? e.SnapshotFrame : e.Frame;
            }
            if (gunKind && coldW > 0.0)
                m.TrailGun = RunSnowRules.NextPackGun(p, m.TrailGun, (float)(packSum / coldW));
            // A groomed trail without guns has no gun state (TrailGun stays Stopped): its groomer tops the pack up to GroomedTargetDepthM
            // while cold, with no hysteresis. That top-up is pack built (SegMaking, MakingAreaM2: the ribbon's build look), not a gun.
            bool building = gunKind ? m.TrailGun == RunSnowRules.PackGun.Running : builds;
            for (int i = 0; i < m.Count; i++)
            {
                float air = AirAt(m, i, e);
                float made = m.Made[i];
                int flags = m.Flags[i] & ~SegMaking;
                bool cold = air <= threshold;
                // A segment whose own pack (natural snow included) is at the stop depth stops at once, whatever the trail's state
                m.Gun[i] = building && math.max(made, m.GunNatural(i)) < p.StopDepthM - RunSnowRules.HalfQuantum * RunSnowRules.SnowHeightScaleM
                    ? RunSnowRules.PackGun.Running : RunSnowRules.PackGun.Stopped;
                if (coldSeason && cold)
                    m.ColdAreaM2 += m.AreaM2[i];
                m.WarmShort |= gunKind && !cold && math.max(made, m.GunNatural(i)) < p.StopDepthM - p.RestartBandM;
                if (RunSnowRules.PackGunsMaking(p, m.Gun[i], air, available) && (!e.Seasons || GunWeatherOk(air, p.FreezingC, e.Day, e.Raining)))
                {
                    if (gunKind)
                        m.WantAreaM2 += m.AreaM2[i];
                    if (gunShare > 0f)
                    {
                        // with the season rules the guns build at SeasonBuildScale of the 1.0.x ramp (a cold game night lays the opening
                        // base); pumps that feed a part of the guns build that part of it, over the whole trail
                        float rate = (e.Seasons ? RunSnowRules.MeanRampRate * SeasonBuildScale : RunSnowRules.MeanRampRate) * gunShare;
                        RunSnowRules.PackResult r = RunSnowRules.PackStep(p, made, air, true, m.Gun[i], dt, rate, applyMelt: false);
                        made = r.DepthM;
                        flags |= SegMaking;
                        m.MakingAreaM2 += m.AreaM2[i] * gunShare;
                    }
                }
                m.Made[i] = made;
                float depth = math.max(made, m.Natural[i]);
                uint gf = unchecked((uint)m.GroomFrame[i]);
                // grooming: once per night per plan interval, on a segment with enough snow to work. With the capacity rules the window
                // holds the plan (SkiOperationsSystem gives one only on the trail's nights), and only the one pass a night is checked here
                bool due = m.GroomLimited ? m.AtM[i] >= m.GroomFromM && m.AtM[i] < m.GroomToM && GroomDue(gf, e, 1)
                                          : interval > 0 && GroomDue(gf, e, interval);
                if (groomed && interval > 0 && e.Night && depth >= GroomMinDepthM && due)
                {
                    m.GroomFrame[i] = unchecked((int)(e.Frame == 0u ? 1u : e.Frame));
                    gf = unchecked((uint)m.GroomFrame[i]);
                    // the groomer packs the fresh snow: the natural snow is at its settled equilibrium after the pass
                    if (!float.IsNaN(m.RawNatural[i]))
                        m.Natural[i] = math.min(m.Natural[i], RunSnowRules.SettledEquilibriumM(m.RawNatural[i]));
                    // with Seasons the groomed natural snow is the pack (it melts by PackThawM, not by the game's loose-snow law)
                    if (e.Seasons)
                    {
                        made = GroomedPackM(made, m.Natural[i], p.StopDepthM);
                        m.Made[i] = made;
                    }
                    m.Wear[i] = 0f;
                    flags &= ~(SegThawed | SegIcy);
                    m.IceFrame[i] = 0;
                    m.Aux[i] = 0;
                }
                // wear: skiers in the day window on an open trail
                if (e.Day && m.State == RunSnowState.Open && dt > 0f)
                {
                    float load = traffic != null && i < traffic.Length && traffic[i] >= 0f ? traffic[i] : math.max(0f, e.TrafficLoad);
                    m.Wear[i] = math.min(1000f, m.Wear[i] + WearPerHourAtLoad1 * load * (1f + WearSteepGain * m.Grade[i]) * dt);
                }
                // ice: thaw, then refreeze on an ungroomed, steep or worn surface
                float surface = air + (e.Day ? SunWarmC * m.Sun[i] : 0f);
                bool hasSnow = depth >= BareDepthM;
                if (hasSnow && surface > p.FreezingC)
                    flags |= SegThawed;
                bool ungroomed = gf == 0u || e.Frame - gf >= iceGap;
                if ((flags & SegThawed) != 0 && (flags & SegIcy) == 0 && hasSnow && surface <= p.FreezingC - RefreezeBelowC && ungroomed &&
                    (m.Grade[i] >= IceSteepGrade || m.Wear[i] >= IceWearPermille))
                {
                    flags = (flags | SegIcy) & ~SegThawed;
                    m.IceFrame[i] = unchecked((int)(e.Frame == 0u ? 1u : e.Frame));
                    m.Aux[i] = RunSnowRules.PackDepthToMm(m.Natural[i]);
                }
                if ((flags & SegIcy) != 0 && ((flags & SegMaking) != 0 || !hasSnow ||
                                              m.Natural[i] >= RunSnowRules.PackDepthFromMm(m.Aux[i]) + IceFreshSnowM))
                {
                    flags &= ~(SegIcy | SegThawed);   // a new surface: the thaw before it no longer counts
                    m.IceFrame[i] = 0;
                    m.Aux[i] = 0;
                }
                flags = hasSnow ? flags & ~SegBare : flags | SegBare;
                m.Flags[i] = flags;
            }
            if (e.Seasons)
            {
                bool late = e.OpenCheck && !e.MorningCheck && e.OpenSeason && m.State == RunSnowState.Closed &&
                            (m.HoldAtFirstRead || m.OpenHeldHours + dt >= OpenHoldHours - 1e-3f) && LastsTheDay(m, e, p, e.Continuity && f.IsPiste);
                Measure(m, e.Continuity && f.IsPiste, e.MorningCheck, e.OpenSeason, dt, e.Day, e.SeasonEnds, late);   // the patrol's daily decision (GatedState)
                if (m.State == RunSnowState.Open && CatTrackCloses(f.IsCatTrack, e.MorningCheck, e.OpenSeason, e.NoPisteOpen))
                {
                    m.State = RunSnowState.Closed;   // out of season it melts no later than the pistes it serves
                    m.OpenHeldHours = 0f;
                }
            }
            else
                Measure(m, e.Continuity && f.IsPiste);   // cat tracks keep the area rule (1.0.x)
            m.MadeShows = MadeShowsNext(m);
            if (LookKey(m) != lookBefore)
                m.LookVersion++;
        }

        /// <summary>The share of a trail built from a save (TrailSnowSystem.Build). The saved state stays: only the gated Measure of a pass or a
        /// first look moves it (the natural snow is not saved, so the share reads 0 m and would close an open trail on the load).
        /// <paramref name="fromSave"/>: the hours a closed trail has held the open bar are not saved either. If its first read finds the bar, it
        /// counts as held (HoldAtFirstRead): with one opening morning a month, new hours from the load on would cost the month.</summary>
        public static void LoadMeasure(TrailSnowModel m, bool continuity, bool fromSave = false)
        {
            RunSnowState state = m.State;
            m.HoldAtFirstRead = fromSave && state == RunSnowState.Closed;
            Measure(m, continuity);
            m.State = state;
        }

        /// <summary>A trail laid again after an edit (its shape, kind, options or name) goes on from <paramref name="have"/>, its model before:
        /// the state, the hours at the open bar and the natural snow (nearest segment by arc share). An edit neither opens nor closes a trail.</summary>
        public static void EditMeasure(TrailSnowModel m, TrailSnowModel have, bool continuity)
        {
            m.State = have.State;
            m.Published = have.Published;
            m.TrailGun = have.TrailGun;
            m.NaturalKnown = have.NaturalKnown;   // natural snow itself is re-read next pass
            m.NaturalFrame = have.NaturalFrame;   // And keeps its age (NaturalFresh)
            // The natural snow comes along: Seed carries only the made pack, and a trail that stays Measured must not read 0 natural snow
            // until the next read (none comes during a readback outage).
            for (int i = 0; i < m.Count && have.Count > 0; i++)
            {
                int k = math.min(have.Count - 1, (int)((i + 0.5f) * have.Count / m.Count));
                m.Natural[i] = have.Natural[k];
                m.RawNatural[i] = have.RawNatural[k];   // and its as-fallen read, so the settling carries on (RunSnowRules.SettleStepM)
            }
            LoadMeasure(m, continuity);
            m.OpenHeldHours = have.OpenHeldHours;
            m.HoldAtFirstRead = have.HoldAtFirstRead;
            m.UnknownHours = have.UnknownHours;
        }

        /// <summary>Measure with the season state gate (GatedState): the share as Measure reads it, the state from the patrol's morning
        /// check.</summary>
        public static void Measure(TrailSnowModel m, bool continuity, bool morningCheck, bool openSeason, float dtHours, bool daylight = true,
            bool seasonEnds = false, bool lateOpen = false)
        {
            RunSnowState before = m.State;
            Measure(m, continuity);
            // A trail without a natural read (new, or loaded: the natural snow is not saved) keeps its state and waits for the first
            // read, at most UnknownWaitHours: its share reads 0 m, which would close a loaded open trail
            if (!m.NaturalKnown && m.UnknownHours < UnknownWaitHours)
            {
                m.UnknownHours += dtHours > 0f ? dtHours : 0f;
                m.State = before;
                return;
            }
            float held = m.HoldAtFirstRead && m.NaturalKnown ? OpenHoldHours : m.OpenHeldHours;
            m.HoldAtFirstRead &= !m.NaturalKnown;
            m.State = GatedState(before, m.OpenShare, ref held, dtHours, morningCheck, openSeason, daylight, seasonEnds, lateOpen);
            m.OpenHeldHours = held;
        }

        /// <summary>A trail's first look, before its first pass (a new trail drawn while the game is paused, a ribbon built before the
        /// snow system's next pass): the natural read lands (settled from its first read, RunSnowRules.SettleStepByM), then the gated
        /// state with no time and no morning check, and the open factor is published. NaN entries keep their segment unread; a null read
        /// changes only the state rule's inputs. So a trail drawn in July shows July's snow, one drawn in January January's.</summary>
        public static void FirstLook(TrailSnowModel m, float[] natural, uint snapshotFrame, bool continuity, bool openSeason)
        {
            if (m == null)
                return;
            bool landed = false;
            for (int i = 0; natural != null && i < m.Count && i < natural.Length; i++)
            {
                if (float.IsNaN(natural[i]))
                    continue;
                float raw = math.max(0f, natural[i]);
                m.Natural[i] = RunSnowRules.SettleStepByM(float.NaN, float.NaN, raw, 1f);
                m.RawNatural[i] = raw;
                landed = true;
            }
            if (landed)
            {
                if (!m.NaturalKnown)
                    m.MadeShows = false;   // only a guess until now: the first read decides alone
                m.NaturalKnown = true;
                m.NaturalFrame = snapshotFrame;
            }
            for (int i = 0; i < m.Count; i++)
                m.Flags[i] = m.Depth(i) >= BareDepthM ? m.Flags[i] & ~SegBare : m.Flags[i] | SegBare;
            m.MadeShows = MadeShowsNext(m);
            Measure(m, continuity, false, openSeason, 0f);
            Publish(m);
            m.LookVersion++;
        }

        /// <summary>Dev only (the test bridge's summer op, never a player path): the trail's snow gone at once, as the game's "Remove snow"
        /// leaves the snow map. Made pack, natural snow (settled and as fallen), wear and ice zeroed, the guns stopped, every segment bare,
        /// the state Closed and the open factor published (0). Without it the made pack (150-190 cm) kept a trail open in July after the op.
        /// The clear counts as a natural read of 0 at <paramref name="frame"/> (NaturalKnown, NaturalFrame), and the system ignores every
        /// snapshot from that frame or before (ReadAfterClear): the snow map's last readback still holds the winter snow until the next one.
        /// Returns the deepest segment before the clear (m). The patrol keeps it closed: out of the open season a closed trail never opens
        /// (GatedState).</summary>
        public static float ClearSnow(TrailSnowModel m, uint frame)
        {
            if (m == null)
                return 0f;
            m.NaturalKnown = true;
            m.NaturalFrame = frame;
            float deepest = 0f;
            for (int i = 0; i < m.Count; i++)
            {
                deepest = math.max(deepest, m.Depth(i));
                m.Made[i] = 0f;
                m.Natural[i] = 0f;
                m.RawNatural[i] = 0f;
                m.Wear[i] = 0f;
                m.IceFrame[i] = 0;
                m.Aux[i] = 0;
                m.Gun[i] = RunSnowRules.PackGun.Stopped;
                m.Flags[i] = (m.Flags[i] & ~(SegMaking | SegThawed | SegIcy)) | SegBare;
            }
            m.TrailGun = RunSnowRules.PackGun.Stopped;
            m.OpenHeldHours = 0f;
            m.MakingAreaM2 = 0f;
            m.MadeShows = false;
            m.State = RunSnowState.Closed;
            Measure(m, true);
            m.State = RunSnowState.Closed;
            Publish(m);
            m.LookVersion++;
            return deepest;
        }

        /// <summary>Whether a snapshot of <paramref name="snapFrame"/> may feed the trails after a ClearSnow at <paramref name="clearedAt"/>
        /// (0 = never cleared this load): only one taken after the clear (wrap-safe), so a readback of the snow before "Remove snow" does
        /// not lay it back.</summary>
        public static bool ReadAfterClear(uint snapFrame, uint clearedAt) => clearedAt == 0 || (int)(snapFrame - clearedAt) > 0;

        /// <summary>The trail's open share and state from the segments (see the header). Sets Share (the area share the label reads),
        /// OpenShare (with the continuity walk), WorstBand, State, MeanDepthM, IcyShare and BareShare.</summary>
        public static void Measure(TrailSnowModel m, bool continuity)
        {
            double foot = 0, open = 0, keep = 0, depthW = 0, icy = 0, bare = 0;
            var footB = new double[RunSnowRules.ContinuityBands];
            var skiB = new double[RunSnowRules.ContinuityBands];
            // the trail's bars: open on 20 in, keep on 6 in (RunSnowRules.TrailOpenBarM / TrailKeepBarM)
            float openBar = m.OpenBarM, keepBar = m.KeepBarM;
            var depthB = new double[RunSnowRules.ContinuityBands];
            for (int i = 0; i < m.Count; i++)
            {
                double w = m.AreaM2[i] / TexelAreaM2;
                float d = m.Depth(i);
                foot += w;
                depthW += w * d;   // the mean shown: the same depth the bars read
                depthB[m.Band[i]] += w * d;
                if (d >= openBar)
                    open += w;
                if (d >= keepBar)
                {
                    keep += w;
                    skiB[m.Band[i]] += w;
                }
                footB[m.Band[i]] += w;
                if ((m.Flags[i] & SegIcy) != 0)
                    icy += w;
                if ((m.Flags[i] & SegBare) != 0)
                    bare += w;
            }
            if (!(foot > 0))
            {
                m.Share = m.OpenShare = 0f;
                m.WorstBand = float.NaN;
                m.State = RunSnowRules.NextState(m.State, 0f);
                return;
            }
            float area = RunSnowRules.MeasuredShare(m.State, (float)(open / foot), (float)(keep / foot));
            float worst = continuity ? RunSnowRules.WorstBandShare(footB, skiB, 0, out m.WorstIsBottom) : float.NaN;
            if (!continuity)
                m.WorstIsBottom = false;
            m.Share = area;
            m.WorstBand = worst;
            m.OpenShare = RunSnowRules.OpenShare(area, worst);
            m.State = RunSnowRules.NextState(m.State, m.OpenShare);
            m.MeanDepthM = (float)(depthW / foot);
            double thin = double.MaxValue;
            for (int b = 0; b < RunSnowRules.ContinuityBands; b++)
                if (footB[b] > 0)
                    thin = Math.Min(thin, depthB[b] / footB[b]);
            m.ThinBandDepthM = thin < double.MaxValue ? (float)thin : m.MeanDepthM;
            m.IcyShare = (float)(icy / foot);
            m.BareShare = (float)(bare / foot);
        }

        /// <summary>A trail that opens after the morning check stays open for the day: its snow, melted by the air of each hour ahead
        /// (TrailSnowEnv.AirAheadC, the pack by PackThawM with the sun, the natural snow as fallen by the game's law, then settled, nothing new
        /// falling), still holds the keep bar at DayEndHour. So no trail opens at 11:00 and closes in the warm afternoon. False without the hours ahead.</summary>
        public static bool LastsTheDay(TrailSnowModel m, in TrailSnowEnv e, in RunSnowRules.PackParams p, bool continuity)
        {
            if (e.AirAheadC == null || e.AirAhead <= 0)
                return false;
            double foot = 0, keep = 0;
            var footB = new double[RunSnowRules.ContinuityBands];
            var skiB = new double[RunSnowRules.ContinuityBands];
            float keepBar = m.KeepBarM;
            for (int i = 0; i < m.Count; i++)
            {
                float made = m.Made[i] > 0f ? m.Made[i] : 0f, raw = m.RawNatural[i] > 0f ? m.RawNatural[i] : 0f;   // NaN reads 0
                float warmer = AirAt(m, i, e) - e.AirAtBaseC;
                for (int h = 0; h < e.AirAhead && h < e.AirAheadC.Length; h++)
                {
                    float air = e.AirAheadC[h] + warmer;
                    made -= PackThawM(made, air + SunWarmC * m.Sun[i], p.FreezingC, 1f);
                    raw -= RunSnowRules.PackMeltM(p, raw, air, 1f);
                }
                double w = m.AreaM2[i];
                foot += w;
                footB[m.Band[i]] += w;
                if (math.max(made, RunSnowRules.SettledEquilibriumM(raw)) >= keepBar)
                {
                    keep += w;
                    skiB[m.Band[i]] += w;
                }
            }
            if (!(foot > 0))
                return false;
            float worst = continuity ? RunSnowRules.WorstBandShare(footB, skiB, 0, out _) : float.NaN;
            return RunSnowRules.NextState(RunSnowState.Open, RunSnowRules.OpenShare((float)(keep / foot), worst)) == RunSnowState.Open;
        }

        /// <summary>A key of what the ribbon draws: per segment the depth in 5 cm steps (up to 1.2 m) and the icy and bare bits, hashed.</summary>
        public static int LookKey(TrailSnowModel m)
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < m.Count; i++)
                {
                    int q = (int)math.min(24f, m.Depth(i) / 0.05f);
                    h = h * 31 + (q | ((m.Flags[i] & (SegIcy | SegBare)) << 8));
                }
                // the first natural read ends the ribbon's provisional depth (TrailRibbonRules.ProvisionalDepthM)
                return ((h * 31 + MeltStep(m)) * 2 + (m.NaturalKnown ? 1 : 0)) * 2 + (m.MadeShows ? 1 : 0);
            }
        }

        /// <summary>True when a segment holds made snow (BareDepthM or more) while the game's own snow there is gone (under BareDepthM; once
        /// true, until it is MadeShowsOffM deep, so a dusting does not flip the look). A trail no groomer has worked shows the game's snow
        /// (TrailRibbonRules.NaturalLookOf): with only a pump house it would stand green, open and skied on in a thaw. So it draws its
        /// own snow while this holds. Before the first natural read (a load) an open trail with made snow draws it: its natural snow is not
        /// known yet, and an open trail must not stand green in a paused thaw.</summary>
        public static bool MadeShowsNext(TrailSnowModel m)
        {
            if (m == null || (!m.NaturalKnown && m.State != RunSnowState.Open))
                return false;
            float under = !m.NaturalKnown ? float.PositiveInfinity : m.MadeShows ? MadeShowsOffM : BareDepthM;
            for (int i = 0; i < m.Count; i++)
                if (m.Made[i] >= BareDepthM && !(m.Natural[i] >= under))
                    return true;
            return false;
        }

        // ---- the season rules (TrailSnowEnv.Seasons)
        //
        // Spring must not be a one-night switch (deep winter at 10:18, all green at 07:30 the next morning, runs closed in the dark), and
        // the season must not open on thin made snow and close runs again the same morning. The game's loose-snow law (at least 0.333 m
        // per game hour at ANY air above freezing) would melt a 2 m base in 6 warm hours, and an open state that follows every pass flips
        // at any hour. The rules:
        // - The pack thaws by degree hours (PackThawM): PackThawPerDegreeHourM per C above freezing per game hour, the sun's SunWarmC on a
        //   sunny aspect in the day window. A 2 m base at +4 C lasts about two game days (two months of the compressed year); a south pitch
        //   and the low end go first, so the runs close one by one over days.
        // - The groomer packs the natural snow on a groomed trail into that pack (GroomedPackM, up to the gun stop depth): groomed snow
        //   lasts like made snow, loose natural snow beside the trail melts by the game's law first.
        // - The patrol decides once a day (GatedState): at the morning check (MorningCheckHour, before the lifts open) a trail opens when
        //   it has held the open bar OpenHoldHours, and closes when it is under the keep bar; between checks only a trail whose snow is
        //   gone (open share under HardCloseShare) closes, and only in daylight: in the dark the next morning check closes it.
        //   A trail opens only in the open season (from OpenMonthsBeforeWinter before the climate winter). So a trail does not open at 01:51 and close at 11:08.
        // - One game day is a month, so snow from 03:00 must not wait for the next check: a closed trail that has held the bar opens at each
        //   full hour up to OpenLastHour too (CrossedOpenCheck), when its snow lasts the day (LastsTheDay).
        // - The guns run only where it does not rain (Raining, the air above freezing) and, in the day window, only at or below freezing
        //   plus DayGunMarginC: snowmaking is night work, not a midday plume at +3 C in the sun or in rain.

        /// <summary>Meters of pack per C above freezing per game hour (the pack's degree-hour factor). One game day is one month (12 days a
        /// year, ClimateSystem asserts it), so April is 24 game hours. On the Corwen year a 2.0 m base then thins from mid-April on the low
        /// sunny pitches, the low trails close in the May afternoon and the high shady ones at the June check (0.0104 closed them all
        /// within a few May hours). 2.0 m / (67 h x 4 C).</summary>
        public const float PackThawPerDegreeHourM = 0.0075f;
        /// <summary>The patrol's morning check (game hour): before SkiLiftDayRules.IntakeStartHour (07:30) and the lifts (08:00).</summary>
        public const double MorningCheckHour = 7.0;
        /// <summary>The last full game hour at which a closed trail may open. Later snow waits for the next morning check.</summary>
        public const double OpenLastHour = 12.0;
        /// <summary>LastsTheDay looks ahead to this hour: after dark no trail closes before the next morning check anyway.</summary>
        public const double DayEndHour = 20.0;
        /// <summary>A closed trail opens at a morning check only after holding the open bar this many game hours (OpenHeldHours): the
        /// guns of an October night (from dusk) lay the bar by about midnight, so it opens at the November check.</summary>
        public const float OpenHoldHours = 6f;
        /// <summary>With the season rules the guns build at this share of the 1.0.x ramp (RunSnowRules.PackBuildPerHourM): about 0.12 m a game
        /// hour at full chill, so one cold game night (a month of nights) lays the 1-2 m opening base. The 1.0.x ramp made 2 m in two hours
        /// of an October evening; a real gun lays 0.3-0.6 m a night on its trail.</summary>
        public const float SeasonBuildScale = 0.08f;
        /// <summary>A new or loaded trail holds its state this long for its first natural read, then the share decides on what it has.</summary>
        public const float UnknownWaitHours = 1f;
        /// <summary>Under this open share an open trail closes at once (no grass run waits for the morning).</summary>
        public const float HardCloseShare = 0.20f;
        /// <summary>In the day window the guns run only at or below freezing plus this (C).</summary>
        public const float DayGunMarginC = 0f;

        /// <summary>Meters a pack of <paramref name="depthM"/> thaws in <paramref name="dtHours"/> at <paramref name="surfaceC"/> (the air
        /// plus the sun term): PackThawPerDegreeHourM x (surface - freezing) x hours, at most the depth. 0 at or below freezing and for NaN.</summary>
        public static float PackThawM(float depthM, float surfaceC, float freezingC, float dtHours)
        {
            float above = surfaceC - freezingC;
            if (!(depthM > 0f) || !(above > 0f) || !(dtHours > 0f))
                return 0f;
            return math.min(depthM, PackThawPerDegreeHourM * above * dtHours);
        }

        /// <summary>The pack after a grooming pass: the larger of the pack and the groomed natural snow (settled), never above
        /// <paramref name="stopDepthM"/> (the gun stop depth) unless the pack already was. NaN and negatives read 0.</summary>
        public static float GroomedPackM(float madeM, float naturalM, float stopDepthM)
        {
            float made = madeM > 0f ? madeM : 0f;
            float nat = naturalM > 0f ? math.min(naturalM, stopDepthM > 0f ? stopDepthM : 0f) : 0f;
            return math.max(made, nat);
        }

        /// <summary>The guns may make snow in this weather (with the season rules): no rain where the air is above freezing, and in the day
        /// window only at or below freezing plus DayGunMarginC (the gun threshold, freezing plus the margin, still applies on top).</summary>
        public static bool GunWeatherOk(float airC, float freezingC, bool day, bool raining)
        {
            if (raining && airC > freezingC)
                return false;
            return !day || airC <= freezingC + DayGunMarginC;
        }

        /// <summary>The trail's state with the patrol's daily decision. <paramref name="previous"/> the state before this pass,
        /// <paramref name="openShare"/> the measured share (RunSnowRules.NextState reads it), <paramref name="heldHours"/> the hours a closed
        /// trail has held the open bar (in and out). Unknown (no state yet): the share decides at once, but never open out of the open
        /// season. Closed: opens only at a morning check or a later opening hour (<paramref name="lateOpen"/>: CrossedOpenCheck and LastsTheDay), in the
        /// open season, after OpenHoldHours at the bar. Open: closes at a morning check
        /// under the keep bar, or under HardCloseShare at once in <paramref name="daylight"/> (in the dark it waits for the check).
        /// <paramref name="seasonEnds"/> (SeasonEnds, the player's own season): closes at once, whatever snow lies.</summary>
        public static RunSnowState GatedState(RunSnowState previous, float openShare, ref float heldHours, float dtHours, bool morningCheck,
            bool openSeason, bool daylight = true, bool seasonEnds = false, bool lateOpen = false)
        {
            RunSnowState raw = RunSnowRules.NextState(previous, openShare);
            float dt = dtHours > 0f ? dtHours : 0f;
            switch (previous)
            {
                case RunSnowState.Closed:
                    heldHours = raw == RunSnowState.Open ? heldHours + dt : 0f;
                    return raw == RunSnowState.Open && (morningCheck || lateOpen) && openSeason && heldHours >= OpenHoldHours - 1e-3f
                        ? RunSnowState.Open : RunSnowState.Closed;
                case RunSnowState.Open:
                    heldHours = 0f;
                    if (seasonEnds)
                        return RunSnowState.Closed;
                    if (raw == RunSnowState.Closed && (morningCheck || (daylight && !(openShare >= HardCloseShare))))
                        return RunSnowState.Closed;
                    return RunSnowState.Open;
                default:
                    heldHours = 0f;
                    return raw == RunSnowState.Open && !openSeason ? RunSnowState.Closed : raw;
            }
        }

        /// <summary>This pass crossed the morning check: the hour went from before MorningCheckHour to at or after it (the day may roll
        /// between). A first pass (NaN before) or a jump of more than a day reads no check.</summary>
        public static bool CrossedMorningCheck(double hourBefore, double hourNow, float dtHours)
        {
            if (double.IsNaN(hourBefore) || double.IsNaN(hourNow) || !(dtHours >= 0f) || dtHours >= 24f)
                return false;
            if (hourNow >= hourBefore)
                return hourBefore < MorningCheckHour && hourNow >= MorningCheckHour;
            return hourBefore < MorningCheckHour || hourNow >= MorningCheckHour;   // the day rolled at midnight
        }

        /// <summary>This pass crossed a full hour from MorningCheckHour to OpenLastHour, and it still is that hour's: a pass that lands at 13:00
        /// or later opens nothing. No check on a first pass (NaN before) or after a jump of a day.</summary>
        public static bool CrossedOpenCheck(double hourBefore, double hourNow, float dtHours)
        {
            if (double.IsNaN(hourBefore) || !(dtHours >= 0f) || dtHours >= 24f || !(hourNow >= MorningCheckHour && hourNow < OpenLastHour + 1.0))
                return false;
            return hourNow < hourBefore || hourBefore < Math.Floor(hourNow);   // the day rolled at midnight, or a full hour lies between
        }

        /// <summary>CrossedMorningCheck for a source that is read less often than once a pass (a bowl, a 1.0.x run): a gap of a day or more
        /// (<paramref name="hours"/>) holds a check too.</summary>
        public static bool PassedMorningCheck(double hourBefore, double hourNow, double hours) =>
            !double.IsNaN(hourBefore) && !double.IsNaN(hourNow) && (hours >= 24.0 || CrossedMorningCheck(hourBefore, hourNow, (float)hours));

        /// <summary>The player's own season ends for an open trail: the date is outside its months (<paramref name="over"/>,
        /// SeasonWindowRules.Over) and it is between midnight and the morning check, so from the first minute of the first day after the
        /// season. New months that join by day close at the next midnight, never under the skiers.</summary>
        public static bool SeasonEnds(bool over, bool morningCheck, double hour) => over && (morningCheck || hour < MorningCheckHour);

        /// <summary>The trail's warmth is smoothed over this many game hours: a sunny spring day frays the edges, a night frost does not
        /// grow them back (snow does not come back by itself; only snow on the ground, the guns or a snowfall do, through the depth).</summary>
        public const float WarmthTauHours = 12f;
        /// <summary>The melt look is full at this much smoothed warmth (C above freezing) ...</summary>
        public const float MeltWarmFullC = 3f;
        /// <summary>... on a pack this thin or thinner (m: the trail's thinnest arc band, MeltDepthOf), and none on a pack MeltDeepM deep:
        /// a warm day on the full 2.0 m base shows no melt, a spring pack of half a meter shows it all, and the April afternoons on a
        /// low sunny band already fray the edges.</summary>
        public const float MeltThinM = 0.5f, MeltDeepM = 1.8f;

        /// <summary>The depth the melt look reads: the thinnest arc band's mean (the low end goes first, and the whole ribbon frays with it),
        /// never more than the mean. 0 without a model.</summary>
        public static float MeltDepthOf(TrailSnowModel m) =>
            m == null ? 0f : float.IsNaN(m.ThinBandDepthM) ? m.MeanDepthM : math.min(m.MeanDepthM, m.ThinBandDepthM);
        /// <summary>The melt look moves in this many steps (each one ribbon rebuild).</summary>
        public const int MeltSteps = 4;

        /// <summary>The smoothed warmth after <paramref name="dtHours"/> at <paramref name="nowC"/> (C above freezing). The first pass of a
        /// load (NaN) takes the air at once.</summary>
        public static float NextWarmth(float warmth, float nowC, float dtHours)
        {
            float now = math.max(0f, nowC);
            if (float.IsNaN(warmth) || float.IsInfinity(warmth))
                return now;
            if (!(dtHours > 0f))
                return warmth;
            return warmth + (now - warmth) * (1f - math.exp(-dtHours / WarmthTauHours));
        }

        /// <summary>The melt look 0..1 of a smoothed warmth and a mean depth: warm share x thin share.</summary>
        public static float MeltOf(float warmthC, float meanDepthM)
        {
            if (!(warmthC > 0f))
                return 0f;
            float thin = math.saturate((MeltDeepM - math.max(0f, meanDepthM)) / (MeltDeepM - MeltThinM));
            return math.saturate(warmthC / MeltWarmFullC) * math.max(thin, MeltEdgeFloor);
        }

        /// <summary>The melt look of a deep pack in a thaw: a warm spring day frays the edges and grays the snow of any base,
        /// not only a thin one (166-259 cm in April drew razor edges until the May closures). The share of the full melt look a pack
        /// MeltDeepM or deeper takes at full warmth.</summary>
        public const float MeltEdgeFloor = 0.4f;

        /// <summary>A cat track serves the pistes: out of the open season, with no piste of its ski area open, it closes at the patrol's
        /// morning check (before the lifts open: no "closed: thin snow" event). A summit cat track at a cold height kept its snow, so it
        /// stayed open and white into June and July while the pistes it serves were bare.</summary>
        public static bool CatTrackCloses(bool catTrack, bool morningCheck, bool openSeason, bool noPisteOpen) =>
            catTrack && morningCheck && !openSeason && noPisteOpen;

        /// <summary>The melt step of a trail (0..MeltSteps; 0 without a model).</summary>
        public static int MeltStep(TrailSnowModel m) =>
            m == null ? 0 : (int)math.round(MeltOf(m.Warmth, MeltDepthOf(m)) * MeltSteps);

        /// <summary>The melt a trail's ribbon draws (its step's share).</summary>
        public static float MeltStepped(TrailSnowModel m) => MeltStep(m) / (float)MeltSteps;

        /// <summary>The published multiplier with the 1.0.x dead band (RunSnowRules.Republish). True when it changed.</summary>
        public static bool Publish(TrailSnowModel m)
        {
            float now = RunSnowRules.OpenFactor(m.State, m.OpenShare);   // one truth: 0 unless Open (the gated state)
            if (!RunSnowRules.Republish(m.Published, now))
                return false;
            m.Published = now;
            return true;
        }

        // ---- the bill

        /// <summary>The trail's monthly upkeep by feature, the 1.0.x rules on the segment areas (sum of segment area x rate): a piste
        /// through PisteUpkeep (snowmaking on the area its guns make snow on now, grooming and lights on the cold area in the gun season,
        /// the grooming step scaled by the plan), a cat track through TrackUpkeep (its plan area while its guns can run and are on, the
        /// making share of it). Natural and unknown: zero. Grooming follows the part really groomed (GroomShare) and snowmaking the part
        /// really fed (MakingAreaM2 holds GunShare). Once the shed and the pump house are needed, they carry most of both; a cat track is
        /// groomed without a shed and pays its grooming in full.</summary>
        public static RunUpkeep Upkeep(TrailSnowModel m, bool gunSeason)
        {
            RunFeatures f = m.Features;
            if (!f.Known || !f.Groomed || !gunSeason)
                return default;
            float plan = m.PlanAreaM2;
            if (f.IsCatTrack)
            {
                bool canRun = gunSeason && m.ColdAreaM2 > 0f;
                float share = plan > 0f ? m.MakingAreaM2 / plan : 0f;
                RunUpkeep t = SkiRunUpkeepRates.TrackUpkeep(f, plan, canRun, f.Snowmaking, share);
                return Scale(t, GroomBillFactor(PlanOf(m.TrailFlags)), 1f, SnowRate(m));
            }
            float making = math.min(m.MakingAreaM2, plan) / 10000f;
            float cold = math.min(m.ColdAreaM2, plan) / 10000f;
            float snowHa = f.Snowmaking ? making * SnowmakingBilledShare : cold;
            RunUpkeep u = SkiRunUpkeepRates.PisteUpkeep(f, snowHa, cold);
            float groomed = m.GroomShare > 0f ? math.min(m.GroomShare, 1f) : 0f;   // NaN bills nothing (math.saturate makes it 1)
            return Scale(u, GroomBillFactor(PlanOf(m.TrailFlags)) * groomed, SnowRate(m), SnowRate(m));
        }

        /// <summary>The part of the charge per hectare the trail still pays.</summary>
        private static float SnowRate(TrailSnowModel m) => m.BilledAtBuildings ? OperationsPrices.PerHaShare : 1f;

        /// <summary><paramref name="groomed"/> scales the groomed hectares, the two rates only the money.</summary>
        private static RunUpkeep Scale(RunUpkeep u, float groomed, float groomRate, float snowRate)
        {
            u.GroomedHa *= groomed;
            u.Grooming *= groomed * groomRate;
            u.Snowmaking *= snowRate;
            return u;
        }

        /// <summary>Whether the trail's natural snow is measured now: a grid read this load from a snapshot at most MaxSnapshotAgeFrames
        /// old (uint arithmetic, wrap-safe), the age cap a 1.0.x run's carried-over measurement has (RefreshRunSnow). Else the hub row reads
        /// Estimated and Step melts the last natural snow at the air.</summary>
        public static bool NaturalFresh(TrailSnowModel m, uint frame) =>
            m.NaturalKnown && frame - m.NaturalFrame <= RunSnowRules.MaxSnapshotAgeFrames;

        /// <summary>The 1.0.x RunSnow view of a trail for GetRunSnow's readers (score, stats, groomers, hub).</summary>
        public static RunSnow ToRunSnow(TrailSnowModel m, bool measured)
        {
            RunFeatures f = m.Features;
            return new RunSnow
            {
                Kind = (f.Known ? f : RunFeatures.Of(RunBase.Piste, false, false, false)).SnowKind,   // an unknown kind reads as a natural piste
                Source = measured ? RunSnowSource.Measured : RunSnowSource.Estimated,
                State = m.State == RunSnowState.Unknown ? RunSnowState.Closed : m.State,
                Share = m.Share,
                // the gated state's open factor: a closed trail reads 0 whatever its snow (the score, tickets and hub read this)
                Multiplier = float.IsNaN(m.Published) || (m.State == RunSnowState.Open) != (m.Published > 0f)
                    ? RunSnowRules.OpenFactor(m.State, m.OpenShare) : m.Published,
                MeanDepthM = m.MeanDepthM,
                FootprintTexels = m.PlanAreaM2 / TexelAreaM2,
                BottomY = m.BottomY,
                TopY = m.TopY,
                OpenShare = m.OpenShare,
                WorstBand = m.WorstBand,
                WorstIsBottom = m.WorstIsBottom,
                Gap = RunSnowRules.Gap(m.Share, m.OpenShare, m.WorstIsBottom),
            };
        }

        /// <summary>Whether any segment's guns made snow in the last pass (plumes, the hub's gun line).</summary>
        public static bool AnyMaking(TrailSnowModel m) => m.MakingAreaM2 > 0f;

        /// <summary>The guns rest because the snow is deep enough: the air at some segment is cold enough for them, and no segment is short
        /// of the stop depth. False while one still wants snow: then the weather holds them (GunWeatherOk: rain, a mild day), or it lies too low
        /// on the mountain (WarmShort). Both read as too warm.</summary>
        public static bool GunsFilled(TrailSnowModel m)
        {
            if (!(m.ColdAreaM2 > 0f) || m.WarmShort)
                return false;
            for (int i = 0; i < m.Count; i++)
                if (m.Gun[i] == RunSnowRules.PackGun.Running)
                    return false;
            return true;
        }

        /// <summary>A gun makes snow only for the trail it stands beside: past this beyond the trail's half width (guns stand
        /// TrailPropRules.EdgeOutsideM outside the wall; the slack covers the half segment past the end centers), it is not its gun.</summary>
        public const float GunReachM = 10f;

        /// <summary>The segment a gun at <paramref name="xz"/> makes snow for: the nearest on the polyline of the segment centers, or -1
        /// when the gun stands farther than the half width there plus GunReachM from it (a gun of another trail's corridor, or one left
        /// behind by an edit).</summary>
        public static int GunSegment(TrailSnowModel m, float2 xz)
        {
            if (m == null || m.Count == 0 || m.Pos == null)
                return -1;
            int best = 0;
            float bd = float.MaxValue, line = math.distance(m.Pos[0], xz);
            for (int i = 0; i < m.Count; i++)
            {
                float d = math.distancesq(m.Pos[i], xz);
                if (d < bd)
                {
                    bd = d;
                    best = i;
                }
                if (i + 1 < m.Count)
                {
                    float2 a = m.Pos[i], ab = m.Pos[i + 1] - a;
                    float l2 = math.lengthsq(ab);
                    float t = l2 > 1e-9f ? math.saturate(math.dot(xz - a, ab) / l2) : 0f;
                    line = math.min(line, math.distance(a + ab * t, xz));
                }
            }
            float half = m.WidthM != null && best < m.WidthM.Length ? 0.5f * m.WidthM[best] : 0f;
            return line <= half + GunReachM ? best : -1;
        }
    }
}
