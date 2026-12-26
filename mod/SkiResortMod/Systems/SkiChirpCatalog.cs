// The chirp catalog: two ChirperAccount prefabs ("Mountain Report", "Ski Patrol") and the 20 chirp prefabs,
// made in code. SkiChirpSystem calls Register in OnGamePreload, before the save's prefab list is resolved (GameManager.cs:1021-1028, the
// LiftLineIconAsset precedent), so a saved chirp finds its prefab by name on load. The names are SAVED (SkiChirpRules: "SkiChirp<Kind>",
// "SkiChirpAccount<Account>"): never rename; they are pinned in tools/shipped-prefabs.json "codeMade" (tools/freeze-shipped.ps1, gate tools/check-code-made.js). Registered every session, also with the
// Options toggle off, because saved chirps need them.
//   Accounts  ChirperAccount + Localization (the name, SkiResort.ChirpAccount[...]) + UIObject (the avatar SVG, which wins over the infoview
//             icon, ImageSystem.cs:61-68, ChirperUISystem.cs:318-345). m_InfoView MUST be set: a click on an account link reads it with no null
//             guard (ChirperUISystem.cs:308-311). It is copied from a vanilla ChirperAccount (TourismBoardChirperAccount first, else the first
//             with an infoview), so no infoview name is guessed. None found: no accounts, and the account chirps are not registered (one line).
//   Chirps    the account kinds are ServiceChirpPrefabs whose m_Account is ours (the vanilla shape; m_Account is read only on the trigger
//             path, CreateChirpSystem FindSender). The citizen kinds are plain ChirpPrefabs. Each has a RandomLocalization (the id) and a
//             RandomLikeCount (modest likes). We fire them directly (CreateChirpSystem queue, m_TriggerPrefab = the chirp prefab): the sender
//             is exactly what we pass and there is no 18,000-frame dedupe (CreateChirpSystem.cs:146-157, :217-230).
//   Locale    RandomLocalization reads its variant count from the ACTIVE dictionary when the prefab initializes. A player whose game runs
//             in another language has our en-US text only by the fallback merge, and that merge copies entries, not indexCounts
//             (LocalizationDictionary.MergeFrom, Colossal 1.6.2 decompile; unverified on 1.7). EnsureIndexCounts writes the missing counts into
//             the active dictionary first, so the variants roll there too.
// Icons: Icons/ChirpMountain.svg and Icons/ChirpPatrol.svg, deployed to SkiResortMod-icons/ (SkiResortMod.csproj, Icons\*.svg).

using System;
using System.Collections.Generic;
using Game.Prefabs;
using Game.SceneFlow;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace SkiResortMod.Systems
{
    internal static class SkiChirpCatalog
    {
        internal const string VanillaAccountFirst = "TourismBoardChirperAccount";
        internal static readonly string MountainIcon = "coui://ui-mods/" + LiftLineIconAsset.IconFolder + "/ChirpMountain.svg";
        internal static readonly string PatrolIcon = "coui://ui-mods/" + LiftLineIconAsset.IconFolder + "/ChirpPatrol.svg";

        internal static string IconOf(SkiChirpAccount a) => a == SkiChirpAccount.Patrol ? PatrolIcon : MountainIcon;

        /// <summary>The account's prefab entity, or Entity.Null.</summary>
        internal static Entity FindAccount(PrefabSystem prefabs, SkiChirpAccount a)
        {
            ChirperAccount p = FindAccountPrefab(prefabs, a);
            if (p != null && prefabs.TryGetEntity(p, out Entity e))
                return e;
            return Entity.Null;
        }

        /// <summary>The account's prefab, or null.</summary>
        private static ChirperAccount FindAccountPrefab(PrefabSystem prefabs, SkiChirpAccount a)
        {
            // PrefabID name-only: code-made (AddPrefab below: no asset, so no hash)
            return prefabs.TryGetPrefab(new PrefabID(nameof(ChirperAccount), SkiChirpRules.AccountPrefabName(a)), out PrefabBase p) ? p as ChirperAccount : null;
        }

        /// <summary>The chirp kind's prefab entity, or Entity.Null.</summary>
        internal static Entity FindChirp(PrefabSystem prefabs, SkiChirpKind k)
        {
            string type = SkiChirpRules.AccountOf(k) == SkiChirpAccount.None ? nameof(ChirpPrefab) : nameof(ServiceChirpPrefab);
            // PrefabID name-only: code-made (AddPrefab below: no asset, so no hash)
            if (prefabs.TryGetPrefab(new PrefabID(type, SkiChirpRules.PrefabName(k)), out PrefabBase p) && p != null &&
                prefabs.TryGetEntity(p, out Entity e))
                return e;
            return Entity.Null;
        }

        /// <summary>Adds the accounts and the chirps that are not there yet. <paramref name="report"/> is one log sentence. Returns the number
        /// of chirp kinds registered (17 when all is well; the citizen kinds alone when no vanilla infoview was found).</summary>
        internal static int Register(PrefabSystem prefabs, EntityManager em, out string report)
        {
            int patched = EnsureIndexCounts(out string locale);
            InfoviewPrefab infoview = FindVanillaInfoview(prefabs, em, out string from);
            var accounts = new Dictionary<SkiChirpAccount, ChirperAccount>(2);
            int added = 0, kinds = 0;
            var problems = new List<string>(2);
            if (infoview != null)
                foreach (SkiChirpAccount a in SkiChirpRules.Accounts)
                {
                    ChirperAccount account = FindAccountPrefab(prefabs, a) ?? MakeAccount(prefabs, a, infoview, ref added, problems);
                    if (account != null)
                        accounts[a] = account;
                }
            else
                problems.Add("no vanilla ChirperAccount with an infoview, so no accounts: the Mountain Report and Ski Patrol chirps are off");
            foreach (SkiChirpKind k in SkiChirpRules.Kinds)
            {
                if (FindChirp(prefabs, k) != Entity.Null)
                {
                    kinds++;
                    continue;
                }
                SkiChirpAccount a = SkiChirpRules.AccountOf(k);
                ChirpPrefab chirp;
                if (a == SkiChirpAccount.None)
                    chirp = ScriptableObject.CreateInstance<ChirpPrefab>();
                else
                {
                    if (!accounts.TryGetValue(a, out ChirperAccount account))
                        continue;
                    var service = ScriptableObject.CreateInstance<ServiceChirpPrefab>();
                    service.m_Account = account;
                    chirp = service;
                }
                chirp.name = SkiChirpRules.PrefabName(k);
                RandomLocalization text = chirp.AddComponent<RandomLocalization>();
                text.m_LocalizationID = SkiChirpRules.LocaleId(k);
                RandomLikeCount likes = chirp.AddComponent<RandomLikeCount>();
                // Modest likes: fewer people like a ski post than vanilla's default share, and it is news for a shorter time.
                likes.m_EducatedPercentage = 0.3f;
                likes.m_UneducatedPercentage = 0.2f;
                likes.m_RandomAmountFactor = new Unity.Mathematics.float2(0.01f, 0.2f);
                likes.m_GoViralFactor = new Unity.Mathematics.int2(10, 30);
                likes.m_ActiveDays = new Unity.Mathematics.float2(0.1f, 0.6f);
                likes.m_ContinuousFactor = 0.2f;
                if (prefabs.AddPrefab(chirp))
                {
                    added++;
                    kinds++;
                }
                else
                    problems.Add($"AddPrefab rejected {chirp.name}");
            }
            report = $"{kinds} of {SkiChirpRules.Kinds.Length} chirp kinds and {accounts.Count} of {SkiChirpRules.Accounts.Length} accounts ready " +
                     $"({added} added this time); account infoview from {from}; {locale}" +
                     (patched > 0 ? $" ({patched} variant counts written into the active dictionary)" : "") +
                     (problems.Count > 0 ? "; " + string.Join("; ", problems.ToArray()) : "");
            return kinds;
        }

        private static ChirperAccount MakeAccount(PrefabSystem prefabs, SkiChirpAccount a, InfoviewPrefab infoview, ref int added, List<string> problems)
        {
            var account = ScriptableObject.CreateInstance<ChirperAccount>();
            account.name = SkiChirpRules.AccountPrefabName(a);
            account.m_InfoView = infoview;
            Game.Prefabs.Localization name = account.AddComponent<Game.Prefabs.Localization>();
            name.m_LocalizationID = SkiChirpRules.AccountLocaleId(a);
            UIObject ui = account.AddComponent<UIObject>();
            ui.m_Icon = IconOf(a);
            if (!prefabs.AddPrefab(account))
            {
                problems.Add($"AddPrefab rejected {account.name}");
                return null;
            }
            added++;
            return account;
        }

        /// <summary>The infoview of a vanilla ChirperAccount: TourismBoardChirperAccount first, else the first one (by prefab index) that has one.</summary>
        private static InfoviewPrefab FindVanillaInfoview(PrefabSystem prefabs, EntityManager em, out string from)
        {
            from = "none";
            InfoviewPrefab first = null;
            int accounts = 0;
            using (EntityQuery q = em.CreateEntityQuery(ComponentType.ReadOnly<ChirperAccountData>(), ComponentType.ReadOnly<PrefabData>()))
            using (NativeArray<Entity> entities = q.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!prefabs.TryGetPrefab(em.GetComponentData<PrefabData>(entities[i]), out PrefabBase pb) || !(pb is ChirperAccount acc) ||
                        acc.m_InfoView == null || acc.name.StartsWith(SkiChirpRules.AccountPrefix, StringComparison.Ordinal))
                        continue;
                    accounts++;
                    if (acc.name == VanillaAccountFirst)
                    {
                        from = $"{acc.name} ({acc.m_InfoView.name})";
                        return acc.m_InfoView;
                    }
                    if (first == null)
                    {
                        first = acc.m_InfoView;
                        from = $"{acc.name} ({acc.m_InfoView.name}; {VanillaAccountFirst} not found)";
                    }
                }
            }
            if (first == null)
                from = $"none ({accounts} vanilla accounts with an infoview)";
            return first;
        }

        /// <summary>Writes each chirp id's variant count into the active dictionary when it lacks it (a game in another language: the fallback
        /// merge copies entries, not indexCounts). The count is the active dictionary's own when it has one. Returns the number written.</summary>
        internal static int EnsureIndexCounts(out string report)
        {
            report = "locale unknown";
            var lm = GameManager.instance?.localizationManager;
            if (lm?.activeDictionary == null)
                return 0;
            Dictionary<string, int> counts = lm.activeDictionary.indexCounts;
            int written = 0, missingText = 0;
            foreach (SkiChirpKind k in SkiChirpRules.Kinds)
            {
                string id = SkiChirpRules.LocaleId(k);
                if (!lm.activeDictionary.ContainsID(id + ":0"))
                    missingText++;
                if (counts.ContainsKey(id))
                    continue;
                counts[id] = SkiChirpRules.Variants(k);
                written++;
            }
            report = $"locale {lm.activeDictionary.localeID}" + (missingText > 0 ? $", {missingText} chirp kinds without text" : ", every chirp kind has text");
            return written;
        }
    }
}
