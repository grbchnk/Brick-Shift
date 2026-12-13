using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    sealed partial class WorkshopArt
    {
        internal const float TrackTopHeight = 86;
        internal const float LiftHalfWidth = 10;
        internal const float LiftHalfLength = 11;
        internal static readonly Vector3[] LiftCenters = { new(-155.08f, 0, -156), new(155.08f, 0, -156) };
        internal static readonly Vector3 BrickLake = new(-238, 0, 79);
        internal static readonly Vector3 CrashWall = new(-108, 0, 182);
        const float ArenaWidth = 420, ArenaSouth = -488, ArenaNorth = 616;
        const float SurfaceYardWidth = 320, SurfaceYardLength = 260;
        static readonly Color Concrete = new(.34f, .40f, .45f);
        static readonly Color DeckBlue = new(.20f, .34f, .52f);
        static readonly Color SkateOrange = new(.81f, .32f, .14f);
        static readonly Color GlassRoad = new(.47f, .84f, .93f, .40f);

        public Rigidbody[] Track(Transform parent, out TrackBridge bridge)
        {
            BuildArenaFloor(TrackGroup(parent, "Open driving grounds"));
            BuildArenaDecks(TrackGroup(parent, "Second and third floors"));
            BuildTrackRoutes(TrackGroup(parent, "Floor connections"));
            BuildLoop(parent);
            BuildStairs(parent);
            bridge = BuildSuspensionBridge(parent);
            BuildCircuit(TrackGroup(parent, "Asphalt race circuit"), -102, false);
            BuildCircuit(TrackGroup(parent, "Glass race circuit"), 102, true);
            BuildGlassCourt(TrackGroup(parent, "Free-driving glass court"));
            BuildSkatepark(TrackGroup(parent, "Skatepark"));
            BuildExperimentGround(TrackGroup(parent, "Experiment grounds"));
            BuildSurfaceYards(TrackGroup(parent, "Surface test yards"));
            var lifts = new Rigidbody[LiftCenters.Length];
            for (int i = 0; i < lifts.Length; i++)
                lifts[i] = BuildLift(parent, LiftCenters[i]);
            CombineTrackDecoration(parent);
            return lifts;
        }

        static Transform TrackGroup(Transform parent, string name)
        {
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        void BuildArenaFloor(Transform parent)
        {
            // Cut the ground into rectangles around both elevator pits.
            float near = LiftCenters[0].z - LiftHalfLength - .08f;
            float far = LiftCenters[0].z + LiftHalfLength + .08f;
            Floor("South straight", -ArenaWidth, ArenaWidth, ArenaSouth, near);
            Floor("Main driving grounds", -ArenaWidth, ArenaWidth, far, ArenaNorth);
            float left = -ArenaWidth;
            foreach (Vector3 center in LiftCenters)
            {
                Floor("Lift approach", left, center.x - LiftHalfWidth - .08f, near, far);
                left = center.x + LiftHalfWidth + .08f;
                Box(parent, "Lift pit", new Vector3(center.x, -1.6f, center.z),
                    new Vector3(20.16f, .45f, 22.16f), WorkshopPalette.Ink, solid: true);
            }
            Floor("Lift approach", left, ArenaWidth, near, far);

            foreach (int side in new[] { -1, 1 })
            {
                Box(parent, "Perimeter curb", new Vector3(side * (ArenaWidth - 1), .65f, (ArenaSouth + ArenaNorth) / 2),
                    new Vector3(2, 1.3f, ArenaNorth - ArenaSouth), WorkshopPalette.Ink, solid: true);
                for (float z = ArenaSouth + 10; z < ArenaNorth; z += 20)
                    Box(parent, "Curb cap", new Vector3(side * (ArenaWidth - 1), 1.36f, z),
                        new Vector3(2.1f, .13f, 8), WorkshopPalette.Gold);
            }
            Box(parent, "Perimeter curb", new Vector3(0, .65f, ArenaSouth + 1),
                new Vector3(2 * ArenaWidth, 1.3f, 2), WorkshopPalette.Ink, solid: true);
            float shoulder = ArenaWidth - SurfaceYardWidth;
            foreach (int side in new[] { -1, 1 })
                Box(parent, "Perimeter curb", new Vector3(side * (ArenaWidth - shoulder / 2), .65f, ArenaNorth - 1),
                    new Vector3(shoulder, 1.3f, 2), WorkshopPalette.Ink, solid: true);

            for (int i = -3; i <= 3; i++)
                Box(parent, "Starting grid", TrackStart + TrackStartRotation * new Vector3(i * .83f, .025f, 4),
                    new Vector3(.8f, .02f, .7f), i % 2 == 0 ? WorkshopPalette.Paper : WorkshopPalette.Ink,
                    TrackStartRotation);

            void Floor(string name, float x0, float x1, float z0, float z1) =>
                PavedFloor(parent, name, x0, x1, z0, z1, 0, WorkshopPalette.Asphalt, 26);
        }

        const int PadColumns = 5;
        const float PadSize = 512, PadHalfWidth = PadColumns * PadSize / 2;
        // Order also drives the on-track readout and the comparison card.
        internal static readonly (TrackSurface Surface, string Label, Color Tint)[] Pads =
        {
            (TrackSurface.Mud, "Грязь", new Color(.30f, .20f, .15f)),
            (TrackSurface.Grass, "Сухая трава", new Color(.35f, .52f, .25f)),
            (TrackSurface.WetGrass, "Мокрая трава", new Color(.15f, .40f, .28f)),
            (TrackSurface.Sand, "Рыхлый песок", new Color(.73f, .59f, .42f)),
            (TrackSurface.PackedSand, "Плотный песок", new Color(.83f, .73f, .52f)),
            (TrackSurface.Dirt, "Грунт", new Color(.42f, .32f, .24f)),
            (TrackSurface.Asphalt, "Асфальт", WorkshopPalette.Asphalt),
            (TrackSurface.Plastic, "Пластик", new Color(.31f, .52f, .62f)),
            (TrackSurface.Glass, "Стекло", new Color(.47f, .84f, .93f)),
            (TrackSurface.Ice, "Лёд", new Color(.82f, .91f, 1f))
        };

        internal static string PadAt(Vector3 center)
        {
            int col = Mathf.FloorToInt((center.x + PadHalfWidth) / PadSize);
            int row = Mathf.FloorToInt((center.z - ArenaNorth) / PadSize);
            return col >= 0 && col < PadColumns && row >= 0 && row < Pads.Length / PadColumns
                ? Pads[row * PadColumns + col].Label : null;
        }

        void BuildSurfaceYards(Transform parent)
        {
            float length = PadSize * (Pads.Length / PadColumns);
            float rearStartZ = ArenaNorth + length;
            for (int i = 0; i < Pads.Length; i++)
            {
                var pad = Pads[i];
                float x = (i % PadColumns + .5f) * PadSize - PadHalfWidth;
                float z = ArenaNorth + (i / PadColumns + .5f) * PadSize;
                SurfaceBox(parent, $"{pad.Surface} driving pad", new Vector3(x, -1, z),
                    new Vector3(PadSize, 2, PadSize), pad.Tint, pad.Surface);
            }

            // Only the outside edges have curbs. Keep both central passages flush.
            float wing = PadHalfWidth - SurfaceYardWidth;
            foreach (int side in new[] { -1, 1 })
            {
                Box(parent, "Outer curb", new Vector3(side * (PadHalfWidth - 1), .65f, ArenaNorth + length / 2),
                    new Vector3(2, 1.3f, length), WorkshopPalette.Ink, solid: true);
                float x = side * (SurfaceYardWidth + wing / 2);
                Box(parent, "Entry curb", new Vector3(x, .65f, ArenaNorth + 1),
                    new Vector3(wing, 1.3f, 2), WorkshopPalette.Ink, solid: true);
                Box(parent, "Exit curb", new Vector3(x, .65f, rearStartZ - 1),
                    new Vector3(wing, 1.3f, 2), WorkshopPalette.Ink, solid: true);
            }

            Color plastic = new(.31f, .52f, .62f);
            float rearCenterZ = rearStartZ + SurfaceYardLength / 2;
            Transform deck = SurfaceBox(parent, "Molded ABS driving pad",
                new Vector3(-SurfaceYardWidth / 2, -1, rearCenterZ),
                new Vector3(SurfaceYardWidth, 2, SurfaceYardLength), plastic, TrackSurface.Plastic);
            deck.GetComponent<Renderer>().sharedMaterial.SetFloat("_Smoothness", .56f);

            Color paint = new(.79f, .87f, .88f);
            for (float x = -SurfaceYardWidth + 18; x < -5; x += 24)
                Box(parent, "Plastic entry mark", new Vector3(x, .012f, rearStartZ + 4),
                    new Vector3(13, .022f, .36f), paint);

            BuildSandYard(parent, rearStartZ);
            foreach (int side in new[] { -1, 1 })
                Box(parent, "Yard perimeter curb", new Vector3(side * (SurfaceYardWidth - 1), .65f, rearCenterZ),
                    new Vector3(2, 1.3f, SurfaceYardLength), WorkshopPalette.Ink, solid: true);
            Box(parent, "Yard perimeter curb", new Vector3(0, .65f, rearStartZ + SurfaceYardLength - 1),
                new Vector3(2 * SurfaceYardWidth, 1.3f, 2), WorkshopPalette.Ink, solid: true);
        }

        void BuildSandYard(Transform parent, float startZ)
        {
            const int columns = 240, rows = 195;
            const float edgeBlend = 28;
            var vertices = new List<Vector3>((columns + 1) * (rows + 1));
            var triangles = new List<int>(columns * rows * 6);
            for (int row = 0; row <= rows; row++)
            for (int col = 0; col <= columns; col++)
            {
                float x = SurfaceYardWidth * col / columns;
                float z = SurfaceYardLength * row / rows;
                float edge = Mathf.Min(Mathf.Min(x, SurfaceYardWidth - x), Mathf.Min(z, SurfaceYardLength - z));
                float blend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(2, edgeBlend, edge));
                float hills = Mathf.SmoothStep(0, 1, Mathf.PerlinNoise(x / 53 + 11, z / 45 + 53));
                float mounds = Mathf.PerlinNoise(x / 17 + 27, z / 19 + 7);
                float bumps = Mathf.PerlinNoise(x / 6 + 38, z / 7 + 16);
                float height = blend * (8.5f * hills + 2.4f * mounds + .70f * bumps);
                vertices.Add(new Vector3(x, height, z));
                if (row == rows || col == columns) continue;
                int a = row * (columns + 1) + col;
                Quad(triangles, a, a + columns + 1, a + columns + 2, a + 1);
            }

            var mesh = new Mesh { name = "Sand hills and bumps" };
            mesh.SetVertices(vertices);
            SetPlanarSurfaceUvs(mesh, vertices, Vector3.forward * startZ);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            terrainMeshes.Add(mesh);
            Color sandColor = new(.73f, .55f, .35f);
            Transform terrain = MeshObject(parent, mesh.name, Vector3.forward * startZ, mesh, sandColor, false);
            Material sand = SurfaceMaterial(TrackSurface.Sand, sandColor);
            sand.SetFloat("_Smoothness", .10f);
            terrain.GetComponent<MeshRenderer>().sharedMaterial = sand;
            MeshCollider collider = terrain.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            Ground(collider, TrackSurface.Sand);
        }

        void BuildArenaDecks(Transform parent)
        {
            Deck("Second floor", -145, 145, -225, -13, TrackDeckHeight, DeckBlue);
            Deck("West third floor", -145, -34, -265, -134, TrackTopHeight, Concrete);
            Deck("East third floor", 34, 145, -265, -134, TrackTopHeight, Concrete);

            // Keep the lift landings and all ramp mouths open.
            foreach (int side in new[] { -1, 1 })
            {
                Edge(new Vector3(side * 144.6f, TrackDeckHeight, -225), new Vector3(side * 144.6f, TrackDeckHeight, -169));
                Edge(new Vector3(side * 144.6f, TrackDeckHeight, -143), new Vector3(side * 144.6f, TrackDeckHeight, -16));
                Edge(new Vector3(side * 144.6f, TrackTopHeight, -265), new Vector3(side * 144.6f, TrackTopHeight, -169));
                Edge(new Vector3(side * 144.6f, TrackTopHeight, -143), new Vector3(side * 144.6f, TrackTopHeight, -134));
                Edge(new Vector3(side * 34.4f, TrackTopHeight, -265), new Vector3(side * 34.4f, TrackTopHeight, -222));
                Edge(new Vector3(side * 34.4f, TrackTopHeight, -196), new Vector3(side * 34.4f, TrackTopHeight, -134));
                Edge(new Vector3(side * 38, TrackTopHeight, -264.6f), new Vector3(side * 78, TrackTopHeight, -264.6f));
            }

            // Supports are kept along the outer edges of the lower driving area.
            foreach (float x in new[] { -139f, -45f, 45f, 139f })
            foreach (float z in new[] { -214f, -25f })
                Pier(x, z, 0, TrackDeckHeight);
            foreach (int side in new[] { -1, 1 })
            foreach (float x in new[] { 40f, 138f })
            {
                Pier(side * x, -253, 0, TrackTopHeight);
                Pier(side * x, -140, TrackDeckHeight, TrackTopHeight);
            }

            void Deck(string name, float x0, float x1, float z0, float z1, float y, Color fascia)
            {
                PavedFloor(parent, name, x0, x1, z0, z1, y, Concrete, 16);
                foreach (float z in new[] { z0, z1 })
                    Box(parent, "Deck fascia", new Vector3((x0 + x1) / 2, y - .99f, z),
                        new Vector3(x1 - x0 - .2f, 1.94f, .2f), fascia);
                foreach (float x in new[] { x0, x1 })
                    Box(parent, "Deck fascia", new Vector3(x, y - .99f, (z0 + z1) / 2),
                        new Vector3(.2f, 1.94f, z1 - z0), fascia);
                // Keep the underside visible from the ground while the paving owns the upper face.
                Box(parent, "Deck soffit", new Vector3((x0 + x1) / 2, y - 1.91f, (z0 + z1) / 2),
                    new Vector3(x1 - x0, .18f, z1 - z0), fascia);
                for (float x = x0 + 14; x < x1 - 8; x += 24)
                    foreach (float z in new[] { z0 + 6, z1 - 6 })
                        Box(parent, "Deck light fixture", new Vector3(x, y - 2.08f, z),
                            new Vector3(3.2f, .14f, .66f), WorkshopPalette.Paper, unlit: true);
            }

            void Edge(Vector3 start, Vector3 end) =>
                Box(parent, "Deck edge", (start + end) / 2 + Vector3.up * .68f,
                    new Vector3(.65f, 1.36f, Vector3.Distance(start, end)),
                    WorkshopPalette.Gold, Quaternion.LookRotation(end - start), solid: true);

            void Pier(float x, float z, float low, float high)
            {
                Box(parent, "Deck pier", new Vector3(x, (high + low) / 2 - .8f, z),
                    new Vector3(3.2f, high - low, 3.2f), WorkshopPalette.Ink, solid: true);
                for (float y = low + 3; y < high - 2; y += 14)
                    Box(parent, "Pier collar", new Vector3(x, y, z), new Vector3(3.3f, .85f, 3.3f), WorkshopPalette.Gold);
            }
        }

        void PavedFloor(Transform parent, string name, float x0, float x1, float z0, float z1, float y,
            Color color, float tileSize)
        {
            Transform collision = Box(parent, name, new Vector3((x0 + x1) / 2, y - 1, (z0 + z1) / 2),
                new Vector3(x1 - x0, 2, z1 - z0), color, solid: true);
            Ground(collision.GetComponent<Collider>(), TrackSurface.Asphalt);
            collision.GetComponent<Renderer>().enabled = false;

            int columns = Mathf.CeilToInt((x1 - x0) / tileSize);
            int rows = Mathf.CeilToInt((z1 - z0) / tileSize);
            var vertices = new List<Vector3>(rows * columns * 8);
            var faces = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            const float seam = .075f;
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < columns; col++)
            {
                float left = Mathf.Lerp(x0, x1, col / (float)columns);
                float right = Mathf.Lerp(x0, x1, (col + 1f) / columns);
                float near = Mathf.Lerp(z0, z1, row / (float)rows);
                float far = Mathf.Lerp(z0, z1, (row + 1f) / rows);
                int start = vertices.Count;
                vertices.Add(new Vector3(left, y, near));
                vertices.Add(new Vector3(left, y, far));
                vertices.Add(new Vector3(right, y, far));
                vertices.Add(new Vector3(right, y, near));
                vertices.Add(new Vector3(left + seam, y, near + seam));
                vertices.Add(new Vector3(left + seam, y, far - seam));
                vertices.Add(new Vector3(right - seam, y, far - seam));
                vertices.Add(new Vector3(right - seam, y, near + seam));

                int shade = (row * 7 + col * 13 + row * col * 3) % 17;
                Quad(faces[shade < 3 ? 1 : shade > 12 ? 2 : 0], start + 4, start + 5, start + 6, start + 7);
                for (int edge = 0; edge < 4; edge++)
                {
                    int next = (edge + 1) % 4;
                    Quad(faces[3], start + edge, start + next, start + next + 4, start + edge + 4);
                }
            }

            var mesh = new Mesh { name = name + " paving", subMeshCount = faces.Length };
            mesh.SetVertices(vertices);
            SetPlanarSurfaceUvs(mesh, vertices);
            for (int i = 0; i < faces.Length; i++)
                mesh.SetTriangles(faces[i], i);
            mesh.RecalculateNormals();
            terrainMeshes.Add(mesh);
            Transform pavement = MeshObject(parent, mesh.name, Vector3.zero, mesh, color, false);
            pavement.GetComponent<MeshRenderer>().sharedMaterials = new[]
            {
                SurfaceMaterial(TrackSurface.Asphalt, color),
                SurfaceMaterial(TrackSurface.Asphalt, Color.Lerp(color, WorkshopPalette.Paper, .032f)),
                SurfaceMaterial(TrackSurface.Asphalt, Color.Lerp(color, WorkshopPalette.Ink, .095f)),
                MaterialFor(Color.Lerp(color, WorkshopPalette.Ink, .26f), false, false)
            };
        }

        void BuildTrackRoutes(Transform parent)
        {
            foreach (float x in new[] { -108f, 0, 72f, 132f })
                foreach (int side in new[] { -1, 1 })
                    Box(parent, "Second-floor approach line", new Vector3(x + side * (x == 0 ? 4.1f : 10),
                        TrackDeckHeight + .024f, -55), new Vector3(.4f, .022f, 82), WorkshopPalette.Paper);
            Grade(parent, "West descent to crash jump", new(-108, TrackDeckHeight, -13), new(-108, .06f, 125), 30, DeckBlue);
            Jump(parent, "Crash jump", new(-108, .06f, 125), 27, 24, 4.4f, false);
            Grade(parent, "Sweeping east descent", new(72, TrackDeckHeight, -13), new(111, .06f, 115), 31,
                DeckBlue, bank: 25);
            Grade(parent, "Long third-floor descent", new(-103, TrackTopHeight, -265), new(-125, .06f, -435), 33, DeckBlue);
            Grade(parent, "Banked third-floor descent", new(101, TrackTopHeight, -265), new(173, .06f, -447), 34,
                RampSurface, bank: 23);
            Grade(parent, "Third-floor drop to the second floor", new(-106, TrackTopHeight, -134), new(-106, 57, -86),
                27, SkateOrange, kick: 2.8f);
            Grade(parent, "East return to the second floor", new(91, TrackTopHeight, -134), new(130, TrackDeckHeight + .06f, -28),
                24, DeckBlue, bank: 15);
            Grade(parent, "West access ramp", new(-128, TrackDeckHeight, -225), new(-254, .06f, -292),
                24, RampSurface);
        }

        void Grade(Transform parent, string name, Vector3 start, Vector3 end, float width, Color color,
            float bank = 0, float kick = 0)
        {
            float dz = end.z - start.z;
            RoadPoint Sample(float t)
            {
                float smooth = t * t * (3 - 2 * t);
                float rate = 6 * t * (1 - t);
                float lip = Mathf.InverseLerp(.72f, 1, t);
                var center = new Vector3(Mathf.Lerp(start.x, end.x, smooth),
                    Mathf.Lerp(start.y, end.y - kick, smooth) + kick * lip * lip, Mathf.Lerp(start.z, end.z, t));
                var tangent = new Vector3((end.x - start.x) * rate, (end.y - kick - start.y) * rate + 2 * kick * lip / .28f, dz);
                Vector3 normal = Vector3.ProjectOnPlane(Vector3.up, tangent).normalized;
                float envelope = Mathf.Sin(Mathf.PI * t);
                normal = Quaternion.AngleAxis(bank * envelope * envelope, tangent) * normal;
                return new RoadPoint(center, normal);
            }

            bool glass = color == GlassRoad;
            Road(parent, name, width, 104, Sample, color, glass ? .025f : .36f,
                surface: glass ? TrackSurface.Glass : TrackSurface.Asphalt);
            float baseHeight = start.y == TrackTopHeight && end.z > -134 ? TrackDeckHeight : 0;
            for (int i = 1; i < 4; i++)
            {
                float t = i / 4f;
                RoadPoint point = Sample(t);
                Vector3 tangent = Sample(t + .001f).Center - Sample(t - .001f).Center;
                Vector3 across = Vector3.Cross(point.Normal, tangent).normalized;
                foreach (int side in new[] { -1, 1 })
                {
                    Vector3 anchor = point.Center + side * (width / 2 - 3) * across;
                    float height = anchor.y - .77f;
                    if (height <= baseHeight) continue;
                    Box(parent, "Ramp column", new Vector3(anchor.x, (baseHeight + height) / 2, anchor.z),
                        new Vector3(1.7f, height - baseHeight, 1.7f), WorkshopPalette.Ink, solid: true);
                }
            }
        }

        void BuildGlassCourt(Transform parent)
        {
            const float west = 225, east = 402, south = 278, north = 568;
            const float height = 4, thickness = .72f;
            const float centerX = (west + east) / 2, width = east - west;
            float underside = height - thickness;
            SurfaceBox(parent, "Open glass deck", new Vector3(centerX, height - thickness / 2, (south + north) / 2),
                new Vector3(width, thickness, north - south), GlassRoad, TrackSurface.Glass);

            Grade(parent, "South glass court access", new(centerX, .06f, south - 32),
                new(centerX, height, south), 102, GlassRoad);
            Grade(parent, "North glass court access", new(centerX, .06f, north + 35),
                new(centerX, height, north), 102, GlassRoad);

            // Framing and posts sit below the glass, leaving the full deck clear for driving.
            for (float z = south + 20; z < north; z += 45)
            {
                Box(parent, "Glass deck cross member", new Vector3(centerX, underside - .17f, z),
                    new Vector3(width, .34f, .52f), DeckBlue);
                foreach (float offset in new[] { -60f, 0, 60f })
                    Box(parent, "Glass deck pier", new Vector3(centerX + offset, underside / 2, z),
                        new Vector3(2, underside, 2), DeckBlue, solid: true);
            }
            foreach (float x in new[] { west + .35f, east - .35f })
                Box(parent, "Glass deck edge frame", new Vector3(x, underside - .17f, (south + north) / 2),
                    new Vector3(.7f, .34f, north - south), DeckBlue);
        }

        void BuildCircuit(Transform parent, float x, bool glass)
        {
            const float south = 285, north = 515, radius = 65, half = 10;
            float height = glass ? 8 : .035f;
            Color color = glass ? GlassRoad : new(.20f, .24f, .29f);
            TrackSurface surface = glass ? TrackSurface.Glass : TrackSurface.Asphalt;

            foreach (int side in new[] { -1, 1 })
            {
                float laneX = x + side * radius;
                Road(parent, "Circuit straight", 2 * half, 12,
                    t => new RoadPoint(new Vector3(laneX, height, Mathf.Lerp(south, north, t)), Vector3.up),
                    color, .025f, surface: surface, visualOnly: !glass);
                foreach (int edge in new[] { -1, 1 })
                {
                    float lineX = laneX + edge * (half - .52f);
                    Box(parent, "Circuit edge line", new Vector3(lineX, height + .029f, (south + north) / 2),
                        new Vector3(.33f, .018f, north - south), WorkshopPalette.Paper);
                }
                for (int i = 0; i < 12; i++)
                {
                    float z = south + 10 + i * 19;
                    foreach (int edge in new[] { -1, 1 })
                    {
                        float edgeX = laneX + edge * (half + 1.3f);
                        Roadside(new Vector3(edgeX, height, z), Quaternion.identity, i);
                    }
                    if (!glass) continue;
                    Box(parent, "Glass cross member", new Vector3(laneX, height - .85f, z),
                        new Vector3(20.4f, .45f, .56f), DeckBlue);
                    if (i % 3 == 0)
                        Box(parent, "Glass straight support", new Vector3(laneX, 3.55f, z),
                            new Vector3(2.4f, 7.1f, 2.4f), DeckBlue, solid: true);
                }
            }

            foreach (int side in new[] { -1, 1 })
            {
                float z = side < 0 ? south : north;
                RoadPoint Bend(float t, float r)
                {
                    float angle = t * Mathf.PI;
                    return new RoadPoint(new Vector3(x + r * Mathf.Cos(angle), height, z + side * r * Mathf.Sin(angle)),
                        Vector3.up);
                }
                Road(parent, "Circuit bend", 2 * half, 72, t => Bend(t, radius), color, .025f,
                    surface: surface, visualOnly: !glass);
                foreach (int edge in new[] { -1, 1 })
                    Road(parent, "Bend edge line", .33f, 72,
                        t => new RoadPoint(Bend(t, radius + edge * (half - .52f)).Center + Vector3.up * .038f, Vector3.up),
                        WorkshopPalette.Paper, 0, visualOnly: true);
                for (int i = 1; i < 18; i++)
                {
                    float t = i / 18f;
                    Vector3 tangent = Bend(t + .001f, radius).Center - Bend(t - .001f, radius).Center;
                    foreach (int edge in new[] { -1, 1 })
                        Roadside(Bend(t, radius + edge * (half + 1.3f)).Center, Quaternion.LookRotation(tangent), i);
                    if (glass && i % 3 == 0)
                        Box(parent, "Glass bend support", Bend(t, radius).Center - Vector3.up * 4.25f,
                            new Vector3(3, 8, 3), DeckBlue, solid: true);
                }
            }

            // Tangential access to each south straight. The glass lane rises outside the bend.
            float accessX = x + (glass ? radius : -radius);
            if (glass)
            {
                float approachX = accessX + 20;
                Grade(parent, "Glass approach", new(approachX, .06f, south - 76),
                    new(approachX, height, south + 13), 20, GlassRoad);
                SurfaceBox(parent, "Glass merge", new Vector3(approachX, height - .32f, south + 23),
                    new Vector3(20, .64f, 20), GlassRoad, TrackSurface.Glass);
            }
            else
                Box(parent, "Circuit entry line", new Vector3(accessX - 6, .025f, south - 39),
                    new Vector3(.3f, .02f, 72), WorkshopPalette.Gold);

            void Roadside(Vector3 point, Quaternion rotation, int section)
            {
                if (section % 6 != 3) return;
                Box(parent, "Roadside wall", point + Vector3.up * .75f,
                    new Vector3(1.65f, 1.5f, 7.5f), DeckBlue, rotation, solid: true);
                if (glass)
                    Box(parent, "Outrigger", point - Vector3.up * .23f, new Vector3(3.9f, .46f, 7.6f),
                        DeckBlue, rotation, solid: true);
            }
        }
    }
}
