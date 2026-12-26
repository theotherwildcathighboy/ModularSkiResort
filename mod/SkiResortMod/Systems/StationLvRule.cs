// Pure rule: where a base station takes its power (Supply: road, wire or none). The valves (PowerBridgeSystem), the icon, the ring, the
// no-power warning and the hub's lift row all read this one answer. System only.
// The icon (ElectricityParameterData.m_LowVoltageNotConnectedPrefab) is a topology check, not a power check.
// ConnectionWarningSystem (UpdateConnectionWarning, ConnectionWarningSystem.cs:2376-2401) counts the stub node as connected only
// when an edge not owned by the station ends AT that node (CheckConnectedLayers / FindEdgeConnections, :1845-1877, :2286-2310).
// It skips mid-edge connections for layers the node requires (:1878-1881), and the LV stub node requires PowerlineLow.
// The power path counts more: a wire landing on the stub's middle becomes a ConnectedNode (NetInitializeSystem.cs:2412-2454,
// GenerateEdgesSystem.cs:1805-1856) and powers the station (CreateEdgeMiddleNodeConnections, :86-99) while the icon stays.
// Rule: a wire on the stub, or a road at the lot front that carries electricity, means the station has a supply and the icon goes.

namespace SkiResortMod.Systems
{
    /// <summary>How an LV wire reaches a station's LV stub.</summary>
    public enum LvStubWire : byte { None = 0, AtNode = 1, MidStub = 2 }

    /// <summary>Where a base station takes its power. Wire = something low-voltage joins its stub (a wire, a road that touches the stub, or the feed of a mid station):
    /// the station has valves and is its own consumer. Road = no wire, and the road at its lot front carries electricity: it draws from the
    /// road as a house does. None = neither. It says where the power comes from, not whether any flows.</summary>
    public enum StationSupply : byte { None = 0, Road = 1, Wire = 2 }

    /// <summary>What PowerBridgeSystem does to one base station's valves.</summary>
    public enum ValveStep : byte { Keep = 0, Make = 1, Remove = 2 }

    /// <summary>Why the LV stub marker draws. PowerView = the LV power-line tool or the electricity infoview (every base station);
    /// Selected = one selected base station; Placing = the object tool's ghost of a base station.</summary>
    public enum LvMarkMode : byte { None = 0, PowerView = 1, Selected = 2, Placing = 3 }

    /// <summary>The look of one mark: the warning color for no supply, green with one (faint where it is done), yellow for a ghost that has no
    /// road.</summary>
    public enum LvMarkStyle : byte { None = 0, Unwired = 1, WiredFaint = 2, Wired = 3, Ghost = 4 }

    /// <summary>Why a lift without power has none (ProblemRow.detail of the hub's LiftNoPower row, bindings.ts POWER_CAUSE). Plain = a ruin:
    /// no supply would help.</summary>
    /// LowerLift = the upper base of a mid station, fed by the lower lift.
    public enum LiftPowerCause : byte { Plain = 0, RoadDead = 1, WireDead = 2, NoSupply = 3, LowerLift = 4 }

    public static class StationLvRule
    {
        /// <summary><paramref name="lvEdgesAtStubNodes"/> = LV edges not owned by the station ending at an LV stub node.
        /// <paramref name="lvNodesOnStub"/> = LV nodes not owned by the station in the LV stub edge's ConnectedNode buffer.</summary>
        public static LvStubWire Classify(int lvEdgesAtStubNodes, int lvNodesOnStub)
        {
            return lvEdgesAtStubNodes > 0 ? LvStubWire.AtNode : lvNodesOnStub > 0 ? LvStubWire.MidStub : LvStubWire.None;
        }

        /// <summary>The supply of one base station. A wire wins over the road: with valves the game bills the station itself and leaves it out of
        /// the road's demand. <paramref name="roadCarries"/> = its road edge (Building.m_RoadEdge) is in the electricity graph.</summary>
        public static StationSupply Supply(LvStubWire wire, bool roadCarries) =>
            wire != LvStubWire.None ? StationSupply.Wire : roadCarries ? StationSupply.Road : StationSupply.None;

        /// <summary>What the hub names for a lift that reads NoPower. <paramref name="stubRoad"/> = its stub is joined to a road, not to a
        /// wire. <paramref name="fed"/> = the lower lift of its mid station feeds it: that lift has no power either.</summary>
        public static LiftPowerCause Cause(bool ruin, StationSupply supply, bool stubRoad = false, bool fed = false) =>
            ruin ? LiftPowerCause.Plain : fed ? LiftPowerCause.LowerLift : supply == StationSupply.Road || (supply == StationSupply.Wire && stubRoad) ? LiftPowerCause.RoadDead
            : supply == StationSupply.Wire ? LiftPowerCause.WireDead : LiftPowerCause.NoSupply;

        /// <summary>The valves follow the wire. With a valve the game takes the station out of its road's demand
        /// (ElectricityRoadConnectionGraphSystem.cs, HasConsumersWithoutBuildingSinkConnection), so a station without a wire must have none.
        /// A ruin keeps what it has. <paramref name="connected"/> = it has an ElectricityBuildingConnection.</summary>
        public static ValveStep Valves(StationSupply supply, bool ruin, bool allValves, bool anyValve, bool connected)
        {
            if (ruin)
                return ValveStep.Keep;
            if (supply == StationSupply.Wire)
                return allValves ? ValveStep.Keep : ValveStep.Make;
            return anyValve || connected ? ValveStep.Remove : ValveStep.Keep;
        }

        /// <summary>The vanilla "low voltage not connected" icon on the station is removed when the station has a supply.</summary>
        public static bool ClearsVanillaIcon(bool hasLvIcon, StationSupply supply)
        {
            return hasLvIcon && supply != StationSupply.None;
        }

        /// <summary>The vanilla LV icons a station keeps. A supplied one keeps none (ClearsVanillaIcon). One without keeps ONE: vanilla
        /// puts one icon per unconnected LV target, and a station with two targets showed two identical icons stacked over the lift.</summary>
        public static int IconsKept(int lvIcons, StationSupply supply) =>
            lvIcons <= 0 || ClearsVanillaIcon(true, supply) ? 0 : 1;

        /// <summary>The marker's look for one stub. A ghost turns green at a road that will power it. No supply is always loud. A supply is faint
        /// in the power view (nothing to do there) and full when the player selected that station.</summary>
        public static LvMarkStyle MarkStyle(LvMarkMode mode, StationSupply supply)
        {
            switch (mode)
            {
                case LvMarkMode.Placing: return supply == StationSupply.None ? LvMarkStyle.Ghost : LvMarkStyle.Wired;
                case LvMarkMode.PowerView: return supply == StationSupply.None ? LvMarkStyle.Unwired : LvMarkStyle.WiredFaint;
                case LvMarkMode.Selected: return supply == StationSupply.None ? LvMarkStyle.Unwired : LvMarkStyle.Wired;
                default: return LvMarkStyle.None;
            }
        }

        /// <summary>The mode for this frame, by priority: placing a base station, then the power view, then a selected base station.
        /// Off when the lift building aids are off.</summary>
        public static LvMarkMode Decide(bool aidsOn, bool placingBase, bool lvToolOrPowerView, bool baseSelected)
        {
            if (!aidsOn)
                return LvMarkMode.None;
            if (placingBase)
                return LvMarkMode.Placing;
            if (lvToolOrPowerView)
                return LvMarkMode.PowerView;
            return baseSelected ? LvMarkMode.Selected : LvMarkMode.None;
        }

        /// <summary>Ring diameter at the stub midpoint (m). The stub is 3 m, so the ring encloses it with room for the wire end.</summary>
        public const float MarkDiameterM = 9f;
        /// <summary>Camera zoom (m) up to which the mark keeps its size; farther out it grows with the zoom, up to MarkMaxScale.</summary>
        public const float MarkRefZoomM = 400f;
        public const float MarkMaxScale = 6f;

        /// <summary>The size factor of the mark at camera <paramref name="zoom"/> (m). 1 near, linear past MarkRefZoomM, capped. A zoom of
        /// 0 or less (no camera controller) or NaN draws at 1.</summary>
        public static float MarkScale(float zoom)
        {
            if (!(zoom > MarkRefZoomM))
                return 1f;
            float k = zoom / MarkRefZoomM;
            return k < MarkMaxScale ? k : MarkMaxScale;
        }

        /// <summary>Log / DUMP words.</summary>
        public static string Describe(StationSupply supply)
        {
            switch (supply)
            {
                case StationSupply.Wire: return "powered through its stub, by a wire, a road that touches it or the lower lift";
                case StationSupply.Road: return "powered by the road at its lot front";
                default: return "no wire, and no road that carries electricity";
            }
        }

        /// <summary>Log / DUMP words.</summary>
        public static string Describe(LvStubWire wire)
        {
            switch (wire)
            {
                case LvStubWire.AtNode: return "LV wire at the stub node";
                case LvStubWire.MidStub: return "LV wire on the stub's middle (local connection; the vanilla warning does not count it)";
                default: return "no LV wire on the stub";
            }
        }
    }
}
