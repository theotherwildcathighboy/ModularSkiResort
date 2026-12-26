// PanoramaSystem.Mountain - the painted mountain at the top of the hub's Overview: the whole ski area in a wide picture without names.
// It uses the painter of the trail map (PanoramaSystem.Paint) in a lane of its own: two textures (the two ski areas looked at last), the lowest
// share of the picture free for the hub's words, one painter at a time (a poster and the trail map go first).
// Painted when the trails, the lifts, the art style or the snow line's step (MountainGround) changed, or when the hub opens and the picture is old.
// Never for the hour, the weather or a lift that stops: the hub draws those over the picture. A failure turns only this picture off, and the trail map goes on.
// Engine notes: EngineNotes/PanoramaSystem.Mountain.md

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
        /// <summary>The picture's size (px): twice the box in the hub (440 x 240 rem), so it is one to one on a 4K screen.</summary>
        public const int MountainW = 880, MountainH = 480;
        private const int MountainStripRows = 120;
        /// <summary>A picture older than this is painted again when the hub opens: trees and roads are not in the input.</summary>
        private const float MountainOldS = 300f;

        /// <summary>bindings.ts MOUNTAIN_STATE: being painted (none shown yet), shown, none to show (no content, or it failed).</summary>
        public const int MountainWait = 0, MountainShown = 1, MountainNone = 2;

        /// <summary>One lift of a picture: its stations and its rope at the stations and towers (x, y in 1/10 map units, 1 = seen), base first.</summary>
        internal sealed class MountainLift
        {
            public Entity Base, Top;
            public int[] Pts;
        }

        /// <summary>One kept picture and what the hub draws over it.</summary>
        internal sealed class MountainPicture
        {
            internal string Name;
            internal Texture2D Texture;
            internal bool Bound, Filled;
            internal long Sign, Hash;
            internal float PaintedAtS;
            internal int Seen;
            public readonly List<MountainLift> Lifts = new List<MountainLift>();
            /// <summary>The lodges the picture shows (x, y in 1/10 map units).</summary>
            public readonly List<int> Lodges = new List<int>();
            public string Url => TrailMapLiveImage.UrlOf(Name);
        }

        /// <summary>What collecting the trails and lifts cost the main thread, for the [cost] line.</summary>
        internal struct MountainCollect
        {
            public int Trails, Lifts, Points, Frames;
            public double TotalMs, LongestMs;
            public string LongestAt;
        }

        private readonly MountainPicture[] m_MPictures =
        {
            new MountainPicture { Name = TrailMapLiveImage.MountainName + 0 }, new MountainPicture { Name = TrailMapLiveImage.MountainName + 1 },
        };
        private readonly ViewMemory m_MViews = new ViewMemory();   // the wide picture may look from another side than the map
        private readonly Input m_MNext = new Input(), m_MNow = new Input();
        private Texture2D m_MStrip;
        private XWork m_MWork;
        private HStep m_MStep;
        private MountainPicture m_MInto;
        private MountainCollect m_MCollect;
        private bool m_MHas, m_MOpen, m_MOff, m_MAtOnce;
        private long m_MHash, m_MWorkHash, m_MEmpty;
        private int m_MStyle, m_MFrame, m_MRow;
        private MountainGround m_MGround;
        private SkiSnowInjectionSystem m_MSnow;
        private double m_MUploadMs;

        // ---- the hub's side ------------------------------------------------------------------------------------------------------------

        /// <summary>Bumps when a picture is shown, another area is asked for, or the picture turned off.</summary>
        internal int MountainRevision { get; private set; }

        /// <summary>The finished picture of a ski area, maybe from an older input; null while there is none.</summary>
        internal MountainPicture MountainOf(Entity sign)
        {
            long key = MapAreaRows.KeyOf(sign);
            foreach (MountainPicture p in m_MPictures)
                if (!m_MOff && Enabled && p.Filled && p.Sign == key)
                    return p;
            return null;
        }

        internal int MountainStateOf(Entity sign) => m_MOff || !Enabled || m_MHas && m_MEmpty != 0 && m_MEmpty == m_MHash && m_MNow.Area == MapAreaRows.KeyOf(sign) ? MountainNone
            : MountainOf(sign) != null ? MountainShown : MountainWait;

        /// <summary>Starts a request, or goes on with it in a later frame: AddTrail, AddLift and AddPlace add to it until the next BeginInput.</summary>
        internal void BeginMountain(Entity sign)
        {
            m_MNext.Clear();
            m_MNext.Area = MapAreaRows.KeyOf(sign);
            m_To = m_MNext;
        }

        internal void ContinueMountain() => m_To = m_MNext;

        /// <summary>Ends a request. <paramref name="opened"/>: the hub opened, so an old picture is painted again.</summary>
        internal void CommitMountain(float2 boxMin, float boxSize, int style, in MountainGround ground, bool opened)
        {
            m_To = m_Next;
            m_MOpen = true;
            if (m_MOff || !(boxSize > 0f))
                return;
            m_MNext.BoxMin = boxMin;
            m_MNext.BoxSize = boxSize;
            m_MNext.Hash = HashOf(m_MNext);
            long lies = ground.Step == 0 ? 0L : unchecked((ground.Step * 31L + ground.Leaf) * 31L + (ground.Step < MountainGroundRules.Steps ? (long)math.round(ground.LineM) : 0L));
            for (int i = 0; ground.Step > 0 && i < m_MNext.Trails.Count; i++)
                lies = unchecked(lies * 31L + m_MNext.Trails[i].Snow);
            long hash = unchecked((m_MNext.Hash * 31L + style) * 31L + lies) | 1L;   // never 0, which means none
            bool other = !m_MHas || m_MNow.Area != m_MNext.Area;
            MountainPicture had = PictureOf(m_MNext.Area);
            if (opened && had != null && UnityEngine.Time.realtimeSinceStartup - had.PaintedAtS > MountainOldS)
            {
                had.Hash = 0;
                m_MAtOnce = true;
            }
            if (!other && hash == m_MHash)
                return;
            m_MNow.CopyFrom(m_MNext);
            m_MHash = hash;
            m_MStyle = style;
            m_MGround = ground;
            m_MHas = true;
            m_MAtOnce |= other || opened;
            m_MFrame = UnityEngine.Time.frameCount + DebounceFrames;
            MountainRevision++;
        }

        /// <summary>The last trail of the request holds snow, also where the ground beside it is bare.</summary>
        internal void MountainTrailSnow()
        {
            int last = m_MNext.Trails.Count - 1;
            PanoTrail t = m_MNext.Trails[last];
            t.Snow = 1;
            m_MNext.Trails[last] = t;
        }

        /// <summary>One row of the ground's samples over the area's box: the height (m) and 1 where snow lies. False = the game has no snow map or no
        /// heightmap to read now.</summary>
        internal bool ProbeMountain(float2 boxMin, float boxSize, int row, List<float2> into)
        {
            Game.Simulation.TerrainHeightData hd = m_Terrain.GetHeightData();
            m_MSnow = m_MSnow ?? World.GetExistingSystemManaged<SkiSnowInjectionSystem>();
            if (!hd.isCreated || m_MSnow == null)
                return false;
            for (int i = 0; i < MountainGroundRules.Grid; i++)
            {
                float2 p = boxMin + boxSize * (new float2(i, row) + 0.5f) / MountainGroundRules.Grid;
                if (m_MSnow.TrySampleDepthM(p, out float depth))
                    into.Add(new float2(Game.Simulation.TerrainUtils.SampleHeight(ref hd, new float3(p.x, 0f, p.y)), depth >= MountainGroundRules.SnowyM ? 1f : 0f));
            }
            return into.Count > 0;
        }

        /// <summary>The area has nothing to paint (a lift without its top, trails without a shape): the plain header, until a request has more.</summary>
        internal void NoMountain(Entity sign)
        {
            m_To = m_Next;
            m_MOpen = true;
            long key = MapAreaRows.KeyOf(sign);
            if (m_MHas && m_MNow.Area == key && m_MEmpty == m_MHash)
                return;
            m_MNow.Clear();
            m_MNow.Area = key;
            m_MEmpty = m_MHash = 1L;
            m_MHas = true;
            MountainRevision++;
        }

        /// <summary>Collecting failed: no picture for this load.</summary>
        internal void FailMountain(Exception e)
        {
            m_To = m_Next;
            m_MOff = true;
            StopMountain(wait: false);
            MountainRevision++;
            Mod.Log.Warn($"{Tag} mountain picture off for this load: {e.GetType().Name}: {e.Message}. The hub's Overview shows its plain header.");
            Mod.Log.Error($"!!! {Tag} mountain picture stack (logged once per load):\n{e}");
        }

        /// <summary>The cost of collecting the request that was just ended.</summary>
        internal void NoteMountainCollect(in MountainCollect cost) => m_MCollect = cost;

        /// <summary>The Overview is not on screen: nothing is painted. The pictures stay for the load.</summary>
        internal void ReleaseMountain()
        {
            m_MOpen = false;
            m_To = m_Next;
            StopMountain(wait: false);
        }

        private MountainPicture PictureOf(long sign)
        {
            foreach (MountainPicture p in m_MPictures)
                if (p.Filled && p.Sign == sign)
                    return p;
            return null;
        }

        private void StopMountain(bool wait)
        {
            XWork x = m_MWork;
            m_MWork = null;
            m_MStep = HStep.Idle;
            Drop(x, wait);
        }

        /// <summary>Another city, or the end: no picture. A failure is per load, the next city tries again.</summary>
        private void ResetMountain()
        {
            StopMountain(wait: true);
            foreach (MountainPicture p in m_MPictures)
            {
                p.Filled = false;
                p.Lifts.Clear();
                p.Lodges.Clear();
            }
            m_MViews.Clear();
            m_MNow.Clear();
            m_MNext.Clear();
            m_To = m_Next;
            m_MHas = m_MOpen = m_MOff = m_MAtOnce = false;
            m_MHash = m_MEmpty = 0;
            MountainRevision++;
        }

        private void DestroyMountain()
        {
            foreach (MountainPicture p in m_MPictures)
            {
                try
                {
                    if (p.Bound)
                        UnbindMountain(p.Name);
                }
                catch (Exception)
                {
                    // the UI system may be gone first at quit
                }
                if (p.Texture != null)
                    UnityEngine.Object.Destroy(p.Texture);
                p.Texture = null;
                p.Bound = false;
            }
            if (m_MStrip != null)
                UnityEngine.Object.Destroy(m_MStrip);
            m_MStrip = null;
        }

        // ---- the frame -----------------------------------------------------------------------------------------------------------------

        private void MountainStep()
        {
            if (m_MOff || !m_MOpen || !m_MHas)
                return;
            try
            {
                if (m_HStep != HStep.Idle || ExportBusyNow)
                {
                    // the trail map or a poster is painted: one painter at a time. A picture that only waits for its strips goes on
                    if (m_MStep != HStep.Idle && m_MStep < HStep.Upload)
                        StopMountain(wait: false);
                    if (m_MStep == HStep.Idle)
                        return;
                }
                if (m_MStep != HStep.Idle && m_MStep < HStep.Upload && m_MWorkHash != m_MHash)
                    StopMountain(wait: false);   // the trails or lifts changed meanwhile
                if (m_MStep != HStep.Idle)
                {
                    MountainPaintStep();
                    return;
                }
                MountainPicture p = PictureOf(m_MNow.Area);
                if (p != null)
                    p.Seen = UnityEngine.Time.frameCount;
                if (m_MEmpty == m_MHash || p != null && p.Hash == m_MHash)
                {
                    m_MAtOnce = false;
                    return;
                }
                if (p != null && !m_MAtOnce && UnityEngine.Time.frameCount < m_MFrame)
                    return;
                MountainBegin();
            }
            catch (Exception e)
            {
                FailMountain(e);
            }
        }

        private void MountainBegin()
        {
            m_MAtOnce = false;
            long t0 = Stopwatch.GetTimestamp();
            var input = new Input();
            input.CopyFrom(m_MNow);
            long geo = GeoKey(input);
            m_Splits.TryGetValue(input.Area, out PanoramaSplit kept);
            XWork x = NewPicture("mountain picture", input, geo, new PanoramaAreaEdits { Style = m_MStyle }, kept, WholeId, MountainW, MountainH, fonts: false);
            x.Labels = false;
            x.Views = m_MViews;
            x.Bottom = PrintRules.MountainBottom;
            x.Sky = PrintRules.MountainSky;
            x.Lies = m_MGround;
            x.Own = PrintRules.MountainStyle(MountainH);
            x.Flip = true;
            m_MWork = x;
            m_MWorkHash = m_MHash;
            MountainPicture into = PictureOf(input.Area);
            for (int i = 0; i < m_MPictures.Length && into == null; i++)
                if (!m_MPictures[i].Filled)
                    into = m_MPictures[i];
            m_MInto = into ?? (m_MPictures[0].Seen <= m_MPictures[1].Seen ? m_MPictures[0] : m_MPictures[1]);
            m_MRow = 0;
            m_MUploadMs = 0.0;
            m_MStep = HStep.Texture;
            x.Main("buffers", t0);
        }

        private void MountainPaintStep()
        {
            XWork x = m_MWork;
            long t0 = Stopwatch.GetTimestamp();
            switch (m_MStep)
            {
                case HStep.Texture:
                    if (MountainTexture(m_MInto))
                        m_MStep = HStep.Prefabs;
                    x.Main("texture", t0);
                    return;
                case HStep.Prefabs:
                    if (!m_PrefabsRead)
                        ReadPrefabs();   // once per load
                    x.Main("prefabs", t0);
                    m_MStep = HStep.Front;
                    return;
                case HStep.Front:
                    if (!FrontStep(x))
                        return;
                    StartThread(x, () => PaintThread(x, PaintThreads), "mountain");
                    m_MStep = HStep.Paint;
                    return;
                case HStep.Paint:
                    if (Volatile.Read(ref x.Owner) == 0)
                        MountainPainted(x);
                    return;
                case HStep.Upload:
                    MountainUpload(x, t0);
                    return;
            }
        }

        private void MountainPainted(XWork x)
        {
            if (x.Error != null)
                throw new InvalidOperationException($"{s_XStageNames[math.clamp(x.FailStage, 0, XStageCount - 1)]}: {x.Error.GetType().Name}: {x.Error.Message}", x.Error);
            if (x.Empty)
            {
                // nothing to paint is no failure: the next trail or lift tries again
                m_MEmpty = m_MWorkHash;
                Mod.Log.Info($"{Tag} mountain picture: nothing to paint ({x.In.Trails.Count} trails, {x.In.Lifts.Count} lifts); the Overview shows its plain header");
                StopMountain(wait: false);
                MountainRevision++;
                return;
            }
            // the texture is another ski area's from here on
            if (m_MInto.Sign != x.In.Area)
                m_MInto.Filled = false;
            m_MStep = HStep.Upload;
        }

        /// <summary>One strip of the picture to the graphics card; after the last one the picture and its lifts are the hub's.</summary>
        private void MountainUpload(XWork x, long t0)
        {
            if (m_MStrip != null)
            {
                m_MStrip.SetPixelData(x.Canvas, 0, m_MRow * MountainW);
                m_MStrip.Apply(false, false);
                Graphics.CopyTexture(m_MStrip, 0, 0, 0, 0, MountainW, MountainStripRows, m_MInto.Texture, 0, 0, 0, m_MRow);
                m_MRow += MountainStripRows;
            }
            else
            {
                m_MInto.Texture.SetPixelData(x.Canvas, 0);
                m_MInto.Texture.Apply(false, false);
                m_MRow = MountainH;
            }
            m_MUploadMs = Math.Max(m_MUploadMs, SkiFrameCost.Ms(t0));
            if (m_MRow < MountainH)
                return;
            m_MInto.Texture.IncrementUpdateCount();   // the UI's live view reads the texture again
            m_MInto.Filled = true;
            m_MInto.Sign = x.In.Area;
            m_MInto.Hash = m_MWorkHash;
            m_MInto.PaintedAtS = UnityEngine.Time.realtimeSinceStartup;
            m_MInto.Seen = UnityEngine.Time.frameCount;
            ReadMountain(x, m_MInto);
            MountainCollect c = m_MCollect;
            Mod.Log.Info(FormattableString.Invariant($"Mountain picture [cost] collecting {c.Trails} trails, {c.Lifts} lifts, {c.Points} points: {c.TotalMs:F2} ms in {c.Frames} frame(s), ") +
                         FormattableString.Invariant($"longest {c.LongestMs:F2} ms ({c.LongestAt}){(c.LongestMs > MountainFrameMs ? $", OVER the limit of {MountainFrameMs:F0} ms a frame" : "")}"));
            Mod.Log.Info(PictureCost(x, FormattableString.Invariant($", upload longest {m_MUploadMs:F2} ms")));
            LogWarm();
            StopMountain(wait: false);
            MountainRevision++;
        }

        /// <summary>The most the main thread may take in one frame for collecting (ms): the [cost] line says when it took more.</summary>
        internal const double MountainFrameMs = 1.0;

        /// <summary>The ropes and the lodges of a picture, from the painter's overlay (PanoramaPasses.Overlay).</summary>
        private static void ReadMountain(XWork x, MountainPicture p)
        {
            p.Lifts.Clear();
            p.Lodges.Clear();
            float[] l = x.Lines;
            for (int at = 0; at + 2 < l.Length; at += 3 + 3 * (int)l[at + 2])
            {
                int index = (int)l[at + 1], n = (int)l[at + 2];
                if ((int)l[at] != PanoramaPasses.LineLift || n < 2 || index < 0 || index >= x.In.LiftEntities.Count)
                    continue;
                var pts = new int[3 * n];
                for (int k = 0; k < n; k++)
                {
                    float px = l[at + 3 + 3 * k], py = l[at + 4 + 3 * k];
                    bool inside = px >= 0f && py >= 0f && px <= TrailMapRules.MapUnits && py <= TrailMapRules.MapUnits;
                    pts[3 * k] = (int)math.round(px * 10f);
                    pts[3 * k + 1] = (int)math.round(py * 10f);
                    pts[3 * k + 2] = inside && ((int)l[at + 5 + 3 * k] & PanoramaPasses.FlagVisible) != 0 ? 1 : 0;
                }
                p.Lifts.Add(new MountainLift { Base = x.In.LiftEntities[index], Top = x.In.LiftTops[index], Pts = pts });
            }
            for (int at = 0; at + PanoramaPlaces.OvStride <= x.Places.Length; at += PanoramaPlaces.OvStride)
                if (x.Places[at + 5] > 0.5f)
                {
                    p.Lodges.Add((int)math.round(x.Places[at + 1] * 10f));
                    p.Lodges.Add((int)math.round(x.Places[at + 2] * 10f));
                }
        }

        /// <summary>A picture's texture and its live:// name, one part a frame (true: all are there), made with its first painting.</summary>
        private bool MountainTexture(MountainPicture p)
        {
            if (m_MStrip == null && (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0)
            {
                m_MStrip = MountainTextureOf("SkiResortMountainStrip", MountainStripRows);
                return false;
            }
            if (p.Texture == null)
            {
                p.Texture = MountainTextureOf(p.Name, MountainH);
                return false;
            }
            if (!p.Bound)
            {
                BindMountain(p.Name, p.Texture);
                p.Bound = true;
                return false;
            }
            return true;
        }

        private static Texture2D MountainTextureOf(string name, int rows) =>
            new Texture2D(MountainW, rows, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.DontInitializePixels)
            {
                name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };

        /// <summary>NoInlining: a missing Colossal.UI member after a game patch throws here, inside MountainStep's try (as BindLive).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BindMountain(string name, Texture2D texture) => TrailMapLiveImage.Shared.Bind(name, texture);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UnbindMountain(string name) => TrailMapLiveImage.Shared.Unbind(name);
    }
}
