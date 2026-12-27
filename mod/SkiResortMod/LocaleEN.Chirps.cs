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
                { "SkiResort.Chirp[NoPowerRider]:0", "We are stuck at {LINK_1}. No power means no lift." },
                { "SkiResort.Chirp[NoPowerRider]:1", "{LINK_1} stopped. Did someone forget the power bill?" },
                { "SkiResort.Chirp[NoPowerRider]:2", "I am in line at {LINK_1} and nothing moves. The power is out." },
                { "SkiResort.Chirp[NoPowerPatrol]:0", "{LINK_1} is stopped because it has no power. It opens again when the power returns." },
                { "SkiResort.Chirp[NoPowerPatrol]:1", "{LINK_1} has no power. The lift is closed for now." },

                // --- 2. Opening day. Mountain Report; {LINK_1} = the ski area. Guns: the area opens on made snow only. ----------------
                { "SkiResort.Chirp[SeasonOpen]:0", "{LINK_1} is open for the season. Wax your skis and come early." },
                { "SkiResort.Chirp[SeasonOpen]:1", "It is opening day at {LINK_1}! The lifts are running and the snow is good." },
                { "SkiResort.Chirp[SeasonOpen]:2", "The ski season starts today at {LINK_1}. See you on the first chair." },
                { "SkiResort.Chirp[SeasonOpenGuns]:0", "It is opening day at {LINK_1}. The snow guns made the snow, so ski only on the open trails." },
                { "SkiResort.Chirp[SeasonOpenGuns]:1", "{LINK_1} opens today on made snow. More trails open when the real snow comes." },

                // --- 3. Record day. Mountain Report; {LINK_1} = the ski area. --------------------------------------------------------
                { "SkiResort.Chirp[RecordDay]:0", "This is the busiest day ever at {LINK_1}. Thank you, skiers!" },
                { "SkiResort.Chirp[RecordDay]:1", "{LINK_1} has never seen this many skiers. It is a record day." },
                { "SkiResort.Chirp[RecordDay]:2", "{LINK_1} set a new record today. The lines are long, but nobody minds." },

                // --- 4. Powder day (city-wide, the area with the most powder). Mountain Report; {LINK_1} = the ski area. -------------
                { "SkiResort.Chirp[PowderFresh]:0", "There is fresh snow on {LINK_1} this morning. #powderday" },
                { "SkiResort.Chirp[PowderFresh]:1", "It snowed in the night at {LINK_1}. The first chair is going to be busy." },
                { "SkiResort.Chirp[PowderFresh]:2", "{LINK_1} has new snow today. Ski early, because it goes fast." },
                { "SkiResort.Chirp[PowderDeep]:0", "{LINK_1} has deep powder today. The snow is up to our knees. #powderday" },
                { "SkiResort.Chirp[PowderDeep]:1", "There is so much new snow on {LINK_1} that nobody in this city is at work today." },
                { "SkiResort.Chirp[PowderDeep]:2", "A huge storm left deep snow on {LINK_1}. Get there early." },

                // --- 5. New lift. Mountain Report; {LINK_1} = the lift (NewLift) or the ski area (NewLifts: two or more that day). ---
                { "SkiResort.Chirp[NewLift]:0", "{LINK_1} is open. Who wants the first ride on the new lift?" },
                { "SkiResort.Chirp[NewLift]:1", "{LINK_1} is ready for its first skiers." },
                { "SkiResort.Chirp[NewLift]:2", "The new lift {LINK_1} opens today. That means less walking and more skiing." },
                { "SkiResort.Chirp[NewLifts]:0", "{LINK_1} has new lifts today. The mountain just got bigger." },
                { "SkiResort.Chirp[NewLifts]:1", "{LINK_1} opened more lifts today. More trails to try." },

                // --- 6. A local reaches Advanced. Kid: a household adult sends, {LINK_1} = the kid. Else the skier, {LINK_1} = the area.
                { "SkiResort.Chirp[LocalUpKid]:0", "Our kid {LINK_1} skis black trails now and is already faster than me." },
                { "SkiResort.Chirp[LocalUpKid]:1", "{LINK_1} skied a black trail today and wants to do it again. We are so proud." },
                { "SkiResort.Chirp[LocalUpKid]:2", "{LINK_1} was born here and learned to ski here. Today our kid skied a black trail." },
                { "SkiResort.Chirp[LocalUp]:0", "I learned to ski at {LINK_1} as a kid. Today I skied my first black trail." },
                { "SkiResort.Chirp[LocalUp]:1", "Today I skied a black trail at {LINK_1} for the first time. It took a few seasons, but I did it." },
                { "SkiResort.Chirp[LocalUp]:2", "Years of practice at {LINK_1}, and now the black trails are mine." },

                // --- 7. One chirp per avalanche, its most serious fact. {LINK_1} = the ski area. -------------------------
                // Skiers hurt (Ski Patrol). The patrol releases them at its building or the base station; vanilla files the ambulance request.
                { "SkiResort.Chirp[AvalancheHurt]:0", "An avalanche caught skiers at {LINK_1}. The patrol brought the injured skiers down, and they wait for an ambulance." },
                { "SkiResort.Chirp[AvalancheHurt]:1", "Avalanche at {LINK_1}. Some skiers are hurt. They wait at the patrol post for an ambulance." },
                { "SkiResort.Chirp[AvalancheHurt]:2", "Skiers are hurt after an avalanche at {LINK_1}. Please keep the roads free for the ambulance." },
                // Debris on the area's own road (Mountain Report): no new ski days until a crew clears it.
                { "SkiResort.Chirp[AvalancheCutOff]:0", "Avalanche debris lies on the road to {LINK_1}. New skiers cannot come until the road is clear." },
                { "SkiResort.Chirp[AvalancheCutOff]:1", "The road to {LINK_1} is under avalanche debris. Skiers on the mountain can stay, but no new skiers can arrive." },
                // A large or historic avalanche, size 4 or 5 (Ski Patrol). The debris lies for 1 to 3 days.
                { "SkiResort.Chirp[AvalancheLarge]:0", "An avalanche buried part of {LINK_1}. Some trails stay closed for a day or more." },
                { "SkiResort.Chirp[AvalancheLarge]:1", "The ski patrol at {LINK_1} clears the snow of an avalanche. It takes a day or more." },
                // Debris on another road (Mountain Report): cars slowed until cleared.
                { "SkiResort.Chirp[AvalancheRoad]:0", "An avalanche near {LINK_1} left debris on a road. Cars drive slowly there until the plows clear it." },
                { "SkiResort.Chirp[AvalancheRoad]:1", "Drive with care near {LINK_1}: avalanche debris on the road slows the cars until it is plowed." },

                // Outside the ski areas (Mountain Report). {LINK_1} = the district or the street. Buildings: destroyed or damaged, one or more.
                { "SkiResort.Chirp[AvalancheBuildings]:0", "An avalanche came down on {LINK_1} and did damage there. Please stay away from the slope." },
                { "SkiResort.Chirp[AvalancheBuildings]:1", "Avalanche damage at {LINK_1}. Please keep the roads free for the crews." },
                { "SkiResort.Chirp[AvalancheStreet]:0", "An avalanche left debris on {LINK_1}. Cars drive slowly there until the plows clear it." },
                { "SkiResort.Chirp[AvalancheStreet]:1", "Drive with care on {LINK_1}: avalanche debris slows the cars until it is plowed." },

                // --- The area got one more resort star (Mountain Report). {LINK_1} = the ski area. ----
                { "SkiResort.Chirp[ResortStar]:0", "{LINK_1} has one more resort star. Thank you, skiers!" },
                { "SkiResort.Chirp[ResortStar]:1", "One more star for {LINK_1}. More tourists hear about the mountain now." },
                { "SkiResort.Chirp[ResortStar]:2", "{LINK_1} earned a new star today. The whole team is proud." },
                { "SkiResort.Chirp[SeasonGoals]:0", "All three season goals reached at {LINK_1}. What a winter!" },
                { "SkiResort.Chirp[SeasonGoals]:1", "Three goals set, three goals reached. See you on opening morning at {LINK_1}!" },
                { "SkiResort.Chirp[SeasonGoals]:2", "Word gets around: {LINK_1} reached every goal of the season." },

                // --- 8. The evening sweep is over and every patroller is home (Ski Patrol). {LINK_1} = the ski area. ----
                { "SkiResort.Chirp[PatrolAllClear]:0", "All clear at {LINK_1}. The last patroller is off the mountain. Good night." },
                { "SkiResort.Chirp[PatrolAllClear]:1", "The evening sweep at {LINK_1} is over, and the patrol is home. All clear." },
                { "SkiResort.Chirp[PatrolAllClear]:2", "All clear: the patrol at {LINK_1} is home after the last sweep of the day." },
                // The patrol is home, but the sweep did not cover every open trail (no patroller for some by design): no "all clear".
                { "SkiResort.Chirp[PatrolSweepPartial]:0", "The patrol at {LINK_1} is home after the evening sweep. Some open trails were not swept tonight." },
                { "SkiResort.Chirp[PatrolSweepPartial]:1", "The evening sweep at {LINK_1} is over. Not every open trail had a patroller tonight." },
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
