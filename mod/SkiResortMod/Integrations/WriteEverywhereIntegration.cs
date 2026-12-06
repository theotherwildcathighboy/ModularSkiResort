// Optional integration: Write Everywhere (WE; Paradox Mods 92908, assembly "BelzontWE"). DECISIONS 752 (the rule), 754 / 756 (signs + boards),
// 770 (WE lands before 1.1, no stub blades); docs/research/1.1/T325-REPORT.md (the WE 73 API with file:line sources).
// THE ONLY FILE THAT NAMES A WRITE EVERYWHERE TYPE. Our mod loads, plays and saves the same without WE: a player without it only misses the
// junction gantries' names and the lift boards' printed rows (the T7 signposts and the plain board stand instead).
//   * Detect by assembly name (AppDomain), bind ONCE per session (the first OnGamePreload, TrailSignSystem: every mod's OnLoad has run, so
//     WE's systems exist whatever the load order), inside try / catch. One log line says what happened. Any failure or API change turns
//     only this extra off (JunctionSignSeam.NamesAvailable stays false); nothing else depends on it.
//   * Binding by reflection, no Harmony: WE's bridge classes are public static (BelzontWE.Bridge, marked [Obsolete(error)] so modules do not
//     link them; the author's template binds them with a Harmony reverse patch). Required: TemplatesManagementBridge.RegisterCustomTemplates
//     (Assembly, string) -> bool. Optional (a failure is noted in the line, the names still work): UpdateGroupBridge.
//     RegisterUpdateGroupNamespace / RegisterUpdateGroup (the blades' frozen group gets a name in WE's editor) and
//     RegisterFormulaUtilityClass (SkiSignWe gets a category in WE's formula picker).
//   * Data, not code, carries the text: <mod root>/WriteEverywhere/layouts/<prefab>.wedefault.xml (assets/we/junction/K45_WE/layouts, copied
//     by the csproj; written by assets/blender/junction_signs.py). Layouts registered by code apply by prefab NAME (sourceDb null in WE's
//     loader), so they work for the ImportedData prefabs of a dev build and for the packed .cok alike. They live outside the listing's
//     K45_WE folder on purpose: WE's asset route would load that folder a second time and print every name twice.
//   * The formulas are the public static methods of SkiResortMod.SkiSignWe below (Entity -> string). WE finds them by scanning every loaded
//     assembly (no registration needed), compiles each formula once and runs it on the main thread (JobChunkExtensions.Run): a dictionary
//     read on TrailSignSystem is safe. They never throw into WE and never allocate: the strings are finished by TrailSignSystem.
//   * Blade layouts carry the update group BladeGroup: WE evaluates the name once and then freezes it (a rename re-stands the gantry with new
//     entities, so a blade's name never changes in place). Board layouts carry no group: WE re-reads them on its own poll (about every 31
//     frames, only for boards near the camera), so Open / Closing / Closed, the wait and the last ride follow the lift without a call from us.
//   * Never saved: WE keeps prefab-layout text out of the city save (only texts placed on an entity by hand are saved), and our props are
//     never saved anyway (LivePath). A city saved with WE loads the same without it.

using System;
using System.IO;
using System.Reflection;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SkiResortMod.Integrations
{
    internal static class WriteEverywhereIntegration
    {
        public const string AssemblyName = "BelzontWE";

        /// <summary>The layouts under the mod root (SkiResortMod.csproj copies them there).</summary>
        public const string LayoutsSubfolder = "WriteEverywhere\\layouts";

        /// <summary>Our update group namespace (WE allows 4 per assembly, outside its reserved 62544-62575) and the blades' group. The
        /// second byte 0x14 makes the group entity-scoped in WE (WEUpdateGroupDomainBinder: a refresh names one blade, not all).</summary>
        public const ushort UpdateNamespace = 0x5352;
        public const uint BladeGroup = 0x53521401u;
        public const string BladeGroupLocaleKey = "SkiResort.Sign.WE_GROUP[Blade]";
        public const string FormulaCategory = "Ski Resort";

        public enum BindState : byte { NotTried = 0, Absent = 1, Bound = 2, Failed = 3 }

        public static BindState State { get; private set; }

        /// <summary>Binds once per session; later calls do nothing. Sets JunctionSignSeam.NamesAvailable. Never throws.</summary>
        public static void EnsureBound()
        {
            if (State != BindState.NotTried)
                return;
            string line;
            try
            {
                State = Bind(out line);
            }
            catch (Exception e)
            {
                State = BindState.Failed;
                line = $"{e.GetType().Name}: {e.Message}";
            }
            JunctionSignSeam.NamesAvailable = State == BindState.Bound;
            try
            {
                string head = "Optional mods: Write Everywhere ";
                if (State == BindState.Failed)
                    Mod.Log.Warn(head + "bind FAILED, junction gantries off and the plain lift boards stand (" + line + ")");
                else
                    Mod.Log.Info(head + line);
            }
            catch (Exception)
            {
                // the log must never take the integration down
            }
        }

        private static BindState Bind(out string line)
        {
            Assembly we = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name;
                try
                {
                    name = a.GetName().Name;
                }
                catch (Exception)
                {
                    continue;
                }
                if (name == AssemblyName)
                {
                    we = a;
                    break;
                }
            }
            if (we == null)
            {
                line = $"not installed (assembly {AssemblyName}): no junction gantries, the T7 signposts and the plain lift boards stand";
                return BindState.Absent;
            }
            string version = we.GetName().Version?.ToString() ?? "?";

            // our side first: every formula the layouts name exists (JunctionSignRules.WeFormulas, TB-JS16 checks the layouts)
            foreach (string f in JunctionSignRules.WeFormulas)
            {
                MethodInfo m = typeof(SkiSignWe).GetMethod(f, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Entity) }, null);
                if (m == null || m.ReturnType != typeof(string))
                {
                    line = $"{version}: our formula SkiSignWe.{f}(Entity) is missing";
                    return BindState.Failed;
                }
            }
            if (Mod.ModRootPath == null)
            {
                line = $"{version}: the mod folder is unknown (TryGetExecutableAsset failed)";
                return BindState.Failed;
            }
            string folder = Path.Combine(Mod.ModRootPath, LayoutsSubfolder);
            int layouts = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.wedefault.xml").Length : 0;
            if (layouts == 0)
            {
                line = $"{version}: no layouts in {LayoutsSubfolder} (a build without the WE layouts)";
                return BindState.Failed;
            }

            // the required bridge method
            Type templates = we.GetType("BelzontWE.Bridge.TemplatesManagementBridge", false);
            MethodInfo reg = templates?.GetMethod("RegisterCustomTemplates", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(Assembly), typeof(string) }, null);
            if (reg == null || reg.ReturnType != typeof(bool))
            {
                line = $"{version}: API changed (TemplatesManagementBridge.RegisterCustomTemplates(Assembly, string) -> bool not found)";
                return BindState.Failed;
            }
            var registerTemplates = (Func<Assembly, string, bool>)Delegate.CreateDelegate(typeof(Func<Assembly, string, bool>), reg);

            // the optional ones: names in WE's editor only
            string extras = Optional(we, out int extrasOk);

            Assembly ours = typeof(Mod).Assembly;
            if (!registerTemplates(ours, folder))
            {
                line = $"{version}: RegisterCustomTemplates refused {LayoutsSubfolder}";
                return BindState.Failed;
            }
            line = $"{version} bound: {layouts} layouts registered (junction blade names, lift board rows; text by WE, never saved); " +
                   $"extras {extrasOk} of 3{(extras.Length > 0 ? " (" + extras + ")" : "")}";
            return BindState.Bound;
        }

        /// <summary>The update group namespace, the blades' group and the formula category. Each is a courtesy for WE's editor: the text works
        /// without them (the layouts' group id freezes the blade text either way). Returns what failed, empty when all three took.</summary>
        private static string Optional(Assembly we, out int ok)
        {
            ok = 0;
            string failed = "";
            Assembly ours = typeof(Mod).Assembly;
            try
            {
                Type groups = we.GetType("BelzontWE.Bridge.UpdateGroupBridge", false);
                MethodInfo ns = groups?.GetMethod("RegisterUpdateGroupNamespace", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Assembly), typeof(ushort) }, null);
                MethodInfo group = groups?.GetMethod("RegisterUpdateGroup", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Assembly), typeof(uint), typeof(string) }, null);
                MethodInfo util = groups?.GetMethod("RegisterFormulaUtilityClass", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Type), typeof(string) }, null);
                bool nsOk = ns != null && ns.ReturnType == typeof(bool) && (bool)ns.Invoke(null, new object[] { ours, UpdateNamespace });
                if (nsOk)
                    ok++;
                else
                    failed += "namespace ";
                if (nsOk && group != null && group.ReturnType == typeof(bool) && (bool)group.Invoke(null, new object[] { ours, BladeGroup, BladeGroupLocaleKey }))
                    ok++;
                else
                    failed += "group ";
                if (util != null && util.ReturnType == typeof(bool) && (bool)util.Invoke(null, new object[] { typeof(SkiSignWe), FormulaCategory }))
                    ok++;
                else
                    failed += "category ";
            }
            catch (Exception e)
            {
                failed += e.GetType().Name + " ";
            }
            return failed.Trim();
        }
    }
}

namespace SkiResortMod
{
    /// <summary>The Write Everywhere formulas of our layouts ("&amp;SkiResortMod.SkiSignWe;Method"; the name WE matches is this type's full
    /// name). Each takes the entity WE draws on (our blade or board prop) and returns the finished string TrailSignSystem keeps for it: ""
    /// for anything else. Main thread (WE runs them with Run). Never throw, never allocate. See WriteEverywhereIntegration.</summary>
    public static class SkiSignWe
    {
        /// <summary>A junction blade's destination: the trail's name or the lift's name. T355a: the European scheme puts the trail's saved
        /// number before the name ("12 Falcon Plunge", the number on its disc); the North American scheme and every lift row keep the name
        /// alone. Format only: the blade's width plan still counts the name. T355b: a trail blade of a trail that showed closed when it stood
        /// reads "Name (Closed)" (SkiResort.Sign.CLOSED_SUFFIX; the live layer stands the gantry again on a change). T355b2: with the A2 sash
        /// prefabs loaded the sash says closed and the text stays the plain label; the suffix is the fallback without them.</summary>
        public static string BladeText(Entity blade)
        {
            try
            {
                TrailSignSystem s = TrailSignSystem.Current;
                if (s == null || !s.TryGetBladeText(blade, out TrailSignSystem.BladeText t) || t.Name == null)
                    return "";
                string label = t.Kind == RowKind.Trail && DisplayState.Scheme == GradeScheme.European && TrailNumberSystem.Current != null
                    ? TrailNumberSystem.Current.BladeLabeled(t.Target, t.Name)
                    : t.Name;
                return t.Kind == RowKind.Trail && t.Closed ? s.ClosedText(label) : label;
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>T355b: a trailhead's name strip text: the trail's name (the catalog's, as the blades read it); empty for any other entity.
        /// T355b2: <paramref name="board"/> is the SkiTrailheadNameStrip entity (stood only with WE names and a named trail), not the header.</summary>
        public static string TrailheadName(Entity board)
        {
            try
            {
                TrailSignSystem s = TrailSignSystem.Current;
                if (s == null || !s.TryGetTrailheadTrail(board, out Entity trail))
                    return "";
                return s.TrailheadNameOf(trail) ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>A lift board's header: the lift's name as the hub shows it.</summary>
        public static string LiftName(Entity board) => Row(board, 0);

        /// <summary>Open, Closing (Close lift on, riders still on the chairs) or Closed.</summary>
        public static string LiftStatus(Entity board) => Row(board, 1);

        /// <summary>"5 min wait", "No wait", or empty while the lift is not open or its capacity is unknown.</summary>
        public static string LiftWait(Entity board) => Row(board, 2);

        /// <summary>"Last ride 4:20 PM" (the game's 12 / 24 hour clock), empty when unknown.</summary>
        public static string LastRide(Entity board) => Row(board, 3);

        private static string Row(Entity board, int which)
        {
            try
            {
                TrailSignSystem s = TrailSignSystem.Current;
                if (s == null || !s.TryGetBoardRows(board, out TrailSignSystem.BoardRows r))
                    return "";
                string v = which == 0 ? r.Name : which == 1 ? r.StatusText : which == 2 ? r.WaitText : r.LastRideText;
                return v ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }
    }
}
