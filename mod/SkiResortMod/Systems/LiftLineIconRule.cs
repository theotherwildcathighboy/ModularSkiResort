// Pure rules behind the lift's notification icons (LiftLineIconSystem, LiftPowerCueSystem). System only. Tests: tests/LiftBatch LI-1..LI-4, LI-9..LI-12.
// Lifts are built on the power-line net class, so vanilla treats them as high-voltage lines and their stations as transformers. The rule: a
// lift shows no vanilla electricity icon except two on its base station, never both. No supply (no wire on the low-voltage stub and no road
// that carries electricity, StationLvRule.Supply): "low voltage not connected". A supply, and the lift stands for lack of power: the game's
// own "no electricity" or "bottleneck" warning (NoPowerCue). A base without a supply hides those two: they repeat the low-voltage icon. The top station shows
// none: its power comes through the lift line, so the line icon is its only cue. The vanilla "high voltage not connected" icon becomes our
// own "needs a lift line" icon on the same attach points:
//  - a station: its lift stub nodes (the SkiLiftMarker sub-net, the nodes ConnectionWarningSystem targets, ConnectionWarningSystem.cs:
//    2355-2401) with no lift edge from outside the station.
//  - a loose lift end: a lift node outside any station with exactly one lift edge (vanilla's own "connected once" test on the node,
//    UpdateNodeConnectionWarnings :1974-2010. A tower node has two).
// Which vanilla icon is stripped where: Strips (the icon prefabs are ElectricityParameterData's fields, ElectricityParameterData.cs:14-32).

namespace SkiResortMod.Systems
{
    /// <summary>The vanilla electricity notification icons, by their ElectricityParameterData field.</summary>
    public enum VanillaPowerIcon : byte
    {
        Other = 0,
        HighVoltageNotConnected = 1,   // ConnectionWarningSystem.cs:2367
        LowVoltageNotConnected = 2,    // ConnectionWarningSystem.cs:2366
        NoElectricity = 3,             // DispatchElectricitySystem.cs:141 (a consumer short of power)
        BuildingBottleneck = 4,        // DispatchElectricitySystem.cs:142 (a consumer behind a bottleneck)
        Transformer = 5,               // ElectricityStatusSystem.cs:132 (a building with ElectricityBuildingConnection)
        NotEnoughProduction = 6,       // ElectricityStatusSystem.cs:133
        Bottleneck = 7,                // ElectricityStatusSystem.cs:66 (a net) and :134 (a building)
    }

    /// <summary>What carries the icon.</summary>
    public enum LiftIconOwner : byte { BaseStation = 0, TopStation = 1, LiftNode = 2, LiftEdge = 3 }

    /// <summary>What the "needs a lift line" icon must do on one owner.</summary>
    public enum LineIconAction : byte { None = 0, Show = 1, Clear = 2 }

    public static class LiftLineIconRule
    {
        /// <summary>A station needs a lift line while none of its lift stub nodes has a lift edge from outside the station.
        /// <paramref name="stubNodes"/> = the station's lift stub nodes. <paramref name="liftEdgesAtStubs"/> = lift edges not owned by the station
        /// ending at them. A station without stub nodes (none found) never shows the icon.</summary>
        public static bool StationNeedsLine(int stubNodes, int liftEdgesAtStubs)
        {
            return stubNodes > 0 && liftEdgesAtStubs <= 0;
        }

        /// <summary>A lift node outside any station needs a line when exactly one lift edge reaches it (a cut section's end, a lift
        /// whose station was removed). Two or more: a tower between spans. Zero: a node about to go (no edge left).</summary>
        public static bool LooseEndNeedsLine(int liftEdgesAtNode)
        {
            return liftEdgesAtNode == 1;
        }

        /// <summary>Our icon on a net node that is no longer a loose-end candidate. A station placed on a line's loose end takes over the node:
        /// the entity stays, its prefab becomes the stub's and its owner the station. From then on only the station is judged, so the node's
        /// own icon must go. <paramref name="linePrefab"/> = the node's prefab is a lift line. <paramref name="owned"/> = the node has an
        /// owner.</summary>
        public static bool StaleOnNode(bool linePrefab, bool owned, bool hasIcon)
        {
            return hasIcon && (owned || !linePrefab);
        }

        /// <summary>The command for one owner from its rule state and the icon it carries.</summary>
        public static LineIconAction Decide(bool needsLine, bool hasIcon)
        {
            if (needsLine)
                return hasIcon ? LineIconAction.None : LineIconAction.Show;
            return hasIcon ? LineIconAction.Clear : LineIconAction.None;
        }

        /// <summary>What NoPowerCue knows of one lift at one pass (LiftPowerCueSystem, every 128 sim frames).</summary>
        public struct PowerCueInput
        {
            public bool Complete;       // census State == Complete: base, line and top stand
            public bool Destroyed;      // the base or the top station is a ruin: power is no fix (it has the ruin's own icon)
            public LiftPower Power;     // LiftCensusSystem.ReadLiftPower: the value the hub's lift status shows
            public byte Flags;          // ElectricityConsumerFlags of the base station
            public StationSupply Supply;   // its wire, its road or none
            public bool Held;           // closed by the player at either station, or closed with its ski area (LiftCharge.Closed: the
                                        // off-season, no open trail), or that state is not known yet after a load
        }

        /// <summary>One base station's memory between passes. Default = a station first seen while the city runs.</summary>
        public struct PowerCueState
        {
            public bool Settled;        // the supply had time to bring power
            public byte Passes;         // passes in a row with a supply and the game's warning, while not settled
            public VanillaPowerIcon Last;
        }

        /// <summary>Passes a fresh supply gets before its lift counts as short of power. The game raises its warning while the station has
        /// none yet, and the warning ends only when a flow cycle and a dispatch have run (128 frames each). The fifth pass is at least 512 sim
        /// frames after the wire or the road (8.5 s at 1x).</summary>
        public const byte FreshSupplyPasses = 5;

        /// <summary>The game's power warning that a base station shows: NoElectricity, BuildingBottleneck or Other (none). It shows only while
        /// all of these hold: the lift is complete and no ruin, the station has a supply, the lift reads NoPower (it stands, as the hub
        /// says), nobody holds it closed, and a fresh supply had its FreshSupplyPasses. Out of the lift hours it stays: the lift will not start in
        /// the morning. Bottleneck = the power is there, but the wire or road to the station cannot carry it. While the flicker guard still holds the lift
        /// with no warning on, the last icon stays. <paramref name="atLoad"/> = the first pass after a load: a saved supply is not fresh.</summary>
        public static VanillaPowerIcon NoPowerCue(in PowerCueInput i, ref PowerCueState s, bool atLoad)
        {
            bool warned = (i.Flags & (LiftServedRule.FlagNoElectricityWarning | LiftServedRule.FlagBottleneckWarning)) != 0;
            if (i.Supply == StationSupply.None)
            {
                s = default;
                return VanillaPowerIcon.Other;
            }
            if (atLoad || i.Power == LiftPower.Powered)
                s.Settled = true;
            else if (!s.Settled)
            {
                s.Passes = warned ? (byte)(s.Passes + 1) : (byte)0;
                s.Settled = s.Passes >= FreshSupplyPasses;
            }
            if (!i.Complete || i.Destroyed || i.Held || i.Power != LiftPower.NoPower || !s.Settled)
            {
                s.Last = VanillaPowerIcon.Other;
                return VanillaPowerIcon.Other;
            }
            if ((i.Flags & LiftServedRule.FlagNoElectricityWarning) != 0)
                s.Last = VanillaPowerIcon.NoElectricity;
            else if (warned)
                s.Last = VanillaPowerIcon.BuildingBottleneck;
            else if (s.Last == VanillaPowerIcon.Other)
                s.Last = VanillaPowerIcon.NoElectricity;
            return s.Last;
        }

        /// <summary>True when the vanilla icon is removed from that owner. Kept: the base station's low-voltage icon, and Other (not an
        /// electricity cue). Removed: every high-voltage cue, the transformer-building cues a station carries only because it is built
        /// as a transformer, and both stations' consumer warnings (no electricity, building bottleneck). The base station's shown warning
        /// (<paramref name="shown"/> = NoPowerCue) stays. Lift nodes and edges never carry the station-only cues, so those stay false there.</summary>
        public static bool Strips(LiftIconOwner owner, VanillaPowerIcon icon, VanillaPowerIcon shown = VanillaPowerIcon.Other)
        {
            if (owner == LiftIconOwner.BaseStation && icon == shown && (icon == VanillaPowerIcon.NoElectricity || icon == VanillaPowerIcon.BuildingBottleneck))
                return false;
            bool station = owner == LiftIconOwner.BaseStation || owner == LiftIconOwner.TopStation;
            switch (icon)
            {
                case VanillaPowerIcon.HighVoltageNotConnected:
                case VanillaPowerIcon.Bottleneck:
                    return true;
                case VanillaPowerIcon.Transformer:
                case VanillaPowerIcon.NotEnoughProduction:
                case VanillaPowerIcon.NoElectricity:
                case VanillaPowerIcon.BuildingBottleneck:
                    return station;
                default:
                    return false;
            }
        }

        /// <summary>Log / DUMP words.</summary>
        public static string Describe(LineIconAction action)
        {
            switch (action)
            {
                case LineIconAction.Show: return "show";
                case LineIconAction.Clear: return "clear";
                default: return "none";
            }
        }
    }
}
