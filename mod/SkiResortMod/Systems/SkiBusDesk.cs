// SkiBusDesk: the one place where the hub and the bus system meet. The bus system sets Current in its OnCreate and clears it in its OnDestroy.
// Without one the hub shows no bus row and refuses the triggers. Main thread only.

using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal interface ISkiBusDesk
    {
        /// <summary>What is known of a Ski Bus Stop now. A read: the hub asks up to twice a second for a shown stop. False or Known false: nothing.</summary>
        bool TryCard(Entity stop, out SkiBusCard card);

        /// <summary>Buys or sells one bus of the stop: checks the count and the city's money, books the price, logs the answer.
        /// <paramref name="source"/>: who asked. False: refused, and nothing changed.</summary>
        bool ChangeBuses(Entity stop, bool buy, string source);

        /// <summary>The player chooses whose buses serve the stop: those of <paramref name="home"/>, or its own (Null). False: refused, and nothing changed.</summary>
        bool ChooseRoute(Entity stop, Entity home, string source);
    }

    internal static class SkiBusDesk
    {
        internal static ISkiBusDesk Current { get; set; }

        internal static bool TryCard(Entity stop, out SkiBusCard card)
        {
            card = SkiBusCard.Unknown;
            return Current != null && Current.TryCard(stop, out card) && card.Known;
        }
    }
}
