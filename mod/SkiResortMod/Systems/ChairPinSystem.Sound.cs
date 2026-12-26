// What LiftSoundSystem needs from the loop cache: per loop its lift type, its two stations, its towers, and the carriers' places along the
// rope. Read on the main thread at a loop cache build only, right after this system in Modification4B. Nothing here writes.
// Engine notes: EngineNotes/LiftSoundSystem.md

using System.Collections.Generic;
using Colossal.Entities;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        internal struct SoundLoop
        {
            public string LiftTypeId;
            public Entity Base, Top;
            public float3 BaseAt, TopAt;     // the wheels, or a point above the station that has none
            public bool HasBase, HasTop;
            public double Length, PhaseM;    // a carrier's place = its offset + the phase, modulo the length
        }

        private const float SoundDriveUpM = 4f;   // a station without a wheel row: the drive is about this far above its floor
        private readonly List<long> m_SoundOwners = new List<long>();
        private readonly List<double> m_SoundStarts = new List<double>();
        private readonly List<double> m_SoundTowers = new List<double>();

        internal int SoundLoops => m_LoopCache.m_Loops.Count;

        /// <summary>One loop. <paramref name="offsets"/> gets its carriers' offsets, <paramref name="towers"/> each tower's place along the
        /// loop and in the world (both sides of a tower are two places).</summary>
        internal SoundLoop ReadSoundLoop(int loop, List<double> offsets, List<(double S, float3 At)> towers)
        {
            offsets.Clear();
            towers.Clear();
            LiftLoopCache.Loop l = m_LoopCache.m_Loops[loop];
            bool held = m_HeldLoopCount > 0 && loop < m_HoldByLoop.Count && m_HoldByLoop[loop].Held;
            var row = new SoundLoop
            {
                LiftTypeId = SkiCatalog.LiftByIndex(l.m_TypeIndex)?.Id,
                Base = l.m_BaseStation,
                Top = l.m_TopStation,
                Length = l.m_Length,
                PhaseM = PhaseOf(l, held ? m_HoldByLoop[loop].FrozenTimeS : TimeS()),
            };
            row.HasBase = SoundPlace(l.m_BaseStation, out row.BaseAt);
            row.HasTop = SoundPlace(l.m_TopStation, out row.TopAt);
            if (l.m_Offsets.Count == l.m_Chairs.Count)
                offsets.AddRange(l.m_Offsets);
            m_SoundOwners.Clear();
            m_SoundStarts.Clear();
            foreach (LiftLoopCache.Segment s in l.m_Segments)
            {
                m_SoundOwners.Add(s.m_IsArc || s.m_Owner == Entity.Null ? 0L : s.m_Owner.Index + 1L);
                m_SoundStarts.Add(s.m_CumStart);
            }
            LiftSoundRules.TowersOf(m_SoundOwners, m_SoundStarts, l.m_Length, m_SoundTowers);
            foreach (double s in m_SoundTowers)
            {
                LiftLoopCache.Sample(l, s, out float3 at, out _);
                towers.Add((s, at));
            }
            return row;
        }

        private bool SoundPlace(Entity station, out float3 at)
        {
            if (WheelWorld(station, out at))
                return true;
            if (station == Entity.Null || !EntityManager.TryGetComponent(station, out Transform transform))
                return false;
            at = transform.m_Position + new float3(0f, SoundDriveUpM, 0f);
            return true;
        }
    }
}
