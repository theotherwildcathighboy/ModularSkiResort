// The avalanche morning in the city (rules: AvalancheMorningRules.cs): the rows the hub shows, the player's choice and the visible blasts.
//   The rows    one per ski area in its open season, with a lift the player left open, that has trails under today's control, or
//               dangerous trails without a patrol. Made after every pass and at every update while one stands.
//   The choice  moves the until frames of those trails (saved in SkiTrailHazard) and is saved on the Welcome Sign (SkiSetting).
//               So a save in the middle keeps both, and a blast is never paid twice.
//   The blasts  the controlled release of SkiHazardSystem.Look.cs, longer, one trail after the other. Memory only, a look and a sound.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.City;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>One area's avalanche morning as the hub shows it (bindings.ts AvalancheMorning). Minutes are clock minutes, -1 = none.</summary>
    internal struct AvalancheMorning : IEquatable<AvalancheMorning>
    {
        public Entity Sign, Trail;       // Trail: the one with the highest danger
        public MorningChoice Choice;
        public int Danger, NewCm;        // the area's danger word 0..4 and the new snow behind it
        public int Trails;               // that wait, or that no patrol covers
        public int OpenMin;              // the first one opens then without a choice; -1 = at once
        public int BlastMin;             // they open then after a blast; -1 = a blast does not help now
        public int Cost;
        public bool Later;               // Wait: some open much later than the first
        public bool CanPay;

        public bool Equals(AvalancheMorning o) =>
            Sign == o.Sign && Trail == o.Trail && Choice == o.Choice && Danger == o.Danger && NewCm == o.NewCm && Trails == o.Trails && OpenMin == o.OpenMin &&
            BlastMin == o.BlastMin && Cost == o.Cost && Later == o.Later && CanPay == o.CanPay;
    }

    public sealed partial class SkiHazardSystem
    {
        private struct MorningArea
        {
            public Entity Trail, Bare;
            public double H, BareH, FirstHour, LastHour;
            public int Trails, Uncovered;
            public MorningChoice Choice;
        }

        private readonly List<AvalancheMorning> m_Mornings = new List<AvalancheMorning>(), m_MorningsNew = new List<AvalancheMorning>();
        private readonly Dictionary<Entity, MorningArea> m_MorningAreas = new Dictionary<Entity, MorningArea>();
        private readonly Dictionary<Entity, double> m_AreaNewCm = new Dictionary<Entity, double>();   // of the trail that sets m_AreaDanger
        private readonly List<SkiLiftChargeSystem.LiftStaffRow> m_MorningLifts = new List<SkiLiftChargeSystem.LiftStaffRow>();
        private readonly HashSet<Entity> m_MorningOpen = new HashSet<Entity>();
        private readonly List<Entity> m_BlastDue = new List<Entity>();
        private Entity m_BlastNow;       // the trail that BlastTick releases: ControlStep leaves a blasted area's other trails to it
        private uint m_BlastFrom;
        private bool m_MorningDue;
        private SkiSeasonSystem m_MorningSeasons;
        private SkiLiftChargeSystem m_MorningCharge;
        private SkiGuestCounterSystem m_MorningCounter;
        private CitySystem m_MorningCity;

        /// <summary>The hub's rows, and a number that moves with them. Main thread.</summary>
        internal IReadOnlyList<AvalancheMorning> Mornings => m_Mornings;
        internal int MorningRevision { get; private set; }

        private void ResetMorning()
        {
            m_BlastDue.Clear();
            m_BlastNow = Entity.Null;
            m_MorningDue = false;
            m_AreaNewCm.Clear();
            ClearMornings();
        }

        private void ClearMornings()
        {
            if (m_Mornings.Count > 0)
                MorningRevision++;
            m_Mornings.Clear();
        }

        private void MorningTick(uint now)
        {
            if (m_BlastDue.Count > 0)
                BlastTick(now);
            if (!m_MorningDue && m_Mornings.Count == 0)
                return;
            m_MorningDue = false;
            RefreshMornings(now);
        }

        private double MorningHour => SkiDayRules.HourOf(m_Time.normalizedTime);

        private int MorningDay => SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);

        private MorningChoice MorningChoiceOf(Entity sign, int dayKey) =>
            EntityManager.TryGetSetting(sign, SkiSetting.AvalancheMorning, out int saved) ? AvalancheMorningRules.ChoiceOf(saved, dayKey) : MorningChoice.None;

        /// <summary>The trail waits for today's control: closed by it, not by the player, and without debris.</summary>
        private bool MorningWaits(Entity trail, int dayKey, uint now, out SkiTrailHazard hz) =>
            EntityManager.TryGetComponent(trail, out hz) &&   // perf-sync-ok: only the main thread writes this type
            (hz.m_Flags & AvalancheRules.FlagControlToday) != 0 && hz.m_DayKey == dayKey &&
            AvalancheRules.ReasonOf(hz.State, now) == HazardReason.Control && !PlayerClosedTrail(trail);

        private bool PlayerClosedTrail(Entity trail) => EntityManager.TryGetComponent(trail, out SkiTrail t) && (t.m_Flags & HazardRules.FlagPlayerClosed) != 0;

        /// <summary>The hour the trail opens without a choice: as its until frame says, or after "stay closed" by its danger now.</summary>
        private double MorningWaitHour(Entity trail, in TrailMemo m, in SkiTrailHazard hz, MorningChoice choice, double hour, uint now)
        {
            if (choice != MorningChoice.Closed)
                return hour + (int)((uint)hz.m_UntilFrame - now) / AvalancheRules.FramesPerHour;
            bool experts = m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row) && row.Band == (sbyte)SlopeBand.DoubleBlack;
            return AvalancheRules.MorningOpenHour(m.H, m_AreaDanger.TryGetValue(m.Gate, out double areaH) ? areaH : double.NaN, experts);
        }

        private void RefreshMornings(uint now)
        {
            m_MorningsNew.Clear();
            m_MorningAreas.Clear();
            double hour = MorningHour;
            int dayKey = MorningDay;
            if (SkiResortSettings.AvalanchesOn && AvalancheMorningRules.InWindow(hour))
                foreach (KeyValuePair<Entity, TrailMemo> kv in m_Memo)
                    AddMorningTrail(kv.Key, kv.Value, hour, dayKey, now);
            if (m_MorningAreas.Count > 0)
                ReadMorningLifts();
            foreach (KeyValuePair<Entity, MorningArea> kv in m_MorningAreas)
                if (m_MorningOpen.Contains(kv.Key))
                    m_MorningsNew.Add(MorningRow(kv.Key, kv.Value, hour, now));
            bool same = m_MorningsNew.Count == m_Mornings.Count;
            for (int i = 0; same && i < m_Mornings.Count; i++)
                same = m_MorningsNew[i].Equals(m_Mornings[i]);
            if (same)
                return;
            m_Mornings.Clear();
            m_Mornings.AddRange(m_MorningsNew);
            MorningRevision++;
        }

        private void AddMorningTrail(Entity trail, in TrailMemo m, double hour, int dayKey, uint now)
        {
            if (m.Gate == Entity.Null || !EntityManager.Exists(trail))
                return;
            bool waits = MorningWaits(trail, dayKey, now, out SkiTrailHazard hz);
            bool bare = !waits && !m.Covered && m.H >= AvalancheRules.ControlAt && !PlayerClosedTrail(trail);
            if (!waits && !bare)
                return;
            if (!m_MorningAreas.TryGetValue(m.Gate, out MorningArea a))
                a = new MorningArea { FirstHour = double.MaxValue, Choice = MorningChoiceOf(m.Gate, dayKey) };
            if (bare)
            {
                if (a.Uncovered++ == 0 || m.H > a.BareH)
                {
                    a.Bare = trail;
                    a.BareH = m.H;
                }
            }
            else
            {
                double open = MorningWaitHour(trail, m, hz, a.Choice, hour, now);
                a.FirstHour = Math.Min(a.FirstHour, open);
                a.LastHour = Math.Max(a.LastHour, open);
                if (a.Trails++ == 0 || m.H > a.H)
                {
                    a.Trail = trail;
                    a.H = m.H;
                }
            }
            m_MorningAreas[m.Gate] = a;
        }

        /// <summary>The areas where a skier can come today: the season is open and the player left a lift open.</summary>
        private void ReadMorningLifts()
        {
            m_MorningOpen.Clear();
            m_MorningSeasons ??= World.GetExistingSystemManaged<SkiSeasonSystem>();
            m_MorningCharge ??= World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            if (m_MorningSeasons == null || m_MorningCharge == null)
                return;
            m_MorningCharge.CopyLiftStaff(m_MorningLifts);
            foreach (SkiLiftChargeSystem.LiftStaffRow lift in m_MorningLifts)
                if (!lift.PlayerClosed && lift.Sign != Entity.Null && m_MorningSeasons.IsOpen(lift.Sign))
                    m_MorningOpen.Add(lift.Sign);
        }

        private AvalancheMorning MorningRow(Entity sign, in MorningArea a, double hour, uint now)
        {
            var row = new AvalancheMorning
            {
                Sign = sign, Choice = a.Choice, OpenMin = -1, BlastMin = -1,
                Danger = m_AreaDanger.TryGetValue(sign, out double h) ? (int)AvalancheRules.LevelOf(h) : -1,
                NewCm = m_AreaNewCm.TryGetValue(sign, out double cm) ? (int)Math.Round(cm) : 0,
            };
            if (a.Trails == 0)
            {
                row.Choice = MorningChoice.NoPatrol;
                row.Trail = a.Bare;
                row.Trails = a.Uncovered;
                return row;
            }
            row.Trail = a.Trail;
            row.Trails = a.Trails;
            if (a.FirstHour > hour)
                row.OpenMin = (int)Math.Round(a.FirstHour * 60.0) % 1440;
            row.Later = a.LastHour - a.FirstHour >= AvalancheMorningRules.MinGainHours;
            row.Cost = AvalancheMorningRules.Cost(a.Trails);
            if (a.Choice != MorningChoice.Blast && AvalancheMorningRules.BlastHelps(hour, a.LastHour))
            {
                row.BlastMin = (int)Math.Round(AvalancheMorningRules.BlastOpenHour(hour) * 60.0);
                row.CanPay = MorningMoney(out PlayerMoney money) && money.money >= row.Cost;
            }
            return row;
        }

        private bool MorningMoney(out PlayerMoney money)
        {
            m_MorningCity ??= World.GetExistingSystemManaged<CitySystem>();
            money = default;
            return m_MorningCity != null && m_MorningCity.City != Entity.Null &&
                   EntityManager.TryGetComponent(m_MorningCity.City, out money);   // perf-sync-ok: once per update while a blast is on offer, and a click
        }

        /// <summary>The player's choice for the area of <paramref name="sign"/>. Works while the game is paused. <paramref name="why"/>: what it did, or why not.</summary>
        internal bool ChooseMorning(Entity sign, MorningChoice next, out string why)
        {
            if (!m_Armed || m_Disabled || !m_SeenOn || m_Passes == 0)
            {
                why = "the hazards do not run";
                return false;
            }
            uint now = m_Simulation.frameIndex;
            RefreshMornings(now);
            int at = m_Mornings.FindIndex(r => r.Sign == sign);
            AvalancheMorning row = at < 0 ? default : m_Mornings[at];
            if (at < 0 || !AvalancheMorningRules.CanChoose(row.Choice, next, row.BlastMin >= 0))
            {
                why = at < 0 ? "no trail waits for the patrol" : $"{next} is not possible after {row.Choice}";
                return false;
            }
            double hour = MorningHour;
            int dayKey = MorningDay;
            if (next == MorningChoice.Blast && !PayBlast(sign, row.Cost))
            {
                why = $"the city does not have {row.Cost}";
                return false;
            }
            bool changed = false;
            foreach (KeyValuePair<Entity, TrailMemo> kv in m_Memo)
            {
                if (kv.Value.Gate != sign || !MorningWaits(kv.Key, dayKey, now, out SkiTrailHazard hz))
                    continue;
                HazardState s = hz.State;
                s.UntilFrame = AvalancheMorningRules.UntilFrame(row.Choice, next, s.UntilFrame, MorningWaitHour(kv.Key, kv.Value, hz, row.Choice, hour, now), hour, now);
                EntityManager.SetComponentData(kv.Key, hz.WithState(s));   // perf-sync-ok: a click, a few trails; only the main thread writes this type
                changed |= SetReason(kv.Key, AvalancheRules.ReasonOf(s, now), kv.Value.H, kv.Value.Covered);
                if (next == MorningChoice.Blast && kv.Value.HasRelease)
                    m_BlastDue.Insert(kv.Key == row.Trail ? 0 : m_BlastDue.Count, kv.Key);   // "Watch" looks at the first one
            }
            EntityManager.SetSetting(sign, SkiSetting.AvalancheMorning, AvalancheMorningRules.Pack(dayKey, next));   // perf-sync-ok: only on the player's click, once a morning
            if (next == MorningChoice.Blast)
            {
                m_BlastFrom = (uint)AvalancheRules.FrameIn(now, AvalancheMorningRules.FirstBlastHours);
                SkiResortDaySystem.Current?.NoteHazardEvent(sign, SkiDayEventKind.AvalancheBlast, sign, row.Trails);
            }
            m_NextExpiry = (int)now;   // the next update finds the next one that ends
            Published();               // the opening times moved
            RefreshMornings(now);
            why = $"{next}, {row.Trails} trail(s), {hour:F2} h" + (changed ? ", opened at once" : "");
            Mod.Log.Info($"Hazard [morning] ski area {SkiLog.Ent(sign)}: {why}" + (next == MorningChoice.Blast ? $", {row.Cost} paid" : ""));
            return true;
        }

        private bool PayBlast(Entity sign, int cost)
        {
            if (!MorningMoney(out PlayerMoney money) || money.money < cost)
                return false;
            money.Subtract(cost);
            EntityManager.SetComponentData(m_MorningCity.City, money);   // perf-sync-ok: only on the player's click, once a morning
            m_MorningCounter ??= World.GetExistingSystemManaged<SkiGuestCounterSystem>();
            m_MorningCounter?.Ledger.AddRunUpkeep(new EntityRef(sign.Index, sign.Version), cost);
            return true;
        }

        /// <summary>One release per update, never with people on the trail, and while a cloud is free for it: the clouds end long before the
        /// trails open. In the last half hour a release comes without its cloud.</summary>
        private void BlastTick(uint now)
        {
            if ((int)(now - m_BlastFrom) < 0)
                return;
            int dayKey = MorningDay;
            bool room = SkiAvalancheCloudSystem.Current?.HasRoom ?? true;
            for (int i = 0; i < m_BlastDue.Count; i++)
            {
                Entity trail = m_BlastDue[i];
                if (!m_Memo.TryGetValue(trail, out TrailMemo m) || !EntityManager.Exists(trail) || !MorningWaits(trail, dayKey, now, out SkiTrailHazard hz))
                {
                    m_BlastDue.RemoveAt(i--);   // gone, open or closed by the player
                    continue;
                }
                if ((!room && HoursLeft(hz.m_UntilFrame, now) > 0.5f) || m_Carriers.CarriersOn(trail) != 0)
                    continue;
                m_BlastDue.RemoveAt(i);
                m_ControlLook.Remove(trail);   // the blast takes the place of the small release
                m_BlastNow = trail;
                ControlStep(trail, m, now, MorningHour, dayKey);
                m_BlastNow = Entity.Null;
                return;
            }
        }
    }
}
