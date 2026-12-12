using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace BrickShift
{
    // Finishing affects the render mesh only. The catalogue's mating planes and colliders stay in CAD space.
    static class CadSurfaceFinish
    {
        const float SmoothDot = .8339f;
        const float Weld = 100000;

        sealed class Face
        {
            public int[] Points;
            public Vector3 Normal;
            public int Slot;
            public bool Back;
        }

        static Vector3Int Key(Vector3 v) =>
            new(Mathf.RoundToInt(v.x * Weld), Mathf.RoundToInt(v.y * Weld), Mathf.RoundToInt(v.z * Weld));

        internal static Mesh Build(string name, Vector3[] source, int[][] surfaces, uint[] colors, bool clearMain,
            bool keepReadable)
        {
            var points = new List<Vector3>();
            var pointIndex = new Dictionary<Vector3Int, int>();
            var remap = new int[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                Vector3Int key = Key(source[i]);
                if (!pointIndex.TryGetValue(key, out int index))
                {
                    pointIndex.Add(key, index = points.Count);
                    points.Add(source[i]);
                }
                remap[i] = index;
            }

            var faces = new List<Face>();
            var seen = new Dictionary<(int, int, int), Face>();
            var incident = new List<int>[points.Count];
            for (int slot = 0; slot < surfaces.Length; slot++)
            {
                var indices = surfaces[slot];
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = remap[indices[i]], b = remap[indices[i+1]], c = remap[indices[i+2]];
                    Vector3 n = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                    if (n.sqrMagnitude < 1e-14f) continue;
                    n.Normalize();
                    int low = Math.Min(a, Math.Min(b, c)), high = Math.Max(a, Math.Max(b, c));
                    var key = (low, a+b+c-low-high, high);
                    if (seen.TryGetValue(key, out Face duplicate))
                    {
                        if (slot == duplicate.Slot && Vector3.Dot(n, duplicate.Normal) < -.99f)
                            duplicate.Back = true;
                        else if (colors[duplicate.Slot] == 0 && colors[slot] != 0)
                            duplicate.Slot = slot;
                        continue;
                    }
                    var face = new Face { Points = new[] {a,b,c}, Normal = n, Slot = slot };
                    foreach (int p in face.Points) (incident[p] ??= new List<int>(6)).Add(faces.Count);
                    faces.Add(face);
                    seen.Add(key, face);
                }
            }

            // LDraw seams can meet a long edge at interior points. Displacing a face
            // to bevel such a seam can pull it away from its neighbors and open a crack.
            var normalsAtPoint = incident.Select(ids => ids?.Select(i => faces[i].Normal)
                .GroupBy(Key).Select(group => group.First()).ToArray()).ToArray();
            Vector3 Smooth(int p, Face face)
            {
                Vector3 sum = Vector3.zero;
                foreach (Vector3 normal in normalsAtPoint[p])
                {
                    float angle = Vector3.Dot(normal, face.Normal);
                    if (angle >= SmoothDot) sum += normal * angle;
                }
                return sum.normalized;
            }

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = surfaces.Select(_ => new List<int>()).ToArray();
            var indicesByVertex = new Dictionary<(Vector3Int, Vector3Int), int>();
            int Add(Vector3 position, Vector3 normal)
            {
                var key = (Key(position), Key(normal));
                if (!indicesByVertex.TryGetValue(key, out int index))
                {
                    indicesByVertex.Add(key, index = vertices.Count);
                    vertices.Add(position);
                    normals.Add(normal);
                }
                return index;
            }
            void Emit(int slot, Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
            {
                if (Vector3.Cross(b-a, c-a).sqrMagnitude < 1e-14f) return;
                triangles[slot].Add(Add(a, na));
                triangles[slot].Add(Add(b, nb));
                triangles[slot].Add(Add(c, nc));
            }

            foreach (Face face in faces)
            {
                int a = face.Points[0], b = face.Points[1], c = face.Points[2];
                Vector3 pa = points[a], pb = points[b], pc = points[c];
                Vector3 na = Smooth(a, face), nb = Smooth(b, face), nc = Smooth(c, face);
                Emit(face.Slot, pa, pb, pc, na, nb, nc);
                uint rgba = colors[face.Slot];
                bool transparent = rgba == 0 ? clearMain : (rgba & 255) < 255;
                if (face.Back && !transparent)
                    Emit(face.Slot, pa, pc, pb, -na, -nc, -nb);
            }

            var mesh = new Mesh { name = name, indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.subMeshCount = surfaces.Length;
            for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i, false);
            mesh.RecalculateBounds();
            if (!keepReadable) mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
