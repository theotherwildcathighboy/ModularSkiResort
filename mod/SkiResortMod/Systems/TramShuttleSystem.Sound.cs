// What LiftSoundSystem needs from the aerial trams: the drive at the base station and the two cabins on their ropes, while they travel.
// Read on the main thread each frame, after this system's move pass in Modification4B. Nothing here writes.
// Engine notes: EngineNotes/LiftSoundSystem.md

using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TramShuttleSystem
    {
        private const float SoundReachM = 150f;   // a tram farther from the camera than this (its box) gives no source

        /// <summary>Appends the sources of every traveling tram near the camera. Returns whether it added one.</summary>
        internal bool AppendSoundSources(float3 camera, NativeList<LiftSoundRules.Source> into)
        {
            if (m_Disabled || !m_InGame)
                return false;   // after a throw the cabins stand where they are
            bool any = false;
            for (int r = 0; r < m_Runs.Count; r++)
            {
                Run run = m_Runs[r];
                if (run.State != ShuttleState.Running || (run.Leg != ShuttleLeg.Up && run.Leg != ShuttleLeg.Down))
                    continue;
                float3 baseAt = 0.5f * (run.Sh.m_A.m_BaseEnd + run.Sh.m_B.m_BaseEnd), topAt = 0.5f * (run.Sh.m_A.m_TopEnd + run.Sh.m_B.m_TopEnd);
                float sag = 0.5f * math.distance(baseAt.xz, topAt.xz) * 0.2f;   // the ropes hang under the straight line
                float3 low = math.min(baseAt, topAt), high = math.max(baseAt, topAt);
                low.y -= sag;
                if (LiftMoverMath.BoxDistance(camera, low, high) > SoundReachM)
                    continue;
                any = true;
                into.Add(new LiftSoundRules.Source
                {
                    Position = baseAt, Key = LiftSoundSystem.KeyOf(run.Base, LiftSoundSystem.SlotTram), Loop = -1, Kind = LiftSoundKind.DriveTram, On = 1,
                });
                for (int c = 0; c < 2; c++)
                {
                    if (run.Cabin[c] == Entity.Null || !(run.Drop[c] > 0f))
                        continue;
                    LiftLoopCache.Sample(c == 0 ? run.Sh.m_A : run.Sh.m_B, run.S[c], out float3 rope, out _);
                    into.Add(new LiftSoundRules.Source
                    {
                        Position = rope, Key = LiftSoundSystem.KeyOf(run.Cabin[c], LiftSoundSystem.SlotCabin), Loop = -1, Kind = LiftSoundKind.CabinRoll, On = 1,
                    });
                }
            }
            return any;
        }
    }
}
