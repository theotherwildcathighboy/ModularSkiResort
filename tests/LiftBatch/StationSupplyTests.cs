// Tests for where a base station takes its power (StationLvRule.Supply, Valves, Cause). Where-tags `station-supply/...`, SU-1..SU-6. Pinned:
// - the supply and the valve tables
// - every change of a base station's supply, replayed on a small model of the game's electricity graph (decompile 1.7.0f1): wire to
//   road, road to wire, road removed, road without power, station moved, an old save with a wire, an old save at a road without one
// - the two repairs the system makes (the road's demand counted again, the new consumer edge filled) are needed: without them the model
//   shows a lift without power
// - the icon, the ring, the no-power warning and the hub's cause agree on the same supply
// - every base station prefab can run like a house: a consumer and a transformer with one low-voltage stub, no upgrade, no optional power

using System;
using System.Collections.Generic;
using System.Text.Json;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class StationSupplyTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Su1Tables();
            foreach (StationDef st in SkiCatalog.Stations)
            {
                if (st.Role == StationRole.Base)
                    Su2Changes(st.Prefab, Su6Prefab(st.Prefab));
            }
            Su3RepairsNeeded();
            Su4OneAnswer();
            Su5Ruin();
            s_Check = null;
        }

        private static bool Check(bool ok, string where, string what) => s_Check(ok, where, what);

        private static void Eq<T>(T expected, T actual, string where, string what)
        {
            s_Check(EqualityComparer<T>.Default.Equals(expected, actual), where, what + ": expected " + expected + ", got " + actual);
        }

        private sealed class Road { public bool Carries = true, Powered = true; public int Sink; public bool HasSink; }

        /// <summary>One base station in the game's graph, one frame at a time. Vanilla parts: ElectricityBuildingGraphSystem (a tagged building
        /// with a valve gets a connection whose consumer edge has capacity 0, one without a valve loses its connection),
        /// ElectricityRoadConnectionGraphSystem (a road edge in the queue counts its consumers without a connection),
        /// AdjustElectricityConsumptionSystem (writes the capacity only when the demand changes), DispatchElectricitySystem. Our part:
        /// PowerBridgeSystem.Step and FillConsumers.</summary>
        private sealed class Model
        {
            public int Wanted;
            public LvStubWire Wire;
            public bool WirePowered = true, Ruin, Tagged;
            public Road At;
            public int Valves;              // of the station's 4 stub nodes
            public bool Connected;
            public int Capacity;            // the consumer edge
            public bool NoRecount, NoFill;  // the negative controls
            private bool m_Fill;
            private readonly HashSet<Road> m_Queue = new HashSet<Road>();

            public StationSupply Supply => StationLvRule.Supply(Wire, At != null && At.Carries);

            /// <summary>RoadConnectionSystem: the station's road changed, both edges are counted again.</summary>
            public void Move(Road to)
            {
                if (At != null)
                    m_Queue.Add(At);
                At = to;
                if (to != null)
                    m_Queue.Add(to);
            }

            public void Demand(int wanted)
            {
                if (wanted == Wanted)
                    return;
                Wanted = wanted;
                if (At != null)
                    m_Queue.Add(At);
                if (Connected)
                    Capacity = wanted;
            }

            public ValveStep Frame()
            {
                if (m_Fill && Connected && !NoFill)
                    Capacity = Wanted;
                m_Fill = false;
                ValveStep step = StationLvRule.Valves(Supply, Ruin, Valves == 4, Valves > 0, Connected);
                if (step == ValveStep.Make)
                {
                    Valves = 4;
                    Tagged = m_Fill = true;
                }
                else if (step == ValveStep.Remove)
                {
                    Valves = 0;
                    Tagged = true;
                    if (At != null && At.Carries && !NoRecount)
                        m_Queue.Add(At);
                }
                if (Tagged && Valves > 0)
                {
                    if (!Connected)
                        Capacity = 0;
                    Connected = true;
                    if (At != null && At.Carries)
                        m_Queue.Add(At);
                }
                else if (Tagged)
                {
                    Connected = false;
                }
                Tagged = false;
                foreach (Road road in m_Queue)
                {
                    road.HasSink = road.Carries && road == At && !Connected;
                    road.Sink = road.HasSink ? Wanted : 0;
                }
                m_Queue.Clear();
                return step;
            }

            public int Fulfilled =>
                Connected ? (Wire != LvStubWire.None && WirePowered ? Math.Min(Capacity, Wanted) : 0)
                : At != null && At.Carries && At.HasSink && At.Powered ? Math.Min(At.Sink, Wanted) : 0;

            public void Settle(int frames = 3)
            {
                for (int i = 0; i < frames; i++)
                    Frame();
            }
        }

        private static void Su1Tables()
        {
            const string w = "station-supply/SU-1";
            Eq(StationSupply.None, StationLvRule.Supply(LvStubWire.None, false), w, "no wire, no road");
            Eq(StationSupply.Road, StationLvRule.Supply(LvStubWire.None, true), w, "no wire, a road that carries electricity");
            foreach (LvStubWire wire in new[] { LvStubWire.AtNode, LvStubWire.MidStub })
                foreach (bool road in new[] { false, true })
                    Eq(StationSupply.Wire, StationLvRule.Supply(wire, road), w, $"a wire ({wire}), road {road}: the wire wins");
            foreach (StationSupply s in Enum.GetValues(typeof(StationSupply)))
                foreach (bool ruin in new[] { false, true })
                    foreach (bool any in new[] { false, true })
                        foreach (bool all in new[] { false, true })
                            foreach (bool connected in new[] { false, true })
                            {
                                if (all && !any)
                                    continue;
                                ValveStep want = ruin ? ValveStep.Keep : s == StationSupply.Wire ? (all ? ValveStep.Keep : ValveStep.Make)
                                    : any || connected ? ValveStep.Remove : ValveStep.Keep;
                                Eq(want, StationLvRule.Valves(s, ruin, all, any, connected), w, $"{s}, ruin {ruin}, valves {any}/{all}, connected {connected}");
                            }
        }

        private static void Full(Model m, string w, string what, StationSupply supply)
        {
            Eq(supply, m.Supply, w, what + ": supply");
            Eq(m.Wanted, m.Fulfilled, w, what + ": runs on full power");
            Eq(ValveStep.Keep, m.Frame(), w, what + ": settled, nothing left to do");
        }

        private static void Su2Changes(string prefab, int wanted)
        {
            string w = "station-supply/SU-2 " + prefab;
            // A new station at a powered road, no wire
            var road = new Road();
            var m = new Model { Tagged = true };
            m.Move(road);
            m.Frame();
            m.Demand(wanted);
            m.Settle();
            Full(m, w, "new at a road", StationSupply.Road);
            Eq(0, m.Valves, w, "new at a road: no valve");
            // Road to wire
            m.Wire = LvStubWire.AtNode;
            m.Settle();
            Full(m, w, "road to wire", StationSupply.Wire);
            Check(!road.HasSink, w, "road to wire: the road must not carry the station's demand a second time");
            // Wire to road
            m.Wire = LvStubWire.None;
            m.Settle();
            Full(m, w, "wire to road", StationSupply.Road);
            Eq(wanted, road.Sink, w, "wire to road: the road carries the demand");
            // Road removed, then a new one
            m.Move(null);
            m.Settle();
            Eq(StationSupply.None, m.Supply, w, "road removed: no supply");
            Eq(0, m.Fulfilled, w, "road removed: no power");
            m.Move(road);
            m.Settle();
            Full(m, w, "road drawn again", StationSupply.Road);
            // A road without power: still the road's station, no power, and the power comes back alone
            road.Powered = false;
            m.Settle();
            Eq(StationSupply.Road, m.Supply, w, "road without power: the supply is the road");
            Eq(0, m.Fulfilled, w, "road without power: no power");
            road.Powered = true;
            Full(m, w, "the road has power again", StationSupply.Road);
            // Moved to another road, then to open ground, then a wire there
            var other = new Road();
            m.Move(other);
            m.Tagged = true;
            m.Settle();
            Full(m, w, "moved to another road", StationSupply.Road);
            Check(!road.HasSink, w, "moved: the old road carries nothing");
            m.Move(null);
            m.Tagged = true;
            m.Settle();
            Eq(0, m.Fulfilled, w, "moved to open ground: no power");
            m.Wire = LvStubWire.MidStub;
            m.Settle();
            Full(m, w, "a wire on open ground", StationSupply.Wire);
            // A road that cannot carry electricity is no supply
            m.Wire = LvStubWire.None;
            m.Move(new Road { Carries = false });
            m.Settle();
            Eq(StationSupply.None, m.Supply, w, "a road outside the electricity graph: no supply");
            Eq(0, m.Fulfilled, w, "a road outside the electricity graph: no power");
            // Old saves: every station has its valves
            foreach (LvStubWire wire in new[] { LvStubWire.AtNode, LvStubWire.MidStub })
            {
                m = new Model { Wanted = wanted, Wire = wire, Valves = 4, Connected = true, Capacity = wanted, At = new Road() };
                Eq(ValveStep.Keep, m.Frame(), w, $"old save with a wire ({wire}): nothing changes");
                Full(m, w, $"old save with a wire ({wire})", StationSupply.Wire);
            }
            m = new Model { Wanted = wanted, Valves = 4, Connected = true, Capacity = wanted, At = new Road() };
            Eq(0, m.Fulfilled, w, "old save at a road without a wire: stands as saved");
            Eq(ValveStep.Remove, m.Frame(), w, "old save at a road without a wire: the load pass takes the valves");
            Full(m, w, "old save at a road without a wire, after the load pass", StationSupply.Road);
            m = new Model { Wanted = wanted, Valves = 4, Connected = true, Capacity = wanted };
            Eq(ValveStep.Remove, m.Frame(), w, "old save, no wire, no road: the load pass takes the valves");
            Eq(0, m.Fulfilled, w, "old save, no wire, no road: no power, as before");
        }

        private static void Su3RepairsNeeded()
        {
            const string w = "station-supply/SU-3";
            var m = new Model { Wanted = 1500, Wire = LvStubWire.AtNode, Valves = 4, Connected = true, Capacity = 1500, At = new Road(), NoRecount = true };
            m.Wire = LvStubWire.None;
            m.Settle();
            Eq(0, m.Fulfilled, w, "wire to road without the new count: the road never learns of the station");
            m = new Model { Wanted = 1500, At = new Road { HasSink = true, Sink = 1500 }, NoFill = true };
            m.Wire = LvStubWire.AtNode;
            m.Settle();
            Eq(0, m.Fulfilled, w, "road to wire without the fill: the consumer edge stays at 0");
            m.Demand(1501);
            Eq(1501, m.Fulfilled, w, "the game itself repairs that only when the demand changes");
        }

        private static void Su4OneAnswer()
        {
            const string w = "station-supply/SU-4";
            foreach (StationSupply s in Enum.GetValues(typeof(StationSupply)))
            {
                bool has = s != StationSupply.None;
                Eq(has, StationLvRule.ClearsVanillaIcon(true, s), w, s + ": the low-voltage icon goes exactly with a supply");
                Eq(!has, StationLvRule.MarkStyle(LvMarkMode.PowerView, s) == LvMarkStyle.Unwired, w, s + ": the ring is orange exactly without one");
                var state = new LiftLineIconRule.PowerCueState { Settled = true };
                VanillaPowerIcon cue = LiftLineIconRule.NoPowerCue(new LiftLineIconRule.PowerCueInput
                {
                    Complete = true, Power = LiftPower.NoPower, Flags = LiftServedRule.FlagNoElectricityWarning, Supply = s,
                }, ref state, false);
                Eq(has, cue == VanillaPowerIcon.NoElectricity, w, s + ": never both icons, never none on a standing lift");
                Check(StationLvRule.Cause(false, s) != LiftPowerCause.Plain, w, s + ": the hub names a cause");
                Eq(LiftPowerCause.Plain, StationLvRule.Cause(true, s), w, s + ": a ruin gets the plain text");
            }
            Eq(LiftPowerCause.NoSupply, StationLvRule.Cause(false, StationSupply.None), w, "no supply");
            Eq(LiftPowerCause.RoadDead, StationLvRule.Cause(false, StationSupply.Road), w, "a road without power");
            Eq(LiftPowerCause.WireDead, StationLvRule.Cause(false, StationSupply.Wire), w, "a wire without power");
            Eq(LiftPowerCause.RoadDead, StationLvRule.Cause(false, StationSupply.Wire, true), w, "a dead street that touches the stub is a road, no wire");
            Eq(LiftPowerCause.NoSupply, StationLvRule.Cause(false, StationSupply.None, true), w, "no supply stays no supply");
            Eq(LiftPowerCause.Plain, StationLvRule.Cause(true, StationSupply.Wire, true), w, "a ruin names no supply");
            Eq(LiftPowerCause.LowerLift, StationLvRule.Cause(false, StationSupply.Wire, false, true), w, "a fed upper base without power: the lower lift has none");
            Eq(LiftPowerCause.Plain, StationLvRule.Cause(true, StationSupply.Wire, false, true), w, "a fed ruin names no supply");
        }

        private static void Su5Ruin()
        {
            const string w = "station-supply/SU-5";
            var m = new Model { Wanted = 1500, Valves = 4, Connected = true, Capacity = 1500, At = new Road(), Ruin = true };
            Eq(ValveStep.Keep, m.Frame(), w, "a ruin keeps what it has");
            Eq(4, m.Valves, w, "a ruin keeps its valves");
        }

        /// <summary>The prefab facts the road supply rests on. Returns the electricity demand.</summary>
        private static int Su6Prefab(string prefab)
        {
            const string w = "station-supply/SU-6";
            JsonElement? root = EishainTests.MirrorJson(prefab, w, s_Check);
            int demand = 0, transformers = 0, water = 0, garbage = 0;
            bool upgrade = false, optional = false;
            if (root != null)
                foreach (JsonElement comp in root.Value.GetProperty("components").GetProperty("$rcontent").EnumerateArray())
                {
                    string type = comp.TryGetProperty("$type", out JsonElement t) ? t.ToString() : "";
                    transformers += type.Contains("Game.Prefabs.Transformer,") ? 1 : 0;
                    upgrade |= type.Contains("Game.Prefabs.ServiceUpgrade,");
                    optional |= type.Contains("Game.Prefabs.OptionalElectricity,");
                    if (comp.TryGetProperty("m_ElectricityConsumption", out JsonElement e))
                    {
                        demand = (int)e.GetSingle();
                        water = (int)comp.GetProperty("m_WaterConsumption").GetSingle();
                        garbage = (int)comp.GetProperty("m_GarbageAccumulation").GetSingle();
                    }
                }
            Check(demand > 0, w, prefab + ": no electricity demand");
            Check(transformers == 1, w, prefab + ": " + transformers + " transformer components, want 1");
            Check(!upgrade, w, prefab + ": a service upgrade gets no road (BuildingFlags.NoRoadConnection)");
            Check(!optional, w, prefab + ": optional electricity would hide the no-power warning");
            Check(water == 0 && garbage == 0, w, prefab + ": water or garbage would make the road a must (BuildingFlags.RequireRoad)");
            return demand;
        }
    }
}
