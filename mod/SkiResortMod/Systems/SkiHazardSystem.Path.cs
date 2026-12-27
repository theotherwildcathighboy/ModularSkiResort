// The slide's path in the game (rules: SlidePathRules.cs). One path for everything: Aimed computes it when a slide is about to run and
// the memo it returns feeds the buildings, the lifts, the roads, the tracks, the skiers it catches, the closed trails and the saved
// record; PathLook walks the saved record again for the drawn slide and the cloud. Main thread, no wait for the terrain, nothing per frame.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        /// <summary>A trail other than the slide's own that the debris reaches: the span along its spine.</summary>
        private struct CrossedTrail
        {
            public Entity Trail;
            public int FromCm, ToCm;
        }

        private struct LookMemo
        {
            public SkiTrailSlide Slide;
            public byte Kind;
            public int Version, TerrainKey;
            public SlideLook Look;
        }

        private readonly Dictionary<Entity, LookMemo> m_Looks = new Dictionary<Entity, LookMemo>();
        private readonly List<SkiTrailSlide> m_SlideBook = new List<SkiTrailSlide>();   // the live slides, for a trail an edit made (AdoptSlide)

        private void ResetPaths()
        {
            m_Looks.Clear();
            m_MapLooks.Clear();
            m_SlideBook.Clear();
        }

        /// <summary>The size of a slide on <paramref name="trail"/>: rolled from the danger, the snow load and saved facts, at most what the
        /// slope carries (AvalancheSizeRules). <paramref name="hour"/> 0 = a morning slide.</summary>
        private byte RolledSize(Entity trail, in TrailMemo m, int dayKey, int hour) => (byte)math.min((int)
            AvalancheSizeRules.Roll(m.H, SlopeLoadRules.SizeLoad(m.LoadM), AvalancheSizeRules.Dice(m.TopXCm, m.TopZCm, dayKey, hour)), (int)MaxSizeOn(trail, m));

        /// <summary>The largest size the slope below the trail's start zone carries (0: no slide can run there).</summary>
        private byte MaxSizeOn(Entity trail, TrailMemo m)
        {
            Func<float2, float> h = m_Trails.HeightFunc(waitForPending: false);
            float2[] path = h == null || !m.HasRelease ? null
                : SlidePathRules.Path(h, SlidePathRules.UpperEnd(h, m.Release, m.ZoneEnd), AvalancheSizeRules.PathM(AvalancheSizeRules.Max));
            if (path == null)
                return 0;
            float[] arc = TrailRules.Arc(path);
            float top = h(path[0]);
            return AvalancheSizeRules.MaxSize(arc[arc.Length - 1], at => top - h(TrailRules.PointAt(path, arc, at)));
        }

        /// <summary>The memo of <paramref name="trail"/> aimed for one slide of <paramref name="size"/>: Path, Runout, HalfWidthM, the
        /// debris span, Crossed, Slide and Snow. Runout stays null when no slide can run there (no start zone, no height data, too short).</summary>
        private TrailMemo Aimed(Entity trail, TrailMemo m, byte size) => AimNow(trail, m, size, AvalancheSizeRules.PathM(size), true);

        private TrailMemo AimedTo(Entity trail, TrailMemo m, byte size, float maxM) => AimNow(trail, m, size, maxM, false);

        private TrailMemo AimNow(Entity trail, in TrailMemo m, byte size, float maxM, bool snow)
        {
            var aim = new Aim { Trail = trail, M = m, Size = size, MaxM = maxM, Snow = snow, H = m_Trails.HeightFunc(waitForPending: false) };
            SlicedCount.All(AimSteps(aim));
            return aim.M;
        }

        /// <summary>The snow of an aimed slide, from its record as the look takes it: what is hit is what is drawn. Needs Path, Runout,
        /// HalfWidthM and Slide.</summary>
        private SlideSnow SnowOf(in TrailMemo m)
        {
            SlideSnow.Work work = SnowWork(m, m_Trails.HeightFunc(waitForPending: false));
            while (work.Step())
            {
            }
            return work.Snow;
        }

        private static SlideSnow.Work SnowWork(in TrailMemo m, Func<float2, float> h) =>
            new SlideSnow.Work(h, SlidePathRules.Saved(h, m.Slide.Release, m.Slide.LengthM) ?? m.Path, m.Slide.Release, m.Slide.HalfWidthM, m.Slide.m_Size, m.Runout, m.HalfWidthM);

        /// <summary>One slide to aim. M is the memo, before and after.</summary>
        private sealed class Aim
        {
            public Entity Trail;
            public TrailMemo M;
            public byte Size;
            public float MaxM;
            public bool Snow;                // with the snow that it hits with
            public Func<float2, float> H;    // the terrain; for work over several frames one that reads the heights of the frame
        }

        /// <summary>The work of Aimed and AimedTo in parts (SlicedCount).</summary>
        private IEnumerator<CountPart> AimSteps(Aim a)
        {
            a.M.Runout = a.M.Path = null;
            a.M.Crossed = null;
            Func<float2, float> h = a.H;
            TrailShape shape = m_Trails.ShapeOf(a.Trail);
            if (h == null || !a.M.HasRelease || shape == null || shape.Count < 2)
                yield break;
            yield return CountPart.Path;
            float2 release = SlidePathRules.UpperEnd(h, a.M.Release, a.M.ZoneEnd);
            float2[] path = SlidePathRules.Path(h, release, a.MaxM);
            if (path == null)
                yield break;
            float len = SlidePathRules.Length(path);
            TrailRules.DistanceToSpine(shape, release, out float at, out float width);
            float half = SlidePathRules.HalfWidth(AvalancheSizeRules.HalfWidthM(a.Size, len), 0.5f * width);
            a.M.Path = path;
            a.M.Runout = SlidePathRules.Runout(path);
            a.M.HalfWidthM = half + AvalancheSizeRules.MarginM(a.Size);
            a.M.Slide = SkiTrailSlide.New(a.Size, release, len, half);   // SPARE-OK: a new slide
            yield return CountPart.Trails;
            if (!SlidePathRules.Span(shape, path, half, out float fromM, out float toM))
            {
                fromM = math.max(0f, at - 5f);
                toM = at + 5f;
            }
            a.M.DebrisFromCm = (int)math.round(fromM * 100f);
            a.M.DebrisToCm = (int)math.round(toM * 100f);
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();   // the same list until its Version moves, and then a count starts again
            for (int i = 0; i < trails.Count; i++)
            {
                yield return CountPart.Trails;
                TrailSystem.Entry e = trails[i];
                if (e.Entity != a.Trail && SlidePathRules.Span(e.Shape, path, half, out float from, out float to))
                    (a.M.Crossed ?? (a.M.Crossed = new List<CrossedTrail>())).Add(new CrossedTrail
                    {
                        Trail = e.Entity, FromCm = (int)math.round(from * 100f), ToCm = (int)math.round(to * 100f),
                    });
            }
            if (!a.Snow)
                yield break;
            yield return CountPart.Path;
            SlideSnow.Work work = SnowWork(a.M, h);
            do
                yield return CountPart.Snow;
            while (work.Step());
            a.M.Snow = work.Snow;
        }

        /// <summary>The slide's record on the trail it left, and debris with the record on every trail it really crosses: they close too. A
        /// trail that already has debris keeps its own slide's look; its span and its time grow.</summary>
        private void WriteSlide(Entity trail, in TrailMemo m, int until, uint now)
        {
            SkiTrailSlide s = m.Slide.Until(until);
            m_SlideBook.RemoveAll(o => !AvalancheRules.FrameAfter(o.m_UntilFrame, now));
            m_SlideBook.Add(s);
            SetSlide(trail, s);
            if (m.Crossed == null)
                return;
            foreach (CrossedTrail c in m.Crossed)
            {
                if (!EntityManager.Exists(c.Trail) || !EntityManager.TryGetComponent(c.Trail, out SkiTrailHazard hz))
                    continue;   // no hazard state yet (a trail of this very frame): its first pass comes without debris
                bool had = (hz.m_Flags & AvalancheRules.FlagDebris) != 0 && AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, now);
                int from = c.FromCm, to = c.ToCm, end = until;
                if (had)
                {
                    from = math.min(from, hz.m_DebrisFromCm);
                    to = math.max(to, hz.m_DebrisToCm);
                    end = AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, (uint)until) ? hz.m_DebrisUntilFrame : until;
                    if (TryGetSlide(c.Trail, hz.m_DebrisUntilFrame, out SkiTrailSlide own))
                        SetSlide(c.Trail, own.Until(end));
                }
                else
                    SetSlide(c.Trail, s.As(crossed: true));
                EntityManager.SetComponentData(c.Trail, hz.WithDebris(from, to, end));   // perf-sync-ok: per crossed trail of a slide (rare); only the main thread writes this type
                m_SlideFrame[c.Trail] = now;
                m_LookPace[c.Trail] = PaceOf();
                m_Memo.TryGetValue(c.Trail, out TrailMemo cm);
                SetReason(c.Trail, HazardReason.Debris, cm.H, cm.Covered);
                NoteDebrisExpiry(c.Trail, now);
                Mod.Log.Info($"Hazard [event] the avalanche on \"{NameOf(trail)}\" reaches \"{NameOf(c.Trail)}\": debris {from / 100.0:F0}-{to / 100.0:F0} m " +
                             "along it, closed until that is cleared");
            }
        }

        private void SetSlide(Entity trail, in SkiTrailSlide s)
        {
            if (EntityManager.HasComponent<SkiTrailSlide>(trail))
                EntityManager.SetComponentData(trail, s);   // perf-sync-ok: per slide (rare); only the main thread uses this type
            else
                EntityManager.AddComponentData(trail, s);   // perf-sync-ok: once per trail at its first slide (rare)
        }

        /// <summary>The trail's slide record when it belongs to the debris that lies until <paramref name="untilFrame"/>.</summary>
        private bool TryGetSlide(Entity trail, int untilFrame, out SkiTrailSlide s) =>
            EntityManager.TryGetComponent(trail, out s) && s.m_UntilFrame == untilFrame && s.m_LengthCm > 0;   // perf-sync-ok: our own type, no job writes it: nothing to wait for

        /// <summary>A trail an edit made or changed (split, join, reshape, undo) whose debris has no valid record: the live slide of that
        /// until frame that reaches it. Another trail that already draws this slide makes it a crossed one.</summary>
        private void AdoptSlide(Entity trail, in SkiTrailHazard hz)
        {
            if ((hz.m_Flags & AvalancheRules.FlagDebris) == 0 || m_SlideBook.Count == 0 || TryGetSlide(trail, hz.m_DebrisUntilFrame, out _))
                return;
            Func<float2, float> h = m_Trails.HeightFunc(waitForPending: false);
            TrailShape shape = m_Trails.ShapeOf(trail);
            if (h == null || shape == null || shape.Count < 2)
                return;
            foreach (SkiTrailSlide s in m_SlideBook)
            {
                if (s.m_UntilFrame != hz.m_DebrisUntilFrame || !SlidePathRules.Span(shape, SlidePathRules.Saved(h, s.Release, s.LengthM), s.HalfWidthM, out _, out _))
                    continue;
                bool drawn = false;
                foreach (TrailSystem.Entry e in m_Trails.Trails())
                    drawn |= e.Entity != trail && EntityManager.TryGetComponent(e.Entity, out SkiTrailSlide o) && o.Same(s) && !o.Crossed;
                SetSlide(trail, s.As(crossed: drawn));
                return;
            }
        }

        /// <summary>The slide of <paramref name="trail"/>'s debris: its record, or for debris of 1.0.0 to 1.1.3 a size 3 slide from the saved
        /// span (SlidePathRules.Legacy). False without height data.</summary>
        private bool SlideOf(Entity trail, float fromM, float toM, int until, out SkiTrailSlide s)
        {
            if (TryGetSlide(trail, until, out s))
                return true;
            Func<float2, float> h = m_Trails.HeightFunc(waitForPending: false);
            TrailShape shape = m_Trails.ShapeOf(trail);
            if (h == null || shape == null || shape.Count < 2)
                return false;
            SlidePathRules.Legacy(h, shape, fromM, toM, out float2 release, out float lengthM, out float halfM);
            s = SkiTrailSlide.New(AvalancheSizeRules.Legacy, release, lengthM, halfM).Until(until);   // SPARE-OK: the trail has no valid record
            return true;
        }

        /// <summary>The drawn slide of a record: its frame down the slope and the trails whose ribbons draw its bed. Remembered per slide,
        /// trails and terrain. False without height data or a slope (the next read tries again).</summary>
        private bool PathLook(Entity trail, in SkiTrailSlide s, byte kind, out SlideLook look)
        {
            if (IsMapSlide(trail))
                return m_MapLooks.TryGetValue(trail, out look);   // SkiHazardSystem.MapSlide.cs
            int version = m_Trails.Version, terrain = m_Trails.TerrainKey;
            if (m_Looks.TryGetValue(trail, out LookMemo c) && c.Slide.Equals(s) && c.Kind == kind && c.Version == version && c.TerrainKey == terrain)
            {
                look = c.Look;
                return true;
            }
            look = default;
            Func<float2, float> h = m_Trails.HeightFunc(waitForPending: false);
            float2[] path = h != null ? SlidePathRules.Saved(h, s.Release, s.LengthM) : null;
            if (path == null)
                return false;
            float len = SlidePathRules.Length(path);
            look = LookOf(path, s, kind, SlideWidthRules.Sides(h, path, s.HalfWidthM, SlideWidthRules.SeedOf(s.Release)));
            var over = new List<TrailShape>();
            foreach (TrailSystem.Entry e in m_Trails.Trails())
            {
                if (!SlidePathRules.Span(e.Shape, path, s.HalfWidthM, out float fromM, out float toM))
                    continue;
                if (e.Entity == trail)
                {
                    look.TrailFromM = fromM;
                    look.TrailToM = toM;
                }
                if (TrailRibbonRules.NoRibbon(e.Trail.m_Kind))
                    continue;   // a bowl has no ribbon that could draw the bed: the slide's own relief does
                // a trail without this debris (the slide's look only: a controlled release) draws no bed of its own
                if (e.Entity == trail || (kind == AvalancheLookRules.SlideNatural && EntityManager.TryGetComponent(e.Entity, out SkiTrailSlide o) && o.Same(s)))
                    over.Add(e.Shape);
            }
            look.Over = over.ToArray();
            m_Looks[trail] = new LookMemo { Slide = s, Kind = kind, Version = version, TerrainKey = terrain, Look = look };
            List<float> off = SlidePathRules.Angles(h, path, SlidePathRules.GradientM, 10f, HazardSlideRules.RunoutFlatGrade);
            off.Sort();
            Mod.Log.Info(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Hazard [look] \"{0}\": size {1} slide, {2:F0} m down the slope, {3:F0} m wide at most, {4:F0} m lower at its end; {5:F0} degrees off the " +
                "fall line in the median, {6:F0} at most{7}", NameOf(trail), s.m_Size, len, 2f * s.HalfWidthM, h(path[0]) - h(path[path.Length - 1]),
                off.Count > 0 ? off[off.Count / 2] : 0f, off.Count > 0 ? off[off.Count - 1] : 0f, s.Crossed ? " (it came from another trail)" : ""));
            return true;
        }

        /// <summary>The look of a slide on its path with its snow's sides (SlideWidthRules.Sides), without the trails it crosses.</summary>
        private static SlideLook LookOf(float2[] path, in SkiTrailSlide s, byte kind, float2[] sides)
        {
            float len = SlidePathRules.Length(path);
            SlideLook look = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(len), SlidePathRules.AboveM + len, kind);
            look.Shape = SlidePathRules.Frame(path, s.HalfWidthM);
            look.HalfCapM = s.HalfWidthM / AvalancheSlabRules.DepositFan;
            look.Seed = SlideWidthRules.SeedOf(s.Release);
            look.Sides = sides;
            look.Toe = SlideWidthRules.Toe(sides, len, look.Seed);
            look.Crossed = s.Crossed;
            look.SizeClass = kind == AvalancheLookRules.SlideNatural ? s.m_Size : (byte)0;
            return look;
        }

        /// <summary>The cloud's path in 3D: the slide's own path from the crown to the toe, or on to CloudPathM on the same line, every
        /// CloudStepM at terrain height, kept while it runs downhill (small bumps pass). Empty without a slope.</summary>
        private float3[] CloudPath(in SkiTrailSlide s)
        {
            Func<float2, float> h = m_Trails.HeightFunc(waitForPending: false);
            float2[] walk = h != null ? SlidePathRules.Walk(h, s.Release, math.max(s.LengthM, AvalancheCloudRules.CloudPathM)) : null;
            return CloudPath(h, walk, s.LengthM);
        }

        private static float3[] CloudPath(Func<float2, float> h, float2[] walk, float lengthM)
        {
            if (walk == null || h == null)
                return Array.Empty<float3>();
            float[] arc = TrailRules.Arc(walk);
            float to = AvalancheCloudRules.CloudToM(0f, lengthM, arc[arc.Length - 1]);
            int count = math.max(2, (int)math.ceil(to / AvalancheSlabRules.CloudStepM) + 1);
            var y = new float[count];
            var pts = new float2[count];
            for (int i = 0; i < count; i++)
            {
                pts[i] = TrailRules.PointAt(walk, arc, i == count - 1 ? to : i * AvalancheSlabRules.CloudStepM);
                y[i] = h(pts[i]);
            }
            int n = AvalancheCloudRules.KeepWhileDownhill(y, AvalancheCloudRules.ControlRiseToleranceM, AvalancheSlabRules.CloudStepM);
            var path = new float3[n];
            for (int i = 0; i < n; i++)
                path[i] = new float3(pts[i].x, y[i], pts[i].y);
            return path;
        }
    }
}
