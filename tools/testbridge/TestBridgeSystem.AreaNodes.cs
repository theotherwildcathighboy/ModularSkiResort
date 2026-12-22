// Reshape one area of a placed building, to test how the area joins the sidewalk without a prefab change and a new game start.
//
// Op {op:"areanodes", id:"index:version" (the area), nodes:[[x,z], ...] (building space; omitted: read only), y (building space, default the
// first node's own height)}: replies with the area's nodes in building space, before and after. The next frame marks the area and the
// building's access markers Updated, so the
// game rebuilds the triangles, the lanes and the links. It changes the loaded city: use a copy.
// The mark must come from Modification1: this system runs in UIUpdate, and the clean-up of the same frame removes Updated before any
// Modification phase reads it.

using System;
using System.Collections.Generic;
using Game.Areas;
using Game.Common;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private readonly List<Entity> m_MarkUpdated = new List<Entity>();

        /// <summary>Modification1: the queued Updated marks.</summary>
        internal void TickMarkUpdated()
        {
            foreach (Entity e in m_MarkUpdated)
            {
                if (EntityManager.Exists(e))
                    EntityManager.AddComponent<Updated>(e);
            }
            m_MarkUpdated.Clear();
        }

        private JObject AreaNodesCommand(JObject args)
        {
            Entity area = ParseEntity((string)args["id"] ?? throw new ArgumentException("areanodes: id (the area, index:version)"));
            if (!EntityManager.HasBuffer<Node>(area) || !EntityManager.HasComponent<Owner>(area))
                throw new ArgumentException("areanodes: not an area of a building");
            Entity owner = EntityManager.GetComponentData<Owner>(area).m_Owner;
            Game.Objects.Transform transform = EntityManager.GetComponentData<Game.Objects.Transform>(owner);
            JObject reply = new JObject { ["owner"] = $"{owner.Index}:{owner.Version}", ["before"] = Local() };
            if (args["nodes"] is JArray nodes)
            {
                if (nodes.Count < 3)
                    throw new ArgumentException("areanodes: at least 3 nodes");
                DynamicBuffer<Node> buffer = EntityManager.GetBuffer<Node>(area);
                float y = (float?)args["y"] ?? math.rotate(math.inverse(transform.m_Rotation), buffer[0].m_Position - transform.m_Position).y;
                float elevation = buffer[0].m_Elevation;
                buffer.Clear();
                foreach (JToken n in nodes)
                    buffer.Add(new Node(transform.m_Position + math.rotate(transform.m_Rotation, new float3((float)n[0], y, (float)n[1])), elevation));
                m_MarkUpdated.Add(area);
                // The game re-links only the access markers that were linked to the old lanes: refresh them all.
                int markers = 0;
                if (EntityManager.HasBuffer<Game.Objects.SubObject>(owner))
                {
                    foreach (Game.Objects.SubObject sub in EntityManager.GetBuffer<Game.Objects.SubObject>(owner, true))
                    {
                        if (!EntityManager.HasComponent<Game.Routes.AccessLane>(sub.m_SubObject))
                            continue;
                        m_MarkUpdated.Add(sub.m_SubObject);
                        markers++;
                    }
                }
                reply["markers"] = markers;
                reply["after"] = Local();
            }
            return reply;

            JArray Local()
            {
                JArray list = new JArray();
                foreach (Node n in EntityManager.GetBuffer<Node>(area, true))
                {
                    float3 p = math.rotate(math.inverse(transform.m_Rotation), n.m_Position - transform.m_Position);
                    list.Add(new JArray(Math.Round(p.x, 2), Math.Round(p.y, 2), Math.Round(p.z, 2)));
                }
                return list;
            }
        }
    }
}
