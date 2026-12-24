// The shared "dark" signal: dark when the sun is dim, the way vanilla street lights decide (LightingSystem.dayLightBrightness), with
// hysteresis (DarkSignalRules); the game's Night flag is a fixed 18:00-06:00 clock (EffectFlagSystem.cs:155).
// Without Harmony, it rewrites the required flags of our four light effect prefabs at dusk and dawn (no vanilla object uses them); the
// consumers stamp EffectsUpdated. Floods: DarkSignalRules.FloodGateFor; gun beacons also need the run-gun lease (BeaconRequiredFor).
// Known stays false until the lighting had frames to run. Game mode only; any other load restores the prefabs' own conditions.
// Log discipline: one ARMED line per load, one [dark] line per dusk or dawn, one [floods] line per session start and end, one WARN per
// missing effect prefab, a one-shot "!!!" catch.
// Engine notes: EngineNotes/SkiDarkSignalSystem.md

using System;
using System.Globalization;
using Colossal.Serialization.Entities;
using Game;
using Game.Effects;
using Game.Prefabs;
using Game.Rendering;
using Game.Settings;
using Game.Simulation;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDarkSignalSystem : GameSystemBase
    {
        /// <summary>Our own Night-gated light effects (tools/shipped-prefabs.json, type EffectPrefab). Run masts, snow gun beacons, groomers.</summary>
        private static readonly string[] EffectNames =
        {
            "SkiPisteFloodSource", "SkiSnowGunBeaconSource", "SkiGroomerFloodSource", "SkiGroomerBeaconSource",
        };

        /// <summary>The index of SkiPisteFloodSource in EffectNames (the floods' own gate).</summary>
        private const int FloodIndex = 0;

        /// <summary>The index of SkiSnowGunBeaconSource in EffectNames (in a Game load it also needs the run-gun lease, BeaconRequiredFor).</summary>
        private const int BeaconIndex = 1;

        /// <summary>Frames between two night-session polls (a session starts and ends on the game clock: minutes are fine).</summary>
        private const int SessionPollFrames = 64;

        /// <summary>Frames after a load before the signal is known: LightingSystem (PreCulling) must have run on the new city.</summary>
        private const int WarmupFrames = 30;

        private LightingSystem m_Lighting;
        private TimeSystem m_Time;
        private EffectFlagSystem m_EffectFlags;
        private PrefabSystem m_PrefabSystem;

        private readonly Entity[] m_Effects = new Entity[EffectNames.Length];
        private readonly int[] m_Original = new int[EffectNames.Length];
        private bool m_Resolved;

        private bool m_Armed;
        private bool m_Disabled;
        private int m_Frames;
        private bool m_HaveLight;
        private LightGate m_Applied, m_FloodApplied;
        private bool m_AppliedValid, m_LeaseApplied;
        private SkiDaySystem m_SkiDay;
        private OffSeasonStaffSystem m_OffSeason;
        private SkiSeasonSystem m_Seasons;   // the ski areas' open seasons: an area's night session before it is known
        private bool m_AnySession, m_SessionKnown;
        private int m_SessionFrames;

        /// <summary>False until the first look after a load.</summary>
        public bool Known { get; private set; }
        /// <summary>Dark now (dusk to dawn). Read only when Known.</summary>
        public bool Dark { get; private set; }
        public DarkSource Source { get; private set; }
        /// <summary>True once the work window can be read: the signal is known, or it failed and the clock stands in.</summary>
        public bool Ready => Known || m_Disabled;

        /// <summary>Dark for the work window: the signal when known, else the 17:00-07:00 clock. Read when Ready.</summary>
        public bool DarkNow => Known ? Dark : DarkSignalRules.ClockDark(m_Time.normalizedTime);

        /// <summary>The gate our light effects carry now.</summary>
        public LightGate Gate => m_AppliedValid ? m_Applied : LightGate.Vanilla;

        /// <summary>Whether our Night-gated lights are lit now: the signal, or the game's Night flag where the prefab conditions are vanilla.</summary>
        public bool LightsOn => DarkSignalRules.LightsOn(Gate, m_EffectFlags.GetData().m_IsNightTime);

        /// <summary>The floods' gate now (FloodGateFor), and whether they are lit. SkiNightLightSystem re-stamps the run props on a flip of
        /// either.</summary>
        public LightGate FloodGate => m_AppliedValid ? m_FloodApplied : LightGate.Vanilla;
        public bool FloodsOn => DarkSignalRules.LightsOn(FloodGate, m_EffectFlags.GetData().m_IsNightTime);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Lighting = World.GetOrCreateSystemManaged<LightingSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_EffectFlags = World.GetOrCreateSystemManaged<EffectFlagSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_SkiDay = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Known = false;
            Dark = false;
            Source = DarkSource.None;
            m_Frames = 0;
            m_HaveLight = false;
            m_AnySession = m_SessionKnown = false;
            m_SessionFrames = 0;
            m_Armed = false;
            m_Disabled = false;
            try
            {
                Resolve();
                // Back to the prefabs' own conditions on every load. A Game load moves them again at its first look.
                Apply(LightGate.Vanilla, LightGate.Vanilla);
                if (mode != GameMode.Game || m_Disabled)
                    return;
                m_Armed = true;
                Apply(LightGate.Vanilla, LightGate.Vanilla);   // the beacon takes the run-gun lease from the first frame
                int found = 0;
                for (int i = 0; i < m_Effects.Length; i++)
                {
                    if (m_Effects[i] != Entity.Null)
                        found++;
                }
                SkiLog.Armed("DarkSignal", string.Format(CultureInfo.InvariantCulture,
                    "DarkSignal: ARMED, dark below brightness {0:0.00}, light again from {1:0.00} (vanilla street lights: 0.20-0.30 per light); " +
                    "clock fallback {2:0}:00-{3:0}:00 when the day/night visual cycle is off; {4} of {5} light effects follow it",
                    DarkSignalRules.DarkBelow, DarkSignalRules.LightFrom, DarkSignalRules.ClockDarkFromHour, DarkSignalRules.ClockDarkToHour,
                    found, m_Effects.Length));
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiDarkSignalSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                Step();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Step()
        {
            if (m_Frames < WarmupFrames)
            {
                m_Frames++;
                return;
            }
            bool visual = SharedSettings.instance?.gameplay?.dayNightVisual ?? true;
            DarkSource source = DarkSignalRules.SourceFor(visual, m_Lighting != null);
            bool dark;
            float brightness = m_Lighting != null ? m_Lighting.dayLightBrightness : float.NaN;
            float time = m_Time.normalizedTime;
            if (source == DarkSource.Light)
            {
                dark = m_HaveLight ? DarkSignalRules.StepLight(Dark, brightness) : DarkSignalRules.FirstLight(brightness);
                m_HaveLight = true;
            }
            else
            {
                dark = DarkSignalRules.ClockDark(time);
                m_HaveLight = false;
            }
            bool changed = !Known || dark != Dark || source != Source;
            bool first = !Known;
            Known = true;
            Dark = dark;
            Source = source;
            // The flood session, polled (its own log line on a flip)
            if (!m_SessionKnown || ++m_SessionFrames >= SessionPollFrames)
            {
                m_SessionFrames = 0;
                bool hours = AnyFloodSession(time), sweep = SweepOutNow;
                bool session = DarkSignalRules.FloodsWanted(hours, sweep);
                if (!m_SessionKnown || session != m_AnySession)
                {
                    Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                        "DarkSignal [floods]: {0} at {1:00}:{2:00}; floodlights {3}",
                        hours ? (m_SkiDay.AreasRead ? "lift hours in some area" : "lift hours assumed until the ski areas are read") : sweep ? "a patrol sweep still out" : "no area in its lift hours and no sweep out",
                        (int)(time * 24f) % 24, (int)(time * 1440f) % 60, session ? "follow the dark signal" : "off"));   // trail masts and station floods
                    m_SessionKnown = true;
                    m_AnySession = session;
                    Apply(DarkSignalRules.GateFor(source, dark), DarkSignalRules.FloodGateFor(DarkSignalRules.GateFor(source, dark), session));
                }
            }
            if (!changed)
                return;
            LightGate gate = DarkSignalRules.GateFor(source, dark);
            Apply(gate, DarkSignalRules.FloodGateFor(gate, m_AnySession));
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "DarkSignal [dark]: {0}{1} at {2:00}:{3:00}, brightness {4:0.000} (source {5}); our lights {6}",
                dark ? "DUSK, dark" : "DAWN, light", first ? " (first look of the load)" : "",
                (int)(time * 24f) % 24, (int)(time * 1440f) % 60, brightness, source,
                gate == LightGate.Vanilla ? "on the game's 18:00-06:00 Night flag" : gate == LightGate.On ? "on" : "off"));
        }

        /// <summary>The area is in its lift hours now, from <paramref name="leadHours"/> before its opening to <paramref name="lagHours"/> after
        /// its closing (DarkSignalRules.LiftSession). The park window of its groomers (GroomerRules.WorkNow). Main thread, no allocation.</summary>
        public bool LiftHoursNow(Entity sign, double leadHours, double lagHours) =>
            m_SkiDay != null && m_Time != null &&
            m_SkiDay.LiftSessionOf(sign, m_OffSeason, SkiDayRules.HourOf(m_Time.normalizedTime), leadHours, lagHours, true);   // an unknown night run parks them

        /// <summary>A patrol sweep of some area is still out (SkiPatrolSweepSystem.AnyOut): the floods stay lit. Main thread.</summary>
        public bool SweepOutNow => SkiPatrolSweepSystem.Current != null && SkiPatrolSweepSystem.Current.AnyOut();

        /// <summary>This area's patrol sweep is still out: its groomers stay parked. Main thread.</summary>
        public bool SweepOutAt(Entity sign) => SkiPatrolSweepSystem.Current != null && SkiPatrolSweepSystem.Current.AnyOutOf(sign);

        /// <summary>Some armed area is in its flood session now (DarkSignalRules.FloodSession over SkiDaySystem's areas: its lift hours plus
        /// FloodGraceHours). Main thread.</summary>
        private bool AnyFloodSession(float normalizedTime)
        {
            double hour = SkiDayRules.HourOf(normalizedTime);
            if (m_SkiDay == null)
                return false;
            // An unknown night run: lit while the area's season is open; before the areas are read, while any is
            return m_SkiDay.AnyLiftSession(m_OffSeason, hour, 0.0, DarkSignalRules.FloodGraceHours, m_SkiDay.AreasRead || m_Seasons.AnyOpen(), m_Seasons);
        }

        private void Resolve()
        {
            if (m_Resolved)
                return;
            m_Resolved = true;
            for (int i = 0; i < EffectNames.Length; i++)
            {
                m_Effects[i] = Entity.Null;
                // PrefabID name-only: version-0 (our light effects; tools/check-prefab-id.js keeps them version-0)
                if (!m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(EffectPrefab), EffectNames[i]), out PrefabBase prefab) ||
                    !(prefab is EffectPrefab effect) || !m_PrefabSystem.TryGetEntity(prefab, out Entity entity) ||
                    !EntityManager.HasComponent<EffectData>(entity))
                {
                    Mod.Log.Warn($"DarkSignal: the light effect {EffectNames[i]} is not loaded; whatever uses it stays on the game's Night flag");
                    continue;
                }
                m_Effects[i] = entity;
                // The managed prefab keeps the authored conditions; EffectData is the copy the engine reads (EffectPrefab.cs:34-44)
                m_Original[i] = (int)effect.m_Conditions.m_RequiredFlags;
            }
        }

        /// <summary>Writes the required flags of a gate to our light effects. A prefab component write: it syncs on the effect jobs that
        /// read EffectData, twice per game day.</summary>
        private void Apply(LightGate gate, LightGate floodGate)
        {
            bool leased = m_Armed && !m_Disabled;
            if (m_AppliedValid && m_Applied == gate && m_FloodApplied == floodGate && m_LeaseApplied == leased)
                return;
            for (int i = 0; i < m_Effects.Length; i++)
            {
                Entity e = m_Effects[i];
                if (e == Entity.Null || !EntityManager.Exists(e) || !EntityManager.HasComponent<EffectData>(e))
                    continue;
                EffectData data = EntityManager.GetComponentData<EffectData>(e);
                int want = i == BeaconIndex ? DarkSignalRules.BeaconRequiredFor(gate, m_Original[i], leased)
                         : DarkSignalRules.RequiredFor(i == FloodIndex ? floodGate : gate, m_Original[i]);
                if ((int)data.m_Flags.m_RequiredFlags == want)
                    continue;
                data.m_Flags.m_RequiredFlags = (EffectConditionFlags)want;
                EntityManager.SetComponentData(e, data);
            }
            m_Applied = gate;
            m_FloodApplied = floodGate;
            m_LeaseApplied = leased;
            m_AppliedValid = true;
        }

        private void Fail(Exception e)
        {
            if (m_Disabled)
                return;
            m_Disabled = true;
            Known = false;
            Mod.Log.Error($"!!! DarkSignal: {e.GetType().Name}: {e.Message}; groomers use the 17:00-07:00 clock and lights the game's Night flag " +
                          $"until the next load\n{e}");
            try
            {
                m_AppliedValid = false;
                Apply(LightGate.Vanilla, LightGate.Vanilla);
            }
            catch (Exception)
            {
                // the next load restores them
            }
        }
    }
}
