// Op "package": the Editor's package step for the release .cok, without the hand selection (README.md, "Packaging the release .cok").
// It resolves tools/shipped-prefabs.json to the user database's PrefabAssets and fills the game's own DependencyCollector with them,
// as the Editor's package panel does when you add assets (Game.UI.Editor/PackagePanelSystem.cs:331-339, decompile 1.6.4f1). The real
// mode then calls the same PackageHelper.CreatePackage as the panel's Create Package button (PackagePanelSystem.cs:216-222): compile
// the closure (DependencyCollector.cs:267-276), copy it to a staging database, resave the prefabs, convert the surfaces to virtual
// texturing and add the package to AssetDatabase.packages (PackageHelper.cs:73-121), which writes
// %USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.packages\<main asset>.cok.
// It NEVER uploads: no PdxAssetUploadHandle, no Paradox Mods call. The upload stays the owner's `dotnet publish` of the hybrid item.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using Game.SceneFlow;
using Game.UI.Editor;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private sealed class PackageJob
        {
            public string main;
            public string name;
            public DateTime started;
            public DateTime? finished;
            public string message;
            public float progress;
            public bool? success;
            public string path;
            public long bytes;
            public string error;
            public int closure;
        }

        private PackageJob m_PackageJob;

        // args: list (absolute path of shipped-prefabs.json, required), dry (default true), icons (the folder of the hub Card PNGs; default
        // gamedata-mirror/ImportedData/SkiResortIcons next to the list's repo root), main (the main asset; default the first entry of
        // the list), name (the package and .cok name; default the main asset's name, as the Editor does), status (only the state of the last real run), show (rows per
        // detail list, default 40).
        private JObject PackageCommand(JObject args)
        {
            if ((bool?)args["status"] ?? false)
                return PackageStatus();
            if (m_PackageJob != null && m_PackageJob.finished == null)
                throw new InvalidOperationException("a package build is running: {op:\"package\",status:true}");

            string listPath = (string)args["list"];
            if (string.IsNullOrEmpty(listPath) || !Path.IsPathRooted(listPath) || !File.Exists(listPath))
                throw new ArgumentException("list: the absolute path of tools/shipped-prefabs.json");
            bool dry = (bool?)args["dry"] ?? true;
            string packageName = (string)args["name"];
            if (packageName != null && (packageName.Length == 0 || packageName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                throw new ArgumentException("name: a bare file name");
            int show = (int?)args["show"] ?? 40;
            var shipped = (JArray)JObject.Parse(File.ReadAllText(listPath))["prefabs"];

            // Index the user database (ImportedData) once: by content id and by name. The Editor's panel offers exactly this database
            // (PackagePanelSystem.cs:416).
            var userPrefabs = AssetDatabase.user.GetAssets(default(SearchFilter<PrefabAsset>)).ToList();
            var byGuid = new Dictionary<Colossal.Hash128, PrefabAsset>();
            var byName = new Dictionary<string, List<PrefabAsset>>(StringComparer.OrdinalIgnoreCase);
            foreach (PrefabAsset a in userPrefabs)
            {
                byGuid[a.id.guid] = a;
                if (!byName.TryGetValue(a.name, out var list))
                    byName[a.name] = list = new List<PrefabAsset>();
                list.Add(a);
            }

            var roots = new List<AssetData>();
            var missing = new JArray();
            var nameOnly = new JArray();
            foreach (JObject row in shipped)
            {
                string name = (string)row["name"];
                string cid = (string)row["cid"];
                if (!string.IsNullOrEmpty(cid) && Colossal.Hash128.TryParse(cid, out Colossal.Hash128 guid) && byGuid.TryGetValue(guid, out PrefabAsset hit))
                {
                    roots.Add(hit);
                    continue;
                }
                // A content id that does not resolve would make check-cok report CID; list it so the dry run shows it first.
                string stem = Path.GetFileNameWithoutExtension((string)row["file"] ?? name);
                if ((byName.TryGetValue(name, out var named) || byName.TryGetValue(stem, out named)) && named.Count == 1)
                {
                    nameOnly.Add(new JObject { ["name"] = name, ["frozenCid"] = cid, ["dbCid"] = named[0].id.guid.ToString() });
                    roots.Add(named[0]);
                    continue;
                }
                missing.Add(name);
            }

            AssetData main = roots.FirstOrDefault();
            string mainName = (string)args["main"];
            if (!string.IsNullOrEmpty(mainName))
            {
                main = roots.FirstOrDefault(r => string.Equals(r.name, mainName, StringComparison.OrdinalIgnoreCase));
                if (main == null)
                    throw new ArgumentException($"main '{mainName}' is not one of the resolved shipped prefabs");
            }

            // The hub's Card icons (T210, buildItems.ts) are loaded by asset id and referenced by NO prefab, and the collector only follows
            // references (DependencyCollector.cs CollectPrefabReferences: AssetReference fields and UIIconField strings), so they would not be
            // packed (1.0.1 shipped without them: check-cok ICON). Resolve each <Name>Card.png.cid of the mirror to its ImageAsset in the user
            // database (ImageAsset = the asset type of .png: ImageAsset.kExtensions, Colossal.IO.AssetDatabase/ImageAsset.cs:32, and of the Editor's
            // own image pickers, ImageAssetCollector.cs:38) and add them as extra roots.
            string iconDir = (string)args["icons"] ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(listPath), "..", "gamedata-mirror", "ImportedData", "SkiResortIcons"));
            var iconRoots = new List<AssetData>();
            var iconsMissing = new JArray();
            int iconsWanted = 0;
            if (!Directory.Exists(iconDir))
            {
                iconsMissing.Add("icon folder not found: " + iconDir);
            }
            else
            {
                var images = new Dictionary<Colossal.Hash128, ImageAsset>();
                foreach (ImageAsset image in AssetDatabase.user.GetAssets(default(SearchFilter<ImageAsset>)))
                    images[image.id.guid] = image;
                foreach (string cidFile in Directory.GetFiles(iconDir, "*Card.png.cid").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    iconsWanted++;
                    string iconName = Path.GetFileName(cidFile).Replace(".cid", "");
                    if (Colossal.Hash128.TryParse(File.ReadAllText(cidFile).Trim(), out Colossal.Hash128 iconGuid) && images.TryGetValue(iconGuid, out ImageAsset iconAsset))
                        iconRoots.Add(iconAsset);
                    else
                        iconsMissing.Add(iconName);
                }
            }

            // The collector's first asset becomes the main asset (DependencyCollector.cs:146-149).
            var collector = new DependencyCollector();
            if (main != null)
            {
                collector.AddAssets(new[] { main }.Concat(roots.Where(r => r != main)).Concat(iconRoots));
            }
            AssetData[] closure = collector.CompileAllAssets();

            // Render references of RenderPrefab SUBCLASSES (slot 15, 2026-12-08). The collector walks fields with GetFields(Instance | Public |
            // NonPublic | FlattenHierarchy) (DependencyCollector.cs CollectPrefabReferences, decompile 1.7.0f1). .NET returns no private field of
            // a base class that way, and m_GeometryAsset / m_SurfaceAssets are private on RenderPrefab (RenderPrefab.cs:21, 27). So a plain
            // RenderPrefab packs its mesh, but a NetPiecePrefab (: RenderPrefab, the only subclass) packs its prefab without its Geometry and
            // Surfaces. Candidate 1 of slot 15 did exactly that with the three SkiSnowShed PieceB meshes: MeshSystem.GetMaterialIndex threw at
            // the menu and the 1.0.5 load ended in 0xC0000005. Audit every RenderPrefab of the closure, add each referenced asset that the
            // closure lacks as an extra root (the collector then follows a Surface to its textures), and refuse a real run on any reference
            // that does not resolve.
            var renderAdded = new List<AssetData>();
            var renderUnresolved = new JArray();
            int renderPrefabs = 0, renderRefs = 0;
            FieldInfo geometryField = typeof(global::Game.Prefabs.RenderPrefab).GetField("m_GeometryAsset", BindingFlags.Instance | BindingFlags.NonPublic);
            var inClosure = new HashSet<AssetData>(closure);
            var renderRoots = new HashSet<AssetData>();
            var renderExternal = new HashSet<AssetData>();
            var renderExternalSample = new JArray();
            foreach (PrefabAsset pa in closure.OfType<PrefabAsset>())
            {
                if (!(pa.Load() is global::Game.Prefabs.RenderPrefab rp))
                    continue;
                renderPrefabs++;
                var guids = new List<(string, Colossal.Hash128)>();
                if (geometryField?.GetValue(rp) is AssetReference geo)
                    guids.Add(("geometry", geo.guid));
                for (int i = 0; i < rp.materialCount; i++)
                    guids.Add(("surface " + i, rp.GetSurfaceAssetGuid(i)));
                foreach (var (what, g) in guids)
                {
                    if (g == default(Colossal.Hash128))
                        continue;
                    renderRefs++;
                    if (!AssetDatabase.global.TryGetAsset(g, out AssetData target) || target == null)
                    {
                        renderUnresolved.Add($"{rp.name} ({rp.GetType().Name}) {what} {g}: not in any database");
                        continue;
                    }
                    // Slot 15b: a reference into the game's own database (vanilla, e.g. the still rope meshes' Cable Lane Mesh geometry and the
                    // Powerline Cables surface, preflight $VanillaAssetCids) ships with the game: never pack it. The ef63cf13 audit added the
                    // three of them as roots (closure byDatabase Game 3, each a 3.7 GB source archive). Only user-database assets are added.
                    if (target.database != AssetDatabase.user)
                    {
                        if (renderExternal.Add(target))
                            renderExternalSample.Add($"{target.name} ({target.GetType().Name}) in {target.database}, by {rp.name} {what}");
                        continue;
                    }
                    if (!inClosure.Contains(target) && renderRoots.Add(target))
                        renderAdded.Add(target);
                }
            }
            if (renderAdded.Count > 0 && main != null)
            {
                collector.AddAssets(renderAdded);
                closure = collector.CompileAllAssets();
                inClosure = new HashSet<AssetData>(closure);
                foreach (AssetData a in renderAdded.Where(a => !inClosure.Contains(a)))
                    renderUnresolved.Add($"{a.name} ({a.GetType().Name}): resolved in {(a.database == AssetDatabase.user ? "user" : a.database?.ToString())}, not in the closure after adding it");
            }

            // An icon that resolved but did not land in the closure is as missing as one that did not resolve.
            var closureSet = new HashSet<AssetData>(closure);
            foreach (AssetData icon in iconRoots.Where(i => !closureSet.Contains(i)))
                iconsMissing.Add(icon.name + " (resolved, not in the closure)");

            var shippedIds = new HashSet<AssetData>(roots);
            var extraPrefabs = closure.OfType<PrefabAsset>().Where(a => !shippedIds.Contains(a)).Select(a => a.name).OrderBy(n => n).ToList();
            var byType = new JObject();
            var byDatabase = new JObject();
            long totalBytes = 0;
            var biggest = new List<(string, long)>();
            foreach (AssetData a in closure)
            {
                string type = a.GetType().Name;
                byType[type] = ((int?)byType[type] ?? 0) + 1;
                string db = a.database == AssetDatabase.user ? "user" : (a.database?.ToString() ?? "?");
                byDatabase[db] = ((int?)byDatabase[db] ?? 0) + 1;
                long size = 0;
                try { if (!string.IsNullOrEmpty(a.path) && File.Exists(a.path)) size = new FileInfo(a.path).Length; }
                catch (Exception) { }
                totalBytes += size;
                biggest.Add((a.name + " (" + type + ")", size));
            }
            var unselected = userPrefabs.Where(a => !shippedIds.Contains(a) && !collector.Contains(a)).Select(a => a.name).OrderBy(n => n).ToList();

            var result = new JObject
            {
                ["mode"] = dry ? "dry" : "real",
                ["gameMode"] = GameManager.instance.gameMode.ToString(),
                ["shipped"] = shipped.Count,
                ["found"] = roots.Count,
                ["missing"] = missing,
                ["cidMismatch"] = nameOnly,
                ["main"] = main?.name,
                ["packageName"] = packageName ?? main?.name,
                ["closure"] = new JObject
                {
                    ["assets"] = closure.Length,
                    ["bytes"] = totalBytes,
                    ["mb"] = Math.Round(totalBytes / 1048576.0, 1),
                    ["byType"] = byType,
                    ["byDatabase"] = byDatabase,
                    ["biggest"] = new JArray(biggest.OrderByDescending(b => b.Item2).Take(10).Select(b => b.Item1 + " " + Math.Round(b.Item2 / 1048576.0, 1) + " MB")),
                },
                ["extraPrefabsInClosure"] = new JArray(extraPrefabs.Take(show)),
                ["extraPrefabsInClosureCount"] = extraPrefabs.Count,
                ["iconsWanted"] = iconsWanted,
                ["iconsFound"] = iconRoots.Count(closureSet.Contains),
                ["iconsMissing"] = iconsMissing,
                ["renderPrefabs"] = renderPrefabs,
                ["renderRefs"] = renderRefs,
                ["renderRefsAdded"] = renderAdded.Count,
                ["renderRefsAddedSample"] = new JArray(renderAdded.Take(show).Select(a => a.name + " (" + a.GetType().Name + ")")),
                ["renderRefsUnresolved"] = renderUnresolved,
                ["renderRefsVanilla"] = renderExternal.Count,
                ["renderRefsVanillaSample"] = renderExternalSample,
                ["modDependencies"] = new JArray(collector.modDependencies),
                ["dlcDependencies"] = new JArray(collector.dlcDependencies.Select(d => d.ToString())),
                ["userPrefabs"] = userPrefabs.Count,
                ["userPrefabsLeftOut"] = unselected.Count,
                ["userPrefabsLeftOutSample"] = new JArray(unselected.Take(show)),
            };
            if (dry)
                return result;

            if (missing.Count > 0 || nameOnly.Count > 0)
                throw new InvalidOperationException($"refusing a real run: {missing.Count} missing, {nameOnly.Count} content-id mismatches (run dry first)");
            if (iconsMissing.Count > 0 || iconsWanted == 0)
                throw new InvalidOperationException($"refusing a real run: hub icons iconsWanted {iconsWanted}, {iconsMissing.Count} missing (see the dry run; the Card PNGs are in ImportedData/SkiResortIcons)");
            if (renderUnresolved.Count > 0)
                throw new InvalidOperationException($"refusing a real run: {renderUnresolved.Count} render reference(s) not packable (renderRefsUnresolved in the dry run)");
            if (collector.modDependencies.Count > 0 || collector.dlcDependencies.Count > 0)
                throw new InvalidOperationException("refusing a real run: the closure has mod or DLC dependencies (see the dry run)");
            if (GameManager.instance.gameMode != global::Game.GameMode.Editor)
                throw new InvalidOperationException($"the real run needs the Editor (game mode is {GameManager.instance.gameMode}): start with --startEditor");

            var job = new PackageJob { main = main.name, started = DateTime.Now, closure = closure.Length };
            m_PackageJob = job;
            Mod.Log.Info($"package: building '{packageName ?? main.name}' (main asset {main.name}) from {roots.Count} shipped prefabs, closure {closure.Length} assets, {totalBytes / 1048576} MB");
            // The panel's button calls OnCreatePackage, which awaits this same task (PackageHelper.cs:20-23). Its continuations come back to
            // the main thread, so the bridge stays responsive only between steps: the resave and the VT conversion block frames.
            Action<string, float> onProgress = (message, progress) =>
            {
                if (!string.IsNullOrEmpty(message))
                    job.message = message;
                job.progress = progress;
            };
            Task<PackageAsset> build;
            if (string.IsNullOrEmpty(packageName))
            {
                build = PackageHelper.CreatePackage(collector, onProgress);
            }
            else
            {
                // CreatePackage names the package after the main asset (PackageHelper.cs:38) and hands the name to the private
                // BuildPackage(packageName, mainAsset, assets, dependencies, progress) (:73), which uses it for the staging folder, the backup
                // folder and AssetDatabase.packages.AddAsset (:80, :83, :109) only. So this replays CreatePackage's lines 29-41 with our name:
                // same closure, same dependency data, same build. No file is renamed afterward.
                AssetData[] assets = collector.CompileAllAssets();
                var dependencies = new PackageDependencies.Data
                {
                    modDependencies = collector.modDependencies.ToArray(),
                    dlcDependencies = new string[0], // refused above when not empty
                    previews = collector.previews.Keys.ToArray(),
                };
                MethodInfo method = typeof(PackageHelper).GetMethod("BuildPackage", BindingFlags.NonPublic | BindingFlags.Static)
                    ?? throw new MissingMethodException("PackageHelper.BuildPackage is gone (game patch?): run without name");
                build = (Task<PackageAsset>)method.Invoke(null, new object[] { packageName, collector.mainAsset, assets, dependencies, onProgress });
            }
            job.name = packageName ?? main.name;
            build.ContinueWith(t =>
            {
                PackageAsset package = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                job.success = package != null;
                if (package != null)
                {
                    job.path = package.path;
                    try { job.bytes = new FileInfo(package.path).Length; } catch (Exception) { }
                }
                else
                {
                    job.error = t.Exception?.GetBaseException().Message ?? "the package build returned nothing: see Logs/Editor.log";
                }
                job.finished = DateTime.Now;
                Mod.Log.Info($"package: done, success {job.success}, {job.path}, {job.bytes} bytes, {job.error}");
            });
            result["started"] = true;
            result["poll"] = "{op:\"package\",status:true}";
            return result;
        }

        private JObject PackageStatus()
        {
            var job = m_PackageJob;
            if (job == null)
                return new JObject { ["state"] = "none" };
            return new JObject
            {
                ["state"] = job.finished == null ? "running" : (job.success == true ? "done" : "failed"),
                ["main"] = job.main,
                ["name"] = job.name,
                ["closure"] = job.closure,
                ["message"] = job.message,
                ["progress"] = Math.Round(job.progress, 3),
                ["seconds"] = Math.Round(((job.finished ?? DateTime.Now) - job.started).TotalSeconds, 1),
                ["path"] = job.path,
                ["bytes"] = job.bytes,
                ["mb"] = Math.Round(job.bytes / 1048576.0, 1),
                ["error"] = job.error,
            };
        }
    }
}
