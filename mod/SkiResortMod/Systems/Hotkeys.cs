// Hotkeys: what the hotkey systems share (LiftLineHotkeySystem, QuickRunsHotkeySystem, CatTrackGradeHotkeySystem, TrailHotkeySystem,
// SkiGladeHotkeySystem, and the slope overlay's key in SkiSlopeOverlaySystem).
// A mod action is null before RegisterKeyBindings (ModSetting.cs:289-292) and starts disabled (ProxyAction.cs:322-349). A toggle key that
// is still not live ProbeDelayFrames after the load lost a key conflict with a vanilla action (InputConflictResolution.cs:138-198).

using System;
using Game.Input;
using SkiResortMod.Settings;

namespace SkiResortMod.Systems
{
    internal static class Hotkeys
    {
        /// <summary>Frames after the load (or after a tool opens) before a key that is still not live is reported.</summary>
        public const int ProbeDelayFrames = 120;

        /// <summary>The action, or null when the settings or the binding are missing or GetAction throws.</summary>
        public static ProxyAction TryGet(string name)
        {
            SkiResortSettings settings = Mod.Settings;
            if (settings == null)
                return null;
            try
            {
                return settings.GetAction(name);   // ModSetting.cs:289-292
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The INERT line of a tool whose toggle or the shared build key is not registered.</summary>
        public static void WarnInert(string tag, ProxyAction toggle, string toggleName, ProxyAction build)
        {
            Mod.Log.Warn($"{tag} [keys]: INERT — action(s) not registered ({(toggle == null ? toggleName + " " : string.Empty)}" +
                         $"{(build == null ? SkiResortSettings.ActBuildLiftLine : string.Empty)}; RegisterKeyBindings missing or failed in Mod.OnLoad)");
        }
    }

    /// <summary>The per-load state of a tool hotkey system: armed, the toggle key's liveness probe, and the one-shot fail latch.</summary>
    internal struct HotkeyState
    {
        public bool Armed;
        public bool Disabled;
        private bool m_ErrorLogged;
        private int m_Probe;

        public void Reset()
        {
            Armed = Disabled = m_ErrorLogged = false;
            m_Probe = -1;
        }

        /// <summary>Armed, and the toggle's probe starts.</summary>
        public void Arm()
        {
            Armed = true;
            m_Probe = Hotkeys.ProbeDelayFrames;
        }

        /// <summary>Counts the probe down once per frame; true once, at its end (a caller with its own warning).</summary>
        public bool ProbeDue() => m_Probe > 0 && --m_Probe == 0;

        /// <summary>Counts the probe down once per frame; at its end, warns once when the toggle is not live.</summary>
        public void Probe(string tag, ProxyAction toggle, string toggleName)
        {
            if (ProbeDue() && !toggle.enabled)
                Mod.Log.Warn($"{tag} [keys]: {toggleName} is not live {Hotkeys.ProbeDelayFrames} frames after the " +
                             "load (probable key conflict with a vanilla action, InputConflictResolution.cs:138-198) — rebind it");
        }

        /// <summary>Disables the keys until the next load; the error line is written once (true when this call wrote it).</summary>
        public bool Fail(string text)
        {
            Disabled = true;
            if (m_ErrorLogged)
                return false;
            m_ErrorLogged = true;
            Mod.Log.Error(text);
            return true;
        }
    }
}
