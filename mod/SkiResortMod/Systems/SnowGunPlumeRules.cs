// Pure rules for "the guns of this run are running". Two systems share them: the snow injection (whether a gun run's cold texels are
// raised, and so billed, this pass) and SkiSnowGunPlumeSystem (whether a gun plumes). So a plume never shows on a run the injection is
// not raising, and the bill never runs while the guns are stopped. Linked into tests/ResortBatch (SnowGunPlumeTests). `using System;` only.
// A run's guns run only when all of these hold:
// - The temperature gate passes (some cold texel).
// - The pack is below the stop depth, with hysteresis (stop at GunStopDepthM, restart below GunStopDepthM - GunRestartBandM).
// - The pack is not already that deep from natural snow.
// - It is the gun season (InGunSeason, around the climate's winter).
// Lease: the run's guns are running and the gun's own elevation is cold. Plume: the lease and the setting on. Beacon: the lease and dark.
// The lease: an effect requiring Disaster is on while EarlyDisasterWarningDuration.m_EndFrame > the sim frame (EffectControlData.cs:419-424).
// Engine notes: EngineNotes/SnowGunPlumeRules.md

using System;

namespace SkiResortMod.Systems
{
    /// <summary>The guns-running predicate and the plume lease (see engine notes).</summary>
    internal static class SnowGunPlumeRules
    {
        /// <summary>A gun run's state. Unknown = no pack measured yet this load. The code treats it as stopped until the first
        /// measurement, so a load in deep winter never flashes plumes.</summary>
        public enum GunState : byte { Unknown = 0, Stopped = 1, Running = 2 }

        /// <summary>The merge's at-target tolerance in meters (half a 16-bit quantum of the 8 m scale, 0.06 mm).</summary>
        public const float AtTargetToleranceM = RunSnowRules.HalfQuantum * RunSnowRules.SnowHeightScaleM;

        /// <summary>The pack at or above which the guns stop.</summary>
        public const float StopAtM = RunSnowRules.GunStopDepthM - AtTargetToleranceM;

        /// <summary>The pack below which stopped guns start again.</summary>
        public const float RestartBelowM = RunSnowRules.GunStopDepthM - RunSnowRules.GunRestartBandM;

        /// <summary>The plume lease in simulation frames: 16,384 = 1.5 game hours (10,922.7 frames per game hour,
        /// RunSnowRules.FramesPerGameHour). The system renews it when less than PlumeRenewFrames is left.</summary>
        public const uint PlumeLeaseFrames = 16384;
        public const uint PlumeRenewFrames = 8192;

        /// <summary>The plume system's cadence in sim frames: the injection's top-up window, so a gun follows its run within
        /// one window of the injection's decision.</summary>
        public const int PlumeIntervalFrames = RunSnowRules.TopupIntervalFrames;

        /// <summary>The SkiSnowGunPlume EffectPrefab's VFX.m_MaxCount (VFXSystem.cs:154-162). Over it the game drops an instance
        /// silently (:224). The plume system WARNs once per load when more guns than this want a plume.</summary>
        public const int PlumeMaxCount = 256;

        /// <summary>The plume's look, written at every load onto the plume rows of our gun prefabs (SkiSnowGunPlumeSystem.WriteLook; the
        /// Effect row's scale, intensity and rotation reach the VFX graph's instance data, VFXSystem.cs:80-82). The vanilla graph is a
        /// factory's vapor: at the prefab's own uniform scale it rose like smoke from a fire. A snow gun's plume is a low, thin fan along
        /// its aim: narrower, shorter, fainter, pitched down toward the gun's aim (its local +z). Absolute values: a second load changes
        /// nothing.</summary>
        public const float PlumeWidthShare = 0.75f;   // x and z of the row's scale over the gun's base scale
        public const float PlumeHeightShare = 0.5f;   // y: half the rise
        public const float PlumeIntensity = 0.6f;
        public const float PlumePitchDeg = 35f;       // from straight up toward the aim

        /// <summary>The base scale of a gun's plume (the prefab JSON's uniform scale): a lance's thin jet, else a tower's or a fan's.</summary>
        public static float PlumeBaseScale(string gunName) =>
            gunName != null && gunName.StartsWith("SkiSnowGunLance", StringComparison.Ordinal) ? 0.35f : 0.6f;

        /// <summary>The run's pack in meters on the stop-depth scale. The value is NaN when nothing was measured (targetSum not above
        /// zero, or a non-finite sum).</summary>
        public static float PackDepthM(double targetSum, double packSum)
        {
            if (!(targetSum > 0.0) || double.IsNaN(packSum) || double.IsInfinity(packSum) || double.IsInfinity(targetSum))
                return float.NaN;
            double ratio = packSum / targetSum;
            if (ratio < 0.0)
                ratio = 0.0;
            else if (ratio > 1.0)
                ratio = 1.0;
            return (float)(RunSnowRules.GunStopDepthM * ratio);
        }

        /// <summary>One texel's contribution to the pack measure: min(depth, own target), both normalized (the ratio is
        /// unit-free). Burst-called.</summary>
        public static float PackTerm(float depthNorm, float ownTargetNorm)
        {
            return depthNorm < ownTargetNorm ? depthNorm : ownTargetNorm;
        }

        /// <summary>The hysteresis. NaN = no measurement this pass: the state is kept. At or above StopAtM: Stopped. Below
        /// RestartBelowM: Running. In the band: kept, and Unknown becomes Stopped (a run loaded inside the band waits for the
        /// band to be crossed).</summary>
        public static GunState NextGunState(GunState previous, float packM)
        {
            if (float.IsNaN(packM))
                return previous;
            if (packM >= StopAtM)
                return GunState.Stopped;
            if (packM < RestartBelowM)
                return GunState.Running;
            return previous == GunState.Running ? GunState.Running : GunState.Stopped;
        }

        /// <summary>The calendar gun season, normalized year date: 1 October (9/12) to 1 April (15/12, wrapping).</summary>
        public const float GunSeasonStart = 9f / 12f;
        public const float GunSeasonEnd = 15f / 12f;

        /// <summary>Whether snow guns may run now. A vanilla-named season decides where it is clear ("SeasonWinter" in,
        /// "SeasonSummer" out: a map whose winter falls in June keeps its guns). Any other name uses the window around a
        /// December to February winter, October to March. The overload below takes the climate's own winter.</summary>
        public static bool InGunSeason(string seasonName, float normalizedDate) =>
            InGunSeason(seasonName, normalizedDate, GunSeasonStart + MonthsBeforeWinter / 12f, GunSeasonEnd - MonthsAfterWinter / 12f);

        /// <summary>How far the gun season reaches around the climate's winter. With a December to February winter
        /// (SnowLineRules.WinterWindow) this is October to March. A map whose winter falls in June runs the season April to September.</summary>
        public const float MonthsBeforeWinter = 2f;
        public const float MonthsAfterWinter = 1f;

        /// <summary>InGunSeason around the climate's own winter (normalized year: the end may pass 1).</summary>
        public static bool InGunSeason(string seasonName, float normalizedDate, float winterStart, float winterEnd)
        {
            if (seasonName == "SeasonWinter")
                return true;
            if (seasonName == "SeasonSummer")
                return false;
            float start = winterStart - MonthsBeforeWinter / 12f;
            float span = winterEnd + MonthsAfterWinter / 12f - start;
            float d = normalizedDate - start + 1e-5f;   // the first instant of the window stays inside it after float rounding
            return d - (float)Math.Floor(d) < span;
        }

        /// <summary>A closed trail may open from this many months before the climate's winter (November on a December winter): the
        /// guns build the base in the month before (October), so the season does not open on thin October snow and close runs again
        /// the same morning.</summary>
        public const float OpenMonthsBeforeWinter = 1f;
        /// <summary>... and until this many months after its end (May on a December to February winter: a spring storm on a cold map).
        /// Out of the window an open trail stays open while its snow holds; a closed one does not open.</summary>
        public const float OpenMonthsAfterWinter = 3f;

        /// <summary>A closed trail may open now (TrailSnowRules.GatedState and RunSnowRules.SeasonGate): the window around the climate's
        /// winter (its own "SeasonWinter" span, SkiClimateCalendar.WinterWindow), never in a vanilla "SeasonSummer". The winter name does
        /// not open by itself: the window already holds that season, and a name read at any date let a closed run open out of it.</summary>
        public static bool InOpenSeason(string seasonName, float normalizedDate, float winterStart, float winterEnd)
        {
            if (seasonName == "SeasonSummer")
                return false;
            float start = winterStart - OpenMonthsBeforeWinter / 12f;
            float span = winterEnd + OpenMonthsAfterWinter / 12f - start;
            float d = normalizedDate - start + 1e-5f;
            return d - (float)Math.Floor(d) < span;
        }

        /// <summary>One number per open season: the same from the window's start (InOpenSeason) over the New Year to the next window's
        /// start. OffSeasonRules asks with it whether a ski area has opened this season.</summary>
        public static int OpenSeasonKey(int year, float normalizedDate, float winterStart) =>
            (int)Math.Floor(year + (double)normalizedDate + 1e-5 - (winterStart - OpenMonthsBeforeWinter / 12f));

        /// <summary>The month (0 = January) the open season begins in.</summary>
        public static int OpenSeasonStartMonth(float winterStart)
        {
            float start = winterStart - OpenMonthsBeforeWinter / 12f + 1e-5f;
            return (int)((start - (float)Math.Floor(start)) * 12f) % 12;
        }

        /// <summary>RaisesThisPass inside the season only.</summary>
        public static bool RaisesThisPass(GunState state, bool inSeason)
        {
            return inSeason && RaisesThisPass(state);
        }

        /// <summary>GunsRunning inside the season only.</summary>
        public static bool GunsRunning(GunState state, int coldTexels, bool inSeason)
        {
            return inSeason && GunsRunning(state, coldTexels);
        }

        /// <summary>Whether a gun run's cold texels are raised this pass: only while Running. The fold writes their target into the mask,
        /// and the upkeep bills the same mask.</summary>
        public static bool RaisesThisPass(GunState state)
        {
            return state == GunState.Running;
        }

        /// <summary>Running and at least one texel cold enough.</summary>
        public static bool GunsRunning(GunState state, int coldTexels)
        {
            return state == GunState.Running && coldTexels > 0;
        }

        /// <summary>A cat track's guns: it is in no mask (the injection grid cannot measure a 6-12 m ribbon), so there is no pack and no
        /// texel. They can run in the gun season while part of the track is cold enough. <paramref name="coldShare"/> =
        /// RunSnowRules.EstimatedShare with the track's own threshold (freezing + the gun margin).</summary>
        public static bool TrackGunsCanRun(bool inSeason, float coldShare)
        {
            return inSeason && coldShare > 0f;
        }

        /// <summary>The hectares a cat track bills while its guns can run and are on: its plan area (m2, Geometry.m_SurfaceArea), since it
        /// has no active texels. <paramref name="gunsOn"/> = its snow gun value is above Off (SkiRunPropSystem.CatTrackGunsOn).
        /// A track set to Off stands no gun and bills nothing. The result is 0 for a plan area that is not a finite positive
        /// number.</summary>
        public static float TrackBilledHa(float planAreaM2, bool gunsCanRun, bool gunsOn)
        {
            if (!gunsCanRun || !gunsOn || float.IsNaN(planAreaM2) || float.IsInfinity(planAreaM2) || planAreaM2 <= 0f)
                return 0f;
            return planAreaM2 / 10000f;
        }

        /// <summary>The lease of one gun: its run's guns run and its own elevation is cold. The lease gates the plume (with the Options
        /// toggle, PlumeRequired) and the tower guns' amber beacon (DarkSignalRules.BeaconRequiredFor). NaN temperatures read warm.</summary>
        public static bool LeaseOn(bool runGunsRunning, float gunLocalC, float thresholdC)
        {
            return runGunsRunning && gunLocalC <= thresholdC;
        }

        /// <summary>The plume of one gun: the Options toggle on and the gun leased.</summary>
        public static bool PlumeOn(bool settingOn, bool runGunsRunning, float gunLocalC, float thresholdC)
        {
            return settingOn && LeaseOn(runGunsRunning, gunLocalC, thresholdC);
        }

        /// <summary>EffectConditionFlags.Occurring (Game.Prefabs/EffectConditionFlags.cs; the game-surface lock pins the enum). It is true only on
        /// a weather event entity (EffectControlData.cs:425-430), so a required Occurring keeps an effect on our props off.</summary>
        public const int OccurringFlag = 0x1000;

        /// <summary>The plume effect's required flags: its own (Disaster, the lease) with the Options toggle on; with it off, Occurring too, so
        /// no gun plumes while the lease still drives the beacons.</summary>
        public static int PlumeRequired(int originalRequired, bool settingOn)
        {
            return settingOn ? originalRequired & ~OccurringFlag : originalRequired | OccurringFlag;
        }

        /// <summary>The lease end for a plume switched on (or renewed) at <paramref name="frame"/>, saturating at
        /// uint.MaxValue.</summary>
        public static uint LeaseEnd(uint frame)
        {
            return frame > uint.MaxValue - PlumeLeaseFrames ? uint.MaxValue : frame + PlumeLeaseFrames;
        }

        /// <summary>The game's own test (EffectControlData.cs:422): the plume condition holds while frame &lt; end.</summary>
        public static bool LeaseLive(bool hasLease, uint endFrame, uint frame)
        {
            return hasLease && frame < endFrame;
        }

        /// <summary>Whether the gate must be written this pass: on and (no lease, an expired one, or less than
        /// PlumeRenewFrames left), or off with a live lease to cut.</summary>
        public static bool NeedsWrite(bool want, bool hasLease, uint endFrame, uint frame)
        {
            bool live = LeaseLive(hasLease, endFrame, frame);
            if (!want)
                return live;
            return !live || endFrame - frame < PlumeRenewFrames;
        }

        /// <summary>Whether the visible state flips (the only case that needs Game.Common.EffectsUpdated): a renewal of a
        /// live lease does not.</summary>
        public static bool Flips(bool want, bool hasLease, uint endFrame, uint frame)
        {
            return want != LeaseLive(hasLease, endFrame, frame);
        }
    }
}
