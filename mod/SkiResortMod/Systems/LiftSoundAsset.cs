// The prefabs and the clips of the lift sounds. LiftSoundSystem registers the prefabs in OnGamePreload (the AvalancheCloudAsset precedent):
// one EffectPrefab with one SFX component per row of LiftSoundRules.Table. Nothing of ours is saved: a prefab is only written into a save
// when a saved entity names it, and our voices are never saved (EngineNotes/LiftSoundSystem.md).
// The clip of a kind: a recording Sounds/<id>.wav in the mod folder, else the clip of the vanilla effect the table names, by reference.
// An SFX without a clip throws inside AudioManager: Row.Ready keeps such a kind silent. Engine notes: EngineNotes/LiftSoundSystem.md (Clip order)

using System;
using System.Collections.Generic;
using System.IO;
using Colossal.Entities;
using Game.Effects;
using Game.Prefabs;
using Game.Prefabs.Effects;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    internal sealed class LiftSoundAsset
    {
        internal const string PrefabPrefix = "SkiLiftSound";
        private const string Folder = "Sounds";
        private const long MaxFileBytes = 24L * 1024 * 1024;
        private const float LoopLoudness = 0.12f, LoopPeak = 0.9f, PassPeak = 0.8f, CrossS = 0.5f;

        internal static string PrefabName(LiftSoundKind kind) => PrefabPrefix + kind;

        private sealed class Slot
        {
            public LiftSoundDef Def;
            public EffectPrefab Prefab;
            public SFX Sfx;
            public Entity Entity;
            public readonly List<AudioClip> Clips = new List<AudioClip>();   // recordings, or the one stand-in
            public readonly List<float[]> Samples = new List<float[]>();     // of our own clips (null: a vanilla clip), to fill them again
            public bool Recording;
            public bool Watch;               // the engine said Loaded for our fresh clip, so another state later means that its data is gone
            public float Pitch = 1f;
        }

        private readonly Slot[] m_Slots = new Slot[LiftSoundRules.Table.Length];
        private AudioClip m_PassSource;   // the vanilla loop the pass sound is cut from
        private bool m_PassAsked;

        /// <summary>The cut of the pass sound still waits for the game to load its source clip.</summary>
        internal bool Pending { get; private set; }

        internal string Report { get; private set; } = "not registered";

        internal Entity EntityOf(LiftSoundKind kind) => m_Slots[(int)kind]?.Entity ?? Entity.Null;

        internal AudioClip ClipOf(int kind) => m_Slots[kind]?.Clips.Count > 0 ? m_Slots[kind].Clips[0] : null;

        internal SFX SfxOf(int kind) => m_Slots[kind]?.Sfx;

        /// <summary>Registers what is missing and finds the clips. A second load finds the prefabs of the first.</summary>
        internal void Register(PrefabSystem prefabs, EntityQuery effectPrefabs)
        {
            var vanilla = new Dictionary<string, AudioClip>();
            foreach (LiftSoundDef d in LiftSoundRules.Table)
                vanilla[d.Vanilla] = null;   // the empty name of the blast finds nothing
            using (NativeArray<Entity> es = effectPrefabs.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in es)
                    if (prefabs.TryGetPrefab(e, out EffectPrefab p) && p != null && vanilla.TryGetValue(p.name, out AudioClip had) && had == null &&
                        p.TryGet(out SFX sfx) && sfx.m_AudioClip != null)
                        vanilla[p.name] = sfx.m_AudioClip;
            }
            m_PassSource = vanilla[LiftSoundRules.PassSource];
            var notes = new List<string>();
            int recordings = 0, standIns = 0;
            foreach (LiftSoundDef d in LiftSoundRules.Table)
            {
                Slot slot = m_Slots[(int)d.Kind] ?? (m_Slots[(int)d.Kind] = Make(prefabs, d, notes));
                if (slot == null)
                    continue;
                if (slot.Clips.Exists(c => c == null))
                {
                    slot.Clips.Clear();   // someone destroyed a clip since the last load: find or make them again
                    slot.Samples.Clear();
                    slot.Recording = slot.Watch = false;
                }
                if (slot.Clips.Count == 0)
                    ReadRecordings(slot, notes);
                if (slot.Recording)
                    recordings++;
                else if (d.Loop)
                {
                    slot.Clips.Clear();
                    slot.Samples.Clear();
                    if (vanilla[d.Vanilla] == null)
                    {
                        notes.Add($"{d.Id}: vanilla {d.Vanilla} (or its clip) not found, silent");
                        continue;
                    }
                    slot.Clips.Add(vanilla[d.Vanilla]);
                    slot.Samples.Add(null);
                    slot.Pitch = d.Pitch;
                    standIns++;
                }
                Apply(slot, 0, 1f);
            }
            Pending = CutsMissing();
            Report = $"{recordings} recording(s), {standIns} vanilla loop(s)" + (Pending ? ", the pass sound is cut next" : string.Empty) +
                     (notes.Count > 0 ? "; " + string.Join("; ", notes) : string.Empty);
        }

        private static Slot Make(PrefabSystem prefabs, LiftSoundDef def, List<string> notes)
        {
            EffectPrefab prefab = ScriptableObject.CreateInstance<EffectPrefab>();
            prefab.name = PrefabName(def.Kind);
            prefab.m_Conditions = new EffectCondition();
            prefab.m_DisableDistanceCulling = true;
            SFX sfx = prefab.AddComponent<SFX>();
            sfx.m_Volume = def.Volume;
            sfx.m_SpatialBlend = 1f;
            sfx.m_Doppler = 0f;             // the camera flies: a doppler shift on a standing motor sounds wrong
            sfx.m_Spread = 30f;
            sfx.m_RolloffMode = AudioRolloffMode.Linear;
            sfx.m_MinMaxDistance = new float2(def.MinM, def.MaxM);
            sfx.m_Loop = def.Loop;
            sfx.m_MixerGroup = MixerGroup.World;   // the game's World slider. It fades out while the game is paused or a menu is open
            sfx.m_Priority = def.Priority;
            sfx.m_FadeTimes = new float2(def.FadeInS, def.FadeOutS);
            sfx.m_RandomStartTime = def.Loop;      // two drives side by side are not in step
            if (!prefabs.AddPrefab(prefab) || !prefabs.TryGetEntity(prefab, out Entity entity))
            {
                notes.Add($"AddPrefab rejected {prefab.name}");
                return null;
            }
            return new Slot { Def = def, Prefab = prefab, Sfx = sfx, Entity = entity };
        }

        private static void ReadRecordings(Slot slot, List<string> notes)
        {
            int most = slot.Def.Loop ? 1 : LiftSoundRules.MaxVariants;
            for (int i = 1; i <= most; i++)
            {
                string file = slot.Def.Id + (i == 1 ? string.Empty : "-" + i) + ".wav";
                float[] samples = ReadFile(file, out int channels, out int rate, out string problem);
                if (samples == null && problem == null)
                    continue;
                if (samples != null && slot.Def.Loop)
                    samples = LiftSoundRules.MakeLoop(samples, channels, rate, CrossS);
                if (samples == null || !(slot.Def.Loop ? LiftSoundRules.Loudness(samples, LoopLoudness, LoopPeak) : LiftSoundRules.Peak(samples, PassPeak)))
                {
                    notes.Add($"{file}: {problem ?? "silent"}, not used");
                    continue;
                }
                Add(slot, samples, channels, rate);
                slot.Recording = true;
                slot.Pitch = 1f;
            }
        }

        /// <summary>The samples of a file in the Sounds folder of the mod. Null with the reason in <paramref name="problem"/>, or without a
        /// reason: there is no such file.</summary>
        internal static float[] ReadFile(string file, out int channels, out int rate, out string problem)
        {
            channels = rate = 0;
            problem = null;
            if (Mod.ModRootPath == null)
                return null;
            string path = Path.Combine(Mod.ModRootPath, Folder, file);
            try
            {
                if (!File.Exists(path))
                    return null;
                if (new FileInfo(path).Length <= MaxFileBytes)
                    return LiftSoundRules.ReadWav(File.ReadAllBytes(path), out channels, out rate, out problem);
                problem = $"over {MaxFileBytes >> 20} MB";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                problem = $"could not be read ({e.GetType().Name})";
            }
            return null;
        }

        private static void Add(Slot slot, float[] samples, int channels, int rate)
        {
            AudioClip clip = MakeClip(slot.Def.Id, samples, channels, rate);
            slot.Clips.Add(clip);
            slot.Samples.Add(samples);
            slot.Watch = clip.loadState == AudioDataLoadState.Loaded;
        }

        internal static AudioClip MakeClip(string id, float[] samples, int channels, int rate)
        {
            AudioClip clip = AudioClip.Create("ski-" + id, samples.Length / channels, channels, rate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;   // the game's unload of unused assets leaves it alone
            clip.SetData(samples, 0);
            return clip;
        }

        /// <summary>A pass sound without a recording. The blast has no stand-in.</summary>
        private static bool WaitsForCut(Slot slot) => slot != null && slot.Def.Vanilla == LiftSoundRules.PassSource && slot.Clips.Count == 0;

        private bool CutsMissing()
        {
            foreach (Slot slot in m_Slots)
                if (WaitsForCut(slot))
                    return true;
            return false;
        }

        /// <summary>Cuts the pass sound once the game has loaded the source clip. Null while it waits, else one log sentence.</summary>
        internal string TryCut(bool lastTry)
        {
            string failed = null;
            if (m_PassSource == null)
                failed = $"vanilla {LiftSoundRules.PassSource} not found";
            else if (m_PassSource.loadState != AudioDataLoadState.Loaded)
            {
                if (!m_PassAsked)
                {
                    m_PassAsked = true;
                    m_PassSource.LoadAudioData();
                }
                if (!lastTry && m_PassSource.loadState != AudioDataLoadState.Failed)
                    return null;
                failed = $"its source clip is {m_PassSource.loadState}";
            }
            if (failed == null)
            {
                int channels = m_PassSource.channels, rate = m_PassSource.frequency;
                var scan = new float[math.min(m_PassSource.samples, (int)(LiftSoundRules.PassScanS * rate)) * channels];
                float[] cut = m_PassSource.GetData(scan, 0) ? LiftSoundRules.CutHit(scan, channels, rate, LiftSoundRules.PassClipS) : null;
                if (cut == null)
                    failed = "its source clip gives no samples";
                else
                    foreach (Slot slot in m_Slots)
                    {
                        if (!WaitsForCut(slot))
                            continue;
                        Add(slot, cut, channels, rate);
                        slot.Pitch = slot.Def.Pitch;
                        Apply(slot, 0, 1f);
                    }
            }
            Pending = false;
            return failed == null ? $"the pass sound is a {LiftSoundRules.PassClipS:F1} s piece of {m_PassSource.name}" : $"no pass sound at the towers: {failed}";
        }

        private static void Apply(Slot slot, int variant, float pitchFactor)
        {
            if (slot.Clips.Count == 0)
                return;
            slot.Sfx.m_AudioClip = slot.Clips[variant];
            slot.Sfx.m_Pitch = slot.Pitch * pitchFactor;
        }

        internal void SetPitch(int kind, float pitch)
        {
            m_Slots[kind].Pitch = pitch;
            Apply(m_Slots[kind], 0, 1f);
        }

        /// <summary>The next pass sounds play another recording and a slightly other pitch.</summary>
        internal void Shuffle(ref Unity.Mathematics.Random random)
        {
            for (int k = 0; k < m_Slots.Length; k++)
                if (m_Slots[k] != null && !m_Slots[k].Def.Loop && m_Slots[k].Clips.Count > 0)
                    Apply(m_Slots[k], random.NextInt(m_Slots[k].Clips.Count), 1f + random.NextFloat(-LiftSoundRules.PassPitchSpread, LiftSoundRules.PassPitchSpread));
        }

        /// <summary>A kind is ready when it has a clip and the game has initialized its prefab (SFX.LateInitialize writes the one row of the
        /// AudioSourceData buffer, and AudioManager picks a random row of it).</summary>
        internal LiftSoundRules.ClipState StateOf(EntityManager em, int kind)
        {
            bool clip = HasClip(kind);
            return LiftSoundRules.StateOf(clip, clip && em.HasBuffer<AudioSourceData>(m_Slots[kind].Entity)
                ? em.GetBuffer<AudioSourceData>(m_Slots[kind].Entity, true).Length : 0);
        }

        /// <summary>False also for a clip that someone destroyed (Unity's null).</summary>
        internal bool HasClip(int kind) => m_Slots[kind] != null && m_Slots[kind].Sfx.m_AudioClip != null;

        /// <summary>The game frees the data of clips that play no more once they pass its memory limit (AudioManager.AudioSourcePool). A clip
        /// of ours has no file to come back from, so its samples are written again. Returns how many were.</summary>
        internal int Refill()
        {
            int filled = 0;
            foreach (Slot slot in m_Slots)
            {
                if (slot == null || !slot.Watch)
                    continue;
                int before = filled;
                for (int i = 0; i < slot.Clips.Count; i++)
                {
                    AudioClip old = slot.Clips[i];
                    if (old == null || old.loadState == AudioDataLoadState.Loaded)
                        continue;
                    slot.Clips[i] = MakeClip(slot.Def.Id, slot.Samples[i], old.channels, old.frequency);
                    filled++;
                }
                if (filled > before)
                    Apply(slot, 0, 1f);
            }
            return filled;
        }
    }
}
