// Serializable trail component (1.1, PLAN-1.1 T2a; LAYOUT-REVIEW 3.3, "New persisted types" row 17). It sits on a PREFAB-LESS trail entity
// beside the SkiTrailPoint buffer (row 18) and the reused shipped SkiRunBinding, SkiRunName and SkiRulesStamp (same layouts). The entity has
// no PrefabRef, no Area and no geometry of the game's: every 1.0.x query over SkiRunBinding also needs Area, so an older build never sees a
// trail as a run (LAYOUT-REVIEW 3.3; T1 LQ4). Mod-less, every block is skipped and the entity loads component-less, then is gone after one
// mod-less save (T1 LQ1, an accepted engine limit, G-U).
// DELETE A TRAIL WITH THE Deleted TAG, NEVER DestroyEntity: the vanilla NameSystem drops a custom name only for an entity tagged Deleted
// (NameSystem.cs:176-197, 1.7.0f1); CleanUpSystem destroys it at the end of the frame (PrepareCleanUpSystem.cs:21-51). Preflight TRAILDEL.
// Layout v1 (31 bytes): m_Kind (u8, the TrailRules.Trail* kinds), m_Rating (u8, 0 = rated from the slope, 1-4 = the player's override, 1.2),
// m_Flags (i32, TrailRules.Flag*), m_StepCm (i32, the arc length of one SkiTrailSnow element, a bowl's cell size; P6), m_Source (entity,
// the old run area it was converted from, T5), m_Link (entity, the trail group of a kept converted network, T5; else Null), m_Paid (i32, everything this trail paid: the refund on
// delete and the base of an edit's delta; TrailRules.EditCharge / Refund), m_Created (i32, the day key it was drawn or converted on,
// SkiDayRules.DayKey), m_Spare (i32: bits 0-9 and 10-19 the prop spacing carried from an old run area, T339, PropGunM / PropLightM; bits
// 20-31 reserved, 0).
// SPARE RULE (layout review P3): a later build gives m_Flags bits, m_Rating values, m_Link or m_Spare a meaning WITHOUT a version bump. So every
// writer reads the whole value, changes only its own field or bits (the With* helpers below) and writes the rest back as read; never
// `new SkiTrail(...)` over an existing value (SkiTrail.New is for a trail that has none). Gate: SaveBatch SL-TR.
// This layout never changes; a new field is a new type. Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrail, SkiResortMod")]
    public struct SkiTrail : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The TrailRules.Trail* kinds (TrailGroomed, TrailNatural, ...).</summary>
        public byte m_Kind;

        /// <summary>0 = rated from the slope (the steepest window). 1-4 = a player's override (reserved for 1.2).</summary>
        public byte m_Rating;

        /// <summary>TrailRules.Flag* bits. Keep unknown bits as read.</summary>
        public int m_Flags;

        /// <summary>The arc length (cm) of one SkiTrailSnow element; for a bowl the mask cell size.</summary>
        public int m_StepCm;

        /// <summary>The old run area this trail was converted from (T5). Null for a drawn trail and after "Keep trails".</summary>
        public Entity m_Source;

        /// <summary>The trail group: after "Keep trails" the first trail of a converted network (T5, W22: the group scores as one run while
        /// its band is pinned). Null for any other trail.</summary>
        public Entity m_Link;

        /// <summary>Everything this trail paid (build fee plus every edit's delta). The delete refunds exactly this.</summary>
        public int m_Paid;

        /// <summary>The day key the trail was drawn or converted on (SkiDayRules.DayKey).</summary>
        public int m_Created;

        /// <summary>Bits 0-9: the guns' and hydrants' spacing (m) carried from the old run area this trail was converted from; bits 10-19:
        /// the light masts' (T339). 0 = the kind's default (TrailPropRules). Bits 20-31: reserved, 0, keep as read. Write through
        /// WithPropSpacing only.</summary>
        public int m_Spare;

        /// <summary>The largest spacing a carried value holds (m; the old slider stops at RunPropPlacerRules.SpacingMaxM = 200).</summary>
        public const int PropSpacingMaxM = 1023;
        private const int PropGunMask = 0x3FF, PropLightShift = 10, PropMask = 0xFFFFF;

        /// <summary>The guns' and hydrants' spacing carried from the old run area (m), 0 = the kind's default (T339).</summary>
        public int PropGunM => m_Spare & PropGunMask;

        /// <summary>The light masts' spacing carried from the old run area (m), 0 = the kind's default (T339).</summary>
        public int PropLightM => (m_Spare >> PropLightShift) & PropGunMask;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW trail's value (an entity that has none). Over an existing value use the With* helpers.</summary>
        public static SkiTrail New(byte kind, int flags, int stepCm, int paid, int created)
        {
            return new SkiTrail
            {
                m_Kind = kind,
                m_Rating = 0,
                m_Flags = flags,
                m_StepCm = stepCm,
                m_Source = Entity.Null,
                m_Link = Entity.Null,
                m_Paid = paid,
                m_Created = created,
                m_Spare = 0,
                m_Version = CurrentVersion,
            };
        }

        /// <summary>The value with only the bits in <paramref name="mask"/> set from <paramref name="bits"/> (every other bit as read).</summary>
        public SkiTrail WithFlags(int mask, int bits)
        {
            SkiTrail v = this;
            v.m_Flags = (m_Flags & ~mask) | (bits & mask);
            return v;
        }

        /// <summary>The value with only m_Paid changed.</summary>
        public SkiTrail WithPaid(int paid)
        {
            SkiTrail v = this;
            v.m_Paid = paid;
            return v;
        }

        /// <summary>The value with only m_Kind changed.</summary>
        public SkiTrail WithKind(byte kind)
        {
            SkiTrail v = this;
            v.m_Kind = kind;
            return v;
        }

        /// <summary>The value with only m_Source changed (T5).</summary>
        public SkiTrail WithSource(Entity source)
        {
            SkiTrail v = this;
            v.m_Source = source;
            return v;
        }

        /// <summary>The value with only m_Link changed (T5: the trail group of a kept converted network, W22).</summary>
        public SkiTrail WithLink(Entity link)
        {
            SkiTrail v = this;
            v.m_Link = link;
            return v;
        }

        /// <summary>The value with only the carried prop spacing (m_Spare bits 0-19) changed; each clamped to 0..PropSpacingMaxM, 0 = the
        /// kind's default. Bits 20-31 as read (T339; the spare rule).</summary>
        public SkiTrail WithPropSpacing(int gunM, int lightM)
        {
            int g = gunM < 0 ? 0 : gunM > PropSpacingMaxM ? PropSpacingMaxM : gunM;
            int l = lightM < 0 ? 0 : lightM > PropSpacingMaxM ? PropSpacingMaxM : lightM;
            SkiTrail v = this;
            v.m_Spare = (m_Spare & ~PropMask) | g | (l << PropLightShift);
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            byte kind = m_Kind;
            writer.Write(kind);
            byte rating = m_Rating;
            writer.Write(rating);
            writer.Write(m_Flags);
            writer.Write(m_StepCm);
            writer.Write(m_Source);    // remapped on load (Owner.cs:17)
            writer.Write(m_Link);
            writer.Write(m_Paid);
            writer.Write(m_Created);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Kind);
            reader.Read(out m_Rating);
            reader.Read(out m_Flags);
            reader.Read(out m_StepCm);
            reader.Read(out m_Source);  // -1 / out of range -> Entity.Null (Owner.cs:22)
            reader.Read(out m_Link);
            reader.Read(out m_Paid);
            reader.Read(out m_Created);
            reader.Read(out m_Spare);
        }
    }
}
