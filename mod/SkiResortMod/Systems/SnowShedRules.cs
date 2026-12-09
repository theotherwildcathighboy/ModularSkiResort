// Snow sheds (1.1 r24/snowshed, docs/research/1.1/R24-SNOWSHED-REPORT.md; probes R23-SHEDPROBE-REPORT.md P0b + P0c). Pure file (System +
// Unity.Mathematics), linked into tests/ResortBatch (SH-1..SH-9). SnowShedSystem applies it; SkiHazardSystem.Roads asks UnderShed.
//
//   The net     a shed is our own net on the FencePrefab class: one prefab per width class (never per placement), drawn with the vanilla
//               net tool over a road, a track, a path or open ground. At every load SnowShedSystem forges each SkiSnowShed* net prefab:
//               NetData.m_RequiredLayers = m_ConnectLayers = LayerMask (bit 30, our own), NetGeometryData.m_MergeLayers = None. No vanilla
//               net lists bit 30, so NetUtils.CanConnect is false both ways (1.7.0f1 Game.Net/NetUtils.cs:499-503): a shed never splits a
//               road, never shares a node, and traffic passes under it (P0c). Merge None keeps shed X nodes and joints placeable (P0c fact
//               P3); then every shed node is DeadEnd, so the end portals are ours (below). The lift types own bits 24..29.
//   Wall side   the piece is asymmetric: its wall (the uphill side) sits at +x of the piece frame (the imported generation B piece lays
//               it on the left, so the net's section carries m_Invert and the frame row is authored at 180 deg with m_FlipWhenInverted:
//               slot r24, NetCompositionSystem.cs:484-499). The frame runs along the drawing
//               direction (start node to end node), except where the composition carries CompositionFlags.General.Invert (vanilla sets it
//               for an InvertLefthandTraffic net in a left-hand-traffic city, Game.Net/CompositionSelectSystem.cs:481-495, and reverses the
//               sections, Game.Prefabs/NetCompositionHelpers.cs:615-640): then the frame runs backward. Flip after placement: the vanilla
//               net tool's Replace mode on a shed edge (a click with the Reverse option on inverts the edge, NetToolSystem.cs:3482,
//               3637-3640; a replace drag from the end node to the start node inverts it, :3528, :3590). Needs PlacementFlags.AllowMirror
//               (forged too, NetToolSystem.cs:5825). Nothing of ours is saved: the edge's own direction carries the side.
//   Portals     a real end is a node with exactly 1 shed edge among its ConnectedEdge (roads, tracks and paths there do not count). It
//               gets one never-saved portal prop, facing out along the edge's end tangent. The portal mesh is authored looking out (+z
//               outward) with the wall at +x ("R"); its mirror ("L") stands where the wall is on the left of the outward direction.
//   Debris      a road (later track / path) edge sample is under a shed when a shed edge's spine (sampled every SpineStepM) passes within
//               the shed's half width in plan and within BandDyM in height at the nearest spine point (P0c section "debris query"). The
//               shed's own height only (r46 took back r42's widening by the host's Elevation): a shed on the terrain under a raised road
//               does not cover it. A host sample more than HazardWorldRules.BridgeClearanceM over the terrain is a bridge (no debris).
//   Tooltip     r46: while a shed is drawn, HostOffset finds a road, track or path that runs BandDyM or more above or below the shed along
//               OffShareMin of its length; SnowShedTooltipSystem states it as a fact (the height in the player's units).
//   Roof snow   one strip per shed edge on the roof top (the class profile laid between the edge's left and right curves, as the piece is
//               deformed), RoofSnowM thick from our snow depth at the edge (the r10 readback, altitude-correct). Never saved.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One shed edge for the debris test: its spine (world points along the edge curve) and its half width.</summary>
    public sealed class ShedBand
    {
        public float3[] Spine;
        public float Half;
    }

    /// <summary>A shed width class: the net prefab, its portals and the roof-top profile the snow strip lies on.</summary>
    public sealed class ShedClass
    {
        public string Net;           // the net prefab name (SkiSnowShed*)
        public string PortalR;       // the portal looking out, wall at +x
        public string PortalL;       // its mirror (wall on the left looking out); null: PortalR mirrored is not available, PortalR stands
        public float WidthM;         // the host class: roads up to this wide fit under; the debris band half width is WidthM / 2
        public float NetWidthM;      // the piece and net width (NetPieceData.m_Width): the whole structure, fascia to wedge toe, both sides
        public float2[] Roof;        // the roof top across the piece, valley edge first: (x in m from the piece center, y in m above the edge)
    }

    public static class SnowShedRules
    {
        public const string NamePrefix = "SkiSnowShed";
        public const int LayerBit = 30;
        public const uint LayerMask = 1u << LayerBit;
        /// <summary>Lift line type layers start here (LiftLineToolSystem.TypeLayerFirstBit): the shed bit must stay above them.</summary>
        public const int LiftTypeFirstBit = 24;
        public const float SpineStepM = 2f;          // the debris test's spine sampling (P0c: every 2 m)
        public const float BandDyM = 3f;             // a host under the shed: |dy| at the nearest spine point (P0c)
        /// <summary>The forged NetGeometryData.m_EdgeLengthRange.max (vanilla sets 200 m for every net, Game.Prefabs/NetInitializeSystem.cs:931).
        /// The piece is 64 m long and stretches over the whole edge, so a longer edge would stretch the art; it also keeps each validation
        /// sub-quad at 8 m or less (an edge is tested in 8 quads, Game.Net/ValidationHelpers.cs:3451-3500), which the band margin relies on.</summary>
        public const float EdgeLengthMaxM = 64f;
        public const string FrameSuffix = "Frame";

        /// <summary>A frame row prefab (SkiSnowShed&lt;w&gt;Frame, the piece's NetPieceObjects every 6 m). Vanilla gives such a plain static
        /// object GeometryFlags.Overridable (Game.Prefabs/ObjectInitializeSystem.cs:624-627), and Game.Objects.OverrideSystem then hides
        /// every frame whose footprint meets the host road or track under the shed (NetIterator, OverrideSystem.cs:1095-1150; slot r24: all
        /// frames over a host carried Overridden). Without the flag the frames count in validation and refuse every shed over a host
        /// ("Overlapping items", slot r24 run 3), so the forge also sets IgnoreSecondaryCollision, the vanilla utility pole flag
        /// (ObjectInitializeSystem.cs:616-619): a secondary object with it is skipped by object and net validation
        /// (Game.Objects/ValidationHelpers.cs:1775, Game.Net/ValidationHelpers.cs:689).</summary>
        public static bool IsFrameName(string name) => IsShedName(name) && name.EndsWith(FrameSuffix, StringComparison.Ordinal);
        public const float StripStepM = 4f;          // the roof strip's segments along the edge (the piece's own 4 m segments)
        public const float RoofSnowFromM = 0.05f;    // no strip under this ground snow depth
        public const float RoofSnowMinM = 0.06f;
        public const float RoofSnowMaxM = 0.45f;
        public const float RoofSnowStepM = 0.05f;    // the thickness is quantized: a rebuild only on a 5 cm change
        public const float RoofSnowEdgeM = 0.02f;    // the strip's two long edges sit just on the roof (a soft mound, no wall); at a real end the end row too

        /// <summary>The shed width classes: 8 m (path, one track, alley, gravel), 16 m (Small Road, two tracks), 24 m (Medium Road). The roof
        /// falls to the valley (-x) from the wall (+x). Roof = the generator's manifest roof_profile (assets/blender/snow_shed_net.py,
        /// generation B: 0.1 m inside each roof edge, one tall class, clear 7.0 m); ResortBatch SH-8 checks the shape. NetWidthM = the manifest
        /// net_width_m: the game saturates every piece vertex to +-m_Width / 2 (Game.Rendering/BatchMeshHelpers.cs:884, 893), so the piece
        /// width must hold the whole mesh, wedge included (r24 art pass); the composition is centered on the curve, so it is twice the wider side.</summary>
        public static readonly ShedClass[] Classes =
        {
            new ShedClass { Net = "SkiSnowShed08", PortalR = "SkiSnowShed08PortalR", PortalL = "SkiSnowShed08PortalL", WidthM = 8f, NetWidthM = 25.2f,
                            Roof = new[] { new float2(-5.50f, 8.321f), new float2(-3.36f, 8.776f), new float2(-1.22f, 9.231f), new float2(0.92f, 9.686f),
                                           new float2(3.06f, 10.141f), new float2(5.20f, 10.596f) } },
            new ShedClass { Net = "SkiSnowShed16", PortalR = "SkiSnowShed16PortalR", PortalL = "SkiSnowShed16PortalL", WidthM = 16f, NetWidthM = 34.9f,
                            Roof = new[] { new float2(-9.60f, 8.518f), new float2(-5.82f, 9.184f), new float2(-2.04f, 9.851f), new float2(1.74f, 10.517f),
                                           new float2(5.52f, 11.184f), new float2(9.30f, 11.850f) } },
            new ShedClass { Net = "SkiSnowShed24", PortalR = "SkiSnowShed24PortalR", PortalL = "SkiSnowShed24PortalL", WidthM = 24f, NetWidthM = 44.3f,
                            Roof = new[] { new float2(-13.70f, 8.914f), new float2(-8.26f, 9.679f), new float2(-2.82f, 10.443f), new float2(2.62f, 11.208f),
                                           new float2(8.06f, 11.972f), new float2(13.50f, 12.737f) } },
        };

        public static bool IsShedName(string name) => name != null && name.StartsWith(NamePrefix, StringComparison.Ordinal);

        /// <summary>A net prefab carrying the shed bit in its required layers (after the forge).</summary>
        public static bool IsShedLayers(uint requiredLayers) => (requiredLayers & LayerMask) != 0;

        /// <summary>The forged masks: required = connect = the shed bit alone (the Fence bit must go: roads list Fence, P0b fact 1).</summary>
        public static void Forge(out uint required, out uint connect)
        {
            required = LayerMask;
            connect = LayerMask;
        }

        public static ShedClass ClassOf(string netName)
        {
            if (netName == null)
                return null;
            foreach (ShedClass c in Classes)
                if (string.Equals(c.Net, netName, StringComparison.Ordinal))
                    return c;
            return null;
        }

        /// <summary>A node is a real shed end when exactly one shed edge meets it (a joint has 2, an X 4).</summary>
        public static bool RealEnd(int shedEdgesAtNode) => shedEdgesAtNode == 1;

        /// <summary>The portal at an edge end looks out along the edge (start: backward, end: forward). Its wall is on the right of the
        /// outward direction (portal R) when the outward direction runs with the piece frame: the end node of a plain edge, the start node of
        /// an inverted one. Else portal L.</summary>
        public static bool PortalWallRight(bool atEdgeEnd, bool compositionInverted) => atEdgeEnd != compositionInverted;

        /// <summary>The wall side of an edge in the drawing direction: right unless the composition is inverted.</summary>
        public static bool WallRightOfDrawing(bool compositionInverted) => !compositionInverted;

        /// <summary>The yaw (radians, atan2(x, z)) of a direction in plan.</summary>
        public static float Yaw(float3 dir) => math.atan2(dir.x, dir.z);

        // ---------------------------------------------------------------------------------------------------------------- the debris test

        /// <summary>The nearest point of a spine to <paramref name="p"/> in plan: its squared plan distance and its height.
        /// <paramref name="pastEnd"/>: the point lies beyond the spine's first or last point (more than EndSlackM along the end tangent):
        /// a shed end is square, so such a point is not under it even within the half width.</summary>
        public static float SpineNearest(float3[] spine, float3 p, out float y, out bool pastEnd)
        {
            y = 0f;
            pastEnd = false;
            if (spine == null || spine.Length == 0)
                return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            int last = spine.Length - 2;
            for (int i = 0; i + 1 < spine.Length; i++)
            {
                float2 a = spine[i].xz, b = spine[i + 1].xz, ab = b - a;
                float len2 = math.lengthsq(ab);
                float raw = len2 > 1e-8f ? math.dot(p.xz - a, ab) / len2 : 0f;
                float t = math.saturate(raw);
                float d2 = math.lengthsq(p.xz - (a + ab * t));
                if (d2 < best)
                {
                    best = d2;
                    y = math.lerp(spine[i].y, spine[i + 1].y, t);
                    float len = math.sqrt(len2);
                    pastEnd = (i == 0 && raw * len < -EndSlackM) || (i == last && (raw - 1f) * len > EndSlackM);
                }
            }
            if (spine.Length == 1)
            {
                best = math.lengthsq(p.xz - spine[0].xz);
                y = spine[0].y;
            }
            return best;
        }

        public const float EndSlackM = 0.25f;

        /// <summary>The point lies under one of the sheds: within its half width of its spine in plan (square ends) and within BandDyM in
        /// height there (the shed's own height: r46 took back r42's widening by the host's Game.Net.Elevation, owner decision 2026-12-09;
        /// a shed on the terrain under a raised road does not cover it, the shed tooltip says so while drawing, HostOffset).</summary>
        public static bool UnderShed(float3 p, IReadOnlyList<ShedBand> sheds)
        {
            if (sheds == null)
                return false;
            for (int i = 0; i < sheds.Count; i++)
            {
                ShedBand s = sheds[i];
                if (s == null || !(s.Half > 0f))
                    continue;
                float d2 = SpineNearest(s.Spine, p, out float y, out bool pastEnd);
                if (!pastEnd && d2 <= s.Half * s.Half && math.abs(p.y - y) < BandDyM)
                    return true;
            }
            return false;
        }

        // ---------------------------------------------------------------------------------------------------------------- the host offset (r46)

        /// <summary>The share of a shed's spine points (of all of them) along which a host runs out of the band before the tooltip names it:
        /// a quarter of the shed's length. Under it the offset is a ramp or a crossing end, not a host the shed misses.</summary>
        public const float OffShareMin = 0.25f;

        /// <summary>The host kinds of HostOffset (the tooltip's key suffix: Road, Track, Path).</summary>
        public const int HostRoad = 0, HostTrack = 1, HostPath = 2;
        public static readonly string[] HostKindNames = { "Road", "Track", "Path" };

        /// <summary>The host offset of one shed: for each spine point, the nearest host point in plan (hosts: polylines of the road, track
        /// or path edges near the shed, their kind in <paramref name="hostKinds"/>) within the shed's half width; its height minus the
        /// spine's height there. <paramref name="offShare"/>: the share of all spine points whose host lies BandDyM or more above or below;
        /// <paramref name="offsetM"/>: the median height difference of those points of the most frequent kind (positive: the host runs
        /// above the shed); <paramref name="kind"/>: that kind (-1 with no such point). True when the share reaches OffShareMin: the shed
        /// does not cover the host along a meaningful part of its length. Allocates (managed lists): call it on a change only.</summary>
        public static bool HostOffset(float3[] spine, float half, IReadOnlyList<float3[]> hosts, IReadOnlyList<int> hostKinds,
                                      out float offShare, out float offsetM, out int kind)
        {
            offShare = 0f;
            offsetM = 0f;
            kind = -1;
            if (spine == null || spine.Length == 0 || hosts == null || hostKinds == null || !(half > 0f))
                return false;
            var dys = new List<float>(spine.Length);
            var kinds = new List<int>(spine.Length);
            for (int i = 0; i < spine.Length; i++)
            {
                float best = half * half;
                bool found = false;
                float dy = 0f;
                int k = -1;
                for (int h = 0; h < hosts.Count && h < hostKinds.Count; h++)
                {
                    float3[] host = hosts[h];
                    if (host == null || host.Length < 2)
                        continue;
                    float d2 = SpineNearest(host, spine[i], out float hy, out _);
                    if (d2 <= best)
                    {
                        best = d2;
                        found = true;
                        dy = hy - spine[i].y;
                        k = hostKinds[h];
                    }
                }
                if (found && math.abs(dy) >= BandDyM)
                {
                    dys.Add(dy);
                    kinds.Add(k);
                }
            }
            offShare = dys.Count / (float)spine.Length;
            if (dys.Count == 0)
                return false;
            // the kind with the most off points (ties: the lower kind id), then the median of its offsets
            int bestKind = -1, bestCount = 0;
            for (int i = 0; i < kinds.Count; i++)
            {
                int c = 0;
                for (int j = 0; j < kinds.Count; j++)
                    if (kinds[j] == kinds[i])
                        c++;
                if (c > bestCount || (c == bestCount && kinds[i] < bestKind))
                {
                    bestCount = c;
                    bestKind = kinds[i];
                }
            }
            var mine = new List<float>(bestCount);
            for (int i = 0; i < dys.Count; i++)
                if (kinds[i] == bestKind)
                    mine.Add(dys[i]);
            mine.Sort();
            int n = mine.Count;
            offsetM = n % 2 == 1 ? mine[n / 2] : 0.5f * (mine[n / 2 - 1] + mine[n / 2]);
            kind = bestKind;
            return offShare >= OffShareMin;
        }

        /// <summary>The spine sample count of an edge of this length (every SpineStepM, both ends included).</summary>
        public static int SpineSamples(float lengthM) => math.max(2, (int)math.ceil(math.max(0f, lengthM) / SpineStepM) + 1);

        // ---------------------------------------------------------------------------------------------------------------- the roof snow

        /// <summary>The roof snow thickness for the ground snow depth at the shed (m): none under RoofSnowFromM (a NaN depth: none), else the
        /// depth clamped to RoofSnowMinM..RoofSnowMaxM, quantized to RoofSnowStepM.</summary>
        public static float RoofSnowM(float depthM)
        {
            if (!(depthM >= RoofSnowFromM))
                return 0f;
            float t = math.clamp(depthM, RoofSnowMinM, RoofSnowMaxM);
            return math.max(RoofSnowMinM, math.round(t / RoofSnowStepM) * RoofSnowStepM);
        }

        /// <summary>Strip samples along one half of an edge (the piece's 4 m segments): at least 2.</summary>
        public static int StripSamples(float lengthM) => math.max(2, (int)math.ceil(math.max(0f, lengthM) / StripStepM) + 1);

        /// <summary>A flat roof for a net without a class (the probe art): the piece width at the band top.</summary>
        public static float2[] FlatRoof(float widthM, float topM) =>
            new[] { new float2(-widthM * 0.5f, topM), new float2(widthM * 0.5f, topM) };

        /// <summary>Lays the roof snow strip: rows along the edge (<paramref name="left"/>[i] / <paramref name="right"/>[i] are the edge's left
        /// and right curve points, as the piece is deformed between them), columns across the roof profile. A vertex at piece x lies at
        /// lerp(left, right, x / width + 0.5) raised by the profile height plus the thickness (RoofSnowEdgeM on the two long edges). An
        /// inverted composition mirrors x (the sections are reversed). Two triangles per cell, wound up. UV: plan meters / 4.
        /// <paramref name="closeStart"/> / <paramref name="closeEnd"/>: the first / last row lies at RoofSnowEdgeM over the whole profile (a real
        /// end: the mound runs down onto the portal top, so no open slit shows above the portal).</summary>
        public static void LayStrip(float3[] left, float3[] right, float2[] roof, float widthM, bool inverted, float thicknessM,
                                    List<float3> verts, List<float2> uvs, List<int> tris, bool closeStart = false, bool closeEnd = false)
        {
            verts.Clear();
            uvs.Clear();
            tris.Clear();
            if (left == null || right == null || left.Length < 2 || left.Length != right.Length || roof == null || roof.Length < 2 ||
                !(widthM > 0f) || !(thicknessM > 0f))
                return;
            int cols = roof.Length;
            for (int i = 0; i < left.Length; i++)
            {
                for (int k = 0; k < cols; k++)
                {
                    float2 q = roof[k];
                    float x = inverted ? -q.x : q.x;
                    float u = x / widthM + 0.5f;
                    float3 p = left[i] + (right[i] - left[i]) * u;
                    bool edge = k == 0 || k == cols - 1 || (closeStart && i == 0) || (closeEnd && i == left.Length - 1);
                    p.y += q.y + (edge ? RoofSnowEdgeM : thicknessM);
                    verts.Add(p);
                    uvs.Add(p.xz * 0.25f);
                }
            }
            for (int i = 0; i + 1 < left.Length; i++)
            {
                for (int k = 0; k + 1 < cols; k++)
                {
                    int a = i * cols + k, b = a + 1, c = a + cols, d = c + 1;
                    // up-facing: in Unity's left-handed frame a clockwise turn seen from above faces up
                    if (UpFacing(verts[a], verts[c], verts[b]))
                    {
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(d);
                    }
                    else
                    {
                        tris.Add(a); tris.Add(b); tris.Add(c);
                        tris.Add(b); tris.Add(d); tris.Add(c);
                    }
                }
            }
        }

        /// <summary>The triangle (a, b, c) faces up in Unity's winding (clockwise seen from the front: normal = cross(b - a, c - a)).</summary>
        public static bool UpFacing(float3 a, float3 b, float3 c) => math.cross(b - a, c - a).y > 0f;

        // ---------------------------------------------------------------------------------------------------------------- the rebuild key

        /// <summary>An order-free hash of the shed set: per edge its entity, its end points (cm) and its prefab. A change of any shed edge
        /// (added, removed, moved, flipped, replaced by another class) changes it.</summary>
        public static uint EdgeKey(int index, int version, float3 a, float3 d, int prefabIndex)
        {
            int3 ca = (int3)math.round(a * 100f), cd = (int3)math.round(d * 100f);
            return math.hash(new int4(index, version, prefabIndex, 0x5ED)) ^ math.hash(ca) * 31u ^ math.hash(cd) * 131u;
        }
    }
}
