using System.Collections.Generic;
using UnityEngine;

namespace Endogenous
{
    internal static class ControlTerrain
    {
        internal const float HillHeight = 2.25f;
        internal const float TrenchDepth = 1.60f;
        private const float HalfSize = Battle.ArenaHalfSize + 0.5f;
        private const int Segments = 172;

        internal static float Height(float x, float z)
        {
            float along = z - ArenaLine.Crossing;
            float hillX = x + ArenaLine.PointGateOffset;
            float trenchX = x - ArenaLine.PointGateOffset;
            float hill = Mathf.Sqrt(hillX * hillX + along * along);
            float trench = Mathf.Sqrt(trenchX * trenchX + along * along / (1.65f * 1.65f));
            return HillHeight * Profile(hill, 2.18f, 6.25f) - TrenchDepth * Profile(trench, 2.18f, 4.85f);
        }

        private static float Profile(float distance, float flatRadius, float outerRadius)
        {
            float ramp = Mathf.InverseLerp(flatRadius, outerRadius, distance);
            return 1f - ramp * ramp * (3f - 2f * ramp);
        }

        internal static Mesh CreateGround()
        {
            int stride = Segments + 1;
            var vertices = new Vector3[stride * stride];
            var uv = new Vector2[vertices.Length];
            var indices = new int[Segments * Segments * 6];
            for (int z = 0; z < stride; z++)
            for (int x = 0; x < stride; x++)
            {
                var texture = new Vector2(x / (float)Segments, z / (float)Segments);
                Vector2 position = (texture * 2f - Vector2.one) * HalfSize;
                int index = z * stride + x;
                vertices[index] = new Vector3(position.x, Height(position.x, position.y), position.y);
                uv[index] = texture;
                if (x == Segments || z == Segments)
                    continue;

                int triangle = (z * Segments + x) * 6;
                indices[triangle] = index;
                indices[triangle + 1] = index + stride;
                indices[triangle + 2] = index + 1;
                indices[triangle + 3] = index + 1;
                indices[triangle + 4] = index + stride;
                indices[triangle + 5] = index + stride + 1;
            }

            var mesh = new Mesh { name = "Control Points terrain", vertices = vertices, uv = uv, triangles = indices };
            mesh.RecalculateNormals();
            return mesh;
        }

        internal static Texture2D CreateGroundTexture()
        {
            const int size = 256;
            var pixels = new Color32[size * size];
            Color flat = new(0.34f, 0.20f, 0.31f);
            Color ridge = new(0.61f, 0.35f, 0.39f);
            Color channel = new(0.22f, 0.22f, 0.36f);
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                float worldX = ((x + 0.5f) / size * 2f - 1f) * HalfSize;
                float worldZ = ((z + 0.5f) / size * 2f - 1f) * HalfSize;
                float height = Height(worldX, worldZ);
                Color tone = height >= 0f ? Color.Lerp(flat, ridge, height / HillHeight)
                    : Color.Lerp(flat, channel, -height / TrenchDepth);
                float texture = Mathf.PerlinNoise(10f + worldX * 0.92f, 10f + worldZ * 0.92f) - 0.5f;
                tone.r += texture * 0.15f;
                tone.g += texture * 0.09f;
                tone.b += texture * 0.11f;
                pixels[z * size + x] = tone;
            }

            var result = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "Tissue elevation colors",
                wrapMode = TextureWrapMode.Clamp
            };
            result.SetPixels32(pixels);
            result.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return result;
        }

        internal static Mesh CreateRidge(Vector2 extent)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            const float top = 0.7f;
            const float bottom = -0.08f;
            float near = ArenaLine.Crossing - ArenaLine.Depth * 0.5f;
            float far = ArenaLine.Crossing + ArenaLine.Depth * 0.5f;
            int segments = Mathf.CeilToInt((extent.y - extent.x) / 0.35f);

            AddQuad(Vertex(extent.x, near, bottom), Vertex(extent.x, far, bottom),
                Vertex(extent.x, far, top), Vertex(extent.x, near, top));
            for (int i = 0; i < segments; i++)
            {
                float left = Mathf.Lerp(extent.x, extent.y, i / (float)segments);
                float right = Mathf.Lerp(extent.x, extent.y, (i + 1f) / segments);
                AddQuad(Vertex(left, near, top), Vertex(left, far, top), Vertex(right, far, top), Vertex(right, near, top));
                AddQuad(Vertex(left, near, bottom), Vertex(left, near, top), Vertex(right, near, top), Vertex(right, near, bottom));
                AddQuad(Vertex(left, far, bottom), Vertex(right, far, bottom), Vertex(right, far, top), Vertex(left, far, top));
            }
            AddQuad(Vertex(extent.y, near, bottom), Vertex(extent.y, near, top),
                Vertex(extent.y, far, top), Vertex(extent.y, far, bottom));

            var mesh = new Mesh { name = "Terrain-aligned ridge" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            return mesh;

            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int index = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                vertices.Add(d);
                indices.Add(index);
                indices.Add(index + 1);
                indices.Add(index + 2);
                indices.Add(index);
                indices.Add(index + 2);
                indices.Add(index + 3);
            }

            static Vector3 Vertex(float x, float z, float height) => new(x, Height(x, z) + height, z);
        }
    }
}
