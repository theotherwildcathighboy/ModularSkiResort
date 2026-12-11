// TextLabelMesh: the game's TextMeshPro text mesh -> one Mesh per atlas page, as OverlayRenderSystem.GetTextRenderItems /
// FillMeshFromTMPMeshInfo (:706-735, :674-698) build theirs. The plan labels (ResortPlanLabelSystem) and the run names (SkiRunLabelSystem)
// built them with the same code. The material per atlas stays in each system (its own name, queue and log lines). Main thread.

using System;
using TMPro;
using UnityEngine;

namespace SkiResortMod.Systems
{
    internal static class TextLabelMesh
    {
        /// <summary>Lays out <paramref name="text"/> on the shared TMP object (no rich text, centered, <paramref name="color"/>) and calls
        /// <paramref name="addPart"/> with each page's mesh, its material (<paramref name="materialFor"/>; a page without one is skipped)
        /// and its vertex colors. width / height = the text's extent over every built page (0 when none). The TMP object's color and
        /// rich-text flag are put back (the shared mesh also draws the water-source names).</summary>
        public static void Build(TextMeshPro tmp, string text, Color32 color, Vector2 size, float fontSize, string meshName,
            Func<Material, Material> materialFor, Action<Mesh, Material, Color32[]> addPart, out float width, out float height)
        {
            Color keepColour = tmp.color;
            bool keepRich = tmp.richText;
            try
            {
                tmp.richText = false;
                tmp.color = color;
                tmp.rectTransform.sizeDelta = size;
                tmp.fontSize = fontSize;
                tmp.alignment = TextAlignmentOptions.Center;
                TMP_TextInfo info = tmp.GetTextInfo(text);
                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity, minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
                for (int i = 0; i < info.meshInfo.Length; i++)
                {
                    TMP_MeshInfo mi = info.meshInfo[i];
                    int vc = mi.vertexCount;
                    if (vc <= 0)
                        continue;
                    Material material = materialFor(mi.material);
                    if (material == null)
                        continue;
                    var vertices = new Vector3[vc];
                    var uv0 = new Vector2[vc];
                    var uv2 = new Vector2[vc];
                    var colours = new Color32[vc];
                    var triangles = new int[(vc >> 2) * 6];
                    Array.Copy(mi.vertices, 0, vertices, 0, vc);
                    Array.Copy(mi.uvs0, 0, uv0, 0, vc);
                    Array.Copy(mi.uvs2, 0, uv2, 0, vc);
                    Array.Copy(mi.colors32, 0, colours, 0, vc);
                    Array.Copy(mi.triangles, 0, triangles, 0, triangles.Length);
                    for (int k = 0; k < vc; k++)
                    {
                        if (vertices[k].x < minX) minX = vertices[k].x;
                        if (vertices[k].x > maxX) maxX = vertices[k].x;
                        if (vertices[k].y < minY) minY = vertices[k].y;
                        if (vertices[k].y > maxY) maxY = vertices[k].y;
                    }
                    var mesh = new Mesh { name = meshName };
                    mesh.vertices = vertices;
                    mesh.uv = uv0;
                    mesh.uv2 = uv2;
                    mesh.colors32 = colours;
                    mesh.triangles = triangles;
                    mesh.RecalculateBounds();
                    addPart(mesh, material, colours);
                }
                width = maxX > minX ? maxX - minX : 0f;
                height = maxY > minY ? maxY - minY : 0f;
            }
            finally
            {
                tmp.color = keepColour;
                tmp.richText = keepRich;
            }
        }
    }
}
