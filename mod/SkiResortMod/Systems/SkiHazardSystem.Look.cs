// The slide look's facts (rules: AvalancheLookRules.cs; the drawing: TrailRibbonSystem). Nothing here is saved and nothing
// here changes a rule: no flag, no closure, no building, no lift, no ledger line.
//   The look    TrySlideLook(trail): what the ribbon draws on a trail now.
//               A natural slide: the saved debris span (SkiTrailHazard, while its until frame runs). In motion it shows in stages from
//               the release frame (m_SlideFrame, memory only: after a load a slide shows its final state): first the start zone alone
//               (the crown breaks first), from half the cloud front's run the whole bed, then the pile rises (AvalancheLookRules.Motion).
//               The clock is the simulation's, as the cloud's: paused it stands, at 8x it runs 8 times faster.
//               Cleanup: the pile's share falls to 0 over the last SinkPatrolH game hours before the until frame (SinkNoPatrolH without
//               a patrol building in the area), so the debris shrinks before it goes.
//               Dirt: the look carries "trees stood in the start zone" (the forest anchor, SkiHazardSystem.Forest.cs); the ribbon adds
//               thin snow.
//   Control     the patrol's controlled release, visible. A trail under today's control closure
//               (FlagControlToday for today's day key, its until frame running, no debris) gets one small release: at the pass at
//               06:00 or 07:00 (the day's dice on the trail's top, as the slides roll), only when nobody of ours is on the trail
//               (SkiCarrierSystem.CarriersOn == 0, the slide's own occupancy read; else the next pass tries again until the closure
//               ends). It shows the small look (AvalancheLookRules.SlideControlled) on the start zone and ControlRunMinM..MaxM of
//               runout by the danger, and the cloud on that short path. It lasts as long as the closure: the pile sinks over the
//               last SinkControlledH game hour, the rest goes when the trail reopens. Memory only (m_ControlLook): the first pass of
//               a load inside the window brings the look back without a cloud. Gates: "Mountain hazards" and "Avalanches" on. The
//               city's Natural disasters setting does not gate it (the patrol's work, it harms nothing).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private struct ControlLook
        {
            public float FromM, ToM;
            public uint Frame;        // the release (the motion's clock)
            public int UntilFrame;    // the control closure's end
        }

        private readonly Dictionary<Entity, ControlLook> m_ControlLook = new Dictionary<Entity, ControlLook>();

        // the slide's course across the trail (AvalancheSlabRules.CenterLine) per trail, for one span on one shape and terrain
        private struct CourseMemo
        {
            public float FromM, ToM;
            public int Version, TerrainKey;
            public float[] Center;
            public float CenterFromM;
        }

        private readonly Dictionary<Entity, CourseMemo> m_Course = new Dictionary<Entity, CourseMemo>();
        private const float CourseStepM = 2f, CourseGradientM = 12f, CourseMarginM = 12f;
        private int m_ControlReleases, m_ControlWaits;
        private const float ControlPathStepM = 20f;
        private const int TestMinRunM = 30;   // the test avalanche prefers a trail with at least this much runout
        private const uint SilentFrames = 600u * AvalancheCloudRules.FramesPerSecond;   // a release noted "long ago": its motion is over

        private void ResetLook()
        {
            m_ControlLook.Clear();
            m_Course.Clear();
            m_ControlReleases = m_ControlWaits = 0;
        }

        /// <summary>The slide the ribbon draws on <paramref name="trail"/> now (main thread; false: none). <paramref name="pile"/> is the
        /// pile's shown share (0..1: rising in motion, sinking before the debris is cleared), <paramref name="moving"/> true while the
        /// share changes every frame. The look's Dirty is set for trees in the start zone only (the ribbon adds thin snow).</summary>
        internal static bool TrySlideLook(Entity trail, out SlideLook look, out float pile, out bool moving)
        {
            look = default;
            pile = 0f;
            moving = false;
            SkiHazardSystem s = Current;
            return s != null && Live && trail != Entity.Null && s.EntityManager.Exists(trail) && s.SlideLookOf(trail, ref look, ref pile, ref moving);
        }

        private bool SlideLookOf(Entity trail, ref SlideLook look, ref float pile, ref bool moving)
        {
            uint now = m_Simulation.frameIndex;
            bool known = m_Memo.TryGetValue(trail, out TrailMemo m);
            if (TryGetDebris(trail, out float fromM, out float toM, out int until))
            {
                look = SlideLook.Of(fromM, toM);
                if (!look.Any)
                    return false;
                look.Dirty = known && AvalancheLookRules.Dirty(float.MaxValue, m.Anchor);
                Course(trail, ref look);
                bool patrol = known && m.Gate != Entity.Null && m_GatePatrols.TryGetValue(m.Gate, out List<PatrolCoverageRules.Patrol> pl) && pl.Count > 0;
                pile = AvalancheLookRules.Sink(HoursLeft(until, now), AvalancheLookRules.SinkHours(look.Kind, patrol));
                if (m_SlideFrame.TryGetValue(trail, out uint released))
                    Stage(ref look, ref pile, ref moving, released, now);
                return true;
            }
            if (m_ControlLook.TryGetValue(trail, out ControlLook c) && AvalancheRules.FrameAfter(c.UntilFrame, now) && SkiResortSettings.AvalanchesOn)
            {
                look = SlideLook.Of(c.FromM, c.ToM, AvalancheLookRules.SlideControlled);
                if (!look.Any)
                    return false;
                look.Dirty = known && AvalancheLookRules.Dirty(float.MaxValue, m.Anchor);
                Course(trail, ref look);
                pile = AvalancheLookRules.Sink(HoursLeft(c.UntilFrame, now), AvalancheLookRules.SinkHours(look.Kind, true));
                Stage(ref look, ref pile, ref moving, c.Frame, now);
                return true;
            }
            return false;
        }

        /// <summary>The slide's course down the fall line across the trail (AvalancheSlabRules.CenterLine on the terrain's downhill
        /// direction in the spine frame, sampled every CourseStepM from above the crown to below the toe), remembered per span, shape and
        /// terrain. Without height data the slide stays on the spine (and tries again at the next read).</summary>
        private void Course(Entity trail, ref SlideLook look)
        {
            int version = m_Trails.Version, terrain = m_Trails.TerrainKey;
            if (m_Course.TryGetValue(trail, out CourseMemo c) && c.FromM == look.FromM && c.ToM == look.ToM && c.Version == version && c.TerrainKey == terrain)
            {
                look.Center = c.Center;
                look.CenterFromM = c.CenterFromM;
                look.CenterStepM = c.Center != null ? CourseStepM : 0f;
                return;
            }
            System.Func<float2, float> h = m_Trails.HeightFunc();
            TrailShape shape = m_Trails.ShapeOf(trail);
            if (h == null || shape == null || shape.Count < 2)
                return;
            var f = new SpineFrame(shape);
            float from = math.max(0f, look.CrownM - CourseMarginM), to = math.min(f.LengthM, look.ToM + CourseMarginM);
            int n = math.max(2, (int)math.ceil((to - from) / CourseStepM) + 1);
            var along = new float[n];
            var across = new float[n];
            var room = new float[n];
            float len = look.LengthM;
            for (int i = 0; i < n; i++)
            {
                float s = from + i * CourseStepM;
                float2 t = f.Tangent(s), p = f.Point(s, 0f), e1 = new float2(CourseGradientM, 0f), e2 = new float2(0f, CourseGradientM);
                float2 down = -new float2(h(p + e1) - h(p - e1), h(p + e2) - h(p - e2)) / (2f * CourseGradientM);
                along[i] = math.dot(down, t);
                across[i] = math.dot(down, new float2(t.y, -t.x));
                room[i] = AvalancheSlabRules.Room(f.Half(s), len);
            }
            float[] center = AvalancheSlabRules.CenterLine(along, across, room, CourseStepM);
            m_Course[trail] = new CourseMemo { FromM = look.FromM, ToM = look.ToM, Version = version, TerrainKey = terrain, Center = center, CenterFromM = from };
            look.Center = center;
            look.CenterFromM = from;
            look.CenterStepM = center != null ? CourseStepM : 0f;
            if (center != null)
                Mod.Log.Info(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Hazard [look] \"{0}\": slide {1:F0}-{2:F0} m along the trail, {3:F0} m wide at most, its course across the trail {4:F0} m at the crown, " +
                    "{5:F0} m at the toe (down the fall line; walls at +-{6:F0} m)", NameOf(trail), look.CrownM, look.ToM, 2f * AvalancheSlabRules.DepositHalfCap(len),
                    look.CenterAt(look.CrownM), look.CenterAt(look.ToM), f.Half(look.ToM)));
        }

        /// <summary>The controlled release's end (m along the spine): ControlRun past the start zone, never past the trail's end.</summary>
        private float ControlToM(Entity trail, in TrailMemo m)
        {
            float fromM = m.DebrisFromCm / 100f;
            TrailShape shape = m_Trails.ShapeOf(trail);
            float end = shape != null && shape.Count >= 2 ? TrailRules.Arc(shape.Pos)[shape.Count - 1] - 2f : m.DebrisToCm / 100f;
            return math.min(math.max(end, m.DebrisToCm / 100f), fromM + AvalancheLookRules.ControlRun(m.H));
        }

        private static float HoursLeft(int untilFrame, uint now) => (float)((int)((uint)untilFrame - now) / AvalancheRules.FramesPerHour);

        /// <summary>The motion's stage <paramref name="released"/>..now on the simulation clock (AvalancheLookRules.Motion; the front's
        /// run is the cloud's stagger over the same path length).</summary>
        private static void Stage(ref SlideLook look, ref float pile, ref bool moving, uint released, uint now)
        {
            int frames = (int)(now - released);
            if (frames < 0)
                return;
            float frontS = AvalancheCloudRules.StaggerS(look.ToM - look.FromM + AvalancheLookRules.StartZoneM);
            AvalancheLookRules.Motion(frames / (float)AvalancheCloudRules.FramesPerSecond, frontS, look.FromM, out float shownToM, out float rise, out moving);
            look.ShownToM = shownToM;
            pile = math.min(pile, rise);
        }

        /// <summary>The controlled release of one trail at this pass (file header: Control). A look only.</summary>
        private void ControlStep(Entity trail, in TrailMemo m, uint now, double hourOfDay, int dayKey)
        {
            bool had = m_ControlLook.TryGetValue(trail, out ControlLook c);
            HazardState s = EntityManager.TryGetComponent(trail, out SkiTrailHazard hz) ? hz.State : default;
            bool closure = (s.Flags & AvalancheRules.FlagControlToday) != 0 && s.DayKey == dayKey && AvalancheRules.FrameAfter(s.UntilFrame, now) &&
                           (s.Flags & AvalancheRules.FlagDebris) == 0 && SkiResortSettings.AvalanchesOn;
            if (!closure)
            {
                if (had)
                    m_ControlLook.Remove(trail);
                return;
            }
            if (had)
            {
                if (c.UntilFrame != s.UntilFrame)
                {
                    c.UntilFrame = s.UntilFrame;   // the closure moved: the look ends with it
                    m_ControlLook[trail] = c;
                }
                return;
            }
            if (!m.HasRelease || m.Runout == null || m.Runout.Length == 0 || m.DebrisToCm <= m.DebrisFromCm)
                return;   // no start zone: nothing to release
            double releaseHour = HazardSlideRules.Dice(m.TopXCm, m.TopZCm, dayKey ^ 0x2C7) < 0.5 ? 6.0 : 7.0;
            if (hourOfDay < releaseHour)
                return;
            if (m_Carriers.CarriersOn(trail) != 0)
            {
                m_ControlWaits++;   // never with people: the next pass tries again
                return;
            }
            float fromM = m.DebrisFromCm / 100f, toM = ControlToM(trail, m);   // past the natural runout's end when the trail goes on
            if (!(toM - fromM >= 6f))
                return;
            bool silent = m_Passes == 0;   // the first pass of a load inside the window: the look comes back, no cloud
            m_ControlLook[trail] = new ControlLook { FromM = fromM, ToM = toM, Frame = silent ? now - SilentFrames : now, UntilFrame = s.UntilFrame };
            if (silent)
                return;
            m_ControlReleases++;
            Mod.Log.Info($"Hazard [control] controlled release on \"{NameOf(trail)}\": {fromM:F0}-{toM:F0} m along the trail (a look only: no debris, " +
                         $"no closure of its own), danger {m.H:F2}, at {hourOfDay:F1} h; {m_ControlReleases} release(s), {m_ControlWaits} wait(s) for " +
                         "skiers this load");
            try
            {
                SkiAvalancheCloudSystem.Current?.Request(trail, NameOf(trail), ControlPath(trail, m, toM));
            }
            catch (Exception ex)
            {
                Mod.Log.Warn("Hazard [cloud] \"" + NameOf(trail) + "\": no cloud for the controlled release (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }

        /// <summary>The dev bridge's read (hazard look): the look of <paramref name="trail"/> now as JSON.</summary>
        internal string LookJson(Entity trail)
        {
            if (!TrySlideLook(trail, out SlideLook k, out float pile, out bool moving))
                return "{\"any\":false}";
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{{\"any\":true,\"kind\":{0},\"crownM\":{1:F1},\"fromM\":{2:F1},\"headM\":{3:F1},\"toM\":{4:F1},\"shownToM\":{5},\"pileShare\":{6:F3}," +
                "\"moving\":{7},\"trees\":{8},\"controlReleases\":{9},\"controlWaits\":{10}}}",
                k.Kind, k.CrownM, k.FromM, k.HeadM, k.ToM, k.ShownToM >= AvalancheLookRules.ShownAll ? "\"all\"" : k.ShownToM.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                pile, moving ? "true" : "false", k.Dirty ? "true" : "false", m_ControlReleases, m_ControlWaits);
        }

        private static volatile bool s_TestAvalancheRequested;

        /// <summary>The Options > Diagnostics button "Show a test avalanche" (shown only with Measurement diagnostics on): queues one look-only
        /// controlled release. The next update serves it (ServeTestAvalanche). Logs one line; refuses at once with the hazards off.</summary>
        internal static void RequestTestAvalanche()
        {
            if (!SkiResortSettings.DiagnosticsOn)
                return;
            if (!Live)
            {
                Mod.Log.Info("Hazard [test] test avalanche refused: Mountain hazards are off (or the system is not running)");
                return;
            }
            s_TestAvalancheRequested = true;
        }

        /// <summary>Serves the queued test avalanche: DebugControlRelease on the steepest open trail (the highest terrain term). A look only: no
        /// damage, nothing saved. An occupied trail or one with debris refuses; the line says why.</summary>
        private void ServeTestAvalanche()
        {
            s_TestAvalancheRequested = false;
            var trails = new List<Entity>();
            var terrain = new List<float>();
            var eligible = new List<bool>();
            var longRun = new List<bool>();
            foreach (KeyValuePair<Entity, TrailMemo> kv in m_Memo)
            {
                if (!EntityManager.Exists(kv.Key) || EntityManager.HasComponent<Game.Common.Deleted>(kv.Key))
                    continue;
                trails.Add(kv.Key);
                terrain.Add(kv.Value.Terrain);
                bool open = (m_Reason.TryGetValue(kv.Key, out HazardReason r) ? r : HazardReason.None) == HazardReason.None;
                eligible.Add(open && kv.Value.HasRelease && kv.Value.Runout != null && kv.Value.Runout.Length > 0);
                longRun.Add(eligible[eligible.Count - 1] && kv.Value.DebrisToCm - kv.Value.DebrisFromCm >= TestMinRunM * 100);
            }
            // Prefer a trail whose runout is long enough to read (a 15 m stub at a trail's end shows nothing), else any eligible one.
            int at = AvalancheRules.PickTestTrail(terrain, longRun);
            if (at < 0)
                at = AvalancheRules.PickTestTrail(terrain, eligible);
            if (at < 0)
            {
                Mod.Log.Info("Hazard [test] test avalanche refused: no open trail with a start zone");
                return;
            }
            string result = DebugControlRelease(trails[at]);
            Mod.Log.Info($"Hazard [test] test avalanche on \"{NameOf(trails[at])}\" (terrain {terrain[at]:F2}): {result}");
        }

        /// <summary>The dev bridge's forced controlled release (hazard look control=true; never player code): the release on
        /// <paramref name="trail"/> now, past the control flag and the hour, NOT past the occupancy read. Without a running control
        /// closure the look ends after 2 game hours. Replies what it did.</summary>
        internal string DebugControlRelease(Entity trail)
        {
            if (!m_Memo.TryGetValue(trail, out TrailMemo m))
                return "no memo (wait for the first pass)";
            if (!m.HasRelease || m.Runout == null || m.Runout.Length == 0 || m.DebrisToCm <= m.DebrisFromCm)
                return "no start zone";
            if (TryGetDebris(trail, out _, out _, out _))
                return "the trail has debris";
            int on = m_Carriers.CarriersOn(trail);
            if (on != 0)
                return on + " of our skiers on the trail: no release";
            uint now = m_Simulation.frameIndex;
            HazardState s = EntityManager.TryGetComponent(trail, out SkiTrailHazard hz) ? hz.State : default;
            int until = AvalancheRules.FrameAfter(s.UntilFrame, now) ? s.UntilFrame : AvalancheRules.FrameIn(now, 2.0);
            float fromM = m.DebrisFromCm / 100f, toM = ControlToM(trail, m);
            m_ControlLook[trail] = new ControlLook { FromM = fromM, ToM = toM, Frame = now, UntilFrame = until };
            string cloud = SkiAvalancheCloudSystem.Current?.Request(trail, NameOf(trail), ControlPath(trail, m, toM)) ?? "no cloud system";
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "released {0:F0}-{1:F0} m (forced); cloud: {2}", fromM, toM, cloud);
        }

        /// <summary>The controlled release's cloud path in 3D: the terrain's FALL LINE from the release point (the spine at the start zone's
        /// top) for the stretch's length (AvalancheCloudRules.FallLine). A real slide follows the steepest descent, not the trail. Falls back to
        /// the spine when the terrain is flat there or the height data is down.</summary>
        private float3[] ControlPath(Entity trail, in TrailMemo m, float toM)
        {
            TrailShape shape = m_Trails.ShapeOf(trail);
            if (shape == null || shape.Count < 2)
                return Array.Empty<float3>();
            float[] arc = TrailRules.Arc(shape.Pos);
            float fromM = m.DebrisFromCm / 100f;
            float top = math.min(m.ZoneFromM, fromM);
            float2 start = TrailRules.PointAt(shape.Pos, arc, top);
            System.Func<float2, float> h = m_Trails.HeightFunc();
            if (h != null)
            {
                float2[] fall = AvalancheCloudRules.FallLine(start, h, toM - top, AvalancheCloudRules.FallStepM);
                if (fall.Length >= 2)
                    return AvalancheCloudRules.Lift(fall, h);
            }
            float[] at = AvalancheCloudRules.ControlPathArcs(m.ZoneFromM, fromM, toM, ControlPathStepM);
            var pts = new float2[at.Length];
            for (int i = 0; i < at.Length; i++)
                pts[i] = TrailRules.PointAt(shape.Pos, arc, at[i]);
            float[] y = m_Trails.HeightsAt(pts);
            int n = AvalancheCloudRules.KeepWhileDownhill(y, AvalancheCloudRules.ControlRiseToleranceM);
            var path = new float3[n];
            for (int i = 0; i < n; i++)
                path[i] = new float3(pts[i].x, y[i], pts[i].y);
            return path;
        }
    }
}
