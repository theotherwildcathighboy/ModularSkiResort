// BuildingRowRules - the hub's `buildings` rows: one row per building of a
// ski area, own and merged, for the Buildings view. Read-only: nothing here is saved.
//   * Kinds: our own lodges (5 tiers), the ski school, patrol huts and HQs, the bus depot (each a top-level building the attraction model links
//     to a sign, SchoolLinkRules.Kind*), merged city buildings (SkiMergedLodge, MergeRules.State), grooming sheds and pump houses.
//   * State: one word per row. Own buildings: Destroyed, Open (switched on), Closed (the resort closed it for the off-season,
//     OffSeasonStaffSystem.IsClosedByResort) or Off (the player deactivated it). Merged: Counted reads Open; Inactive reads Closed or Off as an
//     own building; Destroyed reads Destroyed; every other MergeRules.State reads NotCounted (the row's `merge` names why).
//   * Number: our lodges keep LodgeNumberSystem's saved number. A row of any other own kind is numbered here by entity order among the rows
//     of its area with the same item, while there are two or more (not saved: it may change after a load). Merged rows have none (they have names).
//   * Order: the area's place in the snapshot (Not linked last), then own lodges, merged lodges, school, patrol, depot, shed, pump house; by
//     entity inside a kind, merged ones by name.
//   * Writer: one TypeBegin name, every field on every row of every kind (the Gameface one-shape rule, PIPELINE). The entity
//     writer is a delegate (UnityWriters.Write in the mod), so tests/BindingBatch runs the writer headless.
// Pure on purpose (System, System.Collections.Generic, IJsonWriter): tests/BindingBatch links this file.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts BUILDING_KIND (gate R17). APPEND ONLY.</summary>
    public enum BuildingKind : byte { Lodge = 0, School = 1, Patrol = 2, Depot = 3, Merged = 4, GroomingShed = 5, PumpHouse = 6, Cannon = 7 }

    /// <summary>bindings.ts BUILDING_STATE (gate R17). APPEND ONLY.</summary>
    public enum BuildingState : byte { Open = 0, Closed = 1, Off = 2, Destroyed = 3, NotCounted = 4 }

    internal static class BuildingRowRules
    {
        /// <summary>One bindings.ts BuildingRow, plus the sort rank of its area and the raw name the rename poll compares.</summary>
        internal struct Row
        {
            public EntityRef Sign, Building;
            public BuildingKind Kind;
            public string Item;      // BuildItemId of an own building, "" for a merged one
            public int Number;       // 0 = the only one of its item in the area (no number shown)
            public string RawName;   // own: NameSystem's custom name (null = none); merged: unused
            public string Name;      // own: the shown custom name, null = none; merged: the building's name
            public string Street;    // a Ski Bus Stop without a custom name: its address
            public BuildingState State;
            public int Tier;         // merged: its tier (0..4, MERGE_TIER_ITEM); own: -1
            public int Merge;        // merged: MergeRules.State; own: -1
            public int Monthly;      // merged: the monthly fee while billed, else 0; a lodge: its upkeep; a shed or pump house: its upkeep with its bought units; other own: 0
            public int Jobs;         // own: its workplaces now, what it carries for the ski area included; -1 = none of its own (or merged)
            public int Staff;        // the people employed there, -1 = no workplaces or not known
            public int Carried;      // of Jobs, the ones it carries for the ski area (MountainJobsSystem.CarriedBy)
            public int Units;        // a shed's groomers, a pump house's pumps, the trails that an avalanche cannon fires for (-1 = not known); 0 for the other kinds
            public CannonIdle Idle;  // an avalanche cannon: why it fires for none
            public int Rank;         // the area's index in the snapshot's sign order; Not linked = int.MaxValue (not written)

            public bool SameAs(in Row o) =>
                Sign.Equals(o.Sign) && Building.Equals(o.Building) && Kind == o.Kind && string.Equals(Item, o.Item, StringComparison.Ordinal) &&
                Number == o.Number && string.Equals(Name, o.Name, StringComparison.Ordinal) && string.Equals(Street ?? "", o.Street ?? "", StringComparison.Ordinal) && State == o.State && Tier == o.Tier &&
                Merge == o.Merge && Monthly == o.Monthly && Jobs == o.Jobs && Staff == o.Staff && Carried == o.Carried && Units == o.Units && Idle == o.Idle && Rank == o.Rank;
        }

        /// <summary>An own building's state. No Building component (hasData false) reads Off: it runs nothing.</summary>
        public static BuildingState OwnState(bool hasData, bool switchedOn, bool destroyed, bool closedByResort)
        {
            if (destroyed)
                return BuildingState.Destroyed;
            if (hasData && switchedOn)
                return BuildingState.Open;
            return hasData && closedByResort ? BuildingState.Closed : BuildingState.Off;
        }

        /// <summary>A merged building's state from its MergeRules.State (an unknown number reads NotCounted).</summary>
        public static BuildingState MergedState(int mergeState, bool closedByResort)
        {
            switch ((MergeRules.State)mergeState)
            {
                case MergeRules.State.Counted: return BuildingState.Open;
                case MergeRules.State.Inactive: return closedByResort ? BuildingState.Closed : BuildingState.Off;
                case MergeRules.State.Destroyed: return BuildingState.Destroyed;
                default: return BuildingState.NotCounted;
            }
        }

        /// <summary>The order of a kind in the list: own lodges, merged lodges, school, patrol, depot, grooming shed, pump house, avalanche cannon.</summary>
        public static int KindOrder(BuildingKind kind)
        {
            switch (kind)
            {
                case BuildingKind.Lodge: return 0;
                case BuildingKind.Merged: return 1;
                case BuildingKind.School: return 2;
                case BuildingKind.Patrol: return 3;
                case BuildingKind.GroomingShed: return 5;
                case BuildingKind.PumpHouse: return 6;
                case BuildingKind.Cannon: return 7;
                default: return 4;
            }
        }

        /// <summary>Area rank, kind order, then entity (merged: name, then entity).</summary>
        public static int Compare(Row a, Row b)
        {
            if (a.Rank != b.Rank)
                return a.Rank.CompareTo(b.Rank);
            if (!a.Sign.Equals(b.Sign))
                return a.Sign.CompareTo(b.Sign);   // two unknown signs at one rank stay grouped
            int ka = KindOrder(a.Kind), kb = KindOrder(b.Kind);
            if (ka != kb)
                return ka.CompareTo(kb);
            if (a.Kind == BuildingKind.Merged)
            {
                int n = string.CompareOrdinal(a.Name ?? "", b.Name ?? "");
                if (n != 0)
                    return n;
            }
            return a.Building.CompareTo(b.Building);
        }

        /// <summary>Numbers the rows of every own kind but the lodges (Number 1..n by entity order per area and item while there are two or more,
        /// else 0). Lodge numbers (saved) and merged rows are left as they are. Call after sorting.</summary>
        public static void NumberServices(List<Row> rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                if (!Numbered(r.Kind))
                    continue;
                int same = 0, before = 0;
                for (int j = 0; j < rows.Count; j++)
                {
                    Row o = rows[j];
                    if (!Numbered(o.Kind) || !o.Sign.Equals(r.Sign) || !string.Equals(o.Item, r.Item, StringComparison.Ordinal))
                        continue;
                    same++;
                    if (o.Building.CompareTo(r.Building) < 0)
                        before++;
                }
                r.Number = same >= 2 ? before + 1 : 0;
                rows[i] = r;
            }
        }

        private static bool Numbered(BuildingKind kind) => kind != BuildingKind.Lodge && kind != BuildingKind.Merged;

        /// <summary>`buildings` (bindings.ts BuildingRow): every field on every row.</summary>
        public static void Write(IJsonWriter writer, List<Row> rows, Action<IJsonWriter, EntityRef> entity)
        {
            writer.ArrayBegin((uint)rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                writer.TypeBegin("SkiResortMod.BuildingRow");
                writer.PropertyName("sign");
                entity(writer, r.Sign);
                writer.PropertyName("building");
                entity(writer, r.Building);
                writer.PropertyName("kind");
                writer.Write((int)r.Kind);
                writer.PropertyName("item");
                writer.Write(r.Item ?? "");
                writer.PropertyName("number");
                writer.Write(r.Number);
                writer.PropertyName("name");
                writer.Write(r.Name ?? "");
                writer.PropertyName("street");
                writer.Write(r.Street ?? "");
                writer.PropertyName("state");
                writer.Write((int)r.State);
                writer.PropertyName("tier");
                writer.Write(r.Tier);
                writer.PropertyName("merge");
                writer.Write(r.Merge);
                writer.PropertyName("monthly");
                writer.Write(r.Monthly);
                writer.PropertyName("jobs");
                writer.Write(r.Jobs);
                writer.PropertyName("staff");
                writer.Write(r.Staff);
                writer.PropertyName("carried");
                writer.Write(r.Carried);
                writer.PropertyName("units");
                writer.Write(r.Units);
                writer.PropertyName("idle");
                writer.Write((int)r.Idle);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
