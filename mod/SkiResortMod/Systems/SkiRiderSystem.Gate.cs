// SkiRiderSystem.Gate: the load gate. Riders are seen in line before they ride: a ready line rider stands in its corral slot
// for SkiLiftDayRules.LineStandFrames, then the head of the line (as many as the next carrier seats) skates up to the gate beside the
// load point (SkiLiftDayRules.GateSpot, ShuffleMps; a per-frame lerp of its Relative), and only a rider at the gate boards, and only a
// carrier at the load point (SkiLiftDayRules.AtLoadPoint) takes riders. Lines form when riders come faster than the lift loads. A
// tram (Shuttle) keeps its hall boarding: its riders board once they stood LineStandFrames. A rider that never reached the gate boards
// after LineFallbackFrames (counted: a stuck layout never stops a lift).
// Memory only: a load lays every line out again (LaidOutAt 0), no shuffle survives it.
// Log discipline: counters only (gate moves, fallback boardings), in the hourly "Riders [day]" line.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Objects;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private sealed class Shuffle
        {
            public Rider Rider;
            public Entity Anchor;
            public float3 From, To;
            public uint Start, End;
            public float DeckHalfM;   // the load deck it climbs onto (StationDeckRules); 0 = the terrain all the way
        }

        private readonly List<Shuffle> m_Shuffles = new List<Shuffle>();
        private int m_GateMoves, m_GateFallbacks, m_LoadPointMisses;
        private readonly Dictionary<Entity, uint> m_LoadPointSeen = new Dictionary<Entity, uint>();   // base -> the last frame a carrier stood at its load point

        /// <summary>The gate's places at this base: the seats of its lift's carrier, 0 for a tram (its riders board in the hall) or an
        /// unknown lift.</summary>
        private int GateSeatsAt(Entity baseStation)
        {
            if (!m_BaseLoop.TryGetValue(baseStation, out int l) || l < 0 || l >= m_Loops.Count || m_Loops[l].Shuttle)
                return 0;
            return SeatsOf(m_Loops[l]);
        }

        /// <summary>Whether a line rider may board at this loop now: at the gate (a chair or gondola), stood long enough (a tram), or the
        /// fallback.</summary>
        private bool LineMayBoard(Rider r, bool shuttle, uint now)
        {
            uint gateAt = GateAtOf(r, shuttle);
            return SkiLiftDayRules.MayBoardFromLine(gateAt, r.ReadyAt, now);
        }

        /// <summary>The frame a line rider stands at the gate (0 = not there): its skate's end, or for a tram its stand's end.</summary>
        private static uint GateAtOf(Rider r, bool shuttle) =>
            shuttle ? (r.LaidOutAt != 0u ? r.LaidOutAt + SkiLiftDayRules.LineStandFrames : 0u) : r.GateAt;

        /// <summary>Counts a boarding line rider that never reached the gate (the fallback). Call before the hand clears its marks.</summary>
        private void NoteGateBoarding(Rider r, bool shuttle, uint now)
        {
            if (r.State != CustodyState.Line || r.Patrol)
                return;
            uint gateAt = GateAtOf(r, shuttle);
            if (gateAt == 0u || !SkiLiftDayRules.AtOrAfter(now, gateAt))
                m_GateFallbacks++;
        }

        /// <summary>A line rider leaves the line layout (boarded, hidden, handed elsewhere): its stand and gate marks clear.</summary>
        private static void ClearGate(Rider r)
        {
            r.LaidOutAt = 0u;
            r.GateAt = 0u;
            r.GatePlace = -1;
        }

        /// <summary>Whether the carrier at <paramref name="position"/> stands at the load point of <paramref name="loop"/> (the line
        /// anchor's frame: LinePose, +z the travel; SkiLiftDayRules.AtLoadPoint). A loop with no known load point: true (the station radius
        /// decides alone). A carrier there marks the load point seen (LoadPointLost).</summary>
        private bool AtLoadPoint(in RideLoop loop, float3 position, uint now)
        {
            if (!loop.LoadKnown)
                return true;
            if (!SkiLiftDayRules.AtLoadPoint(LoadLocal(loop.LoadPoint, loop.LoadDir, position)))
                return false;
            m_LoadPointSeen[loop.Base] = now;
            return true;
        }

        /// <summary>A position in a load point's frame: LinePose's without its terrain sample (only xz counts here).</summary>
        private static float2 LoadLocal(float3 point, float3 travel, float3 position)
        {
            float3 dir = math.normalizesafe(new float3(travel.x, 0f, travel.z), new float3(0f, 0f, 1f));
            float3 d = position - point;
            return new float2(d.x * dir.z - d.z * dir.x, d.x * dir.x + d.z * dir.z);   // (right, forward) of a LookRotation(dir, up)
        }

        /// <summary>No carrier stood at the lift's load point for LineFallbackFrames (its carriers run elsewhere: a path the load point does
        /// not match): the station radius boards again (Proximity counts those passes), so a lift never stops loading on a geometry miss.</summary>
        private bool LoadPointLost(in RideLoop loop, uint now) => LoadPointLost(loop.Base, now);

        /// <summary>LoadPointLost of the load point at this station (a base, or a gondola's top).</summary>
        private bool LoadPointLost(Entity station, uint now)
        {
            if (!m_LoadPointSeen.TryGetValue(station, out uint seen))
            {
                m_LoadPointSeen[station] = now;   // the watch starts
                return false;
            }
            return SkiLiftDayRules.AtOrAfter(now, seen + SkiLiftDayRules.LineFallbackFrames);
        }

        /// <summary>A held lift (stopped or closed) pauses the load point watch: its carriers do not pass the load point.</summary>
        private void PauseLoadPointWatch(Entity baseStation, uint now) => m_LoadPointSeen[baseStation] = now;

        /// <summary>Starts rider r's skate from where it stands to gate place <paramref name="place"/> (LayOutLine). The gate stands on the
        /// load deck of <paramref name="deckId"/>'s base (StationDeckRules), not on the terrain under it; null = no deck there.</summary>
        private void StartShuffle(Rider r, Anchor a, Transform pose, int place, int seats, string deckId, float stationY, uint now, ref Game.Simulation.TerrainHeightData heights)
        {
            EntityManager em = EntityManager;
            float2 g = SkiLiftDayRules.GateSpot(place, seats);
            float3 to = new float3(g.x, 0f, g.y);
            if (heights.isCreated)
            {
                float3 world = pose.m_Position + math.mul(pose.m_Rotation, to);
                to.y = StationDeckRules.GateY(deckId, stationY, Game.Simulation.TerrainUtils.SampleHeight(ref heights, world)) - pose.m_Position.y;
            }
            float3 from = em.TryGetComponent(r.Body, out Relative rel) ? rel.m_Position : to;
            r.GateAt = now + SkiLiftDayRules.ShuffleFrames(math.distance(from.xz, to.xz));
            r.GatePlace = place;
            m_Shuffles.Add(new Shuffle { Rider = r, Anchor = a.Entity, From = from, To = to, Start = now, End = r.GateAt, DeckHalfM = StationDeckRules.LoadHalfM(deckId) });
            m_GateMoves++;
        }

        /// <summary>Every frame: the skating riders' Relative along their way to the gate (facing the lift, +z). A rider that left the
        /// anchor, boarded or was laid out again drops out.</summary>
        private void ShuffleStep()
        {
            EntityManager em = EntityManager;
            uint now = m_Simulation.frameIndex;
            for (int i = m_Shuffles.Count - 1; i >= 0; i--)
            {
                try
                {
                    Shuffle s = m_Shuffles[i];
                    Rider r = s.Rider;
                    if (r.Vehicle != s.Anchor || r.GateAt != s.End || !RiderLive(r))
                    {
                        m_Shuffles.RemoveAt(i);
                        continue;
                    }
                    float span = math.max(1f, (float)(s.End - s.Start));
                    float t = math.saturate((int)(now - s.Start) / span);
                    float3 at = math.lerp(s.From, s.To, t);
                    if (s.DeckHalfM > 0f)
                        at.y = math.lerp(s.From.y, s.To.y, StationDeckRules.Climb(at.x, s.DeckHalfM));
                    Place(em, r.Body, new Relative { m_Position = at, m_Rotation = quaternion.identity, m_BoneIndex = new int3(0, -1, -1) });
                    if (t >= 1f)
                        m_Shuffles.RemoveAt(i);
                }
                catch (Exception e)
                {
                    if (!PutOut(m_Shuffles[i].Rider.Body, "load gate", e))
                        throw;
                }
            }
        }

        /// <summary>The line pass: a line whose next rider finished its stand is laid out again (it moves up to the gate).</summary>
        private void DueRelays(uint now)
        {
            foreach (KeyValuePair<Entity, Anchor> kv in m_LineAnchors)
                if (kv.Value.RelayAt != 0u && SkiLiftDayRules.AtOrAfter(now, kv.Value.RelayAt))
                {
                    kv.Value.RelayAt = 0u;
                    m_DirtyLines.Add(kv.Key);
                }
        }
    }
}
