// The bang of an avalanche blast, by the patrol or by a cannon: when one is heard and how many. LiftSoundSystem.Blast.cs plays it, the row
// LiftSoundKind.Blast of LiftSoundRules.Table has its volume and reach.
// Pure file (System + Unity.Mathematics), linked into tests/LiftBatch (LiftSoundTests, LS394-*). Engine notes: EngineNotes/LiftSoundSystem.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The bangs on their way to the camera. The clock counts real seconds while the city runs, as the clips do: at a higher game
    /// speed more blasts fall into a second, and the ones too many are left out.</summary>
    public sealed class BlastSoundRules
    {
        public const double SoundMps = 340.0;   // the bang comes later from far away, like the thunder of the game
        public const double GapS = 1.1;         // at least so long between two bangs: a series, never one wall of sound
        public const double GapStepS = 0.35;    // the next gap is longer by this, up to two times, so the series has no beat
        public const int MostWaiting = 3;

        private readonly List<(float3 At, double DueS)> m_Waiting = new List<(float3, double)>();
        private double m_LastS = double.NegativeInfinity;
        private int m_Count;

        public int Waiting => m_Waiting.Count;

        /// <summary>A blast at <paramref name="at"/>. False: nobody hears it, because it is too far away or too many come at once.</summary>
        public bool Add(float3 at, float3 camera, float reachM, double nowS)
        {
            float far = math.distance(at, camera);
            if (!(far < reachM) || m_Waiting.Count >= MostWaiting)
                return false;
            double due = math.max(nowS + far / SoundMps, m_LastS + GapS + GapStepS * (m_Count++ % 3));
            m_LastS = due;
            m_Waiting.Add((at, due));
            return true;
        }

        /// <summary>The bang that is heard now, one a call. The list is in the order of the times.</summary>
        public bool Next(double nowS, out float3 at)
        {
            at = default;
            if (m_Waiting.Count == 0 || m_Waiting[0].DueS > nowS)
                return false;
            at = m_Waiting[0].At;
            m_Waiting.RemoveAt(0);
            return true;
        }

        public void Clear()
        {
            m_Waiting.Clear();
            m_LastS = double.NegativeInfinity;
            m_Count = 0;
        }
    }
}
