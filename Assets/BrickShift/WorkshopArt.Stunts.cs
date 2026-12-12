using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    sealed partial class WorkshopArt
    {
        void BuildSkatepark(Transform parent)
        {
            BuildBowl(parent, new Vector3(273, 0, -235));

            // Enter the half-pipe from either side of its flat bottom.
            var halfpipeCenter = new Vector3(243, .065f, 136);
            SurfaceBox(parent, "Half-pipe flat bottom", halfpipeCenter - Vector3.up * .32f,
                new Vector3(46, .64f, 30), SkateOrange);
            QuarterPipe(parent, "Half-pipe north wall", halfpipeCenter + Vector3.forward * 15, 46, 15, 1, 84);
            QuarterPipe(parent, "Half-pipe south wall", halfpipeCenter - Vector3.forward * 15, 46, 15, -1, 84);
            QuarterPipe(parent, "Vertical wall ride", new Vector3(270, .065f, -39), 38, 21, 1, 90);
            QuarterPipe(parent, "Banked quarter-pipe", new Vector3(215, .065f, 20), 26, 13, 1, 68);

            Jump(parent, "First rhythm jump", new Vector3(342, .065f, -65), 25, 27, 4.7f, false);
            Jump(parent, "Second rhythm jump", new Vector3(342, .065f, 8), 27, 30, 6.9f, false);
            Grade(parent, "Rhythm landing ramp", new(342, 4.4f, 72), new(342, .065f, 107), 35, SkateOrange);
            Jump(parent, "Reverse-direction jump", new Vector3(314, .065f, 228), 32, 29, 6, true);
            Jump(parent, "Wide freestanding jump", new Vector3(45, .065f, 166), 32, 31, 5.2f, true);
        }

        void QuarterPipe(Transform parent, string name, Vector3 start, float width, float radius, float direction, float degrees)
        {
            Road(parent, name, width, 54, t =>
            {
                float angle = degrees * Mathf.Deg2Rad * t;
                float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
                return new RoadPoint(start + new Vector3(0, radius * (1 - cos), direction * radius * sin),
                    new Vector3(0, cos, -direction * sin));
            }, SkateOrange, .27f);
            float top = radius * (1 - Mathf.Cos(degrees * Mathf.Deg2Rad));
            float z = start.z + direction * radius * Mathf.Sin(degrees * Mathf.Deg2Rad);
            for (float x = -width / 2 + 3; x < width / 2; x += 8)
                Box(parent, "Quarter-pipe rib", new Vector3(start.x + x, top / 2 - .35f, z + direction * .7f),
                    new Vector3(.9f, top, .9f), WorkshopPalette.Ink, solid: true);
        }

        void BuildBowl(Transform parent, Vector3 center)
        {
            const int rings = 34, sides = 112;
            const float flat = 14, wall = 19, approach = 22;
            var vertices = new List<Vector3>((rings + 1) * sides);
            var triangles = new List<int>(rings * sides * 6);
            var lip = new List<int>(sides * 6);
            for (int ring = 0; ring <= rings; ring++)
            {
                float distance = (flat + wall + approach) * ring / rings;
                float height = .065f + 10 * (distance <= flat + wall
                    ? Mathf.Pow(Mathf.InverseLerp(flat, flat + wall, distance), 2.4f)
                    : 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(flat + wall, flat + wall + approach, distance)));
                for (int side = 0; side < sides; side++)
                {
                    float angle = side * Mathf.PI * 2 / sides;
                    vertices.Add(new Vector3(distance * Mathf.Cos(angle), height, distance * Mathf.Sin(angle) * .79f));
                    if (ring == rings) continue;
                    int a = ring * sides + side, b = ring * sides + (side + 1) % sides;
                    var faces = ring == 20 ? lip : triangles;
                    if (ring == 0)
                    {
                        faces.Add(a);
                        faces.Add(b + sides);
                        faces.Add(a + sides);
                    }
                    else Quad(faces, a, b, b + sides, a + sides);
                }
            }

            var mesh = new Mesh { name = "Drive-in bowl", subMeshCount = 2 };
            mesh.SetVertices(vertices);
            SetPlanarSurfaceUvs(mesh, vertices, center);
            mesh.SetTriangles(triangles, 0);
            mesh.SetTriangles(lip, 1);
            mesh.RecalculateNormals();
            terrainMeshes.Add(mesh);
            Transform bowl = MeshObject(parent, mesh.name, center, mesh, SkateOrange, false);
            bowl.GetComponent<MeshRenderer>().sharedMaterials = new[]
                { SurfaceMaterial(TrackSurface.Asphalt, SkateOrange), MaterialFor(WorkshopPalette.Gold, false, false) };
            MeshCollider collider = bowl.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            Ground(collider, TrackSurface.Asphalt);
        }

        void BuildExperimentGround(Transform parent)
        {
            Road(parent, "Offset suspension rollers", 22, 126, t =>
            {
                float phase = t * 7 * Mathf.PI;
                float y = 1.15f * Mathf.Sin(phase) * Mathf.Sin(phase);
                float slope = 1.15f * 7 * Mathf.PI * Mathf.Sin(2 * phase) / 118;
                Vector3 normal = Quaternion.AngleAxis(8 * Mathf.Sin(phase) * Mathf.Sin(t * Mathf.PI), Vector3.forward) *
                    new Vector3(0, 1, -slope).normalized;
                Vector3 point = new(-259 + 5 * Mathf.Sin(t * 2 * Mathf.PI), .10f + y, Mathf.Lerp(-111, 7, t));
                // Banking can intersect the flat ground. Lift the center enough to keep both wheel paths clear.
                point.y += 1.7f * Mathf.Sin(t * Mathf.PI);
                return new RoadPoint(point, normal);
            }, DeckBlue, .055f);

            SurfaceBox(parent, "Dirt comparison strip", new Vector3(-346, -.11f, 173),
                new Vector3(14, .36f, 175), new Color(.42f, .32f, .24f), TrackSurface.Dirt);
            SurfaceBox(parent, "Sand comparison strip", new Vector3(-366, -.11f, 173),
                new Vector3(14, .36f, 175), new Color(.73f, .59f, .42f), TrackSurface.Sand);
            SurfaceBox(parent, "Grass comparison strip", new Vector3(-386, -.11f, 173),
                new Vector3(14, .36f, 175), new Color(.35f, .52f, .25f), TrackSurface.Grass);

            Box(parent, "Brick lake bed", BrickLake + Vector3.up * .018f,
                new Vector3(31, .035f, 36), new Color(.22f, .36f, .47f));
            foreach (int side in new[] { -1, 1 })
            {
                Box(parent, "Brick lake side", BrickLake + new Vector3(side * 15.5f, .15f, 0),
                    new Vector3(.56f, .30f, 36), WorkshopPalette.Gold, solid: true);
                for (int wing = -1; wing <= 1; wing += 2)
                    Box(parent, "Brick lake lip", BrickLake + new Vector3(wing * 13, .15f, side * 18),
                        new Vector3(5, .30f, .56f), WorkshopPalette.Gold, solid: true);
            }
        }
    }
}
