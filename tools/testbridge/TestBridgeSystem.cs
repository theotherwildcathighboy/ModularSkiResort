// The command surface: one call binding, JSON in and out (ref/ops.md). Bindings run on the main thread, so commands read and write
// directly, like the game's own debug menu buttons. Timed input runs as a step sequence in TestBridgeSystem.Steps.cs.

using System;
using System.Reflection;
using Colossal.UI.Binding;
using Game.City;
using Game.Common;
using Game.Input;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem : UISystemBase
    {
        private CameraUpdateSystem m_Camera;
        private TerrainSystem m_Terrain;
        private ToolSystem m_Tools;
        private ToolRaycastSystem m_ToolRaycast;
        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private ClimateSystem m_Climate;
        private CitySystem m_City;
        private PrefabSystem m_Prefabs;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Tools = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ToolRaycast = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            AddBinding(new CallBinding<string, string>("skitest", "cmd", Command));
            WatchErrors();
            CreateReady();
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            TickReady();
            TickPerf();
            TickSequence();
            TickTrailer();
            TickPointer();
            TickLoadCheck();
            TickTourism();
            TickMarket();
            TickSeat();
            TickSaveAt();
            TickDestroyWatch();
        }

        protected override void OnDestroy()
        {
            UnwatchErrors();
            DestroyReady();
            NativeInput.ReleaseAll();
            ReleasePointer();
            ReleaseLiveMap();
            base.OnDestroy();
        }

        /// <summary>An op slower than this (ms) reports opMs and writes one log line.</summary>
        private const double SlowOpMs = 50.0;

        private string Command(string json)
        {
            try
            {
                JObject args = JObject.Parse(string.IsNullOrEmpty(json) ? "{}" : json);
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                string op = (string)args["op"] ?? "status";
                JObject result = Run(op, args);
                result["ok"] = true;
                // An op that holds the main thread for a frame's worth shows up in a perf window; say which and how long
                double opMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (opMs > SlowOpMs)
                {
                    result["opMs"] = Math.Round(opMs, 1);
                    Mod.Log.Info($"Op '{op}' held the main thread {opMs:F1} ms (> {SlowOpMs:0} ms)");
                }
                return result.ToString(Formatting.None);
            }
            catch (Exception e)
            {
                // A reflected call into the mod throws TargetInvocationException ("Exception has been thrown by the target of an
                // invocation"): report the mod's own exception
                Exception inner = e;
                while (inner is TargetInvocationException && inner.InnerException != null)
                    inner = inner.InnerException;
                Mod.Log.Warn($"Command failed: {json}: {e}");
                return new JObject { ["ok"] = false, ["error"] = inner.GetType().Name + ": " + inner.Message }.ToString(Formatting.None);
            }
        }

        private JObject Run(string op, JObject args)
        {
            switch (op)
            {
                case "status": return Status();
                case "ready": return ReadyState();
                case "settings": return SettingsCommand(args);
                case "roads": return RoadsCommand(args);   // road edges with kind, width and name in the panorama scene form (TestBridgeSystem.Roads.cs)
                case "hazard": return HazardCommand(args);   // mountain hazards read, forced storm / slide / destroy (TestBridgeSystem.Hazard.cs)
                case "modsetting": return ModSettingCommand(args);   // the ski mod's live settings (TestBridgeSystem.ModSetting.cs)
                case "chairdump": return ChairDumpCommand(args);   // ChairPinSystem ride-view counters + its dev dump in the mod log (TestBridgeSystem.ChairDump.cs)
                case "trailMap": return TrailMapCommand(args);   // the hub's trailMap payload to a file for the harness (TestBridgeSystem.TrailMap.cs)
                case "hover": return Hover();
                case "project": return ProjectCommand(args);
                case "camera": SetCamera(args); return CameraState();
                case "photo": return PhotoCommand(args);
                case "sim": return SetSimulation(args);
                case "time": return AdvanceTime(args);
                case "money": return AddMoney(args);
                case "climate": return SetClimate(args);
                case "seq": return StartSequence(args);
                case "seqStatus": return SequenceState();
                case "abort": return AbortSequence();
                case "dump": return DumpQuery(args);
                case "entity": return DumpEntity(args);
                case "errors": return Errors(args);
                case "tool": return ActivateTool(args);
                case "prefabs": return FindPrefabs(args);
                case "unlock": return UnlockAll();
                case "milestone": return NextMilestone();
                case "demand": return UnlimitedDemand();
                case "heights": return Heights(args);
                case "snow": return SnowCommand(args);
                case "runSnow": return RunSnowCommand(args);
                case "runTexels": return RunTexelsCommand(args);
                case "perf": return PerfCommand(args);
                case "tiles": return UnlockTiles();
                case "pm": return PhotoMode(args);
                case "comp": return EditComponents(args);
                case "util": return UtilityCommand(args);
                case "offgrid": return OffGridCommand(args);
                case "prefabFlags": return PrefabFlags(args);
                case "autosave": return SetAutoSave(args);
                case "saveTarget": return SaveTarget(args);
                case "saveat": return SaveAtCommand(args);   // save the instant a condition holds
                case "pathprobe": return PathProbeCommand(args);   // why a home-to-building trip finds no route (TestBridgeSystem.PathProbe.cs)
                case "areanodes": return AreaNodesCommand(args);   // reshape one area of a placed building (TestBridgeSystem.AreaNodes.cs)
                case "trains": return TrainsCommand(args);
                case "campath": return CamPathCommand(args);
                case "ui": return UiCommand(args);
                case "terrain": return TerrainCommand(args);
                case "wind": return WindCommand(args);
                case "fps": return FpsCommand(args);
                case "overlay": return OverlayCommand(args);
                case "pointer": return PointerCommand(args);
                case "package": return PackageCommand(args);
                case "loadcheck": return LoadCheckCommand(args);
                case "census": return CensusCommand(args);   // what differs between two loads (TestBridgeSystem.Census.cs)
                case "leftovers": return LeftoversCommand(args);   // saved records without an object: count, plant (TestBridgeSystem.Leftovers.cs)
                case "prefabalias": return PrefabAliasCommand(args);
                case "playset": return PlaysetCommand(args);
                case "tourism": return TourismCommand(args);
                case "market": return MarketCommand(args);   // who the guests are and what they can pay (TestBridgeSystem.Market.cs)
                case "transit": return TransitCommand(args);   // public transport lines and depots, and a line's vehicles (TestBridgeSystem.Transit.cs)
                case "line": return LineCommand(args);   // a new line's prefabs and stops, the route tool, delete a line (TestBridgeSystem.Line.cs)
                case "why": return WhyCommand(args);   // one citizen's reasons, or everybody on the way to a place (TestBridgeSystem.Why.cs)
                case "trip": return TripCommand(args);   // one way by car, transit and on foot: start, then read (TestBridgeSystem.Trip.cs)
                case "parking": return ParkingCommand(args);   // car places around a point and whose cars stand there (TestBridgeSystem.Parking.cs)
                case "signs": return SignsCommand(args);   // hand-placed trail signs: state (TestBridgeSystem.Signs.cs)
                case "worldpick": return WorldPickCommand(args);   // world pick: state, aimCim, aimTrail (TestBridgeSystem.WorldPick.cs)
                case "shed": return ShedCommand(args);   // snow sheds: status, edges, hosts under, traffic under (TestBridgeSystem.Shed.cs)
                case "lvstub": return LvStubCommand(args);   // the FG LV service and the old-save stub move (TestBridgeSystem.LvStub.cs)
                case "windows": return WindowsCommand(args);   // _Win lit share (presence read / forced set, texture census; TestBridgeSystem.Windows.cs)
                case "looks": return LooksCommand(args);   // look A/Bs: lodge mesh, tram-station lights (TestBridgeSystem.Looks.cs)
                case "upkeep": return UpkeepCommand();
                case "dayLedger": return DayLedgerCommand();   // SkiResortDaySystem.DevRead (per-area day rows)
                case "dayKill": return DayKillCommand();   // one real exception inside a day ledger hook (kill switch)
                case "lodgeSeats": return LodgeSeatsCommand();   // the Lodge seats fold's numbers and their age
                case "summer": return SummerCommand(args);   // calendar to summer, climate overrides off, snow removed (TestBridgeSystem.Summer.cs)
                case "ledgerAdd": return LedgerAddCommand(args);   // lesson income into the ledger (short money form)
                case "seat": return SeatCommand(args);
                case "fixture": return FixtureCommand(args);
                case "hook": return HookCommand(args);
                case "rider": return RiderCommand(args);
                case "chirp": return ChirpCommand(args);   // TestBridgeSystem.Chirp.cs
                case "patrol": return PatrolCommand(args);   // TestBridgeSystem.Patrol.cs
                case "skier": return SkierCommand(args);
                case "outfits": return OutfitsCommand(args);   // the winter outfits, the warm pools, the drawn pick check (TestBridgeSystem.Outfits.cs)
                case "livemap": return LiveMapCommand(args);   // the live:// trail map texture spike (dev only)
                case "labels": return LabelsCommand();   // trail and plan label counts (drawn, hidden as too narrow) and state (TestBridgeSystem.Labels.cs)
                case "denyNames": return DenyNamesCommand(args);   // visible names against the local deny list before a photo (TestBridgeSystem.DenyNames.cs)
                default: throw new ArgumentException($"unknown op '{op}'");
            }
        }

        private JObject Status(bool includeSequence = true)
        {
            var result = new JObject
            {
                ["bridgeBuild"] = BridgeBuild(),
                ["errorSerial"] = ErrorSerial(),
                ["frame"] = UnityEngine.Time.frameCount,
                ["gameMode"] = GameManager.instance.gameMode.ToString(),
                ["ready"] = ReadyState(),
                ["preloads"] = m_Preloads,
                ["focused"] = NativeInput.FocusedGameWindow() != IntPtr.Zero,
                ["screen"] = new JArray(Screen.width, Screen.height),
                ["hover"] = Hover(),
            };
            if (includeSequence)
                result["seq"] = SequenceState();
            if (m_Camera.gamePlayController != null)
                result["camera"] = CameraState();
            if (m_City.City != Entity.Null)
            {
                result["sim"] = new JObject { ["speed"] = m_Simulation.selectedSpeed, ["frameIndex"] = m_Simulation.frameIndex };
                result["time"] = TimeState();
                result["money"] = EntityManager.GetComponentData<PlayerMoney>(m_City.City).money;
                result["climate"] = ClimateState();
            }
            return result;
        }

        private JObject Hover()
        {
            var result = new JObject { ["mouseOverUI"] = Game.Input.InputManager.instance.mouseOverUI };
            if (NativeInput.TryGetCursorClient(out int x, out int y))
                result["cursor"] = new JArray(x, y);
            if (Mouse.current != null)
            {
                Vector2 p = Mouse.current.position.ReadValue();
                result["gameCursor"] = new JArray(Math.Round(p.x), Math.Round(Screen.height - 1 - p.y));
            }
            if (m_Tools.activeTool != null)
            {
                result["tool"] = m_Tools.activeTool.toolID;
                result["prefab"] = m_Tools.activePrefab?.name;
                result["canApply"] = ToolCanApply();
            }
            if (m_City.City != Entity.Null && m_ToolRaycast.GetRaycastResult(out RaycastResult hit))
            {
                result["hit"] = new JObject
                {
                    ["position"] = Vec(hit.m_Hit.m_HitPosition),
                    ["entity"] = EntityId(hit.m_Hit.m_HitEntity),
                    ["owner"] = EntityId(hit.m_Owner),
                    ["ownerPrefab"] = PrefabNameOf(hit.m_Owner),
                };
            }
            return result;
        }

        /// <summary>Whether the game would take a click of the active tool now: no error on its preview (ToolBaseSystem.GetAllowApply).
        /// Free of the language, unlike the tooltip. True without a preview too, so read `hit` with it.</summary>
        private bool ToolCanApply()
        {
            EntityQuery errors = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Tools.Error>());
            try
            {
                return (m_Tools.ignoreErrors || errors.IsEmptyIgnoreFilter)
                    && !World.GetOrCreateSystemManaged<OriginalDeletedSystem>().GetOriginalDeletedResult(0);
            }
            finally
            {
                errors.Dispose();
            }
        }

        private JObject ProjectCommand(JObject args)
        {
            float3 world = WorldPoint(args);
            Vector3 screen = m_Camera.activeCamera.WorldToScreenPoint(world);
            return new JObject
            {
                ["world"] = Vec(world),
                ["client"] = new JArray(Math.Round(screen.x), Math.Round(Screen.height - 1 - screen.y)),
                ["inFront"] = screen.z > 0f,
                ["safe"] = IsSafeTarget(screen),
            };
        }

        /// <summary>The world point of a command: wx, wz and optionally wy. Without wy the point sits on the terrain.</summary>
        private float3 WorldPoint(JObject args)
        {
            float x = (float)args["wx"];
            float z = (float)args["wz"];
            float y = args["wy"] != null ? (float)args["wy"] : TerrainHeight(x, z);
            return new float3(x, y, z);
        }

        private float TerrainHeight(float x, float z)
        {
            TerrainHeightData data = m_Terrain.GetHeightData();
            if (!data.isCreated)
                throw new InvalidOperationException("no terrain loaded");
            return TerrainUtils.SampleHeight(ref data, new float3(x, 0f, z));
        }

        /// <summary>In front of the camera and clear of the 2 % edge band where edge scrolling starts (CameraController.cs:356-367).</summary>
        private static bool IsSafeTarget(Vector3 screen)
        {
            float marginX = Screen.width * 0.03f;
            float marginY = Screen.height * 0.03f;
            return screen.z > 0f && screen.x > marginX && screen.x < Screen.width - marginX
                && screen.y > marginY && screen.y < Screen.height - marginY;
        }

        // `name` is a bare file name (no folder parts, ".png" appended). `dir` is an absolute folder the caller picks. So a test
        // collects its shots where it reports them (default: Screenshots under the game's user data folder). This code creates the
        // folder, so a bad `dir` fails this reply instead of the capture frame. The reply's `path` is the file to read.
        private static JObject PhotoCommand(JObject args)
        {
            string name = (string)args["name"] ?? "shot";
            if (name.Length == 0 || name.Trim('.').Length == 0 || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException($"photo: name '{name}' must be a bare file name; put the folder in dir");
            string dir = (string)args["dir"];
            if (dir != null && !System.IO.Path.IsPathRooted(dir))
                throw new ArgumentException($"photo: dir '{dir}' must be an absolute path");
            string folder = System.IO.Path.GetFullPath(dir ?? System.IO.Path.Combine(Application.persistentDataPath, "Screenshots"));
            System.IO.Directory.CreateDirectory(folder);
            string path = System.IO.Path.Combine(folder, name + ".png");
            GameManager.instance.StartCoroutine(Photo(path, (bool?)args["ui"] ?? false));
            return new JObject { ["path"] = path };
        }

        // Photo Mode's capture (PhotoModeUISystem.CaptureScreenshot), so the file is what its button would save.
        private static System.Collections.IEnumerator Photo(string path, bool withUI)
        {
            var ui = GameManager.instance.userInterface;
            if (ui != null && !withUI)
                ui.view.enabled = false;
            yield return new WaitForEndOfFrame();
            Texture2D texture = Colossal.PSI.Common.PlatformManager.instance.TakeScreenshotAsTexture();
            System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.Destroy(texture);
            if (ui != null)
                ui.view.enabled = true;
        }

        private void SetCamera(JObject args)
        {
            var camera = m_Camera.gamePlayController;
            if (camera == null)
                throw new InvalidOperationException("no gameplay camera");
            // A hub focus leaves the orbit controller active, which would ignore everything below.
            if (m_Camera.activeCameraController != (IGameCameraController)camera)
            {
                camera.TryMatchPosition(m_Camera.activeCameraController);
                m_Camera.activeCameraController = camera;
            }
            if (args["wx"] != null)
                camera.pivot = (Vector3)WorldPoint(args);
            if (args["zoom"] != null)
                camera.zoom = (float)args["zoom"];
            float2 angle = camera.angle;
            if (args["yaw"] != null)
                angle.x = (float)args["yaw"];
            if (args["tilt"] != null)
                angle.y = (float)args["tilt"];
            camera.angle = angle;
        }

        private JObject CameraState()
        {
            var camera = m_Camera.gamePlayController;
            return new JObject
            {
                ["pivot"] = Vec(camera.pivot),
                ["position"] = Vec(camera.position),
                ["zoom"] = Math.Round(camera.zoom, 1),
                ["yaw"] = Math.Round(camera.angle.x, 1),
                ["tilt"] = Math.Round(camera.angle.y, 1),
            };
        }

        // A speed op replaces whatever is pending. While the game holds the pause itself (a dialog's pause barrier, or the app is
        // constrained), TimeUISystem forces speed 0 and restores a remembered speed when the hold ends (TimeUISystem.cs:119-150,
        // 1.7.0f1). A plain write of selectedSpeed was captured there: "8" then "0" during a hold came out as 8 afterward. So the
        // op writes what the hold restores, the way the speed buttons do (SetSimulationSpeed / SetSimulationPaused, :234-253).
        private JObject SetSimulation(JObject args)
        {
            bool held = false;
            if (args["speed"] != null)
            {
                float speed = (float)args["speed"];
                var ui = World.GetExistingSystemManaged<Game.UI.InGame.TimeUISystem>();
                if (ui != null)
                {
                    held = !(bool)TimeUiField("m_HasFocus").GetValue(ui)
                        || (bool)typeof(Game.UI.InGame.TimeUISystem).GetProperty("pausedBarrierActive", kFields).GetValue(ui);
                    // Resume after the hold only for a running speed. Not held: nothing is pending.
                    TimeUiField("m_UnpausedBeforeForcedPause").SetValue(ui, held && speed > 0f);
                    if (speed > 0f)
                        TimeUiField("m_SpeedBeforePause").SetValue(ui, speed);
                }
                m_Simulation.selectedSpeed = held ? 0f : speed;
            }
            var result = new JObject { ["speed"] = m_Simulation.selectedSpeed, ["frameIndex"] = m_Simulation.frameIndex };
            if (held)
                result["held"] = true; // the speed applies when the dialog closes or the window is back
            return result;
        }

        private static System.Reflection.FieldInfo TimeUiField(string name)
        {
            return typeof(Game.UI.InGame.TimeUISystem).GetField(name, kFields)
                ?? throw new InvalidOperationException($"TimeUISystem has no field {name} (game update?)");
        }

        // DebugAdvanceTime writes TimeData at once, but dateTime / normalizedTime / normalizedDate come from TimeSystem's cache, which
        // updates only while the sim runs (SystemOrder.cs:369). Paused, a jump read as not applied, and a second one stacked on it.
        private JObject AdvanceTime(JObject args)
        {
            m_Time.DebugAdvanceTime((int)args["minutes"]);
            m_Time.Update();
            return TimeState();
        }

        private JObject TimeState()
        {
            return new JObject
            {
                ["dateTime"] = m_Time.GetCurrentDateTime().ToString("yyyy-MM-dd HH:mm"),
                ["normalizedTime"] = Math.Round(m_Time.normalizedTime, 4),
                ["normalizedDate"] = Math.Round(m_Time.normalizedDate, 4),
            };
        }

        private JObject AddMoney(JObject args)
        {
            PlayerMoney money = EntityManager.GetComponentData<PlayerMoney>(m_City.City);
            if (args["add"] != null)
                money.Add((int)args["add"]);
            if (args["unlimited"] != null)
                money.m_Unlimited = (bool)args["unlimited"];
            EntityManager.SetComponentData(m_City.City, money);
            return new JObject { ["money"] = money.money, ["unlimited"] = money.m_Unlimited };
        }

        private JObject SetClimate(JObject args)
        {
            // The climate prefab is a saved value of the city: switch it on a throwaway run only.
            if (args["prefab"] != null)
                m_Climate.currentClimate = FindPrefabEntity((string)args["prefab"]);
            Override(m_Climate.currentDate, args["date"]);
            Override(m_Climate.temperature, args["temperature"]);
            Override(m_Climate.precipitation, args["precipitation"]);
            Override(m_Climate.cloudiness, args["cloudiness"]);
            return ClimateState();
        }

        /// <summary>A number overrides the property. null hands it back to the simulation. A missing key leaves it as it is.</summary>
        private static void Override(Game.OverridableProperty<float> property, JToken value)
        {
            if (value == null)
                return;
            if (value.Type == JTokenType.Null)
                property.overrideState = false;
            else
                property.overrideValue = (float)value;
        }

        private JObject ClimateState()
        {
            return new JObject
            {
                ["prefab"] = m_Climate.currentClimate == Unity.Entities.Entity.Null ? null : m_Prefabs.GetPrefabName(m_Climate.currentClimate),
                ["date"] = Property(m_Climate.currentDate),
                ["temperature"] = Property(m_Climate.temperature),
                ["precipitation"] = Property(m_Climate.precipitation),
                ["cloudiness"] = Property(m_Climate.cloudiness),
            };
        }

        private static JObject Property(Game.OverridableProperty<float> property)
        {
            return new JObject { ["value"] = Math.Round((float)property, 3), ["overridden"] = property.overrideState };
        }

        private static JArray Vec(float3 v)
        {
            return new JArray(Math.Round(v.x, 2), Math.Round(v.y, 2), Math.Round(v.z, 2));
        }

        private static string EntityId(Entity entity)
        {
            return $"{entity.Index}:{entity.Version}";
        }

        private string PrefabNameOf(Entity entity)
        {
            if (entity == Entity.Null || !EntityManager.HasComponent<PrefabRef>(entity))
                return null;
            return m_Prefabs.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab);
        }
    }
}
