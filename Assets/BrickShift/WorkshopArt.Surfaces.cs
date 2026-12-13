using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    sealed partial class WorkshopArt
    {
        const float SurfaceRepeat = 24;
        const int SurfaceTextureSize = 128;
        readonly Dictionary<TrackSurface, Texture2D> surfaceTextures = new();
        readonly Dictionary<(TrackSurface, Color), Material> surfaceMaterials = new();
        readonly Dictionary<Vector3, Mesh> surfaceBoxes = new();

        Material SurfaceMaterial(TrackSurface surface, Color color)
        {
            if (surfaceMaterials.TryGetValue((surface, color), out Material material)) return material;
            if (!surfaceTextures.TryGetValue(surface, out Texture2D texture))
            {
                texture = CreateSurfaceTexture(surface);
                surfaceTextures.Add(surface, texture);
            }
            material = new Material(MaterialFor(color, false, false)) { name = $"{surface} track surface" };
            material.SetTexture("_BaseMap", texture);
            switch (surface)
            {
                case TrackSurface.Ice: material.SetFloat("_Smoothness", .86f); break;
                case TrackSurface.Glass when color.a >= 1: material.SetFloat("_Smoothness", .78f); break;
                case TrackSurface.WetGrass: material.SetFloat("_Smoothness", .42f); break;
                case TrackSurface.Mud: material.SetFloat("_Smoothness", .50f); break;
            }
            surfaceMaterials.Add((surface, color), material);
            return material;
        }

        void TextureSurfaceBox(Transform block, Vector3 size, TrackSurface surface, Color color)
        {
            // Bake the physical dimensions into UVs so large and small pads use the same scale.
            if (!surfaceBoxes.TryGetValue(size, out Mesh mesh))
            {
                mesh = Object.Instantiate(cubeMesh);
                mesh.name = "Textured track box";
                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                var uv = new Vector2[vertices.Length];
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 point = Vector3.Scale(vertices[i], size);
                    Vector3 normal = normals[i];
                    uv[i] = Mathf.Abs(normal.y) > .5f ? SurfaceUv(point.x, point.z) :
                        SurfaceUv(Mathf.Abs(normal.x) > .5f ? point.z : point.x, point.y);
                }
                mesh.uv = uv;
                mesh.UploadMeshData(true);
                surfaceBoxes.Add(size, mesh);
            }
            block.GetComponent<MeshFilter>().sharedMesh = mesh;
            block.GetComponent<MeshRenderer>().sharedMaterial = SurfaceMaterial(surface, color);
        }

        static Vector2 SurfaceUv(float x, float z) => new Vector2(x, z) / SurfaceRepeat;

        static void SetPlanarSurfaceUvs(Mesh mesh, List<Vector3> vertices, Vector3 origin = default)
        {
            var uv = new List<Vector2>(vertices.Count);
            foreach (Vector3 vertex in vertices)
                uv.Add(SurfaceUv(vertex.x + origin.x, vertex.z + origin.z));
            mesh.SetUVs(0, uv);
        }

        static Texture2D CreateSurfaceTexture(TrackSurface surface)
        {
            const int size = SurfaceTextureSize;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = $"{surface} surface tile",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            var pixels = new Color32[size * size];
            var random = new System.Random((int)surface + 37);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int column = x / 32, row = y / 32;
                float grain = (float)random.NextDouble();
                bool seam = x % 32 < 2 || y % 32 < 2;
                int tone = (column * 7 + row * 11 + column * row) % 4;
                float ripple = .5f + .5f * Mathf.Cos(2 * Mathf.PI *
                    ((3 * x + 7 * y) / (float)size + .23f * Mathf.Sin(4 * Mathf.PI * x / size)));
                int shade = surface switch
                {
                    TrackSurface.Ice => 225 + (int)(20 * ripple + 8 * grain),
                    TrackSurface.Mud => 183 + (int)(46 * ripple + 24 * grain),
                    TrackSurface.PackedSand => 219 + (int)(12 * ripple + 15 * grain),
                    TrackSurface.WetGrass => 201 + (int)(22 * ripple + 29 * grain) - ((x + y / 4) % 5 < 2 ? 23 : 0),
                    TrackSurface.Sand => 201 + 5 * tone + (int)(29 * ripple + 9 * grain) - (grain < .045f ? 31 : 0),
                    TrackSurface.Grass => 213 + 12 * tone - (grain < .35f && (x + y / 3) % 5 < 2 ? 31 : 0),
                    TrackSurface.Dirt => 225 + 6 * tone - (grain < .10f ? 39 : 0) - (seam ? 15 : 0),
                    TrackSurface.Plastic => seam ? 192 : 239 + 5 * tone,
                    TrackSurface.Glass => seam ? 168 : 246,
                    _ => seam ? 199 : 227 + 6 * tone + (int)(10 * grain) - (grain < .08f ? 26 : 0)
                };
                byte alpha = surface == TrackSurface.Glass && !seam ? (byte)199 : (byte)255;
                pixels[y * size + x] = new Color32((byte)shade, (byte)shade, (byte)shade, alpha);
            }
            texture.SetPixels32(pixels);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return texture;
        }
    }
}
