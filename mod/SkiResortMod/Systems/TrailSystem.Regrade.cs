// A built trail regraded to an easier rating: the ground along its own line, nothing else. The solve is TrailRegradeRules.cs (pure), the
// terrain write TrailSystem.TrackEarth.cs, the offer and its preview TrailStrokeToolSystem.Regrade.cs.
// The trail keeps its line, its width, its kind and its snow. The rating follows the ground (the terrain epoch). The price is the earth's
// (PipeEarthworks.Cost). It is not refunded with the trail, because the ground stays. One undo step takes ground and money back.
// Log: one "[regrade]" line per apply or refusal. Engine notes: EngineNotes/TrailRegrade.md

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>The TerrainKey of the last regrade. Until it moves on, the heights are still the old ones, so no trail gets an offer.</summary>
        private int m_RegradedTerrain = int.MinValue;

        /// <summary>The trail can be regraded: a groomed or natural trail that rates by its ground (no band kept from an old run), without park
        /// features. Its rating in <paramref name="band"/>.</summary>
        internal bool CanRegrade(Entity e, out SlopeBand band)
        {
            band = SlopeBand.Flat;
            if (!IsLiveTrail(e) || TerrainKey == m_RegradedTerrain)
                return false;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(e);
            if ((t.m_Kind != TrailRules.TrailGroomed && t.m_Kind != TrailRules.TrailNatural) || (t.m_Flags & TrailRules.FlagPark) != 0 || FeaturesOf(e).Length > 0 ||
                TrailEditRules.PinnedBand(t.m_Flags, t.m_Rating, out SlopeBand _))
                return false;
            return RateRing(ShapeOf(e), out band, out float _);
        }

        /// <summary>Queues a solved regrade at the price the player saw, for the next PostTool.</summary>
        internal void RequestRegrade(Entity trail, RegradeResult solved, int cost, string source) =>
            m_Requests.Add(new Request { Op = Op.Regrade, Target = trail, Regrade = solved, Index = cost, Source = source });

        private void ApplyRegrade(Entity e, RegradeResult solved, int cost, string source)
        {
            if (!IsLiveTrail(e) || solved == null || !solved.Ok)
            {
                Refuse("NOTHING", 0, $"[regrade] {SkiLog.Ent(e)} is not a live trail", source);
                return;
            }
            if (!TrailRules.CanPay(CityMoney, cost))
            {
                Refuse("REFUSE_MONEY", cost, $"[regrade] {SkiLog.Ent(e)}: it costs {cost}, the city has {CityMoney}", source);
                return;
            }
            var step = new UndoStep { What = "regrade", Charged = TrailRules.ChargedForCost(cost) };
            Snapshot snap = Take(e);
            GradeMsg why = WriteRegrade(solved.Raster, step, out string line);
            if (!why.IsEmpty)
            {
                SayGrade(why);
                Mod.Log.Info($"{Tag} [regrade] NOT DONE {SkiLog.Ent(e)}: {line} ({source})");
                return;
            }
            TryPay(cost, out _);   // CanPay passed above
            step.Changed.Add(new KeyValuePair<Entity, Snapshot>(e, snap));
            PushUndo(step);
            m_RegradedTerrain = TerrainKey;
            Version++;
            Notice(cost > 0 ? "EDITED" : "EDITED_FREE", cost, solved.Band, solved.P);
            Mod.Log.Info($"{Tag} [regrade] {SkiLog.Ent(e)}: now {solved.Band} (S {solved.S * 100f:F1} %, P {solved.P * 100f:F1} %), {solved.LengthM:F0} m of trail " +
                         $"changed, charged {cost}; {line} ({source})");
        }
    }
}
