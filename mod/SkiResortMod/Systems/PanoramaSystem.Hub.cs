// PanoramaSystem.Hub - the painted pictures in the hub's trail map: the whole mountain and one per area, each painted when it is asked for
// and kept in a texture of its own until the ski area changes. The hub calls Commit with what there is (every rebuild while a painted view is
// open), ShowArea with the picture the player wants and SetEdits with the player's area changes.
// A picture is painted by PanoramaSystem.Paint, one part of the main thread's work a frame; the finished pixels go to the graphics card in
// strips (one a frame), so no frame waits for a 4 MB upload. The last picture stays on screen until the wanted one is ready.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace SkiResortMod.Systems
{
    public sealed partial class PanoramaSystem
    {
        /// <summary>A picture's side (px): the map box is square.</summary>
        public const int Px = 1024;
        /// <summary>Rows that go to the graphics card in one frame.</summary>
        private const int StripRows = 128;
        /// <summary>Frames a changed input (trails, lifts) waits before a repaint, and a change of the areas (the arrows are pressed in a row).</summary>
        public const int DebounceFrames = 60, EditFrames = 15;

        /// <summary>bindings.ts TRAIL_MAP_PANO_STATE: no painted map asked for, being painted (none shown yet), shown, off for this load.</summary>
        public const int StateOff = 0, StateBuilding = 1, StateShown = 2, StateFailed = 3;

        /// <summary>One kept picture. The whole mountain has the first slot; an area takes the one it had, a free one, or the one not looked at longest.</summary>
        private sealed class Slot
        {
            public string Name;
            public Texture2D Texture;
            public bool Bound;
            /// <summary>There is a finished picture in the texture: what it shows (AreaId), of which ski area, from which input (PictureHash).</summary>
            public bool Filled;
            public int AreaId;
            public long Sign, Hash;
            public float AzDeg;
            public List<NameBox> Names = new List<NameBox>();
            public int Mask, Seen;
        }

        private enum HStep : byte { Idle, Texture, Prefabs, Front, Paint, Upload }

        private readonly Slot[] m_Slots = NewSlots();
        private Texture2D m_Strip;
        private XWork m_HWork;
        private HStep m_HStep;
        private Slot m_HSlot;
        private long m_HHash;
        private PanoramaSplit m_HKept;
        private int m_HRow;
        private double m_HUploadMs;

        private readonly Input m_Now = new Input();
        private bool m_HasNow, m_Open, m_AtOnce, m_Off;
        private long m_NowGeo;
        private int m_NowFrame, m_Epoch, m_WantArea;
        private Slot m_Shown;
        private readonly Dictionary<long, PanoramaSplit> m_Splits = new Dictionary<long, PanoramaSplit>();
        private PanoramaAreaEdits m_Edits;
        private PanoramaAreaMap m_Map;

        private static Slot[] NewSlots()
        {
            var s = new Slot[1 + PanoramaParts.MaxParts];
            for (int i = 0; i < s.Length; i++)
                s[i] = new Slot { Name = TrailMapLiveImage.PanoramaName + i };
            return s;
        }

        // ---- the hub's side ------------------------------------------------------------------------------------------------------------

        /// <summary>Bumps when a picture or the areas changed, or the painted map turned off: the hub pushes the binding again.</summary>
        internal int Revision { get; private set; }

        /// <summary>The live:// address of the picture on screen, "" = none (the UI shows Plan).</summary>
        internal string Url => m_Shown != null && !m_Off && Enabled ? TrailMapLiveImage.UrlOf(m_Shown.Name) : "";

        internal int State => m_Off || !Enabled ? StateFailed : m_Shown != null ? StateShown : m_Open ? StateBuilding : StateOff;

        /// <summary>The wanted picture is not the one on screen (it is being painted).</summary>
        internal bool Waiting => m_Open && !m_Off && (m_Shown == null || m_Shown.AreaId != m_WantArea || m_Shown.Sign != m_Now.Area);

        /// <summary>What is on screen: the area (WholeId = the whole mountain), the view's direction, the names to click.</summary>
        internal int ShownArea => m_Shown?.AreaId ?? WholeId;
        internal float ShownAzDeg => m_Shown?.AzDeg ?? 0f;
        internal IReadOnlyList<NameBox> ShownNames => m_Shown?.Names;
        /// <summary>The pictogram kinds the picture on screen has (bit = Pictos id).</summary>
        internal int ShownMask => m_Shown?.Mask ?? 0;

        /// <summary>The picture the player asked for.</summary>
        internal int WantedArea => m_WantArea;

        /// <summary>The areas of the shown ski area, null before its first picture.</summary>
        internal PanoramaAreaMap Areas => m_Off ? null : m_Map;

        /// <summary>The split the areas come from, for a change (PanoramaAreaEdits): null while the map of a changed resort is being painted.</summary>
        internal PanoramaSplit CurrentSplit => m_HasNow && m_Splits.TryGetValue(m_Now.Area, out PanoramaSplit s) && s.Geo == m_NowGeo ? s : null;

        /// <summary>The split Areas was made from (of the resort before its last change, while CurrentSplit is null).</summary>
        internal PanoramaSplit LastSplit => m_HasNow && m_Splits.TryGetValue(m_Now.Area, out PanoramaSplit s) ? s : null;

        /// <summary>The view of an area as a step of PanoramaParts.Views: the player's, else the one its picture was painted from (-1 = no
        /// picture yet).</summary>
        internal int ViewOf(int area)
        {
            int at = m_Map?.IndexOf(area) ?? -1;
            if (at >= 0 && m_Map.Areas[at].View >= 0)
                return m_Map.Areas[at].View;
            Slot s = SlotOf(area);
            return s != null ? (int)math.round(s.AzDeg * PanoramaParts.Views / 360f) % PanoramaParts.Views : -1;
        }

        /// <summary>Ends a request (BeginInput ... SetTexts): the ski area as it is now, in the hub's box. With <paramref name="force"/> (the map
        /// opened) every picture is painted again, since trees and water may have changed.</summary>
        internal void Commit(float2 boxMin, float boxSize, bool force)
        {
            if (m_Off || !(boxSize > 0f))
                return;
            m_Next.BoxMin = boxMin;
            m_Next.BoxSize = boxSize;
            m_Next.Hash = HashOf(m_Next);
            m_Open = true;
            bool other = !m_HasNow || m_Now.Area != m_Next.Area;
            if (!other && !force && m_Now.Hash == m_Next.Hash)
                return;
            m_Epoch += force ? 1 : 0;
            m_AtOnce |= other || force || m_Now.BoxSize != boxSize || !m_Now.BoxMin.Equals(boxMin);
            m_NowFrame = UnityEngine.Time.frameCount + DebounceFrames;
            m_Now.CopyFrom(m_Next);
            m_NowGeo = GeoKey(m_Now);
            m_HasNow = true;
            if (!other)
                return;
            // another ski area: its own picture from before, else none (never the last area's)
            m_WantArea = WholeId;
            m_Map = null;
            m_Shown = SlotOf(WholeId);
            Revision++;
        }

        /// <summary>Shows an area, or the whole mountain (WholeId); painted when there is no picture of it yet.</summary>
        internal void ShowArea(int area)
        {
            if (m_WantArea == area)
                return;
            m_WantArea = area;
            m_AtOnce = true;
            Slot s = SlotOf(area);
            if (s != null)
                m_Shown = s;
            Revision++;
        }

        /// <summary>The player's area changes to the shown ski area (null = none). The areas are new at once; a picture they change is painted
        /// again.</summary>
        internal void SetEdits(PanoramaAreaEdits edits)
        {
            long h = HashOf(edits);
            if (h == m_EditsHash && m_Map != null)
                return;
            m_EditsHash = h;
            m_Edits = edits != null && (edits.Any || edits.Style != 0) ? edits : null;
            m_NowFrame = UnityEngine.Time.frameCount + EditFrames;
            MapAreas();
        }

        private long m_EditsHash;

        private static long HashOf(PanoramaAreaEdits e)
        {
            long h = e?.Style ?? 0;
            foreach (PanoramaAreaEdits.AreaRow a in e?.Areas ?? new List<PanoramaAreaEdits.AreaRow>())
                h = unchecked((((h * 31L + a.Id) * 31L + (a.Name ?? "").GetHashCode()) * 31L + (a.PictureOff ? 1 : 0)) * 31L + a.View);
            foreach (PanoramaAreaEdits.LiftRow l in e?.Lifts ?? new List<PanoramaAreaEdits.LiftRow>())
                h = unchecked((((h * 31L + l.Lift) * 31L + l.BaseArea) * 31L + l.TopArea) * 31L + (l.Gone ? 1 : 0));
            return h;
        }

        private void MapAreas()
        {
            if (m_HasNow && m_Splits.TryGetValue(m_Now.Area, out PanoramaSplit split))
                m_Map = PanoramaAreaMap.Of(split, CopyOf(m_Edits) ?? new PanoramaAreaEdits());
            if (m_WantArea != WholeId && m_Map != null && m_Map.PictureOf(m_WantArea) < 0)
                ShowArea(WholeId);
            Revision++;
        }

        /// <summary>A copy for the reader (PanoramaAreaMap.Of brings the rows up to date; the saved ones change only when the player does).</summary>
        private static PanoramaAreaEdits CopyOf(PanoramaAreaEdits e)
        {
            if (e == null)
                return null;
            var c = new PanoramaAreaEdits { Style = e.Style };
            c.Lifts.AddRange(e.Lifts);
            foreach (PanoramaAreaEdits.AreaRow a in e.Areas)
                c.Areas.Add(new PanoramaAreaEdits.AreaRow { Id = a.Id, Name = a.Name, PictureOff = a.PictureOff, View = a.View });
            return c;
        }

        /// <summary>No painted view is on screen (Plan, the map closed): nothing is painted. The pictures stay for the load.</summary>
        internal void Release()
        {
            if (!m_Open)
                return;
            m_Open = false;
            StopPainting(wait: false);
            Revision++;
        }

        /// <summary>The UI could not show the image (trailMapPanoFailed): one line, then Plan for the rest of this load.</summary>
        internal void UiFailed(string source)
        {
            if (m_Off)
                return;
            TrailMapLiveImage live = TrailMapLiveImage.Shared;
            TurnOff($"the UI could not show {Url} ({source}; requests {live.Requests}, answered {live.Answers}" +
                    (string.IsNullOrEmpty(live.LastError) ? ")" : $", last error {live.LastError})"));
        }

        private void TurnOff(string why)
        {
            m_Off = true;
            m_Open = false;
            m_Shown = null;
            StopPainting(wait: false);
            Revision++;
            Mod.Log.Warn($"{Tag} off for this load: {why}. The trail map shows Plan.");
        }

        /// <summary>Another city, or the end: no picture, no areas; a failure is per load, the next city tries again.</summary>
        private void ResetHub()
        {
            StopPainting(wait: true);
            foreach (Slot s in m_Slots)
            {
                s.Filled = false;
                s.Names = new List<NameBox>();
            }
            m_Shown = null;
            m_Map = null;
            m_Edits = null;
            m_EditsHash = 0;
            m_Splits.Clear();
            m_Now.Clear();
            m_HasNow = m_Open = m_AtOnce = m_Off = false;
            m_WantArea = WholeId;
            Revision++;
        }

        private void DestroyHub()
        {
            foreach (Slot s in m_Slots)
            {
                try
                {
                    if (s.Bound)
                        TrailMapLiveImage.Shared.Unbind(s.Name);
                }
                catch (Exception)
                {
                    // the UI system may be gone first at quit
                }
                if (s.Texture != null)
                    UnityEngine.Object.Destroy(s.Texture);
                s.Texture = null;
                s.Bound = false;
            }
            if (m_Strip != null)
                UnityEngine.Object.Destroy(m_Strip);
            m_Strip = null;
        }

        // ---- the frame -----------------------------------------------------------------------------------------------------------------

        /// <summary>The finished picture of an area of the shown ski area, maybe from an older input.</summary>
        private Slot SlotOf(int area)
        {
            foreach (Slot s in m_Slots)
                if (s.Filled && s.AreaId == area && s.Sign == m_Now.Area)
                    return s;
            return null;
        }

        /// <summary>What a picture is painted from: the input, the art style and, for an area, its trails, lift ends and the player's view.</summary>
        private long PictureHash(long input, PanoramaAreaMap map, int area)
        {
            long h = unchecked((input * 31L + m_Epoch) * 31L + (m_Edits?.Style ?? 0));
            int at = area == WholeId || map == null ? -1 : map.PictureOf(area);
            return at < 0 ? h : unchecked((h * 31L + map.KeyOf(at)) * 31L + map.Areas[at].View + 2);
        }

        private void HubStep()
        {
            if (m_Off || !m_Open || !m_HasNow)
                return;
            try
            {
                if (m_HStep != HStep.Idle)
                {
                    // another picture is wanted, or the player moved a lift or turned the view: this one is not finished
                    if (m_HStep < HStep.Upload && (m_HWork.AreaId != m_WantArea || m_HWork.In.Area != m_Now.Area ||
                        m_HKept != null && m_HKept == CurrentSplit && PictureHash(m_HWork.In.Hash, m_Map, m_WantArea) != m_HHash))
                        StopPainting(wait: false);
                    else
                    {
                        PaintStep();
                        return;
                    }
                }
                Slot s = SlotOf(m_WantArea);
                long hash = PictureHash(m_Now.Hash, m_Map, m_WantArea);
                if (s != null && s.Hash == hash)
                {
                    m_AtOnce = false;
                    s.Seen = UnityEngine.Time.frameCount;
                    if (m_Shown != s)
                    {
                        m_Shown = s;
                        Revision++;
                    }
                    return;
                }
                if (s != null && !m_AtOnce && UnityEngine.Time.frameCount < m_NowFrame)
                    return;
                Begin(hash);
            }
            catch (Exception e)
            {
                TurnOff($"painting EXCEPTION {e.GetType().Name}: {e.Message}");
                Mod.Log.Error($"!!! {Tag} stack (logged once per load, the map shows Plan):\n{e}");
            }
        }

        private void Begin(long hash)
        {
            m_AtOnce = false;
            long t0 = Stopwatch.GetTimestamp();
            var input = new Input();
            input.CopyFrom(m_Now);
            m_Splits.TryGetValue(m_Now.Area, out PanoramaSplit kept);
            XWork x = NewPicture(m_WantArea == WholeId ? "whole mountain" : "area " + m_WantArea, input, m_NowGeo, CopyOf(m_Edits), kept, m_WantArea, Px, Px);
            x.Share = PrintRules.HubShare;
            x.Flip = true;
            // the hub draws its own compass over the top right corner: no name there
            float corner = TrailMapRules.PanoCompassShare * Px;
            x.Keep = (work, taken) => new List<float4> { new float4(Px - corner, 0f, corner, corner) };
            m_HWork = x;
            m_HHash = hash;
            m_HKept = kept;
            m_HSlot = FreeSlot(m_WantArea);
            m_HRow = 0;
            m_HUploadMs = 0.0;
            m_HStep = HStep.Texture;
            x.Main("buffers", t0);
            Revision++;
        }

        private Slot FreeSlot(int area)
        {
            if (area == WholeId)
                return m_Slots[0];
            Slot best = SlotOf(area);
            for (int i = 1; i < m_Slots.Length && best == null; i++)
                if (!m_Slots[i].Filled || m_Slots[i].Sign != m_Now.Area)
                    best = m_Slots[i];
            for (int i = 1; i < m_Slots.Length && SlotOf(area) == null; i++)
                if (best == null || best.Filled && best.Sign == m_Now.Area && m_Slots[i].Seen < best.Seen)
                    best = m_Slots[i];
            return best;
        }

        private void StopPainting(bool wait)
        {
            XWork x = m_HWork;
            m_HWork = null;
            m_HStep = HStep.Idle;
            Drop(x, wait);
        }

        private void PaintStep()
        {
            XWork x = m_HWork;
            long t0 = Stopwatch.GetTimestamp();
            switch (m_HStep)
            {
                case HStep.Texture:
                    if (EnsureTexture(m_HSlot))
                        m_HStep = HStep.Prefabs;
                    x.Main("texture", t0);
                    return;
                case HStep.Prefabs:
                    if (!m_PrefabsRead)
                        ReadPrefabs();   // once per load
                    x.Main("prefabs", t0);
                    m_HStep = HStep.Front;
                    return;
                case HStep.Front:
                    if (!FrontStep(x))
                        return;
                    StartThread(x, () => PaintThread(x, PaintThreads), "painting");
                    m_HStep = HStep.Paint;
                    return;
                case HStep.Paint:
                    if (Volatile.Read(ref x.Owner) == 0)
                        Painted(x);
                    return;
                case HStep.Upload:
                    Upload(x, t0);
                    return;
            }
        }

        /// <summary>The thread is done: its areas are the ski area's areas now, and its pixels go up from the next frame on.</summary>
        private void Painted(XWork x)
        {
            if (x.Split != null)
                m_Splits[x.In.Area] = x.Split;
            if (x.Error != null)
                throw new InvalidOperationException($"{s_XStageNames[math.clamp(x.FailStage, 0, XStageCount - 1)]}: {x.Error.GetType().Name}: {x.Error.Message}", x.Error);
            if (x.Empty)
            {
                TurnOff($"the scene has no content to paint ({x.In.Trails.Count} trails, {x.In.Lifts.Count} lifts)");
                return;
            }
            if (x.FontsFailed)
                Mod.Log.Warn($"{Tag} the game's fonts could not be read from {Mod.ScrubUserPath(FontFolder())}: the painted map has no names");
            m_HHash = PictureHash(x.In.Hash, x.Map, x.AreaId);
            MapAreas();
            if (x.Area < 0)
            {
                m_HSlot = m_Slots[0];   // also when the wanted area is gone: the picture is the whole mountain
                if (!m_HSlot.Bound)
                {
                    StopPainting(wait: false);
                    return;
                }
            }
            else if (m_HSlot.AreaId != x.AreaId || m_HSlot.Sign != x.In.Area)
                m_HSlot.Filled = false;
            m_HStep = HStep.Upload;
        }

        /// <summary>One strip of the picture to the graphics card; after the last one the picture is on screen.</summary>
        private void Upload(XWork x, long t0)
        {
            if (m_Strip != null)
            {
                m_Strip.SetPixelData(x.Canvas, 0, m_HRow * Px);
                m_Strip.Apply(false, false);
                Graphics.CopyTexture(m_Strip, 0, 0, 0, 0, Px, StripRows, m_HSlot.Texture, 0, 0, 0, m_HRow);
                m_HRow += StripRows;
            }
            else
            {
                m_HSlot.Texture.SetPixelData(x.Canvas, 0);
                m_HSlot.Texture.Apply(false, false);
                m_HRow = Px;
            }
            m_HUploadMs = Math.Max(m_HUploadMs, SkiFrameCost.Ms(t0));
            if (m_HRow < Px)
                return;
            m_HSlot.Texture.IncrementUpdateCount();   // the UI's live view reads the texture again (UserImagesManager compares the count)
            m_HSlot.Filled = true;
            m_HSlot.AreaId = x.Area < 0 ? WholeId : x.AreaId;
            m_HSlot.Sign = x.In.Area;
            m_HSlot.Hash = m_HHash;
            m_HSlot.AzDeg = x.AzDeg;
            m_HSlot.Names = x.Names;
            m_HSlot.Mask = x.DrawnMask;
            m_HSlot.Seen = UnityEngine.Time.frameCount;
            if (m_HSlot.AreaId == m_WantArea && m_HSlot.Sign == m_Now.Area)
                m_Shown = m_HSlot;
            Mod.Log.Info(PictureCost(x, FormattableString.Invariant($", upload longest {m_HUploadMs:F2} ms")));
            LogWarm();
            StopPainting(wait: false);
            Revision++;
        }

        // ---- the textures ----------------------------------------------------------------------------------------------------------------

        /// <summary>A slot's texture and its live:// name, one part a frame (true: both are there), made with the slot's first picture.</summary>
        private bool EnsureTexture(Slot s)
        {
            if (m_Strip == null && (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0)
            {
                m_Strip = NewTexture("SkiResortMapStrip", StripRows);
                return false;
            }
            if (s.Texture == null)
            {
                s.Texture = NewTexture(s.Name, Px);
                return false;
            }
            if (!s.Bound)
            {
                BindLive(s);
                s.Bound = true;
                return false;
            }
            return true;
        }

        /// <summary>UNorm, as the relief: the bytes are display colors (GameUIResourceHandler.cs:239, decompile 1.7.0f1).</summary>
        private static Texture2D NewTexture(string name, int rows) => new Texture2D(Px, rows, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.DontInitializePixels)
        {
            name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
        };

        /// <summary>NoInlining: a missing Colossal.UI member after a game patch throws here, inside HubStep's try (PIPELINE section 7).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BindLive(Slot s) => TrailMapLiveImage.Shared.Bind(s.Name, s.Texture);
    }
}
