// tools/testbridge/TestBridgeSystem.HubData.cs - what the hub gets, and the resort stars.
// {op: "hubData", name: "resortStars"}: any raw hub binding by its name as JSON (SkiResortHubUISystem.DumpBindingJson). The hub must be open, and on
//   the page that reads it. Read-only.
// {op: "stars", action: "read" (default) | "set", stars: 0..5}: set saves that many stars on every ski area, so the next check (at most 512 frames of
//   running game) gives back what an area has earned, with its chirp. A test of the chirp and of the saved number, never player code.
using System;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JToken HubData(string name)
        {
            Type t = FindTypeByName("SkiResortMod.Systems.SkiResortHubUISystem") ?? throw new InvalidOperationException("SkiResortHubUISystem is not loaded");
            object sys = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("SkiResortHubUISystem is not registered");
            string json = (string)t.GetMethod("DumpBindingJson").Invoke(sys, new object[] { name });
            return json == null ? null : JToken.Parse(json);
        }

        private JObject HubDataCommand(JObject args)
        {
            string name = (string)args["name"] ?? throw new ArgumentException("hubData: name is missing, for example resortStars");
            return new JObject
            {
                ["frame"] = m_Simulation.frameIndex, ["name"] = name,
                ["data"] = HubData(name) ?? throw new InvalidOperationException($"hubData: '{name}' has sent nothing yet, or there is no such binding: open the hub on its page"),
            };
        }

        private JObject StarsCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            Type t = FindTypeByName("SkiResortMod.Systems.ResortStarSystem") ?? throw new InvalidOperationException("the mod has no ResortStarSystem (older than 1.2)");
            object sys = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("ResortStarSystem is not registered");
            if (action == "set")
                t.GetMethod("DevSet").Invoke(sys, new object[] { (int?)args["stars"] ?? throw new ArgumentException("stars set: stars is missing (0 to 5)") });
            else if (action != "read")
                throw new ArgumentException($"stars: action '{action}' is not read or set");
            return new JObject { ["frame"] = m_Simulation.frameIndex, ["areas"] = JToken.Parse((string)t.GetMethod("DevRead").Invoke(sys, null)) };
        }

        // {op: "goals", action: "read" (default) | "turn", reached: 0..3}: turn ends the season of the goals with that many of them reached. The next check
        // (at most 512 frames of simulation) makes the new set, with the reward.
        private JObject GoalsCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            Type t = FindTypeByName("SkiResortMod.Systems.SeasonGoalSystem") ?? throw new InvalidOperationException("the mod has no SeasonGoalSystem (older than 1.2)");
            object sys = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("SeasonGoalSystem is not registered");
            if (action == "turn")
                t.GetMethod("DevTurn").Invoke(sys, new object[] { (int?)args["reached"] ?? throw new ArgumentException("goals turn: reached is missing (0 to 3)") });
            else if (action != "read")
                throw new ArgumentException($"goals: action '{action}' is not read or turn");
            return new JObject { ["frame"] = m_Simulation.frameIndex, ["areas"] = JToken.Parse((string)t.GetMethod("DevRead").Invoke(sys, null)) };
        }
    }
}
