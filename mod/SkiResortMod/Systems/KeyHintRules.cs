// KeyHintRules - the hub's key hints (r25 hubbuild, contract 93): one key chord as the player reads it ("Ctrl+Shift+T"), built from a
// ProxyBinding's control path and its modifier paths (ProxyAction.bindings, ProxyAction.cs:204-217; ProxyBinding.modifiers is null-safe,
// :518-528). Keys can be rebound, so the hub never prints a default: it prints what the player's bindings say, and "" for an unbound action
// (the hint is then left out). Pure (no game types): BindingBatch KeyHintTests runs it headless.
// Modifiers print in the fixed order Ctrl, Shift, Alt (the game's own key caps read that way), whatever order the binding stores them in.

using System;
using System.Collections.Generic;
using System.Text;

namespace SkiResortMod.Systems
{
    public static class KeyHintRules
    {
        /// <summary>The chord text for one binding, or "" when <paramref name="path"/> is empty (unbound).</summary>
        public static string Chord(string path, IReadOnlyList<string> modifierPaths)
        {
            string key = KeyName(path);
            if (key.Length == 0)
                return "";
            bool ctrl = false, shift = false, alt = false;
            if (modifierPaths != null)
            {
                for (int i = 0; i < modifierPaths.Count; i++)
                {
                    string m = Control(modifierPaths[i]);
                    if (m.EndsWith("ctrl", StringComparison.OrdinalIgnoreCase) || m.EndsWith("control", StringComparison.OrdinalIgnoreCase))
                        ctrl = true;
                    else if (m.EndsWith("shift", StringComparison.OrdinalIgnoreCase))
                        shift = true;
                    else if (m.EndsWith("alt", StringComparison.OrdinalIgnoreCase))
                        alt = true;
                }
            }
            var sb = new StringBuilder(24);
            if (ctrl)
                sb.Append("Ctrl+");
            if (shift)
                sb.Append("Shift+");
            if (alt)
                sb.Append("Alt+");
            return sb.Append(key).ToString();
        }

        /// <summary>The key's printed name: "<Keyboard>/t" is "T", "<Keyboard>/enter" is "Enter", "<Keyboard>/escape" is "Esc",
        /// "<Keyboard>/numpadEnter" is "Numpad Enter". "" for an empty path.</summary>
        public static string KeyName(string path)
        {
            string c = Control(path);
            if (c.Length == 0)
                return "";
            switch (c.ToLowerInvariant())
            {
                case "escape": return "Esc";
                case "backquote": return "`";
                case "minus": return "-";
                case "equals": return "=";
                case "leftbracket": return "[";
                case "rightbracket": return "]";
                case "semicolon": return ";";
                case "quote": return "'";
                case "comma": return ",";
                case "period": return ".";
                case "slash": return "/";
                case "backslash": return "\\";
                case "pageup": return "Page Up";
                case "pagedown": return "Page Down";
                case "uparrow": return "Up";
                case "downarrow": return "Down";
                case "leftarrow": return "Left";
                case "rightarrow": return "Right";
            }
            if (c.Length == 1)
                return c.ToUpperInvariant();
            // camelCase control names ("numpadEnter", "f5") read as words: "Numpad Enter", "F5"
            var sb = new StringBuilder(c.Length + 4);
            sb.Append(char.ToUpperInvariant(c[0]));
            for (int i = 1; i < c.Length; i++)
            {
                if (char.IsUpper(c[i]))
                    sb.Append(' ');
                sb.Append(c[i]);
            }
            return sb.ToString();
        }

        /// <summary>The control part of a path: "<Keyboard>/t" is "t" (the text after the last '/'); "" for null or empty.</summary>
        private static string Control(string path)
        {
            if (string.IsNullOrEmpty(path))
                return "";
            int slash = path.LastIndexOf('/');
            return slash >= 0 ? path.Substring(slash + 1) : path;
        }
    }
}
