// TrailStrokeToolSystem, the snow guns of a new trail: the player's own switch, else the pump house of the ski area the trail will belong to
// (TrailSystem.TryMiddle, the nearest Welcome Sign within the tether). With several pending strokes each one has its own answer.
// The dock's check, the fee, its label and Create all read PieceFlags, so what the player sees is what is built.
// New cat tracks have a check of their own, on from the start: their guns cost nothing to build.
// Engine notes: EngineNotes/TrailStrokeToolSystem.md, "New trails and snow guns"

using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private const int GunsEveryFrames = 5;

        private struct GunsPiece
        {
            public Entity Area;
            public bool House;
            public float AreaM2;
        }

        private SkiOperationsSystem m_Operations;
        private readonly List<GunsPiece> m_GunsPieces = new List<GunsPiece>();
        private int m_GunsRevision = -1, m_GunsFrame = int.MinValue, m_GunsTrails = -1;
        private bool m_StrokeHouse;
        private Func<int, int> m_PieceFlagsFn;

        /// <summary>The dock's Snowmaking check as the player set it; null = not touched since the load.</summary>
        internal bool? GunsChoice;

        /// <summary>New cat tracks get snowmaking (the dock's check in Cat track mode; the hub sets it).</summary>
        internal bool CatGuns = true;

        /// <summary>The ski area asked while no stroke waits and the cursor was not on the ground yet: the one the hub shows.</summary>
        internal Entity GunsArea = Entity.Null;

        /// <summary>What the dock's check shows: some new trail gets snow guns.</summary>
        internal bool GunsOn { get; private set; }

        /// <summary>How many of the pending trails get them.</summary>
        internal int GunsPieces { get; private set; }

        /// <summary>What the pump house of the drawn trails' ski area can feed; its GunsHa counts the pending trails too. False: no pump house, or the
        /// trails lie in two areas.</summary>
        internal bool GunsFeedKnown { get; private set; }
        internal SkiOperationsSystem.PumpFeed GunsFeed { get; private set; }

        /// <summary>The flags the stroke being drawn builds with, and those of a pending piece.</summary>
        internal int StrokeFlags => FlagsWith(GunsChoice ?? m_StrokeHouse);
        private int PieceFlags(int i) => FlagsWith(GunsChoice ?? (i < m_GunsPieces.Count && m_GunsPieces[i].House));
        private Func<int, int> PieceFlagsFn => m_PieceFlagsFn ?? (m_PieceFlagsFn = PieceFlags);

        private int FlagsWith(bool guns) => TrailRules.NewFlags(BuildKind, BuildFlags, CatTrackMode ? CatGuns : guns);

        /// <summary>The tool opens: the pump houses are read again (one may be new while the game is paused) and the switch is worked out at once.</summary>
        private void GunsOpened()
        {
            if (m_Operations == null)
                m_Operations = World.GetExistingSystemManaged<SkiOperationsSystem>();
            m_GunsTrails = -1;   // read again at the next update
            m_GunsFrame = int.MinValue;
        }

        /// <summary>A load: the player's switches of the last city do not count in this one.</summary>
        private void GunsReset()
        {
            GunsChoice = null;
            CatGuns = true;
            GunsArea = Entity.Null;
            GunsOn = GunsFeedKnown = m_StrokeHouse = false;
            GunsPieces = 0;
            m_GunsPieces.Clear();
            m_GunsRevision = -1;
        }

        /// <summary>The answers for where the trails lie now: every GunsEveryFrames, and at once when a pending piece changed. A change makes the
        /// readouts stale (LiveStale, UpdatePendingReadout).</summary>
        private void UpdateGuns()
        {
            bool moved = m_GunsRevision != m_Pending.Revision;
            if (m_Operations == null || AreaMode || ParkMode || ParkPicking || (!moved && m_GunsFrame != int.MinValue && m_Frame - m_GunsFrame < GunsEveryFrames))
                return;
            m_GunsFrame = m_Frame;
            if (m_GunsTrails != m_Trails.Version)
            {
                m_GunsTrails = m_Trails.Version;
                m_Operations.RereadUnits();
            }
            if (moved)
            {
                m_GunsRevision = m_Pending.Revision;
                m_GunsPieces.Clear();
                foreach (TrailShape piece in m_Pending.Pieces)
                    m_GunsPieces.Add(new GunsPiece { Area = TrailSystem.TryMiddle(piece, out float2 mid) ? AreaAt(mid) : Entity.Null, AreaM2 = TrailRules.AreaM2(piece) });
            }
            Entity area = Entity.Null;
            bool one = true, any = false;
            float drawnM2 = 0f;
            int with = 0;
            for (int i = 0; i < m_GunsPieces.Count; i++)
            {
                GunsPiece p = m_GunsPieces[i];
                p.House = m_Operations.HasPumpHouse(p.Area);
                m_GunsPieces[i] = p;
                any |= p.House;
                one &= i == 0 || p.Area == area;
                area = p.Area;
                drawnM2 += p.AreaM2;
                if (GunsChoice ?? p.House)
                    with++;
            }
            bool drawing = Current != null, drawn = m_GunsPieces.Count > 0 || drawing;
            if (!drawing && m_HasCursor)
                GunsArea = AreaAt(m_Cursor);
            Entity stroke = drawing ? AreaAt(Current.Mid) : GunsArea;
            m_StrokeHouse = m_Operations.HasPumpHouse(stroke);
            if (drawing)
            {
                any |= m_StrokeHouse;
                one &= m_GunsPieces.Count == 0 || stroke == area;
                area = stroke;
            }
            GunsPieces = with;
            GunsOn = GunsChoice ?? (drawn ? any : m_StrokeHouse);
            SkiOperationsSystem.PumpFeed feed = default;
            GunsFeedKnown = !CatTrackMode && one && m_Operations.TryPumpFeed(drawn ? area : stroke, out feed);
            feed.GunsHa += drawnM2 / 10000f;
            GunsFeed = feed;
        }

        private Entity AreaAt(float2 at) =>
            m_Ownership.TryNearestGateEntity(at, out Entity gate, out float d) && d <= SkiRunOwnershipSystem.TetherMeters ? gate : Entity.Null;
    }
}
