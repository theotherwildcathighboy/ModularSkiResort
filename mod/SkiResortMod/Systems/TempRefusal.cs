// TempRefusal: the mechanism PowerJoinRefusalSystem and StationFacingRefusalSystem share (the engine refs are in
// PowerJoinRefusalSystem's header). A refused Temp gets ErrorSeverity.Error in ValidationSystem.Components.m_ErrorMap, written between
// ValidationSystem and Components, so the preview turns red and the tool cannot apply. One refusal episode logs one line at its start
// (the caller's text) and one at its end.

using System.Collections.Generic;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class TempRefusal
    {
        /// <summary>Marks every refused entity Error in the map. AddError's rule (ValidationSystem.cs:1787-1798): keep a stronger severity
        /// (Cancel / CancelError).</summary>
        public static void MarkErrors(ValidationSystem.Components validation, List<Entity> refused)
        {
            if (refused.Count == 0)
                return;
            // ProcessValidationResultsJob writes the map. It must finish before the main thread touches it.
            validation.m_ErrorMapDeps.Complete();
            NativeHashMap<Entity, ErrorSeverity> map = validation.m_ErrorMap;
            for (int i = 0; i < refused.Count; i++)
            {
                Entity e = refused[i];
                if (map.TryGetValue(e, out ErrorSeverity have))
                {
                    if (have < ErrorSeverity.Error)
                        map[e] = ErrorSeverity.Error;
                }
                else
                {
                    map.Add(e, ErrorSeverity.Error);
                }
            }
        }

        /// <summary>One evaluation of the episode. Logs "{label}: refusal episode ended ..." when an episode ends; returns true when one
        /// starts (the caller writes its REFUSED line).</summary>
        public static bool Step(ref PowerJoinEpisode episode, bool refusing, string label)
        {
            switch (episode.Step(refusing))
            {
                case PowerJoinEpisode.Event.Started:
                    return true;
                case PowerJoinEpisode.Event.Ended:
                    Mod.Log.Info($"{label}: refusal episode ended after {episode.Evaluations} refusing evaluation(s)");
                    break;
            }
            return false;
        }
    }
}
