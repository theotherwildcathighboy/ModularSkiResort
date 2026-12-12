// Game 1.7: the player's district name scale (the district visibility panel's name size slider, 0.5..2, default 1). Vanilla keeps it
// in the city entity's DistrictVisibilitySetting buffer, one row per DistrictVisibilityType (Game.City/DistrictVisibilitySetting.cs,
// DistrictVisibilityUtils.GetScales at 1.7.0f1), and multiplies the district names by it (AreaBufferSystem.cs:543, :971). The run names and
// the plan labels follow the CityDistrict row. No city, no buffer or no row: 1 (vanilla's GetDefaultSetting). Read-only, main thread, a few
// rows: the label systems read it once per drawn frame. NamesShown (r124): the same row's mode, so "Marker only" hides the run names too.

using Colossal.Entities;   // EntityManager.TryGetBuffer
using Game.Areas;
using Game.City;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class VanillaNameScale
    {
        /// <summary>RunLabelRules.PlayerNameScale of the city district row's m_NameScale, or 1.</summary>
        public static float Read(EntityManager entityManager, Entity city)
        {
            if (city == Entity.Null || !entityManager.Exists(city) ||
                !entityManager.TryGetBuffer(city, isReadOnly: true, out DynamicBuffer<DistrictVisibilitySetting> settings))
                return 1f;
            for (int i = 0; i < settings.Length; i++)
            {
                if (settings[i].m_Type == DistrictVisibilityType.CityDistrict)
                    return RunLabelRules.PlayerNameScale(settings[i].m_NameScale);
            }
            return 1f;
        }

        /// <summary>The city district row's mode shows names (RunLabelRules.NamesShown; no city, buffer or row: shown, vanilla's
        /// GetDefaultSetting NameAndMarker).</summary>
        public static bool NamesShown(EntityManager entityManager, Entity city)
        {
            if (city == Entity.Null || !entityManager.Exists(city) ||
                !entityManager.TryGetBuffer(city, isReadOnly: true, out DynamicBuffer<DistrictVisibilitySetting> settings))
                return true;
            for (int i = 0; i < settings.Length; i++)
            {
                if (settings[i].m_Type == DistrictVisibilityType.CityDistrict)
                    return RunLabelRules.NamesShown((int)settings[i].m_Mode);
            }
            return true;
        }
    }
}
