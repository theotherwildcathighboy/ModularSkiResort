// Where the ops of one mod join the bridge. Each method here is partial and empty: with a folder like Ski/ in the build its body runs, and
// without one the C# compiler drops the calls. The files of the general part name no mod, and test-bridge-scripts.mjs checks it. A bridge
// for another mod: leave Ski/ out (dotnet build -p:BridgeSki=false) and add a folder with bodies for the methods it needs.

using System.Collections.Generic;
using Game;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>An op the general switch does not know. Leave result null for a name that is not yours either.</summary>
        partial void RunExtra(string op, JObject args, ref JObject result);

        /// <summary>Every frame, after the general part.</summary>
        partial void TickExtra();

        /// <summary>Every frame in Modification1: the place for events that vanilla reads in a later Modification phase.</summary>
        partial void TickModificationExtra();

        internal void TickModification() => TickModificationExtra();

        /// <summary>The bridge goes away: free what the extra ops hold.</summary>
        partial void ReleaseExtra();

        /// <summary>Op "why" for one citizen: more keys for the reply, more words for its text.</summary>
        partial void WhyPersonExtra(Entity citizen, Entity household, bool tourist, List<string> words, JObject reply);

        /// <summary>Op "why" for the people on the way to a place: more keys, and a part of the sentence.</summary>
        partial void WhyCrowdExtra(List<Entity> citizens, ref string words, JObject reply);

        /// <summary>A word for a building of the mod ("a ski building"), for what a car's driver does there. Null = nothing special.</summary>
        partial void PlaceKindExtra(Entity building, ref string kind);

        /// <summary>Op "perf": the namespace whose systems modSystems and systemCost take when the call names none.</summary>
        partial void PerfNamespaceExtra(ref string prefix);

        /// <summary>Op "perf": an action of the mod.</summary>
        partial void PerfExtra(string action, JObject args, ref JObject result);

        /// <summary>Op "saveat": the number its `transferring` waits for, now. Null = no such number in this build.</summary>
        partial void SaveAtCountExtra(ref int? count);
    }

    public sealed partial class Mod
    {
        /// <summary>Systems that the extra ops need in the update order.</summary>
        static partial void RegisterExtra(UpdateSystem updateSystem);
    }
}
