// Stand-ins for the game types that Settings/SkiResortSettings.cs and Settings/LocaleEN.cs name, so the real two files compile here and
// SettingsPageTests can read the options page by reflection. Attribute shapes: Game.Settings, 1.7.0f1 decompile. Locale id shapes:
// Game.Modding/ModSetting.cs:303-371. Nothing here copies game behavior.

using System;
using System.Collections.Generic;

namespace Colossal
{
    public interface IDictionaryEntryError { }

    public interface IDictionarySource
    {
        IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts);
        void Unload();
    }
}

namespace Colossal.IO.AssetDatabase
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class FileLocationAttribute : Attribute
    {
        public readonly string fileName;
        public FileLocationAttribute(string fileName) { this.fileName = fileName; }
    }
}

namespace Game.Input
{
    public enum BindingKeyboard { None = 0, Enter = 2, G, J, L, Q, T }
    public enum ActionType { Button }
    public struct ProxyBinding { }
}

namespace Game.Settings
{
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUIHiddenAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUIAdvancedAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUIButtonAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUIConfirmationAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
    public sealed class SettingsUISectionAttribute : Attribute
    {
        public readonly string tab, group;
        public SettingsUISectionAttribute(string tab, string group) { this.tab = tab; this.group = group; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class SettingsUITabOrderAttribute : Attribute
    {
        public readonly string[] tabs;
        public SettingsUITabOrderAttribute(params string[] tabs) { this.tabs = tabs; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class SettingsUIGroupOrderAttribute : Attribute
    {
        public readonly string[] groups;
        public SettingsUIGroupOrderAttribute(params string[] groups) { this.groups = groups; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class SettingsUIShowGroupNameAttribute : Attribute
    {
        public readonly string[] groups;
        public SettingsUIShowGroupNameAttribute(params string[] groups) { this.groups = groups; }
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUISliderAttribute : Attribute
    {
        public float min;
        public float max = 100f;
        public float step = 1f;
        public string unit = "integer";
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUIDisableByConditionAttribute : Attribute
    {
        public readonly Type checkType;
        public readonly string checkMethod;
        public SettingsUIDisableByConditionAttribute(Type checkType, string checkMethod) { this.checkType = checkType; this.checkMethod = checkMethod; }
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUIHideByConditionAttribute : Attribute
    {
        public readonly Type checkType;
        public readonly string checkMethod;
        public SettingsUIHideByConditionAttribute(Type checkType, string checkMethod) { this.checkType = checkType; this.checkMethod = checkMethod; }
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class SettingsUIKeyboardActionAttribute : Attribute
    {
        public readonly string name;
        public SettingsUIKeyboardActionAttribute(string name) { this.name = name; }
        public SettingsUIKeyboardActionAttribute(string name, Game.Input.ActionType type, params string[] customUsages) { this.name = name; }
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingsUIKeyboardBindingAttribute : Attribute
    {
        public readonly string actionName;
        public SettingsUIKeyboardBindingAttribute(string actionName) { this.actionName = actionName; }
        public SettingsUIKeyboardBindingAttribute(Game.Input.BindingKeyboard defaultKey, string actionName, bool alt = false, bool ctrl = false, bool shift = false)
        {
            this.actionName = actionName;
        }
    }
}

namespace Game.Modding
{
    public interface IMod { }

    public abstract class ModSetting
    {
        protected ModSetting(IMod mod) { }
        public bool keyBindingRegistered => false;
        public int Saves { get; private set; }
        public abstract void SetDefaults();
        public virtual void Apply() { }
        public void ApplyAndSave() { Apply(); Saves++; }
        protected void ResetKeyBindings() { }
        public string GetSettingsLocaleID() => "Options.SECTION";
        public string GetOptionTabLocaleID(string tab) => $"Options.TAB[{tab}]";
        public string GetOptionGroupLocaleID(string group) => $"Options.GROUP[{group}]";
        public string GetOptionLabelLocaleID(string option) => $"Options.OPTION[{option}]";
        public string GetOptionDescLocaleID(string option) => $"Options.OPTION_DESCRIPTION[{option}]";
        public string GetOptionWarningLocaleID(string option) => $"Options.WARNING[{option}]";
        public string GetEnumValueLocaleID<T>(T value) where T : Enum => $"Options.{typeof(T).Name}[{value}]";
        public string GetBindingMapLocaleID() => "Options.INPUT_MAP";
        public string GetBindingKeyLocaleID(string action) => $"Options.OPTION[{action}/binding]";
        public string GetBindingKeyHintLocaleID(string action) => $"Common.ACTION[{action}]";
    }
}

namespace SkiResortMod
{
    internal static partial class Mod
    {
        public static SkiResortMod.Settings.SkiResortSettings Settings { get; set; }
    }
}

namespace SkiResortMod.Systems
{
    internal static class SkiDiagnostics { public static void CopyToClipboard(string source) { } }
    internal static class SkiHazardSystem { public static void RequestTestAvalanche() { } }
    internal static class SkiDeleteAllSystem
    {
        public static void Request(string source) { }
        public static bool Unavailable() => true;
    }
}
