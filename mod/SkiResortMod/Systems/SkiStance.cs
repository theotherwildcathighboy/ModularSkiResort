// SkiStance: the ski stance from vanilla clips.
// Skiers ride with RidePassengerAnimation { Squats }. Its clip time is the bend of the knees (SkiPoseRules); without it, SquatT0 is held.
// Snowboarders show their relabeled Skateboarding_Gliding, pinned at BoardT0 and blended at BoardMixW0 = 1 toward Vehicle_Scooter01Stopped.
// The relabel and its restore write label fields only, never m_InfoIndex (ClipLabelRules): a stale index draws boarders in a T-pose.
// Nothing here is saved: every load redoes the relabel and puts the production values back (the bridge op `skier pose` is dev only).
// Engine notes: EngineNotes/SkiStance.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class SkiStance
    {
        /// <summary>The per-style clip indices the compose job writes.</summary>
        internal struct StyleClips
        {
            public short Clip;       // the skier's Body Idle clip (the skier activity) in this style, -1 = none
            public float Length;     // its m_AnimationLength
            public short Mix;        // the blend clip, -1 = none
            public short Board;      // the boarder's Body Idle clip (the boarder activity), -1 = none
            public float BoardLength;
            public short BoardMix;   // the boarders' blend clip, -1 = none
            public short Idle;       // standing at the side of a trail (SkiPoseRules.Stand), -1 = none
            public short Sit;        // a fall (SkiPoseRules.Fall), -1 = none
            public short Cheer;      // SkiPoseRules.Stand, -1 = none
        }

        // ---- production values ----
        /// <summary>The held squat frame, a fraction of Gympark_Squats (11.73 s, 357 frames): frame 42, on the first squat's way down,
        /// knees 58 deg, the pelvis 0.84 m up, the hands at the hips (0.93 m up, 0.24 m ahead, 0.47 m apart), both feet planted. No
        /// e-scooter blend: it holds the hands at chest height 0.39 m ahead with one foot on the deck, and the poles read as oars.
        /// RiderGearRules.StanceVariant moves it by a frame either way per skier (RiderGearRules.StancePinOffset).</summary>
        internal const float SquatT0 = RiderGearRules.SquatPinT;
        /// <summary>No blend in production: the squat frame alone has the arms low. The e-scooter clip stays for the bridge's comparison.</summary>
        internal const float SquatMixW = 0f;
        internal const string SquatMixClip = "ElectricScooterStopped";
        /// <summary>The boarders' carrier clip (relabeled at load: it gives the boarders their own activity) and its held frame. The pin also
        /// holds the blend clip still (Body0I plays at the Body0 time).</summary>
        internal const string GlideClip = "Skateboarding_Gliding";
        internal const float BoardT0 = 0.5f;
        /// <summary>The boarders' look: the blend clip and weight. w 1 = that whole clip.</summary>
        internal const string BoardMixClip = "Vehicle_Scooter01Stopped";
        internal const string IdleClip = "Idle";   // the whole name: the game knows the clips without Male_ or Female_, and many names hold "Idle"
        internal const string SitClip = "Ground_SitDown", CheerClip = "Mood_Celebration";
        internal const float BoardMixW0 = 1f;

        // ---- the live values (main thread): production, unless the bridge overrides them until the next load ----
        internal static bool On = true;                                // false = the dev comparison: everyone Standing (the e-scooter stance)
        internal static byte Activity = (byte)ActivityType.Squats;     // the skiers
        internal static byte BoardActivity = (byte)ActivityType.None;  // the boarders: the relabel's activity, None until it ran
        internal static float PinT = SquatT0;                          // < 0 = no pin (the clip loops)
        internal static float MixW = SquatMixW;                        // 0 = no blend
        internal static string MixToken = SquatMixClip;
        internal static float BoardPinT = BoardT0;
        internal static float BoardMixW = BoardMixW0;                  // 0 = no blend (the boarders show the carrier clip)
        internal static string BoardMixToken = BoardMixClip;
        internal static float TiltDeg = SkiCarrierRules.ForwardTiltDeg;
        internal static float SlopeShare = SkiCarrierRules.BodySlopeShare;
        internal static float BoardYawDeg = SkiCarrierRules.BoardBodyYawDeg;
        internal static bool BoardFlip = SkiCarrierRules.BoardMeshFlip; // the board mesh yawed 180 more (the highbacks on the heel side)
        internal static int Version;                                   // bumped on each change: the compose system rebuilds its style map

        // The original label of each relabeled element (ClipLabelRules: the label fields only, never m_InfoIndex or the rest).
        private static readonly List<(Entity Style, int Index, ClipLabel Original)> s_Relabeled = new List<(Entity, int, ClipLabel)>();

        /// <summary>The label fields of a clip element (ClipLabelRules).</summary>
        internal static ClipLabel LabelOf(in AnimationClip c) => new ClipLabel
        {
            Type = (int)c.m_Type, Activity = (int)c.m_Activity, Variation = c.m_VariationIndex, VariationCount = c.m_VariationCount,
            PropVariation = c.m_PropVariationIndex, PropVariationCount = c.m_PropVariationCount, Playback = (int)c.m_Playback,
        };

        /// <summary>The live element <paramref name="c"/> with its label fields set to <paramref name="l"/>: m_InfoIndex, m_ClipState and
        /// every other field stay as the live element has them.</summary>
        internal static AnimationClip WithLabel(AnimationClip c, in ClipLabel l)
        {
            c.m_Type = (AnimationType)l.Type;
            c.m_Activity = (ActivityType)l.Activity;
            c.m_VariationIndex = (byte)l.Variation;
            c.m_VariationCount = (byte)l.VariationCount;
            c.m_PropVariationIndex = (byte)l.PropVariation;
            c.m_PropVariationCount = (byte)l.PropVariationCount;
            c.m_Playback = (AnimationPlayback)l.Playback;
            return c;
        }

        /// <summary>The ride activity of a skier (board = 0) or a boarder. A boarder without its relabeled clip rides the skier stance.</summary>
        internal static ActivityType ActivityFor(byte board)
        {
            if (!On)
                return ActivityType.Standing;
            if (board != SkiCarrierRules.BoardNone && BoardActivity != (byte)ActivityType.None)
                return (ActivityType)BoardActivity;
            return (ActivityType)Activity;
        }

        /// <summary>The bodies work (SkiPoseRules): every value is the production one. A bridge override of the held frame or the blend brings the
        /// still frame back.</summary>
        internal static bool Working => On && PinT == SquatT0 && MixW == SquatMixW && BoardPinT == BoardT0 && BoardMixW == BoardMixW0 &&
                                        Activity == (byte)ActivityType.Squats;

        internal static bool Pinning => On && (PinT >= 0f || MixW > 0f || BoardPinT >= 0f || BoardMixW > 0f);

        /// <summary>Every distinct character style of the human prefabs.</summary>
        internal static List<Entity> HumanStyles(EntityManager em, EntityQuery humans)
        {
            var list = new List<Entity>();
            var seen = new HashSet<Entity>();
            using (NativeArray<Entity> prefabs = humans.ToEntityArray(Allocator.Temp))
                foreach (Entity h in prefabs)
                {
                    DynamicBuffer<CharacterElement> chars = em.GetBuffer<CharacterElement>(h, true);
                    for (int i = 0; i < chars.Length; i++)
                        if (seen.Add(chars[i].m_Style) && em.HasBuffer<AnimationClip>(chars[i].m_Style))
                            list.Add(chars[i].m_Style);
                }
            return list;
        }

        /// <summary>The clip name of buffer index i (the buffer has the order of CharacterStyle.m_Animations, AnimatedPrefabSystem.cs:118-120):
        /// the short name, else the animation asset's name.</summary>
        internal static string ClipName(PrefabSystem prefabs, Entity style, int i)
        {
            if (!prefabs.TryGetPrefab(style, out PrefabBase p) || !(p is CharacterStyle cs) || cs.m_Animations == null || i < 0 || i >= cs.m_Animations.Length)
                return null;
            string n = cs.m_Animations[i]?.name;
            if (!string.IsNullOrEmpty(n))
                return n;
            try { return cs.GetAnimation(i)?.name; }
            catch (Exception) { return null; }
        }

        /// <summary>The first Body clip whose name contains token (case-insensitive), -1 if none.</summary>
        internal static int FindByName(EntityManager em, PrefabSystem prefabs, Entity style, string token, bool whole = false)
        {
            if (string.IsNullOrEmpty(token))
                return -1;
            DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(style, true);
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i].m_Layer != AnimationLayer.Body)
                    continue;
                string n = ClipName(prefabs, style, i);
                if (n != null && (whole ? n.Equals(token, StringComparison.OrdinalIgnoreCase) : n.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0))
                    return i;
            }
            return -1;
        }

        /// <summary>The Body Idle clip of an activity, as the passenger path finds it (first match; the Gympark clips have one per style).</summary>
        internal static int FindIdle(EntityManager em, Entity style, ActivityType activity)
        {
            DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(style, true);
            for (int i = 0; i < clips.Length; i++)
                if (clips[i].m_Layer == AnimationLayer.Body && clips[i].m_Type == AnimationType.Idle && clips[i].m_Activity == activity)
                    return i;
            return -1;
        }

        /// <summary>Puts every relabeled clip back (a new relabel, a new load). Safe to call when nothing is relabeled.</summary>
        internal static void RestoreRelabels(EntityManager em)
        {
            foreach (var r in s_Relabeled)
            {
                if (!em.Exists(r.Style) || !em.HasBuffer<AnimationClip>(r.Style))
                    continue;
                DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(r.Style);
                if (r.Index >= clips.Length)
                    continue;
                clips[r.Index] = WithLabel(clips[r.Index], r.Original);   // the label only: the live m_InfoIndex stays
            }
            s_Relabeled.Clear();
            BoardActivity = (byte)ActivityType.None;
        }

        /// <summary>A new load (OnGamePreload): the relabels are put back (prefab entities live for the whole session; SkiCarrierSystem's
        /// prefab step relabels again) and every dev override goes back to the production values.</summary>
        internal static void ResetForLoad(EntityManager em)
        {
            RestoreRelabels(em);
            SetProduction();
        }

        /// <summary>The production values, the relabel's activity untouched.</summary>
        internal static void SetProduction()
        {
            On = true;
            Activity = (byte)ActivityType.Squats;
            PinT = SquatT0;
            MixW = SquatMixW;
            MixToken = SquatMixClip;
            BoardPinT = BoardT0;
            BoardMixW = BoardMixW0;
            BoardMixToken = BoardMixClip;
            TiltDeg = SkiCarrierRules.ForwardTiltDeg;
            SlopeShare = SkiCarrierRules.BodySlopeShare;
            BoardYawDeg = SkiCarrierRules.BoardBodyYawDeg;
            BoardFlip = SkiCarrierRules.BoardMeshFlip;
            Version++;
        }

        /// <summary>Relabels the clip named token in every human style to Idle + an activity that no Body Idle clip of any style uses, and
        /// makes it the boarders' activity. Returns that activity (None when the clip or a free activity is missing) and writes a report.</summary>
        internal static ActivityType Relabel(EntityManager em, PrefabSystem prefabs, List<Entity> styles, string token, StringBuilder report)
        {
            RestoreRelabels(em);
            ActivityType free = ActivityType.None;
            foreach (ActivityType cand in new[] { ActivityType.Producing, ActivityType.GarageSpot, ActivityType.Flying })
            {
                bool used = false;
                foreach (Entity s in styles)
                    if (FindIdle(em, s, cand) >= 0)
                        used = true;
                if (!used)
                {
                    free = cand;
                    break;
                }
            }
            if (free == ActivityType.None)
            {
                report.Append("\"relabel\":\"no free activity\"");
                Mod.Log.Warn($"Skiers [stance]: no free activity for '{token}': boarders ride the ski stance");
                return ActivityType.None;
            }
            int done = 0;
            var names = new StringBuilder();
            foreach (Entity s in styles)
            {
                int i = FindByName(em, prefabs, s, token);
                if (i < 0)
                    continue;
                DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(s);
                AnimationClip c = clips[i];
                ClipLabel was = LabelOf(c);
                s_Relabeled.Add((s, i, was));
                names.Append(names.Length > 0 ? "," : "").Append('"').Append(ClipName(prefabs, s, i)).Append(" was ").Append(c.m_Activity).Append('/')
                     .Append(c.m_Type).Append(" var ").Append(c.m_VariationIndex).Append('/').Append(c.m_VariationCount).Append(' ')
                     .Append(c.m_Playback).Append(" info ").Append(c.m_InfoIndex).Append('"');
                // Idle + the free activity, variation 0 of 1 (the skateboard clips are variations of one group, Skateboarding_Gliding 54
                // of 69: FindAnimationClip skips a clip whose variation index differs from a per-citizen pick when the count is over 1,
                // ObjectInterpolateSystem.cs:4721-4729, so without this only about 1 citizen in 69 gets it), playback Once -> FullLoop.
                // The label only (ClipLabelRules.Boarder): the live m_InfoIndex stays.
                clips[i] = WithLabel(c, ClipLabelRules.Boarder(was, (int)AnimationType.Idle, (int)free, (int)AnimationPlayback.FullLoop));
                done++;
            }
            report.Append("\"relabel\":{\"as\":\"").Append(free).Append("\",\"styles\":").Append(done).Append(",\"clips\":[").Append(names).Append("]}");
            if (done == 0)
            {
                Mod.Log.Warn($"Skiers [stance]: no clip named like '{token}': boarders ride the ski stance");
                return ActivityType.None;
            }
            BoardActivity = (byte)free;
            Version++;
            return free;
        }

        /// <summary>The per-style indices for the compose job (main thread).</summary>
        internal static void BuildStyleMap(EntityManager em, PrefabSystem prefabs, List<Entity> styles, NativeParallelHashMap<Entity, StyleClips> map,
            StringBuilder report)
        {
            map.Clear();
            report?.Append("\"styles\":[");
            bool first = true;
            foreach (Entity s in styles)
            {
                int clip = FindIdle(em, s, (ActivityType)Activity);
                int mix = MixW > 0f ? FindByName(em, prefabs, s, MixToken) : -1;
                int board = BoardActivity != (byte)ActivityType.None ? FindIdle(em, s, (ActivityType)BoardActivity) : -1;
                int bmix = board >= 0 && BoardMixW > 0f ? FindByName(em, prefabs, s, BoardMixToken) : -1;
                DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(s, true);
                float len = clip >= 0 ? clips[clip].m_AnimationLength : 0f;
                float blen = board >= 0 ? clips[board].m_AnimationLength : 0f;
                int idle = FindByName(em, prefabs, s, IdleClip, true), sit = FindByName(em, prefabs, s, SitClip), cheer = FindByName(em, prefabs, s, CheerClip);
                if (idle < 0 || sit < 0 || cheer < 0)
                    Mod.Log.Warn($"Skiers [stance]: {prefabs.GetPrefabName(s)} lacks a clip ({IdleClip} {idle}, {SitClip} {sit}, {CheerClip} {cheer}): a skier at the side stands in its ski stance");
                map.TryAdd(s, new StyleClips { Clip = (short)clip, Length = len, Mix = (short)mix, Board = (short)board, BoardLength = blen,
                    BoardMix = (short)bmix, Idle = (short)idle, Sit = (short)sit, Cheer = (short)cheer });
                if (report != null)
                {
                    report.Append(first ? "" : ",").Append("{\"style\":\"").Append(prefabs.GetPrefabName(s)).Append("\",\"clip\":").Append(clip)
                          .Append(",\"name\":\"").Append(clip >= 0 ? ClipName(prefabs, s, clip) : "-").Append('"')
                          .Append(",\"length\":").Append(len.ToString("F3", CultureInfo.InvariantCulture))
                          .Append(",\"mix\":").Append(mix).Append(",\"mixName\":\"").Append(mix >= 0 ? ClipName(prefabs, s, mix) : "-").Append('"')
                          .Append(",\"board\":").Append(board).Append(",\"boardName\":\"").Append(board >= 0 ? ClipName(prefabs, s, board) : "-").Append('"')
                          .Append(",\"idle\":").Append(idle).Append(",\"sit\":").Append(sit).Append(",\"cheer\":").Append(cheer)
                          .Append(",\"boardMix\":").Append(bmix).Append(",\"boardMixName\":\"").Append(bmix >= 0 ? ClipName(prefabs, s, bmix) : "-").Append("\"}");
                    first = false;
                }
            }
            report?.Append(']');
        }

        /// <summary>One log line: the live values.</summary>
        internal static string Describe() => FormattableString.Invariant(
            $"{(On ? "squat" : "OFF (e-scooter)")} {(ActivityType)Activity} pin {PinT:F2} + {MixW:F2} {MixToken}; boarders {(ActivityType)BoardActivity} pin {BoardPinT:F2} + {BoardMixW:F2} {BoardMixToken}; tilt {TiltDeg:F1} deg, slope share {SlopeShare:F2}, board yaw {BoardYawDeg:F0}{(BoardFlip ? " flipped" : "")}");
    }
}
