// Serializable lesson progress of one RESIDENT citizen (1.1 S2, PLAN-1.1 "S2 Ability, lines, snowboarders, Ski School"; "New persisted
// types" row 22; layout review LAYOUT-REVIEW.md 3.8; precedent SkiSeasonPass on households since 1.0.0).
// Why saved: a skier's starting ability is rebuilt from the citizen hash at every use (SkiAbilityRules.StartSkill: Citizen.m_PseudoRandom +
// m_BirthDay, saved by vanilla, and the age group), but what lessons taught a citizen cannot be rebuilt. The ski school's lesson counts are
// per area and month (ledger, history), the daily lesson roll hashes the household's entity index (SkiMoneyRules.LessonRoll), which
// changes at every load (R0b LQ2), and whether the citizen skied on a given day is not saved anywhere. So the progress is its own type.
// Who gets it: SkiLiftTicketSystem adds it to a resident who took a paid lesson (never to a tourist: their progress leaves town with them).
// T331: SkiNewbornSystem adds it, with FlagLocal and no progress, to a citizen born in the city while a resort of ours exists ("grew up
// here": nothing vanilla saves tells a newborn from a young immigrant, see that file). T332: SkiCarrierSystem adds or raises it once per
// completed ski day of a resident (practice, SkiAbilityRules.AfterPractice), so every resident who skis carries one. A citizen without it
// skis with its starting ability.
// A build that does not know the type skips it cleanly (ComponentSerializer.cs:51-73, the SkiTrackPack precedent): a 1.0.x load or a
// mod-less load drops the progress and the Local bit (G-U names it); the citizen keeps everything vanilla saves.
// Layout v1 (14 bytes): version (u8), m_Skill (i32: lesson and practice progress in SkiAbilityRules skill points, 1000 = one tier, never below 0),
// m_Flags (u8: bit 0 FlagLocal (T331); the rest reserved, 0 in 1.1; candidates: a chosen board or skis, injured), m_SeasonKey (i32: SkiMoneyRules season key of the last
// lesson, 0 = none), m_Spare (i32: T332 the packed practice of the last season skied; 0 = none).
// SPARE RULE (layout review P3): a later build gives m_Flags bits or m_Spare a meaning WITHOUT a version bump. So every writer reads the
// whole value and changes only its own fields (WithLesson below); never a fresh value over an existing one. Gate: SaveBatch SL-AB and
// tools/check-spare-rule.js. This layout never changes; a new field is a new type. Never rename the type or move its namespace without
// [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiAbility, SkiResortMod")]
    public struct SkiAbility : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>Lesson progress, skill points (SkiAbilityRules.SkillPerTier per tier). Added to the starting ability.</summary>
        public int m_Skill;

        /// <summary>Flag bits. Bit 0 = FlagLocal (T331). The other bits are reserved, 0 in 1.1: keep as read.</summary>
        public byte m_Flags;

        /// <summary>m_Flags bit 0 (T331): the citizen grew up here, born in the city while a resort of ours existed (SkiNewbornSystem).
        /// SkiAbilityRules.MixLocal is its start mix at every age.</summary>
        public const byte FlagLocal = 1;

        /// <summary>True when the citizen grew up here (FlagLocal).</summary>
        public bool Local => (m_Flags & FlagLocal) != 0;

        /// <summary>Season key (SkiMoneyRules.SeasonKeyOfDate) of the last lesson; 0 = none.</summary>
        public int m_SeasonKey;

        /// <summary>T332: the practice of the last season skied, packed (SkiAbilityRules.PracticePack: season key x 1024 + points that
        /// season; 0 = none). Written only through WithPractice.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW value (a citizen that has none): no progress, no lesson yet.</summary>
        public static SkiAbility New()
        {
            return new SkiAbility { m_Skill = 0, m_Flags = 0, m_SeasonKey = 0, m_Spare = 0, m_Version = CurrentVersion };
        }

        /// <summary>The value with only the lesson fields changed (spare rule: flags and spare kept as read).</summary>
        public SkiAbility WithLesson(int skill, int seasonKey)
        {
            SkiAbility v = this;
            v.m_Skill = skill;
            v.m_SeasonKey = seasonKey;
            return v;
        }

        /// <summary>The value with only the practice fields changed (T332): m_Skill and the packed season practice in m_Spare (spare rule:
        /// flags and the lesson season kept as read).</summary>
        public SkiAbility WithPractice(int skill, int spare)
        {
            SkiAbility v = this;
            v.m_Skill = skill;
            v.m_Spare = spare;
            return v;
        }

        /// <summary>The value with FlagLocal set (spare rule: every other field and bit kept as read).</summary>
        public SkiAbility WithLocal()
        {
            SkiAbility v = this;
            v.m_Flags = (byte)(v.m_Flags | FlagLocal);
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Skill);
            byte flags = m_Flags;
            writer.Write(flags);
            writer.Write(m_SeasonKey);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Skill);
            reader.Read(out m_Flags);
            reader.Read(out m_SeasonKey);
            reader.Read(out m_Spare);
        }
    }
}
