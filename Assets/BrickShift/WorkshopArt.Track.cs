using System;
using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    sealed partial class WorkshopArt
    {
        internal const float TrackDeckHeight = 40;
        // The default heading follows the open asphalt west of the freestanding jump.
        internal static readonly Vector3 TrackStart = new(20, 0, 194);
        internal static readonly Quaternion TrackStartRotation = Quaternion.Euler(0, 180, 0);
        static readonly Color RampSurface = new(.23f, .29f, .34f);

        internal readonly struct RoadPoint
        {
            public readonly Vector3 Center, Normal;
            public RoadPoint(Vector3 center, Vector3 normal) { Center = center; Normal = normal; }
        }

        internal static Vector3 DownhillPoint(float radius, float bottom, float degrees)
        {
            float angle = degrees * Mathf.Deg2Rad;
            return new Vector3(0, radius * (1 - Mathf.Cos(angle)), bottom - radius * Mathf.Sin(angle));
        }

        public void DownhillCourse(Transform parent, float radius, float degrees, float lead, float bottom, float wall)
        {
            const float width = 12;
            Vector3 entry = DownhillPoint(radius, bottom, degrees);
            Quaternion slope = Quaternion.Euler(degrees, 0, 0);
            Vector3 tangent = slope * Vector3.forward;
            Vector3 normal = slope * Vector3.up;
            float landingStart = bottom - 64;
            float landingEnd = wall + 85;
            SurfaceBox(parent, "Landing area", new Vector3(0, -.62f, (landingStart + landingEnd) / 2),
                new Vector3(128, 1.24f, landingEnd - landingStart), WorkshopPalette.Asphalt);
            Road(parent, "Quarter-pipe", width, 108, t =>
            {
                if (t < .25f) return new RoadPoint(entry - tangent * (lead * (1 - 4 * t)), normal);
                float pitch = Mathf.Lerp(degrees, 0, (t - .25f) / .75f);
                return new RoadPoint(DownhillPoint(radius, bottom, pitch), Quaternion.Euler(pitch, 0, 0) * Vector3.up);
            }, RampSurface, .42f);
            for (float z = bottom + 1; z < wall; z += 3)
                Box(parent, "Landing center line", new Vector3(0, .012f, z), new Vector3(.16f, .025f, 1.1f), WorkshopPalette.Paper);
        }

        Rigidbody BuildLift(Transform parent, Vector3 center)
        {
            Transform lift = TrackGroup(parent, "Vehicle lift");
            lift.localPosition = center;
            Transform deck = SurfaceBox(lift, "Lift deck", Vector3.down * .31f,
                new Vector3(2 * LiftHalfWidth, .62f, 2 * LiftHalfLength), DeckBlue);
            foreach (int side in new[] { -1, 1 })
            {
                Box(lift, "Lift rim", new Vector3(0, .20f, side * (LiftHalfLength - .22f)),
                    new Vector3(19.8f, .4f, .44f), WorkshopPalette.Gold, solid: true);
                for (int i = -4; i <= 4; i++)
                    Box(lift, "Lift edge stripe", new Vector3(i * 2.1f, .03f, side * 9.65f),
                        new Vector3(1.05f, .025f, .42f), WorkshopPalette.Gold);
                foreach (float x in new[] { -9.05f, 9.05f })
                {
                    Box(parent, "Lift mast", center + new Vector3(x, TrackTopHeight / 2, side * 11.85f),
                        new Vector3(.70f, TrackTopHeight + 1.8f, .70f), WorkshopPalette.Ink, solid: true);
                    foreach (float y in new[] { .75f, TrackDeckHeight + .75f, TrackTopHeight + .75f })
                        Box(parent, "Lift landing collar", center + new Vector3(x, y, side * 11.85f),
                            new Vector3(.95f, .85f, .95f), WorkshopPalette.Gold);
                }
            }
            var body = lift.gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            deck.GetComponent<TrackSurfaceTag>().PublishSurface();
            return body;
        }

        void BuildStairs(Transform parent)
        {
            const int count = 52;
            const float depth = 1.5f, start = -13, x = 132;
            for (int i = 0; i < count; i++)
            {
                float height = TrackDeckHeight * (count - i) / count;
                float z = start + (i + .5f) * depth;
                SurfaceBox(parent, "Stair tread", new Vector3(x, height / 2, z), new Vector3(21, height, depth),
                    i % 2 == 0 ? RampSurface : DeckBlue);
                foreach (int side in new[] { -1, 1 })
                    Box(parent, "Tread edge", new Vector3(x + side * 10.1f, height + .02f, z),
                        new Vector3(.7f, .035f, depth), WorkshopPalette.Gold);
            }
        }

        void BuildLoop(Transform parent)
        {
            const float width = 8.2f;
            Road(parent, "360-degree loop", width, 420, LoopPoint,
                WorkshopPalette.Parts[4], .62f, supportsInversion: true);
            for (int i = 1; i < 4; i++)
            {
                Vector3 center = LoopPoint(.52f * i / 4).Center;
                float height = center.y - .62f;
                for (int side = -1; side <= 1; side += 2)
                    Box(parent, "Loop descent support", new Vector3(side * (width / 2 - .8f), height / 2,
                        center.z), new Vector3(1.3f, height, 1.3f), WorkshopPalette.Ink, solid: true);
            }
        }

        internal static RoadPoint LoopPoint(float t)
        {
            const float riseRadius = 6.9f, runRadius = 7.8f, ease = .25f;
            const float start = 67, stagger = 8.7f, floor = .16f;
            if (t <= .52f)
            {
                float u = t / .52f;
                float h = TrackDeckHeight - floor;
                float easeHeight = u * u * u * (10 + u * (-15 + 6 * u));
                float grade = h * 30 * u * u * (1 - u) * (1 - u) / 61;
                return new RoadPoint(new Vector3(0, floor + h * (1 - easeHeight),
                    Mathf.Lerp(-13, 48, u)), new Vector3(0, 1, grade).normalized);
            }
            if (t <= .65f)
                return new RoadPoint(new Vector3(0, floor, Mathf.Lerp(48, start, (t - .52f) / .13f)), Vector3.up);
            if (t >= .95f)
                return new RoadPoint(new Vector3(stagger, Mathf.Lerp(floor, .06f, (t - .95f) / .05f),
                    Mathf.Lerp(start, start + 10, (t - .95f) / .05f)), Vector3.up);
            float phase = (t - .65f) / .30f;
            float a = phase * 2 * Mathf.PI;
            float sin = Mathf.Sin(a), cos = Mathf.Cos(a);
            // Open out the bottom transition and tighten the crown.
            Vector3 normal = new(0, runRadius * (cos + ease * Mathf.Cos(2 * a)), -riseRadius * sin);
            Vector3 center = new(stagger * phase * phase * (3 - 2 * phase), floor + riseRadius * (1 - cos),
                start + runRadius * sin * (1 + ease * cos));
            return new RoadPoint(center, normal.normalized);
        }

        void Jump(Transform parent, string name, Vector3 start, float width, float length, float height, bool reverse)
        {
            float direction = reverse ? -1 : 1;
            Road(parent, name, width, 32, t =>
            {
                Vector3 location = start + new Vector3(0, height * t * t, direction * t * length);
                Vector3 normal = new Vector3(0, 1, -direction * 2 * height * t / length).normalized;
                return new RoadPoint(location, normal);
            }, SkateOrange, .16f);
            Box(parent, "Jump lip", start + new Vector3(0, height - .21f, direction * (length - .34f)),
                new Vector3(width, .40f, .25f), WorkshopPalette.Gold);
        }

        void Road(Transform parent, string name, float width, int steps, Func<float, RoadPoint> sample,
            Color color, float rail, bool supportsInversion = false,
            TrackSurface surface = TrackSurface.Asphalt, bool visualOnly = false)
        {
            const int row = 10;
            const float thickness = .62f;
            var vertices = new List<Vector3>((steps + 1) * row);
            var uv = new List<Vector2>(vertices.Capacity);
            var roadTriangles = new List<int>();
            var railTriangles = new List<int>();
            float half = width / 2;
            float travel = 0;
            Vector3 previous = sample(0).Center;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                RoadPoint p = sample(t);
                Vector3 forward = sample(Mathf.Min(1, t + .001f)).Center - sample(Mathf.Max(0, t - .001f)).Center;
                Vector3 across = Vector3.Cross(p.Normal, forward.normalized).normalized;
                Vector3 left = p.Center - across * half, right = p.Center + across * half;
                Vector3 leftEdge = left - across * .22f, rightEdge = right + across * .22f;
                vertices.AddRange(new[] { left, right, left + p.Normal * rail, right + p.Normal * rail,
                    leftEdge + p.Normal * rail, rightEdge + p.Normal * rail, leftEdge, rightEdge,
                    leftEdge - p.Normal * thickness, rightEdge - p.Normal * thickness });
                travel += Vector3.Distance(previous, p.Center);
                previous = p.Center;
                for (int j = vertices.Count - row; j < vertices.Count; j++)
                    uv.Add(SurfaceUv(Vector3.Dot(vertices[j] - p.Center, across), travel));
                if (i == steps) continue;
                int a = i * row, b = a + row;
                Quad(roadTriangles, a, b, b + 1, a + 1);
                if (!visualOnly)
                {
                    Quad(roadTriangles, a + 6, b + 6, b + 8, a + 8);
                    Quad(roadTriangles, a + 7, a + 9, b + 9, b + 7);
                    Quad(roadTriangles, a + 8, a + 9, b + 9, b + 8);
                }
                if (rail <= 0) continue;
                Quad(railTriangles, a, a + 2, b + 2, b);
                Quad(railTriangles, a + 1, b + 1, b + 3, a + 3);
                Quad(railTriangles, a + 4, b + 4, b + 2, a + 2);
                Quad(railTriangles, a + 3, b + 3, b + 5, a + 5);
                Quad(railTriangles, a + 4, a + 6, b + 6, b + 4);
                Quad(railTriangles, a + 5, b + 5, b + 7, a + 7);
            }
            var mesh = new Mesh { name = name, subMeshCount = 2 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(roadTriangles, 0);
            mesh.SetTriangles(railTriangles, 1);
            mesh.RecalculateNormals();
            terrainMeshes.Add(mesh);
            Transform item = MeshObject(parent, name, Vector3.zero, mesh, color, false);
            item.GetComponent<MeshRenderer>().sharedMaterials = new[]
                { SurfaceMaterial(surface, color), MaterialFor(WorkshopPalette.Gold, false, false) };
            if (visualOnly) return;
            MeshCollider collider = item.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            Ground(collider, surface);
            item.GetComponent<TrackSurfaceTag>().SupportsInversion = supportsInversion;
        }

        static void Quad(List<int> triangles, int a, int b, int c, int d)
        {
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
            triangles.Add(a); triangles.Add(c); triangles.Add(d);
        }

        Transform SurfaceBox(Transform parent, string name, Vector3 center, Vector3 size, Color color,
            TrackSurface surface = TrackSurface.Asphalt)
        {
            Transform block = Box(parent, name, center, size, color, solid: true);
            Ground(block.GetComponent<Collider>(), surface);
            TextureSurfaceBox(block, size, surface, color);
            return block;
        }

        internal void SlalomCones(Transform parent)
        {
            for (int i = 0; i < 10; i++)
            {
                bool left = i % 2 == 0;
                Vector3 point = new(-220 + (left ? -3.4f : 3.4f), .015f, -93 + i * 8);
                BrickCone(parent, point, 1, 2, left ? WorkshopPalette.Gold : WorkshopPalette.Orange, movable: true);
            }
        }

        void BrickCone(Transform parent, Vector3 position, int studs, int tiers, Color color, bool movable = false)
        {
            var root = new GameObject(movable ? "Slalom cone" : "Brick column").transform;
            root.SetParent(parent, false);
            root.localPosition = position;
            float width = PartSpec.Stud * studs;
            Box(root, "Cone base plate", Vector3.up * (PartSpec.Plate / 2),
                new Vector3(width * 1.35f, PartSpec.Plate, PartSpec.Stud * 1.5f), WorkshopPalette.Ink, solid: movable);
            for (int i = 0; i < tiers; i++)
            {
                float taper = Mathf.Lerp(1, .52f, i / (float)tiers);
                Transform cone = MeshObject(root, studs == 1 ? "1×1 round cone" : "3×1 round cone",
                    Vector3.up * (PartSpec.Plate + (i + .5f) * PartSpec.Height), ConeMesh(), color, false);
                cone.localScale = new Vector3(width * taper, PartSpec.Height, PartSpec.Stud * taper);
                var collider = cone.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = ConeMesh();
                collider.convex = true;
            }
            if (!movable) return;
            var body = root.gameObject.AddComponent<Rigidbody>();
            body.mass = (PartSpec.Catalog[(int)PartKind.Plate11].Mass +
                tiers * PartSpec.Catalog[(int)PartKind.Round].Mass) * SimulationScale.Active.Kilograms(1);
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.linearDamping = .28f;
            body.angularDamping = .32f;
        }

        Mesh coneMesh;

        Mesh ConeMesh()
        {
            if (coneMesh != null) return coneMesh;
            var vertices = new List<Vector3>();
            var tris = new List<int>();
            const int sides = 20;
            Vector2[] rings = { new(.43f, -.5f), new(.49f, -.39f), new(.34f, .36f), new(.28f, .5f) };
            foreach (Vector2 ring in rings)
            for (int i = 0; i < sides; i++)
            {
                float a = i * 2 * Mathf.PI / sides;
                vertices.Add(new Vector3(ring.x * Mathf.Cos(a), ring.y, ring.x * Mathf.Sin(a)));
            }
            for (int ring = 0; ring < rings.Length - 1; ring++)
            for (int i = 0; i < sides; i++)
            {
                int a = ring * sides + i, b = ring * sides + (i + 1) % sides;
                Quad(tris, a, a + sides, b + sides, b);
            }
            int top = (rings.Length - 1) * sides;
            for (int i = 1; i < sides - 1; i++)
            {
                tris.Add(0); tris.Add(i); tris.Add(i + 1);
                tris.Add(top); tris.Add(top + i + 1); tris.Add(top + i);
            }
            coneMesh = new Mesh { name = "Rounded cone" };
            coneMesh.SetVertices(vertices);
            coneMesh.SetTriangles(tris, 0);
            coneMesh.RecalculateNormals();
            terrainMeshes.Add(coneMesh);
            return coneMesh;
        }

    }
}
