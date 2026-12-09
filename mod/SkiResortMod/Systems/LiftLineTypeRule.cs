// LiftLineTypeRule - the lift type the lift tool uses, as the hub shows it (r31, contract 95: liftLine.type, the dock's Type row).
// The tool gets a preset type from a hub tile or a lift's Edit (LiftLineToolSystem.TryActivate). The tool opened by its key has no preset:
// it takes the type of the first station the player picks. So the shown type is the line's type once a base is picked, else the preset,
// else none ("": no chip lit, the tool takes any station).
// Pure (no game types): BindingBatch LiftTypeTests runs it headless with the real SkiCatalog types.

namespace SkiResortMod.Systems
{
    internal static class LiftLineTypeRule
    {
        /// <summary>The LiftTypeDef.Id the hub shows for the lift tool. <paramref name="lineType"/> is the type of the picked base station
        /// (null before the first pick), <paramref name="preset"/> the type the tool was started with (null when opened by its key).</summary>
        internal static string ShownTypeId(LiftTypeDef lineType, LiftTypeDef preset)
        {
            if (lineType != null)
                return lineType.Id ?? string.Empty;
            return preset != null ? preset.Id ?? string.Empty : string.Empty;
        }
    }
}
