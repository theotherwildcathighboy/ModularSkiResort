// The avalanche cannons at work (rules: AvalancheCannonRules.cs, the buildings and their gas: SkiAvalancheCannonSystem).
//   Cover   each trail with a start zone gets the nearest working cannon that reaches it, when a patrol building works in its ski area.
//   Dawn    after the pass a cannon does what the player's blast would do for its trails, without a click and without a row in the hub:
//           the same opening time, the same releases one after the other (SkiHazardSystem.Morning.cs).
//   Shot    BlastTick releases it. Then the gas is booked. A trail that opens at the blast's hour gains nothing by a second one.

using System.Collections.Generic;
using Colossal.Entities;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private SkiAvalancheCannonSystem m_Cannons;
        private OffSeasonStaffSystem m_CannonOffSeason;
        private int m_SeenCannons = int.MinValue;
        private readonly List<Entity> m_CannonWorks = new List<Entity>();
        private readonly List<float3> m_CannonAt = new List<float3>();
        private readonly Dictionary<Entity, int> m_CannonOnly = new Dictionary<Entity, int>();   // per ski area: steep trails that only a cannon protects
        private readonly Dictionary<Entity, int> m_CannonOnTime = new Dictionary<Entity, int>();   // this pass: trails that came under control and that a cannon opens on time
        private readonly Dictionary<Entity, int> m_CannonShots = new Dictionary<Entity, int>();   // per ski area: the shots of this morning that the ledger does not have yet
        private readonly HashSet<Entity> m_ControlledNow = new HashSet<Entity>();   // the trails that came under control in this pass
        private readonly List<float3> m_CannonNear = new List<float3>();

        private void ResetCannons()
        {
            m_SeenCannons = int.MinValue;
            m_CannonOnly.Clear();
            m_CannonShots.Clear();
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
                int at = CanSlide(m) && PatrolWorks(m.Gate) ? AvalancheCannonRules.Nearest(m_CannonAt, m.Release, m.ZoneEnd, m.ZoneTopY) : -1;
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

        /// <summary>A shot of this hour is done before the first chair. Reads the open areas for CannonFiresFor.</summary>
        private bool CannonsCanFire(double hour)
        {
            if (m_CannonWorks.Count == 0 || !SkiResortSettings.AvalanchesOn || !AvalancheMorningRules.QuietWindow(hour))
                return false;
            ReadMorningLifts();
            return true;
        }

        private bool CannonFiresFor(Entity trail, in TrailMemo m) => m_MorningOpen.Contains(m.Gate) && !PlayerClosedTrail(trail);

        /// <summary>The cannons fire for the trails that gain by it now, and for each one that only a cannon protects and that came under control in this
        /// pass. True: the opening times moved. Adds the trails that this pass counted as late to <paramref name="onTime"/>, per ski area.</summary>
        private bool CannonStep(uint now, int dayKey, Dictionary<Entity, int> onTime)
        {
            double hour = MorningHour;
            if (m_CannonWorks.Count == 0 || !SkiResortSettings.AvalanchesOn || !AvalancheMorningRules.InWindow(hour))
                return false;
            ReadMorningLifts();
            uint from = (uint)AvalancheRules.FrameIn(now, AvalancheMorningRules.FirstBlastHours);
            bool any = false;
            foreach (Entity trail in new List<Entity>(m_Memo.Keys))
            {
                TrailMemo m = m_Memo[trail];
                if (m.Cannon == Entity.Null || IsHeld(trail) || !m_MorningOpen.Contains(m.Gate) || !EntityManager.Exists(trail) || PlayerClosedTrail(trail))
                    continue;
                bool decided = m.CannonOnly && m_ControlledNow.Contains(trail);
                if (!ReadMorning(trail, m, hour, dayKey, now, out MorningTrail t) || t.HeldFrom != 0 || !(t.Gains || t.Quiet || (decided && t.Waits)))
                {
                    if (decided)
                        NotFired(trail);   // a slide from another trail reached it in this pass
                    continue;
                }
                OpenAt(trail, m, t, AvalancheMorningRules.BlastUntil(t.Hz.m_UntilFrame, hour, now), now);
                m_BlastDue.Add(new BlastDue { Trail = trail, Area = m.Gate, From = from, Cannon = m.Cannon });
                any = true;
                if (t.Gains && !m.CannonOnly && m_ControlledNow.Contains(trail))
                    onTime[m.Gate] = onTime.TryGetValue(m.Gate, out int n) ? n + 1 : 1;
                Mod.Log.Info($"Hazard [cannon] {SkiLog.Ent(m.Cannon)} will fire for \"{NameOf(trail)}\" at {hour:F2} h, danger {m.H:F2}{(t.Quiet ? ", quiet morning" : "")}");
            }
            if (any)
                m_NextExpiry = (int)now;   // the next update finds the next one that ends
            return any;
        }

        /// <summary>The shot went off: the gas, the cannon's count, and one more for the ledger.</summary>
        private void Fired(Entity cannon, Entity area)
        {
            m_Cannons.Shot(cannon, area);
            m_CannonShots[area] = m_CannonShots.TryGetValue(area, out int n) ? n + 1 : 1;
        }

        /// <summary>The trail's hour came before the shot (people were below it), or a slide did: a trail that only a cannon protects closes today as a bare one does.</summary>
        private void NotFired(Entity trail)
        {
            if (!m_Memo.TryGetValue(trail, out TrailMemo m) || !m.CannonOnly || !EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
                return;
            if (!CannonDayRules.ControlledOn(hz.State, MorningDay))
                return;
            HazardState s = CannonDayRules.NoShot(hz.State);
            EntityManager.SetComponentData(trail, hz.WithState(s));   // perf-sync-ok: a rare case, one trail; only the main thread writes this type
            if (SetReason(trail, AvalancheRules.ReasonOf(s, m_Simulation.frameIndex), m.H, m.Covered))
                Published();
            Mod.Log.Info($"Hazard [cannon] no shot for \"{NameOf(trail)}\" this morning");
        }

        /// <summary>One line of the ledger for each ski area, after its last shot of the morning.</summary>
        private void NoteCannonShots()
        {
            foreach (KeyValuePair<Entity, int> area in new List<KeyValuePair<Entity, int>>(m_CannonShots))
                if (!m_BlastDue.Exists(d => d.Cannon != Entity.Null && d.Area == area.Key))
                {
                    m_CannonShots.Remove(area.Key);
                    SkiResortDaySystem.Current?.NoteHazardEvent(area.Key, SkiDayEventKind.AvalancheCannon, area.Key, area.Value);
                }
        }

        /// <summary>The mouth of a standing cannon and the way it points, for the puff of its shot. Null without one.</summary>
        private SkiAvalancheCloudSystem.Puff? MouthOf(Entity cannon)
        {
            foreach (SkiAvalancheCannonSystem.Cannon c in m_Cannons.Cannons)
                if (cannon != Entity.Null && c.Building == cannon)
                    return new SkiAvalancheCloudSystem.Puff { At = c.At + math.rotate(c.Turn, AvalancheCannonRules.MuzzleLocal), Turn = c.Turn };
            return null;
        }

        /// <summary>What the cannon <paramref name="self"/> does (Null = the one in the hand; a switched-off one counts as if it were on). It asks what
        /// TakeCannons asks, of the cannons that stand now, and counts a patrol building that rests for the season. False while the hazards do not run.</summary>
        internal static bool CannonUse(Entity self, float3 at, quaternion turn, out CannonWork work)
        {
            work = default;
            SkiHazardSystem s = Current;
            if (!Live || !s.m_SeenOn || s.m_Passes == 0)
                return false;
            s.m_Cannons.Read();
            s.m_CannonOffSeason ??= s.World.GetExistingSystemManaged<OffSeasonStaffSystem>();
            List<float3> all = s.m_CannonNear;
            all.Clear();
            int own = -1;
            foreach (SkiAvalancheCannonSystem.Cannon c in s.m_Cannons.Cannons)
            {
                if (c.Building == self)
                    own = all.Count;
                if (c.Building == self || (c.On && !c.Destroyed))
                    all.Add(c.At);
            }
            if (own < 0)
            {
                own = all.Count;
                all.Add(at);
            }
            float2 front = math.forward(turn).xz;
            work.Behind = true;
            foreach (TrailMemo m in s.m_Memo.Values)
            {
                if (m.Gate == Entity.Null || !CanSlide(m) || AvalancheCannonRules.DistanceM(at.xz, m.Release, m.ZoneEnd) > AvalancheCannonRules.ReachM)
                    continue;
                if (!AvalancheCannonRules.Above(at, m.ZoneTopY))
                {
                    work.Low++;
                    continue;
                }
                work.Reached++;
                work.Behind &= AvalancheCannonRules.Behind(at.xz, front, m.Release, m.ZoneEnd);
                if (!s.PatrolWorks(m.Gate) && !s.m_Attraction.PatrolRests(m.Gate, s.m_CannonOffSeason))
                    continue;
                work.Patrolled++;
                if (AvalancheCannonRules.Nearest(all, m.Release, m.ZoneEnd, m.ZoneTopY) == own)
                    work.Own++;
            }
            work.Behind &= work.Reached > 0;
            return true;
        }

        private bool InReach(float3 at, in TrailMemo m) =>
            m.Gate != Entity.Null && CanSlide(m) && AvalancheCannonRules.Reaches(at, m.Release, m.ZoneEnd, m.ZoneTopY);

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
