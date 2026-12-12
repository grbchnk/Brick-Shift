using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BrickShift
{
    sealed partial class WorkshopArt
    {
        readonly Dictionary<PartKind, Mesh> combinedTrackBricks = new();
        readonly Dictionary<(PartKind, PartPaint), (Mesh Mesh, Material Material, Bounds[] Boxes)> trackBrickVisuals = new();
        Mesh cubeMesh;

        // Bake one opaque renderer per independent piece. Reuse its mesh across
        // paint colors, keeping the original triangles, normals and colliders.
        internal Transform TrackBrick(Transform parent, VehiclePart brick)
        {
            var key = (brick.Kind, brick.Paint);
            if (trackBrickVisuals.TryGetValue(key, out var visual))
            {
                if (visual.Mesh == null) return Part(parent, brick, solid: true);
                Transform view = MeshObject(parent, brick.Spec.Name, brick.Position, visual.Mesh,
                    WorkshopPalette.Plastic(brick), false, brick.Rotation);
                view.GetComponent<MeshRenderer>().sharedMaterial = visual.Material;
                foreach (Bounds box in visual.Boxes) AddBox(view, box.center, box.size);
                return view;
            }

            Transform root = Part(parent, brick, solid: true);
            var renderers = root.GetComponentsInChildren<MeshRenderer>();
            var sources = new List<CombineInstance>(renderers.Length);
            PartSpec spec = brick.Spec;
            Mesh cadMesh = spec.UsesLDrawGeometry ? ImportedMesh(spec.Visual).Mesh : null;
            Material material = null;
            foreach (MeshRenderer renderer in renderers)
            {
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var slots = renderer.sharedMaterials;
                if ((!mesh.isReadable && mesh != cadMesh) || slots.Length != mesh.subMeshCount)
                {
                    trackBrickVisuals.Add(key, default);
                    return root;
                }
                Matrix4x4 matrix = root.worldToLocalMatrix * renderer.localToWorldMatrix;
                for (int i = 0; i < slots.Length; i++)
                {
                    material ??= slots[i];
                    if (slots[i] != material || material == null || material.renderQueue > 2500)
                    {
                        trackBrickVisuals.Add(key, default);
                        return root;
                    }
                    sources.Add(new CombineInstance { mesh = mesh, subMeshIndex = i, transform = matrix });
                }
            }
            if (renderers.Length < 2)
            {
                trackBrickVisuals.Add(key, default);
                return root;
            }

            if (!combinedTrackBricks.TryGetValue(brick.Kind, out Mesh combined))
            {
                combined = new Mesh { name = spec.Name + " track mesh" };
                CombineInstance[] geometry = sources.ToArray();
                if (cadMesh != null && !cadMesh.isReadable)
                {
                    // The shared imported mesh has already discarded its CPU
                    // copy. Rebuild it once for this cache entry, then free it.
                    Mesh readable = ImportedPartCatalog.ReadMesh(spec.Visual, keepReadable: true).Mesh;
                    try
                    {
                        for (int i = 0; i < geometry.Length; i++)
                            if (geometry[i].mesh == cadMesh) geometry[i].mesh = readable;
                        combined.CombineMeshes(geometry);
                    }
                    finally { Object.Destroy(readable); }
                }
                else combined.CombineMeshes(geometry);
                combined.UploadMeshData(true);
                combinedTrackBricks.Add(brick.Kind, combined);
            }
            root.gameObject.AddComponent<MeshFilter>().sharedMesh = combined;
            root.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            foreach (MeshRenderer renderer in renderers)
            {
                renderer.gameObject.SetActive(false);
                Object.Destroy(renderer.gameObject);
            }
            BoxCollider[] colliders = root.GetComponents<BoxCollider>();
            var boxes = new Bounds[colliders.Length];
            for (int i = 0; i < boxes.Length; i++)
                boxes[i] = new Bounds(colliders[i].center, colliders[i].size);
            trackBrickVisuals.Add(key, (combined, material, boxes));
            return root;
        }

        void CombineTrackDecoration(Transform track)
        {
            const float cellSize = 48;
            var groups = new Dictionary<(Vector3Int Cell, Material Material), List<MeshRenderer>>();
            foreach (MeshRenderer renderer in track.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled || renderer.GetComponent<MeshFilter>().sharedMesh != cubeMesh ||
                    renderer.shadowCastingMode != ShadowCastingMode.On || !renderer.receiveShadows ||
                    renderer.GetComponentInParent<Rigidbody>(true) != null)
                    continue;
                Material material = renderer.sharedMaterial;
                if (material == null || material.renderQueue > 2500) continue;

                Transform source = renderer.transform;
                Vector3 size = source.lossyScale;
                if (Mathf.Max(size.x, size.y, size.z) > cellSize) continue;
                Vector3 center = track.InverseTransformPoint(source.position) / cellSize;
                var key = (Vector3Int.FloorToInt(center), material);
                if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new());
                group.Add(renderer);
            }

            foreach (var (key, renderers) in groups)
            {
                if (renderers.Count < 3) continue;
                Vector3 center = (Vector3)key.Cell * cellSize;
                Matrix4x4 toCell = Matrix4x4.Translate(-center) * track.worldToLocalMatrix;
                var sources = new CombineInstance[renderers.Count];
                for (int i = 0; i < sources.Length; i++)
                    sources[i] = new CombineInstance { mesh = cubeMesh, transform = toCell * renderers[i].localToWorldMatrix };
                var mesh = new Mesh { name = "Track detail" };
                mesh.CombineMeshes(sources);
                mesh.UploadMeshData(true);
                terrainMeshes.Add(mesh);
                MeshObject(track, mesh.name, center, mesh, Color.white, false)
                    .GetComponent<MeshRenderer>().sharedMaterial = key.Material;
                foreach (MeshRenderer renderer in renderers)
                {
                    renderer.enabled = false;
                    Object.Destroy(renderer);
                    Object.Destroy(renderer.GetComponent<MeshFilter>());
                }
            }
        }
    }
}
