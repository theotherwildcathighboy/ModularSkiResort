// tools/testbridge/TestBridgeSystem.Labels.cs - the `labels` op (r48): the ground labels' state without a screenshot. Reads, by
// reflection, SkiRunLabelSystem (trail names: drawn last frame, hidden last frame as too narrow for their trail, StateText) and
// ResortPlanLabelSystem (the planner's labels: drawn last frame, StateText). Read-only.
using System;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject LabelsCommand()
        {
            var result = new JObject();
            foreach (string name in new[] { "SkiRunLabelSystem", "ResortPlanLabelSystem" })
            {
                Type type = FindTypeByName("SkiResortMod.Systems." + name);
                object system = type == null ? null : World.GetExistingSystemManaged(type);
                if (system == null)
                {
                    result[name] = null;
                    continue;
                }
                var row = new JObject();
                foreach (string property in new[] { "LastDrawn", "LastNarrow" })
                {
                    PropertyInfo p = type.GetProperty(property, BindingFlags.Instance | BindingFlags.Public);
                    if (p != null)
                        row[property] = JToken.FromObject(p.GetValue(system));
                }
                MethodInfo state = type.GetMethod("StateText", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                if (state != null)
                    row["state"] = (string)state.Invoke(system, null);
                result[name] = row;
            }
            return result;
        }
    }
}
