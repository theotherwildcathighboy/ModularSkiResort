// KeyHintTests - KeyHintRules (r25 hubbuild, contract 93): the hub's key hints print the player's own binding as "Ctrl+Shift+T", with the
// modifiers in the fixed order Ctrl, Shift, Alt, and "" for an unbound action. Literal expectations (an oracle table, not the code's rules).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace BindingBatch
{
    internal static class KeyHintTests
    {
        internal static void Run(Func<bool, string, string, bool> check)
        {
            var rows = new (string path, string[] mods, string expected)[]
            {
                ("<Keyboard>/t", new[] { "<Keyboard>/ctrl", "<Keyboard>/shift" }, "Ctrl+Shift+T"),
                ("<Keyboard>/t", new[] { "<Keyboard>/shift", "<Keyboard>/ctrl" }, "Ctrl+Shift+T"),   // stored order does not matter
                ("<Keyboard>/g", new[] { "<Keyboard>/alt" }, "Alt+G"),
                ("<Keyboard>/g", new[] { "<Keyboard>/shift" }, "Shift+G"),
                ("<Keyboard>/g", new[] { "<Keyboard>/alt", "<Keyboard>/ctrl" }, "Ctrl+Alt+G"),
                ("<Keyboard>/enter", new string[0], "Enter"),
                ("<Keyboard>/enter", null, "Enter"),
                ("<Keyboard>/numpadEnter", null, "Numpad Enter"),
                ("<Keyboard>/escape", null, "Esc"),
                ("<Keyboard>/f5", null, "F5"),
                ("<Keyboard>/1", null, "1"),
                ("<Keyboard>/backquote", new[] { "<Keyboard>/ctrl" }, "Ctrl+`"),
                ("<Keyboard>/pageUp", null, "Page Up"),
                ("", new[] { "<Keyboard>/ctrl" }, ""),       // unbound: no hint, even with a modifier left over
                (null, null, ""),
            };
            foreach (var r in rows)
            {
                string got = KeyHintRules.Chord(r.path, r.mods);
                check(got == r.expected, "keyhint " + (r.path ?? "null"), "Chord=\"" + got + "\", expected \"" + r.expected + "\"");
            }
            check(KeyHintRules.KeyName("<Keyboard>/") == "", "keyhint slash", "a path ending in '/' is unbound");
        }
    }
}
