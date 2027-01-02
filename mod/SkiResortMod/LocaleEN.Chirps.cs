// English text of the ski areas' vanilla chirps and the two Chirper accounts.
// Registered in Mod.OnLoad with localizationManager.AddSource("en-US", new ChirpLocaleEN()), a source of its own so the chirp text and its
// variant counts stay in one place.
// Keys: "SkiResort.Chirp[<Kind>]:0..n-1" (SkiChirpRules.LocaleId; the game rolls one variant per chirp) and "SkiResort.ChirpAccount[<Account>]"
// (the account's name). ReadEntries also writes indexCounts[id] = n, derived from the keys (SkiChirpRules.IndexCounts): RandomLocalization
// reads the count once, when the prefab initializes (RandomLocalization.cs:24-51, 1.7.0f1). {LINK_1} is the chirp's one target (a lift, a
// ski area's Welcome Sign, a district, a street or a citizen), drawn as a link; index 0 is the sender.
// Rules (tools/check-chirps.js, preflight CHIRPS): 2-3 variants per kind and exactly SkiChirpRules.Variants of them; no digit outside
// {LINK_1}; no em dash; at most 140 characters; "trail", never "run" as a noun; plain sentences in US English; no phrasal verbs and no
// marketing words (check-ste). tools/export-locale.js reads the initializer in Entries() as text: literals only.

using System.Collections.Generic;
using Colossal;
using SkiResortMod.Systems;

namespace SkiResortMod
{
    public sealed class ChirpLocaleEN : IDictionarySource
    {
        private static Dictionary<string, string> Entries()
        {
            return new Dictionary<string, string>
            {
                // --- Accounts (ChirperAccount names) ---------------------------------------------------------------------------
                { "SkiResort.ChirpAccount[Mountain]", "Mountain Report" },
                { "SkiResort.ChirpAccount[Patrol]", "Ski Patrol" },

                // --- 1. A lift stops: no power. A rider of that lift sends (NoPowerRider), else Ski Patrol. {LINK_1} = the lift. ----
                { "SkiResort.Chirp[NoPowerRider]:0", "Stuck on {LINK_1}. Power's out. Nice view, at least." },
                { "SkiResort.Chirp[NoPowerRider]:1", "{LINK_1} stopped. Did someone forget the power bill?" },
                { "SkiResort.Chirp[NoPowerRider]:2", "Been in line at {LINK_1} forever, and now the power's out. Great." },
                { "SkiResort.Chirp[NoPowerPatrol]:0", "{LINK_1} has no power. We'll start it again as soon as the power is back." },
                { "SkiResort.Chirp[NoPowerPatrol]:1", "{LINK_1} is closed until the power comes back. Sorry!" },

                // --- 2. Opening day. Mountain Report; {LINK_1} = the ski area. Guns: the area opens on made snow only. ----------------
                { "SkiResort.Chirp[SeasonOpen]:0", "{LINK_1} is open for the season! Hope you waxed your skis." },
                { "SkiResort.Chirp[SeasonOpen]:1", "Opening day at {LINK_1}! The lifts are running. #openingday" },
                { "SkiResort.Chirp[SeasonOpen]:2", "The ski season starts today at {LINK_1}. See you on the first chair." },
                { "SkiResort.Chirp[SeasonOpenGuns]:0", "Opening day at {LINK_1}, thanks to the snow guns. Now we need the real stuff. #thinksnow" },
                { "SkiResort.Chirp[SeasonOpenGuns]:1", "{LINK_1} is open on man-made snow. More trails will open once it snows for real." },

                // --- 3. Record day. Mountain Report; {LINK_1} = the ski area. --------------------------------------------------------
                { "SkiResort.Chirp[RecordDay]:0", "Busiest day ever at {LINK_1}. Thanks for coming, everyone!" },
                { "SkiResort.Chirp[RecordDay]:1", "New record at {LINK_1}! We've never seen this many skiers." },
                { "SkiResort.Chirp[RecordDay]:2", "{LINK_1} just broke its record for skiers in a day. Sorry about the lift lines!" },

                // --- 4. Powder day (city-wide, the area with the most powder). Mountain Report; {LINK_1} = the ski area. -------------
                { "SkiResort.Chirp[PowderFresh]:0", "Fresh snow at {LINK_1} this morning. #powderday" },
                { "SkiResort.Chirp[PowderFresh]:1", "It snowed overnight at {LINK_1}. Expect a crowd at the first chair." },
                { "SkiResort.Chirp[PowderFresh]:2", "New snow at {LINK_1}. Get here before it's all tracked out." },
                { "SkiResort.Chirp[PowderDeep]:0", "Knee-deep powder at {LINK_1} today! #powderday" },
                { "SkiResort.Chirp[PowderDeep]:1", "So much new snow at {LINK_1}. Half the city just called in sick." },
                { "SkiResort.Chirp[PowderDeep]:2", "That was some storm. {LINK_1} is all powder today." },

                // --- 5. New lift. Mountain Report; {LINK_1} = the lift (NewLift) or the ski area (NewLifts: two or more that day). ---
                { "SkiResort.Chirp[NewLift]:0", "{LINK_1} is open! Who wants the first ride?" },
                { "SkiResort.Chirp[NewLift]:1", "{LINK_1} is ready for its first skiers." },
                { "SkiResort.Chirp[NewLift]:2", "Brand-new lift! {LINK_1} opens today. See you in line." },
                { "SkiResort.Chirp[NewLifts]:0", "New lifts at {LINK_1} today! Which one are you riding first?" },
                { "SkiResort.Chirp[NewLifts]:1", "{LINK_1} opened more lifts today. Shorter lines, we hope." },

                // --- 6. A local reaches Advanced. Kid: a household adult sends, {LINK_1} = the kid. Else the skier, {LINK_1} = the area.
                { "SkiResort.Chirp[LocalUpKid]:0", "Our kid {LINK_1} skis black trails now and is already faster than me." },
                { "SkiResort.Chirp[LocalUpKid]:1", "{LINK_1} skied a black trail today! I could barely watch." },
                { "SkiResort.Chirp[LocalUpKid]:2", "Feels like yesterday that {LINK_1} was on the bunny hill. Today it was a black trail!" },
                { "SkiResort.Chirp[LocalUp]:0", "I learned to ski at {LINK_1} as a kid. Today I skied my first black trail." },
                { "SkiResort.Chirp[LocalUp]:1", "Finally skied a black trail at {LINK_1}! My legs are still shaking." },
                { "SkiResort.Chirp[LocalUp]:2", "First black trail at {LINK_1} today. Only fell twice." },

                // --- 7. One chirp per avalanche, its most serious fact. {LINK_1} = the ski area. -------------------------
                // Skiers hurt (Ski Patrol). The patrol releases them at its building or the base station; vanilla files the ambulance request.
                { "SkiResort.Chirp[AvalancheHurt]:0", "An avalanche hit skiers at {LINK_1}. We got the injured down the mountain, and they need an ambulance." },
                { "SkiResort.Chirp[AvalancheHurt]:1", "Avalanche at {LINK_1}. Some skiers are hurt and need an ambulance." },
                { "SkiResort.Chirp[AvalancheHurt]:2", "Skiers are hurt after an avalanche at {LINK_1}. Please keep the roads free for the ambulance." },
                // Debris on the area's own road (Mountain Report): no new ski days until a crew clears it.
                { "SkiResort.Chirp[AvalancheCutOff]:0", "Avalanche debris is blocking the road to {LINK_1}. Nobody new can get here until it's cleared." },
                { "SkiResort.Chirp[AvalancheCutOff]:1", "The road to {LINK_1} is under avalanche debris. If you're already up here, keep skiing." },
                // A large or historic avalanche, size 4 or 5 (Ski Patrol). The debris lies for 1 to 3 days.
                { "SkiResort.Chirp[AvalancheLarge]:0", "An avalanche buried part of {LINK_1}. Some trails will be closed for a day or more." },
                { "SkiResort.Chirp[AvalancheLarge]:1", "We're digging out after a big avalanche at {LINK_1}. It will take a day or more." },
                // Debris on another road (Mountain Report): cars slowed until cleared.
                { "SkiResort.Chirp[AvalancheRoad]:0", "An avalanche near {LINK_1} left debris on a road. Slow down there until it's cleared." },
                { "SkiResort.Chirp[AvalancheRoad]:1", "Drive carefully near {LINK_1}. There's avalanche debris on the road." },

                // Outside the ski areas (Mountain Report). {LINK_1} = the district or the street. Buildings: destroyed or damaged, one or more.
                { "SkiResort.Chirp[AvalancheBuildings]:0", "An avalanche hit {LINK_1} and caused damage. Please stay away from the slope." },
                { "SkiResort.Chirp[AvalancheBuildings]:1", "Avalanche damage at {LINK_1}. Please keep the roads free for the crews." },
                { "SkiResort.Chirp[AvalancheStreet]:0", "Avalanche debris on {LINK_1}. Expect slow traffic until the road is cleared." },
                { "SkiResort.Chirp[AvalancheStreet]:1", "Taking {LINK_1} today? Watch out for avalanche debris on the road." },

                // --- The area got one more resort star (Mountain Report). {LINK_1} = the ski area. ----
                { "SkiResort.Chirp[ResortStar]:0", "{LINK_1} just earned another star. Thank you, skiers!" },
                { "SkiResort.Chirp[ResortStar]:1", "Another star for {LINK_1}! Best news all week." },
                { "SkiResort.Chirp[ResortStar]:2", "{LINK_1} earned a new star today. The whole team is proud." },
                { "SkiResort.Chirp[SeasonGoals]:0", "All three season goals reached at {LINK_1}. What a winter!" },
                { "SkiResort.Chirp[SeasonGoals]:1", "We hit every goal this season at {LINK_1}. See you on opening day!" },
                { "SkiResort.Chirp[SeasonGoals]:2", "Every single goal for the season, done. Nice work, {LINK_1}!" },

                // --- 8. The evening sweep is over and every patroller is home (Ski Patrol). {LINK_1} = the ski area. ----
                { "SkiResort.Chirp[PatrolAllClear]:0", "Last patroller is off the mountain at {LINK_1}. All clear, good night!" },
                { "SkiResort.Chirp[PatrolAllClear]:1", "Evening sweep done at {LINK_1}. Everyone's off the mountain. Good night!" },
                { "SkiResort.Chirp[PatrolAllClear]:2", "Swept every trail at {LINK_1}. Nobody left up there. All clear." },
                // The patrol is home, but the sweep did not cover every open trail (no patroller for some by design): no "all clear".
                { "SkiResort.Chirp[PatrolSweepPartial]:0", "The evening sweep at {LINK_1} is done, but we didn't get to every trail." },
                { "SkiResort.Chirp[PatrolSweepPartial]:1", "More trails than patrollers at {LINK_1} tonight. We couldn't sweep them all." },
            };
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            Dictionary<string, string> entries = Entries();
            if (indexCounts != null)
                SkiChirpRules.IndexCounts(entries.Keys, indexCounts);
            return entries;
        }

        public void Unload()
        {
        }
    }
}
