// SkiStance (1.1 stance spike, dev only, OFF by default): a ski stance from vanilla clips. docs/research/skiers-as-citizens/STANCE-SPIKE.md.
// Nothing here runs in play unless the bridge op `skier pose` switches it on; nothing is saved (Animated is IEmptySerializable, the
// relabel is a run-time edit of prefab-entity buffers, RidePassengerAnimation holds a vanilla activity).
//
// Route 1  squat: the skier rides with RidePassengerAnimation { Squats }. With an activity other than None / Standing / Enter / Exit,
//          GetPropID returns Any and FindAnimationClip(Idle, Squats, Body, Any) picks *_Gympark_Squats (ObjectInterpolateSystem.cs:4807-4828,
//          4711-4748, decompile 1.7.0f1). SkiRiderComposeSystem then pins the clip time: m_MovementSpeed.x = 1 and m_Time.x = t x length.
//          In RelativeObjectSystem the movement delta of a Relative rider is 0 (:346/353/355, ObjectInterpolateSystem.cs:4385), so with
//          a nonzero speed the time stays put (:4498-4500). The write lands after RelativeObjectSystem queued this frame, so it shapes the
//          next frame (RelativeObjectSystem.cs:373).
// Route 1b blend: Body0I + m_Interpolation, vanilla's turning-blend slot (AnimatedSystem.cs:426-430), toward a named clip (default
//          Vehicle_ElectricScooterStopped). The passenger path never resets Body0I while the clip matches (:4405-4450).
// Relabel  snowboard: *_Skateboarding_Gliding is activity None / type None, a pair no human code path asks for. Setting its buffer element
//          to Idle + an activity no human Body Idle clip uses lets the passenger path pick it like any idle (FindAnimationClip). Restored
//          on off and at every load's OnGamePreload (prefab entities live for the whole session).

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
            public short Clip;       // the Body Idle clip of Activity in this style, -1 = none
            public float Length;     // its m_AnimationLength
            public short Mix;        // the blend clip, -1 = none
        }

        // The dev config (main thread). On = false is the shipped behavior: RidePassengerAnimation Standing, the e-scooter stance.
        internal static bool On;
        internal static byte Activity = (byte)ActivityType.Standing;
        internal static float PinT = -1f;     // fraction of the clip, < 0 = no pin (the clip loops)
        internal static float MixW;           // 0 = no blend
        internal static string MixToken = "ElectricScooterStopped";
        internal static int Version;          // bumped on each change: the compose system rebuilds its style map

        // The whole original element: a relabel also changes the variation and playback fields (see Relabel).
        private static readonly List<(Entity Style, int Index, AnimationClip Original)> s_Relabeled = new List<(Entity, int, AnimationClip)>();

        /// <summary>The activity a skier rides with: Standing (the e-scooter stance) unless the dev stance is on.</summary>
        internal static ActivityType SkierActivity => On ? (ActivityType)Activity : ActivityType.Standing;

        internal static bool Pinning => On && (PinT >= 0f || MixW > 0f);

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
        internal static int FindByName(EntityManager em, PrefabSystem prefabs, Entity style, string token)
        {
            if (string.IsNullOrEmpty(token))
                return -1;
            DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(style, true);
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i].m_Layer != AnimationLayer.Body)
                    continue;
                string n = ClipName(prefabs, style, i);
                if (n != null && n.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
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

        /// <summary>Puts every relabeled clip back (off, a new relabel, a new load). Safe to call when nothing is relabeled.</summary>
        internal static void RestoreRelabels(EntityManager em)
        {
            foreach (var r in s_Relabeled)
            {
                if (!em.Exists(r.Style) || !em.HasBuffer<AnimationClip>(r.Style))
                    continue;
                DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(r.Style);
                if (r.Index >= clips.Length)
                    continue;
                clips[r.Index] = r.Original;
            }
            s_Relabeled.Clear();
        }

        /// <summary>A new load (OnGamePreload): prefab entities live for the whole session, so the relabels are put back here; the dev config
        /// goes back to off.</summary>
        internal static void ResetForLoad(EntityManager em)
        {
            RestoreRelabels(em);
            On = false;
            Activity = (byte)ActivityType.Standing;
            PinT = -1f;
            MixW = 0f;
            MixToken = "ElectricScooterStopped";
            Version++;
        }

        /// <summary>Relabels the clip named token in every human style to Idle + an activity that no Body Idle clip of any style uses.
        /// Returns that activity (None when the clip or a free activity is missing) and writes a report.</summary>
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
                s_Relabeled.Add((s, i, c));
                names.Append(names.Length > 0 ? "," : "").Append('"').Append(ClipName(prefabs, s, i)).Append(" was ").Append(c.m_Activity).Append('/')
                     .Append(c.m_Type).Append(" var ").Append(c.m_VariationIndex).Append('/').Append(c.m_VariationCount).Append(' ')
                     .Append(c.m_Playback).Append('"');
                c.m_Type = AnimationType.Idle;
                c.m_Activity = free;
                // The skateboard clips are variations of one group (Skateboarding_Gliding: 54 of 69, slot test 2026-12-03). FindAnimationClip
                // skips a clip whose variation index differs from a per-citizen random pick when the count is over 1
                // [ObjectInterpolateSystem.cs:4721-4729], so without this only about 1 citizen in 69 gets it. Playback Once -> FullLoop.
                c.m_VariationIndex = 0;
                c.m_VariationCount = 1;
                c.m_PropVariationIndex = 0;
                c.m_PropVariationCount = 1;
                c.m_Playback = AnimationPlayback.FullLoop;
                clips[i] = c;
                done++;
            }
            report.Append("\"relabel\":{\"as\":\"").Append(free).Append("\",\"styles\":").Append(done).Append(",\"clips\":[").Append(names).Append("]}");
            if (done == 0)
            {
                Mod.Log.Warn($"Skiers [stance dev]: relabel found no clip named like '{token}'");
                return ActivityType.None;
            }
            Mod.Log.Info($"Skiers [stance dev]: relabeled '{token}' in {done} style(s) as {free}/Idle");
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
                DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(s, true);
                float len = clip >= 0 ? clips[clip].m_AnimationLength : 0f;
                map.TryAdd(s, new StyleClips { Clip = (short)clip, Length = len, Mix = (short)mix });
                if (report != null)
                {
                    report.Append(first ? "" : ",").Append("{\"style\":\"").Append(prefabs.GetPrefabName(s)).Append("\",\"clip\":").Append(clip)
                          .Append(",\"name\":\"").Append(clip >= 0 ? ClipName(prefabs, s, clip) : "-").Append('"')
                          .Append(",\"length\":").Append(len.ToString("F3", CultureInfo.InvariantCulture))
                          .Append(",\"mix\":").Append(mix).Append(",\"mixName\":\"").Append(mix >= 0 ? ClipName(prefabs, s, mix) : "-").Append("\"}");
                    first = false;
                }
            }
            report?.Append(']');
        }
    }
}
