// SkiResortHubUISystem.KeyHints.cs - `keyHints` (bindings.ts KeyHints): the player's current key for each of our
// actions, as the build dock's status line prints them ("Ctrl+Shift+T"). Keys can be rebound in Options, so the hub never prints a default:
// it reads ProxyAction.bindings (ProxyAction.cs:204-217) through KeyHintRules (pure, BindingBatch KeyHintTests). "" = unbound (the hint is
// left out). The chord text changes only when the player rebinds, so the binding is recomputed every KeyHintFrames while observed, and
// ValueBinding drops an equal value. A panel binding: no Demand.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Game.Input;

namespace SkiResortMod.Systems
{
    public partial class SkiResortHubUISystem
    {
        /// <summary>bindings.ts KeyHints. Every field is written every time (one shape, the Gameface rule).</summary>
        public struct HubKeyHints : IJsonWritable, IEquatable<HubKeyHints>
        {
            public string Trail, LiftLine, Build, CatTrack, CatDelete, SkiWay, Glade, GladeDensity, GladeTarget, Planner, Slope;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.KeyHints");
                writer.PropertyName("trail");
                writer.Write(Trail ?? "");
                writer.PropertyName("liftLine");
                writer.Write(LiftLine ?? "");
                writer.PropertyName("build");
                writer.Write(Build ?? "");
                writer.PropertyName("catTrack");
                writer.Write(CatTrack ?? "");
                writer.PropertyName("catDelete");
                writer.Write(CatDelete ?? "");
                writer.PropertyName("skiWay");
                writer.Write(SkiWay ?? "");
                writer.PropertyName("glade");
                writer.Write(Glade ?? "");
                writer.PropertyName("gladeDensity");
                writer.Write(GladeDensity ?? "");
                writer.PropertyName("gladeTarget");
                writer.Write(GladeTarget ?? "");
                writer.PropertyName("planner");
                writer.Write(Planner ?? "");
                writer.PropertyName("slope");
                writer.Write(Slope ?? "");
                writer.TypeEnd();
            }

            public bool Equals(HubKeyHints o) =>
                Trail == o.Trail && LiftLine == o.LiftLine && Build == o.Build && CatTrack == o.CatTrack && CatDelete == o.CatDelete &&
                SkiWay == o.SkiWay && Glade == o.Glade && GladeDensity == o.GladeDensity && GladeTarget == o.GladeTarget &&
                Planner == o.Planner && Slope == o.Slope;
            public override bool Equals(object obj) => obj is HubKeyHints o && Equals(o);
            public override int GetHashCode() => (Trail ?? "").GetHashCode() ^ (LiftLine ?? "").GetHashCode();
        }

        private const int KeyHintFrames = 30;
        private ValueBinding<HubKeyHints> m_KeyHintsBinding;
        private int m_KeyHintsFrame = int.MinValue;

        private void PushKeyHints()
        {
            if (m_KeyHintsBinding == null || !m_KeyHintsBinding.active)
                return;
            int frame = UnityEngine.Time.frameCount;
            if (frame - m_KeyHintsFrame < KeyHintFrames && m_KeyHintsFrame != int.MinValue)
                return;
            m_KeyHintsFrame = frame;
            m_KeyHintsBinding.Update(new HubKeyHints
            {
                Trail = ChordOf(Settings.SkiResortSettings.ActToggleTrailTool),
                LiftLine = ChordOf(Settings.SkiResortSettings.ActToggleLiftLine),
                Build = ChordOf(Settings.SkiResortSettings.ActBuildLiftLine),
                CatTrack = ChordOf(Settings.SkiResortSettings.ActToggleCatTrackGrade),
                CatDelete = ChordOf(Settings.SkiResortSettings.ActCatTrackDeleteMode),
                SkiWay = ChordOf(Settings.SkiResortSettings.ActCatTrackSkiWay),
                Glade = ChordOf(Settings.SkiResortSettings.ActToggleGlade),
                GladeDensity = ChordOf(Settings.SkiResortSettings.ActGladeNextVariant),
                GladeTarget = ChordOf(Settings.SkiResortSettings.ActGladeNextMode),
                Planner = ChordOf(Settings.SkiResortSettings.ActToggleQuickRuns),
                Slope = ChordOf(Settings.SkiResortSettings.ActToggleSlopeOverlay),
            });
        }

        /// <summary>The first set keyboard binding of our action, as text ("" when unbound or not registered).</summary>
        private static readonly List<string> s_ChordMods = new List<string>(3);

        private static string ChordOf(string action)
        {
            ProxyAction a;
            try
            {
                a = Mod.Settings?.GetAction(action);   // ModSetting.cs:289-292
            }
            catch (Exception)
            {
                return "";
            }
            if (a == null)
                return "";
            List<string> mods = s_ChordMods;   // r238: one scratch list (main thread only), not a new one per action every 30 frames
            foreach (ProxyBinding b in a.bindings)
            {
                if (!b.isSet)
                    continue;
                mods.Clear();
                IReadOnlyList<ProxyModifier> m = b.modifiers;   // null-safe getter (ProxyBinding.cs:518-528)
                for (int i = 0; i < m.Count; i++)
                    mods.Add(m[i].m_Path);
                return KeyHintRules.Chord(b.path, mods);
            }
            return "";
        }
    }
}
