// Polls the three glade-tool keys and the dump-diagnostics key at SystemUpdatePhase.UIUpdate (every frame, paused or not).
// An inactive tool never ticks, so the tool cannot poll its own toggle (ToolBaseSystem.cs:310, ToolSystem.cs:312-327).
// toggle (Ctrl+Shift+G) -> tool.IsActive ? Deactivate() : TryActivate("hotkey").
// Dump (Ctrl+Alt+G) is polled BEFORE the toggle and the gate below.
// GladeNextMode (Alt+G) -> tool.ToggleTarget, GladeNextVariant (Shift+G) -> tool.StepLevel: ONLY while the tool is active (no double toggle).
// Mod actions start DISABLED and exist only after Mod.OnLoad calls RegisterKeyBindings (the system retries resolution at every load).
// OnGameLoadingComplete enables each action per game mode. A mod action always loses a key conflict to an enabled vanilla action.
// The system works in Game mode only. An isGameLoading guard applies (GameManager.cs:262-272). A one-shot "!!!" disables the hotkeys
// until the next load.
// Engine notes: EngineNotes/SkiGladeHotkeySystem.md

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Input;
using Game.SceneFlow;
using Game.Tools;
using SkiResortMod.Settings;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiGladeHotkeySystem : GameSystemBase
    {
        /// <summary>UIUpdate frames between arming and the one-shot "not live" check (as QuickRunsHotkeySystem).</summary>
        private const int ProbeDelayFrames = 120;

        private const int SlotToggle = 0, SlotVariant = 1, SlotMode = 2, SlotDump = 3, SlotCount = 4;
        private static readonly string[] SlotNames =
        {
            SkiResortSettings.ActToggleGlade, SkiResortSettings.ActGladeNextVariant,
            SkiResortSettings.ActGladeNextMode, SkiResortSettings.ActDumpDiagnostics,
        };

        private SkiGladeToolSystem m_Tool;
        private SkiRunDrawFeedbackSystem m_Feedback;
        private ToolSystem m_ToolSystem;
        private AreaToolSystem m_AreaTool;
        private ProxyAction m_Toggle;
        private ProxyAction m_NextVariant;
        private ProxyAction m_NextMode;
        private ProxyAction m_Dump;
        private readonly ProxyAction[] m_Slots = new ProxyAction[SlotCount];

        // Per-load state — reset at OnGameLoadingComplete.
        private bool m_Armed;          // at least one action group armed
        private bool m_GladeArmed;     // toggle + next variant + next mode resolved and enabled
        private bool m_DumpArmed;      // dump action resolved and enabled (independent)
        private bool m_Disabled;
        private bool m_ErrorLogged;
        private bool m_DumpOffLogged;  // the "diagnostics off" refusal, once per load
        private int m_ProbeCountdown = -1;

        /// <summary>One-line hotkey status for the "Ski Glades" developer tab. The system writes it at arm and probe time, so the 10 Hz
        /// tab getter costs nothing.</summary>
        public string StatusLine { get; private set; } = "not armed (no city loaded yet)";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<SkiGladeToolSystem>();
            m_Feedback = World.GetOrCreateSystemManaged<SkiRunDrawFeedbackSystem>();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_AreaTool = World.GetOrCreateSystemManaged<AreaToolSystem>();
            TryResolveActions();
            Mod.Log.Info($"{nameof(SkiGladeHotkeySystem)} created (glade key actions " +
                         $"{(GladeActionsResolved() ? "resolved" : "not resolved yet")}, dump key action " +
                         $"{(m_Dump != null ? "resolved" : "not resolved yet")} — each retried at every load)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Armed = false;
            m_GladeArmed = false;
            m_DumpArmed = false;
            m_Disabled = false;
            m_ErrorLogged = false;
            m_DumpOffLogged = false;
            m_ProbeCountdown = -1;

            // shouldBeEnabled = mode.IsGame() (GameModeExtensions.cs:21-24)
            bool inGame = mode.IsGame();
            try
            {
                if (!GladeActionsResolved() || m_Dump == null)
                    TryResolveActions();

                SetActionsEnabled(inGame);

                if (!inGame)
                {
                    StatusLine = $"inert (game mode {mode})";
                    return;
                }

                m_GladeArmed = GladeActionsResolved();
                m_DumpArmed = m_Dump != null;
                if (!m_GladeArmed)
                {
                    // An incomplete glade group is never polled: leave none of it live.
                    for (int i = 0; i < SlotDump; i++)
                    {
                        if (m_Slots[i] != null)
                            m_Slots[i].shouldBeEnabled = false;
                    }
                    Mod.Log.Warn("Glade: glade hotkeys inert — key actions not registered " +
                                 $"({DescribeMissing()}; Settings.RegisterKeyBindings missing or failed in " +
                                 "Mod.OnLoad; ModSetting.cs:289-292 returns null until it runs). The 'Ski " +
                                 "Glades' developer tab still activates the tool.");
                }
                if (!m_DumpArmed)
                {
                    Mod.Log.Warn("Glade: dump hotkey inert — action '" + SkiResortSettings.ActDumpDiagnostics +
                                 "' not registered (RegisterKeyBindings missing or failed in Mod.OnLoad). " +
                                 "The developer tabs' 'Dump' buttons still work.");
                }
                if (!m_GladeArmed && !m_DumpArmed)
                {
                    StatusLine = "INERT — key actions not registered";
                    return;
                }

                m_Armed = true;
                m_ProbeCountdown = ProbeDelayFrames;
                string bindings = DescribeBindings(withState: false);
                StatusLine = "armed — " + bindings;
                SkiLog.Armed("Glade hotkeys", $"Glade: hotkeys ARMED — {bindings}; glade keys {(m_GladeArmed ? "armed" : "INERT")}, " +
                             $"dump key {(m_DumpArmed ? "armed" : "INERT")} (resolved independently, R3); " +
                             "polled every frame at UIUpdate (paused included); dump first (any tool: area tool → " +
                             "run feedback dump, glade tool → glade dump, otherwise both), then toggle always, " +
                             $"{SkiResortSettings.ActGladeNextMode} (interior / tree line) and " +
                             $"{SkiResortSettings.ActGladeNextVariant} (tree density 1-8) only while the tool is " +
                             $"active; one WARN if an armed key is not live {ProbeDelayFrames} frames after the load");
            }
            catch (Exception e)
            {
                m_Disabled = true;
                SafeDisableActions();
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiGladeHotkeySystem)} EXCEPTION during load " +
                                  $"setup — glade and dump hotkeys disabled until the next game load:\n{e}");
                }
            }
        }

        protected override void OnUpdate()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;

                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;

                if (m_ProbeCountdown > 0 && --m_ProbeCountdown == 0)
                    ProbeNotLive();

                // The dump key first, in any tool, independent of the glade keys
                if (m_DumpArmed && m_Dump.WasPressedThisFrame())
                    DispatchDump();

                if (!m_GladeArmed)
                    return;

                if (m_Toggle.WasPressedThisFrame())
                {
                    if (m_Tool.IsActive)
                    {
                        Mod.Log.Info("Glade: hotkey toggle — deactivating the glade tool");
                        m_Tool.Deactivate();
                    }
                    else
                    {
                        // TryActivate owns the gating (armed, not disabled, Game mode) and logs its own refusal reason
                        bool ok = m_Tool.TryActivate("hotkey");
                        Mod.Log.Info($"Glade: hotkey toggle — activate {(ok ? "ok" : "refused")}");
                    }
                    // A toggle frame never also forwards target/density (the activation lands in the next ToolUpdate, ToolSystem.cs:312-327)
                    return;
                }

                if (!m_Tool.IsActive)
                    return;

                // GladeNextMode toggles run interior / tree line, GladeNextVariant steps the tree density 1..8 with wrap. The tool writes one
                // line per press ("Glade: target -> Tree line - hotkey").
                if (m_NextMode.WasPressedThisFrame())
                    m_Tool.ToggleTarget("hotkey");
                if (m_NextVariant.WasPressedThisFrame())
                    m_Tool.StepLevel("hotkey");
            }
            catch (Exception e)
            {
                m_Disabled = true;
                SafeDisableActions();
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    StatusLine = "DISABLED by exception (see mod log)";
                    Mod.Log.Error($"!!! {nameof(SkiGladeHotkeySystem)} EXCEPTION — glade and dump " +
                                  $"hotkeys disabled until the next game load:\n{e}");
                }
            }
        }


        /// <summary>Each dump has its own try/catch (both DumpToLog bodies also catch internally), so a failing dump costs one WARN, never
        /// the hotkeys.</summary>
        private void DispatchDump()
        {
            // A developer aid: a player who hits the chord by accident gets one line, not a page of state
            if (!SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
            {
                if (!m_DumpOffLogged)
                {
                    m_DumpOffLogged = true;
                    Mod.Log.Info("Glade: hotkey dump ignored — turn on Options > Diagnostics > Measurement diagnostics to use it");
                }
                return;
            }
            bool area = m_ToolSystem.activeTool == m_AreaTool;   // ToolSystem.cs:84-99
            bool glade = m_Tool.IsActive;
            string context = area ? "area tool" : glade ? "glade tool" : "tool '" + ActiveToolId() + "': both dumps";
            Mod.Log.Info($"Glade: hotkey dump ({context}) — action live {m_Dump.enabled}");
            if (area || !glade)
                SafeDump("run feedback", m_Feedback.DumpToLog);
            if (glade || !area)
                SafeDump("glade tool", m_Tool.DumpToLog);
        }

        private static void SafeDump(string what, Action dump)
        {
            try
            {
                dump();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Glade: hotkey dump — {what} dump failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private string ActiveToolId()
        {
            ToolBaseSystem tool = m_ToolSystem.activeTool;
            return tool == null ? "none" : tool.toolID;   // ToolBaseSystem.cs:142
        }


        private bool GladeActionsResolved()
        {
            return m_Toggle != null && m_NextVariant != null && m_NextMode != null;
        }

        /// <summary>Finds each action in our input map, independently: a failed lookup costs only that action. Null-tolerant: OnLoad
        /// assigns Mod.Settings before system registration, but RegisterKeyBindings may have failed (try/caught there).</summary>
        private void TryResolveActions()
        {
            SkiResortSettings settings = Mod.Settings;
            if (settings == null || !settings.keyBindingRegistered)   // ModSetting.cs:30, 230
                return;
            if (m_Toggle == null) m_Toggle = TryGet(settings, SkiResortSettings.ActToggleGlade);
            if (m_NextVariant == null) m_NextVariant = TryGet(settings, SkiResortSettings.ActGladeNextVariant);
            if (m_NextMode == null) m_NextMode = TryGet(settings, SkiResortSettings.ActGladeNextMode);
            if (m_Dump == null) m_Dump = TryGet(settings, SkiResortSettings.ActDumpDiagnostics);
            m_Slots[SlotToggle] = m_Toggle;
            m_Slots[SlotVariant] = m_NextVariant;
            m_Slots[SlotMode] = m_NextMode;
            m_Slots[SlotDump] = m_Dump;
        }

        private static ProxyAction TryGet(SkiResortSettings settings, string name)
        {
            try
            {
                return settings.GetAction(name);   // ModSetting.cs:289-292
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Glade: key action lookup '{name}' failed (that key is inert): {e.Message}");
                return null;
            }
        }

        private void SetActionsEnabled(bool enabled)
        {
            // Not built-in, so the setter cannot throw (ProxyAction.cs:334-337)
            for (int i = 0; i < SlotCount; i++)
            {
                if (m_Slots[i] != null)
                    m_Slots[i].shouldBeEnabled = enabled;
            }
        }

        private void SafeDisableActions()
        {
            try { SetActionsEnabled(false); }
            catch (Exception) { /*already in the failure path. The "!!!" line carries the cause*/ }
        }

        private string DescribeMissing()
        {
            var sb = new StringBuilder(64);
            for (int i = 0; i < SlotDump; i++)
            {
                if (m_Slots[i] != null)
                    continue;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(SlotNames[i]);
            }
            return sb.Length == 0 ? "none missing" : "missing " + sb;
        }

        /// <summary>One-shot, ProbeDelayFrames after arming: a WARN when an armed action is not live (a lost key conflict or a masked
        /// keyboard). The dev tab's status line then shows each action's state.</summary>
        private void ProbeNotLive()
        {
            bool anyOff = false;
            for (int i = 0; i < SlotCount; i++)
            {
                ProxyAction a = m_Slots[i];
                if (a != null && (i == SlotDump ? m_DumpArmed : m_GladeArmed) && !a.enabled)
                    anyOff = true;
            }
            string line = DescribeBindings(withState: true);
            StatusLine = "armed — " + line;
            if (anyOff)
                Mod.Log.Warn($"Glade: hotkey probe — {line} {ProbeDelayFrames} frames after the load: a key that should be live is NOT " +
                             "(probable key conflict with a vanilla action, InputConflictResolution.cs:138-198) — rebind it under Options → " +
                             "Modular Ski Resort → Key bindings");
        }

        private string DescribeBindings(bool withState)
        {
            var sb = new StringBuilder(200);
            for (int i = 0; i < SlotCount; i++)
            {
                if (i > 0)
                    sb.Append(", ");
                AppendAction(sb, SlotNames[i], m_Slots[i], withState);
            }
            return sb.ToString();
        }

        private static void AppendAction(StringBuilder sb, string name, ProxyAction action, bool withState)
        {
            sb.Append(name).Append('=');
            if (action == null)
            {
                sb.Append("MISSING");
                return;
            }
            sb.Append(FormatBinding(action));
            if (withState)
                sb.Append(action.enabled ? " [live]" : " [NOT live]");
        }

        /// <summary>"ctrl+g"-style text from the action's current (possibly rebound) bindings (ProxyAction.bindings, ProxyAction.cs:204-217).
        /// Hand-formatted: ProxyBinding.ToString dereferences m_Modifiers without a null check (ProxyBinding.cs:773-776).</summary>
        private static string FormatBinding(ProxyAction action)
        {
            foreach (ProxyBinding b in action.bindings)
            {
                if (!b.isSet)
                    continue;
                var sb = new StringBuilder(24);
                IReadOnlyList<ProxyModifier> mods = b.modifiers;   // null-safe getter, :518-528
                for (int i = 0; i < mods.Count; i++)
                    sb.Append(StripDevice(mods[i].m_Path)).Append('+');
                sb.Append(StripDevice(b.path));
                return sb.ToString();
            }
            return "unbound";
        }

        private static string StripDevice(string path)
        {
            if (string.IsNullOrEmpty(path))
                return "?";
            int slash = path.LastIndexOf('/');
            return slash >= 0 && slash < path.Length - 1 ? path.Substring(slash + 1) : path;
        }
    }
}
