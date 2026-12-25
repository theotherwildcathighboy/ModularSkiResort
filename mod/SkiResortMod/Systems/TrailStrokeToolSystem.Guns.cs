// TrailStrokeToolSystem, the snow guns of a new trail: the player's own switch, else the ski area's pump house (TrailRules.NewFlags).
// The ski area is the one the trail will belong to (TrailSystem.TryMiddle, the nearest Welcome Sign within the tether). With several pending
// strokes every one of them must lie in an area with a pump house: guns that would stand still are never charged by themselves.
// Every reader (the dock's check, the fee, the Create) takes NewFlags, so what the player sees is what is built.

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private const int GunsEveryFrames = 5;

        private SkiOperationsSystem m_Operations;
        private readonly List<float2> m_PieceMids = new List<float2>();
        private int m_PieceMidsRevision = -1, m_GunsFrame = int.MinValue;
        private bool m_GunsHere, m_TrackGunsHere;

        /// <summary>The dock's Snowmaking check as the player set it, for trails and for cat tracks; null = not touched. Kept across loads.</summary>
        internal bool? GunsChoice, TrackGunsChoice;

        /// <summary>The ski area asked while no stroke waits and the cursor was not on the ground yet: the one the hub shows.</summary>
        internal Entity GunsArea = Entity.Null;

        /// <summary>A new trail / a new cat track gets snow guns now: what the dock's check shows.</summary>
        internal bool GunsOn => GunsChoice ?? m_GunsHere;
        internal bool TrackGunsOn => TrackGunsChoice ?? m_TrackGunsHere;

        /// <summary>The tool opens: the pump houses are read again (one may be new while the game is paused) and the switch is worked out at once.</summary>
        private void GunsOpened()
        {
            if (m_Operations == null)
                m_Operations = World.GetExistingSystemManaged<SkiOperationsSystem>();
            m_Operations?.RereadUnits();
            m_GunsFrame = int.MinValue;
            m_PieceMidsRevision = -1;
        }

        /// <summary>The switch for where the trail lies now. A change makes the readouts stale (LiveStale, UpdatePendingReadout).</summary>
        private void UpdateGuns()
        {
            if (m_Operations == null || AreaMode || ParkMode || ParkPicking || (m_GunsFrame != int.MinValue && m_Frame - m_GunsFrame < GunsEveryFrames))
                return;
            m_GunsFrame = m_Frame;
            bool guns = true, tracks = true, asked = false;
            if (HasPending)
            {
                if (m_PieceMidsRevision != m_Pending.Revision)
                {
                    m_PieceMidsRevision = m_Pending.Revision;
                    m_PieceMids.Clear();
                    foreach (TrailShape piece in m_Pending.Pieces)
                        if (TrailSystem.TryMiddle(piece, out float2 mid))
                            m_PieceMids.Add(mid);
                }
                foreach (float2 mid in m_PieceMids)
                    AskArea(AreaAt(mid), ref guns, ref tracks, ref asked);
            }
            if (Current != null)
                AskArea(AreaAt(Current.Mid), ref guns, ref tracks, ref asked);
            if (!asked)
            {
                if (m_HasCursor)
                    GunsArea = AreaAt(m_Cursor);
                AskArea(GunsArea, ref guns, ref tracks, ref asked);
            }
            m_GunsHere = guns;
            m_TrackGunsHere = tracks;
        }

        private Entity AreaAt(float2 at) =>
            m_Ownership.TryNearestGateEntity(at, out Entity gate, out float d) && d <= SkiRunOwnershipSystem.TetherMeters ? gate : Entity.Null;

        /// <summary>A cat track's guns cost nothing to build, so in the season an older city has without pump houses (its guns run without one)
        /// a new track keeps getting them.</summary>
        private void AskArea(Entity area, ref bool guns, ref bool tracks, ref bool asked)
        {
            bool house = m_Operations.HasPumpHouse(area);
            guns &= house;
            tracks &= house || !m_Operations.InForceFor(area);
            asked = true;
        }
    }
}
