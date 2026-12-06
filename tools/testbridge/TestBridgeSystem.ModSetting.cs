// tools/testbridge/TestBridgeSystem.ModSetting.cs - test slot 6 op (r11/slot6-bridge). Dev bridge code, never player code.
//
// `modsetting` {name, value}: reads or sets one property of the ski mod's live settings object (SkiResortMod.Mod.Settings, by
//   reflection), the same object the Options page edits. No `name`: replies every public read/write property with its value. With
//   `name` and `value`: an enum takes its name ("European", "Metric"), a bool true / false, a number an int or float; then the op calls
//   the setting's Apply() (ModSetting.Apply, the onSettingsApplied event), not ApplyAndSave: nothing is written to a .coc file by the
//   op. The game still writes its settings at the quit: back up and restore the settings files around a slot.
//   A write-only bool property is an Options button (DeleteAllResortContent): `value` true presses it, as the Options page does after its
//   confirmation; use it only on a throwaway load that is never saved.
//   Why: the slot's poster checks need metric and imperial and the European grading scheme without driving the Options page by input.
using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private static object ModSettingsObject()
        {
            Type mod = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Mod")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("SkiResortMod.Mod is not loaded");
            PropertyInfo p = mod.GetProperty("Settings", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("SkiResortMod.Mod has no static Settings property");
            return p.GetValue(null) ?? throw new InvalidOperationException("SkiResortMod.Mod.Settings is null");
        }

        private static JToken SettingValue(object v)
        {
            if (v == null)
                return JValue.CreateNull();
            if (v is Enum)
                return v.ToString();
            if (v is bool || v is int || v is float || v is double || v is string)
                return JToken.FromObject(v);
            return v.ToString();
        }

        private JObject ModSettingCommand(JObject args)
        {
            object s = ModSettingsObject();
            Type t = s.GetType();
            string name = (string)args["name"];
            if (string.IsNullOrEmpty(name))
            {
                var all = new JObject();
                foreach (PropertyInfo p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(p => p.CanRead && p.CanWrite
                             && p.GetIndexParameters().Length == 0 && p.DeclaringType == t).OrderBy(p => p.Name))
                {
                    try { all[p.Name] = SettingValue(p.GetValue(s)); }
                    catch (Exception e) { all[p.Name] = "error: " + e.GetType().Name; }
                }
                return new JObject { ["type"] = t.FullName, ["values"] = all };
            }
            PropertyInfo prop = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new ArgumentException($"modsetting: {t.Name} has no public property '{name}'");
            object before = prop.CanRead ? prop.GetValue(s) : null;   // a write-only setter is an Options button (Delete all): no value to read
            JToken raw = args["value"] ?? throw new ArgumentException("modsetting: 'value' is missing");
            Type pt = prop.PropertyType;
            object value;
            if (pt.IsEnum)
                value = Enum.Parse(pt, (string)raw, true);
            else if (pt == typeof(bool))
                value = (bool)raw;
            else if (pt == typeof(int))
                value = (int)raw;
            else if (pt == typeof(float))
                value = (float)raw;
            else if (pt == typeof(string))
                value = (string)raw;
            else
                throw new ArgumentException($"modsetting: '{name}' is a {pt.Name}; the op sets enums, bools, ints, floats and strings only");
            prop.SetValue(s, value);
            MethodInfo apply = t.GetMethod("Apply", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            apply?.Invoke(s, null);
            object after = prop.CanRead ? prop.GetValue(s) : null;
            Mod.Log.Info($"modsetting: {name} {SettingValue(before)} -> {(prop.CanRead ? SettingValue(after).ToString() : "(button pressed)")} (Apply {(apply != null ? "called" : "missing")})");
            return new JObject
            {
                ["name"] = name,
                ["before"] = SettingValue(before),
                ["after"] = SettingValue(after),
                ["button"] = !prop.CanRead,
                ["applied"] = apply != null,
            };
        }
    }
}
