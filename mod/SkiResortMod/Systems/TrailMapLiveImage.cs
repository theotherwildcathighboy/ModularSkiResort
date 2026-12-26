// TrailMapLiveImage.cs - the ONE mod file that names Colossal.UI and cohtml.Net (the trail map's relief and painted pictures).
// It answers Gameface's request for `live://skiresort/SkiResortRelief` with TrailMapReliefSystem's
// Texture2D and `live://skiresort/SkiResortPanorama0` .. `4` with PanoramaSystem's pictures. The image name comes from the URL path
// (Gameface lowercases the host; vanilla reads the path, decompile 1.7.0f1 Game.UI/GameUIResourceHandler.cs:161), and a refill + Apply of the
// same texture shows without a new URL (isDynamic).
// Route: an unknown live:// name reaches the public event Colossal.UI UserImagesManager.AllocateUserImageData (Func<string, int, int,
// cohtml.Net.ResourceResponse.UserImageData>); the handler answers our names with GetUserImageData(texture, ResourceType.Unmanaged,
// isDynamic: true) and every other name with null, so vanilla and other mods go on (MenuUISystem.cs:907 reaches the manager the same way).
// ONE handler for all names (Shared): a multicast Func returns only the last subscriber's result, so a second handler of ours would
// answer null for the first one's name after it.
// The Colossal.UI rule: no Colossal.UI decompile is kept and
// game-surface-check reads only Game.dll, so (1) these calls live in this one file, (2) every method is NoInlining and its caller wraps it
// in try/catch (a TypeLoadException / MissingMethodException after a game patch is thrown at the caller's call site, not at mod load),
// (3) any failure turns only that image off: the map draws its cells (relief) or Plan (panorama) and the log says so once,
// (4) tools/game-surface.lock holds an `extern` row with this file's hash, so a new or changed call here is a lock diff,
// (5) after a game patch the compile against the new Colossal.UI.dll is the signature check.
// Main thread only (the event is raised by the UI resource handler on the main thread).

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Colossal.UI;
using UnityEngine;

namespace SkiResortMod.Systems
{
    internal sealed class TrailMapLiveImage
    {
        /// <summary>The image names in the URL path (unique: the bridge's live:// spike answers names containing "SkiResortTrailMap"; no name
        /// contains another). A painted picture's name is PanoramaName, or MountainName, and its number.</summary>
        public const string Name = "SkiResortRelief", PanoramaName = "SkiResortPanorama", MountainName = "SkiResortMountain";

        /// <summary>The URLs the map's &lt;img&gt; shows (bindings.ts TrailMapState.relief, .pano): a lowercase host, the name as the path.</summary>
        public const string Url = "live://skiresort/" + Name;

        public static string UrlOf(string name) => "live://skiresort/" + name;

        private static TrailMapLiveImage s_Shared;

        /// <summary>The one handler of the mod (both systems bind their texture here).</summary>
        public static TrailMapLiveImage Shared => s_Shared ?? (s_Shared = new TrailMapLiveImage());

        private Func<string, int, int, cohtml.Net.ResourceResponse.UserImageData> m_Handler;
        private UserImagesManager m_Images;
        private readonly Dictionary<string, Texture2D> m_Textures = new Dictionary<string, Texture2D>();

        /// <summary>live:// requests seen (any name) and answered with one of our textures; the last handler error ("" = none).</summary>
        public int Requests { get; private set; }
        public int Answers { get; private set; }
        public string LastError { get; private set; } = "";

        /// <summary>Points <paramref name="name"/> at <paramref name="texture"/> and subscribes the handler once.
        /// Throws when the UI system is missing.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Bind(string name, Texture2D texture)
        {
            m_Textures[name] = texture;
            if (m_Handler != null)
                return;
            UserImagesManager images = UIManager.defaultUISystem?.userImagesManager;
            if (images == null)
                throw new InvalidOperationException("no UIManager.defaultUISystem.userImagesManager");
            m_Images = images;
            m_Handler = (url, w, h) =>
            {
                Requests++;
                if (url == null)
                    return null;
                Texture2D tex = null;
                foreach (KeyValuePair<string, Texture2D> t in m_Textures)
                    if (url.IndexOf(t.Key, StringComparison.Ordinal) >= 0)
                        tex = t.Value;
                if (tex == null)
                    return null;
                try
                {
                    cohtml.Net.ResourceResponse.UserImageData data = m_Images.GetUserImageData(tex, UserImagesManager.ResourceType.Unmanaged, true);
                    Answers++;
                    return data;
                }
                catch (Exception e)
                {
                    LastError = e.GetType().Name + ": " + e.Message;
                    return null;
                }
            };
            images.AllocateUserImageData += m_Handler;
        }

        /// <summary>Lets Gameface drop <paramref name="name"/>'s texture (OnDestroy); the handler goes with the last one. Safe to call twice.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Unbind(string name)
        {
            if (m_Textures.TryGetValue(name, out Texture2D tex) && m_Images != null && tex != null)
                m_Images.RemoveUserImageData(tex);
            m_Textures.Remove(name);
            if (m_Textures.Count > 0)
                return;
            if (m_Images != null && m_Handler != null)
                m_Images.AllocateUserImageData -= m_Handler;
            m_Handler = null;
        }
    }
}
