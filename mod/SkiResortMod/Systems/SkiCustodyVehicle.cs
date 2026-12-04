// Serializable marker on every vehicle that holds custody riders (1.0.6, R1; docs PLAN-1.1 "New persisted types" row 0, layout review
// LAYOUT-REVIEW.md section 3.1 / row 15): a lift chair, gondola cabin or tram carriage with seated citizens, and the 1.1 carriers (line
// anchor, holding anchor, ski carrier, deck seat).
// 1.0.6 never adds it and never branches on its fields: a marked vehicle is ours, whatever its kind (a kind a later build invents is still
// healed). It ships first so that a 1.1 save loaded in 1.0.6 still names its custody vehicles: SkiCustodyHeal releases their riders and
// deletes the marked vehicles whose prefab 1.0.6 does not know (they would show as checkered placeholder boxes).
// 1.1 sets it on each custody vehicle when it starts holding riders (chairs at tagging time). Vanilla saves the ride components
// (CurrentVehicle, Relative, RidePassengerAnimation, AmusementRideCart, EngagedInActivity); this marker is the only custody data of ours.
// A NEW type with a new SaveLayouts row (production mode: never a longer layout of a shipped type). A 1.0.5 or older build skips this
// unknown type cleanly (ComponentSerializer.cs:51-73, the SkiTrackPack precedent of 1.0.1).
// Layout v1 (14 bytes): m_Kind (u8: Kind* below, 0 = unknown, 8-255 reserved), m_Flags (i32, reserved, 0), m_Host (entity: the station,
// trail or lodge the vehicle serves; Null for chairs, cabins, carriages, whose vanilla Owner says it), m_Aux (i32, reserved, 0; since 1.1
// S2 a ski carrier's frozen skier skill + 1, 0 = not set: WithAux. A spare given a meaning under P3, so no version bump; 1.0.6 never reads it).
// SPARE RULE (layout review P3): a later build gives m_Flags bits, m_Aux or a new kind a meaning WITHOUT a version bump. So every writer
// changes only its own field (WithKind / WithHost below) and keeps the rest as read; never `new SkiCustodyVehicle(...)` over an existing
// value. Gate: SaveBatch SL-CV. This layout never changes; a new field is a new type. Never rename the type or move its namespace without
// [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiCustodyVehicle, SkiResortMod")]
    public struct SkiCustodyVehicle : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        // m_Kind values. Saved: never renumber. 0 = unknown. Reserved by the layout review: 8 spot, 9 lodge door, 10 patrol sled, 11 tube,
        // 12 carpet.
        public const byte KindNone = 0;
        public const byte KindChair = 1;
        public const byte KindCabin = 2;
        public const byte KindCarriage = 3;
        public const byte KindLineAnchor = 4;
        public const byte KindHoldingAnchor = 5;
        public const byte KindSkiCarrier = 6;
        public const byte KindDeckSeat = 7;

        /// <summary>What the vehicle is (Kind* above). Log only in 1.0.6.</summary>
        public byte m_Kind;

        /// <summary>Reserved flag bits, 0 in 1.0.6 and 1.1.0. A later build gives a bit a meaning; keep unknown bits as read.</summary>
        public int m_Flags;

        /// <summary>The thing the vehicle serves (anchor: base station; ski carrier: trail; deck seat: lodge). Null when none or deleted
        /// (remapped on load, a dangling reference loads as Null).</summary>
        public Entity m_Host;

        /// <summary>Reserved, 0 in 1.0.6. Keep as read.</summary>
        public int m_Aux;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW marker (a vehicle that has none). Over an existing value use WithKind / WithHost.</summary>
        public SkiCustodyVehicle(byte kind, Entity host)
        {
            m_Kind = kind;
            m_Flags = 0;
            m_Host = host;
            m_Aux = 0;
            m_Version = CurrentVersion;
        }

        /// <summary>The value with only m_Kind changed (spare rule: flags, host, aux kept as read).</summary>
        public SkiCustodyVehicle WithKind(byte kind)
        {
            SkiCustodyVehicle v = this;
            v.m_Kind = kind;
            return v;
        }

        /// <summary>The value with only m_Host changed (spare rule: kind, flags, aux kept as read).</summary>
        public SkiCustodyVehicle WithHost(Entity host)
        {
            SkiCustodyVehicle v = this;
            v.m_Host = host;
            return v;
        }

        /// <summary>The value with only m_Aux changed (spare rule: kind, flags, host kept as read). 1.1 S2 (spare use, no version bump):
        /// on a ski carrier (KindSkiCarrier) m_Aux = the skier's skill + 1 frozen at the top handoff (SkiAbilityRules points, 0 = not
        /// set: rebuild it), so a load mid-run adopts the skier with the line it had, even if a lesson or a birthday came in between.</summary>
        public SkiCustodyVehicle WithAux(int aux)
        {
            SkiCustodyVehicle v = this;
            v.m_Aux = aux;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            byte kind = m_Kind;
            writer.Write(kind);
            writer.Write(m_Flags);
            writer.Write(m_Host);     // remapped on load (Owner.cs:17)
            writer.Write(m_Aux);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Kind);
            reader.Read(out m_Flags);
            reader.Read(out m_Host);  // -1 / out of range -> Entity.Null (Owner.cs:22)
            reader.Read(out m_Aux);
        }
    }
}
