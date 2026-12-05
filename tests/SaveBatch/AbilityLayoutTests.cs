// SL-AB (1.1 S2): a resident's lesson progress on the citizen and the spare rule (layout review P3). See the Program.cs header.
//   SL-AB1 the row is v1 (14 bytes: m_Skill i32, m_Flags u8, m_SeasonKey i32, m_Spare i32), the LAST row, right after the T5 Converted row
//          (PLAN-1.1 "New persisted types" row 22).
//   SL-AB2 save + reload keeps the progress, every flag bit, the season key and the spare byte for byte (a later build's values survive).
//   SL-AB3 New writes zeros only; WithLesson changes only m_Skill and m_SeasonKey (flags and spare kept as read).
//   SL-AB4 a lesson on a value that a later build wrote (flags and spare set) keeps them: read-modify-write through the pure rules.
//   SL-AB5 (T331) the Local bit (m_Flags bit 0, SkiNewbornSystem) survives a reload and later lessons; WithLocal keeps everything else.
//   SL-AB6 (T332) a practice day (WithPractice) writes only m_Skill and the packed season practice (m_Spare); both survive a reload and a lesson.

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class AbilityLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiAbility");
            if (!C(row != null, "SL-AB1", "no SkiAbility row in SaveLayouts.All"))
                return;
            C(row.Short == "Ability" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 14 &&
              row.Current.Appended == "m_Skill:i32 m_Flags:u8 m_SeasonKey:i32 m_Spare:i32", "SL-AB1",
              "Ability is one IComponentData layout of 14 bytes: m_Skill:i32 m_Flags:u8 m_SeasonKey:i32 m_Spare:i32 (PLAN-1.1 row 22)");
            int at = Array.IndexOf(SaveLayouts.All, row);
            C(at == SaveLayouts.All.Length - 1 && at == Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiConverted") + 1, "SL-AB1",
              "the S2 row appends right after the T5 Converted row");

            // SL-AB2: every field nonzero, every flag bit set
            var src = new SkiAbility { m_Skill = 1234, m_Flags = 0xFF, m_SeasonKey = 20271, m_Spare = -77 };
            SkiAbility back = RoundTrip(src, out int bytes);
            C(bytes == 14, "SL-AB2", "Serialize wrote " + bytes + " bytes, want 14");
            C(back.m_Skill == 1234 && back.m_Flags == 0xFF && back.m_SeasonKey == 20271 && back.m_Spare == -77 &&
              back.m_Version == SkiAbility.CurrentVersion, "SL-AB2", "progress, flags, season or spare did not come back after save + reload");

            // SL-AB3: New and WithLesson
            SkiAbility fresh = SkiAbility.New();
            C(fresh.m_Skill == 0 && fresh.m_Flags == 0 && fresh.m_SeasonKey == 0 && fresh.m_Spare == 0 && fresh.m_Version == SkiAbility.CurrentVersion,
              "SL-AB3", "New wrote more than zeros");
            SkiAbility later = back.WithLesson(1500, 20281);
            C(later.m_Skill == 1500 && later.m_SeasonKey == 20281 && later.m_Flags == 0xFF && later.m_Spare == -77, "SL-AB3",
              "WithLesson changed the flags or the spare");

            // SL-AB4: one lesson through the pure rule on a later build's value keeps its flags and spare
            int start = SkiAbilityRules.StartSkill(0xDEADBEEFu, SkiAbilityRules.AgeAdult);
            int next = SkiAbilityRules.AfterLesson(start, back.m_Skill, back.m_SeasonKey, 20281);
            SkiAbility touched = back.WithLesson(next, 20281);
            C(touched.m_Flags == 0xFF && touched.m_Spare == -77 && touched.m_Skill >= back.m_Skill && touched.m_SeasonKey == 20281, "SL-AB4",
              "a lesson on a later build's value lost its flags or spare, or lowered the progress");
            SkiAbility again = RoundTrip(touched, out _);
            C(again.m_Flags == 0xFF && again.m_Spare == -77 && again.m_Skill == touched.m_Skill, "SL-AB4", "the touched value did not survive a reload");

            // SL-AB5 (T331): the Local bit (m_Flags bit 0, a baby born here) on a new value survives a reload and every later lesson; WithLocal
            // keeps every other field and bit; no layout change (a spare use inside v1)
            SkiAbility baby = SkiAbility.New().WithLocal();
            C(baby.Local && baby.m_Flags == SkiAbility.FlagLocal && baby.m_Skill == 0 && baby.m_SeasonKey == 0 && baby.m_Spare == 0, "SL-AB5",
              "a newborn's value is the Local bit and zeros");
            SkiAbility babyBack = RoundTrip(baby, out int babyBytes);
            C(babyBytes == 14 && babyBack.Local && babyBack.m_Flags == SkiAbility.FlagLocal, "SL-AB5", "the Local bit did not come back after save + reload");
            SkiAbility learned = babyBack.WithLesson(SkiAbilityRules.AfterLesson(500, 0, 0, 20281, SkiAbilityRules.AgeChild), 20281);
            C(learned.Local && learned.m_Skill > 0, "SL-AB5", "a lesson dropped the Local bit");
            SkiAbility other = back.WithLocal();
            C(other.m_Flags == 0xFF && other.m_Skill == back.m_Skill && other.m_SeasonKey == back.m_SeasonKey && other.m_Spare == back.m_Spare, "SL-AB5",
              "WithLocal changed another field or bit");

            // SL-AB6 (T332): a practice day writes only m_Skill and the packed season practice in m_Spare; the Local bit and the lesson season
            // survive it, and the packed practice survives a reload and a later lesson
            int prog = SkiAbilityRules.AfterPractice(500, learned.m_Skill, learned.m_Spare, 2031, SkiAbilityRules.AgeTeen, out int packed);
            SkiAbility practiced = learned.WithPractice(prog, packed);
            C(practiced.Local && practiced.m_SeasonKey == learned.m_SeasonKey && practiced.m_Skill > learned.m_Skill &&
              SkiAbilityRules.PracticeThisSeason(practiced.m_Spare, 2031) == practiced.m_Skill - learned.m_Skill, "SL-AB6",
              "a practice day changed the flags or the lesson season, or lost its points");
            SkiAbility practicedBack = RoundTrip(practiced, out _);
            SkiAbility afterLesson = practicedBack.WithLesson(practicedBack.m_Skill + 100, 2031);
            C(practicedBack.m_Spare == practiced.m_Spare && afterLesson.m_Spare == practiced.m_Spare && afterLesson.Local, "SL-AB6",
              "the packed practice did not survive a reload or a lesson");
            Program.Info("SL-AB Ability v" + row.Current.Number + " = " + row.Current.Bytes + " B; progress, season, flags (Local bit) and spare (practice) kept across reload");
        }

        private static SkiAbility RoundTrip(SkiAbility v, out int bytes)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            var r = new ByteReader(w.Bytes);
            var back = new SkiAbility();
            back.Deserialize(r);
            return back;
        }
    }
}
