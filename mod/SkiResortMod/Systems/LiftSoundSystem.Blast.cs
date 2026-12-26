// The bang of an avalanche blast, by the patrol or by a cannon. It shares the clips, the prefabs and the mixer group of the lift sounds:
// one more one shot of the table (LiftSoundKind.Blast), with its own times (BlastSoundRules). Nothing of it is saved.
// Engine notes: EngineNotes/LiftSoundSystem.md (Blast)

using Game.Effects;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftSoundSystem
    {
        private readonly BlastSoundRules m_Blasts = new BlastSoundRules();
        private SimulationSystem m_Simulation;
        private double m_BlastClockS;   // stands while the city is paused: a blast waits for the city, as its cloud does
        private int m_BlastsHeard;
        private float3 m_BlastAt;

        /// <summary>A blast goes off now at <paramref name="at"/> (SkiHazardSystem, main thread). Its bang comes with the time the sound takes.</summary>
        internal void Blast(float3 at)
        {
            if (m_Armed && !m_Disabled && m_Camera.TryGetViewer(out _))
                m_Blasts.Add(at, m_Camera.position, m_Rows[(int)LiftSoundKind.Blast].MaxM, m_BlastClockS);
        }

        private void ClearBlasts()
        {
            m_Blasts.Clear();
            m_BlastClockS = 0.0;
            m_BlastsHeard = 0;
        }

        /// <summary>Whether a bang is heard in this frame, and where.</summary>
        private bool NextBlast()
        {
            m_Simulation ??= World.GetExistingSystemManaged<SimulationSystem>();
            if (m_Simulation.selectedSpeed > 0f)
                m_BlastClockS += UnityEngine.Time.deltaTime;
            if (m_Blasts.Waiting > 0 && !(SkiResortSettings.MountainHazardsOn && SkiResortSettings.AvalanchesOn))
                m_Blasts.Clear();
            return m_Blasts.Next(m_BlastClockS, out m_BlastAt);
        }

        /// <summary>After the last change of a clip in this frame.</summary>
        private void PlayBlast()
        {
            const int Kind = (int)LiftSoundKind.Blast;
            if (m_Rows[Kind].Ready == 0)
                return;
            SourceUpdateData audio = m_Audio.GetSourceUpdateData(out JobHandle deps);
            deps.Complete();   // perf-sync-ok: at most one bang a second, on the mornings with a blast
            audio.AddTemp(m_KindPrefabs[Kind], new Transform(m_BlastAt, quaternion.identity));
            m_BlastsHeard++;
        }
    }
}
