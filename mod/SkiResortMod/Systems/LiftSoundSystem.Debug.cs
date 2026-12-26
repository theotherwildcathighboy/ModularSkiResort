#if SKI_DEV
// Dev builds only (SKI_DEV, SkiResortMod.csproj): the published Release DLL does not contain this file.
// The machine check of the lift sounds for the test bridge (op `sound`, tools/testbridge/Ski/TestBridgeSystem.Sound.cs, by reflection):
//   DevRead   what should sound (voices, near sources, towers) and what does: the Unity sources that hold one of our clips at one of our
//             places, with their real state, volume and level (GetOutputData), and the level at the listener.
//   DevTune   volume, pitch and reach of one kind while the game runs (new starts take them, a running loop takes the volume at once).
//   DevMute   all kinds off or on, for a listening A against B.
// Engine notes: EngineNotes/LiftSoundSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Game.Prefabs.Effects;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftSoundSystem
    {
        private static string N(double x) => double.IsNaN(x) || double.IsInfinity(x) ? "null" : math.abs(x) > 1e9 ? "-1" : Math.Round(x, 4).ToString(CultureInfo.InvariantCulture);

        private static string P(float3 p) => $"[{N(p.x)},{N(p.y)},{N(p.z)}]";

        private static float Level(float[] samples)
        {
            float sum = 0f;
            foreach (float x in samples)
                sum += x * x;
            return math.sqrt(sum / samples.Length);
        }

        public string DevRead()
        {
            m_Handle.Complete();
            float3 camera = m_Camera.TryGetViewer(out _) ? m_Camera.position : float3.zero;
            var at = new List<float3>();
            string report = m_Asset.Report.Replace('"', '\'').Replace('\\', '/');
            var b = new StringBuilder("{");
            b.Append($"\"armed\":{(m_Armed && m_ArmLogged && !m_Disabled ? "true" : "false")},\"report\":\"{report}\",\"camera\":{P(camera)}");
            b.Append($",\"loops\":{m_Loops.Length},\"towers\":{m_Towers.Length},\"passes\":{m_Count[1]},\"refills\":{m_Refills},\"blasts\":{m_BlastsHeard},\"blastsWaiting\":{m_Blasts.Waiting},\"kinds\":[");
            if (m_BlastsHeard > 0)
                at.Add(m_BlastAt);
            for (int k = 0; k < m_Rows.Length; k++)
            {
                SFX sfx = m_Asset.SfxOf(k);
                AudioClip clip = m_Asset.ClipOf(k);
                b.Append($"{(k > 0 ? "," : "")}{{\"kind\":\"{(LiftSoundKind)k}\",\"ready\":{m_Rows[k].Ready},\"clip\":\"{(clip != null ? clip.name : "none")}\",\"seconds\":{N(clip != null ? clip.length : 0)}" +
                         $",\"state\":\"{(clip != null ? clip.loadState.ToString() : "none")}\",\"preload\":{(clip != null && clip.preloadAudioData ? "true" : "false")}" +
                         $",\"volume\":{N(sfx != null ? sfx.m_Volume : 0)},\"pitch\":{N(sfx != null ? sfx.m_Pitch : 0)},\"maxM\":{N(m_Rows[k].MaxM)}}}");
            }
            b.Append("],\"voices\":[");
            int n = 0;
            for (int k = 0; k < m_Rows.Length; k++)
                for (int v = m_Rows[k].First; v < m_Rows[k].First + m_Rows[k].Count; v++)
                    if (m_Voices[v].Key != 0)
                    {
                        at.Add(m_Voices[v].Position);
                        b.Append($"{(n++ > 0 ? "," : "")}{{\"kind\":\"{(LiftSoundKind)k}\",\"at\":{P(m_Voices[v].Position)},\"m\":{N(math.distance(camera, m_Voices[v].Position))}}}");
                    }
            b.Append("],\"near\":[");
            n = 0;
            foreach (LiftSoundRules.Source s in m_Sources.AsArray().ToArray().OrderBy(s => math.distance(camera, s.Position)).Take(12))
                b.Append($"{(n++ > 0 ? "," : "")}{{\"kind\":\"{s.Kind}\",\"on\":{(s.Loop >= 0 ? m_Loops[s.Loop].On : s.On)},\"at\":{P(s.Position)},\"m\":{N(math.distance(camera, s.Position))}}}");
            b.Append("],\"nearTowers\":[");
            n = 0;
            float now = UnityEngine.Time.realtimeSinceStartup;
            foreach (LiftSoundRules.Tower t in m_Towers.AsArray().ToArray().OrderBy(t => math.distance(camera, t.Position)).Take(6))
            {
                at.Add(t.Position);
                b.Append($"{(n++ > 0 ? "," : "")}{{\"kind\":\"{m_Loops[t.Loop].Pass}\",\"at\":{P(t.Position)},\"m\":{N(math.distance(camera, t.Position))},\"passedSecondsAgo\":{N(now - (double)t.LastS)}}}");
            }
            b.Append("],\"playing\":[");
            n = 0;
            int all = 0;
            var ours = new HashSet<AudioClip>(Enumerable.Range(0, m_Rows.Length).Select(k => m_Asset.ClipOf(k)).Where(c => c != null));
            var samples = new float[1024];
            foreach (AudioSource a in UnityEngine.Object.FindObjectsOfType<AudioSource>())
            {
                if (!a.isPlaying)
                    continue;
                all++;
                float3 p = a.transform.position;
                if (a.clip == null || !(ours.Contains(a.clip) || a.clip.name.StartsWith("ski-", StringComparison.Ordinal)) || !at.Any(x => math.distance(x, p) < 1f))
                    continue;   // the vanilla clips play on trams and trains too
                a.GetOutputData(samples, 0);
                b.Append($"{(n++ > 0 ? "," : "")}{{\"clip\":\"{a.clip.name}\",\"at\":{P(p)},\"m\":{N(math.distance(camera, p))},\"volume\":{N(a.volume)},\"pitch\":{N(a.pitch)}" +
                         $",\"virtual\":{(a.isVirtual ? "true" : "false")},\"level\":{N(Level(samples))},\"group\":\"{(a.outputAudioMixerGroup != null ? a.outputAudioMixerGroup.name : "none")}\"}}");
            }
            AudioListener.GetOutputData(samples, 0);
            b.Append($"],\"playingInTheGame\":{all},\"listenerLevel\":{N(Level(samples))}}}");
            return b.ToString();
        }

        public string DevTune(string kind, float volume, float pitch, float maxM)
        {
            m_Handle.Complete();
            int k = (int)(LiftSoundKind)Enum.Parse(typeof(LiftSoundKind), kind, true);
            SFX sfx = m_Asset.SfxOf(k) ?? throw new InvalidOperationException(kind + " has no prefab");
            if (volume >= 0f)
                sfx.m_Volume = math.min(volume, 1f);
            if (pitch > 0f)
                m_Asset.SetPitch(k, math.min(pitch, 3f));
            if (maxM > 0f)
            {
                sfx.m_MinMaxDistance = new float2(math.min(sfx.m_MinMaxDistance.x, maxM * 0.5f), maxM);
                LiftSoundRules.Row row = m_Rows[k];
                row.MaxM = maxM;
                m_Rows[k] = row;
            }
            return DevRead();
        }

        public string DevMute(bool on)
        {
            m_Handle.Complete();
            for (int k = 0; k < m_Rows.Length; k++)
            {
                LiftSoundRules.Row row = m_Rows[k];
                row.Ready = (byte)(!on && m_Asset.StateOf(EntityManager, k) == LiftSoundRules.ClipState.Ready ? 1 : 0);
                m_Rows[k] = row;
            }
            return on ? "{\"muted\":true}" : "{\"muted\":false}";
        }
    }
}
#endif
