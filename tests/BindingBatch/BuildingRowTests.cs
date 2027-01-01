// BuildingRowTests (r30 buildings, contract 95): BuildingRowRules, the hub's `buildings` rows.
//   * Shape: every row kind (own lodge, school, patrol, depot, merged; linked and Not linked) writes the same fourteen properties in the same
//     order under one TypeBegin name (the Gameface one-shape rule, DECISIONS 578), and the payload passes HubWriterSlot's shape check.
//   * State: OwnState and MergedState against literal tables (every MergeRules.State, an unknown number).
//   * Operations: the `operations` payload, one shape per type, a tenth per hectare number, SameAs per field.
//   * Order and numbers: Compare (area rank, kind order, merged by name, entity) and NumberServices (per area and item, two or more).

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using SkiResortMod.Systems;

namespace BindingBatch
{
    internal static class BuildingRowTests
    {
        private const string Shape = ".sign=.building=.kind=.item=.number=.name=.street=.state=.tier=.merge=.monthly=.jobs=.staff=.carried=.units=.idle=";

        private static EntityRef E(int i) => new EntityRef(i, 1);

        private static BuildingRowRules.Row Own(EntityRef sign, int building, BuildingKind kind, string item, int rank,
            BuildingState state = BuildingState.Open, string name = null, int number = 0)
        {
            return new BuildingRowRules.Row
            {
                Sign = sign, Building = E(building), Kind = kind, Item = item, Number = number, RawName = name, Name = name, State = state,
                Tier = -1, Merge = -1, Monthly = 0, Jobs = kind == BuildingKind.Lodge ? 9 : -1, Staff = kind == BuildingKind.Lodge ? 7 : -1, Carried = kind == BuildingKind.Lodge ? 5 : 0, Rank = rank,
            };
        }

        private static BuildingRowRules.Row Merged(EntityRef sign, int building, string name, int tier, MergeRules.State merge, int monthly, int rank)
        {
            return new BuildingRowRules.Row
            {
                Sign = sign, Building = E(building), Kind = BuildingKind.Merged, Item = "", Number = 0, Name = name,
                State = BuildingRowRules.MergedState((int)merge, false), Tier = tier, Merge = (int)merge, Monthly = monthly, Jobs = -1, Staff = -1, Rank = rank,
            };
        }

        private static BuildingRowRules.Row Units(BuildingRowRules.Row r, int units)
        {
            r.Units = units;
            return r;
        }

        private static void WriteEntity(IJsonWriter w, EntityRef e)
        {
            w.TypeBegin("Unity.Entities.Entity");
            w.PropertyName("index");
            w.Write(e.Index);
            w.PropertyName("version");
            w.Write(e.Version);
            w.TypeEnd();
        }

        /// <summary>The property names of each SkiResortMod.BuildingRow object in a wire, in order.</summary>
        private static List<string> RowShapes(string wire)
        {
            var shapes = new List<string>();
            const string Begin = "T(SkiResortMod.BuildingRow)";
            int at = 0;
            while ((at = wire.IndexOf(Begin, at, StringComparison.Ordinal)) >= 0)
            {
                at += Begin.Length;
                int depth = 0;
                var props = new System.Text.StringBuilder();
                for (int i = at; i < wire.Length; i++)
                {
                    if (wire[i] == 'T' && i + 1 < wire.Length && wire[i + 1] == '(')
                        depth++;
                    else if (wire[i] == 't' && i + 1 < wire.Length && wire[i + 1] == ';')
                    {
                        if (depth == 0)
                            break;
                        depth--;
                    }
                    else if (wire[i] == '.' && depth == 0)
                    {
                        int eq = wire.IndexOf('=', i);
                        props.Append(wire, i, eq - i + 1);
                        i = eq;
                    }
                }
                shapes.Add(props.ToString());
            }
            return shapes;
        }

        internal static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "building rows";
            EntityRef ash = E(101), big = E(105), none = default;

            // ---- state tables (literal)
            check(BuildingRowRules.OwnState(true, true, false, false) == BuildingState.Open, W, "on -> Open");
            check(BuildingRowRules.OwnState(true, false, false, true) == BuildingState.Closed, W, "off, closed by the resort -> Closed");
            check(BuildingRowRules.OwnState(true, false, false, false) == BuildingState.Off, W, "off by the player -> Off");
            check(BuildingRowRules.OwnState(true, true, true, false) == BuildingState.Destroyed, W, "destroyed wins over on");
            check(BuildingRowRules.OwnState(false, false, true, true) == BuildingState.Destroyed, W, "destroyed with no Building data");
            check(BuildingRowRules.OwnState(false, true, false, true) == BuildingState.Off, W, "no Building data -> Off (runs nothing)");
            BuildingState[] mergedOpen = { BuildingState.Open, BuildingState.NotCounted, BuildingState.NotCounted, BuildingState.NotCounted,
                BuildingState.Off, BuildingState.Destroyed, BuildingState.NotCounted };
            for (int s = 0; s <= 6; s++)
                check(BuildingRowRules.MergedState(s, false) == mergedOpen[s], W, "MergedState(" + (MergeRules.State)s + ") = " + BuildingRowRules.MergedState(s, false));
            check(BuildingRowRules.MergedState((int)MergeRules.State.Inactive, true) == BuildingState.Closed, W, "merged Inactive closed by the resort -> Closed");
            check(BuildingRowRules.MergedState((int)MergeRules.State.Counted, true) == BuildingState.Open, W, "merged Counted stays Open whatever the resort");
            check(BuildingRowRules.MergedState(99, false) == BuildingState.NotCounted, W, "an unknown merge state reads NotCounted");
            check((int)BuildingKind.Merged == 4 && (int)BuildingState.NotCounted == 4, W, "enum literals (bindings.ts BUILDING_KIND / BUILDING_STATE, gate R17)");

            // ---- order and numbers: a shuffled list of every kind in two areas and Not linked
            var rows = new List<BuildingRowRules.Row>
            {
                Own(none, 461, BuildingKind.Patrol, "patrolHut", int.MaxValue),
                Own(ash, 445, BuildingKind.Depot, "busDepot", 0),
                Own(ash, 443, BuildingKind.Patrol, "patrolHut", 0, BuildingState.Closed),
                Merged(ash, 431, "Landhaus Dresden", 2, MergeRules.State.Counted, 4200, 0),
                Own(big, 452, BuildingKind.Patrol, "patrolHut", 1),
                Own(ash, 444, BuildingKind.Patrol, "patrolHQ", 0, BuildingState.Off),
                Own(ash, 402, BuildingKind.Lodge, "lodge", 0, name: "Eagle's Nest"),
                Merged(ash, 432, "City Park", 0, MergeRules.State.TooFar, 0, 0),
                Own(ash, 442, BuildingKind.Patrol, "patrolHut", 0),
                Own(ash, 441, BuildingKind.School, "school", 0),
                Own(big, 412, BuildingKind.Lodge, "lodgeMid", 1, number: 1),
                Own(ash, 401, BuildingKind.Lodge, "lodgeMid", 0),
                Merged(none, 434, "Botanical Garden", 1, MergeRules.State.NoArea, 0, int.MaxValue),
                Own(big, 451, BuildingKind.School, "school", 1),
                Units(Own(ash, 440, BuildingKind.Cannon, "avalancheCannon", 0), 3),
                Units(Own(ash, 448, BuildingKind.PumpHouse, "pumpHouse", 0), 2),
                Units(Own(ash, 447, BuildingKind.GroomingShed, "groomingShed", 0, BuildingState.Off), 4),
                Units(Own(ash, 446, BuildingKind.GroomingShed, "groomingShed", 0), 1),
            };
            rows.Sort(BuildingRowRules.Compare);
            BuildingRowRules.NumberServices(rows);
            var order = new List<int>();
            foreach (var r in rows)
                order.Add(r.Building.Index);
            string got = string.Join(",", order);
            check(got == "401,402,432,431,441,442,443,444,445,446,447,448,440,412,451,452,434,461", W,
                "order: rank, then lodges, merged by name, school, patrol (huts and HQ by entity), depot, grooming sheds, pump house, avalanche cannon; Not linked last: " + got);
            var numbers = new List<string>();
            foreach (var r in rows)
                numbers.Add(r.Building.Index + ":" + r.Number);
            got = string.Join(",", numbers);
            check(got == "401:0,402:0,432:0,431:0,441:0,442:1,443:2,444:0,445:0,446:1,447:2,448:0,440:0,412:1,451:0,452:0,434:0,461:0", W,
                "numbers: two Ash Flat huts and two sheds 1 and 2, the HQ and the lone school / depot / big hut none, the saved lodge number kept: " + got);
            var twice = new List<BuildingRowRules.Row>(rows);
            BuildingRowRules.NumberServices(twice);
            bool same = true;
            for (int i = 0; i < rows.Count; i++)
                same &= rows[i].SameAs(twice[i]);
            check(same, W, "NumberServices is idempotent (a refresh with nothing changed keeps every row SameAs)");
            var renamed = rows[0];
            renamed.Name = "Chalet";
            check(!renamed.SameAs(rows[0]), W, "SameAs sees a name change");
            var moved = rows[0];
            moved.Street = "Main Street 12";
            check(!moved.SameAs(rows[0]), W, "SameAs sees a street");
            var ranked = rows[0];
            ranked.Rank = 3;
            check(!ranked.SameAs(rows[0]), W, "SameAs sees a rank change (the area order moved)");

            var hired = rows[0];
            hired.Staff++;
            check(!hired.SameAs(rows[0]), W, "SameAs sees a hire");
            check(!Units(rows[0], 3).SameAs(rows[0]), W, "SameAs sees a bought groomer or pump");
            var idle = rows[0];
            idle.Idle = CannonIdle.TooLow;
            check(!idle.SameAs(rows[0]), W, "SameAs sees why a cannon fires for no trail");
            check((int)BuildingKind.GroomingShed == 5 && (int)BuildingKind.PumpHouse == 6 && (int)BuildingKind.Cannon == 7, W, "enum literals of the grooming shed, the pump house and the avalanche cannon");

            // ---- shape: every kind, one shape, the guard's shape check passes
            var wire = new WireWriter();
            BuildingRowRules.Write(wire, rows, WriteEntity);
            string text = wire.Wire.ToString();
            List<string> shapes = RowShapes(text);
            check(shapes.Count == rows.Count, W, "one object per row: " + shapes.Count + " of " + rows.Count);
            bool oneShape = true;
            foreach (string s in shapes)
                oneShape &= s == Shape;
            check(oneShape, W, "every row kind writes the sixteen properties in order: " + string.Join(" | ", new HashSet<string>(shapes)));
            check(text.StartsWith("A" + rows.Count + "(", StringComparison.Ordinal) && text.EndsWith("a;", StringComparison.Ordinal), W, "one array of the rows");
            check(text.Contains(".item=s\"\";.number=i0;.name=s\"City Park\";.street=s\"\";.state=i4;.tier=i0;.merge=i2;.monthly=i0;.jobs=i-1;.staff=i-1;.carried=i0;.units=i0;.idle=i0;"), W,
                "a merged row writes item \"\", its name, NotCounted, its tier and merge state");
            check(text.Contains(".kind=i0;.item=s\"lodgeMid\";.number=i0;.name=s\"\";.street=s\"\";.state=i0;.tier=i-1;.merge=i-1;.monthly=i0;.jobs=i9;.staff=i7;.carried=i5;"), W,
                "an own lodge with no custom name writes name \"\" (never null), tier and merge -1");
            check(text.Contains(".kind=i2;.item=s\"patrolHut\";.number=i2;.name=s\"\";.street=s\"\";.state=i1;"), W, "the closed second hut");

            var slot = new HubWriterSlot();
            var shapesSeen = new Dictionary<string, ulong>();
            bool ok = slot.Write(new WireWriter(), w => BuildingRowRules.Write(w, rows, WriteEntity), shapesSeen, out string problem, out _);
            check(ok && problem == null, W, "HubWriterSlot passes the payload of every kind (" + problem + ")");
            ok = slot.Write(new WireWriter(), w => BuildingRowRules.Write(w, new List<BuildingRowRules.Row>(), WriteEntity), shapesSeen, out problem, out _);
            check(ok && problem == null, W, "an empty list passes (" + problem + ")");
            var nullName = new List<BuildingRowRules.Row> { Own(ash, 401, BuildingKind.Lodge, null, 0) };
            var nw = new WireWriter();
            BuildingRowRules.Write(nw, nullName, WriteEntity);
            check(nw.Wire.ToString().Contains(".item=s\"\";") && !nw.Wire.ToString().Contains("null;"), W, "a null item or name writes \"\", never null");
            Operations(check);
        }

        private static void Operations(Func<bool, string, string, bool> check)
        {
            const string W = "operations";
            OperationsRowRules.Area A(int sign, params int[] order)
            {
                var a = new OperationsRowRules.Area { Sign = E(sign), Sheds = 1, Groomers = 3, GroomCanHa = 18f, GroomHa = 12.34f, Trails = 4, Missed = 1, PumpHouses = 1, Pumps = 2, PumpCanHa = 15f, PumpWantHa = 21f,
                    PumpHa = 15f, PumpEachHa = 7.5f, AirC = -6.04f, Order = new EntityRef[order.Length], GuestLossPct = order.Length, Costing = new EntityRef[order.Length], GunsCost = order.Length == 0 ? 61400 : -1, CanBuyGuns = order.Length == 0,
                    Gunless = new EntityRef[order.Length == 0 ? 1 : 0], GunlessClosed = 2, GunsSome = order.Length > 0, GunsHa = 7.5f, FeedHa = 12f, FeedC = -4f, FeedOff = order.Length > 0 };
                for (int i = 0; i < a.Gunless.Length; i++)
                    a.Gunless[i] = E(41);
                for (int i = 0; i < order.Length; i++)
                    a.Costing[order.Length - 1 - i] = a.Order[i] = E(order[i]);
                return a;
            }
            var s = new OperationsRowRules.State { Needed = true, StartMonth = 9, Open = true, GunSeason = true, CanBuyPump = true };
            s.Areas.Add(A(101, 205, 201));
            s.Areas.Add(A(105));
            var wire = new WireWriter();
            OperationsRowRules.Write(wire, s, WriteEntity);
            string text = wire.Wire.ToString();
            check(text.Contains(".groomerBuy=i" + OperationsPrices.GroomerBuy + ";") && text.Contains(".pumpUpkeep=i" + OperationsPrices.PumpUpkeep + ";"), W, "the prices are OperationsPrices' own");
            check(text.Contains("12.3") && !text.Contains("12.34") && !text.Contains("6.04"), W, "hectares and degrees go out in tenths: " + text);
            check(text.Contains(".guestLossPct=i2;") && text.Contains(".guestLossPct=i0;") && text.Contains(".costing"), W, "the guests that missed grooming costs, and its trails: " + text);
            check(text.Contains(".gunsCost=i-1;") && text.Contains(".gunsCost=i61400;") && text.Contains(".canBuyGuns"), W, "what snow guns on the trails without them cost: " + text);
            check(text.Contains(".gunless") && text.Contains(".gunlessClosed=i2;") && text.Contains(".gunsSome") && text.Contains(".gunsHa") && text.Contains(".feedHa") &&
                  text.Contains(".feedC") && text.Contains(".feedOff"), W, "the offer's trails and what the pumps feed: " + text);
            var slot = new HubWriterSlot();
            var seen = new Dictionary<string, ulong>();
            bool ok = slot.Write(new WireWriter(), w => OperationsRowRules.Write(w, s, WriteEntity), seen, out string problem, out _);
            check(ok && problem == null, W, "HubWriterSlot passes an area with and without an order (" + problem + ")");
            ok = slot.Write(new WireWriter(), w => OperationsRowRules.Write(w, new OperationsRowRules.State(), WriteEntity), seen, out problem, out _);
            check(ok && problem == null, W, "no area passes (" + problem + ")");
            check(OperationsRowRules.Tenth(float.NaN) == 0f && OperationsRowRules.Tenth(float.PositiveInfinity) == 0f, W, "NaN and infinity read 0 (JSON has neither)");

            // every field of an area and of the state moves SameAs
            object Bump(object boxed, System.Reflection.FieldInfo f)
            {
                object v = f.GetValue(boxed);
                f.SetValue(boxed, v is int i ? i + 1 : v is float x ? x + 1f : v is bool b ? !b : v is EntityRef ? E(999) : (object)new[] { E(201), E(207) });
                return boxed;
            }
            foreach (System.Reflection.FieldInfo f in typeof(OperationsRowRules.Area).GetFields())
            {
                object boxed = Bump(A(101, 205, 201), f);
                check(A(101, 205, 201).SameAs(A(101, 205, 201)) && !A(101, 205, 201).SameAs((OperationsRowRules.Area)boxed), W, "SameAs of an area does not see " + f.Name);
            }
            foreach (System.Reflection.FieldInfo f in typeof(OperationsRowRules.State).GetFields())
                if (f.Name != "Areas")
                    check(!new OperationsRowRules.State().SameAs((OperationsRowRules.State)Bump(new OperationsRowRules.State(), f)), W, "SameAs of the state does not see " + f.Name);
            check(!s.SameAs(new OperationsRowRules.State { Needed = true, StartMonth = 9, Open = true, GunSeason = true, CanBuyPump = true }), W, "SameAs sees an area that went");
        }
    }
}
