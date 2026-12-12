using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace BrickShift
{
    static class WorkshopPalette
    {
        public static readonly Color Ink = Hex(0x171719);
        public static readonly Color Panel = Hex(0xfaf9f8);
        public static readonly Color Tile = Hex(0xf0efed);
        public static readonly Color Line = Hex(0xdcd9d6);
        public static readonly Color Paper = Hex(0xfffdfb);
        public static readonly Color Muted = Hex(0x555458);
        public static readonly Color Mint = Hex(0x47d57a);
        public static readonly Color Gold = Hex(0xffc72d);
        public static readonly Color Orange = Hex(0xe67916);
        public static readonly Color Error = Hex(0xa32a20);
        public static readonly Color Sky = Hex(0xdbdad7);
        public static readonly Color StudioFloor = Hex(0xb7b4b1);
        public static readonly Color Asphalt = Hex(0x576568);
        public static readonly Color Sun = Hex(0xfff0df);
        public static readonly Color Rubber = Hex(0x28282a);
        public static readonly Color Tread = Hex(0x303033);
        public static readonly Color Rim = Hex(0xefe1bb);
        public static readonly Color[] Parts =
        {
            Orange, Hex(0x3c3a3b), Hex(0x7d7772), Hex(0xbe3432),
            Hex(0x2764b0), Hex(0xf0c72c), Hex(0x428264)
        };

        public static Color Plastic(VehiclePart part)
        {
            if (part.SourceColor is Color32 source) return source;
            Color color = PaintColor(part);
            if (part.Spec.Visual is { MainColor: > 0 } visual && part.Spec.Shape != PartShape.Axle)
                color.a = ImportedPartCatalog.Color(visual.MainColor).a / 255f;
            return color;
        }

        static Color PaintColor(VehiclePart part) => part.Paint switch
        {
            PartPaint.Black => Hex(0x252731),
            PartPaint.Silver => Hex(0x9ca7aa),
            PartPaint.White => Hex(0xf4f5ef),
            PartPaint.Orange => Hex(0xff8416),
            PartPaint.Yellow => Gold,
            PartPaint.Red => Hex(0xca3437),
            PartPaint.Navy => Hex(0x183e63),
            PartPaint.Cyan => Hex(0x39b6e4),
            PartPaint.Green => Hex(0x159161),
            PartPaint.Smoke => Hex(0x515364),
            PartPaint.LightGray => Hex(0xc0c4c6),
            PartPaint.Tan => Hex(0xe4cd9e),
            PartPaint.DarkTan => Hex(0xa58b68),
            PartPaint.Brown => Hex(0x70442c),
            PartPaint.DarkRed => Hex(0x801f2a),
            PartPaint.Coral => Hex(0xff6e65),
            PartPaint.Pink => Hex(0xf3a2bf),
            PartPaint.Magenta => Hex(0xad397a),
            PartPaint.Purple => Hex(0x64438c),
            PartPaint.Lavender => Hex(0xae99d0),
            PartPaint.Blue => Hex(0x275db6),
            PartPaint.SkyBlue => Hex(0x80b6da),
            PartPaint.Teal => Hex(0x178b91),
            PartPaint.Mint => Hex(0x91cfaa),
            PartPaint.Lime => Hex(0xa9c849),
            _ when part.Spec.Shape == PartShape.Axle => DriveColor(part.Spec.AxleTuning.Class),
            _ when part.Spec.Visual is { MainColor: > 0 } visual => ImportedPartCatalog.Color(visual.MainColor),
            _ => part.IsWheel ? CatalogRim(part.Role) : Parts[part.Spec.Tone]
        };

        internal static Color TireColor(TireProfile tire) => tire.Material == WheelMaterial.HardPlastic
            ? new Color(.55f, .57f, .60f)
            : tire.Tread switch
            {
                TreadKind.Slick => new(.90f, .33f, .31f),
                TreadKind.Gravel => new(.25f, .65f, .55f),
                TreadKind.Offroad => new(.81f, .55f, .23f),
                _ => new(.27f, .54f, .83f)
            };

        internal static Color DriveColor(DriveClass kind) => kind switch
        {
            DriveClass.Light => Hex(0x328385),
            DriveClass.Street => Hex(0x3260a4),
            DriveClass.Race => Hex(0xb34736),
            DriveClass.Crawler => Hex(0xcc831e),
            DriveClass.Drift => Hex(0xa73576),
            DriveClass.Extreme => Hex(0x8651b2),
            _ => Hex(0x7d838a)
        };

        static Color CatalogRim(WheelRole role) => (role & (WheelRole.Steering | WheelRole.Driven)) switch
        {
            WheelRole.Steering => Color.Lerp(Rim, Mint, .25f),
            WheelRole.Driven => Color.Lerp(Rim, Orange, .18f),
            WheelRole.Steering | WheelRole.Driven => Color.Lerp(Rim, Gold, .43f),
            _ => Rim
        };

        static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }

    sealed partial class WorkshopArt
    {
        const float EdgeRadius = .010f;
        public const int PreviewLayer = 30;
        readonly Dictionary<(Color, bool, bool), Material> materials = new();
        readonly Dictionary<Vector3, Mesh> beveled = new();
        readonly Dictionary<PartSpec, Mesh> profiles = new();
        readonly Dictionary<string, (Mesh Mesh, uint[] Colors)> importedMeshes = new();
        readonly Dictionary<(float Diameter, float Height, bool FlaredBase), Mesh> roundBodies = new();
        readonly Dictionary<PartSpec, (Mesh Mesh, Vector2 Tread)> tireCollisionMeshes = new();
        Mesh spokedRim, studFillet;
        readonly Dictionary<PartSpec, PhysicsMaterial> tireMaterials = new();
        readonly Dictionary<TrackSurface, PhysicsMaterial> groundMaterials = new();
        readonly List<Mesh> terrainMeshes = new();
        readonly Shader litShader;
        readonly Shader unlitShader;
        readonly Shader snapShader;
        readonly Material glassMaterial;
        readonly PhysicsMaterial bodySurface = new("Hard plastic")
        {
            dynamicFriction = .36f, staticFriction = .45f, bounciness = .07f
        };

        public WorkshopArt(Shader lit, Shader unlit)
        {
            litShader = lit != null ? lit : Shader.Find("Universal Render Pipeline/Lit");
            unlitShader = unlit != null ? unlit : Shader.Find("Universal Render Pipeline/Unlit");
            snapShader = Resources.Load<Shader>("BrickShiftSnap");
            glassMaterial = Resources.Load<Material>("BrickShiftGlass");
        }

        public void Light(Transform parent, Camera camera)
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = WorkshopPalette.Paper * .91f;
            RenderSettings.ambientEquatorColor = WorkshopPalette.Sky * .78f;
            RenderSettings.ambientGroundColor = WorkshopPalette.Sky * .49f;

            var sun = new GameObject("Studio key").AddComponent<Light>();
            sun.transform.SetParent(parent);
            sun.type = LightType.Directional;
            sun.color = WorkshopPalette.Sun;
            sun.intensity = 1.34f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .69f;
            sun.transform.rotation = Quaternion.Euler(54, -32, 0);
            camera.cullingMask &= ~(1 << PreviewLayer);

        }

        Material hiddenMaterial;
        internal Material HiddenMaterial
        {
            get
            {
                if (hiddenMaterial == null)
                {
                    hiddenMaterial = new Material(snapShader) { name = "Hidden workshop plastic" };
                    hiddenMaterial.color = new Color(.33f, .33f, .33f, .055f);
                }
                return hiddenMaterial;
            }
        }

        public void Dispose()
        {
            if (hiddenMaterial != null) Object.Destroy(hiddenMaterial);
            foreach (Material material in materials.Values) Object.Destroy(material);
            foreach (Material material in surfaceMaterials.Values) Object.Destroy(material);
            foreach (Texture2D texture in surfaceTextures.Values) Object.Destroy(texture);
            foreach (Mesh mesh in surfaceBoxes.Values) Object.Destroy(mesh);
            foreach (Mesh mesh in beveled.Values) Object.Destroy(mesh);
            foreach (Mesh mesh in profiles.Values) Object.Destroy(mesh);
            foreach (Mesh mesh in roundBodies.Values) Object.Destroy(mesh);
            foreach (var tire in tireCollisionMeshes.Values) Object.Destroy(tire.Mesh);
            Object.Destroy(spokedRim);
            Object.Destroy(studFillet);
            foreach (var model in importedMeshes.Values) Object.Destroy(model.Mesh);
            Object.Destroy(bodySurface);
            foreach (Mesh mesh in terrainMeshes) Object.Destroy(mesh);
            foreach (Mesh mesh in combinedTrackBricks.Values) Object.Destroy(mesh);
            foreach (PhysicsMaterial material in groundMaterials.Values) Object.Destroy(material);
            foreach (PhysicsMaterial material in tireMaterials.Values) Object.Destroy(material);
        }

        public static void Highlight(Transform part, bool enabled)
        {
            var properties = new MaterialPropertyBlock();
            foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>())
            {
                Material[] slots = renderer.sharedMaterials;
                if (!enabled)
                {
                    for (int i = 0; i < slots.Length; i++)
                        renderer.SetPropertyBlock(null, i);
                    continue;
                }
                for (int i = 0; i < slots.Length; i++)
                {
                    Color original = slots[i].color;
                    Color highlighted = Color.Lerp(original, WorkshopPalette.Gold, .29f);
                    highlighted.a = original.a;
                    properties.SetColor("_BaseColor", highlighted);
                    renderer.SetPropertyBlock(properties, i);
                }
            }
        }

        PhysicsMaterial TireMaterial(PartSpec spec)
        {
            if (tireMaterials.TryGetValue(spec, out PhysicsMaterial material)) return material;
            float grip = spec.TireTuning.Asphalt;
            material = new PhysicsMaterial(spec.Name)
            {
                dynamicFriction = grip * spec.TireTuning.SlidingGrip, staticFriction = grip,
                frictionCombine = PhysicsMaterialCombine.Multiply,
                bounciness = 0
            };
            tireMaterials.Add(spec, material);
            return material;
        }

        internal void SetPreviewValidity(Transform preview, bool valid)
        {
            Material tint = MaterialFor(valid ? WorkshopPalette.Mint : Color.white, true, true);
            foreach (Renderer renderer in preview.GetComponentsInChildren<Renderer>())
            {
                Material[] slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++) slots[i] = tint;
                renderer.sharedMaterials = slots;
            }
        }

        public Transform Part(Transform parent, VehiclePart part, bool solid = false, bool ghost = false,
            bool picking = false)
        {
            var root = new GameObject($"{part.Spec.Name} #{part.Id}").transform;
            root.SetParent(parent, false);
            root.SetLocalPositionAndRotation(part.Position, part.Rotation);
            if (part.Mirrored) root.localScale = Vector3.one - 2 * Vector3.right;
            PartSpec spec = part.Spec;
            Color body = ghost ? WorkshopPalette.Mint : WorkshopPalette.Plastic(part);
            if (spec.Articulation != null)
            {
                DrawRig(root, spec.Articulation, body, part.Paint != PartPaint.Catalog || part.SourceColor.HasValue, ghost, solid || picking);
                if (!solid) PoseRig(root, part);
                return root;
            }
            if (spec.Turntable)
            {
                Transform disk = new GameObject("Rotating plate").transform;
                disk.SetParent(root, false);
                DrawImported(root, part, body, ghost, false);
                DrawImported(disk, part, body, ghost, true);
                disk.localRotation = Quaternion.AngleAxis(part.Angle(0), spec.RotaryJoint.axis);
                if (solid || picking)
                {
                    foreach (Bounds volume in spec.Volumes) AddBox(root, volume.center, volume.size);
                    if (picking)
                        foreach (Mount stud in spec.Mounts.Where(m => m.Kind == MountKind.Stud))
                            AddBox(disk, stud.Position + Vector3.up * PartSpec.StudHeight * .5f,
                                new Vector3(PartSpec.StudDiameter, PartSpec.StudHeight, PartSpec.StudDiameter));
                }
                return root;
            }
            if (spec.SwingDoor || (!solid && spec.PivotDoor))
            {
                Transform leaf = new GameObject("Door leaf").transform;
                leaf.SetParent(root, false);
                DrawImported(leaf, part, body, ghost);
                if (!solid)
                {
                    Vector3 pivot = spec.Mounts[0].Position;
                    Quaternion rotation = Quaternion.AngleAxis(part.Angle(0), Vector3.up);
                    leaf.SetLocalPositionAndRotation(pivot - rotation * pivot, rotation);
                }
                if (picking && spec.SwingDoor)
                {
                    foreach (Bounds volume in spec.DoorLeaf)
                        AddBox(leaf, volume.center, volume.size * .975f);
                    foreach (Bounds volume in spec.DoorBarrel)
                        AddBox(root, volume.center, volume.size * .975f);
                }
                else if (solid || picking)
                {
                    foreach (Bounds volume in spec.Volumes)
                        AddBox(leaf, volume.center, volume.size * .975f);
                    Vector3 pin = spec.Mounts[0].Position;
                    AddBox(root, pin, new Vector3(.10f, .065f, .10f));
                }
                return root;
            }
            if (spec.UsesLDrawGeometry)
            {
                DrawImported(root, part, body, ghost);
                bool tintPlastic = spec.Visual.MainColor == 0 || (spec.Visual.MainColor & 255) == 255;
                if (!part.IsWheel && !spec.RebuildConnectors && tintPlastic)
                    foreach (Mount stud in spec.Mounts.Where(m => m.Kind == MountKind.Stud))
                        DrawStudFillet(root, stud, body, ghost);
            }
            if (part.IsWheel)
            {
                if (!spec.UsesLDrawGeometry)
                    Wheel(root, spec, body, ghost);
                if (solid || picking)
                {
                    var collider = root.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = TireCollisionMesh(spec);
                    collider.convex = true;
                    collider.sharedMaterial = TireMaterial(spec);
                }
                return root;
            }

            if (spec.Imported != null)
            {
                if (solid || picking)
                    foreach (Bounds volume in spec.Volumes)
                        AddBox(root, volume.center, picking ? volume.size :
                            Vector3.Max(volume.size - Vector3.one * .004f, volume.size * .75f));
                if (picking)
                    foreach (Mount mount in spec.Mounts.Where(m => m.Kind == MountKind.Stud))
                    {
                        Vector3 axis = new(Mathf.Abs(mount.Normal.x), Mathf.Abs(mount.Normal.y), Mathf.Abs(mount.Normal.z));
                        AddBox(root, mount.Position + mount.Normal * (PartSpec.StudHeight / 2),
                            Vector3.one * PartSpec.StudDiameter + axis * (PartSpec.StudHeight - PartSpec.StudDiameter));
                    }
                return root;
            }

            if (!spec.UsesLDrawGeometry && spec.Profile != null)
                MeshObject(root, "Shaped plastic", Vector3.zero, ProfileMesh(spec), body, ghost);
            foreach (Bounds volume in spec.Volumes)
            {
                Vector3 size = volume.size - Vector3.one * .011f;
                if (!spec.UsesLDrawGeometry && spec.Profile == null)
                {
                    if (spec.Shape == PartShape.Round)
                        Cylinder(root, "Round body", volume.center, size.x, size.y, Quaternion.identity, body, ghost);
                    else
                        MeshObject(root, "Molded shell", volume.center, Bevel(size), body, ghost);
                }
                if (solid || picking)
                    AddBox(root, volume.center, picking ? volume.size : size);
            }

            if (spec.Category == PartCategory.ExtremeAxles)
                DrawAxleCooling(root, spec.Bounds, body, ghost);

            foreach (Mount mount in spec.Mounts)
            {
                if (mount.Kind == MountKind.Stud)
                {
                    Vector3 center = mount.Position + mount.Normal * (PartSpec.StudHeight / 2 - .004f);
                    Quaternion orientation = Quaternion.FromToRotation(Vector3.up, mount.Normal);
                    if (spec.RebuildConnectors || !spec.UsesLDrawGeometry)
                        Cylinder(root, "Stud", center, PartSpec.StudDiameter, PartSpec.StudHeight, orientation,
                            body, ghost, flaredBase: true);
                    // The mating plane remains the visible top of the base even when a stud is clicked.
                    if (picking)
                    {
                        Vector3 studSize = Vector3.one * PartSpec.StudDiameter +
                            new Vector3(Mathf.Abs(mount.Normal.x), Mathf.Abs(mount.Normal.y), Mathf.Abs(mount.Normal.z))
                            * (PartSpec.StudHeight - PartSpec.StudDiameter);
                        AddBox(root, mount.Position + mount.Normal * (.5f * PartSpec.StudHeight), studSize);
                    }
                }
                else if (mount.Kind == MountKind.AxlePin)
                {
                    Vector3 center = mount.Position - mount.Normal * .039f;
                    Quaternion orientation = Quaternion.FromToRotation(Vector3.up, mount.Normal);
                    Color pin = ghost ? body : WorkshopPalette.Ink;
                    if (spec.RebuildConnectors)
                        DrawStockConnector(root, ImportedPartCatalog.PinVisual, center, orientation,
                            new Vector3(PartSpec.PinDiameter, PartSpec.PinReach + .10f, PartSpec.PinDiameter), pin, ghost);
                    else if (!spec.UsesLDrawGeometry)
                        Cylinder(root, "Axle pin", center, PartSpec.PinDiameter, PartSpec.PinReach + .10f, orientation, pin, ghost);
                    if (picking)
                    {
                        Vector3 shaftSize = new(PartSpec.PinReach + .12f, PartSpec.PinDiameter, PartSpec.PinDiameter);
                        AddBox(root, mount.Position - mount.Normal * .041f, shaftSize);
                    }
                }
            }
            return root;
        }

        internal void TintJointArc(LineRenderer line, bool blocked) =>
            line.sharedMaterial = MaterialFor(blocked ? WorkshopPalette.Error : WorkshopPalette.Gold, true, false);

        internal LineRenderer JointArc(Transform parent)
        {
            var line = new GameObject("Joint angle").AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.sharedMaterial = MaterialFor(WorkshopPalette.Gold, true, false);
            line.positionCount = 25;
            line.numCapVertices = 4;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        void DrawAxleCooling(Transform root, Bounds bounds, Color body, bool ghost)
        {
            float span = bounds.size.x * .72f;
            float height = bounds.size.y * .50f;
            int vents = Mathf.RoundToInt(bounds.size.x / PartSpec.Stud);
            float pitch = span / vents;
            Color panel = ghost ? body : WorkshopPalette.Ink;
            Color rib = ghost ? body : Color.Lerp(body, WorkshopPalette.Paper, .35f);
            foreach (int side in new[] { -1, 1 })
            {
                float face = side * bounds.extents.z;
                MeshObject(root, "Cooling panel", new Vector3(0, 0, face - side * .005f),
                    Bevel(new Vector3(span, height, .028f)), panel, ghost);
                for (int i = 0; i < vents; i++)
                {
                    float x = (i + .5f) * pitch - span * .5f;
                    MeshObject(root, "Cooling rib", new Vector3(x, 0, face + side * .010f),
                        Bevel(new Vector3(pitch * .3f, height * .77f, .013f)), rib, ghost);
                }
            }
        }

        static void PoseRig(Transform root, VehiclePart part)
        {
            if (part.JointAngles == null) return;
            for (int i = 1; i < part.Spec.Articulation.segments.Length; i++)
            {
                Pose pose = part.SegmentPose(i);
                root.GetChild(i).SetLocalPositionAndRotation(pose.position, pose.rotation);
            }
        }

        void DrawRig(Transform root, ArticulatedSpec rig, Color body, bool recolor, bool ghost, bool colliders)
        {
            foreach (ArticulatedSpec.Segment segment in rig.segments)
            {
                var joint = new GameObject(segment.name).transform;
                joint.SetParent(root, false);
                joint.SetLocalPositionAndRotation(segment.position, segment.Orientation);
                var model = ImportedMesh(segment.mesh);
                bool uniform = recolor && (segment.name == "Корпус" || segment.name.EndsWith("рука", System.StringComparison.Ordinal));
                Color tint = ghost || uniform ? body : segment.Tint(body);
                Transform view = MeshObject(joint, "Plastic", Vector3.zero, model.Mesh, tint, ghost);
                view.GetComponent<MeshRenderer>().sharedMaterials = model.Colors.Select(rgba =>
                    ghost || rgba == 0 ? MaterialFor(tint, ghost, ghost) :
                    MaterialFor(ImportedPartCatalog.Color(rgba), false, false)).ToArray();
                if (colliders)
                {
                    Bounds bounds = segment.mesh.bounds.Bounds;
                    AddBox(joint, bounds.center, bounds.size * .94f);
                }
            }
        }

        (Mesh Mesh, uint[] Colors) ImportedMesh(ImportedPartCatalog.Item item, bool? top = null)
        {
            string key = top.HasValue ? item.mesh + (top.Value ? "/top" : "/base") : item.mesh;
            if (!importedMeshes.TryGetValue(key, out var model))
            {
                model = ImportedPartCatalog.ReadMesh(item, turntableTop: top);
                importedMeshes.Add(key, model);
            }
            return model;
        }

        void DrawStockConnector(Transform root, ImportedPartCatalog.Item item, Vector3 center,
            Quaternion rotation, Vector3 size, Color color, bool ghost)
        {
            var model = ImportedMesh(item);
            Transform connector = MeshObject(root, "LDraw connector", center, model.Mesh, color, ghost, rotation);
            Vector3 shapeSize = item.visualBounds.size;
            connector.localScale = new Vector3(size.x / shapeSize.x, size.y / shapeSize.y, size.z / shapeSize.z);
            var renderer = connector.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = model.Colors.Select(_ => MaterialFor(color, ghost, ghost)).ToArray();
        }

        void DrawImported(Transform root, VehiclePart part, Color body, bool ghost, bool? top = null)
        {
            PartSpec spec = part.Spec;
            var model = ImportedMesh(spec.Visual, top);
            Transform view = MeshObject(root, "LDraw mesh", spec.VisualOffset, model.Mesh, body, ghost, spec.VisualRotation);
            view.localScale = spec.VisualScale;
            if (!part.IsWheel)
            {
                // A tiny molding clearance remains visible even on CAD branches with open edges.
                Vector3 size = spec.Visual.visualBounds.size;
                Vector3 clearance = new(Mathf.Max(.975f, 1 - .007f / size.x),
                    Mathf.Max(.975f, 1 - .007f / size.y), Mathf.Max(.975f, 1 - .007f / size.z));
                view.localScale = Vector3.Scale(view.localScale, clearance);
            }
            var renderer = view.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = model.Colors.Select(rgba =>
            {
                if (ghost) return MaterialFor(body, true, true);
                if (rgba != 0) return MaterialFor(ImportedPartCatalog.Color(rgba), false, false);
                return MaterialFor(body, false, false);
            }).ToArray();
        }

        Mesh ProfileMesh(PartSpec spec)
        {
            if (profiles.TryGetValue(spec, out Mesh mesh)) return mesh;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            bool arch = spec.Shape == PartShape.Arch;
            bool corner = spec.Shape == PartShape.Corner;
            float depth = arch ? spec.Bounds.size.z : corner ? spec.Bounds.size.y : spec.Bounds.size.x;
            Vector3 Extruded(Vector2 p, float axial) => arch ?
                new Vector3(p.x, p.y, axial) : corner ?
                new Vector3(p.x, axial, p.y) : new Vector3(axial, p.y, p.x);
            var profile = new List<Vector2>();
            var inset = new List<Vector2>();
            var source = spec.Profile.ToList();
            float sourceArea = 0;
            for (int i = 0; i < source.Count; i++)
            {
                Vector2 a = source[i], b = source[(i + 1) % source.Count];
                sourceArea += a.x * b.y - a.y * b.x;
            }
            if (sourceArea < 0) source.Reverse();
            float radius = Mathf.Min(EdgeRadius, depth * .12f);
            var innerCorners = new List<Vector2>();
            for (int i = 0; i < source.Count; i++)
            {
                Vector2 previous = source[(i + source.Count - 1) % source.Count];
                Vector2 point = source[i], next = source[(i + 1) % source.Count];
                Vector2 first = Vector2.Perpendicular((point - previous).normalized);
                Vector2 second = Vector2.Perpendicular((next - point).normalized);
                Vector2 bisector = (first + second).normalized;
                innerCorners.Add(point + bisector * (radius / Mathf.Max(.35f, Vector2.Dot(first, bisector))));
            }
            for (int i = 0; i < source.Count; i++)
            {
                Vector2 previous = source[(i + source.Count - 1) % source.Count];
                Vector2 point = source[i], next = source[(i + 1) % source.Count];
                Vector2 incoming = (point - previous).normalized, outgoing = (next - point).normalized;
                float cut = Mathf.Min(radius * .58f, (point - previous).magnitude * .18f,
                    (next - point).magnitude * .18f);
                profile.Add(point - incoming * cut);
                profile.Add(point + outgoing * cut);
                float innerCut = Mathf.Min(cut,
                    (innerCorners[i] - innerCorners[(i + source.Count - 1) % source.Count]).magnitude * .18f,
                    (innerCorners[(i + 1) % source.Count] - innerCorners[i]).magnitude * .18f);
                inset.Add(innerCorners[i] - incoming * innerCut);
                inset.Add(innerCorners[i] + outgoing * innerCut);
            }
            Vector3 Point(Vector2 p, float side) => Extruded(p, side * depth / 2);
            void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
            {
                int start = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c);
                normals.Add(na); normals.Add(nb); normals.Add(nc);
                triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            }
            void Cap(Vector2 a, Vector2 b, Vector2 c, float side)
            {
                Vector3 normal = Extruded(Vector2.zero, side);
                Triangle(Point(a, side), Point(b, side), Point(c, side), normal, normal, normal);
            }
            var remaining = Enumerable.Range(0, inset.Count).ToList();
            float area = 0;
            for (int i = 0; i < remaining.Count; i++)
            {
                Vector2 a = inset[i], b = inset[(i + 1) % remaining.Count];
                area += a.x * b.y - a.y * b.x;
            }
            if (area < 0) remaining.Reverse();
            var outline = remaining.ToArray();
            float Cross(Vector2 a, Vector2 b, Vector2 c) =>
                (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            int budget = remaining.Count * remaining.Count;
            while (remaining.Count > 2 && budget-- > 0)
            {
                bool clipped = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int a = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int b = remaining[i], c = remaining[(i + 1) % remaining.Count];
                    Vector2 pa = inset[a], pb = inset[b], pc = inset[c];
                    if (Cross(pa, pb, pc) <= .000000001f) continue;
                    if (remaining.Any(k => k != a && k != b && k != c &&
                        Cross(pa, pb, inset[k]) > .000000001f && Cross(pb, pc, inset[k]) > .000000001f &&
                        Cross(pc, pa, inset[k]) > .000000001f)) continue;
                    Cap(pa, pb, pc, -1);
                    Cap(pc, pb, pa, 1);
                    remaining.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) break;
            }
            for (int i = 0; i < outline.Length; i++)
            {
                int current = outline[i], next = outline[(i + 1) % outline.Length];
                int previous = outline[(i + outline.Length - 1) % outline.Length];
                int following = outline[(i + 2) % outline.Length];
                Vector2 outward = -Vector2.Perpendicular((profile[next] - profile[current]).normalized);
                Vector2 normalA = (outward - Vector2.Perpendicular((profile[current] - profile[previous]).normalized)).normalized;
                Vector2 normalB = (outward - Vector2.Perpendicular((profile[following] - profile[next]).normalized)).normalized;
                Vector3 a = Extruded(profile[current], -depth / 2 + radius);
                Vector3 b = Extruded(profile[next], -depth / 2 + radius);
                Vector3 c = Extruded(profile[next], depth / 2 - radius);
                Vector3 d = Extruded(profile[current], depth / 2 - radius);
                Vector3 na = Extruded(normalA, 0), nb = Extruded(normalB, 0);
                Triangle(a, c, b, na, nb, nb);
                Triangle(a, d, c, na, na, nb);

                // Two strips approximate the quarter-circle from the side wall to each cap.
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 lastA = side < 0 ? a : d, lastB = side < 0 ? b : c;
                    Vector3 lastNormalA = na, lastNormalB = nb;
                    for (int step = 1; step <= 2; step++)
                    {
                        float angle = step * Mathf.PI / 4;
                        float radial = Mathf.Cos(angle);
                        float axial = Mathf.Sin(angle);
                        Vector3 ringA = Extruded(Vector2.Lerp(profile[current], inset[current], 1 - radial),
                            side * (depth / 2 - radius + radius * axial));
                        Vector3 ringB = Extruded(Vector2.Lerp(profile[next], inset[next], 1 - radial),
                            side * (depth / 2 - radius + radius * axial));
                        Vector3 ringNormalA = Extruded(normalA * radial, side * axial);
                        Vector3 ringNormalB = Extruded(normalB * radial, side * axial);
                        if (side < 0)
                        {
                            Triangle(ringA, lastB, ringB, ringNormalA, lastNormalB, ringNormalB);
                            Triangle(ringA, lastA, lastB, ringNormalA, lastNormalA, lastNormalB);
                        }
                        else
                        {
                            Triangle(ringA, ringB, lastB, ringNormalA, ringNormalB, lastNormalB);
                            Triangle(ringA, lastB, lastA, ringNormalA, lastNormalB, lastNormalA);
                        }
                        lastA = ringA; lastB = ringB;
                        lastNormalA = ringNormalA; lastNormalB = ringNormalB;
                    }
                }
            }
            if (arch)
                for (int i = 0; i < triangles.Count; i += 3)
                    (triangles[i], triangles[i + 2]) = (triangles[i + 2], triangles[i]);
            mesh = new Mesh { name = spec.Name + " profile" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            profiles.Add(spec, mesh);
            return mesh;
        }

        void AddBox(Transform root, Vector3 center, Vector3 size)
        {
            var box = root.gameObject.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
            box.sharedMaterial = bodySurface;
        }

        void Wheel(Transform root, PartSpec spec, Color rim, bool ghost)
        {
            Quaternion across = Quaternion.Euler(0, 0, 90);
            float radius = spec.Radius;
            float width = spec.TireWidth;
            if (spec.TireTuning.Material == WheelMaterial.HardPlastic)
            {
                PlasticWheel(root, spec, rim, ghost, across);
                return;
            }
            Color rubber = ghost ? WorkshopPalette.Mint : WorkshopPalette.Rubber;
            TreadKind tread = spec.TireTuning.Tread;
            Cylinder(root, "Tire carcass", Vector3.zero, radius * (tread == TreadKind.Slick ? 1.99f : 1.88f),
                width * .89f, across, rubber, ghost);
            if (ghost) return;

            for (int side = -1; side <= 1; side += 2)
            {
                float shoulder = side * width * .405f;
                Cylinder(root, "Sidewall", Vector3.right * shoulder, radius * 1.73f, width * .15f, across, WorkshopPalette.Rubber);
                float rimDiameter = spec.RimDiameter;
                Cylinder(root, "Rim lip", Vector3.right * (side * width * .49f), rimDiameter, width * .083f, across, rim);
                Cylinder(root, "Rim recess", Vector3.right * (side * width * .538f), rimDiameter * .82f, width * .025f, across, rim * .78f);
                Cylinder(root, "Hub", Vector3.right * (side * width * .56f), rimDiameter * .35f, width * .06f, across, rim);
                Cylinder(root, "Bore", Vector3.right * (side * width * .596f), rimDiameter * .15f, width * .025f, across, WorkshopPalette.Ink);
                for (int i = 0; i < 6; i++)
                {
                    Quaternion spin = Quaternion.AngleAxis(i * 60, Vector3.right);
                    MeshObject(root, "Spoke", spin * new Vector3(side * width * .56f, rimDiameter * .276f, 0),
                        Bevel(new Vector3(width * .066f, rimDiameter * .252f, rimDiameter * .074f)), rim, false, spin);
                }
            }
            if (tread == TreadKind.Slick) return;
            int lugs = tread == TreadKind.Gravel ? 21 : 16;
            for (int i = 0; i < lugs; i++)
            for (int side = -1; side <= 1; side += 2)
            {
                Quaternion spin = Quaternion.AngleAxis(i * (360f / lugs) + side * 4, Vector3.right);
                Vector3 size = new(width * .43f, radius * .11f, radius * (tread == TreadKind.Gravel ? .146f : .218f));
                MeshObject(root, "Tread lug", spin * new Vector3(side * width * .22f, radius * .942f, 0),
                    Bevel(size), WorkshopPalette.Tread, false, spin * Quaternion.Euler(0, side * 13, 0));
            }
        }

        void PlasticWheel(Transform root, PartSpec spec, Color color, bool ghost, Quaternion across)
        {
            float radius = spec.Radius, width = spec.TireWidth;
            if (spec.OpenSpokes)
            {
                Transform band = MeshObject(root, "Molded rim", Vector3.zero, SpokedRim(), color, ghost);
                band.localScale = new Vector3(2.8f * PartSpec.Millimeter, radius, radius);
                Mesh spoke = Bevel(new Vector3(width * .29f, radius * .67f, radius * .098f));
                for (int i = 0; i < 8; i++)
                {
                    Quaternion spin = Quaternion.AngleAxis(i * 45, Vector3.right);
                    MeshObject(root, "Molded spoke", spin * (Vector3.up * (radius * .54f)), spoke, color, ghost, spin);
                }
            }
            else
            {
                Cylinder(root, "Molded barrel", Vector3.zero, 2 * radius, width * .76f, across, color, ghost);
                for (int side = -1; side <= 1; side += 2)
                    Cylinder(root, "Molded flange", Vector3.right * (side * width * .43f),
                        2 * radius, width * .14f, across, color, ghost);
            }
            Cylinder(root, "Molded hub", Vector3.zero, radius * .59f, width, across, color, ghost);
            if (!ghost)
                for (int side = -1; side <= 1; side += 2)
                    Cylinder(root, "Round bore", Vector3.right * (side * width * .503f),
                        PartSpec.PinDiameter, .013f, across, WorkshopPalette.Ink);
        }

        Mesh SpokedRim()
        {
            if (spokedRim != null) return spokedRim;
            const int segments = 48;
            var vertices = new List<Vector3>(4 * segments);
            var triangles = new List<int>(24 * segments);
            for (int i = 0; i < segments; i++)
            {
                float angle = i * (2 * Mathf.PI / segments);
                var radial = new Vector3(0, Mathf.Cos(angle), Mathf.Sin(angle));
                var left = Vector3.left * .5f;
                var right = Vector3.right * .5f;
                vertices.AddRange(new[] { left + radial, right + radial, right + .85f * radial, left + .85f * radial });
                int current = i * 4, next = (i + 1) % segments * 4;
                for (int edge = 0; edge < 4; edge++)
                {
                    int following = (edge + 1) % 4;
                    Quad(triangles, current + edge, next + edge, next + following, current + following);
                }
            }
            spokedRim = new Mesh { name = "Molded wagon rim" };
            spokedRim.SetVertices(vertices);
            spokedRim.SetTriangles(triangles, 0);
            spokedRim.RecalculateNormals();
            return spokedRim;
        }

        public Transform Bench(Transform parent) =>
            Box(parent, "Seamless studio floor", new Vector3(0, -.16f, 0), new Vector3(110, .3f, 110), WorkshopPalette.StudioFloor);

        public Transform StrengthFloor(Transform parent)
        {
            Transform floor = Box(parent, "Impact floor", new Vector3(0, -.25f, 0),
                new Vector3(160, .5f, 160), WorkshopPalette.Asphalt, solid: true);
            Ground(floor.GetComponent<Collider>(), TrackSurface.Asphalt);
            return floor;
        }

        public Mesh TireCollisionMesh(PartSpec spec) => TireCollisionMesh(spec, out _);

        internal Mesh TireCollisionMesh(PartSpec spec, out Vector2 tread)
        {
            if (tireCollisionMeshes.TryGetValue(spec, out var cached))
            {
                tread = cached.Tread;
                return cached.Mesh;
            }

            bool plastic = spec.TireTuning.Material == WheelMaterial.HardPlastic;
            bool flatRim = plastic && !spec.OpenSpokes;
            // The convex hull merges the cylindrical strips and caps. Keep even
            // the four-ring profile below 255 vertices while minimizing radial steps.
            int count = flatRim ? 64 : 62;
            float halfWidth = spec.TireWidth * .475f;
            float treadHalfWidth = spec.OpenSpokes ? 1.4f * PartSpec.Millimeter : spec.TireWidth * .34f;
            tread = new Vector2(-treadHalfWidth, treadHalfWidth);
            if (plastic) tread = PlasticTread(spec, flatRim ? new Vector2(-halfWidth, halfWidth) : tread);
            float[] lateral = flatRim ? new[] { tread.x, tread.y } : new[] { -halfWidth, tread.x, tread.y, halfWidth };
            int rings = lateral.Length;
            float shoulder = spec.OpenSpokes ? .295f : .958f;
            var vertices = new List<Vector3>(count * rings);
            var triangles = new List<int>();
            for (int ring = 0; ring < rings; ring++)
            for (int i = 0; i < count; i++)
            {
                float angle = i * (2 * Mathf.PI / count);
                float radius = spec.Radius * (!flatRim && (ring == 0 || ring == rings - 1) ? shoulder : 1);
                vertices.Add(new Vector3(lateral[ring],
                    Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius));
            }

            for (int ring = 0; ring < rings - 1; ring++)
            for (int i = 0; i < count; i++)
            {
                int current = ring * count + i;
                int next = ring * count + (i + 1) % count;
                triangles.AddRange(new[] { current, next, current + count, next, next + count, current + count });
            }
            int last = (rings - 1) * count;
            for (int i = 1; i < count - 1; i++)
                triangles.AddRange(new[] { 0, i + 1, i, last, last + i, last + i + 1 });

            var mesh = new Mesh { name = "Solid circular tire" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            tireCollisionMeshes.Add(spec, (mesh, tread));
            return mesh;
        }

        Vector2 PlasticTread(PartSpec spec, Vector2 fallback)
        {
            if (!spec.UsesLDrawGeometry) return fallback;
            // The hub of a spoked wheel can be offset from its running band.
            // Fit the smooth collision tread to the outer plastic after visual scaling.
            float minimum = float.PositiveInfinity, maximum = float.NegativeInfinity;
            float outerRadius = .98f * spec.Radius;
            foreach (Vector3 vertex in ImportedMesh(spec.Visual).Mesh.vertices)
            {
                Vector3 point = spec.VisualOffset + spec.VisualRotation * Vector3.Scale(spec.VisualScale, vertex);
                if (point.y * point.y + point.z * point.z < outerRadius * outerRadius) continue;
                minimum = Mathf.Min(minimum, point.x);
                maximum = Mathf.Max(maximum, point.x);
            }
            if (spec.OpenSpokes)
            {
                float hubEdge = spec.TireWidth * .465f;
                minimum = Mathf.Max(-hubEdge, minimum);
                maximum = Mathf.Min(hubEdge, maximum);
            }
            return minimum < maximum ? new Vector2(minimum, maximum) : fallback;
        }

        Mesh Bevel(Vector3 size)
        {
            if (beveled.TryGetValue(size, out Mesh mesh)) return mesh;
            Vector3 half = size / 2;
            float radius = Mathf.Min(EdgeRadius, half.x * .35f, half.y * .35f, half.z * .35f);
            Vector3 core = half - Vector3.one * radius;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
            for (int axis = 0; axis < 3; axis++)
            for (int side = -1; side <= 1; side += 2)
            {
                int horizontal = (axis + 1) % 3;
                int vertical = (axis + 2) % 3;
                float[] xs = { -half[horizontal], -core[horizontal], core[horizontal], half[horizontal] };
                float[] ys = { -half[vertical], -core[vertical], core[vertical], half[vertical] };
                int offset = vertices.Count;
                for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                {
                    Vector3 p = axes[axis] * (side * half[axis]) + axes[horizontal] * xs[x] + axes[vertical] * ys[y];
                    Vector3 inside = new(Mathf.Clamp(p.x, -core.x, core.x),
                        Mathf.Clamp(p.y, -core.y, core.y), Mathf.Clamp(p.z, -core.z, core.z));
                    Vector3 n = (p - inside).normalized;
                    vertices.Add(inside + n * radius);
                    normals.Add(n);
                    if (x == 3 || y == 3) continue;
                    int i = offset + y * 4 + x;
                    triangles.AddRange(side > 0 ? new[] { i, i + 1, i + 4, i + 1, i + 5, i + 4 } :
                        new[] { i, i + 4, i + 1, i + 1, i + 4, i + 5 });
                }
            }
            mesh = new Mesh { name = "Rounded molded plastic" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            beveled.Add(size, mesh);
            return mesh;
        }

        Transform MeshObject(Transform parent, string name, Vector3 point, Mesh mesh, Color color,
            bool ghost, Quaternion rotation = default)
        {
            Transform view = MeshObject(parent, name, point, mesh, MaterialFor(color, ghost, ghost), rotation);
            if (ghost) view.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            return view;
        }

        static Transform MeshObject(Transform parent, string name, Vector3 point, Mesh mesh, Material material,
            Quaternion rotation)
        {
            var item = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            item.transform.SetParent(parent, false);
            item.transform.SetLocalPositionAndRotation(point, rotation == default ? Quaternion.identity : rotation);
            item.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = item.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return item.transform;
        }

        void Ground(Collider collider, TrackSurface surface)
        {
            if (!groundMaterials.TryGetValue(surface, out PhysicsMaterial material))
            {
                float friction = TireProfile.SurfaceFriction(surface);
                material = new PhysicsMaterial(surface.ToString())
                {
                    dynamicFriction = friction, staticFriction = friction,
                    frictionCombine = PhysicsMaterialCombine.Multiply
                };
                groundMaterials.Add(surface, material);
            }
            collider.sharedMaterial = material;
            collider.gameObject.AddComponent<TrackSurfaceTag>().Surface = surface;
        }

        public Transform Box(Transform parent, string name, Vector3 point, Vector3 size, Color color,
            Quaternion rotation = default, bool solid = false, bool unlit = false, bool ghost = false) =>
            Primitive(parent, PrimitiveType.Cube, name, point, size, color,
                rotation == default ? Quaternion.identity : rotation, solid, unlit, ghost);

        void DrawStudFillet(Transform root, Mount stud, Color body, bool ghost)
        {
            if (studFillet == null)
            {
                const int segments = 32;
                const float fillet = .009f;
                const float bottom = -.004f;
                var vertices = new List<Vector3>(segments * 3);
                var normals = new List<Vector3>(segments * 3);
                var triangles = new List<int>(segments * 12);
                for (int ring = 0; ring < 3; ring++)
                {
                    float curve = ring * Mathf.PI / 4;
                    float radius = PartSpec.StudDiameter / 2 + fillet * (1 - Mathf.Sin(curve)) - .001f;
                    float y = bottom + fillet * (1 - Mathf.Cos(curve));
                    for (int i = 0; i < segments; i++)
                    {
                        float angle = i * 2 * Mathf.PI / segments;
                        Vector3 radial = new(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                        vertices.Add(radial * radius + Vector3.up * y);
                        normals.Add(radial * Mathf.Sin(curve) + Vector3.up * Mathf.Cos(curve));
                    }
                }
                for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < segments; i++)
                {
                    int a = ring * segments + i, b = ring * segments + (i + 1) % segments;
                    triangles.AddRange(new[] { a, a + segments, b, b, a + segments, b + segments });
                }
                studFillet = new Mesh { name = "Stud root radius" };
                studFillet.SetVertices(vertices);
                studFillet.SetNormals(normals);
                studFillet.SetTriangles(triangles, 0);
            }
            MeshObject(root, "Stud root radius", stud.Position, studFillet, body, ghost,
                Quaternion.FromToRotation(Vector3.up, stud.Normal));
        }

        void Cylinder(Transform parent, string name, Vector3 point, float diameter, float height,
            Quaternion rotation, Color color, bool ghost = false, bool flaredBase = false)
        {
            var key = (diameter, height, flaredBase);
            if (!roundBodies.TryGetValue(key, out Mesh mesh))
            {
                const int segments = 40;
                float radius = diameter / 2;
                float edge = Mathf.Min(EdgeRadius, height * .18f, radius * .15f);
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var triangles = new List<int>();
                // Separate cap rings retain flat faces while the small shoulder catches the light.
                // Studs meet a flat surface, so their bottom shoulder widens into the brick.
                float baseRadius = flaredBase ? radius + edge : radius - edge;
                float[] radii = { baseRadius, baseRadius, radius, radius, radius - edge, radius - edge };
                float[] levels = { -height / 2, -height / 2, -height / 2 + edge,
                    height / 2 - edge, height / 2, height / 2 };
                for (int ring = 0; ring < radii.Length; ring++)
                for (int i = 0; i < segments; i++)
                {
                    float angle = i * 2 * Mathf.PI / segments;
                    Vector3 radial = new(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    vertices.Add(radial * radii[ring] + Vector3.up * levels[ring]);
                    float shoulder = ring == 1 ? (flaredBase ? 1 : -1) : ring == 4 ? 1 : 0;
                    normals.Add(ring == 0 ? Vector3.down : ring == 5 ? Vector3.up :
                        (radial + Vector3.up * shoulder).normalized);
                }
                for (int ring = 1; ring < 4; ring++)
                for (int i = 0; i < segments; i++)
                {
                    int a = ring * segments + i, b = ring * segments + (i + 1) % segments;
                    triangles.AddRange(new[] { a, a + segments, b, b, a + segments, b + segments });
                }
                for (int i = 1; i < segments - 1; i++)
                    triangles.AddRange(new[] { 0, i, i + 1, segments * 5, segments * 5 + i + 1, segments * 5 + i });
                mesh = new Mesh { name = "Molded round edge" };
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetTriangles(triangles, 0);
                roundBodies.Add(key, mesh);
            }
            MeshObject(parent, name, point, mesh, color, ghost, rotation);
        }

        Transform Primitive(Transform parent, PrimitiveType type, string name, Vector3 point, Vector3 size,
            Color color, Quaternion rotation, bool solid, bool unlit, bool ghost)
        {
            if (!solid && cubeMesh != null)
            {
                Transform view = MeshObject(parent, name, point, cubeMesh, color, ghost, rotation);
                view.localScale = size;
                if (unlit && !ghost)
                    view.GetComponent<MeshRenderer>().sharedMaterial = MaterialFor(color, true, false);
                return view;
            }
            var item = GameObject.CreatePrimitive(type);
            if (cubeMesh == null) cubeMesh = item.GetComponent<MeshFilter>().sharedMesh;
            item.name = name;
            item.transform.SetParent(parent, false);
            item.transform.SetLocalPositionAndRotation(point, rotation);
            item.transform.localScale = size;
            var renderer = item.GetComponent<Renderer>();
            renderer.sharedMaterial = MaterialFor(color, unlit || ghost, ghost);
            if (ghost)
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!solid && item.TryGetComponent(out Collider collider))
            {
                collider.enabled = false;
                Object.Destroy(collider);
            }
            return item.transform;
        }

        internal Material InspectionMaterial(Color color) => MaterialFor(color, false, false);

        Material MaterialFor(Color color, bool unlit, bool ghost)
        {
            if (materials.TryGetValue((color, unlit, ghost), out Material material))
                return material;
            bool glass = !ghost && !unlit && color.a < 1 && glassMaterial != null;
            material = glass ? new Material(glassMaterial) :
                new Material(ghost && snapShader != null ? snapShader : unlit ? unlitShader : litShader);
            material.color = ghost && snapShader != null ? new Color(color.r, color.g, color.b, .47f) : color;
            material.name = "Brick Shift swatch";
            if (!unlit && !ghost && !glass)
                material.SetFloat("_Smoothness", .38f);
            materials.Add((color, unlit, ghost), material);
            return material;
        }
    }
}



