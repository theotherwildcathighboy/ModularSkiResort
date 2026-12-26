// SkiResortHubUISystem.Mountain.cs - the painted mountain at the top of the Overview: what PanoramaSystem.Mountain paints and what the UI draws over it.
// Bindings: `mountain` (bindings.ts MountainState: the picture's address, its lifts' ropes, its lodges), sent when a picture is done or another area is
// shown; `mountainMoves` (does each of these lifts move now), sent when one changes. The UI observes both only while the picture can be seen, and
// nothing is collected or painted without an observer.
// What lies on the ground (MountainGround) is sampled with the trails and lifts, and again every MountainGroundFrames. Collecting runs in slices of
// at most MountainSliceMs a frame, straight into the painter's own request, so an open trail map keeps its rows.

using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.UI.Binding;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private enum MountainPart : byte { Idle, Trails, Lifts, Lodges, Ground, Commit }

        /// <summary>The time one frame may spend on collecting before the rest waits for the next one (ms); PanoramaSystem.MountainFrameMs is the limit.</summary>
        private const double MountainSliceMs = 0.4;
        /// <summary>Frames between two looks at the lifts, and between a change of the rows and the next collecting.</summary>
        private const int MountainMoveFrames = 6, MountainRebuildFrames = 60;
        /// <summary>Frames between two looks at the snow: a picture for a new snow line comes at most this often.</summary>
        private const int MountainGroundFrames = 1200;
        /// <summary>The same while the snow map was not read yet (a city loaded paused): the date's guess stands in.</summary>
        private const int MountainGuessFrames = 120;

        private RawValueBinding m_MountainBinding, m_MountainMovesBinding;
        private bool m_MountainActive, m_MountainOpened;
        private MountainPart m_MountainPart;
        private int m_MountainAt, m_MountainFrame, m_MountainRevision = int.MinValue, m_MountainPicked;
        private long m_MountainSig = long.MinValue;
        private Entity m_MountainArea, m_GroundArea;
        private MountainGround m_Ground = new MountainGround { Step = -1 };
        private bool m_GroundOnly;
        private int m_GroundFrame;
        private long m_GroundTrails;
        private float2 m_GroundMin;
        private float m_GroundSize;
        private readonly List<float2> m_GroundSamples = new List<float2>(MountainGroundRules.Grid * MountainGroundRules.Grid);
        private readonly HashSet<Entity> m_TrailsSnowy = new HashSet<Entity>();
        private PanoramaSystem.MountainCollect m_MountainCost;
        private readonly List<float2> m_MountainPts = new List<float2>();
        private readonly MapTrail m_MountainInk = new MapTrail();
        private readonly List<bool> m_MountainMoves = new List<bool>(), m_MountainMovesNow = new List<bool>();
        private ChairPinSystem m_MountainChairs;
        private TramShuttleSystem m_MountainTram;

        /// <summary>`mountain` and `mountainMoves`, while observed.</summary>
        private void PushMountain()
        {
            if (m_MountainBinding == null)
                return;
            PanoramaSystem pano = Panorama;
            bool active = m_MountainBinding.active && pano != null;
            if (!active)
            {
                if (!m_MountainActive)
                    return;
                m_MountainActive = false;
                m_MountainPart = MountainPart.Idle;
                pano?.ReleaseMountain();
                return;
            }
            bool opened = !m_MountainActive, other = m_MountainArea != m_SelectedResort;
            m_MountainActive = true;
            m_MountainOpened |= opened;
            int frame = UnityEngine.Time.frameCount;
            long sig = MountainSignature();
            if (opened || other || sig != m_MountainSig && frame - m_MountainFrame >= MountainRebuildFrames)
            {
                m_MountainSig = sig;
                m_MountainFrame = frame;
                m_MountainArea = m_SelectedResort;
                m_MountainPart = MountainPart.Trails;
                m_GroundOnly = false;
                m_MountainAt = m_MountainPicked = 0;
                m_MountainPts.Clear();
                m_MountainCost = new PanoramaSystem.MountainCollect { LongestAt = "" };
                pano.BeginMountain(m_MountainArea);
            }
            else if (m_MountainPart == MountainPart.Idle && frame - m_GroundFrame >= (m_GroundSamples.Count > 0 ? MountainGroundFrames : MountainGuessFrames) && m_GroundSize > 0f)
            {
                m_MountainPart = MountainPart.Ground;
                m_GroundOnly = true;
                m_MountainAt = 0;
            }
            if (m_MountainPart != MountainPart.Idle)
            {
                try
                {
                    CollectMountain(pano);
                }
                catch (System.Exception e)
                {
                    // the picture is a view: without it the hub goes on (HandleException would turn the hub off)
                    m_MountainPart = MountainPart.Idle;
                    pano.FailMountain(e);
                }
            }
            if (pano.MountainRevision != m_MountainRevision || other || opened)
            {
                m_MountainRevision = pano.MountainRevision;
                ReadMountainMoves(pano, m_MountainMoves);   // the new ropes and what they do go out in one frame
                m_MountainBinding.Update();
                m_MountainMovesBinding.Update();
            }
            else if (frame % MountainMoveFrames == 0)
            {
                ReadMountainMoves(pano, m_MountainMovesNow);
                bool same = m_MountainMovesNow.Count == m_MountainMoves.Count;
                for (int i = 0; same && i < m_MountainMoves.Count; i++)
                    same = m_MountainMoves[i] == m_MountainMovesNow[i];
                if (!same)
                {
                    m_MountainMoves.Clear();
                    m_MountainMoves.AddRange(m_MountainMovesNow);
                    m_MountainMovesBinding.Update();
                }
            }
        }

        /// <summary>What the picture is made from: the trails and lifts, their grading colors, the area and its art style.</summary>
        private long MountainSignature()
        {
            TrailSystem trails = Trails;
            long h = m_Stats.RunsRevision;
            h = unchecked(h * 31L + m_Stats.LiftsRevision);
            h = unchecked(h * 31L + (trails != null ? trails.Version : 0));
            h = unchecked(h * 31L + (int)DisplayState.Scheme);
            return unchecked(h * 31L + MountainStyle());
        }

        private int MountainStyle() => EntityManager.TryGetSetting(m_SelectedResort, SkiSetting.MapStyle, out int style) ? style : PanoramaStyle.Classic;

        /// <summary>One slice: rows until MountainSliceMs passed. Its end is measured, so the [cost] line knows the longest frame.</summary>
        private void CollectMountain(PanoramaSystem pano)
        {
            long t0 = Stopwatch.GetTimestamp();
            if (!m_GroundOnly)
                pano.ContinueMountain();
            MountainPart at = m_MountainPart;
            do
                CollectMountainRow(pano);
            while (m_MountainPart != MountainPart.Idle && m_MountainPart != MountainPart.Commit && SkiFrameCost.Ms(t0) < MountainSliceMs);
            double ms = SkiFrameCost.Ms(t0);
            m_MountainCost.Frames++;
            m_MountainCost.TotalMs += ms;
            if (ms > m_MountainCost.LongestMs)
            {
                m_MountainCost.LongestMs = ms;
                m_MountainCost.LongestAt = at.ToString().ToLowerInvariant();
            }
            if (m_MountainPart == MountainPart.Idle && !m_GroundOnly)
                pano.NoteMountainCollect(m_MountainCost);
        }

        private void CollectMountainRow(PanoramaSystem pano)
        {
            switch (m_MountainPart)
            {
                case MountainPart.Trails:
                    if (m_MountainAt >= m_Stats.RunCount || m_MountainPicked >= TrailMapRules.MaxTrails)
                    {
                        m_MountainPart = MountainPart.Lifts;
                        m_MountainAt = m_MountainPicked = 0;
                        return;
                    }
                    CollectMountainTrail(pano, m_Stats.GetRun(m_MountainAt), m_MountainAt);
                    m_MountainAt++;
                    return;
                case MountainPart.Lifts:
                    if (m_MountainAt >= m_Stats.LiftCount || m_MountainPicked >= TrailMapRules.MaxLifts)
                    {
                        m_MountainPart = MountainPart.Lodges;
                        return;
                    }
                    CollectMountainLift(pano, m_Stats.GetLift(m_MountainAt++));
                    return;
                case MountainPart.Lodges:
                    if (m_Attractiveness != null && m_MountainArea != Entity.Null)
                    {
                        m_Attractiveness.CopyActiveLodgeInfo(m_MountainArea, m_PlaceLodges);
                        foreach (SkiResortAttractivenessSystem.LodgeInfo li in m_PlaceLodges)
                            if (!li.Merged && PlaceOf(li.Lodge, out float2 c, out float h))
                                pano.AddPlace(PanoramaPlaces.KindResort, c, PanoramaPlaces.FactsOfRole(PanoramaPlaces.RoleLodge, SkiLodgeParkingSystem.IsRoadLodge(li)), 0, h);
                    }
                    if (!TrailMapRules.Box(m_MountainPts, out m_GroundMin, out m_GroundSize))
                    {
                        m_MountainPart = MountainPart.Idle;
                        m_GroundSize = 0f;
                        pano.NoMountain(m_MountainArea);
                        return;
                    }
                    m_MountainPart = MountainPart.Ground;
                    m_MountainAt = 0;
                    return;
                case MountainPart.Ground:
                    if (m_MountainAt == 0)
                        m_GroundSamples.Clear();
                    if (m_MountainAt < MountainGroundRules.Grid && pano.ProbeMountain(m_GroundMin, m_GroundSize, m_MountainAt, m_GroundSamples))
                    {
                        m_MountainAt++;
                        return;
                    }
                    bool changed = ReadGround();
                    m_MountainPart = m_GroundOnly ? MountainPart.Idle : MountainPart.Commit;   // Commit on a frame of its own: the hash reads every point
                    if (m_GroundOnly && changed)
                        m_MountainSig = long.MinValue;   // the next frame collects again
                    return;
                case MountainPart.Commit:
                    m_MountainPart = MountainPart.Idle;
                    pano.CommitMountain(m_GroundMin, m_GroundSize, MountainStyle(), m_Ground, m_MountainOpened);
                    m_MountainOpened = false;
                    return;
            }
        }

        /// <summary>The snow line, the leaves and the trails with snow, from the samples. True when a picture of it would differ.</summary>
        private bool ReadGround()
        {
            m_GroundFrame = UnityEngine.Time.frameCount;
            if (m_GroundArea != m_MountainArea)
            {
                m_GroundArea = m_MountainArea;
                m_Ground = new MountainGround { Step = -1 };
            }
            MountainGround was = m_Ground;
            float start = SnowLineRules.CalendarWinterStart, end = SnowLineRules.CalendarWinterEnd, date = 0f;
            if (m_ClimateSystem != null && m_PrefabSystem != null)
            {
                SkiClimateCalendar.WinterWindow(m_ClimateSystem, m_PrefabSystem, out start, out end);
                date = (float)m_ClimateSystem.currentDate;
            }
            m_Ground.Leaf = MountainGroundRules.LeafOf(date, start, end);
            int step = MountainGroundRules.StepOf(m_GroundSamples, was.Step, out float lo, out float hi);
            if (step < 0)
                step = m_Ground.Leaf == MountainGroundRules.LeafNone ? 0 : MountainGroundRules.Steps;   // no snow map yet: by the calendar
            if (step != was.Step)
            {
                m_Ground.Step = step;
                m_Ground.LineM = MountainGroundRules.LineM(step, lo, hi);
            }
            long trails = 0L;
            for (int i = 0; i < m_Stats.RunCount && i < m_Stats.RunLiveCount; i++)
            {
                RunStats r = m_Stats.GetRun(i);
                if (r.Sign != m_MountainArea)
                    continue;
                if (MountainGroundRules.TrailSnowy(m_Stats.GetRunLive(i).SnowDepthCm, m_TrailsSnowy.Contains(r.Entity)))
                {
                    m_TrailsSnowy.Add(r.Entity);
                    trails = unchecked(trails * 31L + r.Entity.Index);
                }
                else
                    m_TrailsSnowy.Remove(r.Entity);
            }
            bool changed = m_Ground.Step != was.Step || m_Ground.Step > 0 && (m_Ground.Leaf != was.Leaf || trails != m_GroundTrails);
            m_GroundTrails = trails;
            return changed;
        }

        /// <summary>One trail of the area, as BuildMap reads it. No name and no number: a new name paints nothing.</summary>
        private void CollectMountainTrail(PanoramaSystem pano, in RunStats r, int row)
        {
            if (r.Sign != m_MountainArea)
                return;
            TrailSystem trails = Trails;
            float2[] geom = null;
            float width = 0f;
            bool loop = true;
            if ((r.TrailKind == TrailRules.TrailGroomed || r.TrailKind == TrailRules.TrailNatural || r.TrailKind == TrailRules.TrailCatTrack) && trails != null && trails.IsLiveTrail(r.Entity))
            {
                TrailShape shape = trails.ShapeOf(r.Entity);
                geom = shape.Pos;
                loop = false;
                for (int k = 0; k < shape.Count; k++)
                    width += shape.Width[k];
                width = shape.Count > 0 ? width / shape.Count : 0f;
            }
            else if (((IRunSource)m_Catalog).TryGet(r.Entity, out RunSourceView v) && v.Outline != null && v.Outline.Length >= 3)
                geom = v.Outline;
            if (geom == null || geom.Length < 2)
                return;
            m_MountainInk.Band = r.Band;
            m_MountainInk.GradePct = r.GradePct;
            TrailMarkAndInk(m_MountainInk, DisplayState.Scheme == GradeScheme.European, out int shapeOf, out float3 color, out int ink);
            pano.AddTrail(geom, loop, r.TrailKind, r.Band, width, "", r.Entity, ink, shapeOf, color, 0);
            if (row < m_Stats.RunLiveCount && MountainGroundRules.TrailSnowy(m_Stats.GetRunLive(row).SnowDepthCm, m_TrailsSnowy.Contains(r.Entity)))
                pano.MountainTrailSnow();
            m_MountainPts.AddRange(geom);
            m_MountainPicked++;
            m_MountainCost.Trails++;
            m_MountainCost.Points += geom.Length;
        }

        private void CollectMountainLift(PanoramaSystem pano, in LiftStats l)
        {
            if (l.Sign != m_MountainArea || !l.HasBase || !l.HasTop || !EntityManager.TryGetComponent(l.Entity, out Game.Objects.Transform a) ||
                !EntityManager.TryGetComponent(l.Top, out Game.Objects.Transform b))
                return;
            pano.AddLift(a.m_Position.xz, b.m_Position.xz, "", l.Entity, l.Top);
            m_MountainPts.Add(a.m_Position.xz);
            m_MountainPts.Add(b.m_Position.xz);
            m_MountainPicked++;
            m_MountainCost.Lifts++;
            m_MountainCost.Points += 2;
        }

        /// <summary>Whether each lift of the shown picture moves now: the hold of its loop, or its tram's state. Not LiftStats.Status, which knows no night.</summary>
        private void ReadMountainMoves(PanoramaSystem pano, List<bool> into)
        {
            into.Clear();
            PanoramaSystem.MountainPicture p = pano.MountainOf(m_SelectedResort);
            if (p == null)
                return;
            m_MountainChairs = m_MountainChairs ?? World.GetExistingSystemManaged<ChairPinSystem>();
            m_MountainTram = m_MountainTram ?? World.GetExistingSystemManaged<TramShuttleSystem>();
            foreach (PanoramaSystem.MountainLift l in p.Lifts)
                into.Add(m_MountainTram != null && m_MountainTram.TryGetShuttle(l.Base, l.Top, out ShuttleView view) ? view.State == ShuttleState.Running
                    : m_MountainChairs != null && m_MountainChairs.TryGetRideGate(l.Base, l.Top, out bool held, out _) && !held);
        }

        /// <summary>bindings.ts MountainState (one shape: every field, every time).</summary>
        private void WriteMountain(IJsonWriter writer)
        {
            PanoramaSystem pano = m_MountainActive ? Panorama : null;
            PanoramaSystem.MountainPicture p = pano?.MountainOf(m_SelectedResort);
            writer.TypeBegin("SkiResortMod.MountainState");
            writer.PropertyName("state");
            writer.Write(pano != null ? pano.MountainStateOf(m_SelectedResort) : PanoramaSystem.MountainWait);
            writer.PropertyName("sign");
            UnityWriters.Write(writer, m_SelectedResort);
            writer.PropertyName("url");
            writer.Write(p != null ? p.Url : "");
            writer.PropertyName("lifts");
            int n = p != null ? p.Lifts.Count : 0;
            writer.ArrayBegin((uint)n);
            for (int i = 0; i < n; i++)
            {
                writer.TypeBegin("SkiResortMod.MountainLift");
                writer.PropertyName("entity");
                UnityWriters.Write(writer, p.Lifts[i].Base);
                writer.PropertyName("top");
                UnityWriters.Write(writer, p.Lifts[i].Top);
                writer.PropertyName("pts");
                int[] pts = p.Lifts[i].Pts;
                writer.ArrayBegin((uint)pts.Length);
                for (int k = 0; k < pts.Length; k++)
                    writer.Write(pts[k]);
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("lodges");
            int m = p != null ? p.Lodges.Count : 0;
            writer.ArrayBegin((uint)m);
            for (int i = 0; i < m; i++)
                writer.Write(p.Lodges[i]);
            writer.ArrayEnd();
            writer.TypeEnd();
        }

        /// <summary>`mountainMoves`: one bool per row of `mountain`.lifts, in its order.</summary>
        private void WriteMountainMoves(IJsonWriter writer)
        {
            writer.ArrayBegin((uint)m_MountainMoves.Count);
            for (int i = 0; i < m_MountainMoves.Count; i++)
                writer.Write(m_MountainMoves[i]);
            writer.ArrayEnd();
        }
    }
}
