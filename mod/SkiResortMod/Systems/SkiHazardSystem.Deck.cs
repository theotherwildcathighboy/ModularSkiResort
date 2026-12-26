// The snow on a bridge deck that a large slide hit (the mesh: DeckSnowRules.cs; drawn by TrailRibbonSystem.Deck.cs). A look only: it shows
// why the traffic is slow there, and it goes with the reason.
//   Road    until the lanes' wear is cleared (a road crew, or the fallback); the snow thins with the wear. Track: until the lanes run at
//           full speed again. Path: until the slide's own debris is cleared. The pile on the ground keeps its own time.
//   Load    nothing saved: a saved slide that still lies (SkiTrailSlide) finds its decks again; a road deck with worn lanes gets its snow
//           back until the slide's debris is cleared. A track runs at full speed after a load, so it has none.
// The check runs with the system's update (every 256 frames), and only while a deck has snow.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private struct DeckFind
        {
            public Entity Edge;
            public int Kind;           // SnowShedRules.HostRoad, HostTrack, HostPath
            public float3[] Samples;
            public bool[] Reached;
        }

        private struct DeckSnow
        {
            public int Kind, UntilFrame;   // UntilFrame 0: the road's or the track's own debris says when
        }

        private TrailRibbonSystem m_Ribbons;
        private readonly List<DeckFind> m_DeckFinds = new List<DeckFind>();   // of the slide being scanned
        private readonly Dictionary<Entity, DeckSnow> m_Decks = new Dictionary<Entity, DeckSnow>();
        private bool m_DecksSeeded;
        private ComponentLookup<NetPieceData> m_PieceDataRO;   // taken in OnCreate

        /// <summary>No snow on any deck (a load, or Mountain hazards off); the next check looks for the saved slides' decks.</summary>
        private void ClearDecks()
        {
            foreach (Entity edge in m_Decks.Keys)
                m_Ribbons?.DropDeckSnow(edge);
            m_Decks.Clear();
            m_DeckFinds.Clear();
            m_DecksSeeded = false;
        }

        private void FindDeck(Entity edge, int kind, float3[] samples, bool[] inSnow, List<int> onGround) =>
            m_DeckFinds.Add(new DeckFind
            {
                Edge = edge, Kind = kind, Samples = (float3[])samples.Clone(), Reached = DeckSnowRules.ReachedOf(inSnow, onGround),
            });

        /// <summary>The snow of one slide on the decks its scan found. <paramref name="until"/>: the slide's debris; <paramref name="loaded"/>:
        /// the edges' own debris lists do not know them (after a load).</summary>
        private void LayDecks(Entity trail, in SkiTrailSlide slide, float anchor, int until, bool loaded)
        {
            if (m_DeckFinds.Count == 0 || !PathLook(trail, slide, AvalancheLookRules.SlideNatural, out SlideLook look))
            {
                m_DeckFinds.Clear();
                return;
            }
            var field = new SlideField(look);
            bool dirty = AvalancheLookRules.Dirty(float.MaxValue, anchor);
            int cap = DeckSnowRules.SlideVertexCap / m_DeckFinds.Count;
            foreach (DeckFind f in m_DeckFinds)
            {
                bool own = f.Kind == SnowShedRules.HostRoad ? m_RoadDebris.ContainsKey(f.Edge) : f.Kind == SnowShedRules.HostTrack && m_TrackDebris.ContainsKey(f.Edge);
                if ((!own && !loaded && f.Kind != SnowShedRules.HostPath) || !StripOf(f, out DeckStrip strip))
                    continue;   // nothing slows there
                float2 cross = f.Samples[0].xz;
                foreach (float3 s in f.Samples)
                    if (HazardSlideRules.PolylineDist2(look.Shape.Pos, s.xz) < HazardSlideRules.PolylineDist2(look.Shape.Pos, cross))
                        cross = s.xz;
                uint seed = look.Seed;
                m_Ribbons.LayDeckSnow(f.Edge, trail, field.Locate(cross).x - SlidePathRules.AboveM, slide.LengthM, dirty, () => DeckSnowRules.Lay(strip, field.At, cap, seed));
                m_Decks[f.Edge] = new DeckSnow { Kind = f.Kind, UntilFrame = own ? 0 : until };
            }
            m_DeckFinds.Clear();
        }

        /// <summary>The edge's border lines (its geometry, and on to its two nodes), its surface's profile across and its lanes' middles.</summary>
        private bool StripOf(in DeckFind f, out DeckStrip strip)
        {
            strip = null;
            if (!EntityManager.TryGetComponent(f.Edge, out EdgeGeometry geo) || !EntityManager.TryGetComponent(f.Edge, out Composition comp) ||   // perf-sync-ok: per bridge deck a large slide hits (rare); a net edge's own data, written only when it is built
                !EntityManager.TryGetComponent(comp.m_Edge, out NetCompositionData data) || !(data.m_Width > 0f))   // perf-sync-ok: per hit bridge deck (rare); prefab data
                return false;
            var left = new List<float3>();
            var right = new List<float3>();
            AddDeckRows(geo.m_Start, left, right);
            AddDeckRows(geo.m_End, left, right);
            AddDeckNode(f.Samples[0], left, right, 0);
            AddDeckNode(f.Samples[f.Samples.Length - 1], left, right, left.Count - 1);
            strip = new DeckStrip
            {
                Left = left.ToArray(), Right = right.ToArray(), WidthM = data.m_Width, Samples = f.Samples, Reached = f.Reached, LaneX = System.Array.Empty<float>(),
                Surface = new float[DeckSnowRules.SurfacePoints],
            };
            float3 l = MathUtils.Position(geo.m_Start.m_Left, 0.5f), r = MathUtils.Position(geo.m_Start.m_Right, 0.5f);
            if (EntityManager.TryGetBuffer(comp.m_Edge, true, out DynamicBuffer<NetCompositionPiece> pieces))   // perf-sync-ok: per hit bridge deck (rare); prefab data
            {
                m_PieceDataRO.Update(this);
                for (int i = 0; i < strip.Surface.Length; i++)
                {
                    float3 p = math.lerp(l, r, (i + 0.5f) / strip.Surface.Length);
                    strip.Surface[i] = NetUtils.TryGetSurfaceHeight(geo, data, pieces, ref m_PieceDataRO, p, out float y) ? y - p.y : float.NaN;
                }
                DeckSnowRules.Level(strip.Surface);
            }
            if (EntityManager.TryGetBuffer(comp.m_Edge, true, out DynamicBuffer<NetCompositionLane> lanes))   // perf-sync-ok: per hit bridge deck (rare); prefab data
            {
                var at = new List<float>();
                for (int i = 0; i < lanes.Length; i++)
                    if ((lanes[i].m_Flags & (LaneFlags.Road | LaneFlags.Track)) != 0 && (lanes[i].m_Flags & (LaneFlags.Master | LaneFlags.Parking | LaneFlags.BicyclesOnly)) == 0)
                        at.Add(lanes[i].m_Position.x);
                strip.LaneX = at.ToArray();
            }
            return true;
        }

        private static void AddDeckRows(Game.Net.Segment seg, List<float3> left, List<float3> right)
        {
            int n = math.clamp((int)math.ceil(math.cmax(seg.m_Length) / 1.5f), 2, 200);
            for (int i = left.Count == 0 ? 0 : 1; i <= n; i++)   // the second half starts where the first ends
            {
                left.Add(MathUtils.Position(seg.m_Left, i / (float)n));
                right.Add(MathUtils.Position(seg.m_Right, i / (float)n));
            }
        }

        /// <summary>The deck goes on past the edge's own geometry to its node, where the next edge's snow begins.</summary>
        private static void AddDeckNode(float3 node, List<float3> left, List<float3> right, int end)
        {
            float3 half = 0.5f * (right[end] - left[end]), to = node - left[end] - half;
            if (math.lengthsq(to.xz) < 0.04f)
                return;
            int at = end == 0 ? 0 : end + 1;
            left.Insert(at, node - half);
            right.Insert(at, node + half);
        }

        /// <summary>The highest wear of a road edge's car lanes.</summary>
        private float CarWear(Entity edge)
        {
            float max = 0f;
            if (EntityManager.TryGetBuffer(edge, true, out DynamicBuffer<Game.Net.SubLane> subs))   // perf-sync-ok: every 256 frames, only while a bridge deck has slide snow
                for (int j = 0; j < subs.Length; j++)
                    if (EntityManager.HasComponent<Game.Net.CarLane>(subs[j].m_SubLane) && EntityManager.TryGetComponent(subs[j].m_SubLane, out LaneCondition lc))   // perf-sync-ok: every 256 frames, only while a bridge deck has slide snow
                        max = math.max(max, lc.m_Wear);
            return max;
        }

        /// <summary>Takes the snow off the decks whose traffic runs again, and thins it as a road crew works.</summary>
        private void DeckTick(uint now)
        {
            if (m_Decks.Count == 0 && m_DecksSeeded)
                return;
            if (!m_DecksSeeded)
                SeedDecks(now);
            foreach (Entity edge in new List<Entity>(m_Decks.Keys))
            {
                DeckSnow d = m_Decks[edge];
                bool there = EntityManager.Exists(edge) && !EntityManager.HasComponent<Deleted>(edge);
                bool done = !there || (d.UntilFrame != 0 && !AvalancheRules.FrameAfter(d.UntilFrame, now));
                if (!done && d.Kind == SnowShedRules.HostTrack)
                    done = !m_TrackDebris.ContainsKey(edge);
                else if (!done && d.Kind == SnowShedRules.HostRoad)
                {
                    float wear = CarWear(edge);
                    done = HazardWorldRules.Cleared(wear) || (d.UntilFrame == 0 && !m_RoadDebris.ContainsKey(edge));
                    if (!done)
                        m_Ribbons.ThinDeckSnow(edge, DeckSnowRules.ShareOf(wear, HazardWorldRules.ClearedWear, HazardWorldRules.DebrisWear));
                }
                if (!done)
                    continue;
                m_Decks.Remove(edge);
                m_Ribbons.DropDeckSnow(edge);
                Mod.Log.Info($"Hazard [bridge] the avalanche snow on the deck of edge {edge.Index}:{edge.Version} is gone ({(there ? "cleared" : "the bridge was removed")})");
            }
        }

        /// <summary>Once per load (and after Mountain hazards come back on): the decks of the saved slides that still lie. Waits for the
        /// track sweep and the terrain heights.</summary>
        private void SeedDecks(uint now)
        {
            System.Func<float2, float> h = m_Trails.HeightFunc(waitForPending: false);
            if (!m_TrackSwept || h == null)
                return;
            m_DecksSeeded = true;
            foreach (TrailSystem.Entry e in m_Trails.Trails())
            {
                if (!EntityManager.TryGetComponent(e.Entity, out SkiTrailHazard hz) || (hz.m_Flags & AvalancheRules.FlagDebris) == 0 || !AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, now) ||
                    !TryGetSlide(e.Entity, hz.m_DebrisUntilFrame, out SkiTrailSlide s) || s.Crossed || AvalancheSizeRules.DeckReachM(s.m_Size) <= 0f)
                    continue;
                float2[] path = SlidePathRules.Saved(h, s.Release, s.LengthM);
                if (path == null)
                    continue;
                var m = new TrailMemo { Path = path, Runout = SlidePathRules.Runout(path), HalfWidthM = s.HalfWidthM + AvalancheSizeRules.MarginM(s.m_Size), Slide = s };
                m.Snow = SnowOf(m);
                HazardSlideRules.CorridorBounds(m.Runout, m.HalfWidthM + 5f, out float2 lo, out float2 hi);
                var decks = new DeckReach(m);
                FindDecks(m_RoadQuery, SnowShedRules.HostRoad, m, lo, hi, decks);
                FindDecks(m_TrackQuery, SnowShedRules.HostTrack, m, lo, hi, decks);
                FindDecks(m_PathQuery, SnowShedRules.HostPath, m, lo, hi, decks);
                int found = m_DeckFinds.Count;
                LayDecks(e.Entity, s, m_Memo.TryGetValue(e.Entity, out TrailMemo known) ? known.Anchor : 1f, s.m_UntilFrame, loaded: true);
                if (found > 0)
                    Mod.Log.Info($"Hazard [bridge] the size {s.m_Size} avalanche on \"{NameOf(e.Entity)}\" still lies on {found} bridge edge(s) (after a load)");
            }
        }

        private void FindDecks(EntityQuery query, int kind, in TrailMemo m, float2 lo, float2 hi, DeckReach decks)
        {
            var samples = new float3[HazardWorldRules.EdgeSamples];
            var ground = new float[HazardWorldRules.EdgeSamples];
            var inSnow = new bool[HazardWorldRules.EdgeSamples];
            var sheds = new List<ShedBand>();
            var onGround = new List<int>(HazardWorldRules.EdgeSamples);
            using (NativeArray<Entity> edges = query.ToEntityArray(Allocator.Temp))   // perf-sync-ok: once per load, only with a saved size 4 or 5 slide that still lies
            using (NativeArray<Curve> curves = query.ToComponentDataArray<Curve>(Allocator.Temp))   // perf-sync-ok: once per load, only with a saved size 4 or 5 slide that still lies
                for (int i = 0; i < edges.Length; i++)
                {
                    onGround.Clear();
                    if (FateOf(edges[i], curves[i].m_Bezier, m, lo, hi, samples, inSnow, ground, sheds, onGround, decks, out _, out bool deckHit) != RoadEdgeFate.Debris || !deckHit)
                        continue;
                    bool lies = kind == SnowShedRules.HostRoad ? !HazardWorldRules.Cleared(CarWear(edges[i]))
                        : kind == SnowShedRules.HostTrack ? m_TrackDebris.ContainsKey(edges[i])
                        : EntityManager.TryGetComponent(edges[i], out Composition comp) && EntityManager.HasComponent<PathwayComposition>(comp.m_Edge);   // perf-sync-ok: once per load, per path deck under a saved slide
                    if (lies)
                        FindDeck(edges[i], kind, samples, inSnow, onGround);
                }
        }
    }
}
