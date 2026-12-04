// The live:// spike for the trail map texture (wave 4 prep, docs research 1.1 TRAILMAP-TERRAIN-RESEARCH section 4, R3). Dev only: it lives
// in the bridge, so SkiResortMod.dll and the players' UI do not change. Nothing happens until the op is called; `off` undoes all of it.
// The question: can a mod answer a Gameface `live://<name>` image request with its own Texture2D, and does a refill show without a new URL?
// Route (decompile 1.7.0f1 Game.UI/GameUIResourceHandler.cs:165-185 and Game.UI.Menu/MenuUISystem.cs:907 for the vanilla side): an
// unknown live:// name reaches the public event Colossal.UI UserImagesManager.AllocateUserImageData (Func<string, int, int,
// ResourceResponse.UserImageData>, read from Colossal.UI.dll by reflection; no Colossal.UI decompile is kept). The handler answers our
// name with GetUserImageData(texture, ResourceType.Unmanaged, isDynamic: true) and every other name with null (vanilla goes on).
// Op: {op:"livemap", action: "on" | "refill" | "ptr" | "read" | "off", size: 512, phase: 0}
//   on      makes the RGBA32 Texture2D "SkiResortTrailMap" (size x size, no mips, bilinear), fills a test pattern (`phase` shifts it),
//           Apply()s it and subscribes the handler (once). Then show it in the UI: tools/testbridge/live-map-img.js (cdp-eval or game_eval).
//   refill  a new pattern (`phase`) into the same texture and Apply(): does the shown image change without a new URL (isDynamic)?
//   ptr     UpdateNativePtr(texture.GetNativeTexturePtr()) after a refill: the fallback when a plain refill does not show.
//   read    the counters: requests seen (every name, ours or not), our answers, the last name / width / height that reached the event (a
//           `?v=` suffix shows up here), the texture state.
//   off     unsubscribes, RemoveUserImageData(texture), destroys it.
// Engine surface: Colossal.UI (UIManager, UserImagesManager) and cohtml.Net (ResourceResponse.UserImageData). The bridge already
// references both; tools/game-surface-check.js reads only mod/SkiResortMod and Game.dll, so these calls have no lock line. R3 shipped in
// T328: the mod's copy is mod/SkiResortMod/Systems/TrailMapLiveImage.cs (image name SkiResortRelief, an extern lock row, PIPELINE section 7).

using System;
using Colossal.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const string kLiveMapName = "SkiResortTrailMap";
        private Texture2D m_LiveMap;
        private Func<string, int, int, cohtml.Net.ResourceResponse.UserImageData> m_LiveMapHandler;
        private int m_LiveMapRequests, m_LiveMapAnswers, m_LiveMapRefills;
        private string m_LiveMapLastName = "";
        private int m_LiveMapLastW, m_LiveMapLastH;
        private string m_LiveMapLastError = "";

        private JObject LiveMapCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            int size = Mathf.Clamp((int?)args["size"] ?? 512, 16, 2048);
            int phase = (int?)args["phase"] ?? 0;
            UserImagesManager images = UIManager.defaultUISystem?.userImagesManager;
            if (images == null)
                throw new InvalidOperationException("livemap: no UIManager.defaultUISystem.userImagesManager");
            switch (action)
            {
                case "on":
                    if (m_LiveMap == null || m_LiveMap.width != size)
                    {
                        if (m_LiveMap != null)
                            UnityEngine.Object.Destroy(m_LiveMap);
                        m_LiveMap = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = kLiveMapName, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                    }
                    FillLiveMap(phase);
                    if (m_LiveMapHandler == null)
                    {
                        m_LiveMapHandler = (name, w, h) =>
                        {
                            m_LiveMapRequests++;
                            m_LiveMapLastName = name ?? "";
                            m_LiveMapLastW = w;
                            m_LiveMapLastH = h;
                            if (m_LiveMap == null || name == null || name.IndexOf(kLiveMapName, StringComparison.Ordinal) < 0)
                                return null;
                            try
                            {
                                cohtml.Net.ResourceResponse.UserImageData data = images.GetUserImageData(m_LiveMap, UserImagesManager.ResourceType.Unmanaged, true);
                                m_LiveMapAnswers++;
                                return data;
                            }
                            catch (Exception e)
                            {
                                m_LiveMapLastError = e.GetType().Name + ": " + e.Message;
                                return null;
                            }
                        };
                        images.AllocateUserImageData += m_LiveMapHandler;
                    }
                    Mod.Log.Info($"LiveMapOp on: {size} x {size} texture {kLiveMapName}, phase {phase}, handler subscribed");
                    break;
                case "refill":
                    if (m_LiveMap == null)
                        throw new InvalidOperationException("livemap refill: call on first");
                    FillLiveMap(phase);
                    m_LiveMapRefills++;
                    break;
                case "ptr":
                    if (m_LiveMap == null)
                        throw new InvalidOperationException("livemap ptr: call on first");
                    images.UpdateNativePtr(m_LiveMap.GetNativeTexturePtr());
                    break;
                case "off":
                    if (m_LiveMapHandler != null)
                        images.AllocateUserImageData -= m_LiveMapHandler;
                    m_LiveMapHandler = null;
                    if (m_LiveMap != null)
                    {
                        images.RemoveUserImageData(m_LiveMap);
                        UnityEngine.Object.Destroy(m_LiveMap);
                        m_LiveMap = null;
                    }
                    Mod.Log.Info($"LiveMapOp off after {m_LiveMapRequests} requests, {m_LiveMapAnswers} answered, {m_LiveMapRefills} refills");
                    break;
                case "read":
                    break;
                default:
                    throw new ArgumentException($"livemap: unknown action '{action}' (on, refill, ptr, read, off)");
            }
            return new JObject
            {
                ["action"] = action,
                ["texture"] = m_LiveMap != null ? $"{m_LiveMap.width} x {m_LiveMap.height} {m_LiveMap.format}" : "none",
                ["subscribed"] = m_LiveMapHandler != null,
                ["requests"] = m_LiveMapRequests,
                ["answers"] = m_LiveMapAnswers,
                ["refills"] = m_LiveMapRefills,
                ["lastName"] = m_LiveMapLastName,
                ["lastW"] = m_LiveMapLastW,
                ["lastH"] = m_LiveMapLastH,
                ["lastError"] = m_LiveMapLastError,
                ["dynamicImages"] = images.dynamicUserImageCount,
                ["staticImages"] = images.staticUserImageCount,
                ["url"] = "live://" + kLiveMapName.ToLowerInvariant() + "/" + kLiveMapName,   // path form: the name comes from the path
            };
        }

        /// <summary>OnDestroy: unsubscribe and free the texture (the op `off` without its log line).</summary>
        private void ReleaseLiveMap()
        {
            UserImagesManager images = UIManager.defaultUISystem?.userImagesManager;
            if (images != null && m_LiveMapHandler != null)
                images.AllocateUserImageData -= m_LiveMapHandler;
            m_LiveMapHandler = null;
            if (m_LiveMap != null)
            {
                images?.RemoveUserImageData(m_LiveMap);
                UnityEngine.Object.Destroy(m_LiveMap);
                m_LiveMap = null;
            }
        }

        /// <summary>A test pattern that tells phases apart at a glance: a diagonal blue-gray to white ramp, a dark band that moves with the
        /// phase, a red corner square (orientation: it must sit top left in the UI).</summary>
        private void FillLiveMap(int phase)
        {
            int n = m_LiveMap.width;
            var px = new Color32[n * n];
            int band = (phase * n / 8) % n;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float t = (x + y) / (2f * (n - 1));
                    var c = new Color32((byte)(62 + t * 190), (byte)(78 + t * 175), (byte)(104 + t * 151), 255);
                    if (Mathf.Abs(x - band) < n / 32)
                        c = new Color32(30, 34, 44, 255);
                    // Texture2D rows run bottom-up: the last rows are the top of the image
                    if (x < n / 8 && y >= n - n / 8)
                        c = new Color32(214, 48, 40, 255);
                    px[y * n + x] = c;
                }
            m_LiveMap.SetPixels32(px);
            m_LiveMap.Apply(false, false);
        }
    }
}
