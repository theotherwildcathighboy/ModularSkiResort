// The avalanche morning in the city (rules: AvalancheMorningRules.cs): the rows the hub shows, the player's choice and the visible blasts.
//   The rows    one per ski area in its open season, with a lift the player left open: trails under today's control, dangerous trails
//               without a patrol, or trails that will close later today (a quiet morning). Made after every pass and while one stands.
//   The choice  moves the until frames of those trails (saved in SkiTrailHazard) and is saved on the Welcome Sign (SkiSetting). A trail that
//               stays closed keeps the frame it would open at. So a save in the middle keeps all, and a blast is never paid twice.
//   A trail with a working cannon is not in the rows (SkiHazardSystem.Cannon.cs).
//   The blasts  the controlled release of SkiHazardSystem.Look.cs, longer, one trail after the other. Memory only, a look and a sound.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.City;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One area's avalanche morning as the hub shows it (bindings.ts AvalancheMorning). Minutes are clock minutes.</summary>
    internal struct AvalancheMorning : IEquatable<AvalancheMorning>
    {
        public Entity Sign, Trail;       // Trail: the one with the highest danger
        public MorningChoice Choice;
        public bool Quiet;               // the trails open as always; a blast prevents a closure later today
        public int Danger, NewCm;        // the area's danger word 0..4 and the new snow behind it
        public int Trails;               // that wait, that no patrol covers, or (Quiet) that will close
        public int OpenMin;              // the first one opens then without a choice; -1 = at once, -2 = not today
        public int BlastMin;             // the blasted ones open then; -1 = a blast gains nothing now
        public int BlastTrails, Cost;    // the trails that gain by a blast, and their price
        public bool Later;               // Wait: some open much later than the first, or not today
        public bool CanPay;

        public bool Equals(AvalancheMorning o) =>
            Sign == o.Sign && Trail == o.Trail && Choice == o.Choice && Quiet == o.Quiet && Danger == o.Danger && NewCm == o.NewCm && Trails == o.Trails &&
            OpenMin == o.OpenMin && BlastMin == o.BlastMin && BlastTrails == o.BlastTrails && Cost == o.Cost && Later == o.Later && CanPay == o.CanPay;
    }

    public sealed partial class SkiHazardSystem
    {
        /// <summary>One trail this morning. Hours are clock hours.</summary>
        private struct MorningTrail
        {
            public SkiTrailHazard Hz;
            public bool Waits;           // under today's control now
            public bool Quiet;           // open as always, and it would close later today: a blast prevents it
            public bool Gains;           // a waiting trail that a blast opens sooner
            public int HeldFrom;         // it stays closed by choice and would open at this frame; 0 = no
            public double OpenHour, BlastHour, CloseHour;   // without a choice, after a blast, and its close today (0 = no daylight)
        }

        /// <summary>The trails of one kind in an area.</summary>
        private struct MorningCount
        {
            public Entity Trail;
            public double H, FirstHour, LastHour;
            public int Count;

            public void Add(Entity trail, double h, double openHour)
            {
                if (Count++ == 0 || h > H)
                {
                    Trail = trail;
                    H = h;
                }
                FirstHour = Count == 1 ? openHour : Math.Min(FirstHour, openHour);
                LastHour = Count == 1 ? openHour : Math.Max(LastHour, openHour);
            }
        }

        private struct MorningArea
        {
            public MorningCount Waiting, Gaining, Quiet, Bare;
            public int Held;
            public double BlastHour;
            public MorningChoice Saved;
        }

        private struct BlastDue
        {
            public Entity Trail, Cannon, Area;   // Cannon: the one that fires, with the trail's ski area; Null for the patrol
            public uint From;
        }

        private const double NotTodayHour = 48.0;

        private readonly List<AvalancheMorning> m_Mornings = new List<AvalancheMorning>(), m_MorningsNew = new List<AvalancheMorning>();
        private readonly Dictionary<Entity, MorningArea> m_MorningAreas = new Dictionary<Entity, MorningArea>();
        private readonly Dictionary<Entity, double> m_AreaNewCm = new Dictionary<Entity, double>();   // of the trail that sets m_AreaDanger
        private readonly Dictionary<Entity, int> m_MorningRise = new Dictionary<Entity, int>();   // the hour a covered trail will close today
        private readonly List<SkiLiftChargeSystem.LiftStaffRow> m_MorningLifts = new List<SkiLiftChargeSystem.LiftStaffRow>();
        private readonly HashSet<Entity> m_MorningOpen = new HashSet<Entity>();
        private readonly List<BlastDue> m_BlastDue = new List<BlastDue>();
        private Entity m_BlastNow;       // the trail that BlastTick releases: ControlStep leaves the others in m_BlastDue to it
        private bool m_MorningDue;
        private SkiSeasonSystem m_MorningSeasons;
        private SkiLiftChargeSystem m_MorningCharge;
        private SkiGuestCounterSystem m_MorningCounter;
        private SkiDaylightSystem m_MorningSun;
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
            m_MorningRise.Clear();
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
            {
                BlastTick(now);
                NoteCannonShots();
            }
            if (!m_MorningDue && m_Mornings.Count == 0)
                return;
            m_MorningDue = false;
            RefreshMornings(now);
        }

        private double MorningHour => SkiDayRules.HourOf(m_Time.normalizedTime);

        private int MorningDay => SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);

        private MorningChoice MorningChoiceOf(Entity sign, int dayKey) =>
            EntityManager.TryGetSetting(sign, SkiSetting.AvalancheMorning, out int saved) ? AvalancheMorningRules.ChoiceOf(saved, dayKey) : MorningChoice.None;

        private bool PlayerClosedTrail(Entity trail) => EntityManager.TryGetComponent(trail, out SkiTrail t) && (t.m_Flags & HazardRules.FlagPlayerClosed) != 0;

        /// <summary>After a pass, while a quiet morning's blast is possible: the hour at which each covered trail will close today for the
        /// rising danger. The year's table is the weather the later passes read, so the forecast is theirs.</summary>
        private void ForecastRises(float[] precip, float[] ambient, int hourNow, float baseH, float lapse, float freezing, int frequency, double hourOfDay, uint now)
        {
            m_MorningRise.Clear();
            if (!AvalancheMorningRules.QuietWindow(hourOfDay))
                return;
            int hours = (int)(SkiDayRules.NightCloseHour - hourOfDay) + 1;
            var area = new Dictionary<Entity, double[]>();
            var own = new List<KeyValuePair<Entity, double[]>>();
            foreach (KeyValuePair<Entity, double> pt in m_PassTrails)
            {
                if (!m_Memo.TryGetValue(pt.Key, out TrailMemo m) || m.Gate == Entity.Null || !(m.Terrain > 0f) || !EntityManager.TryGetComponent(pt.Key, out SkiTrailHazard hz))
                    continue;
                var h = new double[hours];
                AvalancheMorningRules.Forecast(precip, ambient, hourNow, AvalancheRules.ArmedHours(now, hz.m_ArmFrame), m.StartY, baseH, lapse, freezing,
                    m.Terrain * m.Anchor, m.StormScale, frequency, h);
                if (!area.TryGetValue(m.Gate, out double[] most))
                    area[m.Gate] = most = new double[hours];
                for (int k = 0; k < hours; k++)
                    most[k] = Math.Max(most[k], h[k]);
                if (m.Covered && m.H >= AvalancheMorningRules.MorningAt)
                    own.Add(new KeyValuePair<Entity, double[]>(pt.Key, h));
            }
            foreach (KeyValuePair<Entity, double[]> kv in own)
            {
                int rise = AvalancheMorningRules.RiseIn(kv.Value, area[m_Memo[kv.Key].Gate], !m_Memo[kv.Key].CannonOnly && ExpertsTrail(kv.Key, out _));
                if (rise > 0)
                    m_MorningRise[kv.Key] = (int)hourOfDay + rise;
            }
        }

        private bool ExpertsTrail(Entity trail, out bool lit)
        {
            bool known = m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row);
            lit = known && row.Features.Lights;
            return known && row.Band == (sbyte)SlopeBand.DoubleBlack;
        }

        /// <summary>What <paramref name="trail"/> does this morning. False: neither under today's control nor a quiet one.</summary>
        private bool ReadMorning(Entity trail, in TrailMemo m, double hour, int dayKey, uint now, out MorningTrail t)
        {
            t = default;
            if (!EntityManager.TryGetComponent(trail, out t.Hz) || t.Hz.m_DayKey != dayKey)   // perf-sync-ok: only the main thread writes this type
                return false;
            HazardReason reason = AvalancheRules.ReasonOf(t.Hz.State, now);
            t.Waits = (t.Hz.m_Flags & AvalancheRules.FlagControlToday) != 0 && reason == HazardReason.Control;
            int rise = 0;
            bool calm = !t.Waits && m.Covered && reason == HazardReason.None && m_MorningRise.TryGetValue(trail, out rise) &&
                        (t.Hz.m_Flags & (AvalancheRules.FlagControlToday | AvalancheRules.FlagRiseToday)) == 0;
            if (!t.Waits && !calm)
                return false;
            bool experts = ExpertsTrail(trail, out bool lit);
            m_MorningSun ??= World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            Daylight sun = m_MorningSun.Today;
            t.CloseHour = lit ? SkiDayRules.NightCloseHour : DaylightRules.DayCloseHour(sun);
            double from = lit ? SkiDayRules.LiftsOpenHour : DaylightRules.DayOpenHour(sun);
            t.BlastHour = Math.Max(from, AvalancheMorningRules.BlastOpenHour(hour));
            t.OpenHour = from;
            if (calm)
            {
                t.Quiet = AvalancheMorningRules.QuietGains(hour, rise, from, t.CloseHour);
                return t.Quiet;
            }
            double decided = AvalancheRules.MorningOpenHour(m.H, m_AreaDanger.TryGetValue(m.Gate, out double areaH) ? areaH : double.NaN, experts);
            EntityManager.TryGetSetting(trail, SkiSetting.AvalancheMorningOpen, out int saved);
            t.HeldFrom = AvalancheMorningRules.HeldFrom(saved, t.Hz.m_UntilFrame, decided, hour, now);
            double wait = hour + (int)((uint)(t.HeldFrom != 0 ? t.HeldFrom : t.Hz.m_UntilFrame) - now) / AvalancheRules.FramesPerHour;
            t.Gains = AvalancheMorningRules.BlastGains(hour, wait, from, t.CloseHour);
            t.OpenHour = Math.Max(wait, from) < t.CloseHour - DaylightRules.ControlUseHours ? Math.Max(wait, from) : NotTodayHour;
            return true;
        }

        private void RefreshMornings(uint now)
        {
            m_MorningsNew.Clear();
            m_MorningAreas.Clear();
            double hour = MorningHour;
            int dayKey = MorningDay;
            bool held = false;
            if (SkiResortSettings.AvalanchesOn && AvalancheMorningRules.InWindow(hour))
                foreach (KeyValuePair<Entity, TrailMemo> kv in m_Memo)
                    held |= AddMorningTrail(kv.Key, kv.Value, hour, dayKey, now);
            if (held)
            {
                m_NextExpiry = (int)now;
                Published();
            }
            if (m_MorningAreas.Count > 0)
                ReadMorningLifts();
            foreach (KeyValuePair<Entity, MorningArea> kv in m_MorningAreas)
                if (m_MorningOpen.Contains(kv.Key) && MorningRow(kv.Key, kv.Value, hour, out AvalancheMorning row))
                    m_MorningsNew.Add(row);
            bool same = m_MorningsNew.Count == m_Mornings.Count;
            for (int i = 0; same && i < m_Mornings.Count; i++)
                same = m_MorningsNew[i].Equals(m_Mornings[i]);
            if (same)
                return;
            m_Mornings.Clear();
            m_Mornings.AddRange(m_MorningsNew);
            MorningRevision++;
        }

        /// <summary>Adds one trail to its area. True: it came under control after the player chose "stay closed" for the area, and it stays
        /// closed too now.</summary>
        private bool AddMorningTrail(Entity trail, in TrailMemo m, double hour, int dayKey, uint now)
        {
            if (m.Gate == Entity.Null || !EntityManager.Exists(trail) || IsHeld(trail))
                return false;
            bool any = ReadMorning(trail, m, hour, dayKey, now, out MorningTrail t), byPlayer = PlayerClosedTrail(trail);
            if (m.Cannon != Entity.Null && t.HeldFrom == 0)
                return false;   // the cannon's work, nothing to choose
            bool bare = !any && !byPlayer && !m.Covered && m.H >= AvalancheRules.ControlAt;
            if (!any && !bare)
                return false;
            if (!m_MorningAreas.TryGetValue(m.Gate, out MorningArea a))
                a = new MorningArea { BlastHour = NotTodayHour, Saved = MorningChoiceOf(m.Gate, dayKey) };
            bool hold = t.Waits && t.HeldFrom == 0 && a.Saved == MorningChoice.Closed && Hold(trail, t, hour, now);
            if (bare)
                a.Bare.Add(trail, m.H, 0.0);
            else if (!byPlayer && t.CloseHour > 0.0)
            {
                if (t.HeldFrom != 0 || hold)
                    a.Held++;
                if (t.Waits && (t.OpenHour < NotTodayHour || t.HeldFrom != 0 || a.Saved != MorningChoice.Blast))   // "the blasted trails open at" is true for all
                    a.Waiting.Add(trail, m.H, t.OpenHour);
                if (t.Quiet)
                    a.Quiet.Add(trail, m.H, t.OpenHour);
                if (t.Gains)
                    a.Gaining.Add(trail, m.H, t.OpenHour);
                if (t.Gains || t.Quiet)
                    a.BlastHour = Math.Min(a.BlastHour, t.BlastHour);
            }
            m_MorningAreas[m.Gate] = a;
            return hold;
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

        /// <summary>False: no trail of the area can open today, so there is nothing to say.</summary>
        private bool MorningRow(Entity sign, in MorningArea a, double hour, out AvalancheMorning row)
        {
            row = new AvalancheMorning
            {
                Sign = sign, OpenMin = -1, BlastMin = -1,
                Danger = m_AreaDanger.TryGetValue(sign, out double h) ? (int)AvalancheRules.LevelOf(h) : -1,
                NewCm = m_AreaNewCm.TryGetValue(sign, out double cm) ? (int)Math.Round(cm) : 0,
            };
            // After a blast the trails that came under control later wait for a choice of their own
            bool blasted = a.Saved == MorningChoice.Blast && a.Held == 0, more = blasted && a.Gaining.Count > 0;
            MorningCount of = more ? a.Gaining : a.Waiting;
            if (of.Count == 0 && a.Bare.Count > 0)
            {
                row.Choice = MorningChoice.NoPatrol;
                row.Trail = a.Bare.Trail;
                row.Trails = a.Bare.Count;
                return true;
            }
            if (of.Count == 0)
            {
                of = a.Quiet;
                row.Quiet = more = true;
            }
            if (of.Count == 0)
                return false;
            row.Choice = a.Held > 0 ? MorningChoice.Closed : blasted && more ? MorningChoice.None : a.Saved;
            row.Trail = of.Trail;
            row.Trails = of.Count;
            row.OpenMin = of.FirstHour >= NotTodayHour ? -2 : of.FirstHour > hour ? (int)Math.Round(of.FirstHour * 60.0) : -1;
            row.Later = of.LastHour - of.FirstHour >= AvalancheMorningRules.MinGainHours;
            row.BlastTrails = a.Gaining.Count + a.Quiet.Count;
            if (row.Choice != MorningChoice.Blast && row.BlastTrails > 0)
            {
                row.Cost = AvalancheMorningRules.Cost(a.Gaining.Count, a.Quiet.Count);
                row.BlastMin = (int)Math.Round(a.BlastHour * 60.0);
                row.CanPay = CityHas(row.Cost);
            }
            return true;
        }

        private bool MorningMoney(out PlayerMoney money)
        {
            m_MorningCity ??= World.GetExistingSystemManaged<CitySystem>();
            money = default;
            return m_MorningCity != null && m_MorningCity.City != Entity.Null &&
                   EntityManager.TryGetComponent(m_MorningCity.City, out money);   // perf-sync-ok: once per update while a blast is on offer, and a click
        }

        private bool CityHas(int cost) => MorningMoney(out PlayerMoney money) && money.money >= cost;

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
            if (at < 0 || !AvalancheMorningRules.CanChoose(row.Choice, next, row.BlastMin >= 0, row.Quiet))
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
            uint from = (uint)AvalancheRules.FrameIn(now, AvalancheMorningRules.FirstBlastHours);
            foreach (KeyValuePair<Entity, TrailMemo> kv in m_Memo)
            {
                if (kv.Value.Gate != sign || IsHeld(kv.Key) || !ReadMorning(kv.Key, kv.Value, hour, dayKey, now, out MorningTrail t) ||
                    (kv.Value.Cannon != Entity.Null && t.HeldFrom == 0))
                    continue;
                if (next == MorningChoice.Blast && (t.Gains || t.Quiet) && !PlayerClosedTrail(kv.Key))
                {
                    changed |= OpenAt(kv.Key, kv.Value, t, AvalancheMorningRules.BlastUntil(t.HeldFrom != 0 ? t.HeldFrom : t.Hz.m_UntilFrame, hour, now), now);
                    if (kv.Value.HasRelease)
                        m_BlastDue.Insert(kv.Key == row.Trail ? 0 : m_BlastDue.Count, new BlastDue { Trail = kv.Key, From = from });   // "Watch" looks at the first one
                }
                else if (next == MorningChoice.Closed && t.Waits && t.HeldFrom == 0)
                    Hold(kv.Key, t, hour, now);
                else if (next != MorningChoice.Closed && t.HeldFrom != 0)
                    changed |= OpenAt(kv.Key, kv.Value, t, AvalancheRules.FrameAfter(t.HeldFrom, now) ? t.HeldFrom : 0, now);
            }
            EntityManager.SetSetting(sign, SkiSetting.AvalancheMorning, AvalancheMorningRules.Pack(dayKey, next));   // perf-sync-ok: only on the player's click, once a morning
            if (next == MorningChoice.Blast)
                SkiResortDaySystem.Current?.NoteHazardEvent(sign, SkiDayEventKind.AvalancheBlast, sign, row.BlastTrails);
            m_NextExpiry = (int)now;   // the next update finds the next one that ends
            Published();               // the opening times moved
            RefreshMornings(now);
            why = $"{next}, {(next == MorningChoice.Blast ? row.BlastTrails : row.Trails)} trail(s), {hour:F2} h" + (row.Quiet ? ", quiet" : "") + (changed ? ", opened at once" : "");
            Mod.Log.Info($"Hazard [morning] ski area {SkiLog.Ent(sign)}: {why}" + (next == MorningChoice.Blast ? $", {row.Cost} paid" : ""));
            return true;
        }

        /// <summary>A waiting trail stays closed today and keeps the frame it would open at. False: it is closed as long already.</summary>
        private bool Hold(Entity trail, in MorningTrail t, double hour, uint now)
        {
            int until = AvalancheMorningRules.HoldUntil(hour, now);
            if (!AvalancheRules.FrameAfter(until, (uint)t.Hz.m_UntilFrame))
                return false;
            EntityManager.SetSetting(trail, SkiSetting.AvalancheMorningOpen, t.Hz.m_UntilFrame);   // perf-sync-ok: only after the player's click, once a trail
            HazardState s = t.Hz.State;
            s.UntilFrame = until;
            EntityManager.SetComponentData(trail, t.Hz.WithState(s));   // perf-sync-ok: as above; only the main thread writes this type
            return true;
        }

        /// <summary>The trail opens at <paramref name="until"/> (0 = now). The control flag keeps it open for the day after that: the danger
        /// closes a trail once a day at most (AvalancheRules.Step). True: its reason changed.</summary>
        private bool OpenAt(Entity trail, in TrailMemo m, in MorningTrail t, int until, uint now)
        {
            EntityManager.DropSetting(trail, SkiSetting.AvalancheMorningOpen);
            HazardState s = t.Hz.State;
            s.Flags |= AvalancheRules.FlagControlToday;
            s.UntilFrame = until;
            EntityManager.SetComponentData(trail, t.Hz.WithState(s));   // perf-sync-ok: a click, a few trails; only the main thread writes this type
            return SetReason(trail, AvalancheRules.ReasonOf(s, now), m.H, m.Covered);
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

        /// <summary>The player chose "stay closed" for this waiting trail.</summary>
        private bool KeptByChoice(Entity trail, in TrailMemo m, double hour, int dayKey, uint now) => ReadMorning(trail, m, hour, dayKey, now, out MorningTrail t) && t.HeldFrom != 0;

        private bool IsBlastDue(Entity trail) => m_BlastDue.Exists(d => d.Trail == trail);

        /// <summary>One release per update, never with people on the trail or on a trail it runs over, and while a cloud is free for it: the
        /// clouds end long before the trails open. In the last half hour a release comes without its cloud.</summary>
        private void BlastTick(uint now)
        {
            int dayKey = MorningDay;
            bool room = SkiAvalancheCloudSystem.Current?.HasRoom ?? true;
            for (int i = 0; i < m_BlastDue.Count; i++)
            {
                BlastDue due = m_BlastDue[i];
                if ((int)(now - due.From) < 0)
                    continue;
                if (due.Cannon != Entity.Null && !m_CannonWorks.Contains(due.Cannon))
                {
                    due.Cannon = m_Memo.TryGetValue(due.Trail, out TrailMemo next) ? next.Cannon : Entity.Null;   // it went before its shot: the next one takes over
                    if (due.Cannon == Entity.Null)
                        m_BlastDue.RemoveAt(i--);
                    else
                        m_BlastDue[i] = due;
                    continue;
                }
                if (!m_Memo.TryGetValue(due.Trail, out TrailMemo m) || !EntityManager.Exists(due.Trail) || PlayerClosedTrail(due.Trail) ||
                    !EntityManager.TryGetComponent(due.Trail, out SkiTrailHazard hz) || IsHeld(due.Trail) || AvalancheRules.ReasonOf(hz.State, now) != HazardReason.Control)
                {
                    if (due.Cannon != Entity.Null)
                        NotFired(due.Trail);
                    m_BlastDue.RemoveAt(i--);   // gone, open or closed by the player
                    continue;
                }
                if (!room && HoursLeft(hz.m_UntilFrame, now) > 0.5f)
                    continue;
                bool had = m_ControlLook.TryGetValue(due.Trail, out ControlLook small);
                m_ControlLook.Remove(due.Trail);   // the blast takes the place of the small release
                m_BlastNow = due.Trail;
                if (SkiAvalancheCloudSystem.Current != null)
                    SkiAvalancheCloudSystem.Current.Mouth = MouthOf(due.Cannon);
                ControlStep(due.Trail, m, now, MorningHour, dayKey);
                if (SkiAvalancheCloudSystem.Current != null)
                    SkiAvalancheCloudSystem.Current.Mouth = null;
                m_BlastNow = Entity.Null;
                m_BlastDue.RemoveAt(i);
                if (!m_ControlLook.ContainsKey(due.Trail))
                {
                    due.From = (uint)AvalancheRules.FrameIn(now, AvalancheMorningRules.FirstBlastHours);
                    m_BlastDue.Add(due);   // people in the way: another one first
                    if (had)
                        m_ControlLook[due.Trail] = small;
                }
                else if (due.Cannon != Entity.Null)
                    Fired(due.Cannon, m.Gate);
                return;
            }
        }
    }
}
