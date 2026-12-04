// TrailMapLiveImage.cs - the ONE mod file that names Colossal.UI and cohtml.Net (T328, the trail map relief texture; DECISIONS 753 / 756).
// It answers Gameface's request for `live://skiresort/SkiResortRelief` with TrailMapReliefSystem's Texture2D. Proven in the wave-5 game slot
// with the bridge spike (WAVE5-MERGE 3.7): the image name comes from the URL path (Gameface lowercases the host; vanilla reads the path,
// decompile 1.7.0f1 Game.UI/GameUIResourceHandler.cs:161), and a refill + Apply of the same texture shows without a new URL (isDynamic).
// Route: an unknown live:// name reaches the public event Colossal.UI UserImagesManager.AllocateUserImageData (Func<string, int, int,
// cohtml.Net.ResourceResponse.UserImageData>); the handler answers our name with GetUserImageData(texture, ResourceType.Unmanaged,
// isDynamic: true) and every other name with null, so vanilla and other mods go on (MenuUISystem.cs:907 reaches the manager the same way).
// The Colossal.UI rule (docs PIPELINE section 7, "Colossal.UI and cohtml.Net in the mod"): no Colossal.UI decompile is kept and
// game-surface-check reads only Game.dll, so (1) these calls live in this one file, (2) every method is NoInlining and its caller wraps it
// in try/catch (a TypeLoadException / MissingMethodException after a game patch is thrown at the caller's call site, not at mod load),
// (3) any failure turns only the relief off: the map draws its cells (TrailMapRules.Shade) and the log says so once,
// (4) tools/game-surface.lock holds an `extern` row with this file's hash, so a new or changed call here is a lock diff in the same round,
// (5) after a game patch the compile against the new Colossal.UI.dll is the signature check (PIPELINE section 7 step 5).
// Main thread only (the event is raised by the UI resource handler on the main thread).

using System;
using System.Runtime.CompilerServices;
using Colossal.UI;
using UnityEngine;

namespace SkiResortMod.Systems
{
    internal sealed class TrailMapLiveImage
    {
        /// <summary>The image name in the URL path (unique: the bridge's live:// spike answers names containing "SkiResortTrailMap").</summary>
        public const string Name = "SkiResortRelief";

        /// <summary>The URL the map's &lt;img&gt; shows (bindings.ts TrailMapState.relief): a lowercase host, the name as the path.</summary>
        public const string Url = "live://skiresort/" + Name;

        private Func<string, int, int, cohtml.Net.ResourceResponse.UserImageData> m_Handler;
        private UserImagesManager m_Images;
        private Texture2D m_Texture;

        /// <summary>live:// requests seen (any name) and answered with our texture; the last handler error ("" = none).</summary>
        public int Requests { get; private set; }
        public int Answers { get; private set; }
        public string LastError { get; private set; } = "";

        /// <summary>Subscribes the handler once and points it at <paramref name="texture"/>. Throws when the UI system is missing.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Bind(Texture2D texture)
        {
            m_Texture = texture;
            if (m_Handler != null)
                return;
            UserImagesManager images = UIManager.defaultUISystem?.userImagesManager;
            if (images == null)
                throw new InvalidOperationException("no UIManager.defaultUISystem.userImagesManager");
            m_Images = images;
            m_Handler = (name, w, h) =>
            {
                Requests++;
                if (m_Texture == null || name == null || name.IndexOf(Name, StringComparison.Ordinal) < 0)
                    return null;
                try
                {
                    cohtml.Net.ResourceResponse.UserImageData data = m_Images.GetUserImageData(m_Texture, UserImagesManager.ResourceType.Unmanaged, true);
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

        /// <summary>Unsubscribes and lets Gameface drop the texture (OnDestroy). Safe to call twice.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Unbind()
        {
            if (m_Images != null && m_Handler != null)
                m_Images.AllocateUserImageData -= m_Handler;
            if (m_Images != null && m_Texture != null)
                m_Images.RemoveUserImageData(m_Texture);
            m_Handler = null;
            m_Texture = null;
        }
    }
}
