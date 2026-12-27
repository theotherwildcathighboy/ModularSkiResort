// The machine check of the lift sounds (LiftSoundSystem.Debug.cs, reflection: the bridge does not reference the mod). Dev bridge code,
// never player code.
// Op {op:"sound", action:...}:
//   read  what should sound and what does: kinds (clip, state, volume), voices, near (the 12 nearest stations and cabins, on or not),
//         nearTowers (when the last carrier passed), playing (the Unity sources that hold our clip at our place: volume, virtual, level),
//         listenerLevel (everything that is heard now).
//   tune  {kind: a LiftSoundKind name, volume, pitch, maxM}: changes one kind until the game closes, for the table in LiftSoundRules.
//   mute  {on (true)}: all lift sounds off or on, to compare listenerLevel with and without them.
//   blast {x, y, z}: the bang of an avalanche blast alone at that point, without a slide (the city must run).

using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject SoundCommand(JObject args)
        {
            Type type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.LiftSoundSystem")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("LiftSoundSystem is not loaded (the mod is older than the lift sounds)");
            object system = World.GetExistingSystemManaged(type) ?? throw new InvalidOperationException("LiftSoundSystem is not registered");
            JObject Call(string method, params object[] with)
            {
                MethodInfo m = type.GetMethod(method, BindingFlags.Instance | BindingFlags.Public)
                    ?? throw new InvalidOperationException($"LiftSoundSystem has no {method}: this is a release build of the mod");
                return JObject.Parse((string)m.Invoke(system, with));
            }
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "read": return Call("DevRead");
                case "tune":
                    return Call("DevTune", (string)args["kind"] ?? throw new ArgumentException("sound tune: kind"), (float?)args["volume"] ?? -1f,
                                (float?)args["pitch"] ?? 0f, (float?)args["maxM"] ?? 0f);
                case "mute": return Call("DevMute", (bool?)args["on"] ?? true);
                case "blast":
                    MethodInfo blast = type.GetMethod("Blast", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new InvalidOperationException("LiftSoundSystem has no Blast: the mod is older than the avalanche blast");
                    var at = new Unity.Mathematics.float3((float?)args["x"] ?? throw new ArgumentException("sound blast: x"), (float?)args["y"] ?? 0f, (float?)args["z"] ?? throw new ArgumentException("sound blast: z"));
                    blast.Invoke(system, new object[] { at });
                    return new JObject { ["blastAt"] = new JArray(at.x, at.y, at.z) };
                default: throw new ArgumentException($"sound: unknown action {action} (read, tune, mute, blast)");
            }
        }
    }
}
