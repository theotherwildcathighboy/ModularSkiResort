// The avalanche cannons at work (rules: AvalancheCannonRules.cs, the buildings and their gas: SkiAvalancheCannonSystem).
//   Cover   each trail with a start zone gets the nearest working cannon that reaches it, when a patrol building works in its ski area.
//           Such a trail is controlled like one of the patrol's, on top of the patrol's hectares.
//   Dawn    after the pass a cannon does what the player's blast would do for its trails, without a click and without a row in the hub:
//           the same mornings, the same opening time, the same releases one after the other (SkiHazardSystem.Morning.cs). A trail that
//           opens at the blast's hour gains nothing by a second one, so a save in the middle never pays twice.

using System.Collections.Generic;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private SkiAvalancheCannonSystem m_Cannons;
        private int m_SeenCannons = int.MinValue;
        private readonly List<Entity> m_CannonWorks = new List<Entity>();
        private readonly List<float3> m_CannonAt = new List<float3>();
        private readonly Dictionary<Entity, int> m_CannonOnly = new Dictionary<Entity, int>();   // per ski area: steep trails that only a cannon protects
        private readonly Dictionary<Entity, int> m_CannonOnTime = new Dictionary<Entity, int>();   // this pass: waiting trails that a cannon opens on time

        private void ResetCannons()
        {
            m_SeenCannons = int.MinValue;
            m_CannonOnly.Clear();
        }

        private bool PatrolWorks(Entity gate) => gate != Entity.Null && m_GatePatrols.TryGetValue(gate, out List<PatrolCoverageRules.Patrol> p) && p.Count > 0;

        /// <summary>After the patrol's coverage: the cannon of every trail. True when one changed.</summary>
        private bool TakeCannons()
        {
            m_CannonWorks.Clear();
            m_CannonAt.Clear();
            m_CannonOnly.Clear();
            foreach (SkiAvalancheCannonSystem.Cannon c in m_Cannons.Cannons)
                if (c.On && !c.Destroyed)
                {
                    m_CannonWorks.Add(c.Building);
                    m_CannonAt.Add(c.At);
                }
            bool changed = false;
            foreach (Entity trail in new List<Entity>(m_Memo.Keys))
            {
                TrailMemo m = m_Memo[trail];
                int at = CanSlide(m) && PatrolWorks(m.Gate) ? AvalancheCannonRules.Nearest(m_CannonAt, m.Release, m.ZoneEnd, m.ZoneBottomY) : -1;
                Entity cannon = at < 0 ? Entity.Null : m_CannonWorks[at];
                bool patrol = m_Covered.Contains(trail);
                changed |= m.Cannon != cannon;
                m.Cannon = cannon;
                m.CannonOnly = !patrol && cannon != Entity.Null;
                m.Covered = patrol || m.CannonOnly;
                m_Memo[trail] = m;
                if (m.CannonOnly)
                    m_CannonOnly[m.Gate] = m_CannonOnly.TryGetValue(m.Gate, out int n) ? n + 1 : 1;
            }
            return changed;
        }

        private static bool CanSlide(in TrailMemo m) => m.HasRelease && m.Terrain > 0f;

        /// <summary>The cannons fire for the trails that gain by it now. True: the opening times moved. Adds each trail that waited for
        /// today's control to <paramref name="onTime"/>, per ski area.</summary>
        private bool CannonStep(uint now, int dayKey, Dictionary<Entity, int> onTime)
        {
            double hour = MorningHour;
            if (m_CannonWorks.Count == 0 || !SkiResortSettings.AvalanchesOn || !AvalancheMorningRules.InWindow(hour))
                return false;
            ReadMorningLifts();
            uint from = (uint)AvalancheRules.FrameIn(now, AvalancheMorningRules.FirstBlastHours);
            var shots = new Dictionary<Entity, int>();
            foreach (Entity trail in new List<Entity>(m_Memo.Keys))
            {
                TrailMemo m = m_Memo[trail];
                if (m.Cannon == Entity.Null || !m_MorningOpen.Contains(m.Gate) || !EntityManager.Exists(trail) || PlayerClosedTrail(trail) ||
                    !ReadMorning(trail, m, hour, dayKey, now, out MorningTrail t) || t.HeldFrom != 0 || !(t.Gains || t.Quiet))
                    continue;
                OpenAt(trail, m, t, AvalancheMorningRules.BlastUntil(t.Hz.m_UntilFrame, hour, now), now);
                m_BlastDue.Add(new BlastDue { Trail = trail, From = from, Cannon = m.Cannon });
                m_Cannons.Shot(m.Cannon, m.Gate);
                shots[m.Gate] = shots.TryGetValue(m.Gate, out int n) ? n + 1 : 1;
                if (t.Gains)
                    onTime[m.Gate] = onTime.TryGetValue(m.Gate, out n) ? n + 1 : 1;
                Mod.Log.Info($"Hazard [cannon] {SkiLog.Ent(m.Cannon)} fires for \"{NameOf(trail)}\" at {hour:F2} h, danger {m.H:F2}{(t.Quiet ? ", quiet morning" : "")}");
            }
            foreach (KeyValuePair<Entity, int> area in shots)
                SkiResortDaySystem.Current?.NoteHazardEvent(area.Key, SkiDayEventKind.AvalancheCannon, area.Key, area.Value);
            if (shots.Count > 0)
                m_NextExpiry = (int)now;   // the next update finds the next one that ends
            return shots.Count > 0;
        }

        /// <summary>The mouth of a standing cannon and the way it points, for the puff of its shot. Null without one.</summary>
        private SkiAvalancheCloudSystem.Puff? MouthOf(Entity cannon)
        {
            foreach (SkiAvalancheCannonSystem.Cannon c in m_Cannons.Cannons)
                if (cannon != Entity.Null && c.Building == cannon)
                    return new SkiAvalancheCloudSystem.Puff { At = c.At + math.rotate(c.Turn, AvalancheCannonRules.MuzzleLocal), Turn = c.Turn };
            return null;
        }

        /// <summary>What one cannon does: the trails it reaches, and whether a patrol building works in the ski area of one of them. False while
        /// the hazards do not run.</summary>
        internal static bool CannonUse(float3 at, out int trails, out bool patrol)
        {
            trails = 0;
            patrol = false;
            if (!Live || !Current.m_SeenOn || Current.m_Passes == 0)
                return false;
            foreach (TrailMemo m in Current.m_Memo.Values)
                if (Current.InReach(at, m))
                {
                    trails++;
                    patrol |= Current.PatrolWorks(m.Gate);
                }
            return true;
        }

        private bool InReach(float3 at, in TrailMemo m) =>
            m.Gate != Entity.Null && CanSlide(m) && AvalancheCannonRules.Reaches(at, m.Release, m.ZoneEnd, m.ZoneBottomY);

        /// <summary>The colors of the trails with a start zone for a cannon at <paramref name="at"/> (<paramref name="self"/>: a standing one,
        /// Null = in the hand). <paramref name="gains"/>: the trails that no other cannon reaches.</summary>
        internal static void CannonLooks(float3 at, Entity self, Dictionary<Entity, CoverageLook> into, out int gains)
        {
            into.Clear();
            gains = 0;
            if (!Live || !Current.m_SeenOn)
                return;
            Current.m_Cannons.Read();
            foreach (KeyValuePair<Entity, TrailMemo> kv in Current.m_Memo)
            {
                if (!CanSlide(kv.Value))
                    continue;
                bool other = false;
                foreach (SkiAvalancheCannonSystem.Cannon c in Current.m_Cannons.Cannons)
                    other |= c.Building != self && c.On && !c.Destroyed && Current.InReach(c.At, kv.Value);
                CoverageLook look = CoverageColors.ForCannon(Current.InReach(at, kv.Value), other, self == Entity.Null);
                into[kv.Key] = look;
                gains += look == CoverageLook.ByFirst ? 1 : 0;
            }
        }
    }
}
