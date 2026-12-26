// The slide look's facts (rules: AvalancheLookRules.cs; the drawing: TrailRibbonSystem). Nothing here is saved and nothing
// here changes a rule: no flag, no closure, no building, no lift, no ledger line.
//   The look    TrySlideLook(trail): what the ribbon draws on a trail now.
//               A natural slide: the saved debris (SkiTrailHazard, while its until frame runs) on the path of its saved record
//               (SkiHazardSystem.Path.cs). In motion: from the release frame (m_SlideFrame, memory only: after a load a slide shows its final state): first the start zone alone
//               (the crown breaks first), from half the cloud front's run the whole bed, then the pile rises (AvalancheLookRules.Motion).
//               The clock is the simulation's times the slide's pace, as the cloud's: paused it stands, at 8x it runs 8 times faster.
//               Cleanup: the pile's share falls to 0 over the last SinkPatrolH game hours before the until frame (SinkNoPatrolH without
//               a patrol building in the area), so the debris shrinks before it goes.
//               Dirt: the look carries "trees stood in the start zone" (the forest anchor, SkiHazardSystem.Forest.cs); the ribbon adds
//               thin snow.
//   Control     the patrol's controlled release, visible. A trail under today's control closure
//               (FlagControlToday for today's day key, its until frame running, no debris) gets one small release: at the pass at
//               06:00 or 07:00 (the day's dice on the trail's top, as the slides roll), only when nobody of ours is on the trail
//               (SkiCarrierSystem.CarriersOn == 0, the slide's own occupancy read; else the next pass tries again until the closure
//               ends). It shows the small look (AvalancheLookRules.SlideControlled) on the slope's own path (ControlRunMinM..MaxM of
//               runout by the danger), with the bang and the cloud. It lasts as long as the closure: the pile sinks over the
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
            public SkiTrailSlide Slide;
            public uint Frame;        // the release (the motion's clock)
            public float Pace;        // PaceOf
            public int UntilFrame;    // the control closure's end
        }

        private readonly Dictionary<Entity, ControlLook> m_ControlLook = new Dictionary<Entity, ControlLook>();
        private LiftSoundSystem m_Sounds;

        private readonly Dictionary<Entity, float> m_LookPace = new Dictionary<Entity, float>();   // trail -> its natural slide's pace (memory only)

        private int m_ControlReleases, m_ControlWaits;
        private const int TestMinRunM = 30;   // the test avalanche prefers a trail where the snow runs at least this far past the start zone
        private const uint SilentFrames = 600u * AvalancheCloudRules.FramesPerSecond;   // a release noted "long ago": its motion is over

        private void ResetLook()
        {
            m_ControlLook.Clear();
            m_LookPace.Clear();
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
                if (!SlideOf(trail, fromM, toM, until, out SkiTrailSlide slide) || !PathLook(trail, slide, AvalancheLookRules.SlideNatural, out look))
                    return false;
                look.Dirty = known && AvalancheLookRules.Dirty(float.MaxValue, m.Anchor);
                bool patrol = known && m.Gate != Entity.Null && m_GatePatrols.TryGetValue(m.Gate, out List<PatrolCoverageRules.Patrol> pl) && pl.Count > 0;
                pile = AvalancheLookRules.Sink(HoursLeft(until, now), AvalancheLookRules.SinkHours(look.Kind, patrol, look.SizeClass));
                return !m_SlideFrame.TryGetValue(trail, out uint released) ||
                       Stage(ref look, ref pile, ref moving, released, now, m_LookPace.TryGetValue(trail, out float pace) ? pace : 1f);
            }
            if (m_ControlLook.TryGetValue(trail, out ControlLook c) && AvalancheRules.FrameAfter(c.UntilFrame, now) && SkiResortSettings.AvalanchesOn)
            {
                if (!PathLook(trail, c.Slide, AvalancheLookRules.SlideControlled, out look))
                    return false;
                look.Dirty = known && AvalancheLookRules.Dirty(float.MaxValue, m.Anchor);
                pile = AvalancheLookRules.Sink(HoursLeft(c.UntilFrame, now), AvalancheLookRules.SinkHours(look.Kind, true));
                return Stage(ref look, ref pile, ref moving, c.Frame, now, c.Pace);
            }
            return false;
        }

        /// <summary>The controlled release of <paramref name="trail"/> at danger H: the slide's own path, ControlRun past the start zone at
        /// most. A <paramref name="blast"/> of the avalanche morning takes the longest run. False: no slope to release there.</summary>
        private bool ControlSlide(Entity trail, in TrailMemo m, out SkiTrailSlide slide, bool blast = false) => ControlSlide(trail, m, out slide, out _, blast);

        private bool ControlSlide(Entity trail, in TrailMemo m, out SkiTrailSlide slide, out List<CrossedTrail> crossed, bool blast)
        {
            TrailMemo aimed = AimedTo(trail, m, 1, SlidePathRules.ZoneOf(AvalancheSlabRules.ControlLengthM) + AvalancheLookRules.ControlRun(blast ? 1.0 : m.H));
            slide = aimed.Slide;
            crossed = aimed.Crossed;
            return aimed.Runout != null;
        }

        /// <summary>People on a trail that the slide runs over.</summary>
        private bool PeopleOn(List<CrossedTrail> crossed) => crossed != null && crossed.Exists(c => m_Carriers.CarriersOn(c.Trail) != 0);

        private static float HoursLeft(int untilFrame, uint now) => (float)((int)((uint)untilFrame - now) / AvalancheRules.FramesPerHour);

        /// <summary>The pace of a slide that releases now: the crown, the bed, the pile and the cloud share it. For the look alone; the
        /// closures, the debris and the damage count simulation frames.</summary>
        private static float PaceOf() => SkiAvalancheCloudSystem.Current?.SlidePace() ?? 1f;

        /// <summary>The front of the slide on <paramref name="trail"/> has come <paramref name="alongM"/> m down its path of
        /// <paramref name="lengthM"/> m (true when it is not in motion: after a load). The cloud's own times.</summary>
        internal static bool FrontAt(Entity trail, float alongM, float lengthM)
        {
            SkiHazardSystem s = Current;
            if (s == null || !s.m_SlideFrame.TryGetValue(trail, out uint released))
                return true;
            int frames = (int)(s.m_Simulation.frameIndex - released);
            return AvalancheCloudRules.StoryS(frames, s.m_LookPace.TryGetValue(trail, out float pace) ? pace : 1f) >=
                AvalancheCloudRules.StaggerS(lengthM) * math.saturate(alongM / math.max(1f, lengthM));
        }

        /// <summary>The motion's stage <paramref name="released"/>..now on the simulation clock (AvalancheLookRules.Motion; the front's
        /// run is the cloud's stagger over the same path length). <paramref name="pace"/> scales the look's seconds and nothing else.
        /// False: the release is still to come, so there is no slide to draw.</summary>
        private static bool Stage(ref SlideLook look, ref float pile, ref bool moving, uint released, uint now, float pace)
        {
            int frames = (int)(now - released);
            float frontS = AvalancheCloudRules.StaggerS(look.ToM - look.FromM + AvalancheLookRules.StartZoneM);
            AvalancheLookRules.Motion(AvalancheCloudRules.StoryS(frames, pace), frontS, look.FromM, out float shownToM, out float rise, out moving);
            look.ShownToM = shownToM;
            pile = math.min(pile, rise);
            return frames >= 0;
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
            if (!m.HasRelease || m_High.ContainsKey(trail))
                return;   // no start zone, or a load that would bring a real slide down (SkiHazardSystem.Load.cs)
            bool silent = m_Passes == 0;   // the first pass of a load inside the window: the look comes back, no cloud
            if (trail != m_BlastNow && IsBlastDue(trail))
                return;   // BlastTick releases these one after the other
            bool blast = trail == m_BlastNow || (silent && (m.Cannon != Entity.Null || MorningChoiceOf(m.Gate, dayKey) == MorningChoice.Blast));
            double releaseHour = HazardSlideRules.Dice(m.TopXCm, m.TopZCm, dayKey ^ 0x2C7) < 0.5 ? 6.0 : 7.0;
            if (!blast && hourOfDay < releaseHour)
                return;
            if (!blast && KeptByChoice(trail, m, hourOfDay, dayKey, now))
            {
                LoadSkipped(trail);   // a trail that stays closed today keeps its snow
                return;
            }
            if (m_Carriers.CarriersOn(trail) != 0)
            {
                m_ControlWaits++;   // never with people: the next pass tries again
                return;
            }
            if (!ControlSlide(trail, m, out SkiTrailSlide slide, out List<CrossedTrail> crossed, blast))
                return;
            if (!silent && PeopleOn(crossed))
            {
                m_ControlWaits++;
                return;
            }
            float pace = PaceOf();
            uint start = SkiAvalancheCloudSystem.Current?.Mouth != null ? now + (uint)AvalancheCloudRules.MouthLead(pace) : now;   // a cannon: its puff first
            m_ControlLook[trail] = new ControlLook { Slide = slide, Frame = silent ? now - SilentFrames : start, Pace = pace, UntilFrame = s.UntilFrame };
            if (silent)
                return;
            LoadCleared(trail);
            m_ControlReleases++;
            Mod.Log.Info($"Hazard [control] controlled release on \"{NameOf(trail)}\": {slide.LengthM:F0} m down the slope (a look only: no debris, " +
                         $"no closure of its own), danger {m.H:F2}, at {hourOfDay:F1} h; {m_ControlReleases} release(s), {m_ControlWaits} wait(s) for " +
                         "skiers this load");
            try
            {
                float3[] path = CloudPath(slide);
                Bang(path);
                SkiAvalancheCloudSystem.Current?.Request(trail, NameOf(trail), path, slide, pace);
            }
            catch (Exception ex)
            {
                Mod.Log.Warn("Hazard [cloud] \"" + NameOf(trail) + "\": no cloud for the controlled release (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }

        /// <summary>The bang of the blast that starts a release: at the mouth of the cannon that fires, else where the patrol throws, at the top of
        /// the start zone. It sounds without a cloud too.</summary>
        private void Bang(float3[] path)
        {
            float3? mouth = SkiAvalancheCloudSystem.Current?.Mouth?.At;
            if (mouth == null && path.Length == 0)
                return;
            m_Sounds ??= World.GetExistingSystemManaged<LiftSoundSystem>();
            m_Sounds?.Blast(mouth ?? path[0]);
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
                SkiTrailSlide slide = default;
                eligible.Add(open && kv.Value.HasRelease && ControlSlide(kv.Key, kv.Value, out slide));
                longRun.Add(eligible[eligible.Count - 1] && slide.LengthM >= SlidePathRules.StartZoneM + TestMinRunM);
            }
            // Prefer a trail whose slide is long enough to read, else any eligible one.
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
            if (!m.HasRelease || !ControlSlide(trail, m, out SkiTrailSlide slide))
                return "no start zone";
            if (TryGetDebris(trail, out _, out _, out _))
                return "the trail has debris";
            int on = m_Carriers.CarriersOn(trail);
            if (on != 0)
                return on + " of our skiers on the trail: no release";
            uint now = m_Simulation.frameIndex;
            HazardState s = EntityManager.TryGetComponent(trail, out SkiTrailHazard hz) ? hz.State : default;
            int until = AvalancheRules.FrameAfter(s.UntilFrame, now) ? s.UntilFrame : AvalancheRules.FrameIn(now, 2.0);
            float pace = PaceOf();
            m_ControlLook[trail] = new ControlLook { Slide = slide, Frame = now, Pace = pace, UntilFrame = until };
            float3[] path = CloudPath(slide);
            Bang(path);
            string cloud = SkiAvalancheCloudSystem.Current?.Request(trail, NameOf(trail), path, slide, pace) ?? "no cloud system";
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "released {0:F0} m down the slope (forced); cloud: {1}", slide.LengthM, cloud);
        }
    }
}
