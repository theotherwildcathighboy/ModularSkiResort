// Pure rules of a skier's ability (1.1 S2, docs/research/1.1/PLAN-1.1.md "S2 Ability, lines, snowboarders, Ski School"; W9, W10; layout
// review LAYOUT-REVIEW.md 3.8). SkiCarrierSystem and SkiLiftTicketSystem apply them; tests/LiftBatch SkiAbilityTests (SA-1..SA-12, incl.
// the multi-season simulation SA-9) pin them.
//   Skill        one number per skier, SkillPerTier points per tier: 0..999 green, 1000..1999 blue, 2000..2999 black, 3000..3999 double
//                black. The tier is the skill's thousands (SkiCarrierRules.Tier*); the rest is how far into the tier the skier is.
//   Start        a stable hash of the citizen (SkiCarrierRules.SkierHash: Citizen.m_PseudoRandom + m_BirthDay, both saved by vanilla; never
//                the Entity, whose index changes at load, R0b LQ2: 0 of 100 kept theirs) into the approved mix green 20 / blue 60 / black 15
//                / double black 5. The same hash bits as S1a's TierOf, spread inside the tier: an adult with no lessons has exactly S1a's
//                tier (SA-1), so S2 changes nothing for them. The elderly are nudged a little lower (AgeNudge; est). Nothing saved for the
//                start: it is rebuilt from the hash at every use.
//   Who (T331)   the mix depends on who the citizen is (MixOf, the same hash bits in each mix, so a skier keeps its place in the crowd):
//                adults and the elderly who did not grow up here: the mix above (unchanged); resident children and teens who moved here:
//                MixYouthResident (green 45 / blue 50 / black 5); tourist children and teens: MixYouthTourist (35 / 45 / 19 / 1); a
//                resident who grew up here (born in the city while a resort existed: the Local bit on SkiAbility, set at birth by
//                SkiNewbornSystem) at ANY age: MixLocal (85 / 15), so the Ski School carries them up over their life. Children and teens
//                learn faster (YouthLessonScale): a mid-green local with a lesson every season is high blue as an adult and black about two
//                seasons later; one with a lesson every other season stays blue (SA-13, the life simulation).
//   Progress     lesson points, saved per resident in SkiAbility.m_Skill (row 22), added to the start. A lesson adds LessonGain points,
//                fewer the better the skier is (none at LessonCeiling: lessons make good black skiers at most, never experts); a second
//                lesson in the same season adds RepeatShare of that (SkiAbility.m_SeasonKey holds the season of the last one). So the
//                skill rises over the seasons, not in one week. Tourists keep no progress (their lessons leave town with them).
//   Run choice   a soft preference, never a refusal (PLAN "plausibility over rules"): SkiRunGraphRules.PickRoute / PickTop keep their
//                classes (a route back to a lift first, the ability's ceiling = one band above the tier, the easiest route home as the
//                fallback) and pick inside the first class by RouteWeight = ceiling x crowd x novelty instead of uniformly. Seeded from the
//                skier hash and the frame window (PickSeed): no saved RNG, and a new lap draws again.
//   The line     SkiCarrierRules.LineFor by the tier (lane, turn width and length, speed, the lean cap 15 / 19 / 23 / 25 deg), then LineOf:
//                the speed moves with the skill inside the tier (SpeedSpan), and boarders ride wider, longer turns (BoardAmpScale,
//                BoardWaveScale), still inside the usable width (|lane| + amplitude <= 1).
//   Boarders     SkiCarrierRules.BoardOf(hash): BoarderShare (25 %, W10, est) of skiers board, by a hash flag that no lesson and no
//                birthday changes: a skier never comes back as a snowboarder (SA-7).
// Pure file: System, System.Collections.Generic, Unity.Mathematics and SkiCarrierRules (Burst-safe scalar members).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiAbilityRules
    {
        /// <summary>Skill points per tier: tier = skill / SkillPerTier.</summary>
        public const int SkillPerTier = 1000;
        /// <summary>The highest skill (the top of double black).</summary>
        public const int SkillMax = SkiCarrierRules.TierCount * SkillPerTier - 1;

        /// <summary>The age groups as Game.Citizens.CitizenAge numbers them (Child 0, Teen 1, Adult 2, Elderly 3; decompile 1.7.0f1
        /// Game.Citizens/CitizenAge.cs). The pure file keeps its own copy; SkiCarrierSystem casts the game's enum.</summary>
        public const byte AgeChild = 0, AgeTeen = 1, AgeAdult = 2, AgeElderly = 3;

        /// <summary>The start nudge by age group, skill points (est, unverified), applied to the adult mix only (adults and the elderly who
        /// did not grow up here): the elderly lower. Adults 0, so an adult with no lessons keeps S1a's tier. Children and teens have their
        /// own mixes since T331 (MixYouthResident, MixYouthTourist), so their nudge is 0.</summary>
        public static readonly int[] AgeNudge = { 0, 0, 0, -250 };

        /// <summary>Who the skier is, for the start mix (MixOf). MovedIn: a resident (or commuter) who did not grow up here, and any
        /// citizen-less creature. Tourist: Citizen.m_State has CitizenFlags.Tourist. Local: a resident born in the city while a resort
        /// existed (SkiAbility.FlagLocal).</summary>
        public const byte OriginMovedIn = 0, OriginTourist = 1, OriginLocal = 2;

        /// <summary>Resident children and teens who moved here, cumulative: green 45 / blue 50 / black 5 / double black 0 (est, owner
        /// direction 2026-12-04).</summary>
        public static readonly float[] MixYouthResident = { 0.45f, 0.95f, 1.00f, 1.00f };
        /// <summary>Tourist children and teens, cumulative: green 35 / blue 45 / black 19 / double black 1 (est: families who travel to
        /// ski bring children who ski).</summary>
        public static readonly float[] MixYouthTourist = { 0.35f, 0.80f, 0.99f, 1.00f };
        /// <summary>Residents who grew up here, at any age, cumulative: green 85 / blue 15 (est). Lessons, not the hash, make them better
        /// skiers over their life.</summary>
        public static readonly float[] MixLocal = { 0.85f, 1.00f, 1.00f, 1.00f };

        /// <summary>Children and teens learn faster: their lesson points are this multiple of an adult's (est). With it a mid-green local
        /// with a lesson every season turns black about two seasons into adulthood (SA-13).</summary>
        public const float YouthLessonScale = 1.5f;

        /// <summary>The points of a season's first lesson for a skier at skill 0, before the slowdown (est): a green adult in the middle of
        /// the tier (500) turns blue after about two seasons with one lesson each (400 points: owner verdict, DECISIONS 763, halves the 1.1 draft's four).</summary>
        public const int LessonGain = 400;
        /// <summary>The skill at which a lesson adds nothing: lessons lift a skier to the top of black at most, never into double black.</summary>
        public const int LessonCeiling = 3 * SkillPerTier;
        /// <summary>A second lesson in the same season adds this share of a first one (the practice comes with the season).</summary>
        public const float RepeatShare = 0.5f;
        /// <summary>The most progress points a resident can hold (the whole range: a child that took lessons and then grew up).</summary>
        public const int ProgressMax = SkillMax + 1;

        /// <summary>The speed inside a tier: from (1 - SpeedSpan) at the tier's bottom to (1 + SpeedSpan) at its top, on top of
        /// SkiCarrierRules.LineFor's own +-10 % draw. A lesson shows a little in the speed before the tier changes.</summary>
        public const float SpeedSpan = 0.05f;
        /// <summary>Boarders' turns (est, unverified): a little wider and longer than a skier's of the same tier (linked C-turns).</summary>
        public const float BoardAmpScale = 1.15f, BoardWaveScale = 1.1f;

        // Route weights (RouteWeight). The band a skier enjoys is its tier + 1 (SlopeBand: 1 green .. 4 double black). The weights are steep
        // on purpose: in a resort that offers every band at a top, the picks by band land within 5 points of the mix (SA-5), because skiers
        // spend most of their day on runs of their own level. The crowd and novelty spread them among the runs of that level.
        /// <summary>Weight of a run at the skier's own level.</summary>
        public const float WeightLevel = 1f;
        /// <summary>Weight of a run one band easier, two bands easier, three or more easier.</summary>
        public const float WeightEasier1 = 0.06f, WeightEasier2 = 0.02f, WeightEasier3 = 0.006f;
        /// <summary>Weight of a run one band above (the ceiling): from CeilingLow at the bottom of the tier to CeilingHigh at its top, so a
        /// skier close to the next tier tries the harder runs more often.</summary>
        public const float CeilingLow = 0.02f, CeilingHigh = 0.14f;
        /// <summary>The load (mean skiers on the run / its comfortable capacity) at which a run's weight halves.</summary>
        public const float CrowdKnee = 1f;
        /// <summary>A run never drops below this share for crowding (soft: a full run can still be picked).</summary>
        public const float CrowdFloor = 0.1f;
        /// <summary>The run the skier skied last gets this share: skiers vary their runs among the ones that fit.</summary>
        public const float NoveltyRepeat = 0.4f;
        /// <summary>A top transfer (T317) weighs this share of a run of the same band: it costs another ride, so fewer skiers take it.</summary>
        public const float TransferShare = 0.5f;
        /// <summary>No fitting route weighs less than this (a soft preference never becomes a refusal).</summary>
        public const float WeightMin = 1e-3f;
        /// <summary>The frame window of the pick seed (4,096 frames, about 68 s of movement): a skier's next lap draws a new pick.</summary>
        public const int SeedWindowShift = 12;

        // ================================================================ skill

        /// <summary>The tier of a skill (SkiCarrierRules.Tier*), clamped.</summary>
        public static byte TierOf(int skill) => (byte)math.clamp(skill / SkillPerTier, 0, SkiCarrierRules.TierCount - 1);

        /// <summary>How far into its tier a skill is, [0, 1).</summary>
        public static float FracOf(int skill)
        {
            int s = math.clamp(skill, 0, SkillMax);
            return (s - TierOf(s) * SkillPerTier) / (float)SkillPerTier;
        }

        /// <summary>The hash's place in the mix before the age nudge: the tier of S1a's TierOf (the same bits, the same cumulative mix),
        /// spread evenly inside the tier.</summary>
        public static int BaseSkill(uint hash) => BaseSkill(hash, SkiCarrierRules.MixCumulative);

        /// <summary>The hash's place in a cumulative mix (one entry per tier, the last 1), spread evenly inside the tier. A tier with no
        /// share is never drawn. The same hash bits as S1a's TierOf in every mix.</summary>
        public static int BaseSkill(uint hash, float[] cumulative)
        {
            float u = (hash >> 8) * (1f / 16777216f);
            float lo = 0f;
            for (int t = 0; t < SkiCarrierRules.TierCount; t++)
            {
                float hi = cumulative[t];
                if (u < hi || t == SkiCarrierRules.TierCount - 1)
                {
                    float frac = hi > lo ? (u - lo) / (hi - lo) : 0f;
                    int inTier = math.clamp((int)(frac * SkillPerTier), 0, SkillPerTier - 1);
                    return t * SkillPerTier + inTier;
                }
                lo = hi;
            }
            return SkillMax;
        }

        /// <summary>True for the age groups that use the youth mixes and learn faster (children and teens).</summary>
        public static bool IsYouth(byte ageGroup) => ageGroup == AgeChild || ageGroup == AgeTeen;

        /// <summary>The cumulative start mix of a skier by age group and origin (OriginMovedIn / OriginTourist / OriginLocal).</summary>
        public static float[] MixOf(byte ageGroup, byte origin)
        {
            if (origin == OriginLocal)
                return MixLocal;
            if (IsYouth(ageGroup))
                return origin == OriginTourist ? MixYouthTourist : MixYouthResident;
            return SkiCarrierRules.MixCumulative;
        }

        /// <summary>The origin from the citizen's facts: a tourist (CitizenFlags.Tourist) is a tourist even with a Local bit; a citizen with
        /// SkiAbility.FlagLocal grew up here; everyone else moved here.</summary>
        public static byte OriginOf(bool tourist, bool local) => tourist ? OriginTourist : local ? OriginLocal : OriginMovedIn;

        /// <summary>A new citizen (the frame it is created, before Game.Citizens.CitizenInitializeSystem) is a baby born here when its
        /// m_BirthDay is 0 (BirthSystem; an immigrant carries its age-group code 1-4 there), it is a child and it is no tourist or commuter.
        /// SkiNewbornSystem marks it Local.</summary>
        public static bool IsNewborn(short birthDayAtCreation, byte ageGroup, bool touristOrCommuter) =>
            birthDayAtCreation == 0 && ageGroup == AgeChild && !touristOrCommuter;

        /// <summary>The starting skill of a resident who moved here (OriginMovedIn): see the three-argument form.</summary>
        public static int StartSkill(uint hash, byte ageGroup) => StartSkill(hash, ageGroup, OriginMovedIn);

        /// <summary>The starting skill of a skier with no lesson progress: see the four-argument form.</summary>
        public static int StartSkill(uint hash, byte ageGroup, byte origin) => StartSkill(hash, ageGroup, origin, 0);

        /// <summary>The starting skill: the hash's place in the mix of the age group and origin (MixOf), plus the age nudge on the adult
        /// mix (AgeAdult = no nudge, so an adult who did not grow up here keeps S1a's tier). Aging never undoes lessons (T331 review): the
        /// nudge applies only to a skier with no lesson <paramref name="progress"/>, so a resident who learned keeps every earned tier when
        /// it turns elderly. The other age steps never lower the start (child to teen: the same mix; teen to adult: the adult mix lies at or
        /// above both youth mixes for every hash; grew up here: one mix at every age; SA-15 checks all of them).</summary>
        public static int StartSkill(uint hash, byte ageGroup, byte origin, int progress)
        {
            float[] mix = MixOf(ageGroup, origin);
            int nudge = progress <= 0 && origin != OriginLocal && !IsYouth(ageGroup) && ageGroup < AgeNudge.Length ? AgeNudge[ageGroup] : 0;
            return math.clamp(BaseSkill(hash, mix) + nudge, 0, SkillMax);
        }

        /// <summary>The skill a skier skis with: the start plus the saved lesson progress, clamped to the range.</summary>
        public static int Effective(int start, int progress) => math.clamp(start + math.max(0, progress), 0, SkillMax);

        /// <summary>The skill a skier skis with from its facts: StartSkill (by age group, origin and progress) plus the progress.</summary>
        public static int SkillOf(uint hash, byte ageGroup, byte origin, int progress) =>
            Effective(StartSkill(hash, ageGroup, origin, progress), progress);

        /// <summary>The tier a skier skis with (hash, age group, lesson progress), for a resident who moved here.</summary>
        public static byte TierOf(uint hash, byte ageGroup, int progress) => TierOf(SkillOf(hash, ageGroup, OriginMovedIn, progress));

        // ================================================================ lessons (Ski School)

        /// <summary>The points one lesson adds to a skier at this effective skill: LessonGain slowing to 0 at LessonCeiling; RepeatShare of
        /// that for a second lesson in the same season; YouthLessonScale times that for a child or teen. Never negative, and never past
        /// LessonCeiling (a youth lesson adds at most 0.2 of the room left below it).</summary>
        public static int LessonPoints(int effective, bool sameSeason, byte ageGroup = AgeAdult)
        {
            float left = math.saturate(1f - math.max(0, effective) / (float)LessonCeiling);
            float gain = LessonGain * left * (sameSeason ? RepeatShare : 1f) * (IsYouth(ageGroup) ? YouthLessonScale : 1f);
            return math.max(0, (int)math.round(gain));
        }

        /// <summary>One lesson: the new progress (m_Skill) after a lesson in season <paramref name="seasonKey"/>, for a skier who starts at
        /// <paramref name="start"/> and holds <paramref name="progress"/> from earlier lessons, the last in <paramref name="lastSeason"/>
        /// (0 = none), taken in age group <paramref name="ageGroup"/> (children and teens learn faster). The progress never falls and stays
        /// within ProgressMax.</summary>
        public static int AfterLesson(int start, int progress, int lastSeason, int seasonKey, byte ageGroup = AgeAdult)
        {
            int p = math.clamp(progress, 0, ProgressMax);
            bool same = lastSeason != 0 && lastSeason == seasonKey;
            int add = LessonPoints(Effective(start, p), same, ageGroup);
            return math.min(ProgressMax, p + add);
        }

        // ================================================================ practice (T332, DECISIONS 770)

        /// <summary>The points of one ski day for a skier at skill 0, before the slowdown (est): about a tenth of a first lesson, so a
        /// resident who skis visibly moves within a play session while lessons stay the bigger step.</summary>
        public const int PracticeGain = 40;
        /// <summary>The skill at which a ski day adds nothing: practice alone lifts a skier to the middle of black at most (est).</summary>
        public const int PracticeCeiling = 2 * SkillPerTier + SkillPerTier / 2;
        /// <summary>The most practice points one season adds (est): below one first lesson (LessonGain), so practice never outruns the school.</summary>
        public const int PracticeSeasonCap = 120;
        /// <summary>SkiAbility.m_Spare holds the practice of the last season skied: season key x PracticePack + points that season (0 = none).</summary>
        public const int PracticePack = 1024;

        /// <summary>The points of one ski day at this effective skill: PracticeGain slowing to 0 at PracticeCeiling, YouthLessonScale for a
        /// child or teen. Never negative, never past PracticeCeiling (a day adds at most 0.024 of the room left below it).</summary>
        public static int PracticePoints(int effective, byte ageGroup)
        {
            float left = math.saturate(1f - math.max(0, effective) / (float)PracticeCeiling);
            float gain = PracticeGain * left * (IsYouth(ageGroup) ? YouthLessonScale : 1f);
            return math.max(0, (int)math.round(gain));
        }

        /// <summary>The practice already gained in <paramref name="seasonKey"/> from a packed m_Spare (0 when the spare holds another season,
        /// nothing, or a value no build of this rule wrote).</summary>
        public static int PracticeThisSeason(int spare, int seasonKey)
        {
            if (spare <= 0 || seasonKey <= 0 || spare / PracticePack != seasonKey)
                return 0;
            return math.min(spare % PracticePack, PracticeSeasonCap);
        }

        /// <summary>One completed ski day: the new progress (m_Skill), and in <paramref name="newSpare"/> the new packed practice of the
        /// season. The day adds PracticePoints, at most what is left of PracticeSeasonCap this season. The progress never falls and stays
        /// within ProgressMax. A season key of 0 or less (unknown) adds nothing and keeps the spare.</summary>
        public static int AfterPractice(int start, int progress, int spare, int seasonKey, byte ageGroup, out int newSpare)
        {
            int p = math.clamp(progress, 0, ProgressMax);
            newSpare = spare;
            if (seasonKey <= 0 || seasonKey > int.MaxValue / PracticePack - 1)
                return p;
            int used = PracticeThisSeason(spare, seasonKey);
            int add = math.min(PracticePoints(Effective(start, p), ageGroup), PracticeSeasonCap - used);
            if (add <= 0)
                return p;
            newSpare = seasonKey * PracticePack + used + add;
            return math.min(ProgressMax, p + add);
        }

        // ================================================================ the line

        /// <summary>The skier's line from its skill: SkiCarrierRules.LineFor by the tier, the speed moved by the place inside the tier, and a
        /// boarder's wider, longer turns (the lane shrinks so |lane| + amplitude stays within 1).</summary>
        public static SkiLine LineOf(int skill, uint hash)
        {
            SkiLine line = SkiCarrierRules.LineFor(TierOf(skill), hash);
            line.SpeedMps *= 1f + SpeedSpan * (2f * FracOf(skill) - 1f);
            if (line.Board != SkiCarrierRules.BoardNone)
            {
                line.AmpFrac = math.min(0.95f, line.AmpFrac * BoardAmpScale);
                float room = 1f - line.AmpFrac;
                line.LaneFrac = math.clamp(line.LaneFrac, -room, room);
                line.WaveM *= BoardWaveScale;
            }
            return line;
        }

        // ================================================================ run choice

        /// <summary>The ceiling weight of a run of this band (SlopeBand: 0 flat, 1 green .. 4 double black; negative = unrated, read as
        /// blue) for a skier of this skill: WeightLevel at its level, the Easier weights below, CeilingLow..CeilingHigh one band above (by
        /// the place inside the tier), 0 above the ceiling (outside PickRoute's fitting class anyway).</summary>
        public static float CeilingWeight(int skill, sbyte band)
        {
            int b = band < 0 ? 2 : math.max(1, (int)band);   // flat reads as green: an easy way along
            int d = b - (TierOf(skill) + 1);
            if (d >= 2)
                return 0f;
            if (d == 1)
                return math.lerp(CeilingLow, CeilingHigh, FracOf(skill));
            if (d == 0)
                return WeightLevel;
            if (d == -1)
                return WeightEasier1;
            return d == -2 ? WeightEasier2 : WeightEasier3;
        }

        /// <summary>The crowd factor of a run at this load (mean skiers / comfortable capacity): 1 empty, 0.5 at CrowdKnee, CrowdFloor at
        /// the least.</summary>
        public static float CrowdFactor(float load)
        {
            float x = math.max(0f, load) / CrowdKnee;
            return math.max(CrowdFloor, 1f / (1f + x * x));
        }

        /// <summary>The weight of one route for PickRoute / PickTop: ceiling x crowd x novelty, at least WeightMin for a route the skier
        /// can ski (a ceiling weight above 0).</summary>
        public static float RouteWeight(int skill, sbyte band, float load, bool skiedLast)
        {
            float c = CeilingWeight(skill, band);
            if (c <= 0f)
                return 0f;
            float w = c * CrowdFactor(load) * (skiedLast ? NoveltyRepeat : 1f);
            return math.max(WeightMin, w);
        }

        /// <summary>A top transfer's weight: its home band's ceiling weight x TransferShare (its line is not long: PickTop drops busy ones).</summary>
        public static float TransferWeight(int skill, sbyte homeBand)
        {
            float c = CeilingWeight(skill, homeBand);
            return c <= 0f ? 0f : math.max(WeightMin, c * TransferShare);
        }

        /// <summary>The pick seed: the skier hash, the frame window and a salt per pick site (top, junction hop, replan). Deterministic from
        /// saved values: no RNG is saved, and the next lap (thousands of frames later) draws again.</summary>
        public static uint PickSeed(uint skierHash, uint frame, uint salt) =>
            math.hash(new uint3(skierHash, frame >> SeedWindowShift, salt ^ 0x5EEDu));

        /// <summary>A weighted pick among the indices whose <paramref name="eligible"/> is true: index i with probability w[i] / sum over the
        /// seed. -1 when no eligible index has a weight above 0.</summary>
        public static int WeightedPick(IReadOnlyList<float> weights, System.Func<int, bool> eligible, int count, uint seed)
        {
            double total = 0;
            for (int i = 0; i < count; i++)
                if (eligible(i))
                    total += W(weights, i);
            if (!(total > 0))
                return -1;
            double u = ((math.hash(new uint2(seed, 0xA5A5u)) >> 8) * (1.0 / 16777216.0)) * total;
            int last = -1;
            for (int i = 0; i < count; i++)
            {
                if (!eligible(i))
                    continue;
                double w = W(weights, i);
                if (w <= 0)
                    continue;
                last = i;
                if (u < w)
                    return i;
                u -= w;
            }
            return last;
        }

        private static double W(IReadOnlyList<float> weights, int i) =>
            weights == null || i >= weights.Count ? 1.0 : math.max(0f, weights[i]);
    }
}
